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
// The message a person's own AI prepared: found without a timer, opened, held until the person is in
// the box on a page in front, and sent by them alone, under its own key.
import { flushPromises } from "@vue/test-utils";
import { AiActivityOutcome, AiAnswer, AiCalls, AiMessage, AiMessages, createAiCalls } from "../../../../../src/Communication/Chat/ChatShell/aiCalls.partial";
import { createAiMessage, frontForMs } from "../../../../../src/Communication/Chat/ChatShell/composables/useAiMessage.partial";
import { PageEventTargets } from "../../../../../src/Communication/Chat/ChatShell/composables/useMarkRead.partial";
import { ActionNotice } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { PreparedSendResult } from "../../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";

const start = Date.parse("2026-12-21T21:33:00Z");

function prepared(over: Partial<AiMessage> = {}): AiMessage {
    return {
        id: "a1000001-0000-4000-8000-000000000001",
        appName: "Claude Code",
        conversationName: "Staff",
        channelId: "c0000001-0000-4000-8000-000000000000",
        rootId: null,
        recipientId: null,
        audience: { kind: "members", count: 2 },
        preparedAt: new Date(start - 120_000).toISOString(),
        expiresAt: new Date(start + 480_000).toISOString(),
        text: null,
        ...over
    };
}

const opened = (over: Partial<AiMessage> = {}): AiMessage => prepared({ expiresAt: null, text: "Sign-up closes Friday.", ...over });
const newer = prepared({ id: "a1000001-0000-4000-8000-000000000002", conversationName: "Ushers" });

/** The platform's side, answering what the test sets, and the page it is on. */
function build(over: { isAllowed?: boolean, isFramed?: boolean, held?: AiMessages } = {}) {
    const held: { value: AiMessages } = { value: over.held ?? { isOn: true, opened: null, waiting: prepared() } };
    /** What the platform's record says became of the message. */
    const became: { value: AiActivityOutcome } = { value: "discarded" };
    const refusals: Record<string, string | undefined> = {};
    const asked: string[] = [];
    const answer = (name: string, change: () => void): Promise<AiAnswer<AiMessages>> => {
        asked.push(name);
        const code = refusals[name];
        if (code) {
            return Promise.resolve({ ok: false, error: { code, severity: "failed" } });
        }
        change();
        return Promise.resolve({ ok: true, data: held.value });
    };
    const calls = {
        activity: async () => refusals.activity
            ? { ok: false, error: { code: refusals.activity, severity: "failed" } }
            : { ok: true, data: { rows: [{ id: prepared().id, outcome: became.value }], hasMore: false } },
        messages: () => answer("messages", () => undefined),
        open: () => answer("open", () => held.value = { isOn: true, opened: opened(held.value.waiting ? { id: held.value.waiting.id } : {}), waiting: null }),
        discard: () => answer("discard", () => held.value = { ...held.value, opened: null })
    } as unknown as AiCalls;

    const listeners: Record<string, Array<() => void>> = {};
    const page = { visibilityState: "visible", isFocused: true };
    const target = {
        addEventListener: (type: string, listener: () => void) => (listeners[type] ??= []).push(listener),
        removeEventListener: (type: string, listener: () => void) => listeners[type] = (listeners[type] ?? []).filter(l => l !== listener)
    };
    const pageDocument = { ...target, hasFocus: () => page.isFocused };
    Object.defineProperty(pageDocument, "visibilityState", { get: () => page.visibilityState });
    const fire = (type: string): void => (listeners[type] ?? []).forEach(listener => listener());
    const sends: Array<{ channelId: string, message: AiMessage, body: string }> = [];
    const sendAnswer: { value: PreparedSendResult | Promise<PreparedSendResult> } = { value: { ok: true } };
    const notices: ActionNotice[] = [];
    const ai = createAiMessage({
        calls,
        isAllowed: over.isAllowed ?? true,
        isFramed: over.isFramed ?? false,
        page: { document: pageDocument, window: target } as unknown as PageEventTargets,
        now: () => Date.now(),
        reach: async () => ({ ok: true, channelId: "c0000009-0000-4000-8000-000000000000" }),
        send: async (channelId, message, body) => {
            sends.push({ channelId, message, body });
            return sendAnswer.value;
        },
        notify: notice => notices.push(notice)
    });
    return { ai, asked, held, became, refusals, page, fire, listeners, sends, sendAnswer, notices };
}

