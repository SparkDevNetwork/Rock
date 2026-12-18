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
// This computer's own choices: the text size, whether Enter sends, animations and, where chat
// is its own whole page, light or dark, kept in the browser, the default of each when nothing is
// kept or the browser keeps nothing, and followed between tabs.
import { effectScope } from "vue";
import { FrameChoices, useComputerChoices } from "../../../../../src/Communication/Chat/ChatShell/composables/useComputerChoices.partial";
import { isMotionReduced } from "../../../../../src/Communication/Chat/ChatShell/ui/viewport.partial";

const scopes: Array<{ stop: () => void }> = [];

function choices(): FrameChoices {
    const scope = effectScope();
    scopes.push(scope);
    return scope.run(() => useComputerChoices()) as FrameChoices;
}

beforeEach(() => localStorage.clear());

afterEach(() => {
    scopes.splice(0).forEach(scope => scope.stop());
    jest.restoreAllMocks();
});

test("starts at the default text size with Enter sending", () => {
    const c = choices();

    expect([c.textSize.value, c.isEnterSending.value]).toEqual(["default", true]);
});

test("keeps what is set for the next page on this computer", () => {
    const c = choices();

    c.setTextSize("large");
    c.setEnterSending(false);

    expect([c.textSize.value, c.isEnterSending.value]).toEqual(["large", false]);
    const next = choices();
    expect([next.textSize.value, next.isEnterSending.value]).toEqual(["large", false]);
});

test("takes a value it does not know as the default", () => {
    localStorage.setItem("rock-chat:computer:text-size", "enormous");
    localStorage.setItem("rock-chat:computer:enter-sends", "maybe");

    const c = choices();

    expect([c.textSize.value, c.isEnterSending.value]).toEqual(["default", true]);
});

test("follows a change another tab makes, and stops once its page has gone", () => {
    const c = choices();

    localStorage.setItem("rock-chat:computer:text-size", "small");
    window.dispatchEvent(new StorageEvent("storage", { key: "rock-chat:computer:text-size" }));
    expect(c.textSize.value).toBe("small");

    scopes.splice(0).forEach(scope => scope.stop());
    localStorage.setItem("rock-chat:computer:text-size", "large");
    window.dispatchEvent(new StorageEvent("storage", { key: "rock-chat:computer:text-size" }));
    expect(c.textSize.value).toBe("small");
});

test("holds a choice for the page where the browser keeps nothing, and says which it could not keep", () => {
    jest.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
        throw new Error("refused");
    });
    jest.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
        throw new Error("refused");
    });
    jest.spyOn(Storage.prototype, "removeItem").mockImplementation(() => {
        throw new Error("refused");
    });
    const c = choices();
    expect(c.unkept.value).toEqual({ textSize: false, enterSending: false, animations: false, lightOrDark: false });

    c.setTextSize("large");
    expect(c.unkept.value).toEqual({ textSize: true, enterSending: false, animations: false, lightOrDark: false });
    c.setEnterSending(false);

    expect([c.textSize.value, c.isEnterSending.value]).toEqual(["large", false]);
    expect(c.unkept.value).toEqual({ textSize: true, enterSending: true, animations: false, lightOrDark: false });

    // A blocked browser may still hold an earlier choice it will give back once access returns, and
    // an empty store looks the same while blocked, so going back to the default is unkept here too.
    c.setTextSize("default");
    expect(c.unkept.value).toEqual({ textSize: true, enterSending: true, animations: false, lightOrDark: false });
});

test("a choice saved earlier, reset on a visit the browser blocks from the start, is told as not kept, and it returns once access does", () => {
    const earlier = choices();
    earlier.setTextSize("large");
    earlier.setEnterSending(false);
    const blocked = (["getItem", "setItem", "removeItem"] as const).map(method => jest.spyOn(Storage.prototype, method).mockImplementation(() => {
        throw new DOMException("blocked", "SecurityError");
    }));

    const c = choices();
    c.setTextSize("large");
    c.setEnterSending(false);
    c.setTextSize("default");
    c.setEnterSending(true);
    expect(c.unkept.value).toEqual({ textSize: true, enterSending: true, animations: false, lightOrDark: false });

    blocked.forEach(mock => mock.mockRestore());
    expect([choices().textSize.value, choices().isEnterSending.value]).toEqual(["large", false]);
});

