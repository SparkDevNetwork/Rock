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
// and whether Enter sends. Kept in the browser, not on the server, since a screen and a keyboard are
// the computer's; another tab of chat here follows a change at once. Not a person's key, so signing
// out clears neither: the desktop app empties what an account left here, and spares what is named
// rock-chat:computer.

import { onScopeDispose, readonly, Ref, ref } from "vue";

/** How large a message's text is drawn, wherever one is read or written. */
export type TextSize = "small" | "default" | "large";

/** This computer's own choices, and what changes them. */
export type ComputerChoices = {
    textSize: Readonly<Ref<TextSize>>;

    /** Whether Enter sends; otherwise it starts a new line, and Enter with Cmd or Ctrl sends. */
    isEnterSending: Readonly<Ref<boolean>>;

    /** Which of them the browser could not keep, as when it is full: those hold until the page goes. */
    unkept: Readonly<Ref<Readonly<{ textSize: boolean, enterSending: boolean }>>>;

    setTextSize: (size: TextSize) => void;
    setEnterSending: (isOn: boolean) => void;
};

const textSizeKey = "rock-chat:computer:text-size";
const enterSendsKey = "rock-chat:computer:enter-sends";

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
 * and the person is told so.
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
 *
 * @returns The choices and what changes them.
 */
export function useComputerChoices(): ComputerChoices {
    const textSize = ref<TextSize>("default");
    const isEnterSending = ref(true);
    const unkept = ref({ textSize: false, enterSending: false });

    /**
     * Which choices this computer was last seen to keep. Going back to the default is lost only
     * where one is, since a removal that cannot be seen to land leaves it for the next page; a
     * browser that would never say keeps none this page can know of.
     */
    const isStored = { textSize: false, enterSending: false };

    function readTextSize(): void {
        const size = kept(textSizeKey);
        textSize.value = size === "small" || size === "large" ? size : "default";
        isStored.textSize = typeof size === "string";
        unkept.value.textSize = false;
    }

    function readEnterSending(): void {
        const value = kept(enterSendsKey);
        isEnterSending.value = value !== "off";
        isStored.enterSending = typeof value === "string";
        unkept.value.enterSending = false;
    }

    /** Keeps one choice, null for its default, and says whether the next page will lose it. */
    function store(choice: "textSize" | "enterSending", key: string, value: string | null): void {
        const isKept = keep(key, value);
        if (isKept) {
            isStored[choice] = value !== null;
        }
        unkept.value[choice] = !isKept && (value !== null || isStored[choice]);
    }

    /** Another tab changed one of them, or cleared them all, which names no key. */
    function onStorage(event: StorageEvent): void {
        if (event.key === null || event.key === textSizeKey) {
            readTextSize();
        }
        if (event.key === null || event.key === enterSendsKey) {
            readEnterSending();
        }
    }

    readTextSize();
    readEnterSending();
    window.addEventListener("storage", onStorage);
    onScopeDispose(() => window.removeEventListener("storage", onStorage));

    return {
        textSize: readonly(textSize),
        isEnterSending: readonly(isEnterSending),
        unkept: readonly(unkept),
        setTextSize: size => {
            textSize.value = size;
            store("textSize", textSizeKey, size === "default" ? null : size);
        },
        setEnterSending: isOn => {
            isEnterSending.value = isOn;
            store("enterSending", enterSendsKey, isOn ? null : "off");
        }
    };
}
