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
// Message search: the query typed, where it looks (this conversation or every one the reader may
// read), the From and Date filters, and the pages of results with the cursor that continues them.
//
// Kept apart from the panel that draws it, since a search has a lifetime of its own: its query and
// pages outlive a room switch, a result opened and a thread entered from it, as the inbox's do.
//
// A search runs on Enter, never on typing: the platform matches whole words, so a half-typed word
// finds nothing and every keystroke would flash an empty list. A filter changed after a search ran
// runs it again at once. Only the newest ask's answer reaches the screen, and a close or a stop
// drops whatever is still on its way.
//
// The answer is read only for its message, the words to mark, the rooms and the cursor. Whatever
// else a row carries, a keyword score today and perhaps a passage from a later ranker, is never
// read, so the screen cannot come to depend on which ranker answered.
import { reactive } from "vue";
import { MessageMask, maskHeld } from "../heldMessage.partial";
import { CallResult } from "../platformCall.partial";
import { ChatError, PersonRow, SearchResult, SearchRoom, TimelineMessage } from "../types.partial";

// #region Types

/** Where a search looks: the conversation it names, or every conversation the reader may read. */
export type SearchScope = "conversation" | "all";

/** The Date filter's choices: any time, since the local day began, or the last 7, 30 or 365 days. */
export type SearchDate = "any" | "today" | "week" | "month" | "year";

/** Where the search was opened from, which says what a phone's pane for it goes over. */
export type SearchEntrance = "header" | "sidebar";

/** What the search holds for the panel. */
export type SearchState = {
    /** The words as typed, which run only on Enter. */
    query: string;

    /** The words of the search on screen or on its way, or null before any has run. */
    ranQuery: string | null;
    scope: SearchScope;

    /** The conversation "This conversation" names: the one open as the search began or since. */
    channelId: string | null;
    entrance: SearchEntrance;
    from: PersonRow | null;
    date: SearchDate;

    /** The results in the order the answer gave them, which the screen never reorders. */
    rows: SearchResult[];

    /** The rooms the pages named, by channel id. */
    rooms: Record<string, SearchRoom>;
    hasMore: boolean;

    /**
     * Whether the last page came back short with more behind it: the platform's reading budget ran
     * out before the page filled, so the next ask is for older messages rather than more results.
     */
    isShortPage: boolean;
    cursor: string | null;
    isLoading: boolean;
    isLoadingMore: boolean;

    /** Why the last search failed, other than the words themselves; shown over the list. */
    error: ChatError | null;
    moreError: ChatError | null;

    /** What the field says under itself about the words typed, or null. */
    fieldNote: string | null;

    /** The message whose row was just opened. */
    currentId: number | null;
};

/** What the search reaches outside itself. */
export type SearchDependencies = {
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** What the reader may see of a message, applied to every row as it is written. Required, so a holder wired without the people blocked does not compile. */
    mask: MessageMask;

    /** The clock the Date filter counts back from; the page's own by default. */
    now?: () => number;
};

/** The search a shell holds. */
export type Search = {
    state: SearchState;

    /** Starts afresh from an entrance, running the words it carried at once. */
    begin: (options: { scope: SearchScope, channelId: string | null, query?: string, entrance: SearchEntrance }) => Promise<void>;

    /** The words typed; nothing is asked. */
    setQuery: (text: string) => void;

    /** Enter: runs the words typed, or says why they cannot be. */
    run: () => Promise<void>;
    setScope: (scope: SearchScope) => Promise<void>;
    setFrom: (person: PersonRow | null) => Promise<void>;
    setDate: (date: SearchDate) => Promise<void>;

    /** The conversation on screen changed: a search of "This conversation" follows it. */
    channelShown: (channelId: string | null) => Promise<void>;
    loadMore: () => Promise<void>;

    /** Runs the search on screen again. */
    refresh: () => Promise<void>;

    /** A row was opened, which the panel marks as its current one. */
    opened: (messageId: number) => void;

    /** The panel closed: anything on its way is dropped. */
    close: () => void;

    /** The people blocked gained someone: their rows go and the rest are masked again, in place. */
    remask: () => void;
    stop: () => void;
};

/** One search as the platform is asked it, before the cursor and page size each page adds. */
type SearchAsk = {
    p_query: string;
    p_channel_id: string | null;
    p_from: string | null;
    p_since: string | null;
};

// #endregion Types

/** The page size the platform's contract gives search (search_page_size). */
export const searchPageSize = 20;

/** The fewest characters the platform searches for (search_query_min). */
export const searchQueryMin = 2;

/** The most words the platform searches for at once (search_words_max). */
export const searchWordsMax = 8;

/** A run of letters and digits, with any further runs it is hyphenated to. */
const wordPattern = /[\p{L}\p{N}]+(?:-[\p{L}\p{N}]+)*/gu;

/**
 * How many words the platform counts in a query, so the field can say a query is too long before
 * asking. Its parser takes each run of letters and digits as a word, an excluded one included, a
 * hyphenated word as the whole and each part, and a standalone "or" as the operator between words.
 *
 * @param query The words typed.
 *
 * @returns The count.
 */
