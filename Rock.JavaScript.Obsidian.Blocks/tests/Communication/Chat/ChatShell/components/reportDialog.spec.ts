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
// The report's question, drawn over the frame in the shared dialog: "Report this message?" or
// "Report Jim Simmons?", the line that the moderators see it and the person is not told who, five
// reasons as one radiogroup, an optional note in the shared text box, and "Also block Jim",
// unticked. Report waits for a reason, and stays busy while the report is out; a refusal shows in
// the line under the choices.
//
// The component these tests are written to, reportDialog.partial.obs:
//
//   props: subject: ReportSubject | null (null draws nothing), reasons (the platform's, each in
//          its words), noteLimit (the platform's), reason, note, isAlsoBlocking, canAlsoBlock,
//          isSending, error: string | null, returnFocus
//   emits: close, confirm, update:reason, update:note, update:isAlsoBlocking
//   marks: the dialog's own (dialog, dialog-cancel), report-reasons, report-reason, report-radio,
//          report-note, switch-also_block, report-error, report-confirm
/* eslint-disable @typescript-eslint/naming-convention */
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import ReportDialog from "../../../../../src/Communication/Chat/ChatShell/components/reportDialog.partial.obs";
import { ReportSubject } from "../../../../../src/Communication/Chat/ChatShell/composables/useReports.partial";
import { providedSession } from "../sessionShapes";

const channel = "c0000001-0000-4000-8000-000000000000";
const jim = { person_alias_guid: "a0000005-0000-4000-8000-000000000000", nick_name: "Jim", last_name: "Simmons", avatar_url: null };

const aboutMessage: ReportSubject = { kind: "message", channelId: channel, messageId: 42, person: jim };
const aboutPerson: ReportSubject = { kind: "person", channelId: channel, person: jim };

/** The reasons as the reports hand them over: the platform's list, each in its words. */
const reasons = [
    { value: "harassment", label: "Harassment or bullying" },
    { value: "inappropriate", label: "Inappropriate content" },
    { value: "spam", label: "Spam" },
    { value: "at_risk", label: "Someone may be at risk" },
    { value: "other", label: "Something else" }
];

let wrapper: VueWrapper | null = null;

function draw(props: Record<string, unknown> = {}): VueWrapper {
    wrapper = mount(ReportDialog, {
        props: { subject: aboutMessage, reasons, noteLimit: 1000, ...props },
        attachTo: document.body,
        global: { provide: providedSession({}) }
    });
    return wrapper;
}

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
});

const confirmButton = (w: VueWrapper): HTMLButtonElement => w.get("[data-testid='report-confirm']").element as HTMLButtonElement;

describe("the question", () => {
    test("for a message: its title, and the line that the moderators see it and Jim is not told who", () => {
        const w = draw();

        expect(w.get(".chat-dialog-title").text()).toBe("Report this message?");
        expect(w.get(".chat-dialog-body").text()).toBe("Your organization's chat moderators will see this. Jim won't be told who reported.");
    });

    test("for a person: their full name", () => {
        const w = draw({ subject: aboutPerson });

        expect(w.get(".chat-dialog-title").text()).toBe("Report Jim Simmons?");
    });

    test("for a message by someone whose name the reader is not shown, as a blocked sender's, no name", () => {
        const w = draw({ subject: { ...aboutMessage, person: { ...jim, nick_name: null, last_name: null } }, canAlsoBlock: false });

        expect(w.get(".chat-dialog-body").text()).toBe("Your organization's chat moderators will see this. They won't be told who reported.");
        expect(w.find("[data-testid='switch-also_block']").exists()).toBe(false);
    });

    test("with nothing to report, nothing is drawn", () => {
        const w = draw({ subject: null });

        expect(w.find("[data-testid='dialog']").exists()).toBe(false);
    });
});

