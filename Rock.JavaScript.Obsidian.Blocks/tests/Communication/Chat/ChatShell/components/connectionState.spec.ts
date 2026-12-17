// The whole chat's one connection state: a strip across the top once chat has drawn, centred in
// place of a chat that never drew, the same title in both, one Try again, and its sentence told
// assertively once as it turns on and again only when its cause changes.
import { mount, VueWrapper } from "@vue/test-utils";
import { readFileSync } from "fs";
import { join } from "path";
import { nextTick } from "vue";
import ConnectionState from "../../../../../src/Communication/Chat/ChatShell/components/connectionState.partial.obs";
import EmptyState from "../../../../../src/Communication/Chat/ChatShell/ui/emptyState.partial.obs";
import type { ConnectionState as State } from "../../../../../src/Communication/Chat/ChatShell/connection.partial";
import { providedSession } from "../sessionShapes";

let wrapper: VueWrapper | null = null;

function draw(state: Partial<State>, isPhone = false): VueWrapper {
    wrapper = mount(ConnectionState, {
        props: { state: { cause: "offline", isFirstLoad: false, isTrying: false, ...state } },
        attachTo: document.body,
        // the phone flag is the session's, provided as the shell provides it
        global: { provide: providedSession({ isPhone }) }
    });
    return wrapper;
}

async function settle(): Promise<void> {
    await nextTick();
    await nextTick();
}

function assertive(): string {
    return document.querySelector("[data-testid='announcer-assertive']")?.textContent ?? "";
}

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

describe("the connection state", () => {
    test("once chat has drawn, is a strip saying what is so and what happens next, with one Try again", () => {
        const w = draw({ cause: "offline" });
        const strip = w.get("[data-testid='connection-state']");

        expect(strip.classes()).toContain("chat-conn-strip");
        expect(strip.attributes("data-cause")).toBe("offline");
        // the whole sentence as it reads and is copied, the space after the title included
        expect(w.get(".chat-conn-words").element.textContent).toBe("You're offline. We'll keep trying. You can send again once you're back.");
        expect(w.findAll("[data-testid='connection-retry']")).toHaveLength(1);
    });

    test("says it is not her connection when her network is up and chat's server is not answering", () => {
        const w = draw({ cause: "ourSide" });
        const strip = w.get("[data-testid='connection-state']");

        expect(strip.attributes("data-cause")).toBe("ourSide");
        expect(w.get(".chat-conn-words").element.textContent).toBe("Chat is having trouble right now. It's not your connection. We'll keep trying. You can send again once it's back.");
    });

    test("on a phone, the strip says its title alone so it stays one line over the room", () => {
        const w = draw({ cause: "ourSide" }, true);
        const strip = w.get("[data-testid='connection-state']");

        expect(strip.exists()).toBe(true);
        expect(w.get(".chat-conn-words").element.textContent).toBe("Chat is having trouble right now.");
    });

    test("before chat has ever drawn, is centred in its place, with the first load's line", () => {
        const offline = draw({ cause: "offline", isFirstLoad: true });
        expect(offline.find(".chat-conn-strip").exists()).toBe(false);
        expect(offline.get("[data-testid='connection-state']").text()).toContain("You're offline.");
        expect(offline.get("[data-testid='connection-state']").text()).toContain("Chat opens when you're back.");
        offline.unmount();
        wrapper = null;

        const ourSide = draw({ cause: "ourSide", isFirstLoad: true });
        expect(ourSide.get("[data-testid='connection-state']").text()).toContain("It's not your connection. Chat opens as soon as it can.");
    });

    // The approved first-load picture: the shared empty state's tile over a body-size title, the
    // mark saying which cause, as the strip's own icon does.
    test.each([
        ["offline", "wifi-off"],
        ["ourSide", "alert"]
    ] as const)("centred, draws the tile of the approved picture: %s with %s", (cause, icon) => {
        const w = draw({ cause, isFirstLoad: true });
        const empty = w.getComponent(EmptyState);

        expect(empty.props("icon")).toBe(icon);
        expect(empty.props("tone")).toBe("empty");
        expect(w.find(".chat-empty-tile").exists()).toBe(true);
    });

    // A try out shows as the shared Button's busy, in both forms: it keeps its focus, says it is
    // working, and passes no press on, so presses while a try is out join it.
    test.each([false, true])("Try again asks the owner once, and while a try is out is busy, keeping its focus and passing no press on (centred: %p)", async isFirstLoad => {
        const w = draw({ cause: "offline", isFirstLoad });
        await w.get("[data-testid='connection-retry']").trigger("click");
        expect(w.emitted("retry")).toEqual([[]]);

        await w.setProps({ state: { cause: "offline", isFirstLoad, isTrying: true } });
        const retry = w.get("[data-testid='connection-retry']");
        expect(retry.attributes("aria-busy")).toBe("true");
        expect(retry.attributes("disabled")).toBeUndefined();
        await retry.trigger("click");
        expect(w.emitted("retry")).toEqual([[]]);
    });

    test.each([false, true])("announces the full sentence only as it turns on or changes cause (phone: %p)", async isPhone => {
        const w = draw({ cause: "offline" }, isPhone);
        await settle();
        expect(assertive()).toBe("You're offline. We'll keep trying. You can send again once you're back.");

        await w.setProps({ state: { cause: "offline", isFirstLoad: false, isTrying: true } });
        await settle();
        expect(assertive()).toBe("You're offline. We'll keep trying. You can send again once you're back.");

        await w.setProps({ state: { cause: "ourSide", isFirstLoad: false, isTrying: false } });
        await settle();
        expect(assertive()).toBe("Chat is having trouble right now. It's not your connection. We'll keep trying. You can send again once it's back.");
    });
});

