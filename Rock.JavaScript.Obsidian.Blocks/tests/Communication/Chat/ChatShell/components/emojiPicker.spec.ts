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
// The emoji picker, mounted: a search, a tab per section under it, and one section drawn at a time, Recently used when there are any, the church's favorites first, then
// eight categories, with a foot naming the emoji in focus. Only what is on screen is in the page:
// one section's cells, at most ten rows for a search.
// From a message it reacts, the reader's own reactions marked; from the composer it inserts, a
// Unicode emoji as its glyph and an image emoji as its :code:. The grid is one tab stop moved by
// the arrows, the tabs a tablist, and typing on the grid goes to the search.
//
// The component these tests are written to, components/emojiPicker.partial.obs:
//
//   props: {
//       mode: "react" | "insert",          what a choice does
//       source: {
//           favorites: [{ code, label, emoji, image_url }],      the bootstrap's 24, in order
//           catalog: [{ code, emoji, image_url, label, category, keywords }] | null,   null while it loads
//           recents: string[],                                   codes, newest first
//           churchName: string
//       },
//       mine: string[],                    the codes the reader reacted with; marked in react mode only
//       anchor: HTMLElement | null         what it is placed beside and gives focus back to
//       placing: PopoverOptions            where it stands, for a host with its own rules, as the message bar
//   }
//   emits: react(code), insert(text, code), close()
//
// A category's id is the catalog's category: smileys, people, symbols, nature, food, activities,
// travel, objects. The picker is drawn while mounted, role="dialog", "Add emoji" inserting and
// "Add reaction" reacting. Its search is the input "Search emoji"; the tabs role="tablist"
// "Emoji categories", one role="tab" per section named as it is, above the grid; the grid
// role="grid", its one section a role="rowgroup" named for its heading, rows of eight role="row",
// each emoji a role="gridcell" button with data-code. The live line is said through the announcer,
// the empty line data-testid="emoji-empty", a search cut short data-testid="emoji-more", the foot
// data-testid="emoji-preview".
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import EmojiPicker from "../../../../../src/Communication/Chat/ChatShell/components/emojiPicker.partial.obs";
import { providedSession } from "../sessionShapes";

// #region Fixtures

type Emoji = { code: string, emoji: string | null, image_url: string | null, label: string, category: string, keywords: string[] };

function emoji(code: string, glyph: string, label: string, category: string, keywords: string[] = []): Emoji {
    return { code, emoji: glyph, image_url: null, label, category, keywords };
}

/** The design's 24 favorites, in its order. */
const favoriteRows: Array<[string, string, string, string[]]> = [
    ["thumbsup", "👍", "thumbs up", ["like", "yes", "agree"]],
    ["heart", "❤️", "red heart", ["love"]],
    ["joy", "😂", "face with tears of joy", ["laugh"]],
    ["open_mouth", "😮", "face with open mouth", ["wow"]],
    ["cry", "😢", "crying face", ["sad"]],
    ["pray", "🙏", "folded hands", ["pray", "prayer", "please", "thanks", "amen"]],
    ["tada", "🎉", "party popper", ["celebrate"]],
    ["raised_hands", "🙌", "raising hands", ["praise"]],
    ["clap", "👏", "clapping hands", ["applause"]],
    ["blush", "😊", "smiling face with smiling eyes", ["smile"]],
    ["smiling_face_with_3_hearts", "🥰", "smiling face with hearts", ["adore"]],
    ["hugging", "🤗", "hugging face", ["hug"]],
    ["innocent", "😇", "smiling face with halo", ["angel"]],
    ["sparkles", "✨", "sparkles", ["shine"]],
    ["fire", "🔥", "fire", ["lit"]],
    ["100", "💯", "hundred points", ["perfect"]],
    ["white_check_mark", "✅", "check mark button", ["done"]],
    ["muscle", "💪", "flexed biceps", ["strong"]],
    ["notes", "🎶", "musical notes", ["music", "worship"]],
    ["book", "📖", "open book", ["bible", "scripture"]],
    ["church", "⛪", "church", ["worship", "sunday"]],
    ["dove", "🕊️", "dove", ["peace"]],
    ["coffee", "☕", "hot beverage", ["tea", "fellowship"]],
    ["thinking", "🤔", "thinking face", ["hmm"]]
];

