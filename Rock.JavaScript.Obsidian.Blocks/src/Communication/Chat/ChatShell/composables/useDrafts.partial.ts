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
// Drafts: what the person typed and has not sent, one for each place a composer types into, a
// conversation, a thread, or the people a New message is for. The box draws its place's draft and writes every change back here,
// so text typed in one room never shows in another, and coming back finds it as it was left.
//
// A draft is the box's wire text and the chips drawn in it, each with the name and photo it was
// chosen with, so the box draws it again exactly. It is kept on this device for the signed-in
// person across a reload: read the first time its place is asked for, so it is there on the
// box's first frame, and written once typing pauses or the page goes, never on each keystroke.
// Send moves the words under their retry key in the same record before the box empties. Words
// to people with no conversation open stay in their draft instead, with the key they were sent under.
//
// Rock marks the current owner at sign-in. Keep only that person's drafts, even when Back
// shows a page opened by someone else. Seeing no mark clears every draft on this device.
// Storage that is missing, blocked or full keeps drafts for the page only.
//
// Two tabs of the same person share the device's drafts. Each tab hears the other's writes and
// shows them in any box not being typed in, so a draft sent in one is never left to send again
// in the other. Every change is made to what the device holds that moment, heard of or not, so neither
// tab's words are lost; what a full device would not take is made again, over what it holds by then.
// The messages that did not go are the device's too, those refused for good among them: one that fails
// in a tab shows in every tab, and one sent or deleted in a tab goes from every tab.
import { reactive, ref, shallowReactive } from "vue";
import { DisplayPiece, PendingMessage, PersonRow } from "../types.partial";
import { closedGateOf } from "../errors.partial";
import { mentionKey, tokenPattern } from "../messageCopy.partial";
import { quoteKey } from "./useMessageActions.partial";

// #region Types

/** Only a pending request locks the box and holds returned words for the next draft. */
type DraftSchedule =
    | { invalidAt: string, sendAt?: never, asked?: never, returned?: never }
    | { invalidAt?: never, sendAt: string, asked?: never, returned?: never }
    | { invalidAt?: never, sendAt: string, asked: { id: string, body: string }, returned?: string };

/** What a box holds for one place. */
export type ComposerDraft = {
    /** The wire text, a mention written as its token, <@guid> or <@all>. */
    text: string;

    /** The time chosen for these words, even if the clock skipped it. */
    later?: DraftSchedule;

    /** A mention piece for each chip drawn in the box, which the box draws its token with. */
    mentions: DisplayPiece[];

    /** A thread reply's choice to show it in the conversation too; kept for the page, never written to the device. */
    isAlsoSent: boolean;

    /** The send these words had no answer to, kept so the same words to the same people go under the same key. */
    attempt?: Attempt;

    /** The people these words are for and nobody else, once a message before them was refused because others had joined. */
    people?: PersonRow[];

    /** Where a bot's words go and when, which they were written for. A conversation's have their place alone. */
    plan?: DraftPlan;
};

/** The channel a bot's words were written for, and the time chosen for them on the organization's clock. */
export type DraftPlan = { channelId: string | null, at: string | null };

/** One send of a New message's words: its key, the words it stands for, the place of the people it was to, their names, and the people themselves, for a list that has no row for them. */
export type Attempt = { key: string, body: string, to: string, names: string, people?: PersonRow[] };

/** The part of the browser's storage drafts use, every call of which may throw. */
export type DraftStorage = {
    readonly length: number;
    key: (index: number) => string | null;
    getItem: (key: string) => string | null;
    setItem: (key: string, value: string) => void;
    removeItem: (key: string) => void;
};

/** Everything drafts reach outside themselves. */
export type DraftsDependencies = {
    /** The device's storage, or null where the browser has none. */
    storage: DraftStorage | null;

    tenantId: string;
    personAliasGuid: string;

    /** Rock's current login. Only its owner may keep or restore drafts. */
    signInMark: (() => { owner: string, kept: boolean } | null) | null;

    /**
     * The page, whose leaving writes what typing has not yet paused for, and whose storage
     * events carry another tab's writes.
     */
    window?: { addEventListener: (type: string, listener: (event: unknown) => void) => void, removeEventListener: (type: string, listener: (event: unknown) => void) => void };

    now?: () => number;

    /** Another tab's message was refused because others had joined: what this tab holds for that conversation beside its words is for these people. */
    onKeptFor?: (channelId: string, people: PersonRow[]) => void;

    /** Another tab changed what the device holds of a place: the messages there that have not gone, all of them. */
    onUnsent?: (place: string, sends: SavedSend[]) => void;
};

/**
 * Whose words a change leaves at a place, which every change says. The person put them in the box here,
 * by typing, sending or choosing these people for them: this page's, whatever stood there. Nothing was put
 * there: still whoever's they were. Words that came back were put after those there: this page's behind
 * its own or none, and behind another's nobody's, so neither page moves them from under the other.
 */
type Writer = "here" | "kept" | "returned";

/** Only the person's own words, the fields needed to retry them, and what a refusal for good said. */
export type SavedSend = Pick<PendingMessage, "localId" | "channelId" | "body" | "parentId" | "isShownInChannel" | "quotedMessageId" | "quoteKind" | "mentions" | "people" | "isGuest" | "refusal" | "anchorAt"> & {
    at: number;
    hadMedia: boolean;

    /** Its last try failed. Without it the send may still be on its way in another tab. */
    isFailed?: boolean;

    /** Whether it was refused because others had joined, which the person's other tabs hear of before it goes. Said from the start, so a full device has room for the answer. */
    isPeopleChanged?: boolean;
};

type SendAction = "submit" | "keep" | "remove";

/** What naming people again needs of them, and drawing them. */
function savedPeople(people: PersonRow[]): PersonRow[] {
    return people.map(({ person_alias_guid, nick_name, last_name, avatar_url }) => ({ person_alias_guid, nick_name, last_name, avatar_url }));
}

