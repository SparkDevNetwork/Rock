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

// What the desktop app around the page lets chat change: its light or dark, and whether it opens
// as the computer starts. The app keeps both and its tray changes them too, so they are read from it
// on each opening, and again when the app says its tray changed one. Each is null in a browser, or
// in an app older than it, and then no row is drawn. One copy for the page, so Settings and the
// welcome guide show the same answer at once.

import { readonly, Ref, ref } from "vue";
import { LightOrDark } from "./useComputerChoices.partial";

/** The desktop app's own choices, and what changes them. */
export type DesktopApp = {
    appearance: Readonly<Ref<LightOrDark | null>>;
    isOpenedAtStart: Readonly<Ref<boolean | null>>;

    /** Whether the computer refused the last change to opening at start, which then went back to what holds. */
    isStartupRefused: Readonly<Ref<boolean>>;

    /** Whether the app is new enough for the welcome guide: it can show the guide's sample notification. */
    canWelcome: boolean;

    /** Reads both from the app as they stand now. */
    read: () => void;

    setAppearance: (appearance: LightOrDark) => void;
    setOpenedAtStart: (isOn: boolean) => void;

    /** Shows a sample notification on this computer, silent and sent nowhere. */
    sample: () => void;
};

const appearance = ref<LightOrDark | null>(null);
const isOpenedAtStart = ref<boolean | null>(null);
const isStartupRefused = ref(false);

/**
 * The desktop app's choices, unread until asked for.
 *
 * @returns The choices and what changes them.
 */
export function useDesktopApp(): DesktopApp {
    const app = window.rockChatDesktop;

    /** Asks the app for both, and to be told when they change there. */
    function read(): void {
        app?.changed?.(read);
        // a refusal is told where it was asked; read afresh, the choice is what holds now
        isStartupRefused.value = false;
        const asked = app?.appearance?.();
        const atStart = app?.startup?.();
        if (!asked) {
            appearance.value = null;
        }
        if (!atStart) {
            isOpenedAtStart.value = null;
        }
        void asked?.then(value => appearance.value = value);
        void atStart?.then(value => isOpenedAtStart.value = value);
    }

    return {
        appearance: readonly(appearance),
        isOpenedAtStart: readonly(isOpenedAtStart),
        isStartupRefused: readonly(isStartupRefused),
        canWelcome: !!app?.sample && !!app.startup && !!app.appearance,
        read,
        setAppearance: value => {
            appearance.value = value;
            // a choice the app could not take goes back to what it still is
            void app?.appearance?.(value).then(now => appearance.value = now);
        },
        setOpenedAtStart: isOn => {
            isOpenedAtStart.value = isOn;
            void app?.startup?.(isOn).then(now => {
                isOpenedAtStart.value = now;
                isStartupRefused.value = now !== isOn;
            });
        },
        sample: () => app?.sample?.()
    };
}
