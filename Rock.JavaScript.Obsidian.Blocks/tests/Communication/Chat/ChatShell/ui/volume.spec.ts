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
// The volume: the chat's one range control. It draws its own track and thumb from the token sheet,
// because a browser's own range ignores the theme (Chromium draws a light unfilled track under a
// dark accent in dark mode), and its filled part follows the thumb through a drag.
import { mount, VueWrapper } from "@vue/test-utils";
import Volume from "../../../../../src/Communication/Chat/ChatShell/ui/volume.partial.obs";
import { partRuleBreaks, ruleOf, styleOf } from "./partStyle";

describe("the volume", () => {
    let wrapper: VueWrapper | null = null;

    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
    });

    function draw(value = 70): VueWrapper {
        wrapper = mount(Volume, { props: { value, label: "Messages volume" } });
        return wrapper;
    }

    const fillOf = (w: VueWrapper): string => (w.element as HTMLElement).style.getPropertyValue("--chat-vol-fill");

    test("fills its track to the volume, and the fill follows the thumb through a drag before any save", async () => {
        const w = draw(70);
        expect(fillOf(w)).toBe("70%");

        const input = w.element as HTMLInputElement;
        input.value = "40";
        await w.trigger("input");
        expect(fillOf(w)).toBe("40%");
        expect(w.emitted("change")).toBeUndefined();

        await w.trigger("change");
        expect(w.emitted("change")).toEqual([[40]]);
    });

    test("fills to a volume saved from elsewhere", async () => {
        const w = draw(70);

        await w.setProps({ value: 25 });

        expect(fillOf(w)).toBe("25%");
    });
});

describe("the volume's look", () => {
    const style = styleOf("volume.partial.obs");

    test("draws its own range in tokens, never the browser's accent, which ignores the theme", () => {
        const range = ruleOf(style, ".chat-vol");

        expect(range).toMatch(/(^|;|\s)appearance:\s*none/);
        expect(range).toMatch(/-webkit-appearance:\s*none/);
        expect(style).not.toMatch(/accent-color/);
    });

    test("is a 4px track in the strong line, filled in the church's fill to the volume", () => {
        for (const track of [".chat-vol::-webkit-slider-runnable-track", ".chat-vol::-moz-range-track"]) {
            const rule = ruleOf(style, track);
            expect(rule).toMatch(/height:\s*4px/);
            expect(rule).toMatch(/var\(--chat-brand-fill\)\s+var\(--chat-vol-fill\)/);
            expect(rule).toMatch(/var\(--chat-line-strong\)\s+var\(--chat-vol-fill\)/);
        }
    });

    test("has a 16px thumb drawn as the switch's knob, its color and shadow", () => {
        for (const thumb of [".chat-vol::-webkit-slider-thumb", ".chat-vol::-moz-range-thumb"]) {
            const rule = ruleOf(style, thumb);
            expect(rule).toMatch(/width:\s*16px/);
            expect(rule).toMatch(/height:\s*16px/);
            expect(rule).toMatch(/background:\s*var\(--chat-knob\)/);
            expect(rule).toMatch(/box-shadow:\s*var\(--chat-shadow-knob\)/);
        }
    });

    test("holds no motion, priority, reach or capitals of its own", () => {
        expect(partRuleBreaks("volume.partial.obs")).toEqual([]);
    });
});
