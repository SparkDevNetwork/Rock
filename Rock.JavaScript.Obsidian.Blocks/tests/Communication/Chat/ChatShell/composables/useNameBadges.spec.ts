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
import type { TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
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

test("another room keeps what is known of a person, and loss of the private topic drops it, even in flight", async () => {
    const { reader, status, room, call, replies } = setup();
    reader.register("anna");
    const answer = { ok: true, data: { anna: ["key"] } } as const;
    status("SUBSCRIBED");
    await nextTick();
    replies[0](answer);
    await nextTick();
    room.value = "another";
    await nextTick();
    expect(reader.of("anna")).toHaveLength(1);
    expect(call).toHaveBeenCalledTimes(1);
    reader.register("ben");
    await nextTick();
    status("CHANNEL_ERROR");
    expect(reader.of("anna")).toEqual([]);
    replies[1]({ ok: true, data: { ben: ["key"] } });
    await nextTick();
    expect(reader.of("ben")).toEqual([]);
    status("SUBSCRIBED");
    await nextTick();
    replies[2](answer);
    await nextTick();
    expect(reader.of("anna")).toHaveLength(1);
    reader.stop();
});

describe("a message carries its writer's badges", () => {
    /** A copy as the platform states it, with the writer's keys; none from a platform that does not send them. */
    const by = (alias: string, keys?: string[] | null, blocked?: boolean): Pick<TimelineMessage, "person_alias_guid" | "sender_badge_keys" | "blocked"> =>
        ({ person_alias_guid: alias, ...(keys === undefined ? {} : { sender_badge_keys: keys }), ...(blocked ? { blocked } : {}) });

    test("forty new writers, some with none, are drawn with no call, before the private topic is joined too", async () => {
        const { reader, status, call } = setup();
        reader.carried(Array.from({ length: 40 }, (_, i) => by(`P${i}`, i % 2 === 0 ? ["key"] : [])));
        for (let i = 0; i < 40; i++) {
            reader.register(`p${i}`);
        }
        expect(reader.of("p0").map(b => b.name)).toEqual(["Staff"]);
        expect(reader.of("p1")).toEqual([]);
        status("SUBSCRIBED");
        await nextTick();
        expect(call).not.toHaveBeenCalled();
        expect(reader.of("p0")).toHaveLength(1);

        reader.carried([by("new", ["key"])]);
        reader.register("new");
        await nextTick();
        expect(reader.of("new")).toHaveLength(1);
        expect(call).not.toHaveBeenCalled();
        reader.stop();
    });

    test("one from a platform that does not carry them yet is asked for", async () => {
        const { reader, status, call } = setup();
        reader.carried([by("anna")]);
        reader.register("anna");
        status("SUBSCRIBED");
        await nextTick();
        expect(call).toHaveBeenCalledWith("chat_name_badges", { p_channel_id: "room", p_aliases: ["anna"] });
        reader.stop();
    });

    test("a blocked person's say nothing, and an unlisted badge shows nothing", () => {
        const { reader } = setup();
        reader.carried([by("anna", ["key"], true), by("ben", null, true), by("cara", ["gone"])]);
        expect(["anna", "ben", "cara"].map(alias => reader.of(alias))).toEqual([[], [], []]);
        reader.stop();
    });

    test("a newer message takes the place of an older answer", () => {
        const { reader } = setup();
        reader.carried([by("anna", ["key"])]);
        reader.carried([by("anna", [])]);
        expect(reader.of("anna")).toEqual([]);
        reader.stop();
    });

    test("a changed badge reads the people on screen again, and one not on screen as they are drawn", async () => {
        const { reader, status, signal, call, replies } = setup();
        reader.carried([by("anna", ["key"]), by("ben", ["key"])]);
        reader.register("anna");
        status("SUBSCRIBED");
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        try {
            signal({});
            jest.advanceTimersByTime(20_000);
            await nextTick();
            expect(call.mock.calls).toEqual([["chat_name_badges", { p_channel_id: "room", p_aliases: ["anna"] }]]);
            replies[0]({ ok: true, data: {} });
            await nextTick();
            expect(reader.of("anna")).toEqual([]);

            // what was carried before the change is not drawn after it
            expect(reader.of("ben")).toEqual([]);
            reader.register("ben");
            await nextTick();
            expect(call).toHaveBeenLastCalledWith("chat_name_badges", { p_channel_id: "room", p_aliases: ["ben"] });
        }
        finally {
            jest.useRealTimers();
            reader.stop();
        }
    });

    test("a private topic lost and joined again reads the people on screen again, as a change may have been missed", async () => {
        const { reader, status, call } = setup();
        reader.carried([by("anna", ["key"])]);
        reader.register("anna");
        status("TIMED_OUT");
        reader.carried([by("anna", ["key"])]);
        expect(call).not.toHaveBeenCalled();
        status("SUBSCRIBED");
        await nextTick();
        expect(call).toHaveBeenCalledTimes(1);
        reader.stop();
    });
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

    test("another room chosen meanwhile is the one asked, once, and a stopped page reads nothing", async () => {
        const { reader, signal, call, room } = await shown();
        signal({});
        room.value = "another";
        await nextTick();
        expect(call).toHaveBeenCalledTimes(1);
        jest.advanceTimersByTime(60_000);
        await nextTick();
        expect(call).toHaveBeenCalledTimes(2);
        expect(call).toHaveBeenLastCalledWith("chat_name_badges", { p_channel_id: "another", p_aliases: ["anna"] });

        signal({});
        reader.stop();
        jest.advanceTimersByTime(60_000);
        await nextTick();
        expect(call).toHaveBeenCalledTimes(2);
    });
});
