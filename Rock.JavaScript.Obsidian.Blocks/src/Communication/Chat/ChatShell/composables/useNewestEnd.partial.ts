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
// Where the reader of a view is, and every way the view moves them: the conversation's feed or the
// thread's drawer. The reader is following the newest message, held on one row a landing put in
// place, or free at their own place. Only their own scroll changes that, never the view measuring
// again whenever it happens to change, so a composer growing under the scroller, a photo decoding
// or a page replacing the held one keeps a reader where they were. Every scroll the view makes is
// made here, which is what lets a scroll this owner did not make be known as the person's. The
// view's tail asks it whether the reader follows, so an arrival plays the same way in both views.

import { onBeforeUnmount, onMounted, readonly, Ref, ref, watch } from "vue";
import { isMotionReduced } from "../ui/viewport.partial";
import { nearBottomPx, endSlackPx } from "../feedLayout.partial";

/**
 * Where the newest end of a scroller is, read from layout so no motion in flight moves it: a
 * transform on the content grows the scroller's whole height while it plays, so a follow to that
 * height scrolls into the motion and the browser pulls it back frame by frame. The scroller is
 * its content's offset parent, so the content's offset is from the scroller's own top. The foot
 * room is the padding of the box the content stands in: a feed's clip, which holds the feed's
 * padding, or the scroller itself.
 *
 * @param scroller The view's scroller.
 * @param content The box that holds what it draws.
 *
 * @returns The scroll top at the newest end.
 */
export function endOf(scroller: HTMLElement, content: HTMLElement): number {
    const padding = parseFloat(getComputedStyle(content.parentElement ?? scroller).paddingBottom);
    return Math.max(0, content.offsetTop + content.offsetHeight + (Number.isNaN(padding) ? 0 : padding) - scroller.clientHeight);
}

/**
 * Where an element stands in a scroller's content: the scroll top that would put it at the
 * scroller's top edge. Read up the boxes it is laid out in, which no transform moves, so the
 * feed's entrance rising, a reply rising in or the tail gliding the stack never shifts it.
 *
 * @param scroller The view's scroller.
 * @param element An element drawn inside it.
 *
 * @returns Its top, from the top of the scroller's content.
 */
export function topIn(scroller: HTMLElement, element: HTMLElement): number {
    let top = -scroller.offsetTop;
    for (let box: HTMLElement | null = element; box && box !== scroller.offsetParent; box = box.offsetParent as HTMLElement | null) {
        top += box.offsetTop;
    }

    return top;
}

/** Where a view's reader is, and the ways the view moves them. */
export type NewestEnd = {
    /** Whether the reader is at the newest message. */
    isAtNewest: Readonly<Ref<boolean>>;

    /** Reads the reader's place from where the scroller is scrolled to, on a scroll and before a change lands. */
    read: () => void;

    /** The scroll top at the newest end, read from layout so a glide in flight does not move it. */
    endOf: () => number;

    /** Scrolls to the newest message, where the reader is then; a row held is let go. */
    toNewest: () => void;

    /**
     * Keeps a reader who is at the newest message there, and leaves any other where they are. Where
     * they are is asked as this moves them, never before a change is drawn: a landing or their own
     * scroll may have taken them elsewhere since.
     */
    follow: () => void;

    /**
     * Puts a row with its top the given distance under the scroller's top, with one write, and
     * keeps it there as rows above or below it settle, until the person scrolls or the view takes
     * the reader to the newest message. The row is named by its message's attribute, so a row the
     * view draws again, as a run of messages regrouping when the New divider goes, is still the
     * one held. A place within the newest message's reach is the newest message, which the reader
     * then follows.
     */
    hold: (row: string, offset: number) => void;

    /**
     * Reads, before a change is drawn, the first row on screen among those carrying the attribute
     * given, and where it stands, and gives back what holds it there once the change is drawn:
     * rows going in above it then leave it where it was. Nothing while a row is already held,
     * which stays the one held.
     */
    keepTop: (attribute: string) => (() => void) | null;

    /**
     * Reads, before rows leave the view, what keeps the reader's place once they have gone: at the
     * newest message they stay there, a row held elsewhere stays held, and anyone else keeps the
     * first row on screen that stays, among those carrying the attribute given. One write, which
     * holds nothing after it and never takes a reader further up to the newest message. `from` is
     * where that row stands: what goes above it closes at once, with the write, since a room
     * closing slowly there would move what they read. Null where the reader is kept through any move.
     */
    keepWithout: (attribute: string, isLeaving: (row: HTMLElement) => boolean) => { from: number | null, keep: () => void };

    /**
     * Keeps the reader's place through a change that draws every row at another height, as the
     * text size does: at the newest message they stay there, and anywhere else the first row on
     * screen among those carrying the attribute given stays where it stood.
     */
    keepThrough: (change: () => unknown, attribute: string) => void;

    /**
     * Jump to latest: takes the reader to the newest message, smoothly unless the person asked for
     * less motion. From more than two screens away they are put one screen short of it at once and
     * glide the rest, since a glide across many screens is a long blur that shows nothing. They are
     * at the newest message from the start, so what settles on the way keeps them going there.
     */
    glideToNewest: () => void;
};

