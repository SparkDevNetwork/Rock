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
// Drafts: what a person typed and has not sent, one per conversation and one per thread, kept on
// this device across a reload for the signed-in person. A draft is written to the device once
// typing pauses, and when the page goes; it is read from the device the first time its place is
// asked for, so the box draws it on its first frame. An emptied box, a send included, removes it.
// Drafts older than 30 days are dropped, and past 50 the oldest go. Rock's sign-out takes away a
// mark the block sets, and a block that finds the mark gone forgets every draft on the device
// before reading any. Storage that is missing, blocked or full keeps drafts for the page only.
import { watchEffect } from "vue";
import { createScheduled } from "../../../../../src/Communication/Chat/ChatShell/composables/useScheduled.partial";
import { botPlace, createDrafts, DraftStorage, peoplePlace } from "../../../../../src/Communication/Chat/ChatShell/composables/useDrafts.partial";

const tenant = "T0000001-0000-4000-8000-000000000000";
const jordan = "A0000001-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";
const team = "c0000001-0000-4000-8000-000000000000";
const youth = "c0000002-0000-4000-8000-000000000000";

const day = 24 * 60 * 60 * 1000;

/** Whether a key is a draft's. The person's own, with no place after it, is the mark that tells storage emptied from a draft deleted. */
const isDraft = (key: string): boolean => /^rock-chat:draft:[^:]+:[^:]+:/.test(key);

/** The device's storage as a browser keeps it, with every call counted. */
function memoryStorage(): DraftStorage & { items: Map<string, string>, writes: number } {
    const items = new Map<string, string>();
    const storage = {
        items,
        writes: 0,
        get length(): number {
            return items.size;
        },
        key: (index: number): string | null => Array.from(items.keys())[index] ?? null,
        getItem: (key: string): string | null => items.get(key) ?? null,
        setItem: (key: string, value: string): void => {
            storage.writes += isDraft(key) ? 1 : 0;
            items.set(key, value);
        },
        removeItem: (key: string): void => {
            items.delete(key);
        }
    };
    return storage;
}

/** Only Rock changes which person's sign-in the browser carries. */
function mark(isSet = true, owner = jordan) {
    return () => isSet ? { owner: owner.toLowerCase(), kept: true } : null;
}

/** How many drafts a device holds. */
function draftCount(storage: { items: Map<string, string> }): number {
    return Array.from(storage.items.keys()).filter(isDraft).length;
}

function storedKey(place: string, person = jordan): string {
    return `rock-chat:draft:${tenant.toLowerCase()}:${person.toLowerCase()}:${place}`;
}

let now = Date.UTC(2026, 9, 27, 12);

function drafts(storage: DraftStorage | null, signInMark = mark()): ReturnType<typeof createDrafts> {
    return createDrafts({ storage, tenantId: tenant, personAliasGuid: jordan, signInMark, now: () => now });
}

beforeEach(() => {
    jest.useFakeTimers();
    now = Date.UTC(2026, 9, 27, 12);
});

afterEach(() => {
    jest.useRealTimers();
});

describe("a draft in memory", () => {
    test("belongs to its place: a conversation's text is not another's, nor its thread's", () => {
        const d = drafts(memoryStorage());

        d.write(team, "hello team");

        expect(d.of(team).text).toBe("hello team");
        expect(d.of(youth).text).toBe("");
        expect(d.of(`${team}/40`).text).toBe("");
    });

    test("keeps each chip's name and photo with its text, once per person", () => {
        const d = drafts(memoryStorage());

        d.addMention(team, { type: "mention", text: "@Anna Kim", person_alias_guid: anna, avatar_url: "https://x/anna.jpg" });
        d.addMention(team, { type: "mention", text: "@Anna Kim", person_alias_guid: anna.toUpperCase(), avatar_url: "https://x/anna.jpg" });
        d.write(team, `Thanks <@${anna}>`);

        expect(d.of(team).mentions).toEqual([{ type: "mention", text: "@Anna Kim", person_alias_guid: anna, avatar_url: "https://x/anna.jpg" }]);
    });

    test("takes held text after what is already there, a blank line between", () => {
        const d = drafts(memoryStorage());

        d.append(team, "refused once");
        expect(d.of(team).text).toBe("refused once");

        d.append(team, "refused again");
        expect(d.of(team).text).toBe("refused once\n\nrefused again");
    });

    test("keeps a thread reply's also-send choice for its place, off until chosen", () => {
        const d = drafts(memoryStorage());
        expect(d.of(team).isAlsoSent).toBe(false);

        d.setAlsoSent(team, true);

        expect(d.of(team).isAlsoSent).toBe(true);
    });
});

describe("a draft on the device", () => {
    test("is written once typing pauses, not on each keystroke", () => {
        const storage = memoryStorage();
        const d = drafts(storage);

        d.write(team, "h");
        d.write(team, "he");
        d.write(team, "hel");
        jest.advanceTimersByTime(299);
        expect(storage.writes).toBe(0);

        jest.advanceTimersByTime(1);
        expect(storage.writes).toBe(1);
        expect(JSON.parse(storage.items.get(storedKey(team)) ?? "null")).toMatchObject({ text: "hel", at: now });
    });

    test("is written at once when the page goes", () => {
        const storage = memoryStorage();
        const listeners = new Map<string, () => void>();
        const page = { addEventListener: (type: string, listener: () => void) => listeners.set(type, listener), removeEventListener: jest.fn() };
        const d = createDrafts({ storage, tenantId: tenant, personAliasGuid: jordan, signInMark: mark(), now: () => now, window: page });

        d.write(team, "hello");
        listeners.get("pagehide")?.();

        expect(JSON.parse(storage.items.get(storedKey(team)) ?? "null")?.text).toBe("hello");
    });

    test("is written at once when the shell stops", () => {
        const storage = memoryStorage();
        const d = drafts(storage);

        d.write(team, "hello");
        d.stop();

        expect(JSON.parse(storage.items.get(storedKey(team)) ?? "null")?.text).toBe("hello");
    });

    test("comes back on the next page, chips and all, read only when its place is first asked for", () => {
        const storage = memoryStorage();
        const first = drafts(storage);
        first.addMention(team, { type: "mention", text: "@Anna Kim", person_alias_guid: anna, avatar_url: null });
        first.write(team, `Thanks <@${anna}>`);
        first.stop();

        const read = jest.fn();
        const getItem = storage.getItem;
        storage.getItem = key => (isDraft(key) && read(key), getItem(key));
        const next = drafts(storage);
        expect(read).not.toHaveBeenCalled();

        expect(next.of(team)).toEqual({ text: `Thanks <@${anna}>`, mentions: [{ type: "mention", text: "@Anna Kim", person_alias_guid: anna, avatar_url: null }], isAlsoSent: false });
        next.of(team);
        expect(read).toHaveBeenCalledTimes(1);
    });

    test("keeps only the chips its text still holds", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.addMention(team, { type: "mention", text: "@Anna Kim", person_alias_guid: anna, avatar_url: null });
        d.addMention(team, { type: "mention", text: "@all", all: true });
        d.write(team, "<@all> rehearsal moved");
        d.stop();

        expect(JSON.parse(storage.items.get(storedKey(team)) ?? "null")?.mentions).toEqual([{ type: "mention", text: "@all", all: true }]);
    });

    test("is removed when the box is emptied, as a send empties it", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.write(team, "hello");
        jest.advanceTimersByTime(300);

        d.write(team, "");
        jest.advanceTimersByTime(300);

        expect(storage.items.has(storedKey(team))).toBe(false);
    });

    test("of white space alone is no draft", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.write(team, "  \n ");
        d.stop();

        expect(storage.items.has(storedKey(team))).toBe(false);
    });

    test("is kept for its person: another person on the device does not see it", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.write(team, "hello");
        d.stop();

        const other = createDrafts({ storage, tenantId: tenant, personAliasGuid: anna, signInMark: mark(true, anna), now: () => now });
        expect(other.of(team).text).toBe("");
    });

    test("older than 30 days is dropped as it is read", () => {
        const storage = memoryStorage();
        storage.items.set(storedKey(team), JSON.stringify({ text: "old", mentions: [], at: now - 31 * day }));

        expect(drafts(storage).of(team).text).toBe("");
        expect(storage.items.has(storedKey(team))).toBe(false);
    });

    test("past 50, the oldest go, and any older than 30 days, when the page first writes one", () => {
        const storage = memoryStorage();
        for (let i = 0; i < 50; i++) {
            storage.items.set(storedKey(`room-${i}`), JSON.stringify({ text: `draft ${i}`, mentions: [], at: now - (50 - i) * 60_000 }));
        }
        storage.items.set(storedKey("stale"), JSON.stringify({ text: "stale", mentions: [], at: now - 40 * day }));
        storage.items.set("rock-chat:last-channel:x:y", team);

        const d = drafts(storage);
        d.write(team, "newest");
        jest.advanceTimersByTime(300);

        const kept = Array.from(storage.items.keys()).filter(isDraft);
        expect(kept).toHaveLength(50);
        expect(kept).toContain(storedKey(team));
        expect(kept).not.toContain(storedKey("room-0"));
        expect(kept).not.toContain(storedKey("stale"));
        expect(storage.items.get("rock-chat:last-channel:x:y")).toBe(team);
    });
});

