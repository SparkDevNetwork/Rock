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
// New message, mounted as the full view it is: a To field of chips over the platform's people
// search, which waits for a pause in typing and marks what it matched, and a body that follows
// the lookup of the conversation the chosen people already have. Nothing chosen asks the person
// to choose; a slow lookup says it is looking; a conversation they have already says so and takes
// what they send; new people get the start of their conversation, its first message drawn through
// its phases on the pending message, a failed one with Try again and Delete, and a refusal in a
// strip that offers to take the refused person out, the text kept. The keys are the To field's:
// Enter with text only ever picks someone, Enter on an empty field and Tab move to the message,
// Backspace takes the last chip back, Escape closes the list and then the view.
//
// The view draws the people, the lookup and the draft in the exact shapes useDirectMessage keeps,
// and reads what it asks for from its events.
/* eslint-disable @typescript-eslint/naming-convention */
import { DOMWrapper, flushPromises, mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, h, nextTick, reactive } from "vue";
import Composer from "../../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs";
import NewMessage from "../../../../../src/Communication/Chat/ChatShell/components/newMessage.partial.obs";
import { createDirectMessages, DirectMessageDependencies, DirectMessageDraft, DirectMessageLookup, PersonRow } from "../../../../../src/Communication/Chat/ChatShell/composables/useDirectMessage.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import Avatar from "../../../../../src/Communication/Chat/ChatShell/ui/avatar.partial.obs";
import EmptyState from "../../../../../src/Communication/Chat/ChatShell/ui/emptyState.partial.obs";
import { readFileSync } from "fs";
import { join } from "path";
import { away } from "../statusShapes";
import { providedSession } from "../sessionShapes";
import { searchPause } from "../../../../../src/Communication/Chat/ChatShell/composables/useLatestSearch.partial";
import { anna as statusAnna, badgesIn, ben as statusBen, carl as statusCarl, createStatusStore, provideStatus, setsBothRings, shellFolder, StatusStore, styleRules, swaps } from "../statusStore";
import { typeOver } from "../../messageBox";

// #region Fixtures

function person(n: number, nickName: string, lastName: string): PersonRow {
    return { person_alias_guid: `a00000${String(n).padStart(2, "0")}-0000-4000-8000-000000000000`, nick_name: nickName, last_name: lastName, avatar_url: null };
}

const anna = person(1, "Anna", "Reyes");
const andre = person(2, "Andre", "Lin");
const caleb = person(3, "Caleb", "Brooks");
const hannah = person(4, "Hannah", "Diaz");
const luis = person(5, "Luis", "Romero");
const eight = [anna, andre, caleb, hannah, luis, person(6, "Mia", "Soto"), person(7, "Noah", "Park"), person(8, "Omar", "Faris")];

const idle: DirectMessageLookup = { status: "idle", channelId: null, isSlow: false };
const waiting: DirectMessageLookup = { status: "waiting", channelId: null, isSlow: false };
const fresh: DirectMessageLookup = { status: "new", channelId: null, isSlow: false };
const existing = "c0000005-0000-4000-8000-000000000000";
const found: DirectMessageLookup = { status: "found", channelId: existing, isSlow: false };

function draftFor(people: PersonRow[], overrides: Partial<DirectMessageDraft> = {}): DirectMessageDraft {
    return { people, body: "", status: "draft", channelGuid: null, phase: null, ...overrides };
}

// #endregion Fixtures

// #region Helpers

let wrapper: VueWrapper | null = null;

/** Mounts the view; a phone's width comes from the session, as the shell provides it. */
function mountView(props: Record<string, unknown> = {}): VueWrapper {
    const { isPhone = false, connection = "ok", provide, ...rest } = props;
    const draft = rest.draft as DirectMessageDraft | undefined;
    wrapper = mount(NewMessage, {
        props: {
            maxOthers: 8,
            chosen: [],
            search: jest.fn(async () => [anna, andre]),
            lookup: idle,
            foundTitle: null,
            draft: null,
            boxText: draft?.phase ? "" : draft?.body ?? "",
            onEdit: (boxText: string) => wrapper?.setProps({ boxText }),
            error: null,
            refused: null,
            ...rest
        },
        global: { provide: (provide as Record<symbol, unknown> | undefined) ?? providedSession({ isPhone: isPhone as boolean, connection: connection as "ok" | "offline" | "ourSide" }) },
        attachTo: document.body
    });
    return wrapper;
}

/**
 * What the chat's one voice last said politely, or assertively. A view drawn without a shell
 * speaks from the page's body, as the announcer does for any part drawn alone.
 */
function said(politeness: "polite" | "assertive" = "polite"): string {
    return document.querySelector(`[data-testid='announcer-${politeness}']`)?.textContent ?? "";
}

function field(w: VueWrapper): HTMLInputElement {
    return w.get("[data-testid='nd-to-input']").element as HTMLInputElement;
}

function editor(w: VueWrapper): HTMLElement {
    return w.get("[data-testid='new-message-view'] [data-testid='composer-input']").element as HTMLElement;
}

function plain(text: string | undefined): string {
    return (text ?? "").replace(/\s+/g, " ").trim();
}

/** The words beside the face an element draws: a face without a photo draws its initials as text. */
function besideFace(element: DOMWrapper<Element>): string {
    const face = element.findComponent(Avatar);
    return plain(face.exists() ? element.text().replace(face.text(), "") : element.text());
}

async function settle(): Promise<void> {
    for (let i = 0; i < 6; i++) {
        await Promise.resolve();
        await nextTick();
    }
}

/** Types in the To field, as a browser does, with focus in it. */
async function typeName(w: VueWrapper, text: string): Promise<void> {
    field(w).focus();
    await w.get("[data-testid='nd-to-input']").trigger("focus");
    await w.get("[data-testid='nd-to-input']").setValue(text);
}

/** Waits out the search's pause and lets its answer land. */
async function afterPause(): Promise<void> {
    jest.advanceTimersByTime(searchPause);
    await settle();
}

async function press(w: VueWrapper, key: string, options: Record<string, unknown> = {}): Promise<KeyboardEvent> {
    const event = new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true, ...options });
    field(w).dispatchEvent(event);
    await settle();
    return event;
}

/** Types into the message editor as a browser does, then fires input. */
async function typeMessage(w: VueWrapper, text: string): Promise<void> {
    typeOver(editor(w), text);
    await nextTick();
}

// #endregion Helpers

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
    wrapper?.unmount();
    wrapper = null;
    jest.useRealTimers();
    document.body.innerHTML = "";
});

/** Connects the real box and lookup as the shell does. */
function mountDirectMessages(dm: ReturnType<typeof createDirectMessages>, opened = jest.fn()): VueWrapper {
    const host = defineComponent({
        setup: () => () => h(NewMessage, {
            maxOthers: 8, chosen: dm.chosen, search: dm.search, lookup: dm.lookup, foundTitle: "Anna",
            draft: dm.draft, boxText: dm.boxText, error: dm.error, refused: dm.refused,
            onEdit: dm.edit, onSend: dm.sendFirst, onOpen: opened, onRetryLookup: dm.retryLookup,
            onRetry: () => dm.sendFirst(dm.draft?.body ?? ""), onDiscard: dm.discardFailed,
            onChoose: dm.choose, onUnchoose: dm.unchoose
        })
    });
    const w = mount(host, { global: { provide: providedSession({ isPhone: false, connection: "ok" }) }, attachTo: document.body });
    wrapper = w;
    return w;
}

