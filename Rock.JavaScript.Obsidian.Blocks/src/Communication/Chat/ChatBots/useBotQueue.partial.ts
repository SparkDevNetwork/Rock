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
// Changing and canceling what is scheduled as the open bot. The server keeps the queue, so an
// answer is followed by reading what it then has: only that says whether a lost answer was a
// change made, and whether a refused one has anything left to change. Nothing is asked twice.

import { computed, ComputedRef, shallowRef, watch } from "vue";
import { BotData, editorRefusal } from "./botData.partial";
import { isWaitingWith } from "./botQueue.partial";
import { cancelUnconfirmed, QueuedEdit, useQueuedEdit } from "../ChatShell/composables/useQueuedEdit.partial";
import { QueuedPost } from "./types.partial";
import { BotReading } from "./useBotReading.partial";
import { WallTime } from "../ChatShell/sendLater.partial";

/** What the page gives its queue. */
export type BotQueueOptions = {
    data: BotData;

    reading: BotReading;

    /** Whether the bot is the one on screen. */
    isOpen: (botIdKey: string) => boolean;

    /** Whether the bot's feed, and an editor in it, is in view. */
    isFeedShown: (botIdKey: string) => boolean;

    /** Reads the bot's newest page and shows it where the bot is open; whether it could be read. */
    readNewest: (botIdKey: string) => Promise<boolean>;

    /** Says over the page what became of a thing asked of the bot; null where nothing is left to say. */
    say: (botIdKey: string, asked: string, sentence: string | null) => void;

    /** Brings a scheduled post into view. */
    reveal: (scheduledId: string) => void;
};

/** The open bot's queue as the page draws it, and what a person may do to a post in it. */
export type BotQueue = {
    /** What is coming up, the post open in the editor kept in its place. */
    comingUp: ComputedRef<QueuedPost[]>;

    /** The scheduled post open in the editor, if any. */
    queuedEdit: ComputedRef<QueuedEdit<QueuedPost> | null>;

    /** The scheduled post whose cancel is being asked about, as the queue now has it, if any. */
    canceling: ComputedRef<QueuedPost | null>;
    cancels: Set<string>;

    edit(post: QueuedPost): void;

    closeEdit(): void;

    /** Saves the words of the post open in the editor, and its time where another was chosen. */
    saveEdit(post: QueuedPost, body: string, at?: WallTime): Promise<void>;

    /** Asks the person whether to cancel a scheduled post. */
    askCancel(post: QueuedPost): void;

    /** Keeps the post asked about. */
    keep(): void;

    /** Cancels the post asked about. */
    confirmCancel(): Promise<void>;

    /** Closes the editor and the question, as another bot is being opened. */
    close(): void;
};

/** Said where a change was made but the queue could not be read to show it. */
export const changedUnreadMessage = "Your change was saved. Reload the page to see it.";

/**
 * The open bot's queue.
 *
 * @param options What the page gives it.
 *
 * @returns The queue.
 */
export function useBotQueue({ data, reading, isOpen, isFeedShown, readNewest, say, reveal }: BotQueueOptions): BotQueue {
    const { detail } = reading;
    const { comingUp, queuedEdit, edit, closeEdit, beginSave, beginCancel, cancels } = useQueuedEdit(
        () => detail.value?.comingUp ?? [], post => post.notPostedReason ? null : post.at,
        (row, post, save) => isWaitingWith(row, save.body, save.at ?? post.at),
        () => {
            if (detail.value) {
                void readNewest(detail.value.bot.idKey);
            }
        },
        ({ post, draft, asked, isSaving }) => {
            const bot = detail.value?.bot;
            // A save still out is spoken of by its own answer.
            if (bot && !isSaving && (asked || draft.at || draft.text !== post.body)) {
                say(bot.idKey, `change ${post.id}`, asked
                    ? `You blocked ${bot.name} before your change to its scheduled post could be confirmed.`
                    : `You blocked ${bot.name}, so your change to its scheduled post wasn't saved.`);
            }
        });
    // The version asked about, as a change made since is refused rather than canceled unseen.
    const cancelAsked = shallowRef<{ id: string, revision: number } | null>(null);
    const canceling = computed(() => comingUp.value.find(one => one.id === cancelAsked.value?.id) ?? null);

    // The question goes with its post, and says why.
    watch(canceling, (now, before) => {
        if (!now && before && cancelAsked.value?.id === before.id) {
            keep();
            if (detail.value) {
                say(detail.value.bot.idKey, `cancel ${before.id}`, "This message was already sent or canceled.");
            }
        }
    });

    function askCancel(post: QueuedPost): void {
        if (!cancels.has(post.id)) {
            cancelAsked.value = { id: post.id, revision: post.revision };
        }
    }

    function keep(): void {
        cancelAsked.value = null;
    }

    function close(): void {
        closeEdit();
        keep();
    }

    /**
     * A refusal belongs to this editor, and to the page where it is gone or out of view. Where the
     * post has changed since the revision named and now holds exactly what was saved, an earlier save
     * whose answer was lost had worked, so the editor closes as for one that was answered.
     */
    async function saveEdit(post: QueuedPost, body: string, at?: WallTime): Promise<void> {
        const botIdKey = detail.value?.bot.idKey;
        const save = botIdKey && beginSave(post.id, body, at);
        if (!botIdKey || !save) {
            return;
        }

        const { asked, finish } = save;
        const change = `change ${post.id}`;
        const answer = await reading.write(botIdKey, data.editScheduled(botIdKey, post.id, save.post.revision, asked.body, asked.at));
        const isShown = await readNewest(botIdKey) && isOpen(botIdKey);
        if (answer.isOk) {
            finish(null);
            say(botIdKey, change, null);
            if (isShown) {
                reveal(post.id);
            }
            else if (isOpen(botIdKey)) {
                say(botIdKey, change, changedUnreadMessage);
            }
            return;
        }

        const fresh = isShown && (answer.isChanged || answer.isUnsure || save.isRepeat)
            ? detail.value?.comingUp?.find(one => one.id === post.id) : undefined;
        const error = editorRefusal(answer.isChanged && !isShown ? "Couldn't read the changed message. Try again." : answer.reason);
        if (answer.isChanged && fresh) {
            error.code = "rpc.message_changed";
        }
        // An editor that took the answer and closed found the change made after all.
        const isSettled = finish(error, fresh, answer.isUnsure) && (isFeedShown(botIdKey) || !queuedEdit.value);
        say(botIdKey, change, isSettled ? null : answer.reason);
    }

    /** Cancels the post asked about; a refusal, or an answer that was lost, is said beside what the server then has. */
    async function confirmCancel(): Promise<void> {
        const botIdKey = detail.value?.bot.idKey;
        const post = canceling.value && cancelAsked.value;
        keep();
        if (!botIdKey || !post || !beginCancel(post.id)) {
            return;
        }

        const cancel = `cancel ${post.id}`;
        const answer = await reading.write(botIdKey, data.cancelScheduled(botIdKey, post.id, post.revision)).finally(() => cancels.delete(post.id));
        if (!answer.isOk) {
            await readNewest(botIdKey);
            say(botIdKey, cancel, answer.isUnsure ? cancelUnconfirmed : answer.reason);
            return;
        }

        say(botIdKey, cancel, null);
        if (isOpen(botIdKey) && detail.value) {
            detail.value = { ...detail.value, comingUp: detail.value.comingUp?.filter(one => one.id !== post.id) };
        }
    }

    return { comingUp, queuedEdit, canceling, cancels, edit, closeEdit, saveEdit, askCancel, keep, confirmCancel, close };
}
