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
// The read position, a conversation's and an open thread's alike. It is the busiest write chat
// has, so it is saved on events only and never on a timer: when the person leaves the
// conversation or thread, when the tab or app goes to the background or the window loses focus,
// and when the page closes; an open thread's also as the person's own reply comes on screen as its
// newest, stored. What is saved is the newest message that was actually on screen, and
// nothing is sent when nothing newer was seen since the last save. A person who sits in a busy
// channel writes nothing until they leave it.
//
// The save goes out with fetch and keepalive so that one made as the page closes still arrives;
// a beacon cannot carry the person's token.
//
// Since the save waits, the person's other tabs in the same browser are told of each message read
// as it is read, over the browser's own line between tabs, and apply it as a read saved on another
// device: a room read in one tab is read in the others at once, with nothing added at the
// platform. Another device learns at the save, as before.
//
// Every mark unread a person makes has a number, one higher than their last in the room, and a read
// counts only when it had heard of the newest. So the save names the newest number heard here, and
// everything that says how a room stands is taken by its number: the higher wins, and at one number
// that the mark has ended does, whatever order they arrive in.
import { reactive, shallowRef } from "vue";
import { CallResult, createPlatformCall, PlatformCallOptions } from "../platformCall.partial";
import type { ChannelStore, ReadSave, RowView } from "../stores/channelStore.partial";
import { isShownUnread } from "../stores/channelStore.partial";
import { MarkReadResult, SidebarRow } from "../types.partial";
import type { ActionNotice } from "./useMessageActions.partial";
import type { StatusChannel } from "./statusTabs.partial";

/**
 * What the tracker reaches outside itself, for what it tracks by its key (a conversation by its
 * channel, a thread by its root) and what a save answers.
 */
export type ReadTrackerDependencies<K = string, A = MarkReadResult> = {
    /** Saves the position. Resolves null when the save failed. */
    save: (key: K, messageId: number) => Promise<A | null>;

    /** A save came back with its answer: the position as stored, and what it says of the unread. */
    onSaved: (key: K, answer: A) => void;

    /** The position the answer says is stored; without it, a save answered is one that counted. */
    storedOf?: (answer: A) => number | null;

    /**
     * A message newer than the position the platform holds was read in what is open; told once per
     * turn, with the newest, so the person's other tabs read it too.
     */
    tell?: (key: K, messageId: number) => void;
};

/** The parts of the page the tracker listens to. */
export type PageEventTargets = {
    isDesktop?: boolean;
    document: {
        visibilityState: string;

        /** The tab's title, which the shell counts what waits in while the page is hidden; a page without one keeps none. */
        title?: string;

        /** Whether the page has the keyboard; a page that cannot say is never taken as in front. */
        hasFocus?: () => boolean;

        addEventListener: (type: string, listener: () => void) => void;
        removeEventListener: (type: string, listener: () => void) => void;
    };
    // The window hands each listener its event; the drafts read a storage event's key from it.
    // Online status listens for input on it in the capture phase, passively, so it hears every
    // input on the page, inside any part of it, without slowing any.
    window: {
        addEventListener: (type: string, listener: (event: unknown) => void, options?: { capture?: boolean, passive?: boolean }) => void;
        removeEventListener: (type: string, listener: (event: unknown) => void, options?: { capture?: boolean }) => void;

        /** The outermost window: this one, unless another page holds the chat in a frame. */
        top?: unknown;
    };
};

/** What the list on screen holds, by which a row seen after a jump is judged. */
export type HeldRows = {
    /** The oldest message the list holds every message after, 0 from the conversation's first. */
    from: number;

    /** The newest message, null where the list stops short of it, as a window far back does. */
    newest: number | null;

    /** How far it was read anywhere, on another device too, as far as is known here. */
    readTo: number;

    /** The first message held after this one that is news to the person, or null. */
    nextNews: (messageId: number) => number | null;
};

