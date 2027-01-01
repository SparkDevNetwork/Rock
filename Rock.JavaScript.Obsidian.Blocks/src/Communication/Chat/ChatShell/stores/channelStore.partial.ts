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
// The sidebar. Only this store writes it: the rows arrive whole from the platform's sidebar
// call, and after that they change only through the person's own signals and their own saves.
//
// The person's topic carries a short signal the first time a channel gets something they have
// not read, and never again until they read it. A signal for a channel the sidebar does not
// hold, a hidden channel coming back or one they were just added to, reloads the sidebar, since
// the signal carries no name to draw a row with.
//
// A mention, unlike that signal, arrives for every message that names the person, so the row's
// @ count keeps rising while they stay behind.
//
// A room past 100 members rings a bell instead, once a window, naming every writer it covers and
// each @all message: the row bolds by the same rule a small room's signal follows, from the
// writers, and each @all is counted once.
//
// One rule for every room, the one on screen included: a message counts as read only once it has
// been on the person's screen. The row keeps the platform's unread and mentions until a read moves
// its position, a save's answer, another device's or tab's read, or the open room's own read of
// what the feed showed, which reaches the store by the same route as another tab's. The sidebar
// and the app's icon leave the open room out while it is open, so it is drawn plain meanwhile.
//
// A channel follows the time of its latest post. A direct message also carries a preview,
// kept current on the sender's own devices too.
//
// A direct message is begun by its first message, so the platform's sidebar lists one only once
// a message is written in it. The conversation the person is starting is open before that, so its
// stand-in row is held for the header and the composer to draw from but not listed; its first
// message ends the stand-in, and the row is listed in that message's place, at the top.
//
// The person's own star, hide and notify mode show on the row the moment they are chosen. Hidden is
// only a mark on the row: the rows listed leave it out, all but the conversation on screen, since
// the person is still in it, and whatever offers or counts the person's conversations reads those.
// Only a list drops a row, and never one the person changed since that list was asked for, which
// it may be older than: the row stays with the choice, so a refusal or another choice still has it,
// and once the choice is settled the list is read again for what the platform holds of the room.
//
// With Unread on top, the person's own choice, the rows unread come first, the sidebar drawing
// them as a section of their own. The room open stays in its section:
// one opened while unread is held among them, read, until another opens.
import { computed, reactive } from "vue";
import { personName } from "../ui/face.partial";
import { ChannelMentionEvent, ChannelReadEvent, ChannelUnreadEvent, ChatBadge, ChatPerson, DmPreviewEvent, MarkReadResult, RoomKind, RoomRangEvent, SidebarRow, UnreadMention } from "../types.partial";

/** The most unread mentions a sidebar answer lists, the newest first, as the platform's chat_unread_mentions caps them. */
const listedMentionsMax = 20;

/** What the store reaches outside itself. */
export type ChannelStoreDependencies = {
    /** Fetches the sidebar again and hands it to setSidebar. */
    reloadSidebar: () => void;

    /** Fetches the first sidebar again after it failed, going on with whatever waited on it. */
    retryFirstLoad: () => void;

    /**
     * A room's kind from its own facts, for a room opened from outside the list, which has no
     * row; asked only after the rows. Null where its facts are not held.
     */
    factsKindOf?: (channelId: string) => RoomKind | null;

    /**
     * A room not open here was marked unread, on this device or another: the timeline held for it,
     * if any, takes the platform's line, position and count now, so its next open does not step.
     */
    markHeldTimeline?: (channelId: string, firstUnreadId: number, cursor: number, unreadCount: number, through: number | null) => void;

    /** The reader's primary alias, which a ring's writers are named by; without it no writer is the reader. */
    personAliasGuid?: string;

    /** A delayed notification can outlive the message it names. */
    isWithdrawn?: (messageId: number) => boolean;

    /** Whether the reader blocked a person, whose messages are no news to them; none without it. */
    isBlocked?: (personAliasGuid: string) => boolean;
};

