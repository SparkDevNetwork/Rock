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
// A first message, whatever happens to it. New message, the drafts and the sender are the real ones,
// put together as the shell puts them, over a device two tabs share and a platform that posts a key
// once. Every cell ends the same way: each message was posted once or is still held once, never
// both and never neither, and nothing the person deleted is held.
import { createDirectMessages, DirectMessages, DoorResult, PersonRow } from "../../../../../src/Communication/Chat/ChatShell/composables/useDirectMessage.partial";
import { createDrafts, Drafts, DraftStorage } from "../../../../../src/Communication/Chat/ChatShell/composables/useDrafts.partial";
import { quoteKey } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { createSender, newLocalId, Sender, SendResult } from "../../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { MessageRevisions } from "../../../../../src/Communication/Chat/ChatShell/revisions.partial";

const me = "a0000001-0000-4000-8000-000000000000";
const ann: PersonRow = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Ann", last_name: "Lee", avatar_url: null };
const bob: PersonRow = { person_alias_guid: "a0000003-0000-4000-8000-000000000000", nick_name: "Bob", last_name: "Ray", avatar_url: null };
const words = "See you at six";
const changed = "See you at seven";
const unreachable: SendResult = { ok: false, error: { code: "rpc.transport", severity: "failed" } };

type Post = { key: string, room: string, body: string };
type Tab = { dm: DirectMessages, drafts: Drafts, sender: Sender, stop: () => void };

/** How the first ask and the first post answer. Rock may answer in time, say the conversation is still coming, refuse, or never answer. */
type Answers = { rock: "ok" | "pending" | "refused" | "lost", post: "ok" | "lost" | "failed", areReadsLost?: boolean, isFull?: boolean, refusal?: string };

function gate(): { opened: Promise<void>, open: () => void } {
    let open!: () => void;
    return { opened: new Promise<void>(resolve => open = resolve), open: () => open() };
}

async function settle(turns = 100): Promise<void> {
    for (let turn = 0; turn < turns; turn++) {
        await Promise.resolve();
    }
}

/** The device, the platform and Rock, with the first ask and the first post held until the test lets them go. */
function world(answers: Answers, stored: Record<string, string> = {}, posted: Post[] = [], rooms: Record<string, string> = {}) {
    const listeners = new Map<Tab["stop"], (event: unknown) => void>();
    const asking = gate();
    const posting = gate();
    let asks = 0;
    let sends = 0;

    /** What a reload finds after each write to the device. */
    const instants: Array<{ stored: Record<string, string>, posted: Post[], rooms: Record<string, string> }> = [];

    const roomOf = (people: string[]): string => [...people].sort().join().replace(/a(000000\d)[^,]*,?/g, "$1");
    const idOf = (people: string[]): string => `c${roomOf(people).slice(-7)}-0000-4000-8000-00000000000${people.length}`;

    function tab(): Tab {
        let hear: ((event: unknown) => void) | null = null;
        const stop = (): void => {
            dm.stop();
            sender.stop();
            listeners.delete(stop);
        };
        function write(key: string, value: string | null): void {
            if (value === null) {
                delete stored[key];
            }
            else {
                stored[key] = value;
            }
            instants.push({ stored: { ...stored }, posted: [...posted], rooms: { ...rooms } });
            // The browser tells the other tabs a turn later.
            for (const [owner, listener] of listeners) {
                if (owner !== stop) {
                    void Promise.resolve().then(() => listener({ key, newValue: value }));
                }
            }
        }
        const storage: DraftStorage = {
            get length() {
                return Object.keys(stored).length;
            },
            key: index => Object.keys(stored)[index] ?? null,
            getItem: key => stored[key] ?? null,
            setItem: (key, value) => {
                if (answers.isFull) {
                    throw new Error("Full");
                }
                write(key, value);
            },
            removeItem: key => key in stored && write(key, null)
        };
        const drafts = createDrafts({
            storage, tenantId: "church", personAliasGuid: me, signInMark: () => ({ owner: me, kept: true }),
            window: { addEventListener: (type, listener) => void (type === "storage" && (hear = listener)), removeEventListener: () => undefined }
        });
        listeners.set(stop, event => hear?.(event));

        const sender: Sender = createSender({
            drafts,
            send: async (room, body, key): Promise<SendResult> => {
                const isFirst = sends++ === 0;
                if (answers.refusal) {
                    return { ok: false, error: { code: answers.refusal, severity: "failed" } };
                }
                if (!isFirst || answers.post !== "failed") {
                    if (!posted.some(post => post.key === key)) {
                        posted.push({ key: key as string, room, body });
                    }
                }
                if (isFirst) {
                    await posting.opened;
                }
                return isFirst && answers.post !== "ok" ? unreachable : { ok: true, id: posted.findIndex(post => post.key === key) + 1, createdAt: "2026-12-21T00:00:00Z" };
            },
            timelines: { upsert: () => undefined, copies: () => [], revisions: new MessageRevisions() } as never,
            mask: platformMask,
            personAliasGuid: me,
            newLocalId,
            motion: { sent: () => undefined }
        });

        /** A page of the conversation, every message under its key. */
        const read = (room: string): void => answers.areReadsLost ? undefined : posted.forEach((post, index) => post.room === room && sender.landed({ id: index + 1, client_key: post.key }));
        const dm = createDirectMessages({
            drafts,
            mask: platformMask,
            revisions: new MessageRevisions(),
            search: async () => ({ ok: true, people: [] }),
            findConversation: async people => ({ ok: true, channelId: rooms[roomOf(people)] ?? null }),
            startConversation: async (people): Promise<DoorResult> => {
                const isFirst = asks++ === 0;
                if (isFirst) {
                    await asking.opened;
                    if (answers.rock === "lost") {
                        throw new TypeError("Failed to fetch");
                    }
                    if (answers.rock === "refused") {
                        return { code: "door.unavailable", channelGuid: null, isPending: false, message: "Try again.", personAliasGuid: null };
                    }
                }
                rooms[roomOf(people)] = idOf(people);
                return { code: "ok", channelGuid: idOf(people), isPending: isFirst && answers.rock === "pending", message: null, personAliasGuid: null };
            },
            readConversation: async () => true,
            // Opening a conversation closes New message, as the shell's opener does.
            openChannel: async room => {
                dm.close();
                read(room);
                return true;
            },
            recentMessages: async room => {
                read(room);
                return [];
            },
            send: sender.send,
            hasQueued: sender.hasQueued,
            post: sender.sendPrepared,
            limits: () => ({ dm_max_others: 8 }),
            sleep: () => settle(5),
            holdText: (room, text) => drafts.append(quoteKey(room), text)
        });
        return { dm, drafts, sender, stop };
    }

    return { tab, asking, posting, posted, rooms, stored, instants, idOf };
}

