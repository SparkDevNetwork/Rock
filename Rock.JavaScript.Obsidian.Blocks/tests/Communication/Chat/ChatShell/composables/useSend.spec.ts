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
// Sending: a pending row at once, a timeline message once confirmed, and a failed send that
// keeps its text so it can be sent again.
import { createSender, isComposerOpen, mediaArgs, useSlowSend, isInConversation, isOwnedByConversation, JoinResult, lockedReason, newLocalId, quotePreview, sendFailure, SendResult, SenderDependencies, textAfterSend } from "../../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";
import { mount } from "@vue/test-utils";
import { computed, defineComponent, reactive, ref } from "vue";
import { sendingQuietMs } from "../../../../../src/Communication/Chat/ChatShell/feedLayout.partial";
import { createDrafts, Drafts, DraftStorage } from "../../../../../src/Communication/Chat/ChatShell/composables/useDrafts.partial";
import { quoteKey } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { createTimelines } from "../../../../../src/Communication/Chat/ChatShell/composables/useHistory.partial";
import { blockedCopy, platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { createMessageMotion } from "../../../../../src/Communication/Chat/ChatShell/messageMotion.partial";
import { AttachmentItem, ChatErrorSeverity, GifItem, PendingMessage, SidebarRow, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const channel = "c0000001-0000-4000-8000-000000000000";
const me = "a0000001-0000-4000-8000-000000000000";

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

async function setup(answers: Array<SendResult | Deferred<SendResult>>, extra: Partial<SenderDependencies> = {}): Promise<{
    sender: ReturnType<typeof createSender>,
    timelines: ReturnType<typeof createTimelines>,
    sent: string[]
}> {
    const sent: string[] = [];
    let next = 0;
    const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
    await timelines.loadNewest(channel);

    const sender = createSender({
        motion: createMessageMotion(),
        mask: platformMask,
        send: (_c, body) => {
            sent.push(body);
            const answer = answers.shift() as SendResult | Deferred<SendResult>;
            return "promise" in answer ? answer.promise : Promise.resolve(answer);
        },
        timelines,
        personAliasGuid: me,
        newLocalId: () => `local-${++next}`,
        ...extra
    });

    return { sender, timelines, sent };
}

describe("a message the person's own AI prepared", () => {
    const key = "a1000001-0000-4000-8000-000000000001";
    const lost: SendResult = { ok: false, error: { code: "rpc.transport", severity: "failed" } };
    const mismatch: SendResult = { ok: false, error: { code: "rpc.idempotency_mismatch", severity: "failed" } };

    test("goes under its own id, with nothing of the person's box in it", async () => {
        const answer = deferred<SendResult>();
        const { sender, timelines } = await setup([answer], { mentionsTyped: () => [{ type: "mention", text: "@Anna", person_alias_guid: me }] });
        const sending = sender.sendPrepared(channel, "Closes Friday.", key);
        await Promise.resolve();
        expect(sender.pending(channel)).toEqual([
            { localId: key, channelId: channel, body: "Closes Friday.", status: "sending", errorCode: null, startedAt: expect.any(Number), isPrepared: true }
        ]);
        answer.resolve({ ok: true, id: 51, createdAt: "2026-12-21T21:33:00Z" });
        expect(await sending).toEqual({ ok: true });
        expect(sender.pending(channel)).toEqual([]);
        expect(timelines.state(channel).messages.map(m => [m.id, m.client_key])).toEqual([[51, key]]);
    });

    test("one the platform sends itself goes that way alone, in the thread it answers", async () => {
        const send = jest.fn(async (): Promise<SendResult> => ({ ok: true, id: 52, createdAt: "2026-12-21T21:33:00Z" }));
        const { sender, sent, timelines } = await setup([]);
        const sending = sender.sendPrepared(channel, "Closes Friday.", key, { rootId: 7, send });
        expect(sender.pending(channel)[0]).toMatchObject({ parentId: 7, isShownInChannel: false });
        expect(await sending).toEqual({ ok: true });
        expect(timelines.state(channel).messages).toEqual([]);

        expect(await sender.sendPrepared(channel, "Closes Friday.", key, { rootId: null, send })).toEqual({ ok: true });
        expect(send).toHaveBeenCalledTimes(2);
        expect(sent).toEqual([]);
    });

    test("refused, it leaves no failed row and answers why", async () => {
        const { sender } = await setup([lost]);
        expect(await sender.sendPrepared(channel, "Closes Friday.", key)).toEqual(lost);
        expect(sender.pending(channel)).toEqual([]);
        expect(sender.lastFailure()).toBeNull();
    });

    test("a copy landing under its id is not taken as these words", async () => {
        const answer = deferred<SendResult>();
        const { sender } = await setup([answer]);
        const sending = sender.sendPrepared(channel, "My words.", key);
        await Promise.resolve();
        sender.landed({ id: 50, client_key: key });
        answer.resolve(mismatch);
        expect(await sending).toEqual(mismatch);
    });

    test("one posted with its answer lost asks once more which words were posted", async () => {
        const answer = deferred<SendResult>();
        const { sender, sent } = await setup([answer, mismatch]);
        const sending = sender.sendPrepared(channel, "My words.", key);
        await Promise.resolve();
        sender.landed({ id: 50, client_key: key });
        answer.resolve(lost);
        expect(await sending).toEqual(mismatch);
        expect(sent).toHaveLength(2);
    });
});

describe("createSender", () => {
    test("a send shows a pending row until the platform confirms it", async () => {
        const answer = deferred<SendResult>();
        const { sender, timelines } = await setup([answer]);

        const sending = sender.send(channel, "hello");

        expect(sender.pending(channel)).toEqual([
            { localId: "local-1", channelId: channel, body: "hello", status: "sending", errorCode: null, startedAt: expect.any(Number) }
        ]);
        expect(timelines.state(channel).messages).toEqual([]);

        answer.resolve({ ok: true, id: 41, createdAt: "2026-09-23T10:00:00Z" });
        expect(await sending).toBe(true);

        expect(sender.pending(channel)).toEqual([]);
        const [confirmed] = timelines.state(channel).messages;
        expect(confirmed.id).toBe(41);
        expect(confirmed.body).toBe("hello");
        expect(confirmed.person_alias_guid).toBe(me);
    });

    test.each([
        ["in the conversation", undefined],
        ["in a thread", { parentId: 7, isShownInChannel: false }],
        ["in a thread and the conversation", { parentId: 7, isShownInChannel: true }]
    ])("a send %s answered as deleted since settles its row and puts nothing on the page", async (_where, reply) => {
        const onReplyConfirmed = jest.fn();
        const { sender, timelines } = await setup([{ ok: true, id: 41, createdAt: "2026-09-23T10:00:00Z", isDeleted: true }], { onReplyConfirmed });

        expect(await sender.send(channel, "hello", undefined, reply)).toBe(true);

        expect(sender.pending(channel)).toEqual([]);
        expect(timelines.state(channel).messages).toEqual([]);
        expect(onReplyConfirmed).not.toHaveBeenCalled();
    });

    test("a failed send that reached nothing keeps its text on a failed row, with no reason of its own, since the whole chat's state says why", async () => {
        const { sender, timelines } = await setup([{ ok: false, error: { code: "rpc.transport", severity: "failed" } }]);

        expect(await sender.send(channel, "keep me")).toBe(false);

        expect(sender.pending(channel)).toEqual([
            { localId: "local-1", channelId: channel, body: "keep me", status: "failed", errorCode: "rpc.transport", startedAt: expect.any(Number) }
        ]);
        expect(timelines.state(channel).messages).toEqual([]);
    });

    test("a send that rejects instead of answering leaves its row failed with its text, so it can be retried or discarded", async () => {
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        await timelines.loadNewest(channel);
        const sender = createSender({
            motion: createMessageMotion(),
            send: () => Promise.reject(new Error("network")),
            timelines,
            personAliasGuid: me,
            newLocalId: () => "local-1"
        });

        expect(await sender.send(channel, "keep me")).toBe(false);

        expect(sender.pending(channel)).toEqual([
            { localId: "local-1", channelId: channel, body: "keep me", status: "failed", errorCode: "rpc.transport", startedAt: expect.any(Number) }
        ]);
        sender.discard("local-1");
        expect(sender.pending(channel)).toEqual([]);
    });

    test("retry sends the same text again and replaces the row with the confirmed message", async () => {
        const { sender, timelines, sent } = await setup([
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: true, id: 42, createdAt: "2026-09-23T10:00:00Z" }
        ]);
        await sender.send(channel, "again");

        expect(await sender.retryAll(["local-1"])).toBe(true);

        expect(sent).toEqual(["again", "again"]);
        expect(sender.pending(channel)).toEqual([]);
        expect(timelines.state(channel).messages.map(m => m.id)).toEqual([42]);
    });

    test("a retry shows as sending while it is in flight", async () => {
        const second = deferred<SendResult>();
        const { sender } = await setup([{ ok: false, error: { code: "rpc.transport", severity: "failed" } }, second]);
        await sender.send(channel, "again");

        const retrying = sender.retryAll(["local-1"]);

        expect(sender.pending(channel)[0].status).toBe("sending");
        second.resolve({ ok: true, id: 43, createdAt: "2026-09-23T10:00:00Z" });
        await retrying;
    });

    test("the live echo of the person's own message leaves one row, whichever arrives first", async () => {
        const answer = deferred<SendResult>();
        const { sender, timelines } = await setup([answer]);

        const sending = sender.send(channel, "echo");
        timelines.applyEvent(channel, "message.created", {
            id: 44, channel_id: channel, parent_id: null, shown_in_channel: false,
            person_alias_guid: me, message_type: "text", body: "echo", created_at: "2026-09-23T10:00:00Z"
        });
        answer.resolve({ ok: true, id: 44, createdAt: "2026-09-23T10:00:00Z" });
        await sending;
        timelines.applyEvent(channel, "message.created", {
            id: 44, channel_id: channel, parent_id: null, shown_in_channel: false,
            person_alias_guid: me, message_type: "text", body: "echo", created_at: "2026-09-23T10:00:00Z"
        });

        expect(timelines.state(channel).messages.map(m => m.id)).toEqual([44]);
        expect(sender.pending(channel)).toEqual([]);
    });

    test("blank text sends nothing", async () => {
        const { sender, sent } = await setup([]);

        expect(await sender.send(channel, "   ")).toBe(false);

        expect(sent).toEqual([]);
        expect(sender.pending(channel)).toEqual([]);
    });

    test("discard drops a failed row", async () => {
        const { sender } = await setup([{ ok: false, error: { code: "rpc.transport", severity: "failed" } }]);
        await sender.send(channel, "gone");

        sender.discard("local-1");

        expect(sender.pending(channel)).toEqual([]);
    });

    test("pending rows are per channel", async () => {
        const { sender } = await setup([{ ok: false, error: { code: "rpc.transport", severity: "failed" } }]);
        await sender.send(channel, "here");

        expect(sender.pending("c0000002-0000-4000-8000-000000000000")).toEqual([]);
    });
});

describe("a send the platform can recognise again", () => {
    // A confirmation can be lost after the platform committed the message, so a retry carries
    // the same key as the first try, and the platform answers the first message instead of
    // posting a second.
    test("a send carries its row's key, and a retry carries the same key", async () => {
        const keys: Array<string | undefined> = [];
        const answers: SendResult[] = [
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: true, id: 45, createdAt: "2026-10-05T10:00:00Z" }
        ];
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        await timelines.loadNewest(channel);
        const sender = createSender({
            motion: createMessageMotion(),
            send: (_c: string, _body: string, key?: string) => {
                keys.push(key);
                return Promise.resolve(answers.shift() as SendResult);
            },
            timelines,
            personAliasGuid: me,
            newLocalId: () => "3f0c7a52-8a4e-4c5e-9d1a-2b7f6e0c1d22"
        });

        await sender.send(channel, "once");
        await sender.retryAll(["3f0c7a52-8a4e-4c5e-9d1a-2b7f6e0c1d22"]);

        expect(keys).toEqual(["3f0c7a52-8a4e-4c5e-9d1a-2b7f6e0c1d22", "3f0c7a52-8a4e-4c5e-9d1a-2b7f6e0c1d22"]);
    });

    // The first try may have been stored with its answer lost, so a key stands for one text: a
    // later try sending other words would either be refused as a different message under the same
    // key or post them beside the first. Changed words are a new message under a new key.
    test("a later try of a row sends the row's own text under its key, whatever text it is given", async () => {
        const { sender, sent } = await setup([
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: true, id: 48, createdAt: "2026-10-06T10:00:00Z" }
        ]);

        await sender.send(channel, "first words", { localId: "local-9", isLast: true });
        expect(await sender.send(channel, "edited words", { localId: "local-9", isLast: true })).toBe(true);

        expect(sent).toEqual(["first words", "first words"]);
        expect(sender.pending(channel)).toEqual([]);
    });

    test("a notice the server sends with the confirmation stays with the person's message", async () => {
        const { sender, timelines } = await setup([{ ok: true, id: 46, createdAt: "2026-10-05T10:00:00Z", notice: "Your message is waiting for review." } as SendResult]);

        await sender.send(channel, "please look");

        const [confirmed] = timelines.state(channel).messages;
        expect((confirmed as Record<string, unknown>).notice).toBe("Your message is waiting for review.");
    });

    test("a confirmation with no notice leaves none", async () => {
        const { sender, timelines } = await setup([{ ok: true, id: 47, createdAt: "2026-10-05T10:00:00Z", notice: null } as SendResult]);

        await sender.send(channel, "plain");

        expect((timelines.state(channel).messages[0] as Record<string, unknown>).notice ?? null).toBeNull();
    });
});

describe("the person's confirmed message draws what the server built", () => {
    // The send answers the pieces the stored row draws, so the person's own message shows its
    // mention as soon as it is confirmed rather than a raw token until its event arrives. The
    // answer here is chat_send_message's, a person's send never carrying blocks.
    const lee = "a0000007-0000-4000-8000-000000000000";
    const pieces = [
        { type: "text", text: "Hi " },
        { type: "mention", text: "@Lee Leader", person_alias_guid: lee },
        { type: "text", text: " there" }
    ];

    test("the confirmed message carries the answer's pieces and blocks", async () => {
        const { sender, timelines } = await setup([
            { ok: true, id: 49, createdAt: "2026-10-12T10:00:00Z", notice: null, pieces, blocks: null } as SendResult
        ]);

        await sender.send(channel, `Hi <@${lee}> there`);

        const [confirmed] = timelines.state(channel).messages;
        expect(confirmed.body).toBe(`Hi <@${lee}> there`);
        expect(confirmed.pieces).toEqual(pieces);
        expect(confirmed).toHaveProperty("blocks", null);
    });

    test("a confirmation arriving after the message was hidden never brings its body or pieces back", async () => {
        // The live copy and the hide can both arrive before the send's own answer.
        const answer = deferred<SendResult>();
        const { sender, timelines } = await setup([answer]);
        const sending = sender.send(channel, `Hi <@${lee}> there`);

        timelines.applyEvent(channel, "message.created", {
            id: 51, channel_id: channel, person_alias_guid: me, message_type: "text", body: `Hi <@${lee}> there`,
            pieces, blocks: null, parent_id: null, shown_in_channel: false, created_at: "2026-10-12T10:00:00Z"
        });
        timelines.applyEvent(channel, "message.visibility", { id: 51, channel_id: channel, state: "hidden", notice: "Hidden while it is reviewed." });
        answer.resolve({ ok: true, id: 51, createdAt: "2026-10-12T10:00:00Z", notice: "Hidden while it is reviewed.", pieces: null, blocks: null } as SendResult);
        await sending;

        const [held] = timelines.state(channel).messages;
        expect(held.visibility).toBe("hidden");
        expect(held.body).toBeNull();
        expect(held.pieces ?? null).toBeNull();
    });

    test("a plain body's confirmation carries no pieces", async () => {
        const { sender, timelines } = await setup([
            { ok: true, id: 50, createdAt: "2026-10-12T10:00:00Z", notice: null, pieces: null, blocks: null } as SendResult
        ]);

        await sender.send(channel, "plain words");

        const [confirmed] = timelines.state(channel).messages;
        expect(confirmed).toHaveProperty("pieces", null);
        expect(confirmed).toHaveProperty("blocks", null);
    });
});

