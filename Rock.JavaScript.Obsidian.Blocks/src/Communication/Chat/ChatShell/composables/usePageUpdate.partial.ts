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
// A page left open for days goes on running the chat it was opened with. This notices that the
// church's Rock has a newer one and loads the page again by itself, only while nobody is at it and
// only where nothing would be lost, and the page comes back at the place it was left. The person is
// shown nothing.
//
// The code is told apart by its own words, never by a date or a header: servers behind one address
// may hold the same file under different ones.

import { onBeforeUnmount } from "vue";

/** Where the person was, which the page takes up as it loads again. Ids alone, for this tab alone. */
export type LeftPlace = {
    /** Whose place it is, so nobody else signed in since is taken there. */
    personAliasGuid: string;

    channelId: string;

    /** The thread open beside the conversation; null for none. */
    rootId: number | null;

    /** The first message on screen; null for somebody at the newest. */
    messageId: number | null;

    /** The list open in the column; null for none. */
    panel: string | null;

    /** Whether a phone had the list of conversations in front. */
    isListInFront: boolean;

    /** When the person last did something here, so a page that loads itself never says they are at it. */
    touchedAt: number;
};

/** What the watch asks of the chat it is part of. */
export type PageUpdateDependencies = {
    /** The place to come back to, asked as the page is about to load again; null while it may not, since something would be lost. */
    leave: () => Omit<LeftPlace, "touchedAt"> | null;

    /** Loads the page again; the browser's own where none is given. */
    reload?: () => void;
};

/** How often the church's code is asked for, give or take a sixth, so the pages opened together spread out. */
const checkEveryMs = 30 * 60_000;

/** The least between two asks, so a person going in and out of the tab asks no more often. */
const checkGapMs = 10 * 60_000;

/** How often a page that knows of newer code looks whether it may load it. */
const tryEveryMs = 60_000;

/** How long a page is out of sight before nobody is at it. */
const hiddenMs = 60_000;

/** How long a page in sight goes without a touch before nobody is at it. */
const untouchedMs = 60 * 60_000;

const placeKey = "rock-chat:left-place";
const loadedKey = "rock-chat:loaded-for";

/** The chat's own code in the page's address for it, as the browser loaded it. */
const codePattern = /\/Blocks\/Communication\/Chat\/chatShell\.obs\.js(\?|$)/i;

/** What a person does at a page, which any of these says they are at. */
const touches = ["pointerdown", "keydown", "wheel", "touchstart"] as const;

/** Keeps a value for this tab, and answers whether it is there. A browser that blocks its storage keeps none. */
function keepInTab(key: string, value: string): boolean {
    try {
        sessionStorage.setItem(key, value);
        return sessionStorage.getItem(key) === value;
    }
    catch {
        return false;
    }
}

/** What this tab keeps under a key, or null. */
function keptInTab(key: string): string | null {
    try {
        return sessionStorage.getItem(key);
    }
    catch {
        return null;
    }
}

/**
 * The place this tab was left at as it loaded itself again, taken once, so the next load by the
 * person opens chat as any other does.
 *
 * @param personAliasGuid Who the page is now.
 *
 * @returns The place, or null where there is none or it is somebody else's.
 */
export function takeLeftPlace(personAliasGuid: string): LeftPlace | null {
    const kept = keptInTab(placeKey);
    if (kept === null) {
        return null;
    }

    try {
        sessionStorage.removeItem(placeKey);
        const place = JSON.parse(kept) as LeftPlace;
        return personAliasGuid && place.personAliasGuid === personAliasGuid ? place : null;
    }
    catch {
        return null;
    }
}

/** A short sum of a text, by which two copies of the code are told apart. */
function sumOf(text: string): string {
    let first = 5381;
    let second = 52711;
    for (let at = 0; at < text.length; at++) {
        const code = text.charCodeAt(at);
        first = Math.imul(first, 33) ^ code;
        second = Math.imul(second, 31) ^ code;
    }
    return `${text.length}.${first >>> 0}.${second >>> 0}`;
}

/** The sum of the code at an address, or null where the answer is not code: an error, a sign-in page, no answer. */
async function codeAt(url: string, cache: RequestCache): Promise<string | null> {
    try {
        const response = await fetch(url, { cache, credentials: "same-origin" });
        return response.ok && !response.redirected && /javascript/i.test(response.headers.get("content-type") ?? "")
            ? sumOf(await response.text())
            : null;
    }
    catch {
        return null;
    }
}

