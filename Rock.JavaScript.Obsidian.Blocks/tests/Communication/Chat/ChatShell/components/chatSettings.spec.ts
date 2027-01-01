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
// Settings, mounted: the person's own settings in one window, opened from the person's own menu, their
// own menu or their own profile card. Its sections stand down its side, and on a phone are the list
// it opens at: You, Notifications, Appearance, Conversations, Desktop app in the desktop app alone,
// and About, each row a short label with at most a short line under it. Each switch is told to the
// block at once, which saves it; a save that lands shows nothing more, and a refused one shows the
// server's sentence and Try again under its switch.
/* eslint-disable @typescript-eslint/naming-convention */
import { mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, nextTick, Ref, ref } from "vue";
import ChatSettings from "../../../../../src/Communication/Chat/ChatShell/components/chatSettings.partial.obs";
import { Politeness, useAnnouncer } from "../../../../../src/Communication/Chat/ChatShell/ui/announcer.partial";
import Button from "../../../../../src/Communication/Chat/ChatShell/ui/button.partial.obs";
import Icon from "../../../../../src/Communication/Chat/ChatShell/ui/icon.partial.obs";
import Avatar from "../../../../../src/Communication/Chat/ChatShell/ui/avatar.partial.obs";
import SettingGroup from "../../../../../src/Communication/Chat/ChatShell/ui/settingGroup.partial.obs";
import Skeleton from "../../../../../src/Communication/Chat/ChatShell/ui/skeleton.partial.obs";
import { readFileSync } from "fs";
import { join } from "path";
import { ruleOf, styleOf } from "../ui/partStyle";
import { badgesIn, createStatusStore, provideStatus, setsBothRings, shellFolder, StatusStore, viewer } from "../statusStore";
import { providedSession, SessionShape } from "../sessionShapes";
import { createTerms } from "../../../../../src/Communication/Chat/ChatShell/composables/useTerms.partial";
import { ComputerChoices, LightOrDark, TextSize } from "../../../../../src/Communication/Chat/ChatShell/composables/useComputerChoices.partial";
import { AnimationsChoice } from "../../../../../src/Communication/Chat/ChatShell/ui/viewport.partial";

// #region Helpers

let wrapper: VueWrapper | null = null;

const switches = { show_profile_details: true, is_open_dm_allowed: false, reaction_push: true };

/** This computer's choices as the shell provides them, what is asked of them recorded. */
let computer: ComputerChoices;

/** Which of them the browser could not keep. */
let unkept: Ref<{ textSize: boolean, enterSending: boolean, animations: boolean, lightOrDark: boolean }>;

/** This computer's light or dark for chat, or null where chat is not its own whole page in a browser. */
let lightOrDark: Ref<LightOrDark | null>;

/**
 * Mounts the window, at its first section unless a section is given; on a phone, as the session
 * reads its width, it is a screen of the chat that opens at the list of sections. The blocked list's
 * rows leave as they do in a browser, by its own transition, which the empty page follows.
 */
function mountSettings(props: Record<string, unknown> = {}, isPhone = false, connection?: "ok" | "offline" | "ourSide", stubs: Record<string, boolean> = {}): VueWrapper {
    wrapper = mount(ChatSettings, {
        global: {
            stubs: { "transition-group": false, ...stubs },
            provide: providedSession({ isPhone, connection, computer, me: { personAliasGuid: viewer, name: "Jordan Lee" } })
        },
        props: {
            isOpen: true,
            campusName: "Downtown Campus",
            switches,
            notes: {},
            push: "offered",
            // the platform's word limits, as its token exchange answers them
            limits: { highlight_words_max: 20, highlight_word_min_length: 2, highlight_word_max_length: 40 },
            // the church's missed message emails on, as the exchange answers for most churches
            isChurchEmailOn: true,
            ...props
        },
        attachTo: document.body
    });
    return wrapper;
}

function plain(text: string): string {
    return text.replace(/\s+/g, " ").trim();
}

/** What the chat's one voice last said, of a politeness, from inside the open dialog. */
function said(politeness: Politeness = "polite"): string {
    return plain(document.querySelector(`[role='dialog'] [data-testid='announcer-${politeness}']`)?.textContent ?? "");
}

/** Says a sentence through the chat's one voice, as the settings' saves do from the shell. */
function speak(text: string, politeness: Politeness = "polite"): void {
    mount(defineComponent({
        setup() {
            useAnnouncer().announce(text, politeness);
            return () => null;
        }
    })).unmount();
}

function switchOf(w: VueWrapper, key: string): ReturnType<VueWrapper["get"]> {
    return w.get(`[data-testid='switch-${key}'] [role='switch']`);
}

function hasIcon(w: VueWrapper, inside: { element: Element }, name: string): boolean {
    return w.findAllComponents(Icon).some(icon => icon.props("name") === name && inside.element.contains(icon.element));
}

async function settle(): Promise<void> {
    await nextTick();
    await nextTick();
}

/** Waits out a list row's Leave motion: Vue ends a leave a frame after its last class goes on. */
async function leaveEnds(): Promise<void> {
    for (let frame = 0; frame < 3; frame++) {
        await new Promise<void>(resolve => requestAnimationFrame(() => resolve()));
    }
    await settle();
}

/** A section's row: down the window's side, or in a phone's list. */
function sectionRow(w: VueWrapper, key: string): ReturnType<VueWrapper["get"]> {
    return w.get(`[data-testid='settings-section'][data-section='${key}']`);
}

async function openSection(w: VueWrapper, key: string): Promise<void> {
    await sectionRow(w, key).trigger("click");
    await settle();
}

/** The section the window says it shows, by its head. */
function heading(w: VueWrapper): string {
    return plain(w.get(".chat-dialog-head .chat-dialog-title").text());
}

/** A key pressed where focus is, as a keyboard sends it. */
async function press(key: string): Promise<void> {
    (document.activeElement as HTMLElement).dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true }));
    await settle();
}

// #endregion Helpers

beforeEach(() => {
    const textSize = ref<TextSize>("default");
    const isEnterSending = ref(true);
    const animations = ref<AnimationsChoice>("system");
    lightOrDark = ref<LightOrDark | null>(null);
    unkept = ref({ textSize: false, enterSending: false, animations: false, lightOrDark: false });
    computer = {
        textSize,
        isEnterSending,
        animations,
        lightOrDark,
        unkept,
        setTextSize: jest.fn(size => void (textSize.value = size)),
        setEnterSending: jest.fn(isOn => void (isEnterSending.value = isOn)),
        setAnimations: jest.fn(choice => void (animations.value = choice)),
        setLightOrDark: jest.fn(choice => void (lightOrDark.value = choice)),
        isWelcomed: ref(true),
        setWelcomed: jest.fn()
    };
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
    delete window.rockChatDesktop;
});

describe("the dialog", () => {
    test("is the settings window, named Settings, closed from its head", async () => {
        const w = mountSettings();

        const dialog = w.get("[role='dialog']");
        expect(document.getElementById(dialog.attributes("aria-labelledby") ?? "")?.textContent?.trim()).toBe("Settings");
        expect(dialog.classes()).toContain("is-window");
        // the large window, as its sections have the most to hold
        expect(dialog.classes()).toContain("is-large");

        await w.get("[data-testid='settings-close']").trigger("click");
        expect(w.emitted("close")).toHaveLength(1);
    });

    test("puts focus on the section shown as it opens, with no tooltip unasked", async () => {
        const w = mountSettings({ push: "on" });
        await settle();

        expect(document.activeElement).toBe(sectionRow(w, "you").element);
        await new Promise(resolve => setTimeout(resolve, 600));
        expect(document.querySelector("[role='tooltip']")).toBeNull();
    });

    test("stands centred in the frame, as every other dialog does", () => {
        const w = mountSettings();

        expect(w.get("[data-testid='dialog-scrim']").classes()).not.toContain("is-placed-top");
    });

    test("names the person and their campus, and not where the name comes from, since nothing here can change it", () => {
        const w = mountSettings();

        expect(w.get("[data-testid='settings-name']").text()).toBe("Jordan Lee");
        expect(plain(w.get("[data-testid='settings-meta']").text())).toBe("Downtown Campus");
        expect(w.text()).not.toContain("From your Cedar Hill profile");
    });

    test("draws no line under the name for a person with no campus", () => {
        const w = mountSettings({ campusName: null });

        expect(w.find("[data-testid='settings-meta']").exists()).toBe(false);
    });

    test("keeps a helper line only where a person would otherwise be surprised, and no other", async () => {
        // Blocked is the one browser state whose line is the only way out, so every kept line shows.
        const w = mountSettings({ push: "blocked" });

        // the Status group's line is her status as it stands, not help, so it is not counted
        const help = (): string[] => w.findAll(".chat-sg-sub").filter(line => !line.element.closest("[data-testid='status-row']")).map(line => plain(line.text()));
        expect(help()).toEqual([
            "Your email, mobile phone and badges on your card",
            "When off, only people in a private channel with you"
        ]);

        await openSection(w, "notifications");
        expect(help()).toEqual([
            "Allow it in browser settings, then reload",
            "Unless you set a channel yourself",
            // the email switch says what is emailed, since "away" alone does not
            "Mentions and direct messages you missed"
        ]);

        // what this computer keeps says so once for the section, since every choice in it is kept here
        await openSection(w, "appearance");
        expect(help()).toEqual([]);
        expect(plain(w.get("[data-testid='appearance-line']").text())).toBe("Kept on this computer. Light or dark follows Rock.");

        await openSection(w, "conversations");
        expect(help()).toEqual([
            "One line for each conversation, without previews",
            "New messages first, with Mark all as read",
            "On this computer. When off, Ctrl + Enter sends"
        ]);

        await openSection(w, "about");
        expect(help()).toEqual([]);
        expect(w.find("[data-testid='settings-foot']").exists()).toBe(false);
    });

    test("draws every button with the shared button part, small as a row's are, and none of its own", async () => {
        const w = mountSettings({ push: "on" });

        for (const key of ["you", "notifications", "appearance", "conversations", "about"]) {
            await openSection(w, key);
            // every button is a part's: the button, the icon button, a switch, a whole settings row, a section's row, or the segmented control's option
            expect(w.findAll("button").filter(button => !["chat-btn", "chat-icon-btn", "chat-switch", "chat-sg-row", "chat-row", "chat-seg-opt"].some(part => button.classes(part))).map(button => button.html())).toEqual([]);
            expect(w.findAllComponents(Button).every(button => button.props("size") === "sm")).toBe(true);
        }
        expect(w.find(".chat-ms-btn").exists()).toBe(false);
    });
});

