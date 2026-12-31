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
// What a file says about whoever made it, taken out before it is sent: where a video or a recording
// was made and on what phone, and who wrote a document. Everybody in the conversation can download
// the file, and nothing on screen says it carries these. (A photo is drawn again instead, which
// useAttachments does.)
//
// Nothing is encoded again. A video, a recording and a PDF are full of positions counted in bytes, so
// what goes is written over at the same length and every position stays true. The rest of the file is
// passed on as slices of the one picked, never copied into memory where the format allows it.
//
// A file is never refused or harmed for this. One that is signed or encrypted, or that does not read
// exactly as its type says, goes as it was picked.

/** Bytes in memory of their own, which a Blob can be made of. */
type Bytes = Uint8Array<ArrayBuffer>;

/** Bytes to write over a file's own, from a position on. */
type Patch = { start: number, bytes: Bytes };

/** One box of an MP4 or QuickTime file: where it starts, where its content does, and where it ends. */
type Box = { type: string, start: number, body: number, end: number };

const space = 0x20;

/** Bytes as text, a character for each, so a position in the text is one in the bytes. */
function textOf(bytes: Bytes): string {
    return new TextDecoder("latin1").decode(bytes);
}

/** Leaves a file as it was picked: it is not one these rules can change without harm. */
function leave(why: string): never {
    throw new Error(why);
}

async function read(file: Blob, start = 0, end = file.size): Promise<Bytes> {
    return new Uint8Array(await file.slice(start, end).arrayBuffer());
}

/** Every match of a pattern in a text, which must be a global one. */
function matchesOf(text: string, pattern: RegExp): RegExpExecArray[] {
    const matches: RegExpExecArray[] = [];
    for (let match = pattern.exec(text); match; match = pattern.exec(text)) {
        matches.push(match);
    }
    return matches;
}

function viewOf(bytes: Bytes): DataView {
    return new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
}

/** The file with patches written over it, which must not overlap; the bytes between are slices of the original. */
function patched(file: Blob, patches: Patch[]): Blob {
    const parts: BlobPart[] = [];
    let at = 0;
    for (const patch of patches.sort((a, b) => a.start - b.start)) {
        if (patch.start < at || patch.start + patch.bytes.length > file.size) {
            leave("patches overlap");
        }
        parts.push(file.slice(at, patch.start), patch.bytes);
        at = patch.start + patch.bytes.length;
    }
    parts.push(file.slice(at));
    return new Blob(parts, { type: file.type });
}

// #region Videos and recordings (mp4, mov, m4a)

/** The boxes at the top of a file that play it. Any other, such as a camera's own, is emptied. */
const playedBoxes = ["ftyp", "moov", "mdat", "moof", "mfra", "sidx", "styp", "ssix", "prft", "emsg", "wide", "pdin", "pnot", "PICT"];

/** The boxes of the index that play the file. The others hold the place, the phone, names and dates. */
const indexBoxes = ["mvhd", "trak", "mvex", "iods", "pssh", "ctab", "clip", "prfl", "rmra"];

/** A track's own box saying the picture is a sphere, which a player needs; its other uuid boxes are private. */
const sphereId = "255,204,130,99,248,85,74,147";

/** Reads one box's header, given the file or box it is in ends at a position. */
function boxAt(header: DataView, start: number, end: number): Box {
    if (header.byteLength < 8) {
        leave("a box is cut short");
    }
    const short = header.getUint32(0);
    const isLong = short === 1;
    if (isLong && header.byteLength < 16) {
        leave("a box is cut short");
    }
    const size = isLong ? header.getUint32(8) * 2 ** 32 + header.getUint32(12) : short || end - start;
    const body = start + (isLong ? 16 : 8);
    if (start + size < body || start + size > end) {
        leave("a box runs past its end");
    }
    return { type: String.fromCharCode(...[4, 5, 6, 7].map(i => header.getUint8(i))), start, body, end: start + size };
}

/** The boxes that fill a stretch of bytes, or the whole of a box. */
function boxesIn(bytes: Bytes, from: number, to: number): Box[] {
    const boxes: Box[] = [];
    let at = from;
    while (at < to) {
        // QuickTime may end a list of boxes with four zero bytes
        if (to - at === 4 && viewOf(bytes).getUint32(at) === 0) {
            break;
        }
        const box = boxAt(viewOf(bytes.subarray(at, Math.min(at + 16, to))), at, to);
        boxes.push(box);
        at = box.end;
    }
    return boxes;
}

