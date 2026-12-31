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
// The one listener for a right-click and the menu key: which asks are chat's menu and which stay the
// browser's own, a link's, a text box's and selected words' among them.
import { mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, h, ref } from "vue";
import { ContextMenuOptions, MenuPlace, useContextMenu } from "../../../../../src/Communication/Chat/ChatShell/ui/contextMenu.partial";

let wrapper: VueWrapper | null = null;
let asked: MenuPlace[] = [];

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    asked = [];
    document.getSelection()?.removeAllRanges();
});

/** Draws one owner holding words, a link and the boxes a person types in. */
function draw(options: Partial<ContextMenuOptions> = {}): void {
    wrapper = mount(defineComponent(() => {
        const root = ref<HTMLElement>();
        useContextMenu(root, { ownerOf: target => target.closest<HTMLElement>("[data-owner]"), onAsk: place => asked.push(place), ...options });
        return () => h("div", { ref: root }, [
            h("div", { "data-owner": "" }, [
                h("p", { id: "words" }, "Rehearsal moved to seven"),
                h("p", { id: "other" }, "See you there"),
                h("a", { id: "link", href: "https://example.org" }, "example.org"),
                h("textarea", { id: "box" }),
                h("div", { id: "editable", contenteditable: "true" }, "typing")
            ]),
            h("p", { id: "outside" }, "nobody's")
        ]);
    }), { attachTo: document.body });
}

function at(id: string): HTMLElement {
    return document.getElementById(id) as HTMLElement;
}

/** A right-click as a browser sends it: the press, then on a Mac the word selected, then the ask. */
function rightClick(target: HTMLElement, isWordSelected = false): MouseEvent {
    target.dispatchEvent(new MouseEvent("pointerdown", { bubbles: true, button: 2 }));
    if (isWordSelected) {
        select(target);
    }
    const event = new MouseEvent("contextmenu", { bubbles: true, cancelable: true, button: 2, clientX: 40, clientY: 60 });
    target.dispatchEvent(event);
    return event;
}

function select(target: HTMLElement): void {
    document.getSelection()?.selectAllChildren(target);
}

test("a right-click asks for the owner's menu where the pointer is, and holds the browser's off", () => {
    draw();

    const event = rightClick(at("words"));

    expect(event.defaultPrevented).toBe(true);
    expect(asked).toEqual([{ owner: document.querySelector("[data-owner]"), point: { x: 40, y: 60 } }]);
});

test("the menu key asks for it beside its owner", () => {
    draw();

    at("words").dispatchEvent(new MouseEvent("contextmenu", { bubbles: true, cancelable: true, button: 0, clientX: 1, clientY: 1 }));

    expect(asked).toEqual([{ owner: document.querySelector("[data-owner]"), point: null }]);
});

test.each(["link", "box", "editable", "outside"])("the browser keeps its own menu on #%s", id => {
    draw();

    expect(rightClick(at(id)).defaultPrevented).toBe(false);
    expect(asked).toEqual([]);
});

test("an owner that is itself a link has chat's menu", () => {
    draw({ isLink: true, ownerOf: target => target.closest<HTMLElement>("a") });

    expect(rightClick(at("link")).defaultPrevented).toBe(true);
    expect(asked).toHaveLength(1);
});

test("words the person selected keep the browser's menu, and other words beside them do not", () => {
    draw();
    select(at("words"));

    expect(rightClick(at("words")).defaultPrevented).toBe(false);
    expect(document.getSelection()?.toString()).toBe("Rehearsal moved to seven");

    expect(rightClick(at("other")).defaultPrevented).toBe(true);
});

test("the word a Mac selects under a right-click is not the person's, and goes", () => {
    draw();

    expect(rightClick(at("words"), true).defaultPrevented).toBe(true);
    expect(document.getSelection()?.isCollapsed ?? true).toBe(true);
});

test("an ask an inner owner has answered is left alone", () => {
    draw();
    at("words").addEventListener("contextmenu", event => event.preventDefault());

    rightClick(at("words"));

    expect(asked).toEqual([]);
});
