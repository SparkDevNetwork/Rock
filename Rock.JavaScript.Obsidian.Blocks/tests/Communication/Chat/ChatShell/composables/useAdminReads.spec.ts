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
// The administrators' reads Chat settings lists: asked only for a Chat Administrator, a page of 20
// newest first, the next page after the last read held by its whole cursor, a refusal kept as the
// list's failure, and nothing landing once the session ended.
/* eslint-disable @typescript-eslint/naming-convention */
import { createAdminReads } from "../../../../../src/Communication/Chat/ChatShell/composables/useAdminReads.partial";
import { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";
import { AdminRead } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

/**
 * A read in the exact shape chat_list_admin_reads answers each one: the reader as the person their
 * primary row names, and beside it the alias the read was recorded under, which differs once the
 * reader's aliases were merged.
 */
function read(n: number): AdminRead {
    return {
        reader: { person_alias_guid: `a0000000-0000-4000-8000-${String(n).padStart(12, "0")}`, nick_name: "Reader", last_name: String(n), avatar_url: null },
        reader_alias: `b0000000-0000-4000-8000-${String(n).padStart(12, "0")}`,
        channel_id: `c0000000-0000-4000-8000-${String(n).padStart(12, "0")}`,
        channel_name: `room-${n}`,
        read_at: new Date(Date.UTC(2026, 10, 28, 12, 0) - n * 60000).toISOString()
    };
}

function reads(count: number, from = 0): AdminRead[] {
    return Array.from({ length: count }, (_, i) => read(from + i));
}

function setup(isChatAdministrator = true): { adminReads: ReturnType<typeof createAdminReads>, calls: Array<{ name: string, args: Record<string, unknown>, answer: Deferred<CallResult> }> } {
    const calls: Array<{ name: string, args: Record<string, unknown>, answer: Deferred<CallResult> }> = [];
    const adminReads = createAdminReads({
        call: (name, args) => {
            const answer = deferred<CallResult>();
            calls.push({ name, args, answer });
            return answer.promise;
        },
        isChatAdministrator
    });
    return { adminReads, calls };
}

function ok(data: unknown): CallResult {
    return { ok: true, data };
}

describe("the administrators' reads", () => {
    test("are never asked for anyone but a Chat Administrator", async () => {
        const s = setup(false);

        await s.adminReads.load();

        expect(s.calls).toEqual([]);
        expect(s.adminReads.state.listState).toBe("idle");
    });

    test("load a first page of 20, loading until it lands, newest first as answered", async () => {
        const s = setup();

        const loading = s.adminReads.load();
        expect(s.adminReads.state.listState).toBe("loading");
        expect(s.calls.map(c => [c.name, c.args])).toEqual([["chat_list_admin_reads", { p_limit: 20 }]]);

        s.calls[0].answer.resolve(ok({ reads: reads(3) }));
        await loading;

        expect(s.adminReads.state.listState).toBe("loaded");
        expect(s.adminReads.state.reads.map(r => r.channel_name)).toEqual(["room-0", "room-1", "room-2"]);
        expect(s.adminReads.state.hasMore).toBe(false);
    });

    // The platform orders the reads by the alias each was recorded under, not by the person it names
    // now, so the cursor's middle key is that recorded alias: a merged reader's person would page
    // from the wrong place.
    test("a full page offers more, and Show more asks the page after the last read by its whole cursor, the reader as recorded", async () => {
        const s = setup();
        const first = reads(20);
        const loading = s.adminReads.load();
        s.calls[0].answer.resolve(ok({ reads: first }));
        await loading;
        expect(s.adminReads.state.hasMore).toBe(true);

        const more = s.adminReads.loadMore();
        expect(s.adminReads.state.isLoadingMore).toBe(true);
        const last = first[19];
        expect(s.calls[1].args).toEqual({ p_limit: 20, p_before_at: last.read_at, p_before_reader: last.reader_alias, p_before_channel: last.channel_id });

        s.calls[1].answer.resolve(ok({ reads: reads(2, 20) }));
        await more;

        expect(s.adminReads.state.reads).toHaveLength(22);
        expect(s.adminReads.state.hasMore).toBe(false);
        expect(s.adminReads.state.isLoadingMore).toBe(false);
    });

    test("Show more asks nothing while a page is out or once the list has ended", async () => {
        const s = setup();
        const loading = s.adminReads.load();
        void s.adminReads.loadMore();
        s.calls[0].answer.resolve(ok({ reads: reads(2) }));
        await loading;

        await s.adminReads.loadMore();

        expect(s.calls).toHaveLength(1);
    });

    test("a first page refused is the list's failure, with the refusal", async () => {
        const s = setup();

        const loading = s.adminReads.load();
        s.calls[0].answer.resolve({ ok: false, status: 403, error: { code: "authz.not_administrator", severity: "permission", text: "Only Chat Administrators can read private channels they aren't in." }, retryAfterSeconds: null });
        await loading;

        expect(s.adminReads.state.listState).toBe("failed");
        expect(s.adminReads.state.error?.code).toBe("authz.not_administrator");
        expect(s.adminReads.state.reads).toEqual([]);
    });

    test("a next page that failed keeps the reads held and says why", async () => {
        const s = setup();
        const loading = s.adminReads.load();
        s.calls[0].answer.resolve(ok({ reads: reads(20) }));
        await loading;

        const more = s.adminReads.loadMore();
        s.calls[1].answer.resolve({ ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null });
        await more;

        expect(s.adminReads.state.reads).toHaveLength(20);
        expect(s.adminReads.state.moreError?.code).toBe("rpc.transport");
        expect(s.adminReads.state.hasMore).toBe(true);
    });

    test("each opening reads the first page afresh, the newest answer kept", async () => {
        const s = setup();
        const first = s.adminReads.load();
        const second = s.adminReads.load();

        s.calls[1].answer.resolve(ok({ reads: reads(1, 5) }));
        s.calls[0].answer.resolve(ok({ reads: reads(3) }));
        await Promise.all([first, second]);

        expect(s.adminReads.state.reads.map(r => r.channel_name)).toEqual(["room-5"]);
    });

    test("once stopped, nothing more is asked and no answer lands", async () => {
        const s = setup();
        const loading = s.adminReads.load();

        s.adminReads.stop();
        s.calls[0].answer.resolve(ok({ reads: reads(3) }));
        await loading;
        await s.adminReads.load();

        expect(s.adminReads.state.reads).toEqual([]);
        expect(s.calls).toHaveLength(1);
    });
});
