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
// Acting on a message: editing the person's own message, deleting it behind a confirm, copying
// it, quoting it into the next message, and running an action the server listed on it. Each call
// answers in its own time, so an answer that a newer edit or a conversation switch overtook is
// dropped rather than laid over what the person sees now, and nothing resolves into state once
// the actions are stopped. A server-listed action names the function it calls; only a function
// under the chat's action prefix is ever called, so a listed action cannot reach any other
// function the platform exposes.
//
// The composable these tests are written to, in useMessageActions.partial.ts:
//
//   createMessageActions(dependencies: {
//       call: (name: string, args: Record<string, unknown>) => Promise<CallResult>,  the shell's call path
//       timelines: Pick<Timelines, "state" | "applyEvent">,  where an answer is laid over the message
//       personAliasGuid: string,                the session's alias, for a live message's own check
//       notify: (notice: ToastNotice) => void,  a toast: { code, text, icon }
//       writeText?: (text: string) => Promise<void>,  the clipboard; absent where there is none
//       threads?: Pick<Threads, "state" | "applyEvent">  the open thread, whose replies an answer also reaches
//   }): MessageActions
//
//   MessageActions = {
//       state: {
//           editing: { channelId: string, messageId: number, isSaving: boolean, error: ChatError | null } | null,
//           confirmingDelete: { kind: "delete" | "remove", channelId: string, message: TimelineMessage } | null,
//           quotes: Record<string, TimelineMessage>   the message being quoted, by conversation or thread key
//       },
//       startEdit(channelId: string, messageId: number): void,
//       startEditNewest(channelId: string, rootId?: number): boolean,   Up in an empty composer, a thread's with its root
//       cancelEdit(): void,
//       saveEdit(body: string): Promise<boolean>,
//       keepEditText(messageId: number, text: string): void,   what the open editor holds now
//       keptEditText(messageId: number): string | null,       an unfinished edit's text, until saved or cancelled
//       askDelete(channelId: string, message: TimelineMessage): void,   opens the confirm, calls nothing
//       askRemove(channelId: string, message: TimelineMessage): void,   a moderator's remove, the same confirm
//       cancelDelete(): void,
//       confirmDelete(): Promise<boolean>,
//       runAction(channelId: string, messageId: number, action: { id, label, call }): Promise<void>,
//       copy(message: TimelineMessage): Promise<void>,
//       startQuote(key: string, message: TimelineMessage): void,
//       cancelQuote(key: string): void,
//       switchConversation(channelId: string | null): void,   drops the editor and the confirm
//       stop(): void
//   }
//
// An edit answers { id, edited_at, pieces }, a delete { id, deleted_at }, as chat_edit_message and
// chat_delete_message do; a server action answers { notice }, the sentence the person is shown.
// A refusal is the call path's own: { ok: false, status, error: { code, severity, text }, retryAfterSeconds }.
import { canEditMessage, canPinIn, canRemoveIn, createMessageActions, isRemovable, isReportable, MenuEntry, messageMenu, messageRowRequests } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { createTimelines } from "../../../../../src/Communication/Chat/ChatShell/composables/useHistory.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { CallResult } from "../../../../../src/Communication/Chat/ChatShell/platformCall.partial";
import { messageForError } from "../../../../../src/Communication/Chat/ChatShell/errors.partial";
import { TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { createMessageMotion } from "../../../../../src/Communication/Chat/ChatShell/messageMotion.partial";

// #region Fixtures

const channel = "c0000001-0000-4000-8000-000000000000";
const otherChannel = "c0000002-0000-4000-8000-000000000000";
const me = "a0000001-0000-4000-8000-000000000000";
const meMerged = "a00000aa-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

/** A message in the shape a page carries it, with is_own and actions. Anna's unless told otherwise. */
function message(id: number, extra: Record<string, unknown> = {}): TimelineMessage {
    return {
        id,
        parent_id: null,
        quoted_message_id: null,
        quoted: null,
        shown_in_channel: false,
        person_alias_guid: anna,
        sender_nick_name: "Anna",
        sender_last_name: "Reyes",
        sender_avatar_url: null,
        sender_listed: true,
        message_type: "text",
        body: `message ${id}`,
        pieces: null,
        blocks: null,
        metadata: null,
        visibility: "visible",
        visibility_notice: null,
        is_own: false,
        actions: [],
        created_at: "2026-10-15T09:00:00Z",
        edited_at: null,
        deleted_at: null,
        ...extra
    } as unknown as TimelineMessage;
}

function own(id: number, extra: Record<string, unknown> = {}): TimelineMessage {
    return message(id, { person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Ellis", is_own: true, ...extra });
}

const ok = (data: unknown): CallResult => ({ ok: true, data });

const refused = (code: string, text: string): CallResult => ({
    ok: false,
    status: 400,
    error: { code, severity: "failed", text },
    retryAfterSeconds: null
});

type Call = { name: string, args: Record<string, unknown> };

/**
 * The actions over real timelines holding the given messages in the open channel, a call path
 * answering each call with the next answer, a deferred one when the test resolves it by hand.
 */
async function setup(messages: TimelineMessage[], answers: Array<CallResult | Deferred<CallResult>> = [], options: { writeText?: (copy: unknown) => Promise<void>, pageHref?: () => string, threads?: unknown, roomKind?: (channelId: string) => "channel" | "person" | "group" | null } = {}): Promise<{
    actions: ReturnType<typeof createMessageActions>,
    timelines: ReturnType<typeof createTimelines>,
    calls: Call[],
    notices: jest.Mock
}> {
    const timelines = createTimelines({
        motion: createMessageMotion(),
        mask: platformMask,
        limits: () => ({ history_page_size: 50 }),
        fetchPage: async channelId => ({ messages: channelId === channel ? messages : [message(900, { body: "elsewhere" })], read_cursor: null, unread_count: 0, has_more: false })
    });
    await timelines.loadNewest(channel);
    await timelines.loadNewest(otherChannel);

    const calls: Call[] = [];
    const notices = jest.fn();
    const actions = createMessageActions({
        call: (name: string, args: Record<string, unknown>) => {
            calls.push({ name, args });
            const answer = answers.shift() ?? ok({});
            return "promise" in answer ? answer.promise : Promise.resolve(answer);
        },
        timelines,
        isSending: () => false,
        personAliasGuid: me,
        notify: notices,
        mask: platformMask,
        ...options
    } as unknown as Parameters<typeof createMessageActions>[0]);

    return { actions, timelines, calls, notices };
}

function held(timelines: ReturnType<typeof createTimelines>, id: number, channelId = channel): TimelineMessage {
    return timelines.state(channelId).messages.find(m => m.id === id) as TimelineMessage;
}

async function flush(): Promise<void> {
    for (let i = 0; i < 5; i++) {
        await Promise.resolve();
    }
}

function noticeTexts(notices: jest.Mock): string[] {
    return notices.mock.calls.map(([notice]) => (notice as { text: string }).text);
}

// #endregion Fixtures

describe("editing the person's own message", () => {
    test("calls chat_edit_message with the message and the new body, and lays the answer over the message", async () => {
        const { actions, timelines, calls } = await setup([own(42, { body: "See you at 8" })], [ok({ id: 42, edited_at: "2026-10-15T09:05:00Z" })]);

        actions.startEdit(channel, 42);
        expect(actions.state.editing).toEqual(expect.objectContaining({ channelId: channel, messageId: 42 }));

        expect(await actions.saveEdit("See you at 9")).toBe(true);

        expect(calls).toEqual([{ name: "chat_edit_message", args: { p_message_id: 42, p_body: "See you at 9" } }]);
        expect(held(timelines, 42).body).toBe("See you at 9");
        expect(held(timelines, 42).edited_at).toBe("2026-10-15T09:05:00Z");
        expect(actions.state.editing).toBeNull();
    });

    test("a refusal keeps the editor open with the server's sentence, and the message as it was", async () => {
        const { actions, timelines, calls } = await setup([own(42, { body: "See you at 8" })], [refused("rpc.not_editable", "This message can't be edited.")]);

        actions.startEdit(channel, 42);
        expect(await actions.saveEdit("See you at 9")).toBe(false);

        expect(calls.map(c => c.name)).toEqual(["chat_edit_message"]);
        expect(actions.state.editing).toEqual(expect.objectContaining({ channelId: channel, messageId: 42, isSaving: false }));
        expect(actions.state.editing?.error?.text).toBe("This message can't be edited.");
        expect(held(timelines, 42).body).toBe("See you at 8");
        expect(held(timelines, 42).edited_at).toBeNull();
    });

    test.each(["2026-10-15T09:05:00Z", null])("a late edit receipt closes the editor without replacing newer words (%s)", async edited_at => {
        const answer = deferred<CallResult>();
        const { actions, timelines } = await setup([own(42)], [answer]);
        actions.startEdit(channel, 42);
        const saving = actions.saveEdit("two");
        timelines.applyEvent(channel, "message.edited", { id: 42, body: "three", rev: 8, edited_at: "2026-10-15T09:06:00Z" });
        answer.resolve(ok({ id: 42, edited_at }));
        expect(await saving).toBe(true);
        expect(actions.state.editing).toBeNull();
        expect(held(timelines, 42).body).toBe("three");
    });

    // One person edits on two devices. The save is answered before the other device's earlier edit is heard.
    test.each([
        ["made before the save is left out", "2026-10-15T09:05:00Z", "third"],
        ["made after the save is taken", "2026-10-15T09:07:00Z", "from the phone"]
    ])("an edit heard after the save's answer and %s", async (_when, edited_at, body) => {
        const { actions, timelines } = await setup([own(42)], [ok({ id: 42, edited_at: "2026-10-15T09:06:00Z" })]);
        actions.startEdit(channel, 42);
        expect(await actions.saveEdit("third")).toBe(true);

        timelines.applyEvent(channel, "message.edited", { id: 42, rev: 8, body: "from the phone", edited_at });

        expect(held(timelines, 42).body).toBe(body);
    });

    test("an edit receipt without a revision keeps older edits out without suppressing a separate hide", async () => {
        const answer = deferred<CallResult>();
        const { actions, timelines } = await setup([own(42)], [answer]);
        actions.startEdit(channel, 42);
        const saving = actions.saveEdit("third");
        timelines.applyEvent(channel, "message.edited", { id: 42, rev: 8, body: "second", edited_at: "2026-10-15T09:05:00Z" });
        answer.resolve(ok({ id: 42, edited_at: "2026-10-15T09:06:00Z" }));
        expect(await saving).toBe(true);
        timelines.applyEvent(channel, "message.edited", { id: 42, rev: 7, body: "first", edited_at: "2026-10-15T09:04:00Z" });
        expect(held(timelines, 42).body).toBe("third");
        timelines.applyEvent(channel, "message.visibility", { id: 42, rev: 6, state: "hidden", notice: "Hidden" });
        expect(held(timelines, 42).body).toBeNull();
    });

    test("is saving while the call is out", async () => {
        const answer = deferred<CallResult>();
        const { actions } = await setup([own(42)], [answer]);

        actions.startEdit(channel, 42);
        const saving = actions.saveEdit("changed");

        expect(actions.state.editing?.isSaving).toBe(true);
        answer.resolve(ok({ id: 42, edited_at: "2026-10-15T09:05:00Z" }));
        await saving;
    });

    // The second edit's answer landing first must not be undone by the first's arriving late, and
    // the first's landing early must not close the editor the second edit still has open.
    test.each([["the second answer first", "second-first"], ["the first answer first", "first-first"]] as const)(
        "an answer overtaken by a second edit of the same message is dropped: %s",
        async (_order, order) => {
            const first = deferred<CallResult>();
            const second = deferred<CallResult>();
            const { actions, timelines, calls } = await setup([own(42, { body: "original" })], [first, second]);

            actions.startEdit(channel, 42);
            const firstSave = actions.saveEdit("first try");
            actions.startEdit(channel, 42);
            const secondSave = actions.saveEdit("second try");
            expect(calls.map(c => c.args.p_body)).toEqual(["first try", "second try"]);

            if (order === "second-first") {
                second.resolve(ok({ id: 42, edited_at: "2026-10-15T09:06:00Z" }));
                await secondSave;
                first.resolve(ok({ id: 42, edited_at: "2026-10-15T09:05:00Z" }));
                await firstSave;
            }
            else {
                first.resolve(ok({ id: 42, edited_at: "2026-10-15T09:05:00Z" }));
                await firstSave;
                expect(actions.state.editing).toEqual(expect.objectContaining({ messageId: 42, isSaving: true }));
                second.resolve(ok({ id: 42, edited_at: "2026-10-15T09:06:00Z" }));
                await secondSave;
            }

            expect(held(timelines, 42).body).toBe("second try");
            expect(held(timelines, 42).edited_at).toBe("2026-10-15T09:06:00Z");
            expect(actions.state.editing).toBeNull();
        }
    );

    test.each([["a refusal", "refused"], ["an acceptance", "accepted"]] as const)(
        "%s overtaken by a conversation switch does not touch the editor open in the next conversation",
        async (_what, outcome) => {
            const first = deferred<CallResult>();
            const { actions, calls } = await setup([own(42)], [first]);
            await Promise.resolve();

            actions.startEdit(channel, 42);
            const saving = actions.saveEdit("changed");
            expect(calls.map(c => c.name)).toEqual(["chat_edit_message"]);

            actions.switchConversation(otherChannel);
            actions.startEdit(otherChannel, 900);
            first.resolve(outcome === "refused" ? refused("authz.not_author", "You can only edit your own messages.") : ok({ id: 42, edited_at: "2026-10-15T09:05:00Z" }));
            await saving;

            expect(actions.state.editing).toEqual({ channelId: otherChannel, messageId: 900, isSaving: false, error: null });
        }
    );

    test("cancel closes the editor and calls nothing", async () => {
        const { actions, calls } = await setup([own(42)]);

        actions.startEdit(channel, 42);
        expect(actions.state.editing).not.toBeNull();
        actions.cancelEdit();

        expect(actions.state.editing).toBeNull();
        expect(calls).toEqual([]);
    });
});

// An edit left unfinished keeps its words: a second edit or a conversation switch closes the
// first editor without a question, so what was typed in it is kept, by message, until that edit
// is saved or cancelled. It is kept in memory for the page's life and never written to storage,
// so nothing is left for another person on the browser, nor to clear at sign-out.
describe("the text of an unfinished edit", () => {
    test("comes back when the same message is edited again after a second edit closed it", async () => {
        const { actions } = await setup([own(42, { body: "See you at 8" }), own(43, { body: "Bring snacks" })]);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "See you at 9, not 8");
        actions.startEdit(channel, 43);

        expect(actions.keptEditText(42)).toBe("See you at 9, not 8");
        expect(actions.keptEditText(43)).toBeNull();

        actions.startEdit(channel, 42);
        expect(actions.keptEditText(42)).toBe("See you at 9, not 8");
    });

    test("is kept across a conversation switch", async () => {
        const { actions } = await setup([own(42)]);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "half typed");
        actions.switchConversation(otherChannel);
        actions.switchConversation(channel);

        expect(actions.keptEditText(42)).toBe("half typed");
    });

    test("is not kept once the words are the message's own again", async () => {
        const { actions } = await setup([own(42)]);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "half typed");
        actions.keepEditText(42, null);

        expect(actions.keptEditText(42)).toBeNull();
    });

    test("closing the edit of one message leaves the edit open on another", async () => {
        const { actions } = await setup([own(42), own(43)]);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "half typed");
        actions.startEdit(channel, 43);
        actions.keepEditText(43, "the open one");
        actions.cancelEdit(42);

        expect(actions.keptEditText(42)).toBeNull();
        expect(actions.keptEditText(43)).toBe("the open one");
        expect(actions.state.editing?.messageId).toBe(43);
    });

    test("is found by its room, with the names its mentions are drawn with", async () => {
        const { actions } = await setup([own(42)]);
        const pieces = [{ type: "mention", text: "@Ada", person_alias_guid: "a0000001-0000-4000-8000-000000000000" }];

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "half typed", pieces);

        expect(actions.editsIn(new Set([otherChannel]))).toEqual([]);
        expect(actions.editsIn(new Set([channel]))).toEqual([{ messageId: 42, channelId: channel, text: "half typed", pieces }]);
        expect(actions.keptEditPieces(42)).toEqual(pieces);

        actions.stop();
        expect(actions.editsIn(new Set([channel]))).toEqual([]);
    });

    test("still counts as an edit after a switch, until it is taken up again and cancelled", async () => {
        const { actions } = await setup([own(42)]);
        expect(actions.hasEdit).toBe(false);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "half typed");
        actions.switchConversation(otherChannel);
        expect(actions.state.editing).toBeNull();
        expect(actions.hasEdit).toBe(true);

        actions.switchConversation(channel);
        actions.startEdit(channel, 42);
        actions.cancelEdit();
        expect(actions.hasEdit).toBe(false);
    });

    test("is forgotten once the edit is saved", async () => {
        const { actions } = await setup([own(42)], [ok({ id: 42, edited_at: "2026-10-15T09:05:00Z" })]);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "changed");
        expect(await actions.saveEdit("changed")).toBe(true);

        expect(actions.keptEditText(42)).toBeNull();
    });

    test("stays while a refused save keeps the editor open", async () => {
        const { actions } = await setup([own(42)], [refused("rpc.not_editable", "This message can't be edited.")]);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "changed");
        expect(await actions.saveEdit("changed")).toBe(false);

        expect(actions.keptEditText(42)).toBe("changed");
    });

    test.each([
        ["another conversation", (actions: ReturnType<typeof createMessageActions>) => actions.switchConversation(otherChannel)],
        ["another edit", (actions: ReturnType<typeof createMessageActions>) => actions.startEdit(channel, 43)]
    ])("is kept, and its refusal told, when the save is refused after the person went on to %s", async (_where, goOn) => {
        const answer = deferred<CallResult>();
        const { actions, notices } = await setup([own(42), own(43)], [answer]);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "changed");
        const saving = actions.saveEdit("changed");
        goOn(actions);
        answer.resolve(refused("rpc.not_editable", "This message can't be edited."));
        await saving;

        expect(noticeTexts(notices)).toEqual(["Your edit wasn't saved. This message can't be edited."]);
        expect(actions.keptEditText(42)).toBe("changed");
    });

    test("saved twice, waits for both answers, and a refusal of the second leaves the first unsure", async () => {
        const [first, second] = [deferred<CallResult>(), deferred<CallResult>()];
        const { actions } = await setup([own(42)], [first, second]);
        const held = (): object[] => actions.editsIn(new Set([channel]));

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "changed");
        const saves = [actions.saveEdit("changed")];
        actions.startEdit(channel, 42);
        saves.push(actions.saveEdit("changed"));
        first.resolve(refused("rpc.timeout", ""));
        await saves[0];
        expect(held()).toEqual([]);

        second.resolve(refused("rpc.not_editable", "This message can't be edited."));
        await saves[1];
        expect(held()).toMatchObject([{ text: "changed", isUnsure: true }]);
    });

    test("tells no refusal of an edit cancelled while it was being saved", async () => {
        const answer = deferred<CallResult>();
        const { actions, notices } = await setup([own(42)], [answer]);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "never mind");
        const saving = actions.saveEdit("never mind");
        actions.cancelEdit();
        answer.resolve(refused("rpc.not_editable", "This message can't be edited."));
        await saving;

        expect(notices).not.toHaveBeenCalled();
    });

    test("is forgotten once the edit is cancelled", async () => {
        const { actions } = await setup([own(42)]);

        actions.startEdit(channel, 42);
        actions.keepEditText(42, "never mind");
        actions.cancelEdit();

        expect(actions.keptEditText(42)).toBeNull();
    });

    // a late report from an editor already closed must not bring back words the person let go
    test("is only kept for the message open in the editor", async () => {
        const { actions } = await setup([own(42), own(43)]);

        actions.keepEditText(42, "no editor open");
        actions.startEdit(channel, 43);
        actions.keepEditText(42, "another message's editor");

        expect(actions.keptEditText(42)).toBeNull();
    });

    test("is held in memory only, never written to the browser's storage", async () => {
        const setItem = jest.spyOn(Storage.prototype, "setItem");
        try {
            const { actions } = await setup([own(42), own(43)]);

            actions.startEdit(channel, 42);
            actions.keepEditText(42, "private words");
            actions.startEdit(channel, 43);
            actions.switchConversation(otherChannel);

            expect(setItem).not.toHaveBeenCalled();
            expect(JSON.stringify({ ...window.localStorage })).not.toContain("private words");
            expect(JSON.stringify({ ...window.sessionStorage })).not.toContain("private words");
        }
        finally {
            setItem.mockRestore();
        }
    });
});