// One window for everything: its sections down its side, the one picked beside them, and what a row
// leads to as a page in the same place, which Back and Escape leave one step at a time.
describe("the sections", () => {
    test("stand in their order down the window's side, the first shown, its name in the head", () => {
        const w = mountSettings();

        const nav = w.get("nav[aria-label='Settings sections']");
        expect(nav.findAll("[data-testid='settings-section'] [data-testid='row-name']").map(name => plain(name.text()))).toEqual(["You", "Notifications", "Appearance", "Conversations", "About"]);
        expect(heading(w)).toBe("You");
        expect(w.findAll("[aria-current='true']").map(row => row.attributes("data-section"))).toEqual(["you"]);
    });

    test("a section pressed takes the place of the one shown, in the one window", async () => {
        const w = mountSettings();
        const dialog = w.get("[role='dialog']").element;

        await openSection(w, "conversations");

        expect(heading(w)).toBe("Conversations");
        expect(w.find("[data-testid='settings-list']").exists()).toBe(true);
        expect(w.find("[data-testid='settings-status']").exists()).toBe(false);
        expect(w.get("[aria-current='true']").text()).toBe("Conversations");
        expect(w.get("[role='dialog']").element).toBe(dialog);
        expect(w.find("[data-testid='page-back']").exists()).toBe(false);
    });

    test("are one tab stop: the arrows go from one to the next, and only the one shown is tabbed to", async () => {
        const w = mountSettings();
        await settle();
        const stops = (): string[] => w.findAll("[data-testid='settings-section']").filter(row => row.attributes("tabindex") === "0").map(row => row.attributes("data-section") ?? "");
        expect(stops()).toEqual(["you"]);

        await press("ArrowDown");
        expect(document.activeElement).toBe(sectionRow(w, "notifications").element);
        await press("End");
        expect(document.activeElement).toBe(sectionRow(w, "about").element);

        (document.activeElement as HTMLElement).click();
        await settle();
        expect(heading(w)).toBe("About");
        expect(stops()).toEqual(["about"]);
    });

    test("opens at Notifications for a link that asks for it, and at the first again the next time", async () => {
        const w = mountSettings({ section: "notifications" });
        await settle();
        expect(heading(w)).toBe("Notifications");
        expect(document.activeElement).toBe(sectionRow(w, "notifications").element);

        await w.setProps({ isOpen: false });
        await w.setProps({ isOpen: true, section: null });
        await settle();
        expect(heading(w)).toBe("You");
    });

    test("Escape leaves a page for its section, then closes", async () => {
        const w = mountSettings({ section: "notifications" });
        await openNotifyPage(w, "words-row");
        expect(w.get("[data-testid='page-title']").text()).toBe("Highlight words");

        await press("Escape");
        expect(heading(w)).toBe("Notifications");
        expect(w.emitted("close")).toBeUndefined();

        await press("Escape");
        expect(w.emitted("close")).toHaveLength(1);
    });

    test("a section picked while a page is over the last one leaves that page", async () => {
        const w = mountSettings({ section: "notifications" });
        await openNotifyPage(w, "sounds-row");

        await openSection(w, "you");
        expect(heading(w)).toBe("You");
        await openSection(w, "notifications");
        expect(w.find("[data-testid='page-title']").exists()).toBe(false);
        expect(heading(w)).toBe("Notifications");
    });

    // The slide is for going into a page and Back. Another section is another place: what was shown
    // is replaced whole, its page with it, so the two are never drawn together. Vue's own transition
    // plays here as in a browser, which is what kept the old page drawn over the new section.
    test.each([
        ["notifications", "words-row", "Highlight words"],
        ["notifications", "sounds-row", "Sounds"],
        ["you", "blocked-people", "Blocked people"],
        ["about", "shortcuts-row", "Keyboard shortcuts"]
    ])("from a page over %s (%s), another section is there at once, alone, and the keyboard stays on its row", async (from, row, title) => {
        const w = mountSettings({ section: from }, false, undefined, { transition: false });
        await settle();
        const pages = (): HTMLElement[] => Array.from(document.querySelectorAll<HTMLElement>("[data-testid='surface-page']"));
        const before = pages()[0];
        await openNotifyPage(w, row);
        expect(w.get("[data-testid='page-title']").text()).toBe(title);
        expect(pages()).toHaveLength(2);

        const picked = sectionRow(w, "conversations").element as HTMLElement;
        picked.focus();
        picked.click();
        await settle();

        expect(heading(w)).toBe("Conversations");
        expect(pages()).toHaveLength(1);
        expect(pages()[0].querySelector("[data-testid='settings-list']")).not.toBeNull();
        // a page of its own, never the last section's sliding back into view with new words in it
        expect(pages()[0]).not.toBe(before);
        expect(document.activeElement).toBe(picked);
    });

    test("Back from a page shows its section at once, and focus goes back to its row", async () => {
        const w = mountSettings({ section: "notifications" }, false, undefined, { transition: false });
        await settle();
        const row = w.get("[data-testid='words-row']").element as HTMLElement;
        row.focus();
        await openNotifyPage(w, "words-row");

        await w.get("[data-testid='page-back']").trigger("click");
        await nextTick();

        expect(document.querySelectorAll("[data-testid='surface-page']")).toHaveLength(1);
        expect(document.activeElement).toBe(row);
    });
});

describe("on a phone", () => {
    test("opens at the list: the person first, then each section, with no section beside it", async () => {
        const w = mountSettings({ push: "on" }, true);
        await settle();

        expect(heading(w)).toBe("Settings");
        expect(w.findAll("[data-testid='settings-section']").map(row => plain(row.get(".chat-sg-title").text()))).toEqual(["Jordan Lee", "Notifications", "Appearance", "Conversations", "About"]);
        expect(plain(sectionRow(w, "you").text())).toContain("Downtown Campus");
        expect(plain(sectionRow(w, "notifications").get("[data-testid='setting-value']").text())).toBe("On");
        expect(w.find("[data-testid='settings-status']").exists()).toBe(false);
        expect(w.find("nav").exists()).toBe(false);
    });

    test("a row turns to its section; Back, then Back again, leave it and then settings", async () => {
        const w = mountSettings({}, true);
        await settle();
        (sectionRow(w, "conversations").element as HTMLElement).focus();
        await openSection(w, "conversations");
        expect(w.get("[data-testid='page-title']").text()).toBe("Conversations");
        expect(w.find("[data-testid='settings-list']").exists()).toBe(true);

        await w.get("[data-testid='page-back']").trigger("click");
        await settle();
        expect(w.find("[data-testid='page-title']").exists()).toBe(false);
        expect(document.activeElement).toBe(sectionRow(w, "conversations").element);
        expect(w.emitted("close")).toBeUndefined();

        await w.get("[data-testid='dialog-back']").trigger("click");
        expect(w.emitted("close")).toHaveLength(1);
    });

    test("a link to Notifications opens there, the list behind it", async () => {
        const w = mountSettings({ section: "notifications" }, true);
        await settle();
        expect(w.get("[data-testid='page-title']").text()).toBe("Notifications");

        await w.get("[data-testid='page-back']").trigger("click");
        await settle();
        expect(heading(w)).toBe("Settings");
    });

    // A phone's keyboard has no Cmd or Ctrl to send with, and no keys to list.
    test("offers no Enter choice and no shortcuts", async () => {
        const w = mountSettings({ section: "conversations" }, true);
        await settle();
        expect(w.find("[data-testid='switch-enter_sends']").exists()).toBe(false);
        w.unmount();

        const about = mountSettings({ section: "about" }, true);
        await settle();
        expect(about.find("[data-testid='shortcuts-row']").exists()).toBe(false);
    });

    test("says its choices are kept on this device, a phone being no computer", async () => {
        const w = mountSettings({ section: "appearance" }, true);
        await settle();
        expect(plain(w.get("[data-testid='appearance-line']").text())).toBe("Kept on this device. Light or dark follows Rock.");
    });
});

describe("what this computer keeps", () => {
    test("Text size is picked on the segmented control and kept by the computer, not told to the block", async () => {
        const w = mountSettings({ section: "appearance" });

        const sizes = w.findAll("[data-testid='text-size-option']");
        expect(sizes.map(size => plain(size.text()))).toEqual(["Small", "Default", "Large"]);
        expect(sizes.map(size => size.attributes("aria-checked"))).toEqual(["false", "true", "false"]);

        await sizes[2].trigger("click");
        expect(computer.setTextSize).toHaveBeenCalledWith("large");
        expect(w.findAll("[data-testid='text-size-option']").map(size => size.attributes("aria-checked"))).toEqual(["false", "false", "true"]);
        expect(Object.keys(w.emitted()).filter(name => ["notify", "toggle", "sidebar"].includes(name))).toEqual([]);
        // every message in chat takes the choice, so none is drawn here to try it on
        expect(w.find("[data-testid='text-size-sample']").exists()).toBe(false);
    });

    // Animations are this computer's, as Text size is: they match the computer until the person
    // says On, to keep the chat moving where the computer asks for less, or Off, to still it where
    // the computer asks for nothing. The chat's one answer to motion follows the choice.
    test("Animations match the computer until picked, and are kept by the computer, not told to the block", async () => {
        const w = mountSettings({ section: "appearance" });

        const row = w.get("[data-testid='animations']");
        expect(plain(row.get(".chat-sg-title").text())).toBe("Animations");
        const options = (): Array<[string, string | undefined]> => w.findAll("[data-testid='animations-option']").map(option => [plain(option.text()), option.attributes("aria-checked")]);
        expect(options()).toEqual([["Auto", "true"], ["On", "false"], ["Off", "false"]]);

        await w.findAll("[data-testid='animations-option']")[1].trigger("click");
        expect(computer.setAnimations).toHaveBeenCalledWith("on");
        expect(options().map(option => option[1])).toEqual(["false", "true", "false"]);
        await w.findAll("[data-testid='animations-option']")[2].trigger("click");
        expect(computer.setAnimations).toHaveBeenLastCalledWith("off");
        expect(Object.keys(w.emitted()).filter(name => ["notify", "toggle", "sidebar"].includes(name))).toEqual([]);
    });

    test("Animations on a phone say Auto, one word for it everywhere", async () => {
        const w = mountSettings({ section: "appearance" }, true);
        await settle();

        expect(w.findAll("[data-testid='animations-option']").map(option => plain(option.text()))).toEqual(["Auto", "On", "Off"]);
    });

    test("Enter sends is on until turned off, and kept by the computer", async () => {
        const w = mountSettings({ section: "conversations" });
        expect(switchOf(w, "enter_sends").attributes("aria-checked")).toBe("true");

        await switchOf(w, "enter_sends").trigger("click");
        expect(computer.setEnterSending).toHaveBeenCalledWith(false);
        expect(switchOf(w, "enter_sends").attributes("aria-checked")).toBe("false");
    });

    // A full browser refuses the write: the choice holds on the page, and would be gone without a word after a reload.
    test("a choice the browser could not keep says it lasts until a reload, with Try again", async () => {
        const w = mountSettings({ section: "appearance" });
        await settle();
        expect(w.find("[data-testid='text-size'] [data-testid='switch-note']").exists()).toBe(false);

        unkept.value.textSize = true;
        await settle();
        const note = w.get("[data-testid='text-size'] [data-testid='switch-note']");
        expect(plain(note.text())).toBe("Couldn't save this on this computer, so it lasts until you reload. Try again");
        expect(said("assertive")).toBe("Couldn't save this on this computer, so it lasts until you reload.");
        await note.get("[data-testid='note-retry']").trigger("click");
        expect(computer.setTextSize).toHaveBeenCalledWith("default");

        unkept.value.animations = true;
        await settle();
        const animationsNote = w.get("[data-testid='animations'] [data-testid='switch-note']");
        expect(plain(animationsNote.text())).toBe("Couldn't save this on this computer, so it lasts until you reload. Try again");
        await animationsNote.get("[data-testid='note-retry']").trigger("click");
        expect(computer.setAnimations).toHaveBeenCalledWith("system");

        unkept.value.enterSending = true;
        await openSection(w, "conversations");
        await w.get("[data-testid='switch-enter_sends'] [data-testid='note-retry']").trigger("click");
        expect(computer.setEnterSending).toHaveBeenCalledWith(true);
    });

    // Try again goes with the note once the choice is kept, so focus would fall to the page; it goes
    // to the row's choice instead, where a keyboard left it, for each of Appearance's choices.
    test.each([
        ["text-size", "textSize"],
        ["animations", "animations"],
        ["settings-appearance", "lightOrDark"]
    ] as const)("after Try again keeps the choice, focus is on %s's choice, not lost", async (row, key) => {
        lightOrDark.value = "system";
        const w = mountSettings({ section: "appearance" });
        await settle();
        unkept.value[key] = true;
        await settle();

        const retry = w.get(`[data-testid='${row}'] [data-testid='note-retry']`);
        (retry.element as HTMLElement).focus();
        await retry.trigger("click");
        unkept.value[key] = false;
        await settle();

        expect(w.find(`[data-testid='${row}'] [data-testid='note-retry']`).exists()).toBe(false);
        expect(document.activeElement?.getAttribute("role")).toBe("radio");
        expect(w.get(`[data-testid='${row}']`).element.contains(document.activeElement)).toBe(true);
        expect(document.activeElement?.getAttribute("tabindex")).toBe("0");
    });

    test.each([["with chat terms", { version: 1, body: "Be kind.", url: "https://example.org/terms" }, true], ["with none", null, false]])("About, in a church %s, reads them as it is shown, and its row opens them only to read", async (_church, text, isShown) => {
        const call = jest.fn(async () => ({ ok: true as const, status: 200, data: text }));
        const terms = createTerms(call);
        const w = mountSettings({ isOpen: false, section: "about", terms });
        await w.setProps({ isOpen: true });
        await settle();

        expect(call.mock.calls).toEqual([["chat_get_terms", {}]]);
        const row = w.find("[data-testid='terms-row']");
        expect(row.exists()).toBe(isShown);
        if (isShown) {
            await row.trigger("click");
            expect(terms.state).toMatchObject({ isOpen: true, isReading: true });
        }
    });

    test("the shortcuts page names the keys as they send now", async () => {
        const w = mountSettings({ section: "about" });
        await w.get("[data-testid='shortcuts-row']").trigger("click");
        await settle();

        const keysOf = (title: string): string[] => {
            const row = w.findAll("[data-testid='shortcut']").find(one => plain(one.get(".chat-sg-title").text()) === title)!;
            return row.findAll("kbd").map(key => key.text());
        };
        expect(w.get("[data-testid='page-title']").text()).toBe("Keyboard shortcuts");
        expect(keysOf("Send")).toEqual(["Enter"]);
        expect(keysOf("New line")).toEqual(["Shift", "Enter"]);
        expect(keysOf("Edit your last message")).toEqual(["Up"]);
        expect(keysOf("Bold")).toEqual(["Ctrl", "B"]);

        computer.setEnterSending(false);
        await nextTick();
        expect(keysOf("Send")).toEqual(["Ctrl", "Enter"]);
        expect(keysOf("New line")).toEqual(["Enter"]);
    });
});

