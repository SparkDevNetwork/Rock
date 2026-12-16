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
// The people picker New message and Add people share: chips over a search field, and the search's
// answer listed under it. Its owner keeps the people chosen and the name typed and runs the search;
// the picker draws them and owns the keys. Over the page, the list opens only while a name is typed
// in the focused field and Escape closes it first; inline, it is always there, saying what to type
// and when the cap is reached. Someone the search marks as in the room is dimmed with the reason,
// listed last, and can be neither picked nor reached with the arrows. Enter with a name only ever
// picks, waiting for an answer still out; Enter on an empty field is the owner's next step.
/* eslint-disable @typescript-eslint/naming-convention */
import { join } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import PeoplePicker from "../../../../../src/Communication/Chat/ChatShell/ui/peoplePicker.partial.obs";
import Field from "../../../../../src/Communication/Chat/ChatShell/ui/field.partial.obs";
import { PersonRow, RoomPick } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { providedSession } from "../sessionShapes";
import { anna as statusAnna, badgesIn, ben as statusBen, carl as statusCarl, createStatusStore, provideStatus, fillsAndRings, setsBothRings, shellFolder, StatusStore, styleRules } from "../statusStore";

/** One person as chat_search_people answers them, exactly its keys. */
function person(n: number, nickName: string, lastName: string, inRoom?: boolean): PersonRow {
    return { person_alias_guid: `a00000${10 + n}-0000-4000-8000-000000000000`, nick_name: nickName, last_name: lastName, avatar_url: null, campus_id: null, ...(inRoom === undefined ? {} : { in_room: inRoom }) };
}

/** The picker's own file, which holds its whole look. */
const pickerFile = join(shellFolder, "ui/peoplePicker.partial.obs");

const aaron = person(1, "Aaron", "Park", false);
const anna = person(2, "Anna", "Reyes", true);
const andre = person(3, "Andre", "Lin", false);

let wrapper: VueWrapper | null = null;

function draw(props: Record<string, unknown> = {}): VueWrapper {
    wrapper = mount(PeoplePicker, {
        props: {
            chosen: [],
            query: "",
            results: null,
            max: 8,
            label: "Add",
            prefix: "pp",
            inputTestId: "pp-input",
            listTestId: "pp-list",
            ...props
        },
        attachTo: document.body
    });
    return wrapper;
}

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
});

function input(w: VueWrapper): HTMLInputElement {
    return w.get("[data-testid='pp-input']").element as HTMLInputElement;
}

async function press(w: VueWrapper, key: string): Promise<KeyboardEvent> {
    const event = new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true });
    input(w).dispatchEvent(event);
    await nextTick();
    return event;
}

/** The owner's answer for a name, as it hands it down. */
async function answer(w: VueWrapper, query: string, results: PersonRow[]): Promise<void> {
    await w.setProps({ query, results, isSearching: false });
}

function optionNames(w: VueWrapper): string[] {
    return w.findAll("[data-testid='pp-option'] b").map(b => b.text());
}

describe("over the page", () => {
    test("the list opens only while a name is typed in the focused field", async () => {
        const w = draw({ query: "a", results: [aaron] });
        expect(w.find("[data-testid='pp-list']").exists()).toBe(false);

        input(w).focus();
        await w.get("[data-testid='pp-input']").trigger("focus");
        expect(w.find("[data-testid='pp-list']").exists()).toBe(true);
        expect(input(w).getAttribute("aria-expanded")).toBe("true");

        await w.setProps({ query: "" });
        expect(w.find("[data-testid='pp-list']").exists()).toBe(false);
    });

    test("Escape closes the open list first, stopped there; the next is the owner's", async () => {
        const w = draw({ query: "a", results: [aaron] });
        input(w).focus();
        await w.get("[data-testid='pp-input']").trigger("focus");

        const first = await press(w, "Escape");
        expect(first.defaultPrevented).toBe(true);
        expect(w.find("[data-testid='pp-list']").exists()).toBe(false);
        expect(w.emitted("escape")).toBeUndefined();

        await press(w, "Escape");
        expect(w.emitted("escape")).toHaveLength(1);
    });

    test("marks the part of each name the text matched, when asked", async () => {
        const w = draw({ isMatchMarked: true });
        input(w).focus();
        await w.get("[data-testid='pp-input']").trigger("focus");
        await answer(w, "par", [aaron]);

        expect(w.get("[data-testid='pp-option'] mark").text()).toBe("Par");
    });

    // The wash in the active row's own tint hid the match on the row Enter would pick; the one
    // shared mark underlines it in the church's colour on every row, the active one included.
    test("marks the match with the one shared mark on the active row too, with no look of its own", async () => {
        const w = draw({ isMatchMarked: true });
        input(w).focus();
        await w.get("[data-testid='pp-input']").trigger("focus");
        await answer(w, "a", [aaron, andre]);

        const active = w.get("[data-testid='pp-option'].is-active");
        expect(active.get("mark").classes()).toContain("chat-match");
        expect(active.get("mark").text()).toBe("A");
        expect(styleRules(pickerFile, /mark/)).toEqual([]);
    });
});

