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
// Message search: the query typed, the scope its entrance set (this conversation from its header,
// or every conversation from Activity), the From and Date filters, the pages of results and the
// cursor that continues them.
//
// Enter runs a search and typing alone does not, since whole words only means a half-typed word
// finds nothing. A From or Date change runs it again at once when a query has been run. A
// room switch runs it again only while scoped to the conversation. Only the newest ask's answer
// reaches the screen. Every row is written through the reader's mask; a blocked sender's rows are
// dropped. The screen draws only the message, the words to mark and the rooms, so a row of a shape
// a later ranker sends draws as a keyword row does.
import { createSearch, searchDateSince } from "../../../../../src/Communication/Chat/ChatShell/composables/useSearch.partial";
import { MessageMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";
import { MessageRevisions } from "../../../../../src/Communication/Chat/ChatShell/revisions.partial";
import { PersonRow, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

// #region Fixtures

const channel = "c0000001-0000-4000-8000-000000000000";
const otherChannel = "c0000002-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";
const ben = "a0000003-0000-4000-8000-000000000000";

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

async function settle(): Promise<void> {
    for (let i = 0; i < 5; i++) {
        await Promise.resolve();
    }
}

function message(id: number, extra: Partial<TimelineMessage> = {}): TimelineMessage {
    return {
        id,
        parent_id: null,
        quoted_message_id: null,
        quoted: null,
        shown_in_channel: false,
        person_alias_guid: anna,
        sender_nick_name: "Anna",
        sender_last_name: "Reyes",
        sender_avatar_url: null,
        sender_listed: true,
        message_type: "text",
        body: `the hike ${id}`,
        pieces: [{ type: "text", text: `the hike ${id}` }],
        blocks: null,
        metadata: null,
        visibility: "visible",
        visibility_notice: null,
        reactions: [],
        reply_count: 0,
        last_reply_at: null,
        participant_count: 0,
        created_at: "2026-11-20T09:00:00Z",
        edited_at: null,
        ...extra
    } as TimelineMessage;
}

function row(id: number, extra: Record<string, unknown> = {}): Record<string, unknown> {
    return { channel_id: channel, parent_id: null, message: message(id), score: 1, highlights: ["hike"], ...extra };
}

function answer(rows: Array<Record<string, unknown>>, hasMore = false, cursor: string | null = null, rooms: Array<Record<string, unknown>> = []): CallResult {
    return { ok: true, data: { results: rows, rooms, has_more: hasMore, cursor } };
}

function refusal(code: string, status = 400): CallResult {
    return { ok: false, status, error: { code, severity: "failed" }, retryAfterSeconds: null };
}

/** A mask over a set of blocked aliases: a blocked sender's row is withheld, and a quote of them blanked. */
function maskOver(blocked: Set<string>): MessageMask {
    return (<T extends Partial<TimelineMessage>>(held: T): T => {
        let masked: T = held;
        if (held.person_alias_guid && blocked.has(held.person_alias_guid)) {
            masked = { ...masked, blocked: true, body: null, pieces: null };
        }
        const quoted = held.quoted as Record<string, unknown> | null | undefined;
        if (quoted && typeof quoted.person_alias_guid === "string" && blocked.has(quoted.person_alias_guid)) {
            masked = { ...masked, quoted: { ...quoted, sender_nick_name: null, sender_last_name: null, body: null, blocked: true } };
        }
        return masked;
    }) as MessageMask;
}

function setup(): {
    search: ReturnType<typeof createSearch>,
    revisions: MessageRevisions,
    calls: Array<Record<string, unknown>>,
    answers: Array<CallResult | Deferred<CallResult>>,
    blocked: Set<string>,
    clock: { now: number }
} {
    const calls: Array<Record<string, unknown>> = [];
    const answers: Array<CallResult | Deferred<CallResult>> = [];
    const blocked = new Set<string>();
    const clock = { now: Date.parse("2026-11-28T15:00:00Z") };
    const revisions = new MessageRevisions();
    const search = createSearch({
        revisions,
        call: async (name, args) => {
            expect(name).toBe("chat_search_messages");
            calls.push(args);
            const next = answers.shift() ?? answer([]);
            return "promise" in next ? next.promise : next;
        },
        mask: maskOver(blocked),
        now: () => clock.now
    });
    return { search, revisions, calls, answers, blocked, clock };
}

const annaRow: PersonRow = { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null };

// #endregion Fixtures

describe("running a search", () => {
    test("typing alone asks nothing; Enter asks for the words in the conversation it was opened on", async () => {
        const s = setup();
        s.search.begin({ scope: "conversation", channelId: channel });

        s.search.setQuery("hike");
        await settle();
        expect(s.calls).toEqual([]);

        s.answers.push(answer([row(5)]));
        await s.search.run();

        expect(s.calls).toEqual([{ p_query: "hike", p_channel_id: channel, p_from: null, p_since: null, p_until: null, p_cursor: null, p_limit: 20 }]);
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([5]);
        expect(s.search.state.ranQuery).toBe("hike");
    });

    test("Activity's entrance asks across every conversation, with the query it carried run at once", async () => {
        const s = setup();
        s.answers.push(answer([row(5)]));

        await s.search.begin({ scope: "all", channelId: channel, query: "hike" });

        expect(s.calls[0]).toMatchObject({ p_query: "hike", p_channel_id: null });
        expect(s.search.state.query).toBe("hike");
    });

    test("under two letters says so under the field and asks nothing", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null });
        s.search.setQuery(" h ");

        await s.search.run();

        expect(s.calls).toEqual([]);
        expect(s.search.state.fieldNote).toBe("Type at least 2 letters.");

        s.search.setQuery("hi");
        expect(s.search.state.fieldNote).toBeNull();
    });

    // The panel waited quietly for chat to be back, so chat back runs again a search the connection
    // failed; one refused with a code of ours is the list's own to try again.
    test("chat back runs again a search the connection failed, and reads one that is shown again in place", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null });
        s.search.setQuery("dinner");
        s.answers.push(refusal("rpc.transport", 0));
        await s.search.run();
        expect(s.search.state.error?.code).toBe("rpc.transport");

        s.answers.push(answer([row(900)]));
        s.search.resync();
        await settle();
        expect(s.search.state.error).toBeNull();
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([900]);

        const asked = s.calls.length;
        s.answers.push(answer([row(901)]));
        s.search.resync();
        expect(s.search.state.isLoading).toBe(false);
        await settle();
        expect(s.calls).toHaveLength(asked + 1);
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([901]);
    });

    test("told to read again, every page held is read before it replaces the rows, and a search asked meanwhile stands", async () => {
        const s = setup();
        s.answers.push(answer([row(5)], true, "c1"), answer([row(4)], true, "c2"));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });
        await s.search.loadMore();

        const last = deferred<CallResult>();
        s.answers.push(answer([row(5)], true, "c1"), last);
        s.search.resync();
        await settle();
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([5, 4]);
        last.resolve(answer([row(3)], true, "c3"));
        await settle();
        expect(s.calls.slice(2).map(call => call.p_cursor)).toEqual([null, "c1"]);
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([5, 3]);
        expect(s.search.state.cursor).toBe("c3");

        const late = deferred<CallResult>();
        s.answers.push(late, answer([row(8)]));
        s.search.resync();
        s.search.setQuery("dinner");
        await s.search.run();
        late.resolve(answer([row(5)]));
        await settle();
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([8]);
    });

    test("a query of left-out words only is refused by the platform, and the field asks for a word", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null });
        s.search.setQuery("-hike");
        s.answers.push(refusal("rpc.bad_request"));

        await s.search.run();

        expect(s.search.state.fieldNote).toBe("Add a word to look for.");
        expect(s.search.state.error).toBeNull();
        expect(s.search.state.rows).toEqual([]);
    });

    // The platform refuses a query of more than eight words with the same refusal as one of
    // excluded words only, so the field says which it is before asking, as it does for too few
    // letters, rather than telling a person with nine words to add one.
    test("more than eight words says so under the field and asks nothing", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null });
        s.search.setQuery("hike plans for the ridge on saturday morning early");

        await s.search.run();

        expect(s.calls).toEqual([]);
        expect(s.search.state.fieldNote).toBe("Use 8 words or fewer.");
        expect(s.search.state.ranQuery).toBeNull();
    });

    test("the sidebar's carried query of more than eight words says so too, and asks nothing", async () => {
        const s = setup();

        await s.search.begin({ scope: "all", channelId: null, query: "one two three four five six seven eight nine" });

        expect(s.calls).toEqual([]);
        expect(s.search.state.fieldNote).toBe("Use 8 words or fewer.");
    });

    test("words are counted as the platform counts them: an excluded word counts, or does not, a hyphenated word counts whole and by its parts", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null });

        // eight words joined by or, one of them excluded: eight
        s.search.setQuery("hike or bike or swim or run walk climb ski -skate");
        await s.search.run();
        expect(s.calls).toHaveLength(1);
        expect(s.search.state.fieldNote).toBeNull();

        // "e-mail" is three to the platform (the whole and each part), so six words and it are nine
        s.search.setQuery("send the e-mail to the ridge team");
        await s.search.run();
        expect(s.calls).toHaveLength(1);
        expect(s.search.state.fieldNote).toBe("Use 8 words or fewer.");
    });

    test("any other failure is the list's error, kept apart from the field", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null });
        s.search.setQuery("hike");
        s.answers.push(refusal("network.offline", 0));

        await s.search.run();

        expect(s.search.state.error?.code).toBe("network.offline");
        expect(s.search.state.fieldNote).toBeNull();
        expect(s.search.state.isLoading).toBe(false);
    });

    test("an answer to an older ask is dropped, so a slow answer never covers a newer one", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null });
        const slow = deferred<CallResult>();
        s.answers.push(slow, answer([row(9)]));

        s.search.setQuery("hike");
        const first = s.search.run();
        s.search.setQuery("trail");
        await s.search.run();
        slow.resolve(answer([row(1)]));
        await first;

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([9]);
        expect(s.search.state.ranQuery).toBe("trail");
    });
});

