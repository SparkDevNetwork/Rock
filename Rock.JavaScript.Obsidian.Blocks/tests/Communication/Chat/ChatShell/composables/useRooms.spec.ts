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
// Rooms: Browse channels, the facts of each room opened, Join, and the row a previewed room keeps
// in the sidebar.
//
// The directory's search waits 200 ms after typing and drops an answer older than the newest
// query; its filters ask again at once; its next page loads after the last row it holds. A room's
// facts are read on every open and again on that room's membership change, the newest read kept.
// Join goes through Rock's door: joining, then joined, or pending until a sidebar reload shows the
// row as a member, or refused with the door's own sentence, or failed, saying why, with Join to
// press again. A room opened with no
// sidebar row keeps a muted row after the channels, across any sidebar reload, until another
// conversation opens or the reload brings its real row. Leave and a group's Rename go through
// Rock's doors too. Once stopped, nothing more is asked and no answer still on its way reaches the
// screen.
//
// The fakes answer in the platform's and the door's own shapes: chat_get_channel's object,
// chat_list_directory's {channels, total}, and ChatMembershipResultBag's {code, message,
// isPending, personAliasGuid}.
/* eslint-disable @typescript-eslint/naming-convention */
import { ChannelFactsResult, createRooms, DirectoryPageResult, DirectoryRequest, leaveSentence } from "../../../../../src/Communication/Chat/ChatShell/composables/useRooms.partial";
import { searchPause } from "../../../../../src/Communication/Chat/ChatShell/composables/useLatestSearch.partial";
import { MemberRights } from "../../../../../src/Communication/Chat/ChatShell/composables/useMembers.partial";
import { JoinResult } from "../../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";
import { createChannelStore } from "../../../../../src/Communication/Chat/ChatShell/stores/channelStore.partial";
import { ChannelFacts, DirectoryRow, SearchRoom, SidebarRow } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

// #region Fixtures

const volunteers = "c0000001-0000-4000-8000-000000000000";
const outreach = "c0000002-0000-4000-8000-000000000000";
const team = "c0000003-0000-4000-8000-000000000000";
const north = "ca000001-0000-4000-8000-000000000000";

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void, reject: (error: unknown) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    let reject!: (error: unknown) => void;
    const promise = new Promise<T>((res, rej) => {
        resolve = res;
        reject = rej;
    });
    return { promise, resolve, reject };
}

async function settle(): Promise<void> {
    for (let i = 0; i < 20; i++) {
        await Promise.resolve();
    }
}

/** A directory row in the exact shape chat_list_directory answers each channel. */
function directoryRow(channelId: string, name: string, extra: Partial<DirectoryRow> = {}): DirectoryRow {
    return {
        channel_id: channelId,
        name,
        icon_url: null,
        campus_id: null,
        is_member: false,
        can_post_code: null,
        description: `About ${name}`,
        group_type_name: "Serving Team",
        ...extra
    };
}

/** chat_get_channel's answer for a public channel the reader has not joined. */
function facts(channelId: string, name: string, extra: Partial<ChannelFacts> = {}): ChannelFacts {
    return {
        channel_id: channelId,
        name,
        icon_url: null,
        channel_type: "shared",
        is_member: false,
        can_post: false,
        can_post_code: "authz.join_required",
        can_post_reason: "Join this channel to post.",
        max_length: 4000,
        can_leave: false,
        description: `About ${name}`,
        group_type_name: "Serving Team",
        campus_id: null,
        is_public: true,
        member_count: 58,
        leaders: [{ person_alias_guid: "a0000009-0000-4000-8000-000000000000", nick_name: "Nathan", last_name: "Hughes", avatar_url: null }],
        people: [],
        ...extra
    };
}

/** A page of the directory as the platform's limits set it, a size no client would choose. */
const directoryPageSize = 35;

/** A sidebar row in the exact shape chat_get_bootstrap answers. */
function sidebarRow(channelId: string, extra: Partial<SidebarRow> = {}): SidebarRow {
    return {
        channel_id: channelId,
        name: "Room",
        icon_url: null,
        channel_type: "shared",
        is_public: true,
        always_shown: false,
        is_member: true,
        is_favorite: false,
        notify_mode: "all",
        is_leader: false,
        can_mention_all: false,
        last_message_id: 10,
        last_message_at: "2026-10-19T09:00:00Z",
        last_message_type: "text",
        last_sender_nick_name: "Ada",
        last_sender_last_name: "Member",
        last_sender_avatar_url: null,
        last_sender_listed: true,
        last_message_preview: "old",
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
        title: extra.name ?? "Room",
        preview_line: "",
        ...extra
    };
}

/** The door's answer, as ChatMembershipResultBag reaches the browser. */
function door(code: string, message: string | null = null, isPending = false): JoinResult & { personAliasGuid: string | null } {
    return { code, message, isPending, personAliasGuid: code === "ok" ? "a0000001-0000-4000-8000-000000000000" : null };
}

function page(channels: DirectoryRow[], total = channels.length): DirectoryPageResult {
    return { ok: true, page: { channels, total } };
}

/** Rows a, b, c... of one page, named so they sort in the order made. */
function rows(count: number, from = 0): DirectoryRow[] {
    return Array.from({ length: count }, (_, i) => {
        const n = from + i;
        return directoryRow(`d0000000-0000-4000-8000-${String(n).padStart(12, "0")}`, `Room ${String(n).padStart(3, "0")}`);
    });
}

type Setup = {
    rooms: ReturnType<typeof createRooms>;
    channels: ReturnType<typeof createChannelStore>;
    directoryCalls: Array<{ request: DirectoryRequest, answer: Deferred<DirectoryPageResult> }>;
    channelCalls: Array<{ channelId: string, answer: Deferred<ChannelFactsResult> }>;
    joinCalls: Array<{ channelId: string, answer: Deferred<JoinResult> }>;
    leaveCalls: Array<{ channelId: string, answer: Deferred<JoinResult> }>;
    renameCalls: Array<{ channelId: string, name: string, answer: Deferred<JoinResult> }>;
    rightsCalls: Array<{ channelId: string, answer: Deferred<MemberRights> }>;
    reloads: { value: number };
    opened: string[];
    toasts: Array<{ code: string, text: string, icon: string, isOver?: () => boolean }>;
    active: { value: string | null };

    /** What the rooms said through the chat's announcer, in order. */
    said: Array<{ text: string, isAssertive: boolean }>;

    /** What the rooms last said through the chat's announcer, or null before they said anything. */
    lastSaid: () => { text: string, isAssertive: boolean } | null;
};

function setup(options: { isCampusLimited?: boolean } = {}): Setup {
    const directoryCalls: Setup["directoryCalls"] = [];
    const channelCalls: Setup["channelCalls"] = [];
    const joinCalls: Setup["joinCalls"] = [];
    const leaveCalls: Setup["leaveCalls"] = [];
    const renameCalls: Setup["renameCalls"] = [];
    const rightsCalls: Setup["rightsCalls"] = [];
    const reloads = { value: 0 };
    const opened: string[] = [];
    const toasts: Setup["toasts"] = [];
    const active = { value: null as string | null };
    const said: Array<{ text: string, isAssertive: boolean }> = [];
    const channels = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });

    const rooms = createRooms({
        listDirectory: request => {
            const answer = deferred<DirectoryPageResult>();
            directoryCalls.push({ request, answer });
            return answer.promise;
        },
        getChannel: channelId => {
            const answer = deferred<ChannelFactsResult>();
            channelCalls.push({ channelId, answer });
            return answer.promise;
        },
        joinChannel: channelId => {
            const answer = deferred<JoinResult>();
            joinCalls.push({ channelId, answer });
            return answer.promise;
        },
        leaveChannel: channelId => {
            const answer = deferred<JoinResult>();
            leaveCalls.push({ channelId, answer });
            return answer.promise;
        },
        renameConversation: (channelId, name) => {
            const answer = deferred<JoinResult>();
            renameCalls.push({ channelId, name, answer });
            return answer.promise;
        },
        getMemberRights: channelId => {
            const answer = deferred<MemberRights>();
            rightsCalls.push({ channelId, answer });
            return answer.promise;
        },
        reloadSidebar: () => {
            reloads.value++;
        },
        limits: () => ({ directory_page_size: directoryPageSize }),
        openChannel: channelId => {
            opened.push(channelId);
        },
        channels,
        activeChannelId: () => active.value,
        isReadInDoubt: () => false,
        isCampusLimited: options.isCampusLimited ?? false,
        notify: notice => toasts.push(notice),
        announce: (text, politeness) => said.push({ text, isAssertive: politeness === "assertive" })
    });

    const lastSaid = (): { text: string, isAssertive: boolean } | null => said[said.length - 1] ?? null;

    return { rooms, channels, directoryCalls, channelCalls, joinCalls, leaveCalls, renameCalls, rightsCalls, reloads, opened, toasts, active, said, lastSaid };
}

