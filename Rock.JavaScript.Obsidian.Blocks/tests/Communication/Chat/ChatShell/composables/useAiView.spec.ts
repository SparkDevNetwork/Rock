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
import { AiActivityOutcome, AiMessages } from "../../../../../src/Communication/Chat/ChatShell/aiCalls.partial";
import { AiMessageDependencies, createAiMessage } from "../../../../../src/Communication/Chat/ChatShell/composables/useAiMessage.partial";
import { PersonRow } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { fakeAi, preparedMessage } from "../aiShapes";

const ben = "a0000002-0000-4000-8000-000000000000";
const cara = "a0000003-0000-4000-8000-000000000000";
const person = (alias: string): PersonRow => ({ person_alias_guid: alias, nick_name: "Ben", last_name: "Cole", avatar_url: null });
const room = "c0000001-0000-4000-8000-000000000000";
const leadersOnly = { can_post: false, can_post_code: "authz.leaders_only", can_post_reason: "Only leaders and chat admins can post here." };
const scope = effectScope();

function build(channelId: string | null = null, rootId: number | null = null) {
    const ai = fakeAi("allowed");
    ai.message.state.opened = preparedMessage({ channelId, rootId, recipientId: channelId ? null : ben, audience: { kind: "person" } });
    ai.personOf.mockResolvedValue(person(ben));
    const directMessages = reactive({ chosen: [] as PersonRow[], boxText: "" });
    const row: { value: Record<string, unknown> | undefined } = shallowRef(undefined);
    const shell = {
        ai,
        rooms: { factsOf: () => null },
        directMessages,
        presence: { status: { now: () => 0 } },
        channels: { rowOf: () => row.value },
        drafts: { of: () => ({ text: "" }), append: jest.fn() },
        reloadChannel: jest.fn(async () => "refused")
    };
    const isHere = ref(true);
    const dependencies = {
        shell: shallowRef(shell),
        activeChannelId: ref<string | null>(null),
        drawnThread: ref<{ channelId: string; rootId: number } | null>(null),
        mainView: ref<string | null>(null),
        isConversationHidden: ref(false),
        isPanelHidden: ref(true),
        returnFocus: jest.fn(),
        askedHere: () => () => isHere.value,
        openMainView: jest.fn(async () => undefined),
        openPlace: jest.fn(),
        onSelect: jest.fn(),
        showNotice: jest.fn()
    };
    const view = scope.run(() => useAiView(dependencies as unknown as AiViewDependencies)) as ReturnType<typeof useAiView>;
    return { ...dependencies, isHere, row, ai, directMessages, view };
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

        expect(h.openMainView).toHaveBeenCalledWith("newdm", undefined, { isOnlyLost: true });
        h.mainView.value = "newdm";
        expect(h.view.place.value).toBe("new");
        expect(h.view.box.value?.isDraftKept).toBe(true);
    });

    test.each([[[]], [[cara]], [[ben, cara]]])("begins one with them when others are chosen (%j)", async chosen => {
        const h = build();
        h.directMessages.chosen = (chosen as string[]).map(person);

        await h.view.onLine();

        expect(h.openMainView).toHaveBeenCalledWith("newdm", [person(ben)], { isOnlyLost: true });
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

    const inRoom = build(room);
    inRoom.isHere.value = false;
    await inRoom.view.onLine();
    expect(inRoom.onSelect).not.toHaveBeenCalled();
    // still offered, so nothing is lost
    expect(inRoom.view.line.value).not.toBeNull();
});

test("a room closed to the person takes the words with it, and says so once", async () => {
    const h = build(room);

    await h.view.onLine();

    expect(h.ai.message.lose).toHaveBeenCalledTimes(1);
    expect(h.ai.message.discard).toHaveBeenCalledTimes(1);
    expect(h.showNotice).toHaveBeenCalledTimes(1);
});

// A phone shows one pane at a time, so the list is where a person has left the box for.
test.each([["conversation", null], ["thread", 12]])("the line names it again while its %s is behind a phone's list, and its box stays as it was", (at, rootId) => {
    const channelId = "c0000001-0000-4000-8000-000000000000";
    const h = build(channelId, rootId);
    h.activeChannelId.value = channelId;
    h.drawnThread.value = rootId === null ? null : { channelId, rootId };
    h.isPanelHidden.value = rootId === null;
    expect(h.view.line.value).toBeNull();
    const box = h.view.box.value;

    h.isConversationHidden.value = true;
    h.isPanelHidden.value = true;

    expect(h.view.line.value).toBe(h.ai.message.state.opened);
    expect(h.view.place.value).toBe(at);
    expect(h.view.box.value).toBe(box);
});

