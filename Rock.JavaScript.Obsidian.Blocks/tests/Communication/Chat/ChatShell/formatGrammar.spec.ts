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
// The client's copy of the platform's display builder. The box draws a body by its parse and a
// send not yet stored draws the pieces the parse projects, so the pieces must be the builder's own
// for every body. The cells below are the builder's answers as its own tests state them; the corpus
// beside this file holds thousands more, each answered by the builder itself.
import { readFileSync } from "fs";
import { join } from "path";
import { FormatDoc, formatPieces, FormatKnown, FormatRange, parseFormat } from "../../../../src/Communication/Chat/ChatShell/formatGrammar.partial";
import { DisplayPiece, EmojiGlyph } from "../../../../src/Communication/Chat/ChatShell/types.partial";

const lee = "a0000007-0000-4000-8000-000000000000";
const nan = "a0000009-0000-4000-8000-000000000000";
const leePiece: DisplayPiece = { type: "mention", text: "@Lee Leader", person_alias_guid: lee };
const allPiece: DisplayPiece = { type: "mention", text: "@all", all: true };

/** What the builder admits for a sender in the room: Lee and the room, never Nan. */
const admitted: FormatKnown = { mentions: new Map([[lee, leePiece], ["all", allPiece]]) };

function pieces(body: string, known: FormatKnown = admitted): DisplayPiece[] | null {
    return formatPieces(body, parseFormat(body), known);
}

const t = (text: string): DisplayPiece => ({ type: "text", text });
const m = (text: string, ...marks: string[]): DisplayPiece => ({ type: "text", text, marks });
const link = (text: string, url: string, ...marks: string[]): DisplayPiece => marks.length > 0 ? { type: "link", text, url, marks } : { type: "link", text, url };
const line = (text: string, kind: string, number?: number): DisplayPiece => number === undefined ? { type: "line", text, line: kind } : { type: "line", text, line: kind, number };
const code = (text: string, lang?: string): DisplayPiece => lang === undefined ? { type: "code_block", text } : { type: "code_block", text, lang };

/** A range as the box reads it, its marks and url only where it has them. */
function range(from: number, to: number, role: FormatRange["role"], marks: string[] = [], url?: string): FormatRange {
    return url === undefined ? { from, to, role, marks } as FormatRange : { from, to, role, marks, url } as FormatRange;
}

