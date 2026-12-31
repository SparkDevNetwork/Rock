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
import { computed, ComputedRef, reactive, shallowRef, watch } from "vue";
import type { ChatError } from "../types.partial";

/** A row of the queue; one whose words are withheld from the reader has none, and nothing to edit. */
type Post = { id: string, body: string | null, revision: number };
type Save = { body: string, at?: string };
export type EditDraft = { text: string, at?: string };
export type QueuedEdit<T> = {
    post: T;
    draft: EditDraft;
    asked?: Save;
    isSaving: boolean;
    error: ChatError | null;
    isGone: boolean;
};

type PendingSave<T> = {
    post: T;
    asked: Save;
    isRepeat: boolean;
    finish(error: ChatError | null, fresh?: T, isUnsure?: boolean): boolean;
};

type QueueEditor<T> = {
    comingUp: ComputedRef<T[]>;
    queuedEdit: ComputedRef<QueuedEdit<T> | null>;
    edit(post: T): void;
    closeEdit(): void;
    beginSave(id: string, body: string, at?: string): PendingSave<T> | null;
    beginCancel(id: string): boolean;
    cancels: Set<string>;
};

export const cancelUnconfirmed = "Couldn't confirm. This message may still be sent.";

/**
 * The row the writer saw stays with the edit until a conflict shows a new one. Once a reading
 * withholds the row's words the edit ends, a save still out included, since what it would save over
 * can no longer be shown; the screen is handed the edit, to say what became of anything typed.
 */
export function useQueuedEdit<T extends Post>(rows: () => T[], time: (post: T) => string | null,
    matches: (row: T, post: T, save: Save) => boolean, refresh: () => void,
    onWithheld?: (ended: Omit<QueuedEdit<T>, "isGone">) => void): QueueEditor<T> {
    const opened = shallowRef<Omit<QueuedEdit<T>, "isGone"> | null>(null);
    const cancels = reactive(new Set<string>());
    const queuedEdit = computed(() => {
        const current = opened.value;
        return current && { ...current, isGone: !rows().some(row => row.id === current.post.id) };
    });
    const comingUp = computed(() => {
        const held = opened.value?.post;
        return held ? withHeld(rows(), held, time).map(row => row.id === held.id ? held : row) : rows();
    });

    // At once, so no screen draws the kept words beside a reading that withholds them.
    watch(() => rows().some(row => row.id === opened.value?.post.id && row.body === null), isWithheld => {
        const ended = opened.value;
        if (isWithheld && ended) {
            opened.value = null;
            onWithheld?.(ended);
        }
    }, { flush: "sync" });

    function edit(post: T): void {
        if (post.body !== null && !opened.value?.isSaving && !cancels.has(post.id)) {
            opened.value = { post, draft: reactive({ text: post.body }), isSaving: false, error: null };
        }
    }

    function closeEdit(): void {
        const current = opened.value;
        opened.value = null;
        if (current?.asked && !current.isSaving) {
            refresh();
        }
    }

    function beginCancel(id: string): boolean {
        if (cancels.has(id) || (opened.value?.post.id === id && opened.value.isSaving)) {
            return false;
        }
        cancels.add(id);
        return true;
    }

    function beginSave(id: string, body: string, at?: string): PendingSave<T> | null {
        const current = queuedEdit.value;
        if (!current || current.post.id !== id || current.isSaving || current.isGone || cancels.has(id)) {
            return null;
        }

        const { post, draft } = current;
        const isRepeat = !!current.asked;
        const asked = current.asked ?? { body, at };
        const saving = { post, draft, asked, isSaving: true, error: null };
        opened.value = saving;

        function finish(error: ChatError | null, fresh?: T, isUnsure = false): boolean {
            if (opened.value !== saving) {
                return false;
            }
            if (!error || (fresh && fresh.revision !== post.revision && matches(fresh, post, asked))) {
                opened.value = null;
            }
            else {
                // A refusal of a repeat says nothing about the first save.
                const keep = isUnsure || (isRepeat && error.code !== "rpc.message_changed");
                opened.value = {
                    post: keep ? post : fresh ?? post, draft, isSaving: false, error,
                    asked: keep ? asked : undefined
                };
            }
            return true;
        }

        return { post, asked, isRepeat, finish };
    }

    return { comingUp, queuedEdit, edit, closeEdit, beginSave, beginCancel, cancels };
}

/** Copies the words of a message that can no longer go, and says what came of it in the words its screen shows. */
export async function copyWords(text: string): Promise<{ isCopied: boolean, status: string }> {
    try {
        await navigator.clipboard.writeText(text);
        return { isCopied: true, status: "Text copied" };
    }
    catch {
        return { isCopied: false, status: "Couldn't copy the text. Select the words and copy them." };
    }
}

/** A missing row keeps its place among failed messages first, then those still waiting in time order. */
export function withHeld<T extends { id: number | string }>(queue: T[], held: T | null, time: (post: T) => string | null): T[] {
    if (!held || queue.some(post => post.id === held.id)) {
        return queue;
    }
    const when = time(held);
    const place = queue.findIndex(post => {
        const at = time(post);
        return at !== null && (when === null || at > when);
    });
    return place < 0 ? [...queue, held] : [...queue.slice(0, place), held, ...queue.slice(place)];
}
