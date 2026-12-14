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

    /**
     * The first load's try once signed in: the page load itself, whose reads are the check,
     * answering whether the platform answered it. Nothing was on screen, so nothing is read again after.
     */
    loadFirst: () => Promise<boolean>;

    /** One request to the church's own Rock, answering whether anything answered at all. */
    probe: () => Promise<boolean>;

    /** Whether the browser says it is offline. */
    isBrowserOffline: () => boolean;

    /**
     * Whether the platform has answered the first load, with its sidebar or a refusal of ours the
     * list tells, or its first room; a later outage then keeps what is on screen.
     */
    isAnswered: () => boolean;

    /** Whether the page is shown, the only kind of page that polls. */
    isShown: () => boolean;

    /** The session, whose one wait every try rides and whose refresh is the try once a token is owed. */
    session: Pick<ChatSession, "retryOn" | "tryNow" | "trySoon" | "succeeded" | "owesRefresh" | "refresh">;

    /** The state turned on, its form already decided. */
    onOutage?: () => void;

    /** Chat is reached again after an outage once chat has drawn: everything on screen is read again. */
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

    /** A read of the database was answered: while the state shows, the owner's try comes now. */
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
 * What a place with nothing loaded says while chat cannot reach its server: quietly, with no Try
 * again, since the whole chat's state holds the one.
 */
export const waitingSentence = "This will load when chat is back online.";

/**
 * Whether a place's failure is the whole chat's state's to explain: the state shows and the
 * failure may be the connection. The place then keeps what it holds and says nothing of its own;
 * a failure answered with one of our codes is still the place's.
 *
 * @param error The place's failure, or none.
 * @param state The whole chat's connection state; absent for a part drawn alone, which reaches it.
 *
 * @returns True when the state speaks for the failure.
 */
export function isHeldByConnection(error: ChatError | null | undefined, state: Readonly<ConnectionState> | null | undefined): boolean {
    return !!error && !!state && state.cause !== "ok" && isConnectionCause(error);
}

/** The church's own Rock, asked whether it answers at all: the block's own bundle, which every Rock carrying the block serves. */
const probePath = "/Obsidian/Blocks/Communication/Chat/chatShell.obs.js";

/** How long the probe waits for any answer. An estimate. */
export const probeTimeoutMs = 5_000;

/**
 * Asks the church's own Rock whether it answers at all, to tell the person being offline from
 * trouble on our side. Any HTTP answer, a 404 included, means the network reached it; only no
 * answer means offline. Never from a cache, so a cached copy cannot answer for a dead network,
 * though a site-wide service worker of the church's theme still could.
 *
 * @param fetch The fetch to use.
 *
 * @returns True when anything answered.
 */
