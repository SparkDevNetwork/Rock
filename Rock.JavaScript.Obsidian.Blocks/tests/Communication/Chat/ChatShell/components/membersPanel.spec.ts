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
// The members panel: who is in a room, in the shared panel host. A channel lists "Leaders" then
// "Members", a group conversation "In this conversation"; a heading counts its rows only once the
// loaded rows prove the count, since the roster carries no total. A row is the person's face and
// name and "(you)" for the reader, never a Leader pill (the Leaders heading says it) nor a campus,
// and Message and More as icon buttons that show on hover or focus. The filter searches the whole room: a line
// says it is searching, then how many it found, or that no one matches. Paging is "Load more",
// "Loading" while busy, asked too as that row scrolls into view, "Couldn't load more." with Try again, and no line at the end. The
// panel opens with focus in the filter, or on a phone on its first row. A room the reader has not joined, one that keeps its list from them, a failed first
// page and the first load each draw a state of their own. A channel is named with no "#".
//
// The component these tests are written to, membersPanel.partial.obs:
//
//   props: channelName: string, memberCount: number | null (the room's facts), isChannel: boolean,
//          members: RosterMember[] (the rows to list),
//          hasMore, isLoading, isLoadingMore: boolean, error, moreError: ChatError | null,
//          query: string,
//          searchStatus: "searching" | "answered" | "failed" | null, searchError: ChatError | null;
//          the reader, the phone flag and the connection's state come from the session
//   emits: query(text), retry, retrySearch, message(personAliasGuid),
//          person(personAliasGuid), close
//   marks: members-panel, members-filter, the filter's Clear filter, members-section (with
//          members-section-count), member-row, member-who, member-you, member-leader,
//          member-message, member-skeleton, members-state (data-state),
//          members-retry, members-more, members-more-error, members-end, members-hint,
//          members-search-retry, members-none
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick, reactive } from "vue";
import MembersPanel from "../../../../../src/Communication/Chat/ChatShell/components/membersPanel.partial.obs";
import { RosterMember } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import StatusBadge from "../../../../../src/Communication/Chat/ChatShell/ui/statusBadge.partial.obs";
import ListRow from "../../../../../src/Communication/Chat/ChatShell/ui/listRow.partial.obs";
import Avatar from "../../../../../src/Communication/Chat/ChatShell/ui/avatar.partial.obs";
import { providedSession } from "../sessionShapes";

// #region Fixtures

const me = "a0000001-0000-4000-8000-000000000000";

let next = 10;

/** One row of chat_list_members, exactly its keys. */
function member(nickName: string, lastName: string, extra: Partial<RosterMember> = {}): RosterMember {
    next++;
    return {
        person_alias_guid: `a00000${next}-0000-4000-8000-000000000000`,
        nick_name: nickName,
        last_name: lastName,
        avatar_url: null,
        is_leader: false,
        details: null,
        can_message: true,
        ...extra
    };
}

const tom = member("Tom", "Hale", { is_leader: true, details: { badge_keys: [] } });
const grace = member("Grace", "Kim", { is_leader: true });
const anna = member("Anna", "Reyes", { details: { badge_keys: [] } });
const ben = member("Ben", "Okafor", { can_message: false });
const self = member("Jordan", "Lee", { person_alias_guid: me });

import { join } from "path";
import { away, online } from "../statusShapes";
import { afterFades, anna as statusAnna, badgesIn, ben as statusBen, carl as statusCarl, createStatusStore, fillsAndRings, provideStatus, shellFolder, StatusStore, styleRules, viewer } from "../statusStore";

let wrapper: VueWrapper | null = null;

function draw(given: Record<string, unknown> = {}): VueWrapper {
    // the reader and the phone flag are the session's, which the panel reads for itself
    const { personAliasGuid = me, isPhone = false, connection = "ok", ...props } = given;
    wrapper = mount(MembersPanel, {
        props: {
            channelName: "young-adults",
            isChannel: true,
            members: [tom, grace, anna, ben, self],
            hasMore: false,
            isLoading: false,
            isLoadingMore: false,
            error: null,
            moreError: null,
            query: "",
            searchStatus: null,
            loadMore: waitingLoader(),
            ...props
        },
        global: { provide: providedSession({ isPhone: isPhone as boolean, me: { personAliasGuid: personAliasGuid as string }, connection: connection as "ok" | "offline" | "ourSide" }) },
        attachTo: document.body
    });
    return wrapper;
}

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
});

/** An element's text as a person reads it: each element's words apart from the next. */
function spaced(node: Node): string {
    return node.nodeType === Node.TEXT_NODE ? node.textContent ?? "" : Array.from(node.childNodes).map(child => ` ${spaced(child)} `).join("");
}

const read = (element: Element): string => spaced(element).replace(/\s+/g, " ").replace(/ ([.,])/g, "$1").trim();
const text = (w: VueWrapper, mark: string): string => read(w.get(`[data-testid='${mark}']`).element);
const all = (w: VueWrapper, mark: string): string[] => w.findAll(`[data-testid='${mark}']`).map(e => read(e.element));

/**
 * What the chat's one voice says, once its words have settled: words the same as the last are
 * blanked and said again a task later, so a screen reader hears them again.
 */
async function said(politeness: "polite" | "assertive"): Promise<string | null | undefined> {
    await nextTick();
    await new Promise(resolve => setTimeout(resolve, 0));
    return document.querySelector(`[data-testid='announcer-${politeness}']`)?.textContent;
}

// #endregion Fixtures

