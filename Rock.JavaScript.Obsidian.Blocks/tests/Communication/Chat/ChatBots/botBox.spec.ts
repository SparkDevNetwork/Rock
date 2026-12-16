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
// Where a person says something as the bot: New message's To field directly above chat's own
// message box. To starts empty, since there is no default channel, and offers only the channels
// the poster could post in themselves; nothing posts until one is picked. A refusal keeps the
// words in the box and says why in chat's red notice above it, until the words change. A bot
// turned off, or a reader who may not post as it, has no To field and no box, only a line saying why.
import { mount, VueWrapper } from "@vue/test-utils";
import BotBox from "../../../../src/Communication/Chat/ChatBots/botBox.partial.obs";
import { ChatBot } from "../../../../src/Communication/Chat/ChatBots/types.partial";
import Composer from "../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs";

const chip: ChatBot = { idKey: "b1", name: "Chip", photoUrl: "/chip.png", description: "", isActive: true, canPost: true, canEdit: true, lastPostAt: null, lastPostPreview: null };
const prayer = { channel_id: "ch-prayer", name: "Prayer Requests", is_public: true, icon_url: null };
const prayerTeam = { channel_id: "ch-team", name: "Prayer Team", is_public: false, icon_url: null };
const staff = { channel_id: "ch-staff", name: "Staff", is_public: false, icon_url: null };

function draw(props: Record<string, unknown> = {}): VueWrapper {
    return mount(BotBox, {
        props: { bot: chip, channels: [prayer, prayerTeam, staff], channel: null, text: "", refusal: null, now: () => "2026-12-15T10:00", posterNames: ["Staff", "Chat Administrators"], ...props },
        attachTo: document.body
    });
}

function send(wrapper: VueWrapper, body: string): void {
    wrapper.findComponent(Composer).vm.$emit("send", body);
}

