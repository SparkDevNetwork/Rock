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
// When a message goes later: the times offered, a time in words, and which times cannot be asked
// for. Every time here is a wall clock's in the caller's zone, the church's on the Chat Bots page and
// the device's in a conversation, so nothing here converts a zone or reads the browser's: days are
// counted by the calendar alone. Only the device's own clock, for a caller whose zone it is, is
// turned into a moment, at the end.

import { onScopeDispose, Ref, shallowRef, triggerRef, watchEffect } from "vue";

/** A time on a wall clock, to the minute, as a date and a time field hold it: "2026-12-16T09:00". */
export type WallTime = string;

/** What a screen gives the clock that schedules: its words, its zone's time now and the time chosen. */
export type SendLater = {
    /** What the clock is called and its menu headed, as "Send later" or "Post later". */
    label: string;

    /** The time chosen; null while the message goes at once. */
    at: WallTime | null;

    /** The time now in the caller's zone, read each time it is needed, so a page left open is never a day behind. */
    now: () => WallTime;

    /** Which zone the times are in, where it may not be the person's own; none is named otherwise. */
    zoneNote?: string;

    /** Why no time can be chosen now, as a file waiting to go; the clock is greyed and says so. */
    unavailable?: string | null;
};

export function unconfirmedMessage(reason?: string | null): string {
    return reason ? `Couldn't confirm this message. ${reason}` : "Couldn't confirm this message.";
}

/** The clock as the composer draws it, with the words around the time chosen: "Posts (the time) in Prayer Requests". */
export type ComposerLater = SendLater & {
    lead: string;
    tail?: string;
    inAddMenu?: boolean;
    retry?: { again(): void, stop(): void };
    error?: string | null;
};

/** How a time is put in words. */
export type LaterWordsOptions = {
    /** Names tomorrow's and today's date after the day, where there is room for a person to check it. */
    isDateNamed?: boolean;

    /** The reader's locale, or the browser's when not given. */
    locale?: string;
};

const dayMs = 86_400_000;

/**
 * A wall time's moment were its zone UTC, for counting days and naming them by the calendar: no
 * daylight saving change reaches it. Formatted in UTC too, it reads as the wall clock does.
 */
function calendarOf(at: WallTime): Date {
    return new Date(`${at}:00Z`);
}

/** The calendar day a wall time is in, as its midnight. */
function dayOf(at: WallTime): number {
    return calendarOf(`${at.slice(0, 10)}T00:00`).getTime();
}

/** A wall time from its moment were its zone UTC. */
function wallTimeOfCalendar(at: Date): WallTime {
    return at.toISOString().slice(0, 16);
}

/**
 * The two times the menu offers in one press.
 *
 * @param now The time now.
 *
 * @returns Tomorrow at 9:00, and 8:00 on the next Monday, a week on when today is one.
 */
export function quickTimes(now: WallTime): { tomorrow: WallTime, monday: WallTime } {
    const today = dayOf(now);
    const daysToMonday = (8 - new Date(today).getUTCDay()) % 7 || 7;
    const on = (days: number, time: string): WallTime => `${wallTimeOfCalendar(new Date(today + days * dayMs)).slice(0, 10)}T${time}`;

    return { tomorrow: on(1, "09:00"), monday: on(daysToMonday, "08:00") };
}

/**
 * A wall time's day, such as "Wed, Dec 16", with the year only when it is not this year.
 *
 * @param at The time.
 * @param now The time now.
 * @param options Whether its weekday is left out, and the reader's locale.
 *
 * @returns The day.
 */
export function laterDay(at: WallTime, now: WallTime, options: { isWeekdayHidden?: boolean, locale?: string } = {}): string {
    return calendarOf(at).toLocaleDateString(options.locale, {
        timeZone: "UTC",
        month: "short",
        day: "numeric",
        ...(options.isWeekdayHidden ? {} : { weekday: "short" }),
        ...(at.slice(0, 4) === now.slice(0, 4) ? {} : { year: "numeric" })
    });
}

/**
 * A wall time's time of day, such as "9:00 AM".
 *
 * @param at The time.
 * @param locale The reader's locale, or the browser's when not given.
 *
 * @returns The time of day.
 */
export function laterTime(at: WallTime, locale?: string): string {
    return calendarOf(at).toLocaleTimeString(locale, { timeZone: "UTC", hour: "numeric", minute: "2-digit" });
}

