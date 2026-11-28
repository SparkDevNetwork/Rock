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
// Message search: the shape the search screen draws. Not built yet.
import { reactive } from "vue";
import { MessageMask } from "../heldMessage.partial";
import { CallResult } from "../platformCall.partial";
import { ChatError, PersonRow, SearchResult, SearchRoom } from "../types.partial";

/** Where a search looks: the conversation it names, or every conversation the reader may read. */
export type SearchScope = "conversation" | "all";

/** The Date filter's choices. */
export type SearchDate = "any" | "today" | "week" | "month" | "year";

/** Where the search was opened from, which says where a phone's pane for it goes. */
export type SearchEntrance = "header" | "sidebar";

export type SearchState = {
    query: string;
    ranQuery: string | null;
    scope: SearchScope;
    channelId: string | null;
    entrance: SearchEntrance;
    from: PersonRow | null;
    date: SearchDate;
    rows: SearchResult[];
    rooms: Record<string, SearchRoom>;
    hasMore: boolean;
    isShortPage: boolean;
    cursor: string | null;
    isLoading: boolean;
    isLoadingMore: boolean;
    error: ChatError | null;
    moreError: ChatError | null;
    fieldNote: string | null;
    currentId: number | null;
};

export type SearchDependencies = {
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;
    mask: MessageMask;
    now?: () => number;
};

export type Search = {
    state: SearchState;
    begin: (options: { scope: SearchScope, channelId: string | null, query?: string, entrance: SearchEntrance }) => Promise<void>;
    setQuery: (text: string) => void;
    run: () => Promise<void>;
    setScope: (scope: SearchScope) => Promise<void>;
    setFrom: (person: PersonRow | null) => Promise<void>;
    setDate: (date: SearchDate) => Promise<void>;
    channelShown: (channelId: string | null) => Promise<void>;
    loadMore: () => Promise<void>;
    refresh: () => Promise<void>;
    opened: (messageId: number) => void;
    close: () => void;
    remask: () => void;
    stop: () => void;
};

export function searchDateSince(_date: SearchDate, _now: number): string | null {
    return null;
}

export function createSearch(_dependencies: SearchDependencies): Search {
    const state = reactive<SearchState>({
        query: "", ranQuery: null, scope: "all", channelId: null, entrance: "header", from: null, date: "any",
        rows: [], rooms: {}, hasMore: false, isShortPage: false, cursor: null, isLoading: false, isLoadingMore: false,
        error: null, moreError: null, fieldNote: null, currentId: null
    }) as SearchState;
    const none = async (): Promise<void> => undefined;
    return {
        state, begin: none, setQuery: () => undefined, run: none, setScope: none, setFrom: none, setDate: none,
        channelShown: none, loadMore: none, refresh: none, opened: () => undefined, close: () => undefined,
        remask: () => undefined, stop: () => undefined
    };
}
