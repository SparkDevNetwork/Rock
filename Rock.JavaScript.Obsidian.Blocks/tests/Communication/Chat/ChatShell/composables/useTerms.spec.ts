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
// The chat terms' owner: who has agreed is asked nothing, a press by who has not ends in the question,
// and nothing that closes it presses for them: they press again once they have agreed.
import { createTerms, Terms } from "../../../../../src/Communication/Chat/ChatShell/composables/useTerms.partial";
import type { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";

const text = { version: 3, body: "**Be kind.** No threats.\n\nReach us.", url: "https://example.org/terms" };
const failed: CallResult = { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" } };

/** An owner over a server that answers the text and the agreement as told, and what it was asked. */
function build(answers: Record<string, CallResult[]> = {}): { terms: Terms, asked: unknown[][] } {
    const asked: unknown[][] = [];
    const terms = createTerms(async (name, args) => {
        asked.push([name, args]);
        return answers[name]?.shift() ?? { ok: true, status: 200, data: name === "chat_get_terms" ? text : { isAgreed: true } } as CallResult;
    });
    return { terms, asked };
}

const settled = (): Promise<void> => new Promise(resolve => setTimeout(resolve, 0));

/** A press as a part makes it: it asks first, and does its work only where nobody is asked. */
function pressing(terms: Terms): { press: () => void, work: jest.Mock } {
    const work = jest.fn();
    const press = (): void => {
        if (!terms.asks()) {
            work();
        }
    };
    return { press, work };
}

test("who has agreed is asked nothing, and neither is the server", () => {
    const { terms, asked } = build();
    const { press, work } = pressing(terms);

    press();

    expect(work).toHaveBeenCalledTimes(1);
    expect([terms.state.isOpen, asked]).toEqual([false, []]);
});

test("who has not is shown the text, and I agree sends nothing: the next press does", async () => {
    const { terms, asked } = build();
    terms.setNeeded(true);
    const { press, work } = pressing(terms);

    press();
    press();
    await settled();
    expect(terms.state).toMatchObject({ isOpen: true, text });
    expect(work).not.toHaveBeenCalled();

    expect(await Promise.all([terms.agree(), terms.agree()])).toEqual([true, false]);
    expect([work.mock.calls.length, terms.state.isOpen]).toEqual([0, false]);
    expect(asked).toEqual([["chat_get_terms", {}], ["chat_accept_terms", { p_version: 3 }]]);

    // a list read before the agreement cannot ask again
    terms.setNeeded(true);
    press();
    expect(work).toHaveBeenCalledTimes(1);
});

test("Not now presses nothing, not even when they agree later to something else, and the next press asks again", async () => {
    const { terms } = build();
    terms.setNeeded(true);
    const { press, work } = pressing(terms);

    press();
    terms.close();
    expect([work.mock.calls.length, terms.state.isOpen]).toEqual([0, false]);

    press();
    expect(terms.state.isOpen).toBe(true);
    terms.close();
    terms.read(true);
    await settled();
    expect(await terms.agree()).toBe(true);
    expect(work).not.toHaveBeenCalled();
});

test("a text that does not load cannot be agreed to until Try again reads it", async () => {
    const { terms, asked } = build({ chat_get_terms: [failed] });
    terms.refused();
    await settled();
    expect(terms.state).toMatchObject({ failed: "load", text: null });
    expect(await terms.agree()).toBe(false);

    await terms.load();
    expect(terms.state).toMatchObject({ failed: null, text });
    expect(await terms.agree()).toBe(true);
    expect(asked.map(([name]) => name)).toEqual(["chat_get_terms", "chat_get_terms", "chat_accept_terms"]);
});

test("an agreement that fails keeps the dialog and the question, and agreeing again ends both", async () => {
    const { terms } = build({ chat_accept_terms: [failed] });
    terms.setNeeded(true);
    const { press, work } = pressing(terms);
    press();
    await settled();

    expect(await terms.agree()).toBe(false);
    expect(terms.state).toMatchObject({ failed: "agree", isOpen: true, isAgreeing: false, isNeeded: true });
    expect(work).not.toHaveBeenCalled();

    await terms.agree();
    expect([work.mock.calls.length, terms.state.isOpen, terms.state.isNeeded]).toEqual([0, false, false]);
});

test("a refusal while the text is open only to read turns it into the question", () => {
    const { terms } = build();
    terms.read();
    expect(terms.state).toMatchObject({ isOpen: true, isReading: true });

    terms.refused();
    expect(terms.state).toMatchObject({ isOpen: true, isReading: false });
});

test("a church with no terms closes the question and the next press goes through, and chat's end closes it for good", async () => {
    const none = build({ chat_get_terms: [{ ok: true, status: 200, data: null } as CallResult] });
    none.terms.setNeeded(true);
    const unasked = pressing(none.terms);
    unasked.press();
    await settled();
    expect([unasked.work.mock.calls.length, none.terms.state.isOpen]).toEqual([0, false]);
    unasked.press();
    expect(unasked.work).toHaveBeenCalledTimes(1);

    const ended = build();
    ended.terms.setNeeded(true);
    const waiting = pressing(ended.terms);
    waiting.press();
    await settled();
    const agreeing = ended.terms.agree();
    ended.terms.stop();
    expect(await agreeing).toBe(false);
    await settled();
    expect([waiting.work.mock.calls.length, ended.terms.state.isOpen]).toEqual([0, false]);
});
