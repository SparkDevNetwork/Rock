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
// The bot's feed shows what it said: every post exactly as members see it, drawn by chat's own
// message row, under chat's day pills, oldest first. Each post carries one quiet line: the channel
// it went to as a pill, and who posted it, a person or a workflow, for someone who may post as the
// bot; someone who may only view it is never told who posted. A bot with no posts says so.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import { computed, nextTick, ref } from "vue";
import BotFeed from "../../../../src/Communication/Chat/ChatBots/botFeed.partial.obs";
import { BotPost } from "../../../../src/Communication/Chat/ChatBots/types.partial";
import MessageRow from "../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs";
import { chatSessionKey, SessionContext } from "../../../../src/Communication/Chat/ChatShell/chatSession.partial";
import { noBackStack } from "../../../../src/Communication/Chat/ChatShell/composables/useBackStack.partial";
import { dayLabel } from "../../../../src/Communication/Chat/ChatShell/feedLayout.partial";
import { queued } from "./botShapes";
import { pageRow } from "../ChatShell/messageShapes";
import { typeOver } from "../messageBox";

const chipAlias = "b0000001-0000-4000-8000-000000000000";

const now = new Date();
const todayAt = (hour: number): string => new Date(now.getFullYear(), now.getMonth(), now.getDate(), hour, 0, 0).toISOString();
const yesterdayAt = (hour: number): string => new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1, hour, 0, 0).toISOString();

const staff = { channel_id: "ch-staff", name: "Staff", is_public: false, icon_url: null };
const leaders = { channel_id: "ch-leaders", name: "Group Leaders", is_public: false, icon_url: null };
const church = { channel_id: "ch-church", name: "Rock Solid Church", is_public: true, icon_url: "/church.png" };

function post(id: number, body: string, createdAt: string, channel: BotPost["channel"], poster: BotPost["poster"]): BotPost {
    return {
        message: pageRow({ id, sender: chipAlias, body, createdAt }, { is_own: false, sender_nick_name: "", sender_last_name: "Chip", sender_avatar_url: "/chip.png" }),
        channel,
        poster
    };
}

const posts: BotPost[] = [
    post(1, "Leaders: this week's questions are pinned.", yesterdayAt(7), leaders, { kind: "workflow", name: "Weekly leader questions" }),
    post(2, "Good morning, team!", todayAt(8), staff, { kind: "workflow", name: "Monday staff note" }),
    post(3, "Serve Day is this Saturday!", todayAt(9), church, { kind: "person", name: "Ted Decker" })
];

/** The church's clock, which the rows of what is scheduled read. */
const later = { label: "Change the time", at: null, now: (): string => "2026-12-15T10:00" };

function draw(props: Record<string, unknown> = {}): VueWrapper {
    return mount(BotFeed, { props: { posts, botName: "Chip", canPost: true, later, ...props } });
}

describe("the bot's feed", () => {
    test("groups the posts under chat's day pills, oldest first", () => {
        const days = draw().findAll("[data-testid='bot-day']").map(day => ({
            label: day.get("[data-testid='day-pill']").text(),
            bodies: day.findAll("[data-testid='message-body']").map(body => body.text())
        }));

        expect(days).toEqual([
            { label: dayLabel(new Date(yesterdayAt(7)), now), bodies: ["Leaders: this week's questions are pinned."] },
            { label: "Today", bodies: ["Good morning, team!", "Serve Day is this Saturday!"] }
        ]);
    });

    test("draws each post with chat's own message row, under the bot's name and face", () => {
        const rows = draw().findAll("[data-testid='message-row']");

        expect(rows).toHaveLength(3);
        expect(rows[0].get("[data-testid='sender-name']").text()).toBe("Chip");
        expect(rows[0].get("img").attributes("src")).toBe("/chip.png");
    });

    test("names each post's channel as a pill, and who posted it, a workflow or a person", () => {
        const lines = draw().findAll("[data-testid='bot-post-line']").map(line => ({
            channel: line.get(".chat-channel-pill-name").text(),
            poster: line.find("[data-testid='bot-post-poster']").exists() ? line.get("[data-testid='bot-post-poster']").text() : null
        }));

        expect(lines).toEqual([
            { channel: "Group Leaders", poster: "Posted by the Weekly leader questions workflow" },
            { channel: "Staff", poster: "Posted by the Monday staff note workflow" },
            { channel: "Rock Solid Church", poster: "Posted by Ted Decker" }
        ]);
    });

    // The quiet line belongs to its post: in the row's own text column under the words, so it lines
    // up with them by the row's layout rather than by a copy of its measurements.
    test("draws each post's quiet line inside its row, in the text column under the words", () => {
        const rows = draw().findAll("[data-testid='message-row']");

        expect(rows.map(row => row.find(".chat-cm-main [data-testid='bot-post-line']").exists())).toEqual([true, true, true]);
    });

    test("never names who posted to someone who may only view the bot", () => {
        const viewOnly = posts.map(one => ({ ...one, poster: null }));
        const wrapper = draw({ posts: viewOnly, canPost: false });

        expect(wrapper.findAll("[data-testid='bot-post-line']")).toHaveLength(3);
        expect(wrapper.find("[data-testid='bot-post-poster']").exists()).toBe(false);
    });

    test("says a bot with no posts has posted nothing yet, and asks a poster to pick a channel", () => {
        const empty = draw({ posts: [] });
        expect(empty.get("[data-testid='bot-feed-empty']").text()).toContain("Nothing posted yet");
        expect(empty.get("[data-testid='bot-feed-empty']").text()).toContain("Pick a channel and say hello.");

        const viewOnly = draw({ posts: [], canPost: false });
        expect(viewOnly.get("[data-testid='bot-feed-empty']").text()).toContain("Nothing posted yet");
        expect(viewOnly.get("[data-testid='bot-feed-empty']").text()).not.toContain("Pick a channel");
    });

    test("is the bot's feed by name, for a screen reader", () => {
        expect(draw().get("[data-testid='bot-feed']").attributes("aria-label")).toBe("What Chip has posted");
    });
});

