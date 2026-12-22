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
// Every platform call goes one way: a POST the route decides. A released chat client cannot be
// changed for years, so the send can be moved behind the platform's own gate by a setting, and
// the client already knows how to reach it. A failure on the gate is reported, never retried on
// the direct route: the server decides the route, and a client that chose for itself would undo
// the reason for moving it.
import {
    computeBackoff,
    createPlatformCall,
    exchangeChurchToken,
    parseRetryAfter,
    PlatformCallOptions
} from "../../../../src/Communication/Chat/ChatShell/platformCall.partial";

const url = "http://platform";

type Sent = { url: string, init: RequestInit };

function response(status: number, body: unknown, headers: Record<string, string> = {}): Response {
    return {
        ok: status >= 200 && status < 300,
        status,
        headers: { get: (name: string) => headers[name.toLowerCase()] ?? null },
        json: async () => body
    } as unknown as Response;
}

function setup(answers: Array<Response | Error>, route: "direct" | "edge" = "direct"): { call: ReturnType<typeof createPlatformCall>, sent: Sent[] } {
    const sent: Sent[] = [];
    const options: PlatformCallOptions = {
        fetch: async (to, init) => {
            sent.push({ url: to, init });
            const answer = answers.shift();
            if (answer instanceof Error) {
                throw answer;
            }
            return answer as Response;
        },
        projectUrl: url,
        publishableKey: "k",
        currentToken: () => "platform-token",
        routes: () => ({ send: route })
    };

    return { call: createPlatformCall(options), sent };
}

function headers(sent: Sent): Record<string, string> {
    return sent.init.headers as Record<string, string>;
}

