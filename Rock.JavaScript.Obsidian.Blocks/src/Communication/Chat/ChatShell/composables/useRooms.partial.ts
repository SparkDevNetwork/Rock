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
// Rooms: Browse channels, the facts of each room opened, Join, and the row a previewed room keeps
// in the sidebar.
//
// The directory's search is the shared search while typing: one pause after the last keystroke,
// the newest ask's answer alone drawn, its next pages included; a filter asks again at once. A room's
// facts are read on every open and again on that room's membership change, and only the newest
// read is kept. Join goes through Rock's door. A join Rock made that the platform has not taken
// yet is pending until a sidebar reload shows the room as a member, since that reload is the
// platform saying it holds the membership. A room opened with no sidebar row keeps a stand-in row
// in the sidebar store until another conversation opens or a reload brings its real row. Leave and
// a group's Rename go through Rock's doors as Join does. Once stopped, nothing more is asked and no
// answer still on its way reaches the screen.
/* eslint-disable @typescript-eslint/naming-convention */
import { reactive } from "vue";
import { failedWords, isConnectionCause, isDoorUndecided } from "../errors.partial";
import { ChannelStore, startedPeople, startedTitle } from "../stores/channelStore.partial";
import { ChannelFacts, ChatError, ChatPerson, DirectoryPage, DirectoryRow, SearchRoom, SidebarRow } from "../types.partial";
import type { Politeness } from "../ui/announcer.partial";
import { useLatestSearch } from "./useLatestSearch.partial";
import type { MemberRights } from "./useMembers.partial";
import { ActionNotice } from "./useMessageActions.partial";
import { PlatformLimits } from "./useSession.partial";
import { JoinResult } from "./useSend.partial";

/** The sentence a refusal shows when the door gave none of its own, as the door words its refusal. */
const refusedSentence = "You can't join this channel.";

/** What a Join says when Rock answered without its door's result while the connection held. */
const joinFailed = failedWords("Couldn't join.");

/** What Leave says when the page has no door to ask. */
const leaveRefusedSentence = "You can't leave this conversation right now.";

/** What Rename says when the page has no door to ask. */
const renameRefusedSentence = "This conversation can't be renamed right now.";

/** Which campus chip is pressed: every campus, one campus, or the rooms with no campus. */
export type DirectoryCampus =
    | { kind: "all" }
    | { kind: "campus", campusId: string }
    | { kind: "wholeChurch" };

/** The segmented control under the search: every room, or only those the person is not in. */
export type DirectoryShow = "all" | "notJoined";

/**
 * Which empty state an empty answer draws: nothing public at all, nothing matching a search,
 * nothing matching a search under a campus, every room joined, or nothing at a campus.
 */
export type DirectoryEmptyKind = "none" | "query" | "filters" | "allJoined" | "campus";

/** What the directory asks the platform for, in the client's names. */
export type DirectoryRequest = {
    query: string | null;
    campusId: string | null;
    wholeChurch: boolean;
    notJoined: boolean;
    after: string | null;
    limit: number;
};

/** A directory page, or the refusal. */
export type DirectoryPageResult = { ok: true, page: DirectoryPage } | { ok: false, error: ChatError };

/** A directory page with the request it answers, so each answer is read against its own ask. */
type DirectoryAnswer = { asked: DirectoryRequest, result: DirectoryPageResult };

/** A room's facts, or the refusal. */
export type ChannelFactsResult = { ok: true, facts: ChannelFacts } | { ok: false, error: ChatError };

/** Browse channels as the view draws it. */
export type DirectoryState = {
    isOpen: boolean;

    /** What is typed in the search, untrimmed. */
    query: string;
    campus: DirectoryCampus;
    show: DirectoryShow;
    rows: DirectoryRow[];

    /** Every room the answer's query and filters match, counted past the page. */
    total: number;
    hasMore: boolean;

    /** The first page of this visit is on its way, with nothing to draw yet: the skeleton rows. */
    isLoading: boolean;

    /** A search or a filter is waiting for its pause or its answer; the rows held stay drawn. */
    isSearching: boolean;
    isLoadingMore: boolean;

    /** Why the first page did not come, or null. */
    error: ChatError | null;

    /** Why the next page did not come, or null; the rows held stay. */
    moreError: ChatError | null;

    /** The church shows each person only their campus's rooms, so a note stands in for the chips. */
    isCampusLimited: boolean;

    /** The empty state the latest answer draws, or null while it has rows or none has landed. */
    emptyKind: DirectoryEmptyKind | null;
};

/**
 * Where Join is for one room: not asked, the door on its way, joined (fresh until the next visit,
 * so the check pops in once), pending while the platform takes the membership, refused with the
 * door's own sentence, or failed without the door's answer, saying why, with Join to press again.
 */
export type JoinState =
    | { kind: "idle" }
    | { kind: "joining" }
    | { kind: "joined", isFresh: boolean }
    | { kind: "pending" }
    | { kind: "refused", text: string }
    | { kind: "failed", text: string };

/**
 * Where Leave is for one room: not asked, the door on its way, left (pending included, since Rock
 * has made the change and the platform follows), refused with the door's own sentence, or not
 * answered. Refused and failed may be asked again.
 */
export type LeaveState =
    | { kind: "idle" }
    | { kind: "leaving" }
    | { kind: "left" }
    | { kind: "refused", text: string }
    | { kind: "failed" };

/** The question a Leave asks before it goes: the room it was asked about, whatever is on screen by the time it is answered. */
export type LeaveQuestion = {
    channelId: string;

    /** The room's title, with no "#". */
    title: string;

    /** Whether the room is a conversation between people rather than a channel. */
    isGroup: boolean;

    /** Whether the channel is one anyone may join from Browse channels. */
    isPublic: boolean;
};