/** A read tracker, for a conversation or a thread. */
export type ReadTracker<K = string> = {
    /** It was put on screen, before the position the platform holds for it is known. */
    show: (key: K) => void;

    /** It was opened, or its stored position learned, with the position the platform holds for it. */
    open: (key: K, storedCursor: number | null) => void;

    /**
     * A message of what is open was on screen. Drawn from a window far back, it names the oldest
     * message the window holds every message after, 0 from the conversation's first, and counts
     * only when that reaches the position: rows seen above an unseen gap never mark the gap read.
     */
    seen: (messageId: number, heldFrom?: number) => void;

    /**
     * The list was brought to a message, over others that were not on screen. From now a row counts
     * only once every message of news from the position up to it was on screen too, until the newest
     * is seen or the person says it is read.
     */
    jumped: (held: () => HeldRows) => void;

    /** Whether a jump went over news that has still not been on screen. */
    hasGap: () => boolean;

    /** The person says it is read up to this message, whatever was on screen. */
    readTo: (messageId: number) => void;

    /** Saves the open position if something newer was seen. */
    flush: () => Promise<void>;

    /** Saves, then stops tracking what was open. */
    leave: () => Promise<void>;

    /** Saves on background, lost focus and close. Returns what removes the listeners. */
    attach: (targets: PageEventTargets) => () => void;

    /**
     * Mark unread moved the open position back: from now the visit holds it, seeing nothing and
     * saving nothing, until it is left or released. Its position learned again in the same visit,
     * as its history lands, keeps the hold. Answers what puts the visit back as it was, for a
     * refused mark, which does nothing once the hold has ended.
     */
    hold: (key: K, cursor: number) => () => void;

    /** Ends the hold, keeping the held position as saved: a send, or Mark as read, which then saves as before. */
    release: () => void;

    /**
     * Ends the hold for a call that may yet fail, as Mark all as read: what is seen from now is
     * kept, and neither saved nor told until the call is answered. Answers what settles it, given
     * whether the visit is to be held again; it does nothing once the visit has been held or
     * released since.
     */
    letGo: () => (isHeldAgain: boolean) => void;

    /** Whether the visit holds this position marked unread; reactive, the one source of the open row's bold. */
    isHeld: (key: K) => boolean;

    /**
     * How far what is open was read, as last told: from the stored position once the open has
     * learned it, until it is left. Null before then and after.
     */
    readHere: () => { key: K, messageId: number } | null;
};

/**
 * Creates a read tracker.
 *
 * @param dependencies What the tracker reaches outside itself.
 *
 * @returns The tracker.
 */
