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
// The record of what happened to each row: a send keeps its first arrival, a view claims each
// arrival once, two writes in one turn wake a row once, what no open view can play is let go, and
// once stopped it records nothing. It keeps no time, so it schedules nothing.
import { mount } from "@vue/test-utils";
import { defineComponent, nextTick, watch } from "vue";
import { createMessageMotion, messageMotionKey, RowMotion, useRowMotion } from "../../../../src/Communication/Chat/ChatShell/messageMotion.partial";

const mine = { id: 2, client_key: "K1" };
const annas = { id: 3, client_key: null };

/** The conversation the stores record these in. */
const place = "c1";

describe("the record", () => {
    test("a live copy of a message sent here keeps the send's arrival, so it never rises as heard", () => {
        const motion = createMessageMotion();
        const scope = motion.scope();

        motion.sent("k1", place);
        motion.arrived(mine, place);

        expect(motion.of("k:k1")?.arrival?.how).toBe("sent");
        expect(scope.arrives("k:k1")).toBe("rise");
        expect(scope.arrives("k:k1")).toBeNull();
    });

    test("each view claims an arrival once, and a view opened after it claims none", () => {
        const motion = createMessageMotion();
        const feed = motion.scope();
        const drawer = motion.scope();

        motion.arrived(annas, place);
        const later = motion.scope();

        expect(feed.arrives("k:3")).toBe("rise");
        expect(feed.arrives("k:3")).toBeNull();
        expect(drawer.arrives("k:3")).toBe("rise");
        expect(later.arrives("k:3")).toBeNull();
        expect(feed.arrives("k:4")).toBeNull();
    });

    test("two changes to a row in one turn wake what reads it once", async () => {
        const motion = createMessageMotion();
        const woken = jest.fn();
        watch(() => motion.of("k:3")?.content, woken);

        motion.changed(annas, "message.edited");
        motion.changed(annas, "message.edited");
        await nextTick();

        expect(woken).toHaveBeenCalledTimes(1);
        expect(motion.of("k:3")?.content?.isEdit).toBe(true);
    });

    test("a link's preview arriving or going replaces no words, so its row plays no swap of them", () => {
        const motion = createMessageMotion();

        motion.changed(annas, "message.preview");

        expect(motion.of("k:3")?.content).toBeUndefined();
    });

    test("a send's mark is kept until its live copy is heard, then let go as a view goes like any other", () => {
        const motion = createMessageMotion();
        const feed = motion.scope();
        motion.sent("k1", place);
        motion.sent("k2", place);
        // the live copy of the first, its key in another case as the platform may write it back
        motion.arrived({ id: 2, client_key: "K1" }, place);

        feed.dispose();

        expect(motion.of("k:k1")).toBeUndefined();
        expect(motion.of("k:k2")?.arrival?.how).toBe("sent");
        motion.arrived({ id: 3, client_key: "k2" }, place);
        expect(motion.of("k:k2")?.arrival?.how).toBe("sent");
        motion.scope().dispose();
        expect(motion.of("k:k2")).toBeUndefined();
    });

    test("a view gone lets go of what no open view could play, and keeps what one could and every send not yet heard", () => {
        const motion = createMessageMotion();
        const old = motion.scope();
        motion.sent("k1", place);
        motion.arrived(annas, place);
        const open = motion.scope();
        motion.changed({ id: 4, client_key: null }, "message.deleted");

        old.dispose();

        expect(motion.of("k:k1")).toBeDefined();
        expect(motion.of("k:3")).toBeUndefined();
        expect(motion.of("k:4")).toBeDefined();
        open.dispose();
        expect(motion.of("k:4")).toBeUndefined();
        expect(motion.of("k:k1")).toBeDefined();
    });

    test("once stopped nothing is recorded, nothing rises, and nothing throws", () => {
        const motion = createMessageMotion();
        const scope = motion.scope();
        motion.arrived(annas, place);
        motion.stop();

        motion.sent("k9", place);
        motion.arrived({ id: 5, client_key: null }, place);
        motion.changed(annas, "message.edited");
        motion.reacted(annas, "heart", "pop");
        motion.threadStarted(annas);

        expect(motion.of("k:k9")).toBeUndefined();
        expect(motion.of("k:3")).toBeUndefined();
        expect(scope.arrives("k:3")).toBeNull();
        expect(motion.scope().arrives("k:5")).toBeNull();
        expect(() => scope.dispose()).not.toThrow();
    });

    // Typing: presence records where someone starts and stops being drawn and why. Her message that
    // ends the last typing in its place is told in the same pass as its arrival, which it turns into
    // the handoff: the view draws the bubble growing into it rather than the row rising.
    test("her message ending the last typing in its place is a handoff, claimed in place, adjacent to its arrival", () => {
        const motion = createMessageMotion();
        const feed = motion.scope();
        motion.typingStarted("c1");

        motion.arrived(annas, place);
        motion.typingEnded("c1", "sent", annas);

        const arrival = motion.of("k:3")?.arrival;
        const ended = motion.typingOf("c1")?.ended;
        expect(arrival?.how).toBe("handoff");
        expect(ended?.cause).toBe("sent");
        expect(ended?.seq).toBe((arrival?.seq ?? 0) + 1);
        expect(feed.arrives("k:3")).toBe("inPlace");
        expect(feed.arrives("k:3")).toBeNull();
    });

    test("a typing end for any other cause leaves her arrival a rise, and names its cause", () => {
        const motion = createMessageMotion();
        const feed = motion.scope();
        motion.typingStarted("c1");
        motion.arrived(annas, place);

        motion.typingEnded("c1", "stopped");

        expect(motion.of("k:3")?.arrival?.how).toBe("live");
        expect(motion.typingOf("c1")?.ended?.cause).toBe("stopped");
        expect(motion.typingOf("c1")?.started?.seq).toBeLessThan(motion.typingOf("c1")?.ended?.seq ?? 0);
        expect(feed.arrives("k:3")).toBe("rise");
    });

    // The views watch their place's version before the render, so they read where things stand on
    // screen before any of them move: it moves for what changes that place's tail, and for nothing else.
    test("a place's version moves for a send, an arrival and typing starting or ending there, never for a row's own change", async () => {
        const motion = createMessageMotion();
        const woken = jest.fn();
        watch(() => motion.versionOf(place), woken, { flush: "pre" });

        motion.changed(annas, "message.edited");
        motion.reacted(annas, "heart", "pop");
        motion.threadStarted(annas);
        await nextTick();
        expect(woken).not.toHaveBeenCalled();

        for (const write of [() => motion.sent("k1", place), () => motion.arrived(annas, place), () => motion.typingStarted(place), () => motion.typingEnded(place, "expired")]) {
            const before = motion.versionOf(place);
            write();
            expect(motion.versionOf(place)).toBeGreaterThan(before);
        }
        await nextTick();
        expect(woken).toHaveBeenCalledTimes(1);
    });

    test("an event in another place moves this place's version not at all, and a copy heard again in the same place moves nothing", async () => {
        const motion = createMessageMotion();
        const woken = jest.fn();
        watch(() => motion.versionOf(place), woken, { flush: "pre" });

        motion.arrived({ id: 9, client_key: null }, "c2");
        motion.typingStarted("c2");
        motion.typingEnded("c2", "expired");
        motion.sent("k7", "c2/4");
        await nextTick();
        expect(woken).not.toHaveBeenCalled();

        motion.arrived(annas, place);
        await nextTick();
        const after = motion.versionOf(place);
        motion.arrived(annas, place);
        expect(motion.versionOf(place)).toBe(after);
    });

    // A reply also sent to the conversation is drawn in both: each view wakes for its own copy.
    test("an also-sent reply heard in the thread and in the conversation moves both places once each", () => {
        const motion = createMessageMotion();
        const reply = { id: 12, client_key: null };

        motion.arrived(reply, "c1/4");
        motion.arrived(reply, place);
        const thread = motion.versionOf("c1/4");
        const conversation = motion.versionOf(place);
        expect(thread).toBeGreaterThan(0);
        expect(conversation).toBeGreaterThan(0);

        motion.arrived(reply, "c1/4");
        motion.arrived(reply, place);
        expect([motion.versionOf("c1/4"), motion.versionOf(place)]).toEqual([thread, conversation]);
    });

    test("a place no open view could play is let go quietly, and its next event still moves it", async () => {
        const motion = createMessageMotion();
        const old = motion.scope();
        motion.arrived(annas, place);
        const seen = motion.versionOf(place);
        const woken = jest.fn();
        watch(() => motion.versionOf(place), woken, { flush: "pre" });

        old.dispose();
        await nextTick();
        expect(woken).not.toHaveBeenCalled();

        motion.arrived({ id: 20, client_key: null }, place);
        await nextTick();
        expect(woken).toHaveBeenCalledTimes(1);
        expect(motion.versionOf(place)).not.toBe(seen);
    });

    test("a view gone lets go of typing no open view could play; once stopped typing records nothing", () => {
        const motion = createMessageMotion();
        const old = motion.scope();
        motion.typingStarted("c1");
        old.dispose();
        expect(motion.typingOf("c1")).toBeUndefined();

        motion.stop();
        motion.typingStarted("c2");
        motion.typingEnded("c2", "sent", annas);
        expect(motion.typingOf("c2")).toBeUndefined();
        expect(motion.of("k:3")).toBeUndefined();
    });

    test("schedules nothing: no timer is left after every kind of record", () => {
        jest.useFakeTimers();
        try {
            const motion = createMessageMotion();
            const scope = motion.scope();
            motion.sent("k1", place);
            motion.arrived(annas, place);
            motion.changed(annas, "message.visibility");
            motion.reacted(annas, "heart", "roll");
            motion.threadStarted(annas);
            motion.typingStarted("c1");
            motion.typingEnded("c1", "sent", annas);
            scope.arrives("k:3");
            scope.dispose();

            expect(jest.getTimerCount()).toBe(0);
        }
        finally {
            jest.useRealTimers();
        }
    });
});

