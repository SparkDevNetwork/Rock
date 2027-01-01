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
// The composer itself, mounted: what is left in its box after a send is what the person sees,
// so it is read from the box rather than from the rule the box is meant to follow.
//
// The box is the chip editor, an editable element marked data-testid="composer-input". A test
// types into it as a browser does, drawing the lines and firing input, and reads back the wire
// text it holds, a mention as its token.
import { readFileSync } from "fs";
import { join } from "path";
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import { nextTick, Ref, ref } from "vue";
import Composer from "../../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs";
import ChipEditor from "../../../../../src/Communication/Chat/ChatShell/ui/chipEditor.partial.obs";
import InlineNotice from "../../../../../src/Communication/Chat/ChatShell/ui/inlineNotice.partial.obs";
import { AttachmentTray, createAttachments } from "../../../../../src/Communication/Chat/ChatShell/composables/useAttachments.partial";
import { Gifs, gifsKey } from "../../../../../src/Communication/Chat/ChatShell/composables/useGifs.partial";
import { presenceStatusKey } from "../../../../../src/Communication/Chat/ChatShell/composables/usePresenceStatus.partial";
import { SendFailure, SendFailureNews } from "../../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";
import { ChatPerson, FaceStatus, GifResult } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { harness, Harness, picked, settle } from "../attachmentFakes";
import IconButton from "../../../../../src/Communication/Chat/ChatShell/ui/iconButton.partial.obs";
import { computerOf, providedSession } from "../sessionShapes";
import { busyNow, chatSheet, createStatusStore, onlineNow, shellFolder, StatusStore, styleRules, told, viewer } from "../statusStore";
import { selectText, typeOver, typeText } from "../../messageBox";
import { reducedMotionTokens } from "../ui/partStyle";

/** The composer's own style block, for the rules jsdom cannot lay out. */
function composerStyle(): string {
    const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs"), "utf8");
    return source.slice(source.indexOf("<style"), source.indexOf("</style>"));
}

function editorOf(wrapper: VueWrapper): HTMLElement {
    return wrapper.get("[data-testid='composer-input']").element as HTMLElement;
}

async function type(wrapper: VueWrapper, text: string): Promise<void> {
    typeOver(editorOf(wrapper), text);
    await nextTick();
}

/**
 * Mounts the composer with an owner keeping its text, as the shell keeps each conversation's:
 * each change the box tells comes back to it as its text.
 */
function mountComposer(options: Record<string, unknown> = {}): VueWrapper {
    const props = (options.props ?? {}) as Record<string, unknown>;
    const wrapper: VueWrapper = mount(Composer, {
        ...options,
        props: {
            text: "",
            "onUpdate:text": (text: string) => wrapper.setProps({ text }),
            ...props
        }
    });
    return wrapper;
}

/** The wire text the box holds now, as a send would hand it over. */
function boxText(wrapper: VueWrapper): string {
    return (wrapper.findComponent(ChipEditor).vm as unknown as { getText: () => string }).getText();
}

async function sendFrom(isTextKeptOnSend: boolean): Promise<{ box: string, sent: unknown[] }> {
    const wrapper = mountComposer({ props: { isTextKeptOnSend } });
    await type(wrapper, "hello");
    await wrapper.get("form").trigger("submit");

    return {
        box: boxText(wrapper),
        sent: wrapper.emitted("send") ?? []
    };
}

describe("the composer", () => {
    test("the locked draft shows and copies mention names with the original line breaks", async () => {
        const anna = "a0000002-0000-4000-8000-000000000000";
        const writeText = jest.fn().mockResolvedValue(undefined);
        const clipboard = Object.getOwnPropertyDescriptor(navigator, "clipboard");
        Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText } });
        try {
            const wrapper = mountComposer({ props: {
                isLocked: true, isLeadersOnly: true, text: `Hi <@${anna}>\n<@all>`,
                mentions: [{ type: "mention", text: "@Anna Kim", person_alias_guid: anna }, { type: "mention", text: "@all", all: true }]
            } });
            const draft = wrapper.get("[data-testid='composer-draft']");
            expect(draft.text()).toContain("Hi @Anna Kim\n@all");
            await draft.get("button").trigger("click");
            expect(writeText).toHaveBeenCalledWith("Hi @Anna Kim\n@all");
        }
        finally {
            if (clipboard) {
                Object.defineProperty(navigator, "clipboard", clipboard);
            }
            else {
                Reflect.deleteProperty(navigator, "clipboard");
            }
        }
    });

    test("an unrelated lock leaves a direct conversation's draft out of the locked box", async () => {
        const wrapper = mountComposer({ props: { isChannel: false } });
        await type(wrapper, "Private words");
        await wrapper.setProps({ lockedReason: "Chat is paused." });
        expect(wrapper.find("[data-testid='composer-draft']").exists()).toBe(false);
        await wrapper.setProps({ lockedReason: null });
        expect(boxText(wrapper)).toBe("Private words");
    });

    test.each([false, true])("keeps a draft through a posting change (thread %s)", async isThread => {
        const wrapper = mountComposer({ props: { isThread } });
        await type(wrapper, "I can meet the shuttle");
        await wrapper.setProps({ isLeadersOnly: true, lockedReason: "Only leaders and chat admins can post here." });
        expect(wrapper.get("[data-testid='composer-draft']").text()).toContain("I can meet the shuttle");
        expect(wrapper.get("[data-testid='composer-draft']").text()).toContain("Copy");
        expect(wrapper.find("[data-testid='composer-input']").exists()).toBe(false);
        await wrapper.setProps({ lockedReason: null });
        expect(boxText(wrapper)).toBe("I can meet the shuttle");
        expect(wrapper.emitted("send")).toBeUndefined();
    });

    test("keeps the text in its box when the shell keeps it, as a draft's first message does", async () => {
        const { box, sent } = await sendFrom(true);

        expect(sent).toEqual([["hello"]]);
        expect(box).toBe("hello");
    });

    test("empties its box after an ordinary send", async () => {
        const { box, sent } = await sendFrom(false);

        expect(sent).toEqual([["hello"]]);
        expect(box).toBe("");
    });

    // With no cryptographic generator the send makes no row, so a failed row cannot keep the
    // text; only the box can.
    test("keeps the text in its box in a browser that cannot make a send key", async () => {
        const original = Object.getOwnPropertyDescriptor(globalThis, "crypto");
        Object.defineProperty(globalThis, "crypto", { value: undefined, configurable: true, writable: true });
        try {
            const { box, sent } = await sendFrom(false);

            expect(sent).toEqual([["hello"]]);
            expect(box).toBe("hello");
        }
        finally {
            if (original) {
                Object.defineProperty(globalThis, "crypto", original);
            }
        }
    });
});

describe("the composer's box", () => {
    test("tells its owner each change to its text, so the draft holds what the person sees", async () => {
        const wrapper = mountComposer();
        await type(wrapper, "hello, edited");

        expect(wrapper.emitted("update:text")?.slice(-1)).toEqual([["hello, edited"]]);
    });

    test("tells its owner each chip drawn, with the name and photo it shows", async () => {
        const wrapper = mountComposer({ attachTo: document.body });
        (wrapper.findComponent(ChipEditor).vm as unknown as { insertMention: (token: string, name: string, photo: string | null) => void })
            .insertMention("<@a0000002-0000-4000-8000-000000000000>", "Anna Kim", "https://x/anna.jpg");
        await nextTick();

        expect(wrapper.emitted("mention")).toEqual([[{ type: "mention", text: "@Anna Kim", person_alias_guid: "a0000002-0000-4000-8000-000000000000", avatar_url: "https://x/anna.jpg" }]]);
        wrapper.unmount();
    });

    // One control height for the row: the box sets the icon button's size and Send reads the same
    // value, so emoji, add and Send are one square beside the text, each centred on the others,
    // where a 32px emoji beside a 34px Send sat a pixel low on the box's bottom edge. The box's row
    // is the sheet's, shared with the loading veil's stand-in for it.
    test("gives its icon buttons and Send one control height", () => {
        const file = join(shellFolder, "components/composer.partial.obs");

        expect(styleRules(chatSheet, /^\.chat-composer-box$/).join(";")).toMatch(/--chat-icon-btn-s:\s*34px/);
        const send = styleRules(file, /^\.chat-composer-send$/).join(";");
        expect(send).toMatch(/(^|;|\s)width:\s*var\(--chat-icon-btn-s\)/);
        expect(send).toMatch(/(^|;|\s)height:\s*var\(--chat-icon-btn-s\)/);
    });
});

// The shell warms the @ picker's people on this, so a person who only reads costs nothing.
describe("the composer's focus", () => {
    test("is told once each time focus comes into the box, not as it moves within it", async () => {
        const outside = document.createElement("button");
        document.body.append(outside);
        const wrapper = mountComposer({ attachTo: document.body });
        const emoji = wrapper.get("[data-testid='composer-emoji']").element as HTMLElement;

        editorOf(wrapper).focus();
        emoji.focus();
        editorOf(wrapper).focus();
        expect(wrapper.emitted("focus")).toHaveLength(1);

        outside.focus();
        editorOf(wrapper).focus();
        expect(wrapper.emitted("focus")).toHaveLength(2);

        wrapper.unmount();
        outside.remove();
    });

    // The shell's drafts leave the text of a box being typed in alone when another tab writes it.
    test("is told once each time focus leaves the box, not as it moves within it", async () => {
        const outside = document.createElement("button");
        document.body.append(outside);
        const wrapper = mountComposer({ attachTo: document.body });
        const emoji = wrapper.get("[data-testid='composer-emoji']").element as HTMLElement;

        editorOf(wrapper).focus();
        emoji.focus();
        expect(wrapper.emitted("blur")).toBeUndefined();

        outside.focus();
        expect(wrapper.emitted("blur")).toHaveLength(1);

        wrapper.unmount();
        outside.remove();
    });
});

describe("the composer's text, kept by its owner", () => {
    test("is the text of the place the box types into: another place's text replaces it, empty included", async () => {
        const wrapper = mountComposer({ props: { conversationKey: "team" } });
        await type(wrapper, "typed in a channel");

        await wrapper.setProps({ text: "", conversationKey: "anna" });
        expect(boxText(wrapper)).toBe("");
        expect(editorOf(wrapper).textContent).toBe("");

        await wrapper.setProps({ text: "typed in a channel", conversationKey: "team" });
        expect(boxText(wrapper)).toBe("typed in a channel");
    });

    test("draws a kept chip with the name and photo it was chosen with", async () => {
        const anna = "a0000002-0000-4000-8000-000000000000";
        const wrapper = mountComposer({
            props: {
                text: `Thanks <@${anna}>`,
                mentions: [{ type: "mention", text: "@Anna Kim", person_alias_guid: anna, avatar_url: "https://x/anna.jpg" }]
            }
        });

        const chip = editorOf(wrapper).querySelector("[data-testid='editor-chip']");
        expect(chip?.textContent).toContain("Anna Kim");
        expect(chip?.querySelector("img")?.getAttribute("src")).toBe("https://x/anna.jpg");
        expect(boxText(wrapper)).toBe(`Thanks <@${anna}>`);
    });
});

describe("the composer's placeholder", () => {
    test("names a channel plainly, with no hash character, since the hash is an icon", () => {
        const wrapper = mountComposer({ props: { title: "young-adults", isChannel: true } });

        expect(wrapper.get("[data-testid='composer-input']").attributes("data-placeholder")).toBe("Message young-adults");
        expect(wrapper.get("[data-testid='composer-input']").attributes("aria-label")).toBe("Message young-adults");
    });

    test("names the other person of a direct message", () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes" } });

        expect(wrapper.get("[data-testid='composer-input']").attributes("data-placeholder")).toBe("Message Anna Reyes");
        expect(wrapper.get("[data-testid='composer-input']").attributes("aria-label")).toBe("Message Anna Reyes");
    });

    // A box that posts as someone else, as the Chat Bots page's does, says whose words they will be.
    test("says the words its owner gives in place of the conversation's name", () => {
        const wrapper = mountComposer({ props: { title: "Prayer Requests", isChannel: true, placeholder: "Posting as Chip" } });

        expect(wrapper.get("[data-testid='composer-input']").attributes("data-placeholder")).toBe("Posting as Chip");
        expect(wrapper.get("[data-testid='composer-input']").attributes("aria-label")).toBe("Posting as Chip");
    });
});

// A box its owner leads with a face of its own, such as the bot a post will go as.
describe("the composer's lead", () => {
    test("draws what its owner gives at the box's start, before the emoji button", () => {
        const wrapper = mountComposer({ slots: { lead: "<span data-testid='lead-face'>Chip</span>" } });

        const start = wrapper.get("form").element.firstElementChild;
        expect(start?.firstElementChild?.getAttribute("data-testid")).toBe("lead-face");
        expect(start?.firstElementChild?.nextElementSibling?.getAttribute("data-testid")).toBe("composer-emoji");
    });

    test("draws nothing there when given nothing", () => {
        expect(mountComposer().get("form").element.firstElementChild?.firstElementChild?.getAttribute("data-testid")).toBe("composer-emoji");
    });
});

// Beside a phone's buttons a message has under half the box, so once it takes a second line there
// it has the whole first row. A copy of it, unseen and always as wide as that place, says so, and
// the layout it chooses never changes the copy, so the two cannot answer each other back and forth.
describe("a phone's box once its words wrap", () => {
    type Observed = { element: Element, tell: (height: number) => void };
    const realObserver = window.ResizeObserver;
    let observed: Observed[] = [];

    beforeEach(() => {
        observed = [];
        window.ResizeObserver = class {
            constructor(private readonly callback: ResizeObserverCallback) {}

            observe(element: Element): void {
                observed.push({ element, tell: height => this.callback([{ target: element, contentRect: { height } } as unknown as ResizeObserverEntry], this as unknown as ResizeObserver) });
            }

            unobserve(): void {}

            disconnect(): void {}
        } as unknown as typeof ResizeObserver;
    });

    afterEach(() => {
        window.ResizeObserver = realObserver;
    });

    const gaugeOf = (): Observed => {
        const gauge = observed.find(each => each.element.closest(".chat-composer-gauge"));
        (gauge!.element as HTMLElement).style.lineHeight = "23px";
        return gauge!;
    };

    test("gives the words the first row and keeps the box they are typed in", async () => {
        const wrapper = mountComposer({ attachTo: document.body, global: { provide: providedSession({ isPhone: true }) } });
        const editor = editorOf(wrapper);
        await type(wrapper, "Looking forward to Saturday");
        const box = wrapper.get("form");
        expect(gaugeOf().element.textContent).toBe("Looking forward to Saturday");
        expect(box.classes()).not.toContain("is-wrapped");

        gaugeOf().tell(46);
        await nextTick();
        expect(box.classes()).toContain("is-wrapped");
        expect(editorOf(wrapper)).toBe(editor);
        expect(boxText(wrapper)).toBe("Looking forward to Saturday");

        gaugeOf().tell(23);
        await nextTick();
        expect(box.classes()).not.toContain("is-wrapped");
        wrapper.unmount();
    });

    test("asks a copy whose place is the same in either layout", () => {
        expect(styleRules(chatSheet, /^\.chat-composer-box$/).join(";")).toMatch(/grid-template-columns:\s*auto minmax\(0, 1fr\) auto/);
        const [gauge] = styleRules(chatSheet, /^\.chat-composer-gauge$/);
        expect(gauge).toMatch(/grid-area:\s*1 \/ 2;/);
        expect(gauge).toMatch(/height:\s*0;/);
        expect(gauge).toMatch(/visibility:\s*hidden;/);
    });

    test("is a phone's alone", () => {
        expect(mountComposer().find(".chat-composer-gauge").exists()).toBe(false);
    });
});