test("one refused as gone after the person went to another room says so in a notice, as its strip is out of sight", async () => {
    const h = build(room);
    h.activeChannelId.value = room;
    h.ai.message.send.mockImplementation(async () => {
        h.activeChannelId.value = null;
        h.ai.message.state.ended = "gone";
    });

    h.view.box.value?.onSend("From my AI");
    await flushPromises();

    expect(h.showNotice.mock.calls).toEqual([[expect.objectContaining({ text: "This message is no longer available. Ask your AI to prepare it again." })]]);
});

test("one refused as gone once the person is back at a phone's list says so in a notice, and one closed there with none of their words goes", async () => {
    const h = build(room);
    h.activeChannelId.value = room;
    h.ai.message.send.mockImplementation(async () => {
        h.isConversationHidden.value = true;
        h.ai.message.state.ended = "gone";
    });
    h.view.box.value?.onSend("From my AI");
    await flushPromises();
    expect(h.showNotice).toHaveBeenCalledTimes(1);

    const other = build(room);
    other.activeChannelId.value = room;
    other.isConversationHidden.value = true;
    other.row.value = leadersOnly;
    await flushPromises();
    expect(other.ai.message.discard).toHaveBeenCalledTimes(1);
});

test("the line goes back to words kept in one that is gone, before anything takes their box", async () => {
    const h = build(room);
    h.ai.message.state.ended = "gone";
    h.ai.message.state.waiting = preparedMessage({ id: "a1000001-0000-4000-8000-000000000002" });
    h.ai.message.open.mockResolvedValue(null);

    await h.view.onLine();

    expect(h.onSelect).toHaveBeenCalledWith("c0000001-0000-4000-8000-000000000000");
});

test("a room now for its leaders keeps the message in its box with the room's own reason, and gives it back when it opens", () => {
    const h = build(room);
    h.activeChannelId.value = room;
    h.ai.message.state.text = "From my AI";
    h.ai.message.state.isHeld = false;
    h.row.value = leadersOnly;

    expect(h.view.box.value).toMatchObject({ text: "From my AI", isHeld: true, ended: { title: "This message can't be sent", detail: "Only leaders and chat admins can post here." } });
    h.view.box.value?.onSend("From my AI");
    expect(h.ai.message.send).not.toHaveBeenCalled();
    expect(h.ai.message.discard).not.toHaveBeenCalled();
    expect(h.ai.message.lose).not.toHaveBeenCalled();

    h.row.value = { can_post: true };
    expect(h.view.box.value).toMatchObject({ isHeld: false, ended: null });
});

test("a room closed out of sight takes the AI's words, and keeps the person's on the line with why", async () => {
    for (const isChanged of [false, true]) {
        const h = build(room);
        Object.assign(h.ai.message, { isChanged });
        h.row.value = leadersOnly;
        await flushPromises();
        expect(h.ai.message.discard).toHaveBeenCalledTimes(isChanged ? 0 : 1);
        expect(h.view.lineTitle.value).toBe("This message can't be sent");
    }
});

/** A waiting message whose line is pressed, and the press's answer, which lands when it is called. */
function pressLine(h: ReturnType<typeof build>): { land: () => Promise<void> } {
    const message = h.ai.message.state.opened;
    let answer = (): void => undefined;
    Object.assign(h.ai.message.state, { opened: null, waiting: message });
    h.ai.message.open.mockImplementation(() => new Promise(resolve => {
        answer = () => {
            Object.assign(h.ai.message.state, { opened: message, waiting: null, text: message?.text });
            resolve(message);
        };
    }));
    h.shell.value.reloadChannel.mockResolvedValue("opened");
    void h.view.onLine();
    return {
        land: async () => {
            answer();
            await flushPromises();
        }
    };
}

const blocked = { can_post: false, can_post_code: "authz.dm_unavailable", can_post_reason: null };
const left = { can_post: false, can_post_code: "authz.join_required", can_post_reason: null };

