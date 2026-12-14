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
// The sign-in mark as the browser keeps it: a cookie Rock's sign-out expires by name, read among
// the page's other cookies, and written to last no longer than the sign-in it marks. And the
// browser's push as the block hands it to the shell, told whether the sign-in is kept.
import { readFileSync } from "fs";
import { resolve } from "path";
import { browserSignInMark, createBrowserShellBuilder, probeHeartbeatWorker, signInMarkCookieName } from "../../../../src/Communication/Chat/ChatShell/browserShell.partial";
import { ShellOptions } from "../../../../src/Communication/Chat/ChatShell/shell.partial";

// The shell the builder makes is the options it was handed, so a test reads what the block passes.
jest.mock("../../../../src/Communication/Chat/ChatShell/shell.partial", () => ({
    createChatShell: (options: unknown) => options
}));

/** Every cookie the page writes, as written, while the test runs. */
let written: string[] = [];

/** What the page's cookies read as. */
let cookies = "";

beforeEach(() => {
    written = [];
    cookies = "";
    Object.defineProperty(document, "cookie", {
        configurable: true,
        get: () => cookies,
        set: (value: string) => void written.push(value)
    });
});

afterEach(() => {
    delete (document as unknown as { cookie?: string }).cookie;
});

describe("the sign-in mark", () => {
    test("is the cookie Rock's sign-out expires, by the very name the server keeps", () => {
        const helper = readFileSync(resolve(__dirname, "../../../../../Rock/Communication/Chat/Platform/Session/ChatSessionHelper.cs"), "utf8");
        const serverName = /SignedInCookieName\s*=\s*"([^"]+)"/.exec(helper)?.[1];

        expect(serverName).toBeTruthy();
        expect(signInMarkCookieName).toBe(serverName);
    });

    test("is set only when the page carries a cookie of exactly its name", () => {
        const mark = browserSignInMark(true);

        cookies = "";
        expect(mark.isSet()).toBe(false);

        cookies = `other=1; ${signInMarkCookieName}_old=1; x${signInMarkCookieName}=1`;
        expect(mark.isSet()).toBe(false);

        cookies = `other=1; ${signInMarkCookieName}=1; last=2`;
        expect(mark.isSet()).toBe(true);

        cookies = `${signInMarkCookieName}=1`;
        expect(mark.isSet()).toBe(true);
    });

    test("lasts a year, at the site's root, for a sign-in kept across browser restarts", () => {
        browserSignInMark(true).set();

        expect(written).toHaveLength(1);
        expect(written[0]).toMatch(new RegExp(`^${signInMarkCookieName}=1; path=/; max-age=31536000; SameSite=Lax`));
    });

    test("ends with the browser session for a sign-in that does, so closing the browser forgets the drafts", () => {
        browserSignInMark(false).set();

        expect(written).toHaveLength(1);
        expect(written[0]).toMatch(new RegExp(`^${signInMarkCookieName}=1; path=/; SameSite=Lax`));
        expect(written[0]).not.toContain("max-age");
        expect(written[0]).not.toContain("expires");
    });
});

describe("the browser's push", () => {
    /** A browser with web push: a service worker container, notifications and a push manager. */
    function withWebPush(): () => void {
        const host = window as unknown as Record<string, unknown>;
        Object.defineProperty(navigator, "serviceWorker", { configurable: true, value: {} });
        host.Notification = { permission: "granted", requestPermission: jest.fn() };
        host.PushManager = function PushManager(): void { /* present is all push asks */ };
        return () => {
            delete (navigator as unknown as { serviceWorker?: unknown }).serviceWorker;
            delete host.Notification;
            delete host.PushManager;
        };
    }

    test.each([true, false])("is told whether the sign-in is kept (%s), which alone decides whether it may register", isSignInPersisted => {
        const restore = withWebPush();
        try {
            const build = createBrowserShellBuilder({
                linkedChannelId: null,
                areSharedChannelsFilteredByCampus: false,
                isSignInPersisted,
                notify: jest.fn(),
                invokeBlockAction: jest.fn(),
                mentionViews: {} as never
            });

            const options = build({} as never) as unknown as ShellOptions;

            expect(options.push).toBeDefined();
            expect(options.push?.isSignInKept).toBe(isSignInPersisted);
        }
        finally {
            restore();
        }
    });
});

