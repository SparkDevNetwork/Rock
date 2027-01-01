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
// Starting a direct message: the New message button for a person who may start one, a picker of
// up to eight people from the platform's search, the conversation those people already have or a
// draft, and the draft's first message, which is what makes Rock create the conversation.
import {
    createDirectMessages,
    DirectMessageDependencies,
    DirectMessages,
    DoorResult,
    isNewMessageShown,
    isTextKeptOnSend,
    PersonRow,
    reachLooks,
    recentPeople
} from "../../../../../src/Communication/Chat/ChatShell/composables/useDirectMessage.partial";
import { createDrafts, Drafts, peoplePlace } from "../../../../../src/Communication/Chat/ChatShell/composables/useDrafts.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { MessageRevisions } from "../../../../../src/Communication/Chat/ChatShell/revisions.partial";
import { ChatError, SidebarRow, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

function deferred<T>(): Deferred<T> {
    let resolve!: (value: T) => void;
    const promise = new Promise<T>(r => resolve = r);
    return { promise, resolve };
}

function person(n: number): PersonRow {
    return {
        person_alias_guid: `a000000${n.toString(16)}-0000-4000-8000-000000000000`,
        nick_name: `Person${n}`,
        last_name: "Picked",
        avatar_url: null
    };
}

const existing = "c0000003-0000-4000-8000-000000000000";
const created = "c0000009-0000-4000-8000-000000000000";

/** How a first message the platform has not taken yet waits before it is tried again. */
type Waiting = {
    /** Waits, so a test can say when. */
    sleep: (ms: number) => Promise<void>;

    /** The first wait and the longest. */
    retryDelay: () => { baseMs: number, capMs: number };

    /** Spreads the waits of many clients apart. */
    random: () => number;
};

/** Posts through the recorded send, told apart from it only by what a failure leaves behind. */
function postBy(dependencies: () => Pick<DirectMessageDependencies, "send">): DirectMessageDependencies["post"] {
    return async (channelId, body, localId) => await dependencies().send(channelId, body, { localId, isLast: false })
        ? { ok: true }
        : { ok: false, error: { code: "rpc.transport", severity: "failed" } };
}

/** A recorder of every call the module makes outside itself, in order. */
function setup(overrides: Partial<DirectMessageDependencies & Waiting> = {}): {
    calls: string[],
    dependencies: DirectMessageDependencies
} {
    const calls: string[] = [];
    const dependencies: DirectMessageDependencies & Partial<Waiting> = {
        mask: platformMask,
        revisions: new MessageRevisions(),
        search: async query => {
            calls.push(`search ${query}`);
            return { ok: true, people: [person(1), person(2)] };
        },
        findConversation: async people => {
            calls.push(`find ${people.length}`);
            return { ok: true, channelId: null };
        },
        startConversation: async people => {
            calls.push(`start ${people.length}`);
            return { code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null };
        },
        readConversation: async () => true,
        openChannel: channelId => {
            calls.push(`open ${channelId}`);
            return true;
        },
        send: async (channelId, body) => {
            calls.push(`send ${channelId} ${body}`);
            return true;
        },
        post: postBy(() => dependencies),
        limits: () => ({ dm_max_others: 8 }),
        ...overrides
    };

    return { calls, dependencies };
}

describe("the New message button", () => {
    test("shows only for a person who may start direct messages", () => {
        expect(isNewMessageShown({ canStartDm: true })).toBe(true);
        expect(isNewMessageShown({ canStartDm: false })).toBe(false);
    });
});

describe("the picker", () => {
    test("lists exactly the people the platform's search answers", async () => {
        const { dependencies } = setup();
        const dm = createDirectMessages(dependencies);

        expect(await dm.search("pe")).toEqual([person(1), person(2)]);
    });

    test("a search the platform refused fails with its sentence and leaves the refused strip alone", async () => {
        const { dependencies } = setup({ search: async () => ({ ok: false, error: { code: "rpc.transport", severity: "failed", text: "People could not be searched. Try again." } }) });
        const dm = createDirectMessages(dependencies);

        await expect(dm.search("pe")).rejects.toThrow("People could not be searched. Try again.");
        expect(dm.error).toBeNull();
    });

    // Said beside the list's own Try again, so the words name what failed and ask nothing more.
    test("a search that failed with no sentence of the server's says what failed in the chat's one voice", async () => {
        const { dependencies } = setup({ search: async () => ({ ok: false, error: { code: "rpc.transport", severity: "failed" } }) });
        const dm = createDirectMessages(dependencies);

        await expect(dm.search("pe")).rejects.toThrow(/^Couldn't search people\.$/);
    });

    // The failure goes with it, so the picker can tell one the whole chat's state explains.
    test("a search that failed carries its failure as the cause", async () => {
        const { dependencies } = setup({ search: async () => ({ ok: false, error: { code: "rpc.timeout", severity: "failed" } }) });
        const dm = createDirectMessages(dependencies);

        await expect(dm.search("pe")).rejects.toMatchObject({ cause: { code: "rpc.timeout", severity: "failed" } });
    });

    test("takes at most the people the platform's limits allow besides the person", () => {
        const { dependencies } = setup();
        const dm = createDirectMessages(dependencies);

        for (let n = 1; n <= 8; n++) {
            expect(dm.choose(person(n))).toBe(true);
        }

        expect(dm.choose(person(9))).toBe(false);
        expect(dm.chosen.length).toBe(8);
    });

    test("a group size of 3 from the limits takes three, and starts with no more than three", () => {
        const { dependencies } = setup({ limits: () => ({ dm_max_others: 3 }) });
        const dm = createDirectMessages(dependencies);

        for (let n = 1; n <= 3; n++) {
            expect(dm.choose(person(n))).toBe(true);
        }
        expect(dm.choose(person(4))).toBe(false);
        expect(dm.chosen.length).toBe(3);

        const fresh = createDirectMessages(dependencies);
        fresh.begin([person(1), person(2), person(3), person(4), person(5)]);
        expect(fresh.chosen.map(p => p.person_alias_guid)).toEqual([person(1), person(2), person(3)].map(p => p.person_alias_guid));
    });

    test("a person chosen twice is chosen once", () => {
        const { dependencies } = setup();
        const dm = createDirectMessages(dependencies);

        dm.choose(person(1));
        dm.choose(person(1));

        expect(dm.chosen).toEqual([person(1)]);
    });
});

describe("opening", () => {
    test("people who already have a conversation open it", async () => {
        const { calls, dependencies } = setup({
            findConversation: async people => {
                calls.push(`find ${people.length}`);
                return { ok: true, channelId: existing };
            }
        });
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));

        await dm.open();

        expect(calls).toEqual(["find 1", `open ${existing}`]);
        expect(dm.draft).toBeNull();
    });

    test("people with no conversation get a draft, and nothing is created", async () => {
        const { calls, dependencies } = setup();
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        dm.choose(person(2));

        await dm.open();

        expect(calls).toEqual(["find 2"]);
        expect(dm.draft?.people).toEqual([person(1), person(2)]);
    });
});

describe("the draft's first message", () => {
    async function draftOf(dependencies: DirectMessageDependencies): Promise<ReturnType<typeof createDirectMessages>> {
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();
        return dm;
    }

    test("asks Rock for the conversation, then opens it, then sends", async () => {
        const { calls, dependencies } = setup();
        const dm = await draftOf(dependencies);
        calls.length = 0;

        expect(await dm.sendFirst("hello")).toBe(true);

        expect(calls).toEqual(["start 1", `open ${created}`, `send ${created} hello`]);
        expect(dm.draft).toBeNull();
    });

    test("a browser with no cryptographic generator asks Rock for nothing and keeps the draft with a sentence", async () => {
        const original = Object.getOwnPropertyDescriptor(globalThis, "crypto");
        Object.defineProperty(globalThis, "crypto", { value: undefined, configurable: true, writable: true });
        try {
            const { calls, dependencies } = setup();
            const dm = await draftOf(dependencies);
            calls.length = 0;

            expect(await dm.sendFirst("hello")).toBe(false);

            expect(calls).toEqual([]);
            expect(dm.draft?.body).toBe("hello");
            expect(dm.draft?.status).toBe("draft");
            expect(dm.error).toEqual(expect.any(String));
        }
        finally {
            if (original) {
                Object.defineProperty(globalThis, "crypto", original);
            }
        }
    });

    test("blank text asks Rock for nothing", async () => {
        const { calls, dependencies } = setup();
        const dm = await draftOf(dependencies);
        calls.length = 0;

        expect(await dm.sendFirst("   ")).toBe(false);
        expect(calls).toEqual([]);
    });

    test("a conversation the platform has not taken yet keeps the text and sends when the person's membership arrives", async () => {
        const { calls, dependencies } = setup({
            startConversation: async people => {
                calls.push(`start ${people.length}`);
                return { code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null };
            }
        });
        const dm = await draftOf(dependencies);
        calls.length = 0;

        expect(await dm.sendFirst("hello")).toBe(false);
        expect(calls).toEqual(["start 1"]);
        expect(dm.draft?.body).toBe("hello");
        expect(dm.draft?.status).toBe("starting");

        await dm.membershipChanged();

        expect(calls).toEqual(["start 1", `open ${created}`, `send ${created} hello`]);
        expect(dm.draft).toBeNull();
    });

    test("a membership signal with no conversation starting does nothing", async () => {
        const { calls, dependencies } = setup();
        const dm = await draftOf(dependencies);
        calls.length = 0;

        await dm.membershipChanged();

        expect(calls).toEqual([]);
    });

    test("a refusal shows Rock's sentence, sends nothing and keeps the draft", async () => {
        const refusal: DoorResult = {
            code: "door.target_not_eligible",
            channelGuid: null,
            isPending: false,
            message: "Person1 can't be messaged.",
            personAliasGuid: person(1).person_alias_guid
        };
        const { calls, dependencies } = setup({
            startConversation: async people => {
                calls.push(`start ${people.length}`);
                return refusal;
            }
        });
        const dm = await draftOf(dependencies);
        calls.length = 0;

        expect(await dm.sendFirst("hello")).toBe(false);

        expect(calls).toEqual(["start 1"]);
        expect(dm.error).toBe("Person1 can't be messaged.");
        expect(dm.draft?.body).toBe("hello");
        expect(dm.draft?.status).toBe("draft");
    });

    test("a second send while Rock is still answering the first asks for nothing more", async () => {
        const answer = deferred<DoorResult>();
        const { calls, dependencies } = setup({
            startConversation: people => {
                calls.push(`start ${people.length}`);
                return answer.promise;
            }
        });
        const dm = await draftOf(dependencies);
        calls.length = 0;

        const first = dm.sendFirst("hello");
        expect(await dm.sendFirst("hello again")).toBe(false);

        answer.resolve({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null });
        expect(await first).toBe(true);

        expect(calls).toEqual(["start 1", `open ${created}`, `send ${created} hello`]);
    });

    test("the composer keeps a draft's first message in its box, and empties it for an ordinary send", async () => {
        const { dependencies } = setup();
        const dm = await draftOf(dependencies);

        // A refused first message has no failed row in a feed to keep it on, so the box keeps it
        // until the draft goes away; an ordinary send's failure stays on its own row.
        expect(isTextKeptOnSend(dm.draft)).toBe(true);
        expect(isTextKeptOnSend(null)).toBe(false);
    });

    test("the same text refused twice is still the draft's text after the second refusal", async () => {
        const { dependencies } = setup({
            startConversation: async () => ({ code: "door.unavailable", channelGuid: null, isPending: false, message: "Try again.", personAliasGuid: null })
        });
        const dm = await draftOf(dependencies);

        expect(await dm.sendFirst("hello")).toBe(false);
        expect(await dm.sendFirst("hello")).toBe(false);

        expect(dm.draft?.message).toMatchObject({ body: "hello", status: "failed" });
        expect(isTextKeptOnSend(dm.draft)).toBe(true);
    });
});

