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
import { mount, VueWrapper } from "@vue/test-utils";
import SearchPanel from "../../../../../src/Communication/Chat/ChatShell/components/searchPanel.partial.obs";
import { SearchState } from "../../../../../src/Communication/Chat/ChatShell/composables/useSearch.partial";
import { SearchResult, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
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
        ...extra
    };
}

let wrapper: VueWrapper | null = null;

function draw(search: SearchState, props: Record<string, unknown> = {}): VueWrapper {
    wrapper = mount(SearchPanel, {
        props: { search, conversationTitle: "young-adults", searchPeople: async () => [], ...props },
        attachTo: document.body,
        global: { provide: providedSession({ me: { personAliasGuid: me, name: "Jamie Ellis" } }) }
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

    test("a failure says it over the list", () => {
        const w = draw(state({ error: { code: "rpc.transport", severity: "failed" } }));

        expect(w.get("[data-testid='search-error']").text()).toContain("Couldn't search. You're offline.");
    });
});

describe("the results", () => {
    test("are drawn in the answer's order with no day headings, the date in each row's time", () => {
        const w = draw(state({ rows: [result(3, today), result(9, lastYear), result(5, oct3)] }));

        expect(w.findAll("[data-testid='search-row-open']").map(r => r.attributes("data-message-id"))).toEqual(["3", "9", "5"]);
        expect(w.find("h3").exists()).toBe(false);
        const times = w.findAll("[data-testid='search-row'] time").map(t => t.text());
        expect(times[1]).toBe(`Oct 3, ${today.getFullYear() - 1}`);
        expect(times[2]).toBe(today.getMonth() === 9 && today.getDate() === 3 ? times[2] : "Oct 3");
        expect(times[0]).toMatch(/^\d{1,2}:\d{2}\s?[AP]M$/);
    });

    test("name the room on All only, from the answer's rooms", () => {
        const rows = [result(3, today, { channel_id: hikers })];
        const rooms = { [hikers]: { channel_id: hikers, room_kind: "channel" as const, channel_type: "shared", is_public: true, title: "Hikers", people: [], icon_url: null } };

        expect(draw(state({ rows, rooms })).find("[data-testid='search-row-room']").exists()).toBe(false);
        wrapper?.unmount();
        expect(draw(state({ scope: "all", rows, rooms })).get("[data-testid='search-row-room']").text()).toBe("Hikers");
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
