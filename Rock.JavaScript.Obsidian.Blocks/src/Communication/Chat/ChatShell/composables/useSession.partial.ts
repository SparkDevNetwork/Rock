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
// The person's session on the chat platform. Rock signs a short church token after running its
// gates; the platform exchanges it for its own token; the platform token is refreshed the same
// way before it expires, so every refresh passes through Rock's gates again.
//
// Every exchange also answers the platform's settings for this church, which is how a client
// released years ago still learns the service state, the route of the send and its limits: it is
// the one call every client already makes at load and every few minutes.
import { shallowRef } from "vue";
import { closedGateOf, maintenanceSentence, readOnlySentence } from "../errors.partial";
import { computeBackoff } from "../platformCall.partial";
import { ChatError } from "../types.partial";

/* eslint-disable @typescript-eslint/naming-convention */
/**
 * The limits the platform enforces or its pages ask for, the same for every church, which every
 * client and Rock read from the platform rather than holding their own.
 */
export type PlatformLimits = {
    /** The most people a conversation holds besides the one starting it. */
    dm_max_others: number;

    /** The longest name a group conversation carries. */
    dm_name_max_length: number;
    body_max_length: number;
    history_page_size: number;
    member_page_size: number;
    mention_page_size: number;

    /** A page of the threads list. */
    thread_page_size: number;
    directory_page_size: number;
    people_search_size: number;

    /** The largest file a message carries, in bytes. */
    attachment_max_bytes: number;

    /** The most files one message carries. */
    attachment_max_files: number;

    /** How long, in seconds, a person may do nothing before online status reads her Away. */
    presence_idle_seconds: number;

    /** The most highlight words a person keeps. */
    highlight_words_max: number;

    /** The shortest highlight word, in characters after trimming. */
    highlight_word_min_length: number;

    /** The longest highlight word, in characters after trimming. */
    highlight_word_max_length: number;

    /** The most characters a report's note holds. */
    report_note_max_length: number;

    /** The most rooms one Mark all as read names. */
    mark_all_max: number;
};

/** The file types a message may carry, bare, as the platform lists them; empty takes no files. */
export type AttachmentTypes = {
    attachment_types: string[];
};

/** The reasons a report may give, in the platform's order; empty takes no report. */
export type ReportReasons = {
    report_reasons: string[];
};

/** The settings the token exchange answers, every key filled. Names are the platform's own. */
export type ChatSettings = {
    service: { state: string, banner: string | null };
    client: { update_required: boolean };
    /** The send's route, and the database's region, which calls that can be pinned to it are; null for none. */
    routes: { send: string, region: string | null };
    limits: {
        reconnect_base_ms: number, reconnect_cap_ms: number, rejoin_spread_ms: number, catch_up_page: number, catch_up_max: number, problem_reports_per_load: number,
        tally_reports_per_load: number, gap_reorder_ms: number, gap_repair_wait_ms: number, stale_reload_ms: number, list_mend_ms: number,
        typing_interval_ms: number, typing_expiry_ms: number, typing_first_after_ms: number, typing_min_show_ms: number
    } & PlatformLimits & AttachmentTypes & ReportReasons;
    /**
     * Switches by name; gifs is whether the church may search for and send GIFs, typing whether
     * its conversations show who is typing, online whether people's online status is shared, and
     * missed_email whether its missed chat emails go out, each off unless true.
     */
    flags: Record<string, unknown> & { gifs: boolean, typing: boolean, online: boolean, missed_email: boolean };
    push: { web: Record<string, unknown> | null, vapid_key: string | null, prompt: string };
};
/* eslint-enable @typescript-eslint/naming-convention */

/** The service states this client knows; any other is read as normal. */
const serviceStates = ["normal", "degraded", "read_only", "maintenance"];

/** The routes this client can take; any other is read as direct, the route every release has. */
const sendRoutes = ["direct", "edge"];

/** An AWS region's name, as Supabase's x-region header takes it and the exchange checks it, such as us-east-1. */
const regionPattern = /^[a-z]{2}(-[a-z]+)+-\d$/;

/**
 * When the "Turn on notifications" button shows; any other value is read as after a send, the
 * moment a person has shown they mean to use chat.
 */
const pushPrompts = ["off", "offer", "after_send"];

/**
 * The defaults when the platform sends nothing for a key. The reconnect and catch-up figures are
 * estimates, not measurements; the platform can change them without a release.
 */
