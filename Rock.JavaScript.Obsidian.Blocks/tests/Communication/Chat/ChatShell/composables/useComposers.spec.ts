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

// The composers as the block wires them: a change the person makes to a box is kept as that
// place's draft and told to typing as the place it was typed in, and the conversation and the open
// thread are each given who else is typing there, for their typing bubbles. A box handing back the
// text it already holds is not the person typing. The drawer's reply composer is filled by the
// block, so its reply's send, its key and the strip of its failed replies are worked out here.
import { computed, nextTick, ref } from "vue";
import { useComposers } from "../../../../../src/Communication/Chat/ChatShell/composables/useComposers.partial";
import { quoteKey } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import type { Typing } from "../../../../../src/Communication/Chat/ChatShell/composables/usePresence.partial";
import type { ChatShell } from "../../../../../src/Communication/Chat/ChatShell/shell.partial";
import type { OpenThreadState } from "../../../../../src/Communication/Chat/ChatShell/composables/useThreads.partial";
import type { PendingMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const group = "c000000a-0000-4000-8000-000000000000";
const otherRoom = "c000000b-0000-4000-8000-000000000000";

function build(isBoxTaken = false) {
    const drafts: Record<string, string> = {};
    const typed: Array<[string, number | null, string]> = [];
    // the person's sends of the drawer's room, and the replies sent from its composer
    const pending: PendingMessage[] = [];
    const sent: Array<[number, string, boolean]> = [];
    const sender = { pending: (channelId: string) => channelId === otherRoom ? pending : [], retryAll: jest.fn(), discard: jest.fn() };
    const typing: Record<string, Typing> = {
        [group]: { typists: [{ alias: "anna", person: null }], names: "Anna", sentence: "Anna is typing…" },
        [quoteKey(otherRoom, 40)]: { typists: [{ alias: "sam", person: null }], names: "Sam", sentence: "Sam is typing…" }
    };
    const refuseFiles = jest.fn();
    const added = jest.fn();
    // each place's tray, as the shell keeps one per place for the page
    const trays: Record<string, { notice: string | null, endNotice: () => void, add: jest.Mock }> = {};
    const trayAt = (channelId: string, rootId?: number): { notice: string | null, endNotice: () => void, add: jest.Mock } => {
        const place = quoteKey(channelId, rootId);
        const tray = trays[place] ?? (trays[place] = { notice: null, endNotice: () => tray.notice = null, add: added });
        return tray;
    };
    const shell = ref({
        state: { phase: "ready", limits: { attachment_max_files: 10, attachment_max_bytes: 1000, attachment_types: ["application/pdf"] }, isComposerOpen: true },
        trayOf: trayAt,
        drafts: {
            of: (place: string) => ({ text: drafts[place] ?? "", mentions: [], isAlsoSent: false }),
            write: (place: string, text: string) => {
                drafts[place] = text;
            }
        },
        scheduled: { choice: () => ({ at: null }) },
        presence: {
            typed: (channelId: string, rootId: number | null, text: string) => typed.push([channelId, rootId, text]),
            typingIn: (place: string | null) => (place ? typing[place] : null) ?? null
        },
        sender,
        terms: { asks: () => false },
        sendReply: async (rootId: number, body: string, isShownInChannel: boolean) => {
            sent.push([rootId, body, isShownInChannel]);
        }
    } as unknown as ChatShell);
    const activeChannelId = ref<string | null>(group);
    // a thread of another room, opened from the threads list
    const drawnThread = ref({ channelId: otherRoom, rootId: 40, root: { id: 40 } } as OpenThreadState);
    const composers = useComposers({
        shell,
        activeChannelId,
        activeRow: ref(null),
        isJoinBarShown: ref(false),
        isBoxTaken: () => isBoxTaken,
        refuseFiles,
        drawnThread,
        panelKind: ref("thread"),
        isPanelHidden: ref(false),
        conversationQuoteKey: computed(() => activeChannelId.value ? quoteKey(activeChannelId.value) : null),
        threadQuoteKey: computed(() => quoteKey(drawnThread.value.channelId, drawnThread.value.rootId))
    });
    return { state: shell.value.state, composers, refuseFiles, added, drafts, typed, pending, sent, sender, trayAt, activeChannelId, drawnThread };
}

// Its place takes width from the editor, so a guess that turns out wrong makes the box a line taller
// as chat signs in.
test("the files' control is taken to be offered until chat has started, then as the platform says", () => {
    const h = build();
    h.state.limits = { ...h.state.limits, attachment_max_files: 0 };

    h.state.phase = "starting";
    expect(h.composers.isAttachOffered.value).toBe(true);

    h.state.phase = "ready";
    expect(h.composers.isAttachOffered.value).toBe(false);
});

test("a change in the conversation's box is kept as its draft and told as typing in the open conversation", () => {
    const h = build();

    h.composers.onDraftText(quoteKey(group), "Hi");

    expect(h.drafts[group]).toBe("Hi");
    expect(h.typed).toEqual([[group, null, "Hi"]]);
});

test("a change in the drawer's box is told as typing in its thread, in the thread's own room", () => {
    const h = build();

    h.composers.onDraftText(quoteKey(otherRoom, 40), "On it");

    expect(h.drafts[quoteKey(otherRoom, 40)]).toBe("On it");
    expect(h.typed).toEqual([[otherRoom, 40, "On it"]]);
});

test("a box handing back the text its draft already holds, as a send that keeps its text does, is not typing", () => {
    const h = build();
    h.drafts[group] = "Kept";

    h.composers.onDraftText(quoteKey(group), "Kept");

    expect(h.typed).toEqual([]);
});

// The whole conversation is where a file may be dropped, whichever box stands under it.
describe("a file dropped on the conversation", () => {
    function drop(h: ReturnType<typeof build>, types = ["Files"]): boolean[] {
        const event = (files: File[]): DragEvent => Object.defineProperty(new Event("drop", { cancelable: true }), "dataTransfer", { value: { types, files } }) as DragEvent;
        const over = event([]);
        const dropped = event(types.includes("Files") ? [new File(["hello"], "note.txt")] : []);
        h.composers.onConversationDragOver(over);
        h.composers.onConversationDrop(dropped);
        return [over.defaultPrevented, dropped.defaultPrevented];
    }

    test("goes in the box's tray", () => {
        const h = build();

        expect(drop(h)).toEqual([true, true]);
        expect(h.added).toHaveBeenCalledTimes(1);
        expect(h.refuseFiles).not.toHaveBeenCalled();
    });

    test("is refused in words where the box takes only words, and never left for the browser to open", () => {
        const h = build(true);

        expect(drop(h)).toEqual([true, true]);
        expect(h.refuseFiles).toHaveBeenCalledTimes(1);
        expect(h.added).not.toHaveBeenCalled();
    });

    test("words dragged there are left alone in either", () => {
        for (const h of [build(), build(true)]) {
            expect(drop(h, ["text/plain"])).toEqual([false, false]);
            expect(h.refuseFiles).not.toHaveBeenCalled();
        }
    });
});

// A tray's notice speaks of the box's last act, so the box ends it as the person changes its text
// and as it stops drawing that tray, at a room switch or a thread closed or changed.
describe("a tray's notice", () => {
    test("ends when the person changes its box's text, in the conversation or the drawer", () => {
        const h = build();
        h.trayAt(group).notice = "That GIF expired. Pick it again to send it.";
        h.trayAt(otherRoom, 40).notice = "GIFs were turned off, so the GIF was taken out.";

        h.composers.onDraftText(quoteKey(group), "Hi");
        h.composers.onDraftText(quoteKey(otherRoom, 40), "On it");

        expect(h.trayAt(group).notice).toBeNull();
        expect(h.trayAt(otherRoom, 40).notice).toBeNull();
    });

    test("stays when the box hands back the text its draft already holds", () => {
        const h = build();
        h.drafts[group] = "Kept";
        h.trayAt(group).notice = "That GIF expired. Pick it again to send it.";

        h.composers.onDraftText(quoteKey(group), "Kept");

        expect(h.trayAt(group).notice).toBe("That GIF expired. Pick it again to send it.");
    });

    test("ends when the conversation's box leaves its room, so coming back finds none", async () => {
        const h = build();
        expect(h.composers.conversationTray.value).toBe(h.trayAt(group));
        h.trayAt(group).notice = "That GIF expired. Pick it again to send it.";

        h.activeChannelId.value = otherRoom;
        await nextTick();
        h.activeChannelId.value = group;
        await nextTick();

        expect(h.trayAt(group).notice).toBeNull();
    });

    test("ends when the drawer's box leaves its thread", async () => {
        const h = build();
        expect(h.composers.threadTray.value).toBe(h.trayAt(otherRoom, 40));
        h.trayAt(otherRoom, 40).notice = "That GIF expired. Pick it again to send it.";

        h.drawnThread.value = { channelId: otherRoom, rootId: 41, root: { id: 41 } } as OpenThreadState;
        await nextTick();

        expect(h.trayAt(otherRoom, 40).notice).toBeNull();
    });

    test("stays while its box still draws it", async () => {
        const h = build();
        expect(h.composers.conversationTray.value).toBe(h.trayAt(group));
        h.trayAt(group).notice = "That GIF expired. Pick it again to send it.";

        h.drawnThread.value = { channelId: otherRoom, rootId: 41, root: { id: 41 } } as OpenThreadState;
        await nextTick();

        expect(h.trayAt(group).notice).toBe("That GIF expired. Pick it again to send it.");
    });
});

test("the conversation and the open thread are each given who else is typing in their place", () => {
    const h = build();

    expect(h.composers.conversationTyping.value?.sentence).toBe("Anna is typing…");
    expect(h.composers.threadTyping.value?.sentence).toBe("Sam is typing…");
});

// The drawer's reply composer, which the block fills as it fills the conversation's.
describe("the drawer's reply composer", () => {
    const failed = (localId: string, extra: Record<string, unknown> = {}): PendingMessage =>
        ({ localId, channelId: otherRoom, body: localId, status: "failed", errorCode: "rpc.transport", reason: { alone: "Chat is busy. Try again in a minute.", besideRetry: "Chat is busy.", canRetry: true }, parentId: 40, isShownInChannel: false, ...extra }) as unknown as PendingMessage;
    const refusal = { code: "authz.no_mention_all_right", severity: "permission", text: "You can't mention everyone in this channel." };

    test("sends a reply to the thread alone unless the switch is on", () => {
        const h = build();

        h.composers.onSendReply("Count me in");
        h.composers.onSendReply("And Sam", false);

        expect(h.sent).toEqual([[40, "Count me in", false], [40, "And Sam", false]]);
    });

    test("sends a reply to the conversation too when the switch is on", () => {
        const h = build();

        h.composers.onSendReply("Count me in", true);

        expect(h.sent).toEqual([[40, "Count me in", true]]);
    });

    // The reply composer types into the thread, not the conversation, so what it keeps for one place
    // (the names its chips draw, what it last said aloud) is the thread's.
    test("is keyed by its thread", () => {
        const h = build();

        expect(h.composers.threadComposerKey.value).toBe("thread:40");
    });

    test("counts the thread's failed replies in its strip, this thread's only", () => {
        const h = build();
        h.pending.push(failed("a"), failed("b"), failed("elsewhere", { parentId: 99 }), failed("plain", { parentId: null }));

        expect(h.composers.threadFailure.value?.count).toBe(2);
        expect(h.composers.threadFailure.value?.reason?.besideRetry).toBe("Chat is busy.");
    });

    // The strip speaks only for sends that can still go, so its Delete drops only those: a reply
    // refused for good keeps its row and its sentence until its own marker deletes it.
    test("Try again asks for each that can go, oldest first, in one go so they are sent in turn, and Delete drops each of those, never one refused for good", () => {
        const h = build();
        h.pending.push(failed("a"), failed("refused", { refusal, reason: { alone: refusal.text, besideRetry: refusal.text, canRetry: false } }), failed("b"));

        expect(h.composers.threadFailure.value).toMatchObject({ count: 2, canRetry: true, localIds: ["a", "refused", "b"] });

        h.composers.onRetryFailed(h.composers.threadSends.value);
        expect(h.sender.retryAll.mock.calls).toEqual([[["a", "b"]]]);

        h.composers.onDiscardFailed(h.composers.threadSends.value);
        expect(h.sender.discard.mock.calls).toEqual([["a"], ["b"]]);
    });

    test("draws no strip while every reply is on its way", () => {
        const h = build();
        h.pending.push(failed("a", { status: "sending", errorCode: null }));

        expect(h.composers.threadFailure.value).toBeNull();
    });
});
