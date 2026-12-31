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
// Attachments: a picked file is typed, checked against the platform's limits, a photo re-encoded,
// then begun and uploaded straight to Storage with its progress; a message's files are linked in
// batches by the platform's signing function, each link kept until shortly before the end it answers.
import { readFileSync } from "fs";
import { resolve } from "path";
import { computed, effectScope, watchEffect } from "vue";
import { attachmentPreviewWords, attachmentsPreview, canAttach, createAttachments, declaredType, formatFileSize, isStoredPreview, isTrayReady } from "../../../../../src/Communication/Chat/ChatShell/composables/useAttachments.partial";
import { FileItem, GifItem, GifResult } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { fakeCodec, harness, limits, picked, projectUrl, publishableKey, settle, tenant, token } from "../attachmentFakes";

const channel = "c0000001-0000-4000-8000-000000000000";

function image(id: string, extra: Partial<FileItem> = {}): FileItem {
    return { id, key: `${tenant}/${id}`, kind: "image", name: `${id}.jpg`, size: 1000, type: "image/jpeg", width: 400, height: 300, ...extra };
}

function file(id: string, name: string, extra: Partial<FileItem> = {}): FileItem {
    return { id, key: `${tenant}/${id}`, kind: "file", name, size: 2048, type: "application/pdf", width: null, height: null, ...extra };
}

/** A GIF as a message stores it: KLIPY's media, never a key of ours. */
function gif(id: string, extra: Partial<GifItem> = {}): GifItem {
    return { id, kind: "gif", slug: "thank-you-dance", title: "Thank you dance", url: "https://static.klipy.com/ii/md/a.mp4?x=1", still: "https://static.klipy.com/ii/md/a.jpg", width: 498, height: 280, ...extra };
}

/** A search result as the platform's GIF search answers it. */
function result(slug: string, extra: Partial<GifResult> = {}): GifResult {
    return {
        token: `token-${slug}`,
        slug,
        title: `Title ${slug}`,
        url: `https://static.klipy.com/ii/md/${slug}.mp4`,
        still: `https://static.klipy.com/ii/md/${slug}.jpg`,
        preview: { url: `https://static.klipy.com/ii/sm/${slug}.webp`, width: 200, height: 112 },
        blur: null,
        width: 498,
        height: 280,
        ...extra
    };
}

describe("declaredType", () => {
    test("takes the type from the extension, whatever the browser reported", () => {
        // Windows with Excel reports a CSV as Excel's own type
        expect(declaredType("report.CSV", "application/vnd.ms-excel")).toBe("text/csv");
        // a HEIC photo often reports nothing
        expect(declaredType("IMG_0001.HEIC", "")).toBe("image/heic");
        expect(declaredType("notes.txt", "text/plain; charset=utf-8")).toBe("text/plain");
        expect(declaredType("deck.pptx", "")).toBe("application/vnd.openxmlformats-officedocument.presentationml.presentation");
        expect(declaredType("clip.MOV", "")).toBe("video/quicktime");
        expect(declaredType("song.m4a", "audio/x-m4a")).toBe("audio/mp4");
    });

    test("a zip, a WebM video, an old Excel workbook and a .md or .log text file take the one type the platform lists", () => {
        // Windows reports a zip as its own type, which the platform does not list
        expect(declaredType("Photos.zip", "application/x-zip-compressed")).toBe("application/zip");
        expect(declaredType("Photos.ZIP", "")).toBe("application/zip");
        expect(declaredType("screen.webm", "")).toBe("video/webm");
        expect(declaredType("Budget.xls", "")).toBe("application/vnd.ms-excel");
        expect(declaredType("notes.md", "text/markdown")).toBe("text/plain");
        expect(declaredType("server.log", "")).toBe("text/plain");
    });

    test("falls back to the browser's type, bare, only for a name with no extension it knows", () => {
        expect(declaredType("pasted", "image/png")).toBe("image/png");
        expect(declaredType("readme", "text/plain;charset=UTF-8")).toBe("text/plain");
        expect(declaredType("archive.zip", "application/zip")).toBe("application/zip");
        expect(declaredType("mystery", "")).toBe("");
    });
});

describe("attachment previews", () => {
    test("a message of files alone reads as its files, in the words the platform's previews use", () => {
        expect(attachmentsPreview([image("a")])).toBe("Photo");
        expect(attachmentsPreview([image("a"), image("b")])).toBe("2 photos");
        expect(attachmentsPreview([file("a", "Q3.pdf")])).toBe("File: Q3.pdf");
        expect(attachmentsPreview([image("a"), file("b", "Q3.pdf"), file("c", "Q4.pdf")])).toBe("3 files");
        expect(attachmentsPreview(null)).toBe("");
        expect(attachmentsPreview([])).toBe("");
    });

    test("a message of a GIF reads as GIF, never its title or a file", () => {
        expect(attachmentPreviewWords.gif).toBe("GIF");
        expect(attachmentsPreview([gif("g1")])).toBe("GIF");
    });

    test("the words are the wire contract's, so the platform and this client say the same", () => {
        const contractPath = resolve(__dirname, "../../../../../../Rock/Communication/Chat/Platform/Contract/chat-wire-contract.json");
        // the contract's own key, as the platform writes it
        // eslint-disable-next-line @typescript-eslint/naming-convention
        const contract = JSON.parse(readFileSync(contractPath, "utf8")) as { attachment_previews?: unknown };

        expect(contract.attachment_previews).toEqual(attachmentPreviewWords);
    });

    test("sizes read as a person writes them", () => {
        expect(formatFileSize(812)).toBe("812 bytes");
        expect(formatFileSize(2048)).toBe("2 KB");
        expect(formatFileSize(1_400_000)).toBe("1.3 MB");
        expect(formatFileSize(26214400)).toBe("25 MB");
    });
});