export async function probeRock(fetch: (url: string, init: RequestInit) => Promise<Response>): Promise<boolean> {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), probeTimeoutMs);
    try {
        await fetch(probePath, { method: "HEAD", cache: "no-store", signal: controller.signal });
        return true;
    }
    catch {
        return false;
    }
    finally {
        clearTimeout(timer);
    }
}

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
    // The first load: whether its start is still signing in, the start's failed tries, and the
    // 10 s timer that shows the state if nothing is drawn by then.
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
     * The state turns on once its cause is known, so it never begins saying chat is fine while the
     * places it speaks for are already failing; then the owner's tries begin on the session's wait.
     * The first load's start makes its own tries.
     *
     * @param probing The probe asked beside the check that failed, or null to ask one now.
     */
    async function turnOn(probing: Promise<boolean> | null): Promise<void> {
        stopPoll();
        const cause = await causeOf(probing);
        // recovered or stopped while the probe was out
        if (isStopped || !isOutage) {
            return;
        }
        state.isFirstLoad = !dependencies.isAnswered();
        dependencies.onOutage?.();
        state.cause = cause;
        if (!isStarting) {
            session.retryOn(attempt);
        }
    }

    /**
     * Offline when the browser says so, before or after the probe, or nothing answers the probe;
     * otherwise our side.
     *
     * @param probing The probe already asked, or null to ask one now.
     */
    async function causeOf(probing: Promise<boolean> | null): Promise<ConnectionCause> {
        if (dependencies.isBrowserOffline()) {
            return "offline";
        }
        const isReached = await (probing ?? dependencies.probe());
        return isReached && !dependencies.isBrowserOffline() ? "ourSide" : "offline";
    }

    // Set from the moment the state is decided on until recovery, so a probe that answers after
    // recovery does not turn it back on; and set once the network came back, until the next try
    // asks the probe again.
    let isOutage = false;
    let isCauseOwed = false;
    // Counts the browser's offline events, so a try asked before the latest one is known stale.
    let offlines = 0;

    /**
     * Turns the state on once, whatever asked.
     *
     * @param probing The probe asked beside the check that failed, or null to ask one now.
     */
    function beginOutage(probing: Promise<boolean> | null = null): void {
        if (isOutage || isStopped) {
            return;
        }
        isOutage = true;
        void turnOn(probing);
    }

    /**
     * One try: the token refresh first when one is owed, then the check; handed back to the wait
     * while it fails. One that finds a failure's check out steps aside, and that check hands it back.
     */
    async function attempt(): Promise<void> {
        if (!isOutage || isChecking || isStopped) {
            return;
        }
        isChecking = true;
        state.isTrying = true;
        const isFirstLoad = state.isFirstLoad;
        const offlinesAtAsk = offlines;
        let isReached = false;
        let probing: Promise<ConnectionCause> | null = null;
        try {
            const trying = (async (): Promise<boolean> => (!session.owesRefresh() || await session.refresh("retry")) && await (isFirstLoad ? dependencies.loadFirst() : dependencies.check()))();
            // Once the network came back the cause is owed, asked beside this try and read only if
            // it fails: Rock answering says the network is back, not that chat is.
            if (isCauseOwed) {
                isCauseOwed = false;
                probing = causeOf(null);
            }
            isReached = await trying;
        }
        finally {
            isChecking = false;
            state.isTrying = false;
        }
        if (!isOutage || isStopped) {
            return;
        }
        // A read asked before the browser said it went offline speaks for a network that is gone.
        if (isReached && offlinesAtAsk === offlines) {
            recover(isFirstLoad);
            return;
        }
        if (probing !== null && !isReached) {
            const cause = await probing;
            if (!isOutage || isStopped) {
                return;
            }
            state.cause = cause;
        }
        session.retryOn(attempt);
    }

    /**
     * Chat is reached again: the state closes and everything on screen is read again, unless the
     * first load is what recovered, whose page load reads everything for the first time. A stopped
     * owner recovers nothing, so a late answer reads nothing for a shell that is gone.
     */
    function recover(isFirstLoad = false): void {
        if (!isOutage || isStopped) {
            return;
        }
        isOutage = false;
        state.cause = "ok";
        state.isFirstLoad = false;
        session.succeeded();
        if (!isFirstLoad) {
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
            const checking = dependencies.check();
            // Asked beside the check, so a failed check knows its cause at once; its answer is
            // read only then. One request to Rock per noted failure, which is rare.
            const probing = dependencies.isBrowserOffline() ? null : dependencies.probe();
            void checking
                .catch(() => false)
                .then(isReached => {
                    isChecking = false;
                    if (isStopped) {
                        return;
                    }
                    // The state turned on while the check was out, so a try that ended meanwhile
                    // stepped aside for it: the try goes back to the wait, whatever the check said,
                    // since a read asked before the outage began cannot end it.
                    if (isOutage) {
                        session.retryOn(attempt);
                    }
                    else if (!isReached) {
                        beginOutage(probing);
                    }
                });
        },

        answered: (): void => {
            // Only the owner's own try ends an outage: a light call answering while a heavier read
            // fails says nothing of that read, and ending on it would flap the state. The answer
            // brings the try forward; a try out settles itself, and the start makes its own tries.
            if (!isOutage || isChecking || isStarting || isStopped) {
                return;
            }
            session.tryNow();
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
            offlines++;
            if (isOutage) {
                state.cause = "offline";
                return;
            }
            isOutage = true;
            stopPoll();
            state.isFirstLoad = !dependencies.isAnswered();
            dependencies.onOutage?.();
            state.cause = "offline";
            if (!isStarting) {
                session.retryOn(attempt);
            }
        },

        cameOnline: (): void => {
            if (!isOutage || isStopped) {
                return;
            }
            // The state keeps its words until the try decides; that try asks the probe beside it.
            isCauseOwed = true;
            // within a second, not at once: a church's devices all hear the network come back
            session.trySoon();
        },

        starting: (): void => {
            isStarting = true;
            startFailures = 0;
            // Ten seconds with the first load unanswered shows the state, whether the start or the
            // first read is the one still waiting.
            startTimer = setTimeout(() => {
                startTimer = null;
                if (!dependencies.isAnswered()) {
                    beginOutage();
                }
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
            recover(true);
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
