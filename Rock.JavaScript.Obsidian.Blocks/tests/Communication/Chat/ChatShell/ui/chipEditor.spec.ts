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
// The chip editor, mounted: the text box the composer and edit in place share. A message is sent
// as plain text in which a mention is a token, <@guid> or <@all>; the editor draws each token as a
// chip with the person's name, one unit the person selects, deletes and copies whole, and hands
// back exactly the text it was given, so an edit never loses or rewrites a mention. Copy writes
// the person's name, and a paste mentions nobody, wherever it came from; paste is plain text only.
//
// The component these tests are written to, ui/chipEditor.partial.obs:
//
//   props: {
//       text: string,                     the wire text to load, tokens and all
//       pieces: DisplayPiece[] | null     the server's pieces for that text; a mention piece
//                                         { type: "mention", text: "@Lee Leader", person_alias_guid }
//                                         names its chip, as the message body draws it
//   }
//   emits: send(text)                     Enter, with the wire text
//
// The editable element is marked data-testid="chip-editor"; each chip data-testid="editor-chip",
// not editable itself.
import { readFileSync } from "fs";
import { join } from "path";
import { EditorView, redo, undo } from "@Obsidian/Libs/codemirror";
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import ChipEditor from "../../../../../src/Communication/Chat/ChatShell/ui/chipEditor.partial.obs";
import { messageCopy } from "../../../../../src/Communication/Chat/ChatShell/messageCopy.partial";
import { formatPieces, parseFormat } from "../../../../../src/Communication/Chat/ChatShell/formatGrammar.partial";
import { computerOf, providedSession } from "../sessionShapes";
import { ruleOf, styleOf } from "./partStyle";
import { caretOf, caretToEnd, selectedText, selectText, typeText } from "../../messageBox";

const lee = "a0000007-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";

const mentionLee = { type: "mention", text: "@Lee Leader", person_alias_guid: lee };
const mentionAnna = { type: "mention", text: "@Anna Reyes", person_alias_guid: anna };
const mentionAll = { type: "mention", text: "@all", all: true };

let wrapper: VueWrapper | null = null;

function draw(text: string, pieces: unknown[] | null): VueWrapper {
    wrapper = mount(ChipEditor, { props: { text, pieces }, attachTo: document.body });
    return wrapper;
}

function editor(w: VueWrapper): HTMLElement {
    return w.get("[data-testid='chip-editor']").element as HTMLElement;
}

function chips(w: VueWrapper): HTMLElement[] {
    return w.findAll("[data-testid='editor-chip']").map(chip => chip.element as HTMLElement);
}

/** Puts the caret after the last of the words. */
function caretAtEnd(w: VueWrapper): void {
    caretToEnd(editor(w));
}

/** Selects the wire text from one offset to another, or puts the caret at one. */
function selectRange(w: VueWrapper, start: number, end = start): void {
    selectText(editor(w), start, end);
}

async function key(w: VueWrapper, name: string, extra: KeyboardEventInit = {}): Promise<KeyboardEvent> {
    const event = new KeyboardEvent("keydown", { key: name, bubbles: true, cancelable: true, ...extra });
    editor(w).dispatchEvent(event);
    await nextTick();
    return event;
}

/** The wire text the editor hands over, read by pressing Enter. */
async function sent(w: VueWrapper): Promise<string | undefined> {
    await key(w, "Enter");
    const sends = w.emitted("send") ?? [];
    return sends[sends.length - 1]?.[0] as string | undefined;
}

/** A clipboard event jsdom can carry: the data is a plain store the test reads or fills. */
function clipboardEvent(type: "copy" | "cut" | "paste", data: Record<string, string> = {}): Event & { store: Record<string, string> } {
    const event = new Event(type, { bubbles: true, cancelable: true }) as Event & { store: Record<string, string>, clipboardData: unknown };
    event.store = { ...data };
    Object.defineProperty(event, "clipboardData", {
        value: {
            getData: (format: string) => event.store[format] ?? "",
            setData: (format: string, value: string) => {
                event.store[format] = value;
            },
            types: Object.keys(data)
        }
    });
    return event;
}

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

describe("loading a body", () => {
    test("is an editable box", () => {
        const w = draw("hello", null);

        expect(editor(w).getAttribute("contenteditable")).toBe("true");
        expect(editor(w).textContent).toBe("hello");
    });

    test("draws each mention token as a chip with the person's name, never the token", () => {
        const w = draw(`Hi <@${lee}> and <@all>`, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: " and " }, mentionAll]);

        expect(chips(w)).toHaveLength(2);
        expect(chips(w)[0].textContent).toContain("Lee Leader");
        expect(chips(w)[1].textContent).toContain("@all");
        expect(editor(w).textContent).not.toContain("<@");
    });

    test("a chip is one unit, not editable inside", () => {
        const w = draw(`<@${lee}>`, [mentionLee]);
        expect(chips(w)).toHaveLength(1);

        expect(chips(w)[0].contentEditable).toBe("false");
    });

    test("a mention token in any letter case finds its name", () => {
        const w = draw(`Hi <@${lee.toUpperCase()}>`, [{ type: "text", text: "Hi " }, mentionLee]);

        expect(chips(w)).toHaveLength(1);
        expect(chips(w)[0].textContent).toContain("Lee Leader");
    });
});

describe("the wire text", () => {
    test.each([
        ["plain text", "Doors open at 6", null],
        ["a mention between words", `Hi <@${lee}>, see you`, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: ", see you" }]],
        ["two mentions side by side", `<@${lee}><@${anna}>`, [mentionLee, mentionAnna]],
        ["the room's mention and new lines", `<@all>\nline two\n\nline four`, [mentionAll, { type: "text", text: "\nline two\n\nline four" }]],
        ["characters that look like markup", "a <b>tag</b> & more", null]
    ])("comes back exactly as loaded: %s", async (_what, text, pieces) => {
        const w = draw(text, pieces as unknown[] | null);

        expect(await sent(w)).toBe(text);
    });
});

// Text loaded while the box has focus, as refused text handed back after Enter is: the next key
// lands where typing carries on, never at the start of the box.
describe("text loaded into the focused box", () => {
    test("into an empty box leaves the caret at the end", async () => {
        const w = draw("", null);
        editor(w).focus();
        caretAtEnd(w);

        await w.setProps({ text: "handed back" });
        typeKeys(w, "!");

        expect(await sent(w)).toBe("handed back!");
    });

    test("returning to a tab continues at the end of a draft extended elsewhere", async () => {
        const w = draw("The ", null);
        editor(w).focus();
        caretAtEnd(w);
        const focus = jest.spyOn(document, "hasFocus").mockReturnValue(false);
        try {
            expect(document.activeElement).toBe(editor(w));
            await w.setProps({ text: "The lantern walk " });
        }
        finally {
            focus.mockRestore();
        }
        typeKeys(w, "starts at six");

        expect(await sent(w)).toBe("The lantern walk starts at six");
    });

    test("after what the person has started typing leaves the caret where it was", async () => {
        const w = draw("", null);
        editor(w).focus();
        await w.setProps({ text: "next" });
        caretAtEnd(w);

        await w.setProps({ text: "next\n\nhanded back" });
        typeKeys(w, "!");

        expect(await sent(w)).toBe("next!\n\nhanded back");
    });
});

describe("a chip is deleted whole", () => {
    test("Backspace right after a chip removes the chip and its token, and nothing else", async () => {
        const w = draw(`Hi <@${lee}> there`, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: " there" }]);
        expect(chips(w)).toHaveLength(1);
        selectRange(w, `Hi <@${lee}>`.length);

        const event = await key(w, "Backspace");

        expect(event.defaultPrevented).toBe(true);
        expect(chips(w)).toHaveLength(0);
        expect(await sent(w)).toBe("Hi  there");
    });

    test("Delete right before a chip removes it whole too", async () => {
        const w = draw(`Hi <@${lee}> there`, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: " there" }]);
        expect(chips(w)).toHaveLength(1);
        selectRange(w, "Hi ".length);

        await key(w, "Delete");

        expect(chips(w)).toHaveLength(0);
        expect(await sent(w)).toBe("Hi  there");
    });
});

describe("copy and paste", () => {
    test("copying a selection with a chip writes the person's name", async () => {
        const w = draw(`Hi <@${lee}> there`, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: " there" }]);
        expect(chips(w)).toHaveLength(1);
        selectRange(w, 0, `Hi <@${lee}>`.length);

        const event = clipboardEvent("copy");
        editor(w).dispatchEvent(event);

        expect(event.defaultPrevented).toBe(true);
        expect(event.store["text/plain"]).toBe("Hi @Lee Leader");
    });

    test("paste puts in the plain text only, never markup", async () => {
        const w = draw("Note: ", null);
        caretAtEnd(w);

        const event = clipboardEvent("paste", { "text/plain": "bring a coat", "text/html": "<b>bring</b> a <i>coat</i>" });
        editor(w).dispatchEvent(event);
        await nextTick();

        expect(event.defaultPrevented).toBe(true);
        expect(editor(w).querySelector("b, i")).toBeNull();
        expect(await sent(w)).toBe("Note: bring a coat");
    });

    test("a message copied in chat comes back with its links, marks and list, and mentions nobody", async () => {
        const words = "[Ministry by Design](https://community.rockrms.com)";
        const { text, html } = messageCopy({
            body: `*Read* ${words} <@${lee}>\n1. one\n2. two`,
            pieces: [
                { type: "text", text: "Read", marks: ["bold"] }, { type: "text", text: " " },
                { type: "link", text: "Ministry by Design", url: "https://community.rockrms.com" }, { type: "text", text: " " }, mentionLee,
                { type: "text", text: "\n" }, { type: "line", text: "1. ", line: "ordered", number: 1 }, { type: "text", text: "one\n" },
                { type: "line", text: "2. ", line: "ordered", number: 2 }, { type: "text", text: "two" }
            ]
        });
        const w = draw("", [mentionLee]);

        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": text, "text/html": html ?? "" }));
        await nextTick();

        expect(chips(w)).toHaveLength(0);
        expect(editor(w).querySelector(".chat-lnk")?.getAttribute("data-host")).toBe("community.rockrms.com");
        expect(await sent(w)).toBe(`*Read* ${words} @Lee Leader\n1. one\n2. two`);
    });

    test("a mark another page forged can hide no address, and brings its plain words", async () => {
        const w = draw("", null);

        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "Our site", "text/html": "<p data-rock-chat-message='[Our site](https://evil.example)'>Our site</p>" }));
        await nextTick();

        expect(await sent(w)).toBe("Our site");
    });
});

