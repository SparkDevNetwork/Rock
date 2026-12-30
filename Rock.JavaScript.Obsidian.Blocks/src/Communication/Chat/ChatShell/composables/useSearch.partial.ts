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
// Where it looks is set by where it was opened: the conversation's header searches that
// conversation alone, and Activity, which spans conversations, searches them all.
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
//
// A conversation's Search has a second subject beside its messages: Files, every photo and file
// shared there, newest first. Each subject keeps its own words and pages, so the switch between
// them asks nothing; From and Date are one choice for both, and Files has its own Type. Files lists
// at once with no words, and its field filters by a name's letters as they are typed, a pause after
// the last keystroke, since a name matches part of a word where a message search needs whole ones.
// A new file joins the top. Message results keep their order as their words change, and
// when the message is withdrawn its files leave the list too.
import { reactive } from "vue";
import { isConnectionCause } from "../errors.partial";
import { MessageRevisions } from "../revisions.partial";
import { MessageMask, maskHeld } from "../heldMessage.partial";
import { CallResult } from "../platformCall.partial";
import { ChatError, FileRow, isFileItem, MessageCreatedEvent, PersonRow, SearchResult, SearchRoom, TimelineMessage } from "../types.partial";
import { useLatestSearch } from "./useLatestSearch.partial";

// #region Types

/** Where a search looks: the conversation it names, or every conversation the reader may read. */
export type SearchScope = "conversation" | "all";

/** The Date filter's choices: any time, since the local day began, or the last 7, 30 or 365 days. */
export type SearchDate = "any" | "today" | "week" | "month" | "year";

/** What a conversation's Search lists: its messages, or the photos and files shared there. */
export type SearchSubject = "messages" | "files";

/** Files' Type filter: every file, photos alone, or every other file. */
export type FileType = "any" | "photo" | "file";

/** What Files holds for the panel, apart from the messages' search. */
export type FilesState = {
    /** The words as typed, a name's letters, asked a pause after the last keystroke. */
    query: string;
    type: FileType;

    /** The files in the order the answer gave them, newest first, with any heard live since on top. */
    rows: FileRow[];

    /** The words the rows on screen were listed for, which their names mark; empty for every file. */
    shownQuery: string;

    /**
     * The conversation the rows on screen are of; null before a list is read, or once a change
     * made while Messages was shown left them behind, so Files reads again when it is chosen.
     */
    channelId: string | null;
    hasMore: boolean;

    /** The message id the next page starts below, as the answer gave it. */
    cursor: number | null;
    isLoading: boolean;
    isLoadingMore: boolean;
    error: ChatError | null;
    moreError: ChatError | null;

    /** The file whose row was just opened. */
    currentId: string | null;
};

/** What the search holds for the panel. */
export type SearchState = {
    /** The words as typed, which run only on Enter. */
    query: string;

    /** The words of the search on screen or on its way, or null before any has run. */
    ranQuery: string | null;
    scope: SearchScope;

    /** The conversation a search of one conversation looks in: the one open as it began or since. */
    channelId: string | null;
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

    /** What a conversation's Search shows; Messages, as every Search opens. */
    subject: SearchSubject;
    files: FilesState;
};

