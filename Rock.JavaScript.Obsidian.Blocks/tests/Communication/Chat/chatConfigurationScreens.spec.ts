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
// Chat Configuration whole, in every state it has: what needs attention and what makes it go, the
// tabs, the lists of people that count at once, the address, and Stream's screen for an
// organization still on Stream. What a save sends is in chatConfiguration.spec.ts.
import { enableAutoUnmount, flushPromises, mount, VueWrapper } from "@vue/test-utils";
import ChatConfiguration from "../../../src/Communication/Chat/chatConfiguration.obs";
import { closingSentence, credentialUnreadableSentence, notEnabledSentence, teenSentence, turnedOffSentence } from "../../../src/Communication/Chat/ChatConfiguration/viewModel.partial";
import { placeOnSquare } from "../../../src/Communication/Chat/ChatConfiguration/pointsIcon.partial";
import NumberBox from "@Obsidian/Controls/numberBox.obs";
import { ChatConfigurationInitializationBox } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatConfiguration/chatConfigurationInitializationBox";
import { administrators, attention, bannedPeople, box, causes, erasedPeople, people, scenes, settings, stream, totals } from "./chatConfigurationScenes";

let mockConfig: ChatConfigurationInitializationBox;
const mockInvoke = jest.fn();
jest.mock("@Obsidian/Utility/block", () => ({
    ...jest.requireActual("@Obsidian/Utility/block"),
    getSecurityGrant: () => ({}),
    provideSecurityGrant: () => undefined,
    useConfigurationValues: () => mockConfig,
    useInvokeBlockAction: () => mockInvoke
}));

const mockConfirm = jest.fn();
jest.mock("@Obsidian/Utility/dialogs", () => ({ confirm: (message: string) => mockConfirm(message) }));

// Rock's own upload box, whose crop window brings a style sheet Jest cannot read.
jest.mock("@Obsidian/Controls/imageUploader.obs", () => ({
    __esModule: true,
    default: { name: "ImageUploader", props: ["modelValue", "label", "fileProcessor"], emits: ["update:modelValue"], template: "<i class='image-uploader'></i>" }
}));

// Rock's own grid, as the rows it was given and the ways to change them.
jest.mock("@Obsidian/Controls/grid", () => ({
    __esModule: true,
    default: {
        props: ["data", "onAddItem"],
        template: `<div class="grid"><div v-for="row in data.rows" class="row-of">{{ row.person.nickName }} {{ row.person.lastName }} {{ row.note }}{{ row.state }}</div>
            <button v-if="onAddItem" @click="onAddItem">+</button><slot /></div>`
    },
    PersonColumn: { name: "PersonColumn", props: { field: String, showAsLink: Boolean }, template: "<i></i>" },
    TextColumn: { template: "<i></i>" },
    DateColumn: { template: "<i></i>" },
    DeleteColumn: { name: "DeleteColumn", props: ["onClick"], template: "<i class='delete-column'></i>" }
}));

enableAutoUnmount(afterEach);

beforeEach(() => {
    mockInvoke.mockReset();
    mockInvoke.mockReturnValue(new Promise(() => undefined));
    mockConfirm.mockReset();
});

const ok = (data: unknown): unknown => ({ isSuccess: true, statusCode: 200, data });

const refused = (errorMessage: string | null): unknown => ({ isSuccess: false, statusCode: 400, errorMessage });

/** A stand-in, which tells what it was given. */
type Stub = VueWrapper & { props(name: string): unknown };

const stubOf = (wrapper: VueWrapper, name: string): Stub => wrapper.getComponent({ name }) as unknown as Stub;

/** Presses the grid's own delete button on the row of a key. */
const removeRow = (wrapper: VueWrapper, key: string): Promise<void> => (stubOf(wrapper, "DeleteColumn").props("onClick") as (key: string) => Promise<void>)(key);