/** The sidebar a shell holds. */
export type ChannelStore = {
    /** The rows in the platform's order, every room the store holds. */
    rows: SidebarRow[];

    /** A room's row, where the sidebar holds it: the one way any module finds it. */
    rowOf: (channelId: string) => SidebarRow | undefined;

    /**
     * What kind of room a channel is, for every place that words or draws by it: the row first,
     * which every room in the list has, then the room's own facts for one opened outside the list.
     */
    roomKindOf: (channelId: string) => RoomKind | null;

    /** The rows the sidebar lists, in the same order: all but the stand-in of a direct message not yet written in. */
    listed: SidebarRow[];

    /**
     * Where the first sidebar stands: on its way, arrived, or failed. Until it has arrived, no rows
     * says nothing about whether the person has conversations, and a previewed room's row may be
     * all the rows hold. Once arrived it stays so through every reload after it.
     */
    loadState: SidebarLoadState;

    /**
     * Whether the first sidebar has answered, with its rows or one of our codes the list told.
     * Once true it stays so, though the list's Try again sets it loading again: the first load
     * has ended, so an outage that read meets is one over what is drawn, not the first load's.
     */
    hasLanded: boolean;

    /** The channel on screen, or null. */
    activeChannelId: string | null;

    /** The church's chat badges, in the order the bootstrap lists them. */
    pointsEnabled: boolean;
    badges: ChatBadge[];

    /** Whether the person keeps the rows unread first, Unread on top; off until their settings say so. */
    isUnreadFirst: boolean;

    /**
     * The room open that was unread as it opened, held among the unread rows while it stays open
     * and is read; null for none. It goes back to its place once another room opens.
     */
    heldUnreadId: string | null;

    /** Turns Unread on top on or off, the rows ordered by it at once. */
    setUnreadFirst: (isOn: boolean) => void;

    /**
     * The room on screen without a sidebar row of its own, whose stand-in row the rows hold; or
     * null. A channel the person is not in is drawn last in the list; a direct message the
     * platform does not list yet, since nothing is written in it, is not drawn at all.
     */
    previewChannelId: string | null;

    /**
     * Replaces every row with a fresh sidebar. A previewed room's row is kept after them, unless
     * the fresh sidebar holds the room itself, which ends the preview. The unread mentions the same
     * answer lists say which messages its counts already hold. `chosen` is what the person chose in
     * a room since the read was asked, or is still saving: it stands over the fresh row, and keeps
     * the row of a room the fresh sidebar leaves out.
     */
    setSidebar: (rows: SidebarRow[], mentions?: Pick<UnreadMention, "message_id">[], chosen?: ReadonlyMap<string, RowPrefs>) => void;

    /**
     * Shows a room the person is previewing as a row after the others, or takes the row away with
     * null. A room the sidebar already holds is never previewed.
     */
    setPreview: (row: SidebarRow | null) => void;

    /** A sidebar read failed; only the first sidebar's failure is the list's to show, a later one keeps the rows. */
    setLoadFailed: () => void;

    /** Reads the first sidebar again after it failed, loading once more meanwhile. */
    retryLoad: () => void;

    /**
     * The first sidebar's landing, by whichever read brings it: its rows once arrived, or null
     * once it failed with one of our codes, which the list's own line tells. Answers at once when
     * either has happened already; a failure the connection may have caused keeps it waiting.
     * It follows the read loading now, not hasLanded: the page load the list's Try again starts
     * waits for that read's rows, not the failure before it.
     */
    landed: () => Promise<SidebarRow[] | null>;

    /** Replaces the church's badges with the ones a fresh bootstrap listed. */
    setBadges: (badges: ChatBadge[]) => void;

    /** Sets the channel on screen. */
    setActive: (channelId: string | null) => void;

    /**
     * An event on the person's own topic; applied again when a sidebar reload that was in flight as
     * it arrived has since landed.
     */
    applyPersonalEvent: (event: string, payload: unknown, receivedAt?: string) => void;

    /** A confirmed post or the known predecessor of a withdrawn post. */
    applyChannelLast: (channelId: string, last: ChannelLast | null, withdrawnId?: number) => void;

    /** Install a sidebar and replay its journal with one final sort. */
    batchRows: (apply: () => void) => void;

    /**
     * A save of the read position came back. `sentAt` is what `saveSent` answered as the save set
     * out: an answer that disagrees with a signal which came since then has the sidebar read again.
     * Without it, a newer pointer the row holds is always kept.
     */
    applyMarkRead: (channelId: string, result: MarkReadResult, sentAt?: number) => void;

    /**
     * Many saves' answers at once, as Mark all as read clears its rows and then settles the rooms
     * the platform moved: each applied by a single save's rule, and whatever the list as a whole is
     * worked out by, worked out once after them, never once a room.
     */
    applyMarkReads: (saves: ReadSave[], sentAt?: number) => void;

    /**
     * Ends the hold of the room open among the unread, as Mark all as read asks every row to its
     * place: the hold keeps a row from moving under the pointer, and this move is the person's own
     * ask. The row takes its place at the list's next sort, which the caller's clear runs, so the
     * list moves once.
     */
    endUnreadHold: () => void;

    /** A save of the read position is setting out; the answer to hand back with its result. */
    saveSent: () => number;

    /** The person's own star, hide or notify mode on a room, shown at once and sorted as the platform sorts. */
    applyPrefs: (channelId: string, changes: RowPrefs) => void;

    /**
     * Nothing the person chose in a room is still being saved: where a sidebar left the room out
     * meanwhile and it is listed all the same, the sidebar is read again, which now answers for it.
     */
    prefsSettled: (channelId: string) => void;

    /**
     * What a refused send learned about whether the room takes posts, written into the row's own
     * posting fields the sidebar read owns, so the composer answers it at once and the next read
     * replaces it.
     */
    applyPosting: (channelId: string, posting: Pick<SidebarRow, "can_post" | "can_post_code" | "can_post_reason">) => void;
};

/** Only the facts the sidebar needs from a channel message; byRock, as a row says it, where Rock may have posted it in the reader's name. */
export type ChannelLast = { id: number, at: string, isOwn: boolean, byRock?: boolean };

/** A signal names the message but only gives us a receipt time, estimated on the server clock. */
type ChannelSignal = { id: number, receivedAt?: string, isOwn: boolean, isNews: boolean, byRock?: boolean };

/** Where the first sidebar stands. */
export type SidebarLoadState = "loading" | "loaded" | "failed";

/** One room's save answer, as many are handed to the sidebar at once. */
export type ReadSave = {
    channelId: string;
    result: MarkReadResult;
};

/**
 * What the sidebar draws a row by besides the row: the room open, whether it is out of the
 * person's view while it stays open, and whether its visit holds a position marked unread.
 */
export type RowView = {
    activeChannelId: string | null;
    isActiveHidden: boolean;
    isActiveHeld: boolean;
};

/**
 * Whether a row is drawn unread, bold, with its badge or dot: the one rule the sidebar draws by
 * and Mark all as read counts and sends by, so its count is what the person sees. The room being
 * read shows unread only while its visit holds a position marked unread, a fact of the visit,
 * never of the stored flag; one open but covered draws by what it holds, as any room not on
 * screen does; a room the person has not joined has no reading of theirs to be behind.
 *
 * @param row The row.
 * @param view The room open, and how.
 *
 * @returns True when the row is drawn unread.
 */
export function isShownUnread(row: SidebarRow, view: RowView): boolean {
    const isBeingRead = row.channel_id === view.activeChannelId && !view.isActiveHidden;
    return row.is_member && (isBeingRead ? view.isActiveHeld : row.is_unread);
}

/**
 * The mentions a row's badge counts. Only a channel counts them: a direct message is addressed to
 * the person, so its bold and its dot already say it. An @all names the reader as surely as their
 * name does, so the badge counts both; the app's icon counts by name alone. The room being read
 * counts none, unless its visit holds a position marked unread.
 *
 * @param row The row.
 * @param view The room open, and how.
 *
 * @returns The count the badge draws, 0 for none.
 */
export function mentionsShown(row: SidebarRow, view: RowView): number {
    const isBeingRead = row.channel_id === view.activeChannelId && !view.isActiveHidden;
    return row.room_kind !== "channel" || (isBeingRead && !view.isActiveHeld) ? 0 : row.mention_count + row.all_mention_count;
}