describe("changing the people in New message", () => {
    test.each(["chip", "refusal", "no one left", "failed lookup", "addition"])("keeps the words for Open (%s)", async change => {
        const opened = jest.fn();
        const send = jest.fn(async () => true);
        let failNext = false;
        const dm = createDirectMessages({
            mask: platformMask,
            search: async () => ({ ok: true, people: [anna, caleb] }),
            findConversation: async people => {
                if (failNext) {
                    failNext = false;
                    return { ok: false, error: { code: "rpc.transport", severity: "failed" } };
                }
                return { ok: true, channelId: people.length === (change === "addition" ? 2 : 1) ? existing : null };
            },
            startConversation: async () => ({
                code: "door.target_not_eligible", channelGuid: null, isPending: false,
                message: "Caleb isn't taking new conversations.", personAliasGuid: caleb.person_alias_guid
            }),
            openChannel: () => true,
            send,
            limits: () => ({ dm_max_others: 8 })
        });
        // The frame hands the words to the conversation as it opens it.
        opened.mockImplementation((channelId: string) => dm.handOver(channelId));
        const w = mountDirectMessages(dm, opened);
        dm.begin(change === "addition" ? [anna] : [anna, caleb]);
        await settle();
        expect(dm.lookup.status).toBe("new");
        await typeMessage(w, "See you soon");
        expect(dm.boxText).toBe("See you soon");
        expect(editor(w).textContent).toBe("See you soon");

        if (change === "refusal") {
            await w.get("form").trigger("submit");
            await settle();
            expect(editor(w).textContent).toBe("See you soon");
            await w.get("[data-testid='nd-refused-remove']").trigger("click");
        }
        else if (change === "addition") {
            dm.choose(caleb);
        }
        else {
            failNext = change === "failed lookup";
            await w.findAll("[data-testid='nd-chip-remove']")[1].trigger("click");
            await settle();
            if (change === "no one left") {
                await w.get("[data-testid='nd-chip-remove']").trigger("click");
                expect(w.find("[data-testid='nd-empty']").exists()).toBe(true);
                dm.choose(anna);
            }
            if (change === "failed lookup") {
                await w.get("[data-testid='note-retry']").trigger("click");
            }
        }
        await settle();
        expect(dm.lookup.status).toBe("found");
        expect(editor(w).textContent).toBe("See you soon");
        await w.get("[data-testid='nd-open']").trigger("click");
        expect(opened).toHaveBeenCalledWith(existing, "See you soon");
        expect(send).not.toHaveBeenCalled();
        dm.close();
        dm.begin([anna]);
        await settle();
        expect(editor(w).textContent).toBe("");
    });
});

describe("the box after a first message", () => {
    async function start(overrides: Partial<DirectMessageDependencies> = {}) {
        const tries: { body: string, key?: string }[] = [];
        const dm = createDirectMessages({
            mask: platformMask,
            search: async () => ({ ok: true, people: [anna, caleb] }),
            findConversation: async () => ({ ok: true, channelId: null }),
            startConversation: async () => ({ code: "ok", channelGuid: existing, isPending: false, message: null, personAliasGuid: null }),
            openChannel: () => false,
            send: async (_channelId, body, attempt) => {
                tries.push({ body, key: attempt?.localId });
                return false;
            },
            sleep: async () => undefined,
            limits: () => ({ dm_max_others: 8 }),
            ...overrides
        });
        const w = mountDirectMessages(dm);
        dm.begin([anna]);
        await settle();
        await typeMessage(w, "Old words");
        await w.get("form").trigger("submit");
        await flushPromises();
        if (dm.draft?.phase === "failed") {
            expect(w.get(".chat-nd-bubble").text()).toBe("Old words");
            expect(editor(w).textContent).toBe("");
        }
        return { w, dm, tries };
    }

    test.each(["new", "found"])("adding a person takes a failed message into the empty box for a %s conversation", async kind => {
        const { w, dm } = await start({
            findConversation: async people => ({ ok: true, channelId: people.length === 2 && kind === "found" ? existing : null })
        });
        expect(dm.draft?.phase).toBe("failed");
        dm.choose(caleb);
        await settle();
        expect(dm.lookup.status).toBe(kind);
        expect(editor(w).textContent).toBe("Old words");
    });

    test("Delete drops the failed message and leaves the new words in the box", async () => {
        const { w } = await start();
        await typeMessage(w, "New words");
        await w.get("[data-testid='composer-failed-discard']").trigger("click");
        expect(w.find("[data-testid='nd-pending']").exists()).toBe(false);
        expect(editor(w).textContent).toBe("New words");
    });

    test("Try again sends only the failed words with their original key and keeps the new words", async () => {
        const { w, tries } = await start();
        await typeMessage(w, "New words");
        const before = tries.length;
        expect(tries[0].key).toBeTruthy();
        await w.get("[data-testid='composer-failed-retry']").trigger("click");
        await flushPromises();
        expect(tries.slice(before)).toEqual([{ body: "Old words", key: tries[0].key }]);
        expect(w.get(".chat-nd-bubble").text()).toBe("Old words");
        expect(editor(w).textContent).toBe("New words");
    });

    test("the conversation that opens on retry receives the unsent words", async () => {
        const holdText = jest.fn();
        let ready = false;
        const { w } = await start({ holdText, send: async () => ready, openChannel: () => ready });
        await typeMessage(w, "New words");
        ready = true;
        await w.get("[data-testid='composer-failed-retry']").trigger("click");
        await flushPromises();
        expect(holdText).toHaveBeenCalledTimes(1);
        expect(holdText).toHaveBeenCalledWith(existing, "New words");
    });

    test("submitting the same words again leaves no sent text in the room draft", async () => {
        const holdText = jest.fn();
        let ready = false;
        const openChannel = jest.fn(() => ready);
        const { w } = await start({ holdText, send: async () => ready, openChannel });
        await typeMessage(w, "Old words");
        ready = true;
        await w.get("form").trigger("submit");
        await flushPromises();
        expect(openChannel).toHaveLastReturnedWith(true);
        expect(holdText).not.toHaveBeenCalled();
    });

    test.each(["Old words", "For both", "Old words edited"])("retry after changing people keeps only unsent text (%s)", async text => {
        const holdText = jest.fn();
        let ready = false;
        const openChannel = jest.fn(() => ready);
        const { w, dm } = await start({ holdText, send: async () => ready, openChannel });
        dm.choose(caleb);
        await settle();
        await typeMessage(w, text);
        dm.unchoose(caleb.person_alias_guid);
        await settle();
        expect(w.get(".chat-nd-bubble").text()).toBe("Old words");
        const unsent = text === "Old words" ? "" : text;
        expect(editor(w).textContent).toBe(unsent);
        ready = true;
        await w.get("[data-testid='composer-failed-retry']").trigger("click");
        await flushPromises();
        expect(openChannel).toHaveLastReturnedWith(true);
        expect(holdText.mock.calls).toEqual(unsent ? [[existing, unsent]] : []);
    });

    test.each(["failed", "refused"])("returning to a %s message keeps both sets of words in order", async outcome => {
        let refuse!: () => void;
        const answer = new Promise<void>(resolve => refuse = resolve);
        const { w, dm } = await start(outcome === "failed" ? {} : {
            startConversation: async () => {
                await answer;
                return { code: "door.unavailable", channelGuid: null, isPending: false, message: "Try again.", personAliasGuid: null };
            }
        });
        if (outcome === "refused") {
            dm.close();
            refuse();
            await settle();
            dm.begin([anna, caleb]);
        }
        else {
            dm.choose(caleb);
        }
        await settle();
        await typeMessage(w, "For both");
        dm.unchoose(caleb.person_alias_guid);
        await settle();
        const lines = outcome === "failed" ? ["For both"] : ["Old words", "", "For both"];
        expect(dm.boxText).toBe(lines.join("\n"));
        expect(w.findAll(".cm-line").map(line => line.text())).toEqual(lines);
        if (outcome === "failed") {
            expect(w.get(".chat-nd-bubble").text()).toBe("Old words");
        }
        dm.choose(caleb);
        await settle();
        dm.unchoose(caleb.person_alias_guid);
        await settle();
        expect(dm.boxText).toBe(lines.join("\n"));
    });
});