describe("the choices", () => {
    test("five reasons as one radiogroup, none chosen, and choosing one asks for it", async () => {
        const w = draw();

        expect(w.get("[data-testid='report-reasons']").attributes("role")).toBe("radiogroup");
        const labels = w.findAll("[data-testid='report-reason']").map(row => row.text());
        expect(labels).toHaveLength(5);
        expect(labels).toContain("Someone may be at risk");
        expect(w.findAll("[data-testid='report-radio']").every(radio => !(radio.element as HTMLInputElement).checked)).toBe(true);

        await w.findAll("[data-testid='report-radio']")[1].trigger("change");

        expect(w.emitted("update:reason")).toEqual([["inappropriate"]]);
    });

    test("the chosen reason is marked", () => {
        const w = draw({ reason: "spam" });

        const chosen = w.findAll("[data-testid='report-reason']").filter(row => row.classes("is-on"));
        expect(chosen.map(row => row.text())).toEqual(["Spam"]);
    });

    test("the reasons drawn are the ones handed over, in their order", () => {
        const w = draw({ reasons: [reasons[2], reasons[0]] });

        expect(w.findAll("[data-testid='report-reason']").map(row => row.text())).toEqual(["Spam", "Harassment or bullying"]);
    });

    test("the note is held to the limit handed over", () => {
        const w = draw({ noteLimit: 20 });

        expect(w.get("[data-testid='report-note']").attributes("maxlength")).toBe("20");
    });

    test("the note is the shared text box, held to a thousand characters, and typing asks for it", async () => {
        const w = draw();
        const note = w.get("[data-testid='report-note']");

        expect(note.element.closest(".chat-fld")).not.toBeNull();
        expect(note.attributes("maxlength")).toBe("1000");
        await note.setValue("He keeps doing this.");

        expect(w.emitted("update:note")).toEqual([["He keeps doing this."]]);
    });

    test("Also block Jim stands unticked, and pressing it asks for it on", async () => {
        const w = draw();
        const row = w.get("[data-testid='switch-also_block']");

        expect(row.text()).toContain("Also block Jim");
        expect(row.get("[role='switch']").attributes("aria-checked")).toBe("false");
        await row.get("[role='switch']").trigger("click");

        expect(w.emitted("update:isAlsoBlocking")).toEqual([[true]]);
    });
});

describe("Report", () => {
    test("waits for a reason", async () => {
        const w = draw();

        expect(confirmButton(w).disabled).toBe(true);
        await w.get("[data-testid='report-confirm']").trigger("click");
        expect(w.emitted("confirm")).toBeUndefined();

        await w.setProps({ reason: "spam" });
        expect(confirmButton(w).disabled).toBe(false);
        await w.get("[data-testid='report-confirm']").trigger("click");
        expect(w.emitted("confirm")).toHaveLength(1);
    });

    test("is busy while the report is out, and a press then asks nothing", async () => {
        const w = draw({ reason: "spam", isSending: true });

        expect(confirmButton(w).getAttribute("aria-disabled")).toBe("true");
        await w.get("[data-testid='report-confirm']").trigger("click");

        expect(w.emitted("confirm")).toBeUndefined();
    });

    test("Cancel closes", async () => {
        const w = draw();

        await w.get("[data-testid='dialog-cancel']").trigger("click");

        expect(w.emitted("close")).toHaveLength(1);
    });

    test("a refusal shows in the line under the choices, said at once", async () => {
        const w = draw({ reason: "spam" });
        // the dialog has been open a moment before any answer can come back
        await nextTick();
        expect(w.find("[data-testid='report-error']").exists()).toBe(false);

        await w.setProps({ error: "You've sent a lot of reports. Try again later." });
        await nextTick();

        const line = w.get("[data-testid='report-error']");
        expect(line.text()).toBe("You've sent a lot of reports. Try again later.");
        // the token sheet's one refusal line, as Forward's and the editor's
        expect(line.classes()).toContain("chat-refusal");
        // said in the chat's one voice from inside the open dialog; the line itself is no live region
        expect(line.attributes("role")).toBeUndefined();
        expect(w.get("[data-testid='dialog'] [data-testid='announcer-assertive']").text()).toBe("You've sent a lot of reports. Try again later.");
    });
});
