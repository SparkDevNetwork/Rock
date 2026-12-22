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
// Enter in the message box on Android's Chrome before version 126, where the keyboard edits the page
// itself. It has a file of its own because the editor reads which browser it is in once, as it loads.
Object.defineProperty(navigator, "userAgent", { configurable: true, value: "Mozilla/5.0 (Linux; Android 13) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36" });
Object.defineProperty(navigator, "vendor", { configurable: true, value: "Google Inc." });

import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import Composer from "../../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs";
import { caretToEnd, typeText } from "../../messageBox";
import { providedSession } from "../sessionShapes";

let wrapper: VueWrapper | null = null;

/** The composer with its owner's part: the words come back to it, and a send empties it. */
function draw(isPhone = false): { box: HTMLElement, sent: () => unknown[], held: () => string } {
    const w = wrapper = mount(Composer, {
        attachTo: document.body,
        global: { provide: providedSession({ isPhone }) },
        props: { text: "", "onUpdate:text": (text: string) => w.setProps({ text }) }
    }) as VueWrapper;
    const box = w.get("[data-testid='composer-input']").element as HTMLElement;
    box.focus();
    return { box, sent: () => (w.emitted("send") ?? []).map(([words]) => words), held: () => w.props("text") as string };
}

function press(box: HTMLElement, extra: KeyboardEventInit = {}): void {
    const init = { key: "Enter", code: "Enter", keyCode: 13, bubbles: true, cancelable: true, ...extra };
    box.dispatchEvent(new KeyboardEvent("keydown", init));
    box.dispatchEvent(new KeyboardEvent("keyup", init));
}

/** Long enough for a key the editor had put off to run. */
const settled = (): Promise<unknown> => new Promise(resolve => setTimeout(resolve, 100));

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

test.each([["before the next frame", nextTick], ["a moment later", settled]])("a letter typed %s after Enter starts the next message", async (_name, pause) => {
    const { box, sent, held } = draw();
    typeText(box, "food");
    await nextTick();
    press(box);
    await pause();
    typeText(box, "n");
    await settled();
    typeText(box, "ext");
    await nextTick();
    press(box);
    await settled();

    expect(sent()).toEqual(["food", "next"]);
    expect(held()).toBe("");
});

test.each([
    ["Enter on a phone", true, {}],
    ["Shift and Enter elsewhere", false, { shiftKey: true }]
] as const)("%s keeps its line when a letter follows at once", async (_name, isPhone, extra) => {
    const { box, sent, held } = draw(isPhone);
    typeText(box, "food");
    await nextTick();
    press(box, extra);
    await nextTick();
    typeText(box, "n");
    await settled();

    expect(held()).toBe("food\nn");
    expect(sent()).toEqual([]);
});

test("a word the keyboard ends just before Enter goes whole, once", async () => {
    const { box, sent } = draw();
    typeText(box, "bring ");
    await settled();
    box.dispatchEvent(new CompositionEvent("compositionstart", { bubbles: true }));
    typeText(box, "food");
    await nextTick();
    box.dispatchEvent(new CompositionEvent("compositionend", { bubbles: true, data: "food" }));
    await nextTick();
    press(box);
    await settled();

    expect(sent()).toEqual(["bring food"]);
});

// Gboard has asked for deletes nobody pressed around an Enter.
describe.each([["before", true], ["after", false]])("a delete the keyboard asks for by itself just %s Enter", (_name, isBefore) => {
    const stray = (box: HTMLElement): unknown => box.dispatchEvent(new InputEvent("beforeinput", { inputType: "deleteContentBackward", bubbles: true, cancelable: true }));

    test.each([["a send", false, ["food"], ""], ["a new line", true, [], "food\n"]] as const)("changes nothing of %s", async (_what, isPhone, goes, stays) => {
        const { box, sent, held } = draw(isPhone);
        typeText(box, "food");
        caretToEnd(box);
        await settled();
        if (isBefore) {
            stray(box);
        }
        press(box);
        if (!isBefore) {
            stray(box);
        }
        await settled();

        expect(sent()).toEqual(goes);
        expect(held()).toBe(stays);
    });
});
