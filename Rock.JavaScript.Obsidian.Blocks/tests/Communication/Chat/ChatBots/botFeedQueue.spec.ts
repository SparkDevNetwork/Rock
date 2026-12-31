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
// What is scheduled as the bot comes after what it said: the ones that did not post first, with
// why, then the rest by time, in the order given. Each row is chat's own queued row with the
// channel's pill and who scheduled it, which a poster may change and anyone shown it may cancel.
// A post goes out at its minute under a reader who may be anywhere, so only one at the newest end
// is kept there; what the reader just made or scheduled is brought into view.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import BotFeed from "../../../../src/Communication/Chat/ChatBots/botFeed.partial.obs";
import { BotPost } from "../../../../src/Communication/Chat/ChatBots/types.partial";
import QueuedRow from "../../../../src/Communication/Chat/ChatShell/components/queuedRow.partial.obs";
import { post, queued } from "./botShapes";

const later = { label: "Change the time", at: null, now: (): string => "2026-12-15T10:00" };

const waiting = queued("7", "2026-12-16T09:00");
const failed = queued("5", "2026-12-15T08:00", { notPostedReason: "off" });

const page = (from: number, to: number): BotPost[] => Array.from({ length: to - from + 1 }, (_, i) => post(from + i, `Post ${from + i}`));

function draw(props: Record<string, unknown> = {}): VueWrapper {
    return mount(BotFeed, { props: { posts: page(1, 4), botName: "Chip", canPost: true, later, ...props }, attachTo: document.body });
}

