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
// The shapes the Chat Bots page's specs are given: a bot, a post of its, a scheduled post and the
// answer the page opens a bot with, as its block sends them.
/* eslint-disable @typescript-eslint/naming-convention */
import { BotDetail, BotPost, ChatBot, QueuedPost } from "../../../../src/Communication/Chat/ChatBots/types.partial";
import { RoomPick } from "../../../../src/Communication/Chat/ChatShell/types.partial";
import { pageRow } from "../ChatShell/messageShapes";

const chipAlias = "b0000001-0000-4000-8000-000000000000";

export const prayer: RoomPick = { channel_id: "ch-prayer", name: "Prayer Requests", is_public: true, icon_url: null };

export function bot(idKey: string, name: string, extra: Partial<ChatBot> = {}): ChatBot {
    return { idKey, name, photoUrl: null, description: `${name}'s description`, isActive: true, canPost: true, canEdit: true, lastPostAt: null, lastPostPreview: null, ...extra };
}

export function post(id: number, body: string): BotPost {
    return {
        message: pageRow({ id, sender: chipAlias, body, createdAt: new Date().toISOString() }, { is_own: false, sender_nick_name: "", sender_last_name: "Chip" }),
        channel: prayer,
        poster: { kind: "person", name: "Ted Decker" }
    };
}

/** A scheduled post; its id stands for the uuid the page that scheduled it made. */
export function queued(id: string, at: string, extra: Partial<QueuedPost> = {}): QueuedPost {
    return { id, revision: 1, channel: prayer, body: `Scheduled ${id}`, pieces: null, at, scheduledBy: "Ted Decker", notPostedReason: null, canEdit: true, ...extra };
}

export function detail(theBot: ChatBot, posts: BotPost[] = [], extra: Partial<BotDetail> = {}): BotDetail {
    return { bot: theBot, posts, posterNames: ["Staff", "Chat Administrators"], securityEntityTypeIdKey: "et1", workflows: [], ...extra };
}

/** A block action's answer that says it was done. */
export const ok = (data: unknown): unknown => ({ isSuccess: true, data, errorMessage: null, statusCode: 200 });

/** One that says it was refused, in the server's words. */
export const refused = (errorMessage: string | null, statusCode = 400): unknown => ({ isSuccess: false, data: null, errorMessage, statusCode });