describe("a tray's files", () => {
    test("a picked file is begun with its declared type and size, then uploaded to its key with the person's token and the bare type", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([picked("notes.txt", "text/plain; charset=utf-8", 1200)]);
        await settle();

        expect(h.begins).toEqual([{
            p_channel_id: channel,
            p_files: [{ name: "notes.txt", type: "text/plain", size: 1200, width: null, height: null }]
        }]);
        const [request] = h.requests;
        const key = request.url.slice(`${projectUrl}/storage/v1/object/chat-attachments/`.length);
        expect(request.method).toBe("POST");
        expect(request.url).toBe(`${projectUrl}/storage/v1/object/chat-attachments/${key}`);
        expect(key).toMatch(new RegExp(`^${tenant}/[0-9a-f-]{36}$`));
        expect(request.headers).toEqual({
            "apikey": publishableKey,
            "authorization": `Bearer ${token}`,
            "x-upsert": "false",
            "content-type": "text/plain",
            "cache-control": "max-age=3600"
        });
        expect(request.body).toBeInstanceOf(Blob);
        expect(tray.files.map(f => [f.name, f.status])).toEqual([["notes.txt", "uploading"]]);
    });

    // A hosted project's own address refuses an upload that takes longer than the token lives. Storage's address does not.
    test.each([
        ["https://church.supabase.co", "https://church.storage.supabase.co"],
        ["https://church.supabase.co/", "https://church.storage.supabase.co"],
        ["https://church.storage.supabase.co", "https://church.storage.supabase.co"],
        ["https://chat.church.org", "https://chat.church.org"],
        ["https://church.supabase.co.church.org", "https://church.supabase.co.church.org"],
        ["https://church.notsupabase.co", "https://church.notsupabase.co"],
        ["http://localhost:47321", "http://localhost:47321"]
    ])("a file for the platform at %s goes up to %s", async (project, storage) => {
        const h = harness();
        h.dependencies.projectUrl = project;
        const attachments = createAttachments(h.dependencies);

        attachments.trayFor(channel, channel).add([picked("notes.txt", "text/plain")]);
        await settle();

        expect(h.requests.map(request => request.url)).toEqual([expect.stringMatching(new RegExp(`^${storage}/storage/v1/object/chat-attachments/${tenant}/[0-9a-f-]{36}$`))]);
    });

    test("an upload reports its progress, and once Storage takes it the tray is ready and hands it over in the order picked", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([picked("a.pdf", "application/pdf"), picked("b.pdf", "application/pdf")]);
        await settle();
        expect(isTrayReady(tray)).toBe(false);

        h.requests[0].progress(250, 1000);
        expect(tray.files[0].progress).toBe(0.25);

        h.requests[1].respond(200);
        h.requests[0].respond(200);
        await settle();

        expect(tray.files.map(f => f.status)).toEqual(["uploaded", "uploaded"]);
        expect(isTrayReady(tray)).toBe(true);

        const taken = attachments.take(channel);
        expect(taken?.map(item => [item.name, item.kind, item.type])).toEqual([["a.pdf", "file", "application/pdf"], ["b.pdf", "file", "application/pdf"]]);
        expect(taken?.map(item => item.key)).toEqual(h.begins.map(() => expect.any(String)));
        expect(tray.files).toEqual([]);
        expect(attachments.take(channel)).toBeNull();
    });

    test("a type the platform does not list, a file over the size, and files past the count are refused before anything is begun", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);
        const big = picked("big.pdf", "application/pdf");
        Object.defineProperty(big, "size", { value: limits.attachment_max_bytes + 1 });

        tray.add([picked("site.rar", "application/vnd.rar"), picked("page.svg", "image/svg+xml"), big]);
        await settle();

        expect(h.begins).toEqual([]);
        expect(tray.files.map(f => [f.name, f.status, f.failure?.alone, f.failure?.canRetry])).toEqual([
            ["site.rar", "failed", "This type of file can't be sent.", false],
            ["page.svg", "failed", "This type of file can't be sent.", false],
            ["big.pdf", "failed", "Files can be up to 25 MB.", false]
        ]);
        expect(isTrayReady(tray)).toBe(false);

        tray.remove(tray.files[0].localId);
        tray.remove(tray.files[0].localId);
        tray.remove(tray.files[0].localId);
        tray.add(Array.from({ length: 11 }, (_, i) => picked(`f${i}.pdf`, "application/pdf")));
        await settle();

        expect(tray.files).toHaveLength(10);
        expect(tray.notice).toBe("A message can carry up to 10 files.");
    });

    test("a begin the platform refuses fails that file with the server's sentence, and Try again begins it again", async () => {
        const h = harness();
        h.beginAnswers.push({ ok: false, status: 429, error: { code: "rpc.rate_limited", severity: "failed", text: "You're attaching files too quickly. Try again in a minute." }, retryAfterSeconds: null });
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();

        expect(tray.files[0].status).toBe("failed");
        expect(tray.files[0].failure).toEqual({ alone: "You're attaching files too quickly. Try again in a minute.", besideRetry: "You're sending messages too quickly.", canRetry: true });
        expect(h.requests).toEqual([]);

        tray.retry(tray.files[0].localId);
        await settle();
        expect(h.begins).toHaveLength(2);
        h.requests[0].respond(200);
        await settle();
        expect(tray.files[0].status).toBe("uploaded");
    });

    // A begin that may have met the connection says the chip's own words, as an upload cut short
    // does, never the whole chat's, which a chip has no room for and the strip already says.
    test("a begin refused for want of the chat terms leaves the file not uploaded, with Try again for once they agree", async () => {
        const h = harness();
        h.beginAnswers.push({ ok: false, status: 403, error: { code: "rpc.terms_needed", severity: "failed", hint: "Agree to the chat terms before you write." }, retryAfterSeconds: null });
        const tray = createAttachments(h.dependencies).trayFor(channel, channel);

        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();
        expect(tray.files[0]).toMatchObject({ status: "failed", failure: { besideRetry: "Not uploaded.", canRetry: true } });

        tray.retry(tray.files[0].localId);
        await settle();
        expect(h.requests).toHaveLength(1);
    });

    test.each(["rpc.transport", "rpc.timeout", "rpc.server_error", "rpc.unavailable"])("a begin that failed for %s says \"Couldn't upload.\" with Try again", async code => {
        const h = harness();
        h.beginAnswers.push({ ok: false, status: 0, error: { code, severity: "failed" }, retryAfterSeconds: null });
        const tray = createAttachments(h.dependencies).trayFor(channel, channel);

        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();

        expect(tray.files[0].failure).toEqual({ alone: "Couldn't upload. Try again in a moment.", besideRetry: "Couldn't upload.", canRetry: true });
    });

    // No upload waits forever: one whose bytes stop moving for 30 seconds while they send, or that
    // Storage has not answered 30 seconds after the last byte, fails as one that was not reached.
    describe("an upload that stalls", () => {
        beforeEach(() => jest.useFakeTimers());
        afterEach(() => jest.useRealTimers());

        test("with no progress for 30 seconds while the bytes send, is stopped and fails, each byte moved starting the wait again", async () => {
            const h = harness();
            const tray = createAttachments(h.dependencies).trayFor(channel, channel);
            tray.add([picked("a.pdf", "application/pdf")]);
            await settle();

            await jest.advanceTimersByTimeAsync(20_000);
            h.requests[0].progress(250, 1000);
            await jest.advanceTimersByTimeAsync(29_999);
            expect(tray.files[0].status).toBe("uploading");

            await jest.advanceTimersByTimeAsync(1);
            await settle();
            expect(h.requests[0].isAborted).toBe(true);
            expect(tray.files[0].status).toBe("failed");
            expect(tray.files[0].failure).toEqual({ alone: "Couldn't upload. Try again in a moment.", besideRetry: "Couldn't upload.", canRetry: true });
        });

        test("unanswered 30 seconds after the last byte, is stopped and fails", async () => {
            const h = harness();
            const tray = createAttachments(h.dependencies).trayFor(channel, channel);
            tray.add([picked("a.pdf", "application/pdf")]);
            await settle();

            h.requests[0].progress(1000, 1000);
            await jest.advanceTimersByTimeAsync(29_999);
            expect(tray.files[0].status).toBe("uploading");

            await jest.advanceTimersByTimeAsync(1);
            await settle();
            expect(h.requests[0].isAborted).toBe(true);
            expect(tray.files[0].status).toBe("failed");
        });

        test("answered in time, leaves no wait behind it", async () => {
            const h = harness();
            const tray = createAttachments(h.dependencies).trayFor(channel, channel);
            tray.add([picked("a.pdf", "application/pdf")]);
            await settle();

            h.requests[0].progress(1000, 1000);
            h.requests[0].respond(200);
            await settle();
            await jest.advanceTimersByTimeAsync(60_000);

            expect(h.requests[0].isAborted).toBe(false);
            expect(tray.files[0].status).toBe("uploaded");
        });
    });

    test("an upload that fails fails its file alone, and Try again uploads it again to the same key", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([picked("a.pdf", "application/pdf"), picked("b.pdf", "application/pdf")]);
        await settle();
        h.requests[0].fail();
        h.requests[1].respond(200);
        await settle();

        expect(tray.files.map(f => f.status)).toEqual(["failed", "uploaded"]);
        expect(tray.files[0].failure).toEqual({ alone: "Couldn't upload. Try again in a moment.", besideRetry: "Couldn't upload.", canRetry: true });

        tray.retry(tray.files[0].localId);
        await settle();
        expect(h.begins).toHaveLength(2);
        expect(h.requests[2].url).toBe(h.requests[0].url);
        h.requests[2].respond(200);
        await settle();
        expect(isTrayReady(tray)).toBe(true);
    });

    test("an empty file is refused with its own sentence before anything is begun", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([picked("empty.txt", "text/plain", 0)]);
        await settle();

        expect(h.begins).toEqual([]);
        expect(tray.files.map(f => [f.status, f.failure?.alone, f.failure?.canRetry])).toEqual([["failed", "This file is empty.", false]]);
    });

    test("a file the platform says is empty cannot be tried again", async () => {
        const h = harness();
        h.beginAnswers.push({ ok: false, status: 400, error: { code: "rpc.attachment_empty", severity: "failed", text: "This file is empty." }, retryAfterSeconds: null });
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();

        expect(tray.files[0].failure).toMatchObject({ alone: "This file is empty.", canRetry: false });
        tray.retry(tray.files[0].localId);
        await settle();
        expect(h.begins).toHaveLength(1);
        expect(h.requests).toEqual([]);
    });

    test("Try again after an upload whose answer was lost takes Storage's already-stored answer for its own key as uploaded", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();
        // the bytes landed, but the answer never came back
        h.requests[0].fail();
        await settle();
        expect(tray.files[0].status).toBe("failed");

        tray.retry(tray.files[0].localId);
        await settle();
        expect(h.requests[1].url).toBe(h.requests[0].url);
        // Storage's answer to a second upload to a stored key, as its upload route writes it
        h.requests[1].respond(400, { statusCode: "409", error: "Duplicate", message: "The resource already exists", code: "KeyAlreadyExists" });
        await settle();

        expect(tray.files[0].status).toBe("uploaded");
        expect(isTrayReady(tray)).toBe(true);
    });

    test("removing a file stops its upload", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();
        tray.remove(tray.files[0].localId);

        expect(h.requests[0].isAborted).toBe(true);
    });

    test("each place keeps its own tray, so files picked in one room never go with a message in another", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const other = "c0000002-0000-4000-8000-000000000000";

        attachments.trayFor(channel, channel).add([picked("a.pdf", "application/pdf")]);
        await settle();

        expect(attachments.trayFor(other, other).files).toEqual([]);
        expect(attachments.trayFor(channel, channel).files).toHaveLength(1);
        expect(attachments.trayFor(`${channel}:42`, channel).files).toEqual([]);
    });

    test("a file picked is drawn from its tray each time the place is asked for it, and any tray holding one is told", async () => {
        const attachments = createAttachments(harness().dependencies);
        const drawn: number[] = [];
        const held: boolean[] = [];
        const scope = effectScope();
        scope.run(() => {
            watchEffect(() => held.push(attachments.hasFiles), { flush: "sync" });
            // the first look makes the tray, and the second is the same one
            attachments.trayFor(channel, channel);
            const tray = computed(() => attachments.trayFor(channel, channel));
            watchEffect(() => drawn.push(tray.value.files.length), { flush: "sync" });
        });

        attachments.trayFor(channel, channel).add([picked("a.pdf", "application/pdf")]);
        await settle();
        expect(drawn[drawn.length - 1]).toBe(1);
        expect(held[held.length - 1]).toBe(true);

        const tray = attachments.trayFor(channel, channel);
        tray.remove(tray.files[0].localId);
        expect(drawn[drawn.length - 1]).toBe(0);
        expect(held[held.length - 1]).toBe(false);
        scope.stop();
    });

    test("removing a file takes it out of the tray and lets its local copy go", async () => {
        const sizes = new Map<Blob, { width: number, height: number }>();
        const h = harness(fakeCodec(sizes));
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);
        const photo = picked("p.jpg", "image/jpeg");
        sizes.set(photo, { width: 400, height: 300 });

        tray.add([photo]);
        await settle();
        const copy = tray.files[0].localCopyUrl;
        expect(copy).toMatch(/^blob:/);

        tray.remove(tray.files[0].localId);
        expect(tray.files).toEqual([]);
        expect(h.revoked).toEqual([copy]);
    });
});

