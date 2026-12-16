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

        expect(wrapper.get(".chat-syn-keyword").text()).toBe("let");
        expect(wrapper.get(".chat-syn-number").text()).toBe("1");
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
        mockHighlighter.current = {
            getLanguage: name => {
                asked.push(name);
                return {};
            },
            highlight: () => ({ value: "" })
        };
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

    // A block that clips its own overflow is a box of its own, whose lines a row's line clamp
    // neither counts nor cuts, so a clipped block leaves the clipping to the row around it.
    test("clipped, it clips nothing of its own, so a row's line clamp counts it", async () => {
        const { readFileSync } = await import("fs");
        const { join } = await import("path");
        const source = readFileSync(join(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8");
        const clipped = /\.chat-code-block\.is-clipped\s*\{([^}]*)\}/.exec(source);

        expect(clipped).not.toBeNull();
        // visible, taking back the scroller a feed's block is
        expect(clipped?.[1]).toMatch(/overflow:\s*visible;/);
        expect(clipped?.[1]).not.toMatch(/overflow:\s*(hidden|auto|scroll|clip)/);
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
            const keyword = wrapper.get(".chat-syn-keyword");
            expect(keyword.attributes("onclick")).toBeUndefined();
            expect(keyword.attributes("style")).toBeUndefined();
            expect(wrapper.get("code").element.textContent).toBe("alert(1)");
        }
        finally {
            observer.disconnect();
            innerHtml.mockRestore();
        }
    });

    // Rock's highlighter puts its own light sheet on the page, so a class of its reaching the page
    // would be coloured by that sheet; the block draws only the chat's own role classes.
    test("draws each span's role in the chat's own class, never a class of the highlighter's or anyone's", async () => {
        mockHighlighter.current = answering(() => "<span class=\"hljs-title function_ evil HLJS-KEYWORD hljs- chat-shell x_y hljs-keyword2\">run</span>");
        const wrapper = draw({ text: "run", lang: "js" });
        await runIdle();

        const span = wrapper.get("code span");
        expect(Array.from(span.element.classList)).toEqual(["chat-syn-title"]);
    });

    test("reads every scope through one table: built-ins, variables, operators, a class's title, emphasis and strong", async () => {
        const scopes: ReadonlyArray<readonly [string, string]> = [
            ["hljs-built_in", "chat-syn-meta"],
            ["hljs-variable", "chat-syn-number"],
            ["hljs-variable language_", "chat-syn-keyword"],
            ["hljs-operator", "chat-syn-number"],
            ["hljs-title class_", "chat-syn-title"],
            ["hljs-title class_ inherited__", "chat-syn-title"],
            ["hljs-title function_", "chat-syn-title"],
            ["hljs-emphasis", "chat-syn-emphasis"],
            ["hljs-strong", "chat-syn-strong"]
        ];
        mockHighlighter.current = answering(() => scopes.map(([scope], index) => `<span class="${scope}">w${index}</span>`).join(" "));
        const text = scopes.map((_, index) => `w${index}`).join(" ");
        const wrapper = draw({ text, lang: "js" });
        await runIdle();

        expect(wrapper.findAll("code span").map(span => [span.text(), span.attributes("class")])).toEqual(scopes.map(([, role], index) => [`w${index}`, role]));
    });

    test("a scope the table does not name draws as plain text, though it sits in a coloured one", async () => {
        mockHighlighter.current = answering(() => "<span class=\"hljs-string\">`Hello <span class=\"hljs-subst\">${name}</span>`</span> <span class=\"hljs-params\">p</span> <span class=\"hljs-constructor\">c</span>");
        const wrapper = draw({ text: "`Hello ${name}` p c", lang: "js" });
        await runIdle();

        expect(wrapper.findAll("code span").map(span => [span.element.textContent, span.attributes("class")])).toEqual([["`Hello ", "chat-syn-string"], ["`", "chat-syn-string"]]);
        expect(wrapper.get("code").element.textContent).toBe("`Hello ${name}` p c");
    });

    test("Rock's real highlighter draws no class of its own, and a function's name in the title role", async () => {
        mockHighlighter.current = realHighlighter();
        const wrapper = draw({ text: "function greet(name) { return `Hello ${name}`; }", lang: "javascript" });
        await runIdle();

        const classes = wrapper.findAll("code span").map(span => span.attributes("class"));
        expect(classes.length).toBeGreaterThan(0);
        expect(classes.every(name => /^chat-syn-[a-z]+$/.test(name ?? ""))).toBe(true);
        expect(wrapper.findAll(".chat-syn-title").map(span => span.text())).toContain("greet");
        expect(wrapper.findAll("code span").some(span => span.text().includes("${name}"))).toBe(false);
    });

    // Members share Rock's Lava in code blocks; coloured or not, the template is its text, and
    // nothing in it runs ("LAVA RAN" is what its first tag would print if it did).
    test("Lava a person pasted, coloured by Rock's real highlighter, is drawn as typed", async () => {
        const pasted = "{{ 'Lava ran' | Upcase }} {% execute %}return \"ran\";{% endexecute %} {% sql %}SELECT 1{% endsql %} {[ panel ]}{[ endpanel ]} {% raw %}x{% endraw %}";
        mockHighlighter.current = realHighlighter();
        const plain = draw({ text: pasted });
        const coloured = draw({ text: pasted, lang: "sql" });
        await runIdle();

        expect(plain.get("code").element.textContent).toBe(pasted);
        expect(coloured.findAll("code span").length).toBeGreaterThan(0);
        expect(coloured.get("code").element.textContent).toBe(pasted);
        expect(coloured.get("code").element.textContent).not.toContain("LAVA RAN");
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
        mockHighlighter.current = {
            getLanguage: () => ({}),
            highlight: () => {
                throw new Error("bad");
            }
        };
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
        expect([first, second, third].map(wrapper => wrapper.findAll(".chat-syn-string").length)).toEqual([1, 0, 0]);

        await runIdle();
        expect([first, second, third].map(wrapper => wrapper.findAll(".chat-syn-string").length)).toEqual([1, 1, 1]);
    });

    test("only a block on screen is coloured, once it comes on screen", async () => {
        const watched: Array<{ callback: IntersectionObserverCallback, targets: Element[] }> = [];
        const original = (window as unknown as Record<"IntersectionObserver", unknown>).IntersectionObserver;
        (window as unknown as Record<"IntersectionObserver", unknown>).IntersectionObserver = class {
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
            expect(wrapper.findAll(".chat-syn-string")).toHaveLength(1);
        }
        finally {
            (window as unknown as Record<"IntersectionObserver", unknown>).IntersectionObserver = original;
        }
    });

    test("the same text in the same language is coloured once, and at once when drawn again", async () => {
        mockHighlighter.current = answering(text => `<span class="hljs-string">${escape(text)}</span>`);
        const first = draw({ text: "cached text", lang: "js" });
        await runIdle();
        expect(first.findAll(".chat-syn-string")).toHaveLength(1);
        first.unmount();
        mounted.splice(mounted.indexOf(first), 1);

        const again = draw({ text: "cached text", lang: "js" });

        expect(again.findAll(".chat-syn-string")).toHaveLength(1);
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
});