describe("a bot's words, which the Chat Bots page keeps beside chat's own", () => {
    const place = botPlace("b1");
    const toTeam = { channelId: team, at: null };
    const toYouth = { channelId: youth, at: "2026-12-16T09:00" };
    const attempt = { key: "k1", body: "half a post", names: "" };

    test("come back with where they go, and hold up nothing of chat's", () => {
        const storage = memoryStorage();
        const page = drafts(storage);
        page.write(place, "half a post");
        page.setPlan(place, toYouth);
        page.startAttempt(place, attempt);

        const chat = drafts(storage);
        expect([page.hasWords, chat.hasWords, chat.attempts()]).toEqual([false, false, []]);
        expect(chat.of(place)).toMatchObject({ text: "half a post", plan: toYouth, attempt: { key: "k1" } });
    });

    test("never come back going where they went before from a device too full to say so", () => {
        const storage = memoryStorage();
        const page = drafts(storage);
        page.write(place, "half a post");
        page.setPlan(place, toTeam);
        storage.setItem = () => {
            throw new Error("full");
        };

        page.setPlan(place, toYouth);

        expect(page.of(place)).toMatchObject({ text: "half a post", plan: toYouth });
        expect(drafts(storage).of(place).text).toBe("");
    });

    test("take a new time with the newest words another tab wrote for the same channel", () => {
        const storage = memoryStorage();
        const page = drafts(storage);
        page.write(place, "half a post");
        page.setPlan(place, toTeam);
        const other = drafts(storage);
        other.write(place, "a whole post");
        other.stop();

        page.setPlan(place, { at: toYouth.at });

        expect(drafts(storage).of(place)).toMatchObject({ text: "a whole post", plan: { channelId: team, at: toYouth.at } });
    });

    test("sent, take their time with them and leave the channel for the next", () => {
        const page = drafts(memoryStorage());
        page.setPlan(place, toYouth);
        page.startAttempt(place, attempt);

        page.settle(place, "k1");

        expect(page.of(place)).toMatchObject({ text: "", plan: { channelId: youth, at: null } });
    });

    test("are cleared only by the send of them, by its key", () => {
        const page = drafts(memoryStorage());
        page.setPlan(place, toTeam);
        page.startAttempt(place, attempt);
        page.release(place, "k1");
        page.settle(place, "k1");
        expect(page.of(place)).toMatchObject({ text: "half a post", attempt: undefined });

        page.startAttempt(place, attempt);
        page.setPlan(place, toYouth);
        page.settle(place, "k1");
        expect(page.of(place)).toMatchObject({ text: "half a post", plan: toYouth, attempt: undefined });
    });

    test("go with the person, where they go too", () => {
        const signedIn = { owner: jordan.toLowerCase(), kept: true };
        const page = drafts(memoryStorage(), () => signedIn);
        page.write(place, "half a post");
        page.setPlan(place, toTeam);
        signedIn.owner = anna;

        page.checkOwner();

        expect(page.of(place)).toMatchObject({ text: "", plan: undefined });
    });
});

describe("after Rock's sign-out", () => {
    test("every draft on the device is forgotten before any is read and the mark stays absent", () => {
        const storage = memoryStorage();
        storage.items.set(storedKey(team), JSON.stringify({ text: "the last person's", mentions: [], at: now }));
        storage.items.set(storedKey(team, anna), JSON.stringify({ text: "someone else's", mentions: [], at: now }));
        storage.items.set("rock-chat:last-channel:x:y", team);
        const signInMark = mark(false);

        const d = drafts(storage, signInMark);

        expect(Array.from(storage.items.keys())).toEqual(["rock-chat:last-channel:x:y"]);
        expect(signInMark()).toBeNull();
        expect(d.of(team).text).toBe("");
    });

    test("with the mark kept, nothing is forgotten", () => {
        const storage = memoryStorage();
        storage.items.set(storedKey(team), JSON.stringify({ text: "mine", mentions: [], at: now }));

        expect(drafts(storage, mark(true)).of(team).text).toBe("mine");
    });
});

describe("another person signed in on this device", () => {
    test("forgets every draft not this person's, with the mark still set, as a sign-out Rock never saw", () => {
        const storage = memoryStorage();
        storage.items.set(storedKey(team, anna), JSON.stringify({ text: "the last person's", mentions: [], at: now }));
        storage.items.set(`rock-chat:draft:other-church:${jordan.toLowerCase()}:${team}`, JSON.stringify({ text: "another church's", mentions: [], at: now }));
        storage.items.set(storedKey(youth), JSON.stringify({ text: "mine", mentions: [], at: now }));
        storage.items.set("rock-chat:last-channel:x:y", team);

        const d = drafts(storage, mark(true));

        expect(Array.from(storage.items.keys()).sort()).toEqual(["rock-chat:last-channel:x:y", storedKey(youth)].sort());
        expect(d.of(youth).text).toBe("mine");
    });
});