/** The fake codec's every drawing, "re-encoded", as the webp data URL a preview is sent as. */
const reEncodedPreview = "data:image/webp;base64,cmUtZW5jb2RlZA==";

describe("a photo's blurred preview", () => {
    // The tiny copy the history page carries, so a photo's shape and colours show at once in
    // every reader's browser: drawn from the photo already decoded, sent with its begin.
    test("a photo's begin carries a webp data URL of it within 16 on its longest side, under the cap", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const photo = picked("p.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 800, height: 600 });
        const attachments = createAttachments(h.dependencies);

        attachments.trayFor(channel, channel).add([photo]);
        await settle();

        const preview = (h.begins[0].p_files as Array<Record<string, unknown>>)[0].preview as string;
        expect(preview).toBe(reEncodedPreview);
        expect(preview.length).toBeLessThanOrEqual(1024);
        expect(codec.encoded.at(-1)).toEqual(expect.objectContaining({ width: 16, height: 12, type: "image/webp", from: photo }));
    });

    // A browser that cannot write webp hands back a PNG; the preview is then a JPEG.
    test("where webp cannot be written, the preview is a jpeg", async () => {
        const codec = fakeCodec();
        const encodeUrl = codec.encodeUrl;
        codec.encodeUrl = (image, width, height, type, quality) => type === "image/webp" ? Promise.resolve("data:image/png;base64,cG5n") : encodeUrl(image, width, height, type, quality);
        const h = harness(codec);
        const photo = picked("p.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 800, height: 600 });

        createAttachments(h.dependencies).trayFor(channel, channel).add([photo]);
        await settle();

        expect((h.begins[0].p_files as Array<Record<string, unknown>>)[0].preview).toBe("data:image/jpeg;base64,cmUtZW5jb2RlZA==");
    });

    // A browser writes a colour profile or Exif into a canvas's jpeg, which alone takes it past the
    // cap: every photo sent from a browser with no webp once went without a preview.
    test("a jpeg preview is sent without the browser's metadata, which would take it past the cap", async () => {
        const segment = (marker: number, length: number): string => String.fromCharCode(0xff, marker, (length + 2) >> 8, (length + 2) & 0xff) + "x".repeat(length);
        const start = "\u00ff\u00d8" + segment(0xe0, 14);
        const picture = segment(0xdb, 65) + segment(0xc0, 15) + segment(0xc4, 100) + segment(0xda, 10) + "scan\u00ff\u00d9";
        const written = `data:image/jpeg;base64,${btoa(start + segment(0xe1, 76) + segment(0xe2, 472) + segment(0xed, 200) + picture)}`;
        expect(written.length).toBeGreaterThan(1024);
        const codec = fakeCodec();
        codec.encodeUrl = (_image, _width, _height, type) => Promise.resolve(type === "image/webp" ? "data:image/png;base64,cG5n" : written);
        const h = harness(codec);
        const photo = picked("p.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 800, height: 600 });

        createAttachments(h.dependencies).trayFor(channel, channel).add([photo]);
        await settle();

        expect((h.begins[0].p_files as Array<Record<string, unknown>>)[0].preview).toBe(`data:image/jpeg;base64,${btoa(start + picture)}`);
    });

    // A preview is a nicety: past the cap or failing to draw, the photo goes without one.
    test("a preview past the cap, or one that fails to draw, is left out and the photo still goes", async () => {
        const codec = fakeCodec();
        codec.encodeUrl = () => Promise.resolve(`data:image/webp;base64,${"A".repeat(2000)}`);
        const h = harness(codec);
        const photo = picked("p.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 800, height: 600 });

        createAttachments(h.dependencies).trayFor(channel, channel).add([photo]);
        await settle();

        expect((h.begins[0].p_files as Array<Record<string, unknown>>)[0]).not.toHaveProperty("preview");
        expect(h.requests).toHaveLength(1);
    });

    // A browser that writes PNG for both asks sends no preview: a PNG would refuse the upload.
    test("where neither webp nor jpeg can be written, the photo goes with no preview", async () => {
        const codec = fakeCodec();
        codec.encodeUrl = () => Promise.resolve("data:image/png;base64,cG5n");
        const h = harness(codec);
        const photo = picked("p.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 800, height: 600 });

        createAttachments(h.dependencies).trayFor(channel, channel).add([photo]);
        await settle();

        expect((h.begins[0].p_files as Array<Record<string, unknown>>)[0]).not.toHaveProperty("preview");
        expect(h.requests).toHaveLength(1);
    });

    test("a GIF and a file carry none", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const gif = picked("party.gif", "image/gif", 5000);
        codec.sizes.set(gif, { width: 320, height: 240 });

        createAttachments(h.dependencies).trayFor(channel, channel).add([gif, picked("notes.pdf", "application/pdf")]);
        await settle();

        expect(h.begins.flatMap(b => b.p_files as Array<Record<string, unknown>>).some(entry => "preview" in entry)).toBe(false);
    });

    // The sender's own message draws the same preview the readers get, from the first frame.
    test("the sent photo carries its preview, so the person's own message draws it too", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const photo = picked("p.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 800, height: 600 });
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([photo]);
        await settle();
        h.requests[0].respond(200);
        await settle();

        const [item] = attachments.take(channel) as FileItem[];
        expect(item.preview).toBe(reEncodedPreview);
    });

    test("only a webp or jpeg base64 data URL under the cap is a stored preview", () => {
        expect(isStoredPreview(reEncodedPreview)).toBe(true);
        expect(isStoredPreview("data:image/jpeg;base64,/9j/4AAQ")).toBe(true);
        expect(isStoredPreview("data:image/svg+xml;base64,PHN2Zz4=")).toBe(false);
        expect(isStoredPreview("https://elsewhere.example/a.webp")).toBe(false);
        // the platform refuses 1,024 characters or more, which would refuse the whole upload
        const prefix = "data:image/webp;base64,";
        expect(isStoredPreview(prefix + "A".repeat(1023 - prefix.length))).toBe(true);
        expect(isStoredPreview(prefix + "A".repeat(1024 - prefix.length))).toBe(false);
        expect(isStoredPreview(null)).toBe(false);
        expect(isStoredPreview(undefined)).toBe(false);
    });
});

describe("photos", () => {
    test("a JPEG is always re-encoded, even under the longest side, which strips its location", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const photo = picked("small.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 400, height: 300 });
        const attachments = createAttachments(h.dependencies);

        attachments.trayFor(channel, channel).add([photo]);
        await settle();

        expect(codec.encoded.map(e => [e.width, e.height, e.type, e.quality])).toEqual([[400, 300, "image/jpeg", 0.82], [16, 12, "image/webp", 0.6]]);
        expect(h.begins[0].p_files).toEqual([{ name: "small.jpg", type: "image/jpeg", size: "re-encoded".length, width: 400, height: 300, preview: reEncodedPreview }]);
        expect(h.requests[0].body).not.toBe(photo);
        expect(h.requests[0].headers["content-type"]).toBe("image/jpeg");
    });

    test("a WebP becomes a JPEG and a PNG stays a PNG, each brought within 2048 on its longest side", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const webp = picked("wide.webp", "image/webp");
        const png = picked("tall.png", "image/png");
        codec.sizes.set(webp, { width: 4096, height: 1024 });
        codec.sizes.set(png, { width: 1000, height: 3000 });
        const attachments = createAttachments(h.dependencies);

        attachments.trayFor(channel, channel).add([webp, png]);
        await settle();

        // each photo, then its blurred preview within 16 on its longest side
        const drawn = codec.encoded.map(e => [e.width, e.height, e.type, e.quality]);
        expect(drawn.filter(([width, height]) => Math.max(width as number, height as number) > 16)).toEqual([
            [2048, 512, "image/jpeg", 0.82],
            [683, 2048, "image/png", undefined]
        ]);
        expect(drawn.filter(([width, height]) => Math.max(width as number, height as number) <= 16)).toEqual(expect.arrayContaining([[16, 4, "image/webp", 0.6], [5, 16, "image/webp", 0.6]]));
        expect(h.begins.map(b => (b.p_files as Array<Record<string, unknown>>)[0])).toEqual([
            { name: "wide.jpg", type: "image/jpeg", size: "re-encoded".length, width: 2048, height: 512, preview: reEncodedPreview },
            { name: "tall.png", type: "image/png", size: "re-encoded".length, width: 683, height: 2048, preview: reEncodedPreview }
        ]);
    });

    test("a GIF goes as it is, with its size read for the space it holds", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const gif = picked("party.gif", "image/gif", 5000);
        codec.sizes.set(gif, { width: 320, height: 240 });
        const attachments = createAttachments(h.dependencies);

        attachments.trayFor(channel, channel).add([gif]);
        await settle();

        expect(codec.encoded).toEqual([]);
        expect(h.begins[0].p_files).toEqual([{ name: "party.gif", type: "image/gif", size: 5000, width: 320, height: 240 }]);
        expect(h.requests[0].body).toBe(gif);
    });

    test("a HEIC photo this browser can decode goes as a JPEG; one it cannot is refused, never sent raw", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const readable = picked("IMG_1.HEIC", "");
        const unreadable = picked("IMG_2.heic", "image/heic");
        codec.sizes.set(readable, { width: 3024, height: 4032 });
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([readable, unreadable]);
        await settle();

        expect(codec.encoded.map(e => [e.width, e.height, e.type])).toEqual([[1536, 2048, "image/jpeg"], [12, 16, "image/webp"]]);
        expect(h.begins.map(b => (b.p_files as Array<Record<string, unknown>>)[0].name)).toEqual(["IMG_1.jpg"]);
        expect(tray.files.map(f => [f.name, f.status, f.failure?.alone ?? null])).toEqual([
            ["IMG_1.jpg", "uploading", null],
            ["IMG_2.heic", "failed", "This photo can't be read in this browser. Save it as a JPEG and attach it again."]
        ]);
    });
});

