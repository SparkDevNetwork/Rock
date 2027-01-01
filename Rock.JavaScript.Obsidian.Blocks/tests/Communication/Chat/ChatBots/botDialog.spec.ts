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
// One small dialog makes a bot and edits one: its photo, its name, its description, and who can
// post as it, which opens Rock's own security. New bot opens it empty, who can post naming the
// defaults; Edit opens it filled. A bot needs a name; a refusal from the server shows in the dialog.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import BotDialog from "../../../../src/Communication/Chat/ChatBots/botDialog.partial.obs";
import { BotAnswer, ChatBot } from "../../../../src/Communication/Chat/ChatBots/types.partial";

const chip: ChatBot = { idKey: "b1", name: "Chip", photoUrl: "/chip.png", description: "Rock Solid Church's helper.", isActive: true, canPost: true, canEdit: true, lastPostAt: null, lastPostPreview: null };

function draw(props: Record<string, unknown> = {}): VueWrapper {
    return mount(BotDialog, {
        props: { isOpen: true, bot: null, posterNames: ["Rock Administrators", "Chat Administrators"], canChangeSecurity: false, error: null, isSaving: false, upload: jest.fn(), ...props },
        attachTo: document.body
    });
}

const field = (wrapper: VueWrapper, testId: string): HTMLInputElement => wrapper.get(`[data-testid='${testId}']`).element as HTMLInputElement;

