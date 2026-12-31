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
// Threads: the threads list, the open thread, following, the thread's read position and the
// live counts of a thread's root.
//
// The list is fetched when the panel opens, when the tab changes, when the person presses refresh
// and when it is scrolled to its end, and at no other time, so a busy room costs the platform
// nothing while the panel sits open. Its rows are held copies of their threads all the same, so
// the thread.updated a room already sends changes each row as it moves the conversation's pill:
// its counts, faces and marks, in its place. The order is the platform's and settles at the next
// fetch, so no row moves out from under the person's focus or pointer. The list keeps its own
// record of the changes it took, by revision, so a page read before one does not undo it. Every
// fetch is numbered, and an answer a newer fetch overtook is dropped. Once the threads are
// stopped nothing is fetched and no answer still on its way reaches the screen.
//
// The thread's read position is saved as the channel's is, on events only: closing the thread,
// the window losing focus, the page going to the background or closing. What is saved is the
// newest reply that was on screen, and nothing is sent when nothing newer than the stored
// position was seen. A root's counts and faces follow thread.updated wherever the root is held.
//
// Following saves by the one save rule the person's settings use: the bell changes at once
// everywhere the thread is drawn, the newest change wins, and a refusal puts it back with the
// reason, and Try again where another try can pass.
/* eslint-disable @typescript-eslint/naming-convention */
import { reactive } from "vue";
import { isOwnMessage } from "../feedLayout.partial";
import { CallResult } from "../platformCall.partial";
import {
    ChatError,
    FailureWords,
    FollowThreadAnswer,
    MarkThreadReadAnswer,
    MessageCreatedEvent,
    Replier,
    ThreadListPage,
    ThreadListRow,
    ThreadPage,
    ThreadUpdatedEvent,
    TimelineMessage
} from "../types.partial";
import { defaultCatchUp, heldRows, Timelines } from "./useHistory.partial";
import { countsOf, ThreadCounts, holdMessage, isMessageChange, maskHeld, MessageMask } from "../heldMessage.partial";
import type { MessageMotion } from "../messageMotion.partial";
import type { Presence } from "./usePresence.partial";
import { ActionNotice, quoteKey } from "./useMessageActions.partial";
import { heldRevision, layNewer, revOf } from "../revisions.partial";
import { createReadTracker, PageEventTargets } from "./useMarkRead.partial";
import { PlatformLimits } from "./useSession.partial";
import { createSaveRule, SaveOutcome } from "./saveRule.partial";
import { failureWords, isConnectionCause, isRefusedForGood } from "../errors.partial";

/** A place in a thread: its root, and the reply to land on, or null to open it as it opens. */
export type ThreadPlace = { rootId: number, messageId: number | null };

/**
 * Where a message's thread opens. Only a root has a thread: a root opens its own, and a reply,
 * one also sent to its conversation included, is a message of its root's thread, which opens
 * landed on it.
 *
 * @param message The message.
 *
 * @returns Its thread's root, and the reply to land on.
 */
export function threadPlaceOf(message: Pick<TimelineMessage, "id" | "parent_id">): ThreadPlace {
    return message.parent_id ? { rootId: message.parent_id, messageId: message.id } : { rootId: message.id, messageId: null };
}

/** Which threads the list shows: the open conversation's, or every thread the person follows. */
export type ThreadListTab = "channel" | "all";

/** One open of a thread, which its read position is tracked by. */
type ThreadReadKey = { channelId: string, rootId: number };

/** Where the list's next page starts: its last row's newest reply and root, as the platform listed them. */
type ListCursor = { last_reply_at: string | null, id: number };

/** The reader's marks on a thread: whether they follow it and whether it is bold. */
type ThreadMarks = { isFollowing: boolean, isUnread: boolean };

/** The threads list as the panel draws it. */
export type ThreadListState = {
    tab: ThreadListTab;

    /** The conversation the list was opened from. */
    channelId: string | null;
    rows: ThreadListRow[];
    hasMore: boolean;

    /** A fresh list is on its way, with nothing of it on screen yet. */
    isLoading: boolean;

    /** The rows on screen are being fetched again. */
    isRefreshing: boolean;

    /** Why the last fetch failed, shown in place while the rows it could not replace stay. */
    error: ChatError | null;

};

/** The newest refused follow change: the thread, the change asked, which Try again asks again, and why. */
export type FollowError = { rootId: number, isFollowing: boolean, failure: FailureWords };

/** The open thread as the drawer draws it. */
export type OpenThreadState = {
    channelId: string;
    rootId: number;

    /** The root, null until the first page arrives. */
    root: TimelineMessage | null;

    /** The replies held, oldest first. */
    replies: TimelineMessage[];
    following: boolean;

    /** The reader's place in the thread as the platform last stored it. */
    readCursor: number | null;
    hasMore: boolean;
    isLoading: boolean;

    /** Why the first page failed; until it answers, whether the reader follows is not known. */
    error: ChatError | null;

    /** Why the last page of older replies failed, cleared by the next that answers. */
    olderError: ChatError | null;

    /** Why the newest reread failed, so replies may be missing; cleared by the next that answers. */
    refreshError: ChatError | null;
};

/** What the threads hold for the screen. */
export type ThreadsState = {
    list: ThreadListState;
    thread: OpenThreadState | null;

    /** Shown beside the thread's bell in the list and the drawer, until the thread is changed again. */
    followError: FollowError | null;
};

/** What the threads reach outside themselves. */
export type ThreadsDependencies = {
    pointsEnabled?: () => boolean;
    notify?: (notice: ActionNotice) => void;
    /** The shell's call path; keepalive for a save that must survive the page closing. */
    call: (name: string, args: Record<string, unknown>, options?: { keepalive?: boolean }) => Promise<CallResult>;

    /** The channel timelines, whose roots a thread's changes move, in a window far back too. */
    timelines: Pick<Timelines, "state" | "keepThreadRead" | "revisions" | "applyEvent" | "copies" | "recordHelped" | "markThread">;

    /** The reader, so their own reply does not mark a thread unread. */
    personAliasGuid: string;

    /** The platform's limits, from the latest token exchange: a thread's page and the list's. */
    limits: () => Pick<PlatformLimits, "history_page_size" | "thread_page_size">;

    /** How a reread pages back through the replies held, as the timeline's catch-up does: each page, and at most how many in all. */
    catchUp?: () => { page: number, max: number };

    /**
     * Told of every copy of a reply sent under a key as it reaches the open thread, so the sender
     * can let that send's row go: a reply shown only in its thread never reaches a timeline.
     */
    onLanded?: (message: TimelineMessage) => void;

    /** What the reader may see of a message, applied to every root and reply as it is written. Required, so a holder wired without the people blocked does not compile. */
    mask: MessageMask;

    /** Whether an alias is someone the reader blocked, whose reply is not news to them. Required, for the same reason. */
    isBlocked: (personAliasGuid: string | null) => boolean;

    /** Told of each reply heard arriving live, each live change to what the drawer holds, and each thread's first reply, for the rows' motion. Required, so a store wired without the record does not compile rather than losing every motion. */
    motion: Pick<MessageMotion, "arrived" | "changed" | "threadStarted" | "helped">;

    /** Told what each page of the open thread says of typing: every reply it holds now, and who the platform says is typing a reply. */
    typing?: Pick<Presence, "heldThrough" | "stated">;
};

