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
// The Chat Bots page, whole: one job per area. The sidebar picks a bot; the feed shows what it
// said; the box says something as it, to a channel picked in To; the side panel says who it is.
// It opens the first bot, posts now, says a refusal, turns a bot off, makes a new one, and shows
// a viewer the bot's card and feed alone. Opening the page only reads: it never asks for anything
// that would make the reader a chat person, so the first request is the bot itself.
/* eslint-disable @typescript-eslint/naming-convention */
import { enableAutoUnmount, flushPromises, mount, VueWrapper } from "@vue/test-utils";
import BotBox from "../../../src/Communication/Chat/ChatBots/botBox.partial.obs";
import Composer from "../../../src/Communication/Chat/ChatShell/components/composer.partial.obs";
import EmojiPicker from "../../../src/Communication/Chat/ChatShell/components/emojiPicker.partial.obs";
import Icon from "../../../src/Communication/Chat/ChatShell/ui/icon.partial.obs";
import { bot, detail, ok, post, prayer, queued, refused } from "./ChatBots/botShapes";
import { BotPost, QueuedPost } from "../../../src/Communication/Chat/ChatBots/types.partial";
import { chatSheet, styleRules } from "./ChatShell/statusStore";
import { readFileSync } from "fs";
import { join } from "path";

const mockConfig: Record<string, unknown> = {};
const mockInvoke = jest.fn();
const mockShowSecurity = jest.fn();
const mockUpload = jest.fn();

jest.mock("@Obsidian/Utility/block", () => ({
    useConfigurationValues: () => mockConfig,
    useInvokeBlockAction: () => mockInvoke
}));

jest.mock("@Obsidian/Utility/http", () => ({
    uploadBinaryFile: (...args: unknown[]) => mockUpload(...args)
}));

jest.mock("@Obsidian/Utility/dialogs", () => ({
    showSecurity: (...args: unknown[]) => mockShowSecurity(...args)
}));

import ChatBots from "../../../src/Communication/Chat/chatBots.obs";
import { typeOver } from "./messageBox";

// A page left mounted would go on reading its bot as the tab is shown again.
enableAutoUnmount(afterEach);

type Answers = Record<string, (payload: Record<string, unknown>) => unknown>;

function answer(answers: Answers): void {
    mockInvoke.mockImplementation(async (action: string, payload: Record<string, unknown>) => {
        const reply = answers[action];
        return reply ? reply(payload) : { isSuccess: false, data: null, errorMessage: `no answer for ${action}` };
    });
}

/** Draws the page for a reader who may make bots and administrate them, unless the config says otherwise. */
async function draw(config: Record<string, unknown>, stubs: Record<string, boolean> = {}): Promise<VueWrapper> {
    for (const key of Object.keys(mockConfig)) {
        delete mockConfig[key];
    }
    Object.assign(mockConfig, { canCreate: true, defaultPosterNames: ["Rock Administrators", "Chat Administrators"], securityEntityTypeIdKey: "et1", workflowHelpUrl: "/help", personAliasGuid: "me", personName: "Alisha Marble", ...config });
    const wrapper = mount(ChatBots, { attachTo: document.body, global: { stubs } });
    await flushPromises();
    return wrapper;
}

const actions = (): string[] => mockInvoke.mock.calls.map(call => call[0] as string);

/** Picks Prayer Requests in To, as typing its name and choosing it would. */
async function pickPrayer(wrapper: VueWrapper): Promise<void> {
    await wrapper.get("[data-testid='bot-to-input']").setValue("pray");
    await wrapper.get("[data-testid='bot-to-input']").trigger("focus");
    await wrapper.get("[data-testid='bot-to-option']").trigger("mousedown");
}

/** Replaces the open editor's words, as typing over them would. */
async function typeEdit(wrapper: VueWrapper, text: string): Promise<void> {
    typeOver(wrapper.get("[data-testid='edit-input']").element, text);
    await flushPromises();
}