/**
 * When a message goes, as it reads inside a sentence: "tomorrow at 9:00 AM", "Fri, Dec 18 at 9:00
 * AM". The notice over the box, a queued row and the line that counts them all read it, so a time
 * never reads two ways.
 *
 * @param at The time.
 * @param now The time now.
 * @param options How much is said, and the reader's locale.
 *
 * @returns The words.
 */
export function laterWords(at: WallTime, now: WallTime, options: LaterWordsOptions = {}): string {
    const near = new Map([[-1, "yesterday"], [0, "today"], [1, "tomorrow"]]).get((dayOf(at) - dayOf(now)) / dayMs);
    const date = laterDay(at, now, options);
    const day = near && options.isDateNamed ? `${near}, ${date}` : near ?? date;

    return `${day} at ${laterTime(at, options.locale)}`;
}

/**
 * The same words at the start of a line: "Tomorrow at 9:00 AM".
 *
 * @param at The time.
 * @param now The time now.
 *
 * @returns The words.
 */
export function laterTitle(at: WallTime, now: WallTime): string {
    const words = laterWords(at, now);
    return `${words.charAt(0).toLocaleUpperCase()}${words.slice(1)}`;
}

/**
 * Why a time cannot be asked for. The server takes one a minute to a year ahead and has the last
 * word; this only keeps a person from pressing into a refusal. Two minutes, since a wall time says
 * nothing of the seconds already gone from this one.
 *
 * @param at The time, or what there is of it while a date or a time is empty.
 * @param now The time now.
 *
 * @returns The sentence, or null for a time that can be asked for.
 */
export function laterRefusal(at: WallTime, now: WallTime): string | null {
    if (!/^\d{4}-\d\d-\d\dT\d\d:\d\d$/.test(at)) {
        return "Pick a date and a time.";
    }

    if (calendarOf(at).getTime() < calendarOf(now).getTime() + 2 * 60_000) {
        return "Pick a time at least two minutes from now.";
    }

    const farthest = calendarOf(now);
    farthest.setUTCFullYear(farthest.getUTCFullYear() + 1);
    return calendarOf(at) > farthest ? "Pick a time within the next year." : null;
}

/**
 * A moment on the device's own clock, for a caller whose zone is the device's.
 *
 * @param at The moment.
 *
 * @returns Its wall time.
 */
export function wallTimeOf(at: Date): WallTime {
    return wallTimeOfCalendar(new Date(Date.UTC(at.getFullYear(), at.getMonth(), at.getDate(), at.getHours(), at.getMinutes())));
}

/**
 * The moment a wall time names on the device's own clock: the first of two where the clocks pass it
 * twice, and none where a daylight saving change skips it, which a browser would otherwise move an
 * hour unasked.
 *
 * @param at The wall time.
 *
 * @returns The moment, or null when the device's clock never shows it.
 */
export function deviceMomentOf(at: WallTime): Date | null {
    const moment = new Date(at);
    return !isNaN(moment.getTime()) && wallTimeOf(moment) === at ? moment : null;
}

/** Read fresh for actions. Wake cached labels at midnight and as the church clock changes. */
export function useLaterClock(refresh: () => void, church?: Ref<{ now: () => WallTime, nowMs: () => number }>): () => WallTime {
    const read = shallowRef(() => wallTimeOf(new Date()));
    let timer: number;

    function wait(): void {
        window.clearTimeout(timer);
        const now = new Date();
        // A church day can be short or long. Check the wall minute locally and ask Rock
        // for another reading only when the calendar day actually changes.
        const wall = church?.value.nowMs();
        const delay = wall !== undefined
            ? 60_000 - wall % 60_000
            : +new Date(now.getFullYear(), now.getMonth(), now.getDate() + 1) - +now;
        timer = window.setTimeout(() => {
            triggerRef(read);
            wait();
            if (church && wall !== undefined && Math.floor(church.value.nowMs() / dayMs) !== Math.floor(wall / dayMs)) {
                refresh();
            }
        }, delay);
    }

    function returned(): void {
        if (document.visibilityState === "visible") {
            triggerRef(read);
            wait();
            refresh();
        }
    }

    watchEffect(() => {
        if (church) {
            read.value = church.value.now;
        }
        wait();
    });
    document.addEventListener("visibilitychange", returned);
    onScopeDispose(() => {
        window.clearTimeout(timer);
        document.removeEventListener("visibilitychange", returned);
    });
    return () => read.value();
}