describe("a send into a room the person has not joined", () => {
    // The refusal as the shell's call path hands it over: the platform's code, classified as a
    // permission, with the sentence the database gives it.
    const joinRequired: SendResult = {
        ok: false,
        error: { code: "authz.join_required", severity: "permission", text: "Join this channel to post." }
    };

    type Sent = { body: string, key: string | undefined };

    async function joinSetup(
        answers: Array<SendResult | Deferred<SendResult>>,
        joins: Array<JoinResult | Deferred<JoinResult> | Error>
    ): Promise<{
        sender: ReturnType<typeof createSender>,
        timelines: ReturnType<typeof createTimelines>,
        sent: Sent[],
        joined: string[],
        waits: Array<Deferred<void>>
    }> {
        const sent: Sent[] = [];
        const joined: string[] = [];
        const waits: Array<Deferred<void>> = [];
        let next = 0;
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        await timelines.loadNewest(channel);

        const sender = createSender({
            motion: createMessageMotion(),
            send: (_c, body, key) => {
                sent.push({ body, key });
                const answer = answers.shift() as SendResult | Deferred<SendResult>;
                return "promise" in answer ? answer.promise : Promise.resolve(answer);
            },
            join: channelId => {
                joined.push(channelId);
                const answer = joins.shift() as JoinResult | Deferred<JoinResult> | Error;
                if (answer instanceof Error) {
                    return Promise.reject(answer);
                }
                return "promise" in answer ? answer.promise : Promise.resolve(answer);
            },
            isKnownGuest: () => true,
            waitBeforeResend: () => {
                const wait = deferred<void>();
                waits.push(wait);
                return wait.promise;
            },
            timelines,
            personAliasGuid: me,
            newLocalId: () => `local-${++next}`
        });

        return { sender, timelines, sent, joined, waits };
    }

    /** Lets every promise already settled run its continuations. */
    async function settle(): Promise<void> {
        for (let i = 0; i < 10; i++) {
            await Promise.resolve();
        }
    }

    test("joins through Rock's door and sends again under the same key", async () => {
        const { sender, timelines, sent, joined } = await joinSetup(
            [joinRequired, { ok: true, id: 51, createdAt: "2026-10-07T10:00:00Z" }],
            [{ code: "ok", message: null, isPending: false }]);

        expect(await sender.send(channel, "hello room")).toBe(true);

        expect(joined).toEqual([channel]);
        expect(sent.map(s => s.body)).toEqual(["hello room", "hello room"]);
        expect(sent[1].key).toBe(sent[0].key);
        expect(sender.pending(channel)).toEqual([]);
        expect(timelines.state(channel).messages[0].id).toBe(51);
    });

    test("a join the door refuses fails the message with the door's code and sends nothing more", async () => {
        const { sender, sent } = await joinSetup(
            [joinRequired],
            [{ code: "door.not_allowed", message: "You can't join this channel.", isPending: false }]);

        expect(await sender.send(channel, "hello room")).toBe(false);

        expect(sent).toHaveLength(1);
        expect(sender.pending(channel)).toEqual([
            {
                localId: "local-1",
                channelId: channel,
                body: "hello room",
                status: "failed",
                errorCode: "door.not_allowed",
                isGuest: true,
                startedAt: expect.any(Number),
                refusal: { code: "door.not_allowed", severity: "permission", text: "You can't join this channel." },
                reason: { alone: "You can't join this channel.", besideRetry: "You can't join this channel.", canRetry: false }
            }
        ]);
    });

    test("a join that does not reach Rock fails the message so it can be tried again", async () => {
        const { sender, sent } = await joinSetup([joinRequired], [new Error("network")]);

        expect(await sender.send(channel, "hello room")).toBe(false);

        expect(sent).toHaveLength(1);
        expect(sender.pending(channel)[0]).toMatchObject({ status: "failed", errorCode: "door.unreachable" });
    });

    test("a join Rock never answered fails the message as unreached, which may be the connection, and keeps its retry", async () => {
        const { sender } = await joinSetup([joinRequired], [{ code: "door.unreachable", message: null, isPending: false }]);

        expect(await sender.send(channel, "hello room")).toBe(false);

        expect(sender.pending(channel)[0]).toMatchObject({ status: "failed", errorCode: "door.unreachable" });
        expect(sender.pending(channel)[0].refusal).toBeUndefined();
        expect(sendFailure(sender.pending(channel))).toMatchObject({ count: 1, canRetry: true });
    });

    test("a join still reaching the platform waits and sends again until the membership is there", async () => {
        const { sender, sent, joined, waits } = await joinSetup(
            [joinRequired, joinRequired, { ok: true, id: 52, createdAt: "2026-10-07T10:00:01Z" }],
            [{ code: "ok", message: null, isPending: true }]);

        const sending = sender.send(channel, "hello room");
        await settle();

        // The resend found the membership not there yet, so the sender waits before the next.
        expect(sent).toHaveLength(2);
        expect(waits).toHaveLength(1);
        expect(sender.pending(channel)[0].status).toBe("sending");

        waits[0].resolve();
        expect(await sending).toBe(true);

        expect(joined).toEqual([channel]);
        expect(sent).toHaveLength(3);
        expect(new Set(sent.map(s => s.key)).size).toBe(1);
    });

    test("a membership that never arrives fails the message as needing a join after five sends", async () => {
        const { sender, sent, waits } = await joinSetup(
            [joinRequired, joinRequired, joinRequired, joinRequired, joinRequired, joinRequired],
            [{ code: "ok", message: null, isPending: true }]);

        const sending = sender.send(channel, "hello room");
        for (let i = 0; i < 4; i++) {
            await settle();
            waits[i].resolve();
        }

        expect(await sending).toBe(false);
        expect(sent).toHaveLength(6);
        expect(sender.pending(channel)[0]).toMatchObject({ status: "failed", errorCode: "authz.join_required" });
    });

    test("stopped while it waits to send again, sends nothing more and leaves the row as it was", async () => {
        const { sender, sent, waits } = await joinSetup(
            [joinRequired, joinRequired, { ok: true, id: 53, createdAt: "2026-10-07T10:00:02Z" }],
            [{ code: "ok", message: null, isPending: true }]);

        const sending = sender.send(channel, "hello room");
        await settle();
        expect(waits).toHaveLength(1);

        sender.stop();
        waits[0].resolve();

        expect(await sending).toBe(false);
        expect(sent).toHaveLength(2);
        expect(sender.pending(channel)[0]).toMatchObject({ status: "sending" });
    });

    test("without a join door the refusal fails the message as before", async () => {
        const { sender } = await setup([joinRequired]);

        expect(await sender.send(channel, "hello room")).toBe(false);

        expect(sender.pending(channel)[0]).toMatchObject({ status: "failed", errorCode: "authz.join_required" });
        expect(sender.pending(channel)[0].refusal).toBeUndefined();
    });
});

// A refusal that the same text under the same key can only meet again ends the message: its row
// keeps the sentence and Delete, and is never sent again. A refusal that can pass later, a join
// still reaching the platform, a failure to reach anything, keeps the row's Try again.
describe("a send refused for good", () => {
    // The one rule of what another try can pass decides it, so the strip never offers Try again
    // beside a sentence that says it cannot help.
    const refusals: Array<[string, ChatErrorSeverity, string]> = [
        ["authz.not_member", "permission", "You're not a member of this channel."],
        ["authz.no_mention_all_right", "permission", "You can't mention everyone in this channel."],
        ["authz.wrong_scope", "permission", "This sign-in can't be used for chat."],
        ["authz.not_eligible", "permission", "You can't use chat."],
        ["rpc.idempotency_mismatch", "failed", "This message could not be sent. Try sending it again."],
        ["rpc.bad_body", "failed", "A message needs some text, up to 5,000 characters."],
        ["auth.expired", "session", "Your chat session expired. Reconnecting."],
        ["door.not_allowed", "permission", "You can't join this channel."]
    ];

    test.each(refusals)("%s keeps its sentence on the row and is never sent again", async (code, severity, text) => {
        const error = { code, severity, text };
        const { sender, sent } = await setup([{ ok: false, error }]);

        expect(await sender.send(channel, "hello <@all>")).toBe(false);

        expect(sender.pending(channel)[0]).toMatchObject({ status: "failed", errorCode: code, refusal: error });
        // the row says why; the strip over the box counts only sends that can still go
        expect(sender.pending(channel)[0].reason).toMatchObject({ canRetry: false });
        expect(sendFailure(sender.pending(channel))).toEqual({ count: 0, reason: null, canRetry: false, localIds: ["local-1"] });
        expect(await sender.retryAll(["local-1"])).toBe(false);
        expect(sent).toHaveLength(1);
        expect(sender.pending(channel)[0].status).toBe("failed");

        sender.discard("local-1");
        expect(sender.pending(channel)).toEqual([]);
    });

    // Chat turned off as Send is pressed ends the page, and with it the row that held the words. Any
    // other refusal is of the words, which the next page shows with why and never offers to send.
    test.each([
        ["rpc.chat_off", "failed", 1],
        ["rpc.chat_ended", "failed", 1],
        ["auth.expired", "session", 1],
        ["rpc.bad_body", "failed", 0],
        ["authz.not_member", "permission", 0]
    ] as const)("%s (%s) leaves the words to a new page to send %i times", async (code, severity, times) => {
        const items = new Map<string, string>();
        const storage: DraftStorage = {
            get length() {
                return items.size;
            },
            key: index => Array.from(items.keys())[index] ?? null,
            getItem: key => items.get(key) ?? null,
            setItem: (key, value) => void items.set(key, value),
            removeItem: key => void items.delete(key)
        };
        const page = (): Drafts => createDrafts({ storage, tenantId: "tenant", personAliasGuid: me, signInMark: () => ({ owner: me, kept: true }) });
        const { sender } = await setup([{ ok: false, error: { code, severity, text: "No." } }], { drafts: page(), newLocalId });

        expect(await sender.send(channel, "see you at six")).toBe(false);
        sender.stop();

        const drafts = page();
        const { sender: next } = await setup([], { drafts, newLocalId });
        const rows = next.pending(channel);
        const offered = [drafts.of(quoteKey(channel)).text, ...rows.filter(row => !row.refusal).map(row => row.body)];
        expect(offered.filter(text => text === "see you at six")).toHaveLength(times);
        expect(rows).toMatchObject([{ body: "see you at six", status: "failed" }]);
        if (!times) {
            expect(rows[0]).toMatchObject({ refusal: { code }, errorCode: code, reason: { alone: "No.", canRetry: false } });
            expect(await next.retryAll([rows[0].localId])).toBe(false);
            next.discard(rows[0].localId);
            expect(page().unsent()).toEqual([]);
        }
        next.stop();
    });

    test.each([
        ["rpc.transport", "failed"],
        ["door.unreachable", "failed"],
        // a 401 the fresh token did not cure while the session still holds one answers rpc.unavailable
        ["rpc.unavailable", "failed"],
        // a call past its time limit, and a server error without one of our codes, may be the connection
        ["rpc.timeout", "failed"],
        ["rpc.server_error", "failed"],
        ["rpc.rate_limited", "failed"],
        ["rpc.unknown", "unknown"],
        ["rpc.read_only", "failed"],
        ["rpc.maintenance", "failed"],
        ["authz.join_required", "permission"],
        ["door.unavailable", "permission"],
        // a code the contract's lists do not name, added after this release, can be tried again
        ["authz.some_later_code", "permission"]
    ] as const)("%s keeps the row's retry", async (code, severity) => {
        const { sender, sent } = await setup([
            { ok: false, error: { code, severity, text: "Not now." } },
            { ok: true, id: 61, createdAt: "2026-10-26T10:00:00Z" }
        ]);

        await sender.send(channel, "again");

        expect(sender.pending(channel)[0].refusal).toBeUndefined();
        expect(await sender.retryAll(["local-1"])).toBe(true);
        expect(sent).toEqual(["again", "again"]);
    });

    test("a first message refused as not a member keeps its retry, since the conversation may still be reaching the platform", async () => {
        const { sender } = await setup([
            { ok: false, error: { code: "authz.not_member", severity: "permission", text: "You're not a member of this channel." } },
            { ok: true, id: 62, createdAt: "2026-10-26T10:00:00Z" }
        ]);

        expect(await sender.send(channel, "hi", { localId: "local-9", isLast: true })).toBe(false);

        expect(sender.pending(channel)[0].refusal).toBeUndefined();
        expect(await sender.retryAll(["local-9"])).toBe(true);
    });

    test("a first message refused for good still ends", async () => {
        const error = { code: "authz.no_mention_all_right", severity: "permission" as const, text: "You can't mention everyone in this channel." };
        const { sender } = await setup([{ ok: false, error }]);

        await sender.send(channel, "<@all>", { localId: "local-9", isLast: true });

        expect(sender.pending(channel)[0].refusal).toEqual(error);
    });

    // The row stays where it failed, after the messages held in its place then, so a send after
    // it and every later message draw below it. It is stamped by what the page held, never the
    // browser's clock, whose drift from the server's would put a later message above it.
    test("is stamped with the newest message held where it is drawn, the reply's thread for a reply", async () => {
        const heldAt = "2026-12-03T10:00:00.000Z";
        const newestHeldAt = jest.fn(() => Date.parse(heldAt));
        const { sender } = await setup([
            { ok: false, error: { code: "rpc.word_not_allowed", severity: "failed", text: "Not allowed." } }
        ], { newestHeldAt });

        await sender.send(channel, "a listed word", undefined, { parentId: 7, isShownInChannel: true });

        expect(newestHeldAt).toHaveBeenCalledWith(channel, 7);
        expect(sender.pending(channel)[0].anchorAt).toBe(Date.parse(heldAt));
    });

    test("in a place that holds nothing yet is stamped before every message", async () => {
        const { sender } = await setup([
            { ok: false, error: { code: "authz.no_mention_all_right", severity: "permission", text: "No." } }
        ], { newestHeldAt: () => null });

        await sender.send(channel, "<@all>");

        expect(sender.pending(channel)[0].anchorAt).toBe(0);
    });

    test("a failure that can be tried again is not stamped, so its row stays at the tail", async () => {
        const newestHeldAt = jest.fn(() => 1);
        const { sender } = await setup([{ ok: false, error: { code: "rpc.transport", severity: "failed", text: "Not now." } }], { newestHeldAt });

        await sender.send(channel, "again");

        expect(sender.pending(channel)[0].anchorAt).toBeUndefined();
        expect(newestHeldAt).not.toHaveBeenCalled();
    });
});

// A send's key is published on its live copy, so a guessable key would let another member of the
// room take the next one first. Keys come only from the browser's cryptographic generator, and a
// browser without one sends nothing rather than a predictable key.
describe("a send's key", () => {
    const original = Object.getOwnPropertyDescriptor(globalThis, "crypto");

    /** Puts a stand-in for the browser's crypto object in place for one test. */
    function useCrypto(value: unknown): void {
        Object.defineProperty(globalThis, "crypto", { value, configurable: true, writable: true });
    }

    afterEach(() => {
        if (original) {
            Object.defineProperty(globalThis, "crypto", original);
        }
        else {
            delete (globalThis as { crypto?: unknown }).crypto;
        }
        jest.restoreAllMocks();
    });

    const uuidV4 = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/;

    test("is the browser's randomUUID when it has one", () => {
        useCrypto({ randomUUID: () => "11111111-2222-4333-8444-555555555555" });

        expect(newLocalId()).toBe("11111111-2222-4333-8444-555555555555");
    });

    // A key is matched against every copy of its message as text, so it is made in one case.
    test("is lower case even when the browser's randomUUID answers in upper case", () => {
        useCrypto({ randomUUID: () => "ABCDEF01-2222-4333-8444-55555555CDEF" });

        expect(newLocalId()).toBe("abcdef01-2222-4333-8444-55555555cdef");
    });

    test("without randomUUID, is a version 4 UUID built from getRandomValues, never from Math.random", () => {
        const random = jest.spyOn(Math, "random");
        useCrypto({
            getRandomValues: (bytes: Uint8Array) => {
                bytes.forEach((_b, i) => bytes[i] = (i * 37 + 11) & 0xff);
                return bytes;
            }
        });

        const key = newLocalId();

        expect(key).toMatch(uuidV4);
        expect(random).not.toHaveBeenCalled();
    });

    test("with neither, there is no key", () => {
        useCrypto(undefined);

        expect(newLocalId()).toBeNull();
    });

    test("a sender with no key to give a message sends nothing and draws no row", async () => {
        const sent: string[] = [];
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        const sender = createSender({
            motion: createMessageMotion(),
            send: async (_c, body) => {
                sent.push(body);
                return { ok: true, id: 1, createdAt: "2026-10-14T10:00:00Z" };
            },
            timelines,
            personAliasGuid: me,
            newLocalId: () => null
        });

        expect(await sender.send(channel, "hello")).toBe(false);

        expect(sent).toEqual([]);
        expect(sender.pending(channel)).toEqual([]);
    });
});

describe("the composer and the service state", () => {
    test("read only and maintenance close the composer; normal and degraded leave it open", () => {
        expect(isComposerOpen("read_only")).toBe(false);
        expect(isComposerOpen("maintenance")).toBe(false);
        expect(isComposerOpen("normal")).toBe(true);
        expect(isComposerOpen("degraded")).toBe(true);
    });
});

