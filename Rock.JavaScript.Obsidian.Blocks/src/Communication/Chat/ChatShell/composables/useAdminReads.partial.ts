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
// The administrators' reads Chat settings lists for a Chat Administrator: each administrator's
// first read of a private channel they were not in, newest first, a page at a time.
import { reactive } from "vue";
import { CallResult } from "../platformCall.partial";
import { AdminRead, ChatError } from "../types.partial";
import type { BlocksState } from "./useBlocks.partial";

/** What the reads hold for the screen. */
export type AdminReadsState = {
    /** The reads listed so far, newest first. */
    reads: AdminRead[];

    /** Where the first page has got to: not asked, on its way, read, or failed, as the blocked list's does. */
    listState: BlocksState["listState"];

    /** Whether a page past the last one read may hold more. */
    hasMore: boolean;
    isLoadingMore: boolean;

    /** Why the first page did not come, or null. */
    error: ChatError | null;

    /** Why the next page did not come, or null; the reads held stay. */
    moreError: ChatError | null;
};

/** What the reads reach outside themselves. */
export type AdminReadsDependencies = {
    /** The shell's one call path. */
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** Whether the person is a Chat Administrator, the only one the list is ever asked for. */
    isChatAdministrator: boolean;
};

/** The reads a shell holds. */
export type AdminReads = {
    state: AdminReadsState;

    /** Reads the first page afresh, as Chat settings opens. */
    load: () => Promise<void>;

    /** Show more: the page after the last read held. */
    loadMore: () => Promise<void>;

    /** The session ended: nothing more is asked, and no answer reaches the screen. */
    stop: () => void;
};

/** How many reads a page holds, as the settings list shows them. */
export const adminReadsPageSize = 20;

/**
 * Creates the administrators' reads.
 *
 * @param dependencies What the reads reach outside themselves.
 *
 * @returns The reads.
 */
export function createAdminReads(dependencies: AdminReadsDependencies): AdminReads {
    const state = reactive<AdminReadsState>({ reads: [], listState: "idle", hasMore: false, isLoadingMore: false, error: null, moreError: null }) as AdminReadsState;

    let isStopped = false;

    // Each first page asked moves this on, so an older answer landing last never replaces a newer
    // one, and a next page asked for an older list never lands in the one on screen.
    let asked = 0;

    /** The reads an answer carries, or none for an answer of any other shape. */
    function readsOf(data: unknown): AdminRead[] {
        const reads = (data as { reads?: unknown } | null)?.reads;
        return Array.isArray(reads) ? reads as AdminRead[] : [];
    }

    async function load(): Promise<void> {
        // The platform refuses anyone else, and the list is never drawn for them, so it is never asked.
        if (isStopped || !dependencies.isChatAdministrator) {
            return;
        }

        const number = ++asked;
        // a list read before stays drawn while it is read again
        if (state.listState !== "loaded") {
            state.listState = "loading";
        }
        state.isLoadingMore = false;
        const result = await dependencies.call("chat_list_admin_reads", { p_limit: adminReadsPageSize });
        if (isStopped || number !== asked) {
            return;
        }

        if (!result.ok) {
            state.listState = "failed";
            state.error = result.error;
            state.reads = [];
            state.hasMore = false;
            return;
        }

        const reads = readsOf(result.data);
        Object.assign(state, { reads, listState: "loaded", hasMore: reads.length >= adminReadsPageSize, error: null, moreError: null });
    }

    async function loadMore(): Promise<void> {
        const last = state.reads[state.reads.length - 1];
        if (isStopped || state.listState !== "loaded" || !state.hasMore || state.isLoadingMore || !last) {
            return;
        }

        const number = asked;
        state.isLoadingMore = true;
        state.moreError = null;
        // The whole cursor, the newest-first order's own key, so two reads in the same instant are
        // neither skipped nor listed twice. The reader in it is the alias the read was recorded
        // under, as the order is by the row as stored, not the person a merge now names.
        const result = await dependencies.call("chat_list_admin_reads", {
            p_limit: adminReadsPageSize,
            p_before_at: last.read_at,
            p_before_reader: last.reader_alias,
            p_before_channel: last.channel_id
        });
        if (isStopped || number !== asked) {
            return;
        }

        state.isLoadingMore = false;
        if (!result.ok) {
            state.moreError = result.error;
            return;
        }

        const reads = readsOf(result.data);
        state.reads.push(...reads);
        state.hasMore = reads.length >= adminReadsPageSize;
    }

    return {
        state,
        load,
        loadMore,
        stop: (): void => {
            isStopped = true;
        }
    };
}
