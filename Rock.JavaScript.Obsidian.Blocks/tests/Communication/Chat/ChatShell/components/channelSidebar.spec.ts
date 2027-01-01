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
// The sidebar, mounted: the church at its top, a search over the rooms already loaded, and the
// rooms in three sections, starred first. A channel is one dense line and a direct message carries
// its face, preview and time, whichever section it sits in. A row says what needs the person's attention without
// shouting: a direct message waiting to be read carries a dot, a channel only goes bold unless it
// names them, a muted room's mention badge is the quiet one, and a screen reader hears the same
// facts as a suffix on the row's name. A room's kind, its title and the line under it are the
// platform's, drawn as sent: the platform's own tests hold how it works each of them out.
import { readFileSync } from "fs";
import { join } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import ChannelSidebar from "../../../../../src/Communication/Chat/ChatShell/components/channelSidebar.partial.obs";
import MembersPanel from "../../../../../src/Communication/Chat/ChatShell/components/membersPanel.partial.obs";
import Avatar from "../../../../../src/Communication/Chat/ChatShell/ui/avatar.partial.obs";
import IconButton from "../../../../../src/Communication/Chat/ChatShell/ui/iconButton.partial.obs";
import { avatarHue } from "../../../../../src/Communication/Chat/ChatShell/ui/brand.partial";
import { unveiledAttribute } from "../../../../../src/Communication/Chat/ChatShell/ui/imageReveal.partial";
import { searchPause } from "../../../../../src/Communication/Chat/ChatShell/composables/useLatestSearch.partial";
import { FaceStatus, PersonRow, SidebarRow } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { presenceStatusKey } from "../../../../../src/Communication/Chat/ChatShell/composables/usePresenceStatus.partial";
import { anna, badgesIn, ben, createStatusStore, provideStatus, setsBothRings, shellFolder, StatusStore, styleRules, viewer } from "../statusStore";
import { providedSession } from "../sessionShapes";

// #region Fixtures

/** A sidebar row in the exact shape chat_get_bootstrap answers, read and quiet by default. */
function row(overrides: Partial<SidebarRow> & { channel_id: string }): SidebarRow {
    return {
        name: null,
        icon_url: null,
        channel_type: "shared",
        is_public: false,
        always_shown: false,
        is_member: true,
        is_favorite: false,
        notify_mode: "all",
        is_leader: false,
        can_mention_all: false,
        last_message_id: 10,
        last_message_at: "2026-10-12T09:02:00Z",
        last_message_type: "text",
        last_sender_nick_name: "Marcus",
        last_sender_last_name: "Reed",
        last_sender_avatar_url: null,
        last_sender_listed: true,
        last_message_preview: "Are we doing the extended bridge again?",
        last_message_is_own: false,
        last_message_posted_by_rock: false,
        read_cursor: 10,
        is_unread: false,
        mention_count: 0,
        all_mention_count: 0,
        can_mention: true,
        dm_people: null,
        dm_other_count: null,
        room_kind: "channel",
        title: overrides.name ?? "",
        preview_line: "",
        ...overrides
    };
}

const team = row({ channel_id: "c0000001-0000-4000-8000-000000000000", name: "Worship Team" });
const youth = row({ channel_id: "c0000002-0000-4000-8000-000000000000", name: "Youth Leaders", is_unread: true, mention_count: 2 });
const starred = row({ channel_id: "c0000003-0000-4000-8000-000000000000", name: "Prayer", is_favorite: true });
const muted = row({ channel_id: "c0000004-0000-4000-8000-000000000000", name: "Announcements", notify_mode: "silent", is_unread: true, mention_count: 2 });

// A two-person direct message: the wire names the other person in full and counts them in
// dm_other_count; a group's names are first names. Each carries the kind, title and line the
// platform answers for it.
const dmAnna = row({
    channel_id: "c0000005-0000-4000-8000-000000000000",
    channel_type: "dm",
    dm_people: [{ person_alias_guid: "anna-kim", nick_name: "Anna", last_name: "Kim", avatar_url: null }],
    dm_other_count: 1,
    room_kind: "person",
    title: "Anna Kim",
    preview_line: "Do you have a minute after rehearsal?",
    last_sender_nick_name: "Anna",
    last_sender_last_name: "Kim",
    last_sender_avatar_url: null,
    last_message_preview: "Do you have a minute after rehearsal?",
    is_unread: true
});

const dmGroup = row({
    channel_id: "c0000006-0000-4000-8000-000000000000",
    channel_type: "dm",
    dm_people: [{ person_alias_guid: "anna", nick_name: "Anna", last_name: null, avatar_url: null }, { person_alias_guid: "marcus", nick_name: "Marcus", last_name: null, avatar_url: null }],
    dm_other_count: 2,
    room_kind: "group",
    title: "Anna and Marcus",
    preview_line: "Marcus: Are we doing the extended bridge again?"
});

// Six others, of whom the wire names the first four.
const dmBig = row({
    channel_id: "c0000007-0000-4000-8000-000000000000",
    channel_type: "dm",
    dm_people: [{ person_alias_guid: "anna", nick_name: "Anna", last_name: null, avatar_url: null }, { person_alias_guid: "ben", nick_name: "Ben", last_name: null, avatar_url: null }, { person_alias_guid: "cara", nick_name: "Cara", last_name: null, avatar_url: null }, { person_alias_guid: "dee", nick_name: "Dee", last_name: null, avatar_url: null }],
    dm_other_count: 6,
    room_kind: "group",
    title: "Anna, Ben, Cara, Dee and 2 more",
    preview_line: "Marcus: Are we doing the extended bridge again?"
});

const dmRead = row({
    channel_id: "c0000008-0000-4000-8000-000000000000",
    channel_type: "dm",
    dm_people: [{ person_alias_guid: "priya-shah", nick_name: "Priya", last_name: "Shah", avatar_url: null }],
    dm_other_count: 1,
    room_kind: "person",
    title: "Priya Shah",
    preview_line: "Are we doing the extended bridge again?",
    is_unread: false
});

const allRows = [team, youth, starred, muted, dmAnna, dmGroup, dmBig, dmRead];

// #endregion Fixtures

// #region Helpers

let wrapper: VueWrapper | null = null;

function mountSidebar(given: Record<string, unknown> = {}): VueWrapper {
    // the reader and the phone flag are the session's, which the sidebar reads for itself
    const { personAliasGuid = "", personName = "", personPhotoUrl = null, isPhone = false, connection = "ok", campusNames, ...props } = given;
    wrapper = mount(ChannelSidebar, {
        props: {
            rows: allRows,
            activeChannelId: null,
            isNewMessageShown: true,
            ...props
        },
        global: { provide: providedSession({ campusNames: campusNames as Record<string, string> | undefined, isPhone: isPhone as boolean, me: { personAliasGuid: personAliasGuid as string, name: personName as string, photoUrl: personPhotoUrl as string | null }, connection: connection as "ok" | "offline" | "ourSide" }) },
        attachTo: document.body
    });
    return wrapper;
}

function rowOf(w: VueWrapper, channelId: string): ReturnType<VueWrapper["get"]> {
    return w.get(`[data-testid='channel-row'][data-channel-id='${channelId}']`);
}

function rowIdsIn(w: VueWrapper, section: string): string[] {
    return w.get(`[data-testid='sidebar-section'][data-section='${section}']`)
        .findAll("[data-testid='channel-row']")
        .map(r => r.attributes("data-channel-id") ?? "");
}

function visibleRowIds(w: VueWrapper): string[] {
    return w.findAll("[data-testid='channel-row']").map(r => r.attributes("data-channel-id") ?? "");
}

// #endregion Helpers

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

test("a list left open past midnight gives last night's message its day", async () => {
    jest.useFakeTimers({ now: new Date(2026, 9, 12, 21, 0), doNotFake: ["queueMicrotask", "nextTick"] });
    try {
        const quiet = { ...dmAnna, last_message_at: new Date(2026, 9, 12, 16, 50).toISOString() };
        const w = mountSidebar({ rows: [quiet] });
        const text = (): string => rowOf(w, quiet.channel_id).text().replace(/\s+/g, " ");
        expect(text()).toContain("4:50 PM");

        jest.advanceTimersByTime(3 * 3_600_000);
        await nextTick();

        expect(text()).toContain("Yesterday");
        expect(text()).not.toContain("4:50 PM");
    }
    finally {
        jest.useRealTimers();
    }
});

describe("the sidebar's top", () => {
    // The Activity inbox, Mentions and the Threads the person follows, opens from the head beside
    // New message, and carries the new-mention dot that used to sit in the conversation's header.
    test("offers Activity beside New message, which asks for the inbox", async () => {
        const w = mountSidebar();
        const top = w.get("[data-testid='sidebar-top']");
        const buttons = top.findAll("button").map(b => b.attributes("data-testid"));

        expect(buttons.indexOf("sidebar-activity")).toBe(buttons.indexOf("new-message") - 1);
        const activity = w.get("[data-testid='sidebar-activity']");
        expect(activity.attributes("aria-label")).toBe("Activity");
        expect(activity.attributes("aria-expanded")).toBe("false");
        expect(w.find("[data-testid='sidebar-activity-dot']").exists()).toBe(false);

        await activity.trigger("click");
        expect(w.emitted("activity")).toHaveLength(1);
    });

    test("draws the church-colour dot on Activity while a mention waits, and says so", async () => {
        const w = mountSidebar({ hasMentionDot: true });

        const activity = w.get("[data-testid='sidebar-activity']");
        expect(activity.attributes("aria-label")).toBe("Activity, new mentions");
        const dot = activity.get("[data-testid='sidebar-activity-dot']");
        expect(dot.classes()).not.toContain("is-warning");

        await w.setProps({ isActivityOpen: true });
        expect(activity.attributes("aria-expanded")).toBe("true");
    });

    // The head is drawn in its final shape from the first paint: while chat signs in Activity holds
    // its place, out of reach as New message is, so the search beside it never narrows as it lands.
    test("draws Activity while chat signs in, out of reach, and keeps it in the list's head on a phone", async () => {
        const w = mountSidebar({ isActivityInert: true });
        const activity = w.get("[data-testid='sidebar-top'] [data-testid='sidebar-activity']");
        expect(activity.attributes("inert")).toBeDefined();

        await w.setProps({ isActivityInert: false });
        expect(activity.attributes("inert")).toBeUndefined();
        wrapper?.unmount();

        const phone = mountSidebar({ isPhone: true });
        expect(phone.get("[data-testid='sidebar-top']").find("[data-testid='sidebar-activity']").exists()).toBe(true);
    });

    // The head has no rule of its own until rows scroll under it, so a scrolled list is never cut
    // mid-row against nothing.
    test("rules off the head once the list scrolls under it", async () => {
        const w = mountSidebar();
        const list = w.get(".chat-side-list").element as HTMLElement;
        expect(w.get("[data-testid='sidebar-top']").classes()).not.toContain("is-scrolled");

        list.scrollTop = 40;
        await w.get(".chat-side-list").trigger("scroll");
        expect(w.get("[data-testid='sidebar-top']").classes()).toContain("is-scrolled");

        list.scrollTop = 0;
        await w.get(".chat-side-list").trigger("scroll");
        expect(w.get("[data-testid='sidebar-top']").classes()).not.toContain("is-scrolled");
    });

    // The page above the block already names the church and Rock's rail shows its logo, so the head
    // is one row for finding a conversation and starting one.
    test("draws no church name or mark: the head is the search beside the compose button", () => {
        const w = mountSidebar();
        const top = w.get("[data-testid='sidebar-top']");

        expect(w.find("[data-testid='sidebar-org-name']").exists()).toBe(false);
        expect(w.find("[data-testid='sidebar-org-mark']").exists()).toBe(false);
        expect(top.find("[data-testid='sidebar-search']").exists()).toBe(true);
        expect(top.find("[data-testid='new-message']").exists()).toBe(true);
        expect(w.findAll(".chat-side-search")).toHaveLength(1);
        expect(top.get(".chat-side-search").classes()).toContain("chat-fld");
    });

    test("is not given the church's name at all", () => {
        expect((ChannelSidebar as unknown as { props: Record<string, unknown> }).props).not.toHaveProperty("organizationName");
    });

    test("offers New message as a labelled icon button only with DM Access", async () => {
        const w = mountSidebar();
        const button = w.get("[data-testid='new-message']");

        expect(button.attributes("aria-label")).toBe("New message");
        await button.trigger("click");
        expect(w.emitted("newMessage")).toHaveLength(1);

        await w.setProps({ isNewMessageShown: false });
        expect(w.find("[data-testid='new-message']").exists()).toBe(false);
    });

    // New message is a full view over the conversation, as Browse channels is, so the row of the
    // conversation under it is not the current one while it is open.
    test("takes the current mark from the conversation under it while New message is open, and gives it back", async () => {
        const w = mountSidebar({ activeChannelId: team.channel_id, isNewMessageOpen: true });

        expect(rowOf(w, team.channel_id).attributes("aria-current")).toBeUndefined();
        expect(w.get("[data-testid='new-message']").attributes("aria-pressed")).toBe("true");

        await w.setProps({ isNewMessageOpen: false });
        expect(rowOf(w, team.channel_id).attributes("aria-current")).toBe("true");
        expect(w.get("[data-testid='new-message']").attributes("aria-pressed")).toBe("false");
    });
});

