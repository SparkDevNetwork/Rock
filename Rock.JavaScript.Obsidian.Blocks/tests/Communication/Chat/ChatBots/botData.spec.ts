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
// The page talks to the server through one module: each request is one block action, named for
// what it does, with the bot named by its key. An answer comes back as its value or as the reason
// it was refused, in the server's own words, so the page never guesses why; a request that never
// reached the server says so plainly.
import { createBotData } from "../../../../src/Communication/Chat/ChatBots/botData.partial";

type Call = [string, Record<string, unknown>];

function fakeInvoke(answer: unknown): { invoke: jest.Mock, calls: () => Call[] } {
    const invoke = jest.fn(async () => answer);
    return { invoke, calls: () => invoke.mock.calls as unknown as Call[] };
}

const ok = (data: unknown): unknown => ({ isSuccess: true, data, errorMessage: null });
const refused = (errorMessage: string | null): unknown => ({ isSuccess: false, data: null, errorMessage });

describe("the bots page's requests", () => {
    test.each([
        ["openBot", (d: ReturnType<typeof createBotData>) => d.openBot("b1"), "OpenBot", { botIdKey: "b1" }],
        ["channels", (d: ReturnType<typeof createBotData>) => d.channels("b1"), "GetChannels", { botIdKey: "b1" }],
        ["emojis", (d: ReturnType<typeof createBotData>) => d.emojis("b1"), "GetEmojis", { botIdKey: "b1" }],
        ["postNow", (d: ReturnType<typeof createBotData>) => d.postNow("b1", "ch1", "Hello"), "PostNow", { botIdKey: "b1", channelId: "ch1", body: "Hello" }],
        ["editPost", (d: ReturnType<typeof createBotData>) => d.editPost("b1", 42, "Hi"), "EditPost", { botIdKey: "b1", messageId: 42, body: "Hi" }],
        ["removePost", (d: ReturnType<typeof createBotData>) => d.removePost("b1", 42), "RemovePost", { botIdKey: "b1", messageId: 42 }],
        ["setActive", (d: ReturnType<typeof createBotData>) => d.setActive("b1", false), "SetActive", { botIdKey: "b1", isActive: false }],
        ["saveBot, a new one", (d: ReturnType<typeof createBotData>) => d.saveBot(null, { name: "Chip", description: "Helper", isPhotoChanged: false, photoFileGuid: null }), "SaveBot", { botIdKey: null, name: "Chip", description: "Helper", isPhotoChanged: false, photoFileGuid: null }],
        ["saveBot, an edit", (d: ReturnType<typeof createBotData>) => d.saveBot("b1", { name: "Chip", description: "", isPhotoChanged: true, photoFileGuid: "f1" }), "SaveBot", { botIdKey: "b1", name: "Chip", description: "", isPhotoChanged: true, photoFileGuid: "f1" }]
    ])("%s is one block action naming the bot by its key", async (_name, request, action, payload) => {
        const { invoke, calls } = fakeInvoke(ok({}));
        await request(createBotData(invoke, jest.fn()));
        expect(calls()).toEqual([[action, payload]]);
    });

    test("an answer comes back as its value", async () => {
        const detail = { bot: { idKey: "b1" }, posts: [], posterNames: [], securityEntityTypeIdKey: null, workflows: [] };
        const { invoke } = fakeInvoke(ok(detail));
        expect(await createBotData(invoke, jest.fn()).openBot("b1")).toEqual({ isOk: true, value: detail });
    });

    test("a refusal comes back with the server's own reason", async () => {
        const { invoke } = fakeInvoke(refused("You can no longer post in Group Leaders, so you can't post there as Chip."));
        expect(await createBotData(invoke, jest.fn()).postNow("b1", "ch1", "Hi")).toEqual({
            isOk: false,
            reason: "You can no longer post in Group Leaders, so you can't post there as Chip."
        });
    });

    test("a refusal without words, or a request that never arrived, says chat could not be reached", async () => {
        const plainly = { isOk: false, reason: "Chat could not be reached. Try again in a few minutes." };
        expect(await createBotData(fakeInvoke(refused(null)).invoke, jest.fn()).channels("b1")).toEqual(plainly);

        const lost = jest.fn(async () => {
            throw new Error("network");
        });
        expect(await createBotData(lost, jest.fn()).channels("b1")).toEqual(plainly);
    });

    test("a photo is uploaded as the bot photo file type the page was given, and answers its file", async () => {
        const upload = jest.fn(async () => ({ value: "f9", text: "chip.png" }));
        const data = createBotData(fakeInvoke(ok({})).invoke, upload, "t-photo");
        const file = new File(["x"], "chip.png", { type: "image/png" });

        expect(await data.uploadPhoto(file)).toEqual({ isOk: true, value: "f9" });
        expect(upload).toHaveBeenCalledWith(file, "t-photo");
    });

    test("a photo that could not be uploaded says so", async () => {
        const upload = jest.fn(async () => {
            throw new Error("too big");
        });
        const data = createBotData(fakeInvoke(ok({})).invoke, upload, "t-photo");
        expect(await data.uploadPhoto(new File(["x"], "chip.png"))).toEqual({ isOk: false, reason: "The photo could not be uploaded. Try another one." });
    });
});

