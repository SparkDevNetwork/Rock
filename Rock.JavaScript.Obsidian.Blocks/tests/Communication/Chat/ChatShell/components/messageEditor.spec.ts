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
// Edit in place: the message's text in the shared chip box, with Cancel and Save under it. Where
// there is a keyboard, a line beside them names its keys; a phone has neither Escape nor a
// separate Enter, so there the line is not drawn, and the box is as wide as the message column.
//
// The words of an edit left unfinished are the message actions' to keep: the editor tells them
// each change and opens with what they kept for its message. An empty editor saves nothing and
// stays open, as an empty composer sends nothing.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import MessageEditor from "../../../../../src/Communication/Chat/ChatShell/components/messageEditor.partial.obs";
import { EditTexts, editTextsKey } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { providedSession } from "../sessionShapes";
import { selectText, typeOver } from "../../messageBox";

const message = { id: 42, body: "See you Sunday", pieces: null } as unknown as TimelineMessage;

let wrapper: VueWrapper | null = null;

function draw(isPhone: boolean, editTexts?: EditTexts, connection: "ok" | "offline" | "ourSide" = "ok"): VueWrapper {
    wrapper = mount(MessageEditor, {
        props: { message },
        global: { provide: { ...providedSession({ isPhone, connection }), ...(editTexts ? { [editTextsKey as symbol]: editTexts } : {}) } },
        attachTo: document.body
    });
    return wrapper;
}

/** The message actions' keeping, as a spec sees it: what was kept, by message. */
function keeping(kept: Record<number, string> = {}): EditTexts & { keepEditText: jest.Mock } {
    return {
        keptEditText: (messageId: number): string | null => kept[messageId] ?? null,
        keptEditPieces: () => null,
        keepEditText: jest.fn(),
        endIfLoginOver: () => false
    };
}

function box(w: VueWrapper): HTMLElement {
    return w.get("[data-testid='edit-input']").element as HTMLElement;
}

/** Replaces the box's words, as typing over them would. */
async function rewrite(w: VueWrapper, text: string): Promise<void> {
    typeOver(box(w), text);
    await nextTick();
}

async function enter(w: VueWrapper): Promise<void> {
    box(w).dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
    await nextTick();
}

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

describe("the editor's foot", () => {
    test("names Escape and Enter beside Cancel and Save where there is a keyboard", () => {
        const foot = draw(false).get("[data-testid='message-editor-foot']");

        expect(foot.text()).toContain("Esc to cancel, Enter to save");
        expect(foot.find("[data-testid='edit-cancel']").exists()).toBe(true);
        expect(foot.find("[data-testid='edit-save']").exists()).toBe(true);
    });

    test("draws no key names on a phone, only Cancel and Save", () => {
        const foot = draw(true).get("[data-testid='message-editor-foot']");

        expect(foot.find("kbd").exists()).toBe(false);
        expect(foot.text()).not.toContain("to save");
        expect(foot.find("[data-testid='edit-cancel']").exists()).toBe(true);
        expect(foot.find("[data-testid='edit-save']").exists()).toBe(true);
    });
});

