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
// The Chat Bots page posting later: a post scheduled, changed, canceled, and seen to go out at its
// minute. The server keeps the queue, so every answer is followed by what the server then has: a
// refusal keeps the words and the time, and an answer that was lost is said as lost, looked for
// under Coming up, and asked again only by the person, under the id the post was first given. A
// change or a cancel names the version of the post the person saw.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import BotBox from "../../../src/Communication/Chat/ChatBots/botBox.partial.obs";
import BotFeed from "../../../src/Communication/Chat/ChatBots/botFeed.partial.obs";
import { BotDetail, BotPost, QueuedPost } from "../../../src/Communication/Chat/ChatBots/types.partial";
import Composer from "../../../src/Communication/Chat/ChatShell/components/composer.partial.obs";
import QueuedRow from "../../../src/Communication/Chat/ChatShell/components/queuedRow.partial.obs";
import PeoplePicker from "../../../src/Communication/Chat/ChatShell/ui/peoplePicker.partial.obs";
import { bot, detail, ok, post, prayer, queued, refused } from "./ChatBots/botShapes";

const mockConfig: Record<string, unknown> = {};
const mockInvoke = jest.fn();

jest.mock("@Obsidian/Utility/block", () => ({
    useConfigurationValues: () => mockConfig,
    useInvokeBlockAction: () => mockInvoke
}));

jest.mock("@Obsidian/Utility/http", () => ({
    uploadBinaryFile: jest.fn()
}));

jest.mock("@Obsidian/Utility/dialogs", () => ({
    showSecurity: jest.fn()
}));

import ChatBots from "../../../src/Communication/Chat/chatBots.obs";

type Payload = Record<string, unknown>;

/** What the server holds for one bot, which a write changes and every reading answers with. */
type Held = { posts: BotPost[], comingUp: QueuedPost[], extra: Partial<BotDetail> };

const at = "2026-12-16T09:00";
const chip = bot("b1", "Chip");
const github = bot("b2", "GitHub");
const lost = (): never => {
    throw new Error("network");
};