// The conversations are one list to the keyboard: one Tab stop for every row across the sections,
// held by the row last focused and at first by the open conversation's, and the arrows, Home and End
// between the rows. A row opens only on Enter or a click, so moving through the list opens nothing.
// The search, the sections' plus buttons and the foot keep their own stops.
describe("the keyboard", () => {
    /** Every row the list draws, Browse channels included, in the order they are drawn. */
    function listRows(w: VueWrapper): HTMLElement[] {
        return Array.from(w.element.querySelectorAll<HTMLElement>("[data-testid='channel-row'], [data-testid='sidebar-browse']"));
    }

    /** The rows that are a Tab stop. */
    function stops(w: VueWrapper): HTMLElement[] {
        return listRows(w).filter(element => element.tabIndex === 0);
    }

    async function press(element: HTMLElement, key: string): Promise<void> {
        element.dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true }));
        await nextTick();
    }

    beforeAll(() => {
        // jsdom lays nothing out, so the scroll that keeps a row in view is a no-op here
        Element.prototype.scrollIntoView ??= (): void => undefined;
    });

    test("is one Tab stop across every section, the open conversation's row", () => {
        const w = mountSidebar({ activeChannelId: dmAnna.channel_id });

        expect(listRows(w).length).toBe(9);
        expect(stops(w)).toEqual([rowOf(w, dmAnna.channel_id).element]);
    });

    test("is the first row's stop when no conversation is open", () => {
        const w = mountSidebar();

        expect(stops(w)).toEqual([rowOf(w, starred.channel_id).element]);
    });

    test("moves with Down and Up across a section's end, through Browse channels, opening nothing", async () => {
        const w = mountSidebar({ activeChannelId: muted.channel_id });

        await press(rowOf(w, muted.channel_id).element as HTMLElement, "ArrowDown");
        expect(document.activeElement).toBe(w.get("[data-testid='sidebar-browse']").element);

        await press(document.activeElement as HTMLElement, "ArrowDown");
        expect(document.activeElement).toBe(rowOf(w, dmAnna.channel_id).element);

        await press(document.activeElement as HTMLElement, "ArrowUp");
        await press(document.activeElement as HTMLElement, "ArrowUp");
        expect(document.activeElement).toBe(rowOf(w, muted.channel_id).element);

        expect(w.emitted("select")).toBeUndefined();
        expect(w.emitted("browse")).toBeUndefined();
    });

    test("goes to the first and last rows with Home and End", async () => {
        const w = mountSidebar({ activeChannelId: team.channel_id });

        await press(rowOf(w, team.channel_id).element as HTMLElement, "End");
        expect(document.activeElement).toBe(rowOf(w, dmRead.channel_id).element);

        await press(document.activeElement as HTMLElement, "Home");
        expect(document.activeElement).toBe(rowOf(w, starred.channel_id).element);
    });

    test("keeps the stop on the row last focused, until another conversation opens", async () => {
        const w = mountSidebar({ activeChannelId: team.channel_id });

        await press(rowOf(w, team.channel_id).element as HTMLElement, "ArrowDown");
        (document.activeElement as HTMLElement).blur();
        await nextTick();
        expect(stops(w)).toEqual([rowOf(w, youth.channel_id).element]);

        await w.setProps({ activeChannelId: dmGroup.channel_id });
        expect(stops(w)).toEqual([rowOf(w, dmGroup.channel_id).element]);
    });

    test("leaves the search, the sections' plus buttons and the foot their own stops", () => {
        const w = mountSidebar({ activeChannelId: team.channel_id });

        for (const testId of ["sidebar-search", "section-browse", "section-new-message", "sidebar-me"]) {
            const element = w.get(`[data-testid='${testId}']`).element;
            const control = element.matches("input, button") ? element as HTMLElement : element.querySelector<HTMLElement>("input, button")!;
            expect(control.tabIndex).toBe(0);
        }
    });
});

describe("the sections", () => {
    test("are Favorites, Channels and Direct messages, in that order", () => {
        const w = mountSidebar();

        const sections = w.findAll("[data-testid='sidebar-section']");
        expect(sections.map(s => s.attributes("data-section"))).toEqual(["favorites", "channels", "dms"]);
        expect(sections.map(s => s.get("[data-testid='section-heading']").text())).toEqual(["Favorites", "Channels", "Direct messages"]);
    });

    test("place a starred room under Favorites only, and the rest by kind", () => {
        const w = mountSidebar();

        expect(rowIdsIn(w, "favorites")).toEqual([starred.channel_id]);
        expect(rowIdsIn(w, "channels")).toEqual([team.channel_id, youth.channel_id, muted.channel_id]);
        expect(rowIdsIn(w, "dms")).toEqual([dmAnna.channel_id, dmGroup.channel_id, dmBig.channel_id, dmRead.channel_id]);
    });

    test("leave out Favorites when nothing is a favorite", () => {
        const w = mountSidebar({ rows: [team, dmAnna] });

        expect(w.find("[data-testid='sidebar-section'][data-section='favorites']").exists()).toBe(false);
    });

    test("give Direct messages its own New message plus, with DM Access", async () => {
        const w = mountSidebar();
        const plus = w.get("[data-testid='sidebar-section'][data-section='dms'] [data-testid='section-new-message']");

        expect(plus.attributes("aria-label")).toBe("New message");
        await plus.trigger("click");
        expect(w.emitted("newMessage")).toHaveLength(1);

        await w.setProps({ isNewMessageShown: false });
        expect(w.find("[data-testid='section-new-message']").exists()).toBe(false);
    });

    // A heading's plus is drawn 26px. Under a finger the icon button reaches 44px around its
    // middle, and that reach runs a few pixels into the first row under the heading, which comes
    // later and would take them; so on a phone the plus lies over the row, its reach whole and its
    // look and the rows' heights unchanged.
    test("are an icon button's 26px plus whose reach on a phone lies over the row under it", () => {
        const w = mountSidebar({ isPhone: true });

        for (const plus of w.findAll(".chat-sec-btn")) {
            expect(plus.classes()).toContain("chat-icon-btn");
        }
        const sidebar = join(shellFolder, "components/channelSidebar.partial.obs");
        expect(styleRules(sidebar, /^\.chat-sec$/).join(";")).toMatch(/--chat-icon-btn-s:\s*26px/);
        expect(styleRules(sidebar, /^\.is-phone \.chat-sec-btn$/).join(";")).toMatch(/z-index:\s*1/);
    });
});

describe("Find a conversation", () => {
    test("filters the loaded rows by name, in any letter case", async () => {
        const w = mountSidebar();
        const search = w.get("[data-testid='sidebar-search']");

        expect(search.attributes("placeholder")).toBe("Find a conversation");
        expect(search.attributes("aria-label")).toBe("Find a conversation");

        await search.setValue("wor");
        expect(visibleRowIds(w)).toEqual([team.channel_id]);

        // A direct message is found by the name it is drawn under.
        await search.setValue("ANNA");
        expect(visibleRowIds(w)).toEqual([dmAnna.channel_id, dmGroup.channel_id, dmBig.channel_id]);

        await search.setValue("");
        expect(visibleRowIds(w)).toHaveLength(allRows.length);
    });
});

// The one box that finds a conversation finds a person too, by the people search New message uses,
// so a person with no conversation yet is no dead end.
describe("people under the conversations found", () => {
    const alisha: PersonRow = { person_alias_guid: "A0000009-0000-4000-8000-000000000000", nick_name: "Alisha", last_name: "Marble", avatar_url: null, campus_id: "D0000001-0000-4000-8000-000000000000" };
    const annaKim: PersonRow = { person_alias_guid: "ANNA-KIM", nick_name: "Anna", last_name: "Kim", avatar_url: null };
    const annika: PersonRow = { person_alias_guid: "a0000010-0000-4000-8000-000000000000", nick_name: "Annika", last_name: "Holt", avatar_url: null };

    beforeEach(() => jest.useFakeTimers());
    afterEach(() => jest.useRealTimers());

    async function type(w: VueWrapper, text: string): Promise<void> {
        await w.get("[data-testid='sidebar-search']").setValue(text);
    }

    /** The pause passes and the search answers. */
    async function answered(): Promise<void> {
        await jest.advanceTimersByTimeAsync(searchPause);
        await nextTick();
        await nextTick();
    }

    function peopleIn(w: VueWrapper): string[] {
        return w.findAll("[data-testid='person-row']").map(found => found.get("[data-testid='row-name']").text());
    }

    test("stand in a section of their own under the conversations, each with their campus, and a press asks to write to them and clears the box", async () => {
        const search = jest.fn(async () => [annika, alisha]);
        const w = mountSidebar({ searchPeople: search, campusNames: { "d0000001-0000-4000-8000-000000000000": "Downtown Campus" } });
        expect(w.get("[data-testid='sidebar-search']").attributes("aria-label")).toBe("Find a conversation or person");

        await type(w, "ann");
        await answered();

        expect(w.findAll("[data-testid='sidebar-section']").map(section => section.attributes("data-section"))).toEqual(["channels", "dms", "people"]);
        expect(peopleIn(w)).toEqual(["Annika Holt", "Alisha Marble"]);
        expect(w.findAll("[data-testid='person-row']")[1].get("[data-testid='row-preview']").text()).toBe("Downtown Campus");

        await w.findAll("[data-testid='person-row']")[1].trigger("click");
        expect(w.emitted("person")).toEqual([[alisha]]);
        expect(w.emitted("select")).toBeUndefined();
        expect((w.get("[data-testid='sidebar-search']").element as HTMLInputElement).value).toBe("");
        expect(peopleIn(w)).toEqual([]);
    });

    test("typing asks once, after the pause, and an emptied box asks nothing", async () => {
        const search = jest.fn(async () => [alisha]);
        const w = mountSidebar({ searchPeople: search });

        for (const text of ["a", "al", "ali", "alis"]) {
            await type(w, text);
            await jest.advanceTimersByTimeAsync(searchPause - 50);
        }
        expect(search).not.toHaveBeenCalled();
        await answered();
        expect(search.mock.calls).toEqual([["alis"]]);

        await type(w, " ");
        await answered();
        expect(search).toHaveBeenCalledTimes(1);
        expect(peopleIn(w)).toEqual([]);
    });

    test("a person whose conversation is listed is that conversation, found by any name the people search knows them by", async () => {
        const w = mountSidebar({ rows: [team, dmAnna], searchPeople: async () => [annaKim, annika] });

        // Not a word of the row's title.
        await type(w, "annabel");
        await answered();

        expect(visibleRowIds(w)).toEqual([dmAnna.channel_id]);
        expect(peopleIn(w)).toEqual(["Annika Holt"]);
    });

    test("people found for the words before stay only while their names hold the new words", async () => {
        const w = mountSidebar({ rows: [team], searchPeople: async () => [alisha, annika] });
        await type(w, "a");
        await answered();
        expect(peopleIn(w)).toEqual(["Alisha Marble", "Annika Holt"]);

        await type(w, "ali");
        expect(peopleIn(w)).toEqual(["Alisha Marble"]);
    });

    test("says it is searching rather than that nothing matches, then that neither does", async () => {
        const w = mountSidebar({ searchPeople: async () => [] });

        await type(w, "zzzz");
        expect(w.find("[data-testid='sidebar-no-results']").exists()).toBe(false);
        expect(w.get("[data-testid='sidebar-people-busy']").text()).toBe("Searching people\u2026");

        await answered();
        expect(w.find("[data-testid='sidebar-people-busy']").exists()).toBe(false);
        expect(w.get("[data-testid='sidebar-no-results']").text()).toBe("No conversations or people match");
    });

    test("a search that failed says so under the conversations found, and Try again asks at once", async () => {
        const search = jest.fn<Promise<PersonRow[]>, [string]>().mockRejectedValueOnce(new Error("Couldn't search people.")).mockResolvedValue([alisha]);
        const w = mountSidebar({ searchPeople: search });
        await type(w, "wor");
        await answered();

        expect(visibleRowIds(w)).toEqual([team.channel_id]);
        const failure = w.get("[data-testid='sidebar-people-error']");
        expect(failure.text()).toContain("Couldn't search people.");

        await failure.get("button").trigger("click");
        await nextTick();
        await nextTick();
        expect(search.mock.calls).toEqual([["wor"], ["wor"]]);
        expect(peopleIn(w)).toEqual(["Alisha Marble"]);
    });

    test("are found by someone with no conversation yet", async () => {
        const w = mountSidebar({ rows: [], searchPeople: async () => [alisha] });
        expect(w.find("[data-testid='sidebar-empty']").exists()).toBe(true);

        await type(w, "ali");
        await answered();

        expect(w.find("[data-testid='sidebar-empty']").exists()).toBe(false);
        expect(peopleIn(w)).toEqual(["Alisha Marble"]);
    });

    test("are never asked for without DM Access or before chat has signed in, and are once it has", async () => {
        const search = jest.fn(async () => [alisha]);
        const w = mountSidebar({ searchPeople: search, isNewMessageShown: false });
        await type(w, "zzz");
        expect(w.get("[data-testid='sidebar-no-results']").text()).toBe("No conversations match");
        await answered();
        expect(search).not.toHaveBeenCalled();

        await w.setProps({ isNewMessageShown: true, isNewMessageInert: true });
        await answered();
        expect(search).not.toHaveBeenCalled();

        await w.setProps({ isNewMessageInert: false });
        await answered();
        expect(search.mock.calls).toEqual([["zzz"]]);
    });

    test("what was found is spoken once the answer is in, with what Enter opens", async () => {
        const w = mountSidebar({ searchPeople: async () => [alisha] });
        await type(w, "wor");
        await answered();
        await jest.advanceTimersByTimeAsync(1000);

        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent).toBe("1 conversation, 1 person. Enter opens Worship Team.");
    });
});

describe("the search's keys", () => {
    async function searching(words: string, given: Record<string, unknown> = {}): Promise<VueWrapper> {
        const w = mountSidebar(given);
        (w.get("[data-testid='sidebar-search']").element as HTMLElement).focus();
        await w.get("[data-testid='sidebar-search']").setValue(words);
        return w;
    }

    function focusedRoom(): string | null | undefined {
        return document.activeElement?.getAttribute("data-channel-id");
    }

    test("mark the first conversation found, which Enter opens, clearing the box", async () => {
        const w = await searching("anna");
        const field = w.get("[data-testid='sidebar-search']");
        expect(w.findAll(".chat-row.is-marked").map(marked => marked.attributes("data-channel-id"))).toEqual([dmAnna.channel_id]);

        await field.trigger("keydown", { key: "Enter", isComposing: true });
        expect(w.emitted("select")).toBeUndefined();

        await field.trigger("keydown", { key: "Enter" });
        expect(w.emitted("select")).toEqual([[dmAnna.channel_id]]);
        expect((field.element as HTMLInputElement).value).toBe("");
        expect(w.find(".chat-row.is-marked").exists()).toBe(false);
    });

    test("Enter opens nothing where nothing is found, not even Browse channels", async () => {
        const w = await searching("zzz");

        await w.get("[data-testid='sidebar-search']").trigger("keydown", { key: "Enter" });

        expect(w.emitted("select")).toBeUndefined();
        expect(w.emitted("browse")).toBeUndefined();
        expect((w.get("[data-testid='sidebar-search']").element as HTMLInputElement).value).toBe("zzz");
    });

    test("Down goes on from the marked row, Up from the first row back to the box", async () => {
        const w = await searching("anna");
        await w.get("[data-testid='sidebar-search']").trigger("keydown", { key: "ArrowDown" });
        expect(focusedRoom()).toBe(dmGroup.channel_id);
        expect(w.find(".chat-row.is-marked").exists()).toBe(false);

        await rowOf(w, dmGroup.channel_id).trigger("keydown", { key: "ArrowUp" });
        expect(focusedRoom()).toBe(dmAnna.channel_id);
    });

    test("Down reaches the one row found", async () => {
        const w = await searching("priya");

        await w.get("[data-testid='sidebar-search']").trigger("keydown", { key: "ArrowDown" });

        expect(focusedRoom()).toBe(dmRead.channel_id);
        await rowOf(w, dmRead.channel_id).trigger("keydown", { key: "Escape" });
        expect(document.activeElement).toBe(w.get("[data-testid='sidebar-search']").element);
    });

    test("Escape clears the words and is taken; with none it is left to the chat around it", async () => {
        const heard = jest.fn();
        document.body.addEventListener("keydown", heard);
        try {
            const w = await searching("anna");
            const field = w.get("[data-testid='sidebar-search']");

            await field.trigger("keydown", { key: "Escape" });
            expect((field.element as HTMLInputElement).value).toBe("");
            expect(heard).not.toHaveBeenCalled();

            await field.trigger("keydown", { key: "Escape" });
            expect(heard).toHaveBeenCalledTimes(1);
        }
        finally {
            document.body.removeEventListener("keydown", heard);
        }
    });

    test("a group is found by anyone in it, whether or not its title names them", async () => {
        const w = await searching("dee", { rows: [team, { ...dmBig, title: "Anna, Ben, Cara and 3 more" }] });

        expect(visibleRowIds(w)).toEqual([dmBig.channel_id]);
    });
});

