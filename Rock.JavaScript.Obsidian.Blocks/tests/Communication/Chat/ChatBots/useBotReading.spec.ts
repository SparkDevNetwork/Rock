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
// The open bot kept as the server has it: read again shortly after a scheduled post's minute and
// never otherwise, stopped when the page goes or another bot is chosen, and never from an answer
// that a write made here has since overtaken.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import { defineComponent } from "vue";
import { BotAnswer, BotDetail, QueuedPost } from "../../../../src/Communication/Chat/ChatBots/types.partial";
import { BotReading, useBotReading } from "../../../../src/Communication/Chat/ChatBots/useBotReading.partial";
import { bot, detail, post, queued } from "./botShapes";

const second = 1000;
const minute = 60 * second;
const hour = 60 * minute;

const chip = bot("b1", "Chip");
const at9 = (comingUp: QueuedPost[], posts = [post(1, "One")]): BotDetail => detail(chip, posts, { comingUp, churchNow: "2026-12-15T09:00:00" });

describe("the open bot's reading", () => {
    let reading: BotReading;
    let host: VueWrapper;
    let openBot: jest.Mock;
    let readAgain: jest.Mock;

    beforeEach(() => {
        jest.useFakeTimers({ now: new Date("2026-12-15T16:00:00Z") });
        openBot = jest.fn();
        readAgain = jest.fn(async () => undefined);
        host = mount(defineComponent({
            setup() {
                reading = useBotReading(openBot, readAgain);
                return () => null;
            }
        }));
    });

    afterEach(() => {
        host.unmount();
        jest.useRealTimers();
    });

    test.each([
        ["2027-03-14", "05", "07", 2, "03"],
        ["2027-11-07", "04", "07", 3, "02"]
    ] as const)("keeps church time and the next read across the clock change on %s", async (day, start, due, elapsed, hourShown) => {
        const shown = {
            ...at9([]),
            churchNow: `${day}T00:00:00`,
            churchTimeZone: "America/New_York",
            nowUtcMs: Date.parse(`${day}T${start}:00:00Z`),
            comingUp: [{ ...queued("1", `${day}T${hourShown}:30`), sendAtUtcMs: Date.parse(`${day}T${due}:30:00Z`) }]
        };
        reading.show(shown);
        await jest.advanceTimersByTimeAsync(elapsed * hour);
        expect(reading.clock.value.now()).toBe(`${day}T${hourShown}:00`);
        await jest.advanceTimersByTimeAsync(30 * minute + 9 * second);
        expect(readAgain).not.toHaveBeenCalled();
        await jest.advanceTimersByTimeAsync(6 * second);
        expect(readAgain.mock.calls).toEqual([["b1"]]);
    });

    test("is asked for again 10 to 15 seconds after the next scheduled post's minute", async () => {
        reading.show(at9([queued("1", "2026-12-15T09:05")]));

        await jest.advanceTimersByTimeAsync(5 * minute + 9 * second);
        expect(readAgain).not.toHaveBeenCalled();

        await jest.advanceTimersByTimeAsync(6 * second);
        expect(readAgain.mock.calls).toEqual([["b1"]]);
    });

    test("is never asked for again with nothing waiting", async () => {
        reading.show(at9([queued("1", "2026-12-15T08:00", { notPostedReason: "late" })]));
        await jest.advanceTimersByTimeAsync(5 * hour);

        expect(readAgain).not.toHaveBeenCalled();
        expect(jest.getTimerCount()).toBe(0);
    });

    // A browser's timer holds at most 24 days, and one set for longer goes off at once.
    test("waits for a post weeks ahead an hour at a time, reading nothing meanwhile", async () => {
        const spy = jest.spyOn(window, "setTimeout");
        reading.show(at9([queued("1", "2027-03-15T09:00")]));
        await jest.advanceTimersByTimeAsync(3 * hour);

        expect(readAgain).not.toHaveBeenCalled();
        expect(Math.max(...spy.mock.calls.map(call => call[1] ?? 0))).toBeLessThanOrEqual(hour);
        spy.mockRestore();
    });

    test("is asked for again after a reading that failed, closely and then each minute", async () => {
        reading.show(at9([queued("1", "2026-12-15T09:00")]));

        await jest.advanceTimersByTimeAsync(2 * minute + 30 * second);
        const closely = readAgain.mock.calls.length;
        expect(closely).toBeGreaterThanOrEqual(7);

        await jest.advanceTimersByTimeAsync(5 * minute);
        expect(readAgain.mock.calls.length - closely).toBe(5);
    });

    test("stops once it is closed, and once the page is gone, a reading still out included", async () => {
        reading.show(at9([queued("1", "2026-12-15T09:05")]));
        reading.close();
        await jest.advanceTimersByTimeAsync(hour);
        expect(readAgain).not.toHaveBeenCalled();

        let release: () => void = () => undefined;
        readAgain.mockImplementation(() => new Promise<void>(resolve => release = resolve));
        reading.show(at9([queued("1", "2026-12-15T09:05")]));
        await jest.advanceTimersByTimeAsync(6 * minute);
        expect(readAgain).toHaveBeenCalledTimes(1);

        host.unmount();
        reading.show(at9([queued("1", "2026-12-15T09:05")]));
        release();
        await jest.advanceTimersByTimeAsync(hour);
        expect(readAgain).toHaveBeenCalledTimes(1);
    });

    test("keeps the church's time with the reading it came with, however the page changes it since", async () => {
        reading.show(at9([]));
        await jest.advanceTimersByTimeAsync(10 * minute);
        reading.detail.value = { ...at9([]), posts: [] };

        expect(reading.clock.value.now()).toBe("2026-12-15T09:10");
    });

    // The answer was made before the write was, so showing it would take back what was just done.
    test("reads once more where a write to the same bot was answered while it was out", async () => {
        const releases: Array<(answer: BotAnswer<BotDetail>) => void> = [];
        openBot.mockImplementation(() => new Promise(resolve => releases.push(resolve)));
        const read = reading.read("b1");

        expect(await reading.write("b1", Promise.resolve("done"))).toBe("done");
        releases[0]({ isOk: true, value: at9([]) });
        await jest.advanceTimersByTimeAsync(0);
        expect(openBot).toHaveBeenCalledTimes(2);

        releases[1]({ isOk: true, value: at9([queued("1", "2026-12-16T09:00")]) });
        const answer = await read;
        expect(answer.isOk && answer.value.comingUp).toHaveLength(1);
    });

    test("reads once where the write was another bot's", async () => {
        openBot.mockImplementation(async () => {
            await reading.write("b2", Promise.resolve());
            return { isOk: true, value: at9([]) };
        });
        await reading.read("b1");
        await flushPromises();

        expect(openBot).toHaveBeenCalledTimes(1);
    });
});