describe("the header", () => {
    test("names the view, a region labelled by its title, with a close X on a wide block", async () => {
        const w = mountView();

        const view = w.get("[data-testid='new-message-view']");
        expect(view.attributes("role")).toBe("region");
        expect(view.attributes("aria-labelledby")).toBe(w.get("[data-testid='nd-title']").attributes("id"));
        expect(w.get("[data-testid='nd-title']").text()).toBe("New message");
        expect(w.find("[data-testid='nd-back']").exists()).toBe(false);

        const close = w.get("[data-testid='nd-close']");
        expect(close.attributes("aria-label")).toBe("Close New message");
        await close.trigger("click");
        expect(w.emitted("close")).toHaveLength(1);
    });

    test("leads with Back on a phone and draws no X", async () => {
        const w = mountView({ isPhone: true });

        expect(w.find("[data-testid='nd-close']").exists()).toBe(false);
        const back = w.get("[data-testid='nd-back']");
        expect(back.attributes("aria-label")).toBe("Back to conversations");
        await back.trigger("click");
        expect(w.emitted("back")).toHaveLength(1);
    });

    // The view's own rule pulls Back out past the header's gutter; a scoped rule reaches the
    // button only when the button carries the view's scope. The test build compiles no scope, so
    // the view is given one here.
    test("places Back by its own rule, which reaches the button", () => {
        const scoped = NewMessage as unknown as { __scopeId?: string };
        scoped.__scopeId = "data-v-nd";
        try {
            const back = mountView({ isPhone: true }).get("[data-testid='nd-back']");

            expect(back.element.tagName).toBe("BUTTON");
            expect(back.classes()).toContain("chat-nd-back");
            expect(back.attributes()).toHaveProperty("data-v-nd");
        }
        finally {
            delete scoped.__scopeId;
        }
    });

    test.each([
        ["nothing chosen", {}, "Choose up to 8 people"],
        ["nothing chosen where the platform's group size is 3", { maxOthers: 3 }, "Choose up to 3 people"],
        ["one person new", { chosen: [anna], lookup: fresh, draft: draftFor([anna]) }, "New conversation"],
        // every count is the people chosen, never the person choosing them
        ["a new group", { chosen: [anna, caleb, hannah], lookup: fresh, draft: draftFor([anna, caleb, hannah]) }, "You and 3 others"],
        ["a conversation they have", { chosen: [anna], lookup: found, foundTitle: "Anna Reyes" }, "You already have this conversation"]
    ])("says what the view holds under the title: %s", (_name, props, subtitle) => {
        const w = mountView(props);

        expect(w.get("[data-testid='nd-subtitle']").text()).toBe(subtitle);
    });
});

describe("the To field", () => {
    test("is labelled To: and asks for a name, focus landing on it as the view opens", () => {
        const w = mountView();

        expect(w.get("[data-testid='nd-to-label']").text()).toBe("To:");
        expect(field(w).getAttribute("role")).toBe("combobox");
        expect(field(w).placeholder).toBe("Type a name");
        expect(field(w).hasAttribute("data-autofocus")).toBe(true);
    });

    test("draws each person chosen as a chip with their face and a labelled remove", async () => {
        const w = mountView({ chosen: [anna, caleb], lookup: fresh, draft: draftFor([anna, caleb]) });

        const chips = w.findAll("[data-testid='nd-chip']");
        expect(chips.map(besideFace)).toEqual(["Anna Reyes", "Caleb Brooks"]);
        expect(chips[0].findComponent(Avatar).exists()).toBe(true);
        expect(field(w).placeholder).toBe("");

        const remove = chips[1].get("[data-testid='nd-chip-remove']");
        expect(remove.attributes("aria-label")).toBe("Remove Caleb Brooks");
        await remove.trigger("click");
        expect(w.emitted("unchoose")).toEqual([[caleb.person_alias_guid]]);
    });

    test("opens no list of suggestions on focus with nothing typed, and has no Recent heading", async () => {
        const w = mountView();

        field(w).focus();
        await w.get("[data-testid='nd-to-input']").trigger("focus");
        await settle();

        expect(w.find("[data-testid='nd-suggestions']").exists() && w.get("[data-testid='nd-suggestions']").isVisible()).toBe(false);
        expect(w.text()).not.toContain("Recent");
    });
});

describe("the suggestions", () => {
    beforeEach(() => {
        jest.useFakeTimers();
    });

    // The one pause every search box waits, so this box feels as the others do.
    test("say Searching… at once, and search the shared pause after the last keystroke", async () => {
        const search = jest.fn(async () => [anna, andre]);
        const w = mountView({ search });

        await typeName(w, "a");
        await typeName(w, "an");
        expect(w.get("[data-testid='nd-searching']").text()).toBe("Searching…");
        jest.advanceTimersByTime(searchPause - 1);
        expect(search).not.toHaveBeenCalled();

        jest.advanceTimersByTime(1);
        await settle();
        expect(search).toHaveBeenCalledTimes(1);
        expect(search).toHaveBeenCalledWith("an");
    });

    test("draw only the newest name's answer, however late an older one lands", async () => {
        const answers: Array<(rows: PersonRow[]) => void> = [];
        const search = jest.fn(() => new Promise<PersonRow[]>(resolve => answers.push(resolve)));
        const w = mountView({ search });

        await typeName(w, "an");
        await afterPause();
        await typeName(w, "ca");
        await afterPause();
        answers[1]([caleb]);
        await settle();
        answers[0]([anna, andre]);
        await settle();

        expect(w.findAll("[data-testid='nd-option']").map(option => plain(option.text()))).toEqual([expect.stringContaining("Caleb Brooks")]);
    });

    test("name each person's campus under their name, from the church's campuses, where they show it", async () => {
        const downtown = { guid: "d0000001-0000-4000-8000-000000000000", name: "Downtown Campus", shortCode: "Downtown" };
        const search = jest.fn(async () => [{ ...anna, campus_id: "D0000001-0000-4000-8000-000000000000" }, { ...andre, campus_id: null }, { ...caleb, campus_id: "d0000009-0000-4000-8000-000000000000" }]);
        const w = mountView({ search, campuses: [downtown] });

        await typeName(w, "a");
        await afterPause();

        const options = w.findAll("[data-testid='nd-option']");
        expect(options.map(o => o.find("[data-testid='nd-option-campus']").exists() ? o.get("[data-testid='nd-option-campus']").text() : null))
            .toEqual(["Downtown Campus", null, null]);
        expect(options[0].get("b").text()).toBe("Anna Reyes");
    });

    test("list the people found as options, the match marked, with nothing under the name", async () => {
        const w = mountView();

        await typeName(w, "an");
        await afterPause();

        // The options are the listbox inside the suggestions, which also hold the list's words.
        const list = w.get("[data-testid='nd-suggestions'] [role='listbox']");
        expect(list.attributes("aria-label")).toBe("People");
        expect(field(w).getAttribute("aria-expanded")).toBe("true");
        const options = w.findAll("[data-testid='nd-option']");
        expect(options.map(besideFace)).toEqual(["Anna Reyes", "Andre Lin"]);
        expect(options.every(o => o.attributes("role") === "option")).toBe(true);
        expect(options[0].get("mark").text()).toBe("An");
        expect(options[0].attributes("aria-selected")).toBe("true");
    });

    test("leave out the people already chosen", async () => {
        const w = mountView({ chosen: [anna], lookup: fresh, draft: draftFor([anna]) });

        await typeName(w, "an");
        await afterPause();

        expect(w.findAll("[data-testid='nd-option']").map(besideFace)).toEqual(["Andre Lin"]);
    });

    test("say no one was found, with the hint about who can be messaged", async () => {
        const w = mountView({ search: jest.fn(async () => []) });

        await typeName(w, "zz");
        await afterPause();

        expect(w.get("[data-testid='nd-none']").text())
            .toBe("No one found for “zz”. Some people only take messages from their groups.");
    });

    test("an answer for text the person has since changed is dropped", async () => {
        let answerFirst!: (people: PersonRow[]) => void;
        const search = jest.fn()
            .mockImplementationOnce(() => new Promise<PersonRow[]>(resolve => answerFirst = resolve))
            .mockImplementationOnce(async () => [caleb]);
        const w = mountView({ search });

        await typeName(w, "an");
        await afterPause();
        await typeName(w, "ca");
        await afterPause();
        answerFirst([anna, andre]);
        await settle();

        expect(w.findAll("[data-testid='nd-option']").map(besideFace)).toEqual(["Caleb Brooks"]);
    });

    test("say how many were found to a screen reader", async () => {
        const w = mountView();

        await typeName(w, "an");
        await afterPause();

        expect(said()).toBe("2 people found");
        expect(w.findAll("[aria-live], [role='status'], [role='alert']")).toHaveLength(0);
    });

    test("a click on an option chooses that person", async () => {
        const w = mountView();
        await typeName(w, "an");
        await afterPause();

        await w.findAll("[data-testid='nd-option']")[1].trigger("mousedown");

        expect(w.emitted("choose")).toEqual([[andre]]);
    });
});