describe("the composer's key hint", () => {
    test("says how to send and how to start a new line", () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes" } });

        expect(wrapper.get("[data-testid='composer-hint']").text()).toBe("Enter to send, Shift + Enter for a new line");
    });

    test("says the keys as the person set them, where Enter does not send", () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes" }, global: { provide: providedSession({ computer: computerOf(false) }) } });

        expect(wrapper.get("[data-testid='composer-hint']").text()).toMatch(/^(Cmd|Ctrl) \+ Enter to send, Enter for a new line$/);
    });

    test("is left out on a phone, which has no Enter key worth naming", () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes" }, global: { provide: providedSession({ isPhone: true }) } });

        expect(wrapper.find("[data-testid='composer-hint']").exists()).toBe(false);
    });

    // A view that says something else where Enter sends, as New message does, gives its words to
    // the composer's own foot rather than drawing a second foot under the box.
    test("takes a view's own words in its place, in the same foot, a key's name drawn as its own are", () => {
        const wrapper = mountComposer({
            props: { title: "Anna Reyes" },
            slots: { hint: "<kbd>Enter</kbd> sends to your conversation with Anna Reyes" }
        });

        const foot = wrapper.get(".chat-composer-foot");
        expect(foot.get("[data-testid='composer-hint']").text()).toBe("Enter sends to your conversation with Anna Reyes");
        expect(foot.get("[data-testid='composer-hint']").classes()).toContain("chat-key-hint");
        expect(styleRules(chatSheet, /^\.chat-key-hint kbd$/).join(";")).toMatch(/font-weight: 600;/);
    });

    test("leaves a view's words out on a phone too", () => {
        const wrapper = mountComposer({
            props: { title: "Anna Reyes" },
            slots: { hint: "Your first message starts the conversation." },
            global: { provide: providedSession({ isPhone: true }) }
        });

        expect(wrapper.find("[data-testid='composer-hint']").exists()).toBe(false);
        expect(wrapper.text()).not.toContain("Your first message starts the conversation.");
    });
});

// Someone else typing is drawn in the feed where their reply will land, so the composer draws
// nothing of it: it is what it was before typing was shown, with no band, no rule for one and no
// inset kept for one.
describe("the composer and someone else typing", () => {
    const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs"), "utf8");
    const style = composerStyle();

    test("takes no typing and draws none", () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes" } });

        expect(Object.keys(wrapper.props())).not.toContain("typingLine");
        expect(wrapper.find("[data-testid='composer-typing']").exists()).toBe(false);
        expect(source).not.toMatch(/chat-composer-typing|typingLine/);
    });

    // Each kind's padding lives in the sheet, the composer's resting place it shares with the
    // loading veil's stand-in, so the box stands still as the veil lifts.
    test("keeps its own padding in each kind of composer, with no inset shared with a band", () => {
        const sheetRule = (selector: RegExp): string => styleRules(chatSheet, selector).join(";");
        expect(sheetRule(/^\.chat-composer$/)).toMatch(/padding: 6px 20px 14px;/);
        expect(sheetRule(/^\.chat-composer\.is-thread$/)).toMatch(/padding: 6px 14px;/);
        expect(sheetRule(/^\.chat-composer\.is-phone$/)).toMatch(/padding: 6px 10px 10px;/);
        expect(style).not.toMatch(/--chat-composer-inset/);
        expect(readFileSync(chatSheet, "utf8")).not.toMatch(/--chat-composer-inset/);
    });
});

describe("the composer's keys", () => {
    test("Enter sends the text", async () => {
        const wrapper = mountComposer();
        const input = wrapper.get("[data-testid='composer-input']");
        await type(wrapper, "hello");

        await input.trigger("keydown", { key: "Enter" });

        expect(wrapper.emitted("send")).toEqual([["hello"]]);
        expect(boxText(wrapper)).toBe("");
    });

    // The send ends the person's typing turn, so the box emptied after it is not read as giving up
    // and no stop goes for it.
    test("hands the text to the send before it clears the box", async () => {
        const told: string[] = [];
        const wrapper: VueWrapper = mountComposer({
            props: {
                onSend: (body: string) => told.push(`send ${body}`),
                "onUpdate:text": (text: string) => {
                    told.push(`text ${text}`);
                    void wrapper.setProps({ text });
                }
            }
        });
        await type(wrapper, "hello");
        told.length = 0;

        await wrapper.get("[data-testid='composer-input']").trigger("keydown", { key: "Enter" });

        expect(told).toEqual(["send hello", "text "]);
    });

    test("Shift and Enter does not send, leaving the new line to the box", async () => {
        const wrapper = mountComposer();
        const input = wrapper.get("[data-testid='composer-input']");
        await type(wrapper, "hello");

        await input.trigger("keydown", { key: "Enter", shiftKey: true });

        expect(wrapper.emitted("send")).toBeUndefined();
        expect(boxText(wrapper)).toBe("hello\n");
    });
});

describe("the composer's send button", () => {
    test("is ready, in the church's fill, only once there is text to send", async () => {
        const wrapper = mountComposer();
        const send = wrapper.get("[data-testid='composer-send']");
        expect(send.classes()).not.toContain("is-ready");
        expect(send.attributes("aria-label")).toBe("Send");

        await type(wrapper, "hello");

        expect(send.classes()).toContain("is-ready");
    });

    // A box whose owner still needs something before a send can go, as a bot's post needs its
    // channel picked, holds Send: never ready, and Enter sends nothing while the text stays.
    test("held by its owner, is never ready, and Enter sends nothing until it is let go", async () => {
        const wrapper = mountComposer({ props: { isSendHeld: true } });
        await type(wrapper, "hello");

        const send = wrapper.get("[data-testid='composer-send']");
        expect(send.classes()).not.toContain("is-ready");
        expect(send.attributes("disabled")).toBeDefined();
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("send")).toBeUndefined();
        expect(boxText(wrapper)).toBe("hello");

        await wrapper.setProps({ isSendHeld: false });
        expect(wrapper.get("[data-testid='composer-send']").classes()).toContain("is-ready");
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("send")?.[0]?.[0]).toBe("hello");
    });

    // Enter on words the owner holds is the person asking to send, so the owner is told, to say
    // what it still needs; an empty box asks for nothing.
    test("held by its owner, tells the owner of an Enter on words it held, and of none on an empty box", async () => {
        const wrapper = mountComposer({ props: { isSendHeld: true } });
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("sendHeld")).toBeUndefined();

        await type(wrapper, "hello");
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("sendHeld")).toHaveLength(1);
        expect(wrapper.emitted("send")).toBeUndefined();
    });

    // Send is the one control in the row with no word beside it, so it says what it does on a
    // rest, as every other control there does, in the shared tip.
    test("shows its tip, Send, once the pointer rests on it, and takes it away as the pointer leaves", async () => {
        jest.useFakeTimers();
        const wrapper = mountComposer({ attachTo: document.body });
        try {
            await type(wrapper, "hello");
            const send = wrapper.get("[data-testid='composer-send']");

            await send.trigger("mouseenter");
            jest.advanceTimersByTime(600);
            await nextTick();

            expect(document.querySelector("[role='tooltip']")?.textContent?.trim()).toBe("Send");
            expect(document.querySelector("[role='tooltip']")?.classList.contains("chat-tip")).toBe(true);

            await send.trigger("mouseleave");
            expect(document.querySelector("[role='tooltip']")).toBeNull();
        }
        finally {
            wrapper.unmount();
            jest.useRealTimers();
        }
    });
});

// The editor is a block that grows with its lines between the sheet's one-line minimum and its
// cap, past which it scrolls; jsdom lays nothing out, so a cell reads what decides that height:
// the lines drawn, and no fixed height set over them.
describe("the composer's text box", () => {
    test("grows to the height of what is typed, which the sheet caps before it scrolls", async () => {
        const wrapper = mountComposer({ attachTo: document.body });

        await type(wrapper, "one\ntwo\nthree\nfour");

        const editor = editorOf(wrapper);
        expect(boxText(wrapper)).toBe("one\ntwo\nthree\nfour");
        expect(Array.from(editor.children).map(line => line.textContent)).toEqual(["one", "two", "three", "four"]);
        expect(editor.style.height).toBe("");
        wrapper.unmount();
    });

    test("goes back to one line once it is emptied by a send", async () => {
        const wrapper = mountComposer({ attachTo: document.body });
        await type(wrapper, "one\ntwo\nthree\nfour");

        await wrapper.get("form").trigger("submit");

        // One empty line: another left behind would hold the box open.
        const editor = editorOf(wrapper);
        expect(boxText(wrapper)).toBe("");
        expect(Array.from(editor.children).map(line => line.textContent)).toEqual([""]);
        expect(editor.style.height).toBe("");
        wrapper.unmount();
    });
});

describe("the composer while the service is paused", () => {
    test("is a locked bar saying sending is paused, with no box to type into", () => {
        const wrapper = mountComposer({ props: { title: "young-adults", isChannel: true, isLocked: true } });

        expect(wrapper.get("[data-testid='composer-locked']").text()).toBe("Sending is paused for maintenance.");
        expect(wrapper.find("[data-testid='composer-input']").exists()).toBe(false);
    });
});

// Up in an empty composer asks to edit the person's newest message they could edit, which the
// shell picks from the conversation; with text in the box Up only moves the caret. The composer
// says so by emitting editLast.
describe("the composer's Up key", () => {
    test("in an empty box asks to edit the newest own message, and keeps the key from moving the caret", async () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes" } });

        const event = new KeyboardEvent("keydown", { key: "ArrowUp", bubbles: true, cancelable: true });
        wrapper.get("[data-testid='composer-input']").element.dispatchEvent(event);

        expect(wrapper.emitted("editLast")).toEqual([[]]);
        expect(event.defaultPrevented).toBe(true);
    });

    test("with text in the box asks for nothing", async () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes" } });
        await wrapper.setProps({ text: "draft" });

        await wrapper.get("[data-testid='composer-input']").trigger("keydown", { key: "ArrowUp" });
        expect(wrapper.emitted("editLast")).toBeUndefined();

        await wrapper.setProps({ text: "" });
        await wrapper.get("[data-testid='composer-input']").trigger("keydown", { key: "ArrowUp" });
        expect(wrapper.emitted("editLast")).toEqual([[]]);
    });
});

// The message being quoted sits in a strip above the box: who is quoted and a one-line preview,
// with a cancel. The composer takes it as quote, the message as a page carries it, and
// isQuoteOwn, whether it is the person's own; its cancel emits cancelQuote. The strip is marked
// data-testid="composer-quote", its preview data-testid="composer-quote-preview".
describe("the composer's quote strip", () => {
    const annasMessage = {
        id: 40,
        person_alias_guid: "a0000002-0000-4000-8000-000000000000",
        sender_nick_name: "Anna",
        sender_last_name: "Reyes",
        message_type: "text",
        body: "Morning all",
        pieces: null,
        created_at: "2026-10-15T09:00:00Z"
    };

    test("is not drawn with nothing quoted", () => {
        const quoting = mountComposer({ props: { title: "Anna Reyes", quote: annasMessage } as Record<string, unknown> });
        expect(quoting.find("[data-testid='composer-quote']").exists()).toBe(true);

        const wrapper = mountComposer({ props: { title: "Anna Reyes", quote: null } as Record<string, unknown> });

        expect(wrapper.find("[data-testid='composer-quote']").exists()).toBe(false);
    });

    test("names the person quoted over a preview of the message", () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes", quote: annasMessage } as Record<string, unknown> });

        const strip = wrapper.get("[data-testid='composer-quote']");
        expect(strip.text()).toContain("Quoting Anna Reyes");
        expect(strip.get("[data-testid='composer-quote-preview']").text()).toBe("Morning all");
        // Words quoted in Hebrew or Arabic read from their own side.
        expect(strip.get("[data-testid='composer-quote-preview']").attributes("dir")).toBe("auto");
    });

    // Reply in direct message quotes a channel message in its author's direct message; the strip
    // names the channel as the sent message's label will, a public channel alone.
    test("names the room a quote crosses from, as the platform names it", () => {
        const named = mountComposer({ props: { title: "Anna Reyes", quote: annasMessage, quoteRoom: "Prayer Requests" } as Record<string, unknown> });
        expect(named.get("[data-testid='composer-quote']").text()).toContain("Quoting Anna Reyes in Prayer Requests");

        const unnamed = mountComposer({ props: { title: "Anna Reyes", quote: annasMessage, quoteRoom: null } as Record<string, unknown> });
        expect(unnamed.get("[data-testid='composer-quote']").text()).toContain("Quoting Anna Reyes");
        expect(unnamed.get("[data-testid='composer-quote']").text()).not.toContain(" in ");
    });

    test("says Quoting yourself for the person's own message", () => {
        const own = { ...annasMessage, person_alias_guid: "a0000001-0000-4000-8000-000000000000", sender_nick_name: "Jordan", sender_last_name: "Ellis" };
        const wrapper = mountComposer({ props: { title: "Anna Reyes", quote: own, isQuoteOwn: true } as Record<string, unknown> });

        expect(wrapper.get("[data-testid='composer-quote']").text()).toContain("Quoting yourself");
        expect(wrapper.get("[data-testid='composer-quote']").text()).not.toContain("Jordan");
    });

    test("its cancel button says what it does and drops the quote", async () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes", quote: annasMessage } as Record<string, unknown> });

        await wrapper.get("[data-testid='composer-quote'] button[aria-label='Cancel quote']").trigger("click");

        expect(wrapper.emitted("cancelQuote")).toEqual([[]]);
    });

    test("its cancel button goes with the quote, so the box takes the focus it held", async () => {
        const wrapper = mountComposer({
            attachTo: document.body,
            props: { title: "Anna Reyes", quote: annasMessage, onCancelQuote: () => wrapper.setProps({ quote: null } as Record<string, unknown>) } as Record<string, unknown>
        });
        const cancel = wrapper.get<HTMLElement>("[data-testid='composer-quote'] button[aria-label='Cancel quote']");
        cancel.element.focus();

        await cancel.trigger("click");
        await flushPromises();

        expect(wrapper.find("[data-testid='composer-quote']").exists()).toBe(false);
        expect(document.activeElement === editorOf(wrapper)).toBe(true);
        wrapper.unmount();
    });

    test("Escape in the box takes the quote back, focus staying in the box", async () => {
        const wrapper = mountComposer({ attachTo: document.body, props: { title: "Anna Reyes", quote: annasMessage } as Record<string, unknown> });
        editorOf(wrapper).focus();

        editorOf(wrapper).dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));

        expect(wrapper.emitted("cancelQuote")).toEqual([[]]);
        expect(document.activeElement).toBe(editorOf(wrapper));
        wrapper.unmount();
    });

    test("an Escape a picker above the box took first leaves the quote", async () => {
        const wrapper = mountComposer({ props: { title: "Anna Reyes", quote: annasMessage } as Record<string, unknown> });
        const escape = new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true });
        escape.preventDefault();

        editorOf(wrapper).dispatchEvent(escape);

        expect(wrapper.emitted("cancelQuote")).toBeUndefined();
    });

    test("reads a quoted glyph and link as the message draws them", () => {
        const pieces = [
            { type: "emoji", text: ":tada:", code: "tada", emoji: "🎉", label: "party popper" },
            { type: "text", text: " see " },
            { type: "link", text: "https://cedarhill.church/hike", url: "https://cedarhill.church/hike" }
        ];
        const wrapper = mountComposer({ props: { title: "Anna Reyes", quote: { ...annasMessage, body: ":tada: see https://cedarhill.church/hike", pieces } } as Record<string, unknown> });

        expect(wrapper.get("[data-testid='composer-quote-preview']").text()).toBe("🎉 see cedarhill.church/hike");
    });
});

