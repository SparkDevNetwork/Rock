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
// Starting a direct message. The person picks people from the platform's search; people who
// already share a conversation open it, and otherwise a draft opens. A draft is only on this
// device: nothing exists anywhere else until its first message, which asks Rock for the conversation.
// Rock is the only one that creates a conversation, so a person cannot start one with somebody
// Rock would not let them reach.
//
// Each first message moves through one phase at a time: Rock is asked once; a refusal is final;
// a conversation the platform does not hold yet is waited for, tried on the person's membership
// signal or after growing waits, under one row and one send key so it posts once. The draft stays
// on screen holding the text until its conversation is: a draft goes only when an open succeeds
// or the message is posted. A first message that ends failed is never left where the person
// cannot see it: in its conversation as a failed row, on its draft with a sentence, or in the
// error toast with the text kept for their next draft to the same people.
//
// A failed first message went to the platform, which may have posted it before the answer was
// lost, so it is only ever tried again as itself, its own text under its own row and key. Text the
// person changed on its draft is a new message under a new key, sent to the conversation Rock
// already made; the failed one stays a failed row there with its own Retry, or goes when a copy
// shows it was posted after all. A refused one never left Rock, so its text is the only copy and
// goes back in the box for the person to send.
//
// The words in the box are the draft of the people chosen, kept with every other draft on this
// device, so going on to somebody else, or a reload, leaves them for whoever they were written to.
// A first message has one owner at a time. Until Rock answers it is New message's own, kept there
// under its key; from the answer on it is the sender's row in that conversation, which New message
// only points at, so deleting or sending it in either place ends it in both. One a reload cut short
// comes back failed whoever had it, and Try again goes on from there under the same key.
//
// New message begins afresh or with people chosen, and from then on every change to the people
// chosen looks up the conversation they already have. Only the newest lookup lands, however the
// answers arrive, and the view says it is looking only once one has taken a moment, so a quick
// answer never flashes it. People who have a conversation send to it, and its last few messages
// are read to show in place, so the person sees what they would be continuing; new people get a
// draft.
import { reactive, ref, shallowReactive, toRaw } from "vue";
import { failedWords, isDoorUndecided, messageForError, peopleSearchFailed } from "../errors.partial";
import { computeBackoff } from "../platformCall.partial";
import { ChatError, ChatPerson, PersonRow, SidebarRow, TimelineMessage } from "../types.partial";
import { createDrafts, Drafts, joined as joinDrafts, peoplePlace } from "./useDrafts.partial";
import { defaultRetryDelay } from "./useHistory.partial";
import { maskHeld, MessageMask } from "../heldMessage.partial";
import { newLocalId, noKeySentence, Sender, SendTry } from "./useSend.partial";
import { PlatformLimits } from "./useSession.partial";

export type { PersonRow };

/**
 * How many times a first message is tried after Rock made its conversation and the platform had
 * not taken it. Each wait's ceiling doubles from the reconnect base, so with the default 1 s base
 * the fifth is 16 s and the five take about half a minute at most; past that the platform is not
 * about to take it, and the person decides with the ordinary failed message.
 */
const maxRetriedSends = 5;

/** How long a lookup runs before New message says it is looking, so a quick answer shows nothing. */
export const lookupSlowAfter = 300;

/** Shown on a draft whose message could not be sent because the platform does not hold its conversation. */
const notReadySentence = "The conversation is not ready yet, so your message was not sent. Send it again in a moment.";

/** What Rock's door answers when asked for a conversation. */
export type DoorResult = {
    /** "ok", or the refusal's code. */
    code: string;

    /** The conversation, when there is one. */
    channelGuid: string | null;

    /** True when Rock made the conversation but the platform has not taken it yet. */
    isPending: boolean;

    /** The sentence to show for a refusal. */
    message: string | null;

    /** The person a refusal is about, when it is about one. */
    personAliasGuid: string | null;
};

/** A conversation that has not been sent its first message yet. */
export type DirectMessageDraft = {
    people: PersonRow[];

    /** The first message, kept while it is on its way and after it is refused or fails. */
    body: string;

    /** "starting" from a send until the message is posted, refused or failed. */
    status: "draft" | "starting";

    /** The conversation Rock answered, while the platform has not shown it to the person yet. */
    channelGuid: string | null;

    /**
     * Where its first message is, for New message to draw on it: Rock asked, the conversation
     * waited for, a send on its way, or failed with Try again; null before a send and once one
     * is refused, since a refusal leaves only the text.
     */
    phase?: DraftPhase;

    /**
     * When the first message's send began, in milliseconds, stamped as its phase leaves idle for
     * asking, waiting or trying, so New message times its quiet second before Sending… from the
     * send's start as a conversation does.
     */
    startedAt?: number;
};

/** The part of a first message's phase a draft draws. */
export type DraftPhase = "asking" | "waiting" | "trying" | "failed" | null;

/**
 * What New message knows of the conversation the people chosen already have: nobody chosen, a
 * lookup on its way, a failed lookup, a conversation found by id, or a new one.
 */
export type DirectMessageLookup = {
    status: "idle" | "waiting" | "failed" | "found" | "new";
    channelId: string | null;
    isSlow: boolean;
};

/** What the direct messages reach outside themselves. */
export type DirectMessageDependencies = {
    /** Where the words for each set of people are kept, with their first messages; for the page alone without it. */
    drafts?: Pick<Drafts, "isKept" | "of" | "write" | "append" | "flush" | "firstSends" | "peopleWritten" | "holdFirst" | "dropFirst">;

    /** Whose rows hold every first message Rock has a conversation for; without it each is taken to have one. */
    rows?: Pick<Sender, "holds" | "discard" | "putFailed">;

    /** The platform's people search. */
    search: (query: string) => Promise<{ ok: true, people: PersonRow[] } | { ok: false, error: ChatError }>;

    /** The platform's lookup of the conversation these people already share, by alias guid. */
    findConversation: (personAliasGuids: string[]) => Promise<{ ok: true, channelId: string | null } | { ok: false, error: ChatError }>;

    /** Rock's door, which finds or creates the conversation. */
    startConversation: (personAliasGuids: string[]) => Promise<DoorResult>;

    /** The newest few messages of a conversation, oldest first, read through its history; none here reads nothing. */
    recentMessages?: (channelId: string) => Promise<TimelineMessage[]>;

    /**
     * Opens a channel on screen. False when the platform refused it or it could not load. A
     * conversation a first message is starting names its people, as the platform lists it only
     * once that message is written.
     */
    openChannel: (channelId: string, startedWith?: PersonRow[]) => boolean | Promise<boolean>;

    /**
     * The ordinary send. Resolves true when the platform confirmed it. A first message passes its
     * try, which names the same row every time.
     */
    send: (channelId: string, body: string, attempt?: SendTry) => Promise<boolean>;

    /** Return true when no row took the words and the room's box handles them instead. */
    checkFailedSend?: (channelId: string, localId: string, body: string) => boolean;

    /** The first wait before a try and the longest; the history's by default. */
    retryDelay?: () => { baseMs: number, capMs: number };

    /** The platform's limits, from the latest token exchange: the most people a conversation holds besides the one starting it. */
    limits: () => Pick<PlatformLimits, "dm_max_others">;

    /** Waits; a timer by default. */
    sleep?: (ms: number) => Promise<void>;

    /** Spreads the waits of many clients apart; Math.random by default. */
    random?: () => number;

    /** Tells the person about a failure that has no draft on screen to show it. */
    report?: (error: ChatError) => void;

    /**
     * Appends unsent words when the conversation opens, either a refusal while the person
     * was elsewhere or new words they typed before retrying a failed first message.
     */
    holdText?: (channelId: string, text: string) => void;

    /** What the reader may see of a message, applied to the found conversation's look as it is written. Required, so a holder wired without the people blocked does not compile. */
    mask: MessageMask;
};

