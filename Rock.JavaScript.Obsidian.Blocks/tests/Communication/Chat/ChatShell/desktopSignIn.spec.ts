// Copyright by the Spark Development Network. Licensed under the Rock Community License.
import { mount } from "@vue/test-utils";
import DesktopSignIn from "../../../../src/Communication/Chat/desktopSignIn.obs";
import { useConfigurationValues } from "@Obsidian/Utility/block";
import { animationsKey } from "../../../../src/Communication/Chat/ChatShell/ui/viewport.partial";

jest.mock("@Obsidian/Utility/block", () => ({ useConfigurationValues: jest.fn() }));

describe("desktop sign-in", () => {
    it("posts only the protected request to Rock after the person chooses an account", () => {
        (useConfigurationValues as jest.Mock).mockReturnValue({ desktopAccount: "Ada <Test> (ada)", desktopRequestToken: "signed-request" });
        // Nothing of chat's is read or kept here, drafts above all: only the computer's Animations
        // choice, which every chat root follows.
        const storage = jest.spyOn(window, "localStorage", "get");
        const reads = jest.spyOn(Storage.prototype, "getItem");
        const others = (["setItem", "removeItem", "key", "clear"] as const).map(name => jest.spyOn(Storage.prototype, name));
        const wrapper = mount(DesktopSignIn);
        expect(reads.mock.calls).toEqual(storage.mock.calls.map(() => [animationsKey]));
        others.forEach(other => expect(other).not.toHaveBeenCalled());
        [storage, reads, ...others].forEach(spy => spy.mockRestore());
        expect(wrapper.classes()).toContain("chat-page");
        expect(wrapper.get("h1").text()).toBe("Continue as Ada <Test>?");
        expect(wrapper.get("h1").attributes("title")).toBe("Ada <Test> (ada)");
        expect(wrapper.text()).toContain("This signs you in to the Rock Chat app on this computer.");
        expect(wrapper.text()).toContain("Didn't just press Sign in in Rock Chat? Close this tab.");
        expect(wrapper.text()).not.toContain("Once Rock Chat opens");
        expect(wrapper.text()).toContain("Use a different account");
        const form = wrapper.get("form").element as HTMLFormElement;
        expect(form.method).toBe("post");
        expect(form.getAttribute("action")).toBe("/api/v2/chat/desktop/open");
        expect(wrapper.get("input[type=hidden]").attributes("name")).toBe("RequestToken");
        expect(Array.from(new FormData(form).entries())).toEqual([["RequestToken", "signed-request"]]);
        expect(wrapper.find("[name=code]").exists()).toBe(false);
        expect(wrapper.find("test").exists()).toBe(false);
        // jsdom omits the submitter from FormData. Check the two submit controls separately.
        const buttons = Array.from(form.querySelectorAll("button"));
        expect(buttons.map(button => [button.type, button.textContent, button.name, button.value])).toEqual([
            ["submit", "Continue", "", ""],
            ["submit", "Use a different account", "SwitchAccount", "1"]
        ]);
    });

    it("uses the person's photo or their initials without the login name", () => {
        const approval = { desktopAccount: "Ada Lovelace (ada)", desktopRequestToken: "signed-request" };
        (useConfigurationValues as jest.Mock).mockReturnValue({ ...approval, desktopPhotoUrl: "/GetAvatar.ashx?fileIdKey=fake" });
        const photo = mount(DesktopSignIn);
        expect(photo.get("[data-testid=avatar] img").attributes("src")).toBe("/GetAvatar.ashx?fileIdKey=fake");

        (useConfigurationValues as jest.Mock).mockReturnValue(approval);
        const initials = mount(DesktopSignIn);
        expect(initials.get("[data-testid=avatar]").text()).toBe("AL");
        expect(initials.find("img").exists()).toBe(false);
    });

    it.each([
        {},
        { desktopAccount: "Ada", desktopPhotoUrl: "/photo" },
        { desktopRequestToken: "signed-request" }
    ])("offers no approval when the account or signed request is missing (%#)", values => {
        (useConfigurationValues as jest.Mock).mockReturnValue(values);
        const wrapper = mount(DesktopSignIn);
        expect(wrapper.find("form").exists()).toBe(false);
        expect(wrapper.find("button, img").exists()).toBe(false);
        expect(wrapper.get("h1").text()).toBe("This sign-in has expired.");
        expect(wrapper.text()).toContain("Try again by pressing Sign in in Rock Chat.");
    });

    // It is chat's own page, so light or dark is the person's here, and another tab of chat changes it.
    it("follows light or dark as another tab changes it, until it goes", () => {
        const html = document.documentElement;
        const chosen = (value: string): void => {
            localStorage.setItem("theme", value);
            window.dispatchEvent(new StorageEvent("storage", { key: "theme", newValue: value }));
        };
        html.setAttribute("data-chat-whole-page", "");
        localStorage.setItem("theme", "light");
        (useConfigurationValues as jest.Mock).mockReturnValue({});
        try {
            const wrapper = mount(DesktopSignIn);
            expect(html.getAttribute("theme")).toBe("light");
            chosen("dark");
            expect(html.getAttribute("theme")).toBe("dark");

            wrapper.unmount();
            chosen("light");
            expect(html.getAttribute("theme")).toBe("dark");
        }
        finally {
            html.removeAttribute("data-chat-whole-page");
            html.removeAttribute("theme");
            localStorage.clear();
        }
    });
});
