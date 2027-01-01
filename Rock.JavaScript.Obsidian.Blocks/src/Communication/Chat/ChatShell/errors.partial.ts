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
// One place that turns every kind of failure into a stable code and a severity, so the rest of
// the shell branches on codes and never on a vendor's message text.
//
// A released client is in use for years while the platform keeps adding codes, so a code from
// any family is kept, and the sentence the server writes for it travels with it: a code this
// client was never built to know still reaches the person as something they can read.
import { ChatError, FailureWords, RoomKind } from "./types.partial";

/**
 * An error as the platform's API returns it: our code in message, the reason in details, and the
 * sentence a person can read in hint.
 */
export type PlatformErrorLike = {
    message?: string | null;
    code?: string | null;
    details?: string | null;
    hint?: string | null;
    status?: number | null;
};

/** The shape every one of our codes has: a family, a dot, a snake_case name. */
const ourCode = /^[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*$/;

/** How bad each family's refusals are, where the family alone decides it. */
const severityByFamily: Record<string, ChatError["severity"]> = {
    auth: "session",
    authz: "permission",
    rpc: "failed",
    sync: "failed",
    rt: "degraded",
    push: "failed",
    door: "permission"
};

/**
 * Whether server text is a sentence worth showing: blank text, or text that only repeats the code,
 * would show the person a bare code, so the client's own sentence is used instead.
 */
function isSentence(text: string | null | undefined, code: string): text is string {
    return typeof text === "string" && text.trim().length > 0 && text.trim() !== code;
}

/**
 * Classifies a refusal or failure from a platform call.
 *
 * @param error The error the platform client returned, or what a fetch threw.
 *
 * @returns The code and severity.
 */
export function classifyPlatformError(error: PlatformErrorLike | unknown): ChatError {
    // A fetch that never reached the platform throws a TypeError in every browser.
    if (error instanceof TypeError) {
        return { code: "rpc.transport", severity: "failed" };
    }

    if (!error || typeof error !== "object") {
        return { code: "rpc.unknown", severity: "unknown" };
    }

    const platformError = error as PlatformErrorLike;
    const message = platformError.message ?? "";

    if (ourCode.test(message)) {
        const family = message.slice(0, message.indexOf("."));
        const classified: ChatError = { code: message, severity: severityByFamily[family] ?? "unknown" };
        if (isSentence(platformError.hint, message)) {
            classified.text = platformError.hint;
        }
        return classified;
    }

    // The API gateway refuses an expired or unreadable token before our code runs, so it has
    // no code of ours; its status is what says the session needs a fresh token.
    if (platformError.status === 401 || platformError.code === "PGRST301" || platformError.code === "PGRST303") {
        return { code: "auth.expired", severity: "session" };
    }

    // A server fault with no code of ours is the gateway or the database failing, not a refusal:
    // the connection owner's check decides whether it is the whole chat's.
    if (typeof platformError.status === "number" && platformError.status >= 500) {
        return { code: "rpc.server_error", severity: "failed" };
    }

    return { code: "rpc.unknown", severity: "unknown" };
}

/**
 * The failures whose cause may be the connection: nothing was reached, nothing answered in time,
 * the server faulted without one of our codes, or the platform said it is unavailable. Each starts
 * the connection owner's check, which alone decides whether the whole chat says so; every other
 * failure, a call its caller gave up included, is the place's own.
 */
const connectionCauses = new Set(["rpc.transport", "rpc.timeout", "rpc.server_error", "rpc.unavailable", "door.unreachable"]);

/**
 * Whether a failure may be the connection rather than the place it happened, the one rule every
 * place asks before it keeps a failure as its own.
 *
 * @param error The classified failure.
 *
 * @returns True when the connection owner decides what the person is told.
 */
export function isConnectionCause(error: ChatError): boolean {
    return connectionCauses.has(error.code);
}

/**
 * Whether one of Rock's doors decided nothing: it never answered, answered without its result, or
 * said it could not be done now. Each may be asked again, and none is a refusal.
 *
 * @param code The door's answer code.
 *
 * @returns True for door.unreachable, door.unavailable and rpc.unavailable.
 */
export function isDoorUndecided(code: string | null | undefined): boolean {
    return code === "door.unreachable" || code === "door.unavailable" || code === "rpc.unavailable";
}

/**
 * What the person is told for a failure. The few codes this client acts on itself keep its own
 * sentence, since the client knows what it did about them; any other code shows the server's
 * sentence when it sent one, so a code added after this release still says something useful.
 *
 * @param error The classified failure.
 *
 * @returns The sentence.
 */
export function messageForError(error: ChatError): string {
    return answeredWords(error).alone;
}

/**
 * A refusal stamped with the kind of room it met, so it is worded for a person, a group or a
 * channel. A room of unknown kind leaves the refusal as it was, with the server's words.
 *
 * @param error The failure.
 * @param roomKind The room's kind, where the shell knows it.
 *
 * @returns The failure, carrying the kind when there is one.
 */
export function inRoomKind(error: ChatError, roomKind: RoomKind | null | undefined): ChatError {
    return roomKind ? { ...error, roomKind } : error;
}

/** What asks the person to try a failure again where no Try again stands beside it. */
const tryAgainLater = "Try again in a moment.";

/** What a failure says that this client has no better words for. */
const wentWrong = "Something went wrong in chat.";

/** What a refusal of a right says that this client has no better words for. */
const noAccess = "You do not have access to that.";

/** What read only says where the church set no banner of its own and the server sent no sentence. */
export const readOnlySentence = "Chat is read-only while we do some maintenance. You can read messages but not send them.";

/** What maintenance says where the church set no banner of its own and the server sent no sentence. */
export const maintenanceSentence = "Chat is down for maintenance. Try again later.";

/**
 * What the wire contract publishes about refusals, carried as a constant the way the attachment
 * preview words are: a spec holds it to the contract's own copy in both directions, so the lists
 * are one fact the platform states and every client reads, never a hand list of this client's.
 * codes are the refusals another ask of the same can only meet again, whatever severity they came
 * with: the ask itself is wrong, what it names is gone or will not change, or a right is missing.
 * passable are the authz refusals another ask can pass, as a send into a room the person may join
 * once the join lands. roomRefusals are the ones that close a room to posting until its posting
 * fields say otherwise. A code in none of them, including one added after this release, can be
 * tried again.
 */
export const finalRefusals = {
    codes: [
        "authz.wrong_scope",
        "authz.wrong_tenant",
        "authz.ai_app_disconnected",
        "authz.ai_app_unused",
        "authz.ai_off",
        "authz.ai_private_off",
        "authz.cannot_pin",
        "authz.dm_blocked",
        "authz.dm_unavailable",
        "authz.leaders_only",
        "authz.no_mention_all_right",
        "authz.no_roster_right",
        "authz.not_author",
        "authz.not_eligible",
        "authz.not_live_person",
        "authz.not_member",
        "authz.not_moderator",
        "authz.not_readable",
        "authz.sender_not_allowed",
        "rpc.bad_request",
        "rpc.bad_body",
        "rpc.bad_message_type",
        "rpc.bad_parent",
        "rpc.bad_quote",
        "rpc.bad_blocks",
        "rpc.bad_reaction",
        "rpc.channel_not_found",
        "rpc.chat_ended",
        "rpc.chat_off",
        "rpc.message_not_found",
        "rpc.ai_call_ended",
        "rpc.ai_message_gone",
        "rpc.message_changed",
        "rpc.message_deleted",
        "rpc.message_hidden",
        "rpc.not_editable",
        "rpc.not_markable",
        "rpc.not_pinnable",
        "rpc.not_reportable",
        "rpc.not_removable",
        "rpc.person_not_found",
        "rpc.people_changed",
        "rpc.attachment_type",
        "rpc.attachment_size",
        "rpc.attachment_empty",
        "rpc.attachment_count",
        "rpc.bad_attachments",
        "rpc.bad_gif",
        "rpc.gifs_off",
        "rpc.idempotency_mismatch",
        "rpc.block_limit",
        "rpc.typing_not_here",
        "rpc.word_not_allowed",
        "door.bad_request",
        "door.not_allowed",
        "door.not_found",
        "door.not_member",
        "door.self",
        "door.target_not_eligible"
    ],
    passable: ["authz.join_required"],
    roomRefusals: ["authz.dm_blocked", "authz.dm_unavailable", "authz.leaders_only"]
};

/**
 * The refusal this client makes for itself, which no platform call answers and the contract does
 * not list: Rock refusing one of the block's own actions with 403. The same ask is refused again.
 */
const finalRefusalCodes = new Set([...finalRefusals.codes, "door.forbidden"]);

/**
 * The sentences a direct message or a group is refused in, from the wire contract: the server's
 * say channel because it does not know the kind of room at every place it refuses, and a
 * conversation is never called a channel. Held to the contract's copy by the same spec.
 */
export const conversationTexts: Record<string, string> = {
    "authz.no_mention_all_right": "You can't mention everyone in this conversation.",
    "authz.not_member": "You're not in this conversation.",
    "authz.not_readable": "You don't have access to this conversation.",
    "rt.read_revoked": "You no longer have access to this conversation."
};

/** A room nobody in it can be written to: the box's own line, and a late refusal's. It never says why. */
export const unavailableSentence = "You can't send messages here.";

/** The refusal of a direct message whose people cannot be written to. */
export const unavailableCode = "authz.dm_unavailable";

/** The refusals that say the whole chat is closed, and the gate the page stops at for each. */
const closedGates: Record<string, string> = {
    "rpc.chat_ended": "chat_ended",
    "rpc.chat_off": "chat_off"
};

/**
 * The gate a refusal closes the whole page at. A closed chat refuses every call alike, so no place
 * says it of its own ask: the page ends, and one screen says it.
 *
 * @param code The refusal's code.
 *
 * @returns The gate, or null for every other refusal.
 */
export function closedGateOf(code: string): string | null {
    return closedGates[code] ?? null;
}

/** What a failure that may be the connection says, where the owner's check found chat reached. */
const troubleSentence = "Chat is having trouble right now.";

/**
 * The client's own words beside a Try again for the failures another try can pass. The server's
 * sentence for these already asks the person to try again, which the button beside it does, so it
 * is kept for where the sentence stands alone.
 */
const besideRetryWords: Record<string, string> = {
    "rpc.rate_limited": "You're sending messages too quickly.",
    "rpc.terms_needed": "Agree to the chat terms before you write.",
    "rpc.system_author_missing": "Chat is still being set up for this organization.",
    "authz.join_required": "Join this channel to post."
};

/**
 * The client's own words for refusals of reporting and removing, said where the server sent none,
 * so a refusal of a moderator's act always says what happened rather than that something went wrong.
 */
const refusalTexts: Record<string, string> = {
    "rpc.not_reportable": "This can't be reported.",
    "rpc.not_removable": "This message can't be removed.",
    "authz.not_moderator": "Only chat moderators can remove messages."
};

/**
 * Whether no later ask of the same can pass: the contract's final refusals, and an ended session,
 * which needs the page refreshed. The one rule every place asks before it offers Try again, and
 * the one a send asks before it ends its message.
 *
 * @param error The classified failure.
 *
 * @returns True when asking again can only be refused again.
 */
export function isRefusedForGood(error: ChatError): boolean {
    return finalRefusalCodes.has(error.code) || error.severity === "session";
}

/**
 * Whether the service refused the ask because it is closed to changes. Read only and maintenance
 * refuse every change until the service opens, which its banner says, so no Try again helps until
 * then; the ask itself is not wrong, and passes once it opens.
 *
 * @param error The classified failure.
 *
 * @returns True for read only and maintenance.
 */
function isServiceClosed(error: ChatError): boolean {
    return error.code === "rpc.read_only" || error.code === "rpc.maintenance";
}

/**
 * A failure of a call that was answered, in words. A failure another try can pass says the
 * server's sentence alone, which may ask to try again, and the client's own beside the Try again
 * that asks it; any other says the server's sentence in both, or the client's where it sent none.
 *
 * @param error The classified failure.
 *
 * @returns The words.
 */
function answeredWords(error: ChatError): FailureWords {
    // A direct message or group conversation is never called a channel; a room of unknown kind
    // keeps the channel's wording, which is what most rooms are.
    const isConversation = error.roomKind === "person" || error.roomKind === "group";
    const conversationSentence = isConversation ? conversationTexts[error.code] : undefined;
    if (conversationSentence) {
        return finalWords(conversationSentence);
    }

    if (error.code === unavailableCode) {
        return finalWords(unavailableSentence);
    }

    if (error.code === "rt.read_revoked") {
        return finalWords("You no longer have access to this channel.");
    }

    if (error.severity === "session") {
        return finalWords("Your chat session has ended. Refresh the page to continue.");
    }

    // the server's words, else the client's own for a refusal it words itself
    const sentence = isSentence(error.text, error.code) ? error.text : refusalTexts[error.code] ?? null;
    if (!isServiceClosed(error) && !isRefusedForGood(error)) {
        // A failure that may be the connection, which the owner's check found reached, had trouble
        // on chat's side; the last resort is kept for an answered code this client has no words for.
        const words = failedWords(isConnectionCause(error) ? troubleSentence : besideRetryWords[error.code] ?? refusalTexts[error.code] ?? wentWrong);
        return sentence ? { ...words, alone: sentence } : words;
    }

    if (sentence) {
        return finalWords(sentence);
    }

    if (error.code === "rpc.read_only") {
        return finalWords(readOnlySentence);
    }

    if (error.code === "rpc.maintenance") {
        return finalWords(maintenanceSentence);
    }

    return finalWords(error.severity === "permission" ? noAccess : wentWrong);
}

/**
 * What a refusal says away from the room it met, as in a toast or the Forward dialog, where "here"
 * would name another place: the server's own sentence, beside the names its caller gives.
 *
 * @param error The classified failure.
 *
 * @returns The sentence.
 */
export function messageElsewhere(error: ChatError): string {
    if (error.code !== unavailableCode) {
        return messageForError(error);
    }

    return isSentence(error.text, error.code) ? error.text : noAccess;
}

/**
 * Whether a refusal reached the person with no words of its own: neither this client nor the
 * server had a sentence for its code, so all they read is that something went wrong. That is a
 * code the platform added after this release without a sentence, which it is told about.
 *
 * @param error The classified failure.
 *
 * @returns True when the person was shown only the client's last-resort words.
 */
export function isUnworded(error: ChatError): boolean {
    // A failure the client could not read, one that may be the connection, or a call its caller
    // gave up, has no code to name; the last-resort words are the right ones for it.
    if (error.code.endsWith(".unknown") || isConnectionCause(error) || error.code === "rpc.given_up" || isSentence(error.text, error.code)) {
        return false;
    }

    // Beside a Try again, or alone where none is offered, the last-resort words are the same.
    const words = answeredWords(error);
    return words.besideRetry === wentWrong || words.besideRetry === noAccess;
}

/**
 * Whether a refusal is told to the platform's problem report, the one rule every place that reports
 * a refusal asks: a code this release has no words for, or a request the platform could not read,
 * which is this client out of step with the contract whatever sentence came with it.
 *
 * @param error The classified failure.
 *
 * @returns True when the platform is told the refusal's code.
 */
export function isReportedRefusal(error: ChatError): boolean {
    return error.code === "rpc.bad_request" || isUnworded(error);
}

/**
 * A failure in words, wherever it is told: what the call was answered with. Whether chat reaches
 * its server is the connection owner's to say, never a place's, so words for a failure that may
 * be the connection carry it, and wherever they are drawn or said holds them back while the
 * owner's state explains it.
 *
 * @param error The classified failure.
 *
 * @returns The words.
 */
export function failureWords(error: ChatError): FailureWords {
    return isConnectionCause(error) ? { ...answeredWords(error), connectionError: error } : answeredWords(error);
}

/**
 * A place's own words for a failure that another try can pass, as "Couldn't save.": alone, it
 * also asks the person to try again in a moment.
 *
 * The chat's one voice for such a failure: "Couldn't <do> <thing>." as a sentence, with its full
 * stop, so the words read whole beside Try again or before the moment's wait. An empty state's
 * title is a phrase without one ("Couldn't load members"), and anything unforeseen falls back to
 * "Something went wrong in chat."
 *
 * @param whatFailed What failed, in a sentence that does not ask anything.
 *
 * @returns The words.
 */
export function failedWords(whatFailed: string): FailureWords {
    return { alone: `${whatFailed} ${tryAgainLater}`, besideRetry: whatFailed, canRetry: true };
}

/**
 * A search for people that failed, as New message and Add people both say it in the list the
 * search would have filled, so the one people picker never speaks with two voices.
 */
export const peopleSearchFailed: FailureWords = failedWords("Couldn't search people.");

/**
 * A refusal that another try would only meet again, in the words given, with no Try again.
 *
 * @param sentence Why it was refused.
 *
 * @returns The words.
 */
export function finalWords(sentence: string): FailureWords {
    return { alone: sentence, besideRetry: sentence, canRetry: false };
}

/** A sign-out of Rock everywhere that Rock did not confirm, as Settings and the chat under it both say it. */
export const appSignOutFailed = "Couldn't sign you out of Rock everywhere.";

/**
 * What a place says for its failure: its own words, as "Couldn't load files.", for a failure that
 * may be the connection when the owner's check found chat reached, since nothing answered with a
 * reason; the server's or the client's words for any failure that was answered.
 *
 * @param error The classified failure.
 * @param failed The place's own words for what failed.
 *
 * @returns The sentence.
 */
export function placeSentence(error: ChatError, failed: string): string {
    return isConnectionCause(error) && !isSentence(error.text, error.code) ? failed : messageForError(error);
}

/**
 * What a failure held back while chat could not be reached says once it can: words that name what
 * failed stay, and those that only say chat has trouble, which it no longer has, give way to one
 * sentence that is true by then.
 *
 * @param words What the failure would have said as it happened.
 *
 * @returns The sentence.
 */
export function wordsOnceBack(words: string): string {
    return words === failedWords(troubleSentence).alone ? "Something you did while chat was offline wasn't saved. Try it again." : words;
}

/**
 * Which failure this is to the person: its code and the sentence they are shown. Two failures
 * under one code that read differently, as two refused messages or a lost read from a channel and
 * one from a conversation, are each told and each closed on their own; the same one twice is one.
 *
 * @param error The classified failure.
 *
 * @returns The key the shell and the toast both match a failure by.
 */
export function errorKey(error: ChatError): string {
    return `${error.code} ${messageForError(error)}`;
}

/**
 * Takes back what was said of a lost read once its room can be read again.
 *
 * @param state The failures being told and the rooms lost, both changed in place.
 * @param isReadable Whether a room is one the person can read now.
 */
export function endLostReads({ errors, lostRooms }: { errors: ChatError[], lostRooms: string[] }, isReadable: (channelId: string) => boolean): void {
    for (let index = errors.length - 1; index >= 0; index--) {
        const { code, channelId } = errors[index];
        if (code === "rt.read_revoked" && channelId && isReadable(channelId)) {
            errors.splice(index, 1);
        }
    }
    lostRooms.splice(0, lostRooms.length, ...lostRooms.filter(channelId => !isReadable(channelId)));
}

/**
 * Classifies a failed call to one of the block's own actions on the Rock server.
 *
 * @param statusCode The HTTP status the action returned.
 *
 * @returns The code and severity.
 */
export function classifyActionFailure(statusCode: number): ChatError {
    // Rock answers 401 when the person's Rock sign-in has ended. No chat token can fix that,
    // so the person is asked to sign in again rather than the shell retrying.
    if (statusCode === 401) {
        return { code: "door.sign_in_required", severity: "session" };
    }

    if (statusCode === 403) {
        return { code: "door.forbidden", severity: "permission" };
    }

    return { code: "door.unknown", severity: "unknown" };
}

/** The realtime client's statuses for a channel that is no longer joined. */
const realtimeCodes: Record<string, string> = {
    CHANNEL_ERROR: "rt.channel_error",
    TIMED_OUT: "rt.timed_out",
    CLOSED: "rt.closed"
};

/**
 * Classifies a live channel's status once it is no longer joined.
 *
 * @param status The status the realtime client reported.
 *
 * @returns The code and severity.
 */
export function classifyRealtimeStatus(status: string): ChatError {
    const code = realtimeCodes[status];

    // A dropped live channel never stops the shell: history still works, and the next
    // confirmed join fetches what was missed.
    return code ? { code, severity: "degraded" } : { code: "rt.unknown", severity: "unknown" };
}

/**
 * Realtime's words for each way it refuses or closes a channel, as v2.130.0 sends them, first
 * match wins. Realtime prefixes most with a name of its own ("Unauthorized: ..."), so each is
 * matched anywhere in the message. Quota refusals drop the whole socket, not one channel, so they
 * carry their own severity: retrying them at once is what keeps a project over its limits.
 */
const realtimeMessages: Array<{ words: string, code: string, severity: ChatError["severity"] }> = [
    { words: "Token has expired", code: "rt.token_expired", severity: "session" },
    { words: "not a valid JWT", code: "rt.token_invalid", severity: "session" },
    { words: "Failed to validate JWT signature", code: "rt.token_invalid", severity: "session" },
    { words: "Fields `role` and `exp` are required in JWT", code: "rt.token_invalid", severity: "session" },
    { words: "Token expiration time is invalid", code: "rt.token_invalid", severity: "session" },
    { words: "Too many joins per second", code: "rt.too_many_joins", severity: "quota" },
    // a socket that joins too often, as a rejoin loop would, refused on that socket alone
    { words: "Too many joins on this socket", code: "rt.too_many_joins", severity: "quota" },
    { words: "Too many connected users", code: "rt.too_many_connections", severity: "quota" },
    { words: "Too many channels", code: "rt.too_many_channels", severity: "quota" },
    { words: "Too many messages per second", code: "rt.too_many_messages", severity: "quota" },
    { words: "Please increase your connection pool size", code: "rt.pool_exhausted", severity: "quota" },
    { words: "unable to connect to the project database", code: "rt.database_unavailable", severity: "degraded" },
    { words: "Database can't accept more connections", code: "rt.database_unavailable", severity: "degraded" },
    { words: "Too many database connections attempts", code: "rt.database_unavailable", severity: "degraded" },
    { words: "Query was cancelled", code: "rt.database_unavailable", severity: "degraded" },
    { words: "initializing the project connection", code: "rt.database_unavailable", severity: "degraded" },
    { words: "Node request timeout", code: "rt.database_unavailable", severity: "degraded" },
    { words: "Realtime is restarting", code: "rt.restarting", severity: "degraded" }
];

/**
 * How the client library words a socket that closed or failed, as supabase-js 2.x reports it on
 * every joined topic at once. These are not Realtime's words about the person's access but a lost
 * connection, which the next join heals. A close carrying any other reason is the server's own
 * words, left to the classification above or taken as unknown.
 */
const lostConnectionWords = [/^socket closed: \d+( \(network lost\))?$/, /^channel error: transport failure$/, /^channel error: connection lost$/];

/**
 * Classifies the words Realtime closes or refuses a channel with.
 *
 * @param message The message Realtime sent.
 * @param wasJoined True when the channel had been joined before this arrived.
 *
 * @returns The code and severity.
 */
export function classifyRealtimeMessage(message: string, wasJoined: boolean): ChatError {
    // Realtime words a read revoked from a joined channel exactly as it words a refused join, so
    // only whether the channel had been joined tells the two apart.
    if (message.includes("You do not have permissions to read from this Channel topic")) {
        return { code: wasJoined ? "rt.read_revoked" : "rt.not_readable", severity: "permission" };
    }

    const known = realtimeMessages.find(m => message.includes(m.words));
    if (known) {
        return { code: known.code, severity: known.severity };
    }

    // Checked after Realtime's own words, which a socket's close reason can carry. Taken for
    // unknown words, a lost connection would mint a token and read the sidebar while nothing can
    // be heard live, ahead of the rejoin's own read.
    if (lostConnectionWords.some(words => words.test(message))) {
        return classifyRealtimeStatus("CHANNEL_ERROR");
    }

    return { code: "rt.unknown", severity: "unknown" };
}
