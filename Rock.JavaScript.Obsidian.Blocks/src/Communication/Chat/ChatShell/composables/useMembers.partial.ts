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
// The members panel's roster: who is in a room, a page at a time in the platform's order (leaders
// first, then by name), and a search of the whole room.
//
// Nothing here is live: the roster is fetched on open, on Load more and on Try again, so a change
// made elsewhere shows at the next fetch. A query waits for a pause in typing and asks the
// platform for the whole room, while the rows already loaded that match show at once; an answer
// older than the newest query is dropped, as is a page meant for a room since closed. Once
// stopped, nothing more is fetched and no answer still on its way reaches the screen.
//
// It also changes who is in the room, through Rock's doors, which decide every change: the
// rights the panel offers are read ahead as the person reaches for the panel so they are there as
// it opens, and kept, so a reopen draws them at once while they are read again, since a promotion
// or a grant made elsewhere reaches only the person it changed; a remove is confirmed and then
// works on its row; and Add people searches the people the room may take. The doors answer in
// their own words, which are shown as they come.
/* eslint-disable @typescript-eslint/naming-convention */
import { reactive } from "vue";
import { failedWords, isConnectionCause, isDoorUndecided } from "../errors.partial";
import { CallResult } from "../platformCall.partial";
import { joinNames } from "../stores/channelStore.partial";
import { ChatError, PersonRow, RosterMember, RosterPage } from "../types.partial";
import { LatestSearch, useLatestSearch } from "./useLatestSearch.partial";
import { ActionNotice } from "./useMessageActions.partial";
import { PlatformLimits } from "./useSession.partial";

/**
 * How long rights read ahead stand in for the open's own read, in milliseconds: long enough to
 * cover reaching for the panel and pressing it, short enough that a last leader or a grant
 * changed elsewhere is never drawn as settled from long before.
 */
export const rightsReadAheadFor = 5000;

/** The room's two searches: the panel's filter, and the last leader's dialog's "Find a member". */
type RoomSearchKey = "search" | "successor";

/** The platform's answer for one query of the whole room. */
export type MemberSearchState = {
    /** The query the rows answer, trimmed; null when no search has been asked. */
    query: string | null;
    rows: RosterMember[];
    hasMore: boolean;
    isSearching: boolean;
    error: ChatError | null;
};

/** A page of the room's people as the lists draw it, and whether more follow. */
type RosterAnswer =
    | { ok: true, members: RosterMember[], hasMore: boolean }
    | { ok: false, error: ChatError };

/** What the roster holds for the panel. */
export type MembersState = {
    /** The room whose roster this is, or null while the panel is closed. */
    channelId: string | null;

    /** The pages loaded so far, browsing with no query. */
    rows: RosterMember[];
    hasMore: boolean;
    isLoading: boolean;
    isLoadingMore: boolean;

    /**
     * Why the first page failed, or null. Members is offered only where the room draws faces for
     * the reader, so a refusal comes only from a room that changed meanwhile, and its panel closes
     * as the room's facts catch up.
     */
    error: ChatError | null;

    /** Why the last later page failed, or null. */
    moreError: ChatError | null;

    /** The filter as typed. */
    query: string;
    search: MemberSearchState;

    /** Whether Rock lets the reader add and remove people here; false until it answers. */
    canManageMembers: boolean;

    /**
     * Rock has not yet answered what the reader may change in this room and nothing is held for
     * it, so the panel draws as loading rather than letting Add people arrive after the list.
     */
    isReadingRights: boolean;

    /** Whether the reader is a Chat Administrator, the only person who may remove a channel's leader. */
    isChatAdministrator: boolean;

    /**
     * The channel's one remaining leader by primary alias, as Rock answered on open; told only to a
     * Chat Administrator, and null where nobody leads or more than one still does.
     */
    lastLeaderPersonAliasGuid: string | null;

    /** Each row's removal while the door works or after it refused, by person. */
    removals: Record<string, MemberRemoval>;

    /** The person a remove confirm or the last leader's dialog asks about, or null. */
    confirming: RosterMember | null;

    /** The last leader's dialog: its search as typed, the platform's answer, and the door's refusal. */
    successorQuery: string;
    successor: MemberSearchState;
    successorRefusal: string | null;

    /**
     * The person asked about is the room's last leader, so the confirm is the dialog that asks who
     * leads next: Rock named them so on open, or refused their removal for want of a successor.
     */
    isSuccessorAsked: boolean;

    /** The Add people dialog. */
    adding: AddPeopleState;
};

/** A row's removal: the door at work, or its refusal, which for a person already gone leaves on dismiss. */
export type MemberRemoval =
    | { kind: "removing" }
    | { kind: "refused", text: string, isStale: boolean };

