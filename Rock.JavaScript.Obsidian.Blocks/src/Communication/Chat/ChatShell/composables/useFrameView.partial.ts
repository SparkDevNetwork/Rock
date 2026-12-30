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
// The block's frame, as one owner: what each column shows, how the block moves between them, and
// where focus goes as each move ends.
//
// The panel column holds one panel at a time (the threads list, the mentions inbox, the members
// panel, message search or a thread in its drawer), with the way back from a thread to the list it came from and
// focus handed back to what opened a panel. The main column's full views (Browse channels, New
// message) take the conversation's place. On a phone one of the three panes is in front, worked
// out in one place from everything that can take a column.
//
// Focus has one owner, useFrameFocus, made here. A move asks where focus should go; once the frame
// has drawn the change, and every part fading out is out of reach, one settle puts it there, else
// leaves it where it is while that is still drawn, else gives it to the start of the column that
// last held it.
//
// The landings on one message that may not be drawn yet are their own, in made here
// since they open and close the drawer the frame owns.
//
// What each kind of panel is, the lists the column opens on the shell and the panels' wiring to the
// shell are their own, in usePanelsView: a new kind of panel is named and wired there, and the
// frame decides when it shows.

import { computed, ComputedRef, nextTick, onBeforeUnmount, ref, Ref, shallowRef, ShallowRef, StyleValue, watch, watchEffect } from "vue";
import { ToastNotice } from "../components/errorToast.partial.obs";
import { linkedPlaceOf } from "../messageLink.partial";
import { ChatShell } from "../shell.partial";
import { FocusStop, PersonRow } from "../types.partial";
import { tokenDuration, tokenLength } from "../ui/brand.partial";
import { EscapeLayer, openSurfaces, pullEscapeLayer, pushEscapeLayer } from "../ui/focusTrap.partial";
import { memberFaces } from "../ui/face.partial";
import { isMotionReduced } from "../ui/viewport.partial";
import { firstDrawn, FocusTarget, FocusStopOptions, useFrameFocus } from "./useFrameFocus.partial";
import { Landings, messageMissingNotice, ReplyLanding, useLandings } from "./useLandings.partial";
import { quoteKey } from "./useMessageActions.partial";
import { ActivityTab, ColumnList, isConversationList, isListPanel, ListPanelKind, MembersPanelViews, membersPanelViews, PanelKind, panelLists, PersonOrigin, PinsPanelWiring, pinsPanelWiring, SearchPanelWiring, searchPanelWiring, ShownList, tabList, ThreadOrigin, ThreadsPanelWiring, threadsPanelWiring } from "./usePanelsView.partial";
import { useRoomsView } from "./useRoomsView.partial";
import { OpenThreadState, ThreadListTab, ThreadPlace } from "./useThreads.partial";

// #region Types

/**
 * Where the sidebar is while a window too narrow for three columns holds a panel: folded away, or
 * opened over the conversation; null while it stands in its own column.
 */
export type SidebarFold = "folded" | "over";

/** A view that takes the conversation's place in the main column: Browse channels or New message. */
export type MainViewKind = "directory" | "newdm";

/** Which pane a phone shows in front. */
export type FramePane = "list" | "conversation" | "panel";

/** How the panes move to a new order: sliding, or drawn at once where the person made no move or the browser drew it. */
export type PaneMove = "slide" | "cut";

/** What a full view was opened over: the list, which it takes the conversation's pane over, or a conversation in front, as one step more. */
type ViewPlace = "list" | "conversation";

/** What the frame reads from the block. */
export type FrameViewDependencies = {
    /** The block's shell, read on every use since a birthdate replaces it. */
    shell: Readonly<Ref<ChatShell>>;

    activeChannelId: Readonly<Ref<string | null>>;

    /** The block's root element, which focus is looked for in and the motion tokens are read from. */
    rootElement: Readonly<Ref<HTMLElement | undefined>>;

    /** The reply a link to this page named, which opens its thread over that conversation once it is the first to open. */
    linkedReply: ReplyLanding | null;

    /**
     * The message a link to this page named in its conversation, with no thread root, which is
     * landed on once that conversation is the first to open, as the mentions inbox's jump lands.
     */
    linkedMessage: { channelId: string, messageId: number } | null;

    /** The church's campuses, from the init box, which Add people's search names. */
    campuses: Array<{ guid: string, name?: string | null }>;

    /** Shows a toast that is not a failure, one per code. */
    showNotice: (notice: ToastNotice) => void;

    /** Whether something over the whole frame, the welcome guide, covers every pane, so none is in front of the person; none where nothing can. */
    isCovered?: Readonly<Ref<boolean>>;

    /** How many of the chat's boxes hold words the person typed; none where nothing counts them. */
    unsentBoxes?: Readonly<Ref<number>>;
};

