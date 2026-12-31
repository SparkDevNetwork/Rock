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
// The landings over the real timelines, where what a landing asks for can answer after a newer
// one: only the newest landing moves the conversation, wherever its own message is held.
import { effectScope, ref } from "vue";
import { createTimelines } from "../../../../../src/Communication/Chat/ChatShell/composables/useHistory.partial";
import { Landings, useLandings } from "../../../../../src/Communication/Chat/ChatShell/composables/useLandings.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { createMessageMotion } from "../../../../../src/Communication/Chat/ChatShell/messageMotion.partial";
import { ChatShell } from "../../../../../src/Communication/Chat/ChatShell/shell.partial";
import { HistoryPage, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const channel = "c0000001-0000-4000-8000-000000000000";
const newest = 1000;

type Fetch = { limit: number, beforeId?: number, afterId?: number };

/** A page of a room of messages 1 to `newest`, as chat_get_history pages it. */
function pageOf({ limit, beforeId, afterId }: Fetch): HistoryPage {
    const from = afterId !== undefined ? afterId + 1 : Math.max(1, (beforeId ?? newest + 1) - limit);
    const to = afterId !== undefined ? Math.min(newest, afterId + limit) : (beforeId ?? newest + 1) - 1;
    const messages = Array.from({ length: Math.max(0, to - from + 1) }, (_, i) => ({ id: from + i, message_type: "text", body: `m${from + i}`, person_alias_guid: "a", created_at: "2026-09-23T10:00:00Z" }) as TimelineMessage);
    return { messages, read_cursor: null, unread_count: 0, first_unread_id: null, has_more: afterId !== undefined ? to < newest : from > 1, rev: 1 };
}

/** The landings on a room read to its newest page, whose next pages are held while `isHeld` says so. */
async function reading(deleted: Record<number, number> = {}, thread: unknown = null): Promise<{ landings: Landings, held: Array<() => void>, holds: { isHeld: boolean }, drawn: () => number[], notices: string[], stop: () => void }> {
    const notices: string[] = [];
    const held: Array<() => void> = [];
    const holds = { isHeld: false };
    const timelines = createTimelines({
        motion: createMessageMotion(),
        mask: platformMask,
        limits: () => ({ history_page_size: 50 }),
        fetchPage: async (_channelId, asked) => {
            if (holds.isHeld) {
                await new Promise<void>(resolve => held.push(resolve));
            }
            const page = pageOf(asked);
            page.messages.filter(message => message.id in deleted).forEach(message => Object.assign(message, { body: null, deleted_at: "2026-09-23T10:05:00Z", reply_count: deleted[message.id] }));
            return page;
        }
    });
    await timelines.loadNewest(channel);

    const scope = effectScope();
    const landings = scope.run(() => useLandings({
        shell: ref({ timelines, threads: { state: { thread } }, selectChannel: async () => undefined }) as unknown as Readonly<{ value: ChatShell }> as never,
        activeChannelId: ref(channel),
        isPhone: ref(false),
        openThreadDrawer: async () => undefined,
        closeThreadDrawer: () => undefined,
        uncoverConversation: () => undefined,
        threadOpenCount: () => 0,
        showNotice: (notice: unknown) => notices.push(typeof notice === "string" ? notice : (notice as { text: string }).text)
    } as never)) as Landings;
    return { landings, held, holds, notices, drawn: () => (timelines.windowOf(channel) ?? timelines.state(channel)).messages.map(m => m.id), stop: () => scope.stop() };
}

async function settle(): Promise<void> {
    for (let i = 0; i < 20; i++) {
        await Promise.resolve();
    }
}

describe("a landing asked while an older one's pages are on their way", () => {
    test.each([
        ["a message the window drawn holds", 490],
        ["a message far from the window drawn", 700],
        ["a message the newest page holds", 990]
    ])("on %s is where the conversation stays", async (_name, second) => {
        const { landings, held, holds, drawn, stop } = await reading();
        await landings.landInConversation(channel, 500);
        expect(drawn()).toEqual(expect.arrayContaining([490, 500]));

        holds.isHeld = true;
        const first = landings.onJump(100, false);
        await settle();
        expect(held).toHaveLength(2);
        holds.isHeld = false;
        await landings.onJump(second, false);
        expect(landings.landingMessageId.value).toBe(second);
        expect(drawn()).toContain(second);

        held.forEach(answer => answer());
        await first;
        await settle();

        expect(landings.landingMessageId.value).toBe(second);
        expect(drawn()).toContain(second);
        expect(drawn()).not.toContain(100);
        stop();
    });

    test("in a thread leaves the conversation where it was", async () => {
        const { landings, held, holds, drawn, stop } = await reading();
        await landings.landInConversation(channel, 500);
        const before = drawn();
        expect(before).toEqual(expect.arrayContaining([495, 500]));

        holds.isHeld = true;
        const first = landings.onJump(100, false);
        await settle();
        expect(held).toHaveLength(2);
        await landings.landOnReply({ channelId: channel, rootId: 495, messageId: null });

        held.forEach(answer => answer());
        await first;
        await settle();

        expect(drawn()).toEqual(before);
        stop();
    });
});

// A link, a pin, an alert, a search result or a quote can still name a message its author has
// deleted since: the person is brought to where it stood and told it is gone.
describe("a landing on a deleted message", () => {
    const gone = "That message isn't available.";

    test.each([
        ["held in the newest page", 990],
        ["far back, in a window of its own", 500]
    ])("%s, stands at its place and says it is gone", async (_where, id) => {
        const { landings, notices, stop } = await reading({ [id]: 0, [id + 1]: 0 });
        await landings.landInConversation(channel, id);

        expect(landings.landingMessageId.value).toBe(id + 2);
        expect(landings.isLandingBeside.value).toBe(true);
        expect(notices).toEqual([gone]);

        await landings.landInConversation(channel, id + 3);
        expect(landings.landingMessageId.value).toBe(id + 3);
        expect(landings.isLandingBeside.value).toBe(false);
        expect(notices).toEqual([gone]);
        stop();
    });

    test("the newest of all, stands at the one before it", async () => {
        const { landings, stop } = await reading({ [newest]: 0 });
        await landings.landInConversation(channel, newest);
        expect(landings.landingMessageId.value).toBe(newest - 1);
        stop();
    });

    test("whose replies keep its line lands on the line", async () => {
        const { landings, notices, stop } = await reading({ 990: 2 });
        await landings.landInConversation(channel, 990);
        expect(landings.landingMessageId.value).toBe(990);
        expect(landings.isLandingBeside.value).toBe(false);
        expect(notices).toEqual([]);
        stop();
    });

    test("in the open thread, stands at the reply beside it and says so", async () => {
        const replies = [11, 12, 13].map(id => ({ id, parent_id: 10, deleted_at: id === 12 ? "2026-09-23T10:05:00Z" : null }));
        const { landings, notices, stop } = await reading({}, { channelId: channel, rootId: 10, replies });
        await landings.onJump(12, true);
        expect(landings.landingReplyId.value).toBe(13);
        expect(landings.isLandingBeside.value).toBe(true);
        expect(notices).toEqual([gone]);
        stop();
    });
});