describe("createPlatformCall", () => {
    test("a call on the direct route posts the arguments to the database function with the token", async () => {
        const { call, sent } = setup([response(200, { messages: [], has_more: false })]);

        const result = await call.call("chat_get_history", { p_channel_id: "c1", p_limit: 50 });

        expect(result).toEqual({ ok: true, data: { messages: [], has_more: false } });
        expect(sent).toHaveLength(1);
        expect(sent[0].url).toBe(`${url}/rest/v1/rpc/chat_get_history`);
        expect(sent[0].init.method).toBe("POST");
        expect(headers(sent[0])["Authorization"]).toBe("Bearer platform-token");
        expect(headers(sent[0])["apikey"]).toBe("k");
        expect(JSON.parse(sent[0].init.body as string)).toEqual({ p_channel_id: "c1", p_limit: 50 });
    });

    test("the send goes to the gate when the settings route it there, with the same arguments", async () => {
        const { call, sent } = setup([response(200, { id: 7, created_at: "2026-10-05T10:00:00Z", notice: null })], "edge");

        const result = await call.call("chat_send_message", { p_channel_id: "c1", p_body: "hi", p_client_key: "k1" });

        expect(sent[0].url).toBe(`${url}/functions/v1/chat-send`);
        expect(headers(sent[0])["Authorization"]).toBe("Bearer platform-token");
        expect(JSON.parse(sent[0].init.body as string)).toEqual({ p_channel_id: "c1", p_body: "hi", p_client_key: "k1" });
        expect(result).toEqual({ ok: true, data: { id: 7, created_at: "2026-10-05T10:00:00Z", notice: null } });
    });

    test("the send goes direct when the settings say direct", async () => {
        const { call, sent } = setup([response(200, { id: 7 })], "direct");

        await call.call("chat_send_message", { p_channel_id: "c1", p_body: "hi" });

        expect(sent[0].url).toBe(`${url}/rest/v1/rpc/chat_send_message`);
    });

    test("only the send has a second route; every other call goes direct whatever the send's route", async () => {
        const { call, sent } = setup([response(200, { channels: [] })], "edge");

        await call.call("chat_get_bootstrap", {});

        expect(sent[0].url).toBe(`${url}/rest/v1/rpc/chat_get_bootstrap`);
    });

    test("the read position is saved through the same path, with keepalive so it survives the page closing", async () => {
        const { call, sent } = setup([response(200, { read_cursor: 4, last_message_id: 4 })]);

        const result = await call.call("chat_mark_read", { p_channel_id: "c1", p_message_id: 4 }, { keepalive: true });

        expect(sent[0].url).toBe(`${url}/rest/v1/rpc/chat_mark_read`);
        expect(sent[0].init.keepalive).toBe(true);
        expect(result).toEqual({ ok: true, data: { read_cursor: 4, last_message_id: 4 } });
    });

    test("a gate that fails is reported and never retried on the direct route", async () => {
        const { call, sent } = setup([response(503, { error: { code: "rpc.unavailable", message: "Chat is busy. Try again in a moment.", request_id: "r1" } })], "edge");

        const result = await call.call("chat_send_message", { p_channel_id: "c1", p_body: "hi" });

        expect(sent).toHaveLength(1);
        expect(result).toMatchObject({ ok: false, status: 503, error: { code: "rpc.unavailable", text: "Chat is busy. Try again in a moment." } });
    });

    test("a gate that cannot be reached is a transport failure, not a reason to go direct", async () => {
        const { call, sent } = setup([new TypeError("Failed to fetch")], "edge");

        const result = await call.call("chat_send_message", { p_channel_id: "c1", p_body: "hi" });

        expect(sent).toHaveLength(1);
        expect(result).toMatchObject({ ok: false, status: 0, error: { code: "rpc.transport" } });
    });

    test("a database refusal keeps our code and the server's sentence for it", async () => {
        const { call } = setup([response(409, { code: "PT409", message: "rpc.idempotency_mismatch", details: null, hint: "That message was already sent with different text." })]);

        const result = await call.call("chat_send_message", { p_channel_id: "c1", p_body: "hi" });

        expect(result).toMatchObject({
            ok: false,
            status: 409,
            error: { code: "rpc.idempotency_mismatch", text: "That message was already sent with different text." }
        });
    });

    test("a refusal that says when to come back is honoured in seconds", async () => {
        const { call } = setup([response(429, { code: "PT429", message: "rpc.rate_limited", hint: "Slow down." }, { "retry-after": "7" })]);

        const result = await call.call("chat_send_message", { p_channel_id: "c1", p_body: "hi" });

        expect(result).toMatchObject({ ok: false, status: 429, retryAfterSeconds: 7 });
    });

    test("an expired platform token is a session failure the caller refreshes for", async () => {
        const { call } = setup([response(401, { code: "PGRST303", message: "JWT expired" })]);

        const result = await call.call("chat_get_bootstrap", {});

        expect(result).toMatchObject({ ok: false, status: 401, error: { code: "auth.expired", severity: "session" } });
    });

    test("a call's signal ends its request, which answers as given up, never as the connection", async () => {
        const controller = new AbortController();
        const sent: RequestInit[] = [];
        const call = createPlatformCall({
            fetch: (_to, init) => new Promise((_, reject) => {
                sent.push(init);
                init.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
            }),
            projectUrl: url,
            publishableKey: "k",
            currentToken: () => "platform-token",
            routes: () => ({ send: "direct" })
        });

        const answering = call.call("chat_set_status", { p_client: null, p_change: { status: "busy" } }, { signal: controller.signal });
        controller.abort();

        expect(sent[0].signal?.aborted).toBe(true);
        expect(await answering).toEqual({ ok: false, status: 0, error: { code: "rpc.given_up", severity: "failed" }, retryAfterSeconds: null });
    });

    test("a call given up while its answer is read answers as given up, never as saved or refused", async () => {
        for (const status of [200, 503]) {
            const controller = new AbortController();
            const call = createPlatformCall({
                fetch: async (_to, init) => ({
                    ...response(status, {}),
                    json: () => new Promise((_, reject) => {
                        init.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
                        controller.abort();
                    })
                } as unknown as Response),
                projectUrl: url,
                publishableKey: "k",
                currentToken: () => "platform-token",
                routes: () => ({ send: "direct" })
            });

            const answer = await call.call("chat_set_status", { p_client: null, p_change: { status: "busy" } }, { signal: controller.signal });

            expect(answer).toEqual({ ok: false, status: 0, error: { code: "rpc.given_up", severity: "failed" }, retryAfterSeconds: null });
        }
    });

    test("an answer whose body cannot be read, with no signal ending it, is still the answer its status says", async () => {
        const unreadable = { ...response(503, null), json: async () => Promise.reject(new SyntaxError("Unexpected token <")) } as unknown as Response;
        const { call } = setup([unreadable]);

        const result = await call.call("chat_set_status", { p_client: null, p_change: { status: "busy" } }, { signal: new AbortController().signal });

        // a server fault with no code of ours is a server error, which the connection owner checks
        expect(result).toMatchObject({ ok: false, status: 503, error: { code: "rpc.server_error" } });
    });
});

