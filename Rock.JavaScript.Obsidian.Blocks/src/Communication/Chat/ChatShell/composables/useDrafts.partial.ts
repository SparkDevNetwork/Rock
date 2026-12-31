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
// in the other, and the bound on how many are kept is counted from what the device holds. A write that
// comes before the other's was heard of takes those words in with its own, so neither tab's are lost.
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

/** What a tab last knew the device to hold for a place: its words, and the request out for them. */
type Known = { text: string, asked?: string };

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

    /** It was refused because others had joined, which the person's other tabs hear of before it goes. */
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

    /** What stands in a conversation's boxes was written for these people, and stays theirs until it is sent or deleted. */
    keepFor: (channelId: string, people: PersonRow[]) => void;

    /** The people that what waits on the device for a conversation is for, whichever tab wrote it, or undefined where nothing there names any. */
    peopleWaiting: (channelId: string, parentId?: number) => PersonRow[] | undefined;

    /** Forget drafts no longer owned by the current login. */
    checkOwner: () => void;

    /** The draft of a place, read from the device the first time the place is asked for. */
    of: (place: string) => ComposerDraft;

    /** Keep the choice with the draft before a request can leave the page. */
    setLater: (place: string, later: ComposerDraft["later"]) => void;

    /** Takes as its own the request another tab has out for the same words, which a storage event may still be bringing. */
    joinLater: (place: string) => void;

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