describe("an empty editor", () => {
    test("Enter saves nothing and does not close it", async () => {
        const w = draw(false);
        await rewrite(w, "");

        await enter(w);

        expect(w.emitted("save")).toBeUndefined();
        expect(w.emitted("cancel")).toBeUndefined();
    });

    test("only spaces count as empty", async () => {
        const w = draw(false);
        await rewrite(w, "   ");

        await enter(w);

        expect(w.emitted("save")).toBeUndefined();
        expect(w.emitted("cancel")).toBeUndefined();
    });

    test("holds Save until there are words again", async () => {
        const w = draw(false);
        expect(w.get("[data-testid='edit-save']").attributes("disabled")).toBeUndefined();

        await rewrite(w, "");
        expect(w.get("[data-testid='edit-save']").attributes("disabled")).toBeDefined();

        await rewrite(w, "See you Monday");
        expect(w.get("[data-testid='edit-save']").attributes("disabled")).toBeUndefined();
    });

    // Saving an edit pauses while chat cannot reach its server, as sending does: the words stay,
    // and the whole chat's state says why.
    test("while chat cannot reach its server, Save is disabled and Enter saves nothing, the new words kept", async () => {
        const w = draw(false, undefined, "offline");
        await rewrite(w, "See you Monday at nine");

        expect(w.get("[data-testid='edit-save']").attributes("disabled")).toBeDefined();
        await enter(w);
        await w.get("[data-testid='edit-save']").trigger("click");

        expect(w.emitted("save")).toBeUndefined();
        expect(w.emitted("cancel")).toBeUndefined();
        expect(box(w).textContent).toBe("See you Monday at nine");
    });

    // A save that may have met the connection while the whole chat's state shows is the state's
    // to explain, so the editor draws no alert row for it: no icon standing alone without words.
    test("a failed save the connection state explains draws no alert row; one answered with our code still does", async () => {
        const w = draw(false, undefined, "offline");

        await w.setProps({ error: { code: "rpc.transport", severity: "failed" } });
        expect(w.find("[data-testid='edit-error']").exists()).toBe(false);

        await w.setProps({ error: { code: "authz.not_editable", severity: "permission", text: "This message can't be edited." } });
        expect(w.get("[data-testid='edit-error']").text()).toBe("This message can't be edited.");
        // the token sheet's one refusal line, as Report's and Forward's
        expect(w.get("[data-testid='edit-error']").classes()).toContain("chat-refusal");
    });

    test("Escape still cancels", async () => {
        const w = draw(false);
        await rewrite(w, "");

        box(w).dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
        await nextTick();

        expect(w.emitted("cancel")).toHaveLength(1);
    });
});

describe("an unfinished edit's words", () => {
    test("are told to the message actions as they change, for this message", async () => {
        const kept = keeping();
        const w = draw(false, kept);

        await rewrite(w, "See you Monday");

        expect(kept.keepEditText).toHaveBeenLastCalledWith(42, "See you Monday", null);
    });

    test("are what the editor opens with when the actions kept some for this message", async () => {
        const w = draw(false, keeping({ 42: "See you Monday instead" }));
        await nextTick();

        expect(box(w).textContent).toBe("See you Monday instead");
    });

    test("open with the message's own words when nothing was kept for it", async () => {
        const w = draw(false, keeping({ 7: "another message's words" }));
        await nextTick();

        expect(box(w).textContent).toBe("See you Sunday");
    });

    // the kept words differ from the message, so Enter on them is a change to save, not a cancel
    test("are saved by Enter as they stand", async () => {
        const w = draw(false, keeping({ 42: "See you Monday instead" }));
        await nextTick();

        await enter(w);

        expect(w.emitted("save")).toEqual([["See you Monday instead"]]);
    });

    test("typed back to the message's own words only close the editor on Enter", async () => {
        const w = draw(false, keeping({ 42: "See you Monday instead" }));
        await rewrite(w, "See you Sunday");

        await enter(w);

        expect(w.emitted("save")).toBeUndefined();
        expect(w.emitted("cancel")).toHaveLength(1);
    });
});

// A phone has the message column's width to give, as the composer takes the screen's: the editor
// is drawn to fill it rather than at a share of the screen.
describe("the editor's width", () => {
    test("fills the message column on a phone", () => {
        expect(draw(true).get("[data-testid='message-editor']").classes()).toContain("is-phone");
    });

    test("keeps its own width where there is a keyboard", () => {
        expect(draw(false).get("[data-testid='message-editor']").classes()).not.toContain("is-phone");
    });
});

test("the edit keeps its marks and only the edit's own Enter saves the changed link", async () => {
    const w = draw(false, keeping({ 42: "*Sunday* [plan](https://example.org)" }));
    await nextTick();
    expect(w.get("strong").text()).toBe("Sunday");
    expect(w.find("[role=toolbar]").exists()).toBe(false);
    selectText(box(w), "*Sunday* [pl".length);
    await nextTick();
    const field = w.get<HTMLInputElement>("[data-testid='link-address']");
    field.element.focus();
    await field.setValue("https://other.org");
    await field.trigger("keydown", { key: "Escape" });
    expect(w.emitted("cancel")).toBeUndefined();
    expect(field.element.value).toBe("https://example.org");
    field.element.focus();
    await field.setValue("https://new.org");
    await field.trigger("keydown", { key: "Enter" });
    expect(w.emitted("save")).toBeUndefined();
    await enter(w);
    expect(w.emitted("save")).toEqual([["*Sunday* [plan](https://new.org)"]]);
});