/** Opens Browse channels and answers its first page. */
async function opened(s: Setup, first: DirectoryRow[], total = first.length): Promise<void> {
    s.rooms.openDirectory();
    s.directoryCalls[s.directoryCalls.length - 1].answer.resolve(page(first, total));
    await settle();
}

// #endregion Fixtures

describe("the directory", () => {
    beforeEach(() => {
        jest.useFakeTimers();
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    test("opening it asks the first page at once with no filters, loading until it lands", async () => {
        const s = setup();

        s.rooms.openDirectory();

        expect(s.directoryCalls.map(c => c.request)).toEqual([
            { query: null, campusId: null, wholeChurch: false, notJoined: false, after: null, limit: directoryPageSize }
        ]);
        expect(s.rooms.state.directory).toEqual(expect.objectContaining({ isOpen: true, isLoading: true, rows: [] }));

        s.directoryCalls[0].answer.resolve(page([directoryRow(volunteers, "Volunteers")], 7));
        await settle();

        expect(s.rooms.state.directory).toEqual(expect.objectContaining({ isLoading: false, total: 7 }));
        expect(s.rooms.state.directory.rows.map(r => r.name)).toEqual(["Volunteers"]);
    });

    test("the search waits for 200 ms after the last keystroke, searching meanwhile", async () => {
        const s = setup();
        await opened(s, rows(3));

        s.rooms.setQuery("vol");
        jest.advanceTimersByTime(searchPause - 1);
        expect(s.directoryCalls).toHaveLength(1);
        expect(s.rooms.state.directory.isSearching).toBe(true);

        s.rooms.setQuery("volu");
        jest.advanceTimersByTime(searchPause - 1);
        expect(s.directoryCalls).toHaveLength(1);

        jest.advanceTimersByTime(1);
        expect(s.directoryCalls).toHaveLength(2);
        expect(s.directoryCalls[1].request).toEqual(expect.objectContaining({ query: "volu", after: null }));
        expect(searchPause).toBe(200);
    });

    test("an answer older than the newest query is dropped, whichever lands first", async () => {
        const s = setup();
        await opened(s, rows(3));

        s.rooms.setQuery("v");
        jest.advanceTimersByTime(searchPause);
        s.rooms.setQuery("vo");
        jest.advanceTimersByTime(searchPause);
        const [, older, newer] = s.directoryCalls;

        // the older answer lands first and changes nothing
        older.answer.resolve(page([directoryRow(outreach, "Valley Outreach"), directoryRow(volunteers, "Volunteers")]));
        await settle();
        expect(s.rooms.state.directory.rows.map(r => r.name)).toEqual(["Room 000", "Room 001", "Room 002"]);
        expect(s.rooms.state.directory.isSearching).toBe(true);

        newer.answer.resolve(page([directoryRow(volunteers, "Volunteers")]));
        await settle();
        expect(s.rooms.state.directory.rows.map(r => r.name)).toEqual(["Volunteers"]);
        expect(s.rooms.state.directory.isSearching).toBe(false);
    });

    test("the newer answer landing first is not overwritten by the older one landing after it", async () => {
        const s = setup();
        await opened(s, rows(3));

        s.rooms.setQuery("v");
        jest.advanceTimersByTime(searchPause);
        s.rooms.setQuery("vo");
        jest.advanceTimersByTime(searchPause);
        const [, older, newer] = s.directoryCalls;

        newer.answer.resolve(page([directoryRow(volunteers, "Volunteers")]));
        await settle();
        older.answer.resolve(page([directoryRow(outreach, "Valley Outreach")]));
        await settle();

        expect(s.rooms.state.directory.rows.map(r => r.name)).toEqual(["Volunteers"]);
    });

    test("a query typed after a pause began drops the answer already on its way", async () => {
        const s = setup();
        await opened(s, rows(3));

        s.rooms.setQuery("v");
        jest.advanceTimersByTime(searchPause);
        s.rooms.setQuery("vx");
        s.directoryCalls[1].answer.resolve(page([directoryRow(volunteers, "Volunteers")]));
        await settle();

        expect(s.rooms.state.directory.rows.map(r => r.name)).toEqual(["Room 000", "Room 001", "Room 002"]);
        expect(s.rooms.state.directory.isSearching).toBe(true);
    });

    test("a search that lands announces how many channels it found", async () => {
        const s = setup();
        await opened(s, rows(3));

        s.rooms.setQuery("room");
        jest.advanceTimersByTime(searchPause);
        s.directoryCalls[1].answer.resolve(page(rows(2), 2));
        await settle();
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "2 channels found", isAssertive: false }));

        s.rooms.setQuery("zzz");
        jest.advanceTimersByTime(searchPause);
        s.directoryCalls[2].answer.resolve(page([], 0));
        await settle();
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "No channels found" }));
    });

    test("clearing the search asks again at once, without the pause", async () => {
        const s = setup();
        await opened(s, rows(3));
        s.rooms.setQuery("vol");

        s.rooms.clearQuery();

        expect(s.rooms.state.directory.query).toBe("");
        expect(s.directoryCalls).toHaveLength(2);
        expect(s.directoryCalls[1].request.query).toBeNull();
        jest.advanceTimersByTime(searchPause);
        expect(s.directoryCalls).toHaveLength(2);
    });

    test("each filter asks again at once: one campus, the whole church, not joined", async () => {
        const s = setup();
        await opened(s, rows(3), 7);

        s.rooms.setCampus({ kind: "campus", campusId: north });
        expect(s.directoryCalls[1].request).toEqual(expect.objectContaining({ campusId: north, wholeChurch: false, notJoined: false }));
        s.directoryCalls[1].answer.resolve(page(rows(2), 2));
        await settle();
        expect(s.rooms.state.directory.total).toBe(2);

        s.rooms.setCampus({ kind: "wholeChurch" });
        expect(s.directoryCalls[2].request).toEqual(expect.objectContaining({ campusId: null, wholeChurch: true }));

        s.rooms.setShow("notJoined");
        expect(s.directoryCalls[3].request).toEqual(expect.objectContaining({ campusId: null, wholeChurch: true, notJoined: true }));

        s.rooms.setCampus({ kind: "all" });
        expect(s.directoryCalls[4].request).toEqual(expect.objectContaining({ campusId: null, wholeChurch: false, notJoined: true }));
        expect(s.rooms.state.directory).toEqual(expect.objectContaining({ campus: { kind: "all" }, show: "notJoined" }));
    });

    test("under the church's campus limit the chips give way to its note and no campus is asked for", async () => {
        const s = setup({ isCampusLimited: true });
        await opened(s, rows(3));

        s.rooms.setCampus({ kind: "campus", campusId: north });

        expect(s.rooms.state.directory.isCampusLimited).toBe(true);
        expect(s.directoryCalls).toHaveLength(1);
        expect(s.directoryCalls[0].request).toEqual(expect.objectContaining({ campusId: null, wholeChurch: false }));
    });

    test("the next page starts after the last row held, and a short page is the end", async () => {
        const s = setup();
        await opened(s, rows(directoryPageSize), directoryPageSize + 10);
        expect(s.rooms.state.directory.hasMore).toBe(true);

        void s.rooms.loadMore();
        void s.rooms.loadMore();
        expect(s.directoryCalls).toHaveLength(2);
        expect(s.directoryCalls[1].request).toEqual(expect.objectContaining({ after: rows(directoryPageSize)[directoryPageSize - 1].channel_id }));
        expect(s.rooms.state.directory.isLoadingMore).toBe(true);

        s.directoryCalls[1].answer.resolve(page(rows(10, directoryPageSize), directoryPageSize + 10));
        await settle();

        expect(s.rooms.state.directory.rows).toHaveLength(directoryPageSize + 10);
        expect(s.rooms.state.directory).toEqual(expect.objectContaining({ hasMore: false, isLoadingMore: false }));

        await s.rooms.loadMore();
        expect(s.directoryCalls).toHaveLength(2);
    });

    test("a next page asked under an older query is dropped once the query changes", async () => {
        const s = setup();
        await opened(s, rows(directoryPageSize), 100);

        void s.rooms.loadMore();
        s.rooms.setQuery("room 0");
        s.directoryCalls[1].answer.resolve(page(rows(10, directoryPageSize), 100));
        await settle();

        expect(s.rooms.state.directory.rows).toHaveLength(directoryPageSize);
        expect(s.rooms.state.directory.isLoadingMore).toBe(false);
    });

    test("a first page that fails says so and Try again asks it again", async () => {
        const s = setup();
        s.rooms.openDirectory();
        s.directoryCalls[0].answer.resolve({ ok: false, error: { code: "rpc.transport", severity: "failed" } });
        await settle();

        expect(s.rooms.state.directory).toEqual(expect.objectContaining({ isLoading: false, error: { code: "rpc.transport", severity: "failed" } }));

        void s.rooms.retry();
        expect(s.directoryCalls).toHaveLength(2);
        expect(s.rooms.state.directory.isLoading).toBe(true);
        s.directoryCalls[1].answer.resolve(page(rows(2)));
        await settle();
        expect(s.rooms.state.directory.error).toBeNull();
        expect(s.rooms.state.directory.rows).toHaveLength(2);
    });

    // Its waiting line promised the list would load when chat is back, so chat back reads a first
    // page the connection failed again; one refused with a code of ours is the list's to retry.
    test("chat back reads again a first page the connection failed, and no other", async () => {
        const s = setup();
        s.rooms.openDirectory();
        s.directoryCalls[0].answer.resolve({ ok: false, error: { code: "rpc.timeout", severity: "failed" } });
        await settle();

        s.rooms.resync();
        expect(s.directoryCalls).toHaveLength(2);
        s.directoryCalls[1].answer.resolve(page(rows(2)));
        await settle();
        expect(s.rooms.state.directory.error).toBeNull();
        expect(s.rooms.state.directory.rows).toHaveLength(2);

        s.rooms.resync();
        expect(s.directoryCalls).toHaveLength(2);
    });

    test("a next page that fails keeps the rows and says so", async () => {
        const s = setup();
        await opened(s, rows(directoryPageSize), 100);

        void s.rooms.loadMore();
        s.directoryCalls[1].answer.resolve({ ok: false, error: { code: "rpc.transport", severity: "failed" } });
        await settle();

        expect(s.rooms.state.directory.rows).toHaveLength(directoryPageSize);
        expect(s.rooms.state.directory.moreError).toEqual({ code: "rpc.transport", severity: "failed" });
    });

    test.each([
        ["nothing to browse", (): void => undefined, "none"],
        ["a search alone", (s: Setup): void => s.rooms.clearQuery(), "none"],
        ["a search", (s: Setup): void => {
            s.rooms.setQuery("zzz");
            jest.advanceTimersByTime(searchPause);
        }, "query"],
        ["a search under a campus", (s: Setup): void => {
            s.rooms.setCampus({ kind: "campus", campusId: north });
            s.rooms.setQuery("zzz");
            jest.advanceTimersByTime(searchPause);
        }, "filters"],
        ["not joined", (s: Setup): void => s.rooms.setShow("notJoined"), "allJoined"],
        ["a campus", (s: Setup): void => s.rooms.setCampus({ kind: "campus", campusId: north }), "campus"]
    ])("an empty answer for %s names its empty state", async (_name, act, kind) => {
        const s = setup();
        s.rooms.openDirectory();
        act(s);
        s.directoryCalls[s.directoryCalls.length - 1].answer.resolve(page([], 0));
        await settle();

        expect(s.rooms.state.directory.emptyKind).toBe(kind);
    });

    test("a page with rows has no empty state", async () => {
        const s = setup();
        await opened(s, rows(1));

        expect(s.rooms.state.directory.emptyKind).toBeNull();
    });

    test("opening it again is a fresh visit: no search, no filters, the first page asked again", async () => {
        const s = setup();
        await opened(s, rows(3));
        s.rooms.setCampus({ kind: "wholeChurch" });
        s.rooms.setQuery("vol");
        s.rooms.closeDirectory();

        s.rooms.openDirectory();

        expect(s.rooms.state.directory).toEqual(expect.objectContaining({ query: "", campus: { kind: "all" }, show: "all", isLoading: true, rows: [] }));
        expect(s.directoryCalls[s.directoryCalls.length - 1].request).toEqual(expect.objectContaining({ query: null, campusId: null, wholeChurch: false, notJoined: false }));
        // the search typed before closing never goes out
        jest.advanceTimersByTime(searchPause);
        expect(s.directoryCalls.filter(c => c.request.query === "vol")).toHaveLength(0);
    });

    test("an answer still on its way when the directory closes is dropped", async () => {
        const s = setup();
        s.rooms.openDirectory();
        s.rooms.closeDirectory();

        s.directoryCalls[0].answer.resolve(page(rows(3)));
        await settle();

        expect(s.rooms.state.directory.rows).toEqual([]);
        expect(s.rooms.state.directory.isOpen).toBe(false);
    });
});