/** What the Add people dialog holds. */
export type AddPeopleState = {
    isOpen: boolean;

    /** The name as typed. */
    query: string;

    /** The people search's answer for the newest name, or null before one comes. */
    people: PersonRow[] | null;
    isSearching: boolean;
    error: ChatError | null;
    isAdding: boolean;

    /** Why the door added nobody, naming the person it would not take when it named one. */
    refusal: { text: string, personAliasGuid: string | null } | null;
};

/** What one of Rock's membership doors answers. */
export type MembershipAnswer = {
    code?: string | null;
    message?: string | null;
    isPending: boolean;

    /** The person the door would not add, when that is its refusal. */
    personAliasGuid?: string | null;
};

/** What Rock says the reader may change about a room, as its members door answers. */
export type MemberRights = {
    canManageMembers: boolean;
    canRename: boolean;

    /** The channel's one remaining leader by primary alias; null where nobody leads, more than one does, or the reader may not remove a leader. */
    lastLeaderPersonAliasGuid: string | null;
};

/** Rock's doors that change who is in a room, and the one that says whether the reader may; a page without one offers none of it. */
export type MemberDoors = {
    getRights?: (channelId: string) => Promise<MemberRights>;
    addMembers?: (channelId: string, personAliasGuids: string[]) => Promise<MembershipAnswer>;
    removeMember?: (channelId: string, personAliasGuid: string, replacementPersonAliasGuid: string | null) => Promise<MembershipAnswer>;
};

/** What the roster reaches outside itself. */
export type MembersDependencies = {
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** The room supplies the count, leaders and header faces separately from the roster. */
    refreshFacts?: (channelId: string) => void;

    /** Rock's doors; without them nothing is offered and nothing changes. */
    doors?: MemberDoors;

    /** Shows a toast that is not a failure. */
    notify?: (notice: ActionNotice) => void;

    /** A room's name as the screen shows it, for a toast. */
    titleOf?: (channelId: string) => string;

    isChatAdministrator?: boolean;

    /** Whether the people search keeps to the reader's campus, as the page's setting says. */
    campusOnly?: boolean;

    /** The platform's limits, from the latest token exchange. */
    limits: () => Pick<PlatformLimits, "member_page_size" | "people_search_size">;

    /** Tells the status store the people an answer carried, each with the status it carries; without it nothing is told. */
    told?: (people: readonly unknown[]) => void;
};

/** The roster a shell holds. */
export type Members = {
    state: MembersState;
    open: (channelId: string) => Promise<void>;
    loadMore: () => Promise<void>;
    retry: () => Promise<void>;
    setQuery: (query: string) => void;
    retrySearch: () => Promise<void>;
    close: () => void;
    stop: () => void;

    /**
     * Reads ahead what the reader may change about a room, as they reach for its members, unless
     * it is held or already on its way, so the panel opens with it.
     */
    readAhead: (channelId: string) => void;

    /**
     * Who is in a room, or the room itself, changed on the person's topic: the panel holding that
     * room reads its roster and the reader's rights again, in place.
     */
    roomChanged: (channelId: string | null) => void;

    /**
     * The person's topic was joined again, so a change to any room may have been missed: nothing
     * held stands, and the panel open reads its room again, in place.
     */
    rejoined: () => void;

    /** Opens the remove confirm, or the last leader's dialog, for a person on the roster. */
    askRemove: (personAliasGuid: string) => void;
    cancelRemove: () => void;

    /** Removes the person confirmed, naming who leads next when they are the last leader. */
    remove: (replacementPersonAliasGuid?: string | null) => Promise<void>;
    dismissRemoval: (personAliasGuid: string) => void;
    setSuccessorQuery: (query: string) => void;
    openAdd: () => void;
    closeAdd: () => void;
    setAddQuery: (query: string) => void;

    /** Asks Add people's failed name again at once, for its Try again. */
    retryAdd: () => Promise<void>;
    add: (people: PersonRow[]) => Promise<void>;
};

/** A search not asked. */
function noSearch(): MemberSearchState {
    return { query: null, rows: [], hasMore: false, isSearching: false, error: null };
}

/** The roster of no room, which the panel starts from and every open returns to. */
function emptyState(): MembersState {
    return {
        channelId: null,
        rows: [],
        hasMore: false,
        isLoading: false,
        isLoadingMore: false,
        error: null,
        moreError: null,
        query: "",
        search: noSearch(),
        canManageMembers: false,
        isReadingRights: false,
        isChatAdministrator: false,
        lastLeaderPersonAliasGuid: null,
        removals: {},
        confirming: null,
        successorQuery: "",
        successor: noSearch(),
        successorRefusal: null,
        isSuccessorAsked: false,
        adding: noAdding()
    };
}

