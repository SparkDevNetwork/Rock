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
// The @ picker. It opens when the person types @ at the start of a line or after a space, never
// right after a chip or inside a word, and lists the room's people under "People in this channel",
// each with their face and name, the first row active; with nobody to list it says "No one in this
// channel matches." The editor keeps focus and acts as the combobox: it carries aria-expanded,
// aria-controls naming the listbox and aria-activedescendant naming the active row. Up and Down
// move, Enter or Tab inserts the chip and a space, and Escape closes. Enter never sends while there
// is somebody to choose; with nobody, it does what it does in the box. @all is its first row only where the composer is told it is offered, and alone
// where the person may not see who is in the room; with neither, there is no picker at all.
//
// The component these tests are written to, components/mentionPicker.partial.obs:
//
//   props: target: HTMLElement | null      the editor it lists for: its keys and its combobox attributes
//          people: MentionPerson[]         chat_search_mentionable's people, six in view, up to twenty offered
//          isAllOffered: boolean           the @all row leads the list
//   emits: choose(token: string, name: string), the row's token (<@guid> or <@all>) and its chip's name
//          close                            Escape
//          enter(event)                     an Enter that waited for the answer, which found nobody
//   marks: mention-picker (the popover), mention-option (each row, role="option")
//   exports: MentionPickerSource = { canMention: boolean, people: MentionPerson[], isAllOffered: boolean }
//
// And the composer, which hosts it:
//
//   props: mentionSource: MentionPickerSource | null    null offers no picker
//   emits: mentionQuery(query: string | null)           the @ query at the caret after each change, null for none
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import { providedSession } from "../sessionShapes";
import MentionPicker from "../../../../../src/Communication/Chat/ChatShell/components/mentionPicker.partial.obs";
import Composer from "../../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs";
import ChipEditor from "../../../../../src/Communication/Chat/ChatShell/ui/chipEditor.partial.obs";
import { peopleSearchFailed } from "../../../../../src/Communication/Chat/ChatShell/errors.partial";
import { caretToEnd, typeOver } from "../../messageBox";

// #region Fixtures

const anna = "a0000002-0000-4000-8000-000000000000";
const ben = "a0000003-0000-4000-8000-000000000000";

const annaPerson = { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null };
const benPerson = { person_alias_guid: ben, nick_name: "Ben", last_name: "Okafor", avatar_url: null };

/** Twenty people, more than the picker shows at once. */
const many = Array.from({ length: 20 }, (_, index) => ({
    person_alias_guid: `a00000${10 + index}-0000-4000-8000-000000000000`,
    nick_name: `Person${index}`,
    last_name: "Lee"
}));

let wrapper: VueWrapper | null = null;

/** The picker on its own, over a stand-in editor. */
function drawPicker(props: Record<string, unknown> = {}): { w: VueWrapper, target: HTMLElement } {
    const target = document.createElement("div");
    target.setAttribute("contenteditable", "true");
    document.body.append(target);
    wrapper = mount(MentionPicker, {
        props: { isOpen: true, target, people: [annaPerson, benPerson], isAllOffered: false, ...props },
        attachTo: document.body
    });
    return { w: wrapper, target };
}

function picker(): HTMLElement | null {
    return document.querySelector<HTMLElement>("[data-testid='mention-picker']");
}

function options(): HTMLElement[] {
    return Array.from(document.querySelectorAll<HTMLElement>("[data-testid='mention-option']"));
}

function activeOption(): HTMLElement | undefined {
    return options().find(o => o.getAttribute("aria-selected") === "true");
}

/** A row's name, the text it reads with its face's initials taken out. */
function nameOf(option: HTMLElement): string {
    const face = option.querySelector("[data-testid='avatar']")?.textContent ?? "";
    return (option.textContent ?? "").replace(face, "").replace(/\s+/g, " ").trim();
}

async function press(target: HTMLElement, key: string, extra: KeyboardEventInit = {}): Promise<KeyboardEvent> {
    const event = new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true, ...extra });
    target.dispatchEvent(event);
    await nextTick();
    return event;
}

/** The composer, its owner keeping its text as the shell keeps each conversation's. */
function mountComposer(props: Record<string, unknown>): VueWrapper {
    const mounted: VueWrapper = mount(Composer, {
        props: { text: "", "onUpdate:text": (text: string) => mounted.setProps({ text }), ...props },
        attachTo: document.body
    });
    return mounted;
}

/** The composer with a picker source. */
function drawComposer(source: Record<string, unknown> | null): VueWrapper {
    wrapper = mountComposer({ mentionSource: source });
    return wrapper;
}

function editorOf(w: VueWrapper): HTMLElement {
    return w.get("[data-testid='composer-input']").element as HTMLElement;
}

