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
// The clock and its menu: when a message goes, picked in one press or by date and time. The time
// zone is the caller's, told as its own clock, and so is every word that says what the menu is for.
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import LaterMenu from "../../../../../src/Communication/Chat/ChatShell/components/laterMenu.partial.obs";
import { providedSession } from "../sessionShapes";

let wrapper: VueWrapper | null = null;
let now = "2026-12-15T16:40";

async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
        await nextTick();
    }
}

function draw(later: Record<string, unknown> = {}, isPhone = false): VueWrapper {
    wrapper = mount(LaterMenu, {
        props: { later: { label: "Send later", at: null, now: () => now, ...later } },
        global: { provide: providedSession({ isPhone }) },
        attachTo: document.body
    });
    return wrapper;
}

function byTestId<T extends HTMLElement>(testId: string): T | null {
    return document.querySelector<T>(`[data-testid='${testId}']`);
}

function clock(): HTMLElement {
    return byTestId("later-clock")!;
}

function menu(): HTMLElement | null {
    return document.querySelector("[role='menu']");
}

function item(key: string): HTMLElement {
    return document.querySelector<HTMLElement>(`[role='menu'] [data-key='${key}']`)!;
}

function field(name: "date" | "time"): HTMLInputElement {
    return byTestId<HTMLInputElement>(`later-${name}`)!;
}

function words(element: Element | null): string {
    return (element?.textContent ?? "").replace(/ /g, " ").replace(/\s+/g, " ").trim();
}

async function press(element: HTMLElement): Promise<void> {
    element.focus();
    element.click();
    await settle();
}

async function key(element: Element, name: string): Promise<void> {
    element.dispatchEvent(new KeyboardEvent("keydown", { key: name, bubbles: true, cancelable: true }));
    await settle();
}

async function fill(name: "date" | "time", value: string): Promise<void> {
    field(name).value = value;
    field(name).dispatchEvent(new Event("input", { bubbles: true }));
    await settle();
}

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

beforeEach(() => {
    now = "2026-12-15T16:40";
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

describe("the clock", () => {
    test("is named by the screen and opens its three choices under that name", async () => {
        draw({ label: "Post later" });
        expect(clock().getAttribute("aria-label")).toBe("Post later");

        await press(clock());

        expect(words(document.querySelector("[role='menu'] .chat-menu-head"))).toBe("Post later");
        expect(words(item("tomorrow").querySelector(".chat-menu-title"))).toBe("Tomorrow at 9:00 AM");
        expect(words(item("tomorrow").querySelector(".chat-menu-desc"))).toBe("Wed, Dec 16");
        expect(words(item("monday").querySelector(".chat-menu-title"))).toBe("Monday at 8:00 AM");
        expect(words(item("monday").querySelector(".chat-menu-desc"))).toBe("Dec 21");
        expect(words(item("pick"))).toBe("Pick a date and time…");
    });

    test("tells the time pressed, as the caller's wall clock", async () => {
        const w = draw();
        await press(clock());
        await press(item("monday"));

        expect(w.emitted("choose")).toEqual([["2026-12-21T08:00"]]);
        expect(menu()).toBeNull();
    });

    test("names its days from the clock as it opens, not as the page did", async () => {
        draw();
        now = "2026-12-16T00:05";
        await press(clock());

        expect(words(item("tomorrow"))).toContain("Thu, Dec 17");
    });

    test("keeps its tinted look while a time is chosen", async () => {
        const w = draw({ at: "2026-12-16T09:00" });
        expect(clock().classList.contains("is-open")).toBe(true);

        await w.setProps({ later: { label: "Send later", at: null, now: () => now } });
        expect(clock().classList.contains("is-open")).toBe(false);
    });

    test("says why no time can be chosen now, and opens nothing", async () => {
        draw({ unavailable: "Only words can be scheduled. Remove the file to send later." });

        expect(clock().getAttribute("aria-disabled")).toBe("true");
        expect(clock().getAttribute("aria-label")).toBe("Send later. Only words can be scheduled. Remove the file to send later.");
        await press(clock());
        expect(menu()).toBeNull();
        await key(clock(), "ArrowDown");
        expect(menu()).toBeNull();
    });

    test("opens again once a time can be chosen, by a press and by its arrow", async () => {
        const w = draw({ unavailable: "Only words can be scheduled." });
        await w.setProps({ later: { label: "Send later", at: null, now: () => now } });
        await key(clock(), "ArrowDown");

        expect(menu()).not.toBeNull();
    });
});

describe("picking a date and time", () => {
    async function openPicker(later: Record<string, unknown> = {}, isPhone = false): Promise<VueWrapper> {
        const w = draw(later, isPhone);
        await press(clock());
        await press(item("pick"));
        return w;
    }

    test("takes the menu's place with the date in focus, on tomorrow at 9:00", async () => {
        await openPicker();

        expect(menu()).toBeNull();
        expect(byTestId("later-picker")).not.toBeNull();
        expect(document.activeElement).toBe(field("date"));
        expect([field("date").type, field("date").value]).toEqual(["date", "2026-12-16"]);
        expect([field("time").type, field("time").value]).toEqual(["time", "09:00"]);
    });

    test("opens on the time already chosen", async () => {
        await openPicker({ at: "2026-12-24T17:15" });

        expect([field("date").value, field("time").value]).toEqual(["2026-12-24", "17:15"]);
    });

    test("names no zone unless the screen gives one", async () => {
        await openPicker();

        expect(byTestId("later-zone")).toBeNull();
    });

    test("names the zone the screen gives", async () => {
        await openPicker({ zoneNote: "Phoenix time, the church's time zone" });

        expect(words(byTestId("later-zone"))).toBe("Phoenix time, the church's time zone");
    });

    test("Set time tells it, closes and gives focus back to the clock", async () => {
        const w = await openPicker();
        await fill("date", "2026-12-18");
        await fill("time", "14:30");
        await press(byTestId("later-set")!);

        expect(w.emitted("choose")).toEqual([["2026-12-18T14:30"]]);
        expect(byTestId("later-picker")).toBeNull();
        expect(document.activeElement).toBe(clock());
    });

    test("Enter in either field sets it too", async () => {
        const w = await openPicker();
        await key(field("time"), "Enter");

        expect(w.emitted("choose")).toEqual([["2026-12-16T09:00"]]);
    });

    test("holds Set time on a time gone by and says why", async () => {
        const w = await openPicker();
        await fill("date", "2026-12-15");

        expect(byTestId<HTMLButtonElement>("later-set")!.disabled).toBe(true);
        expect(words(byTestId("later-why"))).toBe("Pick a time at least two minutes from now.");
        await key(field("time"), "Enter");
        expect(w.emitted("choose")).toBeUndefined();
    });

    test("Back returns to the choices, the first in focus, and Escape from there ends on the clock", async () => {
        await openPicker();
        await press(byTestId("later-back")!);

        expect(byTestId("later-picker")).toBeNull();
        expect(document.activeElement).toBe(item("tomorrow"));
        await key(document.activeElement!, "Escape");
        expect(menu()).toBeNull();
        expect(document.activeElement).toBe(clock());
    });

    test("is a sheet on a phone, as its choices are", async () => {
        const w = draw({}, true);
        await press(clock());
        expect(menu()!.closest("[data-testid='sheet']")).not.toBeNull();
        await press(item("pick"));

        expect(byTestId("later-picker")!.closest("[data-testid='sheet']")).not.toBeNull();
        await press(byTestId("later-set")!);
        expect(w.emitted("choose")).toEqual([["2026-12-16T09:00"]]);
    });
});