/** The threads a shell holds. */
export type Threads = {
    state: ThreadsState;

    /**
     * Opens the list for a conversation, on the tab last chosen unless one is named: afresh when
     * the panel opens, in place while it is shown.
     */
    openList: (channelId: string, tab?: ThreadListTab) => Promise<void>;

    /** Fetches the list on screen again, keeping its rows until the answer replaces them. */
    refresh: () => Promise<void>;

    /** Fetches the next page after the last row, when the list is scrolled to its end. */
    loadMore: () => Promise<void>;

    /** The panel closed: any list answer still on its way is dropped, and the rows stay for the panel leaving. */
    closeList: () => void;

    /** Applies the asker's choice to one reply. */
    setHelped: (id: number, helped: boolean) => Promise<boolean>;

    /** Follows or unfollows a thread. Resolves true when the platform took the change. */
    follow: (rootId: number, isFollowing: boolean) => Promise<boolean>;

    /**
     * Opens a thread at its newest replies, saving the position of any thread it replaces. The
     * thread open already is only waited on, unless its first page failed.
     */
    openThread: (channelId: string, rootId: number) => Promise<void>;

    /** Whether the thread is the one open, loading or loaded, which opening it again leaves as it is. */
    isOpen: (channelId: string, rootId: number) => boolean;

    /** Fetches the replies before the oldest held; asked again while that page is on its way, waits for it. */
    loadOlderReplies: () => Promise<void>;

    /** A reply of the open thread was on screen. */
    seen: (messageId: number) => void;

    /** The open thread was brought to a reply, over others not on screen, which stay unread. */
    jumped: () => void;

    /** Closes the thread and saves its position if a newer reply was seen. */
    closeThread: () => Promise<void>;

    /** Saves on background, lost focus and close. Returns what removes the listeners. */
    attach: (targets: PageEventTargets) => () => void;

    /** A live event on a channel topic. */
    applyEvent: (channelId: string, event: string, payload: unknown) => void;

    /** The person's own reply was confirmed: it goes into the open thread at once, and the thread is followed. */
    upsertReply: (channelId: string, message: TimelineMessage) => void;

    /**
     * Runs a change to the open thread's messages: at once when its page is in, or once it lands
     * when it is still on its way, so a page read before the change does not undo it. Nothing runs
     * when no thread of the channel is open.
     */
    whenLoaded: (channelId: string, change: () => void) => void;

    /**
     * The person's topic was joined again, so replies in any room may have been missed: the list,
     * while shown, is read again. The open thread is read by its own room's catch-up. With rooms
     * named, the list is read only if it holds a thread of one. Answers with the read's failure, or null.
     */
    rereadList: (rooms?: ReadonlySet<string>) => Promise<ChatError | null>;

    /**
     * The open thread may be out of date in a way no event describes, as when the people the person
     * blocked change, so it is read again.
     */
    resync: () => void;

    /**
     * The room is at this revision: its open thread, if any, is read again when the room moved and
     * the thread's newest page was read at another, or when the last reread failed and may pass.
     */
    repair: (channelId: string, rev?: number | null, isMoved?: boolean) => Promise<void>;

    /** Reads the open thread again, as Try again beside a failed reread asks. */
    refreshThread: () => void;

    /** Stops for good: nothing more is fetched and no answer reaches the screen. */
    stop: () => void;
};

/** A toast that is not a failure, in the shape the toast draws. */
export type FollowNotice = {
    code: string;
    text: string;
    icon: string;
};

/**
 * The toast an unfollow shows once it lands, saying what it means as a notify mode's does.
 * Following says nothing: the bell shows it.
 */
export const unfollowNotice: FollowNotice = { code: "thread-unfollowed", text: "You won't be notified about new replies", icon: "bell-off" };

/** An answer's body as an object whose keys may each be missing. */
function body<T>(result: Extract<CallResult, { ok: true }>): Partial<T> {
    return result.data && typeof result.data === "object" ? result.data as Partial<T> : {};
}

/** Whether a live payload carries the message id every message event is keyed by. */
function hasId(payload: unknown): payload is { id: number } {
    return !!payload && typeof payload === "object" && typeof (payload as { id: unknown }).id === "number";
}

/**
 * Creates the threads.
 *
 * @param dependencies What the threads reach outside themselves.
 *
 * @returns The threads.
 */