// Up in an empty composer edits the newest message the person could edit: their own, live,
// shown and not a block post, which the database would refuse.
describe("editing the newest own message", () => {
    test("skips others' messages, deleted, hidden and block posts, and opens the newest own sendable one", async () => {
        const { actions } = await setup([
            own(10, { body: "older own" }),
            own(11, { is_own: undefined, person_alias_guid: me, body: "own by the session's alias, from a live copy" }),
            own(12, { deleted_at: "2026-10-15T09:01:00Z", body: null }),
            own(13, { visibility: "hidden", visibility_notice: "Hidden by a moderator.", body: null }),
            own(14, { message_type: "system", blocks: [{ type: "text", text: "Card", fallback: { type: "text", text: "Card" } }] }),
            message(15, { body: "Anna's, newest" })
        ]);

        expect(actions.startEditNewest(channel)).toBe(true);

        expect(actions.state.editing).toEqual(expect.objectContaining({ channelId: channel, messageId: 11 }));
    });

    test("an own message sent under a merged alias counts, by the page's is_own", async () => {
        const { actions } = await setup([own(20, { person_alias_guid: meMerged, is_own: true }), message(21)]);

        expect(actions.startEditNewest(channel)).toBe(true);

        expect(actions.state.editing?.messageId).toBe(20);
    });

    test("with nothing the person could edit, opens nothing", async () => {
        const { actions } = await setup([own(30), message(31)]);
        expect(actions.startEditNewest(channel)).toBe(true);
        actions.cancelEdit();

        const empty = await setup([message(32), own(33, { deleted_at: "2026-10-15T09:01:00Z", body: null })]);

        expect(empty.actions.startEditNewest(channel)).toBe(false);
        expect(empty.actions.state.editing).toBeNull();
    });
});

