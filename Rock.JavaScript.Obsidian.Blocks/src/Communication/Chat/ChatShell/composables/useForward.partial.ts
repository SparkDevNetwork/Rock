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
// Forwarding a message: the one dialog's state, from the message asked about to its sends. A
// forward is no new kind of message: it is one ordinary send per conversation chosen, at that
// room's own rate, carrying the person's optional note as its words and the original as its card,
// so a refusal in one room leaves the others standing and a failed one waits in its room with a
// Retry like any other. A person chosen is reached in the one direct message the reader has with
// them, started if there is none, before the send goes there.
//
// The dialog owns its own state, apart from the message's other actions, because it lives across
// a search, up to five sends and a direct message being started, none of which an action holds.
// Until the next page read, the original's room is named on the card only while it is a public
// channel, as the live event names it; the page then also names a private room to a reader in it.
/* eslint-disable @typescript-eslint/naming-convention */
import { computed, reactive, shallowReactive, shallowRef, watch } from "vue";
import { isConnectionCause, messageForError } from "../errors.partial";
import { maskHeld, MessageMask } from "../heldMessage.partial";
import { MessageRevisions } from "../revisions.partial";
import { ChatError, ChatPerson, PersonRow, QuoteKind, RoomKind, RoomPick, SidebarRow, TimelineMessage } from "../types.partial";
import { rowPeople } from "../ui/face.partial";
import { Reached } from "./useDirectMessage.partial";
import { searchPause as defaultSearchPause, useLatestSearch } from "./useLatestSearch.partial";
import { ActionNotice } from "./useMessageActions.partial";
import { ForwardSendResult, QuoteCrossing, quotePreview } from "./useSend.partial";
import { termsNeededCode } from "./useTerms.partial";

/** The most conversations one forward reaches, people and channels together. */
export const forwardMax = 5;

/** The order To lists conversations in, by kind. */
const kindOrder: readonly RoomKind[] = ["channel", "person", "group"];

/** What the dialog holds while it is open. */
export type ForwardState = {
    /** The message being forwarded, as the reader holds it; null while the dialog is closed. */
    message: TimelineMessage | null;

    /** The room it was forwarded from. */
    sourceChannelId: string | null;

    /** Confirmed destinations stay visible and cannot be picked again until the dialog closes. */
    sentNames: string[];

    chosen: PersonRow[];

    chosenRooms: RoomPick[];

    query: string;

    /** The person's optional note, sent as the words of each forward. */
    note: string;

    /** An unanswered send might already be stored under its key and original words. */
    readonly isNoteLocked: boolean;

    isSending: boolean;

    /**
     * Why the last forward went nowhere, when every conversation refused it: the dialog stays open
     * with the note and choices and says so inside it. Null otherwise; it goes as the choices change
     * or Forward is pressed again.
     */
    refusal: string | null;

    /**
     * The failure that stopped the last forward, which may be the connection, with its words. One
     * failure is not an outage, so the dialog says it, unless the whole chat's connection state
     * shows and speaks for it. It goes as refusal does, and once that state has spoken for it.
     */
    stopped: { text: string, error: ChatError } | null;

    /** Notes in no conversation, whose original's room was lost to the person: their own words, to copy or let go. */
    notesBack: string[];
};

