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
// The chat's frame, mounted as the block: three columns side by side while the block is wide, and
// one pane at a time once the block itself is narrower than 660px, whatever the window's width,
// since a block in a narrow zone of a wide screen has no more room than a phone. Opening a
// conversation on a phone brings its pane in over the list, Back returns to the list, and nothing
// focuses the composer on its own there, because that would raise the keyboard over the messages.
//
// The shell behind the block is replaced with a plain reactive stand-in, so the frame is tested
// without a platform. jsdom lays nothing out, so the block's width comes from a ResizeObserver the
// test reports through.
import { readFileSync } from "fs";
import { join } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, h, nextTick, onErrorCaptured, reactive, ref } from "vue";
import { ChannelFacts, MentionRow, SidebarRow, TimelineMessage } from "../../../../src/Communication/Chat/ChatShell/types.partial";
import { ShellOptions } from "../../../../src/Communication/Chat/ChatShell/shell.partial";
import ChannelDirectoryComponent from "../../../../src/Communication/Chat/ChatShell/components/channelDirectory.partial.obs";
import ChannelSidebarComponent from "../../../../src/Communication/Chat/ChatShell/components/channelSidebar.partial.obs";
import EmojiPickerComponent from "../../../../src/Communication/Chat/ChatShell/components/emojiPicker.partial.obs";
import { chatSessionKey, SessionContext } from "../../../../src/Communication/Chat/ChatShell/chatSession.partial";
import ComposerComponent from "../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs";
import MessageFeedComponent from "../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs";
import MessageReactionsComponent from "../../../../src/Communication/Chat/ChatShell/components/messageReactions.partial.obs";
import ProfileCardComponent from "../../../../src/Communication/Chat/ChatShell/components/profileCard.partial.obs";
import SearchPanelComponent from "../../../../src/Communication/Chat/ChatShell/components/searchPanel.partial.obs";
import ThreadDrawerComponent from "../../../../src/Communication/Chat/ChatShell/components/threadDrawer.partial.obs";
import ThreadsPanelComponent from "../../../../src/Communication/Chat/ChatShell/components/threadsPanel.partial.obs";
import { createRooms, LeaveQuestion, RoomsDependencies } from "../../../../src/Communication/Chat/ChatShell/composables/useRooms.partial";
import { createScheduled } from "../../../../src/Communication/Chat/ChatShell/composables/useScheduled.partial";
import { LeftPlace, PageUpdateDependencies } from "../../../../src/Communication/Chat/ChatShell/composables/usePageUpdate.partial";
import { createDrafts } from "../../../../src/Communication/Chat/ChatShell/composables/useDrafts.partial";
import { createTerms } from "../../../../src/Communication/Chat/ChatShell/composables/useTerms.partial";
import { createMarkAll } from "../../../../src/Communication/Chat/ChatShell/composables/useMarkRead.partial";
import { createChannelStore } from "../../../../src/Communication/Chat/ChatShell/stores/channelStore.partial";
import { Gifs, gifsKey } from "../../../../src/Communication/Chat/ChatShell/composables/useGifs.partial";
import { createMessageMotion } from "../../../../src/Communication/Chat/ChatShell/messageMotion.partial";
import { fakeAi, preparedMessage } from "./aiShapes";
import { online } from "./statusShapes";
import { badgesIn, chatSheet, createStatusStore, shellFolder, StatusStore, styleRules } from "./statusStore";
import { typeOver, typeText } from "../messageBox";
import { reducedMotionTokens } from "./ui/partStyle";

// #region Stand-ins

const team: SidebarRow = sidebarRow({ channel_id: "c0000001-0000-4000-8000-000000000000", name: "Worship Team" });
const dmAnna: SidebarRow = sidebarRow({
    channel_id: "c0000005-0000-4000-8000-000000000000",
    channel_type: "dm",
    dm_people: [{ person_alias_guid: "anna-kim", nick_name: "Anna", last_name: "Kim", avatar_url: null }],
    dm_other_count: 1,
    room_kind: "person",
    title: "Anna Kim"
});

/** A sidebar row in the exact shape chat_get_bootstrap answers. */
function sidebarRow(overrides: Partial<SidebarRow> & { channel_id: string }): SidebarRow {
    return {
        name: null,
        icon_url: null,
        channel_type: "shared",
        is_public: false,
        always_shown: false,
        is_member: true,
        is_favorite: false,
        notify_mode: "all",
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
        can_mention: true,
        dm_people: null,
        dm_other_count: null,
        room_kind: "channel",
        title: overrides.name ?? "",
        preview_line: "",
        ...overrides
    };
}

/**
 * The thread a test holds for a push to land in, by reply id: its newest page, and the older pages
 * each loadOlderReplies call answers, in order, when the test answers it.
 */
let mockThreadPages: { newest: number[], older: number[][] } | null = null;

/** The loadOlderReplies calls waiting for the test to answer them, oldest first. */
const mockOlderAnswers: Array<() => void> = [];

/** The shell the test mounted last, so a test can open a draft on it. */
let mockTermsText: { version: number, body: string, url: string } | null = null;
let mockShell: Record<string, unknown> | null = null;

/** Set by a test about the start, so the next shell is still signing in when the block mounts. */
let mockStarting = false;

/** Set by a test about a linked room the page load cannot open: the start opens nothing. */
let mockOpenRefused = false;

/**
 * Rooms the reader may not read: opening one is refused, and a page load whose link names one puts
 * it on screen as it asks, then falls back to the first room on the sidebar, as the shell's does.
 */
const mockRefusedRooms = new Set<string>();

/** The phone pane the block drew as its shell started, before sign-in could name any room. */
let mockPaneAtStart: string | null = null;

/** What the block built its last shell with, which carries the frame's views for a mention's jump. */
let mockShellOptions: ShellOptions | null = null;

/** The room the block asked the shell to open first: a link's, or where the tab was left. */
const linkedRoom = (): string | null => mockShellOptions?.linkedChannelId?.toLowerCase() ?? null;

/** Where the block says the page may be left at now, as the watch for newer code asks it. */
let mockLeave: PageUpdateDependencies["leave"] | null = null;

/** The real status store the fake shell's presence holds, made with each shell. */
let mockStatus: StatusStore | null = null;

/** The device's storage the drafts keep to, kept across a test's mounts as a browser keeps it over a reload. */
const mockStorage = new Map<string, string>();

/** The block's actions, as the page asks Rock for them; answered by each test that asks. */
const mockInvoke = jest.fn();

/** Each conversation's timeline as the stand-in holds it, so a test can put messages in one. */
const mockTimelines = new Map<string, { messages: TimelineMessage[] }>();

/** A conversation's timeline, made once and kept, as the shell's timelines are. */
function timelineOf(channelId: string): { messages: TimelineMessage[] } {
    let timeline = mockTimelines.get(channelId);
    if (!timeline) {
        timeline = reactive({ messages: [] as TimelineMessage[], isLoaded: true, hasMore: false, readCursor: null, unreadCount: 0, firstUnreadId: null, isBehind: false, verifiedThrough: null });
        mockTimelines.set(channelId, timeline);
    }

    return timeline;
}

/** A stored text message in the shape history answers, from Anna unless a test says otherwise. */
function storedMessage(id: number, extra: Partial<TimelineMessage> = {}): TimelineMessage {
    return {
        id,
        parent_id: null,
        person_alias_guid: "a0000002-0000-4000-8000-000000000000",
        sender_nick_name: "Anna",
        sender_last_name: "Kim",
        sender_avatar_url: null,
        sender_listed: true,
        message_type: "text",
        body: `message ${id}`,
        pieces: null,
        blocks: null,
        created_at: new Date().toISOString(),
        edited_at: null,
        deleted_at: null,
        visibility: "visible",
        visibility_notice: null,
        ...extra
    } as unknown as TimelineMessage;
}

/**
 * The init box the block reads. A test may add a field an older Rock sent, to show the block no
 * longer reads it.
 */
const mockConfig: Record<string, unknown> = {};

function resetConfig(): void {
    for (const key of Object.keys(mockConfig)) {
        delete mockConfig[key];
    }

    Object.assign(mockConfig, {
        session: { gate: "ok", personAliasGuid: "a0000001-0000-4000-8000-000000000000", personNickName: "Jordan", personLastName: "Ellis", canStartDm: true },
        channelGuid: null,
        areSharedChannelsFilteredByCampus: false,
        organizationName: "Sun Valley Church"
    });
}

resetConfig();

/** The shell the block drives, reduced to what the frame reads, ready with two rooms loaded. */
function fakeShell(): Record<string, unknown> {
    const state = reactive({
        phase: mockStarting ? "starting" : "ready",
        startWait: null as string | null,
        isOpening: false,
        gate: "ok",
        connection: { cause: "ok", isFirstLoad: false, isTrying: false },
        errors: [],
        activeChannelId: null as string | null,
        conversationChoice: null as { channelId: string, position: "resume" } | null,
        banner: null,
        isComposerOpen: true,
        limits: { dm_max_others: 8, dm_name_max_length: 100 },
        isPushOffered: false,
        push: "offered",
        appSignOut: "none",
        // Browse's preview, none until a row is chosen
        preview: { channelId: null as string | null, isLoading: false, error: null as Record<string, unknown> | null }
    });

    const threads = fakeThreads();
    const mentions = fakeMentions();
    const rooms = fakeRooms();

    // the real drafts, on a storage that outlives the block as a browser's does
    const drafts = createDrafts({
        window,
        storage: {
            get length(): number {
                return mockStorage.size;
            },
            key: (index: number) => Array.from(mockStorage.keys())[index] ?? null,
            getItem: (key: string) => mockStorage.get(key) ?? null,
            setItem: (key: string, value: string) => void mockStorage.set(key, value),
            removeItem: (key: string) => void mockStorage.delete(key)
        },
        tenantId: "t0000001-0000-4000-8000-000000000000",
        personAliasGuid: (mockConfig.session as { personAliasGuid: string | null }).personAliasGuid ?? "",
        signInMark: () => ({ owner: (mockConfig.session as { personAliasGuid: string | null }).personAliasGuid?.toLowerCase() ?? "", kept: true })
    });
    mockShell = {
        state,
        personChanged: jest.fn(),
        // of all the shell asks for this, the drafts alone are real here
        get hasUnsent() {
            return drafts.hasWords;
        },
        // the connection owner's one Try again, which the whole chat's state draws
        connection: { retry: jest.fn() },
        // revealed from the start, so a test that is not about the first load sees the frame as it is after it
        reveal: {
            state: reactive({ kind: "channel", isSkeletonShown: false, isSidebarRevealed: true, isMainRevealed: true, isReleased: true }),
            holdFace: jest.fn(),
            stop: jest.fn()
        },
        // every row listed but a hidden one, as the store lists them with no direct message waiting for its first message
        channels: reactive({
            rows: [team, dmAnna],
            get listed(): SidebarRow[] {
                return this.rows.some(row => row.hidden) ? this.rows.filter(row => !row.hidden) : this.rows;
            },
            // a room's row and kind as the store finds them: the row first, then the room's own facts
            rowOf(channelId: string): SidebarRow | undefined {
                return this.rows.find(row => row.channel_id === channelId);
            },
            roomKindOf(channelId: string): SidebarRow["room_kind"] | null {
                return this.rowOf(channelId)?.room_kind ?? (rooms as unknown as ReturnType<typeof roomsOf>).state.facts[channelId]?.room_kind ?? null;
            },
            loadState: "loaded",
            retryLoad: jest.fn()
        }),
        // no window far back is open in these conversations, and one asked for reads nothing
        timelines: {
            state: timelineOf,
            windowOf: () => null,
            windowCount: () => 0,
            openWindow: jest.fn(async () => "stop"),
            closeWindow: jest.fn(),
            stopOpening: jest.fn(),
            copies: (channelId: string, messageId: number) => timelineOf(channelId).messages.filter(message => message.id === messageId)
        },
        motion: createMessageMotion(),
        // GIFs off, so no composer draws the picker; a test reads which shell its calls reach
        gifs: { isOn: () => false, search: jest.fn(), covers: jest.fn(async () => ({ ok: true, words: [] })), turnOff: jest.fn() },
        // the latest failure, as the sender tells it, held so a test can say a send just failed; its
        // sends are reactive, as the sender's own rows are, so a test's new sends reach what reads them
        sender: reactive({ hasPending: false, pending: (): unknown[] => [], retryAll: jest.fn(async () => true), discard: jest.fn(), lastFailure: () => mockFailureNews.last }),
        drafts,
        // one place's files and GIF waiting, for every place
        trayOf: jest.fn((tray => () => tray)({ files: [], gif: null, notice: null, endNotice: jest.fn() })),
        reloadLoses: jest.fn(() => null),
        directMessages: reactive({
            boxText: "",
            draft: null,
            chosen: [],
            error: null,
            refused: null,
            lookup: { status: "idle", channelId: null, isSlow: false },
            recent: null,
            returned: null,
            tellReturned: jest.fn(() => { directMessagesOf().returned = null; }),
            search: jest.fn(async () => []),
            choose: jest.fn(),
            unchoose: jest.fn(),
            edit: jest.fn((body: string) => { directMessagesOf().boxText = body; }),
            begin: jest.fn(),
            close: jest.fn(),
            sendFirst: jest.fn(async () => true),
            discardFailed: jest.fn()
        }),
        isNewMessageShown: true,
        openDirectMessage: jest.fn(),
        // The page load opens the channel a link named, as the shell's start does.
        start: jest.fn(async () => {
            mockPaneAtStart = document.querySelector("[data-testid='chat-frame']")?.getAttribute("data-pane") ?? null;
            if (mockOpenRefused) {
                // the page load tries the linked room, which refuses, and settles on none
                state.isOpening = true;
                await Promise.resolve();
                state.isOpening = false;
                return;
            }

            if (linkedRoom()) {
                state.activeChannelId = linkedRoom();
            }

            if (state.activeChannelId && mockRefusedRooms.has(state.activeChannelId)) {
                await nextTick();
                state.activeChannelId = null;
                state.activeChannelId = team.channel_id;
            }
        }),
        stop: jest.fn(async () => {
            (mockShell?.drafts as { stop: () => void } | undefined)?.stop();
        }),
        // answers how the open went, as the shell's does: a room the reader may not read is refused
        selectChannel: jest.fn(async (channelId: string) => {
            if (mockRefusedRooms.has(channelId)) {
                return "refused";
            }

            state.conversationChoice = { channelId, position: "resume" };
            state.activeChannelId = channelId;
            return "opened";
        }),
        // the feed's Try again, which the shell reads through its one open
        reloadChannel: jest.fn(async () => "opened"),
        relink: jest.fn(),
        // the room the page load opens first, known before sign-in: here the link's
        openingRoom: linkedRoom,
        readPreview: jest.fn(async () => undefined),
        seen: jest.fn(),
        markRead: jest.fn(),
        // Mark all as read, its confirm closed
        markAll: reactive({ state: { isAsking: false }, shown: () => ({ count: 0, mentioned: 0 }), ask: jest.fn(), cancel: jest.fn(), confirm: jest.fn(async () => undefined), attach: () => () => undefined }),
        // no visit here holds a position marked unread
        isReadHeld: () => false,
        cameBack: jest.fn(),
        firstMessageShown: jest.fn(),
        send: jest.fn(),
        turnOnPush: jest.fn(),
        turnOffPush: jest.fn(),
        signOutApps: jest.fn(async () => {
            state.appSignOut = "busy";
        }),
        wordsBack: reactive({ sentence: null, hasText: false, copy: jest.fn(async () => undefined), drop: jest.fn() }),
        dismissAppSignOut: jest.fn(() => {
            state.appSignOut = "none";
        }),
        notePress: jest.fn(),
        playPushSound: jest.fn(() => false),
        previewSound: jest.fn(),
        isChannelOnScreen: () => false,
        // as the shell answers it: the thread open in the drawer, on a page the test calls visible
        isThreadOnScreen: (rootId: number) => (threads.state as { thread: { rootId: number } | null }).thread?.rootId === rootId,
        appBadge: () => 0,
        loadOlder: jest.fn(),
        dismissError: jest.fn(),
        sendReply: jest.fn(),
        threads,
        mentions,
        scheduled: createScheduled(async () => ({ ok: true, data: { messages: [] } }), drafts),
        rooms,
        profile: fakeProfile(),
        nameBadges: { register: () => () => undefined, of: () => [] },
        roomKindOf: (channelId: string) => (rooms as unknown as ReturnType<typeof roomsOf>).state.facts[channelId]?.room_kind ?? null,
        members: fakeMembers(),
        search: fakeSearch(),
        prefs: fakePrefs(),
        // nobody here may use an AI, so nothing it draws shows
        ai: fakeAi(),
        blocks: fakeBlocks(),
        reports: fakeReports(),
        forwards: fakeForwards(),
        // a church with no terms: nobody is asked
        terms: createTerms(async () => ({ ok: true, status: 200, data: mockTermsText })),
        replyInDm: jest.fn(async () => true),
        // no one else typing, and the person's own typing asked of nothing
        presence: { state: reactive({ typists: {} }), typed: jest.fn(), typingIn: () => null, status: (mockStatus = createStatusStore({ isSeeded: false })).store },
        // the quotes the composers draw and the Up key's edit, as useMessageActions holds them
        messageActions: {
            state: reactive({ editing: null, confirmingDelete: null, quotes: {}, crossings: {} }),
            startEditNewest: jest.fn(() => false),
            cancelQuote: jest.fn(),
            saveEdit: jest.fn(async () => true),
            cancelEdit: jest.fn(),
            keepEditText: jest.fn(),
            keptEditText: jest.fn(() => null),
            keptEditPieces: jest.fn(() => null),
            endIfLoginOver: jest.fn(() => false)
        },
        // the reactions the rows, the composers and the picker read, as useReactions holds them
        reactions: {
            state: reactive({ catalog: null as unknown[] | null, recents: [] as string[] }),
            favorites: [{ code: "thumbsup", label: "thumbs up", emoji: "👍", image_url: null }, { code: "pray", label: "folded hands", emoji: "🙏", image_url: null }],
            toggleCode: jest.fn(async () => undefined),
            loadCatalog: jest.fn(async () => null),
            recordRecent: jest.fn(),
            listReactors: jest.fn(async () => null)
        }
    };

    return mockShell;
}

/**
 * The person's settings the shell holds, as usePrefs' createPrefs answers them, reduced to the
 * state the block draws and the saves it asks for.
 */
/** The people the person blocked, as useBlocks holds them, with the calls the block makes. */
function fakeBlocks(): Record<string, unknown> {
    const state = reactive({ aliases: [] as string[], people: [] as unknown[], listState: "idle", confirming: null as unknown, busy: {}, notes: {} });
    return {
        state,
        setAliases: jest.fn(),
        // read from the aliases, so a block a test makes reaches everything that asks
        isBlocked: (personAliasGuid: string) => state.aliases.includes(personAliasGuid.toLowerCase()),
        maskEvent: (_event: string, payload: unknown) => payload,
        load: jest.fn(async () => undefined),
        ask: jest.fn((person: unknown) => {
            state.confirming = person;
        }),
        cancel: jest.fn(() => {
            state.confirming = null;
        }),
        confirm: jest.fn(async () => {
            state.confirming = null;
            return true;
        }),
        unblock: jest.fn(async () => true),
        changed: jest.fn(async () => undefined),
        stop: jest.fn()
    };
}

/** The report's question as useReports holds it: asking opens it, cancelling closes it. */
/** The forward dialog's owner as the shell holds it: asking opens the dialog on the message. */
function fakeForwards(): Record<string, unknown> {
    const state = reactive({ message: null as unknown, sourceChannelId: null as string | null, chosen: [], chosenRooms: [], query: "", note: "", isSending: false, refusal: null as string | null, stopped: null as unknown });
    return {
        state,
        results: () => null,
        roomResults: () => [],
        isSearching: () => false,
        searchFailure: () => null,
        retry: jest.fn(),
        noteLimit: () => 2000,
        ask: jest.fn((channelId: string, message: unknown) => {
            Object.assign(state, { message, sourceChannelId: channelId });
        }),
        setQuery: jest.fn(),
        choose: jest.fn(),
        unchoose: jest.fn(),
        chooseRoom: jest.fn(),
        unchooseRoom: jest.fn(),
        confirm: jest.fn(async () => undefined),
        close: jest.fn(() => {
            state.message = null;
        }),
        stop: jest.fn()
    };
}

function fakeReports(): Record<string, unknown> {
    const state = reactive({ subject: null as unknown, reason: null as string | null, note: "", isAlsoBlocking: false, isSending: false, error: null as string | null });
    return {
        state,
        ask: jest.fn((subject: unknown) => {
            Object.assign(state, { subject, reason: null, note: "", isAlsoBlocking: false, isSending: false, error: null });
        }),
        canSend: () => !!state.subject && !!state.reason,
        reasons: () => [{ value: "spam", label: "Spam" }, { value: "other", label: "Something else" }],
        noteLimit: () => 1000,
        confirm: jest.fn(async () => {
            state.subject = null;
            return "reported";
        }),
        cancel: jest.fn(() => {
            state.subject = null;
        }),
        stop: jest.fn()
    };
}

/** Message search as useSearch holds it, with the calls the block makes; a test puts its results in. */
function fakeSearch(): Record<string, unknown> {
    const state = reactive({
        query: "", ranQuery: null as string | null, scope: "all", channelId: null as string | null, from: null, date: "any",
        rows: [] as unknown[], rooms: {} as Record<string, unknown>, hasMore: false, isShortPage: false, cursor: null, isLoading: false, isLoadingMore: false,
        error: null, moreError: null, fieldNote: null, currentId: null as number | null
    });

    return {
        state,
        // Begun afresh, the words it carried run at once; Enter runs the words typed.
        begin: jest.fn(async (options: { scope: string, channelId: string | null, query?: string }) => {
            Object.assign(state, { scope: options.scope, channelId: options.channelId, query: options.query ?? "", ranQuery: options.query ? options.query : null, rows: [] });
        }),
        setQuery: jest.fn((text: string) => {
            state.query = text;
        }),
        run: jest.fn(async () => {
            state.ranQuery = state.query;
        }),
        setFrom: jest.fn(async () => undefined),
        setDate: jest.fn(async () => undefined),
        channelShown: jest.fn(async () => undefined),
        loadMore: jest.fn(async () => undefined),
        refresh: jest.fn(async () => undefined),
        opened: jest.fn((messageId: number) => {
            state.currentId = messageId;
        }),
        close: jest.fn(),
        remask: jest.fn(),
        stop: jest.fn()
    };
}

/** Whether the person has been through the welcome guide on some device of theirs, as most cells' has. */
let mockWelcomed = true;
afterEach(() => mockWelcomed = true);

function fakePrefs(): Record<string, unknown> {
    const state = reactive({
        me: { show_profile_details: true, is_open_dm_allowed: false, reaction_push: true, busy_until: null as string | null, appear_offline: false },
        meNotes: {},
        // her notification settings at their defaults, as a shell's are before a me is read
        notify: { notify_default: "all", highlight_words: [] as string[], message_sound: true, message_volume: 70, mention_sound: true, mention_volume: 70, missed_email: true },
        notifyNotes: {},
        // her sidebar choices at their defaults, Comfortable with Unread on top off
        sidebar: { sidebar_density: "comfortable", sidebar_unread_first: false },
        sidebarNotes: {},
        rooms: {} as Record<string, unknown>,
        announcement: null,
        isStatusRetrying: false,
        isMeRead: true,
        isWelcomed: mockWelcomed
    });

    return {
        state,
        roomOf: (channelId: string) => state.rooms[channelId] ?? { notes: {} },
        setMe: jest.fn(),
        setWelcomed: jest.fn(() => {
            state.isWelcomed = true;
        }),
        setNotifyMode: jest.fn(async () => undefined),
        setStarred: jest.fn(async () => undefined),
        setHidden: jest.fn(async () => undefined),
        setPersonSetting: jest.fn(async () => undefined),
        setReactionPush: jest.fn(async () => undefined),
        choose: jest.fn(async () => undefined),
        setSwitch: jest.fn(async () => undefined),
        setNotify: jest.fn(async () => undefined),
        isStatusKnown: () => true,
        shownStatus: () => ({ busy_until: state.me.busy_until, appear_offline: state.me.appear_offline }),
        setStatus: jest.fn(async () => undefined),
        isStatusRetrying: () => state.isStatusRetrying,
        stop: jest.fn()
    };
}

/**
 * The rooms the shell holds, as useRooms' createRooms answers them, reduced to the state the block
 * draws and the calls it makes: opening and closing the directory, Join, and each room's facts.
 */
function fakeRooms(): Record<string, unknown> {
    const state = reactive({
        directory: {
            isOpen: false,
            query: "",
            campus: { kind: "all" },
            show: "all",
            rows: [] as unknown[],
            total: 0,
            hasMore: false,
            isLoading: false,
            isSearching: false,
            isLoadingMore: false,
            error: null,
            moreError: null,
            isCampusLimited: false,
            emptyKind: "none" as string | null
        },
        facts: {} as Record<string, ChannelFacts>,
        joins: {} as Record<string, unknown>,
        leaves: {} as Record<string, unknown>,
        leaveQuestion: null as LeaveQuestion | null,
        renames: {} as Record<string, unknown>,
        typedNames: {} as Record<string, string>,
        canRename: {} as Record<string, boolean>,
        announcement: null
    });

    const leave = jest.fn(async () => undefined) as jest.Mock;

    return {
        state,
        openDirectory: jest.fn(() => {
            state.directory.isOpen = true;
        }),
        closeDirectory: jest.fn(() => {
            state.directory.isOpen = false;
        }),
        setQuery: jest.fn(),
        clearQuery: jest.fn(),
        setCampus: jest.fn(),
        setShow: jest.fn(),
        clearFilters: jest.fn(),
        loadMore: jest.fn(async () => undefined),
        retry: jest.fn(async () => undefined),
        join: jest.fn(async () => undefined),
        joinOf: (channelId: string) => state.joins[channelId] ?? { kind: "idle" },
        factsOf: (channelId: string) => state.facts[channelId] ?? null,
        channelOpened: jest.fn(async () => undefined),
        previewRoom: jest.fn(),
        // a found room with no row gets a stand-in row, as useRooms gives it, its facts unread
        searchRoomFound: jest.fn((room: { channel_id: string, title: string, is_public: boolean }) => {
            const channels = mockShell!.channels as { rows: SidebarRow[] };
            if (!channels.rows.some(row => row.channel_id === room.channel_id)) {
                channels.rows.push(sidebarRow({ channel_id: room.channel_id, name: room.title, is_public: room.is_public, is_member: false }));
            }
        }),
        askLeave: jest.fn((channelId: string) => {
            state.leaveQuestion = { channelId, title: state.facts[channelId]?.name ?? "", isGroup: false, isPublic: true };
        }),
        cancelLeave: jest.fn(() => {
            state.leaveQuestion = null;
        }),
        confirmLeave: jest.fn(() => {
            leave(state.leaveQuestion?.channelId);
            state.leaveQuestion = null;
        }),
        isMember: (channelId: string) => (state.leaves[channelId] as { kind: string } | undefined)?.kind !== "left" && (state.facts[channelId]?.is_member ?? (state.directory.rows as SidebarRow[]).some(row => row.channel_id === channelId && row.is_member)),
        leave,
        leaveOf: (channelId: string) => state.leaves[channelId] ?? { kind: "idle" },
        rename: jest.fn(async () => undefined),
        renameOf: (channelId: string) => state.renames[channelId] ?? { kind: "idle" },
        typeName: (channelId: string, name: string) => {
            state.typedNames[channelId] = name;
        },
        typedNameOf: (channelId: string) => state.typedNames[channelId] ?? null,
        detailsOpened: jest.fn(async () => undefined),
        canRenameOf: (channelId: string) => state.canRename[channelId] === true,
        stop: jest.fn()
    };
}

/** Gives the block's shell the rooms themselves in the fake's place, with these doors, and Browse listing these channels. */
function useRealRooms(doors: Pick<RoomsDependencies, "leaveChannel" | "renameConversation" | "getMemberRights">, listed: SidebarRow[] = [team]): void {
    const state = mockShell!.state as { activeChannelId: string | null };
    const fake = roomsOf().state as unknown as { leaveQuestion: LeaveQuestion | null };
    Object.assign(roomsOf(), createRooms({
        channels: mockShell!.channels as ReturnType<typeof createChannelStore>,
        activeChannelId: () => state.activeChannelId,
        isReadInDoubt: () => false,
        getChannel: jest.fn(), reloadSidebar: jest.fn(), announce: jest.fn(),
        notify: notice => mockShellOptions!.notify!(notice),
        limits: () => ({ directory_page_size: 20 }), isCampusLimited: false,
        listDirectory: async () => ({ ok: true, page: { channels: listed.map(row => ({ ...row, name: row.title, campus_id: null, description: null, group_type_name: null, can_post_code: null })), total: listed.length } }),
        openChannel: id => { state.activeChannelId = id; },
        ...doors
    }));
    // what the block read from the fake is read again, now from the rooms
    fake.leaveQuestion = { channelId: "", title: "", isGroup: false, isPublic: false };
}

/** The question asked over the frame, a dialog that is no panel. */
function question(): HTMLElement | null {
    return document.querySelector<HTMLElement>(".chat-dialog:not(.is-panel)");
}

function questionTitle(): string | undefined {
    return question()?.querySelector(".chat-dialog-title")?.textContent?.trim();
}

/** Presses one of the question's answers. */
function answerQuestion(answer: string): void {
    Array.from(question()?.querySelectorAll("button") ?? []).find(button => button.textContent?.trim() === answer)!.click();
}

/**
 * The profile the shell holds, as useProfile's createProfile answers it: the open card the block
 * draws, and the calls that open, read and close it.
 */
function fakeProfile(): Record<string, unknown> {
    const state = reactive({ card: null as Record<string, unknown> | null });
    return {
        state,
        openCard: jest.fn(),
        readPerson: jest.fn(async () => ({ ok: false, error: { code: "rpc.person_not_found", severity: "failed" } })),
        closeCard: jest.fn(() => {
            state.card = null;
        }),
        refreshCardDetails: jest.fn(),
        applyMessageEvent: jest.fn(),
        resync: jest.fn(),
        stop: jest.fn()
    };
}

/**
 * The roster the shell holds, as useMembers' createMembers answers it, reduced to state the panel
 * reads and the calls the block makes.
 */
function fakeMembers(): Record<string, unknown> {
    const state = reactive({
        channelId: null as string | null, rows: [], hasMore: false, isLoading: false, isLoadingMore: false,
        error: null, moreError: null, refusal: null, query: "",
        search: { query: null, rows: [], hasMore: false, isSearching: false, error: null },
        canManageMembers: false, isReadingRights: false, isChatAdministrator: false, removals: {}, confirming: null as unknown,
        successorQuery: "", successor: { query: null, rows: [], hasMore: false, isSearching: false, error: null }, successorRefusal: null,
        adding: { isOpen: false, query: "", people: null, isSearching: false, error: null, isAdding: false, refusal: null }
    });
    return {
        state,
        open: jest.fn(async (channelId: string) => {
            state.channelId = channelId;
        }),
        loadMore: jest.fn(async () => undefined),
        retry: jest.fn(async () => undefined),
        setQuery: jest.fn(),
        retrySearch: jest.fn(async () => undefined),
        close: jest.fn(() => {
            state.channelId = null;
        }),
        stop: jest.fn(),
        readAhead: jest.fn(),
        askRemove: jest.fn(),
        cancelRemove: jest.fn(),
        remove: jest.fn(async () => undefined),
        dismissRemoval: jest.fn(),
        setSuccessorQuery: jest.fn(),
        openAdd: jest.fn(),
        closeAdd: jest.fn(),
        setAddQuery: jest.fn(),
        retryAdd: jest.fn(async () => undefined),
        add: jest.fn(async () => undefined)
    };
}

/**
 * The threads the shell holds, as useThreads' createThreads answers them, reduced to state the
 * block reads and calls it makes: opening the list names the conversation and its tab.
 */
function fakeThreads(): Record<string, unknown> {
    const state = reactive({
        list: { tab: "channel", channelId: null as string | null, rows: [], hasMore: false, isLoading: false, isRefreshing: false, error: null },
        thread: null as Record<string, unknown> | null,
        followError: null as Record<string, unknown> | null
    });

    return {
        state,
        openList: jest.fn(async (channelId: string, tab?: string) => {
            state.list.channelId = channelId;
            // the tab last chosen stays unless one is named, as the real list keeps it
            state.list.tab = tab ?? state.list.tab;
        }),
        refresh: jest.fn(async () => undefined),
        loadMore: jest.fn(async () => undefined),
        closeList: jest.fn(),
        follow: jest.fn(async () => true),
        // The open thread as the drawer draws it, its root taken from the conversation that holds it.
        openThread: jest.fn(async (channelId: string, rootId: number) => {
            const root = timelineOf(channelId).messages.find(m => m.id === rootId) ?? storedMessage(rootId);
            const replies = (mockThreadPages?.newest ?? []).map(id => storedMessage(id, { parent_id: rootId }));
            const hasMore = (mockThreadPages?.older.length ?? 0) > 0;
            state.thread = { channelId, rootId, root, replies, following: false, readCursor: null, hasMore, isLoading: false, error: null, olderError: null };
        }),
        isOpen: (channelId: string, rootId: number) => {
            const thread = state.thread as { channelId: string, rootId: number, error: unknown } | null;
            return thread?.channelId === channelId && thread.rootId === rootId && !thread.error;
        },
        // Each older page waits for the test to answer it, then goes in above what is held, as
        // useThreads' loadOlderReplies does.
        loadOlderReplies: jest.fn(() => {
            const thread = state.thread as { rootId: number, replies: TimelineMessage[], hasMore: boolean } | null;
            if (!mockThreadPages || !thread) {
                return Promise.resolve();
            }

            return new Promise<void>(resolve => {
                mockOlderAnswers.push(() => {
                    const page = mockThreadPages?.older.shift() ?? [];
                    thread.replies.unshift(...page.map(id => storedMessage(id, { parent_id: thread.rootId })));
                    thread.hasMore = (mockThreadPages?.older.length ?? 0) > 0;
                    resolve();
                });
            });
        }),
        seen: jest.fn(),
        closeThread: jest.fn(async () => {
            state.thread = null;
        }),
        attach: jest.fn(() => () => undefined),
        applyEvent: jest.fn(),
        stop: jest.fn()
    };
}

/**
 * The mentions the shell holds, as useMentions' createMentions answers them, reduced to state the
 * block reads and calls it makes. A jump marks its row as the one opened and goes where
 * createMentions' jump goes: a reply's thread through the frame's view, else its conversation,
 * where the frame's landing opens it and lands on the message.
 */
function fakeMentions(): Record<string, unknown> {
    const state = reactive({
        picker: { query: null as string | null, people: [] as unknown[], isAllOffered: false },
        inbox: { rows: [] as MentionRow[], hasMore: false, isLoading: false, isRefreshing: false, isLoadingOlder: false, error: null, olderError: null, newIds: [] as number[], currentId: null as number | null },
        hasDot: false
    });

    return {
        state,
        search: jest.fn(),
        closeSearch: jest.fn(),
        warm: jest.fn(),
        openInbox: jest.fn(async () => undefined),
        refreshInbox: jest.fn(async () => undefined),
        loadOlder: jest.fn(async () => undefined),
        closeInbox: jest.fn(),
        jump: jest.fn(async (row: MentionRow) => {
            state.inbox.currentId = row.message.id;
            if (row.parent_id !== null) {
                await mockShellOptions?.mentionViews?.openThread(row.channel_id, row.parent_id, row.message.id);
                return;
            }

            await mockShellOptions?.mentionViews?.landInConversation(row.channel_id, row.message.id);
        }),
        setUnread: jest.fn(),
        applyPersonalEvent: jest.fn(),
        channelRead: jest.fn(),
        threadOpened: jest.fn(),
        stop: jest.fn()
    };
}

jest.mock("@Obsidian/PageState", () => ({
    useStore: () => ({ state: { currentPerson: { primaryAliasGuid: "page-owner" } } })
}));

jest.mock("@Obsidian/Utility/block", () => ({
    useConfigurationValues: () => mockConfig,
    useInvokeBlockAction: () => mockInvoke
}));

jest.mock("@Obsidian/Libs/supabase", () => ({ createClient: jest.fn() }));

jest.mock("../../../../src/Communication/Chat/ChatShell/shell.partial", () => ({
    ...jest.requireActual("../../../../src/Communication/Chat/ChatShell/shell.partial"),
    createChatShell: (options: ShellOptions) => {
        mockShellOptions = options;
        return fakeShell();
    }
}));

jest.mock("../../../../src/Communication/Chat/ChatShell/composables/usePageUpdate.partial", () => ({
    ...jest.requireActual("../../../../src/Communication/Chat/ChatShell/composables/usePageUpdate.partial"),
    usePageUpdate: (dependencies: PageUpdateDependencies) => {
        mockLeave = dependencies.leave;
    }
}));

/** The block's width as the test says it is, read by the ResizeObserver stand-in and by any size read. */
let blockWidth = 1200;

/** A ResizeObserver the test reports through, since jsdom computes no sizes. */
class FakeResizeObserver {
    static all: FakeResizeObserver[] = [];

    readonly watched = new Set<Element>();

    constructor(private readonly callback: ResizeObserverCallback) {
        FakeResizeObserver.all.push(this);
    }

    observe(element: Element): void {
        this.watched.add(element);
        sizeElement(element);
        // A browser reports a first size as soon as an element is observed.
        this.callback([entryFor(element)], this as unknown as ResizeObserver);
    }

    unobserve(element: Element): void {
        this.watched.delete(element);
    }

    disconnect(): void {
        this.watched.clear();
    }

    /** Sets the block's width and tells every observer of every element it watches. */
    static resize(width: number): void {
        blockWidth = width;
        for (const observer of FakeResizeObserver.all) {
            const entries = Array.from(observer.watched).map(element => entryFor(element));
            if (entries.length > 0) {
                observer.callback(entries, observer as unknown as ResizeObserver);
            }
        }
    }
}

/** Gives an element the test's width wherever a size might be read from it. */
function sizeElement(element: Element): void {
    for (const property of ["clientWidth", "offsetWidth", "scrollWidth"]) {
        Object.defineProperty(element, property, { configurable: true, get: () => blockWidth });
    }
    element.getBoundingClientRect = (): DOMRect => ({ x: 0, y: 0, top: 0, left: 0, right: blockWidth, bottom: 800, width: blockWidth, height: 800, toJSON: () => ({}) }) as DOMRect;
}

function entryFor(element: Element): ResizeObserverEntry {
    const rect = { x: 0, y: 0, top: 0, left: 0, right: blockWidth, bottom: 800, width: blockWidth, height: 800, toJSON: () => ({}) } as DOMRectReadOnly;
    const size = [{ inlineSize: blockWidth, blockSize: 800 }];
    return { target: element, contentRect: rect, borderBoxSize: size, contentBoxSize: size, devicePixelContentBoxSize: size } as unknown as ResizeObserverEntry;
}

// #endregion Stand-ins

// #region Helpers

let wrapper: VueWrapper | null = null;

/** Every block a test mounted, since one that opens the next page mounts a second. */
const mountedBlocks: VueWrapper[] = [];

/** The sender's latest failure, as the fake shell's sender answers it. */
const mockFailureNews = reactive<{ last: { localId: string, count: number, reason?: string | null, isRefused?: boolean } | null }>({ last: null });

/** The rules a component's styles give under reduced motion, selector and body, read from its source. */
function reducedMotionRules(relativePath: string): Array<{ selector: string, body: string }> {
    const source = readFileSync(join(__dirname, relativePath), "utf8");
    const style = source.slice(source.indexOf("<style"), source.indexOf("</style>")).replace(/\/\*[\s\S]*?\*\//g, "");
    const rules: Array<{ selector: string, body: string }> = [];
    for (const media of style.matchAll(/@media \(prefers-reduced-motion: reduce\)\s*\{/g)) {
        // the block runs to the brace that closes the one the query opened
        let depth = 1;
        let end = (media.index ?? 0) + media[0].length;
        for (; end < style.length && depth > 0; end++) {
            depth += style[end] === "{" ? 1 : style[end] === "}" ? -1 : 0;
        }
        const inner = style.slice((media.index ?? 0) + media[0].length, end - 1);
        rules.push(...Array.from(inner.matchAll(/([^{}]+)\{([^{}]*)\}/g)).map(m => ({ selector: m[1].trim(), body: m[2] })));
    }
    return rules;
}

async function settle(): Promise<void> {
    for (let i = 0; i < 4; i++) {
        await nextTick();
    }
    await Promise.resolve();
}

/**
 * Lets a dialog's fade finish and the frames after it run, as a browser would. Vue ends a leave
 * two animation frames after it starts, and jsdom runs frames on a timer of its own that a busy
 * runner delays past any fixed wait, so the frames themselves are waited for: two asked after
 * the leave's first run after its two, wherever it had got to.
 */
async function fadeOut(): Promise<void> {
    await settle();
    for (let i = 0; i < 2; i++) {
        await new Promise(resolve => requestAnimationFrame(resolve));
    }
    await settle();
}

/**
 * Opens Settings from her own menu, as a person does: her face's button focused and pressed, as a
 * press in a browser focuses it, then Settings in the menu it opens. Returns that button, which
 * focus comes back to once Settings closes.
 */
async function openSettings(w: VueWrapper): Promise<HTMLElement> {
    const me = w.get("[data-testid='sidebar-me']").element as HTMLElement;
    me.focus();
    me.click();
    await settle();
    document.querySelector<HTMLElement>("[role='menu'] [data-key='settings']")!.click();
    await settle();
    return me;
}

/**
 * Mounts the block. A test about what happens while a part fades out keeps Vue's real Transition,
 * which holds a leaving element on the page until the frames after its fade, as a browser does.
 */
async function mountBlock(width: number, isTransitionKept = false): Promise<VueWrapper> {
    blockWidth = width;
    const ChatShell = (await import("../../../../src/Communication/Chat/ChatShell/frame.partial.obs")).default;
    wrapper = mount(ChatShell, { attachTo: document.body, global: isTransitionKept ? { stubs: { transition: false } } : {} });
    mountedBlocks.push(wrapper);
    await settle();
    return wrapper;
}

function shellRoot(w: VueWrapper): HTMLElement {
    return w.get("[data-testid='chat-shell']").element as HTMLElement;
}

/** The test id of what has focus, so a cell that fails names it rather than printing the page. */
function focusedTestId(): string | null | undefined {
    return document.activeElement?.getAttribute("data-testid");
}

/** Whether a pane is taken out of view and out of reach, as a phone's off-screen pane must be. */
function isPaneHidden(w: VueWrapper, testId: string): boolean {
    const pane = w.get(`[data-testid='${testId}']`).element as HTMLElement;
    return pane.getAttribute("aria-hidden") === "true" || pane.hasAttribute("inert");
}

/** The rooms the mounted block's shell holds. */
function roomsOf(): { state: { facts: Record<string, ChannelFacts>, joins: Record<string, unknown>, directory: Record<string, unknown> } } & Record<string, jest.Mock> {
    return mockShell!.rooms as ReturnType<typeof roomsOf>;
}

/** The profile the mounted block's shell holds: the open card and its calls. */
function profileOf(): { state: { card: Record<string, unknown> | null } } & Record<string, jest.Mock> {
    return mockShell!.profile as ReturnType<typeof profileOf>;
}

/** A room's facts in the exact shape chat_get_channel answers. */
function roomFacts(overrides: Partial<ChannelFacts> & { channel_id: string }): ChannelFacts {
    return {
        name: null,
        icon_url: null,
        channel_type: "shared",
        is_member: true,
        can_post: true,
        can_post_code: null,
        can_post_reason: null,
        max_length: 5000,
        can_leave: true,
        description: null,
        group_type_name: null,
        campus_id: null,
        is_public: true,
        member_count: 0,
        leaders: [],
        // Someone in a room is shown at least one other person's face, which is what draws the
        // header's members button.
        faces: [{ person_alias_guid: "a0000009-0000-4000-8000-000000000000", nick_name: "Tom", last_name: "Hale", avatar_url: null }],
        people: [],
        ...overrides
    };
}

async function openRow(w: VueWrapper, channelId: string): Promise<void> {
    await w.get(`[data-testid='channel-row'][data-channel-id='${channelId}']`).trigger("click");
    await settle();
}

// #endregion Helpers

beforeAll(() => {
    window.ResizeObserver = FakeResizeObserver as unknown as typeof ResizeObserver;
    window.IntersectionObserver ??= class {
        observe(): void { /* jsdom computes no intersections. */ }
        unobserve(): void { /* As above. */ }
        disconnect(): void { /* As above. */ }
        takeRecords(): IntersectionObserverEntry[] {
            return [];
        }
    } as unknown as typeof IntersectionObserver;
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    // one left mounted would hear the next test's Back beside the block that test mounts
    mountedBlocks.splice(0).filter(block => document.contains(block.element)).forEach(block => block.unmount());
    mockStatus?.store.stop();
    mockStatus = null;
    mockShell = null;
    mockTermsText = null;
    mockShellOptions = null;
    mockStarting = false;
    mockOpenRefused = false;
    mockRefusedRooms.clear();
    mockPaneAtStart = null;
    // the next block starts on a page entry of its own, as a fresh page does
    window.history.replaceState(null, "");
    mockInvoke.mockReset();
    mockThreadPages = null;
    mockOlderAnswers.length = 0;
    mockTimelines.clear();
    mockStorage.clear();
    mockFailureNews.last = null;
    resetConfig();
    FakeResizeObserver.all = [];
    document.body.innerHTML = "";
});

describe("chat's error boundary", () => {
    const problem = new Error("test failure");
    const rock = jest.fn();

    async function mountInRock(): Promise<VueWrapper> {
        const block = (await import("../../../../src/Communication/Chat/chatShell.obs")).default;
        wrapper = mount(defineComponent({
            setup() {
                onErrorCaptured(error => {
                    rock(error);
                    return false;
                });
                return () => h(block);
            }
        }), { attachTo: document.body });
        await settle();
        return wrapper;
    }

    beforeEach(() => {
        rock.mockClear();
        jest.spyOn(console, "error").mockImplementation(() => undefined);
    });

    afterEach(() => { jest.restoreAllMocks(); });

    test("logs a child error with its stack and leaves the working conversation in place", async () => {
        const w = await mountInRock();
        await openRow(w, team.channel_id);
        const input = w.get("[data-testid='composer-input']").element;
        typeText(input, "Keep this draft");
        await settle();
        (mockShell!.mentions as { search: jest.Mock }).search.mockImplementationOnce(() => { throw problem; });
        w.getComponent(ComposerComponent).vm.$emit("mentionQuery", "kyle");
        await settle();
        expect(rock).not.toHaveBeenCalled();
        expect(console.error).toHaveBeenCalledWith(expect.any(String), problem);
        expect(w.get("[data-testid='composer-input']").element).toBe(input);
        expect(input.textContent).toContain("Keep this draft");
    });

    const warning = "Something in chat stopped working. Reload to fix it.";
    const waiting = "Some messages may not have sent. Check them after reloading.";

    test("one spoken notice stays until dismissed and a new error brings it back", async () => {
        const w = await mountInRock();
        await openRow(w, team.channel_id);
        async function fail(): Promise<void> {
            (mockShell!.mentions as { search: jest.Mock }).search.mockImplementationOnce(() => { throw problem; });
            w.getComponent(ComposerComponent).vm.$emit("mentionQuery", "kyle");
            await settle();
        }
        await fail();
        const notice = w.get(".chat-set-note");
        expect(notice.text()).toContain(warning);
        const spoken = w.get("[data-testid='announcer-assertive']");
        expect(spoken.text()).toBe(warning);
        expect(notice.text()).toContain("Reload");
        expect(notice.text()).not.toContain(waiting);
        (mockShell!.sender as { hasPending: boolean }).hasPending = true;
        await fail();
        expect(w.findAll(".chat-set-note").map(n => n.element)).toEqual([notice.element]);
        expect(notice.text()).toContain(waiting);
        await notice.get("[aria-label='Dismiss']").trigger("click");
        await settle();
        expect(w.find(".chat-set-note").exists()).toBe(false);
        await fail();
        expect(w.get(".chat-set-note").text()).toContain(warning);
        expect(spoken.text()).toContain(waiting);
        expect(rock).not.toHaveBeenCalled();
    });

    test("Reload flushes the latest edit before leaving the page", async () => {
        const w = await mountInRock();
        await openRow(w, team.channel_id);
        (mockShell!.mentions as { search: jest.Mock }).search.mockImplementationOnce(() => { throw problem; });
        w.getComponent(ComposerComponent).vm.$emit("mentionQuery", "kyle");
        await settle();
        typeText(w.get("[data-testid='composer-input']").element, "Keep my latest edit");
        await nextTick();
        const reload = jest.fn(() => Array.from(mockStorage.values()).join(""));
        const location = { ...window.location, reload };
        jest.spyOn(window, "location", "get").mockReturnValue(location);
        await w.get(".chat-set-note button").trigger("click");
        expect(reload).toHaveBeenCalledTimes(1);
        expect(reload.mock.results[0].value).toContain("Keep my latest edit");
    });

    test.each([
        ["extras", "Files, quotes, edits and notes you haven't sent will be lost. Messages you've written are kept."],
        ["all", "What you haven't sent will be lost."],
        ["a note", "Files, quotes, edits and notes you haven't sent will be lost. Messages you've written are kept."]
    ])("Reload asks first when it would lose %s, and Cancel keeps the page", async (loses, words) => {
        const w = await mountInRock();
        await openRow(w, team.channel_id);
        if (loses === "a note") {
            // As an open report's or forward's field counts itself.
            const { provides } = w.getComponent(ComposerComponent).vm.$ as unknown as { provides: Record<symbol, SessionContext> };
            provides[chatSessionKey as symbol].unkeptBoxes!.value++;
        }
        else {
            (mockShell!.reloadLoses as jest.Mock).mockReturnValue(loses);
        }
        (mockShell!.mentions as { search: jest.Mock }).search.mockImplementationOnce(() => { throw problem; });
        w.getComponent(ComposerComponent).vm.$emit("mentionQuery", "kyle");
        await settle();
        const reload = jest.fn();
        jest.spyOn(window, "location", "get").mockReturnValue({ ...window.location, reload });

        await w.get(".chat-set-note button").trigger("click");
        await settle();
        const dialog = w.get("[data-testid='dialog']");
        expect(dialog.text()).toContain(words);
        expect(reload).not.toHaveBeenCalled();
        await dialog.findAll("button").find(button => button.text() === "Cancel")!.trigger("click");
        await settle();
        expect(w.find("[data-testid='dialog']").exists()).toBe(false);
        expect(reload).not.toHaveBeenCalled();

        await w.get(".chat-set-note button").trigger("click");
        await settle();
        await w.get("[data-testid='dialog']").findAll("button").find(button => button.text() === "Reload")!.trigger("click");
        expect(reload).toHaveBeenCalledTimes(1);
    });

    test.each(["feed", "composer", "sidebar", "thread"] as const)("offers a reload above a broken %s", async part => {
        const w = await mountInRock();
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2 }));
        await settle();
        if (part === "thread") {
            await w.get("[data-testid='thread-summary']").trigger("click");
            await settle();
        }
        const component = { feed: MessageFeedComponent, composer: ComposerComponent, sidebar: ChannelSidebarComponent, thread: ThreadDrawerComponent }[part];
        const child = w.getComponent(component).vm.$;
        const render = jest.spyOn(child as typeof child & { render: () => unknown }, "render").mockImplementation(() => { throw problem; });
        child.update();
        await settle();
        render.mockRestore();
        expect(child.vnode.el?.nodeType).toBe(Node.COMMENT_NODE);
        expect(w.get("[data-testid='chat-shell'] .chat-set-note").text()).toContain(warning);
        expect(rock).not.toHaveBeenCalled();
        expect(console.error).toHaveBeenCalledWith(expect.any(String), problem);
    });

    // Dismissing draws the page again, and the broken part fails again as it is drawn.
    test.each(["feed", "composer"] as const)("a notice let go stays gone while the same %s goes on failing, and other trouble brings one back", async part => {
        const w = await mountInRock();
        await openRow(w, team.channel_id);
        const child = w.getComponent(part === "feed" ? MessageFeedComponent : ComposerComponent).vm.$;
        const render = jest.spyOn(child as typeof child & { render: () => unknown }, "render").mockImplementation(() => { throw new Error("no words to draw"); });
        child.update();
        await settle();
        await w.get(".chat-set-note [aria-label='Dismiss']").trigger("click");
        await settle();
        expect(w.find(".chat-set-note").exists()).toBe(false);

        const drawn = render.mock.calls.length;
        child.update();
        await settle();
        expect(render.mock.calls.length).toBeGreaterThan(drawn);
        expect(w.find(".chat-set-note").exists()).toBe(false);

        render.mockImplementation(() => { throw problem; });
        child.update();
        await settle();
        expect(w.get(".chat-set-note").text()).toContain(warning);
    });

    // The message box is the same one from room to room; the feed is a new one in each.
    test.each([
        ["feed", "in the same room"],
        ["feed", "in another room"],
        ["composer", "in the same room"],
        ["composer", "in another room"]
    ] as const)("a %s that drew again and then breaks the same way %s is told again", async (part, where) => {
        const w = await mountInRock();
        const breakPart = async (): Promise<() => Promise<void>> => {
            const child = w.getComponent(part === "feed" ? MessageFeedComponent : ComposerComponent).vm.$;
            const render = jest.spyOn(child as typeof child & { render: () => unknown }, "render").mockImplementation(() => { throw new Error("no words to draw"); });
            child.update();
            await settle();
            expect(child.vnode.el?.nodeType).toBe(Node.COMMENT_NODE);
            return async () => {
                render.mockRestore();
                child.update();
                await settle();
                expect(child.vnode.el?.nodeType).not.toBe(Node.COMMENT_NODE);
            };
        };
        await openRow(w, team.channel_id);
        const mend = await breakPart();
        await w.get(".chat-set-note [aria-label='Dismiss']").trigger("click");
        await settle();
        expect(w.find(".chat-set-note").exists()).toBe(false);
        await mend();
        if (where === "in another room") {
            await openRow(w, dmAnna.channel_id);
        }

        await breakPart();
        expect(w.get(".chat-set-note").text()).toContain(warning);
    });

    test.each(["frame-main", "frame-panel"])("a rejected send before its row leaves the draft in %s", async pane => {
        const w = await mountInRock();
        await openRow(w, team.channel_id);
        if (pane === "frame-panel") {
            timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2 }));
            await settle();
            await w.get("[data-testid='thread-summary']").trigger("click");
            await settle();
        }
        const box = w.get(`[data-testid='${pane}']`);
        const input = box.get("[data-testid='composer-input']").element;
        typeText(input, "Keep my words");
        await settle();
        const send = pane === "frame-panel" ? mockShell!.sendReply : mockShell!.send;
        (send as jest.Mock).mockRejectedValueOnce(problem);
        await box.get("[data-testid='composer-send']").trigger("click");
        await settle();
        expect(send).toHaveBeenCalled();
        expect(input.textContent).toContain("Keep my words");
        expect(w.text()).toContain(warning);
        expect(rock).not.toHaveBeenCalled();
    });

    test("offers reload when chat's frame itself can no longer draw", async () => {
        const w = await mountInRock();
        await openRow(w, team.channel_id);
        typeText(w.get("[data-testid='composer-input']").element, "Save before reload");
        await settle();
        (mockShell!.sender as { hasPending: boolean }).hasPending = true;
        (mockShell!.reloadLoses as jest.Mock).mockReturnValue("extras");
        mockShell!.isReadHeld = () => { throw problem; };
        (mockShell!.state as { banner: string }).banner = "Changed";
        await settle();
        expect(rock).not.toHaveBeenCalled();
        expect(console.error).toHaveBeenCalledWith(expect.any(String), problem);
        expect(w.find("[data-testid='chat-frame']").exists()).toBe(false);
        expect(w.text()).toContain("Couldn't load chat");
        expect(w.text()).toContain(waiting);
        expect(w.text()).toContain("Files, quotes, edits and notes you hadn't sent need adding again.");
        expect(w.get(".chat-shell").attributes("aria-label")).toContain(waiting);
        expect(Array.from(mockStorage.values()).join("")).toContain("Save before reload");
        expect(document.activeElement).toBe(w.get(".chat-shell").element);
        expect(w.get("button").text()).toBe("Reload");
        expect(mockShell!.stop).toHaveBeenCalled();
    });
});

test("switches from members through a direct room with no other people and back to typing a mention", async () => {
    const w = await mountBlock(1200, true);
    const alone = { ...dmAnna, dm_people: [], dm_other_count: 0, title: "" };
    (mockShell!.channels as { rows: SidebarRow[] }).rows.splice(1, 1, alone);
    timelineOf(alone.channel_id).messages.push(storedMessage(71, { pieces: [] }));
    roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, member_count: 120 });
    await openRow(w, team.channel_id);
    await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
    await settle();
    await openRow(w, alone.channel_id);
    expect(w.get("[data-testid='frame-main']").text()).toContain("message 71");
    await openRow(w, team.channel_id);
    const input = w.get("[data-testid='composer-input']").element;
    typeText(input, "@kyle");
    await settle();
    typeText(input, "henn");
    await settle();
    expect(input.textContent).toContain("@kylehenn");
    await openRow(w, alone.channel_id);
    await fadeOut();
    expect(w.get("[data-testid='frame-main']").text()).toContain("message 71");
});

describe("the frame on a wide block", () => {
    test("the chosen time changes day at midnight and when the page returns", async () => {
        jest.useFakeTimers({ now: new Date(2027, 0, 2, 23, 59, 59), doNotFake: ["setImmediate", "requestAnimationFrame"] });
        try {
            const w = await mountBlock(1200);
            await openRow(w, team.channel_id);
            const queue = mockShell!.scheduled as ReturnType<typeof createScheduled>;
            await queue.refresh();
            queue.choose(team.channel_id, "2027-01-03T09:00");
            await nextTick();
            const label = (): string => w.get("[data-testid='composer-later-words']").text();
            expect(label()).toContain("tomorrow");
            const hour = jest.spyOn(Date.prototype, "getHours").mockReturnValue(6);
            try {
                document.dispatchEvent(new Event("visibilitychange"));
                await nextTick();
                expect(label()).toContain("6:00 AM");
            }
            finally {
                hour.mockRestore();
            }
            await jest.advanceTimersByTimeAsync(1100);
            expect(label()).toContain("today");
            jest.setSystemTime(new Date(2027, 0, 4));
            document.dispatchEvent(new Event("visibilitychange"));
            await nextTick();
            expect(label()).toContain("yesterday");
            queue.stop();
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("the chosen time belongs to this conversation, and no livestream or locked room offers a clock", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const queue = mockShell!.scheduled as ReturnType<typeof createScheduled>;
        queue.choose(team.channel_id, "2027-01-03T09:00");
        await nextTick();
        expect(w.find("[data-testid='composer-later']").exists()).toBe(true);
        await openRow(w, dmAnna.channel_id);
        expect(w.find("[data-testid='composer-later']").exists()).toBe(false);
        expect(w.find("[data-testid='later-clock']").exists()).toBe(true);
        await openRow(w, team.channel_id);
        expect(w.find("[data-testid='composer-later']").exists()).toBe(true);
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(0, 1, { ...team, channel_type: "livestream" });
        await nextTick();
        expect(w.find("[data-testid='later-clock']").exists()).toBe(false);
        rows.splice(0, 1, { ...team, can_post: false });
        await nextTick();
        expect(w.find("[data-testid='later-clock']").exists()).toBe(false);
    });

    test("draws the sidebar, the conversation and an empty panel column side by side", async () => {
        const w = await mountBlock(1200);

        expect(shellRoot(w).getAttribute("data-phone")).toBe("false");
        const frame = w.get("[data-testid='chat-frame']");
        expect(frame.find("[data-testid='frame-sidebar']").exists()).toBe(true);
        expect(frame.find("[data-testid='frame-main']").exists()).toBe(true);
        expect(frame.find("[data-testid='frame-panel']").exists()).toBe(true);
        expect(isPaneHidden(w, "frame-sidebar")).toBe(false);
        expect(isPaneHidden(w, "frame-main")).toBe(false);
    });

    test("keeps both panes and draws no Back once a conversation is open", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        expect(isPaneHidden(w, "frame-sidebar")).toBe(false);
        expect(isPaneHidden(w, "frame-main")).toBe(false);
        expect(w.find("[data-testid='header-back']").exists()).toBe(false);
    });

    test("titles a two-person conversation by the other person's full name, as the sidebar does", async () => {
        const w = await mountBlock(1200);
        await openRow(w, dmAnna.channel_id);

        expect(w.get("[data-testid='header-title']").text()).toBe("Anna Kim");
    });
});

describe("a conversation switch", () => {
    /** Whether the open conversation's feed plays the switch's entrance. */
    function isFeedEntering(w: VueWrapper): boolean {
        return w.get("[data-testid='message-feed']").classes().includes("is-entering");
    }

    test("the first conversation opened is simply there, and the next one enters in its place", async () => {
        const w = await mountBlock(1200);

        await openRow(w, team.channel_id);
        expect(isFeedEntering(w)).toBe(false);

        await openRow(w, dmAnna.channel_id);
        expect(isFeedEntering(w)).toBe(true);
    });

    // The row is the one owner of how far the person read: a sidebar read after a reconnect
    // restates it with a read made on another device while this page was offline, which no live
    // event told the held page. Opened, the held page's old first unread draws no New line.
    test("a conversation whose row says it was read past its held first unread opens with no New line", async () => {
        const held = timelineOf(team.channel_id) as { messages: TimelineMessage[], readCursor: number | null, unreadCount: number, firstUnreadId: number | null };
        held.messages.push(storedMessage(1), storedMessage(2), storedMessage(3));
        Object.assign(held, { readCursor: 1, unreadCount: 2, firstUnreadId: 2 });
        const w = await mountBlock(1200);
        const channels = mockShell!.channels as { rows: SidebarRow[] };
        channels.rows = channels.rows.map(row => row.channel_id === team.channel_id ? { ...row, read_cursor: 3 } : row);

        await openRow(w, team.channel_id);

        expect(w.find("[data-testid='message-row']").exists()).toBe(true);
        expect(w.find("[data-testid='unread-divider']").exists()).toBe(false);
    });
});

describe("drafts", () => {
    // What the person typed and has not sent belongs to the conversation, or the thread, it was
    // typed in: another conversation's box never shows it, and coming back finds it as it was
    // left, after a reload too.

    /** Types into a box as a browser does, the text and then input. */
    async function typeInto(w: VueWrapper, pane: string, text: string): Promise<void> {
        typeOver(w.get(`[data-testid='${pane}'] [data-testid='composer-input']`).element, text);
        await settle();
    }

    function boxText(w: VueWrapper, pane: string): string {
        return w.get(`[data-testid='${pane}'] [data-testid='composer-input']`).element.textContent ?? "";
    }

    async function openThread(w: VueWrapper, index = 0): Promise<void> {
        await w.findAll("[data-testid='frame-main'] [data-testid='thread-summary']")[index].trigger("click");
        await settle();
    }

    test.each(["frame-main", "frame-panel"])("leaving %s before typing pauses saves before the next tab takes over", async pane => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        if (pane === "frame-panel") {
            timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2 }));
            await settle();
            await openThread(w);
        }
        const input = w.get(`[data-testid='${pane}'] [data-testid='composer-input']`).element as HTMLElement;
        input.focus();
        await typeInto(w, pane, "plan");
        input.dispatchEvent(new FocusEvent("focusout", { bubbles: true }));

        const place = pane === "frame-panel" ? `${team.channel_id}/40` : team.channel_id;
        const key = Array.from(mockStorage.keys()).find(k => k.endsWith(place))!;
        expect(JSON.parse(mockStorage.get(key) ?? "null")?.text).toBe("plan");
        const next = JSON.stringify({ text: "plan for Saturday", mentions: [], at: Date.now() });
        mockStorage.set(key, next);
        window.dispatchEvent(new StorageEvent("storage", { key, newValue: next }));
        (mockShell!.drafts as ReturnType<typeof createDrafts>).flush();
        await settle();
        expect(boxText(w, pane)).toBe("plan for Saturday");
        expect(mockStorage.get(key)).toBe(next);
    });

    test("a focused box with no unsaved typing follows a send in another tab, even after reopening", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await typeInto(w, "frame-main", "one copy");
        (mockShell!.drafts as ReturnType<typeof createDrafts>).flush();
        const key = Array.from(mockStorage.keys()).find(k => k.endsWith(team.channel_id))!;
        const input = w.get("[data-testid='frame-main'] [data-testid='composer-input']").element as HTMLElement;
        input.focus();
        await settle();
        expect(document.activeElement).toBe(input);
        mockStorage.delete(key);
        window.dispatchEvent(new StorageEvent("storage", { key, newValue: null }));
        await settle();
        expect(boxText(w, "frame-main")).toBe("");
        await openRow(w, dmAnna.channel_id);
        await openRow(w, team.channel_id);
        expect(boxText(w, "frame-main")).toBe("");
    });

    test("stays with its conversation: the next conversation's box is its own, and coming back finds the text", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await typeInto(w, "frame-main", "half a thought");

        await openRow(w, dmAnna.channel_id);
        expect(boxText(w, "frame-main")).toBe("");

        await typeInto(w, "frame-main", "for Anna");
        await openRow(w, team.channel_id);
        expect(boxText(w, "frame-main")).toBe("half a thought");

        await openRow(w, dmAnna.channel_id);
        expect(boxText(w, "frame-main")).toBe("for Anna");
    });

    test("a thread's reply is its own draft, apart from its conversation's and other threads', and is there when the thread opens again", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const root = { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>;
        timelineOf(team.channel_id).messages.push(storedMessage(40, root), storedMessage(50, root));
        await settle();
        await typeInto(w, "frame-main", "to the channel");
        await openThread(w, 0);

        expect(boxText(w, "frame-panel")).toBe("");
        await typeInto(w, "frame-panel", "to the thread");
        expect(boxText(w, "frame-main")).toBe("to the channel");

        await openThread(w, 1);
        expect(boxText(w, "frame-panel")).toBe("");

        await openThread(w, 0);
        expect(boxText(w, "frame-panel")).toBe("to the thread");
    });

    test("comes back after a reload, in the box on its first frame", async () => {
        let w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await typeInto(w, "frame-main", "before the reload");
        w.unmount();
        wrapper = null;
        document.body.innerHTML = "";

        w = await mountBlock(1200);
        (mockShell!.state as { activeChannelId: string | null }).activeChannelId = team.channel_id;
        await nextTick();

        expect(boxText(w, "frame-main")).toBe("before the reload");
    });

    // The platform takes no reply to a deleted message, so its thread offers no box to write one in.
    describe("a thread whose first message was deleted", () => {
        const closed = "The first message was deleted, so this thread takes no more replies.";
        const panelOf = (w: VueWrapper) => w.get("[data-testid='frame-panel']");

        async function openWithRoot(root: Partial<TimelineMessage> = {}): Promise<VueWrapper> {
            const w = await mountBlock(1200, true);
            await openRow(w, team.channel_id);
            timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [], ...root } as Partial<TimelineMessage>));
            await settle();
            await openThread(w);
            return w;
        }

        async function deleteRoot(): Promise<void> {
            const { thread } = (mockShell!.threads as unknown as { state: { thread: { root: TimelineMessage } } }).state;
            thread.root = { ...thread.root, deleted_at: new Date().toISOString(), body: null } as TimelineMessage;
            await settle();
        }

        test("says so in place of the reply box, and leaves the conversation's box open", async () => {
            const w = await openWithRoot({ deleted_at: new Date().toISOString(), body: null } as Partial<TimelineMessage>);

            expect(panelOf(w).get("[data-testid='composer-locked']").text()).toBe(closed);
            expect(panelOf(w).find("[data-testid='composer-input']").exists()).toBe(false);
            expect(panelOf(w).find("[data-testid='composer-also']").exists()).toBe(false);
            expect(panelOf(w).find("[data-testid='composer-draft']").exists()).toBe(false);
            expect(w.find("[data-testid='frame-main'] [data-testid='composer-input']").exists()).toBe(true);
        });

        test("deleted while a reply is being typed, keeps the words over the line, to read and copy, and the keyboard by it", async () => {
            const w = await openWithRoot();
            (panelOf(w).get("[data-testid='composer-input']").element as HTMLElement).focus();
            await typeInto(w, "frame-panel", "I can bring two tables");

            await deleteRoot();

            expect(panelOf(w).get("[data-testid='composer-draft']").text()).toContain("I can bring two tables");
            expect(panelOf(w).get("[data-testid='composer-draft'] button").text()).toBe("Copy");
            expect(document.activeElement).toBe(panelOf(w).get("[data-testid='composer-locked']").element);
            const key = Array.from(mockStorage.keys()).find(k => k.endsWith(`${team.channel_id}/40`))!;
            expect(JSON.parse(mockStorage.get(key) ?? "null")?.text).toBe("I can bring two tables");
        });

        test.each([["as the AI wrote it", "Setup starts at 8."], ["as the person changed it", "Setup starts at 7, by the side door."]])("keeps a reply the person's AI prepared in its box, %s, with why it can't be sent", async (_, text) => {
            const w = await openWithRoot();
            const { state } = (mockShell!.ai as ReturnType<typeof fakeAi>).message;
            Object.assign(state, { opened: preparedMessage({ channelId: team.channel_id, rootId: 40 }), text, isHeld: false });
            await settle();

            await deleteRoot();

            expect(panelOf(w).get("[data-testid='your-ai-strip']").text()).toContain(`This message can't be sent${closed}`);
            expect(panelOf(w).get("[data-testid='your-ai-discard']").text()).toBe("Close");
            expect(boxText(w, "frame-panel")).toBe(text);
            expect(panelOf(w).find("[data-testid='composer-locked']").exists()).toBe(false);
        });

        test("a reply there offers no Quote, which would have no box to go to, and may still be edited", async () => {
            const w = await openWithRoot();
            const { thread } = (mockShell!.threads as unknown as { state: { thread: { replies: TimelineMessage[] } } }).state;
            thread.replies = [storedMessage(41, { parent_id: 40, person_alias_guid: (mockConfig.session as { personAliasGuid: string }).personAliasGuid })];
            await settle();
            const tools = async (): Promise<(string | null)[]> => {
                await panelOf(w).get("[data-hot-id='41']").trigger("pointerover");
                await new Promise(resolve => setTimeout(resolve, 170));
                await settle();
                return Array.from(document.querySelectorAll("[data-testid='action-bar'] button")).map(tool => tool.getAttribute("aria-label"));
            };
            expect(await tools()).toContain("Quote");

            await deleteRoot();

            expect(await tools()).toContain("More actions");
            expect(await tools()).not.toContain("Quote");
            document.querySelector<HTMLElement>("[data-testid='action-bar'] button[aria-label='More actions']")?.click();
            await settle();
            expect(Array.from(document.querySelectorAll("[role='menuitem']")).map(item => item.textContent?.trim()).some(words => words?.startsWith("Edit message"))).toBe(true);
        });

        test("deleted while the person writes to the conversation, leaves the keyboard there", async () => {
            const w = await openWithRoot();
            const box = w.get("[data-testid='frame-main'] [data-testid='composer-input']").element as HTMLElement;
            box.focus();

            await deleteRoot();

            expect(panelOf(w).get("[data-testid='composer-locked']").text()).toBe(closed);
            expect(document.activeElement).toBe(box);
        });
    });

    test("a focused thread keeps unsaved typing, then follows the saved draft even after blur", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2 }));
        await settle();
        await openThread(w);
        const input = w.get("[data-testid='frame-panel'] [data-testid='composer-input']").element as HTMLElement;
        input.focus();
        await typeInto(w, "frame-panel", "reply");
        const drafts = mockShell!.drafts as ReturnType<typeof createDrafts>;
        const key = `rock-chat:draft:t0000001-0000-4000-8000-000000000000:${(mockConfig.session as { personAliasGuid: string }).personAliasGuid.toLowerCase()}:${team.channel_id}/40`;
        const newValue = JSON.stringify({ text: "another tab", mentions: [], at: Date.now() });
        window.dispatchEvent(new StorageEvent("storage", { key, newValue }));
        await settle();
        expect(boxText(w, "frame-panel")).toBe("reply");
        drafts.flush();
        window.dispatchEvent(new StorageEvent("storage", { key, newValue }));
        await settle();
        expect(boxText(w, "frame-panel")).toBe("another tab");
        input.blur();
        window.dispatchEvent(new StorageEvent("storage", { key }));
        await settle();
        expect(boxText(w, "frame-panel")).toBe("");
        expect(boxText(w, "frame-main")).toBe("");
    });
});

describe("the switch to phone panes", () => {
    // A tablet gets two columns once the sidebar and the conversation's least width fit side by
    // side, read from the sheet as the panel's fold is: 296px and 364px, so from 660px.
    test("follows the block's own width below the sidebar and the conversation's least width, not the window's", async () => {
        const w = await mountBlock(1200);
        expect(shellRoot(w).getAttribute("data-phone")).toBe("false");

        FakeResizeObserver.resize(659);
        await settle();
        expect(shellRoot(w).getAttribute("data-phone")).toBe("true");

        FakeResizeObserver.resize(660);
        await settle();
        expect(shellRoot(w).getAttribute("data-phone")).toBe("false");

        // a 768px tablet held upright draws the sidebar beside the conversation
        FakeResizeObserver.resize(768);
        await settle();
        expect(shellRoot(w).getAttribute("data-phone")).toBe("false");
    });

    test("starts in phone panes when the block is narrow from the first size", async () => {
        const w = await mountBlock(390);

        expect(shellRoot(w).getAttribute("data-phone")).toBe("true");
    });
});

describe("the compact header on a tablet", () => {
    // A 768px tablet held upright is two columns, not a phone, yet too narrow for the header's
    // full row; the shell hands the frame's compact width to the header, not the phone's.
    test("folds Search into More while the block is not a phone", async () => {
        const w = await mountBlock(768);
        await openRow(w, team.channel_id);

        expect(shellRoot(w).getAttribute("data-phone")).toBe("false");
        expect(w.find("[data-testid='frame-main'] [data-testid='header-more']").exists()).toBe(true);
        expect(w.find("[data-testid='frame-main'] [data-testid='header-search']").exists()).toBe(false);
    });
});

describe("the phone panes", () => {
    // The panes stand on solid ground and none fades, so none is seen through another as they slide.
    // Reduced motion takes the shared distance to nothing, and the pane in front is simply there.
    test("a waiting pane moves by the shared sheet distance and never fades", () => {
        const block = join(shellFolder, "frame.partial.obs");
        const waiting = [
            /\[data-phone="true"\] \.chat-frame\[data-pane="list"\] \.chat-frame-main$/,
            /\[data-phone="true"\] \.chat-frame\[data-pane="conversation"\] \.chat-frame-side$/,
            /\[data-phone="true"\] \.chat-frame-panel$/
        ];

        for (const selector of waiting) {
            const rules = styleRules(block, selector).join(";");
            expect(rules).not.toMatch(/opacity/);
            expect(rules).toMatch(/transform:\s*translateX\([^;]*var\(--chat-rise-sheet\)/);
            expect(rules).not.toMatch(/translateX\(-?\d+%\)/);
        }
    });

    test("show the list alone until a conversation is opened", async () => {
        const w = await mountBlock(390);

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("list");
        expect(isPaneHidden(w, "frame-sidebar")).toBe(false);
        expect(isPaneHidden(w, "frame-main")).toBe(true);
    });

    test("show the conversation alone once opened, without focusing the composer", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(isPaneHidden(w, "frame-sidebar")).toBe(true);
        expect(isPaneHidden(w, "frame-main")).toBe(false);
        expect(document.activeElement?.getAttribute("data-testid")).not.toBe("composer-input");
    });

    test("return to the list from the header's Back", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);

        await w.get("[data-testid='header-back']").trigger("click");
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("list");
        expect(isPaneHidden(w, "frame-sidebar")).toBe(false);
        expect(isPaneHidden(w, "frame-main")).toBe(true);
    });

    test("keep the open conversation when the block widens again, with both panes shown", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);

        FakeResizeObserver.resize(1200);
        await settle();

        expect(isPaneHidden(w, "frame-sidebar")).toBe(false);
        expect(isPaneHidden(w, "frame-main")).toBe(false);
        expect(w.get(`[data-testid='channel-row'][data-channel-id='${team.channel_id}']`).attributes("aria-current")).toBeTruthy();
    });
});

describe("focus when choosing a conversation", () => {
    test("goes to the conversation's title when a row opens it, never to its composer", async () => {
        const w = await mountBlock(390);
        (w.get(`[data-testid='channel-row'][data-channel-id='${team.channel_id}']`).element as HTMLElement).focus();

        await openRow(w, team.channel_id);

        expect(document.activeElement).toBe(w.get("[data-testid='header-details']").element);
    });

    test("returns on Back to the row of the conversation just left", async () => {
        const w = await mountBlock(390);
        await openRow(w, dmAnna.channel_id);

        await w.get("[data-testid='header-back']").trigger("click");
        await settle();

        expect(document.activeElement).toBe(w.get(`[data-testid='channel-row'][data-channel-id='${dmAnna.channel_id}']`).element);
    });

    test("returns on Back from New message, which has no row, to the New message button", async () => {
        const w = await mountBlock(390);
        const button = w.get("[data-testid='new-message']");
        (button.element as HTMLElement).focus();
        await button.trigger("click");
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");

        const back = w.get("[data-testid='nd-back']");
        (back.element as HTMLElement).focus();
        await back.trigger("click");
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("list");
        expect(document.activeElement).toBe(w.get("[data-testid='new-message']").element);
    });

    test("a wide block keeps focus on the row until it opens, then gives it to the box while history loads", async () => {
        const w = await mountBlock(1200);
        const row = w.get(`[data-testid='channel-row'][data-channel-id='${team.channel_id}']`).element as HTMLElement;
        row.focus();
        Object.assign(timelineOf(team.channel_id), { isLoaded: false });
        await settle();
        expect(document.activeElement).toBe(row);

        await openRow(w, team.channel_id);
        expect(document.activeElement).toBe(w.get("[data-testid='composer-input']").element);

        const search = w.get("[data-testid='sidebar-search']").element as HTMLElement;
        search.focus();
        Object.assign(timelineOf(team.channel_id), { isLoaded: true });
        await settle();
        expect(document.activeElement).toBe(search);
    });

    test("a locked conversation gives the keyboard the reason instead of a box", async () => {
        const w = await mountBlock(1200);
        (mockShell!.state as { isComposerOpen: boolean }).isComposerOpen = false;
        await openRow(w, team.channel_id);
        expect(document.activeElement).toBe(w.get("[data-testid='composer-locked']").element);
    });

    test("a touch screen wide enough for the sidebar still opens without a keyboard", async () => {
        window.matchMedia = ((query: string) => ({ matches: query.includes("hover: none"), media: query, addEventListener: () => undefined, removeEventListener: () => undefined })) as unknown as typeof window.matchMedia;
        try {
            const w = await mountBlock(1200);
            await openRow(w, team.channel_id);
            expect(document.activeElement).toBe(w.get("[data-testid='header-details']").element);
        }
        finally {
            delete (window as { matchMedia?: unknown }).matchMedia;
        }
    });
});

describe("returning to a conversation with a standing New line", () => {
    async function openUnread(width: number): Promise<VueWrapper> {
        const w = await mountBlock(width);
        const state = timelineOf(team.channel_id);
        state.messages.push(...Array.from({ length: 60 }, (_, i) => storedMessage(i + 1)));
        Object.assign(state, { readCursor: 30, firstUnreadId: 31, unreadCount: 30 });
        const channels = mockShell!.channels as { rows: SidebarRow[] };
        channels.rows = channels.rows.map(row => row.channel_id === team.channel_id ? { ...row, read_cursor: 30 } : row);
        await openRow(w, team.channel_id);
        channels.rows.find(row => row.channel_id === team.channel_id)!.read_cursor = 60;
        await settle();
        return w;
    }

    function expectLine(w: VueWrapper, first: number, count: number): void {
        const main = w.get("[data-testid='frame-main']");
        const line = main.get("[data-testid='unread-divider']").element;
        const next = main.findAll("[data-message-id]").find(m => line.compareDocumentPosition(m.element) & Node.DOCUMENT_POSITION_FOLLOWING);
        expect(next?.attributes("data-message-id")).toBe(String(first));
        expect(main.get(".chat-strip-jump b").text()).toBe(count === 1 ? "1 new message" : `${count} new messages`);
    }

    test("clicking the open row on a wide block keeps the feed, reading place and line", async () => {
        const w = await openUnread(1400);
        const feed = w.get(".chat-feed").element;
        feed.scrollTop = 77;
        await openRow(w, team.channel_id);
        expect(w.get(".chat-feed").element === feed).toBe(true);
        expect(feed.scrollTop).toBe(77);
        expectLine(w, 31, 30);
    });

    test("a find in the open conversation reaches the message without losing New", async () => {
        const w = await openUnread(1400);
        await mockShellOptions!.mentionViews!.landInConversation(team.channel_id, 45);
        await settle();
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(45);
        expectLine(w, 31, 30);
    });

    test("a find awaiting older history leaves the current messages and New on screen", async () => {
        const w = await openUnread(1400);
        const { openWindow } = mockShell!.timelines as { openWindow: jest.Mock };
        let answer!: (result: string) => void;
        openWindow.mockReturnValueOnce(new Promise<string>(resolve => answer = resolve));
        const landing = mockShellOptions!.mentionViews!.landInConversation(team.channel_id, 1000);
        await settle();
        expect(openWindow).toHaveBeenCalled();
        expect(w.get("[data-testid='frame-main']").findAll("[data-message-id]")).toHaveLength(60);
        expectLine(w, 31, 30);
        answer("stop");
        await landing;
        await settle();
        expectLine(w, 31, 30);
    });

    test.each([0, 1, 5])("choosing the room from the phone list after a find opens at the newest with %i arrivals", async count => {
        const w = await openUnread(390);
        await mockShellOptions!.mentionViews!.landInConversation(team.channel_id, 10);
        await settle();
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(10);
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        timelineOf(team.channel_id).messages.push(...Array.from({ length: count }, (_, i) => storedMessage(61 + i)));
        await settle();
        await openRow(w, team.channel_id);
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBeNull();
        expect(w.find(".is-flashing").exists()).toBe(false);
        expect(document.activeElement?.closest("[data-message-id='10']")).toBeNull();
        if (count) {
            expectLine(w, 61, count);
        }
        else {
            expect(w.find("[data-testid='unread-divider']").exists()).toBe(false);
        }
    });
});

// On a phone the panes are a stack of screens, each one history entry deep, so the system Back,
// an edge swipe and the on-screen arrows all go one screen back, to the screen under, drawn as it
// was left.
describe("the phone's Back, one screen at a time", () => {
    /** How deep the phone's history is, as the back stack marks each entry. */
    function depthNow(): number {
        return (window.history.state as { rockChat?: { depth: number } } | null)?.rockChat?.depth ?? 0;
    }

    /** Lets the browser's history move land: jsdom traverses on a task of its own. */
    async function historyMoved(): Promise<void> {
        await new Promise(resolve => setTimeout(resolve, 20));
        await settle();
        await new Promise(resolve => setTimeout(resolve, 20));
        await settle();
    }

    /** The system Back, as a phone's gesture or button gives it. */
    async function systemBack(): Promise<void> {
        window.history.back();
        await historyMoved();
    }

    function paneOf(w: VueWrapper): string | undefined {
        return w.get("[data-testid='chat-frame']").attributes("data-pane");
    }

    async function openActivity(w: VueWrapper, rows: MentionRow[]): Promise<void> {
        (mockShell!.mentions as { state: { inbox: { rows: MentionRow[] } } }).state.inbox.rows = rows;
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
    }

    async function openThreadsPanel(w: VueWrapper): Promise<void> {
        await w.get("[data-testid='header-more'] button").trigger("click");
        await settle();
        Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).find(i => i.textContent?.trim() === "Threads in Worship Team")!.click();
        await historyMoved();
    }

    function channelMention(channelId: string, id: number): MentionRow {
        return { channel_id: channelId, parent_id: null, message: storedMessage(id) };
    }

    test("a conversation is one entry, and the system Back shows the list with focus on its row", async () => {
        const w = await mountBlock(390);
        await openRow(w, dmAnna.channel_id);
        await historyMoved();
        expect(depthNow()).toBe(1);

        await systemBack();

        expect(paneOf(w)).toBe("list");
        expect(depthNow()).toBe(0);
        expect(document.activeElement).toBe(w.get(`[data-testid='channel-row'][data-channel-id='${dmAnna.channel_id}']`).element);
    });

    test("a panel over the conversation is one more entry, and Back shows the conversation", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        await openThreadsPanel(w);
        expect(paneOf(w)).toBe("panel");
        expect(depthNow()).toBe(2);

        await systemBack();

        expect(paneOf(w)).toBe("conversation");
        expect(depthNow()).toBe(1);
        expect(isPaneHidden(w, "frame-main")).toBe(false);
    });

    test("a conversation opened from Activity goes over it, and Back shows Activity as it was, focus on its current row", async () => {
        const w = await mountBlock(390);
        timelineOf(dmAnna.channel_id).messages.push(storedMessage(30));
        await openActivity(w, [channelMention(dmAnna.channel_id, 30)]);
        await historyMoved();
        expect(paneOf(w)).toBe("panel");
        expect(depthNow()).toBe(1);

        await w.get("[data-testid='mention-row-open']").trigger("click");
        await historyMoved();
        expect(paneOf(w)).toBe("conversation");
        expect(depthNow()).toBe(2);
        // Activity stays as it was under the conversation, out of reach
        expect((mockShell!.mentions as { closeInbox: jest.Mock }).closeInbox).not.toHaveBeenCalled();
        expect(w.get("[data-testid='chat-frame']").attributes("data-under")).toBe("panel");

        await systemBack();

        expect(paneOf(w)).toBe("panel");
        expect(depthNow()).toBe(1);
        expect(isPaneHidden(w, "frame-panel")).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='mention-row-open']").element);

        await systemBack();

        expect(paneOf(w)).toBe("list");
        expect(depthNow()).toBe(0);
    });

    test("choosing the same room from the phone list starts New before the 30 arrivals even after the visible rows save", async () => {
        const w = await mountBlock(390);
        const channels = mockShell!.channels as { rows: SidebarRow[] };
        const state = timelineOf(team.channel_id);
        state.messages.push(storedMessage(29), storedMessage(30));
        Object.assign(state, { readCursor: 29, firstUnreadId: 30, unreadCount: 1 });
        channels.rows = channels.rows.map(row => row.channel_id === team.channel_id ? { ...row, read_cursor: 29 } : row);
        await openRow(w, team.channel_id);
        const row = channels.rows.find(r => r.channel_id === team.channel_id)!;
        row.read_cursor = 30;
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        state.messages.push(...Array.from({ length: 30 }, (_, i) => storedMessage(31 + i)));
        await settle();
        await openRow(w, team.channel_id);
        row.read_cursor = 60;
        await settle();

        const feed = w.get("[data-testid='frame-main']");
        const line = feed.get("[data-testid='unread-divider']").element;
        const next = feed.findAll("[data-message-id]").find(m => line.compareDocumentPosition(m.element) & Node.DOCUMENT_POSITION_FOLLOWING);
        expect(next?.attributes("data-message-id")).toBe("31");
        expect(feed.get(".chat-strip-jump").text()).toContain("30 new messages");
    });

    test.each([
        [false, false, false],
        [true, false, true],
        [false, true, true]
    ])("opening after a reply under the reader’s name respects a saved mark (%s) and a post by Rock (%s)", async (marked, posted, hasLine) => {
        const w = await mountBlock(390);
        const channels = mockShell!.channels as { rows: SidebarRow[] };
        const state = timelineOf(team.channel_id);
        state.messages.push(storedMessage(31), storedMessage(32, { is_own: true }));
        Object.assign(state, { readCursor: 30, firstUnreadId: 31, unreadCount: 1 });
        channels.rows = channels.rows.map(row => row.channel_id === team.channel_id
            ? { ...row, read_cursor: 30, last_message_id: 32, last_message_is_own: true, last_message_posted_by_rock: posted, is_marked_unread: marked }
            : row);

        await openRow(w, team.channel_id);
        expect(w.find("[data-testid='unread-divider']").exists()).toBe(hasLine);
    });

    // Back leaves the room open under the list, its visit going on; tapping it again is the person
    // coming back to it, which the shell hears so a Mark unread's hold ends and reading saves again.
    test("tapping the conversation open behind the list is a come-back to it; opening a room is not", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        expect(mockShell!.cameBack).not.toHaveBeenCalled();
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();

        await openRow(w, team.channel_id);

        expect(mockShell!.cameBack).toHaveBeenCalledWith(team.channel_id);
        expect(paneOf(w)).toBe("conversation");
    });

    // The feed tells its rows on screen seen again as the hold ends, so it is handed the hold.
    test("the conversation's feed is told whether its visit is held", async () => {
        const w = await mountBlock(390);
        // asked as the room's feed is drawn, which the open below does first
        mockShell!.isReadHeld = (channelId: string | null) => channelId === team.channel_id;
        await openRow(w, team.channel_id);

        expect(w.findComponent(MessageFeedComponent).props("isReadHeld")).toBe(true);
    });

    // A conversation covered while it stays open is not in front of the person: its feed tells
    // nothing seen, and the sidebar draws its row by what it holds, until it is uncovered.
    test("the conversation's feed and the sidebar are told while the open conversation is covered, under Browse channels or behind a phone's list", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const told = (): [unknown, unknown] => [w.findComponent(MessageFeedComponent).props("isHidden"), w.findComponent(ChannelSidebarComponent).props("isActiveHidden")];
        expect(told()).toEqual([false, false]);

        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();
        expect(told()).toEqual([true, true]);

        await w.get("[data-testid='directory-close']").trigger("click");
        await settle();
        expect(told()).toEqual([false, false]);

        FakeResizeObserver.resize(390);
        await settle();
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        expect(paneOf(w)).toBe("list");
        expect(told()).toEqual([true, true]);
    });

    test("on a wide block, choosing the open room's row again is no come-back: it never left the screen", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        await openRow(w, team.channel_id);

        expect(mockShell!.cameBack).not.toHaveBeenCalled();
    });

    test.each([team, dmAnna])("a scheduled room comes over Activity from $title and Back returns to Scheduled", async previous => {
        const w = await mountBlock(390);
        await openRow(w, previous.channel_id);
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        await openActivity(w, []);
        await w.get("[data-testid='activity-tab'][data-value='scheduled']").trigger("click");
        // Let the first paint's scheduled refresh finish before supplying the queue.
        await fadeOut();
        const queue = mockShell!.scheduled as ReturnType<typeof createScheduled>;
        queue.state.rows = [{
            id: "queued", revision: 1, channel: team, body: "Thursday rehearsal", pieces: null,
            send_at: new Date(Date.now() + 86400000).toISOString(), not_posted_reason: null
        }];
        await settle();

        await w.get(".chat-scheduled-room").trigger("click");
        await historyMoved();

        expect(mockShell!.state.activeChannelId).toBe(team.channel_id);
        expect(paneOf(w)).toBe("conversation");
        expect(w.get("[data-testid='chat-frame']").attributes("data-under")).toBe("panel");
        await systemBack();
        expect(paneOf(w)).toBe("panel");
        expect(w.get("[data-testid='activity-tab'][aria-checked='true']").text()).toBe("Scheduled");
        expect(w.get(".chat-scheduled-room").text()).toContain(team.title);
    });

    test("a channel mention in the conversation open behind the list brings that conversation over Activity", async () => {
        const w = await mountBlock(390);
        timelineOf(team.channel_id).messages.push(storedMessage(31));
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        await openActivity(w, [channelMention(team.channel_id, 31)]);

        await w.get("[data-testid='mention-row-open']").trigger("click");
        await historyMoved();

        expect(paneOf(w)).toBe("conversation");
        expect(depthNow()).toBe(2);
    });

    test("Browse and its preview are each an entry, and Back closes the preview, then the view", async () => {
        const w = await mountBlock(390);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await historyMoved();
        expect(paneOf(w)).toBe("conversation");
        expect(depthNow()).toBe(1);

        w.findComponent(ChannelDirectoryComponent).vm.$emit("preview", team.channel_id);
        await historyMoved();
        expect(depthNow()).toBe(2);

        await systemBack();
        expect(w.find("[data-testid='main-view']").exists()).toBe(true);
        expect(w.findComponent(ChannelDirectoryComponent).props("previewId")).toBeNull();
        expect(depthNow()).toBe(1);

        await systemBack();
        expect(paneOf(w)).toBe("list");
        expect(depthNow()).toBe(0);
        // nothing is open beside the list, so its way in reads as any other row
        expect(w.get("[data-testid='sidebar-browse']").attributes("aria-current")).toBeUndefined();
    });

    test("the full view's chevron over a conversation shows the conversation, one entry back, as the system Back does", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();
        FakeResizeObserver.resize(390);
        await historyMoved();
        expect(depthNow()).toBe(2);

        await w.get("[data-testid='directory-back']").trigger("click");
        await historyMoved();

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(paneOf(w)).toBe("conversation");
        expect(depthNow()).toBe(1);
    });

    test("a Back two entries deep at once steps back two screens", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        await openThreadsPanel(w);
        expect(depthNow()).toBe(2);

        window.history.go(-2);
        await historyMoved();

        expect(paneOf(w)).toBe("list");
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(depthNow()).toBe(0);
    });

    test("a Back the browser drew itself moves the panes at once, and the next Back button slides", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        await historyMoved();
        expect(w.get("[data-testid='chat-frame']").classes()).toContain("is-pane-motion-on");

        // a popstate the browser's own swipe drew, at the list's depth
        const event = new PopStateEvent("popstate", { state: { rockChat: { depth: 0 } } });
        Object.defineProperty(event, "hasUAVisualTransition", { value: true });
        window.dispatchEvent(event);
        await settle();

        expect(paneOf(w)).toBe("list");
        expect(w.get("[data-testid='chat-frame']").classes()).not.toContain("is-pane-motion-on");

        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();

        expect(w.get("[data-testid='chat-frame']").classes()).toContain("is-pane-motion-on");

        // The swipe's popstate moved no entry, so this Back lands on the conversation's older
        // entry and goes back once more to the list's: two trips, each waited for, so neither
        // lands in the next test's page after its history is reset.
        await historyMoved();
        await historyMoved();
        expect(paneOf(w)).toBe("list");
        expect(depthNow()).toBe(0);
    });

    test("off a phone, nothing is pushed", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-threads']").trigger("click");
        await historyMoved();

        expect(depthNow()).toBe(0);
    });

    test("a page opened on a conversation draws it over the list before sign-in, and Back shows the list", async () => {
        mockConfig.channelGuid = team.channel_id.toUpperCase();
        mockStarting = true;
        const w = await mountBlock(390);
        await historyMoved();

        expect(mockPaneAtStart).toBe("conversation");
        expect(paneOf(w)).toBe("conversation");
        expect(w.get("[data-testid='chat-frame']").classes()).not.toContain("is-pane-motion-on");
        expect(depthNow()).toBe(1);

        await systemBack();
        expect(paneOf(w)).toBe("list");
    });

    test("a page whose linked conversation cannot open ends on the list, nothing deep", async () => {
        mockConfig.channelGuid = "c0000099-0000-4000-8000-000000000000";
        mockOpenRefused = true;
        const w = await mountBlock(390);
        await historyMoved();

        expect(paneOf(w)).toBe("list");
        expect(depthNow()).toBe(0);
    });

    // The pane under the front one waits a quarter left; Activity under a conversation opened
    // from it is drawn under the conversation, which slides over it.
    test("Activity under a conversation waits a quarter left, under the conversation", () => {
        const block = join(shellFolder, "frame.partial.obs");

        const under = styleRules(block, /\[data-phone="true"\] \.chat-frame\[data-under="panel"\] \.chat-frame-panel$/).join(";");
        expect(under).not.toMatch(/opacity/);
        expect(under).toMatch(/transform:\s*translateX\(calc\(var\(--chat-rise-sheet\) \/ -4\)\)/);

        const over = styleRules(block, /\[data-phone="true"\] \.chat-frame\[data-main-over="true"\] \.chat-frame-main$/).join(";");
        expect(over).toMatch(/z-index:\s*var\(--chat-z-over-panel\);/);
        const sheet = readFileSync(join(__dirname, "../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8");
        const layer = (name: string): number => Number(new RegExp(`--chat-z-${name}:\\s*(\\d+);`).exec(sheet)?.[1]);
        expect(layer("over-panel")).toBeGreaterThan(layer("panel"));
        // one order for a full view, the panel over it, and the conversation over that, all under a notice and a dialog
        expect(layer("panel")).toBeGreaterThan(layer("view"));
        expect(layer("over-panel")).toBeLessThan(layer("notice"));
        expect(layer("over-panel")).toBeLessThan(layer("modal"));
    });
});

describe("focus moved late, through the frame's one settle", () => {
    // A move made after the patch, as a join landing or a room opening in focus's place, asks the
    // frame, so the last ask of a tick wins and none lands on a part going away.
    test("the shell and the frame ask the one settle for focus, never put it themselves a tick late", () => {
        const shellSource = readFileSync(join(shellFolder, "frame.partial.obs"), "utf8");
        const frameSource = readFileSync(join(shellFolder, "composables/useFrameView.partial.ts"), "utf8");

        expect(shellSource).not.toMatch(/nextTick\(\(\) => focusStop\(/);
        expect(frameSource).not.toMatch(/firstDrawn\([^)]*\)\?\.focus\(/);
    });

    test("a panel the room change closes leaves focus the person put outside the chat where it is", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        await settle();
        const outside = document.createElement("input");
        document.body.appendChild(outside);
        outside.focus();

        await openRow(w, dmAnna.channel_id);

        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(document.activeElement).toBe(outside);
    });
});

// Try again takes itself away as it is pressed, and with it the focus it held; so does any button
// like it, wherever it stands in the frame.
describe("focus after a button that takes itself away", () => {
    const failure = { code: "rpc.unavailable", severity: "failed" };

    // Chrome tells the page focus left a part as it takes the part away, while it is still on the
    // page, as it does for a click out to the page; jsdom tells nothing.
    beforeEach(() => {
        const removeChild = Node.prototype.removeChild;
        jest.spyOn(Node.prototype, "removeChild").mockImplementation(function <T extends Node>(this: Node, child: T): T {
            if (child.contains(document.activeElement)) {
                document.activeElement!.dispatchEvent(new FocusEvent("focusout", { bubbles: true }));
            }
            return removeChild.call(this, child) as T;
        });
    });

    afterEach(() => jest.restoreAllMocks());

    async function pressLast(w: VueWrapper, selector: string): Promise<void> {
        const button = w.get(selector);
        (button.element as HTMLElement).focus();
        await button.trigger("click");
        await settle();
        expect(w.find(selector).exists()).toBe(false);
    }

    test("Members' Try again gives it to the panel's filter", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        const members = mockShell!.members as { state: { error: unknown, isLoading: boolean }, retry: jest.Mock };
        members.state.error = failure;
        await settle();
        members.retry.mockImplementation(() => Object.assign(members.state, { error: null, isLoading: true }));

        await pressLast(w, "[data-testid='members-retry']");

        expect(focusedTestId()).toBe("members-filter");
    });

    test.each([[1200, "directory-search"], [390, "directory-back"]])("Browse's Try again at %i gives it to %s, which on a phone raises no keyboard", async (width, place) => {
        const w = await mountBlock(width);
        await w.get("[data-testid='section-browse']").trigger("click");
        roomsOf().state.directory.error = failure;
        await settle();
        roomsOf().retry.mockImplementation(() => Object.assign(roomsOf().state.directory, { error: null, isLoading: true }));

        await pressLast(w, "[data-testid='directory-retry']");

        expect(focusedTestId()).toBe(place);
    });

    test("the conversation's Try again gives it to the conversation's title", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const timeline = timelineOf(team.channel_id) as unknown as Record<string, unknown>;
        Object.assign(timeline, { messages: [], isLoaded: false, loadError: failure });
        await settle();
        (mockShell!.reloadChannel as jest.Mock).mockImplementation(async () => {
            timeline.loadError = null;
        });

        await pressLast(w, "[data-testid='history-retry']");

        expect(focusedTestId()).toBe("header-details");
    });

    test("the sidebar's Try again gives it to New message, and to her own menu while New message waits for sign-in", async () => {
        const w = await mountBlock(1200);
        const channels = mockShell!.channels as { rows: SidebarRow[], loadState: string, retryLoad: jest.Mock };
        channels.retryLoad.mockImplementation(() => channels.loadState = "loading");
        for (const [phase, stop] of [["ready", "new-message"], ["starting", "sidebar-me"]]) {
            (mockShell!.state as { phase: string }).phase = phase;
            Object.assign(channels, { rows: [], loadState: "failed" });
            await settle();

            await pressLast(w, "[data-testid='sidebar-error'] button");

            expect(document.activeElement?.closest("[data-focus-stop]")?.getAttribute("data-focus-stop")).toBe(stop);
        }
    });

    test("one inside a dialog never takes it to the chat behind", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        (w.get("[data-testid='composer-input']").element as HTMLElement).focus();
        await openSettings(w);
        const button = document.createElement("button");
        button.addEventListener("click", () => button.remove());
        document.querySelector("[role='dialog']")!.appendChild(button);
        button.focus();

        button.click();
        await settle();

        expect(w.get("[data-testid='frame-sidebar']").element.contains(document.activeElement)).toBe(false);
        expect(w.get("[data-testid='frame-main']").element.contains(document.activeElement)).toBe(false);
    });
});

describe("the connection strip and the conversation header", () => {
    test.each([390, 1200])("the header waits until chat is back to say it is catching up at %ipx", async width => {
        const w = await mountBlock(width);
        await openRow(w, team.channel_id);
        const connection = mockShell!.state.connection as { cause: string };
        Object.assign(timelineOf(team.channel_id), { isBehind: true });
        for (const cause of ["offline", "ourSide"]) {
            connection.cause = cause;
            await settle();
            expect(w.get("[data-testid='connection-state']").attributes("data-cause")).toBe(cause);
            expect(w.find("[data-testid='catching-up-badge']").exists()).toBe(false);
        }
        connection.cause = "ok";
        await settle();
        expect(w.get("[data-testid='catching-up-badge']").text()).toBe("Catching up on new messages…");
    });
});

describe("the connection state over a chat that never loaded", () => {
    test("puts the chat it covers out of reach until chat loads", async () => {
        const w = await mountBlock(1200);
        const frame = w.get("[data-testid='chat-frame']");
        Object.assign(mockShell!.state.connection as object, { cause: "ourSide", isFirstLoad: true });
        await settle();

        expect(w.get("[data-testid='connection-retry']").element.closest("[inert]")).toBeNull();
        expect(frame.attributes("inert")).toBeDefined();

        Object.assign(mockShell!.state.connection as object, { cause: "ok", isFirstLoad: false });
        await settle();
        expect(frame.attributes("inert")).toBeUndefined();
    });

    test("the strip over a chat that has loaded leaves it in reach", async () => {
        const w = await mountBlock(1200);
        Object.assign(mockShell!.state.connection as object, { cause: "offline", isFirstLoad: false });
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("inert")).toBeUndefined();
    });
});

describe("with nothing open", () => {
    test("draws no header bar and no composer, and asks for a conversation", async () => {
        const w = await mountBlock(1200);

        expect(w.find("[data-testid='chat-header']").exists()).toBe(false);
        expect(w.find("[data-testid='composer-input']").exists()).toBe(false);
        expect(w.get("[data-testid='frame-main']").text()).toContain("Choose a conversation.");
    });

    test("while the page load is still choosing, asks for no conversation and has no loading line of its own", async () => {
        const w = await mountBlock(1200);
        (mockShell!.state as { isOpening: boolean }).isOpening = true;
        await settle();

        expect(w.get("[data-testid='frame-main']").text()).not.toContain("Opening chat");
        expect(w.get("[data-testid='frame-main']").text()).not.toContain("Choose a conversation.");
    });

    describe("the first load's reveal", () => {
        type RevealState = { kind: string, isSkeletonShown: boolean, isSidebarRevealed: boolean, isMainRevealed: boolean };
        const revealOf = (): RevealState => (mockShell!.reveal as { state: RevealState }).state;

        async function mountLoading(): Promise<VueWrapper> {
            const w = await mountBlock(1200);
            Object.assign(revealOf(), { isSidebarRevealed: false, isMainRevealed: false });
            await settle();
            return w;
        }

        test("stands the frame at mount, a veil over the list and over the column until each is revealed", async () => {
            const w = await mountLoading();

            expect(w.get("[data-testid='frame-sidebar'] [data-testid='page-veil']").attributes("data-region")).toBe("sidebar");
            expect(w.get("[data-testid='frame-main'] [data-testid='page-veil']").attributes("data-region")).toBe("main");
            expect(w.find("[data-testid='sidebar-top']").exists()).toBe(true);
            expect(w.get("[data-testid='frame-main']").attributes("aria-busy")).toBe("true");
            expect(w.get("[data-testid='frame-conversation']").attributes("inert")).toBeDefined();
        });

        test("a choice under the first veil gives focus to only the last conversation when revealed", async () => {
            const w = await mountLoading();
            revealOf().isSidebarRevealed = true;
            await settle();
            await openRow(w, team.channel_id);
            await openRow(w, dmAnna.channel_id);
            const box = w.get("[data-testid='composer-input']").element;
            expect(document.activeElement).not.toBe(box);

            revealOf().isMainRevealed = true;
            await settle();
            expect(mockShell!.state.activeChannelId).toBe(dmAnna.channel_id);
            expect(document.activeElement).toBe(box);
        });

        test("a choice under the first veil leaves focus moved to search alone", async () => {
            const w = await mountLoading();
            revealOf().isSidebarRevealed = true;
            await settle();
            await openRow(w, team.channel_id);
            const search = w.get("[data-testid='sidebar-search']").element as HTMLElement;
            search.focus();

            revealOf().isMainRevealed = true;
            await settle();
            expect(document.activeElement).toBe(search);
        });

        test("draws no marks while the wait runs, and draws them once it is spent", async () => {
            const w = await mountLoading();

            expect(w.findAll("[data-testid='page-veil'] i.chat-skeleton, [data-testid='page-veil'] .chat-skel")).toHaveLength(0);

            revealOf().isSkeletonShown = true;
            await settle();

            expect(w.find("[data-testid='frame-sidebar'] [data-testid='veil-marks']").exists()).toBe(true);
            expect(w.findAll("[data-testid='frame-main'] [data-testid='veil-row']")).toHaveLength(5);
        });

        test("shapes the column's marks for the room opened last: a channel's flat rows, a direct message's bubbles", async () => {
            const w = await mountLoading();
            revealOf().isSkeletonShown = true;
            await settle();

            const main = (): ReturnType<typeof w.get> => w.get("[data-testid='frame-main'] [data-testid='page-veil']");
            expect(main().attributes("data-look")).toBe("channel");
            expect(main().find(".chat-skel.is-group").exists()).toBe(true);
            expect(main().find(".chat-skel.is-bubble").exists()).toBe(false);

            revealOf().kind = "direct";
            await settle();

            expect(main().attributes("data-look")).toBe("direct");
            expect(main().find(".chat-skel.is-bubble").exists()).toBe(true);
            expect(main().find(".chat-skel.is-group").exists()).toBe(false);
        });

        test("takes each veil away when its own region is revealed, the column's content then in reach", async () => {
            const w = await mountLoading();

            revealOf().isSidebarRevealed = true;
            await settle();

            expect(w.find("[data-testid='frame-sidebar'] [data-testid='page-veil']").exists()).toBe(false);
            expect(w.find("[data-testid='frame-main'] [data-testid='page-veil']").exists()).toBe(true);

            revealOf().isMainRevealed = true;
            await settle();

            expect(w.find("[data-testid='page-veil']").exists()).toBe(false);
            expect(w.get("[data-testid='frame-main']").attributes("aria-busy")).toBeUndefined();
            expect(w.get("[data-testid='frame-conversation']").attributes("inert")).toBeUndefined();
        });

        test("runs the column's reveal until its fade ends, so a later room's feed keeps its own rise", async () => {
            const w = await mountLoading();
            expect(w.get("[data-testid='chat-frame']").classes()).not.toContain("is-revealing");

            revealOf().isMainRevealed = true;
            await settle();
            expect(w.get("[data-testid='chat-frame']").classes()).toContain("is-revealing");

            // a row's own animation ending inside the column says nothing about the reveal
            const ended = (name: string): AnimationEvent => Object.assign(new Event("animationend", { bubbles: true }), { animationName: name }) as AnimationEvent;
            w.get("[data-testid='frame-conversation']").element.dispatchEvent(ended("chat-enter"));
            await settle();
            expect(w.get("[data-testid='chat-frame']").classes()).toContain("is-revealing");

            w.get("[data-testid='frame-conversation']").element.dispatchEvent(ended("chat-reveal-in"));
            await settle();
            expect(w.get("[data-testid='chat-frame']").classes()).not.toContain("is-revealing");
        });

        // The feed owns its rise: under the veil it stays still, and it rises once the column is revealed.
        test("the first room's feed, mounted before its page, rises once the column is revealed and not under the veil", async () => {
            const w = await mountLoading();
            timelineOf(team.channel_id).isLoaded = false;
            (mockShell!.state as { activeChannelId: string | null }).activeChannelId = team.channel_id;
            await settle();

            timelineOf(team.channel_id).isLoaded = true;
            await settle();
            expect(w.get("[data-testid='message-feed']").classes()).not.toContain("is-entering");

            revealOf().isMainRevealed = true;
            await settle();
            expect(w.get("[data-testid='message-feed']").classes()).toContain("is-entering");
        });

        test("ends the column's reveal when its animations are cancelled", async () => {
            const w = await mountLoading();
            revealOf().isMainRevealed = true;
            await settle();
            expect(w.get("[data-testid='chat-frame']").classes()).toContain("is-revealing");

            const cancelled = Object.assign(new Event("animationcancel", { bubbles: true }), { animationName: "chat-reveal-in" });
            w.get("[data-testid='frame-conversation']").element.dispatchEvent(cancelled);
            await settle();

            expect(w.get("[data-testid='chat-frame']").classes()).not.toContain("is-revealing");
        });

        test("ends the column's reveal when another room is opened, which takes its own rise", async () => {
            const w = await mountLoading();
            revealOf().isMainRevealed = true;
            await settle();
            expect(w.get("[data-testid='chat-frame']").classes()).toContain("is-revealing");

            (mockShell!.state as { activeChannelId: string | null }).activeChannelId = "c0000009-0000-4000-8000-000000000000";
            await settle();

            expect(w.get("[data-testid='chat-frame']").classes()).not.toContain("is-revealing");
        });

        test("keeps the veiled list out of reach and busy until it is revealed, as the column is", async () => {
            const w = await mountLoading();
            const list = (): ReturnType<typeof w.get> => w.get("[data-testid='frame-sidebar'] .chat-side-list");

            expect(list().attributes("inert")).toBeDefined();
            expect(list().attributes("aria-busy")).toBe("true");
            // the search and compose are the frame's own and stay live
            expect(w.get("[data-testid='sidebar-top']").attributes("inert")).toBeUndefined();

            revealOf().isSidebarRevealed = true;
            await settle();

            expect(list().attributes("inert")).toBeUndefined();
            expect(list().attributes("aria-busy")).toBeUndefined();
        });

        test("never runs a reveal for a frame that was drawn revealed", async () => {
            const w = await mountBlock(1200);

            expect(w.get("[data-testid='chat-frame']").classes()).not.toContain("is-revealing");
            expect(w.find("[data-testid='page-veil']").exists()).toBe(false);
        });
    });

    test("draws the sidebar's loading rows until its first page has arrived", async () => {
        const w = await mountBlock(1200);
        const channels = mockShell!.channels as { rows: SidebarRow[], loadState: string };
        channels.rows = [];
        channels.loadState = "loading";
        await settle();

        expect(w.findAll("[data-testid='sidebar-skeleton']").length).toBeGreaterThan(0);
        expect(w.find("[data-testid='sidebar-empty']").exists()).toBe(false);

        channels.loadState = "loaded";
        await settle();

        expect(w.find("[data-testid='sidebar-skeleton']").exists()).toBe(false);
        expect(w.find("[data-testid='sidebar-empty']").exists()).toBe(true);
    });

    test("the sidebar's Try again after a failed first page reads the sidebar again", async () => {
        const w = await mountBlock(1200);
        const channels = mockShell!.channels as { rows: SidebarRow[], loadState: string, retryLoad: jest.Mock };
        channels.rows = [];
        channels.loadState = "failed";
        await settle();

        await w.get("[data-testid='sidebar-error'] button").trigger("click");

        expect(channels.retryLoad).toHaveBeenCalledTimes(1);
    });

    test("asks for no conversation while the first sidebar has failed, as there is nothing to choose", async () => {
        const w = await mountBlock(1200);
        const channels = mockShell!.channels as { rows: SidebarRow[], loadState: string };
        channels.rows = [];
        channels.loadState = "failed";
        await settle();

        expect(w.get("[data-testid='main-empty']").text()).toBe("");
    });

    test("the main column's opening state is busy for assistive technology", async () => {
        const w = await mountBlock(1200);
        (mockShell!.state as { isOpening: boolean }).isOpening = true;
        await settle();

        expect(w.get("[data-testid='main-empty']").attributes("aria-busy")).toBe("true");
    });

    test("still shows the service banner, which is about chat as a whole", async () => {
        const w = await mountBlock(1200);
        (mockShell!.state as { banner: string | null }).banner = "Chat is read-only while we do some maintenance.";
        await settle();

        expect(w.find("[data-testid='service-banner']").exists()).toBe(true);
    });

    test("draws the header and the composer once a conversation opens", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        expect(w.find("[data-testid='chat-header']").exists()).toBe(true);
        expect(w.find("[data-testid='composer-input']").exists()).toBe(true);
    });
});

describe("the reader's own send in a channel", () => {
    test("is headed with the session's name and photo", async () => {
        mockConfig.session = { ...(mockConfig.session as object), personPhotoUrl: "/GetImage.ashx?id=7" };
        const w = await mountBlock(1200);
        (mockShell!.sender as { pending: () => unknown[] }).pending = () => [{ localId: "l1", channelId: team.channel_id, body: "On my way", status: "failed", errorCode: "rpc.transport" }];

        await openRow(w, team.channel_id);

        const row = w.get("[data-testid='pending-row']");
        expect(row.get("[data-testid='sender-name']").text()).toBe("Jordan Ellis");
        expect(row.find("img").attributes("src")).toBe("/GetImage.ashx?id=7");
    });

    test("carries the Leader pill where the reader leads the room, and the thread drawer is told the same", async () => {
        const w = await mountBlock(1200);
        (mockShell!.channels as { rows: SidebarRow[] }).rows.splice(0, 1, { ...team, is_leader: true });
        (mockShell!.sender as { pending: () => unknown[] }).pending = () => [{ localId: "l1", channelId: team.channel_id, body: "On my way", status: "sending", errorCode: null }];

        await openRow(w, team.channel_id);
        expect(w.find("[data-testid='frame-main'] [data-testid='pending-row'] [data-testid='leader-pill']").exists()).toBe(true);

        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        expect(w.findComponent(ThreadDrawerComponent).props("isPersonLeader")).toBe(true);
    });

    test("draws no Leader pill where the reader does not lead the room", async () => {
        const w = await mountBlock(1200);
        (mockShell!.sender as { pending: () => unknown[] }).pending = () => [{ localId: "l1", channelId: team.channel_id, body: "On my way", status: "sending", errorCode: null }];

        await openRow(w, team.channel_id);

        expect(w.get("[data-testid='frame-main'] [data-testid='pending-row']").find("[data-testid='leader-pill']").exists()).toBe(false);
    });
});

// The conversation's failed sends are marked on their rows, and those that can still go are offered
// in the strip over its composer: a reply shown only in its thread is the thread's, so it is neither
// counted nor sent, and a send refused for good says why on its own row and is deleted there.
describe("the conversation's failed sends", () => {
    const sends = (): unknown[] => [
        { localId: "l1", channelId: team.channel_id, body: "On my way", status: "failed", errorCode: "rpc.transport", reason: { alone: "You're offline. Try again when you're back.", besideRetry: "You're offline.", canRetry: true } },
        { localId: "l2", channelId: team.channel_id, body: "Count me in", status: "failed", errorCode: "rpc.transport", parentId: 40, isShownInChannel: false },
        { localId: "l3", channelId: team.channel_id, body: "@all lunch", status: "failed", errorCode: "authz.no_mention_all_right", refusal: { code: "authz.no_mention_all_right", severity: "permission" }, reason: { alone: "You do not have access to that.", besideRetry: "You do not have access to that.", canRetry: false } },
        { localId: "l4", channelId: team.channel_id, body: "Still going", status: "sending", errorCode: null }
    ];

    test("those that can still go are counted over the composer, with their reason; one refused for good says its own on its row", async () => {
        const w = await mountBlock(1200);
        (mockShell!.sender as { pending: () => unknown[] }).pending = sends;

        await openRow(w, team.channel_id);

        const strip = w.get("[data-testid='frame-main'] [data-testid='composer-failed']");
        expect(strip.get("[data-testid='composer-failed-lead']").text()).toBe("Your message wasn't sent");
        expect(strip.get("[data-testid='composer-failed-reason']").text()).toBe("You're offline.");
        expect(w.findAll("[data-testid='frame-main'] [data-testid='message-refusal']").map(line => line.text())).toEqual(["You do not have access to that."]);
    });

    test("Try again asks the sender for each that can go, in one go so they land in order, and Delete drops each, the thread's own left alone", async () => {
        const w = await mountBlock(1200);
        (mockShell!.sender as { pending: () => unknown[] }).pending = sends;
        await openRow(w, team.channel_id);
        const strip = w.get("[data-testid='frame-main'] [data-testid='composer-failed']");

        await strip.get("[data-testid='composer-failed-retry']").trigger("click");
        await strip.get("[data-testid='composer-failed-discard']").trigger("click");

        expect((mockShell!.sender as { retryAll: jest.Mock }).retryAll.mock.calls).toEqual([[["l1"]]]);
        // the strip speaks for what can still go, so its Delete leaves the refused row and its line
        expect((mockShell!.sender as { discard: jest.Mock }).discard.mock.calls).toEqual([["l1"]]);
    });

    /** Chooses Delete on the marker of the refused row in a column. */
    async function deleteRefusedRow(w: VueWrapper, column: "frame-main" | "frame-panel"): Promise<void> {
        const row = w.findAll(`[data-testid='${column}'] [data-testid='pending-row']`).find(one => one.find("[data-testid='message-refusal']").exists());
        const marker = row!.get("[data-testid='message-failed-actions']");
        // pressed as a person presses it, which puts focus on it first
        (marker.element as HTMLElement).focus();
        await marker.trigger("click");
        await settle();
        Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).find(item => item.textContent?.trim() === "Delete")!.click();
        await fadeOut();
    }

    // The marker's menu closes as its Delete is chosen and the row goes, so focus is put where the
    // person goes on: the box of the place they were writing in, never the page's body.
    test("a refused row's Delete drops it and puts focus in the conversation's box", async () => {
        const w = await mountBlock(1200);
        (mockShell!.sender as { pending: () => unknown[] }).pending = sends;
        await openRow(w, team.channel_id);

        await deleteRefusedRow(w, "frame-main");

        expect((mockShell!.sender as { discard: jest.Mock }).discard.mock.calls).toEqual([["l3"]]);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='composer-input']").element);
    });

    test("a refused row's Delete over a locked box puts focus on the line that says why it is locked", async () => {
        const w = await mountBlock(1200);
        (mockShell!.sender as { pending: () => unknown[] }).pending = sends;
        await openRow(w, team.channel_id);
        (mockShell!.state as { isComposerOpen: boolean }).isComposerOpen = false;
        await settle();

        await deleteRefusedRow(w, "frame-main");

        expect((mockShell!.sender as { discard: jest.Mock }).discard.mock.calls).toEqual([["l3"]]);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='composer-locked']").element);
    });

    // A phone skips the box, whose keyboard would rise unasked, so focus goes on to the
    // conversation's title rather than staying on the going row's marker and falling to the body.
    test("a refused row's Delete on a phone puts focus on the conversation's title", async () => {
        const w = await mountBlock(390);
        (mockShell!.sender as { pending: () => unknown[] }).pending = sends;
        await openRow(w, team.channel_id);

        await deleteRefusedRow(w, "frame-main");

        expect((mockShell!.sender as { discard: jest.Mock }).discard.mock.calls).toEqual([["l3"]]);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='header-details']").element);
    });

    /** Every failure said aloud on the page, by any strip, through the announcer. */
    function saidAloud(w: VueWrapper): string[] {
        return w.findAll("[data-testid='announcer-assertive']").map(region => region.text()).filter(text => text !== "");
    }

    // A reply also sent to the conversation is drawn in both feeds, but its failure is one: the
    // drawer speaks for it while open on its thread, else the conversation does.
    describe("a reply also sent to the conversation", () => {
        const reply = { localId: "r1", channelId: team.channel_id, body: "Count me in", status: "failed", errorCode: "rpc.transport", reason: { alone: "You're offline. Try again when you're back.", besideRetry: "You're offline.", canRetry: true }, parentId: 40, isShownInChannel: true };

        async function openThreadWith(w: VueWrapper): Promise<void> {
            await openRow(w, team.channel_id);
            timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 1, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
            await settle();
            await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
            await settle();
        }

        test("the drawer's strip asks the sender to try its reply again and to drop it", async () => {
            const w = await mountBlock(1200);
            await openThreadWith(w);
            (mockShell!.sender as { pending: () => unknown[] }).pending = () => [reply];
            await settle();
            const strip = w.get("[data-testid='frame-panel'] [data-testid='composer-failed']");

            await strip.get("[data-testid='composer-failed-retry']").trigger("click");
            await strip.get("[data-testid='composer-failed-discard']").trigger("click");

            expect((mockShell!.sender as { retryAll: jest.Mock }).retryAll.mock.calls).toEqual([[["r1"]]]);
            expect((mockShell!.sender as { discard: jest.Mock }).discard.mock.calls).toEqual([["r1"]]);
        });

        test("failing with its thread open has one strip, the drawer's, and is said once", async () => {
            const w = await mountBlock(1200);
            await openThreadWith(w);

            (mockShell!.sender as { pending: () => unknown[] }).pending = () => [reply];
            mockFailureNews.last = { localId: "r1", count: 1 };
            await settle();

            expect(w.findAll("[data-testid='composer-failed']")).toHaveLength(1);
            expect(w.find("[data-testid='frame-panel'] [data-testid='composer-failed']").exists()).toBe(true);
            expect(saidAloud(w)).toEqual(["Your message wasn't sent. You're offline."]);

            // the drawer's Try again asks for it alone, and Delete in one place cannot drop it from another
            await w.get("[data-testid='frame-panel'] [data-testid='composer-failed-retry']").trigger("click");
            expect((mockShell!.sender as { retryAll: jest.Mock }).retryAll.mock.calls).toEqual([[["r1"]]]);

            // and its Delete drops that reply alone, from the drawer's own sends
            await w.get("[data-testid='frame-panel'] [data-testid='composer-failed-discard']").trigger("click");
            expect((mockShell!.sender as { discard: jest.Mock }).discard.mock.calls).toEqual([["r1"]]);
        });

        test("goes to the conversation's strip once its thread closes, without being said again", async () => {
            const w = await mountBlock(1200);
            await openThreadWith(w);
            (mockShell!.sender as { pending: () => unknown[] }).pending = () => [reply];
            mockFailureNews.last = { localId: "r1", count: 1 };
            await settle();

            // the announcer keeps the words it said, so saying them again would be a write to its region
            const writes: MutationRecord[] = [];
            const region = new MutationObserver(records => writes.push(...records));
            region.observe(w.get("[data-testid='announcer-assertive']").element, { childList: true, characterData: true, subtree: true });

            await w.get("[data-testid='frame-panel'] [data-testid='panel-close']").trigger("click");
            await settle();
            await new Promise(resolve => setTimeout(resolve, 0));

            // the closing drawer may still be drawn as its column narrows; the conversation now has it
            expect(w.find("[data-testid='frame-main'] [data-testid='composer-failed']").exists()).toBe(true);
            expect([...writes, ...region.takeRecords()]).toHaveLength(0);
            region.disconnect();
        });

        test("a reply refused before the thread history arrives is announced once by its composer", async () => {
            const w = await mountBlock(1200);
            await openThreadWith(w);
            const thread = (mockShell!.threads as { state: { thread: { root: TimelineMessage | null, isLoading: boolean } } }).state.thread;
            const root = thread.root;
            thread.root = null;
            thread.isLoading = true;
            await settle();

            const sentence = "This message has a word that isn't allowed in chat.";
            const refused = { ...reply, isShownInChannel: false, errorCode: "rpc.word_not_allowed", refusal: { code: "rpc.word_not_allowed", severity: "failed", text: sentence }, reason: { alone: sentence, besideRetry: sentence, canRetry: false } };
            (mockShell!.sender as { pending: () => unknown[] }).pending = () => [refused];
            mockFailureNews.last = { localId: "r1", count: 1, reason: sentence, isRefused: true };
            await settle();
            expect(saidAloud(w)).toEqual([`Your message wasn't sent. ${sentence}`]);

            const repeated = jest.fn();
            const observer = new MutationObserver(repeated);
            observer.observe(w.get("[data-testid='announcer-assertive']").element, { childList: true, characterData: true, subtree: true });
            thread.root = root;
            thread.isLoading = false;
            await settle();
            observer.disconnect();
            expect(repeated).not.toHaveBeenCalled();
            expect(w.get("[data-testid='frame-panel'] [data-testid='message-refusal']").text()).toBe(sentence);
        });

        // Refused for good with its thread open: the line under it in both feeds, no strip in
        // either, said once, by the drawer, and its Delete there leaves focus in the drawer's box.
        test("refused for good with its thread open has its line in both feeds, no strip, and is said once by the drawer", async () => {
            const sentence = "This message has a word that isn't allowed in chat.";
            const refused = { ...reply, errorCode: "rpc.word_not_allowed", refusal: { code: "rpc.word_not_allowed", severity: "failed", text: sentence }, reason: { alone: sentence, besideRetry: sentence, canRetry: false } };
            const w = await mountBlock(1200);
            await openThreadWith(w);

            (mockShell!.sender as { pending: () => unknown[] }).pending = () => [refused];
            mockFailureNews.last = { localId: "r1", count: 1, reason: sentence, isRefused: true };
            await settle();

            expect(w.findAll("[data-testid='frame-main'] [data-testid='message-refusal']").map(line => line.text())).toEqual([sentence]);
            expect(w.findAll("[data-testid='frame-panel'] [data-testid='message-refusal']").map(line => line.text())).toEqual([sentence]);
            expect(w.findAll("[data-testid='composer-failed']")).toHaveLength(0);
            expect(saidAloud(w)).toEqual([`Your message wasn't sent. ${sentence}`]);

            await deleteRefusedRow(w, "frame-panel");

            expect((mockShell!.sender as { discard: jest.Mock }).discard.mock.calls).toEqual([["r1"]]);
            expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='composer-input']").element);
        });

        // A phone skips the drawer's box too, so focus goes on to the drawer's back chevron.
        test("refused for good, its Delete in the drawer on a phone puts focus on the drawer's back chevron", async () => {
            const sentence = "This message has a word that isn't allowed in chat.";
            const refused = { ...reply, errorCode: "rpc.word_not_allowed", refusal: { code: "rpc.word_not_allowed", severity: "failed", text: sentence }, reason: { alone: sentence, besideRetry: sentence, canRetry: false } };
            const w = await mountBlock(390);
            await openThreadWith(w);
            (mockShell!.sender as { pending: () => unknown[] }).pending = () => [refused];
            await settle();

            await deleteRefusedRow(w, "frame-panel");

            expect((mockShell!.sender as { discard: jest.Mock }).discard.mock.calls).toEqual([["r1"]]);
            expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='panel-back']").element);
        });
    });

    // A refusal that lands while the person is in another room is said by no box: the box that
    // holds its row is not on screen, and coming back to it says nothing either.
    test("a refusal that lands in a room not on screen is said by none, and its row and line are there on return", async () => {
        const sentence = "This message has a word that isn't allowed in chat.";
        const failures = reactive<unknown[]>([]);
        const w = await mountBlock(1200);
        (mockShell!.sender as { pending: (channelId: string) => unknown[] }).pending = (channelId: string) => failures.filter(row => (row as { channelId: string }).channelId === channelId);
        await openRow(w, team.channel_id);
        await openRow(w, dmAnna.channel_id);

        failures.push({ localId: "t9", channelId: team.channel_id, body: "a listed word", status: "failed", errorCode: "rpc.word_not_allowed", refusal: { code: "rpc.word_not_allowed", severity: "failed", text: sentence }, reason: { alone: sentence, besideRetry: sentence, canRetry: false } });
        mockFailureNews.last = { localId: "t9", count: 1, reason: sentence, isRefused: true };
        await settle();
        expect(saidAloud(w)).toEqual([]);

        await openRow(w, team.channel_id);

        expect(w.findAll("[data-testid='frame-main'] [data-testid='message-refusal']").map(line => line.text())).toEqual([sentence]);
        expect(w.find("[data-testid='frame-main'] [data-testid='composer-failed']").exists()).toBe(false);
        expect(saidAloud(w)).toEqual([]);
    });

    test("moving between two rooms with failures shows each room's own and says neither again", async () => {
        const failures = [
            { localId: "t1", channelId: team.channel_id, body: "On my way", status: "failed", errorCode: "rpc.transport", reason: { alone: "You're offline. Try again when you're back.", besideRetry: "You're offline.", canRetry: true } },
            { localId: "a1", channelId: dmAnna.channel_id, body: "See you", status: "failed", errorCode: "authz.not_member", refusal: { code: "authz.not_member", severity: "permission" }, reason: { alone: "You're not in this conversation.", besideRetry: "You're not in this conversation.", canRetry: false } }
        ];
        const w = await mountBlock(1200);
        (mockShell!.sender as { pending: (channelId: string) => unknown[] }).pending = (channelId: string) => failures.filter(row => row.channelId === channelId);
        mockFailureNews.last = { localId: "a1", count: 2 };

        await openRow(w, team.channel_id);
        expect(w.get("[data-testid='frame-main'] [data-testid='composer-failed-reason']").text()).toBe("You're offline.");
        expect(w.findAll("[data-testid='frame-main'] [data-testid='composer-failed'] button").map(button => button.text())).toEqual(["Try again", "Delete"]);

        // a room whose one failure was refused for good says why on its row, with no strip
        await openRow(w, dmAnna.channel_id);
        expect(w.find("[data-testid='frame-main'] [data-testid='composer-failed']").exists()).toBe(false);
        expect(w.get("[data-testid='frame-main'] [data-testid='message-refusal']").text()).toBe("You're not in this conversation.");

        // a failure in the room not on screen is said by none
        mockFailureNews.last = { localId: "t1", count: 3 };
        await settle();
        await openRow(w, team.channel_id);

        expect(saidAloud(w)).toEqual([]);
    });
});

describe("a phone pane out of view", () => {
    /** Whether a pane is taken out of the page's tab order by its style, which every browser honours, unlike inert. */
    function isOutOfReach(w: VueWrapper, testId: string): boolean {
        return (w.get(`[data-testid='${testId}']`).element as HTMLElement).style.visibility === "hidden";
    }

    /** Longer than any pane's slide, so a pane that slid away has finished. */
    async function afterSlide(): Promise<void> {
        await new Promise(resolve => setTimeout(resolve, 450));
        await settle();
    }

    afterEach(() => {
        delete (window as { matchMedia?: unknown }).matchMedia;
    });

    test("with native inert a phone keeps the covered room out of reach without hiding its feed by inheritance", async () => {
        const previous = Object.getOwnPropertyDescriptor(HTMLElement.prototype, "inert");
        Object.defineProperty(HTMLElement.prototype, "inert", { configurable: true, writable: true, value: false });
        try {
            const w = await mountBlock(390);
            await openRow(w, team.channel_id);
            await w.get("[data-testid='header-back']").trigger("click");
            await afterSlide();
            await w.get("[data-testid='sidebar-activity']").trigger("click");
            await afterSlide();
            const main = w.get("[data-testid='frame-main']").element as HTMLElement;
            expect(main.inert).toBe(true);
            expect(main.style.visibility).toBe("");
            expect(main.style.opacity).toBe("0");

            await w.get("[data-testid='frame-panel'] [aria-label='Back']").trigger("click");
            await settle();
            await openRow(w, team.channel_id);
            expect(main.inert).toBeFalsy();
            expect(main.style.opacity).toBe("");
        }
        finally {
            if (previous) {
                Object.defineProperty(HTMLElement.prototype, "inert", previous);
            }
            else {
                Reflect.deleteProperty(HTMLElement.prototype, "inert");
            }
        }
    });

    test("is out of reach once the conversation has slid over the list, and not before", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);

        // Still sliding: the list stays drawn until the conversation covers it.
        expect(isOutOfReach(w, "frame-sidebar")).toBe(false);

        await afterSlide();
        expect(isOutOfReach(w, "frame-sidebar")).toBe(true);
        expect(isOutOfReach(w, "frame-main")).toBe(false);
    });

    test("comes back into reach at once on Back, and the conversation leaves reach after its slide", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        await afterSlide();

        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        expect(isOutOfReach(w, "frame-sidebar")).toBe(false);

        await afterSlide();
        expect(isOutOfReach(w, "frame-main")).toBe(true);
    });

    test("is out of reach at once when the person asks for reduced motion", async () => {
        window.matchMedia = ((query: string) => ({ matches: query.includes("reduce"), media: query, addEventListener: () => undefined, removeEventListener: () => undefined })) as unknown as typeof window.matchMedia;
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);

        expect(isOutOfReach(w, "frame-sidebar")).toBe(true);
    });

    test("never applies to a wide block, where both panes show", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await afterSlide();

        expect(isOutOfReach(w, "frame-sidebar")).toBe(false);
        expect(isOutOfReach(w, "frame-main")).toBe(false);
    });
});

describe("the header's title", () => {
    test("is a channel's name as Rock writes it, with no '#' before it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        expect(w.get("[data-testid='header-title']").text()).toBe("Worship Team");
    });

    test("the header shares the row's lock and follows the room facts before there is a row", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const lock = w.get("[data-testid='header-lock']");
        const row = w.get(`[data-channel-id='${team.channel_id}'] [data-testid='row-lock']`);
        expect(lock.classes()).toEqual(row.classes());
        expect(lock.element.innerHTML).toBe(row.element.innerHTML);

        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", room_kind: "channel", is_public: true });
        (mockShell!.channels as { rows: SidebarRow[] }).rows = [];
        await settle();
        expect(w.get("[data-testid='header-title']").text()).toBe("Worship Team");
        expect(w.find("[data-testid='header-lock']").exists()).toBe(false);
    });

    test("is marked with the channel's own image, the same one its sidebar row shows", async () => {
        const picture = "https://church.example/GetImage.ashx?guid=team";
        const w = await mountBlock(1200);
        (mockShell!.channels as { rows: SidebarRow[] }).rows = [{ ...team, icon_url: picture }, dmAnna];
        await settle();
        await openRow(w, team.channel_id);

        expect(w.get(".chat-header-ic [data-testid='channel-mark-image']").attributes("src")).toBe(picture);
    });
});

describe("the look, by the open conversation's kind", () => {
    /** The look the open conversation is drawn in, which the feed and the frame's main column carry. */
    function lookOf(w: VueWrapper): string | undefined {
        return w.get("[data-testid='frame-main']").attributes("data-look");
    }

    function isFeedCommunity(w: VueWrapper): boolean {
        return w.get(".chat-feed-frame").classes().includes("is-community");
    }

    test("a channel draws Community and a direct message Conversational", async () => {
        const w = await mountBlock(1200);

        await openRow(w, team.channel_id);
        expect(lookOf(w)).toBe("community");
        expect(isFeedCommunity(w)).toBe(true);

        await openRow(w, dmAnna.channel_id);
        expect(lookOf(w)).toBe("conversational");
        expect(isFeedCommunity(w)).toBe(false);
    });

    test("New message draws its first message in Conversational, and the conversation under it keeps its own look", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        await w.get("[data-testid='new-message']").trigger("click");
        const anna = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Anna", last_name: "Kim", avatar_url: null };
        Object.assign(mockShell!.directMessages as Record<string, unknown>, {
            chosen: [anna],
            lookup: { status: "new", channelId: null, isSlow: false },
            draft: { people: [anna], status: "starting", body: "hello", channelGuid: null, phase: "asking", message: { localId: "b0000001-0000-4000-8000-000000000000", channelId: "", body: "hello", status: "sending", errorCode: null } }
        });
        await settle();

        expect(w.find("[data-testid='dm-draft']").exists()).toBe(false);
        expect(w.get("[data-testid='new-message-view']").find("[data-testid='later-clock']").exists()).toBe(false);
        expect(w.get("[data-testid='new-message-view']").attributes("data-look")).toBe("conversational");
        expect(w.get("[data-testid='nd-start']").text()).toContain("hello");
        expect(lookOf(w)).toBe("community");
    });

    test("the sidebar draws each row by its room's kind, the channel's Community and the direct message's Conversational", async () => {
        const w = await mountBlock(1200);

        expect(w.get(`[data-testid='channel-row'][data-channel-id='${team.channel_id}']`).attributes("data-layout")).toBe("community");
        expect(w.get(`[data-testid='channel-row'][data-channel-id='${dmAnna.channel_id}']`).attributes("data-layout")).toBe("conversational");
    });

    test("reads no layout from the init box: a direct message stays Conversational beside an older box's layout field", async () => {
        mockConfig.layout = "community";
        const w = await mountBlock(1200);

        await openRow(w, dmAnna.channel_id);
        expect(lookOf(w)).toBe("conversational");
        expect(isFeedCommunity(w)).toBe(false);
        expect(w.get(`[data-testid='channel-row'][data-channel-id='${dmAnna.channel_id}']`).attributes("data-layout")).toBe("conversational");
    });

    test("a bubble's widest is said once, in the sheet, for the conversation and its threads alike, with no reach into the row", () => {
        const widest = (selector: RegExp): string => styleRules(chatSheet, selector).join(";");

        expect(widest(/^\.chat-grp \.chat-msg\.is-conversational$/)).toMatch(/max-width:\s*calc\(min\(78%, 620px\) \+ 42px\)/);
        expect(widest(/^\.chat-grp\.is-own \.chat-msg\.is-conversational$/)).toMatch(/max-width:\s*min\(78%, 620px\)/);
        expect(widest(/^\.chat-grp \.chat-msg\.is-conversational\.is-phone$/)).toMatch(/max-width:\s*calc\(86% \+ 42px\)/);
        expect(widest(/^\.chat-grp\.is-own \.chat-msg\.is-conversational\.is-phone$/)).toMatch(/max-width:\s*86%/);
        for (const screen of ["components/messageFeed.partial.obs", "components/threadDrawer.partial.obs"]) {
            expect(readFileSync(join(shellFolder, screen), "utf8")).not.toMatch(/:deep\(\.chat-msg\.is-conversational\)/);
        }
    });

    describe("before the room's facts or its sidebar row", () => {
        // On a reload the room's history often lands before its facts and the sidebar, so the feed
        // draws from what the page already holds: the look this browser remembered for the room it
        // opened last. Facts and the row arrive later and refine what they carry in place.
        const unlisted = "c0000061-0000-4000-8000-000000000000";

        /** Opens a room the sidebar has not listed yet, with one message, before any facts land. */
        async function openUnlisted(remembered: { kind: string, room: string | null }): Promise<void> {
            Object.assign((mockShell!.reveal as { state: Record<string, unknown> }).state, remembered);
            (mockShell!.channels as { rows: SidebarRow[] }).rows = [];
            timelineOf(unlisted).messages.push(storedMessage(71, { channel_id: unlisted }));
            (mockShell!.state as { activeChannelId: string | null }).activeChannelId = unlisted;
            await settle();
        }

        test("draws the feed at once in the look remembered for the room, a direct message's bubbles with no facts yet", async () => {
            const w = await mountBlock(1200);
            await openUnlisted({ kind: "direct", room: unlisted });

            expect(roomsOf().factsOf(unlisted)).toBeNull();
            expect(lookOf(w)).toBe("conversational");
            expect(isFeedCommunity(w)).toBe(false);
        });

        test("keeps the feed and its layout as the facts and then the sidebar row arrive", async () => {
            const w = await mountBlock(1200);
            await openUnlisted({ kind: "channel", room: unlisted });

            const feed = w.get(".chat-feed-frame").element;
            const classes = [...feed.classList].join(" ");
            expect(lookOf(w)).toBe("community");
            expect(isFeedCommunity(w)).toBe(true);

            roomsOf().state.facts[unlisted] = roomFacts({ channel_id: unlisted, name: "Greeters", room_kind: "channel" });
            await settle();

            expect(w.get(".chat-feed-frame").element).toBe(feed);
            expect([...feed.classList].join(" ")).toBe(classes);
            expect(lookOf(w)).toBe("community");

            (mockShell!.channels as { rows: SidebarRow[] }).rows = [sidebarRow({ channel_id: unlisted, name: "Greeters", title: "Greeters" })];
            await settle();

            expect(w.get(".chat-feed-frame").element).toBe(feed);
            expect([...feed.classList].join(" ")).toBe(classes);
            expect(lookOf(w)).toBe("community");
        });

        // A two-person conversation and a group are both bubbles, but only a pair drops the names
        // over them, so the memory tells the two apart and the feed is laid out once either way.
        test.each([
            ["direct", "person", 2, true],
            ["group", "group", 3, false]
        ] as const)("keeps a remembered %s look's bubbles and names as the facts land", async (kind, roomKind, memberCount, isPair) => {
            const w = await mountBlock(1200);
            await openUnlisted({ kind, room: unlisted });

            const feed = w.get(".chat-feed-frame").element;
            const classes = [...feed.classList].join(" ");
            expect(lookOf(w)).toBe("conversational");
            expect(w.findComponent(MessageFeedComponent).props("isDirectMessage")).toBe(isPair);

            roomsOf().state.facts[unlisted] = roomFacts({ channel_id: unlisted, name: null, channel_type: "dm", room_kind: roomKind, member_count: memberCount });
            await settle();

            expect(w.get(".chat-feed-frame").element).toBe(feed);
            expect([...feed.classList].join(" ")).toBe(classes);
            expect(lookOf(w)).toBe("conversational");
        });

        test("draws a room with no remembered look in a channel's look, the neutral one", async () => {
            const w = await mountBlock(1200);
            await openUnlisted({ kind: "direct", room: dmAnna.channel_id });

            expect(lookOf(w)).toBe("community");
            expect(isFeedCommunity(w)).toBe(true);
        });

        test("titles the room from its facts once they land, in place, while the sidebar has no row for it", async () => {
            const w = await mountBlock(1200);
            await openUnlisted({ kind: "channel", room: unlisted });

            roomsOf().state.facts[unlisted] = roomFacts({ channel_id: unlisted, name: "Greeters", room_kind: "channel" });
            await settle();

            expect(w.get("[data-testid='header-title']").text()).toBe("Greeters");
        });

        test("titles an unlisted direct message by its other person, from its facts", async () => {
            const w = await mountBlock(1200);
            await openUnlisted({ kind: "direct", room: unlisted });

            roomsOf().state.facts[unlisted] = roomFacts({
                channel_id: unlisted,
                channel_type: "dm",
                room_kind: "person",
                member_count: 2,
                people: [{ person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Anna", last_name: "Kim", avatar_url: null, details: null }]
            });
            await settle();

            expect(w.get("[data-testid='header-title']").text()).toBe("Anna Kim");
            expect(lookOf(w)).toBe("conversational");
        });
    });
});

describe("the panel column", () => {
    // The header's Threads entry opens the threads list in the right-hand panel: a third column
    // on a wide block, opening from 0 to 392px, and a third pane on a phone, left by its back
    // chevron. The frame marks the column open with data-panel-open, which its styles widen.
    // The shell holds the threads as shell.threads, the list opened with openList(channelId, tab).

    /** The frame's own style rules, selector and body, read from the block's source. */
    function frameRules(): Array<{ selector: string, body: string }> {
        const source = readFileSync(join(__dirname, "../../../../src/Communication/Chat/ChatShell/frame.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>")).replace(/\/\*[\s\S]*?\*\//g, "");
        return Array.from(style.matchAll(/([^{}]+)\{([^{}]*)\}/g)).map(m => ({ selector: m[1].trim(), body: m[2] }));
    }

    function panelOpen(w: VueWrapper): string | undefined {
        return w.get("[data-testid='chat-frame']").attributes("data-panel-open");
    }

    async function openWideThread(): Promise<VueWrapper> {
        const w = await mountBlock(1920);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2 }));
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        return w;
    }

    /** The two places that draw a thread's width each have it locally, leaving the panel token alone. */
    function expectThreadWidth(w: VueWrapper, width: string): void {
        for (const selector of [".chat-frame", ".chat-frame-panel-inner"]) {
            const { style } = w.get(selector).element as HTMLElement;
            expect(style.getPropertyValue("--chat-thread-width")).toBe(width);
            expect(style.getPropertyValue("--chat-w-panel")).toBe("");
        }
    }

    test("a closing thread keeps its width until its content leaves", async () => {
        const w = await openWideThread();
        await w.get("[data-testid='panel-close']").trigger("click");
        await settle();

        expect(panelOpen(w)).toBe("false");
        expectThreadWidth(w, "504px");
        expect(w.get(".chat-thread-edge").element.closest("[inert]")).toBe(w.get("[data-testid='frame-panel']").element);
        await new Promise(resolve => setTimeout(resolve, 350));
        await settle();
        expectThreadWidth(w, "");
        expect(w.find(".chat-thread-edge").exists()).toBe(false);
    });

    test("Escape on the thread separator closes back to the root's pill", async () => {
        const w = await openWideThread();
        const edge = w.get(".chat-thread-edge");
        (edge.element as HTMLElement).focus();
        await edge.trigger("keydown", { key: "Escape" });
        await settle();

        expect(panelOpen(w)).toBe("false");
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='thread-summary']").element);
    });

    test.each(["blur", "no buttons", "Escape in the reply box", "Escape on the separator"])("an interrupted thread drag releases the pointer and allows a new drag after %s", async reason => {
        const w = await openWideThread();
        const frame = w.get("[data-testid='chat-frame']").element as HTMLElement;
        const edge = w.get(".chat-thread-edge").element as HTMLElement;
        edge.setPointerCapture = jest.fn();
        edge.hasPointerCapture = jest.fn(() => true);
        edge.releasePointerCapture = jest.fn();
        const pointer = (type: string, clientX: number, buttons = 1): void => {
            edge.dispatchEvent(Object.assign(new MouseEvent(type, { clientX, buttons }), { isPrimary: true, pointerId: 7 }));
        };

        await w.get(".chat-thread-edge").trigger("keydown", { key: "ArrowLeft" });
        const target = reason === "Escape in the reply box" ? w.get("[data-testid='frame-panel'] [data-testid='composer-input']") : w.get(".chat-thread-edge");
        (target.element as HTMLElement).focus();
        pointer("pointerdown", 900);
        pointer("pointermove", 800);
        await settle();
        expectThreadWidth(w, "620px");
        expect(frame.classList.contains("is-resizing-thread")).toBe(true);
        if (reason.startsWith("Escape")) {
            await target.trigger("keydown", { key: "Escape" });
            pointer("pointerup", 800, 0);
            await settle();
            expect(panelOpen(w)).toBe("true");
            expect(document.activeElement).toBe(target.element);
        }
        else if (reason === "blur") {
            window.dispatchEvent(new Event("blur"));
        }
        else {
            pointer("pointermove", 780, 0);
        }
        await settle();
        expect(frame.classList.contains("is-resizing-thread")).toBe(false);
        expect(edge.releasePointerCapture).toHaveBeenCalledWith(7);
        expectThreadWidth(w, "520px");
        expect(edge.getAttribute("aria-valuenow")).toBe("520");
        pointer("pointerdown", 900);
        expect(edge.setPointerCapture).toHaveBeenCalledTimes(2);
        pointer("pointerup", 900, 0);
        await w.get(".chat-thread-edge").trigger("dblclick");
    });

    test("the thread divider's entire 12px target starts on the panel side of the scrollbar", () => {
        const source = readFileSync(join(__dirname, "../../../../src/Communication/Chat/ChatShell/components/threadSplitter.partial.obs"), "utf8");
        expect(source).toMatch(/\.chat-thread-edge\s*\{[^}]*position: absolute;[^}]*inset: 0 auto 0 0;/);
        expect(source).toMatch(/\.chat-thread-edge::before\s*\{[^}]*inset: 0 auto 0 0;[^}]*width: 12px;/);
    });

    test("only a thread off a phone has a separator, clamped without losing the chosen width", async () => {
        const w = await openWideThread();
        const selector = "[role='separator'][aria-label='Thread width']";
        const edge = w.get(selector);
        expect(edge.attributes("tabindex")).toBe("0");
        expect(edge.attributes("aria-orientation")).toBe("vertical");
        expect(edge.attributes("aria-valuenow")).toBe("504");
        await edge.trigger("keydown", { key: "ArrowLeft" });
        expect(edge.attributes("aria-valuenow")).toBe("520");

        FakeResizeObserver.resize(1200);
        await settle();
        expect(edge.attributes("aria-valuemax")).toBe("424");
        expect(edge.attributes("aria-valuenow")).toBe("424");
        expectThreadWidth(w, "424px");
        // laid over the conversation it is widened from the same edge, and leaves some of it in view
        FakeResizeObserver.resize(1024);
        await settle();
        expect(edge.attributes("aria-valuemax")).toBe("544");
        expectThreadWidth(w, "520px");
        FakeResizeObserver.resize(390);
        await settle();
        expect(w.find(selector).exists()).toBe(false);
        expectThreadWidth(w, "");
        FakeResizeObserver.resize(1920);
        await settle();
        expect(w.get(selector).attributes("aria-valuenow")).toBe("520");
        expectThreadWidth(w, "520px");
        await w.get(selector).trigger("dblclick");
        expect(w.get(selector).attributes("aria-valuenow")).toBe("504");
        await w.get("[data-testid='panel-close']").trigger("click");
        await settle();
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();
        expect(w.find(selector).exists()).toBe(false);
        expectThreadWidth(w, "");
    });

    // The sidebar's and the panel's widths are the sheet's tokens, 296px and 392px, which the
    // narrow window reads too, so the two never disagree.
    test("is 0px closed and the panel's width open in the frame's styles, the widths the sheet's", () => {
        const rules = frameRules();
        const sheet = readFileSync(join(__dirname, "../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8");

        expect(rules.some(r => /(^|,)\s*\.chat-frame\s*$/.test(r.selector) && /grid-template-columns:\s*var\(--chat-w-side\) minmax\(0, 1fr\) 0px/.test(r.body))).toBe(true);
        const width = "var(--chat-thread-width, var(--chat-w-panel))";
        expect(rules.some(r => r.selector === "@property --chat-thread-width" && /inherits:\s*false/.test(r.body))).toBe(true);
        expect(rules.some(r => r.selector === ".chat-frame[data-panel-open=\"true\"]" && r.body.includes(`grid-template-columns: var(--chat-w-side) minmax(0, 1fr) ${width}`))).toBe(true);
        expect(rules.some(r => r.selector === ".chat-frame-panel-inner" && r.body.includes(`width: ${width}`))).toBe(true);
        expect(sheet).toMatch(/--chat-w-side: 296px;/);
        expect(sheet).toMatch(/--chat-w-panel: 392px;/);
        expect(sheet).toMatch(/--chat-w-main-min: 480px;/);
    });

    // Below the three widths together, 1168px, an open panel lies over part of the conversation,
    // which keeps its column. The sidebar stays beside it, never folded, and in reach.
    test("in a window too narrow for three columns an open panel is laid over the conversation, the sidebar in reach beside it", async () => {
        const w = await mountBlock(1400);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='frame-sidebar'] [data-testid='sidebar-activity']").trigger("click");
        await settle();
        const frame = w.get("[data-testid='chat-frame']");
        expect(frame.attributes("data-panel-open")).toBe("true");

        for (const [width, isOver] of [[660, true], [712, true], [1024, true], [1167, true], [1168, false], [1400, false]] as const) {
            FakeResizeObserver.resize(width);
            await settle();

            expect({ width, over: frame.attributes("data-panel-over") }).toEqual({ width, over: isOver ? "true" : undefined });
            expect({ width, shade: frame.find("[data-testid='scrim']").exists() }).toEqual({ width, shade: isOver });
            expect({ width, main: isPaneHidden(w, "frame-main") }).toEqual({ width, main: isOver });
            expect(isPaneHidden(w, "frame-sidebar")).toBe(false);
            expect(isPaneHidden(w, "frame-panel")).toBe(false);
        }

        // and a phone keeps its panes, the panel one of them, not laid over
        FakeResizeObserver.resize(390);
        await settle();
        expect(frame.attributes("data-panel-over")).toBeUndefined();
        expect(frame.attributes("data-pane")).toBe("panel");
    });

    test("narrowed until the panel lies over the message box holding focus, focus goes into the panel", async () => {
        const w = await mountBlock(1400, true);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await fadeOut();
        (w.get("[data-testid='frame-main'] [data-testid='header-search']").element as HTMLElement).focus();

        FakeResizeObserver.resize(1024);
        await fadeOut();

        expect(w.get("[data-testid='frame-panel']").element.contains(document.activeElement)).toBe(true);
    });

    // The panel laid over the conversation is put away by a press on what it covers: the shade
    // closes it, focus going back to what opened it.
    test("on a tablet, a press on the shade beside the panel closes it, focus back on what opened it", async () => {
        const w = await mountBlock(712);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='frame-sidebar'] [data-testid='sidebar-activity']").trigger("click");
        await settle();
        const frame = w.get("[data-testid='chat-frame']");
        expect(frame.attributes("data-panel-over")).toBe("true");

        const shade = frame.get("[data-testid='scrim']");
        await shade.trigger("pointerdown");
        await shade.trigger("click");
        await settle();

        expect(frame.attributes("data-panel-open")).toBe("false");
        expect(frame.find("[data-testid='scrim']").exists()).toBe(false);
        expect(isPaneHidden(w, "frame-main")).toBe(false);
        expect(isPaneHidden(w, "frame-sidebar")).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='sidebar-activity']").element);
    });

    // Placed against the conversation's column, as its shade is, so neither ever reaches the sidebar.
    // It slides in on solid ground by the sheet's distance, which reduced motion takes to nothing.
    test("lays the panel and its shade over the conversation's column alone, the panel never faded", () => {
        const rules = frameRules();
        const bodyOf = (selector: string): string => rules.find(r => r.selector === selector)?.body ?? "";
        const waiting = bodyOf(".chat-frame[data-panel-over=\"true\"] .chat-frame-panel");
        const shown = bodyOf(".chat-frame[data-panel-over=\"true\"][data-panel-open=\"true\"] .chat-frame-panel");

        expect(bodyOf(".chat-frame[data-panel-over=\"true\"][data-panel-open=\"true\"]")).toMatch(/grid-template-columns:\s*var\(--chat-w-side\) minmax\(0, 1fr\) 0px/);
        expect(bodyOf(".chat-frame > .chat-frame-shade")).toMatch(/grid-area:\s*main/);
        expect(waiting).toMatch(/position:\s*absolute/);
        expect(waiting).toMatch(/grid-area:\s*main/);
        expect(waiting).toMatch(/max-width:\s*100%/);
        expect(waiting).toMatch(/z-index:\s*var\(--chat-z-panel\)/);
        expect(waiting).toMatch(/transform:\s*translateX\(var\(--chat-rise-sheet\)\)/);
        expect(waiting + shown).not.toMatch(/opacity/);
        expect(shown).toMatch(/box-shadow:[^;]*var\(--chat-shadow-pop\)/);
        expect(reducedMotionTokens()).toMatch(/--chat-rise-sheet:\s*0%;/);
    });

    // One panel gives way to the next at once: nothing in the column fades out, and only what
    // comes in under the new one's head fades in. The browser's swap test reads it frame by frame.
    test("holds one panel at a time, the next one's content alone fading in", async () => {
        const source = readFileSync(join(__dirname, "../../../../src/Communication/Chat/ChatShell/frame.partial.obs"), "utf8");
        const host = readFileSync(join(__dirname, "../../../../src/Communication/Chat/ChatShell/ui/panelHost.partial.obs"), "utf8");
        expect(source.slice(source.indexOf("<aside ref=\"panelElement\""), source.indexOf("</aside>"))).not.toMatch(/<Transition\b/);
        expect(host).toMatch(/\.chat-panel-body,\s*\.chat-panel > :slotted\(\*\) \{\s*animation: chat-fade-in var\(--chat-d-swap\)/);

        const w = await mountBlock(1200, true);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        await settle();

        expect(w.findAll("[data-testid='frame-panel'] [data-testid='panel-host']")).toHaveLength(1);
        expect(document.activeElement).toBe(w.get("[data-testid='members-filter']").element);
    });

    // Activity's tabs are one radio group: an arrow chooses the next tab and focus moves with the
    // choice, staying on it as the list under it changes.
    test("keeps focus on Activity's tab an arrow chose as its list gives way to the next", async () => {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='activity-tab'][data-value='mentions']").element);

        await w.get("[data-testid='activity-tab'][data-value='mentions']").trigger("keydown", { key: "ArrowRight" });
        await fadeOut();

        const chosen = w.get("[data-testid='activity-tab'][aria-checked='true']");
        expect(chosen.attributes("data-value")).toBe("threads");
        expect(document.activeElement).toBe(chosen.element);
    });

    // One sliding pill: Activity's Segmented stays through a change of tab, so its pill
    // slides to the tab chosen as the list under it changes.
    test("keeps one Activity Segmented through a change of tab, its pill sliding to the tab chosen", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
        const pill = w.get("[data-testid='frame-panel'] .chat-seg-pill").element as HTMLElement;
        expect(pill.style.getPropertyValue("--chat-seg-i")).toBe("0");
        // One head, Activity, over the switch: the tab says which list, so the list has no title or line of its own.
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Activity");
        expect(w.find("[data-testid='frame-panel'] [data-testid='panel-subtitle']").exists()).toBe(false);

        await w.get("[data-testid='activity-tab'][data-value='threads']").trigger("click");
        await settle();

        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Activity");
        expect(w.find("[data-testid='frame-panel'] [data-testid='panel-subtitle']").exists()).toBe(false);
        expect(w.findAll("[data-testid='frame-panel'] .chat-seg-pill")).toHaveLength(1);
        expect(w.get("[data-testid='frame-panel'] .chat-seg-pill").element).toBe(pill);
        expect(pill.style.getPropertyValue("--chat-seg-i")).toBe("1");
    });

    test("draws its dividing line only while open, so the closed column is 0px wide", () => {
        const rules = frameRules();
        const closedOrAlways = rules.filter(r => /\.chat-frame-panel\s*$/.test(r.selector) && !r.selector.includes("data-panel-open=\"true\"") && !r.selector.includes("data-phone"));

        expect(closedOrAlways.some(r => /(border|padding)-left:\s*1px/.test(r.body))).toBe(false);
        expect(rules.some(r => r.selector === ".chat-frame[data-panel-open=\"true\"] .chat-frame-panel" && /padding-left:\s*1px;[^}]*var\(--chat-line\)/.test(r.body))).toBe(true);
    });

    test("opens from the header's Threads button on a wide block, for the open conversation", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        const threadsButton = w.get("[data-testid='header-threads']");
        expect(threadsButton.attributes("aria-label")).toBe("Threads in Worship Team");
        expect(threadsButton.attributes("aria-expanded")).toBe("false");
        expect(panelOpen(w)).toBe("false");
        expect(isPaneHidden(w, "frame-panel")).toBe(true);

        await threadsButton.trigger("click");
        await settle();

        expect(panelOpen(w)).toBe("true");
        expect(isPaneHidden(w, "frame-panel")).toBe(false);
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Threads");
        expect(w.get("[data-testid='header-threads']").attributes("aria-expanded")).toBe("true");
        const openList = (mockShell!.threads as { openList: jest.Mock }).openList;
        expect(openList).toHaveBeenCalledTimes(1);
        expect(openList.mock.calls[0][0]).toBe(team.channel_id);
    });

    test("closes to nothing from the panel's X", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        await w.get("[data-testid='panel-close']").trigger("click");
        await settle();

        expect(panelOpen(w)).toBe("false");
        expect(isPaneHidden(w, "frame-panel")).toBe(true);
        expect(w.get("[data-testid='header-threads']").attributes("aria-expanded")).toBe("false");
    });

    // Activity's tabs are a Segmented in the shown list's top: it opens again on the tab last
    // chosen while no mention waits, with focus on that tab.
    test("Activity opens again on the tab last chosen, with focus on it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
        await w.get("[data-testid='activity-tab'][data-value='threads']").trigger("click");
        await settle();
        await w.get("[data-testid='panel-close']").trigger("click");
        await settle();

        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();

        const selected = w.get("[data-testid='activity-tab'][aria-checked='true']");
        expect(selected.attributes("data-value")).toBe("threads");
        expect(selected.text()).toBe("Threads");
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Activity");
        expect(document.activeElement).toBe(selected.element);
    });

    test("gives focus back to the header button that opened it when its X closes it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        await w.get("[data-testid='panel-close']").trigger("click");
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='header-threads']").element);
    });

    test("closes again from the header button that opened it, letting its list go", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        expect(panelOpen(w)).toBe("false");
        expect((mockShell!.threads as { closeList: jest.Mock }).closeList).toHaveBeenCalledTimes(1);
    });

    test("keeps drawing a closed panel while the column narrows, then lets it go", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        await w.get("[data-testid='panel-close']").trigger("click");
        await settle();

        expect(panelOpen(w)).toBe("false");
        expect(w.find("[data-testid='frame-panel'] [data-testid='panel-title']").exists()).toBe(true);

        // jsdom has no token sheet, so the column's close takes the design's 300ms fallback.
        await new Promise(resolve => setTimeout(resolve, 350));
        await settle();

        expect(w.find("[data-testid='frame-panel'] [data-testid='panel-title']").exists()).toBe(false);
    });

    test("lets an open list go when a thread pill opens a thread in its place, with no way back to it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();

        expect((mockShell!.threads as { closeList: jest.Mock }).closeList).toHaveBeenCalledTimes(1);
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
        expect(w.find("[data-testid='frame-panel'] [data-testid='panel-back']").exists()).toBe(false);
    });

    test("on a phone, Threads is in the header's overflow menu, not a button of its own", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);

        expect(w.find("[data-testid='header-threads']").exists()).toBe(false);

        await w.get("[data-testid='header-more'] button").trigger("click");
        await settle();
        const items = Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']"));
        expect(items.map(i => i.textContent?.trim())).toContain("Threads in Worship Team");
    });

    test("on a phone, the panel is the third pane, left by its back chevron", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);

        await w.get("[data-testid='header-more'] button").trigger("click");
        await settle();
        Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).find(i => i.textContent?.trim() === "Threads in Worship Team")!.click();
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");
        expect(isPaneHidden(w, "frame-sidebar")).toBe(true);
        expect(isPaneHidden(w, "frame-main")).toBe(true);
        expect(isPaneHidden(w, "frame-panel")).toBe(false);
        expect(w.find("[data-testid='panel-close']").exists()).toBe(false);

        const back = w.get("[data-testid='panel-back']");
        expect(back.attributes("aria-label")).toBe("Back");
        await back.trigger("click");
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(isPaneHidden(w, "frame-main")).toBe(false);
        expect(isPaneHidden(w, "frame-panel")).toBe(true);
    });
});

// Each change of what the frame shows (a panel for another, Activity's tab, the sidebar laid over
// the conversation, a phone's pane) puts focus where the move asked, else leaves it where it is
// while that is still drawn, else gives it to the start of the column that last held it. What is
// fading out is out of reach from its first frame, so focus is never in it, and every cell keeps
// Vue's real Transition, which holds a leaving part on the page through its fade.
describe("focus as the frame changes what it shows", () => {
    const choir: SidebarRow = sidebarRow({ channel_id: "c0000021-0000-4000-8000-000000000000", name: "Choir" });

    /** Anna as chat_list_members answers her, exactly its keys. */
    const annaMember = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Anna", last_name: "Kim", avatar_url: null, is_leader: false, details: { badge_keys: [] }, can_message: true };

    /** Whether an element is in a part out of reach: inert, or hidden from a screen reader. */
    function isOutOfReach(element: Element | null): boolean {
        return !!element?.closest("[inert], [aria-hidden='true']");
    }

    /** Focuses a control and presses it, as Enter on it does. */
    async function press(w: VueWrapper, selector: string): Promise<void> {
        const control = w.get(selector);
        (control.element as HTMLElement).focus();
        await control.trigger("click");
        await settle();
    }

    /** A block over the team, Members offered by its facts, its feed holding a root with replies. */
    async function openTeam(width = 1200): Promise<VueWrapper> {
        const w = await mountBlock(width, true);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        return w;
    }

    /** The threads list holding the team's root as its one row. */
    async function holdThreadRow(): Promise<void> {
        const root = timelineOf(team.channel_id).messages[0];
        (mockShell!.threads as { state: { list: { rows: unknown[] } } }).state.list.rows = [{
            channel_id: team.channel_id, root, reply_count: 2, last_reply_at: root.created_at, last_reply_id: 42,
            participant_count: 2, following: true, has_unread: false, mention_count: 0
        }];
        await settle();
    }

    test("Activity to Members: Activity's tabs are out of reach as they fade, and the members filter has focus", async () => {
        const w = await openTeam();
        await press(w, "[data-testid='sidebar-activity']");
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='activity-tab'][data-value='mentions']").element);

        await press(w, "[data-testid='frame-main'] [data-testid='header-members']");

        expect(w.get("[data-testid='frame-panel'] .chat-frame-activity").attributes("inert")).toBeDefined();
        expect(isOutOfReach(document.activeElement)).toBe(false);
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='members-filter']").element);
    });

    test("Activity to the conversation's Threads: the panel's start has focus", async () => {
        const w = await openTeam();
        await press(w, "[data-testid='sidebar-activity']");
        await fadeOut();

        await press(w, "[data-testid='header-threads']");
        expect(isOutOfReach(document.activeElement)).toBe(false);
        await fadeOut();

        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Threads");
        expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='panel-close']").element);
    });

    test("Members to Activity: the Mentions tab has focus", async () => {
        const w = await openTeam();
        await press(w, "[data-testid='frame-main'] [data-testid='header-members']");
        await fadeOut();

        await press(w, "[data-testid='sidebar-activity']");
        await fadeOut();

        expect(document.activeElement).toBe(w.get("[data-testid='activity-tab'][data-value='mentions']").element);
    });

    test("a Mentions row to its thread and Back: the reply composer, then the row opened", async () => {
        const w = await openTeam();
        (mockShell!.mentions as { state: { inbox: { rows: MentionRow[] } } }).state.inbox.rows = [{ channel_id: team.channel_id, parent_id: 40, message: storedMessage(41, { parent_id: 40 }) }];
        await press(w, "[data-testid='sidebar-activity']");
        await fadeOut();

        await press(w, "[data-testid='mention-row-open']");
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='composer-input']").element);

        await press(w, "[data-testid='frame-panel'] [data-testid='panel-back']");
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='mention-row-open']").element);
    });

    test("a Threads row to its drawer and Back: the reply composer, then the row", async () => {
        const w = await openTeam();
        await press(w, "[data-testid='header-threads']");
        await holdThreadRow();
        await fadeOut();

        await press(w, "[data-testid='thread-row-open'][data-root-id='40']");
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='composer-input']").element);

        await press(w, "[data-testid='frame-panel'] [data-testid='panel-back']");
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='thread-row-open'][data-root-id='40']").element);
    });

    test("Members' X gives focus back to the header's Members", async () => {
        const w = await openTeam();
        await press(w, "[data-testid='frame-main'] [data-testid='header-members']");
        await fadeOut();

        await press(w, "[data-testid='frame-panel'] [data-testid='panel-close']");
        await fadeOut();

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='header-members']").element);
    });

    // A room change re-reads Members for the room now open, taking its rows away, and closes a
    // thread of the room left: focus that was on what went goes to the start of its column, and
    // with the column closed, to the conversation's title. The drawer going also takes its message
    // box, whose fade sits in a plain element under its teleport: without it, Vue throws here.
    test("a room change gives focus on a member row to the filter, and focus in the drawer to the title", async () => {
        const w = await openTeam();
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(choir);
        roomsOf().state.facts[choir.channel_id] = roomFacts({ channel_id: choir.channel_id, name: "Choir", member_count: 30 });
        const members = mockShell!.members as { state: { channelId: string | null, rows: unknown[] }, open: jest.Mock };
        await press(w, "[data-testid='frame-main'] [data-testid='header-members']");
        members.state.rows = [annaMember];
        await fadeOut();
        (w.get("[data-testid='members-panel'] [data-testid='member-who']").element as HTMLElement).focus();
        members.open.mockImplementation(async (channelId: string) => {
            members.state.channelId = channelId;
            members.state.rows = [];
        });

        await (mockShell!.selectChannel as jest.Mock)(choir.channel_id);
        await settle();
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='members-filter']").element);

        timelineOf(choir.channel_id).messages.push(storedMessage(50, { reply_count: 1, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        await press(w, "[data-testid='frame-main'] [data-testid='thread-summary']");
        await fadeOut();
        (w.get("[data-testid='frame-panel'] [data-testid='composer-input']").element as HTMLElement).focus();

        await (mockShell!.selectChannel as jest.Mock)(team.channel_id);
        await settle();
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-focus-stop='header']").element);
    });

    // Focus the person moves to the page is theirs: a change they did not make leaves it there.
    test("a room change leaves focus on the page where the person clicked out of a member row", async () => {
        const w = await openTeam();
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(choir);
        roomsOf().state.facts[choir.channel_id] = roomFacts({ channel_id: choir.channel_id, name: "Choir", member_count: 30 });
        const members = mockShell!.members as { state: { channelId: string | null, rows: unknown[] }, open: jest.Mock };
        await press(w, "[data-testid='frame-main'] [data-testid='header-members']");
        members.state.rows = [annaMember];
        await fadeOut();
        const row = w.get("[data-testid='members-panel'] [data-testid='member-who']").element as HTMLElement;
        row.focus();
        row.blur();
        expect(document.activeElement).toBe(document.body);
        members.open.mockImplementation(async (channelId: string) => {
            members.state.channelId = channelId;
            members.state.rows = [];
        });

        await (mockShell!.selectChannel as jest.Mock)(choir.channel_id);
        await settle();
        await fadeOut();
        expect(document.activeElement).toBe(document.body);
    });

    // Focus lost because its element was removed is not the person's move, and still falls back.
    test("a room change still gives focus to the filter when the focused member row is removed", async () => {
        const w = await openTeam();
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(choir);
        roomsOf().state.facts[choir.channel_id] = roomFacts({ channel_id: choir.channel_id, name: "Choir", member_count: 30 });
        const members = mockShell!.members as { state: { channelId: string | null, rows: unknown[] }, open: jest.Mock };
        await press(w, "[data-testid='frame-main'] [data-testid='header-members']");
        members.state.rows = [annaMember];
        await fadeOut();
        (w.get("[data-testid='members-panel'] [data-testid='member-who']").element as HTMLElement).focus();
        members.open.mockImplementation(async (channelId: string) => {
            members.state.channelId = channelId;
            members.state.rows = [];
        });

        await (mockShell!.selectChannel as jest.Mock)(choir.channel_id);
        await settle();
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='members-filter']").element);
    });

    type Shown = "closed" | "activity-mentions" | "activity-threads" | "threads" | "members" | "thread";

    const everyShown: Shown[] = ["closed", "activity-mentions", "activity-threads", "threads", "members", "thread"];

    /** The move a person makes from what the column shows to what it is to show, by its control. */
    async function show(w: VueWrapper, from: Shown, to: Shown): Promise<void> {
        const mentions = mockShell!.mentions as { state: { hasDot: boolean } };
        if (to === "closed") {
            await press(w, "[data-testid='frame-panel'] [data-testid='panel-close']");
        }
        else if (to === "activity-mentions" && from === "activity-threads") {
            await press(w, "[data-testid='activity-tab'][data-value='mentions']");
        }
        else if (to === "activity-threads" && from === "activity-mentions") {
            await press(w, "[data-testid='activity-tab'][data-value='threads']");
        }
        else if (to === "activity-mentions" || to === "activity-threads") {
            // a mention waiting opens Activity on Mentions; else it opens on Threads, the tab last chosen
            mentions.state.hasDot = to === "activity-mentions";
            await press(w, "[data-testid='sidebar-activity']");
            mentions.state.hasDot = false;
        }
        else if (to === "threads") {
            await press(w, "[data-testid='header-threads']");
        }
        else if (to === "members") {
            await press(w, "[data-testid='frame-main'] [data-testid='header-members']");
        }
        else {
            await press(w, "[data-testid='frame-main'] [data-testid='thread-summary']");
        }
    }

    test.each(everyShown.flatMap(from => everyShown.filter(to => to !== from).map(to => [from, to])))("from %s to %s, focus is never in what fades out and is drawn in the frame after", async (from, to) => {
        const w = await openTeam();
        // Activity's Threads is the tab last chosen, so Activity opens there unless a mention waits
        await show(w, "closed", "activity-threads");
        await show(w, "activity-threads", "closed");
        await fadeOut();
        if (from !== "closed") {
            await show(w, "closed", from as Shown);
            await fadeOut();
        }

        await show(w, from as Shown, to as Shown);

        expect(isOutOfReach(document.activeElement)).toBe(false);
        await fadeOut();
        expect(w.get("[data-testid='chat-frame']").element.contains(document.activeElement)).toBe(true);
        expect(isOutOfReach(document.activeElement)).toBe(false);
    });

    // The panel laid over the conversation leaves the sidebar in reach: a room chosen there, New
    // message and Browse all take the panel's place, and Escape in the panel closes it.
    test.each([
        ["another conversation", `[data-testid='channel-row'][data-channel-id='${dmAnna.channel_id}']`],
        ["New message", "[data-testid='new-message']"],
        ["Browse", "[data-testid='sidebar-browse']"]
    ])("at 1024, %s chosen beside the panel laid over the conversation closes it, the conversation out of view until then", async (_what, row) => {
        const w = await openTeam(1024);
        await press(w, "[data-testid='frame-main'] [data-testid='header-members']");
        expect(isPaneHidden(w, "frame-main")).toBe(true);
        expect((mockShell!.state as { hiddenPanes: { conversation: boolean } }).hiddenPanes.conversation).toBe(true);

        await press(w, `[data-testid='frame-sidebar'] ${row}`);
        await fadeOut();

        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(isPaneHidden(w, "frame-main")).toBe(false);
        expect(isOutOfReach(document.activeElement)).toBe(false);
    });

    // The panel leaves the start of a line showing at most, so what arrives under it is not read, at
    // any width it lies over; beside the conversation it covers nothing.
    test("a panel laid over the conversation takes it out of view until it closes, and one beside it does not", async () => {
        const w = await openTeam(1024);
        const isHidden = (): boolean => (mockShell!.state as { hiddenPanes: { conversation: boolean } }).hiddenPanes.conversation;
        expect(isHidden()).toBe(false);

        await press(w, "[data-testid='sidebar-activity']");
        for (const [width, hidden] of [[680, true], [1024, true], [1167, true], [1168, false], [1024, true]] as const) {
            FakeResizeObserver.resize(width);
            await settle();
            expect({ width, hidden: isHidden() }).toEqual({ width, hidden });
        }

        await w.get("[data-testid='scrim']").trigger("pointerdown");
        await press(w, "[data-testid='scrim']");
        expect(isHidden()).toBe(false);
    });

    // A full view stands in the conversation's place, so the panel lies over it as over a conversation.
    test.each([["Browse", "sidebar-browse", "directory"], ["New message", "new-message", "newdm"]])("at 1024, Activity over %s lies in front of it with its shade, and the view comes back as it closes or is asked for again", async (_what, button, kind) => {
        const w = await openTeam(1024);
        const frame = w.get("[data-testid='chat-frame']");
        for (const back of ["scrim", button]) {
            await press(w, `[data-testid='${button}']`);
            await press(w, "[data-testid='sidebar-activity']");
            await fadeOut();
            expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe(kind);
            expect(frame.find("[data-testid='scrim']").exists()).toBe(true);
            expect(isPaneHidden(w, "frame-main")).toBe(true);
            expect(w.get("[data-testid='frame-panel']").element.contains(document.activeElement)).toBe(true);

            if (back === "scrim") {
                await w.get("[data-testid='scrim']").trigger("pointerdown");
            }
            await press(w, `[data-testid='${back}']`);
            await fadeOut();
            expect(frame.attributes("data-panel-open")).toBe("false");
            expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe(kind);
            expect(isPaneHidden(w, "frame-main")).toBe(false);
            expect(isOutOfReach(document.activeElement)).toBe(false);
        }
    });

    test("at 1024, Escape closes the panel laid over the conversation, its shade fading out, with focus on the button that opened it", async () => {
        const w = await openTeam(1024);
        await press(w, "[data-testid='frame-main'] [data-testid='header-members']");
        document.activeElement!.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
        await settle();

        expect(w.get("[data-testid='scrim']").classes()).toContain("is-leaving");
        expect(document.activeElement).toBe(w.get("[data-testid='header-members']").element);
        await fadeOut();
        expect(w.find("[data-testid='scrim']").exists()).toBe(false);
    });

    // Nobody reached for what focus is given back to, so its tooltip stays away.
    test("Escape from Activity gives focus back to its button without the button's tooltip", async () => {
        const w = await openTeam();
        await press(w, "[data-testid='sidebar-activity']");
        jest.useFakeTimers();
        try {
            document.activeElement!.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
            await nextTick();
            await nextTick();
            jest.advanceTimersByTime(2000);
            await nextTick();
        }
        finally {
            jest.useRealTimers();
        }

        expect(document.activeElement).toBe(w.get("[data-testid='sidebar-activity']").element);
        expect(document.querySelector("[role='tooltip']")).toBeNull();
    });

    test("on a phone, a row's conversation slides in with focus on its title", async () => {
        const w = await mountBlock(375, true);

        await press(w, `[data-testid='channel-row'][data-channel-id='${team.channel_id}']`);
        await fadeOut();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-focus-stop='header']").element);
    });

    test("on a phone, Activity to a thread and Back: the back chevron, then the row", async () => {
        const w = await openTeam(375);
        await press(w, "[data-testid='header-back']");
        await press(w, "[data-testid='sidebar-activity']");
        await press(w, "[data-testid='activity-tab'][data-value='threads']");
        await holdThreadRow();
        await fadeOut();

        await press(w, "[data-testid='thread-row-open'][data-root-id='40']");
        await fadeOut();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");
        expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='panel-back']").element);

        await press(w, "[data-testid='frame-panel'] [data-testid='panel-back']");
        await fadeOut();
        expect(document.activeElement).toBe(w.get("[data-testid='thread-row-open'][data-root-id='40']").element);
    });

    test("on a phone, Back to the list gives focus to the row of the conversation left", async () => {
        const w = await openTeam(375);

        await press(w, "[data-testid='header-back']");
        await fadeOut();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("list");
        expect(document.activeElement).toBe(w.get(`[data-testid='channel-row'][data-channel-id='${team.channel_id}']`).element);
    });
});

describe("the thread drawer", () => {
    // A thread pill, the "Replied to a thread" label over a reply and a row of the threads list
    // each open the thread drawer in the panel column at the thread's root, through
    // shell.threads.openThread(channelId, rootId). Closing it lets the thread go through
    // closeThread and returns focus to what opened it; one opened from the list goes back to the
    // list by its "Back to Threads" chevron, to the row that opened it.

    const threadsOf = (): Record<string, jest.Mock> => mockShell!.threads as Record<string, jest.Mock>;

    function panelOpen(w: VueWrapper): string | undefined {
        return w.get("[data-testid='chat-frame']").attributes("data-panel-open");
    }

    async function openWithRoot(w: VueWrapper, extra: TimelineMessage[] = []): Promise<void> {
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>), ...extra);
        await settle();
    }

    test("a hidden conversation keeps both boxes without a sidebar row, even when its facts fail", async () => {
        const hidden = "c0000099-0000-4000-8000-000000000000";
        const w = await mountBlock(1200);
        const getChannel = jest.fn().mockResolvedValue({ ok: false, error: { code: "rpc.transport", severity: "failed" } });
        const rooms = createRooms({
            getChannel,
            channels: mockShell!.channels as ReturnType<typeof createChannelStore>,
            activeChannelId: () => hidden,
            listDirectory: jest.fn(), openChannel: jest.fn(), reloadSidebar: jest.fn(),
            limits: () => ({ directory_page_size: 20 }), isCampusLimited: false,
            notify: jest.fn(), announce: jest.fn()
        });
        Object.assign(roomsOf(), rooms);
        timelineOf(hidden).messages.push(storedMessage(40, { reply_count: 1 }));
        await (mockShell!.selectChannel as jest.Mock)(hidden);
        await settle();
        await w.get("[data-testid='thread-summary']").trigger("click");
        await settle();

        function expectBothBoxes(): void {
            expect(w.find("[data-testid='frame-main'] [data-testid='composer-input']").exists()).toBe(true);
            expect(w.find("[data-testid='frame-panel'] [data-testid='composer-input']").exists()).toBe(true);
            expect(w.find("[data-testid='thread-follow']").exists()).toBe(true);
        }

        expectBothBoxes();
        await rooms.channelOpened(hidden);
        await settle();
        expect(getChannel).toHaveBeenCalledWith(hidden);
        expect(rooms.factsOf(hidden)).toBeNull();
        expectBothBoxes();
    });

    test("opens from a thread pill at its root, titled by the conversation, and closes back to the pill", async () => {
        const w = await mountBlock(1200);
        await openWithRoot(w);

        const pill = w.get("[data-testid='frame-main'] [data-testid='thread-summary']");
        // WebKit gives the containing row focus when the pointer presses the button.
        (w.get("[data-testid='frame-main'] [data-message-id='40']").element as HTMLElement).focus();
        await pill.trigger("click");
        await settle();

        expect(threadsOf().openThread).toHaveBeenCalledWith(team.channel_id, 40);
        expect(panelOpen(w)).toBe("true");
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-subtitle']").text()).toBe("Worship Team");

        await w.get("[data-testid='frame-panel'] [data-testid='panel-close']").trigger("click");
        await settle();

        expect(threadsOf().closeThread).toHaveBeenCalledTimes(1);
        expect(panelOpen(w)).toBe("false");
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='thread-summary']").element);
    });

    /**
     * Records every focus put from now on, with the options it was put with, so a cell can see
     * whether one would have scrolled what holds it.
     */
    function watchFocus(): { calls: Array<{ element: HTMLElement, options?: FocusOptions }>, stop: () => void } {
        const calls: Array<{ element: HTMLElement, options?: FocusOptions }> = [];
        const original = HTMLElement.prototype.focus;
        const spy = jest.spyOn(HTMLElement.prototype, "focus").mockImplementation(function (this: HTMLElement, options?: FocusOptions) {
            calls.push({ element: this, options });
            original.call(this, options);
        });
        return { calls, stop: () => spy.mockRestore() };
    }

    /** Opens the thread from the label over its reply 41, also sent to the conversation, focused first when a browser would. */
    async function openFromLabel(w: VueWrapper, isFocused: boolean): Promise<void> {
        await openWithRoot(w, [storedMessage(41, { parent_id: 40, shown_in_channel: true } as Partial<TimelineMessage>)]);
        const label = w.get("[data-testid='frame-main'] [data-testid='thread-reply-label']");
        if (isFocused) {
            (label.element as HTMLElement).focus();
        }
        await label.trigger("click");
        await settle();
        await settle();
        expect(panelOpen(w)).toBe("true");
    }

    /** Closes the drawer by its X or by Escape, recording each focus the close puts. */
    async function closeWatched(w: VueWrapper, how: "x" | "escape"): Promise<Array<{ element: HTMLElement, options?: FocusOptions }>> {
        const focus = watchFocus();
        try {
            const close = w.get("[data-testid='frame-panel'] [data-testid='panel-close']");
            await (how === "x" ? close.trigger("click") : close.trigger("keydown", { key: "Escape" }));
            await settle();
        }
        finally {
            focus.stop();
        }
        expect(panelOpen(w)).toBe("false");
        return focus.calls;
    }

    // A reply also sent to the conversation sits far below its root. Its label opened the thread,
    // so closing hands focus back to the label, where the reader is, and no focus the close puts
    // scrolls the feed: the conversation stays where it was rather than leaping back to the root.
    test.each(["x", "escape"] as const)("closes by %s from the \"Replied to a thread\" label back to that label, without scrolling the feed", async how => {
        mockThreadPages = { newest: [41, 42], older: [] };
        const w = await mountBlock(1200);
        await openFromLabel(w, true);

        const calls = await closeWatched(w, how);

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='thread-reply-label']").element);
        expect(calls.length).toBeGreaterThan(0);
        expect(calls.filter(call => call.options?.preventScroll !== true)).toEqual([]);
    });

    // A click that leaves focus where it was, as Safari's does on a button, names no opener: focus
    // goes to the root's pill, and still without scrolling the feed to a root far above.
    test("closes a thread whose opener took no focus to the root's pill, without scrolling the feed", async () => {
        mockThreadPages = { newest: [41, 42], older: [] };
        const w = await mountBlock(1200);
        await openFromLabel(w, false);

        const calls = await closeWatched(w, "x");

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-message-id='40'] [data-testid='thread-summary']").element);
        expect(calls.filter(call => call.options?.preventScroll !== true)).toEqual([]);
    });

    /** Puts an element at a height on the page, as a browser's layout would. */
    function placeAt(element: Element, top: number, bottom: number): void {
        element.getBoundingClientRect = (): DOMRect => ({ x: 0, y: top, top, left: 0, right: 600, bottom, width: 600, height: bottom - top, toJSON: () => ({}) }) as DOMRect;
    }

    // A thread opened from a list, a mention, a link or a push names no opener in the conversation.
    // Its root's pill scrolled far above what the feed shows would take focus out of sight, as the
    // close never scrolls, so focus goes to the conversation's title, which is always in view.
    test("closes a thread with no opener to the conversation's title when the root is out of the feed's view, without scrolling", async () => {
        mockThreadPages = { newest: [41, 42], older: [] };
        const w = await mountBlock(1200);
        await openFromLabel(w, false);
        placeAt(w.get("[data-testid='frame-main'] [data-chat-scroller]").element, 100, 700);
        const root = w.get("[data-testid='frame-main'] [data-message-id='40']").element;
        placeAt(root, -3000, -2900);
        placeAt(root.querySelector("[data-testid='thread-summary']")!, -2930, -2905);

        const calls = await closeWatched(w, "x");

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-focus-stop='header']").element);
        expect(calls.filter(call => call.options?.preventScroll !== true)).toEqual([]);
    });

    // The reader may scroll away from what opened the thread while it was open. The close never
    // scrolls, so an opener now out of the feed's view would take focus out of sight; focus goes
    // on down the order to the conversation's title.
    test("closes a thread to the title when its opener has been scrolled out of the feed's view", async () => {
        mockThreadPages = { newest: [41, 42], older: [] };
        const w = await mountBlock(1200);
        await openFromLabel(w, true);
        placeAt(w.get("[data-testid='frame-main'] [data-chat-scroller]").element, 100, 700);
        placeAt(w.get("[data-testid='frame-main'] [data-testid='thread-reply-label']").element, -2000, -1980);
        const root = w.get("[data-testid='frame-main'] [data-message-id='40']").element;
        placeAt(root, -3000, -2900);
        placeAt(root.querySelector("[data-testid='thread-summary']")!, -2930, -2905);

        await closeWatched(w, "x");

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-focus-stop='header']").element);
    });

    // The hover bar floats over the conversation from outside its column. Its Reply in thread on a
    // reply also sent to the conversation names that reply's row as the opener, which the close
    // gives focus back to, rather than the root's pill far above it.
    test("closes a thread opened by the bar's Reply in thread back to the row the bar was on", async () => {
        mockThreadPages = { newest: [41, 42], older: [] };
        const w = await mountBlock(1200, true);
        await openWithRoot(w, [storedMessage(41, { parent_id: 40, shown_in_channel: true } as Partial<TimelineMessage>)]);
        await w.get("[data-testid='frame-main'] [data-hot-id='41']").trigger("pointerover");
        await new Promise(resolve => setTimeout(resolve, 170));
        await settle();
        const reply = w.get("[data-testid='message-box'] [data-testid='action-bar'] button[aria-label='Reply in thread']").element as HTMLElement;
        reply.focus();
        reply.click();
        await settle();
        await settle();
        expect(panelOpen(w)).toBe("true");

        const calls = await closeWatched(w, "x");

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-message-id='41']").element);
        expect(calls.filter(call => call.options?.preventScroll !== true)).toEqual([]);
    });

    /** Whether the drawer flashes the reply, the one it landed on. */
    function isReplyFlashing(w: VueWrapper, id: number): boolean {
        return !!w.element.querySelector(`[data-testid='frame-panel'] [data-reply-id='${id}']`)?.classList.contains("is-flashing");
    }

    test("opens from the \"Replied to a thread\" label over a reply also sent to the conversation, landed on that reply", async () => {
        mockThreadPages = { newest: [41, 42], older: [] };
        const w = await mountBlock(1200);
        await openWithRoot(w, [storedMessage(41, { parent_id: 40, shown_in_channel: true } as Partial<TimelineMessage>)]);

        await w.get("[data-testid='frame-main'] [data-testid='thread-reply-label']").trigger("click");
        await settle();
        await settle();

        expect(threadsOf().openThread).toHaveBeenCalledWith(team.channel_id, 40);
        expect(panelOpen(w)).toBe("true");
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
        expect(isReplyFlashing(w, 41)).toBe(true);
    });

    // The thread the pill opened is where the reader is: the label over one of its replies lands on
    // the reply there without loading the thread again, and lands on it again when pressed again.
    test("lands from the \"Replied to a thread\" label in the thread already open, again each time it is pressed", async () => {
        mockThreadPages = { newest: [41, 42], older: [] };
        const w = await mountBlock(1200);
        await openWithRoot(w, [storedMessage(41, { parent_id: 40, shown_in_channel: true } as Partial<TimelineMessage>)]);
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        await settle();
        expect(threadsOf().openThread).toHaveBeenCalledTimes(1);
        expect(w.element.querySelectorAll("[data-testid='frame-panel'] .is-flashing")).toHaveLength(0);

        await w.get("[data-testid='frame-main'] [data-testid='thread-reply-label']").trigger("click");
        await settle();
        await settle();
        expect(isReplyFlashing(w, 41)).toBe(true);

        // the first flash plays out, as a browser ends it
        w.element.querySelector("[data-testid='frame-panel'] [data-reply-id='41']")!.dispatchEvent(Object.assign(new Event("animationend", { bubbles: true }), { animationName: "chat-cm-flash" }));
        await settle();
        expect(isReplyFlashing(w, 41)).toBe(false);

        await w.get("[data-testid='frame-main'] [data-testid='thread-reply-label']").trigger("click");
        await settle();
        await settle();
        expect(isReplyFlashing(w, 41)).toBe(true);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
    });

    // A reply also sent is a message of its thread, never a root: the bar's Reply in thread on it
    // opens the thread it belongs to, at the reply, as its label does, and never asks for a thread
    // rooted at the reply, which the server refuses as unreadable.
    test("opens from Reply in thread on a reply also sent to the conversation, at its own thread's root and landed on the reply", async () => {
        mockThreadPages = { newest: [41, 42], older: [] };
        const w = await mountBlock(1200, true);
        await openWithRoot(w, [storedMessage(41, { parent_id: 40, shown_in_channel: true } as Partial<TimelineMessage>)]);

        await w.get("[data-testid='frame-main'] [data-hot-id='41']").trigger("pointerover");
        await new Promise(resolve => setTimeout(resolve, 170));
        await settle();
        (w.get("[data-testid='message-box'] [data-testid='action-bar'] button[aria-label='Reply in thread']").element as HTMLElement).click();
        await settle();
        await settle();

        expect(threadsOf().openThread).toHaveBeenCalledTimes(1);
        expect(threadsOf().openThread).toHaveBeenCalledWith(team.channel_id, 40);
        expect(isReplyFlashing(w, 41)).toBe(true);
    });

    test("opens from Reply in thread on a root at that root, with no reply to land on", async () => {
        mockThreadPages = { newest: [41, 42], older: [] };
        const w = await mountBlock(1200, true);
        await openWithRoot(w);

        await w.get("[data-testid='frame-main'] [data-hot-id='40']").trigger("pointerover");
        await new Promise(resolve => setTimeout(resolve, 170));
        await settle();
        (w.get("[data-testid='message-box'] [data-testid='action-bar'] button[aria-label='Reply in thread']").element as HTMLElement).click();
        await settle();
        await settle();

        expect(threadsOf().openThread).toHaveBeenCalledWith(team.channel_id, 40);
        expect(w.element.querySelectorAll("[data-testid='frame-panel'] .is-flashing")).toHaveLength(0);
    });

    test("sends a reply to the root through the shell, as asked for the conversation", async () => {
        const w = await mountBlock(1200);
        await openWithRoot(w);
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();

        const input = w.get("[data-testid='frame-panel'] [data-testid='composer-input']");
        await w.get("[data-testid='frame-panel'] [data-testid='composer-also'] [role='switch']").trigger("click");
        typeText(input.element, "Count me in");
        await nextTick();
        await input.trigger("keydown", { key: "Enter" });

        expect(mockShell!.sendReply).toHaveBeenCalledWith(40, "Count me in", true);
    });

    test("opens from a row of the threads list with a way back to the list and the row", async () => {
        const w = await mountBlock(1200);
        await openWithRoot(w);
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        const root = timelineOf(team.channel_id).messages[0];
        (threadsOf().state as unknown as { list: { rows: unknown[] } }).list.rows = [{
            channel_id: team.channel_id, root, reply_count: 2, last_reply_at: root.created_at, last_reply_id: 42,
            participant_count: 2, following: true, has_unread: false, mention_count: 0
        }];
        await settle();

        await w.get("[data-testid='thread-row-open'][data-root-id='40']").trigger("click");
        await settle();

        expect(threadsOf().openThread).toHaveBeenCalledWith(team.channel_id, 40);
        const back = w.get("[data-testid='frame-panel'] [data-testid='panel-back']");
        expect(back.attributes("aria-label")).toBe("Back to Threads");

        await back.trigger("click");
        await settle();

        expect(threadsOf().closeThread).toHaveBeenCalledTimes(1);
        expect(panelOpen(w)).toBe("true");
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Threads");
        expect(document.activeElement).toBe(w.get("[data-testid='thread-row-open'][data-root-id='40']").element);
    });

    test("goes back from a thread opened on Activity's Threads to Activity still on Threads", async () => {
        const w = await mountBlock(1200);
        await openWithRoot(w);
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
        await w.get("[data-testid='activity-tab'][data-value='threads']").trigger("click");
        await settle();

        const root = timelineOf(team.channel_id).messages[0];
        (threadsOf().state as unknown as { list: { rows: unknown[] } }).list.rows = [{
            channel_id: team.channel_id, root, reply_count: 2, last_reply_at: root.created_at, last_reply_id: 42,
            participant_count: 2, following: true, has_unread: false, mention_count: 0
        }];
        await settle();
        await w.get("[data-testid='thread-row-open'][data-root-id='40']").trigger("click");
        await settle();
        const listCalls = threadsOf().openList.mock.calls.length;

        await w.get("[data-testid='frame-panel'] [data-testid='panel-back']").trigger("click");
        await settle();

        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Activity");
        expect(w.get("[data-testid='activity-tab'][aria-checked='true']").attributes("data-value")).toBe("threads");
        // the list is the one left, not fetched again on another tab
        expect(threadsOf().openList.mock.calls.length).toBe(listCalls);
    });

    /** Opens Activity on its Threads, every thread followed, over the team, holding one thread of the direct message with Anna. */
    async function openAllTabWithAnnasThread(w: VueWrapper): Promise<void> {
        await openWithRoot(w);
        if (w.find("[data-testid='header-back']").exists()) {
            await w.get("[data-testid='header-back']").trigger("click");
            await settle();
        }
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
        await w.get("[data-testid='activity-tab'][data-value='threads']").trigger("click");
        await settle();

        const root = storedMessage(70, { reply_count: 1 } as Partial<TimelineMessage>);
        timelineOf(dmAnna.channel_id).messages.push(root);
        const list = (threadsOf().state as unknown as { list: { tab: string, rows: unknown[] } }).list;
        list.tab = "all";
        list.rows = [{
            channel_id: dmAnna.channel_id, root, reply_count: 1, last_reply_at: root.created_at, last_reply_id: 71,
            participant_count: 2, following: true, has_unread: false, mention_count: 0
        }];
        await settle();
    }

    test("opens a thread of another conversation from Activity's Threads over that conversation, and goes back to them", async () => {
        const w = await mountBlock(1200);
        await openAllTabWithAnnasThread(w);

        await w.get("[data-testid='thread-row-open'][data-root-id='70']").trigger("click");
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenLastCalledWith(dmAnna.channel_id);
        expect((mockShell!.state as { activeChannelId: string }).activeChannelId).toBe(dmAnna.channel_id);
        expect(w.get("[data-testid='header-title']").text()).toContain("Anna Kim");
        expect(threadsOf().openThread).toHaveBeenCalledWith(dmAnna.channel_id, 70);
        expect(threadsOf().closeThread).not.toHaveBeenCalled();
        expect(panelOpen(w)).toBe("true");
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");

        await w.get("[data-testid='frame-panel'] [data-testid='panel-back']").trigger("click");
        await settle();

        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Activity");
        expect((threadsOf().state as unknown as { list: { tab: string } }).list.tab).toBe("all");
        expect(document.activeElement).toBe(w.get("[data-testid='thread-row-open'][data-root-id='70']").element);

        // The conversation behind the list is now Anna's, so the header's Threads lists hers.
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        expect(threadsOf().openList).toHaveBeenLastCalledWith(dmAnna.channel_id, "channel");
    });

    test("marks a private channel's row on Activity's Threads with its lock, as the sidebar does", async () => {
        const w = await mountBlock(1200);
        await openAllTabWithAnnasThread(w);
        const root = timelineOf(team.channel_id).messages[0];
        (threadsOf().state as unknown as { list: { rows: unknown[] } }).list.rows = [{
            channel_id: team.channel_id, root, reply_count: 2, last_reply_at: root.created_at, last_reply_id: 42,
            participant_count: 2, following: true, has_unread: false, mention_count: 0
        }];
        await settle();

        const sub = w.get("[data-testid='thread-row'] .chat-ls-sub");
        expect(team.is_public).toBe(false);
        // The same shape as the sidebar row's icon; only its size differs.
        const sidebarIcon = w.get(`[data-testid='channel-row'][data-channel-id='${team.channel_id}'] [data-testid='row-lock']`);
        expect(sub.get("svg").element.innerHTML).toBe(sidebarIcon.element.innerHTML);
    });

    test("on a phone, a thread of another conversation opened from Activity's Threads keeps the panel pane shown", async () => {
        const w = await mountBlock(390);
        await openAllTabWithAnnasThread(w);

        await w.get("[data-testid='thread-row-open'][data-root-id='70']").trigger("click");
        await settle();

        expect((mockShell!.state as { activeChannelId: string }).activeChannelId).toBe(dmAnna.channel_id);
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");
        expect(isPaneHidden(w, "frame-panel")).toBe(false);
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
    });

    test("on a phone, takes focus into the drawer at its back chevron when a pill opens it, never the composer", async () => {
        const w = await mountBlock(390);
        await openWithRoot(w);

        (w.get("[data-testid='frame-main'] [data-testid='thread-summary']").element as HTMLElement).focus();
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        await new Promise(resolve => setTimeout(resolve, 150));
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='panel-back']").element);
    });

    test("on a phone, takes focus into the drawer at its back chevron when a threads list row opens it", async () => {
        const w = await mountBlock(390);
        await openAllTabWithAnnasThread(w);

        (w.get("[data-testid='thread-row-open'][data-root-id='70']").element as HTMLElement).focus();
        await w.get("[data-testid='thread-row-open'][data-root-id='70']").trigger("click");
        await settle();
        await new Promise(resolve => setTimeout(resolve, 150));
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='panel-back']").element);
    });

    // Where focus goes as the drawer opens is the frame's to say, as for every panel: the reply
    // composer, and on a phone, where its keyboard would cover the thread, the back chevron.
    describe("focus on open", () => {
        /** Longer than a drawer took to open before the frame placed its focus. */
        async function afterOpen(): Promise<void> {
            await nextTick();
            await new Promise(resolve => setTimeout(resolve, 150));
            await nextTick();
        }

        test("goes to the reply composer on a wide block", async () => {
            const w = await mountBlock(1200);
            await openWithRoot(w);
            await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
            await afterOpen();

            expect(w.get("[data-testid='frame-panel']").find("[data-testid='later-clock']").exists()).toBe(false);
            expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='composer-input']").element);
        });

        // The drawer crossfades from one thread to the next, so the one going is still drawn, with
        // its own reply box, when focus is placed.
        test("goes to the reply composer of a second thread opened over the first", async () => {
            const w = await mountBlock(1200, true);
            await openWithRoot(w, [storedMessage(50, { reply_count: 1, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>)]);
            const pills = w.findAll("[data-testid='frame-main'] [data-testid='thread-summary']");
            for (const pill of pills) {
                // the press gives the pill focus, and what that draws is over before the click
                (pill.element as HTMLElement).focus();
                await settle();
                await pill.trigger("click");
                await afterOpen();
            }

            const boxes = w.findAll("[data-testid='frame-panel'] [data-testid='composer-input']").filter(box => !box.element.closest("[inert]"));
            expect(threadsOf().openThread).toHaveBeenLastCalledWith(team.channel_id, 50);
            expect(boxes).toHaveLength(1);
            expect(document.activeElement === boxes[0].element).toBe(true);
        });

        test("goes to the back chevron on a phone, never the composer, and the phone has no X", async () => {
            const w = await mountBlock(390);
            await openWithRoot(w);
            await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
            await afterOpen();

            expect(document.activeElement).not.toBe(w.get("[data-testid='frame-panel'] [data-testid='composer-input']").element);
            expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='panel-back']").element);
            expect(w.get("[data-testid='frame-panel'] [data-testid='panel-back']").attributes("aria-label")).toBe("Back");
            expect(w.find("[data-testid='frame-panel'] [data-testid='panel-close']").exists()).toBe(false);

            await w.get("[data-testid='frame-panel'] [data-testid='panel-back']").trigger("click");
            await settle();
            expect(threadsOf().closeThread).toHaveBeenCalledTimes(1);
        });
    });

    test("closes when another conversation is chosen in the sidebar", async () => {
        const w = await mountBlock(1200);
        await openWithRoot(w);
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();

        await openRow(w, dmAnna.channel_id);

        expect(threadsOf().closeThread).toHaveBeenCalledTimes(1);
        expect(panelOpen(w)).toBe("false");
    });

    test("leaves out the drawer's reply still on its way from the conversation", async () => {
        const w = await mountBlock(1200);
        await openWithRoot(w);
        const sending = { localId: "mine", channelId: team.channel_id, body: "On my way", status: "sending", errorCode: null, parentId: 40, isShownInChannel: false };
        (mockShell!.sender as { pending: () => unknown[] }).pending = () => [sending];
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();

        expect(w.findAll("[data-testid='frame-main'] [data-testid='pending-row']")).toHaveLength(0);
        expect(w.findAll("[data-testid='frame-panel'] [data-testid='pending-row']")).toHaveLength(1);
    });
});

describe("mentions", () => {
    // The sidebar's Activity opens the shell's inbox, shell.mentions, on its Mentions tab in the
    // panel column beside the conversation, or as the third pane on a phone. A row is opened through the shell's
    // jump, which lands a channel mention in its conversation through the frame's view and opens a
    // reply's thread through it, with a way back to the inbox. The composers' @ queries search
    // the people of the conversation they are in, from the room's sidebar row.

    type MentionsStandIn = Record<string, jest.Mock> & { state: { inbox: { rows: MentionRow[] }, hasDot: boolean, picker: { people: unknown[], isAllOffered: boolean } } };

    const mentionsOf = (): MentionsStandIn => mockShell!.mentions as MentionsStandIn;

    function panelTitle(w: VueWrapper): string {
        return w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text();
    }

    function mention(channelId: string, id: number, parentId: number | null = null): MentionRow {
        return { channel_id: channelId, parent_id: parentId, message: storedMessage(id, { parent_id: parentId }) };
    }

    async function openInbox(w: VueWrapper, rows: MentionRow[] = []): Promise<void> {
        mentionsOf().state.inbox.rows = rows;
        // a phone shows the list's head, where Activity is, only from the list
        if (w.find("[data-testid='header-back']").exists()) {
            await w.get("[data-testid='header-back']").trigger("click");
            await settle();
        }
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
    }

    test("the sidebar's Activity opens the inbox on Mentions beside the conversation and closes it again", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        await openInbox(w);

        expect(mentionsOf().openInbox).toHaveBeenCalledTimes(1);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
        expect(panelTitle(w)).toBe("Activity");
        expect(w.get("[data-testid='activity-tab'][aria-checked='true']").attributes("data-value")).toBe("mentions");
        expect(w.get("[data-testid='sidebar-activity']").attributes("aria-expanded")).toBe("true");
        expect(w.find("[data-testid='header-mentions']").exists()).toBe(false);

        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();

        expect(mentionsOf().closeInbox).toHaveBeenCalled();
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
    });

    test("on a phone, opened from the list's head, slides in with focus on its chosen tab and no tooltip", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);

        await openInbox(w);
        await new Promise(resolve => setTimeout(resolve, 700));
        await settle();

        expect(panelTitle(w)).toBe("Activity");
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");
        expect(document.activeElement).toBe(w.get("[data-testid='activity-tab'][data-value='mentions']").element);
        expect(Array.from(document.querySelectorAll("[role='tooltip']")).map(tip => tip.textContent?.trim())).toEqual([]);
    });

    test("the sidebar's Activity shows the shell's dot, and the header none", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        expect(w.find("[data-testid='sidebar-activity-dot']").exists()).toBe(false);

        mentionsOf().state.hasDot = true;
        await settle();

        expect(w.find("[data-testid='sidebar-activity-dot']").exists()).toBe(true);
        expect(w.find("[data-testid='header-mentions-dot']").exists()).toBe(false);
    });

    test("while a mention waits, Activity opens on Mentions whatever tab was last chosen", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await openInbox(w);
        await w.get("[data-testid='activity-tab'][data-value='threads']").trigger("click");
        await settle();
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();

        mentionsOf().state.hasDot = true;
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();

        expect(panelTitle(w)).toBe("Activity");
        expect((mockShell!.threads as { openList: jest.Mock }).openList).toHaveBeenCalledWith(expect.anything(), "all");
    });

    test("the threads list takes the inbox's place, letting the inbox go", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await openInbox(w);

        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        expect(mentionsOf().closeInbox).toHaveBeenCalled();
        expect(panelTitle(w)).toBe("Threads");
    });

    test("a channel mention's row lands on the message in its conversation, the inbox staying beside it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(dmAnna.channel_id).messages.push(storedMessage(30));
        const row = mention(dmAnna.channel_id, 30);
        await openInbox(w, [row]);

        await w.get("[data-testid='mention-row-open']").trigger("click");
        await settle();

        expect(mentionsOf().jump).toHaveBeenCalledWith(row);
        expect((mockShell!.state as { activeChannelId: string }).activeChannelId).toBe(dmAnna.channel_id);
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(30);
        expect(panelTitle(w)).toBe("Activity");
    });

    test("on a phone, a channel mention's row closes the inbox and shows the conversation", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        timelineOf(dmAnna.channel_id).messages.push(storedMessage(30));
        await openInbox(w, [mention(dmAnna.channel_id, 30)]);
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");

        await w.get("[data-testid='mention-row-open']").trigger("click");
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(30);
    });

    // On a tablet the inbox is laid over the conversation as a sheet, so the message the row
    // lands on would be beneath it, out of sight: the sheet gives way to the landing.
    test("on a tablet, a channel mention's row closes the inbox laid over the conversation and shows the conversation", async () => {
        const w = await mountBlock(712);
        await openRow(w, team.channel_id);
        timelineOf(dmAnna.channel_id).messages.push(storedMessage(30));
        await openInbox(w, [mention(dmAnna.channel_id, 30)]);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-over")).toBe("true");

        await w.get("[data-testid='mention-row-open']").trigger("click");
        await settle();

        const frame = w.get("[data-testid='chat-frame']");
        expect(frame.attributes("data-panel-open")).toBe("false");
        expect(frame.find("[data-testid='scrim']").exists()).toBe(false);
        expect(isPaneHidden(w, "frame-main")).toBe(false);
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(30);
    });

    // The row pressed is in Activity, which the conversation the jump brought forward now covers,
    // out of reach, so focus goes to the conversation's title, as a sidebar row's open gives it. A
    // message the jump lands on takes focus itself; this one is not in the conversation's pages.
    test("on a phone, a channel mention's row gives focus to the conversation it shows, not the list behind it", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        await openInbox(w, [mention(dmAnna.channel_id, 30)]);

        await w.get("[data-testid='mention-row-open']").trigger("click");
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(document.activeElement?.closest("[inert]")).toBeNull();
        expect(document.activeElement).toBe(w.get("[data-testid='header-details']").element);
    });

    test("a reply's row opens its thread with a way back to the inbox and the row", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await openInbox(w, [mention(team.channel_id, 41, 40)]);

        await w.get("[data-testid='mention-row-open']").trigger("click");
        await settle();

        const threads = mockShell!.threads as Record<string, jest.Mock>;
        expect(threads.openThread).toHaveBeenCalledWith(team.channel_id, 40);
        expect(mentionsOf().threadOpened).toHaveBeenCalledWith(team.channel_id, 40);
        expect(panelTitle(w)).toBe("Thread");
        const back = w.get("[data-testid='frame-panel'] [data-testid='panel-back']");
        expect(back.attributes("aria-label")).toBe("Back to Activity");

        await back.trigger("click");
        await settle();

        expect(threads.closeThread).toHaveBeenCalledTimes(1);
        expect(mentionsOf().closeInbox).not.toHaveBeenCalled();
        expect(panelTitle(w)).toBe("Activity");
        expect(document.activeElement).toBe(w.get("[data-testid='mention-row-open']").element);
    });

    test("a thread opened from the conversation tells the mentions, so its replies stop lighting the dot", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();

        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();

        expect(mentionsOf().threadOpened).toHaveBeenCalledWith(team.channel_id, 40);
    });

    test("the composer's @ query searches the conversation's people from its row, and its end closes the search", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        mentionsOf().state.picker.isAllOffered = true;
        await settle();

        const composer = w.findComponent(ComposerComponent);
        expect(composer.props("mentionSource")).toEqual({ canMention: true, people: [], isAllOffered: true });

        composer.vm.$emit("mentionQuery", "an");
        expect(mentionsOf().search).toHaveBeenCalledWith(team, "an");

        composer.vm.$emit("mentionQuery", null);
        expect(mentionsOf().closeSearch).toHaveBeenCalledTimes(1);
    });

    test("the composer's picker is told while its answer is on its way, so it draws nothing stale", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        Object.assign(mentionsOf().state.picker, { isAwaitingAnswer: true, isAwaitingFirstAnswer: true });
        await settle();

        const composer = w.findComponent(ComposerComponent);
        expect(composer.props("mentionSource")).toEqual(expect.objectContaining({ isAwaitingAnswer: true, isAwaitingFirstAnswer: true }));

        Object.assign(mentionsOf().state.picker, { isAwaitingAnswer: false, isAwaitingFirstAnswer: false });
        await settle();
        expect(composer.props("mentionSource")).toEqual(expect.objectContaining({ isAwaitingAnswer: false, isAwaitingFirstAnswer: false }));
    });

    test("the thread's reply composer searches the people of the thread's conversation", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();

        // the reply composer the block fills the drawer's foot with
        const reply = w.findComponent(ThreadDrawerComponent).findComponent(ComposerComponent);
        expect(reply.props("mentionSource")).toEqual({ canMention: true, people: [], isAllOffered: false });

        reply.vm.$emit("mentionQuery", "b");
        expect(mentionsOf().search).toHaveBeenCalledWith(team, "b");
    });

    test("a composer taking focus warms the @ picker's people of its conversation", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();

        w.findComponent(ComposerComponent).vm.$emit("focus");
        expect(mentionsOf().warm).toHaveBeenCalledWith(team);

        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        mentionsOf().warm.mockClear();
        w.findComponent(ThreadDrawerComponent).findComponent(ComposerComponent).vm.$emit("focus");
        expect(mentionsOf().warm).toHaveBeenCalledWith(team);
    });
});

// Following shows as the bell itself, so nothing more is said; an unfollow that lands says what it
// means, as a notify mode's toast does, and a refusal is drawn beside the drawer's bell.
describe("following a thread", () => {
    const threadsOf = () => mockShell!.threads as { follow: jest.Mock, state: { followError: unknown, thread: { following: boolean } } };

    async function openDrawer(): Promise<VueWrapper> {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        return w;
    }

    // The drawer waits on its loader to know when a page is in, so a page too short to fill it
    // asks again; it can only wait on the thread's own loader, never on a fire-and-forget event.
    test("the drawer loads older replies through the thread's own loader, and waits on it", async () => {
        const w = await openDrawer();
        const loadOlder = w.findComponent(ThreadDrawerComponent).props("loadOlder") as (() => Promise<void>) | null;

        expect(typeof loadOlder).toBe("function");
        const asked = loadOlder!();
        expect(threadsOf().loadOlderReplies).toHaveBeenCalledTimes(1);
        expect(asked).toBeInstanceOf(Promise);
    });

    test.each(["authz.leaders_only", "rpc.read_only"])("a member can follow and unfollow while posting is closed by %s", async code => {
        const w = await openDrawer();
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(0, 1, { ...team, can_post: false, can_post_code: code });
        await settle();

        const panel = w.get("[data-testid='frame-panel']");
        expect(panel.find("[data-testid='composer-locked']").exists()).toBe(true);
        expect(panel.find("[data-testid='thread-follow']").exists()).toBe(true);
        await panel.get("[data-testid='thread-follow']").trigger("click");
        expect(threadsOf().follow).toHaveBeenCalledWith(40, true);
        threadsOf().state.thread.following = true;
        await settle();
        await panel.get("[data-testid='thread-follow']").trigger("click");
        expect(threadsOf().follow).toHaveBeenLastCalledWith(40, false);
    });

    test("a follow that lands shows no toast, and an unfollow that lands says what it means", async () => {
        const w = await openDrawer();

        w.findComponent(ThreadDrawerComponent).vm.$emit("follow", true);
        await settle();
        expect(threadsOf().follow).toHaveBeenCalledWith(40, true);
        expect(w.text()).not.toContain("Following this thread");

        w.findComponent(ThreadDrawerComponent).vm.$emit("follow", false);
        await settle();
        expect(w.text()).toContain("You won't be notified about new replies");
    });

    // The drawer's own thread row answers, as the choice is changed beside it.
    test("Follow says a conversation at Off notifies nobody, and at once when that changes", async () => {
        const w = await openDrawer();
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        const described = (): string => document.getElementById(w.get("[data-testid='frame-panel'] [data-testid='thread-follow']").attributes("aria-describedby") ?? "")?.textContent?.trim() ?? "";

        expect(described()).toBe("Follow to be notified about every reply.");

        rows.splice(0, 1, { ...team, notify_mode: "silent" });
        await settle();
        expect(described()).toBe("Notifications off for this channel.");

        rows.splice(0, 1, { ...team, notify_mode: "mentions" });
        await settle();
        expect(described()).toBe("Follow to be notified about every reply.");
    });

    test("the drawer is handed its own thread's refusal only", async () => {
        const w = await openDrawer();

        threadsOf().state.followError = { rootId: 99, isFollowing: false, failure: { alone: "No.", besideRetry: "No.", canRetry: true } };
        await settle();
        expect(w.findComponent(ThreadDrawerComponent).props("followError")).toBeNull();

        threadsOf().state.followError = { rootId: 40, isFollowing: false, failure: { alone: "No.", besideRetry: "No.", canRetry: true } };
        await settle();
        expect(w.findComponent(ThreadDrawerComponent).props("followError")).toEqual({ rootId: 40, isFollowing: false, failure: { alone: "No.", besideRetry: "No.", canRetry: true } });
    });

    // A refusal is said once, where it was made: the list the drawer goes back to leaves it unsaid.
    test("the list the drawer goes back to does not say the drawer's refusal again, and says its other rows'", async () => {
        const w = await openDrawer();
        threadsOf().state.followError = { rootId: 40, isFollowing: false, failure: { alone: "No.", besideRetry: "No.", canRetry: true } };
        await settle();

        w.findComponent(ThreadDrawerComponent).vm.$emit("back");
        await settle();
        expect(w.findComponent(ThreadsPanelComponent).props("followError")).toBeNull();

        threadsOf().state.followError = { rootId: 99, isFollowing: true, failure: { alone: "Not now.", besideRetry: "Not now.", canRetry: true } };
        await settle();
        expect(w.findComponent(ThreadsPanelComponent).props("followError")).toEqual({ rootId: 99, isFollowing: true, failure: { alone: "Not now.", besideRetry: "Not now.", canRetry: true } });
    });
});

describe("a named group direct message", () => {
    // The platform names a direct message by its people only when it has no name, so a named group
    // arrives with no people and a count of others of 0. Only a group can be named, so it is still
    // a group: each run of messages is headed by its sender, in the conversation and its threads.

    const hike: SidebarRow = sidebarRow({
        channel_id: "c0000009-0000-4000-8000-000000000000",
        channel_type: "dm",
        name: "Hike planning",
        dm_people: [],
        dm_other_count: 0,
        room_kind: "group",
        title: "Hike planning"
    });

    async function openHike(w: VueWrapper): Promise<void> {
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(hike);
        timelineOf(hike.channel_id).messages.push(storedMessage(50, { reply_count: 1, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        await openRow(w, hike.channel_id);
    }

    test("heads each run of messages with its sender's name", async () => {
        const w = await mountBlock(1200);
        await openHike(w);

        expect(w.get("[data-testid='frame-main'] [data-testid='sender-name']").text()).toBe("Anna Kim");
    });

    test("writes no head count under its name until the room's facts are read, then counts its members", async () => {
        const w = await mountBlock(1200);
        await openHike(w);

        expect(w.get("[data-testid='frame-main'] [data-testid='header-title']").text()).toContain("Hike planning");
        expect(w.find("[data-testid='frame-main'] [data-testid='header-subtitle']").exists()).toBe(false);

        roomsOf().state.facts[hike.channel_id] = roomFacts({ channel_id: hike.channel_id, channel_type: "dm", name: "Hike planning", member_count: 4 });
        await settle();

        expect(w.get("[data-testid='frame-main'] [data-testid='header-subtitle']").text()).toBe("4 people");
    });

    test("the header draws the title and the kind the platform sent, not ones made from the names it shows", async () => {
        const w = await mountBlock(1200);
        // Three people, one of them on the Chat Ban List: the names show only one other.
        const listedOut = sidebarRow({
            channel_id: "c0000011-0000-4000-8000-000000000000",
            channel_type: "dm",
            dm_people: [{ person_alias_guid: "anna-kim", nick_name: "Anna", last_name: "Kim", avatar_url: null }],
            dm_other_count: 1,
            room_kind: "group",
            title: "Anna and 1 more"
        });
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(listedOut);
        await settle();
        await openRow(w, listedOut.channel_id);

        expect(w.get("[data-testid='frame-main'] [data-testid='header-title']").text()).toContain("Anna and 1 more");
        expect(w.get("[data-testid='frame-main'] [data-testid='header-subtitle']").text()).toBe("2 people");
    });

    test("an unnamed group still counts its people with the reader under its title", async () => {
        const w = await mountBlock(1200);
        const trio = sidebarRow({
            channel_id: "c0000010-0000-4000-8000-000000000000",
            channel_type: "dm",
            dm_people: [{ person_alias_guid: "anna-kim", nick_name: "Anna", last_name: "Kim", avatar_url: null }, { person_alias_guid: "ben-ortiz", nick_name: "Ben", last_name: "Ortiz", avatar_url: null }],
            dm_other_count: 2,
            room_kind: "group",
            title: "Anna and Ben"
        });
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(trio);
        await settle();
        await openRow(w, trio.channel_id);

        expect(w.get("[data-testid='frame-main'] [data-testid='header-subtitle']").text()).toBe("3 people");
    });

    test("heads each run of replies in its thread drawer with its sender's name", async () => {
        const w = await mountBlock(1200);
        await openHike(w);
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        const thread = (mockShell!.threads as { state: { thread: { replies: TimelineMessage[] } } }).state.thread;
        thread.replies.push(storedMessage(51, { parent_id: 50, person_alias_guid: "a0000003-0000-4000-8000-000000000000", sender_nick_name: "Ben", sender_last_name: "Ortiz" }));
        await settle();

        const names = w.findAll("[data-testid='frame-panel'] .chat-grp [data-testid='sender-name']").map(n => n.text());
        expect(names).toContain("Ben Ortiz");
    });
});

describe("a push about a thread reply", () => {
    // The push worker posts to a window of the site through its service worker container, in the
    // worker's own names and with every value a string, as the push carried it: a tap posts
    // chat.push.open with the channel, the reply's root and the reply; the ask before a banner
    // posts chat.push.is-open with the channel and, for a reply, its root, and reads the answer on
    // the port it hands over. A page opened by a tap with no chat window open carries the same
    // three in its link, which reach the block through the init box.

    const threadsOf = (): Record<string, jest.Mock> => mockShell!.threads as Record<string, jest.Mock>;

    /** The block's listeners on the page's service worker container. */
    let workerListeners: Array<(event: MessageEvent) => void> = [];

    let scrolledTo: Element[] = [];
    const scrollIntoViewBefore = Element.prototype.scrollIntoView;

    /** Every scroll top the drawer's scroller was given, in order. */
    let drawerWrites: number[] = [];

    /** The scroll tops each scroller holds, as jsdom keeps none. */
    let scrollTops = new WeakMap<Element, number>();

    /** The layout spies this describe sets, restored after each test. */
    let layoutSpies: jest.SpyInstance[] = [];

    /**
     * The replies the drawer landed on, read from its writes: each reply is laid out 1000px per
     * id down the body and 0px tall in a 0px drawer, so the write that puts reply 42 in the
     * middle is 42000. The drawer opening at its newest end writes 1000000, which lands on no reply.
     */
    const landedOn = (): number[] => drawerWrites.filter(top => top !== 1000000).map(top => top / 1000);

    /** The person scrolling the drawer away from where it was put, which ends a hold. */
    function scrollDrawerAway(w: VueWrapper): void {
        const drawer = w.get(".chat-panel-body").element;
        scrollTops.set(drawer, 0);
        drawer.dispatchEvent(new Event("scroll"));
    }

    beforeEach(() => {
        drawerWrites = [];
        scrollTops = new WeakMap();
        // jsdom lays nothing out: each reply stands 1000px per id down, and what holds replies
        // is tall enough that none of them is within reach of the end
        layoutSpies = [
            jest.spyOn(HTMLElement.prototype, "offsetTop", "get").mockImplementation(function (this: HTMLElement) {
                return this.dataset.replyId ? 1000 * Number(this.dataset.replyId) : 0;
            }),
            jest.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (this: HTMLElement) {
                return !this.dataset.replyId && this.querySelector("[data-reply-id]") ? 1000000 : 0;
            }),
            jest.spyOn(Element.prototype, "scrollTop", "get").mockImplementation(function (this: Element) {
                return scrollTops.get(this) ?? 0;
            }),
            jest.spyOn(Element.prototype, "scrollTop", "set").mockImplementation(function (this: Element, value: number) {
                if (this.classList.contains("chat-panel-body")) {
                    drawerWrites.push(value);
                }
                scrollTops.set(this, value);
            })
        ];

        workerListeners = [];
        Object.defineProperty(navigator, "serviceWorker", {
            configurable: true,
            value: {
                addEventListener: (type: string, listener: (event: MessageEvent) => void) => {
                    if (type === "message") {
                        workerListeners.push(listener);
                    }
                },
                removeEventListener: (_type: string, listener: (event: MessageEvent) => void) => {
                    workerListeners = workerListeners.filter(l => l !== listener);
                }
            }
        });

        // jsdom lays nothing out and has no scrollIntoView, so where the block scrolls to is recorded.
        scrolledTo = [];
        Element.prototype.scrollIntoView = function (this: Element): void {
            scrolledTo.push(this);
        };
    });

    afterEach(() => {
        delete (navigator as unknown as Record<string, unknown>).serviceWorker;
        Element.prototype.scrollIntoView = scrollIntoViewBefore;
        layoutSpies.forEach(spy => spy.mockRestore());
    });

    /** Posts a message from the worker, with a port for an ask's answer. */
    function fromWorker(data: Record<string, string>): jest.Mock {
        const port = { postMessage: jest.fn() };
        for (const listener of workerListeners) {
            listener({ data, ports: [port] } as unknown as MessageEvent);
        }

        return port.postMessage;
    }

    /** The drawer's row of a reply, or null when it is not drawn. */
    function replyRow(w: VueWrapper, id: number): Element | null {
        return w.element.querySelector(`[data-testid='frame-panel'] [data-reply-id='${id}']`);
    }

    function isFlashing(w: VueWrapper, id: number): boolean {
        return !!replyRow(w, id)?.classList.contains("is-flashing");
    }

    /** The panes the frame told the shell are out of view. */
    function hiddenPanes(): { conversation: boolean; thread: boolean } {
        return (mockShell!.state as unknown as { hiddenPanes: { conversation: boolean; thread: boolean } }).hiddenPanes;
    }

    function flashingRows(w: VueWrapper): Element[] {
        return Array.from(w.element.querySelectorAll("[data-testid='frame-panel'] .is-flashing"));
    }

    /** Answers the oldest older-page call the block made. */
    async function answerOlder(): Promise<void> {
        const answer = mockOlderAnswers.shift();
        if (!answer) {
            throw new Error("no older page asked for");
        }
        answer();
        await settle();
    }

    test("a tap opens the reply's conversation and the drawer at its root, scrolled to the reply and flashing it", async () => {
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        const w = await mountBlock(1200);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenCalledWith(team.channel_id);
        expect(threadsOf().openThread).toHaveBeenCalledWith(team.channel_id, 40);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
        expect(isFlashing(w, 42)).toBe(true);
        expect(flashingRows(w)).toHaveLength(1);
        expect(landedOn()).toEqual([42]);
        expect(threadsOf().loadOlderReplies).not.toHaveBeenCalled();
    });

    test("a tap that reaches a page still signing in opens nothing until it signs in, then its room and the drawer at the reply", async () => {
        mockStarting = true;
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        const w = await mountBlock(1200);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();

        // nothing can be read before sign-in, so the tap is the room the page load opens
        expect(mockShell!.relink).toHaveBeenCalledWith(team.channel_id);
        expect(mockShell!.selectChannel).not.toHaveBeenCalled();
        expect(threadsOf().openThread).not.toHaveBeenCalled();

        const state = mockShell!.state as { phase: string, activeChannelId: string | null };
        state.phase = "ready";
        state.activeChannelId = team.channel_id;
        await settle();
        await settle();

        expect(threadsOf().openThread).toHaveBeenCalledTimes(1);
        expect(threadsOf().openThread).toHaveBeenCalledWith(team.channel_id, 40);
        expect(isFlashing(w, 42)).toBe(true);
    });

    test("a room's tap while signing in takes the place of an earlier tap's reply, so no thread opens", async () => {
        mockStarting = true;
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        await mountBlock(1200);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        fromWorker({ type: "chat.push.open", channel_id: dmAnna.channel_id });
        await settle();

        expect((mockShell!.relink as jest.Mock).mock.calls.map(c => c[0])).toEqual([team.channel_id, dmAnna.channel_id]);
        const state = mockShell!.state as { phase: string, activeChannelId: string | null };
        state.phase = "ready";
        state.activeChannelId = dmAnna.channel_id;
        await settle();
        await settle();

        expect(threadsOf().openThread).not.toHaveBeenCalled();
    });

    test("a reply older than the newest page is found by loading older pages until it appears", async () => {
        mockThreadPages = { newest: [50, 51], older: [[44, 45], [41, 42, 43]] };
        const w = await mountBlock(1200);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();

        expect(threadsOf().loadOlderReplies).toHaveBeenCalledTimes(1);
        expect(flashingRows(w)).toHaveLength(0);

        await answerOlder();
        await settle();

        expect(threadsOf().loadOlderReplies).toHaveBeenCalledTimes(2);
        expect(flashingRows(w)).toHaveLength(0);

        await answerOlder();
        await settle();

        expect(threadsOf().loadOlderReplies).toHaveBeenCalledTimes(2);
        expect(isFlashing(w, 42)).toBe(true);
        expect(landedOn()).toEqual([42]);
    });

    test("a reply not found in two older pages leaves the drawer at its newest, flashing nothing", async () => {
        mockThreadPages = { newest: [50], older: [[47, 48], [45, 46], [43, 44], [41, 42]] };
        const w = await mountBlock(1200);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();
        await answerOlder();
        await settle();
        await answerOlder();
        await settle();
        await settle();

        expect(threadsOf().loadOlderReplies).toHaveBeenCalledTimes(2);
        expect(mockOlderAnswers).toHaveLength(0);
        expect(flashingRows(w)).toHaveLength(0);
        expect(scrolledTo.filter(e => e.hasAttribute("data-reply-id"))).toEqual([]);
        expect(landedOn()).toEqual([]);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
    });

    test("a drawer closed while an older page is on its way asks for no more and flashes nothing", async () => {
        mockThreadPages = { newest: [50], older: [[44, 45], [41, 42, 43]] };
        const w = await mountBlock(1200);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();
        expect(threadsOf().loadOlderReplies).toHaveBeenCalledTimes(1);

        await w.get("[data-testid='frame-panel'] [data-testid='panel-close']").trigger("click");
        await settle();
        await answerOlder();
        await settle();

        expect(threadsOf().loadOlderReplies).toHaveBeenCalledTimes(1);
        expect(flashingRows(w)).toHaveLength(0);
    });

    test("a second tap on the same reply while its thread is open, after the person scrolled away from it, puts it back and flashes it again", async () => {
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        const w = await mountBlock(1200);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();
        expect(isFlashing(w, 42)).toBe(true);

        // the first flash plays out, as a browser ends it
        replyRow(w, 42)!.dispatchEvent(Object.assign(new Event("animationend", { bubbles: true }), { animationName: "chat-cm-flash" }));
        await settle();
        expect(flashingRows(w)).toHaveLength(0);
        expect(landedOn()).toEqual([42]);

        // a reply still held where it was put needs no second write, so the person moves first
        scrollDrawerAway(w);
        await settle();

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();

        expect(isFlashing(w, 42)).toBe(true);
        expect(landedOn()).toEqual([42, 42]);
    });

    test("a tap on another thread while an older page is on its way lands the new one, and the first asks for no more and flashes nothing", async () => {
        mockThreadPages = { newest: [50, 62], older: [[44, 45], [41, 42, 43]] };
        const w = await mountBlock(1200);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();
        expect(threadsOf().loadOlderReplies).toHaveBeenCalledTimes(1);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "60", message_id: "62" });
        await settle();
        await settle();

        expect(threadsOf().openThread).toHaveBeenLastCalledWith(team.channel_id, 60);
        expect(isFlashing(w, 62)).toBe(true);
        expect(landedOn()).toEqual([62]);

        await answerOlder();
        await settle();

        expect(threadsOf().loadOlderReplies).toHaveBeenCalledTimes(1);
        expect(mockOlderAnswers).toHaveLength(0);
        expect(flashingRows(w).map(row => row.getAttribute("data-reply-id"))).toEqual(["62"]);
        expect(replyRow(w, 42)).toBeNull();
    });

    // A phone's screens are a stack, so nothing is ever drawn over an open thread: Back from it
    // lets it go. Its pane is out of view as it goes, and on a wider block beside the conversation.
    test("tells the shell the thread's pane is out of view once a phone's Back has taken the thread away", async () => {
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        const w = await mountBlock(390);
        const paneHidden = (): unknown => hiddenPanes().thread;
        await openRow(w, team.channel_id);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");
        expect(paneHidden()).toBe(false);

        FakeResizeObserver.resize(1200);
        await settle();
        expect(paneHidden()).toBe(false);

        FakeResizeObserver.resize(390);
        await settle();
        await w.get("[data-testid='frame-panel'] [data-testid='panel-back']").trigger("click");
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(paneHidden()).toBe(true);
    });

    test("tells the shell the conversation's pane is out of view while a phone shows the list or a thread over it", async () => {
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(hiddenPanes().conversation).toBe(false);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");
        expect(hiddenPanes().conversation).toBe(true);

        // on a desktop the conversation and the drawer beside it are both on screen
        FakeResizeObserver.resize(1200);
        await settle();
        expect(hiddenPanes()).toEqual({ conversation: false, thread: false });

        // a phone steps back from the thread to the conversation, then to the list
        FakeResizeObserver.resize(390);
        await settle();
        await w.get("[data-testid='frame-panel'] [data-testid='panel-back']").trigger("click");
        await settle();
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("list");
        expect(hiddenPanes()).toEqual({ conversation: true, thread: true });
    });

    test("on a phone, a reply's tap for the conversation open behind the list brings its thread to the front", async () => {
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("list");

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
        expect(isPaneHidden(w, "frame-panel")).toBe(false);
        expect(isFlashing(w, 42)).toBe(true);
    });

    test("on a phone, a root's tap for the conversation open behind the list brings the conversation to the front", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("list");

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id });
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(isPaneHidden(w, "frame-main")).toBe(false);
    });

    test("on a phone, a root's tap for the conversation under an open thread brings the conversation to the front", async () => {
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id });
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(threadsOf().closeThread).toHaveBeenCalled();
    });

    test("on a phone, a root's tap for another conversation over an open thread brings that conversation to the front, focus on its title", async () => {
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 3, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("panel");
        (w.get("[data-testid='frame-panel'] [data-testid='panel-back']").element as HTMLElement).focus();

        // The shell today names the new conversation before its first await; this one names it
        // only after the tap is handled, so where focus lands is shown not to depend on when the
        // swap comes.
        let swap: (() => void) | null = null;
        mockShell!.selectChannel = jest.fn((channelId: string) => new Promise<void>(resolve => {
            swap = (): void => {
                (mockShell!.state as { activeChannelId: string | null }).activeChannelId = channelId;
                resolve();
            };
        }));

        fromWorker({ type: "chat.push.open", channel_id: dmAnna.channel_id });
        await settle();
        swap!();
        await settle();
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenCalledWith(dmAnna.channel_id);
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(threadsOf().closeThread).toHaveBeenCalled();
        expect(document.activeElement).not.toBe(document.body);
        expect(document.activeElement).toBe(w.get("[data-testid='header-details']").element);
    });

    test("on a desktop, a root's tap leaves an open thread's drawer beside the conversation", async () => {
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        fromWorker({ type: "chat.push.open", channel_id: team.channel_id, root_id: "40", message_id: "42" });
        await settle();
        await settle();

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id });
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
        expect(threadsOf().closeThread).not.toHaveBeenCalled();
    });

    test("a tap on a root's push opens its conversation and no thread", async () => {
        await mountBlock(1200);

        fromWorker({ type: "chat.push.open", channel_id: team.channel_id });
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenCalledWith(team.channel_id);
        expect(threadsOf().openThread).not.toHaveBeenCalled();
    });

    test("a page opened at a reply's link opens the drawer at its root, scrolled to the reply and flashing it", async () => {
        mockThreadPages = { newest: [41, 42, 43], older: [] };
        Object.assign(mockConfig, { channelGuid: team.channel_id.toUpperCase(), threadRootId: 40, messageId: 42 });
        const w = await mountBlock(1200);
        await settle();

        expect(threadsOf().openThread).toHaveBeenCalledWith(team.channel_id, 40);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
        expect(isFlashing(w, 42)).toBe(true);
        expect(landedOn()).toEqual([42]);
    });

    test("the ask with a root answers open only while that thread's drawer is shown", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        // the conversation itself is on screen throughout
        mockShell!.isChannelOnScreen = (channelId: string): boolean => channelId === team.channel_id;

        expect(fromWorker({ type: "chat.push.is-open", channel_id: team.channel_id, root_id: "40" })).toHaveBeenCalledWith({ open: false });

        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();

        expect(fromWorker({ type: "chat.push.is-open", channel_id: team.channel_id, root_id: "40" })).toHaveBeenCalledWith({ open: true });
        expect(fromWorker({ type: "chat.push.is-open", channel_id: team.channel_id, root_id: "41" })).toHaveBeenCalledWith({ open: false });

        await w.get("[data-testid='frame-panel'] [data-testid='panel-close']").trigger("click");
        await settle();

        expect(fromWorker({ type: "chat.push.is-open", channel_id: team.channel_id, root_id: "40" })).toHaveBeenCalledWith({ open: false });
    });

    test("the ask to play a push's sound is handed to the shell, and its answer says whether it played", async () => {
        await mountBlock(1200);
        mockShell!.playPushSound = jest.fn((sound: unknown) => sound === "mention");

        expect(fromWorker({ type: "chat.push.play", sound: "mention" })).toHaveBeenCalledWith({ played: true });
        expect(fromWorker({ type: "chat.push.play", sound: "message" })).toHaveBeenCalledWith({ played: false });
    });

    // A browser lets a page play once a press activates it: a mouse's press or a key does, but a
    // touch activates only as the finger lifts, so the lift is heard too.
    test("a press anywhere is told to the shell, a touch's lift included, and none once the block is gone", async () => {
        const w = await mountBlock(1200);
        const notePress = mockShell!.notePress as jest.Mock;
        notePress.mockClear();

        window.dispatchEvent(new Event("pointerdown"));
        window.dispatchEvent(new Event("pointerup"));
        window.dispatchEvent(new KeyboardEvent("keydown", { key: "a" }));
        expect(notePress).toHaveBeenCalledTimes(3);

        w.unmount();
        window.dispatchEvent(new Event("pointerup"));
        expect(notePress).toHaveBeenCalledTimes(3);
    });

    test("the ask with no root still answers by the conversation on screen", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        mockShell!.isChannelOnScreen = (channelId: string): boolean => channelId === team.channel_id;

        expect(fromWorker({ type: "chat.push.is-open", channel_id: team.channel_id })).toHaveBeenCalledWith({ open: true });
        expect(fromWorker({ type: "chat.push.is-open", channel_id: dmAnna.channel_id })).toHaveBeenCalledWith({ open: false });
    });
});

// A missed-message email links to the page twice: each conversation's button names its channel and
// a message, with a thread root only for a reply, and the foot names Chat settings at Notifications,
// where the person turns those emails off. Rock hands the block what the link named through the
// init box, a settings part only once it is one the chat knows.
describe("a missed-message email's links", () => {
    /** The section the settings window shows, by the row it marks; null while it is closed. */
    const shownSection = (): string | null => document.querySelector<HTMLElement>("[data-testid='settings-section'][aria-current='true']")?.dataset.section ?? null;
    const isSettingsOpen = (): boolean => document.querySelector("[data-testid='settings-close']") !== null;

    test("a page opened at a message's link with no thread root opens its conversation landed on the message", async () => {
        timelineOf(team.channel_id).messages.push(storedMessage(29), storedMessage(30), storedMessage(31));
        Object.assign(mockConfig, { channelGuid: team.channel_id.toUpperCase(), messageId: 30 });
        const w = await mountBlock(1200);
        await settle();

        expect((mockShell!.state as { activeChannelId: string }).activeChannelId).toBe(team.channel_id);
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(30);
        expect((mockShell!.threads as Record<string, jest.Mock>).openThread).not.toHaveBeenCalled();
    });

    test("a page opened at Settings' Notifications opens the window at that section once chat is ready", async () => {
        mockStarting = true;
        Object.assign(mockConfig, { chatSettingsSection: "notifications" });
        await mountBlock(1200);
        expect(isSettingsOpen()).toBe(false);

        (mockShell!.state as { phase: string }).phase = "ready";
        await settle();
        await settle();

        expect(isSettingsOpen()).toBe(true);
        expect(shownSection()).toBe("notifications");
        expect(document.querySelector("[data-testid='switch-missed_email']")).not.toBeNull();
    });

    // As a message's link is let go: closed, Settings stays closed when the page is loaded again.
    test("a page opened at Settings' Notifications lets Settings go from its address, keeping the page's own parameters", async () => {
        const before = window.location.href;
        window.history.replaceState({ kept: true }, "", `${window.location.pathname}?person=ada&ChatSettings=notifications`);
        try {
            Object.assign(mockConfig, { chatSettingsSection: "notifications" });
            await mountBlock(1200);
            await settle();

            expect(window.location.search).toBe("?person=ada");
            expect((window.history.state as { kept?: boolean } | null)?.kept).toBe(true);
            expect(shownSection()).toBe("notifications");
        }
        finally {
            window.history.replaceState(null, "", before);
        }
    });

    test("any other settings part a link carries opens nothing", async () => {
        Object.assign(mockConfig, { chatSettingsSection: "sounds" });
        await mountBlock(1200);
        await settle();

        expect(isSettingsOpen()).toBe(false);
    });

    test("Chat settings greys her email switch while the church's emails or its online status are off, as the shell last heard", async () => {
        Object.assign(mockConfig, { chatSettingsSection: "notifications" });
        await mountBlock(1200);
        await settle();
        const emailSwitch = (): Element => document.querySelector("[data-testid='switch-missed_email'] [role='switch']")!;
        const emailRow = (): string => (document.querySelector("[data-testid='switch-missed_email']")?.textContent ?? "").replace(/\s+/g, " ").trim();

        Object.assign(mockShell!.state as Record<string, unknown>, { isChurchEmailOn: false, isStatusShown: true });
        await settle();
        expect(emailSwitch().getAttribute("aria-disabled")).toBe("true");
        expect(emailRow()).toContain("Chat emails are off for your organization");

        Object.assign(mockShell!.state as Record<string, unknown>, { isChurchEmailOn: true, isStatusShown: false });
        await settle();
        expect(emailSwitch().getAttribute("aria-disabled")).toBe("true");
        expect(emailRow()).toContain("Your organization has online status off");

        Object.assign(mockShell!.state as Record<string, unknown>, { isChurchEmailOn: true, isStatusShown: true });
        await settle();
        expect(emailSwitch().getAttribute("aria-disabled")).toBeNull();
        expect(emailRow()).toContain("Mentions and direct messages you missed");
    });

    test("only the link's opening is at Notifications: closed and opened again from the sidebar's foot, the window opens at its first section", async () => {
        Object.assign(mockConfig, { chatSettingsSection: "notifications" });
        const w = await mountBlock(1200);
        await settle();
        expect(isSettingsOpen()).toBe(true);

        document.querySelector<HTMLElement>("[data-testid='settings-close']")!.click();
        await fadeOut();
        expect(isSettingsOpen()).toBe(false);

        w.findComponent(ChannelSidebarComponent).vm.$emit("settings");
        await settle();

        expect(isSettingsOpen()).toBe(true);
        expect(shownSection()).toBe("you");
    });
});

// A link to one message, copied from its menu, is the page's own address naming the conversation
// and the message, and a reply's thread root: the parameters Rock reads into the init box. A room
// the reader may not read opens nothing of itself and says the message isn't available, the words
// a deleted message or a mistyped link gets, so a link never tells one from another. Pressed inside
// chat, a link to a room on the sidebar opens in place; anything else is the browser's to open.
describe("a link to a message", () => {
    const secret = "c0000099-0000-4000-8000-000000000000";
    const threadsOf = (): Record<string, jest.Mock> => mockShell!.threads as Record<string, jest.Mock>;
    const toastText = (w: VueWrapper): string => w.find("[data-testid='error-toast']").text();
    const activeChannelId = (): string | null => (mockShell!.state as { activeChannelId: string | null }).activeChannelId;

    const scrollIntoViewBefore = Element.prototype.scrollIntoView;

    /** Whether the last click the page saw was taken by the block; the page itself then follows none. */
    let wasPrevented: boolean | null = null;
    const notePrevented = (event: Event): void => {
        wasPrevented = event.defaultPrevented;
        event.preventDefault();
    };

    beforeEach(() => {
        // jsdom lays nothing out and has no scrollIntoView
        Element.prototype.scrollIntoView = (): void => undefined;
        wasPrevented = null;
        document.addEventListener("click", notePrevented);
    });

    afterEach(() => {
        Element.prototype.scrollIntoView = scrollIntoViewBefore;
        document.removeEventListener("click", notePrevented);
    });

    /** Presses a link drawn in the open conversation, as a message's body draws one. */
    async function press(w: VueWrapper, href: string, init: MouseEventInit = {}): Promise<void> {
        const link = document.createElement("a");
        link.href = href;
        link.target = "_blank";
        link.textContent = href;
        w.get("[data-testid='frame-main']").element.appendChild(link);
        link.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true, button: 0, ...init }));
        await settle();
        link.remove();
    }

    const linkTo = (channelId: string, rest: string): string => `${window.location.origin}${window.location.pathname}?ChannelGuid=${channelId}${rest}`;

    test("a page opened at a message's link in a room the reader may not read opens where it would have and says the message isn't available", async () => {
        mockRefusedRooms.add(secret);
        Object.assign(mockConfig, { channelGuid: secret.toUpperCase(), messageId: 30 });
        const w = await mountBlock(1200);
        await settle();

        expect(activeChannelId()).toBe(team.channel_id);
        expect(toastText(w)).toContain("That message isn't available.");
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBeNull();
    });

    // The thread waits for its room to open, so a room the reader may not read never shows a
    // drawer, not even one that closes again as the page falls back to another room.
    test("a page opened at a reply's link in such a room says the same and never opens the drawer", async () => {
        mockRefusedRooms.add(secret);
        Object.assign(mockConfig, { channelGuid: secret.toUpperCase(), threadRootId: 40, messageId: 42 });
        const w = await mountBlock(1200);
        await settle();

        expect(activeChannelId()).toBe(team.channel_id);
        expect(toastText(w)).toContain("That message isn't available.");
        expect(threadsOf().openThread).not.toHaveBeenCalled();
    });

    test("a page opened at a readable message's link says nothing of the kind", async () => {
        timelineOf(team.channel_id).messages.push(storedMessage(29), storedMessage(30), storedMessage(31));
        Object.assign(mockConfig, { channelGuid: team.channel_id.toUpperCase(), messageId: 30 });
        const w = await mountBlock(1200);
        await settle();

        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(30);
        expect(w.find("[data-testid='error-toast']").exists() && toastText(w).includes("isn't available")).toBe(false);
    });

    // The address lets the link go as the page takes it in, before a phone's first step back is
    // written over the page's own entry, so a reload opens chat as the person left it, and Back
    // still leaves the page: the entry is rewritten in place, never added to.
    test("a page opened at a message's link lets the link go from its address, keeping the page's own parameters and its place in history", async () => {
        const before = window.location.href;
        window.history.replaceState({ kept: true }, "", `${window.location.pathname}?person=ada&ChannelGuid=${team.channel_id.toUpperCase()}&Message=30`);
        const entries = window.history.length;
        try {
            timelineOf(team.channel_id).messages.push(storedMessage(29), storedMessage(30), storedMessage(31));
            Object.assign(mockConfig, { channelGuid: team.channel_id.toUpperCase(), messageId: 30 });
            const w = await mountBlock(1200);
            await settle();

            expect(window.location.search).toBe("?person=ada");
            expect(window.history.length).toBe(entries);
            expect((window.history.state as { kept?: boolean } | null)?.kept).toBe(true);
            expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(30);
        }
        finally {
            window.history.replaceState(null, "", before);
        }
    });

    test("pressed in chat, a link to a message in a room on the sidebar lands on it in place", async () => {
        timelineOf(dmAnna.channel_id).messages.push(storedMessage(29), storedMessage(30), storedMessage(31));
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        await press(w, linkTo(dmAnna.channel_id.toUpperCase(), "&Message=30"));

        expect(wasPrevented).toBe(true);
        expect(activeChannelId()).toBe(dmAnna.channel_id);
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(30);
    });

    test("pressed in chat, a link to a reply opens its thread at the reply", async () => {
        const w = await mountBlock(1200);
        await openRow(w, dmAnna.channel_id);

        await press(w, linkTo(team.channel_id, "&ThreadRoot=40&Message=42"));

        expect(wasPrevented).toBe(true);
        expect(mockShell!.selectChannel).toHaveBeenCalledWith(team.channel_id);
        expect(threadsOf().openThread).toHaveBeenCalledWith(team.channel_id, 40);
    });

    // A press that asks for a new tab or window, or another button, is the browser's; so is a room
    // the sidebar does not hold, which a fresh page opens and answers for, and any other page.
    test("a modified or other press, a room not on the sidebar, or another page is left to the browser", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        (mockShell!.selectChannel as jest.Mock).mockClear();

        for (const init of [{ ctrlKey: true }, { metaKey: true }, { shiftKey: true }, { altKey: true }, { button: 1 }]) {
            await press(w, linkTo(dmAnna.channel_id, "&Message=30"), init);
            expect(wasPrevented).toBe(false);
        }

        await press(w, linkTo(secret, "&Message=30"));
        expect(wasPrevented).toBe(false);

        await press(w, `https://elsewhere.example.org/?ChannelGuid=${dmAnna.channel_id}&Message=30`);
        expect(wasPrevented).toBe(false);

        expect(mockShell!.selectChannel).not.toHaveBeenCalled();
        expect(activeChannelId()).toBe(team.channel_id);
    });
});

// A toast reports on the conversation, so it centres over the conversation's column, not the whole
// block: with a panel open beside it, a toast over the block would sit off the conversation. The
// toast's status region is drawn inside that column.
describe("the toasts", () => {
    test("one phone notice follows the visible composer from the room into a thread", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 1 }));
        mockShellOptions!.notify!({ code: "room.left", text: "You left Volunteers", icon: "door" });
        await settle();

        const notice = w.get("[data-testid='error-toast']").element;
        expect(notice.parentElement?.nextElementSibling?.matches(".chat-composer:not(.is-thread)")).toBe(true);
        await w.get("[data-testid='thread-summary']").trigger("click");
        await settle();

        expect(w.findAll("[data-testid='error-toast']")).toHaveLength(1);
        expect(notice.parentElement?.nextElementSibling?.matches(".chat-composer.is-thread")).toBe(true);

        // An overlaid drawer still owns the note. Side by side the conversation owns it again.
        FakeResizeObserver.resize(700);
        await settle();
        expect(notice.parentElement?.nextElementSibling?.matches(".chat-composer.is-thread")).toBe(true);
        FakeResizeObserver.resize(1440);
        await settle();
        expect(notice.parentElement?.nextElementSibling?.matches(".chat-composer:not(.is-thread)")).toBe(true);
        expect(notice.textContent).toContain("You left Volunteers");
    });

    test.each([390, 1440])("the same notice clears the New message box when it opens at %i", async width => {
        const w = await mountBlock(width);
        mockShellOptions!.notify!({ code: "room.left", text: "You left Volunteers", icon: "door" });
        await settle();
        const notice = w.get("[data-testid='error-toast']").element;
        await w.get("[data-testid='new-message']").trigger("click");
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson],
            lookup: { status: "new", channelId: null, isSlow: false },
            draft: { people: [annaPerson], status: "draft", body: "", channelGuid: null, phase: null }
        });
        await settle();

        expect(notice.parentElement?.nextElementSibling).toBe(w.get("[data-testid='new-message-view'] .chat-composer").element);
        expect(notice.textContent).toContain("You left Volunteers");
    });

    test("a preview notice stands above the Join footer", async () => {
        const w = await mountBlock(390);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        const directory = roomsOf().state.directory;
        directory.rows = [{ ...team, is_member: false }];
        directory.total = 1;
        directory.emptyKind = null;
        await settle();
        await w.get("[data-testid='directory-row-open']").trigger("click");
        mockShellOptions!.notify!({ code: "room.left", text: "You left Worship Team", icon: "door" });
        await settle();

        expect(w.get("[data-testid='directory-preview-feed']").text()).toContain("You left Worship Team");
    });

    test("are drawn inside the conversation's column, with a conversation open", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        expect(w.find("[data-testid='error-toast']").exists()).toBe(true);
        expect(w.find("[data-testid='frame-main'] [data-testid='error-toast']").exists()).toBe(true);
    });

    test("stay inside the conversation's column with the threads panel open beside it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-threads']").trigger("click");
        await settle();

        expect(w.find("[data-testid='frame-panel'] [data-testid='error-toast']").exists()).toBe(false);
        expect(w.find("[data-testid='frame-main'] [data-testid='error-toast']").exists()).toBe(true);
    });

    // The notices float beside the feed, 14px over its foot, where Jump to latest and the row that
    // pages newer messages stand. The feed tells the element holding it how far its foot reaches over
    // them, which its own tests hold for each thing that stands there, and the notices' place, the
    // shell's own, rises by that through its one rule. No style reaches across: the shell reads what
    // the feed publishes, so with no conversation open, or none standing there, nothing is lifted.
    // Only the place's style reads it, so the pill coming and going, as it does while a landing
    // scrolls, draws nothing of the shell again and hands the feed no fresh lists mid-scroll.
    test("rise by how far the feed's foot reaches, and stand on their own place while nothing stands there", async () => {
        const source = readFileSync(join(__dirname, "../../../../src/Communication/Chat/ChatShell/frame.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>")).replace(/\/\*[\s\S]*?\*\//g, "");
        const placeRules = Array.from(style.matchAll(/([^{}]+)\{([^{}]*)\}/g))
            .map(m => ({ selector: m[1].trim(), body: m[2] }))
            .filter(r => /\btransform:/.test(r.body) && r.selector.split(",").some(part => /\.chat-notice-place$/.test(part.trim())));
        expect(placeRules.map(r => r.selector)).toEqual([".chat-notice-place"]);
        expect(placeRules[0].body).toMatch(/--chat-feed-foot: v-bind\(noticeLift\);/);
        expect(placeRules[0].body).toMatch(/transform: translateY\(calc\(-1 \* var\(--chat-feed-foot, 0px\)\)\);/);

        const w = await mountBlock(1200);
        // the value the place's style binds; the Node build of Vue sets no bound style variables, so
        // the value is read where the style reads it from
        const lift = (): string => (w.vm as unknown as { noticeLift: string }).noticeLift;
        // Stand in for the browser build reading the owner's CSS variables when it patches a Teleport.
        Object.assign(w.vm.$, { ut: lift });
        expect(w.find(".chat-feed-frame").exists()).toBe(false);
        expect(lift()).toBe("0px");

        await openRow(w, team.channel_id);
        const feed = w.findComponent(MessageFeedComponent);
        const reach = (): number => (feed.vm as unknown as { footReach: number }).footReach;
        const pendingBefore = feed.props("pending");
        expect(lift()).toBe("0px");

        // the reader scrolls the conversation off its newest message, so Jump to latest shows at its foot
        const scroller = w.get("[data-testid='frame-main'] [data-testid='message-feed']").element as HTMLElement;
        const content = w.get("[data-testid='frame-main'] [data-testid='feed-content']").element as HTMLElement;
        let top = 1500;
        Object.defineProperty(content, "offsetTop", { configurable: true, get: () => 0 });
        Object.defineProperty(content, "offsetHeight", { configurable: true, get: () => 2000 });
        Object.defineProperty(scroller, "scrollHeight", { configurable: true, get: () => 2000 });
        Object.defineProperty(scroller, "clientHeight", { configurable: true, get: () => 500 });
        Object.defineProperty(scroller, "scrollTop", { configurable: true, get: () => top, set: (value: number) => top = value });
        const scrollTo = async (at: number): Promise<void> => {
            top = at;
            scroller.dispatchEvent(new Event("scroll"));
            await nextTick();
        };
        await scrollTo(1500);
        await scrollTo(0);

        expect(w.get("[data-testid='jump-latest']").classes()).toContain("is-on");
        expect(reach()).toBeGreaterThan(0);
        expect(lift()).toBe(`${reach()}px`);
        // the shell was not drawn again for it: the feed holds the very list it was handed
        expect(feed.props("pending")).toBe(pendingBefore);

        await scrollTo(1500);
        expect(lift()).toBe("0px");
        expect(feed.props("pending")).toBe(pendingBefore);
    });
});

// Forward asks the forward dialog about the message, drawn over the frame; Reply in direct message
// asks the shell to open the author's direct message with it quoted, and the box takes focus.
describe("forwarding and replying in a direct message", () => {
    test("Forward chosen on a message opens the forward dialog on it, from its room", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const target = storedMessage(7);

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "forward", message: target });
        await settle();

        expect((mockShell!.forwards as Record<string, jest.Mock>).ask).toHaveBeenCalledWith(team.channel_id, target);
        expect(document.querySelector("[data-testid='forward-dialog'] [role='dialog']")).not.toBeNull();
    });

    test("a forward closed after its message was deleted gives focus to the message that follows", async () => {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(6), storedMessage(7), storedMessage(8));
        await settle();
        const target = timelineOf(team.channel_id).messages[1];
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "forward", message: target });
        await settle();

        target.deleted_at = new Date().toISOString();
        await settle();
        document.querySelector("[data-testid='forward-dialog'] [role='dialog']")?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await fadeOut();

        expect(w.find("[data-testid='frame-main'] [data-message-id='7']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-message-id='8']").element);
    });

    test("the forward dialog says what stopped the forward, and it is let go once the connection state shows", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "forward", message: storedMessage(7) });
        await settle();
        const state = (mockShell!.forwards as { state: { stopped: unknown } }).state;

        state.stopped = { text: "Couldn't forward to Facilities: Chat is having trouble right now.", error: { code: "rpc.timeout", severity: "failed" } };
        await settle();
        expect(document.querySelector("[data-testid='fw-refused']")?.textContent).toContain("Couldn't forward to Facilities: Chat is having trouble right now.");

        (mockShell!.state as { connection: { cause: string } }).connection.cause = "ourSide";
        await settle();
        expect(document.querySelector("[data-testid='fw-refused']")).toBeNull();
        expect(state.stopped).toBeNull();
    });

    test("Reply in direct message chosen on a message asks the shell to open its author's direct message with it quoted", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const target = storedMessage(7);

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "replyInDm", message: target });
        await settle();

        expect(mockShell!.replyInDm).toHaveBeenCalledWith(team.channel_id, target, expect.any(Function));
    });
});

// An editor closed, saved or cancelled, gives focus back to the composer of the place it was
// opened in, so the person carries on typing there; Up in the thread's composer edits the newest
// of their replies in that thread.
describe("edit in place", () => {
    const actionsOf = (): Record<string, jest.Mock> => mockShell!.messageActions as Record<string, jest.Mock>;

    test.each([["cancelled", "cancelEdit"], ["saved", "saveEdit"]] as const)("an editor %s gives focus back to the conversation's composer", async (_how, kind) => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const target = storedMessage(7);

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", kind === "saveEdit" ? { kind, message: target, body: "fixed" } : { kind, message: target });
        await settle();
        await settle();

        if (kind === "saveEdit") {
            expect(actionsOf().saveEdit).toHaveBeenCalledWith("fixed", null, target.pieces);
        }
        else {
            expect(actionsOf().cancelEdit).toHaveBeenCalledTimes(1);
        }
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='composer-input']").element);
    });

    test("Up in the thread's empty composer edits the newest of the person's replies in that thread", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();

        await w.get("[data-testid='frame-panel'] [data-testid='composer-input']").trigger("keydown", { key: "ArrowUp" });

        expect(actionsOf().startEditNewest).toHaveBeenCalledWith(team.channel_id, 40);
    });

    // The conversation's composer acts at the newest end, which a window far back does not draw,
    // so Up's edit of the person's newest message, like a send, leaves the window first.
    test("Up in the conversation's empty composer leaves a window far back before it opens the edit", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const closeWindow = mockShell!.timelines.closeWindow as unknown as jest.Mock;
        closeWindow.mockClear();

        await w.get("[data-testid='frame-main'] [data-testid='composer-input']").trigger("keydown", { key: "ArrowUp" });

        expect(closeWindow).toHaveBeenCalledWith(team.channel_id);
        expect(actionsOf().startEditNewest).toHaveBeenCalledWith(team.channel_id);
        expect(closeWindow.mock.invocationCallOrder[0]).toBeLessThan(actionsOf().startEditNewest.mock.invocationCallOrder[0]);
    });

    test("a send from the conversation's composer leaves a window far back before it goes", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const closeWindow = mockShell!.timelines.closeWindow as unknown as jest.Mock;
        closeWindow.mockClear();

        const input = w.get("[data-testid='frame-main'] [data-testid='composer-input']");
        typeText(input.element, "Back at the newest");
        await nextTick();
        await input.trigger("keydown", { key: "Enter" });

        expect(closeWindow).toHaveBeenCalledWith(team.channel_id);
        expect(mockShell!.send).toHaveBeenCalledWith("Back at the newest");
        expect(closeWindow.mock.invocationCallOrder[0]).toBeLessThan((mockShell!.send as unknown as jest.Mock).mock.invocationCallOrder[0]);
    });
});

// Jump to latest in a window far back draws the feed afresh at the newest, so the focus the pill
// had from the keyboard is handed to the new feed, which gives its newest row focus.
describe("Jump to latest from a window far back", () => {
    test("from the keyboard, tells the feed at the newest to give its newest row focus; by the pointer, not", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const feed = (): ReturnType<VueWrapper["findComponent"]> => w.findComponent(MessageFeedComponent);

        feed().vm.$emit("leaveWindow", true);
        await settle();
        expect(mockShell!.timelines.closeWindow).toHaveBeenCalledWith(team.channel_id);
        expect(feed().props("isNewestFocused")).toBe(true);

        feed().vm.$emit("leaveWindow", false);
        await settle();
        expect(feed().props("isNewestFocused")).toBe(false);
    });
});

// A reaction asked for anywhere in the block reaches the shell's reactions with the conversation
// it was asked in, and the picker opens beside what asked for it, one at a time.
describe("reactions", () => {
    const reactionsOf = (): Record<string, jest.Mock> => mockShell!.reactions as Record<string, jest.Mock>;

    test("a press of a message's reaction toggles it in the open conversation", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "react", message: storedMessage(7), code: "pray" });
        await settle();

        expect(reactionsOf().toggleCode).toHaveBeenCalledWith(team.channel_id, 7, "pray");
    });

    test("the picker opens on the church's favorites under what asked for it, fetches the catalog, and a choice reacts, is kept as recent and closes", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const opener = document.createElement("button");
        shellRoot(w).append(opener);

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "openPicker", message: storedMessage(7), opener });
        await settle();

        expect(reactionsOf().loadCatalog).toHaveBeenCalledTimes(1);
        expect(opener.getAttribute("aria-expanded")).toBe("true");
        const cell = pickerOf()?.querySelector<HTMLElement>("[role='grid'] [data-code='pray']");
        expect(cell).not.toBeNull();

        cell?.click();
        await settle();
        await settle();

        expect(reactionsOf().toggleCode).toHaveBeenCalledWith(team.channel_id, 7, "pray");
        expect(reactionsOf().recordRecent).toHaveBeenCalledWith("pray");
        expect(pickerOf()).toBeNull();
        expect(opener.getAttribute("aria-expanded")).toBe("false");
    });

    const pickerOf = (): Element | null => document.querySelector("[role='dialog'][aria-label='Add reaction']");

    test("asked for again by what opened it, closes", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const opener = document.createElement("button");
        shellRoot(w).append(opener);
        const feed = w.findComponent(MessageFeedComponent);

        feed.vm.$emit("messageAction", { kind: "openPicker", message: storedMessage(7), opener });
        await settle();
        expect(pickerOf()).not.toBeNull();

        feed.vm.$emit("messageAction", { kind: "openPicker", message: storedMessage(7), opener });
        await settle();

        expect(pickerOf()).toBeNull();
        expect(opener.getAttribute("aria-expanded")).toBe("false");
    });

    test("marks the reader's reactions as the page holds the message now, after a page replaced it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const timeline = timelineOf(team.channel_id);
        timeline.messages.push(storedMessage(7));
        await settle();
        const opener = document.createElement("button");
        shellRoot(w).append(opener);

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "openPicker", message: timeline.messages[0], opener });
        await settle();
        expect(pickerOf()?.querySelector("[data-code='pray']")?.getAttribute("aria-pressed")).not.toBe("true");

        // A page merge puts a new object in the message's place, carrying the reader's reaction.
        timeline.messages.splice(0, 1, storedMessage(7, { reactions: [{ code: "pray", count: 1, mine: true, emoji: "🙏", image_url: null, label: "folded hands" }] } as Partial<TimelineMessage>));
        await settle();

        expect(pickerOf()?.querySelector("[data-code='pray']")?.getAttribute("aria-pressed")).toBe("true");
    });

    test("closes with the thread drawer it was opened in", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        const opener = document.createElement("button");
        w.get("[data-testid='frame-panel']").element.append(opener);

        w.findComponent(ThreadDrawerComponent).vm.$emit("messageAction", { kind: "openPicker", message: storedMessage(40), opener });
        await settle();
        expect(pickerOf()).not.toBeNull();

        // Focus back on what opened it, as after a quick look, so only the drawer's closing can close the picker.
        opener.focus();
        await settle();
        expect(pickerOf()).not.toBeNull();

        await w.get("[data-testid='frame-panel'] [data-testid='panel-close']").trigger("click");
        await settle();

        expect(pickerOf()).toBeNull();
    });
});

// A message's actions are one box, and its emoji picker a surface of its own beside it, so opening
// the picker changes nothing under the pointer. The box is drawn in the chat's root, so the feed's edges never cut it, yet it belongs to its message's
// row: the pointer or a keyboard's focus on it holds it there. Only one floating layer shows at a
// time, and a box whose column goes leaves focus on something drawn.
describe("the message box", () => {
    const boxes = (): HTMLElement[] => Array.from(document.querySelectorAll<HTMLElement>("[data-testid='message-box']"));
    let focusVisible: jest.SpyInstance | null = null;

    afterEach(() => {
        focusVisible?.mockRestore();
        focusVisible = null;
        delete (window as { matchMedia?: unknown }).matchMedia;
    });

    /** Tells jsdom, which cannot, whether focus came from a keyboard, as :focus-visible says in a browser. */
    function focusIsFromKeyboard(isKeyboard: boolean): void {
        const matches = Element.prototype.matches;
        focusVisible = jest.spyOn(Element.prototype, "matches").mockImplementation(function (this: Element, selector: string) {
            return selector === ":focus-visible" ? isKeyboard : matches.call(this, selector);
        });
    }

    async function openWithMessages(w: VueWrapper, ids: number[]): Promise<void> {
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(...ids.map(id => storedMessage(id)));
        await settle();
    }

    /** The pointer rests on a message until its bar shows. */
    async function rest(w: VueWrapper, id: number): Promise<void> {
        await w.get(`[data-testid='frame-main'] [data-hot-id='${id}']`).trigger("pointerover");
        await new Promise(resolve => setTimeout(resolve, 170));
        await settle();
    }

    async function press(element: Element | null | undefined): Promise<void> {
        (element as HTMLElement).click();
        await settle();
        await settle();
    }

    function isInert(element: Element | null): boolean {
        return !!element?.closest("[inert]");
    }

    test("Add reaction opens the picker beside the bar, which stays exactly as it was; Escape closes it with focus on Add reaction", async () => {
        const w = await mountBlock(1200, true);
        await openWithMessages(w, [7]);
        await rest(w, 7);

        const [box] = boxes();
        const add = box.querySelector<HTMLElement>("[data-testid='action-bar'] button[aria-label='More reactions']") as HTMLElement;
        const labels = (): (string | null)[] => Array.from(box.querySelectorAll("button")).map(button => button.getAttribute("aria-label"));
        const before = labels();

        await press(add);
        expect(boxes()).toEqual([box]);
        expect(labels()).toEqual(before);
        expect(add.getAttribute("aria-expanded")).toBe("true");
        const picker = document.querySelector("[role='dialog'][aria-label='Add reaction']");
        expect(box.contains(picker)).toBe(false);
        expect(document.activeElement).toBe(picker?.querySelector("input[aria-label='Search emoji']"));

        document.activeElement?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await fadeOut();

        expect(document.querySelector("[role='dialog'][aria-label='Add reaction']")).toBeNull();
        expect(boxes()).toEqual([box]);
        expect(add.getAttribute("aria-expanded")).toBe("false");
        expect(document.activeElement).toBe(add);
    });

    test("the pointer moving from the row onto the box keeps it past the grace, a keyboard's focus in it holds it, and focus on the next message takes it there", async () => {
        const w = await mountBlock(1200, true);
        await openWithMessages(w, [7, 8]);
        await rest(w, 7);
        const box = boxes()[0];
        expect(box?.dataset.hotId).toBe("7");

        // Off the feed and onto the box, which the chat's root holds apart from the feed.
        await w.get("[data-testid='frame-main'] [data-testid='message-feed']").trigger("pointerleave");
        box.dispatchEvent(new MouseEvent("pointerover", { bubbles: true }));
        await new Promise(resolve => setTimeout(resolve, 300));
        await settle();
        expect(boxes()).toEqual([box]);

        // A keyboard's focus inside it holds it after the pointer has gone.
        focusIsFromKeyboard(true);
        box.querySelector<HTMLElement>("[data-testid='action-bar'] button")?.focus();
        box.dispatchEvent(new MouseEvent("pointerleave"));
        await new Promise(resolve => setTimeout(resolve, 300));
        await settle();
        expect(boxes()).toEqual([box]);

        w.get<HTMLElement>("[data-testid='frame-main'] [data-message-id='8']").element.focus();
        await fadeOut();
        expect(boxes().map(drawn => drawn.dataset.hotId)).toEqual(["8"]);
    });

    test("raises nothing while another floating layer is open: the composer's emoji picker, a menu, or the drawer's picker", async () => {
        const w = await mountBlock(1200, true);
        await openWithMessages(w, [7]);

        await press(w.get("[data-testid='frame-main'] button[aria-label='Add emoji']").element);
        expect(document.querySelector("[role='dialog'][aria-label='Add emoji']")).not.toBeNull();

        await rest(w, 7);

        expect(w.find("[data-testid='action-bar']").exists()).toBe(false);
        expect(boxes()).toHaveLength(0);
    });

    test("a chip's smile-plus opens the picker on the chip's message, though the bar stood on another", async () => {
        const w = await mountBlock(1200, true);
        const prayed = { reactions: [{ code: "pray", count: 2, mine: false, emoji: "🙏", image_url: null, label: "folded hands" }] } as Partial<TimelineMessage>;
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(7, prayed), storedMessage(8, prayed));
        await settle();
        await rest(w, 7);
        expect(boxes().map(box => box.dataset.hotId)).toEqual(["7"]);

        const smilePlus = w.get<HTMLElement>("[data-testid='frame-main'] [data-message-id='8'] [data-testid='reaction-add']").element;
        await press(smilePlus);

        expect(boxes().map(box => box.dataset.hotId)).toEqual(["8"]);
        expect(document.querySelectorAll("[role='dialog'][aria-label='Add reaction']")).toHaveLength(1);
        expect(smilePlus.getAttribute("aria-expanded")).toBe("true");

        // Drawn from the box's place in the row, which the column moves to the chip's message.
        const guard = document.querySelector("[data-testid='action-bar-guard']");
        expect(guard?.closest("[data-message-id]")?.getAttribute("data-message-id")).toBe("8");
    });

    test("the menu open from a message's box shuts that message's who-reacted card until it closes, and no other message's", async () => {
        const w = await mountBlock(1200, true);
        const prayed = { reactions: [{ code: "pray", count: 2, mine: false, emoji: "🙏", image_url: null, label: "folded hands" }] } as Partial<TimelineMessage>;
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(7, prayed), storedMessage(8, prayed));
        await settle();
        const isCardShut = (id: number): unknown => w.findAllComponents(MessageReactionsComponent)
            .find(reactions => (reactions.props("message") as TimelineMessage).id === id)?.props("isCardDisabled");
        await rest(w, 7);
        expect(isCardShut(7)).toBe(false);

        await press(boxes()[0]?.querySelector("[data-testid='action-bar'] button[aria-label='More actions']"));
        expect(document.querySelector("[role='menu']")).not.toBeNull();

        expect(isCardShut(7)).toBe(true);
        expect(isCardShut(8)).toBe(false);

        document.activeElement?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await fadeOut();

        expect(document.querySelector("[role='menu']")).toBeNull();
        expect(isCardShut(7)).toBe(false);
    });

    test("a room switch with focus in the picker takes it and the box away and leaves focus on something drawn and in reach", async () => {
        const w = await mountBlock(1200, true);
        await openWithMessages(w, [7]);

        // A keyboard reaches the message, then its box, then the picker.
        focusIsFromKeyboard(true);
        w.get<HTMLElement>("[data-testid='frame-main'] [data-message-id='7']").element.focus();
        await settle();
        await press(boxes()[0]?.querySelector("[data-testid='action-bar'] button[aria-label='More reactions']"));
        expect(document.activeElement?.closest("[role='dialog'][aria-label='Add reaction']")).not.toBeNull();

        await openRow(w, dmAnna.channel_id);
        await fadeOut();

        expect(boxes()).toHaveLength(0);
        expect(document.querySelector("[role='dialog'][aria-label='Add reaction']")).toBeNull();
        expect(document.activeElement).not.toBe(document.body);
        expect(isInert(document.activeElement)).toBe(false);
    });

    test("on a phone, the thread's sheet plus opens the thread's own picker as a sheet; a touch rings nothing, a keyboard the first emoji", async () => {
        window.matchMedia = ((query: string) => ({ matches: query.includes("hover: none"), media: query, addEventListener: () => undefined, removeEventListener: () => undefined })) as unknown as typeof window.matchMedia;
        const w = await mountBlock(375, true);
        focusIsFromKeyboard(false);
        await openWithMessages(w, []);
        timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await fadeOut();
        const drawer = w.findComponent(ThreadDrawerComponent);
        const anchor = document.createElement("button");
        w.get("[data-testid='frame-panel']").element.append(anchor);

        drawer.vm.$emit("messageAction", { kind: "openPicker", message: storedMessage(40), opener: anchor });
        await fadeOut();

        const sheet = document.querySelector<HTMLElement>("[role='dialog'][aria-label='Add reaction']");
        expect(sheet).not.toBeNull();
        expect(drawer.findComponent(EmojiPickerComponent).exists()).toBe(true);
        expect(w.findComponent(MessageFeedComponent).findComponent(EmojiPickerComponent).exists()).toBe(false);
        expect(document.activeElement?.getAttribute("role")).not.toBe("gridcell");

        sheet?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await fadeOut();
        focusVisible?.mockRestore();
        focusIsFromKeyboard(true);
        anchor.focus();
        drawer.vm.$emit("messageAction", { kind: "openPicker", message: storedMessage(40), opener: anchor });
        await fadeOut();

        expect(document.activeElement?.getAttribute("role")).toBe("gridcell");
        expect(document.activeElement?.closest("[role='dialog'][aria-label='Add reaction']")).not.toBeNull();
    });
});

// The delete confirm, however it closes, gives focus to the message it was opened for, or after a
// delete to the one beside it, since the More button that opened it left with its bar. The dialog
// fades out, so its buttons are still on the page while focus is put back.
describe("delete confirm", () => {
    const messages = (): Record<string, jest.Mock> => mockShell!.messageActions as Record<string, jest.Mock>;

    /**
     * Opens the confirm on message 7 from a button that then leaves, as the action bar's More does;
     * what it asks about can hold other facts than the feed's plain row.
     */
    async function openConfirm(asked: Record<string, unknown> = {}): Promise<{ w: VueWrapper, row: Element }> {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(6), storedMessage(7), storedMessage(8));
        const target = timelineOf(team.channel_id).messages[1];
        const actions = mockShell!.messageActions as Record<string, unknown>;
        const state = actions.state as { confirmingDelete: unknown };
        actions.cancelDelete = jest.fn(() => {
            state.confirmingDelete = null;
        });
        actions.confirmDelete = jest.fn(async () => {
            state.confirmingDelete = null;
            target.deleted_at = new Date().toISOString();
            return true;
        });
        await settle();

        const more = document.createElement("button");
        shellRoot(w).appendChild(more);
        more.focus();
        state.confirmingDelete = { channelId: team.channel_id, message: { ...target, ...asked } };
        await settle();
        more.remove();

        expect(document.activeElement).toBe(w.get("[data-testid='dialog-cancel']").element);
        return { w, row: w.get("[data-testid='frame-main'] [data-message-id='7']").element };
    }

    // The words are what tells one message from another; one without any is named as a quote of it is.
    test.each([
        ["its words", {}, null],
        ["its photo when it has no words", { body: null, attachments: [{ id: "f1", kind: "image", name: "hall.jpg", type: "image/jpeg", size: 1000, width: 800, height: 600 }] }, "Photo"],
        ["its file when it has no words", { body: null, attachments: [{ id: "f1", kind: "file", name: "plan.pdf", type: "application/pdf", size: 1000 }] }, "File: plan.pdf"]
    ])("the question names the message by %s", async (_what, change, named) => {
        const { w } = await openConfirm(change);

        expect(w.get("[data-testid='dialog-preview']").text()).toBe(named ?? storedMessage(7).body);
    });

    test("Escape gives focus to the message", async () => {
        const { w, row } = await openConfirm();

        await w.get("[data-testid='dialog']").trigger("keydown", { key: "Escape" });
        await fadeOut();

        expect(messages().cancelDelete).toHaveBeenCalledTimes(1);
        expect(document.activeElement).toBe(row);
    });

    test("Cancel gives focus to the message", async () => {
        const { w, row } = await openConfirm();

        await w.get("[data-testid='dialog-cancel']").trigger("click");
        await fadeOut();

        expect(messages().cancelDelete).toHaveBeenCalledTimes(1);
        expect(document.activeElement).toBe(row);
    });

    test("Delete pressed from the keyboard gives focus to the message that follows the one deleted", async () => {
        const { w } = await openConfirm();
        const confirm = w.get("[data-testid='dialog-confirm']").element as HTMLElement;
        confirm.focus();

        // A key on a focused button reaches it as a click.
        await w.get("[data-testid='dialog-confirm']").trigger("click");
        await fadeOut();

        expect(messages().confirmDelete).toHaveBeenCalledTimes(1);
        expect(w.find("[data-testid='frame-main'] [data-message-id='7']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-message-id='8']").element);
    });

    test("a delete refused leaves the message where it was, with the keyboard on it", async () => {
        const { w, row } = await openConfirm();
        const actions = mockShell!.messageActions as Record<string, unknown>;
        actions.confirmDelete = jest.fn(async () => {
            (actions.state as { confirmingDelete: unknown }).confirmingDelete = null;
            return false;
        });

        await w.get("[data-testid='dialog-confirm']").trigger("click");
        await fadeOut();

        expect(w.get("[data-testid='frame-main'] [data-message-id='7']").element).toBe(row);
        expect(document.activeElement).toBe(row);
    });

    /**
     * Opens the confirm on the person's own message 7 by pointer, from its action bar's real More
     * menu, then moves the pointer off the message onto the dialog, as a mouse does. The bar's
     * More is still on the page, in its grace, when the dialog closes, and leaves after.
     */
    let mouseFocus: jest.SpyInstance | null = null;

    afterEach(() => {
        mouseFocus?.mockRestore();
        mouseFocus = null;
    });

    async function openConfirmByPointer(): Promise<VueWrapper> {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        const target = storedMessage(7, { person_alias_guid: "a0000001-0000-4000-8000-000000000000", is_own: true } as Partial<TimelineMessage>);
        timelineOf(team.channel_id).messages.push(target);
        const actions = mockShell!.messageActions as Record<string, unknown>;
        const state = actions.state as { confirmingDelete: unknown };
        actions.askDelete = jest.fn((channelId: string, message: TimelineMessage) => {
            state.confirmingDelete = { channelId, message };
        });
        actions.cancelDelete = jest.fn(() => {
            state.confirmingDelete = null;
        });
        actions.confirmDelete = jest.fn(async () => {
            state.confirmingDelete = null;
            target.deleted_at = new Date().toISOString();
            return true;
        });
        await settle();

        // A mouse's focus never matches :focus-visible in a browser, so it holds no bar; jsdom
        // cannot tell, and is told.
        const matches = Element.prototype.matches;
        mouseFocus = jest.spyOn(Element.prototype, "matches").mockImplementation(function (this: Element, selector: string) {
            return selector === ":focus-visible" ? false : matches.call(this, selector);
        });

        // The pointer rests on the message until its bar shows, then picks Delete from More.
        await w.get("[data-testid='frame-main'] [data-hot-id='7']").trigger("pointerover");
        await new Promise(resolve => setTimeout(resolve, 170));
        await settle();
        (w.get("[data-testid='message-box'] [data-testid='action-bar'] button[aria-label='More actions']").element as HTMLElement).click();
        await settle();
        const item = Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).find(i => i.textContent?.includes("Delete message"));
        item!.click();
        await settle();
        expect(document.activeElement).toBe(w.get("[data-testid='dialog-cancel']").element);

        // The pointer leaves the message for the dialog; the bar is still up for its grace.
        await w.get("[data-testid='frame-main'] [data-testid='message-feed']").trigger("pointerleave");
        await settle();
        expect(w.find("[data-testid='message-box'] [data-testid='action-bar']").exists()).toBe(true);
        return w;
    }

    /** Lets the bar's grace run out and the bar leave, after the dialog's fade. */
    async function barLeaves(): Promise<void> {
        await fadeOut();
        await new Promise(resolve => setTimeout(resolve, 300));
        await settle();
    }

    test("a Cancel click gives focus to the message", async () => {
        const w = await openConfirmByPointer();

        await w.get("[data-testid='dialog-cancel']").trigger("click");
        await barLeaves();

        expect(messages().cancelDelete).toHaveBeenCalledTimes(1);
        expect(w.find("[data-testid='message-box'] [data-testid='action-bar']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-message-id='7']").element);
    });

    test("a Delete click gives focus to the message's tombstone", async () => {
        const w = await openConfirmByPointer();

        await w.get("[data-testid='dialog-confirm']").trigger("click");
        await barLeaves();

        expect(messages().confirmDelete).toHaveBeenCalledTimes(1);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-message-id='7']").element);
    });
});

// Report from a message's menu asks one question over the frame about that message, naming its
// sender; a Chat Administrator's Remove message asks the delete's confirm in a remove's words.
describe("report and remove from a message's menu", () => {
    const sam = "a0000005-0000-4000-8000-000000000000";

    async function shownWith(target: TimelineMessage): Promise<VueWrapper> {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(target);
        await settle();
        return w;
    }

    test("Report opens the question for the message, naming its sender, and Escape gives focus to the message", async () => {
        const target = storedMessage(7, { person_alias_guid: sam, sender_nick_name: "Sam", sender_last_name: "Ortiz" });
        const w = await shownWith(target);
        const reports = mockShell!.reports as Record<string, jest.Mock>;

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "report", message: target });
        await settle();

        expect(reports.ask).toHaveBeenCalledWith({
            kind: "message",
            channelId: team.channel_id,
            messageId: 7,
            person: { person_alias_guid: sam, nick_name: "Sam", last_name: "Ortiz", avatar_url: null }
        });
        expect(w.get("[data-testid='report-dialog'] .chat-dialog-title").text()).toBe("Report this message?");
        expect(w.get("[data-testid='report-dialog'] .chat-dialog-body").text()).toBe("Your organization's chat moderators will see this. Sam won't be told who reported.");

        await w.get("[data-testid='report-dialog'] [data-testid='dialog']").trigger("keydown", { key: "Escape" });
        await fadeOut();

        expect(reports.cancel).toHaveBeenCalledTimes(1);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-message-id='7']").element);
    });

    test("Report with Also block gives focus to the message's quiet line once it is drawn again, as Block does", async () => {
        const target = storedMessage(7, { person_alias_guid: sam, sender_nick_name: "Sam", sender_last_name: "Ortiz" });
        const w = await shownWith(target);
        const reports = mockShell!.reports as Record<string, jest.Mock>;
        const state = reports.state as unknown as { subject: unknown, reason: string | null, isAlsoBlocking: boolean };
        const timeline = timelineOf(team.channel_id);
        reports.confirm.mockImplementationOnce(async () => {
            state.subject = null;
            return "blocked";
        });

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "report", message: target });
        await settle();
        state.reason = "spam";
        state.isAlsoBlocking = true;
        await settle();
        await w.get("[data-testid='report-dialog'] [data-testid='report-confirm']").trigger("click");
        await fadeOut();
        // the screen read again draws the message as someone blocked
        timeline.messages.splice(timeline.messages.findIndex(m => m.id === 7), 1, storedMessage(7, { person_alias_guid: sam, sender_nick_name: null, sender_last_name: null, body: null, blocked: true }));
        await fadeOut();

        const line = w.get("[data-testid='frame-main'] [data-message-id='7']").element;
        expect(line.getAttribute("data-state")).toBe("blocked");
        expect(document.activeElement).toBe(line);
    });

    test("Remove message opens the delete's confirm in a remove's words, naming the channel", async () => {
        const target = storedMessage(7, { person_alias_guid: sam, sender_nick_name: "Sam", sender_last_name: "Ortiz" });
        const w = await shownWith(target);
        const actions = mockShell!.messageActions as Record<string, unknown>;
        const state = actions.state as { confirmingDelete: unknown };
        actions.askRemove = jest.fn((channelId: string, message: TimelineMessage) => {
            state.confirmingDelete = { kind: "remove", channelId, message };
        });

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "remove", message: target });
        await settle();

        expect(actions.askRemove).toHaveBeenCalledWith(team.channel_id, target);
        const dialog = Array.from(document.querySelectorAll<HTMLElement>("[data-testid='dialog']")).find(d => d.textContent?.includes("Remove this message?"));
        expect(dialog).toBeDefined();
        expect(dialog!.querySelector(".chat-dialog-body")?.textContent).toMatch(/^It will be replaced with "Removed by a moderator\." for everyone in .+\.$/);
        expect(dialog!.querySelector("[data-testid='dialog-confirm']")?.textContent?.trim()).toBe("Remove");
    });
});

// The block confirmation is asked after the card or the menu that asked it has closed, so focus goes
// back to what opened the card, else to the message, and is found again on the quiet line the
// message is drawn as once the block has landed.
describe("block confirm focus", () => {
    const sam = "a0000005-0000-4000-8000-000000000000";

    /** Opens the confirmation from message 7's menu, whose More button then leaves with its bar. */
    async function askFromMessage(): Promise<{ w: VueWrapper, target: TimelineMessage }> {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        const target = storedMessage(7, { person_alias_guid: sam, sender_nick_name: "Sam", sender_last_name: "Ortiz" });
        timelineOf(team.channel_id).messages.push(target);
        await settle();

        const more = document.createElement("button");
        shellRoot(w).appendChild(more);
        more.focus();
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "block", message: target });
        await settle();
        more.remove();
        expect(document.activeElement).toBe(w.get("[data-testid='dialog-cancel']").element);
        return { w, target };
    }

    test("Escape after Block from a message's menu gives focus to the message", async () => {
        const { w } = await askFromMessage();

        await w.get("[data-testid='dialog']").trigger("keydown", { key: "Escape" });
        await fadeOut();

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-message-id='7']").element);
    });

    test("Block confirmed from a message's menu gives focus to its quiet line once it is drawn again", async () => {
        const { w } = await askFromMessage();
        const blocks = mockShell!.blocks as Record<string, jest.Mock>;
        const timeline = timelineOf(team.channel_id);
        blocks.confirm.mockImplementationOnce(async () => {
            (blocks.state as unknown as { confirming: unknown }).confirming = null;
            return true;
        });

        await w.get("[data-testid='dialog-confirm']").trigger("click");
        await fadeOut();
        // the screen read again draws the message as someone blocked
        timeline.messages.splice(timeline.messages.findIndex(m => m.id === 7), 1, storedMessage(7, { person_alias_guid: sam, sender_nick_name: null, sender_last_name: null, body: null, blocked: true }));
        await fadeOut();

        const line = w.get("[data-testid='frame-main'] [data-message-id='7']").element;
        expect(line.getAttribute("data-state")).toBe("blocked");
        expect(document.activeElement).toBe(line);
    });

    test("Block confirmed on a reply folded into a run in the drawer gives focus to that run's line, not a later one in the conversation", async () => {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        const timeline = timelineOf(team.channel_id);
        timeline.messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
        mockThreadPages = { newest: [41, 42], older: [] };
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        // the drawer gives its composer focus a moment after it opens, which is over before the block is asked
        await new Promise(resolve => setTimeout(resolve, 150));
        await settle();
        const thread = (mockShell!.threads as unknown as { state: { thread: { replies: TimelineMessage[] } } }).state.thread;
        const blocks = mockShell!.blocks as Record<string, jest.Mock>;
        blocks.confirm.mockImplementationOnce(async () => {
            (blocks.state as unknown as { confirming: unknown }).confirming = null;
            return true;
        });
        w.findComponent(ThreadDrawerComponent).vm.$emit("messageAction", { kind: "block", message: thread.replies[0] });
        await settle();

        await w.get("[data-testid='dialog-confirm']").trigger("click");
        await fadeOut();
        // the screen read again draws Sam's replies as one run and his later message in the conversation
        const asBlocked = { person_alias_guid: sam, sender_nick_name: null, sender_last_name: null, body: null, blocked: true };
        timeline.messages.push(storedMessage(60, asBlocked));
        thread.replies.splice(0, 2, storedMessage(41, { parent_id: 40, ...asBlocked }), storedMessage(42, { parent_id: 40, ...asBlocked }));
        (document.activeElement as HTMLElement | null)?.blur();
        await fadeOut();

        const line = w.get("[data-testid='frame-panel'] [data-reply-id='42']").element;
        expect(line.getAttribute("data-state")).toBe("blocked");
        expect(document.activeElement).toBe(line);
    });

    test("a block confirmed and then the conversation left waits no longer to take focus", async () => {
        const { w } = await askFromMessage();
        const blocks = mockShell!.blocks as Record<string, jest.Mock>;
        const timeline = timelineOf(team.channel_id);
        blocks.confirm.mockImplementationOnce(async () => {
            (blocks.state as unknown as { confirming: unknown }).confirming = null;
            return true;
        });
        await w.get("[data-testid='dialog-confirm']").trigger("click");
        await fadeOut();

        await openRow(w, dmAnna.channel_id);
        await openRow(w, team.channel_id);
        (document.activeElement as HTMLElement | null)?.blur();
        timeline.messages.splice(timeline.messages.findIndex(m => m.id === 7), 1, storedMessage(7, { person_alias_guid: sam, sender_nick_name: null, sender_last_name: null, body: null, blocked: true }));
        await fadeOut();

        expect(document.activeElement).toBe(document.body);
    });

    test("a block confirmed and then the block unmounted waits no longer to take focus", async () => {
        const { w } = await askFromMessage();
        const blocks = mockShell!.blocks as Record<string, jest.Mock>;
        const timeline = timelineOf(team.channel_id);
        blocks.confirm.mockImplementationOnce(async () => {
            (blocks.state as unknown as { confirming: unknown }).confirming = null;
            return true;
        });
        await w.get("[data-testid='dialog-confirm']").trigger("click");
        await fadeOut();

        w.unmount();
        // a wait still running would look at where focus is once the line is drawn
        const focusLooks = jest.spyOn(document, "activeElement", "get");
        timeline.messages.splice(timeline.messages.findIndex(m => m.id === 7), 1, storedMessage(7, { person_alias_guid: sam, sender_nick_name: null, sender_last_name: null, body: null, blocked: true }));
        await fadeOut();

        expect(focusLooks).not.toHaveBeenCalled();
        focusLooks.mockRestore();
    });

    test("Cancel after Block from a card gives focus to what opened the card", async () => {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        // an author's name, as a card opens from
        const anchor = document.createElement("button");
        shellRoot(w).appendChild(anchor);
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: sam, anchor });
        await settle();
        profileOf().state.card = {
            personAliasGuid: sam,
            channelId: team.channel_id,
            person: { person_alias_guid: sam, nick_name: "Sam", last_name: "Ortiz", avatar_url: null, is_self: false, is_leader: false, is_blocked: false, details: null, can_message: true, dm_channel_id: null }
        } as never;
        await settle();
        // Block is in the card's More, which opens its menu first
        document.querySelector<HTMLElement>("[data-testid='profile-more']")!.click();
        await settle();
        const block = document.querySelector<HTMLElement>("[data-key='block']")!;
        block.focus();
        block.click();
        await settle();
        expect(document.activeElement).toBe(w.get("[data-testid='dialog-cancel']").element);

        await w.get("[data-testid='dialog-cancel']").trigger("click");
        await fadeOut();

        expect(document.activeElement).toBe(anchor);
    });
});

describe("Browse channels", () => {
    const volunteers: SidebarRow = sidebarRow({ channel_id: "c0000011-0000-4000-8000-000000000000", name: "Volunteers", is_public: true, is_member: false });

    /** A directory row of the room above, in the shape chat_list_directory answers. */
    function listVolunteers(): void {
        const directory = roomsOf().state.directory;
        directory.rows = [{ channel_id: volunteers.channel_id, name: "Volunteers", icon_url: null, campus_id: null, is_member: false, can_post_code: null, description: null, group_type_name: null }];
        directory.total = 1;
        directory.emptyKind = null;
    }

    test("opens from the sidebar's Browse row in the conversation's place, the conversation inert under it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();

        const main = w.get("[data-testid='frame-main']");
        const view = main.get("[data-testid='main-view']");
        expect(view.attributes("data-kind")).toBe("directory");
        expect(view.find("[data-testid='channel-directory']").exists()).toBe(true);
        expect(main.get("[data-testid='frame-conversation']").attributes("inert")).toBeDefined();
        expect(roomsOf().openDirectory).toHaveBeenCalledTimes(1);
        expect(w.get("[data-testid='sidebar-browse']").attributes("aria-current")).toBe("true");
        expect(document.activeElement).toBe(view.get("[data-testid='directory-search']").element);
    });

    test("opens from the Channels heading's plus too", async () => {
        const w = await mountBlock(1200);

        await w.get("[data-testid='section-browse']").trigger("click");
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(true);
    });

    test("closes from its X, giving the conversation back", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();

        await w.get("[data-testid='directory-close']").trigger("click");
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(w.get("[data-testid='frame-conversation']").attributes("inert")).toBeUndefined();
        expect(roomsOf().closeDirectory).toHaveBeenCalled();
    });

    /** Opens Browse over a conversation with the room above listed, and chooses its row. */
    async function previewVolunteers(): Promise<VueWrapper> {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        listVolunteers();
        await settle();
        await w.get("[data-testid='directory-row-open']").trigger("click");
        await settle();
        return w;
    }

    // A search answering behind the question can change the channel previewed, whose Leave this then is not.
    test("Leave's question stays about the channel it was asked for when another takes the preview", async () => {
        const leaveChannel = jest.fn(async () => ({ code: "ok", isPending: false }));
        const w = await mountBlock(1440);
        const choir = sidebarRow({ channel_id: "c0000021-0000-4000-8000-000000000000", name: "Choir", title: "Choir" });
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(choir);
        useRealRooms({ leaveChannel }, [team, choir]);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();
        w.findComponent(ChannelDirectoryComponent).vm.$emit("preview", team.channel_id);
        await settle();
        await w.get("[data-testid='join-leave']").trigger("click");
        await settle();

        w.findComponent(ChannelDirectoryComponent).vm.$emit("preview", choir.channel_id);
        await settle();
        expect(w.get("[data-testid='directory-preview-name']").text()).toBe("Choir");
        expect(questionTitle()).toBe("Leave Worship Team?");
        answerQuestion("Leave");
        await settle();

        expect(leaveChannel.mock.calls).toEqual([[team.channel_id]]);
    });

    // After a reload a hidden channel has no sidebar row, and its facts are read only as it opens.
    test("Leave in Browse asks and leaves a channel the person has hidden, which only Browse lists", async () => {
        const leaveChannel = jest.fn(async () => ({ code: "ok", isPending: false }));
        const w = await mountBlock(1440);
        const choir = sidebarRow({ channel_id: "c0000021-0000-4000-8000-000000000000", name: "Choir", title: "Choir" });
        useRealRooms({ leaveChannel }, [choir]);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();
        await w.get("[data-testid='directory-row-open']").trigger("click");
        await settle();

        await w.get("[data-testid='join-leave']").trigger("click");
        await settle();
        expect(questionTitle()).toBe("Leave Choir?");
        answerQuestion("Leave");
        await settle();

        expect(leaveChannel.mock.calls).toEqual([[choir.channel_id]]);
        expect(w.get("[data-testid='directory-preview'] [data-testid='join-channel']").text()).toBe("Join channel");
    });

    /** Confirms Leave in Browse, holding the answer while the person can still go back. */
    async function leaveFromPreview(width: number) {
        let answer!: () => void;
        const pending = new Promise<void>(resolve => { answer = resolve; });
        const w = await mountBlock(width);
        await openRow(w, team.channel_id);
        if (width === 390) {
            await w.get("[data-testid='header-back']").trigger("click");
            await settle();
        }

        const state = mockShell!.state as { activeChannelId: string | null };
        useRealRooms({
            leaveChannel: async () => {
                await pending;
                return { code: "ok", isPending: false };
            }
        });
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();
        await w.get("[data-testid='directory-row-open']").trigger("click");
        await w.get("[data-testid='join-leave']").trigger("click");
        answerQuestion("Leave");
        return { w, state, answer };
    }

    test.each([[390, false], [390, true], [1440, false], [1440, true]] as const)("leaving behind Browse keeps Join at %i, membership update first %s", async (width, syncFirst) => {
        const { w, state, answer } = await leaveFromPreview(width);
        if (syncFirst) {
            state.activeChannelId = null;
            await nextTick();
        }
        answer();
        await settle();

        expect(state.activeChannelId).toBe(dmAnna.channel_id);
        expect(w.get("[data-testid='directory-preview'] [data-testid='join-channel']").text()).toBe("Join channel");
    });

    test.each([390, 1440])("Back to the Browse list while Leave is pending keeps the list open at %i", async width => {
        const { w, state, answer } = await leaveFromPreview(width);
        if (width === 390) {
            await w.get("[data-testid='directory-preview-back']").trigger("click");
        }
        else {
            // The wide split view has no chevron. Give the frame the same return to the list.
            w.findComponent(ChannelDirectoryComponent).vm.$emit("preview", null);
        }
        await settle();
        expect(w.find("[data-testid='directory-preview']").exists()).toBe(false);

        answer();
        await settle();

        expect(state.activeChannelId).toBe(dmAnna.channel_id);
        expect(w.get("[data-testid='directory-list-pane']").attributes("inert")).toBeUndefined();
    });

    test("a reply count in Browse opens the thread over the previewed conversation", async () => {
        const w = await previewVolunteers();
        timelineOf(volunteers.channel_id).messages.push(storedMessage(41, { channel_id: volunteers.channel_id, reply_count: 1 }));
        await settle();

        await w.get("[data-testid='directory-preview'] [data-testid='thread-summary']").trigger("click");
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(mockShell!.state.activeChannelId).toBe(volunteers.channel_id);
        expect((mockShell!.threads as Record<string, jest.Mock>).openThread).toHaveBeenCalledWith(volunteers.channel_id, 41);
        expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
    });

    test("hands the search, the filters, and the preview's Join and Leave on to the rooms", async () => {
        const w = await previewVolunteers();

        await w.get("[data-testid='directory-search']").setValue("vol");
        await w.get("[data-testid='directory-show-option'][data-value='notJoined']").trigger("click");
        await w.get("[data-testid='directory-preview'] [data-testid='join-channel']").trigger("click");
        // Leave asks first; that the question's yes leaves the room is the next cells' to say
        w.findComponent(ChannelDirectoryComponent).vm.$emit("leave", volunteers.channel_id, () => null);

        expect(roomsOf().setQuery).toHaveBeenCalledWith("vol");
        expect(roomsOf().setShow).toHaveBeenCalledWith("notJoined");
        expect(roomsOf().join).toHaveBeenCalledWith(volunteers.channel_id);
        expect(roomsOf().askLeave).toHaveBeenCalledWith(volunteers.channel_id);
        expect(roomsOf().leave).not.toHaveBeenCalled();
    });

    test("choosing a row previews its room in place, read only, the conversation underneath kept", async () => {
        mockTimelines.set(volunteers.channel_id, reactive({ messages: [storedMessage(41, { channel_id: volunteers.channel_id, body: "Sign-ups are open" })], isLoaded: true, hasMore: false, readCursor: null, unreadCount: 0, firstUnreadId: null, isBehind: false, verifiedThrough: 41 }));
        const w = await previewVolunteers();

        // The view stays open on the list, with the room's preview beside it reading its history.
        expect(w.find("[data-testid='main-view']").exists()).toBe(true);
        const preview = w.get("[data-testid='directory-preview']");
        expect(preview.attributes("data-channel-id")).toBe(volunteers.channel_id);
        expect(mockShell!.readPreview).toHaveBeenLastCalledWith(volunteers.channel_id);
        const feed = w.findAllComponents(MessageFeedComponent).find(f => preview.element.contains(f.element))!;
        expect(feed.props("isPreviewing")).toBe(true);
        expect(feed.props("timeline")).toBe(mockTimelines.get(volunteers.channel_id));
        expect(preview.text()).toContain("Sign-ups are open");

        // It is not the room on screen: nothing opens, no sidebar row stands in, nothing is read.
        expect(mockShell!.selectChannel).toHaveBeenCalledTimes(1);
        expect(roomsOf().previewRoom).not.toHaveBeenCalled();
        feed.vm.$emit("seen", 41);
        feed.vm.$emit("markRead", 41);
        expect(mockShell!.seen).not.toHaveBeenCalled();
        expect(mockShell!.markRead).not.toHaveBeenCalled();
    });

    test("a join that lands reads the preview's history again, for the door's line", async () => {
        const w = await previewVolunteers();
        roomsOf().join.mockImplementation(async (channelId: string) => {
            roomsOf().state.joins[channelId] = { kind: "joined", isFresh: true };
        });

        await w.get("[data-testid='directory-preview'] [data-testid='join-channel']").trigger("click");
        await settle();

        expect((mockShell!.readPreview as jest.Mock).mock.calls.filter(call => call[0] === volunteers.channel_id)).toHaveLength(2);
    });

    // A join Rock made that the platform has not taken yet lands later, once a sidebar reload
    // shows the membership; the preview reads its history again then, as for a join that lands at once.
    test("a pending join reads the preview's history again once it lands", async () => {
        const w = await previewVolunteers();
        roomsOf().join.mockImplementation(async (channelId: string) => {
            roomsOf().state.joins[channelId] = { kind: "pending" };
        });

        await w.get("[data-testid='directory-preview'] [data-testid='join-channel']").trigger("click");
        await settle();
        expect((mockShell!.readPreview as jest.Mock).mock.calls.filter(call => call[0] === volunteers.channel_id)).toHaveLength(1);

        roomsOf().state.joins[volunteers.channel_id] = { kind: "joined", isFresh: false };
        await settle();

        expect((mockShell!.readPreview as jest.Mock).mock.calls.filter(call => call[0] === volunteers.channel_id)).toHaveLength(2);
    });

    // The preview's feed stands in for its history; a read that failed says so in its place, as
    // Browse's list does, with Try again reading it again, never a skeleton pulsing for good.
    test("a preview whose read failed draws the empty state with Try again in the feed's place, which reads it again", async () => {
        const w = await previewVolunteers();
        const state = mockShell!.state as { preview: Record<string, unknown> };
        state.preview = { channelId: volunteers.channel_id, isLoading: false, error: { code: "rpc.unavailable", severity: "failed" } };
        await settle();

        const preview = w.get("[data-testid='directory-preview']");
        expect(preview.find("[data-testid='preview-error']").exists()).toBe(true);
        expect(preview.find("[data-testid='history-skeleton']").exists()).toBe(false);

        await preview.get("[data-testid='preview-retry']").trigger("click");
        await settle();

        expect((mockShell!.readPreview as jest.Mock).mock.calls.filter(call => call[0] === volunteers.channel_id)).toHaveLength(2);
    });

    test("Open makes the previewed room the conversation and closes the view, letting the preview go", async () => {
        const w = await previewVolunteers();

        w.findComponent(ChannelDirectoryComponent).vm.$emit("open", volunteers.channel_id);
        await settle();

        expect(roomsOf().previewRoom).toHaveBeenCalledWith(volunteers.channel_id);
        expect(mockShell!.selectChannel).toHaveBeenLastCalledWith(volunteers.channel_id);
        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(mockShell!.readPreview).toHaveBeenLastCalledWith(null);
    });

    test("closing the view lets the preview go", async () => {
        const w = await previewVolunteers();

        await w.get("[data-testid='directory-close']").trigger("click");
        await settle();

        expect(mockShell!.readPreview).toHaveBeenLastCalledWith(null);
    });
});

describe("a channel the person has not joined", () => {
    const volunteers: SidebarRow = sidebarRow({ channel_id: "c0000011-0000-4000-8000-000000000000", name: "Volunteers", is_public: true, is_member: false });

    async function openVolunteers(width = 1200): Promise<VueWrapper> {
        const w = await mountBlock(width);
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(volunteers);
        await settle();
        await openRow(w, volunteers.channel_id);
        return w;
    }

    async function openVolunteerThread(width = 1200): Promise<VueWrapper> {
        const w = await openVolunteers(width);
        timelineOf(volunteers.channel_id).messages.push(storedMessage(40, { reply_count: 1 }));
        await settle();
        await w.get("[data-testid='thread-summary']").trigger("click");
        await settle();
        return w;
    }

    test.each([1200, 390])("joining from the thread keeps focus in the thread at width %i", async width => {
        const w = await openVolunteerThread(width);
        const panel = w.get("[data-testid='frame-panel']");
        const button = panel.get("[data-testid='join-channel']");
        (button.element as HTMLElement).focus();
        await button.trigger("click");

        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(rows.findIndex(r => r.channel_id === volunteers.channel_id), 1, { ...volunteers, is_member: true });
        await settle();

        const target = width === 390 ? "panel-back" : "composer-input";
        expect(document.activeElement).toBe(panel.get(`[data-testid='${target}']`).element);
    });

    test("the thread shares the room's Join and posting rights as they arrive", async () => {
        const w = await openVolunteerThread();
        const panel = w.get("[data-testid='frame-panel']");
        const main = w.get("[data-testid='frame-main']");
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        const index = rows.findIndex(row => row.channel_id === volunteers.channel_id);
        function expectReading(): void {
            expect(panel.find("[data-testid='thread-follow']").exists()).toBe(false);
            expect(panel.find("[data-testid='composer-input']").exists()).toBe(false);
        }

        expectReading();
        await panel.get("[data-testid='join-channel']").trigger("click");
        expect(roomsOf().join).toHaveBeenCalledWith(volunteers.channel_id);

        rows.splice(index, 1);
        await settle();
        expect(main.find("[data-testid='composer-input']").exists()).toBe(true);
        expect(panel.find("[data-testid='composer-input']").exists()).toBe(true);

        rows.push({ ...volunteers, is_member: true, can_post: false, can_post_code: "authz.leaders_only", can_post_reason: "Only leaders can post." });
        await settle();
        expect(panel.find("[data-testid='thread-follow']").exists()).toBe(true);
        expect(panel.find("[data-testid='composer-input']").exists()).toBe(false);
        expect(panel.get("[data-testid='composer-locked']").text()).toBe("Only leaders can post.");

        rows.splice(index, 1, { ...volunteers, is_member: true, can_post: true });
        await settle();
        expect(panel.find("[data-testid='thread-follow']").exists()).toBe(true);
        expect(panel.find("[data-testid='composer-input']").exists()).toBe(true);
    });

    test("shows the join bar in the composer's place, which joins through the rooms", async () => {
        const w = await openVolunteers();

        const main = w.get("[data-testid='frame-main']");
        expect(main.find("[data-testid='composer-input']").exists()).toBe(false);
        expect(main.get("[data-testid='join-bar-title']").text()).toBe("You're previewing Volunteers");

        await main.get("[data-testid='join-channel']").trigger("click");
        expect(roomsOf().join).toHaveBeenCalledWith(volunteers.channel_id);
    });

    test("draws the join bar in the state the room's Join is in", async () => {
        const w = await openVolunteers();

        roomsOf().state.joins[volunteers.channel_id] = { kind: "pending" };
        await settle();

        expect(w.get("[data-testid='join-bar']").attributes("data-state")).toBe("pending");
    });

    test("gives the composer back once joined, which enters from below", async () => {
        const w = await openVolunteers();

        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(rows.findIndex(r => r.channel_id === volunteers.channel_id), 1, { ...volunteers, is_member: true });
        await settle();

        const main = w.get("[data-testid='frame-main']");
        expect(main.find("[data-testid='join-bar']").exists()).toBe(false);
        expect(main.get(".chat-composer").classes()).toContain("is-entering");
    });

    test("moves focus from the join bar to the composer once joined, as the design does on a wide screen", async () => {
        const w = await openVolunteers();
        (w.get("[data-testid='join-channel']").element as HTMLElement).focus();

        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(rows.findIndex(r => r.channel_id === volunteers.channel_id), 1, { ...volunteers, is_member: true });
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='composer-input']").element);
    });

    test("on a wide screen moves focus from the join bar to the conversation's title when the room cannot be posted in, as there is no input to take it", async () => {
        const w = await openVolunteers();
        (w.get("[data-testid='join-channel']").element as HTMLElement).focus();

        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(rows.findIndex(r => r.channel_id === volunteers.channel_id), 1, { ...volunteers, is_member: true, can_post: false, can_post_code: "rpc.not_allowed", can_post_reason: "Only leaders can post in Volunteers." });
        await settle();

        expect(w.find("[data-testid='frame-main'] [data-testid='composer-input']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='header-details']").element);
    });

    test("on a phone moves focus from the join bar to the conversation's title, never raising the keyboard", async () => {
        const w = await mountBlock(390);
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(volunteers);
        await settle();
        await openRow(w, volunteers.channel_id);
        (w.get("[data-testid='join-channel']").element as HTMLElement).focus();

        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(rows.findIndex(r => r.channel_id === volunteers.channel_id), 1, { ...volunteers, is_member: true });
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='header-details']").element);
    });

    test("leaves focus alone after a join when the person was elsewhere", async () => {
        const w = await openVolunteers();
        const search = w.get("[data-testid='sidebar-search']").element as HTMLElement;
        search.focus();

        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(rows.findIndex(r => r.channel_id === volunteers.channel_id), 1, { ...volunteers, is_member: true });
        await settle();

        expect(document.activeElement).toBe(search);
    });

    // The rooms speak through the shell's announce, which the block gives the chat's one voice.
    test("speaks what the rooms say about a join while Browse channels is closed", async () => {
        const w = await openVolunteers();
        expect(w.find("[data-testid='main-view']").exists()).toBe(false);

        mockShellOptions?.announce?.("You're in Volunteers. It can take a few seconds to show up.");
        await settle();

        expect(w.get("[data-testid='announcer-polite']").text()).toBe("You're in Volunteers. It can take a few seconds to show up.");
    });

    test("the composer's re-entry only fades in under reduced motion", () => {
        // It rises by the sheet's rise, which is nothing under reduced motion, so the one
        // enter motion is a fade there and the composer keeps no reduced rule of its own.
        const source = readFileSync(join(__dirname, "../../../../src/Communication/Chat/ChatShell/frame.partial.obs"), "utf8");
        const rule = /\.chat-composer\.is-entering\s*\{([^}]*)\}/.exec(source)?.[1] ?? "";

        expect(rule).not.toMatch(/--chat-rise:/);
        expect(rule).toMatch(/animation:\s*chat-enter /);
        expect(reducedMotionRules("../../../../src/Communication/Chat/ChatShell/frame.partial.obs").some(r => /\.chat-composer\.is-entering/.test(r.selector))).toBe(false);
    });

    test("never shows the join bar in a channel the person is in, whose composer is simply there", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        expect(w.find("[data-testid='join-bar']").exists()).toBe(false);
        expect(w.get("[data-testid='frame-main'] .chat-composer").classes()).not.toContain("is-entering");
    });

    test("tells the feed when the room's Join was refused, for its intro", async () => {
        const w = await openVolunteers();
        expect(w.getComponent(MessageFeedComponent).props("isJoinRefused")).toBe(false);

        roomsOf().state.joins[volunteers.channel_id] = { kind: "refused", text: "You can't join this channel." };
        await settle();

        expect(w.getComponent(MessageFeedComponent).props("isJoinRefused")).toBe(true);
    });

    test("a refusal's Browse channels opens the directory", async () => {
        const w = await openVolunteers();
        roomsOf().state.joins[volunteers.channel_id] = { kind: "refused", text: "You can't join this channel." };
        await settle();

        await w.get("[data-testid='join-bar-browse']").trigger("click");
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(true);
    });
});

// Message search, split by where it is opened: the header's Search in the panel column searches
// the open conversation alone, and Activity's field searches every conversation over its tabs,
// opened from Activity's button and from the end of the header's results with their words.
describe("message search", () => {
    const hikers: SidebarRow = sidebarRow({ channel_id: "c0000012-0000-4000-8000-000000000000", name: "Hikers", is_public: true, is_member: false });

    function searchOf(): { state: Record<string, unknown> } & Record<string, jest.Mock> {
        return mockShell!.search as ReturnType<typeof searchOf>;
    }

    function found(channelId: string, id: number, parentId: number | null = null): Record<string, unknown> {
        return { channel_id: channelId, parent_id: parentId, message: storedMessage(id, { body: "the hike", pieces: [{ type: "text", text: "the hike" }] }), highlights: ["hike"] };
    }

    const hikersRoom = { channel_id: hikers.channel_id, room_kind: "channel", channel_type: "shared", is_public: true, title: "Hikers", people: [], icon_url: null };

    /** Opens Activity from its button and runs the words in its field, as a person searches every conversation. */
    async function searchFromActivity(w: VueWrapper, words: string): Promise<void> {
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
        const field = w.get("[data-testid='activity-search-field'] input");
        (field.element as HTMLInputElement).focus();
        await field.setValue(words);
        await field.trigger("keydown", { key: "Enter" });
        await settle();
    }

    test("the header's Search opens the panel on the conversation alone, with no scope to choose and its field focused", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        await w.get("[data-testid='header-search']").trigger("click");
        await settle();

        expect(searchOf().begin).toHaveBeenCalledWith({ scope: "conversation", channelId: team.channel_id });
        const panel = w.get("[data-testid='frame-panel']");
        expect(panel.find("[data-testid='search-panel']").exists()).toBe(true);
        expect(panel.get("[data-testid='panel-title']").text()).toBe("Search");
        expect(panel.find("[data-testid='search-scope']").exists()).toBe(false);
        expect(w.get("[data-testid='header-search']").attributes("aria-expanded")).toBe("true");
        expect(document.activeElement).toBe(panel.get("[data-testid='search-field'] input").element);

        await w.get("[data-testid='header-search']").trigger("click");
        await settle();
        expect(searchOf().close).toHaveBeenCalledTimes(1);
        expect(document.activeElement).toBe(w.get("[data-testid='header-search']").element);
    });

    test("Activity draws its search field over its tabs, and opens with focus on its tab, as a phone's keyboard would cover Mentions", async () => {
        for (const width of [1200, 390]) {
            const w = await mountBlock(width);

            await w.get("[data-testid='sidebar-activity']").trigger("click");
            await settle();

            const field = w.get("[data-testid='frame-panel'] [data-testid='activity-search-field'] input");
            expect(field.attributes("placeholder")).toBe("Search all conversations");
            expect(field.attributes("aria-label")).toBe("Search all conversations");
            expect(searchOf().begin).toHaveBeenLastCalledWith({ scope: "all", channelId: null });
            const order = w.findAll("[data-testid='frame-panel'] [data-testid='activity-search-field'], [data-testid='frame-panel'] [data-testid='activity-tab']").map(e => e.attributes("data-testid"));
            expect(order).toEqual(["activity-search-field", "activity-tab", "activity-tab", "activity-tab"]);
            expect(w.findAll("[data-testid='activity-tab']").map(tab => tab.text())).toEqual(["Mentions", "Threads", "Scheduled"]);
            expect(document.activeElement).toBe(w.get("[data-testid='activity-tab'][data-value='mentions']").element);

            wrapper?.unmount();
            wrapper = null;
        }
    });

    test("Enter in Activity's field searches every conversation, its results in the tabs' place, and clearing the field brings the tabs back", async () => {
        const w = await mountBlock(1200);
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
        const field = w.get("[data-testid='activity-search-field'] input");

        await field.setValue("hike");
        expect(searchOf().setQuery).toHaveBeenLastCalledWith("hike");
        expect(searchOf().run).not.toHaveBeenCalled();
        expect(w.find("[data-testid='activity-tab']").exists()).toBe(true);

        await field.trigger("keydown", { key: "Enter" });
        Object.assign(searchOf().state, { rows: [found(hikers.channel_id, 2)], rooms: { [hikers.channel_id]: hikersRoom } });
        await settle();

        expect(searchOf().run).toHaveBeenCalledTimes(1);
        const panel = w.get("[data-testid='frame-panel']");
        expect(panel.find("[data-testid='activity-tab']").exists()).toBe(false);
        expect(panel.find("[data-testid='search-panel']").exists()).toBe(true);
        expect(panel.get("[data-testid='panel-title']").text()).toBe("Search");
        expect(panel.find("[data-testid='search-from']").exists()).toBe(true);
        expect(panel.get("[data-testid='search-row-room']").text()).toBe("Hikers");
        expect(panel.findAll("[data-testid='activity-search-field'] input")).toHaveLength(1);
        expect(panel.find("[data-testid='search-field']").exists()).toBe(false);

        await panel.get("[data-testid='activity-search-field'] button[aria-label='Clear search']").trigger("click");
        await settle();

        expect(searchOf().begin).toHaveBeenLastCalledWith({ scope: "all", channelId: null });
        expect(panel.find("[data-testid='search-panel']").exists()).toBe(false);
        expect(panel.find("[data-testid='activity-tab']").exists()).toBe(true);
    });

    test("Escape in Activity's field or on its tabs closes Activity, as it closes the header's search, focus back on what opened it", async () => {
        const w = await mountBlock(1200);
        await searchFromActivity(w, "hike");
        const field = w.get("[data-testid='activity-search-field'] input");
        expect(document.activeElement).toBe(field.element);

        field.element.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
        await settle();

        const activity = w.get("[data-testid='sidebar-activity']");
        expect(activity.attributes("aria-expanded")).toBe("false");
        expect(searchOf().close).toHaveBeenCalled();
        expect(w.get("[data-testid='frame-panel']").element.contains(document.activeElement)).toBe(false);
        expect(document.activeElement).not.toBe(document.body);

        await activity.trigger("click");
        await settle();
        const tab = w.get("[data-testid='activity-tab'][data-value='mentions']").element;
        expect(document.activeElement).toBe(tab);

        tab.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
        await settle();

        expect(activity.attributes("aria-expanded")).toBe("false");
        expect(document.activeElement).toBe(activity.element);
    });

    test("the header's results end with a way to search every conversation, which opens Activity's search with the same words", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-search']").trigger("click");
        await settle();
        Object.assign(searchOf().state, { query: "hike", ranQuery: "hike", rows: [found(team.channel_id, 2)] });
        await settle();

        // Activating the button without a pointer can leave the caret in the box.
        (w.get("[data-testid='frame-main'] [data-testid='composer-input']").element as HTMLElement).focus();
        await w.get("[data-testid='search-widen']").trigger("click");
        await settle();

        expect(searchOf().begin).toHaveBeenLastCalledWith({ scope: "all", channelId: null, query: "hike" });
        const panel = w.get("[data-testid='frame-panel']");
        expect(panel.get("[data-testid='panel-title']").text()).toBe("Search");
        expect(panel.find("[data-testid='search-panel']").exists()).toBe(true);
        expect(w.get("[data-testid='header-search']").attributes("aria-expanded")).toBe("false");

        await panel.get("[data-testid='panel-close']").trigger("click");
        await settle();
        expect(document.activeElement).toBe(w.get("[data-testid='sidebar-activity']").element);
    });

    test("a result in a public room with no sidebar row opens with its Join bar, before the room's facts land", async () => {
        const w = await mountBlock(1200);
        await searchFromActivity(w, "hike");
        Object.assign(searchOf().state, { ranQuery: "hike", rows: [found(hikers.channel_id, 2)], rooms: { [hikers.channel_id]: hikersRoom } });
        await settle();

        await w.get("[data-testid='search-row-open']").trigger("click");
        await settle();

        // the room's facts are never answered here, so the bar is drawn from the stand-in row alone
        expect(roomsOf().state.facts[hikers.channel_id]).toBeUndefined();
        expect(searchOf().opened).toHaveBeenCalledWith(2);
        const main = w.get("[data-testid='frame-main']");
        expect(main.get("[data-testid='join-bar-title']").text()).toBe("You're previewing Hikers");
        expect(main.find("[data-testid='composer-input']").exists()).toBe(false);
        expect(w.get("[data-testid='frame-panel']").find("[data-testid='search-panel']").exists()).toBe(true);
    });

    // In a narrow window the results are laid over the conversation, so the message a result lands
    // on would be beneath them, out of sight: they give way to the landing. In a wide one they sit
    // beside the conversation and stay.
    test("on a tablet, a result closes the results laid over the conversation to show its landing, and beside the conversation they stay", async () => {
        const w = await mountBlock(712);
        await openRow(w, team.channel_id);
        await searchFromActivity(w, "hike");
        Object.assign(searchOf().state, { ranQuery: "hike", rows: [found(team.channel_id, 2)] });
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-over")).toBe("true");

        await w.get("[data-testid='search-row-open']").trigger("click");
        await settle();

        const frame = w.get("[data-testid='chat-frame']");
        expect(searchOf().opened).toHaveBeenCalledWith(2);
        expect(frame.attributes("data-panel-open")).toBe("false");
        expect(frame.find("[data-testid='scrim']").exists()).toBe(false);
        expect(isPaneHidden(w, "frame-main")).toBe(false);

        FakeResizeObserver.resize(1200);
        await searchFromActivity(w, "hike");
        Object.assign(searchOf().state, { ranQuery: "hike", rows: [found(team.channel_id, 2)] });
        await settle();
        await w.get("[data-testid='search-row-open']").trigger("click");
        await settle();

        expect(frame.attributes("data-panel-over")).toBeUndefined();
        expect(frame.attributes("data-panel-open")).toBe("true");
        expect(w.get("[data-testid='frame-panel']").find("[data-testid='search-panel']").exists()).toBe(true);
    });

    test("a reply found opens in its thread with a way back to Search", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-search']").trigger("click");
        await settle();
        Object.assign(searchOf().state, { ranQuery: "hike", rows: [found(team.channel_id, 41, 40)] });
        await settle();

        await w.get("[data-testid='search-row-open']").trigger("click");
        await settle();

        expect((mockShell!.threads as Record<string, jest.Mock>).openThread).toHaveBeenCalledWith(team.channel_id, 40);
        const back = w.get("[data-testid='frame-panel'] [data-testid='panel-back']");
        expect(back.attributes("aria-label")).toBe("Back to Search");

        await back.trigger("click");
        await settle();
        expect(w.get("[data-testid='frame-panel']").find("[data-testid='search-panel']").exists()).toBe(true);
        expect(searchOf().close).not.toHaveBeenCalled();
    });

    test("a reply found by Activity's search opens in its thread with a way back to its results, titled Search", async () => {
        const w = await mountBlock(1200);
        await searchFromActivity(w, "hike");
        Object.assign(searchOf().state, { rows: [found(team.channel_id, 41, 40)] });
        await settle();

        await w.get("[data-testid='search-row-open']").trigger("click");
        await settle();

        const back = w.get("[data-testid='frame-panel'] [data-testid='panel-back']");
        expect(back.attributes("aria-label")).toBe("Back to Search");

        await back.trigger("click");
        await settle();
        const panel = w.get("[data-testid='frame-panel']");
        expect(panel.get("[data-testid='panel-title']").text()).toBe("Search");
        expect(panel.find("[data-testid='search-panel']").exists()).toBe(true);
    });

    // From's suggestions before a name is typed are the open conversation's people, which belong to
    // a search of that conversation alone. A search of every conversation is about none of them.
    test("From suggests the open conversation's people in its own Search, and none in Activity's search of every conversation", async () => {
        const w = await mountBlock(1200);
        await openRow(w, dmAnna.channel_id);

        await w.get("[data-testid='header-search']").trigger("click");
        await settle();
        expect(w.getComponent(SearchPanelComponent).props("fromPeople")).toEqual(dmAnna.dm_people);

        await searchFromActivity(w, "hike");
        expect(w.getComponent(SearchPanelComponent).props("fromPeople")).toEqual([]);
    });

    // Failures of one cause share its code, and the notices keep one for each code. While they wait
    // unseen, neither may take the other's place: one sentence then stands for both.
    test.each([["thumbs up, then Mark unread", false], ["Mark unread, then thumbs up", true]])("two different failures while chat is offline, %s, are told in one sentence for both", async (_order, isReversed) => {
        const w = await mountBlock(1200);
        const connection = (mockShell!.state as { connection: { cause: string } }).connection;
        connection.cause = "offline";
        await settle();
        const words = ["Chat is having trouble right now. Try again in a moment.", "Couldn't mark unread. Try again in a moment."];
        for (const text of isReversed ? words.reverse() : words) {
            mockShellOptions!.notify!({ code: "rpc.transport", text, icon: "alert", tone: "failure", error: { code: "rpc.transport", severity: "failed" } });
            await settle();
        }
        expect(w.findAll("[data-testid='error-toast'] .chat-notice.is-failure")).toHaveLength(0);

        connection.cause = "ok";
        await settle();

        expect(w.findAll("[data-testid='error-toast'] .chat-notice.is-failure").map(pill => pill.text())).toEqual(["Something you did while chat was offline wasn't saved. Try it again."]);
    });

    // While chat cannot reach its server the whole chat's one state says why, so Download and Mark
    // all as read wait in their places and raise no notice of their own beside it.
    test("while the connection state shows, Search's Download and Mark all as read wait, and the one state is all that speaks", async () => {
        const w = await mountBlock(1200);
        await openRow(w, dmAnna.channel_id);
        await w.get("[data-testid='header-search']").trigger("click");
        (mockShell!.state as { connection: { cause: string } }).connection.cause = "offline";
        await settle();

        // Mark all as read as the shell builds it, speaking through the notices the block gave it
        const channels = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        channels.setSidebar([team, dmAnna]);
        const markAll = createMarkAll({
            channels, view: () => ({ activeChannelId: dmAnna.channel_id, isActiveHidden: false, isActiveHeld: false }), isConnectionDown: () => true,
            max: () => 2000, call: async () => ({ ok: true, data: { rows: [] } }), saved: () => undefined, reload: () => undefined,
            release: () => undefined, notify: mockShellOptions!.notify!
        });
        markAll.ask();
        await settle();

        expect(markAll.state.isAsking).toBe(false);
        expect(w.findAll("[data-testid='connection-state']")).toHaveLength(1);
        expect(w.findAll("[data-testid='error-toast'] .chat-notice")).toHaveLength(0);
        expect(w.getComponent(SearchPanelComponent).emitted("offlineDownload")).toBeUndefined();
    });
});

// Recent is read from the sidebar's rows and the people blocked as they change.
describe("New message's Recent", () => {
    test("loses a person blocked while New message is open", async () => {
        const w = await mountBlock(1200);
        await w.get("[data-testid='new-message']").trigger("click");
        await settle();
        (w.get("[data-testid='nd-to-input']").element as HTMLElement).focus();
        await settle();
        expect(w.findAll("[data-testid='nd-option'] b").map(b => b.text())).toEqual(["Anna Kim"]);

        ((mockShell!.blocks as { state: { aliases: string[] } }).state.aliases).push("anna-kim");
        await settle();

        expect(w.find("[data-testid='nd-option']").exists()).toBe(false);
    });
});

describe("New message's Recent and a hidden conversation", () => {
    test("leaves out a person whose conversation is hidden from the list, though its row is still held", async () => {
        const w = await mountBlock(1200);
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(0, rows.length, ...rows.map(row => row.channel_id === dmAnna.channel_id ? { ...row, hidden: true } : row));
        await w.get("[data-testid='new-message']").trigger("click");
        await settle();
        (w.get("[data-testid='nd-to-input']").element as HTMLElement).focus();
        await settle();

        expect(w.find("[data-testid='nd-option']").exists()).toBe(false);
    });
});

describe("the header's subtitle, from the room's facts", () => {
    test("is the open channel's description", async () => {
        const w = await mountBlock(1200);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, description: "Sunday teams" });
        await openRow(w, team.channel_id);

        expect(w.get("[data-testid='frame-main'] [data-testid='header-subtitle']").text()).toBe("Sunday teams");
    });

    test("is the channel's description from its sidebar row on the first frame, before its facts are read", async () => {
        const w = await mountBlock(1200);
        const described = sidebarRow({ channel_id: "c0000041-0000-4000-8000-000000000000", name: "Greeters", title: "Greeters", description: "Sunday teams" });
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(described);
        await settle();
        await openRow(w, described.channel_id);

        expect(roomsOf().factsOf(described.channel_id)).toBeNull();
        expect(w.get("[data-testid='frame-main'] [data-testid='header-subtitle']").text()).toBe("Sunday teams");
    });

    test("is left out for a conversation of two, whose facts carry no campus: only a person's card names it", async () => {
        mockConfig.campuses = [{ guid: "d0000001-0000-4000-8000-000000000000", name: "Downtown Campus", shortCode: "DT" }];
        const w = await mountBlock(1200);
        roomsOf().state.facts[dmAnna.channel_id] = roomFacts({
            channel_id: dmAnna.channel_id,
            channel_type: "dm",
            member_count: 2,
            people: [{ person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Anna", last_name: "Kim", avatar_url: null, details: { badge_keys: [] } }]
        });
        await openRow(w, dmAnna.channel_id);

        expect(w.find("[data-testid='frame-main'] [data-testid='header-subtitle']").exists()).toBe(false);
    });
});

describe("the channel intro", () => {
    test("is drawn at the top of a channel's history from its facts", async () => {
        const w = await mountBlock(1200);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", description: "Sunday teams", member_count: 12 });
        await openRow(w, team.channel_id);

        expect(w.get("[data-testid='frame-main'] [data-testid='intro-title']").text()).toBe("Worship Team");
    });

    test("offers no actions of its own, leaving Star and the members to the header", async () => {
        const w = await mountBlock(1200);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await openRow(w, team.channel_id);

        expect(w.findAll("[data-testid='channel-intro'] button")).toHaveLength(0);
        expect(w.find("[data-testid='frame-main'] [data-testid='header-star']").exists()).toBe(true);
        expect(w.find("[data-testid='frame-main'] [data-testid='header-members']").exists()).toBe(true);
    });

    test("is drawn at the top of a direct message from its row", async () => {
        const w = await mountBlock(1200);
        await openRow(w, dmAnna.channel_id);

        expect(w.get("[data-testid='frame-main'] [data-testid='intro-title']").text()).toBe(dmAnna.title);
    });
});

/** The direct messages the mounted block's shell holds, as useDirectMessage keeps them. */
function directMessagesOf(): Record<string, unknown> & Record<"begin" | "close" | "choose" | "unchoose" | "sendFirst" | "discardFailed" | "tellReturned", jest.Mock> {
    return mockShell!.directMessages as ReturnType<typeof directMessagesOf>;
}

/** Anna as the people search answers her. */
const annaPerson = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Anna", last_name: "Kim", avatar_url: null };

// New message is a full view in the conversation's place, opened from the sidebar, never a dialog
// over the page; it hands what the person does to the shell's direct messages.
describe("New message", () => {
    async function openNewMessage(w: VueWrapper): Promise<void> {
        await w.get("[data-testid='new-message']").trigger("click");
        await settle();
    }

    test.each([[390, null], [390, dmAnna.channel_id], [1440, null], [1440, dmAnna.channel_id]] as const)(
        "New message keeps the words being typed at %i when the room behind changes to %s without a choice", async (width, channelId) => {
            const w = await mountBlock(width);
            await openRow(w, team.channel_id);
            if (width === 390) {
                await w.get("[data-testid='header-back']").trigger("click");
                await settle();
            }
            await openNewMessage(w);
            Object.assign(directMessagesOf(), {
                chosen: [annaPerson],
                lookup: { status: "new", channelId: null, isSlow: false },
                draft: { people: [annaPerson], status: "draft", body: "", channelGuid: null, phase: null }
            });
            await settle();
            const editor = "[data-testid='new-message-view'] [data-testid='composer-input']";
            typeText(w.get(editor).element, "See you Saturday");
            await settle();

            (mockShell!.state as { activeChannelId: string | null }).activeChannelId = channelId;
            await settle();

            expect(w.get(editor).element.textContent).toBe("See you Saturday");
            expect(directMessagesOf().close).not.toHaveBeenCalled();
        }
    );

    test("opens from the sidebar in the conversation's place, beginning afresh, the conversation inert under it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        await openNewMessage(w);

        const view = w.get("[data-testid='frame-main'] [data-testid='main-view']");
        expect(view.attributes("data-kind")).toBe("newdm");
        expect(view.find("[data-testid='new-message-view']").exists()).toBe(true);
        expect(w.get("[data-testid='frame-conversation']").attributes("inert")).toBeDefined();
        expect(directMessagesOf().begin).toHaveBeenCalledTimes(1);
        expect(document.querySelector("[data-testid='picker-search']")).toBeNull();
        expect(w.get("[data-testid='new-message']").attributes("aria-pressed")).toBe("true");
        expect(document.activeElement).toBe(view.get("[data-testid='nd-to-input']").element);
    });

    test("on a phone opens with focus in the To field, since the button that opened it has slid away", async () => {
        const w = await mountBlock(390);
        const button = w.get("[data-testid='new-message']");
        (button.element as HTMLElement).focus();

        await button.trigger("click");
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='main-view'] [data-testid='nd-to-input']").element);
    });

    test("on a phone, a view that begins at no field has focus on its Back, never on what would raise the keyboard", async () => {
        const w = await mountBlock(390);
        const browse = w.get("[data-testid='section-browse']");
        (browse.element as HTMLElement).focus();
        await browse.trigger("click");
        await settle();

        const back = w.get("[data-testid='directory-back']");
        expect(focusedTestId()).toBe("directory-back");

        await back.trigger("keydown", { key: "Escape" });
        await settle();
        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
    });

    test("on a phone, begun with a person chosen, has focus on its Back", async () => {
        const w = await mountBlock(390);
        directMessagesOf().begin.mockImplementation(() => directMessagesOf().chosen = [annaPerson]);
        const button = w.get("[data-testid='new-message']");
        (button.element as HTMLElement).focus();
        await button.trigger("click");
        await settle();

        expect(focusedTestId()).toBe("nd-back");
    });

    test("on a phone, Escape closing the empty view over a conversation leaves focus on that conversation's header", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-back']").trigger("click");
        await settle();
        const button = w.get("[data-testid='new-message']");
        (button.element as HTMLElement).focus();
        await button.trigger("click");
        await settle();

        const input = w.get("[data-testid='nd-to-input']");
        (input.element as HTMLElement).focus();
        await input.trigger("keydown", { key: "Escape" });
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(w.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("conversation");
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='header-details']").element);
    });

    test("opens from the Direct messages heading's plus too", async () => {
        const w = await mountBlock(1200);

        await w.get("[data-testid='section-new-message']").trigger("click");
        await settle();

        expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe("newdm");
    });

    test("closes from its X, letting go of New message and giving the conversation back", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await openNewMessage(w);

        await w.get("[data-testid='nd-close']").trigger("click");
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(directMessagesOf().close).toHaveBeenCalled();
        expect(w.get("[data-testid='frame-conversation']").attributes("inert")).toBeUndefined();
    });

    const editor = "[data-testid='new-message-view'] [data-testid='composer-input']";

    /** New message with Anna chosen and words in its box. */
    async function writeToAnna(w: VueWrapper): Promise<void> {
        await openNewMessage(w);
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson],
            lookup: { status: "new", channelId: null, isSlow: false },
            draft: { people: [annaPerson], status: "draft", body: "", channelGuid: null, phase: null }
        });
        await settle();
        typeText(w.get(editor).element, "See you Saturday");
        await settle();
    }

    function expectAnnaAndWords(w: VueWrapper): void {
        expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe("newdm");
        expect(w.get("[data-testid='new-message-view']").text()).toContain("Anna Kim");
        expect(w.get(editor).element.textContent).toBe("See you Saturday");
        expect(directMessagesOf().begin).toHaveBeenCalledTimes(1);
        expect(directMessagesOf().close).not.toHaveBeenCalled();
    }

    test.each(["its X", "New message again"])("keeps its people and words under another full view, back by %s", async way => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await writeToAnna(w);

        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();
        expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe("directory");
        await w.get(way === "its X" ? "[data-testid='directory-close']" : "[data-testid='new-message']").trigger("click");
        await settle();

        expectAnnaAndWords(w);
        await w.get("[data-testid='nd-close']").trigger("click");
        await settle();
        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(directMessagesOf().close).toHaveBeenCalledTimes(1);
    });

    // Its conversation holds others by now, so what the person sends next belongs in New message.
    test.each([1200, 390])("a message handed back from the conversation on screen reopens New message on its people at %i", async width => {
        const w = await mountBlock(width);
        await openRow(w, dmAnna.channel_id);

        directMessagesOf().returned = { channelId: dmAnna.channel_id.toUpperCase(), people: [annaPerson], text: "Changed." };
        await settle();

        expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe("newdm");
        expect(directMessagesOf().begin.mock.calls).toEqual([[[annaPerson]]]);
        expect(directMessagesOf().tellReturned).not.toHaveBeenCalled();
    });

    test.each(["in another conversation", "in New message, writing to others", "on a phone's list"])("a message handed back moves nobody who is %s, and is told instead", async where => {
        const w = await mountBlock(where === "on a phone's list" ? 390 : 1200);
        await openRow(w, where === "in another conversation" ? team.channel_id : dmAnna.channel_id);
        if (where === "in New message, writing to others") {
            await openNewMessage(w);
        }
        else if (where === "on a phone's list") {
            await w.get("[data-testid='header-back']").trigger("click");
            await settle();
        }
        const view = w.find("[data-testid='main-view']").exists();
        directMessagesOf().begin.mockClear();

        directMessagesOf().returned = { channelId: dmAnna.channel_id, people: [annaPerson], text: "Changed." };
        await settle();

        expect(directMessagesOf().tellReturned).toHaveBeenCalledTimes(1);
        expect(directMessagesOf().begin).not.toHaveBeenCalled();
        expect(w.find("[data-testid='main-view']").exists()).toBe(view);
    });

    // She may be typing there: New message would take her next words from the box they are for.
    test.each(["a thread opened", "words in the box", "a quote taken", "a file waiting", "a field focused"])("a message handed back takes no focus from what she has begun in its conversation: %s", async begun => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const box = w.get("[data-testid='frame-main'] [data-testid='composer-input']").element as HTMLElement;
        box.focus();
        const field = document.body.appendChild(document.createElement("input"));
        if (begun === "a thread opened") {
            timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2 }));
            await settle();
            await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        }
        else if (begun === "words in the box") {
            typeText(box, "And");
        }
        else if (begun === "a quote taken") {
            const actions = mockShell!.messageActions as { state: { quotes: Record<string, unknown> } };
            actions.state.quotes[team.channel_id] = storedMessage(7);
        }
        else if (begun === "a file waiting") {
            (mockShell!.trayOf as (channelId: string) => { gif: unknown })(team.channel_id).gif = { id: "g", kind: "gif", slug: "wave", title: "Wave", url: "https://static.klipy.com/wave.mp4", still: "https://static.klipy.com/wave.jpg", width: 400, height: 300, token: "wave" };
        }
        else {
            field.focus();
        }
        await settle();
        const focused = document.activeElement;

        directMessagesOf().returned = { channelId: team.channel_id, people: [annaPerson], text: "Changed." };
        await settle();
        field.remove();

        expect(directMessagesOf().tellReturned).toHaveBeenCalledTimes(1);
        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        if (begun !== "a field focused") {
            expect(document.activeElement).toBe(focused);
        }
    });

    test("a message handed back reopens New message while she waits in the empty box of its conversation", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        (w.get("[data-testid='frame-main'] [data-testid='composer-input']").element as HTMLElement).focus();

        directMessagesOf().returned = { channelId: team.channel_id, people: [annaPerson], text: "Changed." };
        await settle();

        expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe("newdm");
    });

    test("lets go under another full view once a conversation is chosen there", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await writeToAnna(w);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();

        await openRow(w, dmAnna.channel_id);

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(directMessagesOf().close).toHaveBeenCalledTimes(1);
    });

    test("a first message on its way carries on alone under another full view, which closes to the conversation", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await writeToAnna(w);
        (directMessagesOf().draft as { status: string }).status = "starting";

        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();
        expect(directMessagesOf().close).toHaveBeenCalledTimes(1);
        await w.get("[data-testid='directory-close']").trigger("click");
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
    });

    test("begins again with the person a card's Message names while another full view covers it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await writeToAnna(w);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();

        (w.vm as unknown as { openMainView: (kind: string, people: unknown[]) => void }).openMainView("newdm", [annaPerson]);
        await settle();

        expect(directMessagesOf().begin).toHaveBeenLastCalledWith([annaPerson]);
    });

    test("closing a full view enters the conversation it gives back, as a switch does", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const feed = (): Element => w.get("[data-testid='message-feed']").element;
        expect(feed().classList.contains("is-entering")).toBe(false);

        await openNewMessage(w);
        expect(feed().classList.contains("is-entering")).toBe(false);
        await w.get("[data-testid='nd-close']").trigger("click");
        await settle();
        expect(feed().classList.contains("is-entering")).toBe(true);
    });

    test("a failed conversation lookup stops waiting and offers to look up the same people again", async () => {
        const w = await mountBlock(1200);
        await openNewMessage(w);
        const retryLookup = jest.fn();
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson], error: "Couldn't look up the conversation.", retryLookup,
            lookup: { status: "failed", channelId: null, isSlow: false }
        });
        await settle();

        const body = w.get(".chat-nd-body");
        expect(body.find("[aria-busy='true']").exists()).toBe(false);
        expect(body.text()).toContain("Couldn't look up the conversation.");
        expect(body.find("[data-testid='composer-input']").exists()).toBe(false);
        await body.get("button").trigger("click");
        expect(retryLookup).toHaveBeenCalledTimes(1);
        expect(directMessagesOf().sendFirst).not.toHaveBeenCalled();
    });

    test("hands a chip's remove and the message sent to the direct messages", async () => {
        const w = await mountBlock(1200);
        await openNewMessage(w);
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson],
            lookup: { status: "new", channelId: null, isSlow: false },
            draft: { people: [annaPerson], status: "draft", body: "", channelGuid: null, phase: null }
        });
        await settle();

        await w.get("[data-testid='nd-chip-remove']").trigger("click");
        expect(directMessagesOf().unchoose).toHaveBeenCalledWith(annaPerson.person_alias_guid);

        typeText(w.get("[data-testid='new-message-view'] [data-testid='composer-input']").element, "hello");
        await settle();
        await w.get("[data-testid='new-message-view'] form").trigger("submit");
        await settle();

        expect(directMessagesOf().sendFirst).toHaveBeenCalledWith("hello");
    });

    /** Opening the first message chooses the newest messages in its room. */
    function openFirstConversation(channelId: string): void {
        Object.assign(mockShell!.state as Record<string, unknown>, {
            activeChannelId: channelId,
            conversationChoice: { channelId, position: "newest" }
        });
    }

    test.each([
        ["a wide block", 1200, "[data-testid='frame-main'] [data-testid='composer-input']"],
        ["a phone", 390, "[data-testid='frame-main'] [data-testid='header-details']"]
    ])("on %s, the first message opening its new conversation takes focus there, from the view going away", async (_kind, width, target) => {
        const w = await mountBlock(width);
        await openNewMessage(w);
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson],
            lookup: { status: "new", channelId: null, isSlow: false },
            draft: { people: [annaPerson], status: "starting", body: "hello", channelGuid: null, phase: "asking" }
        });
        await settle();
        (w.get("[data-testid='new-message-view'] [data-testid='composer-input']").element as HTMLElement).focus();

        // as the first message's send does: the conversation Rock made opens in the view's place
        openFirstConversation(dmAnna.channel_id);
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get(target).element);
    });

    test.each([
        [1200, "composer-input"],
        [390, "header-details"]
    ] as const)("at %i pixels, sending to the conversation already underneath moves focus to its %s", async (width, target) => {
        const w = await mountBlock(width);
        await openRow(w, dmAnna.channel_id);
        if (width === 390) {
            await w.get("[data-testid='header-back']").trigger("click");
            await settle();
        }
        await openNewMessage(w);
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson],
            lookup: { status: "found", channelId: dmAnna.channel_id, isSlow: false },
            recent: []
        });
        await settle();
        const editor = w.get("[data-testid='new-message-view'] [data-testid='composer-input']").element as HTMLElement;
        editor.focus();
        typeText(editor, "hello");
        await settle();

        // The send chooses the newest messages without changing the active room.
        directMessagesOf().sendFirst.mockImplementationOnce(async () => {
            Object.assign(mockShell!.state as Record<string, unknown>, { conversationChoice: { channelId: dmAnna.channel_id, position: "newest" } });
            return true;
        });
        await w.get("[data-testid='new-message-view'] form").trigger("submit");
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(document.activeElement).toBe(w.get(`[data-testid='frame-main'] [data-testid='${target}']`).element);
    });

    test("the first message's conversation takes the focus its locked composer dropped while it started", async () => {
        const w = await mountBlock(1200);
        await openNewMessage(w);
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson],
            lookup: { status: "new", channelId: null, isSlow: false },
            draft: { people: [annaPerson], status: "draft", body: "", channelGuid: null, phase: null }
        });
        await settle();
        const editor = w.get("[data-testid='new-message-view'] [data-testid='composer-input']").element as HTMLElement;
        editor.focus();

        // the box locks as the message starts, and a browser drops the focus it held to the page
        Object.assign(directMessagesOf().draft as Record<string, unknown>, { status: "starting", phase: "asking" });
        await settle();
        editor.dispatchEvent(new FocusEvent("focusout", { bubbles: true, relatedTarget: null }));
        editor.blur();
        openFirstConversation(dmAnna.channel_id);
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='composer-input']").element);
    });

    test("the conversation found shows its last messages under its strip, drawn as its feed is and out of reach", async () => {
        const w = await mountBlock(1200);
        await openNewMessage(w);
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson],
            lookup: { status: "found", channelId: dmAnna.channel_id, isSlow: false },
            recent: [
                { id: 41, person_alias_guid: annaPerson.person_alias_guid, sender_nick_name: "Anna", sender_last_name: "Kim", body: "See you Saturday", message_type: "text", created_at: "2026-10-20T10:00:00Z" },
                { id: 42, person_alias_guid: "a0000001-0000-4000-8000-000000000000", body: "Sounds good", message_type: "text", created_at: "2026-10-20T10:01:00Z", is_own: true }
            ]
        });
        await settle();

        const history = w.get("[data-testid='main-view'] [data-testid='nd-history']");
        expect(history.attributes("inert")).toBeDefined();
        expect(history.findAll("[data-message-id]").map(row => row.attributes("data-message-id"))).toEqual(["41", "42"]);
        expect(history.text()).toContain("See you Saturday");
        // The To and the notice sit over the history with no band: its feed draws no header rule.
        expect(history.get(".chat-feed-frame").classes()).toContain("is-top-open");
    });

    test("the inert New message history offers no reply button until the conversation opens", async () => {
        const w = await mountBlock(1200);
        await openNewMessage(w);
        const root = storedMessage(41, { channel_id: dmAnna.channel_id, body: "See you Saturday", reply_count: 2 });
        timelineOf(dmAnna.channel_id).messages.push(root);
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson],
            lookup: { status: "found", channelId: dmAnna.channel_id, isSlow: false },
            recent: [root]
        });
        await settle();

        const history = w.get("[data-testid='nd-history']");
        expect(history.text()).toContain("See you Saturday");
        expect(history.find("button[data-testid='thread-summary']").exists()).toBe(false);

        await w.get("[data-testid='nd-open']").trigger("click");
        await settle();
        await w.get("[data-testid='frame-conversation'] [data-testid='thread-summary']").trigger("click");
        await settle();
        expect((mockShell!.threads as Record<string, jest.Mock>).openThread).toHaveBeenCalledWith(dmAnna.channel_id, 41);
    });

    test("the conversation found opens from its strip, closing the view", async () => {
        const w = await mountBlock(1200);
        await openNewMessage(w);
        Object.assign(directMessagesOf(), {
            chosen: [annaPerson],
            lookup: { status: "found", channelId: dmAnna.channel_id, isSlow: false }
        });
        await settle();

        expect(w.get("[data-testid='nd-found']").text()).toContain("Anna Kim. What you send goes there.");
        await w.get("[data-testid='nd-open']").trigger("click");
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenCalledWith(dmAnna.channel_id);
        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
    });
});

// Sam wrote while the group held three; now it holds two and its title is Anna's name alone.
describe("a group that became a conversation of two", () => {
    test("names the words of a person who left, in the conversation and in a thread, and not those of the person in its title", async () => {
        const w = await mountBlock(1200);
        const sam = { person_alias_guid: "sam-silent", sender_nick_name: "Sam", sender_last_name: "Silent" };
        const anna = { person_alias_guid: "anna-kim", sender_nick_name: "Anna", sender_last_name: "Kim" };
        await openRow(w, dmAnna.channel_id);
        timelineOf(dmAnna.channel_id).messages.push(storedMessage(40, { ...sam, reply_count: 1 }), storedMessage(41, anna));
        await settle();
        const names = (part: string): string[] => w.findAll(`[data-testid='${part}'] [data-testid='sender-name']`).map(name => name.text());

        expect(names("frame-main")).toEqual(["Sam Silent"]);

        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        expect(w.findComponent(ThreadDrawerComponent).props("titlePerson")).toBe("anna-kim");
    });
});

// A message's author or a person's chip asks for that person's card, in the room it was opened
// from; the card is drawn once the shell's profile has read the person, and its Message opens the
// conversation the two already have, or New message with that person chosen.
describe("the profile card", () => {
    /** chat_get_person's answer for Anna, exactly its keys. */
    function annaProfile(extra: Record<string, unknown> = {}): Record<string, unknown> {
        return {
            person_alias_guid: annaPerson.person_alias_guid,
            nick_name: "Anna",
            last_name: "Kim",
            avatar_url: null,
            is_self: false,
            is_leader: false,
            details: null,
            can_message: true,
            dm_channel_id: null,
            ...extra
        };
    }

    async function cardFor(w: VueWrapper, profile: Record<string, unknown>): Promise<HTMLElement> {
        const anchor = w.get("[data-testid='header-title']").element as HTMLElement;
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: annaPerson.person_alias_guid, anchor });
        await settle();
        profileOf().state.card = { personAliasGuid: annaPerson.person_alias_guid, channelId: team.channel_id, person: profile } as never;
        await settle();
        const card = document.querySelector<HTMLElement>("[data-testid='profile-card']");
        if (!card) {
            throw new Error("No profile card was drawn");
        }
        return card;
    }

    test("is asked for in the room open when an author or a chip asks, and drawn once the person is read", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);

        const card = await cardFor(w, annaProfile());

        expect(profileOf().openCard).toHaveBeenCalledWith(annaPerson.person_alias_guid, team.channel_id);
        expect(card.getAttribute("aria-label")).toBe("Profile, Anna Kim");
    });

    // The face a message gives up to the one sent after it goes from the row, and the row stays.
    test("Escape once the face that opened it has gone gives focus to its message, as a dialog asked there does", async () => {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(7, { person_alias_guid: annaPerson.person_alias_guid }));
        await settle();
        const row = w.get("[data-testid='frame-main'] [data-message-id='7']").element;
        const face = document.createElement("button");
        row.appendChild(face);
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: annaPerson.person_alias_guid, anchor: face });
        face.remove();
        profileOf().state.card = { personAliasGuid: annaPerson.person_alias_guid, channelId: team.channel_id, person: annaProfile() } as never;
        await settle();
        const card = document.querySelector<HTMLElement>("[data-testid='profile-card']")!;
        expect(card.parentElement).toBe(shellRoot(w));

        card.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();

        expect(document.activeElement).toBe(row);
    });

    test("Escape once the message it was opened from was deleted gives focus to the message that follows, or to the box with none left", async () => {
        const w = await mountBlock(1200, true);
        await openRow(w, team.channel_id);
        const messages = timelineOf(team.channel_id).messages;
        messages.push(storedMessage(7, { person_alias_guid: annaPerson.person_alias_guid }), storedMessage(8));
        await settle();

        /** Opens the card from a face in a message, deletes the message under it and presses Escape. */
        const closeOver = async (index: number): Promise<void> => {
            const face = document.createElement("button");
            w.get(`[data-testid='frame-main'] [data-message-id='${messages[index].id}']`).element.appendChild(face);
            w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: annaPerson.person_alias_guid, anchor: face });
            profileOf().state.card = { personAliasGuid: annaPerson.person_alias_guid, channelId: team.channel_id, person: annaProfile() } as never;
            await settle();
            messages[index].deleted_at = new Date().toISOString();
            await settle();
            face.remove();
            document.querySelector("[data-testid='profile-card']")!.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
            await settle();
            profileOf().state.card = null as never;
            await settle();
        };

        await closeOver(0);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-message-id='8']").element);

        await closeOver(1);
        expect(document.activeElement?.closest("[data-focus-stop='composer']")).not.toBeNull();
    });

    test("is not drawn while the person is still being read", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const anchor = w.get("[data-testid='header-title']").element as HTMLElement;

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: annaPerson.person_alias_guid, anchor });
        profileOf().state.card = { personAliasGuid: annaPerson.person_alias_guid, channelId: team.channel_id, person: null } as never;
        await settle();

        expect(profileOf().openCard).toHaveBeenCalledTimes(1);
        expect(document.querySelector("[data-testid='profile-card']")).toBeNull();
    });

    test("a bot's card draws the description Rock answered for it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await cardFor(w, annaProfile({ nick_name: "Chip", last_name: "", can_message: false, is_bot: true }));

        profileOf().state.card = {
            ...profileOf().state.card,
            rock: { kind: "answered", details: { isShown: false, isBot: true, botDescription: "Rock Solid Church's helper." } }
        } as never;
        await settle();

        expect(document.querySelector("[data-testid='profile-about']")?.textContent).toBe("Rock Solid Church's helper.");
    });

    // Rock decides who may edit the bot and answers its Chat Bots page address with the card;
    // the card offers Details only once that answer holds one.
    test("a bot's card offers Details to the bot's page once Rock answers with its address", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await cardFor(w, annaProfile({ nick_name: "Chip", last_name: "", can_message: false, is_bot: true }));
        expect(document.querySelector("[data-testid='profile-bot-details']")).toBeNull();

        profileOf().state.card = {
            ...profileOf().state.card,
            rock: { kind: "answered", details: { isShown: false, isBot: true, botDescription: null, botPageUrl: "/communications/chat-bots?ChatBotId=Kx8pQ" } }
        } as never;
        await settle();

        expect(document.querySelector("[data-testid='profile-bot-details']")?.getAttribute("href")).toBe("/communications/chat-bots?ChatBotId=Kx8pQ");
    });

    test("on a phone a bot's profile offers Details to the bot's page once Rock answers with its address", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        const anchor = document.createElement("button");
        shellRoot(w).appendChild(anchor);

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: annaPerson.person_alias_guid, anchor });
        profileOf().state.card = {
            personAliasGuid: annaPerson.person_alias_guid,
            channelId: team.channel_id,
            person: annaProfile({ nick_name: "Chip", last_name: "", can_message: false, is_bot: true }),
            rock: { kind: "answered", details: { isShown: false, isBot: true, botDescription: null, botPageUrl: "/communications/chat-bots?ChatBotId=Kx8pQ" } }
        } as never;
        await settle();

        expect(document.querySelector("[data-testid='frame-panel'] [data-testid='profile-bot-details']")?.getAttribute("href")).toBe("/communications/chat-bots?ChatBotId=Kx8pQ");
    });

    test("Message opens the conversation the two already have, closing the card", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const card = await cardFor(w, annaProfile({ dm_channel_id: dmAnna.channel_id }));

        card.querySelector<HTMLElement>("[data-testid='profile-message']")!.click();
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenCalledWith(dmAnna.channel_id);
        expect(profileOf().closeCard).toHaveBeenCalled();
        expect(document.querySelector("[data-testid='profile-card']")).toBeNull();
    });

    test("Message opens New message with the person chosen when they have no conversation yet", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const card = await cardFor(w, annaProfile());

        card.querySelector<HTMLElement>("[data-testid='profile-message']")!.click();
        await settle();

        expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe("newdm");
        expect(directMessagesOf().begin).toHaveBeenCalledWith([annaPerson]);
        expect(profileOf().closeCard).toHaveBeenCalled();
    });

    // The card is a glance; Details moves the same profile into the panel column in full, where
    // Rock's half is drawn, and the panel's X lets go of the person with focus back on the face.
    test("Details moves the profile into the panel column, which takes Rock's half as the rooms hold it, reserving the template's lines when the church has one", async () => {
        mockConfig.session = { ...(mockConfig.session as Record<string, unknown>), isProfileLavaConfigured: true };
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        // an author's name, as a card opens from
        const anchor = document.createElement("button");
        shellRoot(w).appendChild(anchor);
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: annaPerson.person_alias_guid, anchor });
        profileOf().state.card = { personAliasGuid: annaPerson.person_alias_guid, channelId: team.channel_id, person: annaProfile({ details: { badge_keys: [] } }), rock: { kind: "loading" } } as never;
        await settle();

        document.querySelector<HTMLElement>("[data-testid='profile-details-open']")!.click();
        await settle();

        expect(document.querySelector("[data-testid='profile-card']")).toBeNull();
        const panel = w.get("[data-testid='frame-panel'] [data-testid='profile-panel']");
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
        expect(panel.find("[data-testid='profile-lava-skeleton']").exists()).toBe(true);
        expect(profileOf().closeCard).not.toHaveBeenCalled();

        profileOf().state.card = { ...(profileOf().state.card as Record<string, unknown>), rock: { kind: "answered", details: { isShown: true, email: "anna@example.org", mobilePhone: null, mobilePhoneUri: null, lavaHtml: null } } } as never;
        await settle();
        expect(document.querySelector<HTMLAnchorElement>("[data-testid='profile-panel'] [data-testid='profile-email']")?.getAttribute("href")).toBe("mailto:anna@example.org");

        await w.get("[data-testid='frame-panel'] [data-testid='panel-close']").trigger("click");
        await fadeOut();
        expect(profileOf().closeCard).toHaveBeenCalled();
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(document.activeElement).toBe(anchor);
    });

    // Back shows the screen underneath, which for a profile opened in a thread is the thread.
    describe("opened from a reply in a thread", () => {
        const threads = (): { closeThread: jest.Mock, state: { thread: { replies: TimelineMessage[] } } } => mockShell!.threads as never;

        async function openFromReply(width: number): Promise<VueWrapper> {
            const w = await mountBlock(width);
            await openRow(w, team.channel_id);
            timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>));
            await settle();
            await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
            threads().state.thread.replies = [storedMessage(41, { parent_id: 40 }), storedMessage(42, { parent_id: 40 })];
            await settle();

            const anchor = w.get("[data-testid='frame-panel'] [data-reply-id='41']").element as HTMLElement;
            w.findComponent(ThreadDrawerComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: annaPerson.person_alias_guid, anchor });
            profileOf().state.card = { personAliasGuid: annaPerson.person_alias_guid, channelId: team.channel_id, person: annaProfile() } as never;
            await settle();
            if (width !== 390) {
                document.querySelector<HTMLElement>("[data-testid='profile-details-open']")!.click();
                await settle();
            }
            expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Profile");
            return w;
        }

        test.each([390, 1200])("goes Back to the thread, still open, with focus on that reply (%i)", async width => {
            const w = await openFromReply(width);
            expect(w.get("[data-testid='panel-back']").attributes("aria-label")).toBe("Thread");

            await w.get("[data-testid='panel-back']").trigger("click");
            await fadeOut();

            expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
            expect(threads().closeThread).not.toHaveBeenCalled();
            expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-reply-id='41']").element);
            expect(document.querySelector("[data-testid='profile-card']")).toBeNull();
        });

        test("goes back to the thread when the person cannot be read", async () => {
            const w = await openFromReply(390);

            profileOf().state.card = null;
            await fadeOut();

            expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
            expect(threads().closeThread).not.toHaveBeenCalled();
        });

        test("its X closes the thread with it, and another conversation does", async () => {
            const w = await openFromReply(1200);
            await w.get("[data-testid='frame-panel'] [data-testid='panel-close']").trigger("click");
            await fadeOut();
            expect(threads().closeThread).toHaveBeenCalledTimes(1);
            expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");

            const other = await openFromReply(1200);
            await openRow(other, dmAnna.channel_id);
            await fadeOut();
            expect(threads().closeThread).toHaveBeenCalledTimes(1);
            expect(other.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        });

        test("a thread opened from the conversation takes its place", async () => {
            const w = await openFromReply(1200);

            await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
            await fadeOut();

            expect(w.get("[data-testid='frame-panel'] [data-testid='panel-title']").text()).toBe("Thread");
            expect(document.querySelector("[data-testid='profile-card']")).toBeNull();
        });
    });

    // The panel holds the open card's person, so it follows the card: another room closes the
    // card, and the column goes with it rather than standing empty.
    test("another room closes the card, and the profile in the panel column goes with it", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await cardFor(w, annaProfile());
        document.querySelector<HTMLElement>("[data-testid='profile-details-open']")!.click();
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");

        await openRow(w, dmAnna.channel_id);
        await fadeOut();

        expect(profileOf().closeCard).toHaveBeenCalled();
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(document.querySelector("[data-testid='frame-panel'] [data-testid='panel-host']")).toBeNull();
    });

    // The column follows the open card, so a second face opened while it shows a profile becomes
    // what focus goes back to, whether the profile closes by its X or by a read that draws no card.
    test.each(["its X", "a read that draws no card"])("a profile closed by %s gives focus to the face that opened the person it shows", async how => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const first = document.createElement("button");
        const second = document.createElement("button");
        shellRoot(w).append(first, second);
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: annaPerson.person_alias_guid, anchor: first });
        profileOf().state.card = { personAliasGuid: annaPerson.person_alias_guid, channelId: team.channel_id, person: annaProfile() } as never;
        await settle();
        document.querySelector<HTMLElement>("[data-testid='profile-details-open']")!.click();
        await settle();

        const ben = "a0000003-0000-4000-8000-000000000000";
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: ben, anchor: second });
        profileOf().state.card = { personAliasGuid: ben, channelId: team.channel_id, person: annaProfile({ person_alias_guid: ben, nick_name: "Ben" }) } as never;
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");

        if (how === "its X") {
            await w.get("[data-testid='frame-panel'] [data-testid='panel-close']").trigger("click");
        }
        else {
            profileOf().state.card = null;
        }
        await fadeOut();

        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(document.activeElement).toBe(second);
    });

    // A phone opens the profile full screen before the person is read, so the pane draws its way
    // back and a skeleton meanwhile; a read that draws no card ends the pane, never leaving it blank.
    test("on a phone a face opens the profile at once, with its way back and a skeleton until the person is read, and a read that draws no card ends it", async () => {
        const w = await mountBlock(390);
        await openRow(w, team.channel_id);
        const anchor = document.createElement("button");
        shellRoot(w).appendChild(anchor);

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: annaPerson.person_alias_guid, anchor });
        profileOf().state.card = { personAliasGuid: annaPerson.person_alias_guid, channelId: team.channel_id, person: null, rock: { kind: "loading" } } as never;
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
        expect(w.find("[data-testid='frame-panel'] [data-testid='panel-back']").exists()).toBe(true);
        expect(w.find("[data-testid='frame-panel'] [data-testid='profile-skeleton']").exists()).toBe(true);

        profileOf().state.card = null;
        await fadeOut();

        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(document.querySelector("[data-testid='frame-panel'] [data-testid='panel-host']")).toBeNull();
    });

    // The switch for the person's own details lives only in Chat settings now; their own card
    // and panel offer the way there in Message's place, and give way to the dialog.
    test("the person's own card and panel hold no switch, and Chat settings opens from either, the profile giving way", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const anchor = w.get("[data-testid='header-title']").element as HTMLElement;
        const me = {
            personAliasGuid: "a0000001-0000-4000-8000-000000000000",
            channelId: team.channel_id,
            person: { ...annaProfile(), person_alias_guid: "a0000001-0000-4000-8000-000000000000", is_self: true, can_message: false },
            rock: { kind: "answered", details: { isShown: true } }
        };
        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: me.personAliasGuid, anchor });
        profileOf().state.card = { ...me } as never;
        await settle();

        expect(document.querySelector("[data-testid='switch-profile_details']")).toBeNull();
        document.querySelector<HTMLElement>("[data-testid='profile-card'] [data-testid='profile-settings']")!.click();
        await settle();
        expect(profileOf().closeCard).toHaveBeenCalledTimes(1);
        expect(document.querySelector("[data-testid='settings-close']")).not.toBeNull();
        document.querySelector<HTMLElement>("[data-testid='settings-close']")!.click();
        await fadeOut();

        w.findComponent(MessageFeedComponent).vm.$emit("messageAction", { kind: "person", personAliasGuid: me.personAliasGuid, anchor });
        profileOf().state.card = { ...me } as never;
        await settle();
        document.querySelector<HTMLElement>("[data-testid='profile-details-open']")!.click();
        await settle();
        expect(document.querySelector("[data-testid='profile-panel'] [data-testid='switch-profile_details']")).toBeNull();
        document.querySelector<HTMLElement>("[data-testid='profile-panel'] [data-testid='profile-settings']")!.click();
        await settle();

        expect(profileOf().closeCard).toHaveBeenCalledTimes(2);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(document.querySelector("[data-testid='settings-close']")).not.toBeNull();
    });

    test("closes on Escape, letting go of the person", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const card = await cardFor(w, annaProfile());

        card.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();

        expect(profileOf().closeCard).toHaveBeenCalled();
        expect(document.querySelector("[data-testid='profile-card']")).toBeNull();
    });
});

// The header's title opens the conversation's details, in the panel column, or on a phone, whose
// overflow offers them too, in a sheet; Leave and a group's Rename go to the shell's rooms, and the
// details close once the person has left.
describe("the conversation's details", () => {
    const hike: SidebarRow = sidebarRow({ channel_id: "c0000006-0000-4000-8000-000000000000", channel_type: "dm", dm_people: [{ person_alias_guid: "caleb", nick_name: "Caleb", last_name: null, avatar_url: null }, { person_alias_guid: "hannah", nick_name: "Hannah", last_name: null, avatar_url: null }], dm_other_count: 2, room_kind: "group", title: "Caleb and Hannah" });

    /** A phone's sheet of details. */
    function detailsDialog(): HTMLElement | null {
        return document.querySelector<HTMLElement>("[data-testid='details-close']")?.closest<HTMLElement>("[role='dialog']") ?? null;
    }

    /** The details in the panel column, while the column is open. */
    function detailsPanel(): HTMLElement | null {
        const isOpen = document.querySelector("[data-testid='frame-panel']")?.getAttribute("aria-hidden") !== "true";
        return isOpen ? document.querySelector<HTMLElement>("[data-testid='details-identity']")?.closest<HTMLElement>("[data-testid='panel-host']") ?? null : null;
    }

    function dialogName(dialog: HTMLElement): string {
        const labelledBy = dialog.getAttribute("aria-labelledby");
        return labelledBy ? document.getElementById(labelledBy)?.textContent?.trim() ?? "" : dialog.getAttribute("aria-label") ?? "";
    }

    async function openTeamDetails(w: VueWrapper): Promise<void> {
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();
    }

    test("open from the header's title in the panel beside the conversation, titled by the room's kind", async () => {
        const w = await mountBlock(1200);
        await openTeamDetails(w);

        expect(detailsPanel()?.getAttribute("aria-label")).toBe("Channel details");
        expect(document.querySelector("[role='dialog']")).toBeNull();
        expect(w.get("[data-testid='header-details']").attributes("aria-expanded")).toBe("true");
    });

    test("close from the title that opened them, which keeps focus", async () => {
        const w = await mountBlock(1200);
        await openTeamDetails(w);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();

        expect(detailsPanel()).toBeNull();
        expect(document.activeElement).toBe(w.get("[data-testid='header-details']").element);
    });

    test("follow to the next conversation chosen, asking whether the person may rename it", async () => {
        const w = await mountBlock(1200);
        await openTeamDetails(w);
        roomsOf().state.facts[dmAnna.channel_id] = roomFacts({ channel_id: dmAnna.channel_id, channel_type: "dm", can_leave: false, member_count: 2 });
        await openRow(w, dmAnna.channel_id);

        expect(detailsPanel()?.getAttribute("aria-label")).toBe("Conversation details");
        expect(roomsOf().detailsOpened).toHaveBeenLastCalledWith(dmAnna.channel_id);
    });

    test("give their place in the column to Members", async () => {
        const w = await mountBlock(1200);
        await openTeamDetails(w);
        document.querySelector<HTMLElement>("[data-testid='details-members']")!.click();
        await settle();

        expect(detailsPanel()).toBeNull();
        expect(w.get("[data-testid='header-members']").attributes("aria-expanded")).toBe("true");
    });

    test("open from the phone's overflow menu too", async () => {
        const w = await mountBlock(390);
        roomsOf().state.facts[dmAnna.channel_id] = roomFacts({ channel_id: dmAnna.channel_id, channel_type: "dm", can_leave: false, member_count: 2 });
        await openRow(w, dmAnna.channel_id);

        await w.get("[data-testid='header-more'] button").trigger("click");
        await settle();
        const item = Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).find(i => i.textContent?.trim() === "Conversation details");
        item!.click();
        await settle();

        expect(dialogName(detailsDialog()!)).toBe("Conversation details");
    });

    test("Leave goes to the rooms, and the details close once the person has left", async () => {
        const w = await mountBlock(1200);
        await openTeamDetails(w);

        document.querySelector<HTMLElement>("[data-testid='details-leave']")!.click();
        await settle();
        answerQuestion("Leave");
        await settle();
        expect(roomsOf().leave).toHaveBeenCalledWith(team.channel_id);

        roomsOf().state.leaves[team.channel_id] = { kind: "left" };
        await settle();
        expect(detailsPanel()).toBeNull();
    });

    test.each([
        ["a wide block", 1200, "[data-testid='frame-main'] [data-testid='composer-input']"],
        ["a phone", 390, "[data-testid='frame-main'] [data-testid='header-details']"]
    ])("on %s, the next conversation a leave opens takes focus, from the details going away", async (_kind, width, target) => {
        const w = await mountBlock(width);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();
        document.querySelector<HTMLElement>("[data-testid='details-leave']")!.click();
        await settle();
        document.querySelector<HTMLElement>("[data-testid='dialog-confirm']")!.focus();

        // as the rooms' leave does: left, and the next conversation opened in the same turn
        roomsOf().state.leaves[team.channel_id] = { kind: "left" };
        mockShell!.state.activeChannelId = dmAnna.channel_id;
        await settle();

        expect(detailsDialog()).toBeNull();
        expect(detailsPanel()).toBeNull();
        expect(document.activeElement).toBe(w.get(target).element);
    });

    test("the next conversation a leave opens takes focus though the platform's signal closed the room first", async () => {
        const w = await mountBlock(1200);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();
        document.querySelector<HTMLElement>("[data-testid='details-leave']")!.click();
        await settle();
        document.querySelector<HTMLElement>("[data-testid='dialog-confirm']")!.focus();

        // the door's own sync reaches the person's topic first, and its recheck closes the room
        mockShell!.state.activeChannelId = null;
        await settle();
        // then the door answers, and the rooms open the conversation beside it
        roomsOf().state.leaves[team.channel_id] = { kind: "left" };
        mockShell!.state.activeChannelId = dmAnna.channel_id;
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='composer-input']").element);
    });

    test("the next conversation a leave opens takes focus though the signal took the room's row, and its details with it, first", async () => {
        const w = await mountBlock(1200);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await openRow(w, team.channel_id);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();
        document.querySelector<HTMLElement>("[data-testid='details-leave']")!.click();
        await settle();
        document.querySelector<HTMLElement>("[data-testid='dialog-confirm']")!.focus();

        // the sidebar reload the door's own sync asks comes back without the room
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(rows.findIndex(r => r.channel_id === team.channel_id), 1);
        await settle();
        expect(detailsPanel()).toBeNull();
        mockShell!.state.activeChannelId = null;
        await settle();
        roomsOf().state.leaves[team.channel_id] = { kind: "left" };
        mockShell!.state.activeChannelId = dmAnna.channel_id;
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='composer-input']").element);
    });

    test.each(["another conversation", "Members", "the same details"])("a Leave the door refuses is told on the screen, whoever pressed it being by then at %s", async where => {
        let refuse!: () => void;
        const w = await mountBlock(1200);
        useRealRooms({ leaveChannel: () => new Promise(resolve => refuse = () => resolve({ code: "membership.refused", message: "This channel can't be left.", isPending: false })) });
        await openTeamDetails(w);
        document.querySelector<HTMLElement>("[data-testid='details-leave']")!.click();
        await settle();
        answerQuestion("Leave");
        await settle();
        if (where === "another conversation") {
            await openRow(w, dmAnna.channel_id);
        }
        else if (where === "Members") {
            document.querySelector<HTMLElement>("[data-testid='details-members']")!.click();
        }
        await settle();

        refuse();
        await settle();

        const notice = document.querySelector("[data-testid='error-toast']");
        expect(notice?.textContent).toContain("Couldn't leave Worship Team. This channel can't be left.");
    });

    test.each([1200, 390])("Leave asks in the dialog Delete and Block ask in, on Cancel; Escape takes back the question alone, focus going back to the row, at %i", async width => {
        const w = await mountBlock(width);
        await openTeamDetails(w);
        document.querySelector<HTMLElement>("[data-testid='details-leave']")!.click();
        await settle();

        expect(questionTitle()).toBe("Leave Worship Team?");
        expect(question()!.textContent).toContain("You can join again from Browse channels.");
        expect(document.activeElement).toBe(question()!.querySelector("[data-testid='dialog-cancel']"));
        document.activeElement!.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
        await fadeOut();

        expect(question()).toBeNull();
        expect(width === 390 ? detailsDialog() : detailsPanel()).not.toBeNull();
        expect(document.activeElement).toBe(document.querySelector("[data-testid='details-leave']"));
        expect(roomsOf().leave).not.toHaveBeenCalled();
    });

    test("the question goes once the person is no longer in the room, as when a leader removes them", async () => {
        const w = await mountBlock(1200);
        await openTeamDetails(w);
        document.querySelector<HTMLElement>("[data-testid='details-leave']")!.click();
        await settle();
        expect(question()).not.toBeNull();

        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", is_member: false, can_leave: false });
        await fadeOut();

        expect(question()).toBeNull();
    });

    test("the panel keeps what it showed while it slides away, as a leave opens the next conversation", async () => {
        const w = await mountBlock(1200);
        roomsOf().state.facts[dmAnna.channel_id] = roomFacts({ channel_id: dmAnna.channel_id, channel_type: "dm", can_leave: false, member_count: 2 });
        await openTeamDetails(w);

        const facts = roomsOf().state.facts[team.channel_id];
        facts.is_member = false;
        roomsOf().state.leaves[team.channel_id] = { kind: "left" };
        mockShell!.state.activeChannelId = dmAnna.channel_id;
        await nextTick();
        await nextTick();

        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(w.get("[data-testid='frame-panel'] [data-testid='details-name']").text()).toBe("Worship Team");
        expect(w.find("[data-testid='frame-panel'] [data-testid='details-leave']").exists()).toBe(true);
    });

    test("a name typed and not saved is still there once the details have given way to Members and come back, and Try again saves it", async () => {
        const renameConversation = jest.fn(async () => ({ code: "door.unavailable", isPending: false }));
        const w = await mountBlock(1200);
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(hike);
        useRealRooms({ renameConversation, getMemberRights: async () => ({ canManageMembers: true, canRename: true, lastLeaderPersonAliasGuid: null }) });
        roomsOf().state.facts[hike.channel_id] = roomFacts({ channel_id: hike.channel_id, channel_type: "dm", is_public: false, member_count: 3 });
        await settle();
        await openRow(w, hike.channel_id);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();
        await w.get("[data-testid='rename-input']").setValue("Trail crew");

        /** Opens Members in the details' place, then the details again. */
        async function awayAndBack(): Promise<void> {
            document.querySelector<HTMLElement>("[data-testid='details-members']")!.click();
            await settle();
            await w.get("[data-testid='header-details']").trigger("click");
            await settle();
        }

        await awayAndBack();
        expect((w.get("[data-testid='rename-input']").element as HTMLInputElement).value).toBe("Trail crew");

        await w.get("[data-testid='rename-save']").trigger("click");
        await settle();
        await awayAndBack();
        expect((w.get("[data-testid='rename-input']").element as HTMLInputElement).value).toBe("Trail crew");
        await w.get("[data-testid='rename-note'] [data-testid='note-retry']").trigger("click");
        await settle();
        expect(renameConversation.mock.calls).toEqual([[hike.channel_id, "Trail crew"], [hike.channel_id, "Trail crew"]]);
    });

    test.each([
        ["closed", true],
        ["still open", false]
    ])("a name the door refuses is told once, the details being %s by then", async (_place, isClosed) => {
        let refuse!: () => void;
        const w = await mountBlock(1200);
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(hike);
        useRealRooms({
            renameConversation: () => new Promise(resolve => refuse = () => resolve({ code: "door.not_allowed", message: "Only a leader can rename this.", isPending: false })),
            getMemberRights: async () => ({ canManageMembers: true, canRename: true, lastLeaderPersonAliasGuid: null })
        });
        roomsOf().state.facts[hike.channel_id] = roomFacts({ channel_id: hike.channel_id, channel_type: "dm", is_public: false, member_count: 3 });
        await settle();
        await openRow(w, hike.channel_id);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();
        await w.get("[data-testid='rename-input']").setValue("Trail crew");
        await w.get("[data-testid='rename-save']").trigger("click");
        if (isClosed) {
            await w.get("[data-testid='panel-close']").trigger("click");
        }
        await settle();

        refuse();
        await settle();

        const notice = (): string | undefined => document.querySelector("[data-testid='error-toast']")?.textContent?.trim() || undefined;
        if (!isClosed) {
            expect(w.get("[data-testid='rename-note']").text()).toContain("Only a leader can rename this.");
            expect(notice()).toBeUndefined();
            return;
        }
        expect(notice()).toContain("Couldn't rename Caleb and Hannah. Only a leader can rename this.");

        // open again, the details say it themselves
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();
        expect(w.get("[data-testid='rename-note']").text()).toContain("Only a leader can rename this.");
        expect(notice()).toBeUndefined();

        // and the notice they took over does not come back once they close
        await w.get("[data-testid='panel-close']").trigger("click");
        await settle();
        expect(notice()).toBeUndefined();
    });

    test("a group's Rename goes to the rooms with the name typed", async () => {
        const w = await mountBlock(1200);
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(hike);
        roomsOf().state.facts[hike.channel_id] = roomFacts({
            channel_id: hike.channel_id,
            channel_type: "dm",
            is_public: false,
            member_count: 3,
            people: [
                { person_alias_guid: "a0000005-0000-4000-8000-000000000000", nick_name: "Caleb", last_name: "Brooks", avatar_url: null, details: null },
                { person_alias_guid: "a0000006-0000-4000-8000-000000000000", nick_name: "Hannah", last_name: "Diaz", avatar_url: null, details: null }
            ]
        });
        roomsOf().state.canRename[hike.channel_id] = true;
        await settle();
        await openRow(w, hike.channel_id);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();

        // Opening the details asks Rock whether the person may rename the room.
        expect(roomsOf().detailsOpened).toHaveBeenCalledWith(hike.channel_id);
        const input = document.querySelector<HTMLInputElement>("[data-testid='rename-input']")!;
        input.value = "Trail crew";
        input.dispatchEvent(new Event("input", { bubbles: true }));
        await settle();
        document.querySelector<HTMLElement>("[data-testid='rename-save']")!.click();
        await settle();

        expect(roomsOf().rename).toHaveBeenCalledWith(hike.channel_id, "Trail crew", expect.any(Function));
    });

    test.each([
        ["the panel", 1200, "[data-testid='panel-close']"],
        ["a phone's sheet", 390, "[data-testid='details-close']"]
    ])("%s closes from its close button, giving focus back to the title", async (_place, width, close) => {
        const w = await mountBlock(width);
        await openTeamDetails(w);

        document.querySelector<HTMLElement>(close)!.click();
        await settle();

        expect(detailsDialog()).toBeNull();
        expect(detailsPanel()).toBeNull();
        expect(document.activeElement).toBe(w.get("[data-testid='header-details']").element);
    });
});

// The members panel opens for the open conversation from a channel's facepile, a group's Members
// button, the phone's overflow menu and the details dialog's member count; a second press closes it.
// A member row opens the person's card beside the panel, and Escape gives focus back to the row.
describe("the members panel", () => {
    const hike: SidebarRow = sidebarRow({ channel_id: "c0000006-0000-4000-8000-000000000000", channel_type: "dm", name: "Hike planning", dm_people: [{ person_alias_guid: "caleb", nick_name: "Caleb", last_name: null, avatar_url: null }, { person_alias_guid: "hannah", nick_name: "Hannah", last_name: null, avatar_url: null }], dm_other_count: 2, room_kind: "group", title: "Hike planning" });

    /** Anna as chat_list_members answers her, exactly its keys. */
    const annaMember = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Anna", last_name: "Kim", avatar_url: null, is_leader: false, details: { badge_keys: ["serving"] }, can_message: true };

    function membersOf(): { state: { channelId: string | null, rows: unknown[] }, open: jest.Mock, close: jest.Mock } {
        return mockShell!.members as ReturnType<typeof membersOf>;
    }

    async function openTeam(w: VueWrapper): Promise<void> {
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await openRow(w, team.channel_id);
    }

    /** Opens the members panel the way the header offers it: the facepile, or Members in a phone's overflow menu. */
    async function openMembers(w: VueWrapper): Promise<void> {
        const pile = w.find("[data-testid='frame-main'] [data-testid='header-members']");
        if (pile.exists()) {
            await pile.trigger("click");
        }
        else {
            await w.get("[data-testid='header-more'] button").trigger("click");
            await settle();
            Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).find(i => i.textContent?.trim() === "Members")!.click();
        }

        await settle();
    }

    test("opens from a channel's facepile, named, and closes on a second press", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);

        const pile = w.get("[data-testid='frame-main'] [data-testid='header-members']");
        await pile.trigger("click");
        await settle();
        expect(membersOf().open).toHaveBeenCalledWith(team.channel_id);
        expect(w.get("[data-testid='panel-host'] [data-testid='panel-subtitle']").text()).toBe("Worship Team");
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
        expect(w.get("[data-testid='frame-main'] [data-testid='header-members']").attributes("aria-expanded")).toBe("true");

        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        await settle();
        expect(membersOf().close).toHaveBeenCalled();
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
    });

    test("opens from a group's Members button, named", async () => {
        const w = await mountBlock(1200);
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(hike);
        roomsOf().state.facts[hike.channel_id] = roomFacts({ channel_id: hike.channel_id, channel_type: "dm", name: "Hike planning", member_count: 3 });
        await settle();
        await openRow(w, hike.channel_id);

        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        await settle();
        expect(membersOf().open).toHaveBeenCalledWith(hike.channel_id);
        expect(w.get("[data-testid='panel-host'] [data-testid='panel-subtitle']").text()).toBe("Hike planning");
    });

    test("is not offered in a conversation of two", async () => {
        const w = await mountBlock(1200);
        roomsOf().state.facts[dmAnna.channel_id] = roomFacts({ channel_id: dmAnna.channel_id, channel_type: "dm", member_count: 2 });
        await openRow(w, dmAnna.channel_id);

        expect(w.find("[data-testid='header-members']").exists()).toBe(false);
    });

    test("opens from the phone's overflow menu, where the header has no facepile", async () => {
        const w = await mountBlock(390);
        await openTeam(w);

        await openMembers(w);
        expect(membersOf().open).toHaveBeenCalledWith(team.channel_id);
        expect(w.find("[data-testid='members-panel']").exists()).toBe(true);
    });

    // On a phone the panel opens on its first row, which comes with the roster's first page,
    // after the panel opened with focus on its back chevron; focus moves to the row as it lands,
    // while the person has not moved it.
    test("on a phone, gives focus to the first row as the roster's first page lands", async () => {
        const w = await mountBlock(390);
        await openTeam(w);
        let landFirstPage!: () => void;
        const members = mockShell!.members as { state: { rows: unknown[], isLoading: boolean }, open: jest.Mock };
        members.open.mockImplementation((channelId: string) => {
            (members.state as unknown as { channelId: string }).channelId = channelId;
            members.state.isLoading = true;
            return new Promise<void>(resolve => {
                landFirstPage = (): void => {
                    members.state.rows = [annaMember];
                    members.state.isLoading = false;
                    resolve();
                };
            });
        });

        await openMembers(w);
        expect(document.activeElement).toBe(w.get("[data-testid='frame-panel'] [data-testid='panel-back']").element);

        landFirstPage();
        await settle();

        expect(document.activeElement).toBe(w.get("[data-testid='members-panel'] [data-testid='member-who']").element);
    });

    test("opens from the details dialog's member count, closing the dialog", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();

        document.querySelector<HTMLElement>("[data-testid='details-members']")!.click();
        await settle();

        expect(membersOf().open).toHaveBeenCalledWith(team.channel_id);
        expect(w.find("[data-testid='members-panel']").exists()).toBe(true);
        expect(document.querySelector("[data-testid='details-close']")).toBeNull();
    });

    // Members is offered only where the header draws faces. A channel the reader is not in and a
    // room that keeps its list to its leaders carry no faces in their facts, so neither offers a
    // way in: no button, no Members in a phone's menu, and the details' count is a plain number.
    test.each([
        ["a channel the reader is not in", { is_member: false }],
        ["a room that keeps its list to its leaders", { faces: [] }]
    ])("offers no way in for %s, on a phone's menu or in the details", async (_room: string, facts: Partial<ChannelFacts>) => {
        const w = await mountBlock(390);
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12, ...facts });
        await openRow(w, team.channel_id);

        await w.get("[data-testid='header-more'] button").trigger("click");
        await settle();
        const items = Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).map(i => i.textContent?.trim());
        expect(items).not.toContain("Members");
        document.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();

        await w.get("[data-testid='header-details']").trigger("click");
        await settle();
        const count = document.querySelector<HTMLElement>("[data-testid='details-members']")!;
        expect(count.tagName).not.toBe("BUTTON");
        count.click();
        await settle();
        expect(membersOf().open).not.toHaveBeenCalled();
        expect(w.find("[data-testid='members-panel']").exists()).toBe(false);
    });

    // The open panel follows the conversation only where Members is still offered, so a room
    // with no faces to show closes it rather than drawing a list the reader cannot see.
    test("closes when the room now open carries no faces, or the open room's faces go", async () => {
        const w = await mountBlock(1200);
        const choir: SidebarRow = sidebarRow({ channel_id: "c0000021-0000-4000-8000-000000000000", name: "Choir" });
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(choir);
        roomsOf().state.facts[choir.channel_id] = roomFacts({ channel_id: choir.channel_id, name: "Choir", member_count: 30, faces: [] });
        await openTeam(w);
        await openMembers(w);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");

        await (mockShell!.selectChannel as jest.Mock)(choir.channel_id);
        await settle();
        expect(membersOf().open).not.toHaveBeenCalledWith(choir.channel_id);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");

        await (mockShell!.selectChannel as jest.Mock)(team.channel_id);
        await settle();
        await openMembers(w);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");

        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12, faces: [] });
        await settle();
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
    });

    // The church's badges are the full profile's: Details from a member's card takes the members
    // panel's place, with a way back to the list and its row.
    test("opens a member's card in the panel's room, beside the panel, Escape giving focus back to the row, and Details opens the profile with the church's badges and a way back to Members", async () => {
        const w = await mountBlock(1200);
        (mockShell!.channels as Record<string, unknown>).badges = [{ badge_key: "serving", name: "Serving", icon_css: null, bg_color: null, fg_color: null, sort_order: 1 }];
        await openTeam(w);
        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        await settle();
        membersOf().state.rows = [annaMember];
        await settle();

        const who = w.get("[data-testid='members-panel'] [data-testid='member-who']");
        await who.trigger("click");
        await settle();
        expect(profileOf().openCard).toHaveBeenCalledWith(annaMember.person_alias_guid, team.channel_id);

        profileOf().state.card = { personAliasGuid: annaMember.person_alias_guid, channelId: team.channel_id, person: { ...annaMember, is_self: false, dm_channel_id: null } } as never;
        await settle();
        const card = document.querySelector<HTMLElement>("[data-testid='profile-card']")!;
        expect(card).not.toBeNull();
        // the row is the card's anchor, inside the panel, which is what sets the card beside it,
        // and the row's face is what the card's own face lines up with
        expect(w.findComponent(ProfileCardComponent).props("anchor")).toBe(who.element);
        expect(w.findComponent(ProfileCardComponent).props("face")).toBe(who.element.closest("[data-testid='member-row']")!.querySelector(".chat-pile"));
        expect(who.element.closest(".chat-panel")).not.toBeNull();

        card.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();
        expect(document.activeElement).toBe(who.element);

        await who.trigger("click");
        profileOf().state.card = { personAliasGuid: annaMember.person_alias_guid, channelId: team.channel_id, person: { ...annaMember, is_self: false, dm_channel_id: null, details: { badge_keys: ["serving"] } } } as never;
        await settle();
        document.querySelector<HTMLElement>("[data-testid='profile-details-open']")!.click();
        await fadeOut();

        const panel = document.querySelector<HTMLElement>("[data-testid='frame-panel'] [data-testid='profile-panel']")!;
        expect(Array.from(panel.querySelectorAll("[data-testid='profile-badge']")).map(pill => pill.textContent?.trim())).toEqual(["Serving"]);
        expect(document.querySelector("[data-testid='members-panel']")).toBeNull();
        expect(membersOf().close).not.toHaveBeenCalled();

        document.querySelector<HTMLElement>("[data-testid='frame-panel'] [data-testid='panel-back']")!.click();
        await fadeOut();
        expect(document.querySelector("[data-testid='members-panel']")).not.toBeNull();
        expect(document.activeElement?.closest("[data-person]")?.getAttribute("data-person")).toBe(annaMember.person_alias_guid);
    });

    // The Members row that opened the profile went with the list the profile took the place of, so
    // its X gives focus to the header's Members button, the way back to that list.
    test("a profile opened from Members and closed by its X gives focus to the header's Members button", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        await settle();
        membersOf().state.rows = [annaMember];
        await settle();

        await w.get("[data-testid='members-panel'] [data-testid='member-who']").trigger("click");
        profileOf().state.card = { personAliasGuid: annaMember.person_alias_guid, channelId: team.channel_id, person: { ...annaMember, is_self: false, dm_channel_id: null } } as never;
        await settle();
        document.querySelector<HTMLElement>("[data-testid='profile-details-open']")!.click();
        await fadeOut();
        expect(document.querySelector("[data-testid='frame-panel'] [data-testid='profile-panel']")).not.toBeNull();

        await w.get("[data-testid='frame-panel'] [data-testid='panel-close']").trigger("click");
        await fadeOut();

        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(document.activeElement).toBe(w.get("[data-testid='frame-main'] [data-testid='header-members']").element);
    });

    test.each([1200, 390])("a member's Message opens New message with that person chosen at width %i", async width => {
        const w = await mountBlock(width);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        profileOf().readPerson.mockResolvedValue({ ok: true, person: { ...annaMember, is_self: false, dm_channel_id: null } });
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        await settle();

        expect(directMessagesOf().begin).toHaveBeenCalledWith([{
            person_alias_guid: annaMember.person_alias_guid,
            nick_name: annaMember.nick_name,
            last_name: annaMember.last_name,
            avatar_url: annaMember.avatar_url
        }]);
        expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe("newdm");
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
    });

    test.each([1200, 390])("a member's Message opens their existing conversation at width %i", async width => {
        const w = await mountBlock(width);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        profileOf().readPerson.mockResolvedValue({ ok: true, person: { ...annaMember, is_self: false, dm_channel_id: dmAnna.channel_id } });
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenLastCalledWith(dmAnna.channel_id);
        expect(profileOf().readPerson).toHaveBeenCalledWith(annaMember.person_alias_guid, team.channel_id);
        expect(directMessagesOf().begin).not.toHaveBeenCalled();
        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
    });

    // Someone the sidebar's search found goes where their card's Message goes. One who could not be
    // read is New message's to look up again, which says there what failed.
    test.each([
        ["the conversation they already have", { ok: true, person: { ...annaMember, is_self: false, dm_channel_id: dmAnna.channel_id } }, null],
        ["New message with none", { ok: true, person: { ...annaMember, is_self: false, dm_channel_id: null } }, "newdm"],
        ["New message when they could not be read", { ok: false, error: { code: "rpc.unavailable", severity: "failed" } }, "newdm"]
    ])("a person found in the sidebar's search opens %s", async (_, answer, view) => {
        const w = await mountBlock(1200);
        await openTeam(w);
        profileOf().readPerson.mockResolvedValue(answer);
        const person = { person_alias_guid: annaMember.person_alias_guid, nick_name: annaMember.nick_name, last_name: annaMember.last_name, avatar_url: annaMember.avatar_url };

        w.findComponent(ChannelSidebarComponent).vm.$emit("person", person);
        await settle();

        expect(w.find("[data-testid='main-view']").exists() ? w.get("[data-testid='main-view']").attributes("data-kind") : null).toBe(view);
        if (view) {
            expect(directMessagesOf().begin).toHaveBeenCalledWith([person]);
        }
        else {
            expect(mockShell!.selectChannel).toHaveBeenLastCalledWith(dmAnna.channel_id);
            expect(directMessagesOf().begin).not.toHaveBeenCalled();
        }
    });

    test("a person found in the sidebar's search opens nothing once another conversation was chosen", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        let resolvePerson!: (person: unknown) => void;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => { resolvePerson = resolve; }));

        w.findComponent(ChannelSidebarComponent).vm.$emit("person", annaMember);
        await openRow(w, dmAnna.channel_id);
        resolvePerson({ ok: true, person: { ...annaMember, is_self: false, dm_channel_id: null } });
        await settle();

        expect(w.find("[data-testid='main-view']").exists()).toBe(false);
    });

    // Nothing opens after a failed lookup, so the press is answered in a notice. A person who has
    // chosen another conversation since asked for something else, and is told nothing.
    test.each([
        ["the server's words", { code: "rpc.person_not_found", severity: "failed", text: "This person isn't available." }, "This person isn't available."],
        ["its own words", { code: "rpc.unavailable", severity: "failed" }, "Couldn't open the conversation. Try again in a moment."]
    ])("a member's Message whose lookup fails says so in %s", async (_, error, words) => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        profileOf().readPerson.mockResolvedValue({ ok: false, error });
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        await settle();

        expect(w.findAll(".chat-notice.is-failure .chat-notice-words").map(n => n.text())).toEqual([words]);
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
    });

    test("a member's Message that fails after another conversation was selected says nothing", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        let resolvePerson!: (person: unknown) => void;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => { resolvePerson = resolve; }));
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        await openRow(w, dmAnna.channel_id);
        resolvePerson({ ok: false, error: { code: "rpc.unavailable", severity: "failed" } });
        await settle();

        expect(w.findAll(".chat-notice")).toHaveLength(0);
    });

    // The press asked for the conversation, and a slow answer still opens it, but the person who has
    // gone on to type somewhere else keeps their place there.
    test.each([["New message", null], ["their conversation", dmAnna.channel_id]])("a member's Message answered late opens %s and leaves focus where the person put it since", async (_, conversationId) => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        let resolvePerson!: (person: unknown) => void;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => { resolvePerson = resolve; }));
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        w.get<HTMLElement>("[data-testid='sidebar-search']").element.focus();
        resolvePerson({ ok: true, person: { ...annaMember, is_self: false, dm_channel_id: conversationId } });
        await settle();

        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("false");
        expect(focusedTestId()).toBe("sidebar-search");
    });

    test("a member's Message drops a profile answer after the person went back to writing in the conversation", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        let resolvePerson!: (person: unknown) => void;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => { resolvePerson = resolve; }));
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        w.get<HTMLElement>("[data-testid='frame-main'] [data-testid='composer-input']").element.focus();
        resolvePerson({ ok: true, person: { ...annaMember, is_self: false, dm_channel_id: null } });
        await settle();

        expect(directMessagesOf().begin).not.toHaveBeenCalled();
        expect(focusedTestId()).toBe("composer-input");
    });

    test("a member's Message drops a profile answer after another conversation was selected", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        let resolvePerson!: (person: unknown) => void;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => { resolvePerson = resolve; }));
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        await openRow(w, dmAnna.channel_id);
        resolvePerson({ ok: true, person: { ...annaMember, is_self: false, dm_channel_id: "c0000009-0000-4000-8000-000000000000" } });
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenLastCalledWith(dmAnna.channel_id);
        expect(directMessagesOf().begin).not.toHaveBeenCalled();
    });

    test("a member's Message drops a profile answer once the person writes in the room beside the panel", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        let resolvePerson!: (person: unknown) => void;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => { resolvePerson = resolve; }));
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        await w.get("[data-testid='composer-input']").trigger("input");
        resolvePerson({ ok: true, person: { ...annaMember, is_self: false, dm_channel_id: dmAnna.channel_id } });
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenLastCalledWith(team.channel_id);
    });

    test("a member's Message that fails says so to a person writing in the room beside the panel", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        let resolvePerson!: (person: unknown) => void;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => { resolvePerson = resolve; }));
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        await w.get("[data-testid='composer-input']").trigger("input");
        resolvePerson({ ok: false, error: { code: "rpc.unavailable", severity: "failed" } });
        await settle();

        expect(w.findAll(".chat-notice.is-failure .chat-notice-words").map(n => n.text())).toEqual(["Couldn't open the conversation. Try again in a moment."]);
    });

    test("a member's Message drops a profile answer after the same members panel was closed and reopened", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await openMembers(w);
        membersOf().state.rows = [annaMember];
        let resolvePerson!: (person: unknown) => void;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => { resolvePerson = resolve; }));
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        await w.get("[data-testid='panel-close']").trigger("click");
        await settle();
        await openMembers(w);
        resolvePerson({ ok: true, person: { ...annaMember, is_self: false, dm_channel_id: dmAnna.channel_id } });
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenLastCalledWith(team.channel_id);
        expect(directMessagesOf().begin).not.toHaveBeenCalled();
        expect(w.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");
    });

    test("no longer opens from a keyboard shortcut", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);

        await w.get("[data-testid='chat-shell']").trigger("keydown", { key: "M", altKey: true, shiftKey: true });
        await settle();
        expect(membersOf().open).not.toHaveBeenCalled();
        expect(w.find("[data-testid='members-panel']").exists()).toBe(false);
    });

    /** Opens the members panel on the team channel, with Anna loaded and the rights given. */
    async function openManaged(w: VueWrapper): Promise<Record<string, unknown> & { state: Record<string, unknown> }> {
        await openTeam(w);
        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        await settle();
        const members = mockShell!.members as Record<string, unknown> & { state: Record<string, unknown> };
        members.state.rows = [annaMember];
        members.state.canManageMembers = true;
        await settle();
        return members;
    }

    test("reaching for the header's members button reads the room's rights ahead, and only Add people's place waits for them", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        const members = mockShell!.members as Record<string, jest.Mock> & { state: Record<string, unknown> };

        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("pointerenter");
        expect(members.readAhead).toHaveBeenCalledWith(team.channel_id);

        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        await settle();
        members.state.rows = [annaMember];
        members.state.isReadingRights = true;
        await settle();
        expect(w.find("[data-testid='member-skeleton']").exists()).toBe(false);
        expect(w.find("[data-testid='members-foot']").classes()).toContain("is-reserved");
        expect(w.find("[data-testid='members-add']").exists()).toBe(false);

        members.state.isReadingRights = false;
        members.state.canManageMembers = true;
        await settle();
        expect(w.find("[data-testid='members-foot']").classes()).not.toContain("is-reserved");
        expect(w.find("[data-testid='members-add']").exists()).toBe(true);
    });

    test("the panel's Add people opens the dialog over the frame, which searches, adds and closes through the roster", async () => {
        const w = await mountBlock(1200);
        const members = await openManaged(w);

        await w.get("[data-testid='members-add']").trigger("click");
        await settle();
        expect(members.openAdd).toHaveBeenCalled();
        (members.state.adding as Record<string, unknown>).isOpen = true;
        await settle();

        const dialog = w.get("[data-testid='add-people']");
        expect(dialog.element.closest("[data-testid='chat-frame']")).not.toBeNull();
        expect(dialog.element.closest(".chat-panel")).toBeNull();
        expect(w.get("[data-testid='add-people'] .chat-dialog-title").text()).toBe("Add people to Worship Team");

        await w.get("[data-testid='ap-input']").setValue("aa");
        expect(members.setAddQuery).toHaveBeenCalledWith("aa");

        Object.assign(members.state.adding as Record<string, unknown>, { query: "aa", error: { code: "rpc.transport", severity: "failed" } });
        await settle();
        await w.get("[data-testid='ap-search-retry']").trigger("click");
        expect(members.retryAdd).toHaveBeenCalled();

        await w.get("[data-testid='ap-cancel']").trigger("click");
        expect(members.closeAdd).toHaveBeenCalled();
    });

    test("Remove in a row's menu opens the confirm over the frame, which removes and cancels through the roster", async () => {
        const w = await mountBlock(1200);
        const members = await openManaged(w);

        await w.get("[data-testid='member-more']").trigger("click");
        await settle();
        document.querySelector<HTMLElement>("[data-key='remove']")!.click();
        await settle();
        expect(members.askRemove).toHaveBeenCalledWith(annaMember.person_alias_guid);

        members.state.confirming = annaMember;
        await settle();
        const confirm = document.querySelector<HTMLElement>("[data-testid='remove-member'] [data-testid='dialog-confirm']")!;
        expect(confirm.closest(".chat-panel")).toBeNull();
        confirm.click();
        await settle();
        expect(members.remove).toHaveBeenCalledWith(null);

        document.querySelector<HTMLElement>("[data-testid='remove-member'] [data-testid='dialog-cancel']")!.click();
        await settle();
        expect(members.cancelRemove).toHaveBeenCalled();
    });

    test("a row's refusal is dismissed through the roster", async () => {
        const w = await mountBlock(1200);
        const members = await openManaged(w);
        members.state.removals = { [annaMember.person_alias_guid]: { kind: "refused", text: "That person isn't in this conversation.", isStale: true } };
        await settle();

        await w.get("[data-testid='member-refusal-dismiss']").trigger("click");
        expect(members.dismissRemoval).toHaveBeenCalledWith(annaMember.person_alias_guid);
    });

    test("a join refused because the sign-in changed stops the old session and reloads", async () => {
        await mountBlock(1200);
        mockInvoke.mockResolvedValueOnce({ isSuccess: true, data: { code: "person_changed" } });
        await mockShellOptions!.joinChannel!(team.channel_id);
        expect(mockShell!.personChanged).toHaveBeenCalledTimes(1);
    });

    test("the page asks Rock's doors for the rights, an add and a remove, and a door Rock answered without is unreached", async () => {
        await mountBlock(1200);
        const options = mockShellOptions!;
        mockInvoke.mockResolvedValueOnce({ isSuccess: true, data: { canManageMembers: true, canRename: true, lastLeaderPersonAliasGuid: annaMember.person_alias_guid } });
        mockInvoke.mockResolvedValueOnce({ isSuccess: true, data: { code: "ok", message: null, isPending: true } });
        mockInvoke.mockResolvedValueOnce({ isSuccess: false, errorMessage: "Request failed", data: null });

        expect(await options.getMemberRights!(team.channel_id)).toEqual({ canManageMembers: true, canRename: true, lastLeaderPersonAliasGuid: annaMember.person_alias_guid });
        expect(await options.addMembers!(team.channel_id, [annaMember.person_alias_guid])).toEqual({ code: "ok", message: null, isPending: true });
        expect(await options.removeMember!(team.channel_id, annaMember.person_alias_guid, null)).toEqual({ code: "door.unavailable", message: "Request failed", isPending: false });

        const callerPersonAliasGuid = (mockConfig.session as { personAliasGuid: string }).personAliasGuid;
        expect(mockInvoke.mock.calls).toEqual([
            ["GetMemberRights", { callerPersonAliasGuid, channelGuid: team.channel_id }],
            ["AddMembers", { callerPersonAliasGuid, channelGuid: team.channel_id, personAliasGuids: [annaMember.person_alias_guid] }],
            ["RemoveMember", { callerPersonAliasGuid, channelGuid: team.channel_id, personAliasGuid: annaMember.person_alias_guid, replacementPersonAliasGuid: null }]
        ]);
    });

    test("rights Rock answered without are none", async () => {
        await mountBlock(1200);
        mockInvoke.mockResolvedValueOnce({ isSuccess: false, errorMessage: "Request failed", data: null });

        expect(await mockShellOptions!.getMemberRights!(team.channel_id)).toEqual({ canManageMembers: false, canRename: false, lastLeaderPersonAliasGuid: null });
    });

});

// The person's settings across the block: the details' notify mode, Star and Hide, the header's
// bell and Star, and Chat settings from the sidebar's foot or the person's own card, each asking
// the shell's settings to save; the composer locked with the row's sentence where the person
// cannot post, and counting down to the row's limit.
describe("settings", () => {
    function prefsOf(): Record<string, jest.Mock> & { state: Record<string, unknown> } {
        return mockShell!.prefs as ReturnType<typeof prefsOf>;
    }

    function settingsDialog(): HTMLElement | null {
        return document.querySelector<HTMLElement>("[data-testid='settings-close']")?.closest<HTMLElement>("[role='dialog']") ?? null;
    }

    async function openTeam(w: VueWrapper): Promise<void> {
        roomsOf().state.facts[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await openRow(w, team.channel_id);
    }

    test("the details' notify mode, Star and Hide ask the settings to save, for the open room", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();

        document.querySelectorAll<HTMLElement>("[data-testid='notify-option']")[2].click();
        document.querySelector<HTMLElement>("[data-testid='switch-star'] [role='switch']")!.click();
        document.querySelector<HTMLElement>("[data-testid='switch-hide'] [role='switch']")!.click();
        await settle();

        expect(prefsOf().choose.mock.calls).toEqual([
            [team.channel_id, { kind: "notify", mode: "silent", isFromMenu: false }],
            [team.channel_id, { kind: "star", isStarred: true, isFromMenu: false }],
            [team.channel_id, { kind: "hide", isHidden: true }]
        ]);
    });

    test("the details show the room's mode and star from its sidebar row", async () => {
        const w = await mountBlock(1200);
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(0, 1, { ...team, notify_mode: "mentions", is_favorite: true });
        await settle();
        await openTeam(w);
        await w.get("[data-testid='header-details']").trigger("click");
        await settle();

        const checked = Array.from(document.querySelectorAll<HTMLElement>("[data-testid='notify-option']")).map(o => o.getAttribute("aria-checked"));
        expect(checked).toEqual(["false", "true", "false"]);
        expect(document.querySelector("[data-testid='switch-star'] [role='switch']")?.getAttribute("aria-checked")).toBe("true");
    });

    test("the header's bell and Star ask the settings to save, as from the header", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);

        await w.get("[data-testid='header-notify'] button").trigger("click");
        await settle();
        document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitemradio']")[1].click();
        await settle();
        await w.get("[data-testid='header-star']").trigger("click");
        await settle();

        expect(prefsOf().choose.mock.calls).toEqual([
            [team.channel_id, { kind: "notify", mode: "mentions" }],
            [team.channel_id, { kind: "star" }]
        ]);
    });

    test("the header offers Turn on notifications while the shell says the church's timing offers it", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        expect(w.find("[data-testid='push-offer']").exists()).toBe(false);

        mockShell!.state.isPushOffered = true;
        await settle();
        await w.get("[data-testid='push-offer']").trigger("click");

        expect(mockShell!.turnOnPush).toHaveBeenCalled();
    });

    async function openSection(key: string): Promise<void> {
        document.querySelector<HTMLElement>(`[data-testid='settings-section'][data-section='${key}']`)!.click();
        await settle();
    }

    test("Settings opens from her own menu, its switches reach the shell, and focus comes back to her face", async () => {
        const w = await mountBlock(1200);

        const me = await openSettings(w);
        expect(document.querySelector("[role='menu']")).toBeNull();

        const dialog = settingsDialog();
        expect(dialog).not.toBeNull();
        expect(document.getElementById(dialog!.getAttribute("aria-labelledby") ?? "")?.textContent?.trim()).toBe("Settings");

        document.querySelector<HTMLElement>("[data-testid='switch-open_dm'] [role='switch']")!.click();
        await openSection("notifications");
        document.querySelector<HTMLElement>("[data-testid='switch-reaction_push'] [role='switch']")!.click();
        document.querySelector<HTMLElement>("[data-testid='switch-push'] [role='switch']")!.click();
        await settle();

        expect(prefsOf().setSwitch.mock.calls).toEqual([["open_dm", true], ["reaction_push", false]]);
        expect(mockShell!.turnOnPush).toHaveBeenCalled();

        mockShell!.state.push = "on";
        await settle();
        document.querySelector<HTMLElement>("[data-testid='switch-push'] [role='switch']")!.click();
        await settle();
        expect(mockShell!.turnOffPush).toHaveBeenCalled();

        document.querySelector<HTMLElement>("[data-testid='settings-close']")!.click();
        await settle();
        expect(settingsDialog()).toBeNull();
        expect(document.activeElement).toBe(me);
    });

    // The sidebar's foot is her face and name alone, the one way to her menu and Settings in it.
    test("draws no settings button of its own in the sidebar's foot", async () => {
        const w = await mountBlock(1200);

        expect(w.get(".chat-side-me").findAll("button").map(button => button.attributes("data-testid"))).toEqual(["sidebar-me"]);
    });

    // The desktop app reads it before it restarts itself for an update: only "false" says nothing would be lost.
    test("the page says there is something unsent until it is ready to know, then as the shell does", async () => {
        mockStarting = true;
        const w = await mountBlock(1200);
        const unsent = (): string | null => shellRoot(w).getAttribute("data-unsent");
        const drafts = mockShell!.drafts as ReturnType<typeof createDrafts>;
        const state = mockShell!.state as { phase: string };
        expect(unsent()).toBe("true");

        state.phase = "ready";
        await settle();
        expect(unsent()).toBe("false");
        drafts.write(team.channel_id, "Words");
        await settle();
        expect(unsent()).toBe("true");
        drafts.write(team.channel_id, "");
        await settle();
        expect(unsent()).toBe("false");

        // what is typed in a dialog, which the shell keeps in memory alone
        for (const [holder, open] of [["reports", { subject: { kind: "person", channelId: team.channel_id, person: annaPerson } }], ["forwards", { message: timelineOf(team.channel_id).messages[0] ?? { id: 1, body: "Hi" } }]] as const) {
            const held = (mockShell![holder] as { state: Record<string, unknown> }).state;
            Object.assign(held, open);
            await settle();
            expect(unsent()).toBe("false");
            held.note = "Please look at this";
            await settle();
            expect(unsent()).toBe("true");
            Object.assign(held, { subject: null, message: null });
            await settle();
            expect(unsent()).toBe("false");
        }

        state.phase = "refused";
        await settle();
        expect(unsent()).toBe("true");
    });

    // Text size is this computer's: the block draws the whole chat by it, and it is still there after a reload.
    test("a text size picked in Settings is the whole chat's at once, and the next page's", async () => {
        const w = await mountBlock(1200);
        expect(w.get("[data-testid='chat-shell']").attributes("data-text-size")).toBe("default");

        await openSettings(w);
        await openSection("appearance");
        document.querySelectorAll<HTMLElement>("[data-testid='text-size-option']")[2].click();
        await settle();
        expect(w.get("[data-testid='chat-shell']").attributes("data-text-size")).toBe("large");
        w.unmount();

        const again = await mountBlock(1200);
        expect(again.get("[data-testid='chat-shell']").attributes("data-text-size")).toBe("large");
        localStorage.clear();
    });

    // Animations are this computer's, as text size is: the chat's root carries the one answer the
    // styles still motion by, everything drawn over the chat (the settings window itself) inside it,
    // so a choice takes at once with no reload, Off stilling a computer that asks for nothing and On
    // moving one that asks for less, and the next page opens by it.
    test("animations turned off in Settings still the whole chat at once, its windows too, and the next page's", async () => {
        const original = window.matchMedia;
        let isAsked = false;
        window.matchMedia = ((query: string) => ({ media: query, matches: query === "(prefers-reduced-motion: reduce)" && isAsked, addEventListener: () => undefined, removeEventListener: () => undefined })) as unknown as typeof window.matchMedia;
        try {
            const w = await mountBlock(1200);
            const root = (): string | undefined => w.get("[data-testid='chat-shell']").attributes("data-motion");
            expect(root()).toBe("full");

            await openSettings(w);
            await openSection("appearance");
            document.querySelectorAll<HTMLElement>("[data-testid='animations-option']")[2].click();
            await settle();
            expect(root()).toBe("reduced");
            expect(settingsDialog()!.closest(".chat-shell")).toBe(w.get("[data-testid='chat-shell']").element);
            w.unmount();

            isAsked = true;
            const again = await mountBlock(1200);
            expect(again.get("[data-testid='chat-shell']").attributes("data-motion")).toBe("reduced");
            await openSettings(again);
            await openSection("appearance");
            document.querySelectorAll<HTMLElement>("[data-testid='animations-option']")[1].click();
            await settle();
            expect(again.get("[data-testid='chat-shell']").attributes("data-motion")).toBe("full");
        }
        finally {
            window.matchMedia = original;
            localStorage.clear();
        }
    });

    // Where chat is the whole page, as on the Chat site, light or dark is this computer's: picked in
    // Settings, it is the page's theme at once, which the chat and Rock's styles both read, and the
    // next page opens by it. On a Rock page Rock's theme decides, so the chat leaves it alone.
    test("light or dark picked in Settings on chat's whole page is the page's at once, and the next page's", async () => {
        const html = document.documentElement;
        html.setAttribute("data-chat-whole-page", "");
        try {
            const w = await mountBlock(1200);
            expect(html.getAttribute("theme")).toBe("system");

            await openSettings(w);
            await openSection("appearance");
            expect(document.body.textContent).not.toContain("Light or dark follows Rock.");
            document.querySelectorAll<HTMLElement>("[data-testid='appearance-option']")[2].click();
            await settle();
            expect(html.getAttribute("theme")).toBe("dark");
            w.unmount();

            html.removeAttribute("theme");
            await mountBlock(1200);
            expect(html.getAttribute("theme")).toBe("dark");
        }
        finally {
            html.removeAttribute("data-chat-whole-page");
            html.removeAttribute("theme");
            localStorage.clear();
        }
    });

    test("on a Rock page light or dark is Rock's, and Settings says so", async () => {
        const w = await mountBlock(1200);
        expect(document.documentElement.hasAttribute("theme")).toBe(false);

        await openSettings(w);
        await openSection("appearance");
        expect(document.querySelector("[data-testid='settings-appearance']")).toBeNull();
        expect(document.body.textContent).toContain("Light or dark follows Rock.");
    });

    // The shell asks Rock and holds how it went, so a refusal that comes after Settings was closed is
    // said over the conversation, and one not yet let go is still there when Settings opens again.
    test("Sign out of every desktop app is the shell's, and a refusal is said wherever the person is until it is let go", async () => {
        window.rockChatDesktop = { live: jest.fn(), badge: jest.fn(), dismiss: jest.fn(), notify: jest.fn(), listen: () => () => undefined } as unknown as Window["rockChatDesktop"];
        try {
            const w = await mountBlock(1200);
            const state = mockShell!.state as { appSignOut: string };
            const refusal = (): Element | null => document.querySelector("[data-testid='error-toast'] [data-code='app-sign-out']");
            await openSettings(w);
            await openSection("desktop");
            document.querySelector<HTMLElement>("[data-testid='sign-out-ask']")!.click();
            await settle();
            document.querySelector<HTMLElement>("[data-testid='dialog-confirm']")!.click();
            await settle();
            expect(mockShell!.signOutApps).toHaveBeenCalledTimes(1);

            document.querySelector<HTMLElement>("[data-testid='settings-close']")!.click();
            await fadeOut();
            expect(refusal()).toBeNull();
            state.appSignOut = "failed";
            await settle();
            expect(refusal()?.textContent).toContain("Couldn't sign out your desktop apps.");

            // one voice: the window says it while it is open, the toast while it is not
            await openSettings(w);
            expect(refusal()).toBeNull();
            await openSection("desktop");
            expect(document.querySelector("[data-testid='sign-out-apps'] [data-testid='switch-note']")?.textContent).toContain("Couldn't sign out your desktop apps.");
            document.querySelector<HTMLElement>("[data-testid='settings-close']")!.click();
            await fadeOut();

            const button = (label: string): HTMLElement => Array.from(refusal()!.querySelectorAll<HTMLElement>("button")).find(one => (one.getAttribute("aria-label") ?? one.textContent!.trim()) === label)!;
            button("Try again").click();
            await settle();
            expect(mockShell!.signOutApps).toHaveBeenCalledTimes(2);
            expect(refusal()).toBeNull();

            state.appSignOut = "failed";
            await settle();
            button("Dismiss").click();
            await settle();
            expect(state.appSignOut).toBe("none");
            expect(refusal()).toBeNull();
        }
        finally {
            delete window.rockChatDesktop;
        }
    });

    test("the words of a lost conversation are given back in one notice, to copy or let go", async () => {
        await mountBlock(1200);
        const wordsBack = mockShell!.wordsBack as { sentence: string | null, hasText: boolean, copy: jest.Mock, drop: jest.Mock };
        const notice = (): HTMLElement | null => document.querySelector("[data-code='words-back']");
        expect(notice()).toBeNull();

        Object.assign(wordsBack, { sentence: "Your message “Bring the key” wasn't sent.", hasText: true });
        await settle();
        expect(notice()!.textContent).toContain("Your message “Bring the key” wasn't sent.");
        const [copy, dismiss] = Array.from(notice()!.querySelectorAll("button"));
        copy.click();
        await settle();
        expect(wordsBack.copy).toHaveBeenCalledTimes(1);
        expect(notice()).not.toBeNull();
        dismiss.click();
        expect(wordsBack.drop).toHaveBeenCalledTimes(1);

        Object.assign(wordsBack, { sentence: "Your message wasn't sent.", hasText: false });
        await settle();
        expect(notice()!.textContent).not.toContain("Copy text");
    });

    test("a notice whose news another took over is no longer drawn", async () => {
        await mountBlock(1200);
        const isOver = ref(false);
        mockShellOptions!.notify!({ code: "edit-not-saved", text: "Your edit wasn't saved.", icon: "alert", tone: "failure", isOver: () => isOver.value });
        await settle();
        expect(document.querySelector("[data-code='edit-not-saved']")).not.toBeNull();
        isOver.value = true;
        await settle();
        expect(document.querySelector("[data-code='edit-not-saved']")).toBeNull();
        isOver.value = false;
        await settle();
        expect(document.querySelector("[data-code='edit-not-saved']")).toBeNull();
    });

    test("the blocks are told Chat settings shows their list from its open to its close", async () => {
        const w = await mountBlock(1200);
        const state = mockShell!.blocks.state as unknown as { isListShown?: boolean };

        await openSettings(w);
        expect(state.isListShown).toBe(true);

        document.querySelector<HTMLElement>("[data-testid='settings-close']")!.click();
        await fadeOut();
        expect(state.isListShown).toBe(false);
    });

    // Unblock asks in a dialog over Settings, so only its yes reaches the shell.
    test("Chat settings reads the people blocked as it opens, and Unblock on a row reaches the shell only after the question's yes", async () => {
        const w = await mountBlock(1200);
        const blocks = mockShell!.blocks as ReturnType<typeof fakeBlocks> & Record<string, jest.Mock> & { state: { people: unknown[], listState: string } };
        const sam = { person_alias_guid: "a0000005-0000-4000-8000-000000000000", nick_name: "Sam", last_name: "Ortiz", avatar_url: null };
        blocks.state.people = [sam];
        blocks.state.listState = "loaded";

        await openSettings(w);
        expect(blocks.load).toHaveBeenCalledTimes(1);

        document.querySelector<HTMLElement>("[data-testid='blocked-people']")!.click();
        await settle();
        document.querySelector<HTMLElement>("[data-testid='blocked-unblock']")!.click();
        await settle();
        expect(blocks.unblock).not.toHaveBeenCalled();

        document.querySelector<HTMLElement>("[data-testid='dialog-confirm']")!.click();
        await settle();

        expect(blocks.unblock.mock.calls).toEqual([[sam, true]]);
        expect(document.querySelector("[data-testid='dialog-confirm']")).toBeNull();
    });

    test("Block asks its one sentence, naming the person, and only Block in it blocks", async () => {
        await mountBlock(1200);
        const blocks = mockShell!.blocks as Record<string, jest.Mock> & { ask: (person: unknown) => void };

        blocks.ask({ person_alias_guid: "a0000005-0000-4000-8000-000000000000", nick_name: "Sam", last_name: "Ortiz", avatar_url: null });
        await settle();

        const dialog = document.querySelector<HTMLElement>("[data-testid='dialog']");
        expect(dialog?.textContent).toContain("Block Sam Ortiz?");
        expect(dialog?.textContent).toContain("They won't be told. You won't see their messages, and they can't message you.");
        expect(blocks.confirm).not.toHaveBeenCalled();

        document.querySelector<HTMLElement>("[data-testid='dialog-confirm']")!.click();
        await settle();
        expect(blocks.confirm).toHaveBeenCalledTimes(1);
    });

    test("Chat settings opens from the person's own card", async () => {
        const w = await mountBlock(1200);
        await openTeam(w);
        profileOf().state.card = {
            personAliasGuid: "a0000001-0000-4000-8000-000000000000",
            channelId: team.channel_id,
            person: {
                person_alias_guid: "a0000001-0000-4000-8000-000000000000",
                nick_name: "Jordan",
                last_name: "Ellis",
                avatar_url: null,
                is_self: true,
                is_leader: false,
                details: null,
                can_message: false,
                dm_channel_id: null
            }
        };
        await settle();

        document.querySelector<HTMLElement>("[data-testid='profile-settings']")!.click();
        await settle();

        expect(profileOf().closeCard).toHaveBeenCalled();
        expect(settingsDialog()).not.toBeNull();
    });

    test("the composer gives way to the locked bar with the row's sentence where the person cannot post", async () => {
        const w = await mountBlock(1200);
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(0, 1, { ...team, can_post: false, can_post_code: "rpc.not_allowed", can_post_reason: "Only leaders can post in Worship Team." });
        await settle();
        await openTeam(w);

        expect(w.get("[data-testid='frame-main'] [data-testid='composer-locked']").text()).toBe("Only leaders can post in Worship Team.");
    });

    test("in read only the locked bar says the row's sentence, the church's banner, not maintenance", async () => {
        const w = await mountBlock(1200);
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(0, 1, { ...team, can_post: false, can_post_code: "rpc.read_only", can_post_reason: "Cedar Hill's chat is read only until 9." });
        mockShell!.state.isComposerOpen = false;
        await settle();
        await openTeam(w);

        expect(w.get("[data-testid='frame-main'] [data-testid='composer-locked']").text()).toBe("Cedar Hill's chat is read only until 9.");
    });

    test.each(["main", "thread", "draft"])("%s composer uses refreshed read only while its posting row is unchanged", async (site) => {
        const w = await mountBlock(1200);
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(0, 1, { ...team, can_post: true, can_post_code: null, can_post_reason: null });
        await openTeam(w);
        let scope = "[data-testid='frame-main']";
        if (site === "thread") {
            timelineOf(team.channel_id).messages.push(storedMessage(40, { reply_count: 2 }));
            await settle();
            await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
            scope = "[data-testid='frame-panel']";
        }
        else if (site === "draft") {
            await w.get("[data-testid='new-message']").trigger("click");
            Object.assign(directMessagesOf(), {
                chosen: [annaPerson],
                lookup: { status: "new", channelId: null, isSlow: false },
                draft: { people: [annaPerson], status: "draft", body: "", channelGuid: null, phase: null }
            });
            scope = "[data-testid='new-message-view']";
        }
        await settle();
        expect(w.find(`${scope} [data-testid='composer-locked']`).exists()).toBe(false);

        // Only the refreshed settings change; the sidebar and the thread keep their old row.
        Object.assign(mockShell!.state, {
            isComposerOpen: false,
            service: { state: "read_only", banner: "Chat is read only until 9." }
        });
        await settle();

        expect(rows[0].can_post).toBe(true);
        expect(w.get(`${scope} [data-testid='composer-locked']`).text()).toBe("Chat is read only until 9.");

        Object.assign(mockShell!.state, { service: { state: "read_only", banner: null } });
        await settle();
        expect(w.get(`${scope} [data-testid='composer-locked']`).text()).toBe("Chat is read-only while we do some maintenance. You can read messages but not send them.");

        Object.assign(mockShell!.state, { service: { state: "maintenance", banner: null } });
        await settle();
        expect(w.get(`${scope} [data-testid='composer-locked']`).text()).toBe("Sending is paused for maintenance.");
    });

    test("the composer counts down to the row's limit, and a send over it is toasted", async () => {
        const w = await mountBlock(1200);
        const rows = (mockShell!.channels as { rows: SidebarRow[] }).rows;
        rows.splice(0, 1, { ...team, max_length: 5000 });
        await settle();
        await openTeam(w);

        const composer = w.findComponent(ComposerComponent);
        expect(composer.props("maxLength")).toBe(5000);

        composer.vm.$emit("overLimit", 5000);
        await settle();

        expect(w.text()).toContain("This message is over the 5,000 character limit.");
    });
});

describe("a shell rebuilt by a birthdate save", () => {
    // A birthdate that lets the person in replaces the shell rather than loading the page again,
    // so from then on every part of the frame reaches the new shell and never the stopped one.

    /** Anna as chat_list_members answers her. */
    const annaMember = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Anna", last_name: "Kim", avatar_url: null, is_leader: false, details: { badge_keys: [] }, can_message: true };

    /** A part of a shell the test reads its calls from. */
    function partOf(shell: Record<string, unknown>, name: string): Record<string, jest.Mock> & { state: Record<string, unknown> } {
        return shell[name] as Record<string, jest.Mock> & { state: Record<string, unknown> };
    }

    /**
     * Mounts the block on the Worship Team, has the shell ask for a birthdate, and saves one that
     * lets the person in. Both shells open the Worship Team, as the link names it.
     *
     * @returns The block and the shell the save replaced.
     */
    async function mountRebuilt(): Promise<{ w: VueWrapper, old: Record<string, unknown> }> {
        mockConfig.channelGuid = team.channel_id;
        const w = await mountBlock(1200);
        const old = mockShell!;
        Object.assign(old.state as Record<string, unknown>, { phase: "refused", gate: "age_verification_required" });
        await settle();

        mockInvoke.mockResolvedValue({ isSuccess: true, statusCode: 200, data: { session: mockConfig.session } });
        const prompt = (await import("../../../../src/Communication/Chat/ChatShell/components/birthdatePrompt.partial.obs")).default;
        w.findComponent(prompt).vm.$emit("save", { year: 1990, month: 1, day: 1 });
        await settle();
        await settle();

        expect(mockInvoke).toHaveBeenCalledWith("SaveBirthdate", { birthDate: { year: 1990, month: 1, day: 1 }, callerPersonAliasGuid: (mockConfig.session as { personAliasGuid: string }).personAliasGuid });
        expect(mockShell).not.toBe(old);
        return { w, old };
    }

    test("before a session exists the birthdate belongs to the person the Rock page opened for", async () => {
        mockConfig.session = { gate: "age_verification_required", personAliasGuid: null };
        const w = await mountBlock(1200);
        Object.assign(mockShell!.state as Record<string, unknown>, { phase: "refused", gate: "age_verification_required" });
        await settle();

        mockInvoke.mockResolvedValueOnce({ isSuccess: true, data: { code: "person_changed" } });
        const prompt = (await import("../../../../src/Communication/Chat/ChatShell/components/birthdatePrompt.partial.obs")).default;
        w.findComponent(prompt).vm.$emit("save", { year: 1990, month: 1, day: 1 });
        await settle();

        expect(mockInvoke).toHaveBeenCalledWith("SaveBirthdate", expect.objectContaining({ callerPersonAliasGuid: "page-owner" }));
        expect(mockShell!.personChanged).toHaveBeenCalledTimes(1);
    });

    test("the chat terms are asked for in the new shell", async () => {
        mockTermsText = { version: 1, body: "Be kind.", url: "https://example.org/terms" };
        await mountRebuilt();
        (mockShell!.terms as ReturnType<typeof createTerms>).refused();
        await settle();

        const dialog = Array.from(document.querySelectorAll("[role='dialog']")).find(one => one.textContent?.includes("Before you write"));
        expect(dialog?.textContent).toContain("Be kind.");
    });

    test("a composer's focus warms the new shell's @ picker", async () => {
        const { w, old } = await mountRebuilt();

        w.findComponent(ComposerComponent).vm.$emit("focus");

        expect(partOf(mockShell!, "mentions").warm).toHaveBeenCalledWith(team);
        expect(partOf(old, "mentions").warm).not.toHaveBeenCalled();
    });

    test("a composer's GIF topics are asked of the new shell", async () => {
        const { w, old } = await mountRebuilt();
        const provided = (w.findComponent(ComposerComponent).vm.$ as unknown as { provides: Record<symbol, Gifs> }).provides;

        await provided[gifsKey as symbol].covers();

        expect(partOf(mockShell!, "gifs").covers).toHaveBeenCalledTimes(1);
        expect(partOf(old, "gifs").covers).not.toHaveBeenCalled();
    });

    test("a focused composer follows storage in the new shell alone", async () => {
        const { w, old } = await mountRebuilt();
        const drafts = mockShell!.drafts as ReturnType<typeof createDrafts>;
        const previous = (old.drafts as ReturnType<typeof createDrafts>).of(team.channel_id);
        w.findComponent(ComposerComponent).vm.$emit("focus");
        drafts.write(team.channel_id, "saved");
        drafts.flush();
        await settle();
        const key = Array.from(mockStorage.keys()).find(k => k.endsWith(team.channel_id))!;
        const newValue = JSON.stringify({ text: "updated", mentions: [], at: Date.now() });
        window.dispatchEvent(new StorageEvent("storage", { key, newValue }));
        await settle();
        expect(w.findComponent(ComposerComponent).props("text")).toBe("updated");
        expect(previous.text).toBe("");
    });

    test("opening Chat settings reads the new shell's blocked people", async () => {
        const { w, old } = await mountRebuilt();

        await openSettings(w);

        expect(partOf(mockShell!, "blocks").load).toHaveBeenCalledTimes(1);
        expect(partOf(old, "blocks").load).not.toHaveBeenCalled();
    });

    test("an Activity tab switch reaches the new shell's threads", async () => {
        const { w, old } = await mountRebuilt();

        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
        await w.get("[data-testid='activity-tab'][data-value='threads']").trigger("click");
        await settle();

        expect(partOf(mockShell!, "threads").openList).toHaveBeenCalledWith(expect.anything(), "all");
        expect(partOf(old, "threads").openList).not.toHaveBeenCalled();
    });

    test("a member row's Message reads the person from the new shell", async () => {
        const { w, old } = await mountRebuilt();
        (partOf(mockShell!, "rooms").state.facts as Record<string, ChannelFacts>)[team.channel_id] = roomFacts({ channel_id: team.channel_id, name: "Worship Team", member_count: 12 });
        await settle();
        await w.get("[data-testid='frame-main'] [data-testid='header-members']").trigger("click");
        await settle();
        partOf(mockShell!, "members").state.rows = [annaMember];
        await settle();

        await w.get("[data-testid='member-message']").trigger("click");
        await settle();

        expect(partOf(mockShell!, "profile").readPerson).toHaveBeenCalledWith(annaMember.person_alias_guid, team.channel_id);
        expect(partOf(old, "profile").readPerson).not.toHaveBeenCalled();
    });

    test("the open conversation's title reads the new shell's sidebar", async () => {
        const { w } = await mountRebuilt();

        (mockShell!.channels as { rows: SidebarRow[] }).rows.splice(0, 1, { ...team, title: "Worship Team Leaders" });
        await settle();

        expect(w.get("[data-testid='header-title']").text()).toBe("Worship Team Leaders");
    });
});

// Before chat has signed in, the first load's veil stays and carries one status line, on the
// column's veil on a wide block and on the list's on a phone; one hidden region at the block's
// root says each stage once, outside every veil, inert and busy part of the page. New message waits
// for sign-in, as a first message can only fail before it; search stays live.
describe("a start still signing in", () => {
    type StartState = { phase: string, startWait: string | null, gate: string };
    type RevealState = { isSkeletonShown: boolean, isSidebarRevealed: boolean, isMainRevealed: boolean };
    const stateOf = (): StartState => mockShell!.state as unknown as StartState;
    const revealOf = (): RevealState => (mockShell!.reveal as { state: RevealState }).state;

    async function mountStarting(width: number): Promise<VueWrapper> {
        mockStarting = true;
        const w = await mountBlock(width);
        Object.assign(revealOf(), { isSidebarRevealed: false, isMainRevealed: false, isSkeletonShown: true });
        await settle();
        return w;
    }

    /** The chat's one polite voice, which the start speaks through as every other part does. */
    const region = (w: VueWrapper): HTMLElement => w.get("[data-testid='announcer-polite']").element as HTMLElement;

    test("speaks through the chat's one voice at the block's root, with no region of its own, empty at mount, inside nothing hidden, inert or busy", async () => {
        const w = await mountStarting(1200);
        const status = region(w);

        expect(w.find("[data-testid='start-status']").exists()).toBe(false);
        expect(w.findAll("[aria-live]").filter(live => !(live.attributes("data-testid") ?? "").startsWith("announcer-"))).toEqual([]);
        expect(status.parentElement).toBe(shellRoot(w));
        expect(status.getAttribute("aria-live")).toBe("polite");
        expect(status.textContent?.trim()).toBe("");
        for (let node: HTMLElement | null = status; node; node = node.parentElement) {
            expect(node.getAttribute("aria-hidden")).not.toBe("true");
            expect(node.hasAttribute("inert")).toBe(false);
            expect(node.getAttribute("aria-busy")).not.toBe("true");
        }
    });

    test("says each stage once and nothing on a try that changes no stage, then a refusal's sentence", async () => {
        const w = await mountStarting(1200);
        const said: string[] = [];
        const observer = new MutationObserver(() => said.push(region(w).textContent?.trim() ?? ""));
        observer.observe(region(w), { childList: true, characterData: true, subtree: true });

        // The start has one stage of words, connecting, which the whole chat's connection state
        // follows with its own Try again; a try that fails again changes nothing said.
        for (const stage of ["connecting", "connecting", "connecting"]) {
            stateOf().startWait = stage;
            await settle();
        }
        stateOf().phase = "failed";
        await settle();
        observer.disconnect();

        expect(said).toEqual([
            "Connecting to chat\u2026",
            "Chat could not start. Try again later, and let your organization know if this keeps happening."
        ]);
        // the region outlives the frame's swap for the notice, so the sentence is heard
        expect(w.find("[data-testid='chat-frame']").exists()).toBe(false);
    });

    test("says nothing once chat is ready, the start's words left for the leaving veil", async () => {
        const w = await mountStarting(1200);
        stateOf().startWait = "connecting";
        await settle();
        const said: string[] = [];
        const observer = new MutationObserver(() => said.push(region(w).textContent?.trim() ?? ""));
        observer.observe(region(w), { childList: true, characterData: true, subtree: true });

        stateOf().phase = "ready";
        await settle();
        observer.disconnect();

        expect(said).toEqual([]);
    });

    test.each([
        [1200, "frame-main", "frame-sidebar"],
        [500, "frame-sidebar", "frame-main"]
    ])("at %p wide draws the line on the veil of %p only, hidden from screen readers", async (width, drawn, bare) => {
        const w = await mountStarting(width);
        expect(w.find("[data-testid='veil-status']").exists()).toBe(false);

        stateOf().startWait = "connecting";
        await settle();

        const lines = w.findAll("[data-testid='veil-status']");
        expect(lines).toHaveLength(1);
        expect(w.find("[data-testid='" + drawn + "'] [data-testid='veil-status']").exists()).toBe(true);
        expect(w.find("[data-testid='" + bare + "'] [data-testid='veil-status']").exists()).toBe(false);
        expect(lines[0].attributes("aria-hidden")).toBe("true");
        expect(lines[0].text()).toBe("Connecting to chat\u2026");
    });

    test("New message is out of reach from mount until chat signs in, while search takes focus and keeps it when the line shows", async () => {
        const w = await mountStarting(1200);
        expect(w.get("[data-testid='new-message']").attributes("inert")).toBeDefined();

        const search = w.get("[data-testid='sidebar-search']").element as HTMLInputElement;
        search.focus();
        stateOf().startWait = "connecting";
        await settle();

        expect(document.activeElement).toBe(search);
        expect(search.closest("[inert]")).toBeNull();

        stateOf().phase = "ready";
        await settle();

        expect(w.get("[data-testid='new-message']").attributes("inert")).toBeUndefined();
    });

    // The head is drawn in its final shape from mount: Activity holds its place beside New message
    // while chat signs in, out of reach as New message is, so the search never narrows as it lands.
    test("Activity holds its place in the head from mount, out of reach until chat signs in", async () => {
        const w = await mountStarting(1200);
        const activity = w.get("[data-testid='sidebar-top'] [data-testid='sidebar-activity']");
        expect(activity.attributes("inert")).toBeDefined();

        stateOf().phase = "ready";
        await settle();

        expect(w.get("[data-testid='sidebar-activity']").element).toBe(activity.element);
        expect(activity.attributes("inert")).toBeUndefined();
    });
});

// Every face that shows a status reads the shell's one store through the block, and the first
// screen's faces paint with their badges in the frame the veil lifts: a status that lands while
// the screen is still veiled is part of what the reveal shows, never a fade after it.
describe("online status", () => {
    const annaRow = (w: VueWrapper): Element => w.get(`[data-testid='channel-row'][data-channel-id='${dmAnna.channel_id}']`).element;

    test("a two-person row in the block draws its person's badge from the shell's store", async () => {
        const w = await mountBlock(1200, true);

        mockStatus!.tell({ "anna-kim": online() });
        await settle();

        expect(badgesIn(annaRow(w)).map(badge => badge.state)).toEqual(["online"]);
    });

    test("moment 1: badges held under the veil draw as state at the reveal", async () => {
        const w = await mountBlock(1200, true);
        const reveal = (mockShell!.reveal as { state: Record<string, boolean> }).state;
        reveal.isReleased = false;
        reveal.isSidebarRevealed = false;
        reveal.isMainRevealed = false;
        await settle();

        mockStatus!.tell({ "anna-kim": online() });
        await nextTick();
        expect(badgesIn(annaRow(w))).toEqual([{ state: "online", isMoving: false }]);

        reveal.isReleased = true;
        reveal.isSidebarRevealed = true;
        reveal.isMainRevealed = true;
        await nextTick();

        expect(badgesIn(annaRow(w))).toEqual([{ state: "online", isMoving: false }]);
    });
});

// The composers' Busy note names the other person of a two-person conversation only: the shell
// hands each composer that person from the conversation's row, by its kind, and nobody in a group
// or a channel, a group showing one person included.
describe("the person a composer's Busy note is about", () => {
    const anna = dmAnna.dm_people![0];

    test("the conversation's composer is told the other person of a two-person conversation, and nobody in a channel", async () => {
        const w = await mountBlock(1200);

        await openRow(w, dmAnna.channel_id);
        expect(w.findComponent(ComposerComponent).props("busyPerson")).toEqual(anna);

        await openRow(w, team.channel_id);
        expect(w.findComponent(ComposerComponent).props("busyPerson")).toBeNull();
    });

    test("a group showing a single person is not a two-person conversation, so its composer is told nobody", async () => {
        const w = await mountBlock(1200);
        const listedOut = sidebarRow({
            channel_id: "c0000011-0000-4000-8000-000000000000",
            channel_type: "dm",
            dm_people: [anna],
            dm_other_count: 1,
            room_kind: "group",
            title: "Anna and 1 more"
        });
        (mockShell!.channels as { rows: SidebarRow[] }).rows.push(listedOut);
        await settle();

        await openRow(w, listedOut.channel_id);

        expect(w.findComponent(ComposerComponent).props("busyPerson")).toBeNull();
    });

    test("a thread's composer in a two-person conversation is told the same person, and in a channel's thread nobody", async () => {
        const w = await mountBlock(1200);
        const root = { reply_count: 1, last_reply_at: new Date().toISOString(), repliers: [] } as Partial<TimelineMessage>;
        timelineOf(dmAnna.channel_id).messages.push(storedMessage(40, root));
        timelineOf(team.channel_id).messages.push(storedMessage(50, root));

        await openRow(w, dmAnna.channel_id);
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        expect(w.findComponent(ThreadDrawerComponent).findComponent(ComposerComponent).props("busyPerson")).toEqual(anna);

        await openRow(w, team.channel_id);
        await w.get("[data-testid='frame-main'] [data-testid='thread-summary']").trigger("click");
        await settle();
        expect(w.findComponent(ThreadDrawerComponent).findComponent(ComposerComponent).props("busyPerson")).toBeNull();
    });
});

// Her own status is set from her own menu at the sidebar's foot and from Settings' Status group,
// one menu in both places. Each tab closes its choices once that tab has learned the church is read
// only, from its own exchange or its own refused call, as its composer closes: the menu still
// opens, every item drawn but never chosen and the banner's words as its note. A tab that has not
// yet learned keeps them open; under maintenance they stay open, a choice there waiting to be sent.
describe("her own status", () => {
    const banner = "Cedar Hill's chat is read only until 9.";

    /** Opens her own menu by her face, then its Status row, which lists the choices. */
    async function openOwnStatus(w: VueWrapper): Promise<void> {
        (w.get("[data-testid='sidebar-me']").element as HTMLElement).click();
        await settle();
        document.querySelector<HTMLElement>("[role='menu'] [data-key='status']")!.click();
        await settle();
    }

    function shellState(shell: Record<string, unknown>): Record<string, unknown> {
        return shell.state as Record<string, unknown>;
    }

    async function openSettingsChange(w: VueWrapper): Promise<HTMLElement> {
        await openSettings(w);
        return document.querySelector<HTMLElement>("[role='dialog'] [data-testid='status-change']")!;
    }

    test("is set from her own menu at the foot, and from Settings, by one save", async () => {
        const w = await mountBlock(1200);
        shellState(mockShell!).isStatusShown = true;
        await settle();

        await openOwnStatus(w);
        document.querySelector<HTMLElement>("[role='menu'] [data-key='appear_offline']")!.click();
        await settle();
        const prefs = mockShell!.prefs as { setStatus: jest.Mock };
        expect(prefs.setStatus).toHaveBeenLastCalledWith({ busy_until: null, appear_offline: true });

        const change = await openSettingsChange(w);
        change.click();
        await settle();
        document.querySelector<HTMLElement>("[role='menu'] [data-key='busy-off']")!.click();
        await settle();
        expect(prefs.setStatus).toHaveBeenLastCalledWith({ busy_until: "infinity", appear_offline: false });
    });

    test("Appear offline hides desktop pause choices and refuses a stale command", async () => {
        const actions = jest.fn();
        window.rockChatDesktop = { actions, live: jest.fn(), badge: jest.fn(), dismiss: jest.fn(), notify: jest.fn(), listen: () => () => undefined } as unknown as Window["rockChatDesktop"];
        try {
            await mountBlock(1200);
            const prefs = mockShell!.prefs as { state: { me: Record<string, unknown> }, setStatus: jest.Mock };
            const stale = actions.mock.calls.at(-1)![0];
            prefs.state.me.appear_offline = true;
            for (const key of ["pause-30", "pause-60", "pause-tomorrow", "resume"]) {
                stale(key);
            }
            await settle();
            expect(prefs.setStatus).not.toHaveBeenCalled();
            expect(actions).toHaveBeenLastCalledWith(expect.any(Function), expect.objectContaining({ canChange: false, canMessage: true }));
        }
        finally {
            delete window.rockChatDesktop;
        }
    });

    test("desktop actions open New message and share the status menu's save, lock and expiry", async () => {
        const actions = jest.fn();
        window.rockChatDesktop = { actions, live: jest.fn(), badge: jest.fn(), dismiss: jest.fn(), notify: jest.fn(), listen: () => () => undefined } as unknown as Window["rockChatDesktop"];
        try {
            const w = await mountBlock(1200);
            const prefs = mockShell!.prefs as { state: { me: Record<string, unknown> }, setStatus: jest.Mock };
            expect(actions).toHaveBeenLastCalledWith(expect.any(Function), { morning: expect.stringMatching(/^Until /), paused: false, canChange: true, canMessage: true });
            const act = (key: string): void => actions.mock.calls.at(-1)![0](key);
            const reveal = (mockShell!.reveal as { state: { isSidebarRevealed: boolean } }).state;
            reveal.isSidebarRevealed = false;
            await settle();
            expect(actions).toHaveBeenLastCalledWith(null);
            reveal.isSidebarRevealed = true;
            mockShell!.isNewMessageShown = false;
            await settle();
            expect(actions).toHaveBeenLastCalledWith(expect.any(Function), expect.objectContaining({ canMessage: false }));
            act("new-message");
            expect(directMessagesOf().begin).not.toHaveBeenCalled();
            mockShell!.isNewMessageShown = true;
            act("new-message");
            await settle();
            expect(w.get("[data-testid='main-view']").attributes("data-kind")).toBe("newdm");
            jest.useFakeTimers({ now: new Date(2027, 0, 2, 6), doNotFake: ["setImmediate", "requestAnimationFrame"] });
            mockStatus!.store.clockFrom(Date.now() / 1000);
            for (const [key, minutes] of [["pause-30", 30], ["pause-60", 60], ["pause-tomorrow", 2 * 60]] as const) {
                act(key);
                expect(prefs.setStatus).toHaveBeenLastCalledWith({ busy_until: new Date(Date.now() + minutes * 60000).toISOString(), appear_offline: false });
            }
            prefs.state.me.busy_until = new Date(Date.now() + 5000).toISOString();
            await settle();
            expect(actions).toHaveBeenLastCalledWith(expect.any(Function), { morning: expect.stringMatching(/^Until /), paused: true, canChange: true, canMessage: true });
            act("resume");
            expect(prefs.setStatus).toHaveBeenLastCalledWith({ busy_until: null, appear_offline: false });
            jest.advanceTimersByTime(5000);
            await settle();
            expect(actions).toHaveBeenLastCalledWith(expect.any(Function), { morning: expect.stringMatching(/^Until /), paused: false, canChange: true, canMessage: true });
            shellState(mockShell!).service = { state: "read_only", banner };
            await settle();
            expect(actions).toHaveBeenLastCalledWith(expect.any(Function), { morning: expect.stringMatching(/^Until /), paused: false, canChange: false, canMessage: true });
            act("pause-60");
            expect(prefs.setStatus).toHaveBeenCalledTimes(4);
            shellState(mockShell!).service = { state: "normal", banner: null };
            await settle();
            const morning = (): string => actions.mock.calls.at(-1)![1].morning.replace(/\s+/g, " ");
            expect(morning()).toBe("Until 8:00 AM");
            jest.advanceTimersByTime(2 * 3600000 - 5000);
            expect(morning()).toBe("Until tomorrow, 8:00 AM");
            act("pause-tomorrow");
            expect(prefs.setStatus).toHaveBeenLastCalledWith({ busy_until: new Date(2027, 0, 3, 8).toISOString(), appear_offline: false });
            jest.advanceTimersByTime(16 * 3600000);
            expect(morning()).toBe("Until 8:00 AM");
        }
        finally {
            jest.useRealTimers();
            delete window.rockChatDesktop;
        }
    });

    test("checks what her settings show", async () => {
        const w = await mountBlock(1200);
        shellState(mockShell!).isStatusShown = true;
        Object.assign((mockShell!.prefs as { state: { me: Record<string, unknown> } }).state.me, { busy_until: "infinity" });
        await settle();

        await openOwnStatus(w);

        expect(document.querySelector("[role='menu'] [aria-checked='true']")?.getAttribute("data-key")).toBe("busy-off");
    });

    test("with online status off, her own menu has no Status and Settings still holds the Status group", async () => {
        const w = await mountBlock(1200);

        (w.get("[data-testid='sidebar-me']").element as HTMLElement).click();
        await settle();
        expect(Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [data-key]")).map(item => item.dataset.key)).toEqual(["settings"]);
        (document.activeElement as HTMLElement).dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await settle();

        const change = await openSettingsChange(w);
        expect(change).not.toBeNull();
        expect(change.hasAttribute("aria-disabled")).toBe(false);
    });

    /** Reads the status menu as it is open, its note or null and whether every item is drawn but never chosen, then closes it and any menu it opened from. */
    async function readOpenMenu(): Promise<{ note: string | null, isClosed: boolean }> {
        const menuElement = document.querySelector("[role='menu'] [role='menuitemradio']")!.closest("[role='menu']")!;
        const radios = Array.from(menuElement.querySelectorAll("[role='menuitemradio']"));
        const read = {
            note: menuElement.querySelector("[data-testid='menu-note']")?.textContent?.trim() ?? null,
            isClosed: radios.length > 0 && radios.every(radio => radio.getAttribute("aria-disabled") === "true")
        };
        while (document.querySelector("[role='menu']")) {
            (document.activeElement as HTMLElement).dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
            await settle();
        }
        return read;
    }

    async function readMenu(button: HTMLElement): Promise<{ note: string | null, isClosed: boolean }> {
        button.click();
        await settle();
        return readOpenMenu();
    }

    async function readOwnStatus(w: VueWrapper): Promise<{ note: string | null, isClosed: boolean }> {
        await openOwnStatus(w);
        return readOpenMenu();
    }

    test("is closed in the tab that has learned the church is read only, the other tab's left open, and opens again after", async () => {
        const block = (await import("../../../../src/Communication/Chat/ChatShell/frame.partial.obs")).default;
        const tabA = mount(block, { attachTo: document.body });
        await settle();
        const shellA = mockShell!;
        const tabB = mount(block, { attachTo: document.body });
        wrapper = tabB;
        await settle();
        const shellB = mockShell!;
        try {
            Object.assign(shellState(shellA), { isStatusShown: true, service: { state: "normal", banner: null } });
            Object.assign(shellState(shellB), { isStatusShown: true, service: { state: "normal", banner: null } });
            await settle();

            // B's own exchange says read only; A has not exchanged since
            Object.assign(shellState(shellB), { isComposerOpen: false, service: { state: "read_only", banner } });
            await settle();

            // her menu still opens, on a phone too, and its choices say why none of them can be chosen
            expect(tabB.get("[data-testid='sidebar-me']").attributes("aria-disabled")).toBeUndefined();
            expect(await readOwnStatus(tabB)).toEqual({ note: banner, isClosed: true });
            expect(await readOwnStatus(tabA)).toEqual({ note: null, isClosed: false });

            // B's settings group is closed the same way
            const change = await openSettingsChange(tabB);
            expect(await readMenu(change)).toEqual({ note: banner, isClosed: true });

            // the church's banner gone, the sentence read only always has
            Object.assign(shellState(shellB), { service: { state: "read_only", banner: null } });
            await settle();
            expect(await readOwnStatus(tabB)).toEqual({ note: "Chat is read-only while we do some maintenance. You can read messages but not send them.", isClosed: true });

            // maintenance leaves it open: a choice there is sent once the platform takes it
            Object.assign(shellState(shellB), { service: { state: "maintenance", banner: null } });
            await settle();
            expect(await readOwnStatus(tabB)).toEqual({ note: null, isClosed: false });
            expect(await readMenu(change)).toEqual({ note: null, isClosed: false });

            Object.assign(shellState(shellB), { isComposerOpen: true, service: { state: "normal", banner: null } });
            await settle();
            expect(await readOwnStatus(tabB)).toEqual({ note: null, isClosed: false });
        }
        finally {
            tabA.unmount();
        }
    });

    test("while her choice keeps failing to save, her own menu's choices and the Status group say so, until it lands", async () => {
        const w = await mountBlock(1200);
        shellState(mockShell!).isStatusShown = true;
        const prefsState = (mockShell!.prefs as { state: { isStatusRetrying: boolean } }).state;
        prefsState.isStatusRetrying = true;
        await settle();

        expect(await readOwnStatus(w)).toEqual({ note: "Not saved yet. Trying again.", isClosed: false });
        const change = await openSettingsChange(w);
        expect(document.querySelector("[role='dialog'] [data-testid='status-row'] [data-testid='switch-note']")?.textContent?.trim()).toBe("Not saved yet. Trying again.");
        expect(await readMenu(change)).toEqual({ note: "Not saved yet. Trying again.", isClosed: false });

        prefsState.isStatusRetrying = false;
        await settle();
        expect(document.querySelector("[role='dialog'] [data-testid='status-row'] [data-testid='switch-note']")).toBeNull();
        expect(await readMenu(change)).toEqual({ note: null, isClosed: false });
    });

    test("keeps focus in Chat settings: Tab out of Change's menu goes on from Change, and Escape closes the menu alone", async () => {
        const w = await mountBlock(1200);
        const change = await openSettingsChange(w);
        const dialog = document.querySelector("[role='dialog']")!;

        change.click();
        await settle();
        const tab = new KeyboardEvent("keydown", { key: "Tab", bubbles: true, cancelable: true });
        (document.activeElement as HTMLElement).dispatchEvent(tab);
        await settle();
        expect(document.querySelector("[role='menu']")).toBeNull();
        expect(document.activeElement).toBe(change);
        expect(dialog.contains(document.activeElement)).toBe(true);

        change.click();
        await settle();
        (document.activeElement as HTMLElement).dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
        await settle();
        expect(document.querySelector("[role='menu']")).toBeNull();
        expect(document.querySelector("[role='dialog']")).toBe(dialog);
        expect(document.activeElement).toBe(change);
    });

    test("draws the sidebar again only when what it shows moves, not on every render of the block", async () => {
        let sidebarUpdates = 0;
        const counter = {
            updated(this: { $: { type: unknown } }): void {
                if (this.$.type === ChannelSidebarComponent) {
                    sidebarUpdates++;
                }
            }
        };
        const block = (await import("../../../../src/Communication/Chat/ChatShell/frame.partial.obs")).default;
        wrapper = mount(block, { attachTo: document.body, global: { mixins: [counter] } });
        await settle();
        shellState(mockShell!).isStatusShown = true;
        await settle();
        sidebarUpdates = 0;

        // the conversation's banner: the block draws again, the sidebar shows nothing of it
        shellState(mockShell!).banner = "Chat is read-only while we do some maintenance.";
        await settle();
        expect(sidebarUpdates).toBe(0);

        // her status moves, and the sidebar's face with it
        Object.assign((mockShell!.prefs as { state: { me: Record<string, unknown> } }).state.me, { busy_until: "infinity" });
        await settle();
        expect(sidebarUpdates).toBeGreaterThan(0);
    });
});

describe("an administrator's Browse and settings", () => {
    function asAdministrator(): void {
        ((mockShell!.members as { state: Record<string, unknown> }).state).isChatAdministrator = true;
    }

    test("Browse offers the same two filters to an administrator", async () => {
        const w = await mountBlock(1200);
        asAdministrator();
        await openRow(w, team.channel_id);
        await w.get("[data-testid='sidebar-browse']").trigger("click");
        const directory = roomsOf().state.directory;
        directory.rows = [{ channel_id: team.channel_id, name: "team", icon_url: null, campus_id: null, is_member: true, can_post_code: null, description: null, group_type_name: null }];
        directory.total = 1;
        directory.emptyKind = null;
        await settle();

        expect(w.findAll("[data-testid='directory-show-option']").map(option => option.text())).toEqual(["All", "Not joined"]);
    });

    test("Settings shows an administrator the same sections as anyone, and the same groups in each", async () => {
        const w = await mountBlock(1200);
        const sections = (): HTMLElement[] => Array.from(document.querySelectorAll<HTMLElement>("[data-testid='settings-section']"));

        /** Every section's groups, by their labels, as the window shows them one after another. */
        async function readSections(): Promise<string[][]> {
            const read: string[][] = [];
            for (const section of sections()) {
                section.click();
                await settle();
                read.push([section.dataset.section ?? "", ...Array.from(document.querySelectorAll("[role='dialog'] .chat-sg-lbl")).map(label => label.textContent?.trim() ?? "")]);
            }
            return read;
        }

        await openSettings(w);
        const asAnyone = await readSections();
        expect(asAnyone[0]).toEqual(["you", "Status", "What others see", "Who can reach you"]);

        asAdministrator();
        await settle();
        expect(await readSections()).toEqual(asAnyone);
    });
});

// The welcome guide, once on this computer in the desktop app: never in a browser or an app older
// than it, over the chat once it is ready with the chat behind out of reach, and never again once
// finished or skipped. Its choices are the ones Settings shows, by the same owners.
describe("the welcome guide", () => {
    let opensAtStart = false;
    let appearance = "system";

    /** The desktop app around the page; startup refused where the computer will not have it. */
    function standInApp(choices: { isOlder?: boolean, refusesStartup?: boolean } = {}): { sample: jest.Mock, startup: jest.Mock, appearance: jest.Mock } {
        opensAtStart = false;
        appearance = "system";
        const bridge = {
            live: jest.fn(),
            badge: jest.fn(),
            dismiss: jest.fn(),
            notify: jest.fn(),
            listen: () => () => undefined,
            sample: jest.fn(),
            startup: jest.fn(async (value?: boolean) => {
                if (value !== undefined && !choices.refusesStartup) {
                    opensAtStart = value;
                }
                return opensAtStart;
            }),
            appearance: jest.fn(async (value?: string) => appearance = value ?? appearance)
        };
        window.rockChatDesktop = (choices.isOlder ? { ...bridge, sample: undefined } : bridge) as unknown as Window["rockChatDesktop"];
        return bridge;
    }

    const guide = (): HTMLElement | null => document.querySelector("[data-testid='welcome-guide']");
    const press = (testId: string): void => document.querySelector<HTMLElement>(`[data-testid='${testId}']`)!.click();
    const stepShown = (): string | null | undefined => guide()?.querySelector(".chat-welcome-step.is-current")?.getAttribute("data-testid");

    /** Mounts the block and lets it settle until the guide, where it is shown, is drawn. */
    async function mountWithGuide(): Promise<VueWrapper> {
        const w = await mountBlock(1200);
        for (let i = 0; i < 6; i++) {
            await new Promise(resolve => setTimeout(resolve, 0));
            await settle();
        }
        return w;
    }

    beforeEach(() => localStorage.clear());

    afterEach(() => {
        delete window.rockChatDesktop;
        localStorage.clear();
    });

    /** Somebody who has never been through the guide on any device. */
    function neverWelcomed(): void {
        mockWelcomed = false;
    }

    test("somebody who knows chat is not stopped in a browser, nor in an app older than the guide", async () => {
        await mountWithGuide();
        expect(guide()).toBeNull();
        expect(document.querySelector("[data-testid='chat-frame']")!.hasAttribute("inert")).toBe(false);

        wrapper!.unmount();
        wrapper = null;
        standInApp({ isOlder: true });
        await mountWithGuide();
        expect(guide()).toBeNull();
    });

    test("somebody new sees it in a browser, and Skip marks them and this browser", async () => {
        neverWelcomed();
        await mountWithGuide();
        expect(stepShown()).toBe("welcome-step-hello");
        expect(document.querySelectorAll("[data-testid='welcome-guide'] .chat-welcome-step")).toHaveLength(6);

        press("welcome-skip");
        await settle();

        expect((mockShell!.prefs as { setWelcomed: jest.Mock }).setWelcomed).toHaveBeenCalledTimes(1);
        expect(localStorage.getItem("rock-chat:computer:welcomed")).toBe("done");
        expect(guide()).toBeNull();
    });

    test("waits for the person's own list, which says whether they are new", async () => {
        neverWelcomed();
        await mountBlock(1200);
        const state = (mockShell!.prefs as { state: { isMeRead: boolean } }).state;
        state.isMeRead = false;
        await settle();
        expect(guide()).toBeNull();

        state.isMeRead = true;
        await settle();
        expect(guide()).not.toBeNull();
    });

    test("shown once: over the chat, the chat out of reach behind it, and never again once finished", async () => {
        standInApp();
        let w = await mountWithGuide();

        const dialog = guide()!.querySelector("[role='dialog']")!;
        expect(dialog.getAttribute("aria-modal")).toBe("true");
        expect(document.getElementById(dialog.getAttribute("aria-labelledby")!)?.textContent).toContain("Welcome to Rock Chat");
        expect(document.querySelector("[data-testid='chat-frame']")!.hasAttribute("inert")).toBe(true);
        expect(stepShown()).toBe("welcome-step-hello");

        for (let i = 0; i < 4; i++) {
            press("welcome-next");
            await settle();
        }
        expect(stepShown()).toBe("welcome-step-ready");
        expect(document.querySelector("[data-testid='welcome-next']")!.textContent!.trim()).toBe("Open Rock Chat");
        press("welcome-next");
        await settle();

        expect(guide()).toBeNull();
        expect(document.querySelector("[data-testid='chat-frame']")!.hasAttribute("inert")).toBe(false);
        expect(localStorage.getItem("rock-chat:computer:welcomed")).toBe("done");

        w.unmount();
        wrapper = null;
        w = await mountWithGuide();
        expect(guide()).toBeNull();
    });

    // While the guide covers chat nothing behind it is in front of the person: the feed reports no
    // row seen, the thread none, and an alert for the open room is not taken as read on screen.
    test("everything behind it is out of view while it is up, and back in view once it closes", async () => {
        standInApp();
        await mountWithGuide();
        const hidden = (): { conversation: boolean; thread: boolean } => (mockShell!.state as unknown as { hiddenPanes: { conversation: boolean; thread: boolean } }).hiddenPanes;

        expect(hidden()).toEqual({ conversation: true, thread: true });

        press("welcome-skip");
        await settle();

        expect(guide()).toBeNull();
        expect(hidden().conversation).toBe(false);
    });

    // Nothing opened the guide, so there is no control to give focus back to: it goes where
    // opening a conversation puts it, the message box.
    test("once it closes, focus goes to the message box rather than the page", async () => {
        standInApp();
        const w = await mountWithGuide();
        await openRow(w, team.channel_id);
        document.querySelector<HTMLElement>("[data-testid='welcome-skip']")!.focus();

        press("welcome-skip");
        for (let i = 0; i < 6; i++) {
            await new Promise(resolve => setTimeout(resolve, 0));
            await settle();
        }

        expect(guide()).toBeNull();
        expect((document.activeElement as HTMLElement | null)?.closest("[data-focus-stop='composer']")).not.toBeNull();
    });

    test("once it closes, focus the person has moved since stays where they put it", async () => {
        standInApp();
        const w = await mountWithGuide();
        await openRow(w, team.channel_id);
        document.querySelector<HTMLElement>("[data-testid='welcome-skip']")!.focus();

        press("welcome-skip");
        await nextTick();
        const search = w.get("[data-testid='sidebar-search']").element as HTMLElement;
        expect(search.closest("[inert]")).toBeNull();
        search.focus();
        for (let i = 0; i < 6; i++) {
            await new Promise(resolve => setTimeout(resolve, 0));
            await settle();
        }

        expect(focusedTestId()).toBe("sidebar-search");
    });

    test("once it closes, what had focus before it came has it again", async () => {
        standInApp();
        const w = await mountBlock(1200);
        (mockShell!.state as { phase: string }).phase = "starting";
        await settle();
        const search = w.get("[data-testid='sidebar-search']").element as HTMLElement;
        search.focus();
        (mockShell!.state as { phase: string }).phase = "ready";
        await settle();
        expect(guide()!.contains(document.activeElement)).toBe(true);

        press("welcome-skip");
        await settle();
        await settle();

        expect(focusedTestId()).toBe("sidebar-search");
    });

    test("a reload halfway starts again at the first step, with the choices made kept", async () => {
        standInApp();
        let w = await mountWithGuide();
        press("welcome-next");
        await settle();
        document.querySelector<HTMLElement>("[data-testid='text-size-option'][data-value='large']")!.click();
        await settle();

        w.unmount();
        wrapper = null;
        w = await mountWithGuide();

        expect(stepShown()).toBe("welcome-step-hello");
        expect(localStorage.getItem("rock-chat:computer:text-size")).toBe("large");
    });

    test("Skip keeps what was chosen and the defaults for the rest, never asks again, and opens chat", async () => {
        const app = standInApp();
        await mountWithGuide();
        press("welcome-next");
        await settle();
        document.querySelector<HTMLElement>("[data-testid='appearance-option'][data-value='dark']")!.click();
        await settle();

        press("welcome-skip");
        await settle();

        expect(guide()).toBeNull();
        expect(app.appearance).toHaveBeenLastCalledWith("dark");
        expect(app.startup).not.toHaveBeenCalledWith(expect.anything());
        expect(Object.keys(localStorage).filter(key => key.startsWith("rock-chat:computer:"))).toEqual(["rock-chat:computer:welcomed"]);
        expect(mockShell!.turnOnPush).not.toHaveBeenCalled();
        expect(mockShell!.turnOffPush).not.toHaveBeenCalled();
    });

    test("its choices are the ones Settings shows, at once", async () => {
        standInApp();
        const w = await mountWithGuide();
        press("welcome-next");
        await settle();
        document.querySelector<HTMLElement>("[data-testid='text-size-option'][data-value='large']")!.click();
        press("welcome-next");
        await settle();
        document.querySelector<HTMLElement>("[data-testid='animations-option'][data-value='off']")!.click();
        await settle();
        press("welcome-skip");
        await settle();

        await openSettings(w);
        document.querySelector<HTMLElement>("[data-testid='settings-section'][data-section='appearance']")!.click();
        await settle();
        const checked = (testId: string): string | null | undefined => document.querySelector(`[role='dialog'] [data-testid='${testId}'][aria-checked='true']`)?.getAttribute("data-value");
        expect([checked("text-size-option"), checked("animations-option")]).toEqual(["large", "off"]);
        expect(shellRoot(w).getAttribute("data-motion")).toBe("reduced");
    });

    test("opening at start the computer refuses says so in the row, the switch back off", async () => {
        standInApp({ refusesStartup: true });
        await mountWithGuide();
        for (let i = 0; i < 4; i++) {
            press("welcome-next");
            await settle();
        }

        press("switch-startup");
        await settle();
        await settle();

        const row = document.querySelector("[data-testid='welcome-step-ready'] [data-testid='switch-startup']")!;
        expect(row.querySelector("[role='switch']")!.getAttribute("aria-checked")).toBe("false");
        expect(row.querySelector("[data-testid='switch-note']")!.textContent).toContain("This computer didn’t allow it.");
    });
});

// The desktop app gives the whole window to a page that says so, and hears it with the page's first
// picture: whichever screen that is, the root has to say it already.
describe("the desktop window's band", () => {
    test.each([["still on its way", "starting", ""], ["that failed to load", "failed", ""], ["paused for the church", "refused", "chat_paused"], ["refused to the person", "refused", "banned"]])("is carried from the first draw, and by a chat %s", async (_name, phase, gate) => {
        const ChatShell = (await import("../../../../src/Communication/Chat/ChatShell/frame.partial.obs")).default;
        wrapper = mount(ChatShell, { attachTo: document.body });
        expect(shellRoot(wrapper).getAttribute("data-title-band")).toBe("true");

        Object.assign(mockShell!.state as Record<string, unknown>, { phase, gate });
        await settle();
        expect(shellRoot(wrapper).getAttribute("data-phase")).toBe(phase);
        expect(shellRoot(wrapper).getAttribute("data-title-band")).toBe("true");
    });
});

describe("chat closed to everybody", () => {
    test.each([["chat_off", "Chat is turned off"], ["chat_ended", "Chat is turned off"], ["chat_paused", "Chat is paused"]])("at %s, nothing of the chat is left on the page but its one screen", async (gate, title) => {
        await mountBlock(1200);
        expect(document.querySelector("[data-testid='sidebar-search']")).not.toBeNull();

        Object.assign(mockShell!.state as Record<string, unknown>, { phase: "refused", gate });
        await settle();

        expect(document.querySelector("[data-testid='chat-closed']")!.textContent).toContain(title);
        expect(document.querySelector("[data-testid='chat-closed']")!.textContent).toContain("Your conversations are kept");
        expect(document.querySelector("[data-testid='sidebar-search'], [data-testid='channel-row'], .alert")).toBeNull();
    });

    test("a gate about the person keeps its warning", async () => {
        await mountBlock(1200);
        Object.assign(mockShell!.state as Record<string, unknown>, { phase: "refused", gate: "banned" });
        await settle();

        expect(document.querySelector("[data-testid='chat-closed']")).toBeNull();
        expect(document.querySelector(".alert")).not.toBeNull();
    });
});

// Right-clicks in the conversation, through the whole frame: a message's menu is its bar's own, a
// person's is the frame's, and neither opens anything by itself.
describe("a right-click in the conversation", () => {
    const annaGuid = "a0000002-0000-4000-8000-000000000000";
    const answer = { person_alias_guid: annaGuid, nick_name: "Anna", last_name: "Kim", avatar_url: null, is_self: false, is_leader: false, details: null, can_message: true, dm_channel_id: dmAnna.channel_id };

    async function opened(): Promise<VueWrapper> {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        timelineOf(team.channel_id).messages.push(storedMessage(40));
        await settle();
        return w;
    }

    async function rightClick(target: Element): Promise<void> {
        target.dispatchEvent(new MouseEvent("contextmenu", { bubbles: true, cancelable: true, button: 2, clientX: 300, clientY: 200 }));
        for (let i = 0; i < 6; i++) {
            await settle();
        }
    }

    function menuItems(): HTMLElement[] {
        return Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']"));
    }

    function choose(words: string): void {
        menuItems().find(item => item.textContent?.trim() === words)!.click();
    }

    const nameOf = (w: VueWrapper): HTMLElement => w.get("[data-message-id='40'] [data-person-opener]").element as HTMLElement;

    test("on a message opens the menu its bar's More opens, on that message", async () => {
        const w = await opened();

        await rightClick(w.get("[data-message-id='40'] [data-testid='message-body']").element);

        const labels = menuItems().map(item => item.textContent?.trim());
        expect(labels).toContain("Copy text");
        expect(labels).not.toContain("View profile");
    });

    test("on a person offers Message and View profile, and reads nothing out until one is chosen", async () => {
        const w = await opened();
        profileOf().readPerson.mockResolvedValue({ ok: true, person: answer });

        await rightClick(nameOf(w));

        expect(menuItems().map(item => item.textContent?.trim())).toEqual(["Message", "View profile"]);
        expect(profileOf().openCard).not.toHaveBeenCalled();

        choose("View profile");
        await settle();
        expect(profileOf().openCard).toHaveBeenCalledWith(annaGuid, team.channel_id);
    });

    test("Message opens the conversation the two already have", async () => {
        const w = await opened();
        profileOf().readPerson.mockResolvedValue({ ok: true, person: answer });

        await rightClick(nameOf(w));
        choose("Message");
        await settle();

        expect(mockShell!.selectChannel).toHaveBeenLastCalledWith(dmAnna.channel_id);
    });

    // Message is offered until the profile says otherwise, so it can be chosen before that answer.
    test.each([
        ["someone the two may not write to", { can_message: false }, "Direct messages aren't available with Anna."],
        ["someone the person blocked", { can_message: false, is_blocked: true }, "You blocked Anna."],
        ["someone no longer active", { is_inactive: true }, "Direct messages aren't available with Anna."]
    ])("Message chosen before the profile of %s came says why nothing opened", async (_who, extra, words) => {
        const w = await opened();
        let arrive: (result: unknown) => void = () => undefined;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => arrive = resolve));

        await rightClick(nameOf(w));
        choose("Message");
        await settle();
        mockShell!.selectChannel.mockClear();
        arrive({ ok: true, person: { ...answer, ...extra } });
        await settle();

        expect(document.body.textContent).toContain(words);
        expect(mockShell!.selectChannel).not.toHaveBeenCalled();
    });

    test("Message says nothing once the person has gone on to another conversation", async () => {
        const w = await opened();
        let arrive: (result: unknown) => void = () => undefined;
        profileOf().readPerson.mockReturnValue(new Promise(resolve => arrive = resolve));

        await rightClick(nameOf(w));
        choose("Message");
        await settle();
        await openRow(w, dmAnna.channel_id);
        arrive({ ok: true, person: { ...answer, can_message: false } });
        await settle();

        expect(document.body.textContent).not.toContain("Direct messages aren't available");
    });

    test("offers no Message to someone whose profile says the two may not write", async () => {
        const w = await opened();
        profileOf().readPerson.mockResolvedValue({ ok: true, person: { ...answer, can_message: false } });

        await rightClick(nameOf(w));

        expect(menuItems().map(item => item.textContent?.trim())).toEqual(["View profile"]);
    });
});

// A page left open for days loads itself again for newer code. The block says whether it may, and
// where the person was, and a page that comes back so opens there.
describe("the page loading itself again for newer code", () => {
    const place: Omit<LeftPlace, "touchedAt"> = {
        personAliasGuid: "a0000001-0000-4000-8000-000000000000",
        channelId: team.channel_id,
        rootId: null,
        messageId: null,
        panel: null,
        isListInFront: false
    };

    afterEach(() => sessionStorage.clear());

    test("may from a conversation at rest, and not without one", async () => {
        const w = await mountBlock(1200);
        expect(mockLeave!()).toBeNull();
        await openRow(w, team.channel_id);

        expect(mockLeave!()).toEqual(place);
    });

    test("keeps the words in the box, which wait on this computer as for any reload", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        const flushed = jest.spyOn(mockShell!.drafts as { flush: () => void }, "flush");

        expect(mockLeave!()).toEqual(place);
        expect(flushed).toHaveBeenCalled();
    });

    test.each<[string, () => void]>([
        ["a file or an edit not sent", () => (mockShell!.reloadLoses as jest.Mock).mockReturnValue("extras")],
        ["a message on its way or failed", () => Object.assign(mockShell!.sender as object, { hasPending: true })],
        ["a direct message on its way", () => Object.assign(mockShell!.directMessages as object, { hasPending: true })],
        ["a position marked unread", () => Object.assign(mockShell!, { isReadHeld: () => true })],
        ["the connection lost", () => Object.assign((mockShell!.state as { connection: object }).connection, { cause: "offline" })],
        ["words typed elsewhere on the page", () => {
            const field = document.body.appendChild(document.createElement("textarea"));
            field.value = "A note";
        }]
    ])("waits for %s", async (_what, begin) => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        begin();

        expect(mockLeave!()).toBeNull();
    });

    test("waits for an open dialog and for Browse channels", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await openSettings(w);
        expect(mockLeave!()).toBeNull();
        document.querySelector<HTMLElement>("[data-testid='settings-close']")!.click();
        await fadeOut();
        expect(mockLeave!()).toEqual(place);

        await w.get("[data-testid='sidebar-browse']").trigger("click");
        await settle();
        expect(mockLeave!()).toBeNull();
    });

    test("says a list open in the column and a phone's list in front, and comes back to them", async () => {
        const w = await mountBlock(1200);
        await openRow(w, team.channel_id);
        await w.get("[data-testid='sidebar-activity']").trigger("click");
        await settle();
        expect(mockLeave!()).toEqual({ ...place, panel: "activity" });

        sessionStorage.setItem("rock-chat:left-place", JSON.stringify({ ...place, panel: "activity" }));
        const back = await mountBlock(1200);
        await settle();
        expect((mockShell!.state as { activeChannelId: string }).activeChannelId).toBe(team.channel_id);
        expect(back.get("[data-testid='chat-frame']").attributes("data-panel-open")).toBe("true");

        sessionStorage.setItem("rock-chat:left-place", JSON.stringify({ ...place, isListInFront: true }));
        const phone = await mountBlock(390);
        await settle();
        expect((mockShell!.state as { activeChannelId: string }).activeChannelId).toBe(team.channel_id);
        expect(phone.get("[data-testid='chat-frame']").attributes("data-pane")).toBe("list");
        expect(mockLeave!()).toEqual({ ...place, isListInFront: true });
    });

    test("comes back to the message it was at and to its thread, before a link still in the address, and only for the same person", async () => {
        timelineOf(team.channel_id).messages.push(storedMessage(29), storedMessage(30), storedMessage(31));
        mockConfig.channelGuid = dmAnna.channel_id;
        sessionStorage.setItem("rock-chat:left-place", JSON.stringify({ ...place, messageId: 30, touchedAt: 5 }));
        const w = await mountBlock(1200);
        await settle();
        expect(w.findComponent(MessageFeedComponent).props("landOnId")).toBe(30);
        // nobody touched it, so it does not say they are here
        expect(mockShellOptions?.lastInputAt).toBe(5);

        sessionStorage.setItem("rock-chat:left-place", JSON.stringify({ ...place, rootId: 30 }));
        await mountBlock(1200);
        await settle();
        expect((mockShell!.threads as Record<string, jest.Mock>).openThread).toHaveBeenCalledWith(team.channel_id, 30);

        sessionStorage.setItem("rock-chat:left-place", JSON.stringify({ ...place, personAliasGuid: "somebody-else" }));
        await mountBlock(1200);
        await settle();
        expect((mockShell!.state as { activeChannelId: string }).activeChannelId).toBe(dmAnna.channel_id);
    });
});