async function draw(more: Partial<ChatConfigurationInitializationBox> = {}): Promise<VueWrapper> {
    mockConfig = box(more);
    const wrapper = mount(ChatConfiguration, {
        global: {
            stubs: {
                Panel: { template: "<div><slot name=\"headerActions\" /><slot /></div>" },
                PersonPicker: { name: "PersonPicker", props: ["modelValue", "isSearchModeOpen", "isInputHidden"], emits: ["update:modelValue", "update:isSearchModeOpen"], template: "<i class='person-picker'></i>" },
                Modal: { name: "Modal", props: ["modelValue", "title", "saveText", "isSaveButtonDisabled"], emits: ["update:modelValue", "save"], template: "<div class='ban-window' v-if='modelValue'><slot /><slot name='customButtons' /></div>" },
                DataViewPicker: true,
                CodeEditor: true,
                IconPicker: { name: "IconPicker", props: ["modelValue"], emits: ["update:modelValue"], template: "<i class='icon-picker'></i>" },
                DropDownList: { name: "DropDownList", props: ["modelValue", "label", "items"], emits: ["update:modelValue"], template: "<i class='drop-down'></i>" },
                LavaCommandPicker: true
            }
        }
    });
    await flushPromises();

    return wrapper;
}

async function press(wrapper: VueWrapper, text: string): Promise<void> {
    const control = wrapper.findAll("button, a, .title").find(one => one.text() === text)!;
    await control.trigger("click");
    await flushPromises();
}

const keys = (wrapper: VueWrapper): (string | undefined)[] => wrapper.findAll(".chat-configuration-attention-item").map(item => item.attributes("data-key"));

const tabNames = (wrapper: VueWrapper): string[] => wrapper.findAll(".tabbed-bar li:not(.more-items)").map(one => one.text());

const rows = (wrapper: VueWrapper): string[] => wrapper.findAll(".row-of").map(row => row.text());

describe("what needs attention", () => {
    it("shows nothing while nothing does", async () => {
        const wrapper = await draw();

        expect(wrapper.find(".chat-configuration-attention").exists()).toBe(false);
    });

    it.each(Object.keys(causes))("shows %s by its own cause alone", async cause => {
        const wrapper = await draw(causes[cause]);

        expect(keys(wrapper)).toEqual([cause]);
        expect(wrapper.get(".chat-configuration-attention").text()).not.toMatch(/things? needs? attention/);
        expect(wrapper.find(".chat-configuration-attention strong, .chat-configuration-attention li, .chat-configuration-attention button").exists()).toBe(false);
    });

    it("shows all of them at once, each once, and says how many", async () => {
        const all = scenes.find(scene => scene.name === "config-20-everything-needs-attention")!;
        const wrapper = await draw(all.config);

        // Where nobody is an administrator, that is said, and not also that none can be emailed.
        expect(keys(wrapper)).toEqual(Object.keys(causes).filter(cause => cause !== "ended" && cause !== "reportEmailProblem"));
        expect(wrapper.get(".chat-configuration-attention").text()).toContain("12 things need attention");
        expect(wrapper.findAll(".chat-configuration-attention ul > li")).toHaveLength(12);
        expect(wrapper.find(".chat-configuration-attention button, .chat-configuration-attention [style]").exists()).toBe(false);
    });

    it.each([
        ["ends", "Renew", "https://spark.example/renew"],
        ["ended", "Renew", "https://spark.example/renew"],
        ["keptOutByPage", "View Page", "/admin/pages?Page=chat"],
        ["syncLate", "View Job", "/admin/jobs/1"],
        ["syncJobOff", "View Job", "/admin/jobs/1"],
        ["eventsJobOff", "View Job", "/admin/jobs/2"],
        ["eventsJobFailing", "View Job", "/admin/jobs/2"],
        ["missedEmailProblem", "View Job", "/admin/jobs/2"],
        ["publicAddressMissing", "Set Address", "/admin/global-attributes"]
    ])("leads from %s to where it is put right", async (cause, words, url) => {
        const link = (await draw(causes[cause])).get(".chat-configuration-attention-item a");

        expect([link.text(), link.attributes("href")]).toEqual([words, url]);
    });

    it.each([
        [1, "1 person can't open the chat page, so they are left out of chat."],
        [2, "2 people can't open the chat page, so they are left out of chat."],
        [1291, "1,291 people can't open the chat page, so they are left out of chat."]
    ])("says that chat's page alone keeps out %d", async (count, words) => {
        const wrapper = await draw({ configuration: settings({ attention: attention({ peopleKeptOutByPageCount: count, chatPageUrl: null }) }) });

        expect(wrapper.get(".chat-configuration-attention-item").text()).toBe(words);
    });

    it("shows no link that would lead nowhere", async () => {
        const wrapper = await draw({ configuration: settings({ attention: attention({ isSyncLate: true, syncJobUrl: null }) }) });

        expect(keys(wrapper)).toEqual(["syncLate"]);
        expect(wrapper.find(".chat-configuration-attention-item a, .chat-configuration-attention-item button").exists()).toBe(false);
    });

    it("says nothing about administrators when the list did not come", async () => {
        expect(keys(await draw({ administrators: null }))).toEqual([]);
    });

    it("goes when a save took its cause away", async () => {
        const wrapper = await draw(causes.missedEmailProblem);
        mockInvoke.mockResolvedValue(ok(settings()));
        await wrapper.get("form").trigger("submit");
        await flushPromises();

        expect(keys(wrapper)).toEqual([]);
    });

    it("opens the search for a person from the missing administrator, and goes once there is one", async () => {
        const wrapper = await draw({ administrators: people([]) });
        await press(wrapper, "Add Person");
        const picker = stubOf(wrapper, "PersonPicker");
        expect(picker.props("isSearchModeOpen")).toBe(true);

        mockInvoke.mockResolvedValue(ok(administrators));
        picker.vm.$emit("update:modelValue", { value: "33333333-3333-4333-8333-333333333333", text: "Jordan Ellis" });
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("AddChatAdministrator", { personAliasGuid: "33333333-3333-4333-8333-333333333333" });
        expect(keys(wrapper)).toEqual([]);
        expect(tabNames(wrapper)).toContain("Chat Administrators (3)");
    });

    it("offers no search to somebody who may not change the list", async () => {
        const wrapper = await draw({ administrators: people([], { isSynced: true }) });

        expect(keys(wrapper)).toEqual(["noAdministrator"]);
        expect(wrapper.find(".chat-configuration-attention-item a, .chat-configuration-attention-item button").exists()).toBe(false);
    });

    it("leads from the missing address back to the settings", async () => {
        const wrapper = await draw(causes.noAddress);
        await press(wrapper, "Banned People (2)");
        await press(wrapper, "Choose Address");

        expect((wrapper.get(".chat-configuration-settings").element as HTMLElement).style.display).not.toBe("none");
    });
});

