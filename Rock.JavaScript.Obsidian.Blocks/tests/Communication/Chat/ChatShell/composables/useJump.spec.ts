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
// Landing on a message in the conversation: a quote's jump to the original it quotes, and a
// mention's row in the inbox, which opens its conversation first. A landing on a message the
// conversation does not hold, however far back, opens a window around it; one on a message that
// is not there says so and stays at the newest. The newest landing asked for is the only one that lands: one
// asked before it, still fetching, never scrolls or flashes once the newer has, and nor does one
// whose conversation the person left.
//
// The landings these tests are written to, the frame's in useLandings.partial.ts, reached through
// useFrameView.partial.ts and mounted in a bare host since the frame lives as long as the block does:
//
//   useFrameView(dependencies: { shell, activeChannelId, rootElement, linkedReply, linkedMessage, campuses, showNotice }): {
//       landingReplyId: Ref<number | null>, landingMessageId: Ref<number | null>,
//       landOnReply(landing, origin?): Promise<void>,
//       onJump(messageId, isFromThread): Promise<void>,
//       landInConversation(channelId, messageId): Promise<"held" | "missing" | "stop">,
//       leaveWindow(channelId): void
//   }
import { mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, h, reactive, ref, shallowRef, watch } from "vue";
import { Frame, useFrameView } from "../../../../../src/Communication/Chat/ChatShell/composables/useFrameView.partial";
import { createTimelines } from "../../../../../src/Communication/Chat/ChatShell/composables/useHistory.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { ChatShell } from "../../../../../src/Communication/Chat/ChatShell/shell.partial";
import { HistoryPage, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { createMessageMotion } from "../../../../../src/Communication/Chat/ChatShell/messageMotion.partial";

// #region Fixtures

const channel = "c0000001-0000-4000-8000-000000000000";
const otherChannel = "c0000002-0000-4000-8000-000000000000";

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

async function settle(): Promise<void> {
    for (let i = 0; i < 10; i++) {
        await Promise.resolve();
    }
}

/**
 * A conversation's history, the newest page first, ten to a page: ids 100 down to 1, and in the
 * other conversation 200 down to 101, since a message's id is unique across conversations.
 */
function fetchPage(channelId: string, options: { limit: number, beforeId?: number, afterId?: number }): Promise<HistoryPage> {
    const newest = channelId === otherChannel ? 200 : 100;
    if (options.afterId !== undefined) {
        const after: number[] = [];
        for (let id = Math.max(options.afterId + 1, newest - 99); id <= Math.min(newest, options.afterId + 10); id++) {
            after.push(id);
        }
        const rows = after.map(id => ({ id, parent_id: null, person_alias_guid: "a0000002-0000-4000-8000-000000000000", message_type: "text", body: `m${id}`, created_at: "2026-10-18T09:00:00Z" }) as unknown as TimelineMessage);
        return Promise.resolve({ messages: rows, read_cursor: newest, unread_count: 0, has_more: options.afterId + 10 < newest });
    }
    const top = options.beforeId !== undefined ? Math.min(options.beforeId - 1, newest) : newest;
    const ids: number[] = [];
    for (let id = top; id > top - 10 && id > newest - 100; id--) {
        ids.push(id);
    }
    const messages = ids.map(id => ({ id, parent_id: null, person_alias_guid: "a0000002-0000-4000-8000-000000000000", message_type: "text", body: `m${id}`, created_at: "2026-10-18T09:00:00Z" }) as unknown as TimelineMessage);
    return Promise.resolve({ messages, read_cursor: newest, unread_count: 0, has_more: top - 10 > newest - 100 });
}

let host: VueWrapper | null = null;

afterEach(() => {
    host?.unmount();
    host = null;
});

/**
 * The landings over a stand-in shell with real timelines: selecting a conversation puts it on
 * screen and reads its newest page, as the shell's open does, and each page before or after a
 * message waits for the test to let it through while it holds them.
 *
 * A page opened by a link starts with no conversation on screen, as the page load's first
 * conversation is still to open: the test opens it with openByLoad, as the load does, putting it on
 * screen before its newest page has come. A thread whose replies have more before them fetches
 * nothing older, so a reply it does not hold stays out of reach.
 *
 * The ids in gone are messages the person no longer sees, hidden, deleted or from someone they
 * blocked since the page was read, which no page gives back.
 */
async function setup(link: { linkedMessage?: { channelId: string, messageId: number }, linkedReply?: { channelId: string, rootId: number, messageId: number | null }, isThreadLong?: boolean } | null = null, gone: number[] = []): Promise<{
    jump: Frame,
    timelines: ReturnType<typeof createTimelines>,
    active: { value: string | null },
    landed: number[],
    namedAtOpen: Array<number | null>,
    olderPages: Array<Deferred<void>>,
    holdOlderPages: () => void,
    shell: { selectChannel: (channelId: string) => Promise<"opened">, pins: { state: { channelId: string | null } }, search: { state: { rows: unknown[] } } },
    notices: Array<{ code: string, text: string }>,
    openByLoad: (channelId: string) => Promise<void>
}> {
    const olderPages: Array<Deferred<void>> = [];
    let isHolding = false;
    const timelines = createTimelines({
        motion: createMessageMotion(),
        mask: platformMask,
        limits: () => ({ history_page_size: 50 }),
        fetchPage: async (channelId, options) => {
            if (isHolding && (options.beforeId !== undefined || options.afterId !== undefined)) {
                const gate = deferred<void>();
                olderPages.push(gate);
                await gate.promise;
            }
            const page = await fetchPage(channelId, options);
            return { ...page, messages: page.messages.filter(message => !gone.includes(message.id)) };
        }
    });
    const active = ref<string | null>(link ? null : channel);
    if (!link) {
        await timelines.loadNewest(channel);
    }

    const notices: Array<{ code: string, text: string }> = [];
    let opening: Promise<void> = Promise.resolve();
    // the message named for the feed as each open starts, which the room's feed is drawn with
    const namedAtOpen: Array<number | null> = [];
    let jump!: Frame;
    const shell = {
        reveal: { state: { isMainRevealed: true } },
        state: reactive({ hiddenPanes: { conversation: false, thread: false } }),
        timelines,
        // no room known before sign-in, so the frame starts on the list
        openingRoom: () => null,
        // a second select of the conversation still opening waits for that open, and answers how it
        // went, as the shell's does; every conversation here is one the reader may read
        selectChannel: async (channelId: string): Promise<"opened"> => {
            namedAtOpen.push(jump.landingMessageId.value);
            if (channelId !== active.value) {
                active.value = channelId;
                opening = timelines.loadNewest(channelId);
            }
            await opening;
            return "opened";
        },
        loadOlder: async (): Promise<void> => {
            await timelines.loadOlder(active.value!);
        },
        // the pinned list of the conversation open, and the results of a search
        pins: { state: { channelId: null as string | null } },
        search: {
            state: { rows: [] as unknown[], rooms: {} as Record<string, unknown> },
            opened: () => undefined
        },
        rooms: { searchRoomFound: () => undefined },
        // a thread opens holding its root's next three replies
        threads: {
            state: reactive({ thread: null as { channelId: string, rootId: number, replies: Array<{ id: number }>, hasMore: boolean } | null }),
            isOpen: (): boolean => false,
            openThread: async (channelId: string, rootId: number): Promise<void> => {
                shell.threads.state.thread = { channelId, rootId, replies: [1, 2, 3].map(i => ({ id: rootId + i })), hasMore: link?.isThreadLong === true };
            },
            loadOlderReplies: async () => undefined
        },
        mentions: { threadOpened: () => undefined },
        // no card open, which a profile in the column would follow
        profile: { state: { card: null } },
        // no quote, edit, file or GIF begun anywhere
        messageActions: { state: { quotes: {}, editing: null } },
        scheduled: { queuedEdit: { value: null } },
        trayOf: () => ({ files: [], gif: null }),
        // no message handed back to New message
        directMessages: { returned: null }
    };

    // every toast the frame showed, by its code

    host = mount(defineComponent({
        setup() {
            jump = useFrameView({
                shell: shallowRef(shell as unknown as ChatShell),
                activeChannelId: active,
                rootElement: ref(),
                linkedReply: link?.linkedReply ?? null,
                linkedMessage: link?.linkedMessage ?? null,
                campuses: [],
                showNotice: notice => notices.push(notice)
            });
            return () => h("div");
        }
    }));

    // Landed is named and held in the conversation on screen: a landing is named as its room opens,
    // before the room holds it, and the feed lands on it once it does.
    const landed: number[] = [];
    watch(() => {
        const id = jump.landingMessageId.value;
        const channelId = active.value;
        const drawn = channelId === null ? [] : timelines.windowOf(channelId)?.messages ?? timelines.state(channelId).messages;
        return id !== null && drawn.some(message => message.id === id) ? id : null;
    }, id => {
        if (id !== null) {
            landed.push(id);
        }
    }, { flush: "sync" });

    // The page load's open: the conversation is on screen at once, its newest page still to come.
    // Settled long enough for a link's landing to fetch the older pages it may, so a test reads
    // where it ended.
    const openByLoad = async (channelId: string): Promise<void> => {
        active.value = channelId;
        opening = timelines.loadNewest(channelId);
        await opening;
        for (let i = 0; i < 5; i++) {
            await settle();
        }
    };

    return { jump, timelines, active, landed, namedAtOpen, olderPages, holdOlderPages: () => isHolding = true, shell, notices, openByLoad };
}

// #endregion Fixtures

describe("a quote's jump", () => {
    test("lands on an original the conversation holds", async () => {
        const h = await setup();

        await h.jump.onJump(95, false);

        expect(h.landed).toEqual([95]);
    });

    test("lands on an original past what is held, in a window around it", async () => {
        const h = await setup();

        await h.jump.onJump(50, false);

        expect(h.landed).toEqual([50]);
        expect(h.timelines.windowOf(channel)?.messages.map(m => m.id)).toContain(50);
    });

    // Only the unread strip takes the next row when its message is gone; a quote that names a
    // message that is gone says it is unavailable, even with a row after it.
    test("to a message that is gone, with a row after it, lands nowhere and says it isn't available", async () => {
        const h = await setup(null, [50]);

        await h.jump.onJump(50, false);

        expect(h.landed).toEqual([]);
        expect(h.notices.map(n => n.text)).toEqual(["That message isn't available."]);
    });

    test("overtaken by a second jump while it fetches, never lands once the second has", async () => {
        const h = await setup();
        h.holdOlderPages();

        const first = h.jump.onJump(85, false);
        await settle();
        expect(h.olderPages).toHaveLength(2);

        await h.jump.onJump(95, false);
        expect(h.landed).toEqual([95]);

        h.olderPages.forEach(gate => gate.resolve());
        await first;

        expect(h.landed).toEqual([95]);
        expect(h.jump.landingMessageId.value).toBe(95);
    });
});

describe("a landing in a conversation from elsewhere", () => {
    test("opens the conversation and lands on the message", async () => {
        const h = await setup();

        const check = await h.jump.landInConversation(otherChannel, 195);

        expect(h.active.value).toBe(otherChannel);
        expect(h.landed).toEqual([195]);
        expect(check).toBe("held");
    });

    // The room's feed is drawn with the message it opens at, so it keeps its skeleton until the
    // message is held rather than painting the newest page first and leaving it.
    test("names its message before the conversation opens", async () => {
        const h = await setup();

        await h.jump.landInConversation(otherChannel, 195);

        expect(h.namedAtOpen).toEqual([195]);
    });

    // However far back: the live timeline keeps its newest page, and the window holds the message.
    test("far back, opens a window around the message and lands, saying nothing", async () => {
        const h = await setup();

        const check = await h.jump.landInConversation(channel, 5);

        expect(check).toBe("held");
        expect(h.landed).toEqual([5]);
        expect(h.jump.landingMessageId.value).toBe(5);
        expect(h.timelines.state(channel).messages.length).toBe(10);
        expect(h.notices).toEqual([]);
    });

    // A message the conversation does not show, as one deleted for good or a reply kept to its
    // thread, ends the landing and says so, so the feed paints the newest page.
    test("on a message that is not there lets it go and says it is not available", async () => {
        const h = await setup();

        const check = await h.jump.landInConversation(otherChannel, 1000);

        expect(check).toBe("missing");
        expect(h.jump.landingMessageId.value).toBeNull();
        expect(h.timelines.windowOf(otherChannel)).toBeNull();
        expect(h.notices.map(n => n.text)).toEqual(["That message isn't available."]);
    });

    // Jump to latest and a send leave the window: the feed drawn again for the live timeline
    // must not wait for a message it will not hold.
    test("leaving its window lets the landing go and closes the window", async () => {
        const h = await setup();
        await h.jump.landInConversation(channel, 5);

        h.jump.leaveWindow(channel);

        expect(h.jump.landingMessageId.value).toBeNull();
        expect(h.timelines.windowOf(channel)).toBeNull();
        expect(h.timelines.windowCount(channel)).toBe(2);
        expect(h.jump.isNewestFocused.value).toBe(false);
    });

    // Jump to latest pressed from the keyboard is destroyed with the feed drawn afresh, so the
    // focus it had is carried across: the feed drawn at the newest gives its newest row focus.
    test("left from the keyboard, the feed drawn at the newest is told to give its newest row focus, until the next landing or room", async () => {
        const h = await setup();
        await h.jump.landInConversation(channel, 5);

        h.jump.leaveWindow(channel, true);
        expect(h.jump.isNewestFocused.value).toBe(true);

        await h.jump.landInConversation(channel, 5);
        expect(h.jump.isNewestFocused.value).toBe(false);

        h.jump.leaveWindow(channel, true);
        h.active.value = otherChannel;
        await settle();
        expect(h.jump.isNewestFocused.value).toBe(false);
    });

    // The feed draws the window or the live timeline, never both, so a landing on a message the
    // live timeline holds lets the window go.
    test("on a recent message while a window shows, lets the window go and lands at the newest end", async () => {
        const h = await setup();
        await h.jump.landInConversation(channel, 5);

        await h.jump.onJump(95, false);

        expect(h.timelines.windowOf(channel)).toBeNull();
        expect(h.landed).toEqual([5, 95]);
    });

    test("from a search result or a pin far back, opens the window and lands", async () => {
        const h = await setup();
        h.shell.search.state.rows = [{ channel_id: otherChannel, parent_id: null, message: { id: 105 } }];

        h.jump.onSearchOpen(105);
        for (let i = 0; i < 5; i++) {
            await settle();
        }
        expect(h.landed).toEqual([105]);

        h.shell.pins.state.channelId = otherChannel;
        await h.jump.onPinOpen(120);
        expect(h.landed).toEqual([105, 120]);
        expect(h.notices).toEqual([]);
    });

    // A feed drawn again for the conversation later would otherwise hold its skeleton for it.
    test("lets its message go once the person leaves its conversation", async () => {
        const h = await setup();
        await h.jump.landInConversation(otherChannel, 195);
        expect(h.jump.landingMessageId.value).toBe(195);

        h.active.value = channel;
        await settle();

        expect(h.jump.landingMessageId.value).toBeNull();
    });

    test("overtaken by the person opening another conversation, never lands there, even once its page comes", async () => {
        const h = await setup();
        h.holdOlderPages();

        const landing = h.jump.landInConversation(channel, 85);
        await settle();
        expect(h.olderPages).toHaveLength(2);

        h.active.value = otherChannel;
        h.olderPages.forEach(gate => gate.resolve());

        expect(await landing).toBe("stop");
        expect(h.landed).toEqual([]);
        expect(h.jump.landingMessageId.value).toBeNull();
        expect(h.olderPages).toHaveLength(2);
        expect(h.timelines.windowOf(channel)).toBeNull();
    });

    // Leaving the conversation ends its landing, so coming back before the look finishes opens it
    // as a sidebar row does, at the newest, not glided off to a message asked for before.
    test("whose conversation the person left and came back to before its look ends, never lands", async () => {
        const h = await setup();
        h.holdOlderPages();

        const landing = h.jump.landInConversation(channel, 85);
        await settle();
        expect(h.olderPages).toHaveLength(2);

        h.active.value = otherChannel;
        await settle();
        h.active.value = channel;
        await settle();
        h.olderPages.forEach(gate => gate.resolve());

        expect(await landing).toBe("stop");
        expect(h.landed).toEqual([]);
        expect(h.jump.landingMessageId.value).toBeNull();
    });

    // Each landing belongs to the conversation it was asked in, so a reply opened in another
    // conversation, as a mention's row opens one, is not ended by leaving the last landing's.
    test("a reply opened in another conversation after a landing here still lands", async () => {
        const h = await setup();
        expect(await h.jump.landInConversation(channel, 95)).toBe("held");

        void h.shell.selectChannel(otherChannel);
        await h.jump.landOnReply({ channelId: otherChannel, rootId: 150, messageId: 152 });

        expect(h.jump.landingReplyId.value).toBe(152);
    });

    test("overtaken by a quote's jump while it fetches, never lands and is not still looking", async () => {
        const h = await setup();
        h.holdOlderPages();

        const landing = h.jump.landInConversation(channel, 5);
        await settle();
        await h.jump.onJump(95, false);

        h.olderPages.forEach(gate => gate.resolve());

        expect(await landing).toBe("stop");
        expect(h.landed).toEqual([95]);
        expect(h.timelines.windowOf(channel)).toBeNull();
    });

    test("asked twice for the same message, as a double click asks, lands once the conversation is in", async () => {
        const h = await setup();

        const first = h.jump.landInConversation(otherChannel, 195);
        const second = h.jump.landInConversation(otherChannel, 195);

        expect(await second).toBe("held");
        expect(await first).toBe("stop");
        expect(h.jump.landingMessageId.value).toBe(195);

    });
});

// The unread strip's press, with the first unread older than every row the conversation holds,
// opens the conversation at it as a search hit opens: a window around it, one round trip however
// far back. The landing is the strip's, so the feed puts the New divider at its top and flashes
// nothing.
describe("the unread strip's landing on the first unread", () => {
    test("far back, names the message before the window is drawn, then lands in a window around it as the strip's, saying nothing", async () => {
        const h = await setup();
        h.holdOlderPages();

        const landing = h.jump.landOnUnread(channel, 50);
        await settle();
        expect(h.jump.landingMessageId.value).toBe(50);
        expect(h.jump.isLandingUnread.value).toBe(true);
        expect(h.landed).toEqual([]);

        h.olderPages.forEach(gate => gate.resolve());

        expect(await landing).toBe("held");
        expect(h.landed).toEqual([50]);
        expect(h.timelines.windowOf(channel)?.messages.map(m => m.id)).toContain(50);
        expect(h.timelines.state(channel).messages.length).toBe(10);
        expect(h.jump.isLandingUnread.value).toBe(true);
        expect(h.notices).toEqual([]);
    });

    test("a later landing is a find again, not the strip's", async () => {
        const h = await setup();
        await h.jump.landOnUnread(channel, 50);

        await h.jump.onJump(95, false);

        expect(h.jump.landingMessageId.value).toBe(95);
        expect(h.jump.isLandingUnread.value).toBe(false);
    });

    // A first unread hidden, deleted or from someone blocked since the page was read is no row to
    // land on, but reading still stopped there: the landing is the first row after it, the row the
    // New divider stands above by the same rule, so one press still lands.
    test("on a first unread gone since the page was read, lands on the first row after it as the strip's, saying nothing", async () => {
        const h = await setup(null, [50]);

        const check = await h.jump.landOnUnread(channel, 50);

        expect(check).toBe("held");
        expect(h.landed).toEqual([51]);
        expect(h.jump.landingMessageId.value).toBe(51);
        expect(h.jump.isLandingUnread.value).toBe(true);
        const windowIds = h.timelines.windowOf(channel)?.messages.map(m => m.id) ?? [];
        expect(windowIds).toEqual(expect.arrayContaining([49, 51]));
        expect(windowIds).not.toContain(50);
        expect(h.notices).toEqual([]);
    });

    // A first unread gone with nothing after it leaves the conversation as it is: the person
    // pressed for where reading stopped, not for a message, so nothing is said.
    test("on a first unread no longer there with no row after it, lets it go and says nothing", async () => {
        const h = await setup();

        const check = await h.jump.landOnUnread(channel, 150);

        expect(check).toBe("missing");
        expect(h.jump.landingMessageId.value).toBeNull();
        expect(h.timelines.windowOf(channel)).toBeNull();
        expect(h.notices).toEqual([]);
    });
});

// A link to this page names a message: a missed-message email's button names one in its
// conversation, and a push's link a reply in its thread. Each lands as the mentions inbox's jump
// lands, once the conversation the link names is the first to open, and past the pages a landing
// fetches says the message is too far back, as the jump says it.
describe("a link to a message", () => {
    test("lands on it as the page load opens its conversation, saying nothing", async () => {
        const h = await setup({ linkedMessage: { channelId: channel, messageId: 95 } });

        await h.openByLoad(channel);

        expect(h.landed).toEqual([95]);
        expect(h.notices).toEqual([]);
    });

    test("lands on a message just past the newest", async () => {
        const h = await setup({ linkedMessage: { channelId: channel, messageId: 85 } });

        await h.openByLoad(channel);

        expect(h.landed).toEqual([85]);
    });

    test("far back, lands on it in a window, saying nothing", async () => {
        const h = await setup({ linkedMessage: { channelId: channel, messageId: 5 } });

        await h.openByLoad(channel);

        expect(h.landed).toEqual([5]);
        expect(h.notices).toEqual([]);
    });

    // A message deleted since the email went, or a reply kept to its thread, is not in the
    // conversation, so the conversation opens at its newest and says the message is not there.
    test("the conversation does not show, opens the conversation at its newest and says so", async () => {
        const h = await setup({ linkedMessage: { channelId: channel, messageId: 1000 } });

        await h.openByLoad(channel);

        expect(h.active.value).toBe(channel);
        expect(h.landed).toEqual([]);
        expect(h.jump.landingMessageId.value).toBeNull();
        expect(h.notices.map(n => n.text)).toEqual(["That message isn't available."]);
    });

    // The page load falls back to another conversation when the linked one cannot open, and a
    // link never pulls the person off the one they have.
    test("in a conversation other than the first to open, lands nowhere and opens nothing", async () => {
        const h = await setup({ linkedMessage: { channelId: otherChannel, messageId: 195 } });

        await h.openByLoad(channel);

        expect(h.active.value).toBe(channel);
        expect(h.namedAtOpen).toEqual([]);
        expect(h.jump.landingMessageId.value).toBeNull();
        expect(h.notices).toEqual([]);
    });

    test("lands once: a later visit to the conversation opens it at its newest", async () => {
        const h = await setup({ linkedMessage: { channelId: channel, messageId: 95 } });
        await h.openByLoad(channel);

        await h.shell.selectChannel(otherChannel);
        await settle();
        await h.shell.selectChannel(channel);
        await settle();

        expect(h.landed).toEqual([95]);
        expect(h.jump.landingMessageId.value).toBeNull();
    });

    test("to a reply the thread holds, opens the thread landed on it, saying nothing", async () => {
        const h = await setup({ linkedReply: { channelId: channel, rootId: 40, messageId: 42 } });

        await h.openByLoad(channel);

        expect(h.jump.landingReplyId.value).toBe(42);
        expect(h.notices).toEqual([]);
    });

    test("to a reply further back than the pages a landing fetches, opens the thread at its newest and says it is too far back", async () => {
        const h = await setup({ linkedReply: { channelId: channel, rootId: 40, messageId: 2 }, isThreadLong: true });

        await h.openByLoad(channel);

        expect(h.jump.landingReplyId.value).toBeNull();
        expect(h.notices.map(n => n.code)).toEqual(["mention-too-far-back"]);
    });
});

// Saying a reply is too far back is the landing's own too, so each way to it says it once.
describe("a landing on a reply further back than the pages it fetches", () => {
    test.each([
        ["a mention", (h: Awaited<ReturnType<typeof setup>>) => h.jump.openThreadFromMentions(channel, 40, 2)],
        ["a search result", (h: Awaited<ReturnType<typeof setup>>) => {
            h.shell.search.state.rows = [{ channel_id: channel, message: { id: 2, parent_id: 40 } }];
            h.jump.onSearchOpen(2);
        }],
        ["a push's tap", (h: Awaited<ReturnType<typeof setup>>) => h.jump.openPlace(channel, 40, 2)]
    ])("from %s, opens the thread at its newest and says it is too far back", async (_from, open) => {
        const h = await setup({ isThreadLong: true });
        await h.openByLoad(channel);

        await open(h);
        for (let i = 0; i < 5; i++) {
            await settle();
        }

        expect(h.jump.landingReplyId.value).toBeNull();
        expect(h.notices.map(n => n.text)).toEqual(["That message is too far back to jump to."]);
    });
});

// Saying a message is not there is the landing's own, so the inbox, search and every list that
// lands in a conversation say it the same way and once; no landing in a conversation is too far back.
describe("a landing on a message that is not there", () => {
    test("says the message isn't available, once", async () => {
        const h = await setup();

        await h.jump.landInConversation(channel, 1000);

        expect(h.notices.map(n => n.text)).toEqual(["That message isn't available."]);
    });

    test("says nothing when it landed, near or far, or stopped", async () => {
        const h = await setup();

        await h.jump.landInConversation(otherChannel, 195);
        await h.jump.landInConversation(otherChannel, 105);
        const overtaken = h.jump.landInConversation(channel, 1000);
        await h.jump.landInConversation(channel, 95);

        expect(await overtaken).toBe("stop");
        expect(h.notices).toEqual([]);
    });
});