/** The direct messages a shell holds. */
export type DirectMessages = {
    /** The people picked so far. */
    chosen: PersonRow[];

    /** First messages that Reload could interrupt, including after their draft closed. */
    readonly hasPending: boolean;

    /** Whether a first message is on its way, failed or kept for its people. Words in the box are a draft, counted there. */
    readonly hasUnsent: boolean;

    /** The words in the box: the draft of the people chosen. */
    readonly boxText: string;

    /** The draft on screen, or null. */
    draft: DirectMessageDraft | null;

    /** The sentence for the last thing that failed, or null. */
    error: string | null;

    /** The conversation the people chosen already have, as New message last looked it up. */
    lookup: DirectMessageLookup;

    /** Look up the current selection again after a failure. */
    retryLookup: () => void;

    /** The last few messages of the conversation found, oldest first; null until read, or when the read failed. */
    recent: TimelineMessage[] | null;

    /** The people blocked gained someone: the found conversation's look is masked again, in place. */
    remask: () => void;

    /** A refusal Rock gave about one of the people chosen, for the strip that offers to take them out. */
    refused: { person: PersonRow, text: string } | null;

    /** Begins New message afresh, or with these people chosen, looking up what they already have. */
    begin: (people?: PersonRow[]) => void;

    /** Empties a draft whose first message failed, dropping that message for good. */
    discardFailed: () => void;

    /** The people the platform's search answers for the text typed; fails with the sentence to show when it cannot. */
    search: (query: string) => Promise<PersonRow[]>;

    /** Picks a person. False when eight are already picked. */
    choose: (person: PersonRow) => boolean;

    /** Takes a picked person back out. */
    unchoose: (personAliasGuid: string) => void;

    /** Opens the conversation the picked people share, or a draft for them. */
    open: () => Promise<void>;

    /** Sends a draft's first message, or a message to the conversation found. True when it was sent. */
    sendFirst: (body: string) => Promise<boolean>;

    /** The text in the composer's box changed, so the draft holds what the person sees. */
    edit: (body: string) => void;

    /** The person's membership changed; a conversation Rock made may now be on the platform. */
    membershipChanged: (channelId?: string | null) => Promise<void>;

    /** Closes the draft and forgets the picked people, whose words stay theirs. A first message Rock has a conversation for is still sent. */
    close: () => void;

    /**
     * A conversation came on screen, showing some of its people of a count that leaves out anybody
     * inactive. What was written to exactly its people belongs there, which only the platform's own
     * lookup can say; anything else stays with those it was written to.
     */
    conversationShown: (channelId: string, shown: ReadonlyArray<Pick<PersonRow, "person_alias_guid">>, count: number) => Promise<void>;

    /** Moves what was written to people, the ones chosen by default, into the conversation they have: words to its box, messages not sent to its rows. */
    handOver: (channelId: string, people?: ReadonlyArray<Pick<PersonRow, "person_alias_guid">>) => void;

    /**
     * The one conversation the reader has with a person, for a forward or a reply in a direct
     * message: the one they share, or one Rock starts, once the platform holds it. Nothing is
     * opened or sent; a failure answers its words and the failure they tell.
     */
    reach: (person: PersonRow) => Promise<Reached>;

    /** Stops everything a first message would still do, because the shell is going away. */
    stop: () => void;
};

/**
 * A person's direct message reached, or why it could not be: the words the person reads, and the
 * failure they tell, so one the whole chat's connection state explains is left to that state.
 */
export type Reached = { ok: true, channelId: string } | { ok: false, text: string, error: ChatError };

/** How many times a conversation Rock is still making is looked for before it is given up on. An estimate. */
export const reachLooks = 6;

/**
 * Where a first message is. Asking: Rock has not answered. Waiting: Rock made the conversation
 * and the platform has not taken it, so a try comes on a signal or a wait. Trying: a send is on
 * its way. Sent, refused and failed are where it ends, though a failed one is sent again from its
 * draft as its retry.
 */
type FirstMessagePhase = "asking" | "waiting" | "trying" | "sent" | "refused" | "failed";

/** One first message, from the send that asks Rock to where it ends. */
type FirstMessage = {
    phase: FirstMessagePhase;

    people: PersonRow[];

    /** The text every try sends, fixed at the first: its key stands for this text alone. */
    body: string;

    /** The row its tries share, so they carry one key and show as one message. */
    localId: string;

    /** The conversation Rock answered, once it has. From then on the sender's row is the message. */
    channelId: string | null;

    /** Whether the last page left it on the device, where another tab may have gone on with it. */
    isRestored?: boolean;

    /** Retried sends made while waiting for the platform. */
    tries: number;

    /** The draft it shows on, which is on screen only while it is the shell's draft. */
    draft: DirectMessageDraft | null;

    /** True once its conversation replaced its draft, so its row is in front of the person. */
    isShown: boolean;
};

/**
 * Whether the sidebar shows the New message button. Rock checks the same right again when the
 * conversation is asked for, so this only spares a person a button that would be refused.
 *
 * @param session The part of the session that says whether the person may start one.
 *
 * @returns True when the button shows.
 */
/** How many people New message's Recent offers. */
export const recentPeopleCount = 5;

