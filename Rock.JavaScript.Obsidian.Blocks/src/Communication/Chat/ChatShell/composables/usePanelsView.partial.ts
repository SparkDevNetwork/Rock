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
// The panel column's kinds and what each panel asks of the shell: what the column can hold, the
// lists it opens and lets go of on the shell by their kind, and the panels' wiring (the members
// panel and its two dialogs, the threads list and the drawer's follow and older replies, the
// pinned list's rows, and a search result's opening). Which
// panel shows, and how the column and the panes move, is the frame's (useFrameView); a new kind of
// panel is named and wired here, and the frame shows it.

import { computed, Ref, watch } from "vue";
import { ToastNotice } from "../components/errorToast.partial.obs";
import { ChatShell } from "../shell.partial";
import { ChatPerson } from "../types.partial";
import { searchStatus, shownMembers, successorChoices } from "./useMembers.partial";
import { useRoomsView } from "./useRoomsView.partial";
import { FollowError, OpenThreadState, ThreadListState, unfollowNotice } from "./useThreads.partial";
import type { LandingCheck, ReplyLanding } from "./useLandings.partial";

// #region Types

/**
 * What the panel column can hold: the open conversation's threads, Activity (the mentions inbox
 * and every thread followed, across conversations), the members panel, the open conversation's
 * pinned messages or its details, message search, one thread in its drawer, or a person's full
 * profile.
 */
export type PanelKind = "threads" | "activity" | "members" | "pins" | "details" | "search" | "thread" | "person";

/** The panels opened by a button of their own, which take each other's and a thread's place. */
export type ListPanelKind = "threads" | "activity" | "members" | "pins" | "details" | "search";

/** The panels about the open conversation, which follow it to the next; Activity spans every conversation. */
export type ConversationListKind = "threads" | "members" | "pins" | "details";

/**
 * Whether a panel is one opened by its own button, so a thread opened from the conversation takes its place.
 *
 * @param kind What the column holds.
 *
 * @returns True for a list or the details.
 */
export function isListPanel(kind: PanelKind | null): kind is ListPanelKind {
    return kind === "threads" || kind === "activity" || kind === "members" || kind === "pins" || kind === "details" || kind === "search";
}

/**
 * Whether a panel is about the open conversation, so it follows the conversation to the next.
 *
 * @param kind What the column holds.
 *
 * @returns True for the threads list, the roster, the pinned list and the conversation's details.
 */
export function isConversationList(kind: PanelKind | null): kind is ConversationListKind {
    return kind === "threads" || kind === "members" || kind === "pins" || kind === "details";
}

/** Activity holds the reader's mentions, followed threads and scheduled messages. */
export type ActivityTab = "mentions" | "threads" | "scheduled";

/** The list the column draws: Activity's shown tab, or the open panel itself. */
export type ShownList = "scheduled" | "threads" | "mentions" | "members" | "pins" | "details" | "search" | "thread" | "person";

/** The list a thread was opened from, which its back chevron returns to, or null when it was opened from the conversation. */
export type ThreadOrigin = "threads" | "activity" | "search" | null;

/** The list or thread a person's profile was opened from, which its back chevron returns to, or null for none. */
export type PersonOrigin = "members" | "thread" | null;

/** What the members panel, the remove confirm and Add people draw of the roster. */
export type MembersPanelViews = ReturnType<typeof membersPanelViews>;

/** What the threads list and the drawer read of the shell's threads, and what they ask of it. */
export type ThreadsPanelWiring = ReturnType<typeof threadsPanelWiring>;

/** What the pinned list's rows ask of the frame and the shell. */
export type PinsPanelWiring = ReturnType<typeof pinsPanelWiring>;

/** How a search result opens where it lives. */
export type SearchPanelWiring = ReturnType<typeof searchPanelWiring>;

/** What a search's results need of the frame that holds them. */
export type SearchColumn = {
    /** Whether the column holds a conversation's results: Search itself, or a thread opened from it. */
    isHeld: () => boolean;

    /** The list a reply's thread goes back to: Activity for its search, else Search. */
    origin: () => ThreadOrigin;

    /** Opens a thread at a reply, keeping the list it was opened from. */
    landOnReply: (landing: ReplyLanding, origin: ThreadOrigin) => Promise<void>;

    /** Opens a conversation and lands on a message in it, saying when it is too far back. */
    landInConversation: (channelId: string, messageId: number) => Promise<LandingCheck>;

    /** Brings the conversation a result opens over the results, where only one pane shows. */
    showResult: () => void;

    /** Lays a floating notice. */
    showNotice: (notice: ToastNotice) => void;
};

