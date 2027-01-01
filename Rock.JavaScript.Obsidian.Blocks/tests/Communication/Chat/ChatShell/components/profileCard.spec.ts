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
// The profile card, mounted: the person a name, a face or a chip names, as chat_get_person answers
// them. A glance that leaves the person's message readable: their face, name with no pill, the
// status words and campus line, and one row of actions, Message and Details at equal widths and a
// square More holding Block, or Unblock for someone blocked. The person's own card offers Chat
// settings in Message's place and no More. Their contact and the church's template are
// the profile panel's, which Details opens. It stands 8 px under the name, face or chip that was
// pressed, its left edge on it, and above it only where there is no room below. The
// card is a dialog named for the person, takes focus as it opens, and Escape gives focus back to
// what opened it.
/* eslint-disable @typescript-eslint/naming-convention */
import { providedSession } from "../sessionShapes";
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import ProfileCard from "../../../../../src/Communication/Chat/ChatShell/components/profileCard.partial.obs";
import { PersonProfile } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { join } from "path";
import { anna, badgesIn, carl, createStatusStore, provideStatus, setsBothRings, shellFolder, StatusStore, styleRules, swaps, viewer } from "../statusStore";

// #region Fixtures

const downtown = { guid: "d0000001-0000-4000-8000-000000000000", name: "Downtown Campus", shortCode: "Downtown" };
const north = { guid: "d0000002-0000-4000-8000-000000000000", name: "North Campus", shortCode: null };

/** A person in the exact shape chat_get_person answers: Anna, who shows her details, in Downtown. */
function profile(overrides: Partial<PersonProfile> = {}): PersonProfile {
    return {
        person_alias_guid: "a0000002-0000-4000-8000-000000000000",
        nick_name: "Anna",
        last_name: "Reyes",
        avatar_url: null,
        campus_id: downtown.guid,
        is_self: false,
        is_leader: false,
        details: { badge_keys: ["member", "baptized"] },
        can_message: true,
        dm_channel_id: null,
        ...overrides
    };
}

// #endregion Fixtures

// #region Helpers

let wrapper: VueWrapper | null = null;

function mountCard(person: PersonProfile = profile(), props: Record<string, unknown> = {}): VueWrapper {
    wrapper = mount(ProfileCard, {
        props: {
            person,
            campuses: [downtown, north],
            ...props
        },
        attachTo: document.body
    });
    return wrapper;
}

/** The card's own element, the dialog. */
function card(w: VueWrapper): HTMLElement {
    return w.get("[data-testid='profile-card']").element as HTMLElement;
}

async function settle(): Promise<void> {
    await nextTick();
    await nextTick();
}

/** The test ids of the action row's controls, in order: its buttons and the More menu's button. */
function actionIds(w: VueWrapper): string[] {
    return w.findAll("[data-testid='profile-actions'] button").map(button => button.attributes("data-testid") ?? "");
}

/** Opens the card's More and answers its items' keys, in order. */
async function openMore(w: VueWrapper): Promise<string[]> {
    await w.get("[data-testid='profile-more']").trigger("click");
    await settle();
    return Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [data-key]")).map(item => item.dataset.key ?? "");
}

// #endregion Helpers

