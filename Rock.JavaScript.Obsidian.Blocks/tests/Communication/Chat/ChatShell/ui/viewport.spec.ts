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
// What the device tells the page about itself, read in one place: whether the person asked for less
// motion, and whether the pointer can hover. A part asks at the moment it decides (before a scroll,
// a focus, an animation), or follows the answer live where what is drawn must change with it. A
// browser or test page without matchMedia answers no to both, as a page with no preference would.
import { readdirSync, readFileSync } from "fs";
import { join, relative, resolve } from "path";
import { effectScope, nextTick } from "vue";
import { isHoverless, isMotionReduced, setAnimationsChoice, useIsMotionReduced, useMotionAttribute } from "../../../../../src/Communication/Chat/ChatShell/ui/viewport.partial";

type Listener = (event: { matches: boolean }) => void;

/** A page whose media answers are set by the test, with the listeners each query was given. */
function fakeMedia(answers: Record<string, boolean>): { listeners: Map<string, Listener[]>, removed: Listener[] } {
    const listeners = new Map<string, Listener[]>();
    const removed: Listener[] = [];
    window.matchMedia = ((query: string) => ({
        media: query,
        get matches() {
            return answers[query] ?? false;
        },
        addEventListener: (_type: string, listener: Listener) => listeners.set(query, [...(listeners.get(query) ?? []), listener]),
        removeEventListener: (_type: string, listener: Listener) => removed.push(listener)
    })) as unknown as typeof window.matchMedia;
    return { listeners, removed };
}

const original = window.matchMedia;

afterEach(() => {
    window.matchMedia = original;
    setAnimationsChoice("system");
    localStorage.clear();
    jest.restoreAllMocks();
});

describe("asking at the moment of deciding", () => {
    test("less motion is asked for exactly when the page's reduced-motion query matches", () => {
        fakeMedia({ "(prefers-reduced-motion: reduce)": true });
        expect(isMotionReduced()).toBe(true);

        fakeMedia({ "(prefers-reduced-motion: reduce)": false });
        expect(isMotionReduced()).toBe(false);
    });

    test("a pointer that cannot hover, a finger, is told by the hover-none query alone", () => {
        fakeMedia({ "(hover: none)": true });
        expect(isHoverless()).toBe(true);
        expect(isMotionReduced()).toBe(false);

        fakeMedia({ "(prefers-reduced-motion: reduce)": true });
        expect(isHoverless()).toBe(false);
    });

    test("each ask reads the page as it is now, so a setting changed between two asks is seen", () => {
        const answers = { "(prefers-reduced-motion: reduce)": false };
        fakeMedia(answers);
        expect(isMotionReduced()).toBe(false);

        answers["(prefers-reduced-motion: reduce)"] = true;
        expect(isMotionReduced()).toBe(true);
    });

    test("a page without matchMedia answers no to both, as a page with no preference does", () => {
        delete (window as { matchMedia?: unknown }).matchMedia;

        expect(isMotionReduced()).toBe(false);
        expect(isHoverless()).toBe(false);
    });
});

describe("following less motion live", () => {
    test("the flag starts at the page's answer and moves when the setting is turned on with the chat open", async () => {
        const { listeners } = fakeMedia({ "(prefers-reduced-motion: reduce)": false });
        const scope = effectScope();
        const isReduced = scope.run(() => useIsMotionReduced())!;
        expect(isReduced.value).toBe(false);

        listeners.get("(prefers-reduced-motion: reduce)")!.forEach(listener => listener({ matches: true }));
        await nextTick();

        expect(isReduced.value).toBe(true);
        scope.stop();
    });

    test("the listener ends with the part that asked, so a closed part is never told again", () => {
        const { listeners, removed } = fakeMedia({});
        const scope = effectScope();
        scope.run(() => useIsMotionReduced());
        const added = listeners.get("(prefers-reduced-motion: reduce)")!;

        scope.stop();

        expect(removed).toEqual(added);
    });

    test("a page whose media list cannot be listened to still gives its first answer", () => {
        window.matchMedia = ((query: string) => ({ media: query, matches: true })) as unknown as typeof window.matchMedia;
        const scope = effectScope();

        const isReduced = scope.run(() => useIsMotionReduced())!;

        expect(isReduced.value).toBe(true);
        expect(() => scope.stop()).not.toThrow();
    });

    test("a page without matchMedia follows nothing and reads no", () => {
        delete (window as { matchMedia?: unknown }).matchMedia;
        const scope = effectScope();

        const isReduced = scope.run(() => useIsMotionReduced())!;

        expect(isReduced.value).toBe(false);
        scope.stop();
    });
});

// Reduced motion has one answer: the person's Animations for this computer where they chose, else
// what the computer asks. Off stills the chat on a computer that asks for nothing; On keeps it
// moving on one that asks for less. Every reader, at a moment or live, answers the same at once.
describe("the person's Animations", () => {
    test.each([
        ["system", false, false],
        ["system", true, true],
        ["on", false, false],
        ["on", true, false],
        ["off", false, true],
        ["off", true, true]
    ] as const)("animations %s, on a computer asking for less motion: %s, is reduced: %s", (choice, isAsked, isReduced) => {
        fakeMedia({ "(prefers-reduced-motion: reduce)": isAsked });
        const scope = effectScope();
        const [live, attribute] = scope.run(() => [useIsMotionReduced(), useMotionAttribute()] as const)!;
        setAnimationsChoice(choice);

        expect([isMotionReduced(), live.value, attribute.value]).toEqual([isReduced, isReduced, isReduced ? "reduced" : "full"]);
        scope.stop();
    });

    test("a change of choice is followed at once, with no reload, and Auto goes back to the computer's answer", async () => {
        const { listeners } = fakeMedia({ "(prefers-reduced-motion: reduce)": true });
        const scope = effectScope();
        const attribute = scope.run(() => useMotionAttribute())!;
        expect(attribute.value).toBe("reduced");

        setAnimationsChoice("on");
        expect(attribute.value).toBe("full");

        setAnimationsChoice("system");
        expect(attribute.value).toBe("reduced");
        listeners.get("(prefers-reduced-motion: reduce)")!.forEach(listener => listener({ matches: false }));
        await nextTick();
        expect(attribute.value).toBe("full");

        setAnimationsChoice("off");
        expect(attribute.value).toBe("reduced");
        scope.stop();
    });
});