// Someone who may post as the bot edits or deletes its posts from the post itself: two tools that
// show on hover or focus, on a post that is still live. A post a moderator removed shows chat's mask
// and offers neither, and a deleted one is gone; someone who may only view the bot gets no tools.
describe("a post's Edit and Delete", () => {
    const toolsOf = (wrapper: VueWrapper): string[][] => wrapper.findAll("[data-testid='bot-post']").map(one =>
        one.findAll("[data-testid='bot-post-tools'] button").map(button => button.attributes("aria-label") ?? ""));

    // Chat's own actions (reply, quote, react, report) do not apply here, so its row draws no bar
    // and, on a phone, a long press opens no sheet: the post's two tools are all it offers.
    test("draws each post as a row chat's own actions never open on, its bar or a phone's sheet", () => {
        const rows = draw().findAllComponents(MessageRow);

        expect(rows).toHaveLength(3);
        expect(rows.every(row => row.props("isPreviewing") === true)).toBe(true);
    });

    test("offers Edit and Delete on each live post to someone who may post as the bot, and nothing to a viewer", () => {
        expect(toolsOf(draw())).toEqual([["Edit post", "Delete post"], ["Edit post", "Delete post"], ["Edit post", "Delete post"]]);
        expect(draw().get("[data-testid='bot-post-tools']").attributes("role")).toBe("toolbar");
        expect(toolsOf(draw({ canPost: false }))).toEqual([[], [], []]);
    });

    test("offers neither on a post a moderator removed or one its replies keep, which show chat's mask, and draws no other deleted post", () => {
        const masked = [
            { ...posts[0], message: { ...posts[0].message, visibility: "removed" as const, visibility_notice: "This message was removed by a moderator." } },
            { ...posts[1], message: { ...posts[1].message, deleted_at: todayAt(9), reply_count: 1 } },
            posts[2]
        ];
        const wrapper = draw({ posts: masked });

        expect(toolsOf(wrapper)).toEqual([[], [], ["Edit post", "Delete post"]]);
        expect(wrapper.findAll("[data-testid='message-row']").map(row => row.attributes("data-state"))).toEqual(["removed", "deleted", "message"]);

        const gone = draw({ posts: [posts[0], { ...posts[1], message: { ...posts[1].message, deleted_at: todayAt(9) } }, posts[2]] });
        expect(gone.findAll("[data-testid='message-row']").map(row => row.attributes("data-state"))).toEqual(["message", "message"]);
        expect(gone.text()).not.toContain("This message was deleted.");
    });

    test("with every post read deleted and older ones left, does not say nothing was posted", () => {
        const wrapper = draw({ posts: posts.map(post => ({ ...post, message: { ...post.message, deleted_at: todayAt(9) } })), hasOlder: true, loadOlder: async () => undefined });

        expect(wrapper.find("[data-testid='bot-feed-empty']").exists()).toBe(false);
        expect(wrapper.findAll("[data-testid='day-pill']")).toHaveLength(0);
    });

    test("asks to edit or to delete the post pressed", async () => {
        const wrapper = draw();
        const third = wrapper.findAll("[data-testid='bot-post']")[2];

        await third.get("[aria-label='Edit post']").trigger("click");
        await third.get("[aria-label='Delete post']").trigger("click");

        expect(wrapper.emitted("edit")).toEqual([[posts[2]]]);
        expect(wrapper.emitted("delete")).toEqual([[posts[2]]]);
    });

    test("opens chat's editor in place of the post being edited, with no tools on it, and hands back the words saved or the cancel", async () => {
        const wrapper = draw({ editingId: 3 });
        const third = wrapper.findAll("[data-testid='bot-post']")[2];

        expect(wrapper.findAll("[data-testid='message-editor']")).toHaveLength(1);
        expect(third.find("[data-testid='message-editor']").exists()).toBe(true);
        expect(third.find("[data-testid='bot-post-tools']").exists()).toBe(false);

        typeOver(third.get("[data-testid='edit-input']").element, "Serve Day is next Saturday!");
        await third.get("[data-testid='edit-save']").trigger("click");
        await third.get("[data-testid='edit-cancel']").trigger("click");

        expect(wrapper.emitted("saveEdit")).toEqual([[posts[2], "Serve Day is next Saturday!"]]);
        expect(wrapper.emitted("cancelEdit")).toHaveLength(1);
    });

    test("shows the refusal the last save met under the words, and holds Save while a save is out", () => {
        const refused = draw({ editingId: 3, editError: { code: "bot.refused", severity: "permission", text: "You can no longer post in Rock Solid Church, so you can't edit this post." } });
        expect(refused.get("[data-testid='edit-error']").text()).toBe("You can no longer post in Rock Solid Church, so you can't edit this post.");

        const saving = draw({ editingId: 3, isEditSaving: true });
        expect(saving.get("[data-testid='edit-save']").attributes("disabled")).toBeDefined();
    });
});

