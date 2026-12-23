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
// The one way the chat client reaches the platform. Every call is a POST: straight to the
// database function, or, for the send when the platform's settings say so, to the platform's own
// send gate with the same arguments. A released client cannot be changed for years, so the route
// is the server's to choose, and a failure on one route is reported, never retried on the other:
// a client that picked for itself would undo the reason the server moved it.
//
// The token exchange lives here too, because it is the other half of how the client reaches the
// platform and reads the same refusals, waits and settings.
import { classifyPlatformError } from "./errors.partial";
import { ChatError, TokenExchangeResponse } from "./types.partial";

/** What a platform call answers: the data, or the refusal with how long to wait if it said. */
export type CallResult =
    | { ok: true, data: unknown }
    | { ok: false, status: number, error: ChatError, retryAfterSeconds: number | null };

/** What the call path reaches outside itself. */
export type PlatformCallOptions = {
    fetch: (url: string, init: RequestInit) => Promise<Response>;
    projectUrl: string;
    publishableKey: string;

    /** The current platform token, read at the moment of each call. */
    currentToken: () => string | null;

    /** The route of each operation that has more than one, from the settings. */
    routes: () => { send: string };

    /** The time now in milliseconds; the browser's clock unless a test stands in. */
    now?: () => number;

    /**
     * Shown every answer, with the path it took: the connection owner reads them, so a call from
     * any module, on any instance of the path, is seen.
     */
    observe?: (result: CallResult, kind: CallKind) => void;
};

/** Which of the platform's doors a call went through: its database's API, or one of its own functions. */
export type CallKind = "database" | "function";

/**
 * How long a call may go unanswered before it is ended, an estimate: the database's own statement
 * limit is 8 seconds, though under pool pressure its pool wait comes on top, so a working call can
 * be cut; its query still runs, and the connection owner's jitter is what bounds the load.
 */
export const callTimeoutMs = 10_000;

/** The sends and the platform's own functions, which do more in one call than a read. */
export const slowCallTimeoutMs = 15_000;

/** The call path a shell holds. */
export type PlatformCall = {
    /**
     * Calls a platform function with its own arguments.
     *
     * @param name The function, as the database names it.
     * @param args Its arguments, with their p_ names.
     * @param options keepalive for a call that must survive the page closing; signal, which ends
     * a call no longer wanted, the call then answering as given up.
     */
    call: (name: string, args: Record<string, unknown>, options?: { keepalive?: boolean, signal?: AbortSignal }) => Promise<CallResult>;

    /**
     * Calls one of the platform's own functions, which reads its body as it chooses.
     *
     * @param path The function's name, as its address ends.
     * @param body What it is sent.
     * @param options signal, which ends a call no longer wanted; headers, which the platform's
     * edge reads before the function runs, and which never replace the call's own.
     */
    callFunction: (path: string, body: Record<string, unknown>, options?: { signal?: AbortSignal, headers?: Record<string, string> }) => Promise<CallResult>;
};

/** The operations a route in the settings can move; every other call goes straight to the database. */
const routedFunctions: Record<string, { setting: "send", gatePath: string }> = {
    chat_send_message: { setting: "send", gatePath: "/functions/v1/chat-send" }
};

/** The calls that post a message, which are given the longer limit whichever way they go. */
const sendCalls = ["chat_send_message", "chat_ai_send_message"];

/**
 * Reads a Retry-After header: a number of seconds, or an HTTP date.
 *
 * @param value The header, or null.
 * @param now The time now in milliseconds.
 *
 * @returns The seconds to wait, or null when the header says nothing usable.
 */
export function parseRetryAfter(value: string | null, now: number): number | null {
    if (!value) {
        return null;
    }

    if (/^\d+$/.test(value.trim())) {
        return Number(value.trim());
    }

    const at = Date.parse(value);
    if (Number.isNaN(at) || at <= now) {
        return null;
    }

    return Math.ceil((at - now) / 1000);
}

/**
 * How long to wait before trying again: between half and all of a ceiling that doubles from the
 * base with each failed try and never passes the cap. The random half spreads clients that
 * failed together, so they do not all come back in the same second.
 *
 * @param attempt How many tries have failed before this wait, from zero.
 * @param baseMs The first ceiling.
 * @param capMs The largest ceiling.
 * @param random A number from 0 up to 1.
 *
 * @returns The wait in milliseconds.
 */
