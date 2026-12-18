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
// Marking messages seen, the one way: a row counts as seen once any of it is on screen in a page
// the reader is looking at, each row is watched once however often the list redraws, and a
// browser with no observer marks nothing rather than failing. The feed and the thread drawer each
// kept a copy, and only one of them survived a browser with no observer.
import { mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, h, nextTick, ref } from "vue";
import { SeenObserver, useSeenObserver } from "../../../../../src/Communication/Chat/ChatShell/composables/useSeenObserver.partial";

const observers: FakeObserver[] = [];

class FakeObserver {
    public watched: Element[] = [];
    public isDisconnected = false;
    constructor(public callback: IntersectionObserverCallback, public options?: IntersectionObserverInit) {
        observers.push(this);
    }
    observe(element: Element): void {
        this.watched.push(element);
    }
    unobserve(): void { /* not used */ }
    disconnect(): void {
        this.isDisconnected = true;
    }
    see(target: Element, isIntersecting = true): void {
        this.callback([{ target, isIntersecting } as IntersectionObserverEntry], this as unknown as IntersectionObserver);
    }
}

async function settle(): Promise<void> {
    await nextTick();
    await nextTick();
}

describe("marking messages seen", () => {
    let wrapper: VueWrapper | null = null;
    let seen: SeenObserver;
    const original = window.IntersectionObserver;
    const onSeen = jest.fn();
    // whether the list is covered by another pane, as a full view or a phone's list covers the conversation
    const isHidden = ref(false);

    beforeEach(() => {
        isHidden.value = false;
        observers.length = 0;
        onSeen.mockReset();
        window.IntersectionObserver = FakeObserver as unknown as typeof IntersectionObserver;
        Object.defineProperty(document, "visibilityState", { value: "visible", configurable: true });
    });

    afterEach(() => {
        wrapper?.unmount();
        wrapper = null;
        window.IntersectionObserver = original;
    });

    function feed(): HTMLElement {
        const Feed = defineComponent({
            setup() {
                const scroller = ref<HTMLElement>();
                seen = useSeenObserver(() => scroller.value ?? null, onSeen, () => isHidden.value);
                return () => h("div", { ref: scroller, "data-testid": "scroller" }, [1, 2].map(id => h("div", { "data-message-id": id }, `message ${id}`)));
            }
        });
        wrapper = mount(Feed, { attachTo: document.body });
        return wrapper.element as HTMLElement;
    }

    it("watches within the list's own scroller", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        expect(observers[0].options?.root).toBe(scroller);
    });

    it("says a row is seen once any of it is on screen", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        const row = scroller.querySelector("[data-message-id='2']") as HTMLElement;
        observers[0].see(row);
        expect(onSeen).toHaveBeenCalledWith(row);
    });

    it("says nothing for a row on screen in a page the reader is not looking at", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        Object.defineProperty(document, "visibilityState", { value: "hidden", configurable: true });
        observers[0].see(scroller.querySelector("[data-message-id='1']") as HTMLElement);
        expect(onSeen).not.toHaveBeenCalled();
    });

    it("says nothing for a row leaving the screen", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        observers[0].see(scroller.querySelector("[data-message-id='1']") as HTMLElement, false);
        expect(onSeen).not.toHaveBeenCalled();
    });

    // A list behind another pane, a full view or the welcome guide, is laid out and meets its own
    // scroller, so nothing on it counts until it is uncovered; then what is in front tells itself.
    it("says nothing for a row behind another pane, and tells the rows on screen once uncovered", async () => {
        isHidden.value = true;
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        const row = scroller.querySelector("[data-message-id='2']") as HTMLElement;
        observers[0].see(row);
        expect(onSeen).not.toHaveBeenCalled();

        isHidden.value = false;
        await settle();
        expect(onSeen.mock.calls).toEqual([[row]]);
    });

    it("watches each row once, however often the list asks", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        seen.observeAll(scroller, "[data-message-id]");
        expect(observers[0].watched).toHaveLength(2);
    });

    // A row is told once, as it comes into view; a reader whose reads went unsaved for a while, a
    // visit held at a mark unread, asks again for what is on screen now.
    it("tells again, when asked, the rows on screen now, and none that left it or left the list", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        const first = scroller.querySelector("[data-message-id='1']") as HTMLElement;
        const second = scroller.querySelector("[data-message-id='2']") as HTMLElement;
        observers[0].see(first);
        observers[0].see(second);
        observers[0].see(first, false);
        onSeen.mockReset();

        seen.reportInView();
        expect(onSeen.mock.calls).toEqual([[second]]);

        second.remove();
        onSeen.mockReset();
        seen.reportInView();
        expect(onSeen).not.toHaveBeenCalled();
    });

    // A row that came on screen while the page was hidden was told nothing, and the observer says
    // nothing more of a row that has not moved; the page shown again tells it then.
    it("tells a row that came on screen while the page was hidden once the page is shown again", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        Object.defineProperty(document, "visibilityState", { value: "hidden", configurable: true });
        const row = scroller.querySelector("[data-message-id='2']") as HTMLElement;
        observers[0].see(row);
        expect(onSeen).not.toHaveBeenCalled();

        Object.defineProperty(document, "visibilityState", { value: "visible", configurable: true });
        document.dispatchEvent(new Event("visibilitychange"));

        expect(onSeen.mock.calls).toEqual([[row]]);

        // and no more once the list is gone
        wrapper?.unmount();
        wrapper = null;
        onSeen.mockReset();
        document.dispatchEvent(new Event("visibilitychange"));
        expect(onSeen).not.toHaveBeenCalled();
    });

    // A list laid out under another pane, as a conversation under Browse channels, New message or a
    // phone's list or thread, still meets its own scroller, but nothing in it is in front of the
    // reader; uncovered, the rows on screen are told then.
    it("tells nothing of a row on screen while the list is covered, and tells it once uncovered", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        isHidden.value = true;
        await settle();
        const row = scroller.querySelector("[data-message-id='2']") as HTMLElement;
        observers[0].see(row);
        seen.reportInView();
        document.dispatchEvent(new Event("visibilitychange"));
        expect(onSeen).not.toHaveBeenCalled();

        isHidden.value = false;
        await settle();

        expect(onSeen.mock.calls).toEqual([[row]]);
    });

    it("tells nothing again in a page the reader is not looking at", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        observers[0].see(scroller.querySelector("[data-message-id='1']") as HTMLElement);
        onSeen.mockReset();
        Object.defineProperty(document, "visibilityState", { value: "hidden", configurable: true });

        seen.reportInView();

        expect(onSeen).not.toHaveBeenCalled();
    });

    it("stops with the list", async () => {
        const scroller = feed();
        await settle();
        seen.observeAll(scroller, "[data-message-id]");
        wrapper?.unmount();
        wrapper = null;
        expect(observers[0].isDisconnected).toBe(true);
    });

    it("marks nothing, and throws nothing, in a browser with no observer", async () => {
        window.IntersectionObserver = undefined as unknown as typeof IntersectionObserver;
        const scroller = feed();
        await settle();
        expect(() => seen.observeAll(scroller, "[data-message-id]")).not.toThrow();
    });
});
