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
// The shell's wiring: one place that builds the timelines, the sender, the read tracker, the
// threads, the mentions, the rooms, the profile and the person's settings, and joins them to the
// sign-in (shellSession), the one call path (shellCall), the part that keeps them current
// (shellLive), the one that puts rooms on screen (pageLoad's opener), Browse's preview read
// (shellPreview), push and the chimes (shellPush) and the count of what waits (shellTitle). Each
// is its own tested module; what is here decides which hears what.
//
// Each step marks the page's performance timeline (chat:mint, chat:exchange, chat:history,
// chat:join, chat:sidebar, chat:first-message), so the time from opening the page to the first
// message on screen can be split into the steps that make it up.
import { computed, reactive } from "vue";
import { newsPast } from "./feedLayout.partial";
import { classifyPlatformError, errorKey, isConnectionCause, isReportedRefusal, messageForError } from "./errors.partial";
import { Connection, ConnectionState, createConnection, probeRock } from "./connection.partial";
import type { CallKind, CallResult } from "./platformCall.partial";
import { computeBackoff } from "./platformCall.partial";
import { createDirectMessages, DirectMessages, DoorResult, isNewMessageShown } from "./composables/useDirectMessage.partial";
import { createTimelines, heldRows, TimelineDependencies, Timelines } from "./composables/useHistory.partial";
import { createMessageMotion, MessageMotion } from "./messageMotion.partial";
import { createKeepaliveSave, createMarkAll, createReadTracker, createTabReads, createUnreadMarks, MarkAll, PageEventTargets, ReadTracker, TabReads } from "./composables/useMarkRead.partial";
import { createRealtimeHub, RealtimeClientLike, RealtimeHub, realtimeOptions } from "./composables/useRealtimeHub.partial";
import { PushDependencies, PushSound, PushState, SoundAudio } from "./composables/usePush.partial";
import { createPrefs, PersonSettingKey, PersonSettingResult, Prefs } from "./composables/usePrefs.partial";
import { StatusChannel, StatusLocks } from "./composables/statusTabs.partial";
import { Blocks, createBlocks } from "./composables/useBlocks.partial";
import { createForwards, crossingOf, Forwards } from "./composables/useForward.partial";
import { createTerms, Terms, termsNeededCode } from "./composables/useTerms.partial";
import { createReports, Reports } from "./composables/useReports.partial";
import { canMakeSendKey, createSender, isComposerOpen, isInConversation, JoinResult, lockedReason, mediaArgs, newLocalId, noKeySentence, OwnWords, peopleChangedCode, ReplyTarget, Sender, placedSentence, SendResult, wordsBack } from "./composables/useSend.partial";
import { ChatSettings, readSettings, serviceBanner } from "./composables/useSession.partial";
import { createThreads, Threads, ThreadsDependencies } from "./composables/useThreads.partial";
import { createDrafts, DraftStorage, Drafts, DraftsDependencies, peoplePlace } from "./composables/useDrafts.partial";
import { draftWords, writeCopy } from "./messageCopy.partial";
import { ActionNotice, createMessageActions, MessageActions, quoteKey } from "./composables/useMessageActions.partial";
import { createReactions, Reactions } from "./composables/useReactions.partial";
import { createScheduled, Scheduled } from "./composables/useScheduled.partial";
import { createMentions, Mentions, MentionsDependencies } from "./composables/useMentions.partial";
import { createSearch, Search } from "./composables/useSearch.partial";
import { ChannelFactsResult, createRooms, DirectoryPageResult, DirectoryRequest, factsRow, Rooms, startedRow } from "./composables/useRooms.partial";
import { createNameBadges, NameBadges } from "./composables/useNameBadges.partial";
import { createProfile, PersonProfileResult, Profile, ProfileDependencies } from "./composables/useProfile.partial";
import { createMembers, MemberDoors, Members } from "./composables/useMembers.partial";
import { createPins, Pins } from "./composables/usePins.partial";
import { AttachmentTray, Attachments, createAttachments } from "./composables/useAttachments.partial";
import { createGifs, Gifs } from "./composables/useGifs.partial";
import { createPresence, Presence } from "./composables/usePresence.partial";
import { createPageReveal, createRoomOpener, forgetRememberedRooms, OpenOutcome, PageReveal, readRememberedChannel, readRememberedDensity, readRememberedKind, readRememberedStatus, readRememberedStatusShown, rememberedChannelKey, writeRememberedDensity, writeRememberedStatus, writeRememberedStatusShown } from "./pageLoad.partial";
import { ChannelStore, createChannelStore, ReadSave } from "./stores/channelStore.partial";
import { AppSignOut, ChannelFacts, ChatError, DirectoryPage, DisplayPiece, FindDmAnswer, HistoryPage, MarkReadResult, PendingMessage, PeopleSearchAnswer, PersonProfile, PersonRow, ReactionFavorite, RoomKind, SendAnswer, SidebarRow, TimelineMessage } from "./types.partial";
import { aiSendArgs, aiSendCall } from "./aiCalls.partial";
import { revOf } from "./revisions.partial";
import { AiSession, createShellAi, ShellAi } from "./shellAi.partial";
import type { Politeness } from "./ui/announcer.partial";
import { createShellLive } from "./shellLive.partial";
import { createShellSession, MintActionResult, tokenPerson } from "./shellSession.partial";
import { createProblemReport, ProblemReporter } from "./problemReport.partial";
import { createShellCall } from "./shellCall.partial";
import { createShellPreview } from "./shellPreview.partial";
import { createShellPush } from "./shellPush.partial";
import { createShellTitle } from "./shellTitle.partial";

/**
 * The part of the platform client the shell uses: its live connection. Every call goes through
 * the shell's one call path instead, so the server can route it.
 */
export type PlatformClientLike = RealtimeClientLike;

/**
 * The realtime client's options: the pinned protocol, the reconnect waits, and whether its
 * heartbeat runs in a worker, which a hidden tab's slowed timers cannot hold back.
 */
export type RealtimeOptions = ReturnType<typeof realtimeOptions> & { worker: boolean };

/** How many of the found conversation's newest messages New message shows, as the design draws them. */
const foundHistoryLimit = 16;

/** Everything the shell reaches outside itself. */
export type ShellOptions = {
    /** The gate outcome and public settings Rock sent when the block loaded. */
    session: {
        gate?: string | null;
        projectUrl?: string | null;
        publishableKey?: string | null;
        tenantId?: string | null;
        personAliasGuid?: string | null;
        canStartDm?: boolean | null;
        isChatAdministrator?: boolean | null;
    } & AiSession;

    /** The channel a link named, or null. */
    linkedChannelId: string | null;

    /** Asks Rock for a church token. */
    mintChurchToken: () => Promise<MintActionResult>;

    /** Asks Rock's door for the conversation with these people; without it, none can start. */
    startDirectMessage?: (personAliasGuids: string[]) => Promise<DoorResult>;

    /** Asks Rock's door to join a public or pinned room; without it, a send never joins. */
    joinChannel?: (channelId: string) => Promise<JoinResult>;

    /** Asks Rock's door to take the person out of a room; without it, Leave is refused. */
    leaveChannel?: (channelId: string) => Promise<JoinResult>;

    /** Asks Rock's door to rename a group; a blank name goes back to its people's names. Without it, Rename is refused. */
    renameConversation?: (channelId: string, name: string) => Promise<JoinResult>;

    /** Asks Rock whether the person may add and remove people in a room; without it, they may not. */
    getMemberRights?: MemberDoors["getRights"];

    /** Asks Rock for its half of a profile card; without it, a card shows only what chat holds. */
    getProfileDetails?: ProfileDependencies["getProfileDetails"];

    /** Asks Rock's door to add people to a room; without it, nobody is added. */
    addMembers?: MemberDoors["addMembers"];

    /** Asks Rock's door to remove someone from a room, naming who leads next for a last leader. */
    removeMember?: MemberDoors["removeMember"];
    /** Asks Rock's door to save one of the person's two privacy switches; without it, they are refused. */
    savePersonSetting?: (setting: PersonSettingKey, value: boolean) => Promise<PersonSettingResult>;

    /**
     * Asks Rock to put the person in chat now, where the platform does not hold them yet, as in the
     * first minute of a new account. Answers true once the platform holds them; false decided
     * nothing, and the page asks the platform again by itself. Without it the page only waits.
     */
    ensurePerson?: () => Promise<boolean>;

    /** Asks Rock's door to end the person's sign-ins, desktop apps and browsers, on every computer; without it, none end. */
    endDesktopSignIns?: () => Promise<{ code: string }>;

    /**
     * Whether the page narrows the sidebar's pinned rooms and the people search to the person's
     * campus, as its block setting says.
     */
    areSharedChannelsFilteredByCampus?: boolean;

    /** Creates the platform client, whose every request reads the token through the callback. */
    createPlatformClient: (url: string, key: string, accessToken: () => Promise<string>, realtime: RealtimeOptions) => PlatformClientLike;

    /**
     * Whether a worker can run on this page. The realtime client disconnects at its worker's
     * error, so a page whose site blocks workers keeps the heartbeat on the page; none without it.
     */
    probeWorker?: () => Promise<boolean>;

    fetch: (url: string, init: RequestInit) => Promise<Response>;
    storage: DraftStorage | null;
    pageTargets: PageEventTargets;

    /** The browser's Web Locks, which let one of her tabs save her status at a time; a site without them has none. */
    locks?: StatusLocks;

    /** Opens a BroadcastChannel to her other tabs of chat; without it this tab is alone. */
    channel?: (name: string) => StatusChannel;

    /** Read the current owner and lifetime, including when this page returns from cache. */
    signInMark?: DraftsDependencies["signInMark"];
    mark: (name: string) => void;

    /** The browser's push, or nothing where this browser has none. */
    push?: Omit<PushDependencies, "settings" | "call" | "choice">;

    /** Makes the browser's audio context for the two chimes; without it, or answering null, the page plays nothing. */
    createAudio?: () => SoundAudio | null;

    /** Loads the page again; the browser's own reload when not given. */
    reloadPage?: () => void;

    /** Shows a toast that is not a failure, such as a message deleted or text copied. */
    notify?: (notice: ActionNotice) => void;

    /** Says a sentence to a screen reader in the chat's one voice; a shell with none says nothing aloud. */
    announce?: (text: string, politeness?: Politeness) => void;

    /**
     * How a jump from the mentions inbox reaches the frame's views, which the shell cannot see:
     * landing on a message in its conversation, and opening a thread at a reply.
     */
    mentionViews?: Pick<MentionsDependencies, "landInConversation" | "openThread">;

    /** A fresh request for one upload to Storage; the browser's own when not given. */
    newUploadRequest?: () => XMLHttpRequest;
};

