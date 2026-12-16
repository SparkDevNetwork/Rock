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
// The times a message can be scheduled for, as a person reads and picks them. A time here is a wall
// clock's, "2026-12-16T09:00", in the caller's zone: the church's on the Chat Bots page, the device's
// in a conversation. Nothing here knows which, so the words come out the same in any zone the tests
// run in.
import { deviceMomentOf, laterRefusal, laterWords, quickTimes, wallTimeOf } from "../../../../src/Communication/Chat/ChatShell/sendLater.partial";

/** The words with the narrow space newer browsers put before AM read as a plain one. */
function words(at: string, now: string, options: { isDateNamed?: boolean } = {}): string {
    return laterWords(at, now, { ...options, locale: "en-US" }).replace(/ /g, " ");
}

describe("the menu's two times", () => {
    test("are tomorrow at 9:00 and the next Monday at 8:00", () => {
        expect(quickTimes("2026-12-15T16:40")).toEqual({ tomorrow: "2026-12-16T09:00", monday: "2026-12-21T08:00" });
    });

    test("name a Monday still to come, on a Monday the next one", () => {
        expect(quickTimes("2026-12-14T07:00").monday).toBe("2026-12-21T08:00");
        expect(quickTimes("2026-12-20T23:59")).toEqual({ tomorrow: "2026-12-21T09:00", monday: "2026-12-21T08:00" });
    });

    test("cross a month and a year by the calendar", () => {
        expect(quickTimes("2026-12-31T12:00")).toEqual({ tomorrow: "2027-01-01T09:00", monday: "2027-01-04T08:00" });
    });
});

describe("a time in words", () => {
    const now = "2026-12-15T16:40";

    test("is today or tomorrow by its day, and any other by its date", () => {
        expect(words("2026-12-15T18:05", now)).toBe("today at 6:05 PM");
        expect(words("2026-12-16T09:00", now)).toBe("tomorrow at 9:00 AM");
        expect(words("2026-12-18T09:00", now)).toBe("Fri, Dec 18 at 9:00 AM");
    });

    test("names tomorrow's date too where asked, so a person sure of the day sees it", () => {
        expect(words("2026-12-16T09:00", now, { isDateNamed: true })).toBe("tomorrow, Wed, Dec 16 at 9:00 AM");
        expect(words("2026-12-18T09:00", now, { isDateNamed: true })).toBe("Fri, Dec 18 at 9:00 AM");
    });

    test("names the year only when it is another", () => {
        expect(words("2027-01-04T08:00", now)).toBe("Mon, Jan 4, 2027 at 8:00 AM");
    });

    test("names a day gone by, as a message that did not go keeps its time", () => {
        expect(words("2026-12-14T09:00", now)).toBe("yesterday at 9:00 AM");
        expect(words("2026-12-11T09:00", now)).toBe("Fri, Dec 11 at 9:00 AM");
    });

    test("counts days by the calendar, a minute either side of midnight", () => {
        expect(words("2026-12-16T00:01", "2026-12-15T23:59")).toBe("tomorrow at 12:01 AM");
    });
});

describe("a time that cannot be asked for", () => {
    const now = "2026-12-15T16:40";

    test("is one gone by, or too near for the server to take", () => {
        expect(laterRefusal("2026-12-15T16:00", now)).toBe("Pick a time at least two minutes from now.");
        expect(laterRefusal("2026-12-15T16:41", now)).toBe("Pick a time at least two minutes from now.");
        expect(laterRefusal("2026-12-15T16:42", now)).toBeNull();
    });

    test("is one over a year away", () => {
        expect(laterRefusal("2027-12-15T16:40", now)).toBeNull();
        expect(laterRefusal("2027-12-15T16:41", now)).toBe("Pick a time within the next year.");
    });

    test("is one not filled in", () => {
        expect(laterRefusal("T09:00", now)).toBe("Pick a date and a time.");
        expect(laterRefusal("2026-12-16T", now)).toBe("Pick a date and a time.");
    });
});

describe("the device's own clock", () => {
    test("gives a moment's wall time and the moment back", () => {
        const at = new Date(2026, 11, 16, 9, 5);

        expect(wallTimeOf(at)).toBe("2026-12-16T09:05");
        expect(deviceMomentOf("2026-12-16T09:05")?.getTime()).toBe(at.getTime());
    });
});
