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
// A message waiting for its minute: whose it is, when it goes, its words and, for one that did not
// go, why. It is no message yet, so nothing of a message's own (reactions, a thread, its sender's
// card) is here; the screen says where it goes and who scheduled it, in the row's foot.
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import ScheduledPanel from "../../../../../src/Communication/Chat/ChatShell/components/scheduledPanel.partial.obs";
import { createScheduled } from "../../../../../src/Communication/Chat/ChatShell/composables/useScheduled.partial";
import QueuedRow from "../../../../../src/Communication/Chat/ChatShell/components/queuedRow.partial.obs";
import { EditTexts, editTextsKey } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { providedSession } from "../sessionShapes";
import { typeOver } from "../../messageBox";

const queued = { id: 7, body: "Doors at 6", pieces: null, at: "2026-12-16T09:00", reason: null as string | null };
const failed = { ...queued, at: "2026-12-15T09:00", reason: "It was over an hour late." };

let wrapper: VueWrapper | null = null;

type DrawOptions = { isPhone?: boolean, slots?: Record<string, string>, editTexts?: EditTexts };

function draw(props: Record<string, unknown> = {}, { isPhone = false, slots = {}, editTexts }: DrawOptions = {}): VueWrapper {
    wrapper = mount(QueuedRow, {
        props: {
            queued,
            face: { name: "Chip", photoUrl: null },
            later: { label: "Post later", at: null, now: () => "2026-12-15T16:40" },
            failedLead: "Didn't post.",
            cancelLabel: "Cancel post",
            ...props
        },
        slots: { foot: "<span data-testid='spec-foot'>Prayer Requests</span>", ...slots },
        global: { provide: { ...providedSession({ isPhone }), ...(editTexts ? { [editTextsKey as symbol]: editTexts } : {}) } },
        attachTo: document.body
    });
    return wrapper;
}

function words(w: VueWrapper, testId: string): string {
    return w.get(`[data-testid='${testId}']`).text().replace(/\u202f/g, " ").replace(/\s+/g, " ");
}

async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
        await nextTick();
    }
}

async function rewrite(w: VueWrapper, text: string): Promise<void> {
    typeOver(w.get("[data-testid='edit-input']").element, text);
    await nextTick();
}

/** Presses the editor's time and one of the menu's. */
async function pickTime(w: VueWrapper, key: string): Promise<void> {
    (w.get("[data-testid='edit-time']").element as HTMLElement).click();
    await settle();
    document.querySelector<HTMLElement>(`[role='menu'] [data-key='${key}']`)!.click();
    await settle();
}