describe("inline", () => {
    test("the list is always there, saying what to type, and at the cap says so in place of the results", async () => {
        const w = draw({ isInline: true, idleText: "Type a name.", capText: "You can add up to 1 person.", max: 1 });
        expect(w.get("[data-testid='pp-idle']").text()).toBe("Type a name.");

        await answer(w, "a", [aaron]);
        expect(optionNames(w)).toEqual(["Aaron Park"]);

        await w.setProps({ chosen: [aaron] });
        expect(w.get("[data-testid='pp-cap']").text()).toBe("You can add up to 1 person.");
        expect(w.findAll("[data-testid='pp-option']")).toHaveLength(0);
    });

    test("Escape is left to what holds it", async () => {
        const w = draw({ isInline: true });
        await answer(w, "a", [aaron]);

        const event = await press(w, "Escape");
        expect(event.defaultPrevented).toBe(false);
        expect(w.emitted("escape")).toHaveLength(1);
    });
});

describe("someone in the room", () => {
    test("is dimmed with the reason, listed last, and a press does not pick them", async () => {
        const w = draw({ isInline: true, inRoomReason: "Already in young-adults" });
        await answer(w, "a", [anna, aaron]);

        expect(optionNames(w)).toEqual(["Aaron Park", "Anna Reyes"]);
        const dimmed = w.findAll("[data-testid='pp-option']")[1];
        expect(dimmed.attributes("aria-disabled")).toBe("true");
        expect(dimmed.get("[data-testid='pp-option-why']").text()).toBe("Already in young-adults");

        await dimmed.trigger("mousedown");
        expect(w.emitted("choose")).toBeUndefined();
    });

    test("the arrows pass them by, and Enter picks the one marked", async () => {
        const w = draw({ isInline: true, inRoomReason: "Already here" });
        await answer(w, "a", [aaron, anna, andre]);

        await press(w, "ArrowDown");
        expect(input(w).getAttribute("aria-activedescendant")).toContain(andre.person_alias_guid);
        await press(w, "ArrowDown");
        expect(input(w).getAttribute("aria-activedescendant")).toContain(aaron.person_alias_guid);

        await press(w, "ArrowUp");
        await press(w, "Enter");
        expect(w.emitted("choose")).toEqual([[andre]]);
    });

    test("is pickable where no reason is given", async () => {
        const w = draw({ isInline: true });
        await answer(w, "a", [anna]);

        await w.get("[data-testid='pp-option']").trigger("mousedown");
        expect(w.emitted("choose")).toEqual([[anna]]);
    });
});