describe("deleting the person's own message", () => {
    test("asking opens the confirm and calls nothing; only the confirm calls chat_delete_message", async () => {
        const target = own(42);
        const { actions, timelines, calls, notices } = await setup([target], [ok({ id: 42, deleted_at: "2026-10-15T09:07:00Z" })]);

        actions.askDelete(channel, target);
        expect(calls).toEqual([]);
        expect(actions.state.confirmingDelete).toEqual(expect.objectContaining({ channelId: channel }));

        expect(await actions.confirmDelete()).toBe(true);

        expect(calls).toEqual([{ name: "chat_delete_message", args: { p_message_id: 42 } }]);
        expect(held(timelines, 42).deleted_at).toBe("2026-10-15T09:07:00Z");
        expect(held(timelines, 42).body).toBeNull();
        expect(actions.state.confirmingDelete).toBeNull();
        expect(noticeTexts(notices)).toEqual(["Message deleted"]);
    });

    test("cancelling the confirm calls nothing and leaves the message", async () => {
        const target = own(42);
        const { actions, timelines, calls } = await setup([target]);

        actions.askDelete(channel, target);
        expect(actions.state.confirmingDelete).not.toBeNull();
        actions.cancelDelete();
        await flush();

        expect(calls).toEqual([]);
        expect(actions.state.confirmingDelete).toBeNull();
        expect(held(timelines, 42).deleted_at).toBeNull();
    });

    test("a refusal leaves the message and says the server's sentence", async () => {
        const target = own(42);
        const { actions, timelines, notices } = await setup([target], [refused("authz.not_author", "You can only delete your own messages.")]);

        actions.askDelete(channel, target);
        expect(await actions.confirmDelete()).toBe(false);

        expect(held(timelines, 42).deleted_at).toBeNull();
        expect(noticeTexts(notices)).toEqual(["You can only delete your own messages."]);
        // what the person asked did not happen, so the toast is a failure, which stays until let go
        expect(notices.mock.calls).toEqual([[expect.objectContaining({ code: "authz.not_author", tone: "failure" })]]);
    });
});

describe("removing a link's preview from the person's own message", () => {
    const stamped = { v: 1, preview: { url: "https://serve.example.org/foodbank", host: "serve.example.org", site: null, title: "Volunteer shifts", description: null } };

    test("takes the card away at once and calls chat_remove_preview with the message", async () => {
        const answer = deferred<CallResult>();
        const { actions, timelines, calls } = await setup([own(42, { metadata: stamped })], [answer]);

        const removing = actions.removePreview(channel, held(timelines, 42));

        expect(held(timelines, 42).metadata).toEqual({ v: 1, removed: true });
        expect(calls).toEqual([{ name: "chat_remove_preview", args: { p_message_id: 42 } }]);
        answer.resolve(ok({}));
        expect(await removing).toBe(true);
        expect(held(timelines, 42).metadata).toEqual({ v: 1, removed: true });
    });

    test("a refusal puts the card back and says why with the shared toast", async () => {
        const { actions, timelines, notices } = await setup([own(42, { metadata: stamped })], [refused("rpc.message_hidden", "This message is hidden.")]);

        expect(await actions.removePreview(channel, held(timelines, 42))).toBe(false);

        expect(held(timelines, 42).metadata).toEqual(stamped);
        expect(noticeTexts(notices)).toEqual(["This message is hidden."]);
    });

    test("a refusal puts back nothing over a change that landed while it was out", async () => {
        const answer = deferred<CallResult>();
        const { actions, timelines } = await setup([own(42, { metadata: stamped })], [answer]);

        const removing = actions.removePreview(channel, held(timelines, 42));
        // an edit to another link cleared the card on the platform meanwhile
        timelines.applyEvent(channel, "message.preview", { id: 42, channel_id: channel, metadata: null, rev: 9 });
        answer.resolve(refused("rpc.message_hidden", "This message is hidden."));
        await removing;

        expect(held(timelines, 42).metadata).toBeNull();
    });

    test("once stopped, nothing is called", async () => {
        const { actions, timelines, calls } = await setup([own(42, { metadata: stamped })]);
        actions.stop();

        expect(await actions.removePreview(channel, held(timelines, 42))).toBe(false);

        expect(calls).toEqual([]);
        expect(held(timelines, 42).metadata).toEqual(stamped);
    });
});

