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
import { reactive } from "vue";
import { messageForError } from "../errors.partial";
import { ChatError, PersonRow, QuoteKind, RoomPick, SidebarRow, TimelineMessage } from "../types.partial";
import { Reached } from "./useDirectMessage.partial";
import { searchPause as defaultSearchPause, useLatestSearch } from "./useLatestSearch.partial";
import { ActionNotice } from "./useMessageActions.partial";
import { QuoteCrossing, quotePreview } from "./useSend.partial";

/** The most conversations one forward reaches, people and channels together. */
export const forwardMax = 5;

/** What the dialog holds while it is open. */
export type ForwardState = {
    /** The message being forwarded, as the reader holds it; null while the dialog is closed. */
    message: TimelineMessage | null;

    /** The room it was forwarded from. */
    sourceChannelId: string | null;

    chosen: PersonRow[];

    chosenRooms: RoomPick[];

    query: string;

    /** The person's optional note, sent as the words of each forward. */
    note: string;

    isSending: boolean;

    /**
     * Why the last forward went nowhere, when every conversation refused it: the dialog stays open
     * with the note and choices and says so inside it. Null otherwise; it goes as the choices change
     * or Forward is pressed again.
     */
    refusal: string | null;
};

/**
 * A send of a forward that did not go: the platform's words where it had any, the failure, which
 * tells the connection from a refusal, and the key of the failed row the send left in its room.
 */
export type ForwardSendFailure = { ok: false, text: string | null, error?: ChatError, key?: string };

/** What the forward reaches outside itself. */
export type ForwardDependencies = {
    /** The same people search New message uses. */
    searchPeople: (query: string) => Promise<{ ok: true, people: PersonRow[] } | { ok: false, error: ChatError }>;

    /** The sidebar's rows: the channels the reader is in are offered, and the original's room is named from them. */
    rooms: () => readonly SidebarRow[];

    /** The reader's one direct message with a person, found or started. */
    reach: (person: PersonRow) => Promise<Reached>;

    /**
     * One ordinary send of the note into a conversation, carrying the original, or with a key a
     * later try of the send under it. A failure answers its words where it has any, the failure,
     * and the key of the row it left in its room, where it left one.
     */
    send: (channelId: string, note: string, message: TimelineMessage, crossing: QuoteCrossing, key?: string) => Promise<{ ok: true } | ForwardSendFailure>;

    notify: (notice: ActionNotice) => void;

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

    /** The people the search found for what is typed, or null before an answer. */
    results: () => PersonRow[] | null;

    /** The channels the reader is in whose names match what is typed, not chosen yet. */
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
     * refused, stays open and says why. Nothing while chat cannot reach its server; after an
     * earlier forward's last send, as one forward goes at a time.
     */
    confirm: () => Promise<void>;

    /** Closes the dialog; while Forwarding, no conversation not yet begun is sent to. */
    close: () => void;

    stop: () => void;
};

/** One conversation a forward goes to, with the name a refusal calls it. */
type Target = { name: string, channelId: () => Promise<Reached> };

/** A conversation that refused a forward, and the platform's words for why. */
type Refused = { name: string, reason: string };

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
function nameOf(person: PersonRow): string {
    return [person.nick_name, person.last_name].filter(part => !!part).join(" ");
}

/**
 * The original as a quote that crosses rooms carries it, a forward's card or a reply's quote: its
 * room named only while that room is a public channel, as the live event names it, so the card
 * reads the same until the next page read names a private room to a reader in it.
 *
 * @param kind How it crosses.
 * @param rows The sidebar's rows, the original's room among them.
 * @param channelId The original's room.
 * @param message The original, as the reader holds it.
 *
 * @returns The crossing a send carries.
 */
export function crossingOf(kind: QuoteKind, rows: readonly SidebarRow[], channelId: string, message: TimelineMessage): QuoteCrossing {
    const room = rows.find(row => row.channel_id === channelId);
    const roomName = room?.room_kind === "channel" && room.is_public ? room.name ?? room.title : null;
    return { kind, quoted: { ...quotePreview(message), kind, room_name: roomName } };
}

/**
 * Creates the forward.
 *
 * @param dependencies What the forward reaches outside itself.
 *
 * @returns The forward.
 */