const favorites = favoriteRows.map(([code, glyph, label]) => ({ code, label, emoji: glyph, image_url: null }));

/**
 * A small catalog, in picker order: Smileys two rows (8 and 2), People one short row of three,
 * Hearts and symbols with the red heart again and an orange one, then one or two of each other
 * category. The favorites are in it too, as the server's catalog holds every offered emoji, and
 * their keywords come from it.
 */
const smileys = [
    emoji("grinning", "😀", "grinning face", "smileys", ["happy"]),
    emoji("smiley", "😃", "grinning face with big eyes", "smileys"),
    emoji("smile", "😄", "grinning face with smiling eyes", "smileys"),
    emoji("grin", "😁", "beaming face", "smileys"),
    emoji("laughing", "😆", "grinning squinting face", "smileys"),
    emoji("sweat_smile", "😅", "grinning face with sweat", "smileys"),
    emoji("rofl", "🤣", "rolling on the floor laughing", "smileys"),
    emoji("slight_smile", "🙂", "slightly smiling face", "smileys"),
    emoji("upside_down", "🙃", "upside down face", "smileys"),
    emoji("wink", "😉", "winking face", "smileys")
];
const people = [
    emoji("wave", "👋", "waving hand", "people"),
    emoji("ok_hand", "👌", "ok hand", "people"),
    emoji("v", "✌️", "victory hand", "people")
];
const symbols = [
    emoji("heart", "❤️", "red heart", "symbols", ["love"]),
    emoji("orange_heart", "🧡", "orange heart", "symbols", ["love"])
];
const rest = [
    emoji("sunflower", "🌻", "sunflower", "nature"),
    emoji("apple", "🍎", "red apple", "food"),
    emoji("balloon", "🎈", "balloon", "activities"),
    emoji("airplane", "✈️", "airplane", "travel"),
    emoji("bulb", "💡", "light bulb", "objects"),
    { code: "cedar_hill", emoji: null, image_url: "https://cdn.example.org/cedar.png", label: "cedar hill", category: "objects", keywords: ["church"] }
];
/** The favorites other than the red heart, kept last under Objects so the sections above keep the rows the keyboard cells count on. */
const favoritesInCatalog = favoriteRows
    .filter(([code]) => code !== "heart")
    .map(([code, glyph, label, keywords]) => emoji(code, glyph, label, "objects", keywords));

const catalog: Emoji[] = [...smileys, ...people, ...symbols, ...rest, ...favoritesInCatalog];

const categoryLabels = ["Smileys", "People and gestures", "Hearts and symbols", "Nature", "Food and drink", "Activities and celebrations", "Travel and places", "Objects"];

/** A catalog the size the church offers, 439 emoji, its largest category 77, every one named "sample face". */
const fullSizes: Array<[string, number]> = [["smileys", 77], ["people", 70], ["symbols", 50], ["nature", 60], ["food", 50], ["activities", 40], ["travel", 50], ["objects", 42]];
const fullCatalog: Emoji[] = fullSizes.flatMap(([category, size]) => Array.from({ length: size }, (_, i) => emoji(`${category}_${i}`, "😀", `sample face ${category} ${i}`, category)));

// #endregion Fixtures

// #region Helpers

let wrapper: VueWrapper | null = null;
let anchor: HTMLButtonElement;

type PickerProps = { mode?: "react" | "insert", recents?: string[], catalog?: Emoji[] | null, mine?: string[], isPhone?: boolean };

async function settle(): Promise<void> {
    for (let i = 0; i < 3; i++) {
        await Promise.resolve();
        await nextTick();
    }
}

async function open(props: PickerProps = {}): Promise<VueWrapper> {
    anchor = document.createElement("button");
    anchor.textContent = "Add reaction";
    document.body.append(anchor);
    anchor.focus();

    wrapper = mount(EmojiPicker, {
        props: {
            mode: props.mode ?? "react",
            source: { favorites, catalog: props.catalog === undefined ? catalog : props.catalog, recents: props.recents ?? [], churchName: "Cedar Hill" },
            mine: props.mine ?? [],
            anchor
        },
        attachTo: document.body,
        global: { provide: providedSession({ isPhone: props.isPhone ?? false }) }
    });
    await settle();
    return wrapper;
}

