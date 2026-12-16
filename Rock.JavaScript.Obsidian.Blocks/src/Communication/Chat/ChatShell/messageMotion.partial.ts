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
// What happened to each message's row, for its motion. A row moves only for something that
// happened while it was on screen: a message sent here or heard arriving live, an edit, a delete or
// a hide, the reader's own reaction, a thread's first reply. The stores record each as they apply
// it; a page, a re-read, a catch-up or a remount only says what is and records nothing, so nothing
// can play for it. Each event carries a number from one counter, and a row or a view takes the
// counter as it mounts: it plays only what is above that. No clock and no timer: a switch, a remount
// or a reload takes a new number, so everything before it is history. Typing is recorded the same
// way, by place: where someone starts being drawn typing, and where the last typist stops and why.
import { computed, inject, InjectionKey, onBeforeUnmount, provide, reactive, Ref, ref, toRaw, watch } from "vue";
import { rowKey, sendKey } from "./heldMessage.partial";
import { isMotionReduced } from "./ui/viewport.partial";
import { TimelineMessage } from "./types.partial";
import type { MessageChangeEvent } from "./heldMessage.partial";

/**
 * How a row came to be drawn new: risen in as it was sent here or heard live, or in place, grown out
 * of its sender's typing bubble.
 */
export type ArrivalMotion = "rise" | "inPlace";

/** Why the last typist in a place stopped being drawn; only some of these are motion. */
export type TypingEnd = "sent" | "stopped" | "expired" | "overtaken" | "blocked" | "cleared";

/** Typing in one place: where its bubble last came and last went, and why it went. */
export type PlaceTyping = {
    started?: { seq: number };
    ended?: { seq: number, cause: TypingEnd };
};

/** The reader's own reaction landing: a new chip pops in, joining others rolls the count. */
export type ReactionMotion = { seq: number, code: string, motion: "pop" | "roll" };

/** What happened to one message's row, the newest of each kind, as the stores applied it. */
export type RowEvents = {
    /**
     * The message arrived: sent here, or heard live. Only the first is kept, except that her message
     * ending the last typing in its place turns its live arrival into the handoff.
     */
    arrival?: { seq: number, how: "sent" | "live" | "handoff" };

    /** Its words were replaced: an edit, a delete or a moderator's hide or show. */
    content?: { seq: number, isEdit: boolean };

    reaction?: ReactionMotion;
    helped?: { seq: number };

    /** Its thread got its first reply. */
    thread?: { seq: number };
};

/** A view's arrivals: what this feed or drawer has drawn new since it mounted. */
export type MotionScope = {
    /** Whether a row drawn under this key rises, answered once per key: the first ask claims it. */
    arrives: (key: string) => ArrivalMotion | null;

    /** The view is gone: what no view still open could play is let go. */
    dispose: () => void;
};

/** The shell's one record of what happened to each row. */
export type MessageMotion = {
    /** The person sent a message in a place, under its send's key. */
    sent: (localId: string, place: string) => void;

    /**
     * A message was heard arriving live, in the place of the view that draws it: the conversation,
     * or the thread. One already sent here or heard keeps its first arrival; a copy heard again in
     * another place, an also-sent reply, wakes that place's views once.
     */
    arrived: (message: Pick<TimelineMessage, "id" | "client_key">, place: string) => void;

    /**
     * A live edit, delete or change of visibility, by its event's name, was applied to a held copy.
     * A link's preview is told too and replaces no words, so its row swaps none: the card's own
     * entrance, and the tail's for the newest row, are its motion.
     */
    changed: (message: Pick<TimelineMessage, "id" | "client_key">, event: MessageChangeEvent) => void;

    /** The reader's own reaction landed on a held copy. */
    reacted: (message: Pick<TimelineMessage, "id" | "client_key">, code: string, motion: ReactionMotion["motion"]) => void;

    /** A person marked this answer while it was on screen. */
    helped: (reply: TimelineMessage) => void;

    /** A held root's thread got its first reply. */
    threadStarted: (root: Pick<TimelineMessage, "id" | "client_key">) => void;

    /** Someone is drawn typing in a place where no one was. */
    typingStarted: (place: string) => void;

    /**
     * The last typist drawn in a place stopped being drawn. Her own message ending it is named, and
     * its arrival, recorded just before in the same pass, becomes the handoff.
     */
    typingEnded: (place: string, cause: TypingEnd, message?: Pick<TimelineMessage, "id" | "client_key">) => void;

    /** The counter now, read once as something mounts; not reactive. */
    now: () => number;

    /** What happened to a row, reactive per key. */
    of: (key: string) => RowEvents | undefined;

    /** Typing in a place, reactive per place. */
    typingOf: (place: string) => PlaceTyping | undefined;

    /**
     * A place's version, which moves with every event that changes the tail of the views drawing
     * that place: a send, an arrival, typing starting or ending there. Reactive per place, so a
     * view watching its own before the render reads where its tail stands on screen before
     * anything moves, and an event in another place wakes nothing; a row's own changes never move it.
     */
    versionOf: (place: string) => number;

    /** A new view's arrivals, from now. */
    scope: () => MotionScope;

    /** Ends the record for good: nothing more is recorded and nothing new rises. */
    stop: () => void;
};

