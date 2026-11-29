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
// Message search: the query typed, the scope (this conversation or all), the From and Date
// filters, the pages of results and the cursor that continues them.
//
// Enter runs a search and typing alone does not, since whole words only means a half-typed word
// finds nothing. A scope, From or Date change runs it again at once when a query has been run. A
// room switch runs it again only while scoped to the conversation. Only the newest ask's answer
// reaches the screen. Every row is written through the reader's mask; a blocked sender's rows are
// dropped. The screen draws only the message, the words to mark and the rooms, so a row of a shape
// a later ranker sends draws as a keyword row does.
import { createSearch, searchDateSince } from "../../../../../src/Communication/Chat/ChatShell/composables/useSearch.partial";
import { MessageMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";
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
    calls: Array<Record<string, unknown>>,
    answers: Array<CallResult | Deferred<CallResult>>,
    blocked: Set<string>,
    clock: { now: number }
} {
    const calls: Array<Record<string, unknown>> = [];
    const answers: Array<CallResult | Deferred<CallResult>> = [];
    const blocked = new Set<string>();
    const clock = { now: Date.parse("2026-11-28T15:00:00Z") };
    const search = createSearch({
        call: async (name, args) => {
            expect(name).toBe("chat_search_messages");
            calls.push(args);
            const next = answers.shift() ?? answer([]);
            return "promise" in next ? next.promise : next;
        },
        mask: maskOver(blocked),
        now: () => clock.now
    });
    return { search, calls, answers, blocked, clock };
}

const annaRow: PersonRow = { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null };

// #endregion Fixtures

describe("running a search", () => {
    test("typing alone asks nothing; Enter asks for the words in the conversation it was opened on", async () => {
        const s = setup();
        s.search.begin({ scope: "conversation", channelId: channel, entrance: "header" });

        s.search.setQuery("hike");
        await settle();
        expect(s.calls).toEqual([]);

        s.answers.push(answer([row(5)]));
        await s.search.run();

        expect(s.calls).toEqual([{ p_query: "hike", p_channel_id: channel, p_from: null, p_since: null, p_until: null, p_cursor: null, p_limit: 20 }]);
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([5]);
        expect(s.search.state.ranQuery).toBe("hike");
    });

    test("the sidebar's entrance asks across every conversation, with the query it carried run at once", async () => {
        const s = setup();
        s.answers.push(answer([row(5)]));

        await s.search.begin({ scope: "all", channelId: channel, query: "hike", entrance: "sidebar" });

        expect(s.calls[0]).toMatchObject({ p_query: "hike", p_channel_id: null });
        expect(s.search.state.query).toBe("hike");
    });

    test("under two letters says so under the field and asks nothing", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null, entrance: "sidebar" });
        s.search.setQuery(" h ");

        await s.search.run();

        expect(s.calls).toEqual([]);
        expect(s.search.state.fieldNote).toBe("Type at least 2 letters.");

        s.search.setQuery("hi");
        expect(s.search.state.fieldNote).toBeNull();
    });

    test("a query of left-out words only is refused by the platform, and the field asks for a word", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null, entrance: "sidebar" });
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
        s.search.begin({ scope: "all", channelId: null, entrance: "sidebar" });
        s.search.setQuery("hike plans for the ridge on saturday morning early");

        await s.search.run();

        expect(s.calls).toEqual([]);
        expect(s.search.state.fieldNote).toBe("Use 8 words or fewer.");
        expect(s.search.state.ranQuery).toBeNull();
    });

    test("the sidebar's carried query of more than eight words says so too, and asks nothing", async () => {
        const s = setup();

        await s.search.begin({ scope: "all", channelId: null, query: "one two three four five six seven eight nine", entrance: "sidebar" });

        expect(s.calls).toEqual([]);
        expect(s.search.state.fieldNote).toBe("Use 8 words or fewer.");
    });

    test("words are counted as the platform counts them: an excluded word counts, or does not, a hyphenated word counts whole and by its parts", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null, entrance: "sidebar" });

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
        s.search.begin({ scope: "all", channelId: null, entrance: "sidebar" });
        s.search.setQuery("hike");
        s.answers.push(refusal("network.offline", 0));

        await s.search.run();

        expect(s.search.state.error?.code).toBe("network.offline");
        expect(s.search.state.fieldNote).toBeNull();
        expect(s.search.state.isLoading).toBe(false);
    });

    test("an answer to an older ask is dropped, so a slow answer never covers a newer one", async () => {
        const s = setup();
        s.search.begin({ scope: "all", channelId: null, entrance: "sidebar" });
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
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        expect(s.search.state.hasMore).toBe(true);
        await s.search.loadMore();

        expect(s.calls[1]).toMatchObject({ p_query: "hike", p_cursor: "k1.29" });
        expect(s.search.state.rows.map(r => r.message.id)).toEqual([30, 29, 28]);
        expect(s.search.state.hasMore).toBe(false);
    });

    test("a short page with more behind it is marked, and continues from the cursor", async () => {
        const s = setup();
        s.answers.push(answer([row(30)], true, "k1.900"), answer([], true, "k1.400"));
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        expect(s.search.state.isShortPage).toBe(true);
        await s.search.loadMore();

        expect(s.calls[1]).toMatchObject({ p_cursor: "k1.900" });
        expect(s.search.state.isShortPage).toBe(true);
        expect(s.search.state.cursor).toBe("k1.400");
    });

    test("a full page is not short", async () => {
        const s = setup();
        s.answers.push(answer(Array.from({ length: 20 }, (_, i) => row(100 - i)), true, "k1.81"));
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        expect(s.search.state.isShortPage).toBe(false);
    });

    test("a row already on screen is never drawn twice", async () => {
        const s = setup();
        s.answers.push(answer([row(30), row(29)], true, "k1.29"), answer([row(29), row(28)], false));
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });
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
        await s.search.begin({ scope: "conversation", channelId: channel, query: "hike", entrance: "header" });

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
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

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
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });
        await s.search.setDate("week");

        s.clock.now += 3_600_000;
        await s.search.loadMore();

        expect(s.calls[2]).toMatchObject({ p_query: "hike", p_channel_id: null, p_from: null, p_since: "2026-11-21T15:00:00.000Z", p_cursor: "k1.900" });
    });
});