describe("a room's facts", () => {
    test("are read when a conversation opens and kept for each conversation", async () => {
        const s = setup();

        void s.rooms.channelOpened(volunteers);
        void s.rooms.channelOpened(team);
        expect(s.channelCalls.map(c => c.channelId)).toEqual([volunteers, team]);

        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        s.channelCalls[1].answer.resolve({ ok: true, facts: facts(team, "Tech Team", { is_member: true, member_count: 12 }) });
        await settle();

        expect(s.rooms.factsOf(volunteers)).toEqual(facts(volunteers, "Volunteers"));
        expect(s.rooms.factsOf(team)?.member_count).toBe(12);
        expect(s.rooms.factsOf(outreach)).toBeNull();
    });

    test("are read again on every open, and again on that room's membership change", async () => {
        const s = setup();
        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();

        void s.rooms.channelOpened(volunteers);
        s.rooms.roomChanged(volunteers);
        s.rooms.roomChanged(outreach);

        expect(s.channelCalls.map(c => c.channelId)).toEqual([volunteers, volunteers, volunteers]);
    });

    test("an older read answering after a newer one is dropped", async () => {
        const s = setup();
        void s.rooms.channelOpened(volunteers);
        s.rooms.roomChanged(volunteers);
        const [older, newer] = s.channelCalls;

        newer.answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers", { is_member: true, member_count: 59 }) });
        await settle();
        older.answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();

        expect(s.rooms.factsOf(volunteers)).toEqual(expect.objectContaining({ is_member: true, member_count: 59 }));
    });

    test("a read that fails keeps the facts already held", async () => {
        const s = setup();
        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();

        s.rooms.roomChanged(volunteers);
        s.channelCalls[1].answer.resolve({ ok: false, error: { code: "rpc.transport", severity: "failed" } });
        await settle();

        expect(s.rooms.factsOf(volunteers)?.name).toBe("Volunteers");
    });
});

describe("a previewed room", () => {
    test("opened with no sidebar row joins the sidebar after the channels as a room not joined, from its facts", async () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(team, { name: "Tech Team" })]);
        s.active.value = volunteers;

        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();

        expect(s.channels.rows.map(r => r.channel_id)).toEqual([team, volunteers]);
        expect(s.channels.rows[1]).toEqual(expect.objectContaining({ name: "Volunteers", is_member: false, is_public: true, channel_type: "shared", is_unread: false, mention_count: 0 }));
        // Chat has no announcements, so the row carries no right to post one.
        expect(s.channels.rows[1]).not.toHaveProperty("can_post_announcements");
        expect(s.channels.previewChannelId).toBe(volunteers);
    });

    test("whose facts land after the person moved on puts no row in the sidebar", async () => {
        const s = setup();
        s.active.value = volunteers;
        void s.rooms.channelOpened(volunteers);
        s.active.value = team;

        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();

        expect(s.channels.rows).toEqual([]);
    });

    test("opened from a directory row shows its row at once, before its facts", async () => {
        jest.useFakeTimers();
        const s = setup();
        await opened(s, [directoryRow(volunteers, "Volunteers"), directoryRow(team, "Tech Team", { is_member: true })]);
        jest.useRealTimers();

        s.rooms.previewRoom(volunteers);

        expect(s.channels.rows).toEqual([expect.objectContaining({ channel_id: volunteers, name: "Volunteers", is_member: false, description: "About Volunteers" })]);

        // a room the person is in has a row of its own to come, so it is not previewed
        s.rooms.previewRoom(team);
        expect(s.channels.rows.map(r => r.channel_id)).toEqual([volunteers]);
    });

    test("a room with a sidebar row is not previewed again", async () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(volunteers, { name: "Volunteers", is_member: false, always_shown: true })]);
        s.active.value = volunteers;

        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();

        expect(s.channels.rows).toHaveLength(1);
        expect(s.channels.previewChannelId).toBeNull();
    });

    test("is kept across a sidebar reload that does not hold it, and ends when the reload brings its row", async () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(team)]);
        s.active.value = volunteers;
        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();

        // a reload asked before the room was opened answers without it
        s.channels.setSidebar([sidebarRow(team)]);
        expect(s.channels.rows.map(r => r.channel_id)).toEqual([team, volunteers]);

        s.channels.setSidebar([sidebarRow(team), sidebarRow(volunteers, { name: "Volunteers" })]);
        expect(s.channels.rows.map(r => r.channel_id)).toEqual([team, volunteers]);
        expect(s.channels.rows[1].is_member).toBe(true);
        expect(s.channels.previewChannelId).toBeNull();
    });

    test("ends when another conversation opens, and stays while its own is shown", async () => {
        const s = setup();
        s.active.value = volunteers;
        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();

        s.rooms.conversationShown(volunteers);
        expect(s.channels.rows).toHaveLength(1);

        s.rooms.conversationShown(team);
        expect(s.channels.rows).toEqual([]);
        expect(s.channels.previewChannelId).toBeNull();
    });

    test("ends when a draft or nothing takes the conversation's place", async () => {
        const s = setup();
        s.active.value = volunteers;
        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();

        s.rooms.conversationShown(null);

        expect(s.channels.rows).toEqual([]);
    });
});

