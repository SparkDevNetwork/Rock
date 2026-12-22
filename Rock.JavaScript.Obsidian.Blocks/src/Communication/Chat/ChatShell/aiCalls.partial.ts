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
// The one place that talks to the platform about a person's own AI: what they allow it, what it did,
// and the message it prepared. Everything else in chat reads the shapes here, so a name or a field of
// the platform's changes in this file alone.
import { CallResult } from "./platformCall.partial";
import { ChatError } from "./types.partial";

/** An app outside Rock that the person let use their chat. */
export type AiApp = {
    id: string;
    name: string;
    allowedAt: string | null;
    lastUsedAt: string | null;
};

/** What the person allows their AI, as the platform keeps it. */
export type AiSettings = {
    isOn: boolean;

    /** Whether apps outside Rock may read direct messages, group messages and private channels. */
    isPrivateAllowed: boolean;

    apps: AiApp[];

    /** How many things the person's AI did since the time asked from; null where none was named. */
    activityCount: number | null;
};

/** One of the person's two switches. */
export type AiSettingKey = "isOn" | "isPrivateAllowed";

/** What the AI did: never the words it read or wrote. */
export type AiActivityKind = "listed_unread" | "read_messages" | "searched_messages" | "searched_conversations" | "prepared_message";

/** How it went; the last six are a prepared message's alone. */
export type AiActivityOutcome = "started" | "completed" | "refused" | "waiting" | "sent" | "discarded" | "replaced" | "expired";

export type AiActivity = {
    id: string;
    at: string;
    kind: AiActivityKind;
    outcome: AiActivityOutcome;
    appName: string;
    conversationName: string | null;
    messageCount: number | null;
};

/** Who can read a message once it is sent: anyone at the church, a room's members, or one person. */
export type AiAudience =
    | { kind: "public" }
    /** How many are in the room, the person included; null where the room hides its members from them. */
    | { kind: "members", count: number | null }
    | { kind: "person" };

/** A message the person's AI prepared. It has no words until the person opens it. */
export type AiMessage = {
    /** Its id, which is also the key it is sent under, so it can only ever be posted once. */
    id: string;

    appName: string;

    /** The room's name, or the person's in a direct message. */
    conversationName: string;

    /** The conversation it is for, or null while the person has none with its recipient. */
    channelId: string | null;

    /** The thread it answers, or null. */
    rootId: number | null;

    /** The one person it is for, by alias, where there is no conversation yet. */
    recipientId: string | null;

    audience: AiAudience;
    preparedAt: string;

    /** When it goes if it is not opened, on the platform's clock; null once opened. */
    expiresAt: string | null;

    text: string | null;
};

/** The message the person opened and the newer one waiting beside it; neither while their switch is off. */
export type AiMessages = { isOn: boolean, opened: AiMessage | null, waiting: AiMessage | null };

export type AiAnswer<T> = { ok: true, data: T } | { ok: false, error: ChatError };

export type AiCalls = {
    /** What the person allows, with how many things their AI did since a time. */
    settings: (countFrom: string) => Promise<AiAnswer<AiSettings>>;
    save: (setting: AiSettingKey, value: boolean) => Promise<AiAnswer<AiSettings>>;
    disconnect: (appId: string) => Promise<AiAnswer<AiSettings>>;

    /** A page of what the AI did, the newest first, from before the row given. */
    activity: (before: AiActivity | null) => Promise<AiAnswer<{ rows: AiActivity[], hasMore: boolean }>>;

    messages: () => Promise<AiAnswer<AiMessages>>;

    /** Opens the waiting message: its words come back, and its time stops. */
    open: (id: string) => Promise<AiAnswer<AiMessages>>;
    discard: (id: string) => Promise<AiAnswer<AiMessages>>;
};

/** Refused: the message is not there any more. */
export const aiGoneCode = "rpc.ai_message_gone";

/** The call that sends the message, which the platform refuses once it holds the message no more. */
export const aiSendCall = "chat_ai_send_message";

/**
 * What that call takes, by the names the wire contract gives.
 *
 * @param id The message's id, which it is posted under.
 * @param channelId The conversation it goes to.
 * @param body Its words, as the person changed them.
 * @param rootId The thread it answers, or null.
 * @param clientId The page it is sent from, or null once chat stopped.
 *
 * @returns The arguments.
 */