export const defaultLimits: Omit<ChatSettings["limits"], keyof PlatformLimits | keyof AttachmentTypes | keyof ReportReasons> = {
    reconnect_base_ms: 1000,
    reconnect_cap_ms: 30000,
    // An estimate: how widely a fleet's rejoins are spread after Realtime comes back, the most a
    // first reconnect or a channel's first rejoin waits. It grows with the fleet, so the platform
    // raises it without a release.
    rejoin_spread_ms: 4000,
    catch_up_page: 100,
    catch_up_max: 500,
    // an estimate: enough to name what went wrong on a load without a page that keeps failing flooding the log
    problem_reports_per_load: 10,
    // An estimate: how many tallies (counts of something gone wrong, a gap in what was heard live)
    // a load may send, one for each kind and code counted each time the page is hidden or left.
    // A cap of its own, so a load hidden often while it misses changes never spends the one-off
    // reports' cap.
    tally_reports_per_load: 10,
    // A missed live change: how long a hole in a room's revisions may stay open before it is a gap
    // (Telegram's figure), the longest random wait before its repair (the rejoin's wait), and how
    // long a room may go with nothing confirmed before a gap reloads it rather than repairs it.
    gap_reorder_ms: 500,
    gap_repair_wait_ms: 5000,
    stale_reload_ms: 900000,
    // An estimate: the longest the sidebar list goes unread, which mends a ring lost or a room grown
    // past 100 that only the list carries. The platform can lengthen it if the fleet's reads cost too much.
    list_mend_ms: 270000,
    // A platform without typing's pace sends no typing flag either; these only keep a missing key
    // from becoming a signal on every key.
    typing_interval_ms: 5000,
    typing_expiry_ms: 7500,
    // A message sent within the first wait never shows typing; a typist drawn stays at least the
    // minimum, so a word typed and deleted never blinks.
    typing_first_after_ms: 700,
    typing_min_show_ms: 1000
};

/** The platform's limits by name, read from every exchange's answer. */
const platformLimitKeys: Array<keyof PlatformLimits> = [
    "dm_max_others",
    "dm_name_max_length",
    "body_max_length",
    "history_page_size",
    "member_page_size",
    "mention_page_size",
    "thread_page_size",
    "directory_page_size",
    "people_search_size",
    "attachment_max_bytes",
    "attachment_max_files",
    "presence_idle_seconds",
    "highlight_words_max",
    "highlight_word_min_length",
    "highlight_word_max_length",
    "report_note_max_length",
    "mark_all_max"
];

/** A copy of a list of strings, or empty for anything else, a list holding a non-string included. */
function stringList(value: unknown): string[] {
    return Array.isArray(value) && value.every(item => typeof item === "string") ? [...value as string[]] : [];
}

/** An object's own value for a key, or undefined when the value is not an object. */
function section(value: unknown, key: string): Record<string, unknown> {
    const outer = value && typeof value === "object" ? (value as Record<string, unknown>)[key] : undefined;

    return outer && typeof outer === "object" && !Array.isArray(outer) ? outer as Record<string, unknown> : {};
}

/**
 * Reads the settings the exchange answered. Every key may be missing or of a shape this client
 * does not know, since the platform keeps changing after a release; each falls back to its
 * default on its own, so one bad key never costs the rest.
 *
 * @param raw The settings as the exchange answered them.
 *
 * @returns The settings with every key filled.
 */
export function readSettings(raw: unknown): ChatSettings {
    const service = section(raw, "service");
    const client = section(raw, "client");
    const routes = section(raw, "routes");
    const limits = section(raw, "limits");
    const flags = section(raw, "flags");
    const push = section(raw, "push");
    const web = push.web && typeof push.web === "object" && !Array.isArray(push.web) ? push.web as Record<string, unknown> : null;
    // Firebase needs both, so one without the other is push off
    const hasPush = web !== null && typeof push.vapid_key === "string" && push.vapid_key !== "";

    const limit = (key: keyof typeof defaultLimits): number => {
        const value = limits[key];
        return typeof value === "number" && value > 0 ? value : defaultLimits[key];
    };

    // The platform answers its limits on every exchange and the client keeps no copy of its own,
    // so one missing reads as 0 and what needs it is refused rather than guessed at.
    const platformLimits = Object.fromEntries(platformLimitKeys.map(key => {
        const value = limits[key];
        return [key, typeof value === "number" && Number.isInteger(value) && value > 0 ? value : 0];
    })) as PlatformLimits;

    return {
        service: {
            state: typeof service.state === "string" && serviceStates.includes(service.state) ? service.state : "normal",
            banner: typeof service.banner === "string" ? service.banner : null
        },
        client: { update_required: client.update_required === true },
        routes: {
            send: typeof routes.send === "string" && sendRoutes.includes(routes.send) ? routes.send : "direct",
            region: typeof routes.region === "string" && regionPattern.test(routes.region) ? routes.region : null
        },
        limits: {
            reconnect_base_ms: limit("reconnect_base_ms"),
            reconnect_cap_ms: limit("reconnect_cap_ms"),
            rejoin_spread_ms: limit("rejoin_spread_ms"),
            // history serves 1 to 100 messages a page and refuses anything else, so a setting
            // outside that would fail every catch-up
            catch_up_page: Math.min(100, Math.max(1, Math.round(limit("catch_up_page")))),
            catch_up_max: limit("catch_up_max"),
            problem_reports_per_load: limit("problem_reports_per_load"),
            tally_reports_per_load: limit("tally_reports_per_load"),
            gap_reorder_ms: limit("gap_reorder_ms"),
            gap_repair_wait_ms: limit("gap_repair_wait_ms"),
            stale_reload_ms: limit("stale_reload_ms"),
            // the platform may only lengthen it: a shorter wait, as one sent in seconds, would have
            // every client read its list back to back
            list_mend_ms: Math.max(defaultLimits.list_mend_ms, limit("list_mend_ms")),
            typing_interval_ms: limit("typing_interval_ms"),
            typing_expiry_ms: limit("typing_expiry_ms"),
            typing_first_after_ms: limit("typing_first_after_ms"),
            typing_min_show_ms: limit("typing_min_show_ms"),
            ...platformLimits,
            // a list of anything but strings is no list, so files and reports are refused rather than guessed at
            attachment_types: stringList(limits.attachment_types),
            report_reasons: stringList(limits.report_reasons)
        },
        // only the JSON true turns a switch on, so a value this client cannot read leaves it off
        flags: { ...flags, gifs: flags.gifs === true, typing: flags.typing === true, online: flags.online === true, missed_email: flags.missed_email === true },
        push: {
            web: hasPush ? web : null,
            vapid_key: hasPush ? push.vapid_key as string : null,
            prompt: typeof push.prompt === "string" && pushPrompts.includes(push.prompt) ? push.prompt : "after_send"
        }
    };
}

