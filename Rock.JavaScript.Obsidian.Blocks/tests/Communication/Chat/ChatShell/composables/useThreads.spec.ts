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
// Threads: the threads list, the thread page, following, the thread's read position and the live
// counts of a thread's root. The list is fetched when the panel opens, when the person switches
// tabs and when they press refresh, and at no other time; thread.updated changes its rows in place as
// it moves the conversation's root. An answer a newer fetch overtook is dropped, and nothing resolves into
// state once the threads are stopped.
// The thread's read position is saved as the channel's is, on events only: closing the thread,
// the window losing focus and the page going to the background, and only when a newer reply was
// on screen. A root's counts and faces follow thread.updated, and a followed root shows unread
// when someone else replied and the thread is not open.
//
// The composable these tests are written to, in useThreads.partial.ts:
//
//   createThreads(dependencies: {
//       call: (name: string, args: Record<string, unknown>) => Promise<CallResult>,  the shell's call path
//       timelines: Pick<Timelines, "state" | "keepThreadRead">,   the channel timelines, whose roots
//                                              thread.updated moves and an open thread keeps read
//       personAliasGuid: string                the reader, as repliers name people
//   }): Threads
//
//   Threads = {
//       state: {
//           list: { tab: "channel" | "all", channelId: string | null, rows: ThreadListRow[], hasMore: boolean,
//                   isLoading: boolean, isRefreshing: boolean, error: ChatError | null },
//           followError: { rootId: number, isFollowing: boolean, failure: { alone, besideRetry, canRetry } } | null,   the newest
//                   refused follow change: the change asked and why, for Try again
//           thread: { channelId: string, rootId: number, root: TimelineMessage | null,
//                     replies: TimelineMessage[] (oldest first), following: boolean, readCursor: number | null,
//                     hasMore: boolean, isLoading: boolean, error: ChatError | null,
//                     olderError: ChatError | null } | null
//       },
//       openList(channelId: string, tab?: "channel" | "all"): Promise<void>,   on the tab last chosen unless one is named
//       refresh(): Promise<void>,
//       loadMore(): Promise<void>,           the next 30 when the list is scrolled to its end
//       closeList(): void,
//       follow(rootId: number, isFollowing: boolean): Promise<boolean>,   shown at once; true once the newest lands
//       openThread(channelId: string, rootId: number): Promise<void>,
//       loadOlderReplies(): Promise<void>,
//       seen(messageId: number): void,       a reply of the open thread was on screen
//       closeThread(): Promise<void>,        saves the thread's read position
//       attach(targets: PageEventTargets): () => void,   saves on blur and on hidden
//       applyEvent(channelId: string, event: string, payload: unknown): void,
//       stop(): void
//   }
//
//   unfollowNotice: ToastNotice, the toast an unfollow shows once it lands.
//
// ThreadListRow is chat_list_threads' row; TimelineMessage gains repliers, thread_following and
// thread_unread, as chat_messages_json now answers them.
import { createThreads, unfollowNotice } from "../../../../../src/Communication/Chat/ChatShell/composables/useThreads.partial";
import { createTimelines } from "../../../../../src/Communication/Chat/ChatShell/composables/useHistory.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { createBlocks } from "../../../../../src/Communication/Chat/ChatShell/composables/useBlocks.partial";
import { PageEventTargets } from "../../../../../src/Communication/Chat/ChatShell/composables/useMarkRead.partial";
import { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";
import { HistoryPage, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { createMessageMotion } from "../../../../../src/Communication/Chat/ChatShell/messageMotion.partial";

// #region Fixtures

const channel = "c0000001-0000-4000-8000-000000000000";

/** The platform's page sizes, sizes no client would choose, so only the limits' are asked. */
const threadLimits = (): { history_page_size: number, thread_page_size: number } => ({ history_page_size: 23, thread_page_size: 17 });
const otherChannel = "c0000002-0000-4000-8000-000000000000";
const me = "a0000001-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";
const ben = "a0000003-0000-4000-8000-000000000000";

type Replier = { person_alias_guid: string, nick_name: string, last_name: string, avatar_url: string | null };

const annaReplier: Replier = { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null };
const benReplier: Replier = { person_alias_guid: ben, nick_name: "Ben", last_name: "Okafor", avatar_url: null };
const meReplier: Replier = { person_alias_guid: me, nick_name: "Jordan", last_name: "Ellis", avatar_url: null };

/** A message in the shape chat_messages_json answers, with the thread keys it now carries. */
function message(id: number, extra: Record<string, unknown> = {}): TimelineMessage {
    return {
        id,
        parent_id: null,
        quoted_message_id: null,
        quoted: null,
        shown_in_channel: false,
        person_alias_guid: anna,
        sender_nick_name: "Anna",
        sender_last_name: "Reyes",
        sender_avatar_url: null,
        sender_listed: true,
        message_type: "text",
        body: `message ${id}`,
        pieces: null,
        blocks: null,
        metadata: null,
        visibility: "visible",
        visibility_notice: null,
        reactions: [],
        reply_count: 0,
        last_reply_at: null,
        participant_count: 0,
        repliers: null,
        thread_following: null,
        thread_unread: null,
        created_at: "2026-10-13T09:00:00Z",
        edited_at: null,
        deleted_at: null,
        ...extra
    } as unknown as TimelineMessage;
}

/** A root with replies, as history and the thread page carry it. */
function root(id: number, extra: Record<string, unknown> = {}): TimelineMessage {
    return message(id, {
        reply_count: 2,
        last_reply_at: "2026-10-13T09:41:00Z",
        participant_count: 2,
        repliers: [annaReplier, benReplier],
        thread_following: true,
        thread_unread: false,
        ...extra
    });
}

/** A reply of a root. */
function reply(id: number, rootId: number, extra: Record<string, unknown> = {}): TimelineMessage {
    return message(id, { parent_id: rootId, ...extra });
}

/** One row of chat_list_threads, exactly its keys. */
function listRow(rootId: number, extra: Record<string, unknown> = {}): Record<string, unknown> {
    return {
        channel_id: channel,
        root: root(rootId),
        reply_count: 2,
        last_reply_at: "2026-10-13T09:41:00Z",
        last_reply_id: rootId + 2,
        participant_count: 2,
        following: true,
        has_unread: false,
        mention_count: 0,
        ...extra
    };
}

/** chat_list_threads' answer. */
function listAnswer(rows: Array<Record<string, unknown>>, hasMore = false): CallResult {
    return { ok: true, data: { threads: rows, has_more: hasMore } };
}

/** chat_get_thread_history's answer: the root, the replies newest first, and the reader's standing. */
function threadAnswer(rootMessage: TimelineMessage, newestFirst: TimelineMessage[], extra: Record<string, unknown> = {}): CallResult {
    return {
        ok: true,
        data: { root: rootMessage, messages: newestFirst, read_cursor: null, unread_count: 0, following: true, has_more: false, ...extra }
    };
}

/** A refusal as the shell's call path hands it over: a fetch that never reached the platform. */
const offline: CallResult = { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null };

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

type Call = { name: string, args: Record<string, unknown> };

/**
 * Threads over a fake call path. Each call takes the next answer queued for its function, a
 * result or a deferred the test resolves by hand; a function with nothing queued answers an
 * empty success.
 */
async function setup(historyPage?: HistoryPage, onLanded?: (message: TimelineMessage) => void, _unused?: () => boolean, catchUp = { page: 19, max: 40 }, blocked: string[] = [], typing?: Parameters<typeof createThreads>[0]["typing"]): Promise<{
    threads: ReturnType<typeof createThreads>,
    timelines: ReturnType<typeof createTimelines>,
    calls: Call[],
    answers: Record<string, Array<CallResult | Deferred<CallResult>>>,
    callsTo: (name: string) => Call[]
}> {
    const calls: Call[] = [];
    const answers: Record<string, Array<CallResult | Deferred<CallResult>>> = {};
    const timelines = createTimelines({
        motion: createMessageMotion(),
        mask: platformMask,
        limits: () => ({ history_page_size: 50 }),
        fetchPage: async () => historyPage ?? { messages: [], read_cursor: null, unread_count: 0, has_more: false }
    });
    await timelines.loadNewest(channel);

    const threads = createThreads({
        pointsEnabled: () => true,
        motion: createMessageMotion(),
        mask: platformMask,
        limits: threadLimits,
        call: (name, args) => {
            calls.push({ name, args });
            const next = answers[name]?.shift();
            if (!next) {
                return Promise.resolve({ ok: true, data: {} } as CallResult);
            }
            return "promise" in next ? next.promise : Promise.resolve(next);
        },
        timelines,
        personAliasGuid: me,
        catchUp: () => catchUp,
        isBlocked: guid => guid !== null && blocked.includes(guid.toLowerCase()),
        onLanded,
        typing
    });

    return { threads, timelines, calls, answers, callsTo: (name: string) => calls.filter(c => c.name === name) };
}

/** Lets every promise already settled run its continuations. */
async function settle(): Promise<void> {
    for (let i = 0; i < 10; i++) {
        await Promise.resolve();
    }
}

type Listeners = Record<string, Array<() => void>>;

/** The page's document and window, whose events the test fires. */
function page(): { targets: PageEventTargets, fire: (type: string) => void } {
    const onDocument: Listeners = {};
    const onWindow: Listeners = {};
    const add = (map: Listeners) => (type: string, listener: () => void): void => {
        (map[type] ??= []).push(listener);
    };
    const remove = (map: Listeners) => (type: string, listener: () => void): void => {
        map[type] = (map[type] ?? []).filter(l => l !== listener);
    };
    const targets: PageEventTargets = {
        document: { visibilityState: "visible", addEventListener: add(onDocument), removeEventListener: remove(onDocument) },
        window: { addEventListener: add(onWindow), removeEventListener: remove(onWindow) }
    };
    return {
        targets,
        fire: (type: string) => {
            if (type === "hidden" || type === "visible") {
                targets.document.visibilityState = type;
                (onDocument["visibilitychange"] ?? []).forEach(l => l());
            }
            else {
                (onWindow[type] ?? []).forEach(l => l());
            }
        }
    };
}

/** thread.updated as the channel topic carries it, exactly its keys. */
function threadUpdated(rootId: number, repliers: Replier[] | null, replyCount: number): Record<string, unknown> {
    return {
        channel_id: channel,
        root_id: rootId,
        reply_count: replyCount,
        last_reply_at: "2026-10-13T10:05:00Z",
        participant_count: repliers?.length ?? 0,
        repliers
    };
}

/** The root a channel's timeline holds. */
function timelineRoot(timelines: ReturnType<typeof createTimelines>, id: number): Record<string, unknown> {
    return timelines.state(channel).messages.find(m => m.id === id) as unknown as Record<string, unknown>;
}

// #endregion Fixtures

describe("the threads list is fetched", () => {
    test("when the panel opens, for the open conversation", async () => {
        const { threads, callsTo, answers } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40)])];

        await threads.openList(channel);

        expect(callsTo("chat_list_threads")).toEqual([
            { name: "chat_list_threads", args: expect.objectContaining({ p_channel_id: channel, p_limit: 17 }) }
        ]);
        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([40]);
        expect(threads.state.list.tab).toBe("channel");
    });

    test("when asked for All, every followed thread", async () => {
        const { threads, callsTo } = await setup();
        await threads.openList(channel);

        await threads.openList(channel, "all");

        const listCalls = callsTo("chat_list_threads");
        expect(listCalls).toHaveLength(2);
        expect(listCalls[1].args).toEqual(expect.objectContaining({ p_channel_id: null }));
        expect(threads.state.list.tab).toBe("all");
    });

    test("when the panel opens again, on the tab last chosen", async () => {
        const { threads, callsTo } = await setup();
        await threads.openList(channel);
        await threads.openList(channel, "all");
        threads.closeList();

        await threads.openList(channel);

        expect(threads.state.list.tab).toBe("all");
        const listCalls = callsTo("chat_list_threads");
        expect(listCalls).toHaveLength(3);
        expect(listCalls[2].args).toEqual(expect.objectContaining({ p_channel_id: null }));
    });

    // The panel draws what the list holds while it closes, so a closing panel keeps its rows to the end.
    test("closed, the list keeps its rows for the panel leaving, and asks nothing more", async () => {
        const { threads, callsTo, answers } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40), listRow(41)])];
        await threads.openList(channel);

        threads.closeList();

        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([40, 41]);
        expect(threads.state.list.isLoading).toBe(false);
        expect(threads.state.list.isRefreshing).toBe(false);
        expect(callsTo("chat_list_threads")).toHaveLength(1);
    });

    // Closed while its first page was on its way, the panel slid out saying there were no
    // threads: closing ended the loading, which drew the empty words for the leave. The leaving
    // panel holds the look it had, and the dropped page never lands.
    test("closed during its first load, the list keeps its loading look for the panel leaving, and the page never lands", async () => {
        const { threads, answers } = await setup();
        const page = deferred<CallResult>();
        answers.chat_list_threads = [page];
        const opening = threads.openList(channel);

        threads.closeList();
        page.resolve(listAnswer([listRow(40)]));
        await opening;

        expect(threads.state.list.isLoading).toBe(true);
        expect(threads.state.list.rows).toEqual([]);
    });

    // A panel opened draws its rows entering as its first page lands; rows held from before would
    // be drawn at once and then played in again under the reader, so an opening is always the first.
    test("when the panel opens again, afresh as at its first opening: nothing held is drawn until the first page lands", async () => {
        const { threads, answers } = await setup();
        const page = deferred<CallResult>();
        answers.chat_list_threads = [listAnswer([listRow(40)]), page];
        await threads.openList(channel);
        threads.closeList();

        const opening = threads.openList(channel);

        expect(threads.state.list.rows).toEqual([]);
        expect(threads.state.list.isLoading).toBe(true);
        expect(threads.state.list.isRefreshing).toBe(false);
        page.resolve(listAnswer([listRow(40), listRow(41)]));
        await opening;
        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([40, 41]);
        expect(threads.state.list.isLoading).toBe(false);
    });

    // All lists every followed thread whichever conversation is open, so it is the same list.
    test("on All, when the conversation changes, in place: the rows stay while the list refreshes", async () => {
        const { threads, callsTo, answers } = await setup();
        const refreshed = deferred<CallResult>();
        answers.chat_list_threads = [listAnswer([listRow(40)]), listAnswer([listRow(70, { channel_id: otherChannel }), listRow(40)]), refreshed];
        await threads.openList(channel);
        await threads.openList(channel, "all");

        const opening = threads.openList(otherChannel);

        expect(threads.state.list.tab).toBe("all");
        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([70, 40]);
        expect(threads.state.list.isLoading).toBe(false);
        expect(threads.state.list.isRefreshing).toBe(true);
        refreshed.resolve(listAnswer([listRow(70, { channel_id: otherChannel }), listRow(40)]));
        await opening;
        const listCalls = callsTo("chat_list_threads");
        expect(listCalls).toHaveLength(3);
        expect(listCalls[2].args).toEqual(expect.objectContaining({ p_channel_id: null }));
        expect(threads.state.list.channelId).toBe(otherChannel);
    });

    test("on This channel, when the conversation changes, afresh for the new conversation", async () => {
        const { threads, callsTo, answers } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40)]), deferred<CallResult>()];
        await threads.openList(channel);

        void threads.openList(otherChannel);

        expect(threads.state.list.tab).toBe("channel");
        expect(threads.state.list.rows).toEqual([]);
        expect(threads.state.list.isLoading).toBe(true);
        expect(callsTo("chat_list_threads")[1].args).toEqual(expect.objectContaining({ p_channel_id: otherChannel }));
    });

    test("when the person presses refresh", async () => {
        const { threads, callsTo } = await setup();
        await threads.openList(channel);

        await threads.refresh();

        expect(callsTo("chat_list_threads")).toHaveLength(2);
    });

    test("and at no other time: no event, thread or follow fetches it again", async () => {
        const { threads, timelines, callsTo, answers } = await setup({ messages: [root(40)], read_cursor: null, unread_count: 0, has_more: false });
        answers.chat_list_threads = [listAnswer([listRow(40)])];
        await threads.openList(channel);

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));
        threads.applyEvent(channel, "message.created", {
            id: 43, channel_id: channel, parent_id: 40, shown_in_channel: false, person_alias_guid: ben,
            message_type: "text", body: "hi", created_at: "2026-10-13T10:05:00Z"
        });
        threads.applyEvent(channel, "message.deleted", { id: 41, channel_id: channel, deleted_at: "2026-10-13T10:06:00Z" });
        await threads.follow(40, false);
        await threads.openThread(channel, 40);
        await threads.closeThread();
        await settle();

        expect(callsTo("chat_list_threads")).toHaveLength(1);
        expect(timelines.state(channel).messages).toHaveLength(1);
    });

    test("the next 30 when the list is scrolled to its end, after the last row by both cursor values", async () => {
        const { threads, callsTo, answers } = await setup();
        answers.chat_list_threads = [
            listAnswer([listRow(40), listRow(30, { last_reply_at: "2026-10-13T08:00:00Z" })], true),
            listAnswer([listRow(20)])
        ];
        await threads.openList(channel);

        await threads.loadMore();

        expect(callsTo("chat_list_threads")[1].args).toEqual(expect.objectContaining({
            p_channel_id: channel,
            p_before_last_reply_at: "2026-10-13T08:00:00Z",
            p_before_id: 30,
            p_limit: 17
        }));
        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([40, 30, 20]);
        expect(threads.state.list.hasMore).toBe(false);
    });

    test("a refresh reads as many pages as are loaded, so a person reading older threads keeps their place", async () => {
        const { threads, callsTo, answers } = await setup();
        const older = { last_reply_at: "2026-10-13T08:00:00Z" };
        const oldest = { last_reply_at: "2026-10-13T07:00:00Z" };
        answers.chat_list_threads = [
            listAnswer([listRow(40), listRow(30, older)], true),
            listAnswer([listRow(20, oldest)], true),
            listAnswer([listRow(50), listRow(40)], true),
            listAnswer([listRow(30, older), listRow(20, oldest)], true),
            listAnswer([listRow(10, oldest)])
        ];
        await threads.openList(channel);
        await threads.loadMore();

        await threads.refresh();

        expect(callsTo("chat_list_threads")).toHaveLength(4);
        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([50, 40, 30, 20]);
        expect(threads.state.list.hasMore).toBe(true);

        // the next page follows the last row read
        await threads.loadMore();
        expect(callsTo("chat_list_threads")[4].args).toEqual(expect.objectContaining({ p_before_last_reply_at: oldest.last_reply_at, p_before_id: 20 }));
        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([50, 40, 30, 20, 10]);
    });
});

