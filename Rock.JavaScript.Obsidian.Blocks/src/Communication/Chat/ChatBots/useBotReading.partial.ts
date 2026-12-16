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
// The open bot as the page last read it, kept as the server has it. The bot is read again shortly
// after a scheduled post's minute, so the post is seen to go out, and never from an answer a write
// made here has since overtaken. The page decides how a reading is laid over what it shows.

import { onBeforeUnmount, Ref, ref, ShallowRef, shallowRef } from "vue";
import { BotData } from "./botData.partial";
import { ChurchClock, churchClockOf, msToNextRead } from "./botQueue.partial";
import { BotAnswer, BotDetail } from "./types.partial";

/** The open bot, the church's time with it, and the requests that keep the two true. */
export type BotReading = {
    /** The open bot; null before one opens, and after one failed to. */
    detail: Ref<BotDetail | null>;

    /** The church's clock as the last reading set it. */
    clock: ShallowRef<ChurchClock>;

    /** A bot's newest page, asked for again where a write to the bot was answered while it was out. */
    read(botIdKey: string): Promise<BotAnswer<BotDetail>>;

    /** Waits for a write to a bot, after which a reading asked for before it is out of date. */
    write<T>(botIdKey: string, request: Promise<T>): Promise<T>;

    /** Takes a reading as what is open, and waits for its next scheduled post. */
    show(read: BotDetail): void;

    /** Stops waiting, as another bot is being opened. */
    close(): void;
};

/** A browser's timer holds no more than 24 days, so a longer wait is made an hour at a time. */
const longestWaitMs = 60 * 60_000;

/** How long after a post's time it is first looked for; each page picks its own, so a church's pages never all ask at once. */
const leastLagMs = 10_000;
const lagSpreadMs = 5000;

/**
 * Keeps the open bot as the server has it, for the life of the page that calls it.
 *
 * @param openBot Asks for a bot's newest page.
 * @param readAgain Reads the bot given and shows it, as a scheduled post's minute has passed.
 *
 * @returns The open bot and its requests.
 */
export function useBotReading(openBot: BotData["openBot"], readAgain: (botIdKey: string) => Promise<unknown>): BotReading {
    const detail = ref<BotDetail | null>(null);
    const clock = shallowRef(churchClockOf(null));

    // Whole, since a timer drops the fraction and would go off just before the time it was set for.
    const lagMs = leastLagMs + Math.round(Math.random() * lagSpreadMs);

    /** How many writes to each bot have been answered. */
    const writes = new Map<string, number>();

    /** The bot waited on; null while none is. */
    let waitedIdKey: string | null = null;
    let timer: number | undefined;
    let isPageGone = false;

    async function read(botIdKey: string): Promise<BotAnswer<BotDetail>> {
        for (;;) {
            const before = writes.get(botIdKey);
            const answer = await openBot(botIdKey);
            if (!answer.isOk || writes.get(botIdKey) === before) {
                return answer;
            }
        }
    }

    async function write<T>(botIdKey: string, request: Promise<T>): Promise<T> {
        try {
            return await request;
        }
        finally {
            writes.set(botIdKey, (writes.get(botIdKey) ?? 0) + 1);
        }
    }

    function show(shown: BotDetail): void {
        detail.value = shown;
        clock.value = churchClockOf(shown.churchNow, shown.nowUtcMs, shown.churchTimeZone);
        waitedIdKey = shown.bot.idKey;
        wait();
    }

    function close(): void {
        waitedIdKey = null;
        window.clearTimeout(timer);
        timer = undefined;
    }

    /** Sets the one timer for the next scheduled post, or none with nothing waiting. */
    function wait(): void {
        window.clearTimeout(timer);
        timer = undefined;
        if (isPageGone || !waitedIdKey) {
            return;
        }

        const waitMs = msToNextRead(detail.value?.comingUp ?? [], clock.value.nowMs(), lagMs, clock.value.utcMs?.());
        if (waitMs !== null) {
            timer = window.setTimeout(waitMs > longestWaitMs ? wait : lookAgain, Math.min(waitMs, longestWaitMs));
        }
    }

    /** Reads again; where that failed nothing new was shown, so the same queue is waited on once more. */
    async function lookAgain(): Promise<void> {
        const botIdKey = waitedIdKey;
        timer = undefined;
        if (!botIdKey) {
            return;
        }

        await readAgain(botIdKey);
        if (waitedIdKey === botIdKey && timer === undefined) {
            wait();
        }
    }

    onBeforeUnmount(() => {
        isPageGone = true;
        close();
    });

    return { detail, clock, read, write, show, close };
}
