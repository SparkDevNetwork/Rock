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

import { computed, ComputedRef, effectScope, onBeforeUnmount, Ref, ref, shallowRef } from "vue";
import { tokenDuration } from "./brand.partial";
import { focusableSelector, focusQuietly, isDrawn, isFocusQuiet } from "./focusTrap.partial";
import { isHoverless } from "./viewport.partial";
import { PopoverControl, usePopover } from "./popover.partial";

/** A tooltip's state and the handlers its anchor binds, and an interactive tip's own. */
export type ChatTooltip = {
    /** The element the tip belongs to, which the Tip part reads the chat's root from. */
    anchor: Ref<HTMLElement | undefined>;

    /** The drawn tip, for the placement to measure. */
    tipElement: Ref<HTMLElement | undefined>;
    isTipShown: Ref<boolean>;
    floatingStyles: ComputedRef<Record<string, string>>;
    hideTip: () => void;
    onPointerEnter: () => void;
    onPointerLeave: () => void;
    onPointerDown: () => void;
    onFocus: () => void;
    onBlur: (event?: FocusEvent) => void;

    /** The anchor's keys: Tab into an interactive tip that shows, Escape to close it. */
    onAnchorKeydown: (event: KeyboardEvent) => void;

    /** The tip's own handlers, bound only on an interactive tip. */
    onTipPointerEnter: () => void;
    onTipPointerLeave: () => void;
    onTipFocusOut: (event: FocusEvent) => void;
    onTipKeydown: (event: KeyboardEvent) => void;
};

/**
 * The chat's root an element sits in, where a tip or a menu is drawn so the feed's faded edges
 * neither fade nor cut it: a mask paints over everything inside its element, a fixed child too.
 * Null outside a chat root, as when a part is drawn alone, which then draws in place.
 *
 * @param element The anchor.
 *
 * @returns The root, or null.
 */
export function overlayHostOf(element: Element | null | undefined): HTMLElement | null {
    return element?.closest<HTMLElement>(".chat-shell") ?? null;
}

/** The design's tip delay, used when the sheet is not on the page. */
const fallbackTipDelayMs = 500;

/** Where a tip's rest time is read: a timing token in the sheet, and the value when the sheet is absent. */
export type TooltipDelay = {
    token: string;
    fallbackMs: number;
};

const defaultTipDelay: TooltipDelay = { token: "--chat-d-tip-delay", fallbackMs: fallbackTipDelayMs };

/** How long an interactive tip outlives the pointer leaving, so the pointer can cross the gap into it; shared with the action bar's. */
const hoverGrace: TooltipDelay = { token: "--chat-d-hover-grace", fallbackMs: 220 };

/**
 * Whether the browser calls a focus a keyboard's. A focus the page moved, as a closing panel
 * returning to the button that opened it, is not, so it shows no tip or bar for a pointer that is
 * nowhere near. The oldest Safari Rock supports cannot match :focus-visible and throws; there
 * every focus counts as the keyboard's.
 *
 * @param target The focused element.
 *
 * @returns True for a keyboard's focus.
 */
export function isKeyboardFocus(target: EventTarget | null | undefined): boolean {
    try {
        return target instanceof Element && target.matches(":focus-visible");
    }
    catch {
        return true;
    }
}

/**
 * Whether an element's words were cut short, wider than the room it gave them. A tip that only
 * repeats words already shown whole is kept away, so a name or a file's words that fit show none.
 *
 * @param element The element holding the words, or nothing while it is not drawn.
 *
 * @returns True only where the words overflow their room.
 */
export function isCutShort(element: HTMLElement | undefined): boolean {
    return !!element && element.scrollWidth > element.clientWidth;
}

/**
 * The chat's tooltip for one anchor. The caller draws the tip with the Tip part, at
 * the floating styles while it is shown, and binds the anchor's handlers. A tip shows once the
 * pointer has rested or a keyboard focus has arrived, never under a press, and hides on a click.
 *
 * An interactive tip holds something to press, so it is a popover rather than a tooltip: drawn
 * below the anchor, it outlives the pointer leaving by a grace the pointer entering it cancels,
 * and the keyboard moves into it with Tab and back with Shift+Tab or Escape. The caller binds the
 * tip's handlers too.
 *
 * @param anchor The element the tip belongs to.
 * @param isDisabled Whether the tip is kept away for now, such as while a menu covers it.
 * @param delay The rest time's token, for a tip that shows sooner than the rest, as on a reaction.
 * @param isInteractive Whether the tip holds something to press.
 */