describe("an answer overtaken by a newer fetch", () => {
    test("is dropped when it arrives after the newer one", async () => {
        const { threads, answers } = await setup();
        const first = deferred<CallResult>();
        const second = deferred<CallResult>();
        answers.chat_list_threads = [first, second];

        const opening = threads.openList(channel);
        const switching = threads.openList(channel, "all");
        second.resolve(listAnswer([listRow(70, { channel_id: otherChannel })]));
        await switching;
        first.resolve(listAnswer([listRow(40)]));
        await opening;

        expect(threads.state.list.tab).toBe("all");
        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([70]);
    });

    test("is dropped when it arrives before the newer one, which then replaces the rows", async () => {
        const { threads, answers } = await setup();
        const first = deferred<CallResult>();
        const second = deferred<CallResult>();
        answers.chat_list_threads = [first, second];

        const opening = threads.openList(channel);
        const refreshing = threads.refresh();
        first.resolve(listAnswer([listRow(40)]));
        await opening;

        // the older answer never reached the screen, so the list still waits for the newer one
        expect(threads.state.list.rows).toEqual([]);

        second.resolve(listAnswer([listRow(50)]));
        await refreshing;
        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([50]);
    });

    test("a thread page overtaken by opening another thread is dropped", async () => {
        const { threads, answers } = await setup();
        const first = deferred<CallResult>();
        const second = deferred<CallResult>();
        answers.chat_get_thread_history = [first, second];

        const openingFirst = threads.openThread(channel, 40);
        const openingSecond = threads.openThread(channel, 50);
        second.resolve(threadAnswer(root(50), [reply(52, 50), reply(51, 50)]));
        await openingSecond;
        first.resolve(threadAnswer(root(40), [reply(41, 40)]));
        await openingFirst;

        expect(threads.state.thread?.rootId).toBe(50);
        expect(threads.state.thread?.root?.id).toBe(50);
        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([51, 52]);
    });
});

describe("once the threads are stopped", () => {
    test("no list answer resolves into state", async () => {
        const { threads, answers } = await setup();
        const answer = deferred<CallResult>();
        answers.chat_list_threads = [answer];

        const opening = threads.openList(channel);
        threads.stop();
        answer.resolve(listAnswer([listRow(40)]));
        await opening;

        expect(threads.state.list.rows).toEqual([]);
    });

    test("no thread page resolves into state", async () => {
        const { threads, answers } = await setup();
        const answer = deferred<CallResult>();
        answers.chat_get_thread_history = [answer];

        const opening = threads.openThread(channel, 40);
        threads.stop();
        answer.resolve(threadAnswer(root(40), [reply(41, 40)]));
        await opening;

        expect(threads.state.thread?.root ?? null).toBeNull();
        expect(threads.state.thread?.replies ?? []).toEqual([]);
    });

    test("no follow answer resolves into state, and nothing more is fetched", async () => {
        const { threads, answers, calls } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40)])];
        await threads.openList(channel);
        const answer = deferred<CallResult>();
        answers.chat_follow_thread = [answer];

        const following = threads.follow(40, false);
        threads.stop();
        // a refusal would put the bell back; once stopped it reaches nothing
        answer.resolve(offline);
        await following;
        const callsAtStop = calls.length;
        await threads.refresh();
        await threads.openList(channel);

        expect(threads.state.list.rows[0].following).toBe(false);
        expect(threads.state.followError).toBeNull();
        expect(calls).toHaveLength(callsAtStop);
    });
});

describe("the thread page", () => {
    // The drawer waited quietly for chat to be back, so chat back opens again a thread whose first
    // page the connection failed; a reread has nothing to lay over.
    test("chat back opens again a thread whose first page the connection failed", async () => {
        const { threads, answers } = await setup();
        answers.chat_get_thread_history = [offline, threadAnswer(root(40), [reply(41, 40)])];

        await threads.openThread(channel, 40);
        expect(threads.state.thread?.error?.code).toBe("rpc.transport");

        threads.resync();
        await settle();

        expect(threads.state.thread?.error).toBeNull();
        expect(threads.state.thread?.root?.id).toBe(40);
        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41]);
    });

    // A pill pressed again, or a push for a reply of the thread on screen, opens what is open.
    test("opening the thread already open asks for nothing more and keeps what it holds, loading or loaded", async () => {
        const { threads, callsTo, answers } = await setup();
        const page = deferred<CallResult>();
        answers.chat_get_thread_history = [page];

        const opening = threads.openThread(channel, 40);
        const openingAgain = threads.openThread(channel, 40);
        expect(threads.state.thread?.isLoading).toBe(true);
        page.resolve(threadAnswer(root(40), [reply(42, 40), reply(41, 40)], { following: true }));
        await openingAgain;

        // The second open waits on the first one's page rather than settling before it.
        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41, 42]);
        await opening;
        const held = threads.state.thread;
        await threads.openThread(channel, 40);

        expect(callsTo("chat_get_thread_history")).toHaveLength(1);
        expect(callsTo("chat_mark_thread_read")).toHaveLength(0);
        expect(threads.state.thread).toBe(held);
        expect(threads.state.thread).toEqual(expect.objectContaining({ isLoading: false, following: true }));
    });

    test("opening the thread already open asks for its first page again when that page failed", async () => {
        const { threads, callsTo, answers } = await setup();
        answers.chat_get_thread_history = [offline, threadAnswer(root(40), [reply(41, 40)])];
        await threads.openThread(channel, 40);
        expect(threads.state.thread?.error).not.toBeNull();

        await threads.openThread(channel, 40);

        expect(callsTo("chat_get_thread_history")).toHaveLength(2);
        expect(threads.state.thread).toEqual(expect.objectContaining({ error: null }));
        expect(threads.state.thread?.root?.id).toBe(40);
    });

    test("reads the newest replies and holds them oldest first, with the reader's follow", async () => {
        const { threads, callsTo, answers } = await setup();
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(43, 40), reply(42, 40), reply(41, 40)], { following: false, read_cursor: 41, has_more: true })];

        await threads.openThread(channel, 40);

        expect(callsTo("chat_get_thread_history")[0].args).toEqual(expect.objectContaining({ p_root_id: 40, p_limit: 23 }));
        expect(threads.state.thread).toEqual(expect.objectContaining({ channelId: channel, rootId: 40, following: false, readCursor: 41, hasMore: true }));
        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41, 42, 43]);
    });

    test("clears the root's unread mark in the conversation when it opens", async () => {
        const { threads, timelines } = await setup({ messages: [root(40, { thread_unread: true })], read_cursor: null, unread_count: 0, has_more: false });

        await threads.openThread(channel, 40);

        expect(timelineRoot(timelines, 40).thread_unread).toBe(false);
    });

    test("keeps the root read in a conversation whose history arrives after the thread opened", async () => {
        const { threads, timelines } = await setup({ messages: [root(40, { thread_unread: true })], read_cursor: null, unread_count: 0, has_more: false });

        // opened from the All tab, its conversation chosen behind it and not yet loaded
        await threads.openThread(otherChannel, 40);
        await timelines.loadNewest(otherChannel);

        expect(timelines.state(otherChannel).messages.find(m => m.id === 40)?.thread_unread).toBe(false);
    });

    test("lets a later history show the root unread again once the thread is closed", async () => {
        const { threads, timelines } = await setup({ messages: [root(40, { thread_unread: true })], read_cursor: null, unread_count: 0, has_more: false });
        await threads.openThread(otherChannel, 40);
        await threads.closeThread();

        await timelines.loadNewest(otherChannel);

        expect(timelines.state(otherChannel).messages.find(m => m.id === 40)?.thread_unread).toBe(true);
    });

    test("reads older replies before the oldest held", async () => {
        const { threads, callsTo, answers } = await setup();
        answers.chat_get_thread_history = [
            threadAnswer(root(40), [reply(43, 40), reply(42, 40)], { has_more: true }),
            threadAnswer(root(40), [reply(41, 40)], { has_more: false })
        ];
        await threads.openThread(channel, 40);

        await threads.loadOlderReplies();

        expect(callsTo("chat_get_thread_history")[1].args).toEqual(expect.objectContaining({ p_root_id: 40, p_before_id: 42 }));
        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41, 42, 43]);
        expect(threads.state.thread?.hasMore).toBe(false);
    });

    // The drawer's top and a landing looking for a reply can both ask for the next older page.
    test("an older page asked for again while it is on its way is asked once, both asks ending with it", async () => {
        const { threads, callsTo, answers } = await setup();
        const older = deferred<CallResult>();
        answers.chat_get_thread_history = [
            threadAnswer(root(40), [reply(43, 40), reply(42, 40)], { has_more: true }),
            older
        ];
        await threads.openThread(channel, 40);

        let ended = 0;
        const first = threads.loadOlderReplies().then(() => ended++);
        const second = threads.loadOlderReplies().then(() => ended++);
        await settle();
        expect(callsTo("chat_get_thread_history")).toHaveLength(2);
        expect(ended).toBe(0);

        older.resolve(threadAnswer(root(40), [reply(41, 40)], { has_more: false }));
        await Promise.all([first, second]);

        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41, 42, 43]);
    });

    test("an older page of a thread left is not shared with the same thread opened again", async () => {
        const { threads, callsTo, answers } = await setup();
        const older = deferred<CallResult>();
        answers.chat_get_thread_history = [
            threadAnswer(root(40), [reply(43, 40), reply(42, 40)], { has_more: true }),
            older,
            threadAnswer(root(40), [reply(43, 40), reply(42, 40)], { has_more: true }),
            threadAnswer(root(40), [reply(41, 40)], { has_more: false })
        ];
        await threads.openThread(channel, 40);
        const left = threads.loadOlderReplies();
        await settle();

        await threads.closeThread();
        await threads.openThread(channel, 40);
        await threads.loadOlderReplies();

        expect(callsTo("chat_get_thread_history")).toHaveLength(4);
        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41, 42, 43]);

        older.resolve(threadAnswer(root(40), [reply(41, 40)], { has_more: false }));
        await left;
        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41, 42, 43]);
    });

    test("a failed older page is said apart from the first page's failure, and cleared by the next that answers", async () => {
        const { threads, answers } = await setup();
        answers.chat_get_thread_history = [
            threadAnswer(root(40), [reply(43, 40), reply(42, 40)], { has_more: true }),
            offline,
            threadAnswer(root(40), [reply(41, 40)], { has_more: false })
        ];
        await threads.openThread(channel, 40);

        await threads.loadOlderReplies();
        expect(threads.state.thread?.error).toBeNull();
        expect(threads.state.thread?.olderError).toEqual(expect.objectContaining({ code: "rpc.transport" }));

        await threads.loadOlderReplies();
        expect(threads.state.thread?.olderError).toBeNull();
        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41, 42, 43]);
    });

    test("takes a live reply of the open thread, and no other thread's", async () => {
        const { threads, answers } = await setup();
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)])];
        await threads.openThread(channel, 40);

        threads.applyEvent(channel, "message.created", {
            id: 42, channel_id: channel, parent_id: 40, shown_in_channel: false, person_alias_guid: ben,
            message_type: "text", body: "on my way", created_at: "2026-10-13T10:05:00Z"
        });
        threads.applyEvent(channel, "message.created", {
            id: 61, channel_id: channel, parent_id: 60, shown_in_channel: false, person_alias_guid: ben,
            message_type: "text", body: "elsewhere", created_at: "2026-10-13T10:06:00Z"
        });

        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41, 42]);
    });

    test("names a live reply by the name and photo it carries, before thread.updated lands", async () => {
        const { threads, answers } = await setup();
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)])];
        await threads.openThread(channel, 40);

        threads.applyEvent(channel, "message.created", {
            id: 42, channel_id: channel, parent_id: 40, shown_in_channel: false, person_alias_guid: ben,
            message_type: "text", body: "first time here", created_at: "2026-10-13T10:05:00Z",
            sender_nick_name: "Ben", sender_last_name: "Okafor", sender_avatar_url: "/ben.png", sender_listed: true
        });

        const named = threads.state.thread?.replies.find(r => r.id === 42);
        expect([named?.sender_nick_name, named?.sender_last_name, named?.sender_avatar_url]).toEqual(["Ben", "Okafor", "/ben.png"]);
    });

    // The platform sends a reply's message.created before the thread.updated its recount sends,
    // so a first-time replier is usually named when thread.updated lands.
    test("names a first-time replier's live reply once thread.updated lists them", async () => {
        const { threads, answers } = await setup();
        answers.chat_get_thread_history = [threadAnswer(root(40, { repliers: [annaReplier] }), [reply(41, 40)])];
        await threads.openThread(channel, 40);

        threads.applyEvent(channel, "message.created", {
            id: 42, channel_id: channel, parent_id: 40, shown_in_channel: false, person_alias_guid: ben,
            message_type: "text", body: "first time here", created_at: "2026-10-13T10:05:00Z"
        });
        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 2));

        const named = threads.state.thread?.replies.find(r => r.id === 42);
        expect([named?.sender_nick_name, named?.sender_last_name]).toEqual(["Ben", "Okafor"]);
    });

    test("names a first-time replier's live reply from the root's repliers when thread.updated came first", async () => {
        const { threads, answers } = await setup();
        answers.chat_get_thread_history = [threadAnswer(root(40, { repliers: [annaReplier] }), [reply(41, 40)])];
        await threads.openThread(channel, 40);

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 2));
        threads.applyEvent(channel, "message.created", {
            id: 42, channel_id: channel, parent_id: 40, shown_in_channel: false, person_alias_guid: ben,
            message_type: "text", body: "first time here", created_at: "2026-10-13T10:05:00Z"
        });

        const named = threads.state.thread?.replies.find(r => r.id === 42);
        expect([named?.sender_nick_name, named?.sender_last_name]).toEqual(["Ben", "Okafor"]);
    });

    test("keeps a reply that arrived live while the page was on its way", async () => {
        const { threads, answers } = await setup();
        const answer = deferred<CallResult>();
        answers.chat_get_thread_history = [answer];
        const opening = threads.openThread(channel, 40);

        threads.applyEvent(channel, "message.created", {
            id: 44, channel_id: channel, parent_id: 40, shown_in_channel: false, person_alias_guid: ben,
            message_type: "text", body: "just now", created_at: "2026-10-13T10:05:00Z"
        });
        answer.resolve(threadAnswer(root(40), [reply(43, 40), reply(42, 40), reply(41, 40)]));
        await opening;

        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([41, 42, 43, 44]);
    });

    test("a reply in both the page and the live copy is held once, as the page carries it", async () => {
        const { threads, answers } = await setup();
        const answer = deferred<CallResult>();
        answers.chat_get_thread_history = [answer];
        const opening = threads.openThread(channel, 40);

        threads.applyEvent(channel, "message.created", {
            id: 43, channel_id: channel, parent_id: 40, shown_in_channel: false, person_alias_guid: anna,
            message_type: "text", body: "message 43", created_at: "2026-10-13T10:05:00Z"
        });
        answer.resolve(threadAnswer(root(40), [reply(43, 40), reply(42, 40)]));
        await opening;

        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([42, 43]);
        expect(threads.state.thread?.replies[1].sender_nick_name).toBe("Anna");
    });
});

