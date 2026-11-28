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
// A code block, mounted: the text a person fenced, coloured by Rock's highlighter only when they
// named a language it knows. The highlighter's output is markup, so it is read as untrusted: only
// spans with the highlighter's own class names and text ever reach the page, and the text drawn is
// always exactly the text sent. The highlighter loads on the first named language, and colours one
// block at a time while the browser is idle, only blocks on screen, once per text.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import CodeBlock from "../../../../../src/Communication/Chat/ChatShell/components/codeBlock.partial.obs";

type Highlighter = {
    getLanguage: (name: string) => unknown;
    highlight: (text: string, options: { language: string, ignoreIllegals: boolean }) => { value: string };
};

/** The highlighter the block loads, swapped per test; it counts what it is asked. */
const mockHighlighter: { current: Highlighter, calls: string[] } = {
    current: { getLanguage: () => null, highlight: () => ({ value: "" }) },
    calls: []
};

jest.mock("@Obsidian/Libs/highlightJs", () => ({
    __esModule: true,
    default: {
        getLanguage: (name: string) => mockHighlighter.current.getLanguage(name),
        highlight: (text: string, options: { language: string, ignoreIllegals: boolean }) => {
            mockHighlighter.calls.push(text);
            return mockHighlighter.current.highlight(text, options);
        }
    }
}));

/** Rock's real highlighter, as the page loads it. */
function realHighlighter(): Highlighter {
    // eslint-disable-next-line @typescript-eslint/no-var-requires
    return require("../../../../../../Rock.JavaScript.Obsidian/node_modules/highlight.js/lib/common") as Highlighter;
}

/** A fake that knows one language and answers with the markup given. */
function answering(markup: (text: string) => string, language = "js"): Highlighter {
    return {
        getLanguage: name => name === language ? {} : undefined,
        highlight: text => ({ value: markup(text) })
    };
}

const escape = (text: string): string => text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");

/** The browser's idle callbacks, run by hand. */
let idle: IdleRequestCallback[] = [];
const mounted: VueWrapper[] = [];

beforeEach(() => {
    idle = [];
    mockHighlighter.calls = [];
    (window as unknown as { requestIdleCallback: (callback: IdleRequestCallback) => number }).requestIdleCallback = callback => {
        idle.push(callback);
        return idle.length;
    };
    (window as unknown as { cancelIdleCallback: (id: number) => void }).cancelIdleCallback = () => undefined;
});

afterEach(() => {
    while (mounted.length > 0) {
        mounted.pop()?.unmount();
    }
    delete (window as unknown as { requestIdleCallback?: unknown }).requestIdleCallback;
    delete (window as unknown as { cancelIdleCallback?: unknown }).cancelIdleCallback;
});

function draw(props: { text: string, lang?: string | null, isClipped?: boolean }): VueWrapper {
    const wrapper = mount(CodeBlock, { props, attachTo: document.body });
    mounted.push(wrapper);
    return wrapper;
}

/** Lets the highlighter load, then runs the idle callbacks waiting, one at a time, as the browser would. */
async function runIdle(times = Infinity): Promise<number> {
    let ran = 0;
    await flushPromises();
    while (idle.length > 0 && ran < times) {
        idle.shift()?.({ didTimeout: false, timeRemaining: () => 50 });
        ran++;
        await flushPromises();
    }
    return ran;
}

/** Every element under the block's code, by tag. */
function tags(wrapper: VueWrapper): string[] {
    return Array.from(wrapper.get("code").element.querySelectorAll("*")).map(element => element.tagName.toLowerCase());
}

