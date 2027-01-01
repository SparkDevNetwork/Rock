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
// Keeping what the client holds current: the live connection's routes, which apply each change as
// it arrives, and the sidebar read, which restates the whole list. The two share one piece of
// state: a change that arrives while a read is out is applied at once and journaled, then replayed
// over the read's answer, which may predate it. When neither is enough, resync reads everything on
// screen again.

import { classifyPlatformError, endLostReads, inRoomKind, isConnectionCause } from "./errors.partial";
import type { Connection } from "./connection.partial";
import type { CallResult } from "./platformCall.partial";
import { isTimelineMessage } from "./heldMessage.partial";
import { revOf } from "./revisions.partial";
import { isOwnMessage } from "./feedLayout.partial";
import type { ChannelLast } from "./stores/channelStore.partial";
import type { RealtimeHubDependencies } from "./composables/useRealtimeHub.partial";
import type { BlocksChange } from "./composables/useBlocks.partial";
import type { MeSettings } from "./composables/usePrefs.partial";
import type { ChatShell, ShellState } from "./shell.partial";
import type { UnreadMarks } from "./composables/useMarkRead.partial";
import { ChannelReadEvent, ChannelUnreadEvent, ChatBadge, ChatError, HistoryPage, MarkReadResult, MessageCreatedEvent, ReactionFavorite, RoomRangEvent, SidebarRow, TimelineMessage, UnreadMention } from "./types.partial";

/**
 * The longest a viewer waits before fetching a new token when the channel on screen changed, or
 * before reading the sidebar after a rejoin, a connection back or a channel changed, an estimate, and the first wait after words from
 * Realtime this client does not know. Everyone watching is told at once, and the wait spreads
 * their requests at Rock and Realtime.
 */
const channelChangedWaitMs = 5_000;

/**
 * The longest a page waits before reading everything again when told to, an estimate from the hosted
 * measurements: twenty pages reading in the same moment held every send up for seconds, and over
 * this wait they make about three reads a second. It ends before a room is told again, at most once
 * in 30 seconds.
 */
export const resyncWaitMs = 20_000;

/**
 * The least wait after a read of rereadHeld failed before the list brings another, an estimate. A
 * failed call has the connection's owner read the list at once, and in a busy room that list would
 * ask for the failed read again at once too, on a platform that is already failing.
 */
const heldRetryMs = 60_000;

/**
 * The longest wait after words from Realtime this client does not know, an estimate. Each new
 * token answered with them again doubles the wait up to this, since a second recheck that gets the
 * same words learns nothing; a quiet twice this long starts the waits over.
 */
const unknownErrorWaitMaxMs = 300_000;

/**
 * The shortest wait of the list's mend clock, as a share of its bound. A wait drawn between this
 * and the whole bound keeps a fleet's reads spread after a mass rejoin, and the mean wait long.
 */
const mendWaitFloor = 0.8;

/** The longest wait a browser's timer holds, a signed 32-bit count of milliseconds. */
const maxTimerWaitMs = 2_147_483_647;

/** The live signals that state a row's value, and so can be replayed over a sidebar's answer; a big room's ring among them. */
const replayedEvents = new Set(["channel.unread", "channel.mention", "dm.preview", "channel.read", "room.rang"]);

/** A change to replay over a sidebar read. Keep the first receipt time, never the replay time. */
type JournaledChange = { event: string, payload: unknown, receivedAt?: string }
    | { channelId: string, last: ChannelLast | null, withdrawnId?: number }
    | { channelId: string, result: MarkReadResult, sentAt: number | undefined };

/**
 * How often the first list is asked again for a person the platform does not hold yet, an estimate:
 * the waits grow as any retry's do, to about half a minute in all, past which Rock is not about to
 * send them and the list says it did not load, with Try again.
 */
export const arrivalTries = 5;

/** What keeping the client current reads from the shell. */
export type ShellLiveDependencies = {
    state: ShellState;

    onScheduledArrival?: (channel: string) => void;

    /** The shell's modules, each made before this. */
    modules: Pick<ChatShell, "reveal" | "channels" | "timelines" | "threads" | "messageActions" | "pins" | "reactions" | "mentions" | "search" | "rooms" | "roomKindOf" | "members" | "prefs" | "blocks" | "sender" | "directMessages" | "problems" | "presence" | "profile" | "nameBadges" | "terms">;

    /** The shell's one call path. */
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** Tells the person about a failure. */
    report: (error: ChatError) => void;

    /** A refusal in the shape the classifier reads. */
    thrown: (result: Extract<CallResult, { ok: false }>) => unknown;

    /** A save of the read position, applied to the row and the unread mentions. */
    applySave: (channelId: string, result: MarkReadResult, sentAt: number | undefined) => void;

    /** The person's favorite reactions, filled in place from each sidebar answer. */
    favorites: ReactionFavorite[];

    /** The connection owner's side of the live connection: it went down, and it joined again. */
    connection: Pick<Connection, "liveDown" | "liveUp">;

    /** Asks again, with a new token, whether the person may still read what they have open. Answers whether the token came. */
    recheck: () => Promise<boolean>;

    /** Asks Rock to put the person in chat, where the platform does not hold them yet; without it the list only waits for them. */
    ensurePerson?: () => Promise<boolean>;

    /** The longest the list goes unread, the platform's limit, read each time the mend clock is set. */
    mendMs: () => number;

    /** The wait before asking again what failed this many times in a row. */
    backoff: (attempt: number) => number;

    /** The person's alias, which tells their own messages from the rest. */
    personAliasGuid: string;

    /** The sidebar's rows are in, for whoever opens rooms. */
    listed: () => void;

    /** Takes the open channel off the screen. */
    closeActive: () => void;

    /** Opens a channel on screen whose first page never landed, as choosing it does. */
    reopen: (channelId: string) => void;

    /** Whether the sidebar is narrowed to the person's campus, as the block setting says. */
    isCampusLimited: boolean;

    /** Marks a step on the page's performance timeline. */
    mark: (name: string) => void;

    /** The rooms whose bells the live connection holds, the newest messages first; each sidebar answer restates them. */
    reconcileRoom?: (memberRoom: string | null) => void;
    followBells?: (channelIds: string[]) => void;

    /** Whether the shell has stopped or its session ended, read at each resumed step. */
    isStopped: () => boolean;

    /**
     * How far the person read the conversation open here, by what was on their screen, or null.
     * Its save goes only as they leave, so the platform's sidebar may not hold it yet.
     */
    readHere: () => { channelId: string, readCursor: number } | null;

    /** The rooms the person marked unread, which every signal and sidebar row is taken by. */
    marks: Pick<UnreadMarks, "take" | "begin" | "numberOf">;
};

