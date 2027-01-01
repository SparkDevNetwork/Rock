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
// The mentions inbox: where people named the reader, newest first, under day headings. A row is
// one button whose label says the whole row; it draws the author's face, their name, the room's
// name from the sidebar, the time, the text in three lines as the message body draws it less a
// leading mention of the reader, and on a reply "Reply in a thread" in quiet words. A row newer than the last visit is New with
// a dot, until it is opened; the row just opened is marked current. A channel row jumps to the
// message and a reply opens its thread. Paging is "Load older mentions", "Loading" while busy,
// and the list simply ends, with no end line (the clean bar); a failed page and a failed refresh
// each say so in place.
//
// The component these tests are written to, mentionsPanel.partial.obs, in the shared panel host:
//
//   props: rows: MentionRow[] (chat_list_mentions' rows), hasMore, isLoading, isRefreshing,
//          isLoadingOlder: boolean, error: ChatError | null (a refresh's), olderError: ChatError |
//          null (an older page's), newIds: number[] (the messages New for this visit), currentId:
//          number | null (the row just opened), roomTitles, roomKinds, publicRooms (as the threads
//          panel takes them); the reader and the phone flag come from the session
//   emits: jump(messageId: number, channelId: string), openThread(rootId: number, channelId: string,
//          messageId: number), refresh, loadOlder, close
//   marks: mentions-panel (the panel), mention-row (each row, class is-new and is-current),
//          mention-row-open (the row's button, labelled), mention-row-new (a New row's dot),
//          mention-row-thread (the reply tag), mentions-day (each day heading), mentions-more
//          (Load older mentions), mentions-end (an end note, never drawn), mentions-error (a refresh's
//          failure, with Try again), mentions-more-error (an older page's failure), mentions-empty, mentions-refresh,
//          mention-skeleton. The panel host's marks are threadDrawer.spec's.
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import MentionsPanel from "../../../../../src/Communication/Chat/ChatShell/components/mentionsPanel.partial.obs";
import MessageBody from "../../../../../src/Communication/Chat/ChatShell/components/messageBody.partial.obs";
import Icon from "../../../../../src/Communication/Chat/ChatShell/ui/icon.partial.obs";
import ListRow from "../../../../../src/Communication/Chat/ChatShell/ui/listRow.partial.obs";
import { ChatError, MentionRow, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { join } from "path";
import { providedSession } from "../sessionShapes";
import { shellFolder, styleRules } from "../statusStore";

// #region Fixtures

const me = "a0000001-0000-4000-8000-000000000000";
const sam = "a0000004-0000-4000-8000-000000000000";
const channel = "c0000001-0000-4000-8000-000000000000";
const worship = "c0000002-0000-4000-8000-000000000000";

const roomTitles: Record<string, string> = { [channel]: "young-adults", [worship]: "Worship Team" };
const roomKinds: Record<string, "channel" | "person" | "group"> = { [channel]: "channel", [worship]: "channel" };

/** A time today, or yesterday, in local time, as the wire carries it. */
function at(hours: number, minutes: number, daysAgo = 0): string {
    const when = new Date();
    when.setDate(when.getDate() - daysAgo);
    when.setHours(hours, minutes, 0, 0);
    return when.toISOString();
}

const offline: ChatError = { code: "rpc.transport", severity: "failed" };

/** One row of chat_list_mentions, exactly its keys, its message as a history page carries it. */
function row(id: number, extra: { channel_id?: string, parent_id?: number | null, created_at?: string, body?: string, pieces?: Array<Record<string, unknown>> } = {}): MentionRow {
    const parentId = extra.parent_id ?? null;
    const body = extra.body ?? "are you in for Saturday?";
    return {
        channel_id: extra.channel_id ?? channel,
        parent_id: parentId,
        message: {
            id,
            parent_id: parentId,
            quoted_message_id: null,
            quoted: null,
            shown_in_channel: false,
            person_alias_guid: sam,
            sender_nick_name: "Sam",
            sender_last_name: "Ortiz",
            sender_avatar_url: null,
            sender_listed: true,
            message_type: "text",
            body: `<@${me}> ${body}`,
            pieces: extra.pieces ?? [{ type: "mention", text: "@Jordan Ellis", person_alias_guid: me }, { type: "text", text: ` ${body}` }],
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
            created_at: extra.created_at ?? at(9, 12),
            edited_at: null,
            deleted_at: null
        } as unknown as TimelineMessage
    };
}

let wrapper: VueWrapper | null = null;

function draw(given: Record<string, unknown> = {}): VueWrapper {
    // the reader and the phone flag are the session's, which the panel reads for itself
    const { points = false, personAliasGuid = me, isPhone = false, connection = "ok", ...props } = given;
    wrapper = mount(MentionsPanel, {
        props: {
            rows: [row(50)],
            hasMore: false,
            isLoading: false,
            isRefreshing: false,
            isLoadingOlder: false,
            error: null,
            olderError: null,
            newIds: [],
            currentId: null,
            roomTitles,
            roomKinds,
            publicRooms: { [channel]: true, [worship]: false },
            ...props
        },
        global: { provide: providedSession({ points: !!points, isPhone: isPhone as boolean, me: { personAliasGuid: personAliasGuid as string }, connection: connection as "ok" | "offline" | "ourSide" }) },
        attachTo: document.body
    });
    return wrapper;
}

/** Text as a person reads it; some ICU builds put a narrow no-break space before AM and PM. */
function plain(text: string | undefined | null): string {
    return (text ?? "").replace(/\s+/g, " ").trim();
}

function rowsOf(w: VueWrapper): ReturnType<VueWrapper["findAll"]> {
    return w.findAll("[data-testid='mention-row']");
}

function labelOf(w: VueWrapper, index = 0): string {
    return plain(w.findAll("[data-testid='mention-row-open']")[index]?.attributes("aria-label"));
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

// #endregion Fixtures

describe("the header", () => {
    test("titles the panel Mentions, says where they come from, and refreshes", async () => {
        const w = draw();

        expect(w.find("[data-testid='mentions-panel']").exists()).toBe(true);
        expect(w.get("[data-testid='panel-title']").text()).toBe("Mentions");
        expect(w.get("[data-testid='panel-subtitle']").text()).toBe("Where people @mentioned you");

        const refresh = w.get("[data-testid='mentions-refresh']");
        expect(refresh.attributes("aria-label")).toBe("Refresh mentions");
        await refresh.trigger("click");
        expect(w.emitted("refresh")).toHaveLength(1);
    });
});

describe("the rows", () => {
    test("a mention whose message was deleted since is not drawn, nor its day", () => {
        const gone = row(51, { created_at: at(9, 12, 3) });
        Object.assign(gone.message, { body: null, pieces: null, deleted_at: at(10, 0) });
        const w = draw({ rows: [row(50), gone] });

        expect(rowsOf(w)).toHaveLength(1);
        expect(w.text()).not.toContain("This message was deleted.");
        wrapper?.unmount();

        expect(rowsOf(draw({ rows: [gone] }))).toHaveLength(0);
    });

    test("every mention read so far deleted, with older ones waiting, offers those and never says there are none", async () => {
        const gone = row(51);
        Object.assign(gone.message, { body: null, pieces: null, deleted_at: at(10, 0) });
        const w = draw({ rows: [gone], hasMore: true });

        expect(w.find("[data-testid='mentions-empty']").exists()).toBe(false);
        expect(w.find("[data-testid='mentions-more']").exists()).toBe(true);

        await w.setProps({ hasMore: false });
        expect(w.find("[data-testid='mentions-empty']").exists()).toBe(true);
    });

    test("are grouped under Today and Yesterday, newest first", () => {
        const w = draw({ rows: [row(60, { created_at: at(9, 12) }), row(55, { created_at: at(8, 0) }), row(40, { created_at: at(16, 30, 1) })] });

        expect(w.findAll("[data-testid='mentions-day']").map(d => plain(d.text()))).toEqual(["Today", "Yesterday"]);
        expect(rowsOf(w)).toHaveLength(3);
    });

    test("draw the author's face with no @ mark, the name, the room, the time and the text through the message body", () => {
        const w = draw();
        expect(rowsOf(w)).toHaveLength(1);
        const drawn = rowsOf(w)[0];

        expect(drawn.find("[data-testid='avatar']").exists()).toBe(true);
        expect(drawn.findAllComponents(Icon).some(i => i.props("name") === "at")).toBe(false);
        expect(plain(drawn.text())).toContain("Sam Ortiz");
        expect(plain(drawn.text())).toContain("young-adults");
        expect(plain(drawn.text())).toContain("9:12 AM");

        const body = drawn.findComponent(MessageBody);
        expect(body.exists()).toBe(true);
        expect(plain(body.text())).toContain("Are you in for Saturday?");
    });

    // Every row here is where someone named the reader, so a mention of them leading the words
    // says nothing the inbox does not: it is left off, and the words start with a capital.
    test("leave off a leading mention of the reader, starting the words with a capital", () => {
        const w = draw({ rows: [row(60, { pieces: [{ type: "mention", text: "@Jordan Ellis", person_alias_guid: me }, { type: "text", text: ", can you cover the welcome table?" }] })] });

        const body = rowsOf(w)[0].getComponent(MessageBody);
        expect(plain(body.text())).toBe("Can you cover the welcome table?");
        expect(body.find(".chat-mn").exists()).toBe(false);
    });

    test("keep a mention of the reader that is the whole message, or that comes later in the words", () => {
        const w = draw({ rows: [
            row(60, { pieces: [{ type: "mention", text: "@Jordan Ellis", person_alias_guid: me }] }),
            row(50, { pieces: [{ type: "text", text: "Thanks " }, { type: "mention", text: "@Jordan Ellis", person_alias_guid: me }, { type: "text", text: "!" }] })
        ] });

        const [alone, later] = rowsOf(w).map(drawn => drawn.getComponent(MessageBody));
        expect(plain(alone.text())).toBe("@Jordan Ellis");
        expect(alone.find(".chat-mn").exists()).toBe(true);
        expect(plain(later.text())).toBe("Thanks @Jordan Ellis!");
    });

    test("keep a leading mention of someone else", () => {
        const w = draw({ rows: [row(60, { pieces: [{ type: "mention", text: "@Sam Ortiz", person_alias_guid: sam }, { type: "text", text: " and you are on coffee." }] })] });

        expect(plain(rowsOf(w)[0].getComponent(MessageBody).text())).toBe("@Sam Ortiz and you are on coffee.");
    });

    test("tag a reply Reply in a thread, and only a reply", () => {
        const w = draw({ rows: [row(60, { parent_id: 30 }), row(50)] });

        expect(rowsOf(w)).toHaveLength(2);
        const [reply, inChannel] = rowsOf(w);
        expect(plain(reply.get("[data-testid='mention-row-thread']").text())).toBe("Reply in a thread");
        expect(inChannel.find("[data-testid='mention-row-thread']").exists()).toBe(false);
    });

    test("mark New the rows newer than the last visit, with a dot, and the row just opened as current", () => {
        const w = draw({ rows: [row(60), row(50), row(40)], newIds: [60], currentId: 50 });

        expect(rowsOf(w)).toHaveLength(3);
        const [fresh, opened, older] = rowsOf(w);
        expect(fresh.classes()).toContain("is-new");
        expect(fresh.find("[data-testid='mention-row-new']").exists()).toBe(true);
        expect(opened.classes()).toContain("is-current");
        expect(opened.classes()).not.toContain("is-new");
        expect(opened.get("[data-testid='mention-row-open']").attributes("aria-current")).toBe("true");
        expect(older.classes()).not.toContain("is-new");
        expect(older.classes()).not.toContain("is-current");
        expect(older.find("[data-testid='mention-row-new']").exists()).toBe(false);
    });
});

describe("a row's label", () => {
    test("says the whole row, New first, the room named plainly, then Go to message", () => {
        const w = draw({ newIds: [50] });

        expect(labelOf(w)).toBe("New. Sam Ortiz in young-adults, 9:12 AM: @Jordan Ellis are you in for Saturday? Go to message");
    });

    test("says in a thread and Open thread for a reply, and yesterday for yesterday's", () => {
        const w = draw({ rows: [row(60, { parent_id: 30, created_at: at(16, 30, 1), body: "bring the slides." })] });

        expect(labelOf(w)).toBe("Sam Ortiz in young-adults, in a thread, yesterday: @Jordan Ellis bring the slides. Open thread");
    });

    test("names another room by its own title", () => {
        const w = draw({ rows: [row(70, { channel_id: worship })] });

        expect(labelOf(w)).toMatch(/^Sam Ortiz in Worship Team, /);
    });
});

describe("opening a row", () => {
    test("jumps to a channel mention in its own conversation", async () => {
        const w = draw({ rows: [row(70, { channel_id: worship })] });

        await w.get("[data-testid='mention-row-open']").trigger("click");

        expect(w.emitted("jump")).toEqual([[70, worship]]);
        expect(w.emitted("openThread")).toBeUndefined();
    });

    test("opens the thread of a reply at the reply", async () => {
        const w = draw({ rows: [row(60, { parent_id: 30 })] });

        await w.get("[data-testid='mention-row-open']").trigger("click");

        expect(w.emitted("openThread")).toEqual([[30, channel, 60]]);
        expect(w.emitted("jump")).toBeUndefined();
    });
});

describe("paging", () => {
    test("offers Load older mentions while more wait", async () => {
        const w = draw({ hasMore: true });

        const more = w.get("[data-testid='mentions-more']");
        expect(plain(more.text())).toBe("Load older mentions");
        await more.trigger("click");
        expect(w.emitted("loadOlder")).toHaveLength(1);
        expect(w.find("[data-testid='mentions-end']").exists()).toBe(false);
    });

    test("says Loading, busy, while an older page is on its way, and asks nothing more", async () => {
        const w = draw({ hasMore: true, isLoadingOlder: true });

        const more = w.get("[data-testid='mentions-more']");
        expect(plain(more.text())).toBe("Loading");
        expect(more.attributes("aria-busy")).toBe("true");
        await more.trigger("click");
        expect(w.emitted("loadOlder")).toBeUndefined();
    });

    // The clean bar: a list that has no more simply ends, as Members and Threads do.
    test("simply ends, with no end line, once there is no more", () => {
        const w = draw({ hasMore: false });

        expect(w.find("[data-testid='mentions-end']").exists()).toBe(false);
        expect(w.text()).not.toContain("That's every mention");
        expect(w.find("[data-testid='mentions-more']").exists()).toBe(false);
    });

    // Pressed, the row hands focus to the first older mention so the keyboard carries on; asked by
    // scrolling, it leaves focus where the reader has it.
    test("an older page asked from its button gives its first row focus; one asked by scrolling does not", async () => {
        const pressed = draw({ hasMore: true, rows: [row(52), row(51)] });
        (pressed.get("[data-testid='mentions-more']").element as HTMLElement).focus();
        await pressed.setProps({ isLoadingOlder: true });
        await pressed.setProps({ isLoadingOlder: false, rows: [row(52), row(51), row(50)] });
        await nextTick();
        expect(document.activeElement).toBe(pressed.findAll("[data-testid='mention-row-open']")[2].element);
        pressed.unmount();

        const scrolled = draw({ hasMore: true, rows: [row(52), row(51)] });
        const first = scrolled.findAll("[data-testid='mention-row-open']")[0].element as HTMLElement;
        first.focus();
        await scrolled.setProps({ isLoadingOlder: true });
        await scrolled.setProps({ isLoadingOlder: false, rows: [row(52), row(51), row(50)] });
        await nextTick();
        expect(document.activeElement).toBe(first);
    });

    test("an older page that failed for the connection while the state shows says nothing of its own and offers no Try again", () => {
        const w = draw({ hasMore: true, olderError: offline, connection: "ourSide" });

        expect(w.find("[data-testid='mentions-more-error']").exists()).toBe(false);
        expect(plain(w.get("[data-testid='mentions-more']").text())).not.toBe("Try again");
        expect(rowsOf(w)).toHaveLength(1);
    });

    test("says an older page failed while chat is reached, keeping the rows, its button now Try again", async () => {
        const w = draw({ hasMore: true, olderError: offline });

        expect(plain(w.get("[data-testid='mentions-more-error']").text())).toBe("Couldn't load more.");
        expect(rowsOf(w)).toHaveLength(1);
        const more = w.get("[data-testid='mentions-more']");
        expect(plain(more.text())).toBe("Try again");
        await more.trigger("click");
        expect(w.emitted("loadOlder")).toHaveLength(1);
    });
});

describe("loading, empty and failed", () => {
    test("draws skeleton rows while the inbox loads", () => {
        const w = draw({ isLoading: true, rows: [] });

        expect(w.findAll("[data-testid='mention-skeleton']").length).toBeGreaterThan(0);
        expect(rowsOf(w)).toHaveLength(0);
        expect(w.find("[data-testid='mentions-empty']").exists()).toBe(false);
    });

    test("draws an @all chip in a direct message or group as the conversation's, and in a channel as the channel's", () => {
        const group = "c0000004-0000-4000-8000-000000000000";
        const allRow = (id: number, channelId: string): MentionRow => {
            const base = row(id, { channel_id: channelId });
            return { ...base, message: { ...base.message, body: "<@all> hi", pieces: [{ type: "mention", text: "@all", all: true }, { type: "text", text: " hi" }] } as unknown as TimelineMessage };
        };
        const w = draw({ rows: [allRow(60, group), allRow(50, channel)], roomTitles: { ...roomTitles, [group]: "Priya, Ben and you" }, roomKinds: { ...roomKinds, [group]: "group" } });

        const chips = w.findAll("[data-testid='piece-mention']");
        expect(chips.map(chip => chip.attributes("aria-label"))).toEqual(["@all, everyone in this conversation", "@all, everyone in this channel"]);
    });

    test.each([
        [[60, 50], "3 mentions, 2 new"],
        [[], "3 mentions"]
    ])("says how many mentions loaded, and how many of them are new (%j)", async (newIds, said) => {
        const w = draw({ isLoading: true, rows: [] });

        await w.setProps({ isLoading: false, rows: [row(60), row(50), row(40)], newIds });

        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent).toBe(said);
    });

    test("says there are no mentions yet, and how they come", () => {
        const w = draw({ rows: [] });

        const empty = w.get("[data-testid='mentions-empty']");
        expect(plain(empty.text())).toContain("No mentions yet");
        expect(plain(empty.text())).toContain("When someone @mentions you or uses @all, it shows up here so you can jump straight to it.");
        expect(w.find("[data-testid='mentions-end']").exists()).toBe(false);
    });

    test("a refresh that failed for the connection while the state shows keeps the rows and says nothing of its own", () => {
        const w = draw({ error: offline, connection: "offline" });

        expect(w.find("[data-testid='mentions-error']").exists()).toBe(false);
        expect(rowsOf(w)).toHaveLength(1);
    });

    test("a refresh that failed while chat is reached says so in the list's words over the rows it kept, with Try again", async () => {
        const w = draw({ error: offline });

        const strip = w.get("[data-testid='mentions-error']");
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

        expect(plain(w.get("[data-testid='mentions-error']").text())).toContain("Chat is busy. Try again in a minute.");
    });
});

// The inbox waterfalls in when the panel opens with its first page, and again after a refresh,
// one row after another across its day headings; an older page and a live mention are simply there.
describe("the inbox's entrance", () => {
    function entered(w: VueWrapper): { isEntering: boolean, order: string[] } {
        return {
            isEntering: w.get(".chat-panel-body").classes().includes("is-entering"),
            order: w.findAll(".chat-ls-row").map(r => r.classes().includes("chat-enter") ? (r.element as HTMLElement).style.getPropertyValue("--chat-enter-at") : "none")
        };
    }

    test("the first page's rows rise in, in order through every day", async () => {
        const w = draw({ isLoading: true, rows: [] });
        expect(entered(w).isEntering).toBe(false);

        await w.setProps({ isLoading: false, rows: [row(52, { created_at: at(10, 0) }), row(51, { created_at: at(9, 0) }), row(50, { created_at: at(9, 0, 1) })] });
        expect(entered(w)).toEqual({ isEntering: true, order: ["0", "1", "2"] });
    });

    test("an older page does not rise in, and the first page's rows go on rising", async () => {
        const w = draw({ hasMore: true, rows: [row(52), row(51)] });

        await w.setProps({ isLoadingOlder: true });
        await w.setProps({ isLoadingOlder: false, rows: [row(52), row(51), row(50, { created_at: at(9, 0, 1) })] });
        expect(entered(w).isEntering).toBe(true);
        expect(w.findAll(".chat-ls-row").map(r => r.attributes("data-chat-settled") !== undefined)).toEqual([false, false, true]);
    });

    // A refresh asks the inbox again, so it lands as a first page: every row in sight rises again.
    test("a refresh replays the entrance over every row it brings", async () => {
        const w = draw({ rows: [row(52), row(51)] });

        await w.setProps({ isRefreshing: true });
        expect(entered(w).isEntering).toBe(false);
        await w.setProps({ isRefreshing: false, rows: [row(53), row(52), row(51)] });

        expect(entered(w)).toEqual({ isEntering: true, order: ["0", "1", "2"] });
        expect(w.findAll(".chat-ls-row").some(r => r.attributes("data-chat-settled") !== undefined)).toBe(false);
    });
});

// Every mention is drawn on the shared list row: its button is the row's, the row just opened is
// the list's selected one, and the message runs on under the author's line.
describe("the shared list row", () => {
    test("draws each mention on the list row, its button the row's, the one just opened selected", () => {
        const w = draw({ rows: [row(60), row(50)], currentId: 50 });

        const drawn = w.findAllComponents(ListRow);
        expect(drawn).toHaveLength(2);
        expect(w.findAll("[data-testid='mention-row-open']").every(b => b.classes().includes("chat-lrow-hit"))).toBe(true);
        expect(drawn.map(r => r.props("selected"))).toEqual([false, true]);
        expect(drawn[0].findComponent(MessageBody).element.closest(".chat-lrow-detail")).not.toBeNull();
    });
});

// A day heading sits on the clean bar's plain surface, as the panel's other headings do: the rows
// pass under it with no blur and no see-through fill.
describe("a day heading", () => {
    test("stays in view on the panel's plain surface, with no blur", () => {
        const rules = styleRules(join(shellFolder, "components/mentionsPanel.partial.obs"), /^\.chat-ls-day$/).join(";");

        expect(rules).toMatch(/position:\s*sticky/);
        expect(rules).toMatch(/background:\s*var\(--chat-surface\)/);
        expect(rules).not.toMatch(/backdrop-filter/);
        expect(rules).not.toMatch(/color-mix/);
    });
});

test("Activity keeps a leading point to the reader and speaks its amount once", () => {
    const pieces = [{ type: "mention", text: "@Jordan Ellis", person_alias_guid: me, point: 1 }, { type: "text", text: " ++. Thanks!" }];
    const panel = draw({ points: true, rows: [row(2, { pieces })] });
    expect(panel.get(".chat-ls-text .chat-point").text()).toBe("+1");
    expect(labelOf(panel)).toContain("@Jordan Ellis plus one point. Thanks!");
    expect(labelOf(panel)).not.toContain("++");
});
