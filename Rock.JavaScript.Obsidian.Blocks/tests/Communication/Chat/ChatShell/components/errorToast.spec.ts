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
// The error toast, mounted: two failures can share a code with different sentences, so closing
// one has to say which one it was.
import { mount } from "@vue/test-utils";
import { nextTick, reactive } from "vue";
import ErrorToast, { ToastNotice } from "../../../../../src/Communication/Chat/ChatShell/components/errorToast.partial.obs";
import { ChatError } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { providedSession } from "../sessionShapes";

describe("the error toast", () => {
    test("dismissing the second of two errors under one code emits that error, its code and its text", async () => {
        const errors: ChatError[] = [
            { code: "door.first_message_failed", severity: "failed", text: "Your message to Person1 could not be sent." },
            { code: "door.first_message_failed", severity: "failed", text: "Your message to Person2 could not be sent." }
        ];
        const wrapper = mount(ErrorToast, { props: { errors } });

        await wrapper.findAll("button[aria-label='Dismiss']")[1].trigger("click");

        expect(wrapper.emitted("dismiss")).toEqual([[errors[1]]]);
    });

    test("draws a channel's lost read and a conversation's as two pills, each in its own words", async () => {
        const errors: ChatError[] = [
            { code: "rt.read_revoked", severity: "permission", roomKind: "channel" },
            { code: "rt.read_revoked", severity: "permission", roomKind: "person" }
        ];
        const wrapper = mount(ErrorToast, { props: { errors } });

        await wrapper.findAll("button[aria-label='Dismiss']")[1].trigger("click");

        expect(wrapper.text()).toContain("You no longer have access to this channel.");
        expect(wrapper.text()).toContain("You no longer have access to this conversation.");
        expect(wrapper.emitted("dismiss")).toEqual([[errors[1]]]);
    });

    // The shell keeps one list of failures and one of notices and grows and shrinks them in place,
    // as a ban, a removal or being back online does; the toast draws each as it arrives and goes.
    test("draws a failure and a notice the shell adds to its own lists, and lets one go when the shell takes it back", async () => {
        const errors = reactive<ChatError[]>([]);
        const notices = reactive<Array<{ code: string, text: string, icon: string }>>([]);
        const wrapper = mount(ErrorToast, { props: { errors, notices } });

        errors.push({ code: "rt.read_revoked", severity: "permission", roomKind: "channel" });
        notices.push({ code: "back-online", text: "You're back online", icon: "check" });
        await nextTick();

        expect(wrapper.find("[data-code='rt.read_revoked']").exists()).toBe(true);
        expect(wrapper.get("[data-code='back-online']").text()).toBe("You're back online");

        errors.splice(0, 1);
        await nextTick();
        expect(wrapper.find("[data-code='rt.read_revoked']").exists()).toBe(false);
    });
});

test("a notice whose button asks it to stay is let go by its owner, never by the press", async () => {
    const onPress = jest.fn();
    const notice: ToastNotice = { code: "words-back", text: "Your message wasn't sent.", icon: "alert", tone: "failure", action: { label: "Copy text", onPress, isNoticeKept: true } };
    const wrapper = mount(ErrorToast, { props: { errors: [], notices: [notice] } });

    await wrapper.findAll("button").find(button => button.text() === "Copy text")!.trigger("click");

    expect(onPress).toHaveBeenCalledTimes(1);
    expect(wrapper.emitted("dismissNotice")).toBeUndefined();
});