/** What the page shows. */
export type ShellState = {
    /** Where the shell has got to. Left is chat stopped with nothing drawn, while the page loads again for another sign-in. */
    phase: "starting" | "ready" | "refused" | "failed" | "left";

    /**
     * How long the start has waited, in the words the page shows on the first load's veil: null
     * while it is quiet, then connecting. Set only while the phase is starting, and
     * kept at ready so the leaving veil carries its words out. Drawing state only: the veil and
     * the page's one announcement read it, and everything that asks whether chat is ready reads
     * the phase.
     */
    startWait: "connecting" | null;

    /** The rooms lost to the person while chat runs, where none of their own words has a place any more. */
    lostRooms: string[];

    /**
     * Whether the page load is still choosing the first conversation, which it does after the
     * shell is ready, so the page draws a loading state rather than asking the person to choose.
     */
    isOpening: boolean;

    /** The gate that refused, when one did. */
    gate: string | null;

    /** Whether chat reaches its server, as the connection owner decides for the whole chat. */
    connection: ConnectionState;

    /** Failures worth telling the person about, newest last, one per code. */
    errors: ChatError[];

    /** Each explicit choice, even when the conversation is already open beneath a full view. */
    conversationChoice: { channelId: string, position: "newest" | "resume", isContinued?: boolean } | null;

    /** The channel on screen. */
    activeChannelId: string | null;

    /** The platform's banner for the service state, or null when there is none to show. */
    banner: string | null;

    /** The latest service state and its own banner, independent of an older sidebar row. */
    service: ChatSettings["service"];

    /** Whether the banner says this Rock is too old for the platform, which is told in its own tone. */
    isUpdateRequired: boolean;

    /** Whether the composer takes a message in the service state the platform last named. */
    isComposerOpen: boolean;

    /** Whether online status is on, as the latest token exchange said, which splits the sidebar's foot to set it. */
    isStatusShown: boolean;

    /**
     * Whether the church's missed chat emails go out, as the latest token exchange said; Chat
     * settings greys her own switch while they do not.
     */
    isChurchEmailOn: boolean;

    /** The platform's limits as the latest token exchange answered them, which the screens draw. */
    limits: ChatSettings["limits"];

    /** Whether the church's prompt timing would offer push now. */
    isPushOffered: boolean;

    /** This browser's push as Chat settings draws it. */
    push: PushState;

    /** Her sign-out of every desktop app. */
    appSignOut: AppSignOut;
    isPersonalJoined?: boolean;

    /** A late press belongs only to the church and person the alert was drawn for. */
    alertOwner?: string;

    /**
     * Which of the panes that draw the open conversation and the open thread are out of view, as
     * when a phone shows its list in front; written by the frame, which alone knows its panes.
     * The push worker, the feed's seen report and the sidebar's open row all read it.
     */
    hiddenPanes: { conversation: boolean; thread: boolean };

    /**
     * Browse's preview: the room it reads, whether that room's newest page is on its way, and why
     * the last read failed, which its feed's place says with Try again; none while nothing is previewed.
     */
    preview: { channelId: string | null; isLoading: boolean; error: ChatError | null };
};

/**
 * What a reload loses: files, quotes, edits and notes, which are kept for the page only, or
 * everything unsent where this device keeps no drafts or has no room for one.
 */
export type ReloadLoss = "extras" | "all";

/** The shell a block holds. */
export type ChatShell = {
    /** Rock has answered for a different sign-in. */
    personChanged: () => void;

    state: ShellState;

    /** The one decider of whether chat reaches its server, whose Try again the page offers. */
    connection: Pick<Connection, "retry">;

    /** What the first load shows: the skeleton, then one reveal of every region. */
    reveal: PageReveal;
    channels: ChannelStore;
    timelines: Timelines;

    /** What happened to each message's row while it was on screen, which is all its motion plays. */
    motion: MessageMotion;

    /** Tells the platform, a few codes a page load, what this client met and could not handle. */
    problems: ProblemReporter;
    sender: Sender;
    directMessages: DirectMessages;

    /** The threads list, the open thread and the live counts of thread roots. */
    threads: Threads;

    /** Editing, deleting, copying and quoting a message, and the actions the server lists on it. */
    messageActions: MessageActions;

    /** Reacting to messages: the toggle, the live events, the catalog, the recents and who reacted. */
    reactions: Reactions;

    /** The @ picker's search, the mentions inbox and the header's dot. */
    mentions: Mentions;
    scheduled: Scheduled;

    /** The person's own AI: what they allow it, and the message it prepared for them to send. */
    ai: ShellAi;

    /** Message search: its query, filters and pages, which outlive a room switch. */
    search: Search;

    /** Browse channels, each open room's facts, Join, and a previewed room's sidebar row. */
    rooms: Rooms;

    /** The person a card or the profile panel shows, with Rock's half, and a member's messaging rights. */
    profile: Profile;
    nameBadges: NameBadges;

    /** What kind of room a channel is, from its sidebar row or else its facts; null where neither is held. */
    roomKindOf: (channelId: string) => RoomKind | null;

    /** The members panel's roster and its search. */
    members: Members;

    /** The Pinned panel's list of the open conversation's pins, held while the panel is open. */
    pins: Pins;

    /** Each room's notify mode, star and hide, and the person's own switches. */
    prefs: Prefs;

    /** The people the person blocked: the set live events are read through, the list, block and unblock. */
    blocks: Blocks;

    /** Reporting a message or a person to the church's chat moderators: the dialog's choices and the call. */
    reports: Reports;

    /** Forwarding a message: the dialog's choices and one ordinary send per conversation chosen. */
    forwards: Forwards;
    terms: Terms;

    /**
     * Reply in direct message: opens the reader's direct message with a channel message's author,
     * started if there is none, with the message quoted in its box, its room named while public.
     * Reaching it can take a while, so nothing opens for a reader no longer here. Answers whether
     * it is opening.
     */
    replyInDm: (channelId: string, message: TimelineMessage, isHere: () => boolean) => Promise<boolean>;

    /**
     * Whether a reload would lose, or leave waiting, something the person has not sent, in any
     * conversation or thread, on screen or not: a draft, a file, the message their AI prepared once
     * it is in the box, or their changes to one that has ended, an edit, a conversation's name, or a send on its way or
     * failed. Words in a box on screen are counted by the box.
     */
    readonly hasUnsent: boolean;

    /** What a reload would lose for good, or null for nothing. */
    reloadLoses: () => ReloadLoss | null;

    /** What the person typed and has not sent, for each conversation and thread. */
    drafts: Drafts;

    /** The files picked for each place, uploaded as they are picked, and every message's links. */
    attachments: Attachments;

    /** GIF search, and whether the church has GIFs on. */
    gifs: Gifs;

    /** Who else is typing in the open conversation's places, and the person's own typing signals. */
    presence: Presence;

    /** The files waiting to go with the next send in a conversation, or in a thread when a root is named. */
    trayOf: (channelId: string, rootId?: number) => AttachmentTray;

    /** Whether the sidebar shows the New message button. */
    isNewMessageShown: boolean;

    /** Signs in and runs the page load. */
    start: () => Promise<void>;

    /**
     * A room asked for before chat has signed in, by a push's tap, becomes the room the page load
     * opens, as a link to it would be; once chat has signed in it changes nothing.
     */
    relink: (channelId: string) => void;

    /**
     * The room the page load opens first, known before sign-in: a link's, an early tap's, or the
     * one this browser opened last, so the frame can draw it at first paint. Null for none.
     */
    openingRoom: () => string | null;

    /**
     * Opens a channel the person chose, or waits for the open of it already under way, and answers
     * how it went: refused for a room this person may not read.
     */
    selectChannel: (channelId: string) => Promise<OpenOutcome>;

    /**
     * Reads the room on screen again after its first page failed, the feed's Try again; shares an
     * open of it still out, so a press during one reads it once.
     */
    reloadChannel: (channelId: string) => Promise<OpenOutcome>;

    /**
     * Reads the newest page of the room Browse previews beside the conversation on screen, which
     * stays the open one: no topic is joined, nothing is tracked or marked read. The read is held
     * in the state's preview, a failure there and in the toast. Another room lets the last one go,
     * so an answer still on its way lands nothing and says nothing; a room this visit already read
     * is held and not read again, while the same room asked again is. Null ends the visit and
     * drops every page it read.
     */
    readPreview: (channelId: string | null) => Promise<void>;

    /** A message of the open channel was on screen, in its live timeline or a window far back. */
    seen: (messageId: number) => void;

    /** The conversation on screen was brought to a message: what it was brought over is not read by it. */
    jumped: () => void;

    /** The person asked to mark the open channel read up to a message: saved at once. */
    markRead: (messageId: number) => void;

    /** Mark all as read: the Unread heading's button and Shift+Esc, its confirm and its call. */
    markAll: MarkAll;

    /**
     * Whether the open visit of a room holds a read position the person moved back with Mark
     * unread, which keeps its sidebar row bold while it is open; reactive.
     */
    isReadHeld: (channelId: string | null) => boolean;

    /**
     * The person came back to the open room after being elsewhere in chat with it still open
     * under them, as a phone's list lies over it: a new look at the room, which ends a Mark
     * unread's hold, so what they read from then is saved. Any other room is not a come-back.
     */
    cameBack: (channelId: string) => void;

    /** The first message of the page load reached the screen. */
    firstMessageShown: () => void;

    /** Sends a message to the open channel, or a draft's first message. */
    send: (body: string) => Promise<void>;

    /**
     * Sends a reply to a root: in the open thread's conversation when the root is the open
     * thread's, else in the open conversation. Also shown in the conversation when asked.
     */
    sendReply: (rootId: number, body: string, isShownInChannel: boolean) => Promise<void>;

    /** The person turned on notifications for this browser. */
    turnOnPush: () => Promise<void>;

    /** Attached while the chat page owns desktop notifications. */
    listenForAlerts?: import("./shellPush.partial").ShellPush["listen"];

    /** The person turned off notifications for this browser. */
    turnOffPush: () => Promise<void>;

    /**
     * Signs the person out of every desktop app and browser, the app around this page too, so
     * chat leaves as it does for any sign-in that ended. One Rock did not confirm changes nothing
     * and is held in the state, so it is said wherever the person has gone meanwhile.
     */
    signOutApps: () => Promise<void>;

    /** Lets go of a sign-out that was refused. */
    dismissAppSignOut: () => void;

    /** The person's own words from rooms lost to them: what became of them, and the words to copy or let go. */
    wordsBack: {
        readonly sentence: string | null;

        /** Whether there are words to copy, which files alone have none of. */
        readonly hasText: boolean;

        /** Copies all of them, and lets them go once the clipboard holds them. */
        copy: () => Promise<void>;
        drop: () => void;
    };

    /** What the list of conversations says of the person's messages that were not sent. */
    unsent: {
        /** Whether a row's conversation holds one. */
        isIn: (channelId: string) => boolean;

        /** The rows the list draws: the conversations listed, and first a stand-in for each one that holds such a message and is not among them. */
        readonly listed: SidebarRow[];

        /** Whom a stand-in's message is for where they have no conversation, so it opens New message; null for any other row. */
        peopleOf: (channelId: string) => PersonRow[] | null;
    };

    /** A pointer or key press anywhere in the page, the first of which lets it play sounds. */
    notePress: () => void;

    /**
     * The push worker hands this page a push's sound to play at the person's volume: true once it
     * plays, false where it cannot, so the banner keeps its own sound.
     */
    playPushSound: (sound: unknown) => boolean;

    /** Play on a sound's volume row in Chat settings: that chime at that volume. */
    previewSound: (sound: PushSound, volume: number) => void;

    /** Whether a channel is the one on screen while the page is visible, for the push worker. */
    isChannelOnScreen: (channelId: string) => boolean;

    /** Whether a thread is the one open in the drawer while the page is visible, for the push worker. */
    isThreadOnScreen: (rootId: number) => boolean;

    /** The app icon's count: each unread conversation between people, and each channel's mentions by name, rooms at Off left out. */
    appBadge: () => number;

    /**
     * Fetches older messages of the open channel, or of the room named, as Browse's preview names
     * its own; a failure is reported, and fails for the caller too.
     */
    loadOlder: (channelId?: string) => Promise<void>;

    /** Fetches newer messages of the open channel's window far back; a failure is reported, and fails for the caller too. */
    loadNewer: () => Promise<void>;

    /** Dismisses the failure the person closed. */
    dismissError: (error: ChatError) => void;

    /** Saves the read position and leaves every topic. */
    stop: () => Promise<void>;
};