export function createReadTracker<K = string, A = MarkReadResult>(dependencies: ReadTrackerDependencies<K, A>): ReadTracker<K> {
    let activeKey: K | null = null;
    let desktop: PageEventTargets["document"] | undefined;
    let newestSeen: number | null = null;
    let lastSaved: number | null = null;

    // The position the platform is known to hold, which a save it did not take goes back to.
    let stored: number | null = null;

    // How far the other tabs know this was read: the stored position once it is known, then each
    // message told. Null until the open has learned the stored position, since a message seen
    // before then may be one already read, which would tell them nothing true.
    let told: number | null = null;
    let isTellQueued = false;

    // The open visit's mark unread, by its turn, so an undo that comes after the hold ended takes
    // nothing back; a ref, since the open row's bold is drawn from it. Every hold and every end of
    // one takes a turn.
    const held = shallowRef<{ key: K, turn: number } | null>(null);
    let holdTurn = 0;

    // What was on screen since a jump, until the newest is: with a gap above it a row seen reads
    // nothing yet, and counts once what is between was seen too.
    let jump: { held: () => HeldRows, onScreen: Set<number> } | null = null;

    // The turn that let a hold go for a call still out, whose reading waits for the answer.
    let waitingTurn: number | null = null;
    const isWaiting = (): boolean => waitingTurn === holdTurn;

    /** Lets go of a hold, whatever ended it. */
    function endHold(): void {
        holdTurn++;
        if (held.value !== null) {
            held.value = null;
        }
    }

    /** Keeps the visit as it stands, for what may have to put it back. A save it had out is not counted on. */
    function keep(): () => void {
        const before = { held: held.value, newestSeen, stored, told, jump };
        return () => {
            held.value = before.held;
            newestSeen = before.newestSeen;
            lastSaved = stored = before.stored;
            told = before.told;
            jump = before.jump;
        };
    }

    /**
     * Tells the other tabs of the newest message read, once the turn's seen messages are in: a room
     * opened onto many new messages reports each as it comes into view, all in one turn, and one
     * word of the newest says the same as many.
     */
    function queueTell(): void {
        if (!dependencies.tell || isTellQueued) {
            return;
        }

        isTellQueued = true;
        queueMicrotask(() => {
            isTellQueued = false;
            if (!isWaiting() && activeKey !== null && told !== null && newestSeen !== null && newestSeen > told) {
                told = newestSeen;
                dependencies.tell?.(activeKey, newestSeen);
            }
        });
    }

    /** After a jump, moves the position over the news that was on screen, up to the first that was not. */
    function readOn(): void {
        if (!jump) {
            return;
        }

        const { onScreen } = jump;
        const rows = jump.held();
        const position = Math.max(newestSeen ?? 0, rows.readTo);
        if (rows.from > position) {
            return;
        }

        let reached = position;
        for (let next = rows.nextNews(position); next !== null && onScreen.has(next); next = rows.nextNews(next)) {
            reached = next;
        }
        if (reached > position) {
            newestSeen = reached;
            queueTell();
        }
    }

    /** Saves the open position if something newer than the last save was seen. */
    async function flush(): Promise<void> {
        const key = activeKey;
        const messageId = newestSeen;

        if (isWaiting() || key === null || messageId === null || (lastSaved !== null && messageId <= lastSaved)) {
            return;
        }

        // Taken as saved before the answer, so a second event while this save is in flight,
        // a close right after losing focus for one, sends nothing more.
        lastSaved = messageId;

        const result = await dependencies.save(key, messageId);

        // Unless the person has moved on or marked it unread since. A save that failed, or that the
        // platform left because the person had marked the room unread meanwhile, was not taken, and
        // the next event tries again.
        if (activeKey === key && held.value === null) {
            if (result) {
                stored = dependencies.storedOf ? dependencies.storedOf(result) : messageId;
            }
            if (lastSaved === messageId) {
                lastSaved = stored;
            }
        }

        if (result) {
            dependencies.onSaved(key, result);
        }
    }

    /** The larger of two positions, either of which may be unknown. */
    const newer = (a: number | null, b: number | null): number | null => a === null ? b : b === null ? a : Math.max(a, b);

    function seen(messageId: number, heldFrom?: number): void {
        // A feed can keep drawing in the tray. Only a visible window can advance a cursor.
        if (desktop && desktop.visibilityState !== "visible") {
            return;
        }

        // a held visit has moved its place back on purpose: what is scrolled past stays unread
        if (held.value !== null) {
            return;
        }

        if (jump && activeKey !== null) {
            const { newest } = jump.held();
            if (newest === null || messageId < newest) {
                jump.onScreen.add(messageId);
                readOn();
                return;
            }

            jump = null;
        }

        // the position only moves forward, so a window that does not reach it reads nothing
        if (heldFrom !== undefined && heldFrom > (newestSeen ?? 0)) {
            return;
        }

        if (activeKey !== null && (newestSeen === null || messageId > newestSeen)) {
            newestSeen = messageId;
            queueTell();
        }
    }

    return {
        // Tracked from the moment it is on screen: held messages, or a page that lands before the
        // open has finished catching up, are seen before the stored position is known, and the
        // feed reports a message once, when it comes into view. A save made meanwhile is safe,
        // since the platform only ever moves a position forward.
        show: (key: K): void => {
            endHold();
            jump = null;
            activeKey = key;
            newestSeen = null;
            lastSaved = stored = null;
            told = null;
        },

        open: (key: K, storedCursor: number | null): void => {
            // the position may have been read before the mark reached it
            if (held.value?.key === key || (activeKey === key && isWaiting())) {
                return;
            }

            endHold();
            const isShown = activeKey === key;
            if (!isShown) {
                jump = null;
            }
            activeKey = key;
            stored = isShown ? newer(stored, storedCursor) : storedCursor;
            lastSaved = isShown ? newer(lastSaved, storedCursor) : storedCursor;
            newestSeen = isShown ? newer(newestSeen, storedCursor) : storedCursor;
            // a room with no stored position is told from its first message
            told = newer(isShown ? told : null, storedCursor) ?? 0;
            queueTell();
            // rows seen since a jump may go on from the position just learned
            readOn();
        },

        seen,

        // what was on screen before a second jump still was
        jumped: (held: () => HeldRows): void => {
            jump = { held, onScreen: jump?.onScreen ?? new Set() };
        },

        hasGap: (): boolean => {
            const rows = jump?.held();
            return !!rows && rows.nextNews(Math.max(newestSeen ?? 0, rows.readTo)) !== null;
        },

        readTo: (messageId: number): void => {
            jump = null;
            seen(messageId);
        },

        flush,

        leave: async (): Promise<void> => {
            const key = activeKey;
            const messageId = newestSeen;
            const saved = lastSaved;
            const isUnsure = isWaiting();

            // Let go at once, so what is opened while this save is in flight is tracked from its
            // own position and nothing seen in it is taken for what was left.
            endHold();
            jump = null;
            activeKey = null;
            newestSeen = null;
            lastSaved = stored = null;
            told = null;

            if (isUnsure || key === null || messageId === null || (saved !== null && messageId <= saved)) {
                return;
            }

            const result = await dependencies.save(key, messageId);
            if (result) {
                dependencies.onSaved(key, result);
            }
        },

        hold: (key: K, cursor: number): (() => void) => {
            // Only the open visit holds; a mark of a room left meanwhile has no visit to keep.
            if (activeKey !== key) {
                return () => undefined;
            }

            // Taken as both saved and seen, so nothing at or below it is sent and the leave sends
            // nothing; the platform's position is the mark's from its answer on. The hold before it
            // is kept too: a refused second mark leaves the first standing at the platform, so the
            // visit goes on holding it.
            const putBack = keep();
            const turn = ++holdTurn;
            held.value = { key, turn };
            newestSeen = cursor;
            lastSaved = stored = cursor;
            told = cursor;
            // what was on screen before the mark is unread again, and counts only seen anew
            if (jump) {
                jump = { ...jump, onScreen: new Set() };
            }

            return () => {
                if (held.value?.turn === turn) {
                    putBack();
                }
            };
        },

        release: endHold,

        letGo: (): ((isHeldAgain: boolean) => void) => {
            const putBack = keep();
            endHold();
            const turn = waitingTurn = holdTurn;
            return isHeldAgain => {
                if (holdTurn !== turn) {
                    return;
                }

                waitingTurn = null;
                if (isHeldAgain) {
                    putBack();
                }
                else {
                    queueTell();
                }
            };
        },

        isHeld: (key: K): boolean => held.value?.key === key,

        readHere: (): { key: K, messageId: number } | null => activeKey !== null && told !== null ? { key: activeKey, messageId: told } : null,

        attach: (targets: PageEventTargets): (() => void) => {
            desktop = targets.isDesktop ? targets.document : undefined;
            const onVisibility = (): void => {
                if (targets.document.visibilityState === "hidden") {
                    void flush();
                }
            };
            const onLeave = (): void => {
                void flush();
            };

            targets.document.addEventListener("visibilitychange", onVisibility);
            targets.window.addEventListener("blur", onLeave);
            targets.window.addEventListener("pagehide", onLeave);

            return () => {
                targets.document.removeEventListener("visibilitychange", onVisibility);
                targets.window.removeEventListener("blur", onLeave);
                targets.window.removeEventListener("pagehide", onLeave);
            };
        }
    };
}