describe("sections", () => {
    test("a channel lists Leaders then Members, each counted once every row has loaded", () => {
        const w = draw();

        expect(all(w, "members-section")).toEqual(["Leaders 2", "Members 3"]);
        expect(w.findAll("[data-testid='member-row']").map(r => r.get("[data-testid='member-who']").attributes("aria-label")))
            .toEqual(["Tom Hale, leader. View profile", "Grace Kim, leader. View profile", "Anna Reyes. View profile", "Ben Okafor. View profile", "Jordan Lee, you. View profile"]);
    });

    test("with more to load and the room's count not read, Members carries none, and Leaders only once a member row has loaded", () => {
        expect(all(draw({ hasMore: true }), "members-section")).toEqual(["Leaders 2", "Members"]);
        wrapper?.unmount();
        expect(all(draw({ hasMore: true, members: [tom, grace] }), "members-section")).toEqual(["Leaders"]);
    });

    test("a group conversation lists everyone under In this conversation, with no Leader pill", () => {
        const w = draw({ isChannel: false, channelName: "Hike planning", members: [tom, anna, self] });

        expect(all(w, "members-section")).toEqual(["In this conversation 3"]);
        expect(w.find("[data-testid='member-leader']").exists()).toBe(false);
        expect(w.find("[data-testid='members-end']").exists()).toBe(false);
    });
});

describe("a row", () => {
    // The Leaders heading already says who leads, so no row under it repeats it.
    test("draws the name and (you), with no Leader pill and no campus, which only a person's card shows", () => {
        const w = draw();
        const rows = w.findAll("[data-testid='member-row']");

        expect(w.find("[data-testid='member-leader']").exists()).toBe(false);
        expect(rows[0].find(".chat-badge").exists()).toBe(false);
        expect(rows[4].get("[data-testid='member-you']").text()).toBe("(you)");
        expect(rows[0].find("[data-testid='member-you']").exists()).toBe(false);
        expect(w.find("[data-testid='member-campus']").exists()).toBe(false);
    });

    test("Message shows where the person can be messaged, never on the reader's own row, and asks for them", async () => {
        const w = draw();
        const rows = w.findAll("[data-testid='member-row']");

        expect(rows[3].find("[data-testid='member-message']").exists()).toBe(false);
        expect(rows[4].find("[data-testid='member-message']").exists()).toBe(false);
        const message = rows[2].get("[data-testid='member-message']");
        expect(message.attributes("aria-label")).toBe("Message Anna Reyes");
        // a 32px icon button beside More, its word in its tooltip rather than on the row
        expect(message.classes()).toEqual(expect.arrayContaining(["chat-icon-btn", "is-md"]));
        expect(message.text()).toBe("");

        await message.trigger("click");
        expect(w.emitted("message")).toEqual([[anna.person_alias_guid]]);
    });

    // The card opened from a row lines its own face up with the row's, so the row hands over its
    // face with the button focus goes back to.
    test("the row's name opens the person, handing over the row's button and its face", async () => {
        const w = draw();
        const row = w.findAll("[data-testid='member-row']").find(item => item.get("[data-testid='member-who']").attributes("data-person") === anna.person_alias_guid)!;

        await row.get("[data-testid='member-who']").trigger("click");
        const asked = w.emitted("person") as Array<[string, HTMLElement, HTMLElement]>;
        expect(asked).toHaveLength(1);
        expect(asked[0][0]).toBe(anna.person_alias_guid);
        expect(asked[0][1]).toBe(row.get("[data-testid='member-who']").element);
        expect(asked[0][2]).toBe(row.get(".chat-pile").element);
    });
});

describe("states", () => {
    test("loading draws seven skeleton rows and says so", () => {
        const w = draw({ isLoading: true, members: [] });

        expect(w.findAll("[data-testid='member-skeleton']")).toHaveLength(7);
        expect(w.get("[data-testid='members-panel']").attributes("aria-busy")).toBe("true");
        expect(w.text()).toContain("Loading members");
    });

    // The panel opens only where the header draws the room's faces, so it has no state for a room
    // the reader is not in or one that keeps its list to its leaders: a refusal can come only from
    // a room that changed meanwhile, and it is the list's failure until the panel closes with it.
    test("draws a refused list as its failure, with no join or leaders-only state", () => {
        for (const code of ["authz.not_member", "authz.no_roster_right"]) {
            const w = draw({ error: { code, severity: "permission" }, members: [] });

            expect(w.get("[data-testid='members-state']").attributes("data-state")).toBe("error");
            expect(w.text()).not.toContain("Join to see who's here");
            expect(w.text()).not.toContain("Only leaders can see who's here");
            w.unmount();
            wrapper = null;
        }
    });

    test("a first page that failed offers Try again", async () => {
        const w = draw({ error: { code: "rpc.transport", severity: "failed" }, members: [] });

        expect(text(w, "members-state")).toBe("Couldn't load members Try again");
        await w.get("[data-testid='members-retry']").trigger("click");
        expect(w.emitted("retry")).toHaveLength(1);
    });

    test("while chat cannot reach its server, a first page on its way or failed for the connection says quietly it will load then", () => {
        for (const given of [{ isLoading: true, members: [] }, { error: { code: "rpc.server_error", severity: "failed" }, members: [] }]) {
            const w = draw({ ...given, connection: "offline" });

            expect(text(w, "members-waiting")).toBe("This will load when chat is back online.");
            expect(w.find("[data-testid='members-state']").exists()).toBe(false);
            expect(w.find("[data-testid='member-skeleton']").exists()).toBe(false);
            w.unmount();
            wrapper = null;
        }
    });

    test("while chat cannot reach its server, a next page failed for the connection keeps the roster and says nothing of its own", () => {
        const w = draw({ hasMore: true, moreError: { code: "rpc.transport", severity: "failed" }, connection: "ourSide" });

        expect(w.findAll("[data-testid='member-row']").length).toBeGreaterThan(0);
        expect(w.find("[data-testid='members-more-error']").exists()).toBe(false);
    });
});