// The emoji button opens the picker in insert mode, anchored on the button: a Unicode emoji goes
// into the box as its glyph at the caret, an image emoji as its :code: text, which the message
// draws. The composer takes the picker's data as emojiSource, { favorites, catalog, recents,
// churchName }, the same the shell hands every picker; it emits emojiPickerOpen() as the picker
// opens, so the shell can fetch the catalog, and emojiChosen(code) for the recently used. The
// button is "Add emoji", data-testid="composer-emoji"; the picker is the emoji picker component.
describe("the composer's emoji button", () => {
    const emojiSource = {
        favorites: [
            { code: "thumbsup", label: "thumbs up", emoji: "👍", image_url: null },
            { code: "pray", label: "folded hands", emoji: "🙏", image_url: null }
        ],
        catalog: [
            { code: "thumbsup", label: "thumbs up", emoji: "👍", image_url: null, category: "people", keywords: [] },
            { code: "pray", label: "folded hands", emoji: "🙏", image_url: null, category: "people", keywords: ["pray"] },
            { code: "cedar_hill", label: "cedar hill", emoji: null, image_url: "https://cdn.example.org/cedar.png", category: "objects", keywords: [] }
        ],
        recents: [],
        churchName: "Cedar Hill"
    };

    let mounted: VueWrapper | null = null;

    beforeAll(() => {
        // jsdom has no ResizeObserver, and floating placement keeps the picker beside its anchor with one.
        if (typeof window.ResizeObserver === "undefined") {
            window.ResizeObserver = class {
                observe(): void { /* jsdom lays nothing out, so there is nothing to watch. */ }
                unobserve(): void { /* As above. */ }
                disconnect(): void { /* As above. */ }
            } as unknown as typeof ResizeObserver;
        }
    });

    afterEach(() => {
        mounted?.unmount();
        mounted = null;
        document.body.replaceChildren();
    });

    async function settle(): Promise<void> {
        for (let i = 0; i < 3; i++) {
            await Promise.resolve();
            await nextTick();
        }
    }

    /** Types the text, then puts the caret after its first characters, as a click there would. */
    async function typeWithCaret(w: VueWrapper, text: string, caretAt: number): Promise<void> {
        await type(w, text);
        selectText(editorOf(w), caretAt);
        await nextTick();
    }

    function pickerCell(code: string): HTMLElement {
        const cell = document.querySelector<HTMLElement>(`[role='gridcell'][data-code='${code}']`);
        if (!cell) {
            throw new Error(`No picker cell ${code}`);
        }
        return cell;
    }

    test("is Add emoji, and opens the picker in insert mode", async () => {
        mounted = mountComposer({ props: { title: "Anna Reyes", emojiSource } as Record<string, unknown>, attachTo: document.body });
        const button = mounted.get("[data-testid='composer-emoji']");
        expect(button.attributes("aria-label")).toBe("Add emoji");
        expect(document.querySelector("[role='grid']")).toBeNull();

        await button.trigger("click");
        await settle();

        expect(document.querySelector("[role='grid']")).not.toBeNull();
        expect(mounted.emitted("emojiPickerOpen")).toEqual([[]]);
        expect(document.querySelector("[role='gridcell'][aria-pressed='true']")).toBeNull();
    });

    // One voice along the row: what each control does, as "Add a GIF or file" beside it says.
    test("shows its tip in the row's one voice, Add emoji", async () => {
        jest.useFakeTimers();
        mounted = mountComposer({ props: { title: "Anna Reyes", emojiSource } as Record<string, unknown>, attachTo: document.body });
        try {
            await mounted.get("[data-testid='composer-emoji']").trigger("mouseenter");
            jest.advanceTimersByTime(600);
            await nextTick();

            expect(document.querySelector("[role='tooltip']")?.textContent?.trim()).toBe("Add emoji");
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("puts the chosen emoji's glyph in the box at the caret, and leaves the person typing", async () => {
        mounted = mountComposer({ props: { title: "Anna Reyes", emojiSource } as Record<string, unknown>, attachTo: document.body });
        await typeWithCaret(mounted, "Hi there", 2);

        await mounted.get("[data-testid='composer-emoji']").trigger("click");
        await settle();
        pickerCell("pray").click();
        await settle();

        expect(boxText(mounted)).toBe("Hi🙏 there");
        expect(mounted.emitted("emojiChosen")).toEqual([["pray"]]);
        expect(document.querySelector("[role='grid']")).toBeNull();
        expect(document.activeElement).toBe(editorOf(mounted));
    });

    test("puts an image emoji in the box as its code", async () => {
        mounted = mountComposer({ props: { title: "Anna Reyes", emojiSource } as Record<string, unknown>, attachTo: document.body });
        await typeWithCaret(mounted, "Welcome ", 8);

        await mounted.get("[data-testid='composer-emoji']").trigger("click");
        await settle();

        // The picker draws one section at a time; the church's own emoji is under Objects.
        document.querySelector<HTMLElement>("[role='tab'][aria-label='Objects']")?.click();
        await settle();
        pickerCell("cedar_hill").click();
        await settle();

        expect(boxText(mounted)).toBe("Welcome :cedar_hill:");
        expect(mounted.emitted("emojiChosen")).toEqual([["cedar_hill"]]);
    });
});

describe("the composer's @ picker", () => {
    const anna = "a0000002-0000-4000-8000-000000000000";
    const mentionSource = { canMention: true, people: [{ person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes" }], isAllOffered: false };

    let mounted: VueWrapper | null = null;

    beforeAll(() => {
        if (typeof window.ResizeObserver === "undefined") {
            window.ResizeObserver = class {
                observe(): void { /* jsdom lays nothing out, so there is nothing to watch. */ }
                unobserve(): void { /* As above. */ }
                disconnect(): void { /* As above. */ }
            } as unknown as typeof ResizeObserver;
        }
    });

    afterEach(() => {
        mounted?.unmount();
        mounted = null;
        document.body.replaceChildren();
    });

    /** Types the text with the caret at its end, as a person typing leaves it. */
    async function typeToEnd(w: VueWrapper, text: string): Promise<void> {
        typeOver(editorOf(w), text);
        await nextTick();
        await nextTick();
    }

    test("appears above the box once @ is typed, and tells the shell the query", async () => {
        mounted = mountComposer({ props: { title: "young-adults", isChannel: true, mentionSource } as Record<string, unknown>, attachTo: document.body });

        await typeToEnd(mounted, "Hi @an");

        expect(document.querySelector("[data-testid='mention-picker']")).not.toBeNull();
        expect(mounted.emitted("mentionQuery")?.slice(-1)).toEqual([["an"]]);
    });

    test("takes Enter while open: the chip goes in and nothing is sent", async () => {
        mounted = mountComposer({ props: { title: "young-adults", isChannel: true, mentionSource } as Record<string, unknown>, attachTo: document.body });
        await typeToEnd(mounted, "Hi @an");
        expect(document.querySelector("[data-testid='mention-picker']")).not.toBeNull();

        await mounted.get("[data-testid='composer-input']").trigger("keydown", { key: "Enter" });
        await nextTick();

        expect(mounted.emitted("send")).toBeUndefined();
        expect(boxText(mounted)).toBe(`Hi <@${anna}> `);
        expect(document.querySelector("[data-testid='mention-picker']")).toBeNull();
        expect(mounted.emitted("mentionQuery")?.slice(-1)).toEqual([[null]]);
    });

});

// A room the person cannot post in gives the box way to a locked bar carrying the server's own
// sentence, as the sidebar row's can_post_reason says it; the join case has its join bar instead,
// which the block draws in the composer's place, and a paused service its own words above. The box counts down in the last 500 characters of
// the room's max_length and over it, and a send over the limit is held back with a toast's word.
describe("the composer where the person cannot post", () => {
    test("is a locked bar carrying the server's sentence, with no box", () => {
        const wrapper = mountComposer({ props: { lockedReason: "Only leaders can post in Announcements." } });

        const bar = wrapper.get("[data-testid='composer-locked']");
        expect(bar.text()).toBe("Only leaders can post in Announcements.");
        expect(wrapper.find("[data-testid='composer-input']").exists()).toBe(false);
    });

    test("is the box again once there is no reason", async () => {
        const wrapper = mountComposer({ props: { lockedReason: "Only leaders can post in Announcements." } });

        await wrapper.setProps({ lockedReason: null });

        expect(wrapper.find("[data-testid='composer-locked']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='composer-input']").exists()).toBe(true);
    });
});

describe("the composer's counter", () => {
    test("is silent until the last 500 characters of the limit", async () => {
        const wrapper = mountComposer({ props: { maxLength: 5000 } });
        await type(wrapper, "x".repeat(4500));

        expect(wrapper.get("[data-testid='composer-count']").text()).toBe("");
    });

    test("counts down in the warning ink inside the last 500", async () => {
        const wrapper = mountComposer({ props: { maxLength: 5000 } });
        await type(wrapper, "x".repeat(4812));

        const count = wrapper.get("[data-testid='composer-count']");
        expect(count.text()).toBe("188 left");
        expect(count.attributes("data-tone")).toBe("warn");
    });

    test("says how far over in the danger ink past the limit", async () => {
        const wrapper = mountComposer({ props: { maxLength: 5000 } });
        await type(wrapper, "x".repeat(5012));

        const count = wrapper.get("[data-testid='composer-count']");
        expect(count.text()).toBe("12 over the limit");
        expect(count.attributes("data-tone")).toBe("over");
    });

    test("holds a send over the limit back, keeping the text, and says why", async () => {
        const wrapper = mountComposer({ props: { maxLength: 5000 } });
        await type(wrapper, "x".repeat(5001));
        await wrapper.get("form").trigger("submit");

        expect(wrapper.emitted("send")).toBeUndefined();
        expect(wrapper.emitted("overLimit")).toEqual([[5000]]);
        expect(boxText(wrapper)).toBe("x".repeat(5001));
    });

    test("counts an emoji as one character, as the platform does", async () => {
        const wrapper = mountComposer({ props: { maxLength: 5000 } });
        await type(wrapper, "x".repeat(4998) + "\u{1F600}\u{1F600}");

        expect(wrapper.get("[data-testid='composer-count']").text()).toBe("0 left");
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("send")).toHaveLength(1);
    });

    test("sends at exactly the limit", async () => {
        const wrapper = mountComposer({ props: { maxLength: 5000 } });
        await type(wrapper, "x".repeat(5000));
        await wrapper.get("form").trigger("submit");

        expect(wrapper.emitted("send")).toHaveLength(1);
        expect(wrapper.get("[data-testid='composer-count']").text()).toBe("");
    });
});

// A thread's reply can also go to the conversation. The choice is the chat's own switch, the one
// Chat settings draws, at its small size in the foot line, named by the words beside it, and a
// press on the words toggles it as a label does. It is per message: each send turns it off.
describe("the reply composer's Also send switch", () => {
    function alsoSwitch(wrapper: VueWrapper): ReturnType<VueWrapper["get"]> {
        return wrapper.get("[data-testid='composer-also'] [role='switch']");
    }

    test("is the chat's small switch, off, named by the words beside it", () => {
        const wrapper = mountComposer({ props: { isThread: true, isChannel: true, title: "young-adults" } });
        const control = alsoSwitch(wrapper);

        expect(wrapper.find("[data-testid='composer-also'] input").exists()).toBe(false);
        expect(control.element.tagName).toBe("BUTTON");
        expect(control.attributes("type")).toBe("button");
        expect(control.classes()).toEqual(expect.arrayContaining(["chat-switch", "is-sm"]));
        expect(control.attributes("aria-checked")).toBe("false");
        // the label around it gives it its name
        expect(wrapper.get("[data-testid='composer-also']").element.tagName).toBe("LABEL");
        expect(wrapper.get("[data-testid='composer-also']").text().replace(/\s+/g, " ").trim()).toBe("Also send to young-adults");
        expect(wrapper.get("[data-testid='composer-also'] b").text()).toBe("young-adults");
    });

    test("turns on and off from the switch, and the reply carries the choice", async () => {
        const wrapper = mountComposer({ props: { isThread: true, isChannel: true, title: "young-adults" } });

        await alsoSwitch(wrapper).trigger("click");
        expect(alsoSwitch(wrapper).attributes("aria-checked")).toBe("true");
        await alsoSwitch(wrapper).trigger("click");
        expect(alsoSwitch(wrapper).attributes("aria-checked")).toBe("false");
        await alsoSwitch(wrapper).trigger("click");

        await type(wrapper, "Count me in");
        await wrapper.get("form").trigger("submit");

        expect(wrapper.emitted("send")).toEqual([["Count me in", true]]);
    });

    test("turns off again after each send", async () => {
        const wrapper = mountComposer({ props: { isThread: true, isChannel: true, title: "young-adults" } });
        await alsoSwitch(wrapper).trigger("click");
        await type(wrapper, "Count me in");
        await wrapper.get("form").trigger("submit");

        expect(alsoSwitch(wrapper).attributes("aria-checked")).toBe("false");

        await type(wrapper, "And Ben");
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("send")?.[1]).toEqual(["And Ben", false]);
    });

    test("draws the choice its place holds, and says each change and the reset after a send", async () => {
        const wrapper = mountComposer({ props: { isThread: true, isChannel: true, title: "young-adults", isAlsoSent: true } });
        expect(alsoSwitch(wrapper).attributes("aria-checked")).toBe("true");

        await alsoSwitch(wrapper).trigger("click");
        expect(wrapper.emitted("update:isAlsoSent")).toEqual([[false]]);

        await wrapper.setProps({ isAlsoSent: true });
        await type(wrapper, "Count me in");
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("update:isAlsoSent")?.at(-1)).toEqual([false]);
    });

    test("a press on the words toggles it, as a label does", async () => {
        const wrapper = mountComposer({ props: { isThread: true, isChannel: true, title: "young-adults" } });

        await wrapper.get("[data-testid='composer-also'] b").trigger("click");

        expect(alsoSwitch(wrapper).attributes("aria-checked")).toBe("true");
    });

    test("a direct message's thread names the conversation", () => {
        const wrapper = mountComposer({ props: { isThread: true, title: "Anna Reyes" } });

        expect(wrapper.get("[data-testid='composer-also']").text().replace(/\s+/g, " ").trim()).toBe("Also send to the conversation");
    });
});

// The foot is one line at every width, so the box above it never moves as the counter appears or
// in a channel with a long name. The counter, the warning about the limit, never gives way; the
// words beside it do, cut at their end with an ellipsis, so a long room name shortens first.
describe("the composer's foot", () => {
    function rule(selector: string): string {
        const style = composerStyle();
        // The selector alone or as one of a list sharing the rule.
        return new RegExp(`(?:^|\\n)(?:[^{}]*,\\s*)?${selector.replace(/\./g, "\\.")}\\s*(?:,[^{}]*)?\\{([^}]*)\\}`).exec(style)?.[1] ?? "";
    }

    test("keeps the counter whole and on the line", () => {
        expect(rule(".chat-composer-count")).toMatch(/flex: none;/);
        expect(rule(".chat-composer-count")).toMatch(/white-space: nowrap;/);
    });

    test.each([".chat-composer-also-text", ".chat-composer-hint"])("cuts %s at its end with an ellipsis rather than wrapping", selector => {
        expect(rule(selector)).toMatch(/min-width: 0;/);
        expect(rule(selector)).toMatch(/overflow: hidden;/);
        expect(rule(selector)).toMatch(/text-overflow: ellipsis;/);
        expect(rule(selector)).toMatch(/white-space: nowrap;/);
    });

    test("lets the also-send label shrink below its words, so its text can be cut", () => {
        expect(rule(".chat-composer-also")).toMatch(/min-width: 0;/);
    });

    // The cut is drawn only, so the switch is still named by the whole sentence.
    test("still names the switch by the whole sentence when a long room name is cut", () => {
        const title = "Wednesday Night Student Ministry Leaders and Parents";
        const wrapper = mountComposer({ props: { isThread: true, isChannel: true, title, maxLength: 600 } });
        const text = wrapper.get("[data-testid='composer-also'] .chat-composer-also-text");

        expect(text.text().replace(/\s+/g, " ").trim()).toBe(`Also send to ${title}`);
        expect(text.get("b").text()).toBe(title);
    });
});

// A send that failed is marked on its message; what to do about it waits here, in a strip over the
// box the person types in: what happened, the newest reason, and real buttons. One strip speaks for
// every failed send in the place the box types into, by count, and its buttons act on them all.
// A failure is said aloud once, assertively, when it happens; a strip already there when the
// person comes back to the room, or opens the box, is not said again.
describe("the composer's strip for a failed send", () => {
    const offline = { count: 1, reason: { alone: "You're offline. Try again when you're back.", besideRetry: "You're offline.", canRetry: true }, canRetry: true, localIds: ["k1"] };

    function strip(wrapper: VueWrapper): ReturnType<VueWrapper["get"]> {
        return wrapper.get("[data-testid='composer-failed']");
    }

    function announced(_wrapper: VueWrapper): string {
        return document.querySelector("[data-testid='announcer-assertive']")?.textContent ?? "";
    }

    // The announcer speaks from the page, so each cell starts with nothing said.
    afterEach(() => {
        document.body.replaceChildren();
    });

    test("is not drawn while nothing failed", () => {
        const wrapper = mountComposer({ props: { title: "young-adults", isChannel: true } });

        expect(wrapper.find("[data-testid='composer-failed']").exists()).toBe(false);
    });

    test("says what happened and why above the box, with Try again and Delete as real buttons", () => {
        const wrapper = mountComposer({ props: { title: "young-adults", isChannel: true, sendFailure: offline } });

        expect(strip(wrapper).get("[data-testid='composer-failed-lead']").text()).toBe("Your message wasn't sent");
        expect(strip(wrapper).get("[data-testid='composer-failed-reason']").text()).toBe("You're offline.");
        // the one inline notice, a failure: its mark, its words, Try again and Delete at its end
        const notice = wrapper.findComponent(InlineNotice);
        expect(notice.attributes("data-testid")).toBe("composer-failed");
        expect(notice.props("note").kind).toBe("error");
        expect(strip(wrapper).get("[data-testid='composer-failed-retry']").text()).toBe("Try again");
        const buttons = strip(wrapper).findAll("button");
        expect(buttons.map(button => button.text())).toEqual(["Try again", "Delete"]);
        expect(buttons.every(button => button.attributes("type") === "button")).toBe(true);
        // over the box, never under it
        const form = wrapper.get("form").element;
        expect(strip(wrapper).element.compareDocumentPosition(form) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });

    test("a failure that said nothing has no reason line", () => {
        const wrapper = mountComposer({ props: { sendFailure: { count: 1, reason: null, canRetry: true, localIds: ["k1"] } } });

        expect(strip(wrapper).find("[data-testid='composer-failed-reason']").exists()).toBe(false);
    });

    test("several are counted, and its buttons act on them all", () => {
        const wrapper = mountComposer({ props: { sendFailure: { count: 3, reason: { alone: "You're offline. Try again when you're back.", besideRetry: "You're offline.", canRetry: true }, canRetry: true, localIds: ["k1", "k2", "k3"] } } });

        expect(strip(wrapper).get("[data-testid='composer-failed-lead']").text()).toBe("3 messages weren't sent");
        expect(strip(wrapper).findAll("button").map(button => button.text())).toEqual(["Try again", "Delete all"]);
    });

    // A send refused for good says why on its own row and is deleted there, so the box below stays
    // clean: the strip is drawn only while a send that can still go failed.
    test("is not drawn for sends refused for good, whose keys it still holds", () => {
        const wrapper = mountComposer({ props: { sendFailure: { count: 0, reason: null, canRetry: false, localIds: ["k1", "k2"] } } });

        expect(wrapper.find("[data-testid='composer-failed']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='composer-failed-retry']").exists()).toBe(false);
    });

    // Beside Try again the button asks, so the reason only says what happened; where the box is
    // locked and Try again waits, the reason says when to try again itself.
    test("its reason asks to try again only where the strip offers no Try again", () => {
        const wrapper = mountComposer({ props: { sendFailure: offline, isLocked: true } });

        expect(strip(wrapper).get("[data-testid='composer-failed-reason']").text()).toBe("You're offline. Try again when you're back.");
        expect(strip(wrapper).findAll("button").map(button => button.text())).toEqual(["Delete"]);
    });

    test("Try again and Delete reach the owner, and focus goes back to the box", async () => {
        const wrapper = mountComposer({ props: { sendFailure: offline }, attachTo: document.body });

        await strip(wrapper).get("[data-testid='composer-failed-retry']").trigger("click");
        await flushPromises();
        expect(wrapper.emitted("retryFailed")).toHaveLength(1);
        expect(document.activeElement).toBe(editorOf(wrapper));

        await strip(wrapper).get("[data-testid='composer-failed-discard']").trigger("click");
        await flushPromises();
        expect(wrapper.emitted("discardFailed")).toHaveLength(1);
        expect(document.activeElement).toBe(editorOf(wrapper));
        wrapper.unmount();
    });

    test("stays over a locked box with Delete alone, so a failed send can still be deleted and nothing is tried that cannot go", () => {
        const locked = mountComposer({ props: { isLocked: true, sendFailure: offline } });
        const refused = mountComposer({ props: { lockedReason: "You can't post in this conversation.", sendFailure: offline } });

        expect(locked.find("[data-testid='composer-locked']").exists()).toBe(true);
        expect(strip(locked).findAll("button").map(button => button.text())).toEqual(["Delete"]);
        expect(strip(refused).findAll("button").map(button => button.text())).toEqual(["Delete"]);
    });

    // The box is not there to take focus over a locked composer, and takes none while a new
    // conversation starts, so focus goes where the person can carry on rather than to the page.
    test("over a locked box, Delete leaves focus on the lock's line once the strip goes", async () => {
        const wrapper = mountComposer({
            props: { isLocked: true, sendFailure: offline, onDiscardFailed: () => wrapper.setProps({ sendFailure: null }) },
            attachTo: document.body
        });

        await strip(wrapper).get("[data-testid='composer-failed-discard']").trigger("click");
        await flushPromises();

        expect(document.activeElement).toBe(wrapper.get("[data-testid='composer-locked']").element);
        wrapper.unmount();
    });

    test("over a locked box, Delete leaves focus on what is left of the strip while it stays", async () => {
        const wrapper = mountComposer({ props: { isLocked: true, sendFailure: { ...offline, count: 2, localIds: ["k1", "k2"] } }, attachTo: document.body });

        await strip(wrapper).get("[data-testid='composer-failed-discard']").trigger("click");
        await flushPromises();

        expect(document.activeElement).toBe(strip(wrapper).get("[data-testid='composer-failed-discard']").element);
        wrapper.unmount();
    });

    test("while the box takes no typing, Try again leaves focus on the box, which says it is unavailable", async () => {
        const wrapper = mountComposer({
            props: { sendFailure: offline, onRetryFailed: () => wrapper.setProps({ sendFailure: null, isDisabled: true }) },
            attachTo: document.body
        });

        await strip(wrapper).get("[data-testid='composer-failed-retry']").trigger("click");
        await flushPromises();

        expect(document.activeElement).toBe(editorOf(wrapper));
        expect(editorOf(wrapper).getAttribute("aria-disabled")).toBe("true");
        // a browser focuses an element that is not editable only when it carries a tab index
        expect(editorOf(wrapper).getAttribute("tabindex")).toBe("-1");
        wrapper.unmount();
    });

    // A failure is said once, as it happens: the sender names the message whose try just failed,
    // and the strip holding that message says it.
    test("says a failure aloud once, assertively, as it happens here", async () => {
        const wrapper = mountComposer({ props: { conversationKey: "c1" } });
        expect(announced(wrapper)).toBe("");

        await wrapper.setProps({ sendFailure: offline, lastFailure: { localId: "k1", count: 1 } });
        const region = document.querySelector("[data-testid='announcer-assertive']");
        expect(region?.getAttribute("aria-live")).toBe("assertive");
        expect(announced(wrapper)).toBe("Your message wasn't sent. You're offline.");

        // the same failures again, as another send of the room changes, say nothing new
        await wrapper.setProps({ sendFailure: { ...offline } });
        expect(announced(wrapper)).toBe("Your message wasn't sent. You're offline.");

        // a second failure is said
        await wrapper.setProps({ sendFailure: { count: 2, reason: null, canRetry: true, localIds: ["k1", "k2"] }, lastFailure: { localId: "k2", count: 2 } });
        expect(announced(wrapper)).toBe("2 messages weren't sent.");
    });

    test("says a failure again when a try again fails", async () => {
        const wrapper = mountComposer({ props: { conversationKey: "c1" } });
        await wrapper.setProps({ sendFailure: offline, lastFailure: { localId: "k1", count: 1 } });

        await wrapper.setProps({ sendFailure: null });
        await wrapper.setProps({ sendFailure: offline, lastFailure: { localId: "k1", count: 2 } });

        // put in afresh, emptied and written again a moment later, so a screen reader reads the same words again
        expect(announced(wrapper)).toBe("");
        await new Promise(resolve => setTimeout(resolve, 0));
        expect(announced(wrapper)).toBe("Your message wasn't sent. You're offline.");
    });

    test("does not say failures already there when the box opens or the person comes back to the room", async () => {
        const wrapper = mountComposer({ props: { conversationKey: "c1", sendFailure: offline, lastFailure: { localId: "k1", count: 1 } } });
        expect(announced(wrapper)).toBe("");

        await wrapper.setProps({ conversationKey: "c2", sendFailure: null });
        await wrapper.setProps({ conversationKey: "c1", sendFailure: offline });

        expect(announced(wrapper)).toBe("");
    });

    test("does not say a failure another strip already said, when it comes to this one", async () => {
        const wrapper = mountComposer({ props: { conversationKey: "c1", lastFailure: { localId: "k1", count: 1 } } });

        // the thread's drawer closed, and the reply it held failed is now this strip's
        await wrapper.setProps({ sendFailure: offline });

        expect(announced(wrapper)).toBe("");
    });

    test("does not say a failure that happened in another place", async () => {
        const wrapper = mountComposer({ props: { conversationKey: "c1", sendFailure: offline, lastFailure: { localId: "k1", count: 1 } } });

        await wrapper.setProps({ lastFailure: { localId: "elsewhere", count: 2 } });

        expect(announced(wrapper)).toBe("");
    });

    // A send refused for good draws no strip, so the box whose place holds its row says it from
    // the news, in the row's own sentence; each refusal is said, so seven in a row are heard seven times.
    describe("a send refused for good", () => {
        const sentence = "This message has a word that isn't allowed in chat.";
        const refused = (localIds: string[]): SendFailure => ({ count: 0, reason: null, canRetry: false, localIds });
        const news = (localId: string, count: number): SendFailureNews => ({ localId, count, reason: sentence, isRefused: true });

        test("is said once, assertively, in the row's sentence, with no strip drawn", async () => {
            const wrapper = mountComposer({ props: { conversationKey: "c1" } });

            await wrapper.setProps({ sendFailure: refused(["k1"]), lastFailure: news("k1", 1) });

            expect(document.querySelector("[data-testid='announcer-assertive']")?.getAttribute("aria-live")).toBe("assertive");
            expect(announced(wrapper)).toBe(`Your message wasn't sent. ${sentence}`);
            expect(wrapper.find("[data-testid='composer-failed']").exists()).toBe(false);
        });

        test("each one is said, the same words written afresh", async () => {
            const wrapper = mountComposer({ props: { conversationKey: "c1" } });
            await wrapper.setProps({ sendFailure: refused(["k1"]), lastFailure: news("k1", 1) });
            const writes: string[] = [];
            const observer = new MutationObserver(() => {
                const text = announced(wrapper);
                if (text) {
                    writes.push(text);
                }
            });
            observer.observe(document.querySelector("[data-testid='announcer-assertive']")!, { childList: true, characterData: true, subtree: true });

            await wrapper.setProps({ sendFailure: refused(["k1", "k2"]), lastFailure: news("k2", 2) });
            await new Promise(resolve => setTimeout(resolve, 0));
            await wrapper.setProps({ sendFailure: refused(["k1", "k2", "k3"]), lastFailure: news("k3", 3) });
            await new Promise(resolve => setTimeout(resolve, 0));

            observer.disconnect();
            expect(writes).toEqual([`Your message wasn't sent. ${sentence}`, `Your message wasn't sent. ${sentence}`]);
        });

        test("beside a failure that can still go, says the refusal alone and leaves the strip counting the other", async () => {
            const wrapper = mountComposer({ props: { conversationKey: "c1", sendFailure: { ...offline, localIds: ["k1"] }, lastFailure: { localId: "k1", count: 1, reason: "You're offline. Try again when you're back.", isRefused: false } } });

            await wrapper.setProps({ sendFailure: { ...offline, localIds: ["k1", "k2"] }, lastFailure: news("k2", 2) });

            expect(announced(wrapper)).toBe(`Your message wasn't sent. ${sentence}`);
            expect(strip(wrapper).get("[data-testid='composer-failed-lead']").text()).toBe("Your message wasn't sent");
            expect(strip(wrapper).get("[data-testid='composer-failed-reason']").text()).toBe("You're offline.");
        });

        test("is not said again when the box comes back to its room", async () => {
            const wrapper = mountComposer({ props: { conversationKey: "c1", sendFailure: refused(["k1"]), lastFailure: news("k1", 1) } });
            expect(announced(wrapper)).toBe("");

            await wrapper.setProps({ conversationKey: "c2", sendFailure: null });
            await wrapper.setProps({ conversationKey: "c1", sendFailure: refused(["k1"]) });

            expect(announced(wrapper)).toBe("");
        });

        test("that happened in another room is not said here, nor on coming back to it", async () => {
            const wrapper = mountComposer({ props: { conversationKey: "c2" } });

            await wrapper.setProps({ lastFailure: news("k1", 1) });
            expect(announced(wrapper)).toBe("");

            await wrapper.setProps({ conversationKey: "c1", sendFailure: refused(["k1"]) });
            expect(announced(wrapper)).toBe("");
        });
    });

    // Its going takes the space it held back smoothly, so the feed above does not jump. Under
    // reduced motion the collapse is a row collapse as every other is, the sheet taking its time to
    // nothing, so the strip answers it through the token and never by a query of its own.
    test("leaves through its own exit, its collapse timed by the row collapse the sheet stills under reduced motion", async () => {
        const wrapper = mountComposer({ props: { sendFailure: offline }, global: { stubs: { transition: false } } });

        await wrapper.setProps({ sendFailure: null });

        const leaving = wrapper.find("[data-testid='composer-failed']");
        expect(leaving.exists()).toBe(true);
        expect(leaving.element.parentElement?.classList.contains("chat-strip-leave-active")).toBe(true);

        const style = composerStyle();
        expect(style).not.toContain("prefers-reduced-motion");
        expect(style).toMatch(/\.chat-strip-leave-active\s*\{[^}]*grid-template-rows var\(--chat-d-row-collapse\)/);
        expect(style).toMatch(/\.chat-strip-leave-active\s*\{[^}]*margin-bottom var\(--chat-d-row-collapse\)/);
        expect(reducedMotionTokens()).toMatch(/--chat-d-row-collapse: 0ms;/);
    });

    // The strip belongs to the place it was raised in: moving to another place takes it away with
    // that place rather than playing its exit over the next one.
    test("is gone at once when the conversation changes, with no exit over the next one", async () => {
        const wrapper = mountComposer({ props: { conversationKey: "c1", sendFailure: offline }, global: { stubs: { transition: false } } });

        await wrapper.setProps({ conversationKey: "c2", sendFailure: null });

        expect(wrapper.find("[data-testid='composer-failed']").exists()).toBe(false);
    });
});

/** A paste carrying these files and these kinds of text, as a browser's clipboard lists them. */
function pasteOf(files: File[], texts: Record<string, string>): Event {
    const pasted = new Event("paste", { bubbles: true, cancelable: true }) as Event & { clipboardData: unknown };
    pasted.clipboardData = { files, types: [...Object.keys(texts), ...(files.length ? ["Files"] : [])], getData: (type: string) => texts[type] ?? "" };
    return pasted;
}

// Files ride with the box: picked, dropped or pasted, each uploads at once into the strip above the
// box, with its progress, a remove and a failure with Try again; Send waits until every one is up.
describe("the composer's files", () => {
    const place = "c0000001-0000-4000-8000-000000000000";

    function trayed(props: Record<string, unknown> = {}): { wrapper: VueWrapper, tray: AttachmentTray, h: Harness } {
        const h = harness();
        const tray = createAttachments(h.dependencies).trayFor(place, place);
        const wrapper = mountComposer({ props: { title: "Anna Reyes", tray, ...props } });
        return { wrapper, tray, h };
    }

    async function pick(wrapper: VueWrapper, files: File[]): Promise<void> {
        const input = wrapper.get("[data-testid='composer-file-input']");
        Object.defineProperty(input.element, "files", { value: files, configurable: true });
        await input.trigger("change");
        await settle();
    }

    test.each([
        ["a room now for its leaders", { isLeadersOnly: true, lockedReason: "Only leaders and chat admins can post here." }],
        ["a closed thread", { isThread: true, isThreadClosed: true, lockedReason: "The first message was deleted, so this thread takes no more replies." }]
    ])("stand over the line of %s, to be taken out, with no upload begun again", async (_, closed) => {
        const { wrapper, tray } = trayed();
        await pick(wrapper, [new File(["a"], "a.pdf", { type: "application/pdf" })]);
        Object.assign(tray.files[0], { status: "failed", failure: { text: "Couldn't upload.", canRetry: true } });
        await wrapper.setProps(closed);

        const locked = wrapper.get("[data-testid='composer-locked']").element;
        const file = wrapper.get("[data-testid='attachment-tray-file']");
        expect(file.element.compareDocumentPosition(locked) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(file.find("[data-testid='attachment-tray-retry']").exists()).toBe(false);
        await file.get("[data-testid='attachment-tray-remove']").trigger("click");
        expect(tray.files).toEqual([]);
        expect(wrapper.find("[data-testid='attachment-tray-file']").exists()).toBe(false);
    });

    test("a GIF stands over the line of a closed thread, to be taken out", async () => {
        const { wrapper, tray } = trayed({ isThread: true });
        tray.stageGif({ slug: "wave", title: "Wave", url: "https://gif.test/wave.mp4", still: "https://gif.test/wave.jpg", width: 200, height: 100, token: "t" } as Parameters<AttachmentTray["stageGif"]>[0]);
        await wrapper.setProps({ isThreadClosed: true, lockedReason: "The first message was deleted, so this thread takes no more replies." });

        const locked = wrapper.get("[data-testid='composer-locked']").element;
        expect(wrapper.get("[data-testid='composer-gif']").element.compareDocumentPosition(locked) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        await wrapper.get("[data-testid='composer-gif-remove']").trigger("click");
        expect(tray.gif).toBeNull();
        expect(wrapper.find("[data-testid='composer-gif']").exists()).toBe(false);
    });

    test("offers Attach files only where files can go", () => {
        expect(mountComposer().find("[data-testid='composer-attach']").exists()).toBe(false);

        const { wrapper } = trayed();
        expect(wrapper.get("[data-testid='composer-attach']").attributes("aria-label")).toBe("Attach files");
    });

    test("a picked file shows in the strip with its progress, and Send waits until it is up", async () => {
        const { wrapper, h } = trayed();
        await type(wrapper, "the notes");

        await pick(wrapper, [picked("notes.pdf", "application/pdf")]);
        h.requests[0].progress(400, 1000);
        await nextTick();

        const row = wrapper.get("[data-testid='attachment-tray-file']");
        expect(row.get("[data-testid='attachment-tray-name']").text()).toBe("notes.pdf");
        expect(row.get("[role='progressbar']").attributes("aria-valuenow")).toBe("40");
        expect(wrapper.get("[data-testid='composer-send']").attributes("disabled")).toBeDefined();
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("send")).toBeUndefined();

        h.requests[0].respond(200);
        await settle();
        await nextTick();
        expect(wrapper.get("[data-testid='composer-send']").attributes("disabled")).toBeUndefined();
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("send")).toEqual([["the notes"]]);
    });

    test("files with no text send", async () => {
        const { wrapper, h } = trayed();
        await pick(wrapper, [picked("a.pdf", "application/pdf")]);
        h.requests[0].respond(200);
        await settle();
        await nextTick();

        expect(wrapper.get("[data-testid='composer-send']").classes()).toContain("is-ready");
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("send")).toEqual([[""]]);
    });

    test("a failed upload offers Try again on its own file, and Remove takes a file out", async () => {
        const { wrapper, h, tray } = trayed();
        await pick(wrapper, [picked("a.pdf", "application/pdf"), picked("b.pdf", "application/pdf")]);
        h.requests[0].fail();
        await settle();
        await nextTick();

        const [first, second] = wrapper.findAll("[data-testid='attachment-tray-file']");
        expect(first.attributes("data-status")).toBe("failed");
        expect(first.get("[data-testid='attachment-tray-failure']").text()).toBe("Couldn't upload.");
        expect(second.find("[data-testid='attachment-tray-retry']").exists()).toBe(false);

        await first.get("[data-testid='attachment-tray-retry']").trigger("click");
        await settle();
        expect(h.requests).toHaveLength(3);

        await second.get("[data-testid='attachment-tray-remove']").trigger("click");
        expect(tray.files.map(f => f.name)).toEqual(["a.pdf"]);
        expect(second.get("[data-testid='attachment-tray-remove']").attributes("aria-label")).toBe("Remove b.pdf");
    });

    test("files dropped on the composer or pasted into it go into the strip", async () => {
        const { wrapper, tray } = trayed();

        const dropped = new Event("drop", { bubbles: true, cancelable: true }) as Event & { dataTransfer: unknown };
        dropped.dataTransfer = { files: [picked("a.pdf", "application/pdf")], types: ["Files"] };
        wrapper.element.dispatchEvent(dropped);
        await settle();
        expect(dropped.defaultPrevented).toBe(true);

        const pasted = pasteOf([picked("image.png", "image/png")], {});
        wrapper.get("[data-testid='composer-input']").element.dispatchEvent(pasted);
        await settle();

        expect(tray.files.map(f => f.name)).toEqual(["a.pdf", "image.png"]);
        expect(pasted.defaultPrevented).toBe(true);
    });

    test.each(["dropped", "pasted"])("a file %s while a time is chosen is not taken, and the box says why", async how => {
        const { wrapper, tray } = trayed();
        await wrapper.setProps({ later: { label: "Send later", lead: "Sends", at: "2026-12-16T09:00", now: () => "2026-12-15T16:40" } });

        if (how === "dropped") {
            const dropped = new Event("drop", { bubbles: true, cancelable: true }) as Event & { dataTransfer: unknown };
            dropped.dataTransfer = { files: [picked("a.pdf", "application/pdf")], types: ["Files"] };
            wrapper.element.dispatchEvent(dropped);
        }
        else {
            wrapper.get("[data-testid='composer-input']").element.dispatchEvent(pasteOf([picked("image.png", "image/png")], {}));
        }
        await settle();

        expect(tray.files).toEqual([]);
        expect(wrapper.text()).toContain("Clear the time to add a file.");
    });

    test("a paste from Word or Excel, its rich text beside a picture of it, is left to the editor", async () => {
        const { wrapper, tray } = trayed();

        const pasted = pasteOf([picked("image.png", "image/png")], { "text/plain": "Q3 totals", "text/html": "<table><tr><td>Q3 totals</td></tr></table>", "text/rtf": "{\\rtf1 Q3 totals}" });
        wrapper.get("[data-testid='composer-input']").element.dispatchEvent(pasted);
        await settle();

        expect(tray.files).toEqual([]);
    });

    test("a picture copied from a web page, which also puts its markup on the clipboard, is attached", async () => {
        const { wrapper, tray } = trayed();

        const pasted = pasteOf([picked("image.png", "image/png")], { "text/html": "<img src=\"https://example.org/image.png\">" });
        wrapper.get("[data-testid='composer-input']").element.dispatchEvent(pasted);
        await settle();

        expect(tray.files.map(f => f.name)).toEqual(["image.png"]);
        expect(pasted.defaultPrevented).toBe(true);
    });

    test("a file copied from a file manager, which also puts its name as plain text, is attached", async () => {
        const { wrapper, tray } = trayed();

        const pasted = pasteOf([picked("budget.pdf", "application/pdf")], { "text/plain": "budget.pdf" });
        wrapper.get("[data-testid='composer-input']").element.dispatchEvent(pasted);
        await settle();

        expect(tray.files.map(f => f.name)).toEqual(["budget.pdf"]);
        expect(pasted.defaultPrevented).toBe(true);
    });
});

describe("the composer's quote of files alone", () => {
    test("reads as its files", () => {
        const pdf = { id: "d1", key: "t/d1", kind: "file" as const, name: "Q3.pdf", size: 9, type: "application/pdf", width: null, height: null };
        const quote = { id: 40, person_alias_guid: "a0000002-0000-4000-8000-000000000000", sender_nick_name: "Anna", sender_last_name: "Reyes", message_type: "text", body: null, attachments: [pdf], created_at: "2026-10-15T09:00:00Z" };
        const wrapper = mountComposer({ props: { title: "Anna Reyes", quote } as Record<string, unknown> });

        expect(wrapper.get("[data-testid='composer-quote-preview']").text()).toBe("File: Q3.pdf");
    });
});

// The strip and a quote already sent read an original that went the same way.
describe("the composer's quote of a message since withdrawn", () => {
    test.each([
        ["deleted", { deleted_at: "2026-10-15T09:05:00Z" }, "Original message was deleted."],
        ["hidden by a moderator", { visibility: "hidden" }, "Original message is unavailable."]
    ])("%s, says so rather than calling it a forward", (_case, gone, words) => {
        const quote = { id: 40, person_alias_guid: "a0000002-0000-4000-8000-000000000000", sender_nick_name: "Anna", sender_last_name: "Reyes", message_type: "text", body: null, pieces: null, attachments: null, created_at: "2026-10-15T09:00:00Z", ...gone };
        const wrapper = mountComposer({ props: { title: "Anna Reyes", quote } as Record<string, unknown> });

        expect(wrapper.get("[data-testid='composer-quote-preview']").text()).toBe(words);
    });
});

// A forward sent with no note has no words or files of its own, so quoting it once left the strip blank.
describe("the composer's quote of a forward with no note", () => {
    test("reads as the platform previews the forward", () => {
        const quote = { id: 40, person_alias_guid: "a0000002-0000-4000-8000-000000000000", sender_nick_name: "Anna", sender_last_name: "Reyes", message_type: "text", body: null, pieces: null, attachments: null, created_at: "2026-10-15T09:00:00Z" };
        const wrapper = mountComposer({ props: { title: "Anna Reyes", quote } as Record<string, unknown> });

        expect(wrapper.get("[data-testid='composer-quote-preview']").text()).toBe("Forwarded a message");
    });
});

// GIFs ride with the box too, where the church has them on: the paperclip becomes a "+" whose menu
// holds GIF and Photo or file; a pick waits above the box, playing, until it is sent or removed.
// With GIFs off the box is exactly as it was, the paperclip and nothing else.
describe("the composer's GIFs", () => {
    const place = "c0000001-0000-4000-8000-000000000000";

    function result(slug: string): GifResult {
        return {
            token: `token-${slug}`,
            slug,
            title: `Title ${slug}`,
            url: `https://static.klipy.com/ii/md/${slug}.mp4`,
            still: `https://static.klipy.com/ii/md/${slug}.jpg`,
            preview: { url: `https://static.klipy.com/ii/sm/${slug}.webp`, width: 200, height: 112 },
            blur: null,
            width: 498,
            height: 280
        };
    }

    /** The session's GIF search as the shell provides it, its switch driven by hand. */
    function fakeGifs(isOn = true): Gifs & { on: Ref<boolean> } {
        const on = ref(isOn);
        return {
            on,
            isOn: () => on.value,
            search: jest.fn(async () => ({ ok: true as const, items: [result("first"), result("second")], hasNext: false })),
            covers: jest.fn(async () => ({ ok: true as const, words: [{ word: "Thanks", still: null, width: 0, height: 0 }] })),
            turnOff: () => {
                on.value = false;
            }
        };
    }

    function gifTray(gifs: Gifs | null = fakeGifs()): { wrapper: VueWrapper, tray: AttachmentTray } {
        const tray = createAttachments(harness().dependencies).trayFor(place, place);
        const wrapper = mountComposer({
            props: { title: "Anna Reyes", tray },
            attachTo: document.body,
            global: { provide: gifs ? { [gifsKey as symbol]: gifs } : {} }
        });
        return { wrapper, tray };
    }

    afterEach(() => {
        document.body.replaceChildren();
    });

    test("a phone puts the reason only in the plus menu, with no extra clock beside Send", async () => {
        const tray = createAttachments(harness().dependencies).trayFor(place, place);
        tray.stageGif(result("waiting"));
        const later = {
            label: "Send later", lead: "Sends", inAddMenu: true, at: null, now: () => "2027-01-02T12:00",
            unavailable: "Only words can be scheduled. Remove the GIF to send later."
        };
        const wrapper = mountComposer({
            props: { tray, later },
            attachTo: document.body,
            global: { provide: { [gifsKey as symbol]: fakeGifs(), ...providedSession({ isPhone: true }) } }
        });
        expect(wrapper.find("[data-testid='later-clock']").exists()).toBe(false);
        await wrapper.get("[data-testid='composer-add']").trigger("click");
        await nextTick();
        const item = document.querySelector("[data-key='later']");
        expect(item?.getAttribute("aria-disabled")).toBe("true");
        expect(item?.textContent).toContain(later.unavailable);
        wrapper.unmount();
    });

    test.each([true, false])("on a phone Send later stays in + with GIFs on or off (%s)", async isOn => {
        const tray = createAttachments(harness().dependencies).trayFor(place, place);
        const later = { label: "Send later", lead: "Sends", inAddMenu: true, at: "2027-01-03T09:00", now: () => "2027-01-02T12:00" };
        const wrapper = mountComposer({
            props: { tray, later },
            attachTo: document.body,
            global: { provide: { [gifsKey as symbol]: fakeGifs(isOn), ...providedSession({ isPhone: true }) } }
        });
        expect(wrapper.find("[data-testid='later-clock']").exists()).toBe(false);
        await wrapper.get("[data-testid='composer-add']").trigger("click");
        await nextTick();
        const items = Array.from(document.querySelectorAll<HTMLElement>("[role='menuitem']"));
        expect(items.at(-1)?.textContent).toContain("Send later");
        expect(items.filter(item => item.getAttribute("aria-disabled") === "true")).toHaveLength(isOn ? 2 : 1);
        wrapper.unmount();
    });

    test("with GIFs off the box keeps today's paperclip and no menu", () => {
        const { wrapper } = gifTray(fakeGifs(false));

        expect(wrapper.find("[data-testid='composer-attach']").exists()).toBe(true);
        expect(wrapper.find("[data-testid='composer-add']").exists()).toBe(false);

        const unprovided = gifTray(null).wrapper;
        expect(unprovided.find("[data-testid='composer-attach']").exists()).toBe(true);
        expect(unprovided.find("[data-testid='composer-add']").exists()).toBe(false);
    });

    test("with GIFs on the paperclip is a \"+\" whose menu is GIF and Photo or file, each its icon and words alone", async () => {
        const { wrapper } = gifTray();

        expect(wrapper.find("[data-testid='composer-attach']").exists()).toBe(false);
        const add = wrapper.get("[data-testid='composer-add']");
        expect(add.attributes("aria-haspopup")).toBe("menu");
        await add.trigger("click");
        await nextTick();

        const items = Array.from(document.querySelectorAll<HTMLElement>("[role='menuitem']"));
        expect(items.map(item => item.textContent?.trim())).toEqual(["GIF", "Photo or file"]);
        expect(document.querySelector(".chat-menu-desc")).toBeNull();
        expect(document.querySelector("[role='menu'] kbd")).toBeNull();
        // the emoji keeps its own button
        expect(wrapper.find("[data-testid='composer-emoji']").exists()).toBe(true);
    });

    test("on a phone the \"+\" opens as a bottom sheet, off a phone as a menu beside it", async () => {
        const tray = createAttachments(harness().dependencies).trayFor(place, place);
        const phone = mountComposer({
            props: { title: "Anna Reyes", tray },
            attachTo: document.body,
            global: { provide: { [gifsKey as symbol]: fakeGifs(), ...providedSession({ isPhone: true }) } }
        });

        await phone.get("[data-testid='composer-add']").trigger("click");
        await nextTick();

        expect(document.querySelector("[data-testid='scrim']")).not.toBeNull();
        expect(document.querySelector("[data-testid='sheet'] [role='menu']")).not.toBeNull();
        phone.unmount();
        document.body.replaceChildren();

        const { wrapper } = gifTray();
        await wrapper.get("[data-testid='composer-add']").trigger("click");
        await nextTick();
        expect(document.querySelector("[data-testid='scrim']")).toBeNull();
        expect(document.querySelector("[role='menu'] .chat-menu")).not.toBeNull();
    });

    test("Photo or file opens the file chooser", async () => {
        const { wrapper } = gifTray();
        const input = wrapper.get("[data-testid='composer-file-input']").element as HTMLInputElement;
        const click = jest.spyOn(input, "click").mockImplementation(() => undefined);

        await wrapper.get("[data-testid='composer-add']").trigger("click");
        await nextTick();
        document.querySelector<HTMLElement>("[data-key='file']")?.click();

        expect(click).toHaveBeenCalledTimes(1);
    });

    test("a GIF picked waits above the box, playing KLIPY's media, ready to send with or without words; a second pick replaces it", async () => {
        const { wrapper, tray } = gifTray();
        await wrapper.get("[data-testid='composer-add']").trigger("click");
        await nextTick();
        document.querySelector<HTMLElement>("[data-key='gif']")?.click();
        await flushPromises();
        expect(document.querySelector("[data-testid='gif-picker']")).not.toBeNull();

        tray.stageGif(result("first"));
        tray.stageGif(result("second"));
        await nextTick();

        const staged = wrapper.get("[data-testid='composer-gif']");
        expect(staged.get("video").attributes("src")).toBe("https://static.klipy.com/ii/md/second.mp4");
        expect(staged.get("video").attributes("poster")).toBe("https://static.klipy.com/ii/md/second.jpg");
        expect(staged.get("[data-testid='composer-gif-badge']").text()).toBe("GIF");
        expect(wrapper.get("[data-testid='composer-send']").classes()).toContain("is-ready");

        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("send")).toEqual([[""]]);
    });

    test("removing the staged GIF clears it and the box has nothing to send", async () => {
        const { wrapper, tray } = gifTray();
        tray.stageGif(result("first"));
        await nextTick();

        await wrapper.get("[data-testid='composer-gif-remove']").trigger("click");

        expect(tray.gif).toBeNull();
        expect(wrapper.find("[data-testid='composer-gif']").exists()).toBe(false);
        expect(wrapper.get("[data-testid='composer-send']").classes()).not.toContain("is-ready");
    });

    // The remove is the icon button's small close in its media tone, on the GIF's scrim; the
    // composer only places it at the GIF's top right, and its size and colours are the part's.
    test("the staged GIF's remove is the small media close, placed on the GIF's top right by the composer", async () => {
        const { wrapper, tray } = gifTray();
        tray.stageGif(result("first"));
        await nextTick();

        const classes = wrapper.get("[data-testid='composer-gif-remove']").classes();
        expect(classes).toContain("is-sm");
        expect(classes).toContain("is-media");
        const place = /\.chat-composer-gif-remove\s*\{([^}]*)\}/.exec(composerStyle())?.[1] ?? "";
        expect(place).toMatch(/position: absolute;/);
        expect(place).toMatch(/top: 6px;/);
        expect(place).toMatch(/right: 6px;/);
        expect(place).not.toMatch(/\b(width|height|color|background):/);
    });

    test("removing the staged GIF puts focus in the message box, not on the page", async () => {
        const { wrapper, tray } = gifTray();
        tray.stageGif(result("first"));
        await nextTick();

        await wrapper.get("[data-testid='composer-gif-remove']").trigger("click");

        expect(document.activeElement).toBe(editorOf(wrapper));
    });

    test("returning to a tray after GIFs were turned off removes its GIF and explains why", async () => {
        const gifs = fakeGifs();
        const { wrapper, tray } = gifTray(gifs);
        tray.stageGif(result("first"));
        const other = createAttachments(harness().dependencies).trayFor("other", "other");
        await wrapper.setProps({ tray: other });
        gifs.turnOff();
        await nextTick();
        expect(tray.gif).not.toBeNull();

        await wrapper.setProps({ tray });
        expect(tray.gif).toBeNull();
        expect(tray.notice).toContain("turned off");
        expect(other.notice).toBeNull();
    });

    test("a GIF waiting to go leaves the tray when GIFs are turned off, with a line saying so", async () => {
        const gifs = fakeGifs();
        const { wrapper, tray } = gifTray(gifs);
        tray.stageGif(result("first"));
        await nextTick();
        expect(wrapper.find("[data-testid='composer-gif']").exists()).toBe(true);

        gifs.turnOff();
        await flushPromises();

        expect(tray.gif).toBeNull();
        expect(wrapper.find("[data-testid='composer-gif']").exists()).toBe(false);
        expect(tray.notice).toContain("turned off");
    });

    test("GIFs refused as off hide the \"+\" and close the picker at once", async () => {
        const gifs = fakeGifs();
        const { wrapper } = gifTray(gifs);
        await wrapper.get("[data-testid='composer-add']").trigger("click");
        await nextTick();
        document.querySelector<HTMLElement>("[data-key='gif']")?.click();
        await flushPromises();

        gifs.turnOff();
        await flushPromises();

        expect(document.querySelector("[data-testid='gif-picker']")).toBeNull();
        expect(wrapper.find("[data-testid='composer-add']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='composer-attach']").exists()).toBe(true);
    });

    test("the staged GIF's still is drawn with no referrer where motion is reduced", async () => {
        const original = window.matchMedia;
        window.matchMedia = ((query: string) => ({ matches: query.includes("reduced-motion"), addEventListener: () => undefined, removeEventListener: () => undefined })) as unknown as typeof window.matchMedia;
        try {
            const { wrapper, tray } = gifTray();
            tray.stageGif(result("first"));
            await nextTick();

            const still = wrapper.get("[data-testid='composer-gif'] img");
            expect(still.attributes("src")).toBe("https://static.klipy.com/ii/md/first.jpg");
            expect(still.attributes("referrerpolicy")).toBe("no-referrer");
            expect(wrapper.find("[data-testid='composer-gif'] video").exists()).toBe(false);
        }
        finally {
            window.matchMedia = original;
        }
    });
});

// The note above the box while the other person of a direct message is Busy: it says what sending
// does, names her, is the chat's one soft inline notice in the composer's flow, and fades only
// with her revision, so a room switch draws it as state. It reads the status store's own answer, so it shows exactly while her faces draw Busy.
describe("the composer's Busy note", () => {
    const cindy = "c1d1c1d1-0000-4000-8000-000000000000";
    const grace = "a9ace000-0000-4000-8000-000000000000";
    const ben = "b0000000-0000-4000-8000-000000000000";
    const person = (alias: string, nick: string): ChatPerson => ({ person_alias_guid: alias, nick_name: nick, last_name: "Ames", avatar_url: null });

    /** Noon on the viewer's own clock, so the end's words read as a person reads them. */
    const noon = new Date(2026, 10, 10, 12, 0);
    const threePm = new Date(2026, 10, 10, 15, 0);

    // Drawn with Vue's own transition, so an entering or leaving note carries its classes.
    function mountWith(store: StatusStore, props: Record<string, unknown>): VueWrapper {
        return mountComposer({ props: { title: "Cindy Ames", ...props }, attachTo: document.body, global: { provide: store.provide, stubs: { transition: false } } });
    }

    function noteOf(wrapper: VueWrapper): HTMLElement | null {
        return wrapper.element.querySelector<HTMLElement>("[data-testid='composer-busy-note']");
    }

    /** What the line draws, part by part, as a person reads it. */
    function partsOf(wrapper: VueWrapper): string[] {
        return [...noteOf(wrapper)?.querySelectorAll<HTMLElement>("[data-part]") ?? []].map(part => `${part.dataset.part}:${(part.textContent ?? "").replace(/\s+/g, " ")}`);
    }

    /** The sentence the box is described by, or null for none. */
    function describedBy(wrapper: VueWrapper): string | null {
        const id = editorOf(wrapper).getAttribute("aria-describedby");
        return id ? (document.getElementById(id)?.textContent ?? "").replace(/\s+/g, " ") : null;
    }

    /** Whether the note is gone or going: its sentence no longer describes the box, and it is fading or removed. */
    function isGoing(wrapper: VueWrapper): boolean {
        const note = noteOf(wrapper);
        return describedBy(wrapper) === null && (note === null || note.classList.contains("chat-note-leave-active"));
    }

    function transitionClasses(wrapper: VueWrapper): string[] {
        return [...wrapper.element.querySelectorAll("*")].flatMap(element => [...element.classList].filter(name => /^chat-note-(enter|leave|appear)-/.test(name)));
    }

    beforeEach(() => {
        jest.useFakeTimers();
        jest.setSystemTime(noon);
    });

    afterEach(() => {
        jest.useRealTimers();
        document.body.replaceChildren();
    });

    test("says nothing of her once a time is chosen, since the message goes then and not while she is Busy", async () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, busyNow(threePm))]);
        const later = { label: "Send later", lead: "Sends", at: null as string | null, now: () => "2026-11-10T12:00" };
        const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy"), later });
        expect(noteOf(wrapper)).not.toBeNull();

        await wrapper.setProps({ later: { ...later, at: "2026-11-11T09:00" } });
        expect(describedBy(wrapper)?.replace(/\u202f/g, " ")).toBe("Sends tomorrow, Wed, Nov 11 at 9:00 AM");
        jest.advanceTimersByTime(1000);
        await nextTick();
        expect(noteOf(wrapper) === null || noteOf(wrapper)!.classList.contains("chat-note-leave-active")).toBe(true);
    });

    test("names her, her end and that she won't be notified, in parts the line shortens one at a time", () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, busyNow(threePm))]);

        const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy") });

        expect(partsOf(wrapper)).toEqual(["name:Cindy", "fixed: is busy", "until: until 3:00 PM", "fixed: and won't be notified."]);
        expect(describedBy(wrapper)).toBe("Cindy is busy until 3:00 PM and won't be notified.");
    });

    // Past the viewer's midnight her end is today: the store's midnight wake moves her revision,
    // and the line reads its new words in place, with no fade.
    test("at the viewer's midnight, until tomorrow, 8:00 AM reads until 8:00 AM in place", async () => {
        jest.setSystemTime(new Date(2026, 10, 10, 23, 59, 30));
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, busyNow(new Date(2026, 10, 11, 8, 0)))]);
        const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy") });
        expect(describedBy(wrapper)).toBe("Cindy is busy until tomorrow, 8:00 AM and won't be notified.");

        jest.advanceTimersByTime(31_000);
        await nextTick();

        expect(describedBy(wrapper)).toBe("Cindy is busy until 8:00 AM and won't be notified.");
        expect(partsOf(wrapper)).toContain("until: until 8:00 AM");
        expect(transitionClasses(wrapper)).toEqual([]);
    });

    test("a long name until tomorrow, and a Busy with no end, in their own words", () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        const alexandrina = "a1e1a1e1-0000-4000-8000-000000000000";
        store.store.told([told(alexandrina, busyNow(new Date(2026, 10, 11, 8, 0)), "Alexandrina-Josephine"), told(grace, busyNow(null), "Grace")]);

        const long = mountWith(store, { busyPerson: person(alexandrina, "Alexandrina-Josephine") });
        const open = mountWith(store, { busyPerson: person(grace, "Grace") });

        expect(describedBy(long)).toBe("Alexandrina-Josephine is busy until tomorrow, 8:00 AM and won't be notified.");
        expect(partsOf(open)).toEqual(["name:Grace", "fixed: is busy", "fixed: and won't be notified."]);
        expect(describedBy(open)).toBe("Grace is busy and won't be notified.");
    });

    test("reads her end from what the store draws, never from the tip's words", () => {
        const faceStatus: FaceStatus = { state: "busy", label: ", busy until noon", tip: "Busy until noon", busyUntil: threePm.getTime(), revision: 3 };
        const provide = { [presenceStatusKey as symbol]: { statusOf: () => faceStatus, register: () => () => undefined } };

        const wrapper = mountComposer({ props: { busyPerson: person(cindy, "Cindy") }, attachTo: document.body, global: { provide } });

        expect(describedBy(wrapper)).toBe("Cindy is busy until 3:00 PM and won't be notified.");
    });

    test("is not drawn for someone Online, someone the store says nothing of, a group or a channel", () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, onlineNow())]);

        for (const props of [{ busyPerson: person(cindy, "Cindy") }, { busyPerson: person(ben, "Ben") }, {}, { isChannel: true }]) {
            const wrapper = mountWith(store, props);
            expect(noteOf(wrapper)).toBeNull();
            expect(editorOf(wrapper).hasAttribute("aria-describedby")).toBe(false);
        }
    });

    // A block or the switch going off hides her from every face at once, and the note goes with
    // them, fading as her badges do.
    test("is not drawn for someone the viewer blocked, nor with online status switched off, and goes at once with her faces for each", async () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, busyNow(threePm))]);
        const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy") });
        expect(noteOf(wrapper)).not.toBeNull();

        // a block decided before her Busy, so the unblock draws her Busy again
        const blockedAt = (Date.now() - 1000) * 1000;
        store.blocked.add(cindy);
        store.store.blockChanged([cindy], blockedAt);
        await nextTick();
        expect(isGoing(wrapper)).toBe(true);
        expect(noteOf(mountWith(store, { busyPerson: person(cindy, "Cindy") }))).toBeNull();

        store.blocked.clear();
        store.store.blockChanged([cindy], blockedAt);
        await nextTick();
        expect(describedBy(wrapper)).toBe("Cindy is busy until 3:00 PM and won't be notified.");

        store.isOn.value = false;
        await nextTick();
        await nextTick();
        expect(isGoing(wrapper)).toBe(true);
        expect(noteOf(mountWith(store, { busyPerson: person(cindy, "Cindy") }))).toBeNull();
    });

    test("asks about her while it is mounted, as the open conversation's person", () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });

        const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy") });
        expect(store.store.watched()).toEqual([viewer, cindy]);

        wrapper.unmount();
        expect(store.store.watched()).toEqual([viewer]);
    });

    test("a room switch to someone Busy draws the note as state, and a switch away takes it at once", async () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, busyNow(threePm)), told(grace, busyNow(null), "Grace"), told(ben, onlineNow(), "Ben")]);
        const wrapper = mountWith(store, { busyPerson: person(ben, "Ben") });

        await wrapper.setProps({ busyPerson: person(cindy, "Cindy") });
        expect(noteOf(wrapper)).not.toBeNull();
        expect(transitionClasses(wrapper)).toEqual([]);

        await wrapper.setProps({ busyPerson: person(grace, "Grace") });
        expect(wrapper.findAll("[data-testid='composer-busy-note']")).toHaveLength(1);
        expect(describedBy(wrapper)).toBe("Grace is busy and won't be notified.");
        expect(transitionClasses(wrapper)).toEqual([]);

        await wrapper.setProps({ busyPerson: null });
        expect(noteOf(wrapper)).toBeNull();
    });

    test("fades in when her revision makes her Busy, and out when it ends her Busy", async () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, onlineNow())]);
        const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy") });
        expect(noteOf(wrapper)).toBeNull();

        store.store.told([told(cindy, busyNow(threePm, 1000))]);
        await nextTick();
        expect(noteOf(wrapper)).not.toBeNull();
        expect(transitionClasses(wrapper)).toContain("chat-note-enter-active");

        store.store.told([told(cindy, onlineNow(2000))]);
        await nextTick();
        expect(transitionClasses(wrapper)).toContain("chat-note-leave-active");
    });

    test("her end passing turns her Away, and the note fades out with her faces", async () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, busyNow(new Date(noon.getTime() + 60_000)))]);
        const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy") });
        expect(noteOf(wrapper)).not.toBeNull();

        jest.advanceTimersByTime(60_000);
        await nextTick();

        expect(store.store.statusOf(cindy)?.state).toBe("away");
        expect(transitionClasses(wrapper)).toContain("chat-note-leave-active");
    });

    test("is the box's description, read where the person types, and never a live region", () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, busyNow(threePm))]);

        const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy") });
        const note = noteOf(wrapper)!;
        const live = "[aria-live], [role='status'], [role='alert'], [role='log']";

        expect(describedBy(wrapper)).toBe("Cindy is busy until 3:00 PM and won't be notified.");
        // drawn for the eye alone: the sentence reaches a screen reader as the box's description only
        expect(note.getAttribute("aria-hidden")).toBe("true");
        expect(note.closest(live)).toBeNull();
        expect(note.querySelector(live)).toBeNull();
    });

    test("with two composers on the page, each box is described by its own note", () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, busyNow(threePm))]);

        const conversation = mountWith(store, { busyPerson: person(cindy, "Cindy") });
        const thread = mountWith(store, { busyPerson: person(cindy, "Cindy"), isThread: true });

        expect(editorOf(conversation).getAttribute("aria-describedby")).not.toBe(editorOf(thread).getAttribute("aria-describedby"));
        expect(describedBy(thread)).toBe("Cindy is busy until 3:00 PM and won't be notified.");
    });

    // Over a failure strip or a staged GIF the note stays on the composer's top edge: they open
    // inside the composer, under that edge, so the note rides up on them and never moves itself.
    test("stands on the composer's own top edge over a failure strip and a staged GIF, which open inside the composer", async () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(cindy, busyNow(threePm))]);
        const tray = createAttachments(harness().dependencies).trayFor("c1", "c1");
        const failure = { count: 1, reason: null, canRetry: true, localIds: ["k1"] };
        const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy"), sendFailure: failure, tray });
        tray.stageGif({ token: "t", slug: "s", title: "T", url: "https://static.klipy.com/ii/md/s.mp4", still: "https://static.klipy.com/ii/md/s.jpg", preview: { url: "https://static.klipy.com/ii/sm/s.webp", width: 200, height: 112 }, blur: null, width: 498, height: 280 });
        await nextTick();

        const note = noteOf(wrapper)!;
        // a child of the composer itself, so the composer's top edge is the one it stands on
        expect(note.parentElement).toBe(wrapper.element);
        for (const testId of ["composer-failed", "composer-gif"]) {
            const part = wrapper.get(`[data-testid='${testId}']`).element;
            expect(wrapper.element.contains(part)).toBe(true);
            expect(note.contains(part) || part.contains(note)).toBe(false);
        }
    });

    describe("its look", () => {
        // read with one line ending, whichever the checkout writes, so a rule naming two selectors matches
        const style = composerStyle().replace(/\r\n/g, "\n");
        const rule = (selector: string): string => new RegExp(`(?:^|\\n)${selector.replace(/\./g, "\\.")}\\s*\\{([^}]*)\\}`).exec(style)?.[1] ?? "";

        // One soft inline notice, the chat's own, not a line of its own make: it sits in the
        // composer's flow above the box, its edges the box's, at the secondary text size.
        test("is the inline notice, an info note in the composer's flow, at the secondary text size", () => {
            const store = createStatusStore({ isSeeded: false, clock: "page" });
            store.store.told([told(cindy, busyNow(threePm))]);
            const wrapper = mountWith(store, { busyPerson: person(cindy, "Cindy") });
            const note = noteOf(wrapper)!;

            expect(note.classList.contains("chat-set-note")).toBe(true);
            expect(note.dataset.kind).toBe("info");
            // a child of the composer, so its edges are the composer's padding, as the box's are
            expect(note.parentElement).toBe(wrapper.element);

            const look = rule(".chat-composer .chat-composer-note");
            expect(look).toMatch(/font-size: var\(--chat-fs-small\);/);
            expect(look).not.toMatch(/position: absolute|bottom: 100%|pointer-events/);
            expect(style).not.toMatch(/\.chat-composer\.is-(thread|phone) \.chat-composer-note\s*\{/);
            // the parts shorten on one line inside the notice's words
            const line = rule(".chat-composer-note-line");
            expect(line).toMatch(/display: flex;/);
            expect(line).toMatch(/min-width: 0;/);
            expect(line).toMatch(/overflow: hidden;/);
            expect(line).toMatch(/white-space: nowrap;/);
        });

        test("shortens the name first, then the time, and never 'is busy' or 'and won't be notified'", () => {
            const name = rule(".chat-composer-note-name");
            const until = rule(".chat-composer-note-until");
            const fixed = rule(".chat-composer-note-fixed");

            // The shrink factors sum past one, so flexbox hands out the whole overflow and the
            // overflow never cuts the end words; the name's weight is so much the heavier that the
            // time keeps every glyph until the name sits at its floor. A weight of a thousand
            // still cut the time early at a phone's width, measured.
            expect(name).toMatch(/flex: 0 1000000 auto;/);
            expect(until).toMatch(/flex: 0 1 auto;/);
            // no floor where the browser has no calc-size, and where it has one, a few letters capped
            // at the name's own width, so a short name is never padded
            expect(name).toMatch(/min-width: 0;\s*min-width: calc-size\(max-content, min\(size, 2\.4em\)\);/);
            expect(name).not.toMatch(/min-width: 2\.4em;/);
            expect(name).toMatch(/text-overflow: ellipsis;/);
            expect(until).toMatch(/min-width: 0;/);
            expect(until).toMatch(/text-overflow: ellipsis;/);
            expect(fixed).toMatch(/flex: none;/);
            expect(fixed).not.toMatch(/overflow|ellipsis/);
            // each space is its part's own text, kept by pre
            expect(name).toMatch(/white-space: pre;/);
            expect(fixed).toMatch(/white-space: pre;/);
        });

        test("only fades, over the fast state time, and nothing moves it", () => {
            expect(rule(".chat-note-enter-active,\n.chat-note-leave-active")).toMatch(/transition: opacity var\(--chat-t-fast\) var\(--chat-ease-state\);/);
            expect(rule(".chat-note-enter-from,\n.chat-note-leave-to")).toMatch(/opacity: 0;/);
            // the notice's own entrance rise is off, so a room switch draws it as state
            expect(rule(".chat-composer .chat-composer-note")).toMatch(/animation: none;/);
            expect(rule(".chat-composer .chat-composer-note")).not.toMatch(/transform|transition/);
        });
    });
});

