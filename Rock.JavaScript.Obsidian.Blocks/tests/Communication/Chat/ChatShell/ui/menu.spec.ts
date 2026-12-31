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
// The menu, mounted: an icon button that opens a list of actions beside it. A keyboard user must be
// able to open it, move through it and leave it without losing their place, so focus goes to the
// first item on open, or the one checked in a set of choices, the arrows cycle, and Escape closes it and puts focus back on the button
// that opened it. The button says whether its menu is open, which is how a screen reader knows.
import { readFileSync } from "fs";
import { join } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import Menu from "../../../../../src/Communication/Chat/ChatShell/ui/menu.partial.obs";
import { chatSheet, shellFolder, styleRules } from "../statusStore";

const items = [
    { key: "notifications", label: "Turn on notifications", icon: "bell" },
    { key: "settings", label: "Chat settings", icon: "settings" },
    { key: "leave", label: "Leave", icon: "door", isDanger: true }
];

/** The menu is looked for in the whole document, since it may be drawn outside the chat so nothing clips it. */
function menu(): HTMLElement | null {
    return document.querySelector("[role='menu']");
}

function menuItems(): HTMLElement[] {
    return Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']"));
}

async function settle(): Promise<void> {
    await nextTick();
    await nextTick();
}

async function press(key: string): Promise<void> {
    (document.activeElement as HTMLElement).dispatchEvent(new KeyboardEvent("keydown", { key, bubbles: true }));
    await settle();
}