describe("parseRetryAfter", () => {
    const now = Date.parse("2026-10-05T10:00:00Z");

    test("a number of seconds is read as seconds", () => {
        expect(parseRetryAfter("12", now)).toBe(12);
    });

    test("an HTTP date is read as the seconds until it", () => {
        expect(parseRetryAfter("Mon, 05 Oct 2026 10:00:30 GMT", now)).toBe(30);
    });

    test("nothing, nonsense, or a time already past says nothing", () => {
        expect(parseRetryAfter(null, now)).toBeNull();
        expect(parseRetryAfter("soon", now)).toBeNull();
        expect(parseRetryAfter("Mon, 05 Oct 2026 09:00:00 GMT", now)).toBeNull();
    });
});

describe("computeBackoff", () => {
    // Every church reconnects at once after an outage, so each wait is random, and it grows so a
    // platform that is still down is asked less and less often.
    test("each wait is between half and all of a ceiling that doubles from the base", () => {
        expect(computeBackoff(0, 1000, 30000, () => 0)).toBe(500);
        expect(computeBackoff(0, 1000, 30000, () => 0.5)).toBe(750);
        expect(computeBackoff(1, 1000, 30000, () => 0.5)).toBe(1500);
        expect(computeBackoff(2, 1000, 30000, () => 0.5)).toBe(3000);
        expect(computeBackoff(3, 1000, 30000, () => 0)).toBe(4000);
    });

    test("the wait never passes the cap however many tries have failed", () => {
        expect(computeBackoff(5, 1000, 30000, () => 0.999)).toBeLessThanOrEqual(30000);
        expect(computeBackoff(40, 1000, 30000, () => 0.999)).toBeLessThanOrEqual(30000);
        expect(computeBackoff(40, 1000, 30000, () => 0)).toBe(15000);
    });

    test("two clients with different random draws wait different times", () => {
        expect(computeBackoff(3, 1000, 30000, () => 0.1)).not.toBe(computeBackoff(3, 1000, 30000, () => 0.9));
    });

    test("base and cap are the caller's, so the server can change them", () => {
        expect(computeBackoff(0, 2000, 60000, () => 0)).toBe(1000);
        expect(computeBackoff(10, 2000, 60000, () => 0)).toBe(30000);
    });
});

describe("callFunction", () => {
    test("posts the body to the platform's own function with the token, and hands on the signal that ends it", async () => {
        const { call, sent } = setup([response(200, { items: [], has_next: false })]);
        const controller = new AbortController();

        const result = await call.callFunction("gif-search", { q: "thanks", page: 1 }, { signal: controller.signal });

        expect(result).toEqual({ ok: true, data: { items: [], has_next: false } });
        expect(sent[0].url).toBe(`${url}/functions/v1/gif-search`);
        expect(sent[0].init.method).toBe("POST");
        expect(headers(sent[0])["Authorization"]).toBe("Bearer platform-token");
        expect(headers(sent[0])["apikey"]).toBe("k");
        expect(JSON.parse(sent[0].init.body as string)).toEqual({ q: "thanks", page: 1 });
        // the request carries the call's own signal, which its caller's and its time limit end
        expect(sent[0].init.signal).toBeInstanceOf(AbortSignal);
        expect(sent[0].init.signal).not.toBe(controller.signal);
    });

    test("classifies a function's refusal from its error envelope, with the wait it gave", async () => {
        const { call } = setup([response(429, { error: { code: "rpc.gif_search_busy", message: "GIF search is busy. Try again in a moment." } }, { "retry-after": "7" })]);

        const result = await call.callFunction("gif-search", { q: "thanks", page: 1 });

        expect(result).toMatchObject({ ok: false, status: 429, retryAfterSeconds: 7, error: { code: "rpc.gif_search_busy", text: "GIF search is busy. Try again in a moment." } });
    });

    test("a church with GIFs off is refused with its own code", async () => {
        const { call } = setup([response(403, { error: { code: "rpc.gifs_off", message: "GIFs are turned off in this church's chat." } })]);

        const result = await call.callFunction("gif-search", { q: "thanks", page: 1 });

        expect(result).toMatchObject({ ok: false, status: 403, error: { code: "rpc.gifs_off" } });
    });

    // The typing route is pinned to the database's region by a header the platform's edge reads.
    test("sends a header of the caller's beside its own three, which it cannot override in any case", async () => {
        const { call, sent } = setup([response(200, { sent: true })]);

        await call.callFunction("chat-typing", { p_channel_id: "c" }, {
            headers: { "x-region": "us-east-1", "Authorization": "Bearer forged", "authorization": "Bearer forged", "APIKEY": "other", "content-type": "text/plain" }
        });

        expect(headers(sent[0])).toEqual({
            "x-region": "us-east-1",
            "Authorization": "Bearer platform-token",
            "apikey": "k",
            "Content-Type": "application/json"
        });
    });

    test("asks nothing without a token", async () => {
        const { call, sent } = setup([]);
        const options = { fetch: async () => response(200, {}), projectUrl: url, publishableKey: "k", currentToken: () => null, routes: () => ({ send: "direct" }) };

        const result = await createPlatformCall(options).callFunction("gif-search", { q: "thanks", page: 1 });

        expect(result).toMatchObject({ ok: false, error: { code: "auth.expired" } });
        expect(sent).toHaveLength(0);
    });
});