/**
 * Creates the shell.
 *
 * @param options Everything the shell reaches outside itself.
 *
 * @returns The shell.
 */
export function createChatShell(options: ShellOptions): ChatShell {
    const tenantId = options.session.tenantId ?? "";
    const personAliasGuid = options.session.personAliasGuid ?? "";
    const storageKey = rememberedChannelKey(tenantId, personAliasGuid);

    // Without the sign-in mark a sign-out cannot be told, so the device keeps nothing of the foot.
    const footStorage = options.signInMark ? options.storage : null;

    const login = options.signInMark?.();
    if (options.signInMark) {
        forgetRememberedRooms(options.storage, rememberedChannelKey(tenantId, login?.owner ?? ""), !login);
    }

    const state = reactive<ShellState>({
        phase: "starting",
        startWait: null,
        isOpening: true,
        gate: options.session.gate ?? null,
        connection: { cause: "ok", isFirstLoad: false, isTrying: false },
        errors: [],
        activeChannelId: null,
        lostRooms: [],
        conversationChoice: null,
        banner: null,
        service: { state: "normal", banner: null },
        isUpdateRequired: false,
        isComposerOpen: true,
        // the foot as the person's last load left it
        isStatusShown: readRememberedStatusShown(footStorage, storageKey),
        isChurchEmailOn: false,
        // the platform's, from the first exchange; nothing is drawn from them before it answers
        limits: readSettings(undefined).limits,
        isPushOffered: false,
        // known once push starts after the first channel is on screen
        push: "unavailable",
        appSignOut: "none",
        isPersonalJoined: false,
        alertOwner: options.push?.desktopDevice && tenantId && personAliasGuid ? `${tenantId.toLowerCase()}:${personAliasGuid.toLowerCase()}` : undefined,
        hiddenPanes: { conversation: false, thread: false },
        preview: { channelId: null, isLoading: false, error: null }
    }) as ShellState;
    const projectUrl = (options.session.projectUrl ?? "").replace(/\/+$/, "");
    const publishableKey = options.session.publishableKey ?? "";

    let client: PlatformClientLike | null = null;
    let hub: RealtimeHub | null = null;
    // the person's other tabs in this browser, told of each read; open from the start to the stop
    let tabReads: TabReads | null = null;
    let detachPage: (() => void) | null = null;
    let detachThreads: (() => void) | null = null;
    let detachProblems: (() => void) | null = null;
    let detachTitle: (() => void) | null = null;
    let detachMarkAll: (() => void) | null = null;
    let isFirstMessageMarked = false;

    /** A signal on the person's own topic, from the live connection or another of her tabs. */
    function onPersonalEvent(event: string, payload: unknown): void {
        if (event === "push.alert") {
            shellPush.alert(payload);
            return;
        }
        live.handlers.onPersonalEvent(event, payload);
    }

    /** Tells the person about a failure, once per sentence until it is dismissed. */
    function report(error: ChatError): void {
        // a code this release was not built to know, or a request the platform could not read
        if (isReportedRefusal(error)) {
            problems.report("refusal", error.code);
        }
        // While the whole chat's state shows, it is what explains a failure the connection caused,
        // and a toast beside it would outlive it.
        if (state.connection.cause !== "ok" && isConnectionCause(error)) {
            return;
        }

        const key = errorKey(error);
        const told = state.errors.findIndex(e => errorKey(e) === key);
        // said again in the same words, it speaks of the newest: "this channel" is the one lost last
        state.errors.splice(told < 0 ? state.errors.length : told, 1, error);
    }

    const signIn = createShellSession({
        state,
        options,
        projectUrl,
        publishableKey,
        personAliasGuid,
        report,
        showSettings,
        setAuth: async () => {
            await client?.realtime.setAuth();
        },
        end: () => void end(),
        leave,
        // made below; each reaches it only once the start runs
        connection: {
            starting: () => connection.starting(),
            startFailed: () => connection.startFailed(),
            started: () => connection.started(),
            note: error => connection.note(error),
            wentOffline: () => connection.wentOffline(),
            cameOnline: () => connection.cameOnline(),
            stop: () => connection.stop()
        },
        // made below, and called only once the page's listeners are on, after the start
        pageBack: () => {
            const current = options.signInMark?.();
            if (current?.owner !== login?.owner || current?.kept !== login?.kept) {
                leave();
                return;
            }
            live.mendIfDue();
        },
        // presence is made below, and these run only once the session asks
        status: {
            exchangeBody: reason => presence.status.exchangeBody(reason),
            exchanged: (asked, outcome) => presence.status.exchanged(asked, outcome),
            clockFrom: issuedAtSeconds => presence.status.clockFrom(issuedAtSeconds),
            settled: (reason, ok) => {
                presence.status.settled(reason, ok);
                // the beat rides the exchange, so an ok one whose service takes writes is the platform
                // taking her writes again; under maintenance it answers while every write is refused
                if (ok && isComposerOpen(session.settings().service.state)) {
                    prefs.statusWake();
                }
            }
        }
    });
    const session = signIn.session;

    /** Puts the session's latest settings on the page: the banner and whether the composer is open. */
    function showSettings(): void {
        const settings = session.settings();
        state.banner = serviceBanner(settings);
        state.service = { ...settings.service };
        state.isUpdateRequired = settings.client.update_required;
        state.isComposerOpen = isComposerOpen(settings.service.state);
        state.isStatusShown = settings.flags.online;
        writeRememberedStatusShown(footStorage, storageKey, settings.flags.online);
        state.isChurchEmailOn = settings.flags.missed_email;
        state.limits = settings.limits;
    }

    /** Set once the shell is stopped or its session has ended; the page load goes no further. */
    let isStopped = false;

    /**
     * Asks again whether the person may still read what they have open. Realtime keeps a join's
     * answer until the socket is handed a new token, so a new token is fetched and handed over;
     * Realtime then closes whatever the person has lost. Refreshes already running are shared.
     * Answers whether the new token came.
     */
    function recheck(): Promise<boolean> {
        return session.refresh("recheck");
    }

    /**
     * Leaves every topic once the session holds no token, because Rock refused a refresh or the
     * token ran out, and shows why. Realtime would close the topics at the token's expiry anyway.
     */
    async function end(): Promise<void> {
        isStopped = true;
        shellPush.stop();
        reveal.stop();
        live.stop();
        timelines.stop();
        motion.stop();
        problems.stop();
        threads.stop();
        messageActions.stop();
        pins.stop();
        reactions.stop();
        mentions.stop();
        scheduled.stop();
        search.stop();
        rooms.stop();
        nameBadges.stop();
        profile.stop();
        members.stop();
        prefs.stop();
        blocks.stop();
        reports.stop();
        forwards.stop();
        terms.stop();
        presence.stop();
        connection.stop();
        session.stop();
        // Chat has ended for this tab as a sign-out ends it: her other tabs' reads are no longer
        // heard, and the tab takes Rock's own title back now, not when it is next seen.
        tabReads?.close();
        detachTitle?.();
        title.drawTitle();
        state.gate = session.state.gate;
        state.phase = session.state.gate === "ok" ? "failed" : "refused";
        await hub?.stop();
    }

    // The one call path every module is handed. The sender is made below, and a page's keyed
    // messages reach it only a turn after the page lands.
    const { platform, call, callFunction, thrown } = createShellCall({
        fetch: options.fetch,
        projectUrl,
        publishableKey,
        session,
        showSettings,
        landed: message => sender.landed(message),
        paged: messages => nameBadges.carried(messages),
        isStopped: () => isStopped,
        observe: (result, kind) => observeCall(result, kind)
    });

    const terms = createTerms(call);

    /**
     * Every call's answer, from every call path, reaches the connection owner: a failure that may
     * be the connection starts its check, and a database read answered while the state shows ends it.
     */
    function observeCall(result: CallResult, kind: CallKind): void {
        if (result.ok) {
            if (kind === "database") {
                connection.answered();
            }
            return;
        }
        if (result.error.code === termsNeededCode) {
            terms.refused();
        }
        connection.note(result.error);
    }

    // Its own call goes straight through the call path, never through report, so a refused report
    // never reports itself.
    const problems = createProblemReport({
        call: (name, args, callOptions) => call(name, args, callOptions),
        reportCap: () => session.settings().limits.problem_reports_per_load,
        tallyCap: () => session.settings().limits.tally_reports_per_load
    });

    // The stores record each live change as they apply it, and the rows and views read it.
    const motion = createMessageMotion();

    // What the conversation's timeline and the open thread both tell and ask, the same for each.
    // Whichever copy of the person's send lands first, from a page, live or its answer, settles it,
    // and a typing signal that waited for it to land goes then; what a page says of typing goes to
    // presence, made below and reached only once running.
    const heldTogether: Pick<TimelineDependencies, "onLanded" | "typing"> & Pick<ThreadsDependencies, "onLanded" | "typing"> = {
        onLanded: message => {
            sender.landed(message);
            presence.caughtUp();
        },
        typing: {
            heldThrough: (channelId, rootId, alias, id) => presence.heldThrough(channelId, rootId, alias, id),
            stated: (channelId, rootId, typists, askedAt) => presence.stated(channelId, rootId, typists, askedAt)
        }
    };

    const timelines = createTimelines({
        onNewest: channelId => live.noteTimeline(channelId),
        onReadLost: channelId => live.readLost(channelId),
        fetchPage: async (channelId, page): Promise<HistoryPage> => {
            const result = await call("chat_get_history", {
                p_channel_id: channelId,
                p_limit: page.limit,
                p_before_id: page.beforeId ?? null,
                p_after_id: page.afterId ?? null
            });
            if (!result.ok) {
                throw thrown(result);
            }
            return result.data as HistoryPage;
        },
        limits: () => session.settings().limits,
        catchUp: () => ({ page: session.settings().limits.catch_up_page, max: session.settings().limits.catch_up_max }),
        retryDelay: () => ({ baseMs: session.settings().limits.reconnect_base_ms, capMs: session.settings().limits.reconnect_cap_ms }),
        // made below, and read only once a page has failed
        isConnectionDown: () => state.connection.cause !== "ok",
        revRules: () => ({
            reorderMs: session.settings().limits.gap_reorder_ms,
            repairWaitMs: session.settings().limits.gap_repair_wait_ms,
            staleMs: session.settings().limits.stale_reload_ms
        }),
        // counted, and sent as the page is hidden or left with how many since the last send
        onGap: () => problems.tally("live", "gap"),
        // the open thread may miss what the room missed; made below
        onCaughtUp: (...args) => void threads.repair(...args),
        ...heldTogether,
        // A reaction moves the conversation's copy of its message when the timeline lets it
        // through, held like any other change until the channel's first page is in; the open
        // thread's copies are moved as the event arrives.
        applyReaction: (channelId, event, payload, isLive) => reactions.applyEvent(channelId, event, payload, isLive),
        // every holder writes through the blocks' mask, made below and called only once running
        mask: message => blocks.mask(message),
        motion
    });

    // The sidebar's reads are the live part's, made below and reached only once running.
    const channels = createChannelStore({
        reloadSidebar: () => live.reloadSidebar(),
        // A first visit's page load waits on the sidebar to choose its conversation, so a retry
        // with nothing open runs the page load again; with a conversation open, only the list is owed.
        retryFirstLoad: () => state.activeChannelId === null ? void opener.runPageLoad() : void live.loadSidebar().catch(() => undefined),
        // A room opened from outside the list is known by its facts, asked only once a room has none.
        factsKindOf: channelId => rooms.factsOf(channelId)?.room_kind ?? null,
        // a room marked unread while not open here takes the platform's line on the page it holds
        markHeldTimeline: (...args) => void timelines.markUnread(...args),
        isWithdrawn: id => timelines.revisions.withdrawnSince(id, 0),
        // a big room's ring names its writers, by which the row bolds as a small room's signal does
        personAliasGuid,
        isBlocked: alias => blocks.isBlocked(alias)
    });

    // The count of what waits, and the tab's title drawn from it while the page is hidden.
    const title = createShellTitle({ state, channels, document: options.pageTargets.document, isStopped: () => isStopped });

    /** A save of the read position, applied to the row and the unread mentions. */
    function applySave(channelId: string, result: MarkReadResult, sentAt: number | undefined): void {
        applySaves([{ channelId, result }], sentAt);
    }

    /**
     * Many saves at once, as Mark all as read settles the rooms it moved: the rows take them in one
     * list, so the sidebar is worked out once, and each saved cursor reads the mentions under it.
     */
    function applySaves(saves: ReadSave[], sentAt: number | undefined): void {
        channels.applyMarkReads(saves, sentAt);
        for (const save of saves) {
            // a mention at or below the saved cursor has been read where it lives
            if (save.result.read_cursor !== null) {
                mentions.channelRead(save.channelId, save.result.read_cursor);
            }
        }
    }

    const keepaliveSave = createKeepaliveSave({ fetch: options.fetch, projectUrl, publishableKey, currentToken: session.currentToken, markNo: channelId => marks.numberOf(channelId), observe: (result, kind) => observeCall(result, kind) });
    // When each save set out, by its answer, so the row can tell a message that reached it since
    // from one the save already ran past
    const savesSentAt = new WeakMap<MarkReadResult, number>();
    const tracker: ReadTracker = createReadTracker({
        save: async (channelId, messageId) => {
            // A room the person is only previewing has no read position of theirs to keep, until
            // they join it; a pinned room they have not joined is theirs to read, so it keeps one.
            if (channels.previewChannelId === channelId && !channels.rows.some(row => row.channel_id === channelId && row.is_member)) {
                return null;
            }

            const sentAt = channels.saveSent();
            const result = await keepaliveSave(channelId, messageId);
            if (result) {
                savesSentAt.set(result, sentAt);
            }
            return result;
        },
        onSaved: (channelId, result) => {
            const sentAt = savesSentAt.get(result);
            const isMarkNews = result.is_marked_unread === true && (result.mark_no ?? 0) > marks.numberOf(channelId);
            if (!marks.take(channelId, result)) {
                return;
            }
            // noted first, so a sidebar the answer asks for is not then told the answer again
            live.noteSave(channelId, result, sentAt);
            applySave(channelId, result, sentAt);
            // a save says that the room was marked meanwhile, not how many mentions wait there again
            if (isMarkNews) {
                live.reloadSidebar();
            }
        },
        storedOf: result => result.read_cursor,
        // The newest message on the person's screen, told once a turn: the one word that a message
        // was read here. The other tabs take it, and so does this tab's sidebar, by the same route
        // as another tab's read, so the row, the Mentions inbox and a sidebar read in flight move
        // only from what was seen, never from what merely arrived.
        tell: (channelId, messageId) => {
            tabReads?.tell(channelId, messageId, marks.numberOf(channelId));
            tellRead(channelId, messageId, marks.numberOf(channelId));
        }
    });

    /** A read of the person's in one of their tabs, this one too, that the platform has not been sent yet. */
    function tellRead(channelId: string, readCursor: number, markNo: number): void {
        // the signal's own key names
        /* eslint-disable-next-line @typescript-eslint/naming-convention */
        onPersonalEvent("channel.read", { channel_id: channelId, read_cursor: readCursor, mark_no: markNo });
    }

    // The rooms the person marked unread, by number: the one gate for every word of how a room stands.
    const marks = createUnreadMarks({
        tracker,
        activeChannelId: () => state.activeChannelId,
        draw: (channelId, mark) => {
            const cursor = mark.read_cursor ?? 0;
            // The person's own press counts nothing until its answer, and only the platform's fuller
            // word names the first unread and how many; by the others it is what the page holds.
            const isPress = mark.last_message_id === null;
            return timelines.markUnread(channelId, mark.first_unread_id ?? cursor + 1, cursor,
                isPress ? undefined : mark.unread_count ?? newsPast(timelines.state(channelId).messages, cursor, personAliasGuid).length,
                mark.last_message_id);
        }
    });

    // Every row shown unread read at once, the answered rows settled as saves' answers are and a
    // refusal reading the sidebar again; the open room's Mark unread ends with it, as Mark as read
    // ends it.
    const markAll = createMarkAll({
        channels,
        view: () => ({
            activeChannelId: state.activeChannelId,
            isActiveHidden: state.hiddenPanes.conversation,
            isActiveHeld: state.activeChannelId !== null && tracker.isHeld(state.activeChannelId)
        }),
        isConnectionDown: () => state.connection.cause !== "ok",
        max: () => session.settings().limits.mark_all_max,
        call,
        saved: (saves, sentAt) => {
            const fresh = saves.filter(save => marks.take(save.channelId, save.result));
            for (const save of fresh) {
                live.noteSave(save.channelId, save.result, sentAt);
            }
            applySaves(fresh, sentAt);
        },
        reload: () => live.reloadSidebar(),
        letGo: () => marks.letGo(),
        notify: notice => options.notify?.(notice)
    });

    // a reply shown only in its thread lands nowhere else, so the open thread settles its send
    const threads = createThreads({
        call,
        timelines,
        personAliasGuid,
        notify: options.notify,
        pointsEnabled: () => channels.pointsEnabled,
        limits: () => session.settings().limits,
        catchUp: () => ({ page: session.settings().limits.catch_up_page, max: session.settings().limits.catch_up_max }),
        ...heldTogether,
        mask: message => blocks.mask(message),
        isBlocked: personAliasGuid => blocks.isBlocked(personAliasGuid),
        motion
    });

    /** What kind of room a channel is, for every place a refusal is worded; the channel store's one answer. */
    const roomKindOf = channels.roomKindOf;

    // The Pinned panel's list unpins through the message's actions, made just below, so a row's
    // Unpin marks every copy and toasts as the menu's does; the actions tell the list each answer.
    const pins = createPins({
        revisions: timelines.revisions,
        call,
        mask: message => blocks.mask(message),
        isBlocked: personAliasGuid => blocks.isBlocked(personAliasGuid),
        setPinned: (channelId, message, isPinned) => messageActions.setPinned(channelId, message, isPinned)
    });

    function refusePosting(channelId: string, error: ChatError): void {
        channels.applyPosting(channelId, {
            can_post: false,
            can_post_code: error.code,
            can_post_reason: messageForError(error)
        });
    }

    /** An answer can outlive its login. A stale page must not redisplay words even in memory. */
    function isLoginOver(): boolean {
        const owner = options.signInMark?.()?.owner;
        return owner !== login?.owner || !!owner && owner !== personAliasGuid.toLowerCase();
    }

    /** Says of a message or an edit of a lost room that it was placed after all, each under its own code, so none takes another's place. */
    function tellPlaced(what: OwnWords, id: number | string, channelId: string, body: string, pieces?: DisplayPiece[] | null): void {
        if (state.lostRooms.includes(channelId) && !isLoginOver()) {
            options.notify?.({ code: `${what}-placed-${id}`, text: placedSentence(what, draftWords(body, pieces ?? [])), icon: "check" });
        }
    }

    function returnWords(place: string, body: string, notice: string | null, pieces?: DisplayPiece[]): boolean {
        if (isLoginOver()) {
            drafts.checkOwner();
            return false;
        }

        // The next draft may already be under way by the time the answer arrives.
        drafts.append(place, body);
        pieces?.filter(piece => piece.type === "mention").forEach(piece => drafts.addMention(place, piece));
        drafts.flush();
        if (notice !== null) {
            options.announce?.(notice, "assertive");
        }
        return true;
    }

    const messageActions = createMessageActions({
        onPostingClosed: (channelId, place, body, pieces, error) => {
            returnWords(place, body, messageForError(error), pieces);
            refusePosting(channelId, error);
        },
        isLoginOver,
        isRoomLost: channelId => state.lostRooms.includes(channelId),
        onEditSaved: edit => tellPlaced("edit", edit.messageId, edit.channelId, edit.text, edit.pieces),
        call,
        timelines,
        threads,
        pins,
        isSending: (channelId, rootId) => sender.pending(channelId).some(row => row.status === "sending"
            && (rootId === null ? isInConversation(row) : row.parentId === rootId)),
        personAliasGuid,
        roomKind: roomKindOf,
        notify: notice => options.notify?.(notice),
        // the clipboard is only there on a secure page; without it copy says it isn't available
        writeText: globalThis.navigator?.clipboard ? writeCopy : undefined,
        // a message's link is written on the page the person is on, the chat's own
        pageHref: globalThis.location ? () => globalThis.location.href : undefined,
        mask: message => blocks.mask(message),
        // Mark unread moves the visit's place back to just before the message: the line at once,
        // the visit holding the position, which bolds the row; undone together for a refusal.
        // The answer is a save's, laid on the row as one; the open room's strip takes its count.
        markUnread: (channelId, message) => {
            const settle = marks.press(channelId, message.id);
            const sentAt = channels.saveSent();
            return answer => {
                if (settle(answer) && answer) {
                    live.noteSave(channelId, answer, sentAt);
                    applySave(channelId, answer, sentAt);
                }
            };
        }
    });

    // The favorites come with the sidebar, after the reactions are made, so the list is filled in place.
    const favorites = reactive<ReactionFavorite[]>([]);

    const reactions = createReactions({
        call,
        timelines,
        threads,
        personAliasGuid,
        roomKind: roomKindOf,
        notify: notice => options.notify?.(notice),
        favorites,
        churchKey: tenantId,
        storage: options.storage,
        maskFaces: people => blocks.maskFaces(people),
        mask: message => blocks.mask(message),
        motion
    });

    const mentions = createMentions({
        revisions: timelines.revisions,
        call,
        tenantId,
        personAliasGuid,
        // A browser that blocks its storage refuses here, and the mentions only forget the visit.
        storage: () => {
            if (!options.storage) {
                throw new Error("The browser's storage is not available.");
            }

            return options.storage;
        },
        limits: () => session.settings().limits,
        readCursor: channelId => channels.rows.find(row => row.channel_id === channelId)?.read_cursor ?? null,
        landInConversation: async (channelId, messageId) => options.mentionViews?.landInConversation(channelId, messageId) ?? "stop",
        openThread: async (channelId, rootId, messageId) => options.mentionViews?.openThread(channelId, rootId, messageId),
        toast: notice => options.notify?.(notice),
        mask: message => blocks.mask(message),
        isBlocked: alias => blocks.isBlocked(alias)
    });

    const search = createSearch({
        revisions: timelines.revisions,
        call,
        mask: message => blocks.mask(message)
    });

    /**
     * One room's facts, read when it opens and again on its membership change. Each reader's
     * people are told to the status store as their answer lands, before anything holds them, so a
     * face never draws before its status and fades it in.
     */
    async function getChannel(channelId: string): Promise<ChannelFactsResult> {
        const result = await call("chat_get_channel", { p_channel_id: channelId });
        if (!result.ok) {
            return { ok: false, error: result.error };
        }
        const facts = result.data as ChannelFacts;
        presence.status.told(Array.isArray(facts?.people) ? facts.people : []);
        return { ok: true, facts };
    }

    /**
     * A page of Browse channels. The church's own campus limit goes with every page, as it goes
     * with the people search and the sidebar, so a room hidden there is hidden here too.
     */
    async function listDirectory(asked: DirectoryRequest): Promise<DirectoryPageResult> {
        const result = await call("chat_list_directory", {
            p_query: asked.query,
            p_campus_only: options.areSharedChannelsFilteredByCampus ?? false,
            p_campus_id: asked.campusId,
            p_whole_church: asked.wholeChurch,
            p_not_joined: asked.notJoined,
            p_after: asked.after,
            p_limit: asked.limit
        });
        if (!result.ok) {
            return { ok: false, error: result.error };
        }

        const page = (result.data ?? {}) as Partial<DirectoryPage>;
        return { ok: true, page: { channels: page.channels ?? [], total: page.total ?? 0 } };
    }

    /** One person for the profile card, as the room the card was opened from shows them, or as no room does. */
    async function getPerson(personAliasGuid: string, channelId: string | null): Promise<PersonProfileResult> {
        const result = await call("chat_get_person", { p_person_alias_guid: personAliasGuid, p_channel_id: channelId });
        if (!result.ok) {
            return { ok: false, error: result.error };
        }
        presence.status.told([result.data]);
        return { ok: true, person: result.data as PersonProfile };
    }

    /**
     * A membership door's answer as the person reads it. Rock answers a room the person may not
     * know of, one they were taken out of included, as one that does not exist, in a channel's
     * words since the answer says nothing of the room; a conversation is never called a channel.
     * A person the door could not find is named by the answer, and keeps the door's own words.
     */
    function inRoomWords<T extends { code?: string | null, message?: string | null, personAliasGuid?: string | null }>(channelId: string, answer: T): T {
        const kind = roomKindOf(channelId);
        return answer.code === "door.not_found" && !answer.personAliasGuid && (kind === "person" || kind === "group")
            ? { ...answer, message: "That conversation could not be found." }
            : answer;
    }

    /**
     * One of Rock's doors, its answers seen by the connection owner as every platform call's are:
     * a door that never answered may be the connection, so it starts the owner's check, and the
     * place keeps the failure as its own until the owner's state shows.
     */
    function observedDoor<A extends unknown[], R extends { code?: string | null }>(door: ((...args: A) => Promise<R>) | undefined): ((...args: A) => Promise<R>) | undefined {
        return door && (async (...args: A): Promise<R> => {
            const answer = await door(...args);
            if (answer.code === "door.unreachable") {
                connection.note({ code: answer.code, severity: "failed" });
            }
            return answer;
        });
    }

    const joinChannel = observedDoor(options.joinChannel);
    const leaveChannel = observedDoor(options.leaveChannel);
    const renameConversation = observedDoor(options.renameConversation);
    const addMembers = observedDoor(options.addMembers);
    const removeMember = observedDoor(options.removeMember);
    const savePersonSetting = observedDoor(options.savePersonSetting);
    const endDesktopSignIns = observedDoor(options.endDesktopSignIns);
    const startDirectMessage = observedDoor(options.startDirectMessage);

    const rooms = createRooms({
        getChannel,
        listDirectory,
        joinChannel,
        leaveChannel: leaveChannel && (async channelId => {
            sender.endGuest(channelId);
            return inRoomWords(channelId, await leaveChannel(channelId));
        }),
        renameConversation,
        getMemberRights: options.getMemberRights,
        // Open the neighbour in the background so a preview can stay in front.
        openChannel: channelId => void opener.ensureOpen(channelId),
        channels,
        reloadSidebar: () => live.reloadSidebar(),
        limits: () => session.settings().limits,
        activeChannelId: () => state.activeChannelId,
        isReadInDoubt: channelId => live.isReadInDoubt(channelId),
        isCampusLimited: options.areSharedChannelsFilteredByCampus ?? false,
        notify: notice => options.notify?.(notice),
        announce: (text, politeness) => options.announce?.(text, politeness)
    });
    const profile = createProfile({ getPerson, getProfileDetails: options.getProfileDetails, notify: notice => options.notify?.(notice) });
    const nameBadges = createNameBadges(tenantId, () => state.activeChannelId, () => channels.badges, call, profile.invalidateDetails);
    const members = createMembers({
        call,
        refreshFacts: rooms.roomChanged,
        doors: {
            getRights: options.getMemberRights,
            addMembers: addMembers && (async (channelId, people) => inRoomWords(channelId, await addMembers(channelId, people))),
            removeMember: removeMember && (async (channelId, person, replacement) => inRoomWords(channelId, await removeMember(channelId, person, replacement)))
        },
        notify: notice => options.notify?.(notice),
        titleOf: channelId => channels.rows.find(r => r.channel_id === channelId)?.title ?? "",
        isChatAdministrator: options.session.isChatAdministrator ?? false,
        campusOnly: options.areSharedChannelsFilteredByCampus ?? false,
        limits: () => session.settings().limits,
        told: people => presence.status.told(people)
    });

    // This browser's push and the page's chimes, the player made here for the page whatever push
    // does; push itself registers once the first channel is on screen.
    const shellPush = createShellPush({
        state,
        options,
        tenantId,
        personAliasGuid,
        settings: () => session.settings().push,
        backoff: session.backoff,
        call: (name, args) => platform.call(name, args),
        // made below, and read only as a chime plays
        notify: () => prefs.state.notify,
        report
    });

    const prefs = createPrefs({
        // a saved default reads the sidebar again, as resync does, so each row shows its new level
        reloadSidebar: () => live.reloadSidebar(),
        // her density for the first paint's loading rows, kept and forgotten with the foot's shape
        rememberedDensity: readRememberedDensity(footStorage, storageKey),
        rememberDensity: density => writeRememberedDensity(footStorage, storageKey, density),
        setPrefs: async (channelId, changes) => {
            const result = await call("chat_set_prefs", { p_channel_id: channelId, p_changes: changes });
            return result.ok ? { ok: true, data: result.data } : { ok: false, error: result.error };
        },
        savePersonSetting,
        setWelcomed: async () => (await call("chat_set_welcomed", {})).ok,
        channels,
        notify: notice => options.notify?.(notice),
        announce: (text, politeness) => options.announce?.(text, politeness),
        connection: () => state.connection,
        status: {
            tenantId,
            personAliasGuid,
            currentPerson: () => tokenPerson(session.currentToken()),
            // the status branch reads no client, and PostgREST needs it named
            saveStatus: (change, signal) => call("chat_set_status", { p_client: null, p_change: change }, { signal }),
            // a read only refusal of this tab's own choice, sent by another tab, closes what this tab's own call would
            applyRefusal: error => {
                session.applyServiceRefusal(error);
                showSettings();
            },
            locks: options.locks,
            channel: options.channel,
            targets: options.pageTargets.window,
            // her own face at the first paint, as the foot's shape is, kept and forgotten with it
            remembered: readRememberedStatus(footStorage, storageKey),
            remember: choice => writeRememberedStatus(footStorage, storageKey, choice)
        }
    });

    // A change to whom the person blocked is masked in place by every holder at once; what the
    // client cannot mask itself, and what an unblock gives back, is read again.
    const blocks = createBlocks({
        call,
        onChanged: (isInSidebarAnswer, removed, change) => live.onBlocksChanged(isInSidebarAnswer, removed, change),
        remask: (added, asOf) => live.remask(added, asOf),
        notify: notice => options.notify?.(notice)
    });

    // A report's Also block goes by the blocks' own path, so it masks and reads again as any block does.
    const reports = createReports({
        call,
        block: person => blocks.block(person),
        notify: notice => options.notify?.(notice),
        limits: () => session.settings().limits
    });

    const attachments = createAttachments({
        asksTerms: terms.asks,
        fetch: options.fetch,
        onDownloadFailed: () => options.notify?.({ code: "download", text: "Couldn't download this file. Try again.", tone: "failure", icon: "alert" }),
        onPhotoCopied: isCopied => options.notify?.(isCopied
            ? { code: "photo-copied", text: "Photo copied", icon: "copy" }
            : { code: "photo-copied", text: "Couldn't copy this photo. Try again.", tone: "failure", icon: "alert" }),
        isPostingLocked: channelId => channels.rowOf(channelId)?.can_post_code === "authz.leaders_only",
        onPostingClosed: refusePosting,
        whyClosed: channelId => rooms.isMember(channelId) && !state.lostRooms.includes(channelId)
            ? lockedReason(channels.rowOf(channelId) ?? rooms.factsOf(channelId))
            : "You left that conversation.",
        onRefused: why => options.notify?.({ code: "attach-refused", text: `${why} Your file wasn't attached.`, tone: "failure", icon: "alert" }),
        call,
        callFunction,
        projectUrl,
        publishableKey,
        currentToken: session.currentToken,
        newRequest: options.newUploadRequest,
        limits: () => session.settings().limits,
        document: options.pageTargets.document
    });

    const gifs = createGifs({
        callFunction,
        isEnabled: () => session.settings().flags.gifs
    });

    const drafts = createDrafts({
        storage: options.storage,
        tenantId,
        personAliasGuid,
        signInMark: options.signInMark ?? null,
        window: options.pageTargets.window,
        onKeptFor: (channelId, people) => attachments.keepFor(channelId, people),
        onUnsent: (place, sends) => sender.follow(place, sends)
    });

    /** A send's answer as the sender takes it, its post noted where the room's feed shows it. */
    function posted(result: CallResult, channelId: string, isInChannel: boolean): SendResult {
        if (!result.ok) {
            return { ok: false, error: result.error };
        }
        const sent = (result.data ?? {}) as Partial<SendAnswer>;
        const isDeleted = !!sent.deleted_at;
        if (isDeleted) {
            // Whoever holds the message, or reads it from a page taken before the delete, hears of
            // it here, where it may be told by nothing else.
            timelines.revisions.apply(channelId, "message.deleted", { id: sent.id, deleted_at: sent.deleted_at }, false);
        }
        else if (typeof sent.id === "number" && sent.created_at && isInChannel && roomKindOf(channelId) === "channel") {
            live.notePost(channelId, { id: sent.id, at: sent.created_at, isOwn: true });
        }
        return {
            ok: true,
            id: sent.id as number,
            createdAt: sent.created_at ?? new Date().toISOString(),
            isDeleted,
            notice: sent.notice ?? null,
            pieces: sent.pieces ?? null,
            blocks: sent.blocks ?? null,
            attachments: sent.attachments ?? null
        };
    }

    /** Whether the page knows the person is not in a room: its facts say so and no newer list says otherwise. Facts not read yet say nothing. */
    const isKnownGuest = (channelId: string): boolean => rooms.factsOf(channelId)?.is_member === false && !rooms.isMember(channelId);

    const sender = createSender({
        drafts,
        media: attachments,
        untilAgreed: terms.untilAgreed,
        send: async (channelId, body, key, reply, quotedMessageId, files, quoteKind, people) => {
            // the page whose row her message marks active, as her typing names it; none once stopped
            const client = presence.status.clientId();
            const result = await call("chat_send_message", {
                p_channel_id: channelId,
                // files or a GIF with blank text go as no text, which the platform stores as none
                p_body: body.trim() === "" ? null : body,
                p_client_key: key ?? null,
                ...(reply ? { p_parent_id: reply.parentId, p_shown_in_channel: reply.isShownInChannel } : {}),
                ...(typeof quotedMessageId === "number" ? { p_quoted_message_id: quotedMessageId } : {}),
                // only a quote that crosses rooms names its kind, so every other send is as before
                ...(quoteKind ? { p_quote_kind: quoteKind } : {}),
                // New message's send to a conversation it found, and those waiting behind it, name whom they are for
                ...(people ? { p_people: people.map(person => person.person_alias_guid) } : {}),
                ...mediaArgs(files),
                ...(client !== null ? { p_client: client } : {})
            });
            // the page still had them in: the list, and with it Join, is read again
            if (!result.ok && result.error.code === "authz.join_required" && rooms.isMember(channelId)) {
                live.reloadSidebar();
            }
            // stored with the message now, so never uploaded again
            if (result.ok && files?.length) {
                attachments.release(files);
            }
            return posted(result, channelId, !reply || reply.isShownInChannel);
        },
        reupload: (channelId, files) => attachments.reupload(channelId, files),
        timelines,
        mask: message => blocks.mask(message),
        threadCopy: (channelId, id) => {
            const thread = threads.state.thread;
            return thread?.channelId !== channelId ? undefined : thread.root?.id === id ? thread.root : thread.replies.find(reply => reply.id === id);
        },
        onReplyConfirmed: (channelId, message) => threads.upsertReply(channelId, message),
        join: joinChannel,
        isKnownGuest,
        waitBeforeResend: attempt => new Promise(resolve => setTimeout(resolve,
            computeBackoff(attempt, session.settings().limits.reconnect_base_ms, session.settings().limits.reconnect_cap_ms, Math.random))),
        // the quote and the chips of the place's box, read as the send's row goes up
        quoteTaken: (channelId, parentId) => messageActions.state.quotes[quoteKey(channelId, parentId)],
        // The newest message either place drawing the row holds: the conversation, and a reply's
        // thread while it is open. Anything held there is older, so it stays above the row.
        newestHeldAt: (channelId, parentId) => {
            const thread = threads.state.thread;
            const replies = parentId !== undefined && thread?.channelId === channelId && thread.rootId === parentId ? thread.replies : [];
            const messages = timelines.state(channelId).messages;
            const times = [messages[messages.length - 1], replies[replies.length - 1]]
                .map(message => message ? Date.parse(message.created_at) : NaN)
                .filter(time => !isNaN(time));
            return times.length > 0 ? Math.max(...times) : null;
        },
        mentionsTyped: (channelId, parentId) => drafts.of(quoteKey(channelId, parentId)).mentions,
        personAliasGuid,
        statusSaving: prefs.statusSaving,
        newLocalId,
        motion,
        roomKind: roomKindOf,
        onRoomRefused: refusePosting,
        onGifsOff: () => gifs.turnOff(),
        onStored: row => {
            if (row.quoteKind !== "forward") {
                tellPlaced("message", row.localId, row.channelId, row.body, row.mentions);
            }
        },
        onHandBack: (row, notice) => {
            if (row.errorCode === peopleChangedCode && row.people) {
                // Whichever tab takes the row off the device gives its words back. New message, or
                // the toast in its place, says why.
                if (drafts.holdsSend(row) && returnWords(peoplePlace(row.people), row.body, null, row.mentions)) {
                    directMessages.giveBack({ channelId: row.channelId, people: row.people, text: notice });
                }
                sender.discard(row.localId);
                return;
            }
            const place = quoteKey(row.channelId, row.parentId);
            if (!returnWords(place, row.body, notice, row.mentions)) {
                sender.discard(row.localId);
                return;
            }
            if (row.people) {
                drafts.keepFor(row);
            }
            if (row.errorCode === "authz.leaders_only" && row.attachments) {
                attachments.restore(place, row.attachments);
            }
            drafts.setAlsoSent(place, row.isShownInChannel === true);
            // a quote chosen since stays, as a GIF does
            if (row.quotedMessage && !messageActions.state.quotes[place]) {
                messageActions.startQuote(place, row.quotedMessage, row.quoteKind && row.quoted ? { kind: row.quoteKind, quoted: row.quoted, channelId: row.quoteChannelId } : undefined);
            }
            if (row.errorCode !== "authz.leaders_only") {
                attachments.trayFor(place, row.channelId).notice = notice;
            }
            sender.discard(row.localId);
        }
    });

    // Worked out from what the sender, the actions and the forward hold, so a room given back takes
    // its words back. A forward's note was for no room of its own, so it waits to be copied.
    // Nothing of them is drawn once chat has ended for the person.
    const unplaced = computed(() => {
        // A public channel the person is out of can still be read, but nothing leads them back to
        // it. While it is on screen, the message itself says there that it was not sent.
        const isLeftBehind = (row: PendingMessage): boolean => !row.isGuest && row.channelId !== state.activeChannelId && isKnownGuest(row.channelId);
        // the rows asked first, so an ordinary send reads nothing of the sign-in here
        const isShown = (state.lostRooms.length > 0 || forwards.state.notesBack.length > 0 || sender.failedRows(isLeftBehind).length > 0) && state.phase === "ready" && !isLoginOver();
        const lost = new Set(isShown ? state.lostRooms : []);
        const rows = isShown ? sender.failedRows(row => lost.has(row.channelId) || isLeftBehind(row)) : [];
        const edits = messageActions.editsIn(lost);
        const notes = isShown ? [...forwards.state.notesBack] : [];
        return { rows, edits, notes, back: wordsBack(rows, edits, notes) };
    });

    function dropWords({ rows, edits, notes } = unplaced.value): void {
        rows.forEach(row => sender.discard(row.localId));
        edits.forEach(edit => messageActions.cancelEdit(edit.messageId));
        forwards.state.notesBack = forwards.state.notesBack.filter(note => !notes.includes(note));
    }

    /**
     * Whether a send can be keyed, saying why not when it cannot. The sender makes no row without
     * a key, so no failed row in the feed would explain it; the composer keeps the text.
     */
    function isSendKeyed(): boolean {
        if (canMakeSendKey()) {
            return true;
        }
        report({ code: "send.no_key", severity: "failed", text: noKeySentence });
        return false;
    }

    /**
     * The box owns the words and quote until the sender puts up a row. Only the upload
     * tray has to be emptied in advance, so return its files if no row took them.
     */
    async function sendFromBox(channelId: string, body: string, reply?: ReplyTarget): Promise<void> {
        const place = quoteKey(channelId, reply?.parentId);
        const quote = messageActions.state.quotes[place];
        const crossing = messageActions.state.crossings[place];
        const files = attachments.take(place);
        let queued = false;
        try {
            await sender.send(channelId, body, undefined, reply, quote?.id, files ?? undefined, crossing, () => {
                queued = true;
                drafts.write(place, "");
                if (!reply) {
                    scheduled.edited(channelId);
                }
                drafts.setAlsoSent(place, false);
                messageActions.cancelQuote(place);
            });
        }
        finally {
            if (!queued && files) {
                attachments.restore(place, files);
            }
        }
        shellPush.noteSend();
    }

    /** The people search New message and Forward both offer, by the church's campus rule. */
    async function searchPeople(query: string): Promise<{ ok: true, people: PersonRow[] } | { ok: false, error: ChatError }> {
        const result = await call("chat_search_people", { p_query: query, p_limit: session.settings().limits.people_search_size, p_campus_only: options.areSharedChannelsFilteredByCampus ?? false });
        if (!result.ok) {
            return { ok: false, error: result.error };
        }
        const people = (result.data as Partial<PeopleSearchAnswer> | null)?.people ?? [];
        presence.status.told(people);
        return { ok: true, people };
    }

    const directMessages = createDirectMessages({
        drafts,
        search: searchPeople,
        findConversation: async personAliasGuids => {
            const result = await call("chat_find_dm", { p_person_alias_guids: personAliasGuids });
            return result.ok
                ? { ok: true, channelId: (result.data as Partial<FindDmAnswer> | null)?.channel_id ?? null }
                : { ok: false, error: result.error };
        },
        // New message shows the conversation found as a read-only look at its newest messages.
        recentMessages: async channelId => {
            const asked = timelines.revisions.sequence;
            const result = await call("chat_get_history", { p_channel_id: channelId, p_limit: foundHistoryLimit, p_before_id: null, p_after_id: null });
            if (!result.ok) {
                throw thrown(result);
            }
            const messages = (result.data as Partial<HistoryPage> | null)?.messages ?? [];
            return messages.map(message => timelines.revisions.read(channelId, message, revOf(result.data), asked)).sort((a, b) => a.id - b.id);
        },
        startConversation: async personAliasGuids => startDirectMessage
            ? startDirectMessage(personAliasGuids)
            : { code: "door.unavailable", channelGuid: null, isPending: false, message: "A conversation cannot be started here.", personAliasGuid: null },
        readConversation: async channelId => {
            try {
                await timelines.loadNewest(channelId);
                return timelines.state(channelId).isLoaded;
            }
            catch {
                // the wait that follows tries it again, and says why if nothing helps
                return false;
            }
        },
        openChannel: async (channelId, startedWith) => {
            if (startedWith) {
                rooms.conversationStarted(channelId, startedWith);
            }
            return (await opener.open(channelId, !!startedWith)) === "opened";
        },
        send: async (channelId, body, attempt) => {
            try {
                const isSent = await sender.send(channelId, body, attempt);
                shellPush.noteSend();
                return isSent;
            }
            catch (error) {
                // New message handles a rejected send itself.
                console.error("Chat error sending a direct message", error);
                throw error;
            }
        },
        hasQueued: sender.hasQueued,
        post: async (channelId, body, localId, people) => {
            const result = await sender.sendPrepared(channelId, body, localId, undefined, people);
            shellPush.noteSend();
            return result;
        },
        retryDelay: () => ({ baseMs: session.settings().limits.reconnect_base_ms, capMs: session.settings().limits.reconnect_cap_ms }),
        limits: () => session.settings().limits,
        report,
        holdText: (channelId, text) => drafts.append(quoteKey(channelId), text),
        mask: message => blocks.mask(message),
        revisions: timelines.revisions
    });

    // The platform lists a conversation once a message is written in it, and leaves out one the
    // person hid, so a message not sent there would show nowhere. A room lost to the person, or one
    // they are out of, gives its words back in a notice instead.
    const listed = computed((): SidebarRow[] => {
        if (sender.notSentIn.size === 0 && directMessages.notSent.length === 0) {
            return channels.listed;
        }

        const held = new Set(channels.listed.map(row => row.channel_id));
        const told = new Set([...state.lostRooms, ...unplaced.value.rows.map(row => row.channelId)]);
        const standIns = [...sender.notSentIn].filter(channelId => !held.has(channelId) && !told.has(channelId)).flatMap((channelId): SidebarRow[] => {
            const row = channels.rowOf(channelId);
            if (row?.hidden) {
                return [row];
            }
            const failed = sender.pending(channelId);
            const people = failed.find(one => one.people)?.people;
            // a room kept over a reload is asked about as the list lands, so its facts follow
            const facts = rooms.factsOf(channelId);
            const last = failed[failed.length - 1];
            const own = people ? startedRow(channelId, people) : facts && { ...factsRow(facts), ...(facts.name?.trim() ? { title: facts.name } : {}) };
            return own ? [standInOf(own, draftWords(last.body, last.mentions ?? []))] : [];
        });
        const unstarted = directMessages.notSent.map(({ place, people }) => {
            const { text, mentions } = drafts.of(place);
            return standInOf(startedRow(place, people), draftWords(text, mentions));
        });
        return standIns.length + unstarted.length > 0 ? [...standIns, ...unstarted, ...channels.listed] : channels.listed;
    });

    /** A row for a conversation the platform does not list, with the words that did not go where its last message would be. */
    function standInOf(row: SidebarRow, words: string): SidebarRow {
        return { ...row, is_stand_in: true, preview_line: words.trim() ? `You: ${words.replace(/\s+/g, " ").trim()}` : "" };
    }

    // From the shell's creation, which is the block's mount: the skeleton is drawn and the ceiling runs
    // from here. It draws the look of the room opened last, as nothing else is known yet.
    const reveal = createPageReveal({ kind: readRememberedKind(options.storage, storageKey), room: readRememberedChannel(options.storage, storageKey) });

    const presence = createPresence({
        callFunction,
        prefs,
        settings: session.settings,
        currentToken: session.currentToken,
        session,
        targets: options.pageTargets,
        isDesktop: !!options.push?.desktopDevice,
        // Straight through the call path, never the shell's call: a page closing has no time to
        // ask for a token, and a goodbye refused as expired only costs her the seconds it saves.
        leave: (clientId, idleSeconds) => void platform.call("chat_set_status", { p_client: clientId, p_change: { client: "leave", idle_seconds: idleSeconds } }, { keepalive: true }),
        state,
        rowOf: channelId => channels.rows.find(row => row.channel_id === channelId) ?? null,
        peopleOf: channelId => rooms.factsOf(channelId)?.people ?? [],
        // A signal names the newest message the person has seen in its place: a conversation's
        // newest held, or the row's where a live copy has not reached the timeline; a thread's
        // newest reply held, else its root.
        newestHeld: (channelId, rootId) => {
            if (rootId !== null) {
                const thread = threads.state.thread;
                const isOpen = thread?.channelId === channelId && thread.rootId === rootId;
                return (isOpen ? thread.replies[thread.replies.length - 1]?.id : undefined) ?? rootId;
            }
            const messages = timelines.state(channelId).messages;
            const newest = messages[messages.length - 1]?.id ?? null;
            const row = channels.rows.find(r => r.channel_id === channelId)?.last_message_id ?? null;
            return newest === null && row === null ? null : Math.max(newest ?? 0, row ?? 0);
        },
        // A late signal is judged by the typist's newest message held in its place, a conversation's
        // timeline or the open thread's replies, however it came: a page after a rejoin included.
        newestFrom: (channelId, rootId, alias) => {
            const thread = threads.state.thread;
            const isOpen = rootId !== null && thread?.channelId === channelId && thread.rootId === rootId;
            const messages = rootId === null ? timelines.state(channelId).messages : isOpen ? thread.replies : [];
            for (let index = messages.length - 1; index >= 0; index--) {
                if ((messages[index].person_alias_guid ?? "").toLowerCase() === alias) {
                    return messages[index].id;
                }
            }
            return null;
        },
        // what the client holds of a place is behind the person while a send of theirs is out, or
        // while the thread's first page, which may hold a reply of theirs, is on its way
        isBehind: (channelId, rootId) => {
            const thread = threads.state.thread;
            if (rootId !== null && thread?.channelId === channelId && thread.rootId === rootId && thread.isLoading) {
                return true;
            }
            return sender.pending(channelId).some(row => row.status === "sending" && (row.parentId ?? null) === rootId);
        },
        // the open conversation, or the thread open in its drawer
        isOnScreen: (channelId, rootId) => {
            const thread = threads.state.thread;
            return rootId === null ? state.activeChannelId === channelId : thread?.channelId === channelId && thread.rootId === rootId;
        },
        personAliasGuid,
        isBlocked: alias => blocks.isBlocked(alias),
        motion,
        report: code => problems.report("typing", code),
        isStopped: () => isStopped
    });

    const scheduled = createScheduled(call, drafts, terms.untilAgreed, sender.peopleFor);

    const live = createShellLive({
        onScheduledArrival: channel => {
            if (scheduled.state.rows.some(row => row.channel?.channel_id === channel && !row.not_posted_reason)) {
                void scheduled.refresh();
            }
        },
        state,
        modules: { reveal, channels, timelines, threads, messageActions, pins, reactions, mentions, search, rooms, roomKindOf, members, prefs, blocks, sender, directMessages, problems, presence, profile, nameBadges, terms },
        call,
        report,
        thrown,
        applySave,
        favorites,
        connection: {
            liveDown: () => connection.liveDown(),
            liveUp: () => connection.liveUp()
        },
        recheck,
        ensurePerson: options.ensurePerson,
        mendMs: () => session.settings().limits.list_mend_ms,
        backoff: session.backoff,
        personAliasGuid,
        closeActive: () => opener.closeActive(),
        listed: () => opener.listed(),
        // chat coming back reads the room on screen through the one open, sharing any still out
        reopen: channelId => void opener.ensureOpen(channelId),
        // the conversation's read, as told to the person's tabs
        readHere: () => {
            const read = tracker.readHere();
            return read ? { channelId: read.key, readCursor: read.messageId } : null;
        },
        marks,
        isCampusLimited: options.areSharedChannelsFilteredByCampus ?? false,
        mark: options.mark,
        // the hub is made at start, before the first sidebar read lands
        reconcileRoom: id => hub?.reconcileRoom(id),
        followBells: channelIds => hub?.setBells(channelIds),
        // one flag for the whole shell, read at each step, so nothing of a stopped shell lands
        isStopped: () => isStopped
    });

    // The one decider of whether chat reaches its server. Its check is the sidebar read, its tries
    // ride the session's wait, and its recovery reads everything on screen again.
    const connection = createConnection({
        // reached unless the read failed in a way the connection may have caused; a refusal of ours
        // is the list's own to tell
        check: () => live.loadSidebar().then(() => true, error => !isConnectionCause(classifyPlatformError(error))),
        probe: () => probeRock(options.fetch),
        isBrowserOffline: () => globalThis.navigator?.onLine === false,
        // the first load is the sidebar's, answered once its rows or a refusal of ours have come,
        // and a list Try again after that does not begin it again
        isAnswered: () => channels.hasLanded,
        isShown: () => options.pageTargets.document.visibilityState === "visible",
        session,
        onOutage: () => {
            // a call that failed just before the state showed was the same outage, which it explains
            state.errors = state.errors.filter(e => !isConnectionCause(e));
            // centred in the chat's place, so the first load's veil gives way to it
            if (connection.state.isFirstLoad) {
                reveal.gaveWay();
            }
        },
        onRecovered: () => {
            live.recovered();
            ai.settings.resync();
        },
        pollRoom: () => live.pollRoom(),
        pollSidebar: () => live.reloadSidebar(),
        random: Math.random
    });
    state.connection = connection.state;

    // Browse's preview read, which keeps its own record of the visit.
    const preview = createShellPreview({ state, timelines, report, isStopped: () => isStopped });

    const opener = createRoomOpener({
        state,
        modules: { reveal, channels, timelines, messageActions, rooms, directMessages },
        // a visit marked unread while its history was on its way has its line drawn over what lands
        tracker: {
            ...tracker,
            show: channelId => {
                tracker.show(channelId);
                marks.came(channelId);
            },
            open: (channelId, storedCursor) => {
                tracker.open(channelId, storedCursor);
                marks.landed(channelId);
            }
        },
        storage: options.storage,
        storageKey,
        linkedChannelId: options.linkedChannelId,
        mark: options.mark,
        // the hub is made at start, before any room opens
        join: channelId => hub?.openChannel(channelId),
        loadSidebar: live.loadSidebar,
        isStopped: () => isStopped
    });

    const forwards = createForwards({
        searchPeople,
        rooms: () => channels.listed,
        rowOf: channels.rowOf,
        reach: person => directMessages.reach(person),
        // An ordinary send, each at its own room's rate, its failed row waiting there with a Retry;
        // a later try names that row's key, so the same row is sent again, never a second.
        send: async (channelId, note, message, crossing, key) => {
            if (!isSendKeyed()) {
                return { ok: false, text: noKeySentence };
            }
            const result = await sender.sendForward(channelId, note, message.id, crossing, key);
            shellPush.noteSend();
            return result;
        },
        discard: key => sender.discard(key),
        notify: notice => options.notify?.(notice),
        mask: message => blocks.mask(message),
        revisions: timelines.revisions,
        noteLimit: () => session.settings().limits.body_max_length,
        isConnectionDown: () => state.connection.cause !== "ok"
    });

    const ai = createShellAi({
        page: options.pageTargets,
        session: options.session,
        call,
        modules: { directMessages, rooms, profile, sender },
        now: () => presence.status.now(),
        notify: notice => options.notify?.(notice),
        openRoom: channelId => opener.open(channelId),
        sending: (channelId, rootId) => {
            presence.sent(channelId, rootId);
            // the person may have gone on to another room while this one was opening
            if (rootId === null && channelId === state.activeChannelId) {
                marks.came(channelId);
            }
        },
        post: async ({ id, rootId }, channelId, body) => posted(
            await call(aiSendCall, aiSendArgs(id, channelId, body, rootId, presence.status.clientId())), channelId, rootId === null),
        sent: () => shellPush.noteSend(),
        announce: text => options.announce?.(text, "assertive"),
        untilAgreed: terms.untilAgreed
    });

    /**
     * The page is another person's from here, however that was learned: until the browser has loaded
     * it again nothing of the person before is drawn, and nothing more is taken from it. Messages
     * already sent and waiting their turn still go, as the person who wrote them.
     */
    function leave(): void {
        // Learned twice, as from two answers out at once, it is one reload.
        if (state.phase === "left") {
            return;
        }

        drafts.checkOwner();
        state.alertOwner = undefined;
        state.phase = "left";
        sender.close();
        void stopParts();
        (options.reloadPage ?? (() => globalThis.location?.reload()))();
    }

    /** Stops the whole of chat at once, what waits to be sent included. */
    function stop(): Promise<void> {
        sender.stop();
        return stopParts();
    }

    /** Stops every part but the sender; the last saves of what was read still go out. */
    async function stopParts(): Promise<void> {
        isStopped = true;
        reveal.stop();
        shellPush.stop();
        live.stop();
        timelines.stop();
        motion.stop();
        problems.stop();
        terms.stop();
        directMessages.stop();

        // The thread's save leaves before the threads stop, so it still goes out; nothing it
        // answers reaches the screen.
        const threadSaved = threads.closeThread();
        threads.stop();
        messageActions.stop();
        pins.stop();
        reactions.stop();
        mentions.stop();
        scheduled.stop();
        search.stop();
        rooms.stop();
        nameBadges.stop();
        profile.stop();
        members.stop();
        prefs.stop();
        blocks.stop();
        reports.stop();
        forwards.stop();
        ai.stop();
        presence.stop();
        drafts.stop();
        attachments.stop();

        // Stopped before the last save, so no refresh starts while it goes out; the token is
        // kept, and the save still carries it.
        connection.stop();
        session.stop();
        signIn.detach();
        await Promise.all([tracker.leave(), threadSaved]);
        tabReads?.close();
        detachPage?.();
        detachThreads?.();
        detachProblems?.();
        detachTitle?.();
        detachMarkAll?.();
        // the stop is marked, so Rock's own title comes back
        title.drawTitle();
        await hub?.stop();
    }

    return {
        state,
        personChanged: leave,
        get hasUnsent() {
            return sender.hasPending || drafts.hasWords || attachments.hasFiles
                || messageActions.hasEdit || rooms.hasTypedName || !!scheduled.queuedEdit.value || !!ai.message.state.opened && (!ai.message.state.ended || ai.message.isChanged);
        },
        reloadLoses: () => {
            const hasExtras = attachments.hasFiles || sender.hasFiles || messageActions.hasEdit || rooms.hasTypedName || !!scheduled.queuedEdit.value || ai.message.isChanged
                || Object.keys(messageActions.state.quotes).length > 0;
            if (!drafts.isKept) {
                return hasExtras || sender.hasPending || drafts.hasWords ? "all" : null;
            }
            return hasExtras ? "extras" : null;
        },
        ai,
        connection,
        reveal,
        channels,
        timelines,
        motion,
        problems,
        sender,
        directMessages,
        threads,
        messageActions,
        reactions,
        mentions,
        scheduled,
        search,
        rooms,
        profile,
        nameBadges,
        roomKindOf,
        members,
        pins,
        prefs,
        blocks,
        reports,
        forwards,
        terms,
        drafts,
        attachments,
        gifs,
        presence,
        trayOf: (channelId: string, rootId?: number): AttachmentTray => attachments.trayFor(quoteKey(channelId, rootId), channelId),
        isNewMessageShown: isNewMessageShown(options.session),

        start: async (): Promise<void> => {
            if (state.gate !== "ok") {
                state.phase = "refused";
                return;
            }

            // beside the sign-in, which takes far longer, so the page load never waits on it
            const isWorkerRunning = (options.probeWorker?.() ?? Promise.resolve(false)).catch(() => false);

            const isSignedIn = await signIn.start();

            // Stopped while signing in, or ended by then: nothing is joined, and nothing is shown.
            if (isStopped) {
                return;
            }

            if (!isSignedIn) {
                state.gate = session.state.gate;
                state.phase = session.state.gate === "ok" ? "failed" : "refused";
                return;
            }

            // The page load starts now, so the reveal's ceiling does too.
            reveal.signedIn();
            showSettings();
            const realtime = realtimeOptions(session.settings().limits, Math.random);
            const worker = await isWorkerRunning;
            if (isStopped) {
                return;
            }
            client = options.createPlatformClient(projectUrl, publishableKey, async () => session.currentToken() ?? "", { ...realtime, worker });

            hub = createRealtimeHub({
                client, tenantId, personAliasGuid, page: options.pageTargets, rejoinAfterMs: realtime.rejoinAfterMs, ...live.handlers, onPersonalEvent,
                onPersonalStatus: joined => {
                    state.isPersonalJoined = joined;
                }
            });
            // Another tab's read is taken as one saved on another device, the same signal by the
            // same route, so it is kept over a sidebar read in flight as that signal is.
            tabReads = createTabReads({
                channel: options.channel,
                tenantId,
                personAliasGuid,
                onRead: tellRead
            });

            // The token is on the socket before the first join, which the hub does first.
            await hub.start();
            if (isStopped) {
                return;
            }
            // a reason this release does not know still says chat is closed
            nameBadges.start(client, realtime.rejoinAfterMs, reason => session.endAt(reason === "ended" ? "chat_ended" : "chat_off"));
            const readTargets = { ...options.pageTargets, isDesktop: !!options.push?.desktopDevice };
            detachPage = tracker.attach(readTargets);
            detachThreads = threads.attach(readTargets);
            detachProblems = problems.attach(options.pageTargets);
            detachTitle = title.attachTitle();
            detachMarkAll = markAll.attach(options.pageTargets);
            state.phase = "ready";

            // A start that had to wait is counted once, with how long and how many tries it took
            // and the words it reached, so a church's slow starts are seen without a report a try.
            // In seconds, since the platform keeps a count up to a million and a start can wait
            // past the quarter hour that many milliseconds would hold.
            if (state.startWait !== null) {
                problems.report("start", `waited.${state.startWait}`, Math.round((Date.now() - signIn.waited.at) / 1000), `tries-${signIn.waited.tries + 1}`);
            }

            await opener.runPageLoad();

            // The emoji catalog, once the first conversation is drawn, so the picker never waits
            // on it: the quick tray draws a recent by the catalog's glyph, the full picker its
            // categories. Small, and fetched once for the page.
            if (!isStopped) {
                void reactions.loadCatalog();
                // Nothing on screen waits for it, and only someone allowed to use an AI is asked about.
                void ai.message.refresh();
            }

            // After the first channel is on screen, so push never delays it; a stop during the
            // page load leaves it unstarted.
            if (!isStopped) {
                await shellPush.start();
            }
        },

        relink: (channelId: string): void => opener.relink(channelId),
        openingRoom: (): string | null => opener.openingRoom(),

        selectChannel: (channelId: string): Promise<OpenOutcome> => {
            // choosing the room already open is coming back to it
            if (channelId === state.activeChannelId) {
                marks.came(channelId);
            }
            return opener.select(channelId);
        },

        reloadChannel: (channelId: string): Promise<OpenOutcome> => opener.ensureOpen(channelId),

        readPreview: preview.readPreview,

        // A row of a window far back counts only from where the window holds every message after:
        // its oldest, or the conversation's first once nothing older is left.
        seen: (messageId: number): void => {
            const window = state.activeChannelId ? timelines.windowOf(state.activeChannelId) : null;
            tracker.seen(messageId, window ? window.hasMore ? window.messages[0]?.id : 0 : undefined);
        },

        jumped: (): void => {
            const channelId = state.activeChannelId;
            if (channelId) {
                tracker.jumped(() => {
                    const window = timelines.windowOf(channelId);
                    const { messages, hasMore } = window ?? timelines.state(channelId);
                    return heldRows(messages, hasMore, channels.rowOf(channelId)?.read_cursor ?? null, personAliasGuid, !window);
                });
            }
        },

        markAll,

        // The same save as reading the message on screen, sent now rather than when the page
        // next loses focus, because the person asked for it; it ends a Mark unread's hold first.
        markRead: (messageId: number): void => {
            if (state.activeChannelId) {
                marks.came(state.activeChannelId);
            }
            tracker.readTo(messageId);
            void tracker.flush();
        },

        isReadHeld: (channelId: string | null): boolean => channelId !== null && tracker.isHeld(channelId),

        cameBack: (channelId: string): void => {
            if (channelId === state.activeChannelId) {
                marks.came(channelId);
            }
        },

        firstMessageShown: (): void => {
            if (!isFirstMessageMarked) {
                isFirstMessageMarked = true;
                options.mark("chat:first-message");
            }
        },

        send: async (body: string): Promise<void> => {
            // While New message has people chosen, the box is theirs, never the conversation's
            // left open underneath.
            if (directMessages.draft || directMessages.lookup.status !== "idle") {
                await directMessages.sendFirst(body);
            }
            else if (state.activeChannelId && isSendKeyed()) {
                // a send ends the person's typing turn here, so their next message's shows at once
                presence.sent(state.activeChannelId, null);
                // and a Mark unread's hold: sending means they have caught up, as the feed's line says
                marks.came(state.activeChannelId);
                await sendFromBox(state.activeChannelId, body);
            }
        },

        sendReply: async (rootId: number, body: string, isShownInChannel: boolean): Promise<void> => {
            // A thread opened from the All tab can belong to a conversation other than the open one.
            const thread = threads.state.thread;
            const channelId = thread?.rootId === rootId ? thread.channelId : state.activeChannelId;
            if (channelId && isSendKeyed()) {
                presence.sent(channelId, rootId);
                await sendFromBox(channelId, body, { parentId: rootId, isShownInChannel });
            }
        },

        replyInDm: async (channelId: string, message: TimelineMessage, isHere: () => boolean): Promise<boolean> => {
            const author: PersonRow = {
                person_alias_guid: message.person_alias_guid ?? "",
                nick_name: message.sender_nick_name ?? null,
                last_name: message.sender_last_name ?? null,
                avatar_url: message.sender_avatar_url ?? null
            } as PersonRow;
            const reached = await directMessages.reach(author);
            if (isStopped) {
                return false;
            }
            if (!reached.ok) {
                // its failure goes with it, so one the whole chat's connection state explains is left to the state
                options.notify?.({ code: "reply-in-dm-refused", text: reached.text, icon: "alert", tone: "failure", error: reached.error });
                return false;
            }
            if (!isHere()) {
                return false;
            }

            // The quote waits in the direct message's box before it opens, so the box opens with it.
            messageActions.startQuote(quoteKey(reached.channelId), message, crossingOf("reply", channels.rowOf(channelId), channelId, message));
            rooms.conversationStarted(reached.channelId, [author]);
            void opener.open(reached.channelId);
            return true;
        },

        listenForAlerts: shellPush.listen,
        turnOnPush: shellPush.turnOn,

        notePress: shellPush.notePress,

        playPushSound: shellPush.playPushSound,

        previewSound: shellPush.previewSound,

        turnOffPush: shellPush.turnOff,

        signOutApps: async (): Promise<void> => {
            if (state.appSignOut === "busy") {
                return;
            }
            state.appSignOut = "busy";
            // The app closes the page as soon as chat leaves, so what is being written is kept now,
            // while the sign-in is still hers, and again with whatever she wrote meanwhile.
            drafts.flush();
            const answer = await endDesktopSignIns?.();
            // A sign-in found ended meanwhile has already closed chat.
            if (isStopped) {
                state.appSignOut = "none";
                return;
            }
            if (answer?.code !== "ok") {
                state.appSignOut = "failed";
                return;
            }
            state.appSignOut = "none";
            drafts.flush();
            session.endAt("sign_in_required");
        },

        wordsBack: {
            get sentence() {
                return unplaced.value.back?.sentence ?? null;
            },
            get hasText() {
                return !!unplaced.value.back?.words;
            },
            copy: async (): Promise<void> => {
                const given = unplaced.value;
                if (messageActions.endIfLoginOver() || given.back && await messageActions.copyWords(given.back.words)) {
                    dropWords(given);
                }
            },
            drop: () => dropWords()
        },

        unsent: {
            isIn: channelId => sender.notSentIn.has(channelId) || directMessages.notSent.some(({ place }) => place === channelId),
            get listed() {
                return listed.value;
            },
            peopleOf: channelId => directMessages.notSent.find(({ place }) => place === channelId)?.people ?? null
        },

        dismissAppSignOut: (): void => {
            state.appSignOut = "none";
        },

        // Only while its pane is the one in view: a phone's list or thread can cover it.
        isChannelOnScreen: (channelId: string): boolean => {
            return channelId === state.activeChannelId
                && !state.hiddenPanes.conversation
                && options.pageTargets.document.visibilityState === "visible";
        },

        // A reply kept to its thread is seen only in the drawer, so only the open thread counts,
        // whatever conversation is behind it, and only while its pane is the one in view.
        isThreadOnScreen: (rootId: number): boolean => {
            return threads.state.thread?.rootId === rootId
                && !state.hiddenPanes.thread
                && options.pageTargets.document.visibilityState === "visible";
        },

        appBadge: title.waiting,

        // The toast says why; the caller learns it failed, so the feed offers it again rather than
        // asking again by itself.
        loadOlder: async (channelId?: string): Promise<void> => {
            const id = channelId ?? state.activeChannelId;
            if (id) {
                await timelines.loadOlder(id).catch(error => {
                    report(classifyPlatformError(error));
                    throw error;
                });
            }
        },

        loadNewer: async (): Promise<void> => {
            const id = state.activeChannelId;
            if (id) {
                await timelines.loadNewer(id).catch(error => {
                    report(classifyPlatformError(error));
                    throw error;
                });
            }
        },

        // Matched the way the toast keys it, so closing one of two failures under a code closes that one.
        dismissError: (error: ChatError): void => {
            const key = errorKey(error);
            const index = state.errors.findIndex(e => errorKey(e) === key);
            if (index >= 0) {
                state.errors.splice(index, 1);
            }
        },

        stop
    };
}