// The roster's loader, as the frame binds it: a promise the load-more row waits on, here one that
// never settles, so a page stays out for as long as a cell looks.
function waitingLoader(): jest.Mock<Promise<void>, []> {
    return jest.fn((): Promise<void> => new Promise(() => undefined));
}

describe("paging", () => {
    test("Load more asks for the next page, and stays focusable while it loads", async () => {
        const loadMore = waitingLoader();
        const w = draw({ hasMore: true, loadMore });

        await w.get("[data-testid='members-more']").trigger("click");
        expect(loadMore).toHaveBeenCalledTimes(1);

        await w.setProps({ isLoadingMore: true });
        const busy = w.get("[data-testid='members-more']");
        expect(busy.text()).toBe("Loading");
        expect(busy.attributes("aria-disabled")).toBe("true");
        expect(busy.attributes("disabled")).toBeUndefined();
        await busy.trigger("click");
        expect(loadMore).toHaveBeenCalledTimes(1);
    });

    test("a page that failed says so with Try again", async () => {
        const loadMore = waitingLoader();
        const w = draw({ hasMore: true, moreError: { code: "rpc.transport", severity: "failed" }, loadMore });

        expect(text(w, "members-more-error")).toBe("Couldn't load more.");
        expect(w.get("[data-testid='members-more']").text()).toBe("Try again");
        await w.get("[data-testid='members-more']").trigger("click");
        expect(loadMore).toHaveBeenCalledTimes(1);
    });

    // The Load more row is the list's sentinel: it asks as it scrolls into view, once for one
    // arrival, and after a failed page waits for the press.
    test("the Load more row asks for the next page as it scrolls into view, and not after a failure", async () => {
        const original = window.IntersectionObserver;
        const seen: Array<(isIntersecting: boolean) => void> = [];
        window.IntersectionObserver = class {
            constructor(private callback: IntersectionObserverCallback) {}
            observe(target: Element): void {
                seen.push(isIntersecting => this.callback([{ target, isIntersecting } as IntersectionObserverEntry], this as unknown as IntersectionObserver));
            }
            unobserve(): void { /* nothing watched apart */ }
            disconnect(): void { /* nothing to let go */ }
        } as unknown as typeof IntersectionObserver;
        try {
            const loadMore = waitingLoader();
            const w = draw({ hasMore: true, loadMore });
            await nextTick();
            seen[seen.length - 1](true);
            expect(loadMore).toHaveBeenCalledTimes(1);

            await w.setProps({ isLoadingMore: true });
            await w.setProps({ isLoadingMore: false, moreError: { code: "rpc.transport", severity: "failed" } });
            await nextTick();
            seen[seen.length - 1](false);
            seen[seen.length - 1](true);
            expect(loadMore).toHaveBeenCalledTimes(1);
        }
        finally {
            window.IntersectionObserver = original;
        }
    });

    // The list simply ends: a line saying so is one more thing to read and says nothing.
    test("the end of a channel draws no line", () => {
        const w = draw();

        expect(w.find("[data-testid='members-end']").exists()).toBe(false);
        expect(read(w.get("[data-testid='members-panel']").element)).not.toContain("everyone");
    });

    // Only the panel's first page waterfalls in; a later page is simply there, its first row
    // taking focus so the keyboard carries on where the list grew.
    test("the rows a page brought do not rise in, and the first of them takes focus", async () => {
        const w = draw({ hasMore: true, members: [tom, grace, anna] });

        await w.get("[data-testid='members-more']").trigger("focus");
        (w.get("[data-testid='members-more']").element as HTMLElement).focus();
        await w.setProps({ isLoadingMore: true });
        await w.setProps({ isLoadingMore: false, members: [tom, grace, anna, ben, self] });
        await nextTick();

        // the first page's rows go on rising; the page's own are simply there
        const rows = w.findAll("[data-testid='member-row']");
        expect(rows.filter(r => r.attributes("data-chat-settled") !== undefined)).toHaveLength(2);
        expect(document.activeElement).toBe(w.findAll("[data-testid='member-who']")[3].element);
    });
});

// A panel opens with focus where its work starts: the filter on a desktop, the first row on a
// phone, where focusing the field would raise the keyboard over the list.
describe("focus as it opens", () => {
    test("is in the filter on a desktop, on no row", () => {
        const w = draw();

        expect(w.get("[data-testid='members-filter']").attributes("data-autofocus")).toBe("");
        expect(w.findAll("[data-testid='member-who']").some(who => who.attributes("data-autofocus") !== undefined)).toBe(false);
    });

    test("is on the first row on a phone, not in the filter", () => {
        const w = draw({ isPhone: true });

        const who = w.findAll("[data-testid='member-who']");
        expect(w.get("[data-testid='members-filter']").attributes("data-autofocus")).toBeUndefined();
        expect(who[0].attributes("data-autofocus")).toBe("");
        expect(who.slice(1).some(row => row.attributes("data-autofocus") !== undefined)).toBe(false);
    });
});

