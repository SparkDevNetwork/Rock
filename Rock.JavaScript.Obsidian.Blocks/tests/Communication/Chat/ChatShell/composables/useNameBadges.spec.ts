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

import { nextTick, ref } from "vue";
import { createNameBadges } from "../../../../../src/Communication/Chat/ChatShell/composables/useNameBadges.partial";
import type { RealtimeChannelLike, RealtimeMessageLike } from "../../../../../src/Communication/Chat/ChatShell/composables/useRealtimeHub.partial";
import type { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";

function setup() {
    let signal!: (event: RealtimeMessageLike) => void;
    let status!: (state: string) => void;
    const topic: RealtimeChannelLike = {
        rejoinTimer: { timerCalc: () => 0 },
        on: (_, __, callback) => {
            signal = callback;
            return topic;
        },
        subscribe: callback => {
            status = callback;
            return topic;
        }
    };
    const channel = jest.fn(() => topic);
    const removeChannel = jest.fn(async () => undefined);
    const room = ref("room");
    const catalog = ref([{ badge_key: "key", name: "Staff", sort_order: 0, icon_css: null, bg_color: null, fg_color: null }]);
    const replies: ((value: CallResult) => void)[] = [];
    const call = jest.fn(() => new Promise<CallResult>(resolve => replies.push(resolve)));
    const invalidateProfile = jest.fn();
    const reader = createNameBadges("church", () => room.value, () => catalog.value, call, invalidateProfile, () => false);
    reader.start({ channel, removeChannel, realtime: { setAuth: async () => undefined } }, () => 1);
    return { reader, room, channel, removeChannel, call, replies, signal, status, catalog, invalidateProfile };
}

test("two columns with repeated authors share batches, including empty answers", async () => {
    const { reader, status, call, replies, removeChannel } = setup();
    const leave = reader.register("0");
    for (let i = 0; i < 201; i++) {
        reader.register(String(i));
    }
    status("SUBSCRIBED");
    await nextTick();
    expect(call).toHaveBeenCalledTimes(2);
    expect(call).toHaveBeenNthCalledWith(1, "chat_name_badges", { p_channel_id: "room", p_aliases: Array.from({ length: 200 }, (_, i) => String(i)) });
    expect(call).toHaveBeenNthCalledWith(2, "chat_name_badges", { p_channel_id: "room", p_aliases: ["200"] });
    replies[0]({ ok: true, data: { "0": ["key"] } });
    leave();
    reader.register("1");
    await nextTick();
    expect(reader.of("0").map(b => b.name)).toEqual(["Staff"]);
    expect(reader.of("1")).toEqual([]);
    expect(call).toHaveBeenCalledTimes(2);
    reader.stop();
    expect(removeChannel).toHaveBeenCalledTimes(1);
});

test("resync clears a missed privacy change and retries a failed batch", async () => {
    const { reader, status, replies, call } = setup();
    reader.register("anna");
    status("SUBSCRIBED");
    await nextTick();
    const answer = { ok: true, data: { anna: ["key"] } } as const;
    replies[0](answer);
    await nextTick();
    expect(reader.of("anna")).toHaveLength(1);
    reader.resync();
    expect(reader.of("anna")).toEqual([]);
    await nextTick();
    replies[1]({ ok: false, status: 503, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null });
    await nextTick();
    expect(reader.of("anna")).toEqual([]);
    expect(call).toHaveBeenCalledTimes(2);
    reader.resync();
    await nextTick();
    replies[2](answer);
    await nextTick();
    expect(reader.of("anna")).toHaveLength(1);
    reader.stop();
});

test("another room or loss of the private topic drops stale answers, even in flight", async () => {
    const { reader, status, room, replies } = setup();
    reader.register("anna");
    const answer = { ok: true, data: { anna: ["key"] } } as const;
    status("SUBSCRIBED");
    await nextTick();
    replies[0](answer);
    await nextTick();
    expect(reader.of("anna")).toHaveLength(1);
    room.value = "another";
    expect(reader.of("anna")).toEqual([]);
    await nextTick();
    status("CHANNEL_ERROR");
    replies[1](answer);
    await nextTick();
    expect(reader.of("anna")).toEqual([]);
    status("SUBSCRIBED");
    await nextTick();
    replies[2](answer);
    await nextTick();
    expect(reader.of("anna")).toHaveLength(1);
    reader.stop();
});

describe("a badge changed, told to every page of the church at once", () => {
    const answer = { ok: true, data: { anna: ["key"] } } as const;

    /** Anna's badge on screen, with half the longest wait before a change is read. */
    async function shown() {
        const h = setup();
        h.reader.register("anna");
        h.status("SUBSCRIBED");
        await nextTick();
        h.replies[0](answer);
        await nextTick();
        expect(h.reader.of("anna")).toHaveLength(1);
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        jest.spyOn(Math, "random").mockReturnValue(0.5);
        return h;
    }

    afterEach(() => {
        jest.useRealTimers();
        jest.restoreAllMocks();
    });

    test("is read again once after a random wait, the old answer staying until the new one is in", async () => {
        const { reader, signal, call, replies, invalidateProfile } = await shown();

        signal({});
        signal({});
        jest.advanceTimersByTime(9_900);
        await nextTick();
        expect(call).toHaveBeenCalledTimes(1);
        // a profile that is open is one page's, so it is read at once
        expect(invalidateProfile).toHaveBeenCalled();

        jest.advanceTimersByTime(200);
        await nextTick();
        expect(call).toHaveBeenCalledTimes(2);
        expect(reader.of("anna")).toHaveLength(1);

        replies[1]({ ok: true, data: {} });
        await nextTick();
        expect(reader.of("anna")).toEqual([]);
        jest.advanceTimersByTime(60_000);
        await nextTick();
        expect(call).toHaveBeenCalledTimes(2);
        reader.stop();
    });

    test("takes the old answer away when the read fails, since the change may have hidden it", async () => {
        const { reader, signal, replies } = await shown();

        signal({});
        jest.advanceTimersByTime(20_000);
        await nextTick();
        replies[1]({ ok: false, status: 503, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null });
        await nextTick();

        expect(reader.of("anna")).toEqual([]);
        reader.stop();
    });

    test("an answer asked before the change is not taken over the one asked after it", async () => {
        const { reader, signal, call, replies } = await shown();
        reader.register("ben");
        await nextTick();
        expect(call).toHaveBeenLastCalledWith("chat_name_badges", { p_channel_id: "room", p_aliases: ["ben"] });

        signal({});
        jest.advanceTimersByTime(20_000);
        await nextTick();
        expect(call).toHaveBeenLastCalledWith("chat_name_badges", { p_channel_id: "room", p_aliases: ["anna", "ben"] });
        replies[2]({ ok: true, data: {} });
        replies[1]({ ok: true, data: { ben: ["key"] } });
        await nextTick();

        expect(reader.of("ben")).toEqual([]);
        reader.stop();
    });

    test("another room chosen meanwhile is read once, and a stopped page reads nothing", async () => {
        const { reader, signal, call, room } = await shown();
        signal({});
        room.value = "another";
        await nextTick();
        expect(call).toHaveBeenCalledTimes(2);
        jest.advanceTimersByTime(60_000);
        await nextTick();
        expect(call).toHaveBeenCalledTimes(2);

        signal({});
        reader.stop();
        jest.advanceTimersByTime(60_000);
        await nextTick();
        expect(call).toHaveBeenCalledTimes(2);
    });
});
