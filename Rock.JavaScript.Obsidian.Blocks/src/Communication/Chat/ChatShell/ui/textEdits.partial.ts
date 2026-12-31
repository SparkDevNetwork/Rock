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
/// <reference lib="es2022.intl" />

import { FormatDoc, FormatLine, parseFormat } from "../formatGrammar.partial";
import type { FormatKind } from "./chipEditor.partial.obs";

/** A format's edit: the new text and the selection in it, as offsets in the wire text. */
export type FormatEdit = {
    text: string;
    start: number;
    end: number;
};

export const lineTools = ["quote", "bullet", "numbered"];

/** Shift and Enter after an unfinished fence has no parsed block yet. */
const openingFence = /^```[a-z0-9+#-]*\s*$/i;

/** Whether a line is a fenced block's, its fences included, where no other format applies. */
function isBlockLine(line: FormatLine): boolean {
    return line.kind === "code" || line.kind === "fence";
}

/**
 * A mark around the selection, each line's words wrapped on their own, since the server reads a
 * mark within a line; edge white space and a line's list or quote mark stay outside, where a
 * marker would not be read or would hide the line's mark. A selection already wrapped, inside
 * or just outside it, is unwrapped; words of the selection already marked this way join the one
 * run. A block of code is left as it is, since a mark there is only a letter of the code. With
 * nothing selected, the pair goes in with the caret between.
 */
export function wrapped(text: string, from: number, to: number, markers: readonly string[], doc = parseFormat(text)): FormatEdit | null {
    const marker = markers[0];
    if (from === to) {
        const { edit } = editAtCaret({ text, from, to }, { insert: marker + marker }, doc, null);
        const at = edit.from - marker.length;
        return { text: edit.text, start: at, end: at };
    }

    const pairs = markerPairs(text, doc);
    // A selection ending just inside the next opener contains none of
    // its words. Keep that marker with the unselected text.
    for (const { open, close } of pairs) {
        if (to > open.from && to <= open.to) {
            to = open.from;
        }
        if (from >= close.from && from < close.to) {
            from = close.to;
        }
    }
    // A selection can start on either side of an invisible marker. Expand
    // intersected labels as units so a tool never edits their address.
    for (const { open, close } of pairs) {
        if (from < close.from && to > open.to && (text[open.from] === "[" || markers.includes(text.slice(open.from, open.to)))) {
            from = Math.min(from, open.from);
            to = Math.max(to, close.to);
        }
    }
    const units = text.split("");
    const marked = new Set<number>();
    for (const { open, close } of pairs) {
        if (open.from >= from && close.to <= to && markers.includes(text.slice(open.from, open.to))) {
            units.fill("", open.from, open.to);
            units.fill("", close.from, close.to);
            for (let i = open.to; i < close.from; i++) {
                marked.add(i);
            }
        }
    }
    const spans: Span[] = [];
    let remove = true;
    for (const line of doc.lines.filter(each => !isBlockLine(each))) {
        let start = Math.max(from, line.markerTo ?? line.from);
        let end = Math.min(to, line.to);
        while (start < end && !units[start].trim()) {
            start++;
        }
        while (end > start && !units[end - 1].trim()) {
            end--;
        }
        if (start < end) {
            spans.push({ from: start, to: end });
            for (let i = start; i < end; i++) {
                if (units[i].trim() && !marked.has(i)) {
                    remove = false;
                }
            }
        }
    }
    if (!spans.length) {
        return null;
    }
    if (!remove) {
        for (const span of spans) {
            units[span.from] = marker + units[span.from];
            units[span.to - 1] += marker;
        }
    }
    const width = remove ? 0 : marker.length;
    return {
        text: units.join(""),
        start: units.slice(0, spans[0].from).join("").length + width,
        end: units.slice(0, spans[spans.length - 1].to).join("").length - width
    };
}

/** Where the lines a selection touches start and end; a selection ending at a line's start leaves that line out. */
function lineBounds(text: string, start: number, end: number): [number, number] {
    // At the very start there is no line before to look for, though a search from there finds the first break.
    const lineStart = start === 0 ? 0 : text.lastIndexOf("\n", start - 1) + 1;
    const last = end > start && text[end - 1] === "\n" ? end - 1 : end;
    const lineEnd = text.indexOf("\n", last);
    return [lineStart, lineEnd < 0 ? text.length : lineEnd];
}

/**
 * A line format at the start of each line the selection touches, or of the caret's line; blank
 * lines among them are left. When every line already has it, again takes it off. A line of
 * another line format changes to this one; a numbered list counts up from 1.
 */
export function prefixed(text: string, start: number, end: number, kind: FormatKind): FormatEdit {
    const [lineStart, lineEnd] = lineBounds(text, start, end);
    const lines = parseFormat(text).lines.filter(line => line.from >= lineStart && line.to <= lineEnd);
    const target = kind === "numbered" ? "ordered" : kind;
    const words = lines.filter(line => text.slice(line.from, line.to).trim());
    const remove = (words.length ? words : lines).every(line => line.kind === target);
    let number = 0;
    const out = lines.map(line => {
        const original = text.slice(line.from, line.to);
        if (isBlockLine(line) || (words.length && !original.trim())) {
            return original;
        }
        const body = text.slice(line.markerTo ?? line.from, line.to);
        if (remove) {
            return body;
        }
        if (line.kind === target && target !== "ordered") {
            return original;
        }
        number++;
        const marker = kind === "quote" ? "> " : kind === "bullet" ? "- " : String(number) + ". ";
        return marker + body;
    });

    const made = out.join("\n");
    if (start === end) {
        const caret = Math.max(lineStart, start + out[0].length - (lines[0].to - lines[0].from));
        return { text: text.slice(0, lineStart) + made + text.slice(lineEnd), start: caret, end: caret };
    }

    return { text: text.slice(0, lineStart) + made + text.slice(lineEnd), start: lineStart, end: lineStart + made.length };
}

/**
 * Fences on their own lines around the lines the selection touches, or the caret's line; the
 * selection is then their text. Lines already fenced, by the lines around them or as their own
 * first and last, lose their fences.
 */
export function fenced(text: string, start: number, end: number): FormatEdit {
    const [lineStart, lineEnd] = lineBounds(text, start, end);
    const region = text.slice(lineStart, lineEnd);
    const block = markerPairs(text, parseFormat(text)).find(({ open, close }) =>
        open.from <= start && close.to >= end && text.startsWith("```", open.from));
    if (block) {
        const { open, close } = block;
        const inner = text.slice(open.to, close.from);
        return { text: text.slice(0, open.from) + inner + text.slice(close.to), start: open.from, end: open.from + inner.length };
    }

    return { text: `${text.slice(0, lineStart)}\`\`\`\n${region}\n\`\`\`${text.slice(lineEnd)}`, start: lineStart + 4, end: lineStart + 4 + region.length };
}