/** Keep the retry arguments, never the quote preview, file links or a GIF's token. */
function savedSend(row: PendingMessage, at: number): SavedSend {
    const { localId, channelId, body, parentId, isShownInChannel, quotedMessageId, quoteKind, isGuest } = row;
    const mentions = row.mentions?.map(({ type, text, all, person_alias_guid }) => ({ type, text, all, person_alias_guid }));
    const people = row.people && savedPeople(row.people);
    const saved = { localId, channelId, body, parentId, isShownInChannel, quotedMessageId, quoteKind, mentions, people, isGuest, at, hadMedia: !!row.attachments?.length };
    if (row.status !== "failed") {
        return saved;
    }
    // An ended session or a closed chat refused the page, not the words, which the next page may send.
    const refusal = row.refusal && row.refusal.severity !== "session" && closedGateOf(row.refusal.code) === null ? row.refusal : undefined;
    return { ...saved, isFailed: true, refusal, anchorAt: refusal && row.anchorAt };
}

/** The drafts a shell holds. */
export type Drafts = {
    /** Whether any place holds words not sent, here or on the device. It moves only as the first words come or the last go. */
    readonly hasWords: boolean;

    /** Whether a conversation's own box holds words not sent, here or on the device; reactive, asked by its row. Its threads' boxes are their own. */
    isWritten: (channelId: string) => boolean;

    /** Whether a reload finds all of it again. Without storage, or with words or a send a full device would not take, it lasts for the page. */
    readonly isKept: boolean;

    /** Restore sends before the first page can confirm them, each once: one still in its people's draft too leaves it. */
    unsent: () => SavedSend[];

    /** The unanswered send of a place's words as they are now, on the device where it keeps them, whichever tab made or ended it. */
    attempt: (place: string) => Attempt | undefined;

    /** The unanswered sends to people whose words still wait, changed since or not. */
    attempts: () => Attempt[];

    /** Puts a send's key with its place's words, at once, before it leaves. */
    startAttempt: (place: string, attempt: Omit<Attempt, "to">) => void;

    /** Takes sent words out of a place's draft, unless their key is no longer there. */
    settle: (place: string, key: string) => void;

    /** Ends a send that was refused, or that the person has been told of: its words stay, to go under a key of their own. */
    release: (place: string, key: string) => void;

    /**
     * Changes where a place's words go, or when, on the device at once. A send of them on its way elsewhere
     * no longer stands for them. Words another tab has since written to go elsewhere are shown and left as they are.
     */
    setPlan: (place: string, change: Partial<DraftPlan>) => void;

    /** A message reached the page under this key, so the words waiting under it were sent. */
    landed: (key: string) => void;

    /** Takes one place's words to another, after what waits there. */
    move: (from: string, to: string) => void;

    /** Whether a place's words are this page's own: written here, or found on the device when it loaded. Any others are another tab's, which may still be writing them. */
    isOwn: (place: string) => boolean;

    /** The people whose waiting words are this page's own, by alias in lower case, each set of them once. */
    peopleWritten: () => string[][];

    /** Move words out of the box, keep a separate direct message or how one failed, or retire one key. */
    updateSend: (row: PendingMessage, action: SendAction) => void;

    /** Whether a send still waits: false once another tab sent or deleted it, which took it off the device. */
    holdsSend: (row: PendingMessage) => boolean;

    /** What stands in the boxes of a refused message's conversation was written for its people, and stays theirs until it is sent or deleted. */
    keepFor: (row: PendingMessage) => void;

    /** The people that what waits on the device for a conversation is for, whichever tab wrote it, or undefined where nothing there names any. */
    peopleWaiting: (channelId: string, parentId?: number) => PersonRow[] | undefined;

    /** Forget drafts no longer owned by the current login. */
    checkOwner: () => void;

    /** The draft of a place, read from the device the first time the place is asked for. */
    of: (place: string) => ComposerDraft;

    /** Keep the choice with the draft before a request can leave the page. */
    setLater: (place: string, later: ComposerDraft["later"]) => void;

    /** Shows a place as the device has it now, which a storage event may still be bringing. */
    refresh: (place: string) => void;

    /** Resolve only the request still held here and on this device. */
    finishLater(place: string, id: string, outcome: "accepted" | "refused" | "stop"): void;

    /** A read can confirm a request even when its conversation is closed. */
    confirmLater(ids: Set<string>): void;

    /** Persist pending words before a live permission change removes the editor. */
    flush: () => void;

    /** The box's text changed: kept at once, written to the device once typing pauses. */
    write: (place: string, text: string) => void;

    /** A chip was drawn in a place's box, with the name and photo it is drawn with. */
    addMention: (place: string, piece: DisplayPiece) => void;

    /** A thread reply's choice to also send to the conversation changed, or came back with refused text. */
    setAlsoSent: (place: string, isAlsoSent: boolean) => void;

    /** Puts held text after what a place's box holds, a blank line between, as refused text comes back. */
    append: (place: string, text: string) => void;

    /** Writes what is waiting and stops listening to the page. */
    stop: () => void;
};

/** A place's record, as the device keeps it. */
type StoredDraft = Omit<ComposerDraft, "isAlsoSent"> & {
    unsent?: SavedSend[];

    /** The write its words came by: the page that made it, and which of that page's it was. */
    stamp?: string;

    /** When it was last written, in milliseconds. */
    at: number;
};

/** One change to a place's record, made to whatever stands there, and whose words it leaves. None said, whoever's they were. */
type Edit = (record: StoredDraft) => Writer | void;

/** A place's box in this page. */
type DraftBox = {
    /** What it shows; reactive, so the box follows it. */
    draft: ComposerDraft;

    /** The record this page last knew the device to hold. */
    seen: StoredDraft;

    /** The words typing began from, until what was typed is written. */
    from?: string;

    /** The changes the device would not take, made again over what it holds at the next write. */
    edits: Edit[];
};

