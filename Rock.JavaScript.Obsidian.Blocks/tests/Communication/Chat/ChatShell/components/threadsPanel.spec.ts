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
// The threads panel: the open conversation's threads, or every thread the person follows, in two
// tabs. Each row is one button with a label that says the whole row; the @ badge counts mentions
// of the reader and shows only when there are any; a row just unfollowed on the All tab stays,
// dimmed, until the list is fetched again. Both tabs have an empty state, a failed refresh and a
// failed follow each say so in place, and the list is one tab stop that the arrow keys move
// through, Right reaching a row's follow toggle.
//
// The component these tests are written to, threadsPanel.partial.obs, in the shared panel host:
//
//   props: tab: "channel" | "all", rows: ThreadListRow[] (chat_list_threads' rows), isLoading: boolean,
//          isRefreshing: boolean, error: ChatError | null (the list's), followError: { rootId: number,
//          isFollowing: boolean, failure: { alone, besideRetry, canRetry } } | null (the newest refused follow), channelId: string (the open
//          conversation), kind: "channel" | "person" | "group" (the open conversation's),
//          roomTitles: Record<string, string> (each conversation's title by channel id, as the
//          header shows it), roomKinds: Record<string, "channel" | "person" | "group">,
//          publicRooms: Record<string, boolean> (whether each channel is public, which draws its
//          hash rather than its lock, as the sidebar does), loadMore: () => Promise<void> (asks the
//          next page, settling once it is in or its failure is the list's error); the reader and
//          the phone flag come from the session
//   emits: open(rootId: number, channelId: string), tab(tab: "channel" | "all"), refresh,
//          follow(rootId: number, isFollowing: boolean), close
//   marks: thread-row (each row, class is-unread and is-off), thread-row-open (the row's button,
//          labelled), thread-row-follow (aria-pressed, changed at once), thread-row-mentions,
//          thread-row-status ("Following" or "Not following"), thread-row-error, thread-skeleton,
//          threads-empty (the shared empty state's title and line), threads-error, threads-refresh;
//          the panel draws no tabs: its scope is the tab it is given. The panel host's marks are
//          threadDrawer.spec's.
//
// A refusal shows the server's sentence; a call that never reached the platform has none, and
// shows the design's offline sentence.
import { readFileSync } from "fs";
import { join } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import ThreadsPanel from "../../../../../src/Communication/Chat/ChatShell/components/threadsPanel.partial.obs";
import Icon from "../../../../../src/Communication/Chat/ChatShell/ui/icon.partial.obs";
import ListRow from "../../../../../src/Communication/Chat/ChatShell/ui/listRow.partial.obs";
import { ChatError } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { providedSession } from "../sessionShapes";

const me = "a0000001-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";
const ben = "a0000003-0000-4000-8000-000000000000";
const channel = "c0000001-0000-4000-8000-000000000000";
const worship = "c0000002-0000-4000-8000-000000000000";

const roomTitles: Record<string, string> = { [channel]: "young-adults", [worship]: "Worship Team" };

/** 9:41 AM today in local time. */
const todayAtNineFortyOne = ((): string => {
    const at = new Date();
    at.setHours(9, 41, 0, 0);
    return at.toISOString();
})();

const offline: ChatError = { code: "rpc.transport", severity: "failed" };

/** One row of chat_list_threads, exactly its keys, its root as chat_messages_json answers it. */
function row(rootId: number, extra: Record<string, unknown> = {}, rootExtra: Record<string, unknown> = {}): Record<string, unknown> {
    return {
        channel_id: channel,
        root: {
            id: rootId,
            parent_id: null,
            person_alias_guid: anna,
            sender_nick_name: "Anna",
            sender_last_name: "Reyes",
            sender_avatar_url: null,
            sender_listed: true,
            message_type: "text",
            body: "Who's in for Saturday's hike?",
            pieces: null,
            blocks: null,
            created_at: todayAtNineFortyOne,
            edited_at: null,
            deleted_at: null,
            visibility: "visible",
            visibility_notice: null,
            reply_count: 3,
            last_reply_at: todayAtNineFortyOne,
            participant_count: 2,
            repliers: [{ person_alias_guid: ben, nick_name: "Ben", last_name: "Okafor", avatar_url: null }],
            thread_following: true,
            thread_unread: false,
            ...rootExtra
        },
        reply_count: 3,
        last_reply_at: todayAtNineFortyOne,
        last_reply_id: rootId + 3,
        participant_count: 2,
        following: true,
        has_unread: false,
        mention_count: 0,
        ...extra
    };
}