async function write(tab: Tab, people: PersonRow[]): Promise<void> {
    tab.dm.begin(people);
    await settle();
}

const actions = ["does nothing", "sends again", "deletes", "changes the words", "adds a person"] as const;
type Action = typeof actions[number];

/** The words New message shows: in its box, or on the first message's row when it was not sent. */
function shownIn({ dm }: Tab): string {
    const message = dm.draft?.message;
    return message?.status === "failed" ? message.body : dm.boxText;
}

/** What the person does with the message as this tab shows it: in New message, or not sent in its conversation. */
async function act(tab: Tab, room: string, action: Action): Promise<void> {
    if (action === "does nothing") {
        return;
    }
    const row = tab.sender.pending(room).find(one => one.status === "failed");
    if (row && action === "sends again") {
        void tab.sender.retryAll([row.localId]);
        return;
    }
    if (row) {
        tab.sender.discard(row.localId);
    }
    if (tab.dm.chosen.length === 0) {
        await write(tab, [ann]);
    }
    const hadWords = shownIn(tab) !== "" || !!row;
    if (action === "deletes") {
        tab.dm.edit("");
    }
    else if (action === "changes the words") {
        tab.dm.edit(changed);
        void tab.dm.sendFirst(changed);
    }
    else if (action === "adds a person" && hadWords) {
        if (row) {
            tab.dm.edit(words);
        }
        tab.dm.choose(bob);
        await settle();
        void tab.dm.sendFirst(tab.dm.boxText);
    }
    else if (shownIn(tab)) {
        void tab.dm.sendFirst(shownIn(tab));
    }
}

/** How often a page loaded now holds these words for these people, once it has read their conversation. */
async function heldBy(w: ReturnType<typeof world>, people: PersonRow[], body: string): Promise<number> {
    const tab = w.tab();
    await write(tab, people);
    const room = w.idOf(people.map(person => person.person_alias_guid));
    const texts = [tab.dm.boxText, tab.drafts.of(quoteKey(room)).text, ...tab.sender.pending(room).map(row => row.body)];
    tab.stop();
    return texts.join("\n").split(body).length - 1;
}

const postedTo = (w: ReturnType<typeof world>, people: PersonRow[], body: string): number =>
    w.posted.filter(post => post.room === w.idOf(people.map(person => person.person_alias_guid)) && post.body === body).length;