describe("the tabs", () => {
    it("count the people on them", async () => {
        expect(tabNames(await draw())).toEqual(["Settings", "Chat Administrators (3)", "Banned People (2)", "Erased Chat Data"]);
    });

    it("keep a setting that is not saved yet while somebody looks at the people", async () => {
        const wrapper = await draw();
        wrapper.getComponent(NumberBox).vm.$emit("update:modelValue", 21);
        await press(wrapper, "Chat Administrators (3)");
        expect((wrapper.get(".chat-configuration-settings").element as HTMLElement).style.display).toBe("none");
        await press(wrapper, "Settings");

        expect(wrapper.getComponent(NumberBox).props("modelValue")).toBe(21);
        expect(mockInvoke).not.toHaveBeenCalled();
    });
});

describe("the lists of people", () => {
    it("show who is on them, with the reason for a ban", async () => {
        const wrapper = await draw();
        await press(wrapper, "Chat Administrators (3)");
        expect(rows(wrapper)).toEqual(["Jordan Ellis", "Anna Kim", "Marcus Reed"]);
        expect(wrapper.text()).toContain("A change here counts at once.");

        await press(wrapper, "Banned People (2)");
        expect(rows(wrapper)).toEqual(["Chris Walton Kept posting ads in the Small Groups rooms", "Dana Pruitt Asked to be kept out of chat"]);
    });

    it.each(["Chat Administrators (3)", "Banned People (2)"])("lead from a person on %s to their profile", async tab => {
        const wrapper = await draw();
        await press(wrapper, tab);
        const column = stubOf(wrapper, "PersonColumn");

        expect([column.props("field"), column.props("showAsLink")]).toEqual(["person", true]);
    });

    it.each([
        ["Chat Administrators (3)", "c", "RemoveChatAdministrator", "Remove Jordan Ellis from the Chat Administrators?", administrators],
        ["Banned People (2)", "a", "UnbanPerson", "Let Chris Walton back into chat?", bannedPeople]
    ])("ask before taking somebody off %s, and count it at once", async (tab, key, action, question, list) => {
        const wrapper = await draw();
        await press(wrapper, tab);

        mockConfirm.mockResolvedValueOnce(false);
        await removeRow(wrapper, key);
        expect(mockConfirm.mock.calls[0][0]).toContain(question);
        expect(mockInvoke).not.toHaveBeenCalled();

        mockConfirm.mockResolvedValueOnce(true);
        const left = people(list.people!.slice(1));
        mockInvoke.mockResolvedValue(ok(left));
        await removeRow(wrapper, key);
        await flushPromises();
        expect(mockInvoke).toHaveBeenCalledWith(action, { key });
        expect(rows(wrapper)).toHaveLength(left.people!.length);
        expect(tabNames(wrapper).some(name => name.includes(`(${left.people!.length})`))).toBe(true);
    });

    it.each([
        [refused("You are not authorized to change this list."), "You are not authorized to change this list."],
        [refused(null), "Rock did not confirm the change."],
        [ok("<html></html>"), "Rock did not confirm the change."]
    ])("stay as they were when a change did not go through (%#)", async (answer, words) => {
        const wrapper = await draw();
        await press(wrapper, "Chat Administrators (3)");
        mockInvoke.mockResolvedValue(answer);
        mockConfirm.mockResolvedValue(true);
        await removeRow(wrapper, "c");
        await flushPromises();

        expect(wrapper.text()).toContain(words);
        expect(rows(wrapper)).toHaveLength(3);
    });

    it("ban a person with a reason, and keep both when that is refused", async () => {
        const wrapper = await draw();
        await press(wrapper, "Banned People (2)");
        await press(wrapper, "+");
        const window = stubOf(wrapper, "Modal");
        const picker = stubOf(window, "PersonPicker");
        picker.vm.$emit("update:modelValue", { value: "44444444-4444-4444-8444-444444444444", text: "Lee Moss" });
        await window.get("textarea").setValue(" Spam ");

        mockInvoke.mockResolvedValueOnce(refused("Lee Moss is a Chat Administrator."));
        window.vm.$emit("save");
        await flushPromises();
        expect(mockInvoke).toHaveBeenCalledWith("BanPerson", { personAliasGuid: "44444444-4444-4444-8444-444444444444", note: "Spam" });
        expect(wrapper.get(".ban-window").text()).toContain("Lee Moss is a Chat Administrator.");
        expect((window.get("textarea").element as HTMLTextAreaElement).value).toBe(" Spam ");

        mockInvoke.mockResolvedValueOnce(ok(people([...bannedPeople.people!, bannedPeople.people![0]])));
        window.vm.$emit("save");
        await flushPromises();
        expect(wrapper.find(".ban-window").exists()).toBe(false);
        expect(tabNames(wrapper)).toContain("Banned People (3)");

        await press(wrapper, "+");
        expect((wrapper.get(".ban-window textarea").element as HTMLTextAreaElement).value).toBe("");
    });

    it.each([
        [{ isEditable: false }, "Only somebody who may edit this group in Rock can change the list."],
        [{ isSynced: true }, "A group sync keeps this list, so it is changed there."]
    ])("offer no change where none would hold (%#)", async (more, words) => {
        const wrapper = await draw({ administrators: people(administrators.people!, more) });
        await press(wrapper, "Chat Administrators (3)");

        expect(wrapper.text()).toContain(words);
        expect(wrapper.text()).not.toContain("counts at once");
        expect(wrapper.find(".delete-column").exists()).toBe(false);
        expect(wrapper.get(".grid").find("button").exists()).toBe(false);
    });
});