describe("a tray's GIF", () => {
    test("a picked GIF waits in the tray with its token, ready to go; a second pick replaces it", () => {
        const attachments = createAttachments(harness().dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.stageGif(result("first"));
        tray.stageGif(result("second"));

        expect(tray.gif).toMatchObject({ kind: "gif", slug: "second", token: "token-second", url: "https://static.klipy.com/ii/md/second.mp4", still: "https://static.klipy.com/ii/md/second.jpg", width: 498, height: 280, title: "Title second" });
        expect(isTrayReady(tray)).toBe(true);
    });

    test("the send takes the GIF with its token, emptying the tray", () => {
        const attachments = createAttachments(harness().dependencies);
        const tray = attachments.trayFor(channel, channel);
        tray.stageGif(result("thanks"));

        const taken = attachments.take(channel);

        expect(taken).toHaveLength(1);
        expect(taken?.[0]).toMatchObject({ kind: "gif", slug: "thanks", token: "token-thanks" });
        expect(tray.gif).toBeNull();
        expect(attachments.take(channel)).toBeNull();
    });

    test("removing the GIF empties the tray", () => {
        const attachments = createAttachments(harness().dependencies);
        const tray = attachments.trayFor(channel, channel);
        tray.stageGif(result("thanks"));

        tray.removeGif();

        expect(tray.gif).toBeNull();
        expect(isTrayReady(tray)).toBe(false);
    });

    test("a GIF goes alone: files picked while one waits are refused with a notice, and a GIF is not taken over files", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);
        tray.stageGif(result("thanks"));

        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();

        expect(tray.files).toHaveLength(0);
        expect(h.begins).toHaveLength(0);
        expect(tray.notice).toBe("A GIF is sent on its own. Send it or remove it to add files.");

        tray.removeGif();
        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();
        tray.stageGif(result("later"));

        expect(tray.gif).toBeNull();
        expect(tray.notice).toBe("A GIF is sent on its own. Send the files or remove them to add a GIF.");
    });
});