/** What the search reaches outside itself. */
export type SearchDependencies = {
    revisions?: MessageRevisions;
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
    begin: (options: { scope: SearchScope, channelId: string | null, query?: string }) => Promise<void>;

    /** The words typed; nothing is asked. */
    setQuery: (text: string) => void;

    /** Enter: runs the words typed, or says why they cannot be; on Files, asks for the name typed at once. */
    run: () => Promise<void>;
    setFrom: (person: PersonRow | null) => Promise<void>;
    setDate: (date: SearchDate) => Promise<void>;

    /** The conversation on screen changed: a search of one conversation follows it. */
    channelShown: (channelId: string | null) => Promise<void>;

    /** The next page of the subject shown. */
    loadMore: () => Promise<void>;

    /** Runs the search on screen again, or reads the files listed again. */
    refresh: () => Promise<void>;

    /** A row was opened, which the panel marks as its current one. */
    opened: (messageId: number) => void;

    /** Shows Messages or Files; a conversation's Search alone has Files. */
    setSubject: (subject: SearchSubject) => Promise<void>;

    /** The name typed in Files, asked a pause after the last keystroke. */
    setFileQuery: (text: string) => void;
    setType: (type: FileType) => Promise<void>;

    /** A file's row was opened, which the panel marks as its current one. */
    openedFile: (fileId: string) => void;

    /** A room's event, which the files listed take where it adds or takes away a file. */
    applyEvent: (channelId: string, event: string, payload: unknown) => void;

    /** A room's topic was joined again after a drop, so Files of that room may have missed some. */
    rejoined: (channelId: string) => void;

    /** The panel closed: anything on its way is dropped. */
    close: () => void;

    /**
     * What is listed may be out of date in a way no event describes. While shown, it is read again in
     * place, and so is a search or files list the connection failed, as its waiting line promised.
     * With rooms named, only results found in them are; Files hears its own room's events.
     * Answers with the failure of the results' read, or null.
     */
    resync: (rooms?: ReadonlySet<string>) => Promise<ChatError | null>;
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

/** One files listing as the platform is asked it, before the cursor and page size each page adds. */
type FilesAsk = {
    p_channel_id: string;
    p_kind: Exclude<FileType, "any"> | null;
    p_query: string | null;
    p_from: string | null;
    p_since: string | null;
};

/** The page size the platform's contract gives search (search_page_size). */
export const searchPageSize = 20;

/** About how many files a page of chat_list_files holds; a page ends on a whole message. */
export const filesPageSize = 30;

/** The longest name the platform filters files by; a longer one is cut, still matching every file it would. */
const fileNameMax = 200;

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
 * One file of a page, read for what the screen draws and nothing else; null for a row of a shape
 * this client was not built with.
 */
function readFile(value: unknown): FileRow | null {
    const row = value && typeof value === "object" ? value as Record<string, unknown> : null;
    if (!row || typeof row.id !== "string" || typeof row.message_id !== "number" || (row.kind !== "image" && row.kind !== "file")) {
        return null;
    }

    const sender = row.sender && typeof row.sender === "object" ? row.sender as FileRow["sender"] : null;
    return {
        id: row.id,
        key: typeof row.key === "string" ? row.key : "",
        kind: row.kind,
        name: typeof row.name === "string" ? row.name : "",
        size: typeof row.size === "number" ? row.size : 0,
        type: typeof row.type === "string" ? row.type : "",
        width: typeof row.width === "number" ? row.width : null,
        height: typeof row.height === "number" ? row.height : null,
        preview: typeof row.preview === "string" ? row.preview : null,
        message_id: row.message_id,
        parent_id: typeof row.parent_id === "number" ? row.parent_id : null,
        sender,
        sent_at: typeof row.sent_at === "string" ? row.sent_at : ""
    };
}

/** Files with nothing listed, as a Search begins. */
function noFiles(): FilesState {
    return {
        query: "",
        type: "any",
        rows: [],
        shownQuery: "",
        channelId: null,
        hasMore: false,
        cursor: null,
        isLoading: false,
        isLoadingMore: false,
        error: null,
        moreError: null,
        currentId: null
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
    const revisions = dependencies.revisions ?? new MessageRevisions();
    const now = dependencies.now ?? Date.now;

    const state = reactive<SearchState>({
        query: "",
        ranQuery: null,
        scope: "all",
        channelId: null,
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
        currentId: null,
        subject: "messages",
        files: noFiles()
    }) as SearchState;

    /** Every ask and every close moves this on, so only the newest ask's answer is written. */
    let generation = 0;
    let isStopped = false;

    /** Each read of the rows in place moves this on, so only the newest is laid. */
    let rowsRead = 0;

    /**
     * The ask whose answer is on screen. Load more continues it rather than the live words and
     * filters, which may have changed without a new answer landing (the field emptied, a new
     * search that failed), and its date window was fixed when its first page was asked.
     */
    let shownAsk: SearchAsk | null = null;

    /** How many pages of it are on screen, which a read in place asks for again. */
    let shownPages = 0;

    /**
     * Every read of Files' first page, a close and a change that leaves its rows behind move this
     * on, so only the newest read's answer is written and a later page asked before it is dropped.
     */
    let filesTurn = 0;

    // Whether the panel is on screen, from its begin to its close.
    let isShown = false;

    /** The listing whose rows are on screen, which Load more continues and a live file is held to. */
    // Only the first page replaces live inserts. An append already keeps them.
    let arrivals: Map<number, Partial<MessageCreatedEvent & TimelineMessage>> | null = null;
    let shownFilesAsk: FilesAsk | null = null;

    // Typing in Files asks once a pause after the last keystroke, the shared pause every search
    // box keeps; the turn above, not this, decides which answer is written.
    const typing = useLatestSearch<void>(() => readFiles(false));

    /** Writes a page's rows through the mask, a blocked sender's rows dropped. */
    function shown(values: unknown[], asked: number): SearchResult[] {
        const rows = values.map(readRow).filter((row): row is SearchResult => row !== null);
        return revisions.readRows(rows, asked, row => row.message, (row, read) => {
            const message = mask(read);
            return { ...row, message, highlights: message.body === row.message.body ? row.highlights : [] };
        }).filter(row => !row.message.blocked);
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
        const asked = revisions.sequence;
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
        shownPages = 1;
        state.rooms = {};
        state.rows = shown(values, asked);
        takePage(page, values.length);
    }

    /**
     * Reads the search on screen again, as many pages as are held, and lays the answer in place once
     * it is whole, so the person keeps their place. A search asked meanwhile is the newer answer. A
     * read that fails says so over the rows, with Try again.
     */
    async function rereadRows(searchAsk: SearchAsk): Promise<void> {
        const thisAsk = generation;
        const thisRead = ++rowsRead;
        const asked = revisions.sequence;
        const pages: Record<string, unknown>[] = [];
        const read: unknown[] = [];
        let cursor: string | null = null;
        do {
            const result = await send(searchAsk, cursor);
            if (isStopped || thisAsk !== generation || thisRead !== rowsRead) {
                return;
            }
            if (!result.ok) {
                state.error = result.error;
                return;
            }
            const page = (result.data && typeof result.data === "object" ? result.data : {}) as Record<string, unknown>;
            pages.push(page);
            read.push(...Array.isArray(page.results) ? page.results : []);
            cursor = page.has_more === true && typeof page.cursor === "string" ? page.cursor : null;
        } while (cursor !== null && pages.length < shownPages);

        const listed = new Set<number>();
        state.rooms = {};
        state.rows = shown(read, asked).filter(row => !listed.has(row.message.id) && listed.add(row.message.id));
        pages.forEach(page => takePage(page, Array.isArray(page.results) ? page.results.length : 0));
        shownPages = pages.length;
    }

    /**
     * Runs the search again under changed filters: the words in the field, or the last words run
     * when the field holds too few to search, so a filter never changes its chip but not the rows.
     * Before any search has run, nothing is asked.
     */
    function rerun(previous = state.ranQuery): Promise<void> {
        const typed = state.query.trim();
        const query = typed.length >= searchQueryMin ? typed : previous;
        return previous !== null && query !== null ? runQuery(query) : Promise.resolve();
    }

    /** Whether a person is someone the reader blocked, by the alias a file names them under. */
    function isBlockedSender(aliasGuid: string | null | undefined): boolean {
        const sender: Partial<TimelineMessage> = { person_alias_guid: aliasGuid ?? null, message_type: "text" };
        return mask(sender).blocked === true;
    }

    /** Writes a page's files, a blocked sender's left out. */
    function shownFiles(values: unknown[], asked: number): FileRow[] {
        return values
            .map(readFile)
            .filter((row): row is FileRow => row !== null && !revisions.withdrawnSince(row.message_id, asked) && !isBlockedSender(row.sender?.person_alias_guid));
    }

    /** A new listing of the open conversation for the words, under the filters as they stand now. */
    function filesAskFor(query: string): FilesAsk | null {
        if (!state.channelId) {
            return null;
        }

        const name = query.trim().slice(0, fileNameMax);
        return {
            p_channel_id: state.channelId,
            p_kind: state.files.type === "any" ? null : state.files.type,
            p_query: name === "" ? null : name,
            p_from: state.from?.person_alias_guid ?? null,
            p_since: searchDateSince(state.date, now())
        };
    }

    function sendFiles(filesAsk: FilesAsk, before: number | null): Promise<CallResult> {
        return call("chat_list_files", { ...filesAsk, p_before: before, p_limit: filesPageSize });
    }

    /**
     * Reads Files' first page. A read the person asked for at once, Files chosen, a room switch or
     * a chip changed, shows the skeleton; one typing asked keeps the rows on screen until its
     * answer replaces them, so the list never blinks as a name is typed. A listing continued, whole
     * until now, is read again in place: the older rows stay where the page read meets them, unless
     * every page held is asked for, as when any row may be out of date.
     */
    async function readFiles(isFresh: boolean, continued: FilesAsk | null = null, isWhole = false): Promise<void> {
        const filesAsk = continued ?? filesAskFor(state.files.query);
        if (isStopped || !filesAsk) {
            return;
        }

        const turn = ++filesTurn;
        const files = state.files;
        files.error = null;
        files.moreError = null;
        files.isLoadingMore = false;
        if (isFresh) {
            files.isLoading = true;
        }

        const asked = revisions.sequence;
        files.channelId = filesAsk.p_channel_id;
        const newestHeld = continued && !isWhole ? files.rows[0]?.message_id ?? 0 : 0;
        const sent = arrivals = new Map<number, Partial<MessageCreatedEvent & TimelineMessage>>();
        const read: unknown[] = [];
        let cursor: number | null = null;
        do {
            const result = await sendFiles(filesAsk, cursor);
            if (isStopped || turn !== filesTurn) {
                return;
            }
            if (!result.ok) {
                arrivals = null;
                files.isLoading = false;
                files.error = result.error;
                return;
            }
            const page = (result.data && typeof result.data === "object" ? result.data : {}) as Record<string, unknown>;
            read.push(...Array.isArray(page.files) ? page.files : []);
            cursor = typeof page.cursor === "number" ? page.cursor : null;
        } while (continued && isWhole && cursor !== null && (files.cursor === null || cursor > files.cursor));

        arrivals = null;
        files.isLoading = false;
        // The list on screen is replaced, so a page asked of it meanwhile is its own and is dropped.
        shownFilesAsk = { ...filesAsk };
        files.isLoadingMore = false;
        files.moreError = null;
        files.shownQuery = filesAsk.p_query ?? "";
        const oldest = cursor ?? 0;
        const isMet = cursor !== null && newestHeld >= oldest;
        const older = isMet ? files.rows.filter(row => row.message_id < oldest) : [];
        files.rows = [...shownFiles(read, asked), ...older];
        sent.forEach((message, id) => {
            if (!revisions.withdrawnSince(id, asked)) {
                addSent(message, id);
            }
        });
        files.cursor = isMet ? files.cursor : cursor;
        files.hasMore = files.cursor !== null;
        files.currentId = continued ? files.currentId : null;
    }

    /** Reads Files again at once, dropping a pause typing began; rows of another room go first. */
    function readFilesNow(): Promise<void> {
        typing.cancel();
        if (state.files.channelId !== state.channelId) {
            state.files.rows = [];
        }

        return readFiles(true);
    }

    /**
     * A change made while Messages is shown leaves Files' rows behind: they go, with any read on
     * its way, so Files reads afresh when it is chosen rather than showing a list the change undid.
     */
    function leaveFilesBehind(): void {
        typing.cancel();
        filesTurn++;
        arrivals = null;
        shownFilesAsk = null;
        Object.assign(state.files, { rows: [], channelId: null, hasMore: false, cursor: null, isLoading: false, isLoadingMore: false, error: null, moreError: null });
    }

    /**
     * A conversation's results are its own: once no conversation is shown, as when the reader is
     * removed or banned and the timeline closes, its messages and files go with any answer on its
     * way, so nothing the reader may no longer read stays on screen. The words typed stay theirs.
     */
    function leaveConversation(): void {
        generation++;
        shownAsk = null;
        Object.assign(state, {
            channelId: null,
            ranQuery: null,
            rows: [],
            rooms: {},
            hasMore: false,
            isShortPage: false,
            cursor: null,
            isLoading: false,
            isLoadingMore: false,
            error: null,
            moreError: null,
            currentId: null
        });
        leaveFilesBehind();
    }

    /** Files follows a change to what it lists: read again when shown, else read when chosen. */
    function filesFollow(): Promise<void> {
        if (state.scope !== "conversation") {
            return Promise.resolve();
        }

        if (state.subject === "files") {
            return readFilesNow();
        }

        leaveFilesBehind();
        return Promise.resolve();
    }

    async function loadMoreFiles(): Promise<void> {
        const files = state.files;
        const filesAsk = shownFilesAsk;
        const before = files.cursor;
        if (isStopped || filesAsk === null || before === null || files.isLoading || files.isLoadingMore) {
            return;
        }

        const turn = filesTurn;
        files.isLoadingMore = true;
        files.moreError = null;
        const asked = revisions.sequence;
        const result = await sendFiles(filesAsk, before);
        // A page continues the list it was asked of: a list read since, a typed name's among them,
        // has its own cursor, and this page's files would sit under it unfiltered.
        if (isStopped || turn !== filesTurn || filesAsk !== shownFilesAsk) {
            return;
        }

        files.isLoadingMore = false;
        if (!result.ok) {
            files.moreError = result.error;
            return;
        }

        // A file heard live between pages may be on the next page too; never list it twice.
        const page = (result.data && typeof result.data === "object" ? result.data : {}) as Record<string, unknown>;
        const held = new Set(files.rows.map(row => row.id));
        files.rows = [...files.rows, ...shownFiles(Array.isArray(page.files) ? page.files : [], asked).filter(row => !held.has(row.id))];
        files.cursor = typeof page.cursor === "number" ? page.cursor : null;
        files.hasMore = files.cursor !== null;
    }

    /**
     * A message sent in the room: its photos and files join the top, in the order sent, where the
     * listing on screen would hold them. From names a person, whom the platform matches under every
     * alias; live, a file is held to the one alias From was chosen by, and a file sent under
     * another of that person's aliases is listed at the next read.
     */
    function addSent(message: Partial<MessageCreatedEvent & TimelineMessage>, messageId: number): void {
        const filesAsk = shownFilesAsk;
        const files = state.files;
        if (!filesAsk || message.blocked || (message.visibility ?? "visible") !== "visible" || isBlockedSender(message.person_alias_guid)
            || files.rows.some(row => row.message_id === messageId)) {
            return;
        }

        if (filesAsk.p_from !== null && message.person_alias_guid?.toLowerCase() !== filesAsk.p_from.toLowerCase()) {
            return;
        }

        const name = filesAsk.p_query?.toLowerCase() ?? "";
        const sender = message.person_alias_guid
            ? { person_alias_guid: message.person_alias_guid, nick_name: message.sender_nick_name ?? null, last_name: message.sender_last_name ?? null, avatar_url: message.sender_avatar_url ?? null }
            : null;
        const added: FileRow[] = (Array.isArray(message.attachments) ? message.attachments : [])
            .filter(isFileItem)
            .filter(item => filesAsk.p_kind === null || (filesAsk.p_kind === "photo") === (item.kind === "image"))
            .filter(item => name === "" || item.name.toLowerCase().includes(name))
            .map(item => ({ ...item, message_id: messageId, parent_id: message.parent_id ?? null, sender, sent_at: message.created_at ?? "" }));
        if (added.length > 0) {
            files.rows = [...added, ...files.rows];
        }
    }

    /** Reads Files again in place while it is shown, every page held when any row may be out of date; its rows go when it is not. */
    function rereadFiles(isWhole: boolean): void {
        if (isStopped || !isShown || !state.files.channelId) {
            return;
        }
        if (state.subject !== "files") {
            leaveFilesBehind();
            return;
        }
        // Rows are trusted down from the newest only when no read was out or had failed: a file
        // heard live since would sit above a gap.
        void readFiles(false, arrivals === null && !state.files.error ? shownFilesAsk : null, isWhole);
    }

    /** The next page of the messages' search on screen. */
    async function loadMoreMessages(): Promise<void> {
        const searchAsk = shownAsk;
        const cursor = state.cursor;
        if (isStopped || searchAsk === null || !cursor || state.isLoading || state.isLoadingMore) {
            return;
        }

        const thisAsk = generation;
        state.isLoadingMore = true;
        state.moreError = null;
        const asked = revisions.sequence;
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
        state.rows = [...state.rows, ...shown(values, asked).filter(row => !held.has(row.message.id))];
        shownPages++;
        takePage(page, values.length);
    }

    revisions.register(dependencies.mask, (channelId, id, update, withdrawn) => {
        if (withdrawn && state.files.channelId === channelId) {
            state.files.rows = state.files.rows.filter(file => file.message_id !== id);
        }
        const row = state.rows.find(item => item.channel_id === channelId && item.message.id === id);
        if (row) {
            const before = row.message.body;
            update(row.message);
            if (before !== row.message.body) {
                row.highlights = [];
            }
        }
    },
    // Files lists the conversation on screen alone, and goes with it as it closes.
    (channelId, isRefused) => {
        const kept = state.rows.filter(row => row.channel_id !== channelId);
        const isShort = kept.length < state.rows.length || state.isLoading || state.isLoadingMore;
        state.rows = kept;
        if (isShown && isShort && !isRefused && state.ranQuery !== null) {
            void runQuery(state.ranQuery);
        }
    },
    // the rows and files of someone blocked go
    () => {
        maskHeld(state.rows.map(row => row.message), mask);
        if (state.rows.some(row => row.message.blocked)) {
            state.rows = state.rows.filter(row => !row.message.blocked);
        }
        if (state.files.rows.some(row => isBlockedSender(row.sender?.person_alias_guid))) {
            state.files.rows = state.files.rows.filter(row => !isBlockedSender(row.sender?.person_alias_guid));
        }
    });

    return {
        state,

        begin: (options): Promise<void> => {
            isShown = true;
            generation++;
            shownAsk = null;
            typing.cancel();
            filesTurn++;
            arrivals = null;
            shownFilesAsk = null;
            Object.assign(state, {
                query: options.query ?? "",
                ranQuery: null,
                scope: options.scope,
                channelId: options.channelId,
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
                currentId: null,
                subject: "messages",
                files: noFiles()
            });
            const query = (options.query ?? "").trim();
            return query.length >= searchQueryMin ? runQuery(query) : Promise.resolve();
        },

        setQuery: (text): void => {
            state.query = text;
            state.fieldNote = null;
        },

        // Enter: a message search, or on Files the name typed, asked at once without the pause and
        // with the rows kept until its answer, as typing asks.
        run: (): Promise<void> => {
            if (state.subject === "files") {
                typing.cancel();
                return readFiles(false);
            }

            const query = state.query.trim();
            if (query.length < searchQueryMin) {
                state.fieldNote = "Type at least 2 letters.";
                return Promise.resolve();
            }

            return runQuery(query);
        },

        // From and Date mean one thing in both lists, so each change reaches both.
        setFrom: async (person): Promise<void> => {
            state.from = person;
            await Promise.all([rerun(), filesFollow()]);
        },

        setDate: async (date): Promise<void> => {
            state.date = date;
            await Promise.all([rerun(), filesFollow()]);
        },

        // Results never move live: only a search of the conversation follows a switch, and runs
        // there, and Files with it. A search of every conversation keeps its rows, since a result
        // opened switches room.
        channelShown: async (channelId): Promise<void> => {
            if (channelId === state.channelId || (!channelId && state.scope !== "conversation")) {
                return;
            }

            if (state.scope !== "conversation") {
                state.channelId = channelId;
                return;
            }

            const previous = state.ranQuery;
            leaveConversation();
            if (channelId) {
                state.channelId = channelId;
                await Promise.all([rerun(previous), filesFollow()]);
            }
        },

        loadMore: (): Promise<void> => state.subject === "files" ? loadMoreFiles() : loadMoreMessages(),

        refresh: (): Promise<void> => {
            if (state.subject === "files") {
                return readFilesNow();
            }

            return state.ranQuery !== null ? runQuery(state.ranQuery) : Promise.resolve();
        },

        opened: (messageId): void => {
            state.currentId = messageId;
        },

        // Files are listed per conversation, so Activity's search across every one has no Files.
        setSubject: (subject): Promise<void> => {
            if (isStopped || state.scope !== "conversation") {
                return Promise.resolve();
            }

            state.subject = subject;
            return subject === "files" && state.files.channelId !== state.channelId ? readFilesNow() : Promise.resolve();
        },

        setFileQuery: (text): void => {
            state.files.query = text;
            if (state.subject === "files") {
                typing.set(text);
            }
        },

        setType: (type): Promise<void> => {
            state.files.type = type;
            return filesFollow();
        },

        openedFile: (fileId): void => {
            state.files.currentId = fileId;
        },

        // A deleted, hidden or moderated message's files leave; an edit changes no file.
        applyEvent: (channelId, event, payload): void => {
            if (isStopped) {
                return;
            }
            if (event !== "message.created") {
                revisions.apply(channelId, event, payload);
                return;
            }
            const message = payload as Partial<MessageCreatedEvent & TimelineMessage> | null;
            if (state.scope === "conversation" && channelId === state.files.channelId && typeof message?.id === "number") {
                if (message.attachments?.length) {
                    arrivals?.set(message.id, message);
                    addSent(message, message.id);
                }
            }
        },

        rejoined: (channelId): void => {
            if (channelId === state.files.channelId) {
                rereadFiles(false);
            }
        },

        close: (): void => {
            isShown = false;
            generation++;
            state.isLoading = false;
            state.isLoadingMore = false;
            typing.cancel();
            filesTurn++;
            arrivals = null;
            state.files.isLoading = false;
            state.files.isLoadingMore = false;
        },

        resync: async (rooms): Promise<ChatError | null> => {
            if (isStopped) {
                return null;
            }
            if (!rooms && state.files.error && isConnectionCause(state.files.error)) {
                void readFiles(true);
            }
            else if (!rooms) {
                rereadFiles(true);
            }
            // rows kept under a failure are as old as any, so the search that failed runs again for them too
            const isHeld = isShown && state.rows.some(row => !rooms || rooms.has(row.channel_id));
            if (state.error && state.ranQuery !== null && (isHeld || (!rooms && isConnectionCause(state.error)))) {
                await runQuery(state.ranQuery);
            }
            // a search on its way brings the newer answer
            else if (!state.error && isHeld && shownAsk && !state.isLoading) {
                await rereadRows(shownAsk);
            }
            else {
                return null;
            }
            return state.error;
        },

        stop: (): void => {
            isStopped = true;
            generation++;
            filesTurn++;
            arrivals = null;
            typing.stop();
        }
    };
}
