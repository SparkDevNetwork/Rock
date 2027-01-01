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
// A channel's timeline on screen: history pages and live events merged into one list ordered by
// message id, the order the platform uses for history, the read position and the unread count.
//
// What is held is one unbroken run of messages, and the timelines know how far it is proven:
// every message up to "verified through" is held, and only a page fetched from the platform
// moves that point. A live copy can be lost outright and the person's own send is confirmed over
// HTTP even while the socket is down, so neither proves that nothing before it is missing. Every
// confirmed join pages forward from what is verified until nothing newer is left; a rejoin reads
// the held run again on the way, so what changed while the socket was down is redrawn. A newest
// page that does not join what is held replaces it in one step. Every fetch belongs to the
// channel as it was when asked, so an answer that arrives after the channel was replaced or left
// is dropped. A failed page is tried again with randomised, growing waits, and the channel says it
// is behind meanwhile. A socket gone for hours can miss more than is worth paging through, so past
// a bound the channel is opened fresh at its newest page. A row withheld for someone the reader has
// since unblocked comes back only by being read again: a row read before its author was let go is
// read again by the room's next caught-up pass, newest first, a bound's worth, and what is older
// is let go and read again by scrolling.
//
// Every history event on a room's topic carries the room's revision, one above the last, and every
// page carries the revision it was read at. A revision skipped while connected is a change lost on
// the way: once the hole has stayed open past a short reorder wait, the room is repaired after a
// random wait, so a change every viewer missed is not repaired by every viewer in the same second.
// The last message leaves no hole to find it by, so one named elsewhere and not held counts as one.
// The same numbers order a page against a live change, per group of fields a change states in
// full: a page loses to a change above its revision and wins over one at or below it.
import { reactive, toRaw } from "vue";
import { classifyPlatformError, isConnectionCause } from "../errors.partial";
import { computeBackoff } from "../platformCall.partial";
import { ChatError, HistoryPage, MessageCreatedEvent, Reaction, ThreadUpdatedEvent, TimelineMessage } from "../types.partial";
import { countsOf, holdMessage, isMessageChange, isTimelineMessage, MessageMask, maskHeld } from "../heldMessage.partial";
import { defaultLimits, PlatformLimits } from "./useSession.partial";
import { isNews } from "../feedLayout.partial";
import { FieldGroup, heldRevision, layNewer, MessageRevisions, revOf, takeChange } from "../revisions.partial";
import type { MessageMotion } from "../messageMotion.partial";
import type { HeldRows } from "./useMarkRead.partial";
import type { Presence } from "./usePresence.partial";
import { quoteKey } from "./useMessageActions.partial";

/** How catch-up pages forward, when the settings name nothing else: estimates, not measurements. */
export const defaultCatchUp = { page: 100, max: 500 };

/** How long a failed catch-up page waits before it is tried again, at first and at most: estimates. */
export const defaultRetryDelay = { baseMs: 1000, capMs: 30000 };

/** How a missed live change is noticed and repaired when nothing is passed: the settings' own defaults, so the two never differ. */
export const defaultRevRules = { reorderMs: defaultLimits.gap_reorder_ms, repairWaitMs: defaultLimits.gap_repair_wait_ms, staleMs: defaultLimits.stale_reload_ms };

/** A channel's timeline. */
export type TimelineState = {
    /** The messages, oldest first, by id. */
    messages: TimelineMessage[];

    /** Whether the first page has arrived. */
    isLoaded: boolean;

    /**
     * Why the first page did not come, which the feed says in its place; null while a load is on
     * its way, once it has arrived, and before any was asked.
     */
    loadError: ChatError | null;

    /**
     * How many pages the platform answered have been laid in. A view counts from where this stood
     * as it mounted, so it knows its open's first read when it is drawn, who is typing included.
     */
    pagesRead: number;

    /** Whether older messages exist than the oldest here. */
    hasMore: boolean;

    /** The person's read position when the first page was read. */
    readCursor: number | null;

    /** How many messages past that position are news to the reader, as the platform counted them for the unread strip. */
    unreadCount: number;

    /** The newest id included in that count, before any further live arrivals. */
    unreadThrough?: number | null;

    /** The first of them, which the New divider stands above, as the platform found it; null for none. */
    firstUnreadId: number | null;

    /**
     * Whether messages may be missing: a rejoin after a drop is catching up, or a catch-up failed
     * and is waiting to try again.
     */
    isBehind: boolean;

    /**
     * Every timeline message from the oldest held up to this id is held. Only a page fetched
     * from the platform moves it, never a live copy or the person's own send, because a live copy
     * cannot prove that nothing before it was lost. Null until a first page arrives.
     */
    verifiedThrough: number | null;

    /**
     * The room's revision this timeline has applied with no hole below it: every history change up
     * to it is in what is held. Null until a page that carries one arrives.
     */
    rev: number | null;

    /**
     * The visit's last Mark unread, as an event record the feed takes as it takes a send's raise;
     * null until the first, and absent from a found conversation's stand-in, which is never
     * marked. Never cleared, so a view mounted later never takes an old one.
     */
    unreadMark?: UnreadMark | null;
};

/**
 * A Mark unread on a timeline, or the undo of one: each takes the next turn. A mark names the
 * position it moved back to; an undo names the mark it put back and the position restored.
 */
export type UnreadMark = {
    at: number;
    cursor: number | null;
    undoes: number | null;
};

/**
 * A read-only run of messages around one far back, held beside the live timeline while a landing
 * shows it: rows and paging only. The live timeline keeps the read state, the catch-up and every
 * arrival, so a window never moves what is read or what is verified, and a feed reads the read
 * state from the live timeline whichever it draws.
 */
export type FeedWindow = {
    /** The messages, oldest first, by id. */
    messages: TimelineMessage[];

    /** Whether older messages exist than the oldest here. */
    hasMore: boolean;

    /** Whether newer messages exist past the newest here: always, since a window that reaches the live timeline joins it. */
    hasNewer: boolean;

    /** Always true, since a window is held only once both its pages are in; a feed reads it as it reads a timeline's. */
    isLoaded: boolean;
};

/** How an open of a window ended: its message is held, the room has no such message, or a failure or a newer open or close ended it. */
export type WindowCheck = "held" | "missing" | "stop";

/**
 * How many messages a window reads on each side of its message: a screen and a half either way
 * on a desktop, an estimate. Scrolling pages by the platform's history page size.
 */
const windowHalf = 25;

/** What the timeline reaches outside itself. */
export type TimelineDependencies = {
    /** The newest page or a complete catch-up has been laid into the live timeline. */
    onNewest?: (channelId: string) => void;

    onReadLost?: (channelId: string) => void;

    /** Fetches a page: the newest, the page before an id, or the page after one. */
    fetchPage: (channelId: string, options: { limit: number, beforeId?: number, afterId?: number }) => Promise<HistoryPage>;

    /** The platform's limits, from the latest token exchange: how many messages a page holds. */
    limits: () => Pick<PlatformLimits, "history_page_size">;

    /** How catch-up pages forward on a rejoin, read from the settings each time. */
    catchUp?: () => { page: number, max: number };

    /** How long a failed catch-up page waits before it is tried again, read from the settings each time. */
    retryDelay?: () => { baseMs: number, capMs: number };

    /**
     * Whether the whole chat's connection state shows, when a read that failed for the connection
     * stops and recovery's join takes it up; while chat is reached, a place keeps its own backoff.
     */
    isConnectionDown?: () => boolean;

    /** Waits, so a test can say when; a timer by default. */
    sleep?: (ms: number) => Promise<void>;

    /** Spreads the waits of many clients apart; Math.random by default. */
    random?: () => number;

    /**
     * Told of every copy of a message sent under a key as it lands, from a page, live or put in
     * place, so the sender can let that send's row go at the first of them.
     */
    onLanded?: (message: TimelineMessage) => void;

    /**
     * Moves the chips a reaction event names on the conversation's copy of its message. The
     * reactions own that arithmetic; the timelines decide when it runs, held like every other
     * change until the channel's first page is in.
     */
    applyReaction?: (channelId: string, event: "reaction.added" | "reaction.removed", payload: unknown, isLive: boolean) => void;

    /** What the reader may see of a message, applied to every row as it is written. Required, so a holder wired without the people blocked does not compile. */
    mask: MessageMask;

    /** How a missed live change is noticed and repaired, read from the settings each time. */
    revRules?: () => { reorderMs: number, repairWaitMs: number, staleMs: number };

    /** Told of each message heard arriving live and each live edit, delete or hide as it is applied, for the rows' motion. Required, so a store wired without the record does not compile rather than losing every motion. */
    motion: Pick<MessageMotion, "arrived" | "changed">;

    /**
     * Told what each page says of typing: every message it holds now, and who the platform says is
     * typing on a page that reaches the newest. A live message is told by the live router instead,
     * after the arrival is recorded, since it can be the typist's own send.
     */
    typing?: Pick<Presence, "heldThrough" | "stated">;

    /** Runs a wait and answers its cancel, so a test can say when; a timer by default. */
    schedule?: (run: () => void, ms: number) => () => void;

    /** The time now in milliseconds; Date.now by default. */
    now?: () => number;

    /** Told of each gap, a revision skipped and not filled within the reorder wait. */
    onGap?: (channelId: string) => void;

    /**
     * Told the revision a room is at once a pass caught it up or a page replaced it, and whether it
     * moved: its open thread may miss a reply, which moves the revision and is in none of the room's pages.
     */
    onCaughtUp?: (channelId: string, rev: number | null, isMoved: boolean) => void;
};

