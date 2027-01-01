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
// The fields that name a video's or a recording's place, phone and author are blanked before it is
// uploaded, and nothing else in it changes: every byte that plays stays where it was. One built in a way
// not expected goes exactly as picked, soon, as every other kind of file does. The files here are written
// byte by byte; that a real one still opens is the browser test's to prove.
//
// jsdom does not read a file's bytes, so Node's own Blob stands in, which follows the same standard.
import { runInThisContext } from "vm";
import { createAttachments } from "../../../../src/Communication/Chat/ChatShell/composables/useAttachments.partial";
import { withoutHiddenDetails } from "../../../../src/Communication/Chat/ChatShell/hiddenDetails.partial";
import { harness } from "./attachmentFakes";

Object.assign(globalThis, runInThisContext("({ Blob, Response })"));

const word = (value: number): Buffer => {
    const bytes = Buffer.alloc(4);
    bytes.writeUInt32BE(value);
    return bytes;
};

function box(type: string, ...content: Array<Buffer | string>): Buffer {
    const body = Buffer.concat(content.map(part => typeof part === "string" ? Buffer.from(part, "latin1") : part));
    return Buffer.concat([word(body.length + 8), Buffer.from(type, "latin1"), body]);
}

/** A track with nothing but its lists of samples. */
const tables = (...lists: Buffer[]): Buffer => box("trak", box("mdia", box("minf", box("stbl", ...lists))));

/** A track of a kind whose samples, one to a chunk, are at the offsets given. */
function track(handler: string, sizes: number[], offsets: number[], ...extra: Buffer[]): Buffer {
    return box("trak", box("tkhd", Buffer.alloc(84)), ...extra, box("mdia", box("mdhd", Buffer.alloc(24)), box("hdlr", word(0), word(0), handler, "name"), box("minf", box("stbl",
        box("stsz", word(0), word(0), word(sizes.length), ...sizes.map(word)),
        box("stsc", word(0), word(1), word(1), word(1), word(1)),
        box("stco", word(0), word(offsets.length), ...offsets.map(word))))));
}

const text = (value: string): Buffer => box("data", word(1), word(0), value);

/** What an iPhone says of its video: a list of names, and a value for each by its number. */
const named = (values: Record<string, string>): Buffer => box("meta", box("hdlr", word(0), word(0), "mdta"),
    box("keys", word(0), word(Object.keys(values).length), ...Object.keys(values).map(name => box("mdta", name))),
    box("ilst", ...Object.values(values).map((value, i) => Buffer.concat([word(text(value).length + 8), word(i + 1), text(value)]))));

/** What iTunes and ffmpeg say of theirs: a value to a box, after a version. */
const listed = box("meta", word(0), box("hdlr", word(0), word(0), "mdir"), box("ilst", box("\xa9ART", text("Ada Example")), box("\xa9nam", text("A garden"))));

const start = box("ftyp", "qt  ");
const media = box("mdat", "picture1", "caption1", "picture2");
const first = start.length + 8;
const place = box("\xa9xyz", word(0x00120000), "+12.3400+056.7800/");

/** A phone's video: its pictures and a track of data in turn, then the index. */
function movie(...extra: Buffer[]): Buffer {
    return Buffer.concat([start, media, box("moov", box("mvhd", Buffer.alloc(100)),
        track("vide", [8, 8], [first, first + 16], named({ "com.apple.quicktime.camera.lens_model": "OrchardPhone back camera" })),
        track("meta", [8], [first + 8]),
        named({ "com.apple.quicktime.location.ISO6709": "+12.3400+056.7800/", "com.apple.quicktime.model": "OrchardPhone", "com.apple.quicktime.software": "27.1" }),
        box("udta", place, box("loci", "a place on Orchard Road"), listed),
        ...extra)]);
}

/** The file as the shell would send it, a character for each byte. */
async function sent(content: Buffer, type = "video/mp4"): Promise<string> {
    const clean = await withoutHiddenDetails(new Blob([content], { type }), type);
    expect(clean.type).toBe(type);
    return Buffer.from(await clean.arrayBuffer()).toString("latin1");
}