/** The whole typed text and its selection, in UTF-16 offsets. */
export type TextEdit = { text: string, from: number, to: number };

type Span = { from: number, to: number };

/** Reads the words into their lines and ranges. The box's own names only the mentions it draws as chips. */
type Read = (text: string) => FormatDoc;
type DeleteKind = "backward" | "forward" | "wordBackward" | "wordForward" | "lineBackward" | "lineForward";

function caret(text: string, at: number): TextEdit {
    return { text, from: at, to: at };
}

// ICU counts these four controls as spaces in addition to Unicode White_Space.
function isSpace(character: string): boolean {
    return (character >= "\u001c" && character <= "\u001f") || /\p{White_Space}/u.test(character);
}

/**
 * Reads the words with a held run in them. The grammar gets a non-space at the run's two
 * unfinished edges only, and the ranges still read the original wire text. An empty pair needs
 * one temporary character, removed from every offset after it.
 */
export function parseHeld(text: string, run: OpenRun | null, read: Read = parseFormat): FormatDoc {
    if (!run) {
        return read(text);
    }
    const start = run.from + run.marker.length;
    const end = run.to - run.marker.length;
    const empty = start === end;
    const middle = empty ? "x" : text.slice(start, end).replace(/^[\s\u0085]|[\s\u0085]$/g, "x");
    const doc = read(text.slice(0, start) + middle + text.slice(end));
    if (empty) {
        for (const part of [...doc.lines, ...doc.ranges]) {
            if (part.from > start) {
                part.from--;
            }
            if (part.to > start) {
                part.to--;
            }
        }
        for (const line of doc.lines) {
            if (line.markerTo && line.markerTo > start) {
                line.markerTo--;
            }
        }
    }
    return doc;
}

