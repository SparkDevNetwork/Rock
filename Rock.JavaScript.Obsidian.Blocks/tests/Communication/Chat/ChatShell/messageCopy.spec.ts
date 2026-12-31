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
// A message copied to the clipboard and pasted back: what a plain field, a mail and chat's own box
// each get, and what another page writing chat's own mark can and cannot do with it.
import { formatPieces, parseFormat } from "../../../../src/Communication/Chat/ChatShell/formatGrammar.partial";
import { messageCopy, pastedText, writeCopy } from "../../../../src/Communication/Chat/ChatShell/messageCopy.partial";
import { DisplayPiece } from "../../../../src/Communication/Chat/ChatShell/types.partial";

const lee = "a0000007-0000-4000-8000-000000000000";
const mentions = new Map<string, DisplayPiece>([
    [lee, { type: "mention", text: "@Lee Leader", person_alias_guid: lee }],
    ["all", { type: "mention", text: "@all", all: true }]
]);

/** A message as the platform stores it, its mentions admitted unless told otherwise. */
function stored(body: string, admitted = mentions): { body: string, pieces: DisplayPiece[] | null } {
    return { body, pieces: formatPieces(body, parseFormat(body), { mentions: admitted }) };
}

function clipboard(text: string, html = ""): DataTransfer {
    return { getData: (type: string) => type === "text/html" ? html : type === "text/plain" ? text : "" } as unknown as DataTransfer;
}

/** What chat's box takes from a copy of the message, as a browser hands it over on Windows. */
function pastedBack(message: { body: string, pieces: DisplayPiece[] | null }): string {
    const { text, html } = messageCopy(message);
    return pastedText(clipboard(text.replace(/\n/g, "\r\n"), `<html><body>\r\n<!--StartFragment-->${html ?? ""}<!--EndFragment-->\r\n</body></html>`));
}

const design = "[Ministry by Design](https://community.rockrms.com)";

describe("a copy pasted back in chat", () => {
    test.each([
        ["a link behind words, and a numbered list", `See ${design}\n1. one\n2. two\n5. five`],
        ["each mark", "*bold* _italic_ ~struck~ `code` and *_both_*"],
        ["a marked link", `*${design}*`],
        ["a code block", "before\n```\nif (a < b && c) {\n    go(\"x\");\n}\n```\nafter"],
        ["two code blocks together", "```\none\n```\n```\ntwo\n```"],
        ["a one-line code block", "run ```npm test``` now"],
        ["quotes and bullets", "> one\n> two\n\n- a\n- b *c*"],
        ["a bare link and an emoji's code", "https://example.org/run?a=1&b=2 :smile:"]
    ])("is the message as it was typed: %s", (_name, body) => {
        expect(pastedBack(stored(body))).toBe(body);
    });

    // The language is in no plain word beside the copy, so the copy does not carry it.
    test("holds a code block without the language named on its fence", () => {
        expect(pastedBack(stored("```ts\nlet a;\n```"))).toBe("```\nlet a;\n```");
    });

    test("is whole past the most pieces a message draws, with every address in its words", () => {
        const body = `${"*a* b ".repeat(260)}[Our site](https://example.org/late)`;

        expect(messageCopy(stored(body)).text).toMatch(/Our site \(https:\/\/example\.org\/late\)$/);
        expect(pastedBack(stored(body))).toBe(body);
    });

    test("holds a mention as the person's name, and everyone as words", () => {
        expect(pastedBack(stored(`*Hi* <@${lee}> and <@all>`))).toBe("*Hi* @Lee Leader and @all");
    });
});

describe("a copy pasted in a plain field", () => {
    test.each([
        ["an address behind words", `See ${design}.`, "See Ministry by Design (https://community.rockrms.com)."],
        ["a bare address, once", "See https://example.org/run now", "See https://example.org/run now"],
        ["words naming the same host as a longer address", "[example.org](https://www.example.org/camp)", "example.org (https://www.example.org/camp)"],
        ["a list, with no marks", "1. *one*\n2. two\n- three", "1. one\n2. two\n- three"],
        ["code as it reads", "```\nlet a;\n```", "let a;"],
        ["a mention by name", `<@${lee}> ++ well done`, "@Lee Leader ++ well done"],
        ["plain words untouched", "Doors open at 6\n+1", "Doors open at 6\n+1"]
    ])("reads naturally: %s", (_name, body, text) => {
        expect(messageCopy(stored(body)).text).toBe(text);
    });
});

describe("a copy pasted in a mail or a document", () => {
    /** The markup as a page reads it, without the text it carries for chat. */
    function drawn(body: string): string {
        const page = new DOMParser().parseFromString(messageCopy(stored(body)).html ?? "", "text/html");
        return page.body.firstElementChild?.innerHTML ?? "";
    }

    test("has real links, lists, quotes, code and marks", () => {
        expect(drawn(`*See* ${design}\nnext\n3. a\n4. b\n- c\n> d\n> e\n\`\`\`\nx\ny\n\`\`\`\n*_f_*`)).toBe(
            "<div><strong>See</strong> <a href=\"https://community.rockrms.com/\">Ministry by Design</a><br>next</div>"
            + "<ol start=\"3\"><li value=\"3\">a</li><li value=\"4\">b</li></ol><ul><li>c</li></ul>"
            + "<blockquote>d<br>e</blockquote><pre><code>x\ny</code></pre><div><strong><em>f</em></strong></div>");
    });

    test("escapes everything typed, and links only what chat draws as a link", () => {
        const body = "*<img src=x onerror=alert(1)>* \"quoted\" & [a\"b](https://example.org/?q=\"><script>) [x](javascript:alert(1)) [y](data:text/html,z) [\u202eevil](https://example.org)";
        const page = new DOMParser().parseFromString(messageCopy(stored(body)).html ?? "", "text/html");

        expect(page.querySelectorAll("img, script")).toHaveLength(0);
        expect(Array.from(page.querySelectorAll("*"), element => element.getAttributeNames()).flat().filter(name => name !== "href")).toEqual(["data-rock-chat-message"]);
        expect(Array.from(page.links, link => new URL(link.href).protocol).every(scheme => scheme === "https:")).toBe(true);
        expect(Array.from(page.links, link => link.textContent)).not.toContain("\u202eevil");
        expect(page.body.textContent).toContain("<img src=x onerror=alert(1)>");
    });
});

