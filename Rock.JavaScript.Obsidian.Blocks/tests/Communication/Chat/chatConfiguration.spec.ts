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
import { flushPromises, mount, shallowMount } from "@vue/test-utils";
import ChatConfiguration from "../../../src/Communication/Chat/chatConfiguration.obs";
import CheckBox from "@Obsidian/Controls/checkBox.obs";
import { credentialUnreadableSentence as cardSentence } from "../../../src/Administration/SparkConnectedServices/chatViewModel.partial";
import { anotherDatabaseSentences, credentialUnreadableSentence, hasUnsavedChanges, restoredQuestion, restoredSentences, rockMovedQuestion, toEmptyState, toFormModel, toSaveBox } from "../../../src/Communication/Chat/ChatConfiguration/viewModel.partial";

const mockConfig: Record<string, unknown> = { isChatConfigured: true };
const mockInvoke = jest.fn();
jest.mock("@Obsidian/Utility/block", () => ({
    useConfigurationValues: () => mockConfig,
    useInvokeBlockAction: () => mockInvoke
}));

const mockPost = jest.fn();
jest.mock("@Obsidian/Utility/http", () => ({
    ...jest.requireActual("@Obsidian/Utility/http"),
    useHttp: () => ({ post: mockPost })
}));

const mockConfirm = jest.fn();
jest.mock("@Obsidian/Utility/dialogs", () => ({
    confirm: (message: string) => mockConfirm(message)
}));

describe("chat configuration access", () => {
    it.each([false, undefined, true])("only enables changes with edit permission (%s)", async isEditable => {
        mockConfig.isEditable = isEditable;
        mockInvoke.mockResolvedValue({ isSuccess: true });
        mockInvoke.mockClear();
        const wrapper = shallowMount(ChatConfiguration, {
            global: {
                renderStubDefaultSlot: true,
                stubs: {
                    Panel: { template: "<div><slot /></div>" },
                    RockForm: { template: "<form @submit.prevent='$emit(\"submit\")'><slot /></form>", emits: ["submit"] },
                    RockButton: { template: "<button><slot /></button>" },
                    CheckBox: { template: "<input type='checkbox'>" }
                }
            }
        });
        expect(wrapper.find("button[type=submit]").exists()).toBe(isEditable === true);
        expect(wrapper.get("input").element.disabled).toBe(!isEditable);
        await wrapper.get("form").trigger("submit");
        expect(mockInvoke).toHaveBeenCalledTimes(isEditable ? 1 : 0);
        wrapper.unmount();
    });
});

/** Every setting the save can send, as it sends it. */
function toBag(form: ReturnType<typeof toFormModel>): ReturnType<typeof toSaveBox>["bag"] {
    return toSaveBox(form, form, Object.keys(form)).bag;
}

function draw(arePointsEnabled: boolean | null, isEditable = true, settings: Record<string, unknown> = {}, isCommandPickerReal = false): ReturnType<typeof mount> {
    mockConfig.isEditable = isEditable;
    mockConfig.configuration = { ...bag(), arePointsEnabled, ...settings };
    const slot = { template: "<div><slot /></div>" };

    return mount(ChatConfiguration, {
        global: {
            stubs: {
                Panel: slot, RockForm: slot, NotificationBox: slot, DataViewPicker: true,
                CodeEditor: true, LavaCommandPicker: !isCommandPickerReal, PagePicker: true,
                SectionHeader: true, ChatSyncNowButton: true, RockButton: true
            }
        }
    });
}

function pointsCheckBox(wrapper: ReturnType<typeof draw>): ReturnType<typeof wrapper.get> {
    const control = wrapper.findAllComponents(CheckBox).find(box => box.props("label") === "Chat Points Are Enabled");
    expect(control?.vm.$attrs.help).toContain('Each person\'s total is also kept in the Person attribute "Chat Points" for reports.');
    expect(control?.vm.$attrs.help).toContain("Whether people can give each other points in channels.");

    return control!.get("input");
}

it("calls a person's own settings by the name chat's window has", () => {
    const wrapper = draw(true);
    const missedEmails = wrapper.findAllComponents(CheckBox).find(box => box.props("label") === "Missed Message Emails Are Enabled");
    const helps = [missedEmails?.vm.$attrs.help, wrapper.get("page-picker-stub").attributes("help")];
    helps.forEach(help => {
        expect(help).toContain("Settings in chat");
        expect(help).not.toContain("Chat settings");
    });
    wrapper.unmount();
});