/** A message opened and its words in the box, the page in front for long enough. */
async function openedOne() {
    const h = build();
    await h.ai.refresh();
    await h.ai.open();
    jest.advanceTimersByTime(frontForMs);
    return h;
}

beforeEach(() => {
    jest.useFakeTimers({ now: start });
});
afterEach(() => {
    jest.useRealTimers();
});

describe("finding it", () => {
    test("nobody else is ever asked about, and a framed page never fills its box", async () => {
        for (const over of [{ isAllowed: false }, { isFramed: true }]) {
            const h = build(over);
            await h.ai.refresh();
            h.fire("visibilitychange");
            await flushPromises();
            expect(h.asked).toEqual([]);
            expect(h.ai.state.waiting).toBeNull();
            expect(h.listeners).toEqual({});
        }
    });

    test("it is asked for on opening and on coming back into view, never by a timer", async () => {
        const h = build();
        await h.ai.refresh();
        expect(h.asked).toEqual(["messages"]);
        expect(h.ai.state.waiting?.conversationName).toBe("Staff");
        await jest.advanceTimersByTimeAsync(3_600_000);
        expect(h.asked).toEqual(["messages"]);

        h.page.visibilityState = "hidden";
        h.fire("visibilitychange");
        await flushPromises();
        expect(h.asked).toEqual(["messages"]);
        h.page.visibilityState = "visible";
        h.fire("visibilitychange");
        await flushPromises();
        expect(h.asked).toEqual(["messages", "messages"]);
    });

    test("one not opened in its time goes by itself", async () => {
        const h = build();
        await h.ai.refresh();
        jest.advanceTimersByTime(479_000);
        expect(h.ai.state.waiting).not.toBeNull();
        jest.advanceTimersByTime(1_001);
        expect(h.ai.state.waiting).toBeNull();
    });

    test("one opened never changes, and a newer one waits beside it", async () => {
        const h = await openedOne();
        h.ai.edit("Sign-up closes on Friday at noon.");
        h.held.value = { ...h.held.value, waiting: newer };
        await h.ai.refresh();
        expect(h.ai.state.opened?.id).toBe(prepared().id);
        expect(h.ai.state.text).toBe("Sign-up closes on Friday at noon.");
        expect(h.ai.state.waiting?.conversationName).toBe("Ushers");
        await h.ai.open();
        expect(h.asked.filter(name => name === "open")).toHaveLength(1);
        expect(h.notices[0].text).toBe("Send or discard the message you already opened first.");
    });

    test("one sent or discarded in another window goes here on coming into view", async () => {
        const h = await openedOne();
        h.held.value = { isOn: true, opened: null, waiting: null };
        h.fire("visibilitychange");
        await flushPromises();
        expect(h.ai.state.opened).toBeNull();
        expect(h.ai.state.text).toBe("");
    });

    test.each([
        ["discarded", "discarded", "gone"],
        ["sent", "sent", "sent"],
        ["let go by an answer that does not say", "waiting", "gone"]
    ] as const)("words the person changed stay when another window has %s it, and say so", async (_what, became, ended) => {
        const h = await openedOne();
        h.ai.engage();
        h.ai.edit("Closes on Friday at noon.");
        h.held.value = { isOn: true, opened: null, waiting: null };
        h.became.value = became;
        h.fire("visibilitychange");
        await flushPromises();

        expect(h.ai.state).toMatchObject({ ended, text: "Closes on Friday at noon.", isHeld: true });
        await h.ai.send("Closes on Friday at noon.", () => true);
        expect(h.sends).toEqual([]);
    });

    test("offline, words the person changed stay as they are until a read says what became of them", async () => {
        const h = await openedOne();
        h.ai.edit("Closes on Friday at noon.");
        h.held.value = { isOn: true, opened: null, waiting: null };
        h.refusals.activity = "rpc.transport";
        await h.ai.refresh();
        await flushPromises();
        expect(h.ai.state).toMatchObject({ ended: null, text: "Closes on Friday at noon." });

        delete h.refusals.activity;
        await h.ai.refresh();
        await flushPromises();
        expect(h.ai.state).toMatchObject({ ended: "gone", text: "Closes on Friday at noon." });
    });

    test.each([["before", false], ["after", true]])("a newer one another window opened never replaces changed words, %s they are known to be kept, and is here once they are closed", async (_when, isKnown) => {
        const h = await openedOne();
        h.ai.engage();
        h.ai.edit("Closes on Friday at noon.");
        if (isKnown) {
            h.sendAnswer.value = { ok: false, error: { code: "rpc.ai_message_gone", severity: "failed" } };
            await h.ai.send("Closes on Friday at noon.", () => true);
        }
        const next = opened({ id: newer.id, text: "New request" });
        h.held.value = { isOn: true, opened: next, waiting: null };
        h.fire("visibilitychange");
        await flushPromises();
        expect(h.ai.state).toMatchObject({ ended: "gone", text: "Closes on Friday at noon." });

        await h.ai.discard();
        await flushPromises();
        expect(h.ai.state).toMatchObject({ opened: { id: newer.id }, ended: null, text: "New request", isDiscarding: false });
    });

    test("a read that fails keeps what is here", async () => {
        const h = await openedOne();
        h.refusals.messages = "rpc.transport";
        await h.ai.refresh();
        expect(h.ai.state.opened).not.toBeNull();
        expect(h.notices).toEqual([]);
    });

    test("turned off elsewhere, the open one goes too", async () => {
        const h = await openedOne();
        h.held.value = { isOn: false, opened: null, waiting: null };
        await h.ai.refresh();
        expect(h.ai.state.opened).toBeNull();
        expect(h.ai.state.isOn).toBe(false);
    });

    test("one gone by the time it is pressed leaves the list, and its strip says so until it is closed", async () => {
        const h = build();
        await h.ai.refresh();
        h.refusals.open = "rpc.ai_message_gone";
        h.held.value = { isOn: true, opened: null, waiting: null };
        expect((await h.ai.open())?.id).toBe(prepared().id);
        await flushPromises();
        expect(h.ai.state).toMatchObject({ waiting: null, ended: "gone", text: "" });
        expect(h.ai.isChanged).toBe(false);
        expect(h.notices).toEqual([]);
        await h.ai.discard();
        expect(h.ai.state.opened).toBeNull();
    });
});