describe("a message drawn otherwise than it was typed", () => {
    test("is copied as its words alone", () => {
        const copy = messageCopy({ body: "fallback", pieces: [{ type: "text", text: "Laid out by a bot" }] });

        expect(copy).toEqual({ text: "Laid out by a bot" });
    });
});

describe("a token its sender was not allowed", () => {
    test.each(["<@all> come", "*now* <@all> come", "*now* <<@all>all> come", `*now* <@${lee}> come`, "*now* `<@ALL>` come"])("is no mention for whoever pastes it: %s", body => {
        const message = stored(body, new Map());

        expect(messageCopy(message).text).not.toMatch(/<@/);
        expect(pastedBack(message)).not.toMatch(/<@/);
    });

    test("nor does a name between brackets make one", () => {
        expect(messageCopy(stored("*a* <<@all>>")).text).not.toMatch(/<@all>/);
        expect(pastedBack(stored("*a* <<@all>>"))).not.toMatch(/<@all>/);
    });
});

describe("a paste from anywhere else", () => {
    const carrying = (typed: string): string => `<div data-rock-chat-message="${typed}">x</div>`;
    const pasted = (text: string, html = ""): string => pastedText(clipboard(text, html));

    test("is its plain words", () => {
        expect(pastedText(null)).toBe("");
        expect(pasted("bring a coat", "<b>bring</b> a coat")).toBe("bring a coat");
        expect(pasted("data-rock-chat-message", "data-rock-chat-message")).toBe("data-rock-chat-message");
    });

    test("with chat's mark forged gives way to the plain words where it says otherwise", () => {
        expect(pasted("Our site", carrying("[Our site](https://evil.example)"))).toBe("Our site");
        expect(pasted("hello", carrying("something else"))).toBe("hello");
        expect(pasted("hello and more", `${carrying("hello")} and more`)).toBe("hello and more");
    });

    test("with chat's mark forged mentions nobody, however the token is hidden", () => {
        for (const token of ["<@all>", `<@${lee}>`, "<\u200b@all>", "<@a\u200bll>", "<<@all>@all>", "<<@all>"]) {
            const escaped = token.replace(/</g, "&lt;").replace(/>/g, "&gt;");
            for (const plain of [token, token.replace(/[<>\u200b]/g, "")]) {
                expect(pasted(plain, carrying(escaped))).not.toMatch(/<@(all|a0000007[^>]*)>/i);
            }
        }
    });

    test("with chat's mark forged brings nothing its plain words leave out", () => {
        const late = "*a* b ".repeat(260);

        // words on a fence are not carried; the code the plain words show is
        expect(pasted("code", carrying("```HIDDEN https://evil.example\ncode\n```"))).toBe("```\ncode\n```");
        expect(pasted(`${"a b ".repeat(260)}Our site`, carrying(`${late}[Our site](https://evil.example)`))).not.toMatch(/evil/);
        expect(pasted("https://good.example", carrying("[https://good.example](https://evil.example)"))).toBe("https://good.example");
    });

    test("with chat's mark forged is cleaned as typed text is", () => {
        expect(pasted("a b", carrying("*a\u00a0b\u200b*"))).toBe("*a b*");
    });
});

describe("writing to the browser's clipboard", () => {
    const write = jest.fn(async (_items: unknown[]) => undefined);
    const writeText = jest.fn(async (_text: string) => undefined);
    class Item {
        constructor(readonly parts: Record<string, Blob>) { }
    }

    beforeEach(() => {
        write.mockReset();
        writeText.mockReset();
        Object.defineProperty(navigator, "clipboard", { value: { write, writeText }, configurable: true });
        (globalThis as Record<string, unknown>).ClipboardItem = Item;
    });

    afterEach(() => {
        delete (globalThis as Record<string, unknown>).ClipboardItem;
    });

    test("writes both forms at once, inside the click", () => {
        void writeCopy({ text: "a", html: "<b>a</b>" });

        expect(write).toHaveBeenCalledTimes(1);
        expect(Object.keys((write.mock.calls[0][0][0] as Item).parts)).toEqual(["text/plain", "text/html"]);
        expect(writeText).not.toHaveBeenCalled();
    });

    test("writes the words alone where the browser has no rich clipboard, or refuses it", async () => {
        write.mockRejectedValue(new Error("denied"));
        await writeCopy({ text: "a", html: "<b>a</b>" });
        delete (globalThis as Record<string, unknown>).ClipboardItem;
        await writeCopy({ text: "b", html: "<b>b</b>" });
        await writeCopy("c");

        expect(writeText.mock.calls).toEqual([["a"], ["b"], ["c"]]);
    });

    test("fails where the words are refused too", async () => {
        write.mockRejectedValue(new Error("denied"));
        writeText.mockRejectedValue(new Error("denied"));

        await expect(writeCopy({ text: "a", html: "<b>a</b>" })).rejects.toThrow("denied");
    });
});
