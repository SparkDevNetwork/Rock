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
import { HtmlFieldType } from "../../Framework/FieldTypes/htmlField.partial";

const unsafeHtml = "<b>marker</b><img src=\"x\" onerror=\"alert(1)\"><script>alert(2)</script>";

describe("HtmlFieldType Suite", () => {
    it("Keeps formatting and removes scripts from the HTML value", () => {
        const html = new HtmlFieldType().getHtmlValue(unsafeHtml, {});

        assert.ok(html.includes("<b>marker</b>"), html);
        assert.ok(!html.includes("onerror"), html);
        assert.ok(!html.includes("<script"), html);
    });

    it("Keeps headings, tables, links and images in the HTML value", () => {
        const value = "<h3>Title</h3><table><tbody><tr><td>Cell</td></tr></tbody></table><a href=\"https://example.org/\">Link</a><img src=\"https://example.org/a.png\">";
        const html = new HtmlFieldType().getHtmlValue(value, {});

        assert.ok(html.includes("<h3>Title</h3>"), html);
        assert.ok(html.includes("<td>Cell</td>"), html);
        assert.ok(html.includes("href=\"https://example.org/\""), html);
        assert.ok(html.includes("src=\"https://example.org/a.png\""), html);
    });

    it("Removes data attributes from the HTML and condensed values", () => {
        const value = "<a href=\"#\" data-toggle=\"modal\" data-target=\"<img src=x onerror=alert(1)>\">Link</a>";
        const fieldType = new HtmlFieldType();

        for (const html of [fieldType.getHtmlValue(value, {}), fieldType.getCondensedHtmlValue(value, {}), fieldType.getCondensedHtmlValue("", { condensedHtml: value })]) {
            assert.ok(html.includes("Link"), html);
            assert.ok(!html.includes("data-"), html);
        }
    });

    it("Keeps the text of elements outside the allowlist", () => {
        const html = new HtmlFieldType().getHtmlValue("<font color=\"red\">Closes Friday</font>", {});

        assert.ok(html.includes("Closes Friday"), html);
        assert.ok(!html.includes("<font"), html);
    });

    it("Removes scripts from the condensed value and the condensed HTML setting", () => {
        const fieldType = new HtmlFieldType();
        const fromValue = fieldType.getCondensedHtmlValue(unsafeHtml, {});
        const fromSetting = fieldType.getCondensedHtmlValue("plain", { condensedHtml: unsafeHtml });

        for (const html of [fromValue, fromSetting]) {
            assert.ok(html.includes("<b>marker</b>"), html);
            assert.ok(!html.includes("onerror"), html);
            assert.ok(!html.includes("<script"), html);
        }
    });

    it("Escapes the value when escaped output is asked for", () => {
        const fieldType = new HtmlFieldType();

        assert.strictEqual(fieldType.getHtmlValue("<b>x</b>", {}, true), "&lt;b&gt;x&lt;/b&gt;");
        assert.strictEqual(fieldType.getCondensedHtmlValue("<b>x</b>", {}, true), "&lt;b&gt;x&lt;/b&gt;");
    });

    it("Returns an empty string for an empty value", () => {
        assert.strictEqual(new HtmlFieldType().getHtmlValue("", {}), "");
    });
});