describe("Enter", () => {
    test("with a name while the search is out waits, and picks once the answer comes", async () => {
        const w = draw({ isInline: true, query: "aa", isSearching: true });

        await press(w, "Enter");
        expect(w.emitted("choose")).toBeUndefined();

        await answer(w, "aa", [aaron]);
        expect(w.emitted("choose")).toEqual([[aaron]]);
    });

    // The list can change under the mark: an answer lands, or its owner lists it in another order.
    test("picks the one the arrows marked wherever the list moves them, and the first again for the next name typed", async () => {
        const w = draw({ isInline: true });
        await answer(w, "a", [aaron, andre]);
        await press(w, "ArrowDown");

        await answer(w, "a", [andre, aaron]);
        expect(input(w).getAttribute("aria-activedescendant")).toContain(andre.person_alias_guid);
        await answer(w, "a", [aaron, andre]);
        expect(input(w).getAttribute("aria-activedescendant")).toContain(andre.person_alias_guid);

        await w.get("[data-testid='pp-input']").setValue("an");
        await answer(w, "an", [aaron, andre]);
        await press(w, "Enter");
        expect(w.emitted("choose")).toEqual([[aaron]]);
    });

    test("with the one marked gone from the list picks the first", async () => {
        const w = draw({ isInline: true });
        await answer(w, "a", [aaron, andre]);
        await press(w, "ArrowDown");

        await answer(w, "a", [aaron]);
        await press(w, "Enter");

        expect(w.emitted("choose")).toEqual([[aaron]]);
    });

    // A browser says the pointer entered a row that came to it, though no one moved onto it.
    test("picks the first where the list comes to a still pointer, and the one the pointer moves onto", async () => {
        const w = draw({ isInline: true });
        await answer(w, "a", [aaron, andre]);

        await w.findAll("[data-testid='pp-option']")[1].trigger("mouseenter");
        expect(input(w).getAttribute("aria-activedescendant")).toContain(aaron.person_alias_guid);

        await w.findAll("[data-testid='pp-option']")[1].trigger("mousemove");
        await press(w, "Enter");
        expect(w.emitted("choose")).toEqual([[andre]]);
    });

    test("waiting on a search that fails is let go, so a later answer picks no one", async () => {
        const w = draw({ isInline: true, query: "a", isSearching: true });
        await press(w, "Enter");

        await w.setProps({ isSearching: false, searchError: "Couldn't search people." });
        await w.setProps({ query: "an", isSearching: true, searchError: null });
        await answer(w, "an", [aaron]);

        expect(w.emitted("choose")).toBeUndefined();
    });

    test("on an empty field is the owner's next step", async () => {
        const w = draw({ isInline: true });

        await press(w, "Enter");
        expect(w.emitted("submit")).toHaveLength(1);
        expect(w.emitted("choose")).toBeUndefined();
    });

    test("with a name no one can be picked for says so through the owner, and at the cap says that", async () => {
        const w = draw({ isInline: true, inRoomReason: "Already here", max: 1 });
        await answer(w, "anna", [anna]);

        await press(w, "Enter");
        expect(w.emitted("noMatch")).toEqual([["anna"]]);

        await w.setProps({ chosen: [aaron] });
        await press(w, "Enter");
        expect(w.emitted("full")).toHaveLength(1);
    });
});

describe("the chips", () => {
    test("Backspace on an empty field takes out the last, and a chip's X takes out its person", async () => {
        const w = draw({ chosen: [aaron, andre] });

        await press(w, "Backspace");
        expect(w.emitted("unchoose")).toEqual([[andre]]);

        await w.findAll("[data-testid='pp-chip-remove']")[0].trigger("click");
        expect(w.emitted("unchoose")?.[1]).toEqual([aaron]);
    });

    test("cannot be taken out while the owner's work is under way", async () => {
        const w = draw({ chosen: [aaron], isDisabled: true });

        expect(w.get("[data-testid='pp-chip-remove']").attributes("disabled")).toBeDefined();
        expect(input(w).disabled).toBe(true);
    });
});

// The box around the chips and the input is the one text box, the Field part, which owns its
// border, hover and focus; a restated border here once outweighed the focus rule, so a focused To
// field kept its grey border under the ring.
describe("the field's box", () => {
    test("is the Field part's large box, holding the chips and the input, with no border of the picker's own", () => {
        const w = draw({ chosen: [aaron] });
        const field = w.findComponent(Field);

        expect(field.exists()).toBe(true);
        expect(field.props("size")).toBe("lg");
        expect(field.find(".chat-fld-box [data-testid='pp-chip']").exists()).toBe(true);
        expect(field.find(".chat-fld-box [data-testid='pp-input']").exists()).toBe(true);
        expect(styleRules(pickerFile, /chat-pk-field/).join(";")).not.toMatch(/border/);
    });
});

