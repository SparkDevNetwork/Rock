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
// The desktop app's own choices as chat reads and changes them: one copy for the page, so Settings
// and the welcome guide show the same answer at once; a choice the computer refuses goes back to
// what holds and is told; and only an app new enough to show a sample notification is offered the
// welcome guide.
import { flushPromises } from "@vue/test-utils";
import { useDesktopApp } from "../../../../../src/Communication/Chat/ChatShell/composables/useDesktopApp.partial";

type Bridge = NonNullable<Window["rockChatDesktop"]>;

/** An app around the page, with what it answers; startup answers what it was asked unless refused. */
function standInApp(choices: { refusesStartup?: boolean, hasSample?: boolean, isOlder?: boolean } = {}): { sample: jest.Mock, startup: jest.Mock } {
    let opensAtStart = false;
    const sample = jest.fn();
    const startup = jest.fn(async (value?: boolean) => {
        if (value !== undefined && !choices.refusesStartup) {
            opensAtStart = value;
        }
        return opensAtStart;
    });
    window.rockChatDesktop = {
        notify: () => undefined,
        dismiss: () => undefined,
        badge: () => undefined,
        live: () => undefined,
        listen: () => () => undefined,
        ...(choices.isOlder ? {} : { appearance: async () => "system", startup }),
        ...(choices.hasSample === false || choices.isOlder ? {} : { sample })
    } as Bridge;
    return { sample, startup };
}

afterEach(async () => {
    delete window.rockChatDesktop;
    useDesktopApp().read();
    await flushPromises();
});

test("in a browser there is nothing of an app, and no welcome guide", () => {
    const desktop = useDesktopApp();
    desktop.read();

    expect([desktop.appearance.value, desktop.isOpenedAtStart.value, desktop.canWelcome]).toEqual([null, null, false]);
});

test("one copy for the page: a choice made through one is what another shows at once", async () => {
    standInApp();
    const settings = useDesktopApp();
    const guide = useDesktopApp();
    guide.read();
    await flushPromises();

    guide.setOpenedAtStart(true);
    expect(settings.isOpenedAtStart.value).toBe(true);
    guide.setAppearance("dark");
    expect(settings.appearance.value).toBe("dark");
});

test("a choice changed from the app's tray shows at once where it is already drawn", async () => {
    standInApp();
    let tellPage: (() => void) | undefined;
    let opensAtStart = false;
    let look = "light";
    Object.assign(window.rockChatDesktop!, {
        appearance: async () => look,
        startup: async () => opensAtStart,
        changed: (handler: () => void) => {
            tellPage = handler;
        }
    });
    const desktop = useDesktopApp();
    desktop.read();
    await flushPromises();
    expect([desktop.appearance.value, desktop.isOpenedAtStart.value]).toEqual(["light", false]);

    look = "dark";
    opensAtStart = true;
    tellPage?.();
    await flushPromises();
    expect([desktop.appearance.value, desktop.isOpenedAtStart.value]).toEqual(["dark", true]);
});

test("startup the computer refuses goes back to what holds, and says it was refused until asked again", async () => {
    const app = standInApp({ refusesStartup: true });
    const desktop = useDesktopApp();
    desktop.read();
    await flushPromises();

    desktop.setOpenedAtStart(true);
    expect(desktop.isOpenedAtStart.value).toBe(true);
    await flushPromises();

    expect(app.startup).toHaveBeenLastCalledWith(true);
    expect([desktop.isOpenedAtStart.value, desktop.isStartupRefused.value]).toEqual([false, true]);

    desktop.setOpenedAtStart(false);
    await flushPromises();
    expect(desktop.isStartupRefused.value).toBe(false);
});

test("startup the computer allows is not refused", async () => {
    standInApp();
    const desktop = useDesktopApp();
    desktop.setOpenedAtStart(true);
    await flushPromises();

    expect([desktop.isOpenedAtStart.value, desktop.isStartupRefused.value]).toEqual([true, false]);
});

test("the sample notification is the app's, asked for here and sent nowhere else", () => {
    const app = standInApp();

    useDesktopApp().sample();

    expect(app.sample).toHaveBeenCalledTimes(1);
});

test("only an app that can show the sample notification is offered the welcome guide", () => {
    standInApp();
    expect(useDesktopApp().canWelcome).toBe(true);

    standInApp({ hasSample: false });
    expect(useDesktopApp().canWelcome).toBe(false);

    standInApp({ isOlder: true });
    const older = useDesktopApp();
    older.read();
    expect([older.canWelcome, older.appearance.value, older.isOpenedAtStart.value]).toEqual([false, null, null]);
});
