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
// The welcome guide's own steps: a labelled dialog whose focus moves to each step's heading, Enter
// goes on and Escape does nothing, its buttons stay in one place, and its scene plays as a chat
// moves here, or stands finished where motion is off.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import WelcomeGuide from "../../../../../src/Communication/Chat/ChatShell/components/welcomeGuide.partial.obs";
import { createTerms, Terms } from "../../../../../src/Communication/Chat/ChatShell/composables/useTerms.partial";
import { setAnimationsChoice } from "../../../../../src/Communication/Chat/ChatShell/ui/viewport.partial";
import { computerOf, providedSession } from "../sessionShapes";
import { reducedMotionTokens, ruleOf, styleOf } from "../ui/partStyle";

const guideFile = "../components/welcomeGuide.partial.obs";

let wrapper: VueWrapper | null = null;

/** The person's two switches as an organization starts them. */
const switches = { show_profile_details: true, is_open_dm_allowed: true };

/** In a browser, where there is no app to ask. */
function mountInBrowser(props: Record<string, unknown> = {}, isPhone = false): VueWrapper {
    wrapper = mount(WelcomeGuide, {
        attachTo: document.body,
        props: { firstName: "Ted", personName: "Ted Decker", push: "offered", isNewPerson: true, isNewDevice: true, switches, ...props },
        global: { provide: providedSession({ computer: computerOf(), isPhone }) }
    });
    return wrapper;
}

const stepNames = (): string[] => wrapper!.findAll(".chat-welcome-step").map(step => step.attributes("data-testid")!.replace("welcome-step-", ""));

/** In the desktop app, to somebody who knows chat already, unless a test says otherwise. */
function mountGuide(props: Record<string, unknown> = {}): VueWrapper {
    window.rockChatDesktop = {
        live: jest.fn(),
        badge: jest.fn(),
        dismiss: jest.fn(),
        notify: jest.fn(),
        listen: () => () => undefined,
        sample: jest.fn(),
        startup: jest.fn(async () => false),
        appearance: jest.fn(async () => "system")
    } as unknown as Window["rockChatDesktop"];
    wrapper = mount(WelcomeGuide, {
        attachTo: document.body,
        props: { firstName: "Ted", personName: "Ted Decker", push: "on", isNewDevice: true, switches, ...props },
        global: { provide: providedSession({ computer: computerOf() }) }
    });
    return wrapper;
}

const current = (): HTMLElement => document.querySelector<HTMLElement>(".chat-welcome-step.is-current")!;
const key = (target: Element, name: string): KeyboardEvent => {
    const event = new KeyboardEvent("keydown", { key: name, bubbles: true, cancelable: true });
    target.dispatchEvent(event);
    return event;
};

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    delete window.rockChatDesktop;
    setAnimationsChoice("system");
    jest.useRealTimers();
});