describe("the bot's message box", () => {
    afterEach(() => {
        document.body.innerHTML = "";
    });

    test("puts New message's To field directly above chat's box, empty, asking for a channel", () => {
        const wrapper = draw();
        const to = wrapper.get("[data-testid='bot-to-input']");

        expect(wrapper.get("[data-testid='bot-to-label']").text()).toBe("To:");
        expect(to.attributes("placeholder")).toBe("Pick a channel");
        expect(wrapper.find("[data-testid='bot-to-chip']").exists()).toBe(false);
        expect(wrapper.findComponent(Composer).exists()).toBe(true);
    });

    // The To field sits on the page's foot over a box of the middle height, so it is that height,
    // its list opens upward, and the channel picked is the same pill the feed names channels with.
    test("picks channels as the feed names them: the middle-height field, its list opening upward, the chosen channel's pill", async () => {
        const wrapper = draw({ channel: prayer });

        expect(wrapper.get("[data-testid='bot-to-chip'] .chat-channel-pill-name").text()).toBe("Prayer Requests");
        expect(wrapper.get(".chat-pk-chips").attributes("aria-label")).toBe("Chosen channel");
        expect(wrapper.get(".chat-bots-box-to .chat-fld").classes()).toContain("is-md");
        expect(wrapper.get(".chat-bots-box-to .chat-pk").classes()).toContain("is-list-above");
    });

    test("offers only the channels it was given, those matching what is typed", async () => {
        const wrapper = draw();

        await wrapper.get("[data-testid='bot-to-input']").setValue("pr");
        await wrapper.get("[data-testid='bot-to-input']").trigger("focus");

        expect(wrapper.findAll("[data-testid='bot-to-option']").map(option => option.text())).toEqual([
            expect.stringContaining("Prayer Requests"),
            expect.stringContaining("Prayer Team")
        ]);
    });

    // As New message opens on its Recent list, To opens on every channel the poster can post in
    // before anything is typed, so the choice is seen rather than guessed at.
    test("lists every channel it was given as soon as To takes focus, before anything is typed", async () => {
        const wrapper = draw();

        await wrapper.get("[data-testid='bot-to-input']").trigger("focus");

        expect(wrapper.findAll("[data-testid='bot-to-option']").map(option => option.text())).toEqual([
            expect.stringContaining("Prayer Requests"),
            expect.stringContaining("Prayer Team"),
            expect.stringContaining("Staff")
        ]);
    });

    // To holds one channel, so its field goes once one is picked; the words are what comes next,
    // so focus goes to the box, never to the page.
    test("puts focus in the box once a channel is picked", async () => {
        const wrapper = draw();
        await wrapper.get("[data-testid='bot-to-input']").setValue("staff");
        await wrapper.get("[data-testid='bot-to-input']").trigger("focus");
        await wrapper.get("[data-testid='bot-to-option']").trigger("mousedown");
        await wrapper.setProps({ channel: staff });
        await new Promise(resolve => setTimeout(resolve, 0));

        expect(document.activeElement).toBe(wrapper.get("[data-focus-stop='composer']").element);
    });

    test("picks a channel, and takes it away again", async () => {
        const wrapper = draw();
        await wrapper.get("[data-testid='bot-to-input']").setValue("staff");
        await wrapper.get("[data-testid='bot-to-input']").trigger("focus");
        await wrapper.get("[data-testid='bot-to-option']").trigger("mousedown");

        expect(wrapper.emitted("update:channel")).toEqual([[staff]]);

        const chosen = draw({ channel: staff });
        expect(chosen.get("[data-testid='bot-to-chip']").text()).toContain("Staff");
        await chosen.get("[data-testid='bot-to-chip-remove']").trigger("click");
        expect(chosen.emitted("update:channel")).toEqual([[null]]);
    });

    test("Enter posts a formatted message with its original markers", async () => {
        const text = "*Tonight* [plan](https://example.org)";
        const wrapper = draw({ channel: prayer, text });
        const input = wrapper.get("[data-testid='composer-input']");
        expect(input.get("strong").text()).toBe("Tonight");
        expect(input.get(".chat-lnk").text()).toBe("plan");
        await input.trigger("keydown", { key: "Enter" });
        expect(wrapper.emitted("post")).toEqual([["ch-prayer", text]]);
        wrapper.unmount();
    });

    test("posts the words to the picked channel", () => {
        const wrapper = draw({ channel: prayer, text: "Prayer meeting tonight" });
        send(wrapper, "Prayer meeting tonight");

        expect(wrapper.emitted("post")).toEqual([["ch-prayer", "Prayer meeting tonight"]]);
    });

    test("posts nothing before a channel is picked, and takes the person to To", () => {
        const wrapper = draw({ text: "Hello" });
        send(wrapper, "Hello");

        expect(wrapper.emitted("post")).toBeUndefined();
        expect(document.activeElement).toBe(wrapper.get("[data-testid='bot-to-input']").element);
    });

    test("says why Enter posted nothing before a channel is picked, takes the person to To, and lets the words go once one is", async () => {
        const wrapper = draw({ text: "Hello" });
        await wrapper.get("form").trigger("submit");

        expect(wrapper.emitted("post")).toBeUndefined();
        expect(wrapper.get("[data-testid='bot-to-needed']").text()).toBe("Pick a channel to post this in.");
        expect(document.activeElement).toBe(wrapper.get("[data-testid='bot-to-input']").element);

        await wrapper.setProps({ channel: prayer });
        expect(wrapper.find("[data-testid='bot-to-needed']").exists()).toBe(false);
    });

    test("keeps the words in the box when it hands them over, so a refusal never loses them", () => {
        expect(draw().findComponent(Composer).props("isTextKeptOnSend")).toBe(true);
    });

    test("says a refusal in chat's red notice above the box, in the server's words", () => {
        const wrapper = draw({ channel: prayer, refusal: "You can no longer post in Group Leaders, so you can't post there as Chip." });
        const notice = wrapper.get("[data-testid='bot-refusal']");

        expect(notice.attributes("data-kind")).toBe("error");
        expect(notice.text()).toBe("Chip didn't post. You can no longer post in Group Leaders, so you can't post there as Chip. Your message is still here.");
    });

    test("clears the refusal once the words change", async () => {
        const wrapper = draw({ channel: prayer, text: "Hi", refusal: "Not now." });
        wrapper.findComponent(Composer).vm.$emit("update:text", "Hi there");

        expect(wrapper.emitted("update:text")).toEqual([["Hi there"]]);
        expect(wrapper.emitted("clearRefusal")).toHaveLength(1);
    });

    test("gives way, for a bot turned off, to one line saying how to post again", () => {
        const wrapper = draw({ bot: { ...chip, isActive: false } });

        expect(wrapper.find("[data-testid='bot-to-input']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='composer-input']").exists()).toBe(false);
        expect(wrapper.get("[data-testid='composer-locked']").text()).toBe("Chip is turned off. Turn on to post.");
    });

    test("gives way, for a reader who may not post as the bot, to one line naming who can", () => {
        const wrapper = draw({ bot: { ...chip, canPost: false } });

        expect(wrapper.find("[data-testid='bot-to-input']").exists()).toBe(false);
        expect(wrapper.get("[data-testid='composer-locked']").text()).toBe("Only Staff and Chat Administrators can post as Chip.");
    });

    test("offers no files, since a bot posts words", () => {
        const wrapper = draw();
        expect(wrapper.find("[data-testid='composer-attach']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='composer-add']").exists()).toBe(false);
    });

    test("says Enter posts now", () => {
        expect(draw().get("[data-testid='composer-hint']").text()).toBe("Enter to post now, Shift + Enter for a new line");
    });

    // The box says whose words they will be: the bot's 24px face at its start and "Posting as Chip".
    test("leads with the bot's face and says it is posting as the bot", () => {
        const wrapper = draw();
        const face = wrapper.get("form [data-testid='bot-box-face']");

        expect(face.find("img").attributes("src")).toBe("/chip.png");
        expect(face.find(".chat-av").attributes("style")).toContain("24px");
        expect(wrapper.get("[data-testid='composer-input']").attributes("data-placeholder")).toBe("Posting as Chip");
    });

    test("holds Send until a channel is picked", async () => {
        const wrapper = draw({ text: "Hello" });
        expect(wrapper.findComponent(Composer).props("isSendHeld")).toBe(true);

        await wrapper.setProps({ channel: prayer });
        expect(wrapper.findComponent(Composer).props("isSendHeld")).toBe(false);
    });
});

