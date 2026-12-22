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
// Every box in chat that holds words the person typed counts itself, so the page can say whether a
// restart would lose any. A box nobody thought to count would be lost in silence, so the last test
// reads the client for one.
import { readdirSync, readFileSync } from "fs";
import { join } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { Component, defineComponent, h, nextTick, Ref, ref } from "vue";
import { chatSessionKey } from "../../../../src/Communication/Chat/ChatShell/chatSession.partial";
import ChatSettings from "../../../../src/Communication/Chat/ChatShell/components/chatSettings.partial.obs";
import ConversationDetails from "../../../../src/Communication/Chat/ChatShell/components/conversationDetails.partial.obs";
import PluginPart from "../../../../src/Communication/Chat/ChatShell/components/pluginPart.partial.obs";
import ChipEditor from "../../../../src/Communication/Chat/ChatShell/ui/chipEditor.partial.obs";
import Field from "../../../../src/Communication/Chat/ChatShell/ui/field.partial.obs";
import { computerOf, providedSession } from "./sessionShapes";
import { shellFolder } from "./statusStore";

let mockPlugin: Component;
jest.mock("../../../../src/Communication/Chat/ChatShell/pluginCode.partial", () => ({ loadPluginCode: async () => mockPlugin }));

let boxes: Ref<number>;
let unkept: Ref<number>;
let wrapper: VueWrapper | null = null;

function draw(part: Component, props: Record<string, unknown>): VueWrapper {
    const session = { ...providedSession({ computer: computerOf() })[chatSessionKey as symbol], unsentBoxes: boxes, unkeptBoxes: unkept };
    wrapper = mount(part, { props, attachTo: document.body, global: { provide: { [chatSessionKey as symbol]: session } } });
    return wrapper;
}

beforeEach(() => {
    boxes = ref(0);
    unkept = ref(0);
});
afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

test.each([["a field", Field, "modelValue"], ["a message box", ChipEditor, "text"]] as const)("%s counts from its first words to its last, and no longer than it is there", async (_name, part, words) => {
    const w = draw(part as Component, { [words]: "" });
    expect(boxes.value).toBe(0);
    for (const [text, count] of [["H", 1], ["Hello", 1], ["  ", 0], ["Again", 1]] as const) {
        await w.setProps({ [words]: text });
        expect(boxes.value).toBe(count);
    }

    w.unmount();
    wrapper = null;
    expect(boxes.value).toBe(0);
});

test("a box counts as lost by a reload unless a draft keeps its words", async () => {
    const w = draw(ChipEditor, { text: "Hello", isDraftKept: true });
    expect([boxes.value, unkept.value]).toEqual([1, 0]);
    w.unmount();
    draw(Field, { modelValue: "Why it was reported" });
    expect([boxes.value, unkept.value]).toEqual([1, 1]);
});

test("a search is not counted", () => {
    draw(Field, { modelValue: "easter", leadingIcon: "search" });
    expect(boxes.value).toBe(0);
});

test("a conversation's name counts only while it differs from the saved one", async () => {
    const w = draw(ConversationDetails, {
        isOpen: true, kind: "group", title: "Ushers", groupName: "Ushers", campuses: [], canRename: true, nameMaxLength: 100,
        facts: { channel_id: "c1", channel_type: "dm", is_member: true, can_leave: true, member_count: 3, leaders: [], faces: [], people: [] },
        leave: { kind: "idle" }, rename: { kind: "idle" }
    });
    expect(boxes.value).toBe(0);
    await w.get("[data-testid='rename-input']").setValue("Sunday ushers");
    expect(boxes.value).toBe(1);
    await w.setProps({ groupName: "Sunday ushers" });
    expect(boxes.value).toBe(0);
});

test("a highlight word typed and not added still counts once its page is closed, until Settings is", async () => {
    const w = draw(ChatSettings, {
        isOpen: true, section: "notifications", campusName: null, switches: { show_profile_details: true, is_open_dm_allowed: false, reaction_push: true }, notes: {}, push: "offered",
        limits: { highlight_words_max: 20, highlight_word_min_length: 2, highlight_word_max_length: 40 }, isChurchEmailOn: true
    });
    await nextTick();
    await w.get("[data-testid='words-row']").trigger("click");
    await nextTick();
    await w.get("[data-testid='word-field'] input").setValue("easter");
    expect(boxes.value).toBeGreaterThan(0);
    await w.get("[data-testid='page-back']").trigger("click");
    await nextTick();
    expect(w.find("[data-testid='word-field']").exists()).toBe(false);
    expect(boxes.value).toBeGreaterThan(0);

    await w.setProps({ isOpen: false });
    expect(boxes.value).toBe(0);
});

test("a plugin's part counts while it is drawn, since chat cannot see into its fields", async () => {
    mockPlugin = defineComponent({ setup: () => () => h("textarea") });
    const w = draw(PluginPart, { url: "/p.js", title: "Ask", chat: {} });
    await new Promise(resolve => setTimeout(resolve, 0));
    expect(w.find("textarea").exists()).toBe(true);
    expect(boxes.value).toBe(1);
    w.unmount();
    wrapper = null;
    expect(boxes.value).toBe(0);
});

test("every part that takes typing with an element of its own counts itself, but for a search", () => {
    // each searches for people or rooms, and keeps nothing the person wrote
    const searches = ["channelDirectory.partial.obs", "peoplePicker.partial.obs"];
    const uncounted = ["", "components", "ui"].flatMap(folder => readdirSync(join(shellFolder, folder))
        .filter(name => name.endsWith(".obs"))
        .filter(name => {
            const source = readFileSync(join(shellFolder, folder, name), "utf8");
            const template = source.slice(0, source.indexOf("<script"));
            const inputs = template.match(/<(?:textarea|input|TextBox)\b[^>]*>|contenteditable/gi) ?? [];
            const isTyped = inputs.some(input => !/type="(?:radio|checkbox|range|file)"/.test(input));
            return isTyped && !source.includes("useUnsentWords(");
        }));

    expect(uncounted.sort()).toEqual(searches);
});
