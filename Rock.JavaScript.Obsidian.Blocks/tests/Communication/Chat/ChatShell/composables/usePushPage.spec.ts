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