function search(): HTMLInputElement {
    const input = document.querySelector<HTMLInputElement>("input[aria-label='Search emoji']");
    if (!input) {
        throw new Error("No search");
    }
    return input;
}

async function typeSearch(text: string): Promise<void> {
    const input = search();
    input.value = text;
    input.dispatchEvent(new Event("input", { bubbles: true }));
    await settle();
}

function isShown(element: Element): boolean {
    return !element.closest("[hidden]");
}

function sectionLabels(): string[] {
    return Array.from(document.querySelectorAll("[role='grid'] [role='rowgroup']")).filter(isShown).map(s => s.getAttribute("aria-label") ?? "");
}

function section(label: string): Element {
    const found = Array.from(document.querySelectorAll("[role='grid'] [role='rowgroup']")).find(s => s.getAttribute("aria-label") === label);
    if (!found) {
        throw new Error(`No section ${label}`);
    }
    return found;
}

function cellsOf(container: ParentNode): HTMLElement[] {
    return Array.from(container.querySelectorAll<HTMLElement>("[role='gridcell']")).filter(isShown);
}

function cells(): HTMLElement[] {
    return cellsOf(document.querySelector("[role='grid']") as Element);
}

/** Every emoji button in the page, which is what the browser has to lay out and paint. */
function drawnGlyphs(): number {
    return document.querySelectorAll(".chat-picker button[data-code]").length;
}

function codesOf(list: HTMLElement[]): string[] {
    return list.map(c => c.getAttribute("data-code") ?? "");
}

/** A section's cell by its row and column, rows of eight. */
function cellAt(label: string, row: number, column: number): HTMLElement {
    const rows = Array.from(section(label).querySelectorAll("[role='row']"));
    const cell = cellsOf(rows[row])[column];
    if (!cell) {
        throw new Error(`No cell ${label} ${row} ${column}`);
    }
    return cell;
}

async function press(target: HTMLElement, key: string, extra: KeyboardEventInit = {}): Promise<KeyboardEvent> {
    const event = new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true, ...extra });
    target.dispatchEvent(event);
    await settle();
    return event;
}

function tabs(): HTMLElement[] {
    return Array.from(document.querySelectorAll<HTMLElement>("[role='tablist'] [role='tab']"));
}

function tab(label: string): HTMLElement {
    const found = tabs().find(t => t.getAttribute("aria-label") === label);
    if (!found) {
        throw new Error(`No tab ${label}`);
    }
    return found;
}

async function showSection(label: string): Promise<void> {
    tab(label).click();
    await settle();
}

function selectedTab(): string | null {
    return tabs().find(t => t.getAttribute("aria-selected") === "true")?.getAttribute("aria-label") ?? null;
}

beforeAll(() => {
    // jsdom has no ResizeObserver, and floating placement keeps the popover beside its anchor with one.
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
    document.body.replaceChildren();
    jest.useRealTimers();
});

// #endregion Helpers

describe("reacting", () => {
    test("opens on the church's favorites, its eight quick reactions first, the search focused, and says it is Add reaction", async () => {
        await open({ recents: ["fire"] });

        expect(document.querySelector("[role='dialog']")?.getAttribute("aria-label")).toBe("Add reaction");
        expect(sectionLabels()).toEqual(["Cedar Hill favorites"]);
        expect(codesOf(cells()).slice(0, 8)).toEqual(favorites.slice(0, 8).map(f => f.code));
        expect(document.querySelector("[role='toolbar']")).toBeNull();
        expect(document.activeElement).toBe(search());
    });

    // The reaction redraws its message's chips, which can take away the chip that opened the
    // picker, so where focus goes is read once that is drawn.
    test("a choice asks to react with its code, then closes, focus where its host says once the reaction is drawn", async () => {
        const kept = document.createElement("button");
        anchor = document.createElement("button");
        document.body.append(anchor);
        wrapper = mount(EmojiPicker, {
            props: {
                mode: "react",
                source: { favorites, catalog, recents: [], churchName: "Cedar Hill" },
                anchor,
                placing: { returnTo: () => kept.isConnected ? kept : anchor },
                onReact: () => void nextTick(() => document.body.append(kept))
            },
            attachTo: document.body,
            global: { provide: providedSession({ isPhone: false }) }
        });
        await settle();

        cellAt("Cedar Hill favorites", 0, 5).click();
        await settle();

        expect(wrapper.emitted("react")).toEqual([["pray"]]);
        expect(wrapper.emitted("close")).toHaveLength(1);
        expect(document.activeElement).toBe(kept);
    });
});