beforeAll(() => {
    // jsdom has no ResizeObserver, and a popover keeps its place beside its opener with one.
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

describe("the card", () => {
    test("is a dialog named for the person, by their full name", () => {
        const w = mountCard();

        expect(card(w).getAttribute("role")).toBe("dialog");
        expect(card(w).getAttribute("aria-label")).toBe("Profile, Anna Reyes");
        expect(w.get("[data-testid='profile-name']").text()).toBe("Anna Reyes");
    });

    test("draws the person's photo through the image reveal, hidden until decoded", () => {
        const w = mountCard(profile({ avatar_url: "https://photos.example/anna.jpg" }));
        const photo = w.get("img.chat-av-photo");

        expect(photo.classes()).toContain("chat-img-hold");

        photo.element.dispatchEvent(new Event("load"));

        expect(photo.classes()).not.toContain("chat-img-hold");
    });

    test("takes focus as it opens", async () => {
        const opener = document.createElement("button");
        document.body.appendChild(opener);
        opener.focus();

        const w = mountCard();
        await settle();

        expect(document.activeElement).toBe(card(w));
    });

    test("closes on Escape and gives focus back to what opened it", async () => {
        const opener = document.createElement("button");
        document.body.appendChild(opener);
        opener.focus();
        const w = mountCard();
        await settle();

        card(w).dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();

        expect(w.emitted("close")).toHaveLength(1);
        expect(document.activeElement).toBe(opener);
    });

    test("closes when Tab takes focus out of it, leaving focus where Tab put it", async () => {
        const before = document.createElement("button");
        const after = document.createElement("button");
        document.body.append(before, after);
        before.focus();
        const w = mountCard();
        await settle();
        const message = w.get("[data-testid='profile-message']").element as HTMLElement;
        message.focus();

        // as a browser moves focus on Tab past the card's last control
        message.dispatchEvent(new FocusEvent("focusout", { bubbles: true, relatedTarget: after }));
        after.focus();
        await settle();

        expect(w.emitted("close")).toHaveLength(1);
        expect(document.activeElement).toBe(after);
    });

    test("stays open as focus moves between its own parts", async () => {
        const w = mountCard();
        await settle();
        const message = w.get("[data-testid='profile-message']").element as HTMLElement;

        card(w).dispatchEvent(new FocusEvent("focusout", { bubbles: true, relatedTarget: message }));
        await settle();

        expect(w.emitted("close")).toBeUndefined();
    });

    test("closes on Escape wherever focus is, giving focus back to what opened it", async () => {
        const opener = document.createElement("button");
        document.body.appendChild(opener);
        opener.focus();
        const w = mountCard();
        await settle();

        // a key that reaches the page outside the card, as one with focus nowhere does
        document.body.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();

        expect(w.emitted("close")).toHaveLength(1);
        expect(document.activeElement).toBe(opener);
    });

    test("marks what opened it as expanded while it is open, so a member row keeps its actions beside it", async () => {
        const row = document.createElement("li");
        const opener = document.createElement("button");
        row.appendChild(opener);
        document.body.appendChild(row);
        const w = mountCard(profile(), { anchor: opener });
        await settle();

        expect(opener.getAttribute("aria-expanded")).toBe("true");

        card(w).dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();
        expect(opener.hasAttribute("aria-expanded")).toBe(false);
    });

    // As the face a message gives up to the one sent after it.
    test("once what opened it has left the page, Escape gives focus to the place named for that", async () => {
        const opener = document.createElement("button");
        const message = document.createElement("button");
        document.body.append(opener, message);
        const w = mountCard(profile(), { anchor: opener, returnTo: () => message });
        await settle();
        opener.remove();

        card(w).dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();

        expect(document.activeElement).toBe(message);
        message.remove();
    });

    test("closes on a press outside it", async () => {
        const outside = document.createElement("div");
        document.body.appendChild(outside);
        const w = mountCard();
        await settle();

        outside.dispatchEvent(new MouseEvent("pointerdown", { bubbles: true }));
        await settle();

        expect(w.emitted("close")).toHaveLength(1);
    });
});

describe("the name line", () => {
    test("carries no Leader pill, even for a leader of the room the card was opened from", () => {
        const w = mountCard(profile({ is_leader: true }));

        expect(w.find("[data-testid='profile-leader']").exists()).toBe(false);
        expect(w.get("[data-testid='profile-name']").text()).toBe("Anna Reyes");
    });

    test("carries no pill for anyone else", () => {
        const w = mountCard();

        expect(w.find("[data-testid='profile-leader']").exists()).toBe(false);
        expect(w.find("[data-testid='profile-you']").exists()).toBe(false);
    });

    test("carries no You pill on the person's own card", () => {
        const w = mountCard(profile({ is_self: true }));

        expect(w.find("[data-testid='profile-you']").exists()).toBe(false);
        expect(w.get("[data-testid='profile-name']").text()).toBe("Anna Reyes");
    });
});

describe("the campus line", () => {
    test("names the campus from the init box's campuses, whatever the person's setting", () => {
        const shown = mountCard();
        expect(shown.get("[data-testid='profile-campus']").text()).toBe("Downtown Campus");
        shown.unmount();

        const kept = mountCard(profile({ details: null }));
        expect(kept.get("[data-testid='profile-campus']").text()).toBe("Downtown Campus");
    });

    test("matches the campus in any letter case", () => {
        const w = mountCard(profile({ campus_id: downtown.guid.toUpperCase() }));

        expect(w.get("[data-testid='profile-campus']").text()).toBe("Downtown Campus");
    });

    test("is left out for a person with no campus, or one the church no longer lists", () => {
        const none = mountCard(profile({ campus_id: null }));
        expect(none.find("[data-testid='profile-campus']").exists()).toBe(false);
        none.unmount();

        const gone = mountCard(profile({ campus_id: "d0000009-0000-4000-8000-000000000000" }));
        expect(gone.find("[data-testid='profile-campus']").exists()).toBe(false);
    });
});

describe("the look", () => {
    test("shows every known badge in church order, whether or not the person shows their details", async () => {
        const badges = Array.from({ length: 6 }, (_, i) => ({
            badge_key: String(i), name: "Badge " + i, sort_order: i, icon_css: null, bg_color: null, fg_color: null
        }));
        const details = { badge_keys: badges.map(b => b.badge_key).reverse().concat("retired") };
        const w = mountCard(profile({ details }), { badges });
        expect(w.findAll("[data-testid='profile-badge']").map(b => b.text())).toEqual(badges.map(b => b.name));
        await w.setProps({ person: profile({ ...details, details: null }) });
        expect(w.findAll("[data-testid='profile-badge']").map(b => b.text())).toEqual(badges.map(b => b.name));
        await w.setProps({ person: profile({ badge_keys: [], details: null }) });
        expect(w.find("[data-testid='profile-badges']").exists()).toBe(false);
        await w.setProps({ person: profile({ ...details, details, is_bot: true }) });
        expect(w.find("[data-testid='profile-badges']").exists()).toBe(false);
    });

    test("has no band: the face sits in a row with the name and campus", () => {
        const w = mountCard();

        expect(w.find(".chat-pc-band").exists()).toBe(false);
        expect(card(w).style.getPropertyValue("--chat-av-hue")).toBe("");
        const identity = w.get("[data-testid='profile-identity']");
        expect(identity.find("[data-testid='profile-name']").exists()).toBe(true);
        expect(identity.find("[data-testid='profile-campus']").exists()).toBe(true);
    });

    test("keeps Rock's contact rows and the church's template on the panel", () => {
        const w = mountCard(profile());

        expect(w.find("[data-testid='profile-details']").exists()).toBe(false);
        expect(w.find("[data-testid='profile-note']").exists()).toBe(false);
        expect(w.find(".chat-skeleton").exists()).toBe(false);
    });
});

// The card stands at what was pressed, a message's name, its face or a chip in its words alike:
// under it, its left edge on it, and above it only without room.
describe("where it is placed", () => {
    type Box = { left: number, top: number, width: number, height: number };

    function boxed(element: HTMLElement, box: Box): void {
        element.getBoundingClientRect = () => ({ ...box, x: box.left, y: box.top, right: box.left + box.width, bottom: box.top + box.height, toJSON: () => box }) as DOMRect;
    }

    /**
     * Opens the card from inside a message row, in a window 1000 by 800; the card is 300 by 180.
     * The face is 16 px in and 4 px down the row, the name 64 and 4, a chip in the words 200 and 30.
     */
    async function openFrom(row: Box, opener: "face" | "name" | "chip"): Promise<HTMLElement> {
        Object.defineProperty(document.documentElement, "clientWidth", { configurable: true, value: 1000 });
        Object.defineProperty(document.documentElement, "clientHeight", { configurable: true, value: 800 });
        const message = document.createElement("div");
        message.dataset.messageId = "42";
        const face = document.createElement("span");
        const name = document.createElement("button");
        const chip = document.createElement("span");
        message.append(face, name, chip);
        document.body.append(message);
        boxed(message, row);
        boxed(face, { left: row.left + 16, top: row.top + 4, width: 36, height: 36 });
        boxed(name, { left: row.left + 64, top: row.top + 4, width: 80, height: 18 });
        boxed(chip, { left: row.left + 200, top: row.top + 30, width: 90, height: 20 });

        const sized = jest.spyOn(HTMLElement.prototype, "offsetWidth", "get").mockImplementation(function (this: HTMLElement) {
            return this.classList.contains("chat-pc") ? 300 : 0;
        });
        const tall = jest.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (this: HTMLElement) {
            return this.classList.contains("chat-pc") ? 180 : 0;
        });

        const w = mountCard(profile(), { anchor: { face, name, chip }[opener] });
        await settle();
        await new Promise(resolve => setTimeout(resolve, 0));
        await settle();
        sized.mockRestore();
        tall.mockRestore();

        return card(w);
    }

    test.each([
        ["face", 300 + 16, 200 + 4 + 36 + 8],
        ["name", 300 + 64, 200 + 4 + 18 + 8],
        ["chip", 300 + 200, 200 + 30 + 20 + 8]
    ] as const)("from a message's %s it stands 8 px under it, its left edge on it", async (opener, left, top) => {
        const placed = await openFrom({ left: 300, top: 200, width: 600, height: 60 }, opener);

        expect(placed.style.left).toBe(`${left}px`);
        expect(placed.style.top).toBe(`${top}px`);
    });

    // From a Members row the card stands beside the panel, its own face level with the row's: the
    // two faces' middles on one line, whatever the card's name makes of its height.
    test("from a Members row it stands 8 px left of the panel, its face's middle on the row's face's middle", async () => {
        Object.defineProperty(document.documentElement, "clientWidth", { configurable: true, value: 1000 });
        Object.defineProperty(document.documentElement, "clientHeight", { configurable: true, value: 800 });
        const panel = document.createElement("div");
        panel.className = "chat-panel";
        const who = document.createElement("button");
        const face = document.createElement("span");
        panel.append(who, face);
        document.body.append(panel);
        boxed(panel, { left: 700, top: 0, width: 300, height: 800 });
        boxed(who, { left: 700, top: 300, width: 300, height: 48 });
        // the row's face stands above the button's middle, as beside a name on two lines, so the
        // card follows the face and not the button it was pressed on
        boxed(face, { left: 710, top: 296, width: 36, height: 36 });

        // the card's face, 56 px, sits 20 px down a card whose name runs to two lines
        const sized = jest.spyOn(HTMLElement.prototype, "offsetWidth", "get").mockImplementation(function (this: HTMLElement) {
            return this.classList.contains("chat-pc") ? 300 : 0;
        });
        const tall = jest.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (this: HTMLElement) {
            return this.classList.contains("chat-pc") ? 180 : this.classList.contains("chat-pile") && !!this.closest(".chat-pc-id") ? 56 : 0;
        });
        const down = jest.spyOn(HTMLElement.prototype, "offsetTop", "get").mockImplementation(function (this: HTMLElement) {
            return this.classList.contains("chat-pile") && !!this.closest(".chat-pc-id") ? 20 : 0;
        });

        const w = mountCard(profile(), { anchor: who, face, place: "panel" });
        await settle();
        await new Promise(resolve => setTimeout(resolve, 0));
        await settle();
        sized.mockRestore();
        tall.mockRestore();
        down.mockRestore();

        const placed = card(w);
        expect(placed.style.left).toBe(`${700 - 8 - 300}px`);
        expect(placed.style.top).toBe(`${296 + 18 - (20 + 28)}px`);
        panel.remove();
    });

    test("with no room below the name it stands 8 px above it, its left edge still on it", async () => {
        const placed = await openFrom({ left: 300, top: 640, width: 600, height: 60 }, "name");

        expect(placed.style.left).toBe("364px");
        expect(placed.style.top).toBe(`${640 + 4 - 8 - 180}px`);
    });

    // The person is read before the card is drawn, and what was pressed can go meanwhile.
    test("under where its opener was, in the chat's root, where that left the page before the card was drawn", async () => {
        Object.defineProperty(document.documentElement, "clientWidth", { configurable: true, value: 1000 });
        Object.defineProperty(document.documentElement, "clientHeight", { configurable: true, value: 800 });
        const host = document.createElement("div");
        document.body.append(host);
        const pressed = { x: 316, y: 204, left: 316, top: 204, right: 350, bottom: 238, width: 34, height: 34, toJSON: () => ({}) } as DOMRect;

        const w = mountCard(profile(), { anchor: document.createElement("button"), pressed, host });
        await settle();
        await new Promise(resolve => setTimeout(resolve, 0));
        await settle();

        const placed = host.querySelector<HTMLElement>(":scope > [data-testid='profile-card']");
        expect(placed?.style.left).toBe("316px");
        expect(placed?.style.top).toBe("246px");
        w.unmount();
        host.remove();
    });

    test("near the window's right edge it is kept 8 px inside", async () => {
        const placed = await openFrom({ left: 700, top: 200, width: 290, height: 60 }, "name");

        expect(placed.style.left).toBe(`${1000 - 8 - 300}px`);
    });
});