/** What the person's tabs in this browser share of their reads. */
export type TabReadsOptions = {
    /** Opens a BroadcastChannel by name, as her status's tabs do; without one the tab is alone. */
    channel?: (name: string) => StatusChannel;
    tenantId: string;
    personAliasGuid: string;

    /** Another of the person's tabs read the room up to this message, knowing of the mark unread of this number, 0 for none. */
    onRead: (channelId: string, readCursor: number, markNo: number) => void;
};

/** The person's other tabs in this browser, told of each read. */
export type TabReads = {
    /** Tells the other tabs the room was read up to this message, by a tab that knew of the mark unread of this number. */
    tell: (channelId: string, readCursor: number, markNo: number) => void;

    /** Stops telling and hearing, at sign-out. */
    close: () => void;
};

/**
 * Opens the line the person's tabs in this browser share their reads on. It is named for the
 * church and the person, as the page's own browser keys are, so only their tabs hear it; a word
 * names the room, how far it was read, the newest mark unread its tab knew of and the person, and a
 * tab drops any word that is not a read of its own person's, whatever line it came on.
 *
 * @param options The line, the person, and what a read from another tab is handed to.
 *
 * @returns The tabs' reads.
 */
export function createTabReads(options: TabReadsOptions): TabReads {
    const person = options.personAliasGuid.toLowerCase();
    let line: StatusChannel | null = null;
    try {
        // the version of its words is in its name, so a release that changes them talks on another
        line = options.channel?.(`rock-chat:reads:v2:${options.tenantId.toLowerCase()}:${person}`) ?? null;
    }
    catch {
        // a browser that refuses the channel leaves this tab alone, as one without it
        line = null;
    }

    if (line) {
        line.onmessage = event => {
            // the word's own key names
            /* eslint-disable-next-line @typescript-eslint/naming-convention */
            const read = event.data as { person_alias_guid?: unknown, channel_id?: unknown, read_cursor?: unknown, mark_no?: unknown } | null;
            // A position is a message id: NaN or Infinity would pin the row read, since a row's
            // position only moves forward, until the sidebar is read again.
            if (typeof read?.person_alias_guid !== "string" || read.person_alias_guid.toLowerCase() !== person
                || typeof read.channel_id !== "string" || !Number.isSafeInteger(read.read_cursor) || (read.read_cursor as number) <= 0
                || !Number.isSafeInteger(read.mark_no) || (read.mark_no as number) < 0) {
                return;
            }

            options.onRead(read.channel_id, read.read_cursor as number, read.mark_no as number);
        };
    }

    let isClosed = false;

    return {
        tell: (channelId: string, readCursor: number, markNo: number): void => {
            if (isClosed) {
                return;
            }
            try {
                // the word's own key names, as the platform's read signal spells them
                /* eslint-disable-next-line @typescript-eslint/naming-convention */
                line?.postMessage({ person_alias_guid: person, channel_id: channelId, read_cursor: readCursor, mark_no: markNo });
            }
            catch {
                // A line the browser closed, as a page being torn down can, throws InvalidStateError;
                // the read is lost to the other tabs, who catch up on their next save or sidebar read.
            }
        },

        close: (): void => {
            isClosed = true;
            if (line) {
                line.onmessage = null;
                line.close();
            }
        }
    };
}