describe("a server-listed action", () => {
    const approve = { id: "approve", label: "Approve", call: "chat_action_approve" };

    test("calls its function with the message and the action, and toasts the answer's sentence", async () => {
        const { actions, calls, notices } = await setup([message(42)], [ok({ notice: "Approved. Anna will be told." })]);

        await actions.runAction(channel, 42, approve);

        expect(calls).toEqual([{ name: "chat_action_approve", args: { p_message_id: 42, p_action_id: "approve" } }]);
        expect(noticeTexts(notices)).toEqual(["Approved. Anna will be told."]);
    });

    test("a refusal toasts the refusal's sentence", async () => {
        const { actions, notices } = await setup([message(42)], [refused("rpc.not_allowed", "Only leaders can approve this.")]);

        await actions.runAction(channel, 42, approve);

        expect(noticeTexts(notices)).toEqual(["Only leaders can approve this."]);
    });

    test.each([
        ["another platform function", "chat_delete_message"],
        ["the prefix alone", "chat_action_"],
        ["capital letters", "chat_action_Approve"],
        ["a path", "chat_action_x/../chat_delete_message"],
        ["a space and more", "chat_action_x; select 1"],
        ["a prefix not at the start", "x_chat_action_approve"]
    ])("a call outside the action prefix, %s, is never called", async (_what, call) => {
        const { actions, calls } = await setup([message(42)], [ok({ notice: "Done." }), ok({ notice: "Done." })]);

        await actions.runAction(channel, 42, { id: "x", label: "Do it", call });
        await actions.runAction(channel, 42, approve);

        expect(calls.map(c => c.name)).toEqual(["chat_action_approve"]);
    });
});

describe("copying a message's text", () => {
    test("writes to the clipboard and says so", async () => {
        const writeText = jest.fn(async () => undefined);
        const { actions, notices } = await setup([message(42, { body: "Doors open at 6" })], [], { writeText });

        await actions.copy(message(42, { body: "Doors open at 6" }));

        expect(writeText).toHaveBeenCalledTimes(1);
        expect(noticeTexts(notices)).toEqual(["Text copied"]);
    });

    test("hands the clipboard the message's links and formatting, and a link's own address as it is", async () => {
        const written: unknown[] = [];
        const { actions } = await setup([], [], { writeText: async copy => void written.push(copy) });
        const linked = message(42, { body: "[site](https://example.org)", pieces: [{ type: "link", text: "site", url: "https://example.org" }] });

        await actions.copy(linked);
        await actions.copy(linked, "https://example.org");

        expect(written).toEqual([{ text: "site (https://example.org)", html: expect.stringContaining("<a href=") }, "https://example.org"]);
    });

    test("where there is no clipboard, says copy isn't available", async () => {
        const { actions, notices } = await setup([message(42)]);

        await actions.copy(message(42));

        expect(noticeTexts(notices)).toEqual(["Copy isn't available here"]);
    });
});

describe("copying a link to a message", () => {
    const page = "https://church.example.org/chat?ChannelGuid=c0000009-0000-4000-8000-000000000000&Message=9#top";

    test("writes the chat page's link to the message, ids only, and says Link copied", async () => {
        const writeText = jest.fn(async (_text: string) => undefined);
        const { actions, notices } = await setup([message(42, { body: "Doors open at 6" })], [], { writeText, pageHref: () => page });

        await actions.copyLink(channel, message(42, { body: "Doors open at 6" }));

        expect(writeText.mock.calls).toEqual([[`https://church.example.org/chat?ChannelGuid=${channel}&Message=42`]]);
        expect(notices.mock.calls).toEqual([[{ code: "link-copied", text: "Link copied", icon: "copy" }]]);
    });

    test("a reply's link names its thread's root", async () => {
        const writeText = jest.fn(async (_text: string) => undefined);
        const { actions } = await setup([message(42)], [], { writeText, pageHref: () => page });

        await actions.copyLink(channel, message(43, { parent_id: 40 }));

        expect(writeText.mock.calls).toEqual([[`https://church.example.org/chat?ChannelGuid=${channel}&ThreadRoot=40&Message=43`]]);
    });

    test("a clipboard the browser refuses, or none, says copy isn't available, as copying text does", async () => {
        const refusing = await setup([message(42)], [], { writeText: async () => Promise.reject(new Error("denied")), pageHref: () => page });
        await refusing.actions.copyLink(channel, message(42));
        expect(noticeTexts(refusing.notices)).toEqual(["Copy isn't available here"]);

        const none = await setup([message(42)], [], { pageHref: () => page });
        await none.actions.copyLink(channel, message(42));
        expect(noticeTexts(none.notices)).toEqual(["Copy isn't available here"]);
    });

    test("after stop, nothing is written or said", async () => {
        const writeText = jest.fn(async (_text: string) => undefined);
        const { actions, notices } = await setup([message(42)], [], { writeText, pageHref: () => page });
        actions.stop();

        await actions.copyLink(channel, message(42));

        expect(writeText).not.toHaveBeenCalled();
        expect(notices).not.toHaveBeenCalled();
    });
});

describe("the message being quoted", () => {
    test("is held per conversation, so a quote started in one is not drawn in another, and cancel drops it", async () => {
        const { actions } = await setup([message(42)]);

        actions.startQuote(channel, message(42));

        expect(actions.state.quotes[channel]?.id).toBe(42);
        expect(actions.state.quotes[otherChannel]).toBeUndefined();

        actions.cancelQuote(channel);
        expect(actions.state.quotes[channel]).toBeUndefined();
    });
});

describe("after stop", () => {
    test.each([["an edit", "edit"], ["a delete", "delete"], ["a server action", "action"]] as const)("%s answering resolves nothing into state", async (_what, kind) => {
        const answer = deferred<CallResult>();
        const target = own(42, { body: "original" });
        const { actions, timelines, calls, notices } = await setup([target], [answer]);

        let pending: Promise<unknown>;
        if (kind === "edit") {
            actions.startEdit(channel, 42);
            pending = actions.saveEdit("changed");
        }
        else if (kind === "delete") {
            actions.askDelete(channel, target);
            pending = actions.confirmDelete();
        }
        else {
            pending = actions.runAction(channel, 42, { id: "approve", label: "Approve", call: "chat_action_approve" });
        }
        expect(calls).toHaveLength(1);
        const editingBefore = JSON.stringify(actions.state.editing);

        actions.stop();
        answer.resolve(kind === "edit"
            ? ok({ id: 42, edited_at: "2026-10-15T09:05:00Z" })
            : kind === "delete" ? ok({ id: 42, deleted_at: "2026-10-15T09:07:00Z" }) : ok({ notice: "Approved." }));
        await pending;
        await flush();

        expect(held(timelines, 42).body).toBe("original");
        expect(held(timelines, 42).edited_at).toBeNull();
        expect(held(timelines, 42).deleted_at).toBeNull();
        expect(JSON.stringify(actions.state.editing)).toBe(editingBefore);
        expect(notices).not.toHaveBeenCalled();
    });

    test("starts no new call", async () => {
        const target = own(42);
        const { actions, calls } = await setup([target]);
        actions.startEdit(channel, 42);
        expect(actions.state.editing).not.toBeNull();

        actions.stop();
        await actions.saveEdit("changed");
        actions.askDelete(channel, target);
        await actions.confirmDelete();
        await actions.runAction(channel, 42, { id: "approve", label: "Approve", call: "chat_action_approve" });

        expect(calls).toEqual([]);
    });

    // The words of an unfinished edit are this person's, held only while chat runs for them.
    test("forgets the text of every unfinished edit", async () => {
        const { actions } = await setup([own(42)]);
        actions.startEdit(channel, 42);
        actions.keepEditText(42, "half typed");

        actions.stop();

        expect(actions.keptEditText(42)).toBeNull();
    });
});