/**
 * A list the column holds on the shell: the open conversation's threads, every thread followed
 * (Activity's Threads), the mentions inbox, the roster, the pinned list, a search's results, or
 * the conversation's details, which ask Rock whether the person may rename it.
 */
export type ColumnList = "scheduled" | "threads" | "followed" | "mentions" | "members" | "pins" | "details" | "search";

/** The lists the column opens on the shell, each by what it shows. */
export type PanelLists = {
    /**
     * Asks the shell for a list the column now shows. Resolves once its first page is in, or with
     * nothing to ask for at once; the shell says a failure itself.
     */
    openList: (list: ColumnList) => Promise<void>;

    /** Lets go of a list the column showed; none lets go of nothing. */
    closeList: (list: ColumnList | null) => void;

    /**
     * Holds the list now shown in place of the one held, when they differ, for a panel whose list
     * changes while it stays open.
     */
    showList: (list: ColumnList) => Promise<void>;
};

// #endregion Types

/**
 * The list Activity's tab shows.
 *
 * @param tab Activity's tab.
 *
 * @returns The mentions inbox, or every thread followed.
 */
export function tabList(tab: ActivityTab): ColumnList {
    return tab === "threads" ? "followed" : tab;
}

/**
 * The lists the column opens and lets go of on the shell, each by what it shows, so a new list is
 * one more here. Opening the mentions inbox is the visit that marks mentions seen, so the column
 * asks for a list only while it is shown.
 *
 * @param shell The block's shell, read on every use since a birthdate replaces it.
 * @param activeChannelId The open conversation, whose threads and roster the column lists.
 *
 * @returns How the column opens and lets go of each list.
 */
export function panelLists(shell: Readonly<Ref<ChatShell>>, activeChannelId: Readonly<Ref<string | null>>): PanelLists {
    /** The list the column holds on the shell, so a list shown again is not asked for twice. */
    let held: ColumnList | null = null;

    function openList(list: ColumnList): Promise<void> {
        const channelId = activeChannelId.value;
        held = list;
        if (list === "mentions") {
            return shell.value.mentions.openInbox();
        }

        if (list === "followed") {
            return shell.value.threads.openList(channelId ?? "", "all");
        }

        // A search is begun by what opened it, with its scope and words, so the column asks nothing.
        if (list === "search" || list === "scheduled") {
            return Promise.resolve();
        }

        if (channelId) {
            if (list === "pins") {
                return shell.value.pins.open(channelId);
            }

            // Asked each time they open, as the rename door would answer now.
            if (list === "details") {
                return shell.value.rooms.detailsOpened(channelId);
            }

            return list === "threads" ? shell.value.threads.openList(channelId, "channel") : shell.value.members.open(channelId);
        }

        return Promise.resolve();
    }

    function closeList(list: ColumnList | null): void {
        if (list === held) {
            held = null;
        }

        if (list === "threads" || list === "followed") {
            shell.value.threads.closeList();
        }
        else if (list === "mentions") {
            shell.value.mentions.closeInbox();
        }
        else if (list === "members") {
            shell.value.members.close();
        }
        else if (list === "pins") {
            shell.value.pins.close();
        }
        else if (list === "search") {
            shell.value.search.close();
        }
    }

    function showList(list: ColumnList): Promise<void> {
        if (list === held) {
            return Promise.resolve();
        }

        closeList(held);
        return openList(list);
    }

    return { openList, closeList, showList };
}

/**
 * Works out what the members panel, the remove confirm and Add people draw. The two dialogs that
 * change who is in the room stand over the frame rather than in the panel, but all three read the
 * same roster and the same room, by its title, its kind and its head count.
 *
 * @param shell The block's shell, read on every draw since a birthdate replaces it.
 * @param rooms What the frame draws of rooms, for the room's title and kind.
 * @param campuses The church's campuses, for a person's campus in Add people's search.
 *
 * @returns Each part's props.
 */
