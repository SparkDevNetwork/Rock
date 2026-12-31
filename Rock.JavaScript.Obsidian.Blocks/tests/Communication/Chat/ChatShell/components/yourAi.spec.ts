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
// "Your AI" in Settings, mounted in its window: who sees the section, what each state shows, and the
// two pages it opens.
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import ChatSettings from "../../../../../src/Communication/Chat/ChatShell/components/chatSettings.partial.obs";
import { AiSettings } from "../../../../../src/Communication/Chat/ChatShell/aiCalls.partial";
import { AiAvailability, shellAiKey } from "../../../../../src/Communication/Chat/ChatShell/shellAi.partial";
import { FakeAi, fakeAi } from "../aiShapes";
import { computerOf, providedSession } from "../sessionShapes";
import { viewer } from "../statusStore";

let wrapper: VueWrapper | null = null;
let ai: FakeAi;

const address = "https://church.example/api/v2/mcp/chat";
const on: AiSettings = {
    isOn: true,
    isPrivateAllowed: false,
    apps: [{ id: "app-1", name: "Claude Code", allowedAt: "2026-12-03T15:00:00Z", lastUsedAt: null }],
    activityCount: 4
};

async function openAi(availability: AiAvailability, settings: AiSettings | null = null, isPhone = false): Promise<VueWrapper> {
    ai = fakeAi(availability);
    ai.serverAddress = address;
    ai.assistantUrl = "/assistant";
    ai.settings.state.settings = settings;
    wrapper = mount(ChatSettings, {
        global: {
            provide: {
                ...providedSession({ isPhone, computer: computerOf(), me: { personAliasGuid: viewer, name: "Jordan Lee" } }),
                [shellAiKey as symbol]: { current: ai }
            }
        },
        props: {
            isOpen: true, campusName: "Downtown Campus", notes: {}, push: "offered", isChurchEmailOn: true,
            switches: { show_profile_details: true, is_open_dm_allowed: false, reaction_push: true },
            limits: { highlight_words_max: 20, highlight_word_min_length: 2, highlight_word_max_length: 40 }
        },
        attachTo: document.body
    });
    const row = wrapper.find("[data-testid='your-ai-settings']");
    if (row.exists()) {
        await row.trigger("click");
        await nextTick();
    }
    return wrapper;
}

function text(w: VueWrapper, id: string): string {
    return w.get(`[data-testid='${id}']`).text().replace(/\s+/g, " ").trim();
}

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