// The platform lists a direct message only once a message is written in it, so the conversation a
// first message is starting opens with no row of its own.
describe("a direct message not yet written in", () => {
    const started = "d0000005-0000-4000-8000-000000000000";
    const bo = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Bo", last_name: "Picked", avatar_url: null };
    const cy = { person_alias_guid: "a0000003-0000-4000-8000-000000000000", nick_name: "Cy", last_name: "Second", avatar_url: null };
    const dmFacts = (people: typeof bo[]): ChannelFacts => facts(started, "", {
        name: null, channel_type: "dm", is_member: true, is_public: false, can_post: true, can_post_code: null, can_post_reason: null, max_length: 5000,
        leaders: [], people: people.map(person => ({ ...person, details: null }))
    });

    test("opens on a stand-in titled as New message titled it, held for the header but not listed", () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(team)]);

        s.rooms.conversationStarted(started, [bo]);

        expect(s.channels.rows.find(r => r.channel_id === started)).toEqual(expect.objectContaining({ title: "Bo Picked", room_kind: "person", is_member: true, channel_type: "dm", dm_other_count: 1 }));
        expect(s.channels.listed.map(r => r.channel_id)).toEqual([team]);

        const group = setup();
        group.rooms.conversationStarted(started, [bo, cy]);
        expect(group.channels.rows).toEqual([expect.objectContaining({ title: "Bo and Cy", room_kind: "group", dm_other_count: 2 })]);
        expect(group.channels.listed).toEqual([]);
    });

    test("takes what its facts say once they land, and one opened with no row by a link stands in from its facts alone", async () => {
        const s = setup();
        s.active.value = started;
        s.rooms.conversationStarted(started, [bo]);

        void s.rooms.channelOpened(started);
        s.channelCalls[0].answer.resolve({ ok: true, facts: dmFacts([bo]) });
        await settle();
        expect(s.channels.rows).toEqual([expect.objectContaining({ title: "Bo Picked", room_kind: "person", max_length: 5000, can_post: true })]);
        expect(s.channels.listed).toEqual([]);

        const linked = setup();
        linked.active.value = started;
        void linked.rooms.channelOpened(started);
        linked.channelCalls[0].answer.resolve({ ok: true, facts: dmFacts([bo, cy]) });
        await settle();
        expect(linked.channels.rows).toEqual([expect.objectContaining({ title: "Bo and Cy", room_kind: "group" })]);
        expect(linked.channels.listed).toEqual([]);
    });

    test("a conversation the sidebar holds is never stood in for", () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(started, { channel_type: "dm", room_kind: "person", title: "Bo Picked" })]);

        s.rooms.conversationStarted(started, [bo]);

        expect(s.channels.rows).toHaveLength(1);
        expect(s.channels.previewChannelId).toBeNull();
    });

    test("a leave lands on a listed room, never on the stand-in after it", async () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(team, { name: "Tech Team" }), sidebarRow(volunteers, { name: "Volunteers" })]);
        s.rooms.conversationStarted(started, [bo]);
        s.active.value = volunteers;

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.opened).toEqual([team]);
    });
});

describe("Join", () => {
    /** A preview of Volunteers open from the directory, with its facts in. */
    async function previewing(): Promise<Setup> {
        jest.useFakeTimers();
        const s = setup();
        await opened(s, [directoryRow(volunteers, "Volunteers"), directoryRow(outreach, "Local Outreach")]);
        jest.useRealTimers();
        s.channels.setSidebar([sidebarRow(team)]);
        s.rooms.previewRoom(volunteers);
        s.rooms.closeDirectory();
        s.active.value = volunteers;
        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();
        return s;
    }

    // The notice is said by the notices' host as it is drawn, so the rooms say nothing beside it.
    test("joining, then joined: the toast names the room, said once by the notice alone, and the room's rows turn member", async () => {
        const s = await previewing();

        void s.rooms.join(volunteers);
        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joining" });
        expect(s.joinCalls.map(c => c.channelId)).toEqual([volunteers]);

        s.joinCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joined", isFresh: true });
        expect(s.toasts).toEqual([{ code: "room.joined", text: "Joined Volunteers", icon: "check" }]);
        expect(s.said).toEqual([]);
        expect(s.rooms.state.directory.rows.find(r => r.channel_id === volunteers)?.is_member).toBe(true);
        expect(s.channels.rows.find(r => r.channel_id === volunteers)?.is_member).toBe(true);
        expect(s.rooms.factsOf(volunteers)?.is_member).toBe(true);

        // what the room now allows is read again
        expect(s.channelCalls.map(c => c.channelId)).toEqual([volunteers, volunteers]);
    });

    test("joined while Browse channels is open, whose footer and row say so, it is spoken and draws no notice", async () => {
        const s = await previewing();
        await opened(s, [directoryRow(volunteers, "Volunteers")]);

        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joined", isFresh: true });
        expect(s.toasts).toEqual([]);
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "Joined Volunteers" }));
    });

    test("a second press while joining asks the door once", async () => {
        const s = await previewing();

        void s.rooms.join(volunteers);
        void s.rooms.join(volunteers);

        expect(s.joinCalls).toHaveLength(1);
    });

    test("pending says it is finishing up until the sidebar reload shows the room as a member", async () => {
        const s = await previewing();
        void s.rooms.join(outreach);
        s.joinCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        expect(s.rooms.joinOf(outreach)).toEqual({ kind: "pending" });
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "You're in Local Outreach. It can take a few seconds to show up." }));
        expect(s.toasts).toEqual([]);

        // a reload that does not hold the room yet leaves it pending
        s.channels.setSidebar([sidebarRow(team)]);
        s.rooms.sidebarLoaded();
        expect(s.rooms.joinOf(outreach)).toEqual({ kind: "pending" });

        // the reload membership.changed asks shows the row as a member
        s.channels.setSidebar([sidebarRow(team), sidebarRow(outreach, { name: "Local Outreach" })]);
        s.rooms.sidebarLoaded();

        expect(s.rooms.joinOf(outreach)).toEqual({ kind: "joined", isFresh: true });
        expect(s.toasts).toEqual([{ code: "room.joined", text: "Joined Local Outreach", icon: "check" }]);
        expect(s.rooms.isMember(outreach)).toBe(true);
    });

    test("a pending join of the room on screen keeps its preview not joined until the reload brings its row", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        expect(s.channels.rows.find(r => r.channel_id === volunteers)?.is_member).toBe(false);

        s.channels.setSidebar([sidebarRow(team), sidebarRow(volunteers, { name: "Volunteers" })]);
        s.rooms.sidebarLoaded();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joined", isFresh: true });
        expect(s.channels.rows.filter(r => r.channel_id === volunteers)).toEqual([expect.objectContaining({ is_member: true })]);
    });

    test("refused shows the door's own sentence, announced assertively, and the door is not asked again", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("door.not_allowed", "Tech Team is full right now. Ask Nathan Hughes about joining."));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "refused", text: "Tech Team is full right now. Ask Nathan Hughes about joining." });
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "Tech Team is full right now. Ask Nathan Hughes about joining.", isAssertive: true }));
        expect(s.channels.rows.find(r => r.channel_id === volunteers)?.is_member).toBe(false);

        void s.rooms.join(volunteers);
        expect(s.joinCalls).toHaveLength(1);
    });

    test("refused without a sentence says the person can't join", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("door.not_found", null));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "refused", text: "You can't join this channel." });
    });

    // Whether chat reaches its server is the connection owner's to decide and say: Join always asks
    // its door, and one not reached says Join's own words.
    test("a door that cannot be reached says Join's own words politely, never that the person is offline, and Join may be pressed again", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.reject(new Error("network"));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "failed", text: "Couldn't join. Try again in a moment." });
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "Couldn't join. Try again in a moment.", isAssertive: false }));

        void s.rooms.join(volunteers);
        expect(s.joinCalls).toHaveLength(2);
    });

    test("Rock failing to answer while online is a failure to press Join again after, not a refusal", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("door.unavailable", "An error occurred."));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "failed", text: "Couldn't join. Try again in a moment." });
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "Couldn't join. Try again in a moment.", isAssertive: false }));

        void s.rooms.join(volunteers);
        expect(s.joinCalls).toHaveLength(2);
    });

    // Rock answers so where another join of the same person held it up, with no sentence of its own.
    test("a join Rock could not do now is a failure to press Join again after, not a refusal", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("rpc.unavailable"));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "failed", text: "Couldn't join. Try again in a moment." });

        void s.rooms.join(volunteers);
        expect(s.joinCalls).toHaveLength(2);
    });

    // Moved from the join bar, which spoke a join's news itself before the chat had one voice.
    test("the same failure again is said again, each time it happens, whichever view is open", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("door.unavailable", "An error occurred."));
        await settle();
        void s.rooms.join(volunteers);
        s.joinCalls[1].answer.resolve(door("door.unavailable", "An error occurred."));
        await settle();

        expect(s.said.map(one => one.text)).toEqual(["Couldn't join. Try again in a moment.", "Couldn't join. Try again in a moment."]);
    });

    // No answer at all may be the connection, which the owner decides; to the room it is the
    // same as an answer without the door's result, never a refusal.
    test("a door that never answered is a failure to press Join, Leave or Rename again after, not a refusal", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("door.unreachable"));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "failed", text: "Couldn't join. Try again in a moment." });
        void s.rooms.join(volunteers);
        expect(s.joinCalls).toHaveLength(2);
    });

    test("a door that throws while online says to try again, not that the person is offline", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.reject(new Error("server"));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "failed", text: "Couldn't join. Try again in a moment." });
    });

    // Rock can save a join and its answer be lost, so what the platform says of the person decides,
    // not the last answer.
    describe("the platform says the person is in", () => {
        /** The platform's sidebar with the room in it, as a reload brings it. */
        function listed(s: Setup): void {
            s.channels.setSidebar([sidebarRow(team), sidebarRow(volunteers, { name: "Volunteers" })]);
            s.rooms.sidebarLoaded();
        }

        const isRowMember = (s: Setup): boolean => s.rooms.isMember(volunteers);

        test.each(["door.unreachable", "door.unavailable", "door.not_allowed"])("after a join answered %s, the room is joined once the sidebar lists it, not before", async code => {
            const s = await previewing();
            void s.rooms.join(volunteers);
            s.joinCalls[0].answer.resolve(door(code, "An error occurred."));
            await settle();

            s.channels.setSidebar([sidebarRow(team)]);
            s.rooms.sidebarLoaded();
            expect(s.rooms.joinOf(volunteers).kind).toMatch(/failed|refused/);

            listed(s);
            expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joined", isFresh: true });
            expect(isRowMember(s)).toBe(true);
            expect(s.toasts).toEqual([{ code: "room.joined", text: "Joined Volunteers", icon: "check" }]);
        });

        test("after a join whose answer was lost, the room is joined once its facts say so", async () => {
            const s = await previewing();
            void s.rooms.join(volunteers);
            s.joinCalls[0].answer.reject(new Error("lost"));
            await settle();

            s.rooms.roomChanged(volunteers);
            s.channelCalls[1].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers", { is_member: true, can_post: true }) });
            await settle();

            expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joined", isFresh: true });
            expect(isRowMember(s)).toBe(true);
        });

        test("before a join's answer is lost, the room is joined and nothing says it failed", async () => {
            const s = await previewing();
            void s.rooms.join(volunteers);
            listed(s);
            expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joining" });

            s.joinCalls[0].answer.reject(new Error("lost"));
            await settle();

            expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joined", isFresh: true });
            expect(s.said).toEqual([]);
        });

        test("with no join asked here, as when joined on another device, the directory's row turns member with no notice", async () => {
            const s = await previewing();
            listed(s);

            expect(isRowMember(s)).toBe(true);
            expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "idle" });
            expect(s.toasts).toEqual([]);
        });
    });

    test("a fresh visit to the directory forgets a join that finished and keeps a refusal", async () => {
        const s = await previewing();
        void s.rooms.join(volunteers);
        void s.rooms.join(outreach);
        s.joinCalls[0].answer.resolve(door("ok"));
        s.joinCalls[1].answer.resolve(door("door.not_allowed", "You can't join this channel."));
        await settle();

        s.rooms.closeDirectory();
        s.rooms.openDirectory();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "idle" });
        expect(s.rooms.joinOf(outreach)).toEqual({ kind: "refused", text: "You can't join this channel." });
    });
});