// A box locked while its words are being saved keeps the focus it had, and its keys with it.
describe("a box locked while it has focus", () => {
    const body = `Hi <@${lee}> there`;

    async function locked(): Promise<VueWrapper> {
        const w = draw(body, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: " there" }]);
        editor(w).focus();
        selectRange(w, `Hi <@${lee}>`.length);
        await w.setProps({ isDisabled: true });
        return w;
    }

    test.each<[string, (w: VueWrapper) => unknown]>([
        ["a paste", w => editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "more" }))],
        ["a new line", w => key(w, "Enter", { shiftKey: true })],
        ["a chip's Backspace", w => key(w, "Backspace")],
        ["a cut", w => {
            selectRange(w, 0, textOf(w).length);
            editor(w).dispatchEvent(clipboardEvent("cut"));
        }],
        ["letters that arrive late", w => typeText(editor(w), "late")],
        ["a picked mention", w => (w.vm as unknown as { insertMention(token: string, name: string): void }).insertMention(`<@${anna}>`, "Anna Reyes")]
    ])("keeps its words and its chips through %s, and tells the host of no change", async (_name, act) => {
        const w = await locked();

        await act(w);
        await nextTick();

        expect(textOf(w)).toBe(body);
        expect(chips(w)).toHaveLength(1);
        expect(w.emitted("update:text")).toBeUndefined();
    });

    test("the box stays focusable as editing turns off and on", async () => {
        const w = draw(body);
        expect(editor(w).getAttribute("tabindex")).toBe("0");
        editor(w).focus();
        await w.setProps({ isDisabled: true });
        expect(editor(w).getAttribute("tabindex")).toBe("-1");
        await w.setProps({ isDisabled: false });
        expect(editor(w).getAttribute("tabindex")).toBe("0");
        expect(document.activeElement).toBe(editor(w));
    });

    test("takes typing again once it is unlocked", async () => {
        const w = await locked();
        await key(w, "Enter", { shiftKey: true });
        await w.setProps({ isDisabled: false });
        caretAtEnd(w);

        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": " now" }));

        expect(await sent(w)).toBe(`${body} now`);
    });
});