describe("exchangeChurchToken", () => {
    test("a refused exchange carries the wait the platform asked for, read from its Retry-After", async () => {
        const fetch: PlatformCallOptions["fetch"] = async () => response(503, { error: { code: "rpc.unavailable" } }, { "retry-after": "8" });

        const answer = await exchangeChurchToken(fetch, url, "publishable", "church-token", { now: 0 });

        expect(answer).toEqual({ ok: false, status: 503, code: "rpc.unavailable", retryAfterSeconds: 8 });
    });

    test("a refused exchange without a Retry-After carries no wait", async () => {
        const fetch: PlatformCallOptions["fetch"] = async () => response(503, { error: { code: "rpc.unavailable" } });

        const answer = await exchangeChurchToken(fetch, url, "publishable", "church-token", { now: 0 });

        expect(answer).toMatchObject({ ok: false, retryAfterSeconds: null });
    });

    test("an exchange given up by its signal aborts the request and answers as one that reached nothing", async () => {
        const controller = new AbortController();
        const fetch: PlatformCallOptions["fetch"] = (_to, init) => new Promise((_, reject) => {
            init.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
        });

        const answering = exchangeChurchToken(fetch, url, "publishable", "church-token", { now: 0, signal: controller.signal });
        controller.abort();

        expect(await answering).toEqual({ ok: false, status: 0, code: "rpc.transport", retryAfterSeconds: null });
    });

    test("a body goes as JSON with its content type, and the region as x-region, each only when given; the answer's presence comes back beside the token", async () => {
        const presence = { as_of: 1_789_052_400_000_000, told: { "a0000001-0000-4000-8000-000000000000": { state: "online", until: "2026-11-10T15:09:30.000123+00:00" } } };
        const sent: RequestInit[] = [];
        const fetch: PlatformCallOptions["fetch"] = async (_to, init) => {
            sent.push(init);
            return response(200, { access_token: "platform-token", expires_in: 300, settings: { flags: {} }, presence });
        };
        const body = { client_id: "4f9c1a2e-0000-4000-8000-000000000009", kind: "web", idle_seconds: 12 };

        const answer = await exchangeChurchToken(fetch, url, "publishable", "church-token", { body, region: "us-east-1" });

        expect(sent[0].headers).toEqual({ "Authorization": "Bearer church-token", "apikey": "publishable", "Content-Type": "application/json", "x-region": "us-east-1" });
        expect(JSON.parse(sent[0].body as string)).toEqual(body);
        expect(answer).toEqual({ ok: true, accessToken: "platform-token", expiresInSeconds: 300, settings: { flags: {} }, presence });

        await exchangeChurchToken(fetch, url, "publishable", "church-token", { region: null });

        expect(sent[1].headers).toEqual({ "Authorization": "Bearer church-token", "apikey": "publishable" });
        expect(sent[1].body).toBeUndefined();
    });

    test("an answer with no presence map is a success, since a read that did not answer in time is no failure", async () => {
        const fetch: PlatformCallOptions["fetch"] = async () => response(200, { access_token: "platform-token", expires_in: 300, settings: {} });

        const answer = await exchangeChurchToken(fetch, url, "publishable", "church-token", { body: { client_id: "c", kind: "web", idle_seconds: 0 } });

        expect(answer).toEqual({ ok: true, accessToken: "platform-token", expiresInSeconds: 300, settings: {} });
    });

    test("an exchange given up while its answer is read answers as one that reached nothing, never as a refusal", async () => {
        const controller = new AbortController();
        const fetch: PlatformCallOptions["fetch"] = async (_to, init) => ({
            ...response(200, {}),
            json: () => new Promise((_, reject) => {
                init.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
                controller.abort();
            })
        } as unknown as Response);

        const answer = await exchangeChurchToken(fetch, url, "publishable", "church-token", { now: 0, signal: controller.signal });

        expect(answer).toEqual({ ok: false, status: 0, code: "rpc.transport", retryAfterSeconds: null });
    });
});