/**
 * The box supplies the whole held run, both markers included. Its edges can be
 * spaces or the pair can be empty, so the grammar cannot locate it for us.
 */
export function resolved(edit: TextEdit, run: (Span & { marker?: string }) | null): TextEdit {
    if (!run) {
        return edit;
    }

    const { text } = edit;
    const { from, to } = run;
    const body = text.slice(from, to);
    const marker = run.marker ?? ["```", "**", "~~", "*", "_", "~", "`"].find(m => body.length >= m.length * 2 && body.startsWith(m) && body.endsWith(m));
    if (!marker) {
        return edit;
    }

    const units = text.split("");
    settlePair(units, { from, to: from + marker.length }, { from: to - marker.length, to });
    if (!units[from]) {
        // The marks around a run that goes may have held nothing else.
        markerPairs(text, parseHeld(text, { from, to, marker }))
            .filter(({ open, close }) => open.from < from && close.to > to)
            .forEach(({ open, close }) => settlePair(units, open, close));
    }
    return {
        text: units.join(""),
        from: units.slice(0, edit.from).join("").length,
        to: units.slice(0, edit.to).join("").length
    };
}

/** When an edit leaves just spaces, keep those characters and drop the format. */
function settlePair(units: string[], open: Span, close: Span): void {
    let first = open.to;
    let last = close.from;
    let leading = -1;
    let trailing = -1;
    while (first < last && (!units[first] || isSpace(units[first]))) {
        if (units[first]) {
            leading = first;
        }
        first++;
    }
    while (last > first && (!units[last - 1] || isSpace(units[last - 1]))) {
        last--;
        if (units[last]) {
            trailing = last;
        }
    }
    if (first === last) {
        units.fill("", open.from, open.to);
        units.fill("", close.from, close.to);
        return;
    }

    const marker = units.slice(open.from, open.to).join("");
    if (marker === "[" || marker.includes("\n")) {
        return;
    }
    // Move each marker with its neighbouring space. A selection of the
    // words still starts after the opener and ends before the closer.
    if (leading >= 0) {
        units.fill("", open.from, open.to);
        units[leading] += marker;
    }
    if (trailing >= 0) {
        const closing = units.slice(close.from, close.to).join("");
        units.fill("", close.from, close.to);
        units[trailing] = closing + units[trailing];
    }
}

/** A plain newline belongs to the box. Only a formatted line needs a special edit. */
export function continued(edit: TextEdit, read: Read = parseFormat): TextEdit | null {
    const { text, from, to } = edit;
    const doc = read(text);
    const { lines } = doc;
    const index = lines.findIndex(line => line.to >= from);
    const line = lines[index];
    if (from !== to && (line.markerTo !== undefined || line.kind === "code")) {
        return continued(deleted(edit, "forward", read), read);
    }

    const before = text.slice(0, from);
    const after = text.slice(to);

    if (line.markerTo !== undefined && from >= line.markerTo) {
        if (from === line.markerTo && to === line.to) {
            return caret(text.slice(0, line.from) + after, line.from);
        }

        // A tenth digit would turn the number into literal text.
        const prefix = line.number === undefined ? text.slice(line.from, line.markerTo)
            : line.number === 999999999 ? "" : `${line.number + 1}. `;
        return splitItem(text, from, prefix, doc);
    }

    if (line.kind === "plain" && line.to === from && openingFence.test(text.slice(line.from, from))) {
        return caret(before + "\n\n```" + after, from + 1);
    }

    if (line.kind === "code") {
        const next = lines[index + 1];
        if (line.from === line.to && from === to && next?.kind === "fence") {
            // Move the empty line past the closing fence, keeping any following lines.
            const throughFence = before + text.slice(next.from, next.to) + "\n";
            return caret(throughFence + text.slice(next.to), throughFence.length);
        }
        return caret(before + "\n" + after, from + 1);
    }

    return null;
}