describe("a resync, as when the people blocked change", () => {
    const blocked = { body: null, pieces: null, sender_nick_name: null, sender_last_name: null, sender_avatar_url: null, blocked: true };

    test("the open thread's newest page is laid over what is held by id, and a live reply newer than it stays", async () => {
        const h = await setup();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(3, 1), reply(2, 1, { person_alias_guid: ben })])];
        await h.threads.openThread(channel, 1);
        h.threads.applyEvent(channel, "message.created", { ...reply(4, 1), channel_id: channel });
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(3, 1), reply(2, 1, { person_alias_guid: ben, ...blocked })])];

        h.threads.resync();
        await settle();

        const replies = h.threads.state.thread?.replies ?? [];
        expect(replies.map(r => r.id)).toEqual([2, 3, 4]);
        expect(replies[0]).toMatchObject({ blocked: true, body: null, sender_nick_name: null });
        expect(h.callsTo("chat_get_thread_history").at(-1)?.args).toEqual({ p_root_id: 1, p_limit: 23 });
    });

    test("a held reply older than the newest page is read again in place, so a reader scrolled up keeps their place", async () => {
        const h = await setup();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(3, 1)], { has_more: true })];
        await h.threads.openThread(channel, 1);
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(2, 1, { person_alias_guid: ben })])];
        await h.threads.loadOlderReplies();
        h.answers["chat_get_thread_history"] = [
            threadAnswer(root(1), [reply(3, 1)], { has_more: true }),
            threadAnswer(root(1), [reply(2, 1, { person_alias_guid: ben, ...blocked })])
        ];

        h.threads.resync();
        await settle();

        const replies = h.threads.state.thread?.replies ?? [];
        expect(replies.map(r => r.id)).toEqual([2, 3]);
        expect(replies[0]).toMatchObject({ blocked: true, body: null, sender_nick_name: null });
        expect(h.threads.state.thread?.hasMore).toBe(false);
        expect(h.callsTo("chat_get_thread_history").slice(-2).map(c => c.args)).toEqual([
            { p_root_id: 1, p_limit: 23 },
            { p_root_id: 1, p_before_id: 3, p_limit: 19 }
        ]);
    });

    test("past the bound the oldest held replies are let go, and the drawer has more to read", async () => {
        const h = await setup(undefined, undefined, undefined, { page: 2, max: 3 });
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(5, 1), reply(4, 1)], { has_more: true })];
        await h.threads.openThread(channel, 1);
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(3, 1), reply(2, 1), reply(1, 1)], { has_more: true })];
        await h.threads.loadOlderReplies();
        h.answers["chat_get_thread_history"] = [
            threadAnswer(root(1), [reply(5, 1), reply(4, 1)], { has_more: true }),
            threadAnswer(root(1), [reply(3, 1), reply(2, 1)], { has_more: true })
        ];

        h.threads.resync();
        await settle();

        expect(h.threads.state.thread?.replies.map(r => r.id)).toEqual([2, 3, 4, 5]);
        expect(h.threads.state.thread?.hasMore).toBe(true);
        expect(h.callsTo("chat_get_thread_history").length).toBe(4);
    });

    test("of two rereads out at once, an older answer landing last is dropped", async () => {
        const h = await setup();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(2, 1, { person_alias_guid: ben })])];
        await h.threads.openThread(channel, 1);
        const unblockedRead = deferred<CallResult>();
        const blockedRead = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [unblockedRead, blockedRead];

        h.threads.resync();
        await settle();
        h.threads.resync();
        await settle();
        blockedRead.resolve(threadAnswer(root(1), [reply(2, 1, { person_alias_guid: ben, ...blocked })]));
        await settle();
        unblockedRead.resolve(threadAnswer(root(1), [reply(2, 1, { person_alias_guid: ben, body: "words" })]));
        await settle();

        expect(h.threads.state.thread?.replies[0]).toMatchObject({ id: 2, blocked: true, body: null });
    });

    test("an older page asked before the change and answered after the reread landed never shows the blocked person's words", async () => {
        const h = await setup();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(4, 1), reply(3, 1, { person_alias_guid: ben })], { has_more: true })];
        await h.threads.openThread(channel, 1);
        const older = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [older, threadAnswer(root(1), [reply(4, 1), reply(3, 1, { person_alias_guid: ben, ...blocked })], { has_more: true })];

        const loading = h.threads.loadOlderReplies();
        await settle();
        h.threads.resync();
        await settle();
        older.resolve(threadAnswer(root(1), [reply(2, 1, { person_alias_guid: ben, body: "words" })], { has_more: false }));
        await loading;
        await settle();

        const replies = h.threads.state.thread?.replies ?? [];
        expect(replies.some(r => r.body === "words")).toBe(false);
        expect(replies.map(r => r.id)).toEqual([3, 4]);
        expect(replies[0]).toMatchObject({ blocked: true, body: null });
        expect(h.threads.state.thread?.hasMore).toBe(true);
    });

    test("an older page landing while the reread is still out is let go, so the next scroll asks again through the new set", async () => {
        const h = await setup();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(4, 1), reply(3, 1)], { has_more: true })];
        await h.threads.openThread(channel, 1);
        const older = deferred<CallResult>();
        const reread = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [older, reread];

        const loading = h.threads.loadOlderReplies();
        await settle();
        h.threads.resync();
        await settle();
        older.resolve(threadAnswer(root(1), [reply(2, 1)], { has_more: false }));
        await loading;

        expect(h.threads.state.thread?.replies.map(r => r.id)).toEqual([3, 4]);
        expect(h.threads.state.thread?.hasMore).toBe(true);
    });

    test("an older page asked again once the reread is out asks afresh, rather than waiting on the one the reread drops", async () => {
        const h = await setup();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(4, 1), reply(3, 1)], { has_more: true })];
        await h.threads.openThread(channel, 1);
        const older = deferred<CallResult>();
        const reread = deferred<CallResult>();
        const again = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [older, reread, again];

        const first = h.threads.loadOlderReplies();
        await settle();
        h.threads.resync();
        await settle();
        const second = h.threads.loadOlderReplies();
        older.resolve(threadAnswer(root(1), [reply(2, 1)], { has_more: true }));
        again.resolve(threadAnswer(root(1), [reply(2, 1)], { has_more: false }));
        await Promise.all([first, second]);

        expect(h.callsTo("chat_get_thread_history").length).toBe(4);
        expect(h.threads.state.thread?.replies.map(r => r.id)).toEqual([2, 3, 4]);
        expect(h.threads.state.thread?.hasMore).toBe(false);
    });

    test("a page still on its way when the resync asks lands first, and the resync's is laid over it", async () => {
        const h = await setup();
        const first = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [first, threadAnswer(root(1), [reply(2, 1, blocked)])];
        const opening = h.threads.openThread(channel, 1);

        h.threads.resync();
        await settle();
        first.resolve(threadAnswer(root(1), [reply(2, 1)]));
        await opening;
        await settle();

        expect(h.threads.state.thread?.replies[0]).toMatchObject({ id: 2, blocked: true, body: null });
    });

    test("the list is read again only while it is shown", async () => {
        const h = await setup();
        await h.threads.openList(channel);
        h.threads.rereadList();
        await settle();
        const shown = h.callsTo("chat_list_threads").length;
        h.threads.closeList();

        h.threads.rereadList();
        await settle();

        expect(shown).toBe(2);
        expect(h.callsTo("chat_list_threads").length).toBe(2);
        expect(h.callsTo("chat_get_thread_history").length).toBe(0);
    });
});

describe("the thread's read position", () => {
    async function opened(readCursor: number | null): Promise<Awaited<ReturnType<typeof setup>>> {
        const harness = await setup();
        harness.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(43, 40), reply(42, 40), reply(41, 40)], { read_cursor: readCursor })];
        await harness.threads.openThread(channel, 40);
        return harness;
    }

    test("is saved on close with the newest reply that was on screen", async () => {
        const { threads, callsTo } = await opened(41);
        threads.seen(42);
        threads.seen(43);
        threads.seen(42);

        await threads.closeThread();

        expect(callsTo("chat_mark_thread_read")).toEqual([
            { name: "chat_mark_thread_read", args: { p_root_id: 40, p_message_id: 43 } }
        ]);
        expect(threads.state.thread).toBeNull();
    });

    // A page can die before it leaves the thread, and the person's own words must not come back
    // as unread to them.
    test("is saved as the person's own newest reply is seen, once, and leaving sends nothing more", async () => {
        const harness = await setup();
        harness.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(43, 40, { person_alias_guid: me }), reply(42, 40), reply(41, 40, { person_alias_guid: me })], { read_cursor: 40 })];
        await harness.threads.openThread(channel, 40);
        const saved = (): unknown[] => harness.callsTo("chat_mark_thread_read").map(c => c.args.p_message_id);

        harness.threads.seen(41);
        harness.threads.seen(42);
        expect(saved()).toEqual([]);

        harness.threads.seen(43);
        expect(saved()).toEqual([43]);

        await settle();
        await harness.threads.closeThread();
        expect(saved()).toEqual([43]);
    });

    // The replies above and below the one a link names were never on screen.
    test("after a jump moves only over replies read on from the first unread, until the newest is seen", async () => {
        const saved = async (readCursor: number | null, seen: number[]): Promise<unknown[]> => {
            const { threads, callsTo } = await opened(readCursor);
            threads.jumped();
            seen.forEach(id => threads.seen(id));
            await threads.closeThread();
            return callsTo("chat_mark_thread_read").map(c => c.args.p_message_id);
        };

        expect(await saved(41, [42])).toEqual([42]);
        expect(await saved(null, [42])).toEqual([]);
        expect(await saved(null, [42, 43])).toEqual([43]);
    });

    test.each([["left unread", [42], true], ["were read to the newest", [42, 43], false]] as const)("a jump whose replies %s leaves the root's mark so, with no answer to a save", async (_what, seen, isUnread) => {
        const { threads, timelines, answers } = await setup({ messages: [root(40, { thread_unread: true })], read_cursor: null, unread_count: 0, has_more: false });
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(43, 40), reply(42, 40), reply(41, 40)], { read_cursor: null })];
        answers.chat_mark_thread_read = [offline];
        await threads.openThread(channel, 40);
        threads.jumped();
        seen.forEach(id => threads.seen(id));
        await threads.closeThread();
        expect(timelineRoot(timelines, 40).thread_unread).toBe(isUnread);
    });

    test("is not saved on close when nothing newer than the stored position was seen", async () => {
        const { threads, callsTo } = await opened(43);
        threads.seen(42);
        threads.seen(43);

        await threads.closeThread();

        expect(callsTo("chat_mark_thread_read")).toEqual([]);
    });

    test("is not saved when no reply was on screen at all", async () => {
        const { threads, callsTo } = await opened(null);

        await threads.closeThread();

        expect(callsTo("chat_mark_thread_read")).toEqual([]);
    });

    test("is saved when the window loses focus, once for what was seen", async () => {
        const { threads, callsTo } = await opened(41);
        const { targets, fire } = page();
        threads.attach(targets);
        threads.seen(43);

        fire("blur");
        await settle();
        fire("blur");
        await settle();

        expect(callsTo("chat_mark_thread_read")).toEqual([
            { name: "chat_mark_thread_read", args: { p_root_id: 40, p_message_id: 43 } }
        ]);
    });

    test("is saved when the page goes to the background, and not when it comes back", async () => {
        const { threads, callsTo } = await opened(41);
        const { targets, fire } = page();
        threads.attach(targets);
        threads.seen(42);

        fire("visible");
        await settle();
        expect(callsTo("chat_mark_thread_read")).toEqual([]);

        fire("hidden");
        await settle();
        expect(callsTo("chat_mark_thread_read")).toEqual([
            { name: "chat_mark_thread_read", args: { p_root_id: 40, p_message_id: 42 } }
        ]);
    });

    test("is not saved on blur when no thread is open", async () => {
        const { threads, callsTo } = await setup();
        const { targets, fire } = page();
        threads.attach(targets);

        fire("blur");
        fire("hidden");
        await settle();

        expect(callsTo("chat_mark_thread_read")).toEqual([]);
    });

    test("stops listening once detached", async () => {
        const { threads, callsTo } = await opened(41);
        const { targets, fire } = page();
        const detach = threads.attach(targets);
        threads.seen(43);

        detach();
        fire("blur");
        await settle();

        expect(callsTo("chat_mark_thread_read")).toEqual([]);
    });

    /** Leaves root 40, held in the conversation, with 42 seen, and the save answering the given bold. */
    async function leftWith(threadUnread: boolean): Promise<Record<string, unknown>> {
        const { threads, timelines, answers } = await setup({ messages: [root(40)], read_cursor: null, unread_count: 0, has_more: false });
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(43, 40), reply(42, 40), reply(41, 40)], { read_cursor: 41 })];
        await threads.openThread(channel, 40);
        threads.seen(42);
        answers.chat_mark_thread_read = [{ ok: true, data: { read_cursor: 42, last_reply_id: 43, thread_unread: threadUnread } }];

        await threads.closeThread();
        await settle();

        return timelineRoot(timelines, 40);
    }

    // The newest reply, 43, is above the saved place in both; only the platform knows whether it is
    // by someone the reader blocked, so the root takes the bold it answers.
    test("leaves the root read when the platform answers it read, though a newer reply is stored", async () => {
        expect((await leftWith(false)).thread_unread).toBe(false);
    });

    test("leaves the root bold when the platform answers it bold", async () => {
        expect((await leftWith(true)).thread_unread).toBe(true);
    });

    // The thread's position is kept by the same tracker as a conversation's, keyed by the thread:
    // a failed save is tried again by the next event, and a failure for a thread since left
    // touches nothing of the thread open now.
    test("a failed save is tried again by the next event, and one for a thread left leaves the open thread's position alone", async () => {
        const { threads, callsTo, answers } = await opened(41);
        const { targets, fire } = page();
        threads.attach(targets);
        threads.seen(42);
        answers.chat_mark_thread_read = [offline];

        fire("blur");
        await settle();
        fire("blur");
        await settle();
        expect(callsTo("chat_mark_thread_read").map(c => c.args.p_message_id)).toEqual([42, 42]);

        threads.seen(43);
        const held = deferred<CallResult>();
        answers.chat_mark_thread_read = [held];
        fire("blur");
        answers.chat_get_thread_history = [threadAnswer(root(50), [reply(52, 50), reply(51, 50)], { read_cursor: 52 })];
        await threads.openThread(channel, 50);
        threads.seen(52);
        held.resolve(offline);
        await settle();

        fire("blur");
        await settle();
        expect(callsTo("chat_mark_thread_read").map(c => c.args)).toEqual([
            { p_root_id: 40, p_message_id: 42 },
            { p_root_id: 40, p_message_id: 42 },
            { p_root_id: 40, p_message_id: 43 }
        ]);
    });

    // A reply that arrives live while the thread's page is on its way is drawn, and seen, before
    // the page says where the reader was; it is not forgotten when the page lands.
    test("keeps a reply seen before the thread's page lands", async () => {
        const { threads, callsTo, answers } = await setup();
        const held = deferred<CallResult>();
        answers.chat_get_thread_history = [held];
        const opening = threads.openThread(channel, 40);
        threads.seen(43);

        held.resolve(threadAnswer(root(40), [reply(43, 40), reply(42, 40), reply(41, 40)], { read_cursor: 41 }));
        await opening;
        await threads.closeThread();

        expect(callsTo("chat_mark_thread_read")).toEqual([
            { name: "chat_mark_thread_read", args: { p_root_id: 40, p_message_id: 43 } }
        ]);
    });
});

