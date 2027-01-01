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
//
// The copy follows the builder step for step, so a difference is found by reading the two side by
// side, and a corpus the builder answers holds it to the same answers. Two things the builder gets
// from Postgres are spelled out here: its regular expression picks the longest alternative at each
// place where JavaScript's picks the first, so the body is cut by hand; and its character classes
// are the database's, whose locale (ICU's) counts a no-break space as a space, which JavaScript's
// \s does too, and the controls 0x1C to 0x1F and 0x85, which it does not.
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

// #region Characters

// The marks as bits, as the builder keeps them: bold, italic, strike, code, and the one-line block.
const isBold = 1;
const isCode = 8;
const isBlock = 16;
const markOrder: readonly FormatMark[] = ["bold", "italic", "strike", "code", "block"];

/** Every set of marks, built once, so ranges share their lists rather than each holding a copy. */
const markSets: ReadonlyArray<readonly FormatMark[]> = Array.from({ length: 32 }, (_, bits) => Object.freeze(markOrder.filter((_mark, index) => (bits & (1 << index)) !== 0)));

/** The piece marks of a set of bits: the block is a piece of its own, never a mark. */
function pieceMarks(bits: number): readonly FormatMark[] {
    return markSets[bits & 15];
}

/**
 * Whether a character is [[:space:]] as the database reads it. Its locale is ICU's, whose spaces
 * are the Unicode separators, the no-break ones among them, the ASCII controls from tab to
 * carriage return and from 0x1C to 0x1F, and the next-line control: not JavaScript's \s, which
 * holds the byte order mark and none of 0x1C to 0x1F or 0x85.
 */
function isSpace(code: number): boolean {
    return (code >= 0x09 && code <= 0x0d) || (code >= 0x1c && code <= 0x20) || code === 0x85 || code === 0xa0 || code === 0x1680
        || (code >= 0x2000 && code <= 0x200a) || code === 0x2028 || code === 0x2029 || code === 0x202f || code === 0x205f || code === 0x3000;
}

/**
 * The characters [[:punct:]] holds as the database reads it, as pairs of first and last: ICU's
 * punctuation, Unicode's P categories at the database's Unicode version (15.1), so a symbol such
 * as $, +, <, ~ or an emoji is not punctuation. Written out rather than read from \p{P}, whose
 * members follow the browser's own Unicode version. The corpus holds the database's table and a
 * body on each side of each of its edges, which hold this one to it.
 */