describe("a failed search", () => {
    /** The picker over the page with a name typed and focus in the field, as the search answers. */
    async function focused(props: Record<string, unknown>): Promise<VueWrapper> {
        const w = draw({ query: "an", ...props });
        input(w).focus();
        await w.get("[data-testid='pp-input']").trigger("focus");
        return w;
    }

    // A listbox holds options only; the failure and its button, and the list's other words, are
    // drawn in the list's place beside it, never inside it.
    test("is drawn in the list's place outside the listbox, which holds only the options", async () => {
        const w = await focused({ results: null, searchError: "Couldn't search people.", retry: jest.fn() });

        const failure = w.get("[data-testid='pp-list'] [data-testid='pp-search-error']");
        expect(failure.element.closest("[role='listbox']")).toBeNull();
        expect(w.get("[data-testid='pp-search-retry']").element.closest("[role='listbox']")).toBeNull();
        expect(input(w).getAttribute("aria-expanded")).toBe("false");

        await w.setProps({ searchError: null, isSearching: true });
        expect(w.get("[data-testid='pp-searching']").element.closest("[role='listbox']")).toBeNull();

        await answer(w, "an", [aaron, andre]);
        const listbox = w.get("[data-testid='pp-list'] [role='listbox']");
        expect(listbox.attributes("aria-label")).toBe("People");
        expect(input(w).getAttribute("aria-controls")).toBe(listbox.attributes("id"));
        expect(input(w).getAttribute("aria-expanded")).toBe("true");
        expect(Array.from(listbox.element.children).map(child => child.getAttribute("role"))).toEqual(["option", "option"]);
    });

    // Tab from the field went to Try again, the field's blur closed the list, and the button left
    // with it, dropping focus to the page. The list stays while focus is in the field or the list.
    test("Tab reaches Try again with the list kept open, and Try again asks again and puts focus back in the field", async () => {
        const retry = jest.fn();
        const w = await focused({ chosen: [aaron], results: null, searchError: "Couldn't search people.", retry });

        const tab = await press(w, "Tab");
        expect(tab.defaultPrevented).toBe(false);
        expect(w.emitted("tab")).toBeUndefined();

        const button = w.get("[data-testid='pp-search-retry']").element as HTMLButtonElement;
        button.focus();
        await nextTick();
        expect(w.find("[data-testid='pp-search-retry']").exists()).toBe(true);
        expect(document.activeElement).toBe(button);

        await w.get("[data-testid='pp-search-retry']").trigger("click");
        expect(retry).toHaveBeenCalledTimes(1);
        expect(document.activeElement).toBe(input(w));
    });

    test("closes the list once focus leaves both the field and the list", async () => {
        const w = await focused({ results: null, searchError: "Couldn't search people.", retry: jest.fn() });
        const outside = document.createElement("button");
        document.body.appendChild(outside);
        try {
            (w.get("[data-testid='pp-search-retry']").element as HTMLButtonElement).focus();
            outside.focus();
            await nextTick();

            expect(w.find("[data-testid='pp-list']").exists()).toBe(false);
        }
        finally {
            outside.remove();
        }
    });
});

test("an answer is said: how many can be picked, or that no one was found", async () => {
    const w = draw({ isInline: true, inRoomReason: "Already here" });

    await answer(w, "a", [aaron, anna]);
    await answer(w, "zz", []);

    expect(w.emitted("announce")).toEqual([["1 person found"], ["No one found"]]);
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

    const found = [statusAnna, statusBen, statusCarl].map((alias, n) => ({ ...person(n, "Anna", "Reyes"), person_alias_guid: alias.toUpperCase() }));

    test("each result draws its person's badge from the store and the words in the option's name", async () => {
        const w = draw({ isInline: true });
        await answer(w, "a", found);
        const options = w.findAll("[data-testid='pp-option']");

        expect(options.map(option => badgesIn(option.element).map(badge => badge.state))).toEqual([["online"], ["busy"], []]);
        expect(options.map(option => option.get(".chat-pk-o-main").text())).toEqual(["Anna Reyes, online", "Anna Reyes, busy", "Anna Reyes"]);
    });

    test("a chosen person's chip draws no badge", async () => {
        const w = draw({ isInline: true, chosen: [found[0]] });
        await nextTick();

        expect(w.findAll(".chat-pk-chips .chat-av").length).toBeGreaterThan(0);
        expect(badgesIn(w.get(".chat-pk-chips").element)).toEqual([]);
    });

    test.each([
        ["the list over the page", /^\.chat-pk-list$/],
        ["the list inline", /^\.chat-pk\.is-inline \.chat-pk-list$/]
    ])("rings its badge in %s's fill", (_place, selector) => {
        expect(setsBothRings(pickerFile, selector)).toBe(true);
    });

    test("rings its badge in each result's own fill as it changes: hover, the active option, none when dimmed", () => {
        const states = fillsAndRings(pickerFile, /^\.chat-pk-opt(:hover|\.is-active|\[aria-disabled="true"\])$/);

        expect(states).toHaveLength(3);
        expect(states.map(state => state.ring)).toEqual(states.map(state => state.fill));
    });
});