describe("the notes under the field", () => {
    test("count the people from six, of the eight a conversation can hold, at the field's end with no line under it", () => {
        const five = mountView({ chosen: eight.slice(0, 5), lookup: fresh, draft: draftFor(eight.slice(0, 5)) });
        expect(five.find("[data-testid='nd-count']").exists()).toBe(false);
        five.unmount();

        const six = mountView({ chosen: eight.slice(0, 6), lookup: fresh, draft: draftFor(eight.slice(0, 6)) });
        expect(six.get(".chat-pk-field [data-testid='nd-count']").text()).toBe("6 of 8");
        expect(plain(six.get("[data-testid='nd-note']").text())).toBe("");
    });

    // At the cap there is no one left to type for: the input goes, so no empty row is left for it,
    // and the count and the one line say so in the same numbers as the header.
    test("at eight, the field has no input, counts 8 of 8, and says 8 is the most, as the header counts them", () => {
        const w = mountView({ chosen: eight, lookup: fresh, draft: draftFor(eight) });

        expect(w.find("[data-testid='nd-to-input']").exists()).toBe(false);
        expect(w.get("[data-testid='nd-count']").text()).toBe("8 of 8");
        expect(w.get("[data-testid='nd-note']").text()).toBe("8 is the most for one conversation.");
        expect(w.get("[data-testid='nd-subtitle']").text()).toBe("You and 8 others");
    });

    // The input shares the chips' line down to 80px before it wraps, so three chips at 150 percent
    // zoom no longer leave a blank second row for a 120px input.
    test("keeps the input on the chips' line down to 80px", () => {
        expect(styleRules(join(shellFolder, "ui/peoplePicker.partial.obs"), /^\.chat-pk-input$/).join(";")).toMatch(/min-width:\s*80px/);
    });
});

describe("the keys in the To field", () => {
    beforeEach(() => {
        jest.useFakeTimers();
    });

    test("Enter with text picks the person marked, and never sends", async () => {
        const w = mountView();
        await typeName(w, "an");
        await afterPause();

        await press(w, "ArrowDown");
        expect(w.findAll("[data-testid='nd-option']")[1].attributes("aria-selected")).toBe("true");
        await press(w, "Enter");

        expect(w.emitted("choose")).toEqual([[andre]]);
        expect(w.emitted("send")).toBeUndefined();
    });

    test("Enter before the search has answered picks the first person it finds", async () => {
        const w = mountView();
        await typeName(w, "an");

        await press(w, "Enter");
        expect(w.emitted("choose")).toBeUndefined();
        await afterPause();

        expect(w.emitted("choose")).toEqual([[anna]]);
    });

    test("Enter with text and no one found says there is no one to message", async () => {
        const w = mountView({ search: jest.fn(async () => []) });
        await typeName(w, "zz");
        await afterPause();

        await press(w, "Enter");
        await press(w, "Enter");

        // the list's one line already says it; Enter adds no second note under the field
        expect(w.emitted("choose")).toBeUndefined();
        expect(w.findAll("[data-testid='nd-none']")).toHaveLength(1);
        expect(plain(w.get("[data-testid='nd-note']").text())).toBe("");
    });

    test("Enter on an empty field with people chosen moves to the message", async () => {
        const w = mountView({ chosen: [anna], lookup: fresh, draft: draftFor([anna]) });
        field(w).focus();

        await press(w, "Enter");

        expect(document.activeElement).toBe(editor(w));
        expect(w.emitted("send")).toBeUndefined();
    });

    test("choosing the eighth person moves focus to the message, as the input goes", async () => {
        const chosen = reactive<PersonRow[]>(eight.slice(0, 7));
        const w = mountView({ chosen, lookup: fresh, draft: draftFor(eight.slice(0, 7)), search: jest.fn(async () => [eight[7]]), onChoose: (picked: PersonRow) => chosen.push(picked) });
        await typeName(w, "om");
        await afterPause();

        await press(w, "Enter");

        expect(w.find("[data-testid='nd-to-input']").exists()).toBe(false);
        expect(document.activeElement).toBe(editor(w));
    });

    test("Tab moves to the message editor, past the emoji button", async () => {
        const w = mountView({ chosen: [anna], lookup: fresh, draft: draftFor([anna]) });
        field(w).focus();

        const event = await press(w, "Tab");

        expect(event.defaultPrevented).toBe(true);
        expect(document.activeElement).toBe(editor(w));
    });

    test("Backspace on an empty field takes the last chip back", async () => {
        const w = mountView({ chosen: [anna, caleb], lookup: fresh, draft: draftFor([anna, caleb]) });
        field(w).focus();

        await press(w, "Backspace");

        expect(w.emitted("unchoose")).toEqual([[caleb.person_alias_guid]]);
    });

    test("Escape closes the list first, then the view when no one is chosen", async () => {
        const w = mountView();
        await typeName(w, "an");
        await afterPause();
        expect(field(w).getAttribute("aria-expanded")).toBe("true");

        await press(w, "Escape");
        expect(field(w).getAttribute("aria-expanded")).toBe("false");
        expect(w.emitted("close")).toBeUndefined();

        await w.get("[data-testid='nd-to-input']").setValue("");
        await press(w, "Escape");
        expect(w.emitted("close")).toHaveLength(1);
    });

    test("Escape keeps the view while people are chosen", async () => {
        const w = mountView({ chosen: [anna], lookup: fresh, draft: draftFor([anna]) });
        field(w).focus();

        await press(w, "Escape");

        expect(w.emitted("close")).toBeUndefined();
    });
});