const punctRanges: readonly number[] = [
    0x21, 0x23, 0x25, 0x2a, 0x2c, 0x2f, 0x3a, 0x3b, 0x3f, 0x40, 0x5b, 0x5d, 0x5f, 0x5f, 0x7b, 0x7b,
    0x7d, 0x7d, 0xa1, 0xa1, 0xa7, 0xa7, 0xab, 0xab, 0xb6, 0xb7, 0xbb, 0xbb, 0xbf, 0xbf, 0x37e, 0x37e,
    0x387, 0x387, 0x55a, 0x55f, 0x589, 0x58a, 0x5be, 0x5be, 0x5c0, 0x5c0, 0x5c3, 0x5c3, 0x5c6, 0x5c6, 0x5f3, 0x5f4,
    0x609, 0x60a, 0x60c, 0x60d, 0x61b, 0x61b, 0x61d, 0x61f, 0x66a, 0x66d, 0x6d4, 0x6d4, 0x700, 0x70d, 0x7f7, 0x7f9,
    0x830, 0x83e, 0x85e, 0x85e, 0x964, 0x965, 0x970, 0x970, 0x9fd, 0x9fd, 0xa76, 0xa76, 0xaf0, 0xaf0, 0xc77, 0xc77,
    0xc84, 0xc84, 0xdf4, 0xdf4, 0xe4f, 0xe4f, 0xe5a, 0xe5b, 0xf04, 0xf12, 0xf14, 0xf14, 0xf3a, 0xf3d, 0xf85, 0xf85,
    0xfd0, 0xfd4, 0xfd9, 0xfda, 0x104a, 0x104f, 0x10fb, 0x10fb, 0x1360, 0x1368, 0x1400, 0x1400, 0x166e, 0x166e, 0x169b, 0x169c,
    0x16eb, 0x16ed, 0x1735, 0x1736, 0x17d4, 0x17d6, 0x17d8, 0x17da, 0x1800, 0x180a, 0x1944, 0x1945, 0x1a1e, 0x1a1f, 0x1aa0, 0x1aa6,
    0x1aa8, 0x1aad, 0x1b5a, 0x1b60, 0x1b7d, 0x1b7e, 0x1bfc, 0x1bff, 0x1c3b, 0x1c3f, 0x1c7e, 0x1c7f, 0x1cc0, 0x1cc7, 0x1cd3, 0x1cd3,
    0x2010, 0x2027, 0x2030, 0x2043, 0x2045, 0x2051, 0x2053, 0x205e, 0x207d, 0x207e, 0x208d, 0x208e, 0x2308, 0x230b, 0x2329, 0x232a,
    0x2768, 0x2775, 0x27c5, 0x27c6, 0x27e6, 0x27ef, 0x2983, 0x2998, 0x29d8, 0x29db, 0x29fc, 0x29fd, 0x2cf9, 0x2cfc, 0x2cfe, 0x2cff,
    0x2d70, 0x2d70, 0x2e00, 0x2e2e, 0x2e30, 0x2e4f, 0x2e52, 0x2e5d, 0x3001, 0x3003, 0x3008, 0x3011, 0x3014, 0x301f, 0x3030, 0x3030,
    0x303d, 0x303d, 0x30a0, 0x30a0, 0x30fb, 0x30fb, 0xa4fe, 0xa4ff, 0xa60d, 0xa60f, 0xa673, 0xa673, 0xa67e, 0xa67e, 0xa6f2, 0xa6f7,
    0xa874, 0xa877, 0xa8ce, 0xa8cf, 0xa8f8, 0xa8fa, 0xa8fc, 0xa8fc, 0xa92e, 0xa92f, 0xa95f, 0xa95f, 0xa9c1, 0xa9cd, 0xa9de, 0xa9df,
    0xaa5c, 0xaa5f, 0xaade, 0xaadf, 0xaaf0, 0xaaf1, 0xabeb, 0xabeb, 0xfd3e, 0xfd3f, 0xfe10, 0xfe19, 0xfe30, 0xfe52, 0xfe54, 0xfe61,
    0xfe63, 0xfe63, 0xfe68, 0xfe68, 0xfe6a, 0xfe6b, 0xff01, 0xff03, 0xff05, 0xff0a, 0xff0c, 0xff0f, 0xff1a, 0xff1b, 0xff1f, 0xff20,
    0xff3b, 0xff3d, 0xff3f, 0xff3f, 0xff5b, 0xff5b, 0xff5d, 0xff5d, 0xff5f, 0xff65, 0x10100, 0x10102, 0x1039f, 0x1039f, 0x103d0, 0x103d0,
    0x1056f, 0x1056f, 0x10857, 0x10857, 0x1091f, 0x1091f, 0x1093f, 0x1093f, 0x10a50, 0x10a58, 0x10a7f, 0x10a7f, 0x10af0, 0x10af6, 0x10b39, 0x10b3f,
    0x10b99, 0x10b9c, 0x10ead, 0x10ead, 0x10f55, 0x10f59, 0x10f86, 0x10f89, 0x11047, 0x1104d, 0x110bb, 0x110bc, 0x110be, 0x110c1, 0x11140, 0x11143,
    0x11174, 0x11175, 0x111c5, 0x111c8, 0x111cd, 0x111cd, 0x111db, 0x111db, 0x111dd, 0x111df, 0x11238, 0x1123d, 0x112a9, 0x112a9, 0x1144b, 0x1144f,
    0x1145a, 0x1145b, 0x1145d, 0x1145d, 0x114c6, 0x114c6, 0x115c1, 0x115d7, 0x11641, 0x11643, 0x11660, 0x1166c, 0x116b9, 0x116b9, 0x1173c, 0x1173e,
    0x1183b, 0x1183b, 0x11944, 0x11946, 0x119e2, 0x119e2, 0x11a3f, 0x11a46, 0x11a9a, 0x11a9c, 0x11a9e, 0x11aa2, 0x11b00, 0x11b09, 0x11c41, 0x11c45,
    0x11c70, 0x11c71, 0x11ef7, 0x11ef8, 0x11f43, 0x11f4f, 0x11fff, 0x11fff, 0x12470, 0x12474, 0x12ff1, 0x12ff2, 0x16a6e, 0x16a6f, 0x16af5, 0x16af5,
    0x16b37, 0x16b3b, 0x16b44, 0x16b44, 0x16e97, 0x16e9a, 0x16fe2, 0x16fe2, 0x1bc9f, 0x1bc9f, 0x1da87, 0x1da8b, 0x1e95e, 0x1e95f
];

/** Whether a character is [[:punct:]] as the database reads it, by a binary search of the table. */
function isPunct(code: number): boolean {
    let low = 0;
    let high = punctRanges.length / 2 - 1;
    while (low <= high) {
        const middle = (low + high) >> 1;
        if (code < punctRanges[2 * middle]) {
            high = middle - 1;
        }
        else if (code > punctRanges[2 * middle + 1]) {
            low = middle + 1;
        }
        else {
            return true;
        }
    }
    return false;
}


/** Whether a code point falls in one of a list of ranges, written as pairs of first and last. */
function isIn(code: number, ranges: readonly number[]): boolean {
    for (let index = 0; index < ranges.length; index += 2) {
        if (code >= ranges[index] && code <= ranges[index + 1]) {
            return true;
        }
    }
    return false;
}

/** A control, or a format character that reorders or hides text, the builder's list; a joiner between emoji is allowed. */
const controlRanges: readonly number[] = [
    0x01, 0x1f, 0x7f, 0x9f, 0xad, 0xad, 0x600, 0x605, 0x61c, 0x61c, 0x6dd, 0x6dd, 0x70f, 0x70f, 0x8e2, 0x8e2,
    0x180e, 0x180e, 0x200b, 0x200c, 0x200e, 0x200f, 0x202a, 0x202e, 0x2060, 0x2064, 0x2066, 0x206f, 0xfeff, 0xfeff,
    0xfff9, 0xfffb, 0x13430, 0x1343f, 0x1d173, 0x1d17a, 0xe0000, 0xe007f
];