describe("thread.updated", () => {
    test("moves a root's count, last reply and faces in the conversation", async () => {
        const { threads, timelines } = await setup({ messages: [root(40)], read_cursor: null, unread_count: 0, has_more: false });

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));

        const held = timelineRoot(timelines, 40);
        expect(held.reply_count).toBe(3);
        expect(held.last_reply_at).toBe("2026-10-13T10:05:00Z");
        expect(held.participant_count).toBe(2);
        expect(held.repliers).toEqual([benReplier, annaReplier]);
    });

    test("gives a root its first reply, so a new pill appears", async () => {
        const { threads, timelines } = await setup({ messages: [message(40)], read_cursor: null, unread_count: 0, has_more: false });

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [annaReplier], 1));

        expect(timelineRoot(timelines, 40).reply_count).toBe(1);
        expect(timelineRoot(timelines, 40).repliers).toEqual([annaReplier]);
    });

    test("moves the open thread's root in the drawer", async () => {
        const { threads, answers } = await setup();
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)])];
        await threads.openThread(channel, 40);

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));

        const drawerRoot = threads.state.thread?.root as unknown as Record<string, unknown>;
        expect(drawerRoot.reply_count).toBe(3);
        expect(drawerRoot.repliers).toEqual([benReplier, annaReplier]);
    });

    test("that lands while the drawer's page is on its way is laid over the root the page brings", async () => {
        const { threads, answers } = await setup();
        const answer = deferred<CallResult>();
        answers.chat_get_thread_history = [answer];
        const opening = threads.openThread(channel, 40);

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [annaReplier, benReplier], 2));
        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));
        // the page was read before the newest reply
        answer.resolve(threadAnswer(root(40), [reply(42, 40), reply(41, 40)]));
        await opening;

        const drawerRoot = threads.state.thread?.root as unknown as Record<string, unknown>;
        expect(drawerRoot.reply_count).toBe(3);
        expect(drawerRoot.last_reply_at).toBe("2026-10-13T10:05:00Z");
        expect(drawerRoot.repliers).toEqual([benReplier, annaReplier]);
    });

    test("for a thread left while its page was on its way is not laid over the next thread's root", async () => {
        const { threads, answers } = await setup();
        const first = deferred<CallResult>();
        answers.chat_get_thread_history = [first, threadAnswer(root(40), [reply(41, 40)])];
        void threads.openThread(channel, 40);
        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));
        await threads.closeThread();

        await threads.openThread(channel, 40);
        first.resolve(threadAnswer(root(40), [reply(41, 40)]));
        await settle();

        expect((threads.state.thread?.root as unknown as Record<string, unknown>).reply_count).toBe(2);
    });

    test("marks a followed root unread when someone else replied", async () => {
        const { threads, timelines } = await setup({ messages: [root(40, { thread_following: true, thread_unread: false })], read_cursor: null, unread_count: 0, has_more: false });

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));

        expect(timelineRoot(timelines, 40).thread_unread).toBe(true);
    });

    test("leaves a followed root read when the newest replier is the reader", async () => {
        const { threads, timelines } = await setup({ messages: [root(40, { thread_following: true, thread_unread: false })], read_cursor: null, unread_count: 0, has_more: false });

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [meReplier, benReplier], 3));

        expect(timelineRoot(timelines, 40).thread_unread).toBe(false);
    });

    test("leaves a followed root read when the newest replier is someone the reader blocked, as a reload answers it", async () => {
        const { threads, timelines } = await setup({ messages: [root(40, { thread_following: true, thread_unread: false })], read_cursor: null, unread_count: 0, has_more: false }, undefined, undefined, undefined, [ben]);

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));

        expect(timelineRoot(timelines, 40).reply_count).toBe(3);
        expect(timelineRoot(timelines, 40).thread_unread).toBe(false);
    });

    test("still marks it unread when someone else replied after the person blocked", async () => {
        const { threads, timelines } = await setup({ messages: [root(40, { thread_following: true, thread_unread: false })], read_cursor: null, unread_count: 0, has_more: false }, undefined, undefined, undefined, [ben]);

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [annaReplier, benReplier], 3));

        expect(timelineRoot(timelines, 40).thread_unread).toBe(true);
    });

    test("leaves a followed root read while its thread is open", async () => {
        const { threads, timelines, answers } = await setup({ messages: [root(40, { thread_following: true, thread_unread: false })], read_cursor: null, unread_count: 0, has_more: false });
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)])];
        await threads.openThread(channel, 40);

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));

        expect(timelineRoot(timelines, 40).thread_unread).toBe(false);
    });

    test("never marks a root the reader does not follow", async () => {
        const { threads, timelines } = await setup({ messages: [root(40, { thread_following: false, thread_unread: false })], read_cursor: null, unread_count: 0, has_more: false });

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));

        expect(timelineRoot(timelines, 40).reply_count).toBe(3);
        expect(timelineRoot(timelines, 40).thread_unread).toBe(false);
    });
});