describe("erasing a person's chat data", () => {
    const erased = ["Alisha Marble Erasing", "Ben Jones Erased on December 29, 2026"];
    const unanswered = "Rock does not know whether the erasing began.";

    /** Opens the tab and its dialog, and picks somebody. */
    async function pickPerson(): Promise<VueWrapper> {
        const wrapper = await draw();
        mockInvoke.mockResolvedValueOnce(ok(erasedPeople));
        await press(wrapper, "Erased Chat Data");
        await press(wrapper, "+");
        stubOf(wrapper, "PersonPicker").vm.$emit("update:modelValue", { value: "55555555-5555-4555-8555-555555555555", text: "Alisha Marble" });
        await flushPromises();

        return wrapper;
    }

    /** An answer that comes when the test says so. */
    function later(): { promise: Promise<unknown>; settle: (answer: unknown) => void } {
        let settle: (answer: unknown) => void = () => undefined;
        const promise = new Promise<unknown>(resolve => settle = resolve);

        return { promise, settle };
    }

    async function erase(wrapper: VueWrapper): Promise<void> {
        stubOf(wrapper, "Modal").vm.$emit("save");
        await flushPromises();
    }

    it("is offered to a Rock administrator alone", async () => {
        expect(tabNames(await draw({ mayEraseChatData: false }))).toEqual(["Settings", "Chat Administrators (3)", "Banned People (2)"]);
        expect(mockInvoke).not.toHaveBeenCalled();
    });

    it("says what goes and what stays, erases the one picked, and lists them", async () => {
        const wrapper = await pickPerson();
        expect(rows(wrapper)).toEqual(erased);
        expect(wrapper.get(".chat-configuration-erased-people > p").text()).toBe("Erasing removes everything a person wrote and sent in chat. It cannot be undone.");
        expect(wrapper.get(".ban-window").text()).toContain("Reports about them and messages a moderator removed stay, with their words and files.");
        expect(wrapper.get(".ban-window").text()).toContain("This cannot be undone.");

        mockInvoke.mockResolvedValueOnce(ok(erasedPeople.slice(0, 1)));
        await erase(wrapper);

        expect(mockInvoke).toHaveBeenLastCalledWith("ErasePerson", { personAliasGuid: "55555555-5555-4555-8555-555555555555" });
        expect(wrapper.find(".ban-window").exists()).toBe(false);
        expect(rows(wrapper)).toEqual(erased.slice(0, 1));
    });

    it("keeps the dialog open with Rock's own words when nothing was erased", async () => {
        const wrapper = await pickPerson();
        mockInvoke.mockResolvedValueOnce(refused("Chat could not be reached. Nothing was erased."));
        await erase(wrapper);

        expect(wrapper.get(".ban-window").text()).toContain("Alisha Marble: Chat could not be reached. Nothing was erased.");
    });

    it.each([
        ["chat gave none", (): Promise<unknown> => Promise.resolve({ isSuccess: false, statusCode: 504, errorMessage: null })],
        ["Rock failed", (): Promise<unknown> => Promise.resolve({ isSuccess: false, statusCode: 500, errorMessage: "Nothing was erased." })],
        ["Rock gave none", (): Promise<unknown> => Promise.reject(new Error("offline"))]
    ])("never says that nothing was erased when the answer was lost: %s", async (_name, answer) => {
        const wrapper = await pickPerson();
        mockInvoke.mockImplementationOnce(answer);
        await erase(wrapper);

        expect(wrapper.get(".ban-window").text()).toContain(unanswered);
        expect(wrapper.text()).not.toContain("Nothing was erased");
        expect(mockInvoke).toHaveBeenLastCalledWith("GetErasedPeople");
    });

    /** Presses for Alisha and closes the dialog before the answer. */
    async function eraseAndClose(): Promise<{ wrapper: VueWrapper; settle: (answer: unknown) => void }> {
        const wrapper = await pickPerson();
        const late = later();
        mockInvoke.mockReturnValueOnce(late.promise);
        await erase(wrapper);
        stubOf(wrapper, "Modal").vm.$emit("update:modelValue", false);
        await flushPromises();

        return { wrapper, settle: late.settle };
    }

    it.each([
        ["a refusal", refused("Chat could not be reached. Nothing was erased."), "Alisha Marble: Chat could not be reached. Nothing was erased.", erased],
        ["an erasing", ok(erasedPeople.slice(0, 1)), "", erased.slice(0, 1)]
    ])("opens no dialog for somebody else until %s has answered, and shows that answer", async (_name, answer, words, list) => {
        const { wrapper, settle } = await eraseAndClose();
        expect(wrapper.get(".grid").find("button").exists()).toBe(false);

        settle(answer);
        await flushPromises();
        expect(wrapper.text()).toContain(words);
        expect(rows(wrapper)).toEqual(list);

        await press(wrapper, "+");
        expect(wrapper.find(".ban-window").exists()).toBe(true);
    });

    it("still shows an answer that came while another tab was open, and reads the list again", async () => {
        const { wrapper, settle } = await eraseAndClose();
        await press(wrapper, "Settings");
        settle(refused("Chat could not be reached. Nothing was erased."));
        await flushPromises();

        mockInvoke.mockResolvedValueOnce(ok(erasedPeople.slice(1)));
        await press(wrapper, "Erased Chat Data");
        expect(wrapper.text()).toContain("Alisha Marble: Chat could not be reached. Nothing was erased.");
        expect(rows(wrapper)).toEqual(erased.slice(1));
    });

    it("keeps the list an erasing answered with when an older read of it comes later", async () => {
        const wrapper = await draw();
        mockInvoke.mockResolvedValueOnce(ok([]));
        await press(wrapper, "Erased Chat Data");
        await press(wrapper, "Settings");
        const late = later();
        mockInvoke.mockReturnValueOnce(late.promise);
        await press(wrapper, "Erased Chat Data");
        await press(wrapper, "+");
        stubOf(wrapper, "PersonPicker").vm.$emit("update:modelValue", { value: "55555555-5555-4555-8555-555555555555", text: "Alisha Marble" });
        await flushPromises();
        mockInvoke.mockResolvedValueOnce(ok(erasedPeople));
        await erase(wrapper);

        late.settle(ok([]));
        await flushPromises();
        expect(rows(wrapper)).toEqual(erased);
    });

    it("shows no empty list when chat cannot be reached", async () => {
        const wrapper = await draw();
        mockInvoke.mockResolvedValueOnce(refused("Chat could not be reached."));
        await press(wrapper, "Erased Chat Data");

        expect(wrapper.text()).toContain("Chat could not be reached.");
        expect(wrapper.find(".grid").exists()).toBe(false);
    });
});