export function membersPanelViews(shell: Readonly<Ref<ChatShell>>, rooms: Pick<ReturnType<typeof useRoomsView>, "roomTitles" | "roomKinds">, campuses: Array<{ guid: string, name?: string | null }>) {
    const { roomTitles, roomKinds } = rooms;

    /** The church's campus names by guid in lower case, for a person's campus in Add people's search. */
    const campusNames: Record<string, string> = Object.fromEntries(campuses.map(campus => [campus.guid.toLowerCase(), campus.name ?? ""]));

    /** The room the roster is of: its name, whether it is a channel, and its head count once its facts are read. */
    const room = computed(() => {
        const channelId = shell.value.members.state.channelId ?? "";
        return {
            channelName: roomTitles.value[channelId] ?? "",
            isChannel: roomKinds.value[channelId] === "channel",
            memberCount: shell.value.rooms.factsOf(channelId)?.member_count ?? null
        };
    });

    const membersView = computed(() => {
        const members = shell.value.members.state;
        const isQuery = members.query.trim() !== "";
        return {
            ...room.value,
            members: shownMembers(members),
            hasMore: isQuery ? members.search.hasMore : members.hasMore,
            // The list never waits on Rock: only Add people's place is held until it answers.
            isLoading: members.isLoading,
            isAddPending: members.isReadingRights,
            isLoadingMore: members.isLoadingMore,
            error: members.error,
            moreError: members.moreError,
            query: members.query,
            searchStatus: searchStatus(members),
            searchError: members.search.error,
            canManageMembers: members.canManageMembers,
            isChatAdministrator: members.isChatAdministrator,
            removals: members.removals
        };
    });

    const removeView = computed(() => {
        const members = shell.value.members.state;
        const confirming = members.confirming;
        return {
            channelName: room.value.channelName,
            isChannel: room.value.isChannel,
            member: confirming,
            isLastLeader: !!confirming && members.isSuccessorAsked,
            choices: successorChoices(members),
            query: members.successorQuery,
            refusal: members.successorRefusal,
            isRemoving: !!confirming && members.removals[confirming.person_alias_guid]?.kind === "removing"
        };
    });

    const addView = computed(() => {
        const adding = shell.value.members.state.adding;
        return {
            ...room.value,
            campusNames,
            isOpen: adding.isOpen,
            query: adding.query,
            people: adding.people,
            isSearching: adding.isSearching,
            error: adding.error,
            isAdding: adding.isAdding,
            refusal: adding.refusal
        };
    });

    return { membersView, removeView, addView };
}

/**
 * The threads list and the thread drawer's wiring to the shell: the list's tab, refresh and
 * paging, a follow change from either and where its refusal is said, and the drawer's older
 * replies. Which panel shows is the frame's; this is what the two panels ask of the shell.
 *
 * @param shell The block's shell, read on every use since a birthdate replaces it.
 * @param activeChannelId The open conversation.
 * @param drawnThread The thread the drawer draws, whose follow change and replies are the drawer's.
 * @param showNotice Shows a toast that is not a failure, one per code.
 *
 * @returns The panels' values and handlers.
 */
export function threadsPanelWiring(shell: Readonly<Ref<ChatShell>>, activeChannelId: Readonly<Ref<string | null>>, drawnThread: Readonly<Ref<OpenThreadState | null>>, showNotice: (notice: ToastNotice) => void) {
    /** The threads list the panel draws, as the shell's threads hold it. */
    const threadList = computed((): ThreadListState => shell.value.threads.state.list);

    /**
     * A refused follow change is said once: by the drawer while it holds that thread, the drawer
     * it went back from included, and otherwise by the list's row.
     */
    const drawerFollowError = computed((): FollowError | null => {
        const error = shell.value.threads.state.followError;
        return error && error.rootId === drawnThread.value?.rootId ? error : null;
    });
    const listFollowError = computed((): FollowError | null => drawerFollowError.value ? null : shell.value.threads.state.followError);

    function onThreadsRefresh(): void {
        void shell.value.threads.refresh();
    }

    /** The list's loader, whose promise the list's paging waits on. */
    function loadMoreThreads(): Promise<void> {
        return shell.value.threads.loadMore();
    }

    /**
     * A follow change from a row or the drawer: the bell changes at once and a refusal comes back
     * beside it. Following says nothing more; an unfollow that lands says what it means.
     */
    async function onFollowFromList(rootId: number, isFollowing: boolean): Promise<void> {
        if (!await shell.value.threads.follow(rootId, isFollowing) || isFollowing) {
            return;
        }

        showNotice(unfollowNotice);
    }

    /** The drawer's toggle, saved as the list's is. */
    function onFollowThread(isFollowing: boolean): void {
        if (drawnThread.value) {
            void onFollowFromList(drawnThread.value.rootId, isFollowing);
        }
    }

    return { threadList, drawerFollowError, listFollowError, onThreadsRefresh, loadMoreThreads, onFollowFromList, onFollowThread };
}