describe("paging", () => {
    test("the cursor the answer gave continues it, and the next page is added after the rows", async () => {
        const s = setup();
        s.answers.push(answer([row(30), row(29)], true, "k1.29"), answer([row(28)], false, null));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        expect(s.search.state.hasMore).toBe(true);
        await s.search.loadMore();

        expect(s.calls[1]).toMatchObject({ p_query: "hike", p_cursor: "k1.29" });
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([30, 29, 28]);
        expect(s.search.state.hasMore).toBe(false);
    });

    test("a short page with more behind it is marked, and continues from the cursor", async () => {
        const s = setup();
        s.answers.push(answer([row(30)], true, "k1.900"), answer([], true, "k1.400"));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        expect(s.search.state.isShortPage).toBe(true);
        await s.search.loadMore();

        expect(s.calls[1]).toMatchObject({ p_cursor: "k1.900" });
        expect(s.search.state.isShortPage).toBe(true);
        expect(s.search.state.cursor).toBe("k1.400");
    });

    test("a full page is not short", async () => {
        const s = setup();
        s.answers.push(answer(Array.from({ length: 20 }, (_, i) => row(100 - i)), true, "k1.81"));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        expect(s.search.state.isShortPage).toBe(false);
    });

    test("a row already on screen is never drawn twice", async () => {
        const s = setup();
        s.answers.push(answer([row(30), row(29)], true, "k1.29"), answer([row(29), row(28)], false));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });
        await s.search.loadMore();

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([30, 29, 28]);
    });

    test("a room switch with the field cleared runs the search on screen there, and Load more continues that room's rows", async () => {
        const s = setup();
        s.answers.push(
            answer([row(900)], true, "k1.900"),
            answer([row(100, { channel_id: otherChannel })], true, "k1.100"),
            answer([row(90, { channel_id: otherChannel })], false)
        );
        await s.search.begin({ scope: "conversation", channelId: channel, query: "hike" });

        s.search.setQuery("");
        await s.search.channelShown(otherChannel);
        await s.search.loadMore();

        expect(s.calls.map(c => [c.p_query, c.p_channel_id, c.p_cursor])).toEqual([
            ["hike", channel, null],
            ["hike", otherChannel, null],
            ["hike", otherChannel, "k1.100"]
        ]);
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([100, 90]);
    });

    test("after a new search fails, Load more continues the search whose rows are on screen", async () => {
        const s = setup();
        s.answers.push(answer([row(900)], true, "k1.900"), refusal("rpc.transport", 0), answer([row(800)], false));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        s.search.setQuery("bike");
        await s.search.run();
        expect(s.search.state.error?.code).toBe("rpc.transport");
        await s.search.loadMore();

        expect(s.calls[2]).toMatchObject({ p_query: "hike", p_cursor: "k1.900" });
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([900, 800]);
    });

    test("a later page asks with the first page's filters, its date window included, though the clock has moved", async () => {
        const s = setup();
        s.answers.push(answer([]), answer([row(900)], true, "k1.900"), answer([row(800)], false));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });
        await s.search.setDate("week");

        s.clock.now += 3_600_000;
        await s.search.loadMore();

        expect(s.calls[2]).toMatchObject({ p_query: "hike", p_channel_id: null, p_from: null, p_since: "2026-11-21T15:00:00.000Z", p_cursor: "k1.900" });
    });
});