/** What the keepalive save needs. */
export type KeepaliveSaveOptions = {
    fetch: (url: string, init: RequestInit) => Promise<Response>;
    projectUrl: string;
    publishableKey: string;

    /** The current platform token, read at the moment of the save. */
    currentToken: () => string | null;

    /** The newest mark unread of the room heard of here, by its number, 0 for none, read at the moment of the save. */
    markNo: (channelId: string) => number;

    /** Shown every answer, for the connection owner, as every other call path's are. */
    observe?: PlatformCallOptions["observe"];
};

/**
 * Creates a save that posts the position straight to the platform with keepalive.
 *
 * @param options What the save needs.
 *
 * @returns The save.
 */
export function createKeepaliveSave(options: KeepaliveSaveOptions): ReadTrackerDependencies["save"] {
    // The same call path as every other platform call; the save has only the one route.
    const platform = createPlatformCall({ ...options, routes: () => ({ send: "direct" }) });

    return async (channelId: string, messageId: number): Promise<MarkReadResult | null> => {
        if (!options.currentToken()) {
            return null;
        }

        const result = await platform.call("chat_mark_read", { p_channel_id: channelId, p_message_id: messageId, p_mark_no: options.markNo(channelId) }, { keepalive: true });

        // A save that never arrived, or was refused, is tried again by the next event; nothing
        // to show.
        if (!result.ok || !result.data || typeof result.data !== "object") {
            return null;
        }

        return savedOf(result.data as Partial<MarkReadResult>);
    };
}

/**
 * A save's answer as it is taken. A save that moves the position clears a mark unread and says so;
 * an older platform says nothing of marks.
 */
function savedOf(body: Partial<MarkReadResult>): MarkReadResult {
    return {
        read_cursor: body.read_cursor ?? null,
        last_message_id: body.last_message_id ?? null,
        ...(typeof body.is_marked_unread === "boolean" ? { is_marked_unread: body.is_marked_unread } : {}),
        ...(body.mark_no !== undefined ? { mark_no: body.mark_no } : {}),
        ...(typeof body.is_kept_by_schedule === "boolean" ? { is_kept_by_schedule: body.is_kept_by_schedule } : {})
    };
}

// #region Marks unread

/** What the marks unread reach outside themselves. */
export type UnreadMarksDependencies = {
    /** The visit's read tracker, which holds a room marked unread. */
    tracker: Pick<ReadTracker, "hold" | "release" | "letGo" | "isHeld">;

    /** The room open on screen, or null. */
    activeChannelId: () => string | null;

    /**
     * Draws the New line of the open room where this mark puts it. Answers what puts the line back
     * as it stood, for a refused mark.
     */
    draw: (channelId: string, mark: MarkReadResult) => () => void;
};

/** The rooms the person marked unread, as this page has heard of them. */
export type UnreadMarks = {
    /** The number of the newest mark heard of in the room, 0 for none: what a save names. */
    numberOf: (channelId: string) => number;

    /**
     * The one gate for whatever says how a room stands: an answer, a signal, a sidebar's row.
     * Learns its number and, in the same step, holds the open room at a mark made since the person
     * came to it, or lets it go at the end of one. Answers false for a word older than what is known,
     * which changes nothing.
     */
    take: (channelId: string, word: MarkReadResult) => boolean;

    /**
     * Takes a row of the sidebar asked for as the page loads, which belongs to the opening of the
     * room on screen: a mark it is the first to name was made before the person came to it.
     */
    begin: (channelId: string, word: MarkReadResult) => void;

    /**
     * The person came to a room: opened it, chose it again, sent in it or marked it read. Every
     * mark known here is behind them, and so is one they pressed whose answer is still out.
     */
    came: (channelId: string) => void;

    /**
     * Lets the open room go for a call that may fail, as Mark all as read. Answers what settles it
     * once the call is answered: the room is held again where its mark still stands.
     */
    letGo: () => () => void;

    /**
     * The person marks a message unread in the open room: its line and the hold, at once. Answers
     * what settles it with the platform's answer, null for a refusal, and whether the answer is to
     * be applied.
     */
    press: (channelId: string, messageId: number) => (answer: MarkReadResult | null) => boolean;

    /** The open room's history landed, which may have been read before the mark: a visit held draws its line again. */
    landed: (channelId: string) => void;
};

/**
 * Creates the page's record of the person's marks unread: for each room the highest number heard
 * and whether that mark still stands. A higher number wins, and at one number that it has ended
 * does, since an ended mark never returns; so no order of arrival matters and no clock is asked.
 * Only the platform ends a mark: what a tab says it read before its save names a number and no
 * flag, so it shows as read, and teaches nothing.
 *
 * @param dependencies What it reaches outside itself.
 *
 * @returns The marks.
 */