// No call waits forever: each has a time limit of its own, ended early by its caller's signal. A
// limit reached is the connection's to judge (rpc.timeout); a call its caller gave up is nobody's
// (rpc.given_up). Every answer is shown to the connection owner, from every call path.
describe("a call's time limit", () => {
    beforeEach(() => {
        jest.useFakeTimers({ now: 0 });
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    function hanging(observed: Array<{ ok: boolean, kind: string }> = []): { call: ReturnType<typeof createPlatformCall>, sent: RequestInit[] } {
        const sent: RequestInit[] = [];
        const call = createPlatformCall({
            fetch: (_to, init) => new Promise((_, reject) => {
                sent.push(init);
                init.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
            }),
            projectUrl: url,
            publishableKey: "k",
            currentToken: () => "platform-token",
            routes: () => ({ send: "direct" }),
            observe: (result, kind) => observed.push({ ok: result.ok, kind })
        });
        return { call, sent };
    }

    test("a database call unanswered for 10 seconds is ended and answers rpc.timeout", async () => {
        const { call, sent } = hanging();
        let answer: unknown = null;
        void call.call("chat_get_bootstrap", {}).then(result => answer = result);

        await jest.advanceTimersByTimeAsync(9_999);
        expect(answer).toBeNull();
        await jest.advanceTimersByTimeAsync(1);

        expect(sent[0].signal?.aborted).toBe(true);
        expect(answer).toEqual({ ok: false, status: 0, error: { code: "rpc.timeout", severity: "failed" }, retryAfterSeconds: null });
    });

    test("the sends and the platform's own functions have 15 seconds", async () => {
        const { call } = hanging();
        const answers: unknown[] = [];
        void call.call("chat_send_message", { p_body: "hi" }).then(result => answers.push(result));
        void call.call("chat_ai_send_message", { p_body: "hi" }).then(result => answers.push(result));
        void call.callFunction("gif-search", { q: "x" }).then(result => answers.push(result));

        await jest.advanceTimersByTimeAsync(10_000);
        expect(answers).toHaveLength(0);
        await jest.advanceTimersByTimeAsync(5_000);

        expect(answers).toEqual([
            { ok: false, status: 0, error: { code: "rpc.timeout", severity: "failed" }, retryAfterSeconds: null },
            { ok: false, status: 0, error: { code: "rpc.timeout", severity: "failed" }, retryAfterSeconds: null },
            { ok: false, status: 0, error: { code: "rpc.timeout", severity: "failed" }, retryAfterSeconds: null }
        ]);
    });

    test("a call answered in time leaves no timer behind", async () => {
        const { call } = setup([response(200, {})]);

        await call.call("chat_get_bootstrap", {});

        expect(jest.getTimerCount()).toBe(0);
    });

    test("every answer is shown to the connection owner with the path it took", async () => {
        const observed: Array<{ ok: boolean, kind: string, code?: string }> = [];
        const answers = [response(200, {}), response(502, {}), response(200, {})];
        const call = createPlatformCall({
            fetch: async () => answers.shift() as Response,
            projectUrl: url,
            publishableKey: "k",
            currentToken: () => "platform-token",
            routes: () => ({ send: "direct" }),
            observe: (result, kind) => observed.push({ ok: result.ok, kind, ...(result.ok ? {} : { code: result.error.code }) })
        });

        await call.call("chat_get_bootstrap", {});
        await call.call("chat_get_history", {});
        await call.callFunction("gif-search", {});

        expect(observed).toEqual([
            { ok: true, kind: "database" },
            { ok: false, kind: "database", code: "rpc.server_error" },
            { ok: true, kind: "function" }
        ]);
    });
});
