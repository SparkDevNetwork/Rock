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
// Where focus goes in the frame, with one owner. A move asks where focus should go; once the frame
// has drawn the change, and every part fading out is out of reach, one settle puts it there, else
// leaves it where it is while that is still drawn, else gives it to the start of the column that
// last held it. The frame (useFrameView) makes it from its columns and decides each move; it keeps
// its own record of the column focus was last in and of the settle due, so it lives beside the
// frame rather than inside it.

import { nextTick, Ref } from "vue";
import { FocusStop } from "../types.partial";
import { focusQuietly, isDrawn, isModalOpen, openSurfaces } from "../ui/focusTrap.partial";
import { isHoverless } from "../ui/viewport.partial";

// #region Types

/**
 * A place focus can go, tried in its order: a stop by its mark, a stop narrowed where it repeats
 * (a sidebar row by its conversation, a list's row by its root) or looked for inside one element,
 * or an element already in hand, as what opened a view. Null is a place not drawn, skipped.
 */
export type FocusTarget = FocusStop | { stop: FocusStop, match?: string, within?: HTMLElement } | HTMLElement | null | undefined;

/** A column of the frame, which focus lost from it goes back to the start of. */
type FocusRegion = "sidebar" | "main" | "panel";

/** Where the focus helper looks for its stops and how it puts focus there. */
export type FocusStopOptions = {
    /** The frame's column the stops are looked for in: the conversation's, the panel's, or the whole block's when not given. */
    within?: "main" | "panel";

    /** Leaves what holds the stop unscrolled, for a pane or column still sliding in. */
    preventScroll?: boolean;

    /** Without the tooltip a focused button shows, as a panel opening puts focus on its X only so the keyboard starts inside it. */
    isQuiet?: boolean;

    /**
     * The person asked to type there, as a quote or a closed editor hands typing back, so a
     * phone's keyboard rising is wanted and the composer is not skipped.
     */
    isTyping?: boolean;

    /** Only while focus is nowhere: where something else has it as the change is drawn, it stays there. */
    isOnlyLost?: boolean;
};

/** What the focus owner reads from the frame. */
export type FrameFocusDependencies = {
    /** The block's root element, which focus is looked for in when no column is named. */
    rootElement: Readonly<Ref<HTMLElement | undefined>>;

    sidebarElement: Readonly<Ref<HTMLElement | undefined>>;

    /** The conversation's column, which holds its header, feed and composer. */
    mainElement: Readonly<Ref<HTMLElement | undefined>>;

    /** The full view drawn in the conversation's place, while one is. */
    mainViewElement: Readonly<Ref<HTMLElement | undefined>>;

    panelElement: Readonly<Ref<HTMLElement | undefined>>;

    /** Whether the block shows phone panes, where the composer is skipped unless asked for. */
    isPhone: Readonly<Ref<boolean>>;

    activeChannelId: Readonly<Ref<string | null>>;

    /** The sidebar can be ready before the conversation's first veil lifts. */
    isMainRevealed: Readonly<Ref<boolean>>;

    /** The sidebar's row of the open conversation, as a place for focus. */
    activeRow: () => FocusTarget;
};

/** Where focus goes in the frame, as the frame moves it. */
export type FrameFocus = {
    /** Asks for focus at the first drawn place of an order, put there by the one settle once the change is drawn. */
    askFocus: (order: FocusTarget[], options?: FocusStopOptions) => Promise<void>;

    /**
     * Gives focus back after an answer from the server has closed what held it. A person who has
     * put it somewhere meanwhile, as a reply they went on to write, keeps it there, and one with a
     * dialog, sheet or menu open is left to it.
     */
    returnFocus: (order: FocusTarget[], options?: FocusStopOptions) => Promise<void>;

    /** A conversation chosen for itself, without a message or reply to land on. */
    focusConversation: (channelId: string, options?: FocusStopOptions) => Promise<void>;

    /** Settles focus after the next draw, once however many changes ask before it. */
    scheduleSettle: () => Promise<void>;

    /** Puts focus on the first place of an order that is drawn, at once. */
    focusStop: (order: FocusTarget[], options?: FocusStopOptions) => HTMLElement | null;

    /** The element a stop's mark is on, or the first button inside it. */
    stopElement: (target: Exclude<FocusTarget, HTMLElement>, place: HTMLElement | undefined, options: FocusStopOptions) => HTMLElement | null;

    /** Focus came into the frame: the column it is in is where focus lost from it goes back to. */
    onFocusIn: (event: FocusEvent) => void;

    /** Focus left the frame for nowhere from a part still drawn: no column is owed it. */
    onFocusOut: (event: FocusEvent) => void;
};