// Where the reader stands in the feed, as chat's own conversation keeps its reader: it opens at
// the newest post, an older page going in above leaves the post on screen where it stood, and a
// newest post that changes (another bot's feed, or a post just made) is shown.
describe("the bot's feed, scrolled", () => {
    const rowPx = 300;
    const clientPx = 400;
    const tops = new WeakMap<Element, number>();
    const spies: jest.SpyInstance[] = [];

    /** The rows the feed draws, in order, by their message: each one row tall, laid one under another. */
    const rowsIn = (element: HTMLElement): HTMLElement[] => Array.from(element.closest("[data-testid='bot-feed']")?.querySelectorAll<HTMLElement>("[data-message-id]") ?? []);

    beforeEach(() => {
        spies.push(jest.spyOn(HTMLElement.prototype, "offsetTop", "get").mockImplementation(function (this: HTMLElement) {
            return this.hasAttribute("data-message-id") ? rowsIn(this).indexOf(this) * rowPx : 0;
        }));
        spies.push(jest.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (this: HTMLElement) {
            return this.hasAttribute("data-message-id") ? rowPx : this.querySelectorAll("[data-message-id]").length * rowPx;
        }));
        spies.push(jest.spyOn(HTMLElement.prototype, "clientHeight", "get").mockImplementation(() => clientPx));
        spies.push(jest.spyOn(HTMLElement.prototype, "scrollHeight", "get").mockImplementation(function (this: HTMLElement) {
            return this.querySelectorAll("[data-message-id]").length * rowPx;
        }));
        spies.push(jest.spyOn(HTMLElement.prototype, "scrollTop", "get").mockImplementation(function (this: HTMLElement) {
            return tops.get(this) ?? 0;
        }));
        spies.push(jest.spyOn(HTMLElement.prototype, "scrollTop", "set").mockImplementation(function (this: HTMLElement, value: number) {
            tops.set(this, Math.max(0, Math.min(value, this.scrollHeight - clientPx)));
        }));
    });

    afterEach(() => {
        spies.splice(0).forEach(spy => spy.mockRestore());
    });

    const feedOf = (wrapper: VueWrapper): HTMLElement => wrapper.get("[data-testid='bot-feed']").element as HTMLElement;

    /** The reader scrolling to the top given, the browser telling the feed. */
    function scrollTo(wrapper: VueWrapper, top: number): void {
        feedOf(wrapper).scrollTop = top;
        feedOf(wrapper).dispatchEvent(new Event("scroll"));
    }

    const page = (from: number, to: number): BotPost[] => Array.from({ length: to - from + 1 }, (_, i) => post(from + i, `Post ${from + i}`, todayAt(9), church, null));

    test("keeps the post on screen where it stands as an older page goes in above it", async () => {
        const wrapper = mount(BotFeed, { props: { posts: page(3, 6), botName: "Chip", later }, attachTo: document.body });
        await flushPromises();
        expect(feedOf(wrapper).scrollTop).toBe(4 * rowPx - clientPx);

        scrollTo(wrapper, 100);
        await wrapper.setProps({ posts: page(1, 6) });
        await flushPromises();

        // Post 3 stood 100 px above the top; it now stands two rows down, and still 100 px above.
        expect(feedOf(wrapper).scrollTop).toBe(2 * rowPx + 100);
        wrapper.unmount();
    });

    test("shows the newest post of another bot's feed, though it holds as many posts", async () => {
        const wrapper = mount(BotFeed, { props: { posts: page(3, 6), botName: "Chip", later }, attachTo: document.body });
        await flushPromises();

        scrollTo(wrapper, 0);
        await wrapper.setProps({ posts: page(13, 16), botName: "GitHub" });
        await flushPromises();

        expect(feedOf(wrapper).scrollTop).toBe(4 * rowPx - clientPx);
        wrapper.unmount();
    });
});

