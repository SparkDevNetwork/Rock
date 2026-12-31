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
// The sidebar: bold on the person's own signal, reloaded for a channel it does not hold, and
// kept in step with the platform after each save of the read position.
import { watch } from "vue";
import { createChannelStore, isUnreadAfterSave, isUnreadPlaced, startedPeople, startedTitle } from "../../../../../src/Communication/Chat/ChatShell/stores/channelStore.partial";
import { ChatPerson, MarkReadResult, SidebarRow } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const one = "c0000001-0000-4000-8000-000000000000";
const two = "c0000002-0000-4000-8000-000000000000";
const hidden = "c0000009-0000-4000-8000-000000000000";

function row(channelId: string, extra: Partial<SidebarRow> = {}): SidebarRow {
    return {
        channel_id: channelId,
        name: channelId,
        icon_url: null,
        channel_type: "group",
        is_public: false,
        always_shown: false,
        is_member: true,
        is_favorite: false,
        notify_mode: "all",
        is_leader: false,
        can_mention_all: false,
        last_message_id: 10,
        last_message_at: "2026-09-23T10:00:00Z",
        last_message_type: "text",
        last_sender_nick_name: "Ada",
        last_sender_last_name: "Lovelace",
        last_sender_avatar_url: null,
        last_sender_listed: true,
        last_message_preview: "hi",
        last_message_is_own: false,
        last_message_posted_by_rock: false,
        read_cursor: 10,
        is_unread: false,
        mention_count: 0,
        all_mention_count: 0,
        can_mention: true,
        dm_people: null,
        dm_other_count: null,
        room_kind: "channel",
        title: "Room",
        preview_line: "",
        ...extra
    };
}

function store(): { store: ReturnType<typeof createChannelStore>, reloads: () => number } {
    let reloads = 0;
    const s = createChannelStore({ reloadSidebar: () => reloads++, retryFirstLoad: () => undefined });
    s.setSidebar([row(one), row(two)]);
    return { store: s, reloads: () => reloads };
}

describe("createChannelStore", () => {
    test("is loading until its first sidebar arrives, an empty one included, and stays loaded", () => {
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        expect(s.loadState).toBe("loading");

        s.setSidebar([]);
        expect(s.loadState).toBe("loaded");

        s.setLoadFailed();
        s.setSidebar([row(one)]);
        expect(s.loadState).toBe("loaded");
    });

    test("a previewed room's row does not make the sidebar loaded", () => {
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });

        s.setPreview(row(hidden));

        expect(s.rows).toHaveLength(1);
        expect(s.loadState).toBe("loading");
    });

    test("a failed first sidebar is failed until a retry, which loads again and reads it again", () => {
        let reloads = 0;
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => reloads++ });

        s.setLoadFailed();
        expect(s.loadState).toBe("failed");

        s.retryLoad();
        expect(s.loadState).toBe("loading");
        expect(reloads).toBe(1);

        s.setSidebar([row(one)]);
        expect(s.loadState).toBe("loaded");
    });

    test("a reload that fails after the first sidebar arrived keeps the rows loaded, and a retry asks nothing", () => {
        const { store: s, reloads } = store();

        s.setLoadFailed();
        s.retryLoad();

        expect(s.loadState).toBe("loaded");
        expect(reloads()).toBe(0);
    });

    test("a signal for a channel in the sidebar bolds it", () => {
        const { store: s, reloads } = store();

        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 11 });

        expect(s.rows.find(r => r.channel_id === two)?.is_unread).toBe(true);
        expect(s.rows.find(r => r.channel_id === two)?.last_message_id).toBe(11);
        expect(reloads()).toBe(0);
    });

    test.each([
        ["channel.unread", { channel_id: two, message_id: 12 }],
        ["room.rang", { channel_id: two, newest_message_id: 12, writers: [{ alias: "Ada", message_id: 12 }] }]
    ] as const)("a new %s moves its channel ahead of older activity without fetching", (event, signal) => {
        const { store: s, reloads } = store();

        s.applyPersonalEvent(event, signal, "2026-09-23T10:01:00Z");

        expect(s.listed.map(r => r.channel_id)).toEqual([two, one]);
        expect(reloads()).toBe(0);
    });

    test("a pinned channel the person has not joined moves by its newest post without turning unread", () => {
        const { store: s } = store();
        const pinned = { always_shown: true, is_member: false };
        s.setSidebar([row(one, pinned), row(two, pinned)]);

        s.applyChannelLast(two, { id: 12, at: "2026-09-23T10:01:00Z", isOwn: false });

        expect(s.listed[0]).toMatchObject({ channel_id: two, last_message_id: 12, last_message_at: "2026-09-23T10:01:00Z", is_unread: false });
    });

    test("a signal for a channel not in the sidebar reloads the sidebar", () => {
        const { store: s, reloads } = store();

        s.applyPersonalEvent("channel.unread", { channel_id: hidden, message_id: 12 });

        expect(reloads()).toBe(1);
        expect(s.rows.map(r => r.channel_id)).toEqual([one, two]);
    });

    // A room counts as read only once its messages have been on the person's screen, so the room
    // on screen keeps what arrives in it, unread and named, until a read moves its position; the
    // sidebar and the app's icon leave the open room out while it is open.
    test("a signal and a mention for the channel on screen leave its row unread with the mention counted", () => {
        const { store: s } = store();
        s.setActive(one);

        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 11 });
        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 11, parent_id: null, in_channel: true, all: false });

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ last_message_id: 11, is_unread: true, mention_count: 1 }));
    });

    test("a read here up to the newest clears the open row's unread and its mentions", () => {
        const { store: s } = store();
        s.setActive(one);
        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 11 });
        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 11, parent_id: null, in_channel: true, all: true });
        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: true, all_mention_count: 1 }));

        // the read tracker's word for what was on screen, as another tab's read comes
        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 11 });

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 11, is_unread: false, mention_count: 0, all_mention_count: 0 }));
    });

    test("a read short of the newest keeps the row unread and drops only the mentions it passed", () => {
        const { store: s } = store();
        s.setActive(one);
        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 13 });
        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 11, parent_id: null, in_channel: true, all: false });
        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 12, parent_id: null, in_channel: true, all: true });
        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 13, parent_id: null, in_channel: true, all: false });

        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 12 });

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 12, is_unread: true, mention_count: 1, all_mention_count: 0 }));

        // a room not open takes the same rule
        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 12 });
        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 11, parent_id: null, in_channel: true, all: false });
        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 12, parent_id: null, in_channel: true, all: false });
        s.applyPersonalEvent("channel.read", { channel_id: two, read_cursor: 11 });
        expect(s.rowOf(two)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1 }));
    });

    // The platform's counts carry no ids, so a read short of the newest takes from them nothing it
    // cannot name; the next sidebar read or save to the newest settles them.
    test("a read short of the newest drops only mentions counted live since the last sidebar or mark", () => {
        const { store: s } = store();
        s.setActive(one);
        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 11, parent_id: null, in_channel: true, all: false });
        s.setSidebar([row(one, { last_message_id: 13, read_cursor: 10, is_unread: true, mention_count: 2 }), row(two)]);
        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 12 });
        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 2 }));

        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 14, parent_id: null, in_channel: true, all: false });
        s.applyMarkRead(one, { read_cursor: 8, last_message_id: 14, is_marked_unread: true, first_unread_id: 9, unread_count: 5, mention_count: 3, all_mention_count: 0 });
        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 14, last_message_id: 15 });
        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 3 }));
    });

    // The read here can reach the row before the signal of the message it read does: the signal
    // moves the pointer but bolds nothing the position already passed.
    test("an unread signal at or below the read position moves the pointer and bolds nothing, open or not", () => {
        const { store: s } = store();
        s.setActive(one);
        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 11 });
        s.applyPersonalEvent("channel.read", { channel_id: two, read_cursor: 12 });

        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 11 });
        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 12 });

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ last_message_id: 11, read_cursor: 11, is_unread: false }));
        expect(s.rowOf(two)).toEqual(expect.objectContaining({ last_message_id: 12, read_cursor: 12, is_unread: false }));
    });

    test("a membership change reloads the sidebar", () => {
        const { store: s, reloads } = store();

        s.applyPersonalEvent("membership.changed", { channel_id: one });

        expect(reloads()).toBe(1);
    });

    // Another device marked every conversation read: the signal names no room, so the sidebar is
    // read again, as after a resync, rather than a signal for each room.
    test("every conversation marked read on another device reloads the sidebar", () => {
        const { store: s, reloads } = store();

        s.applyPersonalEvent("channel.read_all", { id: "x" });

        expect(reloads()).toBe(1);
    });

    test("a room's name, description or kind changed reloads the sidebar", () => {
        const { store: s, reloads } = store();

        s.applyPersonalEvent("channel.updated", { channel_id: one });

        expect(reloads()).toBe(1);
    });

    test("an event name it does not know is ignored", () => {
        const { store: s, reloads } = store();

        s.applyPersonalEvent("something.new", { channel_id: one });
        s.applyPersonalEvent("channel.unread", null);

        expect(reloads()).toBe(0);
        expect(s.rows.every(r => !r.is_unread)).toBe(true);
    });

    test("a save that came back with a newer last message leaves the channel bold", () => {
        const { store: s } = store();

        s.applyMarkRead(one, { read_cursor: 10, last_message_id: 11 });

        const saved = s.rows.find(r => r.channel_id === one);
        expect(saved?.is_unread).toBe(true);
        expect(saved?.read_cursor).toBe(10);
        expect(saved?.last_message_id).toBe(11);
    });

    // The open row is drawn plain by the sidebar, so the row itself keeps the answer's truth; a
    // read here since, of what came on screen, is never taken back by an answer behind it.
    test("a save that comes back while its channel is on screen again is taken as stated, and one behind a read here takes nothing back", () => {
        const { store: s } = store();
        s.setActive(one);

        s.applyMarkRead(one, { read_cursor: 10, last_message_id: 11 });
        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 10, is_unread: true }));

        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 11 });
        s.applyMarkRead(one, { read_cursor: 10, last_message_id: 11 }, s.saveSent());

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 11, is_unread: false }));
    });

    test("a save that caught up clears the bold", () => {
        const { store: s } = store();
        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 11 });

        s.applyMarkRead(two, { read_cursor: 11, last_message_id: 11 });

        expect(s.rows.find(r => r.channel_id === two)?.is_unread).toBe(false);
    });

    test("a save sent after the row heard of a message since deleted takes the answer's walked-back pointer and clears the bold and mentions", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 11, read_cursor: 11 }), row(two)]);
        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 12 });
        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 12, parent_id: null, in_channel: true, all: false });

        // 12 is deleted; the person opens the room, reads to 11 and leaves
        const sentAt = s.saveSent();
        s.applyMarkRead(one, { read_cursor: 11, last_message_id: 11 }, sentAt);

        expect(s.rows.find(r => r.channel_id === one)).toEqual(expect.objectContaining({ last_message_id: 11, is_unread: false, mention_count: 0 }));
    });

    test("a save sent before a newer message reached the row keeps that message and its bold", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 11, read_cursor: 10 }), row(two)]);

        const sentAt = s.saveSent();
        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 12 });
        s.applyMarkRead(one, { read_cursor: 11, last_message_id: 11 }, sentAt);

        expect(s.rows.find(r => r.channel_id === one)).toEqual(expect.objectContaining({ last_message_id: 12, read_cursor: 11, is_unread: true }));
    });

    // Mark all as read hands its rows over at once, so the list is worked out once, not once a room.
    test("many saves at once apply each by a single save's rule, a newer message the row heard of since included", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 11, read_cursor: 10, is_unread: true }), row(two, { last_message_id: 14, read_cursor: 12, is_unread: true })]);

        const sentAt = s.saveSent();
        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 15 });
        s.applyMarkReads([
            { channelId: one, result: { read_cursor: 11, last_message_id: 11, is_marked_unread: false } },
            { channelId: two, result: { read_cursor: 14, last_message_id: 14, is_marked_unread: false } }
        ], sentAt);

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 11, is_unread: false }));
        expect(s.rowOf(two)).toEqual(expect.objectContaining({ last_message_id: 15, read_cursor: 14, is_unread: true }));
    });

    test("a mention by name in the conversation adds one to the row's mentions", () => {
        const { store: s } = store();

        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 11, parent_id: null, in_channel: true, all: false });
        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 12, parent_id: null, in_channel: true, all: false });

        const mentioned = s.rows.find(r => r.channel_id === two);
        expect(mentioned?.mention_count).toBe(2);
        expect(mentioned?.all_mention_count).toBe(0);
    });

    test("an @all mention adds one to the row's @all mentions, never its mentions by name", () => {
        const { store: s } = store();

        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 11, parent_id: null, in_channel: true, all: true });

        const mentioned = s.rows.find(r => r.channel_id === two);
        expect(mentioned?.all_mention_count).toBe(1);
        expect(mentioned?.mention_count).toBe(0);
    });

    test("a mention counts in the conversation on screen as in any other, until a read passes it", () => {
        const { store: s } = store();
        s.setActive(one);

        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 11, parent_id: null, in_channel: true, all: false });
        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 11, parent_id: null, in_channel: true, all: false });

        expect(s.rows.find(r => r.channel_id === one)?.mention_count).toBe(1);
        expect(s.rows.find(r => r.channel_id === two)?.mention_count).toBe(1);
    });

    test("a mention kept to a thread moves nothing in the sidebar, which counts the conversation's", () => {
        const { store: s } = store();

        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 11, parent_id: 5, in_channel: false, all: false });
        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 12, parent_id: 5, in_channel: true, all: false });

        expect(s.rows.find(r => r.channel_id === two)?.mention_count).toBe(1);
    });

    test("a save that caught up clears the row's mentions, by name and @all, and one behind keeps them", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { mention_count: 2, all_mention_count: 1 }), row(two, { mention_count: 3, all_mention_count: 2 })]);

        s.applyMarkRead(one, { read_cursor: 11, last_message_id: 11 });
        s.applyMarkRead(two, { read_cursor: 10, last_message_id: 11 });

        expect(s.rows.find(r => r.channel_id === one)).toEqual(expect.objectContaining({ mention_count: 0, all_mention_count: 0 }));
        expect(s.rows.find(r => r.channel_id === two)).toEqual(expect.objectContaining({ mention_count: 3, all_mention_count: 2 }));
    });

    test("a mention in a message already read, as an edit naming the person brings, moves nothing", () => {
        const { store: s } = store();

        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 10, parent_id: null, in_channel: true, all: false });
        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 9, parent_id: null, in_channel: true, all: true });

        expect(s.rows.find(r => r.channel_id === two)).toEqual(expect.objectContaining({ mention_count: 0, all_mention_count: 0 }));
    });

    test("a fresh sidebar replaces the rows", () => {
        const { store: s } = store();

        s.setSidebar([row(hidden, { is_unread: true })]);

        expect(s.rows.map(r => r.channel_id)).toEqual([hidden]);
    });
});