/*
    The clock beside Send posts the words at one later time, on the church's own clock. The page
    keeps the time with the bot's words, so the box only says what was chosen and asks.
*/
describe("posting later from the bot's box", () => {
    const at = "2026-12-16T09:00";

    afterEach(() => {
        document.body.innerHTML = "";
    });

    function schedule(wrapper: VueWrapper): void {
        wrapper.findComponent(Composer).vm.$emit("schedule", "Hello", at);
    }

    test("gives chat's box the clock, in the church's time, saying where the post goes once a channel is picked", async () => {
        const now = (): string => "2026-12-15T10:00";
        const wrapper = draw({ at, now, zoneNote: "Times are in Mountain Time." });
        expect(wrapper.findComponent(Composer).props("later")).toEqual({ label: "Post later", at, now, zoneNote: "Times are in Mountain Time.", lead: "Posts", tail: undefined });

        await wrapper.setProps({ channel: prayer });
        expect(wrapper.get("[data-testid='composer-later-words']").text()).toMatch(/^Posts .*9:00.* in Prayer Requests$/);
    });

    test("asks to schedule the words for the picked channel at the time chosen, and keeps both", () => {
        const wrapper = draw({ channel: prayer, text: "Hello", at });
        schedule(wrapper);

        expect(wrapper.emitted("schedule")).toEqual([["ch-prayer", "Hello", at]]);
        expect(wrapper.emitted("post")).toBeUndefined();
        expect(wrapper.emitted("update:text")).toBeUndefined();
        expect(wrapper.emitted("update:at")).toBeUndefined();
    });

    test("schedules nothing before a channel is picked, and takes the person to To", () => {
        const wrapper = draw({ text: "Hello", at });
        schedule(wrapper);

        expect(wrapper.emitted("schedule")).toBeUndefined();
        expect(document.activeElement).toBe(wrapper.get("[data-testid='bot-to-input']").element);
    });

    test("hands a time chosen or cleared to the page, which answers the last refusal", () => {
        const wrapper = draw({ channel: prayer, text: "Hello", at, refusal: "That time has passed." });
        wrapper.findComponent(Composer).vm.$emit("update:laterAt", null);

        expect(wrapper.emitted("update:at")).toEqual([[null]]);
        expect(wrapper.emitted("clearRefusal")).toHaveLength(1);
    });

    test("leads a refused schedule with its own words, and an answer nobody can call refused with none", async () => {
        const wrapper = draw({ channel: prayer, text: "Hello", at, refusal: "That time has passed.", refusalLead: "Not scheduled." });
        expect(wrapper.get("[data-testid='bot-refusal']").text()).toBe("Not scheduled. That time has passed. Your message is still here.");

        await wrapper.setProps({ refusal: "We could not tell.", refusalLead: "" });
        expect(wrapper.get("[data-testid='bot-refusal']").text()).toBe("We could not tell. Your message is still here.");
    });
});