export function computeBackoff(attempt: number, baseMs: number, capMs: number, random: () => number): number {
    const ceiling = Math.min(capMs, baseMs * Math.pow(2, attempt));

    return ceiling / 2 + random() * ceiling / 2;
}

/**
 * Turns a refused response's body into our code and the server's sentence. The database's API
 * carries our code in message and the sentence in hint; an Edge function carries both in its
 * error envelope.
 */
function refusal(status: number, body: unknown): ChatError {
    const record = body && typeof body === "object" ? body as Record<string, unknown> : {};
    const envelope = record.error && typeof record.error === "object" ? record.error as Record<string, unknown> : null;

    if (envelope) {
        return classifyPlatformError({ message: envelope.code as string, hint: envelope.message as string, status });
    }

    return classifyPlatformError({ ...record, status });
}

/**
 * Creates the call path.
 *
 * @param options What the call path reaches outside itself.
 *
 * @returns The call path.
 */
export function createPlatformCall(options: PlatformCallOptions): PlatformCall {
    const projectUrl = options.projectUrl.replace(/\/+$/, "");
    const now = options.now ?? ((): number => Date.now());

    /** Posts a body and shows the answer to the connection owner. */
    async function post(url: string, body: Record<string, unknown>, init: Pick<RequestInit, "keepalive" | "signal">, limit: { timeoutMs: number, kind: CallKind }, extraHeaders?: Record<string, string>): Promise<CallResult> {
        const result = await send(url, body, init, limit.timeoutMs, extraHeaders);
        options.observe?.(result, limit.kind);
        return result;
    }

    /**
     * Posts a body with the person's token and reads the answer, a refusal by its code. The call
     * has its own signal, ended by the caller's or by its time limit, so how it ended says what
     * it answers: a limit reached is rpc.timeout, the connection's to judge; a call its caller
     * gave up is rpc.given_up, which nothing reads as the connection.
     */
    async function send(url: string, body: Record<string, unknown>, init: Pick<RequestInit, "keepalive" | "signal">, timeoutMs: number, extraHeaders?: Record<string, string>): Promise<CallResult> {
        const token = options.currentToken();
        if (!token) {
            return { ok: false, status: 401, error: { code: "auth.expired", severity: "session" }, retryAfterSeconds: null };
        }

        const ownHeaders: Record<string, string> = {
            "Authorization": `Bearer ${token}`,
            "apikey": options.publishableKey,
            "Content-Type": "application/json"
        };
        // Header names are case-insensitive, and fetch joins two spellings of one into one value,
        // so a caller's header of any spelling of the call's own three is left out, never merged.
        const ownNames = new Set(Object.keys(ownHeaders).map(name => name.toLowerCase()));
        const callerHeaders = Object.entries(extraHeaders ?? {}).filter(([name]) => !ownNames.has(name.toLowerCase()));

        const controller = new AbortController();
        let endedBy: "limit" | "caller" | null = null;
        const onCallerEnd = (): void => {
            endedBy ??= "caller";
            controller.abort();
        };
        if (init.signal?.aborted) {
            onCallerEnd();
        }
        init.signal?.addEventListener("abort", onCallerEnd);
        const limitTimer = setTimeout(() => {
            endedBy ??= "limit";
            controller.abort();
        }, timeoutMs);
        const ended = (): CallResult => ({ ok: false, status: 0, error: { code: endedBy === "limit" ? "rpc.timeout" : "rpc.given_up", severity: "failed" }, retryAfterSeconds: null });

        try {
            let response: Response;
            try {
                response = await options.fetch(url, {
                    method: "POST",
                    keepalive: init.keepalive,
                    signal: controller.signal,
                    headers: { ...Object.fromEntries(callerHeaders), ...ownHeaders },
                    body: JSON.stringify(body)
                });
            }
            catch (error) {
                return endedBy !== null ? ended() : { ok: false, status: 0, error: classifyPlatformError(error instanceof TypeError ? error : new TypeError(String(error))), retryAfterSeconds: null };
            }

            // An unreadable body is the answer its status says, unless the call was ended while
            // its answer was read: then it was not answered.
            const answer = await response.json().catch(() => null) as unknown;
            if (endedBy !== null) {
                return ended();
            }

            return answered(response, answer);
        }
        finally {
            clearTimeout(limitTimer);
            init.signal?.removeEventListener("abort", onCallerEnd);
        }
    }

    /** A response read in full, as the call's answer. */
    function answered(response: Response, answer: unknown): CallResult {
        if (response.ok) {
            return { ok: true, data: answer };
        }

        return {
            ok: false,
            status: response.status,
            error: refusal(response.status, answer),
            retryAfterSeconds: parseRetryAfter(response.headers?.get("retry-after") ?? null, now())
        };
    }

    return {
        call: (name, args, callOptions): Promise<CallResult> => {
            const routed = routedFunctions[name];
            const url = routed && options.routes()[routed.setting] === "edge"
                ? `${projectUrl}${routed.gatePath}`
                : `${projectUrl}/rest/v1/rpc/${name}`;

            const timeoutMs = sendCalls.includes(name) ? slowCallTimeoutMs : callTimeoutMs;
            return post(url, args, { keepalive: callOptions?.keepalive === true, ...(callOptions?.signal ? { signal: callOptions.signal } : {}) }, { timeoutMs, kind: "database" });
        },

        callFunction: (path, body, callOptions): Promise<CallResult> => {
            return post(`${projectUrl}/functions/v1/${path}`, body, callOptions?.signal ? { signal: callOptions.signal } : {}, { timeoutMs: slowCallTimeoutMs, kind: "function" }, callOptions?.headers);
        }
    };
}