/**
 * What leaving means for a room, said once under the question: a public channel can be joined
 * again, a private one or a group cannot.
 *
 * @param question The question asked.
 * @param churchName The church a channel's Rock group is at.
 *
 * @returns The sentences.
 */
export function leaveSentence(question: LeaveQuestion, churchName: string): string {
    if (question.isGroup) {
        return "The others will see that you left. To come back, someone in the conversation will need to add you.";
    }

    const leaving = `You'll stop getting its messages and leave the group at ${churchName}.`;
    return question.isPublic ? `${leaving} You can join again from Browse channels.` : `${leaving} To come back, a leader will need to add you.`;
}

/**
 * Where a group's Rename is: nothing to say, which a saved name is too since the name shows it,
 * the door on its way, refused with the door's own sentence, or not answered.
 */
export type RenameState =
    | { kind: "idle" }
    | { kind: "saving" }
    | { kind: "refused", text: string }
    | { kind: "failed" };

/** What the rooms hold for the screen. */
export type RoomsState = {
    directory: DirectoryState;

    /** Each room's facts by its id, as last read this session. */
    facts: Record<string, ChannelFacts>;

    /** Each room's Join, by its id; a room not here is idle. */
    joins: Record<string, JoinState>;

    /** Each room's Leave, by its id; a room not here is idle. */
    leaves: Record<string, LeaveState>;

    /** The question a Leave is asking, or null. */
    leaveQuestion: LeaveQuestion | null;

    /** Each group's Rename, by its id; a group not here is idle. */
    renames: Record<string, RenameState>;

    /** The name typed for each group and not saved, by its id, kept while its details are closed. */
    typedNames: Record<string, string>;

    /** Whether Rock lets the person rename each room, by its id, as its details last asked; a room not here is not offered it. */
    canRename: Record<string, boolean>;
};

/** What the rooms reach outside themselves. */
export type RoomsDependencies = {
    /** Reads one room's facts, chat_get_channel through the shell's call path. */
    getChannel: (channelId: string) => Promise<ChannelFactsResult>;

    /** Reads a page of the directory, chat_list_directory through the shell's call path. */
    listDirectory: (request: DirectoryRequest) => Promise<DirectoryPageResult>;

    /** Rock's Join door; without it, Join is refused. */
    joinChannel?: (channelId: string) => Promise<JoinResult>;

    /** Rock's Leave door; without it, Leave is refused. */
    leaveChannel?: (channelId: string) => Promise<JoinResult>;

    /** Rock's Rename door for a group; without it, Rename is refused. */
    renameConversation?: (channelId: string, name: string) => Promise<JoinResult>;

    /** Rock's answer to what the person may change about a room, which says whether Rename is offered; without it, it is not. */
    getMemberRights?: (channelId: string) => Promise<MemberRights>;

    /** Opens the next conversation after a leave without selecting it. */
    openChannel: (channelId: string) => void;

    /** The sidebar, which a previewed room's stand-in row joins. */
    channels: Pick<ChannelStore, "rowOf" | "listed" | "previewChannelId" | "setPreview">;

    /** Fetches the sidebar again, for a title only the platform writes. */
    reloadSidebar: () => void;

    /** The platform's limits, from the latest token exchange. */
    limits: () => Pick<PlatformLimits, "directory_page_size">;

    /** The conversation on screen now, or null. */
    activeChannelId: () => string | null;

    /** Whether the room was closed because nobody could say it is still readable, and is being asked again. */
    isReadInDoubt: (channelId: string) => boolean;

    /** Whether the church shows each person only their own campus's rooms. */
    isCampusLimited: boolean;

    /** Shows a toast that is not a failure. */
    notify: (notice: ActionNotice) => void;

    /** Says a sentence to a screen reader in the chat's one voice; a refusal assertively. */
    announce: (text: string, politeness?: Politeness) => void;
};

