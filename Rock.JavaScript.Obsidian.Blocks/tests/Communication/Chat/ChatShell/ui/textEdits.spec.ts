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
import { readFileSync } from "fs";
import { join } from "path";
import { parseFormat } from "../../../../../src/Communication/Chat/ChatShell/formatGrammar.partial";
import { continued, deleted, editAtCaret, fenced, OpenRun, parseHeld, prefixed, resolved, TextEdit, wrapped } from "../../../../../src/Communication/Chat/ChatShell/ui/textEdits.partial";

describe("formatting the selection", () => {
    test.each(["*", "_", "~", "`"])("%s keeps the selected words inside, spaces outside", marker => {
        const text = `say ${marker}word${marker} now`;
        const edit = wrapped("say word now", 3, 9, [marker]);
        expect(edit).toEqual({ text, start: 5, end: 9 });
        expect(parseFormat(text).ranges.filter(range => range.role === "marker")).toHaveLength(2);
        expect(wrapped(text, 5, 9, [marker])).toEqual({ text: "say word now", start: 4, end: 8 });
    });

    test("an empty selection opens a pair, a selection of spaces does nothing", () => {
        expect(wrapped("hi ", 3, 3, ["*"])).toEqual({ text: "hi **", start: 4, end: 4 });
        expect(wrapped("hi ", 2, 3, ["*"])).toBeNull();
    });

    test("a selection can include the markers or join two runs", () => {
        expect(wrapped("**word**", 0, 8, ["*", "**"])).toEqual({ text: "word", start: 0, end: 4 });
        expect(wrapped("*a* and *b*", 0, 11, ["*", "**"])?.text).toBe("*a and b*");
    });

    test("each line keeps its own prefix outside the mark", () => {
        const text = "- one\n> two\n3. three";
        expect(wrapped(text, 0, text.length, ["*"])?.text).toBe("- *one*\n> *two*\n3. *three*");
    });

    test("a block of code among the selected lines keeps its own words", () => {
        const text = "before\n```\nrun()\n```\nnext";
        const bold = wrapped(text, 0, text.length, ["*"]);
        expect(bold).toEqual({ text: "*before*\n```\nrun()\n```\n*next*", start: 1, end: 28 });
        expect(wrapped(bold!.text, 0, bold!.text.length, ["*"])).toEqual({ text, start: 0, end: text.length });
        expect(wrapped(text, 11, 16, ["*"])).toBeNull();
    });

    test.each([
        ["bullet", "- one\n- two"],
        ["numbered", "1. one\n2. two"],
        ["quote", "> one\n> two"]
    ] as const)("%s toggles on whole lines", (kind, text) => {
        expect(prefixed("one\ntwo", 1, 5, kind)).toEqual({ text, start: 0, end: text.length });
        expect(prefixed(text, 0, text.length, kind)).toEqual({ text: "one\ntwo", start: 0, end: 7 });
        expect(prefixed("one\ntwo", 6, 6, kind).text.startsWith("one\n")).toBe(true);
    });

    test("numbering a mixed list counts existing numbers and skips blank lines", () => {
        const text = "1. Apples\nBananas\n\n8. Cherries";
        expect(prefixed(text, 0, text.length, "numbered").text).toBe("1. Apples\n2. Bananas\n\n3. Cherries");
    });

    test("a tool on a blank first line leaves the next line alone", () => {
        expect(prefixed("\nabc", 0, 0, "quote")).toEqual({ text: "> \nabc", start: 2, end: 2 });
        expect(fenced("\nabc", 0, 0)).toEqual({ text: "```\n\n```\nabc", start: 4, end: 4 });
    });

    test("fences keep the selection on the code, even when empty", () => {
        const text = "say\n```\nlet a\nlet b\n```";
        expect(fenced("say\nlet a\nlet b", 6, 13)).toEqual({ text, start: 8, end: 19 });
        expect(fenced(text, 9, 18)).toEqual({ text: "say\nlet a\nlet b", start: 4, end: 15 });
        expect(fenced("", 0, 0)).toEqual({ text: "```\n\n```", start: 4, end: 4 });
    });
});

