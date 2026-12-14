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
// The one owner of whether chat can reach its server. Every call's failure that may be the
// connection comes here, from every call path; no panel decides it for itself. One failure is not
// an outage: the owner checks with one sidebar read, and a blip that check heals shows nothing and
// stays the failing place's. A failed check turns on one state for the whole chat, offline or
// trouble on our side, told apart by one probe of the church's own Rock, and the owner tries again
// on the session's wait, the page's one retry clock, until a read is answered. While only the live
// connection is down, a shown page polls, since nothing arrives live.
import { reactive } from "vue";
import { isConnectionCause } from "./errors.partial";
import type { ChatSession } from "./composables/useSession.partial";
import { ChatError } from "./types.partial";

/** Whether chat reaches its server: yes, no because the person is offline, or no on our side. */
export type ConnectionCause = "ok" | "offline" | "ourSide";

/** The whole chat's connection state, as every place reads it. */
export type ConnectionState = {
    cause: ConnectionCause;

    /** True while chat has never loaded, so the state is drawn centred in place of the chat. */
    isFirstLoad: boolean;

    /** True while one of the owner's tries is out. */
    isTrying: boolean;
};

/** What the owner reaches outside itself. */
export type ConnectionDependencies = {
    /** The check: one sidebar read, answering whether it was answered. */
    check: () => Promise<boolean>;

    /** One request to the church's own Rock, answering whether anything answered at all. */
    probe: () => Promise<boolean>;

    /** Whether the browser says it is offline. */
    isBrowserOffline: () => boolean;

    /** Whether chat has drawn its sidebar once, so a later outage keeps what is loaded on screen. */
    isLoaded: () => boolean;

    /** Whether the page is shown, the only kind of page that polls. */
    isShown: () => boolean;

    /** The session, whose one wait every try rides and whose refresh is the try once a token is owed. */
    session: Pick<ChatSession, "retryOn" | "tryNow" | "succeeded" | "owesRefresh" | "refresh">;

    /** Chat is reached again after an outage: everything on screen is read again. */
    onRecovered: () => void;

    /** The poll's read of the open room's newer messages. */
    pollRoom: () => void;

    /** The poll's read of the sidebar. */
    pollSidebar: () => void;

    /** A number from 0 up to 1, for the poll's spread. */
    random: () => number;
};

/** The owner, as the shell holds it. */
export type Connection = {
    /** The whole chat's state; reactive, so every place that reads it redraws. */
    state: ConnectionState;

    /** A call failed: one whose cause may be the connection starts the check. */
    note: (error: ChatError) => void;

    /** A read of the database was answered: while the state shows, chat is reached again. */
    answered: () => void;

    /** The person's Try again: one try now, unless one is out or the platform's wait still holds. */
    retry: () => void;

    /** The browser said it went offline. */
    wentOffline: () => void;

    /** The browser said it is back online. */
    cameOnline: () => void;

    /** The first load's start began. */
    starting: () => void;

    /** A try of the first load's start failed in a way that may pass. */
    startFailed: () => void;

    /** The first load's start signed in. */
    started: () => void;

    /** The personal topic or the open room lost its live connection. */
    liveDown: () => void;

    /** The live connection joined again. */
    liveUp: () => void;

    /** Stops every timer; nothing is tried after this. */
    stop: () => void;
};

/**
 * How long the first load's start waits unanswered before the state shows, an estimate: a start
 * that needs one more try passes inside it and says nothing.
 */
export const firstLoadWaitMs = 10_000;

/**
 * When a poll first reads after the live connection dropped, a random point in this range, an
 * estimate: a Realtime restart drops every page at once, and a fixed wait would have the fleet
 * read in the same second.
 */
export const pollFirstMs = { min: 20_000, max: 35_000 };

/** How often the poll reads the open room's newer messages, a random point in this range. An estimate. */
export const pollRoomMs = { min: 12_000, max: 15_000 };

/** How often the poll reads the sidebar, a random point in this range. An estimate. */
export const pollSidebarMs = { min: 48_000, max: 60_000 };

/**
 * Creates the connection owner.
 *
 * @param dependencies What the owner reaches outside itself.
 *
 * @returns The owner.
 */