describe("filters", () => {
    test("a From or Date change runs the search again at once, in the conversation it searches", async () => {
        const s = setup();
        await s.search.begin({ scope: "conversation", channelId: channel, query: "hike" });

        await s.search.setFrom(annaRow);
        await s.search.setDate("week");

        expect(s.calls.map(c => [c.p_channel_id, c.p_from, c.p_since])).toEqual([
            [channel, null, null],
            [channel, anna, null],
            [channel, anna, "2026-11-21T15:00:00.000Z"]
        ]);
    });

    test("with the field emptied, a filter change runs the search on screen again", async () => {
        const s = setup();
        await s.search.begin({ scope: "conversation", channelId: channel, query: "hike" });

        s.search.setQuery("h");
        await s.search.setFrom(annaRow);

        expect(s.calls[1]).toMatchObject({ p_query: "hike", p_from: anna, p_cursor: null });
    });

    test("before any search is run, a filter change asks nothing", async () => {
        const s = setup();
        s.search.begin({ scope: "conversation", channelId: channel });

        await s.search.setFrom(annaRow);

        expect(s.calls).toEqual([]);
        expect(s.search.state.from).toEqual(annaRow);
    });

    test("the dates start at the local day, and the last 7, 30 and 365 days", () => {
        const now = new Date(2026, 10, 28, 15, 30);
        expect(searchDateSince("any", now.getTime())).toBeNull();
        expect(searchDateSince("today", now.getTime())).toBe(new Date(2026, 10, 28).toISOString());
        expect(searchDateSince("week", now.getTime())).toBe(new Date(now.getTime() - 7 * 86400000).toISOString());
        expect(searchDateSince("month", now.getTime())).toBe(new Date(now.getTime() - 30 * 86400000).toISOString());
        expect(searchDateSince("year", now.getTime())).toBe(new Date(now.getTime() - 365 * 86400000).toISOString());
    });

    test("an invalid query on a room switch clears the old results and cancels its pending read", async () => {
        const s = setup();
        const slow = deferred<CallResult>();
        s.answers.push(answer([row(3)]), slow);
        await s.search.begin({ scope: "conversation", channelId: channel, query: "hike" });
        const refresh = s.search.refresh();
        s.search.setQuery("one two three four five six seven eight nine");
        await s.search.channelShown(otherChannel);
        expect(s.search.state.fieldNote).toBeTruthy();
        expect(s.search.state.rows).toEqual([]);
        slow.resolve(answer([row(4)]));
        await refresh;
        expect(s.search.state.rows).toEqual([]);
    });

    test("a room switch runs the search again there while scoped to the conversation", async () => {
        const s = setup();
        await s.search.begin({ scope: "conversation", channelId: channel, query: "hike" });

        await s.search.channelShown(otherChannel);

        expect(s.calls[1]).toMatchObject({ p_channel_id: otherChannel });
        expect(s.search.state.channelId).toBe(otherChannel);
    });

    test("a room switch leaves a search of every conversation untouched", async () => {
        const s = setup();
        await s.search.begin({ scope: "all", channelId: channel, query: "hike" });

        await s.search.channelShown(otherChannel);

        expect(s.calls).toHaveLength(1);
    });
});

