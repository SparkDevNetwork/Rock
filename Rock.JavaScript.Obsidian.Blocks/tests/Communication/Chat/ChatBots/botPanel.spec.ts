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
// The side panel says who the bot is, read only: its face, name, Bot tag and description, with
// Edit for someone who may edit it; who can post as it; On, the only switch; and the workflows
// posting as it, each with when it last did, or one line saying workflows can. Someone who may
// only view the bot sees its card and nothing else: no posters, no switch, no workflows.
import { mount, VueWrapper } from "@vue/test-utils";
import BotPanel from "../../../../src/Communication/Chat/ChatBots/botPanel.partial.obs";
import { BotDetail, ChatBot } from "../../../../src/Communication/Chat/ChatBots/types.partial";
import { timeLabel } from "../../../../src/Communication/Chat/ChatShell/feedLayout.partial";

const chip: ChatBot = { idKey: "b1", name: "Chip", photoUrl: "/chip.png", description: "Rock Solid Church's helper.", isActive: true, canPost: true, canEdit: true, lastPostAt: null, lastPostPreview: null };

const todayAt8 = new Date();
todayAt8.setHours(8, 0, 0, 0);

function detail(bot: ChatBot, extra: Partial<BotDetail> = {}): BotDetail {
    return {
        bot,
        posts: [],
        posterNames: ["Staff", "Chat Administrators"],
        securityEntityTypeIdKey: "et1",
        workflows: [
            { name: "Monday staff note", lastPostedAt: todayAt8.toISOString(), url: "/workflow/1" },
            { name: "Weekly leader questions", lastPostedAt: null, url: "/workflow/2" }
        ],
        ...extra
    };
}

function draw(theDetail: BotDetail, props: Record<string, unknown> = {}): VueWrapper {
    return mount(BotPanel, { props: { detail: theDetail, workflowHelpUrl: "/help/bot", ...props } });
}

describe("the bot's side panel", () => {
    test("is About the bot, by name", () => {
        const wrapper = draw(detail(chip));
        expect(wrapper.get("[data-testid='panel-title']").text()).toBe("About");
        expect(wrapper.get("[data-testid='panel-subtitle']").text()).toBe("Chip");
    });

    test("shows the bot's face, name, Bot tag and description, with Edit", async () => {
        const wrapper = draw(detail(chip));
        const card = wrapper.get("[data-testid='bot-card']");

        expect(card.get("img").attributes("src")).toBe("/chip.png");
        expect(card.get("[data-testid='bot-card-name']").text()).toBe("Chip");
        expect(card.get("[data-testid='bot-tag']").text()).toBe("Bot");
        expect(card.get("[data-testid='bot-card-description']").text()).toBe("Rock Solid Church's helper.");

        await wrapper.get("[data-testid='bot-edit']").trigger("click");
        expect(wrapper.emitted("edit")).toHaveLength(1);
    });

    test("names who can post as the bot", () => {
        const row = draw(detail(chip)).get("[data-testid='bot-posters']");
        expect(row.text()).toContain("Who can post as Chip");
        expect(row.text()).toContain("Staff, Chat Administrators");
    });

    test("offers On as the only switch, saying what Off does, and turns the bot off", async () => {
        const wrapper = draw(detail(chip));
        const on = wrapper.get("[data-testid='switch-bot-on']");

        expect(wrapper.findAll("[role='switch']")).toHaveLength(1);
        expect(on.text()).toContain("On");
        expect(on.text()).toContain("Off stops every post as Chip, from here and from workflows");

        await on.get("[role='switch']").trigger("click");
        expect(wrapper.emitted("setActive")).toEqual([[false]]);
    });

    test("says how to turn a turned-off bot back on", async () => {
        const wrapper = draw(detail({ ...chip, isActive: false }));
        const off = wrapper.get("[data-testid='switch-bot-on']");

        expect(off.text()).toContain("Off");
        expect(off.text()).toContain("Turn on to post as Chip again, from here and from workflows");
        await off.get("[role='switch']").trigger("click");
        expect(wrapper.emitted("setActive")).toEqual([[true]]);
    });

    test("lists the workflows posting as the bot, each with when it last did, and opens one in Rock", async () => {
        const wrapper = draw(detail(chip));
        const rows = wrapper.findAll("[data-testid='bot-workflow']");

        expect(rows.map(row => row.get(".chat-sg-title").text())).toEqual(["Monday staff note", "Weekly leader questions"]);
        expect(rows[0].get(".chat-sg-sub").text()).toBe(`Last posted today at ${timeLabel(todayAt8)}`);
        expect(rows[1].get(".chat-sg-sub").text()).toBe("Not posted yet");

        await rows[0].trigger("click");
        expect(wrapper.emitted("openWorkflow")).toEqual([["/workflow/1"]]);
    });

    test("says workflows can post as the bot too, with the action's help, while none does", () => {
        const hint = draw(detail(chip, { workflows: [] })).get("[data-testid='bot-workflows-hint']");

        expect(hint.text()).toBe("Workflows can post as Chip too, with the Chat Platform Channel Message Send action. How it works");
        expect(hint.get("a").attributes("href")).toBe("/help/bot");
    });

    // Rock may name no help for the action, and then the sentence stands whole with no dead link.
    test("says the same sentence with no link when the server names no help", () => {
        const hint = draw(detail(chip, { workflows: [] }), { workflowHelpUrl: null }).get("[data-testid='bot-workflows-hint']");

        expect(hint.text()).toBe("Workflows can post as Chip too, with the Chat Platform Channel Message Send action.");
        expect(hint.find("a").exists()).toBe(false);
    });

    // Edit, On and the workflows are for the people who may edit the bot; a poster sees who posts.
    test("shows someone who may post but not edit who can post, and no Edit, no switch and no workflows", () => {
        const wrapper = draw(detail({ ...chip, canEdit: false }));

        expect(wrapper.find("[data-testid='bot-edit']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-posters']").exists()).toBe(true);
        expect(wrapper.find("[data-testid='switch-bot-on']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-workflows']").exists()).toBe(false);
    });

    test("shows someone who may only view the bot its card alone", () => {
        const wrapper = draw(detail({ ...chip, canPost: false, canEdit: false }, { posterNames: [], workflows: [] }));

        expect(wrapper.find("[data-testid='bot-card']").exists()).toBe(true);
        expect(wrapper.find("[data-testid='bot-edit']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-posters']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='switch-bot-on']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-workflows']").exists()).toBe(false);
    });

    test("closes", async () => {
        const wrapper = draw(detail(chip));
        await wrapper.get("[data-testid='panel-close']").trigger("click");
        expect(wrapper.emitted("close")).toHaveLength(1);
    });
});