export function createUnreadMarks(dependencies: UnreadMarksDependencies): UnreadMarks {
    const { tracker, draw } = dependencies;

    // each room's highest number, with the platform's word of that mark while it stands
    const heard = new Map<string, { no: number, standing: MarkReadResult | null }>();

    /**
     * The visit to the room on screen. One rule holds it: a mark that stands with a higher number
     * than the visit is under was made since the person came to the room, whoever learns of it and
     * whatever else is on its way. A press holds it too, until its answer says its number.
     */
    let visit: {
        channelId: string,

        /** The newest mark that was made before the person came to the room. */
        under: number,

        /** The mark it is held at, by its number, or null. */
        at: number | null,

        /** The person's own mark whose answer is out, made since they came and the newest of them. */
        press: MarkReadResult | null,

        /** Whether a press, rather than coming to the room, is the last thing the person did in it. */
        isPressedLast: boolean
    } | null = null;

    const numberOf = (channelId: string): number => heard.get(channelId)?.no ?? 0;

    /** Takes a word by its number: what it changes, or that it is older than what is known. */
    function hear(channelId: string, word: MarkReadResult): "marked" | "ended" | "same" | "stale" {
        // a platform older than the numbers
        if (word.mark_no === undefined) {
            return "same";
        }

        const known = heard.get(channelId) ?? { no: 0, standing: null };
        const no = word.mark_no ?? 0;
        if (word.is_marked_unread === undefined) {
            return no < known.no ? "stale" : "same";
        }

        // a scheduled message that keeps the room unread is no mark of the person's
        const isStanding = word.is_marked_unread && word.is_kept_by_schedule !== true;
        if (no < known.no || (no === known.no && isStanding && known.standing === null)) {
            return "stale";
        }

        const isNews = no > known.no || isStanding !== (known.standing !== null);
        // the fuller word is kept, since a sidebar's row and a save's answer name no first unread
        if (isNews || typeof word.first_unread_id === "number") {
            heard.set(channelId, { no, standing: isStanding ? word : null });
        }
        return !isNews ? "same" : isStanding ? "marked" : "ended";
    }

    /** The visit to this room, where it is the one on screen. */
    const visitTo = (channelId: string): typeof visit => visit?.channelId === channelId && dependencies.activeChannelId() === channelId ? visit : null;

    /** The mark that holds a visit: one that stands, made since the person came to the room. */
    function markOver(room: NonNullable<typeof visit>): MarkReadResult | null {
        const known = heard.get(room.channelId);
        return known?.standing && known.no > room.under ? known.standing : null;
    }

    /** Holds the room on screen by the rule, or lets it go. */
    function follow(channelId: string): void {
        const room = visitTo(channelId);
        if (!room || room.press) {
            return;
        }

        const mark = markOver(room);
        if (mark && room.at !== numberOf(channelId)) {
            room.at = numberOf(channelId);
            tracker.hold(channelId, mark.read_cursor ?? 0);
            draw(channelId, mark);
        }
        else if (!mark && room.at !== null) {
            room.at = null;
            tracker.release();
        }
    }

    function take(channelId: string, word: MarkReadResult): boolean {
        const isFresh = hear(channelId, word) !== "stale";
        follow(channelId);
        return isFresh;
    }

    function came(channelId: string): void {
        visit = { channelId, under: numberOf(channelId), at: null, press: null, isPressedLast: false };
        tracker.release();
    }

    return {
        numberOf,
        take,
        came,

        begin: (channelId, word): void => {
            const isNews = hear(channelId, word) === "marked";
            if (isNews && visit?.channelId === channelId) {
                visit.under = numberOf(channelId);
            }
            follow(channelId);
        },

        letGo: () => {
            const room = visit;
            const settle = tracker.letGo();
            return () => settle(room !== null && (room.press !== null || markOver(room) !== null));
        },

        press: (channelId, messageId) => {
            /* eslint-disable-next-line @typescript-eslint/naming-convention */
            const mark: MarkReadResult = { read_cursor: messageId - 1, last_message_id: null, first_unread_id: messageId };
            const pressedIn = visitTo(channelId);
            if (pressedIn) {
                pressedIn.press = mark;
                pressedIn.isPressedLast = true;
            }
            const undraw = draw(channelId, mark);
            const undoHold = tracker.hold(channelId, messageId - 1);

            return answer => {
                const isFresh = answer !== null && hear(channelId, answer) !== "stale";
                const room = visitTo(channelId);
                const isHolding = room?.press === mark;
                if (room && isHolding) {
                    room.press = null;
                    if (answer === null) {
                        undraw();
                        undoHold();
                    }
                }

                // Its number falls on the side of the visit the person put it: past where they came
                // in, or behind it where they have come to the room since.
                const no = answer?.mark_no;
                if (room && typeof no === "number") {
                    room.under = room.isPressedLast ? Math.min(room.under, no - 1) : Math.max(room.under, no);
                    if (isHolding) {
                        room.at = no;
                    }
                }
                follow(channelId);

                // the answer's count, on the line the press drew
                if (room && answer && isFresh && (no === undefined || numberOf(channelId) === no)) {
                    draw(channelId, answer);
                }
                return isFresh;
            };
        },

        landed: (channelId): void => {
            const room = visitTo(channelId);
            const mark = room && (room.press ?? markOver(room));
            if (mark && tracker.isHeld(channelId)) {
                draw(channelId, mark);
            }
        }
    };
}