describe("rows", () => {
    test("are drawn in the answer's order, with the rooms it names", async () => {
        const s = setup();
        s.answers.push(answer([row(3), row(9), row(5, { channel_id: otherChannel })], false, null, [
            { channel_id: otherChannel, room_kind: "channel", channel_type: "shared", is_public: true, title: "hikers", people: [], icon_url: null }
        ]));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([3, 9, 5]);
        expect(s.search.state.rooms[otherChannel]?.title).toBe("hikers");
    });

    test("a row of a later ranker's shape draws as a keyword row does: its message and words, and nothing it does not know", async () => {
        const s = setup();
        s.answers.push(answer([row(4, { score: 0.42, passage: "a later ranker's passage", highlights: ["hike", 7, null] })]));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        expect(s.search.state.rows).toEqual([{ channel_id: channel, parent_id: null, message: message(4), highlights: ["hike"] }]);
    });

    test("a blocked sender's rows are dropped as the page is written", async () => {
        const s = setup();
        s.blocked.add(ben);
        s.answers.push(answer([row(3), row(4, { message: message(4, { person_alias_guid: ben }) })]));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([3]);
    });

    test("a block made while results show drops that person's rows and masks quotes of them, in place", async () => {
        const s = setup();
        const quoting = message(5, { quoted: { id: 2, person_alias_guid: ben, sender_nick_name: "Ben", sender_last_name: "Okafor", body: "hike?" } as unknown as TimelineMessage["quoted"] });
        s.answers.push(answer([row(3, { message: message(3, { person_alias_guid: ben }) }), row(5, { message: quoting })]));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        s.blocked.add(ben);
        s.revisions.remask([...s.blocked]);

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([5]);
        expect((s.search.state.rows[0].message.quoted as unknown as Record<string, unknown>).sender_nick_name).toBeNull();
    });

    test("the row opened is the current one", async () => {
        const s = setup();
        s.answers.push(answer([row(3)]));
        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        s.search.opened(3);

        expect(s.search.state.currentId).toBe(3);
    });
});

describe("closing and stopping", () => {
    test("a close drops an answer still on its way, and the next begin starts from nothing", async () => {
        const s = setup();
        const slow = deferred<CallResult>();
        s.answers.push(slow);
        const running = s.search.begin({ scope: "all", channelId: null, query: "hike" });

        s.search.close();
        slow.resolve(answer([row(1)]));
        await running;
        expect(s.search.state.rows).toEqual([]);

        s.search.begin({ scope: "conversation", channelId: channel });
        expect(s.search.state.query).toBe("");
        expect(s.search.state.ranQuery).toBeNull();
    });

    test("once stopped nothing is asked", async () => {
        const s = setup();
        s.search.stop();

        await s.search.begin({ scope: "all", channelId: null, query: "hike" });

        expect(s.calls).toEqual([]);
    });
});

// #region Files

// Files, the other side of a conversation's Search: every photo and file shared there, newest
// first, listed at once with no words, its field filtering by name as you type, From and Date shared
// with Messages and its own Type. Each side keeps its own words and pages; the list follows a room
// switch as the words do. A new file appears at the top and a deleted, hidden or moderated message's
// files leave. Fakes take the shape chat_list_files answers.

const tenantPath = "10000000-0000-4000-8000-000000000001";

function file(id: string, messageId: number, extra: Record<string, unknown> = {}): Record<string, unknown> {
    return {
        id,
        message_id: messageId,
        parent_id: null,
        key: `${tenantPath}/${channel}/${id}.pdf`,
        kind: "file",
        name: `plan-${id}.pdf`,
        size: 4_200_000,
        type: "application/pdf",
        width: null,
        height: null,
        preview: null,
        sender: { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null },
        sent_at: "2026-11-20T09:00:00Z",
        ...extra
    };
}

function filesPage(rows: Array<Record<string, unknown>>, cursor: number | null = null): CallResult {
    return { ok: true, data: { files: rows, cursor } };
}

/** A message as its room's topic carries it the moment it is sent, with its files. */
function created(id: number, attachments: Array<Record<string, unknown>>, extra: Record<string, unknown> = {}): Record<string, unknown> {
    return {
        id,
        channel_id: channel,
        parent_id: null,
        shown_in_channel: false,
        person_alias_guid: anna,
        message_type: "text",
        body: null,
        pieces: null,
        blocks: null,
        attachments,
        sender_nick_name: "Anna",
        sender_last_name: "Reyes",
        sender_avatar_url: null,
        created_at: "2026-11-28T14:00:00Z",
        ...extra
    };
}

/** One of a message's files as a message carries it. */
function carried(id: string, kind: "image" | "file" | "gif", name = `${id}.jpg`): Record<string, unknown> {
    if (kind === "gif") {
        return { id, kind, slug: "wave", title: "Wave", url: "https://gif/wave.mp4", still: "https://gif/wave.jpg", width: 200, height: 150 };
    }
    return { id, key: `${tenantPath}/${channel}/${id}`, kind, name, size: 2_100_000, type: kind === "image" ? "image/jpeg" : "application/pdf", width: kind === "image" ? 1600 : null, height: kind === "image" ? 1200 : null, preview: null };
}

function filesSetup(): {
    search: ReturnType<typeof createSearch>,
    revisions: MessageRevisions,
    calls: Array<{ name: string, args: Record<string, unknown> }>,
    fileCalls: () => Array<Record<string, unknown>>,
    messageCalls: () => Array<Record<string, unknown>>,
    files: Array<CallResult | Deferred<CallResult>>,
    messages: Array<CallResult | Deferred<CallResult>>,
    blocked: Set<string>
} {
    const calls: Array<{ name: string, args: Record<string, unknown> }> = [];
    const files: Array<CallResult | Deferred<CallResult>> = [];
    const messages: Array<CallResult | Deferred<CallResult>> = [];
    const blocked = new Set<string>();
    const revisions = new MessageRevisions();
    const search = createSearch({
        revisions,
        call: async (name, args) => {
            calls.push({ name, args });
            const queue = name === "chat_list_files" ? files : messages;
            const next = queue.shift() ?? (name === "chat_list_files" ? filesPage([]) : answer([]));
            return "promise" in next ? next.promise : next;
        },
        mask: maskOver(blocked),
        now: () => Date.parse("2026-11-28T15:00:00Z")
    });
    return {
        search,
        revisions,
        calls,
        fileCalls: () => calls.filter(c => c.name === "chat_list_files").map(c => c.args),
        messageCalls: () => calls.filter(c => c.name === "chat_search_messages").map(c => c.args),
        files,
        messages,
        blocked
    };
}