// #endregion Types

/** How long typing must pause before a draft is written; an estimate, a little past a keystroke gap. */
const writeDelayMs = 300;

/** How long a draft is kept on the device, so a room never visited again does not hold it forever. */
const keptForMs = 30 * 24 * 60 * 60 * 1000;

/** How many drafts a person keeps on the device; the oldest go first. */
const keptAtMost = 50;

/** Every draft's storage key starts with this, so a sign-out can find them all. */
const draftPrefix = "rock-chat:draft:";

/** The key of a person's mark starts with this, which no page of an earlier version clears as a draft it does not know. */
const markPrefix = "rock-chat:draft-mark:";

/** A New message's place starts with this, so it is never taken for a conversation's. */
const peoplePrefix = "people:";

/** A bot's place starts with this, so chat never counts its words among the person's own. */
const botPrefix = "bot:";

/** The place the Chat Bots page types into for a bot, by its key. */
export function botPlace(idKey: string): string {
    return botPrefix + idKey;
}

/** Whether words are written for the same channel and time. */
function isSamePlan(one: DraftPlan | undefined, other: DraftPlan | undefined): boolean {
    return (one?.channelId ?? null) === (other?.channelId ?? null) && (one?.at ?? null) === (other?.at ?? null);
}

/**
 * Where a box's words go once the device's are taken: theirs, with words there. An empty place on
 * the device holds none, so the box keeps its channel, and its time unless that went with words.
 */
function planAfter(draft: ComposerDraft, saved: StoredDraft): DraftPlan | undefined {
    if (saved.text.trim() || saved.plan) {
        return saved.plan;
    }

    return draft.plan && draft.text.trim() ? { ...draft.plan, at: null } : draft.plan;
}

/**
 * The place New message types into for the people chosen, the same in whatever order they were.
 *
 * @param people The people it is for.
 *
 * @returns The place.
 */
export function peoplePlace(people: ReadonlyArray<Pick<PersonRow, "person_alias_guid">>): string {
    return peoplePrefix + people.map(person => person.person_alias_guid.toLowerCase()).sort().join(",");
}

function noRecord(): StoredDraft {
    return { text: "", mentions: [], at: 0 };
}

/** The chips of both, each person's once, as the first has it. */
function named(ours: DisplayPiece[], theirs: DisplayPiece[]): DisplayPiece[] {
    const keys = new Set(ours.map(mentionKey));
    return [...ours, ...theirs.filter(piece => !keys.has(mentionKey(piece)))];
}

export function joined(...parts: string[]): string {
    return parts.filter(part => part.trim() !== "").join("\n\n");
}

/** What words say past others they began with, or all of them where they began otherwise. */
function beyond(text: string, start: string): string {
    return text === start ? "" : start.trim() && text.startsWith(`${start}\n\n`) ? text.slice(start.length + 2) : text;
}

/** This tab's words and another's written since the two last agreed, every word of both and each once. */
function together(ours: string, theirs: string, agreed: string): string {
    if (ours === agreed) {
        return theirs;
    }
    const more = beyond(theirs, agreed);
    // From the same words, one that only typed on holds the other's. From nothing, words that begin alike are still two.
    const holds = (one: string, other: string): boolean => one === other || one.startsWith(agreed.trim() ? other : `${other}\n\n`);
    if (!ours.trim() || holds(more, ours)) {
        return more;
    }
    return holds(ours, more) ? ours : joined(ours, more);
}

/**
 * Makes the drafts of one person in one church.
 *
 * @param dependencies What drafts reach outside themselves.
 *
 * @returns The drafts.
 */
