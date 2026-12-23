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
// What a person's own AI does and prepares, said in chat's words. The platform answers facts, who can
// read a message and what was done; every sentence about them is written here.
import { AiActivity, AiApp, AiMessage } from "./aiCalls.partial";
import { shortDate, startOfDay } from "./feedLayout.partial";
import { laterWords, wallTimeOf } from "./sendLater.partial";

const minuteMs = 60_000;
const hourMs = 60 * minuteMs;

const plural = (count: number, one: string): string => `${count.toLocaleString()} ${count === 1 ? one : `${one}s`}`;

/** Why a message can't be sent any more: its strip's heading, and the line under it. */
export type EndedWords = { title: string, detail: string };

/** The platform holds it no more: discarded, run out, or its switch turned off. */
export const goneWords: EndedWords = { title: "This message is no longer available", detail: "Ask your AI to prepare it again." };

/** Another window sent it, or a try whose answer was lost, and the words here are others. */
export const sentWords: EndedWords = { title: "This message was already sent", detail: "Your last changes didn't go with it." };

/**
 * Its conversation takes no messages from the person.
 *
 * @param reason The conversation's own sentence for why.
 *
 * @returns The words.
 */
export function closedWords(reason: string): EndedWords {
    return { title: "This message can't be sent", detail: reason };
}

/**
 * The same said where there is no strip on screen to say it.
 *
 * @param words The strip's words.
 *
 * @returns The sentences.
 */
export function endedSentence(words: EndedWords): string {
    return `${words.title}. ${words.detail}`;
}

/** Why no file and no time goes with one: its greyed controls say it, and a file dropped on it. */
export const wordsOnly = "Only words can go with this message.";

/**
 * How long ago something was, as it reads inside a sentence.
 *
 * @param at The moment.
 * @param now The time now.
 *
 * @returns Such as "just now", "2 minutes ago", "yesterday" or "on Dec 3".
 */
export function agoWords(at: Date, now: Date): string {
    const past = now.getTime() - at.getTime();
    if (past < minuteMs) {
        return "just now";
    }
    if (past < hourMs) {
        return `${plural(Math.floor(past / minuteMs), "minute")} ago`;
    }
    if (startOfDay(at).getTime() === startOfDay(now).getTime()) {
        return `${plural(Math.floor(past / hourMs), "hour")} ago`;
    }

    const yesterday = new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1);
    return startOfDay(at).getTime() === yesterday.getTime() ? "yesterday" : `on ${shortDate(at, now)}`;
}

/**
 * Whom the prepared message is for, as the line in the list and the strip head it.
 *
 * @param message The message.
 *
 * @returns The words.
 */
export function readyTitle(message: AiMessage): string {
    return `Ready to send to ${message.conversationName}`;
}

/**
 * Who can read the message once it is sent.
 *
 * @param message The message.
 * @param firstName What the one person it is for goes by, where that is known.
 *
 * @returns The sentence.
 */
export function audienceWords(message: AiMessage, firstName: string | null): string {
    const { audience } = message;
    if (audience.kind === "public") {
        return "Anyone in your organization can read it.";
    }
    if (audience.kind === "person") {
        return `Only ${firstName || message.conversationName} will see it.`;
    }
    return audience.count === null ? "The members of this channel can read it." : `${plural(audience.count, "member")} can read it.`;
}

/**
 * An app's line in Settings: when it was allowed and last used.
 *
 * @param app The app.
 * @param now The time now.
 *
 * @returns The line.
 */
export function appLine(app: AiApp, now: Date): string {
    const allowed = app.allowedAt ? `Allowed ${laterWords(wallTimeOf(new Date(app.allowedAt)), wallTimeOf(now))}. ` : "";
    return `${allowed}${app.lastUsedAt ? `Last used ${agoWords(new Date(app.lastUsedAt), now)}` : "Not used yet"}`;
}

/**
 * What the AI did, without a word of what it read or wrote.
 *
 * @param row The activity.
 *
 * @returns The row's title.
 */
export function activityTitle(row: AiActivity): string {
    switch (row.kind) {
        case "listed_unread": return "Listed your unread conversations";
        case "read_messages": return row.conversationName ? `Read ${row.conversationName}` : "Read messages";
        case "searched_messages": return row.conversationName ? `Searched ${row.conversationName}` : "Searched messages";
        case "searched_conversations": return "Searched conversations";
        case "prepared_message": return row.conversationName ? `Prepared a message to ${row.conversationName}` : "Prepared a message";
        // a kind a newer platform added
        default: return "Used chat";
    }
}

/**
 * Which app did it, and what came of it.
 *
 * @param row The activity.
 *
 * @returns The row's second line.
 */
export function activityLine(row: AiActivity): string {
    const outcomes: Partial<Record<AiActivity["outcome"], string>> = {
        refused: "Not allowed",
        waiting: "Waiting for you",
        sent: "You sent it",
        discarded: "You discarded it",
        replaced: "A newer one took its place",
        expired: "Not sent in time"
    };
    let outcome = outcomes[row.outcome];
    // The count is of every message the AI was given: what a search found, and what stands around it.
    // A list of conversations gave none where it only named them.
    const isAboutMessages = row.kind === "read_messages" || row.kind === "searched_messages";
    if (row.outcome === "completed" && row.messageCount !== null && (isAboutMessages || row.messageCount > 0)) {
        // No name is no conversation asked for, or one the person no longer sees.
        const from = !row.conversationName && row.messageCount > 1 ? ", from one or more conversations" : "";
        outcome = `${plural(row.messageCount, "message")} read${from}`;
    }
    return outcome ? `${row.appName}. ${outcome}` : row.appName;
}