/** Keeping the client current, as the shell joins it to the rest. */
export type ShellLive = {
    /** Fetches the sidebar, or while a read is out, has one more read follow it. */
    loadSidebar: () => Promise<SidebarRow[]>;

    readLost: (channelId: string) => void;

    /** Whether the room was closed because nobody could say it is still readable, and is being asked again. */
    isReadInDoubt: (channelId: string) => boolean;

    /** Reads the sidebar again, at once. */
    reloadSidebar: () => void;

    /**
     * The page shown again, restored or back online: reads the list if the mend clock is overdue,
     * since a hidden page's timers are throttled and a frozen or sleeping page's do not run.
     */
    mendIfDue: () => void;

    /** The newest end of a loaded timeline can correct an estimate or reveal a missed post. */
    noteTimeline: (channelId: string) => void;

    /** The server confirmed a post, possibly before the room's own copy arrived. */
    notePost: (channelId: string, last: ChannelLast) => void;

    /** Keeps a save that landed while a sidebar read is out, to replay over its answer, and tells the room on screen the newest message the save names. */
    noteSave: (channelId: string, result: MarkReadResult, sentAt: number | undefined) => void;

    /** The people blocked changed: what was released is let go and what is on screen read again. */
    onBlocksChanged: (isInSidebarAnswer: boolean, removed: readonly string[], change: BlocksChange) => void;

    /** The people blocked gained these aliases, read at a decision time or none: every holder masks again what it holds. */
    remask: (added: readonly string[], asOf: number | null) => void;

    /** What the live connection's hub calls as each word arrives. */
    handlers: Pick<RealtimeHubDependencies, "onChannelEvent" | "onPersonalEvent" | "onPersonalRejoined" | "onJoined" | "onUnknownError" | "onStatus" | "onBellLost">;

    /**
     * Chat is reached again after an outage: everything on screen is read again, taking the sidebar
     * read that ended it, or one still out, as the sidebar step.
     */
    recovered: () => void;

    /** The poll's read of the open room's newer messages, while the live connection is down. */
    pollRoom: () => void;

    /** Cancels the recheck's and the list's waits and the mend clock. */
    stop: () => void;
};

/** A wait before a read every page would otherwise make in the same second. */
type SpreadWait = {
    /** Whether the read is still to come. */
    readonly isPending: boolean;

    /**
     * Waits a random time, then reads. An ask while a wait is pending joins it, so a stream of asks
     * still makes one read per wait rather than none or one each. A wait that ends later than this
     * ask may wait is replaced, so an ask never waits longer than its own longest.
     */
    begin: (longestMs: number, shortestMs?: number) => void;

    cancel: () => void;
};

/**
 * Creates a wait that spreads one kind of read over the pages told at once. Nothing the person does
 * goes through one.
 *
 * @param read The read it ends in.
 * @param isStopped Whether the shell has stopped or its session ended, which has nobody to read for.
 *
 * @returns The wait.
 */
export function createSpreadWait(read: () => void, isStopped: () => boolean): SpreadWait {
    let timer: ReturnType<typeof setTimeout> | null = null;
    let dueAt = 0;
    const cancel = (): void => {
        if (timer !== null) {
            clearTimeout(timer);
            timer = null;
        }
    };
    return {
        get isPending(): boolean {
            return timer !== null;
        },
        begin: (longestMs, shortestMs = 0): void => {
            if (isStopped() || (timer !== null && dueAt - Date.now() <= longestMs)) {
                return;
            }
            cancel();
            const waitMs = shortestMs + Math.random() * (longestMs - shortestMs);
            dueAt = Date.now() + waitMs;
            timer = setTimeout(() => {
                timer = null;
                if (!isStopped()) {
                    read();
                }
            }, waitMs);
        },
        cancel
    };
}

/** How recently a sidebar read must have landed for recovery to take it as its sidebar step. An estimate. */
const recentSidebarMs = 5_000;

/**
 * Creates what keeps the client's rooms, sidebar and settings current.
 *
 * @param dependencies What it reads from the shell.
 *
 * @returns The sidebar read, the live routes and the resync.
 */