/**
 * What the token exchange answers once read. A body that named people is answered with their
 * status as presence, left out when the platform's read of it did not answer in time.
 */
export type ExchangeAnswer =
    | { ok: true, accessToken: string, expiresInSeconds: number, settings: unknown, presence?: unknown }
    | { ok: false, status: number, code: string, retryAfterSeconds: number | null };

/**
 * Exchanges a church token for a platform token and the settings beside it.
 *
 * @param fetch The fetch to use.
 * @param projectUrl The platform's address.
 * @param publishableKey The platform's publishable key.
 * @param churchToken The token Rock signed.
 * @param options signal, which gives the exchange up, a request given up answering as one that
 * reached nothing; now, the time in milliseconds a Retry-After date is read against; body, what
 * the page tells and asks the platform with the exchange, sent as JSON when given; region, the
 * database's region, which pins the exchange beside it when given.
 *
 * @returns The token and settings, or the refusal.
 */
export async function exchangeChurchToken(
    fetch: PlatformCallOptions["fetch"],
    projectUrl: string,
    publishableKey: string,
    churchToken: string,
    options: { signal?: AbortSignal, now?: number, body?: Record<string, unknown>, region?: string | null } = {}
): Promise<ExchangeAnswer> {
    const headers: Record<string, string> = { "Authorization": `Bearer ${churchToken}`, "apikey": publishableKey };
    if (options.body) {
        headers["Content-Type"] = "application/json";
    }
    if (options.region) {
        headers["x-region"] = options.region;
    }

    try {
        const response = await fetch(`${projectUrl.replace(/\/+$/, "")}/functions/v1/token-exchange`, {
            method: "POST",
            headers,
            ...(options.body ? { body: JSON.stringify(options.body) } : {}),
            ...(options.signal ? { signal: options.signal } : {})
        });
        // An unreadable body is a refusal, unless the signal ended the read: then the
        // request was given up, and the outer catch answers it as one that reached nothing.
        const body = await response.json().catch((error: unknown) => {
            if (options.signal?.aborted) {
                throw error;
            }

            return null;
        }) as TokenExchangeResponse | null;

        if (response.ok && body?.access_token && typeof body.expires_in === "number") {
            return {
                ok: true,
                accessToken: body.access_token,
                expiresInSeconds: body.expires_in,
                settings: body.settings,
                ...("presence" in body ? { presence: body.presence } : {})
            };
        }

        return {
            ok: false,
            status: response.status,
            code: body?.error?.code ?? "auth.invalid_token",
            retryAfterSeconds: parseRetryAfter(response.headers?.get("retry-after") ?? null, options.now ?? Date.now())
        };
    }
    catch {
        return { ok: false, status: 0, code: "rpc.transport", retryAfterSeconds: null };
    }
}