// A room the person cannot post in locks its composer with the server's sentence. Read only says
// the row's sentence, which is the church's banner or the read-only one; maintenance, and a room
// to join, say nothing here, as the composer and the join bar have their own.
describe("the composer's locked reason", () => {
    const row = (code: string | null, reason: string | null, canPost = false): SidebarRow => ({ can_post: canPost, can_post_code: code, can_post_reason: reason } as SidebarRow);

    test("is one neutral line where nobody in a direct message can be written to, whatever the cause", () => {
        const unavailable = row("authz.dm_unavailable", "This person isn't available in chat.");
        const peer = { person_alias_guid: "a", nick_name: "Anna", last_name: "Kim", avatar_url: null };
        for (const isInactive of [true, false]) {
            const room: SidebarRow = { ...unavailable, dm_people: [{ ...peer, is_inactive: isInactive }] };
            expect(lockedReason(room)).toBe("You can't send messages here.");
        }
    });

    test("still tells a person that they blocked the other themselves", () => {
        const own = "You blocked this person. Unblock them in settings to message them.";
        expect(lockedReason(row("authz.dm_blocked", own))).toBe(own);
    });

    test("is the row's sentence where the person cannot post, else a plain one", () => {
        expect(lockedReason(row("rpc.not_allowed", "Only leaders can post here."))).toBe("Only leaders can post here.");
        expect(lockedReason(row("rpc.not_allowed", "  "))).toBe("You can't post in this conversation.");
        expect(lockedReason(row(null, null, true))).toBeNull();
        expect(lockedReason(null)).toBeNull();
    });

    test("in read only is the church's banner, else the read-only sentence", () => {
        expect(lockedReason(row("rpc.read_only", "Cedar Hill's chat is read only until 9."))).toBe("Cedar Hill's chat is read only until 9.");
        expect(lockedReason(row("rpc.read_only", null))).toBe("Chat is read-only while we do some maintenance. You can read messages but not send them.");
    });

    test("says nothing in maintenance or where the person can join", () => {
        expect(lockedReason(row("rpc.maintenance", "Down for maintenance."))).toBeNull();
        expect(lockedReason(row("authz.join_required", "Join this channel to post."))).toBeNull();
    });
});

describe("the composer's text after a send", () => {
    test("is kept when the shell keeps it, and emptied otherwise", () => {
        expect(textAfterSend("hello", true)).toBe("hello");
        expect(textAfterSend("hello", false)).toBe("");
    });
});

describe("a reply in a thread", () => {
    // A reply names its root and whether it is also sent to the conversation. The sender passes
    // both to the platform on every try, beside the row's key, as the fourth argument of its send:
    // send(channelId, body, key, { parentId, isShownInChannel }), which the shell turns into
    // chat_send_message's p_parent_id and p_shown_in_channel. The person asks for a reply with the
    // same fourth argument: sender.send(channelId, body, attempt?, { parentId, isShownInChannel }).
    type Reply = { parentId: number, isShownInChannel: boolean };
    type Sent = { body: string, key: string | undefined, reply: Reply | undefined };

    async function replySetup(answers: SendResult[]): Promise<{
        sender: ReturnType<typeof createSender>,
        timelines: ReturnType<typeof createTimelines>,
        sent: Sent[]
    }> {
        const sent: Sent[] = [];
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        await timelines.loadNewest(channel);
        const sender = createSender({
            motion: createMessageMotion(),
            send: ((_c: string, body: string, key?: string, reply?: Reply) => {
                sent.push({ body, key, reply });
                return Promise.resolve(answers.shift() as SendResult);
            }) as Parameters<typeof createSender>[0]["send"],
            timelines,
            personAliasGuid: me,
            newLocalId: () => "5b1e2c3d-4f50-4a6b-8c7d-9e0f1a2b3c4d"
        });
        return { sender, timelines, sent };
    }

    /** Sends a reply through the sender's fourth argument. */
    function sendReply(sender: ReturnType<typeof createSender>, body: string, reply: Reply): Promise<boolean> {
        return (sender.send as (channelId: string, body: string, attempt?: unknown, reply?: Reply) => Promise<boolean>)(channel, body, undefined, reply);
    }

    test("sends its root and whether it is also sent to the conversation", async () => {
        const { sender, sent } = await replySetup([
            { ok: true, id: 60, createdAt: "2026-10-13T10:00:00Z" },
            { ok: true, id: 61, createdAt: "2026-10-13T10:01:00Z" }
        ]);

        await sendReply(sender, "count me in", { parentId: 40, isShownInChannel: false });
        await sendReply(sender, "and me", { parentId: 40, isShownInChannel: true });

        expect(sent.map(s => s.reply)).toEqual([
            { parentId: 40, isShownInChannel: false },
            { parentId: 40, isShownInChannel: true }
        ]);
    });

    test("a retry keeps the root, the choice and the key", async () => {
        const { sender, sent } = await replySetup([
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: true, id: 62, createdAt: "2026-10-13T10:02:00Z" }
        ]);
        await sendReply(sender, "count me in", { parentId: 40, isShownInChannel: true });

        expect(await sender.retryAll(["5b1e2c3d-4f50-4a6b-8c7d-9e0f1a2b3c4d"])).toBe(true);

        expect(sent).toEqual([
            { body: "count me in", key: "5b1e2c3d-4f50-4a6b-8c7d-9e0f1a2b3c4d", reply: { parentId: 40, isShownInChannel: true } },
            { body: "count me in", key: "5b1e2c3d-4f50-4a6b-8c7d-9e0f1a2b3c4d", reply: { parentId: 40, isShownInChannel: true } }
        ]);
    });

    test("a failed reply's row names its root, so the thread draws it and the conversation does not", async () => {
        const { sender } = await replySetup([{ ok: false, error: { code: "rpc.transport", severity: "failed" } }]);

        await sendReply(sender, "count me in", { parentId: 40, isShownInChannel: false });

        expect(sender.pending(channel)[0]).toEqual(expect.objectContaining({ status: "failed", parentId: 40, isShownInChannel: false }));
    });

    test("a confirmed reply shown only in its thread stays out of the conversation's timeline", async () => {
        const { sender, timelines } = await replySetup([{ ok: true, id: 63, createdAt: "2026-10-13T10:03:00Z" }]);

        await sendReply(sender, "just here", { parentId: 40, isShownInChannel: false });

        expect(timelines.state(channel).messages).toEqual([]);
        expect(sender.pending(channel)).toEqual([]);
    });

    test("a confirmed reply also sent to the conversation enters it as a reply, so its label draws", async () => {
        const { sender, timelines } = await replySetup([{ ok: true, id: 64, createdAt: "2026-10-13T10:04:00Z" }]);

        await sendReply(sender, "everyone", { parentId: 40, isShownInChannel: true });

        const [confirmed] = timelines.state(channel).messages;
        expect(confirmed.id).toBe(64);
        expect(confirmed.parent_id).toBe(40);
        expect(confirmed.shown_in_channel).toBe(true);
    });

    test("an ordinary message sends no reply", async () => {
        const { sender, sent } = await replySetup([{ ok: true, id: 65, createdAt: "2026-10-13T10:05:00Z" }]);

        await sender.send(channel, "plain");

        expect(sent[0].reply ?? null).toBeNull();
    });
});

// The person's own message is one message from the moment it is sent: its send's key is its
// identity. The message the answer builds carries the key, as every live copy and page of it does,
// and the sender keeps every key it sent under for the session, so a feed can tell its own sends
// from the person's sends in another tab.
describe("a send's identity", () => {
    test("the message the answer builds carries the send's key", async () => {
        const { sender, timelines } = await setup([{ ok: true, id: 41, createdAt: "2026-10-14T10:00:00Z" }]);

        await sender.send(channel, "hello");

        expect(timelines.state(channel).messages[0].client_key).toBe("local-1");
    });

    // Which row rises as sent is the record's: every new send is recorded once, a failed and a
    // discarded one included, and a try of a row already up records nothing more.
    test("every new send is recorded as sent once, failed and discarded ones included, and a retry records nothing", async () => {
        const motion = createMessageMotion();
        const { sender } = await setup([
            { ok: true, id: 41, createdAt: "2026-10-14T10:00:00Z" },
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: false, error: { code: "rpc.transport", severity: "failed" } }
        ], { motion });

        await sender.send(channel, "one");
        await sender.send(channel, "two");
        const recorded = motion.now();
        await sender.retryAll(["local-2"]);
        sender.discard("local-2");

        expect(motion.of("k:local-1")?.arrival?.how).toBe("sent");
        expect(motion.of("k:local-2")?.arrival?.how).toBe("sent");
        expect(motion.now()).toBe(recorded);
    });
});

describe("a quoted send", () => {
    // A send that quotes a message names it as the sender's fifth argument:
    // sender.send(channelId, body, attempt?, reply?, quotedMessageId?). The sender passes it to the
    // platform on every try, beside the row's key, as the fifth argument of its send:
    // send(channelId, body, key, reply, quotedMessageId), which the shell turns into
    // chat_send_message's p_quoted_message_id. The platform compares the quote with the key's
    // first try, so a retry must carry the same quote under the same key.
    type Sent = { body: string, key: string | undefined, quotedMessageId: number | undefined };

    async function quoteSetup(answers: SendResult[]): Promise<{
        sender: ReturnType<typeof createSender>,
        timelines: ReturnType<typeof createTimelines>,
        sent: Sent[]
    }> {
        const sent: Sent[] = [];
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        await timelines.loadNewest(channel);
        const sender = createSender({
            motion: createMessageMotion(),
            mask: platformMask,
            send: ((_c: string, body: string, key?: string, _reply?: unknown, quotedMessageId?: number) => {
                sent.push({ body, key, quotedMessageId });
                return Promise.resolve(answers.shift() as SendResult);
            }) as Parameters<typeof createSender>[0]["send"],
            timelines,
            personAliasGuid: me,
            newLocalId: () => "6c2f3d4e-5a61-4b7c-9d8e-0f1a2b3c4d5e"
        });
        return { sender, timelines, sent };
    }

    /** Sends a quote through the sender's fifth argument. */
    function sendQuoting(sender: ReturnType<typeof createSender>, body: string, quotedMessageId: number): Promise<boolean> {
        return (sender.send as (channelId: string, body: string, attempt?: unknown, reply?: unknown, quotedMessageId?: number) => Promise<boolean>)(channel, body, undefined, undefined, quotedMessageId);
    }

    test("carries the quoted message's id to the platform", async () => {
        const { sender, sent } = await quoteSetup([{ ok: true, id: 70, createdAt: "2026-10-15T10:00:00Z" }]);

        await sendQuoting(sender, "count me in", 40);

        expect(sent).toEqual([{ body: "count me in", key: "6c2f3d4e-5a61-4b7c-9d8e-0f1a2b3c4d5e", quotedMessageId: 40 }]);
    });

    test("a retry carries the same quote under the same key", async () => {
        const { sender, sent } = await quoteSetup([
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: true, id: 71, createdAt: "2026-10-15T10:01:00Z" }
        ]);
        await sendQuoting(sender, "count me in", 40);

        expect(await sender.retryAll(["6c2f3d4e-5a61-4b7c-9d8e-0f1a2b3c4d5e"])).toBe(true);

        expect(sent).toEqual([
            { body: "count me in", key: "6c2f3d4e-5a61-4b7c-9d8e-0f1a2b3c4d5e", quotedMessageId: 40 },
            { body: "count me in", key: "6c2f3d4e-5a61-4b7c-9d8e-0f1a2b3c4d5e", quotedMessageId: 40 }
        ]);
    });

    test("the confirmed message names what it quotes, so its quote draws before the live copy arrives", async () => {
        const { sender, timelines } = await quoteSetup([{ ok: true, id: 72, createdAt: "2026-10-15T10:02:00Z" }]);

        await sendQuoting(sender, "count me in", 40);

        expect(timelines.state(channel).messages[0].quoted_message_id).toBe(40);
    });
});

describe("a send that carries a message across rooms", () => {
    // A forward, or a reply in a direct message to a channel message, names how its quote crossed
    // as the sender's seventh argument, with the original as the card draws it:
    // sender.send(channelId, body, attempt?, reply?, quotedMessageId?, attachments?, crossing?).
    // The sender passes the kind to the platform on every try, as its send's seventh argument,
    // which the shell turns into chat_send_message's p_quote_kind.
    type Sent = { body: string, key: string | undefined, quotedMessageId: number | undefined, quoteKind: unknown };
    const key = "6c2f3d4e-5a61-4b7c-9d8e-0f1a2b3c4d5e";
    const original = {
        id: 40,
        person_alias_guid: "a0000002-0000-4000-8000-000000000000",
        sender_nick_name: "Linda",
        sender_last_name: "Hayes",
        body: "Pray for the Hendersons",
        created_at: "2026-12-07T09:00:00Z",
        kind: "forward" as const,
        room_name: "Prayer Requests"
    };

    async function crossingSetup(answers: SendResult[]): Promise<{
        sender: ReturnType<typeof createSender>,
        timelines: ReturnType<typeof createTimelines>,
        sent: Sent[]
    }> {
        const sent: Sent[] = [];
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        await timelines.loadNewest(channel);
        const sender = createSender({
            motion: createMessageMotion(),
            mask: platformMask,
            send: ((_c: string, body: string, sentKey?: string, _reply?: unknown, quotedMessageId?: number, _files?: unknown, quoteKind?: unknown) => {
                sent.push({ body, key: sentKey, quotedMessageId, quoteKind });
                return Promise.resolve(answers.shift() as SendResult);
            }) as Parameters<typeof createSender>[0]["send"],
            timelines,
            personAliasGuid: me,
            newLocalId: () => key
        });
        return { sender, timelines, sent };
    }

    test("names its kind to the platform, and a retry names it again under the same key", async () => {
        const { sender, sent } = await crossingSetup([
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: true, id: 71, createdAt: "2026-12-08T10:01:00Z" }
        ]);
        await sender.send(channel, "For your list", undefined, undefined, 40, undefined, { kind: "forward", quoted: original });

        expect(await sender.retryAll([key])).toBe(true);

        expect(sent).toEqual([
            { body: "For your list", key, quotedMessageId: 40, quoteKind: "forward" },
            { body: "For your list", key, quotedMessageId: 40, quoteKind: "forward" }
        ]);
    });

    test("a forward with no note of its own is still a message, where blank text alone is nothing", async () => {
        const { sender, sent } = await crossingSetup([{ ok: true, id: 72, createdAt: "2026-12-08T10:02:00Z" }]);

        expect(await sender.send(channel, "  ", undefined, undefined, 40)).toBe(false);
        expect(await sender.send(channel, "", undefined, undefined, 40, undefined, { kind: "forward", quoted: original })).toBe(true);

        expect(sent).toEqual([{ body: "", key, quotedMessageId: 40, quoteKind: "forward" }]);
    });

    test("its row and its confirmed message draw the original as carried, before the live copy arrives", async () => {
        const answer = deferred<SendResult>();
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        await timelines.loadNewest(channel);
        const sender = createSender({ mask: platformMask, motion: createMessageMotion(), send: () => answer.promise, timelines, personAliasGuid: me, newLocalId: () => key });

        const sending = sender.send(channel, "", undefined, undefined, 40, undefined, { kind: "forward", quoted: original });

        expect(sender.pending(channel)[0]).toEqual(expect.objectContaining({ quotedMessageId: 40, quoteKind: "forward", quoted: original }));

        answer.resolve({ ok: true, id: 73, createdAt: "2026-12-08T10:03:00Z" });
        await sending;

        expect(timelines.state(channel).messages[0]).toEqual(expect.objectContaining({ quoted_message_id: 40, quoted: original, body: null }));
    });
});