/*
    A post or a schedule whose answer was lost may have been made: asked again it would go out
    twice. So it is asked once, and said as unsure, apart from a refusal, which did nothing.
*/
describe("the bots page's requests that must never be made twice", () => {
    type Data = ReturnType<typeof createBotData>;
    const at = "2026-12-16T09:00";
    const postLost = "We could not tell whether that went through. Look at the posts above before trying again.";
    const queueLost = (done: string): string => `We could not tell whether it was ${done}. Look under Coming up before trying again.`;
    const writes: Array<[string, (data: Data) => Promise<unknown>, string, Record<string, unknown>, string]> = [
        ["postNow", d => d.postNow("b1", "ch1", "Hello"), "PostNow", { botIdKey: "b1", channelId: "ch1", body: "Hello" }, postLost],
        ["editPost", d => d.editPost("b1", 42, "Hi"), "EditPost", { botIdKey: "b1", messageId: 42, body: "Hi" }, postLost],
        ["schedule", d => d.schedule("b1", "s7", { channelId: "ch1", body: "Hello", at }), "SchedulePost", { botIdKey: "b1", scheduledId: "s7", channelId: "ch1", body: "Hello", at }, queueLost("scheduled")],
        ["editScheduled", d => d.editScheduled("b1", "s7", 3, "Hi", at), "EditScheduledPost", { botIdKey: "b1", scheduledId: "s7", revision: 3, body: "Hi", at }, queueLost("changed")],
        ["editScheduled, its words alone", d => d.editScheduled("b1", "s7", 3, "Hi"), "EditScheduledPost", { botIdKey: "b1", scheduledId: "s7", revision: 3, body: "Hi" }, queueLost("changed")],
        ["cancelScheduled", d => d.cancelScheduled("b1", "s7", 3), "CancelScheduledPost", { botIdKey: "b1", scheduledId: "s7", revision: 3 }, queueLost("canceled")]
    ];

    const failed = (statusCode: number, errorMessage: string | null): unknown => ({ isSuccess: false, data: null, errorMessage, statusCode });

    test.each(writes)("%s is one block action, its answer the value given", async (_name, request, action, payload) => {
        const { invoke, calls } = fakeInvoke(ok(7));
        expect(await request(createBotData(invoke, jest.fn()))).toEqual({ isOk: true, value: 7 });
        expect(calls()).toEqual([[action, payload]]);
    });

    test.each(writes)("%s, its answer lost, is unsure and is never asked again", async (_name, request, _action, _payload, lost) => {
        const thrown = jest.fn(async () => {
            throw new Error("network");
        });
        expect(await request(createBotData(thrown, jest.fn()))).toEqual({ isOk: false, reason: lost, isUnsure: true });
        expect(thrown).toHaveBeenCalledTimes(1);

        for (const statusCode of [0, 500, 502]) {
            const { invoke } = fakeInvoke(failed(statusCode, "An error has occurred."));
            expect(await request(createBotData(invoke, jest.fn()))).toEqual({ isOk: false, reason: lost, isUnsure: true });
            expect(invoke).toHaveBeenCalledTimes(1);
        }
    });

    test.each(writes)("%s says the block's own words where chat's answer to it was lost, still unsure", async (_name, request) => {
        const { invoke } = fakeInvoke(failed(504, "We could not tell whether Chat did that."));
        expect(await request(createBotData(invoke, jest.fn()))).toEqual({ isOk: false, reason: "We could not tell whether Chat did that.", isUnsure: true });
    });

    test.each(writes)("%s refused is not unsure", async (_name, request) => {
        const { invoke } = fakeInvoke(failed(400, "It has a word that isn't allowed in chat."));
        expect(await request(createBotData(invoke, jest.fn()))).toEqual({ isOk: false, reason: "It has a word that isn't allowed in chat." });
    });
});
