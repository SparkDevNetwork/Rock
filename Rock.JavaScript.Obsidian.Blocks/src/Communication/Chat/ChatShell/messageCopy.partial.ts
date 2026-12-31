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
// A message on the clipboard, written and read back here alone. Its words go as plain text, a link
// behind words followed by its address, and as markup for a mail or a document. The markup also
// carries the message as it was typed, which chat's own box takes back, so a copy pasted in chat
// keeps its links and formatting by the same grammar as typing them.
//
// A mention is only ever a name in a copy, so pasting one tells nobody.
import { drawnAddress, FormatLine, FormatRange, formatPieces, parseFormat } from "./formatGrammar.partial";
import { DisplayPiece, TimelineMessage } from "./types.partial";

/** A message's copy: its words, and its markup where the words alone would lose something. */
export type MessageCopy = {
    text: string;
    html?: string;
};

/** The attribute that carries a message as it was typed. */
const typedAttribute = "data-rock-chat-message";

/** A mention token in any letter case, as the box writes it. */
export const tokenPattern = /<@([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}|all)>/gi;

/** A mention piece's token inside its brackets, in lower case: the guid, or "all". */
export function mentionKey(piece: DisplayPiece): string {
    return piece.all === true ? "all" : String(piece.person_alias_guid ?? "").toLowerCase();
}

/** A locked box has no chip editor, so its display and clipboard share the draft's saved names. */
export function draftWords(text: string, mentions: readonly DisplayPiece[]): string {
    const names = new Map(mentions.map(piece => [mentionKey(piece), piece.text]));
    return text.replace(tokenPattern, (token, id: string) => names.get(id.toLowerCase()) ?? token);
}

/** Text as the box takes it from a paste: a plain space for a no-break one, and no unseen space. */
export function clean(text: string): string {
    return text.replace(/\u00a0/g, " ").replace(/\u200b/g, "");
}

/**
 * Any token left is one the message drew as text, such as an @all its sender was not allowed. It
 * loses its brackets, so it does not become a mention in the hands of someone who is. Every "<"
 * before it goes, or the one left would make the token again.
 */
function withoutTokens(text: string): string {
    return text.replace(new RegExp(`<+${tokenPattern.source.slice(1)}`, "gi"), "@$1");
}

/** The words of a message's pieces, with the address of each link that is behind other words. */
function plainWords(pieces: readonly DisplayPiece[]): string {
    return withoutTokens(pieces.map(piece => piece.type === "link" && typeof piece.url === "string" && piece.url !== piece.text
        ? `${piece.text} (${piece.url})`
        : piece.text).join(""));
}

/** The same words read from a message as typed, its mentions already names. */
function typedWords(typed: string): string {
    return plainWords(formatPieces(typed, parseFormat(typed), { mentions: new Map() }) ?? [{ type: "text", text: typed }]);
}

/**
 * What copying a message writes. A message whose typed text does not read as its pieces, such as
 * one laid out by a bot, is copied as its words alone.
 *
 * @param message The message.
 *
 * @returns The copy.
 */
export function messageCopy(message: Pick<TimelineMessage, "body" | "pieces">): MessageCopy {
    if (!message.pieces) {
        return { text: withoutTokens(message.body ?? "") };
    }
    const text = plainWords(message.pieces);
    const typed = withoutTokens(draftWords(message.body ?? "", message.pieces));
    return typedWords(typed) === text ? { text, html: markup(typed) } : { text };
}

/**
 * The typed text of a message copied in chat, or null for anything else. Another page can write the
 * attribute too, so it is taken only where it reads as the plain words beside it, and it is cleaned
 * and freed of mentions as the copy was. The box then treats it as typed.
 *
 * @param data What is pasted.
 *
 * @returns The typed text, or null.
 */
export function pastedCopy(data: DataTransfer | null): string | null {
    const html = data?.getData("text/html") ?? "";
    if (!html.includes(typedAttribute)) {
        return null;
    }
    // a parsed document that is never drawn, so nothing in it runs or loads
    const carried = new DOMParser().parseFromString(html, "text/html").querySelector(`[${typedAttribute}]`)?.getAttribute(typedAttribute);
    if (!carried) {
        return null;
    }
    const pasted = (text: string): string => clean(text).replace(/\r\n?/g, "\n");
    const typed = withoutTokens(pasted(carried));
    return typedWords(typed) === pasted(data?.getData("text/plain") ?? "") ? typed : null;
}

/** Writes a copy to the browser's clipboard: its words alone where the browser takes no markup. */
export async function writeCopy(copy: string | MessageCopy): Promise<void> {
    const { text, html } = typeof copy === "string" ? { text: copy, html: undefined } : copy;
    if (html && typeof ClipboardItem !== "undefined" && navigator.clipboard.write) {
        try {
            // Safari takes a write only inside the click, so nothing is awaited before this one
            await navigator.clipboard.write([new ClipboardItem({
                "text/plain": new Blob([text], { type: "text/plain" }),
                "text/html": new Blob([html], { type: "text/html" })
            })]);
            return;
        }
        catch {
            // refused with its markup; the words may still be taken
        }
    }
    await navigator.clipboard.writeText(text);
}

// #region Markup

/** The elements a run's marks wrap it in, innermost first. */
const markTags = [["code", "code"], ["block", "code"], ["strike", "s"], ["italic", "em"], ["bold", "strong"]] as const;

/** The element a run of lines of one kind is held in. */
const lineTags = { plain: "div", quote: "blockquote", bullet: "ul", ordered: "ol", code: "pre", fence: "pre" } as const;

function escaped(text: string): string {
    return text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
}

/** A message as typed, as the markup a mail or a document takes, by the parse the box draws. */
function markup(typed: string): string {
    const { lines, ranges } = parseFormat(typed);

    const wordsOf = (line: FormatLine): string => ranges
        .filter(range => range.from >= line.from && range.to <= line.to && range.role !== "marker" && range.role !== "address")
        .map((range: FormatRange) => {
            const words = typed.slice(range.from, range.to);
            const address = range.role === "link" && range.url ? drawnAddress(words, range.url) : null;
            return markTags.filter(([mark]) => range.marks.includes(mark))
                .reduce((inner, [, tag]) => `<${tag}>${inner}</${tag}>`, address ? `<a href="${escaped(address.href)}">${escaped(words)}</a>` : escaped(words));
        }).join("");

    let html = "";
    for (let index = 0; index < lines.length;) {
        const tag = lineTags[lines[index].kind];
        const run: FormatLine[] = [];
        // a block of code ends at its closing fence, so two in a row stay two
        let fences = 0;
        while (index < lines.length && lineTags[lines[index].kind] === tag && fences < 2) {
            fences += lines[index].kind === "fence" ? 1 : 0;
            run.push(lines[index++]);
        }

        if (tag === "pre") {
            html += `<pre><code>${run.filter(line => line.kind === "code").map(wordsOf).join("\n")}</code></pre>`;
        }
        else if (tag === "ul" || tag === "ol") {
            const items = run.map(line => `<li${line.number === undefined ? "" : ` value="${line.number}"`}>${wordsOf(line)}</li>`);
            html += `<${tag}${run[0].number === undefined ? "" : ` start="${run[0].number}"`}>${items.join("")}</${tag}>`;
        }
        else {
            html += `<${tag}>${run.map(wordsOf).join("<br>")}</${tag}>`;
        }
    }
    return `<div ${typedAttribute}="${escaped(typed)}">${html}</div>`;
}

// #endregion