// Three copies of a person's message reach the page in any order: the send's answer, the live copy
// and any page that holds it (history, catch-up, a resync). Whichever comes first settles the send:
// its row goes and the awaited send resolves, even if the answer never comes. Every order is driven
// by hand: each answer is a deferred the test resolves, each live copy is applied as the shell
// applies a live event, and the timelines report what lands to the sender, as the shell wires it.
describe("a send settles on the first copy of its message", () => {
    const anna = "a0000002-0000-4000-8000-000000000000";
    const transport: SendResult = { ok: false, error: { code: "rpc.transport", severity: "failed" } };

    type Harness = {
        sender: ReturnType<typeof createSender>,
        timelines: ReturnType<typeof createTimelines>,
        sent: Array<{ body: string, key: string | undefined }>,
        pages: Array<{ messages: TimelineMessage[] }>
    };

    async function harness(answers: Array<SendResult | Deferred<SendResult>>, quote?: TimelineMessage): Promise<Harness> {
        const sent: Array<{ body: string, key: string | undefined }> = [];
        const pages: Array<{ messages: TimelineMessage[] }> = [{ messages: [] }];
        let next = 0;
        let sender: ReturnType<typeof createSender> | null = null;
        const timelines = createTimelines({
            motion: createMessageMotion(),
            mask: platformMask,
            limits: () => ({ history_page_size: 50 }),
            fetchPage: async () => ({ messages: pages.shift()?.messages ?? [], read_cursor: null, unread_count: 0, has_more: false }),
            onLanded: message => sender?.landed(message)
        });
        await timelines.loadNewest(channel);
        sender = createSender({
            motion: createMessageMotion(),
            mask: platformMask,
            send: (_c, body, key) => {
                sent.push({ body, key });
                const answer = answers.shift() as SendResult | Deferred<SendResult>;
                return "promise" in answer ? answer.promise : Promise.resolve(answer);
            },
            timelines,
            quoteTaken: () => quote,
            personAliasGuid: me,
            newLocalId: () => `local-${++next}`
        });
        return { sender, timelines, sent, pages };
    }

    /** A live message.created as the channel topic carries it, under a send's key. */
    function live(id: number, key: string | null, extra: Record<string, unknown> = {}): Record<string, unknown> {
        return {
            id, channel_id: channel, parent_id: null, shown_in_channel: false, person_alias_guid: me,
            message_type: "text", body: `live ${id}`, pieces: null, blocks: null, created_at: "2026-10-14T10:00:00Z",
            client_key: key, ...extra
        };
    }

    /** Lets every promise already settled run its continuations. */
    async function settle(): Promise<void> {
        for (let i = 0; i < 10; i++) {
            await Promise.resolve();
        }
    }

    /** Whether a promise has settled yet, without waiting for it. */
    async function isSettled(promise: Promise<unknown>): Promise<boolean> {
        let isDone = false;
        void promise.then(() => isDone = true);
        await settle();
        return isDone;
    }

    const ids = (h: Harness): number[] => h.timelines.state(channel).messages.map(m => m.id);

    test("the live copy first: the row goes and the send resolves at once, and the answer after it merges into the one message", async () => {
        const answer = deferred<SendResult>();
        const h = await harness([answer]);
        const sending = h.sender.send(channel, "On my way");

        h.timelines.applyEvent(channel, "message.created", live(41, "local-1", { body: "On my way" }));

        expect(h.sender.pending(channel)).toEqual([]);
        expect(await sending).toBe(true);
        expect(ids(h)).toEqual([41]);

        answer.resolve({ ok: true, id: 41, createdAt: "2026-10-14T10:00:00Z", notice: "Waiting for review." } as SendResult);
        await settle();
        expect(ids(h)).toEqual([41]);
        expect(h.timelines.state(channel).messages[0].notice).toBe("Waiting for review.");
    });

    test("the answer first: the row goes at the answer, and the live copy after it merges by id", async () => {
        const h = await harness([{ ok: true, id: 42, createdAt: "2026-10-14T10:00:00Z" }]);

        expect(await h.sender.send(channel, "hello")).toBe(true);
        h.timelines.applyEvent(channel, "message.created", live(42, "local-1"));

        expect(ids(h)).toEqual([42]);
        expect(h.sender.pending(channel)).toEqual([]);
    });

    test("an answer that never comes: the live copy alone settles the send", async () => {
        const h = await harness([deferred<SendResult>()]);
        const sending = h.sender.send(channel, "hello");

        h.timelines.applyEvent(channel, "message.created", live(43, "local-1"));

        expect(await isSettled(sending)).toBe(true);
        expect(await sending).toBe(true);
        expect(h.sender.pending(channel)).toEqual([]);
    });

    test("a page copy first, as a resync or a catch-up brings it: it settles the send", async () => {
        const h = await harness([deferred<SendResult>()]);
        const sending = h.sender.send(channel, "hello");
        h.pages.push({ messages: [{ id: 44, person_alias_guid: me, message_type: "text", body: "hello", created_at: "2026-10-14T10:00:00Z", client_key: "local-1" }] });

        await h.timelines.loadNewest(channel);

        expect(await sending).toBe(true);
        expect(h.sender.pending(channel)).toEqual([]);
        expect(ids(h)).toEqual([44]);
    });

    test("a late answer adds only its notice after history brings a deleted quote", async () => {
        const answer = deferred<SendResult>();
        const original = { id: 40, message_type: "text" as const, person_alias_guid: me, body: "Meet by the willow", created_at: "2026-10-14T09:00:00Z" };
        const h = await harness([answer], original);
        const sending = h.sender.send(channel, "I'll be there", undefined, undefined, 40);
        const deleted = { ...original, body: null, deleted_at: "2026-10-14T10:01:00Z" };
        h.pages.push({ messages: [{
            id: 44, person_alias_guid: me, message_type: "text", body: "I'll be there", created_at: "2026-10-14T10:00:00Z",
            client_key: "local-1", quoted_message_id: 40, quoted: deleted
        }] });
        await h.timelines.loadNewest(channel);
        expect(await sending).toBe(true);

        answer.resolve({ ok: true, id: 44, createdAt: "2026-10-14T10:00:00Z", notice: "Waiting for review." });
        await settle();
        expect(h.timelines.state(channel).messages).toMatchObject([{ quoted: deleted, notice: "Waiting for review." }]);
    });

    test("an answer that fails after the platform stored the message: the row fails, and a later copy settles it", async () => {
        const h = await harness([transport]);

        expect(await h.sender.send(channel, "hello")).toBe(false);
        expect(h.sender.pending(channel)[0].status).toBe("failed");

        h.timelines.applyEvent(channel, "message.created", live(45, "local-1"));

        expect(h.sender.pending(channel)).toEqual([]);
        expect(ids(h)).toEqual([45]);
    });

    test("an answer that fails after the live copy landed leaves the send settled, with no failed row", async () => {
        const answer = deferred<SendResult>();
        const h = await harness([answer]);
        const sending = h.sender.send(channel, "hello");
        h.timelines.applyEvent(channel, "message.created", live(46, "local-1"));

        answer.resolve(transport);
        await settle();

        expect(await sending).toBe(true);
        expect(h.sender.pending(channel)).toEqual([]);
    });

    test("an answer refusing the key as another message's, for a key the session saw land, counts as settled", async () => {
        const answer = deferred<SendResult>();
        const h = await harness([answer]);
        const sending = h.sender.send(channel, "hello");
        h.timelines.applyEvent(channel, "message.created", live(47, "local-1"));

        answer.resolve({ ok: false, error: { code: "rpc.idempotency_mismatch", severity: "failed" } });
        await settle();

        expect(await sending).toBe(true);
        expect(h.sender.pending(channel)).toEqual([]);
    });

    test("a try under a key whose message already landed sends nothing and resolves sent", async () => {
        const h = await harness([transport]);
        await h.sender.send(channel, "hello", { localId: "first-key", isLast: true });
        h.timelines.applyEvent(channel, "message.created", live(48, "first-key"));

        expect(await h.sender.send(channel, "hello", { localId: "first-key", isLast: true })).toBe(true);

        expect(h.sent).toHaveLength(1);
        expect(h.sender.pending(channel)).toEqual([]);
    });

    test("a retry goes under the same key, and a copy landing while it is out settles it", async () => {
        const second = deferred<SendResult>();
        const h = await harness([transport, second]);
        await h.sender.send(channel, "again");

        const retrying = h.sender.retryAll(["local-1"]);
        h.timelines.applyEvent(channel, "message.created", live(49, "local-1"));

        expect(await retrying).toBe(true);
        expect(h.sent.map(s => s.key)).toEqual(["local-1", "local-1"]);
        expect(h.sender.pending(channel)).toEqual([]);
    });

    test("two sends in flight: each copy settles its own row, whatever the order", async () => {
        const h = await harness([deferred<SendResult>(), deferred<SendResult>()]);
        const first = h.sender.send(channel, "one");
        const second = h.sender.send(channel, "two");

        h.timelines.applyEvent(channel, "message.created", live(51, "local-2"));
        expect(h.sender.pending(channel).map(r => r.localId)).toEqual(["local-1"]);
        expect(await second).toBe(true);
        expect(await isSettled(first)).toBe(false);

        h.timelines.applyEvent(channel, "message.created", live(50, "local-1"));
        expect(await first).toBe(true);
        expect(ids(h)).toEqual([50, 51]);
    });

    test("the same text sent twice is two messages, each settled only by its own copy", async () => {
        const h = await harness([deferred<SendResult>(), deferred<SendResult>()]);
        void h.sender.send(channel, "amen");
        void h.sender.send(channel, "amen");

        h.timelines.applyEvent(channel, "message.created", live(52, "local-1", { body: "amen" }));

        expect(h.sender.pending(channel).map(r => r.localId)).toEqual(["local-2"]);
        // the second leaves once the first is on the page
        await new Promise(resolve => setTimeout(resolve, 0));
        expect(h.sent.map(s => s.key)).toEqual(["local-1", "local-2"]);
    });

    test("a reply also sent to the conversation is settled by its copy there", async () => {
        const h = await harness([deferred<SendResult>()]);
        const sending = h.sender.send(channel, "everyone", undefined, { parentId: 40, isShownInChannel: true });

        h.timelines.applyEvent(channel, "message.created", live(53, "local-1", { parent_id: 40, shown_in_channel: true }));

        expect(await sending).toBe(true);
        expect(h.sender.pending(channel)).toEqual([]);
    });

    test("a reply shown only in its thread is settled by the copy the open thread reports", async () => {
        const h = await harness([deferred<SendResult>()]);
        const sending = h.sender.send(channel, "just here", undefined, { parentId: 40, isShownInChannel: false });

        h.sender.landed({ id: 54, client_key: "local-1" });

        expect(await sending).toBe(true);
        expect(h.sender.pending(channel)).toEqual([]);
        expect(ids(h)).toEqual([]);
    });

    // The platform stores a key as a uuid, and a uuid may be written back in either case.
    test("a copy whose key differs from the send's only in case settles it, and is held under the send's key", async () => {
        const h = await harness([deferred<SendResult>()]);
        const sending = h.sender.send(channel, "shouting");

        h.timelines.applyEvent(channel, "message.created", live(56, "LOCAL-1"));

        expect(await sending).toBe(true);
        expect(h.sender.pending(channel)).toEqual([]);
        expect(h.timelines.state(channel).messages.map(m => m.client_key)).toEqual(["local-1"]);
    });

    test("a try under a key given in another case is the same send", async () => {
        const h = await harness([deferred<SendResult>()]);
        void h.sender.send(channel, "once", { localId: "KEY-1", isLast: true });

        h.sender.landed({ id: 57, client_key: "key-1" });

        expect(await h.sender.send(channel, "once", { localId: "Key-1", isLast: true })).toBe(true);
        expect(h.sent.map(s => s.key)).toEqual(["key-1"]);
    });

    test("the person's message from another tab, under a key this session never sent, settles nothing", async () => {
        const h = await harness([deferred<SendResult>()]);
        const sending = h.sender.send(channel, "from here");

        h.timelines.applyEvent(channel, "message.created", live(55, "another-tab"));

        expect(h.sender.pending(channel).map(r => r.localId)).toEqual(["local-1"]);
        expect(await isSettled(sending)).toBe(false);
        expect(ids(h)).toEqual([55]);
    });

    test("an edit and a delete right after the live copy survive the answer that follows", async () => {
        const first = deferred<SendResult>();
        const second = deferred<SendResult>();
        const h = await harness([first, second]);
        void h.sender.send(channel, "typo");
        void h.sender.send(channel, "oops");

        h.timelines.applyEvent(channel, "message.created", live(56, "local-1", { body: "typo" }));
        h.timelines.applyEvent(channel, "message.edited", { id: 56, channel_id: channel, body: "fixed", pieces: null, edited_at: "2026-10-14T10:00:05Z" });
        h.timelines.applyEvent(channel, "message.created", live(57, "local-2", { body: "oops" }));
        h.timelines.applyEvent(channel, "message.deleted", { id: 57, channel_id: channel, deleted_at: "2026-10-14T10:00:06Z" });

        first.resolve({ ok: true, id: 56, createdAt: "2026-10-14T10:00:00Z" });
        second.resolve({ ok: true, id: 57, createdAt: "2026-10-14T10:00:00Z" });
        await settle();

        const [edited, deleted] = h.timelines.state(channel).messages;
        expect([edited.body, edited.edited_at]).toEqual(["fixed", "2026-10-14T10:00:05Z"]);
        expect([deleted.body, deleted.deleted_at]).toEqual([null, "2026-10-14T10:00:06Z"]);
        expect(h.sender.pending(channel)).toEqual([]);
    });

    test("another person's newer message before the answer: one message each, in id order", async () => {
        const answer = deferred<SendResult>();
        const h = await harness([answer]);
        const sending = h.sender.send(channel, "mine");

        h.timelines.applyEvent(channel, "message.created", live(59, null, { person_alias_guid: anna }));
        expect(h.sender.pending(channel)).toHaveLength(1);
        answer.resolve({ ok: true, id: 58, createdAt: "2026-10-14T10:00:00Z" });
        expect(await sending).toBe(true);
        h.timelines.applyEvent(channel, "message.created", live(58, "local-1"));

        expect(ids(h)).toEqual([58, 59]);
        expect(h.sender.pending(channel)).toEqual([]);
    });
});

// Why a send failed, in words, is kept on its row for the strip over the composer: the refusal's
// sentence when it ended for good, the server's own sentence for any other failure that brought
// one, and nothing where nothing was said; a failure that may be the connection says nothing of its
// own, since the whole chat's one connection state is what explains it.
describe("a failed send's reason", () => {
    test.each([
        ["nothing reached", { code: "rpc.transport", severity: "failed" as const }, undefined],
        ["Rock's door unreached", { code: "door.unreachable", severity: "failed" as const }, undefined],
        ["no answer in time", { code: "rpc.timeout", severity: "failed" as const }, undefined],
        ["the server's sentence", { code: "rpc.read_only", severity: "failed" as const, text: "Chat is read only for a few minutes." }, "Chat is read only for a few minutes."],
        ["a refusal for good", { code: "authz.no_mention_all_right", severity: "permission" as const, text: "You can't mention everyone in this channel." }, "You can't mention everyone in this channel."],
        ["a session ended", { code: "auth.expired", severity: "session" as const }, "Your chat session has ended. Refresh the page to continue."]
    ])("%s", async (_name, error, reason) => {
        const { sender } = await setup([{ ok: false, error }]);

        await sender.send(channel, "hello");

        expect(sender.pending(channel)[0].reason?.alone).toBe(reason);
    });

    test("nothing reached says nothing of its own and is never called offline, however often it is read", async () => {
        const { sender, sent } = await setup([{ ok: false, error: { code: "rpc.transport", severity: "failed" } }]);
        await sender.send(channel, "hello");
        const strip = computed(() => sendFailure(sender.pending(channel)));

        expect(sender.pending(channel)[0].reason).toBeUndefined();
        expect(strip.value).toEqual({ count: 1, reason: null, canRetry: true, localIds: [sender.pending(channel)[0].localId] });
        // nothing resends by itself, since a send the person did not ask for again could surprise them
        expect(sent).toHaveLength(1);
    });

    test("a failure that said nothing keeps no reason", async () => {
        const { sender } = await setup([{ ok: false, error: { code: "rpc.unknown", severity: "unknown" } }]);

        await sender.send(channel, "hello");

        expect(sender.pending(channel)[0].reason).toBeUndefined();
    });

    test("a try again clears the last try's reason while it sends", async () => {
        const answer = deferred<SendResult>();
        const { sender } = await setup([{ ok: false, error: { code: "rpc.transport", severity: "failed" } }, answer]);
        await sender.send(channel, "hello");

        void sender.retryAll(["local-1"]);

        expect(sender.pending(channel)[0]).toMatchObject({ status: "sending" });
        expect(sender.pending(channel)[0].reason).toBeUndefined();
        answer.resolve({ ok: true, id: 9, createdAt: "2026-09-23T10:00:00Z" });
    });
});

