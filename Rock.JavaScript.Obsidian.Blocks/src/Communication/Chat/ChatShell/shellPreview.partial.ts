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
// Browse's preview read: the newest page of the room Browse previews beside the conversation on
// screen, held in the shell's state for the preview's feed. It keeps its own record of the visit
// (the room it reads, which read is newest, the pages it read that no live topic keeps current),
// so it is the one owner of every read a preview makes, whatever asks for it.
//
// That makes it the one gate on a Chat Administrator's reading of a private channel they are not
// in: every ask for the preview (a row chosen, keyboard focus, a join that landed, Try again) comes
// here, and a gated room reads nothing, no history, no facts, until the administrator's Read has
// recorded their first read, which the platform's own check then keys on.
import { classifyPlatformError } from "./errors.partial";
import type { Timelines } from "./composables/useHistory.partial";
import type { Rooms } from "./composables/useRooms.partial";
import type { CallResult } from "./platformCall.partial";
import type { ShellState } from "./shell.partial";
import { ChatError } from "./types.partial";

/** What the preview read reads from the shell. */
export type ShellPreviewDependencies = {
    state: ShellState;

    /** The timelines the preview's pages are read into, as every room's are. */
    timelines: Timelines;

    /** Browse's rooms, whose rows say which private channel waits for a Chat Administrator's Read. */
    rooms: Pick<Rooms, "isPreviewGated" | "adminRead">;

    /** The shell's one call path, for the Read. */
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** Tells the person about a failure. */
    report: (error: ChatError) => void;

    /** Whether the shell has stopped or its session ended, after which nothing more is read. */
    isStopped: () => boolean;
};

/** Browse's preview read, as the shell joins it to the rest. */
export type ShellPreview = {
    /** Reads the room Browse previews, or with null ends the visit; the shell's readPreview. */
    readPreview: (channelId: string | null) => Promise<void>;

    /** A Chat Administrator's Read of the gated room previewed; the shell's readAsAdministrator. */
    readAsAdministrator: (channelId: string) => Promise<void>;
};

/**
 * Creates Browse's preview read.
 *
 * @param dependencies What the preview read reads from the shell.
 *
 * @returns The read.
 */
export function createShellPreview(dependencies: ShellPreviewDependencies): ShellPreview {
    const { state, timelines, rooms, call, report, isStopped } = dependencies;

    /** The room Browse previews beside the conversation on screen, which the next preview lets go. */
    let previewedChannelId: string | null = null;

    /** Each read of the preview moves this on, so only the newest read's answer is held in its state. */
    let previewAsk = 0;

    /**
     * The rooms whose page the preview read this visit, which no live topic keeps current: moving
     * back to one reads nothing, and the visit's end drops them all. A room held before the
     * preview read it is not among them, and is kept.
     */
    const previewRead = new Set<string>();

    async function readPreview(channelId: string | null): Promise<void> {
        const before = previewedChannelId;
        previewedChannelId = channelId;
        const ask = ++previewAsk;
        // The room on screen keeps its own catch-up; any other is let go, so its answer lands nothing.
        if (before && before !== channelId && before !== state.activeChannelId) {
            timelines.leave(before);
        }

        if (!channelId) {
            for (const read of previewRead) {
                if (read !== state.activeChannelId) {
                    timelines.forget(read);
                }
            }
            previewRead.clear();
            state.preview = { channelId: null, isLoading: false, error: null };
            return;
        }

        // A private channel the administrator is not in and has not read waits for their Read: its
        // summary is drawn from the list, and nothing of the room itself is asked.
        if (rooms.isPreviewGated(channelId)) {
            state.preview = { channelId, isLoading: false, error: null, isGated: true };
            return;
        }

        // The room on screen is held and live already, and a room this visit read is held as
        // it was read; Try again, or a join that landed, asks for the same room and reads it.
        const timeline = timelines.state(channelId);
        const isHeld = channelId === state.activeChannelId || (channelId !== before && previewRead.has(channelId) && timeline.isLoaded);
        if (isStopped() || isHeld) {
            state.preview = { channelId, isLoading: false, error: null };
            return;
        }

        if (!timeline.isLoaded) {
            previewRead.add(channelId);
        }
        state.preview = { channelId, isLoading: true, error: null };
        try {
            await timelines.loadNewest(channelId);
            if (ask === previewAsk) {
                state.preview = { channelId, isLoading: false, error: null };
            }
        }
        catch (thrown) {
            // A preview let go has nothing left to say.
            if (ask !== previewAsk) {
                return;
            }

            const error = classifyPlatformError(thrown);
            state.preview = { channelId, isLoading: false, error };
            report(error);
        }
    }

    async function readAsAdministrator(channelId: string): Promise<void> {
        const preview = state.preview;
        // Only the gated room on show is read, and only once at a time.
        if (isStopped() || preview.channelId !== channelId || !preview.isGated || preview.isLoading) {
            return;
        }

        state.preview = { channelId, isLoading: true, error: null, isGated: true };
        const result = await call("chat_read_as_administrator", { p_channel_id: channelId });
        if (isStopped()) {
            return;
        }

        if (!result.ok) {
            // The refusal stays in the gate's place, where it was asked; a preview let go says nothing.
            if (state.preview.channelId === channelId) {
                state.preview = { channelId, isLoading: false, error: result.error, isGated: true };
            }
            return;
        }

        // The first read is recorded whatever the preview does now, so the room is open from here;
        // the platform records no time for a room already open to the person, which reads as well.
        const readAt = (result.data as { read_at?: unknown } | null)?.read_at;
        rooms.adminRead(channelId, typeof readAt === "string" ? readAt : null);
        if (state.preview.channelId === channelId) {
            await readPreview(channelId);
        }
    }

    return { readPreview, readAsAdministrator };
}
