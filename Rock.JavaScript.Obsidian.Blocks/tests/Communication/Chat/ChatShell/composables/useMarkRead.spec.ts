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
// The read position is saved on events only: leaving the channel, the page going to the
// background or losing focus, and close. Never on open, never on a send, never on a timer.
import { computed, watch } from "vue";
import {
    createKeepaliveSave,
    createMarkAll,
    createReadTracker,
    createTabReads,
    MarkAll,
    markAllSentence,
    PageEventTargets,
    TabReads
} from "../../../../../src/Communication/Chat/ChatShell/composables/useMarkRead.partial";
import type { ActionNotice } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import type { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";
import { ChannelStore, createChannelStore, RowView } from "../../../../../src/Communication/Chat/ChatShell/stores/channelStore.partial";
import type { StatusChannel } from "../../../../../src/Communication/Chat/ChatShell/composables/statusTabs.partial";
import { ChatError, MarkReadResult, SidebarRow } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const channel = "c0000001-0000-4000-8000-000000000000";
const other = "c0000002-0000-4000-8000-000000000000";

function tracker(): { tracker: ReturnType<typeof createReadTracker>, saves: string[], saved: string[] } {
    const saves: string[] = [];
    const saved: string[] = [];
    const t = createReadTracker({
        save: async (channelId, messageId) => {
            saves.push(`${channelId}:${messageId}`);
            return { read_cursor: messageId, last_message_id: messageId };
        },
        onSaved: (channelId, result) => saved.push(`${channelId}:${result.read_cursor}`)
    });
    return { tracker: t, saves, saved };
}

type Listeners = Record<string, Array<() => void>>;

function page(): { targets: PageEventTargets, fire: (type: string) => void, listeners: () => number } {
    const onDocument: Listeners = {};
    const onWindow: Listeners = {};
    const add = (map: Listeners) => (type: string, listener: () => void): void => {
        (map[type] ??= []).push(listener);
    };
    const remove = (map: Listeners) => (type: string, listener: () => void): void => {
        map[type] = (map[type] ?? []).filter(l => l !== listener);
    };
    const targets: PageEventTargets = {
        document: { visibilityState: "visible", addEventListener: add(onDocument), removeEventListener: remove(onDocument) },
        window: { addEventListener: add(onWindow), removeEventListener: remove(onWindow) }
    };
    return {
        targets,
        fire: (type: string) => {
            if (type === "hidden") {
                targets.document.visibilityState = "hidden";
                (onDocument["visibilitychange"] ?? []).forEach(l => l());
            }
            else if (type === "visible") {
                targets.document.visibilityState = "visible";
                (onDocument["visibilitychange"] ?? []).forEach(l => l());
            }
            else {
                (onWindow[type] ?? []).forEach(l => l());
            }
        },
        listeners: () => [...Object.values(onDocument), ...Object.values(onWindow)].reduce((n, l) => n + l.length, 0)
    };
}

/** The jsdom environment has no fetch Response, so the save is handed the part of one it reads. */
function fakeResponse(status: number, body: unknown): Response {
    return { ok: status >= 200 && status < 300, status, json: async () => body } as unknown as Response;
}

async function settle(): Promise<void> {
    for (let i = 0; i < 10; i++) {
        await Promise.resolve();
    }
}

describe("createReadTracker", () => {
    test("opening a channel saves nothing", async () => {
        const { tracker: t, saves } = tracker();

        t.open(channel, 10);
        t.seen(12);
        await settle();

        expect(saves).toEqual([]);
    });

    test("leaving saves the newest message that was on screen", async () => {
        const { tracker: t, saves, saved } = tracker();
        t.open(channel, 10);

        t.seen(11);
        t.seen(14);
        t.seen(12);
        await t.leave();

        expect(saves).toEqual([`${channel}:14`]);
        expect(saved).toEqual([`${channel}:14`]);
    });

    test("nothing is sent when nothing newer than the stored position was seen", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 20);

        t.seen(18);
        t.seen(20);
        await t.leave();

        expect(saves).toEqual([]);
    });

    test("a second event with nothing new since the first save sends nothing", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 1);
        t.seen(5);

        await t.flush();
        await t.flush();

        expect(saves).toEqual([`${channel}:5`]);
    });

    test("background, lost focus and close each save, and becoming visible does not", async () => {
        const { tracker: t, saves } = tracker();
        const p = page();
        t.attach(p.targets);
        t.open(channel, 1);

        t.seen(2);
        p.fire("hidden");
        await settle();
        p.fire("visible");
        await settle();
        t.seen(3);
        p.fire("blur");
        await settle();
        t.seen(4);
        p.fire("pagehide");
        await settle();

        expect(saves).toEqual([`${channel}:2`, `${channel}:3`, `${channel}:4`]);
    });

    test("after leaving, events save nothing for the channel that was left", async () => {
        const { tracker: t, saves } = tracker();
        const p = page();
        t.attach(p.targets);
        t.open(channel, 1);
        t.seen(2);
        await t.leave();

        p.fire("blur");
        await settle();

        expect(saves).toEqual([`${channel}:2`]);
    });

    test("opening another channel starts from that channel's own stored position", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 1);
        t.seen(2);
        await t.leave();

        t.open(other, 50);
        t.seen(40);
        await t.leave();

        expect(saves).toEqual([`${channel}:2`]);
    });

    test("leaving lets go of the channel at once, so one opened while the save is in flight keeps its own position", async () => {
        const saves: string[] = [];
        let finish!: () => void;
        const t = createReadTracker({
            save: (channelId, messageId) => {
                saves.push(`${channelId}:${messageId}`);

                // Only the save made on leaving is held in flight; later ones answer at once.
                if (saves.length > 1) {
                    return Promise.resolve({ read_cursor: messageId, last_message_id: messageId });
                }
                return new Promise(resolve => finish = () => resolve({ read_cursor: messageId, last_message_id: messageId }));
            },
            onSaved: () => undefined
        });
        t.open(channel, 1);
        t.seen(2);

        const leaving = t.leave();
        t.open(other, 10);
        t.seen(11);
        finish();
        await leaving;
        await t.flush();

        expect(saves).toEqual([`${channel}:2`, `${other}:11`]);
    });

    test("the listeners come off", () => {
        const { tracker: t } = tracker();
        const p = page();

        const detach = t.attach(p.targets);
        expect(p.listeners()).toBeGreaterThan(0);
        detach();

        expect(p.listeners()).toBe(0);
    });

    test("a failed save is tried again on the next event", async () => {
        const saves: number[] = [];
        let failing = true;
        const t = createReadTracker({
            save: async (_c, messageId) => {
                saves.push(messageId);
                return failing ? null : { read_cursor: messageId, last_message_id: messageId };
            },
            onSaved: () => undefined
        });
        t.open(channel, 1);
        t.seen(3);

        await t.flush();
        failing = false;
        await t.flush();

        expect(saves).toEqual([3, 3]);
    });
});

