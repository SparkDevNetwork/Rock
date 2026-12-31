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
// What a file says about who made it and where goes before it is uploaded, and nothing else in it
// changes: every byte that plays, prints or counts stays where it was. A file that is signed, or that
// does not read as its type says, goes exactly as picked. The files here are written byte by byte, in
// the shape each program writes them; that a real one still opens is the browser test's to prove.
//
// A browser reads a file's bytes and undoes a zip's compression; jsdom does neither, so Node's own
// classes stand in, which follow the same standards.
import { runInThisContext } from "vm";
import { deflateRawSync } from "zlib";
import { createAttachments } from "../../../../src/Communication/Chat/ChatShell/composables/useAttachments.partial";
import { withoutHiddenDetails } from "../../../../src/Communication/Chat/ChatShell/hiddenDetails.partial";
import { harness } from "./attachmentFakes";

Object.assign(globalThis, runInThisContext("({ Blob, Response, TextDecoder, TextEncoder, DecompressionStream })"));

const docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

/** The file as the shell would send it, a character for each byte. */
async function sent(content: Buffer | string, type: string): Promise<string> {
    const file = new Blob([typeof content === "string" ? Buffer.from(content, "latin1") : content], { type });
    const clean = await withoutHiddenDetails(file, type);
    expect(clean.type).toBe(type);
    return Buffer.from(await clean.arrayBuffer()).toString("latin1");
}

// #region Movies

const word = (value: number): Buffer => {
    const bytes = Buffer.alloc(4);
    bytes.writeUInt32BE(value);
    return bytes;
};

function box(type: string, ...content: Array<Buffer | string>): Buffer {
    const body = Buffer.concat(content.map(part => typeof part === "string" ? Buffer.from(part, "latin1") : part));
    return Buffer.concat([word(body.length + 8), Buffer.from(type, "latin1"), body]);
}

/** A header holding when its subject was made and changed, then the rest of it. */
const timed = (type: string, rest: string): Buffer => box(type, word(0), "MADEEDIT", rest);

/** A track of a kind whose samples, one to a chunk, are at the offsets given. */
function track(handler: string, sizes: number[], offsets: number[], ...extra: Buffer[]): Buffer {
    return box("trak", timed("tkhd", "track"), ...extra, box("mdia", timed("mdhd", "media"), box("hdlr", word(0), word(0), handler, "name"), box("minf", box("stbl",
        box("stsz", word(0), word(0), word(sizes.length), ...sizes.map(word)),
        box("stsc", word(0), word(1), word(1), word(1), word(1)),
        box("stco", word(0), word(offsets.length), ...offsets.map(word))))));
}

/** A phone's video: pictures and places in turn in the media, then the index. */
function movie(...extra: Buffer[]): Buffer {
    const start = box("ftyp", "qt  ");
    const at = start.length + 8;
    return Buffer.concat([start, box("mdat", "picture1", "+12.34", "picture2", "+56.78"), box("uuid", "0123456789abcdef", "place in XMP"), box("moov",
        timed("mvhd", "movie"),
        track("vide", [8, 8], [at, at + 14], box("udta", "OrchardLens"), box("uuid", Buffer.from("ffcc8263f8554a93", "hex"), "a sphere"), box("uuid", "0123456789abcdef", "secret")),
        track("meta", [6, 6], [at + 8, at + 22]),
        box("meta", "OrchardPhone"),
        box("udta", box("\xa9xyz", "+12.3400+056.7800/")),
        ...extra)]);
}

describe("a video or a recording", () => {
    test.each(["video/mp4", "video/quicktime", "audio/mp4"])("%s: loses the place, the phone, the times and the track of places, and every other byte stays where it was", async type => {
        const before = movie().toString("latin1");
        const after = await sent(movie(), type);

        expect(after).toHaveLength(before.length);
        for (const secret of ["12.34", "56.78", "Orchard", "secret", "XMP", "MADE", "EDIT"]) {
            expect(before).toContain(secret);
            expect(after).not.toContain(secret);
        }
        for (const kept of ["picture1", "picture2", "movie", "vide", "media", "a sphere"]) {
            expect(after.indexOf(kept)).toBe(before.indexOf(kept));
        }
        // the track of places is gone, not left empty for a player to trip on
        expect(before.split("trak")).toHaveLength(3);
        expect(after.split("trak")).toHaveLength(2);
        expect(after).not.toContain("udta");
    });

    test("one written in fragments keeps its tracks, which each fragment names", async () => {
        const after = await sent(movie(box("mvex", "fragments")), "video/mp4");

        expect(after.split("trak")).toHaveLength(3);
        expect(after).not.toContain("Orchard");
    });

    test.each([
        ["cut short", movie().subarray(0, -5)],
        ["with something after its last box", Buffer.concat([movie(), Buffer.from("trailer!!")])],
        ["with a place said to be outside the media", Buffer.concat([box("ftyp", "qt  "), box("mdat", "picture1"), box("moov", timed("mvhd", ""), track("meta", [6], [4]))])],
        ["that is no video", Buffer.from("not a video at all")]
    ])("one %s goes as it is", async (_, content) => {
        expect(await sent(content, "video/mp4")).toBe(content.toString("latin1"));
    });
});

