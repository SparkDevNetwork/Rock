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
// The box holding a message the person's own AI prepared, mounted: its words are held until the person
// goes into the box themselves, and its strip says who wrote them and who can read them.
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import AiBox from "../../../../../src/Communication/Chat/ChatShell/components/aiBox.partial.obs";
import AiWaiting from "../../../../../src/Communication/Chat/ChatShell/components/aiWaiting.partial.obs";
import { goneWords } from "../../../../../src/Communication/Chat/ChatShell/aiWords.partial";
import { preparedMessage } from "../aiShapes";
import { computerOf, providedSession } from "../sessionShapes";
import { shellFolder, styleRules } from "../statusStore";

let wrapper: VueWrapper | null = null;

const now = Date.parse("2026-12-21T15:02:10Z");

function mountBox(props: Record<string, unknown> = {}, isPhone = false): VueWrapper {
    wrapper = mount(AiBox, {
        global: { provide: providedSession({ isPhone, computer: computerOf() }) },
        props: { message: preparedMessage(), text: "Setup starts at 8.", now, isChannel: true, ...props },
        attachTo: document.body
    });
    return wrapper;
}

function strip(w: VueWrapper): string {
    return w.get("[data-testid='your-ai-strip']").text().replace(/\s+/g, " ").trim();
}

const editor = (w: VueWrapper): ReturnType<VueWrapper["get"]> => w.get("[data-testid='composer-input']");

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

/** Drags a file over a part and drops it, and answers whether each was kept from the browser. */
function dropFile(target: Element, types = ["Files"]): boolean[] {
    return ["dragover", "drop"].map(name => {
        const event = new Event(name, { bubbles: true, cancelable: true });
        const files = types.includes("Files") ? [new File(["hello"], "note.txt")] : [];
        Object.defineProperty(event, "dataTransfer", { value: { types, files: name === "drop" ? files : [] } });
        target.dispatchEvent(event);
        return event.defaultPrevented;
    });
}

// Only words go with this message, so a file dropped on it is refused, never left for the browser to open.
describe("a file dropped on the box", () => {
    test("is kept from the browser and refused once, on the strip and on the words", () => {
        const w = mountBox();

        expect(dropFile(w.get("[data-testid='your-ai-strip']").element)).toEqual([true, true]);
        expect(w.emitted("filesRefused")).toHaveLength(1);
        dropFile(w.get("[data-testid='composer-send']").element);
        expect(w.emitted("filesRefused")).toHaveLength(2);
    });

    test("words dragged over the strip are left alone", () => {
        const w = mountBox();

        expect(dropFile(w.get("[data-testid='your-ai-strip']").element, ["text/plain"])).toEqual([false, false]);
        expect(w.emitted("filesRefused")).toBeUndefined();
    });
});

describe("the held box", () => {
    test("Enter and Send send nothing while it is held", async () => {
        const w = mountBox();

        await editor(w).trigger("keydown", { key: "Enter" });
        await w.get("form").trigger("submit");

        expect(w.emitted("send")).toBeUndefined();
    });

    test("focus put in the box by the page is not the person going into it", async () => {
        const w = mountBox();

        (editor(w).element as HTMLElement).focus();
        await nextTick();

        expect(w.emitted("engage")).toBeUndefined();
    });

    test("a click on the words is, and one on the buttons beside them is not", async () => {
        const w = mountBox();

        await w.get("[data-testid='composer-send']").trigger("click");
        expect(w.emitted("engage")).toBeUndefined();

        await editor(w).trigger("click");
        expect(w.emitted("engage")).toHaveLength(1);
    });

    test("Tab into the words is too", async () => {
        const w = mountBox();

        document.body.dispatchEvent(new KeyboardEvent("keydown", { key: "Tab", bubbles: true }));
        (editor(w).element as HTMLElement).focus();
        await nextTick();

        expect(w.emitted("engage")).toHaveLength(1);
    });

    test("once let go, Enter sends the words in the box", async () => {
        const w = mountBox({ isHeld: false });

        await editor(w).trigger("keydown", { key: "Enter" });

        expect(w.emitted("send")).toEqual([["Setup starts at 8."]]);
    });

    test("fades at its foot while words wait below, until the last is reached", async () => {
        const w = mountBox();
        await nextTick();
        const scroller = w.get(".cm-scroller").element as HTMLElement;
        Object.defineProperties(scroller, { scrollHeight: { value: 474 }, clientHeight: { value: 300 } });

        await w.get(".cm-scroller").trigger("scroll");
        expect(w.get(".chat-ed-host").classes()).toContain("has-more-below");

        scroller.scrollTop = 100;
        await w.get(".cm-scroller").trigger("scroll");
        expect(w.get(".chat-ed-host").classes()).toContain("has-more-below");

        scroller.scrollTop = 174;
        await w.get(".cm-scroller").trigger("scroll");
        expect(w.get(".chat-ed-host").classes()).not.toContain("has-more-below");
    });

    test("the paperclip and the clock are greyed, as only words can go", () => {
        const w = mountBox();

        expect(w.findAll("input[type='file']")).toHaveLength(0);
        const greyed = w.findAll("button[aria-disabled='true'], button:disabled").map(button => button.attributes("aria-label") ?? "");
        expect(greyed.some(label => /attach|file/i.test(label))).toBe(true);
        expect(greyed.some(label => /later/i.test(label))).toBe(true);
    });
});