// The desktop app holds its own light or dark and whether it opens with the computer. A browser has
// neither, so it offers neither.
describe("the desktop app", () => {
    let appearance: LightOrDark;
    let isAtStart: boolean;

    /** The app around the page, as its preload answers; a refused change answers what still holds. */
    function standInApp(isRefusing = false): void {
        appearance = "system";
        isAtStart = false;
        window.rockChatDesktop = {
            appearance: jest.fn((value?: LightOrDark) => Promise.resolve(value && !isRefusing ? appearance = value : appearance)),
            startup: jest.fn((value?: boolean) => Promise.resolve(value !== undefined && !isRefusing ? isAtStart = value : isAtStart))
        } as unknown as Window["rockChatDesktop"];
    }

    test("in a browser there is no such section, no light or dark to pick, and the line says what decides it", async () => {
        const w = mountSettings({ section: "appearance" });
        await settle();

        expect(w.find("[data-section='desktop']").exists()).toBe(false);
        expect(w.find("[data-testid='settings-appearance']").exists()).toBe(false);
        expect(w.text()).toContain("Light or dark follows Rock.");
    });

    // Where chat is its own whole page in a browser, as on the Chat site, nothing else on the page
    // decides light or dark, so the person does, for this computer, with the app's own control.
    test("where chat is its own whole page, light or dark is this computer's, picked with the same control", async () => {
        lightOrDark.value = "system";
        const w = mountSettings({ section: "appearance" });
        await settle();

        const options = (): Array<[string, string | undefined]> => w.findAll("[data-testid='appearance-option']").map(option => [plain(option.text()), option.attributes("aria-checked")]);
        expect(plain(w.get("[data-testid='settings-appearance'] .chat-sg-title").text())).toBe("Light or dark");
        expect(options()).toEqual([["Auto", "true"], ["Light", "false"], ["Dark", "false"]]);
        expect(plain(w.get("[data-testid='appearance-line']").text())).toBe("Kept on this computer.");
        expect(w.text()).not.toContain("Light or dark follows Rock.");
        expect(w.text()).not.toContain("For this app only");

        await w.findAll("[data-testid='appearance-option']")[2].trigger("click");
        await settle();
        expect(computer.setLightOrDark).toHaveBeenCalledWith("dark");
        expect(options().map(option => option[1])).toEqual(["false", "false", "true"]);
    });

    test("on a phone's own page, light or dark says Auto as everywhere, and is kept on the device", async () => {
        lightOrDark.value = "light";
        const w = mountSettings({ section: "appearance" }, true);
        await settle();

        expect(w.findAll("[data-testid='appearance-option']").map(option => [plain(option.text()), option.attributes("aria-checked")])).toEqual([["Auto", "false"], ["Light", "true"], ["Dark", "false"]]);
        expect(plain(w.get("[data-testid='appearance-line']").text())).toBe("Kept on this device.");
    });

    test("light or dark this computer could not keep says so under it, and Try again asks once more", async () => {
        lightOrDark.value = "dark";
        unkept.value = { ...unkept.value, lightOrDark: true };
        const w = mountSettings({ section: "appearance" });
        await settle();

        const note = w.get("[data-testid='settings-appearance'] [data-testid='switch-note']");
        expect(plain(note.text())).toContain("Couldn't save this on this computer, so it lasts until you reload.");
        await note.get("button").trigger("click");
        expect(computer.setLightOrDark).toHaveBeenCalledWith("dark");
    });

    // The desktop app keeps light or dark itself, so the page's own is never offered beside it.
    test("in the desktop app light or dark is the app's alone, even where the page could keep its own", async () => {
        standInApp();
        lightOrDark.value = "dark";
        const w = mountSettings({ section: "appearance" });
        await settle();

        expect(w.findAll("[data-testid='settings-appearance']")).toHaveLength(1);
        expect(w.findAll("[data-testid='appearance-option']").map(option => option.attributes("aria-checked"))).toEqual(["true", "false", "false"]);
        expect(w.find("[data-testid='settings-appearance'] .chat-sg-sub").exists()).toBe(false);
        expect(plain(w.get("[data-testid='appearance-line']").text())).toBe("Kept on this computer.");
        await w.findAll("[data-testid='appearance-option']")[1].trigger("click");
        await settle();
        expect(appearance).toBe("light");
        expect(computer.setLightOrDark).not.toHaveBeenCalled();
    });

    // Auto is one word wherever it is offered, and each thing is said once: the section's one line
    // says where its choices are kept, and no line repeats another's sentence.
    test.each(["a Rock page", "chat's whole page", "the desktop app"])("in Appearance on %s, no line under a choice repeats another", async place => {
        if (place === "chat's whole page") {
            lightOrDark.value = "system";
        }
        if (place === "the desktop app") {
            standInApp();
        }
        const w = mountSettings({ section: "appearance" });
        await settle();

        const sentences = w.findAll(".chat-sg-sub, .chat-ap-cap").flatMap(line => plain(line.text()).split(/(?<=\.)\s+/));
        expect(sentences.length).toBeGreaterThan(0);
        expect(new Set(sentences).size).toBe(sentences.length);
        const autos = w.findAll("[data-testid='appearance-option'], [data-testid='animations-option']").filter(option => option.attributes("data-value") === "system" || plain(option.text()) === "Auto");
        expect(autos.map(option => plain(option.text()))).toEqual(place === "a Rock page" ? ["Auto"] : ["Auto", "Auto"]);
    });

    // Each choice of a few stands in a settings row, which gives every one the same width, so on a
    // page with several their segments line up one under another; no row sizes its own.
    test.each(["a Rock page", "chat's whole page", "the desktop app"])("in Appearance on %s, every choice stands in a settings row, sized by the row alone", async place => {
        if (place === "chat's whole page") {
            lightOrDark.value = "system";
        }
        if (place === "the desktop app") {
            standInApp();
        }
        const w = mountSettings({ section: "appearance" });
        await settle();

        const choices = w.findAll("[role='radiogroup']");
        expect(choices).toHaveLength(place === "a Rock page" ? 2 : 3);
        for (const choice of choices) {
            expect(choice.element.parentElement?.classList.contains("chat-sg-row")).toBe(true);
            expect(choice.element.parentElement?.classList.contains("has-choice")).toBe(true);
            expect(choice.attributes("style") ?? "").not.toMatch(/width/);
        }
        const sources = ["appearanceChoices.partial.obs", "chatSettings.partial.obs"].map(file => readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components", file), "utf8"));
        for (const source of sources) {
            expect(source).not.toMatch(/<Segmented[^>]*\sclass=/);
        }
    });

    test("an app older than these choices offers neither, and still signs out", async () => {
        window.rockChatDesktop = {} as Window["rockChatDesktop"];
        const w = mountSettings({ section: "desktop" });
        await settle();

        expect(w.find("[data-testid='switch-startup']").exists()).toBe(false);
        expect(w.find("[data-testid='sign-out-ask']").exists()).toBe(true);
        await openSection(w, "appearance");
        expect(w.find("[data-testid='settings-appearance']").exists()).toBe(false);
    });

    test("Light or dark is the app's own, read from it and set in it", async () => {
        standInApp();
        const w = mountSettings({ section: "appearance" });
        await settle();

        const options = (): Array<[string, string | undefined]> => w.findAll("[data-testid='appearance-option']").map(option => [plain(option.text()), option.attributes("aria-checked")]);
        expect(options()).toEqual([["Auto", "true"], ["Light", "false"], ["Dark", "false"]]);
        expect(w.find("[data-testid='settings-appearance'] .chat-sg-sub").exists()).toBe(false);
        expect(plain(w.get("[data-testid='appearance-line']").text())).toBe("Kept on this computer.");
        expect(w.text()).not.toContain("Light or dark follows Rock.");

        await w.findAll("[data-testid='appearance-option']")[2].trigger("click");
        await settle();
        expect(appearance).toBe("dark");
        expect(options().map(option => option[1])).toEqual(["false", "false", "true"]);
    });

    test("Open when my computer starts is the app's, and one it refuses goes back and says so", async () => {
        standInApp();
        const w = mountSettings({ section: "desktop" });
        await settle();
        expect(switchOf(w, "startup").attributes("aria-checked")).toBe("false");
        await switchOf(w, "startup").trigger("click");
        await settle();
        expect(isAtStart).toBe(true);
        expect(switchOf(w, "startup").attributes("aria-checked")).toBe("true");
        w.unmount();

        standInApp(true);
        const refused = mountSettings({ section: "desktop" });
        await settle();
        await switchOf(refused, "startup").trigger("click");
        await settle();
        expect(switchOf(refused, "startup").attributes("aria-checked")).toBe("false");
        // said in the row where it was asked, and to a screen reader as it happens
        expect(plain(refused.get("[data-testid='switch-startup'] [data-testid='switch-note']").text())).toBe("This computer didn’t allow it. Allow Rock Chat in its startup settings.");
        expect(said("assertive")).toBe("This computer didn’t allow it. Allow Rock Chat in its startup settings.");
    });

    test("reads both again on each opening, since the tray changes them too", async () => {
        standInApp();
        const w = mountSettings({ section: "desktop" });
        await settle();
        isAtStart = true;

        await w.setProps({ isOpen: false });
        await w.setProps({ isOpen: true });
        await settle();
        expect(switchOf(w, "startup").attributes("aria-checked")).toBe("true");
    });

    test("its Notifications row goes to the switch itself, with the keyboard on it", async () => {
        standInApp();
        const w = mountSettings({ section: "desktop", push: "on" });
        await settle();
        expect(plain(w.get("[data-testid='desktop-notifications'] [data-testid='setting-value']").text())).toBe("On");

        await w.get("[data-testid='desktop-notifications']").trigger("click");
        await settle();
        expect(heading(w)).toBe("Notifications");
        expect(document.activeElement).toBe(switchOf(w, "push").element);
    });

    test("Sign out of every desktop app asks first, on Cancel, and only its yes signs out", async () => {
        standInApp();
        const w = mountSettings({ section: "desktop" });
        await settle();

        const button = w.get("[data-testid='sign-out-ask']");
        expect(button.attributes("aria-label")).toBe("Sign out of Rock everywhere");
        expect(w.get("[data-testid='sign-out-apps']").text()).toContain("Signs you out of Rock everywhere, your browsers included");
        (button.element as HTMLElement).focus();
        await button.trigger("click");
        await settle();
        const dialog = w.findAll("[role='dialog']").find(one => one.text().includes("Sign out of Rock everywhere?"))!;
        expect(dialog.text()).toContain("You'll be signed out on every computer and phone, in your apps and your browsers, this computer too.");
        expect(plain(document.activeElement?.textContent ?? "")).toBe("Cancel");

        // Escape answers no, and the window stays
        await press("Escape");
        await leaveEnds();
        expect(w.find("[data-testid='dialog-confirm']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='sign-out-ask']").element);
        expect(w.emitted("close")).toBeUndefined();
        expect(w.emitted("signOutApps")).toBeUndefined();

        await w.get("[data-testid='sign-out-ask']").trigger("click");
        await settle();
        await w.get("[data-testid='dialog-confirm']").trigger("click");
        await settle();
        expect(w.emitted("signOutApps")).toHaveLength(1);
        expect(w.find("[data-testid='sign-out-apps'] [data-testid='switch-note']").exists()).toBe(false);
    });

    // The shell holds how it went, so the window draws it whenever and wherever it is open.
    test("a sign-out that failed says so in its row, with Try again, and is busy while it is asked", async () => {
        standInApp();
        const w = mountSettings({ section: "desktop", appSignOut: "failed" });
        await settle();

        const note = w.get("[data-testid='sign-out-apps'] [data-testid='switch-note']");
        expect(plain(note.text())).toBe("Couldn't sign you out of Rock everywhere. Try again");
        await note.get("[data-testid='note-retry']").trigger("click");
        expect(w.emitted("signOutApps")).toHaveLength(1);

        await w.setProps({ appSignOut: "busy" });
        expect(w.find("[data-testid='sign-out-apps'] [data-testid='switch-note']").exists()).toBe(false);
        expect(w.get("[data-testid='sign-out-ask']").attributes("aria-busy")).toBe("true");
    });

    test("a sign-out that fails while another section is shown says so there, once", async () => {
        standInApp();
        const w = mountSettings({ section: "you", appSignOut: "busy" });
        await settle();
        expect(w.find("[data-testid='sign-out-failed']").exists()).toBe(false);

        await w.setProps({ appSignOut: "failed" });
        expect(plain(w.get("[data-testid='sign-out-failed']").text())).toBe("Couldn't sign you out of Rock everywhere. Try again");
        expect(said("assertive")).toBe("Couldn't sign you out of Rock everywhere.");

        await openSection(w, "desktop");
        expect(w.find("[data-testid='sign-out-failed']").exists()).toBe(false);
        expect(w.find("[data-testid='sign-out-apps'] [data-testid='switch-note']").exists()).toBe(true);
    });

    test("leaving the section drops the sign-out's question", async () => {
        standInApp();
        const w = mountSettings({ section: "desktop" });
        await settle();
        await w.get("[data-testid='sign-out-ask']").trigger("click");
        await settle();
        expect(w.find("[data-testid='dialog-confirm']").exists()).toBe(true);

        await openSection(w, "you");
        await openSection(w, "desktop");
        await leaveEnds();

        expect(w.find("[data-testid='dialog-confirm']").exists()).toBe(false);
    });
});

describe("what others see, and who can reach her", () => {
    test("are the two switches, each under its own label, as the person's own setting stands", () => {
        const w = mountSettings();

        const labelOf = (id: string): string | undefined => document.getElementById(w.get(`[data-testid='${id}'] [role='group']`).attributes("aria-labelledby") ?? "")?.textContent?.trim();
        expect(labelOf("settings-profile")).toBe("What others see");
        expect(labelOf("settings-reach")).toBe("Who can reach you");
        expect(switchOf(w, "profile_details").attributes("aria-checked")).toBe("true");
        expect(switchOf(w, "open_dm").attributes("aria-checked")).toBe("false");
        expect(plain(w.get("[data-testid='settings-profile'] [data-testid='switch-profile_details']").text())).toBe("Show public profile details Your email, mobile phone and badges on your card");
        expect(plain(w.get("[data-testid='settings-reach'] [data-testid='switch-open_dm']").text())).toBe("Anyone can message me When off, only people in a private channel with you");
    });

    test("names each switch by its label and describes it by the line under it", () => {
        const w = mountSettings();

        const openDm = switchOf(w, "open_dm");
        expect(document.getElementById(openDm.attributes("aria-labelledby") ?? "")?.textContent).toBe("Anyone can message me");
        expect(document.getElementById(openDm.attributes("aria-describedby") ?? "")?.textContent?.trim()).toBe("When off, only people in a private channel with you");
        const details = switchOf(w, "profile_details");
        expect(document.getElementById(details.attributes("aria-labelledby") ?? "")?.textContent).toBe("Show public profile details");
        expect(document.getElementById(details.attributes("aria-describedby") ?? "")?.textContent?.trim()).toBe("Your email, mobile phone and badges on your card");
    });

    test("a press on a row's words toggles its switch, as a label does", async () => {
        const w = mountSettings();
        // after the dialog has put focus where it opens
        await settle();

        await w.get("[data-testid='switch-open_dm'] .chat-sg-txt").trigger("click");

        expect(w.emitted("toggle")).toEqual([["open_dm", true]]);
        expect(document.activeElement).toBe(switchOf(w, "open_dm").element);
    });

    test("tells the block the setting and its new value", async () => {
        const w = mountSettings();

        await switchOf(w, "profile_details").trigger("click");
        await switchOf(w, "open_dm").trigger("click");

        expect(w.emitted("toggle")).toEqual([["profile_details", false], ["open_dm", true]]);
    });

    test("a refused save's note carries the server's sentence and Try again, which asks again and gives focus back to its switch", async () => {
        const retry = jest.fn();
        const w = mountSettings({ notes: { open_dm: { kind: "error", text: "Chat is not available to you right now.", retry } } });

        const refused = w.get("[data-testid='switch-open_dm'] [data-testid='switch-note']");
        expect(refused.attributes("data-kind")).toBe("error");
        expect(plain(refused.text())).toBe("Chat is not available to you right now. Try again");
        expect(hasIcon(w, refused, "alert")).toBe(true);
        // The switch is described by its note, so a screen reader hears why with the switch.
        expect(document.getElementById(switchOf(w, "open_dm").attributes("aria-describedby")?.split(" ").pop() ?? "")?.textContent).toContain("Chat is not available to you right now.");

        // after the dialog has put focus where it opens
        await settle();
        await refused.get("[data-testid='note-retry']").trigger("click");

        expect(retry).toHaveBeenCalledTimes(1);
        // Try again is not a press on the row, which would toggle the switch too.
        expect(w.emitted("toggle")).toBeUndefined();
        expect(document.activeElement).toBe(switchOf(w, "open_dm").element);
    });
});

// The person's own list: Compact, one line for each conversation, and Unread on top, the
// conversations with news in a first section with Mark all as read. Each is off until she turns it
// on, and each is hers alone, saved for every device of hers; nobody else's list changes.
describe("Conversation list", () => {
    const section = "conversations";

    function listGroup(w: VueWrapper): ReturnType<VueWrapper["get"]> {
        return w.get("[data-testid='settings-list']");
    }

    test("is a group of two switches, first in Conversations", () => {
        const w = mountSettings({ section });

        expect(w.get("[role='group'][aria-labelledby]").element).toBe(listGroup(w).get("[role='group']").element);
        const group = listGroup(w).get("[role='group']");
        expect(document.getElementById(group.attributes("aria-labelledby") ?? "")?.textContent?.trim()).toBe("Your list");
        expect(listGroup(w).findAll("[data-testid^='switch-']").map(row => row.attributes("data-testid"))).toEqual(["switch-sidebar_density", "switch-sidebar_unread_first"]);
    });

    test("says under each switch what it does to the list", () => {
        const w = mountSettings({ section });

        expect(plain(w.get("[data-testid='switch-sidebar_density']").text())).toBe("Compact One line for each conversation, without previews");
        expect(plain(w.get("[data-testid='switch-sidebar_unread_first']").text())).toBe("Unread on top New messages first, with Mark all as read");
    });

    test("draws both off for a person with no stored choice", () => {
        const w = mountSettings({ section });

        expect(switchOf(w, "sidebar_density").attributes("aria-checked")).toBe("false");
        expect(switchOf(w, "sidebar_unread_first").attributes("aria-checked")).toBe("false");
    });

    test("draws each as her settings stand", () => {
        const w = mountSettings({ section, sidebar: { sidebar_density: "compact", sidebar_unread_first: true } });

        expect(switchOf(w, "sidebar_density").attributes("aria-checked")).toBe("true");
        expect(switchOf(w, "sidebar_unread_first").attributes("aria-checked")).toBe("true");
    });

    test("tells the block the choice: Compact by its density, Unread on top as a switch", async () => {
        const w = mountSettings({ section });

        await switchOf(w, "sidebar_density").trigger("click");
        await switchOf(w, "sidebar_unread_first").trigger("click");
        await w.setProps({ sidebar: { sidebar_density: "compact", sidebar_unread_first: true } });
        await switchOf(w, "sidebar_density").trigger("click");

        expect(w.emitted("sidebar")).toEqual([["sidebar_density", "compact"], ["sidebar_unread_first", true], ["sidebar_density", "comfortable"]]);
    });

    test("a refused save's note stands under its switch, as every settings row shows one", () => {
        const retry = jest.fn();
        const w = mountSettings({ section, sidebarNotes: { sidebar_unread_first: { kind: "error", text: "Chat is not available to you right now.", retry } } });

        const refused = w.get("[data-testid='switch-sidebar_unread_first'] [data-testid='switch-note']");
        expect(plain(refused.text())).toBe("Chat is not available to you right now. Try again");
        expect(w.find("[data-testid='switch-sidebar_density'] [data-testid='switch-note']").exists()).toBe(false);
    });
});

// A save that lands shows nothing: the switch already shows it. Nothing in the head, nothing under
// the switch, and the switch never dims while its save is out.
describe("a save that lands", () => {
    test("shows no word in the head and no busy switch", () => {
        const w = mountSettings();

        expect(w.find("[data-testid='settings-save']").exists()).toBe(false);
        expect(w.text()).not.toMatch(/Saving|Saved/);
        expect(w.findAll("[role='switch'][aria-busy]")).toHaveLength(0);
        expect(w.findAll("[data-testid='switch-note']")).toHaveLength(0);
    });
});

describe("what is said aloud", () => {
    // The settings' news is the shell's to say; the dialog draws no live region of its own and is
    // where the chat's one voice speaks from while it is open.
    test("reads the settings' news said while it is open politely, and a failed save assertively, from inside it", async () => {
        const w = mountSettings();
        await settle();
        expect(w.findAll("[aria-live]:not([data-testid^='announcer-'])")).toHaveLength(0);

        speak("Starred");
        expect(said()).toBe("Starred");
        expect(said("assertive")).toBe("");

        speak("Not saved. Chat is read only tonight.", "assertive");
        expect(said("assertive")).toBe("Not saved. Chat is read only tonight.");
        expect(said()).not.toBe("Not saved. Chat is read only tonight.");
    });
});

describe("this browser's notifications", () => {
    const section = "notifications";

    // Whether its switch stands on, the line under it, which says what off means here or what there
    // is to do, and whether it is greyed, since nothing here can turn it on.
    const rows: Array<[string, boolean, string | null, boolean]> = [
        ["offered", false, "Nothing pops up on this browser", false],
        ["off", false, "Nothing pops up on this browser", false],
        ["asking", true, "Choose Allow in your browser", false],
        // from the click until the register settles, with the browser's box closed or never shown
        ["turning_on", true, null, false],
        ["on", true, null, false],
        ["blocked", false, "Allow it in browser settings, then reload", true],
        // A sign-in that ends with the browser session gets none, and nothing to press: a phone-number
        // sign-in has no Keep me logged in box to point at.
        ["not_kept", false, "Can't be turned on here, because your sign-in ends when the browser closes", true],
        // the reason it is not set up is nothing a person can act on
        ["unavailable", false, "Not available", true]
    ];

    test.each(rows)("in its %s state says so and offers what it can", async (state, isOn, description, isGreyed) => {
        const w = mountSettings({ section, push: state });

        const row = w.get("[data-testid='switch-push']");
        expect(row.attributes("data-state")).toBe(state);
        expect(row.get(".chat-sg-title").text()).toBe("Notifications");
        expect(switchOf(w, "push").attributes("aria-checked")).toBe(String(isOn));
        const desc = row.find(".chat-sg-sub");
        expect(desc.exists() ? desc.text() : null).toBe(description);
        expect(switchOf(w, "push").attributes("aria-disabled")).toBe(isGreyed ? "true" : undefined);

        if (isGreyed) {
            await switchOf(w, "push").trigger("click");
            expect(w.emitted("pushOn")).toBeUndefined();
        }
    });

    test("stands first, in a group named for this browser, or this computer in the desktop app", () => {
        const labelOf = (w: VueWrapper): string | undefined => document.getElementById(w.get("[data-testid='settings-device'] [role='group']").attributes("aria-labelledby") ?? "")?.textContent?.trim();
        const w = mountSettings({ section });
        expect(labelOf(w)).toBe("This browser");
        expect(w.get("[data-testid='settings-device']").find("[data-testid='switch-push']").exists()).toBe(true);
        expect(w.get("[data-testid='settings-devices']").find("[data-testid='switch-reaction_push']").exists()).toBe(true);
        w.unmount();

        window.rockChatDesktop = {} as Window["rockChatDesktop"];
        expect(labelOf(mountSettings({ section }))).toBe("This computer");
    });

    test("turning it on asks the block, and asks nothing more while the browser is asking", async () => {
        const w = mountSettings({ section, push: "offered" });

        await switchOf(w, "push").trigger("click");
        expect(w.emitted("pushOn")).toHaveLength(1);

        // it stands on at once and passes no press on until the register settles, whether or not the browser asked
        for (const push of ["asking", "turning_on"]) {
            await w.setProps({ push });
            expect(switchOf(w, "push").attributes("aria-checked")).toBe("true");
            await switchOf(w, "push").trigger("click");
            expect(w.emitted("pushOn")).toHaveLength(1);
            expect(w.emitted("pushOff")).toBeUndefined();
        }
    });

    test("turning it off asks the block", async () => {
        const w = mountSettings({ section, push: "on" });

        await switchOf(w, "push").trigger("click");

        expect(w.emitted("pushOff")).toHaveLength(1);
    });

    test("the reaction switch is its title alone, with this browser off or on, since a line beside Off read as a contradiction", async () => {
        const w = mountSettings({ section, push: "offered" });

        expect(switchOf(w, "reaction_push").attributes("aria-checked")).toBe("true");
        expect(plain(w.get("[data-testid='switch-reaction_push']").text())).toBe("Notify me about reactions to my messages");

        await w.setProps({ push: "on" });
        expect(plain(w.get("[data-testid='switch-reaction_push']").text())).toBe("Notify me about reactions to my messages");

        await switchOf(w, "reaction_push").trigger("click");
        expect(w.emitted("toggle")).toEqual([["reaction_push", false]]);
    });

    test("says nothing of where each conversation's own setting lives, which is not here", () => {
        const w = mountSettings({ section });

        expect(w.text()).not.toContain("Each conversation sets its own");
    });
});

describe("Blocked people", () => {
    const sam = { person_alias_guid: "a0000005-0000-4000-8000-000000000000", nick_name: "Sam", last_name: "Ortiz", avatar_url: null };
    const gone = { person_alias_guid: "a0000006-0000-4000-8000-000000000000", nick_name: null, last_name: null, avatar_url: null };
    const ben = { person_alias_guid: "a0000008-0000-4000-8000-000000000000", nick_name: "Ben", last_name: "Okafor", avatar_url: null };
    const list = (extra: Record<string, unknown> = {}): Record<string, unknown> => ({ people: [sam, gone], listState: "loaded", busy: {}, notes: {}, ...extra });

    /** The row, under Who can reach you, that turns the window into the page. */
    function blockedRow(w: VueWrapper): ReturnType<VueWrapper["get"]> {
        return w.get("[data-testid='settings-reach'] [data-testid='blocked-people']");
    }

    /** Turns the window to the Blocked people page, from its row, focused first as a keyboard would be. */
    async function openPage(w: VueWrapper): Promise<void> {
        await settle();
        (blockedRow(w).element as HTMLElement).focus();
        await blockedRow(w).trigger("click");
        await settle();
    }

    /** The dialog Unblock asks in, over the window, or null while it asks nothing. */
    function askDialog(): HTMLElement | null {
        return document.querySelector<HTMLElement>("[data-testid='dialog-confirm']")?.closest<HTMLElement>("[role='dialog']") ?? null;
    }

    /** Presses a row's Unblock, which asks in a dialog, then the dialog's own Unblock, which is the yes. */
    async function unblockRow(w: VueWrapper, index: number): Promise<void> {
        const button = w.findAll<HTMLButtonElement>("[data-testid='blocked-unblock']")[index];
        button.element.focus();
        await button.trigger("click");
        await settle();
        const yes = w.get<HTMLButtonElement>("[data-testid='dialog-confirm']");
        yes.element.focus();
        await yes.trigger("click");
        await settle();
    }

    test("is a row under Who can reach you with how many are blocked and a chevron, not a group of its own", () => {
        const w = mountSettings({ blocked: list() });

        expect(w.find("[data-testid='settings-blocked']").exists()).toBe(false);
        const row = blockedRow(w);
        expect(row.element.tagName).toBe("BUTTON");
        expect(row.get(".chat-sg-title").text()).toBe("Blocked people");
        expect(plain(row.get("[data-testid='setting-value']").text())).toBe("2");
        expect(hasIcon(w, row, "right")).toBe(true);
        expect(w.find("[data-testid='blocked-row']").exists()).toBe(false);
    });

    test("says None on the row when nobody is blocked, and no count before the list is read", () => {
        expect(plain(blockedRow(mountSettings({ blocked: list({ people: [] }) })).get("[data-testid='setting-value']").text())).toBe("None");
        wrapper?.unmount();

        expect(plain(blockedRow(mountSettings({ blocked: list({ listState: "loading" }) })).get("[data-testid='setting-value']").text())).toBe("");
    });

    test("keeps its chevron while the list loads and after it failed, since it still leads to the page", () => {
        for (const listState of ["loading", "failed"]) {
            const w = mountSettings({ blocked: list({ listState }) });
            expect(hasIcon(w, blockedRow(w), "right")).toBe(true);
            w.unmount();
        }
    });

    test("turns the one dialog into the Blocked people page, with Back and its title, focus on the page itself; Escape returns to the row", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        expect(document.querySelectorAll("[role='dialog']")).toHaveLength(1);
        expect(w.get("[data-testid='page-title']").text()).toBe("Blocked people");
        // focus is on the page itself, named by its title, so a screen reader says where the person is
        expect(document.activeElement).toBe(document.querySelector("[role='group'][aria-label='Blocked people']"));
        expect(w.findAll("[data-testid='blocked-row']").map(r => plain(r.get(".chat-sg-title").text()))).toEqual(["Sam Ortiz", "Someone no longer in chat"]);

        await w.get("[role='dialog']").trigger("keydown", { key: "Escape" });
        await settle();
        expect(w.find("[data-testid='page-title']").exists()).toBe(false);
        expect(w.emitted("close")).toBeUndefined();
        expect(document.activeElement).toBe(blockedRow(w).element);
    });

    test("draws each person with their face and Unblock, one the church no longer lists as someone no longer in chat", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        expect(w.findAll("[data-testid='blocked-row']").every(row => row.findComponent(Avatar).exists())).toBe(true);
        expect(w.findAll("[data-testid='blocked-unblock']").map(b => b.attributes("aria-label"))).toEqual(["Unblock Sam Ortiz", "Unblock Someone no longer in chat"]);
        expect(w.findAllComponents(Button).filter(b => !!b.element.closest("[data-testid='blocked-row']")).every(b => b.props("size") === "sm")).toBe(true);
    });

    test("Unblock asks in a dialog over the window, by full name, naming what changes, and tells the block nothing until its yes", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        await w.findAll("[data-testid='blocked-unblock']")[0].trigger("click");
        await settle();

        expect(w.emitted("unblock")).toBeUndefined();
        expect(askDialog()!.querySelector(".chat-dialog-title")?.textContent).toBe("Unblock Sam Ortiz?");
        expect(askDialog()!.querySelector(".chat-dialog-body")?.textContent).toBe("They can message you, and you'll see their messages.");
        // a stray Enter keeps them blocked
        expect(document.activeElement).toBe(w.get("[data-testid='dialog-cancel']").element);
        // the row stays a row under the question
        expect(plain(w.findAll("[data-testid='blocked-row']")[0].get(".chat-sg-title").text())).toBe("Sam Ortiz");

        await w.get("[data-testid='dialog-confirm']").trigger("click");
        expect(w.emitted("unblock")).toEqual([[sam]]);
    });

    test("Cancel, or Escape, keeps them blocked and gives focus back to the row's Unblock", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        await w.findAll("[data-testid='blocked-unblock']")[0].trigger("click");
        await settle();
        await w.get("[data-testid='dialog-cancel']").trigger("click");
        await settle();
        expect(askDialog()).toBeNull();
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[0].element);

        await w.findAll("[data-testid='blocked-unblock']")[1].trigger("click");
        await settle();
        expect(askDialog()!.querySelector(".chat-dialog-title")?.textContent).toBe("Unblock someone no longer in chat?");
        await w.get("[data-testid='dialog-cancel']").trigger("keydown", { key: "Escape" });
        await settle();
        expect(askDialog()).toBeNull();
        // the page stays: Escape was the question's
        expect(w.get("[data-testid='page-title']").text()).toBe("Blocked people");
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[1].element);
        expect(w.emitted("unblock")).toBeUndefined();
    });

    test("closing the window drops the question", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);
        await w.findAll("[data-testid='blocked-unblock']")[0].trigger("click");
        await settle();

        await w.setProps({ isOpen: false });
        await settle();
        await w.setProps({ isOpen: true });
        await settle();
        expect(askDialog()).toBeNull();
    });

    test("after its yes the row's Unblock is held while the unblock is out, with focus on it", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);
        await unblockRow(w, 0);

        expect(w.find("[data-testid='dialog-confirm']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[0].element);
        await w.setProps({ blocked: list({ busy: { [sam.person_alias_guid]: true } }) });
        const held = w.findAll("[data-testid='blocked-unblock']")[0];
        expect(held.attributes("aria-busy")).toBe("true");
        await held.trigger("click");
        await settle();
        expect(w.find("[data-testid='dialog-confirm']").exists()).toBe(false);
        expect(w.emitted("unblock")).toHaveLength(1);
    });

    test("an unblock that lands says so and moves focus to the next row's Unblock, else the one before, else the empty page", async () => {
        const w = mountSettings({ blocked: list({ people: [sam, ben, gone] }) });
        await openPage(w);

        await unblockRow(w, 0);
        await w.setProps({ blocked: list({ people: [ben, gone] }) });
        await settle();
        expect(said()).toBe("Unblocked Sam Ortiz");
        expect(document.activeElement?.getAttribute("aria-label")).toBe("Unblock Ben Okafor");
        await leaveEnds();

        await unblockRow(w, 1);
        await w.setProps({ blocked: list({ people: [ben] }) });
        await settle();
        expect(said()).toBe("Unblocked Someone no longer in chat");
        expect(document.activeElement?.getAttribute("aria-label")).toBe("Unblock Ben Okafor");
        await leaveEnds();

        await unblockRow(w, 0);
        await w.setProps({ blocked: list({ people: [] }) });
        await settle();
        expect(said()).toBe("Unblocked Ben Okafor");
        await leaveEnds();
        expect(document.activeElement).toBe(w.get("[data-testid='blocked-empty']").element);
    });

    // The empty page waits for the last row's Leave motion, so unblocking the only person is seen
    // to go before No one blocked takes its place.
    test("unblocking the only person: the row fades in its list first, then the empty page shows and takes focus", async () => {
        const w = mountSettings({ blocked: list({ people: [sam] }) });
        await openPage(w);
        await unblockRow(w, 0);

        await w.setProps({ blocked: list({ people: [] }) });
        await settle();
        expect(said()).toBe("Unblocked Sam Ortiz");
        expect(w.find("[data-testid='blocked-empty']").exists()).toBe(false);
        expect(w.get("[data-testid='blocked-row']").classes()).toContain("is-leaving");

        await leaveEnds();
        expect(w.find("[data-testid='blocked-row']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='blocked-empty']").element);
    });

    // Try again under a refused unblock asks it again through the blocks; the row's unblock is then
    // out again, so the page holds its Unblock, says it once it lands and moves focus as it does the first time.
    test("Try again on a refused unblock is held, said and followed by focus as its first try was", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);
        await unblockRow(w, 0);
        // the blocks drop the note and hold the row as they ask again, before Try again is told on
        const retry = jest.fn(() => void w.setProps({ blocked: list({ busy: { [sam.person_alias_guid]: true } }) }));
        await w.setProps({ blocked: list({ notes: { [sam.person_alias_guid]: { kind: "error", text: "Couldn't save.", retry } } }) });
        await settle();

        const again = w.get<HTMLButtonElement>("[data-testid='blocked-row'] [data-testid='note-retry']");
        again.element.focus();
        await again.trigger("click");
        await settle();
        expect(retry).toHaveBeenCalledTimes(1);
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[0].element);

        await w.setProps({ blocked: list({ people: [gone] }) });
        await settle();
        expect(said()).toBe("Unblocked Sam Ortiz");
        expect(document.activeElement?.getAttribute("aria-label")).toBe("Unblock Someone no longer in chat");
    });

    test("two unblocks landing together are both said", async () => {
        const w = mountSettings({ blocked: list({ people: [sam, ben, gone] }) });
        await openPage(w);
        await unblockRow(w, 0);
        await unblockRow(w, 1);

        await w.setProps({ blocked: list({ people: [gone] }) });
        await settle();

        expect(said()).toBe("Unblocked Sam Ortiz. Unblocked Ben Okafor");
        expect(document.activeElement?.getAttribute("aria-label")).toBe("Unblock Someone no longer in chat");
    });

    test("an unblock refused keeps the row with its note, says nothing and puts focus on its Unblock", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);
        await unblockRow(w, 0);

        await w.setProps({ blocked: list({ notes: { [sam.person_alias_guid]: { kind: "error", text: "Couldn't save." } } }) });
        await settle();

        expect(said()).toBe("");
        expect(w.find("[data-testid='dialog-confirm']").exists()).toBe(false);
        expect(w.findAll("[data-testid='blocked-row']")[0].text()).toContain("Couldn't save.");
        expect(document.activeElement).toBe(w.findAll("[data-testid='blocked-unblock']")[0].element);
    });

    test("the leaving row leaves by the list's Leave motion, the rows below gliding by the one move", async () => {
        const w = mountSettings({ blocked: list({ people: [sam, ben, gone] }) });
        await openPage(w);

        const list_ = w.get("[data-testid='blocked-list'] [role='list']");
        const group = w.findAllComponents(SettingGroup).find(g => g.element.contains(list_.element));
        expect(group?.props("isList")).toBe(true);
    });

    test("says No one blocked when nobody is, a skeleton of rows while the list loads, and the one voice with Try again when it failed", async () => {
        const empty = mountSettings({ blocked: list({ people: [] }) });
        await openPage(empty);
        expect(plain(empty.get("[data-testid='blocked-empty']").text())).toBe("No one blockedTo block someone, open their profile and press More.");
        empty.unmount();

        const loading = mountSettings({ blocked: list({ listState: "loading" }) });
        await openPage(loading);
        expect(loading.get("[data-testid='blocked-loading']").attributes("aria-busy")).toBe("true");
        expect(loading.findAllComponents(Skeleton).length).toBeGreaterThan(0);
        expect(loading.find(".chat-skeleton").exists()).toBe(false);
        loading.unmount();

        const failed = mountSettings({ blocked: list({ listState: "failed" }) });
        await openPage(failed);
        expect(plain(failed.get("[data-testid='blocked-failed'] .chat-empty-title").text())).toBe("Couldn't load the people you blocked.");
        await failed.get("[data-testid='blocked-failed'] button").trigger("click");
        expect(failed.emitted("retryBlocked")).toHaveLength(1);
    });

    test("a read again that fails or is on its way keeps the names held, with Unblock, and never says No one blocked", async () => {
        const w = mountSettings({ blocked: list() });
        await openPage(w);

        await w.setProps({ blocked: list({ listState: "failed" }) });
        await settle();
        expect(w.get("[data-testid='blocked-failed'] button").text()).toBe("Try again");
        expect(w.findAll("[data-testid='blocked-row']")).toHaveLength(2);
        expect(said()).not.toContain("Unblocked");

        await w.setProps({ blocked: list({ listState: "loading" }) });
        await settle();
        expect(w.find("[data-testid='blocked-loading']").exists()).toBe(true);
        await unblockRow(w, 0);
        expect(w.emitted("unblock")).toEqual([[sam]]);

        await w.setProps({ blocked: list({ people: [], listState: "failed" }) });
        await leaveEnds();
        expect(w.find("[data-testid='blocked-failed']").exists()).toBe(true);
        expect(w.find("[data-testid='blocked-empty']").exists()).toBe(false);
    });

    // While the whole chat's state shows, its one Try again is the only one: a list on its way or
    // failed for the connection says quietly it will load then, like every other panel.
    test("while chat cannot reach its server, a list on its way or failed for the connection says it will load then, with no Try again", async () => {
        for (const blocked of [list({ listState: "loading" }), list({ listState: "failed", listError: { code: "rpc.transport", severity: "failed" } })]) {
            const w = mountSettings({ blocked }, false, "offline");
            await openPage(w);

            expect(plain(w.get("[data-testid='blocked-waiting']").text())).toBe("This will load when chat is back online.");
            expect(w.find("[data-testid='blocked-failed']").exists()).toBe(false);
            expect(w.find("[data-testid='blocked-loading']").exists()).toBe(false);
            w.unmount();
        }
    });

    test("while chat cannot reach its server, a list refused for another reason keeps its own failure and Try again", async () => {
        const w = mountSettings({ blocked: list({ listState: "failed", listError: { code: "rpc.rate_limited", severity: "failed" } }) }, false, "ourSide");
        await openPage(w);

        expect(w.find("[data-testid='blocked-waiting']").exists()).toBe(false);
        expect(w.get("[data-testid='blocked-failed'] button").text()).toBe("Try again");
    });

    test("finds where focus goes by the rows' focus marks, never by a test id", () => {
        const source = readFileSync(join(shellFolder, "components", "chatSettings.partial.obs"), "utf8");

        expect(source).not.toMatch(/querySelector(?:All)?\s*(?:<[^>]*>)?\(\s*["'`][^"'`]*data-testid/);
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

    function identity(w: VueWrapper): Element {
        return w.get(".chat-ms-id").element;
    }

    test("the identity draws her own face, its words said by the Status group's line rather than after her name", () => {
        const w = mountSettings();

        expect(badgesIn(identity(w))).toEqual([{ state: "online", isMoving: false }]);
        expect(w.get("[data-testid='settings-name']").text()).toBe("Jordan Lee");
    });

    test("the identity draws her hollow ring under Appear offline, since it is her own face", async () => {
        const w = mountSettings();

        status.mine.value = { busy_until: null, appear_offline: true };
        await nextTick();

        expect(badgesIn(identity(w)).map(badge => badge.state)).toEqual(["hidden"]);
    });

    // The line reads her Busy by the store's clock, the server's, as her face does: with the page's
    // clock ten minutes slow an end five minutes ahead of it has passed, and with it ten minutes
    // fast the line moves on at the server's end, ten minutes after the page's.
    test("the Status line reads her Busy by the server's clock the store reads, as her face does", async () => {
        jest.useFakeTimers({ now: new Date(2026, 10, 10, 14, 0) });
        try {
            const end = new Date(2026, 10, 10, 14, 5).toISOString();
            status.store.clockFrom(Date.now() / 1000 + 600);
            const ahead = mountSettings({ statusChoice: { busy_until: end, appear_offline: false } });
            expect(plain(ahead.get("[data-testid='status-row'] .chat-sg-title").text())).toBe("Automatic");
            ahead.unmount();

            status.store.clockFrom(Date.now() / 1000 - 600);
            const behind = mountSettings({ statusChoice: { busy_until: end, appear_offline: false } });
            expect(plain(behind.get("[data-testid='status-row'] .chat-sg-title").text())).toMatch(/^Busy until 2:05\sPM$/u);
            jest.advanceTimersByTime(5 * 60_000 + 1000);
            await nextTick();
            expect(plain(behind.get("[data-testid='status-row'] .chat-sg-title").text())).toMatch(/^Busy/u);
            jest.advanceTimersByTime(10 * 60_000);
            await nextTick();
            expect(plain(behind.get("[data-testid='status-row'] .chat-sg-title").text())).toBe("Automatic");
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("rings its badge in the dialog's fill", () => {
        expect(setsBothRings(join(shellFolder, "components/chatSettings.partial.obs"), /^\.chat-ms-id(\[|:|$)/)).toBe(true);
    });
});

// Her status is a group of its own, first under who she is, since it changes the badge on the face
// above it and is not one conversation's setting. One row says it as her own words say it, and its
// Change opens the same menu the sidebar foot's face opens. The group stays with the online switch
// off, every choice in it, since a Busy still pauses her notifications and Appear offline still
// hides her typing. While the church is read only, Change still opens the menu, every item drawn but
// never chosen and the banner's words as its note, since a choice could only be refused.
describe("Status", () => {
    const reason = "Cedar Hill's chat is read only until 9.";

    beforeAll(() => {
        // jsdom has no ResizeObserver, and floating placement keeps its menu beside the anchor with one.
        if (typeof window.ResizeObserver === "undefined") {
            window.ResizeObserver = class {
                observe(): void { /* jsdom lays nothing out, so there is nothing to watch. */ }
                unobserve(): void { /* As above. */ }
                disconnect(): void { /* As above. */ }
            } as unknown as typeof ResizeObserver;
        }
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    function groups(w: VueWrapper): string[] {
        return w.findAll("[data-testid^='settings-']").map(group => group.attributes("data-testid") ?? "").filter(id => ["settings-status", "settings-profile", "settings-reach"].includes(id));
    }

    function statusLine(w: VueWrapper): string {
        // the line is the row's title: the label above it said only what the line does
        return plain(w.get("[data-testid='status-row'] .chat-sg-title").text());
    }

    /** On a phone, the window turned to the Status page: from the list to You, then by the Status row. */
    async function openStatusPage(w: VueWrapper): Promise<void> {
        await settle();
        (w.get("[data-testid='status-row']").element as HTMLElement).focus();
        (w.get("[data-testid='status-row']").element as HTMLElement).click();
        await settle();
    }

    async function openChange(w: VueWrapper): Promise<void> {
        (w.get("[data-testid='status-change']").element as HTMLElement).click();
        await settle();
    }

    function menuKeys(): string[] {
        return Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitemradio']")).map(item => item.dataset.key ?? "");
    }

    test("is the first group, right under who she is", () => {
        const w = mountSettings();

        expect(groups(w)).toEqual(["settings-status", "settings-profile", "settings-reach"]);
        const id = w.get(".chat-ms-id").element;
        expect(id.nextElementSibling).toBe(w.get("[data-testid='settings-status']").element);
    });

    test.each([
        ["Automatic", "Follows whether you are using chat", { busy_until: null, appear_offline: false }],
        ["Busy until 3:00 PM", "Notifications are paused", { busy_until: new Date(2026, 10, 10, 15, 0).toISOString(), appear_offline: false }],
        ["Busy", "Notifications are paused", { busy_until: "infinity", appear_offline: false }],
        ["Appear offline", "Messages still arrive", { busy_until: null, appear_offline: true }],
        ["Automatic", "Follows whether you are using chat", { busy_until: new Date(2026, 10, 10, 11, 0).toISOString(), appear_offline: false }]
    ])("says %s as her own words say it, and under it what that does", (words, meaning, statusChoice) => {
        jest.useFakeTimers({ now: new Date(2026, 10, 10, 12, 0), doNotFake: ["nextTick", "queueMicrotask", "setImmediate", "setTimeout", "clearTimeout", "setInterval", "clearInterval", "requestAnimationFrame", "cancelAnimationFrame"] });
        const w = mountSettings({ statusChoice });

        expect(statusLine(w)).toBe(words);
        expect(plain(w.get("[data-testid='status-row'] .chat-sg-sub").text())).toBe(meaning);
    });

    test("Change opens the status menu, and a choice is told to the block", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: false } });

        const change = w.get("[data-testid='status-change']");
        expect(plain(change.text())).toBe("Change");
        expect(change.attributes("aria-haspopup")).toBe("menu");
        await openChange(w);
        expect(menuKeys()).toEqual(["auto", "busy-1h", "busy-2h", "busy-morning", "busy-off", "appear_offline"]);

        (document.querySelector<HTMLElement>("[role='menu'] [data-key='appear_offline']"))!.click();
        await settle();
        expect(w.emitted("status")).toEqual([[{ busy_until: null, appear_offline: true }]]);
    });

    // On a phone settings are a screen of the chat, and a sheet over it would hide where she came
    // from: the row itself turns the one screen into Status, as Blocked people's does.
    test("on a phone, the row turns the one screen into Status, starting on what is checked; Back returns to the row", async () => {
        const w = mountSettings({ section: "you", statusChoice: { busy_until: null, appear_offline: true } }, true);
        await settle();
        expect(w.find("[data-testid='status-change']").exists()).toBe(false);
        await openStatusPage(w);

        expect(document.querySelectorAll("[role='dialog']")).toHaveLength(1);
        expect(document.querySelector("[data-testid='sheet']")).toBeNull();
        expect(w.get("[data-testid='page-title']").text()).toBe("Status");
        expect(document.querySelector("[role='menu']")?.closest("[role='dialog']")).not.toBeNull();
        expect(menuKeys()).toEqual(["auto", "busy-1h", "busy-2h", "busy-morning", "busy-off", "appear_offline"]);
        expect(document.activeElement).toBe(document.querySelector("[role='menu'] [data-key='appear_offline']"));

        await w.get("[data-testid='page-back']").trigger("click");
        await settle();
        expect(w.get("[data-testid='page-title']").text()).toBe("You");
        expect(document.querySelector("[role='menu']")).toBeNull();
        expect(w.emitted("close")).toBeUndefined();
        expect(document.activeElement).toBe(w.get("[data-testid='status-row']").element);
    });

    test("on a phone, a choice on the Status page is told to the block and turns back to its row", async () => {
        const w = mountSettings({ section: "you", statusChoice: { busy_until: null, appear_offline: false } }, true);
        await openStatusPage(w);

        document.querySelector<HTMLElement>("[role='menu'] [data-key='appear_offline']")!.click();
        await settle();

        expect(w.emitted("status")).toEqual([[{ busy_until: null, appear_offline: true }]]);
        expect(w.get("[data-testid='page-title']").text()).toBe("You");
        expect(document.activeElement).toBe(w.get("[data-testid='status-row']").element);
    });

    test("on a phone, Escape on the Status page goes back to its section, not out of settings", async () => {
        const w = mountSettings({ section: "you" }, true);
        await openStatusPage(w);

        await press("Escape");

        expect(w.get("[data-testid='page-title']").text()).toBe("You");
        expect(w.emitted("close")).toBeUndefined();
        expect(document.activeElement).toBe(w.get("[data-testid='status-row']").element);
    });

    test("reads no online switch, so with it off the group stays with every choice in it", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: false } });

        expect(Object.keys(w.props())).not.toContain("isStatusShown");

        expect(w.find("[data-testid='settings-status']").exists()).toBe(true);
        await openChange(w);
        expect(menuKeys()).toEqual(["auto", "busy-1h", "busy-2h", "busy-morning", "busy-off", "appear_offline"]);
    });

    test("while the church is read only, Change still opens the menu, which says why nothing in it can be chosen", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: false }, statusClosedReason: reason });

        const change = w.get("[data-testid='status-change']").element as HTMLElement;
        expect(change.hasAttribute("aria-disabled")).toBe(false);
        await openChange(w);
        expect(plain(document.querySelector("[role='menu'] [data-testid='menu-note']")!.textContent!)).toBe(reason);
        expect(Array.from(document.querySelectorAll("[role='menu'] [role='menuitemradio']")).every(item => item.getAttribute("aria-disabled") === "true")).toBe(true);

        await w.setProps({ statusClosedReason: null });
        await settle();
        expect(document.querySelector("[role='menu'] [data-testid='menu-note']")).toBeNull();
    });

    test("while her choice keeps failing to save, the Status line and its menu say it is not saved yet, until it lands", async () => {
        const w = mountSettings({ statusChoice: { busy_until: null, appear_offline: true }, isStatusRetrying: true });

        // the line still says what she chose, and the note under it that it is not saved
        expect(statusLine(w)).toBe("Appear offline");
        expect(plain(w.get("[data-testid='status-row'] [data-testid='switch-note']").text())).toBe("Not saved yet. Trying again.");
        await openChange(w);
        expect(plain(document.querySelector("[role='menu'] [data-testid='menu-note']")!.textContent!)).toBe("Not saved yet. Trying again.");

        await w.setProps({ isStatusRetrying: false });
        await settle();
        expect(w.find("[data-testid='status-row'] [data-testid='switch-note']").exists()).toBe(false);
        expect(document.querySelector("[role='menu'] [data-testid='menu-note']")).toBeNull();
    });

    // The line keeps time while the dialog is open: a Busy reads Automatic at its end, and an end on
    // the next day loses its "tomorrow" at midnight.
    describe("as the clock moves", () => {
        beforeEach(() => {
            jest.useFakeTimers({ doNotFake: ["nextTick", "queueMicrotask", "setImmediate", "requestAnimationFrame", "cancelAnimationFrame"] });
        });

        test("reads Automatic once her Busy ends", async () => {
            jest.setSystemTime(new Date(2026, 10, 10, 14, 59));
            const w = mountSettings({ statusChoice: { busy_until: new Date(2026, 10, 10, 15, 0).toISOString(), appear_offline: false } });
            expect(statusLine(w)).toBe("Busy until 3:00 PM");

            jest.advanceTimersByTime(60_000 - 1);
            await nextTick();
            expect(statusLine(w)).toBe("Busy until 3:00 PM");
            jest.advanceTimersByTime(1);
            await nextTick();
            expect(statusLine(w)).toBe("Automatic");
        });

        test("says an end on the next day as today's from midnight", async () => {
            jest.setSystemTime(new Date(2026, 10, 10, 23, 59));
            const w = mountSettings({ statusChoice: { busy_until: new Date(2026, 10, 11, 8, 0).toISOString(), appear_offline: false } });
            expect(statusLine(w)).toBe("Busy until tomorrow, 8:00 AM");

            jest.advanceTimersByTime(60_000);
            await nextTick();
            expect(statusLine(w)).toBe("Busy until 8:00 AM");
        });

        test("keeps no clock while the dialog is closed or for a choice with no end", async () => {
            jest.setSystemTime(new Date(2026, 10, 10, 14, 0));
            const w = mountSettings({ statusChoice: { busy_until: "infinity", appear_offline: false } });
            expect(jest.getTimerCount()).toBe(0);

            await w.setProps({ statusChoice: { busy_until: new Date(2026, 10, 10, 15, 0).toISOString(), appear_offline: false } });
            expect(jest.getTimerCount()).toBe(1);
            await w.setProps({ isOpen: false });
            expect(jest.getTimerCount()).toBe(0);
        });
    });
});