describe("the bot dialog", () => {
    afterEach(() => {
        document.body.innerHTML = "";
    });

    test("opens empty as New bot, asking for each fact, who can post naming the defaults", () => {
        const wrapper = draw();

        expect(wrapper.get(".chat-dialog-title").text()).toBe("New bot");
        expect(wrapper.find("[data-testid='bot-photo'] img").exists()).toBe(false);
        expect(wrapper.get("[data-testid='bot-photo-pick']").text()).toBe("Add photo");
        expect(field(wrapper, "bot-name").value).toBe("");
        expect(field(wrapper, "bot-name").placeholder).toBe("The name members see");
        expect(field(wrapper, "bot-description").placeholder).toBe("What this bot posts about, shown on its card");
        expect(wrapper.get("[data-testid='bot-dialog-posters']").text()).toContain("Who can post as this bot");
        expect(wrapper.get("[data-testid='bot-dialog-posters']").text()).toContain("Rock Administrators, Chat Administrators");
        expect(wrapper.get("[data-testid='dialog-confirm']").text()).toBe("Create");
    });

    test("makes the bot from what was typed", async () => {
        const wrapper = draw();
        await wrapper.get("[data-testid='bot-name']").setValue("  Missions ");
        await wrapper.get("[data-testid='bot-description']").setValue("News from our mission partners.");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");

        expect(wrapper.emitted("save")).toEqual([[{ name: "Missions", description: "News from our mission partners.", isPhotoChanged: false, photoFileGuid: null }]]);
    });

    test("asks for a name before it makes anything", async () => {
        const wrapper = draw();
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");

        expect(wrapper.emitted("save")).toBeUndefined();
        expect(wrapper.text()).toContain("A bot needs a name.");
    });

    test("opens filled as Edit, with the photo to change or remove, and saves", async () => {
        const wrapper = draw({ bot: chip, posterNames: ["Staff", "Chat Administrators"] });

        expect(wrapper.get(".chat-dialog-title").text()).toBe("Edit Chip");
        expect(wrapper.get("[data-testid='bot-photo'] img").attributes("src")).toBe("/chip.png");
        expect(wrapper.get("[data-testid='bot-photo-pick']").text()).toBe("Change photo");
        expect(field(wrapper, "bot-name").value).toBe("Chip");
        expect(field(wrapper, "bot-description").value).toBe("Rock Solid Church's helper.");
        expect(wrapper.get("[data-testid='dialog-confirm']").text()).toBe("Save");

        await wrapper.get("[data-testid='bot-photo-remove']").trigger("click");
        expect(wrapper.find("[data-testid='bot-photo'] img").exists()).toBe(false);
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        expect(wrapper.emitted("save")).toEqual([[{ name: null, description: null, isPhotoChanged: true, photoFileGuid: null }]]);
    });

    // Somebody else may have changed a fact since the dialog opened, so one left alone is not sent.
    test.each([
        ["bot-name", " Front Desk ", { name: "Front Desk", description: null }],
        ["bot-description", "Answers questions", { name: null, description: "Answers questions" }],
        ["bot-description", "", { name: null, description: "" }],
        ["bot-name", " Chip ", { name: null, description: null }]
    ])("saves only what was changed: %s to '%s'", async (testId, typed, facts) => {
        const wrapper = draw({ bot: chip });
        await wrapper.get(`[data-testid='${testId}']`).setValue(typed);
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");

        expect(wrapper.emitted("save")).toEqual([[{ ...facts, isPhotoChanged: false, photoFileGuid: null }]]);
    });

    test("uploads a picked photo and saves it as the new one", async () => {
        const upload = jest.fn(async () => ({ isOk: true, value: "f9" }));
        const wrapper = draw({ bot: chip, upload });
        const input = wrapper.get("[data-testid='bot-photo-file']");
        const file = new File(["x"], "chip.png", { type: "image/png" });
        Object.defineProperty(input.element, "files", { value: [file] });
        await input.trigger("change");
        await flushPromises();

        expect(upload).toHaveBeenCalledWith(file);
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        expect(wrapper.emitted("save")).toEqual([[{ name: null, description: null, isPhotoChanged: true, photoFileGuid: "f9" }]]);
    });

    test("says why a photo could not be uploaded", async () => {
        const upload = jest.fn(async () => ({ isOk: false, reason: "The photo could not be uploaded. Try another one." }));
        const wrapper = draw({ upload });
        const input = wrapper.get("[data-testid='bot-photo-file']");
        Object.defineProperty(input.element, "files", { value: [new File(["x"], "chip.png")] });
        await input.trigger("change");
        await flushPromises();

        expect(wrapper.text()).toContain("The photo could not be uploaded. Try another one.");
    });

    test("opens Rock security from who can post, for someone who may change it", async () => {
        const wrapper = draw({ bot: chip, canChangeSecurity: true });
        expect(wrapper.get("[data-testid='bot-dialog-posters']").text()).toContain("Change");
        expect(wrapper.get("[data-testid='bot-dialog-posters']").text()).not.toContain("creates the bot");
        await wrapper.get("[data-testid='bot-dialog-posters']").trigger("click");
        expect(wrapper.emitted("security")).toHaveLength(1);

        const viewer = draw({ bot: chip, canChangeSecurity: false });
        expect(viewer.get("[data-testid='bot-dialog-posters']").element.tagName).not.toBe("BUTTON");
    });

    // Rock's security holds rules for a bot that exists, so the row says it makes the bot first.
    test("makes a new bot from what was typed before who can post is changed, once it has a name", async () => {
        const wrapper = draw({ canChangeSecurity: true });
        const row = wrapper.get("[data-testid='bot-dialog-posters']");
        expect(row.text()).toContain("Rock Administrators, Chat Administrators. Change creates the bot first.");

        await row.trigger("click");
        expect(wrapper.emitted("security")).toBeUndefined();
        expect(wrapper.text()).toContain("A bot needs a name.");

        await wrapper.get("[data-testid='bot-name']").setValue("Missions");
        await row.trigger("click");
        expect(wrapper.emitted("security")).toEqual([[{ name: "Missions", description: "", isPhotoChanged: false, photoFileGuid: null }]]);
        expect(wrapper.emitted("save")).toBeUndefined();
    });

    test("shows the server's refusal in the dialog", () => {
        expect(draw({ error: "A bot named Chip already exists." }).get("[data-testid='bot-dialog-error']").text()).toContain("A bot named Chip already exists.");
    });

    test("cancels", async () => {
        const wrapper = draw();
        await wrapper.get("[data-testid='dialog-cancel']").trigger("click");
        expect(wrapper.emitted("close")).toHaveLength(1);
    });

    // A press while the photo is still uploading would make the bot without it, and a press while
    // the save is out would make a second bot, so Create is held through both.
    test("holds Create while the photo uploads and while the save is out", async () => {
        let finish: (value: unknown) => void = () => undefined;
        const upload = jest.fn(() => new Promise(resolve => finish = resolve));
        const wrapper = draw({ upload });
        await wrapper.get("[data-testid='bot-name']").setValue("Missions");
        const input = wrapper.get("[data-testid='bot-photo-file']");
        Object.defineProperty(input.element, "files", { value: [new File(["x"], "missions.png", { type: "image/png" })] });
        await input.trigger("change");

        expect(wrapper.get("[data-testid='dialog-confirm']").attributes("aria-busy")).toBe("true");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        expect(wrapper.emitted("save")).toBeUndefined();

        finish({ isOk: true, value: "f9" });
        await flushPromises();
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        expect(wrapper.emitted("save")).toEqual([[{ name: "Missions", description: "", isPhotoChanged: true, photoFileGuid: "f9" }]]);

        await wrapper.setProps({ isSaving: true });
        expect(wrapper.get("[data-testid='dialog-confirm']").attributes("aria-busy")).toBe("true");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        expect(wrapper.emitted("save")).toHaveLength(1);
    });

    // Who can post makes the new bot first, so it waits for what Create waits for, and shows it.
    test("shows who can post held on a new bot while the photo uploads and while the save is out", async () => {
        let finish: (value: unknown) => void = () => undefined;
        const upload = jest.fn(() => new Promise(resolve => finish = resolve));
        const wrapper = draw({ canChangeSecurity: true, upload });
        const row = wrapper.get("[data-testid='bot-dialog-posters']");
        await wrapper.get("[data-testid='bot-name']").setValue("Missions");
        expect(row.attributes("aria-busy")).toBeUndefined();

        const input = wrapper.get("[data-testid='bot-photo-file']");
        Object.defineProperty(input.element, "files", { value: [new File(["x"], "missions.png", { type: "image/png" })] });
        await input.trigger("change");
        expect(row.attributes("aria-busy")).toBe("true");
        await row.trigger("click");
        expect(wrapper.emitted("security")).toBeUndefined();

        finish({ isOk: true, value: "f9" });
        await flushPromises();
        expect(row.attributes("aria-busy")).toBeUndefined();

        await wrapper.setProps({ isSaving: true });
        expect(row.attributes("aria-busy")).toBe("true");
        await row.trigger("click");
        expect(wrapper.emitted("security")).toBeUndefined();

        await wrapper.setProps({ isSaving: false });
        await row.trigger("click");
        expect(wrapper.emitted("security")).toEqual([[{ name: "Missions", description: "", isPhotoChanged: true, photoFileGuid: "f9" }]]);
    });

    // Rock's security for a bot that exists needs nothing from the dialog, so it opens meanwhile.
    test("never holds who can post on a bot that exists", async () => {
        const wrapper = draw({ bot: chip, canChangeSecurity: true, isSaving: true });
        const row = wrapper.get("[data-testid='bot-dialog-posters']");

        expect(row.attributes("aria-busy")).toBeUndefined();
        await row.trigger("click");
        expect(wrapper.emitted("security")).toEqual([[null]]);
    });
});