describe("the reader", () => {
    test("is named You, with their own face, in the list and on a chip", async () => {
        wrapper = mount(PeoplePicker, {
            props: { chosen: [andre], query: "", results: null, max: 8, label: "Add", prefix: "pp", inputTestId: "pp-input", listTestId: "pp-list", isInline: true },
            attachTo: document.body,
            global: { provide: providedSession({ me: { personAliasGuid: aaron.person_alias_guid, name: "Aaron Park" } }) }
        });
        const w = wrapper;

        await answer(w, "a", [{ ...aaron, nick_name: "Aaron", last_name: "Park" }, anna]);

        expect(optionNames(w)).toEqual(["You", "Anna Reyes"]);
        expect(w.findAll("[data-testid='pp-option'] [data-testid='avatar']")[0].text()).toBe("AP");
        expect(w.get("[data-testid='pp-chip'] .chat-pk-chip-n").text()).toBe("Andre Lin");

        await w.setProps({ chosen: [aaron] });
        expect(w.get("[data-testid='pp-chip'] .chat-pk-chip-n").text()).toBe("You");
        expect(w.get("[data-testid='pp-chip-remove']").attributes("aria-label")).toBe("Remove You");
    });
});

describe("suggestions for an empty field", () => {
    const recent = { heading: "Recent", people: [aaron, andre] };

    async function focused(w: VueWrapper): Promise<void> {
        input(w).focus();
        await nextTick();
    }

    test("with no heading, draw none above them", async () => {
        const w = draw({ suggestions: { heading: "", people: [aaron] } });
        await focused(w);

        expect(optionNames(w)).toEqual(["Aaron Park"]);
        expect(w.find("[data-testid='pp-suggestions-heading']").exists()).toBe(false);
    });

    test("open under their heading while the field is focused and empty", async () => {
        const w = draw({ suggestions: recent });
        await focused(w);

        expect(w.get("[data-testid='pp-suggestions-heading']").text()).toBe("Recent");
        expect(optionNames(w)).toEqual(["Aaron Park", "Andre Lin"]);
    });

    test("give way to the results for a name typed", async () => {
        const w = draw({ suggestions: recent });
        await focused(w);

        await answer(w, "an", [anna]);

        expect(w.find("[data-testid='pp-suggestions-heading']").exists()).toBe(false);
        expect(optionNames(w)).toEqual(["Anna Reyes"]);
    });

    test("leave out the people already chosen", async () => {
        const w = draw({ suggestions: recent, chosen: [aaron] });
        await focused(w);

        expect(optionNames(w)).toEqual(["Andre Lin"]);
    });

    test("are chosen by a press, or by Down then Enter", async () => {
        const w = draw({ suggestions: recent });
        await focused(w);

        w.findAll("[data-testid='pp-option']")[1].element.dispatchEvent(new MouseEvent("mousedown", { bubbles: true, cancelable: true }));
        await nextTick();
        expect(w.emitted("choose")?.[0]).toEqual([andre]);

        w.unmount();
        const v = draw({ suggestions: recent });
        await focused(v);
        await press(v, "ArrowDown");
        await press(v, "Enter");
        expect(v.emitted("choose")?.[0]).toEqual([andre]);
        expect(v.emitted("submit")).toBeUndefined();
    });

    test("Enter picks the suggestion marked, the first at once, as the list marks it", async () => {
        const w = draw({ suggestions: recent });
        await focused(w);

        await press(w, "Enter");

        expect(w.emitted("choose")?.[0]).toEqual([aaron]);
        expect(w.emitted("submit")).toBeUndefined();
    });

    test("Escape with only suggestions shown is the owner's, as it was before they were offered", async () => {
        const w = draw({ suggestions: recent });
        await focused(w);

        await press(w, "Escape");

        expect(w.emitted("escape")).toHaveLength(1);
    });

    test("once a pick closes them, Enter on the empty field is the owner's next step", async () => {
        const w = draw({ suggestions: recent });
        await focused(w);
        await press(w, "Enter");
        await w.setProps({ chosen: [aaron] });

        await press(w, "Enter");

        expect(w.emitted("choose")).toHaveLength(1);
        expect(w.emitted("submit")).toHaveLength(1);
    });

    test("with none given, as Add people, an empty field opens no list", async () => {
        const w = draw();
        await focused(w);

        expect(w.find("[data-testid='pp-list']").exists()).toBe(false);
    });
});