describe.each([
    ["for its leaders", leadersOnly, "Only leaders and chat admins can post here."],
    ["with a person who can't be written to", blocked, "You can't send messages here."],
    ["one the person is no longer in", left, "Ask your AI to prepare it again."]
])("a room on screen, now %s, says why under a message whose line was pressed", (_name, closed, detail) => {
    test.each([[true], [false]])("closed before its words came (the person still where they pressed: %s)", async isHere => {
        const h = build(room);
        h.activeChannelId.value = room;
        const press = pressLine(h);
        h.isHere.value = isHere;
        h.row.value = closed;
        await flushPromises();

        await press.land();

        expect(h.ai.message.discard).not.toHaveBeenCalled();
        expect(h.view.place.value).toBe("conversation");
        expect(h.view.box.value).toMatchObject({ text: "Setup starts at 8.", isHeld: true, ended: { detail } });
    });

    test("closed after they came to a person who had gone into their own box", async () => {
        const h = build(room);
        h.activeChannelId.value = room;
        const press = pressLine(h);
        h.isHere.value = false;
        await press.land();
        // their box is still theirs, and the line offers the message
        expect(h.view.place.value).toBeNull();
        expect(h.view.line.value).not.toBeNull();

        h.row.value = closed;
        await flushPromises();

        expect(h.ai.message.discard).not.toHaveBeenCalled();
        expect(h.view.box.value).toMatchObject({ text: "Setup starts at 8.", ended: { detail } });

        // once shown it keeps its place when the room opens again
        h.row.value = { can_post: true };
        await flushPromises();
        expect(h.view.box.value?.ended).toBeNull();
    });
});

// Taken out of a private room, or the room archived or turned off for chat: it leaves the screen and every list.
test("a message whose room goes out of reach as its words come stays on the line, and a press says it can't be sent", async () => {
    const h = build(room);
    h.activeChannelId.value = room;
    h.row.value = { can_post: true };
    const press = pressLine(h);
    h.isHere.value = false;
    h.activeChannelId.value = null;
    h.row.value = undefined;
    await press.land();
    expect(h.ai.message.discard).not.toHaveBeenCalled();
    expect(h.view.line.value).not.toBeNull();

    h.isHere.value = true;
    h.shell.value.reloadChannel.mockResolvedValue("refused");
    await h.view.onLine();
    expect(h.showNotice.mock.calls).toEqual([[expect.objectContaining({ code: "ai-message-ended" })]]);
});

test("a message pressed for from another room waits on the line with why when its room closes before it was ever shown", async () => {
    const h = build(room);
    const press = pressLine(h);
    h.isHere.value = false;
    await press.land();
    h.row.value = leadersOnly;
    await flushPromises();

    expect(h.ai.message.discard).not.toHaveBeenCalled();
    expect(h.view.line.value).not.toBeNull();
    expect(h.view.lineTitle.value).toBe("This message can't be sent");

    // pressed again, it is shown there
    h.isHere.value = true;
    h.onSelect.mockImplementation(() => h.activeChannelId.value = room);
    await h.view.onLine();
    expect(h.view.box.value?.ended?.detail).toBe("Only leaders and chat admins can post here.");
});

test("a reply whose room closes while its thread is still being opened stays, and is shown once the thread is", async () => {
    const h = build(room, 7);
    h.activeChannelId.value = room;
    const press = pressLine(h);
    await press.land();
    expect(h.openPlace).toHaveBeenCalledTimes(1);

    h.row.value = leadersOnly;
    await flushPromises();
    expect(h.ai.message.discard).not.toHaveBeenCalled();

    h.isPanelHidden.value = false;
    h.drawnThread.value = { channelId: room, rootId: 7 };
    expect(h.view.place.value).toBe("thread");
});

test("a message shown and then left goes when its room closes", async () => {
    const h = build(room);
    h.activeChannelId.value = room;
    const press = pressLine(h);
    await press.land();
    expect(h.view.place.value).toBe("conversation");

    h.activeChannelId.value = null;
    await flushPromises();
    h.row.value = leadersOnly;
    await flushPromises();

    expect(h.ai.message.discard).toHaveBeenCalledTimes(1);
});