describe("the full picker's sections", () => {
    test("opens on the church's favorites alone, the 24 in order, three rows of eight", async () => {
        await open();

        expect(sectionLabels()).toEqual(["Cedar Hill favorites"]);
        expect(codesOf(cellsOf(section("Cedar Hill favorites")))).toEqual(favorites.map(f => f.code));
        expect(section("Cedar Hill favorites").querySelectorAll("[role='row']")).toHaveLength(3);
    });

    test("draws one section at a time, never the whole catalog: 24 cells on open, a category's own on its tab", async () => {
        await open({ catalog: fullCatalog });
        expect(drawnGlyphs()).toBe(24);

        for (const [index, [, size]] of fullSizes.entries()) {
            await showSection(categoryLabels[index]);
            expect(sectionLabels()).toEqual([categoryLabels[index]]);
            expect(drawnGlyphs()).toBe(size);
        }
    });

    test("a category holds the catalog's emoji of that category, in the catalog's order", async () => {
        await open();

        await showSection("Smileys");
        expect(codesOf(cells())).toEqual(smileys.map(e => e.code));

        await showSection("Hearts and symbols");
        expect(codesOf(cells())).toEqual(["heart", "orange_heart"]);
    });

    test("Recently used is drawn newest first on its tab, which comes first", async () => {
        await open({ recents: ["fire", "grinning"] });

        await showSection("Recently used");

        expect(sectionLabels()).toEqual(["Recently used"]);
        expect(codesOf(cells())).toEqual(["fire", "grinning"]);
    });

    test("while the catalog loads, the favorites are drawn at once and a category holds its place until it comes", async () => {
        const w = await open({ catalog: null });
        expect(cellsOf(section("Cedar Hill favorites"))).toHaveLength(24);

        await showSection("Nature");
        expect(cells()).toHaveLength(0);
        expect(document.querySelector("[role='grid']")?.getAttribute("aria-busy")).toBe("true");

        await w.setProps({ source: { favorites, catalog, recents: [], churchName: "Cedar Hill" } });
        await settle();
        expect(sectionLabels()).toEqual(["Nature"]);
        expect(codesOf(cells())).toEqual(["sunflower"]);
    });

    test("its grid is a grid, its search focused on open", async () => {
        await open();

        expect(document.querySelector("[role='grid']")).not.toBeNull();
        expect(document.activeElement).toBe(search());
    });
});

describe("the search", () => {
    // Typing swaps the category tabs for the results' count in the same strip, which stays drawn at
    // its height, so neither the search field above it nor the grid under it moves.
    test("swaps the tabs for the results' count in their own strip, which stays drawn", async () => {
        await open();
        const tablist = document.querySelector("[role='tablist']") as HTMLElement;
        const strip = tablist.parentElement as HTMLElement;
        const results = (): string | null => strip.querySelector("[data-testid='emoji-results']")?.textContent?.trim() ?? null;
        expect(strip.classList.contains("chat-picker")).toBe(false);

        await typeSearch("heart");
        expect([isShown(strip), isShown(tablist), results()]).toEqual([true, false, "3 results"]);

        await typeSearch("zzzq");
        expect([isShown(strip), results()]).toEqual([true, "Search results"]);

        await typeSearch("");
        expect([isShown(strip), isShown(tablist), results()]).toEqual([true, true, null]);
    });

    test("matches names across every section, each glyph once though it sits in two, and says how many", async () => {
        await open();

        await typeSearch("heart");

        expect(codesOf(cells())).toEqual(["heart", "smiling_face_with_3_hearts", "orange_heart"]);
        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent?.trim()).toBe("3 results");
    });

    test("matches keywords", async () => {
        await open();

        await typeSearch("pray");

        expect(codesOf(cells())).toEqual(["pray"]);
        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent?.trim()).toBe("1 result");
    });

    test("Enter takes the first result", async () => {
        const w = await open();
        await typeSearch("pray");

        await press(search(), "Enter");

        expect(w.emitted("react")).toEqual([["pray"]]);
    });

    test("with no match says so, in the grid and on the live line, and Enter takes nothing", async () => {
        const w = await open();

        await typeSearch("zzz");

        expect(cells()).toHaveLength(0);
        expect(document.querySelector("[data-testid='emoji-empty']")?.textContent?.trim()).toMatch(/^No emoji match ["“]zzz["”]$/);
        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent?.trim()).toBe("No emoji match");

        await press(search(), "Enter");
        expect(w.emitted("react")).toBeUndefined();
    });

    test("draws at most ten rows, counts every match, and asks for more letters past them", async () => {
        await open({ catalog: fullCatalog });

        await typeSearch("sample");

        expect(drawnGlyphs()).toBe(80);
        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent?.trim()).toBe("439 results");
        expect(document.querySelector("[data-testid='emoji-more']")?.textContent?.trim()).toBe("Showing the first 80. Keep typing to narrow it down.");

        await typeSearch("sample face travel 4");
        expect(document.querySelector("[data-testid='emoji-more']")).toBeNull();
    });

    test("hides the tabs while searching, and once cleared draws the chosen tab's section again", async () => {
        await open();
        await showSection("Nature");

        await typeSearch("heart");
        expect(tabs().filter(isShown)).toHaveLength(0);

        await typeSearch("");
        expect(tabs().filter(isShown).length).toBeGreaterThan(0);
        expect(sectionLabels()).toEqual(["Nature"]);
        expect(selectedTab()).toBe("Nature");
    });
});

