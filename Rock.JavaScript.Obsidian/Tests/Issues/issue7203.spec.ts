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
import { CampusesFieldType } from "@Obsidian/FieldTypes/campusesField.partial";
import { ComparisonType } from "@Obsidian/Enums/Reporting/comparisonType";

describe("Issue 7203", () => {
    const fieldType = new CampusesFieldType();
    const campusA = "6A4F9F4E-0000-4000-8000-00000000000A";
    const campusB = "6A4F9F4E-0000-4000-8000-00000000000B";
    const campusC = "6A4F9F4E-0000-4000-8000-00000000000C";

    function matches(value: string, comparisonType: ComparisonType, filterValue: string): boolean {
        return fieldType.doesValueMatchFilter(value, { comparisonType, value: filterValue }, {});
    }

    it("matches Contains when the filter campus is the only selected campus", () => {
        expect(matches(campusA, ComparisonType.Contains, campusA)).toBe(true);
    });

    it("matches Contains when the filter campus is one of several selected campuses", () => {
        expect(matches(`${campusA},${campusB}`, ComparisonType.Contains, campusA)).toBe(true);
        expect(matches(`${campusA},${campusB}`, ComparisonType.Contains, campusB)).toBe(true);
    });

    it("does not match Contains when the filter campus is not selected", () => {
        expect(matches(`${campusA},${campusB}`, ComparisonType.Contains, campusC)).toBe(false);
    });

    it("compares campus values without regard to case", () => {
        expect(matches(`${campusA.toLowerCase()},${campusB}`, ComparisonType.Contains, campusA)).toBe(true);
    });

    it("handles Does Not Contain with several selected campuses", () => {
        expect(matches(`${campusA},${campusB}`, ComparisonType.DoesNotContain, campusA)).toBe(false);
        expect(matches(`${campusA},${campusB}`, ComparisonType.DoesNotContain, campusC)).toBe(true);
    });

    it("treats Equal To as Contains", () => {
        expect(matches(`${campusA},${campusB}`, ComparisonType.EqualTo, campusB)).toBe(true);
    });

    it("does not match Contains when no campus is selected", () => {
        expect(matches("", ComparisonType.Contains, campusA)).toBe(false);
    });
});