describe("a video or a recording", () => {
    test.each(["video/mp4", "video/quicktime", "audio/mp4"])("%s: loses the place, the phone and the author, and every other byte stays as it was", async type => {
        const before = movie().toString("latin1");
        const after = await sent(movie(), type);

        for (const secret of [/12\.34/, /Orchard/, /Ada Example/]) {
            expect(before).toMatch(secret);
            expect(after).not.toMatch(secret);
        }
        // put back what was written over, and it is the file that was picked
        expect(after).toHaveLength(before.length);
        let changed = "";
        for (let i = 0; i < before.length; i++) {
            changed += before[i] === after[i] ? "" : before[i];
        }
        expect(changed).toBe("OrchardPhonebackcamera" + "+12.3400+056.7800/" + "OrchardPhone" + "\xa9xyz\x12+12.3400+056.7800/" + "locia place on Orchard Road" + "AdaExample");
    });

    test("a field whose size is written in 64 bits is emptied and keeps that size", async () => {
        const long = (type: string, content: string): Buffer => Buffer.concat([word(1), Buffer.from(type, "latin1"), word(0), word(16 + content.length), Buffer.from(content, "latin1")]);
        const before = movie(box("udta", long("loci", "a place far away"))).toString("latin1");
        const after = await sent(Buffer.from(before, "latin1"));

        expect(after).toHaveLength(before.length);
        expect(after.slice(-32)).toBe(long("free", "\0".repeat(16)).toString("latin1"));
    });

    test("a data track that shares the picture's bytes leaves every picture as it was", async () => {
        const before = Buffer.concat([start, media, box("moov", box("mvhd", Buffer.alloc(100)), track("vide", [8, 8], [first, first + 16]), track("meta", [8, 8], [first, first + 16]))]);

        expect(await sent(before)).toBe(before.toString("latin1"));
    });

    test("512 references to one long chunk are neither copied nor changed", async () => {
        const length = 128 * 1024;
        const before = Buffer.concat([start, box("mdat", Buffer.alloc(length, "p")), box("moov", box("mvhd", Buffer.alloc(100)), track("vide", [length], [first]),
            track("meta", Array(512).fill(length), Array(512).fill(first)), box("udta", place))]);
        const file = new Blob([before], { type: "video/mp4" });
        const read = jest.spyOn(Object.getPrototypeOf(file), "arrayBuffer");
        const clean = await withoutHiddenDetails(file, "video/mp4");
        const most = (await Promise.all(read.mock.results.map(result => result.value as Promise<ArrayBuffer>))).reduce((sum, bytes) => sum + bytes.byteLength, 0);
        read.mockRestore();

        expect(most).toBeLessThan(16 * 1024);
        const after = Buffer.from(await clean.arrayBuffer());
        expect(after.subarray(0, first + length).equals(before.subarray(0, first + length))).toBe(true);
        expect(after.includes("+12.34")).toBe(false);
    });

    const many = (count: number, one: Buffer): Buffer[] => Array(count).fill(one);

    test.each([
        ["cut short", movie().subarray(0, -5)],
        ["with something after its last box", Buffer.concat([movie(), Buffer.from("trailer!!")])],
        ["with two indexes", Buffer.concat([movie(), box("moov", box("udta", place))])],
        ["written in fragments", movie(box("mvex", "fragments"))],
        ["with a picture inside its index", movie(track("vide", [8], [start.length + media.length + 20]))],
        ["with a list of pictures longer than it is", movie(tables(box("stsz", word(0), word(4), word(9)), box("stsc", word(0), word(1), word(1), word(1), word(1)), box("stco", word(0), word(0xffffffff), word(first))))],
        ["with more boxes than a video has", Buffer.concat([movie(), ...many(40, box("free"))])],
        ["with more tracks than a video has", movie(...many(20, track("vide", [8], [first])))],
        ["with a very long index", movie(box("free", Buffer.alloc(9 * 1024 * 1024)))],
        ["with an index of a hundred thousand boxes", movie(box("udta", ...many(100_000, box("free"))))],
        ["with more pictures than can be read", movie(tables(box("stsz", word(0), word(0), word(1_100_000), Buffer.alloc(4_400_000)), box("stsc", word(0), word(1), word(1), word(1_100_000), word(1)), box("stco", word(0), word(1), word(first))))],
        ["that is no video", Buffer.from("not a video at all")]
    ])("one %s goes as it is", async (_, content) => {
        const file = new Blob([content], { type: "video/mp4" });

        expect(await withoutHiddenDetails(file, "video/mp4")).toBe(file);
    });

    test("one that would change length goes as it is", async () => {
        const file = new Blob([movie()], { type: "video/mp4" });
        const whole = globalThis.Blob;
        globalThis.Blob = class extends whole {
            constructor(parts: BlobPart[], options?: BlobPropertyBag) {
                super([...parts, "more"], options);
            }
        };
        try {
            expect(await withoutHiddenDetails(file, "video/mp4")).toBe(file);
        }
        finally {
            globalThis.Blob = whole;
        }
    });
});

test.each(["audio/mpeg", "application/pdf", "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/vnd.openxmlformats-officedocument.presentationml.presentation", "text/plain"
])("a file of type %s is the one picked", async type => {
    const file = new Blob([movie()], { type });

    expect(await withoutHiddenDetails(file, type)).toBe(file);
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
    expect(uploaded).not.toMatch(/OrchardPhone|12\.34/);
});