describe("filters", () => {
    test("a scope, From or Date change runs the search again at once", async () => {
        const s = setup();
        await s.search.begin({ scope: "conversation", channelId: channel, query: "hike", entrance: "header" });

        await s.search.setScope("all");
        await s.search.setFrom(annaRow);
        await s.search.setDate("week");

        expect(s.calls.map(c => [c.p_channel_id, c.p_from, c.p_since])).toEqual([
            [channel, null, null],
            [null, null, null],
            [null, anna, null],
            [null, anna, "2026-11-21T15:00:00.000Z"]
        ]);
    });

    test("with the field emptied, a filter change runs the search on screen again", async () => {
        const s = setup();
        await s.search.begin({ scope: "conversation", channelId: channel, query: "hike", entrance: "header" });

        s.search.setQuery("h");
        await s.search.setFrom(annaRow);

        expect(s.calls[1]).toMatchObject({ p_query: "hike", p_from: anna, p_cursor: null });
    });

    test("before any search is run, a filter change asks nothing", async () => {
        const s = setup();
        s.search.begin({ scope: "conversation", channelId: channel, entrance: "header" });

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

    test("a room switch runs the search again there while scoped to the conversation", async () => {
        const s = setup();
        await s.search.begin({ scope: "conversation", channelId: channel, query: "hike", entrance: "header" });

        await s.search.channelShown(otherChannel);

        expect(s.calls[1]).toMatchObject({ p_channel_id: otherChannel });
        expect(s.search.state.channelId).toBe(otherChannel);
    });

    test("a room switch leaves a search of every conversation untouched", async () => {
        const s = setup();
        await s.search.begin({ scope: "all", channelId: channel, query: "hike", entrance: "sidebar" });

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
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([3, 9, 5]);
        expect(s.search.state.rooms[otherChannel]?.title).toBe("hikers");
    });

    test("a row of a later ranker's shape draws as a keyword row does: its message and words, and nothing it does not know", async () => {
        const s = setup();
        s.answers.push(answer([row(4, { score: 0.42, passage: "a later ranker's passage", highlights: ["hike", 7, null] })]));
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        expect(s.search.state.rows).toEqual([{ channel_id: channel, parent_id: null, message: message(4), highlights: ["hike"] }]);
    });

    test("a blocked sender's rows are dropped as the page is written", async () => {
        const s = setup();
        s.blocked.add(ben);
        s.answers.push(answer([row(3), row(4, { message: message(4, { person_alias_guid: ben }) })]));
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([3]);
    });

    test("a block made while results show drops that person's rows and masks quotes of them, in place", async () => {
        const s = setup();
        const quoting = message(5, { quoted: { id: 2, person_alias_guid: ben, sender_nick_name: "Ben", sender_last_name: "Okafor", body: "hike?" } as unknown as TimelineMessage["quoted"] });
        s.answers.push(answer([row(3, { message: message(3, { person_alias_guid: ben }) }), row(5, { message: quoting })]));
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        s.blocked.add(ben);
        s.search.remask();

        expect(s.search.state.rows.map(r => r.message.id)).toEqual([5]);
        expect((s.search.state.rows[0].message.quoted as unknown as Record<string, unknown>).sender_nick_name).toBeNull();
    });

    test("the row opened is the current one", async () => {
        const s = setup();
        s.answers.push(answer([row(3)]));
        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        s.search.opened(3);

        expect(s.search.state.currentId).toBe(3);
    });
});

describe("closing and stopping", () => {
    test("a close drops an answer still on its way, and the next begin starts from nothing", async () => {
        const s = setup();
        const slow = deferred<CallResult>();
        s.answers.push(slow);
        const running = s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        s.search.close();
        slow.resolve(answer([row(1)]));
        await running;
        expect(s.search.state.rows).toEqual([]);

        s.search.begin({ scope: "conversation", channelId: channel, entrance: "header" });
        expect(s.search.state.query).toBe("");
        expect(s.search.state.ranQuery).toBeNull();
    });

    test("once stopped nothing is asked", async () => {
        const s = setup();
        s.search.stop();

        await s.search.begin({ scope: "all", channelId: null, query: "hike", entrance: "sidebar" });

        expect(s.calls).toEqual([]);
    });
});