/** The timelines a shell holds. */
export type Timelines = {
    /** The timeline of a channel, created empty on first ask. */
    state: (channelId: string) => TimelineState;

    /** Fetches the first page and applies anything that arrived live while it was in flight. */
    loadNewest: (channelId: string) => Promise<void>;

    /** Fetches the page before the oldest message held, the window's while one is open. */
    loadOlder: (channelId: string) => Promise<void>;

    /**
     * Holds a window around a message far back, read both ways from it at once, in place of any
     * window held. Answers "missing", keeping nothing, when the conversation has no such message;
     * "stop" when a fetch failed or a newer open, a close or a leave overtook it. A window that
     * already reaches the live timeline joins it at once. With isNextTaken, a message no longer
     * there opens the window at the first row after it instead, "missing" only when none is.
     */
    openWindow: (channelId: string, messageId: number, isNextTaken?: boolean) => Promise<WindowCheck>;

    /** Fetches the page after the window's newest message; once a page reaches the live timeline the window joins it. */
    loadNewer: (channelId: string) => Promise<void>;

    /** Lets the window go, so the live timeline is drawn again; a page on its way for it lands nothing. */
    closeWindow: (channelId: string) => void;

    /** Ends an open of a window still on its way, leaving what is drawn as it is: whoever asked for it no longer wants it. */
    stopOpening: (channelId: string) => void;

    /** The window held for a channel, or null. */
    windowOf: (channelId: string) => FeedWindow | null;

    /** How many times a window was opened or closed for a channel, never moved by a join, so a feed drawn for it is keyed by it. */
    windowCount: (channelId: string) => number;

    /** Every copy of a message held for a channel: the live timeline's, then the window's. */
    copies: (channelId: string, messageId: number) => TimelineMessage[];

    /**
     * The channel's live topic was joined: pages forward from what is verified until caught up. A
     * join after a drop says the room is behind until then.
     */
    onJoined: (channelId: string, isAfterDrop?: boolean) => Promise<void>;

    /** Catches the channel up from its newest page, just read again, and reads again a stretch opened far back, which no newest page reaches. */
    reread: (channelId: string) => Promise<void>;

    /**
     * Takes the revision a live event on the channel's topic carries, whatever its name, before any
     * holder reads the event: a hole that stays open is repaired. An event with none moves nothing.
     */
    advance: (channelId: string, payload: unknown) => void;

    /** A live event on the channel's topic. */
    applyEvent: (channelId: string, event: string, payload: unknown) => void;

    /**
     * A message of the room on screen was named outside its topic, as the person's own signals and a
     * save's answer name the newest. One the room does not hold within the reorder wait is a lost
     * change, repaired as a skipped revision is, though no later event shows the hole.
     */
    noteNamed: (channelId: string, messageId: number) => void;

    /** The revision each room with a timeline has applied, read as a sidebar read is asked. */
    revsHeld: () => Map<string, number | null>;

    /**
     * A sidebar row's revision, against what its timeline held when the read was asked: the room on
     * screen is repaired when it moved, a room held but not on screen is marked stale, and a room
     * with no timeline is never read. One below what was held means the room's history started
     * again, and its next read reloads the newest page.
     */
    noteSidebar: (channelId: string, rev: number, heldAtAsk: number | null, isOpen: boolean) => void;

    revisions: MessageRevisions;

    /** The revision a group of a message is held at, 0 when none is; it only rises. */
    heldRev: (messageId: number, group: FieldGroup) => number;

    /** Puts one message in place by id, a person's own confirmed send for one. */
    upsert: (channelId: string, message: TimelineMessage) => void;

    /**
     * Records a message's reactions as they now stand after a live change, held or not, so a page
     * read before the change does not take it back.
     */
    recordReactions: (messageId: number, reactions: Reaction[]) => void;
    /** A local answer has no revision. The room event orders the same mark against pages and other events. */
    recordHelped: (messageId: number, helped: boolean, rev?: number) => boolean;

    /** Puts the reader's own marks on a thread's root, on every copy here and over any page read before them. */
    markThread: (channelId: string, rootId: number, marks: Pick<TimelineMessage, "thread_following" | "thread_unread">) => void;

    /** The root whose thread is open on screen, which every page shows read while it stays open; null once none is. */
    keepThreadRead: (rootId: number | null) => void;

    /**
     * Mark unread moved the person's place back: a loaded timeline's line stands above the first
     * unread, its position is the one given, and the mark is recorded. Given the count, it is the
     * platform's answer to a mark, which records again only where it moved the line. A room with
     * no loaded timeline is left to its own page. Answers what puts the line back as it stood, for
     * a refused mark.
     */
    markUnread: (channelId: string, firstUnreadId: number, cursor: number, unreadCount?: number, through?: number | null) => () => void;

    /**
     * The people blocked lost these aliases, whose withheld rows only a read gives back. A row read
     * before now and withheld for one of them is read again by its room's next caught-up pass, so
     * the room on screen gets them back from the resync the unblock starts, and a room not on screen
     * from its next open.
     */
    release: (aliases: readonly string[]) => void;

    /** The channel is no longer open: its catch-up stops and any answer on its way is dropped. */
    leave: (channelId: string) => void;

    /**
     * Lets go of a channel and drops what is held of it, for a room read with no live topic, whose
     * page nothing keeps current. Its next ask starts empty, and an answer on its way still lands nothing.
     */
    forget: (channelId: string) => void;

    /** The session ended: every channel is let go. */
    stop: () => void;
};

/** Whether a live event is a reaction, which carries no revision and is ordered by when it arrived. */
function isReactionEvent(event: string): event is "reaction.added" | "reaction.removed" {
    return event === "reaction.added" || event === "reaction.removed";
}

/** Whether a live payload carries the message id every event is keyed by. */
function hasId(payload: unknown): payload is { id: number } {
    return !!payload && typeof payload === "object" && typeof (payload as { id: unknown }).id === "number";
}

/**
 * Finds where a message id is, or would go, in a list ordered by id.
 *
 * @returns The index of the id, or of the first message with a greater id.
 */
function positionOf(messages: readonly TimelineMessage[], id: number): number {
    let low = 0;
    let high = messages.length;

    while (low < high) {
        const middle = (low + high) >>> 1;
        if (messages[middle].id < id) {
            low = middle + 1;
        }
        else {
            high = middle;
        }
    }

    return low;
}

/**
 * A held list as the read tracker judges a row after a jump, a conversation's and a thread's alike.
 *
 * @param messages The messages held, ordered by id.
 * @param hasMore Whether older ones are not held.
 * @param readTo The stored position, or null where there is none.
 * @param personAliasGuid The reader, whose own messages are no news.
 * @param isToNewest Whether the list reaches the newest message, which a window far back does not.
 *
 * @returns The rows held.
 */
export function heldRows(messages: readonly TimelineMessage[], hasMore: boolean, readTo: number | null, personAliasGuid: string, isToNewest = true): HeldRows {
    return {
        from: hasMore ? messages[0]?.id ?? 0 : 0,
        newest: isToNewest ? messages[messages.length - 1]?.id ?? null : null,
        readTo: readTo ?? 0,
        nextNews: id => nextNewsIn(messages, id, personAliasGuid)
    };
}

/** The first message past an id that is news to the reader, in a list ordered by id, or null. */
function nextNewsIn(messages: readonly TimelineMessage[], id: number, personAliasGuid: string): number | null {
    for (let index = positionOf(messages, id + 1); index < messages.length; index++) {
        if (isNews(messages[index], personAliasGuid)) {
            return messages[index].id;
        }
    }

    return null;
}

/**
 * Whether a failed fetch is worth trying again. A refusal of access, or of a sign-in the call path
 * already tried to renew, will not change by waiting; anything else (an unreachable platform, an
 * overloaded one, a limit) may. Read through the same classifier the rest of the client uses, so
 * the decision follows the error the shell actually throws.
 */
function isTransient(error: unknown): boolean {
    const severity = classifyPlatformError(error).severity;
    return severity !== "permission" && severity !== "session";
}

/**
 * Whether a failed read may be the connection's, which the connection owner tries again on its one
 * clock while its state shows: a catch-up stops behind then rather than run a retry clock of its
 * own, and recovery's join takes it up again.
 */
function isConnectionFailure(error: unknown): boolean {
    return isConnectionCause(classifyPlatformError(error));
}

/** What the timelines keep for a channel beyond what the screen draws. */
type ChannelSync = {
    /** Bumped whenever what is held is replaced or the channel is left, so a late answer is dropped. */
    epoch: number;

    /** The catch-up run that owns the channel; a newer run, a leave or a stop takes it over. */
    runToken: number;

    /** The catch-up in progress, which a request made while it runs extends by one more pass. */
    running: Promise<void> | null;
    isRerunAsked: boolean;

    /**
     * Whether a join has been caught up on what is held: the next one is a rejoin and reads the
     * held run again. Only a newest page that replaced what was held clears it, since only then is
     * there nothing held to read again.
     */
    hasJoined: boolean;

    /** Whether a newest page is being read; a join confirmed meanwhile is caught up after it. */
    isLoading: boolean;
    isJoinPending: boolean;

    /**
     * The older page on its way: the message it is read before and the epoch it was asked in, so
     * a second ask for the same page, the button's and the top of the feed's, ends with it.
     */
    olderLoad: { beforeId: number, epoch: number, done: Promise<void> } | null;

    /**
     * The revisions seen above the one applied, which a hole keeps from being applied, each with
     * when it arrived on the counter pages are read by, so a reload forgets only what came before it.
     */
    above: Map<number, number>;

    /** The highest revision the platform has named for the room, by an event or a sidebar row. */
    known: number | null;

    /**
     * The newest message of the room named outside its topic, and when on the counter pages are read
     * by, until a pass asked after it is done; null for none.
     */
    named: { id: number, at: number } | null;

    /** When the room was last confirmed current: a page, or an event applied in order. */
    confirmedAt: number;

    /** The reorder wait and the repair's random wait, each cancelled by a leave or a stop. */
    cancelReorder: (() => void) | null;
    cancelRepair: (() => void) | null;

    /** The lowest revision missing when the reorder wait started, so a hole opened later gets a whole wait. */
    reorderHole: number | null;

    /** Whether the next catch-up reads the held run again whatever the revision says: a repair or a reopen. */
    isRereadDue: boolean;

    /**
     * The rows the last reread left out, held further back than its bound: those up to this id not
     * read since. The reread counts the room current for all it holds, so they are read again too.
     */
    unread: { through: number, before: number } | null;

    /** Whether the next newest page replaces what is held: the revision went backwards. */
    isReloadDue: boolean;

    /**
     * Whether the next catch-up reads the newest page first: the room ran past the catch-up bound
     * or went unconfirmed too long. The page is merged with what is held when it joins it, as any
     * newest page is, so the reader keeps their place.
     */
    isNewestDue: boolean;
};