export function searchWordCount(query: string): number {
    let count = 0;
    for (const [word] of query.matchAll(wordPattern)) {
        if (word.toLowerCase() === "or") {
            continue;
        }

        const parts = word.split("-").length;
        count += parts > 1 ? parts + 1 : 1;
    }

    return count;
}

const dayMs = 86_400_000;

/** How far back each Date choice reaches, in days; today is counted from the local midnight instead. */
const dateDays: Record<Exclude<SearchDate, "any" | "today">, number> = { week: 7, month: 30, year: 365 };

/**
 * When a Date choice starts, as the platform's p_since.
 *
 * @param date The choice.
 * @param now The time to count back from.
 *
 * @returns The start as an ISO time, or null for any time.
 */
export function searchDateSince(date: SearchDate, now: number): string | null {
    if (date === "any") {
        return null;
    }

    if (date === "today") {
        const day = new Date(now);
        return new Date(day.getFullYear(), day.getMonth(), day.getDate()).toISOString();
    }

    return new Date(now - dateDays[date] * dayMs).toISOString();
}

/**
 * One row of an answer, read for what the screen draws and nothing else. A row of a shape this
 * client was not built with still draws by its message and its words.
 */
function readRow(value: unknown): SearchResult | null {
    const row = value && typeof value === "object" ? value as Record<string, unknown> : null;
    const message = row?.message && typeof row.message === "object" ? row.message as TimelineMessage : null;
    if (!row || !message || typeof row.channel_id !== "string" || typeof message.id !== "number") {
        return null;
    }

    return {
        channel_id: row.channel_id,
        parent_id: typeof row.parent_id === "number" ? row.parent_id : null,
        message,
        highlights: Array.isArray(row.highlights) ? row.highlights.filter((word): word is string => typeof word === "string" && word !== "") : []
    };
}

/**
 * Creates the search.
 *
 * @param dependencies What the search reaches outside itself.
 *
 * @returns The search.
 */
