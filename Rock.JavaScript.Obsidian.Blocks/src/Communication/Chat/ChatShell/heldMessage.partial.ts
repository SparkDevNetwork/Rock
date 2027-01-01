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
// A message as every holder keeps it: one shape whichever path brought the copy, its send's key in
// one form, masked as the people blocked now stand, and what its row draws.
import { reactive, toRaw } from "vue";
import { formatPieces, parseFormat } from "./formatGrammar.partial";
import { DisplayPiece, EmojiGlyph, LinkPreview, LinkPreviewImage, MessageDeletedEvent, MessageEditedEvent, MessagePinnedEvent, MessagePreviewEvent, MessageVisibilityEvent, QuotedMessage, ThreadUpdatedEvent, TimelineMessage } from "./types.partial";

/** Only a matching sign in the next piece can give way to the server's mark. */
export function pointSuffix(point: 1 | -1, text: string): { words: string, length: number } | null {
    const suffix = /^[^\S\r\n]*(\+\+|--)(?=$|[\s.,!?;:)\]}"'”’…])/.exec(text);
    if (!suffix || suffix[1] !== (point === 1 ? "++" : "--")) {
        return null;
    }
    return { words: point === 1 ? " plus one point" : " minus one point", length: suffix[0].length };
}

/** The thread facts carried together by a root and its updates, in every holder. */
export type ThreadCounts = Pick<ThreadUpdatedEvent, "reply_count" | "last_reply_at" | "participant_count" | "repliers" | "helped_by">;

export function countsOf(root: Partial<ThreadCounts>): ThreadCounts {
    return {
        reply_count: root.reply_count ?? 0,
        last_reply_at: root.last_reply_at ?? null,
        participant_count: root.participant_count ?? 0,
        repliers: root.repliers ?? null,
        helped_by: root.helped_by ?? null
    };
}

/** What a message row draws: what kind of row, and its text. */
export type MessageDisplay = {
    kind: "message" | "system" | "deleted" | "notice" | "blocked";
    text: string | null;
};

/**
 * A send's key in the one form every comparison uses. The platform stores the key as a UUID, and
 * a UUID may be written back in either case, so a key is matched only once lowered; otherwise a
 * copy of the person's message would stand beside its pending row and never settle the send.
 *
 * @param key The key as it arrived, if any.
 *
 * @returns The key in lower case, or null when there is none.
 */
export function sendKey(key: string | null | undefined): string | null {
    return key ? key.toLowerCase() : null;
}

/**
 * A message as it is held: its send's key, if any, in the form every comparison uses. A message
 * already in that form is returned as it is, so most copies cost nothing.
 *
 * @param message The message as it arrived.
 *
 * @returns The message with its key lowered.
 */
export function withSendKey<T extends Pick<TimelineMessage, "client_key">>(message: T): T {
    const key = sendKey(message.client_key);
    return message.client_key && key !== message.client_key ? { ...message, client_key: key } : message;
}

/**
 * The key a message's row is drawn under, and what happened to it is recorded under: its send's key
 * when it has one, which its pending row was drawn under too, else its id. A send key is a UUID and
 * an id a number, so the two never meet.
 *
 * @param message The message.
 *
 * @returns The row's key.
 */
export function rowKey(message: Pick<TimelineMessage, "id" | "client_key">): string {
    return `k:${sendKey(message.client_key) ?? message.id}`;
}

/**
 * The state a message has until a change says otherwise: what a page states for a message never
 * edited, deleted, hidden, reacted to or replied to. The send's answer and the live copy state none
 * of it, so every copy is completed with it as it is held, and two copies of one message compare
 * equal whichever path brought them.
 */
export const newMessageState = {
    edited_at: null,
    deleted_at: null,
    visibility: "visible",
    visibility_notice: null,
    reactions: [],
    reply_count: 0,
    last_reply_at: null,
    participant_count: 0,
    repliers: null,
    thread_following: null,
    thread_unread: null
} as const satisfies Partial<Record<keyof TimelineMessage, unknown>>;

/**
 * Every other field a page states: what the message is and says, and who sent it, which a new
 * message has no one value for, so a copy keeps what it states and a field it leaves out keeps
 * what is held. Kept as data beside the state, so a field the platform adds is classed in one of
 * the two before it is relied on.
 */