describe("the menu", () => {
    let wrapper: VueWrapper | null = null;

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
        wrapper?.unmount();
        wrapper = null;
        document.body.innerHTML = "";
    });

    async function open(): Promise<HTMLElement> {
        wrapper = mount(Menu, { props: { icon: "dots", label: "More", items }, attachTo: document.body });
        const anchor = wrapper.get("button").element as HTMLElement;
        anchor.focus();
        anchor.click();
        await settle();
        return anchor;
    }

    test("is placed by its position, so its own entrance and exit can move it", async () => {
        // A transform the placement set would override the pop motion's, and the menu would only fade.
        await open();
        for (let i = 0; i < 10; i++) {
            await Promise.resolve();
        }
        await settle();

        expect(menu()?.style.transform ?? "").toBe("");
        expect(menu()?.style.left).not.toBe("");
    });

    test("is closed until its button is pressed", () => {
        wrapper = mount(Menu, { props: { icon: "dots", label: "More", items }, attachTo: document.body });

        expect(menu()).toBeNull();
        expect(wrapper.get("button").attributes("aria-expanded")).not.toBe("true");
        expect(wrapper.get("button").attributes("aria-label")).toBe("More");
    });

    test("opens as a menu of its items with the first one focused", async () => {
        const anchor = await open();

        expect(menu()).not.toBeNull();
        expect(menuItems().map(item => item.textContent!.trim())).toEqual(["Turn on notifications", "Chat settings", "Leave"]);
        expect(document.activeElement).toBe(menuItems()[0]);
        expect(anchor.getAttribute("aria-expanded")).toBe("true");
    });

    test("says an item's dot as visually hidden text, since a label on a plain span is never read", async () => {
        wrapper = mount(Menu, { props: { icon: "dots", label: "More", items: [{ key: "mentions", label: "Mentions", icon: "at", hasDot: true }, ...items] }, attachTo: document.body });
        (wrapper.get("button").element as HTMLElement).click();
        await settle();

        const dot = menuItems()[0].querySelector(".chat-menu-dot");
        expect(dot).not.toBeNull();
        expect(dot?.hasAttribute("aria-label")).toBe(false);
        expect(dot?.querySelector(".chat-sr-only")?.textContent).toBe("new");
        expect(menuItems()[1].querySelector(".chat-menu-dot")).toBeNull();
    });

    test("moves down with the down arrow and wraps from the last item to the first", async () => {
        await open();

        await press("ArrowDown");
        expect(document.activeElement).toBe(menuItems()[1]);
        await press("ArrowDown");
        expect(document.activeElement).toBe(menuItems()[2]);
        await press("ArrowDown");
        expect(document.activeElement).toBe(menuItems()[0]);
    });

    test("moves up with the up arrow and wraps from the first item to the last", async () => {
        await open();

        await press("ArrowUp");
        expect(document.activeElement).toBe(menuItems()[2]);
        await press("ArrowUp");
        expect(document.activeElement).toBe(menuItems()[1]);
    });

    test("opens from its button on Down at the first item, and on Up at the last", async () => {
        wrapper = mount(Menu, { props: { icon: "dots", label: "More", items }, attachTo: document.body });
        const anchor = wrapper.get("button").element as HTMLElement;
        anchor.focus();

        await press("ArrowDown");
        expect(document.activeElement).toBe(menuItems()[0]);

        await press("Escape");
        await press("ArrowUp");
        expect(document.activeElement).toBe(menuItems()[2]);
    });

    // A set of choices opened on its first item let Enter, Enter choose it unasked; on the checked
    // one, Enter keeps what is so. Every menu of choices gets it, the bell's and the status's alike.
    test("opens a set of choices on the one checked, by a press and by Down, and on the last by Up", async () => {
        const choices = [
            { key: "a", label: "A", isChecked: false },
            { key: "b", label: "B", isChecked: true },
            { key: "c", label: "C", isChecked: false }
        ];
        wrapper = mount(Menu, { props: { icon: "dots", label: "Pick", items: choices }, attachTo: document.body });
        const anchor = wrapper.get("button").element as HTMLElement;
        const radios = (): HTMLElement[] => Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitemradio']"));

        anchor.focus();
        anchor.click();
        await settle();
        expect(document.activeElement).toBe(radios()[1]);

        await press("Escape");
        await press("ArrowDown");
        expect(document.activeElement).toBe(radios()[1]);

        await press("Escape");
        await press("ArrowUp");
        expect(document.activeElement).toBe(radios()[2]);
    });

    // A screen with a trigger of its own, such as a face or a button with words, draws it in the
    // icon button's place; the menu still opens from it, says so on it, and hands focus back to it.
    test("draws the trigger it is given in its icon button's place, opening from it and returning focus to it", async () => {
        wrapper = mount(Menu, {
            props: { label: "More", items },
            slots: { trigger: `<template #trigger="{ attrs }"><button type="button" class="own-trigger" v-bind="attrs">Go</button></template>` },
            attachTo: document.body
        });
        const own = wrapper.get(".own-trigger").element as HTMLElement;

        expect(wrapper.find(".chat-icon-btn").exists()).toBe(false);
        expect(own.getAttribute("aria-haspopup")).toBe("menu");
        expect(own.getAttribute("aria-expanded")).toBe("false");

        own.focus();
        own.click();
        await settle();
        expect(menu()).not.toBeNull();
        expect(own.getAttribute("aria-expanded")).toBe("true");
        expect(document.activeElement).toBe(menuItems()[0]);

        await press("Escape");
        expect(menu()).toBeNull();
        expect(document.activeElement).toBe(own);

        await press("ArrowDown");
        expect(document.activeElement).toBe(menuItems()[0]);
    });

    test("goes to the next item that starts with a letter typed", async () => {
        await open();

        await press("l");
        expect(document.activeElement).toBe(menuItems()[2]);
        await press("T");
        expect(document.activeElement).toBe(menuItems()[0]);
    });

    test("closes on Escape and gives focus back to its button", async () => {
        const anchor = await open();

        await press("Escape");

        expect(menu()).toBeNull();
        expect(document.activeElement).toBe(anchor);
        expect(anchor.getAttribute("aria-expanded")).not.toBe("true");
    });

    test("closes on a click outside it", async () => {
        const anchor = await open();

        document.body.dispatchEvent(new MouseEvent("pointerdown", { bubbles: true }));
        document.body.dispatchEvent(new MouseEvent("mousedown", { bubbles: true }));
        document.body.click();
        await settle();

        expect(menu()).toBeNull();
        expect(anchor.getAttribute("aria-expanded")).not.toBe("true");
    });

    test("chooses an item with Enter, says which, and closes", async () => {
        await open();

        await press("ArrowDown");
        await press("Enter");

        expect(wrapper!.emitted("select")).toEqual([["settings"]]);
        expect(menu()).toBeNull();
    });

    test("chooses an item with a click", async () => {
        await open();

        menuItems()[2].click();
        await settle();

        expect(wrapper!.emitted("select")).toEqual([["leave"]]);
        expect(menu()).toBeNull();
    });
});