/** What the forward reaches outside itself. */
export type ForwardDependencies = {
    /** The same people search New message uses. */
    searchPeople: (query: string) => Promise<{ ok: true, people: PersonRow[] } | { ok: false, error: ChatError }>;

    /** The rows the sidebar lists: those the reader is in are offered. */
    rooms: () => readonly SidebarRow[];

    /** A room's row, listed or not, which names the original's room. */
    rowOf: (channelId: string) => SidebarRow | undefined;

    /** The reader's one direct message with a person, found or started. */
    reach: (person: PersonRow) => Promise<Reached>;

    /**
     * One ordinary send of the note into a conversation, carrying the original, or with a key a
     * later try of the send under it. A failure answers its words where it has any, the failure,
     * and the key of the row it left in its room, where it left one.
     */
    send: (channelId: string, note: string, message: TimelineMessage, crossing: QuoteCrossing, key?: string) => Promise<ForwardSendResult>;

    /** Takes the failed row a send left under a key out of its room, so its words are never sent. */
    discard: (key: string) => void;

    notify: (notice: ActionNotice) => void;

    /** What the reader may see of a message, and what became of it while the dialog is open. */
    mask: MessageMask;
    revisions: MessageRevisions;

    /** The longest note, the platform's limit on a message. */
    noteLimit: () => number;

    /** Whether chat cannot reach its server, as the one connection owner says: nothing is sent then, as Send sends nothing. */
    isConnectionDown: () => boolean;

    /** The wait after the last keystroke before people are searched; the shared pause by default. */
    searchPause?: number;
};

/** The forward a shell holds. */
export type Forwards = {
    state: ForwardState;

    /**
     * The people the search found for what is typed with no direct message with the reader yet,
     * or null before an answer. The same list until the next answer.
     */
    results: () => PersonRow[] | null;

    /**
     * The conversations the reader is in whose names match what is typed, and the direct messages
     * of the people the search found, not chosen yet: channels first, then direct messages, so a
     * person's own comes before the groups they are in, then groups. Each kind is in the sidebar's
     * order as the name was typed or answered, which stays as it was while messages land.
     */
    roomResults: () => RoomPick[];

    isSearching: () => boolean;

    /**
     * The newest people search's failure, or null: the dialog decides whether the whole chat's
     * connection state speaks for it, as New message's To does.
     */
    searchFailure: () => ChatError | null;

    /** Searches again for what is typed, after a failure. */
    retry: () => void;

    noteLimit: () => number;

    /** Opens the dialog on a message, from the room it was asked about in. */
    ask: (channelId: string, message: TimelineMessage) => void;

    setQuery: (query: string) => void;

    choose: (person: PersonRow) => void;

    unchoose: (person: PersonRow) => void;

    chooseRoom: (room: RoomPick) => void;

    unchooseRoom: (room: RoomPick) => void;

    /**
     * Sends to every conversation chosen, then closes and says how it went, or, when every one
     * refused or the connection stopped it, stays open holding the ones not sent and says why.
     * Nothing while chat cannot reach its server; after an earlier forward's last send, as one
     * forward goes at a time.
     */
    confirm: () => Promise<void>;

    /** Closes the dialog; while Forwarding, no conversation not yet begun is sent to. */
    close: () => void;

    stop: () => void;
};

/**
 * One conversation a forward goes to, with the name a refusal calls it, and the choice it came
 * from, which the dialog keeps while it is not sent.
 */
type Target = { name: string, channelId: () => Promise<Reached>, room?: RoomPick, person?: PersonRow };

/** A conversation that refused a forward, the platform's words for why, and the failure. */
type Refused = { name: string, reason: string, error?: ChatError };

/**
 * Whether a chosen conversation is a group the platform titles by its people's names, which it
 * sends as the group's list of names only then; a group with a name of its own keeps that name
 * and an empty list.
 *
 * @param room The conversation chosen.
 *
 * @returns True for a group titled by its people.
 */
export function isTitledByPeople(room: RoomPick): boolean {
    return room.room_kind === "group" && (room.dm_names?.length ?? 0) > 0;
}

/**
 * Distinguish one group from several recipients, especially when a member is also a destination.
 *
 * @param room The chosen conversation.
 *
 * @returns The name used in both the confirmation and its outcome.
 */
export function destinationName(room: RoomPick): string {
    return isTitledByPeople(room) ? `your group message with ${room.name}` : room.name;
}

/**
 * Names joined as a sentence reads them: "A", "A and B", "A, B and C".
 *
 * @param names The names, in order.
 *
 * @returns The sentence's list.
 */