export function createShellLive(dependencies: ShellLiveDependencies): ShellLive {
    const { state, modules, call, report, thrown, applySave, favorites, connection, recheck, mendMs, personAliasGuid, closeActive, mark, marks, isStopped } = dependencies;
    const { reveal, channels, timelines, threads, messageActions, pins, reactions, mentions, search, rooms, roomKindOf, members, prefs, blocks, sender, directMessages, problems, presence, profile, nameBadges, terms } = modules;

    /**
     * The wait before a new token, so a signal every client hears at once does not bring them all to
     * the token exchange in the same second, and one that repeats cannot loop a client at the
     * exchange at round-trip speed.
     */
    const recheckWait = createSpreadWait(() => {
        const isListRead = isWaitListAsked;
        isWaitListAsked = false;
        recheckThen(isListRead);
    }, isStopped);

    /** Whether the recheck waiting reads the list with its good token, as words this client does not know ask. */
    let isWaitListAsked = false;

    /** The new token a list read waits on, while one does. */
    let listReadToken: Promise<boolean> | null = null;

    // The list's mend clock: when it is due and its one timer. A ring lost, a bell refused or past
    // the cap, a room grown past 100: only the list carries these, so it is never left unread longer
    // than its bound. Every list read asked, whatever its cause, sets it again, so a read for any
    // other reason replaces a clock read rather than adding one; token renewals read nothing.
    let mendAt = Number.POSITIVE_INFINITY;
    let mendTimer: ReturnType<typeof setTimeout> | null = null;

    /** The waits begun in a row by words this client does not know, and when the last words came. */
    let unknownErrorWaits = 0;
    let unknownErrorAt = Number.NEGATIVE_INFINITY;

    // A sidebar read is a snapshot taken some time after it is asked for, so only the newest asked
    // for may land. One read is out at a time: an ask while one is out overtakes it, its answer is
    // dropped, and one more read follows however many ask meanwhile. Each overtaking ask moves the
    // generation on.
    let sidebarGeneration = 0;

    /** The sidebar read out, which settles with its rows, or null once a later ask overtook it. */
    let sidebarRead: Promise<SidebarRow[] | null> | null = null;

    // What the newest ask answers with: the read out, or the one queued behind it, so a caller
    // waiting on the sidebar, the page load above all, always gets the sidebar that landed.
    let sidebarAnswer: Promise<SidebarRow[]> = Promise.resolve([]);
    let isSidebarQueued = false;

    /** When a sidebar read last landed, for recovery to take it rather than read again. */
    let sidebarLandedAt = Number.NEGATIVE_INFINITY;

    /** Whether the next sidebar read to be answered is the one the page asked for as it loaded. */
    let isPageLoadRead = true;

    /** The changes that arrived while a read is out, replayed over its answer; null while none is out. */
    let sidebarJournal: JournaledChange[] | null = null;

    function isChannelPost(message: Partial<TimelineMessage>): boolean {
        return isTimelineMessage(message) && message.message_type !== "system" && !message.deleted_at
            && !message.blocked && (!message.visibility || message.visibility === "visible");
    }

    function notePost(channelId: string, last: ChannelLast | null, withdrawnId?: number): void {
        channels.applyChannelLast(channelId, last, withdrawnId);
        sidebarJournal?.push({ channelId, last, withdrawnId });
    }

    // A page can reveal a post the room never signalled, and that the one its row stands on is gone,
    // which a channel's row is told by nothing else. Read the masked, merged timeline once, after the
    // entire page or catch-up, and journal only its newest visible post. The row walks back only
    // through a run that holds the withdrawn post. What it walks back to may be one Rock posted in
    // the reader's name, which is news to them and which no page tells from one they typed, so only
    // one sent from here passes for typed; any other stays unread until the position passes it.
    function noteTimeline(channelId: string): void {
        const timeline = timelines.state(channelId);
        if (!timeline.isLoaded || timeline.isBehind) {
            return;
        }
        const messages = timeline.messages;
        const stoodOn = channels.rowOf(channelId)?.last_message_id ?? null;
        const withdrawnId = stoodOn !== null && timelines.revisions.withdrawnSince(stoodOn, 0) && messages.some(message => message.id === stoodOn)
            ? stoodOn
            : undefined;
        for (let i = messages.length - 1; i >= 0; i--) {
            const message = messages[i];
            if (isChannelPost(message)) {
                const isOwn = isOwnMessage(message, personAliasGuid);
                const byRock = withdrawnId !== undefined && isOwn && !(message.client_key && sender.hasQueued(message.client_key));
                notePost(channelId, { id: message.id, at: message.created_at, isOwn, byRock }, withdrawnId);
                return;
            }
        }
        if (withdrawnId !== undefined && !timeline.hasMore) {
            notePost(channelId, null, withdrawnId);
        }
    }

    // A local delete answer and a broadcast both reach the holders after the timeline
    // has applied the change.
    timelines.revisions.register(message => blocks.mask(message), (channelId, id, _update, withdrawn) => {
        if (withdrawn && channels.rowOf(channelId)?.last_message_id === id) {
            noteTimeline(channelId);
        }
    },
    // the sidebar holds no words, and its own read is what tells it a room went
    () => { },
    () => { });

    /** The rooms closed until it is known whether the person may still read them. */
    const inDoubt = new Set<string>();

    /** The wait before the list is read. While it is pending the list is owed a read, which it makes, or any read asked sooner. */
    const sidebarWait = createSpreadWait(reloadSidebar, isStopped);

    /** Whether that read also owes what is on screen one, as a resync since the wait began has not made. */
    let isScreenOwed = false;

    /** The wait before everything is read again, as the platform tells every page open on a room at once. */
    const resyncWait = createSpreadWait(() => resync(), isStopped);

    /** The resyncs whose list is still on its way, each of which reads what the panels hold once it is in. */
    let resyncsOut = 0;

    /** The rooms rereadHeld owes a read of, those a read failed for among them; undefined for every room. */
    let heldOwed: ReadonlySet<string> | undefined = new Set();

    /** When a read of rereadHeld's last round failed for the connection. */
    let heldFailedAt = Number.NEGATIVE_INFINITY;

    // The room whose facts were asked for and never came, which the next sidebar read asks for again.
    let factsOwed: string | null = null;

    /** Tells the room on screen of its newest message as named outside its topic, so it can tell a lost copy. */
    function noteNamed(channelId: unknown, messageId: unknown): void {
        if (channelId === state.activeChannelId && typeof channelId === "string" && typeof messageId === "number") {
            timelines.noteNamed(channelId, messageId);
        }
    }

    /**
     * Whether a sidebar read that asked for the two-person rows' online status has been applied.
     * Until one has, every read asks; after it, the status changes reach the page live and by the
     * exchange, so a later read, as a rejoin's, asks for none.
     */
    let isStatusRead = false;

    /**
     * Fetches a new token, and when asked, reads the list once it is good, which shows what the
     * person may still see under it. One asked inside the wait after a failure is answered by the
     * wait's own try. A token that fails reads nothing: the mend clock still runs.
     */
    function recheckThen(isListRead: boolean): void {
        const token = recheck();
        // a recheck that joins a refresh already out shares its token, and so its one read
        if (!isListRead || token === listReadToken) {
            return;
        }
        listReadToken = token;
        void token.then(isOk => {
            if (listReadToken === token) {
                listReadToken = null;
            }
            if (isOk && !isStopped()) {
                void loadSidebar().catch(() => undefined);
            }
        });
    }

    /**
     * Sets the mend clock's timer to fire after a wait, replacing any. A timer counts whole
     * milliseconds and cuts a fraction off, so the wait is rounded up; one longer than a timer
     * holds, about 24.8 days, would fire at once.
     */
    function armMendTimer(waitMs: number): void {
        if (mendTimer !== null) {
            clearTimeout(mendTimer);
        }
        mendTimer = setTimeout(() => {
            mendTimer = null;
            mendIfDue();
        }, Math.min(maxTimerWaitMs, Math.max(0, Math.ceil(waitMs))));
    }

    /**
     * Reads the list if the mend clock is due, and otherwise waits out the rest: a timer may fire
     * before its time against a wall clock set back, and the clock only ever ends in a read or a
     * new wait. Offline too, or with only Realtime down: Rock and the platform may still answer, a
     * read that cannot reach them fails at once, and the rejoin's read on return sets the clock
     * again. Not while a read waits its turn, which sets the clock.
     */
    function mendIfDue(): void {
        if (isStopped() || sidebarWait.isPending || resyncWait.isPending) {
            return;
        }
        const waitMs = mendAt - Date.now();
        if (waitMs > 0) {
            armMendTimer(waitMs);
            return;
        }
        void loadSidebar().catch(() => undefined);
    }

    /**
     * Reads again what the person's own topic tells of beside the list, any word of which may have
     * been missed: the members panel, Activity's lists while shown, and the facts of the room on
     * screen, whose member count its header and details show. Any other room's are read as it opens.
     */
    function rereadMissed(): void {
        isScreenOwed = false;
        members.rejoined();
        void mentions.resync();
        void threads.rereadList();
        rereadFacts(state.activeChannelId);
    }

    /**
     * Reads a room's facts again. A refusal means the person may no longer read the room, and this
     * may be all that says so: the sidebar names no loss of a room it never held as theirs. Any
     * other failure goes as the sidebar's own does: one the connection may have caused is its
     * owner's to tell, and the next sidebar read asks again for the room still on screen.
     */
    function rereadFacts(channelId: string | null): void {
        if (factsOwed === channelId) {
            factsOwed = null;
        }
        void rooms.roomChanged(channelId).then(error => {
            if (!error || channelId === null || isStopped()) {
                return;
            }
            if (error.code === "authz.not_readable") {
                readLost(channelId);
            }
            else if (channelId === state.activeChannelId) {
                factsOwed = channelId;
                if (!isConnectionCause(error)) {
                    report(error);
                }
            }
        });
    }

    /**
     * Fetches the sidebar and replaces the rows with it, or, while a read is out, has one more read
     * follow it. A read a newer ask overtook answers with the newer one's sidebar. Either is asked
     * for from now on, so it settles a read that was waiting, whose reason lies before.
     */
    function loadSidebar(): Promise<SidebarRow[]> {
        sidebarWait.cancel();
        if (isScreenOwed) {
            rereadMissed();
        }
        if (factsOwed !== null && factsOwed === state.activeChannelId) {
            rereadFacts(factsOwed);
        }
        if (isSidebarQueued) {
            return sidebarAnswer;
        }

        const overtaken = sidebarRead;
        if (overtaken === null) {
            sidebarAnswer = startSidebarRead();
            return sidebarAnswer;
        }

        isSidebarQueued = true;
        sidebarGeneration++;
        const next = (): Promise<SidebarRow[]> | SidebarRow[] => {
            isSidebarQueued = false;
            return isStopped() ? channels.rows : startSidebarRead();
        };
        sidebarAnswer = overtaken.then(next, next);
        return sidebarAnswer;
    }

    /** Sends one sidebar read, the only one out until it settles. A read overtaken answers with the newer one's sidebar. */
    function startSidebarRead(): Promise<SidebarRow[]> {
        // Set as the read is asked, not as it answers, so one that fails or hangs is asked again.
        mendAt = Date.now() + mendMs() * (mendWaitFloor + (1 - mendWaitFloor) * Math.random());
        armMendTimer(mendAt - Date.now());
        const read = readSidebar();
        sidebarRead = read;
        const settled = (): void => {
            if (sidebarRead === read) {
                sidebarRead = null;
            }
        };
        read.then(settled, settled);
        return read.then(rows => rows ?? sidebarAnswer);
    }

    /** How often the first list has been asked again for the person, and whether Rock has said they are sent; a newer read that overtakes one goes on from here. */
    let arrivalTry = 0;
    let isSent = false;

    /**
     * The list, waited for while the platform does not hold the person yet: the first visit of a new
     * account can come before Rock has sent them. Rock let them in a moment ago, so the platform
     * refusing them as nobody it knows is it being behind, not a decision: Rock is asked to send them
     * now and the list is asked again, the page still loading. Any other answer costs nothing more
     * than itself, and once a list has been read the same refusal is a decision about the person.
     */
    async function askList(asksStatus: boolean, isCurrent: () => boolean): Promise<CallResult> {
        for (;;) {
            const result = await call("chat_get_bootstrap", { p_campus_only: dependencies.isCampusLimited, p_status: asksStatus });
            const isUnknown = !result.ok && result.error.code === "authz.not_eligible" && !prefs.state.isMeRead;
            if (!isUnknown || !isCurrent()) {
                return result;
            }
            // once the list has said it did not load, a read the page makes by itself asks once
            if (arrivalTry === arrivalTries || channels.loadState === "failed") {
                arrivalTry = 0;
                isSent = false;
                return result;
            }

            const tries = arrivalTry++;
            const wasSent = isSent;
            isSent ||= await dependencies.ensurePerson?.() === true;
            // just sent, the person is there now; otherwise it takes the time it takes
            if (isCurrent() && (wasSent || !isSent)) {
                await new Promise(resolve => setTimeout(resolve, dependencies.backoff(tries)));
            }
            if (!isCurrent()) {
                return result;
            }
        }
    }

    /** The read of the conversation open here as the change it is to its row, under the newest mark it knew of. */
    function readHere(): JournaledChange[] {
        const here = dependencies.readHere();
        // the signal's own key names
        /* eslint-disable-next-line @typescript-eslint/naming-convention */
        return here ? [{ event: "channel.read", payload: { channel_id: here.channelId, read_cursor: here.readCursor, mark_no: marks.numberOf(here.channelId) } }] : [];
    }

    /** Whether a read's signal is not older than what is known of the room, whose number it teaches. */
    function takeRead(payload: unknown): boolean {
        const read = payload as Partial<ChannelReadEvent> | null;
        return typeof read?.channel_id !== "string" || marks.take(read.channel_id, read as ChannelReadEvent);
    }

    /** One sidebar read, which lands unless a later ask overtook it, and then answers null. */
    async function readSidebar(): Promise<SidebarRow[] | null> {
        const generation = sidebarGeneration;
        // The read of the open conversation begins the journal: it is saved only as the person
        // leaves, so the answer may hold the room unread over messages they have seen, and the
        // row drawn plain while open would turn bold as they leave until that save answers.
        sidebarJournal = readHere();
        // what each timeline held as the read was asked, so a row that live events have since
        // passed is not taken for a room whose history went backwards
        const heldAtAsk = timelines.revsHeld();
        const leaves = { ...rooms.state.leaves };
        const saved = prefs.savedThrough();
        const asksStatus = !isStatusRead;
        const result = await askList(asksStatus, () => !isStopped() && generation === sidebarGeneration);
        if (isStopped()) {
            return channels.rows;
        }
        // A read that took the first one's place while it was out is asked for as the page loads too;
        // one asked for once a read has answered, or failed, can name a mark made since.
        const isPageLoad = isPageLoadRead;
        isPageLoadRead &&= generation !== sidebarGeneration && result.ok;
        if (generation !== sidebarGeneration) {
            return null;
        }
        const journal = sidebarJournal;
        sidebarJournal = null;
        mark("chat:sidebar");

        if (!result.ok) {
            // A failure the connection may have caused is the connection owner's to tell, for the
            // whole chat, so the list keeps what it holds and says nothing of its own.
            if (isConnectionCause(result.error)) {
                throw thrown(result);
            }

            // The list's own line tells the failure, so the first load does not wait on it.
            reveal.sidebarAnswered();
            reveal.failed();

            // Before the first sidebar has landed, the list's line with Try again tells it, so the
            // toast is kept for a session that ended, which the line cannot mend, and a later read.
            if (channels.loadState === "loaded" || result.error.severity === "session") {
                report(result.error);
            }
            channels.setLoadFailed();
            throw thrown(result);
        }
        sidebarLandedAt = Date.now();
        isStatusRead ||= asksStatus;

        // the bootstrap's own key names
        /* eslint-disable-next-line @typescript-eslint/naming-convention */
        const answer = result.data as { chat_points_enabled?: boolean, channels?: SidebarRow[], reactions?: ReactionFavorite[], badges?: ChatBadge[], me?: Partial<MeSettings> & { is_welcomed?: boolean, terms_needed?: boolean, unread_mentions?: UnreadMention[], blocked_aliases?: string[] }, status?: Record<string, unknown> } | null;
        channels.pointsEnabled = answer?.chat_points_enabled === true;
        const rows = answer?.channels ?? [];
        // The two-person rows' people, told before the rows are held so none draws before its
        // status. Only those it says something of: the map answers whom the rows show, and a time
        // alone there tells less than an exchange or a reader that asked about her.
        if (typeof answer?.status === "object" && answer.status !== null) {
            presence.status.told(Object.entries(answer.status)
                .filter(([, status]) => typeof (status as { state?: unknown } | null)?.state === "string")
                .map(([alias, status]) => ({ person_alias_guid: alias, status })));
        }
        // A missing membership may just be hidden, so only the room's own read can close it.
        const listed = new Set(rows.map(row => row.channel_id));
        // Back in the list after it was gone, a room can be read again. One the list never stopped
        // naming tells nothing of why it closed.
        endLostReads(state, channelId => listed.has(channelId) && !channels.rowOf(channelId));
        for (const { channel_id: channelId, is_member: isMember, hidden } of channels.rows) {
            if (isMember && !hidden && !listed.has(channelId)) {
                timelines.revisions.lose(channelId);
                void askIfLost(channelId);
            }
        }
        // A message the device kept over a reload may be for a room lost meanwhile. No list names it, so it is asked.
        const isUnknown = (channelId: string): boolean => !listed.has(channelId) && channelId !== state.activeChannelId && !channels.rowOf(channelId)
            && !rooms.factsOf(channelId) && !state.lostRooms.includes(channelId);
        // a conversation just started may not be on the platform yet
        new Set(sender.failedRows(row => !row.isFirstMessage && isUnknown(row.channelId)).map(row => row.channelId)).forEach(channelId => void askIfLost(channelId));
        // The number of each room's mark, before the row that carries it. The list asked for as the
        // page loads belongs to the opening of its room, so what is read there was read after the
        // marks it names, and that reading is replayed under the number just learned.
        for (const row of rows) {
            if (isPageLoad) {
                marks.begin(row.channel_id, row);
            }
            else {
                marks.take(row.channel_id, row);
            }
        }
        if (isPageLoad) {
            journal.push(...readHere());
        }
        // a room whose revision moved since the last list may have lost a message this page never heard go
        const moved = new Set(rows.filter(row => (channels.rowOf(row.channel_id)?.rev ?? row.rev) !== row.rev).map(row => row.channel_id));
        channels.batchRows(() => {
            // through the settings, which keep any room setting whose save is still out
            const unreadMentions = answer?.me?.unread_mentions ?? [];
            prefs.setRooms(rows, saved, unreadMentions);
            // every load restates the unread mentions, so one read elsewhere stops lighting the dot
            mentions.setUnread(unreadMentions);
            // the person's own switches, as another device may have changed them since
            prefs.setMe(answer?.me, saved);
            terms.setNeeded(answer?.me?.terms_needed === true);
            // Only the sidebar call names whom they blocked: chat_set_prefs answers its own part of me
            // and never this, so the set is the blocks' own.
            blocks.setAliases(answer?.me?.blocked_aliases);
            if (Array.isArray(answer?.reactions)) {
                favorites.splice(0, favorites.length, ...answer.reactions);
            }
            // a profile card names a person's badge keys by these
            channels.setBadges(Array.isArray(answer?.badges) ? answer.badges : []);

            // In arrival order, through the same handlers; each states a value, and a mention the
            // answer already counted is not counted again.
            for (const change of journal) {
                if ("event" in change) {
                    if (change.event === "channel.read" && !takeRead(change.payload)) {
                        continue;
                    }
                    channels.applyPersonalEvent(change.event, change.payload, change.receivedAt);
                    mentions.applyPersonalEvent(change.event, change.payload);
                }
                else if ("last" in change) {
                    channels.applyChannelLast(change.channelId, change.last, change.withdrawnId);
                }
                else if (marks.take(change.channelId, change.result)) {
                    applySave(change.channelId, change.result, change.sentAt);
                }
            }
        });

        // each row's revision against the room's timeline, which a room without one never reads
        for (const row of rows) {
            if (typeof row.rev === "number") {
                timelines.noteSidebar(row.channel_id, row.rev, heldAtAsk.get(row.channel_id) ?? null, row.channel_id === state.activeChannelId);
            }
        }

        if (resyncsOut === 0) {
            oweHeld(moved);
            if (Date.now() - heldFailedAt >= heldRetryMs) {
                rereadHeld(heldOwed);
            }
        }

        // The rooms past 100 members the person is in ring a bell each; the newest first, so the
        // cap leaves out the quietest, which the next list read mends.
        dependencies.reconcileRoom?.(rows.find(row => row.channel_id === state.activeChannelId && row.is_member)?.channel_id ?? null);
        dependencies.followBells?.(channels.rows
            .filter(row => row.rings === true && row.is_member)
            .sort((a, b) => (b.last_message_id ?? 0) - (a.last_message_id ?? 0))
            .map(row => row.channel_id));

        // a join still settling is settled by the reload that shows the room as the person's
        rooms.sidebarLoaded(leaves);
        dependencies.listed();
        reveal.sidebarAnswered();
        return channels.rows;
    }

    /** Reads the sidebar again. A failed read is reported where it fails, so nothing is left to catch here. */
    function reloadSidebar(): void {
        void loadSidebar().catch(() => undefined);
    }

    /**
     * Reads the sidebar again after a random wait, for what reaches every page at once: a Realtime
     * restart that rejoins them all, or a room lost with many others.
     */
    function reloadAfterWait(): void {
        if (!isStopped()) {
            isScreenOwed = true;
            sidebarWait.begin(channelChangedWaitMs);
        }
    }

    /**
     * Reads the sidebar again after a loss, whose row may stay a moment, and asks whether the room on
     * screen may still be read, which the list may not say. A wait that owes the screen a read is
     * their read too; one begun for a changed channel reads the list alone.
     */
    function reloadAfterLoss(): void {
        if (!isScreenOwed) {
            reloadSidebar();
            rereadFacts(state.activeChannelId);
        }
    }

    /**
     * Reads the sidebar again after the personal topic was joined again, which may have missed a
     * change to a room's rights too. A drop found as the page was shown again is this page's
     * alone, so it reads at once. While the page load's own list is on its way, that list lands and
     * shows first: a read beside it would throw its answer away.
     *
     * @param isShown Whether the drop was found as the page was shown again.
     */
    function reloadAfterRejoin(isShown = false): void {
        if (isPageLoadRead && sidebarRead !== null) {
            const again = (): void => reloadAfterRejoin(isShown);
            void sidebarAnswer.then(again, again);
            return;
        }
        reloadAfterWait();
        if (isShown && !isStopped()) {
            reloadSidebar();
        }
    }

    /**
     * What this client holds may be out of date in a way no other event describes: the platform
     * says so, or the people blocked changed. Everything on screen is read again: the sidebar, the
     * open channel, its facts once the sidebar has said whether it still lists the room, the open
     * thread, and the panel shown. What the panels and the boxes hold of any room is read once the
     * sidebar is in: a message that goes after that moves its room's revision past the one just
     * listed, so the next sidebar tells of it. Nothing is reminted: what the person may read has not
     * changed.
     *
     * @param landingSidebar The sidebar read whose answer is landing and asked for this, which
     * stands for the sidebar step; null reads the sidebar again.
     */
    function resync(landingSidebar: Promise<unknown> | null = null): void {
        // everything below is read here, so a wait still pending owes the list alone
        isScreenOwed = false;
        // a sidebar asked for before the platform told this page may predate what it told of
        const sidebar = landingSidebar === null || resyncWait.isPending ? loadSidebar() : landingSidebar;
        resyncWait.cancel();
        resyncsOut++;
        const channelId = state.activeChannelId;
        // a room chosen while chat could not reach its server has never opened, so it opens now
        const isUnopened = channelId !== null && !timelines.state(channelId).isLoaded;
        void sidebar
            .catch(() => undefined)
            .then(() => {
                resyncsOut--;
                if (isStopped()) {
                    return;
                }
                rereadHeld();
                if (channelId && !isUnopened && state.activeChannelId === channelId) {
                    rereadFacts(channelId);
                }
            });
        threads.resync();
        pins.resync();
        members.rejoined();
        blocks.resync();
        rooms.resync();
        profile.resync();
        nameBadges.resync();
        if (channelId && isUnopened) {
            dependencies.reopen(channelId);
        }
        else if (channelId) {
            // The newest page redraws only the latest messages, so the channel then catches up from
            // it, but only while it is still on screen: one left meanwhile has nobody to catch up for.
            void timelines.loadNewest(channelId)
                .then(() => state.activeChannelId === channelId ? timelines.reread(channelId) : undefined)
                .catch(error => report(classifyPlatformError(error)));
        }
    }

    /**
     * Reads again the messages held outside a conversation's own view, whose topic this page may not
     * hear: every list across rooms, New message's look at the conversation found, and the originals
     * quoted. A holder added is added here when it can hold a message of a room that is not open.
     *
     * @param rooms The rooms whose messages are read again; every room when left out.
     */
    function rereadHeld(rooms?: ReadonlySet<string>): void {
        // nothing is owed and nothing waits, unless a read of this round fails
        heldOwed = new Set();
        heldFailedAt = Number.NEGATIVE_INFINITY;
        directMessages.resync(rooms);
        for (const read of [threads.rereadList(rooms), mentions.resync(rooms), search.resync(rooms), ...rereadOriginals(rooms)]) {
            void read.then(error => {
                // what was refused for good is refused again however often it is asked
                if (error && isConnectionCause(error)) {
                    heldFailedAt = Date.now();
                    oweHeld(rooms);
                }
            });
        }
    }

    /** Adds rooms, or every room, to those rereadHeld owes a read of. */
    function oweHeld(rooms: ReadonlySet<string> | undefined): void {
        heldOwed = rooms && heldOwed && new Set([...heldOwed, ...rooms]);
    }

    /**
     * Reads again the originals of the quotes waiting in a box and of the person's unsent messages,
     * each by a page of one that ends at it, through the one way in for what is read: a deletion or
     * a hide found there reaches every view that holds it.
     *
     * @param rooms The rooms whose originals are read again; every room when left out.
     *
     * @returns Each read, with its failure or null.
     */
    function rereadOriginals(rooms?: ReadonlySet<string>): Promise<ChatError | null>[] {
        const { quotes, crossings } = messageActions.state;
        const held = [
            ...Object.entries(quotes).map(([key, quote]) => ({ channelId: crossings[key] ? crossings[key].channelId : key.split("/")[0], quote })),
            ...sender.quoting().map(row => ({ channelId: row.quoteKind ? row.quoteChannelId : row.channelId, quote: row.quoted! }))
        ];
        // several unsent messages can quote one original
        const originals = new Map(held.filter(({ channelId, quote }) => channelId && !quote.deleted_at).map(original => [original.quote.id, original]));
        return [...originals.values()].map(async ({ channelId, quote }) => {
            if (!channelId || (rooms && !rooms.has(channelId))) {
                return null;
            }
            const asked = timelines.revisions.sequence;
            // the platform's own argument names
            /* eslint-disable @typescript-eslint/naming-convention */
            const page = { p_before_id: quote.id + 1, p_limit: 1 };
            const result = await (typeof quote.parent_id === "number"
                ? call("chat_get_thread_history", { p_root_id: quote.parent_id, ...page })
                : call("chat_get_history", { p_channel_id: channelId, p_after_id: null, ...page })
            );
            /* eslint-enable @typescript-eslint/naming-convention */
            if (!result.ok) {
                return result.error;
            }
            const read = (result.data as Partial<HistoryPage> | null)?.messages?.find(message => message.id === quote.id);
            if (read && !isStopped()) {
                timelines.revisions.read(channelId, read, revOf(result.data), asked);
            }
            return null;
        });
    }

    /**
     * Every holder of messages masks again what it holds, in place, and so does who is typing. A
     * holder added here is added to resync, or to rereadHeld, when what it holds can be read again.
     * Of a quote waiting in a composer that learns only that the original changed, so after an
     * unblock it stays withheld, the safe side, until the person quotes it again.
     */
    function remask(added: readonly string[], asOf: number | null): void {
        timelines.revisions.remask(added);
        presence.remask();
        // a face holding someone now blocked draws nothing from the block's decision time
        presence.status.blockChanged(added, asOf);
    }

    /**
     * Asks a room the sidebar does not list whether the person may still read it. While it cannot say,
     * nothing of it is held; one on screen is asked again, and returns if the person chose no other.
     */
    async function askIfLost(channelId: string, wasOpen = false, attempt = 0): Promise<void> {
        const error = await rooms.channelOpened(channelId);
        if (wasOpen) {
            inDoubt.delete(channelId);
        }
        const isOpen = state.activeChannelId === channelId;
        if (error?.code === "authz.not_readable") {
            readLost(channelId, wasOpen);
        }
        else if (error) {
            if (isOpen && !wasOpen) {
                closeActive();
            }
            if (!wasOpen) {
                timelines.forget(channelId);
            }
            if ((isOpen || wasOpen) && !isStopped()) {
                inDoubt.add(channelId);
                setTimeout(() => void askIfLost(channelId, true, attempt + 1), dependencies.backoff(attempt));
            }
        }
        else if (wasOpen && state.activeChannelId === null && !isStopped()) {
            dependencies.reopen(channelId);
        }
    }

    function readLost(channelId: string, wasOpen = false): void {
        const isOpen = state.activeChannelId === channelId;
        if (isOpen || wasOpen) {
            const kind = roomKindOf(channelId);
            if (isOpen) {
                closeActive();
            }
            rooms.readLost(channelId, () => report(inRoomKind({ code: "rt.read_revoked", severity: "permission", channelId }, kind)));
        }
        if (!state.lostRooms.includes(channelId)) {
            state.lostRooms.push(channelId);
        }
        timelines.revisions.lose(channelId, true);
        delete rooms.state.facts[channelId];
    }

    const handlers: ShellLive["handlers"] = {
        onChannelEvent: (channelId, event, rawPayload) => {
            // The revision first, whatever the event's name and whatever a handler then makes of it,
            // so a name this release does not know, or a message collapsed below, leaves no hole.
            timelines.advance(channelId, rawPayload);
            // Typing changes nothing held, so nothing that holds messages reads it.
            if (presence.owns(event)) {
                presence.heard(event, rawPayload, channelId);
                return;
            }
            // A room's events are one payload for every subscriber, so a message by someone the
            // person blocked is collapsed, and their face blanked, before anything holds it.
            const payload = blocks.maskEvent(event, rawPayload);
            if (event === "resync") {
                resyncWait.begin(resyncWaitMs);
                return;
            }
            if (event === "channel.changed") {
                if (channelId === state.activeChannelId) {
                    recheckWait.begin(channelChangedWaitMs);
                }
                return;
            }
            // Thread counts depend on the reader's marks. All message changes go through
            // the timeline's shared revisions, including changes to replies only in a drawer.
            if (event === "message.created") {
                nameBadges.carried([payload as TimelineMessage]);
            }
            if (event === "thread.updated" || event === "message.created") {
                threads.applyEvent(channelId, event, payload);
            }
            if (channels.pointsEnabled) {
                profile.applyMessageEvent(event, payload);
            }
            if (event === "reaction.added" || event === "reaction.removed") {
                reactions.applyThreadEvent(channelId, event, payload);
            }
            if (event !== "thread.updated") {
                timelines.applyEvent(channelId, event, payload);
            }
            if (event === "message.visibility" && (payload as { state?: string } | null)?.state === "visible") {
                noteTimeline(channelId);
            }
            if (event === "message.pinned") {
                pins.applyEvent(channelId, event, payload);
            }
            if (event === "message.created") {
                search.applyEvent(channelId, event, payload);
            }

            // Any copy settles the send, after the views have taken theirs: a reply kept to a thread
            // that is not open is kept by no view. A message of a channel still loading settles at
            // its page instead, so its row is never taken away before the message is drawn.
            const created = payload as Partial<MessageCreatedEvent> | null;
            // a message ends its sender's typing in its place
            if (event === "message.created" && created) {
                presence.messageArrived(channelId, created);
            }
            if (event === "message.created" && typeof created?.id === "number" && created.client_key
                && (timelines.state(channelId).isLoaded || !isTimelineMessage(created))) {
                sender.landed({ id: created.id, client_key: created.client_key });
            }

            // The room still speaks when an unread channel has stopped signalling. Its own
            // copy supplies the posting time, including when it beats the sender's answer.
            const arrival = payload as (Partial<TimelineMessage> & Pick<TimelineMessage, "person_alias_guid">) | null;
            if (event === "message.created" && typeof arrival?.id === "number" && isChannelPost(arrival)) {
                const row = channels.rowOf(channelId);
                const isOwn = isOwnMessage(arrival, personAliasGuid);
                if (row?.room_kind === "channel" && arrival.created_at) {
                    notePost(channelId, { id: arrival.id, at: arrival.created_at, isOwn });
                }
                else if (row && !isOwn) {
                    const unread = { channel_id: channelId, message_id: arrival.id };
                    channels.applyPersonalEvent("channel.unread", unread);
                    sidebarJournal?.push({ event: "channel.unread", payload: unread });
                }
            }
        },
        onPersonalEvent: (event, payload) => {
            // A typist a block keeps off the conversation's topic is told on each other member's own.
            if (presence.owns(event)) {
                presence.heard(event, payload);
                return;
            }
            if (event === "resync") {
                resyncWait.begin(resyncWaitMs);
                return;
            }
            // A room message carries no evidence of scheduling. Only the author's own topic
            // asks for a fresh queue, including on devices with another conversation open.
            if (event === "scheduled.posted") {
                const channel = (payload as Partial<ChannelUnreadEvent> | null)?.channel_id;
                if (typeof channel === "string") {
                    dependencies.onScheduledArrival?.(channel);
                }
                return;
            }
            // Another page or device changed whom the person blocked; the set is read again.
            if (event === "blocks.changed") {
                void blocks.changed();
                return;
            }
            // A read older than a mark known here changes nothing.
            if (event === "channel.read" && !takeRead(payload)) {
                return;
            }
            // The person chose how they hear a room, here or on another device: nothing of the room
            // itself changed, so the list alone is read. Many rooms chosen together share one read,
            // and a choice made here meanwhile is kept over what that read answers.
            if (event === "channel.updated" && (payload as { own?: unknown } | null)?.own === true) {
                sidebarWait.begin(channelChangedWaitMs);
                return;
            }
            // A preview's sender's status, written before the row moves so both draw in one pass;
            // the replay over a sidebar read goes to the rows alone, its status already written.
            // the event's own key names
            /* eslint-disable-next-line @typescript-eslint/naming-convention */
            const preview = payload as { sender?: { person_alias_guid?: unknown }, status?: unknown } | null;
            if (event === "dm.preview" && preview !== null && typeof preview === "object" && "status" in preview) {
                presence.status.carried(preview.sender?.person_alias_guid, preview.status);
            }
            // A recheck names no room, so the one on screen is the one it may have changed.
            const isRecheck = event === "session.recheck";
            const changed = isRecheck ? state.activeChannelId : (payload as Partial<Record<keyof ChannelUnreadEvent, unknown>> | null)?.channel_id;
            // Told with many others at once that a room is lost: the read of the list waits its turn.
            // The new token below does not, as the words stop with it. A room not listed is one gained.
            const isLostWithMany = (payload as { many?: unknown } | null)?.many === true
                && (isRecheck || (typeof changed === "string" && !!channels.rowOf(changed)));
            // A channel's name, description or kind changed, told to up to a thousand members at once.
            // The few people of a conversation read at once, whoever changed it here among them.
            const isChannelChange = event === "channel.updated"
                && !(typeof changed === "string" && channels.rowOf(changed)?.channel_type === "dm");
            const receivedAt = event === "channel.unread" || event === "room.rang" ? new Date(presence.status.now()).toISOString() : undefined;
            if (isLostWithMany) {
                reloadAfterWait();
            }
            else if (isChannelChange) {
                // the list's read brings the facts with it, of the room on screen alone
                sidebarWait.begin(channelChangedWaitMs);
                if (changed === state.activeChannelId) {
                    factsOwed = state.activeChannelId;
                }
            }
            else {
                channels.applyPersonalEvent(event, payload, receivedAt);
            }
            const isMentionUnnamed = mentions.applyPersonalEvent(event, payload);
            if (replayedEvents.has(event)) {
                sidebarJournal?.push({ event, payload, receivedAt });
            }
            // asked after the journal took it, since the answer to this read already holds it
            if (isMentionUnnamed) {
                reloadSidebar();
            }

            if (event === "dm.preview" || event === "channel.unread") {
                noteNamed(changed, (payload as Partial<ChannelUnreadEvent> | null)?.message_id);
            }
            else if (event === "room.rang") {
                noteNamed(changed, (payload as Partial<RoomRangEvent> | null)?.newest_message_id);
            }

            // A conversation Rock made before the platform had taken it may have arrived.
            if (event === "membership.changed") {
                void directMessages.membershipChanged(typeof changed === "string" ? changed : null);
            }
            // A room's facts change with its members and with its own name, description or kind.
            if ((event === "membership.changed" || isRecheck) && typeof changed === "string") {
                // the sidebar tells of a loss only for a room it lists
                const isUnlisted = (channels.rowOf(changed) ?? { hidden: true }).hidden === true;
                if (isUnlisted) {
                    timelines.revisions.lose(changed);
                }
                if (isUnlisted && timelines.state(changed).isLoaded) {
                    void askIfLost(changed);
                }
                else {
                    rereadFacts(changed);
                }
            }
            if (event === "channel.updated" && !isChannelChange) {
                rooms.channelUpdated(typeof changed === "string" ? changed : null);
            }
            if (event === "membership.changed" || event === "channel.updated" || isRecheck) {
                members.roomChanged(typeof changed === "string" ? changed : null);
            }
            // Of the topics that carry a room, only the open one's can need a cut here: a bell the
            // person no longer may hear is left by the list read the membership change brings.
            // Rock asks for a recheck when someone is banned, deactivated or merged, or has lost
            // several rooms. The good new token reads the list too, which shows what the person
            // may still see.
            if (isRecheck) {
                recheckThen(!isLostWithMany);
            }
            else if (event === "membership.changed" && changed === state.activeChannelId) {
                recheckThen(false);
            }
        },
        onPersonalRejoined: isShown => reloadAfterRejoin(isShown),
        // A bell Realtime closed or revoked may mean the person left the room; the list says.
        onBellLost: reloadAfterLoss,
        onJoined: (channelId, isRejoin) => {
            mark("chat:join");
            // a rejoin after a drop shows the room catching up until what was missed is in
            timelines.onJoined(channelId, isRejoin).catch(error => report(classifyPlatformError(error)));
            if (isRejoin) {
                search.rejoined(channelId);
                pins.resync();
            }
        },
        onUnknownError: () => {
            problems.report("realtime", "rt.unknown");
            // Words this client does not know may be a lost read it was not built to recognise. A
            // new token makes Realtime decide again, and the sidebar read again shows what the
            // person may still see. Both wait, since words that come back for every new token
            // would otherwise loop every open page at the exchange. Words that join a wait already
            // pending begin no round of their own, so a burst counts once.
            const now = Date.now();
            // twice the longest wait, so words that come back after even the longest are a run still
            if (now - unknownErrorAt > 2 * unknownErrorWaitMaxMs) {
                unknownErrorWaits = 0;
            }
            unknownErrorAt = now;
            const longestMs = Math.min(channelChangedWaitMs * 2 ** unknownErrorWaits, unknownErrorWaitMaxMs);
            if (!recheckWait.isPending && !isStopped()) {
                unknownErrorWaits++;
            }
            // the good new token also reads the list, however recent its last answer
            isWaitListAsked = true;
            // at least half the longest, so the floor grows with it and no wait is near nothing
            recheckWait.begin(longestMs, longestMs / 2);
        },
        onStatus: error => {
            // The hub has already left a channel whose read was revoked; the person is told, and the
            // list is loaded again without it.
            if (error?.code === "rt.read_revoked" && state.activeChannelId) {
                readLost(state.activeChannelId);
                reloadAfterLoss();
                return;
            }
            // The live connection says nothing of whether chat reaches its server: the connection
            // owner decides that from the calls. A drop only means nothing arrives live, so the
            // owner polls; a refused read is a permission, not a drop.
            if (error === null) {
                connection.liveUp();
            }
            else if (error.severity !== "permission") {
                connection.liveDown();
            }
        }
    };

    return {
        loadSidebar,
        readLost,
        isReadInDoubt: channelId => inDoubt.has(channelId),
        reloadSidebar,
        mendIfDue,
        notePost,
        noteTimeline,
        noteSave: (channelId, result, sentAt) => {
            sidebarJournal?.push({ channelId, result, sentAt });
            noteNamed(channelId, result.last_message_id);
        },
        // A change named by a sidebar answer comes in the newest sidebar there is, so that read is
        // the resync's sidebar step rather than another.
        onBlocksChanged: (isInSidebarAnswer, removed, change) => {
            if (removed.length > 0) {
                timelines.release(removed);
            }
            // The heal reads again copies withheld before an unblock and changes no block, so the
            // people it names keep what they draw; a change redraws who was let go.
            if (!("heal" in change)) {
                presence.status.blockChanged(removed, change.asOf);
            }
            resync(isInSidebarAnswer ? sidebarRead : null);
        },
        remask,
        handlers,
        recovered: () => {
            const isRecent = Date.now() - sidebarLandedAt < recentSidebarMs;
            resync(sidebarRead ?? (isRecent ? Promise.resolve() : null));
        },
        pollRoom: () => {
            const channelId = state.activeChannelId;
            if (channelId) {
                void timelines.onJoined(channelId).catch(() => undefined);
            }
        },
        stop: () => {
            recheckWait.cancel();
            sidebarWait.cancel();
            resyncWait.cancel();
            if (mendTimer !== null) {
                clearTimeout(mendTimer);
                mendTimer = null;
            }
        }
    };
}
