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

// The keys chat names to a person: the formats' shortcuts and the keys that send and start a line,
// said the same way under the box, in a button's tip and on the Keyboard shortcuts page.

import { computed, ComputedRef } from "vue";
import { useChatSession } from "./chatSession.partial";
import type { FormatKind } from "./ui/chipEditor.partial.obs";

/** One format a person can give what they write, with its keys after the modifier. */
export type FormatShortcut = { kind: FormatKind, label: string, icon: string, keys: string };

/** The formats, in the order the box's strip and the shortcuts page show them. */
export const formatShortcuts: readonly FormatShortcut[] = [
    { kind: "bold", label: "Bold", icon: "bold", keys: "+B" },
    { kind: "italic", label: "Italic", icon: "italic", keys: "+I" },
    { kind: "strike", label: "Strikethrough", icon: "strikethrough", keys: "+Shift+X" },
    { kind: "code", label: "Code", icon: "code", keys: "+E" },
    { kind: "codeBlock", label: "Code block", icon: "code-block", keys: "+Shift+E" },
    { kind: "quote", label: "Block quote", icon: "blockquote", keys: "+Shift+9" },
    { kind: "bullet", label: "Bulleted list", icon: "list", keys: "+Shift+8" },
    { kind: "numbered", label: "Numbered list", icon: "list-numbers", keys: "+Shift+7" }
];

/**
 * Whether the page is on one of Apple's systems, whose shortcuts are held with Cmd.
 *
 * @returns True on a Mac, an iPhone or an iPad.
 */
export function isApple(): boolean {
    return /Mac|iPhone|iPad|iPod/.test(navigator.platform || navigator.userAgent);
}

/**
 * Whether the page is on Android, whose browsers hand on a keyboard's keys in ways of their own.
 *
 * @returns True on an Android phone or tablet.
 */
export function isAndroid(): boolean {
    return /Android/.test(navigator.userAgent);
}

/**
 * The modifier the shortcuts are named with.
 *
 * @returns "Cmd" on Apple's systems, "Ctrl" elsewhere.
 */
export function modifierKey(): "Cmd" | "Ctrl" {
    return isApple() ? "Cmd" : "Ctrl";
}

/** The keys that send what is written, and that start a new line in it. */
export type SendKeys = { send: string, line: string };

/**
 * Whether Enter sends here, decided for every box a message is written in: as this computer's
 * choice says, and never on a phone, whose keyboard has no other key to start a line with and
 * whose Send button is beside it.
 *
 * @returns Whether it sends; otherwise it starts a new line.
 */
export function useIsEnterSending(): ComputedRef<boolean> {
    const { computer, isPhone } = useChatSession();

    return computed(() => !isPhone.value && (computer?.isEnterSending.value ?? true));
}

/**
 * The keys that send and start a line, as Enter does either here now.
 *
 * @returns The keys' names.
 */
export function useSendKeys(): ComputedRef<SendKeys> {
    const isEnterSending = useIsEnterSending();

    return computed(() => isEnterSending.value
        ? { send: "Enter", line: "Shift + Enter" }
        : { send: `${modifierKey()} + Enter`, line: "Enter" });
}
