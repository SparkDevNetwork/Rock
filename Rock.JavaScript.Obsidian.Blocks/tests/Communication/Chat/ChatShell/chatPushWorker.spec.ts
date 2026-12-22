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
// The push worker is a plain script the browser loads by URL, outside every page, so it is read
// from disk and run here against a fake worker scope. It shows only what the push carries, asks
// a focused window whether that channel is already on screen before showing anything, keeps the
// app badge at the count a mention push carries, and opens the channel when tapped.
import { readFileSync } from "fs";
import { resolve } from "path";

const workerPath = resolve(__dirname, "../../../../../RockWeb/Scripts/Rock/Chat/chatPushWorker.js");

type Shown = { title: string, options: Record<string, unknown> };
type Listener = (event: Record<string, unknown>) => void;

/** A window of the site as the worker sees it through clients.matchAll. */
type FakeWindow = {
    url: string,
    focused: boolean,
    posted: unknown[],
    focus: jest.Mock,
    postMessage: (message: unknown, transfer?: FakePort[]) => void
};

/** One end of a fake MessageChannel; posting on one end calls the other's onmessage. */
type FakePort = { onmessage: ((event: { data: unknown }) => void) | null, other?: FakePort, postMessage: (data: unknown) => void, close: jest.Mock };

class FakeMessageChannel {
    /** Every channel the worker made since it was last loaded, so a test can see what it closed. */
    static made: FakeMessageChannel[] = [];

    port1: FakePort;
    port2: FakePort;

    constructor() {
        const make = (): FakePort => {
            const port: FakePort = {
                onmessage: null,
                postMessage: (data: unknown) => port.other?.onmessage?.({ data }),
                close: jest.fn()
            };
            return port;
        };
        this.port1 = make();
        this.port2 = make();
        this.port1.other = this.port2;
        this.port2.other = this.port1;
        FakeMessageChannel.made.push(this);
    }
}

/** A window that answers the worker's question the way the test tells it to, or never. */
function chatWindow(url: string, focused: boolean, answer: ((message: Record<string, unknown>) => unknown) | null): FakeWindow {
    const window: FakeWindow = {
        url,
        focused,
        posted: [],
        focus: jest.fn(async () => window),
        postMessage: (message: unknown, transfer?: FakePort[]) => {
            window.posted.push(message);
            const port = transfer?.[0];
            if (port && answer) {
                port.postMessage(answer(message as Record<string, unknown>));
            }
        }
    };
    return window;
}

/** Loads the worker into a fresh fake scope. */
function loadWorker(options: { windows?: FakeWindow[], hasBadge?: boolean, page?: string } = {}) {
    const listeners: Record<string, Listener> = {};
    const shown: Shown[] = [];
    const badges: number[] = [];
    const opened: string[] = [];
    const timers: Array<{ callback: () => void, milliseconds: number }> = [];
    const windows = options.windows ?? [];
    const page = options.page ?? "/chat";
    FakeMessageChannel.made = [];

    const navigator: Record<string, unknown> = {};
    if (options.hasBadge !== false) {
        navigator.setAppBadge = jest.fn(async (count: number) => {
            badges.push(count);
        });
    }

    const self = {
        location: { href: `https://church.example/Scripts/Rock/Chat/chatPushWorker.js?page=${encodeURIComponent(page)}`, origin: "https://church.example" },
        navigator,
        addEventListener: (type: string, listener: Listener) => {
            listeners[type] = listener;
        },
        skipWaiting: jest.fn(),
        registration: {
            getNotifications: jest.fn(async (): Promise<{ close: () => void }[]> => []),
            showNotification: jest.fn(async (title: string, notificationOptions: Record<string, unknown>) => {
                shown.push({ title, options: notificationOptions });
            })
        },
        clients: {
            matchAll: jest.fn(async () => windows),
            openWindow: jest.fn(async (url: string) => {
                opened.push(url);
                return null;
            }),
            claim: jest.fn(async () => undefined)
        }
    };

    const setTimeoutFake = (callback: () => void, milliseconds: number): number => {
        timers.push({ callback, milliseconds });
        return timers.length;
    };

    // eslint-disable-next-line @typescript-eslint/no-implied-eval
    new Function("self", "MessageChannel", "setTimeout", "clearTimeout", readFileSync(workerPath, "utf8"))(
        self, FakeMessageChannel, setTimeoutFake, () => undefined);

    /** Fires an event and returns the promise it handed to waitUntil. */
    const fire = (type: string, event: Record<string, unknown>): Promise<unknown> => {
        let work: Promise<unknown> = Promise.resolve();
        listeners[type]({ ...event, waitUntil: (promise: Promise<unknown>) => { work = promise; } });
        return work;
    };

    const push = (payload: unknown): Promise<unknown> => fire("push", { data: { json: () => payload } });

    return { self, listeners, shown, badges, opened, timers, push, fire };
}