describe("a Rock on another database than chat was turned on for", () => {
    function drawPaused(mayConfirmRock: boolean, isOnAnotherDatabase: boolean = true): ReturnType<typeof mount> {
        Object.assign(mockConfig, { isEditable: true, mayConfirmRock, isChatConfigured: false, isOnAnotherDatabase });
        const slot = { template: "<div><slot /></div>" };

        return mount(ChatConfiguration, {
            global: { stubs: { Panel: slot, NotificationBox: slot, RockButton: { template: "<button><slot /></button>" } } }
        });
    }

    afterEach(() => {
        Object.assign(mockConfig, { isChatConfigured: true, isOnAnotherDatabase: false, isRestoredFromBackup: false });
    });

    it("says that nothing is sent, in place of the settings and of the way to turn chat on", () => {
        const wrapper = drawPaused(true);
        anotherDatabaseSentences.forEach(sentence => expect(wrapper.text()).toContain(sentence));
        expect(wrapper.find(".chat-configuration-settings").exists()).toBe(false);
        expect(wrapper.text()).not.toContain("Go to Spark Connected Services");
        wrapper.unmount();
    });

    it("lets a Rock administrator say that Rock moved, and says so when that fails", async () => {
        const wrapper = drawPaused(true);
        mockInvoke.mockClear();
        mockInvoke.mockResolvedValueOnce({ isSuccess: false, errorMessage: "Not now." });
        mockConfirm.mockResolvedValueOnce(true);
        await wrapper.get("button").trigger("click");
        await flushPromises();
        expect(mockInvoke).toHaveBeenCalledWith("ConfirmRockMoved");
        expect(wrapper.text()).toContain("Not now.");
        wrapper.unmount();
    });

    it("asks first, and does nothing when the answer is no", async () => {
        const wrapper = drawPaused(true);
        mockInvoke.mockClear();
        mockConfirm.mockResolvedValueOnce(false);
        await wrapper.get("button").trigger("click");
        await flushPromises();
        expect(mockConfirm).toHaveBeenCalledWith(rockMovedQuestion);
        expect(mockInvoke).not.toHaveBeenCalled();
        wrapper.unmount();
    });

    it("says what is true of a Rock restored from a backup, and asks that question instead", async () => {
        Object.assign(mockConfig, { isRestoredFromBackup: true });
        const wrapper = drawPaused(true, false);
        restoredSentences.forEach(sentence => expect(wrapper.text()).toContain(sentence));
        expect(wrapper.text()).not.toContain(anotherDatabaseSentences[0]);
        mockConfirm.mockResolvedValueOnce(false);
        await wrapper.get("button").trigger("click");
        await flushPromises();
        expect(mockConfirm).toHaveBeenCalledWith(restoredQuestion);
        wrapper.unmount();
    });

    it("offers no button to someone who may only edit the settings", () => {
        const wrapper = drawPaused(false);
        expect(wrapper.find("button").exists()).toBe(false);
        expect(wrapper.text()).toContain("A Rock administrator can do this.");
        wrapper.unmount();
    });
});

describe("Chat Points", () => {
    it("keeps the switch from someone who may only view the settings", () => {
        const wrapper = draw(true, false);
        expect(pointsCheckBox(wrapper).attributes("disabled")).toBeDefined();
        wrapper.unmount();
    });

    it("disables a switch that could not be read and lets other settings save", async () => {
        const wrapper = draw(null);
        expect(pointsCheckBox(wrapper).attributes("disabled")).toBeDefined();
        expect(wrapper.text()).toContain("could not reach the chat platform");
        mockInvoke.mockResolvedValueOnce({ isSuccess: true });
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();
        expect(mockInvoke.mock.calls[mockInvoke.mock.calls.length - 1][1].box.bag).not.toHaveProperty("arePointsEnabled");
        wrapper.unmount();
    });

    it("offers only the checkbox and never reports an unconfirmed save", async () => {
        const wrapper = draw(false);
        const labels = wrapper.findAll(".control-label").map(label => label.text());
        await pointsCheckBox(wrapper).setValue(true);
        expect(wrapper.findAll(".control-label").map(label => label.text())).toEqual(labels);
        mockInvoke.mockResolvedValueOnce({ isSuccess: false, errorMessage: "The chat platform did not confirm Chat Points." });
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();
        expect(mockInvoke).toHaveBeenCalledWith("SaveConfiguration", { box: { bag: { arePointsEnabled: true }, validProperties: ["arePointsEnabled"] } });
        expect(wrapper.text()).toContain("did not confirm");
        expect(wrapper.text()).not.toContain("Settings saved.");

        // A lost answer may have turned points on. Turning them back off must ask again.
        await pointsCheckBox(wrapper).setValue(false);
        mockInvoke.mockResolvedValueOnce({ isSuccess: true });
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();
        expect(mockInvoke).toHaveBeenLastCalledWith("SaveConfiguration", { box: { bag: { arePointsEnabled: false }, validProperties: ["arePointsEnabled"] } });
        expect(wrapper.text()).toContain("Settings saved.");
        wrapper.unmount();
    });
});