describe("holding it", () => {
    test("nothing is sent before the person is in the box, on a page in front for a second", async () => {
        const h = build();
        await h.ai.refresh();
        await h.ai.open();
        await h.ai.send(h.ai.state.text, () => true);
        expect(h.sends).toEqual([]);

        // pressed as the page came to the front: held until the second has passed
        h.ai.engage();
        expect(h.ai.state.isHeld).toBe(true);
        jest.advanceTimersByTime(frontForMs - 1);
        expect(h.ai.state.isHeld).toBe(true);
        jest.advanceTimersByTime(1);
        expect(h.ai.state.isHeld).toBe(false);
    });

    test("a page that lost the front holds it again until it has been back for a second", async () => {
        const h = await openedOne();
        h.ai.engage();
        expect(h.ai.state.isHeld).toBe(false);
        h.page.isFocused = false;
        h.fire("blur");
        expect(h.ai.state.isHeld).toBe(true);
        h.page.isFocused = true;
        h.fire("focus");
        expect(h.ai.state.isHeld).toBe(true);
        jest.advanceTimersByTime(frontForMs);
        expect(h.ai.state.isHeld).toBe(false);
    });

    test("a reload brings it back held", async () => {
        const h = build({ held: { isOn: true, opened: opened(), waiting: null } });
        await h.ai.refresh();
        jest.advanceTimersByTime(frontForMs);
        expect(h.ai.state.text).toBe("Sign-up closes Friday.");
        expect(h.ai.state.isHeld).toBe(true);
    });
});