// The edit's answer carries the pieces the server built for the new body, so a mention typed in
// the editor is drawn as the person's name at once, never as its raw token until the live copy.
describe("the edit's answer", () => {
    test("lays the server's pieces over the message with the new body", async () => {
        const lee = "a0000007-0000-4000-8000-000000000000";
        const pieces = [{ type: "text", text: "Thanks " }, { type: "mention", text: "@Lee Leader", person_alias_guid: lee }];
        const { actions, timelines } = await setup([own(42, { body: "Thanks" })], [ok({ id: 42, edited_at: "2026-10-15T09:05:00Z", pieces })]);

        actions.startEdit(channel, 42);
        expect(await actions.saveEdit(`Thanks <@${lee}>`)).toBe(true);

        expect(held(timelines, 42).body).toBe(`Thanks <@${lee}>`);
        expect(held(timelines, 42).pieces).toEqual(pieces);
    });
});

// A reply shown only in its thread is the person's own message like any other, edited in the
// drawer: Up in the thread's composer opens the newest of their replies there, and an edit's or a
// delete's answer reaches the reply the open thread holds, which no timeline does.
describe("a reply in the open thread", () => {
    const root = 40;

    function reply(id: number, extra: Record<string, unknown> = {}): TimelineMessage {
        return own(id, { parent_id: root, shown_in_channel: false, body: `reply ${id}`, ...extra });
    }

    function fakeThreads(replies: TimelineMessage[]): { state: { thread: Record<string, unknown> }, applyEvent: jest.Mock } {
        return {
            state: { thread: { channelId: channel, rootId: root, root: message(root), replies } },
            applyEvent: jest.fn()
        };
    }

    test("Up in the thread's composer opens the newest of the person's own replies there", async () => {
        const threads = fakeThreads([reply(41), reply(42), message(43, { parent_id: root }), reply(44, { deleted_at: "2026-10-15T09:01:00Z", body: null })]);
        const { actions } = await setup([own(10)], [], { threads });

        expect(actions.startEditNewest(channel, root)).toBe(true);

        expect(actions.state.editing).toEqual(expect.objectContaining({ channelId: channel, messageId: 42 }));
    });

    test("a reply on its way holds Up in its thread's composer alone", async () => {
        const threads = fakeThreads([reply(41)]);
        const { actions } = await setup([own(10)], [], { threads, isSending: (_: string, rootId: number | null) => rootId === root });

        expect(actions.startEditNewest(channel, root)).toBe(false);
        expect(actions.state.editing).toBeNull();
        expect(actions.startEditNewest(channel)).toBe(true);
    });

    test("Up in the thread's composer opens nothing for another thread than the one open", async () => {
        const threads = fakeThreads([reply(41)]);
        const { actions } = await setup([own(10)], [], { threads });

        expect(actions.startEditNewest(channel, 99)).toBe(false);
        expect(actions.state.editing).toBeNull();
    });

    test("an edit's answer reaches the reply in the open thread, with its pieces", async () => {
        const threads = fakeThreads([reply(42)]);
        const pieces = [{ type: "text", text: "fixed" }];
        const { actions } = await setup([own(10)], [ok({ id: 42, edited_at: "2026-10-15T09:05:00Z", pieces })], { threads });

        actions.startEdit(channel, 42);
        expect(await actions.saveEdit("fixed")).toBe(true);

        expect(threads.applyEvent).toHaveBeenCalledWith(channel, "message.edited", expect.objectContaining({ id: 42, body: "fixed", pieces, edited_at: "2026-10-15T09:05:00Z" }));
    });

    test("a delete's answer reaches the reply in the open thread", async () => {
        const target = reply(42);
        const threads = fakeThreads([target]);
        const { actions } = await setup([own(10)], [ok({ id: 42, deleted_at: "2026-10-15T09:07:00Z" })], { threads });

        actions.askDelete(channel, target);
        expect(await actions.confirmDelete()).toBe(true);

        expect(threads.applyEvent).toHaveBeenCalledWith(channel, "message.deleted", expect.objectContaining({ id: 42, deleted_at: "2026-10-15T09:07:00Z" }));
    });

    test("the person's own reply shown only in its thread may be edited", () => {
        expect(canEditMessage(reply(42), me)).toBe(true);
        expect(canEditMessage(message(43, { parent_id: root }), me)).toBe(false);
    });
});

describe("a refusal worded for the room's kind", () => {
    const notMember = refused("authz.not_member", "You're not a member of this channel.");
    const conversation = "You're not in this conversation.";
    const kindOf = (channelId: string): "group" | null => channelId === channel ? "group" : null;

    test("a delete refused in a group conversation says conversation, not channel", async () => {
        const target = own(42);
        const { actions, notices } = await setup([target], [notMember], { roomKind: kindOf });

        actions.askDelete(channel, target);
        await actions.confirmDelete();

        expect(noticeTexts(notices)).toEqual([conversation]);
    });

    test("an edit refused in a group conversation keeps the editor's error in the conversation's words", async () => {
        const { actions } = await setup([own(42)], [notMember], { roomKind: kindOf });

        actions.startEdit(channel, 42);
        await actions.saveEdit("changed");

        expect(messageForError(actions.state.editing!.error!)).toBe(conversation);
    });

    test("an action refused in a group conversation says conversation", async () => {
        const { actions, notices } = await setup([message(42)], [notMember], { roomKind: kindOf });

        await actions.runAction(channel, 42, { id: "approve", label: "Approve", call: "chat_action_approve" });

        expect(noticeTexts(notices)).toEqual([conversation]);
    });

    test("a room of no known kind keeps the server's sentence", async () => {
        const target = own(42);
        const { actions, notices } = await setup([target], [notMember]);

        actions.askDelete(channel, target);
        await actions.confirmDelete();

        expect(noticeTexts(notices)).toEqual(["You're not a member of this channel."]);
    });
});