describe("once stopped", () => {
    test("nothing still on its way reaches the screen and nothing more is asked", async () => {
        jest.useFakeTimers();
        const s = setup();
        s.active.value = volunteers;
        s.rooms.openDirectory();
        s.rooms.setQuery("vol");
        void s.rooms.channelOpened(volunteers);
        void s.rooms.join(volunteers);

        s.rooms.stop();
        jest.advanceTimersByTime(searchPause);
        jest.useRealTimers();

        s.directoryCalls[0].answer.resolve(page(rows(3)));
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        s.joinCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.directoryCalls).toHaveLength(1);
        expect(s.rooms.state.directory.rows).toEqual([]);
        expect(s.rooms.factsOf(volunteers)).toBeNull();
        expect(s.channels.rows).toEqual([]);
        expect(s.toasts).toEqual([]);
        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joining" });

        s.rooms.openDirectory();
        s.rooms.roomChanged(volunteers);
        void s.rooms.channelOpened(volunteers);
        await s.rooms.join(outreach);
        await s.rooms.loadMore();
        expect(s.directoryCalls).toHaveLength(1);
        expect(s.channelCalls).toHaveLength(1);
        expect(s.joinCalls).toHaveLength(1);
    });
});

// The membership doors the details dialog asks: Leave and a group's Rename, each through Rock's
// door and answered in ChatMembershipResultBag's shape. A leave that went through, pending
// included since Rock has made the change, toasts and announces the room by its title and opens
// the next conversation in the sidebar when the one left was on screen. A refusal keeps the door's
// sentence, and the person may ask again.
const group = "c0000004-0000-4000-8000-000000000000";

/** The sidebar as the leave tests hold it: two channels, then a group with no name of its own. */
function sidebarOfThree(s: Setup): void {
    s.channels.setSidebar([
        sidebarRow(team, { name: "Tech Team" }),
        sidebarRow(volunteers, { name: "Volunteers" }),
        sidebarRow(group, { name: null, channel_type: "dm", is_public: false, dm_people: [{ person_alias_guid: "caleb", nick_name: "Caleb", last_name: null, avatar_url: null }, { person_alias_guid: "hannah", nick_name: "Hannah", last_name: null, avatar_url: null }], dm_other_count: 2, room_kind: "group", title: "Caleb and Hannah" })
    ]);
}

