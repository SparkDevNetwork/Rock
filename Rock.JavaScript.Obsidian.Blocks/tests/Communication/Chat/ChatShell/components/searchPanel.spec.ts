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
// The search panel: the list panel's frame with the field and the From and Date chips over it, and
// the results as the inbox's rows in the answer's order with no day headings, the date carried in
// each row's time. Each state says its own words. Opened from a conversation's header it searches
// that conversation and ends with a way to every conversation; in Activity it is Activity's
// results, under the field the column draws.
import { readFileSync } from "fs";
import { join } from "path";
import { nextTick, reactive } from "vue";
import { mount, VueWrapper } from "@vue/test-utils";
import SearchPanel from "../../../../../src/Communication/Chat/ChatShell/components/searchPanel.partial.obs";
import Icon from "../../../../../src/Communication/Chat/ChatShell/ui/icon.partial.obs";
import { FilesState, SearchState } from "../../../../../src/Communication/Chat/ChatShell/composables/useSearch.partial";
import { AttachmentItem, FileRow, SearchResult, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { harness, settle } from "../attachmentFakes";
import { AttachmentLink, AttachmentViews, attachmentViewsKey, createAttachments } from "../../../../../src/Communication/Chat/ChatShell/composables/useAttachments.partial";
import { providedSession } from "../sessionShapes";

// #region Fixtures

const channel = "c0000001-0000-4000-8000-000000000000";
const hikers = "c0000002-0000-4000-8000-000000000000";
const me = "a0000001-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";

function result(id: number, at: Date, extra: Partial<SearchResult> = {}, message: Partial<TimelineMessage> = {}): SearchResult {
    const text = message.body ?? `Who's in for the hike ${id}?`;
    return {
        channel_id: channel,
        parent_id: null,
        highlights: ["hike"],
        message: {
            id, parent_id: null, quoted_message_id: null, quoted: null, shown_in_channel: false, person_alias_guid: anna,
            sender_nick_name: "Anna", sender_last_name: "Reyes", sender_avatar_url: null, sender_listed: true, message_type: "text",
            body: text, pieces: [{ type: "text", text }], blocks: null, metadata: null, visibility: "visible", visibility_notice: null,
            reactions: [], reply_count: 0, last_reply_at: null, participant_count: 0, created_at: at.toISOString(), edited_at: null,
            ...message
        } as TimelineMessage,
        ...extra
    };
}

function state(extra: Partial<SearchState> = {}): SearchState {
    return {
        query: "hike", ranQuery: "hike", scope: "conversation", channelId: channel, from: null, date: "any",
        rows: [], rooms: {}, hasMore: false, isShortPage: false, cursor: null, isLoading: false, isLoadingMore: false,
        error: null, moreError: null, fieldNote: null, currentId: null,
        subject: "messages",
        files: filesState(),
        ...extra
    };
}

function filesState(extra: Partial<FilesState> = {}): FilesState {
    return {
        query: "", type: "any", rows: [], shownQuery: "", channelId: channel, hasMore: false, cursor: null,
        isLoading: false, isLoadingMore: false, error: null, moreError: null, currentId: null,
        ...extra
    };
}

let wrapper: VueWrapper | null = null;

function draw(search: SearchState, given: Record<string, unknown> = {}): VueWrapper {
    const { connection = "ok", points = false, ...props } = given;
    wrapper = mount(SearchPanel, {
        props: { search, conversationTitle: "young-adults", searchPeople: async () => [], ...props },
        attachTo: document.body,
        global: { provide: providedSession({ points: points as boolean, me: { personAliasGuid: me, name: "Jamie Ellis" }, connection: connection as "ok" | "offline" | "ourSide" }) }
    });
    return wrapper;
}

beforeAll(() => {
    window.ResizeObserver ??= class {
        observe(): void { /* jsdom lays nothing out. */ }
        unobserve(): void { /* As above. */ }
        disconnect(): void { /* As above. */ }
    } as unknown as typeof ResizeObserver;
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

const today = new Date();
const oct3 = new Date(today.getFullYear(), 9, 3, 9, 41);
const lastYear = new Date(today.getFullYear() - 1, 9, 3, 9, 41);

// #endregion Fixtures

describe("the panel's frame", () => {
    test("is titled Search under the conversation's name, and in Activity titled Search too, for what it is, with no line under it", () => {
        const w = draw(state());
        expect(w.get("[data-testid='panel-title']").text()).toBe("Search");
        expect(w.text()).toContain("young-adults");
        wrapper?.unmount();

        const all = draw(state({ scope: "all" }));
        expect(all.get("[data-testid='panel-title']").text()).toBe("Search");
        expect(all.text()).not.toContain("All conversations");
        expect(all.text()).not.toContain("young-adults");
    });

    test("searches only the conversation it was opened in: no scope to choose, and the field names the conversation", () => {
        const w = draw(state());

        expect(w.find("[data-testid='search-scope']").exists()).toBe(false);
        const input = w.get("[data-testid='search-field'] input");
        expect(input.attributes("placeholder")).toBe("Search young-adults");
        expect(input.attributes("aria-label")).toBe("Search young-adults");
    });

    test("in Activity, the column draws the field: the panel keeps its place over the chips, and draws no field of its own", () => {
        const w = mount(SearchPanel, {
            props: { search: state({ scope: "all" }), conversationTitle: "young-adults", searchPeople: async () => [] },
            slots: { field: "<div data-testid='activity-place'></div>" },
            attachTo: document.body,
            global: { provide: providedSession({ me: { personAliasGuid: me, name: "Jamie Ellis" } }) }
        });
        wrapper = w;

        expect(w.find("[data-testid='activity-place']").exists()).toBe(true);
        expect(w.find("[data-testid='search-field']").exists()).toBe(false);
        expect(w.find("[data-testid='search-from']").exists()).toBe(true);
        expect(w.find("[data-testid='search-date']").exists()).toBe(true);
    });

    test("Enter in the field runs the search, and typing only tells the words", async () => {
        const w = draw(state({ query: "", ranQuery: null }));
        const field = w.get("[data-testid='search-field'] input");

        await field.setValue("hike");
        expect(w.emitted("query")?.[0]).toEqual(["hike"]);
        expect(w.emitted("run")).toBeUndefined();

        await field.trigger("keydown", { key: "Enter" });
        expect(w.emitted("run")).toHaveLength(1);
    });

    test("words typed and not yet searched for say that Enter searches, by a press as well, before a search and over another's results", async () => {
        const typed = draw(state({ query: " welcome ", ranQuery: null }));
        const offer = typed.get("[data-testid='search-run']");
        expect(offer.text()).toBe("Press Enter to search for \u201cwelcome\u201d");
        await offer.trigger("click");
        expect(typed.emitted("run")).toHaveLength(1);
        typed.unmount();

        const changed = draw(state({ query: "welcome", rows: [result(1, new Date())] }));
        expect(changed.find("[data-testid='search-run']").exists()).toBe(true);
        expect(changed.findAll("[data-testid='search-row']")).toHaveLength(1);
    });

    test.each([
        ["the words searched for", { query: "hike " }],
        ["one letter, which is no search", { query: "h", ranQuery: null }],
        ["Files, which filters as it is typed", { query: "welcome", subject: "files" as const }]
    ])("offers no Enter for %s", (_name, given) => {
        expect(draw(state(given)).find("[data-testid='search-run']").exists()).toBe(false);
    });

    test("a result draws the point its message gave, as the feed does", () => {
        const pieces = [{ type: "mention", text: "@Ted", person_alias_guid: "ted", point: 1 }, { type: "text", text: "++" }] as TimelineMessage["pieces"];
        const w = draw(state({ rows: [result(1, new Date(), {}, { body: "<@ted>++", pieces })] }), { points: true });

        expect(w.get("[data-testid='search-row'] .chat-mn").attributes("aria-label")).toBe("@Ted plus one point");
    });

    test("says what the field holds under it", () => {
        expect(draw(state({ fieldNote: "Type at least 2 letters." })).get("[data-testid='search-field-note']").text()).toBe("Type at least 2 letters.");
    });

    test("a set From chip shows its person, with its clear as a button of its own beside it", () => {
        const w = draw(state({ from: { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null } }));

        expect(w.get("[data-testid='search-from']").text()).toBe("From: Anna Reyes");
        expect(w.get("[data-testid='search-from']").find("button").exists()).toBe(false);
        expect(w.get("[data-testid='search-from-clear']").attributes("aria-label")).toBe("Clear From");
    });

    test("From opens a popover over the list with You first, and a choice closes it with focus back on the chip", async () => {
        const w = draw(state());
        const chip = w.get("[data-testid='search-from']");

        await chip.trigger("click");
        await flush();

        const popover = document.querySelector<HTMLElement>("[data-testid='popover']");
        expect(popover).not.toBeNull();
        expect(popover?.querySelector("[data-testid='search-from-input']")).not.toBeNull();
        expect(w.find("[data-testid='search-panel'] [data-testid='search-from-input']").exists()).toBe(false);
        expect(chip.attributes("aria-expanded")).toBe("true");
        const first = popover?.querySelector<HTMLElement>("[role='option']");
        expect(first?.textContent).toContain("You");

        // the picker takes a choice on the press, before the field would lose focus
        first?.dispatchEvent(new MouseEvent("mousedown", { bubbles: true, cancelable: true }));
        await flush();

        expect(w.emitted("from")?.[0]?.[0]).toMatchObject({ person_alias_guid: me });
        expect(document.querySelector("[data-testid='popover']")).toBeNull();
        expect(document.activeElement).toBe(chip.element);
    });

    test("opening From puts focus in its Type a name box, as the other chips' inputs take it", async () => {
        const w = draw(state());

        await w.get("[data-testid='search-from']").trigger("click");
        await flush();

        expect(document.activeElement).toBe(document.querySelector("[data-testid='search-from-input']"));
    });

    test("From offers the conversation's people before a name is typed, You first", async () => {
        const w = draw(state(), { fromPeople: [{ person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null }] });

        await w.get("[data-testid='search-from']").trigger("click");
        await flush();

        const names = [...document.querySelectorAll("[data-testid='popover'] [role='option']")].map(option => option.querySelector("b")?.textContent?.trim());
        expect(names).toEqual(["You", "Anna Reyes"]);
    });

    test("From's chip opens a chooser, so it carries Date's down chevron", () => {
        const w = draw(state());

        expect(w.get("[data-testid='search-from'] svg.chat-ic").exists()).toBe(true);
        expect(w.get("[data-testid='search-date'] svg.chat-ic").exists()).toBe(true);
    });

    test("From's You is the reader's own row: their own face and name behind it, named You in the list and on the chip", async () => {
        const w = draw(state());
        await w.get("[data-testid='search-from']").trigger("click");
        await flush();

        const first = document.querySelector<HTMLElement>("[data-testid='popover'] [role='option']");
        expect(first?.querySelector("b")?.textContent?.trim()).toBe("You");
        expect(first?.querySelector("[data-testid='avatar']")?.textContent?.trim()).toBe("JE");

        first?.dispatchEvent(new MouseEvent("mousedown", { bubbles: true, cancelable: true }));
        await flush();
        const chosen = w.emitted("from")?.[0]?.[0] as Record<string, unknown>;
        expect(chosen).toMatchObject({ person_alias_guid: me });
        expect(`${chosen.nick_name ?? ""} ${chosen.last_name ?? ""}`.trim()).toBe("Jamie Ellis");

        wrapper?.unmount();
        expect(draw(state({ from: chosen as never })).get("[data-testid='search-from']").text()).toBe("From: You");
    });

    test("Escape closes From's popover and leaves the panel open", async () => {
        const w = draw(state());
        await w.get("[data-testid='search-from']").trigger("click");
        await flush();

        document.querySelector<HTMLElement>("[data-testid='search-from-input']")?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await flush();

        expect(document.querySelector("[data-testid='popover']")).toBeNull();
        expect(w.emitted("close")).toBeUndefined();
    });
});

/** Lets a popover open or close and the frames after it run. */
async function flush(): Promise<void> {
    for (let i = 0; i < 4; i++) {
        await new Promise(resolve => setTimeout(resolve, 0));
    }
}

describe("the panel's states", () => {
    test("before a search: how searching works", () => {
        const w = draw(state({ query: "", ranQuery: null }));

        expect(w.get("[data-testid='search-empty']").text()).toContain("Search messages");
        expect(w.get("[data-testid='search-empty']").text()).toContain("Every word must appear, unless you put “or” between them. Put a phrase in quotes, or put “-” before a word to leave it out.");
    });

    test("no results: the words searched, and in a conversation a way to search them all", async () => {
        const w = draw(state());

        expect(w.get("[data-testid='search-empty']").text()).toContain("No results for “hike”");
        expect(w.get("[data-testid='search-empty']").text()).toContain("Check the spelling, or try fewer or whole words.");
        await w.get("[data-testid='search-empty'] button").trigger("click");
        expect(w.emitted("widen")).toHaveLength(1);

        wrapper?.unmount();
        expect(draw(state({ scope: "all" })).find("[data-testid='search-empty'] button").exists()).toBe(false);
    });

    test("a short page with nothing found yet says so, and offers older messages", () => {
        const w = draw(state({ hasMore: true, isShortPage: true, cursor: "k1.9" }));

        expect(w.get("[data-testid='search-empty']").text()).toContain("Nothing in recent messages yet");
        expect(w.get("[data-testid='search-empty'] button").text()).toBe("Search older messages");
    });

    test("a failure says it over the list in the search's own words", () => {
        const w = draw(state({ error: { code: "rpc.transport", severity: "failed" } }));

        expect(w.get("[data-testid='search-error']").text()).toContain("Couldn't search right now.");
        expect(w.get("[data-testid='search-error']").text()).not.toContain("offline");
        // a search that failed found nothing out, so it never says nothing matched
        expect(w.find("[data-testid='search-empty']").exists()).toBe(false);
    });

    test("a search that failed for the connection while the state shows says nothing of its own and offers no Try again", () => {
        const w = draw(state({ error: { code: "rpc.timeout", severity: "failed" } }), { connection: "ourSide" });

        expect(w.find("[data-testid='search-error']").exists()).toBe(false);
        expect(w.findAll("button").some(b => b.text() === "Try again")).toBe(false);
    });
});

describe("the results", () => {
    test("a message deleted since it was found is not drawn, and with no other the panel says there are none", async () => {
        const gone = { body: null, pieces: null, deleted_at: today.toISOString() };
        const found = reactive(state({ rows: [result(1, today), result(2, today)] })) as SearchState;
        const w = draw(found);
        expect(w.findAll("[data-testid='search-row']")).toHaveLength(2);

        Object.assign(found.rows[1].message, gone);
        await nextTick();
        expect(w.findAll("[data-testid='search-row']")).toHaveLength(1);
        expect(w.text()).not.toContain("This message was deleted.");

        Object.assign(found.rows[0].message, gone);
        await nextTick();
        expect(w.text()).toContain("No results for “hike”");
    });

    test("every result read so far deleted, with more waiting, offers those and never says there are none", async () => {
        const gone = result(1, today);
        Object.assign(gone.message, { body: null, pieces: null, deleted_at: today.toISOString() });
        const w = draw(state({ rows: [gone], hasMore: true, cursor: "k1.1" }));

        expect(w.find("[data-testid='search-empty']").exists()).toBe(false);
        expect(w.get("[data-testid='search-more']").text()).toContain("Load more results");
    });

    test("are drawn in the answer's order with no day headings, the date in each row's time", () => {
        const w = draw(state({ rows: [result(3, today), result(9, lastYear), result(5, oct3)] }));

        expect(w.findAll("[data-testid='search-row-open']").map(r => r.attributes("data-message-id"))).toEqual(["3", "9", "5"]);
        expect(w.find("h3").exists()).toBe(false);
        const times = w.findAll("[data-testid='search-row'] time").map(t => t.text());
        expect(times[1]).toBe(`Oct 3, ${today.getFullYear() - 1}`);
        expect(times[2]).toBe(today.getMonth() === 9 && today.getDate() === 3 ? times[2] : "Oct 3");
        expect(times[0]).toMatch(/^\d{1,2}:\d{2}\s?[AP]M$/);
    });

    test("Activity search speaks the name in the chip and leaves hidden messages at their notice", () => {
        const message: Partial<TimelineMessage> = {
            body: `Morning hike <@${me}>`,
            pieces: [{ type: "text", text: "Morning hike " }, { type: "mention", text: "@Jamie Ellis", person_alias_guid: me }]
        };
        const rows = [
            result(3, today, {}, message),
            result(2, today, { parent_id: 1 }, { ...message, visibility: "hidden", visibility_notice: "Message hidden." })
        ];
        const w = draw(state({ scope: "all", rows }));
        const [shown, hidden] = w.findAll("[data-testid='search-row-open']").map(row => row.attributes("aria-label"));

        expect(w.get("[data-testid='search-row']").text()).toContain("Jamie Ellis");
        expect(shown).toContain("Morning hike @Jamie Ellis. Go to message");
        expect(shown).not.toContain(me);
        expect(hidden).toContain("Message hidden. Open thread");
        expect(hidden).not.toContain("Jamie Ellis");
        expect(hidden).not.toContain(me);
    });

    test("name the room on All only, from the answer's rooms", () => {
        const rows = [result(3, today, { channel_id: hikers })];
        const rooms = { [hikers]: { channel_id: hikers, room_kind: "channel" as const, channel_type: "shared", is_public: true, title: "Hikers", people: [], icon_url: null as string | null } };

        expect(draw(state({ rows, rooms })).find("[data-testid='search-row-room']").exists()).toBe(false);
        wrapper?.unmount();
        const room = draw(state({ scope: "all", rows, rooms }));
        expect(room.get("[data-testid='channel-mark-letter']").text()).toBe("H");
        expect(room.get("[data-testid='search-row-room']").text()).toBe("Hikers");
        room.unmount();
        rooms[hikers] = { ...rooms[hikers], icon_url: "/hikers.jpg" };
        expect(draw(state({ scope: "all", rows, rooms })).get("[data-testid='channel-mark-image']").attributes("src")).toBe("/hikers.jpg");
    });

    test("mark the matched words, in the reader's own message too", () => {
        const w = draw(state({ rows: [result(3, today, {}, { person_alias_guid: me })] }));

        expect(w.findAll("mark.chat-hl").map(m => m.text())).toEqual(["hike"]);
    });

    test("say a reply is in a thread, and mark the row opened", () => {
        const w = draw(state({ rows: [result(3, today, { parent_id: 1 })], currentId: 3 }));

        expect(w.get("[data-testid='search-row-thread']").text()).toBe("Reply in a thread");
        expect(w.get("[data-testid='search-row']").classes()).toContain("is-current");
    });

    test("open by a press", async () => {
        const w = draw(state({ rows: [result(3, today)] }));

        await w.get("[data-testid='search-row-open']").trigger("click");

        expect(w.emitted("open")?.[0]).toEqual([3]);
    });

    test("in a conversation, end with every result said and a way to search them all with the same words", async () => {
        const w = draw(state({ rows: [result(3, today)] }));

        expect(w.get("[data-testid='search-end']").text()).toBe("That's every result in young-adults");
        const widen = w.get("[data-testid='search-widen']");
        expect(widen.text()).toBe("Search all conversations");
        await widen.trigger("click");
        expect(w.emitted("widen")).toHaveLength(1);

        wrapper?.unmount();
        const more = draw(state({ rows: [result(3, today)], hasMore: true, cursor: "k1.3" }));
        expect(more.find("[data-testid='search-widen']").exists()).toBe(false);
    });

    test("in Activity, end with every result said and nowhere wider to go", () => {
        const w = draw(state({ scope: "all", rows: [result(3, today)] }));

        expect(w.get("[data-testid='search-end']").text()).toBe("That's every result");
        expect(w.find("[data-testid='search-widen']").exists()).toBe(false);
    });

    test("page with Load more results, a short page with Search older messages", () => {
        expect(draw(state({ rows: [result(3, today)], hasMore: true, cursor: "k1.3" })).get("[data-testid='search-more']").text()).toContain("Load more results");
        wrapper?.unmount();
        expect(draw(state({ rows: [result(3, today)], hasMore: true, isShortPage: true, cursor: "k1.3" })).get("[data-testid='search-more']").text()).toContain("Search older messages");
    });
});

describe("what the panel says aloud", () => {
    test.each([
        [{ rows: [result(3, today), result(2, today)], hasMore: true }, "2 results, more below"],
        [{ rows: [result(3, today)], hasMore: false }, "1 result"],
        [{ rows: [], hasMore: false }, "No results"]
    ])("says what a search found once it lands (%#)", async (found, said) => {
        const w = draw(state({ isLoading: true }));

        await w.setProps({ search: state({ isLoading: false, ...found }) });

        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent).toBe(said);
    });
});

describe("in the production runtime the block ships with", () => {
    test("redraws its rows, field and chips once each through searches run again and again", async () => {
        // The built block runs Vue's production runtime, which keeps no element for a comment it
        // patches in place, so a comment in a slot breaks the next redraw there and not here.
        const previousEnvironment = process.env.NODE_ENV;
        process.env.NODE_ENV = "production";
        let production!: { mount: typeof mount, panel: typeof SearchPanel, session: typeof providedSession };
        jest.isolateModules(() => {
            production = {
                mount: jest.requireActual("@vue/test-utils").mount,
                panel: jest.requireActual("../../../../../src/Communication/Chat/ChatShell/components/searchPanel.partial.obs").default,
                session: jest.requireActual("../sessionShapes").providedSession
            };
        });
        process.env.NODE_ENV = previousEnvironment;

        // The production runtime logs a render that threw rather than rethrowing it.
        const logged = jest.spyOn(console, "error");
        const w = production.mount(production.panel, {
            props: { search: state({ isLoading: true }), conversationTitle: "young-adults", searchPeople: async () => [] },
            attachTo: document.body,
            global: { provide: production.session({ me: { personAliasGuid: me } }) }
        });
        wrapper = w;

        for (let run = 0; run < 3; run++) {
            await w.setProps({ search: state({ rows: [result(3, today), result(2, oct3, { parent_id: 1 })], hasMore: true, date: "week", from: { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null } }) });
            await w.setProps({ search: state({ rows: [], fieldNote: "Type at least 2 letters." }) });
            await w.setProps({ search: state({ isLoading: true, scope: "all" }) });
        }
        await w.setProps({ search: state({ rows: [result(3, today)] }) });

        const loggedErrors = logged.mock.calls.length;
        logged.mockRestore();
        expect(loggedErrors).toBe(0);
        expect(document.querySelectorAll("[data-testid='search-row']")).toHaveLength(1);
        expect(document.querySelectorAll("[data-testid='search-field'] input")).toHaveLength(1);
        expect(document.querySelectorAll("[data-testid='search-from']")).toHaveLength(1);
        expect(document.querySelectorAll("[data-testid='search-date']")).toHaveLength(1);
    });
});

// #region Files

// Files, the other side of a conversation's Search: Activity's switch under the field, the field
// reading "Search file names", the chips From, Date and Type, and each file a list row as Search's
// and Pinned's are: the file chip's tile or the photo, the name with the words marked, the date at
// the end, and "4.2 MB · Anna Reyes" under it. A press lands on the message, a photo's lead opens
// the viewer, and Download takes the date's place on hover and focus, as Pinned's Unpin does, and is
// always there on a phone, where the date joins the line under the name.

const preview = "data:image/webp;base64,UklGRg==";

function fileRow(id: string, at: Date, extra: Partial<FileRow> = {}): FileRow {
    return {
        id, message_id: 40, parent_id: null, key: `t/${channel}/${id}`, kind: "file", name: "Easter stage plot.pdf", size: 4_404_019,
        type: "application/pdf", width: null, height: null, preview: null,
        sender: { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null },
        sent_at: at.toISOString(),
        ...extra
    } as FileRow;
}

const photoRow = (id: string, at: Date): FileRow => fileRow(id, at, { kind: "image", name: "IMG_2231.jpg", size: 2_202_010, type: "image/jpeg", width: 1600, height: 1200, preview });

/**
 * The session's links, each file signed as the chat signs one; a file named unavailable answered
 * as the signer answers a file it cannot sign.
 */
function views(unavailable: string[] = [], h = harness()): AttachmentViews {
    const linkOf = (item: AttachmentItem): AttachmentLink => unavailable.includes(item.id)
        ? { url: null, downloadUrl: null, isUnavailable: true }
        : { url: `https://files.example/${item.id}`, downloadUrl: `https://files.example/${item.id}?download`, isUnavailable: false };
    const { links } = createAttachments(h.dependencies);
    links.subscribe = () => () => undefined;
    links.linkOf = linkOf;
    links.isFresh = () => true;
    links.fresh = async item => linkOf(item);
    return { localCopyOf: () => null, links };
}

function drawFiles(files: Partial<FilesState>, extra: Partial<SearchState> = {}, given: Record<string, unknown> = {}, isPhone = false, unavailable: string[] = [], h = harness()): VueWrapper {
    const { connection = "ok", ...props } = given;
    wrapper = mount(SearchPanel, {
        props: { search: state({ query: "", ranQuery: null, subject: "files", files: filesState(files), ...extra }), conversationTitle: "young-adults", searchPeople: async () => [], ...props },
        attachTo: document.body,
        global: { provide: { ...providedSession({ isPhone, me: { personAliasGuid: me, name: "Jamie Ellis" }, connection: connection as "ok" | "offline" | "ourSide" }), [attachmentViewsKey as symbol]: views(unavailable, h) } }
    });
    return wrapper;
}

/** Whether an icon of the chat's set is drawn inside an element. */
function hasIcon(w: VueWrapper, inside: { element: Element }, name: string): boolean {
    return w.findAllComponents(Icon).some(icon => icon.props("name") === name && inside.element.contains(icon.element));
}

/** Rests the pointer on an element until its tooltip shows, and gives the tip's words. */
async function tipOn(element: Element): Promise<string> {
    jest.useFakeTimers();
    try {
        element.dispatchEvent(new MouseEvent("mouseenter"));
        jest.advanceTimersByTime(600);
        await nextTick();
        return document.querySelector("[role='tooltip']")?.textContent?.trim() ?? "";
    }
    finally {
        jest.useRealTimers();
    }
}

describe("the switch", () => {
    test("a conversation's Search draws Messages and Files under the field, Messages chosen, and a choice tells the shell", async () => {
        const w = draw(state());

        const options = w.findAll("[data-testid='search-subject']");
        expect(options.map(o => o.text())).toEqual(["Messages", "Files"]);
        expect(options[0].attributes("aria-checked")).toBe("true");
        const field = w.get("[data-testid='search-field']").element;
        expect(field.compareDocumentPosition(options[0].element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(options[0].element.compareDocumentPosition(w.get("[data-testid='search-from']").element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();

        await options[1].trigger("click");
        expect(w.emitted("subject")?.[0]).toEqual(["files"]);
    });

    test("Activity's search across every conversation draws no switch", () => {
        expect(draw(state({ scope: "all" })).find("[data-testid='search-subject']").exists()).toBe(false);
    });

    test("Messages draws no Type chip", () => {
        expect(draw(state()).find("[data-testid='search-type']").exists()).toBe(false);
    });
});

describe("the files list's top", () => {
    test("the field reads Search file names, holds Files' own words, and tells each keystroke with no Enter needed", async () => {
        const w = drawFiles({ query: "plan" }, { query: "hike" });
        const input = w.get("[data-testid='search-field'] input");

        expect(input.attributes("placeholder")).toBe("Search file names");
        expect((input.element as HTMLInputElement).value).toBe("plan");
        await input.setValue("plans");

        expect(w.emitted("fileQuery")?.[0]).toEqual(["plans"]);
        expect(w.emitted("query")).toBeUndefined();
    });

    test("the spoken count follows completed file name searches, including no matches and clearing the field", async () => {
        const rows = [fileRow("plot", today), photoRow("photo", today)];
        const w = drawFiles({ isLoading: true });
        const said = (): string | null | undefined => document.querySelector("[data-testid='announcer-polite']")?.textContent;
        const show = (files: Partial<FilesState>): Promise<void> => w.setProps({ search: state({ subject: "files", files: filesState(files) }) });

        await show({ rows });
        expect(said()).toBe("2 files");
        // A live arrival while typing is not the answer to the search.
        await show({ rows: [...rows, fileRow("new", today)], query: "missing" });
        expect(said()).toBe("2 files");
        await show({ query: "missing", shownQuery: "missing" });
        expect(said()).toBe("No files");
        await show({ query: "plot", shownQuery: "plot", rows: [rows[0]] });
        expect(said()).toBe("1 file");
        await show({ rows });
        expect(said()).toBe("2 files");
    });

    // Each clear goes with its choice, so its chip takes the focus it held.
    test.each(["from", "date", "type"])("clearing %s gives focus to its chip", async name => {
        const w = draw(state({ subject: "files", date: "today", from: { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null }, files: filesState({ type: "file" }) }));
        const clear = w.get<HTMLElement>(`[data-testid='search-${name}-clear']`);
        clear.element.focus();

        await clear.trigger("click");

        expect(w.emitted(name)).toHaveLength(1);
        expect(document.activeElement?.getAttribute("data-testid")).toBe(`search-${name}`);
    });

    test("Enter in the field asks for the name at once", async () => {
        const w = drawFiles({ query: "plan" });

        await w.get("[data-testid='search-field'] input").trigger("keydown", { key: "Enter" });

        expect(w.emitted("run")).toHaveLength(1);
    });

    test("From and Date stand as in Messages, and Type beside them is a menu of Any type, Photos and Other files", async () => {
        const w = drawFiles({});

        expect(w.findAll(".chat-sp-chips [data-testid]").map(c => c.attributes("data-testid")).filter(id => !id?.endsWith("-clear"))).toEqual(["search-from", "search-date", "search-type"]);
        expect(w.get("[data-testid='search-type']").text()).toBe("Type");
        await w.get("[data-testid='search-type']").trigger("click");
        await flush();

        const items = Array.from(document.querySelectorAll<HTMLElement>("[role='menuitemradio'], [role='menuitem']"));
        expect(items.map(i => i.textContent?.trim())).toEqual(["Any type", "Photos", "Other files"]);
        items[1].click();
        await flush();
        expect(w.emitted("type")?.[0]).toEqual(["photo"]);
    });

    test("a set Type shows its choice, with a clear of its own as Date's", async () => {
        const w = drawFiles({ type: "file" });

        expect(w.get("[data-testid='search-type']").text()).toBe("Other files");
        const clear = w.get("[data-testid='search-type-clear']");
        expect(clear.attributes("aria-label")).toBe("Clear Type");
        await clear.trigger("click");
        expect(w.emitted("type")?.[0]).toEqual(["any"]);
    });
});

describe("the files list", () => {
    test("each file is a row: the file chip's tile or the photo, its name with the words marked, its date, and its size and sender under it", () => {
        const w = drawFiles({ rows: [fileRow("f1", oct3, { name: "Easter plan.pdf" }), photoRow("p1", oct3)], shownQuery: "plan" });

        const rows = w.findAll("[data-testid='file-row']");
        expect(rows).toHaveLength(2);
        expect(hasIcon(w, rows[0].get("[data-testid='file-row-tile']"), "file")).toBe(true);
        expect(rows[0].get(".chat-ls-head b").text()).toBe("Easter plan.pdf");
        expect(rows[0].findAll("mark.chat-hl").map(m => m.text())).toEqual(["plan"]);
        expect(rows[0].get("time").text()).toBe(today.getMonth() === 9 && today.getDate() === 3 ? rows[0].get("time").text() : "Oct 3");
        expect(rows[0].get("[data-testid='file-row-foot']").text()).toBe("4.2 MB · Anna Reyes");

        // a photo's lead draws its stored preview first, and the photo over it once signed
        const images = rows[1].findAll("[data-testid='file-row-photo'] img");
        expect(images.map(i => i.attributes("src"))).toEqual([preview, "https://files.example/p1"]);
        expect(rows[1].get("[data-testid='file-row-foot']").text()).toBe("2.1 MB · Anna Reyes");
    });

    test("a photo's thumbnail is fetched only as its row nears the view, its preview filling the square meanwhile", () => {
        const w = drawFiles({ rows: [photoRow("p1", oct3)] });

        const shot = w.get("[data-testid='file-row-photo'] .chat-sp-thumb-shot");
        expect(shot.attributes("loading")).toBe("lazy");
        expect(w.get("[data-testid='file-row-photo'] .chat-sp-thumb-blur").attributes("src")).toBe(preview);
    });

    test("a row is named whole, a long name included, and a press lands on its message", async () => {
        const long = "Fall retreat budget notes and the volunteer roster for every weekend in October.pdf";
        const w = drawFiles({ rows: [fileRow("f1", oct3, { name: long })] });

        const open = w.get("[data-testid='file-row-open']");
        expect(open.attributes("aria-label")).toContain(long);
        expect(open.attributes("aria-label")).toContain("Go to message");
        await open.trigger("click");

        expect(w.emitted("openFile")?.[0]).toEqual(["f1"]);
    });

    test("a photo's lead opens the viewer on the photo, not its message", async () => {
        const w = drawFiles({ rows: [photoRow("p1", oct3)] });

        await w.get("[data-testid='file-row-photo']").trigger("click");
        await nextTick();
        await nextTick();

        expect(document.querySelector("[data-testid='attachment-viewer-image']")?.getAttribute("alt")).toBe("IMG_2231.jpg");
        expect(w.emitted("openFile")).toBeUndefined();
    });

    test("the viewer keeps the photo it shows while the list changes live, and closes when that photo leaves the list", async () => {
        const named = (id: string, name: string): FileRow => fileRow(id, oct3, { kind: "image", name, type: "image/jpeg", width: 1600, height: 1200, preview });
        const shown = (): string | null => document.querySelector("[data-testid='attachment-viewer-image']")?.getAttribute("alt") ?? null;
        const w = drawFiles({ rows: [named("p1", "IMG_2231.jpg"), named("p2", "IMG_2190.jpg")] });
        await w.findAll("[data-testid='file-row-photo']")[1].trigger("click");
        await nextTick();
        await nextTick();
        expect(shown()).toBe("IMG_2190.jpg");
        expect(document.querySelector("[data-testid='attachment-viewer-count']")?.textContent).toBe("2 of 2");

        // a photo sent meanwhile joins the top: the photo shown stays, now the third of three
        await w.setProps({ search: state({ query: "", ranQuery: null, subject: "files", files: filesState({ rows: [named("p0", "IMG_2300.jpg"), named("p1", "IMG_2231.jpg"), named("p2", "IMG_2190.jpg")] }) }) });
        expect(shown()).toBe("IMG_2190.jpg");
        expect(document.querySelector("[data-testid='attachment-viewer-count']")?.textContent).toBe("3 of 3");

        // its message deleted, the photo leaves the list and the viewer closes, never left empty
        await w.setProps({ search: state({ query: "", ranQuery: null, subject: "files", files: filesState({ rows: [named("p0", "IMG_2300.jpg"), named("p1", "IMG_2231.jpg")] }) }) });
        await nextTick();
        expect(document.querySelector("[data-testid='dialog']")).toBeNull();
        expect(shown()).toBeNull();

        // and opening another photo afterwards shows that one
        await w.findAll("[data-testid='file-row-photo']")[0].trigger("click");
        await nextTick();
        await nextTick();
        expect(shown()).toBe("IMG_2300.jpg");
    });

    test("a photo's lead is a named button the keyboard reaches by Left from the row, and Right returns to the row", async () => {
        const w = drawFiles({ rows: [photoRow("p1", oct3)] });

        const photo = w.get("[data-testid='file-row-photo']");
        expect(photo.element.tagName).toBe("BUTTON");
        expect(photo.attributes("aria-label")).toBe("Open photo IMG_2231.jpg");
        expect(photo.element.closest("[aria-hidden='true'], [inert]")).toBeNull();
        const open = w.get("[data-testid='file-row-open']");
        const hint = document.getElementById(open.attributes("aria-describedby") ?? "");
        expect(hint?.textContent).toContain("Left arrow");

        (open.element as HTMLElement).focus();
        await open.trigger("keydown", { key: "ArrowLeft" });
        expect(document.activeElement).toBe(photo.element);

        await photo.trigger("keydown", { key: "ArrowRight" });
        expect(document.activeElement).toBe(open.element);
    });

    test("Download is the file's link under its name in the row's actions, out of the tab order, reached by Right from the row and left by Left", async () => {
        const w = drawFiles({ rows: [fileRow("f1", oct3)] });

        const download = w.get("[data-testid='file-download']");
        expect(download.element.tagName).toBe("A");
        expect(download.attributes("href")).toBe("https://files.example/f1?download");
        expect(download.attributes("aria-label")).toBe("Download Easter stage plot.pdf");
        expect(download.attributes("tabindex")).toBe("-1");
        expect(download.element.closest(".chat-lrow-actions")).not.toBeNull();
        expect(await tipOn(download.element)).toBe("Download");

        const open = w.get("[data-testid='file-row-open']");
        (open.element as HTMLElement).focus();
        await open.trigger("keydown", { key: "ArrowRight" });
        expect(document.activeElement).toBe(download.element);
        await download.trigger("keydown", { key: "ArrowLeft" });
        expect(document.activeElement).toBe(open.element);
    });

    test("a file gone since Files opened shows one notice without following the broken link", async () => {
        const h = harness();
        h.dependencies.fetch = jest.fn(async () => ({ ok: false, status: 400 } as Response));
        const w = drawFiles({ rows: [fileRow("f1", oct3)] }, {}, {}, false, [], h);
        const link = w.get("[data-testid='file-download']").element as HTMLAnchorElement;
        const clicks: boolean[] = [];
        const record = (event: Event): void => {
            clicks.push(event.defaultPrevented);
            event.preventDefault();
        };
        document.addEventListener("click", record);
        try {
            link.click();
            await settle();
            expect(clicks).toEqual([true]);
            expect(h.dependencies.fetch).toHaveBeenCalledWith(link.href, expect.objectContaining({ method: "HEAD" }));
            expect(h.dependencies.onDownloadFailed).toHaveBeenCalledTimes(1);
        }
        finally {
            document.removeEventListener("click", record);
        }
    });

    test("while chat cannot reach its server, Download waits: it cannot be pressed, and the state says why", async () => {
        const w = drawFiles({ rows: [fileRow("f1", oct3)] }, {}, { connection: "offline" });

        // a button, so it keeps its role and name and is read as dimmed, where a link with no address has neither
        const download = w.get("[data-testid='file-download']");
        expect(download.element.tagName).toBe("BUTTON");
        expect(download.attributes("aria-label")).toBe("Download Easter stage plot.pdf");
        expect(download.attributes("aria-disabled")).toBe("true");
        expect(download.attributes("href")).toBeUndefined();
        expect(await tipOn(download.element)).toBe("Download");
    });

    test("while chat cannot reach its server, a press on Download does nothing and asks for no notice of its own", async () => {
        const w = drawFiles({ rows: [fileRow("f1", oct3)] }, {}, { connection: "offline" }, true);

        await w.get("[data-testid='file-download']").trigger("click");

        expect(w.emitted("offlineDownload")).toBeUndefined();
        expect(w.emitted("viewFile")).toBeUndefined();
    });

    // The icon button owns the hit area under a finger (44px around its middle); Download keeps its
    // drawn 30px and only clears the row's text from that hit area.
    test("on a phone, Download takes its 44px hit area from the icon button, its drawn size kept and the row's text clear of it", async () => {
        const w = drawFiles({ rows: [fileRow("f1", oct3)] }, {}, {}, true);

        expect(w.get("[data-testid='file-download']").classes()).toContain("chat-icon-btn");
        const fingerHit = styleRule("ui/iconButton.partial.obs", ".chat-icon-btn::before");
        expect(fingerHit["min-width"]).toBe("44px");
        expect(fingerHit["min-height"]).toBe("44px");
        expect(styleRule("components/searchPanel.partial.obs", ".chat-sp-file.is-phone .chat-sp-file-get::before")).toEqual({});
        expect(styleRule("components/searchPanel.partial.obs", ".chat-sp-file-get")["--chat-icon-btn-s"]).toBe("30px");
        expect(styleRule("components/searchPanel.partial.obs", ".chat-sp-file.is-phone .chat-ls-text")["padding-right"]).toBe("37px");
    });

    test("a file the platform cannot sign reads Unavailable as its message's card does, with no Download", async () => {
        const w = drawFiles({ rows: [fileRow("f1", oct3), fileRow("f2", oct3, { name: "Gone.pdf" })] }, {}, {}, false, ["f2"]);

        const rows = w.findAll("[data-testid='file-row']");
        expect(rows[1].get("[data-testid='file-row-foot']").text()).toBe("Unavailable · Anna Reyes");
        expect(rows[1].find("[data-testid='file-download']").exists()).toBe(false);
        const open = rows[1].get("[data-testid='file-row-open']");
        expect(open.attributes("aria-label")).toContain("Gone.pdf, Unavailable, Anna Reyes");
        expect(open.attributes("aria-label")).not.toContain("MB");

        // Right finds nothing past the row, and the file beside it is as it was
        (open.element as HTMLElement).focus();
        await open.trigger("keydown", { key: "ArrowRight" });
        expect(document.activeElement).toBe(open.element);
        expect(rows[0].get("[data-testid='file-row-foot']").text()).toBe("4.2 MB · Anna Reyes");
        expect(rows[0].find("[data-testid='file-download']").exists()).toBe(true);
    });

    test("on a phone, Download is always drawn and the date joins the line under the name", () => {
        const w = drawFiles({ rows: [fileRow("f1", oct3)] }, {}, {}, true);

        const row = w.get("[data-testid='file-row']");
        expect(row.classes()).toContain("is-phone");
        expect(row.find("[data-testid='file-download']").exists()).toBe(true);
        expect(row.find(".chat-lrow-meta").exists()).toBe(false);
        const day = today.getMonth() === 9 && today.getDate() === 3 ? "" : "Oct 3";
        expect(row.get("[data-testid='file-row-foot']").text()).toBe(day ? `4.2 MB · Anna Reyes · ${day}` : row.get("[data-testid='file-row-foot']").text());
    });

    test("ends with every file said for the conversation, and nowhere wider to go", () => {
        const w = drawFiles({ rows: [fileRow("f1", oct3)] });

        expect(w.get("[data-testid='search-end']").text()).toBe("That's every file in young-adults");
        expect(w.find("[data-testid='search-widen']").exists()).toBe(false);
    });

    test("pages with Load more files", async () => {
        const w = drawFiles({ rows: [fileRow("f1", oct3)], hasMore: true, cursor: 40 });

        const more = w.get("[data-testid='search-more']");
        expect(more.text()).toContain("Load more files");
        await more.trigger("click");
        expect(w.emitted("loadMore")).toHaveLength(1);
        expect(w.find("[data-testid='search-end']").exists()).toBe(false);
    });
});

describe("the files list's states", () => {
    test("loading: Search's three skeleton rows", () => {
        const w = drawFiles({ isLoading: true });

        expect(w.findAll("[data-testid='search-skeleton']")).toHaveLength(3);
    });

    test("a conversation with no files says so, with the file's mark", () => {
        const w = drawFiles({ rows: [] });

        const empty = w.get("[data-testid='search-empty']");
        expect(empty.get(".chat-empty-title").text()).toBe("No files in young-adults yet");
        expect(empty.get(".chat-empty-text").text()).toBe("Photos and files shared here are listed for everyone in the conversation.");
        expect(hasIcon(w, empty.get(".chat-empty-tile"), "file")).toBe(true);
        expect(empty.find("button").exists()).toBe(false);
    });

    test("no file named so: the words, and another word to try, or a filter to clear while a chip is set", () => {
        const w = drawFiles({ rows: [], query: "budget 2027", shownQuery: "budget 2027" });

        expect(w.get("[data-testid='search-empty'] .chat-empty-title").text()).toBe("No files named “budget 2027”");
        expect(w.get("[data-testid='search-empty'] .chat-empty-text").text()).toBe("Try another word from the file's name.");

        wrapper?.unmount();
        const typed = drawFiles({ rows: [], query: "budget 2027", shownQuery: "budget 2027", type: "photo" });
        expect(typed.get("[data-testid='search-empty'] .chat-empty-text").text()).toBe("Try another word from the file's name, or clear a filter.");

        wrapper?.unmount();
        const dated = drawFiles({ rows: [], query: "budget 2027", shownQuery: "budget 2027" }, { date: "week" });
        expect(dated.get("[data-testid='search-empty'] .chat-empty-text").text()).toBe("Try another word from the file's name, or clear a filter.");
    });

    test("files that failed for the connection while the state shows say quietly they will load then", () => {
        const w = drawFiles({ error: { code: "rpc.transport", severity: "failed" } }, {}, { connection: "offline" });

        expect(w.get("[data-testid='search-waiting']").text()).toBe("This will load when chat is back online.");
        expect(w.find("[data-testid='search-error']").exists()).toBe(false);
    });

    test("a failure says it over the list, with Try again", async () => {
        const w = drawFiles({ error: { code: "rpc.transport", severity: "failed" } });

        const failure = w.get("[data-testid='search-error']");
        expect(failure.text()).toContain("Couldn't load files.");
        expect(failure.text()).not.toContain("offline");
        await failure.get("button").trigger("click");
        expect(w.emitted("refresh")).toHaveLength(1);
    });

    test("says how many files it lists once they land", async () => {
        const w = drawFiles({ isLoading: true });

        await w.setProps({ search: state({ subject: "files", files: filesState({ rows: [fileRow("f1", oct3), fileRow("f2", oct3)], hasMore: true }) }) });

        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent).toBe("2 files, more below");
    });
});

// #endregion Files

/** The declarations a component's styles give a selector, comments left out. */
function styleRule(file: string, selector: string): Record<string, string> {
    const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell", file), "utf8");
    const style = source.slice(source.indexOf("<style"), source.indexOf("</style>")).replace(/\/\*[\s\S]*?\*\//g, "");
    const declarations: Record<string, string> = {};
    for (const match of style.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
        if (match[1].split(",").some(part => part.trim() === selector)) {
            for (const declaration of match[2].split(";")) {
                const colon = declaration.indexOf(":");
                if (colon > 0) {
                    declarations[declaration.slice(0, colon).trim()] = declaration.slice(colon + 1).trim();
                }
            }
        }
    }
    return declarations;
}

test("From shows a failed search and releases Enter before the next answer", async () => {
    const w = draw(state(), { searchPeople: jest.fn().mockRejectedValueOnce(new Error("failed")).mockResolvedValue([{
        person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null
    }]) });
    await w.get("[data-testid='search-from']").trigger("click");
    await flush();
    const input = document.querySelector<HTMLInputElement>("[data-testid='search-from-input']")!;
    jest.useFakeTimers();
    try {
        input.value = "A";
        input.dispatchEvent(new Event("input"));
        await nextTick();
        input.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter" }));
        await jest.runOnlyPendingTimersAsync();
        expect(document.querySelector("[data-testid='search-from-search-retry']")).not.toBeNull();
        input.value = "An";
        input.dispatchEvent(new Event("input"));
        await jest.runOnlyPendingTimersAsync();
        expect(document.querySelector("[data-testid='search-from-option']")?.textContent).toContain("Anna");
        expect(w.emitted("from")).toBeUndefined();
    }
    finally {
        jest.useRealTimers();
    }
});
