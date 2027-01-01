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
// Random runs of one person's tabs on one conversation: typing, deleting, sending, scheduling, first
// messages others join, moving between tabs and closing one at any step, on a device that may be full
// or emptied on the way. Each run is made by its number alone, so one that fails fails again. Every
// word typed is one of its own. At the end each stands once: in the box, on a message not sent, in New
// message or with the platform; and none has reached people it was not written to.
import { createDrafts, Drafts, peoplePlace } from "../../../../../src/Communication/Chat/ChatShell/composables/useDrafts.partial";
import { createSender, peopleChangedCode, Sender, SendResult } from "../../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";
import { PersonRow } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const room = "c0000001-0000-4000-8000-000000000000";
const me = "a0000001-0000-4000-8000-000000000000";
const ben: PersonRow[] = [{ person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Ben", last_name: "Okafor", avatar_url: null }];
const toBen = peoplePlace(ben);
const thread = `${room}/40`;
const draftKey = (place: string): string => `rock-chat:draft:tenant:${me}:${place}`;

type Kind = {
    tabs: number;

    /** Whether the device takes nothing more from some step on. */
    isFull?: boolean;

    /** Whether others join at once, so every message meant for Ben alone is refused; and more are written to Ben. */
    hasJoined?: boolean;

    /** Whether the browser lets a tab be left without telling it, so what was typed there is still to be written. */
    isLeftUntold?: boolean;

    /** Whether a page of the version before opens on the way, which clears every key it does not know, and sends what the conversation's box holds. */
    hasOlder?: boolean;

    /** Whether the browser refuses to have the storage read or written for some steps. */
    isBlocked?: boolean;

    /** Whether the device's storage is emptied once on the way, and whether the pages are told. */
    emptied?: "told" | "untold";
};

type Tab = { drafts: Drafts, sender: Sender, stop: () => void };

type Outcome = { lost: string[], doubled: string[], strayed: string[], log: string[] };

/**
 * How late a tab may hear of another's write, in milliseconds. A browser took 0.2 at most for nineteen in twenty.
 * Nobody goes to another tab and acts there sooner, but answers come to the tabs behind at any moment.
 */
const late = 150;

const wordsIn = (text: string): string[] => text.match(/w\d+/g) ?? [];

/** One run, wholly made by its number. */
async function run(seed: number, kind: Kind): Promise<Outcome> {
    let state = seed * 7919;
    const pick = (n: number): number => Math.floor((state = (state * 1103515245 + 12345) % 2147483648) / 2147483648 * n);
    const items = new Map<string, string>();
    const listeners: Array<((event: unknown) => void) | undefined> = [];
    const log: string[] = [];
    const tabs: Tab[] = [];
    let clock = 0;
    let ids = 0;
    let capacity = Infinity;
    let isBlocked = false;
    const size = (): number => Array.from(items.values()).reduce((sum, value) => sum + value.length, 0);

    /** What the platform took, by its key: a repeat under a key is the same message. */
    const placed = new Map<string, string>();
    const typed: string[] = [];
    const deleted = new Set<string>();

    /** Words that may go to Ben alone, as every tab can know or, under its number, one alone; and those of a page closed after it said it could not keep them. */
    const forBen = new Set<string>();
    const given = new Set<string>();

    /** Words some page said it could not keep, which another may show again: twice on the screen can be deleted, and gone is gone. */
    const unkept = new Set<string>();
    const strayed: string[] = [];

    /** The messages refused, because others had joined or only leaders post, and refused however often they are tried. */
    const refused = new Set<string>();

    /** How many writes another tab has yet to hear of. */
    let unheard = 0;

    const newId = (): string => `d0000000-0000-4000-8000-${String(++ids).padStart(12, "0")}`;

    async function wait(ms: number): Promise<void> {
        clock += ms;
        await jest.advanceTimersByTimeAsync(ms);
    }

    function take(index: number, body: string, key: string, people?: PersonRow[]): void {
        if (!placed.has(key)) {
            placed.set(key, body);
            if (!people) {
                strayed.push(...wordsIn(body).filter(word => forBen.has(word) || forBen.has(`${index}:${word}`)));
            }
        }
    }

    function answer(index: number, isHeard: boolean, body: string, key: string, people?: PersonRow[]): SendResult {
        const how = kind.hasJoined && people ? 1 : pick(5);
        log.push(`${clock} tab ${index} hears ${how} of ${JSON.stringify(body)}`);
        if (how === 0) {
            // it never went, or only its answer was lost
            if (pick(2) && !refused.has(key)) {
                take(index, body, key, people);
            }
            return { ok: false, error: { code: "rpc.transport", severity: "failed" } };
        }
        if ((how === 1 || refused.has(key)) && people && !placed.has(key)) {
            refused.add(key);
            if (isHeard) {
                // Others had joined: what the device holds beside it is for Ben from now, and what was typed in a tab once that
                // tab hears. A message the device had no room for, or may not be asked about, is known to its own tab alone.
                const isShared = !isBlocked && Array.from(items.values()).some(value => value.includes(key));
                const keep = (words: string[]): void => words.forEach(word => forBen.add(isShared ? word : `${index}:${word}`));
                // but for the words of a request that is out, which was made before
                const wordsOf = ({ text, later }: { text?: string, later?: { asked?: object } }): string[] => later?.asked ? [] : wordsIn(text ?? "");
                keep([room, thread].flatMap(place => wordsOf(JSON.parse(items.get(draftKey(place)) ?? "{}"))));
                const inBoxes = (): string[] => tabs.filter((_tab, other) => isShared || other === index).flatMap(tab => [room, thread].map(tab.drafts.of)).flatMap(wordsOf);
                const then = inBoxes();
                setTimeout(() => keep(inBoxes().filter(word => then.includes(word))), late);
            }
            return { ok: false, error: { code: peopleChangedCode, severity: "failed" } };
        }
        if ((how === 2 || refused.has(key)) && !people && !placed.has(key)) {
            refused.add(key);
            return { ok: false, error: { code: "authz.leaders_only", severity: "permission", text: "Leaders post here." } };
        }
        take(index, body, key, people);
        return { ok: true, id: placed.size, createdAt: "2026-12-31T00:00:00Z" };
    }

    function open(index: number): Tab {
        const tell = (key: string, newValue: string | null): void => {
            for (let other = 0; other < kind.tabs; other++) {
                if (other !== index) {
                    unheard++;
                    setTimeout(() => {
                        unheard--;
                        listeners[other]?.({ key, newValue });
                    }, 1 + pick(late - 1));
                }
            }
        };
        const drafts = createDrafts({
            storage: {
                get length() { return items.size; },
                key: at => Array.from(items.keys())[at] ?? null,
                getItem: key => {
                    if (isBlocked) {
                        throw new Error("SecurityError");
                    }
                    return items.get(key) ?? null;
                },
                setItem: (key, value) => {
                    const held = items.get(key)?.length ?? 0;
                    if (isBlocked || value.length > held && size() - held + value.length > capacity) {
                        throw new Error("QuotaExceededError");
                    }
                    if (items.get(key) !== value) {
                        items.set(key, value);
                        tell(key, value);
                    }
                },
                removeItem: key => {
                    if (items.delete(key)) {
                        tell(key, null);
                    }
                }
            },
            tenantId: "tenant", personAliasGuid: me, signInMark: () => ({ owner: me, kept: true }), now: () => 1e12 + clock,
            window: { addEventListener: (type, listener) => void (type === "storage" && (listeners[index] = listener)), removeEventListener: () => undefined },
            onUnsent: (place, sends) => tab.sender.follow(place, sends)
        });
        const sender = createSender({
            drafts,
            personAliasGuid: me,
            newLocalId: newId,
            motion: { sent: () => undefined },
            mask: (message: unknown) => message,
            timelines: { upsert: () => undefined, copies: () => [], revisions: { register: () => undefined, ledger: new Map() } },
            send: (_channelId: string, body: string, key: string, _reply: unknown, _quoted: unknown, _files: unknown, _kind: unknown, people?: PersonRow[]) =>
                new Promise<SendResult>(resolve => setTimeout(() => {
                    // a page closed since hears nothing
                    const isHeard = tabs[index] === tab;
                    const result = answer(index, isHeard, body, key, people);
                    if (isHeard) {
                        resolve(result);
                    }
                }, 20 + pick(pick(2) ? 200 : 900))),
            // as the shell gives words back, to New message or to their box
            onHandBack: row => {
                if (drafts.holdsSend(row)) {
                    drafts.append(row.errorCode === peopleChangedCode ? toBen : row.parentId ? thread : room, row.body);
                    if (row.people && row.errorCode !== peopleChangedCode) {
                        drafts.keepFor(row);
                    }
                }
                sender.discard(row.localId);
            }
        } as unknown as Parameters<typeof createSender>[0]);
        const tab: Tab = {
            drafts, sender,
            stop: () => {
                drafts.stop();
                sender.stop();
                listeners[index] = undefined;
            }
        };
        // what no open page has read goes with the storage, so each has every box open
        [room, thread, toBen].forEach(drafts.of);
        return tab;
    }

    /** Leaves a tab, which writes its words. One that cannot keep them says so, and the person is asked before it closes. */
    function leave({ drafts, sender }: Tab, isClosing: boolean): void {
        if (isClosing || !kind.isLeftUntold) {
            drafts.flush();
        }
        if (!drafts.isKept) {
            [drafts.of(room).text, drafts.of(thread).text, drafts.of(room).later?.returned ?? "", drafts.of(toBen).text, ...sender.pending(room).map(row => row.body)]
                .flatMap(wordsIn).forEach(word => (isClosing ? given : unkept).add(word));
        }
    }

    for (let index = 0; index < kind.tabs; index++) {
        tabs.push(open(index));
    }
    let active = 0;
    for (let step = 0; step < 24; step++) {
        if (kind.tabs > 1 && !pick(5)) {
            leave(tabs[active], false);
            active = pick(kind.tabs);
            await wait(200 + pick(400));
        }
        const { drafts, sender } = tabs[active];
        const box = pick(3) ? room : thread;
        const { text, later, people } = drafts.of(box);
        const act = kind.hasJoined && !pick(4) ? 8 + pick(2) : pick(14);
        const note = (what: string): void => void log.push(`${clock} tab ${active} ${what} ${JSON.stringify(text)}${box === thread ? " in the thread" : ""}`);
        if (act === 10) {
            note("closes and opens again with");
            leave(tabs[active], true);
            tabs[active].stop();
            tabs[active] = open(active);
        }
        else if (act === 11) {
            note("tries again beside");
            void sender.retryAll(sender.pending(room).filter(row => row.status === "failed").map(row => row.localId));
        }
        else if (later?.asked) {
            // the box is locked until the request is answered
        }
        else if (act < 6) {
            const word = `w${typed.length + 1}`;
            typed.push(word);
            note(`types ${word} after`);
            if (people && text.trim()) {
                forBen.add(word);
            }
            drafts.write(box, text ? `${text}${pick(4) ? " " : "\n\n"}${word}` : word);
        }
        else if (act === 6 && wordsIn(text).length) {
            const word = wordsIn(text).pop() as string;
            deleted.add(word);
            note(`deletes ${word} from`);
            drafts.write(box, text.replace(new RegExp(`\\s*\\b${word}\\b`), ""));
        }
        else if (act < 8 && text.trim()) {
            note("sends");
            void sender.send(room, text, undefined, box === thread ? { parentId: 40, isShownInChannel: false } : undefined, undefined, undefined, undefined, () => drafts.write(box, ""));
        }
        else if (act === 8) {
            const word = `w${typed.length + 1}`;
            typed.push(word);
            const { text: first } = drafts.of(toBen);
            log.push(`${clock} tab ${active} types ${word} to Ben after ${JSON.stringify(first)}`);
            drafts.write(toBen, first ? `${first} ${word}` : word);
        }
        else if (act === 9 && drafts.of(toBen).text.trim()) {
            // New message, to people who have a conversation: the words wait under their key until their row is up
            const { text: body } = drafts.of(toBen);
            log.push(`${clock} tab ${active} sends to Ben ${JSON.stringify(body)}`);
            const key = drafts.attempt(toBen)?.key ?? newId();
            drafts.startAttempt(toBen, { key, body, names: "Ben", people: ben });
            void sender.send(room, body, { localId: key, isLast: true, people: ben });
            drafts.settle(toBen, key);
        }
        else if (act === 12 && box === room && text.trim() && !sender.peopleFor(room)) {
            const id = newId();
            const isTaken = pick(2) === 0;
            const by = active;
            note(`schedules, to be ${isTaken ? "taken" : "refused"},`);
            // behind another tab's request, as the shell leaves it
            drafts.refresh(room);
            if (!drafts.of(room).later?.asked) {
                drafts.setLater(room, { sendAt: "2027-01-01T12:00:00Z", asked: { id, body: text } });
                setTimeout(() => {
                    if (isTaken) {
                        take(by, text, id);
                    }
                    // each page still open asks again until it is told
                    tabs.forEach(tab => tab.drafts.finishLater(room, id, isTaken ? "accepted" : "refused"));
                }, 20 + pick(600));
            }
        }
        if (kind.isFull && step === 8) {
            log.push(`${clock} the device takes nothing more`);
            capacity = size();
        }
        if (kind.isBlocked && (step === 12 || step === 16)) {
            isBlocked = step === 12;
            log.push(`${clock} the storage can ${isBlocked ? "not " : ""}be read`);
        }
        if (kind.hasOlder && step === 12) {
            leave(tabs[active], false);
            Array.from(items.keys()).filter(key => key.startsWith("rock-chat:draft:") && !key.startsWith(draftKey(""))).forEach(key => items.delete(key));
            const held = JSON.parse(items.get(draftKey(room)) ?? "null");
            if (held?.text.trim() && !held.later) {
                log.push(`${clock} an older page sends ${JSON.stringify(held.text)}`);
                take(active, held.text, newId(), held.people);
                const rest = held.unsent?.length ? JSON.stringify({ ...held, text: "", people: undefined }) : null;
                if (rest) {
                    items.set(draftKey(room), rest);
                }
                else {
                    items.delete(draftKey(room));
                }
                listeners.forEach(listener => listener?.({ key: draftKey(room), newValue: rest }));
            }
        }
        if (kind.emptied && step === 12) {
            // what a tab has not heard of yet is nowhere else
            while (unheard > 0) {
                await wait(1);
            }
            log.push(`${clock} the storage is emptied`);
            items.clear();
            if (kind.emptied === "told") {
                listeners.forEach(listener => setTimeout(() => listener?.({ key: null, newValue: null }), 1 + pick(late - 1)));
            }
        }
        // many steps come right behind another, before anybody has heard of it
        await wait(pick(2) ? pick(20) : 20 + pick(500));
    }
    await wait(5000);
    tabs.forEach(tab => {
        leave(tab, true);
        tab.stop();
    });

    // what a page opened next finds
    const last = open(0);
    const { text, later } = last.drafts.of(room);
    const rows = last.sender.pending(room).filter(row => !placed.has(row.localId)).map(row => row.body);
    const boxes = [text, later?.returned ?? "", last.drafts.of(thread).text, last.drafts.of(toBen).text];
    last.stop();
    log.push(`left ${JSON.stringify({ boxes, rows, placed: [...placed.values()] })}`);
    const all = [...boxes, ...rows, ...placed.values()].flatMap(wordsIn);
    const count = (word: string): number => all.filter(one => one === word).length;
    return {
        lost: typed.filter(word => !deleted.has(word) && !given.has(word) && !count(word)),
        // typing not yet written goes on from words sent in another tab since, and tabs that cannot read the storage share nothing
        doubled: kind.isLeftUntold || kind.isBlocked ? [] : typed.filter(word => !given.has(word) && !unkept.has(word) && count(word) > 1),
        strayed, log
    };
}

describe("one person's tabs on one conversation, in random runs", () => {
    beforeEach(() => void jest.useFakeTimers());
    afterEach(() => void jest.useRealTimers());

    test.each<[string, number, Kind]>([
        ["one tab", 100, { tabs: 1 }],
        ["two tabs", 300, { tabs: 2 }],
        ["three tabs", 700, { tabs: 3 }],
        ["two tabs on a device that fills", 300, { tabs: 2, isFull: true }],
        ["two tabs on a device that fills while others join", 300, { tabs: 2, isFull: true, hasJoined: true }],
        ["two tabs left with words still to write", 300, { tabs: 2, isLeftUntold: true }],
        ["two tabs and a page of the version before", 200, { tabs: 2, hasOlder: true }],
        ["two tabs whose storage cannot be read for a while", 300, { tabs: 2, isBlocked: true }],
        ["two tabs whose storage is emptied", 200, { tabs: 2, emptied: "told" }],
        ["two tabs not told that their storage is emptied", 200, { tabs: 2, emptied: "untold" }]
    ])("%s: no word is lost, doubled or sent to others than chosen, in %i runs", async (_name, runs, kind) => {
        const wrong: Array<Outcome & { seed: number }> = [];
        for (let seed = 1; seed <= runs; seed++) {
            const outcome = await run(seed, kind);
            if (outcome.lost.length + outcome.doubled.length + outcome.strayed.length > 0) {
                wrong.push({ seed, ...outcome });
            }
        }
        // the first one's steps are enough to follow it by
        expect({ runs: wrong.length, first: wrong[0] }).toEqual({ runs: 0, first: undefined });
        // hundreds of runs are work for the processor alone, which a busy machine shares
    }, 30_000);
});