/** Makes a box one that players skip, of the same length and with nothing in it. */
function empty(bytes: Bytes, box: Box): void {
    bytes.set([0x66, 0x72, 0x65, 0x65], box.start + 4);
    bytes.fill(0, box.body, box.end);
}

/** Clears when a movie, a track or its media was made and changed, which open its header. */
function clearTimes(bytes: Bytes, header: Box): void {
    const length = bytes[header.body] === 1 ? 16 : 8;
    bytes.fill(0, header.body + 4, header.body + 4 + length);
}

/** Where a track's samples are in the file, a stretch for each chunk, read from its sample tables. */
function chunksOf(bytes: Bytes, table: Box[]): { start: number, end: number }[] {
    const view = viewOf(bytes);
    const find = (type: string): Box | undefined => table.find(box => box.type === type);
    const sizes = find("stsz");
    const runs = find("stsc");
    const offsets = find("stco") ?? find("co64");
    if (!sizes || !runs || !offsets) {
        return leave("a track has no sample tables");
    }

    const sameSize = view.getUint32(sizes.body + 4);
    const sampleCount = view.getUint32(sizes.body + 8);
    const runCount = view.getUint32(runs.body + 4);
    const chunkCount = view.getUint32(offsets.body + 4);
    const chunks: { start: number, end: number }[] = [];
    let sample = 0;
    let run = 0;
    for (let chunk = 0; chunk < chunkCount && sample < sampleCount; chunk++) {
        // a run holds from its first chunk, counted from one, to the next run's
        while (run + 1 < runCount && view.getUint32(runs.body + 8 + (run + 1) * 12) <= chunk + 1) {
            run++;
        }
        const start = offsets.type === "stco"
            ? view.getUint32(offsets.body + 8 + chunk * 4)
            : view.getUint32(offsets.body + 8 + chunk * 8) * 2 ** 32 + view.getUint32(offsets.body + 12 + chunk * 8);
        const after = Math.min(sampleCount, sample + view.getUint32(runs.body + 12 + run * 12));
        let end = start + sameSize * (after - sample);
        for (; sameSize === 0 && sample < after; sample++) {
            end += view.getUint32(sizes.body + 12 + sample * 4);
        }
        sample = after;
        chunks.push({ start, end });
    }
    return chunks;
}

/**
 * Takes a video's or a recording's place, phone, names and dates out. Some cameras also keep a track
 * of data beside the picture, with the place second by second, which no player shows: its bytes are
 * cleared and the track goes.
 */
async function cleanMovie(file: Blob): Promise<Blob> {
    const patches: Patch[] = [];
    const media: Box[] = [];
    let index: Box | null = null;

    for (let at = 0; at < file.size;) {
        const header = await read(file, at, at + 16);
        const box = boxAt(viewOf(header), at, file.size);
        at = box.end;
        if (box.type === "moov") {
            index = index ? leave("two indexes") : box;
        }
        else if (box.type === "mdat") {
            media.push(box);
        }
        else if (!playedBoxes.includes(box.type)) {
            const bytes = new Uint8Array(box.end - box.start);
            bytes.set(header.subarray(0, box.body - box.start));
            empty(bytes, { ...box, start: 0, body: box.body - box.start, end: bytes.length });
            patches.push({ start: box.start, bytes });
        }
    }
    if (!index || media.length === 0) {
        return leave("not a whole movie");
    }

    const bytes = await read(file, index.start, index.end);
    const inside = (box: Box): Box[] => boxesIn(bytes, box.body, box.end);
    const only = (boxes: Box[], type: string): Box => boxes.find(box => box.type === type) ?? leave(`no ${type}`);
    const top = boxesIn(bytes, index.body - index.start, bytes.length);
    clearTimes(bytes, only(top, "mvhd"));
    top.filter(box => !indexBoxes.includes(box.type)).forEach(box => empty(bytes, box));

    // a movie written in fragments names its tracks in each, so there a track of data has to stay
    const isFragmented = top.some(box => box.type === "mvex");
    for (const track of top.filter(box => box.type === "trak")) {
        const parts = inside(track);
        const mediaParts = inside(only(parts, "mdia"));
        const handler = only(mediaParts, "hdlr");
        if (textOf(bytes.subarray(handler.body + 8, handler.body + 12)) === "meta" && !isFragmented) {
            const chunks = chunksOf(bytes, inside(only(inside(only(mediaParts, "minf")), "stbl")));
            for (const chunk of chunks.filter(chunk => chunk.end > chunk.start)) {
                if (!media.some(box => chunk.start >= box.body && chunk.end <= box.end)) {
                    leave("a sample is outside the media");
                }
                patches.push({ start: chunk.start, bytes: new Uint8Array(chunk.end - chunk.start) });
            }
            empty(bytes, track);
            continue;
        }

        clearTimes(bytes, only(parts, "tkhd"));
        clearTimes(bytes, only(mediaParts, "mdhd"));
        for (const box of parts) {
            const isPrivate = box.type === "uuid"
                && bytes.subarray(box.body, box.body + 8).join() !== sphereId;
            if (isPrivate || box.type === "udta" || box.type === "meta") {
                empty(bytes, box);
            }
        }
    }

    patches.push({ start: index.start, bytes });
    return patched(file, patches);
}

