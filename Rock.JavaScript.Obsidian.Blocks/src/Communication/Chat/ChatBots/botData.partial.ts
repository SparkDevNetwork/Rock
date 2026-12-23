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
// The Chat Bots page's one way to the server. Each request is one block action on the page's own
// block, named for what it does, with the bot named by its key; the block checks the reader's
// rights on the bot and makes the chat's call with the sync credential, so the page never holds a
// session as the bot and never talks to chat directly. An answer is its value or the reason it was
// refused, in the server's own words.

import { InvokeBlockActionFunc } from "@Obsidian/Types/Utility/block";
import { ListItemBag } from "@Obsidian/ViewModels/Utility/listItemBag";
import type { PickerEmoji } from "../ChatShell/components/emojiPicker.partial.obs";
import { WallTime } from "../ChatShell/sendLater.partial";
import { ChatError, MentionPerson, RoomPick } from "../ChatShell/types.partial";
import { BotAnswer, BotDetail, BotFacts, BotPost, ChatBot, PlannedPost } from "./types.partial";

/** Uploads one file as Rock's binary file of the type named, as Rock's own uploader does. */
export type PhotoUpload = (file: File, binaryFileTypeGuid: string) => Promise<ListItemBag>;

/** What the page asks of the server. */
export type BotData = {
    /**
     * The bot, its newest posts, who may post as it and the workflows posting as it, in one
     * answer; given the cursor a page carried, the same answer with the page of posts before it.
     */
    openBot(botIdKey: string, cursor?: number): Promise<BotAnswer<BotDetail>>;

    /** The channels the reader could post in themselves, which are the only ones they may post in as the bot. */
    channels(botIdKey: string): Promise<BotAnswer<RoomPick[]>>;

    /** The people the reader may mention as the bot in the channel, for what was typed; nobody where the room hides its members. */
    mentionable(botIdKey: string, channelId: string, query: string): Promise<BotAnswer<MentionPerson[]>>;

    /** The church's emoji in the picker's order, the list chat gives its people, read under the bot's rights. */
    emojis(botIdKey: string): Promise<BotAnswer<PickerEmoji[]>>;

    /**
     * Posts as the bot in the channel at once, under the reader's own right to post there. The
     * post as members see it, or null where Rock made it but could not read it back.
     */
    postNow(botIdKey: string, channelId: string, body: string): Promise<BotAnswer<BotPost | null>>;

    /** Changes a post's words: the post as edited, or null where Rock made the edit but could not read it back. */
    editPost(botIdKey: string, messageId: number, body: string): Promise<BotAnswer<BotPost | null>>;

    removePost(botIdKey: string, messageId: number): Promise<BotAnswer<null>>;

    /**
     * Schedules a post as the bot, at a time on the church's wall clock, under the id the page made
     * for it. An id already taken is answered as the first was, whatever the words then.
     */
    schedule(botIdKey: string, scheduledId: string, planned: PlannedPost): Promise<BotAnswer<string>>;

    /**
     * Changes a scheduled post's words, and its time where one is given, unless it has changed since
     * the revision named; the reader becomes the one it posts for.
     */
    editScheduled(botIdKey: string, scheduledId: string, revision: number, body: string, at?: WallTime): Promise<BotAnswer<string>>;

    /** Takes a scheduled post out of the queue, unless it has changed since the revision named. */
    cancelScheduled(botIdKey: string, scheduledId: string, revision: number): Promise<BotAnswer<string>>;

    /** Makes a bot when no key is given, otherwise saves the bot's three facts. */
    saveBot(botIdKey: string | null, facts: BotFacts): Promise<BotAnswer<ChatBot>>;

    setActive(botIdKey: string, isActive: boolean): Promise<BotAnswer<ChatBot>>;

    /** Uploads a photo for the dialog, answering its file. */
    uploadPhoto(file: File): Promise<BotAnswer<string>>;
};

/** What the page says when a request has no reason of the server's to show. */
const unreachable = "Chat could not be reached. Try again in a few minutes.";

/** What the page says of a post or an edit that went out and was never answered, as the server says it. */
export const postLost = "We could not tell whether that went through. Look at the posts above before trying again.";

/** The same of a scheduled post, for what the request would have done to it. */
const queueLost = (done: string): string => `We could not tell whether it was ${done}. Look under Coming up before trying again.`;

/** What the page says where nobody can tell whether a post was scheduled. */
export const scheduleLost = queueLost("scheduled");