// #region Her notification settings

/** Her notification settings as the block hands them in, resolved. */
const notify = {
    notify_default: "all",
    highlight_words: ["pushpay", "my well", "sound board"],
    message_sound: true,
    message_volume: 70,
    mention_sound: true,
    mention_volume: 70,
    missed_email: true
};

/** The window open at Notifications. */
function mountNotifications(props: Record<string, unknown>): VueWrapper {
    return mountSettings({ section: "notifications", ...props });
}

/** Opens one of the Notifications section's pages by its row. */
async function openNotifyPage(w: VueWrapper, row: string): Promise<void> {
    await settle();
    await w.get(`[data-testid='${row}']`).trigger("click");
    await settle();
}

describe("the Notifications section", () => {
    test("holds, in order, this browser, then Channels, Highlight words, Reactions, Sounds and Email when I'm away", () => {
        const w = mountNotifications({ notify, push: "on" });

        const rows = w.findAll("[data-testid='switch-push'], [data-testid='settings-channels'], [data-testid='sounds-row'], [data-testid='words-row'], [data-testid='switch-reaction_push'], [data-testid='switch-missed_email']");
        expect(rows.map(row => row.attributes("data-testid"))).toEqual(["switch-push", "settings-channels", "words-row", "switch-reaction_push", "sounds-row", "switch-missed_email"]);
        expect(plain(w.get("[data-testid='sounds-row'] .chat-sg-title").text())).toBe("Sounds");
        expect(plain(w.get("[data-testid='words-row'] .chat-sg-title").text())).toBe("Highlight words");
        expect(plain(w.get("[data-testid='switch-missed_email']").text())).toBe("Email when I'm away Mentions and direct messages you missed");
    });

    test("Sounds says which play, and that they need this browser's notifications while those are off", () => {
        const value = (props: Record<string, unknown>): string => {
            const w = mountNotifications(props);
            const text = plain(w.get("[data-testid='sounds-row'] [data-testid='setting-value']").text());
            w.unmount();
            return text;
        };

        expect(value({ notify, push: "on" })).toBe("On");
        expect(value({ notify: { ...notify, message_sound: false }, push: "on" })).toBe("Mentions only");
        expect(value({ notify: { ...notify, mention_sound: false }, push: "on" })).toBe("Messages only");
        expect(value({ notify: { ...notify, message_sound: false, mention_sound: false }, push: "on" })).toBe("Off");
        expect(value({ notify, push: "offered" })).toBe("Needs notifications");
        expect(value({ notify: { ...notify, message_sound: false, mention_sound: false }, push: "offered" })).toBe("Off");
    });

    test("Highlight words counts them, or says None", () => {
        const value = (words: string[]): string => {
            const w = mountNotifications({ notify: { ...notify, highlight_words: words } });
            const text = plain(w.get("[data-testid='words-row'] [data-testid='setting-value']").text());
            w.unmount();
            return text;
        };

        expect(value(["pushpay", "my well", "sound board"])).toBe("3 words");
        expect(value(["pushpay"])).toBe("1 word");
        expect(value([])).toBe("None");
    });

    test("the email switch is told to the block, which saves it", async () => {
        const w = mountNotifications({ notify });

        await switchOf(w, "missed_email").trigger("click");

        expect(w.emitted("notify")).toEqual([["missed_email", false]]);
    });

    // The church's switch and online status reach the dialog as the platform answered them. While
    // either is off no email can go, so her switch is greyed with the reason as its line, still
    // showing her own choice, which nothing here writes.
    describe("while no email can go", () => {
        /** The email row's line, as a screen reader hears it through the switch. */
        function emailLine(w: VueWrapper): string {
            const ids = switchOf(w, "missed_email").attributes("aria-describedby")?.split(" ") ?? [];
            return ids.map(id => plain(document.getElementById(id)?.textContent ?? "")).join(" ");
        }

        test.each([
            [{ isChurchEmailOn: false, isOnlineStatusOn: true }, "Chat emails are off for your organization"],
            [{ isChurchEmailOn: true, isOnlineStatusOn: false }, "Your organization has online status off"],
            // the church's own off says more than online status does, so it wins
            [{ isChurchEmailOn: false, isOnlineStatusOn: false }, "Chat emails are off for your organization"]
        ])("%o greys the switch and says why", (flags, line) => {
            const w = mountNotifications({ notify, ...flags });

            const sw = switchOf(w, "missed_email");
            expect(sw.attributes("aria-disabled")).toBe("true");
            expect(sw.attributes("aria-checked")).toBe("true");
            expect(emailLine(w)).toBe(line);
            expect(w.get("[data-testid='switch-missed_email']").classes()).toContain("is-disabled");
        });

        // A caller that says nothing of the church's switch gets it off, as the shell starts before
        // its first token exchange answers: greyed is the safe guess, live is not.
        test("with no word of the church's switch, it reads as off", () => {
            const w = mountNotifications({ notify, isChurchEmailOn: undefined });

            expect(switchOf(w, "missed_email").attributes("aria-disabled")).toBe("true");
            expect(emailLine(w)).toBe("Chat emails are off for your organization");
        });

        test("still shows her choice when it is off", () => {
            const w = mountNotifications({ notify: { ...notify, missed_email: false }, isChurchEmailOn: false });

            expect(switchOf(w, "missed_email").attributes("aria-checked")).toBe("false");
        });

        test("a press on the switch or its words changes nothing", async () => {
            const w = mountNotifications({ notify, isChurchEmailOn: false });

            await switchOf(w, "missed_email").trigger("click");
            await w.get("[data-testid='switch-missed_email']").trigger("click");

            expect(w.emitted("notify")).toBeUndefined();
        });

        test("with both on, the switch is live and keeps its own line", async () => {
            const w = mountNotifications({ notify, isChurchEmailOn: true, isOnlineStatusOn: true });

            expect(switchOf(w, "missed_email").attributes("aria-disabled")).toBeUndefined();
            expect(emailLine(w)).toBe("Mentions and direct messages you missed");
            expect(w.get("[data-testid='switch-missed_email']").classes()).not.toContain("is-disabled");

            await w.get("[data-testid='switch-missed_email']").trigger("click");
            expect(w.emitted("notify")).toEqual([["missed_email", false]]);
        });

        test("only the email switch is greyed", async () => {
            const w = mountNotifications({ notify, isChurchEmailOn: false, isOnlineStatusOn: false });

            expect(w.findAll("[role='switch'][aria-disabled]").map(one => one.element)).toEqual([switchOf(w, "missed_email").element]);
            expect(switchOf(w, "reaction_push").attributes("aria-disabled")).toBeUndefined();
            await openSection(w, "you");
            for (const key of ["profile_details", "open_dm"]) {
                expect(switchOf(w, key).attributes("aria-disabled")).toBeUndefined();
            }
        });

        test("a greyed row keeps a plain cursor, as its switch does", () => {
            const style = styleOf("settingSwitch.partial.obs");

            expect(ruleOf(style, ".chat-set-row")).toMatch(/cursor:\s*pointer/);
            expect(ruleOf(style, ".chat-set-row.is-disabled")).toMatch(/cursor:\s*default/);
        });
    });

    test("Channels chooses her default on the shared segmented control, its line saying what keeps its own", async () => {
        const w = mountNotifications({ notify });

        const channels = w.get("[data-testid='settings-channels']");
        expect(plain(channels.get(".chat-sg-title").text())).toBe("Channels");
        expect(plain(channels.get(".chat-sg-sub").text())).toBe("Unless you set a channel yourself");
        expect(channels.classes()).toContain("has-choice");
        const control = channels.get("[role='radiogroup']");
        expect(document.getElementById(control.attributes("aria-labelledby") ?? "")?.textContent?.trim()).toBe("Channels");
        const options = channels.findAll("[role='radio']");
        expect(options.map(option => plain(option.text()))).toEqual(["All messages", "Mentions only"]);
        expect(options.map(option => option.attributes("aria-checked"))).toEqual(["true", "false"]);

        await options[1].trigger("click");
        expect(w.emitted("notify")).toEqual([["notify_default", "mentions"]]);

        await w.setProps({ notify: { ...notify, notify_default: "mentions" } });
        expect(channels.findAll("[role='radio']").map(option => option.attributes("aria-checked"))).toEqual(["false", "true"]);
    });
});

