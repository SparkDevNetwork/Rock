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
import { MemoFieldType } from "../../Framework/FieldTypes/memoField.partial";

const unsafeHtml = "<b>marker</b><img src=\"x\" onerror=\"alert(1)\"><script>alert(2)</script>";
const allowHtml = { allowhtml: "True" };

describe("MemoFieldType Suite", () => {
    it("Keeps formatting and removes scripts when HTML is allowed", () => {
        const fieldType = new MemoFieldType();

        for (const html of [fieldType.getHtmlValue(unsafeHtml, allowHtml), fieldType.getCondensedHtmlValue(unsafeHtml, allowHtml)]) {
            assert.ok(html.includes("<b>marker</b>"), html);
            assert.ok(!html.includes("onerror"), html);
            assert.ok(!html.includes("<script"), html);
        }
    });

    it("Keeps lists and links when HTML is allowed", () => {
        const html = new MemoFieldType().getHtmlValue("<ul><li>Item</li></ul><a href=\"https://example.org/\">Link</a>", allowHtml);

        assert.ok(html.includes("<li>Item</li>"), html);
        assert.ok(html.includes("href=\"https://example.org/\""), html);
    });

    it("Removes data attributes when HTML is allowed", () => {
        const value = "<a href=\"#\" data-toggle=\"modal\" data-target=\"<img src=x onerror=alert(1)>\">Link</a>";
        const fieldType = new MemoFieldType();

        for (const html of [fieldType.getHtmlValue(value, allowHtml), fieldType.getCondensedHtmlValue(value, allowHtml)]) {
            assert.ok(html.includes("Link"), html);
            assert.ok(!html.includes("data-"), html);
        }
    });

    it("Removes scripts that start past the condensed length when HTML is allowed", () => {
        const value = `${"a".repeat(90)}<img src="x" onerror="alert(1)">`;
        const html = new MemoFieldType().getCondensedHtmlValue(value, allowHtml);

        assert.ok(!html.includes("onerror"), html);
        assert.ok(!html.includes("<img"), html);
    });

    it("Escapes the value when HTML is not allowed", () => {
        const fieldType = new MemoFieldType();

        assert.strictEqual(fieldType.getHtmlValue("<b>x</b>", {}), "&lt;b&gt;x&lt;/b&gt;");
        assert.strictEqual(fieldType.getCondensedHtmlValue("<b>x</b>", { allowhtml: "False" }), "&lt;b&gt;x&lt;/b&gt;");
    });

    it("Returns an empty string for an empty value", () => {
        assert.strictEqual(new MemoFieldType().getHtmlValue("", allowHtml), "");
    });
});