describe("what is coming up in the bot's feed", () => {
    afterEach(() => {
        document.body.innerHTML = "";
    });

    const rowsOf = (wrapper: VueWrapper): ReturnType<VueWrapper["findAll"]> => wrapper.findAll("[data-testid='bot-queued']");
    const buttonsOf = (wrapper: VueWrapper): string[][] => rowsOf(wrapper).map(row => row.findAll("button").map(button => button.attributes("aria-label") ?? button.text()));

    test("comes after the posts under its own pill, in the order given, each with its channel and who scheduled it", () => {
        const wrapper = draw({ comingUp: [failed, waiting] });
        const sections = wrapper.findAll("[data-testid='bot-day'], [data-testid='bot-coming-up']");

        expect(sections[sections.length - 1].attributes("data-testid")).toBe("bot-coming-up");
        expect(wrapper.get("[data-testid='coming-up-pill']").text()).toBe("Coming up");
        expect(rowsOf(wrapper).map(row => row.attributes("data-bot-queued-id"))).toEqual(["5", "7"]);
        expect(rowsOf(wrapper).map(row => row.get(".chat-channel-pill-name").text())).toEqual(["Prayer Requests", "Prayer Requests"]);
        expect(rowsOf(wrapper).map(row => row.get("[data-testid='bot-queued-by']").text())).toEqual(["Scheduled by Ted Decker", "Scheduled by Ted Decker"]);
        expect(rowsOf(wrapper)[0].get("[data-testid='queued-reason']").text()).toBe("Didn't post. Chip was turned off.");
        expect(rowsOf(wrapper)[1].find("[data-testid='queued-reason']").exists()).toBe(false);
    });

    test("is not drawn with nothing scheduled, and a bot with only a scheduled post is not said to be empty", () => {
        expect(draw().find("[data-testid='bot-coming-up']").exists()).toBe(false);

        const wrapper = draw({ posts: [], comingUp: [waiting] });
        expect(wrapper.find("[data-testid='bot-feed-empty']").exists()).toBe(false);
        expect(rowsOf(wrapper)).toHaveLength(1);
    });

    test("asks to change or to cancel the scheduled post pressed", async () => {
        const wrapper = draw({ comingUp: [waiting] });

        await rowsOf(wrapper)[0].get("[aria-label='Edit']").trigger("click");
        await rowsOf(wrapper)[0].get("[aria-label='Cancel post']").trigger("click");

        expect(wrapper.emitted("editQueued")).toEqual([[waiting]]);
        expect(wrapper.emitted("cancelQueued")).toEqual([[waiting]]);
    });

    test("offers Cancel post and no Edit to someone who may not change it, waiting or not posted, and on any post of a bot turned off", () => {
        const viewed = [{ ...failed, canEdit: false }, { ...waiting, canEdit: false }];

        expect(buttonsOf(draw({ canPost: false, comingUp: viewed }))).toEqual([["Cancel post"], ["Cancel post"]]);
        expect(buttonsOf(draw({ isBotOff: true, comingUp: [failed, waiting] }))).toEqual([["Cancel post"], ["Cancel post"]]);
    });

    test("names a withheld channel nowhere: no pill, and a reason without it", () => {
        const row = rowsOf(draw({ comingUp: [{ ...failed, channel: null, notPostedReason: "cannot_post" }] }))[0];

        expect(row.find(".chat-channel-pill-name").exists()).toBe(false);
        expect(row.get("[data-testid='bot-queued-line']").text()).toBe("Scheduled by Ted Decker");
        expect(row.get("[data-testid='queued-reason']").text()).toBe("Didn't post. Ted Decker can no longer post there.");
    });

    // A block covers the bot's words here as in its posts, and the row stays, since this list is the one place to cancel it.
    test("says whose words it withholds of a bot the reader blocked, and offers Cancel post alone", () => {
        const wrapper = draw({ comingUp: [{ ...failed, body: null }, { ...waiting, body: null }, { ...failed, id: "6", body: null, channel: null }] });

        expect(rowsOf(wrapper).map(row => row.get("[data-testid='queued-words']").text())).toEqual(Array(3).fill("Message from someone you blocked"));
        expect(rowsOf(wrapper).map(row => row.get("[data-testid='queued-words']").classes("is-withheld"))).toEqual([true, true, true]);
        expect(buttonsOf(wrapper)).toEqual([["Cancel post"], ["Cancel post"], ["Cancel post"]]);
        expect(rowsOf(wrapper)[1].get(".chat-channel-pill-name").text()).toBe("Prayer Requests");
        expect(rowsOf(wrapper)[1].find("[data-testid='queued-time']").text()).not.toBe("");
        expect(rowsOf(draw({ comingUp: [waiting] }))[0].get("[data-testid='queued-words']").classes("is-withheld")).toBe(false);
    });

    // An edit of it could never be saved, so its words are what is left to take elsewhere.
    test("offers Copy text in Edit's place on a post whose channel is gone, beside Cancel post, and says what came of it", async () => {
        const writeText = jest.fn().mockResolvedValue(undefined);
        Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText } });
        const wrapper = draw({ comingUp: [{ ...failed, channel: null, notPostedReason: "cannot_post", canEdit: false }, queued("6", "2026-12-15T08:30", { notPostedReason: "off" })] });
        expect(buttonsOf(wrapper)).toEqual([["Copy text", "Cancel post"], ["Edit", "Cancel post"]]);

        await rowsOf(wrapper)[0].get("[data-testid='queued-copy']").trigger("click");
        await flushPromises();
        expect(writeText).toHaveBeenCalledWith("Scheduled 5");
        expect(rowsOf(wrapper).map(row => row.find("[data-testid='queued-copy-status']").exists())).toEqual([true, false]);
        expect(rowsOf(wrapper)[0].get("[data-testid='queued-copy-status']").text()).toBe("Text copied");

        writeText.mockRejectedValue(new Error("denied"));
        await rowsOf(wrapper)[0].get("[data-testid='queued-copy']").trigger("click");
        await flushPromises();
        expect(rowsOf(wrapper)[0].get("[data-testid='queued-copy-status']").text()).toBe("Couldn't copy the text. Select the words and copy them.");
    });

    test("opens the one being changed in the editor, its refusal under the words, and hands back what is saved or the close", () => {
        const wrapper = draw({ comingUp: [failed, waiting], queuedEdit: { post: waiting, isSaving: false, error: { code: "bot.refused", severity: "permission", text: "Already posted." } } });

        expect(rowsOf(wrapper)[0].find("[data-testid='edit-input']").exists()).toBe(false);
        expect(rowsOf(wrapper)[1].get("[data-testid='edit-error']").text()).toContain("Already posted.");

        wrapper.findAllComponents(QueuedRow)[1].vm.$emit("saveEdit", "New words", "2026-12-17T10:00");
        wrapper.findAllComponents(QueuedRow)[1].vm.$emit("cancelEdit");
        expect(wrapper.emitted("saveQueued")).toEqual([[waiting, "New words", "2026-12-17T10:00"]]);
        expect(wrapper.emitted("closeQueued")).toHaveLength(1);
    });

    // The list changes under an open editor as others schedule and cancel: what is typed stays.
    test("keeps the words being typed as the rows around it change", async () => {
        const wrapper = draw({ comingUp: [waiting], queuedEdit: { post: waiting, isSaving: false, error: null } });
        const input = wrapper.get("[data-testid='edit-input']").element;
        input.replaceChildren(document.createTextNode("Half a thought"));

        await wrapper.setProps({ comingUp: [failed, { ...waiting, body: "Changed elsewhere" }, queued("9", "2026-12-18T09:00")] });

        expect(wrapper.get("[data-testid='edit-input']").element).toBe(input);
        expect(input.textContent).toBe("Half a thought");
    });
});