export function createThreads(dependencies: ThreadsDependencies): Threads {
    const state = reactive<ThreadsState>({
        list: { tab: "channel", channelId: null, rows: [], hasMore: false, isLoading: false, isRefreshing: false, error: null },
        thread: null,
        followError: null
    }) as ThreadsState;
    const me = dependencies.personAliasGuid.toLowerCase();
    const mask = dependencies.mask;

    // The one stopped state every resumed await checks before it touches anything.
    let isStopped = false;

    const { revisions } = dependencies.timelines;
    const { ledger } = revisions;

    // Where the next page starts, held from the page as read: a row's time changes live, and a
    // cursor read off the rows would then skip or repeat the rows between.
    let listCursor: ListCursor | null = null;

    // Bumped by every fetch that replaces the list and by closing it, so an older answer is dropped.
    let listFetch = 0;

    // Whether the list is on screen, from its open to its close, which a resync reads again.
    let isListShown = false;
    let isLoadingMore = false;

    // Bumped by every thread opened or closed, so a page of a thread left is dropped.
    let threadOpen = 0;

    // The open thread's first page on its way, or landed, which opening the same thread again
    // waits on rather than asking for it twice.
    let threadLoad: Promise<void> = Promise.resolve();

    // The open thread's older page on its way: the reply it is read before and the open and read
    // it was asked in, so a second ask for the same page, the drawer's top and a landing's, ends
    // with it, and an ask after a reread, whose page that reread will drop, asks afresh.
    let olderLoad: { beforeId: number, open: number, read: number, done: Promise<void> } | null = null;

    // Each root's follow saves. The bell can be pressed again before the first answer, which then
    // waits for it, so one save of a root is out at a time and only the newest says how it went.
    const followRule = createSaveRule(() => isStopped);
    const helpedRule = createSaveRule(() => isStopped);
    // An unversioned answer must also survive a page already on its way.
    const helpChanges = new Set<number>();
    // A save has no revision. Until its own event or a fresh page arrives, an
    // earlier press can still be on the wire, even after both calls answered.
    const awaitingHelp = new Map<number, boolean>();

    // The open thread's read position, kept by the conversation's own tracker: the newest reply on
    // screen and what is stored or on its way. It is keyed by each open of a thread, so a save
    // that fails after the thread was left, or left and opened again, rolls back nothing of the
    // open now. Every save goes out with keepalive, as the conversation's does, so one made as the
    // page closes or the shell stops still arrives; each answer marks the thread's root and row,
    // whether the thread is still open or was left.
    let readKey: ThreadReadKey | null = null;
    const reader = createReadTracker<ThreadReadKey, Partial<MarkThreadReadAnswer> & { known: ReadonlySet<string> }>({
        save: async (key, messageId) => {
            if (isStopped) {
                return null;
            }

            const known = newestReplies(key.channelId, key.rootId);
            const result = await dependencies.call("chat_mark_thread_read", { p_root_id: key.rootId, p_message_id: messageId }, { keepalive: true });
            if (isStopped || !result.ok) {
                return null;
            }

            const answer = body<MarkThreadReadAnswer>(result);
            return { ...answer, read_cursor: answer.read_cursor ?? messageId, known };
        },
        onSaved: (key, answer) => {
            if (key === readKey && state.thread) {
                state.thread.readCursor = answer.read_cursor ?? null;
            }

            applySaved(key.channelId, key.rootId, answer.thread_unread, answer.known);
        }
    });

    // The newest thread.updated for the open thread while its root is still on its way, laid over
    // the root the page brings: the page may have been read before the reply it reports.
    let pendingRootUpdate: ThreadUpdatedEvent | null = null;

    // Bumped by every reread of the open thread and by every open, close and stop, so of two
    // rereads out at once only the newest asked lands.
    let threadRead = 0;

    // The room's revision the open thread's newest page was last read at, null while unknown.
    let threadRev: number | null = null;

    // Changes to the open thread's messages made while its page is on its way, run once it lands.
    let whileLoading: Array<() => void> = [];

    /**
     * The conversation's copies of a root: its live timeline's, and a window's far back that holds
     * it, so a mark reaches whichever the feed draws.
     */
    function timelineRoots(channelId: string, rootId: number): TimelineMessage[] {
        return dependencies.timelines.copies(channelId, rootId);
    }

    /**
     * The conversation a follow change is in: on the All tab a row's conversation is not the one
     * the list was opened from, so it is the one the row says.
     */
    function channelOf(rootId: number): string {
        const thread = state.thread;
        const rowChannelId = state.list.rows.find(r => r.root.id === rootId)?.channel_id;
        return thread?.rootId === rootId ? thread.channelId : rowChannelId ?? state.list.channelId ?? "";
    }

    /**
     * Draws a thread followed or not everywhere it is held. An unfollowed row stays, marked, until
     * the list is next fetched, so the person can take it back from where it was.
     */
    function showFollowing(rootId: number, following: boolean): void {
        for (const row of state.list.rows.filter(r => r.root.id === rootId)) {
            row.following = following;
            row.root.thread_following = following;
        }

        if (state.thread?.rootId === rootId) {
            state.thread.following = following;
        }

        dependencies.timelines.markThread(channelOf(rootId), rootId, { thread_following: following });
    }

    /**
     * Whether a page that just landed should draw a root followed. A page read while a change of
     * it is out is older than what the person chose, so the choice drawn stays until the change's
     * own answer settles it.
     */
    function landedFollowing(rootId: number, read: boolean): boolean {
        if (!followRule.isOut(`${rootId}`)) {
            return read;
        }

        return state.list.rows.find(r => r.root.id === rootId)?.following ?? timelineRoots(channelOf(rootId), rootId)[0]?.thread_following ?? read;
    }

    /** Drops a thread's unread marks, which no longer apply once it is unfollowed. */
    function clearUnread(rootId: number): void {
        for (const row of state.list.rows.filter(r => r.root.id === rootId)) {
            markRow(row, { isFollowing: row.following, isUnread: false });
        }

        dependencies.timelines.markThread(channelOf(rootId), rootId, { thread_unread: false });
    }

    /**
     * Whether the thread is the one open. It is where the reader already is, loading or loaded, so
     * opening it again changes nothing; only a first page that failed is asked for again.
     */
    function isOpen(channelId: string, rootId: number): boolean {
        const open = state.thread;
        return open?.channelId === channelId && open.rootId === rootId && !open.error;
    }

    /** Opens a thread at its newest replies, saving the position of any thread it replaces. */
    async function loadThread(channelId: string, rootId: number): Promise<void> {
        if (state.thread) {
            void leaveThread();
        }

        const thisOpen = ++threadOpen;
        threadRead++;
        state.thread = { channelId, rootId, root: null, replies: [], following: false, readCursor: null, hasMore: false, isLoading: true, error: null, olderError: null, refreshError: null };
        // tracked from the moment it is drawn: a live reply can be on screen before the page lands
        readKey = { channelId, rootId };
        reader.show(readKey);
        threadRev = null;
        pendingRootUpdate = null;
        helpChanges.clear();
        whileLoading = [];

        // Opening the thread is reading it, so its mark goes from the conversation and the list
        // at once rather than at the next save, and stays gone from a conversation whose
        // history arrives after it, as one opened from the All tab does.
        dependencies.timelines.keepThreadRead(rootId);
        dependencies.timelines.markThread(channelId, rootId, { thread_unread: false });
        for (const row of state.list.rows.filter(r => r.root.id === rootId)) {
            markRow(row, { isFollowing: row.following, isUnread: false });
        }

        // the clock as the read is asked, before it goes, for the typing it answers
        const askedAt = Date.now();
        const asked = revisions.sequence;
        const result = await dependencies.call("chat_get_thread_history", { p_root_id: rootId, p_limit: dependencies.limits().history_page_size });
        if (isStopped || thisOpen !== threadOpen || !state.thread) {
            return;
        }

        const thread = state.thread;
        thread.isLoading = false;
        const changes = whileLoading;
        whileLoading = [];
        if (!result.ok) {
            thread.error = result.error;
            return;
        }

        const page = body<ThreadPage>(result);
        const pageRev = revOf(page);
        threadRev = pageRev;
        const pageRoot = page.root ? revisions.read(channelId, page.root, pageRev, asked) : null;
        // counts that arrived while the page was out move its root, unless the page was read after them
        const pendingRev = revOf(pendingRootUpdate);
        if (pageRoot && pendingRootUpdate && (pendingRev === null || pageRev === null || pendingRev > pageRev)) {
            moveRoot(pageRoot, pendingRootUpdate, true);
        }
        pendingRootUpdate = null;
        // masked after the counts are laid on, so a replier they name is masked too
        thread.root = pageRoot ? holdMessage(undefined, pageRoot, mask) : null;

        // A reply that arrived live while the page was on its way may be newer than the page,
        // so what is held joins the page by id rather than being replaced by it; a change that
        // arrived above the page's revision is laid over its copy.
        const live = thread.replies;
        thread.replies = (page.messages ?? []).map(message => holdMessage(undefined, revisions.read(channelId, message, pageRev, asked), mask)).sort((a, b) => a.id - b.id);
        if (awaitingHelp.size) {
            for (const reply of thread.replies) {
                if (!helpedRule.isOut(String(reply.id))) {
                    awaitingHelp.delete(reply.id);
                }
            }
        }
        reportLanded(thread.replies);
        for (const reply of live) {
            insertReply(reply);
        }
        tellTyping(channelId, rootId, thread.replies, page.typing, askedAt);
        thread.following = landedFollowing(rootId, page.following === true);
        thread.readCursor = page.read_cursor ?? null;
        thread.hasMore = page.has_more === true;
        thread.error = null;
        reader.open(readKey as ThreadReadKey, thread.readCursor);
        changes.forEach(change => change());
    }

    /**
     * Reads again what the open thread holds and lays it over what is held, by id, so the reader
     * stays where they are: the newest page, then pages before it back to the oldest reply held,
     * at most the catch-up bound's worth. Each copy read is the platform's newest say about it,
     * combined as the timeline combines a page; a live reply newer than the read stays. A held
     * reply older than what was read is let go, and comes back, as it now reads, when the drawer
     * is scrolled to it. Only the newest reread asked lands, so an answer read before a later
     * change never draws over that change's.
     */
    async function rereadThread(): Promise<void> {
        if (isStopped || !state.thread || state.thread.error) {
            return;
        }

        const thisRead = ++threadRead;
        helpChanges.clear();
        if (state.thread.isLoading) {
            // the oldest reply held is known only once the first page is in
            await threadLoad;
        }
        const open = state.thread;
        if (isStopped || thisRead !== threadRead || !open || open.error) {
            return;
        }

        const { page: pageSize, max } = dependencies.catchUp?.() ?? defaultCatchUp;
        const oldestHeld = open.replies[0]?.id ?? null;
        const pages: Partial<ThreadPage>[] = [];
        let count = 0;
        let typing: unknown = undefined;
        // the clock as the first page is asked, before it goes, for the typing it answers
        const askedAt = Date.now();
        const asked = revisions.sequence;
        let hasMore = false;
        let beforeId: number | null = null;
        do {
            const result: CallResult = await dependencies.call("chat_get_thread_history", beforeId === null
                ? { p_root_id: open.rootId, p_limit: dependencies.limits().history_page_size }
                : { p_root_id: open.rootId, p_before_id: beforeId, p_limit: pageSize });
            if (isStopped || thisRead !== threadRead || state.thread !== open) {
                return;
            }
            if (!result.ok) {
                // a failed read keeps what is on screen, and says beside it that replies may be missing
                open.refreshError = result.error;
                return;
            }

            const page = body<ThreadPage>(result);
            const messages = (page.messages ?? []).filter(message => beforeId === null || message.id < (beforeId as number));
            pages.push({ ...page, messages });
            count += messages.length;
            // only the first page reaches the newest reply, and only it says who is typing one
            typing = beforeId === null ? page.typing : typing;
            hasMore = page.has_more === true;
            beforeId = messages.length > 0 ? Math.min(...messages.map(message => message.id)) : null;
        } while (hasMore && beforeId !== null && oldestHeld !== null && beforeId > oldestHeld && count < max);

        // Every page is still subject to changes while the older pages are on their way.
        const first = pages.find(page => page.root);
        const root = first?.root && revisions.read(open.channelId, first.root, revOf(first), asked);
        const read = pages.flatMap(page => (page.messages ?? []).map(message => revisions.read(open.channelId, message, revOf(page), asked)));
        if (root && open.root) {
            open.root = holdMessage(open.root, root, mask);
        }
        read.sort((a, b) => a.id - b.id);
        const oldest = read[0]?.id ?? null;
        const held = new Map(open.replies.map(reply => [reply.id, reply]));
        const readIds = new Set(read.map(message => message.id));
        const live = open.replies.filter(reply => (oldest === null || reply.id >= oldest) && !readIds.has(reply.id));
        open.replies = [...read.map(message => {
            const previous = held.get(message.id);
            if (previous && (helpChanges.has(message.id) || helpedRule.isOut(String(message.id)))) {
                return holdMessage(previous, { ...message, helped: previous.helped === true }, mask);
            }
            awaitingHelp.delete(message.id);
            return holdMessage(previous, message, mask);
        }), ...live]
            .sort((a, b) => a.id - b.id);
        open.hasMore = hasMore;
        open.refreshError = null;
        threadRev = revOf(pages[0]);
        reportLanded(read);
        tellTyping(open.channelId, open.rootId, read, typing, askedAt);
    }

    /**
     * Fetches the list, replacing its rows, or adding the next page after them. A refresh reads as
     * many threads as are loaded and at least a page, so a person reading older ones keeps their place.
     */
    async function fetchList(mode: "fresh" | "refresh" | "more"): Promise<void> {
        const list = state.list;
        if (isStopped || list.channelId === null) {
            return;
        }

        const thisFetch = mode === "more" ? listFetch : ++listFetch;
        if (mode === "fresh") {
            // the rows are gone, so no page of them can follow
            listCursor = null;
        }
        const cursor = mode === "more" ? listCursor : null;
        const wanted = mode === "refresh" ? list.rows.length : 0;
        const asked = revisions.sequence;
        if (mode === "more") {
            isLoadingMore = true;
        }
        else {
            list.isLoading = mode === "fresh";
            list.isRefreshing = mode === "refresh";
        }

        const rows: ThreadListRow[] = [];
        let after = cursor;
        let hasMore: boolean;
        do {
            let result: CallResult;
            try {
                result = await dependencies.call("chat_list_threads", {
                    p_channel_id: list.tab === "channel" ? list.channelId : null,
                    // both cursor values together, as the platform's keyset reads them
                    p_before_last_reply_at: after?.last_reply_at ?? null,
                    p_before_id: after?.id ?? null,
                    p_limit: dependencies.limits().thread_page_size
                });
            }
            finally {
                if (mode === "more") {
                    isLoadingMore = false;
                }
            }

            // overtaken by a newer fetch, the panel closed, or the threads stopped
            if (isStopped || thisFetch !== listFetch) {
                return;
            }
            // a page after a cursor the list has since replaced would leave a gap or repeat rows
            if (mode === "more" && listCursor !== cursor) {
                return;
            }

            if (!result.ok) {
                // the rows on screen stay, with the failure said beside them
                list.isLoading = false;
                list.isRefreshing = false;
                list.error = result.error;
                return;
            }

            const page = body<ThreadListPage>(result);
            const threads = page.threads ?? [];
            const last = threads[threads.length - 1];
            // a page with no rows leaves the cursor where it was, and nothing to ask after
            after = last ? { last_reply_at: last.last_reply_at, id: last.root.id } : after;
            hasMore = page.has_more === true && last !== undefined;
            rows.push(...threads);
        } while (hasMore && rows.length < wanted);

        list.isLoading = false;
        list.isRefreshing = false;
        // A fetched list follows its own last row, or none when empty, so no page asked after the
        // old rows can land under it.
        listCursor = after;
        // Rows hold their place while their times change, so the platform can list a thread held
        // above the cursor again below it; the row held stays.
        const held = new Set(mode === "more" ? list.rows.map(rowKey) : []);
        const listed = (row: ThreadListRow): TimelineMessage => ({ ...row.root, reply_count: row.reply_count, last_reply_at: row.last_reply_at, participant_count: row.participant_count });
        const landed = revisions.readRows(rows.filter(row => !held.has(rowKey(row))), asked, listed, landRow).filter(isListed);
        list.error = null;
        list.rows = mode === "more" ? [...list.rows, ...landed] : landed;
        list.hasMore = hasMore;
    }

    /**
     * Whether a row's thread is listed: only with a live reply, as the platform lists it, so a
     * page read before its last reply went and a change heard after both leave it out.
     */
    function isListed(row: ThreadListRow): boolean {
        return row.reply_count > 0;
    }

    /** A row's thread, by its conversation and root. */
    function rowKey(row: ThreadListRow): string {
        return `${row.channel_id}:${row.root.id}`;
    }

    /**
     * Takes a row as a page lists it, read at a revision: masked, its follow as the person last
     * chose it, and the counts heard since laid over it with the marks they make.
     */
    function landRow(row: ThreadListRow, read: TimelineMessage): ThreadListRow {
        const root = holdMessage(undefined, read, mask);
        const counts = countsOf(root);
        const held = { count: row.reply_count, isFollowing: landedFollowing(root.id, row.following), isUnread: row.has_unread };
        const marks = marksAfter(counts, held, isReading(row.channel_id, root.id));
        row.root = root;
        setRowCounts(row, counts);
        markRow(row, { ...held, ...marks });
        return row;
    }

    /**
     * The newest reply of a thread, as each copy of its root held here knows it. Its time names the
     * reply and never orders it: a reply's time is when its sender's save began, so one stored
     * later can carry an earlier time.
     */
    function newestReplies(channelId: string, rootId: number): ReadonlySet<string> {
        const roots = [...timelineRoots(channelId, rootId), ...state.list.rows.filter(row => row.channel_id === channelId).map(row => row.root)];
        if (state.thread?.root) {
            roots.push(state.thread.root);
        }
        return new Set(roots.flatMap(root => root.id === rootId && root.last_reply_at ? [root.last_reply_at] : []));
    }

    /**
     * Puts the bold a save answered on the thread's root in the conversation and on its row in the
     * list. An answer that calls the thread read is about the replies known as it was asked, so
     * one heard since keeps the marks it made.
     *
     * @param known The newest reply known as the save was asked; what is known now where nothing was asked.
     */
    function applySaved(channelId: string, rootId: number, isUnread: boolean | null | undefined, known = newestReplies(channelId, rootId)): void {
        // A reply that landed as the person left keeps the thread unread. The platform answers the
        // bold by the rule its pages read, since the newest reply may be by someone they blocked.
        if (typeof isUnread !== "boolean" || (!isUnread && [...newestReplies(channelId, rootId)].some(reply => !known.has(reply)))) {
            return;
        }

        dependencies.timelines.markThread(channelId, rootId, { thread_unread: isUnread });
        for (const row of state.list.rows.filter(r => r.channel_id === channelId && r.root.id === rootId && r.following)) {
            markRow(row, { isFollowing: true, isUnread });
        }
    }

    /**
     * Lets go of the open thread and saves its position without holding the screen: the drawer
     * closes at once, and a thread opened while the save is out is tracked from its own place.
     */
    async function leaveThread(): Promise<void> {
        // Opening it took its mark away. Where a jump left replies unread the mark comes back here,
        // since with nothing read there is no save whose answer would bring it.
        const left = state.thread;
        if (left?.following && reader.hasGap()) {
            applySaved(left.channelId, left.rootId, true);
        }

        threadOpen++;
        threadRead++;
        state.thread = null;
        readKey = null;
        pendingRootUpdate = null;
        helpChanges.clear();
        whileLoading = [];
        dependencies.timelines.keepThreadRead(null);
        await reader.leave();
    }

    /**
     * Which marks a thread's new counts decide for one held copy, the one rule for every copy: the
     * reader's own reply makes them follow, someone else's, not blocked, makes a thread they follow
     * and are not reading unread, and a thread with no live reply left is read. Any other stays.
     */
    function marksAfter(counts: ThreadCounts, held: ThreadMarks & { count: number }, isOpen: boolean): Partial<ThreadMarks> {
        const newest = counts.repliers?.[0]?.person_alias_guid?.toLowerCase() ?? null;
        const isNewReply = counts.reply_count > held.count;

        if (isNewReply && newest === me) {
            // the platform makes whoever replies follow the thread
            return { isFollowing: true };
        }
        if (isNewReply && held.isFollowing && !isOpen && !dependencies.isBlocked(newest)) {
            // a reply by someone the reader blocked is not news, as the platform's bold reads it
            return { isUnread: true };
        }
        return counts.reply_count > 0 ? {} : { isUnread: false };
    }

    /** Moves one held copy of a root by a thread's new counts: its counts and faces, and the marks they decide, which it returns. */
    function moveRoot(root: TimelineMessage, counts: ThreadCounts, isOpen: boolean): Pick<TimelineMessage, "thread_following" | "thread_unread"> {
        // History leaves following unset until the first reply. The platform then follows the
        // author unless they chose otherwise. An explicit Follow or Unfollow takes precedence.
        const count = root.reply_count ?? 0;
        const isFollowing = root.thread_following ?? (count === 0 && counts.reply_count > 0 && isOwnMessage(root, me));
        const decided = marksAfter(counts, { count, isFollowing, isUnread: root.thread_unread === true }, isOpen);
        const marks: ReturnType<typeof moveRoot> = {};

        // a mark the root does not carry stays unset until it changes
        if (decided.isFollowing || (isFollowing && root.thread_following !== true)) {
            marks.thread_following = true;
        }
        if (decided.isUnread || (decided.isUnread === false && root.thread_unread !== undefined)) {
            marks.thread_unread = decided.isUnread;
        }
        Object.assign(root, countsOf(counts), marks);
        return marks;
    }

    /** Puts a thread's counts and faces on its row and the row's root, which the panel draws between them. */
    function setRowCounts(row: ThreadListRow, counts: ThreadCounts): void {
        row.reply_count = counts.reply_count;
        row.last_reply_at = counts.last_reply_at;
        row.participant_count = counts.participant_count;
        Object.assign(row.root, countsOf(counts));
    }

    /**
     * Puts the reader's marks on a row and its root, one answer for both copies. The mention badge
     * is the list's count as fetched; a thread read has no unread mention left in it.
     */
    function markRow(row: ThreadListRow, marks: ThreadMarks): void {
        row.following = marks.isFollowing;
        row.root.thread_following = marks.isFollowing;
        row.has_unread = marks.isUnread;
        row.root.thread_unread = marks.isUnread;
        if (!marks.isUnread) {
            row.mention_count = 0;
        }
    }

    /** Whether the reader is in a thread now, its drawer open, loading or loaded. */
    function isReading(channelId: string, rootId: number): boolean {
        return state.thread?.channelId === channelId && state.thread.rootId === rootId;
    }

    /** Change counts and marks in place. Only a fetch changes the list order. */
    function moveRow(channelId: string, rootId: number, now: ThreadCounts, isOpen: boolean): void {
        const list = state.list;
        const row = list.rows.find(r => r.channel_id === channelId && r.root.id === rootId);
        if (!row) {
            return;
        }

        const held = { count: row.reply_count, isFollowing: row.following, isUnread: row.has_unread };
        const marks = marksAfter(now, held, isOpen);
        setRowCounts(row, now);
        markRow(row, { ...held, ...marks });
        if (!isListed(row)) {
            list.rows = list.rows.filter(r => r !== row);
        }
    }

    /** A thread event states just one reply's mark, independent of the root and every other reply. */
    function applyHelped(channelId: string, update: ThreadUpdatedEvent, isOpen: boolean, rev: number): void {
        const mark = update.helped_reply;
        if (!mark || typeof mark.id !== "number" || typeof mark.helped !== "boolean" || !dependencies.pointsEnabled?.()) {
            return;
        }
        const { id, helped } = mark;
        const expected = awaitingHelp.get(id);
        if (expected !== undefined && expected !== helped) {
            return;
        }
        if (!dependencies.timelines.recordHelped(id, helped, rev)) {
            return;
        }
        helpedRule.confirm(String(id), helped);
        awaitingHelp.delete(id);
        helpChanges.delete(id);

        const reply = isOpen ? state.thread?.replies.find(row => row.id === id) : undefined;
        const copies = dependencies.timelines.copies(channelId, id);
        if (reply) {
            copies.unshift(reply);
        }
        let gained: TimelineMessage | undefined;
        for (const copy of copies) {
            if (copy.parent_id !== update.root_id || copy.blocked || copy.deleted_at) {
                continue;
            }
            if (helped && !copy.helped) {
                gained ??= copy;
            }
            copy.helped = helped;
        }
        if (gained && expected === undefined) {
            const question = isOpen ? state.thread?.root : timelineRoots(channelId, update.root_id)[0];
            if (question && !question.blocked && !question.deleted_at && (!question.visibility || question.visibility === "visible")) {
                dependencies.motion.helped(gained);
            }
        }
    }

    /** Moves a root's counts and faces wherever it is held, and keeps them for a drawer still loading it. */
    function applyThreadUpdated(channelId: string, update: ThreadUpdatedEvent): void {
        const isOpen = isReading(channelId, update.root_id);
        const rev = revOf(update);
        if (update.helped_reply && rev !== null) {
            applyHelped(channelId, update, isOpen, rev);
        }
        const counts = countsOf(update);

        if (rev !== null && heldRevision(ledger, update.root_id, "thread") >= rev) {
            return;
        }
        const roots = timelineRoots(channelId, update.root_id);
        if (roots.length > 0) {
            // the conversation's root is the copy whose pill a first reply brings; the motion is
            // the message's, recorded once for whichever copy the feed draws
            const isStarting = (roots[0].reply_count ?? 0) === 0 && update.reply_count > 0;
            for (const held of roots) {
                dependencies.timelines.markThread(channelId, update.root_id, moveRoot(held, update, isOpen));
            }
            if (isStarting) {
                dependencies.motion.threadStarted(roots[0]);
            }
        }
        moveRow(channelId, update.root_id, counts, isOpen);
        if (isOpen && state.thread?.root) {
            moveRoot(state.thread.root, update, true);
        }
        else if (isOpen) {
            pendingRootUpdate = update;
        }
        dependencies.timelines.applyEvent(channelId, "thread.updated", update);

        // a reply that arrived before this, from someone nothing held named, is named now
        if (isOpen && state.thread) {
            for (const reply of state.thread.replies.filter(r => r.sender_nick_name === undefined)) {
                nameFromRepliers(reply, update.repliers);
            }
        }
    }

    /** The sender's name and photo from the root's repliers, for a reply whose sender nothing held names. */
    function nameFromRepliers(message: TimelineMessage, repliers: Replier[] | null | undefined): void {
        const guid = message.person_alias_guid?.toLowerCase();
        const replier = guid ? repliers?.find(r => r.person_alias_guid.toLowerCase() === guid) : undefined;
        if (replier) {
            message.sender_nick_name = replier.nick_name;
            message.sender_last_name = replier.last_name;
            message.sender_avatar_url = replier.avatar_url;
        }
    }

    /** Takes a live reply of the open thread, naming its sender from what the thread holds. */
    function applyReply(created: MessageCreatedEvent): void {
        const thread = state.thread;
        const heldCopy = thread?.replies.find(r => r.id === created.id);
        if (!thread || heldCopy) {
            if (heldCopy) {
                reportLanded([heldCopy]);
            }
            return;
        }

        // the live copy names its sender; one from a platform that does not takes the name and
        // photo from the sender's newest message already held here
        const held = [...thread.replies].reverse().concat(thread.root ? [thread.root] : []);
        // a change that arrived before it, above its revision, is laid over it
        const arrived = layNewer(ledger, created as TimelineMessage, revOf(created));
        const sender = created.sender_nick_name !== undefined
            ? created
            : held.find(m => m.person_alias_guid === created.person_alias_guid && m.sender_nick_name !== undefined);
        const message = {
            ...arrived,
            sender_nick_name: sender?.sender_nick_name,
            sender_last_name: sender?.sender_last_name,
            sender_avatar_url: sender?.sender_avatar_url,
            sender_listed: sender?.sender_listed,
            sender_is_inactive: sender?.sender_is_inactive
        } as TimelineMessage;

        // A first-time replier has nothing held here, but is among the root's repliers once
        // thread.updated has told of their reply. The platform sends that after the reply itself,
        // so usually the name is filled in when thread.updated lands instead.
        if (!sender) {
            nameFromRepliers(message, thread.root?.repliers ?? pendingRootUpdate?.repliers);
        }
        insertReply(message);
        // One heard while the first page is out is part of that page, as the timeline holds such a
        // message until its page lands: the drawer draws them together, and neither rises.
        if (!thread.isLoading) {
            dependencies.motion.arrived(message, quoteKey(thread.channelId, thread.rootId));
        }
    }

    /**
     * Puts a reply in place by id, keeping what is held over a copy that carries less. A copy of
     * a reply already held is still reported, since it may be the first the sender hears of.
     */
    function insertReply(arrived: TimelineMessage): void {
        // held in the case the sender and the drawer compare keys in, in the one shape every copy has
        const message = holdMessage(undefined, arrived, mask);
        const thread = state.thread;
        if (!thread) {
            return;
        }

        revisions.indexQuote(thread.channelId, message);
        const { replies } = thread;
        const index = replies.findIndex(r => r.id >= message.id);
        if (index < 0 || replies[index].id !== message.id) {
            replies.splice(index < 0 ? replies.length : index, 0, message);
        }
        reportLanded([message]);
    }

    /**
     * Tells typing what a page of the open thread says: a reply of someone's held now ends the
     * typing a signal before it named, and the platform's answer of who is typing a reply is drawn.
     */
    function tellTyping(channelId: string, rootId: number, replies: readonly TimelineMessage[], typing: unknown, askedAt: number): void {
        for (const reply of replies) {
            dependencies.typing?.heldThrough(channelId, rootId, reply.person_alias_guid, reply.id);
        }
        if (typing !== undefined) {
            dependencies.typing?.stated(channelId, rootId, typing, askedAt);
        }
    }

    function reportLanded(messages: TimelineMessage[]): void {
        for (const message of messages) {
            if (message.client_key) {
                dependencies.onLanded?.(message);
            }
        }
    }

    revisions.register(dependencies.mask, (channelId, id, update) => {
        const thread = state.thread;
        if (thread?.channelId === channelId) {
            update(thread.root?.id === id ? thread.root : thread.replies.find(row => row.id === id), true);
        }
        if (isListShown) {
            update(state.list.rows.find(row => row.channel_id === channelId && row.root.id === id)?.root);
        }
    },
    // The open thread is of the conversation on screen, and closes with it.
    (channelId, isRefused) => {
        const { rows, isLoading, isRefreshing } = state.list;
        state.list.rows = rows.filter(row => row.channel_id !== channelId);
        if (isListShown && !isRefused && (state.list.rows.length < rows.length || isLoading || isRefreshing)) {
            // rooms lost together are each told in one turn, and one read answers for them all
            const mode = state.list.rows.length > 0 ? "refresh" : "fresh";
            state.list.isLoading = mode === "fresh";
            state.list.isRefreshing = mode === "refresh";
            const thisFetch = ++listFetch;
            queueMicrotask(() => thisFetch === listFetch && void fetchList(mode));
        }
    },
    () => {
        const thread = state.thread;
        if (thread) {
            maskHeld(thread.root ? [thread.root, ...thread.replies] : thread.replies, mask);
        }
        maskHeld(state.list.rows.map(row => row.root), mask);
    });

    /** Reads the list again, in place, while it is shown. */
    async function rereadList(rooms?: ReadonlySet<string>): Promise<ChatError | null> {
        if (!isListShown || (rooms && !state.list.rows.some(row => rooms.has(row.channel_id)))) {
            return null;
        }
        await fetchList("refresh");
        return state.list.error;
    }

    return {
        state,

        openList: async (channelId: string, tab: ThreadListTab = state.list.tab): Promise<void> => {
            if (isStopped) {
                return;
            }
            const list = state.list;
            // A panel opening draws its first page entering, so an opening starts from nothing, as
            // the first did; rows held since a close would be drawn at once and then played in
            // again. The tab is the person's choice for the page, kept across closing the panel
            // and changing conversation. While the list is shown, All lists the same threads from
            // any conversation, so it refreshes in place.
            const isSameList = isListShown && list.tab === tab && (tab === "all" || list.channelId === channelId);
            isListShown = true;
            list.channelId = channelId;
            list.tab = tab;
            state.followError = null;
            if (!isSameList) {
                list.rows = [];
                list.hasMore = false;
                list.error = null;
            }
            await fetchList(list.rows.length > 0 ? "refresh" : "fresh");
        },

        refresh: () => fetchList("refresh"),

        loadMore: async (): Promise<void> => {
            if (!state.list.hasMore || isLoadingMore || listCursor === null) {
                return;
            }
            await fetchList("more");
        },

        // What the list holds stays, its loading included, so the panel leaving keeps drawing what
        // it drew until it is gone rather than saying there are no threads. The page on its way is
        // dropped, and the next opening's fetch sets the loading afresh.
        closeList: (): void => {
            isListShown = false;
            listFetch++;
        },

        setHelped: async (id, helped) => {
            const open = state.thread;
            const reply = open?.replies.find(row => row.id === id);
            if (isStopped || !dependencies.pointsEnabled?.() || !open || !reply || reply.blocked || reply.deleted_at) {
                return false;
            }

            // Only the open that made the change owns its result. A later open
            // has its own page, and a late answer carries no revision to compare.
            const show = (value: boolean): void => {
                if (state.thread !== open) {
                    return;
                }
                const current = open.replies.find(row => row.id === id);
                if (!current || current.blocked || current.deleted_at) {
                    return;
                }
                current.helped = value;
                helpChanges.add(id);
            };

            // The timeline never borrows an optimistic value from a drawer
            // that might be closed before the server refuses it.
            const confirmed = (value: boolean): void => {
                if (state.thread !== open || !dependencies.pointsEnabled?.()) {
                    return;
                }
                show(value);
                for (const copy of dependencies.timelines.copies(open.channelId, id)) {
                    if (!copy.blocked && !copy.deleted_at) {
                        copy.helped = value;
                    }
                }
                dependencies.timelines.recordHelped(id, value);
            };

            awaitingHelp.set(id, helped);
            if (helped && !reply.helped) {
                dependencies.motion.helped(reply);
            }
            return helpedRule.save(String(id), {
                was: reply.helped === true,
                value: helped,
                show,
                ask: async (): Promise<SaveOutcome> => {
                    if (!dependencies.pointsEnabled?.()) {
                        return { isSaved: true, sent: null };
                    }
                    const result = await dependencies.call("chat_set_helped", { p_message_id: id, p_helped: helped });
                    if (!result.ok) {
                        return { isSaved: false, failure: failureWords(result.error) };
                    }
                    const answer = body<{ id: number, root_id: number, helped: boolean }>(result);
                    if (answer.id !== id || answer.root_id !== open.rootId || typeof answer.helped !== "boolean") {
                        throw new Error("Invalid helped answer");
                    }
                    return { isSaved: true, sent: answer.helped, data: answer.helped };
                },
                landed: value => {
                    // Once the echo has arrived, its revision and any that
                    // followed it are authoritative over this unnumbered answer.
                    if (awaitingHelp.has(id)) {
                        confirmed(value === true);
                    }
                },
                refused: failure => {
                    awaitingHelp.delete(id);
                    if (!dependencies.pointsEnabled?.()) {
                        return;
                    }
                    const current = state.thread === open ? open.replies.find(row => row.id === id) : null;
                    let text = failure.alone;
                    if (current && !current.blocked && !current.deleted_at) {
                        if (failure.connectionError) {
                            void rereadThread();
                        }
                        else {
                            text += current.helped ? " Your point is still there." : " No point was given.";
                        }
                    }
                    dependencies.notify?.({ code: "helped-refused", text, icon: "alert", tone: "failure" });
                }
            });
        },

        follow: async (rootId: number, isFollowing: boolean): Promise<boolean> => {
            if (isStopped) {
                return false;
            }
            if (state.followError?.rootId === rootId) {
                state.followError = null;
            }

            const thread = state.thread;
            const was = thread?.rootId === rootId ? thread.following : state.list.rows.find(r => r.root.id === rootId)?.following ?? !isFollowing;
            return followRule.save(`${rootId}`, {
                was,
                value: isFollowing,
                show: following => showFollowing(rootId, following),
                ask: async (): Promise<SaveOutcome> => {
                    const result = await dependencies.call("chat_follow_thread", { p_root_id: rootId, p_follow: isFollowing });
                    return result.ok ? { isSaved: true, data: result } : { isSaved: false, failure: failureWords(result.error) };
                },
                landed: data => {
                    const answer = body<FollowThreadAnswer>(data as Extract<CallResult, { ok: true }>);
                    const following = answer.following ?? isFollowing;
                    showFollowing(rootId, following);
                    // Unread is dropped only once an unfollow has landed, so a refused one loses nothing.
                    if (!following) {
                        clearUnread(rootId);
                    }

                    const open = state.thread;
                    if (open?.rootId === rootId && readKey && typeof answer.read_cursor === "number") {
                        open.readCursor = answer.read_cursor;
                        reader.open(readKey, answer.read_cursor);
                    }
                },
                refused: failure => {
                    state.followError = { rootId, isFollowing, failure };
                }
            });
        },

        openThread: (channelId: string, rootId: number): Promise<void> => {
            if (isStopped || isOpen(channelId, rootId)) {
                return threadLoad;
            }

            threadLoad = loadThread(channelId, rootId);
            return threadLoad;
        },

        isOpen,

        loadOlderReplies: (): Promise<void> => {
            const thread = state.thread;
            const oldest = thread?.replies[0];
            if (isStopped || !thread || !oldest || !thread.hasMore) {
                return Promise.resolve();
            }

            const thisOpen = threadOpen;
            const thisRead = threadRead;
            if (olderLoad && olderLoad.beforeId === oldest.id && olderLoad.open === thisOpen && olderLoad.read === thisRead) {
                return olderLoad.done;
            }

            const load = { beforeId: oldest.id, open: thisOpen, read: thisRead, done: Promise.resolve() };
            olderLoad = load;
            load.done = (async (): Promise<void> => {
                try {
                    const asked = revisions.sequence;
                    const result = await dependencies.call("chat_get_thread_history", { p_root_id: thread.rootId, p_before_id: oldest.id, p_limit: dependencies.limits().history_page_size });
                    // dropped when the thread was left, another older page got there first, or the thread was
                    // read again since the ask: the reread is the newer say about what is held, so the next
                    // scroll asks again after it
                    if (isStopped || thisOpen !== threadOpen || thisRead !== threadRead || !state.thread || state.thread.replies[0]?.id !== oldest.id) {
                        return;
                    }
                    if (!result.ok) {
                        state.thread.olderError = result.error;
                        return;
                    }

                    const page = body<ThreadPage>(result);
                    state.thread.olderError = null;
                    const older = (page.messages ?? []).filter(m => m.id < oldest.id).map(message => holdMessage(undefined, revisions.read(thread.channelId, message, revOf(page), asked), mask)).sort((a, b) => a.id - b.id);
                    state.thread.replies.unshift(...older);
                    reportLanded(older);
                    state.thread.hasMore = page.has_more === true;
                }
                finally {
                    if (olderLoad === load) {
                        olderLoad = null;
                    }
                }
            })();
            return load.done;
        },

        // The person's own newest reply on screen, stored, is the thread read to its end: saved at
        // once rather than on leaving, so a page that dies first never leaves their own words unread.
        seen: (messageId: number): void => {
            reader.seen(messageId);
            const newest = state.thread?.replies[state.thread.replies.length - 1];
            if (newest?.id === messageId && isOwnMessage(newest, me)) {
                void reader.flush();
            }
        },

        jumped: (): void => reader.jumped(() => heldRows(state.thread?.replies ?? [], state.thread?.hasMore ?? false, state.thread?.readCursor ?? null, dependencies.personAliasGuid)),

        closeThread: () => leaveThread(),

        attach: (targets: PageEventTargets): (() => void) => reader.attach(targets),

        applyEvent: (channelId: string, event: string, payload: unknown): void => {
            if (isStopped || !payload || typeof payload !== "object") {
                return;
            }

            if (event === "thread.updated") {
                const update = payload as ThreadUpdatedEvent;
                if (typeof update.root_id === "number") {
                    applyThreadUpdated(channelId, update);
                }
                return;
            }

            if (event === "message.created" && state.thread?.channelId === channelId && hasId(payload)) {
                const created = payload as MessageCreatedEvent;
                if (created.parent_id === state.thread.rootId) {
                    applyReply(created);
                }
            }
            else if (isMessageChange(event) || event === "message.pinned") {
                revisions.apply(channelId, event, payload);
            }
        },

        upsertReply: (channelId: string, message: TimelineMessage): void => {
            const rootId = message.parent_id;
            if (isStopped || rootId === null || rootId === undefined) {
                return;
            }

            // The platform makes whoever replies follow the thread, so every copy of it says so
            // now rather than at the next fetch.
            const thread = state.thread?.channelId === channelId && state.thread.rootId === rootId ? state.thread : null;
            if (thread) {
                thread.following = true;
                if (thread.root) {
                    thread.root.thread_following = true;
                }
            }
            for (const row of state.list.rows.filter(r => r.channel_id === channelId && r.root.id === rootId)) {
                row.following = true;
                row.root.thread_following = true;
            }
            dependencies.timelines.markThread(channelId, rootId, { thread_following: true });

            if (thread) {
                insertReply(message);
            }
        },

        whenLoaded: (channelId: string, change: () => void): void => {
            const thread = state.thread;
            if (isStopped || !thread || thread.channelId !== channelId) {
                return;
            }
            if (thread.isLoading) {
                whileLoading.push(change);
                return;
            }
            change();
        },

        rereadList,

        resync: (): void => {
            if (isStopped) {
                return;
            }
            // a first page the connection failed has nothing to lay over, so the thread opens again
            const open = state.thread;
            if (open?.error && isConnectionCause(open.error)) {
                void loadThread(open.channelId, open.rootId);
            }
            else {
                void rereadThread();
            }
        },

        repair: async (channelId: string, rev: number | null = null, isMoved: boolean = true): Promise<void> => {
            // a first page still out may be read at this very revision
            await threadLoad;
            const open = state.thread;
            const isBehind = isMoved && (rev === null || rev !== threadRev);
            if (open?.channelId === channelId && (isBehind || (open.refreshError && !isRefusedForGood(open.refreshError)))) {
                await rereadThread();
            }
        },

        refreshThread: () => void rereadThread(),

        stop: (): void => {
            isStopped = true;
            listFetch++;
            threadOpen++;
            threadRead++;
            whileLoading = [];
            followRule.stop();
            helpedRule.stop();
        }
    };
}