// The message's menu is one list for the hover bar's More and the phone's sheet, in four groups the
// separator splits: the message itself, its place in the room, the server's actions, and the end.
describe("the message menu", () => {
    const leader = { isOwn: false, isInThread: false, isJoined: true, canPin: true, isModerator: false };
    const member = { isOwn: false, isInThread: false, isJoined: true, canPin: false, isModerator: false };

    function keys(entries: MenuEntry[]): string[] {
        return entries.map(entry => `${entry.group}:${entry.key}`);
    }

    test("the reader's own message: Edit and Copy, then Delete at the end", () => {
        const entries = messageMenu(own(42), { ...member, isOwn: true });

        expect(keys(entries)).toEqual(["message:edit", "message:copy", "message:link", "end:delete"]);
        expect(entries[0]).toEqual(expect.objectContaining({ label: "Edit message", icon: "pencil", hint: "Up" }));
        expect(entries[3]).toEqual(expect.objectContaining({ label: "Delete message", icon: "trash", isDanger: true }));
    });

    test("a leader sees Pin message in the place group, after Mark unread and before Block", () => {
        const entries = messageMenu(message(42), leader);

        expect(keys(entries)).toEqual(["message:copy", "message:link", "place:markUnread", "place:pin", "end:block", "end:report"]);
        expect(entries[3]).toEqual(expect.objectContaining({ label: "Pin message", icon: "pushpin" }));
    });

    test("a pinned message offers Unpin message instead", () => {
        const entries = messageMenu(message(42, { pinned_at: "2026-11-24T09:41:00Z" }), leader);

        expect(entries.filter(entry => entry.group === "place").map(entry => entry.key)).toEqual(["markUnread", "unpin"]);
        expect(entries.find(entry => entry.key === "unpin")).toEqual(expect.objectContaining({ label: "Unpin message", icon: "pushpin-off" }));
    });

    test("a member who may not pin sees only Mark unread in the place group", () => {
        expect(keys(messageMenu(message(42), member))).toEqual(["message:copy", "message:link", "place:markUnread", "end:block", "end:report"]);
    });

    // Mark unread moves the reader's own place back above someone else's message in the
    // conversation's feed; their own messages are already read, and a thread keeps its own place.
    test("Mark unread is offered on another person's message in the feed, with the unread dot's glyph", () => {
        const entries = messageMenu(message(42), member);

        expect(entries[2]).toEqual(expect.objectContaining({ key: "markUnread", label: "Mark unread", icon: "message-dot", group: "place" }));
    });

    test("Mark unread is never offered on the reader's own message, in the thread's drawer, on a reply kept to its thread, a system line, a block post or a deleted message", () => {
        const offersMark = (target: TimelineMessage, context = member): boolean => messageMenu(target, context).some(entry => entry.key === "markUnread");

        expect(offersMark(own(42), { ...member, isOwn: true })).toBe(false);
        expect(offersMark(message(42), { ...member, isInThread: true })).toBe(false);
        expect(offersMark(message(42, { parent_id: 7, shown_in_channel: false }))).toBe(false);
        expect(offersMark(message(42, { parent_id: 7, shown_in_channel: true }))).toBe(true);
        expect(offersMark(message(42, { message_type: "system" }))).toBe(false);
        expect(offersMark(message(42, { blocks: [{ type: "section", text: "Hi" }] }))).toBe(false);
        expect(offersMark(message(42, { deleted_at: "2026-11-28T10:00:00Z" }))).toBe(false);
    });

    test("the server's actions are their own group, by place in the list, one with a call outside the prefix drawn disabled", () => {
        const entries = messageMenu(message(42, { actions: [{ id: "a", label: "Approve", call: "chat_action_approve" }, { id: "b", label: "Nope", call: "chat_delete_message" }] }), leader);

        expect(keys(entries)).toEqual(["message:copy", "message:link", "place:markUnread", "place:pin", "server:action 0", "server:action 1", "end:block", "end:report"]);
        expect(entries[4]).toEqual(expect.objectContaining({ label: "Approve", icon: "bolt" }));
        expect(entries[4].isDisabled).toBeFalsy();
        expect(entries[5].isDisabled).toBe(true);
    });

    test("offers Copy text only where there are words to copy", () => {
        const offersCopy = (extra: Partial<TimelineMessage>): boolean => messageMenu(message(42, extra), member).some(entry => entry.key === "copy");
        const attachments = [{ id: "f1", key: "t/f1", kind: "image" as const, name: "hall.jpg", type: "image/jpeg", size: 1000, width: 800, height: 600 }];

        expect(offersCopy({ body: "The hall", attachments })).toBe(true);
        expect(offersCopy({ body: null, pieces: null, attachments })).toBe(false);
        expect(offersCopy({ body: "", pieces: [], attachments })).toBe(false);
    });

    // A message's link sits with Copy text, in the feed and in a thread alike, on anyone's message.
    test("Copy link to message follows Copy text in the message group, with the link glyph", () => {
        const entry = messageMenu(message(42), member).find(e => e.key === "link");

        expect(entry).toEqual({ key: "link", label: "Copy link to message", icon: "link", group: "message" });
        expect(keys(messageMenu(message(43, { parent_id: 40 }), { ...member, isInThread: true })).slice(0, 2)).toEqual(["message:copy", "message:link"]);
        expect(keys(messageMenu(own(42), { ...member, isOwn: true }))).toContain("message:link");
        expect(messageMenu(message(42), { ...member, isJoined: false })).toEqual([]);
    });

    test("a thread's drawer never offers Pin, as pins belong to the conversation's feed", () => {
        expect(keys(messageMenu(message(42), { ...leader, isInThread: true }))).toEqual(["message:copy", "message:link", "end:block", "end:report"]);
    });

    test("a reply kept to its thread, a system line and a block post are not pinnable", () => {
        const offersPin = (target: TimelineMessage): boolean => messageMenu(target, leader).some(entry => entry.key === "pin");

        expect(offersPin(message(42, { parent_id: 7, shown_in_channel: false }))).toBe(false);
        expect(offersPin(message(42, { parent_id: 7, shown_in_channel: true }))).toBe(true);
        expect(offersPin(message(42, { message_type: "system" }))).toBe(false);
        expect(offersPin(message(42, { blocks: [{ type: "section", text: "Hi" }] }))).toBe(false);
    });

    // The platform refuses a pin on any message that carries blocks, an empty list too.
    test("a message with an empty list of blocks is not pinnable either", () => {
        expect(messageMenu(message(42, { blocks: [] }), leader).some(entry => entry.key === "pin")).toBe(false);
    });

    test("a room the reader has not joined offers nothing", () => {
        expect(messageMenu(message(42), { ...leader, isJoined: false })).toEqual([]);
    });

    test("who may pin: any member of a direct message or group; in a channel its leader or a Chat Administrator", () => {
        expect(canPinIn("person", false, false)).toBe(true);
        expect(canPinIn("group", false, false)).toBe(true);
        expect(canPinIn("channel", false, false)).toBe(false);
        expect(canPinIn("channel", true, false)).toBe(true);
        expect(canPinIn("channel", false, true)).toBe(true);
        expect(canPinIn(null, true, true)).toBe(false);
    });

    test("a row's choice by its key becomes one request about the message", () => {
        const requests: unknown[] = [];
        const target = message(42, { actions: [{ id: "a", label: "Approve", call: "chat_action_approve" }] });
        const { actions } = messageRowRequests({ message: () => target, request: request => requests.push(request), openThread: () => undefined, pickerAnchor: anchor => anchor });

        actions.choose("pin", target);
        actions.choose("unpin", target);
        actions.choose("markUnread", target);
        actions.choose("copy", target);
        actions.choose("link", target);
        actions.choose("action 0", target);

        expect(requests).toEqual([
            { kind: "pin", message: target },
            { kind: "unpin", message: target },
            { kind: "markUnread", message: target },
            { kind: "copy", message: target },
            { kind: "link", message: target },
            { kind: "server", message: target, action: { id: "a", label: "Approve", call: "chat_action_approve" } }
        ]);
    });

    test("Report stands in the end group after Block, with the flag, and is no danger", () => {
        const entries = messageMenu(message(42), member);
        const report = entries.find(entry => entry.key === "report");

        expect(report).toEqual(expect.objectContaining({ label: "Report", icon: "flag", group: "end" }));
        expect(report?.isDanger).toBeFalsy();
    });

    // The platform refuses the rest; the menu only keeps from offering what it would refuse.
    test("Report is never offered on the reader's own message, a system line, a post from the church, a hidden or removed one, or a deleted one", () => {
        const offersReport = (target: TimelineMessage, context = member): boolean => messageMenu(target, context).some(entry => entry.key === "report");

        expect(offersReport(own(42), { ...member, isOwn: true })).toBe(false);
        expect(offersReport(message(42, { message_type: "system" }))).toBe(false);
        expect(offersReport(message(42, { person_alias_guid: null }))).toBe(false);
        expect(offersReport(message(42, { visibility: "hidden" }))).toBe(false);
        expect(offersReport(message(42, { visibility: "removed", visibility_notice: "Removed by a moderator." }))).toBe(false);
        expect(offersReport(message(42, { deleted_at: "2026-12-04T10:00:00Z" }))).toBe(false);
        expect(offersReport(message(42))).toBe(true);
    });

    test("Report is offered on a reply in the thread's drawer, and on a block post a person sent", () => {
        expect(keys(messageMenu(message(42, { parent_id: 7 }), { ...member, isInThread: true }))).toContain("end:report");
        expect(isReportable(message(42, { blocks: [{ type: "section", text: "Hi" }] }), false)).toBe(true);
    });

    // Blocking first and reporting later is the common order, so a block takes Block away but never Report.
    test("a message by someone the reader blocked still offers Report, though no longer Block", () => {
        const entries = messageMenu(message(42, { blocked: true, body: null, sender_nick_name: null, sender_last_name: null }), member);

        expect(keys(entries)).toContain("end:report");
        expect(keys(entries)).not.toContain("end:block");
    });

    test("a Chat Administrator in a channel sees Remove message last, in danger, with the hidden eye", () => {
        const entries = messageMenu(message(42), { ...member, isModerator: true });

        expect(keys(entries)).toEqual(["message:copy", "message:link", "place:markUnread", "end:block", "end:report", "end:remove"]);
        expect(entries[5]).toEqual(expect.objectContaining({ label: "Remove message", icon: "eye-off", isDanger: true }));
    });

    test("Remove message is offered on what Report is, and only to a moderator there", () => {
        const moderator = { ...member, isModerator: true };
        const offersRemove = (target: TimelineMessage, context = moderator): boolean => messageMenu(target, context).some(entry => entry.key === "remove");

        expect(offersRemove(message(42))).toBe(true);
        expect(offersRemove(message(42), member)).toBe(false);
        expect(offersRemove(own(42), { ...moderator, isOwn: true })).toBe(false);
        expect(offersRemove(message(42, { message_type: "system" }))).toBe(false);
        expect(offersRemove(message(42, { visibility: "removed" }))).toBe(false);
        expect(offersRemove(message(42, { visibility: "hidden" }))).toBe(false);
        expect(offersRemove(message(42, { deleted_at: "2026-12-04T10:00:00Z" }))).toBe(false);
        expect(isRemovable(message(42), false, false)).toBe(false);
        expect(isRemovable(message(42), false, true)).toBe(true);
    });

    // A direct message or a group has no moderator: what two or a few say to each other is theirs.
    test("who may remove: a Chat Administrator, and only in a channel", () => {
        expect(canRemoveIn("channel", true)).toBe(true);
        expect(canRemoveIn("channel", false)).toBe(false);
        expect(canRemoveIn("person", true)).toBe(false);
        expect(canRemoveIn("group", true)).toBe(false);
        expect(canRemoveIn(null, true)).toBe(false);
    });

    // Forward carries a message to up to five conversations, and Reply in direct message answers a
    // channel message's author alone; both reach a direct message, so both need DM Access.
    describe("Forward and Reply in direct message", () => {
        const dm = { ...member, canDirectMessage: true, isChannel: true };
        const offers = (target: TimelineMessage, key: string, context: Record<string, unknown> = dm): boolean =>
            messageMenu(target, { ...member, ...context }).some(entry => entry.key === key);

        test("follow Copy link to message in the message group, with their glyphs, on another person's channel message", () => {
            const entries = messageMenu(message(42), dm);

            expect(keys(entries)).toEqual(["message:copy", "message:link", "message:forward", "message:replyInDm", "place:markUnread", "end:block", "end:report"]);
            expect(entries[2]).toEqual({ key: "forward", label: "Forward", icon: "forward", group: "message" });
            expect(entries[3]).toEqual({ key: "replyInDm", label: "Reply in direct message", icon: "message", group: "message" });
        });

        test("Reply in direct message is for someone else's channel message alone; Forward is for the reader's own too, and in a group", () => {
            expect(keys(messageMenu(own(42), { ...dm, isOwn: true }))).toEqual(["message:edit", "message:copy", "message:link", "message:forward", "end:delete"]);
            expect(offers(message(42), "forward", { ...dm, isChannel: false })).toBe(true);
            expect(offers(message(42), "replyInDm", { ...dm, isChannel: false })).toBe(false);
            expect(offers(message(42, { person_alias_guid: null }), "replyInDm")).toBe(false);
            expect(offers(message(43, { parent_id: 40 }), "replyInDm", { ...dm, isInThread: true })).toBe(true);
        });

        // A bot takes no direct message, so its post offers no way to answer it in one; it may
        // still be forwarded, as any person's channel message may.
        test("Reply in direct message is never offered on a bot's post, which still offers Forward", () => {
            const botPost = message(42, { sender_is_bot: true });

            expect(offers(botPost, "replyInDm")).toBe(false);
            expect(offers(message(42, { sender_is_inactive: true }), "replyInDm")).toBe(false);
            expect(offers(botPost, "forward")).toBe(true);
        });

        test("neither is offered without DM Access, nor on a system line, a block post, a deleted, hidden or removed message, or a blocked person's", () => {
            const never: TimelineMessage[] = [
                message(42, { message_type: "system" }),
                message(42, { blocks: [{ type: "section", text: "Hi" }] }),
                message(42, { deleted_at: "2026-11-28T10:00:00Z" }),
                message(42, { visibility: "hidden" }),
                message(42, { visibility: "removed" }),
                message(42, { blocked: true })
            ];

            expect(offers(message(42), "forward", { ...dm, canDirectMessage: false })).toBe(false);
            expect(offers(message(42), "replyInDm", { ...dm, canDirectMessage: false })).toBe(false);
            expect(offers(message(42), "forward", member)).toBe(false);
            never.forEach(target => {
                expect(offers(target, "forward")).toBe(false);
                expect(offers(target, "replyInDm")).toBe(false);
            });
        });

        // A forward that carried no note has nothing of its own to carry on; its card is someone
        // else's words, which a forward of the forward would pass on without the original's state.
        test("a forward with no note of its own offers neither, a forward with a note or files offers both", () => {
            const carried = { id: 7, person_alias_guid: "a0000009-0000-4000-8000-000000000000", body: "Original words", created_at: "2026-12-07T09:00:00Z", kind: "forward" };

            expect(offers(message(42, { body: null, quoted_message_id: 7, quoted: carried }), "forward")).toBe(false);
            expect(offers(message(42, { body: null, quoted_message_id: 7, quoted: carried }), "replyInDm")).toBe(false);
            expect(offers(message(42, { body: "For your list", quoted_message_id: 7, quoted: carried }), "forward")).toBe(true);
            expect(offers(message(42, { body: null, quoted_message_id: 7, quoted: carried, attachments: [{ kind: "file", key: "k", name: "a.pdf", mime_type: "application/pdf", byte_size: 10 }] }), "forward")).toBe(true);
        });

        test("while chat cannot reach its server both are drawn but disabled", () => {
            const entries = messageMenu(message(42), { ...dm, isOffline: true });

            expect(entries.find(entry => entry.key === "forward")?.isDisabled).toBe(true);
            expect(entries.find(entry => entry.key === "replyInDm")?.isDisabled).toBe(true);
            expect(messageMenu(message(42), dm).find(entry => entry.key === "forward")?.isDisabled).toBeUndefined();
        });

        test("chosen, each becomes its request about the message", () => {
            const requests: unknown[] = [];
            const target = message(42);
            const { actions } = messageRowRequests({ message: () => target, request: request => requests.push(request), openThread: () => undefined, pickerAnchor: anchor => anchor });

            actions.choose("forward", target);
            actions.choose("replyInDm", target);

            expect(requests).toEqual([
                { kind: "forward", message: target },
                { kind: "replyInDm", message: target }
            ]);
        });
    });

    test("Report and Remove message chosen become their requests about the message", () => {
        const requests: unknown[] = [];
        const target = message(42);
        const { actions } = messageRowRequests({ message: () => target, request: request => requests.push(request), openThread: () => undefined, pickerAnchor: anchor => anchor });

        actions.choose("report", target);
        actions.choose("remove", target);

        expect(requests).toEqual([
            { kind: "report", message: target },
            { kind: "remove", message: target }
        ]);
    });
});

