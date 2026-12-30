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
import ImageUploader from "../../Framework/Controls/imageUploader.obs";

const mockUpload = jest.fn();
jest.mock("@Obsidian/Utility/http", () => ({
    ...jest.requireActual("@Obsidian/Utility/http"),
    uploadBinaryFile: () => mockUpload()
}));

// The crop window's library brings a style sheet Jest cannot read, and nothing is cropped here.
jest.mock("@Obsidian/Libs/cropper", () => ({ __esModule: true, default: class { } }));

const chosen = { value: "11111111-1111-4111-8111-111111111111", text: "chosen.png" };
const replacement = { value: "22222222-2222-4222-8222-222222222222", text: "replacement.png" };

function draw(): VueWrapper {
    const wrapper: VueWrapper = mount(ImageUploader, {
        props: {
            modelValue: chosen,
            "onUpdate:modelValue": (modelValue: unknown) => wrapper.setProps({ modelValue })
        },
        global: { stubs: { Modal: true } }
    });

    return wrapper;
}

async function choose(wrapper: VueWrapper): Promise<void> {
    const input = wrapper.get("input[type=file]");
    Object.defineProperty(input.element, "files", { configurable: true, value: [new File(["x"], "replacement.png", { type: "image/png" })] });
    await input.trigger("change");
    await flushPromises();
}

describe("ImageUploader", () => {
    it("keeps the image it had when its replacement cannot be uploaded, and says why", async () => {
        const wrapper = draw();
        mockUpload.mockRejectedValueOnce(new Error("The file is too large."));
        await choose(wrapper);

        expect(wrapper.props("modelValue")).toEqual(chosen);
        expect(wrapper.text()).toContain("The file is too large.");
    });

    it("tells when an upload begins and ends, however it ends", async () => {
        const wrapper = draw();
        let finish: (value: unknown) => void = () => undefined;
        mockUpload.mockReturnValueOnce(new Promise(resolve => finish = resolve));
        await choose(wrapper);
        expect(wrapper.emitted("update:isUploading")).toEqual([[true]]);

        finish(replacement);
        await flushPromises();
        expect(wrapper.props("modelValue")).toEqual(replacement);
        expect(wrapper.emitted("update:isUploading")).toEqual([[true], [false]]);

        mockUpload.mockRejectedValueOnce(new Error("No."));
        await choose(wrapper);
        expect(wrapper.emitted("update:isUploading")).toEqual([[true], [false], [true], [false]]);
    });
});
