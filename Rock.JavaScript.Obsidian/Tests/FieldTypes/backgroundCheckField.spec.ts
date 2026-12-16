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
import assert = require("assert");
import { BackgroundCheckFieldType } from "../../Framework/FieldTypes/backgroundCheckField.partial";

const configurationValues = {
    filePath: "/GetBackgroundCheck.ashx",
    originalProviderEntityTypeGuid: "8d9de88a-c649-47b2-ba5c-92a24f60ae61"
};

describe("BackgroundCheckFieldType Suite", () => {
    it("Links to the report with its record key", () => {
        const html = new BackgroundCheckFieldType().getHtmlValue(JSON.stringify({ recordKey: "abc123" }), configurationValues);

        assert.strictEqual(html, "<a href='/GetBackgroundCheck.ashx?EntityTypeGuid=8d9de88a-c649-47b2-ba5c-92a24f60ae61&RecordKey=abc123' title='' class='btn btn-xs btn-default'>View</a>");
    });

    it("Keeps markup in the record key inside the link", () => {
        const html = new BackgroundCheckFieldType().getHtmlValue(JSON.stringify({ recordKey: "abc'><b>marker</b>" }), configurationValues);

        assert.ok(!html.includes("<b>"), html);
        assert.ok(!html.includes("abc'"), html);
        assert.ok(html.includes("RecordKey=abc&#39;%3E%3Cb%3Emarker%3C%2Fb%3E'"), html);
    });

    it("Keeps markup in the file guid inside the link", () => {
        const html = new BackgroundCheckFieldType().getHtmlValue(JSON.stringify({ isFileBased: true, binaryFileGuid: "x'><b>marker</b>", fileName: "report.pdf" }), configurationValues);

        assert.ok(!html.includes("<b>"), html);
        assert.ok(html.includes("title='report.pdf'"), html);
    });

    it("Returns an empty string for an empty value", () => {
        assert.strictEqual(new BackgroundCheckFieldType().getHtmlValue("", configurationValues), "");
    });
});