export function useTooltip(anchor: Ref<HTMLElement | undefined>, isDisabled: () => boolean = () => false, delay: TooltipDelay = defaultTipDelay, isInteractive: boolean = false): ChatTooltip {
    const tipElement = ref<HTMLElement>();
    const isTipShown = ref(false);

    // One timer: the rest before showing, or an interactive tip's grace before hiding.
    let tipTimer: number | undefined;

    /** Whether the focus that is coming was a press, since a tip under the pointer is noise. */
    let isPointerFocus = false;

    // A long channel holds hundreds of anchors, a message's time and words each, and the pointer
    // rests on a few; so the placing and its watchers are made the first time a tip may show, in a
    // scope of this anchor's that ends with it, never at mount.
    const placingScope = effectScope();
    const placing = shallowRef<PopoverControl>();

    /**
     * Makes the placing once. Below the anchor, or above it when there is no room, kept 8px inside
     * the window: the chat sits under the page's own header, which a tip hung above a header button
     * would cover. An interactive tip hangs from the anchor's start, as a card opened from it does.
     * Placed as every popover is; shown and hidden by the tip's own timers, never by a press or a key.
     */
    function ensurePlacing(): void {
        placing.value ??= placingScope.run(() => usePopover(anchor, tipElement, {
            placement: isInteractive ? "bottom-start" : "bottom",
            offset: isInteractive ? 6 : 8,
            isDismissable: false
        }));
    }

    // Where the placing puts the tip, or the popover's own unplaced spot before it has one.
    const floatingStyles = computed((): Record<string, string> => placing.value?.floatingStyles.value ?? { position: "fixed", left: "0", top: "0" });

    /**
     * Shows the tip once the pointer has rested, so passing over a row of buttons does not flicker
     * tips. Never where nothing can hover: a finger's tap arrives as the pointer entering, and a
     * tip shown then stands over the screen; the anchor's name is still read aloud.
     */
    function scheduleTip(): void {
        if (isDisabled() || isHoverless()) {
            return;
        }

        ensurePlacing();
        window.clearTimeout(tipTimer);
        const restMs = anchor.value ? tokenDuration(anchor.value, delay.token, delay.fallbackMs) : delay.fallbackMs;
        tipTimer = window.setTimeout(() => {
            isTipShown.value = true;
        }, restMs);
    }

    function hideTip(): void {
        window.clearTimeout(tipTimer);
        isTipShown.value = false;
    }

    /**
     * The pointer left the anchor or the tip. A tip that is not showing yet never will; an
     * interactive one that is showing waits out the grace, so the pointer can reach it.
     */
    function leave(): void {
        if (!isInteractive || !isTipShown.value) {
            hideTip();
            return;
        }

        window.clearTimeout(tipTimer);
        const graceMs = anchor.value ? tokenDuration(anchor.value, hoverGrace.token, hoverGrace.fallbackMs) : hoverGrace.fallbackMs;
        tipTimer = window.setTimeout(hideTip, graceMs);
    }

    /** Whether an element is inside the tip. */
    function isInTip(element: EventTarget | null | undefined): boolean {
        return element instanceof Node && !!tipElement.value?.contains(element);
    }

    function tipControls(): HTMLElement[] {
        return Array.from(tipElement.value?.querySelectorAll<HTMLElement>(focusableSelector) ?? []);
    }

    /**
     * Focus on what follows the anchor, as Tab from the anchor would have reached it: the tip is
     * drawn in the chat's root, out of the page's order, so leaving it forward goes back there.
     */
    function focusAfterAnchor(): void {
        const from = anchor.value;
        if (!from) {
            return;
        }

        const next = Array.from(document.querySelectorAll<HTMLElement>(focusableSelector))
            .find(element => !isInTip(element) && !!(from.compareDocumentPosition(element) & Node.DOCUMENT_POSITION_FOLLOWING) && !from.contains(element) && isDrawn(element));
        next?.focus();
    }

    /** Only a keyboard focus shows the tip. */
    function onFocus(): void {
        if (!isPointerFocus && !isFocusQuiet() && isKeyboardFocus(anchor.value)) {
            scheduleTip();
        }
    }

    function onPointerDown(): void {
        isPointerFocus = true;
    }

    /** Focus leaving the anchor hides the tip, unless it went into an interactive tip. */
    function onBlur(event?: FocusEvent): void {
        isPointerFocus = false;
        if (!isInteractive || !isInTip(event?.relatedTarget)) {
            hideTip();
        }
    }

    function onAnchorKeydown(event: KeyboardEvent): void {
        if (!isInteractive || !isTipShown.value) {
            return;
        }

        if (event.key === "Escape") {
            event.stopPropagation();
            hideTip();
        }
        else if (event.key === "Tab" && !event.shiftKey && tipControls()[0]) {
            event.preventDefault();
            tipControls()[0].focus();
        }
    }

    /** Focus leaving the tip for anything but its anchor hides it. */
    function onTipFocusOut(event: FocusEvent): void {
        const to = event.relatedTarget;
        if (!isInTip(to) && !(to instanceof Node && anchor.value?.contains(to))) {
            hideTip();
        }
    }

    function onTipKeydown(event: KeyboardEvent): void {
        const controls = tipControls();
        const isFirst = document.activeElement === controls[0];
        const isLast = document.activeElement === controls[controls.length - 1];

        if (event.key === "Escape") {
            event.stopPropagation();
            hideTip();
            if (anchor.value) {
                focusQuietly(anchor.value);
            }
        }
        else if (event.key === "Tab" && event.shiftKey && isFirst && anchor.value) {
            event.preventDefault();
            focusQuietly(anchor.value);
        }
        else if (event.key === "Tab" && !event.shiftKey && isLast) {
            event.preventDefault();
            hideTip();
            focusAfterAnchor();
        }
    }

    onBeforeUnmount(() => {
        window.clearTimeout(tipTimer);
        placingScope.stop();
    });

    return {
        anchor,
        tipElement,
        isTipShown,
        floatingStyles,
        hideTip,
        onPointerEnter: scheduleTip,
        onPointerLeave: leave,
        onPointerDown,
        onFocus,
        onBlur,
        onAnchorKeydown,
        onTipPointerEnter: (): void => {
            window.clearTimeout(tipTimer);
        },
        onTipPointerLeave: leave,
        onTipFocusOut,
        onTipKeydown
    };
}