export function createSearch(dependencies: SearchDependencies): Search {
    const { call, mask } = dependencies;
    const now = dependencies.now ?? Date.now;

    const state = reactive<SearchState>({
        query: "",
        ranQuery: null,
        scope: "all",
        channelId: null,
        entrance: "header",
        from: null,
        date: "any",
        rows: [],
        rooms: {},
        hasMore: false,
        isShortPage: false,
        cursor: null,
        isLoading: false,
        isLoadingMore: false,
        error: null,
        moreError: null,
        fieldNote: null,
        currentId: null
    }) as SearchState;

    /** Every ask and every close moves this on, so only the newest ask's answer is written. */
    let generation = 0;
    let isStopped = false;

    /**
     * The ask whose answer is on screen. Load more continues it rather than the live words and
     * filters, which may have changed without a new answer landing (the field emptied, a new
     * search that failed), and its date window was fixed when its first page was asked.
     */
    let shownAsk: SearchAsk | null = null;

    /** Writes a page's rows through the mask, a blocked sender's rows dropped. */
    function shown(values: unknown[]): SearchResult[] {
        return values
            .map(readRow)
            .filter((row): row is SearchResult => row !== null)
            .map(row => ({ ...row, message: mask(row.message) }))
            .filter(row => !row.message.blocked);
    }

    /** A new search for the words under the filters as they stand now. */
    function askFor(query: string): SearchAsk {
        return {
            p_query: query,
            p_channel_id: state.scope === "conversation" ? state.channelId : null,
            p_from: state.from?.person_alias_guid ?? null,
            p_since: searchDateSince(state.date, now())
        };
    }

    /** One page of an ask: its first, or the one the cursor names. */
    function send(searchAsk: SearchAsk, cursor: string | null): Promise<CallResult> {
        return call("chat_search_messages", {
            ...searchAsk,
            p_until: null,
            p_cursor: cursor,
            p_limit: searchPageSize
        });
    }

    /** Takes in a page's cursor and rooms, and whether it came back short. */
    function takePage(page: Record<string, unknown>, rowCount: number): void {
        state.hasMore = page.has_more === true;
        state.cursor = state.hasMore && typeof page.cursor === "string" ? page.cursor : null;
        state.isShortPage = state.hasMore && rowCount < searchPageSize;
        for (const room of Array.isArray(page.rooms) ? page.rooms as SearchRoom[] : []) {
            if (room && typeof room.channel_id === "string") {
                state.rooms[room.channel_id] = room;
            }
        }
    }

    /** Runs the words as a new search, replacing the rows on screen once it answers. */
    async function runQuery(query: string): Promise<void> {
        if (isStopped) {
            return;
        }

        // The platform refuses too many words with the refusal it gives excluded words alone, so
        // the field says which before asking; the rows on screen stay with the ask that made them.
        if (searchWordCount(query) > searchWordsMax) {
            state.fieldNote = `Use ${searchWordsMax} words or fewer.`;
            return;
        }

        const thisAsk = ++generation;
        state.ranQuery = query;
        state.fieldNote = null;
        state.error = null;
        state.moreError = null;
        state.isLoading = true;
        state.isLoadingMore = false;
        state.currentId = null;

        const searchAsk = askFor(query);
        const result = await send(searchAsk, null);
        if (isStopped || thisAsk !== generation) {
            return;
        }

        state.isLoading = false;
        if (!result.ok) {
            // Past the word count above, excluded words alone are the only refusal a person can
            // cause, and it is about the words, so the field says it; anything else is the list's,
            // and the rows on screen stay with the ask that made them.
            if (result.error.code === "rpc.bad_request") {
                state.fieldNote = "Add a word to look for.";
                state.rows = [];
                state.hasMore = false;
                state.cursor = null;
                shownAsk = null;
            }
            else {
                state.error = result.error;
            }
            return;
        }

        const page = (result.data && typeof result.data === "object" ? result.data : {}) as Record<string, unknown>;
        const values = Array.isArray(page.results) ? page.results : [];
        shownAsk = searchAsk;
        state.rooms = {};
        state.rows = shown(values);
        takePage(page, values.length);
    }

    /**
     * Runs the search again under changed filters: the words in the field, or the last words run
     * when the field holds too few to search, so a filter never changes its chip but not the rows.
     * Before any search has run, nothing is asked.
     */
    function rerun(): Promise<void> {
        const typed = state.query.trim();
        const query = typed.length >= searchQueryMin ? typed : state.ranQuery;
        return state.ranQuery !== null && query !== null ? runQuery(query) : Promise.resolve();
    }

    return {
        state,

        begin: (options): Promise<void> => {
            generation++;
            shownAsk = null;
            Object.assign(state, {
                query: options.query ?? "",
                ranQuery: null,
                scope: options.scope,
                channelId: options.channelId,
                entrance: options.entrance,
                from: null,
                date: "any",
                rows: [],
                rooms: {},
                hasMore: false,
                isShortPage: false,
                cursor: null,
                isLoading: false,
                isLoadingMore: false,
                error: null,
                moreError: null,
                fieldNote: null,
                currentId: null
            });
            const query = (options.query ?? "").trim();
            return query.length >= searchQueryMin ? runQuery(query) : Promise.resolve();
        },

        setQuery: (text): void => {
            state.query = text;
            state.fieldNote = null;
        },

        run: (): Promise<void> => {
            const query = state.query.trim();
            if (query.length < searchQueryMin) {
                state.fieldNote = "Type at least 2 letters.";
                return Promise.resolve();
            }

            return runQuery(query);
        },

        setScope: (scope): Promise<void> => {
            if (scope === state.scope) {
                return Promise.resolve();
            }

            state.scope = scope;
            return rerun();
        },

        setFrom: (person): Promise<void> => {
            state.from = person;
            return rerun();
        },

        setDate: (date): Promise<void> => {
            state.date = date;
            return rerun();
        },

        // Results never move live: only a search of the conversation follows a switch, and runs
        // there. A search of every conversation keeps its rows, since a result opened switches room.
        channelShown: (channelId): Promise<void> => {
            if (!channelId || channelId === state.channelId) {
                return Promise.resolve();
            }

            state.channelId = channelId;
            return state.scope === "conversation" ? rerun() : Promise.resolve();
        },

        loadMore: async (): Promise<void> => {
            const searchAsk = shownAsk;
            const cursor = state.cursor;
            if (isStopped || searchAsk === null || !cursor || state.isLoading || state.isLoadingMore) {
                return;
            }

            const thisAsk = generation;
            state.isLoadingMore = true;
            state.moreError = null;
            const result = await send(searchAsk, cursor);
            if (isStopped || thisAsk !== generation) {
                return;
            }

            state.isLoadingMore = false;
            if (!result.ok) {
                state.moreError = result.error;
                return;
            }

            // A message sent between pages can shift a ranker's place by a row; never draw it twice.
            const page = (result.data && typeof result.data === "object" ? result.data : {}) as Record<string, unknown>;
            const values = Array.isArray(page.results) ? page.results : [];
            const held = new Set(state.rows.map(row => row.message.id));
            state.rows = [...state.rows, ...shown(values).filter(row => !held.has(row.message.id))];
            takePage(page, values.length);
        },

        refresh: (): Promise<void> => state.ranQuery !== null ? runQuery(state.ranQuery) : Promise.resolve(),

        opened: (messageId): void => {
            state.currentId = messageId;
        },

        close: (): void => {
            generation++;
            state.isLoading = false;
            state.isLoadingMore = false;
        },

        remask: (): void => {
            maskHeld(state.rows.map(row => row.message), mask);
            if (state.rows.some(row => row.message.blocked)) {
                state.rows = state.rows.filter(row => !row.message.blocked);
            }
        },

        stop: (): void => {
            isStopped = true;
            generation++;
        }
    };
}