// The view over the real holder, as the platform's read takes out a message whose room refuses the person.
describe("a message is sent, discarded by the person, or says why once before it goes", () => {
    const words = preparedMessage({ channelId: room });
    const nothing: AiMessages = { isOn: true, opened: null, waiting: null };

    async function pressed(activeChannelId: string | null) {
        const h = build(room);
        let held: AiMessages = { ...nothing, waiting: { ...words, text: null } };
        let became: AiActivityOutcome = "expired";
        let isGone = false;
        let land = (): void => undefined;
        const listeners: Record<string, () => void> = {};
        const page = {
            visibilityState: "visible",
            hasFocus: () => true,
            addEventListener: (type: string, listener: () => void) => listeners[type] = listener,
            removeEventListener: () => undefined
        };
        const holder = createAiMessage({
            calls: {
                messages: async () => ({ ok: true, data: held }),
                open: () => new Promise(resolve => land = () => {
                    held = isGone ? nothing : { ...nothing, opened: words };
                    resolve(isGone ? { ok: false, error: { code: "rpc.ai_message_gone", severity: "failed" } } : { ok: true, data: held });
                }),
                discard: async () => ({ ok: true, data: held = nothing }),
                activity: async () => ({ ok: true, data: { rows: [{ id: words.id, outcome: became }], hasMore: false } })
            },
            isAllowed: true,
            isFramed: false,
            page: { document: page, window: page },
            now: () => Date.now(),
            notify: h.showNotice
        } as unknown as AiMessageDependencies);
        await holder.refresh();
        h.shell.value = { ...h.shell.value, ai: { ...h.ai, message: holder } } as unknown as typeof h.shell.value;
        h.shell.value.reloadChannel.mockResolvedValue("opened");
        h.activeChannelId.value = activeChannelId;
        h.row.value = { can_post: true };
        void h.view.onLine();
        return {
            ...h,
            holder,
            goOn: () => h.isHere.value = false,
            goneByNow: () => isGone = true,
            land: async () => {
                land();
                await flushPromises();
            },
            close: async () => {
                h.row.value = leadersOnly;
                await flushPromises();
            },
            /** The person comes back to the tab, and the platform holds the message no more. */
            comeBack: async (outcome: AiActivityOutcome = "expired") => {
                held = nothing;
                became = outcome;
                listeners.visibilitychange();
                await flushPromises();
            },
            /** What tells the person why now: the strip, the line, and every notice so far. */
            told: () => [h.view.box.value?.ended?.title ?? null, h.view.line.value ? h.view.lineTitle.value : null, h.showNotice.mock.calls.map(([notice]) => notice.text)]
        };
    }

    const cantBeSent = "This message can't be sent";
    const closedNotice = `${cantBeSent}. Only leaders and chat admins can post here.`;
    const goneNotice = "This message is no longer available. Ask your AI to prepare it again.";

    test("the strip still says why after the tab was behind another", async () => {
        const h = await pressed(room);
        h.goOn();
        await h.land();
        await h.close();
        expect(h.told()).toEqual([cantBeSent, null, []]);
        await h.comeBack();
        expect(h.told()).toEqual([cantBeSent, null, []]);
        expect(h.view.box.value?.ended?.detail).toBe("Only leaders and chat admins can post here.");
    });

    test("one the line kept for a person in another room is told in a notice as the platform lets it go", async () => {
        const h = await pressed(null);
        h.goOn();
        await h.land();
        await h.close();
        expect(h.told()).toEqual([null, cantBeSent, []]);
        await h.comeBack();
        expect(h.told()).toEqual([null, null, [closedNotice]]);
        expect(h.holder.state.opened).toBeNull();
    });

    test("one the platform let go before the room's change was heard is told in a notice, once", async () => {
        const h = await pressed(room);
        h.goOn();
        await h.land();
        await h.comeBack();
        await h.close();
        expect(h.told()).toEqual([null, null, [goneNotice]]);
    });

    test("one seen and left is told in a notice when its room closes out of sight, and only then goes", async () => {
        const h = await pressed(room);
        await h.land();
        expect(h.view.place.value).toBe("conversation");
        h.activeChannelId.value = null;
        await flushPromises();
        await h.close();
        expect(h.told()).toEqual([null, null, [closedNotice]]);
        expect(h.holder.state.opened).toBeNull();
    });

    test("one gone by the time it is pressed is told in one place: a strip where the closed room is on screen, else a notice", async () => {
        const closed = await pressed(room);
        closed.goneByNow();
        await closed.close();
        closed.goOn();
        await closed.land();
        expect(closed.told()).toEqual([cantBeSent, null, []]);

        const open = await pressed(room);
        open.goneByNow();
        open.goOn();
        await open.land();
        expect(open.told()).toEqual([null, null, [goneNotice]]);

        const stayed = await pressed(room);
        stayed.goneByNow();
        await stayed.land();
        expect(stayed.told()).toEqual(["This message is no longer available", null, []]);
    });

    test("one gone when pressed from another room is told in a notice to a person who left before it was shown", async () => {
        const h = await pressed(null);
        h.goneByNow();
        await h.land();
        expect(h.onSelect).toHaveBeenCalledWith(room);
        expect(h.told()).toEqual([null, null, [goneNotice]]);
        expect(h.holder.state.opened).toBeNull();
    });

    test.each([["sent"], ["discarded"]] as const)("one %s in another window goes quietly, as the person's own act", async outcome => {
        const h = await pressed(room);
        await h.land();
        await h.comeBack(outcome);
        expect(h.told()).toEqual([null, null, []]);
        expect(h.holder.state.opened).toBeNull();
    });
});