// The strip over a composer speaks for the failed sends in the place the box types into that can
// still go: how many, the newest one's reason, and whether any can be tried again. A send refused
// for good says why on its own row, so the strip neither counts it nor speaks for it, though it
// still knows its key, so the box can tell a failure it holds as it happens.
describe("sendFailure", () => {
    const row = (localId: string, extra: Partial<PendingMessage> = {}): PendingMessage =>
        ({ localId, channelId: channel, body: localId, status: "failed", errorCode: "rpc.transport", ...extra });
    const refusal = { code: "authz.no_mention_all_right", severity: "permission" as const, text: "You can't mention everyone in this channel." };

    test("is nothing while nothing failed", () => {
        expect(sendFailure([])).toBeNull();
        expect(sendFailure([row("a", { status: "sending", errorCode: null })])).toBeNull();
    });

    test("one failed send that can be tried again, with its reason", () => {
        expect(sendFailure([row("a", { reason: { alone: "Chat is busy. Try again in a minute.", besideRetry: "Chat is busy.", canRetry: true } }), row("b", { status: "sending", errorCode: null })]))
            .toEqual({ count: 1, reason: { alone: "Chat is busy. Try again in a minute.", besideRetry: "Chat is busy.", canRetry: true }, canRetry: true, localIds: ["a"] });
    });

    test("several, counted, with the newest one's reason", () => {
        expect(sendFailure([row("a", { reason: { alone: "Chat is busy. Try again in a minute.", besideRetry: "Chat is busy.", canRetry: true } }), row("b")])).toEqual({ count: 2, reason: null, canRetry: true, localIds: ["a", "b"] });
    });

    test("ones refused for good alone count none and say nothing, their keys still known", () => {
        const refused = (localId: string): PendingMessage => row(localId, { refusal, reason: { alone: refusal.text, besideRetry: refusal.text, canRetry: false } });

        expect(sendFailure([refused("a")])).toEqual({ count: 0, reason: null, canRetry: false, localIds: ["a"] });
        expect(sendFailure([refused("a"), refused("b")])).toEqual({ count: 0, reason: null, canRetry: false, localIds: ["a", "b"] });
    });

    test("one that can pass beside one refused for good is counted alone, with Try again", () => {
        expect(sendFailure([row("a"), row("b", { refusal, reason: { alone: refusal.text, besideRetry: refusal.text, canRetry: false } })])).toEqual({ count: 1, reason: null, canRetry: true, localIds: ["a", "b"] });
    });

    // Each refusal says why on its own row; the strip's reason is the newest send it can try again.
    test("two refused for good and one another try can pass: one counted, its words, Try again", () => {
        const offline = { alone: "Chat is busy. Try again in a minute.", besideRetry: "Chat is busy.", canRetry: true };
        const refused = { refusal, reason: { alone: refusal.text, besideRetry: refusal.text, canRetry: false } };

        expect(sendFailure([row("r1", refused), row("a", { reason: offline }), row("r2", refused)])).toEqual({ count: 1, reason: offline, canRetry: true, localIds: ["r1", "a", "r2"] });
    });
});

// One failure has one strip: the conversation's speaks for what it draws, except a reply whose
// thread is open in the drawer, whose own strip speaks for it.
describe("isOwnedByConversation", () => {
    const base: PendingMessage = { localId: "a", channelId: channel, body: "a", status: "failed", errorCode: null };

    test("a message, and a reply also sent there while its thread is not open", () => {
        expect(isOwnedByConversation(base, null)).toBe(true);
        expect(isOwnedByConversation(base, 4)).toBe(true);
        expect(isOwnedByConversation({ ...base, parentId: 4, isShownInChannel: true }, null)).toBe(true);
        expect(isOwnedByConversation({ ...base, parentId: 4, isShownInChannel: true }, 7)).toBe(true);
    });

    test("not a reply also sent there while its thread is open, nor one shown only in its thread", () => {
        expect(isOwnedByConversation({ ...base, parentId: 4, isShownInChannel: true }, 4)).toBe(false);
        expect(isOwnedByConversation({ ...base, parentId: 4, isShownInChannel: false }, null)).toBe(false);
    });
});

// The conversation draws a reply only when it was also sent there; the thread draws it always.
describe("isInConversation", () => {
    test("a message, and a reply also sent to the conversation, but not a reply shown only in its thread", () => {
        const base: PendingMessage = { localId: "a", channelId: channel, body: "a", status: "failed", errorCode: null };

        expect(isInConversation(base)).toBe(true);
        expect(isInConversation({ ...base, parentId: 4, isShownInChannel: true })).toBe(true);
        expect(isInConversation({ ...base, parentId: 4, isShownInChannel: false })).toBe(false);
    });
});