/**
 * The banner the page shows, or null for none. The platform's own sentence wins; this client's
 * sentence is only for a state the platform sent without one.
 *
 * @param settings The settings.
 *
 * @returns The sentence, or null.
 */
export function serviceBanner(settings: ChatSettings): string | null {
    if (settings.client.update_required) {
        return "Chat needs a newer version of Rock. Ask your organization's Rock administrator to update.";
    }

    if (settings.service.state === "normal") {
        return null;
    }

    if (settings.service.banner) {
        return settings.service.banner;
    }

    switch (settings.service.state) {
        case "read_only":
            return readOnlySentence;
        case "maintenance":
            return maintenanceSentence;
        default:
            return "Chat is running slowly right now.";
    }
}

/** What the Rock token action answers. */
export type ChurchTokenResult = {
    gate: string;
    churchToken: string | null;

    /**
     * True when Rock could not be asked at all, so the gate is unknown rather than refused. A
     * session that still holds a token keeps it and asks again.
     */
    isUnreachable?: boolean;
};

/**
 * Why a token is being asked for: the start's tries, the timer's refresh, a recheck of what the
 * person may still read, a call refused as expired, the try after a wait, or online status asking
 * before the timer would. The exchange's body follows from it.
 */
export type RefreshReason = "start" | "scheduled" | "recheck" | "expired" | "retry" | "early";

/** What the platform's token exchange answers. */
export type ExchangeResult =
    | { ok: true, accessToken: string, expiresInSeconds: number, settings?: unknown }
    | { ok: false, status: number, code: string, retryAfterSeconds?: number | null };

/** Everything the session reaches outside itself, so a test can stand in for each. */
export type SessionDependencies = {
    /** Asks Rock for a church token. Every ask re-runs the gates. */
    mintChurchToken: () => Promise<ChurchTokenResult>;

    /**
     * Exchanges a church token for a platform token; the signal gives up a try that took too long,
     * and the reason is why the token was asked for.
     */
    exchange: (churchToken: string, options: { signal: AbortSignal, reason: RefreshReason }) => Promise<ExchangeResult>;

    /**
     * Hands the current token to the live connection that is already open. Called after every
     * refresh; the connection reads the token back through the client's own token callback.
     */
    pushTokenToConnection: () => Promise<void>;

    /** A number from 0 up to 1, where to refresh within the permitted window. */
    random: () => number;

    /** Starts a timer. */
    setTimer: (callback: () => void, milliseconds: number) => unknown;

    /** Stops a timer. */
    clearTimer: (handle: unknown) => void;

    /**
     * Starts the deadline of one try at a token, which lives only as long as the try and is
     * stopped by clearTimer; setTimer when not given.
     */
    setDeadline?: (callback: () => void, milliseconds: number) => unknown;

    /**
     * Whether the person is away from the page now: it is hidden, or the browser is offline. Only
     * a wait that began while they were away is brought forward when they come back; never away
     * when not given.
     */
    isAway?: () => boolean;

    /**
     * Whether the page is hidden now. A wait that ends while it is holds its try until the page is
     * shown, so a hidden page asks nothing of anyone during an outage; never hidden when not given.
     */
    isHidden?: () => boolean;

    /** The time now in milliseconds; the browser's clock unless a test stands in. */
    now?: () => number;

    /**
     * Called when a session that held a token no longer does: Rock or the platform refused a
     * refresh. A failure that may pass never ends a started session, however long it outlasts the
     * token. Whatever the token opened should be closed.
     */
    onEnded?: () => void;

    /**
     * Called when a started chat's refresh failed in a way that may pass once its token has
     * expired: nothing reaches the platform until a refresh passes, which may be the connection,
     * so the connection owner's check decides.
     */
    onRefreshUnavailable?: () => void;

    /**
     * Called when a try of the start failed in a way that may pass, with the time its next try is
     * due, so the page can say it is still connecting.
     */
    onWaiting?: (untilMs: number) => void;

    /**
     * Called once a refresh has settled, and once after each try of the start: after the next
     * refresh is scheduled and the refresh is no longer out, so a refresh asked from here starts an
     * exchange of its own rather than joining the one that just ended.
     */
    settled?: (reason: RefreshReason, ok: boolean) => void;
};