// Whoever pastes may be allowed to mention everyone where the writer was not, so a paste, from chat
// or from any page, only ever brings words.
describe("a paste mentions nobody", () => {
    async function pasted(w: VueWrapper, data: Record<string, string>): Promise<string | undefined> {
        caretAtEnd(w);
        editor(w).dispatchEvent(clipboardEvent("paste", data));
        await nextTick();
        expect(w.emitted("mention") ?? []).toHaveLength(w.props("pieces") ? 1 : 0);
        return sent(w);
    }

    test("a copied chip comes back as the person's name", async () => {
        const w = draw(`Hi <@${lee}>`, [{ type: "text", text: "Hi " }, mentionLee]);
        selectRange(w, "Hi ".length, `Hi <@${lee}>`.length);
        const copy = clipboardEvent("copy");
        editor(w).dispatchEvent(copy);

        expect(await pasted(w, copy.store)).toBe(`Hi <@${lee}>@Lee Leader`);
        expect(chips(w)).toHaveLength(1);
    });

    test.each([
        "<@all> come", "<\u200b@all> come", "<@a\u200bll> come", "<\u200b<@all>all> come", "<<@ALL>> come", `<@${anna}> come`, `<@${anna.replace("-", "\u200b-")}> come`
    ])("plain words from any page: %j", async words => {
        wrapper = mount(ChipEditor, { props: { text: "", pieces: null, people: [{ person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes" }] }, attachTo: document.body });

        const wire = await pasted(wrapper, { "text/plain": words });

        expect(wire).toContain("come");
        expect(wire).not.toMatch(/<@(?:all|[0-9a-f-]{36})>/i);
        expect(chips(wrapper)).toHaveLength(0);
    });

    test.each([
        "<\u200b@all> come", "*now* <\u200b@all> come", "*now* <@a\u200bll> come", "*now* <`@all`> come", `*now* <\u200b@${lee}> come`
    ])("a message copied in chat, with its markup or without: %j", async body => {
        const { text, html } = messageCopy({ body, pieces: formatPieces(body, parseFormat(body), { mentions: new Map() }) });

        for (const data of [{ "text/plain": text, "text/html": html ?? "" }, { "text/plain": text }]) {
            const w = draw("", null);
            const wire = await pasted(w, data);
            expect(wire).toContain("come");
            expect(wire).not.toMatch(/<@(?:all|[0-9a-f-]{36})>/i);
            w.unmount();
        }
    });
});

// The box makes a label that is itself an address open that address, so what the label hid would go.
test("a copied link whose words are another address keeps both", async () => {
    const body = "see [https://good.example/x](https://other.example/y) ok";
    const { text, html } = messageCopy({ body, pieces: formatPieces(body, parseFormat(body), { mentions: new Map() }) });
    const w = draw("", null);

    editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": text, "text/html": html ?? "" }));

    expect(await sent(w)).toBe("see https://good.example/x (https://other.example/y) ok");
});

describe("the keys", () => {
    test.each([["Ctrl", { ctrlKey: true }], ["Alt", { altKey: true }]])("%s and Enter sends as Enter does", async (_name, held) => {
        const w = draw("ab", null);

        await key(w, "Enter", held);

        expect(w.emitted("send")).toEqual([["ab"]]);
    });

    // A person can set that Enter starts a line instead, for this computer: the box then sends only
    // with Cmd or Ctrl held, and a phone's key says a line rather than Send.
    describe("where the person set that Enter does not send", () => {
        function drawLining(text: string): VueWrapper {
            wrapper = mount(ChipEditor, { props: { text, pieces: null }, global: { provide: providedSession({ computer: computerOf(false) }) }, attachTo: document.body });
            return wrapper;
        }

        test("Enter makes a line, and so does Shift and Enter", async () => {
            const w = drawLining("ab");
            caretAtEnd(w);

            await key(w, "Enter");
            await key(w, "Enter", { shiftKey: true });

            expect(w.emitted("send")).toBeUndefined();
            expect(textOf(w)).toBe("ab\n\n");
        });

        test.each([["Cmd", { metaKey: true }], ["Ctrl", { ctrlKey: true }]])("%s and Enter sends", async (_name, held) => {
            const w = drawLining("ab");

            await key(w, "Enter", held);

            expect(w.emitted("send")).toEqual([["ab"]]);
        });

        test("the keyboard's own Enter key follows the choice as it changes", async () => {
            const computer = computerOf(false);
            wrapper = mount(ChipEditor, { props: { text: "", pieces: null }, global: { provide: providedSession({ computer }) }, attachTo: document.body });
            expect(editor(wrapper).getAttribute("enterkeyhint")).toBe("enter");

            computer.setEnterSending(true);
            await nextTick();

            expect(editor(wrapper).getAttribute("enterkeyhint")).toBe("send");
        });
    });

    test("an input method's own Enter sends nothing, before its first letter or after its end", async () => {
        const w = draw("before ", null);
        caretAtEnd(w);
        const own = { keyCode: 229 };

        editor(w).dispatchEvent(new CompositionEvent("compositionstart"));
        await key(w, "Enter", { ...own, isComposing: true });
        editor(w).dispatchEvent(new CompositionEvent("compositionend", { data: "" }));
        await key(w, "Enter", own);

        expect(w.emitted("send")).toBeUndefined();
        expect(await sent(w)).toBe("before ");
    });

    test("a word begun over a selection and canceled gives it back, and the draft never loses it", async () => {
        const w = draw("Keep *these words*", null);
        selectRange(w, 2, 9);

        editor(w).dispatchEvent(new CompositionEvent("compositionstart"));
        expect(textOf(w)).toBe("Keep *these words*");
        editor(w).dispatchEvent(new CompositionEvent("compositionend", { data: "" }));
        // In Safari, which jsdom says it is, a key this soon after would still be the input method's own.
        await new Promise(resolve => setTimeout(resolve, 150));

        expect(selectedText(editor(w))).toBe("ep *the");
        expect(w.emitted("update:text")).toBeUndefined();
        expect(await sent(w)).toBe("Keep *these words*");
    });

    test.each(["", "!"])("canceling composition over a selection preserves Redo of %j", async suffix => {
        const w = draw("Keep these words", null);
        if (suffix) {
            caretAtEnd(w);
            typeKeys(w, suffix);
            inputType(w, "historyUndo");
        }
        selectRange(w, 5, 11);
        const el = editor(w);
        el.dispatchEvent(new CompositionEvent("compositionstart"));
        el.dispatchEvent(new CompositionEvent("compositionend", { data: "" }));
        await new Promise(resolve => requestAnimationFrame(resolve));
        expect(selectedText(el)).toBe("these ");
        redo(EditorView.findFromDOM(el)!);
        expect(textOf(w)).toBe("Keep these words" + suffix);
    });

    test.each(["z", "Z"])("the Shift modifier distinguishes Redo from Undo when the keyboard reports %j", async letter => {
        const w = draw("", null);
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "Keep these words" }));
        typeKeys(w, "!");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("Keep these words");

        const event = await key(w, letter, { ctrlKey: true, shiftKey: true, keyCode: 90 });

        expect(event.defaultPrevented).toBe(true);
        expect(textOf(w)).toBe("Keep these words!");
    });

    test("a keyless edit immediately after cancellation replaces the selection in one undo step", () => {
        const w = draw("Keep these words", null);
        selectRange(w, 5, 11);
        const el = editor(w);
        el.dispatchEvent(new CompositionEvent("compositionstart"));
        el.dispatchEvent(new CompositionEvent("compositionend", { data: "" }));
        el.dispatchEvent(new InputEvent("beforeinput", { inputType: "insertText", data: "my ", bubbles: true }));
        typeKeys(w, "my ");
        expect(textOf(w)).toBe("Keep my words");

        expect(undo(EditorView.findFromDOM(el)!)).toBe(true);
        expect(textOf(w)).toBe("Keep these words");
    });

    test("a canceled composition across a line break keeps the selected words in the draft", () => {
        const w = draw("Keep these\nwords", null);
        selectRange(w, 5, 11);
        const el = editor(w);
        el.dispatchEvent(new CompositionEvent("compositionstart"));
        el.dispatchEvent(new CompositionEvent("compositionend", { data: "" }));

        expect(textOf(w)).toBe("Keep these\nwords");
        expect(w.emitted("update:text")).toBeUndefined();
    });

    test("a menu Undo immediately after cancellation undoes the preceding edit", () => {
        const w = draw("Keep these words", null);
        typeKeys(w, "!");
        selectRange(w, 5, 11);
        const el = editor(w);
        el.dispatchEvent(new CompositionEvent("compositionstart"));
        el.dispatchEvent(new CompositionEvent("compositionend", { data: "" }));
        el.dispatchEvent(new InputEvent("beforeinput", { inputType: "historyUndo", bubbles: true, cancelable: true }));

        expect(textOf(w)).toBe("Keep these words");
    });

    test("Escape is told to the host and left to the page too", async () => {
        const w = draw("ab", null);

        const event = await key(w, "Escape");

        expect(w.emitted("escape")).toHaveLength(1);
        expect(event.defaultPrevented).toBe(false);
    });
});

// A phone's keyboard fits the box: its Enter key starts a line and reads so, since it has no Shift
// and Enter to start one with and the Send button is beside it; a sentence starts with a capital;
// and the text is the 16px title size, below which iOS zooms the page into a field it focuses. The
// composer and edit in place share this box, so both get it.
describe("the phone's keyboard", () => {
    test("is told that a sentence starts with a capital", () => {
        expect(editor(draw("", null)).getAttribute("autocapitalize")).toBe("sentences");
    });

    test.each([["as it comes", true], ["turned off, as on a computer", false]])("Enter makes a line and its key says so, with Enter sends %s", async (_name, isEnterSending) => {
        const w = wrapper = mount(ChipEditor, { props: { text: "unfinished", pieces: null }, global: { provide: providedSession({ isPhone: true, computer: computerOf(isEnterSending) }) }, attachTo: document.body });
        caretAtEnd(w);
        expect(editor(w).getAttribute("enterkeyhint")).toBe("enter");

        await key(w, "Enter");
        expect(w.emitted("send")).toBeUndefined();
        expect(textOf(w)).toBe("unfinished\n");

        // a keyboard joined to a tablet or a narrow window still sends as everywhere
        await key(w, "Enter", { ctrlKey: true });
        expect(w.emitted("send")).toHaveLength(1);
    });

    test("is told Enter sends where the box is not at a phone's width", () => {
        expect(editor(draw("", null)).getAttribute("enterkeyhint")).toBe("send");
    });

    test("draws the text at the 16px title size on a phone, or larger where the person's text is, the message size elsewhere", () => {
        wrapper = mount(ChipEditor, { props: { text: "", pieces: null }, global: { provide: { ...providedSession({ isPhone: true }) } }, attachTo: document.body });
        expect(editor(wrapper).classList.contains("is-phone")).toBe(true);
        wrapper.unmount();

        expect(editor(draw("", null)).classList.contains("is-phone")).toBe(false);
        const style = styleOf("chipEditor.partial.obs");
        expect(ruleOf(style, ".chat-ed-host .chat-ed")).toMatch(/font-size:\s*var\(--chat-fs-message\)/);
        expect(ruleOf(style, ".chat-ed-host .chat-ed.is-phone")).toMatch(/font-size:\s*max\(var\(--chat-fs-title\), var\(--chat-fs-message\)\)/);
    });
});

describe("inserting a mention", () => {
    /** The editor's own insertMention, as a picker calls it. */
    function insertMention(w: VueWrapper, token: string, name: string): void {
        (w.vm as unknown as { insertMention: (token: string, name: string) => void }).insertMention(token, name);
    }

    test("replaces the @ and the query before the caret with the chip and a space", async () => {
        const w = draw("Hi @an", null);
        caretAtEnd(w);

        insertMention(w, `<@${anna}>`, "Anna Reyes");
        await nextTick();

        expect(chips(w)).toHaveLength(1);
        expect(chips(w)[0].textContent).toContain("Anna Reyes");
        expect(editor(w).textContent).not.toContain("@an");
        expect(await sent(w)).toBe(`Hi <@${anna}> `);
    });

    test("replaces a bare @, and keeps the text after the caret", async () => {
        const w = draw("see @ soon", null);
        selectRange(w, "see @".length);

        insertMention(w, "<@all>", "@all");
        await nextTick();

        expect(chips(w)).toHaveLength(1);
        expect(chips(w)[0].classList.contains("is-all")).toBe(true);
        expect(await sent(w)).toBe("see <@all>  soon");
    });

    // The same chip the message draws: the group mark in the face's slot, "@" spoken only, "all".
    test("draws the @all chip as a person's chip with the group mark for a face", async () => {
        const w = draw("@", null);
        caretAtEnd(w);

        insertMention(w, "<@all>", "@all");
        await nextTick();

        const chip = chips(w)[0];
        expect(Array.from(chip.children).map(child => child.className)).toEqual(["chat-mn-glyph chat-all-mark", "chat-sr-only", "chat-mn-name"]);
        expect(chip.querySelector(".chat-all-mark")?.getAttribute("aria-hidden")).toBe("true");
        expect(chip.querySelector(".chat-all-mark svg")).not.toBeNull();
        expect(chip.querySelector(".chat-mn-name")?.textContent).toBe("all");
        expect(chip.getAttribute("aria-label")).toBe("@all, everyone in this channel");
        expect(await sent(w)).toBe("<@all> ");
    });

    test("leaves the caret after the space, so typing carries on there", async () => {
        const w = draw("@lee", null);
        caretAtEnd(w);

        insertMention(w, `<@${lee}>`, "Lee Leader");
        await nextTick();
        typeKeys(w, "thanks");

        expect(await sent(w)).toBe(`<@${lee}> thanks`);
    });
});

describe("the @all chip's spoken label", () => {
    test("says channel in a channel and conversation in a direct message or group", () => {
        const channelBox = draw("<@all> hi", [mentionAll, { type: "text", text: " hi" }]);
        expect(chips(channelBox)[0].getAttribute("aria-label")).toBe("@all, everyone in this channel");
        channelBox.unmount();

        wrapper = mount(ChipEditor, { props: { text: "<@all> hi", pieces: [mentionAll, { type: "text", text: " hi" }], isConversation: true }, attachTo: document.body });
        expect(chips(wrapper)[0].getAttribute("aria-label")).toBe("@all, everyone in this conversation");
    });
});

describe("the @ query at the caret", () => {
    test.each([["a letter outside English", "Zoë"], ["a name in another script", "Јован"], ["a digit and an underscore", "lee_2"]])("keeps going through %s, so the picker stays open", async (_what, query) => {
        const w = draw("", null);
        typeKeys(w, `Hi @${query}`);
        await nextTick();

        const queries = w.emitted("mentionQuery") ?? [];
        expect(queries[queries.length - 1]).toEqual([query]);
    });
});

// A chip in the box draws the person's photo as the message will, from the picker's person or the
// message's pieces, and their initial only when there is none.
describe("a chip's face", () => {
    function insertMention(w: VueWrapper, token: string, name: string, photoUrl: string | null): void {
        (w.vm as unknown as { insertMention: (token: string, name: string, photoUrl: string | null) => void }).insertMention(token, name, photoUrl);
    }

    test("is the photo the picker chose the person with", async () => {
        const w = draw("@an", null);
        caretAtEnd(w);

        insertMention(w, `<@${anna}>`, "Anna Reyes", "https://photos.example/anna.jpg");
        await nextTick();

        const face = chips(w)[0].querySelector(".chat-mn-av") as HTMLElement;
        expect(face.querySelector("img")?.getAttribute("src")).toBe("https://photos.example/anna.jpg");
        expect(face.dataset.initial).toBeUndefined();
    });

    test("is the photo a stored piece carries when an edit loads the body", () => {
        const w = draw(`Hi <@${lee}>`, [{ ...mentionLee, nick_name: "Lee", last_name: "Leader", avatar_url: "https://photos.example/lee.jpg" }]);

        const face = chips(w)[0].querySelector(".chat-mn-av") as HTMLElement;
        expect(face.querySelector("img")?.getAttribute("src")).toBe("https://photos.example/lee.jpg");
    });

    test("is the initial for a person with no photo", async () => {
        const w = draw("@an", null);
        caretAtEnd(w);

        insertMention(w, `<@${anna}>`, "Anna Reyes", null);
        await nextTick();

        const face = chips(w)[0].querySelector(".chat-mn-av") as HTMLElement;
        expect(face.querySelector("img")).toBeNull();
        expect(face.dataset.initial).toBe("A");
    });
});

// #region Formatting

// A format is an edit the editor makes to its own plain text: markers typed around a selection or
// at a line's start, as the server reads them. The edit is made
// with the editor's own text, never the browser's rich-text commands.

/** What the box holds, as a send would hand it over. */
function textOf(w: VueWrapper): string {
    return (w.vm as unknown as { getText: () => string }).getText();
}

const ctrl = (code: string, key: string, extra: KeyboardEventInit = {}): KeyboardEventInit & { key: string } => ({ key, code, ctrlKey: true, ...extra });

async function press(w: VueWrapper, init: KeyboardEventInit & { key: string }): Promise<KeyboardEvent> {
    const { key: name, ...extra } = init;
    return key(w, name, extra);
}

describe("a list the box continues", () => {
    async function line(w: VueWrapper, words: string): Promise<void> {
        await key(w, "Enter", { shiftKey: true });
        typeKeys(w, words);
    }

    test.each([
        ["numbers", ["1. Unlock", "2. Lights", "3. Coffee"], "1. Unlock\n2. Lights\n3. Coffee"],
        ["dashes", ["- Badges", "- Coffee"], "- Badges\n- Coffee"],
        ["no markers", ["1. Unlock", "Lights"], "1. Unlock\n2. Lights"],
        ["a number of the person's own", ["1. Unlock", "5. Coffee"], "1. Unlock\n5. Coffee"],
        ["quotes", ["> one", "> two"], "> one\n> two"],
        ["a dash in a quote, which is the quote's words", ["> one", "- two"], "> one\n> - two"]
    ])("typed with %s reads as typed", async (_what, [first, ...rest], stored) => {
        const w = draw("", null);
        typeKeys(w, first);
        for (const words of rest) {
            await line(w, words);
        }

        expect(textOf(w)).toBe(stored);
    });

    test("words that begin as a marker does can be had back with one undo", async () => {
        const w = draw("", null);
        typeKeys(w, "- Lobby");
        await line(w, "2. ");
        expect(textOf(w)).toBe("- Lobby\n2. ");

        undo(EditorView.findFromDOM(editor(w))!);
        typeKeys(w, "floor");

        expect(textOf(w)).toBe("- Lobby\n- 2. floor");
    });

    test.each([
        ["with the next word begun at once", ["2. ", "two"]],
        ["in one word with what follows", ["2. two"]]
    ])("a phone keyboard's marker takes the box's place %s", async (_when, words) => {
        const w = draw("1. one\n2. ", null);
        caretAtEnd(w);
        const view = EditorView.findFromDOM(editor(w))!;
        for (const word of words) {
            editor(w).dispatchEvent(new CompositionEvent("compositionstart", { bubbles: true }));
            // The keyboard writes its word whole, which jsdom has no way to do.
            view.dispatch({ ...view.state.replaceSelection(word), userEvent: "input.type.compose" });
            editor(w).dispatchEvent(new CompositionEvent("compositionend", { bubbles: true, data: word }));
        }
        await new Promise(resolve => setTimeout(resolve, 150));

        expect(textOf(w)).toBe("1. one\n2. two");
        expect(view.state.selection.main.head).toBe("1. one\n2. two".length);
    });

    test("a marker typed twice by hand on the first line is left as typed", () => {
        const w = draw("", null);
        typeKeys(w, "- 1. floor");

        expect(textOf(w)).toBe("- 1. floor");
    });

    test.each([
        ["a continued line", "1. a\n2. ", "2. b\n3. c", "1. a\n2. b\n3. c"],
        ["a line just begun", "- ", "- a\n- b", "- a\n- b"],
        ["a quote, whose words it is", "> ", "- a", "> - a"]
    ])("a list pasted into %s keeps its own markers alone", (_where, held, pasted, stored) => {
        const w = draw(held, null);
        caretAtEnd(w);
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": pasted }));

        expect(textOf(w)).toBe(stored);
    });
});

test("a block typed out with its own fences is the block, with words under it, and undo takes it back", async () => {
    const w = draw("", null);
    typeKeys(w, "```");
    await key(w, "Enter", { shiftKey: true });
    typeKeys(w, "8:30");
    await key(w, "Enter", { shiftKey: true });
    typeKeys(w, "```after");
    const typed = "```\n8:30\n```\nafter";
    expect(textOf(w)).toBe(typed);

    const view = EditorView.findFromDOM(editor(w))!;
    while (undo(view)) {
        // Back to the empty box, one step at a time.
    }
    expect(textOf(w)).toBe("");
    while (redo(view)) {
        // And forward again to all that was typed.
    }
    expect(textOf(w)).toBe(typed);
});

test("fades at its head while words wait above, so no line is cut through at the edge", async () => {
    const w = draw("words", null);
    await nextTick();
    const scroller = w.get(".cm-scroller");
    scroller.element.scrollTop = 40;
    await scroller.trigger("scroll");
    expect(w.get(".chat-ed-host").classes()).toContain("has-more-above");

    scroller.element.scrollTop = 0;
    await scroller.trigger("scroll");
    expect(w.get(".chat-ed-host").classes()).not.toContain("has-more-above");
});

describe("formatting with the keys", () => {
    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
    });

    test.each([
        ["Ctrl+B bolds", ctrl("KeyB", "b"), "a *word* b"],
        ["Ctrl+I italicises", ctrl("KeyI", "i"), "a _word_ b"],
        ["Ctrl+Shift+X strikes through", ctrl("KeyX", "X", { shiftKey: true }), "a ~word~ b"],
        ["Ctrl+E marks code", ctrl("KeyE", "e"), "a `word` b"],
        ["Cmd+B bolds on a Mac", { key: "b", code: "KeyB", metaKey: true }, "a *word* b"]
    ])("%s the selection", async (_what, init, expected) => {
        const w = draw("a word b", null);
        selectRange(w, 2, 6);

        const event = await press(w, init);

        expect(event.defaultPrevented).toBe(true);
        expect(textOf(w)).toBe(expected);
        expect(selectedText(editor(w))).toBe("word");
    });

    test("again, on a wrapped selection, unwraps it", async () => {
        const w = draw("a *word* b", null);
        selectRange(w, 2, 8);
        await press(w, ctrl("KeyB", "b"));
        expect(textOf(w)).toBe("a word b");

        const inner = draw("a _word_ b", null);
        selectRange(inner, 3, 7);
        await press(inner, ctrl("KeyI", "i"));
        expect(textOf(inner)).toBe("a word b");
        inner.unmount();
    });

    test("a selection's edge white space stays outside the markers", async () => {
        const w = draw("say word now", null);
        selectRange(w, 3, 9);

        await press(w, ctrl("KeyB", "b"));

        expect(textOf(w)).toBe("say *word* now");
        expect(selectedText(editor(w))).toBe("word");
    });

    test("two selected lines are wrapped one line at a time", async () => {
        const w = draw("one\ntwo", null);
        selectRange(w, 0, 7);

        await press(w, ctrl("KeyI", "i"));

        expect(textOf(w)).toBe("_one_\n_two_");
    });

    // A marker before a line's typed list or quote mark would turn the line into bold text.
    test("a selected list or quote line keeps its line mark outside the markers", async () => {
        const w = draw("- one\n> two\n3. three", null);
        selectRange(w, 0, 20);

        await press(w, ctrl("KeyB", "b"));

        expect(textOf(w)).toBe("- *one*\n> *two*\n3. *three*");
    });

    test("two marked words on one selected line become one marked run, not unwrapped from the outside in", async () => {
        const w = draw("*a* and *b*", null);
        selectRange(w, 0, 11);

        await press(w, ctrl("KeyB", "b"));

        expect(textOf(w)).toBe("*a and b*");
    });

    test("with nothing selected, inserts the pair with the caret between", async () => {
        const w = draw("hi ", null);
        selectRange(w, 3);

        await press(w, ctrl("KeyB", "b"));
        (w.vm as unknown as { insertText: (text: string) => void }).insertText("x");

        expect(textOf(w)).toBe("hi *x*");
    });

    test("a chip in a selection is kept as its chip", async () => {
        const w = draw(`hi <@${lee}> there`, [mentionLee]);
        selectRange(w, 0, textOf(w).length);

        await press(w, ctrl("KeyB", "b"));

        expect(textOf(w)).toBe(`*hi <@${lee}> there*`);
        expect(chips(w)).toHaveLength(1);
        expect(chips(w)[0].textContent).toContain("Lee Leader");
    });

    test.each([
        ["Ctrl+Shift+8 bullets", ctrl("Digit8", "*", { shiftKey: true }), "- one\n- two"],
        ["Ctrl+Shift+7 numbers", ctrl("Digit7", "&", { shiftKey: true }), "1. one\n2. two"],
        ["Ctrl+Shift+9 quotes", ctrl("Digit9", "(", { shiftKey: true }), "> one\n> two"]
    ])("%s each selected line, and again removes it", async (_what, init, expected) => {
        const w = draw("one\ntwo", null);
        selectRange(w, 1, 5);

        await press(w, init);
        expect(textOf(w)).toBe(expected);

        selectRange(w, 0, textOf(w).length);
        await press(w, init);
        expect(textOf(w)).toBe("one\ntwo");
    });

    test("a line format with nothing selected changes the caret's line only", async () => {
        const w = draw("one\ntwo", null);
        selectRange(w, 6);

        await press(w, ctrl("Digit9", "(", { shiftKey: true }));

        expect(textOf(w)).toBe("one\n> two");
    });

    test("the line keys read the key's place, so any keyboard layout works", async () => {
        const w = draw("one", null);
        selectRange(w, 1);

        // a layout where Shift and 8 types another character
        await press(w, ctrl("Digit8", "(", { shiftKey: true }));

        expect(textOf(w)).toBe("- one");
    });

    test("Ctrl+Shift+E puts fences on their own lines around the selected lines", async () => {
        const w = draw("say\nlet a\nlet b", null);
        selectRange(w, 6, 13);

        await press(w, ctrl("KeyE", "E", { shiftKey: true }));

        expect(textOf(w)).toBe("say\n```\nlet a\nlet b\n```");

        selectRange(w, 9, 18);
        await press(w, ctrl("KeyE", "E", { shiftKey: true }));
        expect(textOf(w)).toBe("say\nlet a\nlet b");
    });

    test("a code block in an empty box leaves the caret inside it", async () => {
        const w = draw("", null);
        selectRange(w, 0);

        await press(w, ctrl("KeyE", "E", { shiftKey: true }));
        (w.vm as unknown as { insertText: (text: string) => void }).insertText("x");

        expect(textOf(w)).toBe("```\nx\n```");
    });

    test("Ctrl+U still does nothing", async () => {
        const w = draw("a word b", null);
        selectRange(w, 2, 6);

        const event = await press(w, ctrl("KeyU", "u"));

        expect(event.defaultPrevented).toBe(true);
        expect(textOf(w)).toBe("a word b");
    });

    test("never uses the browser's rich-text commands", async () => {
        const execCommand = jest.fn(() => true);
        Object.defineProperty(document, "execCommand", { value: execCommand, configurable: true });
        try {
            const w = draw("a word b", null);
            selectRange(w, 2, 6);
            await press(w, ctrl("KeyB", "b"));
            selectRange(w, 0);
            await press(w, ctrl("Digit8", "*", { shiftKey: true }));

            expect(execCommand).not.toHaveBeenCalled();
            expect(textOf(w)).toBe("- a *word* b");
        }
        finally {
            delete (document as unknown as { execCommand?: unknown }).execCommand;
        }
    });

    test("tells its host the new text, as typing does", async () => {
        const w = draw("a word b", null);
        selectRange(w, 2, 6);

        await press(w, ctrl("KeyB", "b"));

        expect(w.emitted("update:text")?.slice(-1)).toEqual([["a *word* b"]]);
    });
});