describe("the strip", () => {
    test("says whom it is for, who wrote it and who can read it", () => {
        expect(strip(mountBox())).toContain("Ready to send to Volunteer Team");
        expect(strip(wrapper!)).toContain("Written by Claude Code 2 minutes ago. 42 members can read it.");
        expect(wrapper!.get("[data-testid='your-ai-audience']").text()).toBe("42 members can read it.");
    });

    test("names the one person a direct message is for", () => {
        const message = preparedMessage({ conversationName: "Marcus Webb", audience: { kind: "person" } });
        expect(strip(mountBox({ message, firstName: "Marcus" }))).toContain("Only Marcus will see it.");
    });

    test("says the person's own draft is kept, only when there is one", async () => {
        const w = mountBox();
        expect(strip(w)).not.toContain("draft");

        await w.setProps({ isDraftKept: true });
        expect(strip(w)).toContain("Your draft is kept.");
    });

    test("on a phone says to tap the box", () => {
        expect(strip(mountBox({}, true))).toContain("Tap the box to check it, then Send.");
    });

    test("one that is gone says so and closes, with nothing to send", async () => {
        const w = mountBox({ ended: goneWords, text: "" });

        expect(strip(w)).toContain("This message is no longer available");
        expect(strip(w)).toContain("Ask your AI to prepare it again.");
        await w.get("[data-testid='your-ai-discard']").trigger("click");
        expect(w.emitted("discard")).toHaveLength(1);
        expect(w.get("[data-testid='your-ai-discard']").text()).toBe("Close");
    });

    test("one that can't be sent any more keeps the words to copy, with its reason in the strip alone", () => {
        const reason = "Only leaders and chat admins can post here.";
        const w = mountBox({ ended: { title: "This message can't be sent", detail: reason }, text: "My own words", isDraftKept: true, lockedReason: reason, isLocked: true, refusal: reason });

        expect(strip(w)).toBe(`This message can't be sent${reason} Your draft is kept.Close`);
        expect(editor(w).text()).toBe("My own words");
        expect(editor(w).attributes("contenteditable")).toBe("false");
        expect(w.text().split(reason)).toHaveLength(2);
        expect(w.text()).not.toContain("to send");
    });

    test("a refused send is said under it, with the words still in the box", () => {
        const w = mountBox({ refusal: "You can't post here right now." });

        expect(w.get("[data-testid='your-ai-notice']").text()).toContain("You can't post here right now.");
        expect(editor(w).text()).toContain("Setup starts at 8.");
    });

    test("where a bar already says why nothing can be sent, the refusal is not said twice", () => {
        const w = mountBox({ refusal: "Chat is read-only for a few minutes.", lockedReason: "Chat is read-only for a few minutes." });

        expect(w.find("[data-testid='your-ai-notice']").exists()).toBe(false);
        expect(w.text().split("Chat is read-only for a few minutes.")).toHaveLength(2);
    });
});

// The strip, the header and the foot take 320px, so a floor higher than two lines puts Send under the
// edge of a phone on its side, 390px tall.
test("a long message leaves room for Send on a phone on its side: the words scroll in two lines at the least", () => {
    const height = /--chat-ed-max:\s*([^;]+);/.exec(styleRules(`${shellFolder}/components/aiBox.partial.obs`, /^\.chat-ai-box$/).join(";"))?.[1];

    expect(height).toBe("max(calc(2 * var(--chat-editor-line)), calc(100dvh - 320px))");
});

test("the waiting line names whom it is for and which app wrote it, never its words", async () => {
    wrapper = mount(AiWaiting, { props: { message: preparedMessage(), title: "Ready to send to Volunteer Team", now } });

    expect(wrapper.text()).toContain("Ready to send to Volunteer Team");
    expect(wrapper.text()).toContain("Claude Code, 2 minutes ago");
    expect(wrapper.text()).not.toContain("Setup");
    await wrapper.trigger("click");
    expect(wrapper.emitted("open")).toHaveLength(1);
});
