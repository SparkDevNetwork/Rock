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
// A page left open for days takes up the church's newer chat code by itself: only while nobody is
// at it, only where nothing would be lost, once for one code, and at the place it was left.
import { mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, h } from "vue";
import { LeftPlace, takeLeftPlace, usePageUpdate } from "../../../../../src/Communication/Chat/ChatShell/composables/usePageUpdate.partial";

const codeUrl = "https://church.example/Obsidian/Blocks/Communication/Chat/chatShell.obs.js?v=1";
const minute = 60_000;
const place: Omit<LeftPlace, "touchedAt"> = { personAliasGuid: "ada", channelId: "c1", rootId: null, messageId: null, panel: null, isListInFront: false };

/** What the church's server holds, which a test changes as an update would. */
let served: { code: string, isPageUp: boolean, type: string };
let asked: string[];
let left: typeof place | null;
let reload: jest.Mock;
let wrapper: VueWrapper | null;
let visibility: "visible" | "hidden";

function answer(text: string, type: string, status = 200): Response {
    return { ok: status === 200, status, redirected: false, headers: { get: () => type }, text: async () => text } as unknown as Response;
}

function open(): void {
    wrapper = mount(defineComponent({
        setup: () => {
            usePageUpdate({ leave: () => left, reload });
            return () => h("div");
        }
    }));
}

function setTab(next: "visible" | "hidden"): void {
    visibility = next;
    document.dispatchEvent(new Event("visibilitychange"));
}

async function wait(ms: number): Promise<void> {
    await jest.advanceTimersByTimeAsync(ms);
}

beforeEach(() => {
    jest.useFakeTimers();
    sessionStorage.clear();
    served = { code: "one", isPageUp: true, type: "application/javascript" };
    asked = [];
    left = place;
    reload = jest.fn();
    visibility = "visible";
    Object.defineProperty(document, "visibilityState", { get: () => visibility, configurable: true });
    Object.defineProperty(performance, "getEntriesByType", { value: () => [{ name: "https://church.example/a.js" }, { name: codeUrl }], configurable: true });
    global.fetch = jest.fn(async (url: string, options: RequestInit) => {
        if (url === codeUrl) {
            asked.push(options.cache ?? "");
            return answer(served.code, served.type);
        }
        return answer("Obsidian/Blocks/Communication/Chat/chatShell.obs", "text/html", served.isPageUp ? 200 : 503);
    }) as unknown as typeof fetch;
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    delete (document as { visibilityState?: string }).visibilityState;
    delete (performance as unknown as { getEntriesByType?: unknown }).getEntriesByType;
    jest.useRealTimers();
});

describe("a page left open", () => {
    test("asks about every half hour, and never loads again while the code is the same", async () => {
        open();
        setTab("hidden");
        await wait(4 * 60 * minute);

        expect(asked[0]).toBe("force-cache");
        expect(asked.slice(1).every(cache => cache === "no-cache")).toBe(true);
        expect(asked.length - 1).toBeGreaterThanOrEqual(6);
        expect(asked.length - 1).toBeLessThanOrEqual(9);
        expect(reload).not.toHaveBeenCalled();
    });

    test("loads newer code once, out of sight, and is given its place back once, for the same person", async () => {
        open();
        await wait(5 * minute);
        window.dispatchEvent(new Event("keydown"));
        const touchedAt = Date.now();
        served.code = "two";
        setTab("hidden");
        await wait(36 * minute);

        expect(reload).toHaveBeenCalledTimes(1);
        const kept = sessionStorage.getItem("rock-chat:left-place") ?? "";
        expect(takeLeftPlace("ada")).toEqual({ ...place, touchedAt });
        expect(takeLeftPlace("ada")).toBeNull();
        sessionStorage.setItem("rock-chat:left-place", kept);
        expect(takeLeftPlace("ben")).toBeNull();
    });

    test("waits while somebody is at it, and for as long as something would be lost", async () => {
        open();
        await wait(0);
        served.code = "two";
        for (let at = 0; at < 8; at++) {
            await wait(20 * minute);
            window.dispatchEvent(new Event("pointerdown"));
        }
        expect(reload).not.toHaveBeenCalled();

        left = null;
        setTab("hidden");
        await wait(24 * 60 * minute);
        expect(reload).not.toHaveBeenCalled();

        left = place;
        await wait(2 * minute);
        expect(reload).toHaveBeenCalledTimes(1);
    });

    test("in sight with nobody touching it for an hour, loads it too", async () => {
        open();
        await wait(0);
        served.code = "two";
        await wait(59 * minute);
        expect(reload).not.toHaveBeenCalled();
        await wait(2 * minute);
        expect(reload).toHaveBeenCalledTimes(1);
    });

    // A phone stops the page's timers while it is out of sight, which a jump of the clock stands for.
    test("come back to after hours on a phone, loads it at once, unless it is touched first", async () => {
        open();
        await wait(0);
        served.code = "two";
        setTab("hidden");
        jest.setSystemTime(Date.now() + 5 * 60 * minute);
        window.dispatchEvent(new Event("touchstart"));
        setTab("visible");
        await wait(0);
        expect(reload).not.toHaveBeenCalled();

        setTab("hidden");
        jest.setSystemTime(Date.now() + 5 * 60 * minute);
        setTab("visible");
        await wait(0);
        expect(reload).toHaveBeenCalledTimes(1);
    });

    test("stays as it is while Rock does not answer the page, and loads once it does", async () => {
        open();
        await wait(0);
        served.code = "two";
        served.isPageUp = false;
        setTab("hidden");
        await wait(2 * 60 * minute);
        expect(reload).not.toHaveBeenCalled();

        served.isPageUp = true;
        await wait(36 * minute);
        expect(reload).toHaveBeenCalledTimes(1);
    });

    test("takes no error or sign-in page for code", async () => {
        open();
        await wait(0);
        served = { code: "<html>Sign in</html>", isPageUp: true, type: "text/html" };
        setTab("hidden");
        await wait(3 * 60 * minute);
        expect(reload).not.toHaveBeenCalled();
    });

    test("behind two servers, one not updated yet, loads once and not back and forth", async () => {
        open();
        await wait(0);
        served.code = "two";
        setTab("hidden");
        await wait(36 * minute);
        expect(reload).toHaveBeenCalledTimes(1);
        wrapper?.unmount();

        served.code = "one";
        open();
        await wait(0);
        served.code = "two";
        await wait(5 * 60 * minute);
        expect(reload).toHaveBeenCalledTimes(1);
    });
});
