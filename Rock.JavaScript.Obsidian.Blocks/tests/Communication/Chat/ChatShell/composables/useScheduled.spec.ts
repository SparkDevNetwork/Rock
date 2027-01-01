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
    const drafts = roomDrafts();
    drafts.write("room", "hello");
    const ids: unknown[] = [];
    const queue = createScheduled(async (_name, args) => {
        ids.push(args.p_id);
        return { ok: false, status: 400, error: { code: "rpc.bad_request", text: "Too soon.", severity: "failed" }, retryAfterSeconds: null };
    }, drafts);
    queue.choose("room", at);
    await queue.schedule("room");
    expect(drafts.of("room").later?.asked).toBeUndefined();
    await queue.schedule("room");
    expect(new Set(ids).size).toBe(2);
    expect(queue.choice("room")).toMatchObject({ at, error: "Too soon." });
    expect(queue.choice("other").at).toBeNull();
    queue.edited("room");
    expect(queue.choice("room").error).toBeNull();
    queue.stop();
});

test("a lost answer repeats only the frozen create and keeps a correction from another tab", async () => {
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
            ? { messages: [{ ...row, id, body: "Correction", revision: 3 }] }
            : { id, revision: 1, send_at: row.send_at, pieces: null } };
    }, drafts);
    drafts.write("room", row.body);
    queue.choose("room", at);
    await queue.schedule("room");
    expect(queue.choice("room").error).toContain("Couldn't confirm");
    queue.choose("room", null);
    queue.choose("room", now);
    expect(drafts.of("room").later?.asked).toEqual({ id, body: row.body });
    await queue.schedule("room");
    expect(queue.state.rows.map(item => item.body)).toEqual(["Correction"]);
    expect(id).toEqual(expect.any(String));
    const args = { p_channel_id: "room", p_id: id, p_send_at: row.send_at };
    expect(calls).toEqual([
        ["chat_schedule_message", { ...args, p_body: row.body }],
        ["chat_scheduled_list", {}],
        ["chat_schedule_message", { ...args, p_body: row.body }],
        ["chat_scheduled_list", {}]
    ]);
    expect(drafts.of("room").text).toBe("");
    expect(queue.choice("room").at).toBeNull();
    queue.stop();
});

test.each([
    ["the same words go under the first tab's id", "hello", 2],
    ["other words wait for its answer", "hello again", 1]
])("scheduled in a second tab before it hears of the first tab's unanswered request, %s", async (_what, text, times) => {
    window.localStorage.clear();
    const device = { storage: window.localStorage, signInMark: () => ({ owner: "author", kept: true }), tenantId: "tenant", personAliasGuid: "author" };
    const asked: unknown[] = [];
    const tabs = [createDrafts(device), createDrafts(device)];
    const [first, second] = tabs.map(drafts => createScheduled(async (name, args) => {
        if (name === "chat_schedule_message") {
            asked.push(args.p_id);
        }
        return { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null };
    }, drafts));
    tabs.forEach((drafts, index) => drafts.write("room", index ? text : "hello"));
    second.choose("room", at);
    first.choose("room", at);

    await first.schedule("room");
    await second.schedule("room");

    expect(asked).toHaveLength(times);
    expect(new Set(asked).size).toBe(1);
    first.stop();
    second.stop();
    tabs.forEach(drafts => drafts.stop());
    window.localStorage.clear();
});

test("words scheduled over another tab's request stand behind it, and come to the box with a refusal", async () => {
    window.localStorage.clear();
    const device = { storage: window.localStorage, signInMark: () => ({ owner: "author", kept: true }), tenantId: "tenant", personAliasGuid: "author" };
    const [here, there] = [createDrafts(device), createDrafts(device)];
    const call = jest.fn(async () => ({ ok: false as const, status: 0, error: { code: "rpc.transport", severity: "failed" as const }, retryAfterSeconds: null }));
    const [first, second] = [here, there].map(drafts => createScheduled(call, drafts));
    second.choose("room", at);
    here.write("room", "hello");
    first.choose("room", at);
    await first.schedule("room");
    const asked = here.of("room").later?.asked;
    call.mockClear();

    there.write("room", "Other words");
    await second.schedule("room");

    expect(call).not.toHaveBeenCalled();
    expect(there.of("room")).toMatchObject({ text: "hello", later: { asked, returned: "Other words" } });
    there.finishLater("room", asked?.id ?? "", "refused");
    expect(there.of("room").text).toBe("hello\n\nOther words");
    first.stop();
    second.stop();
    [here, there].forEach(drafts => drafts.stop());
    window.localStorage.clear();
});

test("another message with identical words and time cannot confirm a lost answer", async () => {
    const drafts = roomDrafts();
    drafts.write("room", row.body);
    const queue = createScheduled(async name => name === "chat_schedule_message"
        ? { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null }
        : { ok: true, data: { messages: [row] } }, drafts);
    queue.choose("room", at);
    await queue.schedule("room");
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
    queue.state.rows = [row];
    queue.edit(row);
    await queue.saveEdit(row, fresh.body);
    expect(queue.queuedEdit.value?.error ?? null).toEqual(same ? null : changed);
    expect(queue.queuedEdit.value === null).toBe(same);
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
    queue.edit(row);
    await queue.saveEdit(row, "New words", at);
    expect(queue.state.rows).toEqual([{ ...row, revision: 2, body: "New words" }]);
    queue.stop();
});