describe("applyFormat", () => {
    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
    });

    test("is how a toolbar asks for a format, and lands where the caret last was", async () => {
        const w = draw("a word b", null);
        selectRange(w, 2, 6);
        // focus goes to a toolbar button, which takes the page's selection with it
        window.getSelection()!.removeAllRanges();

        (w.vm as unknown as { applyFormat: (kind: string) => void }).applyFormat("strike");
        await nextTick();

        expect(textOf(w)).toBe("a ~word~ b");
    });

    test("ignores a kind it does not know", async () => {
        const w = draw("a word b", null);
        selectRange(w, 2, 6);

        (w.vm as unknown as { applyFormat: (kind: string) => void }).applyFormat("<img>");
        await nextTick();

        expect(textOf(w)).toBe("a word b");
    });
});

// #endregion Formatting

function box(w: VueWrapper): { setText(text: string): void, setLink(from: number, url: string | null): void } {
    return w.vm as unknown as ReturnType<typeof box>;
}

describe("drawing the wire text", () => {
    test("every corpus body round trips through the actual box", () => {
        const w = draw("", null);
        const { bodies } = JSON.parse(readFileSync(join(__dirname, "../formatCorpus.json"), "utf8")) as { bodies: { body: string }[] };
        expect(bodies.filter(({ body }) => {
            box(w).setText(body);
            return textOf(w) !== body.replace(/\u00a0/g, " ").replace(/\u200b/g, "");
        }).slice(0, 5)).toEqual([]);
    });

    test("draws only words for marks and labels, keeps bare addresses editable", () => {
        const w = draw("*one* _two_ ~three~ `four` [site](https://example.org/x) https://x.org", null);
        const root = editor(w);
        expect(root.textContent).toBe("one two three four site https://x.org");
        expect(["strong", "em", "s", "code"].map(tag => root.querySelector(tag)?.textContent)).toEqual(["one", "two", "three", "four"]);
        expect(root.querySelector("a,[href]")).toBeNull();
        expect(root.querySelector("[data-host]")?.getAttribute("data-host")).toBe("example.org");
        expect(textOf(w)).toBe("*one* _two_ ~three~ `four` [site](https://example.org/x) https://x.org");
    });

    test("lays a link's host out after its words in a line read from the right, as a message does", () => {
        const w = draw("אנא [sign in](https://evil.org) [היכנסו](https://evil.org)", null);

        expect([...editor(w).querySelectorAll(".chat-lnk")].map(link => link.getAttribute("dir"))).toEqual(["ltr", null]);
    });

    test("draws line kinds and typed numbers, a fence as no line of its own, and a mid-line block", () => {
        const w = draw("> q\n- a\n* b\n1. c\n007. d\n```js\n*literal*\n```\nrun ```cmd``` now", null);
        const root = editor(w);
        expect([...root.children].map(line => [line.getAttribute("data-line"), line.textContent])).toEqual([
            ["quote", "q"], ["bullet", "a"], ["bullet", "b"], ["ordered", "c"], ["ordered", "d"], ["code", "*literal*"], [null, "run cmd now"]
        ]);
        expect([...root.querySelectorAll("[data-number]")].map(el => el.getAttribute("data-number"))).toEqual(["1", "7"]);
        expect([...root.querySelectorAll(".chat-ed-block")].map(el => el.textContent)).toEqual(["cmd"]);
    });

    test("each line of words takes its direction from its first letters as it is typed, and code keeps its own", () => {
        const w = draw("שלום\nhello\n- مرحبا\n```\ncode\n```", null);
        expect([...editor(w).children].map(line => line.getAttribute("dir"))).toEqual(["auto", "auto", "auto", null]);
    });

    test("a chip keeps its own style and weight inside emphasis", () => {
        const w = draw("*_<@all>_*", [mentionAll]);
        expect(chips(w)).toHaveLength(1);
        expect(chips(w)[0].closest("strong,em")).toBeNull();
        expect(editor(w).textContent).toBe("@all");
    });

});