// Waits stand in for the retry's backoff; each resolves when the test lets it, and each records
// how long it was asked to be.
function waits(): Waiting & { list: Array<Deferred<void>>, asked: number[] } {
    const list: Array<Deferred<void>> = [];
    const asked: number[] = [];
    return {
        list,
        asked,
        sleep: (ms: number): Promise<void> => {
            const wait = deferred<void>();
            asked.push(ms);
            list.push(wait);
            return wait.promise;
        },
        retryDelay: () => ({ baseMs: 1000, capMs: 30000 }),
        random: () => 1
    };
}

/**
 * Lets the module run until it has nothing left to do but wait on a test's own deferred. Every
 * outside call and every backoff here answers through a promise, and a timer's callback runs
 * only once the microtask queue is empty, new microtasks included, so one timer turn is that
 * point, however long the chain and however loaded the machine.
 */
async function settle(): Promise<void> {
    await new Promise(r => setTimeout(r, 0));
}

/** A door that made the conversation in Rock before the platform took it. */
function pendingDoor(calls: string[]): (people: string[]) => Promise<DoorResult> {
    return async people => {
        calls.push(`start ${people.length}`);
        return { code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null };
    };
}

const sends = (calls: string[]): string[] => calls.filter(c => c.startsWith("send "));
const starts = (calls: string[]): string[] => calls.filter(c => c.startsWith("start "));

describe("a first message the platform has not taken yet", () => {
    async function pendingDraft(dependencies: DirectMessageDependencies): Promise<ReturnType<typeof createDirectMessages>> {
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();
        expect(await dm.sendFirst("hello")).toBe(false);
        return dm;
    }

    test("is tried again after a wait when no membership signal comes, without asking Rock again", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup(backoff);
        dependencies.startConversation = pendingDoor(calls);
        await pendingDraft(dependencies);
        await settle();

        expect(backoff.list.length).toBe(1);
        expect(sends(calls)).toEqual([]);

        backoff.list.shift()?.resolve();
        await settle();

        expect(sends(calls)).toEqual([`send ${created} hello`]);
        expect(starts(calls)).toEqual(["start 1"]);
    });

    test("a retried send that fails waits longer and tries again, and stops once it is sent", async () => {
        const backoff = waits();
        let attempts = 0;
        const { calls, dependencies } = setup({
            ...backoff,
            send: async (channelId, body) => {
                calls.push(`send ${channelId} ${body}`);
                return ++attempts > 1;
            }
        });
        dependencies.startConversation = pendingDoor(calls);
        await pendingDraft(dependencies);
        await settle();

        backoff.list.shift()?.resolve();
        await settle();
        expect(sends(calls).length).toBe(1);

        // the send was refused, so it waits again, longer than the first time
        expect(backoff.list.length).toBe(1);
        expect(backoff.asked.length).toBe(2);
        expect(backoff.asked[1]).toBeGreaterThan(backoff.asked[0]);

        backoff.list.shift()?.resolve();
        await settle();

        expect(sends(calls)).toEqual([`send ${created} hello`, `send ${created} hello`]);
        expect(starts(calls)).toEqual(["start 1"]);
        expect(backoff.list.length).toBe(0);
    });

    // Tried again on its own it would go the moment they agree, with nobody pressing Send.
    test("ends at once when the platform asks for the chat terms, with the words back and why", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup({
            ...backoff,
            post: async (channelId, body) => {
                calls.push(`send ${channelId} ${body}`);
                return { ok: false, error: { code: "rpc.terms_needed", severity: "refused", text: "Agree to the chat terms before you write." } };
            }
        });
        dependencies.startConversation = pendingDoor(calls);
        const dm = await pendingDraft(dependencies);
        await settle();
        backoff.list.shift()?.resolve();
        await settle();

        expect([sends(calls).length, backoff.list.length, dm.boxText]).toEqual([1, 0, "hello"]);
        expect(dm.error).toContain("Agree to the chat terms before you write.");
    });

    test("stops after five retried sends fail, with no sixth, and gives the words back", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup({
            ...backoff,
            send: async (channelId, body) => {
                calls.push(`send ${channelId} ${body}`);
                return false;
            }
        });
        dependencies.startConversation = pendingDoor(calls);
        const dm = await pendingDraft(dependencies);
        await settle();

        for (let attempt = 1; attempt <= 5; attempt++) {
            expect(backoff.list.length).toBe(1);
            backoff.list.shift()?.resolve();
            await settle();
            expect(sends(calls).length).toBe(attempt);
        }

        expect(backoff.list.length).toBe(0);
        // the words are on their row, not in the box as well
        expect(dm.draft?.message).toMatchObject({ body: "hello", status: "failed" });
        expect(dm.boxText).toBe("");
        await settle();
        expect(sends(calls).length).toBe(5);
        expect(starts(calls)).toEqual(["start 1"]);
    });

    test("keeps the draft on screen, opening nothing, until a retried send is confirmed, then opens the conversation", async () => {
        const backoff = waits();
        let attempts = 0;
        const { calls, dependencies } = setup({
            ...backoff,
            send: async (channelId, body) => {
                calls.push(`send ${channelId} ${body}`);
                return ++attempts > 1;
            }
        });
        dependencies.startConversation = pendingDoor(calls);
        const dm = await pendingDraft(dependencies);
        await settle();

        expect(dm.draft?.status).toBe("starting");
        expect(calls).not.toContain(`open ${created}`);

        // the platform refused the first try, so opening it would have been refused too
        backoff.list.shift()?.resolve();
        await settle();
        expect(sends(calls).length).toBe(1);
        expect(calls).not.toContain(`open ${created}`);
        expect(dm.draft?.status).toBe("starting");
        expect(dm.draft?.body).toBe("hello");

        backoff.list.shift()?.resolve();
        await settle();
        expect(calls.slice(-2)).toEqual([`send ${created} hello`, `open ${created}`]);
        expect(dm.draft).toBeNull();
    });

    test("opens nothing after the last retried send fails, and leaves the words in the box with why", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup({
            ...backoff,
            send: async (channelId, body) => {
                calls.push(`send ${channelId} ${body}`);
                return false;
            }
        });
        dependencies.startConversation = pendingDoor(calls);
        const dm = await pendingDraft(dependencies);
        await settle();

        for (let attempt = 1; attempt <= 5; attempt++) {
            backoff.list.shift()?.resolve();
            await settle();
        }

        expect(calls.filter(c => c.startsWith("open "))).toEqual([]);
        expect(dm.draft).toMatchObject({ body: "hello", status: "failed", phase: null });
        expect(dm.draft?.message?.reason).toEqual({ alone: "The conversation isn't ready yet. Try again in a moment.", besideRetry: "The conversation isn't ready yet.", canRetry: true });
        expect(dm.error).toBeNull();
    });

    test("a membership signal while it waits sends it once, and the wait ending sends nothing more", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup(backoff);
        dependencies.startConversation = pendingDoor(calls);
        const dm = await pendingDraft(dependencies);
        await settle();
        expect(backoff.list.length).toBe(1);

        await dm.membershipChanged(created);
        await settle();
        backoff.list.shift()?.resolve();
        await settle();

        expect(sends(calls)).toEqual([`send ${created} hello`]);
        expect(backoff.list.length).toBe(0);
    });

    test("a refusal from Rock is not tried again", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup({
            ...backoff,
            startConversation: async people => {
                calls.push(`start ${people.length}`);
                return { code: "door.target_not_eligible", channelGuid: null, isPending: false, message: "No.", personAliasGuid: null };
            }
        });
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();

        expect(await dm.sendFirst("hello")).toBe(false);
        await settle();

        expect(backoff.list.length).toBe(0);
        expect(sends(calls)).toEqual([]);
    });
});

describe("leaving a draft", () => {
    test("a draft nothing was sent from is dropped, asking Rock for nothing and sending nothing", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup(backoff);
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();
        calls.length = 0;

        dm.close();
        await dm.membershipChanged(created);
        await settle();

        expect(dm.draft).toBeNull();
        expect(calls).toEqual([]);
        expect(backoff.list.length).toBe(0);
    });

    test("a first message whose conversation Rock made is still sent after the draft closes, without taking the screen back", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup(backoff);
        dependencies.startConversation = pendingDoor(calls);
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();
        await dm.sendFirst("hello");

        // the person opened another channel
        dm.close();
        expect(dm.draft).toBeNull();

        await dm.membershipChanged(created);
        await settle();

        expect(sends(calls)).toEqual([`send ${created} hello`]);
        expect(calls).not.toContain(`open ${created}`);
    });

    test("a closed first message with no membership signal is still sent once its wait ends", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup(backoff);
        dependencies.startConversation = pendingDoor(calls);
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();
        await dm.sendFirst("hello");
        dm.close();
        await settle();

        backoff.list.shift()?.resolve();
        await settle();

        expect(sends(calls)).toEqual([`send ${created} hello`]);
    });

    test("a draft closed while Rock is still answering is sent once Rock answers", async () => {
        const answer = deferred<DoorResult>();
        const { calls, dependencies } = setup({
            ...waits(),
            startConversation: people => {
                calls.push(`start ${people.length}`);
                return answer.promise;
            }
        });
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();

        const first = dm.sendFirst("hello");
        dm.close();
        answer.resolve({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null });
        await first;
        await settle();

        expect(sends(calls)).toEqual([`send ${created} hello`]);
        expect(calls).not.toContain(`open ${created}`);
    });

    test("a new draft opened while a first message waits leaves that message to be sent and starts empty", async () => {
        const { calls, dependencies } = setup(waits());
        dependencies.startConversation = pendingDoor(calls);
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();
        await dm.sendFirst("hello");

        dm.choose(person(2));
        await dm.open();
        await dm.membershipChanged(created);
        await settle();

        expect(sends(calls)).toEqual([`send ${created} hello`]);
        expect(dm.draft?.people).toEqual([person(2)]);
        expect(dm.draft?.status).toBe("draft");
        expect(dm.draft?.body).toBe("");
    });
});