describe("the search", () => {
    test("the filter asks for what was typed, and its own X clears it", async () => {
        const w = draw();
        expect(w.find("[aria-label='Clear filter']").exists()).toBe(false);

        await w.get("[data-testid='members-filter']").setValue("an");
        expect(w.emitted("query")).toEqual([["an"]]);

        await w.setProps({ query: "an", searchStatus: "searching", members: [anna] });
        await w.get("[aria-label='Clear filter']").trigger("click");
        expect(w.emitted("query")?.[1]).toEqual([""]);
    });

    test("Escape clears a query before it closes the panel", async () => {
        const w = draw({ query: "an", searchStatus: "answered", members: [anna] });

        await w.get("[data-testid='members-filter']").trigger("keydown", { key: "Escape" });
        expect(w.emitted("query")).toEqual([[""]]);
        expect(w.emitted("close")).toBeUndefined();

        await w.setProps({ query: "", searchStatus: null });
        await w.get("[data-testid='members-filter']").trigger("keydown", { key: "Escape" });
        expect(w.emitted("close")).toHaveLength(1);
    });

    test("while it searches the whole room the line says so, over the loaded rows that match", () => {
        const w = draw({ query: "an", searchStatus: "searching", members: [anna] });

        expect(text(w, "members-hint")).toBe("Searching everyone in young-adults");
        expect(all(w, "members-section")).toEqual(["Members"]);
        expect(w.find("[data-testid='members-more']").exists()).toBe(false);
        expect(w.find("[data-testid='members-end']").exists()).toBe(false);
    });

    test("an answer says how many people it found, one as a person", () => {
        expect(text(draw({ query: "a", searchStatus: "answered", members: [tom, grace, anna] }), "members-hint")).toBe("3 people in young-adults");
        wrapper?.unmount();
        expect(text(draw({ query: "an", searchStatus: "answered", members: [anna] }), "members-hint")).toBe("1 person in young-adults");
    });

    // The chat's one voice says where the search is, so the line under the filter is for the eye
    // and no region of the panel's own talks over the rest of the chat.
    test("says the search and its answer through the chat's one voice, the line under the filter no live region", async () => {
        const w = draw({ query: "a", searchStatus: "searching", members: [tom] });
        expect(w.get("[data-testid='members-hint']").attributes("role")).toBeUndefined();
        expect(await said("polite")).toBe("Searching everyone in young-adults");

        await w.setProps({ searchStatus: "answered", members: [tom, grace, anna] });
        expect(await said("polite")).toBe("3 people in young-adults");
    });

    test("no one matching says so", () => {
        const w = draw({ query: "zz", searchStatus: "answered", members: [] });

        expect(text(w, "members-hint")).toBe("Searched everyone in young-adults");
        expect(text(w, "members-none")).toBe("No one in young-adults matches “zz”.");
        expect(w.find("[data-testid='members-section']").exists()).toBe(false);
    });

    test("a search that failed offers Try again", async () => {
        const w = draw({ query: "an", searchStatus: "failed", members: [anna] });

        expect(text(w, "members-hint")).toBe("Couldn't search right now. Try again");
        await w.get("[data-testid='members-search-retry']").trigger("click");
        expect(w.emitted("retrySearch")).toHaveLength(1);
    });

    // While the whole chat's state shows, its one Try again is the only one: a search the
    // connection failed keeps the matches held and says quietly it will search then.
    test("while chat cannot reach its server, a search failed for the connection says it will load then, with no Try again", () => {
        const w = draw({ query: "an", searchStatus: "failed", searchError: { code: "rpc.transport", severity: "failed" }, members: [anna], connection: "offline" });

        expect(text(w, "members-hint")).toBe("This will load when chat is back online.");
        expect(w.get("[data-testid='members-hint']").classes()).not.toContain("is-error");
        expect(w.find("[data-testid='members-search-retry']").exists()).toBe(false);
        expect(w.findAll("[data-testid='member-row']")).toHaveLength(1);
    });

    test("while chat cannot reach its server, a search refused for another reason keeps its own failure and Try again", () => {
        const w = draw({ query: "an", searchStatus: "failed", searchError: { code: "rpc.rate_limited", severity: "failed" }, members: [anna], connection: "ourSide" });

        expect(text(w, "members-hint")).toBe("Couldn't search right now. Try again");
    });

    test("a full page of matches can load more under the query", () => {
        const w = draw({ query: "a", searchStatus: "answered", members: [tom, anna], hasMore: true });

        expect(w.find("[data-testid='members-more']").exists()).toBe(true);
    });
});

// Under "Members" the panel names the room, a channel by name with no "#" and a group by its title.
// How many are in it stands once, beside the list's own heading.
describe("the room's name and count", () => {
    test("names a channel, its members counted beside their heading and its leaders beside theirs", () => {
        const w = draw({ memberCount: 42, hasMore: true });

        expect(text(w, "panel-subtitle")).toBe("young-adults");
        expect(all(w, "members-section")).toEqual(["Leaders 2", "Members 40"]);
    });

    test("names a group, its people counted beside theirs", () => {
        const w = draw({ channelName: "Hike planning", isChannel: false, memberCount: 9, members: [tom, anna], hasMore: true });

        expect(text(w, "panel-subtitle")).toBe("Hike planning");
        expect(all(w, "members-section")).toEqual(["In this conversation 9"]);
    });

    test("counts a large room the way the page writes numbers", () => {
        const w = draw({ memberCount: 13536, hasMore: true });

        expect(all(w, "members-section")).toEqual(["Leaders 2", `Members ${(13534).toLocaleString()}`]);
    });

    test("counts the rows themselves once they are all in, whatever the room's facts say", () => {
        expect(all(draw({ memberCount: 42 }), "members-section")).toEqual(["Leaders 2", "Members 3"]);
    });
});