describe("the grid's keyboard", () => {
    test("is one tab stop", async () => {
        await open();

        expect(cells().filter(c => c.getAttribute("tabindex") === "0")).toHaveLength(1);
    });

    test("Down from the search enters the grid", async () => {
        await open();

        await press(search(), "ArrowDown");
        expect(document.activeElement).toBe(cellAt("Cedar Hill favorites", 0, 0));
    });

    test("Right and Left run in reading order from one row into the next and back", async () => {
        await open();
        const endOfRow = cellAt("Cedar Hill favorites", 0, 7);
        endOfRow.focus();

        await press(endOfRow, "ArrowRight");
        expect(document.activeElement).toBe(cellAt("Cedar Hill favorites", 1, 0));

        await press(document.activeElement as HTMLElement, "ArrowLeft");
        expect(document.activeElement).toBe(endOfRow);
    });

    test("Down keeps the column, and lands on a short row's last cell", async () => {
        await open();
        await showSection("Smileys");
        const start = cellAt("Smileys", 0, 5);
        start.focus();

        await press(start, "ArrowDown");
        expect(document.activeElement).toBe(cellAt("Smileys", 1, 1));
    });

    test("Up moves a row, and from the top row returns to the search", async () => {
        await open();
        const start = cellAt("Cedar Hill favorites", 1, 2);
        start.focus();

        await press(start, "ArrowUp");
        expect(document.activeElement).toBe(cellAt("Cedar Hill favorites", 0, 2));

        await press(document.activeElement as HTMLElement, "ArrowUp");
        expect(document.activeElement).toBe(search());
    });

    test("Home and End go to the section's first and last emoji", async () => {
        await open();
        const middle = cellAt("Cedar Hill favorites", 1, 3);
        middle.focus();

        await press(middle, "End");
        expect(document.activeElement).toBe(cellAt("Cedar Hill favorites", 2, 7));

        await press(document.activeElement as HTMLElement, "Home");
        expect(document.activeElement).toBe(cellAt("Cedar Hill favorites", 0, 0));
    });

    test("Page Down and Page Up draw the next and the previous section, focus on its first emoji", async () => {
        await open();
        const start = cellAt("Cedar Hill favorites", 1, 4);
        start.focus();

        await press(start, "PageDown");
        expect(sectionLabels()).toEqual(["Smileys"]);
        expect(selectedTab()).toBe("Smileys");
        expect(document.activeElement).toBe(cellAt("Smileys", 0, 0));

        await press(document.activeElement as HTMLElement, "PageDown");
        expect(document.activeElement).toBe(cellAt("People and gestures", 0, 0));

        await press(document.activeElement as HTMLElement, "PageUp");
        expect(document.activeElement).toBe(cellAt("Smileys", 0, 0));
    });

    test("the arrows carry the one tab stop with them", async () => {
        await open();
        const start = cellAt("Cedar Hill favorites", 0, 0);
        start.focus();

        await press(start, "ArrowRight");

        const stops = cells().filter(c => c.getAttribute("tabindex") === "0");
        expect(stops).toEqual([cellAt("Cedar Hill favorites", 0, 1)]);
    });

    test("typing a letter on the grid goes to the search", async () => {
        await open();
        const start = cellAt("Cedar Hill favorites", 0, 2);
        start.focus();

        await press(start, "p");

        expect(document.activeElement).toBe(search());
    });
});

