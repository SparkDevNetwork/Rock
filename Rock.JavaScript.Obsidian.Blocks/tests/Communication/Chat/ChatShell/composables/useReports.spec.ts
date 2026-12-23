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
// Reporting a message or a person to the church's chat moderators. One dialog asks a reason, an
// optional note and whether to block the person too; Report waits for a reason. The report is one
// call; a block asked with it goes after the report is taken, by the blocks' own path. A refusal
// stays in the dialog in its own words; the person reported is never told, and nothing here
// changes what anyone sees.
//
// A refusal is the call path's own: { ok: false, status, error: { code, severity, text? }, retryAfterSeconds },
// a call that reached nothing { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" } }.
/* eslint-disable @typescript-eslint/naming-convention */
import { createReports, ReportSubject, reportThanks } from "../../../../../src/Communication/Chat/ChatShell/composables/useReports.partial";
import { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";
import { ChatPerson } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const jim = "a0000005-0000-4000-8000-000000000000";
const channel = "c0000001-0000-4000-8000-000000000000";

const jimPerson: ChatPerson = { person_alias_guid: jim, nick_name: "Jim", last_name: "Simmons", avatar_url: null };

const aboutMessage: ReportSubject = { kind: "message", channelId: channel, messageId: 42, person: jimPerson };
const aboutPerson: ReportSubject = { kind: "person", channelId: channel, person: jimPerson };

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

async function settle(): Promise<void> {
    for (let i = 0; i < 10; i++) {
        await Promise.resolve();
    }
}

const reported: CallResult = { ok: true, data: { reported: true } };

/** A refusal as the call path answers one, with the platform's status for it. */
function refused(code: string, status: number, text?: string): CallResult {
    return { ok: false, status, error: { code, severity: code.startsWith("authz.") ? "permission" : "failed", ...(text ? { text } : {}) }, retryAfterSeconds: null };
}

/** The reasons and the note limit as the platform's exchange answers them. */
const platformLimits = { report_reasons: ["harassment", "inappropriate", "spam", "at_risk", "other"], report_note_max_length: 1000 };

const unreached: CallResult = { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null };

function build(answers: Array<CallResult | Deferred<CallResult>> = [], options: { blockAnswer?: boolean | Deferred<boolean>, limits?: { report_reasons: string[], report_note_max_length: number } } = {}): {
    reports: ReturnType<typeof createReports>,
    calls: Array<{ name: string, args: Record<string, unknown> }>,
    notices: string[],
    raised: object[],
    blocked: ChatPerson[],
    order: string[]
} {
    const calls: Array<{ name: string, args: Record<string, unknown> }> = [];
    const notices: string[] = [];
    // each toast whole, for what its words do not show
    const raised: object[] = [];
    const blocked: ChatPerson[] = [];
    // what the reports asked of the shell, in order: the report, the block, the toast
    const order: string[] = [];
    const reports = createReports({
        call: (name, args) => {
            calls.push({ name, args });
            order.push(name);
            const answer = answers.shift() ?? reported;
            return "promise" in answer ? answer.promise : Promise.resolve(answer);
        },
        block: person => {
            blocked.push(person);
            order.push("block");
            const answer = options.blockAnswer ?? true;
            return typeof answer === "boolean" ? Promise.resolve(answer) : answer.promise;
        },
        notify: notice => {
            notices.push(notice.text);
            raised.push(notice);
            order.push("notify");
        },
        limits: () => options.limits ?? platformLimits
    });
    return { reports, calls, notices, raised, blocked, order };
}

describe("the report dialog's choices", () => {
    test("the platform's reasons, in its order, each in its own words, with at-risk in its own", () => {
        const { reports } = build();

        expect(reports.reasons().map(reason => reason.value)).toEqual(["harassment", "inappropriate", "spam", "at_risk", "other"]);
        expect(reports.reasons().find(reason => reason.value === "at_risk")?.label).toBe("Someone may be at risk");
        for (const reason of reports.reasons()) {
            expect(reason.label.trim()).not.toBe("");
        }
    });

    test("the reasons follow the platform's list: its order, and one this client has no words for left out", () => {
        const { reports } = build([], { limits: { report_reasons: ["spam", "doxxing", "harassment"], report_note_max_length: 1000 } });

        expect(reports.reasons().map(reason => reason.value)).toEqual(["spam", "harassment"]);
    });

    test("a reason the platform does not list is not sent", async () => {
        const { reports, calls } = build([], { limits: { report_reasons: ["spam"], report_note_max_length: 1000 } });
        reports.ask(aboutMessage);
        reports.state.reason = "harassment";

        expect(reports.canSend()).toBe(false);
        expect(await reports.confirm()).toBe("notSent");
        expect(calls).toEqual([]);
    });

    test("with no reasons from the platform, nothing can be reported", () => {
        const { reports } = build([], { limits: { report_reasons: [], report_note_max_length: 1000 } });

        expect(reports.reasons()).toEqual([]);
    });

    test("asking opens it with no reason, no note and no block, and calls nothing", () => {
        const { reports, calls } = build();

        reports.ask(aboutMessage);

        expect(reports.state.subject).toEqual(aboutMessage);
        expect(reports.state.reason).toBeNull();
        expect(reports.state.note).toBe("");
        expect(reports.state.isAlsoBlocking).toBe(false);
        expect(reports.state.error).toBeNull();
        expect(calls).toEqual([]);
    });

    test("Report waits for a reason", async () => {
        const { reports, calls } = build();
        reports.ask(aboutMessage);

        expect(reports.canSend()).toBe(false);
        expect(await reports.confirm()).toBe("notSent");
        expect(calls).toEqual([]);

        reports.state.reason = "spam";
        expect(reports.canSend()).toBe(true);
    });

    test("a note longer than the platform's limit is not sent", async () => {
        const { reports, calls } = build();
        expect(reports.noteLimit()).toBe(1000);
        reports.ask(aboutMessage);
        reports.state.reason = "other";
        reports.state.note = "x".repeat(1001);

        expect(reports.canSend()).toBe(false);
        expect(await reports.confirm()).toBe("notSent");
        expect(calls).toEqual([]);

        reports.state.note = "x".repeat(1000);
        expect(reports.canSend()).toBe(true);
    });

    test("the note limit is whatever the platform says, not a number of the client's own", () => {
        const { reports } = build([], { limits: { ...platformLimits, report_note_max_length: 20 } });
        reports.ask(aboutMessage);
        reports.state.reason = "other";
        reports.state.note = "x".repeat(21);

        expect(reports.noteLimit()).toBe(20);
        expect(reports.canSend()).toBe(false);
    });

    test("cancelling closes it and calls nothing", async () => {
        const { reports, calls, notices } = build();
        reports.ask(aboutMessage);
        reports.state.reason = "spam";

        reports.cancel();
        await settle();

        expect(reports.state.subject).toBeNull();
        expect(calls).toEqual([]);
        expect(notices).toEqual([]);
    });

    test("each asking starts afresh, whatever the last one held", () => {
        const { reports } = build();
        reports.ask(aboutMessage);
        reports.state.reason = "spam";
        reports.state.note = "again";
        reports.state.isAlsoBlocking = true;
        reports.cancel();

        reports.ask(aboutPerson);

        expect(reports.state.reason).toBeNull();
        expect(reports.state.note).toBe("");
        expect(reports.state.isAlsoBlocking).toBe(false);
    });
});

describe("sending a report", () => {
    test("of a message: chat_report_message with its id, the reason and the note, then the dialog closes and thanks", async () => {
        const { reports, calls, notices } = build();
        reports.ask(aboutMessage);
        reports.state.reason = "harassment";
        reports.state.note = "  He keeps doing this.  ";

        expect(await reports.confirm()).toBe("reported");

        expect(calls).toEqual([{ name: "chat_report_message", args: { p_message_id: 42, p_reason: "harassment", p_note: "He keeps doing this." } }]);
        expect(reports.state.subject).toBeNull();
        expect(notices).toEqual([reportThanks]);
        expect(reportThanks).toBe("Thanks. Your report was sent to your organization's chat moderators.");
    });

    test("of a person: chat_report_person with their alias and the room the card was opened in", async () => {
        const { reports, calls } = build();
        reports.ask(aboutPerson);
        reports.state.reason = "at_risk";

        await reports.confirm();

        expect(calls).toEqual([{ name: "chat_report_person", args: { p_person_alias_guid: jim, p_channel_id: channel, p_reason: "at_risk", p_note: null } }]);
    });

    test("a note of spaces alone is no note", async () => {
        const { reports, calls } = build();
        reports.ask(aboutMessage);
        reports.state.reason = "spam";
        reports.state.note = "   ";

        await reports.confirm();

        expect(calls[0].args.p_note).toBeNull();
    });

    test("the dialog stays, busy, while the report is out, and a second press sends nothing more", async () => {
        const answer = deferred<CallResult>();
        const { reports, calls, notices } = build([answer]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";

        const sending = reports.confirm();
        expect(reports.state.isSending).toBe(true);
        expect(reports.state.subject).toEqual(aboutMessage);
        expect(reports.canSend()).toBe(false);
        expect(await reports.confirm()).toBe("notSent");
        expect(calls).toHaveLength(1);
        expect(notices).toEqual([]);

        answer.resolve(reported);
        expect(await sending).toBe("reported");
        expect(reports.state.isSending).toBe(false);
        expect(reports.state.subject).toBeNull();
    });

    // The platform says when the reporter's own report was already there, and only then, so a
    // report that joins someone else's is thanked like the first and tells nobody of the other.
    test("reporting the same message or person again says it was already reported, in the platform's answer, not thanks", async () => {
        const already: CallResult = { ok: true, data: { reported: true, already_reported: true } };
        const { reports, notices, calls } = build([reported, already, already]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";
        await reports.confirm();

        reports.ask(aboutMessage);
        reports.state.reason = "spam";
        expect(await reports.confirm()).toBe("reported");
        expect(reports.state.subject).toBeNull();

        reports.ask(aboutPerson);
        reports.state.reason = "spam";
        await reports.confirm();

        expect(calls).toHaveLength(3);
        expect(notices).toEqual([reportThanks, "You already reported this message.", "You already reported this person."]);
    });
});

describe("Also block", () => {
    test("ticked, the person is blocked by the blocks' own path once the report is taken, after the thanks", async () => {
        const { reports, blocked, order } = build();
        reports.ask(aboutMessage);
        reports.state.reason = "harassment";
        reports.state.isAlsoBlocking = true;

        expect(await reports.confirm()).toBe("blocked");
        await settle();

        expect(blocked).toEqual([jimPerson]);
        expect(order).toEqual(["chat_report_message", "notify", "block"]);
    });

    test("a block not taken leaves the report sent and says only that, so nothing waits for the person to be drawn blocked", async () => {
        const { reports, blocked } = build([], { blockAnswer: false });
        reports.ask(aboutMessage);
        reports.state.reason = "harassment";
        reports.state.isAlsoBlocking = true;

        expect(await reports.confirm()).toBe("reported");
        expect(blocked).toEqual([jimPerson]);
    });

    test("not ticked, nobody is blocked", async () => {
        const { reports, blocked } = build();
        reports.ask(aboutPerson);
        reports.state.reason = "spam";

        await reports.confirm();
        await settle();

        expect(blocked).toEqual([]);
    });

    test("a refused report blocks nobody, so the person can fix it or cancel", async () => {
        const { reports, blocked } = build([refused("rpc.rate_limited", 429)]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";
        reports.state.isAlsoBlocking = true;

        expect(await reports.confirm()).toBe("notSent");
        await settle();

        expect(blocked).toEqual([]);
        expect(reports.state.isAlsoBlocking).toBe(true);
    });
});

describe("a refused report", () => {
    test("stays in the dialog with every choice kept, in the line under the choices", async () => {
        const { reports, notices } = build([refused("rpc.rate_limited", 429, "You're doing that too often. Try again in a moment.")]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";
        reports.state.note = "again";

        expect(await reports.confirm()).toBe("notSent");

        expect(reports.state.subject).toEqual(aboutMessage);
        expect(reports.state.reason).toBe("spam");
        expect(reports.state.note).toBe("again");
        expect(reports.state.isSending).toBe(false);
        // the send's words for being slowed are not a report's
        expect(reports.state.error).toBe("You've sent a lot of reports. Try again later.");
        expect(notices).toEqual([]);
    });

    test.each([
        ["rpc.message_not_found", 404],
        ["rpc.not_reportable", 409]
    ])("a message gone, %s, says it is no longer available", async (code, status) => {
        const { reports } = build([refused(code, status, "The server's words.")]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";

        await reports.confirm();

        expect(reports.state.error).toBe("This message is no longer available.");
    });

    test("a person gone says they are no longer available", async () => {
        const { reports } = build([refused("rpc.person_not_found", 404, "The server's words.")]);
        reports.ask(aboutPerson);
        reports.state.reason = "spam";

        await reports.confirm();

        expect(reports.state.error).toBe("This person is no longer available.");
    });

    test("a report that reached nothing says so as every save does, never that the person is offline", async () => {
        const { reports } = build([unreached]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";

        await reports.confirm();

        // chat's trouble words, as every failure that may be the connection says where chat was reached
        expect(reports.state.error).toBe("Chat is having trouble right now. Try again in a moment.");
    });

    test("anything else in the server's words", async () => {
        const { reports } = build([refused("rpc.read_only", 503, "Chat is read-only right now.")]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";

        await reports.confirm();

        expect(reports.state.error).toBe("Chat is read-only right now.");
    });

    test("pressing Report again clears the line while the report is out", async () => {
        const { reports } = build([refused("rpc.rate_limited", 429), reported]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";
        await reports.confirm();
        expect(reports.state.error).not.toBeNull();

        const again = reports.confirm();
        expect(reports.state.error).toBeNull();
        expect(await again).toBe("reported");
    });
});

describe("an answer that outlived its dialog", () => {
    test("a report taken after the dialog was cancelled still thanks, and blocks as it was asked", async () => {
        const answer = deferred<CallResult>();
        const { reports, notices, blocked } = build([answer]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";
        reports.state.isAlsoBlocking = true;

        const sending = reports.confirm();
        reports.cancel();
        answer.resolve(reported);
        await sending;
        await settle();

        expect(notices).toEqual([reportThanks]);
        expect(blocked).toEqual([jimPerson]);
    });

    test("a refusal after the dialog was cancelled is said in a toast, since its line is gone", async () => {
        const answer = deferred<CallResult>();
        const { reports, notices, raised } = build([answer]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";

        const sending = reports.confirm();
        reports.cancel();
        answer.resolve(refused("rpc.rate_limited", 429));
        await sending;

        expect(notices).toEqual(["You've sent a lot of reports. Try again later."]);
        // the report did not go, so the toast is a failure, which stays until let go
        expect(raised).toEqual([expect.objectContaining({ tone: "failure" })]);
        expect(reports.state.error).toBeNull();
    });

    test("a refusal after another report was asked leaves the new dialog's line alone", async () => {
        const answer = deferred<CallResult>();
        const { reports } = build([answer]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";

        const sending = reports.confirm();
        reports.cancel();
        reports.ask(aboutPerson);
        answer.resolve(refused("rpc.rate_limited", 429));
        await sending;

        expect(reports.state.subject).toEqual(aboutPerson);
        expect(reports.state.error).toBeNull();
    });

    test("once stopped, nothing is asked, and no answer still out reaches the screen", async () => {
        const answer = deferred<CallResult>();
        const { reports, notices, blocked, calls } = build([answer]);
        reports.ask(aboutMessage);
        reports.state.reason = "spam";
        reports.state.isAlsoBlocking = true;

        const sending = reports.confirm();
        reports.stop();
        answer.resolve(reported);
        expect(await sending).toBe("notSent");
        await settle();

        expect(notices).toEqual([]);
        expect(blocked).toEqual([]);
        expect(reports.state.subject).toBeNull();

        reports.ask(aboutPerson);
        expect(reports.state.subject).toBeNull();
        expect(calls).toHaveLength(1);
    });
});