// A direct message's row is kept live by dm.preview, sent to every member's topic, the sender's
// own included, whenever the room's last timeline message changes: a send, an edit of the newest,
// a delete or hide walking back to the one before, or to none. Its payload, as the platform's
// signal builds it: the message, its preview as text, when it was sent, the sender's current
// names, whether it is this reader's, and the signal's own id.
describe("dm.preview", () => {
    const dmOne = "d0000001-0000-4000-8000-000000000000";
    const dmTwo = "d0000002-0000-4000-8000-000000000000";
    const starredRoom = "c0000005-0000-4000-8000-000000000000";

    /** A direct message's row, read up to its last message. */
    function dm(channelId: string, extra: Partial<SidebarRow> = {}): SidebarRow {
        return row(channelId, { name: null, channel_type: "dm", dm_people: [{ person_alias_guid: "ben-okafor", nick_name: "Ben", last_name: "Okafor", avatar_url: null }], dm_other_count: 1, room_kind: "person", title: "Ben Okafor", ...extra });
    }

    /** dm.preview exactly as the platform sends it. */
    function preview(channelId: string, messageId: number | null, extra: Record<string, unknown> = {}): Record<string, unknown> {
        return {
            channel_id: channelId,
            message_id: messageId,
            preview: messageId === null ? null : `message ${messageId}`,
            sent_at: messageId === null ? null : "2026-10-19T11:00:00.123456+00:00",
            sender: messageId === null ? null : { nick_name: "Ben", last_name: "Okafor" },
            is_own: false,
            posted_by_rock: false,
            preview_line: messageId === null ? "No messages yet" : `message ${messageId}`,
            id: "5e000001-0000-4000-8000-000000000000",
            ...extra
        };
    }

    function dmStore(rows: SidebarRow[]): { store: ReturnType<typeof createChannelStore>, reloads: () => number } {
        let reloads = 0;
        const s = createChannelStore({ reloadSidebar: () => reloads++, retryFirstLoad: () => undefined });
        s.setSidebar(rows);
        return { store: s, reloads: () => reloads };
    }

    test("moves the row's preview, time, pointer, sender and own flag", () => {
        const { store: s, reloads } = dmStore([dm(dmOne)]);

        s.applyPersonalEvent("dm.preview", preview(dmOne, 11));

        expect(s.rows[0]).toEqual(expect.objectContaining({
            last_message_id: 11,
            last_message_at: "2026-10-19T11:00:00.123456+00:00",
            last_message_preview: "message 11",
            last_sender_nick_name: "Ben",
            last_sender_last_name: "Okafor",
            last_sender_avatar_url: null,
            last_message_is_own: false
        }));
        expect(reloads()).toBe(0);
    });

    test("takes the line the platform worked out for this reader, as sent, the reader's own and an emptied room's included", () => {
        const { store: s } = dmStore([dm(dmOne), dm(dmTwo)]);

        s.applyPersonalEvent("dm.preview", preview(dmOne, 11, { is_own: true, preview_line: "You: message 11" }));
        s.applyPersonalEvent("dm.preview", preview(dmTwo, null));

        expect(s.rows.find(r => r.channel_id === dmOne)?.preview_line).toBe("You: message 11");
        expect(s.rows.find(r => r.channel_id === dmTwo)?.preview_line).toBe("No messages yet");
    });

    test("re-sorts the rows by the platform's own order: starred first, newest message, then the id", () => {
        const { store: s } = dmStore([
            row(starredRoom, { is_favorite: true, last_message_at: "2026-10-19T08:00:00Z" }),
            dm(dmOne, { last_message_at: "2026-10-19T10:00:00Z" }),
            dm(dmTwo, { last_message_at: "2026-10-19T09:00:00Z" }),
            row(one, { last_message_at: "2026-10-19T09:30:00Z" })
        ]);

        s.applyPersonalEvent("dm.preview", preview(dmTwo, 11));

        expect(s.rows.map(r => r.channel_id)).toEqual([starredRoom, dmTwo, dmOne, one]);

        // two at the same time fall back to the room's id, as the platform breaks the tie
        s.applyPersonalEvent("dm.preview", preview(dmOne, 12));
        expect(s.rows.map(r => r.channel_id)).toEqual([starredRoom, dmOne, dmTwo, one]);
    });

    // The room on screen keeps its unread until the message is seen; the sidebar draws it plain while it is open.
    test("bolds the row only when the message is not the reader's and past their place, on screen too", () => {
        const { store: s } = dmStore([dm(dmOne), dm(dmTwo), dm(starredRoom, { read_cursor: 12 }), dm(hidden)]);
        s.setActive(dmTwo);

        s.applyPersonalEvent("dm.preview", preview(dmOne, 11, { is_own: true }));
        s.applyPersonalEvent("dm.preview", preview(dmTwo, 11));
        // an edit of the newest message, which the reader has already read
        s.applyPersonalEvent("dm.preview", preview(starredRoom, 12));
        s.applyPersonalEvent("dm.preview", preview(hidden, 11));

        const unread = (id: string): boolean | undefined => s.rows.find(r => r.channel_id === id)?.is_unread;
        expect(unread(dmOne)).toBe(false);
        expect(s.rows.find(r => r.channel_id === dmOne)?.last_message_is_own).toBe(true);
        expect(unread(dmTwo)).toBe(true);
        expect(unread(starredRoom)).toBe(false);
        expect(unread(hidden)).toBe(true);
    });

    test("a walk-back to an older message recomputes the bold, so a deleted unread message unbolds the row", () => {
        const { store: s } = dmStore([dm(dmOne, { last_message_id: 11, read_cursor: 10, is_unread: true })]);

        s.applyPersonalEvent("dm.preview", preview(dmOne, 10));

        expect(s.rows[0]).toEqual(expect.objectContaining({ last_message_id: 10, last_message_preview: "message 10", is_unread: false }));
    });

    test("a walk-back to nothing empties the row, which then draws No messages yet", () => {
        const { store: s } = dmStore([dm(dmOne, { last_message_id: 11, read_cursor: 10, is_unread: true })]);

        s.applyPersonalEvent("dm.preview", preview(dmOne, null));

        expect(s.rows[0]).toEqual(expect.objectContaining({
            last_message_id: null,
            last_message_at: null,
            last_message_preview: null,
            last_sender_nick_name: null,
            last_sender_last_name: null,
            last_sender_avatar_url: null,
            last_message_is_own: false,
            is_unread: false
        }));
    });

    test("Rock's post in the reader's name bolds the row live and reads as theirs, where a message they typed does not bold it", () => {
        const { store: s } = dmStore([dm(dmOne), dm(dmTwo)]);

        s.applyPersonalEvent("dm.preview", preview(dmOne, 11, { is_own: true, posted_by_rock: true }));
        s.applyPersonalEvent("dm.preview", preview(dmTwo, 11, { is_own: true, posted_by_rock: false }));

        expect(s.rows.find(r => r.channel_id === dmOne)).toEqual(expect.objectContaining({ is_unread: true, last_message_is_own: true, last_message_posted_by_rock: true }));
        expect(s.rows.find(r => r.channel_id === dmTwo)).toEqual(expect.objectContaining({ is_unread: false, last_message_is_own: true, last_message_posted_by_rock: false }));
    });

    test("a walk-back to a message the reader typed leaves the row read, and to one Rock posted in their name bolds it", () => {
        const { store: s } = dmStore([
            dm(dmOne, { last_message_id: 12, read_cursor: 10, is_unread: true }),
            dm(dmTwo, { last_message_id: 12, read_cursor: 10, is_unread: true })
        ]);

        s.applyPersonalEvent("dm.preview", preview(dmOne, 11, { is_own: true }));
        s.applyPersonalEvent("dm.preview", preview(dmTwo, 11, { is_own: true, posted_by_rock: true }));

        expect(s.rows.find(r => r.channel_id === dmOne)?.is_unread).toBe(false);
        expect(s.rows.find(r => r.channel_id === dmTwo)?.is_unread).toBe(true);
    });

    test("a read from another device short of a last message the reader typed leaves the row read", () => {
        // loaded as the platform answers it: their own last message, their place below it, not bold
        const { store: s } = dmStore([dm(dmOne, { last_message_id: 10, read_cursor: 8, is_unread: false, last_message_is_own: true })]);

        s.applyPersonalEvent("channel.read", { channel_id: dmOne, read_cursor: 9, last_message_id: 10, id: "5e000009-0000-4000-8000-000000000000" });
        expect(s.rows[0].is_unread).toBe(false);

        // and the device's own save answers the same
        s.applyMarkRead(dmOne, { read_cursor: 9, last_message_id: 10 });
        expect(s.rows[0].is_unread).toBe(false);
    });

    test("a save's answer that comes back after a newer message keeps the newer pointer and its bold, on this device and from another", () => {
        const { store: s } = dmStore([dm(dmOne, { last_message_id: 10, read_cursor: 10 }), dm(dmTwo, { last_message_id: 10, read_cursor: 10 })]);

        // the person saves 11 as they leave; Ben's 12 lands before the save's answer does
        s.applyPersonalEvent("dm.preview", preview(dmOne, 11));
        s.applyPersonalEvent("dm.preview", preview(dmOne, 12));
        s.applyMarkRead(dmOne, { read_cursor: 11, last_message_id: 11 });

        // and the same order on another device, through channel.read
        s.applyPersonalEvent("dm.preview", preview(dmTwo, 11));
        s.applyPersonalEvent("dm.preview", preview(dmTwo, 12));
        s.applyPersonalEvent("channel.read", { channel_id: dmTwo, read_cursor: 11, last_message_id: 11, id: "5e00000c-0000-4000-8000-000000000000" });

        for (const id of [dmOne, dmTwo]) {
            expect(s.rows.find(r => r.channel_id === id)).toEqual(expect.objectContaining({ last_message_id: 12, read_cursor: 11, is_unread: true }));
        }
    });

    test("for a room the sidebar does not hold, reloads only when the signal carries a message", () => {
        const { store: s, reloads } = dmStore([dm(dmOne)]);

        s.applyPersonalEvent("dm.preview", preview(hidden, null));
        expect(reloads()).toBe(0);

        // a hidden direct message comes back on a new message, as the sidebar's hide rule reads
        s.applyPersonalEvent("dm.preview", preview(hidden, 12));
        expect(reloads()).toBe(1);
    });

    // The platform lists a direct message only once a message is written in it, so the conversation
    // the person is starting is open on its stand-in row until its first message's dm.preview.
    describe("a direct message not yet written in", () => {
        const fresh = "d0000003-0000-4000-8000-000000000000";
        const empty: Partial<SidebarRow> = { last_message_id: null, last_message_at: null, last_message_type: null, last_message_preview: null, last_sender_nick_name: null, last_sender_last_name: null, read_cursor: null, preview_line: "" };

        /** The page's sidebar in the platform's order: two direct messages with messages and a channel. */
        function loaded(): ReturnType<typeof createChannelStore> {
            return dmStore([
                dm(dmOne, { last_message_at: "2026-10-19T10:00:00Z" }),
                row(one, { last_message_at: "2026-10-19T09:30:00Z" }),
                dm(dmTwo, { last_message_at: "2026-10-19T09:00:00Z" })
            ]).store;
        }

        test("is held for the conversation on screen but not listed, through a reread that leaves it out", () => {
            const s = loaded();

            s.setPreview(dm(fresh, empty));
            s.setActive(fresh);
            s.setSidebar(s.listed.slice());

            expect(s.rows.find(r => r.channel_id === fresh)?.title).toBe("Ben Okafor");
            expect(s.listed.map(r => r.channel_id)).toEqual([dmOne, one, dmTwo]);
        });

        test("its first message lists it first, never below the others, and ends the stand-in", () => {
            const s = loaded();
            s.setPreview(dm(fresh, empty));
            s.setActive(fresh);

            s.applyPersonalEvent("dm.preview", preview(fresh, 20, { is_own: true, preview_line: "You: message 20" }));

            expect(s.listed.map(r => r.channel_id)).toEqual([fresh, dmOne, one, dmTwo]);
            expect(s.previewChannelId).toBeNull();

            // the next sidebar holds it as the platform lists it now
            s.setSidebar(s.rows.map(r => ({ ...r })));
            expect(s.listed.map(r => r.channel_id)).toEqual([fresh, dmOne, one, dmTwo]);
        });

        // The stand-in knows nothing of the person's own choices there, as how it alerts them.
        test("its first message reads the sidebar once, for the row's own choices", () => {
            const { store: s, reloads } = dmStore([dm(dmOne)]);
            s.setPreview(dm(fresh, { ...empty, notify_mode: null }));
            s.setActive(fresh);

            s.applyPersonalEvent("dm.preview", preview(fresh, null));
            expect(reloads()).toBe(0);
            s.applyPersonalEvent("dm.preview", preview(fresh, 20, { is_own: true }));
            s.applyPersonalEvent("dm.preview", preview(fresh, 21));
            expect(reloads()).toBe(1);
        });

        test("a signal that it still has nothing keeps it unlisted", () => {
            const s = loaded();
            s.setPreview(dm(fresh, empty));

            s.applyPersonalEvent("dm.preview", preview(fresh, null));

            expect(s.listed.some(r => r.channel_id === fresh)).toBe(false);
            expect(s.previewChannelId).toBe(fresh);
        });

        test("a channel's stand-in is still listed, and a direct message emptied by deletes stays listed", () => {
            const s = loaded();

            s.setPreview(row(two, { ...empty, is_member: false }));
            s.applyPersonalEvent("dm.preview", preview(dmTwo, null));

            // the emptied one sorts with no message, beside the stand-in by the rooms' ids
            expect(s.listed.map(r => r.channel_id)).toEqual([dmOne, one, two, dmTwo]);
        });
    });
});