describe("Leave", () => {
    test("the sidebar can confirm a leave while its answer is still on the way", async () => {
        const s = setup();
        sidebarOfThree(s);
        const leaving = s.rooms.leave(volunteers);
        s.channels.setSidebar([sidebarRow(team)]);
        s.rooms.sidebarLoaded({ ...s.rooms.state.leaves });
        s.leaveCalls[0].answer.resolve(door("ok"));
        await leaving;
        expect(s.rooms.leaveOf(volunteers).kind).toBe("idle");
    });

    test("only a sidebar asked after leaving can retire the leave for a later rejoin", async () => {
        const s = setup();
        sidebarOfThree(s);
        const earlier = { ...s.rooms.state.leaves };
        const leaving = s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok"));
        await leaving;
        s.channels.setSidebar([sidebarRow(team)]);
        s.rooms.sidebarLoaded(earlier);
        expect(s.rooms.leaveOf(volunteers).kind).toBe("left");
        s.rooms.sidebarLoaded({ ...s.rooms.state.leaves });
        sidebarOfThree(s);
        expect(s.rooms.leaveOf(volunteers).kind).toBe("idle");
    });

    test("leaving, then left: the toast names the room, said once by the notice alone, and the next conversation opens", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = volunteers;

        void s.rooms.leave(volunteers);
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "leaving" });
        expect(s.leaveCalls.map(c => c.channelId)).toEqual([volunteers]);

        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "left" });
        expect(s.toasts).toEqual([{ code: "room.left", text: "You left Volunteers", icon: "door" }]);
        expect(s.said).toEqual([]);
        expect(s.opened).toEqual([group]);
    });

    test("the next conversation is the one beside it as the leave was asked, though the platform's signal took its row and closed it first", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = group;

        void s.rooms.leave(group);
        // The door's own sync reaches the person's topic before its answer: the sidebar reloads
        // without the group, and the recheck that follows closes the room on screen.
        s.channels.setSidebar(s.channels.rows.filter(row => row.channel_id !== group));
        s.active.value = null;
        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.opened).toEqual([volunteers]);
        expect(s.toasts).toEqual([{ code: "room.left", text: "You left Caleb and Hannah", icon: "door" }]);
    });

    test("leaving the last conversation in the sidebar opens the one before it", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = group;

        void s.rooms.leave(group);
        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.opened).toEqual([volunteers]);
    });

    test("names a group with no name of its own by its people, as the sidebar does", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = group;

        void s.rooms.leave(group);
        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.toasts).toEqual([{ code: "room.left", text: "You left Caleb and Hannah", icon: "door" }]);
    });

    test("left while Browse channels lists it, whose row says so, it is spoken and draws no notice; a leave that failed there is still told", async () => {
        const s = setup();
        sidebarOfThree(s);
        await opened(s, [directoryRow(volunteers, "Volunteers", { is_member: true })]);

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.reject(new Error("server"));
        await settle();
        expect(s.toasts.map(toast => toast.text)).toEqual(["Couldn't leave Volunteers. Try again in a moment."]);

        void s.rooms.leave(volunteers);
        s.leaveCalls[1].answer.resolve(door("ok"));
        await settle();
        expect(s.toasts).toHaveLength(1);
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "You left Volunteers" }));
        expect(s.rooms.state.directory.rows[0].is_member).toBe(false);
    });

    test("a room left that Browse channels does not list keeps its notice, though Browse is open", async () => {
        const s = setup();
        sidebarOfThree(s);
        await opened(s, [directoryRow(team, "Tech Team")]);

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();
        expect(s.toasts).toEqual([{ code: "room.left", text: "You left Volunteers", icon: "door" }]);
    });

    test("a room left while another is on screen opens nothing", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = team;

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.opened).toEqual([]);
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "left" });
    });

    test("pending is left too, since Rock has made the change", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = volunteers;

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "left" });
        expect(s.toasts).toEqual([{ code: "room.left", text: "You left Volunteers", icon: "door" }]);
        expect(s.opened).toEqual([group]);
    });

    test("a second press while leaving asks the door once", () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.leave(volunteers);
        void s.rooms.leave(volunteers);

        expect(s.leaveCalls).toHaveLength(1);
    });

    test("refused, a notice names the room beside the door's own sentence, said by the notice alone; it opens nothing, and may be asked again", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = volunteers;

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("door.not_allowed", "Leaving Volunteers is turned off. A leader can remove you if you need to step away."));
        await settle();

        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "refused", text: "Leaving Volunteers is turned off. A leader can remove you if you need to step away." });
        expect(s.toasts).toEqual([{
            code: `room.leave-failed.${volunteers}`,
            text: "Couldn't leave Volunteers. Leaving Volunteers is turned off. A leader can remove you if you need to step away.",
            icon: "alert",
            tone: "failure",
            isOver: expect.any(Function)
        }]);
        expect(s.said).toEqual([]);
        expect(s.opened).toEqual([]);

        void s.rooms.leave(volunteers);
        expect(s.leaveCalls).toHaveLength(2);
    });

    test("a Leave always asks its door, and one not reached failed, never that the person is offline", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.leave(volunteers);
        expect(s.leaveCalls).toHaveLength(1);
        s.leaveCalls[0].answer.reject(new Error("network"));
        await settle();
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "failed" });
    });

    test("a door that throws while online failed, and says so without saying the person is offline", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.reject(new Error("server"));
        await settle();

        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "failed" });
        expect(s.toasts.map(toast => toast.text)).toEqual(["Couldn't leave Volunteers. Try again in a moment."]);
    });

    test("a door Rock answered without its result while online failed, and may be asked again", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = volunteers;

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("door.unavailable"));
        await settle();

        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "failed" });
        expect(s.opened).toEqual([]);
        void s.rooms.leave(volunteers);
        expect(s.leaveCalls).toHaveLength(2);
    });

    test("a leave that could not be made is no longer told once it is asked again, and stays so once the room is left", async () => {
        const s = setup();
        sidebarOfThree(s);
        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.reject(new Error("server"));
        await settle();
        const failure = s.toasts[0];
        expect(failure.isOver?.()).toBe(false);

        void s.rooms.leave(volunteers);
        expect(failure.isOver?.()).toBe(true);
        s.leaveCalls[1].answer.resolve(door("ok"));
        await settle();
        expect(failure.isOver?.()).toBe(true);

        // the sidebar without the room ends the leave itself
        s.channels.setSidebar([sidebarRow(team)]);
        s.rooms.sidebarLoaded();
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "idle" });
        expect(failure.isOver?.()).toBe(true);
    });

    test("two rooms that could not be left are each told", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.leave(volunteers);
        void s.rooms.leave(group);
        s.leaveCalls.forEach(call => call.answer.reject(new Error("server")));
        await settle();

        // one notice takes another's place by its code
        expect(new Set(s.toasts.map(toast => toast.code)).size).toBe(2);
    });

    test("asks first, closes on the answer, and leaves the room it was asked about whatever is open by then", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = volunteers;

        s.rooms.askLeave(volunteers);
        expect(s.rooms.state.leaveQuestion).toEqual({ channelId: volunteers, title: "Volunteers", isGroup: false, isPublic: true });
        s.active.value = team;
        void s.rooms.confirmLeave();

        expect(s.rooms.state.leaveQuestion).toBeNull();
        expect(s.leaveCalls.map(call => call.channelId)).toEqual([volunteers]);

        // while the door is out there is nothing more to ask
        s.rooms.askLeave(volunteers);
        expect(s.rooms.state.leaveQuestion).toBeNull();
    });

    test("taken back, leaves nothing", () => {
        const s = setup();
        sidebarOfThree(s);

        s.rooms.askLeave(volunteers);
        s.rooms.cancelLeave();
        void s.rooms.confirmLeave();

        expect(s.leaveCalls).toEqual([]);
    });

    test.each([
        ["a public channel", false, true, "You'll stop getting its messages and leave the group at Cedar Hill Church. You can join again from Browse channels."],
        ["a private channel", false, false, "You'll stop getting its messages and leave the group at Cedar Hill Church. To come back, a leader will need to add you."],
        ["a group", true, false, "The others will see that you left. To come back, someone in the conversation will need to add you."]
    ])("says what leaving %s means", (_kind, isGroup, isPublic, words) => {
        expect(leaveSentence({ channelId: group, title: "Room", isGroup, isPublic }, "Cedar Hill Church")).toBe(words);
    });

    test("a room never asked about is idle", () => {
        const s = setup();

        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "idle" });
    });
});

// Join and Leave pressed on one room in one Browse visit, in either order: a leave that lands ends
// the membership everywhere a join started it (its Join, its directory row, its facts), and a join
// asked after a leave is asked of the door, its old leave forgotten once the join lands. A join
// that fails keeps the leave, so the sidebar's old row cannot make the room look joined again.
describe("Join and Leave in one visit", () => {
    test("a join, then a leave that lands: the room is not joined anywhere the client holds it, and Join asks the door again", async () => {
        jest.useFakeTimers();
        const s = setup();
        await opened(s, [directoryRow(volunteers, "Volunteers"), directoryRow(outreach, "Local Outreach")]);
        jest.useRealTimers();
        s.channels.setSidebar([sidebarRow(team)]);

        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("ok"));
        await settle();
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers", { is_member: true, can_leave: true }) });
        s.channels.setSidebar([sidebarRow(team), sidebarRow(volunteers, { name: "Volunteers" })]);
        s.rooms.sidebarLoaded();
        await settle();

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "left" });
        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "idle" });
        expect(s.rooms.state.directory.rows.find(r => r.channel_id === volunteers)?.is_member).toBe(false);
        expect(s.rooms.factsOf(volunteers)?.is_member).toBe(false);

        // The sidebar still holds the row its sync has not taken out yet; Join is asked all the same.
        void s.rooms.join(volunteers);
        expect(s.joinCalls.map(c => c.channelId)).toEqual([volunteers, volunteers]);
        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joining" });

        // the old leave is forgotten once the join lands, not before the door answers
        s.joinCalls[1].answer.resolve(door("ok"));
        await settle();
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "idle" });
    });

    test("a leave, then a join before the sync takes the sidebar's row out: the door is asked and the room joined again", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        void s.rooms.join(volunteers);
        expect(s.joinCalls.map(c => c.channelId)).toEqual([volunteers]);

        s.joinCalls[0].answer.resolve(door("ok"));
        await settle();
        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "joined", isFresh: true });
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "idle" });
    });

    test("a leave, then a join that fails while the sidebar's row still says member: the leave holds, and Join asks the door again", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        void s.rooms.join(volunteers);
        // the door has not answered, so the leave still stands
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "left" });
        s.joinCalls[0].answer.resolve(door("door.unavailable", "An error occurred."));
        await settle();

        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "failed", text: "Couldn't join. Try again in a moment." });
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "left" });

        void s.rooms.join(volunteers);
        expect(s.joinCalls.map(c => c.channelId)).toEqual([volunteers, volunteers]);
    });

    test("a leave, then a join whose door is not reached: the leave holds and Join may be pressed again", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.reject(new Error("network"));
        await settle();
        expect(s.rooms.joinOf(volunteers)).toEqual({ kind: "failed", text: "Couldn't join. Try again in a moment." });
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "left" });

        void s.rooms.join(volunteers);
        expect(s.joinCalls.map(c => c.channelId)).toEqual([volunteers, volunteers]);
    });

    test("a room on screen as a stand-in, joined then left, turns not joined again, so its join bar comes back", async () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(team)]);
        s.active.value = volunteers;
        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers") });
        await settle();
        void s.rooms.join(volunteers);
        s.joinCalls[0].answer.resolve(door("ok"));
        await settle();
        expect(s.channels.rowOf(volunteers)?.is_member).toBe(true);

        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.channels.rowOf(volunteers)?.is_member).toBe(false);
    });
});