describe("the section", () => {
    test("is not there for a person who may not use an AI", async () => {
        const w = await openAi("hidden");

        expect(w.find("[data-testid='your-ai-settings']").exists()).toBe(false);
        expect(ai.settings.load).not.toHaveBeenCalled();
    });

    test.each([false, true])("shows only the note and the switch while it is off (phone %s)", async isPhone => {
        const w = await openAi("allowed", { ...on, isOn: false }, isPhone);

        expect(ai.settings.load).toHaveBeenCalledTimes(1);
        expect(text(w, "your-ai-section")).toContain("goes to the company that runs it, other people's messages included");
        expect(w.get("[data-testid='switch-ai_on'] [role='switch']").attributes("aria-checked")).toBe("false");
        expect(w.find("[data-testid='your-ai-app']").exists()).toBe(false);
        expect(w.find("[data-testid='your-ai-activity']").exists()).toBe(false);
    });

    test("asks for a birth date before the switch can be turned, and reads nothing", async () => {
        const w = await openAi("birth_date_needed");

        expect(w.get("[data-testid='switch-ai_on'] [role='switch']").attributes("disabled") ?? w.get("[data-testid='switch-ai_on'] [role='switch']").attributes("aria-disabled")).toBeDefined();
        expect(text(w, "your-ai-section")).toContain("birth date");
        expect(ai.settings.load).not.toHaveBeenCalled();
    });

    test("each switch is saved as it is turned", async () => {
        const w = await openAi("allowed", on);

        await w.get("[data-testid='switch-ai_private'] [role='switch']").trigger("click");
        await w.get("[data-testid='switch-ai_on'] [role='switch']").trigger("click");

        expect(ai.settings.save.mock.calls).toEqual([["isPrivateAllowed", true], ["isOn", false]]);
    });

    test("a failed read offers another try", async () => {
        const w = await openAi("allowed");
        ai.settings.state.error = { code: "rpc.internal", severity: "failed" };
        await nextTick();

        await w.get("[data-testid='your-ai-failed'] button").trigger("click");

        expect(ai.settings.load).toHaveBeenCalledTimes(2);
    });

    test("an app is disconnected only once the dialog's question is answered", async () => {
        const w = await openAi("allowed", on);

        await w.get("[data-testid='your-ai-disconnect']").trigger("click");
        await nextTick();
        expect(document.body.textContent).toContain("Disconnect Claude Code?");
        expect(document.body.textContent).toContain("It can no longer read your chat or prepare messages.");
        expect(document.activeElement?.textContent?.trim()).toBe("Cancel");
        expect(ai.settings.disconnect).not.toHaveBeenCalled();

        await w.get("[data-testid='dialog-confirm']").trigger("click");
        expect(ai.settings.disconnect).toHaveBeenCalledWith(on.apps[0]);
    });

    test("Escape answers the question no and leaves the window open", async () => {
        const w = await openAi("allowed", on);
        (w.get("[data-testid='your-ai-disconnect']").element as HTMLElement).focus();
        await w.get("[data-testid='your-ai-disconnect']").trigger("click");
        await nextTick();

        document.activeElement?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
        await nextTick();

        expect(ai.settings.disconnect).not.toHaveBeenCalled();
        expect(document.activeElement?.closest("[data-testid='your-ai-app']")).not.toBeNull();
        expect(w.emitted("close")).toBeUndefined();
    });
});

describe("its pages", () => {
    test("Connect an app gives the commands with the church's own address, and copies them", async () => {
        const writeText = jest.fn(async () => undefined);
        const clipboard = Object.getOwnPropertyDescriptor(navigator, "clipboard");
        Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText } });
        try {
            const w = await openAi("allowed", on);
            await w.get("[data-testid='your-ai-connect']").trigger("click");
            await nextTick();

            const page = w.get("[data-testid='your-ai-connect-page']");
            expect(page.findAll("code").map(one => one.text())).toEqual([
                `claude mcp add --transport http rock-chat ${address}`,
                "claude mcp login rock-chat"
            ]);
            await page.findAll("[data-testid='your-ai-copy']")[2].trigger("click");
            await nextTick();
            expect(writeText).toHaveBeenCalledWith(address);
        }
        finally {
            if (clipboard) {
                Object.defineProperty(navigator, "clipboard", clipboard);
            }
            else {
                Reflect.deleteProperty(navigator, "clipboard");
            }
        }
    });

    test("AI activity lists what was done under its days, and says when there is nothing", async () => {
        const w = await openAi("allowed", on);
        expect(text(w, "your-ai-activity")).toContain("4 today");
        await w.get("[data-testid='your-ai-activity']").trigger("click");
        await nextTick();
        expect(ai.settings.loadActivity).toHaveBeenCalledTimes(1);

        ai.settings.state.activity = [];
        await nextTick();
        expect(text(w, "your-ai-activity-empty")).toContain("Nothing yet");

        const row = { kind: "read_messages" as const, outcome: "completed" as const, appName: "Claude Code", conversationName: "Volunteer Team", messageCount: 30 };
        ai.settings.state.activity = [
            { ...row, id: "2", at: new Date().toISOString() },
            { ...row, id: "1", at: "2026-01-03T15:00:00Z" }
        ];
        await nextTick();
        expect(w.findAll("[data-testid='your-ai-activity-row']")).toHaveLength(2);
        expect(text(w, "your-ai-activity-page")).toContain("Today");
        expect(text(w, "your-ai-activity-page")).toContain("Read Volunteer Team");
        expect(text(w, "your-ai-activity-page")).toContain("30 messages");
    });
});
