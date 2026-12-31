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
// The person's own menu, mounted: their face and name in one button at the sidebar's foot, which
// says who it is and their status, and opens the rows that are theirs. Status leads to her status
// choices, beside the menu or on a phone the sheet's own page, and a choice in it closes it all.
/* eslint-disable @typescript-eslint/naming-convention */
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import type { ChatMenuLinkBag } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatMenuLinkBag";
import OwnMenu from "../../../../../src/Communication/Chat/ChatShell/components/ownMenu.partial.obs";
import { presenceStatusKey } from "../../../../../src/Communication/Chat/ChatShell/composables/usePresenceStatus.partial";
import { FaceStatus } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { providedSession } from "../sessionShapes";

// #region Helpers

const self = "a0000001-0000-4000-8000-000000000000";
const online: FaceStatus = { state: "online", label: ", online", tip: "Online", busyUntil: null, revision: 1 };
const hidden: FaceStatus = { state: "hidden", label: ", appear offline", tip: "Appear offline", busyUntil: null, revision: 2 };
const busy: FaceStatus = { state: "busy", label: ", busy", tip: "Busy, notifications paused", busyUntil: null, revision: 3 };

let wrapper: VueWrapper | null = null;

function mountOwn(status: FaceStatus | null = online, { isPhone = false, menuLinks, points = false, ...props }: Record<string, unknown> = {}): VueWrapper {
    wrapper = mount(OwnMenu, {
        props: { campusName: "Downtown Campus", isStatusShown: true, ...props },
        global: {
            provide: {
                ...providedSession({ isPhone: isPhone === true, points: points === true, menuLinks: menuLinks as ChatMenuLinkBag[] | undefined, me: { personAliasGuid: self, name: "Jordan Lee" } }),
                [presenceStatusKey as symbol]: { statusOf: (guid: string) => guid === self ? status : null, register: () => () => undefined, now: () => Date.now() }
            }
        },
        attachTo: document.body
    });
    return wrapper;
}

function button(): HTMLElement {
    return document.querySelector<HTMLElement>("[data-testid='sidebar-me']")!;
}

function menus(): string[] {
    return Array.from(document.querySelectorAll("[role='menu']")).map(menu => menu.getAttribute("aria-label") ?? "");
}

function item(key: string): HTMLElement {
    return document.querySelector<HTMLElement>(`[role='menu'] [data-key='${key}']`)!;
}

async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
        await nextTick();
    }
}

async function press(element: HTMLElement): Promise<void> {
    element.focus();
    element.click();
    await settle();
}

async function key(name: string): Promise<void> {
    document.activeElement!.dispatchEvent(new KeyboardEvent("keydown", { key: name, bubbles: true, cancelable: true }));
    await settle();
}

// #endregion Helpers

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

describe("the button", () => {
    test("is her face with its badge, her name and her campus, named by all it shows", () => {
        mountOwn();

        expect(button().querySelectorAll(".chat-av")).toHaveLength(1);
        expect(button().querySelector("[data-testid='status-badge']")?.getAttribute("data-state")).toBe("online");
        expect(button().querySelector("[data-testid='sidebar-me-campus']")?.textContent).toBe("Downtown Campus");
        expect(button().getAttribute("aria-label")).toBe("Jordan Lee, your menu. Your status: Online");
        expect(button().getAttribute("aria-haspopup")).toBe("menu");
    });

    // A status she set holds until she takes it off, so her name carries it where her campus was.
    test.each([
        [busy, "Busy"],
        [hidden, "Appear offline"]
    ])("says a status she set under her name, in place of her campus", (status, words) => {
        mountOwn(status);

        expect(button().querySelector("[data-testid='sidebar-me-campus']")?.textContent).toContain(words);
        expect(button().textContent).not.toContain("Downtown Campus");
        expect(button().querySelector("[data-testid='status-badge']")?.getAttribute("data-state")).toBe(status.state);
    });

    test("says a status not saved yet while a save keeps failing", async () => {
        const w = mountOwn(hidden, { isStatusRetrying: true });

        expect(button().getAttribute("aria-label")).toBe("Jordan Lee, your menu. Your status: Appear offline, not saved yet. Trying again.");

        await w.setProps({ isStatusRetrying: false });

        expect(button().getAttribute("aria-label")).toBe("Jordan Lee, your menu. Your status: Appear offline");
    });

    test("says no status while hers is not yet known", () => {
        mountOwn(null);

        expect(button().getAttribute("aria-label")).toBe("Jordan Lee, your menu");
        expect(button().querySelector("[data-testid='status-badge']")).toBeNull();
    });

    // The button's name already carries it, so resting on the badge shows no tip of its own.
    test("its badge holds no tip of its own inside the button", async () => {
        jest.useFakeTimers();
        try {
            mountOwn();

            button().querySelector("[data-testid='status-badge']")!.dispatchEvent(new MouseEvent("mouseenter"));
            jest.advanceTimersByTime(1000);
            await nextTick();

            expect(document.querySelectorAll("[role='tooltip']")).toHaveLength(0);
        }
        finally {
            jest.useRealTimers();
        }
    });
});