// #endregion Marks unread

// #region Mark all read

/** What Mark all as read reaches outside itself. */
export type MarkAllDependencies = {
    /** The sidebar, whose rows it reads and clears. */
    channels: Pick<ChannelStore, "listed" | "loadState" | "rowOf" | "applyMarkReads" | "endUnreadHold" | "saveSent">;

    /** The room open and how, which decides whether its row shows unread. */
    view: () => RowView;

    /** Whether the whole chat's connection state shows, when the call would not be reached and the state says why. */
    isConnectionDown: () => boolean;

    /** The most rooms one call names: the platform's mark_all_max. */
    max: () => number;

    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** The rooms the platform moved, as saves' answers, to settle together by the rule every save is settled by. */
    saved: (saves: ReadSave[], sentAt: number) => void;

    /** Reads the sidebar again, the platform's own reading of every row. */
    reload: () => void;

    /**
     * Lets go of the open visit's Mark unread hold, with nothing read there saved until the call is
     * answered. Answers what settles it then: held again where the mark still stands.
     */
    letGo: () => () => void;

    notify: (notice: ActionNotice) => void;
};

/** Mark all as read: the confirm it asks, and the call. */
export type MarkAll = {
    /** Whether the confirm is open; reactive. */
    state: { isAsking: boolean };

    /** The button or Shift+Esc: the confirm, or a toast saying why there is nothing to do. */
    ask: () => void;

    cancel: () => void;

    /** The confirm's Mark all as read: clears the rows at once, then sends the call. */
    confirm: () => Promise<void>;

    /** One conversation's Mark as read, from its row's menu: the same clear and the same call, asked for it alone, with no confirm. */
    readOne: (channelId: string) => Promise<void>;

    /** Hears Shift+Esc anywhere outside a text box. Returns what removes the listener. */
    attach: (targets: PageEventTargets) => () => void;
};

/**
 * The confirm's sentence: how many conversations it clears, and how many of those mention the
 * person, by the rows the sidebar draws bold and with a badge.
 *
 * @param count The rows drawn unread.
 * @param mentioned Those with a mention badge.
 *
 * @returns The sentence.
 */
export function markAllSentence(count: number, mentioned: number): string {
    const rooms = count === 1 ? "1 conversation has new messages" : `${count} conversations have new messages`;
    const mentions = mentioned > 0 ? `, ${mentioned} with a mention of you` : "";
    return `${rooms}${mentions}. This clears ${count === 1 ? "it" : "them"} on every device.`;
}

/** Whether a key went to something the person types in, where Shift+Esc is the box's own. */
function isTypingTarget(target: unknown): boolean {
    if (!(target instanceof HTMLElement)) {
        return false;
    }

    return target.isContentEditable || target.closest("input, textarea, select, [contenteditable='true'], [contenteditable='']") !== null;
}

/**
 * Creates Mark all as read. It names each room the sidebar draws unread, and the platform reads
 * each to the room's own newest message as the call reaches it: a channel already bold tells this
 * client nothing of the lines after its first unread, so the newest id the client holds is often
 * behind the room's, and marking to it would leave the room bold. The person asked for every
 * conversation read. Hidden rooms and rooms not joined are left alone, as are threads and the
 * Mentions inbox, which have their own read state. One room asked for by name is read whether or
 * not it is hidden, since the person pointed at it: hidden while it is open, it keeps its row.
 *
 * @param dependencies What it reaches outside itself.
 *
 * @returns Mark all as read.
 */
