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
// hidden. It has its own state (Rock's title kept aside) and its own listener on the page, so it
// lives beside the shell rather than inside it.
import { watch } from "vue";
import type { PageEventTargets } from "./composables/useMarkRead.partial";
import type { ChannelStore } from "./stores/channelStore.partial";
import type { ShellState } from "./shell.partial";
import type { SidebarRow } from "./types.partial";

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
     * What waits in a room, as the phone app's icon counts it: a conversation between people is
     * addressed to them, so it counts once however many messages it holds; a channel counts only
     * its mentions by name, as a mention push does. One not joined has no reading of theirs to be
     * behind.
     */
    function waitingIn(row: SidebarRow): number {
        if (!row.is_member) {
            return 0;
        }
        return row.room_kind === "channel" ? row.mention_count ?? 0 : row.is_unread ? 1 : 0;
    }

    /** What waits for the person, the room being read left out. */
    function waiting(): number {
        return channels.rows.reduce((sum, row) => sum + (isReadHere(row.channel_id) ? 0 : waitingIn(row)), 0);
    }

    /**
     * What waits in the room being read, which nobody reads while the page is hidden. Its row holds
     * every arrival this tab heard there until it is seen, so it counts by the same rule as the rest.
     */
    function waitingInOpen(): number {
        const openId = state.activeChannelId;
        const row = openId !== null && isReadHere(openId) ? channels.rowOf(openId) : undefined;
        return row ? waitingIn(row) : 0;
    }

    // The tab's title counts what waits while the page is hidden, "(3) Chat", so a person in
    // another tab sees it; Rock's icon is never touched. Rock's own title is kept from the first
    // count drawn and given back when the page is seen or the person signs out.
    let rockTitle: string | null = null;

    /** Draws the tab's title for the page as it now is. */
    function drawTitle(): void {
        const page = dependencies.document;
        if (page.visibilityState !== "hidden" || isStopped()) {
            if (rockTitle !== null) {
                page.title = rockTitle;
                rockTitle = null;
            }
            return;
        }

        const count = waiting() + waitingInOpen();
        if (count === 0 && rockTitle === null) {
            return;
        }
        rockTitle ??= page.title ?? "";
        page.title = count > 0 ? `(${count}) ${rockTitle}` : rockTitle;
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

    return { waiting, drawTitle, attachTitle };
}