// A row reads whether its message was heard arriving live, rather than sent here or loaded with
// a page, so a row can greet live news, as a mention's flash, once it is drawn.
describe("a row's live arrival", () => {
    function rowOf(motion: ReturnType<typeof createMessageMotion>, key: string): RowMotion {
        let row: RowMotion | null = null;
        mount(defineComponent({
            setup() {
                row = useRowMotion(() => key);
                return () => null;
            }
        }), { global: { provide: { [messageMotionKey as symbol]: motion } } });
        return row as unknown as RowMotion;
    }

    test("is told for a message heard live, and its handoff out of typing, never for one sent here or loaded", async () => {
        const motion = createMessageMotion();

        motion.arrived(annas, place);
        motion.sent("k1", place);
        motion.arrived(mine, place);

        expect(rowOf(motion, "k:3").isArrivedLive.value).toBe(true);
        expect(rowOf(motion, "k:k1").isArrivedLive.value).toBe(false);
        expect(rowOf(motion, "k:99").isArrivedLive.value).toBe(false);

        const later = rowOf(motion, "k:4");
        motion.arrived({ id: 4, client_key: null }, place);
        await nextTick();
        expect(later.isArrivedLive.value).toBe(true);
    });

    // A live arrival greets once per message per page life: the first row that reads it claims it,
    // so the same message redrawn by a scroll, a remount or a return to its room never replays it.
    test("is told to the first row that reads it, never to the same message's row drawn again", () => {
        const motion = createMessageMotion();
        motion.arrived(annas, place);
        motion.arrived({ id: 4, client_key: null }, place);
        motion.typingEnded(place, "sent", { id: 4, client_key: null });

        expect(rowOf(motion, "k:3").isArrivedLive.value).toBe(true);
        expect(rowOf(motion, "k:3").isArrivedLive.value).toBe(false);
        expect(rowOf(motion, "k:4").isArrivedLive.value).toBe(true);
        expect(rowOf(motion, "k:4").isArrivedLive.value).toBe(false);
    });

    test("a row that never reads it leaves it for the row that does", () => {
        const motion = createMessageMotion();
        motion.arrived(annas, place);

        rowOf(motion, "k:3");

        const read = rowOf(motion, "k:3");
        expect(read.isArrivedLive.value).toBe(true);
        expect(read.isArrivedLive.value).toBe(true);
    });
});