// #endregion Videos and recordings

// #region Sound (mp3)

/** Cuts an MP3's tags off, before its sound and after it; the sound itself says nothing about anybody. */
async function cleanSound(file: Blob): Promise<Blob> {
    let start = 0;
    for (;;) {
        const head = await read(file, start, start + 10);
        if (textOf(head.subarray(0, 3)) !== "ID3" || head.length < 10) {
            break;
        }
        const size = head[6] * 2 ** 21 + head[7] * 2 ** 14 + head[8] * 2 ** 7 + head[9];
        start += 10 + size + (head[5] & 0x10 ? 10 : 0);
    }

    let end = file.size;
    for (;;) {
        const tail = await read(file, Math.max(start, end - 227), end);
        const text = textOf(tail);
        const ape = tail.length - 32;
        const words = /(\d{6})LYRICS200$/.exec(text);
        let length = 0;
        if (text.length === 227 && text.startsWith("TAG+")) {
            length = 227;
        }
        else if (tail.length >= 128 && text.startsWith("TAG", text.length - 128)) {
            length = 128;
        }
        else if (ape >= 0 && text.startsWith("APETAGEX", ape)) {
            const view = viewOf(tail);
            length = view.getUint32(ape + 12, true) + (tail[ape + 23] & 0x80 ? 32 : 0);
        }
        else if (words) {
            length = Number(words[1]) + 15;
        }
        if (length === 0) {
            break;
        }
        end -= length;
    }

    // Only where sound is what is left: a frame opens with eleven bits set, after any padding.
    const opening = await read(file, start, Math.min(start + 4096, end));
    const first = opening.findIndex(byte => byte !== 0);
    if (first < 0 || opening[first] !== 0xff || (opening[first + 1] & 0xe0) !== 0xe0) {
        leave("no sound where the tags end");
    }
    return start === 0 && end === file.size ? file : file.slice(start, end, file.type);
}

// #endregion Sound

// #region PDF

/** The position after a PDF string, `(like this)` with its own brackets and escapes, or `<6869>`. */
function stringEnd(text: string, start: number): number {
    if (text[start] === "<") {
        const close = text.indexOf(">", start);
        return close < 0 ? leave("a string without an end") : close + 1;
    }
    let depth = 0;
    for (let at = start; at < text.length; at++) {
        if (text[at] === "\\") {
            at++;
        }
        else if (text[at] === "(") {
            depth++;
        }
        else if (text[at] === ")" && --depth === 0) {
            return at + 1;
        }
    }
    return leave("a string without an end");
}

/** The position after a PDF dictionary, `<< ... >>`. */
function dictionaryEnd(text: string, start: number): number {
    let depth = 0;
    for (let at = start; at < text.length;) {
        const two = text.slice(at, at + 2);
        if (two === "<<" || two === ">>") {
            depth += two === "<<" ? 1 : -1;
            at += 2;
            if (depth === 0) {
                return at;
            }
        }
        else if (text[at] === "(" || text[at] === "<") {
            at = stringEnd(text, at);
        }
        else {
            at++;
        }
    }
    return leave("a dictionary without an end");
}

/**
 * Writes spaces over what a PDF says about itself: its information dictionary, the same again as
 * XMP, and what a camera wrote into the photos placed in it. What stands in a compressed part of the
 * file is not seen and stays.
 */