/** Why the session is not running, when it is not. */
export type SessionState = {
    gate: string | null;
    errorCode: string | null;
};

/** The session a shell holds. */
export type ChatSession = {
    /**
     * Mints, exchanges and schedules the first refresh, asking again on the session's own wait for
     * as long as Rock or the platform cannot answer. Resolves true with a token, and false only when
     * a gate or the platform refused, or the session was stopped.
     */
    start: () => Promise<boolean>;

    /** The current platform token, for the client's token callback and a save on close. */
    currentToken: () => string | null;

    /**
     * Mints and exchanges again and hands the new token to the open connection. A refresh asked
     * while one is out joins it, and keeps its reason.
     */
    refresh: (reason: RefreshReason) => Promise<boolean>;

    /** When the next refresh is due, by the session's clock; null while starting, waiting after a failure, or stopped. */
    nextRefreshAt: () => number | null;

    /** How long, in seconds, the latest token the exchange answered lives; 0 before the first. */
    tokenLifeSeconds: () => number;

    /** Why the token being asked for now is asked, from a refresh's mint to its settle and through the whole start; null when none is out. */
    inFlight: () => RefreshReason | null;

    /**
     * Runs a platform call, and if the platform refuses the token as expired, refreshes once
     * and runs it again.
     */
    withFreshToken: <T>(call: () => Promise<T>, isExpired: (result: T) => boolean) => Promise<T>;

    /**
     * The network came back or the page was shown: a wait after a failed try that began while the
     * person was away, and that the platform no longer holds the session to, ends soon, once per
     * wait. A wait that began while they watched is left as computed, so flicking between tabs
     * never shortens the backoff. Nothing else is moved.
     */
    nudge: () => void;

    /**
     * The network came back, the one sign a try can pass now: the pending wait's try comes within
     * the nudge's delay, at a random point, however the wait began, unless the platform's
     * Retry-After still holds; never later than it was due.
     */
    trySoon: () => void;

    /** Stops the session for good: no refresh runs, is scheduled or is handed over after this. */
    stop: () => void;

    /**
     * The page has learned, other than from a refresh, that the person may not go on, so the session
     * ends now at the gate that says why, as a refresh refused there would end it, rather than asking
     * Rock: they signed out of every app, or chat was turned off. A refresh already out may hold a
     * church token signed before that, so it is given up and whatever it answers is not kept.
     */
    endAt: (gate: string) => void;

    /**
     * Hands a try to the session's one wait, the clock every retry of the page rides: a wait
     * pending keeps its time and runs this instead; otherwise a new wait begins, as long as the
     * failures in a row say.
     */
    retryOn: (run: () => void) => void;

    /** The same growing wait for independent work that must never replace a token retry. */
    backoff: (attempt: number) => number;

    /**
     * Ends the pending wait now and runs its try, unless the platform's Retry-After still holds or
     * no wait is pending. Answers whether the try ran.
     */
    tryNow: () => boolean;

    /** A try succeeded, whoever made it: the next wait starts the backoff over. */
    succeeded: () => void;

    /** Whether a refresh failed and none has succeeded since, or the token has expired. */
    owesRefresh: () => boolean;

    /** The settings the latest exchange answered. */
    settings: () => ChatSettings;

    /**
     * A refusal for read only or maintenance means the service state changed since the last
     * exchange, and its sentence is the banner, so the page shows it without waiting for the
     * next refresh.
     */
    applyServiceRefusal: (error: ChatError) => void;

    /** Why the session is not running. */
    state: SessionState;
};

/** The earliest point in a token's life at which it is refreshed. */
export const refreshWindowStart = 0.5;