export const keptAsStated: readonly (keyof TimelineMessage)[] = [
    "id", "parent_id", "quoted_message_id", "quoted", "shown_in_channel", "person_alias_guid", "client_key", "is_own",
    "sender_nick_name", "sender_last_name", "sender_avatar_url", "sender_listed", "sender_is_inactive", "sender_is_leader", "sender_badge_keys", "helped", "helped_by",
    "message_type", "system_kind", "body", "attachments", "pieces", "blocks", "metadata", "actions", "created_at"
];

/**
 * A copy of a message as every holder keeps it: combined with what is held, its key lowered, each
 * state field neither states completed with a new message's, and masked as the people blocked now
 * stand. Completed after combining, never before: inside the combine a field left out still means
 * "not said", which is how the send's answer landing after a hide keeps the hide.
 *
 * @param held The copy already held, if any.
 * @param arrived The copy as it arrived: a page's row, a live copy or the send's answer.
 * @param mask The mask as the set of people blocked now stands.
 *
 * @returns The copy to hold.
 */
export function holdMessage(held: TimelineMessage | undefined, arrived: TimelineMessage, mask: MessageMask): TimelineMessage {
    const keyed = withSendKey(arrived);
    const message = (held ? combine(held, keyed) : { ...keyed }) as Record<string, unknown>;

    for (const [field, value] of Object.entries(newMessageState)) {
        if (message[field] === undefined) {
            // each copy its own list, so a change to one copy's chips moves no other
            message[field] = Array.isArray(value) ? [] : value;
        }
    }

    return mask(message as TimelineMessage);
}

/**
 * What a row shows for a message. The server decides when a message is hidden or removed and
 * writes the sentence shown in its place, and a message type this client was not built with is
 * drawn by its text, so a released client still shows what later releases of the platform send.
 *
 * @param message The message.
 *
 * @returns The kind of row and its text.
 */
export function messageDisplay(message: TimelineMessage): MessageDisplay {
    // Before a delete or a hide, which would tell the reader what became of it.
    if (message.blocked) {
        return { kind: "blocked", text: blockedSentence };
    }

    if (message.deleted_at) {
        return { kind: "deleted", text: "This message was deleted." };
    }

    if (message.visibility === "hidden" || message.visibility === "removed") {
        return { kind: "notice", text: message.visibility_notice ?? "This message is not shown." };
    }

    return { kind: message.message_type === "system" ? "system" : "message", text: message.body };
}

/**
 * Whether a message is gone: deleted by its author, with no reply left hanging from it. A gone
 * message is drawn nowhere and leaves no line; one with replies keeps its line, since the thread
 * needs its first message, until the last of them goes too. What a moderator hid or removed is not
 * gone. The holders keep a gone message, so paging, catching up and the quotes of it still know it.
 *
 * @param message The message.
 *
 * @returns True when no list draws it.
 */
export function isGone(message: Pick<TimelineMessage, "deleted_at" | "parent_id" | "reply_count">): boolean {
    return !!message.deleted_at && !((message.parent_id ?? null) === null && (message.reply_count ?? 0) > 0);
}

/** The message as a sentence: its text, or the sentence shown in its place, ending in a stop. */
export function spokenText(display: MessageDisplay, pieces: DisplayPiece[] | null | undefined, pointsEnabled = false): string {
    let text = display.text ?? "";
    if ((display.kind === "message" || display.kind === "system") && Array.isArray(pieces) && pieces.length > 0) {
        text = pieces.map((piece, index) => {
            const previous = pieces[index - 1];
            const amount = previous?.point && previous.type === "mention" && piece.type === "text" && pointsEnabled
                ? pointSuffix(previous.point, piece.text)
                : null;
            return amount ? amount.words + piece.text.slice(amount.length) : piece.text;
        }).join("");
    }

    text = text.replace(/\s+/g, " ").trim();
    return /[.!?…]$/.test(text) ? text : `${text}.`;
}

/**
 * The preview card a message draws under its words: the one the platform stored for its first
 * link, on a message shown as itself that carries no files, and none once its sender removed it.
 * Metadata is the platform's to grow, so anything not in this shape draws no card; whether the
 * address is one a card may open is the card's own check.
 *
 * @param message The message.
 *
 * @returns The preview, or null for no card.
 */