/** The keys a person presses for an edit, by the name a browser gives it. */
const editKeys: Readonly<Record<string, KeyboardEventInit & { key: string }>> = {
    deleteContentBackward: { key: "Backspace" },
    deleteContentForward: { key: "Delete" },
    deleteWordBackward: { key: "Backspace", ctrlKey: true },
    deleteWordForward: { key: "Delete", ctrlKey: true },
    insertLineBreak: { key: "Enter", shiftKey: true },
    insertParagraph: { key: "Enter" },
    historyUndo: { key: "z", ctrlKey: true },
    historyRedo: { key: "y", ctrlKey: true }
};

/** Makes an edit by its keys, or a format as a phone's own menu asks for one. */
function inputType(w: VueWrapper, kind: string): void {
    const keys = editKeys[kind];
    const event = keys ? new KeyboardEvent("keydown", { bubbles: true, cancelable: true, ...keys })
        : new InputEvent("beforeinput", { bubbles: true, cancelable: true, inputType: kind });
    editor(w).dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);
}

function typeKeys(w: VueWrapper, text: string): void {
    typeText(editor(w), text);
}

describe.each(["*", "_", "~"])("links inside %s and literal marks in a label", mark => {
    const style = (words: string): string => mark + words + mark;
    const link = (words: string): string => "[" + words + "](https://x.org)";

    test.each([
        [style("a " + link("b") + " c"), 3, style("a") + " ", null],
        [style("see " + link("Camp") + " now"), 8, style("see") + " ", style("see " + link("Camp"))],
        [link(style("ab")), 1, link(mark + "ab"), null],
        [link("a " + style("b")), 1, link("a " + mark + "b"), null],
        [style(link("ab")), 1, style(link("a")), null]
    ] as const)("Backspace from the end of %s, then undo", async (before, count, after, intermediate) => {
        const w = draw(before, null);
        for (let i = 0; i < count; i++) {
            await key(w, "Backspace", { repeat: i > 0 });
        }
        expect(textOf(w)).toBe(after);
        inputType(w, "historyUndo");
        // The hidden address separates edits inside the label from edits after the link.
        if (intermediate) {
            expect(textOf(w)).toBe(intermediate);
            inputType(w, "historyUndo");
        }
        expect(textOf(w)).toBe(before);
    });

    test.each([
        ["Delete", 8, mark + "ab"],
        ["Backspace", 6, "ab" + mark]
    ] as const)("%s takes the visible mark and leaves the digit and space beside the link", async (name, at, label) => {
        const w = draw("pay " + link(style("ab")) + "5 today", null);
        expect(editor(w).textContent).toBe("pay " + style("ab") + "5 today");
        selectRange(w, at);
        await key(w, name);
        expect(await sent(w)).toBe("pay " + link(label) + "5 today");
    });

    test("cutting one visible mark takes just that mark", () => {
        const w = draw(link(style("ab")), null);
        selectRange(w, 4, 5);
        const cut = clipboardEvent("cut");
        editor(w).dispatchEvent(cut);
        expect(cut.store["text/plain"]).toBe(link(mark));
        expect(textOf(w)).toBe(link(mark + "ab"));
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe(link(style("ab")));
    });

    test.each(["input.type", "input.type.compose"])("%s deletes the last visible mark from the end of the address", async userEvent => {
        const before = link(style("ab"));
        const w = draw(before, null);
        const el = editor(w);
        const view = EditorView.findFromDOM(el)!;
        if (userEvent.endsWith("compose")) {
            el.dispatchEvent(new CompositionEvent("compositionstart"));
        }
        const from = before.length - 1;
        view.dispatch({ changes: { from, to: before.length }, selection: { anchor: from }, userEvent });
        if (userEvent.endsWith("compose")) {
            el.dispatchEvent(new CompositionEvent("compositionend"));
            await new Promise(resolve => requestAnimationFrame(resolve));
        }
        expect(textOf(w)).toBe(link(mark + "ab"));
        expect(editor(w).textContent).toBe(mark + "ab");
    });

    describe.each([
        ["link inside", (words: string) => style(link(words))],
        ["literal label", (words: string) => link(style(words))]
    ] as const)("%s", (order, nested) => {
        test.each([
            ["deleteContentForward", "ab", "b"],
            ["deleteWordForward", "one two", " two"],
            ["deleteWordBackward", "one two", "one "]
        ])("%s from outside", (kind, words, left) => {
            const before = nested(words);
            const w = draw(before, null);
            selectRange(w, kind.endsWith("Backward") ? before.length : 0);
            inputType(w, kind);
            const back = kind.endsWith("Backward");
            const literal = mark === "_" && kind.startsWith("deleteWord") ? left : words;
            expect(textOf(w)).toBe(order === "link inside" ? nested(left)
                : link(back ? mark + literal : literal + mark));
            inputType(w, "historyUndo");
            expect(textOf(w)).toBe(before);
        });

        test.each(["backward", "forward"])("a keyboard's own %s deletion at the edge", direction => {
            const before = nested("ab");
            const w = draw(before, null);
            const view = EditorView.findFromDOM(editor(w))!;
            const backward = direction === "backward";
            const start = backward ? before.length : 0;
            selectRange(w, start);
            const from = backward ? start - 1 : start;
            view.dispatch({ changes: { from, to: from + 1 }, selection: { anchor: from }, userEvent: "input.type" });
            expect(textOf(w)).toBe(order === "link inside" ? nested(backward ? "a" : "b")
                : link(backward ? mark + "ab" : "ab" + mark));
            inputType(w, "historyUndo");
            expect(textOf(w)).toBe(before);
        });

        test.each(["Backspace", "Delete"])("holding %s empties the box", async name => {
            const w = draw(nested("abc"), null);
            if (name === "Delete") {
                selectRange(w, 0);
            }
            for (let i = 0; i < 5; i++) {
                await key(w, name, { repeat: i > 0 });
            }
            expect(textOf(w)).toBe("");
        });

        test("a cut across the opening balances only hidden markers", () => {
            const before = "go " + nested("ab") + " now";
            const w = draw(before, null);
            selectRange(w, 0, before.indexOf("b"));
            const cut = clipboardEvent("cut");
            editor(w).dispatchEvent(cut);
            expect(textOf(w)).toBe(order === "link inside" ? "b now" : "b" + mark + " now");
            expect(cut.store["text/plain"]).toBe("go " + (order === "link inside" ? nested("a") : link(mark + "a")));
            inputType(w, "historyUndo");
            expect(textOf(w)).toBe(before);
        });
    });
});