describe("the chat terms", () => {
    const text = { version: 1, body: "**Be kind.** No <b>threats</b>.\n\nReach us.", url: "https://example.org/terms" };

    /** The guide at its second step for somebody who has not agreed, over a server that takes the agreement as told. */
    async function mountAsking(accepts: boolean[] = [true]): Promise<{ w: VueWrapper, terms: Terms }> {
        const terms = createTerms(async name => name === "chat_get_terms" || accepts.shift()
            ? { ok: true, status: 200, data: name === "chat_get_terms" ? text : {} }
            : { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" } });
        terms.setNeeded(true);
        const w = mountInBrowser({ terms });
        await flushPromises();
        await w.get("[data-testid='welcome-next']").trigger("click");
        await flushPromises();
        return { w, terms };
    }

    test("stand second, drawn as words and never as markup; I agree goes on, and Enter elsewhere does not agree", async () => {
        const { w, terms } = await mountAsking([false, true]);
        expect(stepNames().slice(0, 3)).toEqual(["hello", "terms", "reach"]);
        const drawn = w.get("[data-testid='terms-text']");
        expect(drawn.find("strong").text()).toBe("Be kind.");
        expect(drawn.find("b").exists()).toBe(false);
        expect(drawn.findAll("[data-testid='message-body']").length).toBe(2);

        key(document.activeElement!, "Enter");
        await flushPromises();
        expect(terms.state.isNeeded).toBe(true);

        const next = w.get("[data-testid='welcome-next']");
        expect(next.text()).toBe("I agree");
        await next.trigger("click");
        await flushPromises();
        expect(w.get("[data-testid='terms-agree-failed']").text()).toBe("That did not go through. Try again.");
        expect(current().dataset.testid).toBe("welcome-step-terms");

        await next.trigger("click");
        await flushPromises();
        expect(current().dataset.testid).toBe("welcome-step-reach");
        expect(terms.state.isNeeded).toBe(false);
    });

    test("Skip leaves and agrees to nothing, and who has agreed has no such step", async () => {
        const { w, terms } = await mountAsking();
        await w.get("[data-testid='welcome-skip']").trigger("click");
        expect([w.emitted("done")?.length, terms.state.isNeeded]).toEqual([1, true]);
        w.unmount();

        await terms.agree();
        mountInBrowser({ terms });
        expect(stepNames()).not.toContain("terms");
    });
});

test("greets the person by name, labelled by the step's heading, which has focus", async () => {
    const w = mountGuide();
    await flushPromises();

    const dialog = w.get("[role='dialog']");
    expect(document.getElementById(dialog.attributes("aria-labelledby")!)!.textContent).toBe("Welcome to Rock Chat, Ted");
    expect(document.activeElement?.textContent).toBe("Welcome to Rock Chat, Ted");
    expect(w.get("[data-testid='welcome-next']").text()).toBe("Set up");
});

test("a step the window cannot hold opens at its heading, however far it was scrolled before", async () => {
    const w = mountGuide();
    await flushPromises();
    await w.get("[data-testid='welcome-next']").trigger("click");
    await flushPromises();

    current().scrollTop = 120;
    await w.get("[data-testid='welcome-next']").trigger("click");
    await flushPromises();
    await w.get("[data-testid='welcome-back']").trigger("click");
    await flushPromises();

    expect(current().getAttribute("data-testid")).toBe("welcome-step-look");
    expect(current().scrollTop).toBe(0);
});

test("Enter goes on, and focus and the dialog's name move to the new step's heading", async () => {
    const w = mountGuide();
    await flushPromises();

    key(document.activeElement!, "Enter");
    await flushPromises();

    expect(current().getAttribute("data-testid")).toBe("welcome-step-look");
    expect(document.activeElement?.textContent).toBe("Make it yours");
    expect(document.getElementById(w.get("[role='dialog']").attributes("aria-labelledby")!)!.textContent).toBe("Make it yours");
    expect(w.get("[data-testid='welcome-dots']").attributes("aria-label")).toBe("Step 2 of 5");
});

test("Enter on a button presses that button, not Next", async () => {
    const w = mountGuide();
    await flushPromises();
    await w.get("[data-testid='welcome-next']").trigger("click");
    await flushPromises();

    const back = w.get("[data-testid='welcome-back']").element;
    const event = key(back, "Enter");

    expect(event.defaultPrevented).toBe(false);
    expect(current().getAttribute("data-testid")).toBe("welcome-step-look");
});

test("Escape does nothing, and the chat behind never sees it", async () => {
    const w = mountGuide();
    await flushPromises();
    const behind = jest.fn();
    document.addEventListener("keydown", behind);

    const event = key(document.activeElement!, "Escape");
    await flushPromises();

    expect(event.defaultPrevented).toBe(true);
    expect(behind).not.toHaveBeenCalled();
    expect(w.emitted("done")).toBeUndefined();
    document.removeEventListener("keydown", behind);
});

test("Back and Skip keep their places on every step, the last naming the way into chat", async () => {
    const w = mountGuide();
    await flushPromises();
    const unneeded = (testId: string): boolean => w.get(`[data-testid='${testId}']`).classes().includes("is-unneeded");

    expect([unneeded("welcome-back"), unneeded("welcome-skip")]).toEqual([true, false]);
    for (let i = 0; i < 4; i++) {
        await w.get("[data-testid='welcome-next']").trigger("click");
    }
    expect([unneeded("welcome-back"), unneeded("welcome-skip")]).toEqual([false, true]);
    expect(w.get("[data-testid='welcome-next']").text()).toBe("Open Rock Chat");

    await w.get("[data-testid='welcome-back']").trigger("click");
    expect(current().getAttribute("data-testid")).toBe("welcome-step-alerts");
    await w.get("[data-testid='welcome-skip']").trigger("click");
    expect(w.emitted("done")).toHaveLength(1);
});

test("only the step shown can be reached; the others are out of the page's way", async () => {
    const w = mountGuide();
    await flushPromises();

    const steps = w.findAll(".chat-welcome-step");
    expect(steps.map(step => step.attributes("inert") !== undefined)).toEqual([false, true, true, true, true]);
});

test("the scene plays in its order: the reply, the reaction, then the members, none of the panel at first", async () => {
    jest.useFakeTimers();
    const w = mountGuide();
    setAnimationsChoice("on");
    await w.get("[data-testid='welcome-next']").trigger("click");
    await w.get("[data-testid='welcome-next']").trigger("click");
    const scene = (): string[] => w.get("[data-testid='welcome-scene']").classes();

    expect(scene()).toEqual(expect.arrayContaining(["is-at-0", "is-playing"]));
    for (const [at, expected] of [[500, "is-at-1"], [800, "is-at-2"], [800, "is-at-3"]] as const) {
        jest.advanceTimersByTime(at);
        await flushPromises();
        expect(scene()).toContain(expected);
    }
});

test("the scene plays only on its own step, and stops as the person goes on", async () => {
    const w = mountGuide();
    await w.get("[data-testid='welcome-next']").trigger("click");
    await w.get("[data-testid='welcome-next']").trigger("click");
    await flushPromises();
    expect(w.get("[data-testid='welcome-scene']").classes()).toContain("is-playing");

    await w.get("[data-testid='welcome-next']").trigger("click");
    await flushPromises();

    expect(w.get("[data-testid='welcome-scene']").classes()).not.toContain("is-playing");
});

// The dots' width is a movement, which stops with Animations Off; their colour only fades.
test("the step dots grow by the movement chat stills when animations are off", () => {
    const dot = ruleOf(styleOf(guideFile), ".chat-welcome-dots i");
    expect(dot).toMatch(/width var\(--chat-d-move\)/);
    expect(reducedMotionTokens()).toMatch(/--chat-d-move: 0ms/);
});

test("with animations off the scene stands finished, and Play again is not offered", async () => {
    const w = mountGuide();
    setAnimationsChoice("off");
    await w.get("[data-testid='welcome-next']").trigger("click");
    await w.get("[data-testid='welcome-next']").trigger("click");
    await flushPromises();

    expect(w.get("[data-testid='welcome-scene']").classes()).toEqual(expect.arrayContaining(["is-at-3"]));
    expect(w.get("[data-testid='welcome-scene']").classes()).not.toContain("is-playing");
    expect(w.get("[data-testid='welcome-replay']").classes()).toContain("is-unneeded");
});

test("Send a test asks the app for its sample, and only once notifications are on", async () => {
    const w = mountGuide({ push: "off" });
    for (let i = 0; i < 3; i++) {
        await w.get("[data-testid='welcome-next']").trigger("click");
    }
    expect(w.get("[data-testid='welcome-test-send']").attributes("disabled")).toBeDefined();

    await w.setProps({ push: "on" });
    await w.get("[data-testid='welcome-test-send']").trigger("click");

    expect(window.rockChatDesktop!.sample).toHaveBeenCalledTimes(1);
});

// The computer refusing the sample turns notifications off, which takes Send a test away from
// under the keyboard: focus stays in the guide, on the step's heading, and the reason is said.
test("a refused sample keeps focus in the guide and says why, with a way back the app allows", async () => {
    const w = mountGuide({ push: "on" });
    for (let i = 0; i < 3; i++) {
        await w.get("[data-testid='welcome-next']").trigger("click");
    }
    await flushPromises();
    const send = w.get("[data-testid='welcome-test-send']").element as HTMLButtonElement;
    send.focus();
    await w.get("[data-testid='welcome-test-send']").trigger("click");

    await w.setProps({ push: "blocked" });
    await flushPromises();

    expect(document.activeElement?.textContent).toBe("Know when someone needs you");
    expect(document.querySelector("[role='dialog'] [data-testid='announcer-assertive']")?.textContent)
        .toContain("Allow it in this computer’s settings, then reopen Rock Chat");
});

// The tray changes the app's choices while the guide is up, so each step that shows one reads it
// again as it comes, through the owner Settings reads by.
test("the startup switch shows what the tray changed while the guide was up", async () => {
    const w = mountGuide();
    await flushPromises();
    expect(w.get("[data-testid='switch-startup'] [role='switch']").attributes("aria-checked")).toBe("false");

    (window.rockChatDesktop!.startup as jest.Mock).mockImplementation(async () => true);
    for (let i = 0; i < 4; i++) {
        await w.get("[data-testid='welcome-next']").trigger("click");
    }
    await flushPromises();

    expect(w.get("[data-testid='switch-startup'] [role='switch']").attributes("aria-checked")).toBe("true");
});

test("names the shortcut the app registers, in this computer's keys", async () => {
    const w = mountGuide();
    const keys = w.findAll("[data-testid='welcome-shortcut'] kbd").map(one => one.text());

    expect(keys).toEqual(["Ctrl", "Alt", "Shift", "J"]);
});

test("who sees which steps: the person's once, the device's on each one, the app's own only in the app", () => {
    mountInBrowser();
    expect(stepNames()).toEqual(["hello", "reach", "channels", "look", "motion", "alerts"]);
    wrapper!.unmount();

    mountInBrowser({ isNewDevice: false });
    expect(stepNames()).toEqual(["hello", "reach", "channels"]);
    wrapper!.unmount();

    mountGuide();
    expect(stepNames()).toEqual(["hello", "look", "motion", "alerts", "ready"]);
    wrapper!.unmount();

    mountGuide({ isNewPerson: true });
    expect(stepNames()).toEqual(["hello", "reach", "channels", "look", "motion", "alerts", "ready"]);
});

test("the steps stay as they were decided, though the marks they came from are written meanwhile", async () => {
    const w = mountInBrowser();
    await w.setProps({ isNewPerson: false, isNewDevice: false });

    expect(stepNames()).toHaveLength(6);
});

test("the two switches are the person's own, and a change goes to the owner Settings writes by", async () => {
    const w = mountInBrowser({ switches: { ...switches, is_open_dm_allowed: false } });
    const reach = w.get("[data-testid='welcome-step-reach']");
    expect(reach.findAll("[role='switch']").map(one => one.attributes("aria-checked"))).toEqual(["true", "false"]);
    expect(reach.get(".chat-welcome-sub").text()).toBe("Choose what suits you.");

    await reach.findAll("[role='switch']")[1].trigger("click");

    expect(w.emitted("toggle")).toEqual([["open_dm", true]]);
});

test("says the switches start on only where both do", () => {
    const w = mountInBrowser();
    expect(w.get("[data-testid='welcome-step-reach'] .chat-welcome-sub").text()).toBe("Both are on to start with.");
});

test("lists the first channels of all the person is in, and asks for the counts of those alone", async () => {
    const channels = ["a", "b", "c", "d", "e", "f"].map(id => ({ id, title: `Channel ${id}`, isPublic: true, imageUrl: null, memberCount: null as number | null }));
    const w = mountInBrowser({ channels });
    const step = w.get("[data-testid='welcome-step-channels']");

    expect(step.get("h2").text()).toBe("You’re already in 6 channels");
    expect(step.findAll("[data-testid='welcome-channel']")).toHaveLength(4);
    expect(w.emitted("countChannels")).toEqual([[["a", "b", "c", "d"]]]);

    await w.setProps({ channels: channels.map(one => ({ ...one, memberCount: one.id === "a" ? 1 : 12 })) });
    expect(step.findAll("[data-testid='welcome-channel']").slice(0, 2).map(row => row.get(".chat-sg-sub").text())).toEqual(["1 member", "12 members"]);
});

test.each([
    [3, 3, null],
    [4, 4, null],
    [5, 5, null],
    [6, 4, "and 2 more"],
    [9, 4, "and 5 more"]
])("of %i channels lists %i and counts the rest", (count, listed, more) => {
    const w = mountInBrowser({ channels: Array.from({ length: count }, (_, at) => ({ id: `${at}`, title: `Channel ${at}`, isPublic: true, imageUrl: null, memberCount: 2 })) });
    const step = w.get("[data-testid='welcome-step-channels']");
    const line = step.find("[data-testid='welcome-more']");

    const rowsShown = step.findAll("[data-testid='welcome-channel']").map(row => row.text());
    expect(rowsShown).toHaveLength(listed);
    rowsShown.forEach((text, at) => expect(text).toContain(`Channel ${at}`));
    expect(w.emitted("countChannels")).toEqual([[rowsShown.map((_, at) => `${at}`)]]);
    expect(line.exists() ? line.text() : null).toBe(more);
});

test("somebody who knows chat is not shown their channels, so nothing is counted", () => {
    const w = mountGuide({ channels: [{ id: "a", title: "A", isPublic: true, imageUrl: null, memberCount: null }] });

    expect(w.emitted("countChannels")).toBeUndefined();
});

test("in no channel yet, says where to begin, and offers a new message only to who may write one", async () => {
    const w = mountInBrowser({ isNewMessageShown: true });
    const step = w.get("[data-testid='welcome-step-channels']");
    expect(step.get("h2").text()).toBe("Start with a person or a channel");
    expect(step.text()).toContain("New message");

    await w.setProps({ isNewMessageShown: false });
    expect(step.get("h2").text()).toBe("Start with a channel");
    expect(step.text()).not.toContain("New message");
});