describe("the toast's pill", () => {
    afterEach(() => {
        jest.useRealTimers();
    });

    test("says a failure assertively through the announcer, the toast itself no live region", async () => {
        const wrapper = mount(ErrorToast, { props: { errors: [] }, attachTo: document.body });
        const toast = wrapper.get("[data-testid='error-toast']");
        expect(toast.attributes("role")).toBeUndefined();

        await wrapper.setProps({ errors: [{ code: "rpc.rate_limited", severity: "quota", text: "Slow down a little." }] });

        expect(toast.get("[data-code='rpc.rate_limited']").text()).toBe("Slow down a little.");
        expect(document.querySelector("[aria-live='assertive']")?.textContent).toBe("Slow down a little.");
        wrapper.unmount();
    });

    // The announcer clears a region and writes it again for words said twice, so each saying is counted.
    test("says a failure each time it is raised, in the same words too, and never for another notice beside it", async () => {
        const wrapper = mount(ErrorToast, { props: { errors: [], notices: [] }, attachTo: document.body });
        const refused = (): ToastNotice => ({ code: "starred", text: "Chat is having trouble right now.", icon: "alert", tone: "failure" });
        const region = document.querySelector("[data-testid='announcer-assertive']")!;
        const said: string[] = [];
        const observer = new MutationObserver(() => region.textContent && said.push(region.textContent));
        observer.observe(region, { childList: true, characterData: true, subtree: true });
        const raise = async (notices: ToastNotice[]): Promise<void> => {
            await wrapper.setProps({ notices });
            await new Promise(resolve => setTimeout(resolve, 5));
        };

        const first = refused();
        await raise([first]);
        expect(said).toHaveLength(1);
        await raise([first, { code: "copied", text: "Copied to clipboard", icon: "copy" }]);
        expect(said).toHaveLength(1);
        await raise([refused()]);
        expect(said).toEqual([first.text, first.text]);
        expect(wrapper.findAll("[data-code='starred']")).toHaveLength(1);
        observer.disconnect();
        wrapper.unmount();
    });

    test("stays past 2.6 seconds when it is a failure, since the person may need to act on it", () => {
        jest.useFakeTimers();
        const error: ChatError = { code: "rpc.rate_limited", severity: "quota", text: "Slow down a little." };
        const wrapper = mount(ErrorToast, { props: { errors: [error] } });

        jest.advanceTimersByTime(60_000);

        expect(wrapper.emitted("dismiss")).toBeUndefined();
        expect(wrapper.find("[data-code='rpc.rate_limited']").exists()).toBe(true);
    });

    test("lets a failure go from its own dismiss button, which a keyboard can reach", async () => {
        const error: ChatError = { code: "rpc.rate_limited", severity: "quota", text: "Slow down a little." };
        const wrapper = mount(ErrorToast, { props: { errors: [error] } });
        const button = wrapper.get("[data-code='rpc.rate_limited'] button[aria-label='Dismiss']");
        expect(button.attributes("type")).toBe("button");

        await button.trigger("click");

        expect(wrapper.emitted("dismiss")).toEqual([[error]]);
    });

    test("draws a notice such as being back online, and lets it go after the same 2.6 seconds", async () => {
        jest.useFakeTimers();
        const notice = { code: "back-online", text: "You're back online", icon: "check" };
        const wrapper = mount(ErrorToast, { props: { errors: [], notices: [] } });

        await wrapper.setProps({ notices: [notice] });
        expect(wrapper.get("[data-code='back-online']").text()).toBe("You're back online");

        expect(wrapper.find("[data-code='back-online'] button").exists()).toBe(false);

        // Moving the same notice to another pane neither says it again nor starts its life over.
        const pill = wrapper.get("[data-code='back-online']").element;
        jest.advanceTimersByTime(1300);
        const region = document.querySelector("[data-testid='announcer-polite']")!;
        expect(region.textContent).toBe(notice.text);
        const spoken = region.firstChild;
        const place = document.createElement("div");
        await wrapper.setProps({ place });
        expect(place.querySelector("[data-code='back-online']")).toBe(pill);
        expect(region.firstChild).toBe(spoken);

        jest.advanceTimersByTime(1299);
        expect(wrapper.emitted("dismissNotice")).toBeUndefined();

        jest.advanceTimersByTime(1);
        expect(wrapper.emitted("dismissNotice")).toEqual([[notice]]);
    });

    // A notice that tells a failure, as a forward some conversations refused does, is drawn and said
    // as the shell's own failures are: the failure mark, its own Dismiss, said at once, and it stays
    // until the person lets it go, since it may be their only record of what did not happen.
    test("draws a notice in the failure tone as a failure: the failure mark, said assertively, its own Dismiss, and it stays past 2.6 seconds", async () => {
        jest.useFakeTimers();
        const notice = { code: "forward-refused", text: "Couldn't forward to Staff and Ted Decker: This message has a word that isn't allowed in chat.", icon: "alert", tone: "failure" as const };
        const wrapper = mount(ErrorToast, { props: { errors: [], notices: [] }, attachTo: document.body });

        await wrapper.setProps({ notices: [notice] });
        expect(document.querySelector("[aria-live='assertive']")?.textContent).toBe(notice.text);

        jest.advanceTimersByTime(60_000);
        expect(wrapper.emitted("dismissNotice")).toBeUndefined();

        const pill = wrapper.get("[data-code='forward-refused']");
        expect(pill.classes()).toContain("is-failure");
        await pill.get("button[aria-label='Dismiss']").trigger("click");
        expect(wrapper.emitted("dismissNotice")).toEqual([[notice]]);
        wrapper.unmount();
    });

    // A notice that offers another try, as a failed Mark all as read does, waits for the person:
    // its button runs the try and lets the notice go, and its own Dismiss lets it go untried.
    test("draws a notice's action as its button, which stays past 2.6 seconds, runs the action and lets the notice go, beside its own Dismiss", async () => {
        jest.useFakeTimers();
        const onPress = jest.fn();
        const notice = { code: "mark-all-failed", text: "Couldn't mark them as read.", icon: "alert", action: { label: "Try again", onPress } };
        const wrapper = mount(ErrorToast, { props: { errors: [], notices: [notice] } });

        jest.advanceTimersByTime(5000);
        expect(wrapper.emitted("dismissNotice")).toBeUndefined();
        const pill = wrapper.get("[data-code='mark-all-failed']");
        expect(pill.find("button[aria-label='Dismiss']").exists()).toBe(true);

        const tryAgain = pill.findAll("button").find(button => button.text() === "Try again");
        await tryAgain?.trigger("click");

        expect(onPress).toHaveBeenCalledTimes(1);
        expect(wrapper.emitted("dismissNotice")).toEqual([[notice]]);
    });
});