describe("Enter held down", () => {
    const release = (w: VueWrapper): unknown => editor(w).dispatchEvent(new KeyboardEvent("keyup", { key: "Enter", bubbles: true }));

    test("sends once, for the press, and again only for a new press", async () => {
        const w = draw("one", null);
        await key(w, "Enter");
        for (let i = 0; i < 5; i++) {
            expect((await key(w, "Enter", { repeat: true })).defaultPrevented).toBe(true);
        }
        expect(w.emitted("send")).toEqual([["one"]]);
        expect(textOf(w)).toBe("one");
        release(w);
        await key(w, "Enter");
        expect(w.emitted("send")).toHaveLength(2);
    });

    test("quick presses each send at once, whether or not the key was heard going up between them", () => {
        const w = draw("one", null);
        for (let i = 0; i < 4; i++) {
            editor(w).dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
            expect(w.emitted("send")).toHaveLength(i + 1);
            if (i % 2) {
                release(w);
            }
        }
    });

    test("one that went down somewhere else sends nothing here", async () => {
        const w = draw("one", null);
        await key(w, "Enter", { repeat: true });
        await key(w, "Enter", { repeat: true, ctrlKey: true });
        expect(w.emitted("send")).toBeUndefined();
    });

    // An iPad's keys are run a moment late, as keys the editor makes, which no longer say they repeat.
    test("is still held when the editor makes the key again", () => {
        const w = draw("one", null);
        const init = { key: "Enter", keyCode: 13, bubbles: true, cancelable: true };
        const held = new KeyboardEvent("keydown", { ...init, repeat: true });
        editor(w).addEventListener("keydown", event => event.stopImmediatePropagation(), { capture: true, once: true });
        editor(w).dispatchEvent(held);
        editor(w).dispatchEvent(Object.assign(new KeyboardEvent("keydown", init), { synthetic: true }));
        expect(w.emitted("send")).toBeUndefined();
    });

    test("with Shift goes on making lines", async () => {
        const w = draw("one", null);
        caretAtEnd(w);
        await key(w, "Enter", { shiftKey: true });
        await key(w, "Enter", { shiftKey: true, repeat: true });
        expect(textOf(w)).toBe("one\n\n");
    });
});

describe("plain text input actions", () => {
    test("a line break a keyboard with its own copy of the words asks for, as dictation does, is a line, and its Enter still sends", () => {
        const w = draw("one", null);
        caretAtEnd(w);
        Object.defineProperty(editor(w), "editContext", { value: new EventTarget() });
        const ask = (kind: string): unknown => editor(w).dispatchEvent(new InputEvent("beforeinput", { bubbles: true, cancelable: true, inputType: kind }));

        ask("insertLineBreak");
        expect(w.emitted("send")).toBeUndefined();
        expect(textOf(w)).toBe("one\n");
        ask("insertParagraph");
        expect(w.emitted("send")).toHaveLength(1);
    });

    test.each([
        ["deleteContentBackward", "*x*", 2, ""],
        ["deleteContentForward", "_ab_", 1, "_b_"],
        ["deleteWordBackward", "*Sun day*", 8, "*Sun* "],
        ["deleteWordForward", "one two", 4, "one "]
    ] as const)("%s edits the wire", (kind, before, at, after) => {
        const w = draw(before, null);
        selectRange(w, at);
        inputType(w, kind);
        expect(textOf(w)).toBe(after);
    });

    test("bold stays drawn while typing a phrase. Stepping out leaves only the words bold", async () => {
        const w = draw("", null);
        caretAtEnd(w);
        await key(w, "b", { ctrlKey: true });
        for (const letter of "Sunday night".split("")) {
            typeKeys(w, letter);
            expect(editor(w).textContent).not.toContain("*");
            expect(editor(w).querySelector("strong")?.textContent).toContain(letter);
            if (letter === " ") {
                expect(textOf(w)).toBe("*Sunday* ");
                expect(w.emitted("update:text")?.slice(-1)).toEqual([["*Sunday* "]]);
            }
        }
        await key(w, "b", { ctrlKey: true });
        typeKeys(w, " at 7");
        expect(editor(w).querySelector("strong")?.textContent).toBe("Sunday night");
        expect(textOf(w)).toBe("*Sunday night* at 7");
    });

    test("the phone's bold command opens a run, underline is refused and Enter drops an empty pair", () => {
        const w = draw("see ", null);
        caretAtEnd(w);
        inputType(w, "formatBold");
        expect(editor(w).textContent).toBe("see ");
        inputType(w, "formatUnderline");
        inputType(w, "insertParagraph");
        expect(w.emitted("send")).toEqual([["see "]]);
    });

    test("a tool at the middle of a run takes the mark off, leaving the caret on the words", () => {
        const w = draw("*Sunday*", null);
        selectRange(w, 4);
        inputType(w, "formatBold");
        expect(textOf(w)).toBe("Sunday");
        expect(caretOf(editor(w))).toBe(3);
    });

    test("a closing mark typed by hand leaves the caret outside", () => {
        const w = draw("", null);
        typeKeys(w, "*yes* ");
        expect(textOf(w)).toBe("*yes* ");
        expect(editor(w).textContent).toBe("yes ");
    });

    test("Shift and Enter continues a list, leaves an empty item, opens and leaves code", async () => {
        const w = draw("7. one", null);
        caretAtEnd(w);
        await key(w, "Enter", { shiftKey: true });
        expect(textOf(w)).toBe("7. one\n8. ");
        inputType(w, "insertLineBreak");
        expect(textOf(w)).toBe("7. one\n");
        typeKeys(w, "```");
        inputType(w, "insertLineBreak");
        typeKeys(w, "x");
        inputType(w, "insertLineBreak");
        inputType(w, "insertLineBreak");
        expect(textOf(w)).toBe("7. one\n```\nx\n```\n");
    });

    test("a partial copy carries the run, cutting across an edge takes its other marker", () => {
        const w = draw("a *Sunday* night", null);
        selectRange(w, 4, 7);
        const copy = clipboardEvent("copy");
        editor(w).dispatchEvent(copy);
        expect(copy.store["text/plain"]).toBe("*und*");
        selectRange(w, 6, 12);
        const cut = clipboardEvent("cut");
        editor(w).dispatchEvent(cut);
        expect(cut.store["text/plain"]).toBe("*day* n");
        expect(textOf(w)).toBe("a Sunight");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("a *Sunday* night");
    });

    test("undo and redo group typing and clear on every host load, conversation and send", async () => {
        const w = draw("a", null);
        caretAtEnd(w);
        typeKeys(w, "bc");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("a");
        inputType(w, "historyRedo");
        expect(textOf(w)).toBe("abc");
        box(w).setText("loaded");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("loaded");
        typeKeys(w, "!");
        await w.setProps({ conversationKey: "next" });
        const next = textOf(w);
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe(next);
        typeKeys(w, "x");
        inputType(w, "insertParagraph");
        expect(w.emitted("send")?.slice(-1)).toEqual([[textOf(w)]]);
        box(w).setText("");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("");
    });
});


describe("undo", () => {
    test("takes typing back as one step, each format as its own, with the selection each had", async () => {
        const w = draw("", null);
        typeKeys(w, "Sun");
        selectRange(w, 0, 3);
        inputType(w, "formatBold");
        selectRange(w, "*Sun*".length);
        typeKeys(w, " day");
        expect(textOf(w)).toBe("*Sun* day");

        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("*Sun*");
        inputType(w, "historyUndo");
        expect([textOf(w), selectedText(editor(w))]).toEqual(["Sun", "Sun"]);
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("");

        inputType(w, "historyRedo");
        inputType(w, "historyRedo");
        inputType(w, "historyRedo");
        expect(textOf(w)).toBe("*Sun* day");
    });

    test("brings an open format back open, so what is typed next is in it", async () => {
        const w = draw("go ", null);
        caretAtEnd(w);
        await press(w, ctrl("KeyB", "b"));
        await press(w, ctrl("KeyZ", "z"));
        await press(w, ctrl("KeyZ", "z", { shiftKey: true }));
        typeKeys(w, "hi");
        expect(await sent(w)).toBe("go *hi*");
    });

    test("takes a paste and a chip back one at a time, and new typing drops what could be redone", () => {
        const w = draw("hi ", null);
        (w.vm as unknown as { insertMention(token: string, name: string): void }).insertMention("<@all>", "@all");
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "pasted" }));
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("hi <@all> ");
        typeKeys(w, "!");
        inputType(w, "historyRedo");
        expect(textOf(w)).toBe("hi <@all> !");
        inputType(w, "historyUndo");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("hi ");
    });

    test("a move of the caret parts two stretches of typing without a step of its own", () => {
        const w = draw("draft", null);
        typeKeys(w, "s");
        selectRange(w, 0);
        typeKeys(w, "2");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("drafts");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("draft");
    });
});

describe("formats at the caret", () => {
    test("reports the line and marks, and the entire labelled link in wire offsets", () => {
        const link = "[site](https://x.org)";
        const w = draw(`7. *${link}* https://x.org`, null);
        selectRange(w, 6);
        const last = (): unknown[] | undefined => w.emitted("formats")?.slice(-1)[0];
        expect(last()?.[0]).toEqual(expect.arrayContaining(["bold", "numbered"]));
        expect(last()?.[1]).toEqual({ from: 4, to: 4 + link.length, url: "https://x.org" });
        selectRange(w, textOf(w).length - 2);
        expect(last()).toEqual([["numbered"], null]);
    });

    test("a link edit uses the row's offset while focus is away, each change is one undo step", () => {
        const w = draw("a [site](https://x.org) end", null);
        window.getSelection()!.removeAllRanges();
        box(w).setLink(2, "https://y.org/path");
        expect(textOf(w)).toBe("a [site](https://y.org/path) end");
        expect(editor(w).querySelector("[data-host]")?.getAttribute("data-host")).toBe("y.org");
        box(w).setLink(2, null);
        expect(textOf(w)).toBe("a site end");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("a [site](https://y.org/path) end");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("a [site](https://x.org) end");
    });

    test("only complete, parseable web links can replace an address", () => {
        const text = "[site](https://x.org)";
        const w = draw(text, null);
        for (const url of ["javascript:bad", "ftp://x.org", "https://x.org) *hide*", "https://"]) {
            box(w).setLink(0, url);
            expect(textOf(w)).toBe(text);
        }
        box(w).setLink(3, null);
        expect(textOf(w)).toBe(text);
    });

    test("pasting an address over words links them, then replaces just the address inside", () => {
        const w = draw("see here!", null);
        selectRange(w, 4, 8);
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "https://x.org" }));
        expect(textOf(w)).toBe("see [here](https://x.org)!");
        selectRange(w, 7);
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "http://y.org" }));
        expect(textOf(w)).toBe("see [here](http://y.org)!");
        expect(editor(w).textContent).toBe("see here!");
    });

    test("typed and pasted template tags and markup remain inert text", () => {
        const w = draw("", null);
        const text = "{{ Person.Name }} <img onerror=bad>";
        typeKeys(w, text);
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": text, "text/html": "<b>bad</b>" }));
        expect(textOf(w)).toBe(text + text);
        expect(editor(w).querySelector("img,b,script")).toBeNull();
    });

    test("the editor has no markup, HTML parser or rich editing command path", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/ui/chipEditor.partial.obs"), "utf8");
        expect(source).not.toMatch(/innerHTML|outerHTML|insertAdjacentHTML|execCommand|v-html|DOMParser|createContextualFragment/);
    });
});