let wrapper: VueWrapper | null = null;

function draw(given: Record<string, unknown> = {}): VueWrapper {
    // the reader and the phone flag are the session's, which the panel reads for itself
    const { personAliasGuid = me, isPhone = false, connection = "ok", ...props } = given;
    wrapper = mount(ThreadsPanel, {
        props: {
            tab: "channel",
            rows: [row(40)],
            isLoading: false,
            isRefreshing: false,
            error: null,
            followError: null,
            channelId: channel,
            kind: "channel",
            roomTitles,
            loadMore: (): Promise<void> => new Promise(() => undefined),
            ...props
        },
        global: { provide: providedSession({ isPhone: isPhone as boolean, me: { personAliasGuid: personAliasGuid as string }, connection: connection as "ok" | "offline" | "ourSide" }) },
        attachTo: document.body
    });
    return wrapper;
}

/** Text as a person reads it; some ICU builds put a narrow no-break space before AM and PM. */
function plain(text: string | undefined | null): string {
    return (text ?? "").replace(/\s+/g, " ").trim();
}

function rowsOf(w: VueWrapper): ReturnType<VueWrapper["findAll"]> {
    return w.findAll("[data-testid='thread-row']");
}

function openButtons(w: VueWrapper): HTMLElement[] {
    return w.findAll("[data-testid='thread-row-open']").map(b => b.element as HTMLElement);
}

async function press(element: HTMLElement, key: string): Promise<void> {
    element.dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true }));
    await nextTick();
}