export function aiSendArgs(id: string, channelId: string, body: string, rootId: number | null, clientId: string | null): Record<string, unknown> {
    return { p_id: id, p_channel_id: channelId, p_body: body, p_parent_id: rootId, p_client: clientId };
}

/** Refused: the message opened before is still open. */
export const aiFinishFirstCode = "rpc.ai_finish_first";

type Wire = Record<string, unknown>;

const words = (value: unknown): string | null => typeof value === "string" && value !== "" ? value : null;
const number = (value: unknown): number | null => typeof value === "number" ? value : null;
const list = (value: unknown): Wire[] => Array.isArray(value) ? value.filter((one): one is Wire => !!one && typeof one === "object") : [];
const record = (value: unknown): Wire | null => value && typeof value === "object" ? value as Wire : null;

function readSettings(data: unknown): AiSettings {
    const wire = record(data) ?? {};
    return {
        isOn: wire.is_on === true,
        isPrivateAllowed: wire.is_private_allowed === true,
        apps: list(wire.apps).map(app => ({
            id: String(app.app_id ?? ""),
            name: words(app.name) ?? "An app",
            allowedAt: words(app.allowed_at),
            lastUsedAt: words(app.last_used_at)
        })),
        activityCount: number(wire.activity_count)
    };
}

function readAudience(value: unknown): AiAudience {
    const wire = record(value);
    if (wire?.kind === "public" || wire?.kind === "person") {
        return { kind: wire.kind };
    }
    return { kind: "members", count: number(wire?.member_count) };
}

function readMessage(value: unknown): AiMessage | null {
    const wire = record(value);
    const id = words(wire?.id);
    if (!wire || !id) {
        return null;
    }

    return {
        id: id.toLowerCase(),
        appName: words(wire.app_name) ?? "your AI",
        conversationName: words(wire.name) ?? "",
        channelId: words(wire.channel_id)?.toLowerCase() ?? null,
        rootId: number(wire.parent_id),
        recipientId: words(wire.person_alias_guid)?.toLowerCase() ?? null,
        audience: readAudience(wire.audience),
        preparedAt: words(wire.prepared_at) ?? "",
        expiresAt: words(wire.expires_at),
        // the box makes a plain space of a no-break one, and the words are compared with the box's
        text: words(wire.body)?.replace(/\u00a0/g, " ") ?? null
    };
}

function readMessages(data: unknown): AiMessages {
    const wire = record(data);
    return { isOn: wire?.is_on === true, opened: readMessage(wire?.opened), waiting: readMessage(wire?.waiting) };
}

function readActivity(data: unknown): { rows: AiActivity[], hasMore: boolean } {
    const wire = record(data);
    return {
        rows: list(wire?.items).map(item => ({
            id: String(item.id ?? ""),
            at: words(item.at) ?? "",
            kind: item.kind as AiActivityKind,
            outcome: item.outcome as AiActivityOutcome,
            appName: words(item.app_name) ?? "",
            conversationName: words(item.name),
            messageCount: number(item.message_count)
        })),
        hasMore: wire?.has_more === true
    };
}

/**
 * Creates the calls.
 *
 * @param call The shell's one call path.
 *
 * @returns The calls, each answering chat's own shapes.
 */
export function createAiCalls(call: (name: string, args: Record<string, unknown>) => Promise<CallResult>): AiCalls {
    async function ask<T>(name: string, args: Record<string, unknown>, read: (data: unknown) => T): Promise<AiAnswer<T>> {
        const result = await call(name, args);
        return result.ok ? { ok: true, data: read(result.data) } : { ok: false, error: result.error };
    }

    return {
        settings: countFrom => ask("chat_ai_get_settings", { p_count_from: countFrom }, readSettings),
        save: (setting, value) => ask("chat_ai_save_settings", {
            p_is_on: setting === "isOn" ? value : null,
            p_is_private_allowed: setting === "isPrivateAllowed" ? value : null
        }, readSettings),
        disconnect: appId => ask("chat_ai_disconnect_app", { p_app_id: appId }, readSettings),
        activity: before => ask("chat_ai_list_activity", { p_before_at: before?.at ?? null, p_before_id: before?.id ?? null }, readActivity),
        messages: () => ask("chat_ai_get_message", {}, readMessages),
        open: id => ask("chat_ai_open_message", { p_id: id }, readMessages),
        discard: id => ask("chat_ai_discard_message", { p_id: id }, readMessages)
    };
}
