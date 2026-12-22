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
// Where the message a person's own AI prepared is put on screen, and what that leaves of the person's own.
import { flushPromises } from "@vue/test-utils";
import { effectScope, reactive, ref, shallowRef } from "vue";
import { AiViewDependencies, useAiView } from "../../../../../src/Communication/Chat/ChatShell/composables/useAiView.partial";
import { PersonRow } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { fakeAi, preparedMessage } from "../aiShapes";

const ben = "a0000002-0000-4000-8000-000000000000";
const cara = "a0000003-0000-4000-8000-000000000000";
const person = (alias: string): PersonRow => ({ person_alias_guid: alias, nick_name: "Ben", last_name: "Cole", avatar_url: null });
const scope = effectScope();

function build(channelId: string | null = null) {
    const ai = fakeAi("allowed");
    ai.message.state.opened = preparedMessage({ channelId, recipientId: channelId ? null : ben, audience: { kind: "person" } });
    ai.personOf.mockResolvedValue(person(ben));
    const directMessages = reactive({ chosen: [] as PersonRow[], boxText: "" });
    const shell = {
        ai,
        directMessages,
        presence: { status: { now: () => 0 } },
        channels: { rowOf: () => undefined },
        drafts: { of: () => ({ text: "" }) },
        reloadChannel: jest.fn(async () => "refused")
    };
    const isHere = ref(true);
    const dependencies = {
        shell: shallowRef(shell),
        activeChannelId: ref(null),
        drawnThread: ref(null),
        mainView: ref<string | null>(null),
        returnFocus: jest.fn(),
        askedHere: () => () => isHere.value,
        openMainView: jest.fn(async () => undefined),
        openPlace: jest.fn(),
        onSelect: jest.fn(),
        showNotice: jest.fn()
    };
    const view = scope.run(() => useAiView(dependencies as unknown as AiViewDependencies)) as ReturnType<typeof useAiView>;
    return { ...dependencies, isHere, ai, directMessages, view };
}

afterAll(() => scope.stop());

describe("a direct message to a person with no conversation yet", () => {
    test("goes back to the message being written to them, which is not begun again", async () => {
        const h = build();
        h.directMessages.chosen = [person(ben)];
        h.directMessages.boxText = "My own words";
        // kept under another full view, so it is not the box on screen
        h.mainView.value = "directory";

        await h.view.onLine();

        expect(h.openMainView).toHaveBeenCalledWith("newdm", undefined);
        h.mainView.value = "newdm";
        expect(h.view.place.value).toBe("new");
        expect(h.view.box.value?.isDraftKept).toBe(true);
    });

    test.each([[[]], [[cara]], [[ben, cara]]])("begins one with them when others are chosen (%j)", async chosen => {
        const h = build();
        h.directMessages.chosen = (chosen as string[]).map(person);

        await h.view.onLine();

        expect(h.openMainView).toHaveBeenCalledWith("newdm", [person(ben)]);
    });
});

test("the line opens nothing for a person who went on while the message or its person was read", async () => {
    const h = build();
    h.ai.personOf.mockImplementation(async () => {
        h.isHere.value = false;
        return person(ben);
    });
    await h.view.onLine();
    expect(h.openMainView).not.toHaveBeenCalled();

    const room = build("c0000001-0000-4000-8000-000000000000");
    room.isHere.value = false;
    await room.view.onLine();
    expect(room.onSelect).not.toHaveBeenCalled();
    // still offered, so nothing is lost
    expect(room.view.line.value).not.toBeNull();
});

test("a room closed to the person takes the words with it, and says so once", async () => {
    const h = build("c0000001-0000-4000-8000-000000000000");

    await h.view.onLine();

    expect(h.ai.message.lose).toHaveBeenCalledTimes(1);
    expect(h.ai.message.discard).toHaveBeenCalledTimes(1);
    expect(h.showNotice).toHaveBeenCalledTimes(1);
});

test("one refused as gone after the person went to another room says so in a notice, as its strip is out of sight", async () => {
    const h = build("c0000001-0000-4000-8000-000000000000");
    h.activeChannelId.value = "c0000001-0000-4000-8000-000000000000" as unknown as null;
    h.ai.message.send.mockImplementation(async () => {
        h.activeChannelId.value = null;
        h.ai.message.state.isGone = true;
    });

    h.view.box.value?.onSend("From my AI");
    await flushPromises();

    expect(h.showNotice.mock.calls).toEqual([[expect.objectContaining({ text: "This message is no longer available. Ask your AI to prepare it again." })]]);
});

test("the line goes back to words kept in one that is gone, before anything takes their box", async () => {
    const h = build("c0000001-0000-4000-8000-000000000000");
    h.ai.message.state.isGone = true;
    h.ai.message.state.waiting = preparedMessage({ id: "a1000001-0000-4000-8000-000000000002" });
    h.ai.message.open.mockResolvedValue(null);

    await h.view.onLine();

    expect(h.onSelect).toHaveBeenCalledWith("c0000001-0000-4000-8000-000000000000");
});

test("the box takes nothing while a Discard is on its way", () => {
    const h = build();
    h.mainView.value = "newdm";
    h.directMessages.chosen = [person(ben)];

    h.ai.message.state.isDiscarding = true;

    expect(h.view.box.value?.isSending).toBe(true);
});