describe("the body", () => {
    // The approved New message draws nothing under the field before anyone is chosen: the focused
    // field and the subtitle, "Choose up to 8 people", say it, and words there repeated the subtitle.
    test("with nothing chosen, draws nothing under the field, the subtitle saying what to do", () => {
        const w = mountView();

        const empty = w.get("[data-testid='nd-empty']");
        expect(empty.text()).toBe("");
        expect(empty.findComponent(EmptyState).exists()).toBe(false);
        expect(w.get("[data-testid='nd-subtitle']").text()).toBe("Choose up to 8 people");
        expect(w.find(".chat-nd-empty-ic").exists()).toBe(false);
        expect(w.find("[data-testid='new-message-view'] [data-testid='composer-input']").exists()).toBe(false);
    });

    test("while the lookup is out, says nothing until it is slow, then that it is looking", async () => {
        const w = mountView({ chosen: [anna], lookup: waiting });
        expect(w.find("[data-testid='nd-looking']").exists()).toBe(false);
        expect(w.find("[data-testid='nd-start']").exists()).toBe(false);

        await w.setProps({ lookup: { ...waiting, isSlow: true } });
        expect(plain(w.get("[data-testid='nd-looking']").text())).toBe("Looking for your conversation…");
    });

    test("for a conversation they already have, says so above it, with Open and where Enter sends", async () => {
        const w = mountView({ chosen: [anna], lookup: found, foundTitle: "Anna Reyes" });

        const strip = w.get("[data-testid='nd-found']");
        expect(strip.attributes("role")).toBeUndefined();
        expect(strip.get("b").text()).toBe("You already have this conversation");
        expect(plain(strip.text())).toContain("Anna Reyes. What you send goes there.");
        expect(plain(w.get("[data-testid='nd-hint']").text())).toBe("Enter sends to your conversation with Anna Reyes");

        await w.get("[data-testid='nd-open']").trigger("click");
        expect(w.emitted("open")).toEqual([[existing, ""]]);
    });

    test("Open from New message carries the visible words with the found conversation", async () => {
        const w = mountView({ chosen: [anna], lookup: found, foundTitle: "Anna Reyes" });
        await typeMessage(w, "See you soon");
        await w.get("[data-testid='nd-open']").trigger("click");

        expect(w.emitted("open")).toEqual([[existing, "See you soon"]]);
        expect(w.emitted("send")).toBeUndefined();
    });

    // The view's words stand where a conversation's key hint does, in the composer's own foot, so
    // the box sits as it does in a conversation and nothing here restyles the composer's insides.
    test("says its hint in the composer's own foot, with no second foot of its own", () => {
        const w = mountView({ chosen: [anna], lookup: found, foundTitle: "Anna Reyes" });

        const foot = w.get(".chat-composer-foot");
        expect(plain(foot.get("[data-testid='composer-hint']").text())).toBe("Enter sends to your conversation with Anna Reyes");
        expect(foot.find("[data-testid='nd-hint']").exists()).toBe(true);
        expect(w.findAll(".chat-composer-foot")).toHaveLength(1);
        expect(w.find(".chat-nd-foot").exists()).toBe(false);

        const style = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/newMessage.partial.obs"), "utf8").split("<style")[1];
        expect(style).not.toContain(".chat-composer");
    });

    test("for a group they already have, draws its mark in a person's 36px slot", () => {
        const w = mountView({ chosen: [anna, caleb, hannah], lookup: found, foundTitle: "Anna, Caleb and Hannah" });

        const mark = w.get("[data-testid='nd-found'] [data-testid='group-face']");
        expect(mark.attributes("data-shape")).toBe("trio");
        expect((mark.element as HTMLElement).style.getPropertyValue("--chat-gf-s")).toBe("36px");
        expect(mark.findAll(".chat-av")).toHaveLength(3);
    });

    test("for one new person, starts their conversation by full name and says only the two can see it", () => {
        const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb]) });

        const start = w.get("[data-testid='nd-start']");
        expect(start.findComponent(Avatar).props("people")).toEqual([{ name: "Caleb Brooks", photoUrl: null }]);
        expect(w.get("[data-testid='nd-start-title']").text()).toBe("Caleb Brooks");
        expect(plain(start.get("p").text())).toBe("Only you and Caleb can see it.");
        expect(w.get("[data-testid='nd-hint']").text()).toBe("Your first message starts the conversation.");
    });

    test("for a new group, draws the group's mark, the title by the sidebar's rule, and how many can see it", () => {
        const w = mountView({ chosen: [caleb, hannah], lookup: fresh, draft: draftFor([caleb, hannah]) });

        const start = w.get("[data-testid='nd-start']");
        const mark = start.get("[data-testid='group-face']");
        expect(mark.attributes("data-shape")).toBe("pair");
        expect((mark.element as HTMLElement).style.getPropertyValue("--chat-gf-s")).toBe("56px");
        expect(w.get("[data-testid='nd-start-title']").text()).toBe("Caleb and Hannah");
        expect(plain(start.get("p").text())).toBe("Only the people here can see it.");
    });

    // Sending pauses while chat cannot reach its server, a new conversation's first message too:
    // the words stay in the box, and the whole chat's state says why.
    test("while chat cannot reach its server, the first message waits: Send is disabled, a submit sends nothing, and the words stay", async () => {
        const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb]), connection: "offline" });

        await typeMessage(w, "hello");
        await w.get("[data-testid='new-message-view'] form").trigger("submit");

        expect(w.emitted("send")).toBeUndefined();
        expect(w.get("[data-testid='composer-send']").attributes("disabled")).toBeDefined();
        expect(editor(w).textContent).toBe("hello");
    });

    test("sends what is typed to the view's owner, which says where it goes", async () => {
        const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb]) });

        await typeMessage(w, "hello");
        await w.get("[data-testid='new-message-view'] form").trigger("submit");

        expect(w.emitted("send")).toEqual([["hello"]]);
        expect(w.emitted("edit")?.slice(-1)).toEqual([["hello"]]);
    });
});