// Mark unread moves the person's place back above a message, and the visit holds it there: what
// they scroll past is not saved until they leave, send, or press Mark as read, so the line and
// the bold are still there when they come back.
// A row seen in a window far back counts only when the window holds every message from the read
// position up to it: rows seen above an unseen gap never mark the gap read.
describe("rows seen in a window far back", () => {
    test("a row seen in a window above an unseen gap saves nothing", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 100);

        // the window holds 476 to 525, far above the position at 100
        t.seen(500, 476);
        await t.leave();

        expect(saves).toEqual([]);
    });

    test("a row seen in a window that holds the position saves", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 480);

        t.seen(500, 476);
        await t.leave();

        expect(saves).toEqual([`${channel}:500`]);
    });

    // A window reaching the conversation's first message holds everything before its rows.
    test("a row seen in a window from the first message saves", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, null);

        t.seen(12, 0);
        await t.leave();

        expect(saves).toEqual([`${channel}:12`]);
    });
});

// A jump puts the person over messages that were never on their screen: only what was on it, on from
// the position with nothing left out, counts as read, until the newest is seen.
describe("after a jump to a message", () => {
    /** Messages 101 to 150 past a position at 100, those the person sent left out of the news, or a window of them. */
    function jumpedIn(options: { from?: number, to?: number, isToNewest?: boolean, own?: number[], position?: number | null, readTo?: number } = {}): ReturnType<typeof tracker> {
        const { from = 0, to = 150, isToNewest = true, own = [], position = 100, readTo = 0 } = options;
        const made = tracker();
        made.tracker.show(channel);
        if (position !== null) {
            made.tracker.open(channel, position);
        }
        made.tracker.jumped(() => ({
            from,
            newest: isToNewest ? to : null,
            readTo,
            nextNews: messageId => Array.from({ length: Math.max(0, to - messageId) }, (_, index) => messageId + index + 1).find(id => id > 100 && !own.includes(id)) ?? null
        }));
        return made;
    }

    const see = (t: ReturnType<typeof tracker>["tracker"], ...ids: number[]): void => ids.forEach(id => t.seen(id));

    test("the rows round the message read nothing while the first unread was not on screen", async () => {
        const { tracker: t, saves } = jumpedIn();
        see(t, 119, 120, 121);
        await t.leave();
        expect(saves).toEqual([]);
    });

    test("the newest seen reads everything, and rows count as they come from then", async () => {
        const { tracker: t, saves } = jumpedIn();
        see(t, 120, 150);
        await t.flush();
        see(t, 160);
        await t.leave();
        expect(saves).toEqual([`${channel}:150`, `${channel}:160`]);
    });

    test("the end of a window far back is not the newest", async () => {
        const { tracker: t, saves } = jumpedIn({ to: 130, isToNewest: false });
        see(t, 120, 130);
        await t.leave();
        expect(saves).toEqual([]);
    });

    test("reading on from the first unread counts up to the first message left out", async () => {
        const { tracker: t, saves } = jumpedIn();
        see(t, 101, 102, 103, 105, 106);
        await t.leave();
        expect(saves).toEqual([`${channel}:103`]);
    });

    test("scrolled up from the message to the first unread, what was on screen on the way counts", async () => {
        const { tracker: t, saves } = jumpedIn();
        see(t, 106, 105, 104, 103, 102, 101);
        await t.leave();
        expect(saves).toEqual([`${channel}:106`]);
    });

    test("a message of the person's own leaves no gap", async () => {
        const { tracker: t, saves } = jumpedIn({ own: [101, 103] });
        see(t, 102, 104);
        await t.leave();
        expect(saves).toEqual([`${channel}:104`]);
    });

    test("rows that do not reach the position read nothing", async () => {
        const { tracker: t, saves } = jumpedIn({ from: 110 });
        see(t, 110, 111);
        await t.leave();
        expect(saves).toEqual([]);
    });

    test("rows seen before the position is known count from it once it is", async () => {
        const { tracker: t, saves } = jumpedIn({ position: null, from: 90 });
        see(t, 101, 102);
        t.open(channel, 100);
        await t.leave();
        expect(saves).toEqual([`${channel}:102`]);
    });

    test("a second jump keeps what was read and starts no other rule", async () => {
        const { tracker: t, saves } = jumpedIn();
        see(t, 101, 102);
        t.jumped(() => ({ from: 0, newest: 150, readTo: 0, nextNews: id => [101, 102, 103, 104, 120, 150].find(news => news > id) ?? null }));
        see(t, 120);
        await t.leave();
        expect(saves).toEqual([`${channel}:102`]);
    });

    test("the person saying it is read ends it", async () => {
        const { tracker: t, saves } = jumpedIn();
        see(t, 120);
        t.readTo(150);
        await t.leave();
        expect(saves).toEqual([`${channel}:150`]);
    });

    test("a position marked unread holds, and once let go only rows on from it count", async () => {
        const { tracker: t, saves } = jumpedIn();
        t.hold(channel, 110);
        see(t, 111, 150);
        await t.flush();
        t.release();
        see(t, 112, 113);
        await t.flush();
        see(t, 111);
        await t.leave();
        expect(saves).toEqual([`${channel}:113`]);
    });

    test("a message marked unread after reading on: only what is seen anew counts, and a refused mark leaves all of it read", async () => {
        const all = Array.from({ length: 30 }, (_, index) => 101 + index);
        const { tracker: t, saves } = jumpedIn();
        see(t, ...all);
        t.hold(channel, 110);
        t.release();
        see(t, 111, 112, 113, 114, 115);
        await t.leave();
        expect(saves).toEqual([`${channel}:115`]);

        const refused = jumpedIn();
        see(refused.tracker, ...all);
        refused.tracker.hold(channel, 110)();
        see(refused.tracker, 131);
        await refused.tracker.leave();
        expect(refused.saves).toEqual([`${channel}:131`]);
    });

    test("read further on another device, it goes on from there", async () => {
        const { tracker: t, saves } = jumpedIn({ readTo: 119 });
        see(t, 120, 121);
        await t.leave();
        expect(saves).toEqual([`${channel}:121`]);
    });

    test("a jump among the person's own messages at the end does not read the news above them", async () => {
        const { tracker: t, saves } = jumpedIn({ own: Array.from({ length: 49 }, (_, index) => 102 + index) });
        see(t, 140);
        await t.leave();
        expect(saves).toEqual([]);
    });

    test("another conversation begins with no jump", async () => {
        const { tracker: t, saves } = jumpedIn();
        await t.leave();
        t.show(other);
        t.open(other, 5);
        see(t, 120);
        await t.leave();
        expect(saves).toEqual([`${other}:120`]);
    });
});

