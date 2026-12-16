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
import DropDownList from "@Obsidian/Controls/dropDownList.obs";
import { credentialUnreadableSentence as cardSentence } from "../../../src/Administration/SparkConnectedServices/chatViewModel.partial";
import { credentialUnreadableSentence, hasUnsavedChanges, toBag, toEmptyState, toFormModel } from "../../../src/Communication/Chat/ChatConfiguration/viewModel.partial";

const mockConfig: Record<string, unknown> = { isChatConfigured: true };
const mockInvoke = jest.fn();
const pointsAttributes = [{ text: "Chat Points", value: "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb" }];

jest.mock("@Obsidian/Utility/block", () => ({
    useConfigurationValues: () => mockConfig,
    useInvokeBlockAction: () => mockInvoke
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

function draw(arePointsEnabled: boolean | null, pointsAttributeGuid?: string): ReturnType<typeof mount> {
    mockConfig.isEditable = true;
    mockConfig.configuration = { ...bag(), arePointsEnabled, pointsAttributes, pointsAttributeGuid };
    const slot = { template: "<div><slot /></div>" };

    return mount(ChatConfiguration, {
        global: {
            stubs: {
                Panel: slot, RockForm: slot, NotificationBox: slot, DataViewPicker: true,
                CodeEditor: true, LavaCommandPicker: true, PagePicker: true,
                SectionHeader: true, ChatSyncNowButton: true, RockButton: true
            }
        }
    });
}

function pointsCheckBox(wrapper: ReturnType<typeof draw>): ReturnType<typeof wrapper.get> {
    const control = wrapper.findAllComponents(CheckBox).find(box => box.props("label") === "Chat Points Are Enabled");
    expect(control?.vm.$attrs.help).toContain("Whether people can give each other points in channels.");

    return control!.get("input");
}

describe("Chat Points", () => {
    it("disables a switch that could not be read and explains why", () => {
        const wrapper = draw(null);
        expect(pointsCheckBox(wrapper).attributes("disabled")).toBeDefined();
        expect(wrapper.text()).toContain("could not reach the chat platform");
        expect(wrapper.findComponent(DropDownList).exists()).toBe(false);
        wrapper.unmount();
    });

    it("never silently clears a deleted attribute when saving unrelated settings", async () => {
        const wrapper = draw(true, "dddddddd-dddd-4ddd-8ddd-dddddddddddd");
        await flushPromises();
        expect(wrapper.text()).toContain("no longer available");
        mockInvoke.mockResolvedValueOnce({ isSuccess: true });
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();
        expect(mockInvoke.mock.calls[mockInvoke.mock.calls.length - 1][1].bag).not.toHaveProperty("arePointsEnabled");
        wrapper.unmount();
    });

    it("asks again for existing totals after an unconfirmed resend, then stops", async () => {
        const wrapper = draw(true);
        wrapper.getComponent(DropDownList).vm.$emit("update:modelValue", pointsAttributes[0].value);
        await flushPromises();
        const submit = async (isSuccess: boolean): Promise<void> => {
            mockInvoke.mockResolvedValueOnce({ isSuccess, errorMessage: "Totals did not start. Save again." });
            await wrapper.get(".chat-configuration-settings").trigger("submit");
            await flushPromises();
        };

        await submit(false);
        expect(wrapper.text()).toContain("Totals did not start");
        await submit(true);
        expect(mockInvoke).toHaveBeenLastCalledWith("SaveConfiguration", { bag: expect.objectContaining({
            pointsAttributeGuid: pointsAttributes[0].value, isPointsResendRetry: true
        }) });
        await submit(true);
        expect(mockInvoke.mock.calls[mockInvoke.mock.calls.length - 1][1].bag).not.toHaveProperty("isPointsResendRetry");
        wrapper.unmount();
    });

    it("shows the optional attribute while on and never reports an unconfirmed save", async () => {
        const wrapper = draw(false);
        expect(wrapper.findComponent(DropDownList).exists()).toBe(false);
        await pointsCheckBox(wrapper).setValue(true);
        expect(wrapper.text()).toContain("Points Person Attribute");
        expect(wrapper.getComponent(DropDownList).props("help")).toContain("total");
        expect(wrapper.getComponent(DropDownList).props("items")).toEqual(pointsAttributes);
        mockInvoke.mockResolvedValueOnce({ isSuccess: false, errorMessage: "The chat platform did not confirm Chat Points." });
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();
        expect(mockInvoke).toHaveBeenCalledWith("SaveConfiguration", { bag: expect.objectContaining({ arePointsEnabled: true }) });
        expect(wrapper.text()).toContain("did not confirm");
        expect(wrapper.text()).not.toContain("Settings saved.");

        // A lost answer may have turned points on. Turning them back off must ask again.
        await pointsCheckBox(wrapper).setValue(false);
        mockInvoke.mockResolvedValueOnce({ isSuccess: true });
        await wrapper.get(".chat-configuration-settings").trigger("submit");
        await flushPromises();
        expect(mockInvoke).toHaveBeenLastCalledWith("SaveConfiguration", { bag: expect.objectContaining({ arePointsEnabled: false }) });
        expect(wrapper.text()).toContain("Settings saved.");
        wrapper.unmount();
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
    it("keeps an unavailable switch out of a save and sends only a changed points choice", () => {
        const unavailable = toFormModel(bag());
        expect(unavailable.arePointsEnabled).toBeNull();
        expect(toBag(unavailable)).not.toHaveProperty("arePointsEnabled");

        const saved = toFormModel({ ...bag(), arePointsEnabled: false });
        const form = { ...saved, arePointsEnabled: true };
        expect(hasUnsavedChanges(form, saved)).toBe(true);
        expect(toBag(form, saved)).toMatchObject({ arePointsEnabled: true, pointsAttributeGuid: null });
        const chosen = { ...form, pointsAttributeGuid: "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb" };
        expect(hasUnsavedChanges(chosen, form)).toBe(true);
        expect(toBag(chosen, form).pointsAttributeGuid).toBe(chosen.pointsAttributeGuid);
        expect(toBag(chosen, chosen)).not.toHaveProperty("arePointsEnabled");
        expect(toBag({ ...chosen, arePointsEnabled: false }, chosen).arePointsEnabled).toBe(false);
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