// A Chat Administrator removes another person's message in a channel behind the same confirm a
// delete asks: the platform swaps its body for its notice for everyone, live, as any hide does.
describe("removing another person's message as a moderator", () => {
    const removedAnswer = ok({ id: 42, visibility: "removed" });

    test("asking opens the confirm for a remove and calls nothing; only the confirm calls chat_remove_message", async () => {
        const target = message(42);
        const { actions, timelines, calls, notices } = await setup([target], [removedAnswer]);

        actions.askRemove(channel, target);
        expect(calls).toEqual([]);
        expect(actions.state.confirmingDelete).toEqual(expect.objectContaining({ kind: "remove", channelId: channel }));

        expect(await actions.confirmDelete()).toBe(true);

        expect(calls).toEqual([{ name: "chat_remove_message", args: { p_message_id: 42 } }]);
        expect(held(timelines, 42).visibility).toBe("removed");
        expect(held(timelines, 42).visibility_notice).toBe("Removed by a moderator.");
        expect(held(timelines, 42).body).toBeNull();
        expect(held(timelines, 42).deleted_at).toBeNull();
        expect(actions.state.confirmingDelete).toBeNull();
        expect(noticeTexts(notices)).toEqual(["Message removed"]);
    });

    test("a delete still asks as a delete", async () => {
        const target = own(42);
        const { actions } = await setup([target]);

        actions.askDelete(channel, target);

        expect(actions.state.confirmingDelete).toEqual(expect.objectContaining({ kind: "delete" }));
    });

    test("the message stays as it is until the answer, which the person waits for with the dialog closed", async () => {
        const target = message(42);
        const answer = deferred<CallResult>();
        const { actions, timelines } = await setup([target], [answer]);

        actions.askRemove(channel, target);
        const removing = actions.confirmDelete();
        expect(actions.state.confirmingDelete).toBeNull();
        expect(held(timelines, 42).body).toBe("message 42");

        answer.resolve(removedAnswer);
        expect(await removing).toBe(true);
        expect(held(timelines, 42).visibility).toBe("removed");
    });

    test("a refusal leaves the message and says why, worded as the platform words it", async () => {
        const target = message(42);
        const { actions, timelines, notices } = await setup([target], [{
            ok: false,
            status: 409,
            error: { code: "rpc.not_removable", severity: "failed", text: "This message can't be removed." },
            retryAfterSeconds: null
        }]);

        actions.askRemove(channel, target);
        expect(await actions.confirmDelete()).toBe(false);

        expect(held(timelines, 42).visibility).toBe("visible");
        expect(held(timelines, 42).body).toBe("message 42");
        expect(noticeTexts(notices)).toEqual(["This message can't be removed."]);
    });

    test("an answer that lands after the actions stopped lays nothing and says nothing", async () => {
        const target = message(42);
        const answer = deferred<CallResult>();
        const { actions, timelines, notices } = await setup([target], [answer]);

        actions.askRemove(channel, target);
        const removing = actions.confirmDelete();
        actions.stop();
        answer.resolve(removedAnswer);

        expect(await removing).toBe(false);
        expect(held(timelines, 42).visibility).toBe("visible");
        expect(notices).not.toHaveBeenCalled();
    });

    test("switching conversation closes the remove confirm as it does a delete's", async () => {
        const target = message(42);
        const { actions, calls } = await setup([target]);

        actions.askRemove(channel, target);
        actions.switchConversation(otherChannel);

        expect(actions.state.confirmingDelete).toBeNull();
        expect(calls).toEqual([]);
    });
});