test("a successful answer only clears the draft it sent", async () => {
    const drafts = roomDrafts();
    drafts.write("room", "Sent");
    const queue = createScheduled(async (_name, args) => ({ ok: true, data: { id: args.p_id, revision: 1, messages: [] } }), drafts);
    queue.choose("room", at);
    const answer = queue.schedule("room");
    const sent = drafts.of("room").later?.asked?.id;
    expect(sent).toBeTruthy();
    drafts.write("room", "Other words");
    await answer;
    expect(drafts.of("room").text).toBe("Other words");
    expect(drafts.of("room").later?.asked?.id).not.toBe(sent);
    expect(queue.choice("room")).toMatchObject({ at, saving: false });
    queue.stop();
});

test("a repeated create leaves a later change to the time and words alone", async () => {
    const drafts = roomDrafts();
    drafts.write("room", "Correction");
    drafts.setLater("room", { asked: { id: row.id, body: "Correction" }, sendAt: row.send_at });
    const fresh = { ...row, revision: 2, send_at: "2027-01-04T09:00:00Z" };
    const call = jest.fn(async (name: string) => ({ ok: true as const, data: name === "chat_scheduled_list" ? { messages: [fresh] } : row }));
    const queue = createScheduled(call, drafts);
    await queue.schedule("room");
    expect(call.mock.calls.map(([name]) => name)).toEqual(["chat_schedule_message", "chat_scheduled_list"]);
    expect(queue.state.rows).toEqual([fresh]);
    queue.stop();
});

test("Stop leaves ordinary words, a warning and a new id next time", async () => {
    const drafts = roomDrafts();
    drafts.write("room", "Keep");
    const queue = createScheduled(async () => ({ ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null }), drafts);
    queue.choose("room", at);
    await queue.schedule("room");
    const first = drafts.of("room").later?.asked?.id;
    expect(first).toBeTruthy();
    queue.stopChecking("room");
    expect(drafts.of("room")).toMatchObject({ text: "Keep", later: undefined });
    expect(queue.choice("room").error).toContain("Look under Activity");
    queue.choose("room", at);
    await queue.schedule("room");
    expect(drafts.of("room").later?.asked?.id).not.toBe(first);
    queue.stop();
});

test("a change in device zone does not change the instant sent", async () => {
    const drafts = roomDrafts();
    drafts.write("room", "Keep");
    const call = jest.fn(async () => ({ ok: true as const, data: { messages: [] } }));
    const queue = createScheduled(call, drafts);
    queue.choose("room", at);
    const hour = jest.spyOn(Date.prototype, "getHours").mockReturnValue(6);
    try {
        await queue.schedule("room");
        expect(call).toHaveBeenCalledWith("chat_schedule_message", expect.objectContaining({ p_send_at: row.send_at }));
    }
    finally {
        hour.mockRestore();
        queue.stop();
    }
});

test("a conflict without a fresh read never borrows a background revision", async () => {
    const revisions: unknown[] = [];
    const queue = createScheduled(async (name, args) => {
        if (name === "chat_scheduled_list") {
            return { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null };
        }
        revisions.push(args.p_revision);
        return { ok: false, status: 409, error: { code: "rpc.message_changed", severity: "failed" }, retryAfterSeconds: null };
    });
    queue.state.rows = [row];
    queue.edit(row);
    queue.state.rows = [{ ...row, revision: 2, body: "Unseen" }];
    await queue.saveEdit(row, "My words");
    expect(queue.queuedEdit.value?.error?.text).toContain("Try again");
    await queue.saveEdit(row, "My words");
    expect(revisions).toEqual([1, 1]);
    queue.stop();
});

test("a lost time change repeats its UTC instant even after changing zone", async () => {
    const calls: unknown[] = [];
    const queue = createScheduled(async (_name, args) => {
        calls.push(args);
        return { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null };
    });
    queue.state.rows = [row];
    queue.edit(row);
    await queue.saveEdit(row, "My words", at);
    const hour = jest.spyOn(Date.prototype, "getHours").mockReturnValue(6);
    try {
        await queue.saveEdit(row, "Different words");
        expect(calls).toEqual([calls[0], calls[0]]);
        expect(calls[0]).toMatchObject({ p_revision: 1, p_body: "My words", p_send_at: row.send_at });
    }
    finally {
        hour.mockRestore();
        queue.stop();
    }
});

test("a refused repeat keeps the original request locked with its reason", async () => {
    const drafts = roomDrafts();
    drafts.write("room", row.body);
    const calls: unknown[] = [];
    const queue = createScheduled(async (name, args) => {
        if (name === "chat_scheduled_list") {
            return { ok: true, data: { messages: [] } };
        }
        calls.push(args);
        return calls.length === 1
            ? { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null }
            : { ok: false, status: 400, error: { code: "rpc.bad_request", text: "Too soon.", severity: "failed" }, retryAfterSeconds: null };
    }, drafts);
    queue.choose("room", at);
    await queue.schedule("room");
    await queue.schedule("room");
    queue.choose("room", null);
    expect(queue.choice("room").error).toContain("Too soon.");
    expect(queue.choice("room").asked?.body).toBe(row.body);
    await queue.schedule("room");
    expect(calls).toEqual([calls[0], calls[0], calls[0]]);
    queue.stopChecking("room");
    expect(drafts.of("room")).toMatchObject({ text: row.body, later: undefined });
    queue.stop();
});