describe("the chat address", () => {
    const offer = ".chat-configuration-address-free";
    const addressOf = (wrapper: VueWrapper): string => (wrapper.get(".input-group input").element as HTMLInputElement).value;
    const taken = { chatAddress: "rock-chat" };

    it("offers /chat only once it is free, and takes it without a save of its own", async () => {
        expect((await draw()).find(offer).exists()).toBe(false);
        expect((await draw({ configuration: settings(taken) })).find(offer).exists()).toBe(false);

        const wrapper = await draw({ configuration: settings({ ...taken, isChatAddressFree: true }) });
        await press(wrapper, "Use /chat");
        expect(addressOf(wrapper)).toBe("chat");
        expect(wrapper.find(offer).exists()).toBe(false);
        expect(mockInvoke).not.toHaveBeenCalled();

        await wrapper.get("form").trigger("submit");
        await flushPromises();
        expect(mockInvoke).toHaveBeenCalledWith("SaveConfiguration", { box: { bag: { chatAddress: "chat" }, validProperties: ["chatAddress"] } });
    });

    it("keeps the offer from somebody who may not save it", async () => {
        const wrapper = await draw({ isEditable: false, configuration: settings({ ...taken, isChatAddressFree: true }) });

        expect(wrapper.find(offer).exists()).toBe(false);
    });

    it("cannot be emptied, but does not stand in the way of a save where there was none", async () => {
        const wrapper = await draw();
        await wrapper.get(".input-group input").setValue("");
        await wrapper.get("form").trigger("submit");
        await flushPromises();
        expect(mockInvoke).not.toHaveBeenCalled();

        const without = await draw({ configuration: settings({ chatAddress: null }) });
        await without.get("form").trigger("submit");
        await flushPromises();
        expect(mockInvoke).toHaveBeenCalledTimes(1);
    });
});

