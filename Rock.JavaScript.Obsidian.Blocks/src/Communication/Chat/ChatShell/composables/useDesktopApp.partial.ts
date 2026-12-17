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

// What the desktop app around the page lets Settings change: its light or dark, and whether it opens
// as the computer starts. The app keeps both and its tray changes them too, so they are read from it
// on each opening. Each is null in a browser, or in an app older than it, and then no row is drawn.

import { Ref, ref } from "vue";
import { DesktopAppearance } from "./usePushPage.partial";

/** The desktop app's own choices, and what changes them. */
export type DesktopApp = {
    appearance: Readonly<Ref<DesktopAppearance | null>>;
    isOpenedAtStart: Readonly<Ref<boolean | null>>;

    /** Reads both from the app as they stand now. */
    read: () => void;

    setAppearance: (appearance: DesktopAppearance) => void;
    setOpenedAtStart: (isOn: boolean) => void;
};

/**
 * The desktop app's choices, unread until asked for.
 *
 * @returns The choices and what changes them.
 */
export function useDesktopApp(): DesktopApp {
    const app = window.rockChatDesktop;
    const appearance = ref<DesktopAppearance | null>(null);
    const isOpenedAtStart = ref<boolean | null>(null);

    /** Puts what the app answers in its place; a choice it refused goes back to what it still is. */
    async function take<T>(into: Ref<T | null>, asked: Promise<T> | undefined): Promise<void> {
        if (asked) {
            into.value = await asked;
        }
    }

    return {
        appearance,
        isOpenedAtStart,
        read: () => {
            void take(appearance, app?.appearance?.());
            void take(isOpenedAtStart, app?.startup?.());
        },
        setAppearance: value => {
            appearance.value = value;
            void take(appearance, app?.appearance?.(value));
        },
        setOpenedAtStart: isOn => {
            isOpenedAtStart.value = isOn;
            void take(isOpenedAtStart, app?.startup?.(isOn));
        }
    };
}