// One answer to whether the person is in a room, which Browse draws its rows by and Leave asks by.
describe("whether the person is in a room", () => {
    test("Browse's row answers for a room with neither a sidebar row nor facts, as one hidden", async () => {
        const s = setup();
        await opened(s, [directoryRow(volunteers, "Volunteers", { is_member: true }), directoryRow(outreach, "Local Outreach")]);

        expect(s.rooms.isMember(volunteers)).toBe(true);
        expect(s.rooms.isMember(outreach)).toBe(false);
    });

    test("facts that say otherwise outweigh Browse's row, as when a leader has taken the person out", async () => {
        const s = setup();
        await opened(s, [directoryRow(volunteers, "Volunteers", { is_member: true })]);
        void s.rooms.channelOpened(volunteers);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(volunteers, "Volunteers", { is_member: false }) });
        await settle();

        expect(s.rooms.isMember(volunteers)).toBe(false);
    });

    test("a room left is one the person is not in, though Browse's row is read again before the platform knows", async () => {
        const s = setup();
        await opened(s, [directoryRow(volunteers, "Volunteers", { is_member: true })]);
        void s.rooms.leave(volunteers);
        s.leaveCalls[0].answer.resolve(door("ok", null, true));
        await settle();
        await opened(s, [directoryRow(volunteers, "Volunteers", { is_member: true })]);

        expect(s.rooms.isMember(volunteers)).toBe(false);
    });
});

describe("Rename", () => {
    test("the door is asked for the trimmed name; once saved the rename is idle again, and the new name is announced", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.rename(group, "  Trail crew ");
        expect(s.rooms.renameOf(group)).toEqual({ kind: "saving" });
        expect(s.renameCalls.map(c => [c.channelId, c.name])).toEqual([[group, "Trail crew"]]);

        s.renameCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.rooms.renameOf(group)).toEqual({ kind: "idle" });
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "Renamed to Trail crew.", isAssertive: false }));
    });

    test("saved names the group at once in the sidebar row and the facts, which the header and the dialog draw", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = group;
        void s.rooms.channelOpened(group);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(group, null as unknown as string, { name: null, channel_type: "dm", is_public: false }) });
        await settle();

        void s.rooms.rename(group, "Trail crew");
        await settle();
        expect(s.channels.rows.find(r => r.channel_id === group)?.name).toBeNull();
        s.renameCalls[0].answer.resolve(door("ok"));
        await settle();

        const row = s.channels.rows.find(r => r.channel_id === group)!;
        expect(row.name).toBe("Trail crew");
        expect(row.title).toBe("Trail crew");
        expect(s.reloads.value).toBe(0);
        expect(s.rooms.factsOf(group)?.name).toBe("Trail crew");
    });

    test("a name removed and saved reads the sidebar again, whose title of the group by its people is the platform's", async () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(group, { name: "Trail crew", channel_type: "dm", is_public: false, dm_people: null, dm_other_count: 0, room_kind: "group", title: "Trail crew" })]);
        s.active.value = group;
        void s.rooms.channelOpened(group);
        s.channelCalls[0].answer.resolve({
            ok: true,
            facts: facts(group, "Trail crew", {
                channel_type: "dm",
                is_public: false,
                member_count: 3,
                people: [
                    { person_alias_guid: "a0000005-0000-4000-8000-000000000000", nick_name: "Caleb", last_name: "Brooks", avatar_url: null, details: null },
                    { person_alias_guid: "a0000006-0000-4000-8000-000000000000", nick_name: "Hannah", last_name: "Diaz", avatar_url: null, details: null }
                ]
            })
        });
        await settle();

        void s.rooms.rename(group, "");
        s.renameCalls[0].answer.resolve(door("ok"));
        await settle();

        const row = s.channels.rows.find(r => r.channel_id === group)!;
        expect(row.name).toBeNull();
        expect(s.reloads.value).toBe(1);
        expect(s.rooms.factsOf(group)?.name).toBeNull();
    });

    // The platform has a pending name only once Rock's push lands, which its channel.updated says;
    // until then any other sidebar load or facts read brings the old name back.
    test("a saved name stays through sidebar loads and facts reads until the platform says the room changed", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = group;
        void s.rooms.channelOpened(group);
        s.channelCalls[0].answer.resolve({ ok: true, facts: facts(group, "Old name", { channel_type: "dm", is_public: false }) });
        await settle();

        void s.rooms.rename(group, "Trail crew");
        s.renameCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        // A load and a facts read that the platform answered before it had the name.
        const old = s.channels.rows.find(r => r.channel_id === group)!;
        s.channels.setSidebar(s.channels.rows.map(r => r.channel_id === group ? { ...old, name: "Old name", title: "Old name" } : r));
        s.rooms.sidebarLoaded();
        s.rooms.roomChanged(group);
        s.channelCalls[1].answer.resolve({ ok: true, facts: facts(group, "Old name", { channel_type: "dm", is_public: false }) });
        await settle();

        expect(s.channels.rows.find(r => r.channel_id === group)?.name).toBe("Trail crew");
        expect(s.channels.rows.find(r => r.channel_id === group)?.title).toBe("Trail crew");
        expect(s.rooms.factsOf(group)?.name).toBe("Trail crew");

        // The platform has it now; what it reads next is taken as read, another's rename included.
        s.rooms.channelUpdated(group);
        s.channelCalls[2].answer.resolve({ ok: true, facts: facts(group, "Hike crew", { channel_type: "dm", is_public: false }) });
        await settle();
        s.channels.setSidebar(s.channels.rows.map(r => r.channel_id === group ? { ...old, name: "Hike crew", title: "Hike crew" } : r));
        s.rooms.sidebarLoaded();

        expect(s.channels.rows.find(r => r.channel_id === group)?.title).toBe("Hike crew");
        expect(s.rooms.factsOf(group)?.name).toBe("Hike crew");
    });

    test("pending has saved too, so it names the group at once, with no reload before the platform has it", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.rename(group, "Trail crew");
        s.renameCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        expect(s.channels.rows.find(r => r.channel_id === group)?.name).toBe("Trail crew");
        expect(s.reloads.value).toBe(0);
    });

    test("a name removed and pending is no name at once, with no reload that would read the old one back", async () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(group, { name: "Trail crew", channel_type: "dm", is_public: false, dm_people: null, dm_other_count: 0, room_kind: "group", title: "Trail crew" })]);

        void s.rooms.rename(group, "");
        s.renameCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        expect(s.channels.rows.find(r => r.channel_id === group)?.name).toBeNull();
        expect(s.reloads.value).toBe(0);
    });

    test("a blank name goes back to everyone's names, and says so", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.rename(group, "   ");
        expect(s.renameCalls.map(c => c.name)).toEqual([""]);
        s.renameCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "Name removed. Showing everyone's names." }));
    });

    test("pending shows nothing more than a save that landed", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.rename(group, "Trail crew");
        s.renameCalls[0].answer.resolve(door("ok", null, true));
        await settle();

        expect(s.rooms.renameOf(group)).toEqual({ kind: "idle" });
        expect(s.lastSaid()).toEqual(expect.objectContaining({ text: "Renamed to Trail crew.", isAssertive: false }));
    });

    test("refused keeps the door's own sentence", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.rename(group, "Trail crew");
        s.renameCalls[0].answer.resolve(door("door.not_allowed", "Chat is read only for a few minutes while Cedar Hill updates it. Try again soon."));
        await settle();

        expect(s.rooms.renameOf(group)).toEqual({ kind: "refused", text: "Chat is read only for a few minutes while Cedar Hill updates it. Try again soon." });
    });

    test("a Rename always asks its door, and one not reached failed, never that the person is offline", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.rename(group, "Trail crew");
        expect(s.renameCalls).toHaveLength(1);
        s.renameCalls[0].answer.reject(new Error("network"));
        await settle();
        expect(s.rooms.renameOf(group)).toEqual({ kind: "failed" });
    });

    test("a door that throws while online failed, and says so without saying the person is offline", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.rename(group, "Trail crew");
        s.renameCalls[0].answer.reject(new Error("server"));
        await settle();

        expect(s.rooms.renameOf(group)).toEqual({ kind: "failed" });
    });

    test("a door Rock answered without its result while online failed", async () => {
        const s = setup();
        sidebarOfThree(s);

        void s.rooms.rename(group, "Trail crew");
        s.renameCalls[0].answer.resolve(door("door.unavailable"));
        await settle();

        expect(s.rooms.renameOf(group)).toEqual({ kind: "failed" });
    });

    test("a second save while one is out asks the door once", () => {
        const s = setup();

        void s.rooms.rename(group, "Trail crew");
        void s.rooms.rename(group, "Trail crew");

        expect(s.renameCalls).toHaveLength(1);
    });
});