/*
    A phone has no hover, so chat draws no bar over its rows there: a long press on a message opens
    its sheet of actions. A bot's post does the same, its sheet holding its two tools, rather than
    floating both over every post at once.
*/
describe("a post's Edit and Delete on a phone", () => {
    const phone: SessionContext = {
        isPhone: ref(true),
        isCompact: ref(true),
        me: computed(() => ({ personAliasGuid: "", name: "", photoUrl: null })),
        church: { name: "" },
        emojiSource: null,
        mentionSource: () => null,
        backStack: noBackStack
    };

    function drawOnPhone(props: Record<string, unknown> = {}): VueWrapper {
        return mount(BotFeed, { props: { posts, botName: "Chip", canPost: true, later, ...props }, global: { provide: { [chatSessionKey as symbol]: phone } }, attachTo: document.body });
    }

    /** A finger's pointer event; jsdom has no PointerEvent, so a mouse event carries the pointer's fields. */
    function touch(type: string): Event {
        const event = new MouseEvent(type, { bubbles: true, cancelable: true, clientX: 10, clientY: 10 });
        Object.defineProperty(event, "pointerType", { value: "touch" });
        Object.defineProperty(event, "isPrimary", { value: true });
        Object.defineProperty(event, "pointerId", { value: 1 });
        return event;
    }

    /** A finger held on an element past the long-press duration and lifted. */
    async function hold(target: Element): Promise<void> {
        await nextTick();
        jest.useFakeTimers();
        try {
            target.dispatchEvent(touch("pointerdown"));
            jest.advanceTimersByTime(450);
        }
        finally {
            jest.useRealTimers();
        }
        window.dispatchEvent(touch("pointerup"));
        await nextTick();
        await nextTick();
    }

    const sheetItems = (): string[] => Array.from(document.querySelectorAll(".chat-sheet-item")).map(item => item.textContent?.trim() ?? "");

    afterEach(() => {
        document.body.innerHTML = "";
    });

    test("draws no tools over the posts", () => {
        expect(drawOnPhone().find("[data-testid='bot-post-tools']").exists()).toBe(false);
    });

    test("opens a sheet of Edit post and Delete post on the post held, and asks for the one chosen", async () => {
        const wrapper = drawOnPhone();

        await hold(wrapper.findAll("[data-testid='bot-post']")[2].get("[data-testid='message-row']").element);
        expect(sheetItems()).toEqual(["Edit post", "Delete post"]);

        // A finger's tap on Edit post: down, up and the click it makes.
        const edit = document.querySelectorAll<HTMLElement>(".chat-sheet-item")[0];
        edit.dispatchEvent(touch("pointerdown"));
        window.dispatchEvent(touch("pointerup"));
        edit.click();
        await flushPromises();
        expect(wrapper.emitted("edit")).toEqual([[posts[2]]]);
    });

    test("holds nothing open for someone who may only view the bot", async () => {
        const wrapper = drawOnPhone({ canPost: false });

        await hold(wrapper.findAll("[data-testid='bot-post']")[2].get("[data-testid='message-row']").element);
        expect(sheetItems()).toEqual([]);
    });

    // The keyboard's way to the same sheet, as chat's rows give it: the posts are one tab stop,
    // the newest holding it at first, the arrows move between them, and Enter opens the sheet.
    const rowsOf = (wrapper: VueWrapper): HTMLElement[] => wrapper.findAll("[data-testid='bot-post'] [data-testid='message-row']").map(row => row.element as HTMLElement);

    function press(element: Element, key: string): void {
        element.dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true }));
    }

    test("makes the posts one tab stop, held by the newest, as chat's rows are", async () => {
        const wrapper = drawOnPhone();
        await nextTick();

        expect(rowsOf(wrapper).map(row => row.getAttribute("tabindex"))).toEqual(["-1", "-1", "0"]);
    });

    test("opens the sheet from the keyboard: Enter on the focused post, which asks for the tool chosen on that post", async () => {
        const wrapper = drawOnPhone();
        await nextTick();
        const rows = rowsOf(wrapper);

        rows[2].focus();
        press(rows[2], "ArrowUp");
        expect(document.activeElement).toBe(rows[1]);

        press(rows[1], "Enter");
        await nextTick();
        await nextTick();
        expect(sheetItems()).toEqual(["Edit post", "Delete post"]);

        document.querySelectorAll<HTMLElement>(".chat-sheet-item")[1].click();
        await flushPromises();
        expect(wrapper.emitted("delete")).toEqual([[posts[1]]]);
    });

    test("opens nothing from the keyboard for someone who may only view the bot", async () => {
        const wrapper = drawOnPhone({ canPost: false });
        await nextTick();
        const newest = rowsOf(wrapper)[2];

        newest.focus();
        press(newest, "Enter");
        await nextTick();
        await nextTick();
        expect(sheetItems()).toEqual([]);
    });

    // Chat's row turns its hold off while its editor is open, so a finger there selects and
    // pastes as it would in any box; the post open in the editor offers no tools, so neither.
    test("leaves a press in the post's open editor to the editor: its phone's menu and its next tap", async () => {
        const wrapper = drawOnPhone({ editingId: 3 });
        const input = wrapper.findAll("[data-testid='bot-post']")[2].get("[data-testid='edit-input']").element;
        await nextTick();

        const menu = new MouseEvent("contextmenu", { bubbles: true, cancelable: true });
        jest.useFakeTimers();
        try {
            input.dispatchEvent(touch("pointerdown"));
            input.dispatchEvent(menu);
            jest.advanceTimersByTime(450);
        }
        finally {
            jest.useRealTimers();
        }
        window.dispatchEvent(touch("pointerup"));
        const tap = new MouseEvent("click", { bubbles: true, cancelable: true });
        input.dispatchEvent(tap);

        expect(menu.defaultPrevented).toBe(false);
        expect(tap.defaultPrevented).toBe(false);
        expect(sheetItems()).toEqual([]);
    });

    test("opens a scheduled post's own sheet by a hold or Enter: Edit post and Cancel post, or Cancel post alone for someone who may not change it", async () => {
        const waiting = queued("7", "2026-12-16T09:00");
        const wrapper = drawOnPhone({ comingUp: [waiting] });

        await hold(wrapper.get("[data-testid='bot-queued'] [data-testid='queued-row']").element);
        expect(sheetItems()).toEqual(["Edit post", "Cancel post"]);

        const edit = document.querySelectorAll<HTMLElement>(".chat-sheet-item")[0];
        edit.dispatchEvent(touch("pointerdown"));
        window.dispatchEvent(touch("pointerup"));
        edit.click();
        await flushPromises();
        expect(wrapper.emitted("editQueued")).toEqual([[waiting]]);
        wrapper.unmount();

        const viewer = drawOnPhone({ canPost: false, comingUp: [{ ...waiting, canEdit: false }] });
        await viewer.get("[data-testid='bot-queued']").trigger("keydown", { key: "Enter" });
        expect(sheetItems()).toEqual(["Cancel post"]);
        viewer.unmount();

        // Blocked elsewhere while the sheet is open: it offers what the row now offers, on the row as it now is.
        const covered = { ...waiting, body: null, revision: 2 };
        const open = drawOnPhone({ comingUp: [waiting] });
        await open.get("[data-testid='bot-queued']").trigger("keydown", { key: "Enter" });
        await open.setProps({ comingUp: [covered] });
        expect(sheetItems()).toEqual(["Cancel post"]);
        document.querySelector<HTMLElement>(".chat-sheet-item")?.click();
        await flushPromises();
        expect(open.emitted("cancelQueued")).toEqual([[covered]]);
        open.unmount();

        const blocker = drawOnPhone({ comingUp: [{ ...waiting, body: null }] });
        await blocker.get("[data-testid='bot-queued']").trigger("keydown", { key: "Enter" });
        expect(sheetItems()).toEqual(["Cancel post"]);
    });
});