beforeAll(() => {
    // jsdom has no ResizeObserver, and floating placement keeps its menu beside the anchor with one.
    if (typeof window.ResizeObserver === "undefined") {
        window.ResizeObserver = class {
            observe(): void { /* jsdom lays nothing out, so there is nothing to watch. */ }
            unobserve(): void { /* As above. */ }
            disconnect(): void { /* As above. */ }
        } as unknown as typeof ResizeObserver;
    }
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

describe("a queued row", () => {
    test("says whose it is, when it goes and its words, with the screen's line under them", () => {
        const w = draw({ isBot: true });

        expect(words(w, "queued-name")).toBe("Chip");
        expect(w.find("[data-testid='bot-pill']").exists()).toBe(true);
        expect(words(w, "queued-time")).toBe("Tomorrow at 9:00 AM");
        expect(words(w, "queued-words")).toBe("Doors at 6");
        expect(w.find("[data-testid='spec-foot']").exists()).toBe(true);
        expect(w.get("[data-testid='queued-row']").attributes("aria-label")?.replace(/\u202f/g, " ")).toBe("Chip, tomorrow at 9:00 AM");
    });

    test("names no bot for a person's own", () => {
        expect(draw().find("[data-testid='bot-pill']").exists()).toBe(false);
    });

    test("offers Edit and Cancel as tools, the second in the screen's words", async () => {
        const w = draw();
        const tools = w.get("[data-testid='queued-tools']").findAll("button");

        expect(tools.map(one => one.attributes("aria-label"))).toEqual(["Edit", "Cancel post"]);
        await tools[0].trigger("click");
        await tools[1].trigger("click");
        expect(w.emitted("edit")).toHaveLength(1);
        expect(w.emitted("cancel")).toHaveLength(1);
        expect(w.find("[data-testid='queued-failed']").exists()).toBe(false);
    });

    test("draws no tools where the reader may do nothing", () => {
        expect(draw({ isReadOnly: true }).find("[data-testid='queued-tools']").exists()).toBe(false);
    });

    test("offers Cancel alone to a reader who may take it back and not change it", () => {
        const waiting = draw({ isCancelOnly: true });
        expect(waiting.get("[data-testid='queued-tools']").findAll("button").map(one => one.attributes("aria-label"))).toEqual(["Cancel post"]);
        waiting.unmount();

        const notGone = draw({ queued: failed, isCancelOnly: true });
        expect(notGone.find("[data-testid='queued-edit']").exists()).toBe(false);
        expect(words(notGone, "queued-cancel")).toBe("Cancel post");
    });

    test("draws no hover tools on a phone, whose screen opens them by a press", () => {
        expect(draw({}, { isPhone: true }).find("[data-testid='queued-tools']").exists()).toBe(false);
    });
});

describe("a queued row that did not go", () => {
    test("says so and why, with Edit and Cancel in view rather than on hover", async () => {
        const w = draw({ queued: failed });

        expect(words(w, "queued-time")).toBe("Today at 9:00 AM");
        expect(words(w, "queued-reason")).toBe("Didn't post. It was over an hour late.");
        expect(w.find("[data-testid='queued-tools']").exists()).toBe(false);
        await w.get("[data-testid='queued-edit']").trigger("click");
        await w.get("[data-testid='queued-cancel']").trigger("click");
        expect(w.emitted("edit")).toHaveLength(1);
        expect(w.emitted("cancel")).toHaveLength(1);
    });

    test("puts the screen's own way out where Edit cannot help", () => {
        const w = draw({ queued: failed }, { slots: { fix: "<button data-testid='spec-copy'>Copy text</button>" } });

        expect(w.find("[data-testid='spec-copy']").exists()).toBe(true);
        expect(w.find("[data-testid='queued-edit']").exists()).toBe(false);
        expect(words(w, "queued-cancel")).toBe("Cancel post");
    });

    test("says why to a reader who may do nothing, and offers nothing", () => {
        const w = draw({ queued: failed, isReadOnly: true });

        expect(words(w, "queued-reason")).toBe("Didn't post. It was over an hour late.");
        expect(w.find("[data-testid='queued-edit']").exists()).toBe(false);
        expect(w.find("[data-testid='queued-cancel']").exists()).toBe(false);
    });
});

describe("editing a queued row", () => {
    test("opens the words and the time in place, with the screen's line still under them", () => {
        const w = draw({ isEditing: true });

        expect(w.find("[data-testid='message-editor']").exists()).toBe(true);
        expect(words(w, "edit-time")).toBe("Tomorrow at 9:00 AM");
        expect(w.find("[data-testid='queued-tools']").exists()).toBe(false);
        expect(w.find("[data-testid='queued-words']").exists()).toBe(false);
        expect(w.find("[data-testid='spec-foot']").exists()).toBe(true);
    });

    test("saves new words at the time it had", async () => {
        const w = draw({ isEditing: true });
        await rewrite(w, "Doors at 7");
        await w.get("[data-testid='edit-save']").trigger("click");

        expect(w.emitted("saveEdit")).toEqual([["Doors at 7", undefined]]);
    });

    test("saves a new time with the words unchanged", async () => {
        const w = draw({ isEditing: true });
        await pickTime(w, "monday");

        expect(words(w, "edit-time")).toBe("Mon, Dec 21 at 8:00 AM");
        await w.get("[data-testid='edit-save']").trigger("click");
        expect(w.emitted("saveEdit")).toEqual([["Doors at 6", "2026-12-21T08:00"]]);
    });

    test("changes its time whatever waits in the box, which is another message's", async () => {
        const later = { label: "Send later", at: null, now: () => "2026-12-15T16:40", unavailable: "Only words can be scheduled." };
        const w = draw({ isEditing: true, later });
        await pickTime(w, "monday");

        expect(words(w, "edit-time")).toBe("Mon, Dec 21 at 8:00 AM");
    });

    test("only closes when neither changed", async () => {
        const w = draw({ isEditing: true });
        await w.get("[data-testid='edit-save']").trigger("click");

        expect(w.emitted("saveEdit")).toBeUndefined();
        expect(w.emitted("cancelEdit")).toHaveLength(1);
    });

    test("asks for a new time when the one it had has gone by, rather than sending one sure to be refused", async () => {
        const w = draw({ isEditing: true, queued: failed });
        await rewrite(w, "Doors at 7");
        await w.get("[data-testid='edit-save']").trigger("click");

        expect(w.emitted("saveEdit")).toBeUndefined();
        expect(words(w, "edit-error")).toBe("Pick a time at least two minutes from now.");

        await pickTime(w, "tomorrow");
        expect(w.find("[data-testid='edit-error']").exists()).toBe(false);
        await w.get("[data-testid='edit-save']").trigger("click");
        expect(w.emitted("saveEdit")).toEqual([["Doors at 7", "2026-12-16T09:00"]]);
    });

    // The server takes a waiting message's own time back up to its minute, so its words can still change.
    test("saves new words of one about to go, at its own time", async () => {
        const later = { label: "Post later", at: null, now: () => "2026-12-16T08:59" };
        const w = draw({ isEditing: true, later });
        await rewrite(w, "Doors at 7");
        await w.get("[data-testid='edit-save']").trigger("click");
        expect(w.emitted("saveEdit")).toEqual([["Doors at 7", undefined]]);
    });

    test("asks for a new time of one that did not go while it was open", async () => {
        let time = "2026-12-16T08:59";
        const w = draw({ isEditing: true, later: { label: "Post later", at: null, now: () => time } });
        await rewrite(w, "Doors at 7");
        time = "2026-12-16T09:00";
        await w.setProps({ queued: { ...queued, reason: "Chip was turned off." } });
        await w.get("[data-testid='edit-save']").trigger("click");

        expect(w.emitted("saveEdit")).toBeUndefined();
        expect(words(w, "edit-error")).toBe("Pick a time at least two minutes from now.");
    });

    test("locks the words, time and cancellation until the editor has an answer", async () => {
        const w = draw({ isEditing: true, isEditSaving: true });
        expect(w.get("[data-testid='edit-input']").attributes("contenteditable")).toBe("false");
        expect(w.get("[data-testid='edit-time']").attributes("disabled")).toBeDefined();
        expect(w.get("[data-testid='edit-cancel']").attributes("disabled")).toBeDefined();
        await w.setProps({ isEditSaving: false });
        expect(w.get("[data-testid='edit-input']").attributes("contenteditable")).toBe("true");
    });

    test("shows why its save was refused, and holds Save while one is out", () => {
        const w = draw({ isEditing: true, isEditSaving: true });

        expect(w.get("[data-testid='edit-save']").attributes("disabled")).toBeDefined();
    });

    test("never reads or keeps a message's unfinished edit, whose id may be the same number", async () => {
        const editTexts = { keptEditText: jest.fn(() => "another message's words"), keepEditText: jest.fn(), keptEditPieces: () => null };
        const w = draw({ isEditing: true }, { editTexts });

        expect(w.get("[data-testid='edit-input']").text()).toBe("Doors at 6");
        await rewrite(w, "Doors at 7");
        expect(editTexts.keepEditText).not.toHaveBeenCalled();
    });
});

describe("the scheduled list", () => {
    const row = { id: "scheduled", revision: 4, channel: { channel_id: "team", name: "Team", icon_url: null }, body: "Doors at 6", pieces: null, send_at: "2027-01-02T14:00:35.123Z", not_posted_reason: null };

    function panel(queue: ReturnType<typeof createScheduled>): VueWrapper {
        wrapper = mount(ScheduledPanel, {
            props: { queue, now: () => "2026-12-15T16:40", roomTitles: {}, publicRooms: { team: true } },
            global: { provide: providedSession() },
            attachTo: document.body
        });
        return wrapper;
    }

    test("a waiting message without a readable room has a time and only Cancel", () => {
        const queue = createScheduled(jest.fn());
        queue.state.rows = [{ ...row, channel: null }];
        const w = panel(queue);
        expect(w.find("[data-testid='queued-failed']").exists()).toBe(false);
        expect(words(w, "queued-time")).toBeTruthy();
        expect(w.get("[data-testid='queued-tools']").findAll("button").map(item => item.attributes("aria-label"))).toEqual(["Cancel message"]);
        queue.stop();
    });

    test("a message refused for mentioning everyone says so and can be edited", () => {
        const queue = createScheduled(jest.fn());
        queue.state.rows = [{ ...row, body: "Good morning @all", not_posted_reason: "no_mention_all" }];
        const w = panel(queue);
        expect(words(w, "queued-failed")).toContain("Didn't send. You can't mention everyone in this conversation.");
        expect(w.find("[aria-label='Edit']").exists() || w.findAll("button").some(item => item.text() === "Edit")).toBe(true);
        expect(w.text()).not.toContain("Copy text");
        queue.stop();
    });

    test("a message whose time passed while chat was turned off says so", () => {
        const queue = createScheduled(jest.fn());
        queue.state.rows = [{ ...row, not_posted_reason: "chat_was_off" }];
        const w = panel(queue);
        expect(words(w, "queued-failed")).toContain("Didn't send. Chat was turned off.");
        queue.stop();
    });

    test.each(["refresh", "save"])("a missing row on %s keeps the open words to copy and close", async action => {
        const queue = createScheduled(async name => name === "chat_scheduled_edit"
            ? { ok: false, status: 404, error: { code: "rpc.message_not_found", severity: "failed" }, retryAfterSeconds: null }
            : { ok: true, data: { messages: [] } });
        queue.state.rows = [row];
        const w = panel(queue);
        await w.get("[aria-label='Edit']").trigger("click");
        await rewrite(w, "Still writing");
        if (action === "refresh") {
            await queue.refresh();
        }
        else {
            await w.get("[data-testid='edit-save']").trigger("click");
        }
        await settle();
        expect(w.text()).toContain("This message was already sent or canceled.");
        expect(w.get("[data-testid='edit-input']").text()).toBe("Still writing");
        expect(w.find("[data-testid='edit-save']").exists()).toBe(false);
        const writeText = jest.fn().mockResolvedValue(undefined);
        Object.defineProperty(navigator, "clipboard", { configurable: true, value: { writeText } });
        await w.get("[data-testid='edit-copy']").trigger("click");
        expect(writeText).toHaveBeenCalledWith("Still writing");
        await w.get("[data-testid='edit-close']").trigger("click");
        expect(w.find("[data-testid='message-editor']").exists()).toBe(false);
        queue.stop();
    });

    test("changing only words keeps the exact instant even when the device clock changes zone", async () => {
        const call = jest.fn(async () => ({ ok: true as const, data: { messages: [] } }));
        const queue = createScheduled(call);
        queue.state.rows = [row];
        const w = panel(queue);
        await w.get("[aria-label='Edit']").trigger("click");
        await rewrite(w, "Doors at 7");
        const hour = jest.spyOn(Date.prototype, "getHours").mockReturnValue(23);
        try {
            await w.get("[data-testid='edit-save']").trigger("click");
            expect(call).toHaveBeenCalledWith("chat_scheduled_edit", { p_id: row.id, p_revision: 4, p_body: "Doors at 7" });
        }
        finally {
            hour.mockRestore();
            queue.stop();
        }
    });

    const lost = { ok: false as const, status: 0, error: { code: "rpc.transport", severity: "failed" as const }, retryAfterSeconds: null };
    const changed = { ...lost, status: 409, error: { ...lost.error, code: "rpc.message_changed" } };

    test.each([true, false])("a lost edit repeats the exact save, already saved %s", async same => {
        const fresh = { ...row, body: same ? "Doors at 7" : "Doors at 8", revision: 5 };
        const saves: unknown[] = [];
        const queue = createScheduled(async (name, args) => {
            if (name === "chat_scheduled_list") {
                return { ok: true, data: { messages: [fresh] } };
            }
            saves.push(args);
            return saves.length === 1 ? lost : changed;
        });
        queue.state.rows = [row];
        const w = panel(queue);
        await w.get("[aria-label='Edit']").trigger("click");
        await rewrite(w, "Doors at 7");
        await w.get("[data-testid='edit-save']").trigger("click");
        await settle();
        expect(w.get("[data-testid='edit-input']").attributes("contenteditable")).not.toBe("true");
        expect(w.get("[data-testid='edit-copy']").text()).toBe("Copy text");
        await w.get("[data-testid='edit-retry']").trigger("click");
        await settle();
        expect(saves).toEqual([saves[0], saves[0]]);
        expect(saves[0]).toEqual({ p_id: row.id, p_revision: 4, p_body: "Doors at 7" });
        if (same) {
            expect(w.find("[data-testid='message-editor']").exists()).toBe(false);
        }
        else {
            expect(words(w, "edit-error")).toContain("Doors at 8");
            expect(words(w, "edit-input")).toBe("Doors at 7");
            await rewrite(w, row.body);
            await w.get("[data-testid='edit-save']").trigger("click");
            expect(saves[2]).toEqual({ p_id: row.id, p_revision: 5, p_body: row.body });
        }
        queue.stop();
    });

    test("leaving the panel while saving keeps the words and refusal", async () => {
        const queue = createScheduled(async () => ({ ...lost, status: 400, error: { ...lost.error, code: "rpc.bad_request", text: "Too soon." } }));
        queue.state.rows = [row];
        const w = panel(queue);
        await w.get("[aria-label='Edit']").trigger("click");
        await rewrite(w, "Doors at 7");
        const click = w.get("[data-testid='edit-save']").trigger("click");
        w.unmount();
        await click;
        await settle();
        const back = panel(queue);
        expect(words(back, "edit-input")).toBe("Doors at 7");
        expect(words(back, "edit-error")).toContain("Too soon.");
        queue.stop();
    });

    test("cancel holds just its row and its lost answer outlives the panel and row", async () => {
        let release = (): void => {};
        const other = { ...row, id: "other" };
        const queue = createScheduled(async name => {
            if (name === "chat_scheduled_list") {
                return { ok: true, data: { messages: [other] } };
            }
            await new Promise<void>(resolve => release = resolve);
            return lost;
        });
        queue.state.rows = [row, other];
        const w = panel(queue);
        await w.get("[aria-label='Cancel message']").trigger("click");
        await settle();
        document.querySelector<HTMLElement>("[role='dialog'] button:last-child")?.click();
        await settle();
        expect(w.findAll("[data-testid='queued-tools']")).toHaveLength(1);
        await w.get("[aria-label='Edit']").trigger("click");
        await rewrite(w, "Keep me");
        w.unmount();
        release();
        await settle();
        await queue.refresh();
        const back = panel(queue);
        expect(back.text()).toContain("Couldn't confirm. This message may still be sent.");
        expect(words(back, "edit-input")).toBe("Keep me");
        await settle();
        expect(back.text()).not.toContain("Couldn't confirm. This message may still be sent.");
        queue.stop();
    });

    test("a repeat refused before reaching the queue stays locked until Close reads it", async () => {
        const saves: unknown[] = [];
        const queue = createScheduled(async (name, args) => {
            if (name === "chat_scheduled_list") {
                return { ok: true, data: { messages: [{ ...row, body: "Doors at 7", revision: 5 }] } };
            }
            saves.push(args);
            return saves.length === 1 ? lost : { ...lost, status: 400, error: { ...lost.error, code: "rpc.bad_request", text: "Chat is closed." } };
        });
        queue.state.rows = [row];
        const w = panel(queue);
        await w.get("[aria-label='Edit']").trigger("click");
        await rewrite(w, "Doors at 7");
        await w.get("[data-testid='edit-save']").trigger("click");
        await settle();
        await w.get("[data-testid='edit-retry']").trigger("click");
        await settle();
        expect(words(w, "edit-error")).toContain("Chat is closed.");
        expect(w.get("[data-testid='edit-input']").attributes("contenteditable")).toBe("false");
        expect(words(w, "edit-retry")).toBe("Try again");
        expect(saves).toEqual([saves[0], saves[0]]);
        await w.get("[data-testid='edit-close']").trigger("click");
        await settle();
        expect(words(w, "queued-words")).toBe("Doors at 7");
        queue.stop();
    });

    test("a conflict uses the newer row's mention names", async () => {
        const id = "ab000000-0000-4000-8000-000000000000";
        const fresh = { ...row, body: "Hi <@" + id + ">", revision: 5,
            pieces: [{ type: "text", text: "Hi " }, { type: "mention", text: "@Lee Leader", person_alias_guid: id }] };
        const queue = createScheduled(async name => name === "chat_scheduled_list" ? { ok: true, data: { messages: [fresh] } } : changed);
        queue.state.rows = [row];
        const w = panel(queue);
        await w.get("[aria-label='Edit']").trigger("click");
        await rewrite(w, "Hi");
        await w.get("[data-testid='edit-save']").trigger("click");
        await settle();
        expect(words(w, "edit-error")).toContain("Hi @Lee Leader");
        expect(words(w, "edit-error")).not.toContain(id);
        queue.stop();
    });
});