/** What the rows and views read of the record. Only the stores record, so a component never holds a writer. */
export type MotionReader = Pick<MessageMotion, "now" | "of" | "typingOf" | "versionOf" | "scope">;

/** How the shell hands the record to the rows and views it draws, to read only. */
export const messageMotionKey: InjectionKey<MotionReader> = Symbol("chat-message-motion");

/**
 * Creates the record.
 *
 * @returns The record.
 */
export function createMessageMotion(): MessageMotion {
    // Vue tracks a reactive Map's get per key, so a write wakes only the rows that read that key.
    const rows = reactive(new Map<string, RowEvents>());
    const places = reactive(new Map<string, PlaceTyping>());
    // Each place's version is a stamp of its own count, never reused, so one let go and moved again
    // never reads as a value a view saw before; beside it, plain, the record's number when it moved.
    const versions = reactive(new Map<string, number>());
    const movedAt = new Map<string, number>();
    let stamp = 0;
    // The places each row's arrival was heard in, so a copy heard again in the same place wakes nothing. Plain, since no view reads it.
    const heardIn = new Map<string, Set<string>>();
    const liveScopes = new Set<{ since: number }>();
    // Sends whose live copy has not been heard yet, by row key: until it is, the mark is what keeps
    // that copy from rising as heard, however late it comes. Plain, since no view reads it.
    const unheardSends = new Set<string>();
    let seq = 0;
    let isStopped = false;

    /** Writes one kind of event on a row, in a new entry so every reader of the key sees it. */
    function record(key: string, events: (held: RowEvents | undefined) => RowEvents | null): void {
        if (isStopped) {
            return;
        }
        const next = events(toRaw(rows).get(key));
        if (next) {
            rows.set(key, next);
        }
    }

    /** Moves a place's version, which wakes the views drawing it. */
    function bump(place: string): void {
        if (!isStopped) {
            versions.set(place, ++stamp);
            movedAt.set(place, seq);
        }
    }

    /** Writes typing in a place, in a new entry so every reader of the place sees it, and moves its version. */
    function recordTyping(place: string, typing: (held: PlaceTyping | undefined) => PlaceTyping): void {
        if (isStopped) {
            return;
        }
        places.set(place, typing(toRaw(places).get(place)));
        bump(place);
    }

    /**
     * Lets go of every row no view still open could play: everything at or below the oldest open
     * view's number, as a view goes. A send's mark stays until its live copy is heard, since it is
     * what keeps that copy from rising as heard however late it comes. While one room stays open
     * nothing newer than its feed is let go: about one small entry for each message heard live in
     * it, the same count of messages its timeline holds, and let go at the next switch (an estimate:
     * 10,000 messages heard in a day at about 150 bytes each is 1.5 MB).
     */
    function prune(): void {
        const floor = Math.min(seq, ...[...liveScopes].map(scope => scope.since));
        const held = toRaw(rows);
        for (const [key, events] of held) {
            const newest = Math.max(events.arrival?.seq ?? 0, events.content?.seq ?? 0, events.reaction?.seq ?? 0, events.thread?.seq ?? 0, events.helped?.seq ?? 0);
            if (newest <= floor && !unheardSends.has(key)) {
                rows.delete(key);
                heardIn.delete(key);
            }
        }
        for (const [place, typing] of toRaw(places)) {
            if (Math.max(typing.started?.seq ?? 0, typing.ended?.seq ?? 0) <= floor) {
                places.delete(place);
            }
        }
        // Let go of quietly: a view still watching a place keeps the value it read, and the next
        // event there is a newer number than any it saw.
        for (const [place, at] of movedAt) {
            if (at <= floor) {
                toRaw(versions).delete(place);
                movedAt.delete(place);
            }
        }
    }

    return {
        sent: (localId, place) => {
            const key = `k:${sendKey(localId)}`;
            record(key, held => {
                if (held?.arrival) {
                    return null;
                }
                unheardSends.add(key);
                return { ...held, arrival: { seq: ++seq, how: "sent" } };
            });
            heardIn.set(key, new Set([place]));
            bump(place);
        },

        arrived: (message, place) => {
            const key = rowKey(message);
            record(key, held => {
                if (held?.arrival) {
                    unheardSends.delete(key);
                    return null;
                }
                return { ...held, arrival: { seq: ++seq, how: "live" } };
            });
            const heard = heardIn.get(key) ?? new Set<string>();
            if (!heard.has(place) && !isStopped) {
                heard.add(place);
                heardIn.set(key, heard);
                bump(place);
            }
        },

        changed: (message, event) => {
            if (event !== "message.preview") {
                record(rowKey(message), held => ({ ...held, content: { seq: ++seq, isEdit: event === "message.edited" } }));
            }
        },

        reacted: (message, code, motion) => record(rowKey(message), held => ({ ...held, reaction: { seq: ++seq, code, motion } })),

        helped: reply => record(rowKey(reply), held => ({ ...held, helped: { seq: ++seq } })),

        threadStarted: root => record(rowKey(root), held => ({ ...held, thread: { seq: ++seq } })),

        typingStarted: place => recordTyping(place, held => ({ ...held, started: { seq: ++seq } })),

        typingEnded: (place, cause, message) => {
            // Her arrival was recorded just before, in the same live pass, so the view reads the two
            // side by side: the arrival's number one below the end's.
            if (cause === "sent" && message) {
                record(rowKey(message), held => held?.arrival?.how === "live" ? { ...held, arrival: { ...held.arrival, how: "handoff" } } : null);
            }
            recordTyping(place, held => ({ ...held, ended: { seq: ++seq, cause } }));
        },

        now: () => seq,

        of: key => rows.get(key),

        typingOf: place => places.get(place),

        versionOf: place => versions.get(place) ?? 0,

        scope: (): MotionScope => {
            const scope = { since: seq };
            const claimed = new Set<string>();
            if (!isStopped) {
                liveScopes.add(scope);
            }

            return {
                arrives: key => {
                    // read raw: a view asks as it draws, and an event on a row must not redraw the view
                    const arrival = toRaw(rows).get(key)?.arrival;
                    if (isStopped || claimed.has(key) || !arrival || arrival.seq <= scope.since) {
                        return null;
                    }
                    claimed.add(key);
                    return arrival.how === "handoff" ? "inPlace" : "rise";
                },

                dispose: () => {
                    if (liveScopes.delete(scope)) {
                        prune();
                    }
                }
            };
        },

        stop: () => {
            isStopped = true;
            liveScopes.clear();
            unheardSends.clear();
            heardIn.clear();
            rows.clear();
            places.clear();
            versions.clear();
            movedAt.clear();
        }
    };
}