/** What a label may hold and still show nothing: blanks, variation selectors, a grapheme joiner, invisible vowels and combining marks. */
const unseenRanges: readonly number[] = [
    0xa0, 0xa0, 0x300, 0x36f, 0x115f, 0x1160, 0x17b4, 0x17b5, 0x180b, 0x180d, 0x1ab0, 0x1aff, 0x1dc0, 0x1dff,
    0x2000, 0x200f, 0x2028, 0x202f, 0x205f, 0x206f, 0x20d0, 0x20ff, 0x2800, 0x2800, 0x3000, 0x3000, 0x3164, 0x3164,
    0xfe00, 0xfe0f, 0xfe20, 0xfe2f, 0xffa0, 0xffa0, 0xe0100, 0xe01ef
];

/** Whether a text holds a control or a format character from the builder's list. */
function hasControl(text: string): boolean {
    for (let index = 0; index < text.length; index++) {
        const code = text.codePointAt(index) ?? 0;
        if (code < 0x20 || code >= 0x7f) {
            if (isIn(code, controlRanges)) {
                return true;
            }
            if (code > 0xffff) {
                index++;
            }
        }
    }
    return false;
}

/** Whether a label shows something, as the builder asks it. */
function isVisible(label: string): boolean {
    for (const character of label) {
        const code = character.codePointAt(0) ?? 0;
        if (!isSpace(code) && !isIn(code, unseenRanges)) {
            return true;
        }
    }
    return false;
}

/** How many characters a text holds as the database counts them: code points, not UTF-16 units. */
function characterCount(text: string): number {
    let count = 0;
    for (let index = 0; index < text.length; index++) {
        const code = text.charCodeAt(index);
        if (code < 0xdc00 || code > 0xdfff || index === 0 || text.charCodeAt(index - 1) < 0xd800 || text.charCodeAt(index - 1) > 0xdbff) {
            count++;
        }
    }
    return count;
}

/**
 * A text lowered as the database's lower() lowers it: what decides whether a link's host or a
 * fence's language reads as one. Its locale is ICU's, whose lowering is Unicode's full mapping, as
 * JavaScript's is: the Kelvin sign is k, and a dotted capital I is i with a combining dot, which
 * no host or language holds.
 */
function databaseLower(text: string): string {
    return text.toLowerCase();
}

/** The code point before an index, or -1 at the start. */
function codeBefore(text: string, index: number): number {
    if (index <= 0) {
        return -1;
    }
    const low = text.charCodeAt(index - 1);
    if (low >= 0xdc00 && low <= 0xdfff && index >= 2) {
        const high = text.charCodeAt(index - 2);
        if (high >= 0xd800 && high <= 0xdbff) {
            return text.codePointAt(index - 2) ?? low;
        }
    }
    return low;
}

/** Whether a UTF-16 unit ends the builder's plain text: <, h, :, `, [, *, _, ~ or a newline, in either case. */
function isPlainStop(code: number): boolean {
    return code === 0x3c || code === 0x68 || code === 0x48 || code === 0x3a || code === 0x60 || code === 0x5b
        || code === 0x2a || code === 0x5f || code === 0x7e || code === 0x0a;
}

/** Whether a body holds "http://" or "https://" at an index, in either case. */
function schemeEnd(text: string, at: number): number {
    if (!/^[hH][tT][tT][pP]$/.test(text.slice(at, at + 4))) {
        return -1;
    }
    let index = at + 4;
    if (text[index] === "s" || text[index] === "S") {
        index++;
    }
    return text.startsWith("://", index) ? index + 3 : -1;
}

// #endregion

// #region The cut

/**
 * Where the builder's chunk that starts at an index ends. The builder cuts a body with one regular
 * expression whose alternatives are a token, a labelled link, a bare link, a shortcode's opening,
 * code, a run of markers, plain text, or any one character; Postgres takes the longest of them at
 * each place, so four backticks are one chunk there, never three and one. Every scan stops at the
 * character its own alternative cannot hold, so the cut stays linear as the builder's does.
 */
