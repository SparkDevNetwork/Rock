// The whole chat's one connection state: a strip across the top once chat has drawn, centred in
// place of a chat that never drew, the same title in both, one Try again, and its sentence told
// assertively once as it turns on and again only when its cause changes.
import { mount, VueWrapper } from "@vue/test-utils";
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
        expect(w.get(".chat-conn-words").element.textContent).toBe("You're offline. Reconnecting now. You can send again once you're back.");
        expect(w.findAll("[data-testid='connection-retry']")).toHaveLength(1);
    });

    test("says it is not her connection when her network is up and chat's server is not answering", () => {
        const w = draw({ cause: "ourSide" });
        const strip = w.get("[data-testid='connection-state']");

        expect(strip.attributes("data-cause")).toBe("ourSide");
        expect(w.get(".chat-conn-words").element.textContent).toBe("Chat is having trouble right now. It's not your connection. Reconnecting now. You can send again once it's back.");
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

    test("is told assertively as it turns on, and again only when its cause changes", async () => {
        const w = draw({ cause: "offline" });
        await settle();
        expect(assertive()).toBe("You're offline. Reconnecting now. You can send again once you're back.");

        await w.setProps({ state: { cause: "offline", isFirstLoad: false, isTrying: true } });
        await settle();
        expect(assertive()).toBe("You're offline. Reconnecting now. You can send again once you're back.");

        await w.setProps({ state: { cause: "ourSide", isFirstLoad: false, isTrying: false } });
        await settle();
        expect(assertive()).toBe("Chat is having trouble right now. It's not your connection. Reconnecting now. You can send again once it's back.");
    });
});
