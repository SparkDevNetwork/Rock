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
// The words are the draft of the people chosen, in chat's one draft store, and stay there until
// they are sent, deleted or taken to other people. Sending adds only the attempt's key to them, so
// a refusal, a lost answer or a reload has nothing to put back: the words are still in the box, and
// unchanged they go again under the same key, which the platform posts once.
//
// Rock is asked once for each send; a conversation the platform does not hold yet is waited for, on
// the person's membership signal or after growing waits. The store is the truth between tabs, so it
// is read again before every post: words another tab sent or deleted meanwhile are left alone. New
// message draws the message as the row it will be in its conversation, whose first page is read
// before it is shown, so the row, the name and the faces stand in every frame. Once the conversation
// is on screen the message leaves the store and is an ordinary send there, with the same key. Until
// then nothing more can be sent to the same people. One that failed where another try can pass stays
// on its row with Try again and Delete, as any message does; one refused goes back to the box.
//
// New message begins afresh or with people chosen, and from then on every change to the people
// chosen looks up the conversation they already have. Only the newest lookup lands, however the
// answers arrive, and the view says it is looking only once one has taken a moment, so a quick
// answer never flashes it. People who have a conversation send to it, and its last few messages
// are read to show in place, so the person sees what they would be continuing; new people get a
// draft. A send to the conversation found names the people chosen, and the platform refuses it if
// somebody was added or left meanwhile: its words go back to their draft, and the person reads why.
import { reactive, ref, shallowReactive, toRaw } from "vue";
import { failedWords, isDoorUndecided, messageElsewhere, messageForError, peopleSearchFailed } from "../errors.partial";
import { computeBackoff } from "../platformCall.partial";
import { ChatError, ChatPerson, FailureWords, PendingMessage, PersonRow, SidebarRow, TimelineMessage } from "../types.partial";
import { createDrafts, Drafts, peoplePlace } from "./useDrafts.partial";
import { defaultRetryDelay } from "./useHistory.partial";
import { maskHeld, MessageMask } from "../heldMessage.partial";
import { MessageRevisions } from "../revisions.partial";
import { isFinalRefusal, newLocalId, noKeySentence, peopleChangedCode, PreparedSendResult, SendTry } from "./useSend.partial";
import { PlatformLimits } from "./useSession.partial";
import { joinNames } from "../stores/channelStore.partial";
import { termsNeededCode } from "./useTerms.partial";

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

/** Why a first message was not sent where the platform does not hold its conversation yet. */
const notReady = failedWords("The conversation isn't ready yet.");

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

    /** The first message, while it is on its way and after it could not be sent. */
    body: string;

    /** "starting" from a send until the message is posted or could not be; "failed" while one that can go again waits on the person. */
    status: "draft" | "starting" | "failed";

    /** The first message as the row its conversation will draw, on its way or not sent; null while there is none. */
    readonly message: PendingMessage | null;

    /** The conversation Rock answered, while the platform has not shown it to the person yet. */
    channelGuid: string | null;

    /** Where its first message is, for New message to draw on it: Rock asked, the conversation waited for, or a send on its way. */
    phase?: DraftPhase;

    /** The key the first message goes under, once it was sent. */
    localId?: string;

    /** When that send began, in milliseconds, so its row says Sending… after the same quiet second as any other. */
    startedAt?: number;

    /** Why it was not sent, where another try can pass. */
    failure?: FailureWords;
};