describe("formatPieces is the builder's answer", () => {
    test.each<[string, string, DisplayPiece[] | null]>([
        ["single stars are bold", "*b*", [m("b", "bold")]],
        ["double stars are bold too", "**b**", [m("b", "bold")]],
        ["underscores are italic", "_i_", [m("i", "italic")]],
        ["a tilde strikes through", "~s~", [m("s", "strike")]],
        ["and so do two", "~~s~~", [m("s", "strike")]],
        ["backticks are inline code", "`c`", [m("c", "code")]],
        ["marks nest, in one order", "say *bold _both_ bold* ok", [t("say "), m("bold ", "bold"), m("both", "bold", "italic"), m(" bold", "bold"), t(" ok")]],
        ["a closer drops another kind's opener inside it", "*a _b* c_", [m("a _b", "bold"), t(" c_")]],
        ["code can be bold", "*`x`*", [m("x", "bold", "code")]],
        ["nothing inside code is a mark", "`*x* _y_`", [m("*x* _y_", "code")]],
        ["two stars close only two", "**a*", null],
        ["runs of three are text", "***a***", null],
        ["two underscores are text", "a __b__ c", null],
        ["an underscore inside a word is text", "snake_case and my_var_name", null],
        ["a star between digits is text", "2*3*4 = 24", null],
        ["a star with a space on each side is text", "a * b * c", null],
        ["two bold words in a row", "*a* *b*", [m("a", "bold"), t(" "), m("b", "bold")]],
        ["a mark ends with its line", "*a\nb*", null],
        ["a closer may be followed by punctuation", "_quiet_, *loud*!", [m("quiet", "italic"), t(", "), m("loud", "bold"), t("!")]],
        ["an opener may follow a bracket or a quote", "(*a*) \"_b_\"", [t("("), m("a", "bold"), t(") \""), m("b", "italic"), t("\"")]],
        ["formatted lines", "> quote\n- dash\n* star\n12. twelve", [line("> ", "quote"), t("quote\n"), line("- ", "bullet"), t("dash\n"), line("* ", "bullet"), t("star\n"), line("12. ", "ordered", 12), t("twelve")]],
        ["a star and a space at a line's start is a bullet", "*bold* and\n* item", [m("bold", "bold"), t(" and\n"), line("* ", "bullet"), t("item")]],
        ["a marker is a marker only at a line's start", "a > b - c 1. d", null],
        ["and only with its space", ">no space\n-no\n1.no", null],
        ["a formatted line holds marks", "> *quoted*", [line("> ", "quote"), m("quoted", "bold")]],
        ["a number of ten digits starts no line", "1234567890. x", null],
        ["a fenced block keeps its lines and its language lower-cased", "```JS\nlet a = `b`;\n*c*\n```", [code("let a = `b`;\n*c*", "js")]],
        ["a fence with no language", "see\n```\nx\n```\nafter", [t("see\n"), code("x"), t("\nafter")]],
        ["three backticks around text on one line are a block", "run ```npm i``` now", [t("run "), code("npm i"), t(" now")]],
        ["inside a block nothing else is read", "```\n*no* <b> https://x.org :tada: [a](https://x.org)\n> - 1. \n```", [code("*no* <b> https://x.org :tada: [a](https://x.org)\n> - 1. ")]],
        ["an opening fence with no closing one is text", "```js\n*b*", [t("```js\n"), m("b", "bold")]],
        ["a fence with a language never closes a block", "```a\nx\n```b", null],
        ["a fence with a language inside a block is a line of it", "```a\n```b\n```", [code("```b", "a")]],
        ["a hint that is not a language name is dropped", "```two words\nx\n```", [code("x")]],
        ["a language name may hold + and #", "```C++\nx\n```", [code("x", "c++")]],
        ["a fence line ending in a carriage return is a fence", "```\r\nx\r\n```\r", [code("x\r")]],
        ["an empty block is an empty code block", "```\n```", [code("")]],
        ["a link inside code is code", "`https://x.org`", [m("https://x.org", "code")]],
        ["a bare link drops a trailing star, which closes its bold", "*see https://x.org*", [m("see ", "bold"), link("https://x.org", "https://x.org", "bold")]],
        ["an underscore inside a link is part of it", "_https://x.org/a_b_c_", [link("https://x.org/a_b_c", "https://x.org/a_b_c", "italic")]],
        ["a bare link keeps a balanced bracket", "see https://x.org/a). and (http://en.wikipedia.org/wiki/Foo_(bar)) now", [t("see "), link("https://x.org/a", "https://x.org/a"), t("). and ("), link("http://en.wikipedia.org/wiki/Foo_(bar)", "http://en.wikipedia.org/wiki/Foo_(bar)"), t(") now")]],
        ["a labelled link draws its label", "read [the docs](https://x.org/d?a=1#b) now", [t("read "), link("the docs", "https://x.org/d?a=1#b"), t(" now")]],
        ["two labelled links side by side", "[a](https://a.org)[b](https://b.org/x)", [link("a", "https://a.org"), link("b", "https://b.org/x")]],
        ["a label naming another host is kept", "[https://a.org](https://b.org)", [link("https://a.org", "https://b.org")]],
        ["only http and https make a labelled link", "[a](javascript:alert(1))", null],
        ["an address with a user part is a bare link", "[a](https://x.org@evil.com)", [t("[a]("), link("https://x.org@evil.com", "https://x.org@evil.com"), t(")")]],
        ["a label holding a control that reorders text is text", "[\u{202e}gro.x](https://x.org)", [t("[\u{202e}gro.x]("), link("https://x.org", "https://x.org"), t(")")]],
        ["a label with nothing visible is text", "[ ](https://x.org)", [t("[ ]("), link("https://x.org", "https://x.org"), t(")")]],
        ["a label of 200 characters counts them as typed", `[${"\u{fdfa}".repeat(200)}](https://x.org)`, [link("\u{fdfa}".repeat(200), "https://x.org")]],
        ["and one of 201 is text", `[${"\u{fdfa}".repeat(201)}](https://x.org)`, [t(`[${"\u{fdfa}".repeat(201)}](`), link("https://x.org", "https://x.org"), t(")")]],
        ["a label of 200 characters of four bytes", `[${"\u{1D11E}".repeat(200)}](https://x.org)`, [link("\u{1D11E}".repeat(200), "https://x.org")]],
        ["an address holding a control makes no link", "[Giving](https://evil.org/?\u{202e}moc)", null],
        ["an admitted mention inside code splits it", `\`a <@${lee}> b\``, [m("a ", "code"), leePiece, m(" b", "code")]],
        ["and a block, which resumes in its language", `\`\`\`sql\na <@${lee}> b\n\`\`\``, [code("a ", "sql"), leePiece, code(" b", "sql")]],
        ["a token for someone not admitted stays text in code", `\`<@${nan}>\``, [m(`<@${nan}>`, "code")]],
        ["the room's mention inside code", "`<@all>`", [allPiece]],
        ["a token longer than a guid is text", `<@${lee}> <@${lee}ab>`, [leePiece, t(` <@${lee}ab>`)]],
        ["a token after three backticks is a mention", `see \`\`\`<@${lee}> now`, [t("see ```"), leePiece, t(" now")]],
        ["a fence whose hint would be a token is no fence", `\`\`\`<@${lee}>\nlunch\n\`\`\``, [t("```"), leePiece, t("\nlunch\n```")]],
        ["a token on a fence line inside a block splits it", `\`\`\`js\n\`\`\`<@${lee}>\n\`\`\``, [code("```", "js"), leePiece]],
        ["a plain body has no pieces", "just words, nothing else", null],
        ["nor one whose markers all stay text", "a_b ~/path (*) and 2*3", null]
    ])("%s", (_what, body, expected) => {
        expect(pieces(body)).toEqual(expected);
    });

    test("a token for someone not admitted is text with its marks", () => {
        expect(pieces(`*hi <@${nan}>*`)).toEqual([m(`hi <@${nan}>`, "bold")]);
    });

    test("an admitted mention in a run carries no marks, and splits the run", () => {
        expect(pieces(`*hi <@${lee}> there*`)).toEqual([m("hi ", "bold"), leePiece, m(" there", "bold")]);
    });

    describe("emoji", () => {
        const tada: EmojiGlyph = { code: "tada", emoji: "\u{1F389}", image_url: null, label: "party popper" };
        const cedar: EmojiGlyph = { code: "cedar", emoji: null, image_url: "https://cdn.example/cedar.png", label: "cedar" };
        const withEmoji: FormatKnown = { mentions: admitted.mentions, emoji: new Map([["tada", tada], ["cedar", cedar]]) };

        test("a known code is its glyph, an unknown one or one in capitals is text", () => {
            expect(pieces(":tada: yay :nope: :TADA: :cedar:", withEmoji)).toEqual([
                { type: "emoji", text: ":tada:", code: "tada", emoji: "\u{1F389}", label: "party popper" },
                t(" yay :nope: :TADA: "),
                { type: "emoji", text: ":cedar:", code: "cedar", image_url: "https://cdn.example/cedar.png", label: "cedar" }
            ]);
        });

        test("a glyph takes its closing colon, so the next code cannot open on it", () => {
            expect(pieces(":tada:cedar:", withEmoji)).toEqual([
                { type: "emoji", text: ":tada:", code: "tada", emoji: "\u{1F389}", label: "party popper" },
                t("cedar:")
            ]);
        });

        test("an emoji in a run carries no marks", () => {
            expect(pieces("*yay :tada:*", withEmoji)).toEqual([
                m("yay ", "bold"),
                { type: "emoji", text: ":tada:", code: "tada", emoji: "\u{1F389}", label: "party popper" }
            ]);
        });

        test("inside code a code is text", () => {
            expect(pieces("`:tada:`", withEmoji)).toEqual([m(":tada:", "code")]);
        });
    });

    test("a body of more than 500 pieces keeps 499 and draws the rest as one text piece", () => {
        const drawn = pieces("*a* ".repeat(300));

        expect(drawn).toHaveLength(500);
        expect(drawn?.[498]).toEqual(m("a", "bold"));
        expect(drawn?.[499]).toEqual(t(` ${"a ".repeat(50)}`));
    });

    test("one of exactly 500 keeps them all", () => {
        const drawn = pieces("*a* ".repeat(250));

        expect(drawn).toHaveLength(500);
        expect(drawn?.[498]).toEqual(m("a", "bold"));
        expect(drawn?.[499]).toEqual(t(" "));
    });
});