describe("a direct message's name", () => {
    test("is the title the platform sent, which names people the faces do not", () => {
        // A person on the Chat Ban List is in the room's title count but not among its names.
        const w = mountSidebar({ rows: [{ ...dmGroup, title: "Anna, Marcus and 1 more" }] });

        expect(rowOf(w, dmGroup.channel_id).get("[data-testid='row-name']").text()).toBe("Anna, Marcus and 1 more");
    });

    test("is the title the platform sent for a named group, not its name field", () => {
        const w = mountSidebar({ rows: [{ ...dmGroup, name: "Chat Direct Message", title: "Anna and Marcus" }] });

        expect(rowOf(w, dmGroup.channel_id).get("[data-testid='row-name']").text()).toBe("Anna and Marcus");
    });

    test("is found by Find a conversation under the title the platform sent", async () => {
        const w = mountSidebar({ rows: [team, { ...dmBig, title: "Setlist crew" }] });

        await w.get("[data-testid='sidebar-search']").setValue("setlist");
        expect(visibleRowIds(w)).toEqual([dmBig.channel_id]);
    });
});

describe("a row's states", () => {
    test("draws the dot only on an unread direct message, never on an unread channel", () => {
        const w = mountSidebar();

        expect(rowOf(w, dmAnna.channel_id).find("[data-testid='row-dot']").exists()).toBe(true);
        expect(rowOf(w, dmRead.channel_id).find("[data-testid='row-dot']").exists()).toBe(false);
        expect(rowOf(w, youth.channel_id).find("[data-testid='row-dot']").exists()).toBe(false);
        expect(rowOf(w, muted.channel_id).find("[data-testid='row-dot']").exists()).toBe(false);
    });

    test("draws the dot on an unread direct message's row beside the channels' Community rows", () => {
        const w = mountSidebar();

        expect(rowOf(w, dmAnna.channel_id).attributes("data-layout")).toBe("conversational");
        expect(rowOf(w, dmAnna.channel_id).find("[data-testid='row-dot']").exists()).toBe(true);
        expect(rowOf(w, youth.channel_id).attributes("data-layout")).toBe("community");
        expect(rowOf(w, youth.channel_id).find("[data-testid='row-dot']").exists()).toBe(false);
    });

    test("marks an unread room, which the style draws bold", () => {
        const w = mountSidebar();

        expect(rowOf(w, youth.channel_id).attributes("data-unread")).toBe("true");
        expect(rowOf(w, team.channel_id).attributes("data-unread")).toBe("false");
    });

    test("shows a channel's mention count in the badge, the quiet one when the room is muted", () => {
        const w = mountSidebar();

        const loud = rowOf(w, youth.channel_id).get("[data-testid='row-mention-badge']");
        expect(loud.text()).toContain("2");
        expect(loud.classes()).toContain("chat-badge");
        expect(loud.classes()).not.toContain("is-muted");
        expect(loud.attributes("aria-hidden")).toBe("true");

        const quiet = rowOf(w, muted.channel_id).get("[data-testid='row-mention-badge']");
        expect(quiet.classes()).toContain("is-muted");

        expect(rowOf(w, team.channel_id).find("[data-testid='row-mention-badge']").exists()).toBe(false);
    });

    test("reads 99+ above 99 mentions", () => {
        const w = mountSidebar({ rows: [{ ...youth, mention_count: 120 }] });

        expect(rowOf(w, youth.channel_id).get("[data-testid='row-mention-badge']").text()).toContain("99+");
    });

    test("marks a muted room and draws its bell-off", () => {
        const w = mountSidebar();

        expect(rowOf(w, muted.channel_id).attributes("data-muted")).toBe("true");
        expect(rowOf(w, muted.channel_id).find("[data-testid='row-muted-icon']").exists()).toBe(true);
        expect(rowOf(w, team.channel_id).attributes("data-muted")).toBe("false");
    });

    test("marks a room holding a mention, so its time is drawn in the brand ink", () => {
        const w = mountSidebar();

        expect(rowOf(w, youth.channel_id).attributes("data-mentioned")).toBe("true");
        expect(rowOf(w, team.channel_id).attributes("data-mentioned")).toBe("false");
    });

    test("marks the open room as current and selects a room on a click", async () => {
        const w = mountSidebar({ activeChannelId: team.channel_id });

        expect(rowOf(w, team.channel_id).attributes("aria-current")).toBeTruthy();
        expect(rowOf(w, youth.channel_id).attributes("aria-current")).toBeUndefined();

        await rowOf(w, youth.channel_id).trigger("click");
        expect(w.emitted("select")).toEqual([[youth.channel_id]]);
    });

    test("washes no row that arrives, nor the rows a fresh sidebar puts in a new order", async () => {
        const w = mountSidebar({ rows: [team, youth, dmAnna] });
        expect(w.findAll(".is-flash")).toHaveLength(0);

        // A reread sidebar puts Youth above Team, by its newer message, and Prayer arrives.
        await w.setProps({ rows: [youth, team, dmAnna, starred] });
        await nextTick();

        expect(rowOf(w, starred.channel_id).classes()).not.toContain("is-flash");
        expect(rowOf(w, youth.channel_id).classes()).not.toContain("is-flash");
        expect(rowOf(w, team.channel_id).classes()).not.toContain("is-flash");
        expect(rowOf(w, dmAnna.channel_id).classes()).not.toContain("is-flash");
    });

    test("washes nothing when a room leaves, though every row below it climbs a place", async () => {
        const w = mountSidebar({ rows: [team, youth, starred] });

        await w.setProps({ rows: [youth, starred] });
        await nextTick();

        expect(w.findAll(".is-flash")).toHaveLength(0);
    });

    test("washes nothing when the top room is unstarred, though every room it drops past climbs a place", async () => {
        const prayer = { ...starred, is_favorite: false };
        const w = mountSidebar({ rows: [{ ...team, is_favorite: true }, youth, prayer] });

        await w.setProps({ rows: [youth, team, prayer] });
        await nextTick();

        expect(w.findAll(".is-flash")).toHaveLength(0);
    });

    test("a group that gains a person keeps its row, its title and faces changing in place with no flash", async () => {
        const w = mountSidebar({ rows: [team, dmGroup] });
        const before = rowOf(w, dmGroup.channel_id).element;

        const dee = { person_alias_guid: "dee", nick_name: "Dee", last_name: null, avatar_url: null };
        await w.setProps({ rows: [team, { ...dmGroup, dm_people: [...(dmGroup.dm_people ?? []), dee], dm_other_count: 3, title: "Anna, Dee and Marcus" }] });
        await nextTick();

        expect(rowOf(w, dmGroup.channel_id).element).toBe(before);
        expect(rowOf(w, dmGroup.channel_id).get("[data-testid='row-name']").text()).toBe("Anna, Dee and Marcus");
        expect(w.findAll(".is-flash")).toHaveLength(0);
    });

    test("a group that loses a person becomes a two-person row in place, the person's face for the group's", async () => {
        const w = mountSidebar({ rows: [team, dmGroup] });
        const before = rowOf(w, dmGroup.channel_id).element;

        await w.setProps({ rows: [team, { ...dmGroup, dm_people: [dmGroup.dm_people![1]], dm_other_count: 1, room_kind: "person", title: "Marcus Reed" }] });
        await nextTick();

        expect(rowOf(w, dmGroup.channel_id).element).toBe(before);
        expect(rowOf(w, dmGroup.channel_id).get("[data-testid='row-name']").text()).toBe("Marcus Reed");
        expect(w.findAll(".is-flash")).toHaveLength(0);
    });

    test("washes not even the room the person stars, which moves up into Favorites keeping its element", async () => {
        const prayer = { ...starred, is_favorite: false };
        const w = mountSidebar({ rows: [team, youth, prayer] });

        await w.setProps({ rows: [{ ...prayer, is_favorite: true }, team, youth] });
        await nextTick();

        expect(rowOf(w, prayer.channel_id).classes()).not.toContain("is-flash");
        expect(rowOf(w, team.channel_id).classes()).not.toContain("is-flash");
        expect(rowOf(w, youth.channel_id).classes()).not.toContain("is-flash");
    });
});

describe("a row's look, by the room's kind", () => {
    test("a channel draws the Community row and a direct message the Conversational row, in one list, Favorites included", () => {
        const starredDm = { ...dmRead, is_favorite: true };
        const w = mountSidebar({ rows: [team, youth, starred, muted, dmAnna, dmGroup, dmBig, starredDm] });

        for (const channel of [team, youth, starred, muted]) {
            expect(rowOf(w, channel.channel_id).attributes("data-layout")).toBe("community");
            expect(rowOf(w, channel.channel_id).classes()).toContain("is-cs");
        }
        for (const direct of [dmAnna, dmGroup, dmBig, starredDm]) {
            expect(rowOf(w, direct.channel_id).attributes("data-layout")).toBe("conversational");
            expect(rowOf(w, direct.channel_id).classes()).not.toContain("is-cs");
        }
        expect(rowIdsIn(w, "favorites")).toEqual([starred.channel_id, starredDm.channel_id]);
    });

    test("Conversational draws the line the platform sent under the title, and the time", () => {
        // The line names a sender the raw fields do not, so only the platform's line reads this way.
        const w = mountSidebar({ rows: [{ ...dmGroup, preview_line: "Priya: See you Sunday" }] });

        expect(rowOf(w, dmGroup.channel_id).get("[data-testid='row-preview']").text()).toBe("Priya: See you Sunday");
        expect(rowOf(w, dmGroup.channel_id).find("[data-testid='row-time']").exists()).toBe(true);
    });

    test("draws a direct message by the kind the platform sent: a group showing one other person still draws a group's faces", () => {
        // Three people, one of them on the Chat Ban List, so the names show only one other.
        const banListGroup = { ...dmGroup, dm_people: [{ person_alias_guid: "anna", nick_name: "Anna", last_name: null, avatar_url: null }], dm_other_count: 1, room_kind: "group" as const };
        const w = mountSidebar({ rows: [banListGroup, dmRead] });

        expect(rowOf(w, dmGroup.channel_id).get("[data-testid='group-face']").attributes("data-shape")).toBe("pair");
        expect(rowOf(w, dmRead.channel_id).find("[data-testid='group-face']").exists()).toBe(false);
        expect(rowOf(w, dmRead.channel_id).findComponent(Avatar).props("size")).toBe(36);
    });

    test("Conversational draws the platform's empty line for an empty room", () => {
        const empty = { ...dmRead, last_message_id: null, last_message_at: null, last_message_preview: null, last_sender_nick_name: null, last_sender_last_name: null, preview_line: "No messages yet" };
        const w = mountSidebar({ rows: [empty] });

        expect(rowOf(w, dmRead.channel_id).get("[data-testid='row-preview']").text()).toBe("No messages yet");
    });

    test("Community draws the name alone, with no preview and no time", () => {
        const w = mountSidebar();
        const r = rowOf(w, team.channel_id);

        expect(r.attributes("data-layout")).toBe("community");
        expect(r.get("[data-testid='row-name']").text()).toBe("Worship Team");
        expect(r.find("[data-testid='row-preview']").exists()).toBe(false);
        expect(r.find("[data-testid='row-time']").exists()).toBe(false);
    });
});

describe("a channel's tile", () => {
    const pictured = row({ channel_id: "c0000010-0000-4000-8000-000000000000", name: "Greeters", is_public: true, icon_url: "https://church.example/GetImage.ashx?guid=team" });

    // The letter tile is always the base layer, so the photo fades in over it and never into an empty box.
    test("shows the channel's own image over its letter tile", () => {
        const w = mountSidebar({ rows: [pictured, team] });
        const image = rowOf(w, pictured.channel_id).get(".chat-ch-tile [data-testid='channel-mark-image']");

        expect(image.attributes("src")).toBe("https://church.example/GetImage.ashx?guid=team");
        expect(rowOf(w, pictured.channel_id).get("[data-testid='channel-mark-letter']").text()).toBe("G");
    });

    test("shows its first letter on the colour of its name's hue when it has no image", () => {
        const w = mountSidebar({ rows: [pictured, team] });
        const tile = rowOf(w, team.channel_id).get(".chat-ch-tile");

        expect(tile.get("[data-testid='channel-mark-letter']").text()).toBe("W");
        expect(tile.find("[data-testid='channel-mark-image']").exists()).toBe(false);
        // the people avatar's hash, so a channel and a person of one name share a hue
        expect((tile.element as HTMLElement).style.getPropertyValue("--chat-av-hue")).toBe(String(avatarHue("Worship Team")));
    });

    test("keeps a letter when the image fails to load", async () => {
        const w = mountSidebar({ rows: [pictured] });

        await w.get("[data-testid='channel-mark-image']").trigger("error");

        expect(w.get("[data-testid='channel-mark-letter']").text()).toBe("G");
    });

    test("a private channel shows a lock after its name, a public one none", () => {
        const w = mountSidebar({ rows: [pictured, team] });
        const title = rowOf(w, team.channel_id).get(".chat-row-title");

        expect(rowOf(w, pictured.channel_id).find("[data-testid='row-lock']").exists()).toBe(false);
        expect(title.element.children[0].getAttribute("data-testid")).toBe("row-name");
        expect(title.element.children[1].getAttribute("data-testid")).toBe("row-lock");
    });

    test("sits in the column a direct message's face does, in Favorites beside one", () => {
        const w = mountSidebar({ rows: [starred, { ...dmRead, is_favorite: true }] });

        expect(rowOf(w, starred.channel_id).find(".chat-row-face .chat-ch-tile").exists()).toBe(true);
        expect(rowOf(w, dmRead.channel_id).find(".chat-row-face").exists()).toBe(true);
    });
});

