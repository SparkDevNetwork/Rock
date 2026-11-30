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
// The chat's one switch. Greyed, it still shows the choice it holds and still takes focus, so a
// screen reader reaches the line that says why it cannot change; it is drawn at half opacity, as
// a disabled button is, and has no hover.
import { mount } from "@vue/test-utils";
import Switch from "../../../../../src/Communication/Chat/ChatShell/ui/switch.partial.obs";
import { ruleOf, styleOf } from "./partStyle";

describe("the switch", () => {
    test("says its choice, and is not greyed unless told", () => {
        const on = mount(Switch, { props: { isOn: true } });

        expect(on.attributes("role")).toBe("switch");
        expect(on.attributes("aria-checked")).toBe("true");
        expect(on.attributes("aria-disabled")).toBeUndefined();
    });

    test("greyed, still says its choice and stays focusable", () => {
        const on = mount(Switch, { props: { isOn: true, isDisabled: true }, attachTo: document.body });
        const off = mount(Switch, { props: { isOn: false, isDisabled: true } });

        expect(on.attributes("aria-disabled")).toBe("true");
        expect(on.attributes("aria-checked")).toBe("true");
        expect(off.attributes("aria-checked")).toBe("false");
        // a disabled button drops focus and its line with it
        expect(on.attributes("disabled")).toBeUndefined();
        (on.vm as unknown as { focus: () => void }).focus();
        expect(document.activeElement).toBe(on.element);
        on.unmount();
    });
});

describe("the switch's look", () => {
    const style = styleOf("switch.partial.obs");

    test("greyed, is half opacity as a disabled button is, with a plain cursor", () => {
        expect(ruleOf(style, ".chat-switch[aria-disabled=\"true\"]")).toMatch(/opacity:\s*\.5/);
        expect(ruleOf(style, ".chat-switch[aria-disabled=\"true\"]")).toMatch(/cursor:\s*default/);
    });

    test("greyed, has no hover", () => {
        expect(ruleOf(style, ".chat-switch:hover")).toBe("");
        expect(ruleOf(style, ".chat-switch[aria-checked=\"true\"]:hover")).toBe("");
        expect(ruleOf(style, ".chat-switch:not([aria-disabled=\"true\"]):hover")).toMatch(/background:/);
        expect(ruleOf(style, ".chat-switch[aria-checked=\"true\"]:not([aria-disabled=\"true\"]):hover")).toMatch(/background:/);
    });
});