/** The one tip a list of sidebar rows shares, for a name its column cut short. */
export type NameTip = {
    tip: ChatTooltip;

    /** The whole name of the row the tip is on. */
    text: Ref<string>;

    /** The pointer came to a row, whose name is given whole. */
    onRowEnter: (event: MouseEvent, name: string) => void;

    /** Focus came to a row, whose name is given whole. */
    onRowFocus: (event: FocusEvent, name: string) => void;
};

/**
 * One tooltip for a list of sidebar rows, anchored to the name the pointer or keyboard is on and
 * shown only where the column cut that name short. The list draws it with the Tip part, and hides
 * it as the pointer or focus leaves a row.
 *
 * @returns The tip, its words and the rows' handlers.
 */
export function useNameTip(): NameTip {
    const anchor = ref<HTMLElement>();
    const text = ref("");
    const tip = useTooltip(anchor, () => !isCutShort(anchor.value));

    function anchorTo(row: EventTarget | null, name: string): void {
        anchor.value = row instanceof HTMLElement ? row.querySelector<HTMLElement>(".chat-row-name") ?? undefined : undefined;
        text.value = name;
    }

    return {
        tip,
        text,
        onRowEnter: (event, name) => {
            anchorTo(event.currentTarget, name);
            tip.onPointerEnter();
        },
        onRowFocus: (event, name) => {
            anchorTo(event.currentTarget, name);
            tip.onFocus();
        }
    };
}
