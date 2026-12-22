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

import { computed, onScopeDispose, readonly, Ref, ref, watch } from "vue";
import { AnimationsChoice, animationsKey, setAnimationsChoice, useAnimationsChoice } from "../ui/viewport.partial";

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

    /**
     * Whether the welcome guide has been seen on this computer, finished or skipped; a browser that
     * will not say what it keeps counts as seen, so the guide never comes back on every page.
     */
    isWelcomed: Readonly<Ref<boolean>>;

    /** Which of them the browser could not keep, as when it is full: those hold until the page goes. */
    unkept: Readonly<Ref<Readonly<{ textSize: boolean, enterSending: boolean, animations: boolean, lightOrDark: boolean }>>>;

    setTextSize: (size: TextSize) => void;
    setEnterSending: (isOn: boolean) => void;
    setAnimations: (choice: AnimationsChoice) => void;
    setLightOrDark: (choice: LightOrDark) => void;

    /** The welcome guide was finished or skipped here: it is not shown on this computer again. */
    setWelcomed: () => void;
};

/** The frame also keeps a preferred thread width, independent of the space it has today. */
export type FrameChoices = ComputerChoices & {
    threadWidth: Readonly<Ref<number | null>>;
    setThreadWidth: (width: number | null) => boolean;
};

const threadWidthKey = "rock-chat:computer:thread-width";
const textSizeKey = "rock-chat:computer:text-size";
const enterSendsKey = "rock-chat:computer:enter-sends";
const welcomedKey = "rock-chat:computer:welcomed";

/**
 * Rock's own light or dark for this browser, with Rock's three values, nothing kept being System.
 * Rock's script in every page's head sets the page's theme from it before the first paint, so where
 * chat is its own whole page its choice is this one, never a second.
 */
const lightOrDarkKey = "theme";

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

/** Light or dark where it is the person's to choose, and what changes it. */
export type PageLightOrDark = {
    /** The choice; null where it is not the person's here. */
    choice: Readonly<Ref<LightOrDark | null>>;

    /** Whether the browser could not keep the last choice made here, which holds until the page goes. */
    isUnkept: Readonly<Ref<boolean>>;

    set: (choice: LightOrDark) => void;
};

/**
 * Light or dark as the page's theme, on chat's whole page only: the Chat theme's layout marks its
 * html so, Rock's own script sets the theme from Rock's own key before the first paint, and this
 * keeps it as the choice changes, here or in another tab. Every page of chat's own asks for it, the
 * desktop app's sign-in among them, so none keeps a look the person has changed.
 *
 * @returns The choice and what changes it.
 */
export function usePageLightOrDark(): PageLightOrDark {
    const isHere = document.documentElement.hasAttribute("data-chat-whole-page") && !window.rockChatDesktop;
    const choice = ref<LightOrDark | null>(null);
    const isUnkept = ref(false);

    /** Read as Rock's script reads it, which draws nothing kept as System and a value it does not know as light. */
    function read(): void {
        const now = kept(lightOrDarkKey);
        choice.value = now === null || now === undefined || now === "system" ? "system" : now === "dark" ? "dark" : "light";
        isUnkept.value = false;
    }

    /** Another tab changed it, or cleared every choice, which names no key. */
    function onStorage(event: StorageEvent): void {
        if (event.key === null || event.key === lightOrDarkKey) {
            read();
        }
    }

    if (isHere) {
        read();
        window.addEventListener("storage", onStorage);
        onScopeDispose(() => window.removeEventListener("storage", onStorage));
    }
    watch(choice, now => {
        if (now) {
            document.documentElement.setAttribute("theme", now);
        }
    }, { immediate: true, flush: "sync" });

    return {
        choice: readonly(choice),
        isUnkept: readonly(isUnkept),
        set: now => {
            if (isHere) {
                choice.value = now;
                isUnkept.value = !keep(lightOrDarkKey, now === "system" ? null : now);
            }
        }
    };
}

/**
 * This computer's choices, read as the page opens and followed as another tab changes them.
 * Animations are the chat's one answer to whether motion is reduced, which reads and follows the
 * kept choice itself so every root has it; here they are only chosen and kept.
 *
 * @returns The choices and what changes them.
 */
export function useComputerChoices(): FrameChoices {
    const threadWidth = ref<number | null>(null);
    const textSize = ref<TextSize>("default");
    const isEnterSending = ref(true);
    const animations = useAnimationsChoice();
    const lightOrDark = usePageLightOrDark();
    const isWelcomed = ref(false);
    const unkept = ref({ textSize: false, enterSending: false, animations: false });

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

    function readWelcomed(): void {
        const seen = kept(welcomedKey);
        isWelcomed.value = seen === undefined || seen === "done";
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
            // the choice itself is read by its owner, which follows the store too
            unkept.value.animations = false;
        }
        if (event.key === null || event.key === welcomedKey) {
            readWelcomed();
        }
    }

    readThreadWidth();
    readTextSize();
    readEnterSending();
    readWelcomed();
    window.addEventListener("storage", onStorage);
    onScopeDispose(() => {
        window.removeEventListener("storage", onStorage);
    });

    return {
        threadWidth: readonly(threadWidth),
        setThreadWidth: width => {
            threadWidth.value = width;
            return keep(threadWidthKey, width === null ? null : String(width));
        },
        textSize: readonly(textSize),
        isEnterSending: readonly(isEnterSending),
        animations,
        lightOrDark: lightOrDark.choice,
        isWelcomed: readonly(isWelcomed),
        unkept: computed(() => ({ ...unkept.value, lightOrDark: lightOrDark.isUnkept.value })),
        setTextSize: size => {
            textSize.value = size;
            unkept.value.textSize = !keep(textSizeKey, size === "default" ? null : size);
        },
        setEnterSending: isOn => {
            isEnterSending.value = isOn;
            unkept.value.enterSending = !keep(enterSendsKey, isOn ? null : "off");
        },
        setAnimations: choice => {
            setAnimationsChoice(choice);
            unkept.value.animations = !keep(animationsKey, choice === "system" ? null : choice);
        },
        setWelcomed: () => {
            isWelcomed.value = true;
            keep(welcomedKey, "done");
        },
        setLightOrDark: lightOrDark.set
    };
}