export function createForwards(dependencies: ForwardDependencies): Forwards {
    const state = reactive<ForwardState>({ message: null, sourceChannelId: null, chosen: [], chosenRooms: [], query: "", note: "", isSending: false, refusal: null });

    let isStopped = false;

    // Each opening of the dialog takes the next number, and so does its closing. A forward goes on
    // only while the dialog it was sent from is still the one open: Cancel while Forwarding stops it
    // before its next conversation, and its end never clears a dialog opened since.
    let opening = 0;

    // The forward whose sends are out, if any. A send already out cannot be called back, so a
    // forward cancelled mid-send finishes it; the next forward waits for that, so two never send at
    // once and the sends keep their order.
    let forwarding: Promise<void> = Promise.resolve();

    const search = useLatestSearch<PersonRow[]>(async query => {
        const answer = await dependencies.searchPeople(query);
        if (!answer.ok) {
            throw answer.error;
        }
        return answer.people;
    }, { pause: dependencies.searchPause ?? defaultSearchPause, isSearchable: query => query.trim() !== "" });

    const count = (): number => state.chosen.length + state.chosenRooms.length;

    /**
     * What was typed found the conversation just chosen, so the name and its search are cleared for
     * the next, as New message's To does; left, the next name would be typed onto the last.
     */
    function clearQuery(): void {
        state.query = "";
        search.set("");
    }

    function clear(): void {
        opening++;
        search.set("");
        Object.assign(state, { message: null, sourceChannelId: null, chosen: [], chosenRooms: [], query: "", note: "", isSending: false, refusal: null });
    }

    /**
     * Sends to each conversation in turn, one at a time, so each refusal is told by its own words
     * and the sends keep their order, until the dialog it was sent from closes; then says how it went.
     *
     * @param asked The opening of the dialog it was sent from.
     * @param message The original.
     * @param note The person's note.
     * @param crossing The original as each send carries it.
     * @param targets The conversations chosen.
     */
    async function forwardTo(asked: number, message: TimelineMessage, note: string, crossing: QuoteCrossing, targets: Target[]): Promise<void> {
        const isStillAsked = (): boolean => !isStopped && asked === opening;

        let forwarded = 0;
        const refused: Refused[] = [];
        for (const target of targets) {
            if (!isStillAsked()) {
                break;
            }
            const reached = await target.channelId();
            // Starting a person's direct message can take many seconds, so a Cancel often lands
            // during it: the send there has not begun, so it never goes. The direct message started
            // stays, as any other would.
            if (!isStillAsked()) {
                break;
            }
            const sent =reached.ok ? await dependencies.send(reached.channelId, note, message, crossing) : reached;
            if (isStopped) {
                return;
            }
            if (sent.ok) {
                forwarded++;
            }
            else {
                refused.push({ name: target.name, reason: sent.text ?? messageForError({ code: "rpc.transport", severity: "failed" }) });
            }
        }

        // Told even after Cancel, since what was sent stays sent; nothing once the session ended.
        if (isStopped) {
            return;
        }

        // Every conversation refused it and the dialog is still open: nothing went, so closing would
        // throw the note and choices away. It stays as it was, Forward ready again, and says why
        // inside it, since a notice sits under the dialog's scrim.
        if (forwarded === 0 && refused.length > 0 && isStillAsked()) {
            state.isSending = false;
            state.refusal = refusalOf(refused);
            return;
        }

        if (forwarded > 0) {
            dependencies.notify({ code: "forwarded", text: `Forwarded to ${forwarded} ${forwarded === 1 ? "conversation" : "conversations"}`, icon: "forward" });
        }
        // Notices keep one per code, so the refusals go in one, naming every conversation refused.
        if (refused.length > 0) {
            dependencies.notify({ code: "forward-refused", text: refusalOf(refused), icon: "alert", tone: "failure" });
        }
        if (isStillAsked()) {
            clear();
        }
    }

    return {
        state,

        results: () => search.results,

        roomResults: (): RoomPick[] => {
            const typed = state.query.trim().toLowerCase();
            if (!typed) {
                return [];
            }
            const chosen = new Set(state.chosenRooms.map(room => room.channel_id));
            return dependencies.rooms()
                .filter(row => row.is_member && row.room_kind === "channel" && !chosen.has(row.channel_id) && (row.name ?? "").toLowerCase().includes(typed))
                .map(row => ({ channel_id: row.channel_id, name: row.name ?? row.title, room_kind: row.room_kind, is_public: row.is_public, icon_url: row.icon_url, dm_people: row.dm_people ?? null, dm_names: row.dm_names ?? null, dm_other_count: row.dm_other_count ?? null }));
        },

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

        setQuery: (query: string): void => {
            state.query = query;
            search.set(query);
        },

        choose: (person: PersonRow): void => {
            if (count() < forwardMax && !state.chosen.some(p => p.person_alias_guid === person.person_alias_guid)) {
                state.chosen.push(person);
                state.refusal = null;
                clearQuery();
            }
        },

        unchoose: (person: PersonRow): void => {
            state.chosen = state.chosen.filter(p => p.person_alias_guid !== person.person_alias_guid);
            state.refusal = null;
        },

        chooseRoom: (room: RoomPick): void => {
            if (count() < forwardMax && !state.chosenRooms.some(r => r.channel_id === room.channel_id)) {
                state.chosenRooms.push(room);
                state.refusal = null;
                clearQuery();
            }
        },

        unchooseRoom: (room: RoomPick): void => {
            state.chosenRooms = state.chosenRooms.filter(r => r.channel_id !== room.channel_id);
            state.refusal = null;
        },

        confirm: async (): Promise<void> => {
            const message = state.message;
            const sourceChannelId = state.sourceChannelId;
            if (isStopped || state.isSending || !message || !sourceChannelId || count() === 0 || dependencies.isConnectionDown()) {
                return;
            }

            state.isSending = true;
            state.refusal = null;
            const asked = opening;
            const note = state.note;
            const crossing = crossingOf("forward", dependencies.rooms(), sourceChannelId, message);
            const targets: Target[] = [
                ...state.chosenRooms.map(room => ({ name: room.name, channelId: async (): Promise<Reached> => ({ ok: true, channelId: room.channel_id }) })),
                ...state.chosen.map(person => ({ name: nameOf(person), channelId: () => dependencies.reach(person) }))
            ];

            const forward = forwarding.then(() => forwardTo(asked, message, note, crossing, targets));
            // a forward that threw still lets the next one go
            forwarding = forward.catch(() => undefined);
            await forward;
        },

        close: clear,

        stop: (): void => {
            isStopped = true;
            search.stop();
        }
    };
}