/** Whether Rock answers this page's own address now, so loading it again shows chat, not an error or a sign-in page. */
async function doesPageAnswer(): Promise<boolean> {
    try {
        const response = await fetch(window.location.href, { cache: "no-store", credentials: "same-origin" });
        return response.ok && !response.redirected && /chatshell/i.test(await response.text());
    }
    catch {
        return false;
    }
}

/**
 * Watches for newer chat code and loads the page again for it while nobody is at the page. A check
 * that fails is let go: the next one asks again.
 *
 * Called in a component's setup; it stops as the component goes.
 *
 * @param dependencies What the watch asks of the chat.
 */
export function usePageUpdate(dependencies: PageUpdateDependencies): void {
    const reload = dependencies.reload ?? ((): void => window.location.reload());
    const url = typeof performance.getEntriesByType === "function"
        ? performance.getEntriesByType("resource").map(entry => entry.name).find(name => codePattern.test(name))
        : undefined;
    // a page that cannot say which code it runs cannot say that it is old
    if (!url) {
        return;
    }

    /** The code this page runs, as the browser holds it. */
    let running: string | null = null;

    /** The newer code found and not yet loaded; null while this page runs the newest known. */
    let newer: string | null = null;
    let isBusy = false;
    let isStopped = false;
    let checkedAt = Date.now();
    let touchedAt = Date.now();
    let hiddenAt: number | null = document.visibilityState === "hidden" ? Date.now() : null;
    let timer: number | undefined;

    const isAway = (): boolean => hiddenAt !== null && Date.now() - hiddenAt >= hiddenMs || Date.now() - touchedAt >= untouchedMs;

    /** Loads the page again if nobody is at it and nothing would be lost, asked again once Rock has answered. */
    async function tryReload(): Promise<void> {
        if (!isAway() || !dependencies.leave()) {
            return;
        }
        if (!await doesPageAnswer()) {
            // Rock may still be starting on its new version: found again at the next check
            newer = null;
            return;
        }

        const place = !isStopped && isAway() ? dependencies.leave() : null;
        if (place && newer !== null && keepInTab(loadedKey, newer) && keepInTab(placeKey, JSON.stringify({ ...place, touchedAt }))) {
            isStopped = true;
            reload();
        }
    }

    async function check(): Promise<void> {
        checkedAt = Date.now();
        const now = await codeAt(url!, "no-cache");
        // Loaded once for one code: behind two servers, one of them not updated yet, a page would
        // otherwise go back and forth between them.
        if (now !== null && running !== null && now !== running && keptInTab(loadedKey) !== now) {
            newer = now;
        }
    }

    /** One step: a check that is due, then the load it asked for. */
    async function step(isDue: boolean): Promise<void> {
        if (isBusy || isStopped) {
            return;
        }

        isBusy = true;
        window.clearTimeout(timer);
        try {
            if (isDue && newer === null) {
                await check();
            }
            if (newer !== null) {
                await tryReload();
            }
        }
        finally {
            isBusy = false;
            wait();
        }
    }

    function wait(): void {
        if (!isStopped) {
            timer = window.setTimeout(() => void step(true), newer !== null ? tryEveryMs : checkEveryMs * (5 + 2 * Math.random()) / 6);
        }
    }

    // A phone stops a page's timers while it is out of sight, so coming back asks too, and loads
    // the newer code then where the page had not been touched for long.
    function onVisibility(): void {
        hiddenAt = document.visibilityState === "hidden" ? Date.now() : null;
        if (hiddenAt === null) {
            void step(Date.now() - checkedAt >= checkGapMs);
        }
    }

    function onTouch(): void {
        touchedAt = Date.now();
    }

    // from what the browser holds, so the page's start asks the server for nothing
    void codeAt(url, "force-cache").then(code => running = code);
    wait();
    document.addEventListener("visibilitychange", onVisibility);
    touches.forEach(name => window.addEventListener(name, onTouch, { capture: true, passive: true }));

    onBeforeUnmount(() => {
        isStopped = true;
        window.clearTimeout(timer);
        document.removeEventListener("visibilitychange", onVisibility);
        touches.forEach(name => window.removeEventListener(name, onTouch, { capture: true }));
    });
}
