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

// What a person sets for one computer rather than for themselves: how large message text is drawn,
// how wide a thread is, whether Enter sends, whether it animates and, where chat is its own
// whole page, light or dark. Kept in the browser, not on the server, since a screen, a keyboard and a
// body's comfort with motion are the computer's; another tab of chat here follows a change at once. Not
// a person's key, so signing out clears none: the desktop app empties what an account left here, and
// spares what is named rock-chat:computer.

import { onScopeDispose, readonly, Ref, ref, watch } from "vue";
import { AnimationsChoice, setAnimationsChoice } from "../ui/viewport.partial";

/** How large a message's text is drawn, wherever one is read or written. */
export type TextSize = "small" | "default" | "large";

/** Light or dark: as the computer asks, or one of them whatever it asks; the desktop app's choice is the same one. */
export type LightOrDark = "system" | "light" | "dark";

/** This computer's own choices, and what changes them. */
export type ComputerChoices = {
    textSize: Readonly<Ref<TextSize>>;

    /** Whether Enter sends; otherwise it starts a new line, and Enter with Cmd or Ctrl sends. */
    isEnterSending: Readonly<Ref<boolean>>;

    /** Animations: as the computer asks, or on or off whatever it asks. Whether the chat moves answers by it. */
    animations: Readonly<Ref<AnimationsChoice>>;

    /**
     * Light or dark, the page's theme attribute, which the chat's sheet and Rock's styles both read.
     * Null where it is not the person's here: on a Rock page Rock's theme decides, and in the desktop
     * app the app does.
     */
    lightOrDark: Readonly<Ref<LightOrDark | null>>;

    /** Which of them the browser could not keep, as when it is full: those hold until the page goes. */
    unkept: Readonly<Ref<Readonly<{ textSize: boolean, enterSending: boolean, animations: boolean, lightOrDark: boolean }>>>;

    setTextSize: (size: TextSize) => void;
    setEnterSending: (isOn: boolean) => void;
    setAnimations: (choice: AnimationsChoice) => void;
    setLightOrDark: (choice: LightOrDark) => void;
};

/** The frame also keeps a preferred thread width, independent of the space it has today. */
export type FrameChoices = ComputerChoices & {
    threadWidth: Readonly<Ref<number | null>>;
    setThreadWidth: (width: number | null) => boolean;
};

const threadWidthKey = "rock-chat:computer:thread-width";
const textSizeKey = "rock-chat:computer:text-size";
const enterSendsKey = "rock-chat:computer:enter-sends";
const animationsKey = "rock-chat:computer:animations";

/** Also read by the Chat theme's layout, which sets the page's theme from it before the first paint. */
const lightOrDarkKey = "rock-chat:computer:light-or-dark";

/** The browser's storage, asked for at each use, since a browser that blocks it can refuse even to give it. */
type StorageDoor = () => Pick<Storage, "getItem" | "setItem" | "removeItem"> | null;

/** What this computer keeps under a key; null where nothing is kept, or the browser keeps nothing; undefined where it will not say. */
function kept(key: string, storage: StorageDoor = () => localStorage): string | null | undefined {
    try {
        return storage()?.getItem(key) ?? null;
    }
    catch {
        return undefined;
    }
}

/**
 * Keeps a choice, or forgets one that is the default. Every choice kept on a computer goes through
 * here, and one rule holds for them: where this answers false the choice holds until the page goes,
 * and the person is told so. A browser that will not say what it keeps answers false for the default
 * too, since an earlier choice may still be there for the next page.
 *
 * @param key The key it is kept under.
 * @param value The choice, or null for the default.
 * @param storage The browser's storage, where the caller has its own.
 *
 * @returns Whether the next page opened here will have it.
 */
export function keep(key: string, value: string | null, storage: StorageDoor = () => localStorage): boolean {
    try {
        if (value === null) {
            storage()?.removeItem(key);
        }
        else {
            storage()?.setItem(key, value);
        }
    }
    catch {
        // what is kept now answers below
    }
    return kept(key, storage) === value;
}