describe("a channel's @ badge with @all", () => {
    test("counts the mentions by name and the @all mentions together", () => {
        const w = mountSidebar({ rows: [{ ...youth, mention_count: 2, all_mention_count: 1 }] });

        expect(rowOf(w, youth.channel_id).get("[data-testid='row-mention-badge']").text()).toContain("3");
        expect(rowOf(w, youth.channel_id).get("[data-testid='row-label-suffix']").text()).toBe(", private, 3 mentions, unread");
    });

    test("shows for @all alone", () => {
        const w = mountSidebar({ rows: [{ ...team, is_unread: true, mention_count: 0, all_mention_count: 2 }] });

        expect(rowOf(w, team.channel_id).get("[data-testid='row-mention-badge']").text()).toContain("2");
        expect(rowOf(w, team.channel_id).get("[data-testid='row-label-suffix']").text()).toBe(", private, 2 mentions, unread");
    });

    test("reads 99+ when the two together pass 99", () => {
        const w = mountSidebar({ rows: [{ ...youth, mention_count: 60, all_mention_count: 40 }] });

        expect(rowOf(w, youth.channel_id).get("[data-testid='row-mention-badge']").text()).toContain("99+");
    });
});

describe("a row's accessible name", () => {
    test("ends with a hidden suffix of mentions, unread and notifications off", () => {
        const w = mountSidebar();

        expect(rowOf(w, muted.channel_id).get("[data-testid='row-label-suffix']").text()).toBe(", private, 2 mentions, unread, notifications off");
        expect(rowOf(w, muted.channel_id).get("[data-testid='row-label-suffix']").classes()).toContain("chat-sr-only");
    });

    test("says one mention in the singular, and unread for a direct message", () => {
        const w = mountSidebar({ rows: [{ ...youth, mention_count: 1 }, dmAnna] });

        expect(rowOf(w, youth.channel_id).get("[data-testid='row-label-suffix']").text()).toBe(", private, 1 mention, unread");
        expect(rowOf(w, dmAnna.channel_id).get("[data-testid='row-label-suffix']").text()).toBe(", unread");
    });

    test("says 'private' for a private channel, whose lock is hidden, and not for a public one or a direct message", () => {
        const locked = row({ channel_id: "c0000008-0000-4000-8000-000000000000", name: "Leaders", is_public: false, is_member: true });
        const w = mountSidebar({ rows: [locked, { ...team, is_public: true, is_unread: false, mention_count: 0, all_mention_count: 0 }, dmAnna] });

        expect(rowOf(w, locked.channel_id).get("[data-testid='row-label-suffix']").text()).toContain("private");
        expect(rowOf(w, team.channel_id).get("[data-testid='row-label-suffix']").text()).not.toContain("private");
        expect(rowOf(w, dmAnna.channel_id).get("[data-testid='row-label-suffix']").text()).not.toContain("private");
    });

    test("says 'not joined' for a room the person is not in", () => {
        const w = mountSidebar({ rows: [{ ...team, is_member: false, always_shown: true }] });

        expect(rowOf(w, team.channel_id).get("[data-testid='row-label-suffix']").text()).toBe(", not joined, private");
    });

    test("hides the dot from a screen reader, which hears the suffix instead", () => {
        const w = mountSidebar();

        expect(rowOf(w, dmAnna.channel_id).get("[data-testid='row-dot']").attributes("aria-hidden")).toBe("true");
    });
});

describe("the empty sidebar", () => {
    test("says there are no conversations yet and offers New message", async () => {
        const w = mountSidebar({ rows: [] });
        const empty = w.get("[data-testid='sidebar-empty']");

        expect(empty.text()).toContain("No conversations yet");
        expect(empty.text()).toContain("Write to someone, or browse channels to join.");

        await empty.get("[data-testid='empty-new-message']").trigger("click");
        expect(w.emitted("newMessage")).toHaveLength(1);
    });

    test("offers no New message without DM Access", () => {
        const w = mountSidebar({ rows: [], isNewMessageShown: false });

        expect(w.find("[data-testid='empty-new-message']").exists()).toBe(false);
    });

    test("draws no sections while empty", () => {
        const w = mountSidebar({ rows: [] });

        expect(w.findAll("[data-testid='sidebar-section']")).toHaveLength(0);
    });

    // Centred and calm: the shared empty state's words alone, as every empty state is, then one solid button and one link.
    test("offers New message as the one solid button and Browse channels as a link after it", async () => {
        const w = mountSidebar({ rows: [] });
        const empty = w.get("[data-testid='sidebar-empty']");

        expect(empty.find(".chat-side-empty-ic").exists()).toBe(false);
        expect(empty.find(".chat-side-empty-glyph svg").exists()).toBe(false);
        const buttons = empty.get(".chat-side-empty-actions").findAll("button");
        expect(buttons.map(button => button.text())).toEqual(["New message", "Browse channels"]);
        expect(buttons[0].attributes("data-testid")).toBe("empty-new-message");
        expect(buttons[0].classes()).toContain("is-brand");
        expect(buttons[1].attributes("data-testid")).toBe("empty-browse");
        expect(buttons[1].classes()).toContain("is-ghost");
        expect(buttons[1].classes()).not.toContain("is-brand");

        await buttons[1].trigger("click");
        expect(w.emitted("browse")).toHaveLength(1);
    });

    test("offers Browse channels without DM Access too, since browsing needs none", () => {
        const w = mountSidebar({ rows: [], isNewMessageShown: false });

        expect(w.get("[data-testid='empty-browse']").text()).toBe("Browse channels");
    });

    // With no New message beside it, the way in is the one thing to press, so it is the solid one.
    test("makes Browse channels the solid button when it is the only way in", () => {
        const w = mountSidebar({ rows: [], isNewMessageShown: false });

        expect(w.get("[data-testid='empty-browse']").classes()).toContain("is-brand");
    });
});

// Until the sidebar's first page arrives the list is loading, not empty: it draws skeleton rows,
// never the empty state, which would tell a person with conversations that they have none. A first
// page that failed says so with Try again, rather than loading forever.
describe("the loading sidebar", () => {
    test("draws skeleton rows, not the empty state, before the sidebar has loaded", () => {
        const w = mountSidebar({ rows: [], loadState: "loading" });

        expect(w.findAll("[data-testid='sidebar-skeleton']").length).toBeGreaterThan(0);
        expect(w.find("[data-testid='sidebar-empty']").exists()).toBe(false);
        expect(w.findAll("[data-testid='sidebar-section']")).toHaveLength(0);
    });

    // The list opens with 44px channel rows under Channels, then 52px conversation rows under
    // Direct messages, so its loading rows take those shapes under those headings and nothing
    // changes shape as the rows land.
    test("draws channel rows under Channels and conversation rows under Direct messages while loading", () => {
        const w = mountSidebar({ rows: [], loadState: "loading" });
        const list = w.get(".chat-side-list").element;
        const drawn = Array.from(list.querySelectorAll("[data-testid='sidebar-skeleton-heading'], [data-testid='sidebar-skeleton']"))
            .map(element => element.getAttribute("data-testid") === "sidebar-skeleton-heading" ? element.textContent?.trim() : element.classList.contains("is-channel") ? "channel" : element.classList.contains("is-person") ? "person" : "other");

        expect(drawn[0]).toBe("Channels");
        const dms = drawn.indexOf("Direct messages");
        expect(dms).toBeGreaterThan(1);
        expect(drawn.slice(1, dms).every(shape => shape === "channel")).toBe(true);
        expect(drawn.slice(dms + 1).length).toBeGreaterThan(0);
        expect(drawn.slice(dms + 1).every(shape => shape === "person")).toBe(true);
    });

    test("tells assistive technology the list is loading, and hides the skeleton from it", () => {
        const w = mountSidebar({ rows: [], loadState: "loading" });
        const list = w.get(".chat-side-list");

        expect(list.attributes("aria-busy")).toBe("true");
        expect(list.get(".chat-sr-only").text()).toBe("Loading conversations");
        expect(w.get("[data-testid='sidebar-skeleton']").attributes("aria-hidden")).toBe("true");
        expect(w.get("[data-testid='sidebar-skeleton']").findAll(".chat-skel-bone").length).toBeGreaterThan(0);
    });

    test("draws only the skeleton while loading, though a previewed room already has a row", () => {
        const w = mountSidebar({ rows: [team], loadState: "loading" });

        expect(w.find("[data-testid='sidebar-skeleton']").exists()).toBe(true);
        expect(w.findAll("[data-testid='channel-row']")).toHaveLength(0);
    });

    test("draws the empty state once loaded with no rows, and is no longer busy", async () => {
        const w = mountSidebar({ rows: [], loadState: "loading" });

        await w.setProps({ loadState: "loaded" });

        expect(w.find("[data-testid='sidebar-skeleton']").exists()).toBe(false);
        expect(w.find("[data-testid='sidebar-empty']").exists()).toBe(true);
        expect(w.get(".chat-side-list").attributes("aria-busy")).toBeUndefined();
    });

    test("says a failed first page could not load, with Try again, never the empty state", async () => {
        const w = mountSidebar({ rows: [], loadState: "failed" });
        const error = w.get("[data-testid='sidebar-error']");

        expect(error.classes()).toContain("is-error");
        // a title, so no full stop, as every heading in the chat is written
        expect(error.get(".chat-empty-title").text()).toBe("Couldn't load your conversations");
        expect(w.find("[data-testid='sidebar-empty']").exists()).toBe(false);
        expect(w.find("[data-testid='sidebar-skeleton']").exists()).toBe(false);

        await error.get("button").trigger("click");
        expect(w.emitted("retry")).toHaveLength(1);
    });

    test("washes nothing when the first sidebar lands after a previewed room's row", async () => {
        const w = mountSidebar({ rows: [team], loadState: "loading" });

        await w.setProps({ rows: [youth, team, dmAnna], loadState: "loaded" });

        expect(w.findAll(".is-flash")).toHaveLength(0);
    });
});

// A search that matches nothing says so, rather than leaving bare headings with their plus buttons.
describe("the search", () => {
    test("says No conversations match when no room matches, with no bare headings, Browse channels kept", async () => {
        const w = mountSidebar();

        await w.get("[data-testid='sidebar-search']").setValue("zzzz");

        // Only rooms were looked for: the message search under it has not run, so nothing says "No results".
        expect(w.get("[data-testid='sidebar-no-results']").text()).toBe("No conversations match");
        expect(w.findAll("[data-testid='section-heading']")).toHaveLength(0);
        expect(w.find("[data-testid='section-browse']").exists()).toBe(false);
        expect(w.find("[data-testid='section-new-message']").exists()).toBe(false);
        expect(w.find("[data-testid='sidebar-browse']").exists()).toBe(true);
    });

    // The sidebar's field finds rooms only. Messages are searched from the header's Search, in the
    // open conversation, and from Activity's field, across every conversation.
    test("offers no message search for its words: no row under the rooms, and Enter asks for none", async () => {
        const w = mountSidebar();
        const field = w.get("[data-testid='sidebar-search']");

        await field.setValue("hike");
        await field.trigger("keydown", { key: "Enter" });

        expect(w.find("[data-testid='sidebar-search-messages']").exists()).toBe(false);
        expect(w.findAll("button.chat-row").some(row => row.text().includes("Search messages"))).toBe(false);
        expect(w.emitted("searchMessages")).toBeUndefined();
    });

    // A name cut short by the column's width shows whole in a tooltip on a resting pointer.
    test("shows a cut-short name whole in a tooltip, and nothing for a name that fits", async () => {
        const w = mountSidebar();
        const names = w.findAll("[data-testid='row-name']");
        const cut = names[names.length - 1].element as HTMLElement;
        Object.defineProperty(cut, "scrollWidth", { configurable: true, value: 300 });
        Object.defineProperty(cut, "clientWidth", { configurable: true, value: 120 });
        const row = cut.closest("[data-testid='channel-row']") as HTMLElement;

        jest.useFakeTimers();
        try {
            row.dispatchEvent(new MouseEvent("mouseenter"));
            jest.advanceTimersByTime(600);
            await nextTick();
            expect(document.querySelector("[role='tooltip']")?.textContent?.trim()).toBe(cut.textContent?.trim());

            row.dispatchEvent(new MouseEvent("mouseleave"));
            await nextTick();
            const fits = names[0].element.closest("[data-testid='channel-row']") as HTMLElement;
            fits.dispatchEvent(new MouseEvent("mouseenter"));
            jest.advanceTimersByTime(600);
            await nextTick();
            expect(document.querySelector("[role='tooltip']")).toBeNull();
        }
        finally {
            jest.useRealTimers();
        }
    });
});