/** What the person does to the scroller that is theirs before any scroll of theirs is reported. */
const takeOvers = ["wheel", "touchstart", "pointerdown", "keydown"] as const;

/**
 * A view's reader at its newest end, from the moment it mounts: the scroller, the content and the
 * box the content stands in are watched for a change of size, which keeps a reader at the newest
 * message there and a held row in its place.
 *
 * @param scroller The view's scroller.
 * @param content The box that holds what it draws.
 * @param onResized What else the view places once a size changed, after the reader is kept.
 * @param isEndNewest Whether the end drawn is the newest message; a window far back, whose end is not, keeps its reader where they are as its rows settle.
 *
 * @returns The reader's place and the ways to move them.
 */
export function useNewestEnd(scroller: () => HTMLElement | null, content: Ref<HTMLElement | null>, onResized?: () => void, isEndNewest: () => boolean = () => true): NewestEnd {
    const isAtNewest = ref(true);
    // where the last read or write left the scroller, so a read can tell a move down from a move up
    let readerTop = 0;
    // The row a landing put in place and how far under the scroller's top it stands. While it is
    // held, a scroll reported where this owner last put the scroller is that write coming back and
    // decides nothing; a scroll anywhere else is the person's and lets it go.
    let held: { row: string, offset: number } | null = null;
    // The scroller whose scroll anchoring is off while a row is held. The browser keeps the first
    // row it sees still as rows above settle and reports that as a scroll no one asked for, which
    // would read as the person's; the hold keeps its own row instead.
    let anchorless: HTMLElement | null = null;
    let sizeObserver: ResizeObserver | null = null;
    let listened: HTMLElement | null = null;

    function endOfScroller(element: HTMLElement): number {
        return content.value ? endOf(element, content.value) : element.scrollHeight - element.clientHeight;
    }

    function letGo(): void {
        held = null;
        if (anchorless) {
            anchorless.style.overflowAnchor = "";
            anchorless = null;
        }
    }

    // A wheel, a finger, a press on the scrollbar or a key is the person taking the scroller, so
    // the hold ends before their first scroll is reported, and a row settling in that frame is
    // never put back against them.
    function onTakeOver(event: Event): void {
        if (held) {
            letGo();
        }
        else if (event.type === "wheel" && (event as WheelEvent).deltaY < 0) {
            endGlide();
        }
    }

    /**
     * Ends a glide to the newest message where it stands, for a person who turns the wheel back up
     * while it plays: the browser drops a wheel turned during a scroll a script began, where it
     * lets a finger or a key take over. A write is what ends it. From then on they are at the
     * newest message only if they stand within its reach; with no glide in flight nothing changes.
     */
    function endGlide(): void {
        const element = scroller();
        if (!element || !isAtNewest.value || !isEndNewest()) {
            return;
        }

        const top = element.scrollTop;
        const fromEnd = endOfScroller(element) - top;
        if (fromEnd >= 1) {
            element.scrollTop = top;
            readerTop = top;
            isAtNewest.value = fromEnd < nearBottomPx;
        }
    }

    /**
     * Puts the held row back in its place: a no-op when nothing above it moved. A row taken away
     * (deleted, hidden, blocked) ends the hold with no write. A place within the newest message's
     * reach is the newest message, so the reader follows from there.
     */
    function place(element: HTMLElement): void {
        if (!held) {
            return;
        }

        const row = element.querySelector<HTMLElement>(held.row);
        if (!row) {
            letGo();
            return;
        }

        const end = endOfScroller(element);
        const top = Math.min(Math.max(0, topIn(element, row) - held.offset), end);
        // A pixel is the browser's rounding, not a move.
        if (Math.abs(element.scrollTop - top) >= 1) {
            element.scrollTop = top;
        }

        // what the scroller reports after the write, its clamps and fractions included
        readerTop = element.scrollTop;
        if (end - readerTop < nearBottomPx) {
            letGo();
            isAtNewest.value = true;
        }
        else {
            isAtNewest.value = false;
        }
    }

    function hold(row: string, offset: number): void {
        const element = scroller();
        if (!element) {
            return;
        }

        held = { row, offset };
        anchorless = element;
        element.style.overflowAnchor = "none";
        place(element);
    }

    function keepTop(attribute: string): (() => void) | null {
        const element = scroller();
        if (!element || held) {
            return null;
        }
        const top = element.scrollTop;
        for (const row of element.querySelectorAll<HTMLElement>(`[${attribute}]`)) {
            const at = topIn(element, row);
            if (at + row.offsetHeight > top) {
                const name = `[${attribute}='${row.getAttribute(attribute)}']`;
                return () => hold(name, at - top);
            }
        }
        return null;
    }

    function keepWithout(attribute: string, isLeaving: (row: HTMLElement) => boolean): { from: number | null, keep: () => void } {
        const element = scroller();
        const heldRow = held && element?.querySelector<HTMLElement>(held.row);
        if (!element || (isAtNewest.value && isEndNewest()) || (heldRow && !isLeaving(heldRow))) {
            return { from: null, keep: () => element && held ? place(element) : follow() };
        }

        const top = element.scrollTop;
        for (const row of element.querySelectorAll<HTMLElement>(`[${attribute}]`)) {
            const at = topIn(element, row);
            if (at + row.offsetHeight > top && !isLeaving(row)) {
                const name = `[${attribute}='${row.getAttribute(attribute)}']`;
                const keep = (): void => {
                    const kept = element.querySelector<HTMLElement>(name);
                    const moved = kept ? topIn(element, kept) - at : 0;
                    // A pixel is the browser's rounding, not a move.
                    if (Math.abs(moved) >= 1) {
                        letGo();
                        element.scrollTop = top + moved;
                    }
                    readerTop = element.scrollTop;
                };
                return { from: at, keep };
            }
        }
        return { from: null, keep: () => undefined };
    }

    function keepThrough(change: () => unknown, attribute: string): void {
        let keep: (() => void) | null = null;
        // read the moment it changes, before any row is drawn again, and held once they all are;
        // a reader at the newest message is kept there as every change of size keeps them
        watch(change, () => {
            keep = isAtNewest.value && isEndNewest() ? null : keepTop(attribute);
        }, { flush: "sync" });
        watch(change, () => keep?.(), { flush: "post" });
    }

    function toNewest(): void {
        const element = scroller();
        if (element) {
            letGo();
            element.scrollTop = endOfScroller(element);
            isAtNewest.value = true;
            readerTop = element.scrollTop;
        }
    }

    function follow(): void {
        if (isAtNewest.value && isEndNewest()) {
            toNewest();
        }
    }

    onMounted(() => {
        const element = scroller();
        if (!element) {
            return;
        }

        listened = element;
        for (const type of takeOvers) {
            element.addEventListener(type, onTakeOver, { passive: true });
        }

        if (typeof ResizeObserver === "undefined") {
            return;
        }

        // The browser keeps a scroll's top as a box changes size, which would leave the newest
        // rows under the composer, or above the foot of a row that grew, and a held row moved by
        // whatever settled above it.
        sizeObserver = new ResizeObserver(() => {
            if (held) {
                place(element);
            }
            else {
                follow();
            }
            onResized?.();
        });
        sizeObserver.observe(element);
        if (content.value) {
            sizeObserver.observe(content.value);
            // The box the content stands in holds the view's padding: a feed's clip, whose top room
            // goes with the unread strip's while neither the content nor the scroller changes size.
            const frame = content.value.parentElement;
            if (frame && frame !== element) {
                sizeObserver.observe(frame, { box: "border-box" });
            }
        }
    });

    onBeforeUnmount(() => {
        sizeObserver?.disconnect();
        sizeObserver = null;
        for (const type of takeOvers) {
            listened?.removeEventListener(type, onTakeOver);
        }
        listened = null;
        letGo();
    });

    return {
        isAtNewest: readonly(isAtNewest),

        // A move down into the newest message's reach, or a scroll that lands at the very end whoever
        // moved it (the browser clamps a reader to the end when content shrinks), puts them at it,
        // and only a move up out of the reach takes them from it. With no move, nothing changes,
        // whatever the content did meanwhile. A row held stays held through the report of the
        // owner's own write; any other place is the person's, which lets it go and is read as theirs.
        read: () => {
            const element = scroller();
            if (!element) {
                return;
            }
            const top = element.scrollTop;
            if (held) {
                if (Math.abs(top - readerTop) <= 1) {
                    return;
                }
                letGo();
            }
            const fromEnd = endOfScroller(element) - top;
            const isNear = fromEnd < nearBottomPx;
            if (isNear && (top > readerTop || fromEnd <= endSlackPx)) {
                isAtNewest.value = true;
            }
            else if (!isNear && top < readerTop) {
                isAtNewest.value = false;
            }
            readerTop = top;
        },

        endOf: () => {
            const element = scroller();
            return element ? endOfScroller(element) : 0;
        },

        toNewest,

        follow,

        hold,

        keepTop,

        keepWithout,

        keepThrough,

        glideToNewest: () => {
            const element = scroller();
            if (!element) {
                return;
            }
            letGo();
            const target = endOfScroller(element);
            if (target - element.scrollTop > 2 * element.clientHeight) {
                element.scrollTop = target - element.clientHeight;
            }
            isAtNewest.value = true;
            readerTop = element.scrollTop;
            element.scrollTo?.({ top: target, behavior: isMotionReduced() ? "auto" : "smooth" });
        }
    };
}