test("Save checks an unfinished address and saves the correction directly from the field", async () => {
    const w = draw(false, keeping({ 42: "[plan](https://example.org/old)" }));
    await nextTick();
    selectText(box(w), 3);
    await nextTick();
    const field = w.get<HTMLInputElement>("[data-testid='link-address']");
    const save = w.get("[data-testid='edit-save']");
    field.element.focus();

    await field.setValue("https://");
    await save.trigger("click");
    expect(field.attributes("aria-invalid")).toBe("true");
    expect(w.emitted("save")).toBeUndefined();
    expect(w.emitted("cancel")).toBeUndefined();

    await field.setValue("https://example.org/new");
    await save.trigger("click");
    expect(w.emitted("save")).toEqual([["[plan](https://example.org/new)"]]);
});

// The message can go while its words are being changed. The box then closes where it stands and
// keeps them to be copied, and the keyboard goes to Copy text: left in the box, Escape would let
// the words go in one press.
describe("an edit whose message is gone", () => {
    const gone = "This message was deleted. Your edit can't be saved.";
    const ada = "a0000001-0000-4000-8000-000000000000";

    test("closes with the words in it, says why and leaves the keyboard on Copy text", async () => {
        const texts = keeping();
        const w = draw(false, texts);
        await rewrite(w, "See you Sunday at nine");
        await w.setProps({ gone });
        await nextTick();

        expect(box(w).textContent).toBe("See you Sunday at nine");
        expect(w.get("[data-testid='edit-error']").text()).toBe(gone);
        expect(w.find("[data-testid='edit-save']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='edit-copy']").element);

        await w.get("[data-testid='edit-copy']").trigger("keydown", { key: "Escape" });
        expect(w.emitted("cancel")).toBeUndefined();
        await w.get("[data-testid='edit-close']").trigger("click");
        expect(w.emitted("cancel")).toHaveLength(1);
    });

    test("found again later it takes no focus from where the person is", async () => {
        wrapper = mount(MessageEditor, {
            props: { message: { ...message, body: null }, gone },
            global: { provide: { ...providedSession({ isPhone: false }), [editTextsKey as symbol]: keeping({ 42: "See you at nine" }) } },
            attachTo: document.body
        });
        await nextTick();

        expect(box(wrapper).textContent).toBe("See you at nine");
        expect(wrapper.element.contains(document.activeElement)).toBe(false);
    });

    test("copies the words as they read, a mention as its name", async () => {
        const writeText = jest.fn(async () => undefined);
        Object.defineProperty(navigator, "clipboard", { value: { writeText }, configurable: true });
        const pieces = [{ type: "mention", text: "@Ada", person_alias_guid: ada }];
        wrapper = mount(MessageEditor, {
            props: { message: { ...message, body: null }, gone },
            global: { provide: { ...providedSession({ isPhone: false }), [editTextsKey as symbol]: { ...keeping({ 42: `Ask <@${ada}> first` }), keptEditPieces: () => pieces } } },
            attachTo: document.body
        });
        await wrapper.get("[data-testid='edit-copy']").trigger("click");

        expect(writeText).toHaveBeenCalledWith("Ask @Ada first");
        expect(box(wrapper).textContent).toContain("@Ada");
    });

    test("copies nothing once the person who wrote them is no longer signed in", async () => {
        const writeText = jest.fn(async () => undefined);
        Object.defineProperty(navigator, "clipboard", { value: { writeText }, configurable: true });
        wrapper = mount(MessageEditor, {
            props: { message: { ...message, body: null }, gone },
            global: { provide: { ...providedSession({ isPhone: false }), [editTextsKey as symbol]: { ...keeping({ 42: "See you at nine" }), endIfLoginOver: () => true } } },
            attachTo: document.body
        });
        await wrapper.get("[data-testid='edit-copy']").trigger("click");
        await flushPromises();

        expect(writeText).not.toHaveBeenCalled();
        expect(wrapper.text()).not.toContain("Text copied");
    });

    test("words typed back to the message's own are not kept", async () => {
        const texts = keeping();
        const w = draw(false, texts);
        await rewrite(w, "See you Monday");
        await rewrite(w, "See you Sunday");

        expect(texts.keepEditText.mock.calls.map(([, text]) => text)).toEqual(["See you Monday", null]);
    });
});