describe("the first message", () => {
    test.each([
        ["asking", "Starting your conversation…"],
        ["waiting", "Still setting it up…"],
        ["trying", "Sending…"]
    ] as const)("draws its phase on the pending message: %s", (phase, words) => {
        // started long enough ago that Sending… is no longer held back
        const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "starting", phase, startedAt: Date.now() - 5000 }) });

        const pending = w.get("[data-testid='nd-pending']");
        expect(pending.text()).toContain("hello");
        expect(plain(pending.get("[data-testid='nd-phase']").text())).toBe(words);
    });

    // As in a conversation, timed from the send's start and not from the view's mount.
    describe("Sending… waits a quiet second from the send's start", () => {
        beforeEach(() => jest.useFakeTimers());
        afterEach(() => jest.useRealTimers());

        test("a send that began 600 ms ago says nothing until 1000 ms after it began", async () => {
            const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "starting", phase: "trying", startedAt: Date.now() - 600 }) });

            expect(w.find("[data-testid='nd-phase']").exists()).toBe(false);
            expect(w.get("[data-testid='nd-pending']").text()).toContain("hello");

            jest.advanceTimersByTime(399);
            await nextTick();
            expect(w.find("[data-testid='nd-phase']").exists()).toBe(false);

            jest.advanceTimersByTime(1);
            await nextTick();
            expect(plain(w.get("[data-testid='nd-phase']").text())).toBe("Sending…");
        });

        test("a send older than a second says Sending… as the view opens", () => {
            const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "starting", phase: "trying", startedAt: Date.now() - 2500 }) });

            expect(plain(w.get("[data-testid='nd-phase']").text())).toBe("Sending…");
        });

        test.each(["asking", "waiting", "trying"] as const)("%s shows nothing and announces nothing until 1000 ms after the send began", async phase => {
            const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "starting", phase, startedAt: Date.now() }) });

            jest.advanceTimersByTime(999);
            await settle();
            expect(w.find("[data-testid='nd-phase']").exists()).toBe(false);
            expect(said()).toBe("");

            jest.advanceTimersByTime(1);
            await settle();
            const words = { asking: "Starting your conversation…", waiting: "Still setting it up…", trying: "Sending…" }[phase];
            expect(plain(w.get("[data-testid='nd-phase']").text())).toBe(words);
            expect(said()).toBe(words);
        });

        test("a phase change after the quiet second shows and is announced at once", async () => {
            const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "starting", phase: "asking", startedAt: Date.now() }) });
            jest.advanceTimersByTime(1000);
            await settle();

            await w.setProps({ draft: draftFor([caleb], { body: "hello", status: "starting", phase: "waiting", startedAt: Date.now() - 1000 }) });
            await settle();

            expect(plain(w.get("[data-testid='nd-phase']").text())).toBe("Still setting it up…");
            expect(said()).toBe("Still setting it up…");
        });

        test("a phase change inside the quiet second stays quiet, then says the current phase", async () => {
            const startedAt = Date.now();
            const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "starting", phase: "asking", startedAt }) });
            jest.advanceTimersByTime(500);
            await w.setProps({ draft: draftFor([caleb], { body: "hello", status: "starting", phase: "trying", startedAt }) });
            await settle();
            expect(w.find("[data-testid='nd-phase']").exists()).toBe(false);
            expect(said()).toBe("");

            jest.advanceTimersByTime(500);
            await settle();
            expect(plain(w.get("[data-testid='nd-phase']").text())).toBe("Sending…");
            expect(said()).toBe("Sending…");
        });

        test("a failure inside the quiet second shows at once", async () => {
            const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "starting", phase: "trying", startedAt: Date.now() }) });
            jest.advanceTimersByTime(200);
            await w.setProps({ draft: draftFor([caleb], { body: "hello", status: "draft", phase: "failed" }) });
            await settle();

            expect(w.get("[data-testid='nd-phase']").text()).toBe("Not sent");
        });
    });

    test("locks the To field and its chips while it is on its way, and says why", () => {
        const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "starting", phase: "asking" }) });

        expect(field(w).disabled).toBe(true);
        expect(w.get("[data-testid='nd-chip-remove']").attributes("disabled")).toBeDefined();
        expect(w.get("[data-testid='nd-hint']").text()).toBe("You can send more once the conversation starts.");
    });

    // As in a conversation: the message is marked where Sending… was, and the choices wait in the
    // strip over the composer.
    test("failed: Not sent under the message, with Try again and Delete over the composer", async () => {
        const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "draft", phase: "failed" }) });

        const pending = w.get("[data-testid='nd-pending']");
        expect(pending.get("[data-testid='nd-phase']").text()).toBe("Not sent");
        expect(pending.find("[data-testid='message-failed-actions']").exists()).toBe(true);
        expect(pending.findAll("button")).toHaveLength(1);

        const strip = w.get("[data-testid='composer-failed']");
        expect(strip.get("[data-testid='composer-failed-lead']").text()).toBe("Your message wasn't sent");
        await strip.get("[data-testid='composer-failed-retry']").trigger("click");
        await strip.get("[data-testid='composer-failed-discard']").trigger("click");

        expect(w.emitted("retry")).toHaveLength(1);
        expect(w.emitted("discard")).toHaveLength(1);
        expect(field(w).disabled).toBe(false);
    });

    test("refused for a person: a strip with the door's sentence offers to take them out by first name, the text kept", async () => {
        const w = mountView({
            chosen: [caleb, luis],
            lookup: fresh,
            draft: draftFor([caleb, luis], { body: "hello", status: "draft" }),
            error: "Luis Romero isn't taking new conversations right now.",
            refused: { person: luis, text: "Luis Romero isn't taking new conversations right now." }
        });
        await settle();

        const strip = w.get("[data-testid='nd-refused']");
        // Said at once and assertively in the chat's one voice; the strip itself is no live region.
        expect(strip.attributes("role")).toBeUndefined();
        expect(said("assertive")).toBe("Luis Romero isn't taking new conversations right now.");
        expect(strip.text()).toContain("Luis Romero isn't taking new conversations right now.");
        expect(editor(w).textContent).toBe("hello");

        const remove = strip.get("[data-testid='nd-refused-remove']");
        expect(remove.text()).toBe("Remove Luis");
        await remove.trigger("click");
        expect(w.emitted("unchoose")).toEqual([[luis.person_alias_guid]]);
    });

    test("refused with no person named: the strip carries the sentence alone", () => {
        const w = mountView({
            chosen: [caleb],
            lookup: fresh,
            draft: draftFor([caleb], { body: "hello", status: "draft" }),
            error: "The conversation could not be started. Try again."
        });

        expect(w.get("[data-testid='nd-refused']").text()).toContain("The conversation could not be started. Try again.");
        expect(w.find("[data-testid='nd-refused-remove']").exists()).toBe(false);
    });
});

describe("what a screen reader is told", () => {
    beforeEach(() => {
        jest.useFakeTimers();
    });

    /** The live regions on the page that hold these words right now, the chat's one voice among them. */
    function regionsSaying(_w: VueWrapper, words: string): Element[] {
        return Array.from(document.querySelectorAll("[aria-live]")).filter(region => plain(region.textContent ?? "").includes(words));
    }

    test("the first person chosen is one person chosen, though the list already holds them as the choice is told", async () => {
        const chosen = reactive<PersonRow[]>([]);
        const w = mountView({ chosen, onChoose: (picked: PersonRow) => chosen.push(picked) });
        await typeName(w, "an");
        await afterPause();

        await press(w, "Enter");

        expect(said()).toBe("Added Anna Reyes. 1 person chosen.");
    });

    test("Enter with no one found is said once, in one live region", async () => {
        const w = mountView({ search: jest.fn(async () => []) });
        await typeName(w, "zz");
        await afterPause();

        await press(w, "Enter");

        expect(regionsSaying(w, "No one found for")).toHaveLength(1);
        expect(w.get("[data-testid='nd-note']").attributes("aria-live")).toBeUndefined();
    });

    test("the eighth person chosen also says it is the most, since the note under the field is not read by itself", async () => {
        const chosen = reactive<PersonRow[]>(eight.slice(0, 7));
        const w = mountView({ chosen, search: jest.fn(async () => [eight[7]]), onChoose: (picked: PersonRow) => chosen.push(picked) });
        await typeName(w, "om");
        await afterPause();

        await press(w, "Enter");

        expect(said()).toBe("Added Omar Faris. 8 people chosen. 8 is the most for one conversation.");
    });

    test("a chip taken out says who was removed", async () => {
        const w = mountView({ chosen: [anna, caleb], lookup: fresh, draft: draftFor([anna, caleb]) });

        await w.findAll("[data-testid='nd-chip-remove']")[0].trigger("click");

        expect(w.emitted("unchoose")).toEqual([[anna.person_alias_guid]]);
        expect(said()).toBe("Removed Anna Reyes.");
    });

    test("Backspace on an empty field says who it took out", async () => {
        const w = mountView({ chosen: [anna, caleb], lookup: fresh, draft: draftFor([anna, caleb]) });
        field(w).focus();

        await press(w, "Backspace");

        expect(w.emitted("unchoose")).toEqual([[caleb.person_alias_guid]]);
        expect(said()).toBe("Removed Caleb Brooks.");
    });

    test.each([
        ["asking", "Starting your conversation…"],
        ["waiting", "Still setting it up…"],
        ["trying", "Sending…"]
    ] as const)("each phase of the first message is told as it comes: %s", async (phase, words) => {
        const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello" }) });

        // The phase is told once it is shown, a quiet second after the send began.
        await w.setProps({ draft: draftFor([caleb], { body: "hello", status: "starting", phase, startedAt: Date.now() - 5000 }) });
        await settle();

        expect(said()).toBe(words);
    });
});