/** Where a first message on its way has got to. */
export type DraftPhase = "asking" | "waiting" | "trying" | null;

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
    /** Where the words for each set of people are kept, with the key they were sent under; for the page alone without it. */
    drafts?: Pick<Drafts, "of" | "refresh" | "write" | "flush" | "attempt" | "attempts" | "startAttempt" | "settle" | "move" | "isOwn" | "peopleWritten">;

    /** The platform's people search. */
    search: (query: string) => Promise<{ ok: true, people: PersonRow[] } | { ok: false, error: ChatError }>;

    /** The platform's lookup of the conversation these people already share, by alias guid. */
    findConversation: (personAliasGuids: string[]) => Promise<{ ok: true, channelId: string | null } | { ok: false, error: ChatError }>;

    /** Rock's door, which finds or creates the conversation. */
    startConversation: (personAliasGuids: string[]) => Promise<DoorResult>;

    /** The newest few messages of a conversation, oldest first, read through its history; none here reads nothing. */
    recentMessages?: (channelId: string) => Promise<TimelineMessage[]>;

    /**
     * Reads the first page of a conversation a first message is starting, before anything of it is
     * shown. False when the platform refused it or it could not load.
     */
    readConversation: (channelId: string) => Promise<boolean>;

    /**
     * Opens a channel, on screen before this returns. Resolves false when the platform refused it
     * or it could not load. A conversation a first message is starting names its people, as the
     * platform lists it only once that message is written.
     */
    openChannel: (channelId: string, startedWith?: PersonRow[]) => boolean | Promise<boolean>;

    /** The ordinary send, whose row takes the words before it first waits. Resolves true when the platform confirmed it. */
    send: (channelId: string, body: string, attempt: SendTry) => Promise<boolean>;

    /** Whether a row took a send; taken to be so without it. */
    hasQueued?: (localId: string) => boolean;

    /** Posts a message whose conversation is not on screen, for these people and nobody else, leaving no row when it fails. */
    post: (channelId: string, body: string, localId: string, people: PersonRow[]) => Promise<PreparedSendResult>;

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

    /** Puts words written beside a first message, or before their people had a conversation, in its box. */
    holdText?: (channelId: string, text: string) => void;

    /** What the reader may see of a message, applied to the found conversation's look as it is written. Required, so a holder wired without the people blocked does not compile. */
    mask: MessageMask;

    /** What became of each message, which the found conversation's look follows. */
    revisions: MessageRevisions;
};