/** What the template draws of the frame, and the ways the block moves between its columns. */
export type Frame = MembersPanelViews & ThreadsPanelWiring & PinsPanelWiring & SearchPanelWiring & Landings & {
    /** Whether the block itself is narrower than a phone's layout allows, wherever it sits in the window. */
    isPhone: Ref<boolean>;

    /**
     * Whether the block is too narrow for the header's full row, a tablet's or a phone's, so the
     * header folds its panels' buttons into More.
     */
    isCompact: Readonly<Ref<boolean>>;

    /**
     * A phone's panes as a stack of screens, the list first and the one in front last; the ones
     * under stay laid out and out of reach, so Back shows them as they were left.
     */
    paneOrder: Readonly<Ref<readonly FramePane[]>>;

    /** How the last move of the panes is drawn. */
    paneMove: Readonly<Ref<PaneMove>>;

    pane: ComputedRef<FramePane>;

    /** How many screens deep a phone is: each pane over the list, and each step inside one. */
    screenCount: () => number;

    /** Steps back the screens given, each by its own close, drawn at once when the browser drew the step. */
    backScreens: (steps: number, options: { isDrawnByBrowser: boolean }) => void;

    /** One screen back, as the system Back takes it: the on-screen arrows of the conversation and the full views. */
    stepBack: () => void;

    /** Asks for focus at the first drawn place of an order, put there by the frame's one settle once the change is drawn. */
    askFocus: (order: FocusTarget[], options?: FocusStopOptions) => Promise<void>;

    /** Gives focus back after an answer has closed what held it, unless the person has put it somewhere meanwhile. */
    returnFocus: (order: FocusTarget[], options?: FocusStopOptions) => Promise<void>;

    /** Notes where the person is as they ask for something, and answers whether they are still there once it is found. */
    askedHere: () => () => boolean;

    /** The person has gone on from what they asked for last, as typing does. */
    wentOn: () => void;

    isSidebarHidden: ComputedRef<boolean>;

    /** Whether the sidebar is out of reach: hidden, or still in its column under the panel laid over the conversation. */
    isSidebarInert: ComputedRef<boolean>;

    /**
     * Whether the conversation's column is out of reach: off a phone's screen, or under the
     * sidebar or the panel laid over it, where it stays in view, so push still counts it seen.
     */
    isMainInert: ComputedRef<boolean>;

    isPanelHidden: ComputedRef<boolean>;

    /** Whether a phone shows another pane than the conversation's. */
    isConversationHidden: ComputedRef<boolean>;

    /** Whether the panel column is out of reach: hidden, or under the sidebar laid over the conversation. */
    isPanelInert: ComputedRef<boolean>;

    isSidebarGone: Ref<boolean>;

    isConversationGone: Ref<boolean>;
    visits: Ref<number>;

    isPanelGone: Ref<boolean>;

    goneStyle: StyleValue;

    /** The panel open in the right-hand column, or null while it is closed. */
    panelKind: Ref<PanelKind | null>;

    /**
     * The full view drawn in the conversation's place, or null. The conversation stays laid out
     * underneath and out of reach, so its place in the feed survives.
     */
    mainView: Ref<MainViewKind | null>;

    /**
     * The room Browse previews, which is never the room on screen: previewing it marks nothing
     * read, adds no sidebar row and keeps the link. Null for none.
     */
    previewId: Ref<string | null>;

    /** What the column draws: the open panel, kept through its close so it narrows over its content. */
    shownPanel: Ref<PanelKind | null>;

    /** Activity's shown tab, kept while it is closed, so it opens again where it was. */
    activityTab: Ref<ActivityTab>;

    /** The list the column draws: Activity's by its tab, or its search's results once a search has run there. */
    shownList: ComputedRef<ShownList | null>;

    /** Whether Activity's results have taken its tabs' place: a search of every conversation has run, and its field is not cleared. */
    isActivitySearch: ComputedRef<boolean>;

    /** Where the sidebar is while a narrow window holds a panel, or null while it has its column. */
    sidebarFold: ComputedRef<SidebarFold | null>;

    /**
     * Whether the panel, open or closed, is laid over the conversation as a sheet rather than
     * given a column: a tablet's block, too narrow for the conversation beside a panel even with
     * the sidebar folded, short of a phone's panes.
     */
    isPanelOver: Readonly<Ref<boolean>>;

    /** Available width beside the conversation, or zero for a sheet or a phone. */
    threadMaxWidth: Readonly<Ref<number>>;

    /** Whether the shade is drawn: under the sidebar or the panel while either is laid over the conversation. */
    isShadeShown: ComputedRef<boolean>;

    /** A press on the shade: it puts away the sheet it lies under, the sidebar's or the panel's. */
    onShade: () => void;

    /** Whether the open conversation has Members to offer: a channel or a group, never a conversation of two. */
    isMembersOffered: ComputedRef<boolean>;

    panelElement: Ref<HTMLElement | undefined>;

    sidebarElement: Ref<HTMLElement | undefined>;

    /** The conversation's column, which holds its header, feed and composer. */
    mainElement: Ref<HTMLElement | undefined>;

    /** The full view drawn in the conversation's place, while one is. */
    mainViewElement: Ref<HTMLElement | undefined>;

    /** The thread the drawer draws, kept after the threads let it go so the drawer narrows over it. */
    drawnThread: ShallowRef<OpenThreadState | null>;

    /** The list the open thread came from, which its back chevron and Escape return to, or null. */
    threadOrigin: Ref<ThreadOrigin>;

    /** The list the profile in the column came from, which its back chevron returns to, or null. */
    personOrigin: Ref<PersonOrigin>;

    /** What the frame draws of rooms: the open conversation's, the open thread's and the one New message found. */
    rooms: ReturnType<typeof useRoomsView>;

    onResize: (entries: ResizeObserverEntry[]) => void;

    /** Focus came into the frame: the column it is in is where focus lost from it goes back to. */
    onFocusIn: (event: FocusEvent) => void;

    /** Focus left the frame for nowhere from a part still drawn: the person put it on the page, and no column is owed it. */
    onFocusOut: (event: FocusEvent) => void;

    onSelect: (channelId: string, from?: "sidebar" | "activity") => Promise<void>;

    onBack: () => Promise<void>;

    onListPanel: (kind: ListPanelKind) => Promise<void>;

    /** The header's Search: opens the open conversation's search in the column, or closes it when open. */
    openSearch: () => Promise<void>;

    /**
     * Opens Activity on a search of every conversation with the words given run, from the end of
     * a conversation's results, which hold the panel column in Activity's place.
     */
    openActivitySearch: (query: string) => Promise<void>;

    /** Activity's Segmented chose its other tab. */
    openScheduled: () => Promise<void>;
    onActivityTab: (tab: ActivityTab) => void;

    /**
     * The column's crossfade began to fade a panel out: it is out of reach from then on, so the
     * keyboard and focus go only into the panel coming in, and it stays where it stood.
     */
    onPanelLeave: (element: Element) => void;

    /** The header's sidebar button, while the sidebar is folded away: it opens over the conversation. */
    onSidebarOver: () => void;

    /** The sidebar's own button, while it is laid over the conversation: it folds away again. */
    onSidebarAway: () => void;

    /** The threads list asked for every thread followed, its empty state's way there: Activity on Threads. */
    onThreadsTab: (tab: ThreadListTab) => void;

    openThreadFromList: (rootId: number, channelId: string) => void;

    onOpenThread: (place: ThreadPlace) => void;

    onThreadBack: () => Promise<void>;

    onMentionOpen: (messageId: number) => void;

    openThreadFromMentions: (channelId: string, rootId: number, messageId: number) => Promise<void>;

    /**
     * Brings what a push's tap or a link pressed in chat names to the front: a thread at a reply,
     * or a conversation, landed on its message when one is named.
     */
    openPlace: (channelId: string, rootId: number | null, messageId: number | null) => void;

    /** A press anywhere in the frame: a link to a room this person holds opens in place. */
    onFrameClick: (event: MouseEvent) => void;

    openThreadDrawer: (channelId: string, rootId: number, origin: ThreadOrigin) => Promise<void>;

    closeThreadDrawer: () => void;

    /**
     * Closes the panel column, with focus on what is given when it is still drawn, else on the
     * header button that opened the panel.
     */
    closePanel: (returnTo?: HTMLElement | null) => void;

    /**
     * The face or name a card was opened from. The column shows the open card's person, so focus
     * goes back to the opener of the person it shows, however the profile closes.
     */
    notePersonOpener: (opener: HTMLElement) => void;

    /**
     * The profile open as a card moves into the column in full. One opened from the members panel
     * keeps that list to go back to; any other panel gives the profile its place.
     */
    openPersonPanel: () => void;

    /** The profile's X: focus goes back to the face or name that opened the person it shows, while it is drawn. */
    closePersonPanel: () => void;

    /** Back from a profile to the members list it was opened from, with focus on its person's row. */
    onPersonBack: () => Promise<void>;

    /**
     * Opens a full view in the conversation's place, or brings the one open back to the front.
     * New message begins with the people given, as a profile card's Message chooses its person.
     * Its focus options are for an opening that comes some time after its press.
     */
    openMainView: (kind: MainViewKind, people?: PersonRow[], focus?: FocusStopOptions) => Promise<void>;

    /** Closes the full view: its X or Escape. The conversation underneath comes back. */
    closeMainView: () => void;

    /** A room chosen in the full view: previewed if it has no sidebar row, opened, and the view closed. */
    openFromMainView: (channelId: string, text?: string, focus?: FocusStopOptions) => Promise<void>;

    /** Browse previews a room beside its list, or none, reading the room's history for the preview. */
    onPreview: (channelId: string | null) => void;

    /** Join from Browse's preview; once it lands the preview reads the room again, for the door's line. */
    onPreviewJoin: (channelId: string) => Promise<void>;

    /** Add people for a room: its dialog, never for a conversation of two, which Rock keeps as it is. */
    openAddPeople: (channelId: string) => void;

    /** Counts every thread opened or left, so a landing can tell the drawer it started in is gone. */
    threadOpenCount: () => number;

    /**
     * Puts focus on the first place of an order that is drawn, each stop found by its mark. A
     * phone skips the composer, whose focus would raise the keyboard over what the person came to
     * read, unless they asked to type there.
     */
    focusStop: (order: FocusTarget[], options?: FocusStopOptions) => HTMLElement | null;
};

// #endregion Types

/** The design's pane slide, used when the sheet is not on the page. */
const fallbackPaneSlideMs = 300;

/** The sheet's sidebar and panel widths and the conversation's least width, used when the sheet is not on the page. */
const fallbackSidePx = 296;
const fallbackPanelPx = 392;
const fallbackMainMinPx = 480;

/**
 * The conversation's least width beside the sidebar alone, used when the sheet does not name one:
 * with the sidebar's 296px, a block from 660px wide draws two columns, as a tablet held upright does.
 */
const fallbackConversationMinPx = 364;

/**
 * The width under which a chat page shows one pane at a time: the sidebar's and the
 * conversation's least widths, as the sheet names them. The chat and the Chat Bots page share it,
 * so both turn into a phone's panes at the same width.
 *
 * @param root The page's root, where the sheet's widths are read; none before it is drawn.
 *
 * @returns The width in pixels.
 */
export function phoneWidthOf(root: Element | null | undefined): number {
    return root
        ? tokenLength(root, "--chat-w-side", fallbackSidePx) + tokenLength(root, "--chat-w-conversation-min", fallbackConversationMinPx)
        : fallbackSidePx + fallbackConversationMinPx;
}

/**
 * The width under which an open panel folds the sidebar: the sidebar, the panel and the
 * conversation's least width, as the sheet names them.
 *
 * @param root The page's root, where the sheet's widths are read; none before it is drawn.
 *
 * @returns The width in pixels.
 */
export function foldWidthOf(root: Element | null | undefined): number {
    return root
        ? tokenLength(root, "--chat-w-side", fallbackSidePx) + tokenLength(root, "--chat-w-panel", fallbackPanelPx) + tokenLength(root, "--chat-w-main-min", fallbackMainMinPx)
        : fallbackSidePx + fallbackPanelPx + fallbackMainMinPx;
}

/**
 * The width under which an open panel is laid over the conversation rather than beside it: a
 * panel and the conversation's least width beside a column, as the sheet names them, the width a
 * page already gives the conversation beside the sidebar alone. From here up the conversation
 * keeps at least that beside the panel, the sidebar folded.
 *
 * @param root The page's root, where the sheet's widths are read; none before it is drawn.
 *
 * @returns The width in pixels.
 */
export function panelOverWidthOf(root: Element | null | undefined): number {
    return root
        ? tokenLength(root, "--chat-w-panel", fallbackPanelPx) + tokenLength(root, "--chat-w-conversation-min", fallbackConversationMinPx)
        : fallbackPanelPx + fallbackConversationMinPx;
}

/**
 * Creates the block's frame. Its watches of the open conversation are made here in the order they
 * must run, so a thread a link opens is not closed by the same switch that brought its conversation.
 *
 * @param dependencies What the frame reads from the block.
 *
 * @returns What the template draws and the ways to move between the columns.
 */