describe("the Chat Bots page", () => {
    beforeEach(() => {
        mockInvoke.mockReset();
        mockShowSecurity.mockReset();
    });

    afterEach(() => {
        document.body.innerHTML = "";
    });

    test("says why it cannot show, in Rock's words", async () => {
        const wrapper = await draw({ errorMessage: "Chat is not turned on." });
        expect(wrapper.text()).toContain("Chat is not turned on.");
        expect(mockInvoke).not.toHaveBeenCalled();
    });

    test("with no bots, offers one call to action, New bot, which opens the empty dialog", async () => {
        const wrapper = await draw({ bots: [] });
        const empty = wrapper.get("[data-testid='bots-empty']");

        expect(empty.text()).toContain("No bots yet");
        expect(wrapper.find("[data-testid='bot-box']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='panel-host']").exists()).toBe(false);

        await empty.get("button").trigger("click");
        expect(wrapper.get(".chat-dialog-title").text()).toBe("New bot");
    });

    test("wears the robot wherever a bot has no face of its own: the no-bots tile, the On row and the dialog's empty photo", async () => {
        const iconsIn = (wrapper: VueWrapper, selector: string): string[] =>
            wrapper.findAllComponents(Icon).filter(icon => !!icon.element.closest(selector)).map(icon => icon.props("name") as string);

        const empty = await draw({ bots: [] });
        expect(iconsIn(empty, "[data-testid='bots-empty']")).toContain("robot");
        await empty.get("[data-testid='bots-empty'] button").trigger("click");
        expect(iconsIn(empty, ".chat-bots-dialog-photo-empty")).toEqual(["robot"]);
        empty.unmount();
        document.body.innerHTML = "";

        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]) });
        const opened = await draw({ bots: [chip] });
        expect(opened.findAllComponents(Icon).some(icon => icon.props("name") === "id-card")).toBe(false);
        expect(opened.findAllComponents(Icon).some(icon => icon.props("name") === "robot")).toBe(true);
    });

    test("a post that arrives never says, in between, that it may not have", async () => {
        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]), PostNow: () => ok(post(9, "Prayer meeting tonight")) });
        const wrapper = await draw({ bots: [chip] });
        await pickPrayer(wrapper);
        const box = wrapper.getComponent(BotBox);
        const said: unknown[] = [];
        box.vm.$watch(() => box.props("refusal"), (reason: unknown) => said.push(reason), { flush: "sync" });

        box.vm.$emit("update:text", "Prayer meeting tonight");
        box.vm.$emit("post", prayer.id, "Prayer meeting tonight");
        await flushPromises();

        expect(actions()).toContain("PostNow");
        expect(wrapper.get("[data-testid='bot-feed']").text()).toContain("Prayer meeting tonight");
        expect(said).toEqual([]);
    });

    test("opens the first bot: its feed, its header and its side panel, its first request the bot itself", async () => {
        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip, [post(1, "Serve Day is this Saturday!")])), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [chip, bot("b2", "GitHub")] });

        expect(mockInvoke.mock.calls[0]).toEqual(["OpenBot", { callerPersonAliasGuid: "me", botIdKey: "b1" }]);
        expect(wrapper.get("[data-testid='header-title']").text()).toBe("Chip");
        expect(wrapper.get("[data-testid='header-subtitle']").text()).toBe("What Chip has posted and what is coming up, in every channel you can read");
        expect(wrapper.get("[data-testid='bot-feed']").text()).toContain("Serve Day is this Saturday!");
        expect(wrapper.get("[data-testid='bot-card-name']").text()).toBe("Chip");
        expect(wrapper.findAll("[data-testid='bot-row']")[0].attributes("aria-current")).toBe("true");
    });

    // A bot's card in chat links here with the bot named, for someone who may edit it.
    test("opens the bot its address names instead of the first, its first request that bot", async () => {
        const github = bot("b2", "GitHub");
        answer({ OpenBot: payload => ok(detail(payload.botIdKey === "b2" ? github : bot("b1", "Chip"))), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [bot("b1", "Chip"), github], selectedBotIdKey: "b2" });

        expect(mockInvoke.mock.calls[0]).toEqual(["OpenBot", { callerPersonAliasGuid: "me", botIdKey: "b2" }]);
        expect(actions().filter(action => action === "OpenBot")).toHaveLength(1);
        expect(wrapper.get("[data-testid='header-title']").text()).toBe("GitHub");
        expect(wrapper.findAll("[data-testid='bot-row']")[1].attributes("aria-current")).toBe("true");
    });

    test("tags the header Bot, and its About closes the side panel and opens it again", async () => {
        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [chip] });

        expect(wrapper.get("[data-testid='header-tag']").text()).toBe("Bot");
        const about = (): ReturnType<VueWrapper["get"]> => wrapper.get("[data-testid='header-about']");
        expect(about().attributes("aria-expanded")).toBe("true");

        await about().trigger("click");
        expect(wrapper.find("[data-testid='bot-card-name']").exists()).toBe(false);
        expect(about().attributes("aria-expanded")).toBe("false");

        await about().trigger("click");
        expect(wrapper.get("[data-testid='bot-card-name']").text()).toBe("Chip");
    });

    // As chat's own panels give focus back to the header button that opened them, the panel's X
    // gives it to About, never to the page.
    test("gives focus back to About when its panel is closed by the panel's X", async () => {
        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [chip] });

        (wrapper.get("[data-testid='panel-close']").element as HTMLElement).focus();
        await wrapper.get("[data-testid='panel-close']").trigger("click");
        await flushPromises();

        expect(document.activeElement).toBe(wrapper.get("[data-testid='header-about']").element);
    });

    test("Chat Bots and chat share the same frame on a Full Worksurface", () => {
        const chatFolder = join(__dirname, "../../../src/Communication/Chat");
        const frame = styleRules(chatSheet, /^\.chat-page$/).join(";");

        expect(frame).toMatch(/height:\s*var\(--chat-page-height, calc\(100vh - var\(--top-header-height, 80px\) - var\(--context-slicer-height, 0px\)\)\)/);
        expect(frame).toMatch(/position:\s*relative/);
        expect(readFileSync(join(chatFolder, "chatBots.obs"), "utf8")).toMatch(/class="chat-shell chat-page chat-bots"/);
        expect(readFileSync(join(chatFolder, "chatShell.obs"), "utf8")).toMatch(/class="chat-shell chat-page"/);
        ["chatShell.obs", "ChatShell/frame.partial.obs", "chatBots.obs"].forEach(page => expect(readFileSync(join(chatFolder, page), "utf8")).not.toMatch(/100vh/));
        expect(styleRules(chatSheet, /^\.full-work-surface:has\(\.chat-page\)$/)).toHaveLength(1);

        expect(styleRules(join(chatFolder, "chatBots.obs"), /^\.chat-bots-main$/).join(";")).toMatch(/padding-bottom:\s*var\(--chat-page-foot, 0px\)/);
        expect(styleRules(join(chatFolder, "chatBots.obs"), /^\.chat-bots-panel-col$/).join(";")).toMatch(/padding-bottom:\s*var\(--chat-page-foot, 0px\)/);
        expect(styleRules(join(chatFolder, "ChatBots/botList.partial.obs"), /^\.chat-bots-side$/).join(";")).toMatch(/padding-bottom:\s*var\(--chat-page-foot, 0px\)/);
    });

    // A workflow can post a photo alone, which the question then names as every quote does.
    test("names a post's files in the delete question when it has no words", async () => {
        const chip = bot("b1", "Chip");
        const photo = post(1, "");
        photo.message = { ...photo.message, body: null, pieces: null, attachments: [{ id: "f1", kind: "image", name: "hall.jpg", type: "image/jpeg", size: 1000, width: 800, height: 600 }] } as typeof photo.message;
        answer({ OpenBot: () => ok(detail(chip, [photo])), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[aria-label='Delete post']").trigger("click");

        expect(wrapper.get("[data-testid='dialog-preview']").text()).toBe("Photo");
    });

    // The page's one call to action, in the brand, as the plan's picture draws it.
    test("draws the no-bots New bot in the brand", async () => {
        const wrapper = await draw({ bots: [] });

        expect(wrapper.get("[data-testid='bots-empty'] button").classes()).toContain("is-brand");
    });

    // Rock's answer to turning a bot on or off is the bot's facts, which carry no post; the line
    // under its name is its last post's, so it stays as it was.
    test("keeps a bot's sidebar time and last line when it is turned off and on again", async () => {
        const chip = bot("b1", "Chip", { lastPostAt: new Date().toISOString(), lastPostPreview: "Serve Day is this Saturday!" });
        let isActive = true;
        answer({
            OpenBot: () => ok(detail(chip)),
            GetChannels: () => ok([prayer]),
            SetActive: () => ok({ ...chip, isActive: isActive = !isActive, lastPostAt: null, lastPostPreview: null })
        });
        const wrapper = await draw({ bots: [chip] });
        const time = wrapper.get("[data-testid='row-time']").text();
        expect(time).not.toBe("");

        // Off, the line says so, as the list draws any bot turned off, and the time stays.
        await wrapper.get("[data-testid='switch-bot-on'] [role='switch']").trigger("click");
        await flushPromises();
        expect(wrapper.get("[data-testid='row-preview']").text()).toBe("Turned off");
        expect(wrapper.get("[data-testid='row-time']").text()).toBe(time);

        await wrapper.get("[data-testid='switch-bot-on'] [role='switch']").trigger("click");
        await flushPromises();
        expect(wrapper.get("[data-testid='row-preview']").text()).toBe("Serve Day is this Saturday!");
        expect(wrapper.get("[data-testid='row-time']").text()).toBe(time);
    });

    test("opens another bot from the sidebar", async () => {
        const chip = bot("b1", "Chip");
        const github = bot("b2", "GitHub");
        answer({ OpenBot: payload => ok(detail(payload.botIdKey === "b1" ? chip : github)), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [chip, github] });

        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("OpenBot", { callerPersonAliasGuid: "me", botIdKey: "b2" });
        expect(wrapper.get("[data-testid='header-title']").text()).toBe("GitHub");
    });

    test("posts now as the bot to the picked channel, the post joining the feed and the box emptied", async () => {
        const chip = bot("b1", "Chip");
        answer({
            OpenBot: () => ok(detail(chip)),
            GetChannels: () => ok([prayer]),
            PostNow: () => ok(post(9, "Prayer meeting tonight"))
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='bot-to-input']").setValue("pray");
        await wrapper.get("[data-testid='bot-to-input']").trigger("focus");
        await wrapper.get("[data-testid='bot-to-option']").trigger("mousedown");
        const composer = wrapper.findComponent(Composer);
        composer.vm.$emit("update:text", "Prayer meeting tonight");
        composer.vm.$emit("send", "Prayer meeting tonight");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("PostNow", { callerPersonAliasGuid: "me", botIdKey: "b1", channelId: "ch-prayer", body: "Prayer meeting tonight" });
        expect(wrapper.get("[data-testid='bot-feed']").text()).toContain("Prayer meeting tonight");
        expect(wrapper.findComponent(Composer).props("text")).toBe("");
        expect(wrapper.get("[data-testid='row-preview']").text()).toBe("Prayer meeting tonight");
    });

    test("edits a post in chat's editor in its place: Save asks the bot's EditPost and the post shows as edited", async () => {
        const chip = bot("b1", "Chip");
        const edited = post(1, "Serve Day is next Saturday!");
        let release: () => void = () => undefined;
        answer({
            OpenBot: () => ok(detail(chip, [post(1, "Serve Day is this Saturday!")])),
            GetChannels: () => ok([prayer]),
            EditPost: () => new Promise(resolve => release = () => resolve(ok({ ...edited, message: { ...edited.message, edited_at: new Date().toISOString() } })))
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[aria-label='Edit post']").trigger("click");
        await typeEdit(wrapper, "Serve Day is next Saturday!");
        await wrapper.get("[data-testid='edit-save']").trigger("click");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("EditPost", { callerPersonAliasGuid: "me", botIdKey: "b1", messageId: 1, body: "Serve Day is next Saturday!" });
        expect(wrapper.get("[data-testid='edit-save']").attributes("disabled")).toBeDefined();

        release();
        await flushPromises();
        expect(wrapper.find("[data-testid='message-editor']").exists()).toBe(false);
        expect(wrapper.get("[data-testid='bot-feed'] [data-testid='message-body']").text()).toBe("Serve Day is next Saturday!");
    });

    test("keeps a refused edit open in the editor with the server's reason, and Cancel closes it asking nothing", async () => {
        const chip = bot("b1", "Chip");
        answer({
            OpenBot: () => ok(detail(chip, [post(1, "Serve Day is this Saturday!")])),
            GetChannels: () => ok([prayer]),
            EditPost: () => ({ isSuccess: false, data: null, errorMessage: "You can no longer post in Prayer Requests, so you can't edit this post." })
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[aria-label='Edit post']").trigger("click");
        await typeEdit(wrapper, "Serve Day moved");
        await wrapper.get("[data-testid='edit-save']").trigger("click");
        await flushPromises();

        expect(wrapper.get("[data-testid='edit-error']").text()).toBe("You can no longer post in Prayer Requests, so you can't edit this post.");

        await wrapper.get("[data-testid='edit-cancel']").trigger("click");
        expect(wrapper.find("[data-testid='message-editor']").exists()).toBe(false);
        expect(actions().filter(action => action === "EditPost")).toHaveLength(1);
    });

    test("asks before deleting a post, then deletes it with the bot's RemovePost, leaving nothing of it and the keyboard on About", async () => {
        const chip = bot("b1", "Chip");
        answer({
            OpenBot: () => ok(detail(chip, [post(1, "Serve Day is this Saturday!")])),
            GetChannels: () => ok([prayer]),
            RemovePost: () => ok(null)
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[aria-label='Delete post']").trigger("click");
        expect(wrapper.get(".chat-dialog-title").text()).toBe("Delete this message?");
        expect(wrapper.get(".chat-dialog-body").text()).toBe("It will be removed for everyone in Prayer Requests. You can't undo this.");
        expect(wrapper.get("[data-testid='dialog-preview']").text()).toBe("Serve Day is this Saturday!");

        await wrapper.get("[data-testid='dialog-cancel']").trigger("click");
        expect(actions()).not.toContain("RemovePost");

        await wrapper.get("[aria-label='Delete post']").trigger("click");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("RemovePost", { callerPersonAliasGuid: "me", botIdKey: "b1", messageId: 1 });
        expect(wrapper.find("[data-testid='dialog']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-feed'] [data-testid='message-row']").exists()).toBe(false);
        expect(wrapper.get("[data-testid='bot-feed']").text()).toContain("Nothing posted yet");
        expect(wrapper.find("[aria-label='Delete post']").exists()).toBe(false);
        expect(document.activeElement).toBe(wrapper.get("[data-focus-stop='about-button']").element);
    });

    test("says a refused delete in the page's red notice and leaves the post", async () => {
        const chip = bot("b1", "Chip");
        answer({
            OpenBot: () => ok(detail(chip, [post(1, "Serve Day is this Saturday!")])),
            GetChannels: () => ok([prayer]),
            RemovePost: () => ({ isSuccess: false, data: null, errorMessage: "This post can't be deleted now." })
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[aria-label='Delete post']").trigger("click");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        await flushPromises();

        expect(wrapper.get("[data-testid='bots-error']").text()).toContain("This post can't be deleted now.");
        expect(wrapper.get("[data-testid='bot-feed'] [data-testid='message-row']").attributes("data-state")).toBe("message");
    });

    test("says a refusal above the box and keeps the words", async () => {
        const chip = bot("b1", "Chip");
        answer({
            OpenBot: () => ok(detail(chip)),
            GetChannels: () => ok([prayer]),
            PostNow: () => ({ isSuccess: false, data: null, errorMessage: "You can no longer post in Prayer Requests, so you can't post there as Chip." })
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='bot-to-input']").setValue("pray");
        await wrapper.get("[data-testid='bot-to-input']").trigger("focus");
        await wrapper.get("[data-testid='bot-to-option']").trigger("mousedown");
        wrapper.findComponent(Composer).vm.$emit("update:text", "Hello");
        wrapper.findComponent(Composer).vm.$emit("send", "Hello");
        await flushPromises();

        expect(wrapper.get("[data-testid='bot-refusal']").text()).toContain("You can no longer post in Prayer Requests");
        expect(wrapper.findComponent(Composer).props("text")).toBe("Hello");

        wrapper.findComponent(Composer).vm.$emit("update:text", "Hello again");
        await flushPromises();
        expect(wrapper.find("[data-testid='bot-refusal']").exists()).toBe(false);
    });

    test("pages older posts from the cursor the last page gave, above the ones shown, until none are left", async () => {
        const chip = bot("b1", "Chip");
        answer({
            OpenBot: payload => payload.cursor === 41
                ? ok({ ...detail(chip, [post(12, "Older news")]), nextCursor: null })
                : ok({ ...detail(chip, [post(41, "Newer news")]), nextCursor: 41 }),
            GetChannels: () => ok([prayer])
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='bot-feed-older-more']").trigger("click");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("OpenBot", { callerPersonAliasGuid: "me", botIdKey: "b1", cursor: 41 });
        expect(wrapper.findAll("[data-testid='bot-feed'] [data-testid='message-body']").map(body => body.text())).toEqual(["Older news", "Newer news"]);
        expect(wrapper.find("[data-testid='bot-feed-older-more']").exists()).toBe(false);
    });

    test("says a refused older page beside Try again, the posts shown kept", async () => {
        const chip = bot("b1", "Chip");
        answer({
            OpenBot: payload => payload.cursor === 41
                ? { isSuccess: false, data: null, errorMessage: "Chat could not be reached. Try again in a few minutes." }
                : ok({ ...detail(chip, [post(41, "Newer news")]), nextCursor: 41 }),
            GetChannels: () => ok([prayer])
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='bot-feed-older-more']").trigger("click");
        await flushPromises();

        expect(wrapper.get("[data-testid='bot-feed-older-more-error']").text()).toBe("Chat could not be reached. Try again in a few minutes.");
        expect(wrapper.get("[data-testid='bot-feed-older-more']").text()).toBe("Try again");
        expect(wrapper.get("[data-testid='bot-feed'] [data-testid='message-body']").text()).toBe("Newer news");
    });

    test("locks the box while a post is out, so a second Enter never posts it twice", async () => {
        const chip = bot("b1", "Chip");
        let release: () => void = () => undefined;
        answer({
            OpenBot: () => ok(detail(chip)),
            GetChannels: () => ok([prayer]),
            PostNow: () => new Promise(resolve => release = () => resolve(ok(post(9, "Hello"))))
        });
        const wrapper = await draw({ bots: [chip] });

        await pickPrayer(wrapper);
        const composer = wrapper.findComponent(Composer);
        composer.vm.$emit("update:text", "Hello");
        await flushPromises();
        expect(composer.props("isDisabled")).toBe(false);

        composer.vm.$emit("send", "Hello");
        await flushPromises();
        expect(composer.props("isDisabled")).toBe(true);

        // The box keeps the words until the answer, so a second Enter would send them again.
        composer.vm.$emit("send", "Hello");
        await flushPromises();
        expect(actions().filter(action => action === "PostNow")).toHaveLength(1);

        release();
        await flushPromises();
        expect(composer.props("isDisabled")).toBe(false);
        expect(wrapper.findAll("[data-testid='bot-post']")).toHaveLength(1);
    });

    // The @ picker offers the people the platform says the bot may mention in the picked channel,
    // nobody where the room hides its members, and never @all.
    test("offers the people the bot may mention in the picked channel, asked for what was typed", async () => {
        const chip = bot("b1", "Chip");
        const anna = { person_alias_guid: "a1", nick_name: "Anna", last_name: "Reyes", avatar_url: null };
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]), GetMentionable: () => ok([anna]) });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='bot-to-input']").setValue("pray");
        await wrapper.get("[data-testid='bot-to-input']").trigger("focus");
        await wrapper.get("[data-testid='bot-to-option']").trigger("mousedown");
        wrapper.findComponent(Composer).vm.$emit("mentionQuery", "an");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("GetMentionable", { callerPersonAliasGuid: "me", botIdKey: "b1", channelId: "ch-prayer", query: "an" });
        expect(wrapper.findComponent(Composer).props("mentionSource")).toEqual({ canMention: true, people: [anna], isAllOffered: false, isAwaitingAnswer: false, isAwaitingFirstAnswer: false });
    });

    // The box's emoji button opens chat's own picker on the church's catalog, the list chat
    // gives the church's people, which the page reads through its block once and keeps.
    test("opens chat's emoji picker on the church's catalog, read once through the block", async () => {
        const chip = bot("b1", "Chip");
        const heart = { code: "heart", emoji: "\u2764\ufe0f", image_url: null, label: "Heart", category: "people", keywords: ["love"] };
        const rock = { code: "rock", emoji: null, image_url: "/rock.png", label: "Rock", category: "custom", keywords: [] };
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]), GetEmojis: () => ok([heart, rock]) });
        const wrapper = await draw({ bots: [chip] });
        const composer = wrapper.findComponent(Composer);
        expect(composer.props("emojiSource")).toEqual({ favorites: [], catalog: null, recents: [], churchName: "" });
        expect(actions()).not.toContain("GetEmojis");

        await wrapper.get("[data-testid='composer-emoji']").trigger("click");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("GetEmojis", { callerPersonAliasGuid: "me", botIdKey: "b1" });
        expect(composer.props("emojiSource")).toEqual({ favorites: [], catalog: [heart, rock], recents: [], churchName: "" });
        expect(wrapper.findComponent(EmojiPicker).exists()).toBe(true);

        composer.vm.$emit("emojiPickerOpen");
        await flushPromises();
        expect(actions().filter(action => action === "GetEmojis")).toHaveLength(1);
    });

    // As chat forgets a failed catalog fetch, the next open asks again rather than keeping nothing.
    test("asks for the catalog again at the next open after a refusal, drawing none meanwhile", async () => {
        const chip = bot("b1", "Chip");
        const heart = { code: "heart", emoji: "\u2764\ufe0f", image_url: null, label: "Heart", category: "people", keywords: [] };
        let isRefused = true;
        answer({
            OpenBot: () => ok(detail(chip)),
            GetChannels: () => ok([prayer]),
            GetEmojis: () => isRefused ? { isSuccess: false, data: null, errorMessage: "No." } : ok([heart])
        });
        const wrapper = await draw({ bots: [chip] });
        const composer = wrapper.findComponent(Composer);

        composer.vm.$emit("emojiPickerOpen");
        await flushPromises();
        expect(composer.props("emojiSource")).toMatchObject({ catalog: null });

        isRefused = false;
        composer.vm.$emit("emojiPickerOpen");
        await flushPromises();
        expect(actions().filter(action => action === "GetEmojis")).toHaveLength(2);
        expect(composer.props("emojiSource")).toMatchObject({ catalog: [heart] });
    });

    test("with no channel picked, offers no picker and asks for nobody", async () => {
        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]), GetMentionable: () => ok([]) });
        const wrapper = await draw({ bots: [chip] });

        wrapper.findComponent(Composer).vm.$emit("mentionQuery", "an");
        await flushPromises();

        expect(actions()).not.toContain("GetMentionable");
        expect(wrapper.findComponent(Composer).props("mentionSource")).toBeNull();
    });

    test("draws only the newest query's answer, and offers nobody when the answer is refused", async () => {
        const chip = bot("b1", "Chip");
        const anna = { person_alias_guid: "a1", nick_name: "Anna", last_name: "Reyes", avatar_url: null };
        const ted = { person_alias_guid: "t1", nick_name: "Ted", last_name: "Decker", avatar_url: null };
        let releaseFirst: (value: unknown) => void = () => undefined;
        answer({
            OpenBot: () => ok(detail(chip)),
            GetChannels: () => ok([prayer]),
            GetMentionable: payload => payload.query === "a" ? new Promise(resolve => releaseFirst = resolve) : ok([ted])
        });
        const wrapper = await draw({ bots: [chip] });
        await wrapper.get("[data-testid='bot-to-input']").setValue("pray");
        await wrapper.get("[data-testid='bot-to-input']").trigger("focus");
        await wrapper.get("[data-testid='bot-to-option']").trigger("mousedown");
        const composer = wrapper.findComponent(Composer);

        composer.vm.$emit("mentionQuery", "a");
        await flushPromises();
        expect(composer.props("mentionSource")).toMatchObject({ people: [], isAwaitingAnswer: true, isAwaitingFirstAnswer: true });

        composer.vm.$emit("mentionQuery", "te");
        await flushPromises();
        releaseFirst(ok([anna]));
        await flushPromises();
        expect(composer.props("mentionSource")).toMatchObject({ people: [ted], isAwaitingAnswer: false });

        answer({ OpenBot: () => ok(detail(chip)), GetMentionable: () => ({ isSuccess: false, data: null, errorMessage: "No." }) });
        composer.vm.$emit("mentionQuery", "x");
        await flushPromises();
        expect(composer.props("mentionSource")).toMatchObject({ people: [], isAwaitingAnswer: false });
    });

    test("turns a bot off: it moves under Turned off and the box gives way to how to post again", async () => {
        const chip = bot("b1", "Chip");
        answer({
            OpenBot: () => ok(detail(chip)),
            GetChannels: () => ok([prayer]),
            SetActive: () => ok({ ...chip, isActive: false })
        });
        const wrapper = await draw({ bots: [chip, bot("b2", "GitHub")] });

        await wrapper.get("[data-testid='switch-bot-on'] [role='switch']").trigger("click");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("SetActive", { callerPersonAliasGuid: "me", botIdKey: "b1", isActive: false });
        const headings = wrapper.findAll("[data-testid='bot-section-heading']").map(heading => heading.text());
        expect(headings).toEqual(["Bots", "Turned off"]);
        expect(wrapper.get("[data-testid='composer-locked']").text()).toBe("Chip is turned off. Turn on to post.");
    });

    test("shows a viewer the bot's card and feed alone, and asks for nothing more than the bot", async () => {
        const chip = bot("b1", "Chip", { canPost: false, canEdit: false });
        answer({ OpenBot: () => ok({ ...detail(chip, [post(1, "Hello")]), posterNames: [], securityEntityTypeIdKey: null }) });
        const wrapper = await draw({ bots: [chip], canCreate: false });

        expect(actions()).toEqual(["OpenBot"]);
        expect(wrapper.find("[data-testid='bot-to-input']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='composer-input']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-workflows']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-edit']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='new-bot']").exists()).toBe(false);
    });

    test("makes a new bot from the dialog, lists it and opens it", async () => {
        const chip = bot("b1", "Chip");
        const missions = bot("b3", "Missions");
        answer({
            OpenBot: payload => ok(detail(payload.botIdKey === "b3" ? missions : chip)),
            GetChannels: () => ok([prayer]),
            SaveBot: () => ok(missions)
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='new-bot']").trigger("click");
        await wrapper.get("[data-testid='bot-name']").setValue("Missions");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        await flushPromises();

        expect(mockInvoke).toHaveBeenCalledWith("SaveBot", { callerPersonAliasGuid: "me", botIdKey: null, name: "Missions", description: "", isPhotoChanged: false, photoFileGuid: null });
        expect(wrapper.findAll("[data-testid='row-name']").map(name => name.text())).toEqual(["Chip", "Missions"]);
        expect(wrapper.get("[data-testid='header-title']").text()).toBe("Missions");
        expect(wrapper.find(".chat-dialog").exists()).toBe(false);
    });

    test("edits the bot from its panel, and opens Rock security for who can post", async () => {
        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]), SaveBot: () => ok({ ...chip, name: "Chip Puppet" }) });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='bot-edit']").trigger("click");
        expect(wrapper.get(".chat-dialog-title").text()).toBe("Edit Chip");

        await wrapper.get("[data-testid='bot-dialog-posters']").trigger("click");
        expect(mockShowSecurity).toHaveBeenCalledWith("et1", "b1", "Chip");

        await wrapper.get("[data-testid='bot-name']").setValue("Chip Puppet");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        await flushPromises();

        expect(wrapper.get("[data-testid='header-title']").text()).toBe("Chip Puppet");
        expect(wrapper.get("[data-testid='row-name']").text()).toBe("Chip Puppet");
    });

    test("changes who can post as a new bot: the bot is made and opened, and Rock security opens for it", async () => {
        const chip = bot("b1", "Chip");
        const missions = bot("b3", "Missions");
        answer({
            OpenBot: payload => ok(detail(payload.botIdKey === "b3" ? missions : chip)),
            GetChannels: () => ok([prayer]),
            SaveBot: () => ok(missions)
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='new-bot']").trigger("click");
        await wrapper.get("[data-testid='bot-name']").setValue("Missions");
        await wrapper.get("[data-testid='bot-dialog-posters']").trigger("click");
        await flushPromises();

        expect(actions().filter(action => action === "SaveBot")).toHaveLength(1);
        expect(wrapper.get("[data-testid='header-title']").text()).toBe("Missions");
        expect(wrapper.find(".chat-dialog").exists()).toBe(false);
        expect(mockShowSecurity.mock.calls).toEqual([["et1", "b3", "Missions"]]);
    });

    test("says so when the bot was made and the right to change who can post had gone meanwhile", async () => {
        const chip = bot("b1", "Chip");
        const missions = bot("b3", "Missions");
        answer({
            OpenBot: payload => ok(payload.botIdKey === "b3" ? detail(missions, [], { securityEntityTypeIdKey: null }) : detail(chip)),
            GetChannels: () => ok([prayer]),
            SaveBot: () => ok(missions)
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='new-bot']").trigger("click");
        await wrapper.get("[data-testid='bot-name']").setValue("Missions");
        await wrapper.get("[data-testid='bot-dialog-posters']").trigger("click");
        await flushPromises();

        expect(mockShowSecurity).not.toHaveBeenCalled();
        expect(wrapper.text()).toContain("The bot was created, but you no longer have permission to change who can post as it.");
    });

    test("still says so when Edit was opened and closed before the new bot had finished opening", async () => {
        const missions = bot("b3", "Missions");
        let answerChannels: (value: unknown) => void = () => undefined;
        answer({
            OpenBot: () => ok(detail(missions, [], { securityEntityTypeIdKey: null })),
            GetChannels: () => new Promise(done => answerChannels = done),
            SaveBot: () => ok(missions)
        });
        const wrapper = await draw({ bots: [] });

        await wrapper.get("[data-testid='new-bot']").trigger("click");
        await wrapper.get("[data-testid='bot-name']").setValue("Missions");
        await wrapper.get("[data-testid='bot-dialog-posters']").trigger("click");
        await flushPromises();
        await wrapper.get("[data-testid='bot-edit']").trigger("click");
        answerChannels(ok([prayer]));
        await flushPromises();

        expect(mockShowSecurity).not.toHaveBeenCalled();
        expect(wrapper.text()).toContain("The bot was created, but you no longer have permission to change who can post as it.");
    });

    // Rock's security asks for Administrate, which Edit does not bring, so whoever may make a bot and
    // no more reads who can post and is never sent to a dialog that refuses them.
    test("tells someone who may make and edit bots but not administrate them who can post, with no way to change it", async () => {
        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip, [], { securityEntityTypeIdKey: null })), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [chip], securityEntityTypeIdKey: null });

        for (const opener of ["new-bot", "bot-edit"]) {
            await wrapper.get(`[data-testid='${opener}']`).trigger("click");
            const row = wrapper.get("[data-testid='bot-dialog-posters']");
            expect(row.element.tagName).toBe("DIV");
            expect(row.text()).toContain("Chat Administrators");
            expect(row.text()).not.toContain("Change");
            await row.trigger("click");
            await wrapper.get("[data-testid='dialog-cancel']").trigger("click");
        }

        expect(actions()).not.toContain("SaveBot");
        expect(mockShowSecurity).not.toHaveBeenCalled();
    });

    // The dialog is still drawn, and takes presses, for as long as it fades.
    test("makes one bot when the dialog is pressed again as it fades after its save", async () => {
        const chip = bot("b1", "Chip");
        const missions = bot("b3", "Missions");
        answer({
            OpenBot: payload => ok(detail(payload.botIdKey === "b3" ? missions : chip)),
            GetChannels: () => ok([prayer]),
            SaveBot: () => ok(missions)
        });
        const wrapper = await draw({ bots: [chip] }, { transition: false });
        const saves = (): string[] => actions().filter(action => action === "SaveBot");

        await wrapper.get("[data-testid='new-bot']").trigger("click");
        await wrapper.get("[data-testid='bot-name']").setValue("Missions");
        const row = wrapper.get("[data-testid='bot-dialog-posters']").element as HTMLElement;
        const create = wrapper.get("[data-testid='dialog-confirm']").element as HTMLElement;
        create.click();
        await flushPromises();
        expect(saves()).toHaveLength(1);
        expect(row.closest(".is-leaving")?.isConnected).toBe(true);

        row.click();
        create.click();
        await flushPromises();

        expect(saves()).toHaveLength(1);
        expect(mockShowSecurity).not.toHaveBeenCalled();
    });

    test("opens no security for a new bot the server refused, and says why in the dialog", async () => {
        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]), SaveBot: () => ({ isSuccess: false, data: null, errorMessage: "A bot named Chip already exists." }) });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='new-bot']").trigger("click");
        await wrapper.get("[data-testid='bot-name']").setValue("Chip");
        await wrapper.get("[data-testid='bot-dialog-posters']").trigger("click");
        await flushPromises();

        expect(mockShowSecurity).not.toHaveBeenCalled();
        expect(wrapper.get("[data-testid='bot-dialog-error']").text()).toContain("A bot named Chip already exists.");
    });

    test("keeps a refused save in the dialog, in the server's words", async () => {
        const chip = bot("b1", "Chip");
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]), SaveBot: () => ({ isSuccess: false, data: null, errorMessage: "A bot named Chip already exists." }) });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='new-bot']").trigger("click");
        await wrapper.get("[data-testid='bot-name']").setValue("Chip");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        await flushPromises();

        expect(wrapper.get("[data-testid='bot-dialog-error']").text()).toContain("A bot named Chip already exists.");
    });

    test("makes one bot however often Create is pressed while the save is out", async () => {
        const chip = bot("b1", "Chip");
        const missions = bot("b3", "Missions");
        let release: (value: unknown) => void = () => undefined;
        answer({
            OpenBot: payload => ok(detail(payload.botIdKey === "b3" ? missions : chip)),
            GetChannels: () => ok([prayer]),
            SaveBot: () => new Promise(resolve => release = resolve)
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[data-testid='new-bot']").trigger("click");
        await wrapper.get("[data-testid='bot-name']").setValue("Missions");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        release(ok(missions));
        await flushPromises();

        expect(actions().filter(action => action === "SaveBot")).toHaveLength(1);
        expect(wrapper.findAll("[data-testid='row-name']").map(name => name.text())).toEqual(["Chip", "Missions"]);
    });

    // The sidebar's line is what members read, as the server previews it on load: a mention by
    // name, never its token.
    test("shows a post just made in the sidebar's line as members read it, a mention by its name", async () => {
        const chip = bot("b1", "Chip");
        const token = "<@a0000001-0000-4000-8000-000000000000>";
        const made = post(9, `${token} prayer meeting tonight`);
        made.message.pieces = [{ type: "mention", text: "@Anna Reyes", person_alias_guid: "a0000001-0000-4000-8000-000000000000" }, { type: "text", text: " prayer meeting tonight" }];
        answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]), PostNow: () => ok(made) });
        const wrapper = await draw({ bots: [chip] });

        await pickPrayer(wrapper);
        wrapper.findComponent(Composer).vm.$emit("send", `${token} prayer meeting tonight`);
        await flushPromises();

        expect(wrapper.get("[data-testid='row-preview']").text()).toBe("@Anna Reyes prayer meeting tonight");
    });

    // An answer about a bot no longer open is that bot's: it moves the bot in the list, and says
    // nothing on the bot now open, nor gives it the first bot's channels.
    test("keeps a late on or off answer to its own bot", async () => {
        const chip = bot("b1", "Chip", { isActive: false });
        const github = bot("b2", "GitHub");
        let release: (value: unknown) => void = () => undefined;
        answer({
            OpenBot: payload => ok(detail(payload.botIdKey === "b1" ? chip : github)),
            GetChannels: payload => ok(payload.botIdKey === "b1" ? [prayer] : []),
            SetActive: () => new Promise(resolve => release = resolve)
        });
        const wrapper = await draw({ bots: [chip, github] });

        await wrapper.get("[data-testid='switch-bot-on'] [role='switch']").trigger("click");
        // GitHub is listed first, as Chip is under Turned off
        await wrapper.findAll("[data-testid='bot-row']").find(row => row.text().includes("GitHub"))?.trigger("click");
        await flushPromises();
        release(ok({ ...chip, isActive: true }));
        await flushPromises();

        expect(wrapper.get("[data-testid='header-title']").text()).toBe("GitHub");
        expect(actions().filter(action => action === "GetChannels")).toHaveLength(1);
        await wrapper.get("[data-testid='bot-to-input']").setValue("pray");
        await wrapper.get("[data-testid='bot-to-input']").trigger("focus");
        expect(wrapper.find("[data-testid='bot-to-option']").exists()).toBe(false);
    });

    test("says a late refusal to turn a bot on or off by that bot's name while another is open", async () => {
        const chip = bot("b1", "Chip");
        const github = bot("b2", "GitHub");
        let release: (value: unknown) => void = () => undefined;
        answer({
            OpenBot: payload => ok(detail(payload.botIdKey === "b1" ? chip : github)),
            GetChannels: () => ok([prayer]),
            SetActive: () => new Promise(resolve => release = resolve)
        });
        const wrapper = await draw({ bots: [chip, github] });

        await wrapper.get("[data-testid='switch-bot-on'] [role='switch']").trigger("click");
        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();
        release({ isSuccess: false, data: null, errorMessage: "It could not be turned off." });
        await flushPromises();

        expect(wrapper.get("[data-testid='bots-error']").text()).toBe("Chip: It could not be turned off.");
    });

    // A change's answer is its bot's, wherever the reader is by the time it comes.
    describe("a change answered after the reader has moved on", () => {
        const chip = bot("b1", "Chip");
        const refusal = "This post can't be changed now.";
        let posts = [post(1, "Serve Day is Saturday"), post(2, "Doors open at 6")];
        let release: Array<(value: unknown) => void> = [];
        let githubOpens: () => unknown;

        const open = async (wrapper: VueWrapper, index: number): Promise<void> => {
            await wrapper.findAll("[data-testid='bot-row']")[index].trigger("click");
            await flushPromises();
        };
        const press = async (wrapper: VueWrapper, label: string, index = 0): Promise<void> => {
            await wrapper.findAll("[data-testid='bot-post']")[index].get(`[aria-label='${label}']`).trigger("click");
        };
        const saveEdit = async (wrapper: VueWrapper, words: string, index = 0): Promise<void> => {
            await press(wrapper, "Edit post", index);
            await typeEdit(wrapper, words);
            await wrapper.get("[data-testid='edit-save']").trigger("click");
        };
        const confirmDelete = async (wrapper: VueWrapper, index = 0): Promise<void> => {
            await press(wrapper, "Delete post", index);
            await wrapper.get("[data-testid='dialog-confirm']").trigger("click");
        };
        const settle = async (value: unknown): Promise<void> => {
            release.shift()?.(value);
            await flushPromises();
        };
        const said = (wrapper: VueWrapper): string | null => wrapper.find("[data-testid='bots-error']").exists() ? wrapper.get("[data-testid='bots-error']").text() : null;
        const words = (wrapper: VueWrapper): string[] => wrapper.findAll("[data-testid='bot-feed'] [data-testid='message-body']").map(body => body.text());

        async function drawTwo(): Promise<VueWrapper> {
            const held = (): Promise<unknown> => new Promise(resolve => release.push(resolve));
            answer({
                OpenBot: payload => payload.botIdKey === "b1" ? ok(detail(chip, posts)) : githubOpens(),
                GetChannels: () => ok([prayer]),
                EditPost: held,
                RemovePost: held,
                SetActive: held
            });
            return await draw({ bots: [{ ...chip, lastPostPreview: "Doors open at 6" }, bot("b2", "GitHub")] });
        }

        beforeEach(() => {
            posts = [post(1, "Serve Day is Saturday"), post(2, "Doors open at 6")];
            release = [];
            githubOpens = () => ok(detail(bot("b2", "GitHub"), [post(9, "Build passed")]));
        });

        test.each([
            ["edit", (wrapper: VueWrapper) => saveEdit(wrapper, "Serve Day is Sunday")],
            ["delete", (wrapper: VueWrapper) => confirmDelete(wrapper)],
            ["turn off", (wrapper: VueWrapper) => wrapper.get("[data-testid='switch-bot-on'] [role='switch']").trigger("click")]
        ])("a refused %s is said by its bot's name while another is open, and stays until it is closed", async (_name, change) => {
            const wrapper = await drawTwo();
            await change(wrapper);
            await open(wrapper, 1);
            await settle(refused(refusal));
            expect(said(wrapper)).toBe(`Chip: ${refusal}`);

            await open(wrapper, 0);
            expect(said(wrapper)).toBe(refusal);
            expect(words(wrapper)).toEqual(["Serve Day is Saturday", "Doors open at 6"]);

            await open(wrapper, 1);
            await open(wrapper, 0);
            expect(said(wrapper)).toBe(refusal);

            await wrapper.get("[data-testid='bots-error'] [aria-label='Dismiss']").trigger("click");
            expect(said(wrapper)).toBeNull();
        });

        test("a refusal that lands while another bot is still opening is kept as the reader picks again", async () => {
            const wrapper = await drawTwo();
            let openGitHub: (value: unknown) => void = () => undefined;
            githubOpens = () => new Promise(resolve => openGitHub = resolve);
            await saveEdit(wrapper, "Serve Day is Sunday");
            await open(wrapper, 1);
            await settle(refused(refusal));
            await open(wrapper, 1);
            openGitHub(ok(detail(bot("b2", "GitHub"))));
            await flushPromises();
            expect(said(wrapper)).toBe(`Chip: ${refusal}`);

            await open(wrapper, 0);
            expect(said(wrapper)).toContain(refusal);
        });

        test("an edit made shows its words with another post open in the editor, whose own words stay", async () => {
            const wrapper = await drawTwo();
            await saveEdit(wrapper, "Serve Day is Sunday");
            await press(wrapper, "Edit post", 1);
            await typeEdit(wrapper, "Doors open at 7");
            await settle(ok(post(1, "Serve Day is Sunday")));

            expect(words(wrapper)).toContain("Serve Day is Sunday");
            expect(wrapper.get("[data-testid='edit-input']").element.textContent).toContain("Doors open at 7");
        });

        test("an edit refused with another post open in the editor is said over the feed, not in that editor", async () => {
            const wrapper = await drawTwo();
            await saveEdit(wrapper, "Serve Day is Sunday");
            await press(wrapper, "Edit post", 1);
            await settle(refused(refusal));

            expect(said(wrapper)).toContain(refusal);
            expect(wrapper.find("[data-testid='edit-error']").exists()).toBe(false);

            await typeEdit(wrapper, "Doors open at 7");
            await wrapper.get("[data-testid='edit-save']").trigger("click");
            expect(said(wrapper)).toBe(refusal);
        });

        const offers = (wrapper: VueWrapper, index = 0): boolean => wrapper.findAll("[data-testid='bot-post']")[index].find("[data-testid='bot-post-tools']").exists();
        const rowStates = (wrapper: VueWrapper): Array<string | undefined> => wrapper.findAll("[data-testid='bot-feed'] [data-testid='message-row']").map(row => row.attributes("data-state"));

        // One change of a post at a time, so no answer can undo a later one's.
        test("a post can't be deleted until its edit is answered, so the edit never brings it back", async () => {
            const wrapper = await drawTwo();
            await saveEdit(wrapper, "Doors open at 7", 1);
            await press(wrapper, "Edit post", 0);
            expect(offers(wrapper, 1)).toBe(false);

            await settle(ok(post(2, "Doors open at 7")));
            await confirmDelete(wrapper, 1);
            await settle(ok(null));
            expect(rowStates(wrapper)).toEqual(["message"]);
            expect(wrapper.findAll("[data-testid='bot-row']")[0].text()).toContain("Serve Day is Saturday");
        });

        test("a post can't be edited again until its edit is answered, so the newer words stay", async () => {
            const wrapper = await drawTwo();
            await saveEdit(wrapper, "Doors open at 7", 1);
            await press(wrapper, "Edit post", 0);
            expect(offers(wrapper, 1)).toBe(false);

            await settle(ok(post(2, "Doors open at 7")));
            await saveEdit(wrapper, "Doors open at 8", 1);
            await settle(ok(post(2, "Doors open at 8")));
            expect(words(wrapper)).toEqual(["Serve Day is Saturday", "Doors open at 8"]);
            expect(wrapper.findAll("[data-testid='bot-row']")[0].text()).toContain("Doors open at 8");
        });

        test("a post still waits for its edit's answer when its bot is opened again", async () => {
            const wrapper = await drawTwo();
            await saveEdit(wrapper, "Serve Day is Sunday");
            await open(wrapper, 1);
            await open(wrapper, 0);
            expect([offers(wrapper, 0), offers(wrapper, 1)]).toEqual([false, true]);

            await settle(ok(post(1, "Serve Day is Sunday")));
            expect(offers(wrapper, 0)).toBe(true);
            expect(words(wrapper)).toEqual(["Serve Day is Sunday", "Doors open at 6"]);
        });

        test("a post being deleted can't be opened in the editor, and can again once the delete is refused", async () => {
            const wrapper = await drawTwo();
            await confirmDelete(wrapper);
            await flushPromises();
            expect(offers(wrapper)).toBe(false);

            await settle(refused(refusal));
            await press(wrapper, "Edit post");
            expect(wrapper.get("[data-testid='edit-input']").element.textContent).toContain("Serve Day is Saturday");
        });

        test("two refusals are both said, neither hiding the other", async () => {
            const wrapper = await drawTwo();
            await saveEdit(wrapper, "Serve Day is Sunday");
            await confirmDelete(wrapper, 1);
            await open(wrapper, 1);
            await settle(refused("The edit was refused."));
            await settle(refused("The delete was refused."));
            const all = (): string[] => wrapper.findAll("[data-testid='bots-error']").map(notice => notice.text());
            expect(all()).toEqual(["Chip: The edit was refused.", "Chip: The delete was refused."]);

            await open(wrapper, 0);
            expect(all()).toEqual(["The edit was refused.", "The delete was refused."]);
            await wrapper.get("[data-testid='bots-error'] [aria-label='Dismiss']").trigger("click");
            expect(all()).toEqual(["The delete was refused."]);
        });

        // One line for each thing asked: what became of it last, and nothing once it went through.
        test.each([
            ["edit", async (wrapper: VueWrapper) => {
                await saveEdit(wrapper, "Serve Day is Sunday");
                await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
            }, ok(post(1, "Serve Day is Sunday"))],
            ["delete", (wrapper: VueWrapper) => confirmDelete(wrapper), ok(null)],
            ["turn off", (wrapper: VueWrapper) => wrapper.get("[data-testid='switch-bot-on'] [role='switch']").trigger("click"), ok({ ...chip, isActive: false })]
        ])("the same %s refused again replaces its refusal, and once it goes through takes it away, another's left", async (_name, change, made) => {
            const wrapper = await drawTwo();
            const all = (): string[] => wrapper.findAll("[data-testid='bots-error']").map(notice => notice.text().replace("Chip: ", ""));
            await confirmDelete(wrapper, 1);
            await settle(refused("Another post's refusal."));

            for (const sentence of ["Refused once.", "Refused twice."]) {
                await change(wrapper);
                await settle(refused(sentence));
                expect(all()).toEqual(["Another post's refusal.", sentence]);
                await open(wrapper, 0);
            }

            await change(wrapper);
            await settle(made);
            expect(all()).toEqual(["Another post's refusal."]);
        });

        test("an edit refused in its editor in view leaves no older refusal of it over the page", async () => {
            const wrapper = await drawTwo();
            await saveEdit(wrapper, "Serve Day is Sunday");
            await open(wrapper, 1);
            await settle(refused("Refused once."));
            await open(wrapper, 0);
            await saveEdit(wrapper, "Serve Day is Monday");
            await settle(refused("Refused twice."));
            expect(wrapper.get("[data-testid='edit-error']").text()).toBe("Refused twice.");
            expect(said(wrapper)).toBeNull();
        });

        const gone = (one: BotPost): BotPost => ({ ...one, message: { ...one.message, deleted_at: "2026-12-22T00:00:00Z" } });
        const refresh = async (): Promise<void> => {
            document.dispatchEvent(new Event("visibilitychange"));
            await flushPromises();
        };
        const comeBack = async (wrapper: VueWrapper): Promise<void> => {
            await open(wrapper, 1);
            await open(wrapper, 0);
        };

        // A second tab can change the post while this one waits, and the feed read again since then knows better.
        test.each([
            ["deleted, by a reader who left and came back", comeBack, gone(post(2, "Doors open at 6")), ["message"], "Serve Day is Saturday"],
            ["edited again, by a reader who left and came back", comeBack, post(2, "Doors open at 8"), ["message", "message"], "Doors open at 8"],
            ["deleted, by a reader back on the tab", refresh, gone(post(2, "Doors open at 6")), ["message"], "Serve Day is Saturday"],
            ["edited again, by a reader back on the tab", refresh, post(2, "Doors open at 8"), ["message", "message"], "Doors open at 8"]
        ])("an edit's late answer never replaces a post since seen %s", async (_name, readAgain, now, states, line) => {
            const wrapper = await drawTwo();
            await saveEdit(wrapper, "Doors open at 7", 1);
            posts = [posts[0], now];
            await readAgain(wrapper);
            await settle(ok(post(2, "Doors open at 7")));

            expect(rowStates(wrapper)).toEqual(states);
            expect(wrapper.get("[data-testid='bot-feed']").text()).not.toContain("Doors open at 7");
            expect(wrapper.findAll("[data-testid='bot-row']")[0].text()).toContain(line);
            expect(wrapper.find("[data-testid='edit-input']").exists()).toBe(false);
        });

        test.each([["gone", []], ["deleted", [gone(post(2, "Doors open at 6"))]]])("a refused edit is said over the page when a reading shows its post %s, and its editor with it", async (_name, left) => {
            const wrapper = await drawTwo();
            await saveEdit(wrapper, "Doors open at 7", 1);
            posts = [posts[0], ...left];
            await refresh();
            expect(wrapper.find("[data-testid='edit-input']").exists()).toBe(false);

            await settle(refused(refusal));
            expect(said(wrapper)).toBe(refusal);
        });

        test("an edit of a post on an older page shows its words with another post open in the editor", async () => {
            const wrapper = await drawTwo();
            posts = [post(1, "Serve Day is Saturday"), post(2, "Doors open at 6")];
            await saveEdit(wrapper, "Serve Day is Sunday");
            await press(wrapper, "Edit post", 1);
            // the newest page no longer reaches the edited post
            answer({ OpenBot: () => ok(detail(chip, [posts[1]], { nextCursor: 2 })) });
            await settle(ok(post(1, "Serve Day is Sunday")));
            expect(words(wrapper)).toContain("Serve Day is Sunday");
        });

        // The Delete button goes with the post's tools, so what opened the question can't take focus back.
        test.each([["refused stays there", refused(refusal), 1], ["made goes to the post after it", ok(null), 2]])("focus rests on the post's row once its delete is confirmed, and after it is %s", async (_name, answered, focusedId) => {
            const wrapper = await drawTwo();
            wrapper.findAll("[data-testid='bot-post']")[0].get<HTMLElement>("[aria-label='Delete post']").element.focus();
            await confirmDelete(wrapper);
            await flushPromises();
            const row = wrapper.findAll("[data-testid='bot-feed'] [data-testid='message-row']")[0];
            expect(document.activeElement).toBe(row.element);

            await settle(answered);
            const first = wrapper.findAll("[data-testid='bot-feed'] [data-testid='message-row']")[0];
            expect(first.attributes("data-message-id")).toBe(String(focusedId));
            expect(document.activeElement).toBe(first.element);
        });

        test.each([
            ["edit", (wrapper: VueWrapper) => saveEdit(wrapper, "Doors open at 7", 1), ok(post(2, "Doors open at 7")), [post(1, "Serve Day is Saturday"), post(2, "Doors open at 7")], "Doors open at 7"],
            ["delete", (wrapper: VueWrapper) => confirmDelete(wrapper, 1), ok(null), [post(1, "Serve Day is Saturday")], "Serve Day is Saturday"]
        ])("the %s is made: its own bot's line in the list moves, and the open bot's feed stays", async (_name, change, made, after, line) => {
            const wrapper = await drawTwo();
            await change(wrapper);
            await open(wrapper, 1);
            posts = after;
            await settle(made);

            expect(wrapper.findAll("[data-testid='bot-row']")[0].text()).toContain(line);
            expect(words(wrapper)).toEqual(["Build passed"]);
        });
    });

    // Words typed for one bot are that bot's, as chat keeps a draft for each conversation: they
    // never post as another, and they are there again on coming back.
    test("keeps the words typed for each bot with that bot, and never carries them to another", async () => {
        const chip = bot("b1", "Chip");
        const github = bot("b2", "GitHub");
        answer({ OpenBot: payload => ok(detail(payload.botIdKey === "b1" ? chip : github)), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [chip, github] });

        wrapper.findComponent(Composer).vm.$emit("update:text", "Chip's words");
        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();
        expect(wrapper.findComponent(Composer).props("text")).toBe("");

        await wrapper.findAll("[data-testid='bot-row']")[0].trigger("click");
        await flushPromises();
        expect(wrapper.findComponent(Composer).props("text")).toBe("Chip's words");
    });

    test("empties only the box of the bot a post went out as, when it lands after another bot is opened", async () => {
        const chip = bot("b1", "Chip");
        const github = bot("b2", "GitHub");
        let release: (value: unknown) => void = () => undefined;
        answer({
            OpenBot: payload => ok(detail(payload.botIdKey === "b1" ? chip : github)),
            GetChannels: () => ok([prayer]),
            PostNow: () => new Promise(resolve => release = resolve)
        });
        const wrapper = await draw({ bots: [chip, github] });

        await pickPrayer(wrapper);
        wrapper.findComponent(Composer).vm.$emit("update:text", "Hello");
        wrapper.findComponent(Composer).vm.$emit("send", "Hello");
        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();
        wrapper.findComponent(Composer).vm.$emit("update:text", "GitHub's words");
        release(ok(post(9, "Hello")));
        await flushPromises();
        expect(wrapper.findComponent(Composer).props("text")).toBe("GitHub's words");

        await wrapper.findAll("[data-testid='bot-row']")[0].trigger("click");
        await flushPromises();
        expect(wrapper.findComponent(Composer).props("text")).toBe("");
    });

    // Rock made the post but could not read it back: it is posted, so its words are never offered
    // again, and the newest page is read again to show it.
    test("takes a post Rock made but could not read back as made: the box empties and the newest page is read again", async () => {
        const chip = bot("b1", "Chip");
        let opens = 0;
        answer({
            OpenBot: () => ++opens === 1 ? ok(detail(chip)) : ok(detail({ ...chip, lastPostPreview: "Hello" }, [post(9, "Hello")])),
            GetChannels: () => ok([prayer]),
            PostNow: () => ok(null)
        });
        const wrapper = await draw({ bots: [chip] });

        await pickPrayer(wrapper);
        wrapper.findComponent(Composer).vm.$emit("update:text", "Hello");
        wrapper.findComponent(Composer).vm.$emit("send", "Hello");
        await flushPromises();

        expect(wrapper.findComponent(Composer).props("text")).toBe("");
        expect(wrapper.find("[data-testid='bot-refusal']").exists()).toBe(false);
        expect(actions().filter(action => action === "OpenBot")).toHaveLength(2);
        expect(wrapper.get("[data-testid='bot-feed']").text()).toContain("Hello");
        expect(wrapper.get("[data-testid='row-preview']").text()).toBe("Hello");
        expect(wrapper.findComponent(BotBox).props("channel")).toEqual(prayer);
    });

    test("takes an edit Rock made but could not read back as made: the editor closes and the newest page is read again", async () => {
        const chip = bot("b1", "Chip");
        let opens = 0;
        answer({
            OpenBot: () => ok(detail(chip, [post(1, ++opens === 1 ? "Serve Day is Saturday" : "Serve Day is next Saturday!")])),
            GetChannels: () => ok([prayer]),
            EditPost: () => ok(null)
        });
        const wrapper = await draw({ bots: [chip] });

        await wrapper.get("[aria-label='Edit post']").trigger("click");
        await flushPromises();
        await typeEdit(wrapper, "Serve Day is next Saturday!");
        await wrapper.get("[data-testid='edit-save']").trigger("click");
        await flushPromises();

        expect(wrapper.find("[data-testid='edit-input']").exists()).toBe(false);
        expect(actions().filter(action => action === "OpenBot")).toHaveLength(2);
        expect(wrapper.get("[data-testid='bot-feed'] [data-testid='message-body']").text()).toBe("Serve Day is next Saturday!");
    });

    test("says an edit was saved, not that a post was made, where neither the edit nor the newest page could be read", async () => {
        let opens = 0;
        answer({
            OpenBot: () => ++opens === 1 ? ok(detail(bot("b1", "Chip"), [post(1, "Serve Day is Saturday")])) : refused("Chat could not be reached."),
            GetChannels: () => ok([prayer]),
            EditPost: () => ok(null)
        });
        const wrapper = await draw({ bots: [bot("b1", "Chip")] });

        await wrapper.get("[aria-label='Edit post']").trigger("click");
        await typeEdit(wrapper, "Serve Day is next Saturday!");
        await wrapper.get("[data-testid='edit-save']").trigger("click");
        await flushPromises();

        expect(wrapper.findAll("[data-testid='bots-error']").map(notice => notice.text())).toEqual(["Your change was saved. Reload the page to see it."]);
    });

    describe("an edit of a bot belongs to the dialog it was opened in", () => {
        const typed = (wrapper: VueWrapper, testId: string): string => (wrapper.get(`[data-testid='${testId}']`).element as HTMLInputElement).value;
        const press = async (wrapper: VueWrapper, testId: string): Promise<void> => {
            await wrapper.get(`[data-testid='${testId}']`).trigger("click");
            await flushPromises();
        };
        const choose = async (wrapper: VueWrapper, index: number): Promise<void> => {
            await wrapper.findAll("[data-testid='bot-row']")[index].trigger("click");
            await flushPromises();
        };

        // Another tab looked at and come back from is a read of the bot, as a scheduled post's minute is.
        test("keeps the words typed as the page reads the bot again", async () => {
            answer({ OpenBot: () => ok(detail(bot("b1", "Chip"))), GetChannels: () => ok([prayer]) });
            const wrapper = await draw({ bots: [bot("b1", "Chip")] });

            await press(wrapper, "bot-edit");
            await wrapper.get("[data-testid='bot-name']").setValue("Chip the Puppet");
            await wrapper.get("[data-testid='bot-description']").setValue("Not saved yet");
            document.dispatchEvent(new Event("visibilitychange"));
            await flushPromises();

            expect(actions().filter(action => action === "OpenBot")).toHaveLength(2);
            expect(typed(wrapper, "bot-name")).toBe("Chip the Puppet");
            expect(typed(wrapper, "bot-description")).toBe("Not saved yet");
        });

        test("never gives a bot the photo picked for another, whose dialog was canceled while it uploaded", async () => {
            let finish: (value: unknown) => void = () => undefined;
            mockUpload.mockImplementation(() => new Promise(resolve => finish = resolve));
            const bots = [bot("b1", "Chip", { photoUrl: "/chip.png" }), bot("b2", "GitHub", { photoUrl: "/github.png" })];
            answer({
                OpenBot: payload => ok(detail(bots.find(one => one.idKey === payload.botIdKey) ?? bots[0])),
                GetChannels: () => ok([prayer]),
                SaveBot: () => ok(bots[1])
            });
            const wrapper = await draw({ bots });

            await press(wrapper, "bot-edit");
            const input = wrapper.get("[data-testid='bot-photo-file']");
            Object.defineProperty(input.element, "files", { value: [new File(["x"], "chip.png", { type: "image/png" })] });
            await input.trigger("change");
            await press(wrapper, "dialog-cancel");
            await choose(wrapper, 1);
            await press(wrapper, "bot-edit");
            expect(wrapper.get("[data-testid='dialog-confirm']").attributes("aria-busy")).not.toBe("true");

            finish({ value: "file-for-chip", text: "chip.png" });
            await flushPromises();
            await press(wrapper, "dialog-confirm");

            expect(mockInvoke).toHaveBeenCalledWith("SaveBot", expect.objectContaining({ botIdKey: "b2", isPhotoChanged: false, photoFileGuid: null }));
        });

        // Edit pressed on the bot still shown while the one picked after it loads.
        test("saves the bot it was opened on, whichever bot the page has opened since", async () => {
            const chip = bot("b1", "Chip");
            const github = bot("b2", "GitHub");
            let load: () => void = () => undefined;
            answer({
                OpenBot: payload => payload.botIdKey === "b1" ? ok(detail(chip)) : new Promise(resolve => load = () => resolve(ok(detail(github)))),
                GetChannels: () => ok([prayer]),
                SaveBot: () => ok({ ...chip, name: "Chip the Puppet" })
            });
            const wrapper = await draw({ bots: [chip, github] });

            await choose(wrapper, 1);
            await press(wrapper, "bot-edit");
            await wrapper.get("[data-testid='bot-name']").setValue("Chip the Puppet");
            load();
            await flushPromises();
            expect(wrapper.get("[data-testid='header-title']").text()).toBe("GitHub");
            expect(wrapper.get(".chat-dialog-title").text()).toBe("Edit Chip");
            await press(wrapper, "dialog-confirm");

            expect(mockInvoke).toHaveBeenCalledWith("SaveBot", expect.objectContaining({ botIdKey: "b1", name: "Chip the Puppet" }));
        });

        // Nobody knows what Rock holds of a fact whose save was not answered, so it is sent whatever it is now.
        test.each([
            ["description", "bot-description", "", "Temporary instructions"],
            ["name", "bot-name", "Welcome Bot", "Temporary Bot"]
        ])("sends the %s again once its save was not answered, though it is back as it was", async (fact, testId, original, sent) => {
            const welcome = bot("b1", "Welcome Bot", { description: "" });
            let held = { ...welcome };
            let saves = 0;
            answer({
                OpenBot: () => ok(detail({ ...held })),
                GetChannels: () => ok([prayer]),
                SaveBot: payload => {
                    held = { ...held, name: payload.name as string ?? held.name, description: payload.description as string ?? held.description };
                    return ++saves === 1 ? refused(null, 0) : ok({ ...held });
                }
            });
            const wrapper = await draw({ bots: [welcome] });

            await press(wrapper, "bot-edit");
            await wrapper.get(`[data-testid='${testId}']`).setValue(sent);
            await press(wrapper, "dialog-confirm");
            expect(wrapper.find("[data-testid='bot-dialog-error']").exists()).toBe(true);

            await wrapper.get(`[data-testid='${testId}']`).setValue(original);
            await press(wrapper, "dialog-confirm");
            expect(mockInvoke).toHaveBeenLastCalledWith("SaveBot", expect.objectContaining({ name: null, description: null, [fact]: original }));

            await press(wrapper, "bot-edit");
            expect(typed(wrapper, testId)).toBe(original);
        });

        // Closed sooner, the save's answer would land on whichever dialog was opened next.
        test("stays open until its save is answered", async () => {
            const chip = bot("b1", "Chip");
            let finish: (value: unknown) => void = () => undefined;
            answer({ OpenBot: () => ok(detail(chip)), GetChannels: () => ok([prayer]), SaveBot: () => new Promise(resolve => finish = resolve) });
            const wrapper = await draw({ bots: [chip] });

            await press(wrapper, "bot-edit");
            await press(wrapper, "dialog-confirm");
            expect(wrapper.get("[data-testid='dialog-cancel']").attributes("disabled")).toBeDefined();
            await wrapper.get("[data-testid='dialog']").trigger("keydown", { key: "Escape" });
            expect(wrapper.find("[data-testid='dialog']").exists()).toBe(true);

            finish(refused("A bot named Chip already exists."));
            await flushPromises();
            expect(wrapper.get("[data-testid='bot-dialog-error']").text()).toContain("A bot named Chip already exists.");
            await press(wrapper, "dialog-cancel");
            expect(wrapper.find("[data-testid='dialog']").exists()).toBe(false);
        });
    });

    test("never shows the last bot's load error under the next bot's header while it opens", async () => {
        const chip = bot("b1", "Chip");
        const github = bot("b2", "GitHub");
        const missions = bot("b3", "Missions");
        answer({
            OpenBot: payload => payload.botIdKey === "b1" ? ok(detail(chip))
                : payload.botIdKey === "b2" ? { isSuccess: false, data: null, errorMessage: "Chat could not be reached. Try again in a few minutes." }
                    : new Promise(() => undefined),
            GetChannels: () => ok([prayer])
        });
        const wrapper = await draw({ bots: [chip, github, missions] });

        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();
        expect(wrapper.get("[data-testid='bots-load-error']").text()).toContain("Chat could not be reached");

        await wrapper.findAll("[data-testid='bot-row']")[2].trigger("click");
        await flushPromises();
        expect(wrapper.find("[data-testid='bots-load-error']").exists()).toBe(false);
        expect(wrapper.get("[data-testid='header-title']").text()).toBe("Missions");
    });

    test("names the bot being opened while the page's first one is on its way", async () => {
        answer({ OpenBot: () => new Promise(() => undefined) });
        const wrapper = await draw({ bots: [bot("b1", "Chip")] });

        expect(wrapper.get("[data-testid='header-title']").text()).toBe("Chip");
        expect(wrapper.find("[data-testid='header-about']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-box']").exists()).toBe(false);
    });

    // A post out is its own bot's: another bot's box, words and sidebar line are not held by it.
    test("locks the box only for the bot whose post is out", async () => {
        const chip = bot("b1", "Chip");
        const github = bot("b2", "GitHub");
        answer({
            OpenBot: payload => ok(detail(payload.botIdKey === "b1" ? chip : github)),
            GetChannels: () => ok([prayer]),
            PostNow: () => new Promise(() => undefined)
        });
        const wrapper = await draw({ bots: [chip, github] });

        await pickPrayer(wrapper);
        wrapper.findComponent(Composer).vm.$emit("update:text", "Hello");
        wrapper.findComponent(Composer).vm.$emit("send", "Hello");
        await flushPromises();
        expect(wrapper.findComponent(Composer).props("isDisabled")).toBe(true);

        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();
        await pickPrayer(wrapper);
        wrapper.findComponent(Composer).vm.$emit("update:text", "GitHub's words");
        await flushPromises();
        expect(wrapper.findComponent(Composer).props("isDisabled")).toBe(false);

        await wrapper.findAll("[data-testid='bot-row']")[0].trigger("click");
        await flushPromises();
        expect(wrapper.findComponent(Composer).props("isDisabled")).toBe(true);
    });

    test("gives the sidebar the post of a bot no longer open when it lands", async () => {
        const chip = bot("b1", "Chip");
        const github = bot("b2", "GitHub");
        let release: (value: unknown) => void = () => undefined;
        answer({
            OpenBot: payload => ok(detail(payload.botIdKey === "b1" ? chip : github)),
            GetChannels: () => ok([prayer]),
            PostNow: () => new Promise(resolve => release = resolve)
        });
        const wrapper = await draw({ bots: [chip, github] });

        await pickPrayer(wrapper);
        wrapper.findComponent(Composer).vm.$emit("send", "Prayer meeting tonight");
        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();
        release(ok(post(9, "Prayer meeting tonight")));
        await flushPromises();

        const chipRow = wrapper.findAll("[data-testid='bot-row']").find(row => row.text().includes("Chip"));
        expect(chipRow?.get("[data-testid='row-preview']").text()).toBe("Prayer meeting tonight");
        expect(wrapper.get("[data-testid='header-title']").text()).toBe("GitHub");
    });

    // To is part of what was typed for a bot: words typed for Chip to Prayer Requests never go
    // out to a channel picked later for another bot.
    test("keeps the channel picked in To with each bot's words", async () => {
        const chip = bot("b1", "Chip");
        const github = bot("b2", "GitHub");
        answer({ OpenBot: payload => ok(detail(payload.botIdKey === "b1" ? chip : github)), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [chip, github] });

        await pickPrayer(wrapper);
        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();
        expect(wrapper.findComponent(BotBox).props("channel")).toBeNull();

        await wrapper.findAll("[data-testid='bot-row']")[0].trigger("click");
        await flushPromises();
        expect(wrapper.findComponent(BotBox).props("channel")).toEqual(prayer);
    });
});