describe("parseFormat is what the box draws", () => {
    test("a closed run's markers are markers and its words carry its mark", () => {
        expect(parseFormat("*b*")).toEqual<FormatDoc>({
            lines: [{ from: 0, to: 3, kind: "plain" }],
            ranges: [range(0, 1, "marker"), range(1, 2, "text", ["bold"]), range(2, 3, "marker")]
        });
    });

    test("an unclosed marker is text", () => {
        expect(parseFormat("*b").ranges).toEqual([range(0, 2, "text")]);
    });

    test("a labelled link is its label as a link, its brackets and address hidden", () => {
        const url = "https://x.org";
        expect(parseFormat(`[a](${url})`).ranges).toEqual([
            range(0, 1, "marker"),
            range(1, 2, "link", [], url),
            range(2, 4, "marker"),
            range(4, 4 + url.length, "address", [], url),
            range(4 + url.length, 5 + url.length, "marker")
        ]);
    });

    test("a bare link is a link of its own words", () => {
        expect(parseFormat("see https://x.org.").ranges).toEqual([range(0, 4, "text"), range(4, 17, "link", [], "https://x.org"), range(17, 18, "text")]);
    });

    test("a one-line block typed inside a line carries the block mark between its markers", () => {
        expect(parseFormat("run ```npm i``` now").ranges).toEqual([
            range(0, 4, "text"),
            range(4, 7, "marker"),
            range(7, 12, "text", ["block"]),
            range(12, 15, "marker"),
            range(15, 19, "text")
        ]);
    });

    test("a mention token is one range inside a run, which carries the run's marks", () => {
        const body = `*hi <@${lee}>*`;
        expect(parseFormat(body).ranges).toEqual([
            range(0, 1, "marker"),
            range(1, 4, "text", ["bold"]),
            range(4, 43, "token", ["bold"]),
            range(43, 44, "marker")
        ]);
    });

    test("a token inside code is one range carrying the code mark", () => {
        expect(parseFormat(`\`a <@${lee}>\``).ranges).toEqual([
            range(0, 1, "marker"),
            range(1, 3, "text", ["code"]),
            range(3, 42, "token", ["code"]),
            range(42, 43, "marker")
        ]);
    });

    test("a :name: code is a shortcode range, its closing colon starting the next", () => {
        expect(parseFormat(":tada: yay").ranges).toEqual([range(0, 5, "shortcode"), range(5, 10, "text")]);
    });

    test("inside code a :name: code is code", () => {
        expect(parseFormat("`:tada:`").ranges).toEqual([range(0, 1, "marker"), range(1, 7, "text", ["code"]), range(7, 8, "marker")]);
    });

    test("formatted lines carry their marker's end and a numbered line its typed number", () => {
        expect(parseFormat("> q\n- b\n* s\n007. x").lines).toEqual([
            { from: 0, to: 3, kind: "quote", markerTo: 2 },
            { from: 4, to: 7, kind: "bullet", markerTo: 6 },
            { from: 8, to: 11, kind: "bullet", markerTo: 10 },
            { from: 12, to: 18, kind: "ordered", markerTo: 17, number: 7 }
        ]);
    });

    test("a fenced block's lines are code between two fence lines, the opening one naming its language", () => {
        const doc = parseFormat("```JS\nk\n```");

        expect(doc.lines).toEqual([
            { from: 0, to: 5, kind: "fence", lang: "js" },
            { from: 6, to: 7, kind: "code" },
            { from: 8, to: 11, kind: "fence" }
        ]);
        expect(doc.ranges).toEqual([range(0, 5, "marker"), range(6, 7, "text"), range(8, 11, "marker")]);
    });

    test.each([
        "say *bold _both_ bold* ok",
        "> quote\n- dash\n* star\n12. twelve",
        "```JS\nlet a = `b`;\n*c*\n```\nafter *x*",
        `[a](https://x.org@evil.com) <@${lee}> \`<@all>\` :tada:smile: https://a.org/x_(y)) end`,
        "*a _b* c_ ~~s~~ **b** run ```npm i``` now",
        ""
    ])("ranges tile each line after its marker: %j", body => {
        const doc = parseFormat(body);
        let at = 0;
        for (const each of doc.lines) {
            expect(each.from).toBe(at);
            let next = each.markerTo ?? each.from;
            for (const piece of doc.ranges.filter(r => r.from >= each.from && r.to <= each.to)) {
                expect(piece.from).toBe(next);
                expect(piece.to).toBeGreaterThan(piece.from);
                next = piece.to;
            }
            expect(next).toBe(each.to);
            at = each.to + 1;
        }
        expect(at).toBe(body.length + 1);
        expect(doc.ranges.every(r => doc.lines.some(l => r.from >= l.from && r.to <= l.to))).toBe(true);
    });
});