export function createConnection(dependencies: ConnectionDependencies): Connection {
    const { session } = dependencies;
    const state = reactive<ConnectionState>({ cause: "ok", isFirstLoad: false, isTrying: false });

    // Set while a check or a try is out, so at most one is.
    let isChecking = false;
    // The first load's start: whether it is still signing in, its failed tries, and its 10 s timer.
    let isStarting = false;
    let startFailures = 0;
    let startTimer: ReturnType<typeof setTimeout> | null = null;
    // The poll's two timers while the live connection is down.
    let isLiveDown = false;
    let roomTimer: ReturnType<typeof setTimeout> | null = null;
    let sidebarTimer: ReturnType<typeof setTimeout> | null = null;
    let isStopped = false;

    /** A wait drawn at a random point of a range. */
    function within(range: { min: number, max: number }): number {
        return range.min + dependencies.random() * (range.max - range.min);
    }

    /**
     * The state turns on: told apart by one probe of the church's own Rock, unless the browser
     * already says it is offline; then the owner's tries begin on the session's wait. The first
     * load's start makes its own tries.
     */
    async function turnOn(): Promise<void> {
        stopPoll();
        state.isFirstLoad = !dependencies.isLoaded();
        const deciding = decideCause();
        if (!isStarting) {
            session.retryOn(attempt);
        }
        await deciding;
    }

    /** Offline when the browser says so or nothing answers the probe; otherwise our side. */
    async function decideCause(): Promise<void> {
        if (dependencies.isBrowserOffline()) {
            state.cause = "offline";
            return;
        }
        const isReached = await dependencies.probe();
        // recovered while the probe was out
        if (isStopped || !isOutage) {
            return;
        }
        state.cause = isReached ? "ourSide" : "offline";
    }

    // Set from the moment the state is decided on until recovery, so a probe that answers after
    // recovery does not turn it back on.
    let isOutage = false;

    /** Turns the state on once, whatever asked. */
    function beginOutage(): void {
        if (isOutage || isStopped) {
            return;
        }
        isOutage = true;
        void turnOn();
    }

    /** One try: the token refresh first when one is owed, then the check; handed back to the wait while it fails. */
    async function attempt(): Promise<void> {
        if (!isOutage || isChecking || isStopped) {
            return;
        }
        isChecking = true;
        state.isTrying = true;
        let isReached = false;
        try {
            isReached = (!session.owesRefresh() || await session.refresh("retry")) && await dependencies.check();
        }
        finally {
            isChecking = false;
            state.isTrying = false;
        }
        if (!isOutage || isStopped) {
            return;
        }
        if (isReached) {
            recover();
            return;
        }
        session.retryOn(attempt);
    }

    /** Chat is reached again: the state closes and everything on screen is read again. */
    function recover(): void {
        if (!isOutage) {
            return;
        }
        const wasLoaded = !state.isFirstLoad;
        isOutage = false;
        state.cause = "ok";
        state.isFirstLoad = false;
        session.succeeded();
        if (wasLoaded) {
            dependencies.onRecovered();
        }
        if (isLiveDown) {
            startPoll();
        }
    }

    /** The first load's state, at the start's second failed try or its 10 s. */
    function firstLoadFailed(): void {
        if (isStarting) {
            beginOutage();
        }
    }

    /** Polls while only the live connection is down, on a shown page, until it joins again. */
    function startPoll(): void {
        stopPoll();
        roomTimer = setTimeout(() => {
            roomTimer = null;
            pollRoom();
            pollSidebar();
        }, within(pollFirstMs));
    }

    /** One read of the open room, then the next one's wait. */
    function pollRoom(): void {
        if (dependencies.isShown() && !isOutage) {
            dependencies.pollRoom();
        }
        roomTimer = setTimeout(pollRoom, within(pollRoomMs));
    }

    /** One read of the sidebar, then the next one's wait. */
    function pollSidebar(): void {
        if (dependencies.isShown() && !isOutage) {
            dependencies.pollSidebar();
        }
        sidebarTimer = setTimeout(pollSidebar, within(pollSidebarMs));
    }

    /** Stops the poll's timers. */
    function stopPoll(): void {
        if (roomTimer !== null) {
            clearTimeout(roomTimer);
            roomTimer = null;
        }
        if (sidebarTimer !== null) {
            clearTimeout(sidebarTimer);
            sidebarTimer = null;
        }
    }

    return {
        state,

        note: (error: ChatError): void => {
            if (isStopped || isOutage || isChecking || isStarting || !isConnectionCause(error)) {
                return;
            }
            isChecking = true;
            void dependencies.check()
                .catch(() => false)
                .then(isReached => {
                    isChecking = false;
                    if (!isReached) {
                        beginOutage();
                    }
                });
        },

        answered: (): void => {
            recover();
        },

        retry: (): void => {
            if (!isChecking) {
                session.tryNow();
            }
        },

        wentOffline: (): void => {
            if (isStopped) {
                return;
            }
            if (isOutage) {
                state.cause = "offline";
                return;
            }
            isOutage = true;
            stopPoll();
            state.isFirstLoad = !dependencies.isLoaded();
            state.cause = "offline";
            if (!isStarting) {
                session.retryOn(attempt);
            }
        },

        cameOnline: (): void => {
            if (!isOutage || isStopped) {
                return;
            }
            void decideCause();
            session.tryNow();
        },

        starting: (): void => {
            isStarting = true;
            startFailures = 0;
            startTimer = setTimeout(() => {
                startTimer = null;
                firstLoadFailed();
            }, firstLoadWaitMs);
        },

        startFailed: (): void => {
            startFailures++;
            if (startFailures >= 2) {
                firstLoadFailed();
            }
        },

        started: (): void => {
            isStarting = false;
            if (startTimer !== null) {
                clearTimeout(startTimer);
                startTimer = null;
            }
            recover();
        },

        liveDown: (): void => {
            if (isLiveDown || isStopped) {
                return;
            }
            isLiveDown = true;
            if (!isOutage) {
                startPoll();
            }
        },

        liveUp: (): void => {
            isLiveDown = false;
            stopPoll();
        },

        stop: (): void => {
            isStopped = true;
            stopPoll();
            if (startTimer !== null) {
                clearTimeout(startTimer);
                startTimer = null;
            }
        }
    };
}
