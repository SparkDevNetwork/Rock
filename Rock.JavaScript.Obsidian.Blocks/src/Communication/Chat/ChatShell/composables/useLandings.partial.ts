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
// The frame's landings on one message that may not be drawn yet: a reply a push's tap or a link
// names, opened in its thread, the original a quote jumps to, a message a search, the inbox, a
// pin or a link opens in its conversation, and the first unread the unread strip opens it at. A message the conversation does not hold, however far
// back, is opened in a window around it; one the conversation does not have says so, itself, so
// every list that lands there says it the same way and once. A reply fetches at most a few older
// pages of its thread. Each look checks that the view it started in is still there and that no
// landing has been asked for since, so only the newest lands.
//
// Kept apart from the frame, which opens and closes the drawer they land in, since a landing has a
// lifetime of its own: it outlives the move that asked for it, across the pages it waits on.

import { nextTick, ref, Ref, watch } from "vue";
import type { ToastNotice } from "../components/errorToast.partial.obs";
import { isGone } from "../heldMessage.partial";
import { ChatShell } from "../shell.partial";
import type { WindowCheck } from "./useHistory.partial";
import type { ThreadOrigin } from "./usePanelsView.partial";
import { TimelineMessage } from "../types.partial";
import { ThreadPlace } from "./useThreads.partial";

// #region Types

/** A thread to open in a conversation, at a reply when it names one: from a push's tap, a link, or a message's own thread. */
export type ReplyLanding = ThreadPlace & { channelId: string };

/** How a landing in a conversation ended: as the window it may open ends, its message held, not there, or overtaken or failed. */
export type LandingCheck = WindowCheck;

/** Where a landing on a reply stands after a look: its reply is held, an older page may hold it, or it is over. */
type ReplyCheck = "held" | "more" | "stop";

/** What the landings read of the frame, which opens and closes the drawer they land in. */
export type LandingDependencies = {
    /** The block's shell, read on every use since a birthdate replaces it. */
    shell: Readonly<Ref<ChatShell>>;

    activeChannelId: Readonly<Ref<string | null>>;

    isPhone: Readonly<Ref<boolean>>;

    /** Opens a thread in the drawer, keeping the list it was opened from. */
    openThreadDrawer: (channelId: string, rootId: number, origin: ThreadOrigin) => Promise<void>;

    closeThreadDrawer: () => void;

    /**
     * Puts away a panel laid over the conversation as a sheet, without moving focus, which the
     * landing takes: what a landing in the conversation lands on would be beneath it.
     */
    uncoverConversation: () => void;

    /** Counts every thread opened or left, so a landing can tell the drawer it started in is gone. */
    threadOpenCount: () => number;

    /** Shows a toast that is not a failure, one per code: a landing too far back says so. */
    showNotice: (notice: ToastNotice) => void;
};

/** The landings, and the message each view scrolls to and puts the ring round. */
export type Landings = {
    /** The reply the drawer scrolls to and puts the ring round once it holds it, or null. */
    landingReplyId: Ref<number | null>;

    /**
     * The message the feed scrolls to and puts the ring round once its timeline holds it, or null. A landing
     * from elsewhere names it as its conversation opens, before it is held, so the feed waits.
     */
    landingMessageId: Ref<number | null>;

    /**
     * Opens a thread at a reply, or at its newest, having said so, when the pages a landing
     * fetches ran out still looking.
     */
    landOnReply: (landing: ReplyLanding, origin?: ThreadOrigin) => Promise<void>;

    onJump: (messageId: number, isFromThread: boolean) => Promise<void>;

    /**
     * Opens a conversation, as a sidebar row does, and lands on a message in it, however far back.
     * Answers "held" once it landed; "missing", having said so, when the conversation has no such
     * message; "stop" when it was overtaken or a fetch failed.
     */
    landInConversation: (channelId: string, messageId: number) => Promise<LandingCheck>;

    /**
     * The unread strip's press, its first unread older than every message the conversation on
     * screen holds: lands on that message, in a window around it, as a hit far back is. The
     * message is named first, so the feed drawn for the window paints there rather than at its
     * newest. A first unread hidden, deleted or from someone blocked since the page was read
     * lands on the first message after it, which the New divider stands above by the same rule;
     * with none after it the conversation stays as it is and nothing is said, since the press
     * asked for where reading stopped, not for a message.
     */
    landOnUnread: (channelId: string, messageId: number) => Promise<LandingCheck>;

    /**
     * Whether the landing named is the unread strip's: the feed puts the New divider at its top
     * and puts no ring round it, where any other landing is a find brought to the middle with one.
     */
    isLandingUnread: Readonly<Ref<boolean>>;

    /**
     * Whether the newest landing asked for a message that was deleted, so the one named stands
     * beside where it was: the person is brought to its place and told, and nothing is ringed as found.
     */
    isLandingBeside: Readonly<Ref<boolean>>;

    /**
     * Leaves the conversation's window for its newest messages: Jump to latest, a send, and Up's
     * edit. The landing goes with it, so the feed drawn for the live timeline never waits for a
     * message it will not hold. Left from the keyboard, the focus goes to the newest row.
     */
    leaveWindow: (channelId: string, isFocusKept?: boolean) => void;

    /**
     * Whether the feed drawn at the newest gives its newest row focus as it paints: Jump to latest
     * had focus as it left the window, and goes with the feed it was drawn in. Until the next
     * landing, leave or room.
     */
    isNewestFocused: Ref<boolean>;
};