// A phone is chat's one-column frame: one pane at a time, the list of bots first, then the bot's
// feed with To and the box, then the side panel as its own pane over the feed. The block's width
// decides it, as chat's own does, at the sidebar's and the conversation's least widths.
describe("the Chat Bots page on a phone", () => {
    let widths: Array<(entries: Array<{ contentRect: { width: number } }>) => void> = [];

    beforeEach(() => {
        mockInvoke.mockReset();
        widths = [];
        window.ResizeObserver = class {
            constructor(callback: (entries: Array<{ contentRect: { width: number } }>) => void) {
                widths.push(callback);
            }

            observe(): void { /* The width is told by the spec. */ }
            unobserve(): void { /* As above. */ }
            disconnect(): void { /* As above. */ }
        } as unknown as typeof ResizeObserver;
    });

    afterEach(() => {
        document.body.innerHTML = "";
    });

    async function drawAt(width: number, canPost = true): Promise<VueWrapper> {
        const chip = bot("b1", "Chip", { canPost });
        answer({ OpenBot: () => ok(detail(chip, [post(1, "Serve Day is this Saturday!")])), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [chip, bot("b2", "GitHub")] });
        widths.forEach(told => told([{ contentRect: { width } }]));
        await flushPromises();
        return wrapper;
    }

    const page = (wrapper: VueWrapper): ReturnType<VueWrapper["get"]> => wrapper.get("[data-testid='chat-bots']");

    // Enter on a post, or a hold, opens its two tools, which only someone who may post as the bot has.
    test.each([["someone who may post", true, "dialog"], ["someone who may only look", false, undefined]] as const)("a post says to %s whether it opens a dialog, as Enter on it then does", async (_who, canPost, popup) => {
        const wrapper = await drawAt(375, canPost);
        await wrapper.findAll("[data-testid='bot-row']")[0].trigger("click");
        await flushPromises();
        const post = wrapper.get<HTMLElement>("[data-testid='bot-post'] [data-testid='message-row']");

        expect(post.attributes("aria-haspopup")).toBe(popup);
        post.element.focus();
        await post.trigger("keydown", { key: "Enter" });
        expect(document.querySelector("[data-testid='sheet']") !== null).toBe(canPost);
    });

    // The list of no bots says nothing, so a phone shows the pane that does, the one that says it beside the list.
    test("with no bots shows the one word about that, and its New bot, in the list's place", async () => {
        const wrapper = await draw({ bots: [] });
        widths.forEach(told => told([{ contentRect: { width: 375 } }]));
        await flushPromises();

        expect(page(wrapper).attributes("data-phone")).toBe("true");
        expect(page(wrapper).attributes("data-pane")).not.toBe("list");
        expect(wrapper.findAll("[data-testid='bots-empty']")).toHaveLength(1);
        expect(wrapper.get(".chat-bots-main").find("[data-testid='bots-empty'] button").exists()).toBe(true);
    });

    test("shows the list first, a bot's feed and box once one is picked, and the header's Back returns to the list", async () => {
        const wrapper = await drawAt(375);

        expect(page(wrapper).attributes("data-phone")).toBe("true");
        expect(page(wrapper).attributes("data-pane")).toBe("list");

        await wrapper.findAll("[data-testid='bot-row']")[0].trigger("click");
        await flushPromises();
        expect(page(wrapper).attributes("data-pane")).toBe("bot");
        expect(wrapper.find("[data-testid='bot-box']").exists()).toBe(true);

        await wrapper.get("[data-testid='header-back']").trigger("click");
        expect(page(wrapper).attributes("data-pane")).toBe("list");
    });

    describe("a refusal is in view on whichever pane is shown", () => {
        let release: Array<(value: unknown) => void> = [];
        let comingUp: QueuedPost[] = [];
        const press = async (wrapper: VueWrapper, selector: string): Promise<void> => {
            await wrapper.get(selector).trigger("click");
            await flushPromises();
        };
        const pick = async (wrapper: VueWrapper, index: number): Promise<void> => {
            await wrapper.findAll("[data-testid='bot-row']")[index].trigger("click");
            await flushPromises();
        };
        const settle = async (value: unknown): Promise<void> => {
            release.shift()?.(value);
            await flushPromises();
        };
        const said = (wrapper: VueWrapper): string[] => wrapper.findAll("[data-testid='bots-error']").map(notice => notice.text());

        /** Whether the notice stands outside every pane, as a phone hides or covers all but one. */
        const isAbovePanes = (wrapper: VueWrapper): boolean => !wrapper.get("[data-testid='bots-error']").element.closest(".chat-bots-side-col, .chat-bots-main, .chat-bots-panel-col");
        const chooseFromSheet = async (wrapper: VueWrapper, label: string): Promise<void> => {
            await wrapper.get("[data-testid='bot-feed'] [data-testid='message-row']").trigger("keydown", { key: "Enter" });
            await wrapper.findAll(".chat-sheet-item").find(item => item.text() === label)?.trigger("click");
            await flushPromises();
        };

        async function drawChip(): Promise<VueWrapper> {
            const wrapper = await drawAt(375);
            release = [];
            comingUp = [queued("7", "2099-12-18T09:00")];
            const held = (): Promise<unknown> => new Promise(resolve => release.push(resolve));
            answer({
                OpenBot: payload => ok(payload.botIdKey === "b1" ? detail(bot("b1", "Chip"), [post(1, "Serve Day is this Saturday!")], { comingUp }) : detail(bot("b2", "GitHub"))),
                GetChannels: () => ok([prayer]),
                EditPost: held,
                EditScheduledPost: held,
                RemovePost: held,
                SetActive: held
            });
            await pick(wrapper, 0);
            return wrapper;
        }

        test.each([["the same bot", [0]], ["another bot first", [1, 0]]])("an edit refused behind the list is said there, and still after opening %s", async (_name, picks) => {
            const wrapper = await drawChip();
            await chooseFromSheet(wrapper, "Edit post");
            await typeEdit(wrapper, "Serve Day moved");
            await press(wrapper, "[data-testid='edit-save']");
            await press(wrapper, "[data-testid='header-back']");
            await settle(refused("The edit was refused."));
            expect(said(wrapper)).toEqual(["Chip: The edit was refused."]);
            expect(isAbovePanes(wrapper)).toBe(true);

            for (const index of picks) {
                await pick(wrapper, index);
            }
            expect(said(wrapper)).toEqual(["The edit was refused."]);
        });

        test("a scheduled post's edit refused behind the list is said there too", async () => {
            const wrapper = await drawChip();
            await wrapper.get("[data-testid='bot-queued']").trigger("keydown", { key: "Enter" });
            await wrapper.findAll(".chat-sheet-item").find(item => item.text() === "Edit post")?.trigger("click");
            await flushPromises();
            await typeEdit(wrapper, "Other words");
            await press(wrapper, "[data-testid='edit-save']");
            await press(wrapper, "[data-testid='header-back']");
            await settle(refused("The change was refused."));
            expect(said(wrapper)).toEqual(["Chip: The change was refused."]);
        });

        test("a scheduled post's edit whose answer was lost, and that a reading shows was made, is not said to have failed", async () => {
            const wrapper = await drawChip();
            await wrapper.get("[data-testid='bot-queued']").trigger("keydown", { key: "Enter" });
            await wrapper.findAll(".chat-sheet-item").find(item => item.text() === "Edit post")?.trigger("click");
            await flushPromises();
            await typeEdit(wrapper, "Other words");
            await press(wrapper, "[data-testid='edit-save']");
            await press(wrapper, "[data-testid='header-back']");
            comingUp = [queued("7", "2099-12-18T09:00", { body: "Other words", revision: 2 })];
            await settle(refused(null, 500));
            expect(said(wrapper)).toEqual([]);
        });

        test("a delete refused behind the panel is said there, and turning the bot off never clears it", async () => {
            const wrapper = await drawChip();
            await chooseFromSheet(wrapper, "Delete post");
            await press(wrapper, "[data-testid='dialog-confirm']");
            await press(wrapper, "[data-testid='header-about']");
            await settle(refused("The delete was refused."));
            expect(said(wrapper)).toEqual(["The delete was refused."]);
            expect(isAbovePanes(wrapper)).toBe(true);

            await press(wrapper, "[data-testid='switch-bot-on'] [role='switch']");
            await settle(ok(bot("b1", "Chip", { isActive: false })));
            await press(wrapper, "[data-testid='panel-back']");
            expect(said(wrapper)).toEqual(["The delete was refused."]);
        });

        test.each([["the same bot", [0]], ["another bot first", [1, 0]]])("a turn off refused behind the list is said there, and still after opening %s", async (_name, picks) => {
            const wrapper = await drawChip();
            await press(wrapper, "[data-testid='header-about']");
            await press(wrapper, "[data-testid='switch-bot-on'] [role='switch']");
            await press(wrapper, "[data-testid='panel-back']");
            await press(wrapper, "[data-testid='header-back']");
            await settle(refused("It could not be turned off."));
            expect(said(wrapper)).toEqual(["Chip: It could not be turned off."]);

            for (const index of picks) {
                await pick(wrapper, index);
            }
            expect(said(wrapper)).toEqual(["It could not be turned off."]);
        });
    });

    test("opens the side panel as its own pane over the feed, the panel's Back returning to the feed", async () => {
        const wrapper = await drawAt(375);
        await wrapper.findAll("[data-testid='bot-row']")[0].trigger("click");
        await flushPromises();

        expect(wrapper.find("[data-testid='bot-card']").exists()).toBe(false);
        await wrapper.get("[data-testid='header-about']").trigger("click");
        expect(page(wrapper).attributes("data-pane")).toBe("panel");
        expect(wrapper.find("[data-testid='bot-card']").exists()).toBe(true);

        await wrapper.get("[data-testid='panel-back']").trigger("click");
        expect(page(wrapper).attributes("data-pane")).toBe("bot");
        expect(wrapper.find("[data-testid='bot-card']").exists()).toBe(false);
    });

    // A pane taking the whole frame takes focus to its start, as chat's panels do, never leaving it on the page.
    test("puts focus on the panel's first control when About opens it, and back on About when it closes", async () => {
        const wrapper = await drawAt(375);
        await wrapper.findAll("[data-testid='bot-row']")[0].trigger("click");
        await flushPromises();

        await wrapper.get("[data-testid='header-about']").trigger("click");
        await flushPromises();
        expect(document.activeElement).toBe(wrapper.get("[data-testid='panel-back']").element);

        await wrapper.get("[data-testid='panel-back']").trigger("click");
        await flushPromises();
        expect(document.activeElement).toBe(wrapper.get("[data-testid='header-about']").element);
    });

    test("keeps Back when a bot fails to open, so the list is one press away", async () => {
        const chip = bot("b1", "Chip");
        const github = bot("b2", "GitHub");
        answer({
            OpenBot: payload => payload.botIdKey === "b1" ? ok(detail(chip)) : { isSuccess: false, data: null, errorMessage: "Chat could not be reached. Try again in a few minutes." },
            GetChannels: () => ok([prayer])
        });
        const wrapper = await draw({ bots: [chip, github] });
        widths.forEach(told => told([{ contentRect: { width: 375 } }]));
        await flushPromises();

        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();
        expect(wrapper.get("[data-testid='bots-load-error']").text()).toContain("Chat could not be reached. Try again in a few minutes.");

        await wrapper.get("[data-testid='header-back']").trigger("click");
        expect(page(wrapper).attributes("data-pane")).toBe("list");
    });

    test("keeps Back while the bot picked after one that failed to open is on its way", async () => {
        const bots = [bot("b1", "Chip"), bot("b2", "GitHub")];
        answer({ OpenBot: payload => payload.botIdKey === "b1" ? refused("Chat could not be reached.") : new Promise(() => undefined) });
        const wrapper = await draw({ bots });
        widths.forEach(told => told([{ contentRect: { width: 375 } }]));
        await flushPromises();

        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await flushPromises();
        expect(wrapper.get("[data-testid='header-title']").text()).toBe("GitHub");

        await wrapper.get("[data-testid='header-back']").trigger("click");
        expect(page(wrapper).attributes("data-pane")).toBe("list");
    });

    test("keeps Back in reach when the bot being opened fails behind the last one's panel", async () => {
        let fail: () => void = () => undefined;
        const bots = [bot("b1", "Chip"), bot("b2", "Blue")];
        answer({ OpenBot: payload => payload.botIdKey === "b1" ? ok(detail(bots[0])) : new Promise(resolve => fail = () => resolve(refused("Chat could not be reached."))), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots });
        widths.forEach(told => told([{ contentRect: { width: 375 } }]));
        await flushPromises();

        await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
        await wrapper.get("[data-testid='header-about']").trigger("click");
        expect(wrapper.get(".chat-bots-main").attributes("inert")).toBeDefined();

        fail();
        await flushPromises();
        expect(wrapper.get("[data-testid='bots-load-error']").text()).toContain("Chat could not be reached.");
        expect(wrapper.get(".chat-bots-main").attributes("inert")).toBeUndefined();

        await wrapper.get("[data-testid='header-back']").trigger("click");
        expect(page(wrapper).attributes("data-pane")).toBe("list");
    });

    test("opened at an address naming a bot, shows that bot's feed first, its Back returning to the list", async () => {
        const github = bot("b2", "GitHub");
        answer({ OpenBot: () => ok(detail(github)), GetChannels: () => ok([prayer]) });
        const wrapper = await draw({ bots: [bot("b1", "Chip"), github], selectedBotIdKey: "b2" });
        widths.forEach(told => told([{ contentRect: { width: 375 } }]));
        await flushPromises();

        expect(page(wrapper).attributes("data-pane")).toBe("bot");
        expect(wrapper.get("[data-testid='header-title']").text()).toBe("GitHub");

        await wrapper.get("[data-testid='header-back']").trigger("click");
        expect(page(wrapper).attributes("data-pane")).toBe("list");
    });

    test("wider than a phone, keeps the columns side by side with the first bot and its panel open", async () => {
        const wrapper = await drawAt(1200);

        expect(page(wrapper).attributes("data-phone")).toBe("false");
        expect(wrapper.find("[data-testid='header-back']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-card']").exists()).toBe(true);
    });

    // A laptop or a tablet holds two of the three columns. Chat settles that by its own widths, and
    // so does this page, so the box never loses its room to the panel.
    describe("too narrow for the bots, the feed and the panel side by side", () => {
        const press = async (wrapper: VueWrapper, id: string): Promise<void> => {
            await wrapper.get(`[data-testid='${id}']`).trigger("click");
            await flushPromises();
        };
        const isInert = (wrapper: VueWrapper, column: string): boolean => wrapper.get(column).attributes("inert") !== undefined;

        test.each([1024, 700])("at %i opens on the bots and the feed, About waiting to be asked for", async width => {
            const wrapper = await drawAt(width);

            expect(page(wrapper).attributes("data-panel-open")).toBe("false");
            expect(wrapper.get("[data-testid='header-about']").attributes("aria-expanded")).toBe("false");
        });

        test.each([1024, 700])("at %i About is laid over the feed, the bots in reach, takes focus, and gives it back as it closes", async width => {
            const wrapper = await drawAt(width);

            await press(wrapper, "header-about");
            expect(page(wrapper).attributes("data-panel-over")).toBe("true");
            expect(isInert(wrapper, ".chat-bots-main")).toBe(true);
            expect(isInert(wrapper, ".chat-bots-side-col")).toBe(false);
            expect(document.activeElement).toBe(wrapper.get("[data-testid='panel-close']").element);

            await press(wrapper, "panel-close");
            expect(isInert(wrapper, ".chat-bots-main")).toBe(false);
            expect(document.activeElement).toBe(wrapper.get("[data-testid='header-about']").element);
        });

        test("at 1024 a press on the covered feed closes About, and so does picking another bot", async () => {
            const wrapper = await drawAt(1024);
            await press(wrapper, "header-about");
            const shade = document.querySelector("[data-testid='scrim']")!;
            shade.dispatchEvent(new MouseEvent("pointerdown", { bubbles: true }));
            shade.dispatchEvent(new MouseEvent("click", { bubbles: true }));
            await flushPromises();
            expect(page(wrapper).attributes("data-panel-open")).toBe("false");
            expect(document.activeElement).toBe(wrapper.get("[data-testid='header-about']").element);

            await press(wrapper, "header-about");
            await wrapper.findAll("[data-testid='bot-row']")[1].trigger("click");
            await flushPromises();
            expect(page(wrapper).attributes("data-panel-open")).toBe("false");
        });

        // What had focus goes out of reach under the panel, so focus goes where the reader now is.
        test("narrowed from 1200 to 1024 with About open, focus goes into About as it comes to lie over the feed", async () => {
            const wrapper = await drawAt(1200);
            // closed and opened again, so it is asked for rather than only there for the room
            await press(wrapper, "header-about");
            await press(wrapper, "header-about");
            wrapper.get<HTMLElement>("[data-testid='header-about']").element.focus();

            widths.forEach(told => told([{ contentRect: { width: 1024 } }]));
            await flushPromises();

            expect(document.activeElement).toBe(wrapper.get("[data-testid='panel-close']").element);
        });

        test("a panel laid over the feed takes no column, and it and its shade stand over the feed alone", () => {
            const rules = (selector: string): string => styleRules(join(__dirname, "../../../src/Communication/Chat/chatBots.obs"), new RegExp(`^${selector.replace(/[.[\]]/g, "\\$&")}$`)).join(";");

            for (const part of ["main", "shade", "panel-col"]) {
                expect(rules(`.chat-bots[data-panel-over="true"] > .chat-bots-${part}`)).toMatch(/grid-area:\s*2 \/ 2/);
            }
            expect(rules(".chat-bots[data-panel-over=\"true\"][data-panel-open=\"true\"]")).toMatch(/grid-template-columns:\s*var\(--chat-w-side\) minmax\(0, 1fr\)/);
        });
    });
});