describe("the links", () => {
    const links = [{ title: "Leaderboard", url: "/leaderboard", iconCssClass: "ti ti-trophy" }, { title: "Feedback", url: "https://example.org/feedback", iconCssClass: null }];
    const titles = (wrapper: VueWrapper): string[] => wrapper.findAll(".chat-configuration-link input[placeholder='Title']").map(one => (one.element as HTMLInputElement).value);
    const save = async (wrapper: VueWrapper): Promise<void> => {
        await wrapper.get("form").trigger("submit");
        await flushPromises();
    };

    it("are added, given an icon and saved, with the profile address, in one save", async () => {
        const wrapper = await draw();
        expect(titles(wrapper)).toEqual([]);

        await press(wrapper, "Add Link");
        await wrapper.get("input[placeholder='Title']").setValue("Leaderboard");
        await wrapper.get("input[placeholder='Address']").setValue("/leaderboard");
        wrapper.getComponent({ name: "IconPicker" }).vm.$emit("update:modelValue", "ti ti-trophy");
        await wrapper.get("input[placeholder=\"Rock's person page\"]").setValue("https://example.org/p/{PersonGuid}");
        await save(wrapper);

        expect(mockInvoke).toHaveBeenCalledWith("SaveConfiguration", {
            box: {
                bag: { viewProfileAddress: "https://example.org/p/{PersonGuid}", menuLinks: [links[0]] },
                validProperties: ["viewProfileAddress", "menuLinks"]
            }
        });
    });

    it("taken out leave the others as they were, and are at most five", async () => {
        const wrapper = await draw({ configuration: settings({ menuLinks: links }) });
        await wrapper.get("[aria-label='Remove link 1']").trigger("click");
        expect(titles(wrapper)).toEqual(["Feedback"]);
        await save(wrapper);
        expect(mockInvoke).toHaveBeenCalledWith("SaveConfiguration", { box: { bag: { menuLinks: [links[1]] }, validProperties: ["menuLinks"] } });

        const full = await draw({ configuration: settings({ menuLinks: Array.from({ length: 5 }, () => links[0]) }) });
        expect(full.findAll("button").some(one => one.text() === "Add Link")).toBe(false);
    });

    it("changed again after a save are saved again", async () => {
        const wrapper = await draw({ configuration: settings({ menuLinks: links }) });
        mockInvoke.mockResolvedValueOnce(ok(settings({ menuLinks: links })));
        await wrapper.findAll("input[placeholder='Title']")[0].setValue("Kudos");
        await save(wrapper);
        await wrapper.findAll("input[placeholder='Title']")[0].setValue("Fame");
        await save(wrapper);

        expect(mockInvoke).toHaveBeenLastCalledWith("SaveConfiguration", { box: { bag: { menuLinks: [{ ...links[0], title: "Fame" }, links[1]] }, validProperties: ["menuLinks"] } });
    });
});

