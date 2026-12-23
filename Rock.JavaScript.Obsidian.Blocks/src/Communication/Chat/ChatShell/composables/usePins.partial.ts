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
// The Pinned panel's list: a room's pins, held only while the panel is open, so its lifetime is the
// panel's and not the conversation's. It is read whole, newest pin first, with the room's revision
// it was read at, and kept current by the room's live events: an unpin dims its row in place until
// the next open, so taking it back is one press away; a pin reads the list again, since the event
// names no one and the list names who pinned; a pinned message deleted or hidden leaves the list,
// and an edit reaches its words. An answer for a room the panel has since left is dropped.
//
// Who pinned a message is named by the platform only where the reader may see them named; a
// pinner or an author the reader blocks while the list is open is unnamed here in place.

import { reactive } from "vue";
import { maskHeld, MessageMask } from "../heldMessage.partial";
import { CallResult } from "../platformCall.partial";
import { MessageRevisions, revOf } from "../revisions.partial";
import { ChatError, MessagePinnedEvent, PinListPage, PinRow, TimelineMessage } from "../types.partial";

/** What the list holds, for the panel to draw. */
export type PinsState = {
    /** The room the list is of; null while the panel is closed. */
    channelId: string | null;

    /** The room's pins, newest pin first, rows unpinned since the open kept in their place. */
    rows: PinRow[];

    /** The rows unpinned since the open, drawn dimmed with "Unpinned" until the next open. */
    unpinnedIds: number[];

    /** The first read is out with nothing of it on screen yet. */
    isLoading: boolean;

    /** Why the last read failed, or null. */
    error: ChatError | null;

    /** The room's revision the list was read at; a pin at or under it is already in the list. */
    rev: number | null;
};

/** What the list reaches outside itself. */
export type PinsDependencies = {
    revisions?: MessageRevisions;
    /** The shell's one call path. */
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** What the reader may see of a message, as every holder masks what it holds. */
    mask: MessageMask;

    /** Whether the reader blocks a person, whose name a pinner then loses. */
    isBlocked: (personAliasGuid: string) => boolean;

    /** Pins or unpins a message through the message's actions, which mark every copy and toast. */
    setPinned: (channelId: string, message: TimelineMessage, isPinned: boolean) => Promise<boolean>;
};

/** The Pinned panel's list. */
export type Pins = {
    state: PinsState;

    /** Reads a room's pins afresh, as the panel opens on it or follows the conversation there. */
    open: (channelId: string) => Promise<void>;

    /** Lets go of the list as the panel closes. */
    close: () => void;

    /** Lays a live event of a room over the list, when it is that room's. */
    applyEvent: (channelId: string, event: string, payload: unknown) => void;

    /** Unpins a row's message from the panel: dimmed at once, brought back if refused. */
    unpin: (messageId: number) => Promise<void>;

    /** Reads the open list again, after the connection came back. */
    resync: () => void;

    /** The people blocked gained someone: each row and pinner is masked again, in place. */
    remask: () => void;

    /** Ends the list for good. */
    stop: () => void;
};

/**
 * Creates the Pinned panel's list.
 *
 * @param dependencies What the list reaches outside itself.
 *
 * @returns The list.
 */