/** The latest point in a token's life at which it is refreshed. */
export const refreshWindowEnd = 0.9;

/**
 * The longest one try at a token may take, Rock's mint and the platform's exchange together,
 * before it counts as no answer. An estimate: a socket a laptop's sleep or a change of network
 * left dead can hold a request for minutes, and while one is out nothing else is asked.
 */
export const tryTimeoutMs = 10000;

/**
 * How long a church token Rock signed is exchanged again by a later try rather than minted anew.
 * An estimate: Rock signs one for five minutes and the exchange grants from it until two are
 * left, so it is good there for about three; this keeps half a minute in hand for Rock's clock
 * running ahead of the platform's, and for a mint's answer up to a try's deadline late, since its
 * age is counted from when the answer arrived. It spares Rock a mint on every try of a long outage.
 */
export const churchTokenReuseMs = 150000;

/** What a try that ran out of time, or was given up by a stop, answered. */
const noAnswer = Symbol("no answer");

/** One try at a token: its signal, and what settles once it is given up. */
type TokenTry = {
    signal: AbortSignal;
    abandoned: Promise<typeof noAnswer>;
    abandon: () => void;
    timer: unknown;
};


/**
 * Creates the session.
 *
 * @param dependencies What the session reaches outside itself.
 *
 * @returns The session.
 */
