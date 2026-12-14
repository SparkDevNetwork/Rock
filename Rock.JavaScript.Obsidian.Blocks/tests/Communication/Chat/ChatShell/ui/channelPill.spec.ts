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
// A channel named as a pill: its mark where a person's face would sit, then its name. It is
// rounded-square, not round, at the Bot tag's corner, so a channel never reads as a person's chip;
// 30px tall as the To field's chip, with even padding around an 18px mark.
import { mount } from "@vue/test-utils";
import ChannelPill from "../../../../../src/Communication/Chat/ChatShell/ui/channelPill.partial.obs";
import { ruleOf, styleOf } from "./partStyle";

const prayer = { channel_id: "ch1", name: "Prayer Requests", is_public: true, icon_url: null };

describe("the channel pill", () => {
    test("shows the channel's mark and its name", () => {
        const pill = mount(ChannelPill, { props: { room: prayer } });

        expect(pill.classes()).toContain("chat-channel-pill");
        expect(pill.find(".chat-channel-mark").exists()).toBe(true);
        expect(pill.get(".chat-channel-pill-name").text()).toBe("Prayer Requests");
    });

    test("draws the channel's own picture when it has one", () => {
        const pill = mount(ChannelPill, { props: { room: { ...prayer, icon_url: "/prayer.png" } } });

        expect(pill.get("[data-testid='channel-mark-image']").attributes("src")).toBe("/prayer.png");
    });

    test("is rounded-square at the Bot tag's corner, 30px tall, its mark 18px at the inline corner", () => {
        const style = styleOf("channelPill.partial.obs");
        const pill = ruleOf(style, ".chat-channel-pill");
        const mark = ruleOf(style, ".chat-channel-pill-mark");

        expect(pill).toMatch(/border-radius:\s*var\(--chat-r-badge\)/);
        expect(pill).toMatch(/height:\s*30px/);
        expect(pill).toMatch(/padding:\s*0 6px/);
        expect(pill).toMatch(/gap:\s*6px/);
        expect(mark).toMatch(/width:\s*18px/);
        expect(mark).toMatch(/height:\s*18px/);
        expect(mark).toMatch(/border-radius:\s*var\(--chat-r-inline\)/);
    });
});