export function createPins(dependencies: PinsDependencies): Pins {
    const state = reactive<PinsState>({ channelId: null, rows: [], unpinnedIds: [], isLoading: false, error: null, rev: null }) as PinsState;

    const revisions = dependencies.revisions ?? new MessageRevisions();
    const retained = (row: PinRow): boolean => !row.deleted_at && (row.visibility ?? "visible") === "visible";
    revisions.register(dependencies.mask, (channelId, id, update) => {
        const row = state.channelId === channelId && state.rows.find(pin => pin.id === id);
        if (row) {
            // Dimming a pin leaves its date and position intact until the panel closes.
            const pinnedAt = row.pinned_at;
            update(row);
            row.pinned_at ??= pinnedAt;
            if (!retained(row)) {
                drop(id);
            }
        }
    },
    (channelId, isRefused) => {
        if (isRefused && state.channelId === channelId) {
            readTurn++;
            state.rows = [];
        }
    });

    let isStopped = false;

    // Each read takes the next number, and only the newest lands: a read for a room the panel has
    // left, or one a newer read overtook, is dropped.
    let readTurn = 0;

    /** The pinner of a row as the reader may see them: no name for someone they block. */
    function maskPinner(row: PinRow): void {
        const by = row.pinned_by;
        if (by && (by.nick_name !== null || by.last_name !== null || by.avatar_url !== null) && dependencies.isBlocked(by.person_alias_guid)) {
            row.pinned_by = { person_alias_guid: by.person_alias_guid, nick_name: null, last_name: null, avatar_url: null };
        }
    }

    /**
     * Reads the room's list. A read while the panel is open keeps the rows unpinned since the open
     * in their place, as the list read again holds them no more; the first read of an open starts
     * the list afresh.
     */
    async function read(channelId: string, isFresh: boolean): Promise<void> {
        const turn = ++readTurn;
        const asked = revisions.sequence;
        if (isFresh) {
            state.rows = [];
            state.unpinnedIds = [];
            state.rev = null;
            state.isLoading = true;
        }
        state.error = null;

        const result = await dependencies.call("chat_list_pins", { p_channel_id: channelId });
        if (isStopped || turn !== readTurn || state.channelId !== channelId) {
            return;
        }

        state.isLoading = false;
        if (!result.ok) {
            state.error = result.error;
            return;
        }

        const page = (result.data ?? {}) as Partial<PinListPage>;
        // a row with no pin date was unpinned since the list was read
        const pins = (page.pins ?? []).map(row => dependencies.mask(revisions.read(channelId, row, revOf(page), asked))).filter(row => retained(row) && row.pinned_at);
        pins.forEach(maskPinner);
        const fetched = new Set(pins.map(row => row.id));
        const kept = state.rows.filter(row => state.unpinnedIds.includes(row.id) && !fetched.has(row.id));
        state.rows = [...pins, ...kept].sort((a, b) => (b.pinned_at ?? "").localeCompare(a.pinned_at ?? ""));
        state.unpinnedIds = state.unpinnedIds.filter(id => !fetched.has(id));
        state.rev = revOf(page);
    }

    /** Takes a row out of the list, a pinned message deleted or hidden. */
    function drop(messageId: number): void {
        state.rows = state.rows.filter(row => row.id !== messageId);
        state.unpinnedIds = state.unpinnedIds.filter(id => id !== messageId);
    }

    /** Dims a row as unpinned, once. */
    function markUnpinned(messageId: number): void {
        if (state.rows.some(row => row.id === messageId) && !state.unpinnedIds.includes(messageId)) {
            state.unpinnedIds = [...state.unpinnedIds, messageId];
        }
    }

    return {
        state,

        open: (channelId: string): Promise<void> => {
            if (isStopped) {
                return Promise.resolve();
            }

            state.channelId = channelId;
            return read(channelId, true);
        },

        close: (): void => {
            readTurn++;
            state.channelId = null;
            state.rows = [];
            state.unpinnedIds = [];
            state.isLoading = false;
            state.error = null;
            state.rev = null;
        },

        applyEvent: (channelId: string, event: string, payload: unknown): void => {
            if (isStopped || state.channelId === null || channelId !== state.channelId) {
                return;
            }

            const id = (payload as { id?: unknown } | null)?.id;
            if (typeof id !== "number") {
                return;
            }

            if (event === "message.pinned") {
                // A list read at or after a change already shows it, or something newer: an unpin
                // heard late is older than a pin the list holds since, and a pin is in it already.
                const rev = revOf(payload);
                if (rev !== null && state.rev !== null && rev <= state.rev) {
                    return;
                }

                // An unpin dims its row; a pin names no one, so the list is read again for who pinned it.
                if ((payload as MessagePinnedEvent).pinned_at === null) {
                    markUnpinned(id);
                }
                else {
                    void read(channelId, false);
                }
                return;
            }

            revisions.apply(channelId, event, payload);
        },

        unpin: async (messageId: number): Promise<void> => {
            const channelId = state.channelId;
            const row = state.rows.find(r => r.id === messageId);
            if (isStopped || !channelId || !row) {
                return;
            }

            markUnpinned(messageId);
            const isUnpinned = await dependencies.setPinned(channelId, row, false);
            if (!isUnpinned && state.channelId === channelId) {
                state.unpinnedIds = state.unpinnedIds.filter(id => id !== messageId);
            }
        },

        resync: (): void => {
            if (!isStopped && state.channelId) {
                void read(state.channelId, false);
            }
        },

        remask: (): void => {
            maskHeld(state.rows, dependencies.mask);
            state.rows.forEach(maskPinner);
        },

        stop: (): void => {
            isStopped = true;
            readTurn++;
        }
    };
}
