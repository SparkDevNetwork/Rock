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
// The chat terms' dialog: asked before the first words go it offers Not now and I agree, and opened
// from Settings it is the same text with Close alone. Asked, focus starts on no button, so a key
// still held from the message box answers nothing.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import TermsDialog from "../../../../../src/Communication/Chat/ChatShell/components/termsDialog.partial.obs";
import { createTerms, Terms } from "../../../../../src/Communication/Chat/ChatShell/composables/useTerms.partial";
import { providedSession } from "../sessionShapes";

async function draw(open: (terms: Terms) => void): Promise<{ w: VueWrapper, terms: Terms }> {
    const terms = createTerms(async () => ({ ok: true, status: 200, data: { version: 1, body: "**Be kind.**", url: "https://example.org/terms" } }));
    const w = mount(TermsDialog, { props: { terms }, attachTo: document.body, global: { provide: providedSession() } });
    open(terms);
    await flushPromises();
    return { w, terms };
}

const buttons = (w: VueWrapper): string[] => w.findAll(".chat-dialog-actions button").map(button => button.text());

afterEach(() => {
    document.body.innerHTML = "";
});

test("asked, it offers Not now and I agree, with focus on neither", async () => {
    const { w } = await draw(terms => terms.refused());

    expect(w.get(".chat-dialog-title").text()).toBe("Before you write");
    expect(buttons(w)).toEqual(["Not now", "I agree"]);
    expect(document.activeElement?.closest("[role='dialog']")).toBeTruthy();
    expect(document.activeElement?.closest("button")).toBeNull();
});

const unsent = (w: VueWrapper): boolean => w.find("[data-testid='terms-unsent']").exists();

test("it says that nothing has been sent only where it came up in place of a press", async () => {
    const { w, terms } = await draw(terms => terms.refused());
    expect(w.get("[data-testid='terms-unsent']").text()).toBe("Nothing has been sent yet. After you agree, try again.");

    // from a message not sent, then from Settings, the person opened the text themselves
    for (const canAgree of [true, false]) {
        terms.read(canAgree);
        await flushPromises();
        expect([terms.state.isOpen, unsent(w)]).toEqual([true, false]);
    }

    terms.asks();
    await flushPromises();
    expect(unsent(w)).toBe(true);
});

test("the text on the web opens beside chat, with no way back into it", async () => {
    const open = jest.spyOn(window, "open").mockReturnValue(null);
    const { w } = await draw(terms => terms.read());

    await w.get("[data-testid='terms-web']").trigger("click");

    expect(open.mock.calls).toEqual([["https://example.org/terms", "_blank", "noopener"]]);
    open.mockRestore();
});

test("opened to read, it offers Close alone", async () => {
    const { w, terms } = await draw(terms => terms.read());

    expect(w.get(".chat-dialog-title").text()).toBe("Chat terms");
    expect(buttons(w)).toEqual(["Close"]);
    await w.get("[data-testid='terms-close']").trigger("click");
    expect(terms.state.isOpen).toBe(false);
});
