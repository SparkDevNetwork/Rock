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
import { reactive } from "vue";
import { isConnectionCause, messageForError } from "../errors.partial";
import { deviceMomentOf, laterTime, laterWords, unconfirmedMessage, wallTimeOf } from "../sendLater.partial";
import type { CallResult } from "../platformCall.partial";
import type { ShellCall } from "../shellCall.partial";
import type { ChatError, ScheduledRow } from "../types.partial";
import { cancelUnconfirmed, useQueuedEdit } from "./useQueuedEdit.partial";
import { newLocalId, Sender } from "./useSend.partial";
import type { ComposerDraft, Drafts } from "./useDrafts.partial";
import { Terms, termsNeededCode } from "./useTerms.partial";

export type { ScheduledRow } from "../types.partial";

type Receipt = Pick<ScheduledRow, "id" | "revision" | "send_at" | "pieces">;
type Choice = { error?: string, savingId?: string };
const namedPeople = "These words are only for the people you chose, so they can't be scheduled.";
const missingTime = "That time doesn't exist on this day. Choose another time.";

function unanswered(result: Extract<CallResult, { ok: false }>): boolean {
    return !result.status || result.status >= 500 || isConnectionCause(result.error);
}

export function scheduleBlock(file: boolean, gif: boolean, quote: boolean): string | undefined {
    const item = file ? "file" : gif ? "GIF" : quote ? "quote" : null;
    return item ? `Only words can be scheduled. Remove the ${item} to send later.` : undefined;
}

export function scheduledLine(rows: ScheduledRow[], channel: string, now: string, choice: string | null) {
    if (choice) {
        return null;
    }
    const here = rows.filter(row => row.channel?.channel_id === channel);
    const failed = here.find(row => row.not_posted_reason);
    const first = failed ?? here[0];
    if (!first) {
        return null;
    }

    const at = wallTimeOf(new Date(first.send_at));
    const when = laterWords(at, now);
    if (failed) {
        return { kind: "error" as const, lead: "Your message for ", when: at.slice(0, 10) === now.slice(0, 10) ? `${laterTime(at)} today` : when, tail: " didn't send." };
    }
    return here.length === 1
        ? { kind: "info" as const, lead: "Scheduled for ", when, tail: ". Only you can see this." }
        : { kind: "info" as const, lead: `${here.length} messages scheduled here, next `, when, tail: "." };
}

export type Scheduled = ReturnType<typeof createScheduled>;