beforeAll(() => {
    window.ResizeObserver ??= class {
        observe(): void { /* jsdom lays nothing out. */ }
        unobserve(): void { /* As above. */ }
        disconnect(): void { /* As above. */ }
    } as unknown as typeof ResizeObserver;
    Element.prototype.scrollIntoView ??= function scrollIntoView(): void { /* jsdom scrolls nothing. */ };
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

describe("the header", () => {
    test("titles the panel Threads and names the open conversation on its own tab", () => {
        const w = draw();

        expect(w.get("[data-testid='panel-title']").text()).toBe("Threads");
        expect(w.get("[data-testid='panel-subtitle']").text()).toBe("young-adults");
    });

    test("says Threads you follow on the All tab", () => {
        const w = draw({ tab: "all" });

        expect(w.get("[data-testid='panel-subtitle']").text()).toBe("Threads you follow");
    });

    test("refreshes from its button, which says it is busy while it is", async () => {
        const w = draw();

        const refresh = w.get("[data-testid='threads-refresh']");
        expect(refresh.attributes("aria-label")).toBe("Refresh threads");
        await refresh.trigger("click");
        expect(w.emitted("refresh")).toHaveLength(1);

        await w.setProps({ isRefreshing: true });
        expect(w.get("[data-testid='threads-refresh']").attributes("aria-busy")).toBe("true");
    });
});

// The panel shows the one scope it is given: the open conversation's threads from the header,
// or every thread the reader follows from Activity, which holds the tabs between Mentions and
// Threads. It draws no tabs of its own.
describe("the scope", () => {
    test.each([
        ["channel", "channel"],
        ["person", "channel"],
        ["group", "channel"],
        ["channel", "all"]
    ])("in a %s, on the %s scope, draws no tabs of its own", (kind, tab) => {
        const w = draw({ kind, tab });

        expect(w.find("[role='tablist']").exists()).toBe(false);
        expect(w.findAll("[role='tab']")).toHaveLength(0);
        expect(w.find("[role='tabpanel']").exists()).toBe(false);
    });

    test("lists across rooms on the scope of every thread followed, each row naming its room", () => {
        const w = draw({ tab: "all", rows: [row(40), row(30, { channel_id: worship })] });

        expect(rowsOf(w).map(drawn => plain(drawn.get(".chat-ls-sub").text()))).toEqual(["young-adults", "Worship Team"]);
    });

    // The threads list asks for no first focus of its own: the panel's X takes it as the list
    // opens, before any row is there, as the design asks of a list with no field.
    test("marks no row to take focus as it opens", () => {
        const w = draw({ rows: [row(40), row(30)] });

        expect(w.findAll("[data-testid='thread-row-open']").some(open => open.attributes("data-autofocus") !== undefined)).toBe(false);
    });
});

describe("a row", () => {
    test("is one button saying the whole row, as the design writes it", () => {
        const w = draw({ rows: [row(40, { has_unread: true, mention_count: 1 })] });

        expect(plain(w.get("[data-testid='thread-row-open']").attributes("aria-label"))).toBe(
            "New replies. Anna Reyes in young-adults: Who's in for Saturday's hike? 3 replies, last reply 9:41 AM, 1 mention of you, following. Open thread");
    });

    test("on the All tab names its own room, and a row just unfollowed says so", () => {
        const w = draw({
            tab: "all",
            rows: [row(70, { channel_id: worship, following: false, reply_count: 2, mention_count: 2 }, { person_alias_guid: ben, sender_nick_name: "Ben", sender_last_name: "Okafor", body: "Bring snacks" })]
        });

        expect(plain(w.get("[data-testid='thread-row-open']").attributes("aria-label"))).toBe(
            "Ben Okafor in Worship Team: Bring snacks. 2 replies, last reply 9:41 AM, 2 mentions of you, not following. Open thread");
    });

    test.each([[true, "hash"], [false, "lock"]])("on the All tab marks a channel that is public %s with its %s, as the sidebar does", (isPublic, icon) => {
        const w = draw({
            tab: "all",
            rows: [row(70, { channel_id: worship })],
            roomKinds: { [worship]: "channel" },
            publicRooms: { [worship]: isPublic }
        });

        const sub = w.get("[data-testid='thread-row'] .chat-ls-sub");
        expect(sub.findAllComponents(Icon).map(i => i.props("name"))).toEqual([icon]);
    });

    // A two-person direct message is titled by the other person, so a root of theirs would name
    // them twice: once as its author and again as the conversation.
    describe("in a two-person direct message", () => {
        const dm = "c0000003-0000-4000-8000-000000000000";

        function drawDm(author: Record<string, unknown>): VueWrapper {
            return draw({
                tab: "all",
                rows: [row(80, { channel_id: dm, reply_count: 1 }, { body: "Slides?", ...author })],
                roomTitles: { ...roomTitles, [dm]: "Priya Shah" },
                roomKinds: { [dm]: "person" }
            });
        }

        test("a root by the other person names them once: the head keeps the icon without the conversation's name", () => {
            const w = drawDm({ sender_nick_name: "Priya", sender_last_name: "Shah" });

            const head = w.get("[data-testid='thread-row'] .chat-ls-head");
            expect(plain(head.get("b").text())).toBe("Priya Shah");
            const sub = head.get(".chat-ls-sub");
            expect(sub.findAllComponents(Icon).map(i => i.props("name"))).toEqual(["message"]);
            expect(plain(sub.text())).toBe("");
        });

        test("a root by the other person is said to be in your conversation, not your conversation with them", () => {
            const w = drawDm({ sender_nick_name: "Priya", sender_last_name: "Shah" });

            expect(plain(w.get("[data-testid='thread-row-open']").attributes("aria-label"))).toMatch(/^Priya Shah in your conversation: Slides\? 1 reply, /);
        });

        test("the reader's own root still names the conversation with the other person", () => {
            const w = drawDm({ person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Ellis" });

            expect(plain(w.get("[data-testid='thread-row'] .chat-ls-sub").text())).toBe("Priya Shah");
            expect(plain(w.get("[data-testid='thread-row-open']").attributes("aria-label"))).toMatch(/^You in your conversation with Priya Shah: Slides\? 1 reply, /);
        });
    });

    test("a group conversation's root names the group in its head and its label", () => {
        const group = "c0000004-0000-4000-8000-000000000000";
        const w = draw({
            tab: "all",
            rows: [row(90, { channel_id: group, reply_count: 1 }, { sender_nick_name: "Priya", sender_last_name: "Shah", body: "Slides?" })],
            roomTitles: { ...roomTitles, [group]: "Priya, Ben and you" },
            roomKinds: { [group]: "group" }
        });

        expect(plain(w.get("[data-testid='thread-row'] .chat-ls-sub").text())).toBe("Priya, Ben and you");
        expect(plain(w.get("[data-testid='thread-row-open']").attributes("aria-label"))).toMatch(/^Priya Shah in Priya, Ben and you: Slides\? 1 reply, /);
    });

    test("draws an @all chip in a group's root as the conversation's, and in a channel's as the channel's", () => {
        const group = "c0000004-0000-4000-8000-000000000000";
        const pieces = { body: "<@all> hi", pieces: [{ type: "mention", text: "@all", all: true }, { type: "text", text: " hi" }] };
        const w = draw({
            tab: "all",
            rows: [row(90, { channel_id: group }, pieces), row(40, {}, pieces)],
            roomTitles: { ...roomTitles, [group]: "Priya, Ben and you" },
            roomKinds: { [group]: "group", [channel]: "channel" }
        });

        const chips = w.findAll("[data-testid='piece-mention']");
        expect(chips.map(chip => chip.attributes("aria-label"))).toEqual(["@all, everyone in this conversation", "@all, everyone in this channel"]);
    });

    test("names the reader's own root You", () => {
        const w = draw({ rows: [row(40, {}, { person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Ellis" })] });

        expect(plain(w.get("[data-testid='thread-row-open']").attributes("aria-label"))).toMatch(/^You in young-adults: /);
    });

    test("opens its thread in its own conversation", async () => {
        const w = draw({ tab: "all", rows: [row(70, { channel_id: worship })] });

        await w.get("[data-testid='thread-row-open']").trigger("click");

        expect(w.emitted("open")).toEqual([[70, worship]]);
    });

    test("is bold when it has new replies, and only then", () => {
        const w = draw({ rows: [row(40, { has_unread: true }), row(30)] });

        expect(rowsOf(w).map(r => r.classes().includes("is-unread"))).toEqual([true, false]);
    });

    test("shows the @ badge with the count only when the reader is mentioned", () => {
        const w = draw({ rows: [row(40, { mention_count: 2 }), row(30, { mention_count: 0 })] });

        const [mentioned, quiet] = rowsOf(w);
        expect(mentioned.get("[data-testid='thread-row-mentions']").text()).toBe("2");
        expect(quiet.find("[data-testid='thread-row-mentions']").exists()).toBe(false);
    });

    test("says Following on the conversation's tab", () => {
        const w = draw();

        expect(w.get("[data-testid='thread-row-status']").text()).toContain("Following");
    });

    // One date per thread: its last reply's, at the row's end, which is the list's order, as the
    // sidebar's. The day it started is not drawn beside it as a second, unlabelled date.
    test("draws one date, its last reply's, and no day it started", () => {
        const yesterday = new Date(todayAtNineFortyOne);
        yesterday.setDate(yesterday.getDate() - 1);
        const w = draw({ rows: [row(40, {}, { created_at: yesterday.toISOString() })] });

        const drawn = rowsOf(w)[0];
        expect(drawn.findAll("time").map(time => plain(time.text()))).toEqual(["9:41 AM"]);
        expect(plain(drawn.text())).not.toMatch(/Started|Yesterday/);
    });

    // On a phone a row keeps its time and draws no bell: a column of bells would hide every
    // row's time, and a thread is followed or unfollowed from its own drawer.
    test("on a phone keeps its time and draws no follow bell, saying no Right arrow to one", () => {
        const w = draw({ isPhone: true, tab: "all", rows: [row(40, { following: false }), row(30)] });

        expect(w.find("[data-testid='thread-row-follow']").exists()).toBe(false);
        expect(rowsOf(w).map(drawn => plain(drawn.get("time").text()))).toEqual(["9:41 AM", "9:41 AM"]);
        expect(w.findAll(".chat-lrow-actions")).toHaveLength(0);
        expect(plain(w.get("[aria-describedby]").element.ownerDocument.getElementById(String(w.get("[data-testid='thread-row-open']").attributes("aria-describedby")))?.textContent)).toBe("Up and down arrows move between rows.");
    });
});

describe("following from a row", () => {
    test("the toggle asks to change the row's follow", async () => {
        const w = draw();

        const toggle = w.get("[data-testid='thread-row-follow']");
        expect(toggle.attributes("aria-pressed")).toBe("true");
        expect(toggle.attributes("aria-label")).toBe("Unfollow thread by Anna Reyes");

        await toggle.trigger("click");
        expect(w.emitted("follow")).toEqual([[40, false]]);
    });

    test("the toggle is never held busy: the bell changes at once and a second press asks again", async () => {
        const w = draw();

        const toggle = w.get("[data-testid='thread-row-follow']");
        expect(toggle.attributes("aria-busy")).toBeUndefined();
        expect(toggle.attributes("aria-disabled")).toBeUndefined();
        expect(w.find(".chat-ls-row.is-busy").exists()).toBe(false);

        await toggle.trigger("click");
        await w.setProps({ rows: [row(40, { following: false })] });
        await w.get("[data-testid='thread-row-follow']").trigger("click");

        expect(w.emitted("follow")).toEqual([[40, false], [40, true]]);
    });

    test("a row unfollowed on the All tab stays, dimmed, saying Not following", () => {
        const w = draw({ tab: "all", rows: [row(40, { following: false }), row(30)] });

        const [unfollowed, followed] = rowsOf(w);
        expect(unfollowed.classes()).toContain("is-off");
        expect(unfollowed.get("[data-testid='thread-row-status']").text()).toBe("Not following");
        expect(followed.classes()).not.toContain("is-off");
    });

    test("a refused change shows its sentence and Try again on its row only, said at once through the chat's one voice", async () => {
        const w = draw({ rows: [row(40), row(30)] });
        await w.setProps({ followError: { rootId: 40, isFollowing: false, failure: { alone: "Something went wrong in chat. Try again in a moment.", besideRetry: "Something went wrong in chat.", canRetry: true } } });
        await nextTick();

        const [failed, other] = rowsOf(w);
        const error = failed.get("[data-testid='thread-row-error']");
        expect(plain(error.text())).toBe("Something went wrong in chat. Try again");
        expect(error.attributes("role")).toBeUndefined();
        expect(document.querySelector("[data-testid='announcer-assertive']")?.textContent).toBe("Something went wrong in chat. Try again in a moment.");
        expect(other.find("[data-testid='thread-row-error']").exists()).toBe(false);
    });

    // The whole chat's state was announced as it showed, and it explains a change the connection
    // may have failed, so nothing more is said beside it, as the row's note is held.
    test("a change the connection state explains is not said aloud beside the strip", async () => {
        const transport = { code: "rpc.transport", severity: "failed" as const };
        const failure = { alone: "Chat is having trouble right now. Try again in a moment.", besideRetry: "Chat is having trouble right now.", canRetry: true, connectionError: transport };
        const w = draw({ rows: [row(40)], connection: "offline" });
        await w.setProps({ followError: { rootId: 40, isFollowing: false, failure } });
        await nextTick();

        expect(document.querySelector("[data-testid='announcer-assertive']")?.textContent ?? "").toBe("");
    });

    test("a refusal another try cannot pass shows its sentence alone, with no Try again", () => {
        const w = draw({ rows: [row(40)], followError: { rootId: 40, isFollowing: false, failure: { alone: "You're no longer in this channel.", besideRetry: "You're no longer in this channel.", canRetry: false } } });

        const error = w.get("[data-testid='thread-row-error']");
        expect(plain(error.text())).toBe("You're no longer in this channel.");
        expect(error.find("[data-testid='note-retry']").exists()).toBe(false);
    });

    test("Try again asks the refused change again", async () => {
        const w = draw({ rows: [row(40)], followError: { rootId: 40, isFollowing: false, failure: { alone: "You're offline. Try again when you're back.", besideRetry: "You're offline.", canRetry: true } } });

        await w.get("[data-testid='thread-row-error'] [data-testid='note-retry']").trigger("click");

        expect(w.emitted("follow")).toEqual([[40, false]]);
    });

    // Try again takes its button away as the change is asked again, so focus goes to the bell it
    // asked again, and that row holds the list's tab stop.
    test("Try again leaves focus on the row's bell it asked again", async () => {
        const w = draw({ rows: [row(40), row(30)], followError: { rootId: 30, isFollowing: false, failure: { alone: "No.", besideRetry: "No.", canRetry: true } } });

        (w.get("[data-testid='thread-row-error'] [data-testid='note-retry']").element as HTMLElement).focus();
        await w.get("[data-testid='thread-row-error'] [data-testid='note-retry']").trigger("click");
        // the shell clears the refusal as it asks again
        await w.setProps({ followError: null });
        await nextTick();

        const second = rowsOf(w)[1];
        expect(document.activeElement).toBe(second.get("[data-testid='thread-row-follow']").element);
        expect(second.get("[data-testid='thread-row-open']").attributes("tabindex")).toBe("0");
    });
});

describe("loading, empty and failed", () => {
    test("draws three skeleton rows while the list loads", () => {
        const w = draw({ isLoading: true, rows: [] });

        expect(w.findAll("[data-testid='thread-skeleton']")).toHaveLength(3);
        expect(rowsOf(w)).toHaveLength(0);
    });

    test.each([
        ["channel", "young-adults", "No threads in young-adults yet"],
        ["person", "Marcus Bell", "No threads with Marcus Bell yet"],
        ["group", "Anna, Ben and Marcus", "No threads in this conversation yet"]
    ])("an empty %s tab says so and offers every followed thread", async (kind, conversation, title) => {
        const w = draw({ kind, rows: [], roomTitles: { [channel]: conversation } });

        expect(plain(w.get("[data-testid='threads-empty'] .chat-empty-title").text())).toBe(title);
        expect(plain(w.get("[data-testid='threads-empty'] .chat-empty-text").text())).toBe(
            "Reply to any message to start one. Threads you follow from every conversation are in Activity.");

        const seeAll = w.findAll("[data-testid='threads-empty'] button").find(b => plain(b.text()) === "See all followed threads");
        expect(seeAll).toBeDefined();
        await seeAll!.trigger("click");
        expect(w.emitted("tab")).toEqual([["all"]]);
    });

    test("an empty All tab says how a thread comes to be followed", () => {
        const w = draw({ tab: "all", rows: [] });

        expect(plain(w.get("[data-testid='threads-empty'] .chat-empty-title").text())).toBe("You're not following any threads");
        expect(plain(w.get("[data-testid='threads-empty'] .chat-empty-text").text())).toBe(
            "You follow a thread when you start it, reply in it or are mentioned in it. New replies to those threads collect here.");
    });

    test("a refresh that failed for the connection while the state shows keeps the rows and says nothing of its own", () => {
        const w = draw({ error: offline, connection: "offline" });

        expect(w.find("[data-testid='threads-error']").exists()).toBe(false);
        expect(rowsOf(w)).toHaveLength(1);
        expect(plain(w.text())).not.toMatch(/offline|connection/i);
    });

    test("a refresh that failed while chat is reached says so in the list's words over the rows it kept, with Try again", async () => {
        const w = draw({ error: offline });

        const strip = w.get("[data-testid='threads-error']");
        expect(plain(strip.text())).toContain("Couldn't refresh.");
        expect(plain(strip.text())).not.toContain("offline");
        expect(rowsOf(w)).toHaveLength(1);

        const again = strip.findAll("button").find(b => plain(b.text()) === "Try again");
        expect(again).toBeDefined();
        await again!.trigger("click");
        expect(w.emitted("refresh")).toHaveLength(1);
    });

    test("a refused refresh shows the server's sentence", () => {
        const w = draw({ error: { code: "rpc.unavailable", severity: "failed", text: "Chat is busy. Try again in a minute." } });

        expect(plain(w.get("[data-testid='threads-error']").text())).toContain("Chat is busy. Try again in a minute.");
    });
});

describe("the keyboard", () => {
    test("the list is one tab stop, the first row until another is focused", async () => {
        const w = draw({ rows: [row(40), row(30), row(20)] });

        expect(openButtons(w).map(b => b.tabIndex)).toEqual([0, -1, -1]);

        openButtons(w)[1].focus();
        await nextTick();
        expect(openButtons(w).map(b => b.tabIndex)).toEqual([-1, 0, -1]);
    });

    test("Up and Down move between rows, Home and End to the ends", async () => {
        const w = draw({ rows: [row(40), row(30), row(20)] });
        const [first, second, third] = openButtons(w);
        first.focus();

        await press(first, "ArrowDown");
        expect(document.activeElement).toBe(second);

        await press(second, "End");
        expect(document.activeElement).toBe(third);

        await press(third, "ArrowDown");
        expect(document.activeElement).toBe(third);

        await press(third, "Home");
        expect(document.activeElement).toBe(first);

        await press(first, "ArrowUp");
        expect(document.activeElement).toBe(first);
    });

    test("Right reaches the row's follow toggle and Left returns to the row", async () => {
        const w = draw({ rows: [row(40), row(30)] });
        const [first] = openButtons(w);
        const toggle = rowsOf(w)[0].get("[data-testid='thread-row-follow']").element as HTMLElement;
        first.focus();

        await press(first, "ArrowRight");
        expect(document.activeElement).toBe(toggle);

        await press(toggle, "ArrowLeft");
        expect(document.activeElement).toBe(first);
    });

    test("the follow toggle is outside the tab order, reached by Right alone", () => {
        const w = draw();

        expect((w.get("[data-testid='thread-row-follow']").element as HTMLElement).tabIndex).toBe(-1);
    });
});

describe("a row's text", () => {
    // A mention in a row's text is quiet: its pill is as tall as the list's own line, so two lines
    // of a root holding a chip are as tall as two without. In the conversation a chip stands on its
    // own 20px line; the list must not. The rule is the stylesheet's, beside the list text it
    // serves, so every list draws its chips alike.

    /** The chat stylesheet's rules, selector and body. */
    function sheetRules(): Array<{ selector: string, body: string }> {
        const sheet = readFileSync(join(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8").replace(/\/\*[\s\S]*?\*\//g, "");
        return Array.from(sheet.matchAll(/([^{}]+)\{([^{}]*)\}/g)).map(m => ({ selector: m[1].trim(), body: m[2] }));
    }

    test("draws a mention chip on the list's own line, so a chip never makes its line taller", () => {
        const chip = sheetRules().find(r => r.selector === ".chat-shell .chat-ls-text .chat-mn");

        expect(chip?.body).toMatch(/line-height:\s*inherit;/);
        expect(chip?.body).not.toMatch(/display:/);
    });
});

// The list waterfalls in when the panel opens with its first page, and again after a refresh:
// each row carries the panel's one entrance, and the host places the rows in sight in order.
describe("the list's entrance", () => {
    function entered(w: VueWrapper): { isEntering: boolean, order: string[] } {
        return {
            isEntering: w.get(".chat-panel-body").classes().includes("is-entering"),
            order: w.findAll("[data-testid='thread-row']").map(r => r.classes().includes("chat-enter") ? (r.element as HTMLElement).style.getPropertyValue("--chat-enter-at") : "none")
        };
    }

    test("the first page's rows rise in, one after another in list order", async () => {
        const w = draw({ isLoading: true, rows: [] });
        expect(entered(w).isEntering).toBe(false);

        await w.setProps({ isLoading: false, rows: [row(40), row(41), row(42)] });
        expect(entered(w)).toEqual({ isEntering: true, order: ["0", "1", "2"] });
    });

    test("a thread that moves in live does not rise in, and the first page's rows go on rising", async () => {
        const w = draw({ rows: [row(40), row(41)] });

        await w.setProps({ rows: [row(43), row(40), row(41)] });
        expect(entered(w).isEntering).toBe(true);
        expect(w.findAll("[data-testid='thread-row']").map(r => r.attributes("data-chat-settled") !== undefined)).toEqual([true, false, false]);
    });

    // A refresh asks the list again, so it lands as a first page: every row in sight rises again.
    test("a refresh replays the entrance over every row it brings", async () => {
        const w = draw({ rows: [row(40), row(41)] });

        await w.setProps({ isRefreshing: true });
        expect(entered(w).isEntering).toBe(false);
        await w.setProps({ isRefreshing: false, rows: [row(43), row(40), row(41)] });

        expect(entered(w)).toEqual({ isEntering: true, order: ["0", "1", "2"] });
        expect(w.findAll("[data-testid='thread-row']").some(r => r.attributes("data-chat-settled") !== undefined)).toBe(false);
    });

    test("the other tab's first page rises in as the list's own", async () => {
        const w = draw({ rows: [row(40)] });
        await w.setProps({ rows: [row(41), row(40)] });

        await w.setProps({ tab: "all", isLoading: true, rows: [] });
        await w.setProps({ isLoading: false, rows: [row(50), row(51)] });
        expect(entered(w).isEntering).toBe(true);
    });
});

// A root by someone the reader blocked reads as the feed's quiet line does: no name and no face of
// theirs, the blank face in its place, and the body withheld.
describe("a root by someone the reader blocked", () => {
    const withheld = { sender_nick_name: null, sender_last_name: null, sender_avatar_url: null, body: null, pieces: null, blocked: true };

    test("draws no name and the blank face, never initials from a word standing in for a name", () => {
        const w = draw({ rows: [row(80, {}, withheld)] });

        const drawn = w.get("[data-testid='thread-row']");
        expect(drawn.find(".chat-ls-head b").exists()).toBe(false);
        const face = drawn.get(".chat-ls-avw");
        expect(plain(face.text())).toBe("");
        expect(face.findAllComponents(Icon).map(i => i.props("name"))).toEqual(["users"]);
        expect(plain(drawn.get(".chat-ls-text").text())).toBe("Message from someone you blocked");
    });

    test("is said as someone's, and its bell names no one", () => {
        const w = draw({ rows: [row(80, {}, withheld)] });

        expect(w.get("[data-testid='thread-row-open']").attributes("aria-label")).toMatch(/^Someone in /);
        expect(w.get("[data-testid='thread-row-follow']").attributes("aria-label")).toBe("Unfollow thread by Someone");
    });
});

// Every thread is drawn on the shared list row: its button is the row's, its follow toggle is
// among the row's actions, and a row unfollowed on the All tab is faded with its toggle held out.
// The block's sheet then holds no recipe of a panel's row, and the list reaches into no part.
describe("the shared list row", () => {
    test("draws each thread on the list row, its follow toggle among the row's actions", () => {
        const w = draw({ tab: "all", rows: [row(40, { following: false }), row(30)] });

        const drawn = w.findAllComponents(ListRow);
        expect(drawn).toHaveLength(2);
        expect(openButtons(w).every(b => b.classList.contains("chat-lrow-hit"))).toBe(true);
        expect(drawn[0].get("[data-testid='thread-row-follow']").element.closest(".chat-lrow-actions")).not.toBeNull();
        expect([drawn[0].props("dimmed"), drawn[0].props("actionsShown")]).toEqual([true, true]);
        expect([drawn[1].props("dimmed"), drawn[1].props("actionsShown")]).toEqual([false, null]);
    });

    test("leaves the row's recipe to the list row: none in the sheet, and no reach into a part for it", () => {
        const sheet = readFileSync(join(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8");
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/threadsPanel.partial.obs"), "utf8");

        expect(sheet).not.toMatch(/\.chat-ls-(hit|in)\b/);
        expect(sheet).not.toMatch(/\.chat-ls-row:hover/);
        expect(source).not.toMatch(/:deep\(\.chat-ls-follow/);
    });
});

// The next page is asked of the loader the panel is given, as the end of the list scrolls into
// view; its promise lets the panel ask again after a page that leaves the end in view.
describe("loading more", () => {
    const original = window.IntersectionObserver;
    let report: (isIntersecting: boolean) => void = () => undefined;

    beforeEach(() => {
        window.IntersectionObserver = class {
            constructor(callback: IntersectionObserverCallback) {
                report = isIntersecting => callback([{ isIntersecting } as IntersectionObserverEntry], this as unknown as IntersectionObserver);
            }
            observe(): void { /* reported by the test */ }
            unobserve(): void { /* as above */ }
            disconnect(): void { /* as above */ }
            takeRecords(): IntersectionObserverEntry[] {
                return [];
            }
        } as unknown as typeof IntersectionObserver;
    });

    afterEach(() => {
        window.IntersectionObserver = original;
    });

    /** A loader whose pages wait unanswered, after the answers given for its first asks. */
    function loader(...first: Array<() => Promise<void>>): jest.Mock<Promise<void>, []> {
        const load = jest.fn((): Promise<void> => new Promise(() => undefined));
        first.forEach(answer => load.mockImplementationOnce(answer));
        return load;
    }

    async function landed(): Promise<void> {
        for (let i = 0; i < 5; i++) {
            await Promise.resolve();
        }
        await nextTick();
    }

    test("asks again at once when the page that landed leaves the end of the list in view", async () => {
        const loadMore = loader(() => Promise.resolve());
        draw({ hasMore: true, loadMore });
        await nextTick();

        report(true);
        await landed();

        expect(loadMore).toHaveBeenCalledTimes(2);
    });

    // The keyboard reaches the end of the list without scrolling it, so the end is also a button:
    // Load older threads, and Try again while the list's failure strip shows.
    test("ends in a Load older threads button while more wait, Try again while the list's failure shows", async () => {
        const loadMore = loader();
        const w = draw({ hasMore: true, loadMore });

        const more = w.get("[data-testid='threads-more']");
        expect(more.text()).toBe("Load older threads");
        await more.trigger("click");
        expect(loadMore).toHaveBeenCalledTimes(1);
        w.unmount();

        const failed = draw({ hasMore: true, error: offline, loadMore: loader() });
        expect(failed.get("[data-testid='threads-more']").text()).toBe("Try again");
    });

    // A failed page says so in place, with its way to try again; asking again by itself would
    // only fail again while the end stays in view.
    test("asks nothing while the list's failure is shown, and asks once it is gone with the end still in view", async () => {
        const loadMore = loader();
        const w = draw({ hasMore: true, error: offline, loadMore });
        await nextTick();

        report(true);
        await landed();
        expect(loadMore).not.toHaveBeenCalled();

        await w.setProps({ error: null });
        await landed();
        expect(loadMore).toHaveBeenCalledTimes(1);
    });
});