describe("the bot's feed as it changes under the reader", () => {
    const rowPx = 300;
    const clientPx = 400;
    const rowSelector = "[data-bot-post-id], [data-bot-queued-id]";
    const tops = new WeakMap<Element, number>();
    const spies: jest.SpyInstance[] = [];

    /** The rows the feed draws, in order: each one row tall, laid one under another. */
    const rowsIn = (element: HTMLElement): HTMLElement[] => Array.from(element.closest("[data-testid='bot-feed']")?.querySelectorAll<HTMLElement>(rowSelector) ?? []);

    function measure(name: "offsetTop" | "offsetHeight" | "clientHeight" | "scrollHeight" | "scrollTop", read: (element: HTMLElement) => number): void {
        spies.push(jest.spyOn(HTMLElement.prototype, name as "scrollTop", "get").mockImplementation(function (this: HTMLElement) {
            return read(this);
        }));
    }

    beforeEach(() => {
        measure("offsetTop", element => element.matches(rowSelector) ? rowsIn(element).indexOf(element) * rowPx : 0);
        measure("offsetHeight", element => element.matches(rowSelector) ? rowPx : element.querySelectorAll(rowSelector).length * rowPx);
        measure("clientHeight", () => clientPx);
        measure("scrollHeight", element => element.querySelectorAll(rowSelector).length * rowPx);
        measure("scrollTop", element => tops.get(element) ?? 0);
        spies.push(jest.spyOn(HTMLElement.prototype, "scrollTop", "set").mockImplementation(function (this: HTMLElement, value: number) {
            tops.set(this, Math.max(0, Math.min(value, this.scrollHeight - clientPx)));
        }));
    });

    afterEach(() => {
        spies.splice(0).forEach(spy => spy.mockRestore());
        document.body.innerHTML = "";
    });

    const feedOf = (wrapper: VueWrapper): HTMLElement => wrapper.get("[data-testid='bot-feed']").element as HTMLElement;

    /** The reader scrolling to the top given, the browser telling the feed. */
    function scrollTo(wrapper: VueWrapper, top: number): void {
        feedOf(wrapper).scrollTop = top;
        feedOf(wrapper).dispatchEvent(new Event("scroll"));
    }

    async function change(wrapper: VueWrapper, props: Record<string, unknown>): Promise<void> {
        await wrapper.setProps(props);
        await flushPromises();
    }

    test("follows a post that arrives for a reader at the newest end", async () => {
        const wrapper = draw();
        await flushPromises();
        expect(feedOf(wrapper).scrollTop).toBe(4 * rowPx - clientPx);

        await change(wrapper, { posts: page(1, 5) });
        expect(feedOf(wrapper).scrollTop).toBe(5 * rowPx - clientPx);
    });

    test("never moves a reader who scrolled up, as a scheduled post goes out", async () => {
        const wrapper = draw({ comingUp: [waiting] });
        await flushPromises();

        scrollTo(wrapper, 100);
        await change(wrapper, { posts: page(1, 5), comingUp: [] });
        expect(feedOf(wrapper).scrollTop).toBe(100);
    });

    test("brings what the reader just scheduled into view, wherever they were", async () => {
        const wrapper = draw();
        await flushPromises();

        scrollTo(wrapper, 0);
        await change(wrapper, { comingUp: [waiting, queued("8", "2026-12-17T09:00")], reveal: { kind: "queued", id: "7" } });

        // The fifth of six rows, its foot at the foot of the feed.
        expect(feedOf(wrapper).scrollTop).toBe(5 * rowPx - clientPx);
    });

    test("stays where it is when what was made is already whole on screen", async () => {
        const wrapper = draw({ comingUp: [waiting] });
        await flushPromises();

        scrollTo(wrapper, 2 * rowPx);
        await change(wrapper, { reveal: { kind: "post", id: 3 } });
        expect(feedOf(wrapper).scrollTop).toBe(2 * rowPx);
    });
});