describe("holding a position marked unread", () => {
    test("from the press, over a save still on its way, nothing seen is saved, nor is anything on leaving", async () => {
        const saves: string[] = [];
        const answers: Array<(answer: MarkReadResult | null) => void> = [];
        const t = createReadTracker({
            save: (channelId, messageId) => {
                saves.push(`${channelId}:${messageId}`);
                return new Promise<MarkReadResult | null>(resolve => answers.push(resolve));
            },
            onSaved: () => undefined
        });
        t.open(channel, 10);
        t.seen(14);
        void t.flush();

        t.hold(channel, 11);
        expect(t.isHeld(channel)).toBe(true);
        answers[0]({ read_cursor: 14, last_message_id: 14 });
        await settle();
        expect(t.isHeld(channel)).toBe(true);

        t.seen(15);
        t.seen(16);
        await t.flush();
        await t.leave();

        expect(saves).toEqual([`${channel}:14`]);
    });

    // An outage fails both: the position the save had claimed is not taken for one the platform holds.
    test("a refused mark over a save that failed too leaves the position to be saved again", async () => {
        const saves: string[] = [];
        const answers: Array<(answer: MarkReadResult | null) => void> = [];
        const t = createReadTracker({
            save: (channelId, messageId) => {
                saves.push(`${channelId}:${messageId}`);
                return new Promise<MarkReadResult | null>(resolve => answers.push(resolve));
            },
            onSaved: () => undefined
        });
        t.open(channel, 10);
        t.seen(14);
        void t.flush();
        const undo = t.hold(channel, 11);
        answers[0](null);
        await settle();
        undo();

        void t.leave();

        expect(saves).toEqual([`${channel}:14`, `${channel}:14`]);
    });

    // The sidebar's bold on the open room is drawn from this one answer, so it must be watched.
    test("is held for that room only, and the answer is reactive", async () => {
        const { tracker: t } = tracker();
        t.open(channel, 10);
        const isHeld = computed(() => t.isHeld(channel));
        const isOtherHeld = computed(() => t.isHeld(other));
        expect(isHeld.value).toBe(false);

        t.hold(channel, 7);

        expect(isHeld.value).toBe(true);
        expect(isOtherHeld.value).toBe(false);
    });

    test("release ends it, as a send and Mark as read do: what is read after is saved as today", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 10);
        t.hold(channel, 7);
        t.seen(12);

        t.release();
        expect(t.isHeld(channel)).toBe(false);
        t.seen(14);
        await t.flush();

        expect(saves).toEqual([`${channel}:14`]);
    });

    test("a new show or leaving ends it, and leaving writes nothing", async () => {
        const { tracker: t, saves } = tracker();

        t.open(channel, 10);
        t.hold(channel, 7);
        t.show(other);
        expect(t.isHeld(channel)).toBe(false);

        t.open(channel, 10);
        t.hold(channel, 7);
        await t.leave();
        expect(t.isHeld(channel)).toBe(false);

        expect(saves).toEqual([]);
    });

    // The history of a room opened from what the page held lands in the same visit, and may have
    // been read before the mark reached it.
    test("its position learned again in the same visit keeps it, at the mark", async () => {
        const { tracker: t, saves } = tracker();
        t.show(channel);
        t.hold(channel, 7);

        t.open(channel, 10);
        t.seen(12);
        await t.flush();
        expect(t.isHeld(channel)).toBe(true);
        expect(t.readHere()).toEqual({ key: channel, messageId: 7 });
        await t.leave();

        expect(saves).toEqual([]);
    });

    // Mark all as read lets go of the hold before its call, which can fail.
    test("let go for a call still out, what is seen is neither saved nor told until the answer; held again, it never is", async () => {
        const saves: string[] = [];
        const told: number[] = [];
        const t = createReadTracker({
            save: async (channelId, messageId) => {
                saves.push(`${channelId}:${messageId}`);
                return { read_cursor: messageId, last_message_id: messageId };
            },
            onSaved: () => undefined,
            tell: (_channelId, messageId) => told.push(messageId)
        });
        t.open(channel, 10);
        t.hold(channel, 7);

        const failed = t.letGo();
        expect(t.isHeld(channel)).toBe(false);
        t.seen(12);
        t.open(channel, 7);
        await t.flush();
        failed(true);
        expect(t.isHeld(channel)).toBe(true);
        await t.flush();
        expect([saves, told]).toEqual([[], []]);

        const answered = t.letGo();
        t.seen(12);
        await t.flush();
        expect(saves).toEqual([]);
        answered(false);
        await t.flush();
        expect([saves, told]).toEqual([[`${channel}:12`], [12]]);
    });

    test("let go for a call still out and left, nothing is saved; released by the person meanwhile, the answer changes nothing", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 10);
        t.hold(channel, 7);
        t.letGo();
        t.seen(12);
        await t.leave();
        expect(saves).toEqual([]);

        t.open(channel, 7);
        t.hold(channel, 7);
        const settleLate = t.letGo();
        t.release();
        t.seen(12);
        settleLate(true);
        expect(t.isHeld(channel)).toBe(false);
        await t.flush();
        expect(saves).toEqual([`${channel}:12`]);
    });

    // A refused mark changes nothing at the platform, so the visit goes back to what it had read,
    // and a message seen before the press and not yet saved is still saved on leaving.
    test("undone, as a refused mark is, the visit goes back to what it had seen and saved", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 10);
        t.seen(14);

        const undo = t.hold(channel, 7);
        undo();
        expect(t.isHeld(channel)).toBe(false);
        await t.leave();

        expect(saves).toEqual([`${channel}:14`]);
    });

    // A second mark in the same visit that the platform refuses leaves the first standing there,
    // so the visit keeps holding it: what is scrolled past must not be saved over the first mark.
    test("a refused second mark keeps the first mark's hold, and nothing scrolled past is saved on leaving", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 10);
        t.hold(channel, 7);

        const undoSecond = t.hold(channel, 4);
        undoSecond();
        expect(t.isHeld(channel)).toBe(true);
        t.seen(15);
        await t.leave();

        expect(saves).toEqual([]);
    });

    test("an undo that comes after the hold has ended takes nothing back", async () => {
        const { tracker: t, saves } = tracker();
        t.open(channel, 10);
        t.seen(14);

        const undo = t.hold(channel, 7);
        t.release();
        t.seen(15);
        undo();
        await t.leave();

        expect(saves).toEqual([`${channel}:15`]);
    });
});