/** Types words over what the composer holds, a mention written as its token. */
async function typeWords(w: VueWrapper, text: string): Promise<void> {
    typeOver(editorOf(w), text);
    await nextTick();
    await nextTick();
}

/** The wire text the box holds now. */
function boxText(w: VueWrapper): string {
    return (w.findComponent(ChipEditor).vm as unknown as { getText: () => string }).getText();
}

/** The last @ query the composer told of. */
function lastQuery(w: VueWrapper): string | null | undefined {
    const queries = w.emitted("mentionQuery") ?? [];
    return queries[queries.length - 1]?.[0] as string | null | undefined;
}

const people = { canMention: true, people: [annaPerson, benPerson], isAllOffered: false };

beforeAll(() => {
    window.ResizeObserver ??= class {
        observe(): void { /* jsdom lays nothing out. */ }
        unobserve(): void { /* As above. */ }
        disconnect(): void { /* As above. */ }
    } as unknown as typeof ResizeObserver;
    Element.prototype.scrollIntoView ??= function scrollIntoView(): void { /* jsdom scrolls nothing. */ };
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

// #endregion Fixtures

describe("the picker's rows", () => {
    test("are headed People in this channel, each a face and the person's name, with no line under it", () => {
        drawPicker();

        expect(picker()?.textContent).toContain("People in this channel");
        expect(options()).toHaveLength(2);
        expect(options().map(nameOf)).toEqual(["Anna Reyes", "Ben Okafor"]);
        expect(options()[0].querySelector("[data-testid='avatar']")).not.toBeNull();
    });

    test("keep six in view and let the arrows reach the twentieth person", async () => {
        const { target } = drawPicker({ people: many });
        expect(options()).toHaveLength(20);
        const scroll = jest.spyOn(options()[19], "scrollIntoView");
        await press(target, "ArrowUp");
        await nextTick();
        expect(activeOption()).toBe(options()[19]);
        expect(scroll).toHaveBeenCalledWith({ block: "nearest" });
        await press(target, "ArrowDown");
        expect(activeOption()).toBe(options()[0]);
    });

    test("start with the first row active, the only one selected", () => {
        drawPicker();

        expect(options().map(o => o.getAttribute("aria-selected"))).toEqual(["true", "false"]);
        expect(options()[0].classList.contains("is-active")).toBe(true);
        expect(options()[1].classList.contains("is-active")).toBe(false);
    });

    test("say No one in this channel matches. when there is nobody to list", () => {
        drawPicker({ people: [] });

        expect(options()).toHaveLength(0);
        expect(picker()?.textContent?.trim()).toBe("No one in this channel matches.");
    });

    test("choose a person by a press too", async () => {
        const { w } = drawPicker();
        expect(options()).toHaveLength(2);

        options()[1].dispatchEvent(new MouseEvent("mousedown", { bubbles: true, cancelable: true }));
        options()[1].click();
        await nextTick();

        expect(w.emitted("choose")?.[0]).toEqual([`<@${ben}>`, "Ben Okafor", null]);
    });
});

describe("the @all row", () => {
    test("leads the list when offered: @all over Notify everyone in this channel", () => {
        drawPicker({ isAllOffered: true });

        const [all, first] = options();
        expect(options()).toHaveLength(3);
        expect(all.textContent).toContain("@all");
        expect(all.textContent).toContain("Notify everyone in this channel");
        expect(nameOf(first)).toBe("Anna Reyes");
        expect(all.getAttribute("aria-selected")).toBe("true");
    });

    // The mark the @all chip carries, drawn at a face's size where the people's faces go.
    test("leads with the group mark at a face's size", () => {
        drawPicker({ isAllOffered: true });

        const mark = options()[0].querySelector(".chat-all-mark") as HTMLElement | null;
        expect(mark).not.toBeNull();
        expect(mark?.getAttribute("aria-hidden")).toBe("true");
        expect(mark?.style.getPropertyValue("--chat-all-mark-s")).toBe("28px");
        expect(mark?.querySelector("svg")).not.toBeNull();
    });

    test("is not drawn unless offered", () => {
        drawPicker();

        expect(options().some(o => o.textContent?.includes("@all"))).toBe(false);
        expect(picker()?.textContent).not.toContain("Notify everyone in this channel");
    });

    test("stands alone, with no empty line, where it is offered and nobody is listed", () => {
        drawPicker({ people: [], isAllOffered: true });

        expect(options()).toHaveLength(1);
        expect(picker()?.textContent).not.toContain("No one in this channel matches.");
    });

    test("inserts the @all token", async () => {
        const { w, target } = drawPicker({ isAllOffered: true });

        await press(target, "Enter");

        // the room has no photo
        expect(w.emitted("choose")?.[0]).toEqual(["<@all>", "@all", null]);
    });
});

describe("the editor as the picker's combobox", () => {
    test("is expanded, controls the listbox and points at the active row", () => {
        const { target } = drawPicker();

        const listbox = document.querySelector("[role='listbox']");
        expect(listbox).not.toBeNull();
        expect(target.getAttribute("aria-expanded")).toBe("true");
        expect(target.getAttribute("aria-controls")).toBe(listbox?.id);
        expect(listbox?.id).toBeTruthy();
        expect(options().every(o => o.getAttribute("role") === "option" && !!o.id)).toBe(true);
        expect(target.getAttribute("aria-activedescendant")).toBe(options()[0].id);
    });

    test("is collapsed again, pointing at nothing, once the picker goes", () => {
        const { w, target } = drawPicker();
        expect(target.getAttribute("aria-expanded")).toBe("true");

        w.unmount();
        wrapper = null;

        expect(target.getAttribute("aria-expanded")).not.toBe("true");
        expect(target.hasAttribute("aria-activedescendant")).toBe(false);
    });
});

describe("the picker in a direct message or group", () => {
    test("says conversation where a channel says channel: its heading, the @all row and the empty line", () => {
        drawPicker({ isConversation: true, isAllOffered: true });

        expect(picker()?.textContent).toContain("People in this conversation");
        expect(options()[0].textContent).toContain("Notify everyone in this conversation");
        expect(picker()?.textContent).not.toContain("channel");

        wrapper?.unmount();
        drawPicker({ isConversation: true, people: [] });
        expect(picker()?.textContent?.trim()).toBe("No one in this conversation matches.");
    });

    test("is told so by its composer, which is not a channel's, and the @all chip it inserts says so too", async () => {
        wrapper = mountComposer({ mentionSource: { ...people, isAllOffered: true }, isChannel: false });
        await typeWords(wrapper, "@");

        expect(picker()?.textContent).toContain("People in this conversation");

        await press(editorOf(wrapper), "Enter");
        expect(editorOf(wrapper).querySelector("[data-testid='editor-chip']")?.getAttribute("aria-label")).toBe("@all, everyone in this conversation");
    });

    test("a channel's composer keeps saying channel", async () => {
        wrapper = mountComposer({ mentionSource: { ...people, isAllOffered: true }, isChannel: true });
        await typeWords(wrapper, "@");

        expect(picker()?.textContent).toContain("People in this channel");

        await press(editorOf(wrapper), "Enter");
        expect(editorOf(wrapper).querySelector("[data-testid='editor-chip']")?.getAttribute("aria-label")).toBe("@all, everyone in this channel");
    });
});

describe("the picker's keys, pressed in the editor", () => {
    test("Down and Up move the active row, wrapping at the ends", async () => {
        const { target } = drawPicker();

        const down = await press(target, "ArrowDown");
        expect(down.defaultPrevented).toBe(true);
        expect(activeOption()).toBe(options()[1]);
        expect(target.getAttribute("aria-activedescendant")).toBe(options()[1].id);

        await press(target, "ArrowDown");
        expect(activeOption()).toBe(options()[0]);

        await press(target, "ArrowUp");
        expect(activeOption()).toBe(options()[1]);
    });

    test.each(["Enter", "Tab"])("%s chooses the active row and keeps the key from the editor", async key => {
        const { w, target } = drawPicker();
        await press(target, "ArrowDown");

        const event = await press(target, key);

        expect(event.defaultPrevented).toBe(true);
        expect(w.emitted("choose")).toEqual([[`<@${ben}>`, "Ben Okafor", null]]);
    });

    test("Escape closes, and keeps the key from the editor", async () => {
        const { w, target } = drawPicker();

        const event = await press(target, "Escape");

        expect(event.defaultPrevented).toBe(true);
        expect(w.emitted("close")).toHaveLength(1);
        expect(w.emitted("choose")).toBeUndefined();
    });

    // Tab past a popover's end closes it, as every popover closes; with nothing to choose the key
    // is the browser's, which moves focus on from the editor.
    test("Tab with nothing to choose closes, and leaves the key to the browser", async () => {
        const { w, target } = drawPicker({ people: [] });

        const event = await press(target, "Tab");

        expect(event.defaultPrevented).toBe(false);
        expect(w.emitted("close")).toHaveLength(1);
        expect(w.emitted("choose")).toBeUndefined();
    });
});

describe("the picker while its answer is on its way", () => {
    test("draws nothing until the open's first answer, holding Enter meanwhile so it never sends", async () => {
        const { w, target } = drawPicker({ people: [], isAwaitingAnswer: true, isAwaitingFirstAnswer: true });

        // hidden, its way in held until it shows
        expect(picker()?.classList.contains("is-waiting")).toBe(true);
        expect(picker()?.getAttribute("aria-hidden")).toBe("true");
        expect(document.querySelector(".chat-mention-empty")).toBeNull();
        expect(target.getAttribute("aria-expanded")).not.toBe("true");
        const enter = await press(target, "Enter");
        expect(enter.defaultPrevented).toBe(true);

        await w.setProps({ people: [annaPerson, benPerson], isAwaitingAnswer: false, isAwaitingFirstAnswer: false });
        await nextTick();

        expect(picker()?.classList.contains("is-waiting")).toBe(false);
        expect(picker()?.hasAttribute("aria-hidden")).toBe(false);
        expect(options().map(nameOf)).toEqual(["Anna Reyes", "Ben Okafor"]);
    });

    test("says nobody matches only once the answer for what was typed is empty", async () => {
        const { w } = drawPicker({ people: [annaPerson] });
        await w.setProps({ people: [], isAwaitingAnswer: true });
        await nextTick();

        expect(document.querySelector(".chat-mention-empty")).toBeNull();
        // the rows drawn last stay while the answer comes, none of them active
        expect(options().map(nameOf)).toEqual(["Anna Reyes"]);
        expect(activeOption()).toBeUndefined();

        await w.setProps({ isAwaitingAnswer: false });
        await nextTick();
        expect(picker()?.textContent?.trim()).toBe("No one in this channel matches.");
    });

    test.each(["Enter", "Tab"])("%s with no row matching what was typed waits for the answer and takes its first row, never a stale one", async key => {
        const { w, target } = drawPicker({ people: [annaPerson] });
        await w.setProps({ people: [], isAwaitingAnswer: true });
        await nextTick();

        const event = await press(target, key);
        expect(event.defaultPrevented).toBe(true);
        expect(w.emitted("choose")).toBeUndefined();

        await w.setProps({ people: [benPerson], isAwaitingAnswer: false });
        await nextTick();
        expect(w.emitted("choose")).toEqual([[`<@${ben}>`, "Ben Okafor", null]]);
    });

    test("a key typed after a waiting Enter takes the wait back", async () => {
        const { w, target } = drawPicker({ people: [annaPerson] });
        await w.setProps({ people: [], isAwaitingAnswer: true });
        await nextTick();

        await press(target, "Enter");
        const typed = await press(target, "o");
        expect(typed.defaultPrevented).toBe(false);
        // The stand-in editor has no browser to type the letter and publish the query.
        await w.setProps({ query: "o", people: [benPerson], isAwaitingAnswer: false });
        await nextTick();

        expect(w.emitted("choose")).toBeUndefined();
    });

    test("an answer that finds nobody ends a waiting Enter with nothing chosen", async () => {
        const { w, target } = drawPicker({ people: [annaPerson] });
        await w.setProps({ people: [], isAwaitingAnswer: true });
        await nextTick();

        await press(target, "Enter");
        await w.setProps({ isAwaitingAnswer: false });
        await nextTick();
        await w.setProps({ people: [benPerson] });
        await nextTick();

        expect(w.emitted("choose")).toBeUndefined();
    });

    test("Enter takes the narrowed row matching what was typed while the answer is on its way", async () => {
        const { w, target } = drawPicker({ people: [benPerson], isAwaitingAnswer: true });

        await press(target, "Enter");

        expect(w.emitted("choose")).toEqual([[`<@${ben}>`, "Ben Okafor", null]]);
    });
});

describe("Enter where nobody matches", () => {
    const nobody = { canMention: true, people: [], isAllOffered: false };

    test("sends the words, as the hint under the box says", async () => {
        const w = drawComposer(nobody);
        await typeWords(w, "see you @zzz");
        expect(picker()?.textContent?.trim()).toBe("No one in this conversation matches.");

        await press(editorOf(w), "Enter");

        expect(w.emitted("send")).toEqual([["see you @zzz"]]);
    });

    test("with Shift makes a line", async () => {
        const w = drawComposer(nobody);
        await typeWords(w, "see you @zzz");

        await press(editorOf(w), "Enter", { shiftKey: true });

        expect(w.emitted("send")).toBeUndefined();
        expect(boxText(w)).toBe("see you @zzz\n");
    });

    test("pressed before the answer is in sends once it is, and only once", async () => {
        const w = drawComposer({ ...nobody, isAwaitingAnswer: true, isAwaitingFirstAnswer: true });
        await typeWords(w, "see you @zzz");
        await press(editorOf(w), "Enter");
        expect(w.emitted("send")).toBeUndefined();

        await w.setProps({ mentionSource: nobody });
        await nextTick();
        expect(w.emitted("send")).toEqual([["see you @zzz"]]);
    });

    test("held down until the answer is in sends once, as pressed", async () => {
        const w = drawComposer({ ...nobody, isAwaitingAnswer: true, isAwaitingFirstAnswer: true });
        await typeWords(w, "see you @zzz");
        await press(editorOf(w), "Enter");
        await press(editorOf(w), "Enter", { repeat: true });

        await w.setProps({ mentionSource: nobody });
        await nextTick();
        expect(w.emitted("send")).toEqual([["see you @zzz"]]);
    });

    test("with Shift, pressed before the answer is in, makes a line once it is", async () => {
        const w = drawComposer({ ...nobody, isAwaitingAnswer: true, isAwaitingFirstAnswer: true });
        await typeWords(w, "see you @zzz");
        await press(editorOf(w), "Enter", { shiftKey: true });

        await w.setProps({ mentionSource: nobody });
        await nextTick();
        expect(w.emitted("send")).toBeUndefined();
        expect(boxText(w)).toBe("see you @zzz\n");
    });

    test("an Enter waiting for the answer is taken back by Escape", async () => {
        const waiting = { ...nobody, isAwaitingAnswer: true };
        const w = drawComposer({ ...waiting, people: [annaPerson] });
        await typeWords(w, "see you @zzz");
        await w.setProps({ mentionSource: waiting });
        await press(editorOf(w), "Enter");
        await press(editorOf(w), "Escape");

        await w.setProps({ mentionSource: nobody });
        await nextTick();
        expect(w.emitted("send")).toBeUndefined();
    });
});

describe("a search that failed", () => {
    const failed = { canMention: true, people: [], isAllOffered: false, isSearchFailed: true };

    test.each([
        ["alone", false, 0],
        ["under @all", true, 1]
    ])("is said, never that nobody matches: %s", async (_where, isAllOffered, rows) => {
        const w = drawComposer({ ...failed, isAllOffered });
        await typeWords(w, "see you @a");

        expect(options()).toHaveLength(rows);
        expect(picker()?.textContent).toContain(peopleSearchFailed.alone);
        expect(picker()?.textContent).not.toContain("matches.");
    });

    test.each([false, true])("drops an Enter that waited for it, and the next sends as typed (@all offered: %s)", async isAllOffered => {
        const w = drawComposer({ canMention: true, people: [], isAllOffered, isAwaitingAnswer: true, isAwaitingFirstAnswer: true });
        await typeWords(w, "see you @ben");
        await press(editorOf(w), "Enter");

        await w.setProps({ mentionSource: { ...failed, isAllOffered } });
        await nextTick();
        expect(w.emitted("send")).toBeUndefined();
        expect(boxText(w)).toBe("see you @ben");
        expect(picker()?.textContent).toContain(peopleSearchFailed.alone);

        if (!isAllOffered) {
            await press(editorOf(w), "Enter");
            expect(w.emitted("send")).toEqual([["see you @ben"]]);
        }
    });
});

describe("@all where the person may not use it", () => {
    test.each([
        ["nobody else matches", { canMention: true, people: [] }, 0],
        ["a name matches too", { canMention: true, people: [{ ...annaPerson, nick_name: "Allen" }] }, 1],
        ["the room's people are hidden", { canMention: false, people: [] }, 0]
    ])("says so where %s", async (_where, source, rows) => {
        const w = drawComposer({ isAllOffered: false, isAllRefused: true, ...source });

        await typeWords(w, "@all");

        expect(options()).toHaveLength(rows);
        expect(picker()?.textContent).toContain("You can't mention everyone in this conversation.");
        expect(picker()?.textContent).not.toContain("No one in this conversation matches.");
    });
});

describe("the picker in the composer", () => {
    test.each([
        ["at the start of the box", "@an", "an"],
        ["after a space", "Hi @an", "an"],
        ["after a new line", "Hi\n@an", "an"],
        ["as a bare @", "Hi @", ""]
    ])("opens on @ %s, with the query after it", async (_where, words, query) => {
        const w = drawComposer(people);

        await typeWords(w, words);

        expect(lastQuery(w)).toBe(query);
        expect(picker()).not.toBeNull();
        expect(options().map(nameOf)).toEqual(["Anna Reyes", "Ben Okafor"]);
    });

    test("hands its people to the editor, so a pasted token of one of them is drawn as their chip", async () => {
        const w = drawComposer(people);
        const editor = editorOf(w);
        editor.focus();
        caretToEnd(editor);

        const paste = new Event("paste", { bubbles: true, cancelable: true });
        Object.defineProperty(paste, "clipboardData", { value: { getData: (format: string) => format === "text/plain" ? `<@${ben}> hi` : "" } });
        editor.dispatchEvent(paste);
        await nextTick();

        expect(editor.querySelector("[data-testid='editor-chip']")?.textContent).toContain("Ben Okafor");
        expect(boxText(w)).toBe(`<@${ben}> hi`);
    });

    test("forgets the chips it drew in one conversation once it is another's, so a pasted token from there stays text", async () => {
        wrapper = mountComposer({ mentionSource: people, conversationKey: "room-1" });
        const w = wrapper;
        await typeWords(w, "@be");
        await w.setProps({ mentionSource: { ...people, people: [benPerson] } });
        await nextTick();
        await press(editorOf(w), "Enter");
        await nextTick();
        expect(editorOf(w).querySelectorAll("[data-testid='editor-chip']")).toHaveLength(1);

        await w.setProps({ conversationKey: "room-2", mentionSource: { ...people, people: [annaPerson] } });
        await typeWords(w, "x");
        const editor = editorOf(w);
        caretToEnd(editor);
        const paste = new Event("paste", { bubbles: true, cancelable: true });
        Object.defineProperty(paste, "clipboardData", { value: { getData: (format: string) => format === "text/plain" ? ` <@${ben}>` : "" } });
        editor.dispatchEvent(paste);
        await nextTick();

        expect(editor.querySelector("[data-testid='editor-chip']")).toBeNull();
        expect(boxText(w)).toBe(`x <@${ben}>`);
    });

    test("does not open on @ right after a chip", async () => {
        const w = drawComposer(people);
        await typeWords(w, "Hi @");
        expect(picker()).not.toBeNull();

        await typeWords(w, `<@${anna}>@`);

        expect(lastQuery(w)).toBeNull();
        expect(picker()).toBeNull();
    });

    test("does not open on @ inside a word", async () => {
        const w = drawComposer(people);
        await typeWords(w, "@");
        expect(picker()).not.toBeNull();

        await typeWords(w, "mail me at anna@");

        expect(lastQuery(w)).toBeNull();
        expect(picker()).toBeNull();
    });

    test("closes once the caret leaves the query", async () => {
        const w = drawComposer(people);
        await typeWords(w, "Hi @an");
        expect(picker()).not.toBeNull();

        await typeWords(w, "Hi @an there");

        expect(picker()).toBeNull();
    });

    test("makes the editor its combobox while open", async () => {
        const w = drawComposer(people);

        await typeWords(w, "@an");

        const editor = editorOf(w);
        const listbox = document.querySelector("[role='listbox']");
        expect(editor.getAttribute("aria-expanded")).toBe("true");
        expect(editor.getAttribute("aria-controls")).toBe(listbox?.id);
        expect(editor.getAttribute("aria-activedescendant")).toBe(options()[0].id);
    });

    test.each(["Enter", "Tab"])("a change without a named key cancels the choice waiting on %s", async key => {
        const w = drawComposer({ ...people, people: [], isAwaitingAnswer: true, isAwaitingFirstAnswer: true });
        await typeWords(w, "Meet @be");
        await press(editorOf(w), key);
        await press(editorOf(w), "Unidentified", { keyCode: 229 });
        await typeWords(w, "Meet @bet");
        expect(lastQuery(w)).toBe("bet");
        await w.setProps({ mentionSource: { ...people, people: [{ ...benPerson, nick_name: "Beth" }] } });
        await nextTick();
        await w.get("form").trigger("submit");
        expect(w.emitted("send")).toEqual([["Meet @bet"]]);
    });

    test("leaves the editor collapsed, pointing at nothing, when an Enter pressed before the first answer chooses once it comes", async () => {
        const w = drawComposer({ canMention: true, people: [], isAllOffered: false, isAwaitingAnswer: true, isAwaitingFirstAnswer: true });
        await typeWords(w, "Hi @an");
        expect(picker()).not.toBeNull();

        await press(editorOf(w), "Enter");
        await w.setProps({ mentionSource: { ...people, isAwaitingAnswer: false, isAwaitingFirstAnswer: false } });
        for (let i = 0; i < 4; i++) {
            await nextTick();
        }

        const editor = editorOf(w);
        expect(boxText(w)).toBe(`Hi <@${anna}> `);
        expect(picker()).toBeNull();
        expect(editor.getAttribute("aria-expanded")).toBe("false");
        expect(editor.hasAttribute("aria-controls")).toBe(false);
        expect(editor.hasAttribute("aria-activedescendant")).toBe(false);
    });

    test.each(["Enter", "Tab"])("%s inserts the active person's chip and a space in place of the query, and sends nothing", async key => {
        const w = drawComposer(people);
        await typeWords(w, "Hi @an");

        await press(editorOf(w), key);
        await nextTick();

        expect(w.emitted("send")).toBeUndefined();
        expect(boxText(w)).toBe(`Hi <@${anna}> `);
        expect(editorOf(w).querySelectorAll("[data-testid='editor-chip']")).toHaveLength(1);
        expect(picker()).toBeNull();
    });

    test("Escape closes it and keeps the text, and the next Enter sends", async () => {
        const w = drawComposer(people);
        await typeWords(w, "Hi @an");
        expect(picker()).not.toBeNull();

        await press(editorOf(w), "Escape");
        expect(picker()).toBeNull();
        expect(boxText(w)).toBe("Hi @an");

        await press(editorOf(w), "Enter");
        expect(w.emitted("send")).toEqual([["Hi @an"]]);
    });

    test("closed and opened again at once, draws one picker: the last one's way out never lies over the new one", async () => {
        // a browser that animates, with Vue's own transitions running as they do on a page
        const animations = Element.prototype.getAnimations;
        Element.prototype.getAnimations = () => [];
        try {
            const w: VueWrapper = mount(Composer, {
                props: { text: "", mentionSource: people, "onUpdate:text": (text: string) => w.setProps({ text }) },
                attachTo: document.body,
                global: { stubs: { transition: false } }
            });
            wrapper = w;
            await typeWords(w, "Hi @an");
            await press(editorOf(w), "Escape");

            await typeWords(w, "Hi @a");

            expect(document.querySelectorAll(".chat-mention-pop")).toHaveLength(1);
            expect(picker()).not.toBeNull();
        }
        finally {
            Element.prototype.getAnimations = animations;
        }
    });

    test("is not offered where the person may not see who is in the room and holds no @all right", async () => {
        const w = drawComposer({ canMention: false, people: [], isAllOffered: false });

        await typeWords(w, "@");
        expect(picker()).toBeNull();

        await press(editorOf(w), "Enter");
        expect(w.emitted("send")).toEqual([["@"]]);

        // the same room once the person may see who is in it
        await w.setProps({ mentionSource: people });
        await typeWords(w, "@");
        expect(picker()).not.toBeNull();
    });

    test("is not offered with no source at all", async () => {
        const w = drawComposer(null);

        await typeWords(w, "@");
        expect(picker()).toBeNull();

        await w.setProps({ mentionSource: people });
        await typeWords(w, "@");
        expect(picker()).not.toBeNull();
    });

    test("offers @all alone where the person may not see who is in the room but holds the right", async () => {
        const w = drawComposer({ canMention: false, people: [], isAllOffered: true });

        await typeWords(w, "@");

        expect(options()).toHaveLength(1);
        expect(options()[0].textContent).toContain("@all");

        await press(editorOf(w), "Enter");
        expect(w.emitted("send")).toBeUndefined();
        expect(boxText(w)).toBe("<@all> ");
    });
});

// The picker draws each person as their face, their photo when they have one.
describe("a person's face in the picker", () => {
    test("is their photo, or their initials when they have none", () => {
        drawPicker({ people: [{ ...annaPerson, avatar_url: "https://photos.example/anna.jpg" }, { ...benPerson, avatar_url: null }] });

        const options = Array.from(document.querySelectorAll("[data-testid='mention-option']"));
        expect(options[0].querySelector(".chat-av img")?.getAttribute("src")).toBe("https://photos.example/anna.jpg");
        expect(options[1].querySelector(".chat-av img")).toBeNull();
        expect(options[1].querySelector(".chat-av")?.textContent?.trim()).toBe("BO");
    });

    test("chooses a person with their photo, so the chip draws it", async () => {
        const { w } = drawPicker({ people: [{ ...annaPerson, avatar_url: "https://photos.example/anna.jpg" }] });

        (document.querySelector("[data-testid='mention-option']") as HTMLElement).click();
        await nextTick();

        expect(w.emitted("choose")?.[0]).toEqual([`<@${anna}>`, "Anna Reyes", "https://photos.example/anna.jpg"]);
    });
});

describe("the picker's campus line", () => {
    const north = "ca000001-0000-4000-8000-000000000000";

    test("names each person's campus under the name, from the church's campus names", () => {
        const target = document.createElement("div");
        target.setAttribute("contenteditable", "true");
        document.body.append(target);
        wrapper = mount(MentionPicker, {
            props: { isOpen: true, target, people: [{ ...annaPerson, campus_id: north.toUpperCase() }, benPerson], isAllOffered: false },
            attachTo: document.body,
            global: { provide: providedSession({ campusNames: { [north]: "North campus" } }) }
        });

        expect(options()[0].querySelector("[data-testid='mention-option-campus']")?.textContent).toBe("North campus");
        expect(options()[1].querySelector("[data-testid='mention-option-campus']")).toBeNull();
        expect(options()[0].querySelector("b")?.textContent).toBe("Anna Reyes");
    });
});

// The same picker lists emoji for a ":" query, each by its name with its code under it.
describe("the emoji a colon suggests", () => {
    const glyph = (code: string, label: string, emoji: string | null, keywords: string[] = []): Record<string, unknown> => ({ code, label, emoji, image_url: emoji ? null : "https://cdn.example.org/x.png", category: "smileys", keywords });
    const emojiSource = {
        favorites: [], recents: [], churchName: "Cedar Hill",
        catalog: [glyph("smile", "smile", "😄"), glyph("heart_eyes", "smiling with heart eyes", "😍"), glyph("smirk", "smirk", "😏"), glyph("cedar_hill", "cedar hill", null, ["church"])]
    };

    async function typed(words: string): Promise<{ w: VueWrapper, box: HTMLElement }> {
        const w = wrapper = mountComposer({ title: "Anna Reyes", emojiSource });
        const box = w.get("[contenteditable='true']").element as HTMLElement;
        box.focus();
        typeOver(box, words);
        for (let i = 0; i < 6; i++) {
            await nextTick();
        }
        return { w, box };
    }

    test("lists those whose code it begins, Enter putting the first in the box without sending", async () => {
        const { w, box } = await typed("Great :smi");

        expect(options().map(nameOf)).toEqual(["😄Smile:smile:", "😏Smirk:smirk:"]);
        expect(box.getAttribute("aria-expanded")).toBe("true");

        await press(box, "Enter");
        await nextTick();
        expect(w.emitted("update:text")?.slice(-1)).toEqual([["Great 😄 "]]);
        expect(w.emitted("emojiChosen")).toEqual([["smile"]]);
        expect(w.emitted("send")).toBeUndefined();
    });

    test("falls back to the words of their names, and puts a church's own emoji in as its code", async () => {
        const { w, box } = await typed(":chur");

        expect(options()).toHaveLength(1);
        await press(box, "Enter");
        await nextTick();
        expect(w.emitted("update:text")?.slice(-1)).toEqual([[":cedar_hill: "]]);
    });

    // Vue's own transitions run here as on a page, so what is on its way out is still drawn.
    test.each([
        ["with nobody to mention", []],
        ["where @all is offered", { canMention: true, people: [], isAllOffered: true }]
    ])("keeps its last rows on its way out, %s", async (_where, mentionSource) => {
        const animations = Element.prototype.getAnimations;
        Element.prototype.getAnimations = () => [];
        const frames = jest.spyOn(window, "requestAnimationFrame").mockReturnValue(0);
        try {
            const w: VueWrapper = wrapper = mount(Composer, {
                props: { text: "", emojiSource, mentionSource: Array.isArray(mentionSource) ? { canMention: true, people: [], isAllOffered: false } : mentionSource, "onUpdate:text": (text: string) => w.setProps({ text }) },
                attachTo: document.body,
                global: { stubs: { transition: false } }
            });
            await typeWords(w, ":smi");
            const rows = options().map(nameOf);
            expect(rows).toHaveLength(2);

            // the words that asked are gone, so no emoji is found any more
            await typeWords(w, "Hi");

            expect(document.querySelector(".chat-mention-pop.is-leaving")).not.toBeNull();
            expect(Array.from(document.querySelectorAll(".chat-mention-pop [role='option']")).map(row => nameOf(row as HTMLElement))).toEqual(rows);
            expect(document.querySelector(".chat-mention-pop")?.textContent).not.toMatch(/No one in this|@all/);

            // a screen reader's own press reaches a row the pointer and the keys cannot
            expect(document.querySelector(".chat-mention-pop")?.hasAttribute("inert")).toBe(true);
            const written = w.emitted("update:text")?.length;
            document.querySelector<HTMLElement>(".chat-mention-pop [role='option']")?.click();
            await nextTick();
            expect(w.emitted("emojiChosen")).toBeUndefined();
            expect(w.emitted("update:text")).toHaveLength(written ?? 0);
        }
        finally {
            frames.mockRestore();
            Element.prototype.getAnimations = animations;
        }
    });

    test("opens nothing where no emoji matches, and Escape closes the list with the words kept", async () => {
        await typed(":zzz");
        expect(picker()).toBeNull();
        wrapper?.unmount();

        const { w, box } = await typed(":smi");
        expect(picker()).not.toBeNull();
        await press(box, "Escape");
        await nextTick();
        expect(box.getAttribute("aria-expanded")).not.toBe("true");
        expect(w.emitted("update:text")?.slice(-1)).toEqual([[":smi"]]);
    });
});