/** One queue per signed-in shell. Neither the queue nor its failure markers go to browser storage. */
export function createScheduled(call: ShellCall["call"], drafts?: Drafts, untilAgreed?: Terms["untilAgreed"], peopleFor?: Sender["peopleFor"]) {
    const state = reactive({
        rows: [] as ScheduledRow[],
        loading: false,
        error: null as ChatError | null,
        hasDot: false,
        problem: "",
        notice: ""
    });
    const { comingUp, queuedEdit, edit, closeEdit, beginSave, beginCancel, cancels } = useQueuedEdit(
        () => state.rows, row => row.not_posted_reason ? null : row.send_at,
        (row, post, save) => !row.not_posted_reason && row.body === save.body && Date.parse(row.send_at) === Date.parse(save.at ?? post.send_at), refresh);
    const choices = reactive(new Map<string, Choice>());
    const seen = new Set<string>();
    let stopped = false;
    let generation = 0;
    let timer: ReturnType<typeof setTimeout> | undefined;

    function choice(channel: string): {
        at: string | null, error: string | null, saving: boolean,
        asked?: NonNullable<ComposerDraft["later"]>["asked"]
    } {
        const later = stopped ? undefined : drafts?.of(channel).later;
        const current = choices.get(channel);
        const asked = later?.asked;
        const saving = !!asked && current?.savingId === asked.id;
        return {
            at: later?.invalidAt ?? (later?.sendAt ? wallTimeOf(new Date(later.sendAt)) : null),
            error: later?.invalidAt ? missingTime : asked && !saving ? unconfirmedMessage(current?.error) : current?.error ?? null,
            asked,
            saving
        };
    }

    function choose(channel: string, at: string | null): void {
        if (stopped || !drafts || choice(channel).asked) {
            return;
        }
        choices.delete(channel);
        const moment = at && deviceMomentOf(at);
        if (at && !moment) {
            drafts.setLater(channel, { invalidAt: at });
            return;
        }
        drafts.setLater(channel, moment ? { sendAt: moment.toISOString() } : undefined);
    }

    function stopChecking(channel: string): void {
        const { asked, saving } = choice(channel);
        if (asked && !saving) {
            drafts?.finishLater(channel, asked.id, "stop");
            choices.set(channel, { error: "This message may still be scheduled. Look under Activity before sending it again." });
        }
    }

    function edited(channel: string): void {
        choices.delete(channel);
    }

    function markSeen(): void {
        for (const row of state.rows) {
            if (row.not_posted_reason) {
                seen.add(row.id);
            }
        }
        state.hasDot = false;
    }

    function wake(): void {
        clearTimeout(timer);
        const next = state.rows.find(row => !row.not_posted_reason);
        if (!next) {
            return;
        }
        // A delayed sweep leaves a row due. Give it another minute before checking again.
        const delay = Date.parse(next.send_at) + 60000 - Date.now();
        const day = 86_400_000;
        timer = delay > day ? setTimeout(wake, day) : setTimeout(() => void refresh(), delay > 0 ? delay : 60000);
    }

    async function refresh(): Promise<boolean> {
        if (stopped) {
            return false;
        }
        const read = ++generation;
        state.loading = true;
        const result = await call("chat_scheduled_list", {});
        if (stopped || read !== generation) {
            return false;
        }
        state.loading = false;
        const rows = result.ok && (result.data as { messages?: ScheduledRow[] } | null)?.messages;
        if (!Array.isArray(rows)) {
            state.error = result.ok ? { code: "rpc.server_error", severity: "failed" } : result.error;
            clearTimeout(timer);
            timer = setTimeout(() => void refresh(), 60000);
            return false;
        }
        state.error = null;
        state.rows = rows;
        const confirmed = new Set(rows.map(row => row.id));
        for (const channel of choices.keys()) {
            const asked = drafts?.of(channel).later?.asked;
            if (asked && confirmed.has(asked.id)) {
                choices.delete(channel);
            }
        }
        drafts?.confirmLater(confirmed);
        state.hasDot = rows.some(row => row.not_posted_reason && !seen.has(row.id));
        wake();
        return true;
    }

    async function schedule(channel: string): Promise<void> {
        const draft = drafts?.of(channel);
        const { text: pressed = "", later: picked } = draft ?? {};
        // pressed again in another tab, an unanswered request goes under its own id
        drafts?.refresh(channel);
        const isOut = !!draft?.later?.asked;
        if (isOut && draft?.later?.asked?.body !== pressed) {
            // the box shows the other tab's request, and these words wait behind it
            return;
        }
        const later = isOut ? draft?.later : picked;
        const chosen = choice(channel);
        if (stopped || !drafts || !draft || !later?.sendAt || chosen.saving || !pressed.trim()) {
            return;
        }

        // A scheduled message goes to whoever is there at its time, and cannot name who it is for.
        if (peopleFor?.(channel)) {
            choices.set(channel, { error: namedPeople });
            return;
        }

        const isRepeat = !!later.asked;
        const asked = later.asked ?? { id: newLocalId(), body: pressed };
        if (!asked.id) {
            choices.set(channel, { error: "This browser can't schedule messages." });
            return;
        }
        const id = asked.id;
        choices.set(channel, { savingId: id });
        if (!isRepeat) {
            drafts.setLater(channel, { sendAt: later.sendAt, asked: { id, body: asked.body } });
        }
        const result = await call("chat_schedule_message", {
            p_id: id, p_channel_id: channel, p_body: asked.body, p_send_at: later.sendAt
        });
        if (stopped || draft.later?.asked?.id !== id) {
            return;
        }

        choices.delete(channel);
        if (!result.ok && !unanswered(result)) {
            const error = messageForError(result.error);
            choices.set(channel, { error });
            if (result.error.code === termsNeededCode) {
                untilAgreed?.(() => {
                    if (choices.get(channel)?.error === error) {
                        choices.delete(channel);
                    }
                });
            }
            if (!isRepeat) {
                drafts.finishLater(channel, id, "refused");
                return;
            }
        }

        const accepted = result.ok && (result.data as Receipt | null)?.id === id;
        if (accepted) {
            drafts.finishLater(channel, id, "accepted");
        }
        if (await refresh() && !stopped && accepted && !draft.later && !draft.text && !state.rows.some(row => row.id === id)) {
            choices.set(channel, { error: "This message was already sent or canceled." });
        }
    }

    async function saveEdit(row: ScheduledRow, body: string, at?: string): Promise<void> {
        if (stopped) {
            return;
        }
        const sendAt = at ? deviceMomentOf(at)?.toISOString() : undefined;
        const save = beginSave(row.id, body, sendAt);
        if (!save) {
            return;
        }
        const { asked, post, finish } = save;
        if (at && !asked.at) {
            finish({ code: "rpc.bad_request", severity: "failed", text: missingTime });
            return;
        }

        const result = await call("chat_scheduled_edit", {
            p_id: post.id, p_revision: post.revision, p_body: asked.body, ...(asked.at && { p_send_at: asked.at })
        });
        if (stopped) {
            return;
        }
        if (!result.ok) {
            if (result.error.code === "rpc.message_changed") {
                if (await refresh()) {
                    finish(result.error, state.rows.find(item => item.id === post.id));
                }
                else {
                    finish({ code: "rpc.bad_request", severity: "failed", text: "Couldn't read the changed message. Try again." });
                }
            }
            else if (result.error.code === "rpc.message_not_found") {
                remove(post.id);
                finish(result.error);
                await refresh();
            }
            else {
                finish(result.error, undefined, unanswered(result));
            }
            return;
        }

        finish(null);
        seen.delete(post.id);
        const saved = result.data as Receipt;
        state.rows = state.rows.map(item => item.id === post.id && item.revision <= saved.revision
            ? { ...item, revision: saved.revision, body: asked.body, pieces: saved.pieces, send_at: saved.send_at, not_posted_reason: null }
            : item);
        state.hasDot = state.rows.some(item => item.not_posted_reason && !seen.has(item.id));
        await refresh();
    }

    function remove(id: string): void {
        seen.delete(id);
        state.rows = state.rows.filter(item => item.id !== id);
        state.hasDot = state.rows.some(item => item.not_posted_reason && !seen.has(item.id));
    }

    async function cancel(row: ScheduledRow): Promise<void> {
        if (stopped || !beginCancel(row.id)) {
            return;
        }
        state.problem = "";
        const result = await call("chat_scheduled_cancel", { p_id: row.id, p_revision: row.revision });
        if (stopped) {
            return;
        }
        cancels.delete(row.id);
        if (result.ok || result.error.code === "rpc.message_not_found") {
            remove(row.id);
            state.notice = result.ok ? "" : "This message was already sent or canceled.";
        }
        else {
            state.problem = unanswered(result)
                ? cancelUnconfirmed : messageForError(result.error);
        }
        await refresh();
    }

    function stop(): void {
        stopped = true;
        clearTimeout(timer);
        closeEdit();
        cancels.clear();
        state.problem = "";
        drafts?.confirmLater(new Set());
        choices.clear();
        seen.clear();
        state.rows = [];
        state.hasDot = false;
        state.notice = "";
        state.error = null;
    }

    return { state, choice, choose, edited, schedule, stopChecking, comingUp, queuedEdit, edit, closeEdit, saveEdit, cancel, cancels, markSeen, refresh, stop };
}