/** The direct messages a shell holds. */
export type DirectMessages = {
    /** The people picked so far. */
    chosen: PersonRow[];

    /** First messages that Reload could interrupt, including after their draft closed. */
    readonly hasPending: boolean;

    /** The first messages that were not sent to people with no conversation, by where their words wait. Each stays until it goes or its words are deleted, in whichever tab. */
    readonly notSent: Array<{ place: string, people: PersonRow[] }>;

    /** The words in the box: the draft of the people chosen, or none while they are on their way. */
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

    /** The found conversation's look may be out of date, so it is read again; with rooms named, only if it is of one. */
    resync: (rooms?: ReadonlySet<string>) => void;

    /** A refusal Rock gave about one of the people chosen, for the strip that offers to take them out. */
    refused: { person: PersonRow, text: string } | null;

    /** A message whose conversation holds others than its people, its words back in their draft: New message begins on them where the person still is, else tellReturned. */
    returned: ReturnedMessage | null;

    /** Words a refused send had are back in its people's draft, for New message to show. */
    giveBack: (message: ReturnedMessage) => void;

    /** Says the returned message was not sent, to a person who has gone elsewhere. */
    tellReturned: () => void;

    /** Begins New message afresh, or with these people chosen, looking up what they already have. */
    begin: (people?: PersonRow[]) => void;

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

    /** Sends the first message not sent again, under the key it first had. False, sending nothing, where its people's words are no longer it. */
    retry: () => Promise<boolean>;

    /** Deletes the first message not sent, and none of the words written since. */
    discard: () => void;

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

    /**
     * Moves this page's own words to people, the ones chosen by default, into the box of the conversation
     * they have. Another tab's stay in the box they are written in, and words sent once without an answer
     * stay too, as only their key keeps them from posting twice.
     */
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

/** A message refused because its conversation's people changed: where it was sent, whom it was for, and why. */
export type ReturnedMessage = { channelId: string, people: PersonRow[], text: string };

/**
 * A person's direct message reached, or why it could not be: the words the person reads, and the
 * failure they tell, so one the whole chat's connection state explains is left to that state.
 */
export type Reached = { ok: true, channelId: string } | { ok: false, text: string, error: ChatError };

/** How many times a conversation Rock is still making is looked for before it is given up on. An estimate. */
export const reachLooks = 6;

/** A first message on its way, from the send that asks Rock until it is posted, is an ordinary send, or could not be sent. */
type FirstMessage = {
    /** Its people's draft, which holds its words until then. */
    place: string;

    people: PersonRow[];

    /** The text every try sends, fixed at the first: its key stands for this text alone. */
    body: string;

    /** The key its tries share, so it posts once. */
    localId: string;

    /** The conversation Rock answered, once it has. */
    channelId: string;

    /** Tries made while waiting for the platform. */
    tries: number;

    /** What draws it, on screen only while it is the shell's draft. */
    draft: DirectMessageDraft;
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

    /** The first message on its way to each set of people, by their place: one at a time, so neither can end the other. */
    const pending = shallowReactive(new Map<string, FirstMessage>());

    /** The people whose first message was not sent, by their place. The words and their key say whether it still waits. */
    const failed = shallowReactive(new Map<string, PersonRow[]>());

    /** The place the box types into: its people's, or with nobody chosen yet, nobody's. */
    const box = ref(peoplePlace([]));

    const state = reactive({
        get hasPending(): boolean {
            return pending.size > 0;
        },
        get notSent(): Array<{ place: string, people: PersonRow[] }> {
            return [...failed].filter(([place]) => {
                const { attempt, text } = drafts.of(place);
                return attempt?.to === place && text.trim() !== "";
            }).map(([place, people]) => ({ place, people }));
        },
        get boxText(): string {
            // words on their way, or waiting on the person as not sent, are on the message's row
            const { draft } = state;
            return pending.has(box.value) || draft?.message && peoplePlace(draft.people) === box.value ? "" : drafts.of(box.value).text;
        },
        chosen: [] as PersonRow[],
        draft: null as DirectMessageDraft | null,
        error: null as string | null,
        lookup: { status: "idle", channelId: null, isSlow: false } as DirectMessageLookup,
        recent: null as TimelineMessage[] | null,
        refused: null as { person: PersonRow, text: string } | null,
        returned: null as ReturnedMessage | null
    });

    const sleep = dependencies.sleep ?? ((ms: number): Promise<void> => new Promise(resolve => setTimeout(resolve, ms)));
    const random = dependencies.random ?? Math.random;
    const mask = dependencies.mask;

    /** Conversations the person was added to while Rock had not answered yet. */
    const arrived = new Set<string>();

    /** The people and conversations the platform said do not belong together, so it is asked once. */
    const mismatched = new Set<string>();

    let isStopped = false;

    // Only once New message has begun does a change to the people chosen look them up.
    let isBegun = false;

    // Each lookup and each close moves this on, so an older answer landing late is dropped.
    let lookupGeneration = 0;
    let slowTimer: ReturnType<typeof setTimeout> | null = null;

    // Sent by a page that never saw the answer.
    drafts.attempts().forEach(({ names, body, to, people }) => {
        if (people) {
            failed.set(to, people);
        }
        // words changed since are a draft she knows of
        if (drafts.of(to).text === body) {
            tell(names, { code: "door.first_message_failed", severity: "failed" }, "may not have sent. It's kept in New message to them.");
        }
    });

    function tell(names: string, error: Omit<ChatError, "text">, what: string): void {
        dependencies.report?.({ ...error, text: `Your message to ${names} ${what}` });
    }

    function namesOf(people: PersonRow[]): string {
        return people.map(person => person.nick_name).join(", ");
    }

    /** Takes the box to the people now chosen, and the words in it along. Words on their way are not in it, and stay with the people they go to. */
    function moveBox(people: PersonRow[]): void {
        const place = peoplePlace(people);
        if (place !== box.value && !pending.has(box.value)) {
            drafts.move(box.value, place);
        }
        box.value = place;
    }

    function handOver(channelId: string, people: ReadonlyArray<Pick<PersonRow, "person_alias_guid">> = state.chosen): void {
        const place = peoplePlace(people);
        if (people.length > 0 && drafts.isOwn(place) && !drafts.attempt(place)) {
            const { text } = drafts.of(place);
            dependencies.holdText?.(channelId, text);
            drafts.write(place, "");
            drafts.flush();
        }
    }

    async function conversationShown(channelId: string, shown: ReadonlyArray<Pick<PersonRow, "person_alias_guid">>, count: number): Promise<void> {
        const generation = lookupGeneration;
        await Promise.all(drafts.peopleWritten().map(async guids => {
            const people = guids.map(guid => ({ person_alias_guid: guid }));
            const place = peoplePlace(people);
            const pair = `${place}>${channelId}`;
            // The sidebar's list can only rule people out; most words are for somebody else, and ask nothing.
            if (mismatched.has(pair) || drafts.attempt(place) || shown.length === 0 || count > guids.length || !shown.every(person => guids.includes(person.person_alias_guid.toLowerCase()))) {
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
                handOver(channelId, people);
            }
        }));
    }

    /** Whether a first message's draft is the one on screen. */
    function isOnScreen(message: FirstMessage): boolean {
        return state.draft !== null && toRaw(state.draft) === toRaw(message.draft);
    }

    /** Whether its words still wait under its key: another tab may have sent or deleted them, or the person signed out. */
    function isWanted(message: FirstMessage): boolean {
        return drafts.attempt(message.place)?.key === message.localId;
    }

    /** A draft for people, whose first message, once sent, is a row like any other of its conversation. */
    function newDraft(people: PersonRow[]): DirectMessageDraft {
        const place = peoplePlace(people);
        return {
            people,
            body: drafts.of(place).text,
            status: "draft",
            channelGuid: null,
            phase: null,
            get message(): PendingMessage | null {
                const { status, localId, body, startedAt, channelGuid, failure } = this;
                if (!localId || status === "draft") {
                    return null;
                }
                // One not sent is the store's words for its people while they are still this message.
                // Sent or deleted in another tab, or somebody else signed in, there are none; and
                // words changed or added since are the person's newest, which the box shows whole.
                const { attempt, text } = drafts.of(place);
                if (status === "failed" && (attempt?.key !== localId || text !== body)) {
                    return null;
                }
                return {
                    localId, body, startedAt,
                    channelId: channelGuid ?? "",
                    status: status === "failed" ? "failed" : "sending",
                    errorCode: null,
                    isFirstMessage: true,
                    ...(status === "failed" ? { reason: failure } : {})
                };
            }
        };
    }

    /** Moves a first message to a phase, stamping when its send began. */
    function setPhase({ draft }: FirstMessage, phase: DraftPhase): void {
        if (!draft.phase) {
            draft.startedAt = Date.now();
        }
        draft.phase = phase;
    }

    /** A first message is no longer on its way. Where its words are is the store's to say. */
    function end({ place, draft }: FirstMessage): void {
        pending.delete(place);
        draft.status = "draft";
        draft.phase = null;
    }

    /** Ends one that is not to be sent any more, and says nothing: whoever sent or deleted it knows. */
    function drop(message: FirstMessage): false {
        end(message);
        message.draft.body = "";
        if (isOnScreen(message)) {
            lookUp();
        }
        return false;
    }

    /** Says one could not be sent to a person who has left it. Its words are in its people's box. */
    function tellLeft({ people }: FirstMessage, severity: ChatError["severity"], code: string, reason: string): void {
        tell(namesOf(people), { code, severity }, `could not be sent. ${reason}`);
    }

    /** Ends one refused, whose words are in the box again, saying why there or in the toast. */
    function refuse(message: FirstMessage, error: Omit<ChatError, "text">, reason: string, leftReason = reason): false {
        end(message);
        failed.set(message.place, message.people);
        if (isOnScreen(message)) {
            state.error = reason;
        }
        else {
            tellLeft(message, error.severity, error.code, leftReason);
        }
        return false;
    }

    /** Ends one that could not be sent though another try can pass: its row says so and why, as any message's does, or the box does where newer words stand in it. */
    function fail(message: FirstMessage, failure: FailureWords): false {
        end(message);
        failed.set(message.place, message.people);
        if (isOnScreen(message)) {
            Object.assign(message.draft, { status: "failed", failure });
            if (!message.draft.message) {
                // after what a message given back meanwhile already says there
                state.error = [state.error, failure.alone].filter(Boolean).join(" ");
            }
        }
        else {
            tellLeft(message, "failed", "door.first_message_failed", `${failure.besideRetry} Your text is kept for your next message to them.`);
        }
        return false;
    }

    /**
     * Sends words to a conversation as an ordinary message. Its row is up, and saved with the
     * conversation, before this takes the words out of their people's draft, all in one step; a
     * reload that still finds both keeps the row. It names the people it was written to, since
     * somebody may have been added to their conversation meanwhile. One found is still opening.
     */
    async function sendInRoom(place: string, localId: string, people: PersonRow[], channelId: string, body: string, opening?: Promise<boolean>): Promise<boolean> {
        const sending = dependencies.send(channelId, body, { localId, isLast: true, people, opening });
        if (dependencies.hasQueued?.(localId) ?? true) {
            drafts.settle(place, localId);
        }
        else if (drafts.attempt(place)) {
            failed.set(place, people);
            tell(namesOf(people), { code: "door.first_message_failed", severity: "failed" }, "could not be sent. It's kept in New message to them.");
        }
        try {
            return await sending;
        }
        catch {
            return false;
        }
    }

    /**
     * Opens a first message's conversation in place of its draft and sends it there. The page is
     * read first and the row goes up in the step that shows the room, so no frame is without the words.
     * The conversation is there whatever became of the message in another tab, so the room opens all the same.
     *
     * @returns Whether it was sent, or null when the conversation would not open or the person has left.
     */
    async function sendOnScreen(message: FirstMessage): Promise<boolean | null> {
        const isRead = await dependencies.readConversation(message.channelId);
        if (isStopped || !isRead || !isOnScreen(message)) {
            return null;
        }

        const { place, localId, people, channelId, body } = message;
        const isToSend = isWanted(message);
        void dependencies.openChannel(channelId, people);
        const sending = isToSend ? sendInRoom(place, localId, people, channelId, body) : false;
        end(message);
        if (isOnScreen(message)) {
            state.draft = null;
        }
        handOver(channelId, people);
        return sending;
    }

    /** Posts a first message whose conversation is not on screen. */
    async function postBehind(message: FirstMessage, isLast: boolean): Promise<boolean> {
        const { place, localId, people, channelId, body } = message;
        setPhase(message, "trying");
        const result = await dependencies.post(channelId, body, localId, people)
            .catch((error: unknown): PreparedSendResult => {
                console.error("Chat error sending a direct message", error);
                return { ok: false, error: { code: "rpc.transport", severity: "failed" } };
            });
        if (result.ok) {
            drafts.settle(place, localId);
        }
        if (isStopped) {
            return result.ok;
        }

        if (result.ok) {
            // its row stands until the room that holds it is there to show
            if (isOnScreen(message)) {
                await dependencies.readConversation(channelId);
            }
            end(message);
            if (isOnScreen(message) && !isStopped) {
                const isOpened = await dependencies.openChannel(channelId, people);
                if (isOpened) {
                    handOver(channelId, people);
                }
                // It would not open, but it is there: what the person writes next is sent to it.
                if (!isStopped && isOnScreen(message)) {
                    state.draft = null;
                    if (!isOpened && state.chosen.length > 0) {
                        showFound(++lookupGeneration, channelId);
                    }
                }
            }
            return true;
        }

        if (!isWanted(message)) {
            return drop(message);
        }
        if (result.error.code === peopleChangedCode) {
            end(message);
            giveBack({ channelId, people, text: messageForError(result.error) });
            return false;
        }
        // Another try on its own would pass as they agree, unasked for.
        if (isFinalRefusal(result.error, true) || result.error.code === termsNeededCode) {
            return refuse(message, { code: "door.first_message_failed", severity: "failed" }, messageForError(result.error), messageElsewhere(result.error));
        }
        if (isLast) {
            return fail(message, notReady);
        }
        setPhase(message, "waiting");
        return false;
    }

    /**
     * Tries a waiting first message once, unless a try is already on its way or it has ended. One
     * the membership signal says the platform holds opens first, so its row shows sending there.
     */
    async function tryWaiting(message: FirstMessage, isHeld: boolean): Promise<void> {
        if (message.draft.phase !== "waiting" || isStopped) {
            return;
        }

        // Marked before any await, so a signal and a wait ending together send it once.
        setPhase(message, "trying");
        message.tries++;
        if (isHeld && isOnScreen(message) && (await sendOnScreen(message) !== null || isStopped)) {
            return;
        }
        if (!isWanted(message)) {
            drop(message);
            return;
        }
        await postBehind(message, message.tries >= maxRetriedSends);
    }

    /**
     * Waits for the platform to take a first message's conversation: a try after each of a run of
     * growing waits until it ends. A membership signal tries it sooner, and the wait ending then
     * finds it ended or on its way.
     */
    async function waitForConversation(message: FirstMessage): Promise<void> {
        setPhase(message, "waiting");
        for (let attempt = 0; pending.get(message.place) === message && !isStopped; attempt++) {
            const delay = dependencies.retryDelay?.() ?? defaultRetryDelay;
            await sleep(computeBackoff(attempt, delay.baseMs, delay.capMs, random));
            await tryWaiting(message, false);
        }
    }

    /** Asks Rock for people's conversation. Rock that could not be reached made nothing, so it ends like a refusal. */
    async function askRock(people: string[]): Promise<DoorResult & { channelId: string | null }> {
        const answer = await dependencies.startConversation(people)
            .catch((): DoorResult => ({ code: "door.unreachable", channelGuid: null, isPending: false, message: null, personAliasGuid: null }));
        return { ...answer, channelId: answer.code === "ok" && answer.channelGuid ? answer.channelGuid.toLowerCase() : null };
    }

    /** Asks Rock for a first message's conversation and takes it from there by the answer. */
    async function start(message: FirstMessage): Promise<boolean> {
        const { people, draft } = message;
        const answer = await askRock(people.map(person => person.person_alias_guid));
        const { channelId } = answer;
        const hasArrived = channelId !== null && arrived.has(channelId);
        if (![...pending.values()].some(other => other !== message && other.draft.phase === "asking")) {
            arrived.clear();
        }
        if (isStopped) {
            return false;
        }
        if (!channelId) {
            if (!isWanted(message)) {
                return drop(message);
            }

            // A door that never answered, or answered without its result, decided nothing, and asking
            // again gives the same conversation. Any other answer is Rock's refusal, which no wait changes.
            const notStarted = failedWords("Couldn't start the conversation.");
            const reason = answer.message ?? notStarted.alone;
            if (answer.code === "ok" || isDoorUndecided(answer.code)) {
                return fail(message, answer.message ? { alone: reason, besideRetry: reason, canRetry: true } : notStarted);
            }

            if (isOnScreen(message)) {
                // One about one of the people names them, for the strip that offers to take them out.
                const person = people.find(one => one.person_alias_guid.toLowerCase() === answer.personAliasGuid?.toLowerCase());
                state.refused = person ? { person, text: reason } : null;
            }
            return refuse(message, { code: "door.first_message_refused", severity: "permission" }, reason);
        }

        message.channelId = channelId;
        draft.channelGuid = channelId;

        // Not held yet: a send now would be refused. The membership signal says when it is,
        // unless it came while Rock answered; the waits try anyway, since a signal can be lost.
        if (answer.isPending && !hasArrived) {
            void waitForConversation(message);
            return false;
        }

        // An open refused all the same means the platform does not hold it for this person yet,
        // so it is waited for like one Rock answered pending.
        if (isOnScreen(message)) {
            const isSent = await sendOnScreen(message);
            if (isSent !== null || isStopped) {
                return isSent === true;
            }
            if (isOnScreen(message)) {
                void waitForConversation(message);
                return false;
            }
        }
        return isWanted(message) ? postBehind(message, true) : drop(message);
    }

    dependencies.revisions.register(mask, (channelId, id, update) => {
        if (state.lookup.channelId === channelId) {
            update(state.recent?.find(message => message.id === id));
        }
    },
    (channelId, isRefused) => {
        if (isRefused && state.lookup.channelId === channelId) {
            lookupGeneration++;
            state.recent = null;
        }
    },
    () => maskHeld(state.recent ?? [], mask));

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

    /** Opens the conversation people already share, taking along the words in their box. An open that did not happen keeps them for the next try. */
    async function openShared(people: PersonRow[], channelId: string): Promise<boolean> {
        const isOpened = await dependencies.openChannel(channelId);
        if (isOpened && !isStopped) {
            handOver(channelId, people);
        }
        return isOpened && !isStopped;
    }

    /** Puts a draft for people with no conversation on screen, or the one whose first message is still on its way to them. */
    function openDraft(people: PersonRow[]): void {
        const place = peoplePlace(people);
        state.draft = pending.get(place)?.draft ?? newDraft(people);
    }

    /**
     * Looks up the conversation the people chosen now have, in place of any lookup still out.
     * The draft for the people before goes, the words in the box carried along.
     */
    function lookUp(): void {
        const generation = ++lookupGeneration;
        cancelSlow();
        state.draft = null;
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
            if (result.channelId && !pending.has(peoplePlace(people))) {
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
        state.draft = null;
        state.chosen = [];
        state.error = null;
        state.refused = null;
        state.lookup = { status: "idle", channelId: null, isSlow: false };
        state.recent = null;
        box.value = peoplePlace([]);
        drafts.write(box.value, "");
    }

    /** Says why over the box a message came back to. False where New message is not open on its people. */
    function sayReturned({ people, text }: ReturnedMessage): boolean {
        if (peoplePlace(people) !== box.value) {
            return false;
        }
        state.error = `${text} What you send now goes only to ${joinNames(people.map(person => person.nick_name || person.last_name), 0)}.`;
        return true;
    }

    function giveBack(message: ReturnedMessage): void {
        if (!sayReturned(message)) {
            state.returned = message;
        }
    }

    async function sendFirst(body: string): Promise<boolean> {
        // People who already have a conversation send to it as an ordinary message, once it is
        // on screen; Rock is asked nothing.
        const { draft } = state;
        const found = !draft && state.lookup.status === "found" ? state.lookup.channelId : null;
        const people = draft?.people ?? [...state.chosen];
        const place = peoplePlace(people);
        if (isStopped || body.trim() === "" || (!draft && !found) || pending.has(place)) {
            return false;
        }

        if (draft) {
            draft.body = body;
        }

        // The same words again are the same message; its first try may have been posted with its answer lost.
        const earlier = drafts.attempt(place);
        const localId = earlier?.body === body ? earlier.key : newLocalId();
        if (!localId) {
            state.error = noKeySentence;
            return false;
        }
        if (!earlier) {
            failed.delete(place);
        }
        drafts.startAttempt(place, { key: localId, body, names: namesOf(people), people });
        if (!draft) {
            const opening = openShared(people, found as string);
            return sendInRoom(place, localId, people, found as string, body, opening);
        }

        Object.assign(draft, { localId, status: "starting" });
        state.error = null;
        state.refused = null;
        const message: FirstMessage = { place, people, body, localId, channelId: "", tries: 0, draft };
        pending.set(place, message);
        setPhase(message, "asking");
        return start(message);
    }

    return Object.assign(state, {
        retryLookup: lookUp,

        resync: (rooms?: ReadonlySet<string>): void => {
            const { channelId } = state.lookup;
            if (state.recent && channelId && (!rooms || rooms.has(channelId))) {
                void readRecent(lookupGeneration, channelId);
            }
        },

        giveBack,

        tellReturned: (): void => {
            if (state.returned) {
                tell(namesOf(state.returned.people), { code: "door.first_message_failed", severity: "failed" }, "was not sent, as the people in that conversation have changed. It's kept in New message to them.");
                state.returned = null;
            }
        },

        begin: (people: PersonRow[] = []): void => {
            const { returned } = state;
            state.returned = null;
            reset();
            if (isStopped) {
                return;
            }

            isBegun = true;
            state.chosen = people.slice(0, dependencies.limits().dm_max_others);
            if (state.chosen.length > 0) {
                lookUp();
            }
            if (returned) {
                sayReturned(returned);
            }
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
            state.draft = null;
            moveBox(people);

            if (result.channelId) {
                await openShared(people, result.channelId);
                return;
            }

            openDraft(people);
        },

        sendFirst,

        retry: async (): Promise<boolean> => {
            const { draft } = state;
            if (draft?.status !== "failed") {
                return false;
            }
            // Another tab's newer words may not have been heard of here yet.
            drafts.refresh(peoplePlace(draft.people));
            return drafts.attempt(peoplePlace(draft.people)) && draft.message ? sendFirst(draft.body) : false;
        },

        discard: (): void => {
            const { draft } = state;
            if (draft?.status === "failed" && draft.localId) {
                drafts.settle(peoplePlace(draft.people), draft.localId);
            }
        },

        edit: (body: string): void => {
            if (!pending.has(box.value)) {
                if (state.draft?.status === "failed") {
                    state.draft.status = "draft";
                }
                drafts.write(box.value, body);
            }
        },

        handOver,

        conversationShown,

        membershipChanged: async (channelId?: string | null): Promise<void> => {
            const changed = channelId?.toLowerCase() ?? null;

            if (changed && [...pending.values()].some(message => message.draft.phase === "asking")) {
                arrived.add(changed);
            }

            // A signal for another conversation says nothing about a waiting one.
            const ready = [...pending.values()].filter(message => !changed || changed === message.channelId);
            await Promise.all(ready.map(message => tryWaiting(message, true)));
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

            const answer = await askRock(people);
            const { channelId } = answer;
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
            pending.clear();
        }
    });
}