// Try again on a strip sends its failed messages one at a time, oldest first, each only once the
// one before it is posted, so they land in the order they were written whatever order the
// answers would come back in.
describe("retryAll", () => {
    const offline = { ok: false as const, error: { code: "rpc.transport", severity: "failed" as const } };

    async function threeFailed(retries: Array<SendResult | Deferred<SendResult>>): Promise<Awaited<ReturnType<typeof setup>>> {
        const h = await setup([offline, offline, offline, ...retries]);
        await h.sender.send(channel, "one");
        await h.sender.send(channel, "two");
        await h.sender.send(channel, "three");
        return h;
    }

    const turn = (): Promise<void> => new Promise(resolve => setTimeout(resolve, 0));

    test("sends each after the one before is answered, oldest first, whatever order it is asked in", async () => {
        const answers = [deferred<SendResult>(), deferred<SendResult>(), deferred<SendResult>()];
        const { sender, timelines, sent } = await threeFailed(answers);

        const retrying = sender.retryAll(["local-3", "local-1", "local-2"]);
        await turn();

        // all three show as sending at once, and only the oldest is out
        expect(sender.pending(channel).map(r => r.status)).toEqual(["sending", "sending", "sending"]);
        expect(sent.slice(3)).toEqual(["one"]);

        // the newest answers first, as a busy server might give them, can reorder nothing
        answers[2].resolve({ ok: true, id: 53, createdAt: "2026-10-27T10:00:02Z" });
        answers[1].resolve({ ok: true, id: 52, createdAt: "2026-10-27T10:00:01Z" });
        await turn();
        expect(sent.slice(3)).toEqual(["one"]);
        answers[0].resolve({ ok: true, id: 51, createdAt: "2026-10-27T10:00:00Z" });

        expect(await retrying).toBe(true);
        expect(sent.slice(3)).toEqual(["one", "two", "three"]);
        expect(timelines.state(channel).messages.map(m => m.body)).toEqual(["one", "two", "three"]);
        expect(sender.pending(channel)).toEqual([]);
    });

    test("a send is stamped with when it started, and a retry with when its own try started", async () => {
        jest.useFakeTimers({ doNotFake: ["setTimeout", "setImmediate", "nextTick"] });
        try {
            const started = Date.now();
            const { sender } = await threeFailed([deferred<SendResult>()]);
            expect(sender.pending(channel).map(r => r.startedAt)).toEqual([started, started, started]);

            jest.setSystemTime(started + 5000);
            void sender.retryAll(["local-1"]);
            await turn();

            const [one, two] = sender.pending(channel);
            expect(one.startedAt).toBe(started + 5000);
            expect(two.startedAt).toBe(started);
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("stops at a failure: the ones after it are not sent and stay failed as they were", async () => {
        const { sender, sent } = await threeFailed([{ ok: true, id: 51, createdAt: "2026-10-27T10:00:00Z" }, offline]);

        expect(await sender.retryAll(["local-1", "local-2", "local-3"])).toBe(false);

        expect(sent.slice(3)).toEqual(["one", "two"]);
        expect(sender.pending(channel).map(r => [r.body, r.status, r.reason?.alone])).toEqual([
            ["two", "failed", undefined],
            ["three", "failed", undefined]
        ]);
    });

    test("leaves out a message refused for good and one not failed, and sends nothing when none can go", async () => {
        const refusal = { code: "authz.not_member", severity: "permission" as const, text: "You're not in this channel." };
        const { sender, sent } = await setup([{ ok: false, error: refusal }]);
        await sender.send(channel, "refused");

        expect(await sender.retryAll(["local-1", "local-9"])).toBe(false);
        expect(sent).toEqual(["refused"]);
    });

    test("a new message written while they go waits behind them, so it lands after them", async () => {
        const answers = [deferred<SendResult>(), deferred<SendResult>(), deferred<SendResult>()];
        const { sender, timelines, sent } = await threeFailed(answers);
        sender.discard("local-3");

        const retrying = sender.retryAll(["local-1", "local-2"]);
        await turn();
        const sending = sender.send(channel, "new");
        await turn();

        expect(sent.slice(3)).toEqual(["one"]);
        expect(sender.pending(channel).map(r => [r.body, r.status])).toEqual([["one", "sending"], ["two", "sending"], ["new", "sending"]]);

        answers[0].resolve({ ok: true, id: 51, createdAt: "2026-10-27T10:00:00Z" });
        await turn();
        expect(sent.slice(3)).toEqual(["one", "two"]);
        answers[1].resolve({ ok: true, id: 52, createdAt: "2026-10-27T10:00:01Z" });
        await retrying;
        await turn();
        answers[2].resolve({ ok: true, id: 53, createdAt: "2026-10-27T10:00:02Z" });

        expect(await sending).toBe(true);
        expect(sent.slice(3)).toEqual(["one", "two", "new"]);
        expect(timelines.state(channel).messages.map(m => m.body)).toEqual(["one", "two", "new"]);
    });

    test("a new message waiting behind them stands with them once they stop, and all go again in order", async () => {
        const { sender, sent } = await threeFailed([offline, ...[51, 52, 53, 54].map(id => ({ ok: true as const, id, createdAt: "2026-10-27T10:00:03Z" }))]);

        const retrying = sender.retryAll(["local-1", "local-2", "local-3"]);
        const sending = sender.send(channel, "new");

        expect(await retrying).toBe(false);
        expect(await sending).toBe(false);
        expect(sent.slice(3)).toEqual(["one"]);
        expect(sender.pending(channel).map(r => [r.body, r.status])).toEqual(["one", "two", "three", "new"].map(body => [body, "failed"]));

        expect(await sender.retryAll(sender.pending(channel).map(r => r.localId))).toBe(true);
        expect(sent.slice(4)).toEqual(["one", "two", "three", "new"]);
    });

    test("a new message to another room does not wait", async () => {
        const first = deferred<SendResult>();
        const { sender, sent } = await threeFailed([first, { ok: true, id: 60, createdAt: "2026-10-27T10:00:00Z" }]);

        void sender.retryAll(["local-1"]);
        const elsewhere = sender.send("c0000002-0000-4000-8000-000000000000", "elsewhere");

        expect(await elsewhere).toBe(true);
        expect(sent.slice(3)).toEqual(["one", "elsewhere"]);
        first.resolve({ ok: true, id: 61, createdAt: "2026-10-27T10:00:01Z" });
    });

    test("a message whose copy lands while it waits its turn is not sent again", async () => {
        const first = deferred<SendResult>();
        const { sender, sent } = await threeFailed([first, { ok: true, id: 53, createdAt: "2026-10-27T10:00:02Z" }]);

        const retrying = sender.retryAll(["local-1", "local-2", "local-3"]);
        // the second's first try was stored after all; its copy arrives while the first is out
        sender.landed({ id: 52, client_key: "local-2" });
        first.resolve({ ok: true, id: 51, createdAt: "2026-10-27T10:00:00Z" });

        expect(await retrying).toBe(true);
        expect(sent.slice(3)).toEqual(["one", "three"]);
    });
});

// Two quick messages on a slow line reach everybody in the order they were written: each leaves
// once the one before it in its conversation is answered, while every row shows at once.
describe("one message at a time in each conversation", () => {
    const offline: SendResult = { ok: false, error: { code: "rpc.transport", severity: "failed" } };
    const stored = (id: number): SendResult => ({ ok: true, id, createdAt: `2026-10-27T10:00:${String(id - 50).padStart(2, "0")}Z` });
    const elsewhere = "c0000002-0000-4000-8000-000000000000";
    const turn = (): Promise<void> => new Promise(resolve => setTimeout(resolve, 0));
    const standing = (sender: ReturnType<typeof createSender>): string[][] => sender.pending(channel).map(row => [row.body, row.status]);

    test("the second leaves once the first is answered, while both rows show at once", async () => {
        const first = deferred<SendResult>();
        const { sender, timelines, sent } = await setup([first, stored(52)]);

        const sending = [sender.send(channel, "one"), sender.send(channel, "two")];
        expect(standing(sender)).toEqual([["one", "sending"], ["two", "sending"]]);
        await turn();
        expect(sent).toEqual(["one"]);

        first.resolve(stored(51));
        expect(await Promise.all(sending)).toEqual([true, true]);
        expect(sent).toEqual(["one", "two"]);
        expect(timelines.state(channel).messages.map(m => m.body)).toEqual(["one", "two"]);
    });

    test("a message with none before it leaves in the same step as it is written", async () => {
        const { sender, sent } = await setup([stored(51), stored(52)]);

        const first = sender.send(channel, "one");
        expect(sent).toEqual(["one"]);
        await first;

        void sender.send(channel, "two");
        expect(sent).toEqual(["one", "two"]);
    });

    test("ten typed quickly are never out together and go in the order written", async () => {
        const bodies = Array.from({ length: 10 }, (_, index) => `message ${index}`);
        const sent: string[] = [];
        let out = 0;
        let mostOut = 0;
        const { sender } = await setup([], {
            send: async (_channel, body) => {
                sent.push(body);
                mostOut = Math.max(mostOut, ++out);
                await turn();
                out--;
                return stored(50 + sent.length);
            }
        });

        await Promise.all(bodies.map(body => sender.send(channel, body)));

        expect(sent).toEqual(bodies);
        expect(mostOut).toBe(1);
    });

    test("the live copy of the one before lets the next go, with its answer still out", async () => {
        const { sender, sent } = await setup([deferred<SendResult>(), stored(52)]);
        void sender.send(channel, "one");
        const second = sender.send(channel, "two");

        sender.landed({ id: 51, client_key: "local-1" });

        expect(await second).toBe(true);
        expect(sent).toEqual(["one", "two"]);
    });

    test("a refusal for good lets the next go", async () => {
        const { sender, sent } = await setup([{ ok: false, error: { code: "rpc.word_not_allowed", severity: "failed", text: "Not allowed." } }, stored(52)]);

        expect(await Promise.all([sender.send(channel, "one"), sender.send(channel, "two")])).toEqual([false, true]);

        expect(sent).toEqual(["one", "two"]);
        expect(standing(sender)).toEqual([["one", "failed"]]);
    });

    test.each<[string, SendResult]>([
        ["times out", { ok: false, error: { code: "rpc.timeout", severity: "failed" } }],
        ["loses the network", offline],
        ["is refused for now", { ok: false, error: { code: "rpc.rate_limited", severity: "failed", text: "Slow down." } }]
    ])("when one %s, those waiting behind it stand as Not sent, and Try again posts each once in order", async (_how, failure) => {
        const { sender, timelines, sent } = await setup([failure, stored(51), stored(52), stored(53)]);

        expect(await Promise.all(["one", "two", "three"].map(body => sender.send(channel, body)))).toEqual([false, false, false]);
        expect(sent).toEqual(["one"]);
        expect(standing(sender)).toEqual([["one", "failed"], ["two", "failed"], ["three", "failed"]]);
        // told as one failure, in the words of the one that was asked
        expect(sender.lastFailure()).toMatchObject({ localId: "local-1", count: 1 });
        expect(sendFailure(sender.pending(channel))).toMatchObject({ count: 3, reason: sender.pending(channel)[0].reason ?? null });

        expect(await sender.retryAll(["local-3", "local-2", "local-1"])).toBe(true);
        expect(sent).toEqual(["one", "one", "two", "three"]);
        expect(timelines.state(channel).messages.map(m => m.body)).toEqual(["one", "two", "three"]);
    });

    test("one posted with its answer lost settles by its copy, and those that waited go once each", async () => {
        const { sender, sent } = await setup([offline, stored(52), stored(53)]);
        await Promise.all(["one", "two", "three"].map(body => sender.send(channel, body)));

        sender.landed({ id: 51, client_key: "local-1" });
        await sender.retryAll(sender.pending(channel).map(row => row.localId));

        expect(sent).toEqual(["one", "two", "three"]);
        expect(sender.pending(channel)).toEqual([]);
    });

    test("one written after another stood as Not sent still goes", async () => {
        const { sender, sent } = await setup([offline, stored(52)]);
        await sender.send(channel, "one");

        expect(await sender.send(channel, "two")).toBe(true);
        expect(sent).toEqual(["one", "two"]);
    });

    test("Try again waits behind a message on its way", async () => {
        const second = deferred<SendResult>();
        const { sender, sent } = await setup([offline, second, stored(53)]);
        await sender.send(channel, "one");
        void sender.send(channel, "two");

        const retrying = sender.retryAll(["local-1"]);
        await turn();
        expect(sent).toEqual(["one", "two"]);

        second.resolve(stored(52));
        expect(await retrying).toBe(true);
        expect(sent).toEqual(["one", "two", "one"]);
    });

    test("a thread shares its conversation's line, and another conversation does not wait", async () => {
        const first = deferred<SendResult>();
        const { sender, sent } = await setup([first, stored(60), stored(52)]);
        void sender.send(channel, "one");
        const reply = sender.send(channel, "reply", undefined, { parentId: 7, isShownInChannel: true });

        expect(await sender.send(elsewhere, "elsewhere")).toBe(true);
        expect(sent).toEqual(["one", "elsewhere"]);

        first.resolve(stored(51));
        await reply;
        expect(sent).toEqual(["one", "elsewhere", "reply"]);
    });

    test("words another box holds take their turn, and those written after them wait for their answer", async () => {
        const [first, prepared] = [deferred<SendResult>(), deferred<SendResult>()];
        const { sender, sent } = await setup([first, prepared, stored(53)]);
        void sender.send(channel, "one");
        const posting = sender.sendPrepared(channel, "prepared", "b0000001-0000-4000-8000-000000000000");
        const last = sender.send(channel, "three");
        await turn();
        expect(sent).toEqual(["one"]);

        first.resolve(stored(51));
        await turn();
        expect(sent).toEqual(["one", "prepared"]);

        prepared.resolve(stored(52));
        expect(await posting).toEqual({ ok: true });
        expect(await last).toBe(true);
        expect(sent).toEqual(["one", "prepared", "three"]);
    });

    test("words another box holds go back to it unsent when the one before them is not sent", async () => {
        const first = deferred<SendResult>();
        const { sender, sent } = await setup([first]);
        void sender.send(channel, "one");
        const posting = sender.sendPrepared(channel, "prepared", "b0000001-0000-4000-8000-000000000000");

        first.resolve(offline);

        expect(await posting).toMatchObject({ ok: false, error: { code: "rpc.transport" } });
        expect(sent).toEqual(["one"]);
        expect(standing(sender)).toEqual([["one", "failed"]]);
    });

    test("a row tried again before its old turn came goes once, in the new one", async () => {
        const { sender, sent } = await setup([offline, ...Array.from({ length: 7 }, (_, index) => stored(51 + index))]);
        const sending = Array.from({ length: 6 }, (_, index) => sender.send(channel, String(index)));
        await sending[0];

        const retrying = sender.retryAll(sender.pending(channel).map(row => row.localId));
        const last = sender.send(channel, "new");
        await Promise.all([...sending, retrying, last]);

        expect(sent).toEqual(["0", "0", "1", "2", "3", "4", "5", "new"]);
    });

    test.each<[string, (sender: ReturnType<typeof createSender>) => void, boolean]>([
        ["the sender stopped", sender => sender.stop(), false],
        ["its message landed", sender => sender.landed({ id: 51, client_key: "local-1" }), false],
        ["the guest left the room they had joined", sender => sender.endGuest(channel), false],
        ["a member wrote it", () => undefined, true]
    ])("a refusal that asks to join first joins nobody once %s", async (_what, happen, isMember) => {
        const first = deferred<SendResult>();
        const join = jest.fn(async (): Promise<JoinResult> => ({ code: "ok", isPending: false }));
        const { sender, sent } = await setup([first], { join, isKnownGuest: () => !isMember });
        const sending = sender.send(channel, "one");

        happen(sender);
        first.resolve({ ok: false, error: { code: "authz.join_required", severity: "permission" } });
        await sending;
        await turn();

        expect(join).not.toHaveBeenCalled();
        expect(sent).toEqual(["one"]);
    });

    test("nothing waiting leaves once the sender stopped, and the next page holds it as Not sent, in order", async () => {
        const held = new Map<string, string>();
        const storage: DraftStorage = {
            get length() { return held.size; },
            key: index => Array.from(held.keys())[index] ?? null,
            getItem: key => held.get(key) ?? null,
            setItem: (key, value) => void held.set(key, value),
            removeItem: key => void held.delete(key)
        };
        const page = (): Drafts => createDrafts({ storage, tenantId: "tenant", personAliasGuid: me, signInMark: () => ({ owner: me, kept: true }) });
        const first = deferred<SendResult>();
        const { sender, sent } = await setup([first], { drafts: page(), newLocalId });
        const sending = ["one", "two", "three"].map(body => sender.send(channel, body));

        sender.stop();
        first.resolve(stored(51));
        await Promise.all(sending);
        expect(sent).toEqual(["one"]);

        const next = await setup([], { drafts: page() });
        expect(standing(next.sender)).toEqual([["one", "failed"], ["two", "failed"], ["three", "failed"]]);
        expect(next.sent).toEqual([]);
    });
});

describe("in two tabs of one person", () => {
    const offline = { ok: false as const, error: { code: "rpc.transport", severity: "failed" as const } };
    const stored = (id: number): SendResult => ({ ok: true, id, createdAt: "2026-07-28T00:00:00Z" });
    const refusal = { ok: false as const, error: { code: "rpc.bad_body", severity: "failed" as const, text: "That word is off here." } };

    /** Two tabs on one device, each hearing at once of what the other wrote there. */
    async function pair(here: Array<SendResult | Deferred<SendResult>>, there: Array<SendResult | Deferred<SendResult>>) {
        const items = new Map<string, string>();
        const heard: Array<(event: unknown) => void> = [];
        const tab = async (index: number, answers: Array<SendResult | Deferred<SendResult>>) => {
            const tell = (key: string | null, newValue: string | null): void => heard.forEach((listener, other) => other !== index && listener({ key, newValue }));
            const drafts = createDrafts({
                storage: {
                    get length() { return items.size; },
                    key: at => Array.from(items.keys())[at] ?? null,
                    getItem: key => items.get(key) ?? null,
                    setItem: (key, value) => {
                        items.set(key, value);
                        tell(key, value);
                    },
                    removeItem: key => {
                        if (items.delete(key)) {
                            tell(key, null);
                        }
                    }
                },
                tenantId: "tenant", personAliasGuid: me, signInMark: () => ({ owner: me, kept: true }),
                window: { addEventListener: (type, listener) => void (type === "storage" && (heard[index] = listener)), removeEventListener: () => undefined },
                onUnsent: (place, sends) => made.sender.follow(place, sends)
            });
            const made = await setup(answers, { drafts, newLocalId });
            return { ...made, drafts };
        };
        const tabs = [await tab(0, here), await tab(1, there)];
        const clear = (): void => {
            items.clear();
            heard.forEach(listener => listener({ key: null, newValue: null }));
        };
        return { here: tabs[0], there: tabs[1], items, heard, clear };
    }

    test("a message that fails in one shows in both, and goes from both once either sends it", async () => {
        const { here, there } = await pair([offline], [stored(51)]);
        await here.sender.send(channel, "On the bad line");
        expect(there.sender.pending(channel)).toMatchObject([{ body: "On the bad line", status: "failed" }]);
        expect(there.sender.notSentIn.has(channel)).toBe(true);

        expect(await there.sender.retryAll([there.sender.pending(channel)[0].localId])).toBe(true);

        expect(there.sent).toEqual(["On the bad line"]);
        expect([here, there].map(tab => tab.sender.pending(channel).length)).toEqual([0, 0]);
        expect([here, there].map(tab => tab.sender.notSentIn.has(channel))).toEqual([false, false]);
    });

    test("one still on its way in the other is not shown as failed", async () => {
        const answer = deferred<SendResult>();
        const { here, there } = await pair([answer], []);
        const sending = here.sender.send(channel, "Hello");
        expect(there.sender.pending(channel)).toEqual([]);
        answer.resolve(stored(51));
        await sending;
        expect(there.sender.pending(channel)).toEqual([]);
    });

    test("one deleted in one goes from the other", async () => {
        const { here, there } = await pair([offline], []);
        await here.sender.send(channel, "Not after all");
        there.sender.discard(there.sender.pending(channel)[0].localId);
        expect(here.sender.pending(channel)).toEqual([]);
        expect(here.sender.notSentIn.has(channel)).toBe(false);
    });

    test("Try again sends nothing deleted in the other tab, before this one has heard of it", async () => {
        const { here, there, heard } = await pair([offline], []);
        await here.sender.send(channel, "Not after all");
        const { localId } = here.sender.pending(channel)[0];
        heard[0] = () => undefined;
        there.sender.discard(localId);

        expect(await here.sender.retryAll([localId])).toBe(false);
        expect(here.sent).toEqual(["Not after all"]);
        expect(here.sender.pending(channel)).toEqual([]);
    });

    test("one deleted in the other tab while it was tried again does not come back as it fails", async () => {
        const answer = deferred<SendResult>();
        const { here, there } = await pair([offline, answer], []);
        await here.sender.send(channel, "Not after all");
        const { localId } = here.sender.pending(channel)[0];
        const trying = here.sender.retryAll([localId]);
        there.sender.discard(localId);
        answer.resolve(offline);
        await trying;
        expect(here.sender.pending(channel)).toEqual([]);
        expect(there.sender.pending(channel)).toEqual([]);
    });

    test("one waiting its turn does not go once the other tab deleted it", async () => {
        const first = deferred<SendResult>();
        const { here, there } = await pair([offline, offline, first, stored(52)], []);
        await here.sender.send(channel, "First");
        await here.sender.send(channel, "Not after all");
        const ids = here.sender.pending(channel).map(row => row.localId);
        const trying = here.sender.retryAll(ids);
        there.sender.discard(ids[1]);
        first.resolve(stored(51));
        await trying;
        expect(here.sent).toEqual(["First", "Not after all", "First"]);
        expect([here, there].map(tab => tab.sender.pending(channel))).toEqual([[], []]);
    });

    test("one waiting its turn goes though the browser no longer lets its storage be read", async () => {
        const first = deferred<SendResult>();
        const { here, items } = await pair([first, stored(52)], []);
        const sending = [here.sender.send(channel, "First"), here.sender.send(channel, "Second")];
        const get = jest.spyOn(items, "get").mockImplementation(() => {
            throw new Error("Blocked");
        });
        first.resolve(stored(51));
        await Promise.all(sending);
        get.mockRestore();
        expect(here.sent).toEqual(["First", "Second"]);
    });

    test("one with a file says in the other tab where the file is, and a new page that it has to be attached again", async () => {
        const { here, there, items } = await pair([offline], []);
        await here.sender.send(channel, "See this", undefined, undefined, undefined, [{ id: 7, name: "a.png" } as unknown as AttachmentItem]);
        expect(there.sender.pending(channel)).toMatchObject([{ reason: { alone: "The file is in another tab. Try again there, or remove this and attach it again." } }]);
        const page = createDrafts({
            storage: { length: items.size, key: at => Array.from(items.keys())[at] ?? null, getItem: key => items.get(key) ?? null, setItem: () => undefined, removeItem: () => undefined },
            tenantId: "tenant", personAliasGuid: me, signInMark: () => ({ owner: me, kept: true })
        });
        const { sender } = await setup([], { drafts: page });
        expect(sender.pending(channel)).toMatchObject([{ reason: { alone: "A file didn't finish uploading. Remove it and attach it again." } }]);
    });

    test("one refused for good as the other tab tries it again says why in both", async () => {
        const { here, there } = await pair([offline], [refusal]);
        await here.sender.send(channel, "A listed word");
        await there.sender.retryAll([there.sender.pending(channel)[0].localId]);
        expect([here, there].map(tab => tab.sender.pending(channel)[0].reason?.alone)).toEqual([refusal.error.text, refusal.error.text]);
    });

    test("one that landed though its answer was lost goes from both", async () => {
        const answer = deferred<SendResult>();
        const { here, there } = await pair([answer], []);
        const sending = here.sender.send(channel, "Hello");
        const [saved] = here.drafts.unsent();
        there.sender.landed({ id: 51, client_key: saved.localId });
        answer.resolve(offline);
        await sending;
        expect([here, there].map(tab => tab.sender.pending(channel).length)).toEqual([0, 0]);
    });

    test("storage emptied under them deletes no words: the rows stay and can go", async () => {
        const { here, there, clear } = await pair([offline, stored(51)], []);
        await here.sender.send(channel, "Still mine");
        clear();
        // put back at once
        expect(here.drafts.isKept).toBe(true);
        expect(there.sender.pending(channel)).toHaveLength(1);
        expect(await here.sender.retryAll([here.sender.pending(channel)[0].localId])).toBe(true);
    });
});

// A failure is news once, when its try ends: the strip that holds that message then says it, and
// none says it again as the person moves between places.
describe("lastFailure", () => {
    test("names the message whose try failed last, counted so the same one failing again is news again", async () => {
        const offline = { ok: false as const, error: { code: "rpc.transport", severity: "failed" as const } };
        const { sender } = await setup([offline, offline, offline]);

        expect(sender.lastFailure()).toBeNull();
        await sender.send(channel, "one");
        expect(sender.lastFailure()).toMatchObject({ localId: "local-1", count: 1 });
        await sender.send(channel, "two");
        expect(sender.lastFailure()).toMatchObject({ localId: "local-2", count: 2 });
        await sender.retryAll(["local-1"]);
        expect(sender.lastFailure()).toMatchObject({ localId: "local-1", count: 3 });
    });

    // A refusal for good is told from its row, not the strip, so the news carries its words.
    test("carries the failed row's words and whether it was refused for good", async () => {
        const refusal = { code: "authz.no_mention_all_right", severity: "permission" as const, text: "You can't mention everyone in this channel." };
        const { sender } = await setup([{ ok: false, error: { code: "rpc.transport", severity: "failed" } }, { ok: false, error: refusal }]);

        await sender.send(channel, "one");
        expect(sender.lastFailure()).toEqual({ localId: "local-1", count: 1, reason: null, isRefused: false });

        await sender.send(channel, "hello <@all>");
        expect(sender.lastFailure()).toEqual({ localId: "local-2", count: 2, reason: refusal.text, isRefused: true });
    });

    test("a failure that said nothing carries no words", async () => {
        const { sender } = await setup([{ ok: false, error: { code: "rpc.unknown", severity: "unknown" } }]);

        await sender.send(channel, "one");

        expect(sender.lastFailure()).toEqual({ localId: "local-1", count: 1, reason: null, isRefused: false });
    });
});

// Files go with a message as the ids of their uploads, made before the send; the row shows them
// at once, keeps them through a failure so Try again sends the same files, and becomes the
// message the platform stored with them.
describe("a send with files", () => {
    const photo: AttachmentItem = { id: "d0000000-0000-4000-8000-000000000001", key: "t/d0000000-0000-4000-8000-000000000001", kind: "image", name: "p.jpg", size: 900, type: "image/jpeg", width: 400, height: 300 };
    const pdf: AttachmentItem = { id: "d0000000-0000-4000-8000-000000000002", key: "t/d0000000-0000-4000-8000-000000000002", kind: "file", name: "a.pdf", size: 2000, type: "application/pdf", width: null, height: null };

    async function filesSetup(answers: Array<SendResult | Deferred<SendResult>>, reupload?: (channelId: string, items: AttachmentItem[]) => Promise<AttachmentItem[] | null>): Promise<{
        sender: ReturnType<typeof createSender>,
        timelines: ReturnType<typeof createTimelines>,
        sent: Array<{ body: string, attachments: AttachmentItem[] | undefined }>
    }> {
        const sent: Array<{ body: string, attachments: AttachmentItem[] | undefined }> = [];
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        await timelines.loadNewest(channel);
        let next = 0;
        const sender = createSender({
            motion: createMessageMotion(),
            send: (_c, body, _key, _reply, _quote, attachments) => {
                sent.push({ body, attachments });
                const answer = answers.shift() as SendResult | Deferred<SendResult>;
                return "promise" in answer ? answer.promise : Promise.resolve(answer);
            },
            timelines,
            personAliasGuid: me,
            newLocalId: () => `local-${++next}`,
            ...(reupload ? { reupload } : {})
        });
        return { sender, timelines, sent };
    }

    test("files with no text send, the row showing them, and the stored message takes the platform's summary", async () => {
        const answer = deferred<SendResult>();
        const { sender, timelines, sent } = await filesSetup([answer]);

        const sending = sender.send(channel, "", undefined, undefined, undefined, [photo, pdf]);

        expect(sent).toEqual([{ body: "", attachments: [photo, pdf] }]);
        expect(sender.pending(channel)).toEqual([
            { localId: "local-1", channelId: channel, body: "", status: "sending", errorCode: null, startedAt: expect.any(Number), attachments: [photo, pdf] }
        ]);

        const stored = [{ ...photo, size: 880 }, pdf];
        answer.resolve({ ok: true, id: 61, createdAt: "2026-10-28T10:00:00Z", attachments: stored });
        expect(await sending).toBe(true);

        const [confirmed] = timelines.state(channel).messages;
        expect(confirmed.body).toBeNull();
        expect(confirmed.attachments).toEqual(stored);
        expect(sender.pending(channel)).toEqual([]);
    });

    test("blank text with no files still sends nothing", async () => {
        const { sender, sent } = await filesSetup([]);

        expect(await sender.send(channel, "  ", undefined, undefined, undefined, [])).toBe(false);
        expect(sent).toEqual([]);
    });

    test("a failed send keeps its files, and Try again sends the same files under the same key", async () => {
        const { sender, sent } = await filesSetup([
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: true, id: 62, createdAt: "2026-10-28T10:00:00Z", attachments: [photo] }
        ]);

        expect(await sender.send(channel, "look", undefined, undefined, undefined, [photo])).toBe(false);
        expect(sender.pending(channel)[0].attachments).toEqual([photo]);

        expect(await sender.retryAll(["local-1"])).toBe(true);
        expect(sent).toEqual([{ body: "look", attachments: [photo] }, { body: "look", attachments: [photo] }]);
    });

    test("a send that finds an upload gone uploads the files again and sends the new ones under the same key", async () => {
        const renewed: AttachmentItem = { ...photo, id: "d0000000-0000-4000-8000-000000000009", key: "t/d0000000-0000-4000-8000-000000000009" };
        const reupload = jest.fn(async () => [renewed]);
        const { sender, sent, timelines } = await filesSetup([
            { ok: false, error: { code: "rpc.attachment_missing", severity: "failed" } },
            { ok: true, id: 63, createdAt: "2026-10-28T10:00:00Z", attachments: [renewed] }
        ], reupload);

        expect(await sender.send(channel, "", undefined, undefined, undefined, [photo])).toBe(true);

        expect(reupload).toHaveBeenCalledWith(channel, [photo]);
        expect(sent.map(s => s.attachments)).toEqual([[photo], [renewed]]);
        expect(timelines.state(channel).messages[0].attachments).toEqual([renewed]);
    });

    test("files that cannot be uploaded again leave the row failed with them, to try again later", async () => {
        const { sender } = await filesSetup([
            { ok: false, error: { code: "rpc.attachment_missing", severity: "failed" } }
        ], async () => null);

        expect(await sender.send(channel, "", undefined, undefined, undefined, [photo])).toBe(false);
        expect(sender.pending(channel)[0]).toMatchObject({ status: "failed", errorCode: "rpc.attachment_missing", attachments: [photo] });
    });
});

describe("useSlowSend: a send says Sending… only once it has taken a second", () => {
    beforeEach(() => jest.useFakeTimers());
    afterEach(() => jest.useRealTimers());

    function row(localId: string, status: "sending" | "failed" = "sending"): PendingMessage {
        return { localId, channelId: channel, body: "hi", status, errorCode: null };
    }

    function watchRows(rows: PendingMessage[]): { slow: ReadonlySet<string>, unmount: () => void } {
        let slow!: ReadonlySet<string>;
        const wrapper = mount(defineComponent({
            setup() {
                slow = useSlowSend(() => rows);
                return () => null;
            }
        }));
        return { slow, unmount: () => wrapper.unmount() };
    }

    test("the quiet second is one second", () => {
        expect(sendingQuietMs).toBe(1000);
    });

    test("nothing at 0 and 999 ms, Sending… at 1000 ms", () => {
        const rows = reactive([row("a")]);
        const { slow } = watchRows(rows);

        expect(slow.has("a")).toBe(false);
        jest.advanceTimersByTime(999);
        expect(slow.has("a")).toBe(false);
        jest.advanceTimersByTime(1);
        expect(slow.has("a")).toBe(true);
    });

    test("a send confirmed before the second never says Sending…", () => {
        const rows = reactive([row("a")]);
        const { slow } = watchRows(rows);

        jest.advanceTimersByTime(500);
        rows.splice(0, 1);
        jest.advanceTimersByTime(5000);

        expect(slow.has("a")).toBe(false);
    });

    test("a send gone quiet is dropped when it settles", () => {
        const rows = reactive([row("a")]);
        const { slow } = watchRows(rows);

        jest.advanceTimersByTime(1000);
        rows.splice(0, 1);

        expect(slow.has("a")).toBe(false);
    });

    test("a failure ends the wait, and a retry is quiet for a second again", () => {
        const rows = reactive([row("a")]);
        const { slow } = watchRows(rows);

        jest.advanceTimersByTime(1000);
        rows[0].status = "failed";
        expect(slow.has("a")).toBe(false);

        rows[0].status = "sending";
        expect(slow.has("a")).toBe(false);
        jest.advanceTimersByTime(999);
        expect(slow.has("a")).toBe(false);
        jest.advanceTimersByTime(1);
        expect(slow.has("a")).toBe(true);
    });

    test("each send is timed from its own start, a failed row is never slow", () => {
        const rows = reactive([row("a")]);
        const { slow } = watchRows(rows);

        jest.advanceTimersByTime(600);
        rows.push(row("b"), row("c", "failed"));
        jest.advanceTimersByTime(400);

        expect(slow.has("a")).toBe(true);
        expect(slow.has("b")).toBe(false);
        expect(slow.has("c")).toBe(false);
        jest.advanceTimersByTime(600);
        expect(slow.has("b")).toBe(true);
    });

    test("the second is timed from the send's start, so a view mounted late agrees with one that was open", () => {
        const rows = reactive([{ ...row("a"), startedAt: Date.now() }]);

        jest.advanceTimersByTime(600);
        const { slow } = watchRows(rows);

        expect(slow.has("a")).toBe(false);
        jest.advanceTimersByTime(399);
        expect(slow.has("a")).toBe(false);
        jest.advanceTimersByTime(1);
        expect(slow.has("a")).toBe(true);
    });

    test("a view mounted on a send already older than a second says Sending… at once", () => {
        const rows = reactive([{ ...row("a"), startedAt: Date.now() }]);

        jest.advanceTimersByTime(4000);
        const { slow } = watchRows(rows);

        expect(slow.has("a")).toBe(true);
    });

    test("a retry stamped afresh is quiet for its own second", () => {
        const rows = reactive([{ ...row("a"), startedAt: Date.now() }]);
        const { slow } = watchRows(rows);

        jest.advanceTimersByTime(3000);
        rows[0].status = "failed";
        jest.advanceTimersByTime(500);
        rows[0].startedAt = Date.now();
        rows[0].status = "sending";

        expect(slow.has("a")).toBe(false);
        jest.advanceTimersByTime(999);
        expect(slow.has("a")).toBe(false);
        jest.advanceTimersByTime(1);
        expect(slow.has("a")).toBe(true);
    });

    test("leaving the view stops the waits", () => {
        const rows = reactive([row("a")]);
        const { slow, unmount } = watchRows(rows);

        unmount();
        jest.advanceTimersByTime(2000);

        expect(slow.has("a")).toBe(false);
    });
});

// Once stopped, as the shell is when its session is refused or the block is rebuilt, the sender
// sends nothing new and nothing still on its way reaches the screen.
describe("a stopped sender", () => {
    test("writes nothing an answer still on its way brings", async () => {
        const answer = deferred<SendResult>();
        const { sender, timelines } = await setup([answer]);

        const sending = sender.send(channel, "hello");
        sender.stop();
        answer.resolve({ ok: true, id: 61, createdAt: "2026-10-07T10:00:00Z" });

        expect(await sending).toBe(false);
        expect(timelines.state(channel).messages).toEqual([]);
        expect(sender.pending(channel).map(row => row.status)).toEqual(["sending"]);
    });

    test("leaves a row whose send fails after it as it was", async () => {
        const answer = deferred<SendResult>();
        const { sender } = await setup([answer]);

        const sending = sender.send(channel, "hello");
        sender.stop();
        answer.resolve({ ok: false, error: { code: "rpc.transport", severity: "failed" } });

        expect(await sending).toBe(false);
        expect(sender.pending(channel).map(row => row.status)).toEqual(["sending"]);
        expect(sender.lastFailure()).toBeNull();
    });

    test("sends nothing new, and tries no failed row again", async () => {
        const { sender, sent } = await setup([{ ok: false, error: { code: "rpc.transport", severity: "failed" } }]);
        await sender.send(channel, "first");
        const failed = sender.pending(channel)[0];

        sender.stop();

        expect(await sender.send(channel, "second")).toBe(false);
        expect(await sender.retryAll([failed.localId])).toBe(false);
        expect(sent).toEqual(["first"]);
    });
});

// The platform reads her status as her message arrives, so a message sent while a status choice
// of hers is still being saved goes once that save is answered, and carries the status she chose.
describe("a send while her status choice is being saved", () => {
    test("shows at once as sending, and goes once the save is answered", async () => {
        const saving = deferred<void>();
        const { sender, sent } = await setup([{ ok: true, id: 71, createdAt: "2026-11-11T10:00:00Z" }], { statusSaving: () => saving.promise });

        const sending = sender.send(channel, "hello");
        await Promise.resolve();
        await Promise.resolve();
        expect(sent).toEqual([]);
        expect(sender.pending(channel).map(row => row.status)).toEqual(["sending"]);

        saving.resolve();
        expect(await sending).toBe(true);
        expect(sent).toEqual(["hello"]);
    });

    test("with nothing pending goes as it always did, in the same turn", async () => {
        const { sender, sent } = await setup([{ ok: true, id: 72, createdAt: "2026-11-11T10:00:00Z" }], { statusSaving: () => null });

        const sending = sender.send(channel, "hello");
        expect(sent).toEqual(["hello"]);
        expect(await sending).toBe(true);
    });

    test("a try again waits for a choice made since, as the first try would", async () => {
        const saving: { value: Deferred<void> | null } = { value: null };
        const { sender, sent } = await setup([
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: true, id: 73, createdAt: "2026-11-11T10:00:00Z" }
        ], { statusSaving: () => saving.value?.promise ?? null });
        await sender.send(channel, "again");

        saving.value = deferred<void>();
        const retrying = sender.retryAll([sender.pending(channel)[0].localId]);
        await Promise.resolve();
        await Promise.resolve();
        expect(sent).toEqual(["again"]);

        saving.value.resolve();
        expect(await retrying).toBe(true);
        expect(sent).toEqual(["again", "again"]);
    });

    test("a sender stopped during the wait sends nothing", async () => {
        const saving = deferred<void>();
        const { sender, sent } = await setup([{ ok: true, id: 74, createdAt: "2026-11-11T10:00:00Z" }], { statusSaving: () => saving.promise });

        const sending = sender.send(channel, "hello");
        sender.stop();
        saving.resolve();

        expect(await sending).toBe(false);
        expect(sent).toEqual([]);
    });
});

// A GIF goes as the token the platform's search signed it with; the row draws KLIPY's media at
// once, keeps the token through a failure so Try again sends the same GIF, and becomes the message
// the platform stored, which never carries the token.
describe("a send with a GIF", () => {
    const staged: GifItem = { id: "g-local", kind: "gif", slug: "thank-you-dance", title: "Thank you dance", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, token: "signed.token" };
    const stored: GifItem = { id: "d0000000-0000-4000-8000-0000000000f1", kind: "gif", slug: "thank-you-dance", title: "Thank you dance", url: "https://static.klipy.com/ii/md/a.mp4", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280 };

    async function gifSetup(answers: SendResult[], onGifsOff?: () => void, onHandBack?: (row: PendingMessage, notice: string) => void): Promise<{
        sender: ReturnType<typeof createSender>,
        timelines: ReturnType<typeof createTimelines>,
        sent: Array<Record<string, unknown>>
    }> {
        const sent: Array<Record<string, unknown>> = [];
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }), fetchPage: async () => ({ messages: [], read_cursor: null, unread_count: 0, has_more: false }) });
        await timelines.loadNewest(channel);
        let next = 0;
        const sender = createSender({
            motion: createMessageMotion(),
            // the arguments the platform is sent for the message's media, as the shell builds them
            send: async (_c, _body, _key, _reply, _quote, attachments) => {
                sent.push(mediaArgs(attachments));
                return answers.shift() as SendResult;
            },
            timelines,
            personAliasGuid: me,
            newLocalId: () => `local-${++next}`,
            ...(onGifsOff ? { onGifsOff } : {}),
            ...(onHandBack ? { onHandBack } : {})
        });
        return { sender, timelines, sent };
    }

    test("a GIF's media goes as its token, and files as their uploads", () => {
        const photo: AttachmentItem = { id: "d0000000-0000-4000-8000-000000000001", key: "t/d1", kind: "image", name: "p.jpg", size: 900, type: "image/jpeg", width: 400, height: 300 };

        expect(mediaArgs([staged])).toEqual({ p_gif: "signed.token" });
        expect(mediaArgs([photo])).toEqual({ p_attachments: [photo.id] });
        expect(mediaArgs(undefined)).toEqual({});
        expect(mediaArgs([])).toEqual({});
    });

    test("a GIF with no text sends at once, its row drawing the GIF, and the stored message carries no token", async () => {
        const { sender, timelines, sent } = await gifSetup([{ ok: true, id: 71, createdAt: "2026-10-30T10:00:00Z", attachments: [stored] }]);

        const sending = sender.send(channel, "", undefined, undefined, undefined, [staged]);
        expect(sender.pending(channel)[0].attachments).toEqual([staged]);
        expect(await sending).toBe(true);

        expect(sent).toEqual([{ p_gif: "signed.token" }]);
        const [confirmed] = timelines.state(channel).messages;
        expect(confirmed.attachments).toEqual([stored]);
        expect(JSON.stringify(confirmed)).not.toContain("signed.token");
    });

    test("a stored message the platform answered without its media still drops the token", async () => {
        const { sender, timelines } = await gifSetup([{ ok: true, id: 72, createdAt: "2026-10-30T10:00:00Z" }]);

        await sender.send(channel, "yay", undefined, undefined, undefined, [staged]);

        const [confirmed] = timelines.state(channel).messages;
        expect(confirmed.attachments?.[0]).toMatchObject({ kind: "gif", slug: "thank-you-dance" });
        expect(JSON.stringify(confirmed)).not.toContain("signed.token");
    });

    test("Try again sends the same GIF under the same token", async () => {
        const { sender, sent } = await gifSetup([
            { ok: false, error: { code: "rpc.transport", severity: "failed" } },
            { ok: true, id: 73, createdAt: "2026-10-30T10:00:00Z", attachments: [stored] }
        ]);

        expect(await sender.send(channel, "", undefined, undefined, undefined, [staged])).toBe(false);
        expect(await sender.retryAll(["local-1"])).toBe(true);

        expect(sent).toEqual([{ p_gif: "signed.token" }, { p_gif: "signed.token" }]);
    });

    test("a GIF the platform will not take is refused for good, with no Try again", async () => {
        const { sender } = await gifSetup([{ ok: false, error: { code: "rpc.bad_gif", severity: "failed", text: "That GIF can't be sent. Search again." } }]);

        await sender.send(channel, "", undefined, undefined, undefined, [staged]);

        const [row] = sender.pending(channel);
        expect(row.status).toBe("failed");
        expect(row.refusal?.code).toBe("rpc.bad_gif");
    });

    test("a GIF whose token ran out is handed back once, with the text it was sent with and the word to pick again", async () => {
        const onHandBack = jest.fn();
        const { sender } = await gifSetup([{ ok: false, error: { code: "rpc.bad_gif", severity: "failed", text: "That GIF can't be sent. Search again." } }], undefined, onHandBack);

        await sender.send(channel, "yay", undefined, undefined, undefined, [staged]);

        expect(onHandBack).toHaveBeenCalledTimes(1);
        expect(onHandBack.mock.calls[0][0]).toMatchObject({ channelId: channel, body: "yay", errorCode: "rpc.bad_gif" });
        expect(onHandBack.mock.calls[0][1]).toBe("That GIF expired. Pick it again to send it.");
    });

    test("other refusals of a GIF are not handed back", async () => {
        const onHandBack = jest.fn();
        const { sender } = await gifSetup([{ ok: false, error: { code: "rpc.gifs_off", severity: "failed" } }], undefined, onHandBack);

        await sender.send(channel, "yay", undefined, undefined, undefined, [staged]);

        expect(onHandBack).not.toHaveBeenCalled();
    });

    test("a GIF sent with a word chat does not allow is not handed back, since the hand-back cannot give the GIF back", async () => {
        const onHandBack = jest.fn();
        const sentence = "This message has a word that isn't allowed in chat.";
        const { sender } = await gifSetup([{ ok: false, error: { code: "rpc.word_not_allowed", severity: "failed", text: sentence } }], undefined, onHandBack);

        await sender.send(channel, "listed", undefined, undefined, undefined, [staged]);

        expect(onHandBack).not.toHaveBeenCalled();
        const [row] = sender.pending(channel);
        expect(row).toMatchObject({ status: "failed", refusal: { code: "rpc.word_not_allowed" }, attachments: [staged] });
        expect(row.reason).toEqual({ alone: sentence, besideRetry: sentence, canRetry: false });
    });

    test("a church that turned GIFs off says so once, so the button goes at once", async () => {
        const onGifsOff = jest.fn();
        const { sender } = await gifSetup([{ ok: false, error: { code: "rpc.gifs_off", severity: "failed", text: "GIFs are turned off in this church's chat." } }], onGifsOff);

        await sender.send(channel, "", undefined, undefined, undefined, [staged]);

        expect(onGifsOff).toHaveBeenCalledTimes(1);
        expect(sender.pending(channel)[0].refusal?.code).toBe("rpc.gifs_off");
    });
});

