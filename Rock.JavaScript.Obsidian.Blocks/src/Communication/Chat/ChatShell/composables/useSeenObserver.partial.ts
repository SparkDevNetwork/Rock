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

// Marking messages seen, the one way the feed and a thread do it: a row counts as seen once any of
// it is on screen in a page the reader is looking at, and in a list no other pane covers. Beside it, where one mark stands against
// the reader's view, as the feed's New divider tells its unread strip whether to point up or down.

import { onMounted, onScopeDispose, readonly, Ref, ref, watch } from "vue";
import { topIn } from "./useNewestEnd.partial";

/** What a list asks of its seen watch. */
export type SeenObserver = {
    /** Watches every row under the container that matches the selector and is not watched yet. */
    observeAll: (container: HTMLElement, selector: string) => void;

    /**
     * Tells again every watched row on screen now, as the browser last reported it: a row is told
     * once as it comes into view, so a reader whose reads went unsaved for a while, a visit held
     * at a mark unread, asks again for what is in front of them.
     */
    reportInView: () => void;
};

/**
 * Watches a list's rows for being seen. Each row is watched once however often the list redraws,
 * marked data-observed once it is, and the reader's store keeps only the newest it is told of. A
 * browser with no observer marks nothing rather than failing.
 *
 * Called in a component's setup; it stops as the component goes.
 *
 * @param root The list's scroller, which a row must be on screen within.
 * @param onSeen Told of a row on screen.
 * @param isHidden Whether another pane covers the list, as a full view or a phone's list covers the conversation.
 *
 * @returns The watch.
 */
export function useSeenObserver(root: () => HTMLElement | null, onSeen: (element: HTMLElement) => void, isHidden: () => boolean = () => false): SeenObserver {
    let observer: IntersectionObserver | null = null;

    // A list covered by another pane stays laid out, so its rows still meet its own scroller; the
    // browser cannot tell, so the list's holder says, and nothing in it is in front of the reader.
    const isInFront = (): boolean => document.visibilityState === "visible" && !isHidden();

    // The rows on screen as the browser last reported, so they can be told again; a row the list
    // has since dropped is passed over, and the set is let go with the list.
    const inView = new Set<HTMLElement>();

    /** Made on the first rows, when the scroller is drawn to be watched within. */
    function observerFor(): IntersectionObserver | null {
        if (!observer && typeof IntersectionObserver !== "undefined") {
            observer = new IntersectionObserver(entries => {
                for (const entry of entries) {
                    const row = entry.target as HTMLElement;
                    if (entry.isIntersecting) {
                        inView.add(row);
                    }
                    else {
                        inView.delete(row);
                    }

                    if (entry.isIntersecting && isInFront()) {
                        onSeen(row);
                    }
                }
            }, { root: root() });
        }

        return observer;
    }

    /** Tells again the rows on screen once the page is shown, which were told nothing while it was hidden. */
    function reportInView(): void {
        if (!isInFront()) {
            return;
        }

        const list = root();
        for (const row of Array.from(inView)) {
            if (!list?.contains(row)) {
                inView.delete(row);
                continue;
            }

            onSeen(row);
        }
    }

    // A row that came on screen while the page was hidden is told nothing, and the browser says no
    // more of a row that has not moved, so the page shown again tells what is in front of the
    // reader: a tab come back to, a phone woken, is read from what it shows without a scroll.
    document.addEventListener("visibilitychange", reportInView);

    // Likewise a list uncovered tells the rows on screen, which came into view under the cover.
    watch(isHidden, (isNowHidden, wasHidden) => {
        if (wasHidden && !isNowHidden) {
            reportInView();
        }
    });

    onScopeDispose(() => {
        document.removeEventListener("visibilitychange", reportInView);
        observer?.disconnect();
        observer = null;
        inView.clear();
    });

    return {
        observeAll(container: HTMLElement, selector: string): void {
            const watching = observerFor();
            if (!watching) {
                return;
            }

            container.querySelectorAll<HTMLElement>(selector).forEach(element => {
                if (element.dataset.observed !== "true") {
                    element.dataset.observed = "true";
                    watching.observe(element);
                }
            });
        },

        reportInView
    };
}

/** Where one mark stands against the reader's view. */
export type PlaceInView = {
    /** Whether the mark is out of view, as the browser last reported. */
    isOffScreen: Readonly<Ref<boolean>>;

    /** Whether the mark, out of view, is above it rather than below. */
    isAbove: Readonly<Ref<boolean>>;

    /** Watches the mark as it is drawn, in place of the one before; null while none is drawn. */
    watch: (element: Element | null) => void;

    /**
     * Reads where the mark stands now, after a write of the list's own moved the view, so what
     * depends on it changes in the frame the write is drawn rather than when the browser next
     * reports. The browser's report after it says the same.
     */
    read: () => void;

    /** Tells of the mark again if it was last found in view, once what kept it from counting is over. */
    reportInView: () => void;
};

/**
 * Watches one mark for where it stands against the reader's view: in it, above it or below it. A
 * mark drawn before the list is mounted is watched from the mount, when the scroller it is placed
 * against is drawn. A browser with no observer reports the mark in view.
 *
 * Called in a component's setup; it stops as the component goes.
 *
 * @param root The list's scroller, the view the mark is placed against.
 * @param onInView Told each time the mark drawn now is found in view, by the browser or by a read.
 *
 * @returns The mark's place, and how to tell it which element the mark is.
 */
export function usePlaceInView(root: () => HTMLElement | null, onInView?: () => void): PlaceInView {
    const isOffScreen = ref(false);
    const isAbove = ref(false);
    let mark: Element | null = null;
    let observer: IntersectionObserver | null = null;

    // Whether the mark drawn now was last found in view; not before anything has said where it is.
    let isFound = false;

    function find(isInView: boolean): void {
        isFound = isInView;
        if (isInView) {
            onInView?.();
        }
    }

    onMounted(() => {
        if (typeof IntersectionObserver === "undefined") {
            return;
        }

        observer = new IntersectionObserver(entries => {
            for (const entry of entries) {
                isOffScreen.value = !entry.isIntersecting;
                isAbove.value = !!entry.rootBounds && entry.boundingClientRect.bottom < entry.rootBounds.top;
                if (entry.target === mark) {
                    find(entry.isIntersecting);
                }
            }
        }, { root: root() });

        if (mark) {
            observer.observe(mark);
        }
    });

    onScopeDispose(() => {
        observer?.disconnect();
        observer = null;
    });

    return {
        isOffScreen: readonly(isOffScreen),
        isAbove: readonly(isAbove),
        watch(element: Element | null): void {
            if (element === mark) {
                return;
            }

            if (mark) {
                observer?.unobserve(mark);
            }

            mark = element;
            isFound = false;
            if (element) {
                observer?.observe(element);
            }
        },

        read(): void {
            const view = root();
            if (!view || !(mark instanceof HTMLElement) || !observer) {
                return;
            }

            // Read from layout, as the list places its rows, so no motion in flight moves it; a mark
            // touching the view's edge is in it, as the browser counts it.
            const top = topIn(view, mark) - view.scrollTop;
            isOffScreen.value = top + mark.offsetHeight < 0 || top > view.clientHeight;
            isAbove.value = top + mark.offsetHeight < 0;
            find(!isOffScreen.value);
        },

        reportInView: (): void => find(isFound)
    };
}
