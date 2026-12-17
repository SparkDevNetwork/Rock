// <copyright>
// Copyright by the Spark Development Network
//
// Licensed under the Rock Community License (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
// http://www.rockrms.com/license
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
// </copyright>
//
// A message ID is unique across the shell. Each field follows the room's revision independently:
// an edit and a hide can arrive in either order. Lists without revisions use the read's start.
import type { MessageMotion } from "./messageMotion.partial";
import { applyMessageChange, changedFields, isMessageChange, maskHeld, MessageMask, withoutWithdrawnWords } from "./heldMessage.partial";
import { QuotedMessage, TimelineMessage } from "./types.partial";

export { changedFields };

/** A pin and the counts of a thread are independent of edits to the same message. */
export type FieldGroup = "message" | "thread" | "pin";

export function fieldGroupOf(event: string): FieldGroup {
    return event === "message.pinned" ? "pin" : "message";
}

type Field = keyof TimelineMessage;
type FieldChange = { rev: number, isLocal: boolean, at: number, value: unknown };
type GroupRecord = { copyRev: number, changes: Partial<Record<Field, FieldChange>> };
export type RevisionLedger = Map<number, Partial<Record<FieldGroup, GroupRecord>>>;

export function revOf(value: unknown): number | null {
    const rev = value && typeof value === "object" ? (value as { rev?: unknown }).rev : undefined;
    return typeof rev === "number" && Number.isFinite(rev) ? rev : null;
}

/** A read shares the words it changes. Counts, pins and previews reach other views
 * only by event. A withdrawal also clears metadata, so both write the same field. */
function sharedByPage(group: FieldGroup, key: Field): boolean {
    return group === "message" && key !== "metadata";
}

/** Take only the fields that advance, returning any newer fields to keep over this event. */
export function takeChange(ledger: RevisionLedger, id: number, group: FieldGroup, rev: number | null, fields: Partial<TimelineMessage>, at = 0): Partial<TimelineMessage> | null {
    const entry = ledger.get(id) ?? {};
    const record: GroupRecord = entry[group] ?? { copyRev: 0, changes: {} };
    const newer: Record<string, unknown> = {};
    let accepted = false;
    const keys = Object.keys(fields) as Field[];
    const pageRev = keys.some(key => sharedByPage(group, key)) ? record.copyRev : 0;
    for (const key of keys) {
        const previous = record.changes[key];
        const known = Math.max(pageRev, previous?.rev ?? 0);
        if (rev === null || rev > known) {
            // An unnumbered save updates this field without losing its last numbered event.
            record.changes[key] = { rev: rev ?? known, isLocal: rev === null, at, value: fields[key] };
            accepted = true;
        }
        else if (previous) {
            newer[key] = previous.value;
        }
    }
    if (!accepted) {
        return null;
    }
    entry[group] = record;
    ledger.set(id, entry);
    return newer;
}

export function heldRevision(ledger: RevisionLedger, id: number, group: FieldGroup): number {
    const record = ledger.get(id)?.[group];
    return record ? Math.max(record.copyRev, ...Object.values(record.changes).map(change => change?.rev ?? 0)) : 0;
}

function newerThanPage(change: FieldChange, rev: number | null, asked: number): boolean {
    return rev === null ? change.at > asked : change.rev > rev || (change.isLocal && change.at > asked);
}

/** Project at installation, after the last await. A newer page can overtake an older page too,
 * so keep the winning value of a changed field even once a page covers its revision. */
export function layNewer<T extends TimelineMessage>(ledger: RevisionLedger, copy: T, rev: number | null, asked = -1): T {
    const entry = ledger.get(copy.id) ?? {};
    let result = copy;
    for (const group of ["message", "thread", "pin"] as const) {
        const record = entry[group];
        if (record) {
            for (const key of Object.keys(record.changes) as Field[]) {
                const change = record.changes[key]!;
                if (newerThanPage(change, rev, asked)) {
                    if (result === copy) {
                        result = { ...copy };
                    }
                    Object.assign(result, { [key]: change.value });
                }
                else if (rev !== null && rev >= record.copyRev && sharedByPage(group, key)) {
                    change.value = copy[key];
                    change.rev = rev;
                    change.isLocal = false;
                }
            }
        }
    }
    if (rev !== null) {
        const words = entry.message ??= { copyRev: 0, changes: {} };
        words.copyRev = Math.max(words.copyRev, rev);
        ledger.set(copy.id, entry);
    }
    const quote = result.quoted;
    const changes = quote && ledger.get(quote.id)?.message?.changes;
    if (quote && changes) {
        const fields: Record<string, unknown> = {};
        for (const [key, change] of Object.entries(changes)) {
            if (change && newerThanPage(change, quote.kind ? null : rev, asked)) {
                fields[key] = change.value;
            }
        }
        result = { ...result, quoted: projectQuote(quote, fields) };
    }
    return withoutWithdrawnWords(result);
}