// A tray's notice speaks of the box's last act, so it ends at the box's next: a send from the
// place, whether or not the tray had media to give it, or the box ending it as its text changes or
// it leaves the place.
describe("a tray's notice", () => {
    test("ends at a send with no media, which takes nothing", () => {
        const attachments = createAttachments(harness().dependencies);
        const tray = attachments.trayFor(channel, channel);
        tray.stageGif(result("thanks"));
        tray.removeGif("GIFs were turned off, so the GIF was taken out.");

        expect(attachments.take(channel)).toBeNull();
        expect(tray.notice).toBeNull();
    });

    test("ends at a send whose files are still going, which takes nothing and keeps them", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);
        tray.add(Array.from({ length: 11 }, (_, index) => picked(`f${index}.pdf`, "application/pdf")));
        await settle();
        expect(tray.notice).toBe("A message can carry up to 10 files.");

        expect(attachments.take(channel)).toBeNull();
        expect(tray.notice).toBeNull();
        expect(tray.files).toHaveLength(10);
    });

    test("ends when its box ends it", () => {
        const attachments = createAttachments(harness().dependencies);
        const tray = attachments.trayFor(channel, channel);
        tray.stageGif(result("thanks"));
        tray.removeGif("GIFs were turned off, so the GIF was taken out.");

        tray.endNotice();

        expect(tray.notice).toBeNull();
    });
});