// The press moves focus to the opener before its click arrives, which alone would close the card
// in time for the click to open it again.
test("what opened it, pressed again, closes it and asks for no other card", async () => {
    const opener = document.createElement("button");
    const asked = jest.fn();
    opener.addEventListener("click", asked);
    document.body.append(opener);
    const w = mountCard(profile(), { anchor: opener });
    await settle();

    opener.focus();
    await settle();
    expect(w.emitted("close")).toBeUndefined();
    opener.click();
    await settle();

    expect(w.emitted("close")).toHaveLength(1);
    expect(asked).not.toHaveBeenCalled();
    opener.click();
    expect(asked).toHaveBeenCalledTimes(1);
    opener.remove();
});

// The switch for a person's own details is Chat settings' alone; their own card is a way there.
describe("the person's own switch", () => {
    test("is not on their own card, whichever way it is set", () => {
        const on = mountCard(profile({ is_self: true, can_message: false }));
        expect(on.find("[data-testid='switch-profile_details']").exists()).toBe(false);
        on.unmount();

        const off = mountCard(profile({ is_self: true, can_message: false, details: null }));
        expect(off.find("[data-testid='switch-profile_details']").exists()).toBe(false);
    });

    test("leaves their own card Settings and Details at equal widths, with no More", () => {
        const w = mountCard(profile({ is_self: true, can_message: false }));

        expect(actionIds(w)).toEqual(["profile-settings", "profile-details-open"]);
        expect(w.findAll("[data-testid='profile-actions'] .chat-pc-wide")).toHaveLength(2);
        expect(w.find("[data-testid='profile-more']").exists()).toBe(false);
    });

    test("is not on anyone else's card", () => {
        const w = mountCard();

        expect(w.find("[data-testid='switch-profile_details']").exists()).toBe(false);
    });
});

