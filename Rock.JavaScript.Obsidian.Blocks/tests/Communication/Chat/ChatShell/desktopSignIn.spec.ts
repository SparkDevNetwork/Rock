// Copyright by the Spark Development Network. Licensed under the Rock Community License.
import { mount } from "@vue/test-utils";
import DesktopSignIn from "../../../../src/Communication/Chat/desktopSignIn.obs";
import { useConfigurationValues } from "@Obsidian/Utility/block";

jest.mock("@Obsidian/Utility/block", () => ({ useConfigurationValues: jest.fn() }));

describe("desktop sign-in", () => {
    it("posts only the protected request to Rock after the person chooses an account", () => {
        (useConfigurationValues as jest.Mock).mockReturnValue({ desktopAccount: "Ada <Test> (ada)", desktopRequestToken: "signed-request" });
        const storage = jest.spyOn(window, "localStorage", "get");
        const wrapper = mount(DesktopSignIn);
        expect(storage).not.toHaveBeenCalled();
        storage.mockRestore();
        expect(wrapper.classes()).toContain("chat-viewport");
        expect(wrapper.text()).toContain("Continue as Ada <Test> (ada)");
        expect(wrapper.text()).toContain("Use a different account");
        const form = wrapper.get("form").element as HTMLFormElement;
        expect(form.method).toBe("post");
        expect(form.getAttribute("action")).toBe("/api/v2/chat/desktop/open");
        expect(new FormData(form).get("RequestToken")).toBe("signed-request");
        expect(wrapper.find("[name=code]").exists()).toBe(false);
        expect(wrapper.find("test").exists()).toBe(false);
        expect(wrapper.get("button[type=submit]").text()).toBe("Open Rock Chat");
    });

    it("never offers an approval button without a signed request", () => {
        (useConfigurationValues as jest.Mock).mockReturnValue({});
        const wrapper = mount(DesktopSignIn);
        expect(wrapper.find("form").exists()).toBe(false);
        expect(wrapper.text()).toContain("Try again");
        expect(wrapper.text()).toContain("Sign in");
    });
});