// Forward picks conversations, not only people: the channels the reader is in, which its owner
// finds by name itself and hands down beside the people the search found. A channel is listed
// before the people, marked "Channel" under its name with its mark for a face; chosen, its chip
// carries its mark where a person's carries their face. The cap counts both.
/** A sidebar row as an owner offers it: a channel unless said, with no people. */
function room(channelId: string, name: string, extra: Partial<RoomPick> = {}): RoomPick {
    return { channel_id: channelId, name, room_kind: "channel", is_public: false, icon_url: null, dm_people: null, dm_names: null, dm_other_count: null, ...extra };
}

// Forward offers every conversation the reader is in, each drawn as the sidebar's row draws its
// kind: a channel's mark, a direct message's face of its person with their status, and a group's
// paired faces, under the row's own title; under the name, what kind it is, in the words the
// conversation's details use.
describe("conversations beside people", () => {
    let status: StatusStore;
    let unprovide: () => void;

    beforeEach(() => {
        status = createStatusStore();
        unprovide = provideStatus(status);
    });

    afterEach(() => {
        unprovide();
    });

    const anna = { person_alias_guid: statusAnna, nick_name: "Anna", last_name: "Reyes", avatar_url: null };
    const ben = { person_alias_guid: statusBen, nick_name: "Ben", last_name: "Okafor", avatar_url: null };
    const prayerTeam = room("c0000001-0000-4000-8000-000000000000", "Prayer Team");
    const annaDm = room("c0000002-0000-4000-8000-000000000000", "Anna Reyes", { room_kind: "person", dm_people: [anna], dm_other_count: 1 });
    const group = room("c0000003-0000-4000-8000-000000000000", "Anna Reyes and Ben Okafor", { room_kind: "group", dm_people: [anna, ben], dm_other_count: 2 });

    test("a waiting Enter follows the marked person into their direct message", async () => {
        const w = draw({ isInline: true, query: "a", isSearching: true, roomResults: [prayerTeam], results: [anna] });
        await press(w, "ArrowDown");
        await press(w, "Enter");
        await w.setProps({ isSearching: false, roomResults: [prayerTeam, annaDm], results: [] });
        expect(w.emitted("chooseRoom")).toEqual([[annaDm]]);
        expect(w.emitted("choose")).toBeUndefined();
    });

    test.each([true, false])("a waiting Enter drops a missing or disabled destination (room %s)", async isRoom => {
        const w = draw({ isInline: true, query: "a", isSearching: true, inRoomReason: "Already here",
            roomResults: isRoom ? [prayerTeam, annaDm] : [prayerTeam], results: isRoom ? [] : [anna] });
        await press(w, "ArrowDown");
        await press(w, "Enter");
        await press(w, "ArrowUp");
        await w.setProps({ isSearching: false, roomResults: [prayerTeam], results: isRoom ? [] : [{ ...anna, in_room: true }] });
        expect(w.emitted("chooseRoom")).toBeUndefined();
        expect(w.emitted("choose")).toBeUndefined();
    });

    test("each is drawn with the sidebar's face for its kind, its title and what kind it is", async () => {
        const w = draw({ roomResults: [prayerTeam, annaDm, group] });
        input(w).focus();
        await answer(w, "a", [aaron]);

        expect(optionNames(w)).toEqual(["Prayer Team", "Anna Reyes", "Anna Reyes and Ben Okafor", "Aaron Park"]);
        const [channel, dm, pair] = w.findAll("[data-testid='pp-option']");
        expect(channel.find(".chat-channel-mark").exists()).toBe(true);
        expect(channel.get("[data-testid='pp-option-kind']").text()).toBe("Channel");

        expect(dm.find(".chat-channel-mark").exists()).toBe(false);
        expect(dm.find("[data-testid='group-face']").exists()).toBe(false);
        expect(dm.find(".chat-av").exists()).toBe(true);
        expect(badgesIn(dm.element).map(badge => badge.state)).toEqual(["online"]);
        expect(dm.get("[data-testid='pp-option-kind']").text()).toBe("Direct message");

        expect(pair.find("[data-testid='group-face']").exists()).toBe(true);
        expect(pair.findAll("[data-testid='group-face'] .chat-av")).toHaveLength(2);
        expect(pair.get("[data-testid='pp-option-kind']").text()).toBe("Group message");
    });

    test("a chosen direct message's chip carries its person's face, and a group's its paired faces", () => {
        const w = draw({ chosenRooms: [annaDm, group] });

        const chips = w.findAll("[data-testid='pp-chip']");
        expect(chips.map(chip => chip.get(".chat-pk-chip-n").text())).toEqual(["Anna Reyes", "Anna Reyes and Ben Okafor"]);
        expect(chips[0].find(".chat-channel-mark").exists()).toBe(false);
        expect(chips[0].find(".chat-av").exists()).toBe(true);
        expect(badgesIn(chips[0].element)).toEqual([]);
        expect(chips[1].find("[data-testid='group-face']").exists()).toBe(true);
    });
});

