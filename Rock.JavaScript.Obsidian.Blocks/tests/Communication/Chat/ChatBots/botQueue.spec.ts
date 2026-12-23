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
// What the Chat Bots page works out about a bot's queue before it draws it: the church's clock
// kept going, why a post did not go out, when to look again for one due, and how a new reading of
// the bot is laid over the one on screen without losing a post, a place or an open editor.
import { computed, effectScope, shallowRef } from "vue";
import { useLaterClock } from "../../../../src/Communication/Chat/ChatShell/sendLater.partial";
import { withHeld as hold } from "../../../../src/Communication/Chat/ChatShell/composables/useQueuedEdit.partial";
import { churchClockOf, msToNextRead, notPostedWords, wallMs, withNewest, withPost } from "../../../../src/Communication/Chat/ChatBots/botQueue.partial";
import { BotDetail, QueuedPost } from "../../../../src/Communication/Chat/ChatBots/types.partial";
import { bot, detail, post, queued } from "./botShapes";

describe("the church's clock", () => {
    beforeEach(() => {
        jest.useFakeTimers({ now: new Date("2026-12-15T17:00:20Z") });
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    test("starts at the time Rock gave and moves on as the device counts, whatever the device's own time", () => {
        const clock = churchClockOf("2026-12-15T10:00:50");
        expect(clock.now()).toBe("2026-12-15T10:00");

        jest.setSystemTime(Date.now() + 10_000);
        expect(clock.now()).toBe("2026-12-15T10:01");
        expect(clock.nowMs()).toBe(wallMs("2026-12-15T10:01:00"));
    });

    test("an open picker sees the spring jump and the following midnight on a short day", () => {
        const clock = churchClockOf("2027-03-14T01:59:50", Date.parse("2027-03-14T06:59:50Z"), "America/New_York");
        const scope = effectScope();
        const refresh = jest.fn();
        const label = scope.run(() => computed(useLaterClock(refresh, shallowRef(clock))))!;
        expect(label.value).toBe("2027-03-14T01:59");
        jest.advanceTimersByTime(10_000);
        expect(label.value).toBe("2027-03-14T03:00");
        expect(refresh).not.toHaveBeenCalled();
        jest.advanceTimersByTime(21 * 60 * 60_000);
        expect(label.value).toBe("2027-03-15T00:00");
        expect(refresh).toHaveBeenCalledTimes(1);
        scope.stop();
    });

    test("is the device's own clock where Rock gave none", () => {
        const hour = String(new Date().getHours()).padStart(2, "0");
        expect(churchClockOf(null).now().slice(11)).toBe(`${hour}:00`);
    });
});

describe("why a scheduled post did not go out", () => {
    const reasons: Array<[QueuedPost["notPostedReason"], string | null]> = [
        [null, null],
        ["off", "Chip was turned off."],
        ["cannot_post", "Ted Decker can no longer post in Prayer Requests."],
        ["listed_word", "It has a word that isn't allowed in chat."],
        ["late", "It was over an hour late."],
        ["chat_was_off", "Chat was turned off."]
    ];

    test.each(reasons)("%s", (notPostedReason, words) => {
        expect(notPostedWords(queued("1", "2026-12-15T09:00", { notPostedReason }), "Chip")).toBe(words);
    });

    test("names no channel where it was withheld", () => {
        expect(notPostedWords(queued("1", "2026-12-15T09:00", { channel: null, notPostedReason: "cannot_post" }), "Chip")).toBe("Ted Decker can no longer post there.");
    });
});

describe("when the bot is read again", () => {
    const lagMs = 12_000;
    const waitAt = (now: string, ...queue: QueuedPost[]): number | null => msToNextRead(queue, wallMs(now), lagMs);

    test("never with nothing waiting, a post that did not go out included", () => {
        expect(waitAt("2026-12-15T09:00:00")).toBeNull();
        expect(waitAt("2026-12-15T09:00:00", queued("1", "2026-12-15T08:00", { notPostedReason: "late" }))).toBeNull();
    });

    test("shortly after the soonest post's time, then closely, then each minute while one is overdue", () => {
        const soon = queued("1", "2026-12-15T09:01");
        const later = queued("2", "2026-12-15T09:30");

        expect(waitAt("2026-12-15T09:00:00", later, soon)).toBe(60_000 + lagMs);
        expect(waitAt("2026-12-15T09:01:05", later, soon)).toBe(lagMs - 5000);
        expect(waitAt("2026-12-15T09:01:12", later, soon)).toBe(15_000);
        expect(waitAt("2026-12-15T09:03:00", later, soon)).toBe(60_000);
    });
});

describe("a new reading laid over the one on screen", () => {
    const chip = bot("b1", "Chip");
    const page = (from: number, to: number, nextCursor: number | null, extra: Partial<BotDetail> = {}): BotDetail =>
        detail(chip, Array.from({ length: to - from + 1 }, (_, i) => post(from + i, `Post ${from + i}`)), { nextCursor, ...extra });
    const idsOf = (shown: BotDetail): number[] => shown.posts.map(one => one.message.id);

    test("keeps the older pages above it, and where the next one is read from", () => {
        const next = withNewest(page(1, 6, 1), page(5, 8, 5, { comingUp: [queued("1", "2026-12-16T09:00")] }));

        expect(idsOf(next)).toEqual([1, 2, 3, 4, 5, 6, 7, 8]);
        expect(next.nextCursor).toBe(1);
        expect(next.comingUp).toHaveLength(1);
    });

    test("stands alone where the two no longer meet, so no post is skipped unseen", () => {
        const next = withNewest(page(1, 4, 1), page(9, 12, 9));

        expect(idsOf(next)).toEqual([9, 10, 11, 12]);
        expect(next.nextCursor).toBe(9);
    });

    test("stands alone where it holds every post there is", () => {
        expect(idsOf(withNewest(page(1, 4, 1), page(3, 5, null)))).toEqual([3, 4, 5]);
    });
});

// A post made here can be read back by a reading before the answer that made it lands.
describe("a post put among the ones shown", () => {
    test("joins at its place, and takes the place of the copy already there", () => {
        const shown = [post(1, "One"), post(3, "Three")];

        expect(withPost(shown, post(4, "Four")).map(one => one.message.id)).toEqual([1, 3, 4]);
        expect(withPost(shown, post(2, "Two")).map(one => one.message.id)).toEqual([1, 2, 3]);
        expect(withPost(shown, post(3, "Three, again")).map(one => one.message.body)).toEqual(["One", "Three, again"]);
    });
});

describe("the post open in the editor", () => {
    const first = queued("1", "2026-12-16T09:00");
    const held = queued("2", "2026-12-16T10:00");
    const last = queued("3", "2026-12-16T11:00");
    // Typed for ids that are numbers, and only ever compares them.
    const holdAny = hold as unknown as (rows: QueuedPost[], post: QueuedPost | null, time: (one: QueuedPost) => string | null) => QueuedPost[];
    const withHeld = (rows: QueuedPost[], post: QueuedPost | null): QueuedPost[] => holdAny(rows, post, one => one.notPostedReason ? null : one.at);
    const failed = queued("4", "2026-12-14T11:00", { notPostedReason: "late" });

    test("keeps its place though it is in the queue no more", () => {
        expect(withHeld([failed, first, last], held)).toEqual([failed, first, held, last]);
        expect(withHeld([first], held)).toEqual([first, held]);
        expect(withHeld([], held)).toEqual([held]);
        expect(withHeld([first, last], failed)).toEqual([failed, first, last]);
    });

    test("is not drawn twice, and nothing is held with no editor open", () => {
        const queue = [first, held, last];

        expect(withHeld(queue, held)).toBe(queue);
        expect(withHeld(queue, null)).toBe(queue);
    });
});
