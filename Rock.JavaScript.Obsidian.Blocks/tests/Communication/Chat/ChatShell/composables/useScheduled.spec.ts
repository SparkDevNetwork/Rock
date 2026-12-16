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
import { createDrafts } from "../../../../../src/Communication/Chat/ChatShell/composables/useDrafts.partial";
import { createScheduled, scheduleBlock, scheduledLine } from "../../../../../src/Communication/Chat/ChatShell/composables/useScheduled.partial";

function roomDrafts(): ReturnType<typeof createDrafts> {
    return createDrafts({ storage: null, signInMark: null, tenantId: "tenant", personAliasGuid: "author" });
}

const at = "2027-01-03T09:00";
const now = "2027-01-02T23:59";
const row = { id: "332485ea-bbed-4784-9aaf-a3ce8bcc23d3", revision: 1, channel: { channel_id: "room", name: "Team", icon_url: null }, body: "hello", pieces: null, send_at: new Date(at).toISOString(), not_posted_reason: null };

test.each(["file", "GIF", "quote"])("the clock explains a waiting %s", item => {
    expect(scheduleBlock(item === "file", item === "GIF", item === "quote")).toBe(`Only words can be scheduled. Remove the ${item} to send later.`);
});

test("a failure beats a waiting line and a choice takes its place", () => {
    const failed = { ...row, id: "other", not_posted_reason: "late" };
    expect(scheduledLine([row, failed], "room", now, null)?.kind).toBe("error");
    expect(scheduledLine([row, failed], "room", now, at)).toBeNull();
    expect(scheduledLine([row], "elsewhere", now, null)).toBeNull();
    expect(scheduledLine([row], "room", now, null)?.when).toContain("tomorrow");
    expect(scheduledLine([row, row], "room", at, null)?.lead).toContain("2 messages");
});

test("a late answer cannot put a prior session's private words back", async () => {
    const queue = createScheduled(async () => ({ ok: true, data: { messages: [row] } }));
    const read = queue.refresh();
    queue.stop();
    await read;
    expect(queue.state.rows).toEqual([]);
});

test("a refusal keeps the chosen time in that room and the next edit clears the reason", async () => {
    const queue = createScheduled(async () => ({ ok: false, status: 400, error: { code: "rpc.bad_request", text: "Too soon.", severity: "failed" }, retryAfterSeconds: null }), roomDrafts());
    queue.choose("room", at);
    await queue.schedule("room", "hello", at);
    expect(queue.choice("room")).toMatchObject({ at, error: "Too soon." });
    expect(queue.choice("other").at).toBeNull();
    queue.edited("room");
    expect(queue.choice("room").error).toBeNull();
    queue.stop();
});

test("a lost answer and list retry only the same id, then correct its words at the listed revision", async () => {
    const drafts = roomDrafts();
    const calls: unknown[] = [];
    let id: unknown;
    const queue = createScheduled(async (name, args) => {
        calls.push([name, args]);
        id ??= args.p_id;
        if (calls.length <= 2) {
            return { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null };
        }
        return { ok: true, data: name === "chat_scheduled_list"
            ? { messages: [{ ...row, body: "Correction" }, { ...row, id, revision: 3 }] }
            : { id, revision: 1, send_at: row.send_at, pieces: null } };
    }, drafts);
    drafts.write("room", row.body);
    queue.choose("room", at);
    await queue.schedule("room", row.body, at);
    expect(queue.choice("room").error).toContain("check again");
    drafts.write("room", "Correction");
    await queue.schedule("room", "Correction", at);
    expect(id).toEqual(expect.any(String));
    const args = { p_channel_id: "room", p_id: id, p_send_at: row.send_at };
    expect(calls).toEqual([
        ["chat_schedule_message", { ...args, p_body: row.body }],
        ["chat_scheduled_list", {}],
        ["chat_schedule_message", { ...args, p_body: "Correction" }],
        ["chat_scheduled_list", {}],
        ["chat_scheduled_edit", { p_id: id, p_revision: 3, p_body: "Correction" }],
        ["chat_scheduled_list", {}]
    ]);
    expect(drafts.of("room").text).toBe("");
    expect(queue.choice("room").at).toBeNull();
    queue.stop();
});