test("a room only paused keeps the message as it is", () => {
    const h = build(room);
    h.activeChannelId.value = room;
    h.row.value = { can_post: false, can_post_code: "rpc.read_only", can_post_reason: "Back at 9." };
    expect(h.view.box.value?.ended).toBeNull();
});

test("one another window sent says so, whatever became of its room", () => {
    const h = build(room);
    h.activeChannelId.value = room;
    h.ai.message.state.ended = "sent";
    h.row.value = leadersOnly;
    expect(h.view.box.value?.ended?.title).toBe("This message was already sent");
});

test("Close where the room takes no messages ends the message here first, so it needs no answer", () => {
    const h = build(room);
    h.activeChannelId.value = room;
    h.row.value = leadersOnly;
    h.view.box.value?.onDiscard();
    expect(h.ai.message.lose).toHaveBeenCalledTimes(1);
    expect(h.ai.message.discard).toHaveBeenCalledTimes(1);
});

test("changed words whose room can't be opened any more wait as an unsent draft of that room, and nothing else stays", async () => {
    const h = build(room);
    h.ai.message.state.text = "My own words";
    Object.assign(h.ai.message, { isChanged: true });

    await h.view.onLine();

    expect(h.shell.value.drafts.append.mock.calls).toEqual([[room, "My own words"]]);
    expect(h.ai.message.discard).toHaveBeenCalledTimes(1);
    expect(h.showNotice).toHaveBeenCalledTimes(1);
    expect(h.view.place.value).toBeNull();
});

test("changed words of a reply that has ended are shown over its conversation, as its thread may be gone", async () => {
    const h = build(room);
    h.ai.message.state.opened = preparedMessage({ channelId: room, rootId: 7 });
    h.ai.message.state.ended = "gone";
    Object.assign(h.ai.message, { isChanged: true });
    h.onSelect.mockImplementation(() => h.activeChannelId.value = room);
    h.shell.value.reloadChannel.mockResolvedValue("opened");

    await h.view.onLine();

    expect(h.openPlace).not.toHaveBeenCalled();
    expect(h.view.place.value).toBe("conversation");
});

test("changed words of a reply that has ended stay with their own conversation for a person who moved on while it was read", async () => {
    const h = build(room);
    h.ai.message.state.opened = preparedMessage({ channelId: room, rootId: 7 });
    h.ai.message.state.ended = "gone";
    Object.assign(h.ai.message, { isChanged: true });
    h.shell.value.reloadChannel.mockImplementation(async () => {
        h.activeChannelId.value = "c0000002-0000-4000-8000-000000000000";
        return "opened";
    });

    await h.view.onLine();
    expect(h.view.place.value).toBeNull();

    h.activeChannelId.value = room;
    expect(h.view.place.value).toBe("conversation");
});

test("one gone by the time it is pressed is said in a notice to a person who went on", async () => {
    const h = build(room);
    const message = h.ai.message.state.opened;
    h.ai.message.state.opened = null;
    h.ai.message.state.waiting = message;
    h.ai.message.open.mockImplementation(async () => {
        Object.assign(h.ai.message.state, { opened: message, waiting: null, ended: "gone" });
        h.isHere.value = false;
        return message;
    });

    await h.view.onLine();

    expect(h.onSelect).not.toHaveBeenCalled();
    expect(h.showNotice).toHaveBeenCalledTimes(1);
});

test("the box takes nothing while a Discard is on its way", () => {
    const h = build();
    h.mainView.value = "newdm";
    h.directMessages.chosen = [person(ben)];

    h.ai.message.state.isDiscarding = true;

    expect(h.view.box.value?.isSending).toBe(true);
});
