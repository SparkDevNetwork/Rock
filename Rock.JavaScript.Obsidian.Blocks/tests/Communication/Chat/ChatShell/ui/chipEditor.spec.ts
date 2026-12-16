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
// the token, so a chip pasted elsewhere in chat is the same mention; paste is plain text only.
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
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import ChipEditor from "../../../../../src/Communication/Chat/ChatShell/ui/chipEditor.partial.obs";
import { providedSession } from "../sessionShapes";
import { ruleOf, styleOf } from "./partStyle";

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

/** Puts the caret at a point in the editor, as a click there would. */
function caretAt(set: (range: Range) => void): void {
    const range = document.createRange();
    set(range);
    range.collapse(true);
    const selection = window.getSelection()!;
    selection.removeAllRanges();
    selection.addRange(range);
}

/** Puts the caret at the editor's end. */
function caretAtEnd(w: VueWrapper): void {
    const range = document.createRange();
    range.selectNodeContents(editor(w));
    range.collapse(false);
    const selection = window.getSelection()!;
    selection.removeAllRanges();
    selection.addRange(range);
}

/** Selects from one point to another. */
function select(set: (range: Range) => void): void {
    const range = document.createRange();
    set(range);
    const selection = window.getSelection()!;
    selection.removeAllRanges();
    selection.addRange(range);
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

        expect(chips(w)[0].getAttribute("contenteditable")).toBe("false");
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
    /** Types at the live caret, as a keystroke would. */
    function typeAtCaret(text: string): void {
        window.getSelection()!.getRangeAt(0).insertNode(document.createTextNode(text));
    }

    test("into an empty box leaves the caret at the end", async () => {
        const w = draw("", null);
        editor(w).focus();
        caretAtEnd(w);

        await w.setProps({ text: "handed back" });
        typeAtCaret("!");

        expect(await sent(w)).toBe("handed back!");
    });

    test("after what the person has started typing leaves the caret where it was", async () => {
        const w = draw("", null);
        editor(w).focus();
        await w.setProps({ text: "next" });
        caretAtEnd(w);

        await w.setProps({ text: "next\n\nhanded back" });
        typeAtCaret("!");

        expect(await sent(w)).toBe("next!\n\nhanded back");
    });
});

describe("a chip is deleted whole", () => {
    test("Backspace right after a chip removes the chip and its token, and nothing else", async () => {
        const w = draw(`Hi <@${lee}> there`, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: " there" }]);
        expect(chips(w)).toHaveLength(1);
        const [chip] = chips(w);
        caretAt(range => range.setStartAfter(chip));

        const event = await key(w, "Backspace");

        expect(event.defaultPrevented).toBe(true);
        expect(chips(w)).toHaveLength(0);
        expect(await sent(w)).toBe("Hi  there");
    });

    test("Delete right before a chip removes it whole too", async () => {
        const w = draw(`Hi <@${lee}> there`, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: " there" }]);
        expect(chips(w)).toHaveLength(1);
        const [chip] = chips(w);
        caretAt(range => range.setStartBefore(chip));

        await key(w, "Delete");

        expect(chips(w)).toHaveLength(0);
        expect(await sent(w)).toBe("Hi  there");
    });
});

describe("copy and paste", () => {
    test("copying a selection with a chip writes the token, so pasting it sends the same mention", async () => {
        const w = draw(`Hi <@${lee}> there`, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: " there" }]);
        expect(chips(w)).toHaveLength(1);
        const [chip] = chips(w);
        select(range => {
            range.setStart(editor(w), 0);
            range.setEndAfter(chip);
        });

        const event = clipboardEvent("copy");
        editor(w).dispatchEvent(event);

        expect(event.defaultPrevented).toBe(true);
        expect(event.store["text/plain"]).toBe(`Hi <@${lee}>`);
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
});