/**
 * Whether a channel still has something unread after a save: the platform's last message is
 * above the position it stored. This keeps the bold in step with the platform when a message
 * landed as the person left. A rule of the row, so the store that holds the rows owns it.
 *
 * @param result What the save returned.
 *
 * @returns True when the channel should show as unread.
 */
export function isUnreadAfterSave(result: MarkReadResult): boolean {
    if (result.last_message_id === null) {
        return false;
    }

    return result.read_cursor === null || result.last_message_id > result.read_cursor;
}

/**
 * Whether a row is placed among the unread ones under Unread on top: the order the store keeps and
 * the section the sidebar draws, by one rule. A row not open is there while it is unread, a mark of
 * it unread included; the room open is there only when it was unread as it opened, so a message it
 * shows as it comes, or a mark of it unread, waits for the next room switch.
 *
 * @param row The row.
 * @param activeChannelId The room open, or null.
 * @param heldUnreadId The room open that was unread as it opened, or null.
 *
 * @returns True when the row is placed among the unread.
 */
export function isUnreadPlaced(row: SidebarRow, activeChannelId: string | null, heldUnreadId: string | null): boolean {
    return row.is_member && (row.channel_id === activeChannelId ? row.channel_id === heldUnreadId : row.is_unread);
}

/** What the person's own settings change on a row. */
export type RowPrefs = Partial<Pick<SidebarRow, "is_favorite" | "hidden" | "notify_mode">>;

/**
 * Whether the row's last message is one the reader typed. Their send never moves their read
 * position, so without this their own last message would bold the row; a post Rock made in
 * their name reads "You: " but is still news to them, as the platform's sidebar holds. The bold
 * and the sidebar's glow both read it, so they never disagree on what is news.
 *
 * @param row The row, or the parts of it this reads.
 *
 * @returns True when the reader typed the row's last message.
 */
export function isTypedByReader(row: Pick<SidebarRow, "last_message_is_own" | "last_message_posted_by_rock">): boolean {
    return row.last_message_is_own && !row.last_message_posted_by_rock;
}

/**
 * Whether a row is read because its last message is the reader's own: typed by them, and not
 * marked unread since, which the platform's sidebar lets beat the own-last rule, since marking
 * unread above one's own reply is the commonest mark.
 *
 * @param row The row.
 *
 * @returns True when the own-last rule leaves the row read.
 */
export function isReadByOwnLast(row: Pick<SidebarRow, "last_message_is_own" | "last_message_posted_by_rock" | "is_marked_unread">): boolean {
    return isTypedByReader(row) && row.is_marked_unread !== true;
}

/**
 * Creates the sidebar store.
 *
 * @param dependencies What the store reaches outside itself.
 *
 * @returns The store.
 */