describe("a refusal after the person left the draft", () => {
    const refusal: DoorResult = {
        code: "door.target_not_eligible",
        channelGuid: null,
        isPending: false,
        message: "Person1 can't be messaged.",
        personAliasGuid: person(1).person_alias_guid
    };

    /** A draft for person 1 whose first message is waiting on Rock's answer, with every report kept. */
    async function waitingOnRock(): Promise<{
        calls: string[],
        reports: ChatError[],
        answer: Deferred<DoorResult>,
        dm: ReturnType<typeof createDirectMessages>,
        first: Promise<boolean>
    }> {
        const answer = deferred<DoorResult>();
        const reports: ChatError[] = [];
        const { calls, dependencies } = setup({
            ...waits(),
            startConversation: people => {
                calls.push(`start ${people.length}`);
                return answer.promise;
            }
        });
        const dm = createDirectMessages({ ...dependencies, report: (error: ChatError) => reports.push(error) } as DirectMessageDependencies);
        dm.choose(person(1));
        await dm.open();
        calls.length = 0;
        const first = dm.sendFirst("hello");
        return { calls, reports, answer, dm, first };
    }

    test("tells the person once, with Rock's sentence, and sends nothing", async () => {
        const { calls, reports, answer, dm, first } = await waitingOnRock();

        dm.close();
        answer.resolve(refusal);
        expect(await first).toBe(false);
        await settle();

        expect(reports.length).toBe(1);
        expect(reports[0].text).toContain("Person1");
        expect(reports[0].text).toContain("could not be sent");
        expect(reports[0].text).toContain("Person1 can't be messaged.");
        expect(sends(calls)).toEqual([]);
        expect(dm.error).toBeNull();
    });

    test("tells the person when a new draft for other people is on screen, and leaves that draft alone", async () => {
        const { calls, reports, answer, dm, first } = await waitingOnRock();

        dm.choose(person(2));
        await dm.open();
        answer.resolve(refusal);
        await first;
        await settle();

        expect(reports.length).toBe(1);
        expect(reports[0].text).toContain("Person1 can't be messaged.");
        expect(dm.draft?.people).toEqual([person(2)]);
        expect(dm.draft?.body).toBe("");
        expect(dm.error).toBeNull();
        expect(sends(calls)).toEqual([]);
    });

    test("keeps the text: the next draft for the same people opens with it", async () => {
        const { answer, dm, first } = await waitingOnRock();

        dm.close();
        answer.resolve(refusal);
        await first;
        await settle();

        dm.choose(person(1));
        await dm.open();

        expect(dm.draft?.people).toEqual([person(1)]);
        expect(dm.draft?.body).toBe("hello");
    });

    test("a refusal arriving after the shell stopped tells nobody, the words still their people's", async () => {
        const { calls, reports, answer, dm, first } = await waitingOnRock();

        dm.close();
        dm.stop();
        answer.resolve(refusal);
        expect(await first).toBe(false);
        await settle();

        expect(reports).toEqual([]);
        expect(sends(calls)).toEqual([]);

        dm.choose(person(1));
        await dm.open();
        expect(dm.draft?.body).toBe("hello");
    });

    test("a refusal while the draft is still showing goes on the draft, not to the toast", async () => {
        const { reports, answer, dm, first } = await waitingOnRock();

        answer.resolve(refusal);
        await first;
        await settle();

        expect(reports).toEqual([]);
        expect(dm.error).toBe("Person1 can't be messaged.");
        expect(dm.draft?.body).toBe("hello");
    });
});

describe("a first message whose conversation cannot be shown yet", () => {
    /** An open the platform refuses, because it does not hold the conversation for the person yet. */
    const refusedOpen = (calls: string[]) => (channelId: string): boolean => {
        calls.push(`open ${channelId}`);
        return false;
    };

    /** A send that fails until it is let through, recording the row each try names. */
    function gatedSend(calls: string[]): { send: DirectMessageDependencies["send"], rows: Array<string | undefined>, letThrough: () => void } {
        const rows: Array<string | undefined> = [];
        let isLetThrough = false;
        return {
            rows,
            letThrough: () => isLetThrough = true,
            send: async (channelId, body, attempt) => {
                calls.push(`send ${channelId} ${body}`);
                rows.push(attempt?.localId);
                return isLetThrough;
            }
        };
    }

    /** A draft for person 1 whose first message Rock answered pending, every call in one list. */
    async function pendingWith(calls: string[], overrides: Partial<DirectMessageDependencies> = {}): Promise<{
        reports: ChatError[],
        backoff: ReturnType<typeof waits>,
        dm: ReturnType<typeof createDirectMessages>
    }> {
        const backoff = waits();
        const reports: ChatError[] = [];
        const dependencies: DirectMessageDependencies = {
            ...setup(backoff).dependencies,
            post: postBy(() => dependencies),
            findConversation: async people => {
                calls.push(`find ${people.length}`);
                return { ok: true, channelId: null };
            },
            openChannel: channelId => {
                calls.push(`open ${channelId}`);
                return true;
            },
            // Pending the first time it is asked, there when it is asked again.
            startConversation: async people => {
                calls.push(`start ${people.length}`);
                return { code: "ok", channelGuid: created, isPending: starts(calls).length === 1, message: null, personAliasGuid: null };
            },
            report: (error: ChatError) => reports.push(error),
            ...overrides
        };
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();
        expect(await dm.sendFirst("hello")).toBe(false);
        await settle();
        return { reports, backoff, dm };
    }

    async function failFiveTimes(backoff: ReturnType<typeof waits>): Promise<void> {
        for (let attempt = 1; attempt <= 5; attempt++) {
            backoff.list.shift()?.resolve();
            await settle();
        }
    }

    test("a membership signal whose open is refused keeps the draft, its text and its status while the send is tried", async () => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        const h = await pendingWith(calls, { send: gate.send, readConversation: refusedOpen(calls) });

        await h.dm.membershipChanged(created);
        await settle();

        expect(sends(calls)).toEqual([`send ${created} hello`]);
        expect(h.dm.draft?.status).toBe("starting");
        expect(h.dm.draft?.body).toBe("hello");
    });

    test("the fifth failure keeps the draft on screen with its text and an error, ready to send again", async () => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        const h = await pendingWith(calls, { send: gate.send, readConversation: refusedOpen(calls) });

        await failFiveTimes(h.backoff);

        expect(sends(calls).length).toBe(5);
        expect(h.dm.draft?.message).toMatchObject({ body: "hello", status: "failed", reason: expect.any(Object) });
        expect(h.dm.draft?.channelGuid).toBe(created);
        expect(h.reports).toEqual([]);
    });

    test("a send from that draft asks Rock for the conversation again, opens it and sends there under the same key", async () => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        let isOpenable = false;
        const h = await pendingWith(calls, {
            send: gate.send,
            openChannel: channelId => {
                calls.push(`open ${channelId}`);
                return isOpenable;
            }
        });
        await failFiveTimes(h.backoff);

        gate.letThrough();
        isOpenable = true;
        expect(await h.dm.sendFirst("hello")).toBe(true);

        expect(starts(calls)).toEqual(["start 1", "start 1"]);
        expect(gate.rows.length).toBe(6);
        expect(new Set(gate.rows).size).toBe(1);
        expect(gate.rows[0]).toEqual(expect.any(String));
        expect(calls.slice(-2)).toEqual([`open ${created}`, `send ${created} hello`]);
        expect(h.dm.draft).toBeNull();
        expect(h.dm.error).toBeNull();
    });

    test("after the fifth failure with the person gone, the toast names the people, nothing opens, and their next draft holds the text and its key", async () => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        const h = await pendingWith(calls, { send: gate.send });
        h.dm.close();

        await failFiveTimes(h.backoff);

        expect(h.reports.length).toBe(1);
        expect(h.reports[0].text).toContain("Person1");
        expect(h.reports[0].text).toContain("could not be sent");
        expect(calls).not.toContain(`open ${created}`);

        h.dm.choose(person(1));
        await h.dm.open();
        expect(h.dm.draft?.body).toBe("hello");

        gate.letThrough();
        expect(await h.dm.sendFirst("hello")).toBe(true);
        expect(starts(calls)).toEqual(["start 1", "start 1"]);
        expect(new Set(gate.rows).size).toBe(1);
    });

    test.each(["sent again", "deleted"])("a first message counts as on its way until it is over, and its words stay in the box until they are %s", async end => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        let isOpenable = false;
        const h = await pendingWith(calls, { send: gate.send, readConversation: async () => isOpenable });
        expect(h.dm.hasPending).toBe(true);
        expect(h.dm.boxText).toBe("");
        await failFiveTimes(h.backoff);
        expect(h.dm.hasPending).toBe(false);

        h.dm.begin([person(1)]);
        await settle();
        expect(h.dm.boxText).toBe("hello");
        if (end === "deleted") {
            h.dm.edit("");
        }
        else {
            gate.letThrough();
            isOpenable = true;
            expect(await h.dm.sendFirst("hello")).toBe(true);
        }
        h.dm.begin([person(1)]);
        await settle();
        expect(h.dm.boxText).toBe("");
        expect(h.dm.draft?.body).toBe("");
    });

    test("a failed draft the person leaves keeps its text for their next draft to the same people", async () => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        const h = await pendingWith(calls, { send: gate.send, readConversation: refusedOpen(calls) });
        await failFiveTimes(h.backoff);

        h.dm.close();
        h.dm.choose(person(1));
        await h.dm.open();

        expect(h.dm.draft?.body).toBe("hello");
        expect(h.dm.error).toBeNull();
    });

    test("words sent once without an answer stay with their people when their conversation opens, since its box would send them under a new key", async () => {
        const calls: string[] = [];
        const holdText = jest.fn();
        const h = await pendingWith(calls, { send: gatedSend(calls).send, holdText, findConversation: async () => ({ ok: true, channelId: calls.length > 0 && holdText.mock.calls.length === 0 && starts(calls).length > 0 ? created : null }) });
        h.dm.close();
        await failFiveTimes(h.backoff);
        await h.dm.conversationShown(created, [person(1)], 1);
        expect(holdText).not.toHaveBeenCalled();

        h.dm.begin([person(1)]);
        await settle();
        expect(h.dm.lookup.status).toBe("found");
        expect(h.dm.boxText).toBe("hello");
    });

    test("a held answer whose open is refused keeps the draft and waits, sending nothing into a conversation not on screen", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup({ ...backoff });
        dependencies.readConversation = refusedOpen(calls);
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();

        expect(await dm.sendFirst("hello")).toBe(false);
        await settle();

        expect(calls).toContain(`open ${created}`);
        expect(sends(calls)).toEqual([]);
        expect(dm.draft?.status).toBe("starting");
        expect(dm.draft?.body).toBe("hello");
        expect(backoff.list.length).toBe(1);
    });

    test("a stop while a held answer's conversation opens sends nothing", async () => {
        const opening = deferred<boolean>();
        const { calls, dependencies } = setup({ ...waits() });
        dependencies.readConversation = () => opening.promise;
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();

        const first = dm.sendFirst("hello");
        await settle();
        dm.stop();
        opening.resolve(true);
        expect(await first).toBe(false);
        await settle();

        expect(sends(calls)).toEqual([]);
    });

    // Any of the five tries may have been stored with its answer lost. Its key stands for its text,
    // so the draft tries it again only as it was; text the person changed is a new message under a
    // key of its own.
    test("changed text in a failed draft is sent as a new message under its own key", async () => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        const h = await pendingWith(calls, { send: gate.send, readConversation: async () => starts(calls).length > 1 });
        await failFiveTimes(h.backoff);

        gate.letThrough();
        expect(await h.dm.sendFirst("hello again")).toBe(true);

        expect(starts(calls)).toEqual(["start 1", "start 1"]);
        expect(sends(calls).slice(-1)).toEqual([`send ${created} hello again`]);
        expect(sends(calls).filter(c => c === `send ${created} hello`)).toHaveLength(5);
        expect(new Set(gate.rows).size).toBe(2);
        expect(gate.rows[5]).not.toBe(gate.rows[0]);
    });

    test("after a first message the platform stored with its answer lost, the draft's retry repeats it exactly: one key, one text, so it posts once", async () => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        const h = await pendingWith(calls, { send: gate.send, readConversation: async () => starts(calls).length > 1 });
        await failFiveTimes(h.backoff);

        gate.letThrough();
        expect(await h.dm.sendFirst("hello")).toBe(true);

        expect(new Set(sends(calls))).toEqual(new Set([`send ${created} hello`]));
        expect(new Set(gate.rows).size).toBe(1);
    });

    test("text edited in a failed draft the person left comes back in the box, and is sent under a new key", async () => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        const h = await pendingWith(calls, { send: gate.send, readConversation: async () => starts(calls).length > 1 });
        await failFiveTimes(h.backoff);

        h.dm.edit("hello, edited");
        h.dm.close();
        h.dm.choose(person(1));
        await h.dm.open();
        expect(h.dm.boxText).toBe("hello, edited");
        
        gate.letThrough();
        expect(await h.dm.sendFirst("hello, edited")).toBe(true);

        expect(sends(calls).slice(-1)).toEqual([`send ${created} hello, edited`]);
        expect(new Set(gate.rows).size).toBe(2);
    });

    test("a failed draft the person edits and leaves without sending keeps the text as it is in the box", async () => {
        const calls: string[] = [];
        const gate = gatedSend(calls);
        const h = await pendingWith(calls, { send: gate.send, readConversation: refusedOpen(calls) });
        await failFiveTimes(h.backoff);

        h.dm.edit("hello, edited");
        h.dm.close();
        h.dm.choose(person(1));
        await h.dm.open();

        expect(h.dm.boxText).toBe("hello, edited");
        expect(sends(calls).length).toBe(5);
    });

    test("a refused text stays in New message for its people once they share a conversation, and goes there when it is sent", async () => {
        const answer = deferred<DoorResult>();
        const { calls, dependencies } = setup();
        let shared: string | null = null;
        dependencies.startConversation = people => {
            calls.push(`start ${people.length}`);
            return answer.promise;
        };
        dependencies.findConversation = async people => {
            calls.push(`find ${people.length}`);
            return { ok: true, channelId: shared };
        };
        const held: Array<[string, string]> = [];
        dependencies.holdText = (channelId, text) => {
            held.push([channelId, text]);
        };
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();
        const first = dm.sendFirst("hello");
        dm.close();
        answer.resolve({ code: "door.unavailable", channelGuid: null, isPending: false, message: "Try again.", personAliasGuid: null });
        await first;

        shared = existing;
        dm.begin([person(1)]);
        await settle();
        expect(dm.boxText).toBe("hello");
        expect(await dm.sendFirst(dm.boxText)).toBe(true);

        expect(calls.slice(-2)).toEqual([`open ${existing}`, `send ${existing} hello`]);
        expect(held).toEqual([]);
        expect(dm.boxText).toBe("");
    });

    test("a send that rejects while the platform is waited for counts as a failed try, and the fifth leaves the draft ready to send again", async () => {
        const calls: string[] = [];
        const h = await pendingWith(calls, {
            send: async (channelId, body) => {
                calls.push(`send ${channelId} ${body}`);
                throw new Error("network");
            },
            readConversation: refusedOpen(calls)
        });

        await failFiveTimes(h.backoff);

        expect(sends(calls).length).toBe(5);
        expect(h.dm.draft?.message).toMatchObject({ body: "hello", status: "failed", reason: expect.any(Object) });
    });

    test("a retry from a failed draft whose send rejects puts the draft back with its text and an error", async () => {
        const calls: string[] = [];
        let isRejecting = false;
        const gate = gatedSend(calls);
        const h = await pendingWith(calls, {
            send: async (channelId, body, attempt) => {
                if (isRejecting) {
                    calls.push(`send ${channelId} ${body}`);
                    throw new Error("network");
                }
                return gate.send(channelId, body, attempt);
            },
            readConversation: async () => false
        });
        await failFiveTimes(h.backoff);

        isRejecting = true;
        expect(await h.dm.sendFirst("hello")).toBe(false);
        await failFiveTimes(h.backoff);

        expect(sends(calls).length).toBe(10);
        expect(h.dm.draft?.message).toMatchObject({ body: "hello", status: "failed", reason: expect.any(Object) });
    });
});

