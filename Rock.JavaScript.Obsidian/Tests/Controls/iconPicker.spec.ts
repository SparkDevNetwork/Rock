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
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import IconPicker from "../../Framework/Controls/iconPicker.obs";

const tabler = { value: "/Assets/Icons/Libraries/tabler-icons.json", text: "Tabler" };
const fontAwesome = { value: "/Assets/Icons/Libraries/fontawesome-icons.json", text: "FontAwesome" };

jest.mock("@Obsidian/Utility/http", () => ({
    ...jest.requireActual("@Obsidian/Utility/http"),
    useHttp: () => ({
        post: async () => ({ isSuccess: true, data: [fontAwesome, tabler] }),
        get: async () => ({ isSuccess: true, data: { StyleClassPrefix: "ti", Icons: [] } })
    })
}));

async function draw(props: Record<string, unknown>): Promise<VueWrapper> {
    const wrapper = mount(IconPicker, {
        props,
        global: {
            stubs: {
                ContentDropDownPicker: { template: "<div><div class='closed'><slot name='innerLabel' /></div><slot name='pickerContentHeader' /></div>" },
                ButtonDropDownList: { name: "ButtonDropDownList", props: ["modelValue", "items"], template: "<i></i>" }
            }
        }
    });
    await flushPromises();

    return wrapper;
}

const offered = (wrapper: VueWrapper): string[] => wrapper.findComponent({ name: "ButtonDropDownList" }).props("items").map((item: { text: string }) => item.text);

describe("IconPicker", () => {
    it("offers every library of the organization", async () => {
        expect(offered(await draw({}))).toEqual(["FontAwesome", "Tabler", "Custom"]);
    });

    it("offers only the libraries its block can use, and starts in the first of them", async () => {
        const wrapper = await draw({ onlyLibraries: [tabler.value] });

        expect(offered(wrapper)).toEqual(["Tabler", "Custom"]);
        expect(wrapper.findComponent({ name: "ButtonDropDownList" }).props("modelValue")).toBe(tabler.value);
    });

    it("shows what stands in for no icon until one is chosen", async () => {
        const wrapper = await draw({ emptyIconCssClass: "ti ti-link" });
        expect(wrapper.find(".closed .ti-link").exists()).toBe(true);

        await wrapper.setProps({ modelValue: "ti ti-star" });
        expect(wrapper.find(".closed .ti-link").exists()).toBe(false);
        expect(wrapper.find(".closed .ti-star").exists()).toBe(true);
    });
});