/** A bar is the caret. Two bars bound a selection. */
function edit(marked: string): TextEdit {
    const [before, inside, after] = marked.split("|");
    return { text: before + inside + (after ?? ""), from: before.length, to: before.length + (after === undefined ? 0 : inside.length) };
}

describe("leaving a held run", () => {
    test.each([
        ["*Sunday |*", "*Sunday* |", "bold"],
        ["* Sunday*|", " *Sunday*|", "bold"],
        ["**  |Sunday|  **", "  **|Sunday|**  ", "bold"],
        ["_\u3000Sunday \t|_", "\u3000_Sunday_ \t|", "italic"],
        ["~~\u0085Sun|day\u001c~~", "\u0085~~Sun|day~~\u001c", "strike"],
        ["` x |`", " `x` |", "code"]
    ])("%s moves only edge spaces, the words still parse", (before, after, mark) => {
        const input = edit(before);
        const result = resolved(input, { from: 0, to: input.text.length });
        expect(result).toEqual(edit(after));
        expect(parseFormat(result.text).ranges.filter(r => r.marks.some(kind => kind === mark)).map(r => result.text.slice(r.from, r.to)))
            .toEqual([mark === "code" ? "x" : "Sunday"]);
    });

    test("resolves only the held pair, even beside literal stars and emoji", () => {
        expect(resolved(edit("🌙 **| hi *"), { from: 3, to: 5 })).toEqual(edit("🌙 | hi *"));
        expect(resolved(edit("|x ** y|"), { from: 2, to: 4 })).toEqual(edit("|x  y|"));
        expect(resolved(edit("*|*"), { from: 0, to: 2 })).toEqual(edit("|"));
        expect(resolved(edit("_ | _"), { from: 0, to: 4 })).toEqual(edit(" | "));
        expect(resolved(edit("**|"), null)).toEqual(edit("**|"));
    });
});

describe("Shift and Enter", () => {
    test.each([
        ["- one|", "- one\n- |", "bullet"],
        ["* one|", "* one\n* |", "bullet"],
        ["> one|two", "> one\n> |two", "quote"],
        ["1. one\n007. two|", "1. one\n007. two\n8. |", "ordered"],
        ["9. one| and |two\n4. end", "9. one\n10. |two\n4. end", "ordered"],
        ["999999999. end|", "999999999. end\n|", "plain"],
        ["- one\n- |", "- one\n|", "plain"],
        ["* |", "|", "plain"],
        ["> |\nnext", "|\nnext", "plain"],
        ["3. |", "|", "plain"],
        ["```|", "```\n|\n```", "code"],
        ["say\n```js|\nafter", "say\n```js\n|\n```\nafter", "code"],
        ["```\n- x|\n```", "```\n- x\n|\n```", "code"],
        ["```\nx\n|\n```", "```\nx\n```\n|", "plain"],
        ["```\n|\n```\nafter", "```\n```\n|\nafter", "plain"]
    ])("%s continues or ends its own line", (before, after, kind) => {
        const result = continued(edit(before))!;
        expect(result).toEqual(edit(after));
        expect(parseFormat(result.text).lines.find(line => line.from <= result.from && result.from <= line.to)?.kind).toBe(kind);
    });

    test("ordinary lines leave the newline to the box", () => {
        expect(continued(edit("a - word|"))).toBeNull();
        expect(continued(edit("say ```|"))).toBeNull();
    });
});