// channel.read reaches the person's other devices when one of them saves a read position that
// moved: the save's own answer, applied exactly as the saving device applies it.
describe("channel.read", () => {
    test("applies as a save: caught up clears the bold and the counts, one behind keeps them", () => {
        const { store: s } = store();
        s.setSidebar([
            row(one, { last_message_id: 12, read_cursor: 10, is_unread: true, mention_count: 2, all_mention_count: 1 }),
            row(two, { last_message_id: 12, read_cursor: 10, is_unread: true, mention_count: 2, all_mention_count: 1 })
        ]);

        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 12, last_message_id: 12, id: "5e000002-0000-4000-8000-000000000000" });
        s.applyPersonalEvent("channel.read", { channel_id: two, read_cursor: 11, last_message_id: 12, id: "5e000003-0000-4000-8000-000000000000" });

        expect(s.rows.find(r => r.channel_id === one)).toEqual(expect.objectContaining({ read_cursor: 12, is_unread: false, mention_count: 0, all_mention_count: 0 }));
        expect(s.rows.find(r => r.channel_id === two)).toEqual(expect.objectContaining({ read_cursor: 11, is_unread: true, mention_count: 2, all_mention_count: 1 }));
    });

    test("a channel whose last message the reader typed bolds on a newer message from someone else, and a read short of it keeps the bold", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 10, read_cursor: 8, is_unread: false, last_message_is_own: true })]);

        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 11, id: "5e00000a-0000-4000-8000-000000000000" });
        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 10, last_message_id: 11, id: "5e00000b-0000-4000-8000-000000000000" });

        expect(s.rows[0]).toEqual(expect.objectContaining({ last_message_id: 11, last_message_is_own: false, is_unread: true }));
    });

    test("carries the room's pointer, so a channel row behind it stays bold after a read short of the newest", () => {
        const { store: s } = store();
        // this device heard of message 11 only; the room has since reached 12
        s.setSidebar([row(one, { last_message_id: 11, read_cursor: 10, is_unread: true })]);

        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 11, last_message_id: 12, id: "5e000004-0000-4000-8000-000000000000" });

        expect(s.rows[0]).toEqual(expect.objectContaining({ read_cursor: 11, last_message_id: 12, is_unread: true }));
    });

    // A read position only ever moves forward, so a read that arrives behind one the row already
    // holds, from a tab that saw less or an answer overtaken on its way, says nothing new.
    test("a read short of the position the row already holds never takes it back", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 12, read_cursor: 12, is_unread: false })]);

        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 10, last_message_id: 12, id: "5e00000d-0000-4000-8000-000000000000" });
        s.applyMarkRead(one, { read_cursor: 11, last_message_id: 12 });

        expect(s.rows[0]).toEqual(expect.objectContaining({ read_cursor: 12, is_unread: false }));
    });

    // Another tab of the person's in this browser names only how far it read; the row's own
    // pointer says whether anything is left.
    test("a read naming no pointer is worked out against the row's own", () => {
        const { store: s } = store();
        s.setSidebar([
            row(one, { last_message_id: 12, read_cursor: 10, is_unread: true, mention_count: 2 }),
            row(two, { last_message_id: 13, read_cursor: 10, is_unread: true, mention_count: 1 })
        ]);

        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 12 });
        s.applyPersonalEvent("channel.read", { channel_id: two, read_cursor: 12 });

        expect(s.rows.find(r => r.channel_id === one)).toEqual(expect.objectContaining({ read_cursor: 12, is_unread: false, mention_count: 0 }));
        expect(s.rows.find(r => r.channel_id === two)).toEqual(expect.objectContaining({ read_cursor: 12, is_unread: true, mention_count: 1 }));
    });
});