// A menu asked to be a sheet is the phone's form of the same list: a scrim and a bottom sheet with
// a grab bar and full width rows, not a popover beside its button.
// An item that cannot be chosen now looks it wherever the menu is drawn: a popover's row or, on a
// phone, a sheet's, where read only would otherwise open six full-strength rows that do nothing.
// One rule in the block's sheet holds both, faded, with no press and no hover tint, and it is
// written under the chat's root so it outranks either row's own hover.
describe("an item that cannot be chosen", () => {
    test.each(["chat-menu-item", "chat-sheet-item"])("is faded with no press and no hover tint as a .%s", item => {
        const disabled = `\\.${item}\\[aria-disabled="true"\\]`;
        const sheet = readFileSync(chatSheet, "utf8");

        expect(styleRules(chatSheet, new RegExp(`^${disabled}$`)).join(";")).toMatch(/cursor:\s*default;[\s\S]*opacity:\s*\.5;/);
        expect(styleRules(chatSheet, new RegExp(`^${disabled}:hover$`)).join(";")).toMatch(/background:\s*transparent;/);
        expect(sheet).toMatch(new RegExp(`\\.chat-shell ${disabled}:hover`));
    });

    test("is drawn by that one rule, the menu's own styles holding none", () => {
        expect(styleRules(join(shellFolder, "ui/menu.partial.obs"), /aria-disabled/)).toEqual([]);
    });

    test("is marked disabled on a sheet's row as on a popover's", async () => {
        const wrapper = mount(Menu, { props: { icon: "plus", label: "Add", items: items.map(item => ({ ...item, isDisabled: true })), isSheet: true }, attachTo: document.body });
        const anchor = wrapper.get("button").element as HTMLElement;
        anchor.click();
        await settle();

        const rows = Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] .chat-sheet-item"));
        expect(rows).toHaveLength(items.length);
        expect(rows.every(row => row.getAttribute("aria-disabled") === "true")).toBe(true);
        wrapper.unmount();
        document.body.innerHTML = "";
    });
});

// A sheet that turns into the menu's page, as Chat settings into Status on a phone, draws the
// same rows in place: no button and no surface of its own, since the page is already one.
describe("the menu as a page", () => {
    let wrapper: VueWrapper | null = null;

    const choices = [
        { key: "auto", label: "Automatic", isChecked: false },
        { key: "busy", label: "Busy", isChecked: true },
        { key: "hidden", label: "Appear offline", isChecked: false }
    ];

    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
        document.body.innerHTML = "";
    });

    function mountPage(props: Record<string, unknown> = {}): VueWrapper {
        wrapper = mount(Menu, { props: { label: "Change your status", items: choices, isPage: true, ...props }, attachTo: document.body });
        return wrapper;
    }

    function rows(): HTMLElement[] {
        return Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitemradio']"));
    }

    test("draws its items in place as the sheet's rows, named by its label, with no button, scrim or surface of its own", () => {
        mountPage();

        expect(menu()?.getAttribute("aria-label")).toBe("Change your status");
        expect(rows().map(row => row.textContent!.trim())).toEqual(["Automatic", "Busy", "Appear offline"]);
        expect(rows().every(row => row.classList.contains("chat-sheet-item"))).toBe(true);
        expect(document.querySelector("[aria-haspopup='menu']")).toBeNull();
        expect(document.querySelector("[data-testid='scrim']")).toBeNull();
        expect(document.querySelector("[data-testid='sheet']")).toBeNull();
    });

    test("starts on the one checked, its one Tab stop, which the page focuses as it turns; the arrows move from there", async () => {
        mountPage();

        const start = rows()[1];
        expect(start.hasAttribute("data-autofocus")).toBe(true);
        expect(rows().map(row => row.tabIndex)).toEqual([-1, 0, -1]);

        start.focus();
        await press("ArrowDown");
        expect(document.activeElement).toBe(rows()[2]);
        await press("ArrowDown");
        expect(document.activeElement).toBe(rows()[0]);
    });

    test("starts on the first where none is checked", () => {
        mountPage({ items: choices.map(item => ({ ...item, isChecked: false })) });

        expect(rows()[0].hasAttribute("data-autofocus")).toBe(true);
        expect(rows().map(row => row.tabIndex)).toEqual([0, -1, -1]);
    });

    test("tells a choice by a click or Enter and stays, since its page's owner turns back", async () => {
        const w = mountPage();

        rows()[2].click();
        await settle();
        rows()[0].focus();
        await press("Enter");

        expect(w.emitted("select")).toEqual([["hidden"], ["auto"]]);
        expect(menu()).not.toBeNull();
    });

    test("draws its note after the rows, describing the list, and chooses nothing marked disabled", async () => {
        const w = mountPage({ note: "Read only until 9.", items: choices.map(item => ({ ...item, isDisabled: true })) });

        expect(document.querySelector("[role='menu'] [data-testid='menu-note']")?.textContent?.trim()).toBe("Read only until 9.");
        expect(menu()?.getAttribute("aria-describedby")).toBe(document.querySelector("[data-testid='menu-note']")?.id);

        rows()[0].click();
        await settle();
        expect(w.emitted("select")).toBeUndefined();
    });
});