export function createChannelStore(dependencies: ChannelStoreDependencies): ChannelStore {
    const store = reactive({
        rows: [] as SidebarRow[],
        listed: computed((): SidebarRow[] => store.rows.filter(row => (row.channel_id !== store.previewChannelId || row.room_kind === "channel")
            && (!row.hidden || row.channel_id === store.activeChannelId))),
        loadState: "loading" as SidebarLoadState,
        hasLanded: false,
        activeChannelId: null as string | null,
        previewChannelId: null as string | null,
        pointsEnabled: false,
        badges: [] as ChatBadge[],
        isUnreadFirst: false,
        heldUnreadId: null as string | null
    });

    /** The rooms kept over the latest sidebar, which left them out, for what the person chose in them. */
    let keptOver = new Set<string>();

    // Whatever waits for the first sidebar's landing, answered as it lands or fails with our code.
    let landings: Array<(rows: SidebarRow[] | null) => void> = [];

    /** Answers every wait for the first sidebar's landing. */
    function answerLandings(rows: SidebarRow[] | null): void {
        const waiting = landings;
        landings = [];
        waiting.forEach(answer => answer(rows));
    }

    /**
     * A room opened from Browse channels or a link has no row in the platform's sidebar until the
     * person joins it, so a stand-in is kept here and put back after every fresh sidebar, which
     * may have been read before the room was opened.
     */
    function setPreview(row: SidebarRow | null): void {
        const previous = store.previewChannelId;
        const others = previous ? store.rows.filter(r => r.channel_id !== previous) : store.rows;
        if (!row || others.some(r => r.channel_id === row.channel_id)) {
            store.previewChannelId = null;
            store.rows = others;
            return;
        }

        store.previewChannelId = row.channel_id;
        store.rows = [...others, row];
    }

    // The messages whose mentions the latest sidebar answer counted, as it lists them. An answer that
    // holds a message may not hold its mention, which an edit can add, and one that counted a mention
    // may land before the mention's own signal, so only the list tells. A full list leaves out older
    // mentions, so one below its oldest is taken as counted, in a room the answer counted any in. Plain
    // sets, since nothing draws them.
    let answerMentions = new Set<number>();
    let answerMentionsFrom = 0;
    let answerMentionRooms = new Set<string>();

    /** Whether the latest sidebar answer's counts already hold a message's mention. */
    function isInAnswer(channelId: string, messageId: number): boolean {
        return answerMentions.has(messageId) || (messageId < answerMentionsFrom && answerMentionRooms.has(channelId));
    }

    // When each row's pointer was last moved by a signal or a fresh sidebar, as a count of those
    // moves, so a save's answer can tell a message that reached the row after the save set out
    // from one it was sent knowing of; a plain map, since nothing draws it.
    let moves = 0;
    const movedAt = new Map<string, number>();
    // What the platform's latest signal said of each room's read state, and when by the same count,
    // so a save's answer can tell whether one that came while it was out agrees with it.
    const stated = new Map<string, { at: number, cursor: number | null, isMark: boolean, isNumbered: boolean }>();

    // The mentions each row counted live since its last fresh sidebar or mark, by message, so a
    // read short of the newest drops those it passed; the platform's own counts name no message,
    // and wait for the next save to the newest or sidebar read. A plain map, since nothing draws it.
    const openRoomAll = new Set<number>();
    let liveMentions = new Map<string, Array<{ id: number, isAll: boolean, at: number }>>();

    /** The row of a channel, if the sidebar holds it. */
    function find(channelId: string): SidebarRow | undefined {
        return store.rows.find(row => row.channel_id === channelId);
    }

    /** Drops the live-counted mentions a read position has passed or whose message is gone, taking each from its count. */
    function dropMentionsDone(row: SidebarRow): void {
        const counted = liveMentions.get(row.channel_id);
        if (!counted) {
            return;
        }

        const cursor = row.read_cursor ?? 0;
        const isDone = (mention: { id: number }): boolean => mention.id <= cursor || dependencies.isWithdrawn?.(mention.id) === true;
        for (const mention of counted.filter(isDone)) {
            if (mention.isAll) {
                row.all_mention_count = Math.max(0, row.all_mention_count - 1);
            }
            else {
                row.mention_count = Math.max(0, row.mention_count - 1);
            }
        }
        liveMentions.set(row.channel_id, counted.filter(m => !isDone(m)));
    }

    /** A row with nothing unread counts only these: a mention can precede the bell that advances the newest id. */
    function countOnly(row: SidebarRow, later: Array<{ id: number, isAll: boolean, at: number }>): void {
        liveMentions.set(row.channel_id, later);
        row.all_mention_count = later.filter(m => m.isAll).length;
        row.mention_count = later.length - row.all_mention_count;
    }

    /**
     * A message newer than the hide brings a hidden room back, as the platform's sidebar reads its
     * hide, so a row kept while it was open stays once another opens.
     */
    function unhideOnNew(row: SidebarRow | undefined): void {
        if (row?.hidden) {
            row.hidden = false;
        }
    }

    // A personal signal or a bell has no posting time. Use its first receipt until the room's
    // copy, the send answer or a fresh sidebar supplies the time. Imports can pin ids, so an
    // id compares messages in one room only, never the times of two rooms.
    const needsTime = new WeakSet<SidebarRow>();

    /** The one place a channel's newest visible post moves its row. Only a withdrawal
     * can move the pointer back, and only an exact time can correct an estimate. */
    function setChannelLast(row: SidebarRow, last: ChannelLast | ChannelSignal | null, withdrawnId?: number): void {
        if (row.room_kind !== "channel" || row.channel_id === store.previewChannelId) {
            return;
        }
        if (withdrawnId !== undefined) {
            if (row.last_message_id !== withdrawnId) {
                return;
            }
        }
        else {
            if (!last || dependencies.isWithdrawn?.(last.id) || (row.last_message_id !== null && last.id < row.last_message_id)) {
                return;
            }
            if (last.id === row.last_message_id) {
                if ("at" in last && needsTime.delete(row)) {
                    row.last_message_at = last.at;
                    sortRows();
                }
                else if ("isNews" in last && last.isNews && row.is_member && !row.is_unread && isUnreadAfterSave(row)) {
                    row.is_unread = true;
                    sortUnreadFirst();
                }
                return;
            }
            unhideOnNew(row);
        }

        row.last_message_id = last?.id ?? null;
        row.last_message_is_own = last?.isOwn ?? false;
        if (last && "isNews" in last) {
            row.last_message_posted_by_rock = last.byRock === true;
            needsTime.add(row);
            if (last.receivedAt && (!row.last_message_at || Date.parse(last.receivedAt) > Date.parse(row.last_message_at))) {
                row.last_message_at = last.receivedAt;
            }
            // A bell can cover several authors, even when the newest is the reader.
            if (last.isNews && row.is_member && isUnreadAfterSave(row)) {
                row.is_unread = true;
            }
        }
        else {
            needsTime.delete(row);
            row.last_message_posted_by_rock = last?.byRock === true;
            row.last_message_at = last?.at ?? null;
            row.is_unread = row.is_member && !isReadByOwnLast(row) && isUnreadAfterSave(row);
        }
        if (withdrawnId !== undefined) {
            // what named the person in it goes with it, counted here or by the list's own read
            dropMentionsDone(row);
            if (!isUnreadAfterSave(row)) {
                countOnly(row, (liveMentions.get(row.channel_id) ?? []).filter(m => m.id > withdrawnId));
            }
        }
        movedAt.set(row.channel_id, ++moves);
        sortRows();
    }

    /** A signal that a channel has something the person has not read. */
    function applyUnread(payload: unknown, receivedAt?: string): void {
        const signal = payload as Partial<Record<keyof ChannelUnreadEvent, unknown>> | null;
        if (!signal || typeof signal.channel_id !== "string") {
            return;
        }

        const row = find(signal.channel_id);

        // A reload would add no row for the room on screen that the sidebar leaves out, a room
        // being previewed; its row comes with the join.
        if (!row) {
            if (signal.channel_id !== store.activeChannelId) {
                dependencies.reloadSidebar();
            }
            return;
        }

        // The read here of what was on screen can reach the row before the signal of the message
        // it read, so a message at or below the position is already read: it moves the pointer
        // and bolds nothing.
        const messageId = typeof signal.message_id === "number" ? signal.message_id : null;
        if (messageId !== null && row.room_kind === "channel") {
            setChannelLast(row, { id: messageId, receivedAt, isOwn: false, isNews: true });
            return;
        }

        // A direct message's own preview supplies its time and sender.
        if (messageId !== null && (dependencies.isWithdrawn?.(messageId) || (row.last_message_id !== null && messageId < row.last_message_id))) {
            return;
        }
        unhideOnNew(row);
        if (messageId === null || row.read_cursor === null || messageId > row.read_cursor) {
            row.is_unread = true;
        }
        if (messageId !== null && (row.last_message_id === null || messageId > row.last_message_id)) {
            row.last_message_id = messageId;
            movedAt.set(row.channel_id, ++moves);
            row.last_message_is_own = false;
            row.last_message_posted_by_rock = false;
        }
        sortUnreadFirst();
    }

    /** Whether an alias is the reader's own; aliases are compared in lower case, as every other compare is. */
    function isReader(alias: unknown): boolean {
        return typeof alias === "string" && !!dependencies.personAliasGuid && alias.toLowerCase() === dependencies.personAliasGuid.toLowerCase();
    }

    /** Whether a message was typed by the reader, which is no news to them; one Rock posted in their name is. */
    function isReaderTyping(alias: unknown, byRock: unknown): boolean {
        return isReader(alias) && byRock !== true;
    }

    /**
     * A room past 100 members rang. Defer its @all badge while open. Nothing
     * when its newest is at or below the read position. Bold when it covers news: more writers than
     * it lists, or a writer above the read position who is not the reader typing (a post Rock made
     * in their name is news, as a small room's signal holds) and not someone they blocked. Each
     * @all above the position that the latest answer did not count counts once, unless its own author is
     * the reader, typing or in a post Rock made in her name, or someone she blocked: a small room's
     * per-person @all, the sidebar reload and the mentions inbox all leave those out.
     */
    function applyRing(payload: unknown, receivedAt?: string): void {
        const ring = payload as Partial<Record<keyof RoomRangEvent, unknown>> | null;
        if (!ring || typeof ring.channel_id !== "string" || typeof ring.newest_message_id !== "number") {
            return;
        }

        // a room the sidebar does not hold is not the person's to hear; the list read brings it
        const row = find(ring.channel_id);
        const newest = ring.newest_message_id;
        if (!row || (row.read_cursor !== null && newest <= row.read_cursor)) {
            return;
        }

        const writers = (Array.isArray(ring.writers) ? ring.writers : [])
            .filter((w): w is RoomRangEvent["writers"][number] => typeof w?.alias === "string" && typeof w.message_id === "number");
        const active = ring.channel_id === store.activeChannelId;
        if (!active) {
            const visible = writers.filter(w => !dependencies.isBlocked?.(w.alias) && !dependencies.isWithdrawn?.(w.message_id));
            // A bell may omit writers. Walk back only when the newest is known to be withheld.
            const newestWriter = writers.find(w => w.message_id === newest);
            const isWithheld = newestWriter ? !visible.includes(newestWriter) : dependencies.isWithdrawn?.(newest);
            const id = isWithheld ? Math.max(0, ...visible.map(w => w.message_id)) : newest;
            if (id > (row.read_cursor ?? 0)) {
                const writer = visible.find(w => w.message_id === id);
                const isNews = ring.more === true || visible.some(w => w.message_id > (row.read_cursor ?? 0) && !isReaderTyping(w.alias, w.by_rock));
                setChannelLast(row, { id, receivedAt, isOwn: isReader(writer?.alias), isNews, byRock: writer?.by_rock });
            }
        }

        const counted = liveMentions.get(row.channel_id) ?? [];
        for (const entry of Array.isArray(ring.all_ids) ? ring.all_ids as Array<Partial<RoomRangEvent["all_ids"][number]>> : []) {
            const id = entry?.message_id;
            if (typeof id !== "number" || (row.read_cursor !== null && id <= row.read_cursor) || isInAnswer(row.channel_id, id)
                || counted.some(m => m.id === id) || dependencies.isWithdrawn?.(id) || isReader(entry.alias) || dependencies.isBlocked?.(entry.alias ?? "") === true) {
                continue;
            }
            if (active) {
                openRoomAll.add(id);
                continue;
            }
            row.all_mention_count++;
            counted.push({ id, isAll: true, at: ++moves });
        }
        liveMentions.set(row.channel_id, counted);
    }

    /** A message named the person, by name or with @all; one the latest sidebar answer counted is not counted again. */
    function applyMention(payload: unknown): void {
        const signal = payload as Partial<Record<keyof ChannelMentionEvent, unknown>> | null;
        // The sidebar counts what the conversation shows; a reply kept to its thread counts in
        // the thread. The conversation on screen counts too, until what names the person is seen.
        if (!signal || typeof signal.channel_id !== "string" || signal.in_channel !== true) {
            return;
        }

        // A room the sidebar does not hold yet comes with channel.unread, or for a direct message
        // with dm.preview, whose reload counts it.
        const row = find(signal.channel_id);
        if (!row) {
            return;
        }

        // An edit naming the person in a message they have already read sends a mention too;
        // the count is of what they have not read.
        if (typeof signal.message_id === "number" && row.read_cursor !== null && signal.message_id <= row.read_cursor) {
            return;
        }

        if (typeof signal.message_id === "number" && (isInAnswer(row.channel_id, signal.message_id) || dependencies.isWithdrawn?.(signal.message_id))) {
            return;
        }

        // Kept apart so the app's icon, which counts mentions by name only, still reads its own.
        const isAll = signal.all === true;

        // A message counts once. A big room's ring carries each @all, a message that also names the
        // person among them, and the name's own mention may land before or after it: the message
        // counts by name, as a reload counts it.
        const counted = typeof signal.message_id === "number" ? liveMentions.get(row.channel_id)?.find(m => m.id === signal.message_id) : undefined;
        if (counted) {
            if (counted.isAll && !isAll) {
                counted.isAll = false;
                row.all_mention_count = Math.max(0, row.all_mention_count - 1);
                row.mention_count++;
            }
            return;
        }
        if (isAll) {
            row.all_mention_count++;
        }
        else {
            row.mention_count++;
        }
        if (typeof signal.message_id === "number") {
            liveMentions.set(row.channel_id, [...liveMentions.get(row.channel_id) ?? [], { id: signal.message_id, isAll, at: ++moves }]);
        }
    }

    /**
     * A direct message's last timeline message changed: a send, an edit of the newest, or a walk
     * back after a delete or hide, to an older message or to none.
     */
    function applyDmPreview(payload: unknown): void {
        const signal = payload as Partial<Record<keyof DmPreviewEvent, unknown>> | null;
        if (!signal || typeof signal.channel_id !== "string") {
            return;
        }

        const messageId = typeof signal.message_id === "number" ? signal.message_id : null;
        const row = find(signal.channel_id);
        if (messageId !== null && messageId > (row?.last_message_id ?? 0)) {
            unhideOnNew(row);
        }

        if (!row) {
            // A hidden conversation comes back on a new message, as the sidebar's hide rule reads;
            // one emptied out of sight has nothing to draw.
            if (messageId !== null) {
                dependencies.reloadSidebar();
            }
            return;
        }

        const sender = signal.sender as Partial<Record<"nick_name" | "last_name" | "avatar_url", unknown>> | null | undefined;
        const isOwn = signal.is_own === true;
        // Its first message lists a direct message's stand-in at once, and the sidebar is read for
        // the room's own row: a stand-in does not know the person's choices there or what they may do.
        if (messageId !== null && row.channel_id === store.previewChannelId) {
            store.previewChannelId = null;
            dependencies.reloadSidebar();
        }
        row.last_message_id = messageId;
        movedAt.set(row.channel_id, ++moves);
        row.last_message_at = messageId !== null && typeof signal.sent_at === "string" ? signal.sent_at : null;
        row.last_message_preview = messageId !== null && typeof signal.preview === "string" ? signal.preview : null;
        // the pointer only ever rests on a timeline message, never a system line
        row.last_message_type = messageId !== null ? "text" : null;
        row.last_sender_nick_name = typeof sender?.nick_name === "string" ? sender.nick_name : null;
        row.last_sender_last_name = typeof sender?.last_name === "string" ? sender.last_name : null;
        row.last_sender_avatar_url = typeof sender?.avatar_url === "string" ? sender.avatar_url : null;
        row.last_message_is_own = isOwn;
        row.last_message_posted_by_rock = signal.posted_by_rock === true;
        // the line the platform worked out for this reader, so the row never composes its own
        row.preview_line = typeof signal.preview_line === "string" ? signal.preview_line : "";

        // Worked out again from the new pointer rather than only set, so a walk-back past an unread
        // message that was deleted leaves the row read. A message the person typed is read
        // already, unless they marked the room unread; one at or below the position was seen here.
        row.is_unread = messageId !== null && !isReadByOwnLast(row)
            && (row.read_cursor === null || messageId > row.read_cursor);

        sortRows();
    }

    let batchDepth = 0;
    let sortDue = false;

    function batchRows(apply: () => void): void {
        batchDepth++;
        try {
            apply();
        }
        finally {
            if (--batchDepth === 0 && sortDue) {
                sortDue = false;
                sortRows();
            }
        }
    }

    /**
     * Puts the rows back in the order the platform's sidebar call sorts them by: starred first,
     * then the newest last message (none last), then the room's id; with Unread on top, the rows
     * placed among the unread come before all of those.
     */
    function sortRows(): void {
        if (batchDepth) {
            sortDue = true;
            return;
        }
        const at = (row: SidebarRow): number => row.last_message_at ? Date.parse(row.last_message_at) : Number.NEGATIVE_INFINITY;
        const byId = (a: SidebarRow, b: SidebarRow): number => a.channel_id < b.channel_id ? -1 : a.channel_id > b.channel_id ? 1 : 0;
        const placed = (row: SidebarRow): number => store.isUnreadFirst && isUnreadPlaced(row, store.activeChannelId, store.heldUnreadId) ? 1 : 0;
        store.rows = [...store.rows].sort((a, b) => placed(b) - placed(a) || Number(b.is_favorite) - Number(a.is_favorite) || at(b) - at(a) || byId(a, b));
    }

    /** Sorts again where a room's unread changed, which moves a row only under Unread on top. */
    function sortUnreadFirst(): void {
        if (store.isUnreadFirst) {
            sortRows();
        }
    }

    /**
     * A save of the read position, from this device or, as channel.read, from another of the
     * person's; a mark unread's answer is one too, and the one thing that moves the position back.
     */
    function applyMarkRead(channelId: string, result: MarkReadResult, sentAt?: number): void {
        settleSave(channelId, result, sentAt);
        sortUnreadFirst();
    }

    /**
     * Many saves at once: each row takes its save by the one rule, and the order, which Unread on
     * top changes as rows are read, is worked out once after them all. A sort of a thousand rows
     * takes about 2 ms, so a sort a row would block the page for a whole Mark all as read.
     */
    function applyMarkReads(saves: ReadSave[], sentAt?: number): void {
        for (const save of saves) {
            settleSave(save.channelId, save.result, sentAt);
        }
        sortUnreadFirst();
    }

    /**
     * Whether the word's place among the others is told by its mark's number, by which the older is
     * dropped before it comes here. A scheduled message that keeps a room unread takes none.
     */
    const isNumbered = (word: MarkReadResult): boolean => word.mark_no !== undefined && word.is_kept_by_schedule !== true;

    /** One save's answer on its row, leaving the rows' order to the caller, which sorts once. */
    function settleSave(channelId: string, result: MarkReadResult, sentAt?: number): void {
        const row = find(channelId);
        if (!row) {
            return;
        }

        // a mark the row had not heard of, standing or ended since
        const isMarkNews = isNumbered(result) && typeof result.is_marked_unread === "boolean" && (result.mark_no ?? 0) > (row.mark_no ?? 0);
        // The signal of a mark the row holds already, from a sidebar or the mark's own answer: what
        // was counted since stays.
        if (sentAt === undefined && !isMarkNews && isNumbered(result) && result.mark_no === row.mark_no && result.is_marked_unread === true
            && row.is_marked_unread === true && row.is_kept_by_schedule !== true && result.read_cursor === row.read_cursor) {
            return;
        }

        // A signal that came while the save was out may be from before it or after. One that says the
        // same has been applied, so the answer gives neither position, mark nor counts again. Where
        // a mark is one of two that differ and either has no number, neither is known to be the
        // later: the person's act here stands until the sidebar, read again, tells. Two reads need
        // no telling: the furthest wins.
        const signal = stated.get(channelId);
        const heard = signal && sentAt !== undefined && signal.at > sentAt ? signal : undefined;
        const isRepeat = heard?.isMark === (result.is_marked_unread === true) && heard.cursor === result.read_cursor;
        let isUnsettled = !!heard && !isRepeat && (heard.isMark || result.is_marked_unread === true)
            && !(heard.isNumbered && isNumbered(result));
        // The flag says whether the room is marked unread now; a word without it, as another
        // tab's, changes nothing of it.
        const isMark = result.is_marked_unread === true && !isRepeat;
        if (typeof result.is_marked_unread === "boolean" && !isRepeat) {
            row.is_marked_unread = result.is_marked_unread;
            row.is_kept_by_schedule = result.is_kept_by_schedule;
        }
        if (isMarkNews) {
            row.mark_no = result.mark_no;
        }

        // An answer that comes back after a newer message reached the row carries the pointer as
        // it stood when the save ran, so the row keeps the newer one and the bold is worked out from
        // it. A newer pointer the row already held when the save set out is one the save ran past:
        // a deleted message walked back from, which a channel hears of no other way, so the
        // answer's is taken. Without the moment the save set out, as for a read from another
        // device, the newer is kept: a stale bold the next open clears, never a row left plain
        // over a message the platform holds unread.
        const isRowNewer = row.last_message_id !== null
            && (result.last_message_id === null || row.last_message_id > result.last_message_id);
        const isKept = isRowNewer && (sentAt === undefined || (movedAt.get(channelId) ?? 0) > sentAt);
        // A message the reader typed is read already, unless they marked the room unread; one the
        // answer names instead is nobody's the row knows of.
        const isTyped = (isKept || row.last_message_id === result.last_message_id) && isReadByOwnLast(row);
        if (!isKept && result.last_message_id !== null && row.last_message_id !== result.last_message_id) {
            // The read names the new pointer without a time. Let its room copy supply it.
            needsTime.add(row);
            row.last_message_id = result.last_message_id;
        }
        // A read position only ever moves forward, so one behind what the row holds, from a tab
        // that saw less or an answer overtaken on its way, takes nothing back. A mark unread moves
        // it back on purpose, and is taken as stated; so is a read after a mark the row never heard of.
        if (!isRepeat && (row.read_cursor === null || (result.read_cursor !== null && (isMark || isMarkNews || result.read_cursor > row.read_cursor)))) {
            row.read_cursor = result.read_cursor;
        }
        const saved: MarkReadResult = { read_cursor: row.read_cursor, last_message_id: row.last_message_id };

        // Taken as stated for the room on screen too: the sidebar draws the open row plain, or by
        // its visit's hold, and the row is bold as the person leaves only over what they never saw.
        row.is_unread = !isTyped && isUnreadAfterSave(saved);

        // A mark's counts are the platform's, worked out from the new position. A save that
        // reached the newest message read every mention in it; one behind read those it passed
        // that were counted here, and the next save to the newest settles the rest.
        if (isRepeat && typeof result.mention_count === "number" && typeof result.all_mention_count === "number") {
            // Mentions counted since the signal stay. One of a message the mark knew of may be in its count already.
            const newer = (liveMentions.get(channelId) ?? []).filter(m => m.id > (result.last_message_id ?? 0)).length;
            isUnsettled = row.mention_count + row.all_mention_count !== result.mention_count + result.all_mention_count + newer;
        }
        else if (typeof result.mention_count === "number" && typeof result.all_mention_count === "number") {
            row.mention_count = result.mention_count;
            row.all_mention_count = result.all_mention_count;
            liveMentions.delete(channelId);
            if (channelId === store.activeChannelId) {
                openRoomAll.clear();
            }
        }
        else {
            dropMentionsDone(row);
            if (!isUnreadAfterSave(saved)) {
                countOnly(row, (liveMentions.get(channelId) ?? []).filter(m => sentAt === undefined || m.at > sentAt));
            }
        }

        // A room held but not open here takes the platform's line now; one open keeps its visit.
        if (isMark && channelId !== store.activeChannelId && typeof result.first_unread_id === "number" && result.read_cursor !== null) {
            dependencies.markHeldTimeline?.(channelId, result.first_unread_id, result.read_cursor, result.unread_count ?? 0, result.last_message_id);
        }
        if (isUnsettled) {
            dependencies.reloadSidebar();
        }
    }

    /**
     * A read saved on another of the person's devices. It carries the room's pointer as a save's
     * answer does, so a row here that heard of fewer messages stays bold where the server holds it so.
     */
    function applyRead(payload: unknown): void {
        const signal = payload as Partial<Record<keyof ChannelReadEvent, unknown>> | null;
        if (!signal || typeof signal.channel_id !== "string") {
            return;
        }

        // A mark's fields ride on the same signal; each is taken only where it is sent.
        const counted = (value: unknown): number | undefined => typeof value === "number" ? value : undefined;
        const read: MarkReadResult = {
            read_cursor: typeof signal.read_cursor === "number" ? signal.read_cursor : null,
            last_message_id: typeof signal.last_message_id === "number" ? signal.last_message_id : null,
            is_marked_unread: typeof signal.is_marked_unread === "boolean" ? signal.is_marked_unread : undefined,
            mark_no: typeof signal.mark_no === "number" || signal.mark_no === null ? signal.mark_no : undefined,
            is_kept_by_schedule: typeof signal.is_kept_by_schedule === "boolean" ? signal.is_kept_by_schedule : undefined,
            first_unread_id: counted(signal.first_unread_id),
            unread_count: counted(signal.unread_count),
            mention_count: counted(signal.mention_count),
            all_mention_count: counted(signal.all_mention_count)
        };
        applyMarkRead(signal.channel_id, read);
        // a tab's own word names a position the platform has not stored yet, and no pointer
        if ("last_message_id" in signal) {
            stated.set(signal.channel_id, { at: ++moves, cursor: read.read_cursor, isMark: read.is_marked_unread === true, isNumbered: isNumbered(read) });
        }
    }

    return Object.assign(store, {
        rowOf: find,

        roomKindOf: (channelId: string): RoomKind | null => find(channelId)?.room_kind ?? dependencies.factsKindOf?.(channelId) ?? null,

        setSidebar: (rows: SidebarRow[], mentions: Pick<UnreadMention, "message_id">[] = [], chosen: ReadonlyMap<string, RowPrefs> = new Map()): void => {
            const fresh = new Set(rows.map(row => row.channel_id));
            const previewId = store.previewChannelId;
            // A room hidden from the screen it is open on is still the person's to look at, and one
            // they chose something in since this was asked for is not this answer's to drop.
            const kept = store.rows.filter(({ channel_id: id, hidden }) => !fresh.has(id)
                && (id === previewId || chosen.has(id) || hidden && id === store.activeChannelId));
            // the fresh rows' own copy of the room, once it has one, ends the preview
            if (!kept.some(row => row.channel_id === previewId)) {
                store.previewChannelId = null;
            }
            keptOver = new Set(kept.map(row => row.channel_id).filter(id => id !== previewId && chosen.has(id)));
            store.rows = [...rows, ...kept];
            chosen.forEach((choice, id) => Object.assign(find(id) ?? {}, choice));
            if (chosen.size > 0) {
                sortRows();
            }
            else {
                sortUnreadFirst();
            }
            store.loadState = "loaded";
            store.hasLanded = true;
            answerLandings(store.rows);
            answerMentions = new Set(mentions.map(mention => mention.message_id));
            answerMentionsFrom = mentions.length >= listedMentionsMax ? Math.min(...answerMentions) : 0;
            answerMentionRooms = new Set(rows.filter(row => row.mention_count + row.all_mention_count > 0).map(row => row.channel_id));
            // the fresh counts are the platform's, which name no message
            liveMentions = new Map();
            const at = ++moves;
            movedAt.clear();
            rows.forEach(row => movedAt.set(row.channel_id, at));
        },

        setLoadFailed: (): void => {
            if (store.loadState !== "loaded") {
                store.loadState = "failed";
                store.hasLanded = true;
                answerLandings(null);
            }
        },

        retryLoad: (): void => {
            if (store.loadState === "failed") {
                store.loadState = "loading";
                dependencies.retryFirstLoad();
            }
        },

        landed: (): Promise<SidebarRow[] | null> => {
            if (store.loadState !== "loading") {
                return Promise.resolve(store.loadState === "loaded" ? store.rows : null);
            }
            return new Promise(answer => landings.push(answer));
        },

        setBadges: (badges: ChatBadge[]): void => {
            store.badges = badges;
        },

        saveSent: (): number => moves,

        setActive: (channelId: string | null): void => {
            // The room held among the unread goes back to its place now, and the one opening is
            // held there if it is unread as it opens; its read, which follows, moves nothing.
            if (channelId !== store.activeChannelId) {
                openRoomAll.forEach(id => applyMention({ channel_id: store.activeChannelId, message_id: id, in_channel: true, all: true }));
                openRoomAll.clear();
            }
            const opening = channelId ? find(channelId) : undefined;
            store.heldUnreadId = opening && isUnreadPlaced(opening, null, null) ? opening.channel_id : null;
            store.activeChannelId = channelId;
            sortUnreadFirst();
        },

        setUnreadFirst: (isOn: boolean): void => {
            if (store.isUnreadFirst !== isOn) {
                store.isUnreadFirst = isOn;
                sortRows();
            }
        },

        applyPrefs: (channelId: string, changes: RowPrefs): void => {
            const row = find(channelId);
            if (!row) {
                return;
            }

            Object.assign(row, changes);
            if (changes.is_favorite !== undefined) {
                sortRows();
            }
        },

        prefsSettled: (channelId: string): void => {
            const row = find(channelId);
            if (keptOver.delete(channelId) && row && !row.hidden) {
                dependencies.reloadSidebar();
            }
        },

        applyPosting: (channelId: string, posting: Pick<SidebarRow, "can_post" | "can_post_code" | "can_post_reason">): void => {
            const row = find(channelId);
            if (row) {
                Object.assign(row, posting);
            }
        },

        batchRows,
        applyChannelLast: (channelId: string, last: ChannelLast | null, withdrawnId?: number): void => {
            const row = find(channelId);
            if (row) {
                setChannelLast(row, last, withdrawnId);
            }
        },

        applyPersonalEvent: (event: string, payload: unknown, receivedAt?: string): void => {
            if (event === "channel.unread") {
                applyUnread(payload, receivedAt);
            }
            else if (event === "channel.mention") {
                applyMention(payload);
            }
            else if (event === "dm.preview") {
                applyDmPreview(payload);
            }
            else if (event === "channel.read") {
                applyRead(payload);
            }
            // Every conversation was marked read on another device or tab: the signal names no
            // room, so the rows are read again, as after a resync.
            else if (event === "channel.read_all") {
                dependencies.reloadSidebar();
            }
            else if (event === "room.rang") {
                applyRing(payload, receivedAt);
            }
            // A membership, or a room's name, description or kind, changed: the signal carries
            // only the room's id, so its row is read again with the rest.
            else if (event === "membership.changed" || event === "channel.updated") {
                dependencies.reloadSidebar();
            }
        },

        setPreview,

        applyMarkRead,

        applyMarkReads,

        endUnreadHold: (): void => {
            store.heldUnreadId = null;
        }
    });
}