// The save waits for the person to leave, so the person's other tabs in this browser are told of
// each message read at once instead: a room read in one tab is read in the others, with nothing
// added at the platform.
describe("telling the person's other tabs", () => {
    function telling(): { tracker: ReturnType<typeof createReadTracker>, told: string[] } {
        const told: string[] = [];
        const t = createReadTracker({
            save: async (_c, messageId) => ({ read_cursor: messageId, last_message_id: messageId }),
            onSaved: () => undefined,
            tell: (channelId, messageId) => told.push(`${channelId}:${messageId}`)
        });
        return { tracker: t, told };
    }

    /** The turn's seen messages, told together at its end. */
    const turnEnds = (): Promise<void> => Promise.resolve();

    test("a message that arrives in the open room and is seen is told at once, without a save", async () => {
        const { tracker: t, told } = telling();
        t.show(channel);
        t.open(channel, 10);

        t.seen(11);
        await turnEnds();

        expect(told).toEqual([`${channel}:11`]);
    });

    test("the messages seen in one turn are told once, the newest", async () => {
        const { tracker: t, told } = telling();
        t.show(channel);
        t.open(channel, 10);

        t.seen(11);
        t.seen(12);
        t.seen(13);
        await turnEnds();

        expect(told).toEqual([`${channel}:13`]);
    });

    test("nothing is told before the stored position is known, nor at or below it; what was seen above it is told once it is", async () => {
        const { tracker: t, told } = telling();
        t.show(channel);
        t.seen(9);
        t.seen(12);
        await turnEnds();
        expect(told).toEqual([]);

        t.open(channel, 10);
        await turnEnds();
        expect(told).toEqual([`${channel}:12`]);

        t.seen(12);
        t.seen(11);
        await turnEnds();
        expect(told).toEqual([`${channel}:12`]);
    });

    test("a room opened with nothing new says nothing", async () => {
        const { tracker: t, told } = telling();
        t.show(channel);
        t.open(channel, 10);
        t.seen(10);
        await turnEnds();

        expect(told).toEqual([]);
    });

    test("a room left says nothing more, and the next is told from its own position", async () => {
        const { tracker: t, told } = telling();
        t.open(channel, 10);
        t.seen(11);
        void t.leave();
        t.show(other);
        t.open(other, 20);
        t.seen(21);
        await turnEnds();

        expect(told).toEqual([`${other}:21`]);
    });

    // Its save goes only as the person leaves, so a sidebar read meanwhile answers from a position
    // behind it; the sidebar asks this for what was read here, to put back over that answer.
    test("says how far the open visit was read, as told, from the stored position until it is left", async () => {
        const { tracker: t } = telling();
        t.show(channel);
        t.seen(12);
        expect(t.readHere()).toBeNull();

        t.open(channel, 10);
        await turnEnds();
        expect(t.readHere()).toEqual({ key: channel, messageId: 12 });

        t.seen(13);
        await turnEnds();
        expect(t.readHere()).toEqual({ key: channel, messageId: 13 });

        void t.leave();
        expect(t.readHere()).toBeNull();
    });
});