/**
 * The people New message offers as Recent before a name is typed: the other person of each
 * two-person conversation in the sidebar, newest first, read from the rows as they are, so no call
 * is made and the list follows the sidebar. A person the reader cannot start a conversation with
 * is left out: one the platform no longer lists, or blocked either way, which the row's send
 * refusal says, and one the reader blocked. A row that only refuses a send for a read-only room or
 * maintenance keeps its person.
 *
 * @param rows The sidebar's rows.
 * @param isBlocked Whether the reader blocked a person.
 * @param chosen The people already chosen, by alias.
 *
 * @returns At most five people.
 */
export function recentPeople(rows: readonly SidebarRow[], isBlocked: (personAliasGuid: string) => boolean, chosen: readonly string[]): PersonRow[] {
    const picked = new Set(chosen.map(guid => guid.toLowerCase()));
    return rows
        .filter(row => row.room_kind === "person" && row.dm_people?.length === 1 && !(row.can_post_code ?? "").startsWith("authz.dm_"))
        .map(row => ({ at: row.last_message_at ? Date.parse(row.last_message_at) : 0, person: (row.dm_people as ChatPerson[])[0] }))
        .filter(({ person }) => !isBlocked(person.person_alias_guid) && !picked.has(person.person_alias_guid.toLowerCase()))
        .sort((a, b) => b.at - a.at)
        .slice(0, recentPeopleCount)
        .map(({ person }) => ({ person_alias_guid: person.person_alias_guid, nick_name: person.nick_name ?? "", last_name: person.last_name ?? "", avatar_url: person.avatar_url, campus_id: null }));
}

export function isNewMessageShown(session: { canStartDm?: boolean | null }): boolean {
    return session.canStartDm === true;
}

/**
 * Whether the composer keeps the text in its box when it hands it over. A draft's first message
 * that Rock refuses has no failed row in a feed to keep it on, so the box keeps it until the draft
 * goes away; an ordinary send's failure stays on its own row with a retry.
 *
 * @param draft The draft on screen, or null.
 *
 * @returns True while a draft is on screen.
 */
export function isTextKeptOnSend(draft: DirectMessageDraft | null): boolean {
    return draft !== null;
}

/**
 * Creates the direct messages.
 *
 * @param dependencies What they reach outside themselves.
 *
 * @returns The direct messages.
 */