// The panel draws a row from the row itself: its bold, count, time, faces and follow. thread.updated
// is heard for every thread of the open conversation, so its rows change as the conversation's pill
// does, with no fetch, each in its place: the order is the platform's, and settles at the next fetch.
describe("the threads list's rows, as thread.updated moves them", () => {
    /** thread.updated as chat_timeline_send sends it: the counts, and the room's revision. */
    function heard(rootId: number, repliers: Replier[], replyCount: number, rev: number, lastReplyAt = "2026-10-13T10:05:00Z"): Record<string, unknown> {
        return { ...threadUpdated(rootId, repliers, replyCount), last_reply_at: lastReplyAt, rev };
    }

    /** The list open on the conversation, holding these rows, newest reply first. */
    async function listed(rows: Array<Record<string, unknown>>, hasMore = false, blocked: string[] = []): Promise<Awaited<ReturnType<typeof setup>>> {
        const h = await setup(undefined, undefined, undefined, undefined, blocked);
        h.answers.chat_list_threads = [listAnswer(rows, hasMore)];
        await h.threads.openList(channel);
        return h;
    }

    /** Hands an event to the threads and then the timelines, in the order the shell does. */
    function deliver(h: Awaited<ReturnType<typeof setup>>, payload: Record<string, unknown>): void {
        h.threads.applyEvent(channel, "thread.updated", payload);
        h.timelines.applyEvent(channel, "thread.updated", payload);
    }

    const row = (h: Awaited<ReturnType<typeof setup>>, rootId: number): Record<string, unknown> =>
        h.threads.state.list.rows.find(r => r.root.id === rootId) as unknown as Record<string, unknown>;

    const order = (h: Awaited<ReturnType<typeof setup>>): number[] => h.threads.state.list.rows.map(r => r.root.id);

    test("a followed row takes someone else's reply in its place: its count, time and faces and the bold", async () => {
        const h = await listed([listRow(30, { last_reply_at: "2026-10-13T09:50:00Z" }), listRow(40)]);
        const rows = h.threads.state.list.rows;

        deliver(h, heard(40, [benReplier, annaReplier], 3, 7));

        expect(order(h)).toEqual([30, 40]);
        expect(h.threads.state.list.rows).toBe(rows);
        expect(row(h, 40)).toMatchObject({ reply_count: 3, last_reply_at: "2026-10-13T10:05:00Z", participant_count: 2, has_unread: true, mention_count: 0 });
        expect(row(h, 40).root).toMatchObject({ reply_count: 3, last_reply_at: "2026-10-13T10:05:00Z", participant_count: 2, repliers: [benReplier, annaReplier], thread_unread: true });
        expect(row(h, 30)).toMatchObject({ reply_count: 2, has_unread: false });
    });

    // Rows that would reorder stay where the person sees them, ties at one time included: the
    // middle row's reply does not lift it, and the top row's reply delete does not drop it.
    test("rows never reorder live, whichever row moves and however the times tie", async () => {
        const h = await listed([
            listRow(50, { last_reply_at: "2026-10-13T10:00:00Z" }),
            listRow(40, { last_reply_at: "2026-10-13T09:00:00Z" }),
            listRow(30, { last_reply_at: "2026-10-13T09:00:00Z" })
        ], true);

        deliver(h, heard(30, [benReplier], 3, 7, "2026-10-13T11:00:00Z"));
        deliver(h, heard(50, [annaReplier], 1, 8, "2026-10-13T09:00:00Z"));
        deliver(h, heard(40, [benReplier], 3, 9, "2026-10-13T08:00:00Z"));

        expect(order(h)).toEqual([50, 40, 30]);
        expect(row(h, 30)).toMatchObject({ reply_count: 3, last_reply_at: "2026-10-13T11:00:00Z" });
        expect(row(h, 50)).toMatchObject({ reply_count: 1, last_reply_at: "2026-10-13T09:00:00Z" });
        expect(row(h, 40)).toMatchObject({ reply_count: 3, last_reply_at: "2026-10-13T08:00:00Z" });
    });

    test("a reply by someone the reader blocked changes the row but leaves it read, as a reload answers it", async () => {
        const h = await listed([listRow(30, { last_reply_at: "2026-10-13T09:50:00Z" }), listRow(40)], false, [ben]);

        deliver(h, heard(40, [benReplier, annaReplier], 3, 7));

        expect(order(h)).toEqual([30, 40]);
        expect(row(h, 40)).toMatchObject({ reply_count: 3, has_unread: false });
    });

    test("the reader's own reply makes a row they did not follow followed, and leaves it read", async () => {
        const h = await listed([listRow(40, { following: false })]);

        deliver(h, heard(40, [meReplier, annaReplier], 3, 7));

        expect(row(h, 40)).toMatchObject({ reply_count: 3, has_unread: false, following: true });
        expect(row(h, 40).root).toMatchObject({ thread_following: true, thread_unread: false });
    });

    test("a row the reader does not follow changes and is never bold", async () => {
        const h = await listed([listRow(40, { following: false })]);

        deliver(h, heard(40, [benReplier, annaReplier], 3, 7));

        expect(row(h, 40)).toMatchObject({ reply_count: 3, has_unread: false, following: false });
    });

    test("a change at a revision already taken moves nothing back", async () => {
        const h = await listed([listRow(40)]);

        deliver(h, heard(40, [annaReplier, benReplier], 4, 8, "2026-10-13T10:06:00Z"));
        deliver(h, heard(40, [benReplier, annaReplier], 3, 7));

        expect(row(h, 40)).toMatchObject({ reply_count: 4, last_reply_at: "2026-10-13T10:06:00Z" });
        expect(h.threads.state.list.rows[0].root.repliers).toEqual([annaReplier, benReplier]);
    });

    // The conversation's timeline holds its events back while its page is on its way, so the list
    // orders the changes it takes by its own record of them.
    test("a repeat or an older change heard while the conversation's timeline records nothing moves nothing back", async () => {
        const h = await listed([listRow(40)]);

        h.threads.applyEvent(channel, "thread.updated", heard(40, [benReplier, annaReplier], 3, 7));
        h.threads.applyEvent(channel, "thread.updated", heard(40, [annaReplier, benReplier], 4, 8, "2026-10-13T10:06:00Z"));
        h.threads.applyEvent(channel, "thread.updated", heard(40, [benReplier, annaReplier], 3, 7));

        expect(row(h, 40)).toMatchObject({ reply_count: 4, last_reply_at: "2026-10-13T10:06:00Z" });
    });

    test("a thread left with no live reply leaves the list, as the platform lists it", async () => {
        const h = await listed([listRow(40), listRow(30, { last_reply_at: "2026-10-13T09:00:00Z" })]);

        deliver(h, heard(40, [], 0, 7, "2026-10-13T08:00:00Z"));

        expect(order(h)).toEqual([30]);
    });

    // A page read before the thread's last live reply went lists it; the change heard while the
    // page was on its way leaves it with none, so it is not listed, by the same rule.
    test("a page row whose thread lost its last live reply while the page was out is not listed", async () => {
        const h = await setup();
        const answer = deferred<CallResult>();
        h.answers.chat_list_threads = [answer];

        const opening = h.threads.openList(channel);
        deliver(h, heard(40, [], 0, 7, "2026-10-13T08:00:00Z"));
        answer.resolve(listAnswer([listRow(40), listRow(30, { last_reply_at: "2026-10-13T09:00:00Z" })]));
        await opening;

        expect(order(h)).toEqual([30]);
    });

    test("a page read before a change heard while it was on its way takes the change, and its bold", async () => {
        const h = await setup();
        const answer = deferred<CallResult>();
        h.answers.chat_list_threads = [answer];

        const opening = h.threads.openList(channel);
        deliver(h, heard(40, [benReplier, annaReplier], 3, 7));
        answer.resolve(listAnswer([listRow(40)]));
        await opening;

        expect(row(h, 40)).toMatchObject({ reply_count: 3, last_reply_at: "2026-10-13T10:05:00Z", has_unread: true });
        expect(row(h, 40).root).toMatchObject({ reply_count: 3, repliers: [benReplier, annaReplier], thread_unread: true });
    });

    // Heard before the fetch went out, the change was committed before the page was read, so the
    // page already shows it or something newer the room may no longer be heard saying.
    test("a page asked after a change was heard is not taken back to it", async () => {
        const h = await listed([listRow(40)]);
        deliver(h, heard(40, [benReplier, annaReplier], 3, 7));

        h.answers.chat_list_threads = [listAnswer([listRow(40, { reply_count: 5, last_reply_at: "2026-10-13T10:30:00Z", root: root(40, { reply_count: 5 }) })])];
        await h.threads.refresh();

        expect(row(h, 40)).toMatchObject({ reply_count: 5, last_reply_at: "2026-10-13T10:30:00Z" });
    });

    test("a row that carries the revision it was read at keeps what it shows over an older change", async () => {
        const h = await setup();
        const answer = deferred<CallResult>();
        h.answers.chat_list_threads = [answer];

        const opening = h.threads.openList(channel);
        deliver(h, heard(40, [benReplier, annaReplier], 3, 7));
        answer.resolve(listAnswer([listRow(40, { reply_count: 4, last_reply_at: "2026-10-13T10:10:00Z", rev: 8 })]));
        await opening;

        expect(row(h, 40)).toMatchObject({ reply_count: 4, last_reply_at: "2026-10-13T10:10:00Z" });
    });

    // The next page is asked after the last row as the platform listed it; a time the row took
    // live would skip or repeat the rows between.
    test("the next page is asked after the last row as read, whatever it shows since", async () => {
        const h = await listed([listRow(40, { last_reply_at: "2026-10-13T10:00:00Z" }), listRow(30, { last_reply_at: "2026-10-13T09:00:00Z" })], true);

        deliver(h, heard(30, [benReplier], 3, 7, "2026-10-13T11:00:00Z"));
        await h.threads.loadMore();

        expect(h.callsTo("chat_list_threads")[1].args).toEqual(expect.objectContaining({ p_before_last_reply_at: "2026-10-13T09:00:00Z", p_before_id: 30 }));
    });

    test("a page asked while the last row changes still lands, holding each thread once", async () => {
        const h = await listed([listRow(40, { last_reply_at: "2026-10-13T10:00:00Z" }), listRow(30, { last_reply_at: "2026-10-13T09:00:00Z" })], true);
        const more = deferred<CallResult>();
        h.answers.chat_list_threads = [more];

        const loading = h.threads.loadMore();
        deliver(h, heard(30, [benReplier], 1, 7, "2026-10-13T08:00:00Z"));
        // the platform now lists the moved row below the cursor, so the page brings it again
        more.resolve(listAnswer([listRow(30, { reply_count: 1, last_reply_at: "2026-10-13T08:00:00Z" }), listRow(20, { last_reply_at: "2026-10-13T07:00:00Z" })]));
        await loading;

        expect(order(h)).toEqual([40, 30, 20]);
        expect(row(h, 30)).toMatchObject({ reply_count: 1 });
        expect(h.threads.state.list.hasMore).toBe(false);
    });

    // Asked while a refresh is out, the page follows the rows the refresh replaces.
    test("a page asked after the old rows is dropped once the list is fetched again", async () => {
        const h = await listed([listRow(40, { last_reply_at: "2026-10-13T10:00:00Z" }), listRow(30, { last_reply_at: "2026-10-13T09:00:00Z" })], true);
        const refreshed = deferred<CallResult>();
        const more = deferred<CallResult>();
        h.answers.chat_list_threads = [refreshed, more];

        const refreshing = h.threads.refresh();
        const loading = h.threads.loadMore();
        refreshed.resolve(listAnswer([listRow(50), listRow(40)], true));
        await refreshing;
        more.resolve(listAnswer([listRow(20, { last_reply_at: "2026-10-13T07:00:00Z" })]));
        await loading;

        expect(order(h)).toEqual([50, 40]);
    });

    test("a page asked after the old rows is dropped once a fetch again finds no rows", async () => {
        const h = await listed([listRow(40, { last_reply_at: "2026-10-13T10:00:00Z" }), listRow(30, { last_reply_at: "2026-10-13T09:00:00Z" })], true);
        const refreshed = deferred<CallResult>();
        const more = deferred<CallResult>();
        h.answers.chat_list_threads = [refreshed, more];

        const refreshing = h.threads.refresh();
        const loading = h.threads.loadMore();
        refreshed.resolve(listAnswer([], false));
        await refreshing;
        more.resolve(listAnswer([listRow(20, { last_reply_at: "2026-10-13T07:00:00Z" })]));
        await loading;

        expect(order(h)).toEqual([]);
    });

    test("stays read while its thread is open, and leaving takes the bold the save answers", async () => {
        const h = await listed([listRow(40, { has_unread: true })]);
        h.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(42, 40), reply(41, 40)], { read_cursor: 41 })];
        await h.threads.openThread(channel, 40);
        h.threads.seen(42);

        deliver(h, heard(40, [benReplier, annaReplier], 3, 7));
        expect(row(h, 40).has_unread).toBe(false);

        h.answers.chat_mark_thread_read = [{ ok: true, data: { read_cursor: 42, last_reply_id: 43, thread_unread: true } }];
        await h.threads.closeThread();
        await settle();

        expect(row(h, 40).has_unread).toBe(true);
        expect(row(h, 40).root).toMatchObject({ thread_unread: true });
    });

    test("leaving a thread the reader does not follow never bolds its row", async () => {
        const h = await listed([listRow(40, { following: false, root: root(40, { thread_following: false }) })]);
        h.answers.chat_get_thread_history = [threadAnswer(root(40, { thread_following: false }), [reply(42, 40), reply(41, 40)], { read_cursor: 41, following: false })];
        await h.threads.openThread(channel, 40);
        h.threads.seen(42);

        h.answers.chat_mark_thread_read = [{ ok: true, data: { read_cursor: 42, last_reply_id: 43, thread_unread: true } }];
        await h.threads.closeThread();
        await settle();

        expect(row(h, 40)).toMatchObject({ has_unread: false });
        expect(row(h, 40).root).toMatchObject({ thread_unread: false });
    });

    // The badge counts unread mentions as the list was fetched: reading the thread reads them, and
    // a live reply that names the reader adds none until the next fetch.
    test("opening a row reads its bold and its mention badge on both its copies", async () => {
        const h = await listed([listRow(40, { has_unread: true, mention_count: 2, root: root(40, { thread_unread: true }) })]);
        h.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(42, 40), reply(41, 40)], { read_cursor: 41 })];

        await h.threads.openThread(channel, 40);

        expect(row(h, 40)).toMatchObject({ has_unread: false, mention_count: 0 });
        expect(row(h, 40).root).toMatchObject({ thread_unread: false });
    });

    test("a save that answers the thread read reads its mention badge too", async () => {
        const h = await listed([listRow(40)]);
        h.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(42, 40), reply(41, 40)], { read_cursor: 41 })];
        await h.threads.openThread(channel, 40);
        // the list fetched again while the thread is open, read before the position is saved
        h.answers.chat_list_threads = [listAnswer([listRow(40, { has_unread: true, mention_count: 1, root: root(40, { thread_unread: true }) })])];
        await h.threads.refresh();
        h.threads.seen(42);

        h.answers.chat_mark_thread_read = [{ ok: true, data: { read_cursor: 42, last_reply_id: 42, thread_unread: false } }];
        await h.threads.closeThread();
        await settle();

        expect(row(h, 40)).toMatchObject({ has_unread: false, mention_count: 0 });
    });

    // A save made while the thread stays open, as the window loses focus, answers the bold as one
    // made on leaving does, so a row the list fetched bold meanwhile is read at once.
    test("a save while the thread stays open reads its row's bold and mention badge", async () => {
        const h = await listed([listRow(40)]);
        h.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(42, 40), reply(41, 40)], { read_cursor: 41 })];
        await h.threads.openThread(channel, 40);
        h.answers.chat_list_threads = [listAnswer([listRow(40, { has_unread: true, mention_count: 1, root: root(40, { thread_unread: true }) })])];
        await h.threads.refresh();
        const { targets, fire } = page();
        h.threads.attach(targets);
        h.threads.seen(42);

        h.answers.chat_mark_thread_read = [{ ok: true, data: { read_cursor: 42, last_reply_id: 42, thread_unread: false } }];
        fire("blur");
        await settle();

        expect(h.threads.state.thread).not.toBeNull();
        expect(row(h, 40)).toMatchObject({ has_unread: false, mention_count: 0 });
        expect(row(h, 40).root).toMatchObject({ thread_unread: false });
    });

    // Her own reply is saved as it is seen. Its answer, on a slow line, was given before the reply
    // that came once she had left, so it says nothing of that one.
    test("an answer older than a reply heard since leaves the thread unread, and one that knows it reads it", async () => {
        const h = await setup({ messages: [root(40)], read_cursor: null, unread_count: 0, has_more: false });
        h.answers.chat_list_threads = [listAnswer([listRow(40)])];
        await h.threads.openList(channel);
        h.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40, { person_alias_guid: me })], { read_cursor: 40 })];
        await h.threads.openThread(channel, 40);
        const slow = deferred<CallResult>();
        h.answers.chat_mark_thread_read = [slow];
        h.threads.seen(41);
        await h.threads.closeThread();

        deliver(h, heard(40, [benReplier, meReplier], 3, 7));
        expect(row(h, 40).has_unread).toBe(true);
        slow.resolve({ ok: true, data: { read_cursor: 41, last_reply_id: 41, thread_unread: false } });
        await settle();

        expect(row(h, 40).has_unread).toBe(true);
        expect(row(h, 40).root).toMatchObject({ thread_unread: true });
        expect(timelineRoot(h.timelines, 40).thread_unread).toBe(true);

        h.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(42, 40), reply(41, 40, { person_alias_guid: me })], { read_cursor: 41 })];
        await h.threads.openThread(channel, 40);
        h.threads.seen(42);
        h.answers.chat_mark_thread_read = [{ ok: true, data: { read_cursor: 42, last_reply_id: 42, thread_unread: false } }];
        await h.threads.closeThread();
        await settle();
        expect(row(h, 40).has_unread).toBe(false);
        expect(timelineRoot(h.timelines, 40).thread_unread).toBe(false);
    });

    // A reply's time is when its sender's save began, so one that waited behind hers is stored after
    // it with an earlier time. Which came last cannot be told from the times.
    test("a reply stored after hers with an earlier time keeps the thread unread, and one taken back since does not", async () => {
        const h = await setup({ messages: [root(40)], read_cursor: null, unread_count: 0, has_more: false });
        h.answers.chat_list_threads = [listAnswer([listRow(40)])];
        await h.threads.openList(channel);
        h.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40, { person_alias_guid: me })], { read_cursor: 40 })];
        await h.threads.openThread(channel, 40);
        deliver(h, heard(40, [meReplier], 3, 6, "2026-10-13T10:05:00Z"));

        const slow = deferred<CallResult>();
        h.answers.chat_mark_thread_read = [slow];
        h.threads.seen(41);
        await h.threads.closeThread();
        deliver(h, heard(40, [benReplier, meReplier], 4, 7, "2026-10-13T10:04:58Z"));
        slow.resolve({ ok: true, data: { read_cursor: 41, last_reply_id: 41, thread_unread: false } });
        await settle();
        expect(row(h, 40).has_unread).toBe(true);
        expect(timelineRoot(h.timelines, 40).thread_unread).toBe(true);

        h.answers.chat_get_thread_history = [threadAnswer(root(40), [reply(42, 40), reply(41, 40, { person_alias_guid: me })], { read_cursor: 41 })];
        await h.threads.openThread(channel, 40);
        const second = deferred<CallResult>();
        h.answers.chat_mark_thread_read = [second];
        h.threads.seen(42);
        const left = h.threads.closeThread();
        deliver(h, heard(40, [annaReplier, benReplier, meReplier], 5, 8, "2026-10-13T10:06:00Z"));
        deliver(h, heard(40, [benReplier, meReplier], 4, 9, "2026-10-13T10:04:58Z"));
        second.resolve({ ok: true, data: { read_cursor: 42, last_reply_id: 42, thread_unread: false } });
        await left;
        expect(row(h, 40).has_unread).toBe(false);
        expect(timelineRoot(h.timelines, 40).thread_unread).toBe(false);
    });

    test("a live reply leaves the mention badge as the list was fetched", async () => {
        const h = await listed([listRow(40, { has_unread: true, mention_count: 1, root: root(40, { thread_unread: true }) })]);

        deliver(h, heard(40, [benReplier, annaReplier], 3, 7));

        expect(row(h, 40)).toMatchObject({ has_unread: true, mention_count: 1 });
    });
});