export function joinedNames(names: readonly string[]): string {
    return names.length < 3 ? names.join(" and ") : `${names.slice(0, -1).join(", ")} and ${names[names.length - 1]}`;
}

/**
 * Every refusal of one forward in one sentence, so one notice or line tells them all: the
 * conversations refused for the same reason named together, each reason once, in the order met.
 *
 * @param refused The conversations refused, in the order they were sent to.
 *
 * @returns The sentence.
 */
function refusalOf(refused: readonly Refused[]): string {
    const reasons: string[] = [];
    const namesBy = new Map<string, string[]>();
    for (const one of refused) {
        const names = namesBy.get(one.reason);
        if (names) {
            names.push(one.name);
        }
        else {
            reasons.push(one.reason);
            namesBy.set(one.reason, [one.name]);
        }
    }
    return reasons.map(reason => `Couldn't forward to ${joinedNames(namesBy.get(reason) ?? [])}: ${reason}`).join(" ");
}

/**
 * A person's name as the dialog's chips write it.
 *
 * @param person The person.
 *
 * @returns Their nick name and last name.
 */
function nameOf(person: ChatPerson): string {
    return [person.nick_name, person.last_name].filter(part => !!part).join(" ");
}

/**
 * The original as a quote that crosses rooms carries it, a forward's card or a reply's quote: its
 * room named only while that room is a public channel, as the live event names it, so the card
 * reads the same until the next page read names a private room to a reader in it.
 *
 * @param kind How it crosses.
 * @param room The row of the original's room, where the sidebar holds one.
 * @param channelId The original's room.
 * @param message The original, as the reader holds it.
 *
 * @returns The crossing a send carries.
 */
export function crossingOf(kind: QuoteKind, room: SidebarRow | undefined, channelId: string, message: TimelineMessage): QuoteCrossing {
    const roomName = room?.room_kind === "channel" && room.is_public ? room.name ?? room.title : null;
    return { kind, quoted: { ...quotePreview(message), kind, room_name: roomName }, channelId };
}

/**
 * A sidebar row as the dialog offers it: named by the title the sidebar draws it under, with the
 * people its face draws.
 *
 * @param row The row.
 *
 * @returns The conversation offered.
 */
function pickOf(row: SidebarRow): RoomPick {
    return {
        channel_id: row.channel_id,
        name: row.title,
        room_kind: row.room_kind,
        is_public: row.is_public,
        icon_url: row.icon_url,
        dm_people: row.dm_people ?? null,
        dm_names: row.dm_names ?? null,
        dm_other_count: row.dm_other_count ?? null
    };
}

/**
 * The person a direct message of two is with, in the case the search answers, or null for any
 * other conversation or one known only by name.
 *
 * @param row The row.
 *
 * @returns The other person's alias, lower case.
 */
function dmPersonOf(row: SidebarRow | RoomPick): string | null {
    return row.room_kind === "person" ? rowPeople(row)[0]?.person_alias_guid.toLowerCase() || null : null;
}

/**
 * Creates the forward.
 *
 * @param dependencies What the forward reaches outside itself.
 *
 * @returns The forward.
 */