/** The list or quote a line belongs to: a bullet and a number are both a list's. */
function listOf(line: FormatLine | undefined): "list" | "quote" | null {
    return line?.kind === "bullet" || line?.kind === "ordered" ? "list" : line?.kind === "quote" ? "quote" : null;
}

/**
 * A marker the person typed right after the one the box continued the list with is theirs, so the
 * box's own goes. The line before tells the box's: the same mark, or the next number. Only words
 * just written count, from where they began to the caret, so a marker undone to stays.
 */
export function ownMarker({ text, from, to }: TextEdit, begun: number, { lines }: FormatDoc): TextEdit | null {
    const index = lines.findIndex(each => each.to >= from);
    const line = lines[index];
    const above = lines[index - 1];
    if (from !== to || line?.markerTo === undefined || from <= line.markerTo || above?.kind !== line.kind
        || line.number !== (above.number === undefined ? undefined : above.number + 1)) {
        return null;
    }

    const typed = parseFormat(text.slice(line.markerTo, from)).lines[0];
    return typed.markerTo !== undefined && line.markerTo + typed.markerTo > begun && listOf(typed) === listOf(line)
        ? caret(text.slice(0, line.from) + text.slice(line.markerTo), line.from + typed.to) : null;
}

/** A list pasted right after a list's marker brings its own, so the line's marker goes with what the paste replaces. */
export function listPasted(edit: TextEdit, words: string, { lines }: FormatDoc): TextEdit {
    const line = lines.find(each => each.markerTo === edit.from);
    const list = listOf(line);
    return line && list && listOf(parseFormat(words).lines[0]) === list ? { ...edit, from: line.from } : edit;
}

/**
 * Words written in a block of code. A closing fence among them ends the block there: the fence the
 * box closed the block with goes, and what followed in the block follows it as plain lines. A whole
 * block written into one is its code. Null where the words hold no fence.
 */
function writtenInBlock({ text, from, to }: TextEdit, words: string, { lines }: FormatDoc): TextEdit | null {
    const index = lines.findIndex(line => line.to >= from);
    const closing = lines.slice(index).find(line => line.kind === "fence");
    if (!words.includes("`") || lines[index].kind !== "code" || !closing || to >= closing.from) {
        return null;
    }

    const whole = /^```[^`<\n]*\n([\s\S]*)\n```\s*$/.exec(words);
    const isWhole = !!whole && !/^```/m.test(whole[1]);
    const insert = isWhole ? whole[1] : words;
    const end = from + insert.length;
    const block = text.slice(0, from) + insert + text.slice(to, closing.from - 1);
    const fence = /^```[ \t\r]*$/m.exec(block.slice(lines[index].from));
    if (!fence) {
        return isWhole ? caret(block + text.slice(closing.from - 1), end) : null;
    }

    const at = lines[index].from + fence.index;
    const rest = at + fence[0].length + 1;
    const ended = block.slice(0, at) + "```\n";
    return caret(ended + block.slice(rest) + text.slice(closing.to), ended.length + Math.max(0, end - rest));
}