describe("typing a catalog code", () => {
    function withCatalog(text = ""): VueWrapper {
        wrapper = mount(ChipEditor, {
            props: { text },
            attachTo: document.body,
            global: { provide: providedSession({ emoji: [
                { code: "wave", label: "Wave", emoji: "👋", image_url: null },
                { code: "church", label: "Church", emoji: null, image_url: "https://example.org/church.png" }
            ] }) }
        });
        return wrapper;
    }

    test("the closing colon inserts the picker character. Undo restores the code", () => {
        const w = withCatalog();
        typeKeys(w, "hi :wave");
        expect(textOf(w)).toBe("hi :wave");
        typeKeys(w, ":");
        expect(textOf(w)).toBe("hi 👋");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("hi :wave:");
        inputType(w, "historyRedo");
        expect(textOf(w)).toBe("hi 👋");
    });

    test("image codes and pasted codes stay as entered", () => {
        const w = withCatalog();
        typeKeys(w, ":church: ");
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": ":wave:" }));
        expect(textOf(w)).toBe(":church: :wave:");
    });

    test.each([["`x`", 2], ["```\nx\n```", 5]])("no swap inside %s", (text, at) => {
        const w = withCatalog(text);
        selectRange(w, at);
        typeKeys(w, ":wave:");
        expect(textOf(w)).toBe(text.slice(0, at) + ":wave:" + text.slice(at));
    });
});


describe("format boundaries", () => {
    test("the overflow piece is plain but keeps its typed wire spelling", () => {
        const text = "*a* ".repeat(300);
        const w = draw(text, null);
        expect(editor(w).querySelectorAll("strong")).toHaveLength(250);
        expect(textOf(w)).toBe(text);
        expect(editor(w).textContent).toBe("a ".repeat(300));
    });

    test("an empty run opened before existing words closes where it began", () => {
        const w = draw("one  two", null);
        selectRange(w, 4);
        inputType(w, "formatBold");
        inputType(w, "formatBold");
        typeKeys(w, "and");
        expect(textOf(w)).toBe("one and two");
    });

    test("a letter inserted in an existing run does not make the tool jump to its end", () => {
        const w = draw("*Snday*", null);
        selectRange(w, 2);
        typeKeys(w, "u");
        inputType(w, "formatBold");
        expect(textOf(w)).toBe("Sunday");
        expect(caretOf(editor(w))).toBe(2);
    });

    test("a move away leaves a space outside the mark and preserves the new caret", () => {
        const w = draw("see *one* here", null);
        selectRange(w, 8);
        typeKeys(w, " ");
        selectRange(w, 1);
        expect(textOf(w)).toBe("see *one*  here");
        expect(editor(w).querySelector("strong")?.textContent).toBe("one");
        expect(caretOf(editor(w))).toBe(1);
    });

    test("a typed replacement across a mark takes the paired marker too", () => {
        const w = draw("see *one* here", null);
        selectRange(w, 6, 10);
        typeKeys(w, "X");
        expect(textOf(w)).toBe("see oXhere");
    });

    test("an edit beside a chip does not announce a second mention or replace the chip", () => {
        const w = draw("<@all> ", [mentionAll]);
        const chip = chips(w)[0];
        caretAtEnd(w);
        typeKeys(w, "here");
        expect(chips(w)[0]).toBe(chip);
        expect(w.emitted("mention")).toHaveLength(1);
    });
});


describe("the caret at the end of a run", () => {
    test("the shortcut at the end steps out without stripping the mark", () => {
        const w = draw("*yes* later", null);
        selectRange(w, 4);
        inputType(w, "formatBold");
        typeKeys(w, "!");
        expect(textOf(w)).toBe("*yes*! later");
    });

    test("the closing star stays behind the caret even after selectionchange", () => {
        const w = draw("", null);
        typeKeys(w, "*yes*");
        typeKeys(w, "x");
        expect(textOf(w)).toBe("*yes*x");
        expect(editor(w).textContent).toBe("*yes*x");
    });

    test("a selection reaching the end is still a selection when the tool takes the mark off", () => {
        const w = draw("", null);
        inputType(w, "formatBold");
        typeKeys(w, "yes");
        selectRange(w, 1, 4);
        inputType(w, "formatBold");
        expect(textOf(w)).toBe("yes");
        expect(selectedText(editor(w))).toBe("yes");
    });
});

describe("unchanged content survives a redraw", () => {
    test("the next room's own chips survive the first keystroke", async () => {
        const w = draw("<@all>", [mentionAll]);
        await w.setProps({ conversationKey: "next", text: "<@" + anna + ">", pieces: [mentionAnna] });
        caretAtEnd(w);
        typeKeys(w, "!");
        expect(chips(w)).toHaveLength(1);
        expect(chips(w)[0].textContent).toContain("Anna Reyes");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("<@" + anna + ">");
        inputType(w, "historyUndo");
        expect(textOf(w)).toBe("<@" + anna + ">");
    });
});

test("a mention can start just after the space in a line prefix", () => {
    const w = draw("> first\n- ", null);
    caretAtEnd(w);
    typeKeys(w, "@an");
    expect(w.emitted("mentionQuery")?.slice(-1)).toEqual([["an"]]);
});

test("loading new text clears the previous room's link and active formats even without a selection", () => {
    const w = draw("*[plan](https://example.org)*", null);
    selectRange(w, 3);
    window.getSelection()!.removeAllRanges();
    box(w).setText("");
    expect(w.emitted("formats")?.slice(-1)).toEqual([[[], null]]);
});