/** Opens a conversation's Search and switches to Files, its first page answered. */
async function openFiles(s: ReturnType<typeof filesSetup>, first: CallResult = filesPage([file("f2", 20), file("f1", 10)])): Promise<void> {
    await s.search.begin({ scope: "conversation", channelId: channel });
    s.files.push(first);
    await s.search.setSubject("files");
}

/** Runs the files list's pause after typing out, and what it asked. */
async function pauseOut(ms = 200): Promise<void> {
    jest.advanceTimersByTime(ms);
    await settle();
}

describe("files", () => {
    afterEach(() => {
        jest.useRealTimers();
    });

    test("Files keeps arrivals and withdrawals while its first and next pages are out", async () => {
        const s = filesSetup();
        await s.search.begin({ scope: "conversation", channelId: channel });
        const first = deferred<CallResult>();
        const next = deferred<CallResult>();
        s.files.push(first, next);
        const opening = s.search.setSubject("files");
        const withdraw = (id: number) => s.search.applyEvent(channel, "message.deleted", { id, deleted_at: "gone" });
        withdraw(10);
        s.search.applyEvent(channel, "message.created", created(30, [carried("new", "file")]));
        first.resolve(filesPage([file("old", 10)], 10));
        await opening;
        expect(s.search.state.files.rows.map(row => row.id)).toEqual(["new"]);
        const loading = s.search.loadMore();
        withdraw(5);
        next.resolve(filesPage([file("gone", 5), file("kept", 4)]));
        await loading;
        expect(s.search.state.files.rows.map(row => row.id)).toEqual(["new", "kept"]);
    });

    test("Search opens on Messages; Files lists the conversation's files at once with no words, as the answer orders them", async () => {
        const s = filesSetup();
        await s.search.begin({ scope: "conversation", channelId: channel });
        expect(s.search.state.subject).toBe("messages");
        expect(s.calls).toEqual([]);

        s.files.push(filesPage([file("f2", 20), file("f1", 10)]));
        const opening = s.search.setSubject("files");
        expect(s.search.state.subject).toBe("files");
        expect(s.search.state.files.isLoading).toBe(true);
        await opening;

        expect(s.fileCalls()).toEqual([{ p_channel_id: channel, p_kind: null, p_query: null, p_from: null, p_since: null, p_before: null, p_limit: 30 }]);
        expect(s.search.state.files.isLoading).toBe(false);
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f2", "f1"]);
        expect(s.search.state.files.rows[0]).toMatchObject({ message_id: 20, name: "plan-f2.pdf", size: 4_200_000, sender: { nick_name: "Anna" } });
        expect(s.search.state.files.hasMore).toBe(false);
    });

    test("the field filters by name as you type: one ask a pause, the rows kept meanwhile, and an older answer dropped", async () => {
        jest.useFakeTimers();
        const s = filesSetup();
        await openFiles(s);

        s.search.setFileQuery("b");
        await pauseOut(100);
        s.search.setFileQuery("bu");
        await pauseOut(100);
        expect(s.fileCalls()).toHaveLength(1);

        const older = deferred<CallResult>();
        const newer = deferred<CallResult>();
        s.files.push(older, newer);
        await pauseOut(100);
        expect(s.fileCalls()[1]).toMatchObject({ p_query: "bu" });
        // typing filters the rows on screen, which stay until the answer replaces them
        expect(s.search.state.files.isLoading).toBe(false);
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f2", "f1"]);

        s.search.setFileQuery("bud");
        await pauseOut();
        expect(s.fileCalls()[2]).toMatchObject({ p_query: "bud" });

        newer.resolve(filesPage([file("f9", 90, { name: "budget.pdf" })]));
        await settle();
        older.resolve(filesPage([file("f8", 80, { name: "bus times.pdf" })]));
        await settle();
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f9"]);
        expect(s.search.state.files.query).toBe("bud");
    });

    test("Enter asks for the name typed at once, the pause dropped and the rows kept until the answer", async () => {
        jest.useFakeTimers();
        const s = filesSetup();
        await openFiles(s);

        s.search.setFileQuery("bud");
        s.files.push(filesPage([file("f9", 90, { name: "budget.pdf" })]));
        const asking = s.search.run();
        expect(s.fileCalls()[1]).toMatchObject({ p_query: "bud", p_before: null });
        expect(s.search.state.files.isLoading).toBe(false);
        await asking;
        await settle();
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f9"]);

        // the pause typing began asks nothing more, and Messages was asked nothing
        await pauseOut();
        expect(s.fileCalls()).toHaveLength(2);
        expect(s.messageCalls()).toEqual([]);
        expect(s.search.state.fieldNote).toBeNull();
    });

    test("the name is sent trimmed, and an emptied field lists every file again", async () => {
        jest.useFakeTimers();
        const s = filesSetup();
        await openFiles(s);

        s.search.setFileQuery("  Budget ");
        await pauseOut();
        s.search.setFileQuery("   ");
        await pauseOut();

        expect(s.fileCalls().map(c => c.p_query)).toEqual([null, "Budget", null]);
    });

    test("From and Date apply to files as to messages, and Type to files alone, each asked at once as the call names them", async () => {
        const s = filesSetup();
        await openFiles(s);

        await s.search.setFrom(annaRow);
        await s.search.setDate("week");
        await s.search.setType("photo");
        await s.search.setType("file");
        await s.search.setType("any");

        expect(s.fileCalls().slice(1).map(c => [c.p_from, c.p_since, c.p_kind])).toEqual([
            [anna, null, null],
            [anna, "2026-11-21T15:00:00.000Z", null],
            [anna, "2026-11-21T15:00:00.000Z", "photo"],
            [anna, "2026-11-21T15:00:00.000Z", "file"],
            [anna, "2026-11-21T15:00:00.000Z", null]
        ]);
        expect(s.search.state.files.type).toBe("any");
        // no words were searched in Messages, so its side asked nothing
        expect(s.messageCalls()).toEqual([]);
    });

    test("each side keeps its own words and pages through the switch, and its words across a room switch", async () => {
        jest.useFakeTimers();
        const s = filesSetup();
        await s.search.begin({ scope: "conversation", channelId: channel });
        s.messages.push(answer([row(5)]));
        s.search.setQuery("hike");
        await s.search.run();

        s.files.push(filesPage([file("f1", 10)]), filesPage([file("f2", 20, { name: "plan.pdf" })]));
        await s.search.setSubject("files");
        s.search.setFileQuery("plan");
        await pauseOut();
        expect(s.calls).toHaveLength(3);

        // the switch itself asks nothing: each side is as it was left
        await s.search.setSubject("messages");
        expect(s.search.state.query).toBe("hike");
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([5]);
        await s.search.setSubject("files");
        expect(s.search.state.files.query).toBe("plan");
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f2"]);
        expect(s.calls).toHaveLength(3);

        // a room switch on Files lists the next room's files for the same words, and Messages its search
        await s.search.channelShown(otherChannel);
        expect(s.fileCalls()[2]).toMatchObject({ p_channel_id: otherChannel, p_query: "plan", p_before: null });
        expect(s.messageCalls()[1]).toMatchObject({ p_channel_id: otherChannel, p_query: "hike" });

        // a room switch on Messages leaves Files to read when it is chosen, there, for its words
        await s.search.setSubject("messages");
        await s.search.channelShown(channel);
        expect(s.fileCalls()).toHaveLength(3);
        await s.search.setSubject("files");
        expect(s.fileCalls()[3]).toMatchObject({ p_channel_id: channel, p_query: "plan" });
        expect(s.search.state.query).toBe("hike");
        expect(s.search.state.files.query).toBe("plan");
    });

    test("about 30 a page, the next continuing from the cursor the answer gave, until it gives none", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f3", 30), file("f2", 20)], 20));
        expect(s.search.state.files.hasMore).toBe(true);

        s.files.push(filesPage([file("f1", 10)], null));
        await s.search.loadMore();

        expect(s.fileCalls()[1]).toEqual({ p_channel_id: channel, p_kind: null, p_query: null, p_from: null, p_since: null, p_before: 20, p_limit: 30 });
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f3", "f2", "f1"]);
        expect(s.search.state.files.hasMore).toBe(false);
    });

    test("a page still on its way when the list is asked again is dropped", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f3", 30)], 30));
        const late = deferred<CallResult>();
        s.files.push(late);
        const paging = s.search.loadMore();

        s.files.push(filesPage([file("p1", 25, { kind: "image" })]));
        await s.search.setType("photo");
        late.resolve(filesPage([file("f1", 10)]));
        await paging;

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["p1"]);
    });

    test("Load more pressed while a typed name is read pages the list on screen, and its page is dropped once the name's list replaces it", async () => {
        jest.useFakeTimers();
        const s = filesSetup();
        await openFiles(s, filesPage([file("f3", 30), file("f2", 20)], 20));

        // the name's read leaves, the rows staying on screen with their Load more
        const named = deferred<CallResult>();
        s.files.push(named);
        s.search.setFileQuery("bud");
        await pauseOut();
        expect(s.fileCalls()[1]).toMatchObject({ p_query: "bud", p_before: null });

        const page = deferred<CallResult>();
        s.files.push(page);
        const paging = s.search.loadMore();
        expect(s.fileCalls()[2]).toMatchObject({ p_query: null, p_before: 20 });

        named.resolve(filesPage([file("f9", 90, { name: "budget.pdf" })], null));
        await settle();
        page.resolve(filesPage([file("f1", 10)], 5));
        await paging;

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f9"]);
        expect(s.search.state.files.cursor).toBeNull();
        expect(s.search.state.files.hasMore).toBe(false);
        expect(s.search.state.files.isLoadingMore).toBe(false);
    });

    test("chat back reads again a files list the connection failed", async () => {
        const s = filesSetup();
        await openFiles(s, refusal("rpc.transport", 0));

        s.files.push(filesPage([file("f1", 10)]));
        s.search.resync();
        await settle();

        expect(s.fileCalls()).toHaveLength(2);
        expect(s.search.state.files.error).toBeNull();
    });

    test("told to read again, Files reads every page held, so a file deleted far down goes", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f3", 30)], 30));
        s.files.push(filesPage([file("f2", 20), file("f1", 10)], 10));
        await s.search.loadMore();

        s.files.push(filesPage([file("f3", 30)], 30), filesPage([file("f1", 10)], 10));
        s.search.resync();
        await settle();

        expect(s.fileCalls().slice(2).map(call => call.p_before)).toEqual([null, 30]);
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f3", "f1"]);
        expect(s.search.state.files.cursor).toBe(10);
    });

    test("a failed read is the list's own error, and Try again reads the list again", async () => {
        const s = filesSetup();
        await openFiles(s, refusal("rpc.transport", 0));

        expect(s.search.state.files.error?.code).toBe("rpc.transport");
        expect(s.search.state.files.isLoading).toBe(false);
        expect(s.search.state.error).toBeNull();

        s.files.push(filesPage([file("f1", 10)]));
        await s.search.refresh();

        expect(s.fileCalls()).toHaveLength(2);
        expect(s.search.state.files.error).toBeNull();
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f1"]);
    });

    test("a blocked sender's files are not listed, and a block made while they show takes them out in place", async () => {
        const s = filesSetup();
        s.blocked.add(ben);
        await openFiles(s, filesPage([file("f2", 20), file("f1", 10, { sender: { person_alias_guid: ben, nick_name: "Ben", last_name: "Okafor", avatar_url: null } })]));
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f2"]);

        s.blocked.add(anna);
        s.revisions.remask([...s.blocked]);

        expect(s.search.state.files.rows).toEqual([]);
    });

    test("the file opened is the list's current one", async () => {
        const s = filesSetup();
        await openFiles(s);

        s.search.openedFile("f1");

        expect(s.search.state.files.currentId).toBe("f1");
    });

    test("Activity's search across every conversation has no Files: files are listed per conversation", async () => {
        const s = filesSetup();
        await s.search.begin({ scope: "all", channelId: null });

        await s.search.setSubject("files");

        expect(s.search.state.subject).toBe("messages");
        expect(s.calls).toEqual([]);
    });

    test("a close drops the files answer still on its way", async () => {
        const s = filesSetup();
        await s.search.begin({ scope: "conversation", channelId: channel });
        const slow = deferred<CallResult>();
        s.files.push(slow);
        const opening = s.search.setSubject("files");

        s.search.close();
        slow.resolve(filesPage([file("f1", 10)]));
        await opening;

        expect(s.search.state.files.rows).toEqual([]);
        expect(s.search.state.files.isLoading).toBe(false);
    });

    test("a begin starts Files afresh too: Messages chosen, no words, any type", async () => {
        jest.useFakeTimers();
        const s = filesSetup();
        await openFiles(s);
        s.search.setFileQuery("plan");
        await s.search.setType("photo");

        await s.search.begin({ scope: "conversation", channelId: channel });

        expect(s.search.state.subject).toBe("messages");
        expect(s.search.state.files).toMatchObject({ query: "", type: "any", rows: [] });
        await pauseOut();
        // the pause begun before is dropped with the rest
        expect(s.fileCalls()).toHaveLength(2);
    });
});