/** A push as push-dispatch sends a web device one. */
function payload(data: Record<string, string>, notification = { title: "Youth Team", body: "Ted Decker: see you at 6" }) {
    return {
        notification,
        data: { message_id: "981", channel_id: "6f1c2a9e-0000-4000-8000-000000000001", parent_id: "", in_channel: "true", reason: "message", ...data }
    };
}

/** Lets every queued promise settle. */
async function settle(): Promise<void> {
    for (let i = 0; i < 10; i++) {
        await Promise.resolve();
    }
}

describe("the Rock page completing a sign-out", () => {
    const origin = "https://church.example";
    const scope = origin + "/Scripts/Rock/Chat/";
    const scriptURL = scope + "chatPushWorker.js?page=%2Fchat";

    function page(cookie: string, serviceWorker: unknown, locks?: unknown) {
        const document = { cookie };
        const script = readFileSync(resolve(workerPath, "../chatPushDismiss.js"), "utf8");
        // eslint-disable-next-line @typescript-eslint/no-implied-eval
        const run = new Function("navigator", "document", "location", script);
        return { document, load: () => run({ serviceWorker, locks }, document, { origin }) };
    }

    /** A registration's push manager holding one address, recording when it ends. */
    function pushManager(unsubscribe: () => Promise<boolean>): unknown {
        return { getSubscription: async () => ({ unsubscribe }) };
    }

    test("a landing page outside chat clears the alerts, ends the browser's address and only then consumes the marker", async () => {
        const postMessage = jest.fn();
        let end!: (value: boolean) => void;
        const unsubscribe = jest.fn(() => new Promise<boolean>(done => end = done));
        const getRegistration = jest.fn().mockResolvedValue({ scope, active: { scriptURL, postMessage }, pushManager: pushManager(unsubscribe) });
        const landing = page("other=1; rock_chat_dismiss=1; more=2", { getRegistration });
        expect(landing.load()).toBeUndefined();
        await settle();
        expect(unsubscribe).toHaveBeenCalledTimes(1);
        // a page closed here leaves the marker, so the next one finishes
        expect(landing.document.cookie).toBe("other=1; rock_chat_dismiss=1; more=2");

        end(true);
        await settle();
        expect(landing.document.cookie).toMatch(/^rock_chat_dismiss=;.*max-age=0.*path=\//i);
        landing.load();
        await settle();
        expect(unsubscribe).toHaveBeenCalledTimes(1);
        expect(getRegistration).toHaveBeenCalledTimes(1);
        expect(getRegistration).toHaveBeenCalledWith("/Scripts/Rock/Chat/");
        expect(postMessage).toHaveBeenCalledTimes(1);
        expect(postMessage).toHaveBeenCalledWith({ type: "chat.push.dismiss" });
    });

    test("an address the browser would not end keeps the marker for the next page", async () => {
        const getRegistration = jest.fn().mockResolvedValue({ scope, active: null, pushManager: pushManager(async () => {
            throw new Error("blocked");
        }) });
        const landing = page("rock_chat_dismiss=1", { getRegistration });
        landing.load();
        await settle();
        expect(landing.document.cookie).toBe("rock_chat_dismiss=1");
    });

    test("the page takes its turn at the address under chat's own name and asks again in it, so one chat finished and gave the next person stays", async () => {
        const unsubscribe = jest.fn(async () => true);
        const getRegistration = jest.fn().mockResolvedValue({ scope, active: null, pushManager: pushManager(unsubscribe) });
        let turn!: () => Promise<void>;
        const request = jest.fn((_name: string, work: () => Promise<void>) => {
            turn = work;
            return Promise.resolve();
        });
        const landing = page("rock_chat_dismiss=1", { getRegistration }, { request });
        landing.load();
        await settle();
        expect(request).toHaveBeenCalledWith("rock-chat:push", expect.any(Function));
        expect(unsubscribe).not.toHaveBeenCalled();

        landing.document.cookie = "rock_chat_signed_in=next.kept";
        await turn();
        expect(unsubscribe).not.toHaveBeenCalled();
        expect(landing.document.cookie).toBe("rock_chat_signed_in=next.kept");
    });

    test("a page whose sign-out another tab finished takes no turn, so a sign-out during the wait keeps its marker for the next page", async () => {
        const unsubscribe = jest.fn(async () => true);
        const getRegistration = jest.fn().mockResolvedValue({ scope, active: null, pushManager: pushManager(unsubscribe) });
        const turns: Array<() => Promise<void>> = [];
        const request = (_name: string, work: () => Promise<void>): Promise<void> => {
            turns.push(work);
            return Promise.resolve();
        };
        const landing = page("rock_chat_signed_in=ann.kept", { getRegistration }, { request });
        landing.load();
        await settle();

        landing.document.cookie = "rock_chat_dismiss=1";
        await Promise.all(turns.splice(0).map(turn => turn()));
        expect(landing.document.cookie).toBe("rock_chat_dismiss=1");

        landing.load();
        await settle();
        await Promise.all(turns.map(turn => turn()));
        expect(unsubscribe).toHaveBeenCalledTimes(1);
        expect(landing.document.cookie).toMatch(/max-age=0/i);
    });

    // The next person must not register the installation the last one's late release still names.
    test("the desktop app's installation is forgotten with the marker, though the app has no worker", async () => {
        localStorage.setItem("rock-chat:desktop-device", "the last person's");
        const landing = page("rock_chat_dismiss=1", { getRegistration: async () => undefined });
        landing.load();
        await settle();
        expect(localStorage.getItem("rock-chat:desktop-device")).toBeNull();
        expect(landing.document.cookie).toMatch(/max-age=0/i);
    });

    test("no marker, missing or blocked workers and unrelated registrations cause no message and end no address", async () => {
        const postMessage = jest.fn();
        const unsubscribe = jest.fn();
        const none = { getSubscription: async () => null };
        const getRegistration = jest.fn()
            .mockResolvedValueOnce(undefined)
            .mockResolvedValueOnce({ scope, active: null, pushManager: none })
            .mockResolvedValueOnce({ scope: origin + "/", active: { scriptURL, postMessage }, pushManager: pushManager(unsubscribe) })
            .mockResolvedValueOnce({ scope, active: { scriptURL: scope + "other.js", postMessage }, pushManager: none })
            .mockRejectedValueOnce(new Error("blocked"));
        page("other_rock_chat_dismiss=1", { getRegistration }).load();
        expect(getRegistration).not.toHaveBeenCalled();
        page("rock_chat_dismiss=1", undefined).load();
        for (let i = 0; i < 5; i++) {
            page("rock_chat_dismiss=1", { getRegistration }).load();
        }
        await settle();
        expect(getRegistration).toHaveBeenCalledTimes(5);
        expect(postMessage).not.toHaveBeenCalled();
        expect(unsubscribe).not.toHaveBeenCalled();
    });
});

describe("the push worker", () => {
    test("sign-out closes this registration’s history and stops a pending push", async () => {
        const worker = loadWorker();
        const notes = [{ close: jest.fn() }, { close: jest.fn() }];
        worker.self.registration.getNotifications.mockResolvedValue(notes);
        await worker.fire("message", { data: { type: "unrelated" } });
        expect(worker.self.registration.getNotifications).not.toHaveBeenCalled();
        const pending = worker.push(payload({}));
        await worker.fire("message", { data: { type: "chat.push.dismiss" } });
        await pending;
        for (const note of notes) {
            expect(note.close).toHaveBeenCalledTimes(1);
        }
        expect(worker.shown).toHaveLength(0);
        await worker.push(payload({}));
        expect(worker.shown).toHaveLength(1);
    });

    test("dismiss waits for a banner already handed to the browser", async () => {
        const worker = loadWorker();
        let finish!: () => void;
        worker.self.registration.showNotification.mockReturnValueOnce(new Promise(resolve => {
            finish = resolve;
        }));
        const pending = worker.push(payload({}));
        await settle();
        expect(worker.self.registration.showNotification).toHaveBeenCalled();
        const clearing = worker.fire("message", { data: { type: "chat.push.dismiss" } });
        await settle();
        expect(worker.self.registration.getNotifications).not.toHaveBeenCalled();
        finish();
        await Promise.all([pending, clearing]);
        expect(worker.self.registration.getNotifications).toHaveBeenCalledTimes(1);
    });

    test("shows exactly the title and body the push carries, tagged by the message so an edit's push replaces it", async () => {
        const worker = loadWorker();

        await worker.push(payload({ face: "https://church.example/photo.jpg" }));

        expect(worker.shown).toEqual([{
            title: "Youth Team",
            options: expect.objectContaining({
                body: "Ted Decker: see you at 6",
                tag: "981",
                icon: "https://church.example/photo.jpg"
            })
        }]);
    });

    test("takes the tag from a push that carries one and alerts again when it asks to, so each reactor's banner sounds", async () => {
        const worker = loadWorker();

        await worker.push(payload(
            { reason: "reaction", tag: "reaction:981", renotify: "true", face: "https://church.example/ted.jpg" },
            { title: "Ted Decker reacted 👍", body: "see you at 6" }));

        expect(worker.shown).toEqual([{
            title: "Ted Decker reacted 👍",
            options: expect.objectContaining({ body: "see you at 6", tag: "reaction:981", renotify: true })
        }]);
    });

    test("a push with no tag of its own is tagged by its message and does not ask to alert again", async () => {
        const worker = loadWorker();

        await worker.push(payload({}));

        expect(worker.shown[0].options.tag).toBe("981");
        expect(worker.shown[0].options.renotify).toBeUndefined();
    });

    test("with no window of the site in front, shows at once without asking anything", async () => {
        const background = chatWindow("https://church.example/chat", false, () => ({ open: true }));
        const worker = loadWorker({ windows: [background] });

        await worker.push(payload({}));

        expect(background.posted).toEqual([]);
        expect(worker.timers).toEqual([]);
        expect(worker.shown).toHaveLength(1);
    });

    test("hides the banner when a focused window says that channel is on screen", async () => {
        const front = chatWindow("https://church.example/chat", true, message => ({ open: message.channel_id === "6f1c2a9e-0000-4000-8000-000000000001" }));
        const worker = loadWorker({ windows: [front] });

        await worker.push(payload({}));

        expect(front.posted).toEqual([{ type: "chat.push.is-open", channel_id: "6f1c2a9e-0000-4000-8000-000000000001" }]);
        expect(worker.shown).toEqual([]);
    });

    test("shows the banner when the focused window has another channel open", async () => {
        const front = chatWindow("https://church.example/chat", true, () => ({ open: false }));
        const worker = loadWorker({ windows: [front] });

        await worker.push(payload({}));

        expect(worker.shown).toHaveLength(1);
    });

    test("hides a thread-only reply when a focused window says its thread is open, asking by the reply's root", async () => {
        const front = chatWindow("https://church.example/chat", true, message => ({ open: message.root_id === "970" }));
        const worker = loadWorker({ windows: [front] });

        await worker.push(payload({ message_id: "981", parent_id: "970", in_channel: "false", reason: "thread" }));

        expect(front.posted).toEqual([{ type: "chat.push.is-open", channel_id: "6f1c2a9e-0000-4000-8000-000000000001", root_id: "970" }]);
        expect(worker.shown).toEqual([]);
    });

    test("shows a thread-only reply when the focused window has its channel open but not its thread", async () => {
        // only the channel is on screen: a window asked by the root says no
        const front = chatWindow("https://church.example/chat", true, message => ({ open: message.root_id === undefined }));
        const worker = loadWorker({ windows: [front] });

        await worker.push(payload({ parent_id: "970", in_channel: "false", reason: "thread" }));

        expect(front.posted.length).toBeGreaterThan(0);
        expect(worker.shown).toHaveLength(1);
    });

    test("a thread-only reply's ask that is never answered costs the wait, then the banner shows", async () => {
        const silent = chatWindow("https://church.example/chat", true, null);
        const worker = loadWorker({ windows: [silent] });

        const work = worker.push(payload({ parent_id: "970", in_channel: "false", reason: "thread" }));
        await settle();

        expect(worker.shown).toEqual([]);
        expect(worker.timers.map(timer => timer.milliseconds)).toEqual([250]);

        worker.timers[0].callback();
        await work;

        expect(worker.shown).toHaveLength(1);
    });

    test("hides a reply shown in the channel when only its thread is on screen", async () => {
        const front = chatWindow("https://church.example/chat", true, message => ({ open: message.root_id === "970" }));
        const worker = loadWorker({ windows: [front] });

        await worker.push(payload({ parent_id: "970", in_channel: "true", reason: "message" }));

        expect(worker.shown).toEqual([]);
    });

    test("hides a reply shown in the channel when that channel is on screen, as it hides a root", async () => {
        const front = chatWindow("https://church.example/chat", true, () => ({ open: true }));
        const worker = loadWorker({ windows: [front] });

        await worker.push(payload({ parent_id: "970", in_channel: "true", reason: "message" }));

        expect(worker.shown).toEqual([]);
    });

    test("a focused window that never answers costs the wait, then the banner shows", async () => {
        const silent = chatWindow("https://church.example/somewhere-else", true, null);
        const worker = loadWorker({ windows: [silent] });

        const work = worker.push(payload({}));
        await settle();

        expect(worker.shown).toEqual([]);
        expect(worker.timers.map(timer => timer.milliseconds)).toEqual([250]);

        worker.timers[0].callback();
        await work;

        expect(worker.shown).toHaveLength(1);
    });

    test("closes its end of each ask's channel once the window answers, and once the wait runs out", async () => {
        const front = chatWindow("https://church.example/chat", true, () => ({ open: false }));
        const answered = loadWorker({ windows: [front] });

        await answered.push(payload({}));

        expect(FakeMessageChannel.made).toHaveLength(1);
        expect(FakeMessageChannel.made[0].port1.close).toHaveBeenCalled();

        const silent = chatWindow("https://church.example/chat", true, null);
        const waited = loadWorker({ windows: [silent] });

        const work = waited.push(payload({}));
        await settle();

        expect(FakeMessageChannel.made).toHaveLength(1);
        expect(FakeMessageChannel.made[0].port1.close).not.toHaveBeenCalled();

        waited.timers[0].callback();
        await work;

        expect(FakeMessageChannel.made[0].port1.close).toHaveBeenCalled();
    });

    test("an answer that arrives after the wait changes nothing", async () => {
        let reply: ((value: unknown) => void) | undefined;
        const late: FakeWindow = chatWindow("https://church.example/chat", true, null);
        late.postMessage = (_message: unknown, transfer?: FakePort[]) => {
            reply = (value: unknown) => transfer?.[0].postMessage(value);
        };
        const worker = loadWorker({ windows: [late] });

        const work = worker.push(payload({}));
        await settle();
        worker.timers[0].callback();
        await work;
        reply?.({ open: true });
        await settle();

        expect(worker.shown).toHaveLength(1);
    });

    test("a mention push sets the badge to the count it carries; any other push leaves it", async () => {
        const worker = loadWorker();

        await worker.push(payload({ reason: "mention", badge: "3" }));
        await worker.push(payload({ message_id: "982" }));

        expect(worker.badges).toEqual([3]);
    });

    test("a browser with no badge support still shows the push", async () => {
        const worker = loadWorker({ hasBadge: false });

        await worker.push(payload({ reason: "mention", badge: "3" }));

        expect(worker.shown).toHaveLength(1);
    });

    describe("its sound", () => {
        /** A chat window that answers the on-screen ask no, and the ask to play as told, or never. */
        function player(url: string, focused: boolean, played: boolean | null): FakeWindow {
            return chatWindow(url, focused, message => message.type === "chat.push.play"
                ? (played === null ? undefined : { played })
                : { open: false });
        }

        test("off screen with a sound, one chat window is asked to play it, the focused first, and the banner then shows silently", async () => {
            const behind = player("https://church.example/chat", false, true);
            const front = player("https://church.example/chat?ChannelGuid=aaaa", true, true);
            const worker = loadWorker({ windows: [behind, front] });

            await worker.push(payload({ reason: "highlight", sound: "mention" }));

            expect(front.posted).toContainEqual({ type: "chat.push.play", sound: "mention" });
            expect(behind.posted).toEqual([]);
            expect(worker.shown).toHaveLength(1);
            expect(worker.shown[0].options.silent).toBe(true);
        });

        test("only chat windows are asked to play, never another page of the site", async () => {
            const give = player("https://church.example/give", true, true);
            const worker = loadWorker({ windows: [give] });

            await worker.push(payload({ sound: "message" }));

            expect(give.posted.some(message => (message as Record<string, unknown>).type === "chat.push.play")).toBe(false);
            expect(worker.shown[0].options.silent).toBe(false);
        });

        test("a window that could not play passes the ask to the next, and with none playing the banner keeps its sound", async () => {
            const front = player("https://church.example/chat", true, false);
            const behind = player("https://church.example/chat", false, false);
            const worker = loadWorker({ windows: [front, behind] });

            await worker.push(payload({ sound: "message" }));

            expect(front.posted).toContainEqual({ type: "chat.push.play", sound: "message" });
            expect(behind.posted).toContainEqual({ type: "chat.push.play", sound: "message" });
            expect(worker.shown[0].options.silent).toBe(false);
        });

        test("a chat window that never answers costs the wait, then the banner shows with its sound", async () => {
            // behind, so it is never asked whether the push is on screen, only to play it, which it never answers
            const behind = chatWindow("https://church.example/chat", false, null);
            const worker = loadWorker({ windows: [behind] });

            const work = worker.push(payload({ sound: "mention" }));
            await settle();

            expect(worker.shown).toEqual([]);
            expect(worker.timers.map(timer => timer.milliseconds)).toEqual([250]);

            worker.timers[0].callback();
            await work;

            expect(worker.shown[0].options.silent).toBe(false);
        });

        test("a push whose sound is none shows silently and asks no window to play", async () => {
            const front = player("https://church.example/chat", true, true);
            const worker = loadWorker({ windows: [front] });

            await worker.push(payload({ sound: "none" }));

            expect(front.posted).toEqual([{ type: "chat.push.is-open", channel_id: "6f1c2a9e-0000-4000-8000-000000000001" }]);
            expect(worker.shown[0].options.silent).toBe(true);
        });

        test("a push with no sound, from an older platform, asks nothing of its sound and leaves the banner as it was", async () => {
            const front = player("https://church.example/chat", true, true);
            const worker = loadWorker({ windows: [front] });

            await worker.push(payload({}));

            expect(front.posted).toEqual([{ type: "chat.push.is-open", channel_id: "6f1c2a9e-0000-4000-8000-000000000001" }]);
            expect(worker.shown[0].options).not.toHaveProperty("silent");
        });

        test("a push already on screen plays nothing and shows nothing", async () => {
            const front = chatWindow("https://church.example/chat", true, message => message.type === "chat.push.play" ? { played: true } : { open: true });
            const worker = loadWorker({ windows: [front] });

            await worker.push(payload({ sound: "mention" }));

            expect(front.posted).toEqual([{ type: "chat.push.is-open", channel_id: "6f1c2a9e-0000-4000-8000-000000000001" }]);
            expect(worker.shown).toEqual([]);
        });
    });

    test("a tap focuses a window already on the chat page and tells it which channel to open", async () => {
        const chat = chatWindow("https://church.example/chat?ChannelGuid=aaaa", false, null);
        const other = chatWindow("https://church.example/give", false, null);
        const worker = loadWorker({ windows: [other, chat] });
        const close = jest.fn();

        await worker.fire("notificationclick", { notification: { close, data: payload({}).data } });

        expect(close).toHaveBeenCalled();
        expect(chat.focus).toHaveBeenCalled();
        expect(chat.posted).toEqual([{ type: "chat.push.open", channel_id: "6f1c2a9e-0000-4000-8000-000000000001" }]);
        expect(other.focus).not.toHaveBeenCalled();
        expect(worker.opened).toEqual([]);
    });

    test("a tap on a reply tells the chat window to open the reply's thread at the reply", async () => {
        const chat = chatWindow("https://church.example/chat", false, null);
        const worker = loadWorker({ windows: [chat] });

        await worker.fire("notificationclick", { notification: { close: jest.fn(), data: payload({ message_id: "981", parent_id: "970", in_channel: "false", reason: "thread" }).data } });

        expect(chat.focus).toHaveBeenCalled();
        expect(chat.posted).toEqual([{ type: "chat.push.open", channel_id: "6f1c2a9e-0000-4000-8000-000000000001", root_id: "970", message_id: "981" }]);
        expect(worker.opened).toEqual([]);
    });

    test("a tap on a reaction to a reply opens that reply's thread too", async () => {
        const chat = chatWindow("https://church.example/chat", false, null);
        const worker = loadWorker({ windows: [chat] });
        const data = payload({ message_id: "981", parent_id: "970", in_channel: "true", reason: "reaction", tag: "reaction:981", renotify: "true" }).data;

        await worker.fire("notificationclick", { notification: { close: jest.fn(), data } });

        expect(chat.posted).toEqual([{ type: "chat.push.open", channel_id: "6f1c2a9e-0000-4000-8000-000000000001", root_id: "970", message_id: "981" }]);
    });

    test("a tap on a reply with no chat window open opens the chat page at the reply in its thread", async () => {
        const worker = loadWorker({ windows: [chatWindow("https://church.example/give", true, null)], page: "/page/412" });

        await worker.fire("notificationclick", { notification: { close: jest.fn(), data: payload({ message_id: "981", parent_id: "970", in_channel: "false", reason: "thread" }).data } });

        expect(worker.opened).toEqual(["/page/412?ChannelGuid=6f1c2a9e-0000-4000-8000-000000000001&ThreadRoot=970&Message=981"]);
    });

    test("a chat page off the site is never opened; the tap opens the site's root instead", async () => {
        // a path that starts with two slashes opens as another host, however it was spelled
        for (const page of ["//elsewhere.example/phish", "/.//elsewhere.example/phish", "/..//elsewhere.example/phish", "https://church.example//elsewhere.example/phish", String.raw`/\elsewhere.example/phish`,"https://elsewhere.example/phish"]) {
            const worker = loadWorker({ page });

            await worker.fire("notificationclick", { notification: { close: jest.fn(), data: payload({}).data } });

            expect([page, worker.opened]).toEqual([page, ["/?ChannelGuid=6f1c2a9e-0000-4000-8000-000000000001"]]);
        }
    });

    test("a tap with no chat window open opens the chat page on that channel", async () => {
        const worker = loadWorker({ windows: [chatWindow("https://church.example/give", true, null)], page: "/page/412" });

        await worker.fire("notificationclick", { notification: { close: jest.fn(), data: payload({}).data } });

        expect(worker.opened).toEqual(["/page/412?ChannelGuid=6f1c2a9e-0000-4000-8000-000000000001"]);
    });
});
