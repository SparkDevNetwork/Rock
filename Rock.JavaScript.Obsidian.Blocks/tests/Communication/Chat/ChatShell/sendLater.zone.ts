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
// Scheduling across a daylight saving change, in the zone the zone run pins (Denver): days are
// counted by the calendar whatever their length, and a time the clocks skip is no time at all.
import { deviceMomentOf, laterWords, quickTimes } from "../../../../src/Communication/Chat/ChatShell/sendLater.partial";

describe("scheduling across a daylight saving change", () => {
    test("tomorrow stays tomorrow over a day of 23 hours and of 25", () => {
        expect(quickTimes("2026-03-07T23:30").tomorrow).toBe("2026-03-08T09:00");
        expect(laterWords("2026-03-08T09:00", "2026-03-07T23:30", { locale: "en-US" })).toContain("tomorrow at 9:00");
        expect(laterWords("2026-11-01T23:30", "2026-10-31T00:10", { locale: "en-US" })).toContain("tomorrow at 11:30");
    });

    test("a time the clocks skip names no moment, so it is never moved an hour unasked", () => {
        expect(deviceMomentOf("2026-03-08T02:30")).toBeNull();
        expect(deviceMomentOf("2026-03-08T03:00")?.toISOString()).toBe("2026-03-08T09:00:00.000Z");
    });

    test("a time the clocks pass twice is the first of the two", () => {
        expect(deviceMomentOf("2026-11-01T01:30")?.toISOString()).toBe("2026-11-01T07:30:00.000Z");
    });
});