/** A row's own motion: what the look draws, each set by an event on the row since it mounted. */
export type RowMotion = {
    /** An edit, a delete or a hide just replaced the text, so it crossfades once. */
    isCrossfading: Ref<boolean>;

    /** An edit landed while the row was on screen, so its "Edited" slides in once. */
    isEditedNow: Ref<boolean>;

    /** The message's thread started while the row was on screen, so its pill arrives. */
    isThreadStartedHere: Ref<boolean>;

    /** The reader's own reaction that landed while the row was on screen, which its chip plays. */
    reaction: Readonly<Ref<ReactionMotion | null>>;

    /**
     * The message was heard arriving live, or grew out of its sender's typing, rather than sent
     * here or loaded with a page; the first row drawn for it greets such news, once per page life.
     */
    isArrivedLive: Readonly<Ref<boolean>>;
};

/**
 * The messages whose live arrival a drawn row has greeted, by row key, per provided reader. Kept
 * beside the reader rather than in a record: a record ends with its shell, while the page provides
 * one reader for its life, so a message greets once per page life, across a shell built again too.
 */
const greetedBy = new WeakMap<MotionReader, Set<string>>();

/**
 * A row's motion from the shell's record, from the moment it mounts: only an event recorded after
 * that plays. A row drawn where no record is provided plays nothing.
 *
 * @param key The row's key: its send's key, or its message's id.
 *
 * @returns What the row's look draws of its own motion.
 */
