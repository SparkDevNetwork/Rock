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
// A deleted message is gone from every view that draws messages: the conversation's feed, in a
// direct message and in a channel, and a thread's drawer. Driven through the real timeline, fed
// the platform's own page and live shapes, over a laid-out page.
import { enableAutoUnmount, mount, VueWrapper } from "@vue/test-utils";
import { nextTick, reactive } from "vue";
import ChannelIntro from "../../../../../src/Communication/Chat/ChatShell/components/channelIntro.partial.obs";
import MessageFeed from "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs";
import ThreadDrawer from "../../../../../src/Communication/Chat/ChatShell/components/threadDrawer.partial.obs";
import { createTimelines, Timelines } from "../../../../../src/Communication/Chat/ChatShell/composables/useHistory.partial";
import { editTextsKey } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { isGone, platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { createMessageMotion, messageMotionKey } from "../../../../../src/Communication/Chat/ChatShell/messageMotion.partial";
import { HistoryPage, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { anna, channelId, Facts, me, pageRow } from "../messageShapes";
import { providedSession } from "../sessionShapes";
import { createStage, Stage } from "../tailStage";

const deletedLine = "This message was deleted.";
const deletedAt = "2026-10-12T15:00:00.000Z";
const kinds = [["a direct message", false], ["a channel", true]] as const;

/** A minute of the same morning, on a day of October 2026. */
const at = (minute: number, day: number = 12): string => new Date(2026, 9, day, 9, minute).toISOString();

const row = (id: number, facts: Partial<Facts> = {}, extra: Partial<TimelineMessage> = {}): TimelineMessage =>
    pageRow({ id, sender: anna, createdAt: at(id), ...facts }, extra);

/** A message as a page brings it once deleted. */
const goneRow = (id: number, facts: Partial<Facts> = {}, extra: Partial<TimelineMessage> = {}): TimelineMessage =>
    row(id, facts, { body: null, deleted_at: deletedAt, ...extra });

let stage: Stage;
let isMotionReduced = false;

class QuietObserver {
    observe(): void { /* what is on screen is not what these cells are about */ }
    unobserve(): void { /* nothing to stop */ }
    disconnect(): void { /* nothing to stop */ }
    takeRecords(): [] {
        return [];
    }
}

const scroller = (): HTMLElement | null => document.querySelector<HTMLElement>("[data-chat-scroller]");
const content = (): HTMLElement | null => document.querySelector<HTMLElement>("[data-testid='feed-content']");
const ownMatchMedia = window.matchMedia;

beforeEach(() => {
    isMotionReduced = false;
    Object.assign(window, { IntersectionObserver: QuietObserver });
    window.matchMedia = ((query: string) => ({
        matches: isMotionReduced && query.includes("reduced-motion"),
        media: query,
        addEventListener: () => undefined,
        removeEventListener: () => undefined
    })) as never;
    stage = createStage({
        scroller,
        content,
        height: 300,
        sizes: [["[data-message-id]", { h: 40 }], ["[data-testid='day-pill']", { h: 30 }], ["[data-testid='unread-divider']", { h: 20 }]]
    });
});

afterEach(() => {
    stage.restore();
    window.matchMedia = ownMatchMedia;
    document.body.innerHTML = "";
});

enableAutoUnmount(afterEach);

async function settle(): Promise<void> {
    for (let i = 0; i < 6; i++) {
        await new Promise(resolve => process.nextTick(resolve));
        await nextTick();
    }
}

type Room = { feed: VueWrapper, timelines: Timelines, remove: (id: number) => Promise<void>, ids: () => number[] };

/** The conversation's feed over a real timeline that has read one page. */
async function openRoom(messages: TimelineMessage[], isChannel = false, options: { page?: Partial<HistoryPage>, props?: Record<string, unknown>, provide?: Record<symbol, unknown> } = {}): Promise<Room> {
    const motion = createMessageMotion();
    const timelines = createTimelines({
        motion,
        mask: platformMask,
        limits: () => ({ history_page_size: 50 }),
        fetchPage: async () => ({ messages: [...messages].reverse(), read_cursor: null, unread_count: 0, first_unread_id: null, has_more: false, rev: 1, ...options.page })
    });
    await timelines.loadNewest(channelId);
    const feed = mount(MessageFeed, {
        attachTo: document.body,
        props: { timeline: timelines.state(channelId), pending: [], isChannel, isDirectMessage: !isChannel, readCursor: options.page?.read_cursor ?? null, ...options.props } as never,
        global: { provide: { ...providedSession({ me: { personAliasGuid: me } }), [messageMotionKey as symbol]: motion, ...options.provide } }
    }) as unknown as VueWrapper;
    await settle();
    let rev = 1;
    return {
        feed,
        timelines,
        remove: async (id: number) => {
            timelines.applyEvent(channelId, "message.deleted", { id, channel_id: channelId, deleted_at: deletedAt, rev: ++rev });
            await settle();
        },
        ids: () => idsIn(feed)
    };
}

const idsIn = (view: VueWrapper): number[] => view.findAll("[data-message-id]").map(found => Number(found.attributes("data-message-id")));
const motions = (id: string): number => stage.played.filter(motion => motion.id === id).length;
const plain = (text: string): string => text.replace(/\s+/g, " ").trim();

describe("whether a deleted message is gone", () => {
    test.each([
        ["a message never deleted", {}, false],
        ["a deleted message", { deleted_at: deletedAt }, true],
        ["a deleted message with no word on its replies", { deleted_at: deletedAt, reply_count: undefined, parent_id: undefined }, true],
        ["a deleted message with replies", { deleted_at: deletedAt, reply_count: 2 }, false],
        ["a deleted message whose last reply went", { deleted_at: deletedAt, reply_count: 0 }, true],
        ["a deleted reply", { deleted_at: deletedAt, parent_id: 1 }, true],
        ["a message a moderator hid", { visibility: "hidden" }, false],
        ["a message a moderator removed", { visibility: "removed" }, false]
    ] as Array<[string, Partial<TimelineMessage>, boolean]>)("%s", (_what, change, isExpected) => {
        expect(isGone({ ...row(2), ...change })).toBe(isExpected);
    });
});

describe.each(kinds)("a message deleted in %s", (_kind, isChannel) => {
    /** What the conversation is, which its intro says at its start. */
    const about = isChannel
        ? { facts: { channel_id: channelId, title: "young-adults", is_public: true } }
        : { sidebarRow: { channel_id: channelId, room_kind: "dm", title: "Anna Reyes", dm_people: [], dm_other_count: 1 } };

    test("leaves no line, heard live and read from a page alike", async () => {
        const live = await openRoom([row(1), row(2), row(3)], isChannel);
        await live.remove(2);
        expect(live.ids()).toEqual([1, 3]);
        expect(live.feed.text()).not.toContain(deletedLine);
        live.feed.unmount();

        const reloaded = await openRoom([row(1), goneRow(2), row(3)], isChannel);
        expect(reloaded.ids()).toEqual([1, 3]);
        expect(reloaded.feed.text()).not.toContain(deletedLine);
    });

    test("closes up over its room, and its picture fades out of reach of the keyboard and a screen reader", async () => {
        const room = await openRoom([row(1), row(2), row(3)], isChannel);
        await room.remove(2);

        expect(motions("chat-gone-close")).toBe(1);
        const faded = stage.played.find(motion => motion.id === "chat-gone-fade")?.element as HTMLElement;
        expect(faded.isConnected).toBe(true);
        const picture = faded.closest("[aria-hidden='true']") as HTMLElement;
        expect(picture.hasAttribute("inert")).toBe(true);
        expect(picture.querySelector("[id], [tabindex], [data-message-id], [data-testid]")).toBeNull();
        expect(picture.style.position).toBe("absolute");

        stage.played.filter(motion => motion.id.startsWith("chat-gone")).forEach(motion => motion.finish());
        expect(faded.isConnected).toBe(false);
    });

    test("goes with no motion when less motion is asked for", async () => {
        isMotionReduced = true;
        const room = await openRoom([row(1), row(2), row(3)], isChannel);
        await room.remove(2);

        expect(room.ids()).toEqual([1, 3]);
        expect(stage.played.filter(motion => motion.id.startsWith("chat-gone"))).toEqual([]);
    });

    test("with replies keeps its line and its thread, until the last reply goes too", async () => {
        const thread = { reply_count: 1, participant_count: 1, last_reply_at: at(5), repliers: [{ person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null }] };
        const room = await openRoom([row(1), row(2, {}, thread), row(3)], isChannel);
        await room.remove(2);
        expect(room.ids()).toEqual([1, 2, 3]);
        const line = room.feed.get("[data-message-id='2']");
        expect(line.text()).toContain(deletedLine);
        expect(line.find(".chat-tsum").exists()).toBe(true);

        const held = room.timelines.state(channelId).messages[1];
        Object.assign(held, { reply_count: 0, participant_count: 0, last_reply_at: null, repliers: null });
        await settle();
        expect(room.ids()).toEqual([1, 3]);
    });

    test("one a moderator hid keeps its own line", async () => {
        const room = await openRoom([row(1), row(2, {}, { body: null, visibility: "hidden", visibility_notice: "Hidden by a moderator." })], isChannel);
        expect(room.feed.get("[data-message-id='2']").text()).toContain("Hidden by a moderator.");
    });

    test("a quote of it still says the original was deleted", async () => {
        const quoted = { id: 1, person_alias_guid: anna, sender_nick_name: "Anna", sender_last_name: "Reyes", body: null, pieces: null, deleted_at: deletedAt, visibility: "visible" };
        const room = await openRoom([goneRow(1), row(2, {}, { quoted_message_id: 1, quoted } as never)], isChannel);
        expect(room.ids()).toEqual([2]);
        expect(room.feed.text()).toContain("Original message was deleted.");
    });

    test("the rows left stand grouped, named and timed as if it had never been", async () => {
        const shape = (view: VueWrapper): string[] => view.findAll(".chat-grp").map(group => plain(group.text()));
        const room = await openRoom([row(1, { sender: me }), row(2), row(3), row(4, { sender: me }), row(5)], isChannel);
        await room.remove(2);
        await room.remove(4);
        stage.played.filter(motion => motion.id.startsWith("chat-gone")).forEach(motion => motion.finish());
        const drawn = shape(room.feed);
        room.feed.unmount();

        const never = await openRoom([row(1, { sender: me }), row(3), row(5)], isChannel);
        expect(drawn).toEqual(shape(never.feed));
        expect(drawn).toHaveLength(2);
    });

    test("a day left with nothing under it loses its divider", async () => {
        const room = await openRoom([row(1, { createdAt: at(1, 10) }), row(2, { createdAt: at(1, 11) }), row(3)], isChannel);
        expect(room.feed.findAll("[data-testid='day-pill']")).toHaveLength(3);
        await room.remove(2);
        expect(room.feed.findAll("[data-testid='day-pill']")).toHaveLength(2);
    });

    test("the New line moves to the next unread message, and goes with the last of them", async () => {
        const room = await openRoom([row(1), row(2), row(3)], isChannel, { page: { read_cursor: 1, unread_count: 2, first_unread_id: 2 } });
        const next = (): string | null | undefined => {
            const divider = room.feed.find("[data-testid='unread-divider']");
            const rows = room.feed.findAll("[data-message-id]");
            return divider.exists() ? rows.find(found => divider.element.compareDocumentPosition(found.element) & Node.DOCUMENT_POSITION_FOLLOWING)?.attributes("data-message-id") : null;
        };
        expect(next()).toBe("2");
        await room.remove(2);
        expect(next()).toBe("3");
        expect(room.timelines.state(channelId)).toMatchObject({ unreadCount: 1, firstUnreadId: 3 });
        await room.remove(3);
        expect(next()).toBeNull();
        expect(room.timelines.state(channelId)).toMatchObject({ unreadCount: 0, firstUnreadId: null });
    });

    test("the New line stays before a message a moderator hides and restores", async () => {
        const room = await openRoom([row(1), row(2), row(3), row(4)], isChannel, { page: { read_cursor: 1, unread_count: 3, first_unread_id: 2 } });
        const moderate = async (state: string, rev: number): Promise<void> => {
            room.timelines.applyEvent(channelId, "message.visibility", { id: 2, channel_id: channelId, state, notice: null, rev });
            await settle();
        };
        await moderate("hidden", 2);
        expect(room.timelines.state(channelId).messages.find(message => message.id === 2)?.visibility).toBe("hidden");
        await moderate("visible", 3);
        expect(room.timelines.state(channelId).messages.find(message => message.id === 2)?.visibility).toBe("visible");

        expect(room.timelines.state(channelId)).toMatchObject({ unreadCount: 3, firstUnreadId: 2 });
        const divider = room.feed.get("[data-testid='unread-divider']").element;
        const below = room.feed.findAll("[data-message-id]").filter(found => divider.compareDocumentPosition(found.element) & Node.DOCUMENT_POSITION_FOLLOWING);
        expect(below.map(found => found.attributes("data-message-id"))).toEqual(["2", "3", "4"]);
    });

    test("a conversation with every message deleted stands as an empty one", async () => {
        const words = (view: VueWrapper): string => plain(view.get("[data-testid='feed-content']").text());
        const empty = await openRoom([], isChannel, { props: about });
        const expected = words(empty.feed);
        expect(empty.feed.getComponent(ChannelIntro).props("isEmpty")).toBe(true);
        empty.feed.unmount();

        const room = await openRoom([row(1)], isChannel, { props: about });
        expect(room.feed.getComponent(ChannelIntro).props("isEmpty")).toBe(false);
        await room.remove(1);
        stage.played.filter(motion => motion.id.startsWith("chat-gone")).forEach(motion => motion.finish());

        expect(room.ids()).toEqual([]);
        expect(room.feed.findAll("[data-testid='day-pill']")).toHaveLength(0);
        expect(words(room.feed)).toBe(expected);
    });

    test("a page of nothing but deleted messages still offers the older ones, and never shows the start", async () => {
        const room = await openRoom([goneRow(4), goneRow(5)], isChannel, { page: { has_more: true }, props: { ...about, loadOlder: async () => undefined } });
        expect(room.ids()).toEqual([]);
        expect(room.feed.find("[data-testid='feed-older']").exists()).toBe(true);
        expect(room.feed.findComponent(ChannelIntro).exists()).toBe(false);
    });

    test("the keyboard goes on from the message after it, else the one before, else says it has nowhere to be", async () => {
        const room = await openRoom([row(1), row(2), row(3)], isChannel);
        const focused = (): string | null | undefined => document.activeElement?.closest("[data-message-id]")?.getAttribute("data-message-id");

        (room.feed.get("[data-message-id='2']").element as HTMLElement).focus();
        await room.remove(2);
        expect(focused()).toBe("3");
        await room.remove(3);
        expect(focused()).toBe("1");
        expect(room.feed.emitted("focusLost")).toBeUndefined();
        await room.remove(1);
        expect(room.feed.emitted("focusLost")).toHaveLength(1);
    });

    test("focus that was elsewhere is left alone", async () => {
        const room = await openRoom([row(1), row(2)], isChannel);
        const box = document.body.appendChild(document.createElement("textarea"));
        box.focus();
        await room.remove(2);
        expect(document.activeElement).toBe(box);
        expect(room.feed.emitted("focusLost")).toBeUndefined();
    });

    test("a changed edit of it stays, with its words, until it is closed", async () => {
        const words = reactive<{ text: string | null }>({ text: "Bring two tables" });
        const edits = { keepEditText: () => undefined, keptEditText: (id: number) => id === 2 ? words.text : null, keptEditPieces: () => null, endIfLoginOver: () => false };
        const room = await openRoom([row(1), row(2, { sender: me }), row(3)], isChannel, { provide: { [editTextsKey as symbol]: edits } });
        await room.remove(2);
        expect(room.ids()).toEqual([1, 2, 3]);
        expect(room.feed.text()).toContain("Your edit can't be saved.");

        words.text = null;
        await settle();
        stage.played.filter(motion => motion.id.startsWith("chat-gone")).forEach(motion => motion.finish());
        expect(room.ids()).toEqual([1, 3]);
        expect(room.feed.text()).not.toContain(deletedLine);
    });

    test("what somebody reads further back stands still when a message above it goes", async () => {
        const room = await openRoom(Array.from({ length: 20 }, (_, index) => row(index + 1)), isChannel);
        const view = scroller() as HTMLElement;
        view.scrollTop = 400;
        view.dispatchEvent(new Event("scroll"));
        await settle();
        const reading = room.feed.findAll("[data-message-id]").find(found => stage.seenBox(found.element).top > 0)?.element as Element;
        const id = reading.getAttribute("data-message-id");
        const was = stage.seenBox(reading).top;
        expect(view.scrollTop).toBe(400);

        await room.remove(2);

        expect(stage.seenBox(room.feed.get(`[data-message-id='${id}']`).element).top).toBe(was);
        expect(view.scrollTop).toBeLessThan(400);
        expect(motions("chat-gone-close")).toBe(0);
    });
});

describe("in a thread's drawer", () => {
    async function openDrawer(root: TimelineMessage, replies: TimelineMessage[]): Promise<VueWrapper> {
        const drawer = mount(ThreadDrawer, {
            attachTo: document.body,
            props: { root, replies, pending: [], isFollowing: true, isFromList: false, conversationTitle: "Anna Reyes", isChannel: false, isDirectMessage: true, loadOlder: async () => undefined } as never,
            global: { provide: providedSession({ me: { personAliasGuid: me } }) }
        }) as unknown as VueWrapper;
        await settle();
        return drawer;
    }

    const reply = (id: number, extra: Partial<TimelineMessage> = {}): TimelineMessage => row(id, { parentId: 1 }, extra);
    const gone = { body: null, deleted_at: deletedAt };

    test("a deleted reply leaves no line", async () => {
        const drawer = await openDrawer(row(1, {}, { reply_count: 1 }), [reply(2, gone), reply(3)]);
        expect(idsIn(drawer)).toEqual([1, 3]);
        expect(drawer.text()).not.toContain(deletedLine);

        await drawer.setProps({ replies: [reply(2, gone), reply(3, gone)] } as never);
        await settle();
        expect(idsIn(drawer)).toEqual([1]);
    });

    test("a deleted first message keeps its line while a reply hangs from it, and goes with the last", async () => {
        const drawer = await openDrawer(row(1, {}, { ...gone, reply_count: 1 }), [reply(2)]);
        expect(drawer.get("[data-message-id='1']").text()).toContain(deletedLine);

        await drawer.setProps({ root: row(1, {}, { ...gone, reply_count: 0 }), replies: [reply(2, gone)] } as never);
        await settle();
        expect(idsIn(drawer)).toEqual([]);
        expect(drawer.text()).not.toContain(deletedLine);
        expect(drawer.find("[data-testid='thread-divider']").exists()).toBe(false);
    });
});