/** What the timelines keep for a channel's window beyond what the screen draws. */
type WindowSync = {
    /** Bumped when the window is replaced, joined or let go, so a page on its way lands nothing. */
    epoch: number;

    /** Bumped by every open, close and leave, so only the newest open is held. */
    openTurn: number;

    /** When the page that last set each row was read, on the counter every page and live change is read by. */
    readAt: Map<number, number>;

    /** The older and newer pages on their way, each with the message it pages from, so a second ask ends with the first. */
    olderLoad: { fromId: number, epoch: number, done: Promise<void> } | null;
    newerLoad: { fromId: number, epoch: number, done: Promise<void> } | null;
};

/** A page as fetched: the live counter and the clock when it was asked, and the revision then held. */
type Fetched = { page: HistoryPage, readAt: number, askedAt: number, heldRev: number | null };

/**
 * Creates the timelines.
 *
 * @param dependencies What the timelines reach outside themselves.
 *
 * @returns The timelines.
 */
export function createTimelines(dependencies: TimelineDependencies): Timelines {
    const states = new Map<string, TimelineState>();

    // Each mark unread and each undo of one takes the next turn, across every room.
    let markTurn = 0;

    const syncs = new Map<string, ChannelSync>();
    const held = new Map<string, Array<{ event: string, payload: unknown, heldAt: number }>>();
    const sleep = dependencies.sleep ?? ((ms: number): Promise<void> => new Promise(resolve => setTimeout(resolve, ms)));
    const random = dependencies.random ?? ((): number => Math.random());
    const mask = dependencies.mask;
    const schedule = dependencies.schedule ?? ((run: () => void, ms: number): (() => void) => {
        const handle = setTimeout(run, ms);
        return () => clearTimeout(handle);
    });
    const now = dependencies.now ?? Date.now;
    const rules = (): { reorderMs: number, repairWaitMs: number, staleMs: number } => dependencies.revRules?.() ?? defaultRevRules;

    // One counter for every page read and every live change, across channels, so each can be told
    // apart in time: a page read before a change, or before another page, must not undo it.
    const revisions = new MessageRevisions(dependencies.motion);
    const { ledger } = revisions;
    let isStopped = false;

    // What no revision orders: a reaction and the reader's own thread marks, by arrival, so a page
    // read before one that lands after it gets it laid over it rather than undoing it. Each field
    // has its own time, so a new reaction never makes an old mark look newer than a page.
    const liveChanges = new Map<number, Map<string, { at: number, value: unknown }>>();

    // When the page that last set each message was read on the client's own clock: an older page
    // does not overwrite what no revision orders, and an unblock knows which rows predate it.
    const arrivedAt = new WeakMap<TimelineMessage, number>();
    const pageReadAt = new Map<number, number>();

    // When each alias was let go, on the same clock a page's read is taken from, so a row withheld
    // for one of them is known to be out of date by when it was read rather than by where it sits.
    const released = new Map<string, number>();

    // The root whose thread the reader has open. Its read position is saved only when the thread
    // closes, so until then any page, read before or after it opened, still says unread.
    let openThreadRootId: number | null = null;

    // The window each channel holds, reactive so a feed draws it as it changes, and how many times
    // one was opened or closed, which a feed is keyed by so an open or a close draws it afresh.
    const windows = reactive(new Map<string, FeedWindow>()) as Map<string, FeedWindow>;
    const windowTurns = reactive(new Map<string, number>()) as Map<string, number>;

    // Each window's own epoch, apart from the channel's: a catch-up that replaces the live timeline
    // bumps the channel's, and must not drop a window's page on its way. The open turn ends an
    // open overtaken by another, a close or a leave. Each window's rows are ordered against its
    // own pages by when they were read, never touching the live timeline's record of that.
    const windowSyncs = new Map<string, WindowSync>();

    /** Records a change no revision orders to a message, whether or not it is held yet. */
    function recordLive(id: number, fields: Partial<TimelineMessage>): void {
        const changes = liveChanges.get(id) ?? new Map<string, { at: number, value: unknown }>();
        const at = ++revisions.sequence;
        for (const [key, value] of Object.entries(fields)) {
            changes.set(key, { at, value });
        }
        liveChanges.set(id, changes);
    }

    /** The timeline of a channel, created empty on first ask. */
    function state(channelId: string): TimelineState {
        let timeline = states.get(channelId);

        if (!timeline) {
            timeline = reactive<TimelineState>({ messages: [], isLoaded: false, loadError: null, pagesRead: 0, hasMore: false, readCursor: null, unreadCount: 0, firstUnreadId: null, isBehind: false, verifiedThrough: null, rev: null, unreadMark: null }) as TimelineState;
            states.set(channelId, timeline);
        }

        return timeline;
    }

    /** What the timelines keep for a channel, created on first ask. */
    function sync(channelId: string): ChannelSync {
        let channelSync = syncs.get(channelId);

        if (!channelSync) {
            channelSync = {
                epoch: 0, runToken: 0, running: null, isRerunAsked: false, hasJoined: false, isLoading: false, isJoinPending: false, olderLoad: null,
                above: new Map(), known: null, named: null, confirmedAt: 0, cancelReorder: null, reorderHole: null, cancelRepair: null, isRereadDue: false, unread: null, isReloadDue: false, isNewestDue: false
            };
            syncs.set(channelId, channelSync);
        }

        return channelSync;
    }

    /**
     * Puts one message in place by id, masked as the people blocked now stand. The mask reads what
     * is combined, so a field the newer copy does not carry, kept from what is held, is masked too.
     */
    function upsert(channelId: string, message: TimelineMessage, fromPage = false): void {
        revisions.indexQuote(channelId, message);
        const held = putIn(state(channelId).messages, message);
        if (!fromPage) {
            arrivedAt.set(held, ++revisions.sequence);
        }

        // Every way a message comes in passes here, so whichever copy of a send lands first is
        // the one the sender hears of.
        if (message.client_key) {
            dependencies.onLanded?.(message);
        }
    }

    /** Puts one message in place by id in a list ordered by id, masked as the people blocked now stand. */
    function putIn(messages: TimelineMessage[], message: TimelineMessage): TimelineMessage {
        const index = positionOf(messages, message.id);

        if (index < messages.length && messages[index].id === message.id) {
            messages[index] = holdMessage(messages[index], message, mask);
        }
        else {
            messages.splice(index, 0, holdMessage(undefined, message, mask));
        }
        return messages[index];
    }

    /**
     * Merges a page read when the counter stood at readAt. A message a newer page already set is
     * left as that page set it. Each group a live change moved above the page's revision keeps the
     * change, so neither an edit, a delete nor a hide is undone by a page read before it, and a
     * reaction or a thread mark that arrived after the read is laid over it. A deleted, hidden or
     * removed message never carries its body.
     */
    function mergePage(channelId: string, page: HistoryPage, readAt: number, askedAt: number): void {
        // in the same pass as the typists it names, so a view draws the read and its typist as one change
        state(channelId).pagesRead++;
        for (const incoming of rowsOf(channelId, page, readAt, pageReadAt, id => !!find(channelId, id))) {
            upsert(channelId, incoming, true);
            dependencies.typing?.heldThrough(channelId, incoming.parent_id ?? null, incoming.person_alias_guid, incoming.id);
        }
        // read in the same statement as the page, so a typist its messages overtook is left out
        if (page.typing !== undefined) {
            dependencies.typing?.stated(channelId, null, page.typing, askedAt);
        }
    }

    /**
     * A page's rows as they are to be held in one list, the live timeline or a window, by the rules
     * mergePage states: a row a newer page already set in that list is left out, and every live
     * change newer than the page is laid over it.
     *
     * @param readAtOf When the page that last set each row of that list was read, moved here.
     * @param isHeld Whether that list holds a row.
     */
    function rowsOf(channelId: string, page: HistoryPage, readAt: number, readAtOf: Map<number, number>, isHeld: (id: number) => boolean): TimelineMessage[] {
        const rev = revOf(page);
        const rows: TimelineMessage[] = [];
        for (const message of page.messages) {
            if ((readAtOf.get(message.id) ?? 0) > readAt && isHeld(message.id)) {
                continue;
            }
            readAtOf.set(message.id, readAt);

            let incoming = revisions.read(channelId, message, rev, readAt);
            const newer = [...liveChanges.get(message.id) ?? []].filter(([, change]) => change.at > readAt);
            if (newer.length > 0) {
                incoming = { ...incoming, ...Object.fromEntries(newer.map(([key, change]) => [key, change.value])) };
                // each copy its own chips, so a later change to this one moves no record
                incoming.reactions = incoming.reactions?.map(reaction => ({ ...reaction }));
            }
            if (incoming.id === openThreadRootId && incoming.thread_unread === true) {
                incoming = { ...incoming, thread_unread: false };
            }

            rows.push(incoming);
        }

        return rows;
    }

    /** The message the live timeline holds with this id, if any. */
    function find(channelId: string, id: number): TimelineMessage | undefined {
        return findIn(state(channelId).messages, id);
    }

    /** The message with this id in a list ordered by id, if any. */
    function findIn(messages: TimelineMessage[], id: number): TimelineMessage | undefined {
        const index = positionOf(messages, id);

        return index < messages.length && messages[index].id === id ? messages[index] : undefined;
    }

    /**
     * Every copy of a message held for a channel: the live timeline's, then the window's. Each
     * list keeps its own, so one is never drawn twice nor skipped where the two meet, and a change
     * reaches every copy.
     */
    function copies(channelId: string, id: number): TimelineMessage[] {
        const window = windows.get(channelId);
        return [find(channelId, id), window ? findIn(window.messages, id) : undefined].filter((copy): copy is TimelineMessage => !!copy);
    }

    /** The newest and oldest id of a page, whichever order it came in. */
    function bounds(page: HistoryPage): { oldest: number, newest: number } | null {
        if (page.messages.length === 0) {
            return null;
        }

        const pageIds = page.messages.map(m => m.id);
        return { oldest: Math.min(...pageIds), newest: Math.max(...pageIds) };
    }

    /**
     * Records a thread's live counts against its root, held or not, so a page read before them
     * does not take them back. The threads record the marks the counts decide, by rules only they know.
     */
    function applyThreadCounts(channelId: string, update: ThreadUpdatedEvent, rev: number | null): void {
        const fields = countsOf(update);
        const newer = takeChange(ledger, update.root_id, "thread", rev, fields, ++revisions.sequence);
        if (!newer) {
            return;
        }

        for (const copy of copies(channelId, update.root_id)) {
            Object.assign(copy, fields, newer);
            // the repliers are faces, so this write is masked as every other one is, whenever the event arrived
            maskHeld([copy], mask);
        }
    }

    /**
     * Applies one live event to a loaded timeline. A live event never moves where catch-up resumes.
     * One held while the first page was read is applied as part of that page, so it is told to no
     * row as something that happened: the rows it lands in are drawn with it.
     */
    function apply(channelId: string, event: string, payload: unknown, isLive: boolean): void {
        if (isReactionEvent(event)) {
            dependencies.applyReaction?.(channelId, event, payload, isLive);
            return;
        }
        const rev = revOf(payload);
        if (event === "thread.updated") {
            if (payload && typeof (payload as Partial<ThreadUpdatedEvent>).root_id === "number") {
                applyThreadCounts(channelId, payload as ThreadUpdatedEvent, rev);
            }
            return;
        }
        if (!hasId(payload)) {
            return;
        }

        if (event === "message.created") {
            const created = payload as MessageCreatedEvent;
            // a copy a page already read at or past this revision holds is newer than this one
            const isRepeat = rev !== null && !!find(channelId, created.id) && heldRevision(ledger, created.id, "message") >= rev;
            if (isTimelineMessage(created) && !isRepeat) {
                // The live copy names its sender; one from a platform that does not takes the
                // name and photo from the sender's newest message already held.
                const messages = state(channelId).messages;
                let sender: Pick<TimelineMessage, "sender_nick_name" | "sender_last_name" | "sender_avatar_url" | "sender_listed" | "sender_is_inactive"> | undefined
                    = created.sender_nick_name !== undefined ? created : undefined;
                for (let i = messages.length - 1; i >= 0 && !sender; i--) {
                    if (messages[i].person_alias_guid === created.person_alias_guid && messages[i].sender_nick_name !== undefined) {
                        sender = messages[i];
                    }
                }

                // Every field the payload carries is kept, not a list of the ones known today, so
                // whatever the platform adds to a message later reaches the row unchanged. A change
                // that arrived before it, above its revision, is laid over it.
                upsert(channelId, layNewer(ledger, {
                    ...created,
                    sender_nick_name: sender?.sender_nick_name,
                    sender_last_name: sender?.sender_last_name,
                    sender_avatar_url: sender?.sender_avatar_url,
                    sender_listed: sender?.sender_listed,
                    sender_is_inactive: sender?.sender_is_inactive
                } as TimelineMessage, rev));
                if (isLive) {
                    dependencies.motion.arrived(created, quoteKey(channelId));
                }
            }
        }
    }

    /** Whether a message a page brought is news, by the page's own word on whose it is, as the platform counts it. */
    function isPageNews(message: TimelineMessage): boolean {
        return isNews(message, "");
    }

    /**
     * Takes a message deleted since the newest page was read out of what that page counted
     * unread, so the New line's strip never counts one nobody can read. A hundred is the most the
     * platform counts and stands for more, so it stays.
     */
    function uncount(channelId: string, id: number): void {
        const timeline = states.get(channelId);
        const first = timeline?.firstUnreadId ?? null;
        if (!timeline || first === null || id < first || id > (timeline.unreadThrough ?? 0)) {
            return;
        }

        if (timeline.unreadCount < 100) {
            timeline.unreadCount = Math.max(0, timeline.unreadCount - 1);
        }
        if (timeline.unreadCount === 0) {
            timeline.firstUnreadId = null;
        }
        else if (id === first) {
            timeline.firstUnreadId = nextNewsIn(timeline.messages, id, "") ?? first;
        }
    }

    revisions.register(dependencies.mask, (channelId, id, update) => {
        if (!states.has(channelId) && !windows.has(channelId)) {
            return;
        }
        const held = copies(channelId, id);
        const wasNews = held.length > 0 && isPageNews(held[0]);
        for (const message of held) {
            update(message, true);
        }
        // one a moderator hides keeps its row and can come back, so only a deleted one is taken out
        if (wasNews && held[0].deleted_at) {
            uncount(channelId, id);
        }
    },
    (channelId, isRefused) => isRefused && forget(channelId),
    added => {
        // a person blocked again is withheld by the set from here on, so nothing is read for them
        for (const alias of added) {
            released.delete(alias.toLowerCase());
        }
        for (const timeline of states.values()) {
            maskHeld(timeline.messages, mask);
        }
        for (const window of windows.values()) {
            maskHeld(window.messages, mask);
        }
    });

    /**
     * Takes a newest page read when the live counter stood at readAt. When it joins what is held
     * (it reaches back to what was verified, or it is the whole channel) it is merged; when it
     * does not, it replaces what is held in one step, so the screen is never empty in between and
     * no gap is left in the middle. Messages above the page, a live copy or the person's own send
     * that landed after it was read, stay. A reload, for a history that started again, replaces what
     * is held whether it joins or not. A page that replaces what is held is where the room's revision
     * is counted from.
     */
    function takeNewest(channelId: string, page: HistoryPage, readAt: number, askedAt: number, isReload: boolean = false): boolean {
        const timeline = state(channelId);
        const channelSync = sync(channelId);
        const range = bounds(page);
        const verified = timeline.verifiedThrough;
        const isJoined = !isReload && verified !== null && (!page.has_more || (range !== null && range.oldest <= verified));
        // a newest page is in hand, which is what a room far behind was waiting for
        channelSync.isNewestDue = false;

        if (isJoined) {
            mergePage(channelId, page, readAt, askedAt);
        }
        else {
            // IDs can commit out of order. Keep arrivals inside the page too, but never
            // bridge the gap to an older run. mergePage combines matching rows by id.
            const listed = new Set(page.messages.map(message => message.id));
            const keep = timeline.messages.filter(row => !range || row.id > range.newest || listed.has(row.id)
                || (row.id >= range.oldest && (arrivedAt.get(row) ?? 0) > readAt));
            timeline.messages.splice(0, timeline.messages.length, ...keep);
            mergePage(channelId, page, readAt, askedAt);
            channelSync.epoch++;
            timeline.verifiedThrough = null;
            countFrom(channelId, revOf(page), isReload ? readAt : null);
            dependencies.onCaughtUp?.(channelId, timeline.rev, true);
        }

        timeline.verifiedThrough = Math.max(timeline.verifiedThrough ?? 0, range?.newest ?? 0);
        timeline.hasMore = page.has_more;
        timeline.readCursor = page.read_cursor;
        timeline.unreadCount = page.unread_count;
        timeline.unreadThrough = range?.newest ?? 0;
        timeline.firstUnreadId = page.first_unread_id ?? null;
        timeline.isLoaded = true;
        return !isJoined;
    }

    /**
     * Fetches a page for the channel, refusing to hand back an answer that arrived after what is
     * held was replaced or the channel was left: the answer belongs to a timeline that is gone.
     */
    async function fetchCurrent(channelId: string, options: { limit: number, beforeId?: number, afterId?: number }): Promise<Fetched | null> {
        const epoch = sync(channelId).epoch;
        const readAt = ++revisions.sequence;
        // the clock as it is asked, before the request goes, so a typing signal heard while it is
        // out is known to be newer than the answer
        const askedAt = Date.now();
        // what was applied when asked, so a page is called backwards only against that, not against
        // live changes that arrived while it was out
        const heldRev = state(channelId).rev;
        try {
            const page = await dependencies.fetchPage(channelId, options);
            return sync(channelId).epoch === epoch ? { page, readAt, askedAt, heldRev } : null;
        }
        catch (error) {
            // The opener handles first reads. A refusal on recovery belongs only to this visit.
            if (sync(channelId).epoch !== epoch) {
                return null;
            }
            if (dependencies.onReadLost && state(channelId).isLoaded && classifyPlatformError(error).code === "authz.not_readable") {
                dependencies.onReadLost(channelId);
                return null;
            }
            throw error;
        }
    }

    /**
     * After a failed page, waits the backoff before the next, unless the failure may be the
     * connection while the whole chat's state shows: then the owner's one clock tries, and
     * recovery's join takes the walk up again. A lone slow query with chat reached shows no state
     * and runs no recovery, so the walk keeps its own backoff. Answers whether to read on.
     */
    async function waitToRetry(error: unknown, attempt: number): Promise<boolean> {
        const isDown = (): boolean => isConnectionFailure(error) && (dependencies.isConnectionDown?.() ?? false);
        if (isDown()) {
            return false;
        }
        const delay = dependencies.retryDelay?.() ?? defaultRetryDelay;
        await sleep(computeBackoff(attempt, delay.baseMs, delay.capMs, random));
        return !isDown();
    }

    /**
     * One pass of catch-up: page forward until nothing newer is left. A repair, a reopen, and a
     * rejoin whose room moved start from the oldest held message, at most a bound's worth back, so
     * an edit, a delete or a hide made while the socket was down, and a message committed late under
     * a lower id, are read again; once that read is done, the room holds every change up to the
     * revision its first page was read at. A rejoin of the room on screen with nothing missed reads
     * forward first and reads the held run again only when that page's revision says the room moved
     * meanwhile: a Realtime restart rejoins every viewer at once, and most rooms have not moved. Past
     * the bound, or when the revision went backwards, the channel is reloaded at its newest page and
     * paging goes on from there. Once caught up it reads again the older rows that are out of date. A
     * failed page is tried again with growing, randomised waits while this run still owns the
     * channel; meanwhile the channel says it is behind. A failure that may be the connection while
     * the whole chat's state shows stops the pass behind instead, since the connection owner tries
     * again on its one clock and its recovery joins the room again.
     */
    async function catchUpPass(channelId: string, token: number): Promise<void> {
        const timeline = state(channelId);
        const channelSync = sync(channelId);
        const { page: pageSize, max } = dependencies.catchUp?.() ?? defaultCatchUp;
        const isOwner = (): boolean => channelSync.runToken === token;
        const isFirst = !channelSync.hasJoined;
        channelSync.hasJoined = true;

        // a room whose revision is unknown, or has a hole, cannot say it has not moved
        const isRevisionSilent = timeline.rev === null || channelSync.above.size > 0;
        let repairWindow = channelSync.isRereadDue && windows.has(channelId);
        let isReread = channelSync.isRereadDue || (!isFirst && isRevisionSilent);
        // a first join and a rejoin with nothing missed read forward first, and read the held run
        // again only when that page says the room moved since what was applied
        let isForwardFirst = !isReread;
        let isNewestFirst = channelSync.isNewestDue;
        channelSync.isRereadDue = false;
        channelSync.isNewestDue = false;

        const verified = timeline.verifiedThrough ?? 0;
        const settled = timeline.messages.filter(m => m.id <= verified);
        const rereadFrom = settled.length > 0 ? settled[Math.max(0, settled.length - max)].id - 1 : verified;
        let afterId = isReread ? rereadFrom : verified;
        let fetched = 0;
        let attempt = 0;
        // the lowest revision a page of the reread was read at, which the whole reread holds
        let rereadRev: number | null = null;
        const startedAt = ++revisions.sequence;

        while (isOwner()) {
            const isPastBound = fetched >= max || channelSync.isReloadDue || isNewestFirst;
            let answer: Fetched | null;
            try {
                answer = await fetchCurrent(channelId, isPastBound ? { limit: dependencies.limits().history_page_size } : { limit: pageSize, afterId });
                // The first page bounds the revision this repair can claim. Read the
                // detached rows after that snapshot, under the same retry and leave rules.
                if (answer && repairWindow && isOwner()) {
                    const epoch = channelSync.epoch;
                    await rereadWindow(channelId, true);
                    repairWindow = false;
                    if (epoch !== channelSync.epoch) {
                        answer = null;
                    }
                }
            }
            catch (error) {
                // a run that no longer owns the channel goes quietly; a refusal that waiting cannot
                // change goes to whoever asked, which tells the person
                if (!isOwner()) {
                    return;
                }
                if (!isTransient(error)) {
                    timeline.isBehind = false;
                    throw error;
                }
                timeline.isBehind = true;
                if (!await waitToRetry(error, attempt++)) {
                    return;
                }
                continue;
            }

            // The channel was replaced while this page was on its way: start again from what is
            // verified now rather than merge a page that no longer joins anything.
            if (!answer) {
                afterId = timeline.verifiedThrough ?? 0;
                continue;
            }
            if (!isOwner()) {
                return;
            }
            attempt = 0;

            if (isPastBound) {
                // Paging through more than this would keep the person waiting for history they
                // will mostly scroll past, so the channel opens fresh at its newest instead, and
                // only once the fresh page is in hand. A newest page asked first because the room is
                // far behind, when it joins what is held, is merged and the held run read again
                // behind it, so the reader keeps their place and the room still holds every change
                // up to what the reread was read at.
                const isReplaced = takeNewest(channelId, answer.page, answer.readAt, answer.askedAt, channelSync.isReloadDue);
                if (isReplaced) {
                    isReread = false;
                }
                afterId = !isReplaced && isNewestFirst && isReread ? rereadFrom : timeline.verifiedThrough ?? 0;
                isNewestFirst = false;
                fetched = 0;
                continue;
            }

            const rev = revOf(answer.page);
            if (rev !== null && answer.heldRev !== null && rev < answer.heldRev) {
                // the room's history started again: what is held is counted against numbers that
                // no longer mean anything, so the room is reloaded rather than merged
                channelSync.isReloadDue = true;
                continue;
            }
            if (isForwardFirst) {
                isForwardFirst = false;
                // A first join reads past its first page what was sent while the subscription came
                // up, so an edit made then is caught here rather than left for the live path to find
                // as a loss. A first join with no revision to compare reads forward only, as before.
                const isMoved = rev === null || answer.heldRev === null ? !isFirst : rev !== answer.heldRev;
                if (isMoved) {
                    isReread = true;
                    mergePage(channelId, answer.page, answer.readAt, answer.askedAt);
                    afterId = rereadFrom;
                    continue;
                }
            }
            if (isReread && rev !== null) {
                rereadRev = Math.min(rereadRev ?? rev, rev);
            }

            mergePage(channelId, answer.page, answer.readAt, answer.askedAt);
            const range = bounds(answer.page);
            if (range && afterId <= (timeline.verifiedThrough ?? 0)) {
                timeline.verifiedThrough = Math.max(timeline.verifiedThrough ?? 0, range.newest);
            }
            fetched += answer.page.messages.filter(m => m.id > verified).length;

            if (!answer.page.has_more || !range) {
                timeline.isBehind = false;
                caughtUp(channelId, isReread ? rereadRev : null, startedAt);
                dependencies.onCaughtUp?.(channelId, timeline.rev, isReread);
                if (isReread && rereadRev !== null) {
                    channelSync.unread = { through: rereadFrom, before: startedAt };
                }
                dependencies.onNewest?.(channelId);
                // inside the pass, so the run owns it and a join confirmed meanwhile gets a pass after it
                await rereadOlder(channelId, isOwner);
                return;
            }
            afterId = range.newest;
        }
    }

    /**
     * Where a room's revision is counted from: a page that replaced what is held. A reload forgets
     * the revisions seen before it was asked, which may belong to a history that started again, and
     * keeps those that arrived while it was out; any other page keeps every event above it.
     *
     * @param forgetBefore For a reload, when it was asked on the counter; null for any other page.
     */
    function countFrom(channelId: string, rev: number | null, forgetBefore: number | null): void {
        const timeline = state(channelId);
        const channelSync = sync(channelId);
        channelSync.isReloadDue = false;
        channelSync.isRereadDue = false;
        if (rev === null) {
            return;
        }
        if (forgetBefore !== null) {
            for (const [seen, arrivedAt] of [...channelSync.above]) {
                if (arrivedAt < forgetBefore) {
                    channelSync.above.delete(seen);
                }
            }
            channelSync.known = Math.max(rev, ...channelSync.above.keys());
        }
        timeline.rev = rev;
        channelSync.confirmedAt = now();
        settleRevisions(channelId);
    }

    /**
     * A catch-up pass reached the newest message. One that read the whole held run again holds every
     * change up to the revision its pages were read at. A message named before the pass was asked is
     * held now or not on the timeline, so it is never asked for again.
     */
    function caughtUp(channelId: string, rereadRev: number | null, startedAt: number): void {
        const timeline = state(channelId);
        const channelSync = sync(channelId);
        channelSync.confirmedAt = now();
        if (channelSync.named && channelSync.named.at < startedAt) {
            channelSync.named = null;
        }
        if (rereadRev !== null) {
            timeline.rev = Math.max(timeline.rev ?? rereadRev, rereadRev);
        }
        if (timeline.rev !== null) {
            settleRevisions(channelId);
        }
    }

    /**
     * Whether the room lacks something it was told of: a revision under one it has seen, or a newer
     * message named outside its topic, whose own copy there was lost or is still on its way.
     */
    function isShort(channelId: string): boolean {
        const { above, named } = sync(channelId);
        const { messages } = state(channelId);
        return above.size > 0 || (named !== null && named.id > (messages[messages.length - 1]?.id ?? 0));
    }

    /**
     * Applies every revision seen in order above the one applied, and starts the reorder wait for a
     * hole still open: realtime may hand two changes over out of order, so a hole is a gap only once
     * it has stayed open that long.
     */
    function settleRevisions(channelId: string): void {
        const timeline = state(channelId);
        const channelSync = sync(channelId);
        let applied = timeline.rev ?? 0;
        for (const rev of [...channelSync.above.keys()]) {
            if (rev <= applied) {
                channelSync.above.delete(rev);
            }
        }
        while (channelSync.above.delete(applied + 1)) {
            applied++;
            channelSync.confirmedAt = now();
        }
        timeline.rev = applied;

        // each hole gets the whole wait: one that opens as an earlier one fills starts it again
        const hole = isShort(channelId) ? applied + 1 : null;
        if (hole !== channelSync.reorderHole) {
            channelSync.cancelReorder?.();
            channelSync.cancelReorder = null;
            channelSync.reorderHole = null;
        }
        if (hole !== null && !channelSync.cancelReorder && !isStopped) {
            channelSync.reorderHole = hole;
            channelSync.cancelReorder = schedule(() => {
                channelSync.cancelReorder = null;
                channelSync.reorderHole = null;
                if (isShort(channelId)) {
                    dependencies.onGap?.(channelId);
                    scheduleRepair(channelId);
                }
            }, rules().reorderMs);
        }
    }

    /**
     * Repairs the room once, after a random wait up to the setting's: every viewer of a room misses
     * the same lost change at once, and the wait spreads their reads. Gaps found meanwhile share it.
     */
    function scheduleRepair(channelId: string): void {
        const channelSync = sync(channelId);
        if (isStopped || channelSync.cancelRepair) {
            return;
        }
        channelSync.cancelRepair = schedule(() => {
            channelSync.cancelRepair = null;
            void repair(channelId);
        }, random() * rules().repairWaitMs);
    }

    /**
     * Whether the room's history started again, so what is held is replaced rather than merged: a
     * page or a sidebar row below what was applied when it was asked.
     *
     * @param pageRev The revision of a newest page in hand, if any, and what was applied when it was asked.
     */
    function isRestarted(channelId: string, pageRev: number | null = null, heldRev: number | null = null): boolean {
        return sync(channelId).isReloadDue || (pageRev !== null && heldRev !== null && pageRev < heldRev);
    }

    /**
     * Whether the room is far enough behind that its repair reads the newest page first: it moved
     * past the catch-up bound, or nothing has confirmed it for so long that paging through what
     * changed would cost more than starting at the newest.
     */
    function isFarBehind(channelId: string): boolean {
        const applied = state(channelId).rev;
        if (applied === null) {
            return false;
        }
        const channelSync = sync(channelId);
        const { max } = dependencies.catchUp?.() ?? defaultCatchUp;
        return (channelSync.known ?? applied) - applied > max || now() - channelSync.confirmedAt > rules().staleMs;
    }

    /**
     * Repairs a room that missed a change: the timeline reads its held run again by the catch-up it
     * already has, a room far behind its newest page first. A catch-up already going is the room's
     * read, so the repair waits for it and asks
     * for one only if the room is still behind after it. A leave, a stop or a replace meanwhile ends
     * the repair, since the room it was for is gone and a hole still open is found again. A refusal
     * is not told: the join, the hub and the next open each tell the person of a room they lost.
     */
    async function repair(channelId: string): Promise<void> {
        const timeline = state(channelId);
        const channelSync = sync(channelId);
        const epoch = channelSync.epoch;
        if (channelSync.running) {
            await channelSync.running.catch(() => undefined);
        }
        const isCurrent = timeline.rev !== null && !isShort(channelId) && (channelSync.known ?? 0) <= timeline.rev;
        if (isStopped || channelSync.epoch !== epoch || (isCurrent && !channelSync.isReloadDue)) {
            return;
        }
        channelSync.isNewestDue = isFarBehind(channelId);
        channelSync.isRereadDue = true;
        // the one await is the run's own, which a leave or a stop ends; a refusal, as above, is not told
        await requestCatchUp(channelId).catch(() => undefined);
    }

    /**
     * Runs catch-up for a channel, one run at a time: a request made while one runs asks it for one
     * more pass, so every confirmed join is caught up after it without two runs racing.
     */
    function requestCatchUp(channelId: string): Promise<void> {
        if (isStopped) {
            return Promise.resolve();
        }
        const channelSync = sync(channelId);
        channelSync.isRerunAsked = true;

        if (channelSync.running) {
            return channelSync.running;
        }

        const token = ++channelSync.runToken;
        const run = (async (): Promise<void> => {
            try {
                while (channelSync.isRerunAsked && channelSync.runToken === token) {
                    channelSync.isRerunAsked = false;
                    await catchUpPass(channelId, token);
                }
            }
            finally {
                // a run a leave or a newer run took over has already handed the channel on
                if (channelSync.runToken === token) {
                    channelSync.running = null;
                }
            }
        })();

        channelSync.running = run;
        return run;
    }

    /** Lets go of every message held older than this id; the feed reads them again by scrolling. */
    function letGoBefore(channelId: string, id: number): void {
        const timeline = state(channelId);
        const count = positionOf(timeline.messages, id);
        if (count > 0) {
            timeline.messages.splice(0, count);
            timeline.hasMore = true;
        }
    }

    /** Whether only a read now puts a row right: a reread left it out, or it is withheld for someone let go after it was read. */
    function isOutOfDate(channelId: string, message: TimelineMessage): boolean {
        const { unread } = sync(channelId);
        if (unread && message.id <= unread.through && (pageReadAt.get(message.id) ?? 0) < unread.before) {
            return true;
        }
        if (released.size === 0 || (!message.blocked && !message.quoted?.blocked)) {
            return false;
        }
        // a live row no page has read counts as read before any release
        const readAt = pageReadAt.get(message.id) ?? 0;
        const releasedAt = (alias: string | null | undefined): number => alias ? released.get(alias.toLowerCase()) ?? 0 : 0;
        return (!!message.blocked && releasedAt(message.person_alias_guid) > readAt)
            || (!!message.quoted?.blocked && releasedAt(message.quoted.person_alias_guid) > readAt);
    }

    /** The newest held row older than this id that is out of date, if any. */
    function newestStaleBefore(channelId: string, id: number): TimelineMessage | undefined {
        const messages = toRaw(state(channelId).messages);
        for (let i = positionOf(messages, id) - 1; i >= 0; i--) {
            if (isOutOfDate(channelId, messages[i])) {
                return messages[i];
            }
        }
        return undefined;
    }

    /**
     * The tail of a caught-up pass: reads again, newest first, the pages holding a row out of date,
     * skipping pages that hold none, up to a bound's worth of rows, so a reader scrolled back keeps
     * their place; past the bound what is older is let go and read by scrolling. A held row inside a
     * page's span that the page does not carry is no longer on the timeline, so it is let go rather
     * than asked for by every later pass. A failed read waits and tries again as the pass does,
     * without saying the room is behind, since it is caught up on what is new; one that may be the
     * connection while the whole chat's state shows stops it, its rows kept for recovery's pass; a
     * refusal ends it as it ends the pass. A leave, a newer run, a replace or a stop ends it with the
     * rows kept, still out of date, for the next pass.
     */
    async function rereadOlder(channelId: string, isOwner: () => boolean): Promise<void> {
        const { page: pageSize, max } = dependencies.catchUp?.() ?? defaultCatchUp;
        const timeline = state(channelId);
        let before = Number.MAX_SAFE_INTEGER;
        let read = 0;
        let attempt = 0;

        for (let next = newestStaleBefore(channelId, before); next && isOwner(); next = newestStaleBefore(channelId, before)) {
            if (read >= max) {
                letGoBefore(channelId, before);
                return;
            }

            let answer: Fetched | null;
            try {
                answer = await fetchCurrent(channelId, { limit: pageSize, beforeId: next.id + 1 });
            }
            catch (error) {
                if (!isOwner()) {
                    return;
                }
                if (!isTransient(error)) {
                    throw error;
                }
                // while the connection state shows, the rows stay out of date for recovery's pass
                if (!await waitToRetry(error, attempt++)) {
                    return;
                }
                continue;
            }
            if (!answer || !isOwner()) {
                return;
            }
            attempt = 0;

            mergePage(channelId, answer.page, answer.readAt, answer.askedAt);
            read += answer.page.messages.length;
            // strictly falling, so whatever the platform answers the walk ends
            const oldest = Math.min(bounds(answer.page)?.oldest ?? next.id, next.id);
            const carried = new Set(answer.page.messages.map(m => m.id));
            const messages = toRaw(timeline.messages);
            for (let i = positionOf(messages, next.id + 1) - 1; i >= 0 && messages[i].id >= oldest; i--) {
                if (!carried.has(messages[i].id) && isOutOfDate(channelId, messages[i])) {
                    timeline.messages.splice(i, 1);
                }
            }
            before = oldest;
        }
    }

    /** What the timelines keep for a channel's window, created on first ask. */
    function windowSync(channelId: string): WindowSync {
        let found = windowSyncs.get(channelId);
        if (!found) {
            found = { epoch: 0, openTurn: 0, readAt: new Map(), olderLoad: null, newerLoad: null };
            windowSyncs.set(channelId, found);
        }

        return found;
    }

    /** Moves the count of opens and closes a feed is keyed by. */
    function turnWindow(channelId: string): void {
        windowTurns.set(channelId, (windowTurns.get(channelId) ?? 0) + 1);
    }

    /** Lays a page's rows into the window, as mergePage lays one into the live timeline, with no count of pages and no typing: a window is never the newest end. */
    function layInWindow(channelId: string, window: FeedWindow, page: HistoryPage, readAt: number, readAtOf: Map<number, number>): void {
        for (const row of rowsOf(channelId, page, readAt, readAtOf, id => !!findIn(window.messages, id))) {
            putIn(window.messages, row);
        }
    }

    /**
     * Joins the window to the live timeline once it reaches it: its newest row is at or past the
     * live timeline's oldest, or nothing newer is left. Each row the live timeline does not hold
     * goes in by id; a row both hold keeps the live copy, which every change since reached as it
     * reached the window's. The live timeline's older end is the window's from then on; nothing
     * else of it moves, neither what is verified nor the read state nor its count of pages. No
     * open or close is counted, so the feed keeps its rows in place rather than drawing afresh.
     */
    function joinIfMet(channelId: string): boolean {
        const window = windows.get(channelId);
        if (!window) {
            return false;
        }

        const timeline = state(channelId);
        const windowNewest = window.messages[window.messages.length - 1]?.id ?? 0;
        const liveOldest = timeline.messages[0]?.id;
        const isMet = !window.hasNewer || (timeline.isLoaded && liveOldest !== undefined && windowNewest >= liveOldest);
        if (!isMet) {
            return false;
        }

        const readAtOf = windowSync(channelId).readAt;
        for (const row of window.messages) {
            if (!find(channelId, row.id)) {
                timeline.messages.splice(positionOf(timeline.messages, row.id), 0, row);
                // an unblock knows a row by when it was read, so the row keeps its read with it
                pageReadAt.set(row.id, readAtOf.get(row.id) ?? 0);
            }
        }
        if (window.messages.length > 0 && (liveOldest === undefined || window.messages[0].id < liveOldest)) {
            timeline.hasMore = window.hasMore;
        }

        windows.delete(channelId);
        windowSync(channelId).epoch++;
        return true;
    }

    /** Lets the window go and counts the close, so the feed draws the live timeline afresh; an open on its way ends too. */
    function closeWindow(channelId: string): void {
        const found = windowSync(channelId);
        found.openTurn++;
        found.epoch++;
        if (windows.delete(channelId)) {
            turnWindow(channelId);
        }
    }

    /**
     * Opens a window around a message: the page that ends at it and the page after it, asked at
     * once, since a message's id is global and the page before the id above it is the only way to
     * include it. Kept only when the message is that first page's newest row, or, with
     * isNextTaken, when the page after it has a first row to stand in for it: the same two pages
     * answer both, since the page after a message no longer there starts at the row that follows.
     */
    async function openWindow(channelId: string, messageId: number, isNextTaken: boolean = false): Promise<WindowCheck> {
        if (isStopped) {
            return "stop";
        }

        const found = windowSync(channelId);
        const turn = ++found.openTurn;
        const readAt = ++revisions.sequence;
        let pages: [HistoryPage, HistoryPage];
        try {
            pages = await Promise.all([
                dependencies.fetchPage(channelId, { limit: windowHalf, beforeId: messageId + 1 }),
                dependencies.fetchPage(channelId, { limit: windowHalf, afterId: messageId })
            ]);
        }
        catch {
            // whoever asked says why; a failure is never taken for a message that is not there
            return "stop";
        }

        if (found.openTurn !== turn || isStopped) {
            return "stop";
        }

        const [before, after] = pages;
        if (bounds(before)?.newest !== messageId && !(isNextTaken && after.messages.length > 0)) {
            return "missing";
        }

        const window = reactive<FeedWindow>({ messages: [], hasMore: before.has_more, hasNewer: after.has_more, isLoaded: true }) as FeedWindow;
        const readAtOf = new Map<number, number>();
        layInWindow(channelId, window, before, readAt, readAtOf);
        layInWindow(channelId, window, after, readAt, readAtOf);

        // the window held before, if any, is replaced: its pages on their way land nothing
        const isReplacing = windows.has(channelId);
        found.epoch++;
        found.readAt = readAtOf;
        windows.set(channelId, window);
        if (!joinIfMet(channelId) || isReplacing) {
            turnWindow(channelId);
        }

        return "held";
    }

    /**
     * Fetches a page from the window's oldest or newest row, once for both asks of the same page,
     * the button's and the edge's; dropped when the window was replaced, joined or let go meanwhile,
     * or another page of the same end got there first.
     */
    function pageWindow(channelId: string, end: "older" | "newer"): Promise<void> {
        const window = windows.get(channelId);
        const from = end === "older" ? window?.messages[0] : window?.messages[window.messages.length - 1];
        if (!window || !from || (end === "newer" && !window.hasNewer)) {
            return Promise.resolve();
        }

        const found = windowSync(channelId);
        const asked = end === "older" ? found.olderLoad : found.newerLoad;
        if (asked && asked.fromId === from.id && asked.epoch === found.epoch) {
            return asked.done;
        }

        const load = { fromId: from.id, epoch: found.epoch, done: Promise.resolve() };
        const edge = (held: FeedWindow): number | undefined => end === "older" ? held.messages[0]?.id : held.messages[held.messages.length - 1]?.id;
        load.done = (async (): Promise<void> => {
            try {
                const readAt = ++revisions.sequence;
                const limit = dependencies.limits().history_page_size;
                const page = await dependencies.fetchPage(channelId, end === "older" ? { limit, beforeId: from.id } : { limit, afterId: from.id });
                const held = windows.get(channelId);
                if (!held || found.epoch !== load.epoch || edge(held) !== from.id) {
                    return;
                }

                layInWindow(channelId, held, page, readAt, found.readAt);
                if (end === "older") {
                    held.hasMore = page.has_more;
                }
                else {
                    held.hasNewer = page.has_more;
                    joinIfMet(channelId);
                }
            }
            finally {
                if (found.olderLoad === load) {
                    found.olderLoad = null;
                }
                if (found.newerLoad === load) {
                    found.newerLoad = null;
                }
            }
        })();
        if (end === "older") {
            found.olderLoad = load;
        }
        else {
            found.newerLoad = load;
        }

        return load.done;
    }

    /**
     * Reads the window's own range again after the socket was down or an unblock, from its oldest
     * up to its newest and no further, so an edit, a delete or a hide made meanwhile is drawn, and
     * a row withheld for someone let go is given back; the live timeline's catch-up reads its own.
     * A gap repair owns its retries. Other reads stop on failure until the next reconnect.
     */
    async function rereadWindow(channelId: string, repairing = false): Promise<void> {
        const window = windows.get(channelId);
        if (!window || window.messages.length === 0) {
            return;
        }

        const found = windowSync(channelId);
        const epoch = found.epoch;
        const newest = window.messages[window.messages.length - 1].id;
        const { page: pageSize } = dependencies.catchUp?.() ?? defaultCatchUp;
        let afterId = window.messages[0].id - 1;
        while (afterId < newest) {
            const readAt = ++revisions.sequence;
            let page: HistoryPage;
            try {
                page = await dependencies.fetchPage(channelId, { limit: pageSize, afterId });
            }
            catch (error) {
                if (repairing && found.epoch === epoch) {
                    throw error;
                }
                return;
            }

            const held = windows.get(channelId);
            if (!held || found.epoch !== epoch) {
                return;
            }
            layInWindow(channelId, held, { ...page, messages: page.messages.filter(m => m.id <= newest) }, readAt, found.readAt);
            const reached = bounds(page)?.newest;
            if (reached === undefined || !page.has_more) {
                return;
            }
            afterId = reached;
        }
    }

    /** Lets go of a channel and of everything held of it. */
    function forget(channelId: string): void {
        leave(channelId);
        // the sync stays, its epoch moved on, so a page asked before this never lands
        states.delete(channelId);
    }

    /** Lets go of a channel: any catch-up stops, and any answer still on its way is dropped. */
    function leave(channelId: string): void {
        // a window belongs to the visit that opened it
        closeWindow(channelId);
        const channelSync = sync(channelId);
        channelSync.runToken++;
        channelSync.epoch++;
        channelSync.running = null;
        channelSync.isRerunAsked = false;
        channelSync.isJoinPending = false;
        state(channelId).isBehind = false;
        // events queued for a first page that never came would replay over a later, newer one
        held.delete(channelId);
        // a room off screen hears nothing, so its waits stop, and the next open of a room it joined
        // reads it again, whatever its revision says, for what no channel event carries
        channelSync.cancelReorder?.();
        channelSync.cancelReorder = null;
        channelSync.reorderHole = null;
        channelSync.named = null;
        channelSync.cancelRepair?.();
        channelSync.cancelRepair = null;
        channelSync.isRereadDue = channelSync.isRereadDue || channelSync.hasJoined;
    }

    /** Fetches the newest page and applies anything that arrived live while it was in flight. */
    async function loadNewest(channelId: string): Promise<void> {
            if (isStopped) {
                return;
            }
            const channelSync = sync(channelId);
            channelSync.isLoading = true;
            state(channelId).loadError = null;
            let failure: { error: unknown } | null = null;

            try {
                const answer = await fetchCurrent(channelId, { limit: dependencies.limits().history_page_size });
                if (answer && !isStopped) {
                    if (takeNewest(channelId, answer.page, answer.readAt, answer.askedAt, isRestarted(channelId, revOf(answer.page), answer.heldRev))) {
                        channelSync.hasJoined = false;
                    }

                    const waiting = held.get(channelId) ?? [];
                    held.delete(channelId);
                    for (const { event, payload, heldAt } of waiting) {
                        // A reaction carries no revision, so one that arrived before this page was
                        // read is older than the count the page shows; anything else its revision orders.
                        if (isReactionEvent(event) && heldAt < answer.readAt) {
                            continue;
                        }
                        apply(channelId, event, payload, false);
                    }
                    dependencies.onNewest?.(channelId);
                }
            }
            catch (error) {
                failure = { error };
            }
            finally {
                channelSync.isLoading = false;
            }

            // A join confirmed while this page was read is caught up now, however the read ended:
            // from the page when it landed, and from what was already held when it failed or was
            // overtaken, so a reload that fails never strands a rejoin. A channel left meanwhile
            // has no join pending, and one with nothing on screen keeps it for its first page.
            const isCatchUpDue = channelSync.isJoinPending && state(channelId).isLoaded;
            if (isCatchUpDue) {
                channelSync.isJoinPending = false;
            }
            if (failure) {
                // a room with nothing drawn says why; one already drawn keeps showing its rows
                if (!state(channelId).isLoaded) {
                    state(channelId).loadError = classifyPlatformError(failure.error);
                }
                if (isCatchUpDue) {
                    // the reload's own failure is what the caller reports; this catch-up retries
                    // on its own and a refusal it meets is the one the reload already met
                    void requestCatchUp(channelId).catch(() => undefined);
                }
                throw failure.error;
            }
            if (isCatchUpDue) {
                await requestCatchUp(channelId);
            }
    }

    const timelines: Timelines = {
        state,

        loadNewest,

        loadOlder: (channelId: string): Promise<void> => {
            // while a window is open its older end is the one on screen
            if (windows.has(channelId)) {
                return pageWindow(channelId, "older");
            }

            const timeline = state(channelId);
            const oldest = timeline.messages[0];
            if (!oldest) {
                return Promise.resolve();
            }

            const channelSync = sync(channelId);
            const asked = channelSync.olderLoad;
            if (asked && asked.beforeId === oldest.id && asked.epoch === channelSync.epoch) {
                return asked.done;
            }

            const load = { beforeId: oldest.id, epoch: channelSync.epoch, done: Promise.resolve() };
            channelSync.olderLoad = load;
            load.done = (async (): Promise<void> => {
                try {
                    const answer = await fetchCurrent(channelId, { limit: dependencies.limits().history_page_size, beforeId: oldest.id });
                    // dropped when what is held changed underneath it, or another older page got there first
                    if (!answer || timeline.messages[0]?.id !== oldest.id) {
                        return;
                    }
                    mergePage(channelId, answer.page, answer.readAt, answer.askedAt);
                    timeline.hasMore = answer.page.has_more;
                }
                finally {
                    if (channelSync.olderLoad === load) {
                        channelSync.olderLoad = null;
                    }
                }
            })();
            return load.done;
        },

        reread: (channelId: string): Promise<void> => {
            // a newest page that replaced what was held says nothing of a stretch far back
            if (windows.has(channelId)) {
                sync(channelId).isRereadDue = true;
            }
            return timelines.onJoined(channelId);
        },

        onJoined: async (channelId: string, isAfterDrop: boolean = false): Promise<void> => {
            if (isStopped) {
                return;
            }
            const channelSync = sync(channelId);

            // A window far back reads its own range again beside the live timeline's catch-up,
            // whenever that runs: no catch-up reads it, a newest page's included.
            if (isAfterDrop) {
                void rereadWindow(channelId);
            }

            // What was sent while the topic was down is missing from what is on screen until this
            // join's catch-up reads it, so the room says so from the join, also when the catch-up
            // waits for a newest page still on its way; the pass's end, a refusal or a leave says
            // it no longer. A room with nothing on screen yet has its loading to say so instead.
            if (isAfterDrop && state(channelId).isLoaded) {
                state(channelId).isBehind = true;
            }

            // Nothing on screen yet, or a newest page on its way that may replace it: the join is
            // caught up once that page is in, from it.
            if (channelSync.isLoading || !state(channelId).isLoaded) {
                channelSync.isJoinPending = true;
                return;
            }

            await requestCatchUp(channelId);
        },

        advance: (channelId: string, payload: unknown): void => {
            const rev = revOf(payload);
            if (rev === null || isStopped) {
                return;
            }
            const timeline = state(channelId);
            const channelSync = sync(channelId);
            channelSync.known = Math.max(channelSync.known ?? rev, rev);
            if (timeline.rev !== null && rev <= timeline.rev) {
                return;
            }
            if (!channelSync.above.has(rev)) {
                channelSync.above.set(rev, ++revisions.sequence);
            }
            // until a page says where the room stands, what arrived waits for it
            if (timeline.rev !== null) {
                settleRevisions(channelId);
            }
        },

        noteNamed: (channelId: string, messageId: number): void => {
            const timeline = states.get(channelId);
            // a room with no page yet reads past this message by its join, and one with no revision has no repair
            if (isStopped || !timeline?.isLoaded || timeline.rev === null) {
                return;
            }
            const channelSync = sync(channelId);
            channelSync.named = { id: Math.max(channelSync.named?.id ?? 0, messageId), at: ++revisions.sequence };
            settleRevisions(channelId);
        },

        revsHeld: (): Map<string, number | null> => new Map([...states].filter(([, timeline]) => timeline.isLoaded).map(([id, timeline]) => [id, timeline.rev])),

        noteSidebar: (channelId: string, rev: number, heldAtAsk: number | null, isOpen: boolean): void => {
            const timeline = states.get(channelId);
            if (isStopped || !timeline?.isLoaded) {
                return;
            }
            const channelSync = sync(channelId);
            if (heldAtAsk !== null && rev < heldAtAsk) {
                channelSync.isReloadDue = true;
                channelSync.known = rev;
            }
            else {
                channelSync.known = Math.max(channelSync.known ?? rev, rev);
                if (timeline.rev === null || rev <= timeline.rev) {
                    return;
                }
            }
            // a room held but not on screen reads itself again on its next open, from its newest page first
            // when the revision just recorded puts it far behind
            if (isOpen) {
                scheduleRepair(channelId);
            }
        },

        revisions,

        heldRev: (messageId: number, group: FieldGroup): number => heldRevision(ledger, messageId, group),

        applyEvent: (channelId: string, event: string, payload: unknown): void => {
            if (isMessageChange(event) || event === "message.pinned") {
                revisions.apply(channelId, event, payload);
                return;
            }
            if (event !== "thread.updated" && !state(channelId).isLoaded) {
                const waiting = held.get(channelId) ?? [];
                waiting.push({ event, payload, heldAt: ++revisions.sequence });
                held.set(channelId, waiting);
                return;
            }

            apply(channelId, event, payload, true);
        },

        upsert,

        recordHelped: (id, helped, rev) => {
            if (rev === undefined) {
                recordLive(id, { helped });
                return true;
            }
            if (!takeChange(ledger, id, "message", rev, { helped }, ++revisions.sequence)) {
                return false;
            }
            liveChanges.get(id)?.delete("helped");
            return true;
        },

        markThread: (channelId, rootId, marks) => {
            for (const root of copies(channelId, rootId)) {
                Object.assign(root, marks);
            }
            recordLive(rootId, marks);
        },

        recordReactions: (messageId: number, reactions: Reaction[]): void => {
            recordLive(messageId, { reactions: reactions.map(reaction => ({ ...reaction })) });
        },

        markUnread: (channelId: string, firstUnreadId: number, cursor: number, unreadCount?: number, through?: number | null): (() => void) => {
            const timeline = states.get(channelId);
            if (!timeline?.isLoaded) {
                return () => undefined;
            }

            const before = { firstUnreadId: timeline.firstUnreadId, readCursor: timeline.readCursor, unreadCount: timeline.unreadCount, unreadThrough: timeline.unreadThrough };
            const isMoved = before.firstUnreadId !== firstUnreadId || before.readCursor !== cursor;
            timeline.firstUnreadId = firstUnreadId;
            timeline.readCursor = cursor;
            if (unreadCount !== undefined) {
                timeline.unreadCount = unreadCount;
                timeline.unreadThrough = through ?? timeline.messages[timeline.messages.length - 1]?.id;
            }

            // The answer restating the press's line says only how many: a second record would
            // draw the line again over a Mark as read pressed meanwhile.
            if (unreadCount !== undefined && !isMoved) {
                return () => undefined;
            }

            const mark: UnreadMark = { at: ++markTurn, cursor, undoes: null };
            timeline.unreadMark = mark;

            return (): void => {
                // a later mark is the visit's now, and this one is not to be put back over it
                if (timeline.unreadMark?.at !== mark.at) {
                    return;
                }

                Object.assign(timeline, before);
                timeline.unreadMark = { at: ++markTurn, cursor: before.readCursor, undoes: mark.at };
            };
        },

        keepThreadRead: (rootId: number | null): void => {
            openThreadRootId = rootId;
        },

        release: (aliases: readonly string[]): void => {
            // one moment for all of them: a row read before it is out of date, one read after it is not
            const at = ++revisions.sequence;
            const letGo = new Set(aliases.map(alias => alias.toLowerCase()));
            for (const alias of letGo) {
                released.set(alias, at);
            }

            // A window far back is read by no catch-up pass, so one holding a row withheld for a
            // person let go reads its own range again, which gives the row back.
            const isLetGo = (alias: string | null | undefined): boolean => !!alias && letGo.has(alias.toLowerCase());
            for (const [channelId, window] of windows) {
                if (window.messages.some(m => (m.blocked && isLetGo(m.person_alias_guid)) || (m.quoted?.blocked && isLetGo(m.quoted.person_alias_guid)))) {
                    void rereadWindow(channelId);
                }
            }
        },

        leave,

        openWindow,

        loadNewer: (channelId: string): Promise<void> => pageWindow(channelId, "newer"),

        closeWindow,

        stopOpening: (channelId: string): void => {
            windowSync(channelId).openTurn++;
        },

        windowOf: (channelId: string): FeedWindow | null => windows.get(channelId) ?? null,

        windowCount: (channelId: string): number => windowTurns.get(channelId) ?? 0,

        copies,

        forget,

        stop: (): void => {
            // for good: a join or a reload that fires while the session ends starts nothing
            isStopped = true;
            for (const channelId of syncs.keys()) {
                leave(channelId);
            }
        }
    };

    return timelines;
}
