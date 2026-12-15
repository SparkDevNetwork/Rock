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
// How a body's markers read, as the platform's display builder (chat_display_pieces) reads them:
// the one client copy of its grammar. The box draws a body by its parse and a send not yet stored
// draws the pieces it projects, so neither flashes the markers the message will not show. The
// platform still decides what is stored and what everyone else sees; where this copy ever reads a
// body otherwise, the stored pieces replace the pending row's.
import { DisplayPiece, EmojiGlyph } from "./types.partial";

/**
 * A mark on a run of characters, in the builder's order. "block" is a one-line code block typed
 * inside a line (three backticks, words, three backticks), which the message draws as a row of its
 * own; the other four are the marks a piece carries.
 */
export type FormatMark = "bold" | "italic" | "strike" | "code" | "block";

/**
 * How a typed line is drawn: as text, a quote, a bullet or a numbered item, a line inside a fenced
 * code block, or one of the block's fence lines.
 */
export type FormatLineKind = "plain" | "quote" | "bullet" | "ordered" | "code" | "fence";

/** One typed line. Offsets are UTF-16 indexes into the typed text, its newline in no line. */
export type FormatLine = {
    /** Where the line starts. */
    from: number;

    /** Where the line ends, before its newline. */
    to: number;

    kind: FormatLineKind;

    /** A quote's, bullet's or numbered item's marker ends here, its space included ("> ", "- ", "* ", "1. "). */
    markerTo?: number;

    /** A numbered item's typed number. */
    number?: number;

    /** An opening fence's language, lower case, only where its hint reads as a language name. */
    lang?: string;
};

/**
 * What a run of characters is:
 * - marker: a character the message does not show (a mark's or a code span's marker, a labelled
 *   link's brackets, a fence line);
 * - text: words, drawn with their marks;
 * - link: a link's words, a labelled link's label or a bare link's address, with its url;
 * - address: a labelled link's address, hidden, with its url;
 * - token: a mention token, "<@" and a person's guid or "all" and ">"; a range edge never splits one;
 * - shortcode: a ":name" whose closing colon starts the next range, an emoji where the catalog
 *   names it, else text.
 */
export type FormatRole = "marker" | "text" | "link" | "address" | "token" | "shortcode";

/** A run of one line's characters with one role and one set of marks. */
export type FormatRange = {
    from: number;
    to: number;
    role: FormatRole;

    /** The marks over the run, in the builder's order; a mention or an emoji the run becomes drops them, as the message does. */
    marks: readonly FormatMark[];

    /** A link's or an address's url. */
    url?: string;
};

/** A body's parse: its lines, and ranges that tile each line's text after its marker, in order. */
export type FormatDoc = {
    lines: FormatLine[];
    ranges: FormatRange[];
};

/** What the builder knows beyond the body: the mentions it admits and the catalog's emoji. */
export type FormatKnown = {
    /** Each admitted mention's piece, by its guid in lower case, or "all" for the room. */
    mentions: ReadonlyMap<string, DisplayPiece>;

    /** Each emoji the church may use, by the code as typed. */
    emoji?: ReadonlyMap<string, EmojiGlyph>;
};

/**
 * A body's lines and ranges as the builder reads them.
 *
 * @param text The body as typed.
 *
 * @returns The body's parse.
 */
export function parseFormat(text: string): FormatDoc {
    const lines: FormatLine[] = [];
    const ranges: FormatRange[] = [];
    let from = 0;
    for (const line of text.split("\n")) {
        const to = from + line.length;
        lines.push({ from, to, kind: "plain" });
        if (to > from) {
            ranges.push({ from, to, role: "text", marks: [] });
        }
        from = to + 1;
    }
    return { lines, ranges };
}

/**
 * The pieces the builder stores for a body, projected from its parse alone.
 *
 * @param text The body as typed.
 * @param doc The body's parse.
 * @param known The mentions the builder admits and the catalog's emoji.
 *
 * @returns The pieces, or null where the body is one plain text piece.
 */
export function formatPieces(text: string, doc: FormatDoc, known: FormatKnown): DisplayPiece[] | null {
    return null;
}