// Changing who is in the room. Where Rock lets the reader manage the room's people, an Add people
// button is pinned to the panel's foot under the list, there from the first frame and under a
// query too (a group of nine keeps it disabled, "Full, 9 of 9" under it), and each other row
// gains a More menu: Details (the full profile, never the Rock page), Message where the person can be messaged, then Remove, or for a
// leader's row seen by someone who is not a Chat Administrator, a lock note in Remove's place. A
// row being removed dims with "Removing"; a refusal shows under the row in the door's words with a
// dismiss X.
//
//   props += canManageMembers: boolean, isChatAdministrator: boolean,
//            removals: Record<string, { kind: "removing" } | { kind: "refused", text, isStale }>
//   emits += addPeople, remove(personAliasGuid), dismissRemoval(personAliasGuid)
//   marks += members-foot, members-add, members-add-full (the full group's reason), member-more, member-removing, member-refusal,
//            member-refusal-dismiss; the menu's items by data-key (profile, message, remove) and
//            its menu-note

/** The open menu's items, as a person reads them. */
const menuItems = (): string[] => Array.from(document.querySelectorAll("[role='menuitem']")).map(e => read(e));

async function openMenu(w: VueWrapper, index: number): Promise<void> {
    await w.findAll("[data-testid='member-more']")[index].trigger("click");
    await nextTick();
}

describe("Add people", () => {
    /** The panel's foot: the Add people button pinned under the list. */
    const foot = (w: VueWrapper): ReturnType<VueWrapper["get"]> => w.get("[data-testid='members-foot']");

    test("is a button pinned to the panel's foot, under the list, that asks for the dialog", async () => {
        const w = draw({ canManageMembers: true });

        const button = foot(w).get("[data-testid='members-add']");
        expect(button.element.tagName).toBe("BUTTON");
        expect(read(button.element)).toBe("Add people");
        expect(w.get("[data-testid='members-panel']").find("[data-testid='members-add']").exists()).toBe(false);

        await button.trigger("click");
        expect(w.emitted("addPeople")).toHaveLength(1);
    });

    test("stands from the first frame while the first page loads, and under a query, so it never arrives late", () => {
        const loading = draw({ canManageMembers: true, isLoading: true, members: [] });
        expect(loading.find("[data-testid='member-skeleton']").exists()).toBe(true);
        expect(foot(loading).find("[data-testid='members-add']").exists()).toBe(true);
        wrapper?.unmount();

        const searching = draw({ canManageMembers: true, query: "an", searchStatus: "answered" });
        expect(foot(searching).find("[data-testid='members-add']").exists()).toBe(true);
    });

    test("holds its place, drawing nothing in it, while Rock has not said whether the reader may add; the list is drawn meanwhile", async () => {
        const w = draw({ isAddPending: true });

        expect(w.find("[data-testid='member-skeleton']").exists()).toBe(false);
        expect(w.findAll("[data-testid='member-row']").length).toBeGreaterThan(0);
        expect(foot(w).classes()).toContain("is-reserved");
        expect(foot(w).find("[data-testid='members-add']").exists()).toBe(false);

        await w.setProps({ isAddPending: false, canManageMembers: true });
        expect(foot(w).classes()).not.toContain("is-reserved");
        expect(foot(w).find("[data-testid='members-add']").exists()).toBe(true);
    });

    test("holds no place where the list failed, though Rock has not answered", () => {
        expect(draw({ isAddPending: true, error: { code: "net.offline", severity: "failed", text: "Offline" } }).find("[data-testid='members-foot']").exists()).toBe(false);
    });

    test("is not offered to someone who may not add, nor where the list failed", () => {
        expect(draw().find("[data-testid='members-foot']").exists()).toBe(false);
        wrapper?.unmount();

        expect(draw({ canManageMembers: true, error: { code: "rpc.transport", severity: "failed" }, members: [] }).find("[data-testid='members-foot']").exists()).toBe(false);
    });

    test("a full group keeps the button, disabled, with Full, 9 of 9 under it as its description", async () => {
        const w = draw({ canManageMembers: true, isChannel: false, channelName: "Hike planning", memberCount: 9, members: [anna, self] });

        const button = foot(w).get("[data-testid='members-add']");
        expect(button.attributes("aria-disabled")).toBe("true");
        const hint = foot(w).get("[data-testid='members-add-full']");
        expect(read(hint.element)).toBe("Full, 9 of 9");
        expect(button.attributes("aria-describedby")).toBe(hint.attributes("id"));

        // Still reachable by the keyboard, so the reason is heard, but it asks for nothing.
        expect(button.attributes("disabled")).toBeUndefined();
        await button.trigger("click");
        expect(w.emitted("addPeople")).toBeUndefined();
    });

    test("a group with room to spare says nothing under it", () => {
        const w = draw({ canManageMembers: true, isChannel: false, channelName: "Hike planning", memberCount: 8, members: [anna, self] });

        expect(foot(w).get("[data-testid='members-add']").attributes("aria-disabled")).toBeUndefined();
        expect(foot(w).find("[data-testid='members-add-full']").exists()).toBe(false);
    });
});