describe("a call that rejects instead of answering", () => {
    const rejected = async (): Promise<never> => {
        throw new Error("network");
    };

    test("Rock's door rejecting while the draft shows puts the draft back with its text and an error", async () => {
        const { calls, dependencies } = setup();
        dependencies.startConversation = async people => {
            calls.push(`start ${people.length}`);
            return rejected();
        };
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();

        expect(await dm.sendFirst("hello")).toBe(false);

        expect(dm.draft?.message).toMatchObject({ body: "hello", status: "failed", reason: expect.any(Object) });
        expect(sends(calls)).toEqual([]);
    });

    test("a message refused because nobody there can be written to is told in the toast by the server's sentence, once the person has left", async () => {
        const reports: ChatError[] = [];
        const { dependencies } = setup();
        const door = deferred<DoorResult>();
        dependencies.startConversation = () => door.promise;
        dependencies.post = async () => ({ ok: false, error: { code: "authz.dm_unavailable", severity: "permission", roomKind: "person", text: "This person isn't available in chat." } });
        dependencies.report = error => reports.push(error);
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();

        const first = dm.sendFirst("hello");
        dm.close();
        door.resolve({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null });
        await first;
        await settle();

        expect(reports[0].text).toContain("could not be sent. This person isn't available in chat.");
    });

    test("Rock's door rejecting after the person left tells them in the toast and keeps the text", async () => {
        let reject!: (reason: unknown) => void;
        const reports: ChatError[] = [];
        const { calls, dependencies } = setup();
        dependencies.startConversation = people => {
            calls.push(`start ${people.length}`);
            return new Promise<DoorResult>((_resolve, r) => reject = r);
        };
        dependencies.report = error => reports.push(error);
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();

        const first = dm.sendFirst("hello");
        dm.close();
        reject(new Error("network"));
        expect(await first).toBe(false);
        await settle();

        expect(reports.length).toBe(1);
        expect(reports[0].text).toContain("Person1");
        expect(reports[0].text).toContain("could not be sent");
        expect(sends(calls)).toEqual([]);

        dm.choose(person(1));
        await dm.open();
        expect(dm.draft?.body).toBe("hello");
    });

    test("a send that rejects on a held conversation resolves as not sent rather than rejecting", async () => {
        const { calls, dependencies } = setup();
        dependencies.send = async (channelId, body) => {
            calls.push(`send ${channelId} ${body}`);
            return rejected();
        };
        const dm = createDirectMessages(dependencies);
        dm.choose(person(1));
        await dm.open();

        await expect(dm.sendFirst("hello")).resolves.toBe(false);
        expect(sends(calls)).toEqual([`send ${created} hello`]);
        expect(dm.draft).toBeNull();
    });
});