describe("in two tabs of the same person", () => {
    /** The page's window, through which a test writes as another tab does: to the device, and then the event. */
    function page(items?: Map<string, string>): { addEventListener: jest.Mock, removeEventListener: jest.Mock, send: (key: string | null, newValue: string | null) => void } {
        const listeners = new Map<string, Set<(event: unknown) => void>>();
        return {
            addEventListener: jest.fn((type: string, listener: (event: unknown) => void) => {
                if (!listeners.has(type)) {
                    listeners.set(type, new Set());
                }
                listeners.get(type)?.add(listener);
            }),
            removeEventListener: jest.fn((type: string, listener: (event: unknown) => void) => {
                listeners.get(type)?.delete(listener);
            }),
            send: (key, newValue) => {
                if (key !== null && newValue !== null) {
                    items?.set(key, newValue);
                }
                else if (key !== null) {
                    items?.delete(key);
                }
                else {
                    items?.clear();
                }
                listeners.get("storage")?.forEach(listener => listener({ key, newValue }));
            }
        };
    }

    function tab(storage: DraftStorage, window: ReturnType<typeof page>): ReturnType<typeof createDrafts> {
        return createDrafts({ storage, tenantId: tenant, personAliasGuid: jordan, signInMark: mark(), window, now: () => now });
    }

    test("words in a place not opened here count, as the device and the other tab leave them", () => {
        const storage = memoryStorage();
        storage.items.set(storedKey(`${youth}:42`), JSON.stringify({ text: "hello", mentions: [], at: now }));
        const window = page(storage.items);
        const d = tab(storage, window);
        expect(d.hasWords).toBe(true);

        storage.items.delete(storedKey(`${youth}:42`));
        window.send(storedKey(`${youth}:42`), null);
        expect(d.hasWords).toBe(false);

        window.send(storedKey(team), JSON.stringify({ text: "there", mentions: [], at: now }));
        expect(d.hasWords).toBe(true);
        window.send(null, null);
        expect(d.hasWords).toBe(false);
    });

    test("a draft drawn before anyone asked whether there are words counts until it is emptied", () => {
        const storage = memoryStorage();
        storage.items.set(storedKey(team), JSON.stringify({ text: "hello", mentions: [], at: now }));
        const d = drafts(storage);
        expect(d.of(team).text).toBe("hello");
        expect(d.hasWords).toBe(true);
        d.write(team, "");
        expect(d.hasWords).toBe(false);
    });

    test("typing tells nobody whether there are words, but for the first of them and the last", () => {
        const d = drafts(memoryStorage());
        const told: boolean[] = [];
        let reads = 0;
        const stop = watchEffect(() => {
            reads++;
            told.push(d.hasWords);
        }, { flush: "sync" });

        "hello there".split("").forEach((_letter, i, all) => d.write(team, all.slice(0, i + 1).join("")));
        d.write(youth, "more");
        d.write(team, "");
        d.write(youth, "");

        expect(told).toEqual([false, true, false]);
        expect(reads).toBe(3);
        stop();
    });

    test("words forgotten with the person's sign-in no longer count", () => {
        let isSignedIn = true;
        const d = createDrafts({ storage: memoryStorage(), tenantId: tenant, personAliasGuid: jordan, signInMark: () => mark(isSignedIn)(), now: () => now });
        d.write(team, "hello");
        expect(d.hasWords).toBe(true);
        isSignedIn = false;
        d.checkOwner();
        expect(d.hasWords).toBe(false);
    });

    test("a draft the other tab changes is shown here while its box is not focused", () => {
        const storage = memoryStorage();
        const window = page(storage.items);
        const d = tab(storage, window);
        expect(d.of(team).text).toBe("");

        window.send(storedKey(team), JSON.stringify({ text: `from the other tab <@${anna}>`, mentions: [{ type: "mention", text: "@Anna Kim", person_alias_guid: anna }], at: now }));

        expect(d.of(team).text).toBe(`from the other tab <@${anna}>`);
        expect(d.of(team).mentions).toEqual([{ type: "mention", text: "@Anna Kim", person_alias_guid: anna }]);
        expect(storage.writes).toBe(0);
    });

    test("a draft the other tab sent is dropped here, so it is never sent twice", () => {
        const storage = memoryStorage();
        storage.items.set(storedKey(team), JSON.stringify({ text: "hello", mentions: [], at: now }));
        const window = page(storage.items);
        const d = tab(storage, window);
        expect(d.of(team).text).toBe("hello");

        storage.items.delete(storedKey(team));
        window.send(storedKey(team), null);

        expect(d.of(team).text).toBe("");
    });

    test("the box being typed in keeps its text, and its next write keeps the other tab's words after it", () => {
        const storage = memoryStorage();
        const window = page(storage.items);
        const d = tab(storage, window);
        d.write(team, "typing here");

        window.send(storedKey(team), JSON.stringify({ text: "from the other tab", mentions: [], at: now }));
        expect(d.of(team).text).toBe("typing here");

        jest.advanceTimersByTime(300);
        expect(JSON.parse(storage.items.get(storedKey(team)) ?? "null")?.text).toBe("typing here\n\nfrom the other tab");
        expect(d.of(team).text).toBe("typing here\n\nfrom the other tab");
    });

    test("once typing is saved, the other tab's changes show again", () => {
        const storage = memoryStorage();
        const window = page(storage.items);
        const d = tab(storage, window);
        expect(d.of(team).text).toBe("");
        d.write(team, "saved here");
        d.flush();

        window.send(storedKey(team), JSON.stringify({ text: "from the other tab", mentions: [], at: now }));

        expect(d.of(team).text).toBe("from the other tab");
    });

    test("another person's or another place's keys change nothing here", () => {
        const storage = memoryStorage();
        const window = page(storage.items);
        const d = tab(storage, window);
        d.write(team, "mine");

        window.send(storedKey(team, anna), JSON.stringify({ text: "anna's", mentions: [], at: now }));
        window.send("rock-chat:last-channel:x:y", youth);

        expect(d.of(team).text).toBe("mine");
    });

    test("keeps at most 50 between them: the oldest go by what storage holds, not what this tab wrote", () => {
        const storage = memoryStorage();
        const d = tab(storage, page());
        d.write(team, "first");
        jest.advanceTimersByTime(300);

        // The other tab writes fifty more, each newer than this tab's first.
        for (let i = 0; i < 50; i++) {
            storage.items.set(storedKey(`room-${i}`), JSON.stringify({ text: `draft ${i}`, mentions: [], at: now + i + 1 }));
        }
        now += 100;
        d.write(youth, "second");
        jest.advanceTimersByTime(300);

        const kept = Array.from(storage.items.keys()).filter(isDraft);
        expect(kept).toHaveLength(50);
        expect(kept).toContain(storedKey(youth));
        expect(kept).not.toContain(storedKey(team));
        expect(kept).not.toContain(storedKey("room-0"));
    });

    test("stops listening when the drafts stop", () => {
        const window = page();
        const d = tab(memoryStorage(), window);

        d.stop();

        expect(window.removeEventListener).toHaveBeenCalledWith("storage", expect.any(Function));
    });
});