describe("the row menu", () => {
    test("offers no More to someone who may not manage the room", () => {
        expect(draw().find("[data-testid='member-more']").exists()).toBe(false);
    });

    test("a manager's More on another person's row offers Details, Message, then Remove from the channel", async () => {
        const w = draw({ canManageMembers: true, isChatAdministrator: true });

        const mores = w.findAll("[data-testid='member-more']");
        expect(mores.map(m => m.attributes("aria-label"))).toEqual(["More for Tom Hale", "More for Grace Kim", "More for Anna Reyes", "More for Ben Okafor"]);

        await openMenu(w, 2);
        expect(menuItems()).toEqual(["Details", "Message", "Remove from young-adults"]);
        expect(document.querySelector("[data-key='remove']")?.classList.contains("is-danger")).toBe(true);
    });

    test("leaves out Message where the person cannot be messaged, and a group says this conversation", async () => {
        const w = draw({ canManageMembers: true, isChannel: false, channelName: "Hike planning", members: [ben, anna, self] });

        await openMenu(w, 0);
        expect(menuItems()).toEqual(["Details", "Remove from this conversation"]);
    });

    test("each item asks for what it says", async () => {
        const w = draw({ canManageMembers: true });

        await openMenu(w, 2);
        document.querySelector<HTMLElement>("[data-key='profile']")!.click();
        const row = w.findAll("[data-testid='member-row']").find(item => item.get("[data-testid='member-who']").attributes("data-person") === anna.person_alias_guid)!;
        const asked = w.emitted("person") as Array<[string, HTMLElement, HTMLElement]>;
        expect(asked).toHaveLength(1);
        expect(asked[0][0]).toBe(anna.person_alias_guid);
        expect(asked[0][1]).toBe(row.get("[data-testid='member-who']").element);
        expect(asked[0][2]).toBe(row.get(".chat-pile").element);

        await openMenu(w, 2);
        document.querySelector<HTMLElement>("[data-key='message']")!.click();
        expect(w.emitted("message")).toEqual([[anna.person_alias_guid]]);

        await openMenu(w, 2);
        document.querySelector<HTMLElement>("[data-key='remove']")!.click();
        expect(w.emitted("remove")).toEqual([[anna.person_alias_guid]]);
    });

    test("a leader's row seen by someone who is not a Chat Administrator shows the lock note in Remove's place", async () => {
        const w = draw({ canManageMembers: true, isChatAdministrator: false });

        await openMenu(w, 0);
        expect(menuItems()).toEqual(["Details", "Message"]);
        expect(document.querySelector("[data-key='remove']")).toBeNull();
        expect(read(document.querySelector("[data-testid='menu-note']")!)).toBe("Only Chat Administrators can remove a leader");
    });

    test("a Chat Administrator may remove a leader", async () => {
        const w = draw({ canManageMembers: true, isChatAdministrator: true });

        await openMenu(w, 0);
        expect(menuItems()).toEqual(["Details", "Message", "Remove from young-adults"]);
        expect(document.querySelector("[data-testid='menu-note']")).toBeNull();
    });
});

describe("removing a row", () => {
    test("a row being removed dims, says Removing, and offers nothing else", () => {
        const w = draw({ canManageMembers: true, removals: { [anna.person_alias_guid]: { kind: "removing" } } });

        const row = w.findAll("[data-testid='member-row']")[2];
        expect(row.get(".chat-lrow").classes()).toContain("is-dimmed");
        expect(read(row.get("[data-testid='member-removing']").element)).toBe("Removing");
        expect(row.find("[data-testid='member-more']").exists()).toBe(false);
        expect(row.find("[data-testid='member-message']").exists()).toBe(false);
    });

    test("says the removal through the chat's one voice, the row's Removing no live region", async () => {
        const w = draw({ canManageMembers: true });
        await w.setProps({ removals: { [anna.person_alias_guid]: { kind: "removing" } } });

        expect(await said("polite")).toBe("Removing Anna Reyes");
        expect(w.get("[data-testid='member-removing']").attributes("role")).toBeUndefined();
    });

    test("a refusal shows under the row in the door's words, and its X dismisses it", async () => {
        const text = "Couldn't remove Anna. Try again in a moment.";
        const w = draw({ canManageMembers: true, removals: { [anna.person_alias_guid]: { kind: "refused", text, isStale: false } } });

        const refusal = w.findAll("[data-testid='member-row']")[2].get("[data-testid='member-refusal']");
        expect(read(refusal.element)).toBe(text);
        // said at once through the chat's one voice, the row's sentence no live region of its own
        expect(refusal.attributes("role")).toBeUndefined();
        expect(await said("assertive")).toBe(text);

        await refusal.get("[data-testid='member-refusal-dismiss']").trigger("click");
        expect(w.emitted("dismissRemoval")).toEqual([[anna.person_alias_guid]]);
    });

    test("once a removed row leaves, focus moves to the row after it", async () => {
        const w = draw({ canManageMembers: true });
        (w.findAll("[data-testid='member-who']")[2].element as HTMLElement).focus();

        await w.setProps({ removals: { [anna.person_alias_guid]: { kind: "removing" } } });
        await w.setProps({ removals: {}, members: [tom, grace, ben, self] });
        await nextTick();

        expect(document.activeElement?.getAttribute("data-person")).toBe(ben.person_alias_guid);
    });

    test("an in-place removal change remembers the next row before the removed row leaves", async () => {
        const removals = reactive<Record<string, { kind: "removing" }>>({});
        const w = draw({ canManageMembers: true, removals });
        (w.findAll("[data-testid='member-who']")[2].element as HTMLElement).focus();

        // The roster keeps this dictionary and mutates its entries while a door is running.
        removals[anna.person_alias_guid] = { kind: "removing" };
        await nextTick();
        delete removals[anna.person_alias_guid];
        await w.setProps({ members: [tom, grace, ben, self] });
        await nextTick();

        expect(document.activeElement?.getAttribute("data-person")).toBe(ben.person_alias_guid);
    });

    test("filtering keeps focus after a removal ends with its member still present", async () => {
        const removals = reactive<Record<string, { kind: "removing" }>>({});
        const w = draw({ canManageMembers: true, removals });
        removals[tom.person_alias_guid] = { kind: "removing" };
        await nextTick();

        // A last-leader answer returns to its replacement dialog without removing the row.
        delete removals[tom.person_alias_guid];
        await nextTick();
        const filter = w.get("[data-testid='members-filter']").element as HTMLInputElement;
        filter.focus();
        expect(document.activeElement).toBe(filter);
        await w.setProps({ query: "Grace", searchStatus: "searching", members: [grace] });
        await nextTick();

        expect(document.activeElement).toBe(filter);
    });
});

