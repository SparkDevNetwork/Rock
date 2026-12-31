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
// A paste, from chat or from any page, mentions nobody: whoever pastes may be allowed to mention
// everyone where the writer was not.
import { drawnAddress, FormatLine, FormatRange, formatPieces, parseFormat } from "./formatGrammar.partial";
import { DisplayPiece, TimelineMessage } from "./types.partial";
import { addressLabels } from "./ui/textEdits.partial";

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
 * Words with no mention token in them, each left as the "@" and what it named. Every "<" before one
 * goes, or the one left would make the token again.
 */
function withoutTokens(text: string): string {
    return text.replace(new RegExp(`<+${tokenPattern.source.slice(1)}`, "gi"), "@$1");
}

/** The words a copy holds and a paste brings. Tokens go last, as cleaning can put one together. */
function copied(text: string): string {
    return withoutTokens(clean(text).replace(/\r\n?/g, "\n"));
}

/** The words of a message's pieces, with the address of each link that is behind other words. */
function plainWords(pieces: readonly DisplayPiece[]): string {
    return copied(pieces.map(piece => piece.type === "link" && typeof piece.url === "string" && piece.url !== piece.text
        ? `${piece.text} (${piece.url})`
        : piece.text).join(""));
}

/** A message as typed that its shown words can stand for: what follows a fence's marks is never shown, so it goes. */
function carried(typed: string): string {
    const text = copied(typed);
    return parseFormat(text).lines.map(line => line.kind === "fence" ? "```" : text.slice(line.from, line.to)).join("\n");
}

/**
 * All that a message as typed says, as plain words: every line and every address, however long it
 * is. A copy is written with these, and its typed text is taken back only where they are the same.
 */
function shownWords(typed: string): string {
    const { lines, ranges } = parseFormat(typed);
    const words = lines.map(line => typed.slice(line.from, line.markerTo ?? line.from));
    let at = 0;
    for (const { from, to, role, url } of ranges) {
        while (from > lines[at].to) {
            at++;
        }
        if (role === "address") {
            // its own words are the label, which a link names just before its address
            words[at] += typed.slice(0, from).endsWith(`[${url}](`) ? "" : ` (${url})`;
        }
        else if (role !== "marker") {
            words[at] += typed.slice(from, to);
        }
    }
    return withoutTokens(words.filter((_line, index) => lines[index].kind !== "fence").join("\n"));
}

/** What a copy is made from: a message as typed and as shown, whether or not the platform holds it. */
export type CopiedMessage = Pick<TimelineMessage, "body" | "pieces">;

/**
 * What copying a message writes. A message whose typed text does not read as its pieces, such as
 * one laid out by a bot, is copied as its words alone.
 *
 * @param message The message.
 *
 * @returns The copy.
 */
export function messageCopy(message: CopiedMessage): MessageCopy {
    if (!message.pieces) {
        return { text: copied(message.body ?? "") };
    }
    const text = plainWords(message.pieces);
    const typed = carried(draftWords(message.body ?? "", message.pieces));
    const pieces = formatPieces(typed, parseFormat(typed), { mentions: new Map() }) ?? [{ type: "text", text: typed }];
    return plainWords(pieces) === text ? { text: shownWords(typed), html: markup(typed) } : { text };
}

/**
 * What a paste puts in the box, whatever page it is from: its plain words, or for a message copied
 * in chat the message as it was typed. Another page can write chat's attribute too, so the typed
 * text is taken only where the box would show in it exactly the plain words beside it.
 *
 * @param data What is pasted.
 *
 * @returns The words to put in, which mention nobody.
 */
export function pastedText(data: DataTransfer | null): string {
    const text = copied(data?.getData("text/plain") ?? "");
    const html = data?.getData("text/html") ?? "";
    if (!html.includes(typedAttribute)) {
        return text;
    }
    // a parsed document that is never drawn, so nothing in it runs or loads
    const attribute = new DOMParser().parseFromString(html, "text/html").querySelector(`[${typedAttribute}]`)?.getAttribute(typedAttribute);
    const typed = carried(attribute ?? "");
    // the box makes a label that is itself an address open that address, so it is read as it will be there
    const { edit } = addressLabels({ text: "", from: 0, to: 0 }, { text: typed, from: typed.length, to: typed.length }, null);
    return shownWords(edit.text) === text ? edit.text : text;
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