describe("download links", () => {
    test("links asked for together are signed in one call to the platform's signing function, which picks their length, and read as full addresses", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const photo = image("d0000000-0000-4000-8000-0000000000a1");
        const pdf = file("d0000000-0000-4000-8000-0000000000a2", "Q3 report #1 & notes.pdf");

        attachments.links.subscribe([photo]);
        attachments.links.subscribe([pdf]);
        await settle();

        expect(h.signs).toHaveLength(1);
        expect(h.signs[0].path).toBe("chat-sign-attachment");
        // the keys alone: no client names how long a link lasts
        expect(h.signs[0].body).toEqual({ paths: [photo.key, pdf.key] });

        const photoLink = attachments.links.linkOf(photo);
        expect(photoLink?.url).toBe(`${projectUrl}/storage/v1/object/sign/chat-attachments/${photo.key}?token=t-00a1`);
        expect(photoLink?.downloadUrl).toBe(`${photoLink?.url}&download=${encodeURIComponent(photo.name)}`);
        // a file card always downloads, under its own name
        expect(attachments.links.linkOf(pdf)?.downloadUrl).toBe(`${projectUrl}/storage/v1/object/sign/chat-attachments/${pdf.key}?token=t-00a2&download=Q3%20report%20%231%20%26%20notes.pdf`);
    });

    test("a GIF is never signed: its media is KLIPY's, not a key of ours", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const photo = image("d0000000-0000-4000-8000-0000000000b1");

        attachments.links.subscribe([gif("g1"), photo]);
        await settle();
        const fresh = await attachments.links.fresh(gif("g2"));

        expect(h.signs).toHaveLength(1);
        expect(h.signs[0].body.paths).toEqual([photo.key]);
        expect(fresh).toBeNull();
        expect(attachments.links.linkOf(gif("g1"))).toBeNull();
    });

    test("a link lasts as long as the signing function answers, and is signed again a minute before that, inside four minutes", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const photo = image("d0000000-0000-4000-8000-0000000000a3");

        attachments.links.subscribe([photo]);
        await settle();
        expect(h.signs).toHaveLength(1);

        // a link of five minutes is renewed at four
        await h.advance(4 * 60 * 1000 - 1);
        expect(h.signs).toHaveLength(1);
        await h.advance(1);
        expect(h.signs).toHaveLength(2);

        // the end is the platform's to choose: a shorter answer is renewed sooner
        h.signSeconds.value = 120;
        await h.advance(4 * 60 * 1000);
        expect(h.signs).toHaveLength(3);
        await h.advance(60 * 1000);
        expect(h.signs).toHaveLength(4);

        // past an end the platform answered, nothing is drawn from the link
        h.signAnswer.value = () => {
            throw new TypeError("Failed to fetch");
        };
        await h.advance(2 * 60 * 1000);
        expect(attachments.links.linkOf(photo)).toBeNull();
    });

    test("a link is kept by id, drawn until it ends, and asked again for a row only once it is near its end", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const photo = image("d0000000-0000-4000-8000-0000000000b1");

        attachments.links.subscribe([photo])();
        await settle();
        attachments.links.subscribe([photo])();
        await settle();
        expect(h.signs).toHaveLength(1);

        // three minutes into its life, the link held is still good for a row
        h.now.value += 3 * 60 * 1000;
        attachments.links.subscribe([photo])();
        await settle();
        expect(h.signs).toHaveLength(1);

        // released, so no renewal runs; the link still works, and is drawn, until it ends
        h.now.value += 60 * 1000 + 30 * 1000;
        expect(attachments.links.linkOf(photo)?.url).toContain(photo.key);
        attachments.links.subscribe([photo]);
        await settle();
        expect(h.signs).toHaveLength(2);
        expect(attachments.links.linkOf(photo)?.url).toContain(photo.key);
    });

    test("a row's links are signed again about a minute before they end, fifty to a call, and stop once released", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const items = Array.from({ length: 60 }, (_, i) => image(`d0000000-0000-4000-8000-${String(i + 500).padStart(12, "0")}`));

        const release = attachments.links.subscribe(items);
        await settle();
        expect(h.signs.map(s => s.body.paths.length)).toEqual([50, 10]);

        await h.advance(3 * 60 * 1000);
        expect(h.signs).toHaveLength(2);
        await h.advance(70 * 1000);
        expect(h.signs.map(s => s.body.paths.length)).toEqual([50, 10, 50, 10]);
        expect(items.every(item => attachments.links.linkOf(item)?.url)).toBe(true);

        release();
        await h.advance(30 * 60 * 1000);
        expect(h.signs).toHaveLength(4);
        expect(h.timers).toEqual([]);
        // past its end, nothing is drawn from it
        expect(attachments.links.linkOf(items[0])).toBeNull();
    });

    test("a renewal that fails is tried again, and the link is drawn until it ends", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const photo = image("d0000000-0000-4000-8000-0000000000b2");
        attachments.links.subscribe([photo]);
        await settle();

        const working = h.signAnswer.value;
        h.signAnswer.value = () => {
            throw new TypeError("Failed to fetch");
        };
        await h.advance(4 * 60 * 1000 + 1000);
        expect(h.signs).toHaveLength(2);
        expect(attachments.links.linkOf(photo)?.url).toContain(photo.key);

        h.signAnswer.value = working;
        await h.advance(30 * 1000);
        expect(h.signs.length).toBeGreaterThan(2);
        await h.advance(5 * 60 * 1000);
        expect(attachments.links.linkOf(photo)?.url).toContain(photo.key);
    });

    // A hidden tab's timers are held back by the browser, and a sleeping computer runs none, so the
    // renewal a minute before a link's end may never run. The page coming back into view does what
    // the timer would have, so the cards a person returns to hold live links before they are reached.
    test("a page coming back into view renews the links its timer could not, and stops listening once stopped", async () => {
        const h = harness();
        const listeners = new Set<() => void>();
        const page = {
            visibilityState: "visible",
            addEventListener: (type: string, listener: () => void) => type === "visibilitychange" && listeners.add(listener),
            removeEventListener: (type: string, listener: () => void) => type === "visibilitychange" && listeners.delete(listener)
        };
        const show = (state: string): void => {
            page.visibilityState = state;
            listeners.forEach(listener => listener());
        };
        const attachments = createAttachments(Object.assign(h.dependencies, { document: page }));
        const pdf = file("d0000000-0000-4000-8000-0000000000b3", "a.pdf");
        attachments.links.subscribe([pdf]);
        await settle();
        expect(h.signs).toHaveLength(1);

        // the tab slept past the link's end: time moved on and no timer ran
        h.now.value += 6 * 60 * 1000;
        show("hidden");
        await settle();
        expect(h.signs).toHaveLength(1);

        show("visible");
        await settle();
        expect(h.signs).toHaveLength(2);
        expect(attachments.links.isFresh(pdf)).toBe(true);
        // the one timer, for the renewed link's next renewal
        expect(h.timers).toHaveLength(1);

        attachments.stop();
        expect(listeners.size).toBe(0);
    });

    test("a link at its end is signed afresh for a click, which waits on it", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const pdf = file("d0000000-0000-4000-8000-0000000000b3", "a.pdf");
        attachments.links.subscribe([pdf])();
        await settle();

        expect((await attachments.links.fresh(pdf))?.downloadUrl).toContain("download=a.pdf");
        expect(h.signs).toHaveLength(1);

        h.now.value += 4 * 60 * 1000 + 30 * 1000;
        h.signAnswer.value = paths => paths.map(path => ({ path, signedURL: `/object/sign/chat-attachments/${path}?token=again`, error: null }));
        const link = await attachments.links.fresh(pdf);
        expect(h.signs).toHaveLength(2);
        expect(link?.downloadUrl).toContain("token=again");
    });

    test("two clicks on a link near its end share one signing, and both get the fresh link", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const pdf = file("d0000000-0000-4000-8000-0000000000b4", "a.pdf");
        attachments.links.subscribe([pdf])();
        await settle();
        expect(h.signs).toHaveLength(1);

        h.now.value += 4 * 60 * 1000 + 30 * 1000;
        h.signAnswer.value = paths => paths.map(path => ({ path, signedURL: `/object/sign/chat-attachments/${path}?token=again`, error: null }));
        const [first, second] = await Promise.all([attachments.links.fresh(pdf), attachments.links.fresh(pdf)]);

        expect(h.signs).toHaveLength(2);
        expect(first?.downloadUrl).toContain("token=again");
        expect(second?.downloadUrl).toContain("token=again");
    });

    test("more than fifty at once go in calls of fifty", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const items = Array.from({ length: 60 }, (_, i) => image(`d0000000-0000-4000-8000-${String(i).padStart(12, "0")}`));

        attachments.links.subscribe(items);
        await settle();

        expect(h.signs.map(s => s.body.paths.length)).toEqual([50, 10]);
        expect(items.every(item => attachments.links.linkOf(item)?.url)).toBe(true);
    });

    test("a key refused at signing is unavailable, never a failed batch, and the others still link", async () => {
        const h = harness();
        const refused = image("d0000000-0000-4000-8000-0000000000c1");
        const fine = image("d0000000-0000-4000-8000-0000000000c2");
        h.signAnswer.value = paths => paths.map(path => path === refused.key
            ? { path, signedURL: null, error: "Either the object does not exist or you do not have access to it" }
            : { path, signedURL: `/object/sign/chat-attachments/${path}?token=ok`, error: null });
        const attachments = createAttachments(h.dependencies);

        attachments.links.subscribe([refused, fine]);
        await settle();

        expect(attachments.links.linkOf(refused)).toEqual({ url: null, downloadUrl: null, isUnavailable: true });
        expect(attachments.links.linkOf(fine)?.isUnavailable).toBe(false);
    });

    test("the person's own photo shows from the copy they picked, before and after the send, with no link asked", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const photo = picked("p.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 400, height: 300 });
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);

        tray.add([photo]);
        await settle();
        h.requests[0].respond(200);
        await settle();
        const copy = tray.files[0].localCopyUrl;
        const [item] = attachments.take(channel) ?? [];

        expect(attachments.localCopyOf(item.id)).toBe(copy);
    });
});

