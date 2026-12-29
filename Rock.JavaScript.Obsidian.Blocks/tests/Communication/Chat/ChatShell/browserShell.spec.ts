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
// Only Rock writes the sign-in mark. Cached pages and open tabs must read it afresh.
import { readFileSync } from "fs";
import { resolve } from "path";
import { createBrowserShellBuilder, desktopDeviceKey, probeHeartbeatWorker, pushTurnName, signOutMarkerPair } from "../../../../src/Communication/Chat/ChatShell/browserShell.partial";
import { browserSignInMark, signInMarkCookieName } from "../../../../src/Communication/Chat/ChatShell/signInMark.partial";
import { ShellOptions } from "../../../../src/Communication/Chat/ChatShell/shell.partial";
import { createDrafts } from "../../../../src/Communication/Chat/ChatShell/composables/useDrafts.partial";
import { createPushRegistration } from "../../../../src/Communication/Chat/ChatShell/composables/usePush.partial";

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
        set: (value: string) => {
            written.push(value);
            const pair = value.split(";")[0];
            const prefix = pair.split("=")[0] + "=";
            cookies = [...cookies.split("; ").filter(item => item && !item.startsWith(prefix)), pair].join("; ");
        }
    });
});

afterEach(() => {
    delete (document as unknown as { cookie?: string }).cookie;
});

describe("the sign-in mark", () => {
    const ann = "a0000001-0000-4000-8000-000000000000";
    const bob = "b0000001-0000-4000-8000-000000000000";
    const key = (owner: string) => `rock-chat:draft:church:${owner}:room`;
    const load = (owner: string) => createDrafts({
        storage: localStorage, tenantId: "church", personAliasGuid: owner, signInMark: browserSignInMark
    });

    test.each(["same", "another", "no mark"])("sign-out then %s before Ann returns", path => {
        localStorage.setItem(key(ann), JSON.stringify({ text: "Ann's", mentions: [], at: Date.now() }));
        localStorage.setItem(key(bob), JSON.stringify({ text: "Bob's", mentions: [], at: Date.now() }));
        cookies = "";
        if (path === "another") {
            cookies = `${signInMarkCookieName}=${bob}.kept`;
            expect(load(bob).of("room").text).toBe("Bob's");
        }
        if (path === "no mark") {
            expect(load(ann).of("room").text).toBe("");
        }
        cookies = `${signInMarkCookieName}=${ann}.session`;
        expect(load(ann).of("room").text).toBe(path === "same" ? "Ann's" : "");
        expect(localStorage.getItem(key(bob))).toBeNull();
        expect(written).toEqual([]);
    });

    test("a cached page cannot read the previous owner's draft or erase the new owner's", () => {
        localStorage.setItem(key(ann), JSON.stringify({ text: "Ann's", mentions: [], at: Date.now() }));
        localStorage.setItem(key(bob), JSON.stringify({ text: "Bob's", mentions: [], at: Date.now() }));
        cookies = `${signInMarkCookieName}=${bob}.kept`;
        expect(load(ann).of("room").text).toBe("");
        expect(load(bob).of("room").text).toBe("Bob's");
        localStorage.removeItem(key(bob));
    });

    test("closing a temporary session leaves no mark and a stale tab cannot put the words back", () => {
        cookies = `${signInMarkCookieName}=${ann}.session`;
        const page = load(ann);
        page.write("room", "unfinished");
        page.stop();
        const other = load(ann);
        expect(other.of("room").text).toBe("unfinished");
        other.write("room", "pending");
        cookies = "";
        expect(load(ann).of("room").text).toBe("");
        other.stop();
        expect(localStorage.getItem(key(ann))).toBeNull();
        expect(written).toEqual([]);
    });

    test("is the cookie Rock's sign-out expires, by the very name the server keeps", () => {
        const helper = readFileSync(resolve(__dirname, "../../../../../Rock/Communication/Chat/Platform/Session/ChatSessionHelper.cs"), "utf8");
        const serverName = /SignedInCookieName\s*=\s*"([^"]+)"/.exec(helper)?.[1];

        expect(serverName).toBeTruthy();
        expect(signInMarkCookieName).toBe(serverName);
    });

    test("uses only Rock's exact cookie name, owner and lifetime", () => {
        cookies = `other=1; ${signInMarkCookieName}_old=${ann}.kept; x${signInMarkCookieName}=${ann}.kept`;
        expect(browserSignInMark()).toBeNull();
        for (const value of ["1", "session", "bad.kept", ann + ".unknown"]) {
            cookies = `${signInMarkCookieName}=${value}`;
            expect(browserSignInMark()).toBeNull();
        }
        cookies = `other=1; ${signInMarkCookieName}=${ann}.kept; last=2`;
        expect(browserSignInMark()).toEqual({ owner: ann, kept: true });
        cookies = `${signInMarkCookieName}=${ann}.session`;
        expect(browserSignInMark()).toEqual({ owner: ann, kept: false });
        expect(written).toEqual([]);
    });
});