export function useRowMotion(key: () => string | null): RowMotion {
    const motion = inject(messageMotionKey, null);
    const isCrossfading = ref(false);
    const isEditedNow = ref(false);
    const isThreadStartedHere = ref(false);
    const reaction = ref<ReactionMotion | null>(null);
    if (!motion) {
        return { isCrossfading, isEditedNow, isThreadStartedHere, reaction, isArrivedLive: computed(() => false) };
    }

    const since = motion.now();
    const events = (): RowEvents | undefined => {
        const rowAt = key();
        return rowAt ? motion.of(rowAt) : undefined;
    };

    // Before the render, so a thread's pill drawn by the same change already knows it is new.
    watch(() => events()?.content, content => {
        if (content && content.seq > since) {
            isCrossfading.value = true;
            isEditedNow.value = content.isEdit;
        }
    });
    watch(() => events()?.thread?.seq, threadAt => {
        if (threadAt !== undefined && threadAt > since) {
            isThreadStartedHere.value = true;
        }
    });
    watch(() => events()?.reaction, latest => {
        if (latest && latest.seq > since) {
            reaction.value = latest;
        }
    });

    // Claimed on this row's first read of a live arrival and kept, so the row reads the same
    // answer each time and another row drawn for the same message later reads no.
    let greeted = greetedBy.get(motion);
    if (!greeted) {
        greeted = new Set<string>();
        greetedBy.set(motion, greeted);
    }
    const claimed = greeted;
    let greets: boolean | null = null;
    const isArrivedLive = computed((): boolean => {
        const rowAt = key();
        const how = events()?.arrival?.how;
        if (!rowAt || (how !== "live" && how !== "handoff")) {
            return false;
        }
        if (greets === null) {
            greets = !claimed.has(rowAt);
            claimed.add(rowAt);
        }
        return greets;
    });

    return { isCrossfading, isEditedNow, isThreadStartedHere, reaction, isArrivedLive };
}

/** A view's arrivals as its tail claims them, each once, as a row is first drawn after a change. */
export type ViewArrivals = {
    /**
     * How a row arrives: the first time its key is drawn after its message was sent here or heard
     * live it rises, or grows in place out of its sender's typing bubble; asked again, it is
     * already drawn and arrives no more. The person's message from another tab is news here and
     * rises like anyone's; one sent here rose as its pending row and never rises again. A folded
     * line of messages by people the reader blocked claims every message it draws, not only the
     * one it is keyed by, so the messages an unblock draws again one by one were already drawn here
     * and none arrives as if heard now.
     */
    arrives: (key: string) => ArrivalMotion | null;
};

// Every feed and drawer starts at the current event, so returning to a room
// cannot greet a point heard while the view was away. Copies share one claim.
const viewStart: InjectionKey<number> = Symbol("chat-view-start");
const rolledPoints = new WeakMap<object, Set<string>>();
const rolledHelp = new WeakSet<object>();

/** The channel and drawer may both draw the reply. Only one plays the mark. */
export function claimHelp(message: TimelineMessage): boolean {
    const event = inject(messageMotionKey, null)?.of(rowKey(message))?.helped;
    if (!event || event.seq <= inject(viewStart, Infinity) || rolledHelp.has(event)) {
        return false;
    }
    rolledHelp.add(event);
    return !document.hidden && !isMotionReduced();
}

/** Called only as a positive point mounts, never while drawing ordinary words. */
export function claimPoint(message: TimelineMessage, recipient: string, isOwn: boolean): boolean {
    const motion = inject(messageMotionKey, null);
    const since = inject(viewStart, Infinity);
    const events = motion?.of(rowKey(message));
    const arrival = events?.arrival;
    if (!arrival || arrival.seq <= since || events?.content || message.edited_at || (isOwn && arrival.how !== "sent")) {
        return false;
    }

    const rolled = rolledPoints.get(arrival) ?? new Set<string>();
    if (rolled.has(recipient)) {
        return false;
    }
    rolled.add(recipient);
    rolledPoints.set(arrival, rolled);
    return !document.hidden && !isMotionReduced();
}

/**
 * A view's arrivals, from the moment it mounts until it goes: the feed's and the thread drawer's.
 * A view drawn where no record is provided draws nothing new.
 *
 * @param runs The folded lines the view draws, by their key, with the messages each stands for.
 *
 * @returns What the view's tail asks of each row's arrival.
 */
export function useViewArrivals(runs: () => ReadonlyMap<string, readonly Pick<TimelineMessage, "id" | "client_key">[]>): ViewArrivals {
    const motion = inject(messageMotionKey, null);
    const scope = motion?.scope() ?? null;
    provide(viewStart, motion?.now() ?? Infinity);
    onBeforeUnmount(() => scope?.dispose());
    const one = (key: string): ArrivalMotion | null => scope?.arrives(key) ?? null;

    return {
        arrives: key => {
            const run = runs().get(key);
            // every key asked, never cut short at the first that arrives, so each is claimed
            return run ? run.map(message => one(rowKey(message))).includes("rise") ? "rise" : null : one(key);
        }
    };
}