export function createDrafts(dependencies: DraftsDependencies): Drafts {
    const now = dependencies.now ?? Date.now;

    // Without a way to read the owner, keep drafts in memory only.
    const storage = dependencies.signInMark ? dependencies.storage : null;
    const tenantPrefix = `${draftPrefix}${dependencies.tenantId.toLowerCase()}:`;
    const person = dependencies.personAliasGuid.toLowerCase();
    const personPrefix = `${tenantPrefix}${person}:`;
    /** Written with the first draft, so a page can tell a draft deleted in another tab from storage emptied under them both. It goes with the person's drafts. */
    const markKey = markPrefix + person;
    const ownsDrafts = (): boolean => dependencies.signInMark?.()?.owner === person;

    /** Each place's box, once asked for or written. */
    const boxes = new Map<string, DraftBox>();

    /**
     * The places holding words, those not opened yet included. A row asks of its own place alone and
     * the rest only whether there is one, so a key typed draws nothing past the first and the last.
     */
    const written = shallowReactive(new Set<string>());
    const hasWords = ref(false);

    /** This page's name in the stamps of what it writes, the count that makes each its own, and the stamps found at New message's places as it loaded. */
    const page = `${Math.random().toString(36).slice(2)}:`;
    let writes = 0;
    const found = new Map<string, string>();
    let isDeviceCounted = false;
    let confirmed = new Set<string>();

    /** Where each unanswered send's words were, by its key, so a message landing is matched without reading the device. */
    const attemptPlaces = new Map<string, string>();

    /** The refusals for people who had joined that this tab made or was told of, by the send's key. */
    const peopleChanges = new Set<string>();

    /** The mark the device's storage had when last looked at. Another there, or none, says it was emptied since. */
    let storageMark = "";

    let writeTimer: ReturnType<typeof setTimeout> | null = null;

    checkOwner();
    noteEmptied();
    for (const place of devicePlaces(peoplePrefix)) {
        const record = storedAt(place);
        if (record) {
            found.set(place, stampOf(record));
        }
    }

    dependencies.window?.addEventListener("pagehide", writeWaiting);
    // Going to another window or tab writes at once, so a send from there never crosses words waiting here.
    dependencies.window?.addEventListener("blur", writeWaiting);
    dependencies.window?.addEventListener("storage", onStorage);

    // #region Functions

    function checkOwner(): void {
        const owner = dependencies.signInMark?.()?.owner;
        if (storage) {
            const keep = owner && `${tenantPrefix}${owner}:`;
            keysStartingWith(draftPrefix).filter(key => !keep || !key.startsWith(keep)).forEach(remove);
            keysStartingWith(markPrefix).filter(key => !owner || key !== markPrefix + owner).forEach(remove);
        }
        if (dependencies.signInMark && owner !== person) {
            boxes.forEach(box => {
                Object.assign(box, { seen: noRecord(), from: undefined, edits: [] });
                Object.assign(box.draft, { text: "", mentions: [], later: undefined, attempt: undefined, people: undefined, plan: undefined });
            });
            written.clear();
            found.clear();
            hasWords.value = false;
        }
    }

    /** Every change of a place's words comes here. */
    function noteWords(place: string, text: string): void {
        // A bot's words wait on their own page, and hold up nothing of chat's.
        if (place.startsWith(botPrefix)) {
            return;
        }
        if (/\S/.test(text)) {
            written.add(place);
        }
        else {
            written.delete(place);
        }
        hasWords.value = written.size > 0;
    }

    /** Counts the words the device holds for places not opened here, once, the first time anyone asks. */
    function countDevice(): void {
        if (isDeviceCounted || !ownsDrafts()) {
            return;
        }

        isDeviceCounted = true;
        for (const place of devicePlaces()) {
            const record = storedAt(place);
            noteAttempt(record?.attempt);
            if (!boxes.has(place)) {
                noteWords(place, record?.text ?? "");
            }
        }
    }

    function noteAttempt(attempt: Attempt | undefined): void {
        if (attempt) {
            attemptPlaces.set(attempt.key, attempt.to);
        }
    }

    function boxOf(place: string): DraftBox {
        let box = boxes.get(place);
        if (!box) {
            box = { draft: reactive({ text: "", mentions: [], isAlsoSent: false }), seen: storedAt(place) ?? noRecord(), edits: [] };
            boxes.set(place, box);
            show(place, box, box.seen);
        }
        return box;
    }

    /** Draws a place's record in its box, touching only what changed. */
    function show(place: string, { draft }: DraftBox, record: StoredDraft): void {
        const { text, later, attempt, people } = record;
        const next = { plan: planAfter(draft, record), text, mentions: named(draft.mentions, record.mentions), later, attempt, people };
        for (const [part, value] of Object.entries(next)) {
            if (JSON.stringify(draft[part as keyof ComposerDraft]) !== JSON.stringify(value)) {
                Object.assign(draft, { [part]: value });
            }
        }
        noteAttempt(attempt);
        noteWords(place, text);
        if (later?.asked && confirmed.has(later.asked.id)) {
            finishLater(place, later.asked.id, "accepted");
        }
    }

    /** The changes made here that the device has not got: those it had no room for, and what was typed since. */
    function editsOf(place: string): Edit[] {
        const box = boxes.get(place);
        if (!box || box.from === undefined) {
            return box?.edits ?? [];
        }
        const { from, draft } = box;
        const typed = { ...draft };
        return [...box.edits, record => type(record, from, typed)];
    }

    /** A place's record with this page's changes made to it, over what the device holds this moment, whether or not that was heard of. */
    function latest(place: string, ...more: Edit[]): StoredDraft {
        noteEmptied();
        return edited(place, [...editsOf(place), ...more]);
    }

    function edited(place: string, edits: Edit[]): StoredDraft {
        const record = canStore() ? storedAt(place) ?? noRecord() : { ...boxes.get(place)?.seen ?? noRecord() };
        for (const edit of edits) {
            const stamp = record.text.trim() ? stampOf(record) : "";
            const writer = edit(record) ?? "kept";
            if (!record.text.trim()) {
                Object.assign(record, { attempt: undefined, people: undefined });
            }
            else if (stamp && (writer === "kept" || writer === "returned" && isOwnStamp(place, stamp))) {
                record.stamp = stamp;
            }
            else {
                record.stamp = `${stamp && writer === "returned" ? "nobody:" : ""}${page}${++writes}`;
            }
        }
        record.unsent = record.unsent?.length ? record.unsent : undefined;
        // a chip deleted from the box is not kept
        record.mentions = named(boxes.get(place)?.draft.mentions ?? [], record.mentions).filter(piece => isNamedIn(record, piece));
        return record;
    }

    /** The one way a place changes: on its latest record, which is then written and shown. */
    function change(place: string, ...more: Edit[]): void {
        const box = boxOf(place);
        const record = latest(place, ...more);
        const edits = [...editsOf(place), ...more];
        box.from = undefined;
        if (canStore()) {
            put(place, box, record, edits);
        }
        else if (storage) {
            box.edits = edits;
        }
        else {
            box.seen = record;
        }
        show(place, box, record);
    }

    /** Writes a record. What a full device would not take waits with its box, to be made again over what the device holds then. */
    function put(place: string, box: DraftBox, record: StoredDraft, edits: Edit[]): void {
        const held = storedAt(place);
        box.edits = [];
        if (!store(place, record, held)) {
            const isHeld = ({ localId }: SavedSend): boolean => !!held?.unsent?.some(send => send.localId === localId);
            const added = record.unsent?.filter(send => !isHeld(send)) ?? [];
            const rest = { ...record, unsent: record.unsent?.filter(isHeld) };
            // Whether the record there offers words sent, deleted or meant for elsewhere. Offered twice they can be
            // deleted, and gone they cannot be had back, so one that holds another message stays.
            const isStale = !!held && !rest.unsent?.length && (added.length > 0 || !!held.unsent?.length || !record.text.trim()
                || held.attempt?.key !== record.attempt?.key || held.later?.asked?.id !== record.later?.asked?.id || !isSamePlan(held.plan, record.plan));
            if (added.length && store(place, rest, held)) {
                box.edits = [restored({ ...noRecord(), unsent: added })];
            }
            else if (record.people && held?.text.trim() && !held.people) {
                // Words for some people alone are there with their people, or not at all.
                store(place, { ...noRecord(), unsent: rest.unsent }, held);
                box.edits = [restored({ ...record, unsent: added })];
            }
            else if (isStale) {
                // Some browsers count the old record against the new one until it is gone.
                remove(personPrefix + place);
                box.edits = store(place, record, null) ? [] : [restored(store(place, rest, null) ? { ...noRecord(), unsent: added } : record)];
            }
            else {
                box.edits = edits;
            }
        }
        box.seen = box.edits.length ? storedAt(place) ?? noRecord() : record;
        // What did not fit may, now that there is room.
        if (Array.from(boxes.values()).some(other => other.edits.length) && JSON.stringify(storedAt(place)).length < JSON.stringify(held).length) {
            writeWaiting();
        }
    }

    /** Writes one place's record, or removes one that holds nothing. False where the device would not take it. */
    function store(place: string, record: StoredDraft, held: StoredDraft | null): boolean {
        const key = personPrefix + place;
        if (!record.text.trim() && !record.unsent?.length) {
            if (held) {
                remove(key);
            }
            return true;
        }
        if (held && JSON.stringify({ ...noRecord(), ...record, at: 0 }) === JSON.stringify({ ...noRecord(), ...held, at: 0 })) {
            return true;
        }
        record.at = now();
        try {
            storage?.setItem(key, JSON.stringify(record));
        }
        catch {
            return false;
        }
        if (!storageMark) {
            markStorage();
        }
        if (!held) {
            // The oldest go first once there are too many, but never one with a message that was not sent.
            const kept = devicePlaces().flatMap(other => {
                const { at, unsent } = storedAt(other) ?? {};
                return at === undefined ? [] : [{ other, at, hasUnsent: !!unsent?.length }];
            });
            kept.filter(({ hasUnsent }) => !hasUnsent).sort((a, b) => a.at - b.at).slice(0, Math.max(0, kept.length - keptAtMost))
                .forEach(({ other }) => remove(personPrefix + other));
        }
        return true;
    }

    /**
     * Storage emptied under an open page deletes nothing the page has: each box puts back at once what it last
     * knew to be there. The mark it leaves names those places, whose words another page may have sent by the
     * time this one looks, so each comes back from one page alone.
     */
    function noteEmptied(): void {
        if (!canStore()) {
            return;
        }
        const mark = storage?.getItem(markKey) ?? "";
        const earlier = storageMark;
        storageMark = mark;
        const back = mark.split(" ").slice(1);
        const missed = earlier && mark !== earlier ? Array.from(boxes).filter(([place]) => !back.includes(place)) : [];
        if (missed.length) {
            missed.forEach(([, box]) => box.edits = [restored(box.seen), ...box.edits]);
            markStorage([...back, ...missed.map(([place]) => place)]);
            writeWaiting();
        }
    }

    function markStorage(back: string[] = []): void {
        const mark = [Math.random().toString(36).slice(2), ...back].join(" ");
        try {
            storage?.setItem(markKey, mark);
            storageMark = mark;
        }
        catch {
            // Intentionally ignored: a full device gets its mark with a later write.
        }
    }

    // #region Edits

    /** Takes a box's words from what they were to what they are now, beside whatever another tab wrote since. */
    function type(record: StoredDraft, from: string, { text: to, plan, later, people }: Pick<ComposerDraft, "text" | "plan" | "later" | "people">): Writer | void {
        const { text, attempt, later: theirs } = record;
        if (to === from) {
            return text === to ? "here" : "kept";
        }
        // the people they were written for go with the words, though another tab cleared the box meanwhile
        record.people ??= to.trim() ? people : undefined;
        if (!text.trim() || !isSamePlan(record.plan, plan)) {
            // A send stands for words going where it went, never for the same ones going elsewhere.
            Object.assign(record, { text: to, plan, later: later?.asked ? undefined : later, attempt: undefined });
            return "here";
        }
        if (theirs?.asked) {
            // a request is for the words it was asked with alone
            record.later = { ...theirs, returned: joined(beyond(beyond(to, theirs.asked.body), from), theirs.returned ?? "") };
            return;
        }
        // a first message on its way stays at the head, where its answer takes it out
        record.text = attempt ? together(text, to, from) : together(to, text, from);
        record.attempt = to.trim() ? attempt : undefined;
        return record.text === text ? "kept" : record.text === to ? "here" : "returned";
    }

    /** Takes sent words off the head of those waiting, which stand behind a request that is out. */
    function takeOut(record: StoredDraft, body: string): void {
        if (record.later?.asked) {
            record.later = { ...record.later, returned: beyond(record.later.returned ?? "", body) };
        }
        else {
            record.text = beyond(record.text, body);
        }
    }

    /** A request goes out for the words it was asked with, and any others wait behind it. */
    function ask(record: StoredDraft, later: DraftSchedule & { asked: object }): void {
        takeOut(record, later.asked.body);
        const rest = record.later?.asked ? record.later.returned ?? "" : record.text;
        Object.assign(record, { text: later.asked.body, later: { ...later, returned: joined(later.returned ?? "", rest) } });
    }

    /** Puts back a record the device lost, or never had room for. */
    function restored(mine: StoredDraft): Edit {
        return record => {
            const writer = type(record, "", mine);
            const { later } = mine;
            if (later?.asked && !record.later?.asked) {
                ask(record, later);
            }
            else if (later?.returned && record.later?.asked) {
                record.later = { ...record.later, returned: together(record.later.returned ?? "", later.returned, "") };
            }
            record.attempt ??= mine.attempt;
            record.people ??= mine.people;
            record.unsent = [...record.unsent ?? [], ...(mine.unsent ?? []).filter(({ localId }) => !record.unsent?.some(send => send.localId === localId))];
            return writer;
        };
    }

    // #endregion Edits

    /** Whether the device can be asked: it has storage, which the browser lets be read, and the sign-in is this person's. */
    function canStore(): boolean {
        try {
            storage?.getItem(markKey);
            return !!storage && ownsDrafts();
        }
        catch {
            return false;
        }
    }

    /** The stamp of a place's words. A draft from before there were any has the time it was written. */
    function stampOf(draft: StoredDraft): string {
        return draft.stamp ?? String(draft.at);
    }

    function isOwnStamp(place: string, stamp: string): boolean {
        return stamp.startsWith(page) || !!stamp && stamp === found.get(place);
    }

    function isOwn(place: string): boolean {
        const record = latest(place);
        return !!record.text.trim() && isOwnStamp(place, stampOf(record));
    }

    function attemptOf(place: string): Attempt | undefined {
        const { attempt } = latest(place);
        return attempt?.to === place && (!dependencies.signInMark || ownsDrafts()) ? attempt : undefined;
    }

    function settle(place: string, key: string): void {
        if (attemptOf(place)?.key !== key) {
            return;
        }
        change(place, record => {
            if (record.attempt?.key === key) {
                // Words taken to these people while it was on its way were put after it.
                record.text = beyond(record.text, record.attempt.body);
                // The time was for the words sent, and the channel stays for the next.
                record.plan = record.plan && !record.text ? { ...record.plan, at: null } : record.plan;
                record.attempt = undefined;
            }
        });
    }

    function release(place: string, key: string): void {
        if (attemptOf(place)?.key === key) {
            change(place, record => void (record.attempt = record.attempt?.key === key ? undefined : record.attempt));
        }
    }

    /** What the device holds for a place, or null. One too old is removed as it is read. */
    function storedAt(place: string): StoredDraft | null {
        let value: string | null = null;
        try {
            value = canStore() ? storage?.getItem(personPrefix + place) ?? null : null;
        }
        catch {
            // Intentionally ignored: blocked storage only means the draft is not on this device.
        }

        const record = value ? parse(value) : null;
        if (value && (!record || record.at < now() - keptForMs)) {
            remove(personPrefix + place);
            return null;
        }
        if (record?.unsent) {
            record.unsent = record.unsent.filter(row => place === quoteKey(row.channelId, row.parentId));
        }
        return record;
    }

    function isDraftSchedule(later: DraftSchedule): boolean {
        if (!later || typeof later !== "object") {
            return false;
        }
        const { invalidAt, sendAt, asked, returned } = later;
        if (invalidAt !== undefined) {
            return typeof invalidAt === "string" && /^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(invalidAt)
                && sendAt === undefined && asked === undefined && returned === undefined;
        }
        if (typeof sendAt !== "string" || !Number.isFinite(Date.parse(sendAt))) {
            return false;
        }
        if (asked === undefined) {
            return returned === undefined;
        }
        return !!asked && typeof asked.body === "string" && typeof asked.id === "string"
            && /^[a-f0-9]{8}(-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i.test(asked.id)
            && (returned === undefined || typeof returned === "string");
    }

    function isPeople(people: unknown): people is PersonRow[] {
        return Array.isArray(people) && people.every(person => typeof person?.person_alias_guid === "string" && (person.nick_name === null || typeof person.nick_name === "string"));
    }

    function isPlan(plan: DraftPlan | undefined): plan is DraftPlan {
        return !!plan && [plan.channelId, plan.at].every(part => part === null || typeof part === "string");
    }

    /** A stored draft, or null for anything else under its key. */
    function parse(value: string): StoredDraft | null {
        try {
            const draft = JSON.parse(value) as Partial<StoredDraft> | null;
            if (typeof draft?.text !== "string" || typeof draft.at !== "number") {
                return null;
            }

            const later = draft.later;
            if (later !== undefined && !isDraftSchedule(later)) {
                return null;
            }
            const unsent = Array.isArray(draft.unsent) ? draft.unsent.filter(row => row && typeof row.body === "string"
                && typeof row.channelId === "string" && typeof row.localId === "string" && typeof row.hadMedia === "boolean"
                && /^[a-f0-9]{8}(-[a-f0-9]{4}){3}-[a-f0-9]{12}$/.test(row.localId)
                && (row.parentId === undefined || Number.isSafeInteger(row.parentId))
                && (row.quotedMessageId === undefined || Number.isSafeInteger(row.quotedMessageId))
                && (row.quoteKind === undefined || row.quoteKind === "reply")
                && (row.people === undefined || isPeople(row.people))
                && (row.refusal === undefined || typeof row.refusal?.code === "string" && typeof row.refusal.severity === "string")
                && (row.anchorAt === undefined || Number.isFinite(row.anchorAt))
                && row.at >= now() - keptForMs && (!row.mentions || Array.isArray(row.mentions))) : undefined;
            const attempt = draft.attempt && [draft.attempt.key, draft.attempt.body, draft.attempt.to, draft.attempt.names].every(part => typeof part === "string")
                ? { ...draft.attempt, people: isPeople(draft.attempt.people) ? draft.attempt.people : undefined } : undefined;
            const people = isPeople(draft.people) ? draft.people : undefined;
            const plan = isPlan(draft.plan) ? draft.plan : undefined;
            const stamp = typeof draft.stamp === "string" ? draft.stamp : undefined;
            return { text: draft.text, later, unsent, attempt, people, plan, stamp, mentions: Array.isArray(draft.mentions) ? draft.mentions : [], at: draft.at };
        }
        catch {
            return null;
        }
    }

    function schedule(): void {
        if (!storage) {
            return;
        }
        if (writeTimer !== null) {
            clearTimeout(writeTimer);
        }
        writeTimer = setTimeout(writeWaiting, writeDelayMs);
    }

    /** Writes every change the device has not got. */
    function writeWaiting(): void {
        if (writeTimer !== null) {
            clearTimeout(writeTimer);
            writeTimer = null;
        }
        noteEmptied();
        boxes.forEach((box, place) => {
            if (box.from !== undefined || box.edits.length) {
                change(place);
            }
        });
    }

    /** Whether the words hold a chip, those behind a request among them. */
    function isNamedIn({ text, later }: Pick<ComposerDraft, "text" | "later">, piece: DisplayPiece): boolean {
        return Array.from(joined(text, later?.returned ?? "").matchAll(tokenPattern)).some(match => match[1].toLowerCase() === mentionKey(piece));
    }

    /** Another tab wrote the device's storage: its words show in every box not being typed in. */
    function onStorage(event: unknown): void {
        const { key = null, newValue = null } = event as { key?: string | null, newValue?: string | null };
        if (!ownsDrafts() || (key !== null && !key.startsWith(personPrefix))) {
            return;
        }

        // What was written then: a send may have come and gone on the device since.
        const told = newValue !== null ? parse(newValue) : null;
        noteAttempt(told?.attempt);
        const refused = told?.unsent?.find(row => row.isPeopleChanged && !row.refusal && row.people && !peopleChanges.has(row.localId));
        // A null key is the whole storage cleared, every draft with it.
        for (const place of key === null ? new Set([...boxes.keys(), ...written]) : [key.slice(personPrefix.length)]) {
            dependencies.onUnsent?.(place, latest(place).unsent ?? []);
            // The words as they are now: this tab may have written, or sent them, since the other did.
            const box = boxes.get(place);
            const record = edited(place, box?.edits ?? []);
            if (!box) {
                noteWords(place, record.text);
                continue;
            }
            box.seen = edited(place, []);
            if (box.from === undefined) {
                show(place, box, record);
            }
            else if (box.draft.text.trim()) {
                // words not written yet here stand in the same box
                box.draft.people ??= record.people;
            }
        }
        if (refused?.people) {
            peopleChanges.add(refused.localId);
            dependencies.onKeptFor?.(refused.channelId, refused.people);
            // the tab it was refused in kept what the device held then, and not what was typed here before this was heard of
            keepWords(Array.from(boxes.keys()).filter(place => isOfChannel(place, refused.channelId)), refused);
        }
    }

    function isOfChannel(place: string, channelId: string): boolean {
        return place === channelId || place.startsWith(`${channelId}/`);
    }

    /** The words at these places stay for the people of a message refused, which tells the other tabs of it. */
    function keepWords(places: string[], { localId, people }: Pick<SavedSend, "localId" | "people">): void {
        for (const place of places) {
            change(place, record => {
                // the first people stand, whoever a later message was for
                record.people ??= people;
                record.unsent = record.unsent?.map(row => row.localId === localId && !row.refusal ? { ...row, isPeopleChanged: true } : row);
            });
        }
    }

    /** The places holding anything of a conversation and its threads, here or on the device. */
    function placesOf(channelId: string): string[] {
        return Array.from(new Set([...devicePlaces(channelId), ...boxes.keys()])).filter(place => isOfChannel(place, channelId));
    }

    function finishLater(place: string, id: string, outcome: "accepted" | "refused" | "stop"): void {
        const shown = boxes.get(place)?.draft;
        if (shown?.later?.asked?.id !== id) {
            return;
        }
        // The time goes with the words it was for. Any put in their place keep it.
        const isTimeKept = outcome === "refused" || outcome === "accepted" && shown.text !== shown.later.asked.body;
        change(place, record => {
            const { later } = record;
            if (later?.asked && later.asked.id === id) {
                record.text = joined(outcome === "accepted" ? beyond(record.text, later.asked.body) : record.text, later.returned ?? "");
                record.later = isTimeKept ? { sendAt: later.sendAt } : undefined;
            }
        });
    }

    function landed(key: string): void {
        const place = attemptPlaces.get(key);
        if (place !== undefined) {
            settle(place, key);
        }
    }

    /** The places the person has something at on the device, whichever tab wrote it, by how they begin. */
    function devicePlaces(prefix = ""): string[] {
        return ownsDrafts() ? keysStartingWith(personPrefix + prefix).map(key => key.slice(personPrefix.length)) : [];
    }

    function keysStartingWith(prefix: string): string[] {
        const keys: string[] = [];
        try {
            for (let index = 0; storage && index < storage.length; index++) {
                const key = storage.key(index);
                if (key?.startsWith(prefix)) {
                    keys.push(key);
                }
            }
        }
        catch {
            // Intentionally ignored: storage that cannot be listed holds nothing this can reach.
        }

        return keys;
    }

    function remove(key: string): void {
        // A place not opened here has its words on the device alone.
        if (key.startsWith(personPrefix) && !boxes.has(key.slice(personPrefix.length))) {
            noteWords(key.slice(personPrefix.length), "");
        }
        try {
            storage?.removeItem(key);
        }
        catch {
            // Intentionally ignored: blocked storage holds nothing this can reach.
        }
    }

    // #endregion Functions

    return {
        get hasWords() {
            countDevice();
            return hasWords.value;
        },
        isWritten: channelId => {
            countDevice();
            return written.has(channelId);
        },
        get isKept() {
            const wordsOf = (record: StoredDraft | null): string => JSON.stringify([record?.text, record?.later, record?.attempt, record?.people, record?.plan, record?.unsent?.map(row => row.localId)]);
            return canStore() && Array.from(boxes).every(([place, { edits }]) => !edits.length || wordsOf(storedAt(place)) === wordsOf(latest(place)));
        },
        isOwn,
        peopleWritten: () => {
            countDevice();
            return Array.from(written).filter(place => place.startsWith(peoplePrefix) && place !== peoplePrefix && isOwn(place))
                .map(place => place.slice(peoplePrefix.length).split(","));
        },
        checkOwner,
        unsent: () => {
            countDevice();
            // each opened here, so the page knows of them should the storage be emptied
            const sends = devicePlaces().filter(place => storedAt(place)?.unsent?.length)
                .flatMap(place => boxOf(place) && latest(place).unsent || []).sort((a, b) => a.at - b.at);
            sends.forEach(({ localId }) => landed(localId));
            return sends;
        },
        attempt: attemptOf,
        attempts: () => devicePlaces(peoplePrefix).flatMap(place => {
            const record = storedAt(place);
            return record?.attempt?.to === place && record.text.trim() ? [record.attempt] : [];
        }),
        startAttempt: (place, attempt) => {
            const { text, plan } = boxOf(place).draft;
            change(place, record => {
                record.plan ??= plan;
                record.text = joined(attempt.body, beyond(beyond(record.text, attempt.body), text));
                record.attempt = { ...attempt, to: place, ...(attempt.people ? { people: savedPeople(attempt.people) } : {}) };
                return "here";
            });
        },
        settle,
        release,
        setPlan: (place, part) => {
            const { plan: shown } = boxOf(place).draft;
            change(place, record => {
                // The change was meant for the words in the box, never for these.
                if (record.text.trim() && !isSamePlan(record.plan, shown)) {
                    return;
                }
                const plan = { channelId: null, at: null, ...shown, ...part };
                record.attempt = isSamePlan(record.plan, plan) ? record.attempt : undefined;
                record.plan = plan;
            });
        },
        landed,
        move: (from, to) => {
            const { text, mentions } = boxOf(from).draft;
            if (!text.trim()) {
                return;
            }
            const { attempt } = latest(from);
            change(to, record => {
                record.mentions = [...record.mentions, ...mentions];
                record.text = joined(record.text, text);
                // The key goes along, though it counts only with the people it was for.
                record.attempt = record.attempt?.to === to ? record.attempt : attempt;
                return "here";
            });
            change(from, record => {
                record.text = beyond(record.text, text);
                record.attempt = undefined;
            });
        },
        updateSend: (row, action) => {
            if (row.isPrepared || row.quoteKind === "forward") {
                return;
            }
            const place = quoteKey(row.channelId, row.parentId);
            const box = boxOf(place);
            const { text } = box.draft;
            const isShown = action === "submit" && text.trim() === row.body.trim();
            change(place, record => {
                const earlier = record.unsent?.find(send => send.localId === row.localId);
                const others = record.unsent ?? [];
                if (action === "remove") {
                    record.unsent = others.filter(send => send !== earlier);
                    return;
                }
                if (action === "submit") {
                    takeOut(record, isShown ? text : row.body);
                }
                record.unsent = earlier ? others.map(send => send === earlier ? { ...send, ...savedSend(row, send.at) } : send) : [...others, { ...savedSend(row, now()), ...(row.people ? { isPeopleChanged: false } : {}) }];
            });
            if (isShown && box.draft.text) {
                // The box empties as its words go. What another tab wrote beside them comes to it after.
                Object.assign(box, { from: "" });
                box.draft.text = "";
                schedule();
            }
        },
        holdsSend: row => row.isPrepared || row.quoteKind === "forward" || !canStore()
            || !!latest(quoteKey(row.channelId, row.parentId)).unsent?.some(({ localId }) => localId === row.localId),
        keepFor: row => {
            peopleChanges.add(row.localId);
            keepWords(placesOf(row.channelId), row);
        },
        peopleWaiting: (channelId, parentId) => {
            const waits = placesOf(channelId).map(place => ({ place, record: latest(place) }));
            return waits.find(({ place }) => place === quoteKey(channelId, parentId))?.record.people
                ?? waits.flatMap(({ record }) => record.unsent ?? []).find(row => row.people && !row.refusal)?.people;
        },
        of: place => boxOf(place).draft,
        flush: writeWaiting,
        refresh: place => change(place),
        finishLater,
        confirmLater: ids => {
            confirmed = ids;
            boxes.forEach(({ draft }, place) => draft.later?.asked && ids.has(draft.later.asked.id) && finishLater(place, draft.later.asked.id, "accepted"));
        },

        setLater: (place, later) => change(place, record => {
            if (later?.asked) {
                ask(record, later);
            }
            // a request another tab has out stays its own
            else if (!record.later?.asked) {
                record.later = later;
            }
        }),

        write: (place: string, text: string): void => {
            const box = boxOf(place);
            const { draft } = box;
            if (draft.text === text) {
                return;
            }
            box.from ??= draft.text;
            draft.text = text;
            noteWords(place, text);
            if (!text.trim() && (draft.attempt || draft.people)) {
                // Deleted, for every tab before its next post.
                change(place);
            }
            else {
                schedule();
            }
        },

        addMention: (place: string, piece: DisplayPiece): void => {
            const { draft } = boxOf(place);
            const earlier = draft.mentions.find(one => mentionKey(one) === mentionKey(piece));
            if (earlier?.text !== piece.text || earlier.avatar_url !== piece.avatar_url) {
                draft.mentions = named([piece], draft.mentions);
            }
            if (isNamedIn(draft, piece)) {
                change(place);
            }
        },

        setAlsoSent: (place: string, isAlsoSent: boolean): void => {
            boxOf(place).draft.isAlsoSent = isAlsoSent;
        },

        append: (place: string, text: string): void => change(place, record => {
            if (record.later?.asked) {
                record.later = { ...record.later, returned: joined(record.later.returned ?? "", text) };
                return;
            }
            record.text = joined(record.text, text);
            return "returned";
        }),

        stop: (): void => {
            writeWaiting();
            dependencies.window?.removeEventListener("pagehide", writeWaiting);
            dependencies.window?.removeEventListener("blur", writeWaiting);
            dependencies.window?.removeEventListener("storage", onStorage);
        }
    };
}