// Mark unread moves the person's place back above a message. Its answer, and channel.read on the
// person's other devices, carry the flag, the first unread and the counts the platform worked out,
// so the row never counts for itself.
describe("a read position marked unread", () => {
    const marked = { read_cursor: 8, last_message_id: 12, is_marked_unread: true, first_unread_id: 9, unread_count: 4, mention_count: 1, all_mention_count: 2 };

    test("its answer moves the row's position back and bolds a room not open, with the answer's counts", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 12, read_cursor: 12, is_unread: false })]);

        s.applyMarkRead(one, marked);

        expect(s.rows[0]).toEqual(expect.objectContaining({ read_cursor: 8, is_marked_unread: true, is_unread: true, mention_count: 1, all_mention_count: 2 }));
    });

    test("another device's mark arrives as channel.read and does the same", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 12, read_cursor: 12, is_unread: false })]);

        s.applyPersonalEvent("channel.read", { channel_id: one, ...marked, id: "5e000020-0000-4000-8000-000000000000" });

        expect(s.rows[0]).toEqual(expect.objectContaining({ read_cursor: 8, is_marked_unread: true, is_unread: true, mention_count: 1, all_mention_count: 2 }));
    });

    // Marking unread above the person's own reply is the commonest case, and a room whose last
    // message they typed is otherwise never bold.
    test("the flag beats the own-last rule until a read that moves the position clears it", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 12, read_cursor: 12, is_unread: false, last_message_is_own: true })]);

        s.applyPersonalEvent("channel.read", { channel_id: one, ...marked, id: "5e000021-0000-4000-8000-000000000000" });
        expect(s.rows[0]).toEqual(expect.objectContaining({ is_marked_unread: true, is_unread: true }));

        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 10, last_message_id: 12, is_marked_unread: false, id: "5e000022-0000-4000-8000-000000000000" });
        expect(s.rows[0]).toEqual(expect.objectContaining({ read_cursor: 10, is_marked_unread: false, is_unread: false }));
    });

    test("a direct message marked unread stays bold when the person sends there again", () => {
        const dmOne = "d0000001-0000-4000-8000-000000000000";
        const { store: s } = store();
        s.setSidebar([row(dmOne, { channel_type: "dm", room_kind: "person", last_message_id: 12, read_cursor: 8, is_marked_unread: true, is_unread: true })]);

        s.applyPersonalEvent("dm.preview", {
            channel_id: dmOne, message_id: 13, preview: "on my way", sent_at: "2026-11-28T10:00:00Z", sender: { nick_name: "Jordan", last_name: "Ellis" },
            is_own: true, posted_by_rock: false, preview_line: "You: on my way", id: "5e000023-0000-4000-8000-000000000000"
        });

        expect(s.rows[0]).toEqual(expect.objectContaining({ last_message_id: 13, is_unread: true }));
    });

    // The open room's bold while it is open is the visit's, drawn by the sidebar from the hold;
    // the row itself holds the platform's truth, so it is bold once the person leaves.
    test("the open room's row takes the position, the counts and the bold, which shows once the person leaves", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 12, read_cursor: 12, is_unread: false }), row(two)]);
        s.setActive(one);

        s.applyMarkRead(one, marked);
        s.setActive(two);

        expect(s.rows.find(r => r.channel_id === one)).toEqual(expect.objectContaining({ read_cursor: 8, is_marked_unread: true, is_unread: true, mention_count: 1, all_mention_count: 2 }));
    });

    // A room held but not open on this device opens later on the page it holds, so it takes the
    // platform's line now, and the open does not step; a room open here keeps its own visit.
    test("hands the first unread, the position and the count to a room not open; the open room keeps its visit", () => {
        const marks: unknown[] = [];
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined, markHeldTimeline: (...args: unknown[]) => marks.push(args) });
        s.setSidebar([row(one, { last_message_id: 12, read_cursor: 12 }), row(two, { last_message_id: 12, read_cursor: 12 })]);
        s.setActive(two);

        s.applyPersonalEvent("channel.read", { channel_id: one, ...marked, id: "5e000024-0000-4000-8000-000000000000" });
        s.applyPersonalEvent("channel.read", { channel_id: two, ...marked, id: "5e000025-0000-4000-8000-000000000000" });
        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 12, last_message_id: 12, is_marked_unread: false, id: "5e000026-0000-4000-8000-000000000000" });

        expect(marks).toEqual([[one, 9, 8, 4, 12]]);
    });

    test("a read that is not a mark never takes the position back, a marked one included", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { last_message_id: 12, read_cursor: 12 })]);
        s.applyMarkRead(one, marked);

        // another tab of the person's names only how far it read
        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 6 });

        expect(s.rows[0]).toEqual(expect.objectContaining({ read_cursor: 8, is_marked_unread: true }));
    });

    // The room on screen is read only as its messages are seen, and a visit holding a mark sees
    // nothing: it saves nothing on leaving, so the row keeps what the platform holds, unread, with
    // every mention that arrived counted.
    describe("while the open room's visit holds the mark", () => {
        const dmOne = "d0000001-0000-4000-8000-000000000000";

        function heldStore(rows: SidebarRow[]): ReturnType<typeof createChannelStore> {
            const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
            s.setSidebar(rows);
            return s;
        }

        test("a direct message's new message leaves its row unread, as it is once the person leaves", () => {
            const s = heldStore([row(dmOne, { channel_type: "dm", room_kind: "person", last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(dmOne);
            s.applyMarkRead(dmOne, marked);

            s.applyPersonalEvent("dm.preview", {
                channel_id: dmOne, message_id: 13, preview: "still there?", sent_at: "2026-11-28T10:00:00Z", sender: { nick_name: "Ben", last_name: "Okafor" },
                is_own: false, posted_by_rock: false, preview_line: "still there?", id: "5e000027-0000-4000-8000-000000000000"
            });
            s.setActive(two);

            expect(s.rowOf(dmOne)).toEqual(expect.objectContaining({ last_message_id: 13, is_unread: true }));
        });

        test("a channel's mention is counted, so the badge after leaving counts it", () => {
            const s = heldStore([row(one, { last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(one);
            s.applyMarkRead(one, marked);

            s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 13, in_channel: true, all: false });

            expect(s.rowOf(one)).toEqual(expect.objectContaining({ mention_count: 2 }));
        });

        test("a room open but not held reads what is seen: its mention counts until the read passes it", () => {
            const s = heldStore([row(one, { last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(one);

            s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 13 });
            s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 13, in_channel: true, all: false });
            expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1 }));

            s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 13 });

            expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, mention_count: 0 }));
        });
    });

    // A window far back draws none of what arrives at the newest end, and a row seen in it saves
    // nothing above an unseen gap, so nothing that arrives while it shows is read: the row keeps
    // the platform's unread and counts every mention, and is bold, with its badge, once the person
    // leaves. The sidebar still draws the open row plain while it is open.
    describe("while the open room shows a window far back", () => {
        const dmOne = "d0000001-0000-4000-8000-000000000000";

        function awayStore(rows: SidebarRow[]): ReturnType<typeof createChannelStore> {
            const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
            s.setSidebar(rows);
            return s;
        }

        test("a channel's arrival leaves its row unread, bold once the person leaves", () => {
            const s = awayStore([row(one, { last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(one);

            s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 13, id: "5e000031-0000-4000-8000-000000000000" });
            s.setActive(two);

            expect(s.rowOf(one)).toEqual(expect.objectContaining({ last_message_id: 13, is_unread: true }));
        });

        test("a mention arriving is counted, by name and @all apart, so the badge and the app's icon count it after leaving", () => {
            const s = awayStore([row(one, { last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(one);

            s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 13, id: "5e000032-0000-4000-8000-000000000000" });
            s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 13, in_channel: true, all: false });
            s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 14, in_channel: true, all: true });
            s.setActive(two);

            expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 1, all_mention_count: 1 }));
        });

        test("a direct message's new message leaves its row unread", () => {
            const s = awayStore([row(dmOne, { channel_type: "dm", room_kind: "person", last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(dmOne);

            s.applyPersonalEvent("dm.preview", {
                channel_id: dmOne, message_id: 13, preview: "you there?", sent_at: "2026-12-04T10:00:00Z", sender: { nick_name: "Bo", last_name: "Hale" },
                is_own: false, posted_by_rock: false, preview_line: "you there?", id: "5e000033-0000-4000-8000-000000000000"
            });
            s.setActive(two);

            expect(s.rowOf(dmOne)).toEqual(expect.objectContaining({ last_message_id: 13, is_unread: true }));
        });

        test("another device reading partway leaves the row unread over what it did not read", () => {
            const s = awayStore([row(one, { last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(one);
            s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 15, id: "5e000034-0000-4000-8000-000000000000" });

            s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 13, last_message_id: 15 });
            s.setActive(two);

            expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 13, is_unread: true }));
        });

        test("another device reading to the newest leaves the row read, its mentions with it", () => {
            const s = awayStore([row(one, { last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(one);
            s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 13, id: "5e000035-0000-4000-8000-000000000000" });
            s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 13, in_channel: true, all: false });

            s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 13, last_message_id: 13 });
            s.setActive(two);

            expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, mention_count: 0 }));
        });

        test("a sidebar read again after a reconnect keeps the platform's unread, and later arrivals add to it", () => {
            const s = awayStore([row(one, { last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(one);

            s.setSidebar([row(one, { last_message_id: 14, read_cursor: 12, is_unread: true, mention_count: 1 }), row(two)]);
            s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 15, id: "5e000036-0000-4000-8000-000000000000" });
            s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 15, in_channel: true, all: false });
            s.setActive(two);

            expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: true, mention_count: 2 }));
        });

        // Mark as read saves the live timeline's newest, which reads every arrival and mention.
        test("Mark as read from the window leaves the row read with no mention, as it stays after leaving", () => {
            const s = awayStore([row(one, { last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(one);
            s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 14, id: "5e000037-0000-4000-8000-000000000000" });
            s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 14, in_channel: true, all: false });

            s.applyMarkRead(one, { read_cursor: 14, last_message_id: 14 });
            s.setActive(two);

            expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, mention_count: 0 }));
        });

        test("once the window is left for the newest and it is seen, what arrived in the window and after is read", () => {
            const s = awayStore([row(one, { last_message_id: 12, read_cursor: 12 }), row(two)]);
            s.setActive(one);
            s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 13, in_channel: true, all: false });

            s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 14, in_channel: true, all: false });
            expect(s.rowOf(one)).toEqual(expect.objectContaining({ mention_count: 2 }));
            // the newest seen and saved, as Jump to latest draws it
            s.applyMarkRead(one, { read_cursor: 14, last_message_id: 14 });
            s.setActive(two);

            expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, mention_count: 0 }));
        });
    });
});

