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
// The Pinned panel's list, for as long as the panel is open: the room's pins as chat_list_pins
// answers them ({ pins, rev }, newest pin first, each a page message with pinned_at and its pinner
// as a person). It stays current live: an unpin dims its row in place until the next open, a pin
// reads the list again, and a pinned message deleted or hidden leaves it. It follows the open
// conversation, and an answer for a room left meanwhile is dropped.
import { createPins } from "../../../../../src/Communication/Chat/ChatShell/composables/usePins.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";
import { MessageRevisions } from "../../../../../src/Communication/Chat/ChatShell/revisions.partial";
import { PinRow, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const team = "c0000001-0000-4000-8000-000000000000";
const volunteers = "c0000002-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";
const marcus = "a0000003-0000-4000-8000-000000000000";

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

/** A pinned message as the list answers it: a page message, its pin time and who pinned it. */
function pin(id: number, pinnedAt: string, extra: Partial<TimelineMessage> = {}): PinRow {
    return {
        id,
        person_alias_guid: anna,
        sender_nick_name: "Anna",
        sender_last_name: "Reyes",
        message_type: "text",
        body: `pinned ${id}`,
        created_at: "2026-11-24T09:00:00Z",
        pinned_at: pinnedAt,
        pinned_by: { person_alias_guid: marcus, nick_name: "Marcus", last_name: "Bell", avatar_url: null },
        ...extra
    } as PinRow;
}

const ok = (data: unknown): CallResult => ({ ok: true, data });

function setup(answers: Array<CallResult | Deferred<CallResult>>, setPinned: jest.Mock = jest.fn(async () => true)): { pins: ReturnType<typeof createPins>, calls: Array<{ name: string, args: Record<string, unknown> }>, setPinned: jest.Mock } {
    const calls: Array<{ name: string, args: Record<string, unknown> }> = [];
    const pins = createPins({
        call: (name: string, args: Record<string, unknown>) => {
            calls.push({ name, args });
            const answer = answers.shift() ?? ok({ pins: [], rev: 0 });
            return "promise" in answer ? answer.promise : Promise.resolve(answer);
        },
        mask: platformMask,
        isBlocked: () => false,
        setPinned
    });
    return { pins, calls, setPinned };
}

async function flush(): Promise<void> {
    for (let i = 0; i < 10; i++) {
        await Promise.resolve();
    }
}

function ids(pins: ReturnType<typeof createPins>): number[] {
    return pins.state.rows.map(row => row.id);
}

describe("the pinned list", () => {
    test("opens on a room: loading until chat_list_pins answers, then its pins newest first", async () => {
        const answer = deferred<CallResult>();
        const { pins, calls } = setup([answer]);

        const opening = pins.open(team);
        expect(pins.state.isLoading).toBe(true);
        expect(pins.state.channelId).toBe(team);
        answer.resolve(ok({ pins: [pin(9, "2026-11-28T10:00:00Z"), pin(4, "2026-11-24T09:41:00Z")], rev: 12 }));
        await opening;

        expect(calls).toEqual([{ name: "chat_list_pins", args: { p_channel_id: team } }]);
        expect(pins.state.isLoading).toBe(false);
        expect(ids(pins)).toEqual([9, 4]);
    });

    test("a refusal is the list's error", async () => {
        const { pins } = setup([{ ok: false, status: 403, error: { code: "authz.not_readable", severity: "failed", text: "You don't have access to this channel." }, retryAfterSeconds: null }]);

        await pins.open(team);

        expect(pins.state.error?.code).toBe("authz.not_readable");
        expect(pins.state.rows).toEqual([]);
    });

    test("follows the conversation: another room's list replaces it, and the first room's late answer is dropped", async () => {
        const first = deferred<CallResult>();
        const { pins } = setup([first, ok({ pins: [pin(30, "2026-11-28T10:00:00Z")], rev: 3 })]);

        const opening = pins.open(team);
        await pins.open(volunteers);
        first.resolve(ok({ pins: [pin(9, "2026-11-28T10:00:00Z")], rev: 12 }));
        await opening;

        expect(pins.state.channelId).toBe(volunteers);
        expect(ids(pins)).toEqual([30]);
    });

    test("an unpin heard live dims its row in place, kept until the next open", async () => {
        const { pins } = setup([ok({ pins: [pin(9, "2026-11-28T10:00:00Z"), pin(4, "2026-11-24T09:41:00Z")], rev: 12 }), ok({ pins: [pin(4, "2026-11-24T09:41:00Z")], rev: 13 })]);
        await pins.open(team);

        pins.applyEvent(team, "message.pinned", { id: 9, channel_id: team, pinned_at: null, rev: 13 });

        expect(ids(pins)).toEqual([9, 4]);
        expect(pins.state.unpinnedIds).toEqual([9]);

        await pins.open(team);
        expect(ids(pins)).toEqual([4]);
        expect(pins.state.unpinnedIds).toEqual([]);
    });

    test("a pin heard live reads the list again, keeping a row dimmed since in its place", async () => {
        const { pins, calls } = setup([
            ok({ pins: [pin(9, "2026-11-28T10:00:00Z"), pin(4, "2026-11-24T09:41:00Z")], rev: 12 }),
            ok({ pins: [pin(15, "2026-11-28T11:00:00Z"), pin(4, "2026-11-24T09:41:00Z")], rev: 14 })
        ]);
        await pins.open(team);
        pins.applyEvent(team, "message.pinned", { id: 9, channel_id: team, pinned_at: null, rev: 13 });

        pins.applyEvent(team, "message.pinned", { id: 15, channel_id: team, pinned_at: "2026-11-28T11:00:00Z", rev: 14 });
        await flush();

        expect(calls).toHaveLength(2);
        expect(ids(pins)).toEqual([15, 9, 4]);
        expect(pins.state.unpinnedIds).toEqual([9]);
    });

    // A list read at a revision already shows every change up to it, so an unpin heard late, at or
    // under it, is older than the row: the message was pinned again since.
    test("an unpin the list was read after leaves its row as read", async () => {
        const { pins } = setup([ok({ pins: [pin(9, "2026-11-28T10:00:00Z")], rev: 12 })]);
        await pins.open(team);

        pins.applyEvent(team, "message.pinned", { id: 9, channel_id: team, pinned_at: null, rev: 11 });
        pins.applyEvent(team, "message.pinned", { id: 9, channel_id: team, pinned_at: null, rev: 12 });

        expect(pins.state.unpinnedIds).toEqual([]);
    });

    // The shell keeps one ledger of message changes; an unpin it heard above the answer's revision
    // is newer than the answer, whichever arrives first.
    test("an unpin heard while the first list is on its way leaves its row out", async () => {
        const answer = deferred<CallResult>();
        const revisions = new MessageRevisions();
        const pins = createPins({ revisions, call: () => answer.promise, mask: platformMask, isBlocked: () => false, setPinned: jest.fn() });
        const opening = pins.open(team);

        const unpin = { id: 9, channel_id: team, pinned_at: null, rev: 13 };
        revisions.apply(team, "message.pinned", unpin);
        pins.applyEvent(team, "message.pinned", unpin);
        answer.resolve(ok({ pins: [pin(9, "2026-11-28T10:00:00Z"), pin(4, "2026-11-24T09:41:00Z")], rev: 12 }));
        await opening;

        expect(ids(pins)).toEqual([4]);
    });

    test("a row unpinned while the list is read again stays dimmed in its place", async () => {
        const again = deferred<CallResult>();
        const revisions = new MessageRevisions();
        const both = [pin(9, "2026-11-28T10:00:00Z"), pin(4, "2026-11-24T09:41:00Z")];
        const answers = [Promise.resolve(ok({ pins: both, rev: 12 })), again.promise];
        const pins = createPins({ revisions, call: () => answers.shift() as Promise<CallResult>, mask: platformMask, isBlocked: () => false, setPinned: jest.fn() });
        await pins.open(team);
        pins.resync();

        const unpin = { id: 9, channel_id: team, pinned_at: null, rev: 13 };
        revisions.apply(team, "message.pinned", unpin);
        pins.applyEvent(team, "message.pinned", unpin);
        again.resolve(ok({ pins: [pin(9, "2026-11-28T10:00:00Z"), pin(4, "2026-11-24T09:41:00Z")], rev: 12 }));
        await flush();

        expect(ids(pins)).toEqual([9, 4]);
        expect(pins.state.unpinnedIds).toEqual([9]);
    });

    test("a pin the list already holds by its revision reads nothing again", async () => {
        const { pins, calls } = setup([ok({ pins: [pin(9, "2026-11-28T10:00:00Z")], rev: 12 })]);
        await pins.open(team);

        pins.applyEvent(team, "message.pinned", { id: 9, channel_id: team, pinned_at: "2026-11-28T10:00:00Z", rev: 12 });
        await flush();

        expect(calls).toHaveLength(1);
    });

    test("a pinned message deleted or hidden leaves the list", async () => {
        const { pins } = setup([ok({ pins: [pin(9, "2026-11-28T10:00:00Z"), pin(4, "2026-11-24T09:41:00Z"), pin(2, "2026-11-23T09:41:00Z")], rev: 12 })]);
        await pins.open(team);

        pins.applyEvent(team, "message.deleted", { id: 9, channel_id: team, deleted_at: "2026-11-28T10:05:00Z", rev: 13 });
        pins.applyEvent(team, "message.visibility", { id: 4, channel_id: team, state: "hidden", notice: null, rev: 14 });

        expect(ids(pins)).toEqual([2]);
    });

    test("an edit reaches the row's words", async () => {
        const { pins } = setup([ok({ pins: [pin(9, "2026-11-28T10:00:00Z")], rev: 12 })]);
        await pins.open(team);

        pins.applyEvent(team, "message.edited", { id: 9, channel_id: team, body: "Saturday plan, updated", pieces: null, edited_at: "2026-11-28T10:06:00Z", rev: 13 });

        expect(pins.state.rows[0].body).toBe("Saturday plan, updated");
    });

    test("another room's events change nothing, and nothing is heard while closed", async () => {
        const { pins, calls } = setup([ok({ pins: [pin(9, "2026-11-28T10:00:00Z")], rev: 12 })]);
        await pins.open(team);

        pins.applyEvent(volunteers, "message.deleted", { id: 9, channel_id: volunteers, deleted_at: "2026-11-28T10:05:00Z", rev: 13 });
        expect(ids(pins)).toEqual([9]);

        pins.close();
        pins.applyEvent(team, "message.pinned", { id: 15, channel_id: team, pinned_at: "2026-11-28T11:00:00Z", rev: 14 });
        await flush();
        expect(calls).toHaveLength(1);
        expect(pins.state.channelId).toBeNull();
    });

    test("Unpin from a row dims it at once and asks the actions to unpin; a refusal brings it back", async () => {
        const answer = deferred<boolean>();
        const setPinned = jest.fn(() => answer.promise);
        const { pins } = setup([ok({ pins: [pin(9, "2026-11-28T10:00:00Z")], rev: 12 })], setPinned);
        await pins.open(team);

        const unpinning = pins.unpin(9);
        expect(pins.state.unpinnedIds).toEqual([9]);
        expect(setPinned).toHaveBeenCalledWith(team, pins.state.rows[0], false);

        answer.resolve(false);
        await unpinning;
        expect(pins.state.unpinnedIds).toEqual([]);
    });

    test("a pinner or an author the reader blocks since is no longer named", async () => {
        let blocked = false;
        const revisions = new MessageRevisions();
        const pins = createPins({
            revisions,
            call: async () => ok({ pins: [pin(9, "2026-11-28T10:00:00Z", { person_alias_guid: marcus })], rev: 12 }),
            mask: message => blocked && message.person_alias_guid === marcus ? { ...message, blocked: true } : message,
            isBlocked: guid => blocked && guid === marcus,
            setPinned: jest.fn()
        });
        await pins.open(team);

        blocked = true;
        revisions.remask([marcus]);

        expect(pins.state.rows[0].blocked).toBe(true);
        expect(pins.state.rows[0].pinned_by).toEqual({ person_alias_guid: marcus, nick_name: null, last_name: null, avatar_url: null });
    });

    test("a resync reads the open list again", async () => {
        const { pins, calls } = setup([ok({ pins: [], rev: 12 }), ok({ pins: [pin(9, "2026-11-28T10:00:00Z")], rev: 13 })]);
        await pins.open(team);

        pins.resync();
        await flush();

        expect(calls).toHaveLength(2);
        expect(ids(pins)).toEqual([9]);
    });
});