/** Each half of a split mark must parse on its own line. */
function splitItem(text: string, at: number, prefix: string, doc: FormatDoc): TextEdit {
    const left = text.split("").fill("", at);
    const right = text.split("").fill("", 0, at);
    for (const { open, close } of markerPairs(text, doc)) {
        if (open.to <= at && at <= close.from) {
            left[close.from] = text.slice(close.from, close.to);
            right[open.from] = text.slice(open.from, open.to);
            settlePair(left, open, close);
            settlePair(right, open, close);
        }
    }

    const throughPrefix = left.join("") + "\n" + prefix;
    return caret(throughPrefix + right.join(""), throughPrefix.length);
}

type Pair = { open: Span, close: Span };

/**
 * Only marker ranges pair. Stars left as text, even in code or link labels,
 * never participate. The grammar disallows crossing, so inner pairs close first.
 */
export function markerPairs(text: string, { lines, ranges }: FormatDoc): Pair[] {
    const fences = new Set(lines.filter(line => line.kind === "fence").map(line => line.from));
    const pairs: Pair[] = [];
    const stack: Span[] = [];
    for (let i = 0; i < ranges.length; i++) {
        const range = ranges[i];
        if (range.role !== "marker") {
            continue;
        }

        if (fences.has(range.from)) {
            const open = stack.pop();
            if (open) {
                // The two fence lines own the newlines on the code side.
                pairs.push({ open, close: { from: Math.max(open.to, range.from - 1), to: range.to } });
            }
            else {
                stack.push({ from: range.from, to: range.to + 1 });
            }
        }
        else if (text[range.from] === "[") {
            // A label's whole ](address) acts as one closing marker.
            pairs.push({ open: range, close: { from: ranges[i + 2].from, to: ranges[i + 4].to } });
            i += 4;
        }
        else {
            const open = stack[stack.length - 1];
            if (open && text[open.from] === text[range.from]) {
                stack.pop();
                pairs.push({ open, close: range });
            }
            else {
                stack.push(range);
            }
        }
    }

    return pairs;
}

const characterBreaks = typeof Intl.Segmenter === "function" ? new Intl.Segmenter(undefined, { granularity: "grapheme" }) : null;
const wordBreaks = typeof Intl.Segmenter === "function" ? new Intl.Segmenter(undefined, { granularity: "word" }) : null;

function segmentAt(text: string, at: number, byWord: boolean): Span {
    const breaks = byWord ? wordBreaks : characterBreaks;
    const part = breaks?.segment(text).containing?.(at);
    if (part) {
        return { from: part.index, to: part.index + part.segment.length };
    }

    // Older browsers lack Segmenter. Still keep surrogate pairs, accents
    // and joined emoji together, even without language-specific word breaks.
    const pattern = byWord ? /[\p{L}\p{N}\p{M}_]+|[\s\S]/gu : /[\s\S][\p{M}\p{Emoji_Modifier}]*(?:\u200d[\s\S][\p{M}\p{Emoji_Modifier}]*)*/gu;
    let match: RegExpExecArray | null;
    while ((match = pattern.exec(text))) {
        if (pattern.lastIndex > at) {
            return { from: match.index, to: pattern.lastIndex };
        }
    }
    return { from: at, to: at };
}

/** Only a fenced block's opening marker takes the line break after it. */
function isFenced(text: string, { open }: Pair): boolean {
    return text[open.to - 1] === "\n";
}

/**
 * The line break on each side of a fenced block is the block's own: words joined to a fence would
 * make it plain letters. An edit that only reaches such a break from outside leaves it, unless
 * nothing would be left beside the fence.
 */
function besideFences(text: string, { from, to }: Span, pairs: Pair[]): Span {
    for (const { open, close } of pairs.filter(pair => isFenced(text, pair))) {
        if (from === close.to && from < to && to < text.length && text[to] !== "\n") {
            from++;
        }
        if (to === open.from && from < to && from > 0 && text[from - 1] !== "\n") {
            to--;
        }
    }
    return { from, to };
}