// #region Formatting

// The Formatting button before Send opens a strip of format buttons over the box. Each button
// asks the box for the edit its shortcut makes, keeping the person's focus and selection in the
// box; the strip is one tab stop whose arrows move between its buttons.

/** Selects a stretch of the box's text. */
function selectInBox(wrapper: VueWrapper, start: number, end: number): void {
    selectText(editorOf(wrapper), start, end);
}

function formatButtons(wrapper: VueWrapper): HTMLButtonElement[] {
    return wrapper.findAll("[data-testid='composer-format-strip'] button").map(button => button.element as HTMLButtonElement);
}

describe("the Formatting button", () => {
    test("sits before Send, unpressed, with no strip shown", () => {
        const wrapper = mountComposer({ attachTo: document.body });

        const toggle = wrapper.get("[data-testid='composer-format']");
        expect(toggle.attributes("aria-label")).toBe("Formatting");
        expect(toggle.attributes("aria-pressed")).toBe("false");
        expect(toggle.element.nextElementSibling).toBe(wrapper.get("[data-testid='composer-send']").element);
        expect(wrapper.find("[data-testid='composer-format-strip']").exists()).toBe(false);
        wrapper.unmount();
    });

    test("pressed, shows the strip's buttons in order, each tip naming its shortcut", async () => {
        const wrapper = mountComposer({ attachTo: document.body });

        await wrapper.get("[data-testid='composer-format']").trigger("click");

        expect(wrapper.get("[data-testid='composer-format']").attributes("aria-pressed")).toBe("true");
        const strip = wrapper.get("[data-testid='composer-format-strip']");
        expect(strip.attributes("role")).toBe("toolbar");
        expect(strip.attributes("aria-label")).toBe("Formatting");
        expect(formatButtons(wrapper).map(button => button.getAttribute("aria-label"))).toEqual([
            "Bold", "Italic", "Strikethrough", "Code", "Code block", "Block quote", "Bulleted list", "Numbered list"
        ]);
        const tips = wrapper.findAllComponents(IconButton).filter(button => strip.element.contains(button.element)).map(button => button.props("tooltip") as string);
        expect(tips.map(tip => tip.replace(/\((?:Cmd|Ctrl)/, "(Mod"))).toEqual([
            "Bold (Mod+B)", "Italic (Mod+I)", "Strikethrough (Mod+Shift+X)", "Code (Mod+E)",
            "Code block (Mod+Shift+E)", "Block quote (Mod+Shift+9)", "Bulleted list (Mod+Shift+8)", "Numbered list (Mod+Shift+7)"
        ]);
        wrapper.unmount();
    });

    test("pressed again, takes the strip away", async () => {
        const wrapper = mountComposer({ attachTo: document.body });
        await wrapper.get("[data-testid='composer-format']").trigger("click");

        await wrapper.get("[data-testid='composer-format']").trigger("click");

        expect(wrapper.get("[data-testid='composer-format']").attributes("aria-pressed")).toBe("false");
        expect(wrapper.find("[data-testid='composer-format-strip']").exists()).toBe(false);
        wrapper.unmount();
    });

    test("stays open as the person moves to another conversation", async () => {
        const wrapper = mountComposer({ props: { conversationKey: "room-1" }, attachTo: document.body });
        await wrapper.get("[data-testid='composer-format']").trigger("click");

        await wrapper.setProps({ conversationKey: "room-2" });

        expect(wrapper.find("[data-testid='composer-format-strip']").exists()).toBe(true);
        wrapper.unmount();
    });

    test("is not drawn over a locked box, nor its strip", async () => {
        const wrapper = mountComposer({ attachTo: document.body });
        await wrapper.get("[data-testid='composer-format']").trigger("click");

        await wrapper.setProps({ isLocked: true });

        expect(wrapper.find("[data-testid='composer-format']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='composer-format-strip']").exists()).toBe(false);
        wrapper.unmount();
    });

    test("enters and leaves with the strips' height give-back", () => {
        const style = composerStyle();

        expect(composerSource()).toMatch(/<Transition name="chat-strip"[^>]*>\s*<div v-if="isFormatOpen"/);
        expect(style).toMatch(/\.chat-composer-format-wrap\.chat-strip-enter-active/);
        expect(style).toMatch(/\.chat-composer-format-wrap\.chat-strip-enter-from/);
    });
});

describe("the formatting strip", () => {
    test("a button formats the selection in the box", async () => {
        const wrapper = mountComposer({ attachTo: document.body });
        await type(wrapper, "say word now");
        await wrapper.get("[data-testid='composer-format']").trigger("click");
        selectInBox(wrapper, 4, 8);

        formatButtons(wrapper)[0].click();
        await nextTick();

        expect(boxText(wrapper)).toBe("say *word* now");
        expect(wrapper.emitted("update:text")?.slice(-1)).toEqual([["say *word* now"]]);
        wrapper.unmount();
    });

    test.each([
        [1, "say _word_ now"],
        [2, "say ~word~ now"],
        [3, "say `word` now"],
        [4, "```\nsay word now\n```"],
        [5, "> say word now"],
        [6, "- say word now"],
        [7, "1. say word now"]
    ])("button %i makes its format", async (index, expected) => {
        const wrapper = mountComposer({ attachTo: document.body });
        await type(wrapper, "say word now");
        await wrapper.get("[data-testid='composer-format']").trigger("click");
        selectInBox(wrapper, 4, 8);

        formatButtons(wrapper)[index].click();
        await nextTick();

        // a code block takes whole lines, so it fences the line the selection is on
        expect(boxText(wrapper)).toBe(expected);
        wrapper.unmount();
    });

    test("a press keeps focus in the box", async () => {
        const wrapper = mountComposer({ attachTo: document.body });
        await type(wrapper, "say word now");
        await wrapper.get("[data-testid='composer-format']").trigger("click");
        editorOf(wrapper).focus();
        selectInBox(wrapper, 4, 8);

        const down = new MouseEvent("mousedown", { bubbles: true, cancelable: true });
        formatButtons(wrapper)[0].dispatchEvent(new MouseEvent("pointerdown", { bubbles: true, cancelable: true }));
        formatButtons(wrapper)[0].dispatchEvent(down);
        formatButtons(wrapper)[0].click();
        await nextTick();

        expect(down.defaultPrevented).toBe(true);
        expect(document.activeElement).toBe(editorOf(wrapper));
        wrapper.unmount();
    });

    test("is one tab stop, and the arrows move between its buttons", async () => {
        const wrapper = mountComposer({ attachTo: document.body });
        await wrapper.get("[data-testid='composer-format']").trigger("click");

        expect(formatButtons(wrapper).map(button => button.tabIndex)).toEqual([0, -1, -1, -1, -1, -1, -1, -1]);

        formatButtons(wrapper)[0].focus();
        formatButtons(wrapper)[0].dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowRight", bubbles: true, cancelable: true }));
        await nextTick();
        expect(document.activeElement).toBe(formatButtons(wrapper)[1]);
        expect(formatButtons(wrapper).map(button => button.tabIndex)).toEqual([-1, 0, -1, -1, -1, -1, -1, -1]);

        formatButtons(wrapper)[1].dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowLeft", bubbles: true, cancelable: true }));
        formatButtons(wrapper)[0].dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowLeft", bubbles: true, cancelable: true }));
        await nextTick();
        expect(document.activeElement).toBe(formatButtons(wrapper)[7]);

        formatButtons(wrapper)[7].dispatchEvent(new KeyboardEvent("keydown", { key: "Home", bubbles: true, cancelable: true }));
        await nextTick();
        expect(document.activeElement).toBe(formatButtons(wrapper)[0]);
        wrapper.unmount();
    });

    // A row people tap while typing: the small round close at a 24px pitch let a finger's 44px
    // reach land on the next format, so the tools are the chat's toolbar tools, and under a
    // finger they spread across the strip so no two reaches overlap.
    test("its tools are toolbar tools, spread across the strip under a finger", async () => {
        const wrapper = mountComposer({ attachTo: document.body });
        await wrapper.get("[data-testid='composer-format']").trigger("click");

        expect(formatButtons(wrapper).every(button => !button.classList.contains("is-sm"))).toBe(true);
        const style = composerStyle();
        expect(/\.chat-composer-format\s*\{[^}]*--chat-icon-btn-s:\s*28px;/.exec(style)).not.toBeNull();
        expect(/@media \(pointer: coarse\)\s*\{\s*\.chat-composer-format\s*\{[^}]*justify-content:\s*space-between;/.exec(style)).not.toBeNull();
        wrapper.unmount();
    });

    test("the Formatting button is disabled with the box's other buttons", () => {
        const wrapper = mountComposer({ props: { isDisabled: true }, attachTo: document.body });

        expect((wrapper.get("[data-testid='composer-format']").element as HTMLButtonElement).disabled).toBe(true);
        wrapper.unmount();
    });

    test("uses its own block quote mark, not the quote reply's", async () => {
        const wrapper = mountComposer({ attachTo: document.body });
        await wrapper.get("[data-testid='composer-format']").trigger("click");

        const quote = wrapper.findAllComponents(IconButton).find(button => button.props("label") === "Block quote");
        expect(quote?.props("icon")).toBe("blockquote");
        wrapper.unmount();
    });
});

/** The composer's whole source, for what jsdom cannot show: tips drawn on a rest, and transitions. */
function composerSource(): string {
    return readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs"), "utf8");
}

// #endregion Formatting

// While chat cannot reach its server, sending pauses: there is no queue, so Send, and Enter with it,
// does nothing, and the words typed stay in the box until chat is back. A message that already
// failed keeps its Try again, inert until then; the whole chat's strip says why.
describe("while chat cannot reach its server", () => {
    test("Send is disabled, Enter sends nothing, and the words stay", async () => {
        const told: string[] = [];
        const wrapper = mountComposer({
            props: { onSend: (body: string) => told.push(`send ${body}`) },
            global: { provide: providedSession({ connection: "offline" }) }
        });
        await type(wrapper, "hello");

        await wrapper.get("[data-testid='composer-input']").trigger("keydown", { key: "Enter" });
        await wrapper.get("form").trigger("submit");

        expect(told).toEqual([]);
        expect(wrapper.get("[data-testid='composer-send']").attributes("disabled")).toBeDefined();
        expect(boxText(wrapper)).toBe("hello");
    });

    test("Send looks as it does with an empty box, never in the church's fill, so it does not offer what it cannot do", async () => {
        const wrapper = mountComposer({ global: { provide: providedSession({ connection: "ourSide" }) } });
        await type(wrapper, "hello");

        expect(wrapper.get("[data-testid='composer-send']").classes()).not.toContain("is-ready");
    });

    test("the failed sends' strip keeps its Try again inert until chat is back, when it works", async () => {
        const failure = { count: 1, reason: null, canRetry: true, localIds: ["k1"] };
        const paused = mountComposer({ props: { sendFailure: failure }, global: { provide: providedSession({ connection: "ourSide" }), stubs: { transition: false } } });
        const inert = paused.get("[data-testid='composer-failed-retry']");
        expect(inert.attributes("disabled")).toBeDefined();
        await inert.trigger("click");
        expect(paused.emitted("retryFailed")).toBeUndefined();

        const back = mountComposer({ props: { sendFailure: failure }, global: { provide: providedSession({ connection: "ok" }), stubs: { transition: false } } });
        await back.get("[data-testid='composer-failed-retry']").trigger("click");
        expect(back.emitted("retryFailed")).toHaveLength(1);
    });
});

// A composer that can schedule: one prop gives it the clock, and a time chosen turns Enter and Send
// into scheduling. Without the prop the box is the one every conversation has.
describe("scheduling from the composer", () => {
    const tomorrow = "2026-12-16T09:00";

    function later(shape: Record<string, unknown> = {}): Record<string, unknown> {
        return { label: "Send later", lead: "Sends", at: null, now: () => "2026-12-15T16:40", ...shape };
    }

    function words(wrapper: VueWrapper, testId: string): string {
        return wrapper.get(`[data-testid='${testId}']`).text().replace(/\u202f/g, " ").replace(/\s+/g, " ");
    }

    test("draws no clock, no notice and the same foot where it is not given", () => {
        const wrapper = mountComposer();

        expect(wrapper.find("[data-testid='later-clock']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='composer-later']").exists()).toBe(false);
        expect(words(wrapper, "composer-hint")).toBe("Enter to send, Shift + Enter for a new line");
    });

    test("draws the clock between Formatting and Send, and sends as ever with no time chosen", async () => {
        const wrapper = mountComposer({ props: { later: later() } });
        const order = wrapper.findAll("form button").map(one => one.attributes("data-testid"));

        expect(order.slice(-3)).toEqual(["composer-format", "later-clock", "composer-send"]);
        await type(wrapper, "hello");
        await wrapper.get("form").trigger("submit");
        expect(wrapper.emitted("send")).toEqual([["hello"]]);
        expect(wrapper.emitted("schedule")).toBeUndefined();
    });

    test("says the time chosen over the box, describes the box by it, and its foot says what Enter does", () => {
        const wrapper = mountComposer({ props: { later: later({ lead: "Posts", tail: "in Prayer Requests", at: tomorrow }) } });

        expect(words(wrapper, "composer-later-words")).toBe("Posts tomorrow, Wed, Dec 16 at 9:00 AM in Prayer Requests");
        expect(editorOf(wrapper).getAttribute("aria-describedby")).toBe(wrapper.get("[data-testid='composer-later-words']").attributes("id"));
        expect(words(wrapper, "composer-hint")).toBe("Enter to schedule, Shift + Enter for a new line");
        expect(wrapper.get("[data-testid='composer-send']").attributes("aria-label")).toBe("Schedule");
    });

    test("a locked schedule offers only Try again and Stop without a typing hint", async () => {
        const retry = { again: jest.fn(), stop: jest.fn() };
        const wrapper = mountComposer({ props: { isDisabled: true, later: later({ at: tomorrow, error: "Couldn't confirm this message.", retry }) } });
        const actions = wrapper.get("[data-testid='composer-later']").findAll("button");
        expect(actions.map(button => button.text())).toEqual(["Try again", "Stop"]);
        await actions[0].trigger("click");
        await actions[1].trigger("click");
        expect(retry.again).toHaveBeenCalledTimes(1);
        expect(retry.stop).toHaveBeenCalledTimes(1);
        expect(wrapper.find("[data-testid='composer-hint']").exists()).toBe(false);
    });

    test("marks the notice with a clock", () => {
        const wrapper = mountComposer({ props: { later: later({ at: tomorrow }) } });

        expect(wrapper.findComponent(InlineNotice).props("note")).toMatchObject({ kind: "info", icon: "clock" });
        expect(wrapper.get("[data-testid='composer-later'] circle").attributes("r")).toBe("9");
    });

    test("leaves the date out of tomorrow on a phone", () => {
        const wrapper = mountComposer({ props: { later: later({ at: tomorrow }) }, global: { provide: providedSession({ isPhone: true }) } });

        expect(words(wrapper, "composer-later-words")).toBe("Sends tomorrow at 9:00 AM");
    });

    test("schedules the words for that time, and keeps them until the owner has its answer", async () => {
        const wrapper = mountComposer({ props: { later: later({ at: tomorrow }) } });
        await type(wrapper, "hello");
        await wrapper.get("form").trigger("submit");

        expect(wrapper.emitted("schedule")).toEqual([["hello", tomorrow]]);
        expect(wrapper.emitted("send")).toBeUndefined();
        expect(boxText(wrapper)).toBe("hello");
    });

    test("holds the schedule as it holds a send: no words, no server, or the owner holding it", async () => {
        const empty = mountComposer({ props: { later: later({ at: tomorrow }) } });
        await empty.get("form").trigger("submit");
        expect(empty.emitted("schedule")).toBeUndefined();

        const offline = mountComposer({ props: { text: "hello", later: later({ at: tomorrow }) }, global: { provide: providedSession({ connection: "offline" }) } });
        await offline.get("form").trigger("submit");
        expect(offline.emitted("schedule")).toBeUndefined();

        const held = mountComposer({ props: { text: "hello", isSendHeld: true, later: later({ at: tomorrow }) } });
        await held.get("form").trigger("submit");
        expect(held.emitted("schedule")).toBeUndefined();
        expect(held.emitted("sendHeld")).toHaveLength(1);
    });

    test("never schedules words over the limit", async () => {
        const wrapper = mountComposer({ props: { text: "hello", maxLength: 3, later: later({ at: tomorrow }) } });
        await wrapper.get("form").trigger("submit");

        expect(wrapper.emitted("schedule")).toBeUndefined();
        expect(wrapper.emitted("overLimit")).toEqual([[3]]);
    });

    test("schedules nothing while no time may be chosen, so what words cannot carry is never dropped", async () => {
        const wrapper = mountComposer({ props: { text: "hello", later: later({ at: tomorrow, unavailable: "Only words can be scheduled." }) } });
        await wrapper.get("form").trigger("submit");

        expect(wrapper.emitted("schedule")).toBeUndefined();
        expect(wrapper.emitted("send")).toBeUndefined();
        expect(wrapper.get("[data-testid='composer-send']").attributes("disabled")).toBeDefined();
    });

    test("Clear asks the owner to take the time back and puts the person in the box", async () => {
        const wrapper = mountComposer({ props: { later: later({ at: tomorrow }) }, attachTo: document.body });
        await wrapper.get("[data-testid='composer-later-clear']").trigger("click");
        await flushPromises();

        expect(wrapper.emitted("update:laterAt")).toEqual([[null]]);
        expect(document.activeElement).toBe(editorOf(wrapper));
        wrapper.unmount();
    });

    test("tells a time picked and puts the person in the box, where Enter schedules", async () => {
        const wrapper = mountComposer({ props: { later: later() }, attachTo: document.body });
        (wrapper.get("[data-testid='later-clock']").element as HTMLElement).click();
        await flushPromises();
        document.querySelector<HTMLElement>("[role='menu'] [data-key='tomorrow']")!.click();
        await flushPromises();

        expect(wrapper.emitted("update:laterAt")).toEqual([[tomorrow]]);
        expect(document.activeElement).toBe(editorOf(wrapper));
        wrapper.unmount();
    });
});

test("a locked scheduled box rejects a late input event", async () => {
    const later = { label: "Send later", lead: "Sends", at: "2027-01-03T09:00", now: () => "2027-01-02T12:00" };
    const wrapper = mountComposer({ props: { text: "Submitted", later, isDisabled: true } });
    expect(wrapper.get("[data-testid='composer-send']").classes()).not.toContain("is-ready");
    await type(wrapper, "Late input");
    expect(wrapper.emitted("update:text")).toBeUndefined();
    expect(boxText(wrapper)).toBe("Submitted");
    wrapper.unmount();
});

test("checks the chosen time again before scheduling", async () => {
    let now = "2027-01-02T12:00";
    const later = { label: "Send later", lead: "Sends", at: "2027-01-03T09:00", now: () => now };
    const wrapper = mountComposer({ props: { text: "Still here", later } });
    now = "2027-01-03T09:01";
    await wrapper.get("form").trigger("submit");
    expect(wrapper.emitted("schedule")).toBeUndefined();
    expect(wrapper.get("[data-testid='composer-later']").text()).toContain("Pick a time at least two minutes from now.");
    expect(boxText(wrapper)).toBe("Still here");
    wrapper.unmount();
});

test("a restored time in the past asks for a new time immediately", () => {
    const later = { label: "Send later", lead: "Sends", at: "2027-01-03T09:00", now: () => "2027-01-03T09:01" };
    const wrapper = mountComposer({ props: { text: "Still here", later } });
    expect(wrapper.get("[data-testid='composer-later']").text()).toContain("Pick a time at least two minutes from now.");
    wrapper.unmount();
});

describe("formatting at the caret", () => {
    const text = "*word* [plan](https://example.org) https://example.net";

    async function at(before: string): Promise<VueWrapper> {
        const w = mountComposer({ attachTo: document.body, props: { text } });
        editorOf(w).focus();
        selectText(editorOf(w), text.indexOf(before) + before.length);
        await nextTick();
        return w;
    }

    test("the open button and current tool stay pressed until the mark comes off", async () => {
        const w = await at("*wo");
        const toggle = w.get("[data-testid='composer-format']");
        await toggle.trigger("click");
        expect(toggle.classes()).toContain("is-open");
        expect(toggle.attributes("aria-pressed")).toBe("true");
        const [bold, italic] = formatButtons(w);
        expect(bold.classList.contains("is-open")).toBe(true);
        expect(bold.getAttribute("aria-pressed")).toBe("true");
        expect(italic.getAttribute("aria-pressed")).toBe("false");
        bold.click();
        await nextTick();
        expect(boxText(w)).toBe("word [plan](https://example.org) https://example.net");
        expect(bold.getAttribute("aria-pressed")).toBe("false");
        await toggle.trigger("click");
        expect(toggle.classes()).not.toContain("is-open");
        w.unmount();
    });

    test.each([
        ["run ```cmd``` now", "run cmd now"],
        ["```js\none\ntwo\nthree\n```", "one\ntwo\nthree"]
    ])("the active code block tool removes the whole block around the caret in %s", async (text, plain) => {
        const w = mountComposer({ attachTo: document.body, props: { text } });
        await w.get("[data-testid='composer-format']").trigger("click");
        selectText(editorOf(w), text.search(/two|cmd/) + 1);
        await nextTick();
        const tool = formatButtons(w)[4];
        expect(tool.getAttribute("aria-pressed")).toBe("true");
        tool.click();
        await nextTick();
        expect(boxText(w)).toBe(plain);
        expect(tool.getAttribute("aria-pressed")).toBe("false");
        w.unmount();
    });

    test("a bare link has no row", async () => {
        const w = await at(" https://exam");
        expect(w.find("[data-testid='link-address']").exists()).toBe(false);
        w.unmount();
    });

    test.each(["Enter", "Escape", "invalid", "remove", "blur"])("a labelled address handles %s without sending or cancelling", async action => {
        const w = await at("[pl");
        const input = w.get<HTMLInputElement>("[data-testid='link-address']");
        input.element.focus();
        expect(input.element.value).toBe("https://example.org");
        await input.setValue(action === "invalid" ? "ftp://example.net" : "https://rockchat.app/page/3");
        if (action === "remove") {
            await w.get("[aria-label='Remove link']").trigger("click");
        }
        else if (action === "blur") {
            input.element.blur();
            await nextTick();
        }
        else {
            await input.trigger("keydown", { key: action === "Escape" ? action : "Enter" });
        }
        if (action === "invalid") {
            expect(input.attributes("aria-invalid")).toBe("true");
            expect(w.text()).toContain("Use an address that starts with https://");
        }
        const expected = action === "remove" ? "plan" : action === "Enter" || action === "blur"
            ? "[plan](https://rockchat.app/page/3)" : "[plan](https://example.org)";
        expect(boxText(w)).toBe("*word* " + expected + " https://example.net");
        expect(w.emitted("send")).toBeUndefined();
        expect(w.emitted("cancelQuote")).toBeUndefined();
        if (action === "blur") {
            expect(document.activeElement).toBe(document.body);
        }
        else if (action !== "invalid") {
            expect(document.activeElement).toBe(editorOf(w));
        }
        w.unmount();
    });
});

test.each(["send", "schedule"])("an address still in its field is taken before %s, and one that is no address stops it", async action => {
    const w = mountComposer({ attachTo: document.body, props: {
        text: "[plan](https://example.org/old)",
        later: action === "schedule" ? { label: "Send later", lead: "Sends", at: "2030-01-01T09:00", now: () => "2029-12-31T12:00" } : undefined
    } });
    editorOf(w).focus();
    selectText(editorOf(w), 3);
    await nextTick();
    const address = w.get<HTMLInputElement>("[data-testid='link-address']");
    address.element.focus();
    // The draft is still being written, so another tab's must not replace it.
    expect(w.emitted("blur")).toBeUndefined();

    await address.setValue("ftp://example.org/new");
    await w.get("form").trigger("submit");
    expect(w.emitted(action)).toBeUndefined();
    expect(address.attributes("aria-invalid")).toBe("true");

    await address.setValue("https://example.org/new");
    await w.get("form").trigger("submit");
    expect(w.emitted(action)?.[0][0]).toBe("[plan](https://example.org/new)");
    w.unmount();
});

test.each(["", "Hello "])("a composing word after %s enables Send and reaches the owner before blur", async prefix => {
    const w = mountComposer({ attachTo: document.body, props: { text: prefix } });
    const el = editorOf(w);
    el.dispatchEvent(new CompositionEvent("compositionstart"));
    el.textContent = prefix + "there";
    el.dispatchEvent(new InputEvent("input", { isComposing: true }));
    await nextTick();
    expect(w.emitted("update:text")?.at(-1)).toEqual([prefix + "there"]);
    expect(w.get("[data-testid='composer-send']").attributes("disabled")).toBeUndefined();
    await w.get("form").trigger("submit");
    expect(w.emitted("send")).toEqual([[prefix + "there"]]);
    w.unmount();
});

test("over the limit Enter keeps undo available", async () => {
    const w = mountComposer({ attachTo: document.body, props: { maxLength: 1 } });
    const el = editorOf(w);
    el.focus();
    typeText(el, "ab");
    await nextTick();
    el.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter" }));
    expect(w.emitted("overLimit")).toEqual([[1]]);
    el.dispatchEvent(new KeyboardEvent("keydown", { key: "z", ctrlKey: true }));
    expect(boxText(w)).toBe("");
    w.unmount();
});