function chunkEnd(text: string, at: number): number {
    const code = text.charCodeAt(at);
    let longest = at + (code >= 0xd800 && code <= 0xdbff && at + 1 < text.length ? 2 : 1);
    const take = (end: number): void => {
        if (end > longest) {
            longest = end;
        }
    };

    switch (code) {
        case 0x0a:
            return at + 1;

        case 0x3c: // <@guid> or <@all>
            if (text[at + 1] === "@") {
                let index = at + 2;
                while (index < text.length && /[0-9a-fA-F-]/.test(text[index])) {
                    index++;
                }
                if (index > at + 2 && text[index] === ">") {
                    take(index + 1);
                }
                else if (/^[aA][lL][lL]>$/.test(text.slice(at + 2, at + 6))) {
                    take(at + 6);
                }
            }
            return longest;

        case 0x5b: { // [label](http...)
            let index = at + 1;
            while (index < text.length && !"][\n<`".includes(text[index])) {
                index++;
            }
            if (index > at + 1 && text[index] === "]" && text[index + 1] === "(") {
                const start = schemeEnd(text, index + 2);
                if (start >= 0) {
                    let end = start;
                    while (end < text.length && !"][<>()`".includes(text[end]) && !isSpace(text.charCodeAt(end))) {
                        end++;
                    }
                    if (end > start && text[end] === ")") {
                        take(end + 1);
                    }
                }
            }
            return longest;
        }

        case 0x3a: { // :name, its closing colon left to the next chunk
            let index = at + 1;
            while (index < text.length && /[a-zA-Z0-9_+-]/.test(text[index])) {
                index++;
            }
            if (index > at + 1 && text[index] === ":" && !text.startsWith("://", index)) {
                take(index);
            }
            return longest;
        }

        case 0x60: { // a one-line block, a fence's hint, inline code, or a run of backticks
            let run = at;
            while (text[run] === "`") {
                run++;
            }
            take(run);
            if (run - at >= 3) {
                let index = at + 3;
                while (index < text.length && text[index] !== "`" && text[index] !== "\n" && text[index] !== "<") {
                    index++;
                }
                take(index);
                index = at + 3;
                while (index < text.length && text[index] !== "`" && text[index] !== "\n") {
                    index++;
                }
                if (index > at + 3 && text.startsWith("```", index)) {
                    take(index + 3);
                }
            }
            let index = at + 1;
            while (index < text.length && text[index] !== "`" && text[index] !== "\n") {
                index++;
            }
            if (index > at + 1 && text[index] === "`") {
                take(index + 1);
            }
            return longest;
        }

        case 0x2a:
        case 0x5f:
        case 0x7e: { // a run of one marker
            let index = at;
            while (text.charCodeAt(index) === code) {
                index++;
            }
            return index;
        }

        case 0x68:
        case 0x48: { // a bare link, which ends on a character that is not punctuation or a marker
            const start = schemeEnd(text, at);
            if (start >= 0) {
                let end = -1;
                for (let index = start; index < text.length; index++) {
                    const unit = text.charCodeAt(index);
                    if (isSpace(unit) || unit === 0x3c || unit === 0x60) {
                        break;
                    }
                    if (!".,;:!?)*_~".includes(text[index])) {
                        end = index + 1;
                    }
                }
                if (end > 0) {
                    take(end);
                }
            }
            break;
        }
    }

    // Plain text, which runs past an "h" unless a "t" follows it, the only way a link can start there.
    let index = at;
    while (index < text.length) {
        const unit = text.charCodeAt(index);
        if (!isPlainStop(unit)) {
            index++;
        }
        else if ((unit === 0x68 || unit === 0x48) && index + 1 < text.length && !isPlainStop(text.charCodeAt(index + 1)) && text[index + 1] !== "t" && text[index + 1] !== "T") {
            index += 2;
        }
        else {
            break;
        }
    }
    take(index);
    return longest;
}

/** A fence line, as the builder pairs them: three backticks and a hint holding no backtick or "<". */
const fencePattern = /^```[^`<]*$/;

/** A line's formatted marker: a quote, a dash bullet or a numbered item of at most nine digits. */
const lineMarkerPattern = /^(?:> |- |[0-9]{1,9}\. )/;

/**
 * A token the box draws as a chip and the builder may admit: a person's guid, or the room. Read
 * only through matchAll, which works on a copy, so no search leaves a position behind in it.
 */
const tokenPattern = /<@(?:[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}|[aA][lL][lL])>/g;

/** A whole chunk that is such a token. */
const tokenChunkPattern = new RegExp(`^${tokenPattern.source}$`);

