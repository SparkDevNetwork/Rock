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
// Where a message's bar and menu send their actions: to the open conversation, or with a root to
// the thread the drawer draws, and nowhere when that place is gone. A press on an author opens the
// person's card, for the room it was pressed in; the delete confirm names a channel by its title
// and anything else as this conversation. The overlays are mounted in a bare host, as they live as
// long as the block does, over a shell faked in its real shape, with only the calls these cells reach.
/* eslint-disable @typescript-eslint/naming-convention */
import { mount, VueWrapper } from "@vue/test-utils";
import { Component, computed, defineComponent, h, inject, reactive, ref, ShallowRef, shallowRef } from "vue";
import { OverlaysView, useOverlaysView } from "../../../../../src/Communication/Chat/ChatShell/composables/useOverlaysView.partial";
import { Frame } from "../../../../../src/Communication/Chat/ChatShell/composables/useFrameView.partial";
import { EditTexts, editTextsKey, MessageActionRequest } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { OpenThreadState } from "../../../../../src/Communication/Chat/ChatShell/composables/useThreads.partial";
import { ChatShell } from "../../../../../src/Communication/Chat/ChatShell/shell.partial";
import { TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const team = "c0000001-0000-4000-8000-000000000000";
const pair = "c0000002-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";

const message = { id: 41, body: "Hello" } as TimelineMessage;

let host: VueWrapper | null = null;

afterEach(() => {
    host?.unmount();
    host = null;
});

function setUp(activeChannelId: string | null, thread: { channelId: string, rootId: number } | null = null, child: Component | null = null): { view: OverlaysView, actions: { startQuote: jest.Mock, askDelete: jest.Mock, removePreview: jest.Mock, copyLink: jest.Mock }, openCard: jest.Mock, openReactionPicker: jest.Mock, shell: ShallowRef<ChatShell> } {
    const state = reactive({ quotes: {} as Record<string, TimelineMessage>, editing: null, confirmingDelete: null as { channelId: string, message: TimelineMessage } | null });
    const actions = {
        state,
        startQuote: jest.fn(),
        removePreview: jest.fn(async () => true),
        copyLink: jest.fn(async () => undefined),
        askDelete: jest.fn((channelId: string, m: TimelineMessage) => {
            state.confirmingDelete = { channelId, message: m };
        })
    };
    // the card opens in the shell's profile, for the person and the room
    const openCard = jest.fn();
    const profile = { state: { card: null }, openCard };
    const rooms = { leaveOf: () => ({ kind: "idle" }) };
    const shell = shallowRef({ messageActions: actions, rooms, profile } as unknown as ChatShell);
    const openReactionPicker = jest.fn();
    const frame = {
        panelKind: ref(null),
        mainView: ref(null),
        panelElement: ref(undefined),
        mainElement: ref(undefined),
        isPhone: ref(false),
        drawnThread: shallowRef(thread as OpenThreadState | null),
        rooms: {
            roomTitles: computed(() => ({ [team]: "young-adults", [pair]: "Anna Reyes" })),
            roomKinds: computed(() => ({ [team]: "channel", [pair]: "person" }))
        },
        closePanel: jest.fn(),
        notePersonOpener: jest.fn(),
        openFromMainView: jest.fn(),
        openMainView: jest.fn(),
        onListPanel: jest.fn(),
        focusStop: jest.fn(() => null)
    } as unknown as Frame;
    let view!: OverlaysView;
    host = mount(defineComponent({
        setup() {
            view = useOverlaysView({
                shell,
                activeChannelId: ref(activeChannelId),
                personAliasGuid: ref(anna),
                rootElement: ref(undefined),
                frame,
                openReactionPicker,
                closeReactionPicker: jest.fn()
            });
            return () => h("div", child ? [h(child)] : []);
        }
    }));
    return { view, actions, openCard, openReactionPicker, shell };
}

test("an author or chip pressed opens their card where the opener says, for the room it was pressed in", () => {
    const { view, openCard } = setUp(team, { channelId: pair, rootId: 7 });
    const anchor = document.createElement("button");

    view.onMessageAction({ kind: "person", personAliasGuid: anna, anchor, place: "row" } as MessageActionRequest, null);
    expect(view.cardPlace.value).toBe("row");
    view.onMessageAction({ kind: "person", personAliasGuid: anna, anchor, place: "opener" } as MessageActionRequest, 7);

    expect(openCard.mock.calls).toEqual([[anna, team], [anna, pair]]);
    expect(view.cardAnchor.value).toBe(anchor);
    expect(view.cardPlace.value).toBe("opener");
    expect(view.cardOpenCount.value).toBe(2);
});

// The message box is one per column, the conversation's or the thread drawer's, so the picker is
// asked of the column it was asked in too.
test("the picker opens for the room and the column it was asked in, with what opened it and where it starts", () => {
    const { view, openReactionPicker } = setUp(team);
    const anchor = document.createElement("div");
    const opener = document.createElement("button");

    view.onMessageAction({ kind: "openPicker", message, anchor, opener } as MessageActionRequest, null);
    view.onMessageAction({ kind: "openPicker", message, anchor, opening: { startsOn: "full" } } as MessageActionRequest, null);

    expect(openReactionPicker.mock.calls).toEqual([["conversation", team, message, anchor, opener, undefined], ["conversation", team, message, anchor, undefined, { startsOn: "full" }]]);

    const thread = setUp(null, { channelId: pair, rootId: 7 });
    thread.view.onMessageAction({ kind: "openPicker", message, anchor, opener } as MessageActionRequest, 7);
    expect(thread.openReactionPicker.mock.calls).toEqual([["thread", pair, message, anchor, opener, undefined]]);
});

test("a quote waits under its place's key, and nothing is done once that place is gone", () => {
    const { view, actions } = setUp(null, { channelId: pair, rootId: 7 });

    view.onMessageAction({ kind: "quote", message } as MessageActionRequest, null);
    expect(actions.startQuote).not.toHaveBeenCalled();

    view.onMessageAction({ kind: "quote", message } as MessageActionRequest, 7);
    expect(actions.startQuote).toHaveBeenCalledWith(view.threadQuoteKey.value, message);
});

test("the delete confirm names a channel by its title, and anything else as this conversation", () => {
    const channel = setUp(team);
    channel.view.onMessageAction({ kind: "delete", message } as MessageActionRequest, null);
    expect(channel.view.deleteBody.value).toBe("It will be removed for everyone in young-adults. You can't undo this.");

    const direct = setUp(pair);
    direct.view.onMessageAction({ kind: "delete", message } as MessageActionRequest, null);
    expect(direct.view.deleteBody.value).toBe("It will be removed for everyone in this conversation. You can't undo this.");
});

test("Remove on a link's preview goes to the room it was pressed in, and nowhere once that place is gone", () => {
    const { view, actions } = setUp(null, { channelId: pair, rootId: 7 });

    view.onMessageAction({ kind: "removePreview", message } as MessageActionRequest, null);
    expect(actions.removePreview).not.toHaveBeenCalled();

    view.onMessageAction({ kind: "removePreview", message } as MessageActionRequest, 7);
    expect(actions.removePreview).toHaveBeenCalledWith(pair, message);

    const conversation = setUp(team);
    conversation.view.onMessageAction({ kind: "removePreview", message } as MessageActionRequest, null);
    expect(conversation.actions.removePreview).toHaveBeenCalledWith(team, message);
});

// A message's link names the room it was pressed in: the conversation's, or the open thread's.
test("Copy link to message copies the link for the room it was pressed in, and nothing once that place is gone", () => {
    const { view, actions } = setUp(team, { channelId: pair, rootId: 7 });

    view.onMessageAction({ kind: "link", message } as MessageActionRequest, null);
    view.onMessageAction({ kind: "link", message } as MessageActionRequest, 7);
    expect(actions.copyLink.mock.calls).toEqual([[team, message], [pair, message]]);

    const gone = setUp(null);
    gone.view.onMessageAction({ kind: "link", message } as MessageActionRequest, null);
    expect(gone.actions.copyLink).not.toHaveBeenCalled();
});

// An editor is drawn deep in a row, and the words of an edit left unfinished are the message
// actions' to keep, so the overlays hand every editor the keeping of the shell open now: a session
// begun afresh, for another person, keeps nothing the last one typed.
test("an editor reaches the open shell's message actions to keep and read an unfinished edit's words", () => {
    const seen: { editTexts: EditTexts | null } = { editTexts: null };
    const editor = defineComponent({
        setup() {
            seen.editTexts = inject(editTextsKey, null);
            return () => h("span");
        }
    });
    const { shell } = setUp(team, null, editor);
    const first = { keepEditText: jest.fn(), keptEditText: jest.fn(() => "half typed") };
    const next = { keepEditText: jest.fn(), keptEditText: jest.fn(() => null) };

    shell.value = { ...shell.value, messageActions: { ...shell.value.messageActions, ...first } } as unknown as ChatShell;
    seen.editTexts!.keepEditText(41, "half typed");
    expect(seen.editTexts!.keptEditText(41)).toBe("half typed");
    expect(first.keepEditText).toHaveBeenCalledWith(41, "half typed");

    shell.value = { ...shell.value, messageActions: { ...shell.value.messageActions, ...next } } as unknown as ChatShell;
    expect(seen.editTexts!.keptEditText(41)).toBeNull();
    expect(next.keptEditText).toHaveBeenCalledWith(41);
});
