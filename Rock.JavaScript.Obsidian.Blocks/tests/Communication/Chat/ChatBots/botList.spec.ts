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
// The bots page's sidebar picks a bot. It lists the bots that are on under Bots and those turned
// off under Turned off, greyed, each with its face, its name, its last post and when; a search
// narrows the list by name, and New bot sits beside it for someone who may make one. A bot has
// no status, so no row carries a status dot.
import { mount, VueWrapper } from "@vue/test-utils";
import BotList from "../../../../src/Communication/Chat/ChatBots/botList.partial.obs";
import { ChatBot } from "../../../../src/Communication/Chat/ChatBots/types.partial";
import { dayLabel, timeLabel } from "../../../../src/Communication/Chat/ChatShell/feedLayout.partial";

function bot(idKey: string, name: string, extra: Partial<ChatBot> = {}): ChatBot {
    return { idKey, name, photoUrl: `/${idKey}.png`, description: "", isActive: true, canPost: true, canEdit: true, lastPostAt: null, lastPostPreview: null, ...extra };
}

const todayAt = new Date();
todayAt.setHours(9, 50, 0, 0);
const yesterdayAt = new Date(todayAt.getTime() - 24 * 60 * 60 * 1000);

const chip = bot("b1", "Chip", { lastPostAt: todayAt.toISOString(), lastPostPreview: "Serve Day is this Saturday!" });
const github = bot("b2", "GitHub", { lastPostAt: yesterdayAt.toISOString(), lastPostPreview: "Rock v17.4 released" });
const missions = bot("b3", "Missions");
const easter = bot("b4", "Easter Countdown", { isActive: false, lastPostAt: yesterdayAt.toISOString(), lastPostPreview: "He is risen" });

function draw(props: Record<string, unknown> = {}): VueWrapper {
    return mount(BotList, { props: { bots: [chip, github, missions, easter], selectedIdKey: "b1", canCreate: true, ...props } });
}

function sections(wrapper: VueWrapper): Array<{ heading: string, names: string[] }> {
    return wrapper.findAll("[data-testid='bot-section']").map(section => ({
        heading: section.get("[data-testid='bot-section-heading']").text(),
        names: section.findAll("[data-testid='bot-row-name']").map(name => name.text())
    }));
}

describe("the bots sidebar", () => {
    test("lists the bots that are on under Bots, and those turned off under Turned off", () => {
        expect(sections(draw())).toEqual([
            { heading: "Bots", names: ["Chip", "GitHub", "Missions"] },
            { heading: "Turned off", names: ["Easter Countdown"] }
        ]);
    });

    test("has no Turned off heading while every bot is on", () => {
        expect(sections(draw({ bots: [chip, github] })).map(section => section.heading)).toEqual(["Bots"]);
    });

    test("shows each bot's face, its last post and when, the time today and the day before", () => {
        const rows = draw().findAll("[data-testid='bot-row']");

        expect(rows[0].get("img").attributes("src")).toBe("/b1.png");
        expect(rows[0].get("[data-testid='bot-row-preview']").text()).toBe("Serve Day is this Saturday!");
        expect(rows[0].get("[data-testid='bot-row-time']").text()).toBe(timeLabel(todayAt));
        expect(rows[1].get("[data-testid='bot-row-time']").text()).toBe(dayLabel(yesterdayAt, new Date()));
    });

    // The server sends a bot's last post only from channels the reader can read, so with nothing
    // readable the line stays empty rather than claiming the bot never posted.
    test("leaves the line empty for a bot with no post the reader can read, and says a turned-off bot is turned off, greyed", () => {
        const rows = draw().findAll("[data-testid='bot-row']");

        expect(rows[2].get("[data-testid='bot-row-preview']").text()).toBe("");
        expect(rows[2].find("[data-testid='bot-row-time']").exists()).toBe(false);
        expect(rows[3].get("[data-testid='bot-row-preview']").text()).toBe("Turned off");
        expect(rows[3].classes()).toContain("is-dimmed");
        expect(rows[0].classes()).not.toContain("is-dimmed");
    });

    test("carries no status dot on any row", () => {
        expect(draw().find(".chat-dot, [data-testid='status-badge']").exists()).toBe(false);
    });

    test("marks the open bot as current, and a press picks a bot", async () => {
        const wrapper = draw();
        const rows = wrapper.findAll("[data-testid='bot-row']");

        expect(rows[0].get("button").attributes("aria-current")).toBe("true");
        expect(rows[1].get("button").attributes("aria-current")).toBeUndefined();

        await rows[1].get("button").trigger("click");
        expect(wrapper.emitted("select")).toEqual([["b2"]]);
    });

    test("narrows the list by name as the search is typed, and says when none match", async () => {
        const wrapper = draw();
        const search = wrapper.get("[data-testid='bots-search']");
        expect(search.attributes("placeholder")).toBe("Search bots");

        await search.setValue("git");
        expect(sections(wrapper)).toEqual([{ heading: "Bots", names: ["GitHub"] }]);

        await search.setValue("zzz");
        expect(sections(wrapper)).toEqual([]);
        expect(wrapper.get("[data-testid='bots-no-match']").text()).toContain("No bots match");
    });

    test("offers New bot to someone who may make one, and only to them", async () => {
        const wrapper = draw();
        await wrapper.get("[data-testid='new-bot']").trigger("click");
        expect(wrapper.emitted("create")).toHaveLength(1);
        expect(wrapper.get("[data-testid='new-bot']").attributes("aria-label")).toBe("New bot");

        expect(draw({ canCreate: false }).find("[data-testid='new-bot']").exists()).toBe(false);
    });
});