export function createSession(dependencies: SessionDependencies): ChatSession {
    const state: SessionState = { gate: null, errorCode: null };
    let token: string | null = null;
    let timer: unknown = null;
    let expiresAt = 0;
    let lifeSeconds = 0;
    // When the scheduled refresh is due, while one is scheduled, and why the refresh out now was
    // asked, from its mint to its settle.
    let refreshAt: number | null = null;
    let refreshReason: RefreshReason | null = null;
    // Set when a refresh fails in a way that may pass, until one succeeds: what the next try owes.
    let isRefreshOwed = false;
    // Set when the scheduled refresh came due inside a wait and was not asked, until a try succeeds.
    let isScheduledDue = false;
    // Read by components (a flag in it decides what the message box offers), so it is a ref: a
    // refresh that changes a flag must reach a reader made before it.
    const settings = shallowRef(readSettings(undefined));

    // Failed tries in a row, which sets how long the next wait is, and how long the platform asked
    // to be left alone after the last one, when it said.
    let failures = 0;
    let retryAfterSeconds: number | null = null;
    // The wait after a failed try, while one is pending: when its try is due, before when the
    // platform asked not to be asked, what runs when it ends, whether it began while the person
    // was away, and whether a nudge has moved it. Nothing asks before it is due but its own
    // timer; a platform that answers 503 while it struggles is just when every call refused as
    // expired would otherwise start an exchange.
    // A wait has its own timer, so it never cancels the scheduled refresh; one that ended while the
    // page was hidden is held, its try run once the page is shown.
    let waiting: { due: number, floor: number, run: () => void, isAway: boolean, isNudged: boolean, isHeld: boolean } | null = null;
    let waitTimer: unknown = null;
    // The try out now, which a stop gives up, and the church token a failed try left, which the
    // next exchanges again while it is young instead of asking Rock for another.
    let current: TokenTry | null = null;
    let held: { churchToken: string, mintedAt: number } | null = null;
    let refreshing: Promise<boolean> | null = null;
    // A recheck asked while the start signs in or a failure waits asks no token of its own, so the
    // next try answers it: what waits on its good token, as a list read, is not let go unanswered.
    let owedRecheck: { answer: Promise<boolean>, settle: (isOk: boolean) => void } | null = null;
    // The start is the one asker until it settles, so a call made with no token yet waits for it
    // rather than starting a sign-in of its own.
    let isStarting = false;
    let isStopped = false;
    const now = dependencies.now ?? ((): number => Date.now());

    /** The answer to a recheck owed, shared by every recheck asked until the next try settles. */
    function owe(): Promise<boolean> {
        if (owedRecheck === null) {
            let settle = (_isOk: boolean): void => undefined;
            const answer = new Promise<boolean>(resolve => {
                settle = resolve;
            });
            owedRecheck = { answer, settle };
        }
        return owedRecheck.answer;
    }

    /** Answers a recheck owed, if one is. */
    function answerOwed(isOk: boolean): void {
        const owed = owedRecheck;
        owedRecheck = null;
        owed?.settle(isOk);
    }

    /** A refresh or a try of the start has settled: a recheck owed has its answer, and the page is told. */
    function told(reason: RefreshReason, isOk: boolean): void {
        answerOwed(isOk);
        dependencies.settled?.(reason, isOk);
    }

    /** Starts a try, which is given up as no answer when it runs past its time or the session stops. */
    function beginTry(): TokenTry {
        const controller = new AbortController();
        let abandon = (): void => undefined;
        const abandoned = new Promise<typeof noAnswer>(resolve => {
            abandon = (): void => {
                controller.abort();
                resolve(noAnswer);
            };
        });
        const timer = (dependencies.setDeadline ?? dependencies.setTimer)(() => abandon(), tryTimeoutMs);

        return { signal: controller.signal, abandoned, abandon, timer };
    }

    /**
     * Mints (or takes the church token a failed try left while it is young) and exchanges,
     * reminting at once when the platform calls the church token stale. A gate that refused, a
     * platform that refused the church token, or a stale answer twice in a row is final: asking
     * again cannot mend Rock's clock or key. A Rock or a platform that could not answer this time,
     * or a try that ran past its time, is not, and says nothing about the token already held.
     */
    async function acquire(reason: RefreshReason): Promise<"ok" | "refused" | "unavailable"> {
        // A Retry-After answers the one exchange that carried it, so each try starts without one:
        // a try that fails at Rock's mint waits the backoff alone.
        retryAfterSeconds = null;
        const attempt = current = beginTry();
        // An answer that lands after the try was given up is never read: the race has settled.
        const within = <T>(work: Promise<T>): Promise<T | typeof noAnswer> => Promise.race([work, attempt.abandoned]);

        try {
            let isStaleOnce = false;
            for (;;) {
                if (held === null || now() - held.mintedAt >= churchTokenReuseMs) {
                    held = null;
                    const minted = await within(dependencies.mintChurchToken());

                    // Stopped while Rock answered: nothing more is asked, and nothing it said is kept.
                    if (isStopped || minted === noAnswer) {
                        return "unavailable";
                    }

                    if (minted.isUnreachable) {
                        // Only a session with nothing yet shows it; one that holds a token carries on.
                        if (token === null) {
                            state.gate = minted.gate;
                        }
                        return "unavailable";
                    }

                    state.gate = minted.gate;
                    if (minted.gate !== "ok" || !minted.churchToken) {
                        return "refused";
                    }
                    held = { churchToken: minted.churchToken, mintedAt: now() };
                }

                const exchanged = await within(dependencies.exchange(held.churchToken, { signal: attempt.signal, reason }));
                if (isStopped || exchanged === noAnswer) {
                    return "unavailable";
                }
                if (exchanged.ok) {
                    // Every scheduled refresh mints, so it passes Rock's gates again.
                    held = null;
                    token = exchanged.accessToken;
                    expiresAt = now() + exchanged.expiresInSeconds * 1000;
                    lifeSeconds = exchanged.expiresInSeconds;
                    settings.value = readSettings(exchanged.settings);
                    state.errorCode = null;
                    failures = 0;
                    isRefreshOwed = false;
                    schedule(exchanged.expiresInSeconds);
                    return "ok";
                }

                state.errorCode = exchanged.code;
                retryAfterSeconds = exchanged.retryAfterSeconds ?? null;

                // A stale church token only means Rock signed it too long ago, so a fresh one is
                // worth one more try at once; a second in a row means Rock signs them wrongly.
                if (exchanged.code === "auth.stale_token") {
                    held = null;
                    if (isStaleOnce) {
                        return "refused";
                    }
                    isStaleOnce = true;
                    continue;
                }

                // No answer, a gateway that gave up, too many requests, or a server fault may pass;
                // any other refusal is the platform saying no to this church token, and asking
                // again would only repeat it.
                const status = exchanged.status;
                if (status === 0 || status === 408 || status === 429 || status >= 500) {
                    return "unavailable";
                }
                held = null;
                // Rock's gates passed, but chat is closed: that is the reason, not a chat that failed
                state.gate = closedGateOf(exchanged.code) ?? state.gate;
                return "refused";
            }
        }
        finally {
            dependencies.clearTimer(attempt.timer);
            current = null;
        }
    }

    /**
     * Mints and exchanges, and settles what the session holds by the outcome: a refusal ends the
     * session; a failure that may pass keeps the token and asks again on the wait, past the token's
     * expiry too. A started chat outlives an outage that outlasts its token: what is loaded stays
     * readable, calls meet the gateway's 401, which the call path answers as the outage, and the
     * next good exchange carries on.
     */
    async function renew(reason: RefreshReason): Promise<boolean> {
        const outcome = await acquire(reason);

        // A stopped session has already been closed by whoever stopped it; it is not ended again.
        if (isStopped) {
            return false;
        }

        if (outcome === "ok") {
            return true;
        }

        if (outcome === "refused" || token === null) {
            const wasHeld = token !== null;
            token = null;
            held = null;
            isRefreshOwed = false;
            clear();
            if (wasHeld) {
                dependencies.onEnded?.();
            }
            return false;
        }

        isRefreshOwed = true;
        waitThen(() => void refresh("retry"));
        // Only once the token has expired: before then every call still answers with it, so a
        // refresh Rock could not serve says nothing of whether chat reaches its server.
        if (now() >= expiresAt) {
            dependencies.onRefreshUnavailable?.();
        }
        return false;
    }

    /**
     * Signs in, and while Rock or the platform cannot answer, waits and asks again, for as long as
     * it takes: a short outage of the platform is not a reason chat never opens. Each failed try
     * is told, so the page can say it is still connecting.
     */
    async function start(): Promise<boolean> {
        isStarting = true;
        try {
            for (;;) {
                const outcome = await acquire("start");
                if (isStopped) {
                    return false;
                }
                if (outcome !== "unavailable") {
                    // A refusal is final until the page loads again: the session ends here, so no
                    // later wake, restore or call can sign her in behind a page that says chat is
                    // refused.
                    if (outcome === "refused") {
                        isStopped = true;
                    }
                    // no longer starting before it is told, so what it asks is a refresh of its own
                    isStarting = false;
                    told("start", outcome === "ok");
                    return outcome === "ok";
                }
                told("start", false);

                // A stop lets the wait go at once, and the loop finds the session stopped.
                await new Promise<void>(resolve => {
                    waitThen(resolve);
                    dependencies.onWaiting?.(waiting?.due ?? now());
                });
                if (isStopped) {
                    return false;
                }
            }
        }
        finally {
            isStarting = false;
        }
    }

    /**
     * Schedules the next refresh at a random point in the permitted window of the token's
     * life, so that everyone who opened chat at the same moment does not refresh together.
     */
    function schedule(expiresInSeconds: number): void {
        clearRefresh();
        if (isStopped) {
            return;
        }
        const fraction = refreshWindowStart + (refreshWindowEnd - refreshWindowStart) * dependencies.random();
        const wait = expiresInSeconds * 1000 * fraction;
        refreshAt = now() + wait;
        timer = dependencies.setTimer(() => void refresh("scheduled"), wait);
    }

    /** The settings' backoff for a number of failures in a row, at a random point of its range. */
    function backoff(attempt: number): number {
        const { reconnect_base_ms: baseMs, reconnect_cap_ms: capMs } = settings.value.limits;
        return computeBackoff(attempt, baseMs, capMs, dependencies.random);
    }

    /**
     * Waits after a failed try, then runs what comes next: the longer of when the platform said to
     * come back and a random wait that grows with each failure in a row, so the clients of every
     * church that failed together do not all ask again in the same second, and a short Retry-After
     * cannot keep the wait from growing. The cap bounds a proxy's huge value. A start and a
     * refresh wait the same way; before a start the limits are the defaults, as nothing else is
     * known yet.
     */
    function waitThen(run: () => void): void {
        clearWait();
        const capMs = settings.value.limits.reconnect_cap_ms;
        const floorMs = Math.min(capMs, (retryAfterSeconds ?? 0) * 1000);
        const wait = Math.min(capMs, Math.max(floorMs, backoff(failures)));
        failures++;
        waiting = { due: now() + wait, floor: now() + floorMs, run, isAway: dependencies.isAway?.() ?? false, isNudged: false, isHeld: false };
        waitTimer = dependencies.setTimer(endWait, wait);
    }

    /** The wait is over: its try runs, unless the page is hidden, which holds it until shown. */
    function endWait(): void {
        waitTimer = null;
        if (waiting !== null && !isStopped && dependencies.isHidden?.() === true) {
            waiting.isHeld = true;
            return;
        }
        const run = waiting?.run;
        waiting = null;
        run?.();
    }

    /** Moves the pending wait's try to a time, never later than it was due unless it was held. */
    function moveWait(at: number): void {
        if (waiting === null) {
            return;
        }
        waiting.due = at;
        waiting.isHeld = false;
        if (waitTimer !== null) {
            dependencies.clearTimer(waitTimer);
        }
        waitTimer = dependencies.setTimer(endWait, Math.max(0, at - now()));
    }

    /**
     * Brings the pending wait's try within the base, at a random point so a church's devices
     * coming back together do not all ask in one moment; inside the platform's floor, the floor is
     * kept. Never moves a try later, except one held while the page was hidden.
     */
    function bringForward(): void {
        if (waiting === null) {
            return;
        }
        const at = now() >= waiting.floor ? now() + backoff(0) : waiting.floor;
        if (waiting.isHeld || at < waiting.due) {
            moveWait(at);
        }
    }

    /** Stops the scheduled refresh, if there is one. */
    function clearRefresh(): void {
        if (timer !== null) {
            dependencies.clearTimer(timer);
            timer = null;
        }
        refreshAt = null;
    }

    /** Stops the pending wait, if there is one. */
    function clearWait(): void {
        if (waitTimer !== null) {
            dependencies.clearTimer(waitTimer);
            waitTimer = null;
        }
        waiting = null;
    }

    /** Stops the wait's timer while its record is kept, for a try run now. */
    function clearWaitTimerOnly(): void {
        if (waitTimer !== null) {
            dependencies.clearTimer(waitTimer);
            waitTimer = null;
        }
    }

    /** Stops the pending refresh and wait. */
    function clear(): void {
        clearRefresh();
        clearWait();
    }

    /**
     * Mints and exchanges again and hands the new token to the open connection. A refresh asked
     * for while one is running shares it, so the timer and an expired call never race each other
     * to decide what the session holds.
     */
    function refresh(reason: RefreshReason): Promise<boolean> {
        // A stopped session asks Rock for nothing more, whatever still calls it: an expired call
        // in flight, or a timer that fired late. Nothing is asked while the start is still
        // signing in, or inside the wait after a failure, whoever asks; the start and the wait's
        // own timer ask. A recheck asked there is owed the next try's answer.
        if (isStopped) {
            return Promise.resolve(false);
        }
        if (isStarting || (waiting !== null && now() < waiting.due)) {
            // The scheduled refresh fires once: dropped here it would never be asked again, so it
            // is kept for the next try that succeeds. It is not owed as a failed one is: the token
            // still answers, so the tries go on reading rather than refreshing first.
            if (reason === "scheduled" && !isStarting) {
                isScheduledDue = true;
            }
            return reason === "recheck" ? owe() : Promise.resolve(false);
        }

        if (refreshing === null) {
            refreshReason = reason;
            refreshing = (async (): Promise<boolean> => {
                let isOk = false;
                try {
                    isOk = await renew(reason) && !isStopped;
                    if (isOk) {
                        await dependencies.pushTokenToConnection();
                    }
                    return isOk;
                }
                finally {
                    // No longer out before it is told, so a refresh asked from there is a new one.
                    refreshing = null;
                    refreshReason = null;
                    told(reason, isOk);
                }
            })();
        }

        // the try that answers a recheck owed is that recheck's, so its askers share one answer
        return owedRecheck?.answer ?? refreshing;
    }

    /** Asks and schedules nothing more. */
    function stop(): void {
        isStopped = true;
        // Whatever awaits the try or the wait is let go now, and finds the session stopped.
        current?.abandon();
        const run = waiting?.run;
        clear();
        run?.();
        answerOwed(false);
    }

    return {
        start,
        currentToken: () => token,
        refresh,
        nextRefreshAt: () => isStopped || isStarting || waiting !== null ? null : refreshAt,
        tokenLifeSeconds: () => lifeSeconds,
        inFlight: () => isStarting ? "start" : refreshReason,
        withFreshToken: async <T>(call: () => Promise<T>, isExpired: (result: T) => boolean): Promise<T> => {
            const result = await call();
            if (!isExpired(result) || !await refresh("expired")) {
                return result;
            }

            return call();
        },
        nudge: (): void => {
            // A try out now, a wait already moved, or one that began while the person watched is
            // left as it is: coming back is the reason, so a person flicking between tabs while
            // every try fails in front of them never turns the backoff into a try a second. A try
            // held while the page was hidden runs on the same terms now it is shown.
            if (isStopped || waiting === null || (!waiting.isHeld && (!waiting.isAway || waiting.isNudged))) {
                return;
            }
            waiting.isNudged = true;
            bringForward();
        },
        trySoon: (): void => {
            if (isStopped || waiting === null) {
                return;
            }
            // once per wait, so the nudge that follows the same return moves nothing more
            waiting.isNudged = true;
            bringForward();
        },
        stop,
        endAt: (gate: string): void => {
            if (isStopped) {
                return;
            }
            stop();
            token = null;
            held = null;
            state.gate = gate;
            dependencies.onEnded?.();
        },
        backoff,
        retryOn: (run: () => void): void => {
            if (isStopped) {
                return;
            }
            if (waiting !== null) {
                waiting.run = run;
                return;
            }
            waitThen(run);
        },
        tryNow: (): boolean => {
            if (isStopped || waiting === null || now() < waiting.floor) {
                return false;
            }
            clearWaitTimerOnly();
            endWait();
            return true;
        },
        succeeded: (): void => {
            failures = 0;
            // the scheduled refresh the wait held back runs now, and schedules the next
            if (isScheduledDue) {
                isScheduledDue = false;
                void refresh("scheduled");
            }
        },
        owesRefresh: () => token !== null && (isRefreshOwed || now() >= expiresAt),
        settings: () => settings.value,
        applyServiceRefusal: (error: ChatError): void => {
            if (error.code === "rpc.read_only" || error.code === "rpc.maintenance") {
                settings.value = { ...settings.value, service: { state: error.code.slice("rpc.".length), banner: error.text ?? null } };
            }
        },
        state
    };
}