describe("sending it", () => {
    test("it goes as edited, once, and nothing more is asked of the platform", async () => {
        const h = await openedOne();
        let land!: (result: PreparedSendResult) => void;
        h.sendAnswer.value = new Promise(resolve => land = resolve);
        h.ai.engage();
        h.ai.edit("Closes Friday.");
        const sending = h.ai.send("Closes Friday.", () => true);
        void h.ai.send("Closes Friday.", () => true);
        await flushPromises();
        expect(h.sends).toHaveLength(1);
        expect(h.sends[0].message.id).toBe(prepared().id);
        expect(h.sends[0].body).toBe("Closes Friday.");
        const asked = [...h.asked];
        land({ ok: true });
        await sending;
        expect(h.asked).toEqual(asked);
        expect(h.ai.state.opened).toBeNull();
    });

    test("one to somebody new starts their conversation first, and stays with it if it is refused", async () => {
        const h = build({ held: { isOn: true, opened: opened({ channelId: null, recipientId: "b1" }), waiting: null } });
        await h.ai.refresh();
        jest.advanceTimersByTime(frontForMs);
        h.ai.engage();
        h.sendAnswer.value = { ok: false, error: { code: "rpc.rate_limited", severity: "failed" } };
        await h.ai.send("Hello.", () => true);
        expect(h.sends[0].channelId).toBe("c0000009-0000-4000-8000-000000000000");
        expect(h.ai.state.opened?.channelId).toBe("c0000009-0000-4000-8000-000000000000");
        expect(h.ai.state.isHeld).toBe(true);
    });

    test("a refused one comes back with its words, held, and says why", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.sendAnswer.value = { ok: false, error: { code: "rpc.rate_limited", severity: "failed", text: "You're sending too fast." } };
        await h.ai.send("Closes Friday.", () => true);
        expect(h.ai.state.opened).not.toBeNull();
        expect(h.ai.state.text).toBe("Closes Friday.");
        expect(h.ai.state.refusal).toBeTruthy();
        expect(h.ai.state.isHeld).toBe(true);
        expect(h.ai.state.ended).toBeNull();
    });

    test("one another window sent with other words says so and never says these went", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.sendAnswer.value = { ok: false, error: { code: "rpc.idempotency_mismatch", severity: "failed" } };
        // as the AI wrote it, so there is nothing of the person's to keep
        await h.ai.send("Sign-up closes Friday.", () => true);
        expect(h.ai.state.opened).toBeNull();
        expect(h.notices.map(notice => notice.text)).toEqual(["This message was already sent from another window."]);
    });

    test("words the person changed stay when another window already sent the message with others", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.sendAnswer.value = { ok: false, error: { code: "rpc.idempotency_mismatch", severity: "failed" } };
        await h.ai.send("Other words.", () => true);
        expect(h.ai.state).toMatchObject({ ended: "sent", text: "Other words.", isHeld: true });
        await h.ai.refresh();
        await flushPromises();
        expect(h.ai.state).toMatchObject({ ended: "sent", text: "Other words." });
        await h.ai.discard();
        expect(h.ai.state.opened).toBeNull();
    });

    test("words whose try was never answered stay ready to try again, as that says whether they went", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.sendAnswer.value = { ok: false, error: { code: "rpc.transport", severity: "failed" } };
        await h.ai.send("First words.", () => true);
        h.held.value = { isOn: true, opened: null, waiting: null };
        h.became.value = "sent";
        await h.ai.refresh();
        await flushPromises();
        expect(h.ai.state).toMatchObject({ ended: null, text: "First words." });
        h.ai.engage();
        h.sendAnswer.value = { ok: true };
        await h.ai.send("First words.", () => true);
        expect(h.ai.state.opened).toBeNull();
    });

    test("words changed after a lost try that did go stay, and say they did not", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.sendAnswer.value = { ok: false, error: { code: "rpc.transport", severity: "failed" } };
        await h.ai.send("First words.", () => true);
        h.ai.engage();
        h.sendAnswer.value = { ok: false, error: { code: "rpc.idempotency_mismatch", severity: "failed" } };
        await h.ai.send("Second words.", () => true);
        expect(h.ai.state).toMatchObject({ ended: "sent", text: "Second words." });
    });

    test("one sent is not offered again by a read from before its send", async () => {
        const h = await openedOne();
        h.ai.engage();
        await h.ai.send("Closes Friday.", () => true);
        // what the stand-in holds is still the message as it was opened
        expect(h.held.value.opened).not.toBeNull();
        await h.ai.refresh();
        expect(h.ai.state.opened).toBeNull();
    });

    const gone: PreparedSendResult = { ok: false, error: { code: "rpc.ai_message_gone", severity: "failed" } };

    test("one discarded in another window is not sent: its strip says it is gone, and the AI's words go", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.sendAnswer.value = gone;
        await h.ai.send("Sign-up closes Friday.", () => true);
        expect(h.ai.state).toMatchObject({ ended: "gone", text: "", refusal: null, isSending: false });
        expect(h.ai.isChanged).toBe(false);

        h.ai.engage();
        await h.ai.send("Sign-up closes Friday.", () => true);
        expect(h.sends).toHaveLength(1);
        await h.ai.discard();
        expect(h.ai.state.opened).toBeNull();
    });

    test("words the person changed in it stay to be copied, and can't be sent or changed", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.ai.edit("Closes on Friday at noon.");
        h.sendAnswer.value = gone;
        await h.ai.send("Closes on Friday at noon.", () => true);
        expect(h.ai.state).toMatchObject({ ended: "gone", text: "Closes on Friday at noon." });
        // Reload asks before it loses them
        expect(h.ai.isChanged).toBe(true);

        h.ai.engage();
        h.ai.edit("Something else.");
        await h.ai.send("Closes on Friday at noon.", () => true);
        expect(h.sends).toHaveLength(1);
        expect(h.ai.state.text).toBe("Closes on Friday at noon.");

        // coming back into view, the platform holds nothing, and they are still there
        h.held.value = { isOn: true, opened: null, waiting: null };
        h.fire("visibilitychange");
        await flushPromises();
        expect(h.ai.state.text).toBe("Closes on Friday at noon.");
        await h.ai.discard();
        expect(h.ai.state).toMatchObject({ opened: null, text: "", ended: null });
    });

    test("a newer message never takes the place of words kept in one that is gone", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.ai.edit("Closes on Friday at noon.");
        h.sendAnswer.value = gone;
        await h.ai.send("Closes on Friday at noon.", () => true);
        h.held.value = { isOn: true, opened: null, waiting: newer };
        await h.ai.refresh();

        expect(await h.ai.open()).toBeNull();
        expect(h.ai.state.text).toBe("Closes on Friday at noon.");
        expect(h.notices.map(notice => notice.text)).toEqual(["First close the message that can't be sent any more."]);

        await h.ai.discard();
        expect((await h.ai.open())?.id).toBe(newer.id);
    });
});