// A box locked while its words are being saved keeps the focus it had, and its keys with it.
describe("a box locked while it has focus", () => {
    const body = `Hi <@${lee}> there`;

    async function locked(): Promise<VueWrapper> {
        const w = draw(body, [{ type: "text", text: "Hi " }, mentionLee, { type: "text", text: " there" }]);
        editor(w).focus();
        caretAt(range => range.setStartAfter(chips(w)[0]));
        await w.setProps({ isDisabled: true });
        return w;
    }

    test.each<[string, (w: VueWrapper) => unknown]>([
        ["a paste", w => editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": "more" }))],
        ["a new line", w => key(w, "Enter", { shiftKey: true })],
        ["a chip's Backspace", w => key(w, "Backspace")],
        ["a cut", w => {
            select(range => range.selectNodeContents(editor(w)));
            editor(w).dispatchEvent(clipboardEvent("cut"));
        }],
        ["the last input of an input method", w => {
            editor(w).append("late");
            editor(w).dispatchEvent(new InputEvent("input", { bubbles: true, isComposing: true }));
        }]
    ])("keeps its words and its chips through %s, and tells the host of no change", async (_name, act) => {
        const w = await locked();

        await act(w);
        await nextTick();

        expect(await sent(w)).toBe(body);
        expect(chips(w)).toHaveLength(1);
        expect(w.emitted("update:text")).toBeUndefined();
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

describe("pasting a copied chip", () => {
    test("draws a token the editor has a chip for as that chip again, never as the raw token", async () => {
        const w = draw(`Hi <@${lee}>`, [{ type: "text", text: "Hi " }, mentionLee]);
        const [chip] = chips(w);
        select(range => range.selectNode(chip));
        const copy = clipboardEvent("copy");
        editor(w).dispatchEvent(copy);

        caretAtEnd(w);
        editor(w).dispatchEvent(clipboardEvent("paste", { "text/plain": ` and ${copy.store["text/plain"]}` }));
        await nextTick();

        expect(chips(w)).toHaveLength(2);
        expect(chips(w)[1].textContent).toContain("Lee Leader");
        expect(editor(w).textContent).not.toContain("<@");
        expect(await sent(w)).toBe(`Hi <@${lee}> and <@${lee}>`);
    });

    test("names a pasted token from the picker's people, and leaves one it cannot name as text", async () => {
        const stranger = "a0000099-0000-4000-8000-000000000000";
        wrapper = mount(ChipEditor, { props: { text: "", pieces: null, people: [{ person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes" }] }, attachTo: document.body });
        caretAtEnd(wrapper);

        editor(wrapper).dispatchEvent(clipboardEvent("paste", { "text/plain": `<@${anna}> meet <@${stranger}>` }));
        await nextTick();

        expect(chips(wrapper)).toHaveLength(1);
        expect(chips(wrapper)[0].textContent).toContain("Anna Reyes");
        expect(editor(wrapper).textContent).toContain(`<@${stranger}>`);
        expect(await sent(wrapper)).toBe(`<@${anna}> meet <@${stranger}>`);
    });
});

describe("the keys", () => {
    test("Enter sends the wire text and does not add a line", async () => {
        const w = draw(`Hi <@${lee}>`, [{ type: "text", text: "Hi " }, mentionLee]);

        const event = await key(w, "Enter");

        expect(event.defaultPrevented).toBe(true);
        expect(w.emitted("send")).toEqual([[`Hi <@${lee}>`]]);
    });

    test("Shift and Enter adds a new line where the caret is, and sends nothing", async () => {
        const w = draw("ab", null);
        const text = editor(w).firstChild as Text;
        caretAt(range => range.setStart(text, 1));

        await key(w, "Enter", { shiftKey: true });

        expect(w.emitted("send")).toBeUndefined();
        expect(await sent(w)).toBe("a\nb");
    });

    test("Enter while an input method is composing does not send", async () => {
        const w = draw("ab", null);

        await key(w, "Enter", { isComposing: true });

        expect(w.emitted("send")).toBeUndefined();
        expect(await sent(w)).toBe("ab");
    });
});

// A phone's keyboard fits the box: its Enter key reads Send, as Enter sends; a sentence starts
// with a capital; and the text is the 16px title size, below which iOS zooms the page into a
// field it focuses. The composer and edit in place share this box, so both get it.
describe("the phone's keyboard", () => {
    test("is told Enter sends and a sentence starts with a capital", () => {
        const box = editor(draw("", null));

        expect(box.getAttribute("enterkeyhint")).toBe("send");
        expect(box.getAttribute("autocapitalize")).toBe("sentences");
    });

    test("draws the text at the 16px title size on a phone, the 14.5px message size elsewhere", () => {
        wrapper = mount(ChipEditor, { props: { text: "", pieces: null }, global: { provide: { ...providedSession({ isPhone: true }) } }, attachTo: document.body });
        expect(editor(wrapper).classList.contains("is-phone")).toBe(true);
        wrapper.unmount();

        expect(editor(draw("", null)).classList.contains("is-phone")).toBe(false);
        const style = styleOf("chipEditor.partial.obs");
        expect(ruleOf(style, ".chat-ed")).toMatch(/font-size:\s*var\(--chat-fs-body\)/);
        expect(ruleOf(style, ".chat-ed.is-phone")).toMatch(/font-size:\s*var\(--chat-fs-title\)/);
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
        const text = editor(w).firstChild as Text;
        caretAt(range => range.setStart(text, "see @".length));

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
        const selection = window.getSelection()!;
        const typed = document.createTextNode("thanks");
        selection.getRangeAt(0).insertNode(typed);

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
        const w = draw(`Hi @${query}`, null);
        caretAtEnd(w);

        editor(w).dispatchEvent(new Event("input", { bubbles: true }));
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

/** The DOM point for an offset in the box's wire text, a chip counted as its token. */
function pointAt(w: VueWrapper, offset: number): [Node, number] {
    const root = editor(w);
    let left = offset;
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_ALL);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
        if (node.parentElement?.closest("[data-token]")) {
            continue;
        }
        if (node instanceof Text && left <= node.length) {
            return [node, left];
        }
        const words = node instanceof Text ? node.data : (node as HTMLElement).dataset.marker ?? (node as HTMLElement).dataset.token;
        if (words === undefined) {
            continue;
        }
        if (left === 0) {
            return [node.parentNode!, Array.from<Node>(node.parentNode!.childNodes).indexOf(node)];
        }
        left -= words.length;
    }
    return [root, root.childNodes.length];
}

/** Selects the wire text from one offset to another, or puts the caret at one. */
function selectRange(w: VueWrapper, start: number, end = start): void {
    const range = document.createRange();
    range.setStart(...pointAt(w, start));
    range.setEnd(...pointAt(w, end));
    const selection = window.getSelection()!;
    selection.removeAllRanges();
    selection.addRange(range);
}

/** The selection as wire offsets, read back through the box's own text. */
function selectedText(w: VueWrapper): string {
    const selection = window.getSelection()!;
    const range = selection.getRangeAt(0);
    const before = document.createRange();
    before.setStart(editor(w), 0);
    before.setEnd(range.startContainer, range.startOffset);
    const all = textOf(w);
    const length = (fragment: DocumentFragment): number => {
        fragment.querySelectorAll<HTMLElement>("[data-marker],[data-token]").forEach(node => {
            node.textContent = node.dataset.marker ?? node.dataset.token ?? "";
        });
        return fragment.textContent!.length;
    };
    const start = length(before.cloneContents());
    return all.slice(start, start + length(range.cloneContents()));
}

const ctrl = (code: string, key: string, extra: KeyboardEventInit = {}): KeyboardEventInit & { key: string } => ({ key, code, ctrlKey: true, ...extra });

async function press(w: VueWrapper, init: KeyboardEventInit & { key: string }): Promise<KeyboardEvent> {
    const { key: name, ...extra } = init;
    return key(w, name, extra);
}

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
        expect(selectedText(w)).toBe("word");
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
        expect(selectedText(w)).toBe("word");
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
        // the browser tells the page of the selection, then focus goes to a toolbar button, which takes the selection with it
        document.dispatchEvent(new Event("selectionchange"));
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
        expect([...root.querySelectorAll("[data-marker]")].every(node => node.hasAttribute("hidden") && !node.textContent)).toBe(true);
        expect(textOf(w)).toBe("*one* _two_ ~three~ `four` [site](https://example.org/x) https://x.org");
    });

    test("draws line kinds, typed numbers, hidden fences and a mid-line block", () => {
        const w = draw("> q\n- a\n* b\n1. c\n007. d\n```js\n*literal*\n```\nrun ```cmd``` now", null);
        const root = editor(w);
        expect([...root.querySelectorAll("[data-line]")].map(el => el.getAttribute("data-line")))
            .toEqual(["quote", "bullet", "bullet", "ordered", "ordered", "fence", "code", "fence", "plain"]);
        expect([...root.querySelectorAll("[data-number]")].map(el => el.getAttribute("data-number"))).toEqual(["1", "7"]);
        expect(root.querySelectorAll("[data-line=fence][hidden]")).toHaveLength(2);
        expect(root.querySelector("[data-line=code]")?.textContent).toBe("*literal*");
        expect([...root.querySelectorAll(".chat-ed-block")].map(el => el.textContent)).toEqual(["*literal*", "cmd"]);
    });

    test("a chip keeps its own style and weight inside emphasis", () => {
        const w = draw("*_<@all>_*", [mentionAll]);
        expect(chips(w)).toHaveLength(1);
        expect(chips(w)[0].closest("strong,em")).toBeNull();
        expect(editor(w).textContent).toBe("@all");
    });

    test("a keystroke preserves the run's element, its text node and the other line", () => {
        const w = draw("*one*\n_unchanged_", null);
        const root = editor(w);
        const run = root.querySelector("strong")!;
        const node = run.firstChild as Text;
        const other = root.querySelector("em");
        node.insertData(1, "x");
        caretAt(range => range.setStart(node, 2));
        root.dispatchEvent(new InputEvent("input"));
        expect(root.querySelector("strong")).toBe(run);
        expect(run.firstChild).toBe(node);
        expect(root.querySelector("em")).toBe(other);
        expect(window.getSelection()!.anchorOffset).toBe(2);
        expect(textOf(w)).toBe("*oxne*\n_unchanged_");
    });

    test("composition commits once, without redrawing incomplete text", () => {
        const w = draw("*x", null);
        const root = editor(w);
        const node = root.firstChild as Text;
        root.dispatchEvent(new CompositionEvent("compositionstart"));
        node.data = "*字*";
        root.dispatchEvent(new InputEvent("input", { isComposing: true }));
        expect(root.firstChild).toBe(node);
        expect(root.querySelector("strong")).toBeNull();
        root.dispatchEvent(new CompositionEvent("compositionend"));
        expect(root.querySelector("strong")?.textContent).toBe("字");
        expect(w.emitted("update:text")).toEqual([["*字*"]]);
    });

    test("a selection in a hidden marker snaps to the words", () => {
        const w = draw("a **word**", null);
        caretAt(range => range.setStart(editor(w).querySelector("[data-marker]")!, 0));
        document.dispatchEvent(new Event("selectionchange"));
        expect(window.getSelection()!.anchorNode).toBe(editor(w).querySelector("strong")?.firstChild);
    });
});


function inputType(w: VueWrapper, inputType: string, data: string | null = null): void {
    const event = new InputEvent("beforeinput", { bubbles: true, cancelable: true, inputType, data });
    editor(w).dispatchEvent(event);
    expect(event.defaultPrevented).toBe(true);
}

function typeKeys(w: VueWrapper, text: string): void {
    for (const letter of Array.from(text)) {
        inputType(w, "insertText", letter);
    }
}

describe("plain text input actions", () => {
    test.each([
        ["deleteContentBackward", "*x*", 2, ""],
        ["deleteContentForward", "_ab_", 1, "_b_"],
        ["deleteWordBackward", "*Sun day*", 8, "*Sun* "],
        ["deleteWordForward", "one two", 4, "one "],
        ["deleteSoftLineBackward", "one\ntwo *end*", 10, "one\nnd"]
    ] as const)("%s edits the wire, even on a keyboard with no keydown", (kind, before, at, after) => {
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
            inputType(w, "insertText", letter);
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
        expect(window.getSelection()!.anchorOffset).toBe(3);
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


describe("formats at the caret", () => {
    test("reports the line and marks, and the entire labelled link in wire offsets", () => {
        const link = "[site](https://x.org)";
        const w = draw(`7. *${link}* https://x.org`, null);
        selectRange(w, 6);
        document.dispatchEvent(new Event("selectionchange"));
        const last = (): unknown[] | undefined => w.emitted("formats")?.slice(-1)[0];
        expect(last()?.[0]).toEqual(expect.arrayContaining(["bold", "numbered"]));
        expect(last()?.[1]).toEqual({ from: 4, to: 4 + link.length, url: "https://x.org" });
        selectRange(w, textOf(w).length - 2);
        document.dispatchEvent(new Event("selectionchange"));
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

test("a typical keystroke in a long body keeps its text node within the editing budget", () => {
    const text = "word ".repeat(999) + "test";
    const w = draw(text, null);
    selectRange(w, 2500);
    const node = editor(w).firstChild;
    const samples: number[] = [];
    for (let i = 0; i < 15; i++) {
        const start = performance.now();
        editor(w).dispatchEvent(new InputEvent("beforeinput", { inputType: "insertText", data: "x", cancelable: true }));
        samples.push(performance.now() - start);
    }
    expect(textOf(w)).toBe(text.slice(0, 2500) + "x".repeat(15) + text.slice(2500));
    expect(editor(w).firstChild).toBe(node);
    expect(samples.sort((a, b) => a - b)[7]).toBeLessThan(4);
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
        expect(window.getSelection()!.anchorOffset).toBe(2);
    });

    test("a move away leaves a space outside the mark and preserves the new caret", () => {
        const w = draw("see *one* here", null);
        selectRange(w, 8);
        typeKeys(w, " ");
        selectRange(w, 1);
        document.dispatchEvent(new Event("selectionchange"));
        expect(textOf(w)).toBe("see *one*  here");
        expect(editor(w).querySelector("strong")?.textContent).toBe("one");
        expect(window.getSelection()!.anchorOffset).toBe(1);
    });

    test("a typed replacement across a mark takes the paired marker too", () => {
        const w = draw("see *one* here", null);
        selectRange(w, 6, 10);
        typeKeys(w, "X");
        expect(textOf(w)).toBe("see oXhere");
    });

    test("a composition commit and its trailing input publish the new text only once", () => {
        const w = draw("", null);
        const root = editor(w);
        root.dispatchEvent(new CompositionEvent("compositionstart"));
        root.append(document.createTextNode("*字*"));
        caretAtEnd(w);
        root.dispatchEvent(new CompositionEvent("compositionend"));
        root.dispatchEvent(new InputEvent("input", { inputType: "insertCompositionText" }));
        expect(w.emitted("update:text")).toEqual([["*字*"]]);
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
    test("a move back from the following text lands inside the mark, including on WebKit", () => {
        const w = draw("go *bold* now", null);
        caretAt(range => range.setStart(editor(w).lastChild!, 0));
        document.dispatchEvent(new Event("selectionchange"));
        expect(window.getSelection()?.anchorNode).toBe(editor(w).querySelector("strong")?.firstChild);
        typeKeys(w, "er");
        expect(textOf(w)).toBe("go *bolder* now");
    });

    test("the shortcut at the end steps out without stripping the mark", () => {
        const w = draw("*yes* later", null);
        selectRange(w, 4);
        inputType(w, "formatBold");
        document.dispatchEvent(new Event("selectionchange"));
        typeKeys(w, "!");
        expect(textOf(w)).toBe("*yes*! later");
    });

    test("the closing star stays behind the caret even after selectionchange", () => {
        const w = draw("", null);
        typeKeys(w, "*yes*");
        document.dispatchEvent(new Event("selectionchange"));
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
        expect(selectedText(w)).toBe("yes");
    });
});

test("a new load waits for the composing node, then replaces the old room without publishing it", () => {
    const w = draw("old", null);
    const root = editor(w);
    const node = root.firstChild as Text;
    root.dispatchEvent(new CompositionEvent("compositionstart"));
    node.data = "old字";
    box(w).setText("new");
    expect(node.data).toBe("old字");
    root.dispatchEvent(new CompositionEvent("compositionend"));
    expect(textOf(w)).toBe("new");
    expect(w.emitted("update:text")).toBeUndefined();
    inputType(w, "historyUndo");
    expect(textOf(w)).toBe("new");
});

describe("unchanged content survives a redraw", () => {
    test("formatting a line and adding another keep the next line's text node", () => {
        const w = draw("one\n_two_", null);
        const other = editor(w).querySelector("em")!.firstChild;
        selectRange(w, 0, 3);
        inputType(w, "formatBold");
        expect(editor(w).querySelector("em")!.firstChild).toBe(other);
        selectRange(w, 5);
        inputType(w, "insertLineBreak");
        expect(textOf(w)).toBe("*one*\n\n_two_");
        expect(editor(w).querySelector("em")!.firstChild).toBe(other);
    });

    test("a line acquiring a quote bar leaves the following run in place", () => {
        const w = draw("one\n_two_", null);
        const other = editor(w).querySelector("em")!.firstChild;
        selectRange(w, 0);
        typeKeys(w, "> ");
        expect(textOf(w)).toBe("> one\n_two_");
        expect(editor(w).querySelector("em")!.firstChild).toBe(other);
    });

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
    document.dispatchEvent(new Event("selectionchange"));
    window.getSelection()!.removeAllRanges();
    box(w).setText("");
    expect(w.emitted("formats")?.slice(-1)).toEqual([[[], null]]);
});

describe("editing at a parsed boundary", () => {
    afterEach(() => wrapper?.unmount());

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

    test.each(["ab", "*ab*"])("an input method can empty the first line %s", async first => {
        const w = draw(first + "\ncd", null);
        const root = editor(w);
        const line = root.querySelector("[data-line]")!;
        selectRange(w, first.indexOf("a"), first.indexOf("b") + 1);
        root.dispatchEvent(new CompositionEvent("compositionstart"));
        (line.querySelector("strong") ?? line).replaceChildren(document.createElement("br"));
        root.dispatchEvent(new CompositionEvent("compositionend"));
        expect(await sent(w)).toBe("\ncd");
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
        ["https://old.org", "https://new.org/page"],
        ["go *Sunday* now", "[go Sunday now](https://new.org/page)"]
    ])("an address over %s replaces an address or links just the words", async (text, expected) => {
        const w = draw(text, null);
        selectRange(w, 0, text.length);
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
        ["deleteContentBackward", "go !*now*", 5, "go !now*"],
        ["deleteSoftLineForward", "a *word* end\nnext", 5, "a wo\nnext"],
        ["deleteHardLineForward", "a *word* end\nnext", 5, "a wo\nnext"]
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

    test("a disabled box cannot cut out selected words", async () => {
        const w = draw("*word*", null);
        await w.setProps({ isDisabled: true });
        selectRange(w, 1, 5);
        editor(w).dispatchEvent(clipboardEvent("cut"));
        expect(textOf(w)).toBe("*word*");
    });
});

/** Chrome may still delete at the original offsets in a reused text node after cancellation. */
function keyboardEdit(w: VueWrapper, target: Range, data: string | null): boolean {
    const root = editor(w);
    const inputType = data === null ? "deleteContentBackward" : "insertText";
    const event = new InputEvent("beforeinput", { inputType, data, cancelable: true });
    const node = target.startContainer;
    const start = target.startOffset;
    const end = target.endOffset;
    Object.defineProperty(event, "getTargetRanges", { value: () => [target] });
    root.dispatchEvent(event);
    if (!event.defaultPrevented || data === null) {
        if (node instanceof Text && root.contains(node) && start <= node.length) {
            node.replaceData(start, end - start, data ?? "");
            caretAt(range => range.setStart(node, start + (data?.length ?? 0)));
        }
        root.dispatchEvent(new InputEvent("input", { inputType, data }));
    }
    return !event.defaultPrevented;
}

describe.each([
    ["plain", "", ""],
    ["after bold", "*Hello* ", ""],
    ["after a mention", "<@all> ", ""],
    ["second line", "Hello\n", ""],
    ["bold", "*", "*"],
    ["list", "- ", ""],
    ["link", "[", "](https://x.org)"]
])("recorded keyboard in %s", (_place, prefix, suffix) => {
    test.each(["mid-back", "mid-hold", "mid-correct", "mid-suggest", "mid-spaces", "old-word"])("%s", file => {
        const log = readFileSync(join(__dirname, "keyboard", file + ".txt"), "utf8").replace(/·/g, " ").replace(/⏎/g, "\n");
        const [, initial, at] = /text "(.+)"  caret (\d+)/.exec(log)!;
        const expected = prefix + JSON.parse(/^BOX (".*") published/m.exec(log)![1]) + suffix;
        const w = draw(prefix + initial + suffix, [mentionAll]);
        selectRange(w, prefix.length + Number(at));
        const canceled: string[] = [];
        for (const line of log.split("\n").filter(item => item.includes(" beforeinput "))) {
            const [, data, over] = /(?:insertText, "(.*)"|deleteContentBackward, no data, over "(.*)")$/.exec(line)!;
            const range = window.getSelection()!.getRangeAt(0).cloneRange();
            if (over) {
                range.setStart(range.endContainer, range.endOffset - over.length);
                expect(range.toString()).toBe(over);
                select(selection => {
                    selection.setStart(range.startContainer, range.startOffset);
                    selection.setEnd(range.endContainer, range.endOffset);
                });
            }
            if (!keyboardEdit(w, range, data ?? null)) {
                canceled.push(line);
            }
        }
        expect(w.emitted("update:text")?.slice(-1)).toEqual([[expected]]);
        expect(textOf(w)).toBe(expected);
        expect(canceled).toEqual([]);
    });
});

test.each([
    ["*abc* def", 2, 7, "aef"],
    ["abc<@all>def", 2, 10, "abef"],
    ["abc\ndef", 2, 5, "abef"]
] as const)("a canceled keyboard range across %s survives a late deletion", (text, from, to, expected) => {
    const w = draw(text, [mentionAll]);
    selectRange(w, from, to);
    const target = window.getSelection()!.getRangeAt(0).cloneRange();
    selectRange(w, to);
    expect(keyboardEdit(w, target, null)).toBe(false);
    expect(textOf(w)).toBe(expected);
    typeKeys(w, "X");
    expect(textOf(w)).toBe(expected.slice(0, -2) + "Xef");
});

test("the keyboard replaces its target even when the selection stays at the end", () => {
    const w = draw("*A* dont come", null);
    selectRange(w, 4, 8);
    const target = window.getSelection()!.getRangeAt(0).cloneRange();
    caretAtEnd(w);
    expect(keyboardEdit(w, target, "don't")).toBe(true);
    expect(textOf(w)).toBe("*A* don't come");
    typeKeys(w, "!");
    expect(textOf(w)).toBe("*A* don't! come");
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

test.each(["> ", "- ", "1. "])("clearing the entire %s row includes the prefix before the keyboard's visible range", prefix => {
    const w = draw(prefix + "word", null);
    selectRange(w, prefix.length, prefix.length + 4);
    const target = window.getSelection()!.getRangeAt(0).cloneRange();
    select(range => range.selectNodeContents(editor(w)));
    expect(keyboardEdit(w, target, null)).toBe(false);
    expect(textOf(w)).toBe("");
    typeKeys(w, "new");
    expect(textOf(w)).toBe("new");
});

test("a native backspace between repeated letters keeps the keyboard's caret", () => {
    const w = draw("book", null);
    selectRange(w, 2);
    const root = editor(w);
    const node = root.firstChild as Text;
    node.deleteData(1, 1);
    caretAt(range => range.setStart(node, 1));
    root.dispatchEvent(new InputEvent("input", { inputType: "deleteContentBackward" }));
    typeKeys(w, "x");
    expect(textOf(w)).toBe("bxok");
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

test.each(["div", "br"])("a keyboard's own %s separates composed lines", tag => {
    const w = draw("", null);
    const root = editor(w);
    caretAtEnd(w);
    root.dispatchEvent(new CompositionEvent("compositionstart"));
    const line = document.createElement(tag);
    root.append("ab", line);
    if (tag === "br") {
        root.append("cd");
    }
    else {
        line.append("cd");
    }
    caretAtEnd(w);
    root.dispatchEvent(new CompositionEvent("compositionend"));
    expect(textOf(w)).toBe("ab\ncd");
});

test.each(["insert", "compose"])("a selection to the next row's start includes its break on %s", how => {
    const w = draw("ab\ncd", null);
    const root = editor(w);
    const [first, second] = Array.from(root.querySelectorAll("[data-line]"));
    select(range => {
        range.setStart(first.firstChild!, 1);
        range.setEnd(second, 0);
    });
    if (how === "compose") {
        root.dispatchEvent(new CompositionEvent("compositionstart"));
        const range = window.getSelection()!.getRangeAt(0);
        range.deleteContents();
        range.insertNode(document.createTextNode("x"));
        root.dispatchEvent(new CompositionEvent("compositionend"));
    }
    else {
        inputType(w, "insertText", "x");
    }
    expect(textOf(w)).toBe("axcd");
});

// This oracle knows words, line breaks and one atomic mention, never parser
// offsets. A second box reads the sendable text as a restored draft would.
test.each([73129, 5, 3])("seeded mixed edits agree with plain words and a fresh load after every step (%i)", initialSeed => {
    const w = draw("", [mentionAll]);
    const restored = draw("", [mentionAll]);
    const root = editor(w);
    let seed = initialSeed;
    function pick(n: number): number {
        seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
        return Math.floor(seed / 4294967296 * n);
    }
    function visible(box: VueWrapper): string {
        const copy = editor(box).cloneNode(true) as HTMLElement;
        copy.querySelectorAll("[data-marker]").forEach(el => el.replaceWith(el.getAttribute("data-marker") === "\n" ? "\n" : ""));
        copy.querySelectorAll("[data-token]").forEach(el => el.replaceWith("@"));
        return copy.textContent!;
    }
    let plain = "";
    const operations = new Set<number>();
    for (let step = 0; step < 96; step++) {
        const letter = String.fromCharCode(97 + pick(26));
        const action = pick(9);
        operations.add(action);
        caretAtEnd(w);
        if (action === 0) {
            inputType(w, "insertLineBreak");
            plain += "\n";
        }
        else if (action === 1 || action === 2) {
            if (action === 2) {
                selectRange(w, 0);
            }
            inputType(w, action === 1 ? "deleteContentBackward" : "deleteContentForward");
            if (action === 2 && step % 2 === 0) {
                // A late keyboard deletion can land on the newly drawn first word.
                const first = document.createTreeWalker(root, NodeFilter.SHOW_TEXT).nextNode() as Text | null;
                first?.deleteData(0, 1);
                root.dispatchEvent(new InputEvent("input", { inputType: "deleteContentForward" }));
            }
            plain = action === 1 ? plain.slice(0, -1) : plain.slice(1);
        }
        else if (action === 3) {
            const paste = " " + letter + "\n" + letter;
            root.dispatchEvent(clipboardEvent("paste", { "text/plain": paste }));
            plain += paste;
        }
        else if (action === 4) {
            selectRange(w, 0, textOf(w).length);
            inputType(w, "formatBold");
        }
        else if (action === 5) {
            (w.vm as unknown as { insertMention(token: string, name: string): void }).insertMention("<@all>", "all");
            plain += "@ ";
        }
        else if (action === 6) {
            const prior = textOf(w);
            root.dispatchEvent(clipboardEvent("paste", { "text/plain": letter }));
            inputType(w, "historyUndo");
            expect(textOf(w)).toBe(prior);
        }
        else if (action === 7) {
            root.dispatchEvent(new CompositionEvent("compositionstart"));
            const last = root.querySelector("[data-line]:last-child") ?? root;
            last.append(document.createTextNode(" " + letter));
            caretAtEnd(w);
            root.dispatchEvent(new InputEvent("input", { isComposing: true }));
            root.dispatchEvent(new CompositionEvent("compositionend"));
            plain += " " + letter;
        }
        else {
            typeKeys(w, " " + letter);
            plain += " " + letter;
        }
        const text = textOf(w);
        box(restored).setText(text);
        expect({ step, action, words: visible(w), loaded: visible(restored), text: textOf(restored) })
            .toEqual({ step, action, words: plain, loaded: plain, text });
    }
    expect(operations.size).toBe(9);

    // Pick both ends independently, including repeated letters and the
    // break between two marked or unmarked lines. Follow each edit with
    // one more letter so a misplaced caret also fails the word oracle.
    for (let step = 0; step < 96; step++) {
        const marked = step % 2 === 1;
        const line = (): string => "a" + Array.from({ length: 5 }, () => "ab "[pick(3)]).join("") + "b";
        const lines = [line(), line()];
        const words = lines.join("\n");
        const source = marked ? lines.map(value => "*" + value + "*").join("\n") : words;
        box(w).setText(source);
        const offset = (at: number): number => marked ? at + (at > lines[0].length ? 3 : 1) : at;
        const a = pick(words.length + 1);
        const b = pick(2) ? a : pick(words.length + 1);
        let from = Math.min(a, b);
        const to = Math.max(a, b);
        const insert = ["a", "b", " ", "\n", ""][pick(5)];
        if (!insert && from === to && from > 0) {
            from--;
        }
        selectRange(w, offset(from), offset(to));
        const range = window.getSelection()!.getRangeAt(0).cloneRange();
        if (range.startContainer === range.endContainer && range.startContainer instanceof Text && insert !== "\n") {
            keyboardEdit(w, range, insert || null);
        }
        else {
            inputType(w, insert ? "insertText" : "deleteContentBackward", insert || null);
        }
        typeKeys(w, "b");
        const expected = words.slice(0, from) + insert + "b" + words.slice(to);
        box(restored).setText(textOf(w));
        expect({ step, source, from, to, insert, words: visible(w), loaded: visible(restored) })
            .toEqual({ step, source, from, to, insert, words: expected, loaded: expected });
    }

    w.unmount();
    restored.unmount();
});

test("composition publishes the query while leaving its DOM node to the keyboard", async () => {
    const w = draw("", null);
    const root = editor(w);
    caretAtEnd(w);
    root.dispatchEvent(new CompositionEvent("compositionstart"));
    const node = document.createTextNode("");
    root.append(node);
    for (const word of ["@", "@l", "@le"]) {
        node.data = word;
        caretAt(range => range.setStart(node, word.length));
        root.dispatchEvent(new InputEvent("input", { isComposing: true }));
        expect(root.firstChild).toBe(node);
        expect(textOf(w)).toBe(word);
        expect(w.emitted("mentionQuery")?.slice(-1)).toEqual([[word.slice(1)]]);
    }
    (w.vm as unknown as { insertMention(token: string, name: string): void }).insertMention("<@" + lee + ">", "Lee");
    expect(await sent(w)).toBe("<@" + lee + "> ");
    w.unmount();
});

test("committing a repeated letter preserves the original insertion point", async () => {
    const w = draw("aaa", null);
    selectRange(w, 1);
    const root = editor(w);
    root.dispatchEvent(new CompositionEvent("compositionstart"));
    const word = root.firstChild as Text;
    word.insertData(1, "a");
    caretAt(range => range.setStart(word, 2));
    root.dispatchEvent(new CompositionEvent("compositionend"));
    typeKeys(w, "X");
    expect(await sent(w)).toBe("aaXaa");
    w.unmount();
});

test("a room switch hands off a composing draft and immediately shows the next room", async () => {
    const w = draw("old", null);
    const root = editor(w);
    caretAtEnd(w);
    root.dispatchEvent(new CompositionEvent("compositionstart"));
    (root.firstChild as Text).appendData("字");
    root.dispatchEvent(new InputEvent("input", { isComposing: true }));
    expect(w.emitted("update:text")).toEqual([["old字"]]);
    await w.setProps({ conversationKey: "next", text: "new" });
    expect(root.textContent).toBe("new");
    root.dispatchEvent(new CompositionEvent("compositionend"));
    expect(w.emitted("update:text")).toEqual([["old字"]]);
    expect(await sent(w)).toBe("new");
    w.unmount();
});

test.each(["*word*  ".repeat(610), "[x](https://a.org/xx) ".repeat(220), "- a list item\n".repeat(340)])("a dense draft reads its selection only once per typed edit %#", text => {
    const w = draw(text, null);
    caretAtEnd(w);
    const root = editor(w);
    const first = root.firstElementChild;
    const reads = jest.spyOn(Range.prototype, "cloneContents");
    try {
        typeKeys(w, "x");
        expect(reads.mock.calls.length).toBeLessThanOrEqual(1);
        expect(root.firstElementChild).toBe(first);
        expect(textOf(w)).toBe(text + "x");
    }
    finally {
        reads.mockRestore();
        w.unmount();
    }
});
