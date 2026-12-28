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

import { Coordinate } from "@Obsidian/Types/Controls/geo";
import { coordinatesToWellKnown, isClockwisePolygon } from "@Obsidian/Utility/geo";

// The C# version of these tests is GeoPickerTests in the Rock.Tests project.

type Fence = {
    place: string;
    south: number;
    west: number;
    north: number;
    east: number;
    expected: string;
};

const fences: Fence[] = [
    { place: "Phoenix", south: 33.5, west: -112.3, north: 33.8, east: -112.1, expected: "POLYGON((-112.3 33.5, -112.1 33.5, -112.1 33.8, -112.3 33.8, -112.3 33.5))" },
    { place: "Berlin", south: 52.4, west: 13.2, north: 52.6, east: 13.6, expected: "POLYGON((13.2 52.4, 13.6 52.4, 13.6 52.6, 13.2 52.6, 13.2 52.4))" },
    { place: "Sydney", south: -33.9, west: 151.1, north: -33.7, east: 151.3, expected: "POLYGON((151.1 -33.9, 151.3 -33.9, 151.3 -33.7, 151.1 -33.7, 151.1 -33.9))" },
    { place: "Sao Paulo", south: -23.7, west: -46.8, north: -23.5, east: -46.5, expected: "POLYGON((-46.8 -23.7, -46.5 -23.7, -46.5 -23.5, -46.8 -23.5, -46.8 -23.7))" },
    { place: "London, across the prime meridian", south: 51.4, west: -0.2, north: 51.6, east: 0.1, expected: "POLYGON((-0.2 51.4, 0.1 51.4, 0.1 51.6, -0.2 51.6, -0.2 51.4))" },
    { place: "Kenya, across the equator", south: -0.2, west: 36.7, north: 0.1, east: 36.9, expected: "POLYGON((36.7 -0.2, 36.9 -0.2, 36.9 0.1, 36.7 0.1, 36.7 -0.2))" },
    { place: "Fiji, across the 180 degree line", south: -17.2, west: 179.8, north: -16.7, east: -179.9, expected: "POLYGON((179.8 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2))" }
];

function drawCounterClockwise({ south, west, north, east }: Fence): Coordinate[] {
    return [[south, west], [south, east], [north, east], [north, west], [south, west]];
}

function drawClockwise({ south, west, north, east }: Fence): Coordinate[] {
    return [[south, west], [north, west], [north, east], [south, east], [south, west]];
}

describe("isClockwisePolygon", () => {
    test.each(fences)("Clockwise fence in $place is clockwise", fence => {
        expect(isClockwisePolygon(drawClockwise(fence))).toBe(true);
    });

    test.each(fences)("Counter-clockwise fence in $place is not clockwise", fence => {
        expect(isClockwisePolygon(drawCounterClockwise(fence))).toBe(false);
    });
});

describe("coordinatesToWellKnown", () => {
    test.each(fences)("Clockwise fence in $place is reversed", fence => {
        expect(coordinatesToWellKnown(drawClockwise(fence), "Polygon")).toBe(fence.expected);
    });

    test.each(fences)("Counter-clockwise fence in $place is kept", fence => {
        expect(coordinatesToWellKnown(drawCounterClockwise(fence), "Polygon")).toBe(fence.expected);
    });
});