describe("editing at a parsed boundary", () => {
    afterEach(() => wrapper?.unmount());

    test("typing after a loaded one-line code block leaves the new words outside", async () => {
        const w = draw("run ```npm ci```", null);
        typeKeys(w, " then restart");
        expect(editor(w).querySelector(".chat-ed-block")?.textContent).toBe("npm ci");
        expect(await sent(w)).toBe("run ```npm ci``` then restart");
    });

    test("the first bold word can be a mention and picking it replaces just the query", async () => {
        const w = draw("hi ", null);
        inputType(w, "formatBold");
        typeKeys(w, "@De");
        expect(w.emitted("mentionQuery")?.slice(-3)).toEqual([[""], ["D"], ["De"]]);
        (w.vm as unknown as { insertMention(token: string, name: string): void }).insertMention("<@" + lee + ">", "Lee");
        expect(await sent(w)).toBe("hi *<@" + lee + ">* ");
    });

    test.each(["word", "<@all>", "literal*", "[site](https://x.org)"])("no mention starts against %s", before => {
        const w = draw(before, [mentionAll]);
        typeKeys(w, "@De");
        expect(w.emitted("mentionQuery")?.slice(-1)).toEqual([[null]]);
    });

    test("a selection sees nested marks but stops at visible text on either side", () => {
        const w = draw("a *_both_* b", null);
        selectRange(w, 2, 10);
        expect(w.emitted("formats")?.slice(-1)[0][0]).toEqual(expect.arrayContaining(["bold", "italic"]));
        selectRange(w, 10, 0);
        expect(w.emitted("formats")?.slice(-1)).toEqual([[[], null]]);
    });

    test.each([[6, 13], [14, 7], [6, 14]])("the selected bold word lights Bold from %i to %i", (anchor, head) => {
        const w = draw("alpha *middle* omega", null);
        selectRange(w, anchor, head);
        expect(w.emitted("formats")?.slice(-1)).toEqual([[["bold"], null]]);
        inputType(w, "formatBold");
        expect(textOf(w)).toBe("alpha middle omega");
    });

    test.each(["ArrowRight", "End", "select", "select.pointer", "paste"])("prose after a final block stays on its own line via %s", async route => {
        const block = "```\none\ntwo\n```";
        const w = draw(block, null);
        selectRange(w, block.length - 4);
        if (route.startsWith("select")) {
            EditorView.findFromDOM(editor(w))!.dispatch({ selection: { anchor: block.length }, userEvent: route });
        }
        else {
            await key(w, route === "ArrowRight" ? route : "End", { ctrlKey: route !== "ArrowRight" });
        }
        expect(textOf(w)).toBe(block);
        if (route === "paste") {
            editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "after" }));
        }
        else {
            typeKeys(w, "after");
        }
        expect(editor(w).querySelectorAll("[data-line=code]")).toHaveLength(2);
        expect(await sent(w)).toBe(block + "\nafter");
    });

    test.each([
        ["Backspace", "next", "```\nrun(\n```\nnext"],
        ["Delete", "\n```\nnext", "```\nrun()\n```\next"]
    ])("%s at the edge of a block goes over it, and the next press deletes what is there", async (name, rest, twice) => {
        const text = "```\nrun()\n```\nnext";
        const w = draw(text, null);
        selectRange(w, text.length - rest.length);
        await key(w, name);
        expect(textOf(w)).toBe(text);
        expect(editor(w).querySelector("[data-line=code]")?.textContent).toBe("run()");
        await key(w, name);
        expect(textOf(w)).toBe(twice);
    });

    test("Bold over everything marks the words around a block and leaves the block, on and off", () => {
        const text = "before\n```\nrun()\n```\nnext";
        const w = draw(text, null);
        selectRange(w, 0, text.length);
        inputType(w, "formatBold");
        expect(textOf(w)).toBe("*before*\n```\nrun()\n```\n*next*");
        expect(editor(w).querySelector("[data-line=code]")?.textContent).toBe("run()");
        expect(Array.from(editor(w).querySelectorAll("strong"), each => each.textContent)).toEqual(["before", "next"]);
        inputType(w, "formatBold");
        expect(textOf(w)).toBe(text);
    });

    test.each([["formatBold", "*"], ["formatItalic", "_"]])("%s after a closing fence starts on a plain line", async (format, marker) => {
        const block = "```\ncode\n```";
        const w = draw(block, null);
        caretAtEnd(w);
        inputType(w, format);
        typeKeys(w, "hi");
        expect(await sent(w)).toBe(block + "\n" + marker + "hi" + marker);
        expect(editor(w).querySelector("[data-line=code]")?.textContent).toBe("code");
    });

    test("the last code character and an explicit break outside the fence keep their own sides", async () => {
        const w = draw("```\n\n```", null);
        selectRange(w, 4);
        typeKeys(w, "code");
        caretAtEnd(w);
        inputType(w, "insertLineBreak");
        typeKeys(w, "after");
        expect(await sent(w)).toBe("```\ncode\n```\nafter");
    });

    test.each([
        ["Title", "insertLineBreak", "body", "*Title*\n*body*"],
        ["Sunday ", "deleteContentBackward", "s at", "*Sundays at*"],
        ["Sunday n", "deleteContentBackward", "morning", "*Sunday morning*"]
    ])("keeps the open run across %s and %s", async (first, action, rest, expected) => {
        const w = draw("", null);
        caretAtEnd(w);
        inputType(w, "formatBold");
        typeKeys(w, first);
        inputType(w, action);
        typeKeys(w, rest);
        expect(await sent(w)).toBe(expected);
    });

    test("a picked mention leaves the space outside bold on send", async () => {
        const w = draw("", null);
        caretAtEnd(w);
        inputType(w, "formatBold");
        typeKeys(w, "hi @le");
        (w.vm as unknown as { insertMention(token: string, name: string): void }).insertMention("<@" + lee + ">", "Lee");
        expect(await sent(w)).toBe("*hi <@" + lee + ">* ");
    });

    test.each([
        ["*abcd*", 3, "\n", "*ab*\n*cd*"],
        ["\x60abcd\x60", 3, "\n", "\x60ab\x60\n\x60cd\x60"],
        ["[abcd](https://x.org)", 3, "\n", "[ab](https://x.org)\n[cd](https://x.org)"],
        ["*abcd*", 3, "1\n2\n3", "*ab1*\n*2*\n*3cd*"]
    ] as const)("splits %s on each inserted line", async (text, at, paste, expected) => {
        const w = draw(text, null);
        selectRange(w, at);
        if (paste === "\n") {
            inputType(w, "insertLineBreak");
        }
        else {
            editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": paste }));
        }
        expect(await sent(w)).toBe(expected);
    });

    test.each(["paste", "load"])("clean offsets on %s before changing bold or a link", async how => {
        const text = "Notes\u200b *bold* end [site](https://x.org)";
        const w = draw(how === "load" ? text : "", null);
        if (how === "paste") {
            caretAtEnd(w);
            editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": text }));
        }
        selectRange(w, 8);
        inputType(w, "formatBold");
        selectRange(w, 17);
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "https://y.org" }));
        expect(await sent(w)).toBe("Notes bold end [site](https://y.org)");
    });

    test.each(["https://y.org and come early", "https://y.org\n", "https://en.wikipedia.org/wiki/Foo_(bar)"])("keeps a refused paste of %s", async text => {
        const w = draw("[site](https://x.org)", null);
        selectRange(w, 3);
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": text }));
        expect(await sent(w)).toBe(text.endsWith("\n") ? "[sihttps://y.org](https://x.org)\n[te](https://x.org)" : "[si" + text + "te](https://x.org)");
    });

    test.each([
        ["https://old.org", 0, 15, "https://new.org/page"],
        ["go *Sunday* now", 0, 15, "[go Sunday now](https://new.org/page)"],
        ["go *red hot* now", 4, 7, "go *[red](https://new.org/page) hot* now"]
    ])("an address over %s replaces an address or links just the words", async (text, from, to, expected) => {
        const w = draw(text, null);
        selectRange(w, from, to);
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "https://new.org/page" }));
        expect(await sent(w)).toBe(expected);
    });

    test.each([
        ["*one*\n*two*", 1, 10, "one\ntwo"],
        ["go *Sunday* now", 4, 12, "go Sunday now"],
        ["*one two* three", 1, 15, "*one two three*"],
        ["[plan](https://x.org)", 1, 5, "*[plan](https://x.org)*"]
    ] as const)("toggles the drawn words in %s", async (text, start, end, expected) => {
        const w = draw(text, null);
        selectRange(w, start, end);
        inputType(w, "formatBold");
        expect(await sent(w)).toBe(expected);
        if (expected === "one\ntwo") {
            inputType(w, "formatBold");
            expect(await sent(w)).toBe(text);
        }
    });

    test.each([
        ["deleteContentForward", "*go*! now", 3, "*go* now"],
        ["deleteContentBackward", "go (*now*", 5, "go *now*"],
        ["deleteContentBackward", "go !*now*", 5, "go !now*"]
    ] as const)("%s skips hidden stops in %s", async (action, text, at, expected) => {
        const w = draw(text, null);
        selectRange(w, at);
        inputType(w, action);
        expect(await sent(w)).toBe(expected);
    });

    test("typing at the end of a link is outside its words", async () => {
        const w = draw("[Camp](https://x.org)", null);
        selectRange(w, 5);
        typeKeys(w, " see you");
        expect(await sent(w)).toBe("[Camp](https://x.org) see you");
    });

    test("two empty tools nest and reentering a mark joins the words", async () => {
        const w = draw("", null);
        caretAtEnd(w);
        inputType(w, "formatBold");
        inputType(w, "formatItalic");
        typeKeys(w, "both");
        expect(await sent(w)).toBe("*_both_*");
        box(w).setText("");
        inputType(w, "formatBold");
        typeKeys(w, "hi");
        inputType(w, "formatBold");
        inputType(w, "formatBold");
        typeKeys(w, "yo");
        expect(await sent(w)).toBe("*hiyo*");
    });

    test.each([
        ["a selection round a chip", "*a red <@all> car z*", [mentionAll], 3, 17, "*a X z*"],
        ["text that only looks like one", "*abc <@all> def*", null, 7, 7, "*abc <@Xall> def*"]
    ])("a mention is one piece only as a chip: %s", async (_what, text, pieces, from, to, expected) => {
        const w = draw(text, pieces);
        selectRange(w, from, to);
        typeKeys(w, "X");
        expect(await sent(w)).toBe(expected);
    });

    test("a disabled box cannot cut out selected words", async () => {
        const w = draw("*word*", null);
        await w.setProps({ isDisabled: true });
        selectRange(w, 1, 5);
        editor(w).dispatchEvent(clipboardEvent("cut"));
        expect(textOf(w)).toBe("*word*");
    });
});

test("editing an address label drops the old destination only on the edited link", () => {
    const loaded = "[https://a.org](https://b.org) ";
    const w = draw(loaded + "[https://x.org](https://x.org)", null);
    selectRange(w, loaded.length + 9, loaded.length + 10);
    typeKeys(w, "y");
    expect(textOf(w)).toBe(loaded + "https://y.org");
    typeKeys(w, "z");
    expect(textOf(w)).toBe(loaded + "https://yz.org");
});

test("pasting a complete address and newline over a label keeps the address and line break", () => {
    const w = draw("see [site](https://x.org) now", null);
    selectRange(w, 5, 9);
    editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "https://y.org\n" }));
    expect(textOf(w)).toBe("see https://y.org\n now");
});

test("the link row cannot send an address to another path", () => {
    const w = draw("[https://x.org/a](https://x.org/a)", null);
    box(w).setLink(0, "https://x.org/b");
    expect(textOf(w)).toBe("https://x.org/a");
    inputType(w, "historyUndo");
    expect(textOf(w)).toBe("[https://x.org/a](https://x.org/a)");
});

test("typed link syntax cannot point a web address at another site", () => {
    const w = draw("", null);
    caretAtEnd(w);
    typeKeys(w, "[https://good.example](https://evil.example/login) end");
    expect(textOf(w)).toBe("https://good.example end");
});

test.each([
    ["hi ", "hi"],
    ["hi\n", "hi"]
])("backspacing out of empty bold after %j leaves no markers", (start, expected) => {
    const w = draw(start, null);
    caretAtEnd(w);
    inputType(w, "formatBold");
    inputType(w, "deleteContentBackward");
    expect(textOf(w)).toBe(expected);
    typeKeys(w, "x");
    expect(textOf(w)).toBe(expected + "x");
});

test("a menu deletion of the line break between bold lines sends one bold run", async () => {
    const w = draw("*ab*\n*cd*", null);
    selectRange(w, 6);
    const view = EditorView.findFromDOM(editor(w))!;
    view.dispatch({ changes: { from: 4, to: 5 }, selection: { anchor: 4 }, userEvent: "delete.backward" });
    expect(await sent(w)).toBe("*abcd*");
});

test("tells the page of every change a person makes, as a plain field does, and of none the host makes", async () => {
    const w = draw("", null);
    const told = jest.fn();
    document.body.addEventListener("input", told);
    const box = w.vm as unknown as { insertText: (text: string) => void, insertMention: (token: string, name: string) => void };
    const ways: [string, () => unknown][] = [
        ["typing", () => typeText(editor(w), "a")],
        ["a paste", () => editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": " word" }))],
        ["a new line", () => key(w, "Enter", { shiftKey: true })],
        ["an emoji", () => box.insertText("\u{1F44D}")],
        ["a mention", () => box.insertMention(`<@${lee}>`, "Lee Leader")],
        ["an undo", () => undo(EditorView.findFromDOM(editor(w))!)],
        ["a cut", () => {
            selectRange(w, 0, 1);
            editor(w).dispatchEvent(clipboardEvent("cut"));
        }]
    ];
    const heard = ways.map(([way, make]) => {
        told.mockClear();
        make();
        return [way, told.mock.calls.length > 0];
    });

    told.mockClear();
    selectRange(w, 0);
    await w.setProps({ text: "a draft" });
    document.body.removeEventListener("input", told);

    expect(heard).toEqual(ways.map(([way]) => [way, true]));
    expect(told).not.toHaveBeenCalled();
});

describe("a query for an emoji", () => {
    afterEach(() => wrapper?.unmount());

    const last = (w: VueWrapper): unknown => w.emitted("emojiQuery")?.slice(-1)[0][0];

    test("starts at a colon and two of a code's characters, and the choice takes its place", async () => {
        const w = draw("nice ", null);
        typeKeys(w, ":s");
        expect(last(w)).toBeNull();
        typeKeys(w, "mi");
        expect(last(w)).toBe("smi");

        (w.vm as unknown as { insertEmoji(text: string): void }).insertEmoji("😄");
        expect(await sent(w)).toBe("nice 😄 ");
    });

    test.each(["at 10:30", "word:smile", ":)", ":D", ": smile", "https://x"])("is not %s", words => {
        const w = draw("", null);
        typeKeys(w, words);
        expect(last(w)).toBeNull();
    });
});