// New message as a full view: begun afresh, or with a person chosen, every change to the people
// chosen looks up the conversation they already have. The newest lookup alone lands, however the
// answers arrive, and the view says it is looking only once a lookup has taken 300 ms. People who
// have a conversation send to it; new people get a draft, whose first message moves through the
// phases above, each drawn on the draft.
describe("New message's lookup", () => {
    beforeEach(() => {
        jest.useFakeTimers();
    });

    afterEach(() => {
        jest.useRealTimers();
    });

    /** Lets every answer already given land, without the timers a fake clock holds. */
    async function flush(): Promise<void> {
        for (let i = 0; i < 20; i++) {
            await Promise.resolve();
        }
    }

    /** A lookup the test answers by hand, one per call, in the order they were asked. */
    function handLookups(calls: string[]): { findConversation: DirectMessageDependencies["findConversation"], answers: Array<Deferred<{ ok: true, channelId: string | null }>> } {
        const answers: Array<Deferred<{ ok: true, channelId: string | null }>> = [];
        return {
            answers,
            findConversation: people => {
                calls.push(`find ${people.length}`);
                const answer = deferred<{ ok: true, channelId: string | null }>();
                answers.push(answer);
                return answer.promise;
            }
        };
    }

    test("looks nothing up until someone is chosen, then looks up the people chosen at each change", async () => {
        const { calls, dependencies } = setup();
        const dm = createDirectMessages(dependencies);

        dm.begin();
        expect(dm.lookup).toEqual({ status: "idle", channelId: null, isSlow: false });
        expect(calls).toEqual([]);

        dm.choose(person(1));
        expect(dm.lookup.status).toBe("waiting");
        await flush();
        dm.choose(person(2));
        await flush();

        expect(calls).toEqual(["find 1", "find 2"]);
        expect(dm.lookup.status).toBe("new");
    });

    test("says it is looking only once the lookup has taken 300 ms", async () => {
        const { calls, dependencies } = setup();
        const lookups = handLookups(calls);
        const dm = createDirectMessages({ ...dependencies, findConversation: lookups.findConversation });
        dm.begin();
        dm.choose(person(1));

        jest.advanceTimersByTime(299);
        expect(dm.lookup.isSlow).toBe(false);
        jest.advanceTimersByTime(1);
        expect(dm.lookup.isSlow).toBe(true);

        lookups.answers[0].resolve({ ok: true, channelId: null });
        await flush();
        expect(dm.lookup).toEqual({ status: "new", channelId: null, isSlow: false });
    });

    test("an answer inside 300 ms never says it is looking", async () => {
        const { calls, dependencies } = setup();
        const lookups = handLookups(calls);
        const dm = createDirectMessages({ ...dependencies, findConversation: lookups.findConversation });
        dm.begin();
        dm.choose(person(1));

        jest.advanceTimersByTime(100);
        lookups.answers[0].resolve({ ok: true, channelId: existing });
        await flush();
        jest.advanceTimersByTime(300);

        expect(dm.lookup).toEqual({ status: "found", channelId: existing, isSlow: false });
    });

    test("an older lookup answering after a newer one is dropped", async () => {
        const { calls, dependencies } = setup();
        const lookups = handLookups(calls);
        const dm = createDirectMessages({ ...dependencies, findConversation: lookups.findConversation });
        dm.begin();
        dm.choose(person(1));
        dm.choose(person(2));
        const [older, newer] = lookups.answers;

        newer.resolve({ ok: true, channelId: existing });
        await flush();
        older.resolve({ ok: true, channelId: null });
        await flush();

        expect(dm.lookup).toEqual({ status: "found", channelId: existing, isSlow: false });
        expect(dm.draft).toBeNull();
    });

    test("an older lookup answering first changes nothing, and the newer one lands", async () => {
        const { calls, dependencies } = setup();
        const lookups = handLookups(calls);
        const dm = createDirectMessages({ ...dependencies, findConversation: lookups.findConversation });
        dm.begin();
        dm.choose(person(1));
        dm.choose(person(2));
        const [older, newer] = lookups.answers;

        older.resolve({ ok: true, channelId: existing });
        await flush();
        expect(dm.lookup.status).toBe("waiting");

        newer.resolve({ ok: true, channelId: null });
        await flush();
        expect(dm.lookup.status).toBe("new");
        expect(dm.draft?.people).toEqual([person(1), person(2)]);
    });

    test("people who have a conversation find it, with no draft and nothing opened", async () => {
        const { calls, dependencies } = setup({
            findConversation: async people => {
                calls.push(`find ${people.length}`);
                return { ok: true, channelId: existing };
            }
        });
        const dm = createDirectMessages(dependencies);
        dm.begin();
        dm.choose(person(1));
        await flush();

        expect(dm.lookup).toEqual({ status: "found", channelId: existing, isSlow: false });
        expect(dm.draft).toBeNull();
        expect(calls).toEqual(["find 1"]);
    });

    /** A message of the conversation found, as chat_get_history answers it. */
    function said(id: number): TimelineMessage {
        return { id, person_alias_guid: person(1).person_alias_guid, body: `Message ${id}`, message_type: "text", created_at: "2026-10-20T10:00:00Z" } as TimelineMessage;
    }

    test("the conversation found shows its last few messages, read from its history", async () => {
        const reads: string[] = [];
        const { dependencies } = setup({
            findConversation: async () => ({ ok: true, channelId: existing }),
            recentMessages: async channelId => {
                reads.push(channelId);
                return [said(1), said(2)];
            }
        });
        const dm = createDirectMessages(dependencies);
        dm.begin();
        dm.choose(person(1));
        expect(dm.recent).toBeNull();
        await flush();

        expect(reads).toEqual([existing]);
        expect(dm.recent?.map(m => m.id)).toEqual([1, 2]);
    });

    test("the messages go as the people change, and a read for the people before lands nowhere", async () => {
        const reads: Array<Deferred<TimelineMessage[]>> = [];
        const { calls, dependencies } = setup({
            recentMessages: () => {
                const read = deferred<TimelineMessage[]>();
                reads.push(read);
                return read.promise;
            }
        });
        const lookups = handLookups(calls);
        const dm = createDirectMessages({ ...dependencies, findConversation: lookups.findConversation });
        dm.begin();
        dm.choose(person(1));
        lookups.answers[0].resolve({ ok: true, channelId: existing });
        await flush();
        expect(reads).toHaveLength(1);

        dm.choose(person(2));
        expect(dm.recent).toBeNull();
        reads[0].resolve([said(1)]);
        await flush();

        expect(dm.recent).toBeNull();
        lookups.answers[1].resolve({ ok: true, channelId: null });
        await flush();
        expect(dm.recent).toBeNull();
    });

    test("a read that fails shows no messages, the conversation still found", async () => {
        const { dependencies } = setup({
            findConversation: async () => ({ ok: true, channelId: existing }),
            recentMessages: async () => {
                throw new Error("offline");
            }
        });
        const dm = createDirectMessages(dependencies);
        dm.begin();
        dm.choose(person(1));
        await flush();

        expect(dm.lookup.status).toBe("found");
        expect(dm.recent).toBeNull();
    });

    test("new people get a draft for exactly the people chosen, and nothing is asked of Rock", async () => {
        const { calls, dependencies } = setup();
        const dm = createDirectMessages(dependencies);
        dm.begin();
        dm.choose(person(1));
        dm.choose(person(2));
        await flush();

        expect(dm.draft?.people).toEqual([person(1), person(2)]);
        expect(dm.draft?.status).toBe("draft");
        expect(dm.draft?.phase ?? null).toBeNull();
        expect(starts(calls)).toEqual([]);
    });

    test("taking everyone back out goes back to nothing chosen, looking nothing up", async () => {
        const { calls, dependencies } = setup();
        const dm = createDirectMessages(dependencies);
        dm.begin();
        dm.choose(person(1));
        await flush();

        dm.unchoose(person(1).person_alias_guid);
        await flush();

        expect(dm.lookup).toEqual({ status: "idle", channelId: null, isSlow: false });
        expect(dm.draft).toBeNull();
        expect(calls).toEqual(["find 1"]);
    });

    test("the conversation found takes the send: it opens, then the message goes there, and Rock is asked nothing", async () => {
        const { calls, dependencies } = setup({
            findConversation: async people => {
                calls.push(`find ${people.length}`);
                return { ok: true, channelId: existing };
            }
        });
        const dm = createDirectMessages(dependencies);
        dm.begin();
        dm.choose(person(1));
        await flush();

        expect(await dm.sendFirst("hello")).toBe(true);

        expect(calls).toEqual(["find 1", `open ${existing}`, `send ${existing} hello`]);
    });

    test("after a first message that posted but whose conversation would not open, what is typed next goes to that conversation", async () => {
        const { calls, dependencies } = setup({ readConversation: async () => false, openChannel: () => false });
        const dm = createDirectMessages(dependencies);
        dm.begin([person(1)]);
        await flush();
        expect(await dm.sendFirst("hello")).toBe(false);
        await dm.membershipChanged(created);
        await flush();
        expect(sends(calls)).toEqual([`send ${created} hello`]);
        expect(dm.lookup).toEqual({ status: "found", channelId: created, isSlow: false });

        dm.edit("and this");
        expect(await dm.sendFirst(dm.boxText)).toBe(true);
        expect(sends(calls)).toEqual([`send ${created} hello`, `send ${created} and this`]);
        expect(dm.boxText).toBe("");
    });

    test("a send while the lookup is still out sends nothing", async () => {
        const { calls, dependencies } = setup();
        const lookups = handLookups(calls);
        const dm = createDirectMessages({ ...dependencies, findConversation: lookups.findConversation });
        dm.begin();
        dm.choose(person(1));

        expect(await dm.sendFirst("hello")).toBe(false);

        expect(calls).toEqual(["find 1"]);
    });

    test("begun with a person chosen, as the profile card's Message does, looks them up at once", async () => {
        const { calls, dependencies } = setup();
        const dm = createDirectMessages(dependencies);

        dm.begin([person(3)]);
        await flush();

        expect(dm.chosen).toEqual([person(3)]);
        expect(calls).toEqual(["find 1"]);
        expect(dm.draft?.people).toEqual([person(3)]);
    });

    // Rock may answer a first message with a conversation one of them began meanwhile, so either can have changed since.
    test.each([existing, null])("a send names the people it was written to, in a conversation found and in a new one (%s)", async channelId => {
        const tries: unknown[] = [];
        const { dependencies } = setup({
            findConversation: async () => ({ ok: true, channelId }),
            send: async (_channel, _body, attempt) => {
                tries.push(attempt?.people);
                return true;
            }
        });
        const dm = createDirectMessages(dependencies);
        dm.begin([person(1), person(2)]);
        await flush();

        expect(await dm.sendFirst("hello")).toBe(true);

        expect(tries).toEqual([[person(1), person(2)]]);
    });

    const returned = { channelId: existing, people: [person(1), person(2)], text: "The people in this conversation have changed, so nothing was sent there." };

    test("begun on the people of a message handed back, it says why and whom the next one goes to, once", async () => {
        const { dependencies } = setup();
        const dm = createDirectMessages(dependencies);
        dm.giveBack(returned);

        dm.begin([person(2), person(1)]);
        await flush();
        expect(dm.error).toBe(`${returned.text} What you send now goes only to ${person(1).nick_name} and ${person(2).nick_name}.`);
        expect(dm.returned).toBeNull();

        dm.begin([person(1), person(2)]);
        await flush();
        expect(dm.error).toBeNull();
    });

    test("it names somebody with no first name by their last", async () => {
        const { dependencies } = setup();
        const dm = createDirectMessages(dependencies);
        const unnamed = { ...person(2), nick_name: null as unknown as string, last_name: "Okafor" };
        dm.giveBack({ ...returned, people: [person(1), unnamed] });

        dm.begin([person(1), unnamed]);
        await flush();

        expect(dm.error).toContain(`goes only to ${person(1).nick_name} and Okafor.`);
    });

    test("begun on others, it says nothing of a message handed back", async () => {
        const { dependencies } = setup();
        const dm = createDirectMessages(dependencies);
        dm.giveBack(returned);

        dm.begin([person(3)]);
        await flush();

        expect(dm.error).toBeNull();
    });

    test("a person elsewhere is told once that a message handed back was not sent, and where it is", () => {
        const reports: ChatError[] = [];
        const { dependencies } = setup();
        const dm = createDirectMessages({ ...dependencies, report: (error: ChatError) => reports.push(error) } as DirectMessageDependencies);
        dm.giveBack(returned);

        dm.tellReturned();
        dm.tellReturned();

        expect(reports.map(error => error.text)).toEqual([
            `Your message to ${person(1).nick_name}, ${person(2).nick_name} was not sent, as the people in that conversation have changed. It's kept in New message to them.`
        ]);
        expect(dm.returned).toBeNull();
    });

    test("begun again starts afresh, forgetting the people chosen before", async () => {
        const { dependencies } = setup();
        const dm = createDirectMessages(dependencies);
        dm.begin([person(1), person(2)]);
        await flush();

        dm.begin();

        expect(dm.chosen).toEqual([]);
        expect(dm.lookup).toEqual({ status: "idle", channelId: null, isSlow: false });
        expect(dm.draft).toBeNull();
    });

    test("text Rock refused after the person left is in the draft a new lookup for the same people opens", async () => {
        const answer = deferred<DoorResult>();
        const { dependencies } = setup({ startConversation: () => answer.promise });
        const dm = createDirectMessages(dependencies);
        dm.begin([person(1)]);
        await flush();
        const first = dm.sendFirst("hello");
        dm.close();
        answer.resolve({ code: "door.unavailable", channelGuid: null, isPending: false, message: "Try again.", personAliasGuid: null });
        await first;
        await flush();

        dm.begin([person(1)]);
        await flush();

        expect(dm.draft?.body).toBe("hello");
    });

    test("once stopped, no lookup still out lands and the looking state never comes", async () => {
        const { calls, dependencies } = setup();
        const lookups = handLookups(calls);
        const dm = createDirectMessages({ ...dependencies, findConversation: lookups.findConversation });
        dm.begin();
        dm.choose(person(1));

        dm.stop();
        jest.advanceTimersByTime(300);
        lookups.answers[0].resolve({ ok: true, channelId: existing });
        await flush();

        expect(dm.lookup.isSlow).toBe(false);
        expect(dm.lookup.status).not.toBe("found");
        expect(dm.draft).toBeNull();
    });
});