// New message names the people it wrote to. Until the platform has taken that row, what the person
// writes after it in the conversation is for the same people, who may no longer be alone there.
describe("a row written after one that names its people", () => {
    const ben = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Ben", last_name: "Okafor", avatar_url: null };
    const lost: SendResult = { ok: false, error: { code: "rpc.transport", severity: "failed" } };
    const changed: SendResult = { ok: false, error: { code: "rpc.people_changed", severity: "permission", text: "Changed." } };
    const stored = (id: number): SendResult => ({ ok: true, id, createdAt: "2026-10-30T10:00:00Z" });
    const photo: AttachmentItem = { id: "d0000000-0000-4000-8000-000000000001", key: "t/d1", kind: "image", name: "p.jpg", size: 900, type: "image/jpeg", width: 400, height: 300 };

    /** A sender whose first row, "One", names Ben, and what it was asked to send. */
    async function named(answers: Array<SendResult | Deferred<SendResult>>, extra: Partial<SenderDependencies> = {}): Promise<{ sender: ReturnType<typeof createSender>, asked: unknown[][], back: string[], first: Promise<boolean> }> {
        const asked: unknown[][] = [];
        const back: string[] = [];
        const { sender } = await setup([], {
            send: async (_channel, body, _key, _reply, _quote, _files, _kind, people) => {
                asked.push([body, people]);
                const answer = answers.shift() as SendResult | Deferred<SendResult>;
                return "promise" in answer ? await answer.promise : answer;
            },
            onHandBack: row => {
                back.push(row.body);
                sender.discard(row.localId);
            },
            ...extra
        });
        const first = sender.send(channel, "One", { localId: "one", isLast: true, people: [ben] });
        return { sender, asked, back, first };
    }

    test("names them too while that one is unsent, and all come back in the order written, each once", async () => {
        const { sender, asked, back, first } = await named([lost, lost, lost, changed, changed, changed]);
        await first;
        await sender.send(channel, "Two");
        await sender.send(channel, "Three");

        await sender.retryAll(sender.pending(channel).map(row => row.localId));

        expect(asked.map(([, people]) => people)).toEqual(Array(6).fill([ben]));
        expect(back).toEqual(["One", "Two", "Three"]);
        expect(sender.pending(channel)).toEqual([]);
    });

    test("waits its turn behind one still on its way, so refusals come back in order", async () => {
        const answer = deferred<SendResult>();
        const { sender, asked, back, first } = await named([answer, changed, changed]);
        const later = [sender.send(channel, "Two"), sender.send(channel, "Three")];
        await Promise.resolve();
        expect(asked).toEqual([["One", [ben]]]);

        answer.resolve(changed);
        await Promise.all([first, ...later]);

        expect(asked).toEqual([["One", [ben]], ["Two", [ben]], ["Three", [ben]]]);
        expect(back).toEqual(["One", "Two", "Three"]);
    });

    test("names nobody once that one is accepted, though a row already waiting keeps its names", async () => {
        const answer = deferred<SendResult>();
        const { sender, asked, first } = await named([answer, stored(2), stored(3)]);
        const waiting = sender.send(channel, "Two");
        answer.resolve(stored(1));
        await Promise.all([first, waiting]);

        await sender.send(channel, "Three");

        expect(asked).toEqual([["One", [ben]], ["Two", [ben]], ["Three", undefined]]);
    });

    // The row is on the device, so a send from another tab of the same person asks there.
    test.each(["in its conversation", "in a thread of it"])("names them too when it is sent from another tab, %s", async where => {
        const held = new Map<string, string>();
        const storage: DraftStorage = {
            get length() { return held.size; },
            key: index => Array.from(held.keys())[index] ?? null,
            getItem: key => held.get(key) ?? null,
            setItem: (key, value) => void held.set(key, value),
            removeItem: key => void held.delete(key)
        };
        const page = (): Drafts => createDrafts({ storage, tenantId: "tenant", personAliasGuid: me, signInMark: () => ({ owner: me, kept: true }) });
        const asked: unknown[] = [];
        const other = await setup([], { drafts: page(), newLocalId, send: async (...args) => {
            asked.push(args[7]);
            return stored(2);
        } });
        expect(other.sender.peopleFor(channel)).toBeUndefined();
        const { sender } = await setup([lost], { drafts: page() });
        await sender.send(channel, "One", { localId: "b0000000-0000-4000-8000-000000000001", isLast: true, people: [ben] });

        // what a time is asked for with, which cannot name people
        expect(other.sender.peopleFor(channel)).toEqual([ben]);
        await other.sender.send(channel, "Two", undefined, where === "in a thread of it" ? { parentId: 7, isShownInChannel: false } : undefined);

        expect(asked).toEqual([[ben]]);
    });

    test("names nobody in another conversation", async () => {
        const { sender, asked, first } = await named([lost, stored(2)]);
        await first;

        await sender.send("c0000002-0000-4000-8000-000000000000", "Two");

        expect(asked[1]).toEqual(["Two", undefined]);
    });

    test.each([
        ["a photo", (s: ReturnType<typeof createSender>) => s.send(channel, "Two", undefined, undefined, undefined, [photo])],
        ["a quote", (s: ReturnType<typeof createSender>) => s.send(channel, "Two", undefined, undefined, 7)],
        ["a thread reply", (s: ReturnType<typeof createSender>) => s.send(channel, "Two", undefined, { parentId: 7, isShownInChannel: false })]
    ])("refused with %s, it stays as a row that says why and is never tried again, while the words around it come back", async (_kind, send) => {
        const { sender, asked, back, first } = await named([lost, lost, lost, changed, changed, changed]);
        await first;
        await send(sender);
        await sender.send(channel, "Three");
        await sender.retryAll(sender.pending(channel).map(row => row.localId));

        expect(back).toEqual(["One", "Three"]);
        const [kept, ...rest] = sender.pending(channel);
        expect(rest).toEqual([]);
        expect(kept).toMatchObject({ body: "Two", status: "failed", people: [ben], refusal: { code: "rpc.people_changed" }, reason: { alone: "Changed." } });

        expect(await sender.retryAll([kept.localId])).toBe(false);
        expect(asked).toHaveLength(6);
        sender.discard(kept.localId);
        expect(sender.pending(channel)).toEqual([]);
    });

    test("keeps all it was sent with beside the names", async () => {
        const send = jest.fn(async (): Promise<SendResult> => lost);
        const { sender, first } = await named([], { send });
        await first;

        await sender.send(channel, "Two", undefined, { parentId: 7, isShownInChannel: true }, 9, [photo]);

        expect(send).toHaveBeenLastCalledWith(channel, "Two", "local-1", { parentId: 7, isShownInChannel: true }, 9, [photo], undefined, [ben]);
    });
});

