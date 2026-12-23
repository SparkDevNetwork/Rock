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
import { readFileSync } from "fs";
import { resolve } from "path";
import { effectScope, nextTick, reactive, shallowRef } from "vue";
import { usePushPage } from "../../../../../src/Communication/Chat/ChatShell/composables/usePushPage.partial";
import type { ChatShell } from "../../../../../src/Communication/Chat/ChatShell/shell.partial";

test("desktop shares the worker's suppression and sound rules and opens the exact place even after a reload", async () => {
    jest.useFakeTimers();
    type Event = { type: "press", place: string } | { type: "refused" | "shown" };
    let receive!: (event: Event) => void;
    const stop = jest.fn();
    const desktop = window.rockChatDesktop = {
        notify: jest.fn(), dismiss: jest.fn(), badge: jest.fn(), live: jest.fn(),
        listen: (handler: typeof receive) => {
            receive = handler;
            return stop;
        }
    };
    const focus = jest.spyOn(document, "hasFocus").mockReturnValue(true);
    const worker = resolve(__dirname, "../../../../../../RockWeb/Scripts/Rock/Chat/chatPushWorker.js");
    const play = jest.fn(() => true);
    const openPlace = jest.fn();
    let alert!: (payload: unknown, active: () => boolean) => Promise<void>;
    const shell = shallowRef({
        state: reactive({ alertOwner: "church:person", phase: "ready", gate: "ok", push: "on", isPersonalJoined: false, limits: { reconnect_base_ms: 1000, reconnect_cap_ms: 30000 } }),
        listenForAlerts: (listener: typeof alert) => {
            alert = listener;
        },
        appBadge: () => 3,
        isChannelOnScreen: () => true,
        isThreadOnScreen: () => false,
        playPushSound: play
    } as unknown as ChatShell);
    function mount(): () => void {
        const scope = effectScope();
        const page = scope.run(() => usePushPage({ shell, openPlace }))!;
        page.attach();
        return () => {
            page.detach();
            scope.stop();
        };
    }
    let detach = mount();
    const context = {
        beginPath: jest.fn(), arc: jest.fn(), clip: jest.fn(), fillRect: jest.fn(), fillText: jest.fn(), drawImage: jest.fn(),
        getImageData: () => ({ data: new Uint8ClampedArray(64 * 64 * 4) })
    };
    const canvas = jest.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue(context as unknown as CanvasRenderingContext2D);
    const timeout = AbortSignal.timeout;
    AbortSignal.timeout = () => new AbortController().signal;
    const originalFetch = window.fetch;
    const fetchPhoto = window.fetch = jest.fn().mockRejectedValue(new Error("Missing"));
    const data = { sender_name: "Lee Ann Leader", sender_photo: "https://other.example/GetImage.ashx?id=1", channel_id: "ROOM", message_id: "21", sound: "mention", face: "face.png" };
    const payload = { notification: { title: "Room", body: "Lee: Hello" }, data };
    const notes = desktop.notify.mock.calls;
    try {
        const script = document.querySelector<HTMLScriptElement>('script[src="/Scripts/Rock/Chat/chatPushWorker.js"]');
        expect(script).not.toBeNull();
        script!.dispatchEvent(new Event("error"));
        shell.value.state.isPersonalJoined = true;
        const waiting = alert({ ...payload, data: { ...data, parent_id: "7", sound: "none" } }, () => true);
        await jest.advanceTimersByTimeAsync(1000);
        expect(desktop.live).toHaveBeenLastCalledWith(false);
        expect(notes).toHaveLength(0);
        const retry = document.querySelector<HTMLScriptElement>('script[src="/Scripts/Rock/Chat/chatPushWorker.js"]');
        expect(retry).not.toBeNull();
        // eslint-disable-next-line @typescript-eslint/no-implied-eval
        new Function("self", readFileSync(worker, "utf8"))(window);
        retry!.dispatchEvent(new Event("load"));
        await waiting;
        expect(desktop.live).toHaveBeenLastCalledWith(true);
        expect(notes).toHaveLength(1);
        await alert(payload, () => true);
        expect(notes).toHaveLength(1);
        expect(play).not.toHaveBeenCalled();
        expect(notes[0][0].silent).toBe(true);
        expect(play).not.toHaveBeenCalled();
        receive({ type: "press", place: notes[0][0].place });
        expect(openPlace).toHaveBeenCalledWith("room", 7, 21);

        focus.mockReturnValue(false);
        await alert(payload, () => true);
        expect(play).toHaveBeenCalledWith("mention");
        const banner = await window.chatPushPresentation!(payload, [], () => true, () => false);
        expect(banner?.options).toMatchObject({ silent: true, icon: "face.png", body: "Lee: Hello" });
        expect(context.fillText).toHaveBeenCalledWith("LL", 32, 32);
        expect(fetchPhoto).not.toHaveBeenCalled();
        expect(notes[1].slice(1)).toEqual(["21", expect.any(Uint8Array)]);
        expect(notes[1][0]).toEqual({ title: "Room", body: "Lee: Hello", silent: true, place: expect.any(String) });
        await alert({ ...payload, data: { ...data, tag: "reaction:21", sender_photo: "/GetImage.ashx?id=2" } }, () => true);
        expect(fetchPhoto).toHaveBeenCalledWith(location.origin + "/GetImage.ashx?id=2", expect.objectContaining({
            mode: "same-origin", credentials: "same-origin", redirect: "error", cache: "no-store"
        }));
        expect(notes[2].slice(1)).toEqual(["reaction:21", expect.any(Uint8Array)]);
        let failPhoto!: () => void;
        fetchPhoto.mockImplementationOnce(() => new Promise((_resolve, reject) => {
            failPhoto = () => reject(new Error("Interrupted"));
        }));
        const earlier = alert({ ...payload, data: { ...data, sender_photo: "/GetImage.ashx?id=3" } }, () => true);
        await jest.advanceTimersByTimeAsync(0);
        await alert({ ...payload, notification: { title: "Room", body: "Edited" } }, () => true);
        failPhoto();
        await earlier;
        expect(notes[3][0].body).toBe("Edited");
        expect(notes).toHaveLength(4);
        receive({ type: "refused" });
        expect(shell.value.state.push).toBe("blocked");
        receive({ type: "shown" });
        expect(shell.value.state.push).toBe("on");
        detach();
        expect(stop).toHaveBeenCalledTimes(1);
        expect(desktop.live).toHaveBeenLastCalledWith(false);
        expect(desktop.dismiss).not.toHaveBeenCalled();
        detach = mount();
        receive({ type: "press", place: notes[1][0].place });
        expect(openPlace).toHaveBeenCalledWith("room", null, 21);
        expect(openPlace).toHaveBeenCalledTimes(2);
        await alert(payload, () => false);
        expect(notes).toHaveLength(4);
        shell.value.state.alertOwner = "church:next";
        shell.value = { ...shell.value, appBadge: () => 5 };
        await nextTick();
        expect(desktop.badge).toHaveBeenCalledWith(5);
        expect(desktop.dismiss).toHaveBeenCalledTimes(1);
        receive({ type: "press", place: notes[1][0].place });
        expect(openPlace).toHaveBeenCalledTimes(2);
        shell.value.state.push = "offered";
        await nextTick();
        expect(desktop.dismiss).toHaveBeenCalledTimes(2);
        expect(desktop.live).toHaveBeenLastCalledWith(false);
        shell.value.state.isPersonalJoined = false;
        for (const state of ["off", "not_kept"] as const) {
            shell.value.state.push = state;
            await nextTick();
            expect(desktop.live).toHaveBeenLastCalledWith(true);
            shell.value.state.push = "offered";
            await nextTick();
            expect(desktop.live).toHaveBeenLastCalledWith(false);
        }
        shell.value.state.gate = "sign_in_required";
        shell.value.state.phase = "refused";
        await nextTick();
        expect(document.querySelector("[data-sign-in-required]")).not.toBeNull();
        expect(desktop.dismiss).toHaveBeenCalledTimes(3);
    }
    finally {
        detach();
        canvas.mockRestore();
        window.fetch = originalFetch;
        AbortSignal.timeout = timeout;
        focus.mockRestore();
        jest.useRealTimers();
        localStorage.removeItem("rock-chat:alert-owner");
        document.documentElement.removeAttribute("data-sign-in-required");
        delete window.rockChatDesktop;
        delete window.chatPushPresentation;
    }
});