/** New message begun on people with no conversation yet. */
async function newDraft(dependencies: DirectMessageDependencies, people: PersonRow[] = [person(1)]): Promise<DirectMessages> {
    const dm = createDirectMessages(dependencies);
    dm.begin(people);
    await settle();
    return dm;
}

// A first message Rock or the platform did not decide on is a message not sent, like any other.
describe("a first message not sent", () => {
    async function failed(overrides: Partial<DirectMessageDependencies> = {}): Promise<{ dm: DirectMessages, drafts: Drafts, keys: string[], calls: string[] }> {
        const drafts = createDrafts({ storage: null, tenantId: "t", personAliasGuid: "p", signInMark: null });
        const keys: string[] = [];
        let asks = 0;
        const { calls, dependencies } = setup({ drafts, ...overrides });
        dependencies.startConversation = async (): Promise<DoorResult> => {
            asks++;
            return asks === 1
                ? { code: "door.unreachable", channelGuid: null, isPending: false, message: null, personAliasGuid: null }
                : { code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null };
        };
        dependencies.send = async (channelId, body, attempt) => {
            calls.push(`send ${channelId} ${body}`);
            keys.push(attempt.localId);
            return true;
        };
        const dm = await newDraft(dependencies);
        await dm.sendFirst("hello");
        return { dm, drafts, keys, calls };
    }

    test("Try again sends the same words once, under the key they first had, and a second press sends nothing more", async () => {
        const { dm, keys, calls } = await failed();
        const key = dm.draft?.message?.localId;

        const again = dm.retry();
        expect(dm.draft?.message?.status).toBe("sending");
        expect(await dm.retry()).toBe(false);
        expect(await again).toBe(true);

        expect(sends(calls)).toEqual([`send ${created} hello`]);
        expect(keys).toEqual([key]);
    });

    test("Delete lets it go, and the box opens empty", async () => {
        const { dm, drafts, calls } = await failed();

        dm.discard();

        expect(dm.draft?.message).toBeNull();
        expect(dm.boxText).toBe("");
        expect(drafts.peopleWritten()).toEqual([]);
        expect(sends(calls)).toEqual([]);
    });

    test("choosing somebody else takes the words back to the box, for the people chosen now", async () => {
        const { dm } = await failed();

        dm.choose(person(2));
        await settle();

        expect(dm.draft?.message).toBeNull();
        expect(dm.boxText).toBe("hello");
    });

    test("leaving New message keeps the words with their people, in the box when they are chosen again", async () => {
        const { dm } = await failed();

        dm.close();
        dm.begin([person(1)]);
        await settle();

        expect(dm.boxText).toBe("hello");
    });

    test("one another tab sent or deleted since is no longer drawn, and Try again sends nothing", async () => {
        const { dm, drafts, calls } = await failed();
        const key = dm.draft?.message?.localId as string;

        drafts.settle(peoplePlace([person(1)]), key);

        expect(dm.draft?.message).toBeNull();
        expect(dm.boxText).toBe("");
        expect(sends(calls)).toEqual([]);
    });
});

/** Two tabs of one person on one device, each hearing the other's writes once it is told of them. */
function twoTabs(): { here: Drafts, there: Drafts, tell: () => void, reload: () => Drafts, held: Map<string, string> } {
    const held = new Map<string, string>();
    const storage = {
        get length() {
            return held.size;
        },
        key: (index: number) => Array.from(held.keys())[index] ?? null,
        getItem: (key: string) => held.get(key) ?? null,
        setItem: (key: string, value: string) => void held.set(key, value),
        removeItem: (key: string) => void held.delete(key)
    };
    const listeners: Array<(event: unknown) => void> = [];
    const tab = (isTold: boolean): Drafts => createDrafts({
        storage, tenantId: "t", personAliasGuid: "p", signInMark: () => ({ owner: "p", kept: true }),
        window: { addEventListener: (type, listener) => void (isTold && type === "storage" && listeners.push(listener)), removeEventListener: () => undefined }
    });
    return { here: tab(true), there: tab(false), tell: () => held.forEach((newValue, key) => listeners.forEach(listener => listener({ key, newValue }))), reload: () => tab(false), held };
}

// The store holds one text for a set of people, and New message shows that text: as the row it
// failed on while it is still that message, else in the box.
describe("newer words to the people a first message was not sent to", () => {
    const place = peoplePlace([person(1)]);

    async function notSent(drafts: Drafts): Promise<{ dm: DirectMessages, calls: string[] }> {
        let asks = 0;
        const { calls, dependencies } = setup({ drafts });
        dependencies.startConversation = async (): Promise<DoorResult> => ++asks === 1
            ? { code: "door.unreachable", channelGuid: null, isPending: false, message: null, personAliasGuid: null }
            : { code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null };
        const dm = await newDraft(dependencies);
        await dm.sendFirst("see you");
        expect(dm.draft?.message).toMatchObject({ body: "see you", status: "failed" });
        return { dm, calls };
    }

    test.each<[string, (drafts: Drafts) => void, string]>([
        ["edited in another tab", drafts => drafts.write(place, "see you at six"), "see you at six"],
        ["given back beside them", drafts => drafts.append(place, "at six"), "see you\n\nat six"]
    ])("%s, are all in the box, in place of the row, and go whole", async (_how, change, all) => {
        const drafts = createDrafts({ storage: null, tenantId: "t", personAliasGuid: "p", signInMark: null });
        const { dm, calls } = await notSent(drafts);

        change(drafts);

        expect(dm.draft?.message).toBeNull();
        expect(dm.boxText).toBe(all);
        await dm.sendFirst(dm.boxText);
        expect(sends(calls)).toEqual([`send ${created} ${all}`]);
    });

    test.each(["retry", "discard"] as const)("written in another tab this one has not heard from yet, outlive %s", async act => {
        const { here, there } = twoTabs();
        const { dm, calls } = await notSent(here);
        there.write(place, "see you at six");
        there.flush();

        await dm[act]();

        expect(sends(calls)).toEqual([]);
        expect(dm.boxText).toBe("see you at six");
        expect(there.of(place).text).toBe("see you at six");
    });

    test("deleting the row is on the device at once, so words another tab writes next are not taken by it", async () => {
        const { here, there, tell } = twoTabs();
        const { dm } = await notSent(here);

        dm.discard();
        there.of(place);
        there.write(place, "tomorrow then");
        there.flush();
        here.flush();
        tell();

        expect(dm.boxText).toBe("tomorrow then");
        expect(there.of(place).text).toBe("tomorrow then");
    });

    test("a first message that fails after its words were changed says so over the box that holds them", async () => {
        const drafts = createDrafts({ storage: null, tenantId: "t", personAliasGuid: "p", signInMark: null });
        const answer = deferred<DoorResult>();
        const { dependencies } = setup({ drafts, startConversation: () => answer.promise });
        const dm = await newDraft(dependencies);
        const sending = dm.sendFirst("see you");

        drafts.write(place, "see you at six");
        answer.resolve({ code: "door.unreachable", channelGuid: null, isPending: false, message: null, personAliasGuid: null });
        await sending;

        expect(dm.draft?.message).toBeNull();
        expect(dm.boxText).toBe("see you at six");
        expect(dm.error).toBe("Couldn't start the conversation. Try again in a moment.");
    });
});