// A choice kept earlier comes back on the next page if its removal cannot be seen to land, so a
// reset the browser will neither make nor show is told as not kept, as any other unkept choice is.
test.each([["kept by this page", false], ["kept by an earlier page", true]])("a reset that cannot be confirmed of a choice %s is told as not kept, and kept once it lands", (_name, isEarlier) => {
    let c = choices();
    c.setTextSize("large");
    c.setEnterSending(false);
    if (isEarlier) {
        c = choices();
    }
    const blocked = [
        jest.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
            throw new DOMException("blocked", "SecurityError");
        }),
        jest.spyOn(Storage.prototype, "removeItem").mockImplementation(() => {
            throw new DOMException("blocked", "SecurityError");
        })
    ];

    c.setTextSize("default");
    c.setEnterSending(true);
    expect([c.textSize.value, c.isEnterSending.value]).toEqual(["default", true]);
    expect(c.unkept.value).toEqual({ textSize: true, enterSending: true, animations: false, lightOrDark: false });

    blocked.forEach(mock => mock.mockRestore());
    expect([choices().textSize.value, choices().isEnterSending.value]).toEqual(["large", false]);
    c.setTextSize("default");
    c.setEnterSending(true);
    expect(c.unkept.value).toEqual({ textSize: false, enterSending: false, animations: false, lightOrDark: false });
    expect([choices().textSize.value, choices().isEnterSending.value]).toEqual(["default", true]);
});

test("a full browser keeps the last choice it could, so the new one is told as not kept until a write lands", () => {
    const c = choices();
    c.setTextSize("small");
    const full = jest.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
        throw new DOMException("full", "QuotaExceededError");
    });

    c.setTextSize("large");
    expect([c.textSize.value, c.unkept.value.textSize]).toEqual(["large", true]);
    expect(choices().textSize.value).toBe("small");

    // another tab changing the other choice leaves this one as the person set it
    window.dispatchEvent(new StorageEvent("storage", { key: "rock-chat:computer:enter-sends" }));
    expect([c.textSize.value, c.unkept.value.textSize]).toEqual(["large", true]);

    full.mockRestore();
    c.setTextSize("large");
    expect(c.unkept.value.textSize).toBe(false);
    expect(choices().textSize.value).toBe("large");
});

test("keeps the thread width across loads and follows another tab's reset", () => {
    const c = choices();
    expect(c.threadWidth.value).toBeNull();
    expect(c.setThreadWidth(630)).toBe(true);
    const next = choices();
    expect(next.threadWidth.value).toBe(630);
    next.setThreadWidth(null);
    window.dispatchEvent(new StorageEvent("storage", { key: "rock-chat:computer:thread-width" }));
    expect(c.threadWidth.value).toBeNull();
    expect(choices().threadWidth.value).toBeNull();
});

test("ignores invalid widths and reports a width the browser cannot keep", () => {
    localStorage.setItem("rock-chat:computer:thread-width", "bad");
    const c = choices();
    expect(c.threadWidth.value).toBeNull();
    jest.spyOn(Storage.prototype, "setItem").mockImplementation(() => { throw new Error("full"); });
    expect(c.setThreadWidth(640)).toBe(false);
    expect(c.threadWidth.value).toBe(640);
});

// Animations are kept as the other two are, by what they say, on or off, and handed to the chat's
// one answer to whether motion is reduced, which every part and the styles read: as the page opens,
// as they change here or in another tab. The choice is this computer's, so it outlives this page's
// choices: another root still open goes on answering by it.
describe("animations", () => {
    const original = window.matchMedia;

    /** A computer that asks for less motion, or does not. */
    function computerAsks(isReduced: boolean): void {
        window.matchMedia = ((query: string) => ({ media: query, matches: query === "(prefers-reduced-motion: reduce)" && isReduced })) as unknown as typeof window.matchMedia;
    }

    afterEach(() => {
        window.matchMedia = original;
    });

    test("match the computer until set, and On or Off is kept for the next page and is the chat's answer at once", () => {
        computerAsks(false);
        const c = choices();
        expect([c.animations.value, isMotionReduced()]).toEqual(["system", false]);

        c.setAnimations("off");
        expect([c.animations.value, isMotionReduced()]).toEqual(["off", true]);
        expect(choices().animations.value).toBe("off");
        expect(localStorage.getItem("rock-chat:computer:animations")).toBe("off");

        computerAsks(true);
        c.setAnimations("on");
        expect(isMotionReduced()).toBe(false);
        expect(localStorage.getItem("rock-chat:computer:animations")).toBe("on");

        c.setAnimations("system");
        expect(isMotionReduced()).toBe(true);
        expect(localStorage.getItem("rock-chat:computer:animations")).toBeNull();
    });

    test("take a value they do not know as matching the computer", () => {
        localStorage.setItem("rock-chat:computer:animations", "sometimes");

        expect(choices().animations.value).toBe("system");
    });

    test("follow another tab's change, and the choice stays once the page's choices go", () => {
        computerAsks(false);
        const c = choices();

        localStorage.setItem("rock-chat:computer:animations", "off");
        window.dispatchEvent(new StorageEvent("storage", { key: "rock-chat:computer:animations" }));
        expect([c.animations.value, isMotionReduced()]).toEqual(["off", true]);

        scopes.splice(0).forEach(scope => scope.stop());
        expect(isMotionReduced()).toBe(true);
    });

    test("a choice the browser will not keep holds for the page and is told as not kept", () => {
        computerAsks(false);
        const c = choices();
        jest.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
            throw new DOMException("full", "QuotaExceededError");
        });

        c.setAnimations("off");

        expect([c.animations.value, isMotionReduced()]).toEqual(["off", true]);
        expect(c.unkept.value).toEqual({ textSize: false, enterSending: false, animations: true, lightOrDark: false });
    });
});