describe("letting it go", () => {
    test("one whose room is lost gives the words the person changed to one asker, and never comes back", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.ai.edit("Closes on Friday at noon.");

        expect(await Promise.all([h.ai.retire(), h.ai.retire()])).toEqual(["Closes on Friday at noon.", null]);
        await h.ai.refresh();
        expect(h.ai.state.opened).toBeNull();
        expect(await (await openedOne()).ai.retire()).toBe("");
    });

    test.each([
        ["posted", true, null],
        ["refused", false, "Closes on Friday at noon."]
    ])("one whose room is lost with its Send still out waits to hear whether it was %s", async (_what, ok, own) => {
        const h = await openedOne();
        h.ai.engage();
        h.ai.edit("Closes on Friday at noon.");
        let answer!: (result: PreparedSendResult) => void;
        h.sendAnswer.value = new Promise(resolve => answer = resolve);
        const sending = h.ai.send("Closes on Friday at noon.", () => true);
        const retiring = [h.ai.retire(), h.ai.retire()];
        answer(ok ? { ok: true } : { ok: false, error: { code: "rpc.ai_message_gone", severity: "failed" } });
        await sending;

        expect(await Promise.all(retiring)).toEqual([own, null]);
        expect(h.ai.state.opened).toBeNull();
    });

    test("Discard drops the words as the platform drops them", async () => {
        const h = await openedOne();
        h.ai.engage();
        const discarding = h.ai.discard();
        expect(h.ai.state.opened).not.toBeNull();
        expect(h.ai.state.isDiscarding).toBe(true);
        // neither sent nor asked again meanwhile
        await h.ai.send("Sign-up closes Friday.", () => true);
        await h.ai.discard();
        await discarding;

        expect(h.ai.state.opened).toBeNull();
        expect(h.ai.state.text).toBe("");
        expect(h.ai.state.isDiscarding).toBe(false);
        expect(h.sends).toEqual([]);
        expect(h.asked.filter(name => name === "discard")).toHaveLength(1);
    });

    test.each(["rpc.transport", "rpc.maintenance"])("a Discard that failed (%s) keeps the message with its words as changed, says so, and works when pressed again", async code => {
        const h = await openedOne();
        h.ai.edit("Changed");
        h.refusals.discard = code;
        await h.ai.discard();

        expect(h.ai.state.opened).not.toBeNull();
        expect(h.ai.state.text).toBe("Changed");
        expect(h.ai.state.refusal).toMatch(/^Couldn't discard this message\./);
        expect(h.ai.state.isDiscarding).toBe(false);
        await h.ai.refresh();
        expect(h.ai.state.opened).not.toBeNull();

        delete h.refusals.discard;
        await h.ai.discard();
        expect(h.ai.state.opened).toBeNull();
        expect(h.held.value.opened).toBeNull();
    });

    test("Close on one that has ended is the page's own act, so it works at once offline too", async () => {
        const h = await openedOne();
        h.ai.engage();
        h.ai.edit("Changed");
        h.sendAnswer.value = { ok: false, error: { code: "rpc.ai_message_gone", severity: "failed" } };
        await h.ai.send("Changed", () => true);
        h.refusals.discard = h.refusals.messages = "rpc.transport";
        void h.ai.discard();
        expect(h.ai.state).toMatchObject({ opened: null, text: "", refusal: null, isDiscarding: false });
        expect(h.asked).not.toContain("discard");
    });

    test("a Discard of one the platform no longer has is done", async () => {
        const h = await openedOne();
        h.refusals.discard = "rpc.ai_message_gone";
        await h.ai.discard();
        expect(h.ai.state.opened).toBeNull();
    });

    test("one whose conversation is out of reach drops the AI's words and says so until closed", async () => {
        const h = await openedOne();
        h.ai.lose();
        expect(h.ai.state).toMatchObject({ ended: "gone", text: "" });
        h.ai.engage();
        await h.ai.send("Anything", () => true);
        expect(h.sends).toEqual([]);
        await h.ai.discard();
        expect(h.ai.state).toMatchObject({ opened: null, ended: null });
    });

    test("one whose conversation is out of reach keeps the words the person changed", async () => {
        const h = await openedOne();
        h.ai.edit("Changed");
        h.ai.lose();
        h.ai.lose();
        expect(h.ai.state).toMatchObject({ ended: "gone", text: "Changed" });
    });

    test("turning the switch off takes both away", async () => {
        const h = await openedOne();
        h.ai.clear();
        expect(h.ai.state.opened).toBeNull();
        expect(h.ai.state.waiting).toBeNull();
    });

    test("turning the switch off keeps the words the person changed, until they are closed", async () => {
        const h = await openedOne();
        h.ai.edit("Changed");
        h.ai.clear();
        expect(h.ai.state).toMatchObject({ isOn: false, waiting: null, ended: "gone", text: "Changed" });
        await h.ai.discard();
        expect(h.ai.state.opened).toBeNull();
    });

    test("nothing is left listening once chat stops, and no words", async () => {
        const h = await openedOne();
        h.ai.edit("Changed");
        h.ai.stop();
        expect(Object.values(h.listeners).flat()).toEqual([]);
        expect(h.ai.state.text).toBe("");
    });
});

test("a no-break space in the AI's words is read as the plain one the box makes of it, so words nobody changed never count as changed", async () => {
    const wire = { is_on: true, opened: { id: prepared().id, body: "Doors open at 8\u00a0am,\u00a0Friday." }, waiting: null };
    const answer = await createAiCalls(async () => ({ ok: true, data: wire })).messages();

    expect(answer).toMatchObject({ ok: true, data: { opened: { text: "Doors open at 8 am, Friday." } } });
});