describe("a code block", () => {
    test("draws its text as it was sent, in a pre", () => {
        const wrapper = draw({ text: "let a = 1;\n  let b = 2;" });

        expect(wrapper.get("pre").element.getAttribute("data-testid")).toBe("code-block");
        expect(wrapper.get("code").element.textContent).toBe("let a = 1;\n  let b = 2;");
    });

    test("with no language named, never loads or asks the highlighter", async () => {
        mockHighlighter.current = answering(text => `<span class="hljs-keyword">${escape(text)}</span>`);
        const wrapper = draw({ text: "plain words one" });
        await runIdle();

        expect(mockHighlighter.calls).toEqual([]);
        expect(tags(wrapper)).toEqual([]);
    });

    test("in a language the highlighter knows, is coloured by its classes", async () => {
        mockHighlighter.current = answering(() => "<span class=\"hljs-keyword\">let</span> a = <span class=\"hljs-number\">1</span>;");
        const wrapper = draw({ text: "let a = 1;", lang: "js" });
        await runIdle();

        expect(wrapper.get(".hljs-keyword").text()).toBe("let");
        expect(wrapper.get(".hljs-number").text()).toBe("1");
        expect(wrapper.get("code").element.textContent).toBe("let a = 1;");
    });

    test("in a language it does not know, stays plain", async () => {
        mockHighlighter.current = answering(text => `<span class="hljs-keyword">${escape(text)}</span>`, "js");
        const wrapper = draw({ text: "IDENTIFICATION DIVISION.", lang: "cobol" });
        await runIdle();

        expect(mockHighlighter.calls).toEqual([]);
        expect(tags(wrapper)).toEqual([]);
        expect(wrapper.get("code").element.textContent).toBe("IDENTIFICATION DIVISION.");
    });

    test("a hint that is not a language name is never asked about", async () => {
        const asked: string[] = [];
        mockHighlighter.current = { getLanguage: name => { asked.push(name); return {}; }, highlight: () => ({ value: "" }) };
        draw({ text: "x hint", lang: "<img src=x>" });
        draw({ text: "y hint", lang: "a".repeat(21) });
        await runIdle();

        expect(asked).toEqual([]);
        expect(mockHighlighter.calls).toEqual([]);
    });

    test("over 1,500 characters stays plain, and at 1,500 is coloured", async () => {
        mockHighlighter.current = answering(text => `<span class="hljs-string">${escape(text)}</span>`);
        const over = draw({ text: "x".repeat(1501), lang: "js" });
        const at = draw({ text: "y".repeat(1500), lang: "js" });
        await runIdle();

        expect(mockHighlighter.calls).toEqual(["y".repeat(1500)]);
        expect(tags(over)).toEqual([]);
        expect(tags(at)).toEqual(["span"]);
    });

    test("clipped, in a list's row, stays plain and draws nothing to scroll or focus", async () => {
        mockHighlighter.current = answering(text => `<span class="hljs-string">${escape(text)}</span>`);
        const wrapper = draw({ text: "clipped text", lang: "js", isClipped: true });
        await runIdle();

        expect(mockHighlighter.calls).toEqual([]);
        expect(wrapper.get("pre").classes()).toContain("is-clipped");
        expect(wrapper.get("pre").attributes("tabindex")).toBeUndefined();
    });
});

describe("the highlighter's markup", () => {
    test("an image or a script it returns is never drawn; only spans and text reach the page", async () => {
        const added: string[] = [];
        const observer = new MutationObserver(records => records.forEach(record => record.addedNodes.forEach(node => {
            if (node instanceof Element) {
                added.push(node.tagName.toLowerCase(), ...Array.from(node.querySelectorAll("*")).map(inner => inner.tagName.toLowerCase()));
            }
        })));
        observer.observe(document.body, { childList: true, subtree: true });
        const liveWrites: string[] = [];
        const descriptor = Object.getOwnPropertyDescriptor(Element.prototype, "innerHTML")!;
        const innerHtml = jest.spyOn(Element.prototype, "innerHTML", "set").mockImplementation(function (this: Element, value: string) {
            // the markup reaching a live element; the test page clearing its own holder is not that
            if (this.isConnected && value.includes("hljs")) {
                liveWrites.push(value);
            }
            descriptor.set!.call(this, value);
        });

        try {
            mockHighlighter.current = answering(() => "<img src=\"x\" onerror=\"window.hit = 1\"><span class=\"hljs-keyword\" onclick=\"window.hit = 2\" style=\"color: red\">alert</span>(<script>1</script>)");
            const wrapper = draw({ text: "alert(1)", lang: "js" });
            await runIdle();
            observer.takeRecords();

            expect(tags(wrapper).every(tag => tag === "span")).toBe(true);
            expect(added.filter(tag => tag === "img" || tag === "script")).toEqual([]);
            expect(liveWrites).toEqual([]);
            const keyword = wrapper.get(".hljs-keyword");
            expect(keyword.attributes("onclick")).toBeUndefined();
            expect(keyword.attributes("style")).toBeUndefined();
            expect(wrapper.get("code").element.textContent).toBe("alert(1)");
        }
        finally {
            observer.disconnect();
            innerHtml.mockRestore();
        }
    });

    test("keeps only the highlighter's own class names", async () => {
        mockHighlighter.current = answering(() => "<span class=\"hljs-title function_ evil HLJS-KEYWORD hljs- chat-shell x_y hljs-keyword2\">run</span>");
        const wrapper = draw({ text: "run", lang: "js" });
        await runIdle();

        const span = wrapper.get("code span");
        expect(Array.from(span.element.classList).sort()).toEqual(["function_", "hljs-title"]);
    });

    test("takes class names from spans only, never from another element", async () => {
        mockHighlighter.current = answering(() => "<b class=\"hljs-keyword\">bold</b> <a class=\"hljs-string\" href=\"https://x.org\">link</a>");
        const wrapper = draw({ text: "bold link", lang: "js" });
        await runIdle();

        expect(tags(wrapper)).toEqual([]);
        expect(wrapper.get("code").element.textContent).toBe("bold link");
    });

    test("markup that would change the text drawn is dropped, and the text is drawn plain", async () => {
        mockHighlighter.current = answering(() => "<span class=\"hljs-keyword\">let</span> b = 2; // not what was sent");
        const wrapper = draw({ text: "let c = 3;", lang: "js" });
        await runIdle();

        expect(tags(wrapper)).toEqual([]);
        expect(wrapper.get("code").element.textContent).toBe("let c = 3;");
    });

    test("a highlighter that throws leaves the block plain", async () => {
        mockHighlighter.current = { getLanguage: () => ({}), highlight: () => { throw new Error("bad"); } };
        const wrapper = draw({ text: "throws here", lang: "js" });
        await runIdle();

        expect(tags(wrapper)).toEqual([]);
        expect(wrapper.get("code").element.textContent).toBe("throws here");
    });
});