// The platform's signals can arrive late, out of order or not at all, so one that came while a save
// was out may be older or newer than its answer. Where the two agree the answer adds nothing; where
// a mark unread and a read disagree, the page keeps its own person's act and reads the sidebar.
describe("a save's answer after a signal that came while it was out", () => {
    const marked = { channel_id: one, read_cursor: 8, last_message_id: 10, is_marked_unread: true, first_unread_id: 9, unread_count: 2, mention_count: 1, all_mention_count: 0 };
    const read = { read_cursor: 10, last_message_id: 10, is_marked_unread: false };
    const mention = (s: ReturnType<typeof createChannelStore>, id: number): void => s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: id, parent_id: null, in_channel: true, all: false });

    test.each([
        ["a mark, after a read's signal", marked, { channel_id: one, ...read }],
        ["a read, after a mark's signal", read, marked],
        ["a mark, after another mark's signal", marked, { ...marked, read_cursor: 6, first_unread_id: 7 }]
    ])("%s, shows what was done here and reads the sidebar once", (_case, answer, signal) => {
        const { store: s, reloads } = store();
        s.setSidebar([row(one, { read_cursor: 8, last_message_id: 10, is_unread: true, mention_count: 1 })]);
        const sentAt = s.saveSent();

        s.applyPersonalEvent("channel.read", signal);
        expect(reloads()).toBe(0);
        s.applyMarkRead(one, answer, sentAt);

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: answer.read_cursor, is_marked_unread: answer.is_marked_unread, is_unread: answer.is_marked_unread }));
        expect(reloads()).toBe(1);
    });

    test("an ordinary read never reads the sidebar, whatever read's signal comes before its answer", () => {
        const { store: s, reloads } = store();
        s.setSidebar([row(one, { read_cursor: 6, last_message_id: 10, is_unread: true })]);

        for (const heard of [8, 10]) {
            const sentAt = s.saveSent();
            s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 10 });
            s.applyPersonalEvent("channel.read", { channel_id: one, ...read, read_cursor: heard });
            s.applyMarkRead(one, read, sentAt);
        }

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 10, is_unread: false }));
        expect(reloads()).toBe(0);
    });

    // The older of two numbered words never reaches the store, so the one that does is the later.
    test("a mark with a number, after the signal of a read from before it, is taken and reads no sidebar", () => {
        const { store: s, reloads } = store();
        s.setSidebar([row(one, { read_cursor: 10, last_message_id: 10, mark_no: null })]);
        const sentAt = s.saveSent();

        s.applyPersonalEvent("channel.read", { channel_id: one, ...read, mark_no: null, is_kept_by_schedule: false });
        s.applyMarkRead(one, { ...marked, mark_no: 1, is_kept_by_schedule: false }, sentAt);

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 8, is_marked_unread: true, is_unread: true, mark_no: 1 }));
        expect(reloads()).toBe(0);
    });

    test("a room a scheduled message keeps unread takes no number, so where it differs from a read the sidebar still tells", () => {
        const { store: s, reloads } = store();
        s.setSidebar([row(one, { read_cursor: 10, last_message_id: 10, mark_no: 1 })]);
        const sentAt = s.saveSent();

        s.applyPersonalEvent("channel.read", { ...marked, mark_no: 1, is_kept_by_schedule: true });
        s.applyMarkRead(one, { ...read, mark_no: 1, is_kept_by_schedule: false }, sentAt);

        expect(reloads()).toBe(1);
    });

    test("a mark's signal the row already holds, from a sidebar read after it, keeps the mentions counted since", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { read_cursor: 8, last_message_id: 12, is_unread: true, is_marked_unread: true, mark_no: 1, mention_count: 2 })]);

        s.applyPersonalEvent("channel.read", { ...marked, mark_no: 1, is_kept_by_schedule: false });

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 8, is_unread: true, mention_count: 2 }));
    });

    test("a read after a mark the row never heard of moves its position back to where the platform holds it", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { read_cursor: 10, last_message_id: 10, mark_no: null })]);

        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 9, last_message_id: 10, is_marked_unread: false, mark_no: 1, is_kept_by_schedule: false });

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 9, is_unread: true, is_marked_unread: false }));
    });

    test("a signal from before the save set out is no question", () => {
        const { store: s, reloads } = store();

        s.applyPersonalEvent("channel.read", marked);
        s.applyMarkRead(one, read, s.saveSent());

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ read_cursor: 10, is_unread: false, is_marked_unread: false }));
        expect(reloads()).toBe(0);
    });

    // A mention of a message newer than the mark knew of is not in its count; one it knew of may be.
    test.each([[11, 0], [10, 1]])("a mark's answer keeps a mention of message %i counted since its signal, and reads the sidebar %i times", (id, times) => {
        const { store: s, reloads } = store();
        const sentAt = s.saveSent();

        s.applyPersonalEvent("channel.read", marked);
        mention(s, id);
        s.applyMarkRead(one, marked, sentAt);

        expect(s.rowOf(one)?.mention_count).toBe(2);
        expect(reloads()).toBe(times);
    });

    test("a read's answer still walks the row back from a deleted message, and drops the mention it held", () => {
        const { store: s } = store();
        s.setSidebar([row(one, { read_cursor: 8, last_message_id: 10, is_unread: true })]);
        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 11 });
        mention(s, 11);
        const sentAt = s.saveSent();

        s.applyPersonalEvent("channel.read", { channel_id: one, ...read });
        s.applyMarkRead(one, read, sentAt);

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ last_message_id: 10, is_unread: false, mention_count: 0 }));
    });
});

