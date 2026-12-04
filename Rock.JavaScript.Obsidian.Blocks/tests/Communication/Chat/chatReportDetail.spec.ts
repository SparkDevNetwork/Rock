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
// A report's case page draws what members wrote: a reporter's note and the messages a snapshot
// keeps. Both are anyone's input, so they are shown as text, exactly as written: markup is never
// drawn and a Lava tag is never run.
/* eslint-disable @typescript-eslint/naming-convention */
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, h } from "vue";

const mockConfig: Record<string, unknown> = { caseId: 123, canAct: true, listUrl: null, errorMessage: null };
const mockInvoke = jest.fn();

jest.mock("@Obsidian/Utility/block", () => ({
    useConfigurationValues: () => mockConfig,
    useInvokeBlockAction: () => mockInvoke
}));

import ChatReportDetail from "../../../src/Communication/Chat/chatReportDetail.obs";

/** Draws its default slot and nothing of its own, for Rock's page controls. */
const slotOnly = defineComponent({
    setup(_, { slots }) {
        return () => h("div", slots.default?.());
    }
});

const untrusted = "<img src=x onerror=\"alert(1)\"><b>bold</b> {{ 'Lava' | Upcase }} {% execute %}x{% endexecute %}";

function caseBag(): Record<string, unknown> {
    return {
        id: 123,
        subject: { nickName: "Ted", lastName: "Decker" },
        room: "Small Group Leaders",
        status: "Open",
        source: "Report",
        openedAt: "2026-12-04T15:00:00Z",
        isMessage: true,
        isChannel: true,
        isOpen: true,
        isRemoved: false,
        snapshot: [],
        events: [],
        reports: [{
            reporter: { nickName: "Cindy", lastName: "Decker" },
            reason: "Spam",
            note: untrusted,
            createdAt: "2026-12-04T15:00:00Z",
            snapshot: [{ id: 9, senderName: "Ted Decker", createdAt: "2026-12-04T14:59:00Z", text: untrusted, isSubject: true, piecesJson: null, blocksJson: null, attachmentsJson: null }]
        }]
    };
}

let wrapper: VueWrapper | null = null;

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    mockInvoke.mockReset();
});

async function draw(): Promise<VueWrapper> {
    mockInvoke.mockResolvedValue({ isSuccess: true, data: caseBag() });
    wrapper = mount(ChatReportDetail, {
        global: { stubs: { Panel: slotOnly, NotificationBox: slotOnly, LoadingIndicator: slotOnly, RockButton: slotOnly } }
    });
    await flushPromises();
    return wrapper;
}

describe("what members wrote, on the case page", () => {
    test("a note with markup and Lava tags shows exactly as written", async () => {
        const w = await draw();

        const note = w.get(".chat-report-note");
        expect(note.text()).toBe(untrusted);
        expect(note.find("img").exists()).toBe(false);
        expect(note.find("b").exists()).toBe(false);
    });

    test("a snapshot's message with markup and Lava tags shows exactly as written", async () => {
        const w = await draw();

        const message = w.get(".chat-report-message.is-subject");
        expect(message.text()).toContain(untrusted);
        expect(message.find("img").exists()).toBe(false);
        expect(message.find(".chat-report-message b").exists()).toBe(false);
    });
});
