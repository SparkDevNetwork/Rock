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

// The one way a right-click, or the keyboard's own menu key, opens a menu of chat's. It tells what
// was asked and where; the menu itself is the shared one. A link, a box the person types in and
// text they selected keep the browser's own menu, which can do things chat's cannot.

import { onMounted, Ref, watch } from "vue";

/** Where a menu asked for on something opens, and what focus goes back to as it closes. */
export type MenuPlace = {
    /** What the menu is about, or the button that opened it; focus goes back to it. */
    owner: HTMLElement;

    /** Where the pointer asked, in the window; null for a menu that opens beside its owner. */
    point: { x: number, y: number } | null;
};

/** What a menu's owner tells the one listener it binds. */
export type ContextMenuOptions = {
    /** What the menu would be about, from the element asked on; null leaves the ask to whatever holds it. */
    ownerOf: (target: Element) => HTMLElement | null;

    /** Opens the menu. */
    onAsk: (place: MenuPlace, target: Element) => void;

    /** Whether the owner is itself a link, as a file's card is, so its menu is chat's all the same. */
    isLink?: boolean;
};

/** Whether the selection holds words the pointer went down on, so the menu asked for is about them. */
function isSelectedAt(target: EventTarget | null): boolean {
    const selection = document.getSelection();
    return !!selection && !selection.isCollapsed && target instanceof Node && selection.getRangeAt(0).intersectsNode(target);
}

/**
 * Hears a right-click, or the menu key, on anything inside an element that has a menu of chat's.
 * The nearest owner answers, and one further out leaves an ask already answered alone.
 *
 * Words are judged selected as the press lands, before the browser's own menu is asked for: a Mac
 * selects the word under a right-click first, which was never the person's own selection and goes
 * as chat's menu opens.
 *
 * @param element The element listened on, which holds one or many owners.
 * @param options What the owner tells it.
 */
export function useContextMenu(element: Readonly<Ref<HTMLElement | null | undefined>>, options: ContextMenuOptions): void {
    let isOnSelection = false;

    function onPointerDown(event: PointerEvent): void {
        isOnSelection = isSelectedAt(event.target);
    }

    function onContextMenu(event: MouseEvent): void {
        const target = event.target instanceof Element ? event.target : null;
        // The menu key comes with no press, and so with no button.
        const isFromKeyboard = event.button !== 2 && !event.ctrlKey;
        const isKept = isFromKeyboard ? isSelectedAt(target) : isOnSelection;
        isOnSelection = false;
        if (!target || event.defaultPrevented || isKept || target.closest("input, textarea, select, [contenteditable]:not([contenteditable='false'])")) {
            return;
        }

        const owner = options.ownerOf(target);
        const link = target.closest("a[href]");
        if (!owner || (link && !(options.isLink && owner.contains(link)))) {
            return;
        }

        event.preventDefault();
        document.getSelection()?.removeAllRanges();
        options.onAsk({ owner, point: isFromKeyboard ? null : { x: event.clientX, y: event.clientY } }, target);
    }

    // Bound once the component is drawn, since no element is there to listen on before.
    onMounted(() => watch(element, (bound, _before, onCleanup) => {
        if (!bound) {
            return;
        }

        bound.addEventListener("pointerdown", onPointerDown, true);
        bound.addEventListener("contextmenu", onContextMenu);
        onCleanup(() => {
            bound.removeEventListener("pointerdown", onPointerDown, true);
            bound.removeEventListener("contextmenu", onContextMenu);
        });
    }, { immediate: true, flush: "sync" }));
}