describe("when the colouring runs", () => {
    test("one block per idle callback", async () => {
        mockHighlighter.current = answering(text => `<span class="hljs-string">${escape(text)}</span>`);
        const first = draw({ text: "one block", lang: "js" });
        const second = draw({ text: "two block", lang: "js" });
        const third = draw({ text: "three block", lang: "js" });

        await runIdle(1);
        expect([first, second, third].map(wrapper => wrapper.findAll(".hljs-string").length)).toEqual([1, 0, 0]);

        await runIdle();
        expect([first, second, third].map(wrapper => wrapper.findAll(".hljs-string").length)).toEqual([1, 1, 1]);
    });

    test("only a block on screen is coloured, once it comes on screen", async () => {
        const watched: Array<{ callback: IntersectionObserverCallback, targets: Element[] }> = [];
        const original = (window as unknown as { IntersectionObserver?: unknown }).IntersectionObserver;
        (window as unknown as { IntersectionObserver: unknown }).IntersectionObserver = class {
            private readonly entry: { callback: IntersectionObserverCallback, targets: Element[] };

            constructor(callback: IntersectionObserverCallback) {
                this.entry = { callback, targets: [] };
                watched.push(this.entry);
            }

            observe(target: Element): void {
                this.entry.targets.push(target);
            }

            unobserve(): void {
                return;
            }

            disconnect(): void {
                return;
            }
        };
        const report = (isIntersecting: boolean): void => watched.forEach(({ callback, targets }) => callback(targets.map(target => ({
            isIntersecting,
            target,
            boundingClientRect: { bottom: 0 } as DOMRectReadOnly,
            rootBounds: { top: 0 } as DOMRectReadOnly
        } as IntersectionObserverEntry)), {} as IntersectionObserver));

        try {
            mockHighlighter.current = answering(text => `<span class="hljs-string">${escape(text)}</span>`);
            const wrapper = draw({ text: "far below", lang: "js" });
            report(false);
            await runIdle();
            expect(mockHighlighter.calls).toEqual([]);

            report(true);
            await runIdle();
            expect(wrapper.findAll(".hljs-string")).toHaveLength(1);
        }
        finally {
            (window as unknown as { IntersectionObserver?: unknown }).IntersectionObserver = original;
        }
    });

    test("the same text in the same language is coloured once, and at once when drawn again", async () => {
        mockHighlighter.current = answering(text => `<span class="hljs-string">${escape(text)}</span>`);
        const first = draw({ text: "cached text", lang: "js" });
        await runIdle();
        expect(first.findAll(".hljs-string")).toHaveLength(1);
        first.unmount();
        mounted.splice(mounted.indexOf(first), 1);

        const again = draw({ text: "cached text", lang: "js" });

        expect(again.findAll(".hljs-string")).toHaveLength(1);
        expect(mockHighlighter.calls).toEqual(["cached text"]);
    });

    test("a block gone before its turn is never coloured, and nothing fails", async () => {
        mockHighlighter.current = answering(text => `<span class="hljs-string">${escape(text)}</span>`);
        const gone = draw({ text: "gone early", lang: "js" });
        gone.unmount();
        mounted.splice(mounted.indexOf(gone), 1);
        await runIdle();

        expect(mockHighlighter.calls).toEqual([]);
    });

    // A long body of markers a highlighter backtracks on is the worst a page meets: 50 such blocks
    // at the longest length that is still coloured, timed in this test DOM, whose parser is slower
    // than a browser's. The work is spread one block per idle callback, so the
    // page stays responsive if each callback stays under a long task (50 ms), and drawing the page
    // itself does no colouring at all.
    test("a page of 50 adversarial blocks stays within budget", async () => {
        mockHighlighter.current = realHighlighter();
        const shapes = ["x\n", "{", "\"", "/*", "<a ", "`${", "a(b[c{d\"e'f/*g", "$(", "#{", "'"];
        const languages = ["cpp", "javascript", "python", "sql", "xml", "css", "csharp", "bash", "json", "php"];

        const drawStart = performance.now();
        for (let index = 0; index < 50; index++) {
            const shape = shapes[index % shapes.length];
            draw({ text: shape.repeat(Math.floor((1500 - 2) / shape.length)) + String(index), lang: languages[index % languages.length] });
        }
        const drawMs = performance.now() - drawStart;

        await flushPromises();
        const slices: number[] = [];
        while (idle.length > 0) {
            const start = performance.now();
            idle.shift()?.({ didTimeout: false, timeRemaining: () => 50 });
            slices.push(performance.now() - start);
            await flushPromises();
        }

        slices.sort((a, b) => a - b);
        expect(slices).toHaveLength(50);
        expect(mockHighlighter.calls).toHaveLength(50);
        expect(slices[Math.floor(slices.length * 0.95)]).toBeLessThan(50);
        expect(drawMs).toBeLessThan(1000);
    }, 60000);
});