// The corpus beside this file: the bodies the builder's own tests hand it, seeded random mixes of
// markers, fences, links, tokens and newlines, and a body on each side of every edge of the
// database's space and punctuation classes, each with the answer the builder gave. The platform
// regenerates it from the builder and its CI fails when an answer moves, so a builder change
// reaches this copy as a failing body here. Who may be mentioned and what each code is are the
// builder's answers too, read from the corpus, so only the reading of the body is under test.
type Corpus = {
    locale: Record<string, string>;
    mentions: Record<string, DisplayPiece>;
    emoji: Record<string, EmojiGlyph>;
    bodies: { body: string; pieces: DisplayPiece[] | null }[];
};

describe("the format corpus", () => {
    let corpus: Corpus;
    let known: FormatKnown;

    beforeAll(() => {
        corpus = JSON.parse(readFileSync(join(__dirname, "formatCorpus.json"), "utf8")) as Corpus;
        known = {
            mentions: new Map(Object.entries(corpus.mentions)),
            emoji: new Map(Object.entries(corpus.emoji))
        };
    });

    test("holds the builder's own test bodies and thousands of mixes", () => {
        expect(corpus.bodies.length).toBeGreaterThan(2500);
        expect(corpus.bodies.map(b => b.body)).toContain("run ```npm i``` now");
    });

    // One assertion over every body, so a failing run names each body that differs with both
    // answers, rather than stopping at the first.
    // The database writes an object's keys shortest first, so pieces are compared with their keys sorted.
    const canonical = (value: unknown): string => JSON.stringify(value, (_key, each: unknown) => each !== null && typeof each === "object" && !Array.isArray(each)
        ? Object.fromEntries(Object.entries(each as Record<string, unknown>).sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0))
        : each);

    test("formatPieces gives the builder's answer for every body", () => {
        const differing = corpus.bodies
            .map(({ body, pieces: answer }) => ({ body, answer, ours: pieces(body, known) }))
            .filter(({ answer, ours }) => canonical(ours) !== canonical(answer));

        expect(differing.slice(0, 20)).toEqual([]);
        expect(differing.length).toBe(0);
    });

    test("the lines and ranges tile every body, so the box draws each character once", () => {
        const tiles = (body: string): boolean => {
            const doc = parseFormat(body);
            let at = 0;
            let index = 0;
            for (const each of doc.lines) {
                if (each.from !== at) {
                    return false;
                }
                let next = each.markerTo ?? each.from;
                for (; index < doc.ranges.length && doc.ranges[index].from < each.to; index++) {
                    const range = doc.ranges[index];
                    if (range.from !== next || range.to <= range.from || range.to > each.to) {
                        return false;
                    }
                    next = range.to;
                }
                if (next !== each.to) {
                    return false;
                }
                at = each.to + 1;
            }
            return at === body.length + 1 && index === doc.ranges.length;
        };

        expect(corpus.bodies.filter(({ body }) => !tiles(body)).map(b => b.body)).toEqual([]);
    });
});