describe("the menu as a sheet", () => {
    let wrapper: VueWrapper | null = null;

    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
        document.body.innerHTML = "";
    });

    async function openSheet(): Promise<HTMLElement> {
        wrapper = mount(Menu, { props: { icon: "plus", label: "Add", items, isSheet: true }, attachTo: document.body });
        const anchor = wrapper.get("button").element as HTMLElement;
        anchor.focus();
        anchor.click();
        await settle();
        return anchor;
    }

    test("draws a scrim and a sheet with a grab bar and one sheet row for each item, and no floating placement", async () => {
        await openSheet();

        expect(document.querySelector("[data-testid='scrim']")).not.toBeNull();
        expect(menu()?.closest("[data-testid='sheet']")).not.toBeNull();
        expect(menu()?.closest("[data-testid='sheet']")?.querySelector(".chat-sheet-handle")).not.toBeNull();
        expect(document.querySelectorAll("[role='menu'] .chat-sheet-item")).toHaveLength(3);
        expect(menu()?.style.left ?? "").toBe("");
        expect(menu()?.style.top ?? "").toBe("");
        expect(document.activeElement).toBe(menuItems()[0]);
    });

    test("a press on the scrim closes it with focus back on the button", async () => {
        const anchor = await openSheet();

        // the scrim takes the whole tap, so it closes on the click that ends the press
        const scrim = document.querySelector<HTMLElement>("[data-testid='scrim']")!;
        scrim.dispatchEvent(new Event("pointerdown", { bubbles: true }));
        scrim.click();
        await settle();

        expect(menu()).toBeNull();
        expect(document.activeElement).toBe(anchor);
    });

    test("Tab and Shift+Tab go round the rows and never leave the sheet", async () => {
        await openSheet();
        const rows = menuItems();
        const tab = async (isShift: boolean): Promise<void> => {
            (document.activeElement as HTMLElement).dispatchEvent(new KeyboardEvent("keydown", { key: "Tab", shiftKey: isShift, bubbles: true, cancelable: true }));
            await settle();
        };

        rows[rows.length - 1].focus();
        await tab(false);
        expect(document.activeElement).toBe(rows[0]);

        await tab(true);
        expect(document.activeElement).toBe(rows[rows.length - 1]);
        expect(menu()).not.toBeNull();
    });

    test("Shift+Tab with focus on no row starts from the last row", async () => {
        await openSheet();
        const rows = menuItems();
        const menuElement = menu()!;
        menuElement.tabIndex = -1;
        menuElement.focus();

        menuElement.dispatchEvent(new KeyboardEvent("keydown", { key: "Tab", shiftKey: true, bubbles: true, cancelable: true }));
        await settle();

        expect(document.activeElement).toBe(rows[rows.length - 1]);
    });

    test("a choice is emitted and closes it, and Escape closes it with focus back", async () => {
        const anchor = await openSheet();
        menuItems()[1].click();
        await settle();
        expect(wrapper!.emitted("select")).toEqual([["settings"]]);
        expect(menu()).toBeNull();

        anchor.click();
        await settle();
        await press("Escape");
        expect(menu()).toBeNull();
        expect(document.activeElement).toBe(anchor);
    });
});