export function createMarkAll(dependencies: MarkAllDependencies): MarkAll {
    const state = reactive({ isAsking: false });

    /** The rows drawn unread, in the sidebar's order: the ones the person sees and the call reads. */
    function unreadRows(): SidebarRow[] {
        const view = dependencies.view();
        return dependencies.channels.listed.filter(row => !row.hidden && isShownUnread(row, view));
    }

    function ask(): void {
        // before the first sidebar there is nothing the person has seen to mark
        if (dependencies.channels.loadState !== "loaded" || state.isAsking) {
            return;
        }
        if (dependencies.isConnectionDown()) {
            return;
        }
        if (unreadRows().length === 0) {
            dependencies.notify({ code: "mark-all-read", text: "Everything is read", icon: "checks" });
            return;
        }

        state.isAsking = true;
    }

    async function confirm(): Promise<void> {
        state.isAsking = false;
        await mark(unreadRows().slice(0, dependencies.max()));
    }

    /**
     * Clears the rows and asks the platform to read their rooms. A failure's Try again names the
     * rooms the failed call named, as the reread that follows a failure may not have landed and
     * until it does the rows still show cleared; the rooms hidden since are left alone, but not
     * one asked for by name. One row asked for alone says nothing once it is read, since the row
     * itself shows it, and leaves the room open where it is among the unread.
     */
    async function mark(rows: SidebarRow[], isOne: boolean = false): Promise<void> {
        if (rows.length === 0) {
            return;
        }
        const view = dependencies.view();
        let settleVisit = (): void => undefined;

        // The open room's Mark unread ends first, as Mark as read ends it, so every row leaves its
        // place in the one pass that clears them.
        if (view.isActiveHeld && rows.some(row => row.channel_id === view.activeChannelId)) {
            settleVisit = dependencies.letGo();
        }
        // Under Unread on top the room open stays among the unread while it is read; this is the
        // person asking every row to its place, so it goes with the rows the clear below sorts.
        if (!isOne || rows.some(row => row.channel_id === view.activeChannelId)) {
            dependencies.channels.endUnreadHold();
        }

        // The rows clear at once, in one list, each to the newest message it holds; the answer
        // settles each at the room's own newest.
        const sentAt = dependencies.channels.saveSent();
        dependencies.channels.applyMarkReads(rows
            .filter(row => row.last_message_id !== null)
            .map(row => ({ channelId: row.channel_id, result: { read_cursor: row.last_message_id, last_message_id: row.last_message_id, is_marked_unread: false } })), sentAt);

        // the call's own key names
        /* eslint-disable-next-line @typescript-eslint/naming-convention */
        const result = await dependencies.call("chat_mark_all_read", { p_channel_ids: rows.map(row => row.channel_id) });
        const moved = result.ok ? (result.data as { rows?: unknown } | null)?.rows : undefined;
        if (!result.ok || !Array.isArray(moved)) {
            // What the rows showed before the clear may be older than a reload that landed while
            // the call was out, and the platform may hold the mark though its answer was lost, so
            // the sidebar is read again rather than a snapshot put back over either.
            settleVisit();
            dependencies.reload();
            const ids = new Set(rows.map(row => row.channel_id));
            const again = (): SidebarRow[] => isOne
                ? rows.map(row => dependencies.channels.rowOf(row.channel_id) ?? row)
                : dependencies.channels.listed.filter(row => !row.hidden && ids.has(row.channel_id));
            dependencies.notify({
                code: "mark-all-failed",
                text: isOne ? "Couldn't mark it as read." : "Couldn't mark them as read.",
                icon: "alert",
                tone: "failure",
                action: { label: "Try again", onPress: () => void mark(again(), isOne) },
                // carried so the toast is held while the whole chat's connection state explains it
                error: result.ok ? undefined : result.error
            });
            return;
        }

        // Each room the platform moved is settled as a save's answer, all in one list; one it did
        // not move was read already, on another device, and stays as cleared.
        const saves: ReadSave[] = (moved as Array<Partial<MarkReadResult & Record<"channel_id", unknown>>>)
            .filter(answer => typeof answer?.channel_id === "string")
            .map(answer => ({
                channelId: answer.channel_id as string,
                result: savedOf(answer)
            }));
        dependencies.saved(saves, sentAt);
        settleVisit();
        if (isOne) {
            return;
        }
        const count = saves.length;

        dependencies.notify({
            code: "mark-all-read",
            text: count === 0 ? "Everything is read" : `Marked ${count} conversation${count === 1 ? "" : "s"} as read`,
            icon: "checks"
        });
    }

    return {
        state,
        ask,
        cancel: (): void => {
            state.isAsking = false;
        },
        confirm,
        readOne: async (channelId: string): Promise<void> => {
            if (!dependencies.isConnectionDown()) {
                const view = dependencies.view();
                await mark(dependencies.channels.listed.filter(row => row.channel_id === channelId && isShownUnread(row, view)), true);
            }
        },
        attach: (targets: PageEventTargets): (() => void) => {
            // Shift+Esc, on every system: Ctrl+Esc is the Windows Start menu. In a text box the key
            // is the box's own.
            const onKeydown = (event: unknown): void => {
                const key = event as Pick<KeyboardEvent, "key" | "shiftKey" | "ctrlKey" | "altKey" | "metaKey" | "target" | "preventDefault">;
                if (key.key !== "Escape" || !key.shiftKey || key.ctrlKey || key.altKey || key.metaKey || isTypingTarget(key.target)) {
                    return;
                }

                key.preventDefault();
                ask();
            };

            targets.window.addEventListener("keydown", onKeydown);
            return () => targets.window.removeEventListener("keydown", onKeydown);
        }
    };
}

// #endregion Mark all read