async function cleanPdf(file: Blob): Promise<Blob> {
    const bytes = await read(file);
    const text = textOf(bytes);
    if (!text.slice(0, 1024).includes("%PDF-") || /\/(ByteRange|Encrypt)\b/.test(text)) {
        leave("not a PDF, or one signed or encrypted");
    }

    // Where each object's value starts; an edited PDF holds one for each time it was saved. The counts
    // are bounded so that a long run of digits in the page is read once, not from each of its digits.
    const objects = new Map<string, number[]>();
    for (const found of matchesOf(text, /(\d{1,10})\s{1,9}(\d{1,5})\s{1,9}obj\s*/g)) {
        const id = `${Number(found[1])} ${Number(found[2])}`;
        objects.set(id, [...objects.get(id) ?? [], found.index + found[0].length]);
    }
    const valuesOf = (reference: RegExpExecArray): number[] => objects.get(`${Number(reference[1])} ${Number(reference[2])}`) ?? [];

    for (const info of matchesOf(text, /\/Info\s+(\d{1,10})\s{1,9}(\d{1,5})\s{1,9}R\b/g)) {
        for (const start of valuesOf(info).filter(start => text.startsWith("<<", start))) {
            const end = dictionaryEnd(text, start);
            // a number used again names something else, which says its type
            if (/\/Type\b/.test(text.slice(start, end))) {
                continue;
            }
            for (const value of matchesOf(text.slice(start, end), /(\d{1,10})\s{1,9}(\d{1,5})\s{1,9}R\b/g)) {
                // macOS keeps each value as an object of its own
                for (const at of valuesOf(value).filter(at => text[at] === "(" || (text[at] === "<" && text[at + 1] !== "<"))) {
                    bytes.fill(space, at + 1, stringEnd(text, at) - 1);
                }
            }
            bytes.fill(space, start + 2, end - 2);
        }
    }

    for (const packet of matchesOf(text, /<(x:x[am]pmeta|rdf:RDF)\b[^>]*>([^]*?)<\/\1>/g)) {
        const end = packet.index + packet[0].length - packet[1].length - 3;
        bytes.fill(space, end - packet[2].length, end);
    }

    for (const photo of matchesOf(text, /\xff\xe1[^]{2}Exif\0\0/g)) {
        const start = photo.index;
        bytes.fill(0, start + 10, Math.min(bytes.length, start + 2 + viewOf(bytes).getUint16(start + 2)));
    }

    return new Blob([bytes], { type: file.type });
}

// #endregion PDF

// #region Office documents (docx, xlsx, pptx)

/** Who made a document and who changed it last, and their company and manager, each an element of its own. */
const namedElements = /(<((?:\w+:)?(?:creator|lastModifiedBy|Company|Manager))(?:\s[^>]*)?>)[^<]+(<\/\2>)/g;