export function createForwards(dependencies: ForwardDependencies): Forwards {
    // An explicit refusal can be retired for new words. Without an answer the same words and
    // key must travel together until a copy lands or the person cancels.
    const waiting = shallowReactive(new Map<string, {
        key: string, note: string, target: Target, isUnconfirmed: boolean, isConfirmed?: () => boolean
    }>());
    let stoppedKey: string | undefined;
    const lockedNote = computed(() => Array.from(waiting.values()).find(row => row.isUnconfirmed)?.note);
    const state = reactive<ForwardState>({
        get isNoteLocked() {
            return lockedNote.value !== undefined;
        },
        message: null, sourceChannelId: null, sentNames: [], chosen: [], chosenRooms: [],
        query: "", note: "", isSending: false, refusal: null, stopped: null, notesBack: []
    });

    // The note a send last took. It then stands in that send's conversation, sent or not.
    let placedNote: string | null = null;

    let isStopped = false;

    // Each opening of the dialog takes the next number, and so does its closing. A forward goes on
    // only while the dialog it was sent from is still the one open: Cancel while Forwarding stops it
    // before its next conversation, and its end never clears a dialog opened since.
    let opening = 0;

    // The forward whose sends are out, if any. A send already out cannot be called back, so a
    // forward cancelled mid-send finishes it; the next forward waits for that, so two never send at
    // once and the sends keep their order.
    let forwarding: Promise<void> = Promise.resolve();

    // Resolve by room, and keep the other person's alias so a DM is also excluded by name.
    const delivered = new Map<string, { name: string, alias: string | null }>();

    const count = (): number => state.chosen.length + state.chosenRooms.length;

    // A person can acquire a direct message while the dialog is open, including on a failed send.
    function isTaken(id: string | null, alias: string | null): boolean {
        if (id && (delivered.has(id) || state.chosenRooms.some(room => room.channel_id === id))) {
            return true;
        }
        return !!alias && (state.chosen.some(person => person.person_alias_guid.toLowerCase() === alias)
            || state.chosenRooms.some(room => dmPersonOf(room) === alias)
            || Array.from(delivered.values()).some(room => room.alias === alias));
    }

    function targetAlias(target: Target): string | null {
        return target.room ? dmPersonOf(target.room) : target.person?.person_alias_guid.toLowerCase() ?? null;
    }

    // Removing a chip cannot recall a send. Its unconfirmed key still occupies one place,
    // which the same destination can use again.
    function canChoose(id: string | null, alias: string | null): boolean {
        if (isTaken(id, alias)) {
            return false;
        }
        let used = delivered.size + count();
        for (const [channelId, row] of waiting) {
            if (!row.isUnconfirmed) {
                continue;
            }
            const other = targetAlias(row.target);
            if (id === channelId || (alias && alias === other)) {
                return true;
            }
            if (!isTaken(channelId, other)) {
                used++;
            }
        }
        return used < forwardMax;
    }

    // What To offers, worked out as the name typed changes and as its search answers, and held
    // between. The sidebar's rows change with every message anywhere, and a list that followed them
    // would be a new answer each time: the mark would move, and a waiting Enter would pick from it.
    const offered = shallowRef<{ rooms: RoomPick[], people: PersonRow[] | null }>({ rooms: [], people: null });

    const offeredRooms = computed(() => offered.value.rooms.filter(room => canChoose(room.channel_id, dmPersonOf(room))));

    const search = useLatestSearch(async query => {
        const answer = await dependencies.searchPeople(query);
        if (!answer.ok) {
            throw answer.error;
        }
        return answer.people;
    }, {
        pause: dependencies.searchPause ?? defaultSearchPause,
        isSearchable: query => query.trim() !== "",
        onAnswer: people => offer(people)
    });

    /**
     * Works out what To offers for the name typed: the conversations the sidebar's own search
     * finds, over the titles its rows are drawn under, and the direct message of anyone the people
     * search found, which finds by more than a title holds. A person found who has one is offered
     * as that conversation, never also as a person.
     *
     * @param people The people search's answer for the name, or null before one: the people of the
     * last answer stay listed until then, but find no conversation for a name they do not answer.
     */
    function offer(people: PersonRow[] | null): void {
        const typed = state.query.trim().toLowerCase();
        if (!typed) {
            offered.value = { rooms: [], people: null };
            return;
        }

        const found = new Set(people?.map(person => person.person_alias_guid.toLowerCase()));
        const rows = dependencies.rooms().filter(row => row.is_member);
        const matched = rows.filter(row => {
            if (row.can_post === false) {
                return false;
            }
            if (row.title.toLowerCase().includes(typed) || found.has(dmPersonOf(row) ?? "")) {
                return true;
            }
            return row.room_kind === "group" && rowPeople(row).some(person => nameOf(person).toLowerCase().includes(typed));
        });
        // Even an unwritable direct message owns its person's result.
        const withDm = new Set(rows.map(dmPersonOf));
        offered.value = {
            rooms: kindOrder.flatMap(kind => matched.filter(row => row.room_kind === kind)).map(pickOf),
            people: people?.filter(person => !withDm.has(person.person_alias_guid.toLowerCase())
                && canChoose(null, person.person_alias_guid.toLowerCase())) ?? offered.value.people
        };
    }

    function setQuery(query: string): void {
        state.query = query;
        search.set(query);
        offer(null);
    }

    /**
     * What was typed found the conversation just chosen, so the name and its search are cleared for
     * the next, as New message's To does; left, the next name would be typed onto the last.
     */
    function clearQuery(): void {
        setQuery("");
    }

    function clear(): void {
        opening++;
        delivered.clear();
        waiting.clear();
        stoppedKey = undefined;
        placedNote = null;
        clearQuery();
        Object.assign(state, { message: null, sourceChannelId: null, sentNames: [], chosen: [], chosenRooms: [], query: "", note: "", isSending: false, refusal: null, stopped: null });
    }

    dependencies.revisions.register(dependencies.mask, (channelId, id, update) => {
        if (state.sourceChannelId === channelId && state.message?.id === id) {
            update(state.message);
        }
    },
    (channelId, isRefused) => {
        if (!isRefused || state.sourceChannelId !== channelId) {
            return;
        }
        // The original goes with its room, and the note is the person's own.
        const { note } = state;
        const isUnplaced = note.trim() !== "" && note !== placedNote;
        clear();
        if (isUnplaced) {
            state.notesBack.push(note);
        }
    },
    () => maskHeld(state.message ? [state.message] : [], dependencies.mask));

    /** What the dialog says of the last forward goes as its choices change or Forward is pressed again. */
    function clearFailure(): void {
        stoppedKey = undefined;
        state.refusal = null;
        state.stopped = null;
    }

    function recordDelivery(channelId: string, target: Target): void {
        waiting.delete(channelId);
        delivered.set(channelId, { name: target.name, alias: targetAlias(target) });
    }

    function announceDelivery(total: number): void {
        dependencies.notify({ code: "forwarded", text: `Forwarded to ${total} ${total === 1 ? "conversation" : "conversations"}`, icon: "forward" });
    }

    // During a send the sender settles its own promise. Between attempts a live copy can
    // still confirm a failed row. Watch only the rows owned by this opening.
    const stopWatching = watch(() => state.isSending ? [] : Array.from(waiting).filter(([, row]) => row.isConfirmed?.()), confirmed => {
        if (confirmed.length === 0) {
            return;
        }
        for (const [channelId, row] of confirmed) {
            recordDelivery(channelId, row.target);
            state.chosenRooms = state.chosenRooms.filter(room => room.channel_id !== channelId);
            state.chosen = state.chosen.filter(person => person.person_alias_guid.toLowerCase() !== delivered.get(channelId)?.alias);
            if (row.key === stoppedKey) {
                state.stopped = null;
            }
        }
        if (count() === 0) {
            announceDelivery(confirmed.length);
            clear();
        }
        else {
            state.sentNames = Array.from(delivered.values(), room => room.name);
        }
    });

    /**
     * Sends to each conversation in turn, one at a time, so each refusal is told by its own words
     * and the sends keep their order, until the dialog it was sent from closes or the connection
     * drops; then says how it went.
     *
     * @param asked The opening of the dialog it was sent from.
     * @param message The original.
     * @param note The person's note.
     * @param crossing The original as each send carries it.
     * @param targets The conversations chosen.
     */
    async function forwardTo(asked: number, message: TimelineMessage, note: string, crossing: QuoteCrossing, targets: Target[]): Promise<void> {
        const isStillAsked = (): boolean => !isStopped && asked === opening;

        // Changed words are a new message under a new key, as everywhere a person sends. The rows
        // holding the old ones go now, in every room, so none can still send what was taken back.
        for (const [channelId, row] of [...waiting]) {
            if (row.note !== note) {
                dependencies.discard(row.key);
                waiting.delete(channelId);
            }
        }

        const attempted = new Set<string>();
        const remaining = new Set(targets);
        let forwarded = 0;
        const refused: Refused[] = [];
        const unsent: Refused[] = [];
        let isDropped = false;
        for (const target of targets) {
            // The rest wait for chat's return in the open dialog, never sent into a failure each.
            if (!isStillAsked() || dependencies.isConnectionDown()) {
                isDropped = isStillAsked();
                break;
            }
            const reached = await target.channelId();
            // Starting a person's direct message can take many seconds, so a Cancel often lands
            // during it: the send there has not begun, so it never goes. The direct message started
            // stays, as any other would.
            if (!isStillAsked()) {
                break;
            }
            // The resolved room is authoritative even when a newly created DM has yet to reach
            // the sidebar. Keep only its first choice, including when that send fails.
            if (reached.ok) {
                if (delivered.has(reached.channelId) || attempted.has(reached.channelId)) {
                    remaining.delete(target);
                    continue;
                }
                attempted.add(reached.channelId);
            }
            const previous = reached.ok ? waiting.get(reached.channelId) : undefined;
            if (reached.ok) {
                placedNote = note;
            }
            const answer = reached.ok ? await dependencies.send(reached.channelId, note, message, crossing, previous?.key) : reached;
            if (isStopped) {
                return;
            }
            if (answer.ok) {
                if (reached.ok && isStillAsked()) {
                    recordDelivery(reached.channelId, target);
                }
                remaining.delete(target);
                forwarded++;
                continue;
            }
            // A refusal can precede the server's lookup of the original key. Only a stored
            // copy or a successful send can settle an earlier unanswered try.
            const key = previous?.key ?? ("key" in answer ? answer.key : undefined);
            const error = answer.error ?? (key ? { code: "rpc.unknown", severity: "unknown" } as const : undefined);
            const isConnectionFailure = !!error && isConnectionCause(error);
            const isUnconfirmed = previous?.isUnconfirmed || isConnectionFailure || error?.code === "rpc.unknown" || error?.severity === "unknown";
            if (reached.ok && key && isStillAsked()) {
                const isConfirmed = "isConfirmed" in answer ? answer.isConfirmed : previous?.isConfirmed;
                waiting.set(reached.channelId, { key, note, target, isUnconfirmed, isConfirmed });
            }
            const failure: Refused = { name: target.name, reason: answer.text ?? messageForError(error ?? { code: "rpc.transport", severity: "failed" }), error };
            if (!isUnconfirmed) {
                refused.push(failure);
                // The rest would be refused the same: whoever has yet to agree keeps them all chosen.
                if (error?.code === termsNeededCode) {
                    isDropped = isStillAsked();
                    break;
                }
                continue;
            }
            if (isStillAsked()) {
                stoppedKey = key;
            }
            unsent.push(failure);
            isDropped = isStillAsked();
            break;
        }

        // Told even after Cancel, since what was sent stays sent; nothing once the session ended.
        if (isStopped) {
            return;
        }

        if (forwarded > 0) {
            announceDelivery(forwarded);
        }

        // The connection stopped it, or every conversation refused it, and the dialog is still
        // open: it keeps only the conversations not sent, and the note, Forward ready again once
        // chat is back. The open dialog is the record of who did not get it and says why inside it,
        // since a notice sits under the dialog's scrim.
        if (isDropped || (forwarded === 0 && refused.length > 0 && isStillAsked())) {
            state.sentNames = Array.from(delivered.values(), room => room.name);
            state.chosenRooms = [...remaining].flatMap(target => target.room ?? []);
            state.chosen = [...remaining].flatMap(target => target.person ?? []);
            state.refusal = refused.length > 0 ? refusalOf(refused) : null;
            // none when the connection's state showed before the next send, which says why itself
            const error = unsent[0]?.error;
            state.stopped = error ? { text: refusalOf(unsent), error } : null;
            state.isSending = false;
            return;
        }

        // Notices keep one per code, so the refusals go in one, naming every conversation refused.
        if (refused.length > 0) {
            dependencies.notify({ code: "forward-refused", text: refusalOf(refused), icon: "alert", tone: "failure", error: refused[0].error });
        }
        // A send already out when Cancel closed the dialog, which the connection failed: no dialog
        // holds it, so it is told. Its row waits in its room with Not sent and Try again, so while
        // the connection's state shows, which says why, no notice is kept to say it again after.
        if (unsent.length > 0 && !dependencies.isConnectionDown()) {
            dependencies.notify({ code: "forward-unsent", text: refusalOf(unsent), icon: "alert", tone: "failure", error: unsent[0].error });
        }
        if (isStillAsked()) {
            clear();
        }
    }

    return {
        state,

        results: () => offered.value.people,

        roomResults: () => offeredRooms.value,

        isSearching: () => search.busy,

        searchFailure: () => (search.error as ChatError | null) ?? null,

        retry: () => search.set(state.query, { isAtOnce: true }),

        noteLimit: () => dependencies.noteLimit(),

        ask: (channelId: string, message: TimelineMessage): void => {
            if (isStopped) {
                return;
            }
            clear();
            state.message = message;
            state.sourceChannelId = channelId;
        },

        setQuery,

        choose: (person: PersonRow): void => {
            if (!state.isSending && canChoose(null, person.person_alias_guid.toLowerCase())) {
                state.chosen.push(person);
                clearFailure();
                clearQuery();
            }
        },

        unchoose: (person: PersonRow): void => {
            state.chosen = state.chosen.filter(p => p.person_alias_guid !== person.person_alias_guid);
            clearFailure();
        },

        chooseRoom: (room: RoomPick): void => {
            if (!state.isSending && canChoose(room.channel_id, dmPersonOf(room))) {
                state.chosenRooms.push(room);
                clearFailure();
                clearQuery();
            }
        },

        unchooseRoom: (room: RoomPick): void => {
            state.chosenRooms = state.chosenRooms.filter(r => r.channel_id !== room.channel_id);
            clearFailure();
        },

        confirm: async (): Promise<void> => {
            const message = state.message;
            const sourceChannelId = state.sourceChannelId;
            if (isStopped || state.isSending || !message || !sourceChannelId || count() === 0 || dependencies.isConnectionDown()) {
                return;
            }

            state.isSending = true;
            clearQuery();
            clearFailure();
            const asked = opening;
            const note = lockedNote.value ?? state.note;
            const crossing = crossingOf("forward", dependencies.rowOf(sourceChannelId), sourceChannelId, message);
            const targets: Target[] = [
                ...state.chosenRooms.map(room => ({ name: destinationName(room), room, channelId: async (): Promise<Reached> => ({ ok: true, channelId: room.channel_id }) })),
                ...state.chosen.map(person => ({ name: nameOf(person), person, channelId: () => dependencies.reach(person) }))
            ];

            const forward = forwarding.then(() => forwardTo(asked, message, note, crossing, targets));
            // a forward that threw still lets the next one go
            forwarding = forward.catch(() => undefined);
            await forward;
        },

        close: clear,

        stop: (): void => {
            isStopped = true;
            stopWatching();
            search.stop();
        }
    };
}
