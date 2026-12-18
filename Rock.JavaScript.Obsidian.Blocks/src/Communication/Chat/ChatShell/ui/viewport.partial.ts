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

// What the device tells the page about itself, read in one place: its width as the shell
// measures it, whether the pointer can hover, and whether motion is reduced here. That last answer
// has one owner, this file: the person's choice for this computer where they made one, which it
// reads from this computer's store itself, else what the computer asks for. Script asks it here, and the styles read it from data-motion on each chat
// root, which every root takes from here, so no part and no style reads the computer's own
// preference and none can answer differently. Dialogs, menus and tips are drawn inside the root.

import { computed, ComputedRef, onScopeDispose, readonly, Ref, ref } from "vue";

// #region The device's media answers

const reducedMotionQuery = "(prefers-reduced-motion: reduce)";
const hoverNoneQuery = "(hover: none)";

/**
 * A media query's answer as the page reads it now. A browser or test page without matchMedia
 * answers no, as a page with no preference would.
 */
function matchesMedia(query: string): boolean {
    return window.matchMedia?.(query).matches ?? false;
}

/**
 * A media query's answer, followed as it changes for as long as the part that asked lives. Called
 * from a component's setup or another effect scope, which is when the listener is ended.
 */
function useMediaFlag(query: string): Ref<boolean> {
    const list = window.matchMedia?.(query);
    const flag = ref(list?.matches ?? false);
    const onChange = (event: { matches: boolean }): void => {
        flag.value = event.matches;
    };

    // an older browser's list may lack the listener methods; it keeps its first answer
    list?.addEventListener?.("change", onChange);
    onScopeDispose(() => list?.removeEventListener?.("change", onChange));
    return flag;
}

/**
 * Whether the chat moves on this computer, the person's Animations: as the computer asks, on so it
 * moves whatever the computer asks, or off so it is still.
 */
export type AnimationsChoice = "system" | "on" | "off";

/** Where this computer keeps the choice, among its other choices; nothing kept is Auto. */
export const animationsKey = "rock-chat:computer:animations";

/** The choice as this computer keeps it; Auto where nothing is kept, or the browser will not say. */
function keptAnimations(): AnimationsChoice {
    try {
        const choice = localStorage.getItem(animationsKey);
        return choice === "on" || choice === "off" ? choice : "system";
    }
    catch {
        return "system";
    }
}

/**
 * The person's choice for this computer, read by this owner itself, so every chat root answers by it
 * whether or not the shell is on the page: Chat Bots, a report or the sign-in page alone.
 */
const animationsChoice = ref<AnimationsChoice>(keptAnimations());

/**
 * Takes the choice as it is now, at once, before this computer has kept it: the computer's choices
 * hand it here as the person makes it, so what is drawn next is drawn by it even where the browser
 * cannot keep it.
 *
 * @param choice The choice as it now stands.
 */
export function setAnimationsChoice(choice: AnimationsChoice): void {
    animationsChoice.value = choice;
}

/** How many parts follow the choice now; while none does, another tab can change it unseen. */
let followers = 0;

/** Another tab changed the choice, or cleared every choice, which names no key. */
function onAnimationsKept(event: StorageEvent): void {
    if (event.key === null || event.key === animationsKey) {
        animationsChoice.value = keptAnimations();
    }
}

/**
 * The person's choice, followed as another tab changes it for as long as any part that asked lives.
 * The first to ask reads it afresh, since nothing followed it before; a later one leaves it as it
 * stands, which may be a choice this computer could not keep and holds until the page goes. A part
 * going leaves the choice as it is, for any other still open.
 *
 * @returns The choice, which only setAnimationsChoice or this computer's store changes.
 */
export function useAnimationsChoice(): Readonly<Ref<AnimationsChoice>> {
    if (followers++ === 0) {
        animationsChoice.value = keptAnimations();
        window.addEventListener("storage", onAnimationsKept);
    }
    onScopeDispose(() => {
        if (--followers === 0) {
            window.removeEventListener("storage", onAnimationsKept);
        }
    });
    return readonly(animationsChoice);
}

/** The answer from the choice and the computer's preference: animations off still the chat, and on keep it moving, whatever the computer asks. */
function isReducedBy(isAsked: boolean): boolean {
    return animationsChoice.value === "system" ? isAsked : animationsChoice.value === "off";
}

/**
 * Whether motion is reduced here, read at the moment a part decides how to move, such as before a
 * smooth scroll or an animation that cannot be left to the sheet.
 *
 * @returns True while motion is reduced.
 */
export function isMotionReduced(): boolean {
    return isReducedBy(matchesMedia(reducedMotionQuery));
}

/**
 * Whether motion is reduced here, followed as it changes: the person's choice or the computer's
 * setting can change with the chat open, and what was drawn moving must go still at once.
 *
 * @returns A ref that is true while motion is reduced.
 */
export function useIsMotionReduced(): ComputedRef<boolean> {
    const isAsked = useMediaFlag(reducedMotionQuery);
    useAnimationsChoice();
    return computed(() => isReducedBy(isAsked.value));
}

/**
 * What a chat root sets as its data-motion, which the token sheet stills motion by, followed as
 * the answer changes. Every element with the chat-shell class carries it from its first render.
 *
 * @returns A ref holding "reduced" or "full".
 */
export function useMotionAttribute(): ComputedRef<"reduced" | "full"> {
    const isReduced = useIsMotionReduced();
    return computed(() => isReduced.value ? "reduced" : "full");
}

/**
 * Whether the main pointer cannot hover, a finger, read when a part decides whether to move focus
 * or wait for a hover that will never come. Asked at a moment, never followed: no part redraws
 * when a mouse is plugged in.
 *
 * @returns True when the pointer cannot hover.
 */
export function isHoverless(): boolean {
    return matchesMedia(hoverNoneQuery);
}

// #endregion The device's media answers