describe("channels beside people", () => {
    const prayerTeam = room("c0000001-0000-4000-8000-000000000000", "Prayer Team");
    const deckers = room("c0000002-0000-4000-8000-000000000000", "Decker Group", { is_public: true });

    test("lists the channels found before the people, each marked Channel with its mark", async () => {
        const w = draw({ roomResults: [prayerTeam] });
        input(w).focus();
        await answer(w, "pe", [aaron]);

        expect(optionNames(w)).toEqual(["Prayer Team", "Aaron Park"]);
        const room = w.findAll("[data-testid='pp-option']")[0];
        expect(room.text()).toContain("Channel");
        expect(room.find(".chat-channel-mark").exists()).toBe(true);
    });

    test("a channel is picked with Enter, the first in the list, and asked for as a channel", async () => {
        const w = draw({ roomResults: [prayerTeam] });
        input(w).focus();
        await answer(w, "pe", [aaron]);

        await press(w, "Enter");

        expect(w.emitted("chooseRoom")).toEqual([[prayerTeam]]);
        expect(w.emitted("choose")).toBeUndefined();
    });

    test("the arrows reach a person past the channels", async () => {
        const w = draw({ roomResults: [prayerTeam] });
        input(w).focus();
        await answer(w, "a", [aaron, andre]);

        await press(w, "ArrowDown");
        await press(w, "Enter");

        expect(w.emitted("choose")).toEqual([[aaron]]);
    });

    test("a chosen channel's chip carries its mark and its name, and its x asks to take it out", async () => {
        const w = draw({ chosenRooms: [deckers], chosen: [aaron] });

        const chips = w.findAll("[data-testid='pp-chip']");
        expect(chips.map(chip => chip.get(".chat-pk-chip-n").text())).toEqual(["Decker Group", "Aaron Park"]);
        expect(chips[0].find(".chat-channel-mark").exists()).toBe(true);

        await chips[0].get("[data-testid='pp-chip-remove']").trigger("click");
        expect(w.emitted("unchooseRoom")).toEqual([[deckers]]);
    });

    test("a channel already chosen is not offered again", async () => {
        const w = draw({ roomResults: [prayerTeam, deckers], chosenRooms: [deckers] });
        input(w).focus();
        await answer(w, "e", [aaron]);

        expect(optionNames(w)).toEqual(["Prayer Team", "Aaron Park"]);
    });

    test("the cap counts channels and people together", async () => {
        const w = draw({ max: 2, chosenRooms: [deckers], chosen: [aaron], isInline: true, capText: "You can forward to 2 at most." });

        expect(w.find("[data-testid='pp-cap']").exists()).toBe(true);
    });

    // Picking where a bot posts, the rooms are channels alone: a chosen one is drawn as the feed
    // names it, the channel's pill, and the lists are named for channels.
    test("rooms that are channels draw a chosen one as the channel's pill, and name the lists for channels", async () => {
        const w = draw({ roomKind: "channel", max: 1, chosenRooms: [deckers] });

        const chip = w.get("[data-testid='pp-chip']");
        expect(chip.get(".chat-channel-pill-name").text()).toBe("Decker Group");
        expect(chip.find(".chat-pk-chip-room").exists()).toBe(false);
        expect(w.get(".chat-pk-chips").attributes("aria-label")).toBe("Chosen channel");
        await chip.get("[data-testid='pp-chip-remove']").trigger("click");
        expect(w.emitted("unchooseRoom")).toEqual([[deckers]]);

        const open = draw({ roomKind: "channel", roomResults: [prayerTeam] });
        input(open).focus();
        await answer(open, "pr", []);
        expect(open.get("[role='listbox']").attributes("aria-label")).toBe("Channels");
    });

    // A page that offers channels alone hands down a channel's own facts, with no kind among them.
    test("a channel handed down without a kind is still drawn and named as a channel", async () => {
        const staff: RoomPick = { channel_id: "c0000003-0000-4000-8000-000000000000", name: "Staff", is_public: false, icon_url: null };
        const w = draw({ roomKind: "channel", roomResults: [staff] });
        input(w).focus();
        await answer(w, "st", []);

        const option = w.get("[data-testid='pp-option']");
        expect(option.find(".chat-channel-mark").exists()).toBe(true);
        expect(option.find("[data-testid='group-face']").exists()).toBe(false);
        expect(option.get("[data-testid='pp-option-kind']").text()).toBe("Channel");
    });

    test("conversations keep their round chip with the mark, under their own names", async () => {
        const w = draw({ chosenRooms: [deckers] });

        expect(w.get("[data-testid='pp-chip'] .chat-pk-chip-room").exists()).toBe(true);
        expect(w.find("[data-testid='pp-chip'] .chat-channel-pill").exists()).toBe(false);
        expect(w.get(".chat-pk-chips").attributes("aria-label")).toBe("Chosen conversations");
    });

    test("is the field's large size unless asked for the middle one, and opens its list above the field when asked", async () => {
        expect(draw().get(".chat-fld").classes()).toContain("is-lg");

        const w = draw({ size: "md", isListAbove: true, roomResults: [prayerTeam] });
        expect(w.get(".chat-fld").classes()).toContain("is-md");
        input(w).focus();
        await answer(w, "pr", []);
        expect(w.get(".chat-pk").classes()).toContain("is-list-above");
    });

    test("Backspace on an empty field takes out the last chip, a channel once no person is left", async () => {
        const w = draw({ chosenRooms: [deckers] });
        input(w).focus();

        await press(w, "Backspace");

        expect(w.emitted("unchooseRoom")).toEqual([[deckers]]);
    });
});

test("taking a row before the answer consumes a waiting Enter, even when the results were null", async () => {
    const w = draw({ isInline: true, query: "a", isSearching: true, roomResults: [{ channel_id: "room", name: "Art", is_public: true, icon_url: null }] });
    await press(w, "Enter");
    await w.get("[data-testid='pp-option']").trigger("mousedown");
    expect(w.emitted("chooseRoom")).toHaveLength(1);
    await w.setProps({ query: "", roomResults: [], isSearching: false });
    await answer(w, "an", [andre]);
    expect(w.emitted("choose")).toBeUndefined();
});

test("group initials keep a visible circle against the chip tint", () => {
    expect(styleRules(pickerFile, /^\.chat-pk-chip$/).join(";")).toContain("--chat-gf-outline:");
    expect(styleRules(join(shellFolder, "ui/groupFace.partial.obs"), /^\.chat-gf-bubble$/).join(";")).toContain("var(--chat-gf-outline");
});
