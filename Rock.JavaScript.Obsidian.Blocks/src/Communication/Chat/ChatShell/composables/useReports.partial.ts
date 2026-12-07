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
// Reporting a message or a person to the church's chat moderators: the one dialog's choices, the
// call, and what the person is told. A report changes nothing anyone sees; the platform keeps it
// as a case only Rock reads, and the person reported is never told. "Also block" is the person's
// answer to the block's question, so it blocks by the blocks' own path once the report is taken,
// with no second question; a refused report blocks nobody. The answer says whether the person was
// blocked too, so focus can follow their message to the quiet line it is drawn as.
//
// A refusal stays in the dialog, in the line under its choices, with every choice kept, so the
// person can fix it or cancel. An answer that outlives its dialog, closed or replaced while the
// call was out, is still told: a report taken was sent, so it thanks and blocks as asked; a
// refusal goes to a toast, since its line is gone.
//
// The reasons and the note's limit are the platform's, read from its settings on every exchange,
// so a reason it adds or a limit it moves reaches the dialog without a release. The words for each
// reason are this client's; a reason it has no words for is left out rather than shown bare.
/* eslint-disable @typescript-eslint/naming-convention */
import { reactive } from "vue";
import { failureWords } from "../errors.partial";
import { CallResult } from "../platformCall.partial";
import { ChatError, ChatPerson } from "../types.partial";
import { ActionNotice } from "./useMessageActions.partial";

/** A reason a report may give, as the platform lists them. */
export type ReportReason = string;

/** How a report ended: not sent (refused, not ready, or stopped), sent, or sent with the person blocked as asked. */
export type ReportOutcome = "notSent" | "reported" | "blocked";

/** A reason as the dialog lists it, in the words it is shown in. */
export type ReportReasonChoice = { value: ReportReason, label: string };

/** The words each reason the platform lists is shown in. */
export const reportReasonWords: Readonly<Record<string, string>> = {
    harassment: "Harassment or bullying",
    inappropriate: "Inappropriate content",
    spam: "Spam",
    at_risk: "Someone may be at risk",
    other: "Something else"
};

/** What a report taken says, whether it opened a case or joined one, since no outcome is ever reported back. */
export const reportThanks = "Thanks. Your report was sent to your church's chat moderators.";

/**
 * What a report says when the platform answers that the reporter's own report was already there,
 * so a second one, which adds nothing, is not thanked as if it were sent.
 *
 * @param subject What was reported.
 *
 * @returns The sentence.
 */
export function alreadyReportedWords(subject: ReportSubject): string {
    return subject.kind === "message" ? "You already reported this message." : "You already reported this person.";
}

/**
 * What is being reported: a message, by its id, with its sender; or a person, with the room their
 * card was opened in, which the platform reads them for.
 */
export type ReportSubject =
    | { kind: "message", channelId: string, messageId: number, person: ChatPerson }
    | { kind: "person", channelId: string, person: ChatPerson };

/** What the dialog holds. */
export type ReportsState = {
    /** What the dialog is open for; null while it is closed. */
    subject: ReportSubject | null;

    reason: ReportReason | null;

    note: string;

    /** Whether the person is blocked too, once the report is taken. */
    isAlsoBlocking: boolean;

    /** The report is out, so Report waits for it. */
    isSending: boolean;

    /** Why the last Report was refused, in the line under the choices; null when it was not. */
    error: string | null;
};

/** What the reports reach outside themselves. */
export type ReportsDependencies = {
    /** The shell's one call path. */
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** Blocks a person with no question of its own, as the blocks' confirmed block does; true once taken. */
    block: (person: ChatPerson) => Promise<boolean>;

    notify: (notice: ActionNotice) => void;

    /** Whether the shell's live connection is lost, which a call that reached nothing needs to say offline. */
    isOffline?: () => boolean;

    /** The platform's reasons, in its order, and its note limit, as the latest exchange answered them. */
    limits: () => { report_reasons: string[], report_note_max_length: number };
};

/** The reports a shell holds. */
export type Reports = {
    state: ReportsState;

    /** The reasons the dialog lists: the platform's, in its order, those this client has words for. */
    reasons: () => ReportReasonChoice[];

    /** The most characters the note holds, as the platform takes it. */
    noteLimit: () => number;

    /** Opens the dialog for a message or a person, with nothing chosen. */
    ask: (subject: ReportSubject) => void;

    /** Whether Report may be pressed now: a reason chosen, a note within its limit, and nothing out. */
    canSend: () => boolean;

    /** Sends the report the dialog holds, and blocks the person once it is taken when asked. */
    confirm: () => Promise<ReportOutcome>;

    /** Closes the dialog; a report already out still lands. */
    cancel: () => void;

    /** The session ended: nothing more is asked, and no answer reaches the screen. */
    stop: () => void;
};