/** The rooms a shell holds. */
export type Rooms = {
    state: RoomsState;

    /** Opens Browse channels afresh: no search, no filters, the first page asked. */
    openDirectory: () => void;

    /** Closes Browse channels; an answer still on its way is dropped. */
    closeDirectory: () => void;

    /** The search changed; it is asked after the pause. */
    setQuery: (query: string) => void;

    /** Clears the search and asks again at once. */
    clearQuery: () => void;

    setCampus: (campus: DirectoryCampus) => void;

    setShow: (show: DirectoryShow) => void;

    /** The empty state's Clear filters: every campus and every room, the search kept. */
    clearFilters: () => void;

    /** The next page, as the list nears its end; nothing once it has ended. */
    loadMore: () => Promise<void>;

    /** Try again after a page failed. */
    retry: () => Promise<void>;

    /** Joins a room through Rock's door, from its directory row or its join bar. */
    join: (channelId: string) => Promise<void>;

    joinOf: (channelId: string) => JoinState;

    /** Asks whether to leave a room, from its details or the footer of its Browse preview. */
    askLeave: (channelId: string) => void;

    /** Takes the question back, leaving nothing. */
    cancelLeave: () => void;

    /** The question was answered with Leave: it closes, and the room it was asked about is left. */
    confirmLeave: () => Promise<void>;

    /** Leaves a room through Rock's door; a Leave that did not happen is told in a notice, wherever the person is by then. */
    leave: (channelId: string) => Promise<void>;

    leaveOf: (channelId: string) => LeaveState;

    /**
     * The room on screen can no longer be read. `tell` says so, unless the person left it
     * themselves; while their Leave is out it waits, and is said once that Leave fails.
     */
    readLost: (channelId: string, tell: () => void) => void;

    /**
     * Renames a group through Rock's door; a blank name goes back to everyone's names. A name not
     * saved is told by a notice where the field it was typed in is no longer on screen to say it.
     */
    rename: (channelId: string, name: string, isFieldShown?: () => boolean) => Promise<void>;

    renameOf: (channelId: string) => RenameState;

    /** A group's name was typed in: it is kept until it is saved, and what stopped the last save is no longer about it. */
    typeName: (channelId: string, name: string) => void;

    /** The name typed for a group and not saved, or null. */
    typedNameOf: (channelId: string) => string | null;

    /** Whether a name is typed and not saved in any conversation the person is still in. */
    readonly hasTypedName: boolean;

    /** A room's details opened: Rock is asked whether the person may rename it. */
    detailsOpened: (channelId: string) => Promise<void>;

    /** Whether Rock said the person may rename the room; false until it answers. */
    canRenameOf: (channelId: string) => boolean;

    /** Whether the person is in a room as far as this client knows, a leave that landed counted at once. */
    isMember: (channelId: string) => boolean;

    /** A room's facts as last read, or null before the first read lands. */
    factsOf: (channelId: string) => ChannelFacts | null;

    /** A directory row is about to open: its room shows in the sidebar at once if it has no row. */
    previewRoom: (channelId: string) => void;

    /**
     * A search result is about to open in a room: one with no sidebar row stands in at once from
     * the answer, so a public room shows its Join bar before its facts arrive.
     */
    searchRoomFound: (room: SearchRoom) => void;

    /** Read a room's facts and return any current refusal to the caller. */
    channelOpened: (channelId: string) => Promise<ChatError | void>;

    /**
     * A conversation the person is starting with these people is about to open, before the
     * platform lists it: a stand-in row titled as New message titled it holds its place until
     * its facts, and then its first message, arrive.
     */
    conversationStarted: (channelId: string, people: ChatPerson[]) => void;

    /** The conversation on screen changed: a preview of any other room ends. */
    conversationShown: (channelId: string | null) => void;

    /**
     * A membership, or the room's own name, description or kind, changed on the person's topic:
     * the facts held for that room are read again.
     */
    roomChanged: (channelId: string | null) => Promise<ChatError | void>;

    /**
     * The room's own name, description or kind changed on the platform: a name this person saved
     * is the platform's now, so what it reads next is taken as read, and the facts are read again.
     */
    channelUpdated: (channelId: string | null) => void;

    /** A sidebar reload landed: a join it shows as a member is joined, whatever its door answered, and a saved name the platform has not yet stays. */
    sidebarLoaded: (leaves?: RoomsState["leaves"]) => void;

    /** Chat is back: Browse channels reads again a first page the connection failed, as its waiting line promised. */
    resync: () => void;

    stop: () => void;
};

/**
 * A sidebar row standing in for a room the person is previewing: a room they are not in, with
 * nothing unread, which the sidebar draws after the channels with its name muted.
 *
 * @param source The room as the directory or its facts describe it.
 *
 * @returns The row.
 */
function previewRow(source: Pick<ChannelFacts, "channel_id" | "name" | "icon_url" | "is_member"> & Partial<Pick<ChannelFacts, "channel_type" | "is_public" | "description" | "is_read_only">>): SidebarRow {
    return {
        channel_id: source.channel_id,
        name: source.name,
        icon_url: source.icon_url,
        // the directory lists only public shared channels, and says no more than that
        channel_type: source.channel_type ?? "shared",
        is_public: source.is_public ?? true,
        always_shown: false,
        is_member: source.is_member,
        is_read_only: source.is_read_only,
        is_favorite: false,
        notify_mode: null,
        is_leader: false,
        can_mention_all: false,
        last_message_id: null,
        last_message_at: null,
        last_message_type: null,
        last_sender_nick_name: null,
        last_sender_last_name: null,
        last_sender_avatar_url: null,
        last_sender_listed: false,
        last_message_preview: null,
        last_message_is_own: false,
        last_message_posted_by_rock: false,
        read_cursor: null,
        is_unread: false,
        mention_count: 0,
        all_mention_count: 0,
        can_mention: false,
        // a room previewed is one the person is not in, whose bell is not theirs
        rings: false,
        dm_people: null,
        dm_other_count: null,
        // only a channel is ever previewed, and a channel's row draws its name and no line under it
        room_kind: "channel",
        title: source.name ?? "",
        preview_line: "",
        // the directory row and the facts both carry it, so the header has it as the room opens
        description: source.description ?? null
    };
}

/**
 * A stand-in row for a direct message the person is starting, which the platform's sidebar lists
 * only once a message is written in it: held for the header, the feed and the composer, never drawn
 * in the list. New message draws the conversation it is starting from the same row.
 *
 * @param channelId The conversation.
 * @param people The others in it.
 * @param facts What chat_get_channel answered about it, once it has.
 *
 * @returns The row.
 */
export function startedRow(channelId: string, people: ChatPerson[], facts?: ChannelFacts): SidebarRow {
    return {
        ...previewRow({ channel_id: channelId, name: null, icon_url: null, is_member: true, channel_type: "dm", is_public: false }),
        // the people in a direct message are each other's to name
        can_mention: true,
        // until its facts are read, nothing is known that would refuse a send
        ...(facts ? { is_read_only: facts.is_read_only, can_post: facts.can_post, can_post_code: facts.can_post_code, can_post_reason: facts.can_post_reason, max_length: facts.max_length } : {}),
        dm_people: startedPeople(people).map(person => ({ person_alias_guid: person.person_alias_guid, nick_name: person.nick_name, last_name: person.last_name, avatar_url: person.avatar_url })),
        dm_other_count: people.length,
        room_kind: people.length === 1 ? "person" : "group",
        title: startedTitle(people)
    };
}