// The choice is this computer's, kept with its other choices, and every chat root reads it for
// itself: a page with only Chat Bots or a report on it, and no shell to hand the choice over, stills
// a GIF where the person turned Animations off, and follows a change made in another tab.
describe("the kept Animations, read by every root", () => {
    test("a root with no shell answers by what this computer keeps", () => {
        fakeMedia({ "(prefers-reduced-motion: reduce)": false });
        localStorage.setItem("rock-chat:computer:animations", "off");
        const scope = effectScope();
        const attribute = scope.run(() => useMotionAttribute())!;

        expect([attribute.value, isMotionReduced()]).toEqual(["reduced", true]);
        scope.stop();
    });

    test("On is kept as On, so a computer asking for less motion still moves", () => {
        fakeMedia({ "(prefers-reduced-motion: reduce)": true });
        localStorage.setItem("rock-chat:computer:animations", "on");
        const scope = effectScope();

        expect(scope.run(() => useMotionAttribute())!.value).toBe("full");
        scope.stop();
    });

    test("follows another tab's change while the root lives, and Auto is a cleared choice", () => {
        fakeMedia({ "(prefers-reduced-motion: reduce)": false });
        const scope = effectScope();
        const attribute = scope.run(() => useMotionAttribute())!;
        expect(attribute.value).toBe("full");

        localStorage.setItem("rock-chat:computer:animations", "off");
        window.dispatchEvent(new StorageEvent("storage", { key: "rock-chat:computer:animations" }));
        expect(attribute.value).toBe("reduced");

        localStorage.clear();
        window.dispatchEvent(new StorageEvent("storage", { key: null }));
        expect(attribute.value).toBe("full");
        scope.stop();
    });

    test("a root going leaves the choice as it is kept, for the roots still open", () => {
        fakeMedia({ "(prefers-reduced-motion: reduce)": false });
        localStorage.setItem("rock-chat:computer:animations", "off");
        const first = effectScope();
        first.run(() => useMotionAttribute());
        const second = effectScope();
        const attribute = second.run(() => useMotionAttribute())!;

        first.stop();
        expect([attribute.value, isMotionReduced()]).toEqual(["reduced", true]);
        second.stop();
    });

    test("a part opened later keeps a choice this computer could not keep, which holds until the page goes", () => {
        fakeMedia({ "(prefers-reduced-motion: reduce)": false });
        const frame = effectScope();
        frame.run(() => useMotionAttribute());
        setAnimationsChoice("off");

        const dialog = effectScope();
        expect(dialog.run(() => useMotionAttribute())!.value).toBe("reduced");
        dialog.stop();
        frame.stop();
    });

    test("a browser that will not say what it keeps, or keeps what is unknown, answers as the computer asks", () => {
        fakeMedia({ "(prefers-reduced-motion: reduce)": true });
        localStorage.setItem("rock-chat:computer:animations", "sometimes");
        const scope = effectScope();
        expect(scope.run(() => useMotionAttribute())!.value).toBe("reduced");
        scope.stop();

        fakeMedia({ "(prefers-reduced-motion: reduce)": false });
        jest.spyOn(Storage.prototype, "getItem").mockImplementation(() => {
            throw new DOMException("blocked", "SecurityError");
        });
        const blocked = effectScope();
        expect(blocked.run(() => useMotionAttribute())!.value).toBe("full");
        blocked.stop();
    });
});

// Every element that is a chat root, the chat's own and the pages built from its parts, carries the
// one answer, so the token sheet stills them all by it, and whatever is carried into the root (a
// dialog, a menu, a tip) is stilled with it. A root that took its answer from anywhere else, or none,
// would move where the person turned motion off, or stand still where they turned it on.
test("every chat root carries data-motion from the one owner", () => {
    const chat = resolve(__dirname, "../../../../../src/Communication/Chat");
    const filesUnder = (dir: string): string[] => readdirSync(dir, { withFileTypes: true })
        .flatMap(entry => entry.isDirectory() ? filesUnder(join(dir, entry.name)) : [join(dir, entry.name)]);
    const roots = filesUnder(chat)
        .filter(file => file.endsWith(".obs"))
        .flatMap(file => {
            const source = readFileSync(file, "utf8");
            const template = source.slice(0, source.indexOf("<script"));
            return Array.from(template.matchAll(/<[a-zA-Z](?:[^>"]|"[^"]*")*?\sclass="chat-shell(?:\s[^"]*)?"(?:[^>"]|"[^"]*")*>/g)).map(tag => ({ file: relative(chat, file), tag: tag[0], source }));
        });

    // a quoted ">" inside an attribute, as v-else-if="list.length > 0", does not end the tag
    expect(roots.length).toBeGreaterThanOrEqual(5);
    for (const { file, tag, source } of roots) {
        expect(`${file}: ${/\s:data-motion="motion"/.test(tag)}`).toBe(`${file}: true`);
        expect(`${file}: ${/const motion = useMotionAttribute\(\);/.test(source)}`).toBe(`${file}: true`);
    }
});