/**
 * A refusal as chat's editor shows one, in the server's own words.
 *
 * @param reason Why the save was refused.
 *
 * @returns The refusal.
 */
export function editorRefusal(reason: string): ChatError {
    return { code: "bot.refused", severity: "permission", text: reason };
}

/**
 * Builds the page's requests over the block's actions.
 *
 * @param invoke The block's action call, as Rock provides it.
 * @param upload Rock's binary file upload.
 * @param photoFileTypeGuid The binary file type a bot's photo is kept as, from the page's settings.
 *
 * @returns The page's requests.
 */
export function createBotData(invoke: InvokeBlockActionFunc, upload: PhotoUpload, photoFileTypeGuid: string = ""): BotData {
    /** One block action, its answer read as a value or the server's reason. */
    async function ask<T>(action: string, payload: Record<string, unknown>): Promise<BotAnswer<T>> {
        try {
            const result = await invoke<T>(action, payload);
            if (result.isSuccess) {
                return { isOk: true, value: result.data as T };
            }

            return { isOk: false, reason: result.errorMessage || unreachable };
        }
        catch {
            return { isOk: false, reason: unreachable };
        }
    }

    /**
     * A write the person is told of where its answer was lost. No status, or a server's own failure,
     * says nothing of what was done, so it is unsure; the block's own word that chat's answer was
     * lost is a gateway's timeout, with its sentence. It is never asked again here.
     */
    async function askOnce<T>(action: string, payload: Record<string, unknown>, lost: string): Promise<BotAnswer<T>> {
        try {
            const result = await invoke<T>(action, payload);
            if (result.isSuccess) {
                return { isOk: true, value: result.data as T };
            }

            if (result.statusCode === 409) {
                return { isOk: false, reason: result.errorMessage || unreachable, isChanged: true };
            }
            if (result.statusCode === 0 || result.statusCode >= 500) {
                return { isOk: false, reason: result.statusCode === 504 && result.errorMessage || lost, isUnsure: true };
            }

            return { isOk: false, reason: result.errorMessage || unreachable };
        }
        catch {
            return { isOk: false, reason: lost, isUnsure: true };
        }
    }

    return {
        openBot: (botIdKey, cursor) => ask<BotDetail>("OpenBot", cursor === undefined ? { botIdKey } : { botIdKey, cursor }),
        channels: botIdKey => ask<RoomPick[]>("GetChannels", { botIdKey }),
        mentionable: (botIdKey, channelId, query) => ask<MentionPerson[]>("GetMentionable", { botIdKey, channelId, query }),
        emojis: botIdKey => ask<PickerEmoji[]>("GetEmojis", { botIdKey }),
        postNow: (botIdKey, channelId, body) => askOnce<BotPost | null>("PostNow", { botIdKey, channelId, body }, postLost),
        editPost: (botIdKey, messageId, body) => askOnce<BotPost | null>("EditPost", { botIdKey, messageId, body }, postLost),
        removePost: (botIdKey, messageId) => ask<null>("RemovePost", { botIdKey, messageId }),
        schedule: (botIdKey, scheduledId, planned) => askOnce<string>("SchedulePost", { botIdKey, scheduledId, ...planned }, scheduleLost),
        editScheduled: (botIdKey, scheduledId, revision, body, at) => askOnce<string>("EditScheduledPost", at === undefined ? { botIdKey, scheduledId, revision, body } : { botIdKey, scheduledId, revision, body, at }, queueLost("changed")),
        cancelScheduled: (botIdKey, scheduledId, revision) => askOnce<string>("CancelScheduledPost", { botIdKey, scheduledId, revision }, queueLost("canceled")),
        saveBot: (botIdKey, facts) => ask<ChatBot>("SaveBot", { botIdKey, name: facts.name, description: facts.description, isPhotoChanged: facts.isPhotoChanged, photoFileGuid: facts.photoFileGuid }),
        setActive: (botIdKey, isActive) => ask<ChatBot>("SetActive", { botIdKey, isActive }),

        async uploadPhoto(file: File): Promise<BotAnswer<string>> {
            try {
                const bag = await upload(file, photoFileTypeGuid);
                return bag.value ? { isOk: true, value: bag.value } : { isOk: false, reason: "The photo could not be uploaded. Try another one." };
            }
            catch {
                return { isOk: false, reason: "The photo could not be uploaded. Try another one." };
            }
        }
    };
}