describe("following", () => {
    test("an unfollowed row stays in the list, not following, until the next fetch", async () => {
        const { threads, callsTo, answers } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40), listRow(30)]), listAnswer([listRow(30)])];
        answers.chat_follow_thread = [{ ok: true, data: { following: false, read_cursor: null } }];
        await threads.openList(channel, "all");

        expect(await threads.follow(40, false)).toBe(true);

        expect(callsTo("chat_follow_thread")[0].args).toEqual({ p_root_id: 40, p_follow: false });
        expect(threads.state.list.rows.map(r => [r.root.id, r.following])).toEqual([[40, false], [30, true]]);

        await threads.refresh();
        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([30]);
    });

    test("on the All tab moves the root in the row's own conversation, not the list's", async () => {
        const { threads, timelines, answers } = await setup({ messages: [root(40, { thread_unread: true })], read_cursor: null, unread_count: 0, has_more: false });
        // the root lives in the other conversation only, the list opened from this one
        await timelines.loadNewest(otherChannel);
        timelines.state(channel).messages.splice(0);
        answers.chat_list_threads = [listAnswer([listRow(40, { channel_id: otherChannel })])];
        answers.chat_follow_thread = [{ ok: true, data: { following: false, read_cursor: null } }];
        await threads.openList(channel, "all");

        await threads.follow(40, false);

        const otherRoot = timelines.state(otherChannel).messages.find(m => m.id === 40);
        expect(otherRoot?.thread_following).toBe(false);
        expect(otherRoot?.thread_unread).toBe(false);
    });

    // A row's bell can be pressed and the row opened before the answer, and the list refreshed
    // under it, so a page that lands meanwhile was read before the change and is out of date.
    test("a thread page that lands while a change is out keeps the person's choice until the change's own answer", async () => {
        const { threads, answers } = await setup({ messages: [root(40)], read_cursor: null, unread_count: 0, has_more: false });
        answers.chat_list_threads = [listAnswer([listRow(40, { following: false })])];
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)], { following: false })];
        await threads.openList(channel);
        const answer = deferred<CallResult>();
        answers.chat_follow_thread = [answer];

        const following = threads.follow(40, true);
        await threads.openThread(channel, 40);

        expect(threads.state.thread?.following).toBe(true);

        answer.resolve({ ok: true, data: { following: true, read_cursor: 41 } });
        expect(await following).toBe(true);
        expect(threads.state.thread?.following).toBe(true);
    });

    test("a list page that lands while a change is out keeps the person's choice on its row", async () => {
        const { threads, answers } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40), listRow(30)]), listAnswer([listRow(40), listRow(30)])];
        await threads.openList(channel);
        const answer = deferred<CallResult>();
        answers.chat_follow_thread = [answer];

        const unfollowing = threads.follow(40, false);
        await threads.refresh();

        expect(threads.state.list.rows.map(r => [r.root.id, r.following, r.root.thread_following])).toEqual([[40, false, false], [30, true, true]]);

        answer.resolve({ ok: true, data: { following: false, read_cursor: null } });
        expect(await unfollowing).toBe(true);
        expect(threads.state.list.rows[0].following).toBe(false);
    });

    // The drawer's toggle does not wait for the answer, so it can be pressed twice in quick
    // succession; the second change waits for the first's answer, so the two never land crossed.
    test("two quick changes of one thread end where the person last left it, the second asked once the first is answered", async () => {
        const { threads, answers, callsTo } = await setup();
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)], { following: false })];
        await threads.openThread(channel, 40);
        const first = deferred<CallResult>();
        const second = deferred<CallResult>();
        answers.chat_follow_thread = [first, second];

        const following = threads.follow(40, true);
        const unfollowing = threads.follow(40, false);
        await settle();

        expect(callsTo("chat_follow_thread").map(c => c.args)).toEqual([{ p_root_id: 40, p_follow: true }]);
        expect(threads.state.thread?.following).toBe(false);

        first.resolve({ ok: true, data: { following: true, read_cursor: 41 } });
        expect(await following).toBe(false);
        await settle();

        // The first's answer is not the newest, so the bell stays where the person left it.
        expect(threads.state.thread?.following).toBe(false);
        expect(callsTo("chat_follow_thread").map(c => c.args)).toEqual([{ p_root_id: 40, p_follow: true }, { p_root_id: 40, p_follow: false }]);

        second.resolve({ ok: true, data: { following: false, read_cursor: null } });

        expect(await unfollowing).toBe(true);
        expect(threads.state.thread?.following).toBe(false);
        expect(threads.state.followError).toBeNull();
    });

    test("shows the change at once in the row, the drawer and the conversation's root, with nothing busy while the call is out", async () => {
        const { threads, timelines, answers } = await setup({ messages: [root(40)], read_cursor: null, unread_count: 0, has_more: false });
        answers.chat_list_threads = [listAnswer([listRow(40)])];
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)], { following: true })];
        await threads.openList(channel);
        await threads.openThread(channel, 40);
        const answer = deferred<CallResult>();
        answers.chat_follow_thread = [answer];

        const unfollowing = threads.follow(40, false);

        expect(threads.state.list.rows[0].following).toBe(false);
        expect(threads.state.thread?.following).toBe(false);
        expect(timelineRoot(timelines, 40).thread_following).toBe(false);
        expect("busyRootId" in threads.state.list).toBe(false);

        answer.resolve({ ok: true, data: { following: false, read_cursor: null } });
        expect(await unfollowing).toBe(true);
        expect(threads.state.list.rows[0].following).toBe(false);
        expect(threads.state.followError).toBeNull();
    });

    test("a refused change goes back to where it was and carries the reason and the change asked", async () => {
        const { threads, answers } = await setup(undefined, undefined, () => true);
        answers.chat_list_threads = [listAnswer([listRow(40)])];
        answers.chat_follow_thread = [offline];
        await threads.openList(channel);

        expect(await threads.follow(40, false)).toBe(false);

        expect(threads.state.list.rows[0].following).toBe(true);
        expect(threads.state.followError).toEqual({ rootId: 40, isFollowing: false, failure: { alone: "Chat is having trouble right now. Try again in a moment.", besideRetry: "Chat is having trouble right now.", canRetry: true, connectionError: expect.objectContaining({ code: "rpc.transport" }) } });
    });

    test("a change that reached nothing while the connection holds is not called offline", async () => {
        const { threads, answers } = await setup(undefined, undefined, () => false);
        answers.chat_list_threads = [listAnswer([listRow(40)])];
        answers.chat_follow_thread = [offline];
        await threads.openList(channel);

        await threads.follow(40, false);

        expect(threads.state.followError?.failure).toEqual({ alone: "Chat is having trouble right now. Try again in a moment.", besideRetry: "Chat is having trouble right now.", canRetry: true, connectionError: expect.objectContaining({ code: "rpc.transport" }) });
    });

    test("following a thread whose root is gone offers no Try again, which would only be refused again", async () => {
        const { threads, answers } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40)])];
        answers.chat_follow_thread = [{ ok: false, status: 400, error: { code: "rpc.message_not_found", severity: "failed", text: "That message no longer exists." }, retryAfterSeconds: null }];
        await threads.openList(channel);

        await threads.follow(40, false);

        expect(threads.state.followError?.failure).toEqual({ alone: "That message no longer exists.", besideRetry: "That message no longer exists.", canRetry: false });
    });

    test("a refusal carries the server's own sentence when it has one", async () => {
        const { threads, answers } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40)])];
        answers.chat_follow_thread = [{ ok: false, status: 403, error: { code: "authz.not_member", severity: "permission", text: "You're no longer in this channel." }, retryAfterSeconds: null }];
        await threads.openList(channel);

        await threads.follow(40, false);

        expect(threads.state.followError?.failure.alone).toBe("You're no longer in this channel.");
    });

    test("the newest change refused after an older one landed goes back to the older one", async () => {
        const { threads, answers } = await setup();
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)], { following: false })];
        await threads.openThread(channel, 40);
        const first = deferred<CallResult>();
        const second = deferred<CallResult>();
        answers.chat_follow_thread = [first, second];

        const following = threads.follow(40, true);
        const unfollowing = threads.follow(40, false);
        first.resolve({ ok: true, data: { following: true, read_cursor: 41 } });
        await following;
        second.resolve(offline);
        await unfollowing;

        expect(threads.state.thread?.following).toBe(true);
        expect(threads.state.followError).toEqual(expect.objectContaining({ rootId: 40, isFollowing: false }));
    });

    test("a new change of the thread clears its refusal", async () => {
        const { threads, answers } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40)])];
        answers.chat_follow_thread = [offline, { ok: true, data: { following: false, read_cursor: null } }];
        await threads.openList(channel);
        await threads.follow(40, false);

        const again = threads.follow(40, false);

        expect(threads.state.followError).toBeNull();
        expect(threads.state.list.rows[0].following).toBe(false);
        expect(await again).toBe(true);
    });

    test("the open thread's toggle follows the answer", async () => {
        const { threads, answers } = await setup();
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)], { following: false })];
        answers.chat_follow_thread = [{ ok: true, data: { following: true, read_cursor: 41 } }];
        await threads.openThread(channel, 40);

        await threads.follow(40, true);

        expect(threads.state.thread?.following).toBe(true);
    });

    // The platform makes whoever replies follow the thread, so a confirmed reply of the person's
    // own follows it here too, with no call of its own.
    test("a confirmed reply of the person's own follows the thread in the drawer, its root, the conversation's root and the list", async () => {
        const { threads, timelines, answers, callsTo } = await setup({ messages: [root(40, { thread_following: false })], read_cursor: null, unread_count: 0, has_more: false });
        answers.chat_list_threads = [listAnswer([listRow(40, { following: false, root: root(40, { thread_following: false }) })])];
        answers.chat_get_thread_history = [threadAnswer(root(40, { thread_following: false }), [reply(41, 40)], { following: false })];
        await threads.openList(channel, "all");
        await threads.openThread(channel, 40);
        expect(threads.state.thread?.following).toBe(false);

        threads.upsertReply(channel, reply(45, 40, { person_alias_guid: me }));

        expect(threads.state.thread?.following).toBe(true);
        expect(threads.state.thread?.root?.thread_following).toBe(true);
        expect(timelineRoot(timelines, 40).thread_following).toBe(true);
        expect(threads.state.list.rows.map(r => [r.root.id, r.following, r.root.thread_following])).toEqual([[40, true, true]]);
        expect(callsTo("chat_follow_thread")).toHaveLength(0);
    });

    test("a confirmed reply follows the conversation's root even with no thread open", async () => {
        const { threads, timelines } = await setup({ messages: [root(40, { thread_following: false })], read_cursor: null, unread_count: 0, has_more: false });

        threads.upsertReply(channel, reply(45, 40, { person_alias_guid: me }));

        expect(timelineRoot(timelines, 40).thread_following).toBe(true);
    });

    test("a list that fails to refresh keeps its rows and says so", async () => {
        const { threads, answers } = await setup();
        answers.chat_list_threads = [listAnswer([listRow(40)]), offline];
        await threads.openList(channel);

        await threads.refresh();

        expect(threads.state.list.rows.map(r => r.root.id)).toEqual([40]);
        expect(threads.state.list.error).toEqual(expect.objectContaining({ code: "rpc.transport" }));
    });

    // Following shows as the bell itself; only unfollowing says what it means, as a notify mode does.
    test("says what unfollowing means, in the design's words", () => {
        expect(unfollowNotice).toEqual(expect.objectContaining({ text: "You won't be notified about new replies", icon: "bell-off" }));
        expect(unfollowNotice.code).not.toBe("");
    });
});

// A reply the person sent carries its send's key on every copy, and a reply shown only in its
// thread never reaches the conversation's timeline, so the open thread reports each keyed reply
// as it lands there, from its page, live or as the send's answer, for the sender to let its row go.
describe("a reply carrying a send's key, as it reaches the open thread", () => {
    test("is reported from the thread's page, live, and as the send's answer; a reply with no key is not", async () => {
        const landed: Array<[number, unknown]> = [];
        const { threads, answers } = await setup(undefined, m => landed.push([m.id, m.client_key]));
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(42, 40, { client_key: "from-page" }), reply(41, 40)])];

        await threads.openThread(channel, 40);
        threads.applyEvent(channel, "message.created", { ...reply(43, 40, { client_key: "from-live" }), channel_id: channel });
        threads.upsertReply(channel, reply(44, 40, { client_key: "from-answer", person_alias_guid: me }));

        expect(landed).toEqual([[42, "from-page"], [43, "from-live"], [44, "from-answer"]]);
    });

    test("a copy of a reply already held is reported again, since it may be the first the sender hears of", async () => {
        const landed: number[] = [];
        const { threads, answers } = await setup(undefined, m => landed.push(m.id));
        answers.chat_get_thread_history = [threadAnswer(root(40), [])];
        await threads.openThread(channel, 40);

        threads.applyEvent(channel, "message.created", { ...reply(43, 40, { client_key: "k" }), channel_id: channel });
        threads.upsertReply(channel, reply(43, 40, { client_key: "k", person_alias_guid: me }));

        expect(threads.state.thread?.replies.map(r => r.id)).toEqual([43]);
        expect(landed).toEqual([43, 43]);
    });
});