/** The search answered for a query: the matches the loaded rows hold until the platform's answer comes. */
function matchesFor(rows: RosterMember[], search: MemberSearchState, query: string): RosterMember[] {
    const trimmed = query.trim();
    if (!trimmed) {
        return rows;
    }

    return search.query === trimmed && !search.isSearching && !search.error ? search.rows : rows.filter(member => isMatch(member, trimmed));
}

/**
 * Who the last leader's dialog offers to lead next: the room's other members, under its search the
 * whole room's matches once the platform answers, and the loaded matches until then.
 *
 * @param state The roster.
 *
 * @returns The people to choose from.
 */
export function successorChoices(state: MembersState): RosterMember[] {
    const leaving = state.confirming?.person_alias_guid;
    return matchesFor(state.rows, state.successor, state.successorQuery).filter(member => member.person_alias_guid !== leaving);
}

/** A person's name as the panel writes it. */
function fullNameOf(person: { nick_name: string | null, last_name: string | null }): string {
    return `${person.nick_name ?? ""} ${person.last_name ?? ""}`.trim() || "Someone";
}

/** No Add people dialog. */
function noAdding(): AddPeopleState {
    return { isOpen: false, query: "", people: null, isSearching: false, error: null, isAdding: false, refusal: null };
}

/**
 * Whether a person matches a query by the platform's own rule: their nick name, their last name
 * or their whole name starts with it, in any letter case.
 *
 * @param member The person.
 * @param query The query, trimmed.
 *
 * @returns True when they match.
 */
function isMatch(member: RosterMember, query: string): boolean {
    const typed = query.toLowerCase();
    const nick = (member.nick_name ?? "").toLowerCase();
    const last = (member.last_name ?? "").toLowerCase();
    return nick.startsWith(typed) || last.startsWith(typed) || `${nick} ${last}`.startsWith(typed);
}

/**
 * What the panel lists: the loaded roster with no query; under one, the platform's answer once it
 * has come for that query, and until then the loaded rows that match.
 *
 * @param state The roster.
 *
 * @returns The rows to list.
 */
export function shownMembers(state: MembersState): RosterMember[] {
    return matchesFor(state.rows, state.search, state.query);
}

/**
 * Where the search for the query typed is.
 *
 * @param state The roster.
 *
 * @returns Searching while its answer has not come, answered or failed once it has, or null with no query.
 */
export function searchStatus(state: MembersState): "searching" | "answered" | "failed" | null {
    const query = state.query.trim();
    if (!query) {
        return null;
    }

    if (state.search.query !== query || state.search.isSearching) {
        return "searching";
    }

    return state.search.error ? "failed" : "answered";
}


/**
 * Creates the roster.
 *
 * @param dependencies What the roster reaches outside itself.
 *
 * @returns The roster.
 */
