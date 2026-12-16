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
import { computed, ComputedRef, shallowRef } from "vue";
import type { ChatError } from "../types.partial";

export type QueuedEdit<T> = { post: T, isSaving: boolean, error: ChatError | null, isGone: boolean };

type FinishSave = (error: ChatError | null) => boolean;
type QueueEditor<T> = {
    comingUp: ComputedRef<T[]>;
    queuedEdit: ComputedRef<QueuedEdit<T> | null>;
    edit(post: T): void;
    closeEdit(): void;
    beginSave(id: number | string): FinishSave | null;
};

/** Keep the keyed editor mounted when a read takes its row away. Only the save that owns it can close it. */
export function useQueuedEdit<T extends { id: number | string }>(rows: () => T[], time: (post: T) => string | null): QueueEditor<T> {
    const opened = shallowRef<Omit<QueuedEdit<T>, "isGone"> | null>(null);
    const queuedEdit = computed(() => {
        const current = opened.value;
        return current && { ...current, isGone: !rows().some(row => row.id === current.post.id) };
    });
    const comingUp = computed(() => withHeld(rows(), opened.value?.post ?? null, time));

    function edit(post: T): void {
        if (!opened.value?.isSaving) {
            opened.value = { post, isSaving: false, error: null };
        }
    }

    function closeEdit(): void {
        opened.value = null;
    }

    function beginSave(id: number | string): FinishSave | null {
        const current = queuedEdit.value;
        if (!current || current.post.id !== id || current.isSaving || current.isGone) {
            return null;
        }

        const saving = { post: current.post, isSaving: true, error: null };
        opened.value = saving;
        return (error: ChatError | null): boolean => {
            if (opened.value !== saving) {
                return false;
            }
            // Only a refused save acknowledges a newer revision. Background reads never do.
            const fresh = error?.code === "rpc.message_changed" ? rows().find(row => row.id === id) : null;
            opened.value = error ? { post: fresh ?? current.post, isSaving: false, error } : null;
            return true;
        };
    }

    return { comingUp, queuedEdit, edit, closeEdit, beginSave };
}

/** Copies the words of a message that can no longer go, and says what came of it in the words its screen shows. */
export async function copyWords(text: string): Promise<{ isCopied: boolean, status: string }> {
    try {
        await navigator.clipboard.writeText(text);
        return { isCopied: true, status: "Copied" };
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