// A sidebar reload in flight keeps every personal event that arrived meanwhile and replays them
// over its answer. Each states a value except channel.mention, which adds one: it adds only for a
// message the answer does not list among the unread mentions it counted, replayed or live.
describe("a channel.mention over a sidebar's answer", () => {
    test("adds only what the answer does not list, wherever a replayed signal has moved the row", () => {
        const { store: s } = store();
        s.setSidebar([row(two, { last_message_id: 10, read_cursor: 8, is_unread: true, mention_count: 1 })], [{ message_id: 9 }]);

        // counted by the answer already
        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 9, parent_id: null, in_channel: true, all: false, id: "5e000005-0000-4000-8000-000000000000" });
        expect(s.rows[0].mention_count).toBe(1);

        // after the answer was read: the unread signal moves the row's pointer to it, and its
        // mention still counts
        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 11, id: "5e000006-0000-4000-8000-000000000000" });
        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 11, parent_id: null, in_channel: true, all: false, id: "5e000007-0000-4000-8000-000000000000" });
        expect(s.rows[0].mention_count).toBe(2);
    });

    // The answer lists its 20 newest unread mentions, so one below the oldest may be counted unlisted.
    test("takes one older than a full list as counted, and one between those listed as not", () => {
        const { store: s } = store();
        const listed = Array.from({ length: 20 }, (_, n) => ({ message_id: 60 - 2 * n }));
        s.setSidebar([row(two, { last_message_id: 60, read_cursor: 8, is_unread: true, mention_count: 21 })], listed);

        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 21, parent_id: null, in_channel: true, all: false });
        expect(s.rows[0].mention_count).toBe(21);

        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 41, parent_id: null, in_channel: true, all: false });
        expect(s.rows[0].mention_count).toBe(22);
    });

    // A full list says nothing of a room the answer counted no mention in.
    test("counts one older than a full list in a room the answer counted none in", () => {
        const { store: s } = store();
        const listed = Array.from({ length: 20 }, (_, n) => ({ message_id: 100 - n }));
        s.setSidebar([row(one, { last_message_id: 100, is_unread: true, mention_count: 20 }), row(two, { last_message_id: 12, read_cursor: 10, is_unread: true })], listed);

        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 11, parent_id: null, in_channel: true, all: false });
        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 12, parent_id: null, in_channel: true, all: false });

        expect(s.rowOf(two)?.mention_count).toBe(2);
    });

    test("a live mention, not replayed, still counts below the row's pointer when past the reader's place", () => {
        const { store: s } = store();
        s.setSidebar([row(two, { last_message_id: 10, read_cursor: 8, is_unread: true, mention_count: 1 })]);

        s.applyPersonalEvent("channel.mention", { channel_id: two, message_id: 9, parent_id: null, in_channel: true, all: false, id: "5e000008-0000-4000-8000-000000000000" });

        expect(s.rows[0].mention_count).toBe(2);
    });
});

describe("badges", () => {
    test("the store starts with no badges and holds the ones it is given", () => {
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        expect(s.badges).toEqual([]);

        const badge = { badge_key: "b0000001-0000-4000-8000-000000000000", name: "Serving", icon_css: "fa fa-hands-helping", bg_color: "#E8F5E9", fg_color: "#1B5E20", sort_order: 1 };
        s.setBadges([badge]);
        expect(s.badges).toEqual([badge]);
    });
});

// The person's own preferences show in the sidebar at once: a star moves a room into Starred,
// sorted first as the platform sorts it, and a notify mode mutes or unmutes its row. A room hidden
// from the conversation on screen stays in the list while it is open and leaves once another
// conversation opens, as the platform's sidebar leaves it out from then on; a reload while it is
// still open keeps it.
describe("the person's own preferences", () => {
    test("a star sorts the room first, and a mode is the row's at once", () => {
        const { store: s } = store();

        s.applyPrefs(two, { is_favorite: true, notify_mode: "silent" });

        expect(s.rows.map(r => r.channel_id)).toEqual([two, one]);
        expect(s.rows[0].is_favorite).toBe(true);
        expect(s.rows[0].notify_mode).toBe("silent");

        s.applyPrefs(two, { is_favorite: false });
        expect(s.rows.map(r => r.channel_id)).toEqual([one, two]);
    });

    test("a hidden room stays while it is open, through a reload, and leaves when another opens", () => {
        const { store: s } = store();
        s.setActive(two);

        s.applyPrefs(two, { hidden: true });
        expect(s.rows.map(r => r.channel_id)).toEqual([one, two]);

        // the platform's sidebar leaves a hidden room out
        s.setSidebar([row(one)]);
        expect(s.listed.map(r => r.channel_id)).toEqual([one, two]);

        s.setActive(one);
        expect(s.listed.map(r => r.channel_id)).toEqual([one]);
    });

    test("a hide put back after another conversation opened lists the room again, and the next list without it lets it go", () => {
        const { store: s } = store();
        s.setActive(two);
        s.applyPrefs(two, { hidden: true });
        s.setActive(one);

        s.applyPrefs(two, { hidden: false });
        expect(s.listed.map(r => r.channel_id)).toEqual([one, two]);

        s.applyPrefs(two, { hidden: true });
        s.setSidebar([row(one)]);
        expect(s.rowOf(two)).toBeUndefined();
    });

    test("a room shown again before another opens stays", () => {
        const { store: s } = store();
        s.setActive(two);

        s.applyPrefs(two, { hidden: true });
        s.applyPrefs(two, { hidden: false });
        s.setActive(one);

        expect(s.rows.map(r => r.channel_id)).toEqual([one, two]);
    });

    // The platform's sidebar shows a hidden room again once a message newer than the hide lands.
    test("a new message in a room hidden while open brings it back, so it stays when another opens", () => {
        const { store: s } = store();
        s.setActive(two);
        s.applyPrefs(two, { hidden: true });

        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 99 }, "2026-09-23T10:01:00Z");
        s.setActive(one);

        expect(s.rows.map(r => r.channel_id)).toEqual([two, one]);
        expect(s.rowOf(two)?.hidden).toBe(false);
    });

    test("a direct message's new message does the same, and one walked back to an older message does not", () => {
        const dmOne = "d0000001-0000-4000-8000-000000000000";
        const dmTwo = "d0000002-0000-4000-8000-000000000000";
        const dmRow = (channelId: string): SidebarRow => row(channelId, { name: null, channel_type: "dm", dm_people: [{ person_alias_guid: "ben-okafor", nick_name: "Ben", last_name: "Okafor", avatar_url: null }], dm_other_count: 1, room_kind: "person", title: "Ben Okafor" });
        const preview = (channelId: string, messageId: number | null): Record<string, unknown> => ({
            channel_id: channelId,
            message_id: messageId,
            sent_at: "2026-10-21T10:00:00Z",
            preview: "hi",
            sender: { nick_name: "Ben", last_name: "Okafor" },
            is_own: false
        });
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        s.setSidebar([dmRow(dmOne), dmRow(dmTwo)]);

        s.setActive(dmTwo);
        s.applyPrefs(dmTwo, { hidden: true });
        s.applyPersonalEvent("dm.preview", preview(dmTwo, null));
        expect(s.rows.find(r => r.channel_id === dmTwo)?.hidden).toBe(true);

        s.applyPersonalEvent("dm.preview", preview(dmTwo, 50));
        s.setActive(dmOne);

        expect(s.rows.map(r => r.channel_id)).toContain(dmTwo);
    });

    test("a room the sidebar does not hold is left alone", () => {
        const { store: s } = store();

        s.applyPrefs(hidden, { is_favorite: true });

        expect(s.rows.map(r => r.channel_id)).toEqual([one, two]);
    });
});

// dm.preview names its sender as a person, so the row keeps the sender's photo beside their name.
describe("dm.preview's sender", () => {
    test("moves the row's sender photo with the name", () => {
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        s.setSidebar([row("c0000099-0000-4000-8000-000000000000", { name: null, channel_type: "dm", room_kind: "person", title: "Ben Okafor" })]);

        s.applyPersonalEvent("dm.preview", {
            channel_id: "c0000099-0000-4000-8000-000000000000", message_id: 11, preview: "hi", sent_at: "2026-10-19T11:00:00Z",
            sender: { person_alias_guid: "ben", nick_name: "Ben", last_name: "Okafor", avatar_url: "https://photos.example/ben.jpg" },
            is_own: false, posted_by_rock: false, preview_line: "hi", id: "5e000002-0000-4000-8000-000000000000"
        });

        expect(s.rows[0].last_sender_avatar_url).toBe("https://photos.example/ben.jpg");
    });
});

// Finding a room's row has one home: every module that needs a room's row or kind asks the store,
// rather than searching the rows itself and answering a room opened from outside the list its own way.
describe("a room's row and kind", () => {
    test("rowOf finds a room's row by its id, and nothing for a room the list does not hold", () => {
        const { store: s } = store();
        expect(s.rowOf(two)?.channel_id).toBe(two);
        expect(s.rowOf(hidden)).toBeUndefined();
    });

    test("roomKindOf answers from the row, then from the room's facts for a room opened from outside the list", () => {
        const s = createChannelStore({
            reloadSidebar: () => undefined,
            retryFirstLoad: () => undefined,
            factsKindOf: channelId => channelId === hidden ? "group" : null
        });
        s.setSidebar([row(one, { room_kind: "person" })]);
        expect(s.roomKindOf(one)).toBe("person");
        expect(s.roomKindOf(hidden)).toBe("group");
        expect(s.roomKindOf(two)).toBeNull();
    });
});

describe("isUnreadAfterSave", () => {
    test.each<[MarkReadResult, boolean]>([
        [{ read_cursor: 10, last_message_id: 10 }, false],
        [{ read_cursor: 10, last_message_id: 11 }, true],
        [{ read_cursor: 12, last_message_id: 11 }, false],
        [{ read_cursor: 10, last_message_id: null }, false],
        [{ read_cursor: null, last_message_id: 3 }, true]
    ])("%p is unread: %p", (result, expected) => {
        expect(isUnreadAfterSave(result)).toBe(expected);
    });
});