export function linkPreviewOf(message: TimelineMessage): LinkPreview | null {
    if (messageDisplay(message).kind !== "message" || (message.attachments?.length ?? 0) > 0) {
        return null;
    }

    const metadata = message.metadata as Record<string, unknown> | null | undefined;
    if (!metadata || typeof metadata !== "object" || metadata.removed === true) {
        return null;
    }

    const preview = metadata.preview as Record<string, unknown> | null | undefined;
    if (!preview || typeof preview !== "object" || typeof preview.url !== "string" || typeof preview.title !== "string" || preview.title.trim() === "") {
        return null;
    }

    const textOrNull = (value: unknown): string | null => typeof value === "string" && value !== "" ? value : null;
    const image = linkImageOf(preview.image);
    return {
        url: preview.url,
        host: textOrNull(preview.host),
        site: textOrNull(preview.site),
        title: preview.title,
        description: textOrNull(preview.description),
        ...(image ? { image } : {})
    };
}

/**
 * A card's stored picture, only in the shape the platform stores it: a path of a church's folder
 * and a random name with a picture's extension, so it can name nothing but a file in the public
 * folder of link pictures, and whole sizes.
 */
function linkImageOf(value: unknown): LinkPreviewImage | null {
    const image = value as Record<string, unknown> | null | undefined;
    const size = (n: unknown): boolean => typeof n === "number" && Number.isInteger(n) && n > 0;
    if (!image || typeof image !== "object" || typeof image.path !== "string" || !size(image.width) || !size(image.height)
        || !/^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\/[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\.(jpg|png|webp)$/.test(image.path)) {
        return null;
    }

    return { path: image.path, width: image.width as number, height: image.height as number };
}

/** What stands in place of a message by someone the reader blocked. */
export const blockedSentence = "Message from someone you blocked";

/**
 * The title of the strip over the box while a quote waits to be sent: whom it quotes, and for a
 * reply in a direct message to a channel message, the channel too, as the platform names it, a
 * public channel alone, as the live event names it. The sent message's label, from the next page
 * read, also names a private room to a reader in it.
 *
 * @param quote The quoted message's sender and room name.
 * @param isOwn Whether the quoted message is the reader's own.
 *
 * @returns The title, such as "Quoting Ted Decker in Prayer Requests".
 */
export function quotingTitle(quote: Pick<QuotedMessage, "sender_nick_name" | "sender_last_name" | "room_name">, isOwn: boolean): string {
    if (isOwn) {
        return "Quoting yourself";
    }

    const name = [quote.sender_nick_name, quote.sender_last_name].filter(part => !!part).join(" ");
    if (!name) {
        return "Quoting a message";
    }

    return quote.room_name ? `Quoting ${name} in ${quote.room_name}` : `Quoting ${name}`;
}

/** Why a quoted original no longer shows, with the glyph and sentence that say so in its place. */
export type QuoteGone = { icon: "ban" | "eye-off" | "trash", text: string };

/**
 * Whether a quoted original is gone, and how to say it: by someone the reader blocked, hidden or
 * removed by a moderator, or deleted. One answer for a reply's quote and a forwarded message's
 * card, so the same original reads the same wherever it is drawn. An original the platform no
 * longer sends at all is taken as deleted, the likelier of the two.
 *
 * @param quoted The original as the quoting message carries it, or null when none is sent.
 *
 * @returns The glyph and sentence, or null while the original shows.
 */
export function quoteGone(quoted: Pick<QuotedMessage, "deleted_at" | "visibility" | "blocked"> | null): QuoteGone | null {
    if (quoted?.blocked) {
        return { icon: "ban", text: `${blockedSentence}.` };
    }

    if (quoted && !quoted.deleted_at && (quoted.visibility ?? "visible") !== "visible") {
        return { icon: "eye-off", text: "Original message is unavailable." };
    }

    return !quoted || quoted.deleted_at ? { icon: "trash", text: "Original message was deleted." } : null;
}

/**
 * A message by someone the reader blocked, as the platform answers it on a page: its row, id, time
 * and thread counts kept, and its sender and everything it says withheld. A live copy is one
 * payload for every subscriber, so the client makes it so itself; the one list of what is withheld.
 *
 * @param message The message as it arrived.
 *
 * @returns The message withheld and marked blocked.
 */
export function blockedCopy<T extends Partial<TimelineMessage>>(message: T): T {
    const copy: Record<string, unknown> = { ...message, blocked: true };
    for (const field of withheldFields) {
        copy[field] = null;
    }
    return copy as T;
}

/** What a message by someone the reader blocked withholds, the one list every copy is read by. */
const withheldFields = ["sender_is_inactive", "sender_nick_name", "sender_last_name", "sender_avatar_url", "sender_badge_keys", "body", "pieces", "blocks", "attachments", "metadata", "actions", "quoted", "helped"] as const;

/** Every field a mask can change on a message: what it withholds, its mark, and the faces it carries. */
const maskedFields: readonly string[] = [...withheldFields, "blocked", "repliers", "helped_by", "reactions"];

/**
 * Whether a message is already withheld as blockedCopy makes it, so masking it again writes
 * nothing and wakes nothing that draws it.
 *
 * @param message The message as it is held.
 *
 * @returns True when it is marked blocked and every withheld field is empty.
 */
export function isWithheld(message: Partial<TimelineMessage>): boolean {
    return message.blocked === true && withheldFields.every(field => message[field] === null || message[field] === undefined);
}

/**
 * Turns a message into what the reader may see under the people they blocked, as they stand when
 * it is written: the same object when nothing applies. Every holder of messages writes through
 * one, so an answer read before a block is masked by the set that holds when it lands.
 */
export type MessageMask = <T extends Partial<TimelineMessage>>(message: T) => T;

/**
 * The mask of a holder given none: a copy the platform withheld stays withheld, whatever is laid
 * over it, and anything else is as it came.
 */
export const platformMask: MessageMask = message => message.blocked && !isWithheld(message) ? blockedCopy(message) : message;

/**
 * Masks again the messages a holder keeps, writing on each row object itself rather than putting
 * a copy in its place, so a quote waiting in a composer, a drawer or an open sheet holding the row
 * shows the change too. The rows are read raw and only a row the mask changes is written, through
 * its reactive copy, so a room with nothing to withhold costs a walk and wakes nothing.
 *
 * @param messages The rows held.
 * @param mask The mask as the set now stands.
 */
export function maskHeld(messages: readonly Partial<TimelineMessage>[], mask: MessageMask): void {
    for (const held of toRaw(messages)) {
        const row = toRaw(held);
        const masked = mask(row) as Record<string, unknown>;
        if (masked === row) {
            continue;
        }
        // only the fields the mask changed go through the reactive copy, which wakes what draws them
        const shown = reactive(row) as Record<string, unknown>;
        const raw = row as Record<string, unknown>;
        for (const key of maskedFields) {
            if (masked[key] !== raw[key]) {
                shown[key] = masked[key];
            }
        }
    }
}

/** What a send knows beyond its text when its row is drawn before the platform answers. */
export type PendingKnown = {
    /** The mention pieces of the chips picked into this send, each with the name and photo the platform will write. */
    mentions?: readonly DisplayPiece[];

    /** The church's emoji catalog as this client holds it, if loaded. */
    emoji?: readonly EmojiGlyph[] | null;
};

/** Each catalog's codes, built once per catalog the client holds, not once per row drawn. */
const catalogCodes = new WeakMap<readonly EmojiGlyph[], ReadonlyMap<string, EmojiGlyph>>();

function codesOf(catalog: readonly EmojiGlyph[]): ReadonlyMap<string, EmojiGlyph> {
    let codes = catalogCodes.get(catalog);
    if (!codes) {
        codes = new Map(catalog.map(glyph => [glyph.code, glyph]));
        catalogCodes.set(catalog, codes);
    }
    return codes;
}

/** A token as the box writes a chip: a person's guid, or the room. */
const pendingTokenPattern = /<@([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|all)>/gi;

/** Words with each token written as the name this client holds, else "someone", and the room's as @all. */
function withNames(words: string, names: ReadonlyMap<string, string>): string {
    return words.includes("<@")
        ? words.replace(pendingTokenPattern, (_token, key: string) => key.toLowerCase() === "all" ? "@all" : `@${names.get(key.toLowerCase()) ?? "someone"}`)
        : words;
}

/**
 * What a message not yet stored draws: the pieces the platform will store for it, read by the
 * client's copy of its grammar, so its formatting shows from the moment it is sent and no marker
 * flashes before the answer. A link, a mark, a formatted line, code and a catalog code are the
 * platform's rule over the body alone, so they are drawn as it will draw them; an alias, or a code
 * while the catalog is not loaded, waits for the platform. Who may be mentioned is the platform's
 * call, made when the message is stored: a chip picked in this send draws as a pending chip, the
 * stored chip's look claiming nothing, since nothing that reads mentions counts it; any other token
 * is the name this client holds, else "someone". Never a mention piece, which would claim an
 * admission the platform has not made, and never the raw token. Where the copy ever reads a body
 * otherwise, the stored pieces replace these when the answer lands.
 *
 * @param body The body as typed.
 * @param names Each person's name this client holds, by alias guid in lower case.
 * @param known The chips picked and the catalog held, where the send has them.
 *
 * @returns The body as pieces.
 */
export function pendingPieces(body: string, names: ReadonlyMap<string, string>, known: PendingKnown = {}): DisplayPiece[] {
    const picked = new Map<string, DisplayPiece>();
    for (const piece of known.mentions ?? []) {
        const key = piece.all === true ? "all" : typeof piece.person_alias_guid === "string" ? piece.person_alias_guid.toLowerCase() : null;
        if (key) {
            picked.set(key, { ...piece, type: "pending-mention" });
        }
    }

    const pieces = formatPieces(body, parseFormat(body), { mentions: picked, emoji: known.emoji ? codesOf(known.emoji) : undefined });
    if (!pieces) {
        return [{ type: "text", text: withNames(body, names) }];
    }

    // A token the send did not pick stays in its words, in code too, so it is written as a name there.
    return pieces.map(piece => (piece.type === "text" || piece.type === "code_block") && piece.text.includes("<@")
        ? { ...piece, text: withNames(piece.text, names) }
        : piece);
}

/**
 * A quoted message's words on one line, as its body draws them: a mention as the name, a glyph as
 * the glyph, a link as its address without the scheme; never a token or a shortcode the message
 * shows as something else. Every quote reads it through quoteLine.
 *
 * @param message The quoted message's pieces and body.
 *
 * @returns The words, blank for a message of files alone.
 */
export function quoteWords(message: { pieces?: readonly DisplayPiece[] | null, body?: string | null }): string {
    const text = message.pieces?.length
        ? message.pieces.map(piece => {
            if (piece.type === "emoji" && typeof piece.emoji === "string" && piece.emoji) {
                return piece.emoji;
            }
            return piece.type === "link" ? piece.text.replace(/^https?:\/\//i, "") || piece.text : piece.text;
        }).join("")
        : message.body ?? "";

    return text.replace(/\s+/g, " ").trim();
}

export { plainAddress } from "./formatGrammar.partial";

/**
 * Whether a piece mentions the whole room. The platform marks the room's mention as such when it
 * admits it, and nothing else does, so a piece's text never makes one.
 *
 * @param piece A piece of a message's body.
 *
 * @returns True for the room's mention, @all.
 */
export function isRoomMention(piece: Readonly<Record<string, unknown>>): boolean {
    return piece.type === "mention" && piece.all === true;
}

/**
 * A live change to a message held: an edit, a delete, a moderator's change of visibility, or its
 * link's preview arriving, going or removed.
 */
export type MessageChangeEvent = "message.edited" | "message.deleted" | "message.visibility" | "message.preview";

/**
 * Whether a live event is a change to a message held.
 *
 * @param event The live event's name.
 *
 * @returns True for an edit, a delete, a change of visibility or a link's preview.
 */
export function isMessageChange(event: string): event is MessageChangeEvent {
    return event === "message.edited" || event === "message.deleted" || event === "message.visibility" || event === "message.preview";
}

/** The fields stated by each change, for held messages and pages still on the way. */
export function changedFields(event: string, payload: unknown): Partial<TimelineMessage> | null {
    if (event === "message.edited") {
        const edited = payload as MessageEditedEvent;
        return { body: edited.body, pieces: edited.pieces ?? null, edited_at: edited.edited_at };
    }
    if (event === "message.preview") {
        return { metadata: (payload as MessagePreviewEvent).metadata ?? null };
    }
    if (event === "message.deleted") {
        return { deleted_at: (payload as MessageDeletedEvent).deleted_at, body: null, pieces: null, blocks: null, attachments: null, metadata: null };
    }
    if (event === "message.pinned") {
        return { pinned_at: (payload as MessagePinnedEvent).pinned_at ?? null };
    }
    if (event === "message.visibility") {
        const changed = payload as MessageVisibilityEvent;
        const withBody = changed.body !== undefined
            ? { ...(changed.helped !== undefined ? { helped: changed.helped } : {}), body: changed.body, pieces: changed.pieces ?? null, blocks: changed.blocks ?? null, attachments: changed.attachments ?? null }
            : {};
        return {
            visibility: changed.state,
            visibility_notice: changed.notice,
            ...(changed.state === "visible" ? withBody : { body: null, pieces: null, blocks: null, attachments: null, metadata: null })
        };
    }
    return null;
}

/** A withdrawal always wins over words from a different field or an older copy. */
export function withoutWithdrawnWords<T extends TimelineMessage>(message: T): T {
    if (message.deleted_at || (message.visibility !== undefined && message.visibility !== "visible")) {
        Object.assign(message, { body: null, pieces: null, blocks: null, attachments: null, metadata: null });
    }
    return message;
}

/** Change the held object in place so an open sheet or quote follows it too. */
export function applyMessageChange(message: TimelineMessage, event: MessageChangeEvent, payload: unknown, fields = changedFields(event, payload), mask = platformMask): void {
    withoutWithdrawnWords(Object.assign(message, fields));
    maskHeld([message], mask);
}

/**
 * Whether a message belongs on the channel's timeline: a root, or a reply also shown in the
 * channel. A reply shown only in its thread is the thread panel's.
 */
export function isTimelineMessage(message: Pick<TimelineMessage, "parent_id" | "shown_in_channel">): boolean {
    return message.parent_id === null || message.parent_id === undefined || message.shown_in_channel === true;
}

/**
 * Combines what is held for a message with a newer copy of it. A page can have been read
 * before an edit or a delete that has already arrived live, so an edit held is kept over an
 * older body and a delete held is never undone. A live copy lacks the sender's name, so a field
 * the newer copy does not carry keeps what is held.
 */
export function combine(held: TimelineMessage, incoming: TimelineMessage): TimelineMessage {
    const result: TimelineMessage = { ...held };

    for (const [key, value] of Object.entries(incoming)) {
        if (value !== undefined) {
            (result as Record<string, unknown>)[key] = value;
        }
    }

    // A new identity read can restore the sender or put them on the Ban List.
    if (incoming.sender_listed !== undefined && !incoming.sender_is_inactive) {
        delete result.sender_is_inactive;
    }

    // A full page omits a withdrawn thank you. A send answer and its echo say
    // nothing about later changes and must not clear them.
    if (incoming.visibility !== undefined) {
        if (held.helped && !incoming.helped) {
            delete result.helped;
        }
        if (held.helped_by && !incoming.helped_by) {
            result.helped_by = null;
        }
    }

    // Whether a message is withheld for a block is each copy's own say, since the platform marks only
    // a withheld one: a newer copy without the mark, read after an unblock, shows it again.
    if (held.blocked && !incoming.blocked) {
        delete result.blocked;
    }

    // A copy withheld for a block is final about its words, as a delete is: an edit held from before
    // never puts them back.
    const isNewerEditHeld = !held.blocked && !incoming.blocked && !!held.edited_at && (!incoming.edited_at || incoming.edited_at < held.edited_at);
    if (isNewerEditHeld) {
        result.body = held.body;
        result.pieces = held.pieces;
        result.edited_at = held.edited_at;
    }

    if (held.deleted_at) {
        result.deleted_at = held.deleted_at;
    }
    // A send answer leaves visibility out, so the merge above keeps a hide already heard.
    withoutWithdrawnWords(result);
    return result;
}

/**
 * The name of each person seen sending among the messages held, so a mention in a message not yet
 * stored can show who it names without asking the platform. Only such a row is given it: it is
 * made anew with every message held, and would draw again every row it was handed to.
 *
 * @param messages The messages held.
 *
 * @returns The names, by alias guid in lower case.
 */
export function senderNamesOf(messages: readonly TimelineMessage[]): ReadonlyMap<string, string> {
    const names = new Map<string, string>();
    for (const message of messages) {
        if (message.person_alias_guid && message.sender_nick_name) {
            names.set(message.person_alias_guid.toLowerCase(), [message.sender_nick_name, message.sender_last_name].filter(part => !!part).join(" "));
        }
    }
    return names;
}