describe("Rock's doors", () => {
    /** The shell's options as the block builds them over an action that answers as given. */
    function optionsAnswering(answer: unknown): { options: ShellOptions, invokeBlockAction: jest.Mock } {
        const invokeBlockAction = jest.fn(async () => answer);
        const build = createBrowserShellBuilder({
            linkedChannelId: null,
            areSharedChannelsFilteredByCampus: false,
            isSignInPersisted: false,
            notify: jest.fn(),
            invokeBlockAction,
            mentionViews: {} as never
        });

        return { options: build({} as never) as unknown as ShellOptions, invokeBlockAction };
    }

    test.each([
        ["JoinChannel", (o: ShellOptions) => o.joinChannel?.("c1")],
        ["LeaveChannel", (o: ShellOptions) => o.leaveChannel?.("c1")],
        ["RenameConversation", (o: ShellOptions) => o.renameConversation?.("c1", "Name")]
    ])("%s goes through the one membership door: Rock's answer as given, a fault as unavailable and no answer at all as unreached, with no words of its own", async (action, ask) => {
        const answered = optionsAnswering({ isSuccess: true, data: { code: "ok", message: null, isPending: true } });
        expect(await ask(answered.options)).toEqual({ code: "ok", message: null, isPending: true });
        expect(answered.invokeBlockAction).toHaveBeenCalledWith(action, expect.objectContaining({ channelGuid: "c1" }));

        const faulted = optionsAnswering({ isSuccess: false, statusCode: 500, data: null, errorMessage: null });
        expect(await ask(faulted.options)).toEqual({ code: "door.unavailable", message: null, isPending: false });

        // status 0 is no answer at all, so it may be the connection
        const unanswered = optionsAnswering({ isSuccess: false, statusCode: 0, data: null, errorMessage: null });
        expect(await ask(unanswered.options)).toEqual({ code: "door.unreachable", message: null, isPending: false });
    });

    test("every other door answers no answer at all as unreached too, and a fault as unavailable", async () => {
        const unanswered = optionsAnswering({ isSuccess: false, statusCode: 0, data: null, errorMessage: null }).options;
        expect(await unanswered.addMembers?.("c1", ["p1"])).toEqual({ code: "door.unreachable", message: null, isPending: false });
        expect(await unanswered.removeMember?.("c1", "p1", null)).toEqual({ code: "door.unreachable", message: null, isPending: false });
        expect(await unanswered.savePersonSetting?.("receive_from_anyone" as never, true)).toEqual({ code: "door.unreachable", message: null, isPending: false });
        expect(await unanswered.startDirectMessage?.(["p1"])).toEqual({ code: "door.unreachable", channelGuid: null, isPending: false, message: null, personAliasGuid: null });

        const faulted = optionsAnswering({ isSuccess: false, statusCode: 503, data: null, errorMessage: null }).options;
        expect(await faulted.savePersonSetting?.("receive_from_anyone" as never, true)).toEqual({ code: "door.unavailable", message: null, isPending: false });
    });

    // No call waits forever: a door Rock has not answered in 15 seconds decided nothing the
    // person can see, so it answers as unreached, which they may ask again.
    test("a door Rock has not answered in 15 seconds answers as unreached, and not a moment before", async () => {
        jest.useFakeTimers();
        try {
            const invokeBlockAction = jest.fn(() => new Promise(() => undefined));
            const options = createBrowserShellBuilder({
                linkedChannelId: null,
                areSharedChannelsFilteredByCampus: false,
                isSignInPersisted: false,
                notify: jest.fn(),
                invokeBlockAction,
                mentionViews: {} as never
            } as never)({} as never) as unknown as ShellOptions;
            let answer: unknown = "waiting";
            void options.joinChannel?.("c1").then(result => answer = result);

            await jest.advanceTimersByTimeAsync(14_999);
            expect(answer).toBe("waiting");

            await jest.advanceTimersByTimeAsync(1);
            expect(answer).toEqual({ code: "door.unreachable", message: null, isPending: false });
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("a conversation Rock did not answer for leaves its words to the one error voice, which says Couldn't start the conversation", async () => {
        const { options } = optionsAnswering({ isSuccess: false, statusCode: 500, data: null, errorMessage: null });

        expect(await options.startDirectMessage?.(["p1"])).toEqual({
            code: "door.unavailable",
            channelGuid: null,
            isPending: false,
            message: null,
            personAliasGuid: null
        });
    });
});

// A page whose site blocks workers keeps the heartbeat on the page: supabase-js disconnects on a
// worker's error, so a worker is used only where a throwaway one ran.
describe("the heartbeat's worker probe", () => {
    const realWorker = (global as { Worker?: unknown }).Worker;
    const realCreate = URL.createObjectURL;
    const realRevoke = URL.revokeObjectURL;

    type Behaviour = "answers" | "errors" | "throws" | "silent";

    function fakeWorker(behaviour: Behaviour): { terminated: () => number } {
        let terminated = 0;
        (global as { Worker?: unknown }).Worker = class {
            onmessage: ((event: unknown) => void) | null = null;
            onerror: ((event: unknown) => void) | null = null;
            constructor() {
                if (behaviour === "throws") {
                    throw new Error("SecurityError: workers are blocked");
                }
                setTimeout(() => {
                    if (behaviour === "answers") {
                        this.onmessage?.({ data: "ran" });
                    }
                    else if (behaviour === "errors") {
                        this.onerror?.({ message: "blocked" });
                    }
                }, 10);
            }
            terminate(): void {
                terminated++;
            }
        };
        return { terminated: () => terminated };
    }

    beforeEach(() => {
        jest.useFakeTimers();
        URL.createObjectURL = () => "blob:probe";
        URL.revokeObjectURL = () => undefined;
    });

    afterEach(() => {
        jest.useRealTimers();
        (global as { Worker?: unknown }).Worker = realWorker;
        URL.createObjectURL = realCreate;
        URL.revokeObjectURL = realRevoke;
    });

    test.each([
        ["answers", true],
        ["errors", false],
        ["throws", false],
        ["silent", false]
    ] as Array<[Behaviour, boolean]>)("a worker that %s gives %p, and is ended", async (behaviour, isWorker) => {
        const worker = fakeWorker(behaviour);

        const probing = probeHeartbeatWorker();
        await jest.advanceTimersByTimeAsync(5_000);

        await expect(probing).resolves.toBe(isWorker);
        expect(worker.terminated()).toBe(behaviour === "throws" ? 0 : 1);
    });

    test("a browser without workers gives false", async () => {
        delete (global as { Worker?: unknown }).Worker;

        await expect(probeHeartbeatWorker()).resolves.toBe(false);
    });

    test("the block hands the probe to the shell", () => {
        const options = createBrowserShellBuilder({ linkedChannelId: null, areSharedChannelsFilteredByCampus: false, isSignInPersisted: false, notify: jest.fn(), invokeBlockAction: jest.fn(), mentionViews: {} as never } as never)({}) as unknown as ShellOptions;

        expect(options.probeWorker).toBe(probeHeartbeatWorker);
    });
});
