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
// This computer's own choices: the text size and whether Enter sends, kept in the browser, the
// default of each when nothing is kept or the browser keeps nothing, and followed between tabs.
import { effectScope } from "vue";
import { ComputerChoices, useComputerChoices } from "../../../../../src/Communication/Chat/ChatShell/composables/useComputerChoices.partial";

const scopes: Array<{ stop: () => void }> = [];

function choices(): ComputerChoices {
    const scope = effectScope();
    scopes.push(scope);
    return scope.run(() => useComputerChoices()) as ComputerChoices;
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
    expect(c.unkept.value).toEqual({ textSize: false, enterSending: false });

    c.setTextSize("large");
    expect(c.unkept.value).toEqual({ textSize: true, enterSending: false });
    c.setEnterSending(false);

    expect([c.textSize.value, c.isEnterSending.value]).toEqual(["large", false]);
    expect(c.unkept.value).toEqual({ textSize: true, enterSending: true });

    // the default is what a reload gives, so going back to it loses nothing
    c.setTextSize("default");
    expect(c.unkept.value).toEqual({ textSize: false, enterSending: true });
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