/** Word jumps see past hidden markers, without losing their wire offsets. */
export function deleteSpan(edit: TextEdit, kind: DeleteKind, doc: FormatDoc, pairs = markerPairs(edit.text, doc)): Span {
    const { text, from, to } = edit;
    if (from !== to) {
        return edit;
    }

    const line = doc.lines.find(each => each.to >= from)!;
    if (kind === "lineBackward") {
        return { from: line.from === from ? Math.max(0, from - 1) : line.from, to };
    }

    const backward = kind === "backward" || kind === "wordBackward";
    if (!backward && line.to === from && line.markerTo === from) {
        // With no words left on its line, the line's mark is what there is to delete.
        return { from: line.from, to };
    }

    if (kind === "lineForward") {
        return { from, to: line.to === from ? Math.min(text.length, from + 1) : line.to };
    }

    // Entering nested pairs can cross several markers at the same visual stop.
    // A word deletion going out of a pair still crosses its edge like a cut.
    const byWord = kind === "wordBackward" || kind === "wordForward";
    const steps = new Map<number, number>();
    const units = byWord ? text.split("") : null;
    for (const { open, close } of pairs) {
        if (!byWord || backward) {
            steps.set(backward ? close.to : close.from, backward ? close.from : close.to);
        }
        if (!byWord || !backward) {
            steps.set(backward ? open.to : open.from, backward ? open.from : open.to);
        }
        units?.fill(" ", open.from, open.to);
        units?.fill(" ", close.from, close.to);
    }
    let edge = from;
    while (steps.has(edge)) {
        edge = steps.get(edge)!;
    }
    const beside = backward ? edge - 1 : edge;
    let at = beside;
    let source = text;
    if (units) {
        source = units.join("");
        while (at >= 0 && at < source.length && source[at] !== "\n" && isSpace(source[at])) {
            at += backward ? -1 : 1;
        }
    }

    if (at < 0 || at >= source.length || (byWord && source[at] === "\n" && at !== beside)) {
        return backward ? { from: at + 1, to: edge } : { from: edge, to: at };
    }

    const part = segmentAt(source, at, byWord);
    if (byWord) {
        return backward ? { from: part.from, to: edge } : { from: edge, to: part.to };
    }
    return part;
}

/**
 * A cut supplies the same selection as a delete. Keep the original UTF-16
 * indexes until both ends of every affected pair have been accounted for.
 */
export function deleted(edit: TextEdit, kind: DeleteKind, read: Read = parseFormat): TextEdit {
    const { text } = edit;
    const doc = read(text);
    const pairs = markerPairs(text, doc);
    const { from, to } = besideFences(text, deleteSpan(edit, kind, doc, pairs), pairs);
    if (from === to) {
        return edit;
    }

    return removeSpan(text, { from, to }, doc, pairs);
}

function removeSpan(text: string, { from, to }: Span, doc: FormatDoc, pairs: Pair[]): TextEdit {
    const units = text.split("");
    units.fill("", from, to);
    for (const line of doc.lines) {
        if (line.markerTo !== undefined && line.from < to && line.markerTo > from) {
            units.fill("", line.from, line.markerTo);
        }
    }
    for (const range of doc.ranges) {
        if (range.role === "token" && range.from < to && range.to > from) {
            units.fill("", range.from, range.to);
        }
    }

    for (const { open, close } of pairs) {
        if (open.from >= to || close.to <= from) {
            continue;
        }
        if (from < open.to || to > close.from) {
            units.fill("", open.from, open.to);
            units.fill("", close.from, close.to);
        }
        else {
            settlePair(units, open, close);
        }
    }

    return caret(units.join(""), units.slice(0, from).join("").length);
}

export type OpenRun = Span & { marker: string };
export type Change = { insert: string, caret?: number } | { erase: DeleteKind } | { line: true };

/** A newly edited address must open itself. Leave loaded links outside
 * the change alone, even if their original label named another site. */
