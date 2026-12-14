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
// modules the shell builds are handed this path; none calls the platform another way.
import { CallResult, createPlatformCall, PlatformCall, PlatformCallOptions } from "./platformCall.partial";
import type { ChatSession } from "./composables/useSession.partial";
import { TimelineMessage } from "./types.partial";

/** What the call path reads from the shell. */
export type ShellCallDependencies = {
    fetch: (url: string, init: RequestInit) => Promise<Response>;
    projectUrl: string;
    publishableKey: string;

    /** The signed-in session, which holds the token, the routes and the service state. */
    session: Pick<ChatSession, "currentToken" | "settings" | "withFreshToken" | "applyServiceRefusal">;

    /** Puts the session's latest settings on the page: the banner and whether the composer is open. */
    showSettings: () => void;

    /** A keyed message a page carried, which settles the person's send it answers. */
    landed: (message: TimelineMessage) => void;

    /** Whether the shell has stopped or its session ended, after which nothing a page carries is settled. */
    isStopped: () => boolean;

    /** Shown every answer, for the connection owner. */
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

    const platform = createPlatformCall({
        fetch: dependencies.fetch,
        projectUrl: dependencies.projectUrl,
        publishableKey: dependencies.publishableKey,
        currentToken: session.currentToken,
        routes: () => session.settings().routes,
        observe: dependencies.observe
    });

    /**
     * Calls a platform function, refreshing once if the platform says the token has expired. A
     * refusal for read only or maintenance puts its banner on the page at once, since the state
     * changed after the last exchange.
     */
    async function call(name: string, args: Record<string, unknown>, callOptions?: { keepalive?: boolean, signal?: AbortSignal }): Promise<CallResult> {
        const result = unendedSession(await session.withFreshToken(
            () => platform.call(name, args, callOptions),
            answer => !answer.ok && answer.error.code === "auth.expired"
        ));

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
     * Tells the sender of every keyed message in a page, whether or not a view keeps the page: a
     * page dropped because its thread was left, or its channel was left, still shows the message
     * was posted. It waits a turn, so a page a view does keep has already put the message in
     * place, and the pending row is never taken out before the message that replaces it is in.
     */
    function reportPage(data: unknown): void {
        const messages = (data as { messages?: unknown } | null)?.messages;
        if (!Array.isArray(messages)) {
            return;
        }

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
     * A token refused as expired that the session could not refresh, while it still holds one, is
     * the outage the session is waiting out, not an ended session: it keeps a started chat's token
     * through an outage, and only a session that ended holds none. It answers as the platform being
     * unavailable, which another try can pass and the connection owner reads.
     */
    function unendedSession(result: CallResult): CallResult {
        if (result.ok || result.error.code !== "auth.expired" || session.currentToken() === null) {
            return result;
        }

        return { ...result, error: { code: "rpc.unavailable", severity: "failed" } };
    }

    /** A refusal in the shape the classifier reads, for callers that throw it on. */
    function thrown(result: Extract<CallResult, { ok: false }>): unknown {
        return { message: result.error.code, hint: result.error.text, status: result.status };
    }

    // The platform's own functions, through the same fresh token every other call has.
    const callFunction: PlatformCall["callFunction"] = async (path, body, callOptions) => unendedSession(await session.withFreshToken(
        () => platform.callFunction(path, body, callOptions),
        answer => !answer.ok && answer.error.code === "auth.expired"
    ));

    return { platform, call, callFunction, thrown };
}