// Each tab hears of the other's write a moment after it, so for that moment it holds the place as it
// was. What it writes then goes with what is on the device, never over it.
describe("in two tabs, before either has heard what the other wrote", () => {
    const ben = { person_alias_guid: anna, nick_name: "Ben", last_name: "Okafor", avatar_url: null };
    const row = (body: string, extra: object = {}) => ({ localId: "d0000000-0000-4000-8000-000000000001", channelId: team, body, status: "sending" as const, errorCode: null, ...extra });

    /** Whether the device takes no more. */
    let full = false;

    /** Two tabs on one device, whose storage events wait until the test lets them come. */
    function pair(stored: object | null = null) {
        const storage = memoryStorage();
        if (stored) {
            storage.items.set(storedKey(team), JSON.stringify({ mentions: [], at: now, ...stored }));
        }
        const late: Array<() => void> = [];
        const onKeptFor = [jest.fn(), jest.fn()];
        const listeners: Array<(event: unknown) => void> = [];
        const tabs = [0, 1].map(index => createDrafts({
            storage: {
                get length() {
                    return storage.length;
                },
                key: storage.key,
                getItem: storage.getItem,
                setItem: (key, value) => {
                    if (full) {
                        throw new Error("QuotaExceededError");
                    }
                    storage.setItem(key, value);
                    late.push(() => listeners[1 - index]({ key, newValue: value }));
                },
                removeItem: key => {
                    if (storage.items.has(key)) {
                        storage.removeItem(key);
                        late.push(() => listeners[1 - index]({ key, newValue: null }));
                    }
                }
            },
            tenantId: tenant, personAliasGuid: jordan, signInMark: mark(), now: () => now, onKeptFor: onKeptFor[index],
            window: { addEventListener: (type, listener) => void (type === "storage" && (listeners[index] = listener)), removeEventListener: () => undefined }
        }));
        tabs.forEach(tab => tab.of(team));
        /** The events come, and what they lead to with them. */
        const hear = (): void => {
            while (late.length) {
                late.shift()?.();
            }
        };
        const kept = (): { text: string, people?: unknown, later?: { returned?: string }, unsent?: Array<{ body: string }> } | null => JSON.parse(storage.items.get(storedKey(team)) ?? "null");
        return { here: tabs[0], there: tabs[1], hear, kept, onKeptFor };
    }

    test("a message that comes back goes after the words the other tab wrote", () => {
        const { here, there, hear, kept } = pair();
        there.write(team, "from there");
        there.flush();

        here.append(team, "came back");
        here.flush();
        hear();

        expect(kept()?.text).toBe("from there\n\ncame back");
        expect([here, there].map(tab => tab.of(team).text)).toEqual(["from there\n\ncame back", "from there\n\ncame back"]);
    });

    test("a message that comes back in one is not written over by the typing in the other", () => {
        const { here, there, hear, kept } = pair({ text: "half" });
        here.write(team, "half a thought");
        there.append(team, "came back");
        there.flush();

        jest.advanceTimersByTime(300);
        hear();

        expect(kept()?.text).toBe("half a thought\n\ncame back");
        expect([here, there].map(tab => tab.of(team).text)).toEqual(Array(2).fill("half a thought\n\ncame back"));

        here.write(team, "half a thought\n\ncame back, and on");
        here.flush();
        expect(kept()?.text).toBe("half a thought\n\ncame back, and on");
    });

    test("words typed in both are both kept, and one that only goes on from the other is not doubled", () => {
        const both = pair();
        both.there.write(team, "from there");
        both.here.write(team, "from here");
        both.there.flush();
        both.here.flush();
        expect(both.kept()?.text).toBe("from here\n\nfrom there");

        const on = pair({ text: "See" });
        on.there.write(team, "See you");
        on.here.write(team, "See you at six");
        on.there.flush();
        on.here.flush();
        expect(on.kept()?.text).toBe("See you at six");
    });

    test("a send takes only its own words, and leaves the other tab's in both boxes", () => {
        const { here, there, hear, kept } = pair({ text: "One" });
        here.write(team, "One more");
        there.append(team, "came back");
        there.flush();

        here.updateSend(row("One more"), "submit");
        // as the box empties, and again as it says so
        here.write(team, "");
        here.write(team, "");
        jest.advanceTimersByTime(300);
        hear();

        expect(kept()).toMatchObject({ text: "came back", unsent: [{ body: "One more" }] });
        expect([here, there].map(tab => tab.of(team).text)).toEqual(["came back", "came back"]);
    });

    test("words deleted here stay deleted, and the other tab's come to the box", () => {
        const { here, there, kept } = pair({ text: "Mine" });
        there.append(team, "came back");
        there.flush();
        here.write(team, "");
        here.flush();

        expect(kept()?.text).toBe("came back");
        expect(here.of(team).text).toBe("came back");

        here.write(team, "");
        here.flush();
        expect(kept()).toBeNull();
    });

    test("words put with others that are for some people alone are for them alone", () => {
        const { here, there, kept } = pair();
        there.append(team, "came back");
        there.keepFor(row("Only for you", { people: [ben] }));

        here.write(team, "and this");
        here.flush();

        expect(kept()).toMatchObject({ text: "and this\n\ncame back", people: [ben] });
        expect(here.of(team).people).toEqual([ben]);
    });

    test("words written while the other tab asks for a time wait behind the request, never in it", () => {
        const { here, there, hear, kept } = pair({ text: "At six" });
        const id = "00000000-0000-4000-8000-000000000001";
        there.setLater(team, { sendAt: "2027-01-01T12:00:00Z", asked: { id, body: "At six" } });
        here.write(team, "At six sharp");
        here.flush();
        hear();

        expect(kept()).toMatchObject({ text: "At six", later: { asked: { id, body: "At six" }, returned: "At six sharp" } });
        there.finishLater(team, id, "accepted");
        hear();
        expect([here, there].map(tab => tab.of(team).text)).toEqual(["At six sharp", "At six sharp"]);
    });

    test("a time asked for here keeps the words the other tab wrote behind it", () => {
        const { here, there, kept } = pair({ text: "At six" });
        const id = "00000000-0000-4000-8000-000000000001";
        there.append(team, "came back");
        there.flush();
        here.setLater(team, { sendAt: "2027-01-01T12:00:00Z", asked: { id, body: "At six" } });

        expect(kept()).toMatchObject({ text: "At six", later: { asked: { id, body: "At six" }, returned: "came back" } });
        here.finishLater(team, id, "accepted");
        expect(kept()?.text).toBe("came back");
    });

    test("the people a waiting message names are read off the device, for its conversation and its threads alone", () => {
        const { here, there } = pair();
        expect(here.peopleWaiting(team)).toBeUndefined();

        there.updateSend(row("Only for you", { people: [ben] }), "keep");

        expect(here.peopleWaiting(team)).toEqual([ben]);
        expect(here.peopleWaiting(team, 40)).toEqual([ben]);
        expect(here.peopleWaiting(youth)).toBeUndefined();

        there.updateSend(row("Only for you", { people: [ben] }), "remove");
        expect(here.peopleWaiting(team)).toBeUndefined();
    });

    test("a message refused for good names nobody for the words after it", () => {
        const { here, there, hear } = pair();
        const refused = { people: [ben], status: "failed", refusal: { code: "rpc.bad_body", severity: "failed" } };
        there.updateSend(row("Only for you", refused), "keep");
        there.keepFor(row("Only for you", { people: [ben] }));
        expect(here.peopleWaiting(team)).toBeUndefined();

        here.write(team, "for everyone");
        hear();
        here.flush();
        expect(here.of(team).people).toBeUndefined();
    });

    test("a full device that cannot note a failure still holds the message", () => {
        const { here, there } = pair();
        here.updateSend(row("Keep me"), "submit");
        full = true;
        here.updateSend(row("Keep me", { status: "failed" }), "keep");
        full = false;
        expect(there.unsent()).toMatchObject([{ body: "Keep me" }]);
        expect(here.isKept).toBe(true);
    });

    test("a message refused because others had joined keeps what the other tab holds for its people, once", () => {
        const { here, there, hear, kept, onKeptFor } = pair();
        there.updateSend(row("Only for you", { people: [ben] }), "keep");
        hear();
        here.write(team, "and this");

        there.keepFor(row("Only for you", { people: [ben] }));
        there.updateSend(row("Only for you", { people: [ben] }), "remove");
        hear();

        expect(onKeptFor[0].mock.calls).toEqual([[team, [ben]]]);
        expect(onKeptFor[1]).not.toHaveBeenCalled();
        expect(kept()).toMatchObject({ text: "and this", people: [ben] });
        expect(here.peopleWaiting(team)).toEqual([ben]);
    });
});

