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
// A settings row: its icon, its label with at most a line under it, and at its end its control, or
// its value and, for a row that leads to a page, a chevron. A row leaving its list fades and shrinks
// in place, the Leave motion, and never closes up its own height.
import { mount } from "@vue/test-utils";
import Icon from "../../../../../src/Communication/Chat/ChatShell/ui/icon.partial.obs";
import SettingRow from "../../../../../src/Communication/Chat/ChatShell/ui/settingRow.partial.obs";
import { containerOf, ruleOf, styleOf } from "./partStyle";

describe("a settings row", () => {
    test("shows its value at its end, muted, with no chevron while it leads nowhere", () => {
        const row = mount(SettingRow, { props: { icon: "users", title: "Members", value: "12" } });

        expect(row.element.tagName).toBe("DIV");
        expect(row.get("[data-testid='setting-value']").text()).toBe("12");
        expect(row.findAllComponents(Icon).map(icon => icon.props("name"))).toEqual(["users"]);
    });

    test("a row that leads to a page is one button, its value then a chevron at its end", async () => {
        const row = mount(SettingRow, { props: { icon: "ban", title: "Blocked people", value: "None", isLink: true } });

        expect(row.element.tagName).toBe("BUTTON");
        expect(row.classes()).toContain("is-button");
        const value = row.get("[data-testid='setting-value']");
        expect(value.text()).toBe("None");
        expect(row.findAllComponents(Icon).map(icon => icon.props("name"))).toEqual(["ban", "right"]);
        expect(value.element.contains(row.findAllComponents(Icon)[1].element)).toBe(true);

        await row.trigger("click");
        expect(row.emitted("click")).toHaveLength(1);
    });

    // Blocked people has no count while its list loads or after it failed, and still leads to its page.
    test("a row that leads to a page shows its chevron with no value yet", () => {
        const row = mount(SettingRow, { props: { icon: "ban", title: "Blocked people", isLink: true } });

        expect(row.findAllComponents(Icon).map(icon => icon.props("name"))).toEqual(["ban", "right"]);
        expect(row.get("[data-testid='setting-value']").text()).toBe("");
    });

    // Held as a busy button is: never disabled, which would drop its focus, so it says so instead.
    test("a busy row keeps its focus and says it is held, a spinner in its chevron's place, and takes no hover or press look", async () => {
        const row = mount(SettingRow, { props: { icon: "lock", title: "Who can post", value: "Create and change", isLink: true }, attachTo: document.body });
        (row.element as HTMLElement).focus();

        await row.setProps({ busy: true });
        expect(row.attributes("aria-busy")).toBe("true");
        expect(row.attributes("aria-disabled")).toBe("true");
        expect(row.attributes("disabled")).toBeUndefined();
        expect(document.activeElement).toBe(row.element);
        expect(row.get("[data-testid='setting-value']").text()).toBe("Create and change");
        expect(row.find("[data-testid='setting-value'] .chat-spinner").exists()).toBe(true);
        expect(row.findAllComponents(Icon).map(icon => icon.props("name"))).toEqual(["lock"]);

        const style = styleOf("settingRow.partial.obs");
        expect(ruleOf(style, ".chat-sg-row.is-button:not([aria-disabled=\"true\"]):hover")).toMatch(/background:\s*var\(--chat-hover\)/);
        expect(ruleOf(style, ".chat-sg-row.is-button:not([aria-disabled=\"true\"]):active")).toMatch(/background:\s*var\(--chat-press\)/);
        expect(ruleOf(style, ".chat-sg-row[aria-busy=\"true\"]")).toMatch(/cursor:\s*progress/);

        await row.setProps({ busy: false });
        expect(row.attributes("aria-busy")).toBeUndefined();
        expect(row.attributes("aria-disabled")).toBeUndefined();
        expect(row.findAllComponents(Icon).map(icon => icon.props("name"))).toEqual(["lock", "right"]);
        row.unmount();
    });

    test("draws no value where it has none", () => {
        const row = mount(SettingRow, { props: { title: "This browser" } });

        expect(row.find("[data-testid='setting-value']").exists()).toBe(false);
    });

    test("a row asking a question in place is set apart by the hover fill, its consequence in the secondary text colour so it reads before the answer", () => {
        const row = mount(SettingRow, { props: { title: "Unblock Sam?", sub: "They can message you, and you'll see their messages.", isAsking: true } });

        expect(row.classes()).toContain("is-asking");
        expect(ruleOf(styleOf("settingRow.partial.obs"), ".chat-sg-row.is-asking")).toMatch(/background:\s*var\(--chat-hover\)/);
        expect(row.find(".chat-sg-sub").text()).toBe("They can message you, and you'll see their messages.");
        expect(ruleOf(styleOf("settingRow.partial.obs"), ".chat-sg-row.is-asking .chat-sg-sub")).toMatch(/color:\s*var\(--chat-text-2\)/);
    });

    // Taken out of the flow at once, the row let its group's box shrink before it faded, and the box
    // clipped a last row away unseen; so it fades where it stands, still holding its place.
    test("leaves by the Leave motion: in its place in the flow, fading and shrinking to the popover's scale over the fast time, its height never animated, taking no press", () => {
        const style = styleOf("settingRow.partial.obs");
        const leaving = ruleOf(style, ".chat-sg-row.is-leaving");
        const left = ruleOf(style, ".chat-sg-row.is-left");

        expect(leaving).not.toMatch(/position/);
        expect(leaving).toMatch(/transition:[^;]*opacity var\(--chat-t-fast\)/);
        expect(leaving).toMatch(/transition:[^;]*transform var\(--chat-t-fast\)/);
        expect(leaving).toMatch(/pointer-events:\s*none/);
        expect(left).toMatch(/opacity:\s*0/);
        expect(left).toMatch(/transform:\s*scale\(var\(--chat-pop-scale\)\)/);
        expect(`${leaving};${left}`).not.toMatch(/height/);
    });

    // The rows below wait on no delay of their own: the list starts their glide once the row has
    // gone, which settingGroup.spec plays in order.
    test("the rows below glide into the gap by the one move once the leaving row has faded", () => {
        expect(ruleOf(styleOf("settingRow.partial.obs"), ".chat-sg-row.chat-move")).not.toMatch(/transition-delay/);
    });

    // Every row holding a choice of a few gives it one width, so rows one above another line their
    // choices up segment under segment, whatever their words. Whether the choice stands beside its
    // words or under them is the row's width to say, not the screen's: a window with the sections
    // beside Settings can leave a row narrower than a phone's, and its words must never be squeezed
    // to a letter a line. Under the label's least room plus the choice, the choice goes under them,
    // the row's width.
    test("gives a choice in it one width for every row, and the row's whole width once too narrow for both", () => {
        const style = styleOf("settingRow.partial.obs");
        expect(ruleOf(style, ".chat-sg-row")).toMatch(/--chat-seg-width:\s*288px;/);

        const narrow = containerOf(style, "chat-sg (max-width: 524px)");
        expect(ruleOf(narrow, ".chat-sg-row.has-choice")).toMatch(/--chat-seg-width:\s*100%;/);
        expect(ruleOf(narrow, ".chat-sg-row.has-choice")).toMatch(/flex-wrap:\s*wrap;/);
        expect(ruleOf(narrow, ".chat-sg-row.has-choice .chat-sg-txt")).toMatch(/flex-basis:\s*100%;/);
        expect(style).not.toMatch(/is-stacked/);
    });

    // The query's width is the label's least room, the gap, the choice and the row's padding.
    test("goes under its words at the width where the label would have less than 200px", () => {
        const style = styleOf("settingRow.partial.obs");
        const row = ruleOf(style, ".chat-sg-row");
        const padding = row.match(/padding:\s*\d+px\s+(\d+)px\s+\d+px\s+(\d+)px;/)!;
        const gap = Number(row.match(/gap:\s*(\d+)px;/)![1]);
        const choice = Number(row.match(/--chat-seg-width:\s*(\d+)px;/)![1]);
        expect(200 + gap + choice + Number(padding[1]) + Number(padding[2])).toBe(524);
    });

    test("a row holding a choice says so, whatever the screen", () => {
        expect(mount(SettingRow, { props: { title: "Text size", hasChoice: true } }).classes()).toContain("has-choice");
        expect(mount(SettingRow, { props: { title: "Members" } }).classes()).not.toContain("has-choice");
    });
});