describe("the Sounds page", () => {
    test("holds the two sounds' switches, each with its volume and Play under it while it is on", async () => {
        const w = mountNotifications({ notify: { ...notify, message_sound: false }, push: "on" });
        await openNotifyPage(w, "sounds-row");

        expect(w.get("[data-testid='page-title']").text()).toBe("Sounds");
        expect(plain(w.get("[data-testid='switch-message_sound']").text())).toBe("Messages");
        expect(plain(w.get("[data-testid='switch-mention_sound']").text())).toBe("Mentions and direct messages Also your highlight words");
        expect(w.find("[data-testid='volume-message']").exists()).toBe(false);
        expect(plain(w.get("[data-testid='volume-mention'] .chat-sg-title").text())).toBe("Volume");
        const slider = w.get("[data-testid='volume-mention'] input[type='range']");
        expect(slider.attributes("min")).toBe("0");
        expect(slider.attributes("max")).toBe("100");
        expect((slider.element as HTMLInputElement).value).toBe("70");
        expect(w.find("[data-testid='sounds-info']").exists()).toBe(false);

        await switchOf(w, "message_sound").trigger("click");
        expect(w.emitted("notify")).toEqual([["message_sound", true]]);
    });

    test("a volume is saved where the slider is let go, and Play plays that sound at it", async () => {
        const w = mountNotifications({ notify, push: "on" });
        await openNotifyPage(w, "sounds-row");

        const slider = w.get("[data-testid='volume-message'] input[type='range']");
        // setValue lets go of the thumb at 40, firing the range's change as a browser does
        await slider.setValue("40");
        expect(w.emitted("notify")).toEqual([["message_volume", 40]]);

        await w.get("[data-testid='volume-mention'] [data-testid='volume-play']").trigger("click");
        expect(w.emitted("play")).toEqual([["mention", 70]]);
    });

    test.each(["offered", "off"])("when notifications are %s, Sounds leads with Turn on", async push => {
        const w = mountNotifications({ notify, push });
        await openNotifyPage(w, "sounds-row");

        const info = w.get("[data-testid='sounds-info']");
        expect(plain(info.text())).toContain("Sounds play when this browser's notifications are on.");
        await info.get("button").trigger("click");
        expect(w.emitted("pushOn")).toHaveLength(1);
    });
});