describe("the tabs", () => {
    test("are a tablist above the grid, one per section, the favorites selected at first", async () => {
        await open({ recents: ["fire"] });

        const tablist = document.querySelector("[role='tablist']") as Element;
        expect(tablist.getAttribute("aria-label")).toBe("Emoji categories");
        expect(tablist.compareDocumentPosition(document.querySelector("[role='grid']") as Element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(tabs().map(t => t.getAttribute("aria-label"))).toEqual(["Recently used", "Cedar Hill favorites", ...categoryLabels]);
        expect(tabs().map(t => t.getAttribute("aria-selected"))).toEqual(["false", "true", ...categoryLabels.map(() => "false")]);
    });

    test("a tab chosen is selected, draws its section in place of the one before, and starts it at its top", async () => {
        await open();
        const body = document.querySelector<HTMLElement>("[role='grid']") as HTMLElement;
        body.scrollTop = 60;

        await showSection("Nature");

        expect(tabs().filter(t => t.getAttribute("aria-selected") === "true")).toEqual([tab("Nature")]);
        expect(sectionLabels()).toEqual(["Nature"]);
        expect(body.scrollTop).toBe(0);
    });

    // Drawn as emoji in grey they read as switched off, and in dark all but vanished.
    test("each is a line icon from the chat's own set, no emoji", async () => {
        await open();
        expect(tabs().length).toBeGreaterThanOrEqual(9);
        for (const each of tabs()) {
            expect(each.querySelector("svg.chat-ic")?.children.length).toBeGreaterThan(0);
            expect(each.textContent?.trim()).toBe("");
        }
    });

    test("Right, Left, Home and End move between the tabs", async () => {
        await open();
        const all = tabs();
        all[0].focus();

        await press(all[0], "ArrowRight");
        expect(document.activeElement).toBe(all[1]);

        await press(all[1], "ArrowLeft");
        expect(document.activeElement).toBe(all[0]);

        await press(all[0], "End");
        expect(document.activeElement).toBe(all[all.length - 1]);

        await press(all[all.length - 1], "Home");
        expect(document.activeElement).toBe(all[0]);
    });
});

// Every control names itself in a tip, never the browser's title, which shows late and unstyled.
describe("its names", () => {
    test("the tabs carry tips and no title", async () => {
        await open();
        expect(tabs().filter(t => t.hasAttribute("title"))).toHaveLength(0);
        tabs()[0].dispatchEvent(new MouseEvent("mouseenter"));
        await new Promise(resolve => setTimeout(resolve, 600));
        await settle();
        expect(Array.from(document.querySelectorAll("[role='tooltip']")).map(tip => (tip.textContent ?? "").trim())).toContain("Cedar Hill favorites");
    });

});

// Inserting, it is placed over the composer's emoji button; reacting, the message bar says where
// (actionBar.spec, "the picker").
describe("where it is placed", () => {
    /** Opens the composer's picker beside an anchor at a given box, in a window 1000 by 800. */
    async function openAt(box: { left: number, top: number, width: number, height: number }): Promise<HTMLElement> {
        Object.defineProperty(document.documentElement, "clientWidth", { configurable: true, value: 1000 });
        Object.defineProperty(document.documentElement, "clientHeight", { configurable: true, value: 800 });
        const row = document.createElement("div");
        anchor = document.createElement("button");
        anchor.getBoundingClientRect = () => ({ ...box, x: box.left, y: box.top, right: box.left + box.width, bottom: box.top + box.height, toJSON: () => box }) as DOMRect;
        row.append(anchor);
        document.body.append(row);

        const sized = jest.spyOn(HTMLElement.prototype, "offsetWidth", "get").mockImplementation(function (this: HTMLElement) {
            return this.classList.contains("chat-popover") ? 328 : 0;
        });
        const tall = jest.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (this: HTMLElement) {
            return this.classList.contains("chat-popover") ? 380 : 0;
        });

        wrapper = mount(EmojiPicker, {
            props: { mode: "insert", source: { favorites, catalog, recents: [], churchName: "Cedar Hill" }, anchor },
            attachTo: document.body
        });
        await settle();
        await new Promise(resolve => setTimeout(resolve, 0));
        await settle();
        sized.mockRestore();
        tall.mockRestore();

        return document.querySelector<HTMLElement>(".chat-popover") as HTMLElement;
    }

    test("starts at its anchor, and with no room there keeps that alignment and shifts inside the window", async () => {
        const picker = await openAt({ left: 900, top: 500, width: 28, height: 28 });

        expect(picker.style.left).toBe(`${1000 - 328 - 8}px`);
        expect(picker.style.top).toBe(`${500 - 8 - 380}px`);
    });

    test("with room, starts at the anchor's left edge", async () => {
        const picker = await openAt({ left: 300, top: 500, width: 28, height: 28 });

        expect(picker.style.left).toBe("300px");
    });
});

// On a phone every picker is a bottom sheet over a scrim, the sheet itself the dialog, as the GIF
// picker is, at the picker's height, its grid scrolling inside it. Beside its anchor on a wider screen it stays a popover.
describe("on a phone", () => {
    function sheet(): HTMLElement | null {
        return document.querySelector<HTMLElement>("[data-testid='sheet']");
    }

    test.each([["insert", "Add emoji"], ["react", "Add reaction"]] as const)("to %s it is a sheet of the picker's height, and the dialog is the sheet", async (mode, name) => {
        await open({ mode, isPhone: true });

        expect(sheet()).not.toBeNull();
        expect(search().closest("[data-testid='sheet']")).toBe(sheet());
        expect(sheet()?.classList.contains("is-picker")).toBe(true);
        expect(sheet()?.getAttribute("aria-label")).toBe(name);
        expect(document.querySelectorAll("[role='dialog']")).toHaveLength(1);
        expect(document.querySelector(".chat-popover")).toBeNull();
    });

    // Focus in the search raises the phone's keyboard over the emoji; watched as it opens, since
    // even a passing focus raises it.
    test("on a touch screen the sheet takes focus as it opens and the search never does", async () => {
        const matchMedia = window.matchMedia;
        window.matchMedia = ((query: string) => ({ media: query, matches: query === "(hover: none)" })) as unknown as typeof window.matchMedia;
        const focused: Element[] = [];
        const onFocusIn = (event: FocusEvent): number => focused.push(event.target as Element);
        document.addEventListener("focusin", onFocusIn);
        try {
            await open({ mode: "react", isPhone: true });

            expect(focused).not.toContain(search());
            expect(document.activeElement).not.toBe(anchor);
            expect(sheet()?.contains(document.activeElement)).toBe(true);
        }
        finally {
            document.removeEventListener("focusin", onFocusIn);
            window.matchMedia = matchMedia;
        }
    });

    test("beside its anchor on a wider screen it stays a popover", async () => {
        await open({ mode: "insert" });

        expect(sheet()).toBeNull();
        expect(search().closest(".chat-popover")).not.toBeNull();
    });
});

describe("closing", () => {
    test("closes once what opened it leaves the page, as when its row or drawer goes", async () => {
        const w = await open({ mode: "insert" });

        anchor.remove();
        await settle();

        expect(w.emitted("close")).toHaveLength(1);
    });

    // The host removes the picker on the word, so the word goes at once and the shared surface
    // plays its own way out on the page, past the picker's removal.
    test("says it closed at once, and plays its way out on the page as its host removes it", async () => {
        // in the chat's root, where the surface is drawn apart from the host that removes it
        const root = document.createElement("div");
        root.className = "chat-shell";
        anchor = document.createElement("button");
        root.append(anchor);
        document.body.append(root);
        anchor.focus();
        const w = mount(EmojiPicker, {
            props: { mode: "insert", source: { favorites, catalog, recents: [], churchName: "Cedar Hill" }, anchor },
            attachTo: document.body,
            global: { stubs: { transition: false } }
        });
        wrapper = w;
        await settle();

        await press(search(), "Escape");
        expect(w.emitted("close")).toHaveLength(1);

        w.unmount();
        wrapper = null;
        expect(document.querySelector(".chat-popover")?.classList.contains("is-leaving")).toBe(true);
    });

    test("never waits on a way out to say it closed, so a hidden tab that plays none still closes", async () => {
        // jsdom plays no animations; this one never finishes, as in a tab the browser has hidden.
        const prototype = HTMLElement.prototype as unknown as { getAnimations?: () => unknown[] };
        prototype.getAnimations = () => [{ finished: new Promise(() => undefined) }];
        try {
            const w = await open({ mode: "insert" });

            await press(search(), "Escape");

            expect(w.emitted("close")).toHaveLength(1);
        }
        finally {
            delete prototype.getAnimations;
        }
    });
});

describe("choosing in react mode", () => {
    test("asks to react with the emoji's code", async () => {
        const w = await open();
        await showSection("Smileys");

        cellAt("Smileys", 0, 0).click();
        await settle();

        expect(w.emitted("react")).toEqual([["grinning"]]);
    });

    test("marks the reader's own reactions, in the cell's name and the foot", async () => {
        await open({ mine: ["pray"] });

        const pray = cellAt("Cedar Hill favorites", 0, 5);
        expect(pray.getAttribute("aria-pressed")).toBe("true");
        expect(pray.getAttribute("aria-label")).toBe("Folded hands, you reacted");
        expect(cellAt("Cedar Hill favorites", 0, 0).getAttribute("aria-pressed")).not.toBe("true");

        pray.focus();
        pray.dispatchEvent(new FocusEvent("focusin", { bubbles: true }));
        await settle();

        const foot = document.querySelector("[data-testid='emoji-preview']")?.textContent ?? "";
        expect(foot).toContain("Folded hands");
        expect(foot).toContain("(yours)");
        expect(foot).toContain(":pray:");
    });
});

describe("the preview in the foot", () => {
    const foot = (): string => document.querySelector("[data-testid='emoji-preview']")?.textContent ?? "";

    test("goes back to its hint as the pointer leaves the emoji, so one the picker opened under does not stay named", async () => {
        await open({ mode: "insert" });

        cellAt("Cedar Hill favorites", 0, 5).dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
        await settle();
        expect(foot()).toContain("Folded hands");

        document.querySelector("[role='grid']")?.dispatchEvent(new MouseEvent("mouseleave"));
        await settle();
        expect(foot()).toContain("Pick an emoji");
    });

    test("goes back to the first result while searching, which Enter would take", async () => {
        await open({ mode: "insert" });
        await typeSearch("hands");
        const first = foot();

        cells()[1].dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
        await settle();
        expect(foot()).not.toBe(first);

        document.querySelector("[role='grid']")?.dispatchEvent(new MouseEvent("mouseleave"));
        await settle();
        expect(foot()).toBe(first);
    });

    test("goes back to the emoji the keyboard is on", async () => {
        await open({ mode: "insert" });
        cellAt("Cedar Hill favorites", 0, 0).focus();
        await settle();
        const held = foot();

        cellAt("Cedar Hill favorites", 0, 5).dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
        document.querySelector("[role='grid']")?.dispatchEvent(new MouseEvent("mouseleave"));
        await settle();
        expect(foot()).toBe(held);
    });
});

describe("choosing in insert mode", () => {
    test("asks to insert a Unicode emoji as its glyph", async () => {
        const w = await open({ mode: "insert" });

        cellAt("Cedar Hill favorites", 0, 5).click();
        await settle();

        expect(w.emitted("insert")).toEqual([["🙏", "pray"]]);
        expect(w.emitted("react")).toBeUndefined();
        expect(w.emitted("close")).toHaveLength(1);
    });

    test("asks to insert an image emoji as its code, which the message draws", async () => {
        const w = await open({ mode: "insert" });

        await showSection("Objects");
        const custom = cellsOf(section("Objects")).find(c => c.getAttribute("data-code") === "cedar_hill") as HTMLElement;
        custom.click();
        await settle();

        expect(w.emitted("insert")).toEqual([[":cedar_hill:", "cedar_hill"]]);
    });

    test("marks nothing as the reader's", async () => {
        await open({ mode: "insert", mine: ["pray"] });

        expect(cells().filter(c => c.getAttribute("aria-pressed") === "true")).toHaveLength(0);
    });
});