// The roster waterfalls in when the panel opens with its first page, as the threads and mentions
// lists do: one row after another through Leaders and then Members. A filter, a later page and
// a removal never play it.
describe("the roster's entrance", () => {
    function entered(w: VueWrapper): { isEntering: boolean, order: string[] } {
        return {
            isEntering: w.get(".chat-panel-body").classes().includes("is-entering"),
            order: w.findAll("[data-testid='member-row']").map(r => r.classes().includes("chat-enter") ? (r.element as HTMLElement).style.getPropertyValue("--chat-enter-at") : "none")
        };
    }

    test("the first page's rows rise in, in order through both sections", async () => {
        const w = draw({ isLoading: true, members: [] });
        expect(entered(w).isEntering).toBe(false);

        await w.setProps({ isLoading: false, members: [tom, grace, anna, ben, self] });
        expect(entered(w)).toEqual({ isEntering: true, order: ["0", "1", "2", "3", "4"] });
    });

    test("a filter's rows that were not on the first page do not rise in", async () => {
        const w = draw({ members: [tom, grace] });

        await w.setProps({ query: "an", members: [anna, ben] });
        expect(w.findAll("[data-testid='member-row']").map(r => r.attributes("data-chat-settled") !== undefined)).toEqual([true, true]);
    });

    test("a first page that failed and was tried again rises in once it lands", async () => {
        const w = draw({ isLoading: false, members: [], error: { code: "rpc.transport", severity: "failed" } });

        await w.setProps({ isLoading: true, error: null });
        await w.setProps({ isLoading: false, members: [tom, anna] });
        expect(entered(w).isEntering).toBe(true);
    });
});