/** How many of a conversation's people its row draws and a group's title names, as the platform cuts them. */
const titledPeopleMax = 4;

/** What a group's title calls a person: their first name, or the last where it is all they have. */
function groupLabel(person: ChatPerson): string {
    return person.nick_name ?? person.last_name ?? "";
}

/**
 * The people a conversation is drawn by before the platform lists it: by first name, the first
 * four, in the order its row will have them, whatever order they were chosen in.
 *
 * @param people The others in the conversation.
 *
 * @returns The ones its face and its title show.
 */
export function startedPeople(people: ChatPerson[]): ChatPerson[] {
    // the platform's own collation, so an accent or a capital sorts the same in both
    return [...people].sort((a, b) => groupLabel(a).localeCompare(groupLabel(b), "en-US")).slice(0, titledPeopleMax);
}

/**
 * The title of a conversation being started, before the platform has titled it, by the platform's
 * own rule: the other person's full name, or a group's first names. New message draws it and the
 * open conversation's stand-in row carries it, so the name never changes as the conversation starts.
 *
 * @param people The others in the conversation.
 *
 * @returns The title.
 */
export function startedTitle(people: ChatPerson[]): string {
    return people.length === 1 ? personName(people[0]) : joinNames(startedPeople(people).map(groupLabel), Math.max(0, people.length - titledPeopleMax));
}

/**
 * People's names as one line of text that is not a room's title, which the platform sends: who was
 * added, who leads a channel, the people a new conversation is with. "Anna", "Anna and Ben",
 * "Anna, Ben and Cara", or "Anna, Ben, Cara, Dee and 2 more".
 *
 * @param names The names.
 * @param unnamed How many more people there are than names.
 *
 * @returns The line.
 */
export function joinNames(names: string[], unnamed: number): string {
    if (unnamed > 0) {
        return `${names.join(", ")} and ${unnamed} more`;
    }

    if (names.length <= 1) {
        return names[0] ?? "";
    }

    return `${names.slice(0, -1).join(", ")} and ${names[names.length - 1]}`;
}