// What a tab has not heard of is on the device all the same, so each change is made to what stands there.
describe("a change is made to what the device holds", () => {
    const ben = { person_alias_guid: anna, nick_name: "Ben", last_name: "Okafor", avatar_url: null };
    const row = (body: string, extra: object = {}) => ({ localId: "d0000000-0000-4000-8000-000000000001", channelId: team, body, status: "sending" as const, errorCode: null, ...extra });
    const sendAt = "2027-01-01T12:00:00Z";
    const asked = { id: "00000000-0000-4000-8000-000000000001", body: "Tomorrow" };

    test("words another tab saved are kept for the people of a message refused since, before this one heard of them", () => {
        const storage = memoryStorage();
        const [here, there] = [drafts(storage), drafts(storage)];
        [here, there].forEach(tab => tab.of(team));
        here.updateSend(row("Only for you", { people: [ben] }), "keep");
        there.write(team, "and this");
        there.flush();

        here.keepFor(row("Only for you", { people: [ben] }));
        here.updateSend(row("Only for you", { people: [ben] }), "remove");

        expect(drafts(storage).of(team)).toMatchObject({ text: "and this", people: [ben] });
        expect(drafts(storage).peopleWaiting(team)).toEqual([ben]);
    });

    test("so are they on a device with no room for the names until the message has gone", () => {
        const storage = memoryStorage();
        const [here, there] = [drafts(storage), drafts(storage)];
        [here, there].forEach(tab => tab.of(team));
        here.updateSend(row("Only for you", { people: [ben] }), "keep");
        there.write(team, "and this");
        there.flush();
        const size = (): number => Array.from(storage.items.values()).reduce((sum, value) => sum + value.length, 0);
        const room = size();
        const write = storage.setItem;
        storage.setItem = (key, value) => {
            if (size() - (storage.items.get(key)?.length ?? 0) + value.length > room) {
                throw new Error("Full");
            }
            write(key, value);
        };

        here.keepFor(row("Only for you", { people: [ben] }));
        here.updateSend(row("Only for you", { people: [ben] }), "remove");

        expect(drafts(storage).of(team)).toMatchObject({ text: "and this", people: [ben] });
        expect(here.isKept).toBe(true);
    });

    test("a first message takes only its own words, though the key was asked for before another tab's were heard of", () => {
        const storage = memoryStorage();
        const place = peoplePlace([ben]);
        const here = drafts(storage);
        here.write(place, "first");
        here.flush();
        const there = drafts(storage);
        there.append(place, "came back");
        there.flush();

        expect(here.attempt(place)).toBeUndefined();
        here.startAttempt(place, { key: "k1", body: "first", names: "Ben", people: [ben] });
        expect(drafts(storage).of(place).text).toBe("first\n\ncame back");
        here.settle(place, "k1");

        expect(drafts(storage).of(place).text).toBe("came back");
        expect(here.of(place).text).toBe("came back");
    });

    test("words sent from the box leave another tab's request, and what waits behind it, as they are", () => {
        const storage = memoryStorage();
        const here = drafts(storage);
        here.write(team, asked.body);
        here.flush();
        const there = drafts(storage);
        there.write(team, "At six");

        here.setLater(team, { sendAt, asked });
        here.append(team, "came back");
        here.flush();
        there.updateSend(row("At six"), "submit");
        there.write(team, "");
        there.flush();
        here.finishLater(team, asked.id, "accepted");

        const fresh = drafts(storage);
        expect(fresh.of(team).text).toBe("came back");
        expect(fresh.of(team).later).toBeUndefined();
        expect(fresh.unsent()).toMatchObject([{ body: "At six" }]);
        expect(here.of(team).text).toBe("came back");
    });

    test.each([["a message on its way", false], ["a message on its way and words typed", true]])("storage emptied unheard deletes nothing: %s", (_what, isTyping) => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.write(team, "On the way");
        d.updateSend(row("On the way"), "submit");
        d.write(team, isTyping ? "Next" : "");
        d.flush();
        storage.items.clear();

        expect(d.holdsSend(row("On the way"))).toBe(true);
        d.updateSend(row("On the way", { status: "failed" }), "keep");

        const fresh = drafts(storage);
        expect(fresh.unsent()).toMatchObject([{ body: "On the way", isFailed: true }]);
        expect(fresh.of(team).text).toBe(isTyping ? "Next" : "");
        // and one ended in another tab is still told from it
        fresh.updateSend(row("On the way"), "remove");
        expect(d.holdsSend(row("On the way"))).toBe(false);
    });
});