// A browser says nothing when the file chosen is the one its field holds already.
test.each(["a refused upload", "Remove"])("the same photo can be chosen again after %s", async after => {
    const upload = jest.fn(async (): Promise<BotAnswer<string>> => ({ isOk: true, value: "f9" }));
    if (after === "a refused upload") {
        upload.mockResolvedValueOnce({ isOk: false, reason: "The photo could not be uploaded. Try another one." });
    }
    const w = draw({ upload });
    const input = field(w, "bot-photo-file");
    const photo = new File(["photo"], "a.png", { type: "image/png" });
    // what the field holds, as a browser keeps it until the page clears it
    let held = "";
    Object.defineProperty(input, "value", { configurable: true, get: () => held, set: (value: string) => held = value });
    Object.defineProperty(input, "files", { configurable: true, get: () => held ? [photo] : [] });
    const choose = async (): Promise<void> => {
        if (held !== photo.name) {
            held = photo.name;
            input.dispatchEvent(new Event("change"));
        }
        await flushPromises();
        await new Promise(resolve => setTimeout(resolve, 50));
    };

    await choose();
    if (after === "Remove") {
        await w.get("[data-testid='bot-photo-remove']").trigger("click");
    }
    await choose();

    expect(upload).toHaveBeenCalledTimes(2);
    expect(w.find("[data-testid='bot-photo-error']").exists()).toBe(false);
    expect(w.find("[data-testid='bot-photo-remove']").exists()).toBe(true);
});