describe("files, live", () => {
    test("a new file in the conversation appears at the top, its message's files in the order sent, a GIF left out", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f1", 10)]));

        s.search.applyEvent(channel, "message.created", created(30, [carried("a", "image"), carried("b", "file", "notes.pdf"), carried("g", "gif")]));

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["a", "b", "f1"]);
        expect(s.search.state.files.rows[0]).toMatchObject({
            message_id: 30, parent_id: null, kind: "image", name: "a.jpg", size: 2_100_000, sent_at: "2026-11-28T14:00:00Z",
            sender: { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null }
        });

        // a reply in a thread is listed too, and the same message heard twice is listed once
        s.search.applyEvent(channel, "message.created", created(31, [carried("c", "file", "reply.pdf")], { parent_id: 30 }));
        s.search.applyEvent(channel, "message.created", created(31, [carried("c", "file", "reply.pdf")], { parent_id: 30 }));
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["c", "a", "b", "f1"]);
        expect(s.search.state.files.rows[0].parent_id).toBe(30);
    });

    test("a file from another room, from someone blocked, or without files is not listed", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f1", 10)]));
        s.blocked.add(ben);

        s.search.applyEvent(otherChannel, "message.created", { ...created(30, [carried("a", "file")]), channel_id: otherChannel });
        s.search.applyEvent(channel, "message.created", created(31, [carried("b", "file")], { person_alias_guid: ben }));
        s.search.applyEvent(channel, "message.created", created(32, []));

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f1"]);
    });

    test("a new file the list's filters leave out is not listed: another type, a name without the words, another sender", async () => {
        jest.useFakeTimers();
        try {
            const s = filesSetup();
            await openFiles(s, filesPage([file("f1", 10)]));
            await s.search.setFrom(annaRow);
            s.files.push(filesPage([file("f1", 10, { name: "Plan.pdf" })]));
            s.search.setFileQuery("plan");
            await pauseOut();
            s.files.push(filesPage([]));
            await s.search.setType("photo");

            s.search.applyEvent(channel, "message.created", created(30, [carried("a", "file", "plan B.pdf")]));
            s.search.applyEvent(channel, "message.created", created(31, [carried("b", "image", "beach.jpg")]));
            s.search.applyEvent(channel, "message.created", created(32, [carried("c", "image", "PLAN.jpg")], { person_alias_guid: ben }));
            expect(s.search.state.files.rows).toEqual([]);

            s.search.applyEvent(channel, "message.created", created(33, [carried("d", "image", "the plan.jpg")]));
            expect(s.search.state.files.rows.map(r => r.id)).toEqual(["d"]);
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("a deleted, hidden or moderated message's files leave the list", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f4", 40), file("f3", 30), file("f2", 20), file("f1a", 10), file("f1b", 10)]));

        s.search.applyEvent(channel, "message.deleted", { id: 10, channel_id: channel, deleted_at: "2026-11-28T14:00:00Z" });
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f4", "f3", "f2"]);

        s.search.applyEvent(channel, "message.visibility", { id: 20, channel_id: channel, state: "hidden", notice: null });
        s.search.applyEvent(channel, "message.visibility", { id: 30, channel_id: channel, state: "removed", notice: "Removed by a moderator." });
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f4"]);

        // an edit changes no file, and another room's delete is another room's
        s.search.applyEvent(channel, "message.edited", { id: 40, channel_id: channel, body: "new words", edited_at: "2026-11-28T14:01:00Z" });
        s.search.applyEvent(otherChannel, "message.deleted", { id: 40, channel_id: otherChannel, deleted_at: "2026-11-28T14:00:00Z" });
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f4"]);
    });

    test("after a drop the open list is read again in place: what was missed joins, what was deleted goes, older pages stay", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f5", 50), file("f4", 40)], 40));
        s.files.push(filesPage([file("f3", 30)], 30));
        await s.search.loadMore();
        s.search.openedFile("f3");
        const again = deferred<CallResult>();
        s.files.push(again);

        s.search.rejoined(channel);
        expect(s.search.state.files.isLoading).toBe(false);
        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f5", "f4", "f3"]);
        s.search.applyEvent(channel, "message.created", created(70, [carried("f7", "file")]));
        again.resolve(filesPage([file("f6", 60), file("f4", 40)], 40));
        await settle();

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f7", "f6", "f4", "f3"]);
        expect(s.search.state.files.cursor).toBe(30);
        expect(s.search.state.files.currentId).toBe("f3");
    });

    test("more missed than a page holds leaves no gap: the rows below it are read again by scrolling", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f2", 20), file("f1", 10)]));
        s.files.push(filesPage([file("f9", 90), file("f8", 80)], 80));

        s.search.rejoined(channel);
        await settle();

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f9", "f8"]);
        expect(s.search.state.files.cursor).toBe(80);
        expect(s.search.state.files.hasMore).toBe(true);
    });

    test("a further page asked while the list is read again after a drop never lands under a gap", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f2", 20)], 20));
        const again = deferred<CallResult>();
        const further = deferred<CallResult>();
        s.files.push(again, further);
        s.search.rejoined(channel);
        const paging = s.search.loadMore();

        again.resolve(filesPage([file("f9", 90)], 90));
        await settle();
        further.resolve(filesPage([file("f1", 10)]));
        await paging;

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f9"]);
        expect(s.search.state.files.cursor).toBe(90);
        expect(s.search.state.files.isLoadingMore).toBe(false);
    });

    test("a second drop while the first's read is out trusts no row held, which a file heard live between them may top", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f1", 10)]));
        s.files.push(deferred<CallResult>(), filesPage([file("f9", 90), file("f8", 80)], 80));

        s.search.rejoined(channel);
        s.search.applyEvent(channel, "message.created", created(90, [carried("f9", "file")]));
        s.search.rejoined(channel);
        await settle();

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f9", "f8"]);
        expect(s.search.state.files.cursor).toBe(80);
    });

    test("a first read still out as the connection drops is asked again under the filters as they stand", async () => {
        const s = filesSetup();
        await s.search.begin({ scope: "conversation", channelId: channel });
        s.files.push(deferred<CallResult>(), filesPage([file("f2", 20)]));
        void s.search.setSubject("files");

        s.search.rejoined(channel);
        await settle();

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f2"]);
        expect(s.search.state.files.isLoading).toBe(false);
    });

    test("a drop with Messages shown lets Files' rows go, so Files reads afresh when chosen", async () => {
        const s = filesSetup();
        await openFiles(s, filesPage([file("f1", 10)]));
        await s.search.setSubject("messages");

        s.search.rejoined(channel);
        expect(s.fileCalls()).toHaveLength(1);
        s.files.push(filesPage([file("f2", 20), file("f1", 10)]));
        await s.search.setSubject("files");

        expect(s.search.state.files.rows.map(r => r.id)).toEqual(["f2", "f1"]);
    });

    test("another room's rejoin, a closed panel and Files never opened read nothing", async () => {
        const s = filesSetup();
        s.search.rejoined(channel);
        await s.search.begin({ scope: "conversation", channelId: channel });
        s.search.rejoined(channel);
        expect(s.fileCalls()).toHaveLength(0);

        s.files.push(filesPage([file("f1", 10)]));
        await s.search.setSubject("files");
        s.search.rejoined(otherChannel);
        s.search.close();
        s.search.rejoined(channel);

        expect(s.fileCalls()).toHaveLength(1);
    });

    test("Messages' results never move live", async () => {
        const s = filesSetup();
        await s.search.begin({ scope: "conversation", channelId: channel });
        s.messages.push(answer([row(5)]));
        s.search.setQuery("hike");
        await s.search.run();

        s.search.applyEvent(channel, "message.deleted", { id: 5, channel_id: channel, deleted_at: "2026-11-28T14:00:00Z" });

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([5]);
    });

    test("when the conversation stops being shown, as when the reader is removed or banned, its Messages and Files results go, and answers on their way are dropped", async () => {
        const s = filesSetup();
        await s.search.begin({ scope: "conversation", channelId: channel });
        s.messages.push(answer([row(5)], true, "c1"));
        s.search.setQuery("hike");
        await s.search.run();
        s.files.push(filesPage([file("f2", 20)], 20));
        await s.search.setSubject("files");
        const page = deferred<CallResult>();
        s.files.push(page);
        const paging = s.search.loadMore();

        await s.search.channelShown(null);
        page.resolve(filesPage([file("f1", 10)]));
        await paging;

        expect(s.search.state.rows).toEqual([]);
        expect(s.search.state.hasMore).toBe(false);
        expect(s.search.state.files.rows).toEqual([]);
        expect(s.search.state.files.hasMore).toBe(false);
        expect(s.search.state.files.isLoadingMore).toBe(false);
        // nothing heard live in the room it showed lists again
        s.search.applyEvent(channel, "message.created", created(30, [carried("a", "file")]));
        expect(s.search.state.files.rows).toEqual([]);
    });

    test("a search of every conversation keeps its results when no conversation is shown", async () => {
        const s = filesSetup();
        await s.search.begin({ scope: "all", channelId: channel });
        s.messages.push(answer([row(5)]));
        s.search.setQuery("hike");
        await s.search.run();

        await s.search.channelShown(null);

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([5]);
    });
});

// #endregion Files