/** A Word page that prints one of those, in a field or in a box bound to it: without the name it would change. */
const printedNames = /(?:instrText[^>]*>|instr=")\s*(?:AUTHOR|LASTSAVEDBY|DOCPROPERTY|INFO)\b|dataBinding[^>]*(?:creator|lastModifiedBy|Company|Manager)\[/i;

/** One file of a zip: where its entry in the directory is, and where its own bytes start and end. */
type ZipEntry = { name: string, entry: number, start: number, end: number };

/** The checksum a zip keeps of each of its files. */
function crc32(bytes: Bytes): number {
    let crc = ~0;
    for (const byte of bytes) {
        crc ^= byte;
        for (let bit = 0; bit < 8; bit++) {
            crc = crc & 1 ? (crc >>> 1) ^ 0xedb88320 : crc >>> 1;
        }
    }
    return ~crc >>> 0;
}

/**
 * Takes the names out of an Office document's properties. It is a zip, whose other files are copied
 * as they are; the two that hold the names are written again, not compressed, and the directory at
 * the end is moved to match.
 */
async function cleanOffice(file: Blob): Promise<Blob> {
    const bytes = await read(file);
    const view = viewOf(bytes);
    const tail = textOf(bytes.subarray(-65557)).lastIndexOf("PK\x05\x06");
    const last = Math.max(0, bytes.length - 65557) + tail;
    if (tail < 0 || last + 22 + view.getUint16(last + 20, true) !== bytes.length) {
        return leave("not a zip");
    }
    const count = view.getUint16(last + 10, true);
    const directory = view.getUint32(last + 16, true);
    if (view.getUint16(last + 4, true) !== 0 || count === 0xffff || directory + view.getUint32(last + 12, true) !== last) {
        return leave("a zip in parts, or a long one");
    }

    const entries: ZipEntry[] = [];
    for (let at = directory; at < last;) {
        if (view.getUint32(at, true) !== 0x02014b50 || view.getUint16(at + 8, true) & 1) {
            leave("not a plain zip entry");
        }
        const nameLength = view.getUint16(at + 28, true);
        entries.push({ name: textOf(bytes.subarray(at + 46, at + 46 + nameLength)), entry: at, start: view.getUint32(at + 42, true), end: 0 });
        at += 46 + nameLength + view.getUint16(at + 30, true) + view.getUint16(at + 32, true);
    }
    entries.sort((a, b) => a.start - b.start);
    entries.forEach((entry, i) => entry.end = entries[i + 1]?.start ?? directory);
    if (entries.length !== count || entries.some(entry => entry.name.startsWith("_xmlsignatures/") || view.getUint32(entry.start, true) !== 0x04034b50)) {
        leave("signed, or not a plain zip");
    }

    const contentOf = async ({ entry, start }: ZipEntry): Promise<string> => {
        const from = start + 30 + view.getUint16(start + 26, true) + view.getUint16(start + 28, true);
        const stored = new Blob([bytes.subarray(from, from + view.getUint32(entry + 20, true))]);
        const method = view.getUint16(entry + 10, true);
        return method === 0 ? new TextDecoder().decode(await read(stored))
            : method === 8 ? new Response(stored.stream().pipeThrough(new DecompressionStream("deflate-raw"))).text()
                : leave("compressed another way");
    };
    for (const page of entries.filter(entry => /^word\/[^/]+\.xml$/.test(entry.name))) {
        if (printedNames.test(await contentOf(page))) {
            leave("the page prints a name");
        }
    }

    const head = bytes.slice(directory);
    const headView = viewOf(head);
    const parts: BlobPart[] = [];
    let moved = 0;
    for (const one of entries) {
        const at = one.entry - directory;
        headView.setUint32(at + 42, one.start + moved, true);
        const text = one.name === "docProps/core.xml" || one.name === "docProps/app.xml" ? await contentOf(one) : "";
        // emptied, not taken out: macOS does not open a workbook whose creator is missing
        const kept = text.replace(namedElements, "$1$3");
        if (kept === text) {
            parts.push(file.slice(one.start, one.end));
            continue;
        }

        const content = new TextEncoder().encode(kept);
        // its length and checksum follow no longer, they stand in its header
        headView.setUint16(at + 8, view.getUint16(one.entry + 8, true) & ~8, true);
        headView.setUint16(at + 10, 0, true);
        headView.setUint32(at + 16, crc32(content), true);
        headView.setUint32(at + 20, content.length, true);
        headView.setUint32(at + 24, content.length, true);

        // a file's own header repeats 26 bytes of its entry, then its name
        const nameLength = view.getUint16(one.start + 26, true);
        const header = bytes.slice(one.start, one.start + 30 + nameLength);
        header.set(head.subarray(at + 6, at + 30), 4);
        viewOf(header).setUint16(28, 0, true);
        parts.push(header, content);
        moved += header.length + content.length - (one.end - one.start);
    }
    headView.setUint32(last - directory + 16, directory + moved, true);

    return new Blob([...parts, head], { type: file.type });
}

// #endregion Office documents

/* eslint-disable @typescript-eslint/naming-convention */
const cleaners: Record<string, (file: Blob) => Promise<Blob>> = {
    "video/mp4": cleanMovie,
    "video/quicktime": cleanMovie,
    "audio/mp4": cleanMovie,
    "audio/mpeg": cleanSound,
    "application/pdf": cleanPdf,
    "application/vnd.openxmlformats-officedocument.wordprocessingml.document": cleanOffice,
    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet": cleanOffice,
    "application/vnd.openxmlformats-officedocument.presentationml.presentation": cleanOffice
};
/* eslint-enable @typescript-eslint/naming-convention */

/**
 * A file without what it says about who made it and where, or the file itself where its type holds
 * nothing of the kind or it cannot be changed without harm.
 *
 * @param file The file as picked.
 * @param type The type it is declared as.
 *
 * @returns The file to send.
 */
export async function withoutHiddenDetails(file: Blob, type: string): Promise<Blob> {
    try {
        return await cleaners[type]?.(file) ?? file;
    }
    catch {
        return file;
    }
}