describe("a closing fence written in a block", () => {
    test.each([
        ["typed on the line after the code", "```\nx\n``|\n```", "`", "```\nx\n```\n|"],
        ["typed over words that follow the block", "```\nx\n``|\n```\nafter", "`", "```\nx\n```\n|\nafter"],
        ["typed above more of the code, which leaves the block", "```\nx\n``|\ny\n```", "`", "```\nx\n```\n|y"],
        ["pasted under the code", "```\n|\n```", "x\n```", "```\nx\n```\n|"],
        ["pasted with words after it", "```\n|\n```", "x\n```\nsee you", "```\nx\n```\nsee you|"],
        ["pasted with its opening fence, as a whole block", "```\n|\n```", "```js\nx\n```", "```\nx|\n```"]
    ])("%s ends it, with no fence left over", (_way, before, insert, after) => {
        const start = edit(before);
        expect(editAtCaret(start, { insert }, parseFormat(start.text), null).edit).toEqual(edit(after));
    });

    test("three backticks beside other letters of the code are code", () => {
        const start = edit("```\nx ``|\n```");
        expect(editAtCaret(start, { insert: "`" }, parseFormat(start.text), null).edit).toEqual(edit("```\nx ```|\n```"));
    });
});

describe("deleting and cutting", () => {
    test.each(["backward", "forward", "wordBackward", "wordForward", "lineBackward"] as const)("%s takes the other marker on either side of a cut", kind => {
        expect(deleted(edit("a |**Sun|day**!"), kind)).toEqual(edit("a |day!"));
        expect(deleted(edit("a ~~Sun|day~~!|"), kind)).toEqual(edit("a Sun|"));
        expect(deleted(edit("a _Su|nd|ay_!"), kind)).toEqual(edit("a _Su|ay_!"));
        expect(deleted(edit("a *|Sunday|*!"), kind)).toEqual(edit("a |!"));
    });

    test.each([
        ["*Sunday*|", "backward", "*Sunda|*"],
        ["|*Sunday*", "forward", "*|unday*"],
        ["a **|Sunday**", "backward", "a|**Sunday**"],
        ["a **Sunday|**", "forward", "a **Sunday|**"],
        ["go *|Sunday*", "wordBackward", "|Sunday"],
        ["*Sunday|* now", "wordForward", "Sunday|"],
        ["one\ntwo *Sun|day*", "lineBackward", "one\n|day"],
        ["- |Sunday", "backward", "|Sunday"],
        ["1. one\n007. |two", "backward", "1. one\n|two"],
        ["> |word", "backward", "|word"],
        ["a\n|b", "backward", "a|b"],
        ["a|\nb", "forward", "a|b"],
        ["unclosed *a|", "backward", "unclosed *|"],
        ["a `*a|*`", "backward", "a `*|*`"],
        ["*a* *x|*", "backward", "*a* |"],
        ["*|x*", "forward", "|"],
        ["_one two|_", "wordBackward", "_one_ |"],
        ["*|one two*", "wordForward", "| *two*"],
        ["go!  |", "wordBackward", "go|"],
        ["*Sun|day*", "wordBackward", "*|day*"],
        ["*Sun|day*", "wordForward", "*Sun|*"],
        ["one Sun|day two", "wordBackward", "one |day two"],
        ["one Sun|day two", "wordForward", "one Sun| two"],
        ["a🌙|b", "backward", "a|b"],
        ["a|👩‍💻b", "forward", "a|b"],
        ["e\u0301|", "backward", "|"],
        ["*<@all>|*", "backward", "|"],
        ["hi |<@all>!", "forward", "hi |!"],
        ["a <@a|ll>!", "backward", "a |!"],
        ["go [|here|](https://x.org)!", "forward", "go |!"],
        ["|go [he|re](https://x.org)", "backward", "|re"],
        ["go [he|re](https://x.org)!|", "forward", "go he|"],
        ["[he|r|e](https://x.org)", "forward", "[he|e](https://x.org)"],
        ["*one _two|_ three*", "backward", "*one _tw|_ three*"],
        ["*_|x|_*", "backward", "|"],
        ["*a _b|c_ d* and ~e|f~", "forward", "a b|f"],
        ["|*a* and _b|c_", "forward", "|c"],
        ["go |```a|b```!", "backward", "go |b!"],
        ["|say\n```ts\na|b\n```\nnext", "forward", "|b\nnext"],
        ["|word", "backward", "|word"],
        ["word|", "forward", "word|"]
    ] as const)("%s with %s", (before, kind, after) => {
        expect(deleted(edit(before), kind)).toEqual(edit(after));
    });

    // Words joined to a fence would make it plain letters, so its line breaks go only with the words beside them.
    test.each([
        ["```\nx\n```\n|next", "backward", "```\nx|\n```\nnext"],
        ["```\nx\n```\n|next", "wordBackward", "```\nx|\n```\nnext"],
        ["```\nx\n```\n|next", "lineBackward", "```\nx|\n```\nnext"],
        ["```\nx|\n```\nnext", "forward", "```\nx\n```\n|next"],
        ["```\nx\n```|\nnext", "lineForward", "```\nx\n```\n|next"],
        ["say\n```\n|x\n```", "backward", "say|\n```\nx\n```"],
        ["say|\n```\nx\n```", "forward", "say\n```\n|x\n```"],
        ["```\na\n```\n```\n|b\n```", "backward", "```\na|\n```\n```\nb\n```"],
        ["```\na|\n```\n```\nb\n```", "forward", "```\na\n```\n```\n|b\n```"],
        ["```\nx\n```|\nne|xt", "backward", "```\nx\n```\n|xt"],
        ["sa|y\n|```\nx\n```", "backward", "sa|\n```\nx\n```"],
        ["```\nx\n```\n|", "backward", "```\nx\n```|"],
        ["```\nx\n```|\nnext|", "backward", "```\nx\n```|"],
        ["```\nx\n```\n|\nnext", "backward", "```\nx\n```|\nnext"],
        ["\n```\n|x\n```", "backward", "|```\nx\n```"],
        ["say *hi*\n```\n|x\n```", "backward", "say *hi*|\n```\nx\n```"]
    ] as const)("the block beside the caret stays whole: %j with %s", (before, erase, after) => {
        const start = edit(before);
        expect(editAtCaret(start, { erase }, parseFormat(start.text), null).edit).toEqual(edit(after));
    });

    test("words typed or cut over the break beside a block leave the block whole", () => {
        const start = edit("```\nx\n```|\nne|xt");
        const doc = parseFormat(start.text);
        expect(editAtCaret(start, { insert: "te" }, doc, null).edit).toEqual(edit("```\nx\n```\nte|xt"));
        expect(deleted(start, "forward")).toEqual(edit("```\nx\n```\n|xt"));
    });

    // Each press starts from what the last one left, the run held open included.
    test.each([
        ["- |one\n- *two*", "forward"],
        ["1. |one", "forward"],
        ["|one *two _three_*", "forward"],
        ["|~*_x_*~", "forward"],
        ["one *two _three|_*", "backward"],
        ["*_x_*\n*_y|_*", "backward"]
    ] as const)("holding the key from %s, %s, leaves nothing, not even a mark", (before, erase) => {
        let held: { edit: TextEdit, run: OpenRun | null } = { edit: edit(before), run: null };
        for (let press = 0; press < 30; press++) {
            held = editAtCaret(held.edit, { erase }, parseHeld(held.edit.text, held.run), held.run);
        }
        expect(held.edit).toEqual(edit("|"));
    });
});