// #endregion Types

/** A landing on a reply fetches at most this many older pages of its thread before it stays at the newest. */
const maxLandingOlderPages = 2;

/** What a landing on a reply says when it is further back than the pages it fetches. */
export const tooFarBackNotice: ToastNotice = { code: "mention-too-far-back", text: "That message is too far back to jump to.", icon: "alert" };

/**
 * What a landing in a conversation says when the conversation has no such message: one deleted for
 * good, another room's, or a link typed wrong, alike, so a link never says which.
 */
export const messageMissingNotice: ToastNotice = { code: "message-missing", text: "That message isn't available.", icon: "alert" };

/**
 * Creates the frame's landings.
 *
 * @param dependencies What the landings read of the frame.
 *
 * @returns The landings and what each view lands on.
 */
export function useLandings(dependencies: LandingDependencies): Landings {
    const { shell, activeChannelId, isPhone, openThreadDrawer, closeThreadDrawer, uncoverConversation, threadOpenCount, showNotice } = dependencies;

    const landingReplyId = ref<number | null>(null);
    const landingMessageId = ref<number | null>(null);
    const isLandingUnread = ref(false);
    const isLandingBeside = ref(false);
    const isNewestFocused = ref(false);

    /** The conversation the newest landing was asked in, which it belongs to. */
    let landingChannelId: string | null = null;

    /** Counts every landing asked for, so one that a newer landing or a leave ended stops looking. */
    let landingCount = 0;

    // A landing belongs to its conversation: once the person leaves it the landing ends and its
    // message goes, so coming back before its look finishes, or a feed drawn for the conversation
    // again later, neither waits for it nor lands on it.
    watch(activeChannelId, channelId => {
        // a focus handed to one conversation's newest row is not another's
        isNewestFocused.value = false;
        if (landingChannelId !== null && channelId !== landingChannelId) {
            landingCount++;
            landingMessageId.value = null;
            landingChannelId = null;
        }
    });

    /**
     * Numbers a new landing and records the conversation it belongs to, before anything it awaits,
     * so the open it asks for is not a leave. The message an earlier landing named goes, and so
     * does a window still opening for it, since only the newest lands: this one may need no window
     * of its own, and the older one's would then replace what it landed in.
     */
    function beginLanding(channelId: string | null): number {
        if (landingChannelId !== null) {
            shell.value.timelines.stopOpening(landingChannelId);
        }
        landingChannelId = channelId;
        landingMessageId.value = null;
        isLandingUnread.value = false;
        isLandingBeside.value = false;
        isNewestFocused.value = false;
        return ++landingCount;
    }

    /**
     * A quote asked to jump to the message it quotes. In a thread, a reply the drawer holds is
     * landed on there; anything else is in the conversation, which a phone brings back to the
     * front and a tablet uncovers, opened in a window around it when the timeline does not hold it.
     */
    async function onJump(messageId: number, isFromThread: boolean): Promise<void> {
        const thisLanding = beginLanding(activeChannelId.value);
        const thread = shell.value.threads.state.thread;
        const quoted = isFromThread ? thread?.replies.find(reply => reply.id === messageId) : undefined;
        if (thread && quoted) {
            // Let go first, so a second jump to the reply the drawer last landed on lands again.
            landingReplyId.value = null;
            await nextTick();
            if (thisLanding === landingCount) {
                landingReplyId.value = placeOf(thread.replies, quoted);
            }
            return;
        }

        const channelId = activeChannelId.value;
        if (!channelId) {
            return;
        }

        if (isFromThread && isPhone.value) {
            closeThreadDrawer();
        }
        uncoverConversation();

        await landInFeed(channelId, messageId, thisLanding);
    }

    /**
     * Opens a thread at a reply. A push or a link is about a recent reply, so the newest page
     * nearly always holds it; when not, a few older pages are fetched before the drawer simply
     * stays at the newest and the landing says the reply is too far back, itself, so every way to
     * a reply says it the same way and once. Each await checks the drawer is still the one this opened, so one
     * closed or replaced meanwhile asks for nothing more and marks nothing. A reply opened from
     * a list keeps the list to go back to.
     */
    async function landOnReply(landing: ReplyLanding, origin: ThreadOrigin = null): Promise<void> {
        const thisLanding = beginLanding(landing.channelId);
        // Let go first, and let the drawer see it before landing, so a landing on the reply it
        // last landed on lands again, in the thread already open as in one newly opened.
        landingReplyId.value = null;
        const opened = openThreadDrawer(landing.channelId, landing.rootId, origin);
        const thisOpen = threadOpenCount();
        await opened;
        await nextTick();

        const threads = shell.value.threads;
        const check = await loadUntilHeld(() => {
            const thread = threads.state.thread;
            if (thisLanding !== landingCount || thisOpen !== threadOpenCount() || !thread || thread.rootId !== landing.rootId || landing.messageId === null) {
                return "stop";
            }

            const reply = thread.replies.find(held => held.id === landing.messageId);
            if (reply) {
                landingReplyId.value = placeOf(thread.replies, reply);
                return "held";
            }

            // A failed page is shown in the drawer; trying again here would only repeat it.
            return !thread.hasMore || thread.error || thread.olderError ? "stop" : "more";
        }, () => threads.loadOlderReplies());
        if (check === "more") {
            showNotice(tooFarBackNotice);
        }
    }

    /**
     * The message a landing names for the one it found: itself, or for one that was deleted, which
     * is drawn nowhere, the one that stands at its place, the first after it, else the last before.
     * The person is told theirs is gone, unless they asked for a place rather than for a message.
     */
    function placeOf(held: readonly TimelineMessage[], found: TimelineMessage, isPlaceAsked: boolean = false): number | null {
        if (!isGone(found)) {
            return found.id;
        }

        if (!isPlaceAsked) {
            showNotice(messageMissingNotice);
        }
        isLandingBeside.value = true;
        const drawn = held.filter(message => !isGone(message));
        return (drawn.find(message => message.id > found.id) ?? drawn[drawn.length - 1])?.id ?? null;
    }

    /**
     * Lands on a message in the conversation on screen, as findInFeed does, and says so when the
     * conversation has no such message.
     *
     * @param thisLanding The landing's number, which must still be the newest at every look.
     */
    async function landInFeed(channelId: string, messageId: number, thisLanding: number): Promise<LandingCheck> {
        // The feed sees the message let go first, so a second landing on the message it last
        // landed on lands again.
        await nextTick();

        const check = await findInFeed(channelId, messageId, thisLanding);
        if (check === "missing") {
            showNotice(messageMissingNotice);
        }

        return check;
    }

    /**
     * Names the message for the feed once the rows it draws hold it: the window open, the live
     * timeline, with any window let go since the feed draws one or the other, or else a window
     * opened around it, one round trip however far back. A message the conversation does not
     * show, one deleted for good or a reply kept to its thread, is "missing". Stops when the person
     * has left the conversation or asked for another landing meanwhile.
     *
     * @param thisLanding The landing's number, which must still be the newest at every look.
     * @param isNextTaken Whether a message no longer there is stood in for by the first row after it, which the window opens at.
     */
    async function findInFeed(channelId: string, messageId: number, thisLanding: number, isNextTaken: boolean = false): Promise<LandingCheck> {
        const timelines = shell.value.timelines;
        const isCurrent = (): boolean => thisLanding === landingCount && activeChannelId.value === channelId;
        if (!isCurrent() || !timelines.state(channelId).isLoaded) {
            return "stop";
        }

        const isInWindow = !!timelines.windowOf(channelId)?.messages.some(message => message.id === messageId);
        if (!isInWindow && timelines.state(channelId).messages.some(message => message.id === messageId)) {
            // a window drawn, or one still opening for an earlier landing, gives way to the live timeline
            timelines.closeWindow(channelId);
        }
        else if (!isInWindow) {
            const check = await timelines.openWindow(channelId, messageId, isNextTaken);
            if (check !== "held" || !isCurrent()) {
                return isCurrent() ? check : "stop";
            }
        }

        // The message itself once held; a stand-in's window starts its rows from the id up at the
        // row that followed it, so the first row held from the id is the one the window opened at.
        const held = timelines.windowOf(channelId)?.messages ?? timelines.state(channelId).messages;
        const found = held.find(message => message.id >= messageId);
        landingMessageId.value = found ? placeOf(held, found, isNextTaken) : messageId;
        return "held";
    }

    /**
     * Opens a conversation as a sidebar row does, waiting for an open of it already under way,
     * then lands on a message in it. The landing is numbered as it is asked, before the open, so
     * one asked for later is never overtaken by this one's open finishing after it. The message
     * is named before the open, so the conversation's feed keeps its skeleton until it is held
     * rather than painting the newest page first; a landing that does not land lets it go, and
     * the feed paints the newest page. Every landing here, a pin's, a result's, a mention's or a
     * link's, uncovers the conversation at once, before its open, so its focus never goes beneath
     * a sheet.
     */
    async function landInConversation(channelId: string, messageId: number): Promise<LandingCheck> {
        uncoverConversation();
        const thisLanding = beginLanding(channelId);
        // The feed sees the message let go first, so a landing on the message it last landed on
        // lands again.
        await nextTick();
        if (thisLanding !== landingCount) {
            return "stop";
        }

        landingMessageId.value = messageId;
        await shell.value.selectChannel(channelId);
        const check = thisLanding === landingCount ? await findInFeed(channelId, messageId, thisLanding) : "stop";
        if (check !== "held" && thisLanding === landingCount) {
            landingMessageId.value = null;
        }

        // A message that is not there leaves the conversation at the newest, and says so.
        if (check === "missing" && thisLanding === landingCount) {
            showNotice(messageMissingNotice);
        }

        return check;
    }

    /**
     * Lands on the first unread for the unread strip. Numbered and named before the window opens,
     * as a landing from elsewhere is, after the feed has seen the last landing let go, so the feed
     * drawn for the window waits for the message rather than painting the window's newest first.
     */
    async function landOnUnread(channelId: string, messageId: number): Promise<LandingCheck> {
        const thisLanding = beginLanding(channelId);
        await nextTick();
        if (thisLanding !== landingCount) {
            return "stop";
        }

        landingMessageId.value = messageId;
        isLandingUnread.value = true;
        const check = await findInFeed(channelId, messageId, thisLanding, true);
        if (check !== "held" && thisLanding === landingCount) {
            landingMessageId.value = null;
            isLandingUnread.value = false;
        }

        return check;
    }

    function leaveWindow(channelId: string, isFocusKept: boolean = false): void {
        // ends a landing still looking too, so it never names its message after the window went
        landingCount++;
        landingMessageId.value = null;
        landingChannelId = null;
        isNewestFocused.value = isFocusKept;
        shell.value.timelines.closeWindow(channelId);
    }

    return { landingReplyId, landingMessageId, landOnReply, onJump, landInConversation, landOnUnread, isLandingUnread, isLandingBeside, leaveWindow, isNewestFocused };
}

/**
 * Looks for a landing's message, fetching at most a few older pages while the check says one
 * may hold it. The check lands the message itself once it is held, in the same step that
 * found the view unchanged, so a view replaced meanwhile is never landed in.
 *
 * @param check Looks once and says where the landing stands.
 * @param loadOlder Fetches the next older page.
 *
 * @returns The last look's answer: "more" when the pages ran out still looking.
 */
async function loadUntilHeld(check: () => ReplyCheck, loadOlder: () => Promise<void>): Promise<ReplyCheck> {
    let last = check();
    for (let olderPages = 0; last === "more" && olderPages < maxLandingOlderPages; olderPages++) {
        await loadOlder();
        last = check();
    }

    return last;
}