// Unread on top: the person's own order, the one the store keeps while it is on. Every row unread
// or marked unread comes first, in the platform's order among them, then the rest in theirs. A
// channel turning unread can change sections as well as moving by its latest message,
// and moves in the same sort, by the list's one move with no flash of its own. The room open stays
// where it stood as it opened, read or not, so nothing moves under the pointer: one opened from
// Unread is held there until another opens, and one read as it opened stays in its section.
describe("Unread on top", () => {
    const three = "c0000003-0000-4000-8000-000000000000";
    const dmOne = "d0000001-0000-4000-8000-000000000000";

    /** The rows in the store's order, by id. */
    function order(s: ReturnType<typeof createChannelStore>): string[] {
        return s.listed.map(r => r.channel_id);
    }

    function threeRooms(): ReturnType<typeof createChannelStore> {
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        // the platform's order: the newest last message first
        s.setSidebar([
            row(one, { last_message_at: "2026-12-09T10:03:00Z" }),
            row(two, { last_message_at: "2026-12-09T10:02:00Z" }),
            row(three, { last_message_at: "2026-12-09T10:01:00Z", last_message_id: 12, read_cursor: 10, is_unread: true })
        ]);
        return s;
    }

    test("is off until the person turns it on, and the rows keep the platform's order", () => {
        const s = threeRooms();

        expect(s.isUnreadFirst).toBe(false);
        expect(order(s)).toEqual([one, two, three]);
    });

    test("puts the unread rows first, in the platform's order among them, and gives the order back when off", () => {
        const s = threeRooms();

        s.setUnreadFirst(true);
        expect(order(s)).toEqual([three, one, two]);

        s.setUnreadFirst(false);
        expect(order(s)).toEqual([one, two, three]);
    });

    test("holds a row marked unread first, from this device's mark or another's", () => {
        const s = threeRooms();
        s.setUnreadFirst(true);

        s.applyMarkRead(two, { read_cursor: 8, last_message_id: 10, is_marked_unread: true, first_unread_id: 9, unread_count: 2, mention_count: 0, all_mention_count: 0 });

        expect(order(s)).toEqual([two, three, one]);
        expect(isUnreadPlaced(s.rowOf(two)!, s.activeChannelId, s.heldUnreadId)).toBe(true);
    });

    test("moves a channel turning unread first, and keeps it newest among the read rooms after a read elsewhere", () => {
        const s = threeRooms();
        s.setUnreadFirst(true);

        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 11 }, "2026-12-09T10:04:00Z");
        expect(order(s)).toEqual([two, three, one]);

        s.applyPersonalEvent("channel.read", { channel_id: two, read_cursor: 11, last_message_id: 11, id: "5e0000a1-0000-4000-8000-000000000000" });
        expect(order(s)).toEqual([three, two, one]);
    });

    test("a channel signal moves the room by time with Unread on top off, behind favorites", () => {
        const s = threeRooms();
        s.applyPrefs(three, { is_favorite: true });
        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 11 }, "2026-12-09T10:04:00Z");

        expect(order(s)).toEqual([three, two, one]);
    });

    test("a duplicate, older signal or late copy cannot replace the newest known time", () => {
        const s = threeRooms();
        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 15 }, "2026-12-09T10:06:00Z");
        expect(order(s)).toEqual([two, one, three]);
        s.applyChannelLast(two, { id: 15, at: "2026-12-09T10:02:30Z", isOwn: false });
        s.applyPersonalEvent("room.rang", { channel_id: two, newest_message_id: 15, writers: [] });
        s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 14 });
        s.applyChannelLast(two, { id: 14, at: "2026-12-09T10:07:00Z", isOwn: false });
        expect(s.rowOf(two)?.last_message_at).toBe("2026-12-09T10:02:30Z");
        expect(order(s)).toEqual([one, two, three]);
    });

    test("replaying signals over a thousand rows sorts only once and keeps a newer sidebar time", () => {
        const s = threeRooms();
        s.setSidebar([row(one, { last_message_at: "2026-12-09T10:05:00Z" }), row(two),
            ...Array.from({ length: 998 }, (_, n) => row(String(n)))]);
        s.setUnreadFirst(true);
        let sorts = 0;
        const stop = watch(() => s.rows, () => sorts++, { flush: "sync" });
        s.batchRows(() => {
            s.applyPersonalEvent("channel.unread", { channel_id: two, message_id: 13 }, "2026-12-09T10:03:00Z");
            s.applyPersonalEvent("room.rang", { channel_id: "2", newest_message_id: 15, writers: [] }, "2026-12-09T10:04:00Z");
            s.applyMarkRead(two, { read_cursor: 13, last_message_id: 13 });
        });
        stop();
        expect(sorts).toBe(1);
        expect(order(s).slice(0, 3)).toEqual([one, "2", two]);
    });

    test("holds the room opened from Unread there while it is open and read, and puts it back once another opens", () => {
        const s = threeRooms();
        s.setUnreadFirst(true);

        s.setActive(three);
        expect(s.heldUnreadId).toBe(three);
        s.applyMarkRead(three, { read_cursor: 12, last_message_id: 12 });
        expect(s.rowOf(three)?.is_unread).toBe(false);
        expect(order(s)).toEqual([three, one, two]);

        s.setActive(one);
        expect(s.heldUnreadId).toBeNull();
        expect(order(s)).toEqual([one, two, three]);
    });

    test("never moves the room open into Unread: a message it shows as it comes, or a mark of it unread, waits for the next switch", () => {
        const s = threeRooms();
        s.setUnreadFirst(true);
        s.setActive(one);

        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 11 });
        expect(order(s)).toEqual([three, one, two]);
        s.applyMarkRead(one, { read_cursor: 8, last_message_id: 11, is_marked_unread: true, first_unread_id: 9, unread_count: 3, mention_count: 0, all_mention_count: 0 });
        expect(order(s)).toEqual([three, one, two]);

        s.setActive(two);
        expect(order(s)).toEqual([one, three, two]);
    });

    test("a direct message's live time still orders the rows under Unread and under the rest", () => {
        const s = threeRooms();
        s.setSidebar([...s.rows, row(dmOne, { channel_type: "dm", room_kind: "person", last_message_at: "2026-12-09T09:00:00Z" })]);
        s.setUnreadFirst(true);

        s.applyPersonalEvent("dm.preview", { channel_id: dmOne, message_id: 20, preview: "on my way", sent_at: "2026-12-09T10:05:00Z", sender: { nick_name: "Ada", last_name: "Lovelace" } });

        expect(order(s)).toEqual([dmOne, three, one, two]);
    });

    // A sort of a thousand reactive rows takes about 2 ms, so Mark all as read clearing 300 rows a
    // sort each would block the page for over half a second; a list of saves sorts once.
    test("sorts the rows once for a list of saves, however many rooms it holds, each row placed by it", () => {
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        const id = (n: number): string => `c${String(n).padStart(7, "0")}-0000-4000-8000-000000000000`;
        const at = (n: number): string => new Date(Date.UTC(2026, 11, 9) - n * 60000).toISOString();
        s.setSidebar(Array.from({ length: 1000 }, (_, n) => n % 3 === 0
            ? row(id(n), { last_message_at: at(n), last_message_id: 12, read_cursor: 10, is_unread: true })
            : row(id(n), { last_message_at: at(n) })));
        s.setUnreadFirst(true);
        let sorts = 0;
        const stop = watch(() => s.rows, () => sorts++, { flush: "sync" });

        s.applyMarkReads(s.rows.filter(r => r.is_unread).slice(0, 300).map(r => ({ channelId: r.channel_id, result: { read_cursor: 12, last_message_id: 12 } })));
        stop();

        expect(sorts).toBe(1);
        // the 34 rows still unread first, in the platform's order, then the rest in theirs
        expect(s.listed.slice(0, 34).every(r => r.is_unread)).toBe(true);
        expect(s.listed[34].channel_id).toBe(id(0));
    });
});