/** A cross-room quote freezes the words sent. A withdrawal reaches it, an edit never does. */
function projectQuote(quote: QuotedMessage, fields: Partial<TimelineMessage>): QuotedMessage {
    if (quote.blocked || quote.deleted_at) {
        return quote;
    }
    if (fields.deleted_at || fields.visibility && fields.visibility !== "visible") {
        return { ...quote, deleted_at: fields.deleted_at, visibility: fields.visibility, body: null, pieces: null, attachments: null };
    }
    if (quote.kind || fields.body === undefined || (quote.visibility && quote.visibility !== "visible" && !fields.visibility)) {
        return quote;
    }
    return { ...quote, body: fields.body, pieces: fields.pieces, visibility: fields.visibility ?? quote.visibility,
        attachments: fields.attachments === undefined ? quote.attachments : fields.attachments };
}

type Holder = (channelId: string, id: number, update: (message?: TimelineMessage, feed?: boolean) => void, withdrawn?: boolean) => void;

/** One per shell. Holders look up their current rows only after the ledger accepts the change.
 * No row references survive a close, replacement or room switch. */
export class MessageRevisions {
    readonly ledger: RevisionLedger = new Map();
    private readonly holders: { mask: MessageMask, show: Holder }[] = [];
    private readonly quotedBy = new Map<number, Map<number, string>>();
    readonly lostAt = new Map<string, number>();
    sequence = 0;

    constructor(private readonly motion?: Pick<MessageMotion, "changed">) {
    }

    /** Activity reads started before a revocation cannot bring its rows back. */
    readable<T extends { channel_id: string }>(rows: T[], asked: number): T[] {
        return rows.filter(row => (this.lostAt.get(row.channel_id) ?? 0) <= asked);
    }

    register(mask: MessageMask, show: Holder): void {
        this.holders.push({ mask, show });
    }

    /** A file row names its message but has none of its visibility fields. */
    withdrawnSince(id: number, asked: number): boolean {
        const changes = this.ledger.get(id)?.message?.changes;
        const visibility = changes?.visibility;
        return !!(changes?.deleted_at?.value && changes.deleted_at.at > asked)
            || !!(visibility && visibility.at > asked && visibility.value !== "visible");
    }

    /** Index only ids. The same lookup finds a row in a window, a thread or a different room. */
    indexQuote(channelId: string, message: TimelineMessage): void {
        if (message.quoted) {
            const rows = this.quotedBy.get(message.quoted.id) ?? new Map<number, string>();
            rows.set(message.id, channelId);
            this.quotedBy.set(message.quoted.id, rows);
        }
    }

    /** A page can be the first to tell us of a change. Tell the other copies before its
     * revision makes the matching live event a duplicate. A blocked copy states no words. */
    read<T extends TimelineMessage>(channelId: string, copy: T, rev: number | null, asked: number): T {
        this.indexQuote(channelId, copy);
        const record = this.ledger.get(copy.id)?.message;
        if (rev !== null && rev > (record?.copyRev ?? 0) && !copy.blocked) {
            const changes = record?.changes;
            if (copy.deleted_at && !changes?.deleted_at?.value) {
                this.apply(channelId, "message.deleted", { id: copy.id, deleted_at: copy.deleted_at, rev }, false);
            }
            else if (copy.visibility && copy.visibility !== (changes?.visibility?.value ?? "visible")) {
                this.apply(channelId, "message.visibility", { ...copy, state: copy.visibility, notice: copy.visibility_notice, rev }, false);
            }
            else if (copy.edited_at && copy.edited_at !== changes?.edited_at?.value) {
                this.apply(channelId, "message.edited", { ...copy, rev }, false);
            }
        }
        return layNewer(this.ledger, copy, rev, asked);
    }

    apply = (channelId: string, event: string, payload: unknown, animate = true): void => {
        const id = (payload as { id?: number } | null)?.id;
        if (typeof id !== "number" || !isMessageChange(event) && event !== "message.pinned") {
            return;
        }
        const fields = changedFields(event, payload)!;
        const newer = takeChange(this.ledger, id, fieldGroupOf(event), revOf(payload), fields, ++this.sequence);
        if (!newer) {
            return;
        }
        const accepted = { ...fields, ...newer };
        const withdrawn = !!accepted.deleted_at || (accepted.visibility !== undefined && accepted.visibility !== "visible");
        let animated = !animate;
        for (const { mask, show } of this.holders) {
            const update = (message?: TimelineMessage, feed = false): void => {
                if (!message) {
                    return;
                }
                if (event === "message.pinned") {
                    Object.assign(message, accepted);
                    return;
                }
                applyMessageChange(message, event, payload, accepted, mask);
                if (feed && !animated) {
                    this.motion?.changed(message, event);
                    animated = true;
                }
            };
            show(channelId, id, update, withdrawn);
            if (event !== "message.preview" && event !== "message.pinned") {
                this.quotedBy.get(id)?.forEach((room, rowId) => {
                    show(room, rowId, message => {
                        if (message?.quoted?.id === id) {
                            message.quoted = projectQuote(message.quoted, accepted);
                            maskHeld([message], mask);
                        }
                    });
                });
            }
        }
    };
}