describe("Browse channels", () => {
    test("is a row at the end of the channels, after a room the person has not joined", () => {
        const preview = row({ channel_id: "c0000009-0000-4000-8000-000000000000", name: "Volunteers", is_member: false, is_public: true });
        const w = mountSidebar({ rows: [team, preview, youth, dmAnna] });

        const section = w.get("[data-testid='sidebar-section'][data-section='channels']");
        const browse = section.get("[data-testid='sidebar-browse']");
        const rows = section.findAll("[data-testid='channel-row']").map(r => r.element);
        expect(rowIdsIn(w, "channels")).toEqual([team.channel_id, youth.channel_id, preview.channel_id]);
        expect(rows[rows.length - 1].compareDocumentPosition(browse.element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(browse.text()).toBe("Browse channels");
        expect(browse.classes()).toEqual(expect.arrayContaining(["chat-row", "is-cs", "is-browse"]));
        // a dashed tile in the channels' column, as every room above it has a tile
        expect(browse.find(".chat-row-face .chat-ch-tile.is-browse svg").exists()).toBe(true);
    });

    test("opens the directory from its row, and is current while the directory is open", async () => {
        const w = mountSidebar();

        expect(w.get("[data-testid='sidebar-browse']").attributes("aria-current")).toBeUndefined();
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        expect(w.emitted("browse")).toHaveLength(1);

        await w.setProps({ isBrowseOpen: true });
        expect(w.get("[data-testid='sidebar-browse']").attributes("aria-current")).toBe("true");
    });

    test("takes the current mark from the conversation under it while the directory is open, and gives it back", async () => {
        const w = mountSidebar({ activeChannelId: team.channel_id, isBrowseOpen: true });

        expect(rowOf(w, team.channel_id).attributes("aria-current")).toBeUndefined();
        expect(w.get("[data-testid='sidebar-browse']").attributes("aria-current")).toBe("true");

        await w.setProps({ isBrowseOpen: false });
        expect(rowOf(w, team.channel_id).attributes("aria-current")).toBe("true");
    });

    test("is the Channels heading's 26px plus too, and only that heading's", async () => {
        const w = mountSidebar();

        const plus = w.get("[data-testid='sidebar-section'][data-section='channels'] [data-testid='section-browse']");
        expect(plus.attributes("aria-label")).toBe("Browse channels");
        expect(plus.classes()).toContain("chat-sec-btn");
        expect(w.findAll("[data-testid='section-browse']")).toHaveLength(1);

        await plus.trigger("click");
        expect(w.emitted("browse")).toHaveLength(1);
    });

    test("stays while a search narrows the rooms, as the way to find one not listed", async () => {
        const w = mountSidebar();

        await w.get("[data-testid='sidebar-search']").setValue("zzz");

        expect(w.find("[data-testid='sidebar-browse']").exists()).toBe(true);
    });
});

describe("a previewed room", () => {
    test("is muted among the channels and says it is not joined", () => {
        const preview = row({ channel_id: "c0000009-0000-4000-8000-000000000000", name: "Volunteers", is_member: false, is_public: true, last_message_id: null });
        const w = mountSidebar({ rows: [team, preview], activeChannelId: preview.channel_id });

        expect(rowOf(w, preview.channel_id).classes()).toContain("is-out");
        expect(rowOf(w, preview.channel_id).get("[data-testid='row-label-suffix']").text()).toBe(", not joined");
        expect(rowOf(w, preview.channel_id).attributes("aria-current")).toBe("true");
    });
});

// The live sidebar: the reader's own last message reads "You: " in any direct message. A row a
// message moves glides to its place, keeping its element and its face; nothing washes it, since
// its bold, dot and badge already say what is new.
describe("the reader's own last message", () => {
    test("reads as the platform's line says, its 'You: ' included, the row adding nothing of its own", () => {
        const ownPair = { ...dmAnna, last_message_is_own: true, last_sender_nick_name: "Jordan", last_sender_last_name: "Ellis", is_unread: false, preview_line: "You: Do you have a minute after rehearsal?" };
        const ownSystem = { ...dmGroup, last_message_is_own: true, last_message_type: "system", last_message_preview: "Jordan added Priya", preview_line: "Jordan added Priya" };
        const w = mountSidebar({ rows: [ownPair, ownSystem] });

        expect(rowOf(w, dmAnna.channel_id).get("[data-testid='row-preview']").text()).toBe("You: Do you have a minute after rehearsal?");
        expect(rowOf(w, dmGroup.channel_id).get("[data-testid='row-preview']").text()).toBe("Jordan added Priya");
    });
});

describe("a live message, which moves a row and never washes it", () => {
    test("a direct message's row is not washed by a message from someone else, its bold and dot saying it", async () => {
        const w = mountSidebar({ rows: [dmRead, dmGroup] });

        await w.setProps({ rows: [{ ...dmRead, last_message_id: 11, last_message_preview: "On my way", is_unread: true }, dmGroup] });
        await nextTick();

        expect(rowOf(w, dmRead.channel_id).classes()).not.toContain("is-flash");
        expect(rowOf(w, dmGroup.channel_id).classes()).not.toContain("is-flash");
    });

    test("not on the reader's own send, though it moves the row up", async () => {
        const w = mountSidebar({ rows: [dmGroup, dmRead] });

        await w.setProps({ rows: [{ ...dmRead, last_message_id: 11, last_message_preview: "On my way", last_message_is_own: true }, dmGroup] });
        await nextTick();

        expect(rowOf(w, dmRead.channel_id).classes()).not.toContain("is-flash");
    });

    test("a conversation new to the list is not washed, whoever wrote its first message", async () => {
        const w = mountSidebar({ rows: [dmGroup] });

        await w.setProps({ rows: [{ ...dmRead, last_message_is_own: true }, { ...dmAnna, is_unread: true }, dmGroup] });
        await nextTick();

        expect(rowOf(w, dmRead.channel_id).classes()).not.toContain("is-flash");
        expect(rowOf(w, dmAnna.channel_id).classes()).not.toContain("is-flash");
    });

    test("nor on a post Rock made in the reader's name, which its bold says", async () => {
        const w = mountSidebar({ rows: [dmGroup, dmRead] });

        await w.setProps({
            rows: [{ ...dmRead, last_message_id: 11, last_message_preview: "Your class starts at 7", last_message_is_own: true, last_message_posted_by_rock: true, is_unread: true }, dmGroup]
        });
        await nextTick();

        expect(rowOf(w, dmRead.channel_id).classes()).not.toContain("is-flash");
    });

    test("not on an edit of the newest message, nor a walk-back after a delete", async () => {
        const w = mountSidebar({ rows: [dmRead, dmGroup] });

        await w.setProps({ rows: [{ ...dmRead, last_message_preview: "Edited text" }, { ...dmGroup, last_message_id: 9, last_message_preview: "The one before" }] });
        await nextTick();

        expect(rowOf(w, dmRead.channel_id).classes()).not.toContain("is-flash");
        expect(rowOf(w, dmGroup.channel_id).classes()).not.toContain("is-flash");
    });

    // One step: the bold and the mark arrive in the same frame, the badge never popping in after.
    test("turns bold and gains its mark in one step, the mention badge not popping in after", async () => {
        const w = mountSidebar({ rows: [team, dmRead] });

        await w.setProps({ rows: [{ ...team, last_message_id: 11, is_unread: true, mention_count: 1 }, { ...dmRead, last_message_id: 12, is_unread: true }] });
        await nextTick();

        expect(rowOf(w, team.channel_id).classes()).toContain("is-unread");
        const badge = rowOf(w, team.channel_id).get("[data-testid='row-mention-badge']");
        expect(badge.classes()).not.toContain("is-pop");
        expect(rowOf(w, dmRead.channel_id).find("[data-testid='row-dot']").exists()).toBe(true);
    });

    // A row a live message moves to the top glides there by the list's one move, keeping its
    // element, so its face is never drawn again and never fades back in.
    test("a direct message moved to the top keeps its element and its face, gliding by the list's one move", async () => {
        const w = mountSidebar({ rows: [dmGroup, dmAnna, dmRead] });
        const row = rowOf(w, dmRead.channel_id).element;
        const face = rowOf(w, dmRead.channel_id).get(".chat-av").element;

        await w.setProps({ rows: [{ ...dmRead, last_message_id: 11, last_message_preview: "On my way", is_unread: true }, dmGroup, dmAnna] });
        await nextTick();

        expect(rowIdsIn(w, "dms")[0]).toBe(dmRead.channel_id);
        expect(rowOf(w, dmRead.channel_id).element).toBe(row);
        expect(rowOf(w, dmRead.channel_id).get(".chat-av").element).toBe(face);
        const groups = w.findAllComponents({ name: "TransitionGroup" });
        expect(groups.length).toBeGreaterThan(0);
        expect(groups.every(group => group.props("moveClass") === "chat-move")).toBe(true);
    });

    // A list's only motion is the move: a row that leaves its section goes in the same frame, so
    // the rows under it glide into its place and no copy lingers where it was, starred or not.
    test("a room starred goes from Channels in the same frame it arrives under Favorites, no copy left behind", async () => {
        wrapper = mount(ChannelSidebar, {
            props: { rows: [team, youth], activeChannelId: null, isNewMessageShown: true },
            global: { provide: providedSession({ isPhone: false, me: { personAliasGuid: "", name: "", photoUrl: null } }), stubs: { "transition-group": false } },
            attachTo: document.body
        });

        await wrapper.setProps({ rows: [{ ...team, is_favorite: true }, youth] });
        await nextTick();

        expect(rowIdsIn(wrapper, "favorites")).toEqual([team.channel_id]);
        expect(rowIdsIn(wrapper, "channels")).toEqual([youth.channel_id]);
        expect(wrapper.findAll(`[data-testid='channel-row'][data-channel-id='${team.channel_id}']`)).toHaveLength(1);
    });

    test("not the conversation on screen, nor another reached at the same time", async () => {
        const w = mountSidebar({ rows: [dmRead, dmGroup, team], activeChannelId: dmRead.channel_id });

        await w.setProps({ rows: [{ ...dmRead, last_message_id: 11, last_message_preview: "On my way" }, team, { ...dmGroup, last_message_id: 12, last_message_preview: "Hello", is_unread: true }] });
        await nextTick();

        expect(rowOf(w, dmRead.channel_id).classes()).not.toContain("is-flash");
        // nor is another conversation reached at the same time
        expect(rowOf(w, dmGroup.channel_id).classes()).not.toContain("is-flash");
    });

    test("a direct message is not washed by a reread sidebar, nor by a live message after it", async () => {
        const w = mountSidebar({ rows: [dmRead, dmGroup], sidebarReads: 1 });

        await w.setProps({
            rows: [{ ...dmRead, last_message_id: 11, last_message_preview: "On my way", is_unread: true }, { ...dmGroup, last_message_id: 12, is_unread: true }, dmAnna],
            sidebarReads: 2
        });
        await nextTick();

        expect(rowOf(w, dmRead.channel_id).classes()).not.toContain("is-flash");
        expect(rowOf(w, dmGroup.channel_id).classes()).not.toContain("is-flash");
        // nor a room the reread brings that was not listed
        expect(rowOf(w, dmAnna.channel_id).classes()).not.toContain("is-flash");

        await w.setProps({ rows: [{ ...dmRead, last_message_id: 13, last_message_preview: "Here", is_unread: true }, { ...dmGroup, last_message_id: 12, is_unread: true }, dmAnna] });
        await nextTick();

        expect(rowOf(w, dmRead.channel_id).classes()).not.toContain("is-flash");
    });

    test("a direct message is not washed by its first live message after the page's first sidebar", async () => {
        const w = mountSidebar({ rows: [], sidebarReads: 0, loadState: "loading" });

        await w.setProps({ rows: [dmRead, dmGroup], sidebarReads: 1, loadState: "loaded" });
        await nextTick();
        expect(w.findAll(".is-flash")).toHaveLength(0);

        await w.setProps({ rows: [{ ...dmRead, last_message_id: 11, last_message_preview: "On my way", is_unread: true }, dmGroup] });
        await nextTick();

        expect(rowOf(w, dmRead.channel_id).classes()).not.toContain("is-flash");
    });

    test("a channel's row is not washed on turning unread: its bold and darker mark say it", async () => {
        const w = mountSidebar({ rows: [team, dmRead] });

        await w.setProps({ rows: [{ ...team, last_message_id: 11, is_unread: true }, dmRead] });
        await nextTick();

        expect(rowOf(w, team.channel_id).classes()).toContain("is-unread");
        expect(rowOf(w, team.channel_id).classes()).not.toContain("is-flash");
    });

    test("nor do channels a reload after a reconnect puts in a new order by their newer messages", async () => {
        const prayer = { ...starred, is_favorite: false };
        const w = mountSidebar({ rows: [team, youth, prayer, dmRead] });

        await w.setProps({
            rows: [
                { ...prayer, last_message_id: 12, last_message_at: "2026-10-12T10:00:00Z", is_unread: true },
                { ...youth, last_message_id: 11, last_message_at: "2026-10-12T09:30:00Z", is_unread: true },
                team,
                dmRead
            ]
        });
        await nextTick();

        expect(w.findAll(".is-flash")).toHaveLength(0);
    });
});

// The sidebar's foot is one button: who the person is, their face, name and campus, opening their
// own menu, which holds Settings.
describe("the sidebar's foot", () => {
    test("names the person and their campus, and is the one button there", () => {
        const w = mountSidebar({ personName: "Jordan Lee", personPhotoUrl: null, personCampusName: "Downtown Campus" });

        const me = w.get("[data-testid='sidebar-me']");
        expect(me.element.tagName).toBe("BUTTON");
        expect(me.attributes("aria-label")).toBe("Jordan Lee, your menu");
        expect(me.attributes("aria-haspopup")).toBe("menu");
        expect(me.get("[data-testid='sidebar-me-name']").text()).toBe("Jordan Lee");
        expect(me.get("[data-testid='sidebar-me-campus']").text()).toBe("Downtown Campus");

        expect(w.get(".chat-side-me").findAll("button").map(button => button.attributes("data-testid"))).toEqual(["sidebar-me"]);
        expect(w.find("[data-testid='sidebar-settings']").exists()).toBe(false);
    });

    test("leaves the campus line out for a person with none", () => {
        const w = mountSidebar({ personName: "Jordan Lee", personCampusName: null });

        expect(w.find("[data-testid='sidebar-me-campus']").exists()).toBe(false);
    });

    test("is below the list, with the empty sidebar too", () => {
        const w = mountSidebar({ rows: [], personName: "Jordan Lee" });

        const side = w.get("[data-testid='channel-sidebar']").element;
        expect(side.lastElementChild?.contains(w.get("[data-testid='sidebar-me']").element)).toBe(true);
    });

    // The foot is drawn final from the first paint, with no veil over it, so the first load's
    // reveal does not hold its face while the list's veil waits beside it.
    test("is a region with no veil over it, the face inside", () => {
        const w = mountSidebar({ personName: "Jordan Lee", isStatusShown: true });

        const foot = w.get("[data-testid='sidebar-me'] .chat-av").element.closest(`[${unveiledAttribute}]`);
        expect(foot).not.toBeNull();
        expect(foot!.matches(".chat-side-me")).toBe(true);
        expect(w.get(".chat-side-list").element.closest(`[${unveiledAttribute}]`)).toBeNull();
    });
});

// A direct message's row draws its people's own faces: the other person's photo, or a group's
// first two, each their initials only when they have no photo.
describe("a direct message's faces", () => {
    test("is the other person's photo", () => {
        const withPhoto = { ...dmAnna, dm_people: [{ person_alias_guid: "anna-kim", nick_name: "Anna", last_name: "Kim", avatar_url: "https://photos.example/anna.jpg" }] };
        const w = mountSidebar({ rows: [withPhoto] });

        expect(rowOf(w, dmAnna.channel_id).get(".chat-av img").attributes("src")).toBe("https://photos.example/anna.jpg");
    });

    test("is a group's first two people's photos, initials for one with none", () => {
        const withPhotos = {
            ...dmGroup,
            dm_people: [
                { person_alias_guid: "anna", nick_name: "Anna", last_name: "Reyes", avatar_url: "https://photos.example/anna.jpg" },
                { person_alias_guid: "marcus", nick_name: "Marcus", last_name: "Reed", avatar_url: null }
            ]
        };
        const w = mountSidebar({ rows: [withPhotos] });

        const faces = rowOf(w, dmGroup.channel_id).findAll(".chat-av");
        expect(faces).toHaveLength(2);
        expect(faces[0].get("img").attributes("src")).toBe("https://photos.example/anna.jpg");
        expect(faces[1].find("img").exists()).toBe(false);
        expect(faces[1].text()).toBe("M");
    });
});

// A group's mark: two other people a diagonal pair, three or more a triangle whose third bubble
// counts everyone past the first two, by the head count the row carries rather than the four people
// it names.
describe("a group direct message's mark", () => {
    test("is a diagonal pair for two other people", () => {
        const w = mountSidebar({ rows: [dmGroup] });

        expect(rowOf(w, dmGroup.channel_id).get("[data-testid='group-face']").attributes("data-shape")).toBe("pair");
        expect(rowOf(w, dmGroup.channel_id).find("[data-testid='group-face-more']").exists()).toBe(false);
    });

    test("is a triangle of the three for three other people", () => {
        const three = { ...dmBig, dm_people: dmBig.dm_people!.slice(0, 3), dm_other_count: 3, title: "Anna, Ben and Cara" };
        const w = mountSidebar({ rows: [three] });

        const mark = rowOf(w, dmBig.channel_id).get("[data-testid='group-face']");
        expect(mark.attributes("data-shape")).toBe("trio");
        expect(mark.findAll(".chat-av").map(face => face.text())).toEqual(["A", "B", "C"]);
    });

    test("counts everyone past the first two from the row's head count", () => {
        const w = mountSidebar({ rows: [dmBig] });

        const mark = rowOf(w, dmBig.channel_id).get("[data-testid='group-face']");
        expect(mark.attributes("data-shape")).toBe("trio");
        expect(mark.get("[data-testid='group-face-more']").text()).toBe("+4");
    });

    test("is the people icon for a named group, which the platform sends without its people", () => {
        const named = { ...dmBig, name: "Trail crew", title: "Trail crew", dm_people: null, dm_names: null, dm_other_count: null };
        const w = mountSidebar({ rows: [named] });

        const mark = rowOf(w, dmBig.channel_id).get("[data-testid='group-face']");
        expect(mark.attributes("data-shape")).toBe("none");
        expect(mark.find(".chat-av svg").exists()).toBe(true);
    });
});

// A platform older than this client sends a direct message's names without its people; the row
// still draws their initials.
describe("a direct message from an older platform", () => {
    test("draws its names' initials when it carries no people", () => {
        const older = { ...dmGroup, dm_people: undefined, dm_names: ["Anna", "Marcus"] } as unknown as typeof dmGroup;
        const w = mountSidebar({ rows: [older] });

        const faces = rowOf(w, dmGroup.channel_id).findAll(".chat-av");
        expect(faces.map(face => face.text())).toEqual(["A", "M"]);
    });
});

describe("online status", () => {
    let status: StatusStore;
    let unprovide: () => void;

    beforeEach(() => {
        status = createStatusStore();
        unprovide = provideStatus(status);
    });

    afterEach(() => {
        unprovide();
    });

    const dmOnline = row({
        channel_id: "c0000011-0000-4000-8000-000000000000",
        channel_type: "dm",
        dm_people: [{ person_alias_guid: anna.toUpperCase(), nick_name: "Anna", last_name: "Reyes", avatar_url: null }],
        dm_other_count: 1,
        room_kind: "person",
        title: "Anna Reyes",
        is_unread: true
    });

    const dmPair = row({
        channel_id: "c0000012-0000-4000-8000-000000000000",
        channel_type: "dm",
        dm_people: [anna, ben].map(alias => ({ person_alias_guid: alias, nick_name: "Anna", last_name: null, avatar_url: null })),
        dm_other_count: 2,
        room_kind: "group",
        title: "Anna, Ben"
    });

    // The platform asks about 200 people at most. The sidebar's people stay on the screen she
    // watches most, so a long roster open beside them never pushes them out, which would grey
    // their badges at their row's end and bring them back once the panel closed.
    test("a members panel of 250 loaded leaves the sidebar's two-person rows in the watch", () => {
        const dmBen = row({
            channel_id: "c0000013-0000-4000-8000-000000000000",
            channel_type: "dm",
            dm_people: [{ person_alias_guid: ben, nick_name: "Ben", last_name: "Okafor", avatar_url: null }],
            dm_other_count: 1,
            room_kind: "person",
            title: "Ben Okafor"
        });
        const roster = Array.from({ length: 250 }, (_, i) => ({
            person_alias_guid: `b0000000-0000-4000-8000-${String(i).padStart(12, "0")}`,
            nick_name: "Person",
            last_name: `${i}`,
            avatar_url: null,
            is_leader: false,
            details: null,
            can_message: true
        }));
        const panel = mount(MembersPanel, {
            props: { channelName: "young-adults", isChannel: true, members: roster, hasMore: false, isLoading: false, isLoadingMore: false, error: null, moreError: null, query: "", searchStatus: null, personAliasGuid: viewer, isPhone: false }
        });
        try {
            mountSidebar({ rows: [dmOnline, dmBen] });

            const watched = status.store.watched();
            expect(watched).toHaveLength(200);
            expect(watched.slice(0, 3)).toEqual([viewer, anna, ben]);
            expect(watched[3]).toBe(roster[0].person_alias_guid);
        }
        finally {
            panel.unmount();
        }
    });

    test("a two-person row draws the person's badge and says it right after the name, before the time and the preview", () => {
        const w = mountSidebar({ rows: [{ ...dmOnline, preview_line: "You: are you online" }] });
        // what a screen reader walks: the row's text in order, its hidden face left out
        const copy = rowOf(w, dmOnline.channel_id).element.cloneNode(true) as Element;
        copy.querySelectorAll("[aria-hidden='true']").forEach(hidden => hidden.remove());
        const spoken = (copy.textContent ?? "").replace(/\s+/g, " ").trim();

        expect(badgesIn(rowOf(w, dmOnline.channel_id).element)).toEqual([{ state: "online", isMoving: false }]);
        expect(spoken).toMatch(/^Anna Reyes, online(?![a-z])/);
        expect(spoken.indexOf(", online")).toBeLessThan(spoken.indexOf("You: are you online"));
        expect(rowOf(w, dmOnline.channel_id).get("[data-testid='row-label-suffix']").text()).toBe(", unread");
    });

    // Compact keeps the person's badge on the smaller face, and says it after the name as the
    // two-line row does, so a choice of density never hides who is around.
    test.each([false, true])("a two-person row in Compact draws the person's badge on the small face and says it after the name (phone %s)", isPhone => {
        const w = mountSidebar({ rows: [dmOnline], isCompact: true, isPhone });
        const copy = rowOf(w, dmOnline.channel_id).element.cloneNode(true) as Element;
        copy.querySelectorAll("[aria-hidden='true']").forEach(hidden => hidden.remove());
        const spoken = (copy.textContent ?? "").replace(/\s+/g, " ").trim();

        expect(badgesIn(rowOf(w, dmOnline.channel_id).element)).toEqual([{ state: "online", isMoving: false }]);
        expect(spoken).toMatch(/^Anna Reyes, online(?![a-z])/);
    });

    test("a group row draws no badge", () => {
        const w = mountSidebar({ rows: [dmPair] });

        expect(rowOf(w, dmPair.channel_id).findAll(".chat-av").length).toBeGreaterThan(0);
        expect(badgesIn(rowOf(w, dmPair.channel_id).element)).toEqual([]);
    });

    test("the foot draws her own face once, Online from her own page, in the button that says so", () => {
        const w = mountSidebar({ rows: [], personName: "Ted Decker", personAliasGuid: viewer, isStatusShown: true });
        const foot = w.get(".chat-side-me");

        expect(badgesIn(foot.element)).toEqual([{ state: "online", isMoving: false }]);
        expect(badgesIn(w.get("[data-testid='sidebar-me']").element)).toEqual([{ state: "online", isMoving: false }]);
        expect(w.get("[data-testid='sidebar-me']").attributes("aria-label")).toBe("Ted Decker, your menu. Your status: Online");
    });

    test("the foot's face draws her hollow ring under Appear offline, since it is her own face", async () => {
        const w = mountSidebar({ rows: [], personName: "Ted Decker", personAliasGuid: viewer, isStatusShown: true });

        status.mine.value = { busy_until: null, appear_offline: true };
        await nextTick();

        expect(badgesIn(w.get(".chat-side-me").element).map(badge => badge.state)).toEqual(["hidden"]);
        expect(badgesIn(w.get("[data-testid='sidebar-me']").element).map(badge => badge.state)).toEqual(["hidden"]);
        expect(w.get("[data-testid='sidebar-me']").attributes("aria-label")).toBe("Ted Decker, your menu. Your status: Appear offline");
    });

    test("the foot draws no status with the online switch off", () => {
        const w = mountSidebar({ rows: [], personName: "Ted Decker", personAliasGuid: viewer, isStatusShown: false });

        expect(badgesIn(w.get(".chat-side-me").element)).toEqual([]);
        expect(w.get("[data-testid='sidebar-me']").attributes("aria-label")).toBe("Ted Decker, your menu");
    });

    test("rings a row's badge in its fill", () => {
        expect(setsBothRings(join(shellFolder, "ui/sideRow.partial.obs"), /^\.chat-row(\[|:|$)/)).toBe(true);
    });
});

// The foot is one button: her face, carrying her own badge, with her name opens her own menu above
// it, whose Status leads to her status choices and whose Settings opens the settings window. While
// the church is read only, Status still opens, and says why nothing in it can be chosen.
describe("the sidebar's foot with online status", () => {
    const self = "a0000001-0000-4000-8000-000000000000";
    const busy: FaceStatus = { state: "busy", label: ", busy, notifications paused", tip: "Busy, notifications paused", busyUntil: null, revision: 3 };

    beforeAll(() => {
        // jsdom has no ResizeObserver, and floating placement keeps its menu beside the anchor with one.
        if (typeof window.ResizeObserver === "undefined") {
            window.ResizeObserver = class {
                observe(): void { /* jsdom lays nothing out, so there is nothing to watch. */ }
                unobserve(): void { /* As above. */ }
                disconnect(): void { /* As above. */ }
            } as unknown as typeof ResizeObserver;
        }
    });

    function mountFoot(props: Record<string, unknown> = {}): VueWrapper {
        wrapper = mount(ChannelSidebar, {
            props: {
                rows: allRows,
                personCampusName: "Downtown Campus",
                isStatusShown: true,
                statusChoice: { busy_until: "infinity", appear_offline: false },
                ...props
            },
            global: {
                provide: {
                    ...providedSession({ me: { personAliasGuid: self, name: "Jordan Lee" } }),
                    [presenceStatusKey as symbol]: { statusOf: (guid: string) => guid === self ? busy : null, register: () => () => undefined, now: () => Date.now() }
                }
            },
            attachTo: document.body
        });
        return wrapper;
    }

    /** A rule's body in a component's own styles, by a selector one of its own holds. */
    function ruleBody(relativePath: string, selector: string): string {
        const source = readFileSync(join(__dirname, relativePath), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>")).replace(/\/\*[\s\S]*?\*\//g, "");
        const rule = Array.from(style.matchAll(/([^{}]+)\{([^{}]*)\}/g)).find(match => match[1].split(",").some(part => part.trim().includes(selector)));
        return rule?.[2] ?? "";
    }

    /** Her menu opened from her face, then Status in it, as a person opens them. */
    async function openStatus(w: VueWrapper): Promise<void> {
        for (const selector of ["[data-testid='sidebar-me']", "[role='menu'] [data-key='status']"]) {
            document.querySelector<HTMLElement>(selector)!.click();
            await nextTick();
            await nextTick();
        }
        expect(w.emitted("settings")).toBeUndefined();
    }

    test("is her face and name in one button, whose Status sets hers and whose Settings opens the window", async () => {
        const w = mountFoot();

        const foot = w.get(".chat-side-me");
        const me = foot.get("[data-testid='sidebar-me']");
        expect(me.attributes("aria-label")).toBe("Jordan Lee, your menu. Your status: Busy, notifications paused");
        expect(me.get("[data-testid='status-badge']").attributes("data-state")).toBe("busy");
        // her face is drawn once, in the foot's one button
        expect(foot.findAllComponents(Avatar)).toHaveLength(1);
        expect(foot.findAll("button")).toHaveLength(1);

        await openStatus(w);
        expect(document.querySelector("[role='menu'] [aria-checked='true']")?.getAttribute("data-key")).toBe("busy-off");

        (document.querySelector<HTMLElement>("[role='menu'] [data-key='auto']"))!.click();
        await nextTick();
        expect(w.emitted("status")).toEqual([[{ busy_until: null, appear_offline: false }]]);
    });

    test("Settings in her menu opens the settings window", async () => {
        const w = mountFoot();

        await w.get("[data-testid='sidebar-me']").trigger("click");
        await nextTick();
        document.querySelector<HTMLElement>("[role='menu'] [data-key='settings']")!.click();
        await nextTick();

        expect(w.emitted("settings")).toHaveLength(1);
    });

    test("rings her badge in the sidebar's fill", () => {
        expect(ruleBody("../../../../../src/Communication/Chat/ChatShell/components/channelSidebar.partial.obs", ".chat-side-me")).toMatch(/--chat-av-ring:\s*var\(--chat-sidebar\)/);
    });

    test.each([
        [".chat-own:hover", "hover"],
        [".chat-own:active", "press"],
        [".chat-own[aria-expanded=\"true\"]", "brand-wash"]
    ])("rings her badge in the button's own fill while %s", (selector, fill) => {
        const body = ruleBody("../../../../../src/Communication/Chat/ChatShell/components/ownMenu.partial.obs", selector);

        expect(body).toContain(`background: var(--chat-${fill})`);
        expect(body).toContain(`--chat-av-ring-over: var(--chat-${fill})`);
    });

    test("draws no status with the online switch off, and her menu offers none", async () => {
        const w = mountFoot({ isStatusShown: false });

        const me = w.get("[data-testid='sidebar-me']");
        expect(me.find("[data-testid='status-badge']").exists()).toBe(false);
        expect(me.findAllComponents(Avatar)).toHaveLength(1);
        await me.trigger("click");
        await nextTick();
        expect(Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).map(item => item.dataset.key)).toEqual(["settings"]);
    });

    test("while her choice keeps failing to save, Status in her menu says it is not saved yet", async () => {
        const w = mountFoot({ isStatusRetrying: true });

        await openStatus(w);

        expect(document.querySelector("[role='menu'] [data-testid='menu-note']")?.textContent?.trim()).toBe("Not saved yet. Trying again.");
    });

    test("while the church is read only, keeps her face live, its Status saying why nothing in it can be chosen", async () => {
        const reason = "Chat is read-only while we do some maintenance. You can read messages but not send them.";
        const w = mountFoot({ statusClosedReason: reason });

        expect(w.get("[data-testid='sidebar-me']").element.hasAttribute("aria-disabled")).toBe(false);
        await openStatus(w);

        expect(document.querySelector("[role='menu'] [data-testid='menu-note']")?.textContent?.trim()).toBe(reason);
        const choices = Array.from(document.querySelectorAll("[role='menu'] [role='menuitemradio']"));
        expect(choices).toHaveLength(6);
        expect(choices.every(item => item.getAttribute("aria-disabled") === "true")).toBe(true);
        // Settings is still there under it
        expect(document.querySelector("[role='menu'] [data-key='settings']")?.getAttribute("aria-disabled")).not.toBe("true");
    });
});

// Mark unread on the open conversation bolds its row at once, though the room is open: the visit
// holds the position the person moved back. The bold is the visit's, not the stored flag's, so a
// room opened again later, flag still set, reads as the open room always does.
describe("the open room marked unread", () => {
    const marked = row({ ...team, is_unread: false, is_marked_unread: true, read_cursor: 8, mention_count: 1 });

    test("is bold, with its mention badge, while the visit holds the position", async () => {
        const w = mountSidebar({ rows: [marked], activeChannelId: team.channel_id, isActiveHeld: true });

        expect(rowOf(w, team.channel_id).attributes("data-unread")).toBe("true");
        expect(rowOf(w, team.channel_id).get("[data-testid='row-mention-badge']").text()).toContain("1");

        await w.setProps({ isActiveHeld: false });

        expect(rowOf(w, team.channel_id).attributes("data-unread")).toBe("false");
        expect(rowOf(w, team.channel_id).find("[data-testid='row-mention-badge']").exists()).toBe(false);
    });

    /**
     * The font weight the sidebar's own styles give an element, worked out as the browser's
     * cascade does: of the rules that match it, the most specific wins, then the latest. jsdom
     * applies no component styles, and a rule present but outranked draws nothing, so the
     * attribute alone never proves the bold is seen.
     */
    function drawnWeight(element: Element): string | null {
        // The row's weights are the shared sidebar row's.
        const source = readFileSync(join(shellFolder, "ui/sideRow.partial.obs"), "utf8");
        const style = source.slice(source.indexOf(">", source.indexOf("<style")) + 1, source.indexOf("</style>")).replace(/\/\*[\s\S]*?\*\//g, "");
        const specificity = (selector: string): number => {
            const plain = selector.replace(/:not\(([^)]*)\)/g, " $1");
            const ids = (plain.match(/#[\w-]+/g) ?? []).length;
            const classes = (plain.match(/\.[\w-]+|\[[^\]]*\]|:(?!:)[\w-]+/g) ?? []).length;
            const types = (plain.replace(/\[[^\]]*\]/g, "").match(/(^|[\s>+~])[a-z][\w-]*/gi) ?? []).length;
            return ids * 10000 + classes * 100 + types;
        };
        let best: { rank: number, value: string } | null = null;
        for (const match of style.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
            const weight = /font-weight:\s*([^;]+);/.exec(match[2])?.[1].trim();
            if (!weight) {
                continue;
            }
            for (const part of match[1].split(",").map(p => p.trim())) {
                let isMatch = false;
                try {
                    isMatch = element.matches(part);
                }
                catch {
                    // a selector jsdom cannot read is not one of the row's
                }
                if (isMatch && (best === null || specificity(part) >= best.rank)) {
                    best = { rank: specificity(part), value: weight };
                }
            }
        }
        return best?.value ?? null;
    }

    // The open channel row's name is drawn at 600 as the current row; a held mark must outrank it,
    // or the row says unread to a reader of the page and nothing to the eye.
    test("its channel row's name is drawn bold over the current row's weight, and back at the current row's once the hold ends", async () => {
        const w = mountSidebar({ rows: [marked], activeChannelId: team.channel_id, isActiveHeld: true });
        const name = (): Element => rowOf(w, team.channel_id).get("[data-testid='row-name']").element;
        expect(rowOf(w, team.channel_id).classes()).toContain("is-cs");

        expect(drawnWeight(name())).toBe("700");

        await w.setProps({ isActiveHeld: false });

        expect(drawnWeight(name())).toBe("600");
    });

    test("opened again after the person left it, is not bold though the flag is set", () => {
        const w = mountSidebar({ rows: [{ ...marked, is_unread: true }], activeChannelId: team.channel_id });

        expect(rowOf(w, team.channel_id).attributes("data-unread")).toBe("false");
    });

    test("a held room is not bold once another is open", () => {
        const w = mountSidebar({ rows: [marked, youth], activeChannelId: youth.channel_id, isActiveHeld: true });

        expect(rowOf(w, team.channel_id).attributes("data-unread")).toBe("false");
    });
});

// The store keeps the open room's unread and mentions until its messages are seen, so the row on
// screen is drawn plain by the sidebar itself, and bold with its badge the moment another opens.
describe("the open room's unread row", () => {
    const open = row({ ...youth, is_unread: true, mention_count: 2 });

    test("draws plain with no badge while open, and bold with its badge once another room is open", async () => {
        const w = mountSidebar({ rows: [open, team], activeChannelId: youth.channel_id });

        expect(rowOf(w, youth.channel_id).attributes("data-unread")).toBe("false");
        expect(rowOf(w, youth.channel_id).classes()).not.toContain("is-unread");
        expect(rowOf(w, youth.channel_id).find("[data-testid='row-mention-badge']").exists()).toBe(false);

        await w.setProps({ activeChannelId: team.channel_id });

        expect(rowOf(w, youth.channel_id).attributes("data-unread")).toBe("true");
        expect(rowOf(w, youth.channel_id).get("[data-testid='row-mention-badge']").text()).toContain("2");
    });

    // A room still open but covered, under Browse channels or New message or behind a phone's
    // list or thread, is not being read: it draws by what it holds, and plain again once uncovered.
    test("draws bold with its badge while the open conversation is covered, and plain once it is uncovered", async () => {
        const w = mountSidebar({ rows: [open, team], activeChannelId: youth.channel_id, isActiveHidden: true });

        expect(rowOf(w, youth.channel_id).attributes("data-unread")).toBe("true");
        expect(rowOf(w, youth.channel_id).classes()).toContain("is-unread");
        expect(rowOf(w, youth.channel_id).get("[data-testid='row-mention-badge']").text()).toContain("2");

        await w.setProps({ isActiveHidden: false });

        expect(rowOf(w, youth.channel_id).attributes("data-unread")).toBe("false");
        expect(rowOf(w, youth.channel_id).find("[data-testid='row-mention-badge']").exists()).toBe(false);
    });
});

// Unread on top draws a first section of the rows shown unread, whose heading holds Mark all as
// read; the confirm asks once, counting the rows drawn bold and those with a mention badge.
describe("the Unread section and Mark all as read", () => {
    test("is not drawn while Unread on top is off, and has no button anywhere", () => {
        const w = mountSidebar();

        expect(w.find("[data-testid='sidebar-section'][data-section='unread']").exists()).toBe(false);
        expect(w.find("[data-testid='section-mark-all-read']").exists()).toBe(false);
    });

    test("comes first with Unread on top, holding the rows shown unread, which leave their own sections", () => {
        const w = mountSidebar({ isUnreadFirst: true });

        const sections = w.findAll("[data-testid='sidebar-section']");
        expect(sections.map(s => s.attributes("data-section"))).toEqual(["unread", "favorites", "channels", "dms"]);
        expect(sections[0].get("[data-testid='section-heading']").text()).toBe("Unread");
        expect(rowIdsIn(w, "unread")).toEqual([youth.channel_id, muted.channel_id, dmAnna.channel_id]);
        expect(rowIdsIn(w, "channels")).toEqual([team.channel_id]);
        expect(rowIdsIn(w, "dms")).toEqual([dmGroup.channel_id, dmBig.channel_id, dmRead.channel_id]);
    });

    test("is not drawn when nothing is unread", () => {
        const w = mountSidebar({ isUnreadFirst: true, rows: [team, starred, dmRead] });

        expect(w.find("[data-testid='sidebar-section'][data-section='unread']").exists()).toBe(false);
        expect(w.find("[data-testid='section-mark-all-read']").exists()).toBe(false);
    });

    test("holds the heading's 26px checks button, named with its key, which asks to mark all read", async () => {
        const w = mountSidebar({ isUnreadFirst: true });
        const button = w.get("[data-testid='sidebar-section'][data-section='unread'] [data-testid='section-mark-all-read']");

        expect(button.classes()).toEqual(expect.arrayContaining(["chat-sec-btn", "chat-icon-btn"]));
        expect(button.attributes("aria-label")).toBe("Mark all as read");
        expect(button.find("use, svg").exists()).toBe(true);
        // the tip is carried out to the overlay layer only while shown, so its words are read from the button's part
        expect(w.findAllComponents(IconButton).find(b => b.attributes("data-testid") === "section-mark-all-read")?.props("tooltip"))
            .toBe("Mark all as read (Shift+Esc)");
        await button.trigger("click");
        expect(w.emitted("markAll")).toHaveLength(1);
    });

    // While chat cannot reach its server the whole chat's state says why, so Mark all as read
    // waits in its place, out of reach, with its own tooltip; a press still reaches Mark all as
    // read's owner, which waits too, as it does for Shift+Esc: one owner for the rule.
    test("waits out of reach while the connection state shows, its tooltip its own, and a press still asks its owner", async () => {
        const w = mountSidebar({ isUnreadFirst: true, connection: "offline" });
        const button = w.get("[data-testid='section-mark-all-read']");

        expect(button.attributes("aria-disabled")).toBe("true");
        expect(w.findAllComponents(IconButton).find(b => b.attributes("data-testid") === "section-mark-all-read")?.props("tooltip"))
            .toBe("Mark all as read (Shift+Esc)");
        await button.trigger("click");
        expect(w.emitted("markAll")).toHaveLength(1);
    });

    test("counts neither a hidden room nor one the person has not joined", async () => {
        const hiddenUnread = row({ channel_id: "c0000021-0000-4000-8000-000000000000", name: "Hidden", is_unread: true, hidden: true } as Partial<SidebarRow>);
        const notJoined = row({ channel_id: "c0000022-0000-4000-8000-000000000000", name: "Visitors", is_unread: true, is_member: false, is_public: true });
        const w = mountSidebar({ rows: [...allRows, hiddenUnread, notJoined] });
        await w.setProps({ isMarkAllAsked: true });
        await nextTick();

        expect(w.get("[data-testid='mark-all-dialog'] .chat-dialog-body").text())
            .toBe("3 conversations have new messages, 2 with a mention of you. This clears them on every device.");
    });

    // The confirm was opened from the Unread heading's button, which leaves with the section, so
    // focus lands where that section stood rather than on the page.
    test("puts focus on the list's first row when the mark empties the Unread section the confirm was opened from", async () => {
        const w = mountSidebar({ isUnreadFirst: true });
        (w.get("[data-testid='section-mark-all-read']").element as HTMLElement).focus();
        await w.setProps({ isMarkAllAsked: true });
        await nextTick();
        await nextTick();
        expect(document.activeElement).toBe(w.get("[data-testid='mark-all-dialog'] [data-testid='dialog-cancel']").element);

        await w.setProps({ isMarkAllAsked: false, rows: allRows.map(r => ({ ...r, is_unread: false, mention_count: 0 })) });
        await nextTick();
        await nextTick();

        expect(w.find("[data-testid='sidebar-section'][data-section='unread']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.findAll("[data-testid='channel-row']")[0].element);
    });

    test("gives focus back to the button when the confirm is put away and the section stays", async () => {
        const w = mountSidebar({ isUnreadFirst: true });
        const button = w.get("[data-testid='section-mark-all-read']").element as HTMLElement;
        button.focus();
        await w.setProps({ isMarkAllAsked: true });
        await nextTick();
        await nextTick();

        await w.setProps({ isMarkAllAsked: false });
        await nextTick();
        await nextTick();

        expect(document.activeElement).toBe(button);
    });

    test("confirms with the count of bold rows and of those with a mention, Cancel focused first as the delete confirm is", async () => {
        const w = mountSidebar();
        // asked as the key or the button asks it: the dialog opens, and its focus lands a tick later
        await w.setProps({ isMarkAllAsked: true });
        await nextTick();
        await nextTick();
        const dialog = w.get("[data-testid='mark-all-dialog'] [data-testid='dialog']");

        expect(dialog.get(".chat-dialog-title").text()).toBe("Mark all as read?");
        expect(dialog.get(".chat-dialog-body").text()).toBe("3 conversations have new messages, 2 with a mention of you. This clears them on every device.");
        // the block's confirms start on Cancel, so Enter right after the key never acts by accident
        const cancel = dialog.get("[data-testid='dialog-cancel']");
        expect(document.activeElement).toBe(cancel.element);
        const confirm = dialog.get("[data-testid='dialog-confirm']");
        expect(confirm.text()).toBe("Mark all as read");
        expect(confirm.classes()).toContain("is-brand");

        await confirm.trigger("click");
        expect(w.emitted("markAllConfirm")).toHaveLength(1);
        await cancel.trigger("click");
        expect(w.emitted("markAllCancel")).toHaveLength(1);
    });
});

// The room open stays where it stood as it opened, so nothing moves under the pointer: one opened
// from Unread is held there, read, until another opens, which the store says by its held room;
// one read as it opened stays in its own section though it turns bold while covered.
describe("the Unread section and the room open", () => {
    test("holds the room opened from Unread there while it is being read", () => {
        const w = mountSidebar({ isUnreadFirst: true, activeChannelId: youth.channel_id, heldUnreadId: youth.channel_id });

        expect(rowIdsIn(w, "unread")).toEqual([youth.channel_id, muted.channel_id, dmAnna.channel_id]);
        expect(rowOf(w, youth.channel_id).attributes("data-unread")).toBe("false");
    });

    test("keeps a room open that was read as it opened in its own section, bold while covered", () => {
        const w = mountSidebar({ isUnreadFirst: true, activeChannelId: youth.channel_id, heldUnreadId: null, isActiveHidden: true });

        expect(rowIdsIn(w, "unread")).toEqual([muted.channel_id, dmAnna.channel_id]);
        expect(rowIdsIn(w, "channels")).toContain(youth.channel_id);
        expect(rowOf(w, youth.channel_id).attributes("data-unread")).toBe("true");
    });
});

// Compact tightens the whole list as one rhythm: every row one line, its name, mute glyph and
// badge or dot, with no preview or time; faces and tiles at the mention chip's 20px (22px on a
// phone); the section headings and the list's foot shrink with the rows. The head and the foot
// keep their size, and every target stays at least 32px on a desktop and 44px on a phone.
describe("Compact", () => {
    const sidebar = (): string => join(shellFolder, "components/channelSidebar.partial.obs");
    const rule = (selector: RegExp): string => styleRules(sidebar(), selector).join(";");

    test("is off until the person turns it on: the list draws two-line conversations", () => {
        const w = mountSidebar();

        expect(w.get(".chat-side-list").classes()).not.toContain("is-compact");
        expect(rowOf(w, dmAnna.channel_id).find("[data-testid='row-preview']").exists()).toBe(true);
    });

    test("draws every row as one line, its name and its mark, with no preview or time", () => {
        const w = mountSidebar({ isCompact: true });

        expect(w.get(".chat-side-list").classes()).toContain("is-compact");
        for (const id of [team.channel_id, dmAnna.channel_id, dmGroup.channel_id]) {
            expect(rowOf(w, id).classes()).toContain("is-cs");
            expect(rowOf(w, id).find("[data-testid='row-preview']").exists()).toBe(false);
            expect(rowOf(w, id).find("[data-testid='row-time']").exists()).toBe(false);
        }
        expect(rowOf(w, dmAnna.channel_id).get("[data-testid='row-name']").text()).toBe("Anna Kim");
        expect(rowOf(w, dmAnna.channel_id).find("[data-testid='row-dot']").exists()).toBe(true);
        expect(rowOf(w, youth.channel_id).get("[data-testid='row-mention-badge']").text()).toContain("2");
        expect(rowOf(w, muted.channel_id).find("[data-testid='row-muted-icon']").exists()).toBe(true);
        // a screen reader still hears what the row's marks show
        expect(rowOf(w, dmAnna.channel_id).get("[data-testid='row-label-suffix']").text()).toBe(", unread");
        expect(w.find("[data-testid='sidebar-browse']").exists()).toBe(true);
    });

    test.each([[false, 20], [true, 22]])("draws a person's face and a group's faces in a %s phone's %ipx column", (isPhone, size) => {
        const w = mountSidebar({ isCompact: true, isPhone });

        const faces = w.findAll("[data-testid='channel-row'] .chat-row-face").map(face => face.element);
        const person = w.findAllComponents(Avatar).filter(avatar => rowOf(w, dmAnna.channel_id).element.contains(avatar.element));
        expect(person.map(avatar => avatar.props("size"))).toEqual([size]);
        expect(rowOf(w, dmGroup.channel_id).get(".chat-gf").attributes("style")).toMatch(new RegExp(`--chat-gf-s:\\s*${size}px`));
        expect(faces.length).toBe(allRows.length);
        // every row, Browse channels too, is drawn at the list's density by the shared row
        expect(w.findAll("[data-testid='channel-row'], [data-testid='sidebar-browse']").every(row => row.classes().includes("is-compact"))).toBe(true);
    });

    test("sets the table's sizes under one class on the list: rows, faces, tiles, headings and the list's foot", () => {
        expect(rule(/^\.chat-side-list\.is-compact$/)).toMatch(/padding:\s*4px 8px 8px/);
        // rows and their face column are the shared sidebar row's, drawn at the list's density
        // (its own spec holds their sizes); a channel's tile: 20px, 22px on a phone, at the inline radius
        expect(rule(/^\.is-compact \.chat-ch-tile$/)).toMatch(/width:\s*20px[\s\S]*height:\s*20px/);
        expect(rule(/^\.is-compact \.chat-ch-tile$/)).toMatch(/border-radius:\s*var\(--chat-r-inline\)/);
        expect(rule(/^\.is-phone \.is-compact \.chat-ch-tile$/)).toMatch(/width:\s*22px[\s\S]*height:\s*22px/);
        // the heading with its 26px button: 34px, 40px on a phone
        expect(rule(/^\.is-compact \.chat-sec$/)).toMatch(/padding:\s*6px 8px 2px 10px/);
        expect(rule(/^\.is-phone \.is-compact \.chat-sec$/)).toMatch(/padding:\s*10px 8px 4px 10px/);
        // a heading with no button, Favorites, keeps the button's slot, so its words sit as the others' do
        expect(rule(/^\.is-compact \.chat-sec$/)).toMatch(/box-sizing:\s*content-box/);
        expect(rule(/^\.is-compact \.chat-sec$/)).toMatch(/min-height:\s*var\(--chat-icon-btn-s\)/);
    });

    test("draws its loading rows one line at the chosen density, with 20px leads", () => {
        const w = mountSidebar({ rows: [], loadState: "loading", isCompact: true });

        const skeletons = w.findAll("[data-testid='sidebar-skeleton']");
        expect(skeletons.length).toBeGreaterThan(0);
        for (const skeleton of skeletons) {
            const bones = skeleton.findAll(".chat-skel-bone");
            expect(bones[0].attributes("style")).toMatch(/width:\s*20px/);
            expect(skeleton.findAll(".chat-skel-lines .chat-skel-bone")).toHaveLength(1);
        }
        expect(rule(/^\.is-compact \.chat-side-skel-dm$/)).toMatch(/height:\s*32px/);
        expect(rule(/^\.is-phone \.is-compact \.chat-side-skel-dm$/)).toMatch(/height:\s*44px/);
    });

    // A heading's button is drawn 26px and reaches 44px around its middle on a phone, under a
    // finger or not, so Compact's 40px heading keeps a finger's target.
    test("gives a phone's heading buttons a 44px reach whatever the pointer", () => {
        expect(rule(/^\.is-phone \.chat-sec-btn::before$/)).toMatch(/min-width:\s*44px[\s\S]*min-height:\s*44px/);
    });
});

// A row's own menu acts on its room without opening it: by a right-click, by the "…" that shows under
// the pointer or a keyboard's focus, or by a press held where there is no pointer.
describe("a conversation's own menu", () => {
    beforeAll(() => {
        // jsdom has no ResizeObserver, which keeps an open menu beside what it is about
        window.ResizeObserver ??= class {
            observe(): void { /* nothing is laid out */ }
            unobserve(): void { /* as above */ }
            disconnect(): void { /* as above */ }
        } as unknown as typeof ResizeObserver;
    });

    afterEach(() => jest.useRealTimers());

    async function settled(): Promise<void> {
        for (let i = 0; i < 12; i++) {
            await nextTick();
        }
    }

    function item(words: string): HTMLElement {
        const found = Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role^='menuitem']")).find(one => one.textContent?.includes(words));
        if (!found) {
            throw new Error(`no item says ${words}`);
        }
        return found;
    }

    function itemWords(): string[] {
        return Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role^='menuitem']")).map(one => (one.textContent ?? "").replace(/\s+/g, " ").trim());
    }

    async function rightClick(w: VueWrapper, room: SidebarRow): Promise<HTMLElement> {
        const row = rowOf(w, room.channel_id).element as HTMLElement;
        row.focus();
        row.dispatchEvent(new MouseEvent("contextmenu", { bubbles: true, cancelable: true, button: 2, clientX: 30, clientY: 90 }));
        await settled();
        return row;
    }

    async function choose(words: string): Promise<void> {
        item(words).click();
        await settled();
    }

    test("a right-click opens it on the room, opening and reading nothing", async () => {
        const w = mountSidebar();
        const row = await rightClick(w, youth);

        expect(document.querySelector("[role='menu']")?.getAttribute("aria-label")).toBe("Actions for Youth Leaders");
        expect(itemWords().map(words => words.match(/^[A-Z][a-z]+/)?.[0])).toEqual(["Mark", "Notifications", "Add", "Hide"]);
        expect(row.classList.contains("is-held") || !!row.closest(".is-held")).toBe(true);
        for (const event of ["open", "select", "markRead", "choice"]) {
            expect(w.emitted(event)).toBeUndefined();
        }
    });

    test("Mark as read is offered only where the room is unread, and waits while chat is offline", async () => {
        const w = mountSidebar();
        await rightClick(w, team);
        expect(itemWords().some(words => words.startsWith("Mark"))).toBe(false);
        w.unmount();

        const offline = mountSidebar({ connection: "offline" });
        await rightClick(offline, youth);
        await choose("Mark as read");
        expect(offline.emitted("markRead")).toBeUndefined();
        offline.unmount();

        const online = mountSidebar();
        await rightClick(online, youth);
        await choose("Mark as read");
        expect(online.emitted("markRead")).toEqual([[youth.channel_id]]);
    });

    test("a level is chosen beside it, the room's own checked, and both menus close with focus on the row", async () => {
        const w = mountSidebar();
        const row = await rightClick(w, team);

        await choose("Notifications");
        expect(document.querySelectorAll("[role='menu']")).toHaveLength(2);
        expect(document.querySelector("[role='menuitemradio'][aria-checked='true']")?.textContent).toContain("All");

        await choose("Mentions");
        expect(w.emitted("choice")).toEqual([[team.channel_id, { kind: "notify", mode: "mentions" }]]);
        expect(document.querySelector("[role='menu']")).toBeNull();
        expect(document.activeElement).toBe(row);
    });

    test("the levels close with the menu when its room leaves the list", async () => {
        const w = mountSidebar();
        await rightClick(w, team);
        await choose("Notifications");
        expect(document.querySelectorAll("[role='menu']")).toHaveLength(2);

        await w.setProps({ rows: allRows.filter(row => row !== team) });
        await settled();

        expect(document.querySelector("[role='menu']")).toBeNull();
    });

    test("Favorites and Hide are told for the room asked about", async () => {
        const w = mountSidebar();
        await rightClick(w, starred);
        await choose("Remove from favorites");
        await rightClick(w, team);
        await choose("Hide");

        expect(w.emitted("choice")).toEqual([
            [starred.channel_id, { kind: "star" }],
            [team.channel_id, { kind: "hide", isHidden: true, isFromMenu: true }]
        ]);
    });

    test("Escape closes it with focus back on the row", async () => {
        const w = mountSidebar();
        const row = await rightClick(w, team);

        document.activeElement?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settled();

        expect(document.querySelector("[role='menu']")).toBeNull();
        expect(document.activeElement).toBe(row);
    });

    test("a room hidden from it gives focus to the row that takes its place", async () => {
        // the block takes the room from the list as it is told
        const w: VueWrapper = mountSidebar({ onChoice: () => void w.setProps({ rows: allRows.filter(row => row !== team) }) });
        await rightClick(w, team);
        const ids = visibleRowIds(w);
        const after = ids[ids.indexOf(team.channel_id) + 1];

        await choose("Hide");

        expect((document.activeElement as HTMLElement).dataset.channelId).toBe(after);
    });

    test("a room not joined has none, so the browser's own menu shows", async () => {
        const out = row({ channel_id: "c0000011-0000-4000-8000-000000000000", name: "Open Door", is_member: false, is_public: true });
        const w = mountSidebar({ rows: [...allRows, out] });

        await rightClick(w, out);

        expect(document.querySelector("[role='menu']")).toBeNull();
    });

    test("the … shows under the pointer, opens and closes the menu, and goes as the pointer leaves", async () => {
        const w = mountSidebar();
        expect(w.find("[data-testid='row-more']").exists()).toBe(false);

        const around = rowOf(w, team.channel_id).element.closest(".chat-side-row") as HTMLElement;
        around.dispatchEvent(new MouseEvent("pointerenter"));
        await settled();
        const more = w.get("[data-testid='row-more']");
        expect(more.attributes("aria-label")).toBe("More for Worship Team");

        await more.trigger("click");
        await settled();
        expect(more.attributes("aria-expanded")).toBe("true");
        around.dispatchEvent(new MouseEvent("pointerleave"));
        await settled();
        expect(w.find("[data-testid='row-more']").exists()).toBe(true);

        await more.trigger("click");
        await settled();
        expect(document.querySelector("[role='menu']")).toBeNull();
    });

    test("on a phone a press held on a row opens it as a sheet named for the room, the levels a page of it", async () => {
        jest.useFakeTimers();
        const w = mountSidebar({ isPhone: true });
        const pressed = rowOf(w, team.channel_id);

        await pressed.trigger("pointerdown", { pointerType: "touch", clientX: 10, clientY: 10 });
        jest.advanceTimersByTime(450);
        await settled();
        await pressed.trigger("pointerup", { pointerType: "touch" });
        await pressed.trigger("click");

        expect(document.querySelector("[role='dialog']")?.textContent).toContain("Worship Team");
        expect(w.find("[data-testid='row-more']").exists()).toBe(false);

        await choose("Notifications");
        await choose("Mentions");
        expect(w.emitted("choice")).toEqual([[team.channel_id, { kind: "notify", mode: "mentions" }]]);
    });
});

describe("a draft's pencil", () => {
    const isWritten = (channelId: string): boolean => channelId === team.channel_id;

    test("marks the room whose box holds words, in sight and in the row's name", () => {
        const w = mountSidebar({ isWritten });

        expect(w.findAll("[data-testid='row-draft-icon']")).toHaveLength(1);
        const marked = rowOf(w, team.channel_id);
        expect(marked.find("[data-testid='row-draft-icon']").exists()).toBe(true);
        expect(marked.get("[data-testid='row-label-suffix']").text()).toContain("unsent draft");
    });

    test("is not drawn while that conversation is on screen, and is once a phone shows the list over it", async () => {
        const w = mountSidebar({ isWritten, activeChannelId: team.channel_id });
        expect(w.find("[data-testid='row-draft-icon']").exists()).toBe(false);

        await w.setProps({ isActiveHidden: true });
        expect(w.find("[data-testid='row-draft-icon']").exists()).toBe(true);
    });
});

describe("a message that was not sent", () => {
    const isNotSent = (channelId: string): boolean => channelId === team.channel_id;
    const markOf = (w: VueWrapper): ReturnType<VueWrapper["find"]> => rowOf(w, team.channel_id).find("[data-testid='row-not-sent']");

    test.each([["comfortable", {}], ["Compact", { isCompact: true }], ["on a phone", { isPhone: true }]])("marks its row in words, %s", (_name, given) => {
        const w = mountSidebar({ isNotSent, ...given });

        expect(w.findAll("[data-testid='row-not-sent']")).toHaveLength(1);
        expect(markOf(w).text()).toBe("Not sent");
        expect(rowOf(w, team.channel_id).get("[data-testid='row-label-suffix']").text()).toContain("message not sent");
    });

    test("stands in the pencil's place over a draft, and leaves the row unread", () => {
        const w = mountSidebar({ isNotSent, isWritten: isNotSent, rows: allRows.map(row => row.channel_id === team.channel_id ? { ...row, is_unread: true } : row) });

        expect(markOf(w).exists()).toBe(true);
        expect(w.find("[data-testid='row-draft-icon']").exists()).toBe(false);
        expect(rowOf(w, team.channel_id).get("[data-testid='row-label-suffix']").text()).not.toContain("unsent draft");
        expect(rowOf(w, team.channel_id).attributes("data-unread")).toBe("true");
    });

    test("is drawn while that conversation is on screen too, where its message may be scrolled away", () => {
        expect(markOf(mountSidebar({ isNotSent, activeChannelId: team.channel_id })).exists()).toBe(true);
    });

    test("a conversation the platform does not list has no menu, as there is nothing of it to set", async () => {
        const w = mountSidebar({ isNotSent, rows: allRows.map(row => row.channel_id === team.channel_id ? { ...row, is_stand_in: true } : row) });
        const row = rowOf(w, team.channel_id);

        await row.trigger("pointerenter", { pointerType: "mouse" });
        expect(row.attributes("data-long-press")).toBeUndefined();
        expect(w.find("[data-testid='row-more']").exists()).toBe(false);
    });
});