describe("AI May Connect to Chat", () => {
    const aiBox = (wrapper: ReturnType<typeof draw>): ReturnType<typeof wrapper.get> => wrapper.findAllComponents(CheckBox)
        .find(box => box.props("label") === "AI May Connect to Chat")!.get("input");

    it("is off for a church that never chose, and saved as it is turned on", async () => {
        const wrapper = draw(false);
        expect((aiBox(wrapper).element as HTMLInputElement).checked).toBe(false);

        await aiBox(wrapper).setValue(true);
        mockInvoke.mockResolvedValueOnce({ isSuccess: true });
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();

        expect(mockInvoke).toHaveBeenLastCalledWith("SaveConfiguration", { box: { bag: { isAiConnectionAllowed: true }, validProperties: ["isAiConnectionAllowed"] } });
        wrapper.unmount();
    });

    it("keeps the switch from someone who may only view the settings", () => {
        const wrapper = draw(false, false);
        expect(aiBox(wrapper).attributes("disabled")).toBeDefined();
        wrapper.unmount();
    });
});

describe("a page opened before somebody else saved", () => {
    const othersChanged = "Other settings were changed since you opened this page; they are shown now.";
    const box = (wrapper: ReturnType<typeof draw>, label: string): ReturnType<typeof wrapper.get> => wrapper.findAllComponents(CheckBox)
        .find(control => control.props("label") === label)!.get("input");
    const isOn = (wrapper: ReturnType<typeof draw>, label: string): boolean => (box(wrapper, label).element as HTMLInputElement).checked;

    async function save(wrapper: ReturnType<typeof draw>, stored?: Record<string, unknown>): Promise<unknown> {
        mockInvoke.mockClear();
        mockInvoke.mockResolvedValueOnce({ isSuccess: true, data: stored });
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();
        expect(mockInvoke).toHaveBeenCalledWith("SaveConfiguration", expect.anything());
        return mockInvoke.mock.calls[0][1].box;
    }

    it("sends only its own change, shows the AI switch somebody turned off, and says so", async () => {
        const wrapper = draw(true, true, { isAiConnectionAllowed: true });
        expect(isOn(wrapper, "AI May Connect to Chat")).toBe(true);
        await box(wrapper, "GIFs Are Enabled").setValue(false);

        const stored = { ...bag(), arePointsEnabled: false, areGifsEnabled: false, isAiConnectionAllowed: false };
        expect(await save(wrapper, stored)).toEqual({ bag: { areGifsEnabled: false }, validProperties: ["areGifsEnabled"] });
        expect(isOn(wrapper, "AI May Connect to Chat")).toBe(false);
        expect(isOn(wrapper, "Chat Points Are Enabled")).toBe(false);
        expect(isOn(wrapper, "GIFs Are Enabled")).toBe(false);
        expect(wrapper.text()).toContain(othersChanged);

        // What was just shown is where the next save starts from.
        expect(await save(wrapper, stored)).toEqual({ bag: {}, validProperties: [] });
        expect(wrapper.text()).toContain("Settings saved.");
        expect(wrapper.text()).not.toContain(othersChanged);
        wrapper.unmount();
    });

    it("says nothing of others when only its own settings moved, or Rock tidied what it sent", async () => {
        const wrapper = draw(true, true, { profileCardLavaTemplate: "x" });
        wrapper.findComponent({ name: "CodeEditor" }).vm.$emit("update:modelValue", "   ");

        expect(await save(wrapper, { ...bag(), arePointsEnabled: true, profileCardLavaTemplate: null }))
            .toEqual({ bag: { profileCardLavaTemplate: "   " }, validProperties: ["profileCardLavaTemplate"] });
        expect(wrapper.text()).toContain("Settings saved.");
        expect(wrapper.text()).not.toContain(othersChanged);
        wrapper.unmount();
    });

    it("does not take Chat Points going unread for a change", async () => {
        const wrapper = draw(true);
        await box(wrapper, "GIFs Are Enabled").setValue(false);
        await save(wrapper, { ...bag(), arePointsEnabled: null, areGifsEnabled: false });

        expect(wrapper.text()).toContain("could not reach the chat platform");
        expect(box(wrapper, "Chat Points Are Enabled").attributes("disabled")).toBeDefined();
        expect(wrapper.text()).not.toContain(othersChanged);

        // Drawn unchecked, but no save may turn points off for it.
        expect(await save(wrapper)).toEqual({ bag: {}, validProperties: [] });
        wrapper.unmount();
    });

    it("locks every switch while a save is on its way, so its answer takes no edit away", async () => {
        const wrapper = draw(true);
        mockInvoke.mockReturnValueOnce(new Promise(() => undefined));
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();

        expect(wrapper.findAll("input[type=checkbox]").map(input => input.attributes("disabled") !== undefined)).not.toContain(false);
        wrapper.unmount();
    });

    /** Saves against settings that take the named ones, as Rock does, and answers as told. */
    async function saveTo(wrapper: ReturnType<typeof draw>, stored: Record<string, unknown>, answer?: () => unknown): Promise<string[]> {
        mockInvoke.mockClear();
        mockInvoke.mockImplementationOnce(async (_action, { box: sent }) => {
            sent.validProperties.forEach((name: string) => stored[name] = sent.bag[name]);
            return answer ? answer() : { isSuccess: true, statusCode: 200, data: { ...stored } };
        });
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();
        return mockInvoke.mock.calls[0][1].box.validProperties;
    }

    it.each([
        ["no answer", () => ({ isSuccess: false, statusCode: 0, errorMessage: null })],
        ["a fault", () => ({ isSuccess: false, statusCode: 504, errorMessage: "Gateway Timeout" })],
        ["a lost call", () => { throw new Error("lost"); }],
        ["a page in the answer's place", () => ({ isSuccess: true, statusCode: 200, data: "<html></html>" })]
    ])("sends again what a save with %s may have stored, though it was put back", async (_name, answer) => {
        const stored = { ...bag(), arePointsEnabled: false, isAiConnectionAllowed: false };
        const wrapper = draw(false, true, stored);
        await box(wrapper, "AI May Connect to Chat").setValue(true);
        await saveTo(wrapper, stored, answer);
        expect(stored.isAiConnectionAllowed).toBe(true);
        expect(wrapper.text()).not.toContain("Settings saved.");
        expect(isOn(wrapper, "GIFs Are Enabled")).toBe(true);

        // Twice unanswered is still unanswered.
        await box(wrapper, "AI May Connect to Chat").setValue(false);
        expect(await saveTo(wrapper, stored, answer)).toEqual(["isAiConnectionAllowed"]);
        expect(await saveTo(wrapper, stored)).toEqual(["isAiConnectionAllowed"]);
        expect(stored.isAiConnectionAllowed).toBe(false);
        expect(isOn(wrapper, "AI May Connect to Chat")).toBe(false);
        expect(wrapper.text()).toContain("Settings saved.");
        expect(wrapper.text()).not.toContain(othersChanged);

        expect(await saveTo(wrapper, stored)).toEqual([]);
        wrapper.unmount();
    });

    it("marks nothing for a save Rock refused, and forgets nothing an earlier one left unanswered", async () => {
        const refused = (): unknown => ({ isSuccess: false, statusCode: 403, errorMessage: "You are not authorized to change these settings." });
        const wrapper = draw(false, true, { isAiConnectionAllowed: false });
        await box(wrapper, "GIFs Are Enabled").setValue(false);
        await saveTo(wrapper, {}, refused);
        expect(wrapper.text()).toContain("You are not authorized");
        await box(wrapper, "GIFs Are Enabled").setValue(true);
        expect(await saveTo(wrapper, {}, () => ({ isSuccess: false, statusCode: 0 }))).toEqual([]);

        await box(wrapper, "AI May Connect to Chat").setValue(true);
        await saveTo(wrapper, {}, () => ({ isSuccess: false, statusCode: 0 }));
        await box(wrapper, "AI May Connect to Chat").setValue(false);
        expect(await saveTo(wrapper, {}, refused)).toEqual(["isAiConnectionAllowed"]);
        expect(await saveTo(wrapper, {}, refused)).toEqual(["isAiConnectionAllowed"]);
        wrapper.unmount();
    });

    it("sends the template's Lava commands as the editor checks and clears them", async () => {
        const command = (value: string): unknown => ({ value, text: value });
        mockPost.mockResolvedValue({ isSuccess: true, data: [command("RockEntity"), command("Sql")] });
        const stored = { ...bag(), arePointsEnabled: false };
        const wrapper = draw(false, true, stored, true);
        await flushPromises();
        expect(await saveTo(wrapper, stored)).toEqual([]);

        await wrapper.get("input[value=Sql]").setValue(true);
        await flushPromises();
        expect(await saveTo(wrapper, stored)).toEqual(["profileCardEnabledLavaCommands"]);
        expect(stored.profileCardEnabledLavaCommands).toEqual([command("RockEntity"), command("Sql")]);

        await wrapper.get("input[value=Sql]").setValue(false);
        await wrapper.get("input[value=RockEntity]").setValue(false);
        await flushPromises();
        expect(await saveTo(wrapper, stored)).toEqual(["profileCardEnabledLavaCommands"]);
        expect(stored.profileCardEnabledLavaCommands).toEqual([]);
        wrapper.unmount();
    });

    it("clears a setting by naming it, since nothing in its place would read as not sent", () => {
        const saved = toFormModel(bag());

        expect(toSaveBox({ ...saved, minimumAge: null, chatPage: null }, saved))
            .toEqual({ bag: { minimumAge: null, chatPage: null }, validProperties: ["minimumAge", "chatPage"] });
    });
});