describe("edits on the display builder's corpus", () => {
    const { bodies } = JSON.parse(readFileSync(join(__dirname, "../formatCorpus.json"), "utf8")) as { bodies: { body: string }[] };

    test("continuing at the end of an item keeps its line kind and increments its own number", () => {
        let checked = 0;
        for (const { body } of bodies) {
            const { lines } = parseFormat(body);
            lines.forEach((line, index) => {
                if (line.markerTo === undefined || line.markerTo === line.to || line.number === 999999999) {
                    return;
                }
                const result = continued({ text: body, from: line.to, to: line.to })!;
                const next = parseFormat(result.text).lines[index + 1];
                expect(next.kind).toBe(line.kind);
                expect(next.number).toBe(line.number === undefined ? undefined : line.number + 1);
                expect(next.markerTo).toBe(result.from);
                expect(result.text.slice(result.to)).toBe(body.slice(line.to));
                checked++;
            });
        }
        expect(checked).toBeGreaterThan(100);
    });

    test("a trailing space on a simple mark still draws the same words, and cutting them leaves neither marker", () => {
        let checked = 0;
        for (const { body } of bodies) {
            const { ranges } = parseFormat(body);
            ranges.forEach((words, i) => {
                const open = ranges[i - 1];
                const close = ranges[i + 1];
                if (words.role !== "text" || words.marks.length !== 1 || open?.role !== "marker" || close?.role !== "marker"
                    || open.to !== words.from || close.from !== words.to || body.slice(open.from, open.to) !== body.slice(close.from, close.to)
                    || words.marks[0] === "code" || words.marks[0] === "block") {
                    return;
                }

                const text = body.slice(0, close.from) + " " + body.slice(close.from);
                const result = resolved({ text, from: text.length, to: text.length }, { from: open.from, to: close.to + 1 });
                expect(result.text).toBe(body.slice(0, close.to) + " " + body.slice(close.to));
                expect(parseFormat(result.text).ranges[i]).toEqual(words);
                const cut = deleted({ text: body, from: words.from, to: words.to }, "backward");
                expect(cut).toEqual({ text: body.slice(0, open.from) + body.slice(close.to), from: open.from, to: open.from });
                checked++;
            });
        }
        expect(checked).toBeGreaterThan(100);
    });
});