describe("a block, as what the threads hold is masked where it is written", () => {
    /** Threads over a fake call path, masked through the blocks as the shell wires them. */
    function maskedThreads(): {
        threads: ReturnType<typeof createThreads>,
        blocks: ReturnType<typeof createBlocks>,
        answers: Record<string, Array<CallResult | Deferred<CallResult>>>
    } {
        const answers: Record<string, Array<CallResult | Deferred<CallResult>>> = {};
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        // eslint-disable-next-line prefer-const
        let blocks: ReturnType<typeof createBlocks>;
        const threads = createThreads({
            motion: createMessageMotion(),
            limits: threadLimits,
            call: name => {
                const next = answers[name]?.shift();
                if (!next) {
                    return Promise.resolve({ ok: true, data: {} } as CallResult);
                }
                return "promise" in next ? next.promise : Promise.resolve(next);
            },
            timelines,
            personAliasGuid: me,
            catchUp: () => ({ page: 19, max: 40 }),
            mask: m => blocks.mask(m),
            isBlocked: guid => blocks.isBlocked(guid)
        });
        blocks = createBlocks({
            call: async () => ({ ok: true, data: { people: [], blocked_aliases: [] } }),
            onChanged: () => undefined,
            remask: added => timelines.revisions.remask(added),
            notify: () => undefined
        });
        blocks.setAliases([]);
        return { threads, blocks, answers };
    }

    const benSaid = (messages: TimelineMessage[]): unknown[] => messages.filter(m => m.person_alias_guid === ben).map(m => m.body ?? m.sender_nick_name ?? null);

    test("a reread whose pages were read before the block and land after it shows none of his words", async () => {
        const h = maskedThreads();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(3, 1), reply(2, 1, { person_alias_guid: ben })])];
        await h.threads.openThread(channel, 1);
        const reread = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [reread];

        h.threads.resync();
        await settle();
        h.blocks.setAliases([ben]);
        reread.resolve(threadAnswer(root(1, { repliers: [benReplier, annaReplier] }), [reply(3, 1), reply(2, 1, { person_alias_guid: ben, body: "words" })]));
        await settle();

        const thread = h.threads.state.thread;
        expect(benSaid(thread?.replies ?? [])).toEqual([null]);
        expect(thread?.root?.repliers?.[0]).toEqual({ ...benReplier, nick_name: null, last_name: null, avatar_url: null });
    });

    test("an older page asked before the block lands collapsed, kept in place", async () => {
        const h = maskedThreads();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(4, 1)], { has_more: true })];
        await h.threads.openThread(channel, 1);
        const older = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [older];

        const loading = h.threads.loadOlderReplies();
        h.blocks.setAliases([ben]);
        older.resolve(threadAnswer(root(1), [reply(2, 1, { person_alias_guid: ben, body: "words" })], { has_more: false }));
        await loading;

        expect(h.threads.state.thread?.replies.map(r => r.id)).toEqual([2, 4]);
        expect(h.threads.state.thread?.replies[0]).toMatchObject({ blocked: true, body: null, sender_nick_name: null });
    });

    test("the counts that arrived while the drawer's page was on its way lay blank faces on the root written after a block", async () => {
        const h = maskedThreads();
        const first = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [first];
        const opening = h.threads.openThread(channel, 1);
        h.threads.applyEvent(channel, "thread.updated", threadUpdated(1, [benReplier], 3));

        h.blocks.setAliases([ben]);
        first.resolve(threadAnswer(root(1), [reply(2, 1)]));
        await opening;

        expect(h.threads.state.thread?.root?.repliers).toEqual([{ ...benReplier, nick_name: null, last_name: null, avatar_url: null }]);
    });

    test("a live edit or a showing again of the root or a reply that mentions him lays no face of his in the chip", async () => {
        const h = maskedThreads();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(2, 1)])];
        await h.threads.openThread(channel, 1);
        h.blocks.setAliases([ben]);
        const mentionsBen = [{ type: "text", text: "hi " }, { type: "mention", text: "@Ben Okafor", ...benReplier, avatar_url: "https://example.org/ben.jpg" }];

        h.threads.applyEvent(channel, "message.edited", { id: 1, channel_id: channel, body: "hi <@ben>", pieces: mentionsBen, edited_at: "t" });
        h.threads.applyEvent(channel, "message.visibility", { id: 2, channel_id: channel, state: "visible", notice: null, body: "hi <@ben>", pieces: mentionsBen });

        const chip = { type: "mention", text: "@Ben Okafor", person_alias_guid: ben, nick_name: null, last_name: null, avatar_url: null };
        expect(h.threads.state.thread?.root?.pieces?.[1]).toEqual(chip);
        expect(h.threads.state.thread?.replies[0].pieces?.[1]).toEqual(chip);
    });

    test("what is held, the drawer's root and replies and the list's roots, is masked in place at the block, the same objects", async () => {
        const h = maskedThreads();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(2, 1, { person_alias_guid: ben })])];
        h.answers["chat_list_threads"] = [listAnswer([listRow(5, { root: root(5, { person_alias_guid: ben }) })])];
        await h.threads.openThread(channel, 1);
        await h.threads.openList(channel);
        const heldReply = h.threads.state.thread?.replies[0];
        const heldRoot = h.threads.state.list.rows[0].root;

        h.blocks.setAliases([ben]);

        expect(h.threads.state.thread?.replies[0]).toBe(heldReply);
        expect(heldReply).toMatchObject({ blocked: true, body: null });
        expect(h.threads.state.list.rows[0].root).toBe(heldRoot);
        expect(heldRoot).toMatchObject({ blocked: true, body: null });
        expect(h.threads.state.thread?.root?.repliers?.[1]).toEqual({ ...benReplier, nick_name: null, last_name: null, avatar_url: null });
    });

    test("a list page asked before the block lands with his roots collapsed", async () => {
        const h = maskedThreads();
        const list = deferred<CallResult>();
        h.answers["chat_list_threads"] = [list];

        const opening = h.threads.openList(channel);
        h.blocks.setAliases([ben]);
        list.resolve(listAnswer([listRow(5, { root: root(5, { person_alias_guid: ben }) })]));
        await opening;

        expect(h.threads.state.list.rows[0].root).toMatchObject({ blocked: true, body: null });
    });
});

describe("the room's revision, as the open thread holds it", () => {
    function edited(id: number, body: string, rev: number): Record<string, unknown> {
        return { id, channel_id: channel, body, pieces: null, edited_at: `2026-09-23T11:00:${String(id % 60).padStart(2, "0")}Z`, rev };
    }

    test("withdrawn words leave quotes in the room and the open thread on the same live deletion", async () => {
        const original = root(1, { body: "private words" });
        const quote = () => ({ quoted_message_id: 1, quoted: { ...original, pieces: [{ type: "text", text: original.body }] } });
        const { threads, timelines, answers } = await setup({
            messages: [root(2, quote()), original], read_cursor: null, unread_count: 0, has_more: false, rev: 5
        });
        answers.chat_get_thread_history = [threadAnswer(root(2, quote()), [reply(3, 2, quote())], { rev: 5 })];
        await threads.openThread(channel, 2);
        const quotes = () => [timelines.state(channel).messages[1], threads.state.thread!.root!, threads.state.thread!.replies[0]].map(m => m.quoted);
        expect(quotes().map(q => q?.body)).toEqual(Array(3).fill("private words"));

        const forwarded = root(4, { quoted_message_id: 1, quoted: { ...original, kind: "forward" } });
        timelines.upsert(otherChannel, forwarded);
        timelines.applyEvent(channel, "message.edited", edited(1, "changed", 6));
        expect(quotes().map(q => q?.body)).toEqual(Array(3).fill("changed"));
        expect(timelines.state(otherChannel).messages[0].quoted?.body).toBe("private words");

        const deleted = { channel_id: channel, id: 1, deleted_at: "2026-12-17T10:00:00Z", rev: 7 };
        timelines.applyEvent(channel, "message.deleted", deleted);
        expect(timelines.state(channel).messages[0].body).toBeNull();
        expect(quotes().map(q => q?.body)).toEqual([null, null, null]);
        expect(quotes().every(q => q?.deleted_at && !q.pieces)).toBe(true);
        expect(timelines.state(otherChannel).messages[0].quoted?.body).toBeNull();
    });

    test("a reply hidden while the last page of a repair is out stays hidden", async () => {
        const { threads, answers, callsTo } = await setup();
        const newest = () => reply(4, 1, { visibility: "visible", body: "withdrawn" });
        const last = deferred<CallResult>();
        answers.chat_get_thread_history = [
            threadAnswer(root(1), [newest(), reply(3, 1), reply(2, 1)], { rev: 5 }),
            threadAnswer(root(1), [newest(), reply(3, 1)], { rev: 5, has_more: true }),
            last
        ];
        await threads.openThread(channel, 1);
        threads.repair(channel);
        await settle();
        expect(callsTo("chat_get_thread_history").at(-1)?.args.p_before_id).toBe(3);
        threads.applyEvent(channel, "message.visibility", { id: 4, state: "hidden", notice: "Hidden", rev: 6 });
        last.resolve(threadAnswer(root(1), [reply(2, 1)], { rev: 6 }));
        await settle();
        expect(threads.state.thread?.replies.at(-1)).toMatchObject({ visibility: "hidden", body: null });
    });

    test("a repair of the room reads the open thread's newest page again; a repair of another room reads nothing", async () => {
        const h = await setup();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(2, 1)], { rev: 5 })];
        await h.threads.openThread(channel, 1);

        h.threads.repair(otherChannel);
        await settle();
        expect(h.callsTo("chat_get_thread_history").length).toBe(1);

        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(3, 1), reply(2, 1)], { rev: 7 })];
        h.threads.repair(channel);
        await settle();

        expect(h.callsTo("chat_get_thread_history").at(-1)?.args).toEqual({ p_root_id: 1, p_limit: 23 });
        expect(h.threads.state.thread?.replies.map(r => r.id)).toEqual([2, 3]);
    });

    describe("told the revision its room is at", () => {
        const at = (rev: number | undefined, ...newestFirst: number[]): CallResult => threadAnswer(root(1), newestFirst.map(id => reply(id, 1)), rev === undefined ? {} : { rev });
        const failed = (status: number, code: string, severity: "failed" | "permission" = "failed"): CallResult => ({ ok: false, status, error: { code, severity, text: null }, retryAfterSeconds: null });
        const held = (h: Awaited<ReturnType<typeof setup>>): number[] | undefined => h.threads.state.thread?.replies.map(r => r.id);
        const reads = (h: Awaited<ReturnType<typeof setup>>): number => h.callsTo("chat_get_thread_history").length;

        async function openedAt5(...answers: Array<CallResult | Deferred<CallResult>>): Promise<Awaited<ReturnType<typeof setup>>> {
            const h = await setup();
            h.answers["chat_get_thread_history"] = [at(5, 2), ...answers];
            await h.threads.openThread(channel, 1);
            return h;
        }

        test("an open thread read at another revision is read again, one read at that one or in a room that did not move is not", async () => {
            const h = await openedAt5(at(7, 3, 2));
            await h.threads.repair(channel, 5, true);
            await h.threads.repair(channel, 7, false);
            expect(reads(h)).toBe(1);

            await h.threads.repair(channel, 7, true);
            await h.threads.repair(channel, 7, true);
            expect(held(h)).toEqual([2, 3]);
            expect(reads(h)).toBe(2);
        });

        test("a page without a revision never stands for the room's", async () => {
            const h = await setup();
            h.answers["chat_get_thread_history"] = [at(undefined, 2), at(undefined, 3, 2)];
            await h.threads.openThread(channel, 1);
            await h.threads.repair(channel, null, true);
            expect(held(h)).toEqual([2, 3]);
        });

        test("a first page still out serves when it was read there", async () => {
            const h = await setup();
            const first = deferred<CallResult>();
            h.answers["chat_get_thread_history"] = [first];
            void h.threads.openThread(channel, 1);
            const told = h.threads.repair(channel, 5, true);
            first.resolve(at(5, 2));
            await told;
            expect(reads(h)).toBe(1);
        });

        test.each([[408, "rpc.timeout"], [429, "rpc.rate_limited"], [503, "rpc.unavailable"]])("a read answered %i keeps the replies, says why, and is asked again at the same revision", async (status, code) => {
            const h = await openedAt5(failed(status, code), at(7, 3, 2));
            await h.threads.repair(channel, 7, true);
            expect(held(h)).toEqual([2]);
            expect(h.threads.state.thread?.refreshError).toMatchObject({ code });

            await h.threads.repair(channel, 7, false);
            expect(held(h)).toEqual([2, 3]);
            expect(h.threads.state.thread?.refreshError).toBeNull();
        });

        test("a refusal is said, and asked again only once the room moves", async () => {
            const h = await openedAt5(failed(403, "authz.not_readable", "permission"), at(9, 2));
            await h.threads.repair(channel, 7, true);
            await h.threads.repair(channel, 7, false);
            expect(h.threads.state.thread?.refreshError).toMatchObject({ code: "authz.not_readable" });
            expect(reads(h)).toBe(2);

            await h.threads.repair(channel, 9, true);
            expect(h.threads.state.thread?.refreshError).toBeNull();
        });

        test("an answer to an earlier visit neither lands in the thread opened again nor clears what it is owed", async () => {
            const late = deferred<CallResult>();
            const h = await openedAt5(late, at(7, 3, 2), failed(503, "rpc.unavailable"), at(9, 4, 3, 2));
            const earlier = h.threads.repair(channel, 7, true);
            await settle();
            await h.threads.closeThread();
            await h.threads.openThread(channel, 1);
            await h.threads.repair(channel, 9, true);
            late.resolve(at(7, 3, 2));
            await earlier;
            expect(h.threads.state.thread?.refreshError).not.toBeNull();

            await h.threads.repair(channel, 9, false);
            expect(held(h)).toEqual([2, 3, 4]);
        });

        test("a failed read a newer one overtook says nothing", async () => {
            const older = deferred<CallResult>();
            const h = await openedAt5(older, at(9, 3, 2));
            const first = h.threads.repair(channel, 7, true);
            await settle();
            await h.threads.repair(channel, 9, true);
            older.resolve(failed(503, "rpc.unavailable"));
            await first;
            expect(held(h)).toEqual([2, 3]);
            expect(h.threads.state.thread?.refreshError).toBeNull();
        });
    });

    test("a page read before a change above its revision does not undo it, and one read after it wins", async () => {
        const h = await setup();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(2, 1, { body: "old" })], { rev: 5 })];
        await h.threads.openThread(channel, 1);

        h.threads.applyEvent(channel, "message.edited", edited(2, "new", 7));
        h.threads.applyEvent(channel, "message.edited", edited(1, "root new", 8));
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1, { body: "root old" }), [reply(2, 1, { body: "old" })], { rev: 6 })];
        h.threads.repair(channel);
        await settle();
        expect(h.threads.state.thread?.replies[0].body).toBe("new");
        expect(h.threads.state.thread?.root?.body).toBe("root new");

        h.answers["chat_get_thread_history"] = [threadAnswer(root(1, { body: "root newest", edited_at: "2026-09-23T12:00:00Z" }), [reply(2, 1, { body: "newest", edited_at: "2026-09-23T12:00:00Z" })], { rev: 9 })];
        h.threads.repair(channel);
        await settle();
        expect(h.threads.state.thread?.replies[0].body).toBe("newest");
        expect(h.threads.state.thread?.root?.body).toBe("root newest");
    });

    test("an edit at or below the revision the thread's page was read at is not laid over it", async () => {
        const h = await setup();
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(2, 1, { body: "as read" })], { rev: 8 })];
        await h.threads.openThread(channel, 1);

        h.threads.applyEvent(channel, "message.edited", edited(2, "late", 7));

        expect(h.threads.state.thread?.replies[0].body).toBe("as read");
    });

    test("an edit that arrives while the thread's first page is on its way, above the page's revision, is laid over it", async () => {
        const h = await setup();
        const first = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [first];
        const opening = h.threads.openThread(channel, 1);
        await settle();

        h.threads.applyEvent(channel, "message.edited", edited(2, "while loading", 7));
        first.resolve(threadAnswer(root(1), [reply(2, 1, { body: "as read" })], { rev: 6 }));
        await opening;

        expect(h.threads.state.thread?.replies[0].body).toBe("while loading");
    });
});

// Each page of the open thread tells typing what it now holds and, on its first page, who the
// platform says is typing a reply, so a thread opened while someone types shows them.
describe("the open thread's typing", () => {
    // As the conversation's page, the thread's read takes its clock before the request goes, so
    // anyone heard while it is out is kept against its answer.
    test("the first page tells typing the clock as it was asked, before the request went", async () => {
        const told: number[] = [];
        const typing = {
            heldThrough: (): void => undefined,
            stated: (_channel: string, _root: number | null, _typists: unknown, askedAt: number): void => void told.push(askedAt)
        };
        const h = await setup(undefined, undefined, undefined, undefined, [], typing);
        const first = deferred<CallResult>();
        h.answers["chat_get_thread_history"] = [first];
        let clock = 1_000;
        const now = jest.spyOn(Date, "now").mockImplementation(() => clock);
        try {
            const opening = h.threads.openThread(channel, 1);
            await settle();
            clock = 2_000;
            first.resolve(threadAnswer(root(1), [reply(2, 1)], { typing: [] }));
            await opening;
        }
        finally {
            now.mockRestore();
        }

        expect(told).toEqual([1_000]);
    });

    test("the first page and a reread tell typing every reply they hold and the typists the first page answers", async () => {
        const told: string[] = [];
        const typing = {
            heldThrough: (channelId: string, rootId: number | null, alias: string | null | undefined, id: number): void => void told.push(`held ${rootId} ${id}`),
            stated: (channelId: string, rootId: number | null, typists: unknown): void => void told.push(`stated ${rootId} ${JSON.stringify(typists)}`)
        };
        const h = await setup(undefined, undefined, undefined, undefined, [], typing);
        const typists = [{ person_alias_guid: anna, after: 3, age_ms: 100 }];
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(3, 1), reply(2, 1)], { typing: typists })];
        await h.threads.openThread(channel, 1);
        expect(told).toEqual(["held 1 2", "held 1 3", `stated 1 ${JSON.stringify(typists)}`]);

        told.length = 0;
        h.answers["chat_get_thread_history"] = [threadAnswer(root(1), [reply(4, 1), reply(3, 1), reply(2, 1)])];
        h.threads.repair(channel);
        await settle();
        expect(told).toEqual(["held 1 2", "held 1 3", "held 1 4"]);
    });
});