/**
 * The pinned list's rows: a press lands on the message in the conversation, scrolled to, flashed
 * and focused, as a Mentions row does; the panel stays beside it on a wide screen and gives way to
 * it on a phone, and a tablet's sheet gives way to every landing. A message further back than a
 * landing fetches is said by the landing itself. Unpin asks the list.
 *
 * @param shell The block's shell, read on every use since a birthdate replaces it.
 * @param isPhone Whether the chat shows one pane at a time.
 * @param landInConversation Opens the conversation and lands on a message in it.
 * @param endPanel Closes the column without moving focus, which the landing takes.
 *
 * @returns The rows' handlers.
 */
export function pinsPanelWiring(shell: Readonly<Ref<ChatShell>>, isPhone: Readonly<Ref<boolean>>, landInConversation: (channelId: string, messageId: number) => Promise<LandingCheck>, endPanel: () => void) {
    async function onPinOpen(messageId: number): Promise<void> {
        const channelId = shell.value.pins.state.channelId;
        if (!channelId) {
            return;
        }

        if (isPhone.value) {
            endPanel();
        }

        await landInConversation(channelId, messageId);
    }

    function onPinUnpin(messageId: number): void {
        void shell.value.pins.unpin(messageId);
    }

    return { onPinOpen, onPinUnpin };
}

/**
 * A search result opens where it lives, as a Mentions row does: a message in its conversation,
 * scrolled to, flashed and focused, with the results beside it, and a reply in its thread with a
 * way back to the list it came from, Search or Activity. A room the reader has no sidebar row for,
 * a public room not joined, gets its stand-in row from the answer so its Join bar is drawn at once.
 * A search of the conversation follows the reader to the next one while the results are held.
 * Activity's field tells the search its words, and emptied it begins the search afresh, which
 * brings Activity's tabs back.
 *
 * @param shell The block's shell, read on every use since a birthdate replaces it.
 * @param activeChannelId The open conversation.
 * @param column What the results need of the frame: whether the column holds a conversation's results, Search itself or a thread opened from it; the list a reply's thread goes back to; the landings; and bringing a result's conversation over the results where only one pane shows.
 *
 * @returns The rows' handlers, a result's and a file's, and Activity's field's.
 */
export function searchPanelWiring(shell: Readonly<Ref<ChatShell>>, activeChannelId: Readonly<Ref<string | null>>, column: SearchColumn) {
    const { isHeld, origin, landOnReply, landInConversation, showResult, showNotice } = column;

    function onSearchOpen(messageId: number): void {
        const search = shell.value.search;
        const row = search.state.rows.find(r => r.message.id === messageId);
        if (!row) {
            return;
        }

        search.opened(messageId);
        const room = search.state.rooms[row.channel_id];
        if (room) {
            shell.value.rooms.searchRoomFound(room);
        }

        land(row.channel_id, row.parent_id, messageId);
    }

    /** A file in Files lands on the message it was sent with, in its thread where it was a reply, as a result does. */
    function onFileOpen(fileId: string): void {
        const search = shell.value.search;
        const channelId = search.state.files.channelId;
        const row = search.state.files.rows.find(r => r.id === fileId);
        if (!row || !channelId) {
            return;
        }

        search.openedFile(fileId);
        land(channelId, row.parent_id, row.message_id);
    }

    /** Lands on a message: a reply in its thread with a way back to the list, else in its conversation beside the list. */
    function land(channelId: string, rootId: number | null, messageId: number): void {
        if (rootId !== null) {
            if (channelId !== activeChannelId.value) {
                void shell.value.selectChannel(channelId);
            }
            void landOnReply({ channelId, rootId, messageId }, origin());
            return;
        }

        showResult();
        void landInConversation(channelId, messageId);
    }

    // Results never move live; only a search of the conversation runs again in the next one.
    watch(activeChannelId, channelId => {
        if (isHeld()) {
            void shell.value.search.channelShown(channelId);
        }
    });

    function onActivityQuery(text: string): void {
        if (text.trim() === "") {
            void shell.value.search.begin({ scope: "all", channelId: null });
        }
        else {
            shell.value.search.setQuery(text);
        }
    }

    /**
     * From's people before a name is typed: the searched conversation's own, from its sidebar row.
     * A search of every conversation is about no one conversation's people, so it offers none.
     */
    const fromPeople = computed((): ChatPerson[] => {
        const search = shell.value.search.state;
        return search.scope === "conversation" && search.channelId ? shell.value.channels.rowOf(search.channelId)?.dm_people ?? [] : [];
    });

    return { onSearchOpen, onFileOpen, onActivityQuery, fromPeople };
}