// Light or dark is the person's to pick only where chat is its own whole page in a browser, which
// the Chat site's layout marks on its html; there the choice is the page's theme attribute, which the
// chat's sheet and Rock's styles both read. It is Rock's own choice, kept under Rock's key with
// Rock's three values, which Rock's script in every page's head reads before the first paint. On a Rock page Rock's theme decides, and in the desktop
// app the app does, so there it is null and the page's theme is left alone.
describe("light or dark", () => {
    const html = document.documentElement;

    /** A page that is chat's whole page, as the Chat site's layout draws it. */
    function wholePage(): void {
        html.setAttribute("data-chat-whole-page", "");
    }

    afterEach(() => {
        html.removeAttribute("data-chat-whole-page");
        html.removeAttribute("theme");
        delete window.rockChatDesktop;
    });

    test("is not the person's on a Rock page, whose theme is left as Rock set it", () => {
        html.setAttribute("theme", "dark");
        localStorage.setItem("theme", "light");

        const c = choices();
        expect(c.lightOrDark.value).toBeNull();
        expect(html.getAttribute("theme")).toBe("dark");
    });

    test("is not the page's in the desktop app, which keeps its own", () => {
        wholePage();
        window.rockChatDesktop = {} as Window["rockChatDesktop"];
        localStorage.setItem("theme", "dark");

        expect(choices().lightOrDark.value).toBeNull();
        expect(html.hasAttribute("theme")).toBe(false);
    });

    test("on chat's whole page matches the computer until set, and Light or Dark is the page's theme at once and kept for the next page", () => {
        wholePage();
        const c = choices();
        expect([c.lightOrDark.value, html.getAttribute("theme")]).toEqual(["system", "system"]);

        c.setLightOrDark("light");
        expect([c.lightOrDark.value, html.getAttribute("theme")]).toEqual(["light", "light"]);
        expect(localStorage.getItem("theme")).toBe("light");
        expect(choices().lightOrDark.value).toBe("light");

        c.setLightOrDark("system");
        expect(html.getAttribute("theme")).toBe("system");
        expect(localStorage.getItem("theme")).toBeNull();
    });

    // Rock's script draws a value it does not know as light, so chat reads it as Rock drew it and
    // the page does not change its look as chat opens.
    test("takes a value it does not know as Rock's script does, as light", () => {
        wholePage();
        localStorage.setItem("theme", "sepia");

        expect(choices().lightOrDark.value).toBe("light");
        expect(html.getAttribute("theme")).toBe("light");
    });

    test("reads System, as Rock's own control keeps it, as matching the computer", () => {
        wholePage();
        localStorage.setItem("theme", "system");

        expect(choices().lightOrDark.value).toBe("system");
    });

    test("follows another tab's change at once", () => {
        wholePage();
        const c = choices();

        localStorage.setItem("theme", "dark");
        window.dispatchEvent(new StorageEvent("storage", { key: "theme" }));

        expect([c.lightOrDark.value, html.getAttribute("theme")]).toEqual(["dark", "dark"]);
    });

    test("a choice the browser will not keep holds for the page and is told as not kept", () => {
        wholePage();
        const c = choices();
        jest.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
            throw new DOMException("full", "QuotaExceededError");
        });

        c.setLightOrDark("dark");

        expect([c.lightOrDark.value, html.getAttribute("theme")]).toEqual(["dark", "dark"]);
        expect(c.unkept.value).toEqual({ textSize: false, enterSending: false, animations: false, lightOrDark: true });
    });
});

// The welcome guide is shown once on this computer: once finished or skipped it is kept so with the
// computer's other choices, which last through a sign-out, and a second window closes its own as
// the first finishes.
describe("the welcome guide", () => {
    test("is not yet seen on a computer that keeps nothing, and once seen is kept for every page after", () => {
        const c = choices();
        expect(c.isWelcomed.value).toBe(false);

        c.setWelcomed();

        expect(c.isWelcomed.value).toBe(true);
        expect(localStorage.getItem("rock-chat:computer:welcomed")).toBe("done");
        expect(choices().isWelcomed.value).toBe(true);
    });

    test("seen in another window is seen here at once", () => {
        const c = choices();

        localStorage.setItem("rock-chat:computer:welcomed", "done");
        window.dispatchEvent(new StorageEvent("storage", { key: "rock-chat:computer:welcomed" }));

        expect(c.isWelcomed.value).toBe(true);
    });

    test("a browser that will not say what it keeps never shows it, rather than every time", () => {
        jest.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
            throw new DOMException("blocked", "SecurityError");
        });

        expect(choices().isWelcomed.value).toBe(true);
    });
});