// How a focused item looks. jsdom computes no styles, so these read the menu's own rules: they show
// the item never hides the chat's focus ring and is tinted only under the pointer, not that a
// browser draws either; a browser check proves that.
describe("the menu's focused item", () => {
    const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/ui/menu.partial.obs"), "utf8");
    const styles = (/<style[^>]*>([\s\S]*?)<\/style>/.exec(source)?.[1] ?? "").replace(/\/\*[\s\S]*?\*\//g, "");

    /** Each rule that names a menu item, as its selector and its declarations. */
    const itemRules = Array.from(styles.matchAll(/([^{}]+)\{([^{}]*)\}/g))
        .map(m => ({ selector: m[1].trim().replace(/\s+/g, " "), body: m[2] }))
        .filter(rule => rule.selector.includes(".chat-menu-item"));

    test("keeps the chat's focus ring: no rule takes the outline away", () => {
        expect(itemRules.filter(rule => /outline\s*:\s*(none|0)/.test(rule.body)).map(rule => rule.selector)).toEqual([]);
    });

    test("is tinted under the pointer, or while the menu it leads to is open, never under focus", () => {
        const tinted = itemRules.filter(rule => /background\s*:\s*var\(--chat-hover\)/.test(rule.body)).flatMap(rule => rule.selector.split(",").map(part => part.trim()));

        expect(tinted).toEqual([".chat-menu-item:hover", ".chat-menu-item[aria-expanded=\"true\"]"]);
    });
});

// An item may say what it stands at and lead to a menu of its own, as Status does in the person's
// own menu: choosing it leaves this menu open and tells the owner, which opens the other beside it.
describe("an item that leads to more", () => {
    let wrapper: VueWrapper | null = null;

    const own = [
        { key: "status", label: "Status", value: "Online", hasMark: true, hasMore: true, isOpen: false },
        { key: "settings", label: "Settings", icon: "settings" }
    ];

    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
        document.body.innerHTML = "";
    });

    async function openOwn(): Promise<VueWrapper> {
        wrapper = mount(Menu, { props: { icon: "dots", label: "Your menu", items: own }, slots: { lead: "<i class='mark'></i>" }, attachTo: document.body });
        (wrapper.get("button").element as HTMLElement).click();
        await settle();
        return wrapper;
    }

    test("says what it stands at, with its owner's mark in the icon's place", async () => {
        await openOwn();

        const [status, settings] = menuItems();
        expect(status.querySelector("[data-testid='menu-value']")!.textContent!.trim()).toBe("Online");
        expect(status.querySelector(".mark")).not.toBeNull();
        expect(settings.querySelector("[data-testid='menu-value'], .mark")).toBeNull();
        expect(status.getAttribute("aria-haspopup")).toBe("menu");
        expect(status.getAttribute("aria-expanded")).toBe("false");
        expect(settings.hasAttribute("aria-haspopup")).toBe(false);
    });

    test.each(["press", "Enter", "ArrowRight"])("a %s tells the owner with the item and leaves the menu open", async how => {
        const w = await openOwn();

        if (how === "press") {
            menuItems()[0].click();
        }
        else {
            menuItems()[0].dispatchEvent(new KeyboardEvent("keydown", { key: how, bubbles: true }));
        }
        await settle();

        expect(w.emitted("more")).toEqual([["status", menuItems()[0]]]);
        expect(w.emitted("select")).toBeUndefined();
        expect(menu()).not.toBeNull();
    });

    test("ArrowRight on an item that leads nowhere does nothing", async () => {
        const w = await openOwn();

        menuItems()[1].focus();
        menuItems()[1].dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowRight", bubbles: true }));
        await settle();

        expect(w.emitted("more")).toBeUndefined();
        expect(w.emitted("select")).toBeUndefined();
    });
});