// Words written for chosen people are on the device with those people, or not there at all.
describe("words for chosen people never lose them", () => {
    const ben = { person_alias_guid: anna, nick_name: "Ben", last_name: "Okafor", avatar_url: null };
    const row = (body: string, extra: object = {}) => ({ localId: "d0000000-0000-4000-8000-000000000001", channelId: team, body, status: "sending" as const, errorCode: null, people: [ben], ...extra });

    /** Two tabs on one device, which hear of each other's writes at hear(), and which takes nothing more from fill() on. */
    function pair() {
        const storage = memoryStorage();
        const listeners: Array<(event: unknown) => void> = [];
        const told: Array<{ from: number, key: string, newValue: string | null }> = [];
        let room = Infinity;
        const size = (): number => Array.from(storage.items.values()).reduce((sum, value) => sum + value.length, 0);
        const tab = (index: number): ReturnType<typeof createDrafts> => createDrafts({
            tenantId: tenant, personAliasGuid: jordan, signInMark: mark(), now: () => now,
            storage: {
                get length() { return storage.length; }, key: storage.key, getItem: storage.getItem,
                setItem: (key, value) => {
                    const held = storage.items.get(key)?.length ?? 0;
                    if (value.length > held && size() - held + value.length > room) {
                        throw new Error("Full");
                    }
                    storage.items.set(key, value);
                    told.push({ from: index, key, newValue: value });
                },
                removeItem: key => {
                    if (storage.items.delete(key)) {
                        told.push({ from: index, key, newValue: null });
                    }
                }
            },
            window: { addEventListener: (type, listener) => void (type === "storage" && (listeners[index] = listener)), removeEventListener: () => undefined }
        });
        const [here, there] = [tab(0), tab(1)];
        const hear = (): void => told.splice(0).forEach(({ from, key, newValue }) => listeners[1 - from]({ key, newValue }));
        return { here, there, storage, hear, fill: () => void (room = size()) };
    }

    /** Every draft a new page finds that names nobody. */
    const unnamed = (storage: DraftStorage, places: string[]): string[] => {
        const page = drafts(storage);
        return places.filter(place => page.of(place).text.trim() && !page.of(place).people);
    };

    test("typed in another tab as the message before them is refused on a full device", () => {
        const { here, there, storage, hear, fill } = pair();
        here.updateSend(row("Only for you"), "keep");
        hear();
        fill();
        there.write(team, "and this");
        here.keepFor(row("Only for you"));
        here.updateSend(row("Only for you"), "remove");
        hear();
        expect(there.of(team).people).toEqual([ben]);
        there.flush();
        expect(unnamed(storage, [team])).toEqual([]);
        expect(there.of(team).text).toBe("and this");
    });

    test("standing in six boxes as the message is refused on a full device, which says what it does not keep", () => {
        const { here, storage, hear, fill } = pair();
        const places = [team, 40, 41, 42, 43, 44].map(id => typeof id === "string" ? id : `${team}/${id}`);
        places.forEach(place => here.write(place, `for Ben in ${place}`));
        here.flush();
        here.updateSend(row("Only for you"), "keep");
        hear();
        fill();
        here.keepFor(row("Only for you"));
        here.updateSend(row("Only for you"), "remove");
        expect(unnamed(storage, places)).toEqual([]);
        expect(places.map(place => here.of(place).text)).toEqual(places.map(place => `for Ben in ${place}`));
        expect(here.isKept).toBe(false);
    });

    test("edited in a tab as another deletes them", () => {
        const { here, there, storage, hear } = pair();
        here.write(team, "and this");
        here.flush();
        here.updateSend(row("Only for you"), "keep");
        here.keepFor(row("Only for you"));
        here.updateSend(row("Only for you"), "remove");
        hear();
        there.write(team, "and this too");
        here.write(team, "");
        hear();
        there.flush();
        expect(drafts(storage).of(team)).toMatchObject({ text: "and this too", people: [ben] });
    });
});

test("a page of an earlier version, which clears every key it does not know, brings nothing sent there back", () => {
    const storage = memoryStorage();
    const d = drafts(storage);
    d.write(team, "Sent over there");
    d.flush();

    // as it loaded, and then sent the words
    Array.from(storage.items.keys()).filter(key => key.startsWith("rock-chat:draft:") && !key.startsWith(storedKey(""))).forEach(key => storage.items.delete(key));
    storage.items.delete(storedKey(team));
    d.flush();
    d.append(youth, "elsewhere");

    expect(d.holdsSend({ localId: "d0000000-0000-4000-8000-000000000001", channelId: team, body: "x", status: "failed", errorCode: null })).toBe(false);
    expect(drafts(storage).of(team).text).toBe("");
});

describe("a send kept beside the draft", () => {
    const row = {
        localId: "332485ea-bbed-4784-9aaf-a3ce8bcc23d3", channelId: team, body: "On the way",
        status: "sending" as const, errorCode: null
    };

    test("a message the person's AI prepared never reaches the device, and their own draft stays", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.write(team, "My own words");
        d.updateSend({ ...row, body: "Prepared words", isPrepared: true }, "submit");
        d.flush();

        const kept = Array.from({ length: storage.length }, (_, index) => storage.getItem(storage.key(index)!)).join();
        expect(kept).not.toContain("Prepared words");
        expect(drafts(storage).of(team).text).toBe("My own words");
    });

    test("a full device cannot leave the submitted words ready to send again", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.write(team, row.body);
        d.flush();
        storage.setItem = () => { throw new Error("Full"); };
        d.updateSend(row, "submit");
        expect(drafts(storage).of(team).text).toBe("");
    });

    test.each([true, false])("full storage clears the submitted draft with an earlier unsent message: %s", earlier => {
        const storage = memoryStorage();
        const d = drafts(storage);
        if (earlier) {
            d.updateSend({ ...row, localId: "332485ea-bbed-4784-9aaf-a3ce8bcc23d4", body: "Earlier" }, "submit");
        }
        d.write(team, earlier ? row.body : "On the");
        d.flush();
        const write = storage.setItem;
        storage.setItem = (key, value) => {
            if (value.length > (storage.getItem(key)?.length ?? 0)) {
                throw new Error("Full");
            }
            write(key, value);
        };
        d.write(team, row.body);
        d.flush();
        d.updateSend(row, "submit");
        d.write(team, "");
        d.flush();
        d.updateSend(row, "remove");

        const fresh = drafts(storage);
        expect(fresh.of(team).text).toBe("");
        expect(fresh.unsent().map(send => send.body)).toEqual(earlier ? ["Earlier"] : []);
    });

    test.each(["a room", "people"])("on a device that takes nothing more, words sent to %s do not come back, whatever older part of them it held", to => {
        const storage = memoryStorage();
        const people = [{ person_alias_guid: anna, nick_name: "Anna" }];
        const place = to === "people" ? peoplePlace(people) : team;
        const d = drafts(storage);
        d.write(place, "On the");
        d.flush();
        const write = storage.setItem;
        storage.setItem = () => { throw new Error("Full"); };
        d.write(place, row.body);
        d.flush();
        expect(d.isKept).toBe(false);
        if (to === "people") {
            // Memory is then the only place that knows it is on its way.
            d.startAttempt(place, { key: row.localId, body: row.body, names: "Anna" });
            expect(d.attempt(place)?.key).toBe(row.localId);
        }
        else {
            d.updateSend(row, "submit");
            d.write(place, "");
        }
        d.flush();
        expect(drafts(storage).of(place).text).toBe("");
        expect(d.isKept).toBe(false);

        if (to === "people") {
            d.settle(place, row.localId);
        }
        else {
            d.updateSend(row, "remove");
        }
        storage.setItem = write;
        expect(d.isKept).toBe(true);
        expect(drafts(storage).of(place).text).toBe("");
        expect(drafts(storage).unsent()).toEqual([]);
    });

    test("a confirmation on a device that takes nothing more ends its own key and keeps the words beside it for the page", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.updateSend(row, "submit");
        d.write(team, "Next");
        d.flush();
        storage.setItem = () => { throw new Error("Full"); };
        d.updateSend(row, "remove");
        expect(drafts(storage).unsent()).toEqual([]);
        expect(d.of(team).text).toBe("Next");
        expect(d.isKept).toBe(false);
    });

    test.each(["submit", "remove"] as const)("a device that takes nothing more keeps an earlier failed send through another's %s", action => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.updateSend({ ...row, localId: "332485ea-bbed-4784-9aaf-a3ce8bcc23d4", body: "Earlier" }, "submit");
        if (action === "remove") {
            d.updateSend(row, "submit");
        }
        const write = storage.setItem;
        storage.setItem = () => { throw new Error("Full"); };
        d.updateSend(row, action);
        expect(drafts(storage).unsent().map(send => send.body)).toContain("Earlier");
        expect(d.isKept).toBe(false);

        // One that ended meanwhile does not come back with it.
        d.updateSend(row, "remove");
        expect(d.unsent().map(send => send.body)).toEqual(["Earlier"]);
        storage.setItem = write;
        d.write(team, "Next");
        d.flush();
        expect(drafts(storage).unsent().map(send => send.body)).toEqual(["Earlier"]);
        expect(d.isKept).toBe(true);
    });

    // A reload must not lose whom it is for: a try without them would reach whoever is there by then.
    test("a send keeps the people it is for, and only what naming them again needs", () => {
        const storage = memoryStorage();
        const ben = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Ben", last_name: "Okafor", avatar_url: null };
        drafts(storage).updateSend({ ...row, people: [{ ...ben, campus: "Downtown" } as typeof ben] }, "submit");

        expect(drafts(storage).unsent()[0].people).toEqual([ben]);
    });

    test("a send for somebody with no first name is kept as any other", () => {
        const storage = memoryStorage();
        const unnamed = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: null as unknown as string, last_name: "Okafor", avatar_url: null };
        drafts(storage).updateSend({ ...row, people: [unnamed] }, "submit");

        expect(drafts(storage).unsent()).toMatchObject([{ body: row.body, people: [unnamed] }]);
    });

    test.each([["Ben"], [[{ nick_name: "Ben" }]], [[null]]])("a kept send whose people cannot be read is not tried: %j", people => {
        const storage = memoryStorage();
        drafts(storage).updateSend(row, "submit");
        const [[key, kept]] = Array.from(storage.items);
        const stored = JSON.parse(kept);
        stored.unsent[0].people = people;
        storage.items.set(key, JSON.stringify(stored));

        expect(drafts(storage).unsent()).toEqual([]);
    });

    test("fifty newer drafts take the room of an older draft, never of a failed send", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.updateSend(row, "submit");
        for (let i = 0; i < 51; i++) {
            now++;
            d.write(`room-${i}`, `draft ${i}`);
            d.flush();
        }
        expect(drafts(storage).unsent().map(send => send.body)).toEqual([row.body]);
        expect(storage.items.has(storedKey("room-0"))).toBe(false);
        expect(draftCount(storage)).toBe(50);
    });

    test("words moved on a device with no room for both copies are kept once the first is gone", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.write(team, "A".repeat(200));
        d.flush();
        const write = storage.setItem;
        storage.setItem = (key, value) => {
            const others = Array.from(storage.items).filter(([other]) => other !== key).reduce((sum, [, kept]) => sum + kept.length, 0);
            if (others + value.length > 350) {
                throw new Error("Full");
            }
            write(key, value);
        };
        d.move(team, youth);
        expect(drafts(storage).of(youth).text).toBe("A".repeat(200));
        expect(drafts(storage).of(team).text).toBe("");
        expect(d.isKept).toBe(true);
    });

    test("a confirmation removes just its key, leaving another tab's new draft", () => {
        const storage = memoryStorage();
        const first = drafts(storage);
        first.write(team, row.body);
        first.flush();
        first.updateSend(row, "submit");
        first.write(team, "");
        const second = drafts(storage);
        second.write(team, "Next");
        second.flush();
        expect(drafts(storage).unsent()).toMatchObject([{ localId: row.localId }]);
        first.flush();
        expect(drafts(storage).of(team).text).toBe("Next");
        first.updateSend(row, "remove");
        expect(drafts(storage).unsent()).toEqual([]);
        expect(drafts(storage).of(team).text).toBe("Next");
    });

    test("a newer draft does not extend an unsent message's lifetime", () => {
        const storage = memoryStorage();
        const d = drafts(storage);
        d.updateSend(row, "submit");
        now += 20 * day;
        d.write(team, "Next");
        d.flush();
        now += 11 * day;
        expect(drafts(storage).unsent()).toEqual([]);
        expect(drafts(storage).of(team).text).toBe("Next");
    });
});