describe("the Chat Bots page, posting later", () => {
    let held: Record<string, Held>;
    let answers: Record<string, (payload: Payload) => unknown>;
    let wrapper: VueWrapper;

    beforeEach(() => {
        held = {
            b1: { posts: [post(1, "Serve Day is this Saturday!")], comingUp: [], extra: {} },
            b2: { posts: [], comingUp: [], extra: {} }
        };
        answers = {
            OpenBot: payload => {
                const key = payload.botIdKey as string;
                return ok(detail(key === "b1" ? chip : github, held[key].posts, { comingUp: held[key].comingUp, churchNow: "2026-12-15T10:00:00", churchZoneNote: "Times are in Mountain Time.", ...held[key].extra }));
            },
            GetChannels: () => ok([prayer])
        };
        mockInvoke.mockReset();
        mockInvoke.mockImplementation(async (action: string, payload: Payload) => answers[action]?.(payload) ?? refused(`no answer for ${action}`));
    });

    afterEach(() => {
        wrapper.unmount();
        document.body.innerHTML = "";
        jest.useRealTimers();
    });

    async function draw(): Promise<void> {
        Object.assign(mockConfig, { canCreate: true, bots: [chip, github], personAliasGuid: "me", personName: "Ted Decker" });
        wrapper = mount(ChatBots, { attachTo: document.body });
        await flushPromises();
    }

    const callsOf = (action: string): Payload[] => mockInvoke.mock.calls.filter(call => call[0] === action).map(call => call[1] as Payload);
    const readsOf = (botIdKey: string): number => callsOf("OpenBot").filter(payload => payload.botIdKey === botIdKey).length;
    const box = (): ReturnType<VueWrapper["findComponent"]> => wrapper.findComponent(BotBox);
    const composer = (): ReturnType<VueWrapper["findComponent"]> => wrapper.findComponent(Composer);
    const rowIds = (): string[] => wrapper.findAll("[data-testid='bot-queued']").map(row => row.attributes("data-bot-queued-id") ?? "");
    const row = (id: string): ReturnType<VueWrapper["get"]> => wrapper.get(`[data-bot-queued-id='${id}']`);
    const isEditing = (id: string): boolean => row(id).find("[data-testid='edit-input']").exists();

    async function choose(botIndex: number): Promise<void> {
        await wrapper.findAll("[data-testid='bot-row']")[botIndex].trigger("click");
        await flushPromises();
    }

    /** Picks the channel, types the words and chooses the time, as a person would before Schedule. */
    async function write(words: string, time: string | null = at): Promise<void> {
        box().vm.$emit("update:channel", prayer);
        composer().vm.$emit("update:text", words);
        composer().vm.$emit("update:laterAt", time);
        await flushPromises();
    }

    async function schedule(words: string): Promise<void> {
        composer().vm.$emit("schedule", words, at);
        await flushPromises();
    }

    /** The id each ask to schedule carried. */
    const idsAsked = (): string[] => callsOf("SchedulePost").map(call => call.scheduledId as string);

    async function edit(id: string): Promise<void> {
        await row(id).get("[aria-label='Edit']").trigger("click");
        await flushPromises();
    }

    async function save(id: string, words: string, time?: string): Promise<void> {
        wrapper.findAllComponents(QueuedRow).find(one => one.props("queued").id === id)?.vm.$emit("saveEdit", words, time);
        await flushPromises();
    }

    /** Cancel post on the row, then Cancel post in the question it asks. */
    async function cancel(id: string): Promise<void> {
        await row(id).get("[aria-label='Cancel post']").trigger("click");
        await flushPromises();
        document.querySelector<HTMLElement>("[data-testid='cancel-post-confirm']")?.click();
        await flushPromises();
    }

    describe("scheduling", () => {
        test("keeps the words for the channel and the time chosen: the row joins Coming up in view, and only To stays in the box", async () => {
            answers.SchedulePost = payload => {
                held.b1.comingUp = [queued(payload.scheduledId as string, payload.at as string, { body: payload.body as string })];
                return ok(payload.scheduledId);
            };
            await draw();
            await write("Good morning");
            expect(composer().props("later")).toMatchObject({ at, zoneNote: "Times are in Mountain Time.", tail: "in Prayer Requests" });
            expect((composer().props("later") as { now: () => string }).now()).toBe("2026-12-15T10:00");

            await schedule("Good morning");

            const id = idsAsked()[0];
            expect(id).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
            expect(callsOf("SchedulePost")).toEqual([{ callerPersonAliasGuid: "me", botIdKey: "b1", scheduledId: id, channelId: "ch-prayer", body: "Good morning", at }]);
            expect(callsOf("PostNow")).toHaveLength(0);
            expect(box().props()).toMatchObject({ text: "", at: null, channel: prayer, refusal: null });
            expect(rowIds()).toEqual([id]);
            expect(row(id).text()).toContain("Good morning");
            expect(wrapper.findComponent(BotFeed).props("reveal")).toEqual({ kind: "queued", id });
        });

        test("keeps the words and the time on a refusal, says why, and reads what the server now has", async () => {
            answers.SchedulePost = () => refused("That time has passed.");
            await draw();
            await write("Good morning");
            await schedule("Good morning");

            expect(wrapper.get("[data-testid='bot-refusal']").text()).toBe("Not scheduled. That time has passed. Your message is still here.");
            expect(box().props()).toMatchObject({ text: "Good morning", at, channel: prayer });
            expect(readsOf("b1")).toBe(2);

            composer().vm.$emit("update:laterAt", "2026-12-17T09:00");
            await flushPromises();
            expect(wrapper.find("[data-testid='bot-refusal']").exists()).toBe(false);
        });

        test("asks once when the answer is lost: it is not called refused, and the server's queue is read to look for it", async () => {
            answers.SchedulePost = () => {
                held.b1.comingUp = [queued("7", at, { body: "Good morning" })];
                return lost();
            };
            await draw();
            await write("Good morning");
            await schedule("Good morning");

            expect(callsOf("SchedulePost")).toHaveLength(1);
            expect(wrapper.get("[data-testid='composer-later']").text()).toContain("Couldn't confirm this message.");
            expect(wrapper.find("[data-testid='bot-refusal']").exists()).toBe(false);
            expect(composer().props("isDisabled")).toBe(true);
            expect(box().props()).toMatchObject({ text: "Good morning", at });
            expect(rowIds()).toEqual(["7"]);
        });

        // Said only while that bot was open, the words would wait on return with nothing to say they may be out.
        test("still says an answer was lost on coming back to the bot it was lost for, and never on another", async () => {
            let fail: (reason: Error) => void = () => undefined;
            answers.SchedulePost = () => new Promise((_resolve, reject) => fail = reject);
            await draw();
            await write("Good morning");
            await schedule("Good morning");
            await choose(1);
            fail(new Error("network"));
            await flushPromises();
            expect(wrapper.find("[data-testid='bot-refusal']").exists()).toBe(false);

            await choose(0);
            expect(wrapper.get("[data-testid='composer-later']").text()).toContain("Couldn't confirm this message.");
            expect(box().props()).toMatchObject({ text: "Good morning", at });
        });

        test("holds the box while one is out, so a second Enter schedules nothing twice", async () => {
            let release: (value: unknown) => void = () => undefined;
            answers.SchedulePost = () => new Promise(resolve => release = resolve);
            await draw();
            await write("Good morning");
            await schedule("Good morning");
            expect(box().props("isPosting")).toBe(true);
            await schedule("Good morning");
            composer().vm.$emit("send", "Good morning");
            await flushPromises();

            expect(callsOf("SchedulePost")).toHaveLength(1);
            expect(callsOf("PostNow")).toHaveLength(0);
            release(ok("7"));
            await flushPromises();
            expect(box().props("isPosting")).toBe(false);
        });

        test("gives each post an id of its own, the same words twice included", async () => {
            answers.SchedulePost = payload => ok(payload.scheduledId);
            await draw();
            await write("Good morning");
            await schedule("Good morning");
            await write("Good morning");
            await schedule("Good morning");

            expect(new Set(idsAsked()).size).toBe(2);
        });

        describe("pressed again after a lost answer", () => {
            /** A server that keeps what it is asked and answers an id it has taken with that first post. */
            function keepOnceEach(isLost: () => boolean): void {
                const taken = new Set<string>();
                answers.SchedulePost = payload => {
                    const id = payload.scheduledId as string;
                    if (!taken.has(id)) {
                        taken.add(id);
                        held.b1.comingUp = [...held.b1.comingUp, queued(id, payload.at as string, { body: payload.body as string })];
                    }
                    return isLost() ? lost() : ok(id);
                };
            }

            async function press(label: string): Promise<void> {
                const button = wrapper.get("[data-testid='composer-later']").findAll("button").find(item => item.text() === label);
                expect(button).toBeDefined();
                await button!.trigger("click");
                await flushPromises();
            }

            test("a matching list settles a lost answer and the next post has a new id", async () => {
                let isLost = true;
                keepOnceEach(() => isLost);
                await draw();
                await write("Good morning");
                await schedule("Good morning");
                const [first] = idsAsked();
                expect(idsAsked()).toHaveLength(1);
                expect(rowIds()).toEqual([first]);
                expect(box().props()).toMatchObject({ text: "", at: null, refusal: null });
                expect(wrapper.findComponent(BotFeed).props("reveal")).toEqual({ kind: "queued", id: first });
                isLost = false;
                await write("Good night");
                await schedule("Good night");
                expect(idsAsked()[1]).not.toBe(first);
                expect(rowIds()).toHaveLength(2);
            });

            test("a lost answer and list lock the whole box and Try again repeats the post exactly", async () => {
                let isLost = true;
                keepOnceEach(() => isLost);
                await draw();
                await write("Good morning");
                const read = answers.OpenBot;
                answers.OpenBot = () => refused("No connection.");
                await schedule("Good morning");
                expect(composer().props("isDisabled")).toBe(true);
                expect(wrapper.findComponent(PeoplePicker).props("isDisabled")).toBe(true);
                expect(wrapper.get("[data-testid='later-clock']").attributes("disabled")).toBeDefined();
                expect(wrapper.find("[data-testid='composer-later-clear']").exists()).toBe(false);
                isLost = false;
                answers.OpenBot = read;
                await press("Try again");
                const [call] = callsOf("SchedulePost");
                expect(callsOf("SchedulePost")).toEqual([call, call]);
                expect(rowIds()).toEqual([idsAsked()[0]]);
                expect(box().props()).toMatchObject({ text: "", at: null, refusal: null });
            });

            test("empties the box for one that has since been posted", async () => {
                answers.SchedulePost = lost;
                await draw();
                await write("Good morning");
                await schedule("Good morning");
                answers.SchedulePost = payload => ok(payload.scheduledId);
                await press("Try again");
                expect(new Set(idsAsked()).size).toBe(1);
                expect(box().props()).toMatchObject({ text: "", at: null, refusal: null });
                expect(rowIds()).toEqual([]);
            });

            test("keeps the id through a refusal, which says nothing of the post whose answer was lost", async () => {
                answers.SchedulePost = lost;
                await draw();
                await write("Good morning");
                await schedule("Good morning");
                answers.SchedulePost = () => refused("Too soon.");
                await press("Try again");
                expect(composer().props("isDisabled")).toBe(true);
                expect(wrapper.get("[data-testid='composer-later']").text()).toContain("Too soon.");
                expect(box().props()).toMatchObject({ text: "Good morning", at });
                answers.SchedulePost = payload => ok(payload.scheduledId);
                await press("Try again");
                expect(idsAsked()).toHaveLength(3);
                expect(new Set(idsAsked()).size).toBe(1);
                expect(box().props("text")).toBe("");
            });

            test("Stop keeps the words and To without a time and schedules a new post only when asked", async () => {
                answers.SchedulePost = lost;
                await draw();
                await write("Good morning");
                await schedule("Good morning");
                await press("Stop");
                expect(box().props()).toMatchObject({ text: "Good morning", at: null, channel: prayer });
                expect(composer().props("isDisabled")).toBe(false);
                expect(wrapper.get("[data-testid='bot-refusal']").text()).toContain("Look under Coming up");
                expect(idsAsked()).toHaveLength(1);
                keepOnceEach(() => false);
                await write("Good evening");
                await schedule("Good evening");
                expect(new Set(idsAsked()).size).toBe(2);
                expect(row(idsAsked()[1]).text()).toContain("Good evening");
                expect(box().props()).toMatchObject({ text: "", at: null, refusal: null });
            });

            test("a later list settles the id even when someone changed the post", async () => {
                answers.SchedulePost = lost;
                await draw();
                await write("Good morning");
                await schedule("Good morning");
                const [id] = idsAsked();
                await choose(1);
                held.b1.comingUp = [queued(id, at, { body: "Other words", revision: 2 })];
                await choose(0);
                expect(box().props()).toMatchObject({ text: "", at: null, refusal: null });
                expect(row(id).text()).toContain("Other words");
                expect(idsAsked()).toEqual([id]);
            });
        });

        test("locks the whole box while one is out, and empties it only of what was sent", async () => {
            let release: (value: unknown) => void = () => undefined;
            answers.SchedulePost = () => new Promise(resolve => release = resolve);
            await draw();
            await write("Good morning");
            await schedule("Good morning");

            expect(composer().props("isDisabled")).toBe(true);
            expect(wrapper.get("[data-testid='composer-input']").attributes("contenteditable")).toBe("false");
            expect(wrapper.get("[data-testid='later-clock']").attributes("disabled")).toBeDefined();
            expect(wrapper.findComponent(PeoplePicker).props("isDisabled")).toBe(true);

            composer().vm.$emit("update:text", "Good morning and more");
            release(ok("7"));
            await flushPromises();
            expect(composer().props("isDisabled")).toBe(false);
            expect(box().props()).toMatchObject({ text: "Good morning and more", channel: prayer });
        });

        test("says the post was scheduled where the queue could not be read to show it", async () => {
            await draw();
            answers.SchedulePost = () => {
                answers.OpenBot = () => refused("Chat could not be reached.");
                return ok("7");
            };
            await write("Good morning");
            await schedule("Good morning");

            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("Your post was scheduled. Reload the page to see it.");
            expect(box().props()).toMatchObject({ text: "", at: null });
        });

        test("keeps the time chosen with its own bot's words, never on another bot's", async () => {
            await draw();
            await write("Good morning");

            await choose(1);
            expect(box().props()).toMatchObject({ text: "", at: null });

            await choose(0);
            expect(box().props()).toMatchObject({ text: "Good morning", at });
        });
    });

    describe("changing one", () => {
        beforeEach(() => {
            held.b1.comingUp = [queued("7", at), queued("8", "2026-12-17T09:00")];
        });

        test("saves its words and its time, and closes on what the server then has", async () => {
            answers.EditScheduledPost = payload => {
                held.b1.comingUp = [queued("8", "2026-12-17T09:00"), queued("7", payload.at as string, { body: payload.body as string })];
                return ok("7");
            };
            await draw();
            await edit("7");
            await save("7", "New words", "2026-12-18T09:00");

            expect(callsOf("EditScheduledPost")).toEqual([{ callerPersonAliasGuid: "me", botIdKey: "b1", scheduledId: "7", revision: 1, body: "New words", at: "2026-12-18T09:00" }]);
            expect(rowIds()).toEqual(["8", "7"]);
            expect(isEditing("7")).toBe(false);
            expect(row("7").text()).toContain("New words");
            expect(wrapper.findComponent(BotFeed).props("reveal")).toEqual({ kind: "queued", id: "7" });
        });

        test("keeps the editor open on a refusal, with the reason under the words", async () => {
            answers.EditScheduledPost = () => refused("It has a word that isn't allowed in chat.");
            await draw();
            await edit("7");
            await save("7", "New words", at);

            expect(row("7").get("[data-testid='edit-error']").text()).toContain("It has a word that isn't allowed in chat.");
            expect(wrapper.findAllComponents(QueuedRow)[0].props("isEditSaving")).toBe(false);
        });

        test("keeps unsaved words to copy even when the post has already gone out", async () => {
            answers.EditScheduledPost = () => {
                held.b1 = { posts: [...held.b1.posts, post(2, "Scheduled 7")], comingUp: [queued("8", "2026-12-17T09:00")], extra: {} };
                return refused("Already posted.");
            };
            await draw();
            await edit("7");
            await save("7", "New words", at);

            expect(row("7").text()).toContain("This message was already sent or canceled.");
            expect(row("7").get("[data-testid='edit-copy']").text()).toBe("Copy text");
            await row("7").get("[data-testid='edit-close']").trigger("click");
            expect(rowIds()).toEqual(["8"]);
            expect(wrapper.findAll("[data-testid='bot-post']")).toHaveLength(2);
        });

        test("closes after a lost answer where the server has the change, and otherwise says it could not tell; asked once either way", async () => {
            answers.EditScheduledPost = payload => {
                held.b1.comingUp = [queued("7", payload.at as string, { body: payload.body as string, revision: 2 })];
                return lost();
            };
            await draw();
            await edit("7");
            await save("7", "New words", at);
            expect(isEditing("7")).toBe(false);
            expect(wrapper.find("[data-testid='bots-error']").exists()).toBe(false);

            answers.EditScheduledPost = lost;
            await edit("7");
            await save("7", "Newer words", at);
            expect(row("7").get("[data-testid='edit-error']").text()).toContain("We could not tell whether it was changed.");
            expect(callsOf("EditScheduledPost")).toHaveLength(2);
        });

        test("names no time where only the words changed, and finds them saved at the time the post had", async () => {
            answers.EditScheduledPost = payload => {
                held.b1.comingUp = [queued("7", at, { body: payload.body as string, revision: 2 })];
                return lost();
            };
            await draw();
            await edit("7");
            await save("7", "New words");

            expect(callsOf("EditScheduledPost")).toEqual([{ callerPersonAliasGuid: "me", botIdKey: "b1", scheduledId: "7", revision: 1, body: "New words" }]);
            expect(Object.keys(callsOf("EditScheduledPost")[0])).not.toContain("at");
            expect(isEditing("7")).toBe(false);
        });

        describe("that has changed since it was opened", () => {
            const changed = "This message changed since you opened it.";

            /** A server that takes a save of the row's newest version alone. */
            function keepRevisions(): void {
                answers.EditScheduledPost = payload => {
                    const now = held.b1.comingUp.find(one => one.id === payload.scheduledId);
                    if (!now || now.revision !== payload.revision) {
                        return refused(changed, 409);
                    }
                    held.b1.comingUp = held.b1.comingUp.map(one => one === now
                        ? { ...now, body: payload.body as string, at: payload.at as string | undefined ?? now.at, revision: now.revision + 1 }
                        : one);
                    return ok(now.id);
                };
            }

            test("keeps the words, says it changed, and once told saves them over what it now is", async () => {
                keepRevisions();
                await draw();
                await edit("7");
                held.b1.comingUp = [queued("7", at, { body: "Somebody else's words", revision: 2 }), queued("8", "2026-12-17T09:00")];
                await save("7", "My words");

                expect(row("7").get("[data-testid='edit-error']").text()).toContain(changed);
                expect(isEditing("7")).toBe(true);
                expect(held.b1.comingUp[0].body).toBe("Somebody else's words");

                await save("7", "My words");
                expect(callsOf("EditScheduledPost").map(call => call.revision)).toEqual([1, 2]);
                expect(held.b1.comingUp[0].body).toBe("My words");
                expect(isEditing("7")).toBe(false);
            });

            // A reading at some post's minute brings the new version in under the editor, which says nothing of it.
            test("names the version it was opened at, though a newer one has been read since", async () => {
                keepRevisions();
                await draw();
                await edit("7");
                held.b1.comingUp = [queued("7", at, { body: "Somebody else's words", revision: 2 })];
                document.dispatchEvent(new Event("visibilitychange"));
                await flushPromises();
                await save("7", "My words");

                expect(callsOf("EditScheduledPost")[0].revision).toBe(1);
                expect(row("7").get("[data-testid='edit-error']").text()).toContain(changed);
            });

            test("closes quietly where it already holds these words and this time, the first save having worked", async () => {
                keepRevisions();
                await draw();
                await edit("7");
                const save1 = answers.EditScheduledPost;
                const openBot = answers.OpenBot;
                answers.EditScheduledPost = payload => {
                    save1(payload);
                    return lost();
                };
                answers.OpenBot = () => refused("Chat could not be reached.");
                await save("7", "My words", "2026-12-18T09:00");
                expect(row("7").get("[data-testid='edit-error']").text()).toContain("We could not tell whether it was changed.");

                answers.EditScheduledPost = save1;
                answers.OpenBot = openBot;
                await save("7", "My words", "2026-12-18T09:00");
                expect(callsOf("EditScheduledPost").map(call => call.revision)).toEqual([1, 1]);
                expect(isEditing("7")).toBe(false);
                expect(wrapper.find("[data-testid='bots-error']").exists()).toBe(false);
            });

            test("a clock refusal cannot acknowledge unseen words, and the old words can be saved after conflict", async () => {
                await draw();
                await edit("7");
                held.b1.comingUp = [queued("7", at, { body: "New correction", revision: 2 })];
                answers.EditScheduledPost = () => refused("Choose another time.");
                await save("7", "My words", "2026-12-18T02:30");
                expect(row("7").text()).toContain("Choose another time.");
                keepRevisions();
                await save("7", "My words", "2026-12-18T03:30");
                expect(callsOf("EditScheduledPost").map(call => call.revision)).toEqual([1, 1]);
                expect(row("7").get("[data-testid='edit-error']").text()).toContain("New correction");
                const box = row("7").get("[data-testid='edit-input']").element;
                box.replaceChildren(document.createTextNode("Scheduled 7"));
                box.dispatchEvent(new InputEvent("input", { bubbles: true }));
                await row("7").get("[data-testid='edit-save']").trigger("click");
                await flushPromises();
                expect(callsOf("EditScheduledPost")[2]).toMatchObject({ revision: 2, body: "Scheduled 7" });
            });

            test("is not taken for saved by a refusal of the words it already had", async () => {
                answers.EditScheduledPost = () => refused("It has a word that isn't allowed in chat.");
                await draw();
                await edit("7");
                await save("7", "Scheduled 7", at);
                expect(row("7").get("[data-testid='edit-error']").text()).toContain("It has a word that isn't allowed in chat.");
            });

            // A lost answer says nothing of another person's change, so nobody has been told to save over it.
            test("is not saved over after a lost answer until the person has been told", async () => {
                keepRevisions();
                const keep = answers.EditScheduledPost;
                await draw();
                await edit("7");
                held.b1.comingUp = [queued("7", at, { body: "Somebody else's words", revision: 2 })];
                answers.EditScheduledPost = lost;
                await save("7", "My words");
                answers.EditScheduledPost = keep;
                expect(row("7").get("[data-testid='edit-input']").attributes("contenteditable")).not.toBe("true");
                await row("7").get("[data-testid='edit-retry']").trigger("click");
                await flushPromises();
                expect(callsOf("EditScheduledPost")[1]).toEqual(callsOf("EditScheduledPost")[0]);
                expect(row("7").get("[data-testid='edit-error']").text()).toContain("Somebody else's words");

                expect(callsOf("EditScheduledPost").map(call => call.revision)).toEqual([1, 1]);
                expect(held.b1.comingUp[0].body).toBe("Somebody else's words");
                expect(row("7").get("[data-testid='edit-error']").text()).toContain(changed);
            });
        });

        test("a refused repeat leaves the editor locked and Close reads the saved words", async () => {
            answers.EditScheduledPost = lost;
            await draw();
            await edit("7");
            await save("7", "My words");
            answers.EditScheduledPost = () => refused("Chat is closed.");
            await row("7").get("[data-testid='edit-retry']").trigger("click");
            await flushPromises();
            expect(row("7").text()).toContain("Chat is closed.");
            expect(row("7").get("[data-testid='edit-input']").attributes("contenteditable")).toBe("false");
            expect(row("7").get("[data-testid='edit-retry']").text()).toBe("Try again");
            const calls = callsOf("EditScheduledPost");
            expect(calls).toEqual([calls[0], calls[0]]);
            held.b1.comingUp = [queued("7", at, { body: "My words", revision: 2 })];
            await row("7").get("[data-testid='edit-close']").trigger("click");
            await flushPromises();
            expect(row("7").get("[data-testid='queued-words']").text()).toBe("My words");
        });

        test("opens one editor at a time, a post's and a scheduled one's counted together", async () => {
            await draw();
            await edit("7");
            await edit("8");
            expect([isEditing("7"), isEditing("8")]).toEqual([false, true]);

            await wrapper.get("[aria-label='Edit post']").trigger("click");
            expect(wrapper.findAll("[data-testid='edit-input']")).toHaveLength(1);
            expect(isEditing("8")).toBe(false);

            await edit("7");
            expect(wrapper.findAll("[data-testid='edit-input']")).toHaveLength(1);
            expect(isEditing("7")).toBe(true);
        });

        test("says a refusal of a change by its bot's name while another is open, and still on coming back", async () => {
            let release: (value: unknown) => void = () => undefined;
            answers.EditScheduledPost = () => new Promise(resolve => release = resolve);
            await draw();
            await edit("7");
            await save("7", "New words", at);
            await choose(1);
            release(refused("It has a word that isn't allowed in chat."));
            await flushPromises();
            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("Chip: It has a word that isn't allowed in chat.");

            await choose(0);
            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("It has a word that isn't allowed in chat.");
            expect(isEditing("7")).toBe(false);
        });
    });

    describe("canceling one", () => {
        beforeEach(() => {
            held.b1.comingUp = [queued("7", at), queued("8", "2026-12-17T09:00", { channel: null })];
        });

        const question = (): string => document.querySelector(".chat-dialog")?.textContent ?? "";

        test("asks first, with the post's words and where it would have gone, and Keep it asks nothing of the server", async () => {
            await draw();
            await row("7").get("[aria-label='Cancel post']").trigger("click");
            await flushPromises();
            expect(question()).toContain("Cancel this post?");
            expect(question()).toContain("It won't be posted in Prayer Requests.");
            expect(question()).toContain("Scheduled 7");

            document.querySelector<HTMLElement>("[data-testid='cancel-post-keep']")?.click();
            await flushPromises();
            expect(callsOf("CancelScheduledPost")).toHaveLength(0);
            expect(rowIds()).toEqual(["7", "8"]);

            // A room its scheduler can no longer read is named nowhere.
            await row("8").get("[aria-label='Cancel post']").trigger("click");
            await flushPromises();
            expect(question()).toContain("It won't be posted.");
        });

        test("asks the same of a bot the reader blocked, with the sentence that covers its words", async () => {
            held.b1.comingUp = [queued("7", at, { body: null })];
            await draw();
            await row("7").get("[aria-label='Cancel post']").trigger("click");
            await flushPromises();

            expect(question()).toContain("It won't be posted in Prayer Requests.");
            expect(question()).toContain("Message from someone you blocked");
        });

        test("a cancel in flight hides both tools and leaves another editor alone", async () => {
            let release: (value: unknown) => void = () => undefined;
            answers.CancelScheduledPost = () => new Promise(resolve => release = resolve);
            await draw();
            await cancel("7");
            expect(row("7").find("[data-testid='queued-tools']").exists()).toBe(false);
            await edit("8");
            release(ok("7"));
            await flushPromises();
            expect(isEditing("8")).toBe(true);
            expect(callsOf("CancelScheduledPost")).toHaveLength(1);
        });

        test("takes the row away once the server has canceled it", async () => {
            answers.CancelScheduledPost = () => ok("7");
            await draw();
            await cancel("7");

            expect(callsOf("CancelScheduledPost")).toEqual([{ callerPersonAliasGuid: "me", botIdKey: "b1", scheduledId: "7", revision: 1 }]);
            expect(rowIds()).toEqual(["8"]);
            expect(wrapper.find("[data-testid='bots-error']").exists()).toBe(false);
        });

        test("names the version asked about, and once told it changed asks about the one there now", async () => {
            answers.CancelScheduledPost = payload => {
                if (payload.revision === 1) {
                    held.b1.comingUp = [queued("7", at, { body: "Somebody else's words", revision: 2 })];
                    return refused("This message was changed since you opened it.");
                }
                return ok("7");
            };
            await draw();
            await cancel("7");
            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("This message was changed since you opened it.");
            expect(row("7").text()).toContain("Somebody else's words");

            await cancel("7");
            expect(wrapper.find("[data-testid='bots-error']").exists()).toBe(false);
            expect(callsOf("CancelScheduledPost").map(call => call.revision)).toEqual([1, 2]);
            expect(rowIds()).toEqual([]);
        });

        test("says why it was refused and shows what became of it", async () => {
            answers.CancelScheduledPost = () => {
                held.b1 = { posts: [...held.b1.posts, post(2, "Scheduled 7")], comingUp: [], extra: {} };
                return refused("Already posted.");
            };
            await draw();
            await cancel("7");

            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("Already posted.");
            expect(rowIds()).toEqual([]);
            expect(wrapper.findAll("[data-testid='bot-post']")).toHaveLength(2);
        });

        test("asks once when the answer is lost, says so, and shows what the server has", async () => {
            answers.CancelScheduledPost = lost;
            await draw();
            await cancel("7");

            expect(callsOf("CancelScheduledPost")).toHaveLength(1);
            expect(wrapper.get("[data-testid='bots-error']").text()).toContain("Couldn't confirm. This message may still be sent.");
            expect(rowIds()).toEqual(["7", "8"]);
        });

        // Unsaid, the person would leave sure that a post was canceled which then goes out.
        test("says a late refusal by its bot's name while another is open, until it is closed", async () => {
            let release: (value: unknown) => void = () => undefined;
            answers.CancelScheduledPost = () => new Promise(resolve => release = resolve);
            await draw();
            await cancel("7");
            await choose(1);
            release(refused("Chat could not be reached."));
            await flushPromises();
            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("Chip: Chat could not be reached.");

            await choose(0);
            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("Chat could not be reached.");

            await choose(1);
            await choose(0);
            await wrapper.get("[data-testid='bots-error'] [aria-label='Dismiss']").trigger("click");
            expect(wrapper.find("[data-testid='bots-error']").exists()).toBe(false);
        });

        test("keeps a late refusal for a bot that then failed to open, until it is seen", async () => {
            let release: (value: unknown) => void = () => undefined;
            answers.CancelScheduledPost = () => new Promise(resolve => release = resolve);
            await draw();
            await cancel("7");
            await choose(1);
            release(refused("Already posted."));
            await flushPromises();

            const openBot = answers.OpenBot;
            answers.OpenBot = () => refused("Chat could not be reached.");
            await choose(0);
            answers.OpenBot = openBot;
            await choose(1);
            await choose(0);
            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("Already posted.");
        });
    });

    // The block is made elsewhere, as in chat in another tab, and arrives with the next reading.
    describe("a bot blocked while something is open on its scheduled words", () => {
        const covered = "Message from someone you blocked";

        beforeEach(() => {
            held.b1.comingUp = [queued("7", at), queued("8", "2026-12-17T09:00")];
        });

        async function read(rows: QueuedPost[]): Promise<void> {
            held.b1.comingUp = rows;
            document.dispatchEvent(new Event("visibilitychange"));
            await flushPromises();
        }

        const block = (): Promise<void> => read([queued("7", at, { body: null, revision: 2 }), queued("8", "2026-12-17T09:00", { body: null })]);
        const type = (words: string): void => {
            row("7").get("[data-testid='edit-input']").element.replaceChildren(document.createTextNode(words));
        };

        test("closes the editor, covers the row and says nothing where nothing was typed", async () => {
            await draw();
            await edit("7");
            await block();

            expect(isEditing("7")).toBe(false);
            expect(row("7").text()).toContain(covered);
            expect(wrapper.text()).not.toContain("Scheduled 7");
            expect(wrapper.find("[data-testid='bots-error']").exists()).toBe(false);
        });

        test("says that what was typed was not saved, and saves nothing", async () => {
            await draw();
            await edit("7");
            type("Half a thought");
            await flushPromises();
            await block();
            await save("7", "Half a thought");

            expect(isEditing("7")).toBe(false);
            expect(callsOf("EditScheduledPost")).toHaveLength(0);
            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("You blocked Chip, so your change to its scheduled post wasn't saved.");
        });

        test("claims nothing of a save whose answer was lost", async () => {
            answers.EditScheduledPost = lost;
            await draw();
            await edit("7");
            type("My words");
            await save("7", "My words");
            expect(isEditing("7")).toBe(true);
            await block();

            expect(isEditing("7")).toBe(false);
            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("You blocked Chip before your change to its scheduled post could be confirmed.");
        });

        test("ends an editor whose save is out, and says only what the answer says", async () => {
            for (const [answer, said] of [[ok("7"), null], [refused("It could not be changed."), "It could not be changed."]] as const) {
                let release: (value: unknown) => void = () => undefined;
                answers.EditScheduledPost = () => new Promise(resolve => release = resolve);
                held.b1.comingUp = [queued("7", at)];
                await draw();
                await edit("7");
                type("My words");
                await save("7", "My words");
                held.b1.comingUp = [queued("7", at, { body: null, revision: 2 })];
                release(answer);
                await flushPromises();

                expect(isEditing("7")).toBe(false);
                expect(row("7").text()).toContain(covered);
                const error = wrapper.find("[data-testid='bots-error']");
                expect(error.exists() ? error.text() : null).toBe(said);
                wrapper.unmount();
            }
            await draw();
        });

        test("covers the words in the open question, and cancels only the post as it was when asked, not a change nobody here has seen", async () => {
            answers.CancelScheduledPost = () => ok("7");
            await draw();
            await row("7").get("[aria-label='Cancel post']").trigger("click");
            await flushPromises();
            await block();

            const question = document.querySelector(".chat-dialog")?.textContent ?? "";
            expect(question).toContain(covered);
            expect(question).not.toContain("Scheduled 7");
            document.querySelector<HTMLElement>("[data-testid='cancel-post-confirm']")?.click();
            await flushPromises();
            expect(callsOf("CancelScheduledPost")).toEqual([expect.objectContaining({ scheduledId: "7", revision: 1 })]);
            expect(rowIds()).toEqual(["8"]);
        });

        test("ends the question with a reason once the post has gone", async () => {
            await draw();
            await row("7").get("[aria-label='Cancel post']").trigger("click");
            await flushPromises();
            await read([queued("8", "2026-12-17T09:00")]);

            expect(document.querySelector("[data-testid='cancel-post-confirm']")).toBeNull();
            expect(wrapper.get("[data-testid='bots-error']").text()).toBe("This message was already sent or canceled.");
        });
    });

    test("shows someone who may only view the bot their own scheduled posts with Cancel post, and nothing else to change", async () => {
        const viewed = bot("b1", "Chip", { canPost: false, canEdit: false });
        held.b1 = { posts: [{ ...post(1, "Hello"), poster: null }], comingUp: [queued("7", at, { canEdit: false })], extra: { bot: viewed } };
        answers.CancelScheduledPost = () => ok("7");
        await draw();

        expect(rowIds()).toEqual(["7"]);
        expect(row("7").findAll("button").map(button => button.attributes("aria-label"))).toEqual(["Cancel post"]);
        expect(wrapper.find("[data-testid='bot-post-tools']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-to-input']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='bot-post-poster']").exists()).toBe(false);
        expect(mockInvoke.mock.calls.map(call => call[0])).toEqual(["OpenBot"]);

        await cancel("7");
        expect(rowIds()).toEqual([]);
    });

    test("looks for a post now whose answer was lost, and never posts it again", async () => {
        answers.PostNow = () => {
            held.b1.posts = [...held.b1.posts, post(2, "Hello")];
            return lost();
        };
        await draw();
        await write("Hello", null);
        composer().vm.$emit("send", "Hello");
        await flushPromises();

        expect(callsOf("PostNow")).toHaveLength(1);
        expect(wrapper.get("[data-testid='bot-refusal']").text()).toBe("We could not tell whether that went through. Look at the posts above before trying again. Your message is still here.");
        expect(box().props("text")).toBe("Hello");
        expect(wrapper.findAll("[data-testid='bot-post']")).toHaveLength(2);
    });

    test("brings a post just made into view, one Rock could not read back included", async () => {
        answers.PostNow = () => ok(post(2, "Hello"));
        await draw();
        await write("Hello", null);
        composer().vm.$emit("send", "Hello");
        await flushPromises();
        expect(wrapper.findComponent(BotFeed).props("reveal")).toEqual({ kind: "post", id: 2 });

        answers.PostNow = () => {
            held.b1.posts = [...held.b1.posts, post(2, "Hello"), post(3, "Hello again")];
            return ok(null);
        };
        await write("Hello again", null);
        composer().vm.$emit("send", "Hello again");
        await flushPromises();
        expect(wrapper.findComponent(BotFeed).props("reveal")).toEqual({ kind: "post", id: 3 });
    });

    describe("as a post's minute comes", () => {
        /** The server posting what is due: the row leaves the queue and its post joins the feed. */
        function goOut(): void {
            held.b1 = { posts: [...held.b1.posts, post(held.b1.posts.length + 1, "Scheduled 7")], comingUp: [], extra: { churchNow: "2026-12-15T10:01:15" } };
        }

        beforeEach(() => {
            jest.useFakeTimers();
            held.b1.comingUp = [queued("7", "2026-12-15T10:01")];
        });

        async function pass(seconds: number): Promise<void> {
            await jest.advanceTimersByTimeAsync(seconds * 1000);
            await flushPromises();
        }

        test("reads the church clock at midnight with an empty queue and again on return", async () => {
            held.b1 = { posts: [], comingUp: [], extra: { churchNow: "2026-12-15T23:59:58" } };
            await draw();
            await write("Hello");
            const label = (): string => wrapper.get("[data-testid='composer-later-words']").text();
            expect(label()).toContain("tomorrow");
            held.b1.extra.churchNow = "2026-12-16T00:00:01";
            await pass(3);
            expect(label()).toContain("today");
            held.b1.extra.churchNow = "2026-12-17T01:00:00";
            document.dispatchEvent(new Event("visibilitychange"));
            await flushPromises();
            expect(label()).toContain("yesterday");
        });

        test("moves it to the feed and the sidebar's line, then reads no more", async () => {
            await draw();
            await pass(65);
            expect(rowIds()).toEqual(["7"]);

            goOut();
            await pass(15);
            expect(rowIds()).toEqual([]);
            expect(wrapper.findAll("[data-testid='bot-post']")).toHaveLength(2);
            expect(wrapper.findAll("[data-testid='row-preview']")[0].text()).toBe("Scheduled 7");

            const reads = readsOf("b1");
            await pass(3600);
            expect(readsOf("b1")).toBe(reads);
        });

        test("keeps the one open in the editor, words and all, until it is saved or closed", async () => {
            await draw();
            await edit("7");
            const input = row("7").get("[data-testid='edit-input']").element;
            input.replaceChildren(document.createTextNode("Half a thought"));
            goOut();
            await pass(80);

            expect(wrapper.findAll("[data-testid='bot-post']")).toHaveLength(2);
            expect(row("7").get("[data-testid='edit-input']").element).toBe(input);
            expect(input.textContent).toBe("Half a thought");
            expect(row("7").text()).toContain("This message was already sent or canceled.");

            wrapper.findComponent(QueuedRow).vm.$emit("cancelEdit");
            await flushPromises();
            expect(rowIds()).toEqual([]);
        });

        test("reads it no more once another bot is chosen, or the page is gone", async () => {
            await draw();
            await choose(1);
            const reads = readsOf("b1");
            await pass(600);
            expect(readsOf("b1")).toBe(reads);

            await choose(0);
            const total = callsOf("OpenBot").length;
            wrapper.unmount();
            await pass(600);
            expect(callsOf("OpenBot")).toHaveLength(total);
        });

        test("says nothing of a reading that failed, and looks again", async () => {
            await draw();
            const openBot = answers.OpenBot;
            answers.OpenBot = () => refused("Chat could not be reached.");
            await pass(80);
            expect(wrapper.find("[data-testid='bots-error']").exists()).toBe(false);
            expect(rowIds()).toEqual(["7"]);

            answers.OpenBot = openBot;
            goOut();
            await pass(20);
            expect(rowIds()).toEqual([]);
        });

        test("leaves a refused older page to its own Try again", async () => {
            held.b1.extra = { nextCursor: 1 };
            await draw();
            const openBot = answers.OpenBot;
            answers.OpenBot = payload => payload.cursor === undefined ? openBot(payload) : refused("Older posts could not be read.");
            await (wrapper.findComponent(BotFeed).props("loadOlder") as () => Promise<void>)();
            await flushPromises();
            await pass(80);

            expect(wrapper.findComponent(BotFeed).props("olderError")).toBe("Older posts could not be read.");
        });

        test("offers To its channels once the bot is found turned on again", async () => {
            held.b1.extra = { bot: { ...chip, isActive: false } };
            await draw();
            expect(callsOf("GetChannels")).toHaveLength(0);

            held.b1.extra = {};
            await pass(80);
            expect(box().props("channels")).toEqual([prayer]);
        });

        // The reading saw the post before the answer that made it came back.
        test("shows once a post made here that a reading already brought", async () => {
            let release: (value: unknown) => void = () => undefined;
            answers.PostNow = () => new Promise(resolve => release = resolve);
            await draw();
            await write("Hello", null);
            composer().vm.$emit("send", "Hello");
            held.b1.posts = [...held.b1.posts, post(2, "Hello")];
            await pass(80);
            expect(wrapper.findAll("[data-testid='bot-post']")).toHaveLength(2);

            release(ok(post(2, "Hello")));
            await flushPromises();
            expect(wrapper.findAll("[data-testid='bot-post']")).toHaveLength(2);
        });
    });

    describe("after a reload", () => {
        const tenant = "d0000001-0000-4000-8000-000000000000";
        const me = "a0000001-0000-4000-8000-000000000000";
        const chatKey = (organization: string, person: string): string => `rock-chat:draft:${organization}:${person}:c0000001-0000-4000-8000-000000000000`;
        const chatDraft = (): string => JSON.stringify({ text: "words to Team", mentions: [], at: Date.now() });

        beforeEach(() => signIn(me));

        afterEach(() => {
            localStorage.clear();
            document.cookie = "rock_chat_signed_in=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/";
            delete mockConfig.tenantId;
        });

        /** Rock's mark of who is signed in to this browser. */
        function signIn(person: string): void {
            document.cookie = `rock_chat_signed_in=${person}.kept; path=/`;
        }

        async function load(tenantId: string | null = tenant): Promise<void> {
            Object.assign(mockConfig, { canCreate: true, bots: [chip, github], personAliasGuid: me, personName: "Ted Decker", tenantId });
            wrapper = mount(ChatBots, { attachTo: document.body });
            await flushPromises();
        }

        /** The page goes, as a reload takes it, and comes again. */
        async function reload(tenantId: string | null = tenant): Promise<void> {
            window.dispatchEvent(new Event("pagehide"));
            wrapper.unmount();
            await load(tenantId);
        }

        test("the words are back in their own bot's box, with the channel and the time they were written for", async () => {
            await load();
            await write("half a post");

            await reload();

            expect(box().props()).toMatchObject({ text: "half a post", at, channel: prayer, refusal: null });
            await choose(1);
            expect(box().props()).toMatchObject({ text: "", at: null, channel: null });
        });

        test("words that were posted do not come back", async () => {
            answers.PostNow = () => ok(post(2, "Hello"));
            await load();
            await write("Hello", null);
            composer().vm.$emit("send", "Hello");
            await flushPromises();
            expect(box().props("text")).toBe("");

            await reload();

            expect(box().props("text")).toBe("");
        });

        test("words whose post was still out come back saying they may be posted already", async () => {
            answers.PostNow = () => new Promise(() => undefined);
            await load();
            await write("Hello", null);
            composer().vm.$emit("send", "Hello");
            await flushPromises();
            expect(box().props("refusal")).toBeNull();

            await reload();

            expect(box().props()).toMatchObject({ text: "Hello", refusal: expect.stringContaining("could not tell whether that went through") });
        });

        test("a schedule still out is asked again only under the id it was first given", async () => {
            answers.SchedulePost = () => new Promise(() => undefined);
            await load();
            await write("Hello");
            await schedule("Hello");

            await reload();
            answers.SchedulePost = payload => ok(payload.scheduledId);
            (box().props("retry") as { again: () => void }).again();
            await flushPromises();

            const [first, second] = idsAsked();
            expect(second).toBe(first);
            expect(box().props("text")).toBe("");
        });

        test("an open page shows nothing of what was written once somebody else has signed in elsewhere", async () => {
            const reloading = jest.spyOn(console, "error").mockImplementation(() => undefined);
            await load();
            await write("half a post");

            signIn("a0000009-0000-4000-8000-000000000000");
            window.dispatchEvent(new Event("focus"));
            await flushPromises();

            expect(box().props()).toMatchObject({ text: "", at: null, channel: null });
            window.dispatchEvent(new Event("pagehide"));
            expect(Object.keys(localStorage)).toEqual([]);
            reloading.mockRestore();
        });

        test("an open page not yet marked keeps its words as the person themselves opens chat", async () => {
            document.cookie = "rock_chat_signed_in=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/";
            await load();
            await write("half a post");

            signIn(me);
            window.dispatchEvent(new Event("focus"));
            await flushPromises();

            expect(box().props("text")).toBe("half a post");
        });

        /** The page open in another tab, which takes the box's words to another channel. */
        async function inAnotherTab(act: (there: VueWrapper) => Promise<void>): Promise<void> {
            const there = mount(ChatBots, { attachTo: document.body });
            await flushPromises();
            await act(there);
            window.dispatchEvent(new Event("pagehide"));
            there.unmount();
            await flushPromises();
        }

        test.each([["post", null], ["schedule", at]])("a late answer to a %s leaves the same words prepared for another channel in another tab", async (_what, time) => {
            const staff = { ...prayer, channel_id: "c0000009-0000-4000-8000-000000000000", name: "Staff" };
            answers.GetChannels = () => ok([prayer, staff]);
            let answer: (value: unknown) => void = () => undefined;
            answers.PostNow = answers.SchedulePost = () => new Promise(done => answer = done);
            await load();
            await write("Hello", time);
            composer().vm.$emit(...(time ? ["schedule", "Hello", time] : ["send", "Hello"]) as [string]);
            await flushPromises();
            await inAnotherTab(async there => {
                there.findComponent(BotBox).vm.$emit("update:text", "Hello");
                there.findComponent(BotBox).vm.$emit("update:channel", staff);
                await flushPromises();
            });

            answer(ok(time ? idsAsked()[0] : post(2, "Hello")));
            await flushPromises();
            await reload();

            expect(box().props()).toMatchObject({ text: "Hello", channel: staff });
        });

        test.each([["time", "update:at", at], ["channel", "update:channel", null]])("a %s chosen here leaves alone the words another tab has just written for another channel", async (_what, event, value) => {
            const staff = { ...prayer, channel_id: "c0000009-0000-4000-8000-000000000000", name: "Staff" };
            answers.GetChannels = () => ok([prayer, staff]);
            await load();
            await write("for staff", null);
            box().vm.$emit("update:channel", staff);
            await flushPromises();
            await inAnotherTab(async there => {
                there.findComponent(BotBox).vm.$emit("update:text", "for prayer alone");
                there.findComponent(BotBox).vm.$emit("update:channel", prayer);
                await flushPromises();
            });
            expect(box().props()).toMatchObject({ text: "for staff", channel: staff });

            box().vm.$emit(event, value);
            await flushPromises();
            expect(box().props()).toMatchObject({ text: "for prayer alone", channel: prayer, at: null });

            await reload();

            expect(box().props()).toMatchObject({ text: "for prayer alone", channel: prayer, at: null });
        });

        test("To names the channel as it is offered now, and none that is offered no longer", async () => {
            await load();
            await write("half a post");
            const renamed = { ...prayer, name: "Prayer, leaders", is_public: !prayer.is_public };
            answers.GetChannels = () => ok([renamed]);

            await reload();
            expect(box().props("channel")).toEqual(renamed);
            expect(JSON.stringify(Object.values(localStorage))).not.toContain(prayer.name);

            answers.GetChannels = () => ok([]);
            await reload();
            expect(box().props()).toMatchObject({ channel: null, text: "half a post" });
        });

        test("a refused post comes back as ordinary words, not as one that may be posted", async () => {
            answers.PostNow = () => refused("No.");
            await load();
            await write("Hello", null);
            composer().vm.$emit("send", "Hello");
            await flushPromises();
            expect(box().props("refusal")).toBe("No.");

            await reload();

            expect(box().props()).toMatchObject({ text: "Hello", refusal: null });
        });

        test("words changed after a lost post are no longer said to be posted", async () => {
            answers.PostNow = lost;
            await load();
            await write("Hello", null);
            composer().vm.$emit("send", "Hello");
            await flushPromises();
            await reload();
            expect(box().props("refusal")).not.toBeNull();

            composer().vm.$emit("update:text", "Hello again");
            await flushPromises();
            expect(box().props("refusal")).toBeNull();
            await reload();

            expect(box().props()).toMatchObject({ text: "Hello again", refusal: null });
        });

        test("chat's own drafts stay on the device", async () => {
            localStorage.setItem(chatKey(tenant, me), chatDraft());

            await load();
            await write("half a post");
            await reload();

            expect(localStorage.getItem(chatKey(tenant, me))).toContain("words to Team");
        });

        test.each([
            ["the organization's id is not told", null, me],
            ["the browser is marked as another person's", tenant, "a0000009-0000-4000-8000-000000000000"]
        ])("where %s, nothing is kept and nothing of chat's is taken", async (_what, tenantId, owner) => {
            signIn(owner);
            localStorage.setItem(chatKey(tenant, owner), chatDraft());

            await load(tenantId);
            await write("half a post");
            expect(box().props("text")).toBe("half a post");
            await reload(tenantId);

            expect(box().props("text")).toBe("");
            expect(Object.keys(localStorage)).toEqual([chatKey(tenant, owner)]);
        });
    });
});