describe("a row's actions follow the pointer as the message action bar does", () => {
    // The Message button fades in once the pointer has rested on a row, passes at once from row to
    // row as the pointer sweeps down the list, and fades out a moment after it leaves the rows.
    beforeEach(() => {
        jest.useFakeTimers();
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    const hotRows = (w: VueWrapper): number[] => w.findAll("[data-testid='member-row'] .chat-lrow").flatMap((r, i) => r.classes().includes("is-held") ? [i] : []);
    const isInstant = (w: VueWrapper): boolean => w.get("[data-testid='member-row'] .chat-lrow").classes().includes("is-instant");

    async function over(w: VueWrapper, index: number): Promise<void> {
        await w.findAll("[data-testid='member-who']")[index].element.dispatchEvent(new Event("pointerover", { bubbles: true }));
        jest.advanceTimersByTime(150);
        await nextTick();
    }

    test("shows on the row the pointer rests on, with a fade", async () => {
        const w = draw();

        await over(w, 1);

        expect(hotRows(w)).toEqual([1]);
        expect(isInstant(w)).toBe(false);
    });

    test("shows nothing before the pointer has rested", async () => {
        const w = draw();

        w.findAll("[data-testid='member-who']")[1].element.dispatchEvent(new Event("pointerover", { bubbles: true }));
        jest.advanceTimersByTime(149);
        await nextTick();

        expect(hotRows(w)).toEqual([]);
    });

    test("moves to the next row at once, with no fade", async () => {
        const w = draw();
        await over(w, 1);

        w.findAll("[data-testid='member-who']")[2].element.dispatchEvent(new Event("pointerover", { bubbles: true }));
        await nextTick();

        expect(hotRows(w)).toEqual([2]);
        expect(isInstant(w)).toBe(true);
    });

    test("fades out a moment after the pointer leaves the rows, and fades in again on the next rest", async () => {
        const w = draw();
        await over(w, 1);

        w.get("[data-testid='members-panel']").element.dispatchEvent(new Event("pointerleave"));
        jest.advanceTimersByTime(219);
        await nextTick();
        expect(hotRows(w)).toEqual([1]);

        jest.advanceTimersByTime(1);
        await nextTick();
        expect(hotRows(w)).toEqual([]);
        expect(isInstant(w)).toBe(false);

        await over(w, 3);
        expect(hotRows(w)).toEqual([3]);
        expect(isInstant(w)).toBe(false);
    });

    test("leaving the panel with a rest or a grace pending leaves no timer behind", async () => {
        const w = draw();

        w.findAll("[data-testid='member-who']")[1].element.dispatchEvent(new Event("pointerover", { bubbles: true }));
        expect(jest.getTimerCount()).toBeGreaterThan(0);
        w.unmount();
        expect(jest.getTimerCount()).toBe(0);

        const shown = draw();
        await over(shown, 1);
        shown.get("[data-testid='members-panel']").element.dispatchEvent(new Event("pointerleave"));
        expect(jest.getTimerCount()).toBeGreaterThan(0);
        shown.unmount();
        expect(jest.getTimerCount()).toBe(0);
    });

    test("a touch shows nothing, since a phone's actions are always there", async () => {
        const w = draw();
        const touch = Object.assign(new Event("pointerover", { bubbles: true }), { pointerType: "touch" });

        w.findAll("[data-testid='member-who']")[1].element.dispatchEvent(touch);
        jest.advanceTimersByTime(150);
        await nextTick();

        expect(hotRows(w)).toEqual([]);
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

    const annaOnline = member("Anna", "Reyes", { person_alias_guid: statusAnna.toUpperCase() });
    const benBusy = member("Ben", "Okafor", { person_alias_guid: statusBen, is_leader: true });
    const carlNone = member("Carl", "Ngata", { person_alias_guid: statusCarl });
    const her = member("Ted", "Decker", { person_alias_guid: viewer });

    function rowFor(w: VueWrapper, alias: string): ReturnType<VueWrapper["get"]> {
        return w.findAll("[data-testid='member-row']").find(row => row.get("[data-testid='member-who']").attributes("data-person")?.toLowerCase() === alias)!;
    }

    test("each row draws its person's badge from the store and the words after the name, before you and leader", () => {
        const w = draw({ members: [annaOnline, benBusy, carlNone, her], personAliasGuid: viewer });

        expect(badgesIn(rowFor(w, statusAnna).element)).toEqual([{ state: "online", isMoving: false }]);
        expect(badgesIn(rowFor(w, statusBen).element).map(badge => badge.state)).toEqual(["busy"]);
        expect(badgesIn(rowFor(w, statusCarl).element)).toEqual([]);
        expect(rowFor(w, statusBen).get("[data-testid='member-who']").attributes("aria-label")).toBe("Ben Okafor, busy, leader. View profile");
        expect(rowFor(w, viewer).get("[data-testid='member-who']").attributes("aria-label")).toBe("Ted Decker, online, you. View profile");
    });

    test("her own row draws her own face, and nothing under Appear offline, as everyone else sees her", async () => {
        const w = draw({ members: [annaOnline, her], personAliasGuid: viewer });
        expect(badgesIn(rowFor(w, viewer).element).map(badge => badge.state)).toEqual(["online"]);

        status.mine.value = { busy_until: null, appear_offline: true };
        await afterFades();

        expect(badgesIn(rowFor(w, viewer).element)).toEqual([]);
        expect(rowFor(w, viewer).get("[data-testid='member-who']").attributes("aria-label")).toBe("Ted Decker, you. View profile");
    });

    test("a panel of 150 drawn again with no status changed draws none of its badges again", async () => {
        const people = Array.from({ length: 150 }, (_, i) => member("Person", `${i}`, { person_alias_guid: `b0000000-0000-4000-8000-${String(i).padStart(12, "0")}` }));
        status.tell(Object.fromEntries(people.map(person => [person.person_alias_guid, online()])));
        const w = draw({ members: people, personAliasGuid: viewer });
        const badges = w.findAllComponents(StatusBadge);
        expect(badges).toHaveLength(150);
        let renders = 0;
        for (const badge of badges) {
            const instance = badge.vm.$ as unknown as { render: (...args: unknown[]) => unknown };
            const render = instance.render;
            instance.render = function (this: unknown, ...args: unknown[]) {
                renders++;
                return render.apply(this, args);
            };
        }

        w.vm.$forceUpdate();
        await nextTick();

        expect(renders).toBe(0);
        // and a status that changes draws its own badge again
        status.tell({ [people[0].person_alias_guid]: away(1000) });
        await nextTick();
        expect(renders).toBe(1);
    });

    test("rings its badge in the panel's fill and a row's hover", () => {
        // The panel's fill is the members' item, and the hover over it the list row's own.
        expect(styleRules(join(shellFolder, "components/membersPanel.partial.obs"), /^\.chat-mb-row$/).join(";")).toMatch(/--chat-av-ring:\s*var\(--chat-surface\)/);
        expect(styleRules(join(shellFolder, "ui/listRow.partial.obs"), /^\.chat-lrow$/).join(";")).toMatch(/--chat-av-ring-over:\s*var\(--chat-lrow-fill\)/);
    });

    test("rings its badge in a row's hover as the row draws it", () => {
        const states = fillsAndRings(join(shellFolder, "ui/listRow.partial.obs"), /^\.chat-lrow$/);

        expect(states.length).toBeGreaterThan(0);
        expect(states.map(state => state.ring)).toEqual(states.map(state => state.fill));
    });
});

// Every member is drawn on the shared list row: its button is the row's, a removal fades it and
// holds its Removing out, and the panel styles no row of its own nor reaches into one.
describe("the shared list row", () => {
    test("draws each member on the list row, its button the row's", () => {
        const w = draw({ canManageMembers: true, removals: { [anna.person_alias_guid]: { kind: "removing" } } });

        const rows = w.findAll("[data-testid='member-row']");
        const drawn = w.findAllComponents(ListRow);
        expect(drawn).toHaveLength(rows.length);
        expect(rows.every(r => r.get("[data-testid='member-who']").classes().includes("chat-lrow-hit"))).toBe(true);
        expect(drawn[2].props("dimmed")).toBe(true);
        expect(drawn[2].props("actionsShown")).toBe(true);
        expect(drawn[0].props("dimmed")).toBe(false);
    });

    // The quiet Members row the design picked draws a 32px face; the row's height is the list row's.
    test("draws each member's face at 32px", () => {
        const w = draw();

        const faces = w.findAll("[data-testid='member-row']").map(r => r.findComponent(Avatar));
        expect(faces.length).toBeGreaterThan(0);
        expect(faces.every(face => face.props("size") === 32)).toBe(true);
    });

    test("reaches into no part from its styles", () => {
        expect(styleRules(join(shellFolder, "components/membersPanel.partial.obs"), /:deep\(/)).toEqual([]);
    });

    // A section's count is a text badge, so it has the badge's square-ish corner, not a pill.
    test("draws a section's count with the badge corner", () => {
        expect(styleRules(join(shellFolder, "components/membersPanel.partial.obs"), /^\.chat-mb-sec span$/).join(";")).toMatch(/border-radius:\s*var\(--chat-r-badge\)/);
    });
});