describe("without the device's storage", () => {
    test("drafts are kept for the page when storage refuses every call", () => {
        const refusing: DraftStorage = {
            get length(): number {
                throw new Error("blocked");
            },
            key: () => {
                throw new Error("blocked");
            },
            getItem: () => {
                throw new Error("blocked");
            },
            setItem: () => {
                throw new Error("full");
            },
            removeItem: () => {
                throw new Error("blocked");
            }
        };
        const d = drafts(refusing, mark(false));

        expect(() => {
            d.write(team, "hello");
            jest.advanceTimersByTime(300);
            d.stop();
        }).not.toThrow();
        expect(d.of(team).text).toBe("hello");
    });

    test("drafts are kept for the page where there is no storage or no sign-out mark", () => {
        const storage = memoryStorage();
        const d = createDrafts({ storage, tenantId: tenant, personAliasGuid: jordan, signInMark: null, now: () => now });

        d.write(team, "hello");
        d.stop();

        expect(d.of(team).text).toBe("hello");
        expect(storage.writes).toBe(0);
        expect(drafts(null).of(team).text).toBe("");
    });
});

test("a refused wall time replaces the previous choice even across reload", async () => {
    const options = { storage: memoryStorage(), tenantId: tenant, personAliasGuid: jordan, signInMark: mark() };
    const drafts = createDrafts(options);
    const call = jest.fn();
    const queue = createScheduled(call, drafts);
    drafts.write(team, "Private words");
    queue.choose(team, "2027-03-15T09:00");
    // A wall time that cannot round trip in any test runner's zone.
    const invalid = "2027-02-30T02:30";
    queue.choose(team, invalid);
    const restored = createScheduled(call, createDrafts(options));
    expect(restored.choice(team)).toMatchObject({ at: invalid, error: expect.stringContaining("doesn't exist") });
    await restored.schedule(team);
    expect(call).not.toHaveBeenCalled();
    restored.choose(team, "2027-03-15T10:00");
    expect(restored.choice(team)).toMatchObject({ at: "2027-03-15T10:00", error: null });
    restored.choose(team, null);
    expect(createDrafts(options).of(team).later).toBeUndefined();
});

test("the room draft keeps its choice and words together only for this sign-in", () => {
    const storage = memoryStorage();
    const options = { storage, tenantId: tenant, personAliasGuid: jordan, signInMark: mark() };
    const first = createDrafts(options);
    first.write(team, "private words");
    first.stop();
    expect(draftCount(storage)).toBe(1);
    const drafts = createDrafts(options);
    expect(drafts.of(team).text).toBe("private words");
    const later = { sendAt: "2027-01-03T09:00:00.000Z" };
    drafts.setLater(team, later);
    drafts.write(team, "changed private words");
    drafts.stop();
    expect(draftCount(storage)).toBe(1);
    expect(createDrafts(options).of(team)).toMatchObject({ text: "changed private words", later });
    expect(createDrafts({ ...options, signInMark: mark(false) }).of(team).later).toBeUndefined();
    expect(storage.items.size).toBe(0);
});

