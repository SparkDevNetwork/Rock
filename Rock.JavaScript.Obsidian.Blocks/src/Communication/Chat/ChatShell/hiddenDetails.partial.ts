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
// Where a video or a sound recording was made, on what phone or camera and by whom, blanked before it is
// sent: everybody in the conversation can download the file, and nothing on screen says it carries
// these. (A photo is drawn again instead, which useAttachments does.) Every other kind of file goes
// exactly as it was picked.
//
// The three kinds, mp4, mov and m4a, are boxes in boxes. One, the index (moov), says what the file is and
// where in it each picture and sound is, by its position. Only the fields named below are written over,
// inside that index and at the same length, so no size and no position changes. The rest of the file is
// slices of the one picked. Other things it may say stay: its title, comments and dates, the program that
// wrote it, XMP, and a place kept as captions or as a track of data beside the picture.
//
// A file is never refused or harmed for this. One built in any way not expected here, or that would take
// more than a small, fixed amount of work, goes as it was picked.

/** Bytes in memory of their own, which a Blob can be made of. */
type Bytes = Uint8Array<ArrayBuffer>;

/** One box: where it starts, where its content does, and where it ends. */
type Box = { type: string, start: number, body: number, end: number };

const cleanedTypes = ["video/mp4", "video/quicktime", "audio/mp4"];

/** The most boxes at the top of a file; and of its index: bytes, tracks, boxes, and numbers read in it. */
const maxTopBoxes = 32;
const maxIndexBytes = 8 * 1024 * 1024;
const maxTracks = 16;
const maxIndexBoxes = 4096;
const maxNumbers = 1_000_000;

/** The place, the make and model, and the author or artist, as a box of their own names them. */
const fieldBoxes = ["\xa9xyz", "loci", "\xa9mak", "\xa9mod", "\xa9mdl", "manu", "modl", "\xa9ART", "aART", "\xa9aut", "auth", "perf"];

/** The same by the names Apple's and Android's cameras write, such as com.apple.quicktime.location.ISO6709. */
const fieldNames = /^(?:com\.apple\.quicktime\.|com\.android\.)?(?:(?:location|camera)(?:[.-].*)?|make|manufacturer|model|author|artist)$/i;

/** Leaves a file as it was picked. */
function leave(why: string): never {
    throw new Error(why);
}

/** Reads one box's header, given that what it is in ends at a position. */
function boxAt(header: DataView, start: number, end: number): Box {
    // a size of 1 means a long one follows, which no file short enough to send needs but some have
    const isLong = header.getUint32(0) === 1;
    const size = isLong ? header.getUint32(8) * 2 ** 32 + header.getUint32(12) : header.getUint32(0) || end - start;
    const body = start + (isLong ? 16 : 8);
    if (start + size < body || start + size > end) {
        leave("a box does not fit");
    }
    return { type: String.fromCharCode(...[4, 5, 6, 7].map(i => header.getUint8(i))), start, body, end: start + size };
}

/** An index as it is read: how much may still be read of it, and the fields found, each to be written over. */
class MovieIndex {
    readonly fields: { start: number, end: number, text: string }[] = [];
    private readonly view: DataView;
    private boxesLeft = maxIndexBoxes;
    private numbersLeft = maxNumbers;

    constructor(readonly bytes: Bytes) {
        this.view = new DataView(bytes.buffer);
    }

    /** A number at a position; every read counts, so no file keeps the page busy. */
    number(at: number): number {
        if (--this.numbersLeft < 0) {
            leave("too much to read");
        }
        return this.view.getUint32(at);
    }

    /** The boxes that fill a stretch of the index, exactly. */
    boxes(from: number, to: number): Box[] {
        const boxes: Box[] = [];
        for (let at = from; at < to; at = boxes[boxes.length - 1].end) {
            // QuickTime may end a list of boxes with four zero bytes
            if (this.number(at) === 0 && to - at === 4) {
                break;
            }
            if (--this.boxesLeft < 0) {
                leave("too many boxes");
            }
            boxes.push(boxAt(new DataView(this.bytes.buffer, at, Math.min(16, to - at)), at, to));
        }
        return boxes;
    }

    /** The one box of a type inside another. */
    only(parent: Box, type: string): Box {
        const found = this.boxes(parent.body, parent.end).filter(box => box.type === type);
        return found.length === 1 ? found[0] : leave(`not one ${type}`);
    }

    /** Finds the fields among what a movie or a track says of itself, in its udta and its meta boxes. */
    findFields(parent: Box): void {
        for (const box of this.boxes(parent.body, parent.end)) {
            if (box.type === "udta") {
                this.boxes(box.body, box.end).filter(field => fieldBoxes.includes(field.type)).forEach(field => {
                    // emptied and named free space: a place of zeros would be one in the ocean
                    this.fields.push({ start: field.start + 4, end: field.start + 8, text: "free" }, { start: field.body, end: field.end, text: "\0" });
                });
                this.findFields(box);
            }
            else if (box.type === "meta") {
                this.findItems(box);
            }
        }
    }