// Two dispatches about one message can finish in either order: an edit's alert overtakes the first
// one's, or a photo holds the older one back. The platform numbers them, so the page can tell.
describe("two desktop alerts about one message", () => {
    const originals = { desktop: window.rockChatDesktop, presentation: window.chatPushPresentation };
    let notify: jest.Mock;
    let play: jest.Mock;
    let alert: (payload: unknown, active: () => boolean) => Promise<void>;
    let shell: ReturnType<typeof shallowRef<ChatShell>>;
    let leave: () => void;

    beforeEach(() => {
        notify = jest.fn();
        play = jest.fn(() => true);
        window.rockChatDesktop = { notify, dismiss: jest.fn(), badge: jest.fn(), live: jest.fn(), listen: () => () => undefined };
        const worker = resolve(__dirname, "../../../../../../RockWeb/Scripts/Rock/Chat/chatPushWorker.js");
        // eslint-disable-next-line @typescript-eslint/no-implied-eval
        new Function("self", readFileSync(worker, "utf8"))(window);
        shell = shallowRef({
            state: reactive({ alertOwner: "church:person", phase: "ready", gate: "ok", push: "on", isPersonalJoined: true }),
            listenForAlerts: (listener: typeof alert) => {
                alert = listener;
            },
            appBadge: () => 0,
            isChannelOnScreen: () => false,
            isThreadOnScreen: () => false,
            playPushSound: play
        } as unknown as ChatShell);
        const scope = effectScope();
        const page = scope.run(() => usePushPage({ shell: shell as never, openPlace: jest.fn() }))!;
        page.attach();
        leave = () => {
            page.detach();
            scope.stop();
        };
    });

    afterEach(() => {
        leave();
        window.rockChatDesktop = originals.desktop;
        window.chatPushPresentation = originals.presentation;
        localStorage.removeItem("rock-chat:alert-owner");
    });

    /** An alert as the dispatcher sends it to a desktop, its number left out for a platform without one. */
    const about = (messageId: string, body: string, dispatch?: string, extra: Record<string, string> = {}): unknown => ({
        notification: { title: "Room", body },
        data: { channel_id: "room", message_id: messageId, sound: "message", ...(dispatch ? { dispatch } : {}), ...extra }
    });
    const send = (payload: unknown): Promise<void> => alert(payload, () => true);
    const said = (): string[] => notify.mock.calls.map(call => call[0].body);

    test("an older one that arrives last shows nothing and makes no sound", async () => {
        await send(about("21", "The new words", "10"));
        await send(about("21", "The old words", "9"));

        expect(said()).toEqual(["The new words"]);
        expect(play).toHaveBeenCalledTimes(1);
    });

    test("a newer one replaces the older", async () => {
        await send(about("21", "The old words", "9"));
        await send(about("21", "The new words", "10"));

        expect(said()).toEqual(["The old words", "The new words"]);
    });

    test("another message, or a reaction to the same one, is not held to its number", async () => {
        await send(about("21", "The words", "10"));
        await send(about("22", "Another message", "9"));
        await send(about("21", "A reaction", "8", { tag: "reaction:21" }));

        expect(said()).toEqual(["The words", "Another message", "A reaction"]);
    });

    test("with no number from the platform the last to arrive shows, as before", async () => {
        await send(about("21", "First"));
        await send(about("21", "Second"));

        expect(said()).toEqual(["First", "Second"]);
    });

    test("one for a person who is no longer signed in holds back nothing", async () => {
        await alert(about("21", "Not for this person", "10"), () => false);
        await send(about("21", "The words", "9"));

        expect(said()).toEqual(["The words"]);
    });

    test("alerts turned off and on again start afresh", async () => {
        await send(about("21", "The new words", "10"));
        shell.value!.state.push = "off";
        await nextTick();
        shell.value!.state.push = "on";
        await nextTick();
        await send(about("21", "The words", "9"));

        expect(said()).toEqual(["The new words", "The words"]);
    });
});