// #endregion Movies

describe("an MP3", () => {
    const sound = "\xff\xfb\x90\x00the sound itself";
    const front = `ID3\x04\x00\x00\x00\x00\x01\x00${"Ada Example".padEnd(128, "\0")}`;
    const back = `TAG${"Ada Example".padEnd(125, "\0")}`;
    const ape = `Ada Example APE     APETAGEX\xd0\x07\0\0\x34\0\0\0\x01\0\0\0\0\0\0\0${"\0".repeat(8)}`;

    test("loses its tags before and after the sound", async () => {
        expect(await sent(front + front + sound + ape + back, "audio/mpeg")).toBe(sound);
    });

    test("with no tags, or with no sound where they end, goes as it is", async () => {
        expect(await sent(sound, "audio/mpeg")).toBe(sound);
        expect(await sent(`${front}something else`, "audio/mpeg")).toBe(`${front}something else`);
    });
});

describe("a PDF", () => {
    const page = "1 0 obj <</Type /Catalog /Pages 2 0 R /Metadata 5 0 R>> endobj\n2 0 obj (Ada on the page) endobj\n";
    const end = "trailer <</Root 1 0 R /Info 4 0 R>>\n%%EOF";
    const pdf = (info: string, more = ""): string => `%PDF-1.7\n${page}4 0 obj ${info} endobj\n${more}${end}`;

    test("loses its author, its dates and the same as XMP, at the same length", async () => {
        const before = pdf("<</Author (Ada \\) (of) Example) /Title <41646120> /CreationDate (D:2026)>>",
            "5 0 obj <</Type /Metadata>> stream\n<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><dc:creator>Ada Example</dc:creator></x:xmpmeta>\nendstream endobj\n");
        const after = await sent(before, "application/pdf");

        expect(after).toHaveLength(before.length);
        expect(after).not.toMatch(/Ada .*Example|41646120|2026|creator/);
        expect(after).toContain(page);
        expect(after).toMatch(/4 0 obj << +>> endobj/);
        expect(after).toMatch(/<x:xmpmeta xmlns:x="adobe:ns:meta\/"> +<\/x:xmpmeta>\nendstream/);
        expect(after.indexOf("trailer")).toBe(before.indexOf("trailer"));
    });

    test("loses values kept as objects of their own, those of an earlier save, and what a camera wrote in its photos", async () => {
        const photo = "\xff\xd8\xff\xe1\x00\x14Exif\0\0+12.34+56.78\xff\xdbpicture";
        const before = pdf("<</Author 6 0 R>>", `6 0 obj (Ada Example) endobj\n4 0 obj <</Author (Ada Before)>> endobj\n7 0 obj <<>> stream\n${photo}\nendstream\n`);
        const after = await sent(before, "application/pdf");

        expect(after).toHaveLength(before.length);
        expect(after).not.toMatch(/Ada Example|Ada Before|12\.34|56\.78/);
        expect(after).toContain("\xff\xdbpicture");
    });

    test.each([
        ["signed", pdf("<</Author (Ada)>>", "8 0 obj <</Type /Sig /ByteRange [0 10 20 30]>> endobj\n")],
        ["encrypted", pdf("<</Author (Ada)>>").replace("/Root", "/Encrypt 9 0 R /Root")],
        ["whose number for them names a page now", pdf("<</Type /Page /Title (Ada)>>")],
        ["cut short", "%PDF-1.7\n4 0 obj <</Author (Ada"]
    ])("one %s goes as it is", async (_, content) => {
        expect(await sent(content, "application/pdf")).toBe(content);
    });
});