describe("words another tab writes to the people a first message is on its way to", () => {
    const place = peoplePlace([person(1)]);

    /** This tab's first message is out, and what each tab's words and the room's box hold once it is over. */
    async function sentWhile(change: (there: Drafts) => void, isHeard: boolean): Promise<{ dm: DirectMessages, there: Drafts, held: string[], calls: string[], tell: () => void }> {
        const { here, there, tell } = twoTabs();
        const answer = deferred<DoorResult>();
        const held: string[] = [];
        const { calls, dependencies } = setup({ drafts: here, startConversation: () => answer.promise, holdText: (_room, text) => void held.push(text) });
        const dm = await newDraft(dependencies);
        const sending = dm.sendFirst("see you");
        there.of(place);
        change(there);
        there.flush();
        if (isHeard) {
            tell();
        }

        answer.resolve({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null });
        await sending;
        await settle();
        return { dm, there, held, calls, tell };
    }

    test.each<[string, (there: Drafts) => void, string, string[], boolean]>([
        ["deleted here and others begun", there => {
            there.write(place, "");
            there.write(place, "tomorrow then,");
        }, "tomorrow then,", [], true],
        ["deleted here and the very same begun", there => {
            there.write(place, "");
            there.write(place, "see you");
        }, "see you", [], true],
        ["followed there by words brought from somebody else", there => {
            const ted = peoplePlace([person(2)]);
            there.write(ted, "I can not");
            there.flush();
            there.move(ted, place);
        }, "I can not", ["see you"], true],
        ["followed there by words that came back unsent", there => there.append(place, "I can not"), "I can not", ["see you"], true],
        ["added to", there => there.write(place, "see you at six,"), "see you at six,", ["see you"], true],
        ["deleted here and the very same begun, not yet heard of there", there => {
            there.write(place, "");
            there.write(place, "see you");
        }, "see you", [], false]
    ])("%s, stay in the box they are written in, whichever way the conversation opens here", async (_how, change, words, posted, isHeard) => {
        const { dm, there, held, calls, tell } = await sentWhile(change, isHeard);

        await dm.conversationShown(created, [person(1)], 1);
        dm.handOver(created, [person(1)]);

        tell();
        expect(there.attempt(place)).toBeUndefined();
        there.refresh(place);
        expect(there.of(place).text).toBe(words);
        expect(held).toEqual([]);
        expect(sends(calls)).toEqual(posted.map(body => `send ${created} ${body}`));
    });

    test("are another tab's from its first write on, typed the very same, until this one types again", () => {
        const { here, there, reload } = twoTabs();
        here.write(place, "see you");
        expect(here.isOwn(place)).toBe(true);
        here.flush();
        expect(here.isOwn(place)).toBe(true);

        // retyped inside one pause, so the device never saw it empty
        there.write(place, "");
        there.write(place, "see you");
        there.flush();
        expect([here.isOwn(place), there.isOwn(place)]).toEqual([false, true]);

        // words that come back unsent behind another tab's are on the device at once, and taken by neither
        here.append(place, "at six");
        expect([here.isOwn(place), there.isOwn(place)]).toEqual([false, false]);
        expect(reload().isOwn(place)).toBe(true);

        here.write(place, "see you at seven");
        here.flush();
        expect([here.isOwn(place), there.isOwn(place)]).toEqual([true, false]);
    });

    test("a draft kept from before writes were stamped is the page's that finds it, until another tab writes", () => {
        const { here, held, reload } = twoTabs();
        here.write(place, "see you");
        here.flush();
        held.forEach((value, key) => {
            if (!key.endsWith(place)) {
                return;
            }
            const { stamp, ...old } = JSON.parse(value);
            expect(stamp).toEqual(expect.any(String));
            held.set(key, JSON.stringify(old));
        });

        const later = reload();
        expect(later.isOwn(place)).toBe(true);
        const other = reload();
        other.write(place, "");
        other.write(place, "see you");
        other.flush();
        expect(later.isOwn(place)).toBe(false);
    });

    test.each(["written here", "kept from before the page loaded"])("this tab's own, %s, follow into the conversation once it is shown", async how => {
        const { here, reload } = twoTabs();
        here.write(place, "see you");
        here.flush();
        const held: string[] = [];
        const drafts = how === "written here" ? here : reload();
        const { dependencies } = setup({ drafts, findConversation: async () => ({ ok: true, channelId: created }), holdText: (_room, text) => void held.push(text) });

        await createDirectMessages(dependencies).conversationShown(created, [person(1)], 1);

        expect(held).toEqual(["see you"]);
        expect(drafts.of(place).text).toBe("");
    });
});

test("a first message not sent is neither drawn nor sent for whoever signs in next", async () => {
    let owner = "p";
    const drafts = createDrafts({ storage: null, tenantId: "t", personAliasGuid: "p", signInMark: () => ({ owner, kept: true }) });
    const { calls, dependencies } = setup({ drafts });
    dependencies.startConversation = async (): Promise<DoorResult> => ({ code: "door.unreachable", channelGuid: null, isPending: false, message: null, personAliasGuid: null });
    const dm = await newDraft(dependencies);
    await dm.sendFirst("hello");
    expect(dm.draft?.message).toMatchObject({ body: "hello", status: "failed" });

    owner = "q";
    drafts.checkOwner();
    dependencies.startConversation = async (): Promise<DoorResult> => ({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null });

    expect(dm.draft?.message).toBeNull();
    expect(dm.boxText).toBe("");
    await dm.sendFirst(dm.boxText);
    expect(calls.filter(call => call.startsWith("send"))).toEqual([]);
});

describe("the first message's row and its room", () => {
    test("the room is shown only once its page is read, with the message sent in the same step", async () => {
        const page = deferred<boolean>();
        const { calls, dependencies } = setup({ readConversation: () => page.promise });
        const dm = await newDraft(dependencies);

        const sending = dm.sendFirst("hello");
        await settle();
        expect(calls.filter(call => /^(open|send)/.test(call))).toEqual([]);
        expect(dm.draft?.message).toMatchObject({ body: "hello", status: "sending" });

        page.resolve(true);
        await sending;
        expect(calls.filter(call => /^(open|send)/.test(call))).toEqual([`open ${created}`, `send ${created} hello`]);
        expect(dm.draft).toBeNull();
    });

    test("a person who leaves while the page is read stays where they went, and the message still goes, once", async () => {
        const page = deferred<boolean>();
        const { calls, dependencies } = setup({ readConversation: () => page.promise });
        const dm = await newDraft(dependencies);

        const sending = dm.sendFirst("hello");
        await settle();
        dm.close();
        page.resolve(true);
        await sending;

        expect(calls.filter(call => /^(open|send)/.test(call))).toEqual([`send ${created} hello`]);
    });

    test("one that landed already, its answer lost, opens its room rather than leave New message on it", async () => {
        const drafts = createDrafts({ storage: null, tenantId: "t", personAliasGuid: "p", signInMark: null });
        const { calls, dependencies } = setup({ drafts });
        // the page read holds the message, which takes its words out of the draft
        dependencies.readConversation = async () => {
            drafts.settle(peoplePlace([person(1)]), drafts.attempt(peoplePlace([person(1)]))?.key ?? "");
            return true;
        };
        const dm = await newDraft(dependencies);

        await dm.sendFirst("hello");

        expect(calls.filter(call => /^(open|send)/.test(call))).toEqual([`open ${created}`]);
        expect(dm.draft).toBeNull();
    });

    test("one another tab sent while Rock was asked opens its room here too", async () => {
        const drafts = createDrafts({ storage: null, tenantId: "t", personAliasGuid: "p", signInMark: null });
        const answer = deferred<DoorResult>();
        const { calls, dependencies } = setup({ drafts, startConversation: () => answer.promise });
        const dm = await newDraft(dependencies);
        const sending = dm.sendFirst("hello");

        drafts.settle(peoplePlace([person(1)]), drafts.attempt(peoplePlace([person(1)]))?.key ?? "");
        answer.resolve({ code: "ok", channelGuid: created, isPending: false, message: null, personAliasGuid: null });
        await sending;

        expect(calls.filter(call => /^(open|send)/.test(call))).toEqual([`open ${created}`]);
        expect(dm.draft).toBeNull();
    });

    test("one posted whose room could not be read ahead still opens it, where the room reads it again", async () => {
        const { calls, dependencies } = setup({ ...waits(), sleep: async () => undefined, readConversation: async () => false });
        dependencies.startConversation = async () => ({ code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null });
        const dm = await newDraft(dependencies);

        await dm.sendFirst("hello");
        await settle();

        expect(calls.filter(call => /^(open|send)/.test(call))).toEqual([`send ${created} hello`, `open ${created}`]);
    });

    test("one posted while the conversation was waited for keeps its row until the room holding it is read", async () => {
        const page = deferred<boolean>();
        const { calls, dependencies } = setup({ ...waits(), sleep: async () => undefined, readConversation: () => page.promise });
        dependencies.startConversation = async () => ({ code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null });
        const dm = await newDraft(dependencies);

        await dm.sendFirst("hello");
        await settle();
        expect(sends(calls).length).toBe(1);
        expect(dm.draft?.message).toMatchObject({ body: "hello", status: "sending" });

        page.resolve(true);
        await settle();
        expect(calls.filter(call => call.startsWith("open "))).toEqual([`open ${created}`]);
        expect(sends(calls).length).toBe(1);
    });
});