/** A draft as the device keeps it. */
type StoredDraft = Omit<ComposerDraft, "isAlsoSent"> & {
    unsent?: SavedSend[];

    /** The write its words came by: the page that made it, and which of that page's it was. */
    stamp?: string;

    /** When it was last written, in milliseconds. */
    at: number;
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
function planAfter(draft: ComposerDraft, saved: Pick<ComposerDraft, "text" | "plan"> | null): DraftPlan | undefined {
    if (saved?.text.trim()) {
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
    const ownsDrafts = (): boolean => dependencies.signInMark?.()?.owner === person;

    /** Each place's draft, once asked for or written; each one reactive, so its box follows it. */
    const drafts = new Map<string, ComposerDraft>();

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

    /** What this tab last read from the device or wrote there for each place, so a write sees what another tab wrote since. */
    const known = new Map<string, Known>();

    /** The refusals for people who had joined that this tab made or was told of, by the send's key. */
    const peopleChanges = new Set<string>();

    /** The places changed since the last write to the device. */
    const waiting = new Map<string, Writer>();

    /** The places whose words a full device would not take, each tried again at the next write. */
    const unkept = new Set<string>();

    /** The sends it would not take, by key, until each has gone or been deleted. */
    const unkeptSends = new Set<string>();

    /** The sends this tab saw on the device, by key: one gone from there since was sent or deleted in another tab. */
    const heldSends = new Set<string>();

    /** The sends that ended while a full device would not take their removal, so its older record brings none back here. */
    const ended = new Set<string>();

    let writeTimer: ReturnType<typeof setTimeout> | null = null;

    function checkOwner(): void {
        const owner = dependencies.signInMark?.()?.owner;
        if (storage) {
            const keep = owner && `${tenantPrefix}${owner}:`;
            keysStartingWith(draftPrefix).filter(key => !keep || !key.startsWith(keep)).forEach(remove);
        }
        if (dependencies.signInMark && owner !== person) {
            waiting.clear();
            unkept.clear();
            unkeptSends.clear();
            drafts.forEach((draft, place) => {
                draft.text = "";
                draft.mentions = [];
                draft.later = undefined;
                draft.attempt = undefined;
                draft.people = undefined;
                draft.plan = undefined;
                noteWords(place, "");
            });
            written.clear();
            found.clear();
            hasWords.value = false;
        }
    }
    checkOwner();
    for (const key of keysStartingWith(personPrefix + peoplePrefix)) {
        const place = key.slice(personPrefix.length);
        found.set(place, stampAt(place));
    }

    dependencies.window?.addEventListener("pagehide", writeWaiting);
    // Going to another window or tab writes at once, so a send from there never crosses words waiting here.
    dependencies.window?.addEventListener("blur", writeWaiting);
    dependencies.window?.addEventListener("storage", onStorage);

    // #region Functions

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
        storedDrafts().forEach((draft, key) => {
            const place = key.slice(personPrefix.length);
            noteAttempt(draft.attempt);
            if (!drafts.has(place)) {
                noteWords(place, draft.text);
            }
        });
    }

    function noteAttempt(attempt: Attempt | undefined): void {
        if (attempt) {
            attemptPlaces.set(attempt.key, attempt.to);
        }
    }

    /** A place's draft with what the device says of it now, which a storage event may still be bringing. Words changed here since are newer. */
    function latest(place: string): ComposerDraft {
        const draft = draftOf(place);
        if (storage && !unkept.has(place)) {
            const saved = read(place);
            draft.attempt = saved.attempt;
            draft.people = saved.people;
            if (!waiting.has(place)) {
                noteKnown(place, saved);
                Object.assign(draft, { plan: planAfter(draft, saved), text: saved.text, mentions: saved.mentions, later: saved.later });
                noteWords(place, draft.text);
            }
        }
        return draft;
    }

    /** The stamp of a place's words. A draft from before there were any has the time it was written. */
    function stampOf(draft: StoredDraft): string {
        return draft.stamp ?? String(draft.at);
    }

    /** The stamp of the words the device holds for a place now, or none. */
    function stampAt(place: string): string {
        const draft = storedAt(place);
        return draft ? stampOf(draft) : "";
    }

    /** Asked of the device each time: what another tab wrote may not have been heard of here yet. */
    function isOwn(place: string): boolean {
        if (!latest(place).text.trim()) {
            return false;
        }
        // words not on the device yet can only be this page's
        const isUnwritten = !storage || waiting.get(place) === "here" || waiting.has(place) && !stampAt(place);
        return isUnwritten || isOwnStamp(place, stampAt(place));
    }

    function isOwnStamp(place: string, stamp: string): boolean {
        return stamp.startsWith(page) || !!stamp && stamp === found.get(place);
    }

    function attemptOf(place: string): Attempt | undefined {
        const { attempt } = latest(place);
        return attempt?.to === place && (!dependencies.signInMark || ownsDrafts()) ? attempt : undefined;
    }

    function settle(place: string, key: string): void {
        const attempt = attemptOf(place);
        if (attempt?.key === key) {
            // Words taken to these people while it was on its way were put after it.
            const draft = latest(place);
            const { text } = draft;
            // The time was for the words sent, and the channel stays for the next.
            if (text === attempt.body && draft.plan) {
                draft.plan = { ...draft.plan, at: null };
            }
            const rest = text === attempt.body ? "" : text.startsWith(`${attempt.body}\n\n`) ? text.slice(attempt.body.length + 2) : text;
            setWords(place, rest, undefined, "kept");
        }
    }

    function release(place: string, key: string): void {
        if (attemptOf(place)?.key === key) {
            setWords(place, latest(place).text, undefined, "kept");
        }
    }

    /** Changes a place's words and the key they wait under together, on the device at once. */
    function setWords(place: string, text: string, attempt: Attempt | undefined, writer: Writer): void {
        const draft = draftOf(place);
        draft.text = text;
        draft.attempt = attempt;
        if (!text.trim()) {
            draft.people = undefined;
        }
        noteAttempt(attempt);
        noteWords(place, text);
        noteChange(place, writer);
        persist(undefined, place);
    }

    function draftOf(place: string): ComposerDraft {
        let draft = drafts.get(place);
        if (!draft) {
            draft = reactive(read(place));
            drafts.set(place, draft);
            noteKnown(place, draft);
            noteWords(place, draft.text);
            confirm(place, draft);
        }

        return draft;
    }

    /** A place's draft as the device holds it, or an empty one. */
    function read(place: string): ComposerDraft {
        const draft = storedAt(place);
        return draft
            ? { text: draft.text, mentions: draft.mentions, later: draft.later, attempt: draft.attempt, people: draft.people, plan: draft.plan, isAlsoSent: false }
            : { text: "", mentions: [], isAlsoSent: false };
    }

    /** What the device holds for a place, or null. One too old is removed as it is read. */
    function storedAt(place: string): StoredDraft | null {
        let value: string | null = null;
        try {
            value = ownsDrafts() ? storage?.getItem(personPrefix + place) ?? null : null;
        }
        catch {
            // Intentionally ignored: blocked storage only means the draft is not on this device.
        }

        const draft = value ? parse(value) : null;
        if (value && (!draft || draft.at < now() - keptForMs)) {
            remove(personPrefix + place);
            return null;
        }

        return draft;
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

    function noteKnown(place: string, saved: Pick<ComposerDraft, "text" | "later"> | null | undefined): void {
        known.set(place, { text: saved?.text ?? "", asked: saved?.later?.asked?.id });
    }

    /**
     * Another tab may have written a place since this one last heard. Its words are taken into the
     * draft about to be written, and into the box with it, so none of either is lost or there twice.
     * Words go behind a request that is out, which is for the words it was asked with alone.
     *
     * @returns Whose the words are now.
     */
    function takeIn(place: string, draft: ComposerDraft, stored: StoredDraft, writer: Writer): Writer {
        const { text: agreed, asked: knownRequest } = known.get(place) ?? { text: "" };
        const theirs = stored.later?.asked;
        const ours = draft.later?.asked;
        const isTheirRequest = !!theirs && !ours && theirs.id !== knownRequest;
        if (draft.later?.asked && theirs) {
            // its words are out under its own request, but those behind it are nowhere else
            if (stored.later?.returned) {
                draft.later.returned = together(draft.later.returned ?? "", stored.later.returned, "");
            }
            return writer;
        }
        if (!isTheirRequest && (stored.text === agreed || stored.text === draft.text)) {
            return writer;
        }
        const written = draft.text;
        const mentions = new Set(draft.mentions.map(mentionKey));
        draft.mentions = [...draft.mentions, ...stored.mentions.filter(piece => !mentions.has(mentionKey(piece)))];
        if (stored.later?.asked && isTheirRequest) {
            const behind = joined(stored.later.returned ?? "", written === agreed ? "" : beyond(written, stored.later.asked.body));
            draft.later = behind ? { ...stored.later, returned: behind } : stored.later;
            draft.text = stored.text;
        }
        else if (draft.later?.asked) {
            const more = beyond(beyond(stored.text, draft.later.asked.body), agreed);
            if (more.trim()) {
                draft.later.returned = joined(draft.later.returned ?? "", more);
            }
            return writer;
        }
        else {
            // a first message on its way stays at the head, where its answer takes it out
            draft.text = stored.attempt ? together(stored.text, written, agreed) : together(written, stored.text, agreed);
            draft.later ??= stored.later;
        }
        draft.people ??= stored.people;
        noteWords(place, draft.text);
        return draft.text === stored.text ? "kept" : draft.text === written ? writer : "returned";
    }

    /** The stamp a place's words are written with, by whoever's they are. */
    function stampFor(place: string, writer: Writer, stored: StoredDraft | undefined): string {
        const stamp = stored?.text.trim() ? stampOf(stored) : "";
        if (stamp && (writer === "kept" || writer === "returned" && isOwnStamp(place, stamp))) {
            return stamp;
        }
        const next = `${page}${++writes}`;
        return stamp && writer === "returned" ? `nobody:${next}` : next;
    }

    /** Puts a place's change with those the next write takes. What the person put there stays theirs, and words that came back count over a change that brought none. */
    function noteChange(place: string, writer: Writer): void {
        const earlier = waiting.get(place);
        waiting.set(place, earlier === "here" || earlier && writer === "kept" ? earlier : writer);
    }

    function scheduleWrite(place: string, writer: Writer): void {
        if (!storage) {
            return;
        }

        noteChange(place, writer);
        if (writeTimer !== null) {
            clearTimeout(writeTimer);
        }
        writeTimer = setTimeout(writeWaiting, writeDelayMs);
    }

    /** Writes every changed draft to the device: an empty one is removed, the rest kept within the bounds. */
    function writeWaiting(): void {
        persist();
    }

    // Change a send and its draft in one storage write. A late confirmation takes only its
    // key out of the latest saved value, even when another tab has written there since.
    // Only whoever begins, ends or moves an attempt writes it, or names the words' people; typing
    // keeps what the device has of both.
    function persist(change?: { place: string, row: PendingMessage, action: SendAction }, attemptAt?: string): void {
        if (!change && writeTimer !== null) {
            clearTimeout(writeTimer);
            writeTimer = null;
        }

        if (!storage || (!change && waiting.size === 0) || !ownsDrafts()) {
            return;
        }

        const kept = storedDrafts();
        let isRoomMade = false;
        // Emptied places go last: words taken from one place to another are at the new one before the old lets go.
        const isEmptied = (place: string): number => drafts.get(place)?.text.trim() ? 0 : 1;
        for (const place of change ? [change.place] : Array.from(waiting.keys()).sort((a, b) => isEmptied(a) - isEmptied(b))) {
            const key = personPrefix + place;
            const stored = kept.get(key);
            let writer = waiting.get(place);
            const draft = writer ? drafts.get(place) : undefined;
            const isSubmit = change?.action === "submit";
            const earlier = change && change.action !== "remove" ? stored?.unsent?.find(send => send.localId === change.row.localId) : undefined;
            waiting.delete(place);
            if (draft && writer && !isSubmit && stored?.text.trim() && isSamePlan(draft.plan, stored.plan)) {
                writer = takeIn(place, draft, stored, writer);
            }
            if (draft && place !== attemptAt && !unkept.has(place)) {
                // A send another tab began stands for words going where it went, never for the same ones going elsewhere.
                draft.attempt = isSamePlan(draft.plan, stored?.plan) ? stored?.attempt : undefined;
                draft.people = draft.text.trim() ? stored?.people : undefined;
            }
            unkept.delete(place);
            if (change) {
                unkeptSends.delete(change.row.localId);
                ended.delete(change.row.localId);
            }
            const value: StoredDraft = draft
                ? { text: draft.text, mentions: mentionsIn(draft), later: draft.later, attempt: draft.attempt, people: draft.people, plan: draft.plan, unsent: stored?.unsent, stamp: stampFor(place, writer ?? "kept", stored), at: now() }
                : stored ? { ...stored } : { text: "", mentions: [], at: now() };

            if (change?.place === place) {
                const { row, action } = change;
                if (action === "remove") {
                    value.unsent = value.unsent?.filter(send => send.localId !== row.localId);
                    heldSends.delete(row.localId);
                }
                else if (earlier) {
                    value.unsent = value.unsent?.map(send => send === earlier ? { ...send, ...savedSend(row, send.at) } : send);
                }
                else {
                    if (isSubmit) {
                        // Only what the box held was sent. What another tab wrote since stays, and the box, once it has emptied, shows it.
                        const inBox = known.get(place)?.text ?? "";
                        value.text = beyond(stored?.text ?? "", draft || inBox.trim() === row.body.trim() ? inBox : row.body);
                        value.mentions = value.text.trim() ? stored?.mentions ?? [] : [];
                        value.people = value.text.trim() ? stored?.people : undefined;
                    }
                    value.at = now();
                    value.unsent = [...(value.unsent ?? []), savedSend(row, value.at)];
                }
            }
            if (!value.text.trim() && !value.unsent?.length) {
                remove(key);
                noteKnown(place, null);
                isRoomMade = kept.delete(key) || isRoomMade;
                continue;
            }

            // What a full device would not take is written again from here, over what it holds now.
            if (draft || isSubmit) {
                noteKnown(place, stored);
            }
            if (store(key, value)) {
                kept.set(key, value);
                if (draft || isSubmit) {
                    noteKnown(place, isSubmit ? null : value);
                }
                if (change && change.action !== "remove") {
                    heldSends.add(change.row.localId);
                }
            }
            else if (earlier) {
                // The device still holds the message, without how it failed.
                if (writer) {
                    noteChange(place, writer);
                    unkept.add(place);
                }
            }
            else if (change) {
                storeWithout(change, value, key, kept, writer ?? "kept");
            }
            else {
                noteChange(place, writer ?? "kept");
                unkept.add(place);
                // A request that only fits in memory must not leave its words ready to send
                // again on reload, nor a bot's words where they went before. Another tab's words or
                // request stay its own.
                if (draft?.attempt || draft?.plan || stored && !stored.unsent?.length && !stored.later?.asked && stored.text === draft?.later?.asked?.body) {
                    remove(key);
                }
            }
        }

        // The oldest go first once there are too many, but never one with a message that was not sent.
        const byAge = Array.from(kept.entries()).filter(([, draft]) => !draft.unsent?.length).sort((a, b) => a[1].at - b[1].at);
        for (const [key] of byAge.slice(0, Math.max(0, kept.size - keptAtMost))) {
            remove(key);
            kept.delete(key);
        }

        // What did not fit may, now that a place is gone.
        if (isRoomMade && unkept.size > 0) {
            persist();
        }
    }

    /** Writes one place's record. False where the device would not take it. */
    function store(key: string, value: StoredDraft): boolean {
        try {
            storage?.setItem(key, JSON.stringify(value));
            return true;
        }
        catch {
            return false;
        }
    }

    /**
     * A send that began or ended on a full device. Its record there still offers the words as they
     * were before, so what is left takes its place, or it goes; what does not fit lasts for the page.
     * A record holding another message that was not sent stays as it is: words offered twice can be
     * deleted, and words gone cannot be had back.
     */
    function storeWithout({ place, row, action }: { place: string, row: PendingMessage, action: SendAction }, value: StoredDraft, key: string, kept: Map<string, StoredDraft>, writer: Writer): void {
        if (action !== "remove") {
            unkeptSends.add(row.localId);
        }
        const rest = { ...value, unsent: value.unsent?.filter(send => send.localId !== row.localId) };
        if (!drafts.has(place)) {
            drafts.set(place, reactive({ text: rest.text, mentions: rest.mentions, later: rest.later, people: rest.people, isAlsoSent: false }));
            noteWords(place, rest.text);
        }
        const isEmpty = !rest.text.trim() && !rest.unsent?.length;
        if (!isEmpty && store(key, rest)) {
            kept.set(key, rest);
            return;
        }
        if (rest.unsent?.length) {
            if (action === "remove") {
                ended.add(row.localId);
            }
            noteChange(place, writer);
            unkept.add(place);
            return;
        }
        remove(key);
        kept.delete(key);
        if (isEmpty) {
            return;
        }
        // Some browsers count the old record against the new one until it is gone.
        if (store(key, rest)) {
            kept.set(key, rest);
            return;
        }
        noteChange(place, writer);
        unkept.add(place);
    }

    /**
     * The person's drafts on the device and when each was written, read at each write because
     * another tab of the person's writes there too, dropping any too old to keep.
     */
    function storedDrafts(): Map<string, StoredDraft> {
        const stored = new Map<string, StoredDraft>();
        const oldest = now() - keptForMs;
        for (const key of keysStartingWith(personPrefix)) {
            let value: StoredDraft | null = null;
            try {
                value = parse(storage?.getItem(key) ?? "");
            }
            catch {
                // Intentionally ignored: an unreadable draft is removed below like a stale one.
            }

            if (!value || value.at < oldest) {
                remove(key);
            }
            else {
                value.unsent = sendsAt(key.slice(personPrefix.length), value);
                stored.set(key, value);
            }
        }

        return stored;
    }

    /** The messages a place's record holds that have not gone. */
    function sendsAt(place: string, stored: StoredDraft | null): SavedSend[] | undefined {
        return stored?.unsent?.filter(row => !ended.has(row.localId) && place === quoteKey(row.channelId, row.parentId));
    }

    /** The chips the text still holds, so a chip deleted from the box is not kept. */
    function mentionsIn(draft: ComposerDraft): DisplayPiece[] {
        const tokens = new Set(Array.from(draft.text.matchAll(tokenPattern), match => match[1].toLowerCase()));
        return draft.mentions.filter(piece => tokens.has(mentionKey(piece)));
    }

    /**
     * Another tab wrote the device's storage. A draft of this person's this tab holds takes the
     * other's text or clears on send unless this tab has an unsaved edit of its own.
     */
    function onStorage(event: unknown): void {
        const { key = null, newValue = null } = event as { key?: string | null, newValue?: string | null };
        if (!ownsDrafts() || (key !== null && !key.startsWith(personPrefix))) {
            return;
        }

        // What was written then: a send may have come and gone on the device since.
        const told = newValue !== null ? parse(newValue) : null;
        noteAttempt(told?.attempt);
        const refused = told?.unsent?.find(row => row.isPeopleChanged && !row.refusal && row.people && !peopleChanges.has(row.localId));
        if (key === null) {
            // Nobody sent or deleted these: they last for the page.
            heldSends.forEach(localId => unkeptSends.add(localId));
            heldSends.clear();
        }
        // A null key is the whole storage cleared, every draft with it.
        const places = key === null ? Array.from(new Set([...drafts.keys(), ...written])) : [key.slice(personPrefix.length)];
        for (const place of places) {
            const draft = drafts.get(place);
            // The words as they are now: this tab may have written, or sent them, since the other did.
            const fresh = storedAt(place);
            const sends = sendsAt(place, fresh) ?? [];
            sends.forEach(({ localId }) => heldSends.add(localId));
            dependencies.onUnsent?.(place, sends);
            if (waiting.has(place)) {
                // words not written yet here stand in the same box
                if (draft?.text.trim() && fresh?.people) {
                    draft.people ??= fresh.people;
                }
                continue;
            }
            noteKnown(place, fresh);
            noteWords(place, fresh?.text ?? "");
            if (!draft) {
                continue;
            }

            draft.plan = planAfter(draft, fresh);
            draft.text = fresh?.text ?? "";
            draft.mentions = fresh?.mentions ?? [];
            draft.later = fresh?.later;
            draft.attempt = fresh?.attempt;
            draft.people = fresh?.people;
            confirm(place, draft);
        }
        if (refused?.people) {
            peopleChanges.add(refused.localId);
            dependencies.onKeptFor?.(refused.channelId, refused.people);
            // the tab it was refused in kept what the device holds; words not written yet are only here
            keepWords(refused.channelId, refused.people, place => waiting.has(place));
        }
    }

    function isOfChannel(place: string, channelId: string): boolean {
        return place === channelId || place.startsWith(`${channelId}/`);
    }

    /** The words in a conversation's boxes stay for these people. */
    function keepWords(channelId: string, people: PersonRow[], isAsked: (place: string) => boolean): void {
        for (const place of Array.from(written).filter(place => isOfChannel(place, channelId) && isAsked(place))) {
            const { text, attempt } = latest(place);
            // the first people stand, whoever a later message was for
            draftOf(place).people ??= people;
            setWords(place, text, attempt, "kept");
        }
    }

    /** What the device holds for a conversation and its threads, by its key there. */
    function storedOf(channelId: string): Array<[string, StoredDraft]> {
        return keysStartingWith(personPrefix + channelId).flatMap(key => {
            const place = key.slice(personPrefix.length);
            const stored = isOfChannel(place, channelId) ? storedAt(place) : null;
            return stored ? [[key, stored] as [string, StoredDraft]] : [];
        });
    }

    function confirm(place: string, draft: ComposerDraft): void {
        const asked = draft.later?.asked;
        if (asked && confirmed.has(asked.id)) {
            finishLater(place, asked.id, "accepted");
        }
    }

    function finishLater(place: string, id: string, outcome: "accepted" | "refused" | "stop"): void {
        const draft = drafts.get(place);
        const later = draft?.later;
        if (!draft || !later?.asked || later.asked.id !== id) {
            return;
        }
        // Another tab may have written before its storage event arrives.
        const stored = storage && read(place);
        const isStored = stored && stored.later?.asked?.id === id && stored.text === later.asked.body;
        const returned = isStored ? together(later.returned ?? "", stored.later?.returned ?? "", "") : later.returned;
        const isScheduled = outcome === "accepted" && draft.text === later.asked.body;
        if (isScheduled) {
            draft.text = returned ?? "";
            draft.mentions = mentionsIn(draft);
        }
        else if (returned) {
            draft.text = joined(draft.text, returned);
        }
        noteWords(place, draft.text);
        draft.later = isScheduled || outcome === "stop" || !draft.text ? undefined : { sendAt: later.sendAt };

        if (isStored) {
            noteKnown(place, stored);
            scheduleWrite(place, "kept");
            writeWaiting();
        }
    }

    function landed(key: string): void {
        const place = attemptPlaces.get(key);
        if (place !== undefined) {
            settle(place, key);
        }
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
        if (key.startsWith(personPrefix) && !drafts.has(key.slice(personPrefix.length))) {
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
            return !!storage && ownsDrafts() && unkept.size === 0 && unkeptSends.size === 0;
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
            const sends = ownsDrafts()
                ? Array.from(storedDrafts().values()).flatMap(draft => draft.unsent ?? []).sort((a, b) => a.at - b.at)
                : [];
            sends.forEach(({ localId }) => {
                heldSends.add(localId);
                landed(localId);
            });
            return sends;
        },
        attempt: attemptOf,
        attempts: () => ownsDrafts()
            ? Array.from(storedDrafts()).flatMap(([key, { attempt, text }]) => attempt?.to.startsWith(peoplePrefix) && text.trim() && key === personPrefix + attempt.to ? [attempt] : [])
            : [],
        startAttempt: (place, attempt) => setWords(place, attempt.body, { ...attempt, to: place, ...(attempt.people ? { people: savedPeople(attempt.people) } : {}) }, "here"),
        settle,
        release,
        setPlan: (place, change) => {
            const shown = draftOf(place).plan;
            const draft = latest(place);
            // The change was meant for the words in the box, never for these.
            if (draft.text.trim() && !isSamePlan(draft.plan, shown)) {
                return;
            }

            const plan = { channelId: null, at: null, ...draft.plan, ...change };
            if (!isSamePlan(draft.plan, plan)) {
                draft.attempt = undefined;
            }
            draft.plan = plan;
            scheduleWrite(place, "kept");
            writeWaiting();
        },
        landed,
        move: (from, to) => {
            const { text, mentions, attempt } = latest(from);
            if (!text.trim()) {
                return;
            }
            const target = latest(to);
            target.mentions = [...target.mentions, ...mentions];
            // The key goes along, though it counts only with the people it was for.
            setWords(to, joined(target.text, text), attemptOf(to) ?? attempt, "here");
            setWords(from, "", undefined, "here");
        },
        updateSend: (row, action) => {
            if (row.isPrepared || row.quoteKind === "forward") {
                return;
            }
            const place = quoteKey(row.channelId, row.parentId);
            persist({ place, row, action });
        },
        holdsSend: row => {
            // Kept in this page alone, or with no device to ask, no other tab has it.
            if (!storage || !ownsDrafts() || !heldSends.has(row.localId)) {
                return true;
            }
            try {
                return !!storage.getItem(personPrefix + quoteKey(row.channelId, row.parentId))?.includes(row.localId);
            }
            catch {
                return true;
            }
        },
        keepFor: (channelId, people) => {
            countDevice();
            keepWords(channelId, people, () => true);
            // Another tab may hold words not written yet, or a file: the refused message tells it as it goes.
            for (const [key, stored] of storedOf(channelId)) {
                const named = stored.unsent?.filter(row => row.people && !row.refusal && !peopleChanges.has(row.localId)) ?? [];
                if (named.length) {
                    named.forEach(row => {
                        peopleChanges.add(row.localId);
                        row.isPeopleChanged = true;
                    });
                    store(key, stored);
                }
            }
        },
        peopleWaiting: (channelId, parentId) => {
            const waits = storedOf(channelId);
            const inBox = waits.find(([key]) => key === personPrefix + quoteKey(channelId, parentId))?.[1].people;
            return inBox ?? waits.flatMap(([, { unsent }]) => unsent ?? []).find(row => row.people && !row.refusal && !ended.has(row.localId))?.people;
        },
        of: draftOf,
        flush: writeWaiting,
        finishLater,
        confirmLater: ids => {
            confirmed = ids;
            drafts.forEach((draft, place) => confirm(place, draft));
        },

        setLater: (place, later) => {
            draftOf(place).later = later;
            scheduleWrite(place, "kept");
            writeWaiting();
        },

        joinLater: place => {
            const draft = draftOf(place);
            const saved = storage && !unkept.has(place) ? read(place).later : undefined;
            if (saved?.asked && saved.asked.body === draft.text) {
                draft.later = saved;
                noteKnown(place, draft);
            }
        },

        write: (place: string, text: string): void => {
            const draft = draftOf(place);
            if (!text.trim() && (draft.attempt || draft.people)) {
                // Deleted, for every tab before its next post.
                setWords(place, "", undefined, "here");
            }
            else if (draft.text !== text) {
                draft.text = text;
                noteWords(place, text);
                // Send normally cleared storage already. A delayed second clear could erase another tab's next draft.
                if (text || waiting.has(place) || read(place).text) {
                    scheduleWrite(place, "here");
                }
            }
        },

        addMention: (place: string, piece: DisplayPiece): void => {
            const draft = draftOf(place);
            const key = mentionKey(piece);
            const index = draft.mentions.findIndex(m => mentionKey(m) === key);
            if (index < 0) {
                draft.mentions.push(piece);
            }
            else if (draft.mentions[index].text !== piece.text || draft.mentions[index].avatar_url !== piece.avatar_url) {
                draft.mentions[index] = piece;
            }
        },

        setAlsoSent: (place: string, isAlsoSent: boolean): void => {
            draftOf(place).isAlsoSent = isAlsoSent;
        },

        append: (place: string, text: string): void => {
            const draft = latest(place);
            if (draft.later?.asked) {
                draft.later.returned = joined(draft.later.returned ?? "", text);
            }
            else {
                draft.text = joined(draft.text, text);
                noteWords(place, draft.text);
            }
            scheduleWrite(place, "returned");
        },

        stop: (): void => {
            writeWaiting();
            dependencies.window?.removeEventListener("pagehide", writeWaiting);
            dependencies.window?.removeEventListener("blur", writeWaiting);
            dependencies.window?.removeEventListener("storage", onStorage);
        }
    };
}