describe("an Office document", () => {
    const core = "<cp:coreProperties><dc:title>Minutes</dc:title><dc:creator>Ada Example</dc:creator><cp:lastModifiedBy>Ben Example</cp:lastModifiedBy></cp:coreProperties>";
    const app = "<Properties><Company>Orchard Place</Company><Pages>1</Pages></Properties>";
    type Entries = Record<string, string>;

    /** A zip as Word writes one, or as a program that streams does, with sizes after each file. */
    function zip(entries: Entries, isStreamed = false): Buffer {
        const files: Buffer[] = [];
        const directory: Buffer[] = [];
        let at = 0;
        for (const [name, text] of Object.entries(entries)) {
            const data = deflateRawSync(Buffer.from(text));
            const shared = Buffer.alloc(26);
            shared.writeUInt16LE(20, 0);
            shared.writeUInt16LE(isStreamed ? 8 : 0, 2);
            shared.writeUInt16LE(8, 4);
            shared.writeUInt32LE(isStreamed ? 0 : data.length, 14);
            shared.writeUInt32LE(isStreamed ? 0 : text.length, 18);
            shared.writeUInt16LE(name.length, 22);
            const file = Buffer.concat([Buffer.from("PK\x03\x04"), shared, Buffer.from(name), data, Buffer.alloc(isStreamed ? 16 : 0, "d")]);
            shared.writeUInt32LE(data.length, 14);
            shared.writeUInt32LE(text.length, 18);
            const place = Buffer.alloc(14);
            place.writeUInt32LE(at, 10);
            directory.push(Buffer.from("PK\x01\x02\x14\x00", "latin1"), shared, place, Buffer.from(name));
            files.push(file);
            at += file.length;
        }
        const size = Buffer.concat(directory).length;
        const end = Buffer.alloc(18);
        end.writeUInt16LE(files.length, 4);
        end.writeUInt16LE(files.length, 6);
        end.writeUInt32LE(size, 8);
        end.writeUInt32LE(at, 12);
        return Buffer.concat([...files, ...directory, Buffer.from("PK\x05\x06"), end]);
    }

    test.each([["as Word writes one", false], ["written in one pass", true]])("%s: loses who made it and their company, keeps its title, and its other files are copied as they are", async (_, isStreamed) => {
        const body = "<w:document>Hello from Ada Example</w:document>";
        const before = zip({ "docProps/core.xml": core, "docProps/app.xml": app, "word/document.xml": body }, isStreamed);
        const after = Buffer.from(await sent(before, docx), "latin1");
        const text = after.toString("latin1");

        // emptied and never taken out, without which macOS does not open a workbook
        expect(text).toContain("<cp:coreProperties><dc:title>Minutes</dc:title><dc:creator></dc:creator><cp:lastModifiedBy></cp:lastModifiedBy></cp:coreProperties>");
        expect(text).toContain("<Properties><Company></Company><Pages>1</Pages></Properties>");
        expect(text).not.toMatch(/Ada Example|Ben Example|Orchard/);

        // the directory's place, and in it where the page now starts, both lead to what they name
        const directory = after.readUInt32LE(after.length - 6);
        expect(text.slice(directory, directory + 4)).toBe("PK\x01\x02");
        const page = after.readUInt32LE(text.lastIndexOf("word/document.xml") - 4);
        expect(after.subarray(page, directory)).toEqual(before.subarray(before.indexOf("word/document.xml") - 30, before.indexOf("PK\x01\x02")));
    });

    test.each<[string, Entries]>([
        ["that is signed", { "docProps/core.xml": core, "_xmlsignatures/sig1.xml": "<Signature/>" }],
        ["that prints its author in a field", { "docProps/core.xml": core, "word/header1.xml": "<w:instrText xml:space=\"preserve\"> AUTHOR </w:instrText>" }],
        ["whose cover shows its author", { "docProps/core.xml": core, "word/document.xml": "<w:dataBinding w:xpath=\"/ns1:coreProperties[1]/ns0:creator[1]\"/>" }],
        ["that names nobody", { "docProps/core.xml": "<cp:coreProperties/>" }]
    ])("one %s goes as it is", async (_, entries) => {
        expect(await sent(zip(entries), docx)).toBe(zip(entries).toString("latin1"));
    });
});

test("a type that says nothing of the kind is the file as picked", async () => {
    const file = new Blob(["Ada"], { type: "text/plain" });

    expect(await withoutHiddenDetails(file, "text/plain")).toBe(file);
});

test("a picked video is begun and uploaded without them", async () => {
    const h = harness();
    const tray = createAttachments(h.dependencies).trayFor("room", "room");
    const file = Object.assign(new Blob([movie()], { type: "video/quicktime" }), { name: "garden.mov" }) as unknown as File;

    tray.add([file]);
    for (let i = 0; i < 50 && h.requests.length === 0; i++) {
        await new Promise(resolve => setTimeout(resolve, 5));
    }

    expect(h.begins[0].p_files).toEqual([expect.objectContaining({ name: "garden.mov", type: "video/quicktime", size: movie().length })]);
    const uploaded = await (h.requests[0].body as Blob).text();
    expect(uploaded).toContain("picture2");
    expect(uploaded).not.toMatch(/Orchard|12\.34/);
});