// A root far back is drawn from the window a landing opened, not from the live timeline, so every
// mark the threads put on a root reaches the window's copy as it reaches the live one.
describe("a root held in a window far back", () => {
    /** Threads over timelines holding the newest at 90 and a window around root 40. */
    async function inWindow(rootExtra: Record<string, unknown>): Promise<{ threads: ReturnType<typeof createThreads>, windowRoot: () => TimelineMessage | undefined, answers: Record<string, CallResult[]> }> {
        const answers: Record<string, CallResult[]> = {};
        const page = (messages: TimelineMessage[], hasMore: boolean): HistoryPage => ({ messages, read_cursor: null, unread_count: 0, has_more: hasMore });
        const timelines = createTimelines({
            motion: createMessageMotion(),
            mask: platformMask,
            limits: () => ({ history_page_size: 50 }),
            fetchPage: async (_channelId, options) => options.beforeId !== undefined ? page([root(40, rootExtra)], true)
                : options.afterId !== undefined ? page([message(41)], true)
                    : page([message(90)], true)
        });
        await timelines.loadNewest(channel);
        expect(await timelines.openWindow(channel, 40)).toBe("held");

        const threads = createThreads({
            motion: createMessageMotion(),
            mask: platformMask,
            limits: threadLimits,
            call: name => Promise.resolve(answers[name]?.shift() ?? { ok: true, data: {} } as CallResult),
            timelines,
            personAliasGuid: me,
            catchUp: () => ({ page: 19, max: 40 }),
            isBlocked: () => false
        });

        return { threads, windowRoot: () => timelines.windowOf(channel)?.messages.find(m => m.id === 40), answers };
    }

    test("opening its thread clears its unread mark", async () => {
        const { threads, windowRoot } = await inWindow({ thread_following: true, thread_unread: true });

        await threads.openThread(channel, 40);

        expect(windowRoot()?.thread_unread).toBe(false);
    });

    test("an unfollow draws it not followed, and a follow followed again", async () => {
        const { threads, windowRoot } = await inWindow({ thread_following: true, thread_unread: false });
        await threads.openThread(channel, 40);

        await threads.follow(40, false);
        expect(windowRoot()?.thread_following).toBe(false);

        await threads.follow(40, true);
        expect(windowRoot()?.thread_following).toBe(true);
    });

    test("someone else's reply marks the followed root unread", async () => {
        const { threads, windowRoot } = await inWindow({ thread_following: true, thread_unread: false });

        threads.applyEvent(channel, "thread.updated", threadUpdated(40, [benReplier, annaReplier], 3));

        expect(windowRoot()?.thread_unread).toBe(true);
    });

    test("leaving its thread takes the bold the platform answers", async () => {
        const { threads, windowRoot, answers } = await inWindow({ thread_following: true, thread_unread: false });
        answers.chat_get_thread_history = [threadAnswer(root(40), [reply(43, 40), reply(42, 40), reply(41, 40)], { read_cursor: 41 })];
        await threads.openThread(channel, 40);
        threads.seen(42);
        answers.chat_mark_thread_read = [{ ok: true, data: { read_cursor: 42, last_reply_id: 43, thread_unread: true } }];

        await threads.closeThread();
        await settle();

        expect(windowRoot()?.thread_unread).toBe(true);
    });
});

test("a confirmed thank you follows a shared reply, a refusal keeps the truth", async () => {
    const shared = reply(2, 1, { shown_in_channel: true });
    const { threads, timelines, answers, callsTo } = await setup({ messages: [shared], read_cursor: null, unread_count: 0, has_more: false });
    answers.chat_get_thread_history = [threadAnswer(root(1, { person_alias_guid: me }), [shared])];
    await threads.openThread(channel, 1);
    const answer = deferred<CallResult>();
    answers.chat_set_helped = [answer, offline];
    const saving = threads.setHelped(2, true);
    expect(callsTo("chat_set_helped")[0].args).toEqual({ p_message_id: 2, p_helped: true });
    answer.resolve({ ok: true, data: { id: 2, root_id: 1, helped: true } } as CallResult);
    await saving;
    expect(threads.state.thread?.replies[0].helped).toBe(true);
    expect(timelineRoot(timelines, 2).helped).toBe(true);
    await threads.setHelped(2, false);
    expect(threads.state.thread?.replies[0].helped).toBe(true);
});

test("one revision moves the helpers in the feed, list and drawer, including the last withdrawal", async () => {
    const { threads, timelines, answers } = await setup({ messages: [root(40)], read_cursor: null, unread_count: 0, has_more: false });
    answers.chat_list_threads = [listAnswer([listRow(40)])];
    answers.chat_get_thread_history = [threadAnswer(root(40), [reply(41, 40)])];
    await threads.openList(channel);
    await threads.openThread(channel, 40);
    const helpers = { people: [benReplier], count: 1 };
    for (const [rev, helped, expected] of [[3, helpers, helpers], [5, null, null], [4, helpers, null]] as const) {
        const update = { ...threadUpdated(40, [benReplier], 2), rev, helped_by: helped };
        threads.applyEvent(channel, "thread.updated", update);
        timelines.applyEvent(channel, "thread.updated", update);
        for (const held of [timelineRoot(timelines, 40), threads.state.thread?.root, threads.state.list.rows[0].root]) {
            expect(held?.helped_by).toEqual(expected);
        }
    }
});

test("a refused press after leaving cannot mark the feed or replace the new drawer's state", async () => {
    const shared = reply(2, 1, { shown_in_channel: true });
    const { threads, timelines, answers } = await setup({ messages: [shared], read_cursor: null, unread_count: 0, has_more: false });
    const question = root(1, { person_alias_guid: me });
    answers.chat_get_thread_history = [threadAnswer(question, [shared]), threadAnswer(question, [{ ...shared, helped: true }])];
    await threads.openThread(channel, 1);
    const save = deferred<CallResult>();
    answers.chat_set_helped = [save];
    const saving = threads.setHelped(2, true);
    await threads.closeThread();
    await threads.openThread(channel, 1);
    save.resolve(offline);
    await saving;
    expect(threads.state.thread?.replies[0].helped).toBe(true);
    expect(timelineRoot(timelines, 2).helped).not.toBe(true);
});

test("two presses are serialized and a refused undo restores the first answer", async () => {
    const { threads, answers, callsTo } = await setup();
    answers.chat_get_thread_history = [threadAnswer(root(1, { person_alias_guid: me }), [reply(2, 1)])];
    await threads.openThread(channel, 1);
    const first = deferred<CallResult>();
    const second = deferred<CallResult>();
    answers.chat_set_helped = [first, second];
    const giving = threads.setHelped(2, true);
    expect(threads.state.thread?.replies[0].helped).toBe(true);
    const undoing = threads.setHelped(2, false);
    expect(callsTo("chat_set_helped")).toHaveLength(1);
    first.resolve({ ok: true, data: { id: 2, root_id: 1, helped: true } });
    await giving;
    expect(threads.state.thread?.replies[0].helped).toBe(false);
    expect(callsTo("chat_set_helped")[1].args.p_helped).toBe(false);
    second.resolve({ ok: false, status: 400, error: { code: "rpc.denied", severity: "failed" }, retryAfterSeconds: null });
    await undoing;
    expect(threads.state.thread?.replies[0].helped).toBe(true);
});

test("an edit removes a point in the list as well as the drawer, an older edit cannot put it back", async () => {
    const { threads, answers } = await setup();
    const pieces = [{ type: "mention", text: "@Ted", point: 1 as const, person_alias_guid: ben }, { type: "text", text: " ++" }];
    const question = root(1, { pieces });
    answers.chat_list_threads = [listAnswer([listRow(1, { root: question })])];
    answers.chat_get_thread_history = [threadAnswer(question, [reply(2, 1)])];
    await threads.openList(channel);
    await threads.openThread(channel, 1);
    threads.applyEvent(channel, "message.edited", { id: 1, rev: 4, pieces: null, body: "Thanks", edited_at: "2026-12-15T12:31:00Z" });
    threads.applyEvent(channel, "message.edited", { id: 1, rev: 3, pieces, body: "@Ted ++", edited_at: "2026-12-15T12:30:00Z" });
    expect(threads.state.thread?.root?.pieces).toBeNull();
    expect(threads.state.list.rows[0].root.pieces).toBeNull();
});

test("restoring a reply brings its confirmed point back with its body", async () => {
    const { threads, answers } = await setup();
    answers.chat_get_thread_history = [threadAnswer(root(1), [reply(2, 1, { visibility: "hidden" })])];
    await threads.openThread(channel, 1);
    threads.applyEvent(channel, "message.visibility", { id: 2, state: "visible", notice: null, body: "Answer", helped: true, rev: 5 });
    expect(threads.state.thread?.replies[0].helped).toBe(true);
});

test("a reply's mark follows its revision independently of other replies and the root", async () => {
    const shared = reply(2, 1, { shown_in_channel: true });
    const { threads, timelines, answers } = await setup({ messages: [shared], read_cursor: null, unread_count: 0, has_more: false, rev: 4 });
    answers.chat_get_thread_history = [threadAnswer(root(1), [reply(3, 1), shared], { rev: 4 })];
    await threads.openThread(channel, 1);
    const mark = (rev: number, id: number, helped: boolean): void => {
        const update = { ...threadUpdated(1, [benReplier], 2), rev, helped_reply: { id, helped } };
        threads.applyEvent(channel, "thread.updated", update);
        timelines.applyEvent(channel, "thread.updated", update);
    };
    const values = (): boolean[] => [timelineRoot(timelines, 2), ...threads.state.thread!.replies].map(m => !!m.helped);
    mark(3, 2, true);
    expect(values()).toEqual([false, false, false]);
    mark(8, 3, true);
    mark(6, 2, true);
    expect(values()).toEqual([true, true, true]);
    mark(9, 2, false);
    mark(7, 2, true);
    expect(values()).toEqual([false, false, true]);
});

test("a late give cannot reverse a local undo even when both saves have answered", async () => {
    const shared = reply(2, 1, { shown_in_channel: true });
    const { threads, timelines, answers } = await setup({ messages: [shared], read_cursor: null, unread_count: 0, has_more: false, rev: 1 });
    answers.chat_get_thread_history = [threadAnswer(root(1, { person_alias_guid: me }), [shared], { rev: 1 })];
    await threads.openThread(channel, 1);
    for (const helped of [true, false]) {
        answers.chat_set_helped = [{ ok: true, data: { id: 2, root_id: 1, helped } }];
        await threads.setHelped(2, helped);
    }
    for (const [rev, helped, expected] of [[2, true, false], [3, false, false], [4, true, true]] as const) {
        const update = { ...threadUpdated(1, [benReplier], 2), rev, helped_reply: { id: 2, helped } };
        threads.applyEvent(channel, "thread.updated", update);
        timelines.applyEvent(channel, "thread.updated", update);
        expect(threads.state.thread?.replies[0].helped).toBe(expected);
        expect(timelineRoot(timelines, 2).helped).toBe(expected);
    }
});

test("a lost save answer cannot roll back a confirmed thank you in the room or drawer", async () => {
    const shared = reply(2, 1, { shown_in_channel: true });
    const { threads, timelines, answers } = await setup({ messages: [shared], read_cursor: null, unread_count: 0, has_more: false, rev: 1 });
    answers.chat_get_thread_history = [threadAnswer(root(1, { person_alias_guid: me }), [shared], { rev: 1 }), deferred<CallResult>()];
    await threads.openThread(channel, 1);
    const save = deferred<CallResult>();
    answers.chat_set_helped = [save];
    const giving = threads.setHelped(2, true);
    threads.applyEvent(channel, "thread.updated", { ...threadUpdated(1, [benReplier], 2), rev: 2, helped_reply: { id: 2, helped: true } });
    save.resolve(offline);
    await giving;
    expect(timelineRoot(timelines, 2).helped).toBe(true);
    expect(threads.state.thread?.replies[0].helped).toBe(true);
});

test("a newer press heard after the echo wins over the older call's late answer", async () => {
    const shared = reply(2, 1, { shown_in_channel: true });
    const { threads, timelines, answers } = await setup({ messages: [shared], read_cursor: null, unread_count: 0, has_more: false, rev: 1 });
    answers.chat_get_thread_history = [threadAnswer(root(1, { person_alias_guid: me }), [shared], { rev: 1 })];
    await threads.openThread(channel, 1);
    const save = deferred<CallResult>();
    answers.chat_set_helped = [save];
    const giving = threads.setHelped(2, true);
    for (const [rev, helped] of [[2, true], [3, false]] as const) {
        const update = { ...threadUpdated(1, [benReplier], 2), rev, helped_reply: { id: 2, helped } };
        threads.applyEvent(channel, "thread.updated", update);
        timelines.applyEvent(channel, "thread.updated", update);
    }
    save.resolve({ ok: true, data: { id: 2, root_id: 1, helped: true } });
    await giving;
    expect(threads.state.thread?.replies[0].helped).toBe(false);
    expect(timelineRoot(timelines, 2).helped).toBe(false);
});

test("an older page cannot eat a live mark, a fresh page retires it and its delayed echo", async () => {
    const { threads, answers } = await setup();
    const reading = deferred<CallResult>();
    const question = root(1);
    const rows = [reply(2, 1)];
    answers.chat_get_thread_history = [reading, threadAnswer(question, rows, { rev: 6 })];
    const opening = threads.openThread(channel, 1);
    await settle();
    const mark = { ...threadUpdated(1, [benReplier], 2), rev: 4, helped_reply: { id: 2, helped: true } };
    threads.applyEvent(channel, "thread.updated", mark);
    reading.resolve(threadAnswer(question, rows, { rev: 2 }));
    await opening;
    expect(threads.state.thread?.replies[0].helped).toBe(true);
    threads.repair(channel);
    await settle();
    threads.applyEvent(channel, "thread.updated", { ...mark, rev: 5 });
    expect(threads.state.thread?.replies[0].helped).not.toBe(true);
});

test("a mark rejected by a newer channel page cannot leak into a drawer still loading", async () => {
    const shared = reply(2, 1, { shown_in_channel: true });
    const { threads, answers } = await setup({ messages: [shared], read_cursor: null, unread_count: 0, has_more: false, rev: 5 });
    const reading = deferred<CallResult>();
    answers.chat_get_thread_history = [reading];
    const opening = threads.openThread(channel, 1);
    await settle();
    threads.applyEvent(channel, "thread.updated", { ...threadUpdated(1, [benReplier], 2), rev: 4, helped_reply: { id: 2, helped: true } });
    reading.resolve(threadAnswer(root(1), [shared], { rev: 2 }));
    await opening;
    expect(threads.state.thread?.replies[0].helped).not.toBe(true);
});