describe("the notify pages' spacing", () => {
    /** A rule's top and bottom margins, its declarations read in order so a later one wins. */
    function marginsOf(rule: string): { top: string, bottom: string } {
        const margins = { top: "0", bottom: "0" };

        for (const declaration of rule.split(";").map(one => one.trim()).filter(one => one)) {
            const [property, value] = declaration.split(":").map(part => part.trim());
            const sides = value?.split(/\s+/) ?? [];
            if (property === "margin") {
                margins.top = sides[0];
                margins.bottom = sides[2] ?? sides[0];
            }
            else if (property === "margin-top") {
                margins.top = value;
            }
            else if (property === "margin-bottom") {
                margins.bottom = value;
            }
        }

        return margins;
    }

    // The group under a part already stands 16px off it (SettingGroup's own section margin), and
    // margins in the page's flex column do not collapse, so a part above a group adds none.
    test("a part above a group adds no gap of its own", async () => {
        const style = styleOf("../components/chatSettings.partial.obs");

        expect(marginsOf(ruleOf(style, ".chat-ms-info")).bottom).toBe("0");

        // The word field's wrapper as the page renders it: any class it carries is read from the
        // page's style, so a class that brought a bottom margin back would widen the gap above the list.
        const w = mountNotifications({ notify });
        await openNotifyPage(w, "words-row");
        const field = w.get("[data-testid='word-field']");
        const margins = field.classes().map(name => `${name}: ${marginsOf(ruleOf(style, `.${name}`)).bottom}`);
        expect(margins).toEqual(field.classes().map(name => `${name}: 0`));
    });
});