describe("Message", () => {
    test("is offered for someone the person may message, and asks for that person", async () => {
        const anna = profile({ dm_channel_id: "c0000005-0000-4000-8000-000000000000" });
        const w = mountCard(anna);

        const message = w.get("[data-testid='profile-message']");
        expect(message.element.tagName).toBe("BUTTON");
        expect(message.text()).toBe("Message");
        await message.trigger("click");

        expect(w.emitted("message")).toEqual([[anna]]);
        expect(w.find("[data-testid='profile-cannot-message']").exists()).toBe(false);
    });

    test("gives way to a quiet box for someone who cannot be messaged, naming them by first name", () => {
        const w = mountCard(profile({ nick_name: "Luis", last_name: "Romero", can_message: false }));

        expect(w.find("[data-testid='profile-message']").exists()).toBe(false);
        expect(w.get("[data-testid='profile-cannot-message']").text().replace(/\s+/g, " ").trim())
            .toBe("Direct messages aren't available with Luis.");
    });

    test("is left out of the person's own card, with no box in its place", () => {
        const w = mountCard(profile({ is_self: true, can_message: false }));

        expect(w.find("[data-testid='profile-message']").exists()).toBe(false);
        expect(w.find("[data-testid='profile-cannot-message']").exists()).toBe(false);
    });
});