// The same words can only meet the same list again, so a message with a word chat does not allow
// is refused for good: it stays where it rose as a failed row with the server's sentence, to be
// deleted, with or without files, as every other refusal for good is. Being slowed after such
// refusals passes once the minute is up, so it stays a row to try again.
describe("a send with a word chat does not allow", () => {
    const sentence = "This message has a word that isn't allowed in chat.";
    const wordRefused: SendResult = { ok: false, error: { code: "rpc.word_not_allowed", severity: "failed", text: sentence } };
    const photo: AttachmentItem = { id: "d0000000-0000-4000-8000-000000000001", key: "t/d1", kind: "image", name: "p.jpg", size: 900, type: "image/jpeg", width: 400, height: 300 };

    test("a text message stays a failed row that can only be deleted, with the server's sentence, and is told once as a failure", async () => {
        const onHandBack = jest.fn();
        const { sender } = await setup([wordRefused], { onHandBack });

        await sender.send(channel, "a listed word");

        expect(onHandBack).not.toHaveBeenCalled();
        const [row] = sender.pending(channel);
        expect(row).toMatchObject({ status: "failed", body: "a listed word", refusal: { code: "rpc.word_not_allowed" } });
        expect(row.reason).toEqual({ alone: sentence, besideRetry: sentence, canRetry: false });
        expect(sendFailure(sender.pending(channel))).toEqual({ count: 0, reason: null, canRetry: false, localIds: [row.localId] });
        expect(sender.lastFailure()).toEqual({ localId: row.localId, count: 1, reason: sentence, isRefused: true });
    });

    test("a message with files stays a failed row that can only be deleted, with the server's sentence", async () => {
        const onHandBack = jest.fn();
        const { sender } = await setup([wordRefused], { onHandBack });

        await sender.send(channel, "a listed word", undefined, undefined, undefined, [photo]);

        expect(onHandBack).not.toHaveBeenCalled();
        const [row] = sender.pending(channel);
        expect(row).toMatchObject({ status: "failed", refusal: { code: "rpc.word_not_allowed" }, attachments: [photo] });
        expect(row.reason).toEqual({ alone: sentence, besideRetry: sentence, canRetry: false });
        expect(sendFailure(sender.pending(channel))).toEqual({ count: 0, reason: null, canRetry: false, localIds: [row.localId] });
    });

    test("being slowed after such refusals stays a failed row with Try again, and is never handed back", async () => {
        const onHandBack = jest.fn();
        const slowed: SendResult = { ok: false, error: { code: "rpc.rate_limited", severity: "failed", text: "You're sending messages too quickly. Wait a moment and try again." } };
        const { sender, sent } = await setup([slowed, { ok: true, id: 90, createdAt: "2026-12-02T10:00:00Z" }], { onHandBack });

        await sender.send(channel, "a listed word");

        expect(onHandBack).not.toHaveBeenCalled();
        const [row] = sender.pending(channel);
        expect(row.status).toBe("failed");
        expect(row.refusal).toBeUndefined();
        expect(row.reason).toMatchObject({ besideRetry: "You're sending messages too quickly.", canRetry: true });
        expect(await sender.retryAll([row.localId])).toBe(true);
        expect(sent).toEqual(["a listed word", "a listed word"]);
    });
});

// A refusal is worded for the kind of room it was met in, and one that closes a room is told to
// the shell so the composer locks at once; both are the sender's to say, at the moment it ends
// a row, since only then is the refusal in hand.
describe("a send refused in a room of a kind", () => {
    const channelWords = "You're not a member of this channel.";
    const refused = (code: string, text = channelWords): SendResult => ({ ok: false, error: { code, severity: "permission", text } });

    test.each(["person", "group"] as const)("a refusal in a %s conversation says conversation on the row and in its news", async roomKind => {
        const { sender } = await setup([refused("authz.not_member")], { roomKind: () => roomKind });

        await sender.send(channel, "hello");

        const [row] = sender.pending(channel);
        expect(row.refusal).toMatchObject({ code: "authz.not_member", roomKind });
        expect(row.reason).toEqual({ alone: "You're not in this conversation.", besideRetry: "You're not in this conversation.", canRetry: false });
        expect(sender.lastFailure()).toMatchObject({ reason: "You're not in this conversation.", isRefused: true });
    });

    test("a forward refused because nobody there can be written to is told in the server's sentence, and its row in the neutral one", async () => {
        const sentence = "This person isn't available in chat.";
        const { sender } = await setup([refused("authz.dm_unavailable", sentence)], { roomKind: () => "person" });

        const answer = await sender.sendForward(channel, "", 7, {
            kind: "forward",
            quoted: { id: 7, person_alias_guid: null, body: "Meet by the willow", created_at: "2026-12-07T09:00:00Z" }
        });

        expect(answer).toMatchObject({ ok: false, text: sentence });
        expect(sender.pending(channel)[0].reason?.alone).toBe("You can't send messages here.");
    });

    test("a refusal in a channel, or in a room of no known kind, keeps the server's words", async () => {
        const inChannel = await setup([refused("authz.not_member")], { roomKind: () => "channel" });
        await inChannel.sender.send(channel, "hello");
        expect(inChannel.sender.pending(channel)[0].reason?.alone).toBe(channelWords);

        const unknown = await setup([refused("authz.not_member")], { roomKind: () => null });
        await unknown.sender.send(channel, "hello");
        expect(unknown.sender.pending(channel)[0].reason?.alone).toBe(channelWords);

        const unasked = await setup([refused("authz.not_member")]);
        await unasked.sender.send(channel, "hello");
        expect(unasked.sender.pending(channel)[0].reason?.alone).toBe(channelWords);
    });

    test("a refusal that closes the room is told to the shell with the room, once, and the row stays final", async () => {
        const told: Array<[string, string]> = [];
        const { sender, sent } = await setup([refused("authz.dm_unavailable", "This person can't be messaged.")], {
            roomKind: () => "person",
            onRoomRefused: (channelId, error) => told.push([channelId, error.code])
        });

        await sender.send(channel, "hello");

        expect(told).toEqual([[channel, "authz.dm_unavailable"]]);
        expect(sender.pending(channel)[0]).toMatchObject({ status: "failed", refusal: { code: "authz.dm_unavailable" } });
        expect(await sender.retryAll(["local-1"])).toBe(false);
        expect(sent).toHaveLength(1);
    });

    test("any other refusal, not a member among them, leaves the room as it was", async () => {
        const told: string[] = [];
        for (const code of ["authz.not_member", "authz.no_mention_all_right", "rpc.bad_body", "rpc.rate_limited"]) {
            const { sender } = await setup([refused(code)], { onRoomRefused: (_c, error) => told.push(error.code) });
            await sender.send(channel, "hello");
        }

        expect(told).toEqual([]);
    });
});

// What the person's send already knows when its row goes up: the message it quotes and the chips
// picked into it. The row draws both at once, and the confirmed copy keeps the quote, so nothing
// changes when the platform answers.
describe("a send's row carries what it was sent with", () => {
    const anna = "a0000002-0000-4000-8000-000000000000";
    const original: TimelineMessage = {
        id: 40,
        person_alias_guid: anna,
        sender_nick_name: "Anna",
        sender_last_name: "Avery",
        sender_avatar_url: null,
        message_type: "text",
        body: "Who is coming?",
        pieces: null,
        attachments: null,
        created_at: "2026-10-15T09:00:00Z",
        reactions: [{ code: "tada", count: 1, reacted: false }] as unknown as TimelineMessage["reactions"]
    };

    function sendQuoting(sender: ReturnType<typeof createSender>, body: string, quotedMessageId: number): Promise<boolean> {
        return sender.send(channel, body, undefined, undefined, quotedMessageId);
    }

    // Forwarding to several conversations takes a while, and each row is put up from the one frozen copy.
    test("a quote carried from another room is withheld from a row put up after its author was blocked", async () => {
        const { sender } = await setup([deferred<SendResult>()], { mask: m => m.person_alias_guid === anna ? blockedCopy(m) : m });

        void sender.sendForward(channel, "For you", 40, { kind: "forward", quoted: quotePreview(original) });

        expect(sender.pending(channel)[0].quoted).toMatchObject({ blocked: true, body: null, sender_nick_name: null });
    });

    test("a quoted send's row carries the quote at once, and its confirmed copy keeps it", async () => {
        const answer = deferred<SendResult>();
        const { sender, timelines } = await setup([answer], { quoteTaken: () => original });

        const sending = sendQuoting(sender, "count me in", 40);

        expect(sender.pending(channel)[0].quoted).toEqual({
            id: 40,
            person_alias_guid: anna,
            sender_nick_name: "Anna",
            sender_last_name: "Avery",
            sender_avatar_url: null,
            body: "Who is coming?",
            pieces: null,
            attachments: null,
            created_at: "2026-10-15T09:00:00Z"
        });

        answer.resolve({ ok: true, id: 72, createdAt: "2026-10-15T10:02:00Z" });
        await sending;

        expect(timelines.state(channel).messages[0].quoted?.body).toBe("Who is coming?");
    });

    test.each(["deleted", "hidden"])("a failed send follows the original %s while its answer was pending", async change => {
        const answer = deferred<SendResult>();
        const { sender, timelines } = await setup([answer], { quoteTaken: () => timelines.state(channel).messages[0] });
        timelines.applyEvent(channel, "message.created", { ...original });
        const sending = sendQuoting(sender, "count me in", original.id);
        const preview = computed(() => sender.pending(channel)[0].quoted);
        expect(preview.value?.body).toBe(original.body);

        const withdrawal = change === "deleted" ? { deleted_at: "2026-10-15T10:01:00Z" } : { visibility: "hidden" };
        timelines.applyEvent(channel, change === "deleted" ? "message.deleted" : "message.visibility", {
            id: original.id, channel_id: channel, state: change, ...withdrawal
        });
        expect(timelines.state(channel).messages[0]).toMatchObject({ ...withdrawal, body: null });
        answer.resolve({ ok: false, error: { code: "rpc.bad_quote", severity: "failed" } });
        expect(await sending).toBe(false);

        expect(sender.pending(channel)[0]).toMatchObject({ status: "failed", body: "count me in", quotedMessageId: original.id });
        expect(preview.value).toMatchObject({ ...withdrawal, body: null, pieces: null, attachments: null });
    });

    test("a quote taken for another message is not carried", async () => {
        const { sender } = await setup([deferred<SendResult>()], { quoteTaken: () => original });

        void sendQuoting(sender, "count me in", 41);

        expect(sender.pending(channel)[0].quoted).toBeUndefined();
    });

    test("a send's row carries the chips picked into it", async () => {
        const chip = { type: "mention", text: "@Anna Avery", person_alias_guid: anna };
        const { sender } = await setup([deferred<SendResult>()], { mentionsTyped: () => [chip] });

        void sender.send(channel, `hi <@${anna}>`);

        expect(sender.pending(channel)[0].mentions).toEqual([chip]);
    });
});