/**
 * This computer's choices, read as the page opens and followed as another tab changes them.
 * Animations are handed to the chat's one answer to whether motion is reduced, as they are read and
 * as they change, and that answer goes back to the computer's own once this page's choices go. Light
 * or dark is the page's theme, on chat's whole page only: the Chat theme's layout marks its html so,
 * and sets the theme before the first paint, and this keeps it as the choice changes.
 *
 * @returns The choices and what changes them.
 */
export function useComputerChoices(): FrameChoices {
    const threadWidth = ref<number | null>(null);
    const textSize = ref<TextSize>("default");
    const isEnterSending = ref(true);
    const animations = ref<AnimationsChoice>("system");
    const isLightOrDarkHere = document.documentElement.hasAttribute("data-chat-whole-page") && !window.rockChatDesktop;
    const lightOrDark = ref<LightOrDark | null>(null);
    const unkept = ref({ textSize: false, enterSending: false, animations: false, lightOrDark: false });

    function readThreadWidth(): void {
        const width = Number(kept(threadWidthKey));
        threadWidth.value = Number.isSafeInteger(width) && width > 0 ? width : null;
    }

    function readTextSize(): void {
        const size = kept(textSizeKey);
        textSize.value = size === "small" || size === "large" ? size : "default";
        unkept.value.textSize = false;
    }

    function readEnterSending(): void {
        isEnterSending.value = kept(enterSendsKey) !== "off";
        unkept.value.enterSending = false;
    }

    function readAnimations(): void {
        const choice = kept(animationsKey);
        animations.value = choice === "on" || choice === "off" ? choice : "system";
        unkept.value.animations = false;
    }

    function readLightOrDark(): void {
        const choice = kept(lightOrDarkKey);
        lightOrDark.value = choice === "light" || choice === "dark" ? choice : "system";
        unkept.value.lightOrDark = false;
    }

    /** Another tab changed one of them, or cleared them all, which names no key. */
    function onStorage(event: StorageEvent): void {
        if (event.key === null || event.key === threadWidthKey) {
            readThreadWidth();
        }
        if (event.key === null || event.key === textSizeKey) {
            readTextSize();
        }
        if (event.key === null || event.key === enterSendsKey) {
            readEnterSending();
        }
        if (event.key === null || event.key === animationsKey) {
            readAnimations();
        }
        if (isLightOrDarkHere && (event.key === null || event.key === lightOrDarkKey)) {
            readLightOrDark();
        }
    }

    readThreadWidth();
    readTextSize();
    readEnterSending();
    readAnimations();
    if (isLightOrDarkHere) {
        readLightOrDark();
    }
    window.addEventListener("storage", onStorage);
    // in the same tick as the choice, so what is drawn next is drawn by it
    watch(animations, setAnimationsChoice, { immediate: true, flush: "sync" });
    watch(lightOrDark, choice => {
        if (choice) {
            document.documentElement.setAttribute("theme", choice);
        }
    }, { immediate: true, flush: "sync" });
    onScopeDispose(() => {
        window.removeEventListener("storage", onStorage);
        setAnimationsChoice("system");
    });

    return {
        threadWidth: readonly(threadWidth),
        setThreadWidth: width => {
            threadWidth.value = width;
            return keep(threadWidthKey, width === null ? null : String(width));
        },
        textSize: readonly(textSize),
        isEnterSending: readonly(isEnterSending),
        animations: readonly(animations),
        lightOrDark: readonly(lightOrDark),
        unkept: readonly(unkept),
        setTextSize: size => {
            textSize.value = size;
            unkept.value.textSize = !keep(textSizeKey, size === "default" ? null : size);
        },
        setEnterSending: isOn => {
            isEnterSending.value = isOn;
            unkept.value.enterSending = !keep(enterSendsKey, isOn ? null : "off");
        },
        setAnimations: choice => {
            animations.value = choice;
            unkept.value.animations = !keep(animationsKey, choice === "system" ? null : choice);
        },
        setLightOrDark: choice => {
            if (isLightOrDarkHere) {
                lightOrDark.value = choice;
                unkept.value.lightOrDark = !keep(lightOrDarkKey, choice === "system" ? null : choice);
            }
        }
    };
}