const outcomes: Array<[string, Answers]> = [
    ["answers in time", { rock: "ok", post: "ok" }],
    ["comes late", { rock: "pending", post: "ok" }],
    ["is refused", { rock: "refused", post: "ok" }],
    ["never comes", { rock: "lost", post: "ok" }],
    ["is lost after it was posted", { rock: "ok", post: "lost" }],
    ["is lost after it was posted late", { rock: "pending", post: "lost" }],
    ["is that it was not posted", { rock: "ok", post: "failed" }]
];
const places = ["on the same page, once it is over", "after a reload", "in another tab"] as const;

describe.each(outcomes)("a first message whose answer %s", (_name, answers) => {
    describe.each(places)("%s", place => {
        describe.each(["asked of Rock", "being posted"] as const)("while it is %s", stage => {
            test.each(actions)("the person %s", async action => {
                const w = world(answers);
                const first = w.tab();
                await write(first, [ann]);
                first.dm.edit(words);
                void first.dm.sendFirst(words);
                await settle();
                const reachRoom = async (): Promise<void> => {
                    w.asking.open();
                    await settle();
                };
                if (stage === "being posted") {
                    await reachRoom();
                }
                const hadLeft = w.posted.length > 0 || (stage === "being posted" && answers.post === "failed");

                const room = w.idOf([ann.person_alias_guid]);
                let actor = first;
                if (place === "on the same page, once it is over") {
                    await reachRoom();
                    w.posting.open();
                    await settle();
                }
                else {
                    if (place === "after a reload") {
                        first.stop();
                    }
                    actor = w.tab();
                    await write(actor, [ann]);
                }
                await act(actor, room, action);
                await settle();
                await reachRoom();
                w.posting.open();
                await settle();

                const isOver = place === "on the same page, once it is over";
                const mayHavePosted = hadLeft || isOver ? 1 : 0;
                const once = postedTo(w, [ann], words) + await heldBy(w, [ann], words);
                if (action === "does nothing" || action === "sends again") {
                    expect(once).toBe(1);
                }
                else {
                    expect(await heldBy(w, [ann], words)).toBe(0);
                    expect(once).toBeLessThanOrEqual(mayHavePosted);
                }
                if (action === "changes the words") {
                    expect(postedTo(w, [ann], changed) + await heldBy(w, [ann], changed)).toBe(1);
                }
                if (action === "adds a person") {
                    const both = postedTo(w, [ann, bob], words) + await heldBy(w, [ann, bob], words);
                    expect(both + once).toBeGreaterThanOrEqual(1);
                    expect(both).toBeLessThanOrEqual(1);
                }
            });
        });
    });

    test("a page loaded after any one write to the device holds it once, or finds it posted", async () => {
        const w = world(answers);
        const tab = w.tab();
        await write(tab, [ann]);
        tab.dm.edit(words);
        void tab.dm.sendFirst(words);
        await settle();
        w.asking.open();
        await settle();
        w.posting.open();
        await settle();
        const all = [...w.instants];
        expect(all.length).toBeGreaterThan(answers.rock === "ok" || answers.rock === "pending" ? 1 : 0);
        for (const instant of all) {
            const later = world({ rock: "ok", post: "ok" }, { ...instant.stored }, [...instant.posted], { ...instant.rooms });
            expect(postedTo(later, [ann], words) + await heldBy(later, [ann], words)).toBe(1);
        }
    });
});

// Then only its key can say it was posted.
describe.each(["ok", "pending"] as const)("a first message posted with its answer lost, which no read shows, Rock answering %s", rock => {
    async function reopened(): Promise<{ w: ReturnType<typeof world>, tab: Tab, room: string }> {
        const w = world({ rock, post: "lost", areReadsLost: true });
        w.asking.open();
        const first = w.tab();
        await write(first, [ann]);
        void first.dm.sendFirst(words);
        await settle();
        expect(w.posted).toHaveLength(1);
        first.stop();
        return { w, tab: w.tab(), room: w.idOf([ann.person_alias_guid]) };
    }

    test("posts once when it is sent again, from wherever it is held", async () => {
        const { w, tab, room } = await reopened();
        await act(tab, room, "sends again");
        await settle();
        expect(w.posted).toHaveLength(1);
        expect(tab.sender.pending(room)).toEqual([]);
        expect(tab.dm.boxText).toBe("");
    });

    test("never goes in the conversation's box, whose sends make new keys", async () => {
        const { tab, room } = await reopened();
        await tab.dm.conversationShown(room, [ann], 1);
        tab.dm.handOver(room, [ann]);
        expect(tab.drafts.of(quoteKey(room)).text).toBe("");
    });

    test("taken to other people is a message of its own", async () => {
        const { w, tab, room } = await reopened();
        await act(tab, room, "adds a person");
        await settle();
        expect(postedTo(w, [ann, bob], words)).toBe(1);
    });
});