// A menu whose actions cannot be taken now still opens, its items drawn but never chosen and its
// note saying why, so the reason reaches a phone, which shows no tooltip, and a screen reader as the
// menu opens. Tab out of a menu beside its button goes on from the button, so a menu drawn at the
// chat's root never takes focus out of a dialog its button sits in.
describe("a menu's note and its way out", () => {
    let wrapper: VueWrapper | null = null;

    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
        document.body.innerHTML = "";
    });

    test("describes the open menu by its note, and by nothing once the note is gone", async () => {
        wrapper = mount(Menu, { props: { icon: "dots", label: "More", items: items.map(item => ({ ...item, isDisabled: true })), note: "Chat is read only." }, attachTo: document.body });
        (wrapper.get("button").element as HTMLElement).click();
        await settle();

        const note = menu()!.querySelector("[data-testid='menu-note']");
        expect(document.getElementById(menu()!.getAttribute("aria-describedby") ?? "")).toBe(note);
        menuItems()[1].click();
        await settle();
        expect(wrapper.emitted("select")).toBeUndefined();

        await wrapper.setProps({ note: "" });
        expect(menu()!.hasAttribute("aria-describedby")).toBe(false);
    });

    test("Tab closes it with focus on its button, and lets the browser go on from there", async () => {
        wrapper = mount(Menu, { props: { icon: "dots", label: "More", items }, attachTo: document.body });
        const anchor = wrapper.get("button").element as HTMLElement;
        anchor.focus();
        anchor.click();
        await settle();

        const tab = new KeyboardEvent("keydown", { key: "Tab", bubbles: true, cancelable: true });
        menuItems()[1].dispatchEvent(tab);
        await settle();

        expect(menu()).toBeNull();
        expect(document.activeElement).toBe(anchor);
        expect(tab.defaultPrevented).toBe(false);
    });

    test("draws an item's heading for the eye alone, the item its own name for the ear", async () => {
        const choices = [
            { key: "a", label: "A", isChecked: false },
            { key: "b", label: "B", isChecked: true, heading: "Later ones", ariaLabel: "Later B" }
        ];
        wrapper = mount(Menu, { props: { icon: "dots", label: "Pick", items: choices }, attachTo: document.body });
        (wrapper.get("button").element as HTMLElement).click();
        await settle();

        const radios = Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitemradio']"));
        expect(document.activeElement).toBe(radios[1]);
        expect(radios[1].getAttribute("aria-label")).toBe("Later B");
        expect(radios[0].hasAttribute("aria-label")).toBe(false);
        expect(document.querySelector("[role='menu'] [role='presentation']")?.textContent).toBe("Later ones");
    });
});

// Asked for on something else, by a right-click or a press held, a menu has no button of its own.
describe("a menu opened where it was asked for", () => {
    let wrapper: VueWrapper | null = null;
    let row: HTMLElement;

    beforeEach(() => {
        // the window, which a menu is kept inside
        Object.defineProperty(document.documentElement, "clientWidth", { configurable: true, value: 1200 });
        Object.defineProperty(document.documentElement, "clientHeight", { configurable: true, value: 800 });
        row = document.createElement("button");
        document.body.append(row);
        row.focus();
        wrapper = mount(Menu, { props: { label: "Actions for Prayer", items, beside: null }, attachTo: document.body });
    });

    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
        document.body.innerHTML = "";
        delete (document.documentElement as unknown as Record<string, unknown>).clientWidth;
        delete (document.documentElement as unknown as Record<string, unknown>).clientHeight;
    });

    async function openAt(point: { x: number, y: number } | null): Promise<void> {
        void (wrapper!.vm as unknown as { openAt(place: unknown): Promise<void> }).openAt({ owner: row, point });
        for (let i = 0; i < 20; i++) {
            await settle();
        }
    }

    test("stands under the pointer, focus on its first item, and Escape gives focus back to what it is about", async () => {
        await openAt({ x: 120, y: 80 });

        expect([menu()!.style.left, menu()!.style.top]).toEqual(["120px", "82px"]);
        expect(document.activeElement).toBe(menuItems()[0]);

        await press("Escape");
        expect(menu()).toBeNull();
        expect(document.activeElement).toBe(row);
    });

    test("a press on what it is about closes it, since only its button is the menu's own", async () => {
        await openAt({ x: 120, y: 80 });

        row.dispatchEvent(new Event("pointerdown", { bubbles: true }));
        await settle();

        expect(menu()).toBeNull();
    });
});
