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
// What the Chat Bots page knows of the bot's queue without drawing it: why a post did not go out, in
// words; the church's clock, kept going between reads; when to read again so a post is seen to go
// out at its minute; and how a new reading of the bot is laid over the one on screen.

import { blockedSentence } from "../ChatShell/heldMessage.partial";
import { WallTime, wallTimeOf } from "../ChatShell/sendLater.partial";
import { BotDetail, BotPost, QueuedPost } from "./types.partial";

/** The church's wall clock: its time now as the page's parts read it, and as a number times are counted in. */
export type ChurchClock = {
    now: () => WallTime;

    /** The time now in milliseconds, comparable with `wallMs` of a time on the same clock and with nothing else. */
    nowMs: () => number;

    /** The server instant, absent on older answers that gave only wall time. */
    utcMs?: () => number;
};

/** A wall time in milliseconds, for counting between times on one clock alone. */
export function wallMs(at: string): number {
    return Date.parse(`${at}Z`);
}

/**
 * The church's clock from the time Rock gave with an answer, moved on by what the device has counted
 * since, so neither the device's zone nor its idea of the time enters into it.
 *
 * @param churchNow The church's time as the answer was made; the device's own clock where it gave none.
 * @param nowUtcMs The instant of that same reading.
 * @param timeZone The church's IANA time zone.
 *
 * @returns The clock.
 */
export function churchClockOf(churchNow: string | null | undefined, nowUtcMs?: number, timeZone?: string): ChurchClock {
    const readAt = Date.now();
    const utcMs = nowUtcMs === undefined ? undefined : () => nowUtcMs + Date.now() - readAt;
    if (utcMs && timeZone) {
        try {
            const format = new Intl.DateTimeFormat("en-US", {
                timeZone, year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", hourCycle: "h23", minute: "2-digit", second: "2-digit"
            });
            const nowMs = (): number => {
                const instant = utcMs();
                const parts = Object.fromEntries(format.formatToParts(instant).map(part => [part.type, Number(part.value)]));
                return Date.UTC(parts.year, parts.month - 1, parts.day, parts.hour, parts.minute, parts.second, instant % 1000);
            };
            return { utcMs, nowMs, now: () => new Date(nowMs()).toISOString().slice(0, 16) };
        }
        catch {
            // An older browser may not know Rock's zone. Keep its wall reading and UTC deadlines.
        }
    }

    const base = wallMs(churchNow ?? `${wallTimeOf(new Date(readAt))}:00`);
    const nowMs = (): number => base + Date.now() - readAt;

    return { utcMs, nowMs, now: () => new Date(nowMs()).toISOString().slice(0, 16) };
}

/**
 * Why a scheduled post did not go out, as the line after "Didn't post." A channel its scheduler can
 * no longer read comes with no name and is given none.
 *
 * @param post The scheduled post.
 * @param botName The bot's name.
 *
 * @returns The sentence, or null while it waits.
 */
export function notPostedWords(post: QueuedPost, botName: string): string | null {
    switch (post.notPostedReason) {
        case null:
            return null;
        case "off":
            return `${botName} was turned off.`;
        case "cannot_post":
            return `${post.scheduledBy} can no longer post ${post.channel ? `in ${post.channel.name}` : "there"}.`;
        case "listed_word":
            return "It has a word that isn't allowed in chat.";
        case "late":
            return "It was over an hour late.";
        case "chat_was_off":
            return "Chat was turned off.";
    }
}

/**
 * What a scheduled post says on screen: its words, or the sentence chat covers a blocked sender's with.
 *
 * @param post The scheduled post.
 *
 * @returns The text.
 */
export function queuedText(post: QueuedPost): string {
    return post.body ?? blockedSentence;
}

/**
 * Whether a scheduled post waits with these words at this time.
 *
 * @param post The scheduled post as the server has it.
 * @param body The words.
 * @param at The time.
 *
 * @returns Whether it does.
 */
export function isWaitingWith(post: QueuedPost, body: string, at: WallTime): boolean {
    return !post.notPostedReason && post.body?.trim() === body.trim() && post.at === at;
}

/** How often a post past its time is looked for: closely at first, then each minute, as the platform posts. */
const closelyMs = 15_000;
const closelyForMs = 2 * 60_000;
const eachMinuteMs = 60_000;

/**
 * How long until the bot is worth reading again: shortly after the next post's time, then closely
 * for two minutes, then each minute for one still waiting, as when chat is read only.
 *
 * @param queue What is scheduled.
 * @param nowMs The church's time now.
 * @param lagMs How long after its time a post is first looked for.
 * @param utcMs The current instant when Rock supplied it.
 *
 * @returns The wait in milliseconds, or null with nothing waiting.
 */
export function msToNextRead(queue: QueuedPost[], nowMs: number, lagMs: number, utcMs?: number): number | null {
    const waits = queue.filter(post => !post.notPostedReason).map(post => {
        const overdueMs = utcMs !== undefined && post.sendAtUtcMs !== undefined
            ? utcMs - post.sendAtUtcMs
            : nowMs - wallMs(`${post.at}:00`);
        if (overdueMs < lagMs) {
            return lagMs - overdueMs;
        }

        return overdueMs < closelyForMs ? closelyMs : eachMinuteMs;
    });

    return waits.length > 0 ? Math.min(...waits) : null;
}

/**
 * Lays a new reading of a bot's newest page over what is on screen: older pages already loaded stay
 * above it. Where the two no longer meet, more having been posted than one page holds, the reading
 * alone is kept and older posts are asked for again, so the feed never skips a post unseen.
 *
 * @param shown What is on screen.
 * @param read The same bot's newest page, just read.
 *
 * @returns What to show.
 */
export function withNewest(shown: BotDetail, read: BotDetail): BotDetail {
    const firstId = read.posts[0]?.message.id;
    const hasAll = typeof read.nextCursor !== "number";
    if (firstId === undefined || hasAll || !shown.posts.some(post => post.message.id === firstId)) {
        return read;
    }

    const older = shown.posts.slice(0, shown.posts.findIndex(post => post.message.id === firstId));
    return older.length > 0 ? { ...read, posts: [...older, ...read.posts], nextCursor: shown.nextCursor } : read;
}

/**
 * Puts a post made here among the ones shown: at its place, or in the place of the copy a reading
 * brought before the answer that made it.
 *
 * @param shown The posts shown, oldest first.
 * @param made The post.
 *
 * @returns The posts to show.
 */
export function withPost(shown: BotPost[], made: BotPost): BotPost[] {
    return [...shown.filter(post => post.message.id !== made.message.id), made].sort((one, other) => one.message.id - other.message.id);
}