// The page ends with chat, so only the device still holds the words.
describe.each(["rpc.chat_off", "rpc.chat_ended"])("a first message refused as %s", refusal => {
    test.each([["with its people on screen", false], ["after the person left it", true]])("is held for the next page, %s", async (_name, hasLeft) => {
        const w = world({ rock: "ok", post: "ok", refusal });
        const tab = w.tab();
        await write(tab, [ann]);
        tab.dm.edit(words);
        void tab.dm.sendFirst(words);
        await settle();
        if (hasLeft) {
            tab.dm.close();
        }
        w.asking.open();
        await settle();
        tab.stop();
        expect(w.posted).toEqual([]);
        expect(await heldBy(w, [ann], words)).toBe(1);
    });
});

test.each(["ok", "refused"] as const)("on a device that takes nothing more, one Rock answers %s is posted once or still in the box", async rock => {
    const w = world({ rock, post: "ok", isFull: true });
    w.asking.open();
    w.posting.open();
    const tab = w.tab();
    await write(tab, [ann]);
    void tab.dm.sendFirst(words);
    await settle();
    await write(tab, [ann]);
    expect([w.posted.length, tab.dm.boxText]).toEqual(rock === "ok" ? [1, ""] : [0, words]);
});

test("the key comes back with the words and the people it was for, and only with both", async () => {
    const w = world({ rock: "ok", post: "lost" });
    w.posting.open();
    const first = w.tab();
    await write(first, [ann]);
    void first.dm.sendFirst(words);
    await settle();
    first.stop();
    const tab = w.tab();
    await write(tab, [ann]);
    tab.dm.choose(bob);
    tab.dm.unchoose(bob.person_alias_guid);
    tab.dm.edit(changed);
    tab.dm.edit(words);
    await tab.dm.sendFirst(words);
    w.asking.open();
    await settle();
    expect(postedTo(w, [ann], words) + await heldBy(w, [ann], words)).toBe(1);
});

test("nothing more is sent to the same people until the first is over, and what they are writing elsewhere waits", async () => {
    const w = world({ rock: "ok", post: "ok" });
    const tab = w.tab();
    await write(tab, [ann]);
    void tab.dm.sendFirst(words);
    await settle();
    await write(tab, [ann]);
    expect(tab.dm.draft).toMatchObject({ body: words, status: "starting", phase: "asking" });
    expect(await tab.dm.sendFirst(changed)).toBe(false);
    // Words brought here from somebody else wait behind it, and go to the conversation with it.
    await write(tab, [ann, bob]);
    tab.dm.edit(changed);
    tab.dm.unchoose(bob.person_alias_guid);
    await settle();
    w.asking.open();
    w.posting.open();
    await settle();
    expect(w.posted.map(post => post.body)).toEqual([words]);
    expect(await heldBy(w, [ann], changed)).toBe(1);
});

test.each(["another person is added", "their conversation opens"])("words just edited are on the device after every write as %s", async move => {
    const w = world({ rock: "ok", post: "ok" });
    const tab = w.tab();
    await write(tab, [ann]);
    tab.dm.edit(words);
    tab.drafts.flush();
    tab.dm.edit(changed);
    const before = w.instants.length;
    if (move === "another person is added") {
        tab.dm.choose(bob);
    }
    else {
        tab.dm.handOver(w.idOf([ann.person_alias_guid]), [ann]);
    }
    tab.drafts.flush();
    const texts = w.instants.slice(before).map(instant => Object.values(instant.stored).join());
    expect(texts.length).toBeGreaterThan(1);
    texts.forEach(text => expect(text).toContain(changed));
    expect(texts[texts.length - 1].split(changed)).toHaveLength(2);
});

test("a late retry to one person leaves the same words typed to another", async () => {
    const w = world({ rock: "lost", post: "ok" });
    w.asking.open();
    const tab = w.tab();
    await write(tab, [ann]);
    await tab.dm.sendFirst(words);
    expect(shownIn(tab)).toBe(words);
    const retry = tab.dm.sendFirst(words);
    await settle();
    expect(postedTo(w, [ann], words)).toBe(1);
    await write(tab, [bob]);
    tab.dm.edit(words);
    tab.drafts.flush();
    w.posting.open();
    await retry;
    await settle();
    expect(tab.dm.draft?.people).toEqual([bob]);
    expect(tab.dm.boxText).toBe(words);
    expect(w.posted).toHaveLength(1);
    expect(await heldBy(w, [bob], words)).toBe(1);
    expect(await heldBy(w, [ann], words)).toBe(0);
});