describe("createTabReads", () => {
    const tenant = "10000000-0000-4000-8000-00000000000A";
    const anna = "A0000001-0000-4000-8000-00000000000B";
    const ben = "b0000002-0000-4000-8000-00000000000c";

    /** A browser's tabs: a line delivers to every other line of its name, never back to itself, as BroadcastChannel does. */
    function browser(): { open: (name: string) => StatusChannel, names: string[], closed: () => number } {
        const lines: Array<StatusChannel & { name: string, isClosed: boolean }> = [];
        const names: string[] = [];
        return {
            names,
            open: name => {
                names.push(name);
                const line = {
                    name,
                    isClosed: false,
                    onmessage: null as StatusChannel["onmessage"],
                    postMessage: (data: unknown): void => {
                        // a copy, as the browser's structured clone makes one
                        const copy = JSON.parse(JSON.stringify(data)) as unknown;
                        lines.filter(l => l !== line && l.name === name && !l.isClosed).forEach(l => l.onmessage?.({ data: copy } as MessageEvent));
                    },
                    close: (): void => {
                        line.isClosed = true;
                    }
                };
                lines.push(line);
                return line;
            },
            closed: () => lines.filter(l => l.isClosed).length
        };
    }

    function tab(b: ReturnType<typeof browser>, person: string): { reads: TabReads, heard: string[] } {
        const heard: string[] = [];
        const reads = createTabReads({ channel: b.open, tenantId: tenant, personAliasGuid: person, onRead: (channelId, readCursor, markNo) => heard.push(`${channelId}:${readCursor}${markNo ? ` after mark ${markNo}` : ""}`) });
        return { reads, heard };
    }

    test("a read in one tab reaches the person's other tabs, not itself", () => {
        const b = browser();
        const one = tab(b, anna);
        const two = tab(b, anna);
        const three = tab(b, anna);

        one.reads.tell(channel, 12, 0);

        expect(one.heard).toEqual([]);
        expect(two.heard).toEqual([`${channel}:12`]);
        expect(three.heard).toEqual([`${channel}:12`]);
    });

    test("a read says the newest mark unread its tab knew of", () => {
        const b = browser();
        const one = tab(b, anna);
        const two = tab(b, anna);

        one.reads.tell(channel, 12, 3);

        expect(two.heard).toEqual([`${channel}:12 after mark 3`]);
    });

    // The line's name holds no more than the page's own browser keys hold: the church and the
    // person, as the push choice is kept.
    test("the line is named for the church and the person, so another person's tabs never hear it", () => {
        const b = browser();
        const annas = tab(b, anna);
        const bens = tab(b, ben);

        annas.reads.tell(channel, 12, 0);

        expect(b.names[0]).toBe("rock-chat:reads:v2:10000000-0000-4000-8000-00000000000a:a0000001-0000-4000-8000-00000000000b");
        expect(bens.heard).toEqual([]);
    });

    test("a message that is not a read of this person's is dropped, whatever line it came on", () => {
        const b = browser();
        const annas = tab(b, anna);
        const line = b.open(b.names[0]);

        line.postMessage({ person_alias_guid: ben, channel_id: channel, read_cursor: 12, mark_no: 0 });
        line.postMessage({ person_alias_guid: anna, channel_id: channel, read_cursor: "12", mark_no: 0 });
        line.postMessage({ person_alias_guid: anna, read_cursor: 12, mark_no: 0 });
        line.postMessage({ person_alias_guid: anna, channel_id: channel, read_cursor: 12 });
        line.postMessage({ person_alias_guid: anna, channel_id: channel, read_cursor: 12, mark_no: -1 });
        line.postMessage(null);
        line.postMessage({ person_alias_guid: anna.toLowerCase(), channel_id: channel, read_cursor: 12, mark_no: 0 });

        expect(annas.heard).toEqual([`${channel}:12`]);
    });

    // A position is a message id, so a word naming none, which would pin the row read until the
    // sidebar is read again, is no read. Handed straight to the line, since the fake's copy would
    // turn NaN and Infinity to null where the browser's clone keeps them.
    test("a read whose position is not a message id is dropped", () => {
        let line: StatusChannel | null = null;
        const heard: number[] = [];
        createTabReads({
            channel: () => line = { onmessage: null, postMessage: () => undefined, close: () => undefined },
            tenantId: tenant,
            personAliasGuid: anna,
            onRead: (_, readCursor) => heard.push(readCursor)
        });

        for (const position of [Number.NaN, Number.POSITIVE_INFINITY, -1, 0, 12.5, Number.MAX_SAFE_INTEGER + 2, 12]) {
            (line as StatusChannel | null)?.onmessage?.({ data: { person_alias_guid: anna, channel_id: channel, read_cursor: position, mark_no: 0 } } as MessageEvent);
        }

        expect(heard).toEqual([12]);
    });

    // A line the browser has already closed, as a page being torn down can have, throws on a post;
    // a read told then is lost, and the tracker's turn goes on.
    test("a tell on a line the browser has closed fails nothing", () => {
        const closed: StatusChannel = {
            onmessage: null,
            postMessage: () => {
                throw new DOMException("closed", "InvalidStateError");
            },
            close: () => undefined
        };
        const reads = createTabReads({ channel: () => closed, tenantId: tenant, personAliasGuid: anna, onRead: () => undefined });

        expect(() => reads.tell(channel, 12, 0)).not.toThrow();
    });

    test("closed at sign-out, a tab neither hears nor tells", () => {
        const b = browser();
        const one = tab(b, anna);
        const two = tab(b, anna);

        two.reads.close();
        one.reads.tell(channel, 12, 0);
        two.reads.tell(channel, 13, 0);

        expect(two.heard).toEqual([]);
        expect(one.heard).toEqual([]);
        expect(b.closed()).toBe(1);
    });

    test("a browser without the line, or one that refuses it, tells and hears nothing, and fails nothing", () => {
        const heard: string[] = [];
        const without = createTabReads({ tenantId: tenant, personAliasGuid: anna, onRead: () => heard.push("read") });
        const refusing = createTabReads({ channel: () => {
            throw new Error("SecurityError");
        }, tenantId: tenant, personAliasGuid: anna, onRead: () => heard.push("read") });

        for (const reads of [without, refusing]) {
            reads.tell(channel, 12, 0);
            reads.close();
        }

        expect(heard).toEqual([]);
    });
});

describe("createKeepaliveSave", () => {
    test("posts to the mark-read call with keepalive, the person's token and the publishable key", async () => {
        const calls: { url: string, init: RequestInit }[] = [];
        const save = createKeepaliveSave({
            fetch: async (url, init) => {
                calls.push({ url, init });
                return fakeResponse(200, { read_cursor: 7, last_message_id: 9 });
            },
            projectUrl: "http://127.0.0.1:54321",
            publishableKey: "sb_publishable_test",
            currentToken: () => "platform-token",
            markNo: () => 2
        });

        const result = await save(channel, 7);

        expect(result).toEqual({ read_cursor: 7, last_message_id: 9 });
        expect(calls).toHaveLength(1);
        expect(calls[0].url).toBe("http://127.0.0.1:54321/rest/v1/rpc/chat_mark_read");
        expect(calls[0].init.method).toBe("POST");
        expect(calls[0].init.keepalive).toBe(true);
        const headers = calls[0].init.headers as Record<string, string>;
        expect(headers["Authorization"]).toBe("Bearer platform-token");
        expect(headers["apikey"]).toBe("sb_publishable_test");
        expect(headers["Content-Type"]).toBe("application/json");
        expect(JSON.parse(calls[0].init.body as string)).toEqual({ p_channel_id: channel, p_message_id: 7, p_mark_no: 2 });
    });

    // A save that moves the position clears a mark unread, and says so, so the row's own-last rule
    // reads again.
    test("hands back whether the room is still marked unread, by which mark and whose", async () => {
        const save = createKeepaliveSave({
            fetch: async () => fakeResponse(200, { read_cursor: 12, last_message_id: 12, is_marked_unread: false, mark_no: 2, is_kept_by_schedule: false }),
            projectUrl: "http://127.0.0.1:54321",
            publishableKey: "k",
            currentToken: () => "t",
            markNo: () => 2
        });

        expect(await save(channel, 12)).toEqual({ read_cursor: 12, last_message_id: 12, is_marked_unread: false, mark_no: 2, is_kept_by_schedule: false });
    });

    test("a refused save resolves null rather than throwing", async () => {
        const save = createKeepaliveSave({
            fetch: async () => fakeResponse(403, { message: "authz.not_readable" }),
            projectUrl: "http://127.0.0.1:54321",
            publishableKey: "k",
            currentToken: () => "t",
            markNo: () => 2
        });

        expect(await save(channel, 7)).toBeNull();
    });

    test("a save with no token sends nothing", async () => {
        let called = false;
        const save = createKeepaliveSave({
            fetch: async () => {
                called = true;
                return fakeResponse(200, {});
            },
            projectUrl: "http://127.0.0.1:54321",
            publishableKey: "k",
            currentToken: () => null,
            markNo: () => 2
        });

        expect(await save(channel, 7)).toBeNull();
        expect(called).toBe(false);
    });
});