// A pin shows at once on every copy held, as the save rule asks, and a refusal puts it back.
describe("pinning a message", () => {
    test("calls chat_pin_message, lays the pin over the message at once and the answer's time once it lands, and toasts", async () => {
        const answer = deferred<CallResult>();
        const target = message(42);
        const { actions, timelines, calls, notices } = await setup([target], [answer]);

        const saving = actions.setPinned(channel, target, true);
        expect(held(timelines, 42).pinned_at).toEqual(expect.any(String));

        answer.resolve(ok({ id: 42, channel_id: channel, pinned_at: "2026-11-28T10:00:00Z", pinned_by: me }));
        expect(await saving).toBe(true);

        expect(calls).toEqual([{ name: "chat_pin_message", args: { p_message_id: 42, p_is_pinned: true } }]);
        expect(held(timelines, 42).pinned_at).toBe("2026-11-28T10:00:00Z");
        expect(notices).toHaveBeenCalledWith({ code: "message-pinned", text: "Message pinned", icon: "pushpin" });
    });

    test("an unpin clears the pin and toasts Message unpinned", async () => {
        const target = message(42, { pinned_at: "2026-11-24T09:41:00Z" });
        const { actions, timelines, calls, notices } = await setup([target], [ok({ id: 42, channel_id: channel, pinned_at: null, pinned_by: null })]);

        expect(await actions.setPinned(channel, target, false)).toBe(true);

        expect(calls[0].args).toEqual({ p_message_id: 42, p_is_pinned: false });
        expect(held(timelines, 42).pinned_at).toBeNull();
        expect(noticeTexts(notices)).toEqual(["Message unpinned"]);
    });

    test("a refusal lays the old state back and toasts the server's sentence", async () => {
        const answer = deferred<CallResult>();
        const target = message(42);
        const { actions, timelines, notices } = await setup([target], [answer]);

        const saving = actions.setPinned(channel, target, true);
        expect(held(timelines, 42).pinned_at).toEqual(expect.any(String));
        answer.resolve(refused("rpc.pin_limit", "This room already has 50 pinned messages. Unpin one first."));

        expect(await saving).toBe(false);
        expect(held(timelines, 42).pinned_at ?? null).toBeNull();
        expect(noticeTexts(notices)).toEqual(["This room already has 50 pinned messages. Unpin one first."]);
    });

    test("the answer reaches the open thread's copy and the pinned list, which never hears the pin laid on before the server has it", async () => {
        const threads = { state: { thread: null }, applyEvent: jest.fn() };
        const pins = { applyEvent: jest.fn() };
        const target = message(42);
        const { actions } = await setup([target], [ok({ id: 42, channel_id: channel, pinned_at: "2026-11-28T10:00:00Z", pinned_by: me })], { threads, pins } as never);

        await actions.setPinned(channel, target, true);

        expect(threads.applyEvent).toHaveBeenCalledWith(channel, "message.pinned", { id: 42, channel_id: channel, pinned_at: "2026-11-28T10:00:00Z" });
        expect(pins.applyEvent.mock.calls).toEqual([[channel, "message.pinned", { id: 42, channel_id: channel, pinned_at: "2026-11-28T10:00:00Z" }]]);
    });

    // The answer carries no revision, so a live pin change heard while the call was out is newer
    // than it: another person's unpin that lands first is kept, not covered by the answer.
    test.each([["answered", true], ["refused", false]] as const)("a live pin change heard while the call is out outranks the call's %s", async (_how, isOk) => {
        const answer = deferred<CallResult>();
        const target = message(42);
        const { actions, timelines } = await setup([target], [answer]);

        const saving = actions.setPinned(channel, target, true);
        timelines.applyEvent(channel, "message.pinned", { id: 42, channel_id: channel, pinned_at: "2026-11-28T10:00:05Z", rev: 7 });
        answer.resolve(isOk ? ok({ id: 42, channel_id: channel, pinned_at: "2026-11-28T10:00:00Z" }) : refused("rpc.pin_limit", "This room already has 50 pinned messages. Unpin one first."));
        await saving;

        expect(held(timelines, 42).pinned_at).toBe("2026-11-28T10:00:05Z");
    });

    test("after stop, calls nothing", async () => {
        const target = message(42);
        const { actions, calls } = await setup([target]);
        actions.stop();

        expect(await actions.setPinned(channel, target, true)).toBe(false);
        expect(calls).toEqual([]);
    });
});

// Mark unread moves the person's place back above another's message. The line and the bold show at
// once and the visit holds the position, and the call goes out in the same turn: a save still in
// flight names an older mark, so it cannot land over this one. Success says nothing more; a refusal
// puts it all back.
describe("marking a message unread", () => {
    const answer = { channel_id: channel, read_cursor: 41, last_message_id: 50, is_marked_unread: true, first_unread_id: 42, unread_count: 9, mention_count: 1, all_mention_count: 0 };

    /** The visit's read position as the shell hands it over. */
    function position(): { log: string[], markUnread: jest.Mock } {
        const log: string[] = [];
        return {
            log,
            markUnread: jest.fn((_channelId: string, target: TimelineMessage) => {
                log.push(`mark ${target.id}`);
                return (given: { unread_count: number } | null) => log.push(given ? `answered ${given.unread_count}` : "undo");
            })
        };
    }

    test("shows the mark and calls chat_mark_unread at once, lays the answer on and toasts nothing", async () => {
        const { log, markUnread } = position();
        const target = message(42);
        const { actions, calls, notices } = await setup([target], [ok(answer)], { markUnread } as never);

        const marking = actions.markUnread(channel, target);
        expect(log).toEqual(["mark 42"]);
        expect(calls).toEqual([{ name: "chat_mark_unread", args: { p_channel_id: channel, p_message_id: 42 } }]);
        expect(await marking).toBe(true);

        expect(log).toEqual(["mark 42", "answered 9"]);
        expect(notices).not.toHaveBeenCalled();
    });

    test.each([
        ["nothing reached", { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null } as CallResult, "Couldn't mark unread. Try again in a moment."],
        ["no answer in time", { ok: false, status: 0, error: { code: "rpc.timeout", severity: "failed" }, retryAfterSeconds: null } as CallResult, "Couldn't mark unread. Try again in a moment."],
        ["over the cap", { ok: false, status: 429, error: { code: "rpc.rate_limited", severity: "failed", text: "Too many requests." }, retryAfterSeconds: 30 } as CallResult, "Couldn't mark unread. Try again in a moment."],
        ["refused for good", refused("rpc.not_markable", "This message can't be marked unread."), "This message can't be marked unread."]
    ])("refused (%s), puts the line, the position and the bold back and toasts why", async (_case, refusal, words) => {
        const { log, markUnread } = position();
        const target = message(42);
        const { actions, notices } = await setup([target], [refusal], { markUnread } as never);

        expect(await actions.markUnread(channel, target)).toBe(false);

        expect(log).toEqual(["mark 42", "undo"]);
        expect(noticeTexts(notices)).toEqual([words]);
        expect(notices.mock.calls).toEqual([[expect.objectContaining({ tone: "failure" })]]);
    });

    // Whether chat reaches its server is the connection owner's to say: Mark unread never says
    // the person is offline, only its own words.
    test.each([
        ["once", "Couldn't mark unread. Try again in a moment."]
    ])("a call that reached nothing toasts Mark unread's own words %s, never that the person is offline", async (_case, words) => {
        const { markUnread } = position();
        const target = message(42);
        const unreached = { ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null } as CallResult;
        const { actions, notices } = await setup([target], [unreached], { markUnread } as never);

        expect(await actions.markUnread(channel, target)).toBe(false);

        expect(noticeTexts(notices)).toEqual([words]);
    });

    test("after stop, shows and calls nothing", async () => {
        const { log, markUnread } = position();
        const target = message(42);
        const { actions, calls } = await setup([target], [], { markUnread } as never);
        actions.stop();

        expect(await actions.markUnread(channel, target)).toBe(false);
        expect(log).toEqual([]);
        expect(calls).toEqual([]);
    });
});