// #endregion Types

/**
 * Creates the frame's focus owner.
 *
 * @param dependencies What the focus owner reads from the frame.
 *
 * @returns How the frame asks for focus and hears it move.
 */
export function useFrameFocus(dependencies: FrameFocusDependencies): FrameFocus {
    const { rootElement, sidebarElement, mainElement, mainViewElement, panelElement, isPhone, activeRow } = dependencies;

    /** Where the last move asked focus to go, which the next settle puts it once the move is drawn. */
    let askedFocus: { order: FocusTarget[], options: FocusStopOptions, channelId?: string } | null = null;

    /** The column focus was last in, as the frame's focusin notes it. */
    let focusRegion: FocusRegion | null = null;

    /** The settle due after the next draw, one however many changes ask for it. */
    let settling: Promise<void> | null = null;

    function onFocusIn(event: FocusEvent): void {
        // A choice waiting for the first reveal never takes focus back from a later move.
        if (askedFocus?.channelId) {
            askedFocus = null;
        }
        const target = event.target as Node;
        const columns = [["panel", panelElement], ["main", mainElement], ["sidebar", sidebarElement]] as const;
        // focus in a dialog or popover over the frame is in none of them, and leaves the last noted
        focusRegion = columns.find(([, element]) => element.value?.contains(target))?.[0] ?? focusRegion;
    }

    /**
     * A control removed or put out of reach drops focus too, and that is owed a place; a part
     * still drawn that lets go for nowhere is the person clicking out to the page. Which it was is
     * read once the change under way is over, since a browser may tell of it before it takes the
     * control away.
     */
    function onFocusOut(event: FocusEvent): void {
        const target = event.target;
        if (event.relatedTarget instanceof Element || !(target instanceof HTMLElement)) {
            return;
        }

        queueMicrotask(() => {
            if (document.activeElement === document.body && target.isConnected && isDrawn(target)) {
                focusRegion = null;
            }
        });
    }

    /**
     * Puts focus on the first place of an order that is drawn. Each lookup keeps its own order,
     * since what is the next best place differs by what just closed or opened.
     *
     * @param order The places to try, first to last.
     * @param options Where the stops are looked for and how focus is put there.
     *
     * @returns The element focused, or null when nothing in the order is drawn and takes focus.
     */
    function focusStop(order: FocusTarget[], options: FocusStopOptions = {}): HTMLElement | null {
        const place = options.within === "main" ? mainElement.value : options.within === "panel" ? panelElement.value : rootElement.value;
        for (const target of order) {
            // A place gone from the page or in a pane out of reach takes no focus, so the order goes on to the next.
            const element = target instanceof HTMLElement ? (target.isConnected && isDrawn(target) ? target : null) : stopElement(target, place, options);
            if (!element) {
                continue;
            }

            // with no scroll to hold, the focus is the plain one every other part of the chat makes
            const focusOptions = options.preventScroll ? { preventScroll: true } : undefined;
            if (options.isQuiet) {
                focusQuietly(element, focusOptions);
            }
            else {
                element.focus(focusOptions);
            }

            // A place that cannot hold focus, as a plain box, is not where focus went.
            if (document.activeElement === element) {
                return element;
            }
        }

        return null;
    }

    /**
     * The element a stop's mark is on, or the first button inside it when the mark is on what
     * wraps a part that draws its own button, as More's menu does.
     */
    function stopElement(target: Exclude<FocusTarget, HTMLElement>, place: HTMLElement | undefined, options: FocusStopOptions): HTMLElement | null {
        if (!target) {
            return null;
        }

        const { stop, match, within } = typeof target === "string" ? { stop: target, match: undefined, within: undefined } : target;
        if (stop === "composer" && !options.isTyping && (isPhone.value || isHoverless())) {
            return null;
        }

        // A panel's start is its first control, else its back chevron, drawn before its X, else
        // its X; a full view's is the place it marks, else its Back. A part fading out is out of reach, so only
        // the one coming in is looked in.
        if (stop === "panel-start") {
            return firstDrawn(panelElement.value, "[data-autofocus]") ?? firstDrawn(panelElement.value, "[data-focus-stop='panel-back'], [data-focus-stop='panel-close']");
        }

        if (stop === "view-start") {
            return firstDrawn(mainViewElement.value, "[data-autofocus]") ?? firstDrawn(mainViewElement.value, "[data-focus-stop='view-back']");
        }

        const marked = firstDrawn(within ?? place, `[data-focus-stop='${stop}']${match ?? ""}`);
        if (!marked || marked.matches("button, input, textarea, select, a[href], [tabindex], [contenteditable]")) {
            return marked;
        }

        return marked.querySelector<HTMLElement>("button") ?? marked;
    }

    /**
     * Asks for focus at the first drawn place of an order, put there by the settle that follows
     * the move, once it is drawn. A move asks after it has changed what the frame shows.
     *
     * @returns Resolves once focus has been put.
     */
    function askFocus(order: FocusTarget[], options: FocusStopOptions = {}, channelId?: string): Promise<void> {
        askedFocus = { order, options, channelId };
        return scheduleSettle();
    }

    async function returnFocus(order: FocusTarget[], options?: FocusStopOptions): Promise<void> {
        await nextTick();
        if (isFocusLost() && openSurfaces().length === 0) {
            await askFocus(order, options);
        }
    }

    function focusConversation(channelId: string, options: FocusStopOptions = {}): Promise<void> {
        // A preview offers Join in place of the box. Keep a sliding pane from scrolling
        // the frame, and let the title introduce a conversation on touch screens.
        const locked = isPhone.value || isHoverless() ? null : "composer-locked";
        return askFocus(["join", "composer", locked, "header"], { within: "main", preventScroll: true, ...options }, channelId);
    }

    /** Settles focus after the next draw, once however many changes ask before it. */
    function scheduleSettle(): Promise<void> {
        settling ??= nextTick(() => {
            settling = null;
            settleFocus();
        });
        return settling;
    }

    /** Whether focus is nowhere: on the page itself, or in a part of the frame gone or out of reach. */
    function isFocusLost(): boolean {
        const active = document.activeElement;
        return !(active instanceof HTMLElement) || active === document.body || (!!rootElement.value?.contains(active) && !isDrawn(active));
    }

    /**
     * Puts focus where a change of what the frame shows leaves it, once drawn, when every part
     * fading out has been put out of reach: where the move asked, else where it is while that is
     * still drawn, in the chat or out of it, else the start of the column that last held it,
     * or the conversation's title when that column has closed. Focus lost while a dialog is open
     * is the dialog's, not the frame's behind it.
     */
    function settleFocus(): void {
        const active = document.activeElement;
        if (askedFocus?.channelId) {
            const isOutside = active && active !== document.body && !rootElement.value?.contains(active);
            if (isOutside || askedFocus.channelId !== dependencies.activeChannelId.value) {
                askedFocus = null;
            }
            else if (!dependencies.isMainRevealed.value) {
                return;
            }
        }
        const isLost = isFocusLost();
        const asked = askedFocus;
        askedFocus = null;
        if (asked && (isLost || !asked.options.isOnlyLost) && focusStop(asked.order, asked.options)) {
            return;
        }

        if (!isLost || !focusRegion || isModalOpen()) {
            return;
        }

        // A sidebar with no rows yet still has her own menu. A full view stands in the conversation's
        // place, and on a phone its Back comes first, since a field nobody asked for raises the keyboard.
        const start: FocusTarget[] = focusRegion === "panel" ? ["panel-start"] : focusRegion === "sidebar" ? [activeRow(), "new-message", "sidebar-me"] : ["view-back", "view-start"];
        focusStop([...start, "header"], { preventScroll: true, isQuiet: true });
    }

    return { askFocus, returnFocus, focusConversation, scheduleSettle, focusStop, stopElement, onFocusIn, onFocusOut };
}

/**
 * The first element in a place that matches and is drawn for the keyboard, past any in a pane out
 * of reach, as a phone's panes behind the front one and a panel fading out are.
 *
 * @param place Where to look.
 * @param selector What to look for.
 *
 * @returns The element, or null when none is drawn.
 */
export function firstDrawn(place: ParentNode | undefined, selector: string): HTMLElement | null {
    return Array.from(place?.querySelectorAll<HTMLElement>(selector) ?? []).find(isDrawn) ?? null;
}
