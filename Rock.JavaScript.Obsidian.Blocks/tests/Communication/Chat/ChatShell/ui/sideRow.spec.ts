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
// A sidebar's row: one button with a face column, then a name over its time and a preview over its
// end mark, or a single line in a channel's or Compact's row. The chat's sidebar and the Chat Bots
// page both draw it, so its look has one home: no other part styles the row or its lines.
import { mount, VueWrapper } from "@vue/test-utils";
import { readdirSync, readFileSync, statSync } from "fs";
import { join, relative, resolve } from "path";
import SideRow from "../../../../../src/Communication/Chat/ChatShell/ui/sideRow.partial.obs";
import { partRuleBreaks, ruleOf, styleOf } from "./partStyle";
import { providedSession } from "../sessionShapes";

const chatFolder = resolve(__dirname, "../../../../../src/Communication/Chat");

/** Every component under the chat's folder, by its path. */
function components(folder: string): string[] {
    return readdirSync(folder).flatMap(name => {
        const path = join(folder, name);
        return statSync(path).isDirectory() ? components(path) : name.endsWith(".obs") ? [path] : [];
    });
}

/** Each rule's selectors in a component's styles, comments removed. */
function selectorsOf(path: string): string[] {
    const text = readFileSync(path, "utf8");
    const style = [...text.matchAll(/<style[^>]*>([\s\S]*?)<\/style>/g)].map(match => match[1]).join("\n").replace(/\/\*[\s\S]*?\*\//g, "");
    return [...style.matchAll(/([^{}@]+)\{[^{}]*\}/g)].flatMap(match => match[1].split(",").map(one => one.trim().replace(/\s+/g, " ")));
}

const slots = {
    face: "<span data-testid='face'>A</span>",
    marks: "<span data-testid='mark'>m</span>",
    state: "<span data-testid='state'>s</span>",
    end: "<span data-testid='end'>2</span>",
    default: "<span data-testid='words'>, unread</span>"
};

describe("the sidebar row", () => {
    let wrapper: VueWrapper | null = null;

    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
    });

    test("its preview takes its direction from its first letters", () => {
        wrapper = mount(SideRow, { props: { name: "Dana", preview: "מה שלומך?" }, slots });

        expect(wrapper.get("[data-testid='row-preview']").attributes("dir")).toBe("auto");
    });

    test("draws its face, then its name, marks and time over its preview and end, as one button", () => {
        wrapper = mount(SideRow, { props: { name: "Anna Lee", time: "9:50 AM", preview: "See you Sunday" }, slots });

        expect(wrapper.element.tagName).toBe("BUTTON");
        expect(wrapper.attributes("type")).toBe("button");
        expect(wrapper.classes()).toContain("chat-row");
        expect(wrapper.classes()).not.toContain("is-cs");
        expect(wrapper.get(".chat-row-face [data-testid='face']").exists()).toBe(true);
        expect(wrapper.get(".chat-row-face").attributes("aria-hidden")).toBe("true");

        const top = wrapper.get(".chat-row-main .chat-row-top");
        expect(top.get("[data-testid='row-name']").text()).toBe("Anna Lee");
        expect(top.get("[data-testid='row-time']").text()).toBe("9:50 AM");
        expect(top.find("[data-testid='mark']").exists()).toBe(true);
        const sub = wrapper.get(".chat-row-main .chat-row-sub");
        expect(sub.get("[data-testid='row-preview']").text()).toBe("See you Sunday");
        expect(sub.get(".chat-row-end [data-testid='end']").exists()).toBe(true);

        const order = ["face", "row-name", "mark", "state", "row-time", "row-preview", "end", "words"].map(id => wrapper!.get(`[data-testid='${id}']`).element);
        for (let i = 1; i < order.length; i++) {
            expect(order[i - 1].compareDocumentPosition(order[i]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        }
    });

    // The end's box keeps its place on a two-line row given no mark, so a preview is as wide on
    // every row of the list.
    test("keeps the end's box on a two-line row with no mark, and an empty time and preview", () => {
        wrapper = mount(SideRow, { props: { name: "Missions" } });

        expect(wrapper.get(".chat-row-sub .chat-row-end").text()).toBe("");
        expect(wrapper.get("[data-testid='row-time']").text()).toBe("");
        expect(wrapper.get("[data-testid='row-preview']").text()).toBe("");
    });

    // a first message not sent has no time, and its mark ends where the times below it do
    test("keeps no gap for a time it does not have", () => {
        expect(ruleOf(styleOf("sideRow.partial.obs"), ".chat-row-time:empty")).toMatch(/display:\s*none/);
    });

    test("draws one line, its name and marks, with its end only when given one", () => {
        wrapper = mount(SideRow, { props: { name: "Worship Team", isOneLine: true }, slots });

        expect(wrapper.classes()).toContain("is-cs");
        expect(wrapper.find(".chat-row-main").exists()).toBe(false);
        expect(wrapper.find("[data-testid='row-time']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='row-preview']").exists()).toBe(false);
        const title = wrapper.get(".chat-row-title");
        expect(title.element.children[0].getAttribute("data-testid")).toBe("row-name");
        expect(title.find("[data-testid='mark']").exists()).toBe(true);
        // what needs the reader is at the row's right edge, not beside the name
        expect(wrapper.get(".chat-row-title + [data-testid='state'] + .chat-row-end [data-testid='end']").exists()).toBe(true);
        expect(ruleOf(styleOf("sideRow.partial.obs"), ".chat-row.is-cs .chat-row-end:empty")).toMatch(/display:\s*none/);

        wrapper.unmount();
        wrapper = mount(SideRow, { props: { name: "Browse channels", isOneLine: true } });
        expect(wrapper.find(".chat-row-end").exists()).toBe(false);
    });

    test.each([
        ["isUnread", "is-unread"],
        ["isMuted", "is-muted"],
        ["isMention", "is-mention"],
        ["isOut", "is-out"],
        ["isBrowse", "is-browse"],
        ["isDimmed", "is-dimmed"],
        ["isCompact", "is-compact"]
    ])("draws %s as its state", (prop, state) => {
        wrapper = mount(SideRow, { props: { name: "Anna Lee", [prop]: true } });
        expect(wrapper.classes()).toContain(state);

        wrapper.unmount();
        wrapper = mount(SideRow, { props: { name: "Anna Lee" } });
        expect(wrapper.classes()).not.toContain(state);
    });

    test("marks itself the list's current row, and says nothing when it is not", () => {
        wrapper = mount(SideRow, { props: { name: "Anna Lee", isCurrent: true } });
        expect(wrapper.attributes("aria-current")).toBe("true");

        wrapper.unmount();
        wrapper = mount(SideRow, { props: { name: "Anna Lee" } });
        expect(wrapper.attributes("aria-current")).toBeUndefined();
    });

    test.each([true, false])("on a phone (%s) it takes the phone's height", isPhone => {
        wrapper = mount(SideRow, { props: { name: "Anna Lee" }, global: { provide: providedSession({ isPhone }) } });
        expect(wrapper.classes().includes("is-phone")).toBe(isPhone);
    });

    // The list's keys move focus to the row's button, so the list is handed the button as it is
    // drawn and null as it goes.
    test("hands its button to the list as it is drawn, and null as it goes", () => {
        const handed: unknown[] = [];
        wrapper = mount(SideRow, { props: { name: "Anna Lee", hitRef: (element: unknown) => handed.push(element) } });
        expect(handed[handed.length - 1]).toBe(wrapper.element);

        wrapper.unmount();
        wrapper = null;
        expect(handed[handed.length - 1]).toBeNull();
    });

    test("takes the list's attributes and a press on its button", async () => {
        const pressed = jest.fn();
        wrapper = mount(SideRow, { props: { name: "Anna Lee" }, attrs: { "data-testid": "channel-row", tabindex: -1, onClick: pressed } });

        expect(wrapper.attributes("data-testid")).toBe("channel-row");
        expect(wrapper.attributes("tabindex")).toBe("-1");
        await wrapper.trigger("click");
        expect(pressed).toHaveBeenCalledTimes(1);
    });

    // A row kept in place while it is off fades what it shows, as the list row's dimmed state
    // does; its fill stays whole, so its hover and current wash read the same.
    test("fades a dimmed row's face and words, not its fill", () => {
        const style = styleOf("sideRow.partial.obs");

        for (const part of [".chat-row-face", ".chat-row-main", ".chat-row-title"]) {
            expect([part, ruleOf(style, `.chat-row.is-dimmed > ${part}`)]).toEqual([part, expect.stringMatching(/opacity:\s*\.62/)]);
        }
        expect(ruleOf(style, ".chat-row.is-dimmed")).not.toMatch(/opacity/);
    });

    // Moved from the sidebar's Compact table with the rows: one line 32px, 44px on a phone, a gap
    // of 8px, the comfortable row's own corner kept; the face column 20px, 22px on a phone.
    test("draws Compact as the same row tighter", () => {
        const style = styleOf("sideRow.partial.obs");

        expect(ruleOf(style, ".chat-row.is-compact.is-cs")).toMatch(/height:\s*32px/);
        expect(ruleOf(style, ".chat-row.is-compact.is-cs")).toMatch(/gap:\s*8px/);
        expect(ruleOf(style, ".chat-row")).toMatch(/border-radius:\s*var\(--chat-r-row\)/);
        for (const compactRow of [".chat-row.is-compact.is-cs", ".chat-row.is-phone.is-compact.is-cs"]) {
            expect(ruleOf(style, compactRow)).not.toMatch(/border-radius/);
        }
        expect(ruleOf(style, ".chat-row.is-phone.is-compact.is-cs")).toMatch(/height:\s*44px/);
        expect(ruleOf(style, ".chat-row.is-compact .chat-row-face")).toMatch(/width:\s*20px/);
        expect(ruleOf(style, ".chat-row.is-phone.is-compact .chat-row-face")).toMatch(/width:\s*22px/);
    });

    test("keeps the parts' style rules", () => {
        expect(partRuleBreaks("sideRow.partial.obs")).toEqual([]);
    });

    // Two screens each styling the row drifted apart once; the row's box and its lines are this
    // part's alone. A screen styles only what it puts in the row, a channel's tile or a mark.
    test("is the one home of the row's look", () => {
        const own = /\.chat-row(?:-(?:face|main|top|name|time|sub|prev|end|title))?(?![\w-])/;
        const owner = resolve(chatFolder, "ChatShell/ui/sideRow.partial.obs");
        const reaches = components(chatFolder)
            .filter(path => path !== owner)
            .flatMap(path => selectorsOf(path).filter(selector => own.test(selector.split(" ").pop() ?? "")).map(selector => `${relative(chatFolder, path)}: ${selector}`));

        expect(reaches).toEqual([]);
        expect(readFileSync(resolve(chatFolder, "ChatShell/components/channelSidebar.partial.obs"), "utf8")).toMatch(/<SideRow\b/);
        expect(readFileSync(resolve(chatFolder, "ChatBots/botList.partial.obs"), "utf8")).toMatch(/<SideRow\b/);
    });
});
