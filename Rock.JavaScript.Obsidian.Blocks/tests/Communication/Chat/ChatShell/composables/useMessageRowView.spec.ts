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
// The facts a message row draws from, worked out from the row's props by the composable both
// looks share. The row's own spec covers the facts as drawn; this one covers what formatting adds
// to them: a body the server formatted as code or a block is never drawn as jumbo emoji.
import { mount } from "@vue/test-utils";
import { defineComponent } from "vue";
import { MessageRowViewSource, useMessageRowView } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageRowView.partial";
import { DisplayPiece } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { me, pageRow } from "../messageShapes";
import { providedSession } from "../sessionShapes";

/** Whether a stored message with this body and these pieces draws as jumbo emoji. */
function isJumbo(body: string, pieces: DisplayPiece[] | null): boolean {
    let facts: ReturnType<typeof useMessageRowView> | null = null;
    const source: MessageRowViewSource = {
        message: pageRow({ id: 1, sender: me, body }, { pieces }),
        pending: null,
        isOwn: true,
        isChannel: true,
        position: "single",
        isJustSent: false,
        isSendingSlow: false,
        senderNames: new Map(),
        isInThread: false,
        isPreviewing: false
    };
    const host = defineComponent({
        setup() {
            facts = useMessageRowView(source);
            return () => null;
        }
    });
    mount(host, { global: { provide: providedSession({ me: { personAliasGuid: me } }) } }).unmount();

    return facts!.isJumbo.value;
}

describe("a row's jumbo emoji", () => {
    test("emoji alone, unformatted, are jumbo", () => {
        expect(isJumbo("🎉🎉", null)).toBe(true);
    });

    test("emoji in a code block are code, never jumbo", () => {
        expect(isJumbo("```\n🎉🎉\n```", [{ type: "code_block", text: "🎉🎉" }])).toBe(false);
    });

    test("emoji marked as inline code are code, never jumbo", () => {
        expect(isJumbo("`🎉`", [{ type: "text", text: "🎉", marks: ["code"] }])).toBe(false);
    });

    test("emoji on a quoted or listed line are a block, never jumbo", () => {
        expect(isJumbo("> 🎉", [{ type: "line", text: "", line: "quote" }, { type: "text", text: "🎉" }])).toBe(false);
        expect(isJumbo("- 🎉", [{ type: "line", text: "", line: "bullet" }, { type: "text", text: "🎉" }])).toBe(false);
    });

    test("emoji in bold are still emoji, and jumbo", () => {
        expect(isJumbo("*🎉*", [{ type: "text", text: "🎉", marks: ["bold"] }])).toBe(true);
    });
});