function bag(): Record<string, unknown> {
    return {
        areChatProfilesVisible: true,
        isOpenDirectMessagingAllowed: false,
        minimumAge: 13,
        directMessageAccessDataView: { value: "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb", text: "Members" },
        chatBadgeDataViews: [{ value: "cccccccc-cccc-4ccc-8ccc-cccccccccccc", text: "Staff" }],
        profileCardLavaTemplate: "{{ Person | Groups }}",
        profileCardEnabledLavaCommands: [{ value: "RockEntity", text: "RockEntity" }],
        areGifsEnabled: true,
        isMissedEmailEnabled: true,
        chatPage: { page: { value: "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", text: "Chat" } },
        missedEmailStatus: { heading: "Last run 9:41 AM:", message: "3 claimed: 3 sent.", isWarning: false },
        areLinkPreviewsEnabled: true,
        projectUrl: "https://example.supabase.co",
        publishableKey: "sb_publishable_test",
        tenantId: "11111111-1111-4111-8111-111111111111",
        kid: "platform-kid-1",
        isChurchKeyPresent: true
    };
}

describe("chatConfiguration view model", () => {
    it("omits an unavailable switch and sends it only when it was changed here", () => {
        const unavailable = toFormModel(bag());
        expect(unavailable.arePointsEnabled).toBeNull();
        expect(toBag(unavailable)).not.toHaveProperty("arePointsEnabled");

        const saved = toFormModel({ ...bag(), arePointsEnabled: false });
        const form = { ...saved, arePointsEnabled: true };
        expect(hasUnsavedChanges(form, saved)).toBe(true);
        expect(toSaveBox(form, saved)).toEqual({ bag: { arePointsEnabled: true }, validProperties: ["arePointsEnabled"] });
        // The page may have been opened before somebody turned them off, and Rock restores a
        // missing report attribute itself.
        expect(toSaveBox(form, form)).toEqual({ bag: {}, validProperties: [] });
        expect(toSaveBox(saved, form)).toEqual({ bag: { arePointsEnabled: false }, validProperties: ["arePointsEnabled"] });
    });

    it("shows every church owned setting the box carried", () => {
        const form = toFormModel(bag());

        expect(form.areChatProfilesVisible).toBe(true);
        expect(form.isOpenDirectMessagingAllowed).toBe(false);
        expect(form.minimumAge).toBe(13);
        expect(form.directMessageAccessDataView?.value).toBe("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
        expect(form.chatBadgeDataViews).toHaveLength(1);
        expect(form.profileCardLavaTemplate).toBe("{{ Person | Groups }}");
        expect(form.profileCardEnabledLavaCommands.map(item => item.value)).toEqual(["RockEntity"]);
        expect(form.areGifsEnabled).toBe(true);
    });

    it("shows the missed chat email switch and the chat page the box carried", () => {
        const form = toFormModel({ ...bag(), isMissedEmailEnabled: false });

        expect(form.isMissedEmailEnabled).toBe(false);
        expect(form.chatPage?.page?.value).toBe("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        expect(toFormModel({ ...bag(), chatPage: null }).chatPage).toBeNull();
    });

    // The server sends the switch as stored, on unless the church turned it off.
    it("starts the missed chat email switch on where the box carried none", () => {
        expect(toFormModel({ ...bag(), isMissedEmailEnabled: undefined }).isMissedEmailEnabled).toBe(true);
    });

    it("sends the missed chat email switch and the chat page as edited", () => {
        const form = toFormModel(bag());
        form.isMissedEmailEnabled = false;
        form.chatPage = { page: { value: "ffffffff-ffff-4fff-8fff-ffffffffffff", text: "Chat Two" } };

        const sent = toBag(form);

        expect(sent.isMissedEmailEnabled).toBe(false);
        expect(sent.chatPage?.page?.value).toBe("ffffffff-ffff-4fff-8fff-ffffffffffff");
    });

    // The status line is the server's, read only; it is shown from the box and never sent back.
    it("keeps the missed chat email status out of the form and the save", () => {
        expect((toFormModel(bag()) as Record<string, unknown>).missedEmailStatus).toBeUndefined();
        expect((toBag(toFormModel(bag())) as Record<string, unknown>).missedEmailStatus).toBeUndefined();
    });

    it("starts a church that never chose with GIFs off", () => {
        expect(toFormModel({ ...bag(), areGifsEnabled: undefined }).areGifsEnabled).toBe(false);
    });

    it("saves the GIF switch as it was toggled", () => {
        const form = toFormModel(bag());
        form.areGifsEnabled = false;

        expect(toBag(form).areGifsEnabled).toBe(false);
    });

    it("shows the link preview switch the box carried, and starts a church that never chose with it off", () => {
        expect(toFormModel(bag()).areLinkPreviewsEnabled).toBe(true);
        expect(toFormModel({ ...bag(), areLinkPreviewsEnabled: undefined }).areLinkPreviewsEnabled).toBe(false);
    });

    it("saves the link preview switch as it was toggled, and counts the toggle as an unsaved edit", () => {
        const saved = toFormModel(bag());
        const form = toFormModel(bag());
        form.areLinkPreviewsEnabled = false;

        expect(hasUnsavedChanges(form, saved)).toBe(true);
        expect(toBag(form).areLinkPreviewsEnabled).toBe(false);
    });

    it("starts a church with no profile card template on a blank one with no commands", () => {
        const form = toFormModel({ ...bag(), profileCardLavaTemplate: null, profileCardEnabledLavaCommands: null });

        expect(form.profileCardLavaTemplate).toBe("");
        expect(form.profileCardEnabledLavaCommands).toEqual([]);
    });

    it("sends every church owned setting back, edits included", () => {
        const form = toFormModel(bag());
        form.areChatProfilesVisible = false;
        form.minimumAge = 16;
        form.chatBadgeDataViews = [];
        form.profileCardLavaTemplate = "<p>{{ Person.NickName }}</p>";
        form.profileCardEnabledLavaCommands = [];

        const sent = toBag(form);

        expect(sent.profileCardLavaTemplate).toBe("<p>{{ Person.NickName }}</p>");
        expect(sent.profileCardEnabledLavaCommands).toHaveLength(0);

        expect(sent.areChatProfilesVisible).toBe(false);
        expect(sent.minimumAge).toBe(16);
        expect(sent.chatBadgeDataViews).toHaveLength(0);
        expect(sent.isOpenDirectMessagingAllowed).toBe(false);
        expect(sent.directMessageAccessDataView?.value).toBe("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    });

    it("keeps the platform issued half out of the form altogether", () => {
        const form = toFormModel(bag()) as Record<string, unknown>;

        for (const name of ["projectUrl", "publishableKey", "tenantId", "kid"]) {
            expect(form[name]).toBeUndefined();
        }
    });

    it("sends back nothing the server did not ask it to own", () => {
        const sent = toBag(toFormModel(bag())) as Record<string, unknown>;

        expect(Object.keys(sent).sort()).toEqual([
            "areChatProfilesVisible",
            "areGifsEnabled",
            "areLinkPreviewsEnabled",
            "chatBadgeDataViews",
            "chatPage",
            "directMessageAccessDataView",
            "isAiConnectionAllowed",
            "isMissedEmailEnabled",
            "isOpenDirectMessagingAllowed",
            "minimumAge",
            "profileCardEnabledLavaCommands",
            "profileCardLavaTemplate"
        ]);
    });

    it("never carries a signing key in either direction", () => {
        const form = JSON.stringify(toFormModel(bag()));
        const sent = JSON.stringify(toBag(toFormModel(bag())));

        for (const shape of [form, sent]) {
            expect(shape).not.toContain("privateKey");
            expect(shape).not.toContain("\"d\"");
        }
    });
});

describe("chatConfiguration unsaved edits", () => {
    it("reads as saved when the form matches what was loaded", () => {
        expect(hasUnsavedChanges(toFormModel(bag()), toFormModel(bag()))).toBe(false);
    });

    it("reads as unsaved after an edit to any setting the form owns", () => {
        const saved = toFormModel(bag());
        const edits: Array<(form: ReturnType<typeof toFormModel>) => void> = [
            form => { form.areChatProfilesVisible = false; },
            form => { form.isOpenDirectMessagingAllowed = true; },
            form => { form.minimumAge = 16; },
            form => { form.minimumAge = null; },
            form => { form.directMessageAccessDataView = null; },
            form => { form.directMessageAccessDataView = { value: "dddddddd-dddd-4ddd-8ddd-dddddddddddd", text: "Leaders" }; },
            form => { form.chatBadgeDataViews = []; },
            form => { form.chatBadgeDataViews = [...form.chatBadgeDataViews, { value: "eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee", text: "Elders" }]; },
            form => { form.profileCardLavaTemplate = ""; },
            form => { form.areGifsEnabled = false; },
            form => { form.isMissedEmailEnabled = false; },
            form => { form.isAiConnectionAllowed = true; },
            form => { form.chatPage = null; },
            form => { form.chatPage = { page: { value: "ffffffff-ffff-4fff-8fff-ffffffffffff", text: "Chat Two" } }; },
            form => { form.profileCardEnabledLavaCommands = [...form.profileCardEnabledLavaCommands, { value: "Sql", text: "Sql" }]; }
        ];

        for (const edit of edits) {
            const form = toFormModel(bag());
            edit(form);

            expect(hasUnsavedChanges(form, saved)).toBe(true);
        }
    });

    it("reads as saved again once the edited form is what was saved", () => {
        const form = toFormModel(bag());
        form.minimumAge = 16;
        form.chatBadgeDataViews = [];

        const saved = toFormModel(toBag(form));

        expect(hasUnsavedChanges(form, saved)).toBe(false);
    });

    it("does not count a picker's label as an edit, since only the identifier is stored", () => {
        const form = toFormModel(bag());
        form.directMessageAccessDataView = { value: "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb", text: "" };

        expect(hasUnsavedChanges(form, toFormModel(bag()))).toBe(false);

        const page = toFormModel(bag());
        page.chatPage = { page: { value: "aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", text: "" } };

        expect(hasUnsavedChanges(page, toFormModel(bag()))).toBe(false);
    });
});

describe("chat configuration when chat cannot run here", () => {
    it("points at Connected Services when chat was never enabled", () => {
        const state = toEmptyState({ isCredentialUnreadable: false });

        expect(state.isConnectedServicesLinkShown).toBe(true);
        expect(state.message).not.toBe(credentialUnreadableSentence);
        expect(toEmptyState(null).isConnectedServicesLinkShown).toBe(true);
    });

    it("says the credentials cannot be read, and does not point back at the card, when chat was enabled", () => {
        // The card has nothing to offer this organization, so pointing at it is a loop.
        const state = toEmptyState({ isCredentialUnreadable: true });

        expect(state.message).toBe(credentialUnreadableSentence);
        expect(state.isConnectedServicesLinkShown).toBe(false);
    });

    it("says the same one sentence as the Connected Services card, naming Spark as the contact", () => {
        expect(credentialUnreadableSentence).toBe(cardSentence);
        expect(credentialUnreadableSentence).toContain("Spark");
        // A semicolon joins two clauses of one sentence; only a full stop, question or exclamation ends one.
        expect(credentialUnreadableSentence.split(/[.!?]\s/).length).toBe(1);
    });
});