describe("the menu", () => {
    test("opens with Status, what it stands at, and Settings", async () => {
        const w = mountOwn();
        await press(button());

        expect(menus()).toEqual(["Your menu"]);
        expect(Array.from(document.querySelectorAll<HTMLElement>("[role='menuitem']")).map(row => row.dataset.key)).toEqual(["status", "settings"]);
        expect(item("status").textContent).toContain("Online");

        await press(item("settings"));
        expect(w.emitted("settings")).toHaveLength(1);
        expect(menus()).toEqual([]);
    });

    test("Status opens her choices beside it, pressed again closes them, and a choice closes it all", async () => {
        const w = mountOwn();
        await press(button());

        await press(item("status"));
        expect(menus()).toEqual(["Your menu", "Change your status"]);
        expect(item("status").getAttribute("aria-expanded")).toBe("true");

        await press(item("status"));
        expect(menus()).toEqual(["Your menu"]);
        expect(item("status").getAttribute("aria-expanded")).toBe("false");

        await press(item("status"));
        await press(item("busy-off"));
        expect(w.emitted("status")).toEqual([[{ busy_until: "infinity", appear_offline: false }]]);
        expect(menus()).toEqual([]);
        expect(document.activeElement).toBe(button());
    });

    test("by keyboard, Right opens the choices, Left goes back to Status, and Escape closes one at a time", async () => {
        mountOwn();
        await press(button());
        expect(document.activeElement).toBe(item("status"));

        await key("ArrowRight");
        expect(document.activeElement).toBe(item("auto"));

        await key("ArrowLeft");
        expect(menus()).toEqual(["Your menu"]);
        expect(document.activeElement).toBe(item("status"));

        await key("ArrowRight");
        await key("Escape");
        expect(menus()).toEqual(["Your menu"]);

        await key("Escape");
        expect(menus()).toEqual([]);
        expect(document.activeElement).toBe(button());
    });

    test("Tab past her choices closes both, from the button on", async () => {
        mountOwn();
        await press(button());
        await key("ArrowRight");

        await key("Tab");

        expect(menus()).toEqual([]);
        expect(document.activeElement).toBe(button());
    });
});

describe("on a phone", () => {
    test("is one sheet, which Status turns to her choices and Back turns back", async () => {
        const w = mountOwn(online, { isPhone: true });
        await press(button());
        expect(document.querySelectorAll("[data-testid='sheet']")).toHaveLength(1);

        await press(item("status"));
        expect(document.querySelectorAll("[data-testid='sheet']")).toHaveLength(1);
        expect(item("auto").getAttribute("aria-checked")).toBe("true");

        await press(document.querySelector<HTMLElement>("[data-testid='page-back']")!);
        expect(item("auto")).toBeNull();

        await press(item("status"));
        await press(item("appear_offline"));
        expect(w.emitted("status")).toEqual([[{ busy_until: null, appear_offline: true }]]);
        expect(document.querySelector("[data-testid='sheet']")).toBeNull();
    });
});

describe("the church's own links", () => {
    const menuLinks: ChatMenuLinkBag[] = [
        { title: "Kudos <b>Leaders</b>", url: "/leaderboard", iconCssClass: "ti ti-trophy" },
        { title: "Give Feedback", url: "https://example.org/feedback", iconCssClass: null }
    ];

    test.each([false, true])("stand between Status and Settings in the church's order (phone: %s)", async isPhone => {
        mountOwn(online, { isPhone, menuLinks });
        await press(button());

        expect(Array.from(document.querySelectorAll("[role='menu'] [data-key]")).map(one => one.getAttribute("data-key"))).toEqual(["status", "link-0", "link-1", "settings"]);
        expect(item("link-0").querySelector(".chat-menu-label")?.textContent).toBe("Kudos <b>Leaders</b>");
    });

    test("open in a new tab that cannot reach back, each with its own icon or the plain link", async () => {
        mountOwn(online, { menuLinks });
        await press(button());

        const [first, second] = [item("link-0"), item("link-1")];
        expect(first.tagName).toBe("A");
        expect(first.getAttribute("href")).toBe("/leaderboard");
        expect(first.getAttribute("target")).toBe("_blank");
        expect(first.getAttribute("rel")).toBe("noopener noreferrer");
        expect(first.querySelector("i")?.className).toBe("ti ti-trophy");
        expect(first.querySelector("svg")).toBeNull();
        expect(second.getAttribute("href")).toBe("https://example.org/feedback");
        expect(second.querySelector("i")).toBeNull();
        expect(second.querySelector("svg")).not.toBeNull();
        expect(item("settings").tagName).toBe("BUTTON");
    });

    test("pressed, close the menu and ask nothing of the chat; Enter follows them too", async () => {
        const w = mountOwn(online, { menuLinks });
        await press(button());
        const followed = jest.fn((event: Event) => event.preventDefault());
        item("link-0").addEventListener("click", followed);
        item("link-0").focus();
        await key("Enter");

        expect(followed).toHaveBeenCalledTimes(1);
        expect(menus()).toEqual([]);
        expect(w.emitted("settings")).toBeUndefined();
        expect(w.emitted("status")).toBeUndefined();
    });

    test.each([[false, ["status", "link-1", "settings"]], [true, ["status", "link-0", "link-1", "settings"]]])("one for points shows only while Chat Points is on (on: %s)", async (points, expected) => {
        mountOwn(online, { points, menuLinks: [{ ...menuLinks[0], isForPoints: true }, { ...menuLinks[1], isForPoints: false }] });
        await press(button());

        expect(Array.from(document.querySelectorAll("[role='menu'] [data-key]")).map(one => one.getAttribute("data-key"))).toEqual(expected);
    });

    test("without any, the menu is Status and Settings as before", async () => {
        mountOwn();
        await press(button());

        expect(Array.from(document.querySelectorAll("[role='menu'] [data-key]")).map(one => one.getAttribute("data-key"))).toEqual(["status", "settings"]);
    });
});