describe("the minimum age", () => {
    it("says its rules behind the field's own help, as every other setting does", async () => {
        const wrapper = await draw();

        expect(wrapper.getComponent(NumberBox).attributes("help") ?? wrapper.getComponent(NumberBox).vm.$attrs.help)
            .toBe("Anyone younger cannot open chat. The lowest you can set is 13. Someone whose birthdate Rock does not know is asked for it first.");
        expect(wrapper.get(".chat-configuration-settings").text()).not.toContain("Anyone younger");
    });

    it("warns about people under 18 for as long as it is under 18", async () => {
        const wrapper = await draw({ configuration: settings({ minimumAge: 15 }) });
        expect(wrapper.get(".chat-configuration-teens").text()).toBe(teenSentence);
        wrapper.getComponent(NumberBox).vm.$emit("update:modelValue", 18);
        await flushPromises();
        expect(wrapper.find(".chat-configuration-teens").exists()).toBe(false);
    });

    it.each([[12, 0], [null, 0], [13, 1]])("changed to %s is saved %s times", async (age, times) => {
        const wrapper = await draw();
        wrapper.getComponent(NumberBox).vm.$emit("update:modelValue", age);
        await flushPromises();
        await wrapper.get("form").trigger("submit");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledTimes(times);
    });

    it.each([12, null])("of %s from before there was a lowest age does not stop another setting from being saved", async minimumAge => {
        const wrapper = await draw({ configuration: settings({ minimumAge }) });
        await wrapper.get("input[type=checkbox]").setValue(false);
        await wrapper.get("form").trigger("submit");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledTimes(1);
        expect(mockInvoke.mock.calls[0][1].box.validProperties).toEqual(["isOpenDirectMessagingAllowed"]);
    });
});

describe("Stream's screen", () => {
    const key = (wrapper: VueWrapper, at: number): ReturnType<VueWrapper["get"]> => wrapper.findAll("input:not([type=checkbox])")[at];

    it("stands in place of everything of Rock Chat", async () => {
        const wrapper = await draw(stream);

        expect(wrapper.find(".chat-configuration-stream").exists()).toBe(true);
        expect(wrapper.find(".tabbed-bar, .chat-configuration-settings, .chat-configuration-attention, .chat-configuration-empty-state").exists()).toBe(false);
        expect((key(wrapper, 0).element as HTMLInputElement).value).toBe("stream-key");
        expect(wrapper.text()).not.toContain("Chat Reports");
    });

    it("saves as it did, and offers Rock Chat only once key and secret are both gone", async () => {
        const wrapper = await draw(stream);
        const save = async (): Promise<void> => {
            await wrapper.get("form").trigger("submit");
            await flushPromises();
        };
        mockInvoke.mockResolvedValue(ok(null));

        await key(wrapper, 0).setValue("");
        await save();
        expect(mockInvoke).toHaveBeenLastCalledWith("SaveChatConfiguration", { bag: { ...stream.streamConfiguration, apiKey: "" } });
        expect(wrapper.text()).toContain("Settings saved successfully.");
        expect(wrapper.text()).not.toContain("Rock Chat can now be set up.");

        await key(wrapper, 1).setValue("");
        await save();
        expect(wrapper.text()).toContain("Rock Chat can now be set up.");
        expect(wrapper.get(".chat-configuration-stream a[href='/admin/connected-services']").text()).toBe("Go to Spark Connected Services");
    });

    it("says why a save was refused, and offers nothing then", async () => {
        const wrapper = await draw({ ...stream, streamConfiguration: { ...stream.streamConfiguration!, apiKey: "", apiSecret: "" } });
        mockInvoke.mockResolvedValue(refused("Not now."));
        await wrapper.get("form").trigger("submit");
        await flushPromises();

        expect(wrapper.text()).toContain("Not now.");
        expect(wrapper.text()).not.toContain("Rock Chat can now be set up.");
    });
});