describe("the first message's phase, as New message draws it on the draft", () => {
    /** New message for these people, looked up as new, so its draft is on screen. */
    test("Reload can warn about a first message even after New message closed", async () => {
        const answer = deferred<DoorResult>();
        const { dependencies } = setup({ ...waits(), startConversation: () => answer.promise });
        const dm = await newDraft(dependencies);
        const sending = dm.sendFirst("hello");
        dm.close();
        expect(dm.hasPending).toBe(true);
        answer.resolve({ code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null });
        await sending;
        expect(dm.hasPending).toBe(true);
        await dm.membershipChanged(created);
        expect(dm.hasPending).toBe(false);
    });

    test("is asking while Rock is asked, then waiting while the platform takes the conversation", async () => {
        const answer = deferred<DoorResult>();
        const { dependencies } = setup({ ...waits(), startConversation: () => answer.promise });
        const dm = await newDraft(dependencies);
        expect(dm.draft?.phase ?? null).toBeNull();

        void dm.sendFirst("hello");
        await settle();
        expect(dm.draft?.phase).toBe("asking");
        expect(dm.draft?.status).toBe("starting");

        answer.resolve({ code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null });
        await settle();
        expect(dm.draft?.phase).toBe("waiting");
    });

    test("is stamped with when the send began, and keeps it as the phase moves on", async () => {
        const answer = deferred<DoorResult>();
        const { dependencies } = setup({ ...waits(), startConversation: () => answer.promise });
        const dm = await newDraft(dependencies);
        expect(dm.draft?.startedAt).toBeUndefined();

        const before = Date.now();
        void dm.sendFirst("hello");
        await settle();
        const started = dm.draft?.startedAt as number;
        expect(started).toBeGreaterThanOrEqual(before);
        expect(started).toBeLessThanOrEqual(Date.now());

        answer.resolve({ code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null });
        await settle();
        expect(dm.draft?.phase).toBe("waiting");
        expect(dm.draft?.startedAt).toBe(started);
    });

    test("is trying while a send is on its way into a conversation not yet shown", async () => {
        const sending = deferred<boolean>();
        const { calls, dependencies } = setup({ ...waits(), send: () => sending.promise });
        dependencies.startConversation = pendingDoor(calls);
        dependencies.readConversation = async () => false;
        const dm = await newDraft(dependencies);
        await dm.sendFirst("hello");
        await settle();

        void dm.membershipChanged(created);
        await settle();

        expect(dm.draft?.phase).toBe("trying");
    });

    test("is over once the last try fails, the words on their row to send again", async () => {
        const backoff = waits();
        const { calls, dependencies } = setup({ ...backoff, send: async () => false });
        dependencies.startConversation = pendingDoor(calls);
        dependencies.readConversation = async () => false;
        const dm = await newDraft(dependencies);
        await dm.sendFirst("hello");
        await settle();

        for (let attempt = 1; attempt <= 5; attempt++) {
            backoff.list.shift()?.resolve();
            await settle();
        }

        expect(dm.draft?.phase).toBeNull();
        expect(dm.draft?.message).toMatchObject({ body: "hello", status: "failed" });
    });

    test("a refusal naming one of the people carries that person for the strip, until they are taken out", async () => {
        const { dependencies } = setup({
            startConversation: async () => ({
                code: "door.target_not_eligible",
                channelGuid: null,
                isPending: false,
                message: "Person2 isn't taking new conversations right now.",
                personAliasGuid: person(2).person_alias_guid.toUpperCase()
            })
        });
        const dm = await newDraft(dependencies, [person(1), person(2)]);

        expect(await dm.sendFirst("hello")).toBe(false);

        expect(dm.refused).toEqual({ person: person(2), text: "Person2 isn't taking new conversations right now." });
        expect(dm.draft?.body).toBe("hello");
        expect(dm.draft?.phase ?? null).toBeNull();

        dm.unchoose(person(2).person_alias_guid);
        expect(dm.refused).toBeNull();
    });

    test("a refusal naming no one carries no person, only its sentence", async () => {
        const { dependencies } = setup({
            startConversation: async () => ({ code: "door.forbidden", channelGuid: null, isPending: false, message: "Try again.", personAliasGuid: null })
        });
        const dm = await newDraft(dependencies);

        await dm.sendFirst("hello");

        expect(dm.refused).toBeNull();
        expect(dm.error).toBe("Try again.");
    });

    // One voice for what failed, "Couldn't <do> <thing>.", as every failure in the chat says it.
    test("a start refused with no sentence says it couldn't start the conversation", async () => {
        const { dependencies } = setup({
            startConversation: async () => ({ code: "door.unavailable", channelGuid: null, isPending: false, message: null, personAliasGuid: null })
        });
        const dm = await newDraft(dependencies);

        await dm.sendFirst("hello");

        expect(dm.draft?.message?.reason?.alone).toBe("Couldn't start the conversation. Try again in a moment.");
    });

    test("a lookup or an open that failed with no sentence says it couldn't look up, or open, the conversation", async () => {
        const { dependencies } = setup({ findConversation: async () => ({ ok: false, error: { code: "rpc.transport", severity: "failed" } }) });
        const dm = await newDraft(dependencies);

        expect(dm.error).toBe("Couldn't look up the conversation. Try again in a moment.");

        await dm.open();

        expect(dm.error).toBe("Couldn't open the conversation. Try again in a moment.");
    });
});

describe("Recent, the people New message suggests before a name is typed", () => {
    function dm(n: number, at: string | null, extra: Partial<SidebarRow> = {}): SidebarRow {
        const other = { person_alias_guid: `a00000${20 + n}-0000-4000-8000-000000000000`, nick_name: `Nick${n}`, last_name: "Lee", avatar_url: null };
        return { channel_id: `c00000${20 + n}-0000-4000-8000-000000000000`, room_kind: "person", dm_people: [other], dm_other_count: 1, last_message_at: at, can_post: true, can_post_code: null, ...extra } as SidebarRow;
    }

    const alias = (n: number): string => `a00000${20 + n}-0000-4000-8000-000000000000`;
    const none = (): boolean => false;

    test("are the other people of two-person conversations, newest first, at most five", () => {
        const rows = [1, 2, 3, 4, 5, 6].map(n => dm(n, `2026-11-${10 + n}T09:00:00Z`));

        expect(recentPeople(rows, none, []).map(p => p.person_alias_guid)).toEqual([6, 5, 4, 3, 2].map(alias));
        expect(recentPeople(rows, none, [])[0]).toEqual({ person_alias_guid: alias(6), nick_name: "Nick6", last_name: "Lee", avatar_url: null, campus_id: null });
    });

    test("leave out groups and channels", () => {
        const group = { ...dm(2, "2026-11-20T09:00:00Z"), room_kind: "group", dm_other_count: 2 } as SidebarRow;
        const channel = { ...dm(3, "2026-11-21T09:00:00Z"), room_kind: "channel", dm_people: null } as SidebarRow;

        expect(recentPeople([dm(1, "2026-11-10T09:00:00Z"), group, channel], none, []).map(p => p.person_alias_guid)).toEqual([alias(1)]);
    });

    test("leave out a person no longer listed or blocked either way, a person the reader blocked, and a person already chosen", () => {
        const rows = [
            dm(1, "2026-11-11T09:00:00Z", { can_post: false, can_post_code: "authz.dm_unavailable" }),
            dm(2, "2026-11-12T09:00:00Z", { can_post: false, can_post_code: "authz.dm_blocked" }),
            dm(3, "2026-11-13T09:00:00Z"),
            dm(4, "2026-11-14T09:00:00Z"),
            dm(5, "2026-11-15T09:00:00Z")
        ];

        expect(recentPeople(rows, guid => guid === alias(3), [alias(4)]).map(p => p.person_alias_guid)).toEqual([alias(5)]);
    });

    test("keep a person whose conversation is only read-only or under maintenance", () => {
        const rows = [dm(1, "2026-11-11T09:00:00Z", { can_post: false, can_post_code: "rpc.read_only" })];

        expect(recentPeople(rows, none, []).map(p => p.person_alias_guid)).toEqual([alias(1)]);
    });
});

// A forward to a person, and a reply in a direct message to a channel message's author, reach the
// one conversation the reader has with that person: the one they share, or one Rock starts. A
// conversation Rock answers as still being made is looked for again, a few times, until the
// platform holds it; nothing is opened and nothing is sent here, which is the caller's to do.
describe("reaching a person's direct message", () => {
    const instant = { sleep: async () => undefined, retryDelay: () => ({ baseMs: 1, capMs: 1 }), random: () => 0 };

    test("finds the conversation already shared, starting none", async () => {
        const { calls, dependencies } = setup({ findConversation: async people => {
            calls.push(`find ${people.join(" ")}`);
            return { ok: true, channelId: existing.toUpperCase() };
        } });

        const reached = await createDirectMessages(dependencies).reach(person(2));

        expect(reached).toEqual({ ok: true, channelId: existing });
        expect(calls).toEqual([`find ${person(2).person_alias_guid}`]);
    });

    test("asks Rock to start one when none is shared, and answers the conversation Rock made", async () => {
        const { calls, dependencies } = setup();

        expect(await createDirectMessages(dependencies).reach(person(2))).toEqual({ ok: true, channelId: created });
        expect(calls).toEqual(["find 1", "start 1"]);
    });

    test("waits for a conversation Rock is still making until the platform holds it", async () => {
        let finds = 0;
        const { calls, dependencies } = setup({
            ...instant,
            findConversation: async () => {
                calls.push("find");
                finds++;
                return { ok: true, channelId: finds >= 3 ? created : null };
            },
            startConversation: async () => {
                calls.push("start");
                return { code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null };
            }
        });

        expect(await createDirectMessages(dependencies).reach(person(2))).toEqual({ ok: true, channelId: created });
        expect(calls).toEqual(["find", "start", "find", "find"]);
    });

    // Each failure carries what ended it with its words, so the caller's notice can be left to the
    // whole chat's connection state when that explains it, and drawn when it is Rock's own refusal.
    test("says why when Rock refuses, when the platform never holds it, and when the look fails", async () => {
        const refusing = setup({ startConversation: async () => ({ code: "door.refused", channelGuid: null, isPending: false, message: "Lee isn't taking messages.", personAliasGuid: null }) });
        expect(await createDirectMessages(refusing.dependencies).reach(person(2))).toEqual({
            ok: false,
            text: "Lee isn't taking messages.",
            error: { code: "door.refused", severity: "permission", text: "Lee isn't taking messages." }
        });

        const never = setup({ ...instant, startConversation: async () => ({ code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null }) });
        // the platform answered every look, so the connection explains nothing here
        expect(await createDirectMessages(never.dependencies).reach(person(2))).toEqual({
            ok: false,
            text: expect.stringContaining("Couldn't start the conversation."),
            error: { code: "door.pending", severity: "failed" }
        });

        const failing = setup({ findConversation: async () => ({ ok: false, error: { code: "rpc.transport", severity: "failed" } }) });
        expect(await createDirectMessages(failing.dependencies).reach(person(2))).toEqual({ ok: false, text: expect.any(String), error: { code: "rpc.transport", severity: "failed" } });
    });

    test("a Rock that never answered is a failure the connection may explain, as one that could not be asked is", async () => {
        const unanswered = setup({ startConversation: async () => ({ code: "door.unreachable", channelGuid: null, isPending: false, message: null, personAliasGuid: null }) });
        expect(await createDirectMessages(unanswered.dependencies).reach(person(2))).toEqual({
            ok: false,
            text: expect.stringContaining("Couldn't start the conversation."),
            error: { code: "door.unreachable", severity: "failed", text: null }
        });

        const thrown = setup({ startConversation: async () => {
            throw new TypeError("Failed to fetch");
        } });
        expect(await createDirectMessages(thrown.dependencies).reach(person(2))).toEqual({
            ok: false,
            text: expect.stringContaining("Couldn't start the conversation."),
            error: { code: "door.unreachable", severity: "failed", text: null }
        });
    });

    // The connection can drop while the platform is waited for, the longest part of a start.
    test("a conversation Rock is still making whose last look could not reach the platform carries that look's failure", async () => {
        let finds = 0;
        const { dependencies } = setup({
            ...instant,
            findConversation: async () => {
                finds++;
                return finds === 1 ? { ok: true, channelId: null } : { ok: false, error: { code: "rpc.transport", severity: "failed" } };
            },
            startConversation: async () => ({ code: "ok", channelGuid: created, isPending: true, message: null, personAliasGuid: null })
        });

        expect(await createDirectMessages(dependencies).reach(person(2))).toEqual({
            ok: false,
            text: expect.stringContaining("Couldn't start the conversation."),
            error: { code: "rpc.transport", severity: "failed" }
        });
        expect(finds).toBe(reachLooks);
    });
});
