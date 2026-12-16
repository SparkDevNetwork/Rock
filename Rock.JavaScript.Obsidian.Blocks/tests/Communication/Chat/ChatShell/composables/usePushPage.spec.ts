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
import { effectScope, nextTick, shallowRef } from "vue";
import { usePushPage } from "../../../../../src/Communication/Chat/ChatShell/composables/usePushPage.partial";
import type { ChatShell } from "../../../../../src/Communication/Chat/ChatShell/shell.partial";

test("desktop shares the worker's suppression and sound rules and opens the exact place", async () => {
    const scope = effectScope();
    const desktop = window.rockChatDesktop = { show: jest.fn(), badge: jest.fn() };
    const original = window.Notification;
    const focus = jest.spyOn(document, "hasFocus").mockReturnValue(true);
    const notes: Array<{ options: NotificationOptions, onclick: () => void }> = [];
    class Banner {
        public onclick = jest.fn();
        public close = jest.fn();
        public constructor(public title: string, public options: NotificationOptions) {
            notes.push(this);
        }
    }
    window.Notification = Banner as unknown as typeof Notification;
    const worker = resolve(__dirname, "../../../../../../RockWeb/Scripts/Rock/Chat/chatPushWorker.js");
    // eslint-disable-next-line @typescript-eslint/no-implied-eval
    new Function("self", readFileSync(worker, "utf8"))(window);
    const play = jest.fn(() => true);
    const openPlace = jest.fn();
    let alert!: (payload: unknown, active: () => boolean) => Promise<void>;
    const shell = shallowRef({
        state: { phase: "ready", push: "on" },
        listenForAlerts: (listener: typeof alert) => { alert = listener; },
        appBadge: () => 3,
        isChannelOnScreen: () => true,
        isThreadOnScreen: () => false,
        playPushSound: play
    } as unknown as ChatShell);
    const page = scope.run(() => usePushPage({ shell, openPlace }))!;
    const data = { channel_id: "ROOM", message_id: "21", sound: "mention", face: "face.png" };
    const payload = { notification: { title: "Room", body: "Lee: Hello" }, data };
    try {
        await alert(payload, () => true);
        expect(notes).toHaveLength(0);
        expect(play).not.toHaveBeenCalled();
        await alert({ ...payload, data: { ...data, parent_id: "7", sound: "none" } }, () => true);
        expect(notes[0].options.silent).toBe(true);
        expect(play).not.toHaveBeenCalled();
        notes[0].onclick();
        expect(openPlace).toHaveBeenCalledWith("room", 7, 21);

        focus.mockReturnValue(false);
        await alert(payload, () => true);
        expect(play).toHaveBeenCalledWith("mention");
        expect(notes[1].options).toMatchObject({ silent: true, icon: "face.png", body: "Lee: Hello" });
        notes[1].onclick();
        expect(openPlace).toHaveBeenCalledWith("room", null, 21);
        expect(desktop.show).toHaveBeenCalledTimes(2);
        await alert(payload, () => false);
        expect(notes).toHaveLength(2);
        shell.value = { ...shell.value, appBadge: () => 5 };
        await nextTick();
        expect(desktop.badge).toHaveBeenCalledWith(5);
    }
    finally {
        page.detach();
        scope.stop();
        focus.mockRestore();
        window.Notification = original;
        delete window.rockChatDesktop;
        delete window.chatPushPresentation;
    }
});
