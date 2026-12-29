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
import { MediaElementFieldType } from "../../Framework/FieldTypes/mediaElementField.partial";

describe("MediaElementFieldType Suite", () => {
    it("Shows the thumbnail with the name as alt text", () => {
        const html = new MediaElementFieldType().getHtmlValue("Clip", { thumbnailUrl: "https://example.org/a.png" });

        assert.strictEqual(html, "<img src='https://example.org/a.png' alt='Clip' class='img-responsive grid-img' />");
    });

    it("Keeps the name and thumbnail link inside their attributes", () => {
        const html = new MediaElementFieldType().getHtmlValue("Clip'><b>name</b>", { thumbnailUrl: "https://example.org/a.png'><b>thumb</b>" });

        assert.ok(!html.includes("<b>"), html);
        assert.ok(html.includes("alt='Clip&#39;&gt;&lt;b&gt;name&lt;/b&gt;'"), html);
    });

    it("Gives an empty src for an unsafe thumbnail scheme", () => {
        const html = new MediaElementFieldType().getHtmlValue("Clip", { thumbnailUrl: "javascript:alert(1)" });

        assert.ok(html.startsWith("<img src='' "), html);
    });

    it("Gives an empty src when there is no thumbnail", () => {
        const html = new MediaElementFieldType().getHtmlValue("Clip", {});

        assert.ok(html.startsWith("<img src='' "), html);
    });

    it("Escapes the markup when escaped output is asked for", () => {
        const html = new MediaElementFieldType().getHtmlValue("Clip", { thumbnailUrl: "https://example.org/a.png" }, true);

        assert.ok(html.startsWith("&lt;img"), html);
    });

    it("Returns an empty string for an empty value", () => {
        assert.strictEqual(new MediaElementFieldType().getHtmlValue("", {}), "");
    });
});
