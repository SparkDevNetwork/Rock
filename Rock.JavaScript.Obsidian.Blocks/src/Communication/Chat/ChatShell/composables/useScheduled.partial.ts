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
import { deviceMomentOf, laterTime, laterWords, wallTimeOf } from "../sendLater.partial";
import type { ShellCall } from "../shellCall.partial";
import type { ChatError, ScheduledRow } from "../types.partial";
import { newLocalId } from "./useSend.partial";
import type { Drafts } from "./useDrafts.partial";

export type { ScheduledRow } from "../types.partial";

type Receipt = Pick<ScheduledRow, "id" | "revision" | "send_at" | "pieces">;
type Choice = { error: string | null, saving: boolean, invalidAt?: string };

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
export function createScheduled(call: ShellCall["call"], drafts?: Drafts) {
    const state = reactive({
        rows: [] as ScheduledRow[],
        loading: false,
        error: null as ChatError | null,
        hasDot: false,
        notice: ""
    });
    const choices = reactive(new Map<string, Choice>());
    const seen = new Set<string>();
    let stopped = false;
    let generation = 0;
    let timer: ReturnType<typeof setTimeout> | undefined;

    function choice(channel: string): Choice & { at: string | null } {
        const later = !stopped && drafts?.of(channel).later;
        const current = choices.get(channel);
        return {
            at: current?.invalidAt ?? (later ? wallTimeOf(new Date(later.sendAt)) : null),
            error: current?.error ?? null,
            saving: current?.saving ?? false
        };
    }

    function choose(channel: string, at: string | null): void {
        if (stopped || !drafts || choice(channel).saving) {
            return;
        }
        choices.delete(channel);
        if (!at) {
            drafts.setLater(channel, undefined);
            return;
        }
        const id = drafts.of(channel).later?.id ?? newLocalId();
        const moment = deviceMomentOf(at);
        if (!id || !moment) {
            choices.set(channel, { saving: false, invalidAt: at, error: id
                ? "That time doesn't exist on this day. Choose another time."
                : "This browser can't schedule messages." });
            return;
        }
        drafts.setLater(channel, { id, sendAt: moment.toISOString() });
    }

    function edited(channel: string): void {
        const current = choices.get(channel);
        if (current && !current.invalidAt) {
            current.error = null;
        }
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
        state.hasDot = rows.some(row => row.not_posted_reason && !seen.has(row.id));
        wake();
        return true;
    }

    async function schedule(channel: string, body: string, at: string): Promise<void> {
        const draft = drafts?.of(channel);
        const later = draft?.later;
        const chosen = choice(channel);
        if (stopped || !drafts || !draft || !later || chosen.saving || chosen.invalidAt || chosen.at !== at || !body.trim()) {
            return;
        }

        const current = reactive<Choice>({ saving: true, error: null });
        choices.set(channel, current);
        // Flush even the last keystroke before the server can accept the message.
        drafts.setLater(channel, later);
        const result = await call("chat_schedule_message", {
            p_id: later.id, p_channel_id: channel, p_body: body, p_send_at: later.sendAt
        });
        if (stopped) {
            return;
        }
        const answer = result.ok ? result.data as Receipt | null : null;
        const accepted = answer?.id === later.id;
        if (!result.ok && result.status && result.status < 500 && !isConnectionCause(result.error)) {
            current.saving = false;
            current.error = messageForError(result.error);
            return;
        }

        // A replay returns the original receipt even if the row has changed or gone.
        const check = !accepted || answer.pieces === null;
        if (check) {
            const read = await refresh();
            if (stopped) {
                return;
            }
            const row = read && state.rows.find(item => item.id === later.id);
            if (!row) {
                current.saving = false;
                current.error = read && accepted ? "This message was already sent or canceled."
                    : "Couldn't confirm this message. Press Schedule to check again.";
                return;
            }
            // Compare with the original receipt so another tab's time change survives a words-only retry.
            const moved = accepted && Date.parse(answer.send_at) !== Date.parse(later.sendAt)
                && Date.parse(row.send_at) !== Date.parse(later.sendAt);
            if (row.body !== body || moved) {
                const error = await change(row, body, moved ? at : undefined);
                if (stopped) {
                    return;
                }
                if (error) {
                    current.saving = false;
                    current.error = messageForError(error);
                    return;
                }
            }
        }

        choices.delete(channel);
        if (draft.later?.id === later.id && draft.later.sendAt === later.sendAt) {
            if (draft.text === body) {
                drafts.write(channel, "");
                drafts.setLater(channel, undefined);
            }
            else {
                // New words typed while the answer was in flight start a different message.
                const id = newLocalId();
                drafts.setLater(channel, id ? { ...later, id } : undefined);
            }
        }
        if (!check) {
            await refresh();
        }
    }

    async function change(row: ScheduledRow, body?: string, at?: string): Promise<ChatError | null> {
        const sendAt = at ? deviceMomentOf(at)?.toISOString() : undefined;
        if (at && !sendAt) {
            return { code: "rpc.bad_request", severity: "failed", text: "That time doesn't exist on this day. Choose another time." };
        }
        const target = { p_id: row.id, p_revision: row.revision };
        const result = body === undefined
            ? await call("chat_scheduled_cancel", target)
            : await call("chat_scheduled_edit", { ...target, p_body: body, ...(sendAt && { p_send_at: sendAt }) });
        if (stopped) {
            return null;
        }
        if (!result.ok && result.error.code === "rpc.message_changed") {
            const read = await refresh();
            const fresh = read && state.rows.find(item => item.id === row.id);
            if (fresh && fresh.body === body && Date.parse(fresh.send_at) === Date.parse(sendAt ?? row.send_at)) {
                return null;
            }
            return result.error;
        }
        if (!result.ok && result.error.code !== "rpc.message_not_found") {
            return result.error;
        }
        state.notice = result.ok || body !== undefined ? "" : "This message was already sent or canceled.";
        seen.delete(row.id);
        if (result.ok && body !== undefined) {
            const saved = result.data as Receipt;
            const edited = state.rows.find(item => item.id === row.id);
            if (edited && edited.revision <= saved.revision) {
                edited.revision = saved.revision;
                edited.body = body;
                edited.pieces = saved.pieces;
                edited.send_at = saved.send_at;
                edited.not_posted_reason = null;
            }
            state.hasDot = state.rows.some(item => item.not_posted_reason && !seen.has(item.id));
        }
        else {
            state.rows = state.rows.filter(item => item.id !== row.id);
        }
        await refresh();
        return result.ok || body === undefined ? null : result.error;
    }

    function stop(): void {
        stopped = true;
        clearTimeout(timer);
        choices.clear();
        seen.clear();
        state.rows = [];
        state.hasDot = false;
        state.notice = "";
        state.error = null;
    }

    return { state, choice, choose, edited, schedule, change, markSeen, refresh, stop };
}