// The church's badges as the bootstrap lists them; a person's details name theirs by key.
describe("Settings", () => {
    test("is offered on the person's own card, and asks for the settings", async () => {
        const w = mountCard(profile({ is_self: true, can_message: false }));

        const settings = w.get("[data-testid='profile-settings']");
        expect(settings.element.tagName).toBe("BUTTON");
        expect(settings.text()).toBe("Settings");
        await settings.trigger("click");

        expect(w.emitted("settings")).toHaveLength(1);
    });

    test("is not offered on anyone else's card", () => {
        const w = mountCard();

        expect(w.find("[data-testid='profile-settings']").exists()).toBe(false);
    });
});

describe("the action row", () => {
    test("is Message and Details at equal widths, then a square More", () => {
        const w = mountCard();

        expect(actionIds(w)).toEqual(["profile-message", "profile-details-open", "profile-more"]);
        expect(w.findAll("[data-testid='profile-actions'] .chat-pc-wide")).toHaveLength(2);
        expect(w.find("[data-testid='profile-actions'] .chat-pc-wide [data-testid='profile-more']").exists()).toBe(false);
        expect(w.get("[data-testid='profile-more']").attributes("aria-label")).toBe("More");
    });

    test("shares the row's width equally between its wide buttons, the More keeping its square", () => {
        const sheet = join(shellFolder, "components/profileCard.partial.obs");
        const wide = styleRules(sheet, /^\.chat-pc-wide$/).join(";");

        expect(styleRules(sheet, /^\.chat-pc-row$/).join(";")).toMatch(/display:\s*flex/);
        expect(wide).toMatch(/flex:\s*1 1 0/);
        expect(wide).toMatch(/min-width:\s*0/);
    });

    test("Details asks for the person's full profile", async () => {
        const anna = profile();
        const w = mountCard(anna);

        const details = w.get("[data-testid='profile-details-open']");
        expect(details.text()).toBe("Details");
        await details.trigger("click");

        expect(w.emitted("details")).toEqual([[anna]]);
    });

    test("for someone who cannot be messaged is Details and More under the words", () => {
        const w = mountCard(profile({ can_message: false }));

        expect(actionIds(w)).toEqual(["profile-details-open", "profile-more"]);
        const words = w.get("[data-testid='profile-cannot-message']").element;
        expect(words.compareDocumentPosition(w.get("[data-testid='profile-details-open']").element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });
});

describe("blocking from the card", () => {
    test("someone else's card holds Block in its More, and asks for it", async () => {
        const w = mountCard(profile());

        expect(w.find("[data-testid='profile-block']").exists()).toBe(false);
        expect(await openMore(w)).toEqual(["block", "report"]);
        document.querySelector<HTMLElement>("[data-key='block']")!.click();
        await settle();

        expect(w.emitted("block")?.[0]?.[0]).toMatchObject({ person_alias_guid: "a0000002-0000-4000-8000-000000000000" });
    });

    test("a card of someone the person blocked says so in words, with only a More that holds Unblock", async () => {
        const w = mountCard(profile({ is_blocked: true, can_message: false }));

        expect(w.get("[data-testid='profile-blocked']").text()).toContain("You blocked Anna.");
        expect(actionIds(w)).toEqual(["profile-more"]);
        expect(w.find("[data-testid='profile-cannot-message']").exists()).toBe(false);
        expect(await openMore(w)).toEqual(["unblock", "report"]);
        document.querySelector<HTMLElement>("[data-key='unblock']")!.click();
        await settle();

        expect(w.emitted("unblock")).toHaveLength(1);
    });

    // Blocking first and reporting later is the common order, so Report stays once they are blocked.
    test("More holds Report under Block, and under Unblock once they are blocked, and asks for it", async () => {
        const w = mountCard(profile());
        const items = await openMore(w);
        expect(items.indexOf("report")).toBe(items.indexOf("block") + 1);
        const report = document.querySelector<HTMLElement>("[data-key='report']")!;
        expect(report.textContent?.trim()).toBe("Report");
        report.click();
        await settle();
        expect(w.emitted("report")?.[0]?.[0]).toMatchObject({ person_alias_guid: "a0000002-0000-4000-8000-000000000000" });
        w.unmount();

        const blocked = mountCard(profile({ is_blocked: true, can_message: false }));
        expect(await openMore(blocked)).toEqual(["unblock", "report"]);
        document.querySelector<HTMLElement>("[data-key='report']")!.click();
        await settle();
        expect(blocked.emitted("report")).toHaveLength(1);
    });

    test("the person's own card offers no Report", () => {
        const w = mountCard(profile({ is_self: true }));

        expect(w.find("[data-testid='profile-more']").exists()).toBe(false);
        expect(document.querySelector("[data-key='report']")).toBeNull();
    });

    test("the person's own card offers neither", () => {
        const w = mountCard(profile({ is_self: true }));

        expect(w.find("[data-testid='profile-more']").exists()).toBe(false);
        expect(w.find("[data-testid='profile-block']").exists()).toBe(false);
        expect(w.find("[data-testid='profile-unblock']").exists()).toBe(false);
    });

    test("a block or unblock still out holds its item, and choosing it asks nothing", async () => {
        const w = mountCard(profile({ is_blocked: true, can_message: false }), { isBlockBusy: true });

        await openMore(w);
        const unblock = document.querySelector<HTMLElement>("[data-key='unblock']")!;
        expect(unblock.getAttribute("aria-disabled")).toBe("true");
        unblock.click();
        await settle();

        expect(w.emitted("unblock")).toBeUndefined();
    });

    test("stays open while focus is in its own More menu", async () => {
        const w = mountCard(profile());
        await settle();
        await openMore(w);
        const item = document.querySelector<HTMLElement>("[data-key='block']")!;

        card(w).dispatchEvent(new FocusEvent("focusout", { bubbles: true, relatedTarget: item }));
        await settle();

        expect(w.emitted("close")).toBeUndefined();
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

    const identity = (w: VueWrapper): Element => w.get("[data-testid='profile-identity']").element;
    const line = (w: VueWrapper): string | null => {
        const found = w.find("[data-testid='profile-line']");
        return found.exists() ? found.text().replace(/\s+/g, " ").trim() : null;
    };

    test("an inactive person keeps Details without presence or Message, and says no more than for anybody who cannot be written to", () => {
        const w = mountCard(profile({ person_alias_guid: anna, is_inactive: true, can_message: false }));
        expect(badgesIn(identity(w))).toEqual([]);
        expect(line(w)).toBeNull();
        expect(actionIds(w)).toEqual(["profile-details-open", "profile-more"]);
        const note = (card: VueWrapper): string => card.get("[data-testid='profile-cannot-message']").text();
        expect(note(w)).toBe(note(mountCard(profile({ person_alias_guid: anna, can_message: false }))));
    });

    test("the card draws the person's badge and their words on the campus line", () => {
        const w = mountCard(profile({ person_alias_guid: anna.toUpperCase() }));

        expect(badgesIn(identity(w))).toEqual([{ state: "online", isMoving: false }]);
        expect(line(w)).toBe("Online, Downtown Campus");
        expect(w.get("[data-testid='profile-status']").text()).toBe("Online");
        expect(w.get("[data-testid='profile-campus']").text()).toBe("Downtown Campus");
    });

    test("the words stand alone with no campus, and the line holds only the campus when the store says nothing", () => {
        expect(line(mountCard(profile({ person_alias_guid: anna, campus_id: null })))).toBe("Online");
        wrapper?.unmount();
        expect(line(mountCard(profile({ person_alias_guid: carl })))).toBe("Downtown Campus");
        wrapper?.unmount();
        expect(line(mountCard(profile({ person_alias_guid: carl, campus_id: null })))).toBeNull();
    });

    test("her own card draws her own face in her own words, and her hollow ring under Appear offline", async () => {
        const w = mountCard(profile({ person_alias_guid: viewer, is_self: true, campus_id: null }));
        expect(line(w)).toBe("Online");

        status.mine.value = { busy_until: null, appear_offline: true };
        await nextTick();

        expect(badgesIn(identity(w)).map(badge => badge.state)).toEqual(["hidden"]);
        expect(line(w)).toBe("Appear offline");
    });

    // The card says who she is to the people who open it, so her own Busy reads as theirs does;
    // what a Busy does to her is said where she acts on it, her face and the Status group.
    test.each([
        ["Busy until 3:00 PM", new Date(2026, 10, 10, 15, 0).toISOString()],
        ["Busy", "infinity"]
    ])("her own card says her Busy in the words others' cards use: %s", async (words, busyUntil) => {
        jest.useFakeTimers({ now: new Date(2026, 10, 10, 12, 0), doNotFake: ["nextTick", "queueMicrotask", "setImmediate", "setTimeout", "clearTimeout", "setInterval", "clearInterval", "requestAnimationFrame", "cancelAnimationFrame"] });
        unprovide();
        status = createStatusStore({ clock: "page" });
        unprovide = provideStatus(status);
        status.mine.value = { busy_until: busyUntil, appear_offline: false };

        try {
            const w = mountCard(profile({ person_alias_guid: viewer, is_self: true, campus_id: null }));

            expect(badgesIn(identity(w)).map(badge => badge.state)).toEqual(["busy"]);
            expect(line(w)).toBe(words);
        }
        finally {
            jest.useRealTimers();
        }
    });

    // The line beside the face already says the words, so the badge holds no tip that says them
    // again, and on her own card none in her own longer words.
    test.each([
        ["her own card, Busy", viewer, true],
        ["another person's card", anna, false]
    ])("resting on the badge of %s shows no tip", async (_case, alias, isSelf) => {
        jest.useFakeTimers({ now: new Date(2026, 10, 10, 12, 0) });
        if (isSelf) {
            status.mine.value = { busy_until: new Date(2026, 10, 10, 15, 0).toISOString(), appear_offline: false };
        }

        try {
            const w = mountCard(profile({ person_alias_guid: alias, is_self: isSelf, campus_id: null }));
            expect(badgesIn(identity(w))).toHaveLength(1);

            identity(w).querySelector("[data-testid='status-badge']")!.dispatchEvent(new MouseEvent("mouseenter"));
            jest.advanceTimersByTime(1000);
            await nextTick();

            expect(document.querySelectorAll("[role='tooltip']")).toHaveLength(0);
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("the words line is one line that never splits into columns: the words keep their width up to the line's, the campus gives way first with an ellipsis", () => {
        const sheet = join(shellFolder, "components/profileCard.partial.obs");
        const rule = (selector: RegExp): string => styleRules(sheet, selector).join(";");
        const w = mountCard(profile({ person_alias_guid: anna }));

        // the line never wraps, and holds what does not fit inside itself
        expect(rule(/^\.chat-pc-line$/)).toMatch(/white-space:\s*nowrap/);
        expect(rule(/^\.chat-pc-line$/)).toMatch(/overflow:\s*hidden/);
        expect(rule(/^\.chat-pc-line$/)).not.toMatch(/flex-wrap:\s*wrap/);
        // the words never shrink for the campus, and cut with an ellipsis only past the whole line
        expect(rule(/^\.chat-pc-status$/)).toMatch(/flex:\s*none/);
        expect(rule(/^\.chat-pc-status$/)).toMatch(/max-width:\s*100%/);
        expect(rule(/^\.chat-pc-status$/)).toMatch(/text-overflow:\s*ellipsis/);
        // the campus shrinks, its name cut with an ellipsis, its pin kept
        expect(rule(/^\.chat-pc-campus$/)).toMatch(/min-width:\s*0/);
        expect(rule(/^\.chat-pc-place$/)).toMatch(/text-overflow:\s*ellipsis/);
        expect(rule(/^\.chat-pc-place$/)).toMatch(/overflow:\s*hidden/);
        expect(w.get("[data-testid='profile-campus'] .chat-pc-place").text()).toBe("Downtown Campus");
    });

    test("rings its badge in the card's fill", () => {
        expect(setsBothRings(join(shellFolder, "components/profileCard.partial.obs"), /^\.chat-pc-id(\[|:|$)/)).toBe(true);
    });

    test.each(swaps)("swapped in place to another person, %s, draws the new person's face as state", async (_case, from, to) => {
        const w = mountCard(profile({ person_alias_guid: from }));
        const face = w.get("[data-testid='profile-identity'] .chat-av").element;

        await w.setProps({ person: profile({ person_alias_guid: to }) });
        await nextTick();

        expect(w.get("[data-testid='profile-identity'] .chat-av").element).not.toBe(face);
        expect(badgesIn(card(w)).filter(badge => badge.isMoving)).toEqual([]);
        expect(badgesIn(card(w))).toHaveLength(to === carl ? 0 : 1);
    });
});

/*
    A bot's card: what it is, not a way to reach it. Its face, its name with the Bot tag and the
    description Rock gives as plain text; no status, campus, Message or Details, and a More holding
    only Block, since a bot is never reported as a person (its posts are reported as messages).
*/
describe("a bot's card", () => {
    // A bot's one name is its last, as Rock keeps a bot's person; it has no first name.
    const chip = (overrides: Partial<PersonProfile> = {}): PersonProfile => profile({
        person_alias_guid: anna,
        nick_name: "",
        last_name: "Chip",
        campus_id: downtown.guid,
        details: null,
        can_message: false,
        is_bot: true,
        ...overrides
    });

    const description = "Rock Solid Church's helper: reminders, news and the weekly leader questions.";

    let unprovide: () => void;

    beforeEach(() => {
        unprovide = provideStatus(createStatusStore());
    });

    afterEach(() => {
        unprovide();
    });

    test("names the bot with the Bot tag beside its name, in the one pill recipe", () => {
        const w = mountCard(chip());

        expect(w.get("[data-testid='profile-name']").text()).toBe("Chip");
        const tag = w.get("[data-testid='profile-bot-tag']");
        expect(tag.text()).toBe("Bot");
        expect(tag.classes()).toEqual(expect.arrayContaining(["chat-badge", "is-tag"]));
        expect(tag.element.previousElementSibling?.getAttribute("data-testid")).toBe("profile-name");
    });

    test("draws the description Rock gives as plain text, never as markup", () => {
        const w = mountCard(chip(), { botDescription: `${description} <b>not bold</b>` });

        const about = w.get("[data-testid='profile-about']");
        expect(about.text()).toBe(`${description} <b>not bold</b>`);
        expect(about.find("b").exists()).toBe(false);
    });

    test("draws no description line while Rock has given none", () => {
        expect(mountCard(chip()).find("[data-testid='profile-about']").exists()).toBe(false);
    });

    test("draws no status, campus or status badge, whatever the store says", () => {
        const w = mountCard(chip());

        expect(w.find("[data-testid='profile-line']").exists()).toBe(false);
        expect(badgesIn(w.get("[data-testid='profile-identity']").element)).toEqual([]);
    });

    test("offers no Message or Details, and says nothing about direct messages", () => {
        const w = mountCard(chip());

        expect(actionIds(w)).toEqual(["profile-more"]);
        expect(w.find("[data-testid='profile-cannot-message']").exists()).toBe(false);
    });

    test("its More holds Block alone, and Unblock alone once blocked, never Report", async () => {
        const w = mountCard(chip());
        expect(await openMore(w)).toEqual(["block"]);
        document.querySelector<HTMLElement>("[data-key='block']")!.click();
        await settle();
        expect(w.emitted("block")).toHaveLength(1);
        w.unmount();
        document.body.innerHTML = "";

        expect(await openMore(mountCard(chip({ is_blocked: true })))).toEqual(["unblock"]);
    });

    test("a person's card is drawn as before: no tag and no description, even with one given", () => {
        const w = mountCard(profile(), { botDescription: description });

        expect(w.find("[data-testid='profile-bot-tag']").exists()).toBe(false);
        expect(w.find("[data-testid='profile-about']").exists()).toBe(false);
    });

    /*
        Someone who may edit the bot, as Rock answered with its Chat Bots page address, is offered
        Details, which opens the bot there, in a new tab as chat's other ways into Rock's pages
        open; everyone else sees the card as before.
    */
    const chipPage = "/communications/chat-bots?ChatBotId=Kx8pQ";

    /** Every control in the card's actions, links and buttons alike, by test id. */
    const controlIds = (w: VueWrapper): string[] =>
        w.findAll("[data-testid='profile-actions'] a, [data-testid='profile-actions'] button").map(control => control.attributes("data-testid") ?? "");

    test("offers someone who may edit the bot Details, opening it on the Chat Bots page in a new tab", () => {
        const w = mountCard(chip(), { botPageUrl: chipPage });

        expect(controlIds(w)).toEqual(["profile-bot-details", "profile-more"]);
        const details = w.get("[data-testid='profile-bot-details']");
        expect(details.element.tagName).toBe("A");
        expect(details.text()).toBe("Details");
        expect(details.attributes("href")).toBe(chipPage);
        expect(details.attributes("target")).toBe("_blank");
        expect(details.attributes("rel")).toBe("noopener noreferrer");
    });

    test("its Details looks and stands as a person's Details does: the same button, wide beside the square More", () => {
        const bots = mountCard(chip(), { botPageUrl: chipPage }).get("[data-testid='profile-bot-details']");
        const botClasses = bots.classes();
        const botHolder = bots.element.parentElement!.className;
        wrapper!.unmount();
        document.body.innerHTML = "";

        const persons = mountCard(profile()).get("[data-testid='profile-details-open']");

        expect(botClasses).toEqual(persons.classes());
        expect(botHolder).toBe(persons.element.parentElement!.className);
    });

    test("offers someone who may not edit the bot no Details, link or button", () => {
        const w = mountCard(chip());

        expect(controlIds(w)).toEqual(["profile-more"]);
    });

    // Blocking hides the bot's posts from the person; it takes nothing from the bot's editor.
    test("a blocked bot's card still offers its editor Details, beside the More that holds Unblock", async () => {
        const w = mountCard(chip({ is_blocked: true }), { botPageUrl: chipPage });

        expect(w.find("[data-testid='profile-blocked']").exists()).toBe(true);
        expect(controlIds(w)).toEqual(["profile-bot-details", "profile-more"]);
        expect(await openMore(w)).toEqual(["unblock"]);
    });

    test("a blocked bot's card names the bot it blocked, by its one name", () => {
        const w = mountCard(chip({ is_blocked: true }));

        expect(w.get("[data-testid='profile-blocked']").text()).toMatch(/^You blocked Chip\. /);
    });

    test("a person's card is drawn as before with a page given: its own Details, which opens their profile in the panel", async () => {
        const w = mountCard(profile(), { botPageUrl: chipPage });

        expect(controlIds(w)).toEqual(["profile-message", "profile-details-open", "profile-more"]);
        expect(w.find("[data-testid='profile-actions'] a").exists()).toBe(false);
        await w.get("[data-testid='profile-details-open']").trigger("click");
        expect(w.emitted("details")).toHaveLength(1);
    });
});

test("the points end the line under the name, with or without a campus", () => {
    const session = { provide: providedSession({ points: true }) };
    const campuses = [{ guid: "c0000001-0000-4000-8000-000000000000", name: "North", shortCode: null }];
    wrapper = mount(ProfileCard, { props: { person: profile({ chat_points: 28, campus_id: campuses[0].guid }), campuses }, global: session });
    expect(wrapper.get(".chat-pc-facts").text().replace(/\s+/g, " ")).toBe("North28 points");
    wrapper.unmount();
    wrapper = mount(ProfileCard, { props: { person: profile({ chat_points: 1284, campus_id: null }), campuses: [] }, global: session });
    expect(wrapper.get(".chat-pc-facts").text()).toBe("1,284 points");
});

test("one point uses the singular on a person's profile", () => {
    const person = profile({ chat_points: 1 });
    wrapper = mount(ProfileCard, { props: { person, campuses: [] }, global: { provide: providedSession({ points: true }) } });
    expect(wrapper.get(".chat-pc-points").text()).toBe("1 point");
});

test("the still point total includes zero only while enabled", () => {
    const person = profile({ chat_points: 0 });
    expect(mountCard(person).find(".chat-pc-points").exists()).toBe(false);
    wrapper?.unmount();
    wrapper = mount(ProfileCard, { props: { person, campuses: [] }, global: { provide: providedSession({ points: true, pointIconUrl: "/icon.png" }) } });
    expect(wrapper.get(".chat-pc-points img").attributes("src")).toBe("/icon.png");
    expect(wrapper.get(".chat-pc-points").text()).toBe("0 points");
    expect(wrapper.find(".is-rolling").exists()).toBe(false);
});