describe("the Highlight words page", () => {
    test("says what a word does, lists each with Remove, and Remove saves the list without it", async () => {
        const w = mountNotifications({ notify });
        await openNotifyPage(w, "words-row");

        expect(w.get("[data-testid='page-title']").text()).toBe("Highlight words");
        expect(plain(w.get("[data-testid='words-lead']").text())).toBe("A message with one of these words notifies you like a mention, except in a conversation set to Off. Case is ignored; whole words only.");
        const rows = w.findAll("[data-testid='word-row']");
        expect(rows.map(row => plain(row.get(".chat-sg-title").text()))).toEqual(["pushpay", "my well", "sound board"]);
        expect(rows[1].get("button").attributes("aria-label")).toBe("Remove my well");

        await rows[1].get("button").trigger("click");
        expect(w.emitted("notify")).toEqual([["highlight_words", ["pushpay", "sound board"]]]);
    });

    // The button pressed goes with its row, so a keyboard is handed the next Remove, then the one
    // before, then the field, rather than being dropped outside the window.
    test("Remove hands focus to the next word's Remove, and after the last word to the field", async () => {
        const w = mountNotifications({
            notify,
            onNotify: (_key: string, words: string[]) => void w.setProps({ notify: { ...notify, highlight_words: words } })
        });
        await openNotifyPage(w, "words-row");
        const remove = async (word: string): Promise<string | null> => {
            const button = w.get<HTMLButtonElement>(`[aria-label='Remove ${word}']`);
            button.element.focus();
            await button.trigger("click");
            await settle();
            return document.activeElement?.getAttribute("aria-label") ?? null;
        };

        expect(await remove("my well")).toBe("Remove sound board");
        expect(await remove("sound board")).toBe("Remove pushpay");
        expect(await remove("pushpay")).toBe("Add a highlight word");
    });

    test("Add treats repeated spaces in a highlight phrase as one", async () => {
        const w = mountNotifications({ notify });
        await openNotifyPage(w, "words-row");
        await w.get("[data-testid='word-field'] input").setValue("  Sound   Board ");
        await w.get("[data-testid='word-add']").trigger("click");
        expect(w.emitted("notify")).toBeUndefined();

        await w.get("[data-testid='word-field'] input").setValue("  North   Gate ");
        await w.get("[data-testid='word-add']").trigger("click");
        expect(w.emitted("notify")).toEqual([["highlight_words", ["pushpay", "my well", "sound board", "north gate"]]]);
    });

    test("Enter adds a word trimmed and in lower case, once; one too short or already listed adds nothing", async () => {
        const w = mountNotifications({ notify });
        await openNotifyPage(w, "words-row");

        const input = w.get("[data-testid='word-field'] input");
        expect(input.attributes("placeholder")).toBe("Add a word or phrase");
        expect(input.attributes("maxlength")).toBe("40");

        await input.setValue("  Easter Egg ");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toEqual([["highlight_words", ["pushpay", "my well", "sound board", "easter egg"]]]);
        expect((input.element as HTMLInputElement).value).toBe("");

        await input.setValue("PushPay");
        await input.trigger("keydown", { key: "Enter" });
        await input.setValue("x");
        await w.get("[data-testid='word-add']").trigger("click");
        expect(w.emitted("notify")).toHaveLength(1);
    });

    test("Add sits inside the field's box at its end, the small brand button, as the details' rename row holds its Save", async () => {
        const w = mountNotifications({ notify });
        await openNotifyPage(w, "words-row");

        const add = w.findAllComponents(Button).find(button => button.attributes("data-testid") === "word-add")!;
        expect(add.element.closest(".chat-fld-box")).toBe(w.get("[data-testid='word-field'] .chat-fld-box").element);
        expect(add.props("kind")).toBe("brand");
        expect(add.props("size")).toBe("sm");
    });

    // The platform counts a word's characters, not the browser's UTF-16 units, and one emoji is
    // two of those: counted as the platform counts, so the field never sends one it refuses.
    test("a word's length is counted in characters as the platform counts, so one emoji is too short", async () => {
        const w = mountNotifications({ notify: { ...notify, highlight_words: [] } });
        await openNotifyPage(w, "words-row");
        const input = w.get("[data-testid='word-field'] input");

        await input.setValue("\u{1F389}");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toBeUndefined();

        await input.setValue("\u{1F389}\u{1F389}");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toEqual([["highlight_words", ["\u{1F389}\u{1F389}"]]]);
    });

    test("with none, says so; at the limit the field is held and says how many", async () => {
        const empty = mountNotifications({ notify: { ...notify, highlight_words: [] } });
        await openNotifyPage(empty, "words-row");
        expect(plain(empty.get("[data-testid='words-empty']").text())).toBe("No highlight wordsAdd a word you want to hear about, such as your team's name.");
        empty.unmount();

        const full = mountNotifications({ notify: { ...notify, highlight_words: Array.from({ length: 20 }, (_, i) => `word ${i}`) } });
        await openNotifyPage(full, "words-row");
        expect(full.get("[data-testid='word-field'] input").attributes("disabled")).toBeDefined();
        expect(full.get("[data-testid='word-add']").attributes("disabled")).toBeDefined();
        expect(plain(full.get("[data-testid='word-field']").text())).toContain("20 of 20 words");
    });

    test("Add waits for a word long enough to save", async () => {
        const w = mountNotifications({ notify });
        await openNotifyPage(w, "words-row");
        const isHeld = (): boolean => w.get("[data-testid='word-add']").attributes("disabled") !== undefined;
        const input = w.get("[data-testid='word-field'] input");

        expect(isHeld()).toBe(true);
        await input.setValue(" a ");
        expect(isHeld()).toBe(true);
        await input.setValue("ab");
        expect(isHeld()).toBe(false);
    });

    test("a phrase near the most a word may hold is counted under the field, so one that stops there says why", async () => {
        const w = mountNotifications({ notify });
        await openNotifyPage(w, "words-row");
        const field = w.get("[data-testid='word-field']");

        await field.get("input").setValue("a".repeat(29));
        expect(field.text()).not.toContain("characters");
        await field.get("input").setValue("a".repeat(40));
        expect(plain(field.text())).toContain("40 of 40 characters");
    });

    test("the limits are the platform's, not the client's: the count, the shortest and the longest word", async () => {
        const limits = { highlight_words_max: 3, highlight_word_min_length: 4, highlight_word_max_length: 12 };
        const full = mountNotifications({ limits, notify: { ...notify, highlight_words: ["one1", "two2", "six6"] } });
        await openNotifyPage(full, "words-row");
        expect(full.get("[data-testid='word-field'] input").attributes("disabled")).toBeDefined();
        expect(plain(full.get("[data-testid='word-field']").text())).toContain("3 of 3 words");
        full.unmount();

        const w = mountNotifications({ limits, notify: { ...notify, highlight_words: [] } });
        await openNotifyPage(w, "words-row");
        const input = w.get("[data-testid='word-field'] input");
        expect(input.attributes("maxlength")).toBe("12");
        await input.setValue("abc");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toBeUndefined();
        await input.setValue("abcd");
        await input.trigger("keydown", { key: "Enter" });
        expect(w.emitted("notify")).toEqual([["highlight_words", ["abcd"]]]);
    });
});

// #endregion Her notification settings