/** A source file of the chat, for what jsdom cannot show: a transition's rules. */
function source(file: string): string {
    return readFileSync(join(__dirname, "../../../../../src/Communication/Chat", file), "utf8");
}

/** The declarations a component's styles give a selector, comments left out. */
function ruleOf(file: string, selector: string): Record<string, string> {
    const text = source(file);
    // from after the style tag, so the first rule's selector is not read with the tag
    const style = text.slice(text.indexOf(">", text.indexOf("<style")) + 1, text.indexOf("</style>")).replace(/\/\*[\s\S]*?\*\//g, "");
    const declarations: Record<string, string> = {};
    for (const match of style.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
        if (match[1].split(",").some(part => part.trim() === selector)) {
            for (const declaration of match[2].split(";")) {
                const colon = declaration.indexOf(":");
                if (colon > 0) {
                    declarations[declaration.slice(0, colon).trim()] = declaration.slice(colon + 1).trim();
                }
            }
        }
    }
    return declarations;
}

// The strip takes height from the whole frame, so it opens by its row and gives it back as it
// goes, as the composer's strips do, never moving everything under the pointer in one frame;
// reduced motion takes the row's timing to nothing in the token sheet, leaving the fade.
describe("the connection strip's motion", () => {
    const file = "ChatShell/components/connectionState.partial.obs";

    test("the frame plays the strip's coming and going", () => {
        expect(source("ChatShell/frame.partial.obs")).toMatch(/<Transition name="chat-conn">\s*<ConnectionState v-if="isConnectionStrip"/);
    });

    test("opens from no row height and fades in, then closes back to none and fades out", () => {
        expect(ruleOf(file, ".chat-conn-strip")["grid-template-rows"]).toBe("1fr");
        expect(ruleOf(file, ".chat-conn-fold")["min-height"]).toBe("0");
        expect(ruleOf(file, ".chat-conn-strip.chat-conn-enter-from")).toEqual({ "grid-template-rows": "0fr", opacity: "0" });
        expect(ruleOf(file, ".chat-conn-strip.chat-conn-leave-to")).toEqual({ "grid-template-rows": "0fr", opacity: "0" });
        expect(ruleOf(file, ".chat-conn-strip.chat-conn-enter-active").transition).toBe("grid-template-rows var(--chat-d-row-collapse) var(--chat-ease-in), opacity var(--chat-t-fast) var(--chat-ease-in)");
        expect(ruleOf(file, ".chat-conn-strip.chat-conn-leave-active").transition).toBe("grid-template-rows var(--chat-d-row-collapse) var(--chat-ease-out), opacity var(--chat-t-fast) var(--chat-ease-out)");
    });
});