// A failure the whole chat's connection state explains is never a toast beside the strip: one
// raised in the check's window, before the strip showed, was said then and is let go as it shows,
// failures and an action's notice alike; one answered with a code of ours stays. What the person
// asked while the strip stands and did not get waits, and is said once chat is back.
describe("the error toast while chat cannot reach its server", () => {
    const trouble = "Chat is having trouble right now. Try again in a moment.";
    const unsaved = "Something you did while chat was offline wasn't saved. Try it again.";
    const notice = (code: string, text: string = trouble): ToastNotice => ({ code, text, icon: "alert", tone: "failure", error: { code: code === "mark-all-failed" ? "rpc.transport" : code, severity: "failed" } });

    /** The toast over a list of notices kept as the frame keeps its own, with the connection state in hand. */
    function mountHeld(): { wrapper: ReturnType<typeof mount>, notices: ToastNotice[], errors: ChatError[], connect: (cause: string) => Promise<void> } {
        const provide = providedSession({ connection: "ok" });
        const session = provide[Object.getOwnPropertySymbols(provide)[0] as unknown as keyof typeof provide];
        const notices = reactive<ToastNotice[]>([]);
        const errors = reactive<ChatError[]>([]);
        const wrapper = mount(ErrorToast, {
            props: {
                errors,
                notices,
                onDismiss: (error: ChatError) => void errors.splice(errors.findIndex(one => one.code === error.code), 1),
                onDismissNotice: (gone: ToastNotice) => void notices.splice(notices.findIndex(one => one.code === gone.code), 1)
            },
            global: { provide }
        });
        const connect = async (cause: string): Promise<void> => {
            (session.connection as unknown as { value: unknown }).value = { cause, isFirstLoad: false, isTrying: false };
            await nextTick();
            await nextTick();
        };
        return { wrapper, notices, errors, connect };
    }

    const drawn = (wrapper: ReturnType<typeof mount>): string[] => wrapper.findAll(".chat-notice").map(pill => pill.text());

    // Chat has no trouble any more, so the words that say it has would be untrue beside "Chat is
    // back online."; a notice that names what failed keeps its own.
    test("says once chat is back that something wasn't saved, once however many failed, and what a notice names in its own words", async () => {
        const { wrapper, notices, connect } = mountHeld();
        await connect("offline");

        notices.push(notice("rpc.transport"));
        await nextTick();
        notices.push(notice("rpc.timeout"));
        notices.push(notice("mark-all-failed", "Couldn't mark them as read."));
        await nextTick();
        await nextTick();
        expect(drawn(wrapper)).toEqual([]);

        // our side in place of offline is the same strip, so they go on waiting
        await connect("ourSide");
        expect(drawn(wrapper)).toEqual([]);

        await connect("ok");
        expect(drawn(wrapper)).toEqual([unsaved, "Couldn't mark them as read."]);

        // one that fails now is the trouble there is now
        notices.push(notice("rpc.unavailable"));
        await nextTick();
        expect(drawn(wrapper)).toEqual([unsaved, "Couldn't mark them as read.", trouble]);
        notices.pop();
        await nextTick();

        await wrapper.get(".chat-notice button[aria-label='Dismiss']").trigger("click");
        expect(drawn(wrapper)).toEqual(["Couldn't mark them as read."]);
    });

    test("does not say again a failure already said before the strip showed", async () => {
        const { wrapper, notices, connect } = mountHeld();
        notices.push(notice("rpc.transport"));
        await nextTick();
        expect(drawn(wrapper)).toEqual([trouble]);

        await connect("offline");
        await connect("ok");

        expect(drawn(wrapper)).toEqual([]);
    });

    // The shell's own failures are its reads, which are asked again as chat comes back.
    test("lets a read's failure go, which chat reads again by itself", async () => {
        const { wrapper, errors, connect } = mountHeld();
        await connect("offline");
        errors.push({ code: "rpc.transport", severity: "failed" });
        await nextTick();

        await connect("ok");

        expect(drawn(wrapper)).toEqual([]);
    });

    test("lets go a failure and a notice the connection state explains, keeping the place's own", async () => {
        const provide = providedSession({ connection: "ok" });
        const session = provide[Object.getOwnPropertySymbols(provide)[0] as unknown as keyof typeof provide];
        const held: ChatError = { code: "rpc.transport", severity: "failed" };
        const own: ChatError = { code: "rpc.rate_limited", severity: "failed" };
        const errors = reactive<ChatError[]>([held, own]);
        const notices = reactive([{ code: "rpc.timeout", text: "Chat is having trouble right now. Try again in a moment.", icon: "alert", error: { code: "rpc.timeout", severity: "failed" as const } }]);
        const wrapper = mount(ErrorToast, { props: { errors, notices }, global: { provide } });
        await nextTick();
        expect(wrapper.text()).toContain("Chat is having trouble right now.");

        (session.connection as unknown as { value: unknown }).value = { cause: "offline", isFirstLoad: false, isTrying: false };
        await nextTick();
        await nextTick();

        expect(wrapper.text()).not.toContain("Chat is having trouble right now.");
        expect(wrapper.emitted("dismiss")).toEqual([[held]]);
        expect(wrapper.emitted("dismissNotice")).toEqual([[notices[0]]]);
        expect(wrapper.text()).toContain("You're sending messages too quickly.");
    });
});