describe("continuing through inline formatting", () => {
    test.each([
        ["- *one|*", "- *one*\n- |"],
        ["9. **|one**", "9. \n10. |**one**"],
        ["> *one |two*", "> *one* \n> |*two*"],
        ["> *one| two*", "> *one*\n> | *two*"],
        ["- *_on|e_*", "- *_on_*\n- |*_e_*"],
        ["- [site|](https://x.org)", "- [site](https://x.org)\n- |"],
        ["- *one| two* and _th|ree_", "- one\n- |ree"],
        ["- *one |and |two*", "- *one* \n- |*two*"]
    ])("%s leaves no loose markers", (before, after) => {
        const result = continued(edit(before))!;
        expect(result).toEqual(edit(after));
        const doc = parseFormat(result.text);
        expect(doc.ranges.filter(range => range.role === "text").map(range => result.text.slice(range.from, range.to)).join("")).not.toMatch(/[*_]/);
    });
});


test("the box still loads and deletes whole characters without the browser's segmenter", () => {
    const descriptor = Object.getOwnPropertyDescriptor(Intl, "Segmenter")!;
    try {
        Object.defineProperty(Intl, "Segmenter", { value: undefined, configurable: true });
        jest.isolateModules(() => {
            const legacy = jest.requireActual("../../../../../src/Communication/Chat/ChatShell/ui/textEdits.partial");
            expect(legacy.deleted(edit("a🌙|b"), "backward")).toEqual(edit("a|b"));
            expect(legacy.deleted(edit("a|e\u0301b"), "forward")).toEqual(edit("a|b"));
            expect(legacy.deleted(edit("a *word|*"), "wordBackward")).toEqual(edit("a |"));
        });
    }
    finally {
        Object.defineProperty(Intl, "Segmenter", descriptor);
    }
});

test("line tools leave literal prefixes inside a parsed code block alone", () => {
    const text = "\x60\x60\x60\n- example\n\x60\x60\x60";
    expect(prefixed(text, 7, 7, "bullet").text).toBe(text);
});

test("the fence tool opens the whole parsed block from a middle line", () => {
    const text = "\x60\x60\x60js\na\nb\nc\n\x60\x60\x60";
    expect(fenced(text, 8, 8).text).toBe("a\nb\nc");
});

test.each(["*", "**", "_", "~"])("deleting the newline alone joins matching %s runs just like Backspace", mark => {
    const before = edit(`${mark}ab${mark}|\n|${mark}cd${mark}`);
    const doc = parseFormat(before.text);
    const joined = editAtCaret(before, { insert: "" }, doc, null);
    expect(joined.edit).toEqual(edit(`${mark}ab|cd${mark}`));
    expect(joined).toEqual(editAtCaret(before, { erase: "backward" }, doc, null));
});
