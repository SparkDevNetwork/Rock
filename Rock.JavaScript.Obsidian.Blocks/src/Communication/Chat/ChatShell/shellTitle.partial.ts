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
// What waits for the person, counted: the app icon's count, and the tab's title while the page is
// hidden. It has its own state (Rock's title kept aside, the open room's count while nobody reads
// it) and its own listener on the page, so it lives beside the shell rather than inside it.
import { reactive, watch } from "vue";
import type { PageEventTargets } from "./composables/useMarkRead.partial";
import type { ChannelStore } from "./stores/channelStore.partial";
import type { ShellState } from "./shell.partial";

/** What the count reads from the shell. */
export type ShellTitleDependencies = {
    state: ShellState;

    /** The sidebar's rows, which say what waits in each room. */
    channels: ChannelStore;

    /** The page whose title is drawn and whose visibility is heard. */
    document: PageEventTargets["document"];

    /** Whether the shell has stopped or its session ended, which gives Rock's own title back. */
    isStopped: () => boolean;
};

/** What waits for the person, as the shell joins it to the rest. */
export type ShellTitle = {
    /** The app icon's count: each unread conversation between people, and each channel's mentions by name. */
    waiting: () => number;

    /** A signal on the person's own topic, heard for the room left open while the page is hidden. */
    hearInOpen: (event: string, payload: unknown) => void;

    /** Draws the tab's title for the page as it now is. */
    drawTitle: () => void;

    /** Keeps the tab's title drawn from sign-in to sign-out. Returns what stops it. */
    attachTitle: () => () => void;
};

/**
 * Creates the count of what waits for the person.
 *
 * @param dependencies What the count reads from the shell.
 *
 * @returns The count, the title's drawing and its listener.
 */
export function createShellTitle(dependencies: ShellTitleDependencies): ShellTitle {
    const { state, channels, isStopped } = dependencies;

    /**
     * The open room while nothing covers it, which is being read: the frame's word on its panes,
     * the same the sidebar draws its open row by. One open under a full view or behind a phone's
     * list or thread counts by what it holds, as any room not open does.
     */
    function isReadHere(channelId: string | null): boolean {
        return channelId !== null && channelId === state.activeChannelId && !state.hiddenPanes.conversation;
    }

    /**
     * What waits for the person, as the phone app's icon counts it: a conversation between people
     * is addressed to them, so it counts once however many messages it holds; a channel counts
     * only its mentions by name, as a mention push does. The room being read is left out, and one
     * not joined has no reading of theirs to be behind.
     */
    function waiting(): number {
        return channels.rows.reduce((sum, row) => {
            if (!row.is_member || isReadHere(row.channel_id)) {
                return sum;
            }
            return sum + (row.room_kind === "channel" ? row.mention_count ?? 0 : row.is_unread ? 1 : 0);
        }, 0);
    }

    // The tab's title counts what waits while the page is hidden, "(3) Chat", so a person in
    // another tab sees it; Rock's icon is never touched. Rock's own title is kept from the first
    // count drawn and given back when the page is seen or the person signs out.
    let rockTitle: string | null = null;

    // The room left open is read by nobody while the page is hidden, though the count of what waits
    // leaves it out, as it does the room on screen: the messages that count in it meanwhile, the first new one of a conversation between
    // people and each naming the person in a channel, by the same rule as the icon. Emptied when
    // the page is seen, since the person is then reading it.
    const awayInOpen = reactive({ channelId: null as string | null, ids: new Set<number>() });

    /** The open room's count while the page is hidden; a covered one already counts in what waits. */
    function waitingInOpen(): number {
        const channelId = awayInOpen.channelId;
        if (channelId === null || !isReadHere(channelId)) {
            return 0;
        }
        const isChannel = channels.roomKindOf(channelId) === "channel";
        return isChannel ? awayInOpen.ids.size : Math.min(awayInOpen.ids.size, 1);
    }

    /** Draws the tab's title for the page as it now is. */
    function drawTitle(): void {
        const page = dependencies.document;
        if (page.visibilityState !== "hidden" || isStopped()) {
            if (rockTitle !== null) {
                page.title = rockTitle;
                rockTitle = null;
            }
            awayInOpen.channelId = null;
            awayInOpen.ids.clear();
            return;
        }

        const count = waiting() + waitingInOpen();
        if (count === 0 && rockTitle === null) {
            return;
        }
        rockTitle ??= page.title ?? "";
        page.title = count > 0 ? `(${count}) ${rockTitle}` : rockTitle;
    }

    /**
     * A signal on the person's own topic, heard for the room left open while the page is hidden:
     * the count of what waits leaves the open room out, as the sidebar draws it plain, so the
     * title counts here what arrives in it while nobody is reading it.
     */
    function hearInOpen(event: string, payload: unknown): void {
        // the signal's own key names
        /* eslint-disable-next-line @typescript-eslint/naming-convention */
        const signal = payload as { channel_id?: unknown, message_id?: unknown, read_cursor?: unknown, in_channel?: unknown, all?: unknown } | null;
        const openId = state.activeChannelId;
        if (dependencies.document.visibilityState !== "hidden" || openId === null || signal?.channel_id !== openId) {
            return;
        }

        if (awayInOpen.channelId !== openId) {
            awayInOpen.channelId = openId;
            awayInOpen.ids.clear();
        }

        // read in another tab or on another device meanwhile
        if (event === "channel.read" && typeof signal.read_cursor === "number") {
            const cursor = signal.read_cursor;
            [...awayInOpen.ids].filter(id => id <= cursor).forEach(id => awayInOpen.ids.delete(id));
            return;
        }

        if (typeof signal.message_id !== "number") {
            return;
        }
        const isChannel = channels.roomKindOf(openId) === "channel";
        // a channel's unread says nothing until it names the person; a conversation's says it all
        if (isChannel ? event === "channel.mention" && signal.in_channel === true && signal.all !== true : event === "channel.unread") {
            awayInOpen.ids.add(signal.message_id);
        }
    }

    /** Keeps the tab's title drawn from sign-in to sign-out. Returns what stops it. */
    function attachTitle(): () => void {
        const page = dependencies.document;
        const stopWatch = watch(() => waiting() + waitingInOpen(), drawTitle);
        page.addEventListener("visibilitychange", drawTitle);
        return () => {
            stopWatch();
            page.removeEventListener("visibilitychange", drawTitle);
        };
    }

    return { waiting, hearInOpen, drawTitle, attachTitle };
}