// #region Mark all read

// One press reads every conversation the sidebar shows unread, each to the room's own newest
// message, by one call naming the rooms; the rows clear at once in one pass, the answer settles
// them in another and its toast says how many moved, and a refusal reads the sidebar again.
describe("mark all read", () => {
    const youth = "c0000011-0000-4000-8000-000000000000";
    const anna = "c0000012-0000-4000-8000-000000000000";
    const quiet = "c0000013-0000-4000-8000-000000000000";
    const out = "c0000014-0000-4000-8000-000000000000";
    const gone = "c0000015-0000-4000-8000-000000000000";
    const open = "c0000016-0000-4000-8000-000000000000";

    function sidebarRow(channelId: string, extra: Partial<SidebarRow> = {}): SidebarRow {
        return {
            channel_id: channelId, name: channelId, icon_url: null, channel_type: "shared", is_public: false,
            always_shown: false, is_member: true, is_favorite: false, notify_mode: "all", is_leader: false,
            can_mention_all: false, last_message_id: 10, last_message_at: "2026-12-09T10:00:00Z", last_message_type: "text",
            last_sender_nick_name: "Ada", last_sender_last_name: "Lovelace", last_sender_avatar_url: null,
            last_sender_listed: true, last_message_preview: "hi", last_message_is_own: false,
            last_message_posted_by_rock: false, read_cursor: 10, is_unread: false, mention_count: 0,
            all_mention_count: 0, can_mention: true, dm_people: null, dm_other_count: null, room_kind: "channel",
            title: channelId, preview_line: "", ...extra
        };
    }

    type Harness = {
        markAll: MarkAll;
        channels: ChannelStore;
        calls: Array<{ name: string, args: Record<string, unknown> }>;
        notices: ActionNotice[];
        saved: string[];
        /** Each list of saves handed to the store at once, as channel:cursor. */
        batches: string[][];
        /** Saves handed to the store one room at a time. */
        singles: () => number;
        reloads: () => number;
        released: () => number;
        answer: (result: CallResult) => void;
        view: RowView;
        offline: { value: boolean };
    };

    function harness(rows: SidebarRow[] = [
        sidebarRow(youth, { last_message_id: 30, read_cursor: 20, is_unread: true, mention_count: 2 }),
        sidebarRow(anna, { room_kind: "person", channel_type: "dm", last_message_id: 41, read_cursor: 40, is_unread: true }),
        sidebarRow(quiet),
        sidebarRow(out, { is_member: false, last_message_id: 55, read_cursor: null, is_unread: true }),
        sidebarRow(gone, { hidden: true, last_message_id: 66, read_cursor: 60, is_unread: true } as Partial<SidebarRow>)
    ]): Harness {
        const channels = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        channels.setSidebar(rows);
        const calls: Harness["calls"] = [];
        const notices: ActionNotice[] = [];
        const saved: string[] = [];
        const batches: string[][] = [];
        let singles = 0;
        let reloads = 0;
        let releases = 0;
        let settle: (result: CallResult) => void = () => undefined;
        const view: RowView = { activeChannelId: null, isActiveHidden: false, isActiveHeld: false };
        const offline = { value: false };
        // the store's own entries, counted as Mark all as read reaches them
        const applyMarkReads = channels.applyMarkReads;
        channels.applyMarkReads = (saves, sentAt): void => {
            batches.push(saves.map(save => `${save.channelId}:${save.result.read_cursor}`));
            applyMarkReads(saves, sentAt);
        };
        const applyMarkRead = channels.applyMarkRead;
        channels.applyMarkRead = (channelId, result, sentAt): void => {
            singles++;
            applyMarkRead(channelId, result, sentAt);
        };
        const markAll = createMarkAll({
            channels,
            view: () => view,
            isConnectionDown: () => offline.value,
            max: () => 2000,
            call: (name, args) => {
                calls.push({ name, args });
                return new Promise<CallResult>(resolve => settle = resolve);
            },
            saved: (saves, sentAt) => {
                saved.push(...saves.map(save => `${save.channelId}:${save.result.read_cursor}`));
                channels.applyMarkReads(saves, sentAt);
            },
            reload: () => reloads++,
            letGo: () => {
                releases++;
                return () => undefined;
            },
            notify: notice => notices.push(notice)
        });
        return {
            markAll, channels, calls, notices, saved, batches, singles: () => singles, reloads: () => reloads,
            released: () => releases, answer: result => settle(result), view, offline
        };
    }

    const answered = (...rows: Array<[string, number, number]>): CallResult => ({
        ok: true,
        data: { rows: rows.map(([channelId, cursor, last]) => ({ channel_id: channelId, read_cursor: cursor, last_message_id: last, is_marked_unread: false })) }
    });

    // A channel already bold tells this client nothing of the lines after its first unread, so the
    // newest id it holds may be behind the room's; the platform reads each room to its own newest.
    test("names the room of each row shown unread, never a message id, and nothing for a read, hidden or unjoined room", async () => {
        const h = harness();
        h.markAll.ask();
        const done = h.markAll.confirm();

        expect(h.calls).toEqual([{ name: "chat_mark_all_read", args: { p_channel_ids: [youth, anna] } }]);
        h.answer(answered([youth, 30, 30], [anna, 41, 41]));
        await done;
    });

    test("one room's own Mark as read is the same call for it alone, with no confirm and nothing said", async () => {
        const h = harness();
        const done = h.markAll.readOne(youth);

        expect(h.markAll.state.isAsking).toBe(false);
        expect(h.calls).toEqual([{ name: "chat_mark_all_read", args: { p_channel_ids: [youth] } }]);
        h.answer(answered([youth, 30, 30]));
        await done;

        expect(h.channels.rows.find(row => row.channel_id === youth)?.is_unread).toBe(false);
        expect(h.channels.rows.find(row => row.channel_id === anna)?.is_unread).toBe(true);
        expect(h.notices).toEqual([]);
    });

    test("one room's refusal reads the sidebar again and offers Try again for it alone", async () => {
        const h = harness();
        const done = h.markAll.readOne(youth);
        h.answer({ ok: false, error: { code: "rpc.transport", severity: "degraded" } });
        await done;

        expect(h.reloads()).toBe(1);
        expect(h.notices.map(notice => notice.text)).toEqual(["Couldn't mark it as read."]);
        h.notices[0].action?.onPress();
        expect(h.calls[1]).toEqual({ name: "chat_mark_all_read", args: { p_channel_ids: [youth] } });
    });

    // Hidden while it is open, a room keeps its row, and that row's menu offers Mark as read.
    test("one room asked for by name is read though it is hidden, and its Try again asks for it still", async () => {
        const h = harness();
        h.channels.setActive(gone);
        h.view.activeChannelId = gone;
        h.view.isActiveHeld = true;
        const done = h.markAll.readOne(gone);

        expect(h.calls).toEqual([{ name: "chat_mark_all_read", args: { p_channel_ids: [gone] } }]);
        expect(h.channels.rowOf(gone)?.is_unread).toBe(false);
        h.answer({ ok: false, error: { code: "rpc.transport", severity: "degraded" } });
        await done;

        // another conversation opened since, which takes the hidden one out of the list
        h.channels.setActive(quiet);
        h.notices[0].action?.onPress();
        expect(h.calls[1]).toEqual({ name: "chat_mark_all_read", args: { p_channel_ids: [gone] } });
    });

    test("one room already read, or asked while chat is offline, calls nothing", async () => {
        const h = harness();
        await h.markAll.readOne(quiet);
        h.offline.value = true;
        await h.markAll.readOne(youth);

        expect(h.calls).toEqual([]);
    });

    test("settles a room the platform read past the newest message this client held, plain at the room's newest", async () => {
        const h = harness();
        h.markAll.ask();
        const done = h.markAll.confirm();
        h.answer(answered([youth, 34, 34], [anna, 41, 41]));
        await done;

        expect(h.channels.rowOf(youth)).toMatchObject({ is_unread: false, read_cursor: 34, last_message_id: 34 });
    });

    test("clears the rows at once, settles them from the answer, and only then toasts the rooms it moved", async () => {
        const h = harness();
        h.markAll.ask();
        const done = h.markAll.confirm();

        expect(h.channels.rowOf(youth)?.is_unread).toBe(false);
        expect(h.channels.rowOf(youth)?.mention_count).toBe(0);
        expect(h.channels.rowOf(anna)?.is_unread).toBe(false);
        expect(h.notices).toEqual([]);

        // the direct message was read on another device meanwhile, so only the channel moved
        h.answer(answered([youth, 30, 30]));
        await done;

        expect(h.saved).toEqual([`${youth}:30`]);
        expect(h.notices).toEqual([{ code: "mark-all-read", text: "Marked 1 conversation as read", icon: "checks" }]);
    });

    // The list redraws once for the clear and once for the answer, never once a room: at a
    // thousand rooms a redraw a room blocks the page.
    test("hands the store every row it clears in one list, and every room the platform moved in another, never a room at a time", async () => {
        const h = harness();
        h.markAll.ask();
        const done = h.markAll.confirm();

        expect(h.batches).toEqual([[`${youth}:30`, `${anna}:41`]]);
        h.answer(answered([youth, 30, 30], [anna, 41, 41]));
        await done;

        expect(h.batches).toEqual([[`${youth}:30`, `${anna}:41`], [`${youth}:30`, `${anna}:41`]]);
        expect(h.singles()).toBe(0);
    });

    // What the rows showed before the clear may be older than a reload that landed while the call
    // was out, and the platform may have kept the mark though its answer was lost, so the sidebar is
    // read again: the platform's reading, not a snapshot put back.
    test("reads the sidebar again when the call is refused, and says so, putting nothing back", async () => {
        const h = harness();
        h.markAll.ask();
        const done = h.markAll.confirm();
        h.answer({ ok: false, status: 503, error: { code: "rpc.unavailable", message: "down" } as ChatError, retryAfterSeconds: null });
        await done;

        expect(h.reloads()).toBe(1);
        expect(h.channels.rowOf(youth)).toMatchObject({ is_unread: false, read_cursor: 30, mention_count: 0 });
        // The sentence no longer asks for another try: the toast's own Try again button offers it.
        // It carries its failure, so the toast holds it while the connection state explains it.
        expect(h.notices).toEqual([{
            code: "mark-all-failed",
            text: "Couldn't mark them as read.",
            icon: "alert",
            tone: "failure",
            action: { label: "Try again", onPress: expect.any(Function) },
            error: expect.objectContaining({ code: "rpc.unavailable" })
        }]);
    });

    // The reread that follows a failure may not have landed when Try again is pressed, and until it
    // does the rows still show cleared, so the try names the rooms the failed call named.
    test("marks the same rooms again from the failure's Try again, though the reread has not landed, and toasts what moved", async () => {
        const h = harness();
        h.markAll.ask();
        const failed = h.markAll.confirm();
        h.answer({ ok: false, status: 0, error: { code: "rpc.timeout", message: "slow" } as ChatError, retryAfterSeconds: null });
        await failed;

        h.notices[0].action?.onPress();
        expect(h.calls).toEqual([
            { name: "chat_mark_all_read", args: { p_channel_ids: [youth, anna] } },
            { name: "chat_mark_all_read", args: { p_channel_ids: [youth, anna] } }
        ]);
        h.answer(answered([youth, 30, 30], [anna, 41, 41]));
        await Promise.resolve();
        await Promise.resolve();

        expect(h.saved).toEqual([`${youth}:30`, `${anna}:41`]);
        expect(h.notices.map(notice => notice.text)).toEqual(["Couldn't mark them as read.", "Marked 2 conversations as read"]);
    });

    test("keeps a sidebar that landed while the call was out when the call is refused, never counting its mentions twice", async () => {
        const h = harness();
        h.markAll.ask();
        const done = h.markAll.confirm();
        // another tab's mark or a rejoin read the sidebar meanwhile: the platform's own counts
        h.channels.setSidebar([
            sidebarRow(youth, { last_message_id: 30, read_cursor: 20, is_unread: true, mention_count: 2 }),
            sidebarRow(anna, { room_kind: "person", channel_type: "dm", last_message_id: 41, read_cursor: 41, is_unread: false })
        ]);
        h.answer({ ok: false, status: 504, error: { code: "rpc.timeout", message: "slow" } as ChatError, retryAfterSeconds: null });
        await done;

        expect(h.channels.rowOf(youth)).toMatchObject({ is_unread: true, read_cursor: 20, mention_count: 2 });
        expect(h.channels.rowOf(anna)).toMatchObject({ is_unread: false, read_cursor: 41 });
    });

    test("keeps a message that arrived during the save unread", async () => {
        const h = harness();
        h.markAll.ask();
        const done = h.markAll.confirm();
        // eslint-disable-next-line @typescript-eslint/naming-convention
        h.channels.applyPersonalEvent("channel.unread", { channel_id: youth, message_id: 31 });
        h.answer(answered([youth, 30, 30], [anna, 41, 41]));
        await done;

        expect(h.channels.rowOf(youth)?.is_unread).toBe(true);
        expect(h.channels.rowOf(anna)?.is_unread).toBe(false);
    });

    test("ends a Mark unread's hold on the open room it reads, and leaves the room being read out", async () => {
        const h = harness([
            sidebarRow(open, { last_message_id: 70, read_cursor: 69, is_unread: true, is_marked_unread: true }),
            sidebarRow(youth, { last_message_id: 30, read_cursor: 20, is_unread: true })
        ]);
        h.view.activeChannelId = open;
        h.markAll.ask();
        void h.markAll.confirm();
        expect(h.calls[0].args.p_channel_ids).toEqual([youth]);
        expect(h.released()).toBe(0);

        const held = harness([
            sidebarRow(open, { last_message_id: 70, read_cursor: 69, is_unread: true, is_marked_unread: true }),
            sidebarRow(youth, { last_message_id: 30, read_cursor: 20, is_unread: true })
        ]);
        held.view.activeChannelId = open;
        held.view.isActiveHeld = true;
        held.markAll.ask();
        void held.markAll.confirm();
        expect(held.calls[0].args.p_channel_ids).toEqual([open, youth]);
        expect(held.released()).toBe(1);
    });

    // The hold keeps a room read as it opened from moving under the pointer; Mark all as read is the
    // person's own ask that every row go to its place, so the open room leaves Unread with the rest.
    test("under Unread on top, ends the hold of the room open among the unread, which leaves the section in the clear's one sort", async () => {
        const h = harness([
            sidebarRow(open, { last_message_id: 70, read_cursor: 69, is_unread: true, last_message_at: "2026-12-09T10:03:00Z" }),
            sidebarRow(quiet, { last_message_at: "2026-12-09T10:02:00Z" }),
            sidebarRow(youth, { last_message_id: 30, read_cursor: 20, is_unread: true, last_message_at: "2026-12-09T10:01:00Z" })
        ]);
        h.channels.setUnreadFirst(true);
        h.channels.setActive(open);
        h.channels.applyMarkRead(open, { read_cursor: 70, last_message_id: 70 });
        h.view.activeChannelId = open;
        expect(h.channels.heldUnreadId).toBe(open);
        expect(h.channels.listed.map(row => row.channel_id)).toEqual([open, youth, quiet]);

        let sorts = 0;
        const stop = watch(() => h.channels.rows, () => sorts++, { flush: "sync" });
        h.markAll.ask();
        const done = h.markAll.confirm();
        stop();

        expect(h.channels.heldUnreadId).toBeNull();
        expect(h.channels.listed.map(row => row.channel_id)).toEqual([open, quiet, youth]);
        expect(sorts).toBe(1);
        h.answer(answered([youth, 30, 30]));
        await done;
    });

    test("asks only when something shows unread; otherwise says everything is read, and waits while the connection state shows", () => {
        const h = harness();
        h.markAll.ask();
        expect(h.markAll.state.isAsking).toBe(true);
        h.markAll.cancel();
        expect(h.markAll.state.isAsking).toBe(false);

        const read = harness([sidebarRow(quiet)]);
        read.markAll.ask();
        expect(read.markAll.state.isAsking).toBe(false);
        expect(read.notices).toEqual([{ code: "mark-all-read", text: "Everything is read", icon: "checks" }]);

        h.offline.value = true;
        h.markAll.ask();
        expect(h.markAll.state.isAsking).toBe(false);
        // the whole chat's state says why, so the press waits with no notice of its own
        expect(h.notices).toEqual([]);
    });

    test("does nothing before the first sidebar has arrived", () => {
        const channels = createChannelStore({ reloadSidebar: () => undefined, retryFirstLoad: () => undefined });
        const notices: ActionNotice[] = [];
        const markAll = createMarkAll({
            channels, view: () => ({ activeChannelId: null, isActiveHidden: false, isActiveHeld: false }), isConnectionDown: () => false,
            max: () => 2000, call: async () => ({ ok: true, data: { rows: [] } }), saved: () => undefined, reload: () => undefined,
            letGo: () => () => undefined, notify: notice => notices.push(notice)
        });
        markAll.ask();

        expect(markAll.state.isAsking).toBe(false);
        expect(notices).toEqual([]);
    });

    test("is asked by Shift+Esc outside a text box, never inside one, and never by Escape alone", () => {
        const h = harness();
        const listeners: Array<(event: unknown) => void> = [];
        const targets: PageEventTargets = {
            document: { visibilityState: "visible", addEventListener: () => undefined, removeEventListener: () => undefined },
            window: { addEventListener: (_type, listener) => listeners.push(listener), removeEventListener: () => undefined }
        };
        const detach = h.markAll.attach(targets);
        const press = (key: string, shiftKey: boolean, target: unknown): boolean => {
            let isPrevented = false;
            listeners.forEach(listener => listener({ key, shiftKey, ctrlKey: false, altKey: false, metaKey: false, target, preventDefault: () => isPrevented = true }));
            return isPrevented;
        };
        const box = document.createElement("textarea");
        const editable = document.createElement("div");
        // jsdom keeps no contentEditable property, so the attribute a browser reflects it to is set
        editable.setAttribute("contenteditable", "true");

        press("Escape", false, document.body);
        expect(h.markAll.state.isAsking).toBe(false);
        press("Escape", true, box);
        press("Escape", true, editable);
        expect(h.markAll.state.isAsking).toBe(false);
        expect(press("Escape", true, document.body)).toBe(true);
        expect(h.markAll.state.isAsking).toBe(true);
        expect(typeof detach).toBe("function");
    });

    test.each<[number, number, string]>([
        [3, 1, "3 conversations have new messages, 1 with a mention of you. This clears them on every device."],
        [2, 0, "2 conversations have new messages. This clears them on every device."],
        [1, 1, "1 conversation has new messages, 1 with a mention of you. This clears it on every device."],
        [4, 2, "4 conversations have new messages, 2 with a mention of you. This clears them on every device."]
    ])("words %p rooms, %p mentioned", (count, mentioned, sentence) => {
        expect(markAllSentence(count, mentioned)).toBe(sentence);
    });
});

// #endregion Mark all read