// A room past 100 members rings one bell instead of telling each member on their own topic. The
// ring lists every writer it covers, so the row bolds by the same rule a small room's signal follows.
describe("room.rang", () => {
    const me = "a0000001-0000-4000-8000-000000000000";
    const other = "a0000002-0000-4000-8000-000000000000";
    const blockedAlias = "a0000003-0000-4000-8000-000000000000";

    function ringStore(rows: SidebarRow[] = [row(one), row(two)]): { store: ReturnType<typeof createChannelStore>, reloads: () => number } {
        let reloads = 0;
        const s = createChannelStore({
            reloadSidebar: () => reloads++,
            retryFirstLoad: () => undefined,
            personAliasGuid: me,
            isBlocked: alias => alias === blockedAlias
        });
        s.setSidebar(rows);
        return { store: s, reloads: () => reloads };
    }

    function ring(extra: Record<string, unknown> = {}): Record<string, unknown> {
        return { channel_id: one, newest_message_id: 12, writers: [{ alias: other, message_id: 12, by_rock: false }], more: false, all_ids: [], ...extra };
    }

    /** An @all a ring names, by its author, who is someone else unless a test says otherwise. */
    function all(messageId: number, extra: Record<string, unknown> = {}): Record<string, unknown> {
        return { message_id: messageId, parent_id: null, alias: other, by_rock: false, ...extra };
    }

    test("counts no @all that was withdrawn before the ring", () => {
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined, personAliasGuid: me, isWithdrawn: id => id === 12 });
        s.setSidebar([row(one), row(two)]);

        s.applyPersonalEvent("room.rang", ring({ newest_message_id: 12, all_ids: [all(11), all(12)] }));

        expect(s.rowOf(one)?.all_mention_count).toBe(1);
    });

    test("bolds a room past its read position by a writer who is not the reader, and moves its pointer", () => {
        const { store: s } = ringStore();

        s.applyPersonalEvent("room.rang", ring());

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: true, last_message_id: 12 }));
        expect(s.rowOf(two)?.is_unread).toBe(false);
    });

    test("changes nothing when the newest message is at or below the read position", () => {
        const { store: s } = ringStore();

        s.applyPersonalEvent("room.rang", ring({ newest_message_id: 10, writers: [{ alias: other, message_id: 10, by_rock: false }] }));

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, last_message_id: 10 }));
    });

    test("a message the reader typed does not bold; a post Rock made in her name does", () => {
        const { store: typed } = ringStore();
        typed.applyPersonalEvent("room.rang", ring({ writers: [{ alias: me, message_id: 12, by_rock: false }] }));
        expect(typed.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, last_message_id: 12, last_message_is_own: true }));

        const { store: posted } = ringStore();
        posted.applyPersonalEvent("room.rang", ring({ writers: [{ alias: me, message_id: 12, by_rock: true }] }));
        expect(posted.rowOf(one)?.is_unread).toBe(true);
    });

    test("only people the reader blocked do not bold; anyone else beside them does", () => {
        const { store: s } = ringStore();

        s.applyPersonalEvent("room.rang", ring({ writers: [{ alias: blockedAlias, message_id: 12, by_rock: false }] }));
        expect(s.rowOf(one)?.is_unread).toBe(false);

        s.applyPersonalEvent("room.rang", ring({ newest_message_id: 13, writers: [{ alias: blockedAlias, message_id: 12, by_rock: false }, { alias: other, message_id: 13, by_rock: false }] }));
        expect(s.rowOf(one)?.is_unread).toBe(true);
    });

    test("a bell ending with a blocked writer moves the room by its newest visible writer only", () => {
        const { store: s } = ringStore([row(two, { last_message_at: "2026-09-23T10:01:00Z" }), row(one)]);
        const writers = [{ alias: other, message_id: 11 }, { alias: blockedAlias, message_id: 12 }];

        s.applyPersonalEvent("room.rang", ring({ writers }), "2026-09-23T10:02:00Z");

        expect(s.listed[0]).toMatchObject({ channel_id: one, last_message_id: 11, last_message_at: "2026-09-23T10:02:00Z", is_unread: true });
        s.applyPersonalEvent("room.rang", ring({ writers }), "2026-09-23T10:03:00Z");
        expect(s.rowOf(one)?.last_message_at).toBe("2026-09-23T10:02:00Z");
    });

    test("more writers than the ring lists bolds", () => {
        const { store: s } = ringStore();

        s.applyPersonalEvent("room.rang", ring({ writers: [{ alias: me, message_id: 12, by_rock: false }], more: true }));

        expect(s.rowOf(one)?.is_unread).toBe(true);
    });

    test("the room open here changes nothing, its own topic shows it", () => {
        const { store: s } = ringStore();
        s.setActive(one);

        s.applyPersonalEvent("room.rang", ring({ all_ids: [all(12)] }));

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, last_message_id: 10, all_mention_count: 0 }));
    });

    test("leaving a large room counts only the @all messages still unseen", () => {
        const { store: s } = ringStore();
        s.setActive(one);
        s.applyPersonalEvent("room.rang", ring({ all_ids: [all(11), all(12)] }));
        s.applyMarkRead(one, { read_cursor: 11, last_message_id: 12 });
        s.setActive(two);
        expect(s.rowOf(one)?.all_mention_count).toBe(1);
    });

    test("a ring for a room the sidebar does not hold reads nothing", () => {
        const { store: s, reloads } = ringStore();

        s.applyPersonalEvent("room.rang", ring({ channel_id: hidden }));

        expect(reloads()).toBe(0);
    });

    test("@all counts once, however many rings list it", () => {
        const { store: s } = ringStore();

        s.applyPersonalEvent("room.rang", ring({ all_ids: [all(12)] }));
        s.applyPersonalEvent("room.rang", ring({ newest_message_id: 13, writers: [{ alias: other, message_id: 13, by_rock: false }], all_ids: [all(12), all(13, { parent_id: 4 })] }));

        expect(s.rowOf(one)?.all_mention_count).toBe(2);
        expect(s.rowOf(one)?.mention_count).toBe(0);
    });

    test("@all never counts at or below the read position, or again when the latest sidebar lists it as counted", () => {
        const { store: s } = ringStore();
        s.setSidebar([row(one, { read_cursor: 8 }), row(two)], [{ message_id: 9 }]);

        s.applyPersonalEvent("room.rang", ring({ all_ids: [all(8), all(9)] }));

        expect(s.rowOf(one)?.all_mention_count).toBe(0);
    });

    test("@all an edit added to a message the latest sidebar holds counts, since its list does not name it", () => {
        const { store: s } = ringStore([row(one, { read_cursor: 8, last_message_id: 10 }), row(two)]);

        s.applyPersonalEvent("room.rang", ring({ all_ids: [all(9)] }));

        expect(s.rowOf(one)?.all_mention_count).toBe(1);
    });

    // A workflow posts "@all Doors open at 9" in Pastor Ann's name: the post is news to her and
    // bolds, but names nobody but herself, as a small room's @all, a reload and the inbox all hold.
    test("@all in the reader's name is not counted, though it is not her newest, nor when Rock posted it; Rock's post still bolds", () => {
        const { store: s } = ringStore();

        s.applyPersonalEvent("room.rang", ring({ newest_message_id: 13, writers: [{ alias: me, message_id: 13, by_rock: false }], all_ids: [all(12, { alias: me })] }));
        expect(s.rowOf(one)?.all_mention_count).toBe(0);

        s.applyPersonalEvent("room.rang", ring({ newest_message_id: 14, writers: [{ alias: me, message_id: 14, by_rock: true }], all_ids: [all(14, { alias: me, by_rock: true })] }));
        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: true, all_mention_count: 0 }));
    });

    // Ana blocked Ben: his @all in a big room is no mention to her, live as on a reload, even when
    // he wrote again in the same window so that it is not his newest message.
    test("@all by someone the reader blocked is not counted, though it is not their newest", () => {
        const { store: s } = ringStore();

        s.applyPersonalEvent("room.rang", ring({ newest_message_id: 13, writers: [{ alias: blockedAlias, message_id: 13, by_rock: false }], all_ids: [all(12, { alias: blockedAlias })] }));

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, all_mention_count: 0 }));
    });

    test("a writer whose newest message is at or below the read position is no news", () => {
        const { store: s } = ringStore([row(one, { read_cursor: 13, last_message_id: 13 }), row(two)]);

        s.applyPersonalEvent("room.rang", ring({ newest_message_id: 14, writers: [{ alias: other, message_id: 13, by_rock: false }, { alias: me, message_id: 14, by_rock: false }] }));

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, last_message_id: 14 }));
    });

    test("knows the reader whatever the case of her alias", () => {
        const { store: s } = ringStore();

        s.applyPersonalEvent("room.rang", ring({ newest_message_id: 13, writers: [{ alias: me.toUpperCase(), message_id: 13, by_rock: false }], all_ids: [all(12, { alias: me.toUpperCase() })] }));

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, all_mention_count: 0, last_message_is_own: true }));
    });

    // An @all that also names the reader reaches her by name on her own topic and in the ring; the
    // two may land in either order, and the message counts once, by name, as a reload counts it.
    test("a message that names the reader and everyone counts once, by name, whichever lands first", () => {
        const { store: ringFirst } = ringStore();
        ringFirst.applyPersonalEvent("room.rang", ring({ all_ids: [all(12)] }));
        ringFirst.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 12, parent_id: null, in_channel: true, all: false });
        expect(ringFirst.rowOf(one)).toEqual(expect.objectContaining({ mention_count: 1, all_mention_count: 0 }));

        const { store: nameFirst } = ringStore();
        nameFirst.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 12, parent_id: null, in_channel: true, all: false });
        nameFirst.applyPersonalEvent("room.rang", ring({ all_ids: [all(12)] }));
        expect(nameFirst.rowOf(one)).toEqual(expect.objectContaining({ mention_count: 1, all_mention_count: 0 }));
    });

    test("leaving after Mark unread counts an @all heard in the open room only once", () => {
        const { store: s } = ringStore();
        s.setActive(one);
        s.applyPersonalEvent("room.rang", ring({ all_ids: [all(12)] }));
        s.applyPersonalEvent("channel.unread", { channel_id: one, message_id: 12 });
        s.applyPersonalEvent("channel.read", { channel_id: one, read_cursor: 12 });
        s.applyMarkRead(one, { read_cursor: 11, last_message_id: 12, is_marked_unread: true, first_unread_id: 12, unread_count: 1, mention_count: 0, all_mention_count: 1 });
        s.setActive(two);
        expect(s.rowOf(one)?.all_mention_count).toBe(1);
    });

    test("an older save cannot clear a mention that arrives before the bell", () => {
        const { store: s } = ringStore();
        const sent = s.saveSent();
        s.applyPersonalEvent("channel.mention", { channel_id: one, message_id: 12, in_channel: true });
        s.applyMarkRead(one, { read_cursor: 10, last_message_id: 10 }, sent);
        s.applyPersonalEvent("room.rang", ring());
        expect(s.rowOf(one)).toMatchObject({ is_unread: true, mention_count: 1 });
    });

    test("a read past a counted @all takes it off", () => {
        const { store: s } = ringStore();
        s.applyPersonalEvent("room.rang", ring({ all_ids: [all(12)] }));

        s.applyMarkRead(one, { read_cursor: 12, last_message_id: 12 });

        expect(s.rowOf(one)).toEqual(expect.objectContaining({ is_unread: false, all_mention_count: 0 }));
    });
});

// The platform's own rule for a conversation with no name, by its first names in its own order.
describe("the name of a conversation being started", () => {
    const people = (...names: (string | null)[]): ChatPerson[] => names.map((name, index) => ({ person_alias_guid: `a${index}`, nick_name: name, last_name: "Lee", avatar_url: null }));

    test.each([
        ["one other person, in full", people("Anna"), "Anna Lee"],
        ["two, whatever order they were chosen in", people("Bradley", "Alisha"), "Alisha and Bradley"],
        ["four", people("Ted", "Naomi", "Hector", "Alisha"), "Alisha, Hector, Naomi and Ted"],
        ["more than four", people("Alisha", "Hector", "Bradley", "Rachel", "Naomi", "Ted"), "Alisha, Bradley, Hector, Naomi and 2 more"],
        ["an accent and a small letter, sorted as the platform does", people("Zoe", "bella", "Ben", "Ánna"), "Ánna, bella, Ben and Zoe"],
        ["somebody with a last name alone", people("Zoe", null), "Lee and Zoe"]
    ])("%s", (_case, chosen, title) => {
        expect(startedTitle(chosen)).toBe(title);
    });

    test("the people its row draws are the ones named first, in the same order", () => {
        expect(startedPeople(people("Ted", "Naomi", "Hector", "Alisha", "Bradley")).map(person => person.nick_name)).toEqual(["Alisha", "Bradley", "Hector", "Naomi"]);
    });
});

describe("a hidden room", () => {
    test("leaves the list as it is hidden, the one open staying until another opens", () => {
        const s = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        s.setSidebar([row(one), row(two)]);
        s.activeChannelId = one;

        s.applyPrefs(one, { hidden: true });
        s.applyPrefs(two, { hidden: true });
        expect(s.listed.map(r => r.channel_id)).toEqual([one]);

        s.activeChannelId = null;
        expect(s.listed).toEqual([]);
    });
});