/**
 * A row for a room the sidebar holds none for, from what chat_get_channel answered about it.
 *
 * @param facts The room's facts.
 *
 * @returns The row.
 */
export function factsRow(facts: ChannelFacts): SidebarRow {
    return facts.channel_type === "dm" ? startedRow(facts.channel_id, facts.people, facts) : previewRow(facts);
}

/**
 * Creates the rooms.
 *
 * @param dependencies What the rooms reach outside themselves.
 *
 * @returns The rooms.
 */
export function createRooms(dependencies: RoomsDependencies): Rooms {
    const { channels } = dependencies;

    const state = reactive<RoomsState>({
        directory: {
            isOpen: false,
            query: "",
            campus: { kind: "all" },
            show: "all",
            rows: [],
            total: 0,
            hasMore: false,
            isLoading: false,
            isSearching: false,
            isLoadingMore: false,
            error: null,
            moreError: null,
            isCampusLimited: dependencies.isCampusLimited,
            emptyKind: null
        },
        facts: {},
        joins: {},
        leaves: {},
        leaveQuestion: null,
        renames: {},
        typedNames: {},
        canRename: {}
    }) as RoomsState;

    // The membership signal may confirm a leave before Rock's answer returns.
    const absent = new WeakSet<LeaveState>();

    // What a room lost while its Leave is out would say, which only that Leave's answer settles.
    const untoldLosses = new Map<string, () => void>();
    let isStopped = false;

    // The directory's search and its pages: the shared pause after typing, a filter or an open
    // asked at once, and an answer to any but the newest ask dropped, so a page asked for an older
    // directory never lands in the one on screen. Its query is read from the directory itself.
    const search = useLatestSearch<DirectoryAnswer>((_query, _signal, page) => askDirectory(page), {
        onAnswer: (answer, _query, page) => land(answer, page)
    });

    // The newest directory ask, which a retry or a next page waits on before it is done.
    let lastAsk: Promise<unknown> = Promise.resolve();

    // Each room's newest facts read, so an older read answering last is dropped.
    const newestFacts = new Map<string, Promise<ChannelFactsResult>>();

    // A name the person saved, by room, kept on the screen until the platform says the room
    // changed: Rock pushes a name on after its door answers, so until then a sidebar load or a
    // facts read brings the old name back.
    const savedNames = new Map<string, string>();

    // #region The directory

    /** What the directory asks for, from its filters and a starting row. */
    function request(after: string | null): DirectoryRequest {
        const directory = state.directory;
        // under the church's campus limit there are no chips, and the platform applies the limit
        const campus = directory.isCampusLimited ? { kind: "all" } as DirectoryCampus : directory.campus;
        return {
            query: directory.query.trim() || null,
            campusId: campus.kind === "campus" ? campus.campusId : null,
            wholeChurch: campus.kind === "wholeChurch",
            notJoined: directory.show === "notJoined",
            after,
            limit: dependencies.limits().directory_page_size
        };
    }

    /** Which empty state an empty answer to a request draws. */
    function emptyKindFor(asked: DirectoryRequest): DirectoryEmptyKind {
        const hasCampus = asked.campusId !== null || asked.wholeChurch;
        if (asked.query !== null) {
            return hasCampus || asked.notJoined ? "filters" : "query";
        }
        if (hasCampus) {
            return "campus";
        }

        return asked.notJoined ? "allJoined" : "none";
    }

    /**
     * Asks a page of what the directory shows now: the first, or the one after the last row held.
     * A call that throws is answered as a failure, so the directory never waits for it forever.
     */
    function askDirectory(page: number): Promise<DirectoryAnswer> {
        const last = state.directory.rows[state.directory.rows.length - 1];
        const asked = request(page > 1 && last ? last.channel_id : null);
        const answer = dependencies.listDirectory(asked)
            .catch((): DirectoryPageResult => ({ ok: false, error: { code: "rpc.transport", severity: "failed" } }))
            .then((result): DirectoryAnswer => ({ asked, result }));
        lastAsk = answer;
        return answer;
    }

    /** Draws the newest ask's answer: a first page in place of the rows, a next page after them. */
    function land({ asked, result }: DirectoryAnswer, page: number): void {
        const directory = state.directory;
        if (page > 1) {
            directory.isLoadingMore = false;
            if (!result.ok) {
                directory.moreError = result.error;
                return;
            }

            // a row already held, as one renamed between the pages, is not drawn twice
            const held = new Set(directory.rows.map(row => row.channel_id));
            directory.rows.push(...result.page.channels.filter(row => !held.has(row.channel_id)));
            directory.total = result.page.total;
            directory.hasMore = result.page.channels.length >= asked.limit;
            return;
        }

        directory.isLoading = false;
        directory.isSearching = false;
        if (!result.ok) {
            directory.error = result.error;
            return;
        }

        directory.error = null;
        directory.moreError = null;
        directory.rows = result.page.channels;
        directory.total = result.page.total;
        // a short page is the end; a full one may be followed by an empty one, which ends it too
        directory.hasMore = result.page.channels.length >= asked.limit;
        directory.emptyKind = directory.rows.length === 0 ? emptyKindFor(asked) : null;

        if (asked.query !== null) {
            const count = result.page.total;
            dependencies.announce(count === 0 ? "No channels found" : `${count} ${count === 1 ? "channel" : "channels"} found`);
        }
    }

    /** Asks again at once for the directory's search and filters as they stand, rows held drawn meanwhile. */
    function askNow(): void {
        if (isStopped || !state.directory.isOpen) {
            return;
        }

        state.directory.isSearching = true;
        state.directory.isLoadingMore = false;
        search.set(state.directory.query, { isAtOnce: true });
    }

    /** Asks the page after the last row held, unless the list has ended or another ask is on its way. */
    async function fetchMore(): Promise<void> {
        const directory = state.directory;
        if (isStopped || !directory.isOpen || !directory.hasMore || directory.rows.length === 0
            || directory.isLoadingMore || search.busy) {
            return;
        }

        directory.isLoadingMore = true;
        directory.moreError = null;
        search.more();
        await lastAsk;
    }

    // #endregion The directory

    // #region Facts and the preview

    /**
     * Reads a room's facts and shows a room on screen with no row as previewed. A read a newer one
     * overtook answers as the newest does, so no asker misses a refusal.
     */
    async function readFacts(channelId: string): Promise<ChatError | void> {
        if (isStopped) {
            return;
        }

        let read = dependencies.getChannel(channelId);
        newestFacts.set(channelId, read);
        let result = await read;
        for (let newest = newestFacts.get(channelId); newest && newest !== read; newest = newestFacts.get(channelId)) {
            read = newest;
            result = await read;
        }
        if (isStopped) {
            return;
        }
        if (!result.ok) {
            return result.error;
        }

        const savedName = savedNames.get(channelId);
        state.facts[channelId] = savedName === undefined ? result.facts : { ...result.facts, name: savedName || null };

        // Only the room still on screen is previewed; one left meanwhile is not the person's to see
        // in the sidebar. A direct message with no row is one nobody has written in yet.
        const held = channels.rowOf(channelId);
        const isPreview = channels.previewChannelId === channelId;
        const isDirect = result.facts.channel_type === "dm";
        if (dependencies.activeChannelId() === channelId && (isPreview || (!held && (!result.facts.is_member || isDirect)))) {
            channels.setPreview(factsRow(result.facts));
        }
        membershipRead(channelId);
    }

    // #endregion Facts and the preview

    // #region Join

    /** The room's name as anything this client holds names it, for the sentences Join says. */
    function nameOf(channelId: string): string {
        return state.facts[channelId]?.name
            ?? state.directory.rows.find(row => row.channel_id === channelId)?.name
            ?? channels.rowOf(channelId)?.name
            ?? "this channel";
    }

    /**
     * Whether the person is in a room as far as this client knows: the one answer, which Browse
     * draws its rows by too. A leave that landed ends it though the sidebar still holds the row its
     * sync has not taken out yet. The directory's row, or a Join that landed before the row is read
     * again, answers only for a room with no facts and no sidebar row, as one the person has hidden:
     * the row is read once a visit, while facts are read again as the room changes.
     */
    function isMember(channelId: string): boolean {
        if (state.leaves[channelId]?.kind === "left") {
            return false;
        }

        const facts = state.facts[channelId];
        if (facts?.is_member || channels.rowOf(channelId)?.is_member) {
            return true;
        }

        return !facts && (state.joins[channelId]?.kind === "joined" || !!state.directory.rows.find(row => row.channel_id === channelId)?.is_member);
    }

    /**
     * Join did not reach the door's answer: it says so where it was pressed and aloud, and may be
     * pressed again, since nothing the door decided stands in the way. Rock may have saved the join
     * all the same, so a room the platform already has the person in is joined.
     */
    function failJoin(channelId: string): void {
        if (isMember(channelId)) {
            finishJoin(channelId);
            return;
        }

        state.joins[channelId] = { kind: "failed", text: joinFailed.alone };
        dependencies.announce(joinFailed.alone);
    }

    /**
     * The platform has answered who is in a room. Where the person is, that outweighs a Join the
     * door refused or never answered. A Join still out is settled by its own answer, and one
     * pending by the sidebar listing its room.
     */
    function membershipRead(channelId: string): void {
        const kind = state.joins[channelId]?.kind;
        if ((kind === "failed" || kind === "refused") && isMember(channelId)) {
            finishJoin(channelId);
        }
    }

    /** The room is joined and the platform holds it: every copy of it here says so. */
    function finishJoin(channelId: string): void {
        state.joins[channelId] = { kind: "joined", isFresh: true };

        // A joined row stays where it is under "Not joined", so it never jumps from under the pointer.
        const row = state.directory.rows.find(r => r.channel_id === channelId);
        if (row) {
            row.is_member = true;
        }
        const facts = state.facts[channelId];
        if (facts) {
            facts.is_member = true;
        }

        // The stand-in turns member, so the composer enters before the reload brings the real row.
        const preview = channels.previewChannelId === channelId ? channels.rowOf(channelId) : undefined;
        if (preview) {
            channels.setPreview({ ...preview, is_member: true });
        }

        // Browse channels draws it in the room's row and the preview's footer, so there it is only
        // spoken. A notice is said as it is drawn, by the notices' host, so nothing is said beside it.
        const text = `Joined ${nameOf(channelId)}`;
        if (state.directory.isOpen) {
            dependencies.announce(text);
        }
        else {
            dependencies.notify({ code: "room.joined", text, icon: "check" });
        }
    }

    /** A room on screen, or in doubt since, has yet to lose its read, which a leave answers for until it does. */
    function isReadHeld(channelId: string): boolean {
        return dependencies.activeChannelId() === channelId || dependencies.isReadInDoubt(channelId);
    }

    /**
     * Leave did not leave the room, so one lost meanwhile was taken away, and is told. The notice
     * names the room, since the person may be in another by now, and each room's stands by itself
     * until Leave is asked again, whose own answer is then the news.
     */
    function leaveFailed(channelId: string, title: string, refusal: string | null): void {
        state.leaves[channelId] = refusal === null ? { kind: "failed" } : { kind: "refused", text: refusal };
        const told = state.leaves[channelId];
        untoldLosses.get(channelId)?.();
        untoldLosses.delete(channelId);
        const what = `Couldn't leave ${title}.`;
        dependencies.notify({ code: `room.leave-failed.${channelId}`, text: refusal === null ? failedWords(what).alone : `${what} ${refusal}`, icon: "alert", tone: "failure", isOver: () => state.leaves[channelId] !== told });
    }

    /**
     * The name was not saved. The field it was typed in says so while it is on screen; once it is
     * gone a notice does, naming the room, until the name is typed, saved or seen there again.
     */
    function renameFailed(channelId: string, refusal: string | null, isFieldShown: () => boolean): void {
        state.renames[channelId] = refusal === null ? { kind: "failed" } : { kind: "refused", text: refusal };
        if (isFieldShown()) {
            if (refusal !== null) {
                dependencies.announce(refusal, "assertive");
            }
            return;
        }

        const told = state.renames[channelId];
        const what = `Couldn't rename ${titleOf(channelId)}.`;
        dependencies.notify({ code: `room.rename-failed.${channelId}`, text: refusal === null ? failedWords(what).alone : `${what} ${refusal}`, icon: "alert", tone: "failure", isOver: () => isFieldShown() || state.renames[channelId] !== told });
    }

    /**
     * The room is left: every copy of it that a join marked member says it is not, so a join and a
     * leave in one Browse visit end where they started, and Join may be pressed again.
     */
    function endMembership(channelId: string): void {
        delete state.joins[channelId];
        delete state.typedNames[channelId];

        const row = state.directory.rows.find(r => r.channel_id === channelId);
        if (row) {
            row.is_member = false;
        }
        const facts = state.facts[channelId];
        if (facts) {
            facts.is_member = false;
        }

        // The stand-in turns not joined, so the join bar takes the composer's place again.
        const preview = channels.previewChannelId === channelId ? channels.rowOf(channelId) : undefined;
        if (preview) {
            channels.setPreview({ ...preview, is_member: false });
        }
    }

    // #endregion Join

    // #region Leave and Rename

    /** The room's title as the sidebar shows it, a group with no name by its people. */
    function titleOf(channelId: string): string {
        return channels.rowOf(channelId)?.title ?? nameOf(channelId);
    }

    /**
     * The conversation after a room in the sidebar, or the one before it when it is the last, so
     * a person who leaves lands somewhere they still are rather than on an empty column; null when
     * it has no neighbour or no row.
     */
    function neighbourOf(channelId: string): string | null {
        const rows = channels.listed.filter(r => r.is_member || r.channel_id === channelId);
        const index = rows.findIndex(r => r.channel_id === channelId);
        const next = index < 0 ? undefined : rows[index + 1] ?? rows[index - 1];
        return next?.channel_id ?? null;
    }

    /**
     * Draws a group's saved name at once in its sidebar row and its facts, which the header, the
     * sidebar and the details read, rather than waiting for the platform's signal to reload them.
     * With no name the group is titled by its people again, a title only the platform writes, so
     * the sidebar is read again, as the platform's own signal would have it read; but not while
     * the name is pending, since the platform does not have it yet and a reload would read the old
     * one back. Its own signal reloads the sidebar when it lands.
     */
    function showName(channelId: string, name: string, isOnPlatform: boolean): void {
        const facts = state.facts[channelId];
        const row = channels.rowOf(channelId);
        if (row) {
            row.name = name || null;
            if (name) {
                row.title = name;
            }
        }
        if (facts) {
            facts.name = name || null;
        }
        if (!name && isOnPlatform) {
            dependencies.reloadSidebar();
        }
    }

    /**
     * Asks one of Rock's membership doors. Where the door is not reached, its result missing
     * included, the room is marked failed; whether chat reaches its server is the connection
     * owner's to say. Null when there is no answer to act on: unreached, or stopped.
     */
    async function askDoor(ask: () => Promise<JoinResult>, unreached: () => void): Promise<JoinResult | null> {
        try {
            const answer = await ask();
            if (isStopped) {
                return null;
            }

            // Rock answered without its door's result, or not at all: the door decided nothing,
            // so it is unreached like a call that threw.
            if (isDoorUndecided(answer.code)) {
                unreached();
                return null;
            }

            return answer;
        }
        catch {
            if (!isStopped) {
                unreached();
            }
            return null;
        }
    }

    /** Asks Rock's door to take the person out of the room, and tells what came of it. */
    async function leave(channelId: string): Promise<void> {
        if (isStopped || state.leaves[channelId]?.kind === "leaving") {
            return;
        }

        const door = dependencies.leaveChannel;
        if (!door) {
            leaveFailed(channelId, titleOf(channelId), leaveRefusedSentence);
            return;
        }

        // Where to go next, and the room's title, are read as the leave is asked: the door's
        // own sync can reach the person's topic before its answer, taking the row out of the
        // sidebar and closing the room on screen, and after that the room has neither a
        // neighbour, nor a place on screen, nor the title its row gave it.
        const next = dependencies.activeChannelId() === channelId ? neighbourOf(channelId) : null;
        const title = titleOf(channelId);
        state.leaves[channelId] = { kind: "leaving" };
        const answer = await askDoor(() => door(channelId), () => {
            leaveFailed(channelId, title, null);
        });
        if (!answer) {
            return;
        }

        if (answer.code !== "ok") {
            leaveFailed(channelId, title, answer.message || leaveRefusedSentence);
            return;
        }

        // Pending is left as well: Rock has removed the membership, and the platform's
        // signal takes the room out of the sidebar when it follows. Otherwise the platform has
        // taken it, and the sidebar is read again rather than left to a signal that can be lost.
        const settled = state.leaves[channelId];
        Object.assign(settled, { kind: absent.has(settled) && !isReadHeld(channelId) ? "idle" : "left" });
        untoldLosses.delete(channelId);
        endMembership(channelId);
        if (!answer.isPending && channels.rowOf(channelId)?.is_member) {
            dependencies.reloadSidebar();
        }

        // As with a join, a room Browse channels lists says so in its row there, so it is only spoken.
        const text = `You left ${title}`;
        if (state.directory.isOpen && state.directory.rows.some(row => row.channel_id === channelId)) {
            dependencies.announce(text);
        }
        else {
            dependencies.notify({ code: "room.left", text, icon: "door" });
        }

        // Unless the person has gone to another conversation meanwhile.
        const now = dependencies.activeChannelId();
        if (next && (now === channelId || now === null)) {
            dependencies.openChannel(next);
        }
    }

    /** A group's name as the sidebar holds it, blank for one titled by its people. */
    function savedNameOf(channelId: string): string {
        return channels.rowOf(channelId)?.name ?? "";
    }

    // #endregion Leave and Rename

    /** A room changed on the person's topic: its facts are read again, if held. */
    async function readChangedRoom(channelId: string | null): Promise<ChatError | void> {
        // Only a room this session has asked about is held, its first read perhaps still on its
        // way; any other is read when it opens.
        return channelId && newestFacts.has(channelId) ? readFacts(channelId) : undefined;
    }

    return {
        state,

        openDirectory: (): void => {
            if (isStopped) {
                return;
            }

            // A fresh visit forgets every join that finished; a refusal stays, since the door
            // would refuse again.
            for (const [channelId, join] of Object.entries(state.joins)) {
                if (join.kind === "joined") {
                    delete state.joins[channelId];
                }
            }

            Object.assign(state.directory, {
                isOpen: true,
                query: "",
                campus: { kind: "all" },
                show: "all",
                rows: [],
                total: 0,
                hasMore: false,
                isLoading: true,
                isSearching: false,
                isLoadingMore: false,
                error: null,
                moreError: null,
                emptyKind: null
            });
            search.set("", { isAtOnce: true });
        },

        closeDirectory: (): void => {
            search.cancel();
            Object.assign(state.directory, { isOpen: false, isLoading: false, isSearching: false, isLoadingMore: false });
        },

        setQuery: (query: string): void => {
            if (isStopped || !state.directory.isOpen) {
                return;
            }

            // An answer already on its way for the words before is dropped even while the pause runs.
            state.directory.query = query;
            state.directory.isSearching = true;
            state.directory.isLoadingMore = false;
            search.set(query);
        },

        clearQuery: (): void => {
            state.directory.query = "";
            askNow();
        },

        setCampus: (campus: DirectoryCampus): void => {
            if (state.directory.isCampusLimited) {
                return;
            }
            state.directory.campus = campus;
            askNow();
        },

        setShow: (show: DirectoryShow): void => {
            state.directory.show = show;
            askNow();
        },

        clearFilters: (): void => {
            state.directory.campus = { kind: "all" };
            state.directory.show = "all";
            askNow();
        },

        loadMore: fetchMore,

        retry: async (): Promise<void> => {
            if (isStopped || !state.directory.isOpen) {
                return;
            }

            if (state.directory.error) {
                state.directory.isLoading = state.directory.rows.length === 0;
                state.directory.error = null;
                search.set(state.directory.query, { isAtOnce: true });
                await lastAsk;
            }
            else if (state.directory.moreError) {
                await fetchMore();
            }
        },

        join: async (channelId: string): Promise<void> => {
            const current = state.joins[channelId]?.kind;
            if (isStopped || current === "joining" || current === "pending" || current === "refused" || isMember(channelId)) {
                return;
            }

            if (!dependencies.joinChannel) {
                state.joins[channelId] = { kind: "refused", text: refusedSentence };
                return;
            }
            // Not reached, the person may press Join again; only a code the door answered itself is a refusal.
            const door = dependencies.joinChannel;
            state.joins[channelId] = { kind: "joining" };
            const answer = await askDoor(() => door(channelId), () => failJoin(channelId));
            if (!answer) {
                return;
            }

            if (answer.code !== "ok") {
                const text = answer.message || refusedSentence;
                state.joins[channelId] = { kind: "refused", text };
                dependencies.announce(text, "assertive");
                return;
            }

            // The join has landed, so a leave from before is over. Kept until now: while the door
            // has not answered, or never was reached, the leave is what tells this client the room
            // is left though the sidebar still holds the row its sync has not taken out.
            delete state.leaves[channelId];

            if (answer.isPending) {
                state.joins[channelId] = { kind: "pending" };
                dependencies.announce(`You're in ${nameOf(channelId)}. It can take a few seconds to show up.`);
                return;
            }

            finishJoin(channelId);
            // what the room now allows, such as posting, is read again
            void readFacts(channelId);
        },

        joinOf: (channelId: string): JoinState => state.joins[channelId] ?? { kind: "idle" },

        askLeave: (channelId: string): void => {
            if (isStopped || state.leaves[channelId]?.kind === "leaving") {
                return;
            }

            const row = channels.rowOf(channelId);
            state.leaveQuestion = {
                channelId,
                title: titleOf(channelId),
                isGroup: row?.room_kind === "group",
                // Browse, the one place that may ask before the facts are read, lists public channels only.
                isPublic: state.facts[channelId]?.is_public ?? row?.is_public ?? true
            };
        },

        cancelLeave: (): void => {
            state.leaveQuestion = null;
        },

        confirmLeave: async (): Promise<void> => {
            const question = state.leaveQuestion;
            state.leaveQuestion = null;
            if (question) {
                await leave(question.channelId);
            }
        },

        leave,

        leaveOf: (channelId: string): LeaveState => state.leaves[channelId] ?? { kind: "idle" },

        readLost: (channelId: string, tell: () => void): void => {
            const kind = state.leaves[channelId]?.kind;
            if (kind === "leaving") {
                untoldLosses.set(channelId, tell);
            }
            else if (kind !== "left") {
                tell();
            }
        },

        rename: async (channelId: string, name: string, isFieldShown: () => boolean = () => true): Promise<void> => {
            if (isStopped || state.renames[channelId]?.kind === "saving") {
                return;
            }

            const door = dependencies.renameConversation;
            if (!door) {
                state.renames[channelId] = { kind: "refused", text: renameRefusedSentence };
                return;
            }

            // A blank name is no name, which titles the group by its people again.
            const trimmed = name.trim();
            state.renames[channelId] = { kind: "saving" };
            const answer = await askDoor(() => door(channelId, trimmed), () => renameFailed(channelId, null, isFieldShown));
            if (!answer) {
                return;
            }

            if (answer.code !== "ok") {
                renameFailed(channelId, answer.message || renameRefusedSentence, isFieldShown);
                return;
            }

            // Saved, pending or not, shows only as the name itself; the button gives a screen
            // reader nothing to hear, so the new name is said.
            state.renames[channelId] = { kind: "idle" };
            delete state.typedNames[channelId];
            savedNames.set(channelId, trimmed);
            showName(channelId, trimmed, !answer.isPending);
            dependencies.announce(trimmed === "" ? "Name removed. Showing everyone's names." : `Renamed to ${trimmed}.`);
        },

        renameOf: (channelId: string): RenameState => state.renames[channelId] ?? { kind: "idle" },

        typeName: (channelId: string, name: string): void => {
            if (name === savedNameOf(channelId)) {
                delete state.typedNames[channelId];
            }
            else {
                state.typedNames[channelId] = name;
            }
            delete state.renames[channelId];
        },

        typedNameOf: (channelId: string): string | null => state.typedNames[channelId] ?? null,

        get hasTypedName() {
            return Object.entries(state.typedNames).some(([channelId, name]) => name.trim() !== savedNameOf(channelId) && isMember(channelId));
        },

        detailsOpened: async (channelId: string): Promise<void> => {
            const door = dependencies.getMemberRights;
            if (isStopped || !door) {
                return;
            }

            try {
                const rights = await door(channelId);
                if (!isStopped) {
                    state.canRename[channelId] = rights.canRename === true;
                }
            }
            catch {
                // Intentionally ignored: with no answer Rename is not offered, and the door still decides.
            }
        },

        canRenameOf: (channelId: string): boolean => state.canRename[channelId] === true,

        isMember,

        factsOf: (channelId: string): ChannelFacts | null => state.facts[channelId] ?? null,

        previewRoom: (channelId: string): void => {
            const row = state.directory.rows.find(r => r.channel_id === channelId);
            // a room the person is in has its own row coming, and one with a row needs none
            if (isStopped || !row || isMember(channelId) || channels.rowOf(channelId)) {
                return;
            }

            channels.setPreview(previewRow(row));
        },

        searchRoomFound: (room: SearchRoom): void => {
            if (isStopped || channels.rowOf(room.channel_id)) {
                return;
            }

            // A conversation between people is only ever found by someone in it; a channel with no
            // row is one the reader has not joined.
            if (room.room_kind !== "channel") {
                channels.setPreview({ ...startedRow(room.channel_id, room.people), room_kind: room.room_kind, title: room.title });
                return;
            }

            channels.setPreview({
                ...previewRow({ channel_id: room.channel_id, name: room.title, icon_url: room.icon_url, is_member: false, channel_type: room.channel_type, is_public: room.is_public }),
                title: room.title
            });
        },

        channelOpened: readFacts,

        conversationStarted: (channelId: string, people: ChatPerson[]): void => {
            if (!isStopped && !channels.rowOf(channelId)) {
                channels.setPreview(startedRow(channelId, people));
            }
        },

        conversationShown: (channelId: string | null): void => {
            if (channels.previewChannelId !== null && channels.previewChannelId !== channelId) {
                channels.setPreview(null);
            }
        },

        channelUpdated: (channelId: string | null): void => {
            if (channelId) {
                savedNames.delete(channelId);
            }
            void readChangedRoom(channelId);
        },

        roomChanged: readChangedRoom,

        sidebarLoaded: (leaves = state.leaves): void => {
            if (isStopped) {
                return;
            }

            for (const [id, leave] of Object.entries(leaves)) {
                if (leave !== state.leaves[id]) {
                    continue;
                }

                const isListed = channels.rowOf(id)?.is_member === true;
                if (leave.kind === "left" && (isListed ? absent.has(leave) : !isReadHeld(id))) {
                    delete state.leaves[id];
                }
                else if (!isListed) {
                    absent.add(leave);
                }
                else if (absent.has(leave)) {
                    // taken away and given back while Leave is out: nothing is lost
                    untoldLosses.delete(id);
                }
            }
            for (const [channelId, join] of Object.entries(state.joins)) {
                const row = channels.rowOf(channelId);
                if (join.kind === "pending" && row && row.is_member && channels.previewChannelId !== channelId) {
                    finishJoin(channelId);
                }
            }
            Object.keys(state.joins).forEach(membershipRead);

            savedNames.forEach((name, channelId) => showName(channelId, name, false));
        },

        resync: (): void => {
            const directory = state.directory;
            if (!isStopped && directory.isOpen && directory.error && isConnectionCause(directory.error)) {
                directory.isLoading = directory.rows.length === 0;
                directory.error = null;
                search.set(directory.query, { isAtOnce: true });
            }
        },

        stop: (): void => {
            isStopped = true;
            state.leaveQuestion = null;
            search.stop();
        }
    };
}