export function createDirectMessages(dependencies: DirectMessageDependencies): DirectMessages {
    const drafts = dependencies.drafts ?? createDrafts({ storage: null, tenantId: "", personAliasGuid: "", signInMark: null });

    const state = reactive({
        get hasPending(): boolean {
            return startsInFlight.value > 0 || waiting.size > 0 || state.draft?.status === "starting";
        },
        get hasUnsent(): boolean {
            return state.hasPending || [...kept.values()].some(messages => messages.some(isUnsent)) || state.draft?.phase === "failed"
                || !!state.draft && !!queuedOn.get(toRaw(state.draft))?.length;
        },
        get boxText(): string {
            return drafts.of(box.value).text;
        },
        chosen: [] as PersonRow[],
        draft: null as DirectMessageDraft | null,
        error: null as string | null,
        lookup: { status: "idle", channelId: null, isSlow: false } as DirectMessageLookup,
        recent: null as TimelineMessage[] | null,
        refused: null as { person: PersonRow, text: string } | null
    });

    const sleep = dependencies.sleep ?? ((ms: number): Promise<void> => new Promise(resolve => setTimeout(resolve, ms)));
    const random = dependencies.random ?? Math.random;
    const mask = dependencies.mask;

    /** Conversations the person was added to while Rock had not answered yet. */
    const arrived = new Set<string>();

    /** Asks of Rock still on their way; arrivals are kept only while there is one. */
    const startsInFlight = ref(0);

    /** First messages waiting for the platform to take their conversation, or being tried. */
    const waiting = shallowReactive(new Set<FirstMessage>());

    /** The first message each draft carries, by the draft's raw object, since the state hands out proxies. */
    const carriedBy = new WeakMap<DirectMessageDraft, FirstMessage>();

    /**
     * Failed first messages a draft tries again before its own, oldest first, by the draft's raw
     * object. Their text is not in the box, which holds the draft's own message.
     */
    const queuedOn = new WeakMap<DirectMessageDraft, FirstMessage[]>();

    /**
     * First messages the person could not see end, by the people they were for and in the order
     * they ended, so the next draft to those people takes them up instead of losing them, each
     * tried again under its own row. A list, since two first messages to the same people can both
     * be on their way when the person leaves.
     */
    const kept = shallowReactive(new Map<string, FirstMessage[]>());

    /**
     * The people whose box holds words Rock refused, which are their next message rather than words
     * beside a failed one, and the message they were, whose key they go under again if unchanged.
     */
    const refusedTo = new Map<string, FirstMessage>();

    /** The people and conversations the platform said do not belong together, so it is asked once. */
    const mismatched = new Set<string>();

    let isStopped = false;

    // Only once New message has begun does a change to the people chosen look them up.
    let isBegun = false;

    // Each lookup and each close moves this on, so an older answer landing late is dropped.
    let lookupGeneration = 0;
    let slowTimer: ReturnType<typeof setTimeout> | null = null;

    /** The place the box types into: its people's, or with nobody chosen yet, nobody's. */
    const box = ref(peoplePlace([]));

    /** What the box held as it came to its place: the words already waiting there, and those that came along. */
    let boxHeld = { waiting: "", brought: "" };

    // A first message the last page never saw end. That page, or another tab, may have posted it, so
    // it is only ever tried again as itself.
    for (const { localId, channelId, body, people } of drafts.firstSends()) {
        const message: FirstMessage = {
            phase: "failed", people: people.map(person => ({ ...person, last_name: "", avatar_url: null })),
            body, localId, channelId, tries: 0, draft: null, isShown: false, isRestored: true
        };
        keep(message);
        tellLeft(message, { code: "door.first_message_failed", severity: "failed" }, "may not have sent. It's kept in New message to them.");
    }

    /**
     * Takes the box to the people now chosen. The words being written follow them, so taking someone
     * out never loses what the person wrote; words that were waiting for the people before, and were
     * left as they were, stay with those people.
     */
    function moveBox(people: PersonRow[]): void {
        const place = peoplePlace(people);
        if (place === box.value) {
            return;
        }

        const isLeftAlone = state.boxText === joinDrafts(boxHeld.waiting, boxHeld.brought);
        const brought = isLeftAlone ? boxHeld.brought : state.boxText;
        drafts.write(box.value, isLeftAlone ? boxHeld.waiting : "");
        box.value = place;
        boxHeld = { waiting: state.boxText, brought };
        drafts.write(place, joinDrafts(boxHeld.waiting, brought));
    }

    /** Takes sent words out of the box they were written in, unless it holds others by now. */
    function clearSent(place: string, body: string): void {
        if (drafts.of(place).text === body) {
            drafts.write(place, "");
            refusedTo.delete(place);
        }
    }

    /** The key words go under: the one they were refused under while they are the same, else a new one. */
    function keyFor(place: string, body: string): string | null {
        const refused = refusedTo.get(place);
        return refused?.body === body ? refused.localId : newLocalId();
    }

    /**
     * A first message Rock refused has no row to be tried from, so its words go back in its people's box.
     *
     * @returns False once the person has signed out, when the words are let go everywhere.
     */
    function giveBack(message: FirstMessage): boolean {
        const place = peoplePlace(message.people);
        // Older than what is being written there, and newer than one given back before it.
        const isTaken = drafts.of(place).text === message.body || drafts.append(place, message.body, !refusedTo.has(place));
        if (isTaken) {
            refusedTo.set(place, message);
        }
        else if (message.draft) {
            message.draft.body = "";
        }
        drafts.flush();
        drafts.dropFirst(message.localId);
        return isTaken;
    }

    /** Whether a first message still waits to be sent: New message's own, or one whose row the sender still holds. */
    function isUnsent(message: FirstMessage): boolean {
        return message.phase !== "sent" && (!message.channelId || (dependencies.rows?.holds(message.localId) ?? true));
    }

    /** Gives a first message that was not sent to the sender, as the row it is tried from in its conversation. */
    function putInRoom(message: FirstMessage, channelId: string): void {
        message.channelId = channelId;
        drafts.holdFirst(message);
        dependencies.rows?.putFailed({ localId: message.localId, channelId, body: message.body });
    }

    /** A send that broke before its row went up left the message with no owner, so it gets its row now. */
    function keepRow(message: FirstMessage): void {
        if (message.channelId && !isUnsent(message)) {
            putInRoom(message, message.channelId);
        }
    }

    /** What is kept for these people and still to be sent, with what other tabs did to it since. */
    function keptFor(key: string): FirstMessage[] {
        const messages = (kept.get(key) ?? []).filter(isUnsent);
        if (!messages.some(message => message.isRestored && !message.channelId)) {
            return messages;
        }

        const saved = new Map(drafts.firstSends().map(message => [message.localId, message.channelId]));
        return messages.filter(message => {
            const channelId = saved.get(message.localId);
            if (channelId && !message.channelId) {
                putInRoom(message, channelId);
            }
            // Another tab sent it, deleted it, or put its words back in the box; a full device may only have had no room for it.
            return !message.isRestored || !!message.channelId || channelId !== undefined || !drafts.isKept;
        });
    }

    /** These people have a conversation, so each message kept for them without one is tried from there. */
    function placeKept(key: string, channelId: string): void {
        keptFor(key).filter(message => !message.channelId).forEach(message => putInRoom(message, channelId));
    }

    function handOver(channelId: string, people: ReadonlyArray<Pick<PersonRow, "person_alias_guid">> = state.chosen): void {
        const place = peoplePlace(people);
        if (people.length === 0) {
            return;
        }

        placeKept(place, channelId);
        kept.delete(place);
        const { text } = drafts.of(place);
        if (text.trim()) {
            drafts.write(place, "");
            refusedTo.delete(place);
            dependencies.holdText?.(channelId, text);
        }
    }

    async function conversationShown(channelId: string, shown: ReadonlyArray<Pick<PersonRow, "person_alias_guid">>, count: number): Promise<void> {
        const own = [...kept.values()].flat().filter(message => !message.channelId).map(message => message.people.map(person => person.person_alias_guid.toLowerCase()));
        const waitingSets = new Map([...drafts.peopleWritten(), ...own].map(guids => [peoplePlace(guids.map(guid => ({ person_alias_guid: guid }))), guids]));
        const generation = lookupGeneration;
        await Promise.all([...waitingSets].map(async ([place, guids]) => {
            const pair = `${place}>${channelId}`;
            // The sidebar's list can only rule people out; most words are for somebody else, and ask nothing.
            if (mismatched.has(pair) || shown.length === 0 || count > guids.length || !shown.every(person => guids.includes(person.person_alias_guid.toLowerCase()))) {
                return;
            }

            const found = await dependencies.findConversation(guids).catch(() => null);
            if (!found?.ok || isStopped) {
                return;
            }
            if (found.channelId?.toLowerCase() !== channelId.toLowerCase()) {
                mismatched.add(pair);
                return;
            }
            // Begun again for them meanwhile, New message holds what they are writing now.
            if (box.value !== place || generation === lookupGeneration) {
                handOver(channelId, guids.map(guid => ({ person_alias_guid: guid })));
            }
        }));
    }

    /** Whether a first message's draft is the one on screen. */
    function isOnScreen(message: FirstMessage): boolean {
        return message.draft !== null && state.draft !== null && toRaw(state.draft) === toRaw(message.draft);
    }

    /** The phase a draft draws for a first message's: a sent or refused one leaves nothing to draw. */
    function drawnPhase(phase: FirstMessagePhase): DraftPhase {
        return phase === "sent" || phase === "refused" ? null : phase;
    }

    /** Moves a draft to a phase, stamping when a send begins: the phase leaves idle (none or failed) for a busy one. */
    function drawPhase(draft: DirectMessageDraft, phase: DraftPhase): void {
        const isBusy = (p: DraftPhase | undefined): boolean => p === "asking" || p === "waiting" || p === "trying";
        if (isBusy(phase) && !isBusy(draft.phase)) {
            draft.startedAt = Date.now();
        }
        draft.phase = phase;
    }

    /** Moves a first message to a phase, and its draft with it, so the draft always draws where it is. */
    function setPhase(message: FirstMessage, phase: FirstMessagePhase): void {
        message.phase = phase;
        if (phase === "sent") {
            letGo(message);
        }
        if (message.draft) {
            drawPhase(message.draft, drawnPhase(phase));
        }
    }

    /** Ties a first message to a draft, so a send from that draft finds it. */
    function carry(draft: DirectMessageDraft, message: FirstMessage): void {
        carriedBy.set(toRaw(draft), message);
        message.draft = draft;
        drawPhase(draft, drawnPhase(message.phase));
    }

    /** Keeps a first message's text for the next draft to its people. */
    function keep(message: FirstMessage): void {
        const key = peoplePlace(message.people);
        const list = kept.get(key) ?? [];
        if (!list.includes(message)) {
            list.push(message);
        }
        kept.set(key, list);
    }

    /** One posted while it was kept has nothing left to keep. */
    function letGo(message: FirstMessage): void {
        drafts.dropFirst(message.localId);
        const key = peoplePlace(message.people);
        const left = (kept.get(key) ?? []).filter(m => m !== message);
        if (left.length > 0) {
            kept.set(key, left);
        }
        else {
            kept.delete(key);
        }
    }

    /** Deletes a failed first message where it is: its row, which clears the device's copy, or here while it has none. */
    function discard(message: FirstMessage): void {
        if (message.channelId && dependencies.rows?.holds(message.localId)) {
            dependencies.rows.discard(message.localId);
        }
        else {
            drafts.dropFirst(message.localId);
        }
    }

    /** Tells the person in the toast about a first message whose draft they had left. */
    function reportLeft(message: FirstMessage, error: Omit<ChatError, "text">, reason: string): void {
        if (message.phase !== "refused") {
            keep(message);
        }
        tellLeft(message, error, `could not be sent. ${reason}`);
    }

    function tellLeft(message: FirstMessage, error: Omit<ChatError, "text">, what: string): void {
        const names = message.people.map(p => p.nick_name).join(", ");
        dependencies.report?.({ ...error, text: `Your message to ${names} ${what}` });
    }

    /**
     * Takes the draft off the screen. A failed first message the person read on it still has its
     * text and its row, so they wait for the next draft to the same people, and so do the failed
     * ones it was to try first; a first message on its way carries on alone. The words in the box
     * stay with their people.
     */
    function leaveDraft(): void {
        const draft = state.draft;
        if (!draft) {
            return;
        }

        // Older than the draft's own message, so they are kept ahead of it.
        for (const queued of queuedOn.get(toRaw(draft)) ?? []) {
            keep(queued);
        }

        const message = carriedBy.get(toRaw(draft));
        if (message?.phase === "failed") {
            keep(message);
        }

        state.draft = null;
    }

    /**
     * Opens a first message's conversation in place of its draft. The draft goes only once the
     * conversation is on screen, so a refused open leaves the person on the draft with the text.
     *
     * @returns True when the conversation replaced the draft.
     */
    async function showConversation(message: FirstMessage): Promise<boolean> {
        const isOpened = await dependencies.openChannel(message.channelId as string, message.people);
        if (isStopped) {
            return false;
        }

        // Opening can close New message before history answers. Once the retry posts,
        // the conversation owns the remaining words even if that open is interrupted.
        if (isOpened || (message.phase === "sent" && !isOnScreen(message))) {
            handOver(message.channelId as string, message.people);
        }

        // An open the person replaced by going elsewhere leaves nothing to take off the screen.
        if (isOpened && isOnScreen(message)) {
            state.draft = null;
            message.isShown = true;
        }

        return message.isShown;
    }

    /** Settles a first message whose send has answered, so the person can see where it ended. */
    async function finish(message: FirstMessage, isSent: boolean): Promise<void> {
        waiting.delete(message);

        if (isSent) {
            setPhase(message, "sent");

            // Posted, so the draft goes whatever the open answers: kept, it would offer to send
            // the message a second time.
            if (isOnScreen(message)) {
                await showConversation(message);
                // It would not open, but it is there: what the person writes next is sent to it.
                if (!isStopped && isOnScreen(message)) {
                    state.draft = null;
                    if (state.chosen.length > 0) {
                        showFound(++lookupGeneration, message.channelId as string);
                    }
                }
            }
            return;
        }

        setPhase(message, "failed");

        if (!message.isShown && isOnScreen(message)) {
            await showConversation(message);
        }
        if (isStopped) {
            return;
        }

        // The platform still does not hold it: the draft keeps the text and is its retry.
        if (isOnScreen(message) && message.draft) {
            keepRow(message);
            message.draft.status = "draft";
            state.error = notReadySentence;
            return;
        }

        // Rock made the room even if the person left while it was being made. The next
        // lookup finds that room, so words without a row belong in its box, never on a retry.
        const handled = dependencies.checkFailedSend?.(message.channelId as string, message.localId, message.body);
        if (handled) {
            drafts.dropFirst(message.localId);
        }
        if (message.isShown || handled) {
            return;
        }

        reportLeft(message, { code: "door.first_message_failed", severity: "failed" }, "The conversation is not ready yet. Your text is kept for your next message to them.");
    }

    /**
     * Tries a waiting first message once, unless a try is already on its way or it has ended.
     * A held conversation, one the membership signal says the platform has, opens before the send
     * so the row shows sending in it; a refused open leaves the draft and the try goes on.
     */
    async function tryWaiting(message: FirstMessage, isHeld: boolean): Promise<void> {
        if (message.phase !== "waiting" || isStopped) {
            return;
        }

        // Marked before any await, so a signal and a wait ending together send it once.
        setPhase(message, "trying");
        message.tries++;
        const isLast = message.tries >= maxRetriedSends;

        if (isHeld && isOnScreen(message)) {
            await showConversation(message);
            if (isStopped) {
                return;
            }
        }

        const isSent = await sendTry(message, isLast);
        if (isStopped) {
            return;
        }

        if (isSent || isLast) {
            await finish(message, isSent);
        }
        else {
            setPhase(message, "waiting");
        }
    }

    /**
     * Waits for the platform to take a first message's conversation: a try after each of a run of
     * growing waits until it ends. A membership signal tries it sooner, and the wait ending then
     * finds it ended or on its way.
     */
    async function waitForConversation(message: FirstMessage): Promise<void> {
        setPhase(message, "waiting");
        waiting.add(message);

        let attempt = 0;
        while ((message.phase === "waiting" || message.phase === "trying") && !isStopped) {
            const delay = dependencies.retryDelay?.() ?? defaultRetryDelay;
            await sleep(computeBackoff(attempt++, delay.baseMs, delay.capMs, random));
            await tryWaiting(message, false);
        }
    }

    /**
     * Sends one try of a first message's row. A send that rejects is a failed try, so the message
     * still ends where the person can see it rather than leaving its draft starting for good.
     */
    async function sendTry(message: FirstMessage, isLast: boolean): Promise<boolean> {
        try {
            return await dependencies.send(message.channelId as string, message.body, { localId: message.localId, isLast });
        }
        catch {
            return false;
        }
    }

    /**
     * Tries a draft's queued failed messages again, oldest first, each as itself, asking Rock for
     * the conversation of one that has none yet. Stops at the
     * first that fails, since the ones after it would fail the same way and must not post ahead
     * of it.
     *
     * @returns True when none is left.
     */
    async function retryQueued(draft: DirectMessageDraft): Promise<boolean> {
        const queued = queuedOn.get(toRaw(draft)) ?? [];
        while (queued.length > 0) {
            const message = queued[0];
            message.phase = "trying";
            // The queued message has no draft of its own, so the draft sending it draws its try.
            drawPhase(draft, "trying");
            let refusal: string | null = null;
            if (!message.channelId) {
                const { channelId, answer } = await askRock(message);
                refusal = channelId ? null : refusalReason(answer);
                if (channelId && !isStopped) {
                    message.channelId = channelId;
                    drafts.holdFirst(message);
                }
            }
            const isSent = !isStopped && refusal === null && await sendTry(message, true);
            if (isStopped) {
                return false;
            }

            if (!isSent) {
                message.phase = "failed";
                keepRow(message);
                draft.phase = "failed";
                if (state.draft && toRaw(state.draft) === toRaw(draft)) {
                    draft.status = "draft";
                    state.error = refusal ?? notReadySentence;
                }
                else {
                    reportLeft(message, { code: "door.first_message_failed", severity: "failed" }, refusal ?? "The conversation is not ready yet. Your text is kept for your next message to them.");
                }
                return false;
            }

            message.phase = "sent";
            letGo(message);
            queued.shift();
        }

        return true;
    }

    /** Sends a first message once, as an ordinary send of its row, and settles it by the answer. */
    async function sendOnce(message: FirstMessage): Promise<boolean> {
        setPhase(message, "trying");
        const isSent = await sendTry(message, true);
        if (isStopped) {
            return false;
        }

        await finish(message, isSent);
        return isSent;
    }

    /** Asks Rock for the conversation of a first message's people: its id where Rock gave one, and whether it arrived meanwhile. */
    async function askRock(message: FirstMessage): Promise<{ answer: DoorResult, channelId: string | null, hasArrived: boolean }> {
        startsInFlight.value++;
        let answer: DoorResult;
        try {
            answer = await dependencies.startConversation(message.people.map(p => p.person_alias_guid));
        }
        catch {
            // Rock could not be reached, so nothing was made: it ends like a refusal, on the
            // draft or in the toast with the text kept, and a send from the draft asks again.
            answer = { code: "door.unreachable", channelGuid: null, isPending: false, message: null, personAliasGuid: null };
        }
        finally {
            startsInFlight.value--;
        }

        const channelId = answer.code === "ok" && answer.channelGuid ? answer.channelGuid.toLowerCase() : null;
        const hasArrived = channelId !== null && arrived.has(channelId);
        if (startsInFlight.value === 0) {
            arrived.clear();
        }
        return { answer, channelId, hasArrived };
    }

    function refusalReason(answer: DoorResult): string {
        return answer.message ?? failedWords("Couldn't start the conversation.").alone;
    }

    /** Asks Rock for a first message's conversation and takes it from there by the answer. */
    async function start(draft: DirectMessageDraft, message: FirstMessage): Promise<boolean> {
        const { answer, channelId, hasArrived } = await askRock(message);

        // The shell is going away, so there is nobody left to tell or to keep the text for.
        if (isStopped) {
            return false;
        }

        // A refusal is Rock's answer and no wait changes it. A person still on the draft is told
        // there; one who left it is told in the toast, and the text waits for their next draft.
        if (!channelId) {
            setPhase(message, "refused");
            const reason = refusalReason(answer);
            if (!giveBack(message)) {
                draft.status = "draft";
                return false;
            }
            if (isOnScreen(message)) {
                draft.status = "draft";
                state.error = reason;

                // A refusal about one of the people also names them, for the strip that offers
                // to take them out.
                const named = answer.personAliasGuid?.toLowerCase();
                const person = named ? message.people.find(p => p.person_alias_guid.toLowerCase() === named) : undefined;
                state.refused = person ? { person, text: reason } : null;
            }
            else {
                reportLeft(message, { code: "door.first_message_refused", severity: "permission" }, reason);
            }
            return false;
        }

        message.channelId = channelId;
        draft.channelGuid = channelId;
        // From here it may be posted, so a reload tries it again as itself.
        drafts.holdFirst(message);

        // Not held yet: a send now would be refused. The membership signal says when it is,
        // unless it came while Rock answered; the waits try anyway, since a signal can be lost.
        if (answer.isPending && !hasArrived) {
            void waitForConversation(message);
            return false;
        }

        // Held, so it opens first and the row shows sending in it. An open refused all the same
        // means the platform does not hold it for this person yet, so it is waited for like one
        // Rock answered pending, rather than sent into a conversation that is not on screen.
        if (isOnScreen(message)) {
            const isShown = await showConversation(message);
            if (isStopped) {
                return false;
            }
            if (!isShown && isOnScreen(message)) {
                void waitForConversation(message);
                return false;
            }
        }

        return sendOnce(message);
    }

    /**
     * Reads the found conversation's last few messages for its lookup, which only lands while
     * that lookup is still the newest. A read that fails shows none; the conversation is still
     * found, and what is sent still goes there.
     */
    async function readRecent(generation: number, channelId: string): Promise<void> {
        if (!dependencies.recentMessages) {
            return;
        }

        let messages: TimelineMessage[] | null;
        try {
            messages = await dependencies.recentMessages(channelId);
        }
        catch {
            messages = null;
        }
        if (!isStopped && generation === lookupGeneration) {
            state.recent = messages?.map(message => mask(message)) ?? null;
        }
    }

    /** The people chosen have a conversation, which what is written goes to. */
    function showFound(generation: number, channelId: string): void {
        placeKept(peoplePlace(state.chosen), channelId);
        state.lookup = { status: "found", channelId, isSlow: false };
        void readRecent(generation, channelId);
    }

    /** Ends a lookup's wait, so no looking state comes for it. */
    function cancelSlow(): void {
        if (slowTimer !== null) {
            clearTimeout(slowTimer);
            slowTimer = null;
        }
    }

    /**
     * Opens the conversation people already share. A failed message kept for them is a row there
     * with its Retry already; words in their box go in the conversation's. An open that did not
     * happen keeps everything for the next try.
     *
     * @returns True when the conversation opened.
     */
    async function openShared(people: PersonRow[], channelId: string): Promise<boolean> {
        placeKept(peoplePlace(people), channelId);
        const isOpened = await dependencies.openChannel(channelId);
        if (isStopped) {
            return false;
        }

        if (isOpened) {
            handOver(channelId, people);
        }
        return isOpened;
    }

    /**
     * Puts a draft for people with no conversation on screen, its box holding their words. Words
     * Rock refused are the draft's own message, so every failed message is tried before them.
     * Otherwise the newest failed message keeps its words in its own row and its original
     * key for retries, and older ones go first.
     */
    function openDraft(people: PersonRow[]): void {
        const key = peoplePlace(people);
        const failed = keptFor(key);
        kept.delete(key);

        const refusedText = refusedTo.has(key) ? drafts.of(key).text : "";
        const carried = refusedText.trim() === "" ? failed[failed.length - 1] : undefined;
        const queued = failed.filter(m => m !== carried);

        const body = carried?.body ?? refusedText;
        if (carried) {
            // A failed message draws its own words, so the box never offers them a second time.
            clearSent(key, carried.body);
            carried.people = people;
        }
        state.draft = { people, body, status: "draft", channelGuid: carried?.channelId ?? null, phase: null };
        if (carried) {
            carry(state.draft, carried);
        }
        if (queued.length > 0) {
            queuedOn.set(toRaw(state.draft), queued);
        }
    }

    /**
     * Looks up the conversation the people chosen now have, in place of any lookup still out.
     * The draft for the people before goes, its text carried in the box.
     */
    function lookUp(): void {
        const generation = ++lookupGeneration;
        cancelSlow();
        if (state.draft?.phase === "failed" && !state.boxText) {
            drafts.write(box.value, state.draft.body);
        }
        leaveDraft();
        state.refused = null;
        state.error = null;
        state.recent = null;

        // With everyone taken out the words wait where they were, for whoever is chosen next.
        const people = [...state.chosen];
        if (people.length > 0) {
            moveBox(people);
        }
        else {
            state.lookup = { status: "idle", channelId: null, isSlow: false };
            return;
        }

        state.lookup = { status: "waiting", channelId: null, isSlow: false };
        slowTimer = setTimeout(() => {
            slowTimer = null;
            if (!isStopped && generation === lookupGeneration) {
                state.lookup.isSlow = true;
            }
        }, lookupSlowAfter);

        void (async (): Promise<void> => {
            let result: Awaited<ReturnType<DirectMessageDependencies["findConversation"]>>;
            try {
                result = await dependencies.findConversation(people.map(p => p.person_alias_guid));
            }
            catch {
                result = { ok: false, error: { code: "rpc.transport", severity: "failed" } };
            }
            if (isStopped || generation !== lookupGeneration) {
                return;
            }

            cancelSlow();
            if (!result.ok) {
                state.lookup = { status: "failed", channelId: null, isSlow: false };
                state.error = result.error.text ?? failedWords("Couldn't look up the conversation.").alone;
                return;
            }

            // Asking Rock now would create a conversation nobody has written in, so people with
            // none get a draft and Rock is asked only once there is a message to send.
            if (result.channelId) {
                showFound(generation, result.channelId);
                return;
            }

            state.lookup = { status: "new", channelId: null, isSlow: false };
            openDraft(people);
        })();
    }

    /** Lets go of everything New message held but the words, which stay with their people, so the next begins afresh. */
    function reset(): void {
        lookupGeneration++;
        cancelSlow();
        leaveDraft();
        state.chosen = [];
        state.error = null;
        state.refused = null;
        state.lookup = { status: "idle", channelId: null, isSlow: false };
        state.recent = null;

        // A failed message's words, copied in the box to be carried to other people, are its own again.
        kept.get(box.value)?.forEach(message => clearSent(box.value, message.body));
        box.value = peoplePlace([]);
        drafts.write(box.value, "");
        boxHeld = { waiting: "", brought: "" };
    }

    return Object.assign(state, {
        retryLookup: lookUp,

        remask: (): void => {
            if (state.recent) {
                maskHeld(state.recent, mask);
            }
        },

        begin: (people: PersonRow[] = []): void => {
            reset();
            if (isStopped) {
                return;
            }

            isBegun = true;
            state.chosen = people.slice(0, dependencies.limits().dm_max_others);
            if (state.chosen.length > 0) {
                lookUp();
            }
        },

        discardFailed: (): void => {
            const draft = state.draft;
            const carried = draft ? carriedBy.get(toRaw(draft)) : undefined;
            if (!draft || draft.phase !== "failed") {
                return;
            }

            // The person chose to drop it: nothing keeps it for a later draft or tries it again.
            queuedOn.get(toRaw(draft))?.forEach(discard);
            if (carried) {
                discard(carried);
                carriedBy.delete(toRaw(draft));
                carried.draft = null;
            }
            queuedOn.delete(toRaw(draft));
            draft.body = "";
            draft.phase = null;
            draft.channelGuid = null;
            draft.status = "draft";
            state.error = null;
        },

        search: async (query: string): Promise<PersonRow[]> => {
            // A failed search is the list's to show, where the person is looking, beside its own
            // Try again, so its words only name what failed; the refused strip is for the conversation.
            const result = await dependencies.search(query);
            if (!result.ok) {
                // the failure goes as its cause, so the picker can tell one the connection state explains
                throw Object.assign(new Error(result.error.text ?? peopleSearchFailed.besideRetry), { cause: result.error });
            }

            return result.people;
        },

        choose: (person: PersonRow): boolean => {
            if (state.chosen.some(p => p.person_alias_guid === person.person_alias_guid)) {
                return true;
            }
            if (state.chosen.length >= dependencies.limits().dm_max_others) {
                return false;
            }

            state.chosen.push(person);
            if (isBegun) {
                lookUp();
            }
            return true;
        },

        unchoose: (personAliasGuid: string): void => {
            state.chosen = state.chosen.filter(p => p.person_alias_guid !== personAliasGuid);
            if (state.refused?.person.person_alias_guid === personAliasGuid) {
                state.refused = null;
            }
            if (isBegun) {
                lookUp();
            }
        },

        open: async (): Promise<void> => {
            const people = [...state.chosen];
            if (people.length === 0) {
                return;
            }

            state.error = null;
            const result = await dependencies.findConversation(people.map(p => p.person_alias_guid));
            if (!result.ok) {
                state.error = result.error.text ?? failedWords("Couldn't open the conversation.").alone;
                return;
            }

            state.chosen = [];
            leaveDraft();
            moveBox(people);

            // Kept messages for these people are taken either way, into their new draft or the
            // conversation they share now. One posted since it was kept needs nothing more.
            // Asking Rock now would create a conversation nobody has written in, so people with
            // none get a draft and Rock is asked only once there is a message to send.
            if (result.channelId) {
                await openShared(people, result.channelId);
                return;
            }

            openDraft(people);
        },

        sendFirst: async (body: string): Promise<boolean> => {
            const draft = state.draft;

            // People who already have a conversation send to it as an ordinary message, once it
            // is on screen; Rock is asked nothing.
            const found = state.lookup.status === "found" ? state.lookup.channelId : null;
            if (!draft && found && body.trim() !== "") {
                const localId = keyFor(box.value, body);
                if (!localId) {
                    state.error = noKeySentence;
                    return false;
                }
                if (isStopped) {
                    return false;
                }
                // Out of the box before the conversation opens, which takes along any words left in it.
                clearSent(box.value, body);
                try {
                    const opening = openShared([...state.chosen], found);
                    const sending = dependencies.send(found, body, { localId, isLast: true, opening });
                    drafts.flush();
                    return await sending;
                }
                catch {
                    if (!isStopped) {
                        dependencies.checkFailedSend?.(found, localId, body);
                    }
                    return false;
                }
            }

            // A draft already starting has its message; a second send would ask Rock twice.
            if (!draft || draft.status === "starting" || body.trim() === "") {
                return false;
            }

            draft.body = body;
            draft.status = "starting";
            state.error = null;
            state.refused = null;

            // Beside other words, a failed message with no conversation yet has nowhere else to be
            // tried from, so it goes before them as itself.
            const failed = carriedBy.get(toRaw(draft));
            if (failed?.phase === "failed" && !failed.channelId && body !== failed.body) {
                carriedBy.delete(toRaw(draft));
                failed.draft = null;
                queuedOn.set(toRaw(draft), [...queuedOn.get(toRaw(draft)) ?? [], failed]);
            }

            // Failed messages kept with this draft are older than its own, so they go first. Only
            // awaited when there are some, so an ordinary first message asks Rock at once.
            if (queuedOn.get(toRaw(draft))?.length && !await retryQueued(draft)) {
                return false;
            }

            // Retrying unchanged words keeps the original key so the message posts only once.
            const carried = carriedBy.get(toRaw(draft));
            const retry = carried?.phase === "failed" && body === carried.body ? carried : null;
            const localId = retry?.localId ?? keyFor(peoplePlace(draft.people), body);
            if (!localId) {
                draft.status = "draft";
                state.error = noKeySentence;
                return false;
            }

            // An older retry can outlast an edit, whose words are then the next message's.
            clearSent(peoplePlace(draft.people), body);
            if (retry) {
                drafts.holdFirst(retry);
                if (retry.channelId) {
                    return sendOnce(retry);
                }
                setPhase(retry, "asking");
                return start(draft, retry);
            }

            // Changed text is a new message to the conversation Rock already made. The failed one
            // is no longer this draft's, so nothing tries it again on its own: its failed row
            // waits in that conversation for the person's Retry or Discard.
            if (carried?.phase === "failed") {
                const changed: FirstMessage = { ...carried, phase: "trying", body, localId, tries: 0, draft: null, isShown: false };
                carried.draft = null;
                carry(draft, changed);
                drafts.holdFirst(changed);
                return sendOnce(changed);
            }

            const message: FirstMessage = {
                phase: "asking",
                people: draft.people,
                body,
                localId,
                channelId: null,
                tries: 0,
                draft: null,
                isShown: false
            };
            carry(draft, message);
            drafts.holdFirst(message);

            return start(draft, message);
        },

        edit: (body: string): void => {
            drafts.write(box.value, body);
        },

        handOver,

        conversationShown,

        membershipChanged: async (channelId?: string | null): Promise<void> => {
            const changed = channelId?.toLowerCase() ?? null;

            if (changed && startsInFlight.value > 0) {
                arrived.add(changed);
            }

            // A signal for another conversation says nothing about a waiting one.
            const ready = [...waiting].filter(m => !changed || changed === m.channelId);
            await Promise.all(ready.map(m => tryWaiting(m, true)));
        },

        close: (): void => {
            isBegun = false;
            reset();
        },

        reach: async (person: PersonRow): Promise<Reached> => {
            const people = [person.person_alias_guid];
            const found = await dependencies.findConversation(people);
            if (!found.ok) {
                return { ok: false, text: messageForError(found.error), error: found.error };
            }
            if (found.channelId) {
                return { ok: true, channelId: found.channelId.toLowerCase() };
            }

            let answer: DoorResult;
            try {
                answer = await dependencies.startConversation(people);
            }
            catch {
                answer = { code: "door.unreachable", channelGuid: null, isPending: false, message: null, personAliasGuid: null };
            }

            const channelId = answer.code === "ok" && answer.channelGuid ? answer.channelGuid.toLowerCase() : null;
            const notStarted = failedWords("Couldn't start the conversation.").alone;
            if (!channelId) {
                // A door that never answered may be the connection, and one that answered without its
                // result decided nothing; any other answer is Rock's refusal, in its own words.
                const code = answer.code && answer.code !== "ok" ? answer.code : "door.unavailable";
                const error: ChatError = { code, severity: isDoorUndecided(code) ? "failed" : "permission", text: answer.message };
                return { ok: false, text: answer.message ?? notStarted, error };
            }
            if (!answer.isPending) {
                return { ok: true, channelId };
            }

            // Rock made it and the platform has not taken it yet: a send now would be refused, so
            // it is looked for after each wait until the platform answers it as theirs.
            let lastLook: ChatError | null = null;
            for (let attempt = 0; attempt < reachLooks - 1 && !isStopped; attempt++) {
                const delay = dependencies.retryDelay?.() ?? defaultRetryDelay;
                await sleep(computeBackoff(attempt, delay.baseMs, delay.capMs, random));
                const held = await dependencies.findConversation(people);
                if (held.ok && held.channelId?.toLowerCase() === channelId) {
                    return { ok: true, channelId };
                }
                lastLook = held.ok ? null : held.error;
            }

            // The wait is the longest part of a start, so the connection may drop in it: a last
            // look that failed is the failure, which the connection state may explain; otherwise
            // the platform answered and did not hold the conversation, which is no connection's doing.
            return { ok: false, text: notStarted, error: lastLook ?? { code: "door.pending", severity: "failed" } };
        },

        stop: (): void => {
            isStopped = true;
            isBegun = false;
            lookupGeneration++;
            cancelSlow();
            waiting.clear();
        }
    });
}