/*
    The worst a page meets: long bodies of markers a highlighter backtracks on, each in a language
    that reads that marker. A page stays responsive while every idle callback stays under a long
    task (50 ms). That rests on drawing a page colouring nothing, on each callback colouring one
    block no longer than the cap (held without a clock), and on the cost of colouring the worst
    block at the cap, which is timed, but never in milliseconds against a fixed number: a loaded
    machine running many suites at once stretches every millisecond. The cap itself is held by the
    cell on 1,500 characters above.
*/
describe("a page of adversarial blocks", () => {
    const shapes = ["x\n", "{", "\"", "/*", "<a ", "`${", "a(b[c{d\"e'f/*g", "$(", "#{", "'"];
    const languages = ["cpp", "javascript", "python", "sql", "xml", "css", "csharp", "bash", "json", "php"];

    /** A fixed piece of work, the same on every run, timed: the unit a block's cost is counted in. */
    function unitOfWork(): number {
        const start = performance.now();
        let text = "";
        for (let index = 0; index < 20000; index++) {
            text += String.fromCharCode(97 + index % 26) + (index % 7 === 0 ? "\n" : "");
        }
        let found = 0;
        for (let pass = 0; pass < 20; pass++) {
            found += (text.match(/[aeiou]+[^aeiou\n]*/g) ?? []).length;
        }
        const spent = performance.now() - start;
        return found > 0 ? spent : Infinity;
    }

    /** The shape at an index repeated to about a length, ended with a tag so no two texts are kept as one. */
    function adversarial(index: number, length: number, tag: string): { text: string, lang: string } {
        const shape = shapes[index % shapes.length];
        return { text: shape.repeat(Math.floor((length - tag.length) / shape.length)) + tag, lang: languages[index % languages.length] };
    }

    // Which blocks are coloured and when is the block's doing, not the highlighter's, so a fake that
    // knows every language stands in, and the cell does no colouring work worth timing.
    test("drawing 50 colours none of them, and each idle callback then colours one, within the cap", async () => {
        mockHighlighter.current = {
            getLanguage: () => ({}),
            highlight: text => ({ value: `<span class="hljs-string">${escape(text)}</span>` })
        };
        for (let index = 0; index < 50; index++) {
            draw(adversarial(index, 1500, String(index).padStart(2, "0")));
        }
        await flushPromises();

        expect(mockHighlighter.calls).toEqual([]);

        let turns = 0;
        while (idle.length > 0) {
            const before = mockHighlighter.calls.length;
            idle.shift()?.({ didTimeout: false, timeRemaining: () => 50 });
            expect(mockHighlighter.calls.length - before).toBe(1);
            turns++;
            await flushPromises();
        }

        expect(turns).toBe(50);
        expect(new Set(mockHighlighter.calls).size).toBe(50);
        expect(Math.max(...mockHighlighter.calls.map(text => text.length))).toBe(1500);
    }, 60000);

    // A cost is the least of several turns, since a busy machine only ever adds time, and it is
    // counted in units of a fixed piece of work timed beside it, so a machine slowed throughout by
    // other suites slows both alike and the count holds. On the developer machine the cap was
    // measured on, at rest, the unit takes about 2.5 ms, so 20 units is the long task's 50 ms there;
    // the worst shape there costs about 6 units, and up to 9 with the machine busy.
    test("colouring the worst of them costs each idle callback less than a long task", async () => {
        mockHighlighter.current = realHighlighter();
        const repeats = 7;
        let turn = 0;

        /** The time the block's one idle callback takes to colour a text not coloured before. */
        async function cost(index: number): Promise<number> {
            const block = draw(adversarial(index, 1500, `#${turn++}`));
            await flushPromises();
            const start = performance.now();
            idle.shift()?.({ didTimeout: false, timeRemaining: () => 50 });
            const spent = performance.now() - start;
            block.unmount();
            mounted.splice(mounted.indexOf(block), 1);
            return spent;
        }

        const overBudget: string[] = [];
        for (let index = 0; index < shapes.length; index++) {
            let leastBlock = Infinity;
            let leastUnit = Infinity;
            for (let repeat = 0; repeat < repeats; repeat++) {
                leastUnit = Math.min(leastUnit, unitOfWork());
                leastBlock = Math.min(leastBlock, await cost(index));
            }
            if (leastBlock / leastUnit >= 20) {
                overBudget.push(`${languages[index]} ${JSON.stringify(shapes[index])}: ${(leastBlock / leastUnit).toFixed(1)} units (${leastBlock.toFixed(1)} ms, unit ${leastUnit.toFixed(2)} ms)`);
            }
        }

        expect(mockHighlighter.calls).toHaveLength(shapes.length * repeats);
        expect(overBudget).toEqual([]);
    }, 60000);
});