describe("the browser's push", () => {
    const owner = "a0000001-0000-4000-8000-000000000000";
    test.each(["Back", "open tab", "Back after sign-out", "sister site", "first chat"])("%s follows Rock's live sign-in", async path => {
        const restore = withWebPush();
        try {
            cookies = `${signInMarkCookieName}=${owner}.kept`;
            const cachedPage = { isSignInPersisted: true };
            const build = createBrowserShellBuilder({
                ...cachedPage,
                linkedChannelId: null, areSharedChannelsFilteredByCampus: false,
                notify: jest.fn(), announce: jest.fn(), invokeBlockAction: jest.fn(), mentionViews: {} as never
            });
            if (path === "Back after sign-out") {
                cookies = "";
            }
            if (path !== "open tab" && path !== "first chat") {
                cookies = `${signInMarkCookieName}=${owner}.session`;
            }
            if (path === "sister site") {
                cookies += "; rock_chat_push=device";
            }
            const options = build({ personAliasGuid: owner } as never) as unknown as ShellOptions;
            if (path === "Back after sign-out") {
                createDrafts({ storage: localStorage, tenantId: "church", personAliasGuid: owner, signInMark: options.signInMark! });
            }
            const call = jest.fn(async () => ({ ok: true as const, data: {} }));
            let choice: "on" | "off" | null = path === "first chat" ? null : "on";
            const start = () => createPushRegistration({
                ...options.push!,
                settings: () => ({ web: {}, vapid_key: "vapid", prompt: "offer" }),
                choice: { read: () => choice, write: value => { choice = value; } },
                registerWorker: jest.fn(async () => ({ active: { state: "activated" }, waiting: null, installing: null }) as never),
                getToken: async () => "device",
                call
            });
            const push = start();
            if (path === "first chat") {
                const drafts = () => createDrafts({ storage: localStorage, tenantId: "church", personAliasGuid: owner, signInMark: options.signInMark! });
                const first = drafts();
                first.write("room", "mine");
                first.stop();
                expect(drafts().of("room").text).toBe("mine");
                localStorage.removeItem(`rock-chat:draft:church:${owner}:room`);
                expect(push.isOffered()).toBe(true);
                await push.turnOn();
                expect(push.state()).toBe("on");
                const next = start();
                await next.start();
                expect(next.state()).toBe("on");
                expect(call).toHaveBeenCalledTimes(2);
                expect(call).toHaveBeenCalledWith("chat_register_device", { p_token: "device", p_platform: "web" });
                return;
            }
            if (path === "open tab") {
                cookies = `${signInMarkCookieName}=${owner}.session`;
            }
            if (path !== "open tab") {
                await push.start();
            }
            await push.turnOn();
            expect(call).not.toHaveBeenCalledWith("chat_register_device", expect.anything());
            if (path === "sister site") {
                expect(call).toHaveBeenCalledWith("chat_unregister_device", { p_token: "device" });
            }
            expect(written.some(value => value.startsWith(signInMarkCookieName + "="))).toBe(false);
            expect(push.state()).toBe("not_kept");
        }
        finally {
            restore();
        }
    });

    /** A browser with web push: a service worker container, notifications and a push manager. */
    function withWebPush(): () => void {
        const host = window as unknown as Record<string, unknown>;
        Object.defineProperty(navigator, "serviceWorker", { configurable: true, value: { getRegistration: async () => undefined } });
        host.Notification = { permission: "granted", requestPermission: jest.fn() };
        host.PushManager = function PushManager(): void { /* present is all push asks */ };
        return () => {
            delete (navigator as unknown as { serviceWorker?: unknown }).serviceWorker;
            delete host.Notification;
            delete host.PushManager;
        };
    }

    describe("this browser's address", () => {
        const scope = "/Scripts/Rock/Chat/";
        let restore: () => void;

        beforeEach(() => {
            restore = withWebPush();
        });

        afterEach(() => {
            restore();
            localStorage.removeItem(desktopDeviceKey);
        });

        /** Push as the block hands it to the shell, over a service worker container of the test's. */
        function pushOver(serviceWorker: Record<string, unknown>): NonNullable<ShellOptions["push"]> {
            Object.defineProperty(navigator, "serviceWorker", { configurable: true, value: serviceWorker });
            const options = createBrowserShellBuilder({
                linkedChannelId: null, areSharedChannelsFilteredByCampus: false, notify: jest.fn(),
                announce: jest.fn(), invokeBlockAction: jest.fn(), mentionViews: {} as never
            })({ personAliasGuid: owner } as never) as unknown as ShellOptions;
            return options.push!;
        }

        /** The worker container of a browser whose address ends as the test says. */
        function browser(unsubscribe: () => Promise<boolean> = async () => true): { container: { getRegistration: jest.Mock }, unsubscribe: jest.Mock, postMessage: jest.Mock, pushManager: { getSubscription: jest.Mock } } {
            const ends = jest.fn(unsubscribe);
            const postMessage = jest.fn();
            const pushManager = { getSubscription: jest.fn(async (): Promise<unknown> => ({ unsubscribe: ends })) };
            const getRegistration = jest.fn(async (): Promise<unknown> => ({ scope: window.location.origin + scope, active: { postMessage }, pushManager }));
            return { container: { getRegistration }, unsubscribe: ends, postMessage, pushManager };
        }

        test("ends where it is due, and only chat's own", async () => {
            const { container, unsubscribe, pushManager } = browser();
            const push = pushOver(container);

            await push.endAddress(() => false);
            expect(unsubscribe).not.toHaveBeenCalled();

            await push.endAddress(() => true);
            expect(container.getRegistration).toHaveBeenCalledWith(scope);
            expect(unsubscribe).toHaveBeenCalledTimes(1);

            // a church's site-wide worker, which the browser answers where chat has none
            container.getRegistration.mockResolvedValueOnce({ scope: window.location.origin + "/", pushManager });
            await push.endAddress(() => true);
            container.getRegistration.mockResolvedValueOnce(undefined);
            await push.endAddress(() => true);
            pushManager.getSubscription.mockResolvedValueOnce(null);
            await push.endAddress(() => true);
            expect(unsubscribe).toHaveBeenCalledTimes(1);
        });

        test("a browser that cannot find its worker fails only where there was something to end, and is asked all the same", async () => {
            const { container } = browser();
            const push = pushOver(container);
            container.getRegistration.mockRejectedValue(new Error("temporary"));

            await expect(push.endAddress(() => false)).resolves.toBeUndefined();
            const isDue = jest.fn(() => true);
            await expect(push.endAddress(isDue)).rejects.toThrow("temporary");
            expect(isDue).toHaveBeenCalledTimes(1);
        });

        test("a sign-out left unfinished ends it whoever asks, clears the last person's alerts and only then the marker", async () => {
            cookies = signOutMarkerPair;
            const { container, unsubscribe, postMessage } = browser();
            unsubscribe.mockRejectedValueOnce(new Error("blocked"));
            const push = pushOver(container);

            await expect(push.endAddress(() => false)).rejects.toThrow("blocked");
            expect(written).toEqual([]);

            await push.endAddress(() => false);
            expect(unsubscribe).toHaveBeenCalledTimes(2);
            expect(postMessage).toHaveBeenCalledWith({ type: "chat.push.dismiss" });
            expect(written).toEqual([expect.stringMatching(/^rock_chat_dismiss=.*path=\/.*max-age=0/)]);
        });

        test("the desktop app forgets its installation, on the page's word or an unfinished sign-out's", async () => {
            window.rockChatDesktop = {} as never;
            try {
                const push = pushOver({});
                for (const act of ["due", "sign-out"]) {
                    localStorage.setItem(desktopDeviceKey, "installation");
                    await push.endAddress(() => false);
                    expect(localStorage.getItem(desktopDeviceKey)).toBe("installation");
                    cookies = act === "sign-out" ? signOutMarkerPair : "";
                    await push.endAddress(() => act === "due");
                    expect(localStorage.getItem(desktopDeviceKey)).toBeNull();
                }
            }
            finally {
                delete window.rockChatDesktop;
            }
        });

        test.each(["Web Locks", "a browser without them"])("one turn at a time, the question asked within it (%s)", async kind => {
            let last: Promise<unknown> = Promise.resolve();
            const request = jest.fn((_name: string, work: () => Promise<void>) => last = last.then(work));
            if (kind === "Web Locks") {
                Object.defineProperty(navigator, "locks", { configurable: true, value: { request } });
            }
            try {
                let end!: (value: boolean) => void;
                const { container } = browser(() => new Promise<boolean>(done => end = done));
                const push = pushOver(container);
                const first = push.endAddress(() => true);
                await new Promise(done => setTimeout(done));
                const isDue = jest.fn(() => false);
                const second = push.endAddress(isDue);
                await new Promise(done => setTimeout(done));
                expect(isDue).not.toHaveBeenCalled();

                end(true);
                await Promise.all([first, second]);
                expect(isDue).toHaveBeenCalledTimes(1);
                expect(request.mock.calls.map(call => call[0])).toEqual(kind === "Web Locks" ? [pushTurnName, pushTurnName] : []);
            }
            finally {
                delete (navigator as unknown as { locks?: unknown }).locks;
            }
        });

        test("somebody else is signed in only where the mark names them", () => {
            const push = pushOver({});
            for (const [mark, isAnother] of [["", false], [`${owner}.kept`, false], [`${owner}.session`, false],
                ["b0000001-0000-4000-8000-000000000000.kept", true], ["b0000001-0000-4000-8000-000000000000.session", true]] as const) {
                cookies = mark ? `${signInMarkCookieName}=${mark}` : "";
                expect(push.isAnotherSignedIn()).toBe(isAnother);
            }
        });

        test("Rock's marker and its script use the very names chat does", () => {
            const root = resolve(__dirname, "../../../../../");
            const helper = readFileSync(resolve(root, "Rock/Communication/Chat/Platform/Session/ChatSessionHelper.cs"), "utf8");
            const script = readFileSync(resolve(root, "RockWeb/Scripts/Rock/Chat/chatPushDismiss.js"), "utf8");

            expect(/DismissCookieName\s*=\s*"([^"]+)"/.exec(helper)?.[1] + "=1").toBe(signOutMarkerPair);
            for (const name of [pushTurnName, desktopDeviceKey, signOutMarkerPair]) {
                expect(script).toContain(name);
            }
        });
    });

    test("a remembered login after a lapsed short login enables only the current owner", () => {
        const restore = withWebPush();
        try {
            cookies = `${signInMarkCookieName}=${owner}.session`;
            const options = createBrowserShellBuilder({
                linkedChannelId: null, areSharedChannelsFilteredByCampus: false, notify: jest.fn(),
                announce: jest.fn(), invokeBlockAction: jest.fn(), mentionViews: {} as never
            })({ personAliasGuid: owner } as never) as unknown as ShellOptions;
            expect(options.push?.isSignInKept()).toBe(false);
            cookies = `${signInMarkCookieName}=${owner}.kept`;
            expect(options.push?.isSignInKept()).toBe(true);
            cookies = `${signInMarkCookieName}=b0000001-0000-4000-8000-000000000000.kept`;
            expect(options.push?.isSignInKept()).toBe(false);
            cookies = "";
            expect(options.push?.isSignInKept()).toBe(false);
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
            notify: jest.fn(),
            invokeBlockAction,
            mentionViews: {} as never
        });

        return { options: build({ personAliasGuid: "ann" } as never) as unknown as ShellOptions, invokeBlockAction };
    }

    test.each([
        ["StartDirectMessage", (o: ShellOptions) => o.startDirectMessage?.(["bo"])],
        ["JoinChannel", (o: ShellOptions) => o.joinChannel?.("c1")],
        ["LeaveChannel", (o: ShellOptions) => o.leaveChannel?.("c1")],
        ["AddMembers", (o: ShellOptions) => o.addMembers?.("c1", ["bo"])],
        ["RemoveMember", (o: ShellOptions) => o.removeMember?.("c1", "bo", null)],
        ["RenameConversation", (o: ShellOptions) => o.renameConversation?.("c1", "Name")],
        ["GetMemberRights", (o: ShellOptions) => o.getMemberRights?.("c1")],
        ["GetProfileDetails", (o: ShellOptions) => o.getProfileDetails?.("bo")],
        ["EnsurePerson", (o: ShellOptions) => o.ensurePerson?.()],
        ["MintChurchToken", (o: ShellOptions) => o.mintChurchToken()],
        ["EndMyDesktopSignIns", (o: ShellOptions) => o.endDesktopSignIns?.()]
    ])("%s names the person the page opened for", async (action, ask) => {
        const { options, invokeBlockAction } = optionsAnswering({ isSuccess: true, data: { code: "person_changed" } });
        await ask(options);
        expect(invokeBlockAction).toHaveBeenCalledWith(action, expect.objectContaining({ callerPersonAliasGuid: "ann" }));
    });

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

    // Another window of the same browser can sign someone else in while this one stays visible,
    // and the request carries the new sign-in, so each change names the person the window shows.
    test.each(["profile_details", "open_dm"] as const)("a %s change names the person the window shows, and Rock's refusal for anyone else comes back in its words", async setting => {
        const invokeBlockAction = jest.fn(async () => ({ isSuccess: true, statusCode: 200, data: { code: "door.not_allowed", isPending: false, message: "Your chat session has ended. Refresh the page to continue." } }));
        const build = createBrowserShellBuilder({
            linkedChannelId: null,
            areSharedChannelsFilteredByCampus: false,
            notify: jest.fn(),
            invokeBlockAction,
            mentionViews: {} as never
        });
        const options = build({ personAliasGuid: "ann-alias" } as never) as unknown as ShellOptions;

        expect(await options.savePersonSetting?.(setting, true)).toEqual({ code: "door.not_allowed", isPending: false, message: "Your chat session has ended. Refresh the page to continue." });
        expect(invokeBlockAction).toHaveBeenCalledWith("SavePersonSetting", { setting, value: true, personAliasGuid: "ann-alias" });
    });

    // A sign-in page or a proxy's page comes back as a 200 too, so only Rock's own word that the
    // sign-ins ended counts as that.
    test.each([
        ["Rock's word", { isSuccess: true, statusCode: 200, data: true }, "ok"],
        ["a page in the answer's place", { isSuccess: true, statusCode: 200, data: "<html></html>" }, "door.unavailable"],
        ["an empty answer", { isSuccess: true, statusCode: 200, data: null }, "door.unavailable"],
        ["a fault", { isSuccess: false, statusCode: 503, data: null }, "door.unavailable"],
        ["no answer at all", { isSuccess: false, statusCode: 0, data: null }, "door.unreachable"]
    ])("ending the desktop sign-ins takes %s as %p", async (_name, answer, code) => {
        const { options, invokeBlockAction } = optionsAnswering(answer);

        expect(await options.endDesktopSignIns?.()).toEqual({ code });
        expect(invokeBlockAction).toHaveBeenCalledWith("EndMyDesktopSignIns", { callerPersonAliasGuid: "ann" });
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
        const options = createBrowserShellBuilder({ linkedChannelId: null, areSharedChannelsFilteredByCampus: false, notify: jest.fn(), invokeBlockAction: jest.fn(), mentionViews: {} as never } as never)({}) as unknown as ShellOptions;

        expect(options.probeWorker).toBe(probeHeartbeatWorker);
    });
});