// A failure is said once, assertively, by the strip that offers its choices, as in a conversation;
// the view's own polite line says nothing over it.
test("a first message that fails is said by the composer's strip, not the view's line", async () => {
    const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "starting", phase: "trying" }) });
    await settle();

    await w.setProps({ draft: draftFor([caleb], { body: "hello", status: "draft", phase: "failed" }) });
    await settle();

    expect(said("assertive")).toBe("Your message wasn't sent.");
    expect(said()).toBe("");
});

describe("the conversation found", () => {
    function said(id: number): TimelineMessage {
        return { id, person_alias_guid: anna.person_alias_guid, body: `Message ${id}`, message_type: "text", created_at: "2026-10-20T10:00:00Z" } as TimelineMessage;
    }

    test("shows its last messages under the strip, out of reach, as the history slot draws them", () => {
        const w = mount(NewMessage, {
            props: { maxOthers: 8, boxText: "", chosen: [anna], search: jest.fn(async () => []), lookup: found, foundTitle: "Anna Reyes", recent: [said(1), said(2)] },
            slots: { history: "<p data-testid='drawn-history'>the feed</p>" },
            attachTo: document.body
        });
        wrapper = w;

        const history = w.get("[data-testid='nd-history']");
        expect(history.attributes("inert")).toBeDefined();
        expect(history.find("[data-testid='drawn-history']").exists()).toBe(true);
        expect(w.find("[data-testid='nd-history-empty']").exists()).toBe(false);
    });

    test("says No messages yet for a conversation with none", () => {
        const w = mountView({ chosen: [anna], lookup: found, foundTitle: "Anna Reyes", recent: [] });

        expect(w.get("[data-testid='nd-history-empty']").text()).toBe("No messages yet.");
    });

    test("draws nothing in place while its messages are being read, or when the read failed", () => {
        const w = mountView({ chosen: [anna], lookup: found, foundTitle: "Anna Reyes", recent: null });

        expect(w.find("[data-testid='nd-history']").exists()).toBe(false);
        expect(w.find("[data-testid='nd-history-empty']").exists()).toBe(false);
        expect(w.find("[data-testid='nd-found']").exists()).toBe(true);
    });
});

describe("a people search that fails", () => {
    beforeEach(() => {
        jest.useFakeTimers();
    });

    // While the whole chat's state shows, it speaks for a search the connection failed: the list
    // waits quietly with no Try again, and searches the name again once chat is back.
    test("for the connection waits quietly under the state, and searches again once chat is back", async () => {
        const provide = providedSession({ connection: "offline" });
        const session = provide[Object.getOwnPropertySymbols(provide)[0] as unknown as keyof typeof provide];
        const search = jest.fn()
            .mockImplementationOnce(async () => {
                throw Object.assign(new Error("Couldn't search people."), { cause: { code: "rpc.transport", severity: "failed" } });
            })
            .mockImplementationOnce(async () => [anna]);
        const w = mountView({ search, chosen: [caleb], lookup: fresh, draft: draftFor([caleb]), provide });

        await typeName(w, "an");
        await afterPause();

        expect(w.find("[data-testid='nd-search-error']").exists()).toBe(false);
        expect(w.get("[data-testid='nd-none']").text()).toBe("This will load when chat is back online.");
        expect(w.findAll("button").some(b => b.text() === "Try again")).toBe(false);

        (session.connection as unknown as { value: unknown }).value = { cause: "ok", isFirstLoad: false, isTrying: false };
        await afterPause();

        expect(search).toHaveBeenCalledTimes(2);
        expect(w.findAll("[data-testid='nd-option']")).toHaveLength(1);
    });

    test("says so in the suggestions, not the refused strip, and the next answer takes its place", async () => {
        const search = jest.fn()
            .mockImplementationOnce(async () => {
                throw new Error("Couldn't search people.");
            })
            .mockImplementationOnce(async () => [anna]);
        const w = mountView({ search, chosen: [caleb], lookup: fresh, draft: draftFor([caleb]) });

        await typeName(w, "an");
        await afterPause();

        const failure = w.get("[data-testid='nd-suggestions'] [data-testid='nd-search-error']");
        expect(failure.findComponent(EmptyState).props("tone")).toBe("error");
        expect(failure.findComponent(EmptyState).props("title")).toBe("Couldn't search people.");
        expect(w.find("[data-testid='nd-refused']").exists()).toBe(false);
        expect(w.findAll("[data-testid='nd-option']")).toHaveLength(0);

        await typeName(w, "ann");
        await afterPause();

        expect(w.find("[data-testid='nd-search-error']").exists()).toBe(false);
        expect(w.findAll("[data-testid='nd-option']").map(besideFace)).toEqual(["Anna Reyes"]);
    });

    // One red line with no way on was all a failed search said; the list's failure is the shared
    // error with its Try again, which asks the same name again, by a press or by Enter in the field.
    test("offers Try again in the list, which asks for the same name again, by a press or by Enter", async () => {
        const search = jest.fn()
            .mockImplementationOnce(async () => {
                throw new Error("Couldn't search people.");
            })
            .mockImplementationOnce(async () => {
                throw new Error("Couldn't search people.");
            })
            .mockImplementationOnce(async () => [anna]);
        const w = mountView({ search });

        await typeName(w, "an");
        await afterPause();
        await w.get("[data-testid='nd-search-retry']").trigger("click");
        await settle();

        expect(search.mock.calls.map(call => call[0])).toEqual(["an", "an"]);
        expect(w.find("[data-testid='nd-search-error']").exists()).toBe(true);

        await press(w, "Enter");

        expect(search.mock.calls.map(call => call[0])).toEqual(["an", "an", "an"]);
        expect(w.findAll("[data-testid='nd-option']").map(besideFace)).toEqual(["Anna Reyes"]);
        expect(w.emitted("choose")).toBeUndefined();
    });
});

describe("a refused start", () => {
    test("puts the typed text back in the box, as the box handed it over and the door said no", async () => {
        let refuse!: () => void;
        const answer = new Promise<void>(resolve => refuse = resolve);
        const dm = createDirectMessages({
            mask: platformMask,
            search: async () => ({ ok: true, people: [] }),
            findConversation: async () => ({ ok: true, channelId: null }),
            startConversation: async () => {
                await answer;
                return { code: "door.unavailable", channelGuid: null, isPending: false, message: "Try again.", personAliasGuid: null };
            },
            openChannel: () => true,
            send: async () => true,
            limits: () => ({ dm_max_others: 8 })
        });
        const w = mountDirectMessages(dm);
        dm.begin([luis]);
        await settle();

        await typeMessage(w, "Want to help Saturday?");
        await w.get("[data-testid='new-message-view'] form").trigger("submit");
        await settle();
        expect(editor(w).textContent).toBe("");
        expect(w.get("[data-testid='nd-pending']").text()).toContain("Want to help Saturday?");
        refuse();
        await settle();

        expect(editor(w).textContent).toBe("Want to help Saturday?");
    });
});

// The first message of a conversation being started is marked Not sent as any message is, and its
// marker is the control for it: Try again and Delete, as the strip's are.
describe("the first message's own choices", () => {
    test("pressing Not sent offers Try again and Delete, which ask as the strip's do", async () => {
        const w = mountView({ chosen: [caleb], lookup: fresh, draft: draftFor([caleb], { body: "hello", status: "draft", phase: "failed" }) });

        await w.get("[data-testid='message-failed-actions']").trigger("click");
        await nextTick();
        expect(w.findAll("[role='menuitem']").map(item => item.text())).toEqual(["Try again", "Delete"]);

        await w.findAll("[role='menuitem']")[0].trigger("click");
        expect(w.emitted("retry")).toHaveLength(1);

        await w.get("[data-testid='message-failed-actions']").trigger("click");
        await nextTick();
        await w.findAll("[role='menuitem']")[1].trigger("click");
        expect(w.emitted("discard")).toHaveLength(1);
    });
});