/**
 * Creates the reports.
 *
 * @param dependencies The call path, the block, the toast and the connection.
 *
 * @returns The reports.
 */
export function createReports(dependencies: ReportsDependencies): Reports {
    const state = reactive<ReportsState>({ subject: null, reason: null, note: "", isAlsoBlocking: false, isSending: false, error: null }) as ReportsState;
    let isStopped = false;

    // Each opening of the dialog takes the next number; a refusal is laid in the dialog only while
    // the dialog it was sent from is still the one open.
    let opening = 0;

    /**
     * Why a report was refused, in its own words where a report's differ from a send's: being
     * slowed, and what it was about being gone. Offline, and anything else, as every save says it.
     */
    function refusalWords(subject: ReportSubject, error: ChatError): string {
        if (error.code === "rpc.rate_limited") {
            return "You've sent a lot of reports. Try again later.";
        }

        // Reportable when it was offered, so refused as not reportable now it has gone since.
        const isGone = error.code === "rpc.message_not_found" || error.code === "rpc.person_not_found" || error.code === "rpc.not_reportable";
        if (isGone) {
            return subject.kind === "message" ? "This message is no longer available." : "This person is no longer available.";
        }

        return failureWords(error, dependencies.isOffline?.()).alone;
    }

    function reasons(): ReportReasonChoice[] {
        return dependencies.limits().report_reasons
            .filter(value => Object.prototype.hasOwnProperty.call(reportReasonWords, value))
            .map(value => ({ value, label: reportReasonWords[value] }));
    }

    function noteLimit(): number {
        return dependencies.limits().report_note_max_length;
    }

    function canSend(): boolean {
        const reason = state.reason;
        return !isStopped && !!state.subject && !!reason && !state.isSending
            && state.note.length <= noteLimit()
            && reasons().some(choice => choice.value === reason);
    }

    return {
        state,

        reasons,

        noteLimit,

        ask: (subject: ReportSubject): void => {
            if (isStopped) {
                return;
            }

            opening++;
            Object.assign(state, { subject, reason: null, note: "", isAlsoBlocking: false, isSending: false, error: null });
        },

        canSend,

        confirm: async (): Promise<ReportOutcome> => {
            const subject = state.subject;
            const reason = state.reason;
            if (!canSend() || !subject || !reason) {
                return "notSent";
            }

            const asked = opening;
            const isAlsoBlocking = state.isAlsoBlocking;
            const note = state.note.trim() || null;
            state.isSending = true;
            state.error = null;

            const result = subject.kind === "message"
                ? await dependencies.call("chat_report_message", { p_message_id: subject.messageId, p_reason: reason, p_note: note })
                : await dependencies.call("chat_report_person", { p_person_alias_guid: subject.person.person_alias_guid, p_channel_id: subject.channelId, p_reason: reason, p_note: note });
            if (isStopped) {
                return "notSent";
            }

            const isStillOpen = asked === opening && state.subject !== null;
            if (isStillOpen) {
                state.isSending = false;
            }

            if (!result.ok) {
                const words = refusalWords(subject, result.error);
                if (isStillOpen) {
                    state.error = words;
                }
                else {
                    dependencies.notify({ code: result.error.code, text: words, icon: "alert" });
                }
                return "notSent";
            }

            if (isStillOpen) {
                state.subject = null;
            }
            // only the reporter's own earlier report is ever named, never anyone else's
            const isAlready = (result.data as { already_reported?: unknown } | null)?.already_reported === true;
            dependencies.notify(isAlready
                ? { code: "alreadyReported", text: alreadyReportedWords(subject), icon: "info" }
                : { code: "reported", text: reportThanks, icon: "check" });
            // the blocks say whether it was taken, in their own toast
            return isAlsoBlocking && await dependencies.block(subject.person) ? "blocked" : "reported";
        },

        cancel: (): void => {
            opening++;
            state.subject = null;
            state.isSending = false;
            state.error = null;
        },

        stop: (): void => {
            isStopped = true;
            state.subject = null;
        }
    };
}