export function addressLabels(before: TextEdit, edit: TextEdit, run: OpenRun | null): { edit: TextEdit, run: OpenRun | null } {
    const { text } = edit;
    if (!/\[\s*https?:\/\//i.test(text) || text === before.text) {
        return { edit, run };
    }
    let start = 0;
    let end = text.length;
    let prior = before.text.length;
    while (start < before.from && text[start] === before.text[start]) {
        start++;
    }
    while (prior > before.to && end > start && text[end - 1] === before.text[prior - 1]) {
        prior--;
        end--;
    }

    let units: string[] | undefined;
    for (const { open, close } of markerPairs(text, parseFormat(text))) {
        if (text[open.from] !== "[" || close.to <= start || open.from >= end) {
            continue;
        }
        const label = text.slice(open.to, close.from).trim();
        if (!/^https?:\/\/\S+$/i.test(label)) {
            continue;
        }
        const destination = text.slice(close.from + 2, close.to - 1);
        try {
            if (new URL(label).href === new URL(destination).href) {
                continue;
            }
        }
        catch {
            continue;
        }
        units ??= text.split("");
        units.fill("", open.from, open.to);
        units.fill("", close.from, close.to);
    }
    if (!units) {
        return { edit, run };
    }
    const offset = (at: number): number => units.slice(0, at).join("").length;
    return {
        edit: { text: units.join(""), from: offset(edit.from), to: offset(edit.to) },
        run: run && { ...run, from: offset(run.from), to: offset(run.to) }
    };
}

/** All edits share the same boundary decisions, including the words an input method made. */
export function editAtCaret(before: TextEdit, action: Change, doc: FormatDoc, held: OpenRun | null, read: Read = parseFormat): { edit: TextEdit, run: OpenRun | null } {
    const inBlock = "insert" in action ? writtenInBlock(before, action.insert, doc) : null;
    if (inBlock) {
        return { edit: inBlock, run: null };
    }
    const isDeletion = "erase" in action || ("insert" in action && !action.insert && before.from !== before.to);
    // Joining two halves of the same mark is the inverse of splitting
    // it. The keyboard range may include either invisible edge.
    if (isDeletion && before.text.includes("\n")) {
        const span = "erase" in action ? deleteSpan(before, action.erase, doc) : before;
        const lineBreak = before.text.indexOf("\n", span.from);
        if (lineBreak >= span.from && lineBreak < span.to) {
            const marks = markerPairs(before.text, doc);
            const left = marks.find(pair => pair.close.to === lineBreak);
            const right = marks.find(pair => pair.open.from === lineBreak + 1);
            if (left && right && !(held && held.from > right.open.from) && span.from >= left.close.from && span.to <= right.open.to) {
                const marker = before.text.slice(left.close.from, left.close.to);
                if (marker === before.text.slice(right.open.from, right.open.to)) {
                    const text = before.text.slice(0, left.close.from) + before.text.slice(right.open.to);
                    return { edit: caret(text, left.close.from), run: { from: left.open.from, to: right.close.to - 2 * marker.length - 1, marker } };
                }
            }
        }
    }
    // An empty run has no character of its own to erase. Remove its
    // markers before looking for the adjacent letter or line break.
    if (held && (before.from <= held.from || before.to >= held.to
        || ("erase" in action && held.to - held.from === 2 * held.marker.length))) {
        before = resolved(before, held);
        held = null;
        doc = read(before.text);
    }
    const { text } = before;
    const pairs = markerPairs(text, doc);
    let { from, to } = "erase" in action ? deleteSpan(before, action.erase, doc, pairs) : before;
    // A keyboard editing its own copy may delete only part of a marker beside the
    // caret. Take the same character as a key, leaving wider replacements alone.
    if (isDeletion && "insert" in action && (action.caret === from || action.caret === to)) {
        const at = action.caret;
        const span = deleteSpan({ text, from: at, to: at }, at === to ? "backward" : "forward", doc, pairs);
        if (from >= Math.min(span.from, at) && to <= Math.max(span.to, at)) {
            ({ from, to } = span);
        }
    }
    const kept = besideFences(text, { from, to }, pairs);
    if (isDeletion && from !== to && kept.from === kept.to) {
        // The key crosses the block's edge, so the next one deletes what the person sees there.
        const isBackward = "erase" in action ? action.erase.endsWith("ackward") : action.caret !== from;
        const crossed = pairs.find(pair => isFenced(text, pair) && (isBackward ? pair.close.to === from : pair.open.from === to));
        return { edit: caret(text, isBackward ? crossed?.close.from ?? from : crossed?.open.to ?? to), run: null };
    }
    ({ from, to } = kept);
    let insert = "insert" in action ? action.insert : "";
    if ("line" in action) {
        const next = continued(before, read);
        if (next) {
            return { edit: next, run: null };
        }
        insert = "\n";
    }
    if ("erase" in action && from === to) {
        return { edit: before, run: held };
    }
    // Outside a label, skip its address. Outside a fenced block, the next words
    // need their own line. Supply the break with the edit so moving alone changes nothing.
    if (from === to && insert) {
        for (const { open, close } of pairs) {
            if (close.from === from && text[open.from] === "[") {
                from = to = close.to;
                break;
            }
            if (close.to === from && text[close.from] === "\n" && !insert.startsWith("\n")) {
                insert = "\n" + insert;
                break;
            }
        }
    }
    if (held && pairs.some(({ open, close }) => open.from >= held!.from + held!.marker.length && open.to <= from && close.from >= to && text[open.from] !== "[")) {
        // The edit is in a mark inside the run, which is the one to hold from here on.
        before = resolved(before, held);
        return editAtCaret(before, action, read(before.text), null, read);
    }
    const inside = pairs.filter(({ open, close }) => open.to <= from && close.from >= to && !text.slice(open.from, open.to).includes("\n"));
    const pair = inside[0];
    const active = held && held.from < from && held.to > to ? held : pair && text[pair.open.from] !== "["
        ? { from: pair.open.from, to: pair.close.to, marker: text.slice(pair.open.from, pair.open.to) } : null;

    // Split the label or mark, including its full address on both lines.
    // An empty final mark remains open until the next edit or send.
    if (insert.includes("\n") && pair) {
        const open = active?.from ?? pair.open.from;
        const end = active?.to ?? pair.close.to;
        const left = active?.marker ?? "[";
        const right = text.slice(active ? end - left.length : pair.close.from, end);
        const lines = (text.slice(open + left.length, from) + insert + text.slice(to, end - right.length)).split("\n");
        const prefix = text.slice(0, open) + lines.slice(0, -1).map(words => words.trim()
            ? words.replace(/\S(?:.*\S)?/u, value => left + value + right) : words).join("\n") + "\n";
        const last = lines[lines.length - 1];
        const keep = active || last.length;
        const tail = keep ? left + last + right : "";
        const at = prefix.length + (keep ? left.length : 0) + insert.length - insert.lastIndexOf("\n") - 1;
        return {
            edit: caret(prefix + tail + text.slice(end), at),
            run: active && { from: prefix.length, to: prefix.length + tail.length, marker: left }
        };
    }

    // Crossing one edge also removes its partner. A chip goes whole, and nothing beside it does.
    const crossed = pairs.some(({ open, close }) => from < close.to && to > open.from && (from < open.to || to > close.from));
    // A held outer mark cannot keep an empty pair inside it alive.
    if (from !== to && (crossed || !active || (isDeletion && inside.length > 1))) {
        const base = removeSpan(text, { from, to }, doc, pairs);
        return { edit: caret(base.text.slice(0, base.from) + insert + base.text.slice(base.from), base.from + insert.length), run: null };
    }
    for (const range of doc.ranges) {
        if (range.role === "token") {
            from = range.from < from && from < range.to ? range.from : from;
            to = range.from < to && to < range.to ? range.to : to;
        }
    }
    const at = from + insert.length;
    const edit = caret(text.slice(0, from) + insert + text.slice(to), at);
    const run = active && { ...active, to: active.to + at - to };
    return { edit, run };
}
