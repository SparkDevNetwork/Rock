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

/** What the reads hold for the screen. */
export type AdminReadsState = {
    /** The reads listed so far, newest first. */
    reads: AdminRead[];

    /** Where the first page has got to: not asked, on its way, read, or failed. */
    listState: "idle" | "loading" | "loaded" | "failed";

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
    void dependencies;
    const state = reactive<AdminReadsState>({ reads: [], listState: "idle", hasMore: false, isLoadingMore: false, error: null, moreError: null }) as AdminReadsState;

    return {
        state,
        load: async (): Promise<void> => undefined,
        loadMore: async (): Promise<void> => undefined,
        stop: (): void => undefined
    };
}
