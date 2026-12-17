// Copyright by the Spark Development Network. Licensed under the Rock Community License.
import { mount } from "@vue/test-utils";
import DesktopSignIn from "../../../../src/Communication/Chat/ChatShell/components/desktopSignIn.partial.obs";

describe("desktop sign-in", () => {
    it("posts only the protected request to Rock after the person chooses an account", () => {
        const wrapper = mount(DesktopSignIn, {
            props: { account: "Ada <Test> (ada)", token: "signed-request" }
        });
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
        const wrapper = mount(DesktopSignIn, { props: { account: "", token: "" } });
        expect(wrapper.find("form").exists()).toBe(false);
        expect(wrapper.text()).toContain("Try again");
    });
});