export function createMembers(dependencies: MembersDependencies): Members {
    const isChatAdministrator = dependencies.isChatAdministrator ?? false;
    const state = reactive<MembersState>({ ...emptyState(), isChatAdministrator }) as MembersState;
    const notify = (notice: ActionNotice): void => dependencies.notify?.(notice);

    let isStopped = false;

    // Each open, close and stop moves this on, so a page, a right or a door's answer meant for a
    // room since left is dropped.
    let rosterGeneration = 0;

    // Each read of the roster has a number, and an answer counts unless one asked later has landed,
    // so an older read never lands last and a newer one that fails costs nothing already asked.
    let rosterAsked = 0;
    let rosterLanded = 0;

    // Everyone taken off the open roster, in order, so an answer asked before one of them went,
    // which still lists them, leaves them out.
    let taken: string[] = [];

    // The Add people dialog's count, which every open, close and stop moves on, so an add answered
    // after the dialog closed reaches nothing.
    let addGeneration = 0;

    // The panel's filter, the last leader's dialog's "Find a member" and Add people's name each
    // search through the chat's search while typing: its one pause, and only the newest query's
    // answer kept. Each one's ask still on its way, which Try again and Load more wait for.
    const asking: Record<RoomSearchKey | "add", Promise<unknown>> = { search: Promise.resolve(), successor: Promise.resolve(), add: Promise.resolve() };
    const roomSearches: Record<RoomSearchKey, LatestSearch<RosterAnswer>> = { search: roomSearch("search"), successor: roomSearch("successor") };
    const addSearch = useLatestSearch<CallResult>(query => track("add", dependencies.call("chat_search_people", {
        p_query: query,
        p_limit: dependencies.limits().people_search_size,
        p_campus_only: dependencies.campusOnly ?? false,
        p_channel_id: state.channelId
    })), { onAnswer: answerAdd });

    // Rock's answer for each room asked this session, kept so a reopen draws its rights on the
    // first frame, with when it was asked and whether it was read ahead with no open drawing it
    // yet: only such an answer, asked within rightsReadAheadFor, serves an open, which spends it,
    // and every other open reads again. The read on its way for each, which a second ask joins,
    // an open's join spending it; and a count each change moves on, so an answer asked before it
    // is not kept.
    const heldRights = new Map<string, { rights: MemberRights, askedAt: number, isAhead: boolean }>();
    const rightsReads = new Map<string, { done: Promise<void>, isAhead: boolean }>();
    const rightsGenerations = new Map<string, number>();

    /** How many people a page holds, as the platform sets it; a shorter page is the last. */
    function pageSize(): number {
        return dependencies.limits().member_page_size;
    }

    /** People an answer named, without whoever was taken off the roster since it was asked. */
    function withoutTaken(members: RosterMember[], takenBefore: number): RosterMember[] {
        const takenSince = taken.slice(takenBefore);
        return members.filter(member => !takenSince.includes(member.person_alias_guid));
    }

    /**
     * One page of the room's people after a person given, for a query or none. Its people are told
     * to the status store as it lands, before any caller holds the rows, so none draws before its
     * status; a page a newer read overtakes is told too, since the store keeps each person's newest.
     * Whoever was taken off the roster since it was asked is left out of it.
     */
    async function fetchPage(channelId: string, after: RosterMember | undefined, query: string | null): Promise<RosterAnswer> {
        const takenBefore = taken.length;
        const result = await dependencies.call("chat_list_members", {
            p_channel_id: channelId,
            p_after: after?.person_alias_guid ?? null,
            p_limit: pageSize(),
            p_query: query
        });
        if (!result.ok) {
            return { ok: false, error: result.error };
        }

        const members = (result.data as Partial<RosterPage> | null)?.members ?? [];
        dependencies.told?.(members);
        return {
            ok: true,
            members: withoutTaken(members, takenBefore),
            hasMore: members.length >= pageSize()
        };
    }

    /** Reads the roster with nothing of it on screen, as it opens or is tried again. */
    async function loadFirstPage(): Promise<void> {
        const channelId = state.channelId;
        if (isStopped || !channelId) {
            return;
        }

        state.isLoading = true;
        state.error = null;
        await readRoster(channelId);
    }

    /**
     * Reads the roster, as many people as are loaded and at least a page, page by page, so a list
     * read again in place keeps its length and the row focus is on stays drawn while that person
     * is still there. A failure keeps what is shown; with nothing shown, the newest read's is said.
     */
    async function readRoster(channelId: string): Promise<void> {
        const generation = rosterGeneration;
        const number = ++rosterAsked;
        const takenBefore = taken.length;
        const wanted = Math.max(state.rows.length, 1);
        const read: RosterMember[] = [];
        let hasMore = true;
        while (hasMore && read.length < wanted) {
            const result = await fetchPage(channelId, read[read.length - 1], null);
            if (isStopped || generation !== rosterGeneration || number < rosterLanded) {
                return;
            }
            if (!result.ok) {
                if (state.isLoading && number === rosterAsked) {
                    state.isLoading = false;
                    state.error = result.error;
                }
                return;
            }

            // A person who joined between pages can shift the keyset by a row; never list them twice.
            const held = new Set(read.map(member => member.person_alias_guid));
            read.push(...result.members.filter(member => !held.has(member.person_alias_guid)));
            hasMore = result.hasMore;
            // a newer read reads the pages left
            if (hasMore && read.length < wanted && number !== rosterAsked) {
                return;
            }
        }

        rosterLanded = number;
        // someone may have been taken off after the page that named them landed
        state.rows = withoutTaken(read, takenBefore);
        state.hasMore = hasMore;
        // the roster read whole, so a first page that failed, as offline, is no longer the panel's to say
        state.error = null;
        state.isLoading = false;
    }

    /** Draws what is held for the room on screen; nothing held, after a failed read, is a no. */
    function showRights(channelId: string): void {
        if (state.channelId !== channelId) {
            return;
        }

        const rights = heldRights.get(channelId)?.rights;
        state.canManageMembers = rights?.canManageMembers === true;
        state.lastLeaderPersonAliasGuid = rights?.lastLeaderPersonAliasGuid?.toLowerCase() ?? null;
        state.isReadingRights = false;
    }

    /**
     * Asks Rock whether the reader may change who is in a room, joining a read already on its way.
     * A read asked ahead of an open is kept for one open to come; any other ask, joining one or not,
     * is drawn as it lands and serves nothing later.
     */
    function readRights(channelId: string, isAhead: boolean): Promise<void> {
        const door = dependencies.doors?.getRights;
        const inFlight = rightsReads.get(channelId);
        if (!door || isStopped) {
            return Promise.resolve();
        }
        if (inFlight) {
            inFlight.isAhead &&= isAhead;
            return inFlight.done;
        }

        const generation = rightsGenerations.get(channelId) ?? 0;
        // The answer is as old as its ask, so a slow door never makes it look newer than it is.
        const askedAt = Date.now();
        const read = { done: Promise.resolve(), isAhead };
        read.done = (async (): Promise<void> => {
            let rights: MemberRights | null = null;
            try {
                rights = await door(channelId);
            }
            catch {
                // Intentionally ignored: with no answer nothing is offered, and the doors still decide.
            }

            if (isStopped || (rightsGenerations.get(channelId) ?? 0) !== generation) {
                return;
            }

            rightsReads.delete(channelId);
            if (rights) {
                heldRights.set(channelId, { rights, askedAt, isAhead: read.isAhead });
            }
            showRights(channelId);
        })();
        rightsReads.set(channelId, read);
        return read.done;
    }

    /** Whether rights held for a room were read ahead for an open still to come, and recently enough to serve it. */
    function isReadAheadFresh(channelId: string): boolean {
        const held = heldRights.get(channelId);
        return !!held && held.isAhead && Date.now() - held.askedAt < rightsReadAheadFor;
    }

    /** Forgets what is held or on its way for a room whose people or roles may have changed. */
    function forgetRights(channelId: string): void {
        rightsGenerations.set(channelId, (rightsGenerations.get(channelId) ?? 0) + 1);
        rightsReads.delete(channelId);
        heldRights.delete(channelId);
    }

    /**
     * Reads the open room's roster and the reader's rights again in place, keeping what it shows
     * until the answers come, as after the panel's own add or remove.
     */
    function rereadOpen(channelId: string): Promise<unknown> {
        return Promise.all([readRoster(channelId), readRights(channelId, false)]);
    }

    /** The query typed for one of the room's searches. */
    function typedQuery(key: RoomSearchKey): string {
        return key === "search" ? state.query : state.successorQuery;
    }

    /** Keeps a search's ask as the one on its way, for a caller that waits for its answer. */
    function track<T>(key: RoomSearchKey | "add", asked: Promise<T>): Promise<T> {
        asking[key] = asked;
        return asked;
    }

    /**
     * One of the room's searches. Its first page is drawn as searching from the moment it is asked;
     * a further page follows the search's own keyset, after its last row.
     */
    function roomSearch(key: RoomSearchKey): LatestSearch<RosterAnswer> {
        return useLatestSearch<RosterAnswer>((query, _signal, page) => {
            if (page === 1) {
                state[key] = { query, rows: [], hasMore: false, isSearching: true, error: null };
            }

            const rows = state[key].rows;
            return track(key, fetchPage(state.channelId as string, page === 1 ? undefined : rows[rows.length - 1], query));
        }, { onAnswer: (result, query, page) => answerRoom(key, result, query, page) });
    }

    /** Draws the newest answer of one of the room's searches: its first page, or one more under the filter. */
    function answerRoom(key: RoomSearchKey, result: RosterAnswer, query: string, page: number): void {
        if (page > 1) {
            state.isLoadingMore = false;
            if (!result.ok) {
                state.moreError = result.error;
                return;
            }

            state.search = { ...state.search, rows: [...state.search.rows, ...result.members], hasMore: result.hasMore };
            return;
        }

        if (!result.ok) {
            state[key] = { query, rows: [], hasMore: false, isSearching: false, error: result.error };
            return;
        }

        state[key] = { query, rows: result.members, hasMore: result.hasMore, isSearching: false, error: null };
    }

    /** Searches the room for the query just typed, or empties the search for a blank one. */
    function typeQuery(key: RoomSearchKey): void {
        const query = typedQuery(key).trim();
        // A query of only spaces is the plain roster, which is already loaded.
        if (!query || !state.channelId) {
            roomSearches[key].cancel();
            state[key] = noSearch();
            return;
        }

        roomSearches[key].set(query);
    }

    /** The next page of the search answered, after its last row. */
    async function loadMoreMatches(): Promise<void> {
        const search = state.search;
        if (!search.query || !search.hasMore || search.isSearching || state.isLoadingMore || roomSearches.search.busy) {
            return;
        }

        state.isLoadingMore = true;
        state.moreError = null;
        roomSearches.search.more();
        await asking.search;
    }

    /** Draws the people search's newest answer for the name typed in Add people. */
    function answerAdd(result: CallResult): void {
        state.adding.isSearching = false;
        if (!result.ok) {
            state.adding.error = result.error;
            state.adding.people = null;
            return;
        }

        const people = (result.data as { people?: PersonRow[] } | null)?.people ?? [];
        dependencies.told?.(people);
        state.adding.people = people;
    }

    /** Drops every search's pause and ask still on its way. */
    function cancelSearches(): void {
        roomSearches.search.cancel();
        roomSearches.successor.cancel();
        addSearch.cancel();
    }

    /**
     * Asks one of Rock's doors. Rock answering without the door's result, or not at all, decided
     * nothing, so it is null: unreached, which the caller words as its own failure.
     */
    async function askDoor(ask: () => Promise<MembershipAnswer>): Promise<MembershipAnswer | null> {
        try {
            const answer = await ask();
            return isDoorUndecided(answer.code) ? null : answer;
        }
        catch {
            return null;
        }
    }

    /** Takes a person off the roster and any search showing them, as the door has taken them out of the room. */
    function dropRow(personAliasGuid: string): void {
        taken.push(personAliasGuid);
        const isOther = (member: RosterMember): boolean => member.person_alias_guid !== personAliasGuid;
        state.rows = state.rows.filter(isOther);
        state.search = { ...state.search, rows: state.search.rows.filter(isOther) };
        delete state.removals[personAliasGuid];
    }

    /**
     * The panel closed: no room is open and everything on its way is dropped, but what the panel
     * draws stays, so it slides out showing its roster, its filter and its search, or its loading
     * rows, rather than an empty list. The next open starts from nothing.
     */
    function close(): void {
        const { rows, hasMore, isLoading, error, query, search, canManageMembers } = state;
        reset();
        Object.assign(state, { rows, hasMore, isLoading, error, query, search: { ...search, isSearching: false }, canManageMembers });
    }

    /** Empties the roster and drops anything still on its way. */
    function reset(): void {
        rosterGeneration++;
        addGeneration++;
        taken = [];
        cancelSearches();
        Object.assign(state, emptyState(), { isChatAdministrator });
    }

    return {
        state,

        open: async (channelId): Promise<void> => {
            if (isStopped) {
                return;
            }

            // Every open reads the roster afresh. The reader's rights are drawn at once when held
            // and read again beside it, joining a read on its way, unless read ahead for this open
            // moments ago; with nothing held they are said to be on their way, and the panel holds
            // only its foot for them.
            reset();
            state.channelId = channelId;
            dependencies.refreshFacts?.(channelId);
            const held = heldRights.get(channelId);
            if (held) {
                showRights(channelId);
                const isServed = isReadAheadFresh(channelId);
                held.isAhead = false;
                await Promise.all([loadFirstPage(), isServed ? Promise.resolve() : readRights(channelId, false)]);
                return;
            }

            state.isReadingRights = !!dependencies.doors?.getRights;
            await Promise.all([loadFirstPage(), readRights(channelId, false)]);
        },

        loadMore: async (): Promise<void> => {
            const channelId = state.channelId;
            if (isStopped || !channelId) {
                return;
            }

            if (state.query.trim()) {
                await loadMoreMatches();
                return;
            }

            if (!state.hasMore || state.isLoadingMore || state.isLoading) {
                return;
            }

            const generation = rosterGeneration;
            const last = state.rows[state.rows.length - 1];
            state.isLoadingMore = true;
            state.moreError = null;
            const result = await fetchPage(channelId, last, null);
            if (isStopped || generation !== rosterGeneration) {
                return;
            }

            state.isLoadingMore = false;
            if (!result.ok) {
                state.moreError = result.error;
                return;
            }
            // read again meanwhile and ending on somebody else, the list would miss those between
            if (state.rows[state.rows.length - 1]?.person_alias_guid !== last?.person_alias_guid) {
                return;
            }

            // A person who joined between pages can shift the keyset by a row; never list them twice.
            const held = new Set(state.rows.map(member => member.person_alias_guid));
            state.rows = [...state.rows, ...result.members.filter(member => !held.has(member.person_alias_guid))];
            state.hasMore = result.hasMore;
        },

        retry: loadFirstPage,

        setQuery: (query): void => {
            if (isStopped) {
                return;
            }

            state.query = query;
            state.isLoadingMore = false;
            state.moreError = null;
            typeQuery("search");
        },

        retrySearch: async (): Promise<void> => {
            if (isStopped) {
                return;
            }

            const query = state.query.trim();
            if (!query || !state.channelId) {
                return;
            }

            roomSearches.search.set(query, { isAtOnce: true });
            await asking.search;
        },

        close,

        roomChanged: (channelId): void => {
            if (isStopped || !channelId) {
                return;
            }

            // Whoever came or went may have been a leader, and the reader's own role may be what
            // changed, so nothing held for the room stands.
            forgetRights(channelId);
            if (channelId !== state.channelId) {
                return;
            }

            void rereadOpen(channelId);
        },

        rejoined: (): void => {
            if (isStopped) {
                return;
            }

            new Set([...heldRights.keys(), ...rightsReads.keys()]).forEach(channelId => forgetRights(channelId));
            if (state.channelId) {
                void rereadOpen(state.channelId);

                // the panel said a search the connection failed would search once chat is back
                const query = state.query.trim();
                if (query && state.search.error && isConnectionCause(state.search.error)) {
                    roomSearches.search.set(query, { isAtOnce: true });
                }
            }
        },

        // Reached for again, the room is read again for the next open unless it was asked moments ago.
        readAhead: (channelId): void => {
            const held = heldRights.get(channelId);
            if (!isStopped && !(held && Date.now() - held.askedAt < rightsReadAheadFor)) {
                void readRights(channelId, true);
            }
        },

        stop: (): void => {
            isStopped = true;
            rosterGeneration++;
            addGeneration++;
            roomSearches.search.stop();
            roomSearches.successor.stop();
            addSearch.stop();
        },

        askRemove: (personAliasGuid): void => {
            const member = [...state.rows, ...state.search.rows].find(m => m.person_alias_guid === personAliasGuid);
            if (isStopped || !member) {
                return;
            }

            roomSearches.successor.cancel();
            state.confirming = member;
            state.successorQuery = "";
            state.successor = noSearch();
            state.successorRefusal = null;
            state.isSuccessorAsked = member.person_alias_guid.toLowerCase() === state.lastLeaderPersonAliasGuid;
        },

        cancelRemove: (): void => {
            roomSearches.successor.cancel();
            state.confirming = null;
            state.successorQuery = "";
            state.successor = noSearch();
            state.successorRefusal = null;
            state.isSuccessorAsked = false;
        },

        remove: async (replacementPersonAliasGuid): Promise<void> => {
            const target = state.confirming;
            const channelId = state.channelId;
            if (isStopped || !target || !channelId) {
                return;
            }

            const personAliasGuid = target.person_alias_guid;
            if (state.removals[personAliasGuid]?.kind === "removing") {
                return;
            }

            // The plain confirm gives way to the row at once; the last leader's dialog stays open
            // until the door answers, since its refusal is said there.
            const replacement = replacementPersonAliasGuid ?? null;
            if (!replacement) {
                state.confirming = null;
            }
            state.successorRefusal = null;

            const firstName = target.nick_name || fullNameOf(target);
            const removeFailed = failedWords(`Couldn't remove ${firstName}.`);
            const refuse = (text: string, isStale = false): void => {
                const isAskedInDialog = !!replacement && state.confirming?.person_alias_guid === personAliasGuid;
                if (isAskedInDialog) {
                    delete state.removals[personAliasGuid];
                    state.successorRefusal = text;
                }
                else {
                    state.removals[personAliasGuid] = { kind: "refused", text, isStale };
                }
            };

            const door = dependencies.doors?.removeMember;
            if (!door) {
                refuse(removeFailed.alone);
                return;
            }

            const generation = rosterGeneration;
            state.removals[personAliasGuid] = { kind: "removing" };
            const answer = await askDoor(() => door(channelId, personAliasGuid, replacement));
            if (isStopped || generation !== rosterGeneration) {
                return;
            }

            if (!answer) {
                refuse(removeFailed.alone);
                return;
            }

            // A leader removed with no one named, whom Rock did not name as the last on open, is
            // the last to Rock now: the confirm comes back as the dialog that asks who leads next.
            if (answer.code === "door.bad_request" && !replacement && target.is_leader) {
                delete state.removals[personAliasGuid];
                roomSearches.successor.cancel();
                state.confirming = target;
                state.successorQuery = "";
                state.successor = noSearch();
                state.isSuccessorAsked = true;
                return;
            }

            if (answer.code !== "ok") {
                // The person was gone before the door looked, or the room is one the person may no
                // longer know of, which names nobody: either way the row is stale and leaves once
                // read. A person the door could not find is named, and their row stays.
                const isRoomGone = answer.code === "door.not_found" && !answer.personAliasGuid;
                refuse(answer.message || removeFailed.alone, answer.code === "door.not_member" || isRoomGone);
                return;
            }

            // Pending is done in Rock and leaves the list as well, but chat has not taken it yet and
            // the person can still read the room, so the notice never says it is over.
            if (state.confirming?.person_alias_guid === personAliasGuid) {
                state.confirming = null;
                state.isSuccessorAsked = false;
            }
            dropRow(personAliasGuid);
            dependencies.refreshFacts?.(channelId);
            const pendingRemoval = `Removing ${fullNameOf(target)}. It can take a few minutes to reach chat.`;
            if (!replacement) {
                notify({
                    code: "member.removed",
                    text: answer.isPending ? pendingRemoval : `Removed ${fullNameOf(target)}`,
                    icon: "user-minus"
                });
                return;
            }

            const successor = [...state.rows, ...state.successor.rows].find(m => m.person_alias_guid === replacement);
            state.rows = state.rows.map(m => m.person_alias_guid === replacement ? { ...m, is_leader: true } : m);
            const title = dependencies.titleOf?.(channelId) ?? "";
            const leads = `${successor ? fullNameOf(successor) : "Someone"} is now the leader of ${title}`;
            notify({ code: "member.leader", text: answer.isPending ? `${leads}. ${pendingRemoval}` : leads, icon: "users" });

            // Marked at once, then read again, since Rock may have given the role to more rows than
            // the one shown, and who leads last has changed.
            forgetRights(channelId);
            await rereadOpen(channelId);
        },

        dismissRemoval: (personAliasGuid): void => {
            const removal = state.removals[personAliasGuid];
            if (removal?.kind === "refused" && removal.isStale) {
                dropRow(personAliasGuid);
            }
            else if (removal?.kind === "refused") {
                delete state.removals[personAliasGuid];
            }
        },

        setSuccessorQuery: (query): void => {
            if (isStopped) {
                return;
            }

            state.successorQuery = query;
            typeQuery("successor");
        },

        openAdd: (): void => {
            if (isStopped || !state.channelId) {
                return;
            }

            addGeneration++;
            addSearch.cancel();
            state.adding = { ...noAdding(), isOpen: true };
        },

        closeAdd: (): void => {
            addGeneration++;
            addSearch.cancel();
            state.adding = noAdding();
        },

        setAddQuery: (query): void => {
            if (isStopped) {
                return;
            }

            state.adding.query = query;
            state.adding.error = null;
            const trimmed = query.trim();
            if (!trimmed || !state.channelId) {
                addSearch.cancel();
                state.adding.people = null;
                state.adding.isSearching = false;
                return;
            }

            state.adding.isSearching = true;
            addSearch.set(trimmed);
        },

        retryAdd: async (): Promise<void> => {
            const query = state.adding.query.trim();
            if (isStopped || !query || !state.channelId) {
                return;
            }

            state.adding.error = null;
            state.adding.isSearching = true;
            addSearch.set(query, { isAtOnce: true });
            await asking.add;
        },

        add: async (people): Promise<void> => {
            const channelId = state.channelId;
            if (isStopped || !channelId || state.adding.isAdding || people.length === 0) {
                return;
            }

            const addFailed = failedWords("Couldn't add people.").alone;
            state.adding.refusal = null;
            const door = dependencies.doors?.addMembers;
            if (!door) {
                state.adding.refusal = { text: addFailed, personAliasGuid: null };
                return;
            }

            const generation = addGeneration;
            state.adding.isAdding = true;
            const answer = await askDoor(() => door(channelId, people.map(person => person.person_alias_guid)));
            if (isStopped || generation !== addGeneration) {
                return;
            }

            state.adding.isAdding = false;
            if (!answer) {
                state.adding.refusal = { text: addFailed, personAliasGuid: null };
                return;
            }

            if (answer.code !== "ok") {
                // A refusal naming one of the people chosen says who to take out, so the rest can go.
                const named = answer.personAliasGuid?.toLowerCase();
                const refused = named ? people.find(person => person.person_alias_guid.toLowerCase() === named) : undefined;
                const text = answer.message || addFailed;
                state.adding.refusal = refused
                    ? { text: `${text} Remove ${refused.nick_name || fullNameOf(refused)} and try again.`, personAliasGuid: refused.person_alias_guid }
                    : { text, personAliasGuid: null };
                return;
            }

            state.adding = noAdding();
            const text = people.length === 1 ? `Added ${fullNameOf(people[0])}` : `Added ${joinNames(people.map(person => person.nick_name || fullNameOf(person)), 0)}`;
            notify({ code: "member.added", text, icon: "user-plus" });
            dependencies.refreshFacts?.(channelId);
            await readRoster(channelId);
        }
    };
}