describe("online status", () => {
    let status: StatusStore;
    let unprovide: () => void;

    beforeEach(() => {
        status = createStatusStore();
        unprovide = provideStatus(status);
    });

    afterEach(() => {
        unprovide();
    });

    const byAlias = (alias: string): PersonRow => ({ ...anna, person_alias_guid: alias.toUpperCase() });

    test("one person chosen: the start draws their badge and its words after their name in the sentence", () => {
        const w = mountView({ chosen: [byAlias(statusAnna)], lookup: fresh });
        const start = w.get("[data-testid='nd-start']");

        expect(badgesIn(start.element)).toEqual([{ state: "online", isMoving: false }]);
        expect(start.get("[data-testid='nd-start-title']").text()).toBe("Anna Reyes, online");
        expect(start.get("p").text()).toBe("Only you and Anna can see it.");
    });

    test("one person chosen whose conversation exists: the found strip draws their badge and its words after the title", () => {
        const w = mountView({ chosen: [byAlias(statusBen)], lookup: found, foundTitle: "Anna Reyes" });
        const strip = w.get("[data-testid='nd-found']");

        expect(badgesIn(strip.element).map(badge => badge.state)).toEqual(["busy"]);
        expect(strip.get(".chat-nd-found-t span").text()).toBe("Anna Reyes, busy. What you send goes there.");
    });

    test("the found strip is no live region: the find is said once as it lands, and a status changing after says nothing", async () => {
        const w = mountView({ chosen: [byAlias(statusAnna)], lookup: waiting, foundTitle: "Anna Reyes" });
        await w.setProps({ lookup: found });

        expect(plain(said())).toBe("You already have this conversation. Anna Reyes. What you send goes there.");
        const strip = w.get("[data-testid='nd-found']").element;
        expect(strip.closest("[role='status'], [role='alert'], [role='log'], [aria-live]:not([aria-live='off'])")).toBeNull();
        expect(strip.querySelector("[role='status'], [role='alert'], [role='log'], [aria-live]:not([aria-live='off'])")).toBeNull();

        status.tell({ [statusAnna]: away(1000) });
        await nextTick();

        expect(plain(w.get("[data-testid='nd-found'] .chat-nd-found-t span").text())).toBe("Anna Reyes, away. What you send goes there.");
        // nothing more is said: the voice still holds the find
        expect(plain(said())).toBe("You already have this conversation. Anna Reyes. What you send goes there.");
    });

    test("a group chosen draws its mark with no badge", () => {
        const w = mountView({ chosen: [byAlias(statusAnna), { ...andre, person_alias_guid: statusBen }], lookup: fresh });

        expect(w.get("[data-testid='nd-start']").findAll(".chat-av").length).toBeGreaterThan(0);
        expect(badgesIn(w.element)).toEqual([]);
    });

    // What she sends here goes to the one person chosen, so the box says what it does, as that
    // conversation's own composer would: the same note, by the same composer.
    describe("the Busy note", () => {
        const note = (w: VueWrapper): string | null => {
            const found = w.find("[data-testid='new-message-view'] [data-testid='composer-busy-note']");
            return found.exists() ? found.findAll("[data-part]").map(part => part.element.textContent).join("") : null;
        };

        test.each([
            ["a new conversation", fresh],
            ["a conversation found", found]
        ])("one Busy person chosen, %s: the composer names her and says it over the box", (_case, lookup) => {
            const ben = byAlias(statusBen);
            const w = mountView({ chosen: [ben], lookup, foundTitle: "Anna Reyes" });

            expect(w.findComponent(Composer).props("busyPerson")).toEqual(ben);
            expect(note(w)).toBe("Anna is busy and won't be notified.");
            const id = editor(w).getAttribute("aria-describedby");
            expect(plain(document.getElementById(id ?? "")?.textContent)).toBe("Anna is busy and won't be notified.");
        });

        test("one person chosen who is not Busy names her and draws no note", () => {
            const anna = byAlias(statusAnna);
            const w = mountView({ chosen: [anna], lookup: fresh });

            expect(w.findComponent(Composer).props("busyPerson")).toEqual(anna);
            expect(note(w)).toBeNull();
        });

        test.each([
            ["swapped for someone who is not Busy", () => [byAlias(statusAnna)], () => byAlias(statusAnna)],
            ["removed", () => [], () => null]
        ])("the one Busy person %s while the note shows: the note goes at once", async (_case, chosen, named) => {
            const w = mountView({ chosen: [byAlias(statusBen)], lookup: fresh });
            expect(note(w)).toBe("Anna is busy and won't be notified.");

            await w.setProps({ chosen: chosen() });

            // with nobody chosen there is no box at all
            const composer = w.findComponent(Composer);
            expect(composer.exists() ? composer.props("busyPerson") : null).toEqual(named());
            expect(note(w)).toBeNull();
        });

        test("a group with a Busy person in it names nobody", () => {
            const w = mountView({ chosen: [byAlias(statusBen), { ...andre, person_alias_guid: statusAnna }], lookup: fresh });

            expect(w.findComponent(Composer).props("busyPerson")).toBeNull();
            expect(note(w)).toBeNull();
        });

        test("while an alert stands over the box, the alert holds its top edge and the note waits", async () => {
            const ben = byAlias(statusBen);
            const w = mountView({ chosen: [ben], lookup: fresh, error: "The conversation could not be looked up." });
            expect(note(w)).toBeNull();

            await w.setProps({ error: null });
            expect(note(w)).toBe("Anna is busy and won't be notified.");
        });
    });

    test.each([
        ["the found strip", /^\.chat-nd-found(\[|:|$)/],
        ["the start", /^\.chat-nd-start(\[|:|$)/]
    ])("rings its badge in %s's fill", (_place, selector) => {
        expect(setsBothRings(join(shellFolder, "components/newMessage.partial.obs"), selector)).toBe(true);
    });

    test.each(swaps)("the start swapped in place to another person, %s, draws the new person's face as state", async (_case, from, to) => {
        const w = mountView({ chosen: [byAlias(from)], lookup: fresh });
        const face = w.get("[data-testid='nd-start'] .chat-av").element;

        await w.setProps({ chosen: [byAlias(to)] });
        await nextTick();

        expect(w.get("[data-testid='nd-start'] .chat-av").element).not.toBe(face);
        expect(badgesIn(w.element).filter(badge => badge.isMoving)).toEqual([]);
        expect(badgesIn(w.element)).toHaveLength(to === statusCarl ? 0 : 1);
    });
});

describe("Recent", () => {
    test("shows the people handed in under Recent while To: is focused and empty, and gives way to a name typed", async () => {
        const w = mountView({ suggestedPeople: [person(1, "Anna", "Reyes"), person(2, "Sam", "Ortiz")] });
        field(w).focus();
        await settle();

        expect(w.get("[data-testid='nd-suggestions-heading']").text()).toBe("Recent");
        expect(w.findAll("[data-testid='nd-option'] b").map(b => b.text())).toEqual(["Anna Reyes", "Sam Ortiz"]);

        await typeName(w, "zz");
        expect(w.find("[data-testid='nd-suggestions-heading']").exists()).toBe(false);
    });

    test("with no one to suggest, an empty To: opens no list, as before", async () => {
        const w = mountView();
        field(w).focus();
        await settle();

        expect(w.find("[data-testid='nd-suggestions']").exists()).toBe(false);
    });
});