test("another message with identical words and time cannot confirm a lost answer", async () => {
    const drafts = roomDrafts();
    drafts.write("room", row.body);
    const queue = createScheduled(async name => name === "chat_schedule_message"
        ? { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null }
        : { ok: true, data: { messages: [row] } }, drafts);
    queue.choose("room", at);
    await queue.schedule("room", row.body, at);
    expect(drafts.of("room").text).toBe(row.body);
    expect(queue.choice("room").error).toBeTruthy();
    queue.stop();
});

test.each([true, false])("a stale save closes only when both words and instant match, same time %s", async same => {
    const changed = { code: "rpc.message_changed", severity: "failed" as const };
    const fresh = { ...row, revision: 2, body: "New words", send_at: same ? row.send_at : "2027-01-03T18:15:00Z" };
    const queue = createScheduled(async name => name === "chat_scheduled_list"
        ? { ok: true, data: { messages: [fresh] } }
        : { ok: false, status: 409, error: changed, retryAfterSeconds: null });
    expect(await queue.change(row, fresh.body)).toEqual(same ? null : changed);
    expect(queue.state.rows).toEqual([fresh]);
    queue.stop();
});

test("a silent failure is discovered one minute after the next due time and stays seen across refreshes", async () => {
    jest.useFakeTimers();
    try {
        jest.setSystemTime(new Date(now));
        const due = { ...row, send_at: new Date(Date.now() + 120000).toISOString() };
        const call = jest.fn(async () => ({ ok: true as const, data: { messages: [due] } }));
        const queue = createScheduled(call);
        await queue.refresh();
        expect(call).toHaveBeenCalledTimes(1);
        await jest.advanceTimersByTimeAsync(179999);
        expect(call).toHaveBeenCalledTimes(1);
        Object.assign(due, { not_posted_reason: "late" });
        await jest.advanceTimersByTimeAsync(1);
        expect(call).toHaveBeenCalledTimes(2);
        expect(queue.state.hasDot).toBe(true);
        queue.markSeen();
        await queue.refresh();
        expect(queue.state.hasDot).toBe(false);
        queue.stop();
    }
    finally {
        jest.useRealTimers();
    }
});

test("a confirmed edit stays visible when the following read fails", async () => {
    const queue = createScheduled(async name => name === "chat_scheduled_edit"
        ? { ok: true, data: { ...row, revision: 2 } }
        : { ok: false, status: 500, error: { code: "rpc.server_error", severity: "failed" }, retryAfterSeconds: null });
    queue.state.rows = [{ ...row, not_posted_reason: "late" }];
    await queue.change(row, "New words", at);
    expect(queue.state.rows).toEqual([{ ...row, revision: 2, body: "New words" }]);
    queue.stop();
});

test("a successful answer only clears the draft it sent", async () => {
    const drafts = roomDrafts();
    drafts.write("room", "Sent");
    const queue = createScheduled(async (_name, args) => ({ ok: true, data: { id: args.p_id, revision: 1, messages: [] } }), drafts);
    queue.choose("room", at);
    const sent = drafts.of("room").later?.id;
    const answer = queue.schedule("room", "Sent", at);
    drafts.write("room", "Other words");
    await answer;
    expect(drafts.of("room").text).toBe("Other words");
    expect(drafts.of("room").later?.id).not.toBe(sent);
    expect(queue.choice("room")).toMatchObject({ at, saving: false });
    queue.stop();
});

test("retrying new words leaves a later change to the time alone", async () => {
    const drafts = roomDrafts();
    drafts.write("room", "Correction");
    drafts.setLater("room", { id: row.id, sendAt: row.send_at });
    const edits: unknown[] = [];
    const queue = createScheduled(async (name, args) => {
        if (name === "chat_scheduled_edit") {
            edits.push(args);
        }
        return { ok: true, data: name === "chat_scheduled_list"
            ? { messages: [{ ...row, revision: 2, send_at: "2027-01-04T09:00:00Z" }] }
            : row };
    }, drafts);
    await queue.schedule("room", "Correction", at);
    expect(edits).toEqual([{ p_id: row.id, p_revision: 2, p_body: "Correction" }]);
    queue.stop();
});