export function useFrameView(dependencies: FrameViewDependencies): Frame {
    const { shell, activeChannelId, rootElement } = dependencies;

    // #region Values

    const isPhone = ref(false);

    /** Whether the block is narrower than the sidebar, a panel and the conversation's least width side by side. */
    const isNarrow = ref(false);

    /** Whether the block is narrower than a panel and the conversation's least width side by side. */
    const isCompact = ref(false);

    /**
     * The panel sits beside the conversation wherever the conversation keeps its least width
     * beside a column, the sidebar folding away where all three do not fit, as a laptop's does.
     * Narrower, a tablet held upright, the conversation beside a panel would be squeezed under
     * that width, so the panel is laid over the conversation as a sheet instead, the shape the
     * sidebar takes a step wider: it comes over the conversation, under the shade, and the
     * conversation keeps its own column beside the sidebar underneath. A phone, narrower still,
     * shows one pane at a time instead.
     *
     * The sheet hides the conversation the panel is about, so it is kept to the width where
     * nothing else fits: a wider tablet's conversation stays readable beside the panel. The other
     * way would open the panel across the whole conversation, as a phone's pane does, which needs
     * the phone's stack of panes and its Back; the sheet's shape, motion and shade are the ones
     * the sidebar already uses, mirrored, and the block stays a two-column layout.
     */
    const isPanelOver = ref(false);
    const threadMaxWidth = ref(0);

    /** Set by the header's sidebar button while the sidebar is folded, until a conversation is chosen. */
    const isSidebarOver = ref(false);

    // The page's first paint seeds the panes from the room the page load opens first, a link's or
    // the one this browser opened last, so a reload or a push opens on that conversation with the
    // list under it, drawn at once, before sign-in can name anything.
    const paneOrder = shallowRef<readonly FramePane[]>(shell.value.openingRoom() ? ["list", "conversation"] : ["list"]);
    const paneMove = ref<PaneMove>("cut");

    /** Set while a Back the browser drew itself runs, so each pane it moves is drawn at once. */
    let isBrowserBack = false;

    /** What the open full view was opened over, which says whether it is a screen of its own. */
    const viewPlace = ref<ViewPlace>("list");

    // A pane that has slid out of view is also hidden, once its slide is over, because the oldest
    // Safari Rock supports ignores inert and would still let Tab walk into it.
    const isSidebarGone = ref(false);
    const isConversationGone = ref(false);

    /** Counts returns to the open room from a phone's list, each a new visit of it. */
    const visits = ref(0);
    const isPanelGone = ref(true);
    // Only the keyboard fallback needs inherited visibility. A moving feed can retain it after the pane returns.
    const goneStyle: StyleValue = "inert" in HTMLElement.prototype ? { opacity: 0 } : { visibility: "hidden" };

    let paneGoneTimer: number | undefined;

    const panelKind = ref<PanelKind | null>(null);

    const shownPanel = ref<PanelKind | null>(null);

    const activityTab = ref<ActivityTab>("mentions");

    /** The lists the column opens and lets go of on the shell, by what each shows. */
    const { openList, closeList, showList } = panelLists(shell, activeChannelId);

    const panelElement = ref<HTMLElement>();

    const sidebarElement = ref<HTMLElement>();

    const mainElement = ref<HTMLElement>();

    const mainViewElement = ref<HTMLElement>();

    const isMainRevealed = computed(() => shell.value.reveal.state.isMainRevealed);

    // Made from the columns above and the open conversation's row below, which is hoisted.
    const { askFocus, returnFocus, focusConversation, scheduleSettle, focusStop, stopElement, onFocusIn, onFocusOut } = useFrameFocus({
        rootElement, sidebarElement, mainElement, mainViewElement, panelElement, isPhone, activeRow, activeChannelId, isMainRevealed
    });

    const mainView = ref<MainViewKind | null>(null);

    const previewId = ref<string | null>(null);

    /** What had focus as the full view opened, which its close and a phone's Back return to. */
    let mainViewOpener: HTMLElement | null = null;

    /** Whether New message waits, its people and words kept, under the full view that took its place. */
    let isNewMessageUnder = false;

    let panelClearTimer: number | undefined;

    const drawnThread = shallowRef<OpenThreadState | null>(null);

    const rooms = useRoomsView({ shell, activeChannelId, drawnThread });

    const threadOrigin = ref<ThreadOrigin>(null);
    const personOrigin = ref<PersonOrigin>(null);

    /**
     * The face or name the open card's person was opened from, which focus goes back to when the
     * profile in the column closes, by its X or with its card. Every card notes it, so a second
     * face opened while the column shows a profile is the one focus goes back to.
     */
    let personReturn: HTMLElement | null = null;

    /** The conversation the open thread belongs to, which the drawer stays open over. */
    let threadChannelId: string | null = null;

    /**
     * The part of a message in the conversation that opened the drawer, its pill or its "Replied to
     * a thread" label, or the message's row for its hover bar's Reply in thread, which the
     * drawer's close gives focus back to. Null when the thread came from a list, a mention, a
     * link or a push, or the click left focus where it was.
     */
    let threadOpener: HTMLElement | null = null;

    /**
     * Counts every thread opened or left, so a landing on a reply that awaited an older page can
     * tell the drawer it started in is gone and stop.
     */
    let threadOpenCount = 0;

    /** Counts each time the person went on to something else in chat, as askedHere tells an answer. */
    let wentOnCount = 0;

    /**
     * The reply a link to this page named, or a push's tap made before sign-in, until the first
     * conversation opens: its thread opens over that conversation, and over no other the page load
     * falls back to.
     */
    let linkedReply = dependencies.linkedReply;

    /** The message a link to this page named in its conversation, held as the reply is, until the first conversation opens. */
    let linkedMessage = dependencies.linkedMessage;

    // Made from the drawer's open and close below, which are hoisted, and read by them in turn.
    const landings = useLandings({ shell, activeChannelId, isPhone, openThreadDrawer, closeThreadDrawer, uncoverConversation, threadOpenCount: () => threadOpenCount, showNotice: dependencies.showNotice });
    const { landingReplyId, landOnReply, landInConversation } = landings;

    /** The sidebar laid over the conversation on the Escape stack, under anything opened over it since. */
    const sidebarLayer: EscapeLayer = { takeEscape: () => onSidebarAway() };

    // #endregion Values

    // #region Computed Values

    /** Which pane a phone shows: the front of the stack. */
    const pane = computed((): FramePane => paneOrder.value[paneOrder.value.length - 1]);

    /**
     * A panel open in a window too narrow for three columns folds the sidebar away, and the header
     * offers it back over the conversation; a phone has panes instead, a tablet too narrow for the
     * conversation beside the panel lays the panel over it, where folding the sidebar would gain
     * nothing, and a full view has no panel.
     */
    const sidebarFold = computed((): SidebarFold | null => {
        if (isPhone.value || isPanelOver.value || !isNarrow.value || !panelKind.value || mainView.value) {
            return null;
        }

        return isSidebarOver.value ? "over" : "folded";
    });

    /** The panel laid over the conversation, open: modal, as the sidebar laid over it is. */
    const isPanelSheetOpen = computed((): boolean => isPanelOver.value && !!panelKind.value && !mainView.value);

    const isShadeShown = computed((): boolean => sidebarFold.value === "over" || isPanelSheetOpen.value);

    const isSidebarHidden = computed((): boolean => (isPhone.value && pane.value !== "list") || sidebarFold.value === "folded");

    // Under the panel's sheet the sidebar stays drawn in its column, in view and out of reach.
    const isSidebarInert = computed((): boolean => isSidebarHidden.value || isPanelSheetOpen.value);

    /**
     * Members is offered where the header draws the room's faces: a channel the reader is in and
     * may see the list of, or a group, never a conversation of two. A room with no faces to show
     * has no way into its list anywhere, so the header's button, a phone's menu and the details'
     * count all offer it by this, and the panel opens by it.
     */
    const isMembersOffered = computed((): boolean => !!activeChannelId.value
        && memberFaces(rooms.activeKind.value, rooms.activeFacts.value, rooms.activePeople.value).length > 0);

    /**
     * Whether the open room is known to have no faces to show: a conversation of two, or a room
     * whose facts have landed with none. A room just opened has its facts on their way, so an open
     * roster follows it there and waits for them rather than closing on nearly every switch.
     */
    const isFaceless = computed((): boolean => !isMembersOffered.value
        && (rooms.activeKind.value === "person" || !!rooms.activeFacts.value));

    /**
     * Activity's results take its tabs' place once a search of every conversation has run in it,
     * until its field is cleared; the search is begun afresh as Activity opens, so it is Activity's.
     */
    const isActivitySearch = computed((): boolean => shell.value.search.state.scope === "all" && shell.value.search.state.ranQuery !== null);

    const shownList = computed((): ShownList | null => shownPanel.value === "activity" ? (isActivitySearch.value ? "search" : activityTab.value) : shownPanel.value);

    /**
     * The list a panel shows on the shell: Activity's results while they take its tabs' place,
     * else its tab's list; any other list panel its own.
     */
    function listOf(kind: ListPanelKind): ColumnList {
        if (kind !== "activity") {
            return kind;
        }

        return isActivitySearch.value ? "search" : tabList(activityTab.value);
    }

    /** A thread is open in the column: drawn, or under a profile opened from it, which goes back to it. */
    const isThreadHeld = computed((): boolean => panelKind.value === "thread" || (panelKind.value === "person" && personOrigin.value === "thread"));

    const isConversationHidden = computed((): boolean => isPhone.value && pane.value !== "conversation");

    /** A closed panel is out of reach everywhere; an open one only while a phone shows another pane. */
    const isPanelHidden = computed((): boolean => !panelKind.value || (isPhone.value && pane.value !== "panel"));

    // The sidebar or the panel laid over the conversation is modal, as a sheet is: what it covers is out of reach.
    const isMainInert = computed((): boolean => isConversationHidden.value || sidebarFold.value === "over" || isPanelSheetOpen.value);
    const isPanelInert = computed((): boolean => isPanelHidden.value || sidebarFold.value === "over");

    // #endregion Computed Values

    // #region Event Handlers

    /** The block observed its own width, which alone decides whether it shows phone panes. */
    function onResize(entries: ResizeObserverEntry[]): void {
        const width = entries[entries.length - 1]?.contentRect.width;
        if (width !== undefined) {
            isPhone.value = width < phoneWidth();
            const threeColumns = foldWidthOf(rootElement.value);
            const twoColumns = compactWidth();
            isNarrow.value = width < threeColumns;
            // A phone's header leads with Back and folds its panels into More whatever the sheet's
            // widths add up to, so a phone is compact by rule; a tablet is compact by width.
            isCompact.value = isPhone.value || width < twoColumns;
            isPanelOver.value = !isPhone.value && width < panelOverWidthOf(rootElement.value);

            // Only a thread can take the spare space. A compact header already needs the
            // conversation's full share beside a standard panel, so nothing is spare there.
            const spare = width - (isNarrow.value ? twoColumns : threeColumns);
            const panel = rootElement.value ? tokenLength(rootElement.value, "--chat-w-panel", fallbackPanelPx) : fallbackPanelPx;
            threadMaxWidth.value = isPhone.value || isPanelOver.value ? 0 : Math.floor(panel + Math.max(0, spare));
        }
    }

    async function onSelect(channelId: string, from: "sidebar" | "activity" = "sidebar"): Promise<void> {
        // Choosing the conversation already open behind the list or a full view brings it back too.
        // A phone's Back leaves the room open under the list, its visit going on; choosing it
        // there is the person coming back to it, which the shell hears.
        if (isPhone.value && pane.value !== "conversation" && channelId === activeChannelId.value) {
            shell.value.cameBack(channelId);
            landings.leaveWindow(channelId);
            visits.value++;
        }
        leaveMainView();
        if (from === "activity") {
            uncoverConversation();
            showResult();
        }
        else {
            // A panel open beside a wider block's conversation stays its own pane over it.
            movePanes(panelKind.value ? ["list", "conversation", "panel"] : ["list", "conversation"]);
        }
        isSidebarOver.value = false;
        void shell.value.selectChannel(channelId);

        // The shell shows the chosen room before its history answers. A later answer must
        // never move focus away from another room or from where the person has put it.
        await focusConversation(channelId);
    }

    /** Back from the conversation's pane: only that pane goes, uncovering the screen under it as it was left. */
    async function onBack(): Promise<void> {
        if (pane.value !== "conversation") {
            return;
        }

        const leftChannelId = activeChannelId.value;
        const uncovered = paneOrder.value.slice(0, -1);
        movePanes(uncovered);

        // A conversation opened from Activity or Search uncovers it on its tab and scroll, with
        // focus on the row the person opened, as Back from a thread gives it.
        if (uncovered[uncovered.length - 1] === "panel") {
            await askFocus([currentRow(), "panel-start"], { within: "panel" });
            return;
        }

        // Back on a phone hides the button that had focus, so focus returns to the row of the
        // conversation just left, where the person was in the list, or with none to the New
        // message button. A full view stays behind the list, as the prototype keeps it, and focus
        // goes to what opened it.
        if (isPhone.value) {
            await askFocus([
                mainView.value ? mainViewOpener : null,
                leftChannelId ? { stop: "row", match: `[data-channel-id='${leftChannelId}']` } : null,
                "new-message"
            ]);
        }
    }

    /**
     * The header's Threads opens the open conversation's threads, Members its roster and the title
     * its details; the sidebar's Activity opens the inbox across conversations. Each closes its panel when it is the
     * one open.
     */
    async function onListPanel(kind: ListPanelKind): Promise<void> {
        if (panelKind.value === kind) {
            closePanel();
            return;
        }

        // A mention waiting is what Activity is opened for, so it opens on Mentions; else where it was.
        await openPanel(kind, kind === "activity" && shell.value.mentions.state.hasDot ? "mentions" : activityTab.value);
    }

    /**
     * The header's Search, a phone's from its More menu, opens the conversation's search, and
     * closes it when it is the one shown. On a phone a result opened from it lays its conversation
     * over the results, so there the press brings the results it holds back over the conversation,
     * as they were, with focus on the row opened: closing what the person cannot see would do nothing
     * they can see.
     */
    async function openSearch(): Promise<void> {
        const channelId = activeChannelId.value;
        if (panelKind.value === "search" && isPhone.value && pane.value !== "panel") {
            movePanes([...paneOrder.value.filter(place => place !== "panel"), "panel"]);
            await askFocus([currentRow(), "panel-start"], { within: "panel" });
            return;
        }

        if (panelKind.value === "search") {
            closePanel();
            return;
        }

        if (!channelId) {
            return;
        }

        const opening = openPanel("search", activityTab.value);
        // Begun only once the column has let go of what it held, so a search it held is not let go after.
        void shell.value.search.begin({ scope: "conversation", channelId });
        await opening;
    }

    async function openActivitySearch(query: string): Promise<void> {
        await openPanel("activity", activityTab.value, query);
    }

    /**
     * Opens a list in the column, Activity on the tab given, with focus on its first control.
     * Activity begins its search afresh, running the words given, so it opens on its tabs unless
     * it was opened to search.
     */
    async function openPanel(kind: ListPanelKind, tab: ActivityTab, query?: string): Promise<void> {
        // Activity spans every conversation, so it opens with none open.
        if ((kind !== "activity" && !activeChannelId.value) || (kind === "members" && !isMembersOffered.value)) {
            return;
        }

        // The column holds one panel at a time, so the list takes an open thread's or list's place.
        releasePanel();
        window.clearTimeout(panelClearTimer);
        if (kind === "activity") {
            activityTab.value = tab;
            void shell.value.search.begin({ scope: "all", channelId: null, query });
        }
        panelKind.value = kind;
        shownPanel.value = kind;
        const opened = openList(listOf(kind));
        // The column may still be 0px wide, so a focus that scrolled would drag the content in
        // from its edge; a back chevron or X takes focus without its tooltip, as nobody reached for it.
        await askFocus(["panel-start"], { preventScroll: true, isQuiet: true });

        // A first control that comes with the list's first page, as a phone's first member, takes
        // focus once that page is drawn, while focus is still on the back chevron or X the panel
        // started on without it.
        const start = document.activeElement;
        if (start instanceof HTMLElement && panelElement.value?.contains(start) && !start.hasAttribute("data-autofocus")) {
            void opened.then(() => nextTick()).then(() => {
                const first = firstDrawn(panelElement.value, "[data-autofocus]");
                if (first && document.activeElement === start) {
                    void askFocus([first], { preventScroll: true });
                }
            });
        }
    }

    /** Activity's Segmented chose a tab: its list takes the other's place. */
    function onActivityTab(tab: ActivityTab): void {
        if (panelKind.value !== "activity" || tab === activityTab.value) {
            return;
        }

        releasePanel();
        activityTab.value = tab;
        void openList(tabList(tab));
    }

    /**
     * The panel fading out is out of reach and unread while the next fades in over its place. It
     * keeps the room for Activity's head it was drawn with, since the head may change height with
     * the panel shown, as when a search's results take the tabs' place, and would move it.
     */
    function onPanelLeave(element: Element): void {
        element.setAttribute("inert", "");
        element.setAttribute("aria-hidden", "true");
        const room = getComputedStyle(element).getPropertyValue("--chat-activity-top");
        if (room) {
            (element as HTMLElement).style.setProperty("--chat-activity-top", room);
        }
    }

    /** The conversation's empty threads list asked for every thread followed, which Activity's Threads lists. */
    function onThreadsTab(tab: ThreadListTab): void {
        if (tab === "all") {
            void openPanel("activity", "threads");
        }
    }

    /** The header's sidebar button, shown while the sidebar is folded: it opens over the conversation, with focus in it. */
    function onSidebarOver(): void {
        isSidebarOver.value = true;
        void askFocus([activeRow(), "new-message"]);
    }

    /**
     * The sidebar laid over the conversation goes back out of the way, as a sheet does: its own
     * button, Escape or a press on the shade over what it covers, focus going back to the
     * header's button, which brings it back.
     */
    function onSidebarAway(): void {
        isSidebarOver.value = false;
        void askFocus(["sidebar-button", "header"]);
    }

    function onShade(): void {
        if (sidebarFold.value === "over") {
            onSidebarAway();
        }
        else if (isPanelSheetOpen.value) {
            closePanel();
        }
    }

    /**
     * A landing in the conversation, a pin's, a result's, a mention's, a link's or a quote's, is
     * made beneath the panel laid over it, so the sheet gives way, as a phone's conversation comes
     * over its panel; beside the conversation the panel stays to choose the next. Search's
     * results go with the sheet, since a tablet has no Back to uncover them.
     */
    function uncoverConversation(): void {
        if (isPanelSheetOpen.value) {
            endPanel();
        }
    }

    /**
     * A row of a threads list chose its thread: its conversation opens behind the drawer, as a
     * sidebar row would open it, and the thread opens in the panel column in the list's place,
     * with a back chevron that returns to the list and the row that opened it.
     */
    function openThreadFromList(rootId: number, channelId: string): void {
        if (channelId !== activeChannelId.value) {
            void shell.value.selectChannel(channelId);
        }
        void openThreadDrawer(channelId, rootId, panelKind.value === "activity" ? "activity" : "threads");
    }

    /**
     * A message's thread, from its thread pill, the "Replied to a thread" label over a reply or its
     * Reply in thread, in the open conversation: at the reply when the message is one.
     */
    function onOpenThread(place: ThreadPlace): void {
        if (activeChannelId.value) {
            void landOnReply({ channelId: activeChannelId.value, ...place });
        }
    }

    /** Back to the list the thread was opened from, with focus on the row that opened it. */
    async function onThreadBack(): Promise<void> {
        const rootId = drawnThread.value?.rootId;
        const origin = threadOrigin.value ?? "threads";
        leaveThread();
        panelKind.value = origin;
        shownPanel.value = origin;

        // The inbox and Search mark the row opened as their current one.
        await askFocus([shownList.value === "threads"
            ? { stop: "threads-row", match: `[data-root-id='${rootId}']` }
            : currentRow()], { within: "panel" });
    }

    /**
     * A row of the mentions inbox: the shell's jump marks it opened and lands on its message, in its
     * conversation beside the inbox, or in its thread with a way back. On a phone the conversation
     * goes over the inbox, which Back uncovers as it was.
     */
    function onMentionOpen(messageId: number): void {
        const row = shell.value.mentions.state.inbox.rows.find(r => r.message.id === messageId);
        if (!row) {
            return;
        }

        void shell.value.mentions.jump(row);
        if (row.parent_id === null) {
            showResult();
        }
    }

    /**
     * Opens a full view in the conversation's place, closing the panel column, since its buttons
     * sit in the header the view covers. The view open behind a phone's list comes back as it was,
     * and so does New message from under a view that took its place, unless it is begun with people.
     * Focus goes to the view's start, on a phone too, where the button that opened it has slid away
     * with the list: the place the view marks, else its Back. Browse on a phone starts at its Back,
     * since its field would raise the keyboard over the channels; New message keeps its To field
     * there, since choosing people is all there is to do.
     */
    async function openMainView(kind: MainViewKind, people?: PersonRow[], focus: FocusStopOptions = {}): Promise<void> {
        const wasOpen = !!mainView.value;
        if (mainView.value !== kind) {
            // One full view taking another's place returns, when it closes, to what opened the first.
            const active = document.activeElement;
            const opener = mainView.value
                ? mainViewOpener
                : active instanceof HTMLElement && rootElement.value?.contains(active) ? active : null;
            const isNewMessageKept = canKeepNewMessage() && !(kind === "newdm" && people);
            if (isNewMessageKept) {
                dropMainView();
            }
            else {
                leaveMainView();
            }
            isNewMessageUnder = isNewMessageKept && kind !== "newdm";
            mainViewOpener = opener;
            if (panelKind.value) {
                endPanel();
            }
            mainView.value = kind;
            if (kind === "directory") {
                shell.value.rooms.openDirectory();
            }
            else if (kind === "newdm" && !isNewMessageKept) {
                shell.value.directMessages.begin(people);
            }
        }
        else if (kind === "newdm" && people) {
            // A profile card's Message over New message begins it again with its person.
            shell.value.directMessages.begin(people);
        }

        // Over a conversation in front the view is one screen more; from the list or Activity it
        // draws in the conversation's pane over the list, as a conversation would.
        if (pane.value !== "conversation") {
            viewPlace.value = wasOpen ? viewPlace.value : "list";
            movePanes(["list", "conversation"]);
        }
        else if (!wasOpen) {
            viewPlace.value = activeChannelId.value ? "conversation" : "list";
        }

        // The view is still rising in, and on a phone its pane still sliding from the right, so
        // the focus leaves what holds it unscrolled; the first field is at the view's top.
        await askFocus([isPhone.value && kind === "directory" ? "view-back" : "view-start"], { preventScroll: true, isQuiet: true, ...focus });
    }

    /**
     * Closes the full view, uncovering New message as it was left when the view took its place, else
     * the conversation. Focus then goes to the composer of the conversation it gave back, or on a
     * phone or with none, to what opened the view, else the conversation's title. A phone that
     * gives a conversation back shows it in place of the list, so what opened the view is out of
     * reach there and focus goes to the conversation's title.
     */
    function closeMainView(): void {
        if (!mainView.value) {
            return;
        }

        if (isNewMessageUnder) {
            void openMainView("newdm");
            return;
        }

        const opener = mainViewOpener;
        leaveMainView();
        // There may no longer be a conversation underneath, even if there was one on entry.
        if (!activeChannelId.value) {
            dropConversation();
        }
        void askFocus(["composer", isPhone.value && pane.value !== "list" ? null : opener, "header"], { within: "main" });
    }

    /**
     * Opens a room chosen in the full view. One with no sidebar row is previewed before it opens,
     * so its row and its join bar are there at once; the view closes even when the room is the
     * one already underneath. Focus lands on Join, the preview's one action, else on the composer,
     * or on a phone the title, since a focused composer would raise the keyboard.
     */
    async function openFromMainView(channelId: string, text?: string, focus: FocusStopOptions = {}): Promise<void> {
        // Open takes the words in New message along as a draft, after any already in the box.
        if (text?.trim()) {
            shell.value.directMessages.handOver(channelId);
        }

        shell.value.rooms.previewRoom(channelId);
        const isPreviewed = mainView.value === "directory";
        leaveMainView(true);
        void shell.value.selectChannel(channelId);

        // Let go only once the room is on screen: the preview's end keeps that room's page, so the
        // open draws what the person just read while its own read is out.
        if (isPreviewed) {
            onPreview(null);
        }

        await focusConversation(channelId, focus);
    }

    /**
     * Browse previews a room beside its list: the frame holds it apart from the room on screen,
     * and the shell reads its history for the preview's feed. None lets the last one go.
     */
    function onPreview(channelId: string | null): void {
        previewId.value = channelId;
        void shell.value.readPreview(channelId);
    }

    /** Join from Browse's preview; the watch below reads its history again once the join lands. */
    async function onPreviewJoin(channelId: string): Promise<void> {
        await shell.value.rooms.join(channelId);
    }

    // #endregion Event Handlers

    // #region Functions

    /**
     * Add people for a room. Rock keeps a conversation of two as it is, so one never opens there,
     * whatever asks.
     */
    function openAddPeople(channelId: string): void {
        if (shell.value.channels.roomKindOf(channelId) === "person") {
            return;
        }

        shell.value.members.openAdd();
    }

    /**
     * Whether New message, open or under another full view, can be kept as another opens over it. One
     * whose first message is on its way is not: the message carries on alone.
     */
    function canKeepNewMessage(): boolean {
        return (mainView.value === "newdm" || isNewMessageUnder) && shell.value.directMessages.draft?.status !== "starting";
    }

    /**
     * Lets go of the full view, and of New message under it, without moving focus. A first message
     * on its way carries on alone; the people chosen go, and the words stay theirs.
     */
    function leaveMainView(isPreviewHeld: boolean = false): void {
        const isNewMessageOpen = mainView.value === "newdm" || isNewMessageUnder;
        dropMainView(isPreviewHeld);
        isNewMessageUnder = false;
        if (isNewMessageOpen) {
            shell.value.directMessages.close();
        }
    }

    /**
     * Takes the full view away, without moving focus. Open holds Browse's preview to let it go
     * itself, once the room it opens is on screen.
     */
    function dropMainView(isPreviewHeld: boolean = false): void {
        const kind = mainView.value;
        if (!kind) {
            return;
        }

        mainView.value = null;
        mainViewOpener = null;
        if (kind === "directory") {
            if (!isPreviewHeld) {
                onPreview(null);
            }
            shell.value.rooms.closeDirectory();
        }
    }

    /** Opens a mention's thread at the reply over its conversation, with a way back to the inbox. */
    async function openThreadFromMentions(channelId: string, rootId: number, messageId: number): Promise<void> {
        if (channelId !== activeChannelId.value) {
            void shell.value.selectChannel(channelId);
        }
        await landOnReply({ channelId, rootId, messageId }, "activity");
    }

    /**
     * A push's tap, or a link pressed inside chat, brings what it names to the front, even when its
     * conversation is already the one open behind a phone's list: the thread for a reply, else the
     * conversation, landed on its message when one is named, which a phone's panel or a tablet's
     * sheet would cover. A desktop shows a panel beside it, so keeps it.
     */
    function openPlace(channelId: string, rootId: number | null, messageId: number | null): void {
        // Before chat has signed in nothing can be read, so the tap is a link that arrived late: its
        // room is the one the page load opens, and its reply or message, or none for a room's tap,
        // what lands in it, where a link's own are held. The last tap wins.
        if (shell.value.state.phase === "starting") {
            shell.value.relink(channelId);
            linkedReply = rootId !== null ? { channelId, rootId, messageId } : null;
            linkedMessage = rootId === null && messageId !== null ? { channelId, messageId } : null;
            return;
        }

        const isOpenConversation = channelId === activeChannelId.value;
        // A landing opens its conversation itself, naming the message first, so the feed waits for
        // it rather than painting the newest page and then jumping.
        if (rootId === null && messageId !== null) {
            void landInConversation(channelId, messageId);
        }
        else {
            void shell.value.selectChannel(channelId);
        }
        // The conversation open behind the list changes no room, so it comes forward here.
        if (rootId === null && isOpenConversation) {
            showConversation();
        }
        if (rootId !== null) {
            void landOnReply({ channelId, rootId, messageId });
        }
        else if (isPhone.value && panelKind.value === "thread") {
            // Only the open conversation's thread is closed here, so focus never aims at a root
            // in a feed about to be replaced, however late the switch lands; another
            // conversation's arrival closes the thread itself and moves focus.
            if (isOpenConversation) {
                closeThreadDrawer();
            }
        }
        else if (isPhone.value || isPanelSheetOpen.value) {
            closePanel();
        }
    }

    /**
     * Every press in the frame. One can take its own button away, as Try again does, so focus is
     * settled after it as after any change of what the frame shows, and stays put unless it was lost.
     *
     * A link to this chat page pressed inside chat, in a message, a preview's card or the sheet's
     * Open link, opens in place as a tap does, rather than loading chat again in another tab. Only
     * a plain press: one with a modifier key or another button asks the browser for a new tab or
     * window. Only a room on the sidebar, which this person holds: any other is the browser's to
     * open on a fresh page, which answers for a room they may not read the way every link does.
     */
    function onFrameClick(event: MouseEvent): void {
        void scheduleSettle();
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) {
            return;
        }

        const link = event.target instanceof Element ? event.target.closest("a[href]") : null;
        const place = link instanceof HTMLAnchorElement ? linkedPlaceOf(link.href, globalThis.location.href) : null;
        if (!place || !shell.value.channels.rowOf(place.channelId)) {
            return;
        }

        event.preventDefault();
        openPlace(place.channelId, place.rootId, place.messageId);
    }

    /**
     * Waits for the room a link names to open, and answers whether it did. A room this person may
     * not read opens nothing of itself, and the link says its message isn't available, the words a
     * deleted message or a link typed wrong gets, so a link never tells a room they cannot read
     * from one that is not there.
     */
    async function isLinkedRoomOpen(channelId: string): Promise<boolean> {
        const outcome = await shell.value.selectChannel(channelId);
        if (outcome === "refused") {
            dependencies.showNotice(messageMissingNotice);
        }

        return outcome === "opened";
    }

    /**
     * A link's reply opens its thread once its room has opened, as the room's own open goes first
     * for a push's link, so a room this person may not read never shows a drawer, not even one that
     * closes again as the page falls back to another room.
     */
    async function landOnLinkedReply(reply: ReplyLanding): Promise<void> {
        const opening = isLinkedRoomOpen(reply.channelId);
        const isHere = askedHere();
        if (await opening && isHere()) {
            await landOnReply(reply);
        }
    }

    /**
     * Lets go of whatever the column holds: an open thread, and the list it was opened from or the
     * list open. The sidebar is laid over the conversation only for the panel it made room for,
     * so it folds again with that panel, whichever way the panel goes.
     */
    function releasePanel(): void {
        const isPerson = panelKind.value === "person";
        const held = panelKind.value === "person" ? personOrigin.value : panelKind.value;
        const kind = held === "thread" ? threadOrigin.value : held;
        isSidebarOver.value = false;
        leaveThread();
        // The profile in the column is the open profile, so it closes with the column.
        if (isPerson) {
            personOrigin.value = null;
            shell.value.profile.closeCard();
        }
        closeList(kind ? listOf(kind) : null);
    }

    /**
     * Notes where the person is as they ask for something whose answer opens a place. A late answer
     * may only open it while they are still here: they have gone nowhere else in chat, written
     * nothing, as the box keeps focus when its room changes and the rest of a sentence would go to
     * somebody else, asked for no other such place, and have no dialog, sheet or menu open that was
     * not open as they asked.
     *
     * @returns Whether they are still here, read as the answer lands.
     */
    function askedHere(): () => boolean {
        const asked = ++wentOnCount;
        const thread = threadOpenCount;
        const surfaces = openSurfaces();
        return () => asked === wentOnCount && thread === threadOpenCount && openSurfaces().every(surface => surfaces.includes(surface));
    }

    function wentOn(): void {
        wentOnCount++;
    }

    /**
     * Whatever a person presses in a box or an edit, they are about to write there: the clock, a picker, the
     * file chooser or the box itself. What each of them opens needs no telling of its own. Heard on
     * its way down, so a box that asks for a place itself is counted before it asks, and by the
     * browser's own listener: Vue drops a press on a button drawn in the same millisecond once
     * another handler of Vue's has had it.
     */
    function onFrameAct(event: Event): void {
        if (event.target instanceof Element && event.target.closest(".chat-composer, .chat-editor")) {
            wentOn();
        }
    }

    /** What has come into the boxes on screen from outside them, as a message quoted, opened to edit or a file dropped, each by a name of its own. */
    function begunHere(): string[] {
        const { quotes, editing } = shell.value.messageActions.state;
        const queued = shell.value.scheduled.queuedEdit.value;
        const thread = drawnThread.value;
        const places: [string, number?][] = activeChannelId.value ? [[activeChannelId.value]] : [];
        if (thread) {
            places.push([thread.channelId, thread.rootId]);
        }

        return [
            ...editing ? [`edit ${editing.messageId}`] : [],
            ...queued ? [`queued ${queued.post.id}`] : [],
            ...places.flatMap(([channelId, rootId]) => {
                const key = quoteKey(channelId, rootId);
                const tray = shell.value.trayOf(channelId, rootId);
                return [
                    ...quotes[key] ? [`quote ${key} ${quotes[key].id}`] : [],
                    ...tray.files.map(file => file.localId),
                    ...tray.gif ? [tray.gif.id] : []
                ];
            })
        ];
    }

    /** The width under which the block shows one pane at a time: the sidebar and the conversation's least width, as the sheet names them. */
    function phoneWidth(): number {
        return phoneWidthOf(rootElement.value);
    }

    /**
     * The width under which the header is compact: a panel and the conversation's least width, as
     * the sheet names them. The header's full row needs the conversation's least width, and from
     * this width up the block keeps it in every layout: beside the sidebar alone, beside a panel
     * with the sidebar folded, and with all three columns, which the fold width guards. Narrower,
     * a tablet held upright or a phone, the title would be squeezed out by the buttons.
     */
    function compactWidth(): number {
        const root = rootElement.value;
        return root
            ? tokenLength(root, "--chat-w-panel", fallbackPanelPx) + tokenLength(root, "--chat-w-main-min", fallbackMainMinPx)
            : fallbackPanelPx + fallbackMainMinPx;
    }

    /**
     * Closes the panel column. Focus returns to the header button that opened it, or in a
     * compact header, a tablet's or a phone's, to the More button it was chosen from, else the
     * conversation's title.
     */
    function closePanel(returnTo: HTMLElement | null = null): void {
        if (!panelKind.value) {
            return;
        }

        const closed = panelKind.value;
        const isFromMembers = closed === "person" && personOrigin.value === "members";
        endPanel();

        // The details are the title's own, whatever menu they were also offered in.
        if (closed === "details") {
            void askFocus(["header"]);
            return;
        }

        // Search returns to its header button. Widening it replaces the results and their
        // button, so the way back from that search is Activity in the sidebar.
        // A thread or a profile is opened from a message or a list, never from a header button of
        // its own. A profile opened from Members took the list's place, so the row that opened it
        // went with the list and the header's Members button is the way back to it.
        const button: FocusStop | null = isFromMembers ? "members-button" : closed === "thread" || closed === "person" ? null : `${closed}-button`;
        void askFocus([returnTo?.isConnected ? returnTo : null, button, "more", "header"]);
    }

    function notePersonOpener(opener: HTMLElement): void {
        personReturn = opener;
    }

    function openPersonPanel(): void {
        const kind = panelKind.value;
        const origin: PersonOrigin = kind === "members" || kind === "thread" ? kind : kind === "person" ? personOrigin.value : null;
        // Another list gives the profile its place; the members list and a thread stay to go back to.
        if (origin === null && kind !== "person") {
            releasePanel();
        }

        window.clearTimeout(panelClearTimer);
        personOrigin.value = origin;
        panelKind.value = "person";
        shownPanel.value = "person";
        void askFocus(["panel-start"], { within: "panel", preventScroll: true });
    }

    /** Closes the profile, and with it the thread it was opened from, whose own close returns focus to the conversation. */
    function closePersonPanel(): void {
        if (isThreadHeld.value) {
            closeThreadDrawer();
        }
        else {
            closePanel(personReturn);
        }
    }

    async function onPersonBack(): Promise<void> {
        const personAliasGuid = shell.value.profile.state.card?.personAliasGuid ?? "";
        const origin = personOrigin.value;
        personOrigin.value = null;
        shell.value.profile.closeCard();
        if (origin === null) {
            closePanel();
            return;
        }

        panelKind.value = origin;
        shownPanel.value = origin;
        if (origin === "thread") {
            // The drawer is drawn again, at the reply the person was opened from.
            landingReplyId.value = Number(personReturn?.closest<HTMLElement>("[data-reply-id]")?.dataset.replyId) || null;
            await askFocus(["panel-start"], { within: "panel", preventScroll: true, isOnlyLost: true });
            return;
        }
        await askFocus([{ stop: "member", match: `[data-person='${personAliasGuid}']` }, "panel-start"], { within: "panel" });
    }

    /** Closes a list the open conversation no longer has; focus the person put outside the chat stays there. */
    function closeFollowedPanel(): void {
        if (rootElement.value?.contains(document.activeElement)) {
            closePanel();
        }
        else {
            endPanel();
        }
    }

    /** Closes the panel column, which draws what it held while it narrows, without moving focus. */
    function endPanel(): void {
        releasePanel();
        panelKind.value = null;
        finishClosing();
    }

    /**
     * Opens a thread in the drawer. One opened from the conversation replaces whatever the column
     * held; one opened from a list keeps the list to go back to. Its mentions stop lighting the
     * header's dot, as the thread is where they are read. The thread drawn already is where the
     * reader is, so nothing about the column moves and only the page on its way is waited on; a
     * landing it carries is the landing's to make.
     */
    async function openThreadDrawer(channelId: string, rootId: number, origin: ThreadOrigin): Promise<void> {
        // Read before anything moves focus into the drawer: a message's part in the conversation
        // is where the reader was, and the newest one pressed is where they come back to.
        const opener = openerOf(document.activeElement);

        if (panelKind.value === "thread" && shell.value.threads.isOpen(channelId, rootId)) {
            threadOpener = opener ?? threadOpener;
            return shell.value.threads.openThread(channelId, rootId);
        }

        threadOpener = opener;

        if (origin === null && (isListPanel(panelKind.value) || panelKind.value === "person")) {
            releasePanel();
        }
        shell.value.mentions.threadOpened(channelId, rootId);

        threadOpenCount++;
        // A thread opened afresh lands nothing old.
        landingReplyId.value = null;
        window.clearTimeout(panelClearTimer);
        threadOrigin.value = origin;
        threadChannelId = channelId;
        panelKind.value = "thread";
        shownPanel.value = "thread";
        const opened = shell.value.threads.openThread(channelId, rootId);
        // Asked once the thread has changed, since one opened over another changes nothing else, and
        // focus put before that is drawn would go to the reply box of the thread going away.
        // A phone skips the composer, whose keyboard would cover the thread, for the back chevron.
        void askFocus(["composer", "panel-back"], { within: "panel", preventScroll: true });
        await opened;
    }

    /** Lets go of the open thread, which saves where the reader got to, without moving focus. */
    function leaveThread(): void {
        threadOpener = null;
        if (isThreadHeld.value) {
            threadOpenCount++;
            panelKind.value = null;
            void shell.value.threads.closeThread();
        }
    }

    /**
     * Closes the drawer. Focus returns to what in the conversation opened it, else the root's
     * thread pill, else the root message, while the feed shows them, else the conversation's
     * title. The conversation stays where the reader left it: a reply also sent to it can sit a
     * long way below its root, and the focus coming back never scrolls the feed to reach the
     * root, so a root out of view would take focus where the reader cannot see it.
     */
    function closeThreadDrawer(): void {
        const rootId = drawnThread.value?.rootId;
        const opener = threadOpener;
        threadOpener = null;
        releasePanel();
        finishClosing();

        const message = mainElement.value?.querySelector<HTMLElement>(`[data-message-id='${rootId}']`);
        const pill = message ? stopElement({ stop: "thread-summary", within: message }, mainElement.value, {}) : null;
        void askFocus([inFeedView(opener), inFeedView(pill), inFeedView(message), "header"], { within: "main", preventScroll: true });
    }

    /**
     * What in the conversation a press that opens a thread came from: the pressed part of a
     * message's row, or the row itself for its hover bar, which floats over the column from the
     * chat's overlay layer and stands for the message it is on. Null for anything else.
     */
    function openerOf(active: Element | null): HTMLElement | null {
        const main = mainElement.value;
        if (!(active instanceof HTMLElement) || !main) {
            return null;
        }

        if (main.contains(active)) {
            return active.closest("[data-message-id]") ? active : null;
        }

        // The bar's box carries the id of the message it is on. A drawer's rows carry the same mark,
        // so only the box is read: a part of a drawer row is never an opener in the conversation.
        const id = active.closest<HTMLElement>(".chat-box[data-hot-id]")?.dataset.hotId;
        return id ? main.querySelector<HTMLElement>(`[data-message-id='${id}']`) : null;
    }

    /**
     * The element while some of it is inside what the conversation's feed shows, else null, so a
     * focus that never scrolls only lands where the reader can see it.
     */
    function inFeedView(element: HTMLElement | null | undefined): HTMLElement | null {
        const feed = element?.closest<HTMLElement>("[data-chat-scroller]");
        if (!element || !feed) {
            return null;
        }

        const shown = feed.getBoundingClientRect();
        const box = element.getBoundingClientRect();
        return box.bottom >= shown.top && box.top <= shown.bottom ? element : null;
    }

    /** Keeps what the column drew until it has finished narrowing, then lets it go. */
    function finishClosing(): void {
        window.clearTimeout(panelClearTimer);
        panelClearTimer = window.setTimeout(() => {
            shownPanel.value = panelKind.value ? shownPanel.value : null;
        }, panelSlideMs());
    }

    /** How long a pane slides: none for a move drawn at once, or when they ask for reduced motion. */
    function paneSlideMs(): number {
        if (paneMove.value === "cut" || isMotionReduced() || !rootElement.value) {
            return 0;
        }

        return tokenDuration(rootElement.value, "--chat-t-panel", fallbackPaneSlideMs);
    }

    /** How long the panel column takes to close, which its content stays drawn through. */
    function panelSlideMs(): number {
        if (isMotionReduced() || !rootElement.value) {
            return 0;
        }

        return tokenDuration(rootElement.value, "--chat-t-panel", fallbackPaneSlideMs);
    }

    /**
     * The one writer of the phone's panes and how they move. A move the person did not make, the
     * page load's, or one the browser drew itself, is drawn at once.
     */
    function movePanes(next: readonly FramePane[], move: PaneMove = "slide"): void {
        const order = paneOrder.value;
        if (next.length === order.length && next.every((place, at) => place === order[at])) {
            return;
        }

        paneMove.value = move === "cut" || isBrowserBack || shell.value.state.isOpening ? "cut" : "slide";
        paneOrder.value = next;
    }

    /** A result opened in the conversation comes over the results where one pane shows, and Back uncovers them. */
    function showResult(): void {
        if (isPhone.value) {
            movePanes([...paneOrder.value.filter(place => place !== "conversation"), "conversation"]);
        }
    }

    /** Puts the open conversation's pane in front when no pane holds it. */
    function showConversation(): void {
        if (!paneOrder.value.includes("conversation")) {
            movePanes([...paneOrder.value, "conversation"]);
        }
    }

    /** Takes the conversation's pane and what lies over it away, at once: there is no conversation to show. */
    function dropConversation(): void {
        const at = paneOrder.value.indexOf("conversation");
        if (at > 0) {
            movePanes(paneOrder.value.slice(0, at), "cut");
        }
    }

    function screenCount(): number {
        const kind = panelKind.value;
        const isViewInFront = pane.value === "conversation" && !!mainView.value;
        return paneOrder.value.length - 1
            + (isThreadHeld.value && threadOrigin.value !== null ? 1 : 0)
            + (kind === "person" && personOrigin.value !== null ? 1 : 0)
            + (isViewInFront && viewPlace.value === "conversation" ? 1 : 0)
            + (isViewInFront && mainView.value === "directory" && previewId.value ? 1 : 0);
    }

    function backScreens(steps: number, options: { isDrawnByBrowser: boolean }): void {
        isBrowserBack = options.isDrawnByBrowser;
        try {
            for (let step = 0; step < steps && screenCount() > 0; step++) {
                stepBack();
            }
        }
        finally {
            isBrowserBack = false;
        }
    }

    /** Closes the top screen by its own owner, which puts focus where its own Back does. */
    function stepBack(): void {
        const kind = panelKind.value;
        if (pane.value === "conversation") {
            if (mainView.value === "directory" && previewId.value) {
                onPreview(null);
            }
            else if (mainView.value && viewPlace.value === "conversation") {
                closeMainView();
            }
            else {
                void onBack();
            }
        }
        else if (pane.value === "panel") {
            if (kind === "person") {
                void (personOrigin.value ? onPersonBack() : closePersonPanel());
            }
            else if (kind === "thread") {
                void (threadOrigin.value ? onThreadBack() : closeThreadDrawer());
            }
            else {
                closePanel();
            }
        }
    }

    /** The row the list in the column marks as the one opened: the inbox's or Search's. */
    function currentRow(): FocusTarget {
        return { stop: shownList.value === "search" ? "search-row" : "mentions-row", match: "[aria-current='true']" };
    }

    /** The sidebar's row of the open conversation, as a place for focus. */
    function activeRow(): FocusTarget {
        return activeChannelId.value ? { stop: "row", match: `[data-channel-id='${activeChannelId.value}']` } : null;
    }


    // #endregion Functions

    // #region Watchers

    watch(rootElement, (now, was) => {
        for (const type of ["click", "keydown"]) {
            was?.removeEventListener(type, onFrameAct, true);
            now?.addEventListener(type, onFrameAct, true);
        }
    }, { immediate: true, flush: "sync" });

    // What comes into a box from outside it begins a message with no press there: the next words go
    // with it. Only what comes counts, as what goes was sent or let go.
    watch(begunHere, (now, was) => {
        if (now.some(item => !was.includes(item))) {
            wentOn();
        }
    }, { flush: "sync" });

    // At each change rather than after a draw, so a place left and come back to is still a move.
    watch([shell, activeChannelId, () => shell.value.state.conversationChoice, mainView, previewId, panelKind, paneOrder], wentOn, { flush: "sync" });

    // A pane coming into view is reachable at once; one leaving is hidden after it has slid away.
    watch([isSidebarHidden, isConversationHidden, isPanelHidden], () => {
        window.clearTimeout(paneGoneTimer);
        isSidebarGone.value &&= isSidebarHidden.value;
        isConversationGone.value &&= isConversationHidden.value;
        isPanelGone.value &&= isPanelHidden.value;

        const finish = (): void => {
            isSidebarGone.value = isSidebarHidden.value;
            isConversationGone.value = isConversationHidden.value;
            isPanelGone.value = isPanelHidden.value;
        };

        const slideMs = paneSlideMs();
        if (slideMs === 0) {
            finish();
        }
        else {
            paneGoneTimer = window.setTimeout(finish, slideMs);
        }
    });

    // The shell cannot see the panes, yet the push worker's asks, the feed's and the thread's seen
    // reports and the sidebar's open row all turn on them: a thread is out of view unless the
    // panel shows it, a phone shows only one pane, and the welcome guide covers them all.
    watchEffect(() => {
        const isCovered = dependencies.isCovered?.value ?? false;
        shell.value.state.hiddenPanes = {
            // a full view covers the conversation wherever it is drawn
            conversation: isCovered || isConversationHidden.value || !!mainView.value,
            thread: isCovered || isPanelHidden.value || panelKind.value !== "thread"
        };
    });

    // A conversation chosen from a row, a push or a first message comes forward on a phone
    // and takes the place of a full view; its own thread opened with it
    // stays in front. None left takes the conversation's pane away. A New message draft is drawn
    // inside its view, so it coming or going changes nothing here.
    watch([activeChannelId, () => shell.value.state.conversationChoice], ([channelId, choice], [, previous]) => {
        // A full view stays in front while the room behind it closes or is replaced without a choice.
        if (mainView.value && choice === previous) {
            return;
        }
        if (choice !== previous && choice?.position === "newest") {
            landings.leaveWindow(choice.channelId);
        }
        leaveMainView();
        if (!channelId) {
            dropConversation();
            return;
        }

        const isOwnThread = pane.value === "panel" && panelKind.value === "thread" && threadChannelId === channelId;
        if (!isOwnThread) {
            showConversation();
        }
    });

    /**
     * Whether the person has begun something in the conversation they sent to: a panel opened, words,
     * a quote or a file in a box, or a field, dialog or menu they are in. Its own empty box, where a
     * send leaves them, is nothing begun.
     */
    function hasBegunIn(channelId: string): boolean {
        const tray = shell.value.trayOf(channelId);
        const active = document.activeElement;
        return !!panelKind.value || (dependencies.unsentBoxes?.value ?? 0) > 0
            || !!shell.value.messageActions.state.quotes[quoteKey(channelId)] || tray.files.length > 0 || !!tray.gif
            || !!active?.closest("input, textarea, [contenteditable='true'], [role='dialog'], [role='menu']") && !active.closest("[data-focus-stop='composer']");
    }

    // A message whose conversation holds others by now is back in New message, which opens over that
    // conversation while the person still looks at it and has begun nothing there. It never moves them
    // from elsewhere, nor takes the words they are typing.
    watch(() => shell.value.directMessages.returned, returned => {
        if (!returned) {
            return;
        }
        if (returned.channelId.toLowerCase() === activeChannelId.value?.toLowerCase() && !mainView.value && !isConversationHidden.value && !hasBegunIn(activeChannelId.value)) {
            void openMainView("newdm", returned.people);
        }
        else {
            shell.value.directMessages.tellReturned();
        }
    });

    // The page load that settles with no room open, a link refused or nothing to open, leaves the
    // list in front of the conversation its first paint drew.
    watch(() => shell.value.state.phase !== "starting" && !shell.value.state.isOpening, isSettled => {
        if (isSettled && !activeChannelId.value && !mainView.value) {
            dropConversation();
        }
    });

    // The panel's pane follows the column, before anything draws: a closed column takes it away,
    // Activity is opened over the list, and any other panel goes over the conversation, taking the
    // place of a panel under it. A thread or profile opened from the
    // list in front is a step inside its pane.
    watch(panelKind, kind => {
        const without = paneOrder.value.filter(place => place !== "panel");
        if (!kind) {
            movePanes(without);
            return;
        }

        const isStepInside = pane.value === "panel" && ((kind === "thread" && threadOrigin.value !== null) || (kind === "person" && personOrigin.value !== null));
        if (isStepInside) {
            return;
        }

        if (kind === "activity") {
            movePanes(["list", "panel"]);
            return;
        }

        const under: FramePane[] = without.includes("conversation") || !activeChannelId.value ? [...without] : [...without, "conversation"];
        movePanes([...under, "panel"]);
    }, { flush: "sync" });

    // The profile in the column is the open card's person, so it follows the card: a card let go
    // of, by another room, a read that failed or a person the platform does not list, ends the
    // column, and with it the members list it was opened from; a thread under it shows again, while
    // its conversation is open. One rule for every way a card goes, so nothing leaves the column
    // standing empty.
    watch(() => shell.value.profile.state.card, card => {
        if (card || panelKind.value !== "person") {
            return;
        }
        if (isThreadHeld.value && threadChannelId === activeChannelId.value) {
            void onPersonBack();
        }
        else {
            closePanel(personReturn);
        }
    });

    // A join of the previewed room that lands, at once or once a pending join is taken, reads its
    // history again, since the room's topic is not the one joined: the door's line, and what a
    // member may read, come with it. Moving the preview to a room joined earlier reads nothing more.
    watch(() => ({ channelId: previewId.value, kind: previewId.value ? shell.value.rooms.joinOf(previewId.value).kind : null }), (now, was) => {
        if (now.channelId && now.channelId === was.channelId && now.kind === "joined" && was.kind !== "joined") {
            void shell.value.readPreview(now.channelId);
        }
    });

    // The drawer keeps the thread it last drew, so a closing drawer still has its content.
    watch(() => shell.value.threads.state.thread, thread => {
        if (thread) {
            drawnThread.value = thread;
        }
    });

    // A link to a reply opens its thread, and a link to a message lands on it in its conversation,
    // once the conversation it names is the first to open, as the page load puts it on screen
    // before its history answers; a person who chose another first drops it. Past the pages a
    // reply's landing fetches the landing says the reply is too far back, and a room the person may
    // not read says the message isn't available. Made before the watch below, which would
    // otherwise close the thread this opens.
    watch(activeChannelId, channelId => {
        const reply = linkedReply;
        const message = linkedMessage;
        if ((!reply && !message) || !channelId) {
            return;
        }

        linkedReply = null;
        linkedMessage = null;
        if (reply?.channelId === channelId) {
            void landOnLinkedReply(reply);
        }
        else if (message?.channelId === channelId) {
            // The landing names its message before the room's history answers, so the feed keeps
            // its skeleton until it lands; it says itself when the conversation has no such message.
            void landInConversation(channelId, message.messageId);
            void isLinkedRoomOpen(channelId);
        }
    });

    // A thread belongs to its own conversation, so another conversation closes it. A
    // thread opened from the list switches to its conversation first, which keeps it open.
    watch(activeChannelId, channelId => {
        if (isThreadHeld.value && channelId !== threadChannelId) {
            leaveThread();
            finishClosing();
        }
    });

    // The threads list, the roster, the pinned list and the details are the open conversation's, so
    // each follows it, re-pointing at the conversation now open; a draft has none, and a room known to
    // have no faces to show no roster, so they close there, as the header offers them. A
    // conversation's Search closes with no conversation shown too (it re-runs in the next one
    // itself), so it never reads as a room with no name. A room
    // whose facts are still on their way keeps the roster until they land. Activity spans every
    // conversation, so it stays as it is. Details a conversation was left from are done with, so
    // they never follow to the one a leave opens, whose own Leave would stand under the pointer;
    // focus is that conversation's.
    watch(activeChannelId, (channelId, previous) => {
        const kind = panelKind.value;
        if (kind === "details" && (!channelId || !previous || ["leaving", "left"].includes(shell.value.rooms.leaveOf(previous).kind))) {
            endPanel();
            return;
        }

        if (kind === "search" && !channelId) {
            closeFollowedPanel();
            return;
        }

        if (!isConversationList(kind)) {
            return;
        }

        if (!channelId || (kind === "members" && isFaceless.value)) {
            closeFollowedPanel();
            return;
        }

        void openList(kind);
    });

    // The roster also closes in the room it shows once its faces go, as the reader leaves or the
    // room keeps its list to its leaders, or once a room it followed into has its facts land with
    // none. A group that drops to two as the reader removes someone keeps its list open on the
    // people left, since that is where the reader is. Read only while the roster is open, so the
    // room's facts are not asked for otherwise.
    watch(() => panelKind.value === "members" && !!activeChannelId.value && rooms.activeKind.value !== "person" && isFaceless.value, isWithdrawn => {
        if (isWithdrawn) {
            closeFollowedPanel();
        }
    });

    // Activity's results take its tabs' place and give it back while Activity stays open, so the
    // tab's list is let go as they show and opened again as the field is cleared, the same visit a
    // tab chosen makes. Activity opened or returned to already holds what it shows.
    watch(() => panelKind.value === "activity" ? listOf("activity") : null, list => {
        if (list) {
            void showList(list);
        }
    });

    // Focus is settled after every change of what the frame shows, the conversation included: a
    // closing drawer or a list read afresh for another conversation takes focus away with it.
    watch([pane, sidebarFold, mainView, panelKind, shownList, () => drawnThread.value?.rootId, activeChannelId, isMainRevealed], () => void scheduleSettle());

    // Laid over the conversation, the sidebar is on the Escape stack until it folds or takes its
    // column back; the shade the frame draws under it answers a press.
    watch(() => sidebarFold.value === "over", isOver => {
        if (isOver) {
            pushEscapeLayer(sidebarLayer);
        }
        else {
            pullEscapeLayer(sidebarLayer);
        }
    });

    // #endregion Watchers

    onBeforeUnmount(() => {
        wentOn();
        window.clearTimeout(paneGoneTimer);
        window.clearTimeout(panelClearTimer);
        pullEscapeLayer(sidebarLayer);
    });

    return {
        isPhone,
        isCompact,
        paneOrder,
        paneMove,
        pane,
        screenCount,
        backScreens,
        stepBack,
        askFocus,
        returnFocus,
        askedHere,
        wentOn,
        isSidebarHidden,
        isSidebarInert,
        isMainInert,
        isPanelHidden,
        isConversationHidden,
        isPanelInert,
        isSidebarGone,
        isConversationGone,
        visits,
        isPanelGone,
        goneStyle,
        panelKind,
        mainView,
        previewId,
        shownPanel,
        activityTab,
        shownList,
        isActivitySearch,
        sidebarFold,
        isPanelOver,
        threadMaxWidth,
        isShadeShown,
        onShade,
        isMembersOffered,
        panelElement,
        sidebarElement,
        mainElement,
        mainViewElement,
        drawnThread,
        threadOrigin,
        personOrigin,
        rooms,
        onResize,
        onFocusIn,
        onFocusOut,
        onSelect,
        onBack,
        onListPanel,
        openSearch,
        openActivitySearch,
        openScheduled: () => openPanel("activity", "scheduled"),
        onActivityTab,
        onPanelLeave,
        onSidebarOver,
        onSidebarAway,
        onThreadsTab,
        openThreadFromList,
        onOpenThread,
        onThreadBack,
        onMentionOpen,
        openThreadFromMentions,
        openPlace,
        onFrameClick,
        openThreadDrawer,
        closeThreadDrawer,
        closePanel,
        notePersonOpener,
        openPersonPanel,
        closePersonPanel,
        onPersonBack,
        openMainView,
        closeMainView,
        openFromMainView,
        onPreview,
        onPreviewJoin,
        openAddPeople,
        threadOpenCount: () => threadOpenCount,
        focusStop,
        ...landings,
        ...membersPanelViews(shell, rooms, dependencies.campuses),
        ...threadsPanelWiring(shell, activeChannelId, drawnThread, dependencies.showNotice),
        ...pinsPanelWiring(shell, isPhone, landings.landInConversation, endPanel),
        ...searchPanelWiring(shell, activeChannelId, {
            isHeld: () => panelKind.value === "search" || (isThreadHeld.value && threadOrigin.value === "search"),
            origin: () => panelKind.value === "activity" ? "activity" : "search",
            landOnReply,
            landInConversation: landings.landInConversation,
            showResult,
            showNotice: dependencies.showNotice
        })
    };
}