describe("uploading again", () => {
    test("files whose uploads are gone are begun and uploaded again from the copies kept, under new ids", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);
        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();
        h.requests[0].respond(200);
        await settle();
        const items = attachments.take(channel) ?? [];

        const again = attachments.reupload(channel, items);
        await settle();
        expect(h.begins).toHaveLength(2);
        expect(h.begins[1]).toEqual(h.begins[0]);
        h.requests[1].respond(200);

        const renewed = await again;
        expect(renewed).toHaveLength(1);
        expect(renewed?.[0].id).not.toBe(items[0].id);
        expect(renewed?.[0]).toEqual({ ...items[0], id: renewed?.[0].id, key: renewed?.[0].key });
    });

    test("an upload that cannot be made again answers nothing, so the send keeps its failure", async () => {
        const h = harness();
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);
        tray.add([picked("a.pdf", "application/pdf")]);
        await settle();
        h.requests[0].respond(200);
        await settle();
        const items = attachments.take(channel) ?? [];

        const again = attachments.reupload(channel, items);
        await settle();
        h.requests[1].respond(403);

        expect(await again).toBeNull();
    });
});

describe("letting go", () => {
    test("a confirmed send's kept bytes are let go, and a photo's local copy once nothing draws it", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const photo = picked("p.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 400, height: 300 });
        const attachments = createAttachments(h.dependencies);
        attachments.trayFor(channel, channel).add([photo]);
        await settle();
        h.requests[0].respond(200);
        await settle();
        const items = attachments.take(channel) ?? [];
        const copy = attachments.localCopyOf(items[0].id);
        expect(copy).toMatch(/^blob:/);

        attachments.release(items);
        // nothing is left to upload again from
        expect(await attachments.reupload(channel, items)).toBeNull();
        expect(h.begins).toHaveLength(1);
        // the photo still draws from its local copy until its link can
        expect(attachments.localCopyOf(items[0].id)).toBe(copy);

        const inFeed = attachments.links.subscribe(items);
        const inThread = attachments.links.subscribe(items);
        await settle();
        expect(attachments.links.linkOf(items[0])?.url).toBeTruthy();
        expect(attachments.localCopyOf(items[0].id)).toBe(copy);

        inFeed();
        await settle();
        expect(attachments.localCopyOf(items[0].id)).toBe(copy);

        inThread();
        await settle();
        expect(attachments.localCopyOf(items[0].id)).toBeNull();
        expect(h.revoked).toEqual([copy]);

        // drawn again, it draws from the link it has
        attachments.links.subscribe(items);
        expect(attachments.links.photoOf(items[0] as FileItem)).toBe(attachments.links.linkOf(items[0])?.url);
    });

    test("stop ends every upload and renewal, lets every local copy go, and nothing is written after", async () => {
        const codec = fakeCodec();
        const h = harness(codec);
        const photo = picked("p.jpg", "image/jpeg");
        codec.sizes.set(photo, { width: 400, height: 300 });
        const attachments = createAttachments(h.dependencies);
        const tray = attachments.trayFor(channel, channel);
        tray.add([photo, picked("a.pdf", "application/pdf")]);
        await settle();
        const copy = tray.files[0].localCopyUrl;
        const linked = image("d0000000-0000-4000-8000-0000000000e1");
        attachments.links.subscribe([linked]);
        await settle();
        const unsigned = image("d0000000-0000-4000-8000-0000000000e2");
        attachments.links.subscribe([unsigned]);

        attachments.stop();
        await settle();

        expect(h.requests.map(r => r.isAborted)).toEqual([true, true]);
        expect(tray.files.map(f => [f.status, f.failure])).toEqual([["uploading", null], ["uploading", null]]);
        expect(h.revoked).toEqual([copy]);
        expect(attachments.links.linkOf(unsigned)).toBeNull();
        expect(h.timers).toEqual([]);

        // a late answer changes nothing
        h.requests[1].respond(200);
        await h.advance(20 * 60 * 1000);
        expect(tray.files.map(f => f.status)).toEqual(["uploading", "uploading"]);
        expect(h.signs).toHaveLength(1);
    });
});

describe("canAttach", () => {
    test("files are offered only once the platform has answered its limits for them", () => {
        expect(canAttach(limits)).toBe(true);
        expect(canAttach({ ...limits, attachment_types: [] })).toBe(false);
        expect(canAttach({ ...limits, attachment_max_files: 0 })).toBe(false);
        expect(canAttach({ ...limits, attachment_max_bytes: 0 })).toBe(false);
    });
});