/** A labelled link's host, which must be an ordinary one with no user part, as the builder checks it. */
const hostPattern = /^https?:\/\/[a-z0-9.-]+(?::[0-9]+)?(?:[/?#]|$)/;

/** What a bare link drops from its end, and what a refused labelled link's address drops. */
const trailingPattern = /[.,;:!?*_~]+$/;

/**
 * How each fence line pairs, in order: o opens a block, c closes it, x is a line of the block, and
 * t an opener with no closer, which is text, as is everything it would have held.
 */
function fenceRoles(text: string): { roles: string[], hints: string[] } {
    const roles: string[] = [];
    const hints: string[] = [];
    let open = -1;
    for (const line of text.split("\n")) {
        if (!line.startsWith("```") || !fencePattern.test(line)) {
            continue;
        }
        const hint = line.slice(3).replace(/^[ \t\r]+|[ \t\r]+$/g, "");
        hints.push(hint);
        if (open < 0) {
            roles.push("o");
            open = roles.length - 1;
        }
        else if (hint === "") {
            roles.push("c");
            open = -1;
        }
        else {
            roles.push("x");
        }
    }
    if (open >= 0) {
        roles[open] = "t";
    }
    return { roles, hints };
}

// #endregion

// #region The parse

/** A run of the walk, before runs of text with equal marks are joined. */
type Run = { from: number, to: number, role: FormatRole, bits: number, url?: string };

/**
 * A body's lines and ranges as the builder reads them. The walk is the builder's: each chunk is a
 * newline, a fence line, a line's marker, a token, a link, a shortcode, code, a marker that opens
 * or closes a mark, or text; a closer marks every run since its opener and drops any other kind's
 * opener between, so marks never cross. What the builder learns from the database, whether a
 * mention is admitted and whether a code names an emoji, changes no marker's reading, so the parse
 * needs neither and the pieces take them from what is known.
 *
 * @param text The body as typed.
 *
 * @returns The body's parse.
 */
export function parseFormat(text: string): FormatDoc {
    // Each chunk runs from its start to the next one's; a chunk may give characters to the one before it.
    const starts: number[] = [];
    for (let at = 0; at < text.length; at = chunkEnd(text, at)) {
        starts.push(at);
    }
    const count = starts.length;
    starts.push(text.length);

    const { roles, hints } = fenceRoles(text);
    const runs: Run[] = [];
    const lines: FormatLine[] = [];
    let line: FormatLine = { from: 0, to: 0, kind: "plain" };

    let isLineStart = true;
    let previous = -1;
    let isInFence = false;
    let isNewlineSkipped = false;
    let fence = 0;
    // The one open opener of each kind on this line, as its run's index plus one, and its length.
    const opener = [0, 0, 0];
    const openerLength = [0, 0, 0];

    const push = (from: number, to: number, role: FormatRole, bits: number, url?: string): void => {
        if (to > from) {
            runs.push(url === undefined ? { from, to, role, bits } : { from, to, role, bits, url });
        }
    };

    // Code's characters, a token the box draws as a chip a run of its own.
    const pushCode = (from: number, to: number, bits: number): void => {
        const words = text.slice(from, to);
        let at = 0;
        for (const match of words.matchAll(tokenPattern)) {
            push(from + at, from + (match.index ?? 0), "text", bits);
            push(from + (match.index ?? 0), from + (match.index ?? 0) + match[0].length, "token", bits);
            at = (match.index ?? 0) + match[0].length;
        }
        push(from + at, to, "text", bits);
    };

    for (let index = 0; index < count; index++) {
        let from = starts[index];
        const to = starts[index + 1];
        if (from >= to) {
            // what a link before it took back
            continue;
        }
        const next = index + 1 < count ? text.codePointAt(starts[index + 1]) ?? -1 : -1;
        let chunk = text.slice(from, to);

        if (chunk === "\n") {
            if (isNewlineSkipped) {
                // the newline after an opening fence belongs to the fence
                isNewlineSkipped = false;
            }
            else if (!isInFence) {
                // a mark ends with its line
                opener.fill(0);
            }
            isLineStart = true;
            previous = 0x0a;
            line.to = from;
            lines.push(line);
            line = { from: to, to, kind: isInFence ? "code" : "plain" };
            continue;
        }

        if (isLineStart && chunk.startsWith("```") && fencePattern.test(chunk) && (next === -1 || next === 0x0a)) {
            const role = roles[fence] ?? "t";
            fence++;
            isLineStart = false;
            previous = 0x60;
            if (isInFence && role === "c") {
                line.kind = "fence";
                push(from, to, "marker", 0);
                isInFence = false;
            }
            else if (isInFence) {
                push(from, to, "text", 0);
            }
            else if (role === "o") {
                isInFence = true;
                isNewlineSkipped = true;
                line.kind = "fence";
                const lang = databaseLower(hints[fence - 1]);
                if (/^[a-z0-9+#-]{1,20}$/.test(lang)) {
                    line.lang = lang;
                }
                push(from, to, "marker", 0);
            }
            else {
                // an opener with no closer, and what would have been its lines, are text
                push(from, to, "text", 0);
            }
            continue;
        }

        if (isInFence) {
            isLineStart = false;
            pushCode(from, to, 0);
            continue;
        }

        if (isLineStart) {
            isLineStart = false;
            const first = chunk.charCodeAt(0);
            let marker = first === 0x3e || first === 0x2d || (first >= 0x30 && first <= 0x39) ? lineMarkerPattern.exec(chunk)?.[0] : undefined;
            // a bullet's star is a chunk of its own, its space the next chunk's first character
            if (chunk === "*" && next === 0x20) {
                marker = "* ";
                starts[index + 1]++;
            }
            if (marker) {
                line.kind = marker[0] === ">" ? "quote" : marker[0] === "-" || marker[0] === "*" ? "bullet" : "ordered";
                line.markerTo = from + marker.length;
                if (line.kind === "ordered") {
                    line.number = parseInt(marker, 10);
                }
                from += marker.length;
                previous = 0x20;
                if (from >= to) {
                    continue;
                }
                chunk = text.slice(from, to);
            }
        }

        const first = chunk.charCodeAt(0);

        if (chunk.startsWith("<@")) {
            // a token the builder may admit; any other stays text, as it does there
            push(from, to, tokenChunkPattern.test(chunk) ? "token" : "text", 0);
            previous = 0x3e;
            continue;
        }

        if (first === 0x5b && chunk.length > 1) {
            // a labelled link: [label](address)
            const at = chunk.indexOf("](");
            const label = chunk.slice(1, at);
            const url = chunk.slice(at + 2, -1);
            previous = 0x29;
            if (hostPattern.test(databaseLower(url)) && characterCount(label) <= 200 && !hasControl(label) && !hasControl(url) && isVisible(label)) {
                push(from, from + 1, "marker", 0);
                push(from + 1, from + at, "link", 0, url);
                push(from + at, from + at + 2, "marker", 0);
                push(from + at + 2, to - 1, "address", 0, url);
                push(to - 1, to, "marker", 0);
                continue;
            }
            // otherwise the label is text and the address a bare link, its trailing punctuation text
            const address = url.replace(trailingPattern, "");
            if (schemeEnd(address, 0) >= 0 && address.length > schemeEnd(address, 0) && !hasControl(address)) {
                const linkFrom = from + at + 2;
                push(from, linkFrom, "text", 0);
                push(linkFrom, linkFrom + address.length, "link", 0, address);
                push(linkFrom + address.length, to, "text", 0);
                continue;
            }
            push(from, to, "text", 0);
            continue;
        }

        if (first === 0x3a && chunk.length > 1) {
            push(from, to, "shortcode", 0);
            previous = codeBefore(text, to);
            continue;
        }

        if ((first === 0x68 || first === 0x48) && schemeEnd(chunk, 0) >= 0 && !hasControl(chunk)) {
            // A bare link. A closing bracket with its opening one inside the link, and the
            // punctuation before it, belong to the link (Foo_(bar)); the trailing run is read once
            // from the next chunk and walked from its end.
            let end = to;
            if (index + 1 < count) {
                const taken = /^[.,;:!?)]+/.exec(text.slice(starts[index + 1], starts[index + 2]))?.[0] ?? "";
                if (taken.includes(")")) {
                    const opens = chunk.split("(").length - 1;
                    let closes = chunk.split(")").length - 1 + taken.split(")").length - 1;
                    let cut = 0;
                    for (let at = taken.length - 1; at >= 0; at--) {
                        if (taken[at] === ")") {
                            if (closes <= opens) {
                                break;
                            }
                            closes--;
                        }
                        cut++;
                    }
                    end += taken.length - cut;
                    starts[index + 1] = end;
                }
            }
            push(from, end, "link", 0, text.slice(from, end));
            previous = codeBefore(text, end);
            continue;
        }

        if (first === 0x60) {
            if (chunk.length >= 7 && chunk.startsWith("```") && chunk.endsWith("```") && !chunk.slice(3, -3).includes("`")) {
                push(from, from + 3, "marker", 0);
                pushCode(from + 3, to - 3, isBlock);
                push(to - 3, to, "marker", 0);
            }
            else if (chunk.length >= 3 && chunk.endsWith("`") && !chunk.slice(1, -1).includes("`")) {
                push(from, from + 1, "marker", 0);
                pushCode(from + 1, to - 1, isCode);
                push(to - 1, to, "marker", 0);
            }
            else {
                push(from, to, "text", 0);
            }
            previous = codeBefore(text, to);
            continue;
        }

        if (chunk === "*" || chunk === "**" || chunk === "_" || chunk === "~" || chunk === "~~") {
            const kind = first === 0x2a ? 0 : first === 0x5f ? 1 : 2;
            // A closer follows a non-space and comes before the line's end, a space, punctuation or
            // another marker. It marks every run since its opener, takes the opener's marker and its
            // own, and drops any other kind's opener inside, which stays text, so marks never cross.
            if (opener[kind] > 0 && openerLength[kind] === chunk.length && previous !== -1 && !isSpace(previous)
                && (next === -1 || isSpace(next) || isPunct(next))) {
                const at = opener[kind] - 1;
                const bit = isBold << kind;
                for (let run = at + 1; run < runs.length; run++) {
                    runs[run].bits |= bit;
                }
                runs[at].role = "marker";
                for (let other = 0; other < 3; other++) {
                    if (opener[other] > opener[kind]) {
                        opener[other] = 0;
                    }
                }
                opener[kind] = 0;
                push(from, to, "marker", runs[at].bits);
                previous = first;
                continue;
            }
            // An opener comes at a line's start or after a space, an opening bracket, a quote or
            // another marker, and before a non-space; one of each kind at a time.
            if (opener[kind] === 0 && (previous === -1 || isSpace(previous) || (previous < 0x80 && "([{\"'*_~".includes(String.fromCharCode(previous))))
                && next !== -1 && !isSpace(next)) {
                push(from, to, "text", 0);
                opener[kind] = runs.length;
                openerLength[kind] = chunk.length;
                previous = first;
                continue;
            }
        }

        push(from, to, "text", 0);
        previous = codeBefore(text, to);
    }

    line.to = text.length;
    lines.push(line);

    // Runs of text with equal marks are one range, so the box draws one element where it can.
    const joined: Run[] = [];
    for (const run of runs) {
        const last = joined[joined.length - 1];
        if (last && last.role === "text" && run.role === "text" && last.bits === run.bits && last.to === run.from) {
            last.to = run.to;
            continue;
        }
        joined.push(run);
    }
    const ranges = joined.map((run): FormatRange => run.url === undefined
        ? { from: run.from, to: run.to, role: run.role, marks: markSets[run.bits] }
        : { from: run.from, to: run.to, role: run.role, marks: markSets[run.bits], url: run.url });

    return { lines, ranges };
}

// #endregion

// #region The pieces

/** The builder's limit on a body's pieces: the rest are one text piece. */
export const pieceCap = 500;

/** A piece as the builder gathers it: its text and marks, and the piece itself where it is not text. */
type Gathered = { text: string, bits: number, piece?: DisplayPiece, isLink?: boolean };

/**
 * The pieces the builder stores for a body, projected from its parse: a text piece for each run of
 * text with equal marks, a link, an admitted mention, a catalog emoji, a formatted line's opening
 * piece and a code block, at most 500 of them, or null where the body is one plain text piece. It
 * reads only the parse and what is known, so it draws what the box draws.
 *
 * @param text The body as typed.
 * @param doc The body's parse.
 * @param known The mentions the builder admits and the catalog's emoji.
 *
 * @returns The pieces, or null where the body is one plain text piece.
 */
export function formatPieces(text: string, doc: FormatDoc, known: FormatKnown): DisplayPiece[] | null {
    const gathered: Gathered[] = [];
    const addText = (words: string, bits: number): void => {
        if (words) {
            gathered.push({ text: words, bits });
        }
    };
    const addPiece = (piece: DisplayPiece, bits = 0, isLink = false): void => {
        gathered.push({ text: piece.text, bits, piece, isLink });
    };
    const mentionOf = (token: string): DisplayPiece | undefined => known.mentions.get(token.slice(2, -1).toLowerCase());

    // A code block's words so far, and how many pieces it has split into around mentions.
    let block = "";
    let blockPieces = 0;
    let lang: string | undefined;
    const addBlock = (words: string, language?: string): void => {
        addPiece(language === undefined ? { type: "code_block", text: words } : { type: "code_block", text: words, lang: language });
    };
    // A token in code: an admitted mention splits the block around it, anything else is its words.
    const addBlockToken = (token: string, language?: string): void => {
        const mention = mentionOf(token);
        if (!mention) {
            block += token;
            return;
        }
        if (block) {
            addBlock(block, language);
            block = "";
            blockPieces++;
        }
        addPiece(mention);
        blockPieces++;
    };

    let isInFence = false;
    let isNewlineSkipped = false;
    let rangeIndex = 0;

    for (let lineIndex = 0; lineIndex < doc.lines.length; lineIndex++) {
        const line = doc.lines[lineIndex];
        if (lineIndex > 0) {
            if (isNewlineSkipped) {
                isNewlineSkipped = false;
            }
            else if (isInFence) {
                block += "\n";
            }
            else {
                addText("\n", 0);
            }
        }

        const first = rangeIndex;
        while (rangeIndex < doc.ranges.length && doc.ranges[rangeIndex].to <= line.to && doc.ranges[rangeIndex].from >= line.from) {
            rangeIndex++;
        }
        const ranges = doc.ranges.slice(first, rangeIndex);

        if (line.kind === "fence") {
            if (!isInFence) {
                isInFence = true;
                isNewlineSkipped = true;
                lang = line.lang;
                block = "";
                blockPieces = 0;
            }
            else {
                // the newline before the closing fence belongs to the fence too
                if (block.endsWith("\n")) {
                    block = block.slice(0, -1);
                }
                if (block || blockPieces === 0) {
                    addBlock(block, lang);
                }
                isInFence = false;
            }
            continue;
        }

        if (line.kind === "code") {
            for (const range of ranges) {
                const words = text.slice(range.from, range.to);
                if (range.role === "token") {
                    addBlockToken(words, lang);
                }
                else {
                    block += words;
                }
            }
            continue;
        }

        if (line.kind !== "plain" && line.markerTo !== undefined) {
            const marker = text.slice(line.from, line.markerTo);
            addPiece(line.kind === "ordered" && line.number !== undefined
                ? { type: "line", text: marker, line: line.kind, number: line.number }
                : { type: "line", text: marker, line: line.kind });
        }

        let isClosing = false;
        let isInBlock = false;
        for (const range of ranges) {
            let from = range.from;
            let role = range.role;
            const bits = markBits(range.marks);

            if (isInBlock && (bits & isBlock) === 0) {
                if (block || blockPieces === 0) {
                    addBlock(block);
                }
                isInBlock = false;
            }

            if (isClosing) {
                // the closing colon of the emoji just drawn, which opened this range
                isClosing = false;
                from++;
                if (from >= range.to) {
                    continue;
                }
                if (role === "shortcode") {
                    role = "text";
                }
            }
            const words = text.slice(from, range.to);

            if ((bits & isBlock) !== 0) {
                if (!isInBlock) {
                    isInBlock = true;
                    block = "";
                    blockPieces = 0;
                }
                if (role === "token") {
                    addBlockToken(words);
                }
                else {
                    block += words;
                }
                continue;
            }

            if (role === "marker" || role === "address") {
                continue;
            }

            if (role === "link") {
                addPiece({ type: "link", text: words, url: range.url ?? words }, bits & 7, true);
                continue;
            }

            if (role === "token") {
                const mention = mentionOf(words);
                if (mention) {
                    addPiece(mention);
                    continue;
                }
            }

            if (role === "shortcode") {
                const glyph = known.emoji?.get(words.slice(1));
                if (glyph) {
                    const piece: DisplayPiece = { type: "emoji", text: `${words}:`, code: glyph.code };
                    if (glyph.emoji !== null && glyph.emoji !== undefined) {
                        piece.emoji = glyph.emoji;
                    }
                    if (glyph.image_url !== null && glyph.image_url !== undefined) {
                        piece.image_url = glyph.image_url;
                    }
                    if (glyph.label !== null && glyph.label !== undefined) {
                        piece.label = glyph.label;
                    }
                    addPiece(piece);
                    isClosing = true;
                    continue;
                }
            }

            addText(words, bits & 15);
        }

        if (isInBlock && (block || blockPieces === 0)) {
            addBlock(block);
        }
    }

    return joinedPieces(gathered);
}

/** A range's marks as bits. */
function markBits(marks: readonly FormatMark[]): number {
    let bits = 0;
    for (const mark of marks) {
        bits |= 1 << markOrder.indexOf(mark);
    }
    return bits;
}

/**
 * The pieces as drawn: each run of text with equal marks one piece, a link with its marks, every
 * other piece as it is; null where nothing is marked and nothing is more than text; at most 500,
 * the rest one text piece of their texts.
 */
function joinedPieces(gathered: Gathered[]): DisplayPiece[] | null {
    const units: Gathered[] = [];
    let isRich = false;
    for (const each of gathered) {
        const last = units[units.length - 1];
        if (!each.piece && last && !last.piece && last.bits === each.bits) {
            last.text += each.text;
            continue;
        }
        units.push(each.piece ? each : { text: each.text, bits: each.bits });
        isRich = isRich || !!each.piece || each.bits !== 0;
    }

    if (!isRich) {
        return null;
    }

    const kept = units.length > pieceCap ? pieceCap - 1 : units.length;
    const pieces: DisplayPiece[] = [];
    for (let index = 0; index < kept; index++) {
        const unit = units[index];
        const marks = unit.piece && !unit.isLink ? [] : pieceMarks(unit.bits);
        const piece = unit.piece ?? { type: "text", text: unit.text };
        pieces.push(marks.length > 0 ? { ...piece, marks: [...marks] } : piece);
    }
    if (units.length > pieceCap) {
        pieces.push({ type: "text", text: units.slice(pieceCap - 1).map(unit => unit.text).join("") });
    }
    return pieces;
}

// #endregion

/**
 * A value as a link's words and host are compared and its host is drawn: lower case, without its
 * scheme, a trailing "/" or a leading "www.". The "www." goes only while what is left still names a
 * domain, so "www.com" stays itself rather than reading as "com", and "www." never reads as nothing.
 * One rule for the host a link in the words draws and the host its preview card draws, so the same
 * link reads the same in both.
 *
 * @param value A host, an address or a link's words.
 *
 * @returns The value as it is compared and drawn.
 */
export function plainAddress(value: string): string {
    return value.trim().toLowerCase().replace(/^https?:\/\//, "").replace(/^www\.(?=[^/?#]*\.[^./?#])/, "").replace(/\/$/, "");
}

/**
 * The host a labelled link draws beside its label: the one the browser opens, or none where
 * the label already reads as it ("cedarhill.church" opening https://www.cedarhill.church/camp).
 *
 * The label is only compared, never judged: any label that is not plainly this host or this
 * address gets the host, so whatever a label looks like, the real place is on screen beside it.
 * The address is compared as the browser reads it, so a user part before the host
 * ("paypal.com@evil.org") never passes for it.
 */
export function labelHost(label: string, address: URL): string | undefined {
    const host = plainAddress(address.hostname);
    const words = plainAddress(label);

    return words === host || words === plainAddress(`${address.host}${address.pathname}${address.search}${address.hash}`) ? undefined : host;
}

/**
 * The host a bare link draws after its address: none where the host typed in the address is
 * the host the browser opens, which is every ordinary link; else the one it opens, so a user
 * part ("paypal.com@evil.org") or a look-alike letter the browser turns into punycode never
 * reads as the place it goes. Only the host is compared: the browser re-encodes a path, and a
 * path says nothing about where a link goes.
 */
export function bareHost(url: string, address: URL): string | undefined {
    const typed = url.replace(/^https?:\/\//i, "").split(/[/?#]/)[0].toLowerCase();

    return typed === address.host ? undefined : plainAddress(address.hostname);
}

/**
 * The direction a link and the host it opens are laid out in. Left to right, whatever side the line
 * they stand in starts from: a line in Hebrew, or one that only an invisible mark turns, would put
 * the host before the words, and what was typed after the link right behind them. Words wholly in
 * Hebrew or Arabic are read on from the line's own side, so they keep it, and the host follows them
 * there.
 *
 * @param words The link's words, or its address where it has none.
 *
 * @returns "ltr", or nothing where the line's own direction holds.
 */
export function linkDirection(words: string): "ltr" | undefined {
    const letters = words.match(/\p{L}/gu) ?? [];

    return letters.length > 0 && letters.every(letter => rightToLeftLetter.test(letter)) ? undefined : "ltr";
}

/** A letter of a script read from the right: Hebrew, Arabic and those encoded beside them. */
const rightToLeftLetter = /[\u0590-\u08ff\ufb1d-\ufdff\ufe70-\ufeff]/;

/**
 * The embeddings, overrides and isolates a link's words may never hold: a link and its host
 * are isolated as one pair, and a closer typed in the words would end that isolate early and
 * lay the host out before the words.
 */
const directionControls = /[\u202a-\u202e\u2066-\u2069]/;

/**
 * The address a link opens, as the browser reads it, or null where chat draws its words alone:
 * only the web is opened, never script or another scheme. An address the browser cannot read has
 * no host to show, and words holding a direction control would draw the host before them, so
 * neither is opened. The server makes no such link; stored history and a hostile piece meet the
 * same rule here.
 */
export function drawnAddress(words: string, url: string): URL | null {
    if (!/^https?:\/\/./i.test(url) || directionControls.test(words)) {
        return null;
    }
    try {
        return new URL(url);
    }
    catch {
        return null;
    }
}

/** The entire address must fit one link. A pasted closing bracket must
 * never turn the rest of the clipboard into message text. */
export function labelledLink(label: string, url: string): string | null {
    try {
        if (!/^https?:\/\//i.test(url) || !new URL(url).hostname) {
            return null;
        }
    }
    catch {
        return null;
    }
    const text = "[" + label + "](" + url + ")";
    const { ranges } = parseFormat(text);
    return ranges.length === 5 && ranges[1].role === "link" && ranges[1].url === url && ranges[4].to === text.length ? text : null;
}
