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
// The shell's one call path: every platform function and every one of the platform's own
// functions goes through it with a fresh token, a refusal for read only or maintenance puts its
// banner on the page at once, and every keyed message a page carries is told to the sender. The
// modules the shell builds are handed this path; none calls the platform another way. The
// connection owner is shown what each path answers its caller, after the session's refresh, so
// it reads the same failure the caller does.
import { CallKind, CallResult, createPlatformCall, PlatformCall, PlatformCallOptions } from "./platformCall.partial";
import type { ChatSession } from "./composables/useSession.partial";
import { closedGateOf } from "./errors.partial";
import { TimelineMessage } from "./types.partial";

/** What the call path reads from the shell. */
export type ShellCallDependencies = {
    fetch: (url: string, init: RequestInit) => Promise<Response>;
    projectUrl: string;
    publishableKey: string;

    /** The signed-in session, which holds the token, the routes and the service state. */
    session: Pick<ChatSession, "currentToken" | "settings" | "withFreshToken" | "applyServiceRefusal" | "endAt">;

    /** Puts the session's latest settings on the page: the banner and whether the composer is open. */
    showSettings: () => void;

    /** A keyed message a page carried, which settles the person's send it answers. */
    landed: (message: TimelineMessage) => void;

    /** Every message a page brings, as it arrives and before a view draws it. */
    paged: (messages: TimelineMessage[]) => void;

    /** Whether the shell has stopped or its session ended, after which nothing a page carries is settled. */
    isStopped: () => boolean;

    /** Shown every answer as the caller gets it, for the connection owner. */
    observe?: PlatformCallOptions["observe"];
};

/** The call path, as the shell hands it to its modules. */
export type ShellCall = {
    /** The platform's call path itself, for a call that must not wait on a token, as a page closing. */
    platform: PlatformCall;

    /**
     * Calls a platform function, refreshing once if the platform says the token has expired. A
     * refusal for read only or maintenance puts its banner on the page at once.
     */
    call: (name: string, args: Record<string, unknown>, callOptions?: { keepalive?: boolean, signal?: AbortSignal }) => Promise<CallResult>;

    /** The platform's own functions, through the same fresh token every other call has. */
    callFunction: PlatformCall["callFunction"];

    /** A refusal in the shape the classifier reads, for callers that throw it on. */
    thrown: (result: Extract<CallResult, { ok: false }>) => unknown;
};

/**
 * Creates the shell's one call path.
 *
 * @param dependencies What the call path reads from the shell.
 *
 * @returns The call path.
 */
export function createShellCall(dependencies: ShellCallDependencies): ShellCall {
    const { session, showSettings, isStopped } = dependencies;

    // Not shown to the owner itself: what a call answers is settled only after the session's
    // refresh, so each path below shows the owner its own answer.
    const raw = createPlatformCall({
        fetch: dependencies.fetch,
        projectUrl: dependencies.projectUrl,
        publishableKey: dependencies.publishableKey,
        currentToken: session.currentToken,
        routes: () => session.settings().routes
    });

    /** What a path answers its caller, shown to the connection owner as it is answered. */
    function answer(result: CallResult, kind: CallKind): CallResult {
        const settled = unendedSession(result);
        // Chat was turned off, or its service ended: a page that missed the news learns it here,
        // whichever call met it, and closes as one that heard it.
        const gate = settled.ok ? null : closedGateOf(settled.error.code);
        if (gate !== null) {
            session.endAt(gate);
        }
        dependencies.observe?.(settled, kind);
        return settled;
    }

    // The direct path, for a call that must not wait on a token, with the same answer as the others.
    const platform: PlatformCall = {
        call: async (name, args, callOptions) => answer(await raw.call(name, args, callOptions), "database"),
        callFunction: async (path, body, callOptions) => answer(await raw.callFunction(path, body, callOptions), "function")
    };

    /**
     * Calls a platform function, refreshing once if the platform says the token has expired. A
     * refusal for read only or maintenance puts its banner on the page at once, since the state
     * changed after the last exchange.
     */
    async function call(name: string, args: Record<string, unknown>, callOptions?: { keepalive?: boolean, signal?: AbortSignal }): Promise<CallResult> {
        const result = answer(await session.withFreshToken(
            () => raw.call(name, args, callOptions),
            isExpired
        ), "database");

        if (!result.ok && (result.error.code === "rpc.read_only" || result.error.code === "rpc.maintenance")) {
            session.applyServiceRefusal(result.error);
            showSettings();
        }

        if (result.ok) {
            reportPage(result.data);
        }

        return result;
    }

    /**
     * Hands on every message of a page, and tells the sender of every keyed one, whether or not a view keeps the page: a
     * page dropped because its thread was left, or its channel was left, still shows the message
     * was posted. The sender waits a turn, so a page a view does keep has already put the message in
     * place, and the pending row is never taken out before the message that replaces it is in.
     */
    function reportPage(data: unknown): void {
        const page = data as { messages?: unknown, root?: TimelineMessage | null } | null;
        const messages = page?.messages;
        if (!Array.isArray(messages)) {
            return;
        }
        dependencies.paged(page?.root ? [page.root, ...messages] : messages);

        const keyed = (messages as TimelineMessage[]).filter(m => typeof m?.id === "number" && !!m.client_key);
        if (keyed.length > 0) {
            // The turn can end after the shell stopped, when nothing it settles is on screen.
            setTimeout(() => {
                if (!isStopped()) {
                    keyed.forEach(m => dependencies.landed(m));
                }
            }, 0);
        }
    }

    /**
     * A token refused as past its time that the session could not refresh, while it still holds one, is
     * the outage the session is waiting out, not an ended session: it keeps a started chat's token
     * through an outage, and only a session that ended holds none. It answers as the platform being
     * unavailable, which another try can pass and the connection owner reads.
     */
    function unendedSession(result: CallResult): CallResult {
        if (result.ok || !isExpired(result) || session.currentToken() === null) {
            return result;
        }

        return { ...result, error: { code: "rpc.unavailable", severity: "failed" } };
    }

    /**
     * Whether the platform refused the token as past its time, which the session refreshes once for:
     * expired, or stale, from before chat was last turned off, when a new one says what holds now.
     */
    function isExpired(result: CallResult): boolean {
        return !result.ok && (result.error.code === "auth.expired" || result.error.code === "auth.stale_token");
    }

    /** A refusal in the shape the classifier reads, for callers that throw it on. */
    function thrown(result: Extract<CallResult, { ok: false }>): unknown {
        return { message: result.error.code, hint: result.error.text, status: result.status };
    }

    // The platform's own functions, through the same fresh token every other call has.
    const callFunction: PlatformCall["callFunction"] = async (path, body, callOptions) => answer(await session.withFreshToken(
        () => raw.callFunction(path, body, callOptions),
        isExpired
    ), "function");

    return { platform, call, callFunction, thrown };
}
