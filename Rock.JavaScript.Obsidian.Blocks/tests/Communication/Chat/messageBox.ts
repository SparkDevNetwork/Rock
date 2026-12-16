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
// A person's hands on chat's message box, for specs that mount it. jsdom has no keyboard and no
// layout, so typing is handed to the box's own editor as the change a browser's typing becomes
// there, and goes through every rule it would. What only a real keyboard can show, an input method
// or a phone's own edits, is tested in a browser.
import { EditorView } from "@Obsidian/Libs/codemirror";

function viewOf(box: Element): EditorView {
    const view = EditorView.findFromDOM(box as HTMLElement);
    if (!view) {
        throw new Error("No message box here");
    }
    return view;
}

/** Puts the caret at an offset in the wire text, or selects from one to another. */
export function selectText(box: Element, from: number, to = from): void {
    viewOf(box).dispatch({ selection: { anchor: from, head: to }, userEvent: "select" });
}

/** Puts the caret after the last of the words, as the key that goes there does. */
export function caretToEnd(box: Element): void {
    box.dispatchEvent(new KeyboardEvent("keydown", { key: "End", ctrlKey: true, bubbles: true, cancelable: true }));
}

/** The wire text that is selected. */
export function selectedText(box: Element): string {
    const { state } = viewOf(box);
    return state.sliceDoc(state.selection.main.from, state.selection.main.to);
}

/** Where the caret is in the wire text. */
export function caretOf(box: Element): number {
    return viewOf(box).state.selection.main.head;
}

/** Types at the caret, or over what is selected, a letter at a time. */
export function typeText(box: Element, text: string): void {
    for (const letter of Array.from(text)) {
        typeWhole(box, letter);
    }
}

/** Types words over all the box holds, which leaves the caret after them. */
export function typeOver(box: Element, text: string): void {
    const view = viewOf(box);
    view.dispatch({
        changes: { from: 0, to: view.state.doc.length, insert: text },
        selection: { anchor: text.length },
        userEvent: "input.type"
    });
}

/** Types words in one go, as a keyboard's suggestion goes in. */
export function typeWhole(box: Element, text: string): void {
    const view = viewOf(box);
    const { from, to } = view.state.selection.main;
    view.dispatch({ changes: { from, to, insert: text }, selection: { anchor: from + text.length }, userEvent: "input.type" });
}