// The builder's own guard bodies: each shaped to make the most candidates, so a copy that rescans
// the rest of the body per unit grows with the square of it. The builder's guard doubles the body
// and draws the line at 2.5, but its readings are tens of milliseconds and these are one to three,
// where a busy machine read a linear copy at 4.2. So the body grows eight times here, with the line
// at 24: both lines are crossed once rescanning is about a third of the cost, and this one leaves
// three times the room for noise. Measured 2026-12-15 on a machine also building and running
// browsers: 4 to 16 for this copy, 42 to 56 for one made to rescan. The sizes take turns, so a burst
// of load falls on them all, and each keeps its fastest reading, since load only ever adds. Seven
// rounds at least, so none is judged on an unoptimized reading, and more only while it is over.
describe("cost grows with the body", () => {
    const reading = (body: string): number => {
        const started = performance.now();
        formatPieces(body, parseFormat(body), admitted);
        return performance.now() - started;
    };

    test.each<[string, number]>([
        ["[", 2500],
        [`[${"a".repeat(199)}`, 12],
        ["[a](https://x", 190],
        ["```a\n", 500],
        ["`", 2500],
        ["_", 2500],
        ["*a", 1250],
        ["> \n", 1250],
        ["*_~", 833],
        ["**a", 833],
        ["`a` ", 625],
        ["*a* ", 625]
    ])("%j repeated", (unit, n) => {
        const bodies = [n, 2 * n, 8 * n].map(count => `${unit.repeat(count)} *x*`);
        const fastest = bodies.map(() => Infinity);
        const growth = (): number => Math.max(fastest[2], 1) / Math.max(fastest[0], 1);
        const started = performance.now();
        for (let round = 0; round < 7 || (performance.now() - started < 2000 && !(fastest[1] < 50 && growth() < 24)); round++) {
            bodies.forEach((body, size) => {
                fastest[size] = Math.min(fastest[size], reading(body));
            });
        }

        expect(fastest[1]).toBeLessThan(50);
        expect(growth()).toBeLessThan(24);
    });
});
