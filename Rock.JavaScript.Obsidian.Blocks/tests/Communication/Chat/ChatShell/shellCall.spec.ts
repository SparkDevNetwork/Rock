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
// The shell's one call path and an expired token. While the session waits out an outage it keeps
// the token it has, though expired, so a call meets the gateway's 401. That is the outage, not an
// ended session: only a session that no longer holds a token says it has ended.
import { createShellCall } from "../../../../src/Communication/Chat/ChatShell/shellCall.partial";
import { readSettings } from "../../../../src/Communication/Chat/ChatShell/composables/useSession.partial";

function expired401(): Response {
    return {
        ok: false,
        status: 401,
        headers: { get: () => null },
        json: async () => ({ code: "PGRST303", message: "JWT expired" })
    } as unknown as Response;
}

function shellCall(token: string | null, observed: string[] = [], refusal = expired401, ended: string[] = [], paged: number[][] = []): ReturnType<typeof createShellCall> {
    return createShellCall({
        observe: (result, kind) => observed.push(`${kind} ${result.ok ? "ok" : result.error.code}`),
        fetch: async () => refusal(),
        projectUrl: "http://platform",
        publishableKey: "k",
        session: {
            currentToken: () => token,
            settings: () => readSettings(undefined),
            // the session declines the refresh: it is inside its wait, or the try failed
            withFreshToken: async (call, _isExpired) => call(),
            applyServiceRefusal: () => undefined,
            endAt: gate => ended.push(gate)
        },
        showSettings: () => undefined,
        landed: () => undefined,
        paged: messages => paged.push(messages.map(message => message.id)),
        isStopped: () => false
    });
}

describe("a 401 the session could not refresh", () => {
    test("while the session still holds its token, a call answers as chat being unavailable, which another try can pass", async () => {
        const path = shellCall("expired-token");

        const result = await path.call("chat_get_bootstrap", {});
        const fromFunction = await path.callFunction("gif-search", {});

        expect(result).toMatchObject({ ok: false, error: { code: "rpc.unavailable", severity: "failed" } });
        expect(fromFunction).toMatchObject({ ok: false, error: { code: "rpc.unavailable", severity: "failed" } });
    });

    // The owner is shown what the call answers, not what the platform first said: a 401 the
    // session could not refresh is the outage, on every path the shell hands out.
    test("the connection owner is shown chat being unavailable, as the caller is, on every path", async () => {
        const observed: string[] = [];
        const path = shellCall("expired-token", observed);

        await path.call("chat_get_bootstrap", {});
        await path.callFunction("gif-search", {});
        const direct = await path.platform.call("chat_register_device", {});

        expect(direct).toMatchObject({ ok: false, error: { code: "rpc.unavailable", severity: "failed" } });
        expect(observed).toEqual(["database rpc.unavailable", "function rpc.unavailable", "database rpc.unavailable"]);
    });

    test("once the session has ended and holds no token, the call says so", async () => {
        const result = await shellCall(null).call("chat_get_bootstrap", {});

        expect(result).toMatchObject({ ok: false, error: { code: "auth.expired", severity: "session" } });
    });
});

/** A refusal of ours, as the database raises one. */
function refused(status: number, code: string): () => Response {
    return () => ({ ok: false, status, headers: { get: () => null }, json: async () => ({ code: "42501", message: code }) }) as unknown as Response;
}

describe("a closed chat", () => {
    test.each([["rpc.chat_off", "chat_off"], ["rpc.chat_ended", "chat_ended"]])("%s ends the session at its gate, on every path", async (code, gate) => {
        const ended: string[] = [];
        const path = shellCall("token", [], refused(403, code), ended);

        await path.call("chat_get_bootstrap", {});
        await path.platform.call("chat_register_device", {});

        expect(ended).toEqual([gate, gate]);
    });

    test("any other refusal ends nothing", async () => {
        const ended: string[] = [];
        await shellCall("token", [], refused(403, "authz.not_member"), ended).call("chat_get_bootstrap", {});

        expect(ended).toEqual([]);
    });

    // A token from before chat was last turned off: a new one says what holds now.
    test("a token from before it was turned off is asked to be refreshed, as an expired one is", async () => {
        const asked: boolean[] = [];
        const path = createShellCall({
            observe: () => undefined,
            fetch: async () => refused(401, "auth.stale_token")(),
            projectUrl: "http://platform",
            publishableKey: "k",
            session: {
                currentToken: () => "token",
                settings: () => readSettings(undefined),
                withFreshToken: async (call, isExpired) => {
                    const result = await call();
                    asked.push(isExpired(result));
                    return result;
                },
                applyServiceRefusal: () => undefined,
                endAt: () => undefined
            },
            showSettings: () => undefined,
            landed: () => undefined,
            paged: () => undefined,
            isStopped: () => false
        });

        const result = await path.call("chat_get_bootstrap", {});

        expect(asked).toEqual([true]);
        expect(result).toMatchObject({ ok: false, error: { code: "rpc.unavailable" } });
    });
});

// Badges beside names come with the messages, so they are held before a view draws the page.
test("a page's messages, a thread's root first, are handed on before its caller has it, and any other answer hands on nothing", async () => {
    const paged: number[][] = [];
    const answers = [{ messages: [{ id: 3 }, { id: 2 }] }, { root: { id: 1 }, messages: [{ id: 4 }] }, { rows: [] }];
    const path = shellCall("token", [], () => ({ ok: true, status: 200, headers: new Map(), json: async () => answers.shift() }) as unknown as Response, [], paged);

    await path.call("chat_get_history", {}).then(() => expect(paged).toEqual([[3, 2]]));
    await path.call("chat_get_thread_history", {}).then(() => expect(paged).toEqual([[3, 2], [1, 4]]));
    await path.call("chat_get_bootstrap", {});

    expect(paged).toHaveLength(2);
});