// The profile card's person, read by chat_get_person for the room the card was opened from. One
// card is open at a time, so a card opened over another drops the first's answer whenever it
// lands; a person the platform does not list draws no card at all.
// Whether the details offer Rename is Rock's answer, asked each time they open: the members door's
// CanRename, by the rule its rename door applies. No answer, or a failed one, offers nothing.
describe("a name typed and not saved", () => {
    test("is kept through a failed save, which typing again is no longer about, and goes once saved", async () => {
        const s = setup();
        sidebarOfThree(s);

        s.rooms.typeName(group, "Trail crew");
        expect([s.rooms.typedNameOf(group), s.rooms.hasTypedName]).toEqual(["Trail crew", true]);
        void s.rooms.rename(group, "Trail crew");
        s.renameCalls[0].answer.reject(new Error("server"));
        await settle();
        expect(s.rooms.renameOf(group)).toEqual({ kind: "failed" });
        expect(s.rooms.typedNameOf(group)).toBe("Trail crew");

        s.rooms.typeName(group, "Trail crews");
        expect(s.rooms.renameOf(group)).toEqual({ kind: "idle" });
        void s.rooms.rename(group, "Trail crews");
        s.renameCalls[1].answer.resolve(door("ok"));
        await settle();
        expect([s.rooms.typedNameOf(group), s.rooms.hasTypedName]).toEqual([null, false]);
    });

    test("is nothing once typed back to the name as it is saved, or once the person has left", async () => {
        const s = setup();
        sidebarOfThree(s);

        s.rooms.typeName(group, "T");
        s.rooms.typeName(group, "");
        expect(s.rooms.typedNameOf(group)).toBeNull();

        s.rooms.typeName(group, "Trail crew");
        void s.rooms.leave(group);
        s.leaveCalls[0].answer.resolve(door("ok"));
        await settle();
        expect([s.rooms.typedNameOf(group), s.rooms.hasTypedName]).toEqual([null, false]);
    });
});

describe("Rename whose field is gone", () => {
    test.each([
        ["refuses", door("door.not_allowed", "Only a leader can rename this."), "Couldn't rename Caleb and Hannah. Only a leader can rename this."],
        ["does not answer", door("door.unavailable"), "Couldn't rename Caleb and Hannah. Try again in a moment."]
    ])("a door that %s is told by a notice alone, until the name is typed again", async (_answer, answer, text) => {
        const s = setup();
        sidebarOfThree(s);
        s.rooms.typeName(group, "Trail crew");
        void s.rooms.rename(group, "Trail crew", () => false);
        s.renameCalls[0].answer.resolve(answer);
        await settle();

        expect(s.toasts).toEqual([{ code: `room.rename-failed.${group}`, text, icon: "alert", tone: "failure", isOver: expect.any(Function) }]);
        expect(s.said).toEqual([]);
        expect(s.rooms.typedNameOf(group)).toBe("Trail crew");
        expect(s.toasts[0].isOver?.()).toBe(false);

        s.rooms.typeName(group, "Trail crews");
        expect(s.toasts[0].isOver?.()).toBe(true);
    });
});

describe("Rename offered", () => {
    test("opening the details asks Rock, and Rename is offered only once it says yes", async () => {
        const s = setup();

        void s.rooms.detailsOpened(group);
        expect(s.rightsCalls.map(c => c.channelId)).toEqual([group]);
        expect(s.rooms.canRenameOf(group)).toBe(false);

        s.rightsCalls[0].answer.resolve({ canManageMembers: true, canRename: true, lastLeaderPersonAliasGuid: null });
        await settle();
        expect(s.rooms.canRenameOf(group)).toBe(true);
        expect(s.rooms.canRenameOf(team)).toBe(false);
    });

    test("each open asks again, and a no takes Rename away", async () => {
        const s = setup();
        void s.rooms.detailsOpened(group);
        s.rightsCalls[0].answer.resolve({ canManageMembers: true, canRename: true, lastLeaderPersonAliasGuid: null });
        await settle();

        void s.rooms.detailsOpened(group);
        s.rightsCalls[1].answer.resolve({ canManageMembers: false, canRename: false, lastLeaderPersonAliasGuid: null });
        await settle();

        expect(s.rightsCalls).toHaveLength(2);
        expect(s.rooms.canRenameOf(group)).toBe(false);
    });

    test("a door that fails offers nothing, and nothing lands once stopped", async () => {
        const s = setup();
        void s.rooms.detailsOpened(group);
        s.rightsCalls[0].answer.reject(new Error("unreachable"));
        await settle();
        expect(s.rooms.canRenameOf(group)).toBe(false);

        void s.rooms.detailsOpened(team);
        s.rooms.stop();
        s.rightsCalls[s.rightsCalls.length - 1].answer.resolve({ canManageMembers: true, canRename: true, lastLeaderPersonAliasGuid: null });
        await settle();
        expect(s.rooms.canRenameOf(team)).toBe(false);
    });
});

describe("the doors once stopped", () => {
    test("nothing still on its way reaches the screen and nothing more is asked", async () => {
        const s = setup();
        sidebarOfThree(s);
        s.active.value = volunteers;
        void s.rooms.leave(volunteers);
        void s.rooms.rename(group, "Trail crew");

        s.rooms.stop();
        s.leaveCalls[0].answer.resolve(door("ok"));
        s.renameCalls[0].answer.resolve(door("ok"));
        await settle();

        expect(s.toasts).toEqual([]);
        expect(s.opened).toEqual([]);
        expect(s.rooms.leaveOf(volunteers)).toEqual({ kind: "leaving" });
        expect(s.rooms.renameOf(group)).toEqual({ kind: "saving" });

        await s.rooms.leave(team);
        await s.rooms.rename(group, "Hike crew");
        expect(s.leaveCalls).toHaveLength(1);
        expect(s.renameCalls).toHaveLength(1);
    });
});

describe("a room a search result is in", () => {
    function room(channelId: string, extra: Partial<SearchRoom> = {}): SearchRoom {
        return { channel_id: channelId, room_kind: "channel", channel_type: "shared", is_public: true, title: "Volunteers", people: [], icon_url: null, ...extra };
    }

    test("with no sidebar row stands in as a room not joined, from the answer's entry, before its facts", () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(team, { name: "Tech Team" })]);

        s.rooms.searchRoomFound(room(volunteers));

        expect(s.channels.previewChannelId).toBe(volunteers);
        expect(s.channels.rowOf(volunteers)).toEqual(expect.objectContaining({ title: "Volunteers", is_member: false, is_public: true, channel_type: "shared", room_kind: "channel" }));
        expect(s.channelCalls).toEqual([]);
    });

    test("a conversation between people stands in as the reader's own, titled as the answer titles it", () => {
        const s = setup();
        const sam = { person_alias_guid: "a0000009-0000-4000-8000-000000000000", nick_name: "Sam", last_name: "Ortiz", avatar_url: null };

        s.rooms.searchRoomFound(room(volunteers, { room_kind: "person", channel_type: "dm", is_public: false, title: "Sam Ortiz", people: [sam] }));

        expect(s.channels.rowOf(volunteers)).toEqual(expect.objectContaining({ is_member: true, room_kind: "person", title: "Sam Ortiz" }));
    });

    test("with a sidebar row changes nothing", () => {
        const s = setup();
        s.channels.setSidebar([sidebarRow(volunteers, { name: "Volunteers", is_member: true })]);

        s.rooms.searchRoomFound(room(volunteers));

        expect(s.channels.previewChannelId).toBeNull();
        expect(s.channels.rowOf(volunteers)?.is_member).toBe(true);
    });
});