describe("the screen when it has no settings to show", () => {
    it.each([
        ["config-33-not-set-up", notEnabledSentence, true],
        ["config-34-turned-off", turnedOffSentence, true],
        ["config-35-closing", closingSentence, true],
        ["config-36-unreadable", credentialUnreadableSentence, false]
    ])("%s says why, and leads to where that can be changed", async (name, sentence, isLinkShown) => {
        const wrapper = await draw(scenes.find(scene => scene.name === name)!.config);

        expect(wrapper.get(".chat-configuration-empty-state p").text()).toBe(sentence);
        expect(wrapper.find("a[href='/admin/connected-services']").exists()).toBe(isLinkShown);
        expect(wrapper.find(".tabbed-bar, .chat-configuration-attention").exists()).toBe(false);
    });
});

it.each(scenes)("$name says organization, and never church", async ({ config, press: pressed, answers }) => {
    mockInvoke.mockImplementation((action: string) => action in answers ? Promise.resolve(ok(answers[action])) : new Promise(() => undefined));
    const wrapper = await draw(config);

    for (const text of pressed) {
        await press(wrapper, text);
    }

    expect(wrapper.html().toLowerCase()).not.toContain("church");
});

describe("the points icon and where totals are kept", () => {
    it.each([
        ["a wide picture", 200, 100, { left: 0, top: 24, width: 96, height: 48 }],
        ["a small one", 24, 48, { left: 24, top: 0, width: 48, height: 96 }],
        ["a drawing with no size of its own", 0, 0, { left: 0, top: 0, width: 96, height: 96 }]
    ])("puts %s whole in the middle of the square", (_kind, width, height, place) => {
        expect(placeOnSquare(width, height)).toEqual(place);
    });

    const icon = { value: "c0a1d2e3-0000-4000-8000-000000000009", text: "point.png" };

    it("shows both only while points are on", async () => {
        const wrapper = await draw();
        expect(wrapper.find(".image-uploader, .drop-down").exists()).toBe(false);

        const on = await draw({ configuration: settings({ arePointsEnabled: true, pointsIcon: icon }) });
        expect(stubOf(on, "ImageUploader").props("modelValue")).toEqual(icon);
        expect(stubOf(on, "DropDownList").props("items")).toEqual(totals);
        expect(stubOf(on, "DropDownList").props("modelValue")).toBe(totals[0].value);
    });

    it("saves only the one that changed", async () => {
        const wrapper = await draw({ configuration: settings({ arePointsEnabled: true, pointsIcon: icon }) });

        stubOf(wrapper, "DropDownList").vm.$emit("update:modelValue", totals[1].value);
        await wrapper.get("form").trigger("submit");
        await flushPromises();
        expect(mockInvoke).toHaveBeenLastCalledWith("SaveConfiguration", { box: { bag: { pointsAttribute: totals[1] }, validProperties: ["pointsAttribute"] } });
    });

    it("takes the icon away", async () => {
        const wrapper = await draw({ configuration: settings({ arePointsEnabled: true, pointsIcon: icon }) });

        stubOf(wrapper, "ImageUploader").vm.$emit("update:modelValue", null);
        await wrapper.get("form").trigger("submit");
        await flushPromises();
        expect(mockInvoke).toHaveBeenLastCalledWith("SaveConfiguration", { box: { bag: { pointsIcon: null }, validProperties: ["pointsIcon"] } });
    });
});