    /** Fields in a list of values, each named by its box or by its number in a list of names. */
    private findItems(meta: Box): void {
        // an MP4 has a version before the boxes, QuickTime has not
        const isBare = this.number(meta.body + 4) === 0x68646c72;
        const parts = this.boxes(meta.body + (isBare ? 0 : 4), meta.end);
        const list = parts.filter(box => box.type === "ilst");
        const keys = parts.filter(box => box.type === "keys");
        if (list.length > 1 || keys.length > 1) {
            leave("two lists");
        }
        const names = keys.length ? this.boxes(keys[0].body + 8, keys[0].end).map(key => String.fromCharCode(...this.bytes.subarray(key.body, Math.min(key.end, key.body + 200)))) : [];
        for (const item of list.length ? this.boxes(list[0].body, list[0].end) : []) {
            const name = keys.length ? names[this.number(item.start + 4) - 1] : undefined;
            if (name === undefined ? !fieldBoxes.includes(item.type) : !fieldNames.test(name)) {
                continue;
            }
            for (const value of this.boxes(item.body, item.end).filter(box => box.type === "data")) {
                // its kind, 1 for text, and its language come before it
                this.fields.push({ start: value.body + 8, end: value.end, text: this.number(value.body) === 1 ? " " : "\0" });
            }
        }
    }

    /** Where each chunk of a track's pictures or sound is in the file. */
    chunksOf(track: Box): { start: number, end: number }[] {
        const table = this.only(this.only(this.only(track, "mdia"), "minf"), "stbl");
        const sizes = this.only(table, "stsz").body;
        const runs = this.only(table, "stsc").body;
        const offsets = this.boxes(table.body, table.end).filter(box => box.type === "stco" || box.type === "co64");
        if (offsets.length !== 1) {
            leave("not one list of positions");
        }

        const at = offsets[0].body;
        const isLong = offsets[0].type === "co64";
        const sameSize = this.number(sizes + 4);
        const sampleCount = this.number(sizes + 8);
        const runCount = this.number(runs + 4);
        const chunkCount = this.number(at + 4);
        if (at + 8 + chunkCount * (isLong ? 8 : 4) > offsets[0].end || (chunkCount > 0 && runCount === 0)) {
            leave("a list that says it is longer than it is");
        }
        const chunks: { start: number, end: number }[] = [];
        let sample = 0;
        let run = 0;
        for (let chunk = 0; chunk < chunkCount; chunk++) {
            // a run holds from its first chunk, counted from one, to the next run's
            while (run + 1 < runCount && this.number(runs + 8 + (run + 1) * 12) <= chunk + 1) {
                run++;
            }
            const start = isLong ? this.number(at + 8 + chunk * 8) * 2 ** 32 + this.number(at + 12 + chunk * 8) : this.number(at + 8 + chunk * 4);
            const after = Math.min(sampleCount, sample + this.number(runs + 12 + run * 12));
            let end = start + sameSize * (after - sample);
            for (; sameSize === 0 && sample < after; sample++) {
                end += this.number(sizes + 12 + sample * 4);
            }
            sample = after;
            chunks.push({ start, end });
        }
        return chunks;
    }
}

/** The movie with its fields written over, or the movie itself where it has none. */
async function cleanMovie(file: Blob): Promise<Blob> {
    let place: Box | null = null;
    let count = 0;
    for (let at = 0; at < file.size;) {
        const header = await file.slice(at, at + 16).arrayBuffer();
        const box = boxAt(new DataView(header), at, file.size);
        at = box.end;
        // pictures of a movie in fragments are not listed in its index, so what they are is not known here
        if (++count > maxTopBoxes || box.type === "moof" || (box.type === "moov" && place)) {
            leave("not a movie with one index");
        }
        place = box.type === "moov" ? box : place;
    }
    if (!place || place.end - place.start > maxIndexBytes) {
        return leave("no index, or a very long one");
    }

    const { start, end } = place;
    const index = new MovieIndex(new Uint8Array(await file.slice(start, end).arrayBuffer()));
    const root: Box = { type: "moov", start: 0, body: place.body - start, end: end - start };
    const parts = index.boxes(root.body, root.end);
    const tracks = parts.filter(box => box.type === "trak");
    if (tracks.length === 0 || tracks.length > maxTracks || parts.some(box => box.type === "mvex")) {
        leave("too many tracks, or none");
    }

    [root, ...tracks].forEach(box => index.findFields(box));
    if (index.fields.length === 0) {
        return file;
    }

    // Only the index is written to, so it is enough that no picture or sound is said to be in it.
    if (tracks.some(track => index.chunksOf(track).some(chunk => chunk.start < end && chunk.end > start))) {
        leave("pictures inside the index");
    }

    for (const { start: from, end: to, text } of index.fields) {
        for (let at = from; at < to; at++) {
            index.bytes[at] = text.charCodeAt((at - from) % text.length);
        }
    }
    return new Blob([file.slice(0, start), index.bytes, file.slice(end)], { type: file.type });
}

/**
 * A video or a sound recording without the fields that name its place, its phone or camera and its
 * author; or the file itself where it has none, is of another kind, or is not built as expected.
 *
 * @param file The file as picked.
 * @param type The type it is declared as.
 *
 * @returns The file to send, always as long as the one picked.
 */
export async function withoutHiddenDetails(file: Blob, type: string): Promise<Blob> {
    if (!cleanedTypes.includes(type)) {
        return file;
    }
    try {
        const cleaned = await cleanMovie(file);
        return cleaned.size === file.size ? cleaned : file;
    }
    catch {
        return file;
    }
}