test.each([true, false])("a reload locks the unanswered draft and a matching list settles it, list first %s", async first => {
    const options = { storage: memoryStorage(), tenantId: tenant, personAliasGuid: jordan, signInMark: mark() };
    const drafts = createDrafts(options);
    drafts.write(team, "Private words");
    const lost = createScheduled(async () => ({ ok: false, status: 0, error: { code: "rpc.transport", severity: "failed" }, retryAfterSeconds: null }), drafts);
    lost.choose(team, "2027-01-03T09:00");
    const pending = lost.schedule(team);
    const restored = createDrafts(options);
    const later = restored.of(team).later!;
    expect(later.asked?.body).toBe("Private words");
    lost.stop();
    await pending;
    const next = createDrafts(options);
    const queue = createScheduled(async () => ({ ok: true, data: { messages: [{ id: later.asked!.id, send_at: later.sendAt, not_posted_reason: "late" }] } }), next);
    if (!first) {
        expect(queue.choice(team)).toMatchObject({ saving: false, error: "Couldn't confirm this message." });
        queue.choose(team, null);
        expect(next.of(team).later).toEqual(later);
    }
    await queue.refresh();
    expect(queue.choice(team).at).toBeNull();
    expect(next.of(team).text).toBe("");
    expect(queue.state.hasDot).toBe(true);
    queue.stop();
});

test("an answer leaves another tab's stored words alone", async () => {
    const options = { storage: memoryStorage(), tenantId: tenant, personAliasGuid: jordan, signInMark: mark() };
    const drafts = createDrafts(options);
    drafts.write(team, "Mine");
    const queue = createScheduled(async (_name, args) => ({ ok: true, data: { id: args.p_id, messages: [] } }), drafts);
    queue.choose(team, "2027-01-03T09:00");
    const pending = queue.schedule(team);
    const other = createDrafts(options);
    other.write(team, "Other");
    other.setLater(team, undefined);
    await pending;
    expect(createDrafts(options).of(team).text).toBe("Other");
    queue.stop();
});

test("a late answer cannot clear a different request with identical words", async () => {
    const options = { storage: memoryStorage(), tenantId: tenant, personAliasGuid: jordan, signInMark: mark() };
    const drafts = createDrafts(options);
    drafts.write(team, "Same");
    const queue = createScheduled(async (_name, args) => ({ ok: true, data: { id: args.p_id, messages: [] } }), drafts);
    queue.choose(team, "2027-01-03T09:00");
    const pending = queue.schedule(team);
    const other = createDrafts(options);
    const later = { sendAt: "2027-01-03T09:00:00.000Z", asked: { id: "332485ea-bbed-4784-9aaf-a3ce8bcc23d3", body: "Same" } };
    other.setLater(team, later);
    await pending;
    expect(createDrafts(options).of(team)).toMatchObject({ text: "Same", later });
    queue.stop();
});

test("an accepted schedule clears the saved words even when the request did not fit on the device", async () => {
    const storage = memoryStorage();
    const d = drafts(storage);
    d.write(team, "Hello");
    const queue = createScheduled(async (_name, args) => ({ ok: true, data: { id: args.p_id, messages: [] } }), d);
    queue.choose(team, "2027-01-03T09:00");
    expect(drafts(storage).of(team).text).toBe("Hello");
    storage.setItem = () => { throw new Error("Full"); };
    await queue.schedule(team);
    queue.stop();
    d.stop();
    expect(drafts(storage).of(team).text).toBe("");
});

test.each([false, true])("words returned during scheduling survive confirmation alone, reload first %s", reload => {
    const storage = memoryStorage();
    const d = drafts(storage);
    const asked = { id: "332485ea-bbed-4784-9aaf-a3ce8bcc23d3", body: "Scheduled" };
    d.write(team, asked.body);
    d.setLater(team, { sendAt: "2027-01-03T09:00:00.000Z", asked });
    d.append(team, "First caption");
    d.append(team, "Second caption");
    if (reload) {
        d.stop();
    }
    const page = reload ? drafts(storage) : d;
    page.confirmLater(new Set([asked.id]));
    expect(page.of(team).text).toBe("First caption\n\nSecond caption");
    expect(page.of(team).later).toBeUndefined();
    page.stop();
    expect(drafts(storage).of(team).text).toBe("First caption\n\nSecond caption");
});

test("a schedule refusal keeps the original words and returned caption together", () => {
    const d = drafts(memoryStorage());
    const asked = { id: "332485ea-bbed-4784-9aaf-a3ce8bcc23d3", body: "Scheduled" };
    d.write(team, asked.body);
    d.setLater(team, { sendAt: "2027-01-03T09:00:00.000Z", asked });
    d.append(team, "Caption");
    d.finishLater(team, asked.id, "refused");
    expect(d.of(team).text).toBe("Scheduled\n\nCaption");
    expect(d.of(team).later).toEqual({ sendAt: "2027-01-03T09:00:00.000Z" });
    d.stop();
});

test("a confirmation in the original tab keeps a caption returned in another tab", () => {
    const storage = memoryStorage();
    const d = drafts(storage);
    const asked = { id: "332485ea-bbed-4784-9aaf-a3ce8bcc23d3", body: "Scheduled" };
    d.write(team, asked.body);
    d.setLater(team, { sendAt: "2027-01-03T09:00:00.000Z", asked });
    const other = drafts(storage);
    other.append(team, "Caption");
    other.stop();
    d.finishLater(team, asked.id, "accepted");
    expect(drafts(storage).of(team).text).toBe("Caption");
});

test("a refused time keeps a returned caption with the draft through reload and correction", async () => {
    const storage = memoryStorage();
    const first = drafts(storage);
    const asked = { id: "332485ea-bbed-4784-9aaf-a3ce8bcc23d3", body: "Original words" };
    first.write(team, asked.body);
    first.setLater(team, { sendAt: "2027-01-03T09:00:00.000Z", asked });
    first.append(team, "Returned caption");
    first.stop();

    const second = drafts(storage);
    expect(second.of(team).later?.returned).toBe("Returned caption");
    second.finishLater(team, asked.id, "refused");
    expect(second.of(team).text).toBe("Original words\n\nReturned caption");
    const call = jest.fn();
    const invalid = "2027-02-30T02:30";
    createScheduled(call, second).choose(team, invalid);
    second.stop();

    const third = drafts(storage);
    const queue = createScheduled(call, third);
    expect(third.of(team).text).toBe("Original words\n\nReturned caption");
    expect(queue.choice(team)).toMatchObject({ at: invalid, error: expect.stringContaining("doesn't exist") });
    await queue.schedule(team);
    expect(call).not.toHaveBeenCalled();
    queue.choose(team, "2027-03-01T09:00");
    expect(queue.choice(team)).toMatchObject({ at: "2027-03-01T09:00", error: null });
    expect(drafts(storage).of(team).text).toBe("Original words\n\nReturned caption");
    third.stop();
});

describe("whether a conversation's box holds words", () => {
    test("counts its own box alone, one kept on the device before this page included, and follows what is typed", () => {
        const storage = memoryStorage();
        const before = drafts(storage);
        before.write(youth, "See you at six");
        before.flush();

        const d = drafts(storage);
        const seen: boolean[][] = [];
        const stop = watchEffect(() => seen.push([d.isWritten(team), d.isWritten(youth)]), { flush: "sync" });
        expect(seen).toEqual([[false, true]]);

        d.write(team, "Bring the");
        d.write(team, "Bring the keys");
        // a key past the first draws nothing again
        expect(seen).toEqual([[false, true], [true, true]]);

        d.write(team, "");
        expect(seen[seen.length - 1]).toEqual([false, true]);
        stop();
    });
});
