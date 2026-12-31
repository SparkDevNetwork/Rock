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
// A message's files, mounted: photos in a grid that holds its size before anything loads, other
// files as cards that download under their own names, and a viewer over the chat for the photos.
import { readFileSync } from "fs";
import { join } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick, reactive } from "vue";
import Attachments from "../../../../../src/Communication/Chat/ChatShell/components/attachments.partial.obs";
import { fileOpenerKey } from "../../../../../src/Communication/Chat/ChatReports/fileOpener.partial";
import InlineNotice from "../../../../../src/Communication/Chat/ChatShell/ui/inlineNotice.partial.obs";
import { AttachmentTray, attachmentViewsKey, createAttachments, TrayFile } from "../../../../../src/Communication/Chat/ChatShell/composables/useAttachments.partial";
import { AttachmentItem, FileItem, GifItem } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { pageRevealKey } from "../../../../../src/Communication/Chat/ChatShell/pageLoad.partial";
import { providedSession, SessionShape } from "../sessionShapes";
import { fakeCodec, harness, Harness, picked, projectUrl, settle, tenant } from "../attachmentFakes";

function image(n: number, extra: Partial<FileItem> = {}): FileItem {
    const id = `d0000000-0000-4000-8000-${String(n).padStart(12, "0")}`;
    return { id, key: `${tenant}/${id}`, kind: "image", name: `photo-${n}.jpg`, size: 1000, type: "image/jpeg", width: 800, height: 600, ...extra };
}

function file(n: number, name: string, size = 1_400_000): FileItem {
    const id = `d0000000-0000-4000-8000-${String(n).padStart(12, "0")}`;
    return { id, key: `${tenant}/${id}`, kind: "file", name, size, type: "application/pdf", width: null, height: null };
}

function gif(n: number, extra: Partial<GifItem> = {}): GifItem {
    const id = `e0000000-0000-4000-8000-${String(n).padStart(12, "0")}`;
    return { id, kind: "gif", slug: `slug-${n}`, title: `Thank you dance ${n}`, url: `https://static.klipy.com/ii/md/${n}.mp4?v=2`, still: `https://static.klipy.com/ii/md/${n}.jpg`, width: 498, height: 280, ...extra };
}

let wrapper: VueWrapper | null = null;
let shell: HTMLElement | null = null;

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    shell?.remove();
    shell = null;
});

/** Mounts a message's files inside a chat shell, as a row draws them, with the session's link cache. */
async function mountFiles(items: AttachmentItem[], h: Harness = harness(), props: Record<string, unknown> = {}, session: SessionShape = {}): Promise<{ wrapper: VueWrapper, h: Harness }> {
    shell = document.createElement("div");
    shell.className = "chat-shell";
    document.body.appendChild(shell);
    const attachments = createAttachments(h.dependencies);
    wrapper = mount(Attachments, {
        props: { items, ...props },
        attachTo: shell,
        global: { provide: { ...providedSession(session), [attachmentViewsKey as symbol]: attachments } }
    });
    await settle();
    await nextTick();
    return { wrapper, h };
}

describe("a page's own way to open files", () => {
    const opener = { canOpen: () => true, open: jest.fn(), problems: {} };
    const openers = "[data-testid='attachment-open']";

    test("makes each name a button outside the chat, and the names stay plain without one", () => {
        const items = [image(1), file(2, "list.pdf")];
        wrapper = mount(Attachments, { props: { items }, global: { provide: { [fileOpenerKey as symbol]: opener } } });
        expect(wrapper.findAll(openers).map(one => one.text())).toEqual(["photo-1.jpg", "list.pdf"]);
        wrapper.unmount();

        wrapper = mount(Attachments, { props: { items } });
        expect(wrapper.findAll("[data-testid='attachment-summary']")).toHaveLength(2);
        expect(wrapper.findAll("button, a")).toHaveLength(0);
    });

    test("changes nothing inside the chat, which has links of its own", async () => {
        const { wrapper } = await mountFiles([image(1), file(2, "list.pdf")]);

        expect(wrapper.find("[data-testid='attachment-summary']").exists()).toBe(false);
        expect(wrapper.find(openers).exists()).toBe(false);
        expect(wrapper.findAll("[data-testid='attachment-image']")).toHaveLength(1);
        expect(wrapper.findAll("[data-testid='attachment-file']")).toHaveLength(1);
    });
});

describe("a photo's blurred preview", () => {
    const preview = "data:image/webp;base64,UklGRhYAAABXRUJQVlA4IAoAAAAwAQCdASoBAAEAAkA=";

    /** Holds every decode until the test lets it go, so a photo's wait is seen. */
    function holdDecodes(): { release: () => void, restore: () => void } {
        const decodes: Array<() => void> = [];
        const original = Object.getOwnPropertyDescriptor(HTMLImageElement.prototype, "decode");
        HTMLImageElement.prototype.decode = () => new Promise<void>(resolve => decodes.push(resolve));
        return {
            release: () => decodes.forEach(resolve => resolve()),
            restore: () => {
                if (original) {
                    Object.defineProperty(HTMLImageElement.prototype, "decode", original);
                }
                else {
                    delete (HTMLImageElement.prototype as { decode?: unknown }).decode;
                }
            }
        };
    }

    // The photo's shape and colours are on screen from the first frame; the photo sharpens over
    // it once decoded.
    test("is drawn at once under the photo, decorative, and stays while the photo is held", async () => {
        const decodes = holdDecodes();
        try {
            const { wrapper } = await mountFiles([image(1, { preview })]);
            const tile = wrapper.get("[data-testid='attachment-image']");
            const blur = tile.get("[data-testid='attachment-preview']");

            expect(blur.attributes("src")).toBe(preview);
            expect(blur.attributes("alt")).toBe("");
            expect(blur.attributes("aria-hidden")).toBe("true");
            const photo = tile.get("[data-testid='attachment-photo']");
            expect(photo.classes()).toContain("chat-img-hold");

            decodes.release();
            await settle();
            expect(photo.classes()).not.toContain("chat-img-hold");
            expect(photo.classes()).toContain("chat-img-in");
        }
        finally {
            decodes.restore();
        }
    });

    // Before any link is signed the tile already shows the photo's shape and colours.
    test("is drawn before the photo has a link, so the tile is never empty while it is signed", () => {
        const attachments = createAttachments(harness().dependencies);
        wrapper = mount(Attachments, {
            props: { items: [image(1, { preview })] },
            global: { provide: { [attachmentViewsKey as symbol]: attachments } }
        });
        const tile = wrapper.get("[data-testid='attachment-image']");

        expect(tile.find("[data-testid='attachment-photo']").exists()).toBe(false);
        expect(tile.get("[data-testid='attachment-preview']").attributes("src")).toBe(preview);
    });

    // A photo the page sent is on screen already, so its message being stored and its link signed
    // change nothing drawn: the same element, from the same copy, until the row goes.
    test("stays, with the photo over it, as the sent row is stored and its link is signed, and the copy goes with the row", async () => {
        const decodes = holdDecodes();
        try {
            const codec = fakeCodec();
            const h = harness(codec);
            const photo = picked("p.jpg", "image/jpeg");
            codec.sizes.set(photo, { width: 400, height: 300 });
            const attachments = createAttachments(h.dependencies);
            const channel = "c0000001-0000-4000-8000-000000000000";
            attachments.trayFor(channel, channel).add([photo]);
            await settle();
            h.requests[0].respond(200);
            await settle();
            const [sent] = attachments.take(channel) ?? [];
            const copy = attachments.localCopyOf(sent.id);
            expect(copy).toMatch(/^blob:/);

            shell = document.createElement("div");
            shell.className = "chat-shell";
            document.body.appendChild(shell);
            wrapper = mount(Attachments, {
                props: { items: [{ ...sent, preview }], isPending: true },
                attachTo: shell,
                global: { provide: { [attachmentViewsKey as symbol]: attachments } }
            });
            await settle();
            expect(wrapper.get("[data-testid='attachment-photo']").attributes("src")).toBe(copy);
            expect(wrapper.get("[data-testid='attachment-preview']").attributes("src")).toBe(preview);
            const drawn = wrapper.get("[data-testid='attachment-photo']").element;

            attachments.release([sent]);
            await wrapper.setProps({ isPending: false });
            await settle();
            expect(h.signs).toHaveLength(1);
            expect(attachments.links.linkOf(sent)?.url).toContain(`${projectUrl}/storage/v1/object/sign/`);
            expect(wrapper.get("[data-testid='attachment-photo']").element).toBe(drawn);
            expect(drawn.getAttribute("src")).toBe(copy);
            expect(h.revoked).toEqual([]);

            // the message read again draws the same photo in the same moment, and still has it
            await wrapper.setProps({ items: [{ ...sent, preview }] });
            await settle();
            expect(drawn.getAttribute("src")).toBe(copy);
            expect(h.revoked).toEqual([]);

            wrapper.unmount();
            wrapper = null;
            await settle();
            expect(h.revoked).toEqual([copy]);
            expect(attachments.localCopyOf(sent.id)).toBeNull();
        }
        finally {
            decodes.restore();
        }
    });

    // A blurred stand-in never outlives a photo that cannot be drawn: the tile says what it says
    // without a photo, never a picture the reader cannot open.
    test("is dropped once the photo fails to load", async () => {
        const { wrapper } = await mountFiles([image(1, { preview })]);
        expect(wrapper.find("[data-testid='attachment-preview']").exists()).toBe(true);

        await wrapper.get("[data-testid='attachment-photo']").trigger("error");

        expect(wrapper.find("[data-testid='attachment-preview']").exists()).toBe(false);
    });

    test("a photo sent before previews keeps the neutral tile, with no preview drawn", async () => {
        const { wrapper } = await mountFiles([image(1)]);

        expect(wrapper.find("[data-testid='attachment-preview']").exists()).toBe(false);
    });

    // The first screen's reveal waits, within its grace, for what the history page carries: the
    // previews. It never waits for a photo, whose link is signed after the page, so a slow signing
    // delays the photo's sharpening, never the screen.
    test("on the first load, the page's reveal waits for the preview's decode and never for the photo's", async () => {
        const decodes = holdDecodes();
        try {
            const held: Array<Promise<unknown>> = [];
            const state = reactive({ isReleased: false });
            const page = { state, holdFace: (decoded: Promise<unknown>) => held.push(decoded) };
            const attachments = createAttachments(harness().dependencies);
            wrapper = mount(Attachments, {
                props: { items: [image(1, { preview })] },
                global: { provide: { [attachmentViewsKey as symbol]: attachments, [pageRevealKey as symbol]: page } }
            });
            await settle();
            await nextTick();

            expect(wrapper.find("[data-testid='attachment-photo']").exists()).toBe(true);
            expect(held).toHaveLength(1);
            expect(wrapper.get("[data-testid='attachment-preview']").classes()).toContain("chat-img-hold");
        }
        finally {
            decodes.restore();
        }
    });

    // A preview is only ever a data URL of a webp or jpeg; anything else the wire carries is not drawn.
    test.each(["https://elsewhere.example/a.webp", "data:image/svg+xml;base64,PHN2Zz4=", "javascript:alert(1)"])("a preview that is not a webp or jpeg data URL (%s) is not drawn", async bad => {
        const { wrapper } = await mountFiles([image(1, { preview: bad })]);

        expect(wrapper.find("[data-testid='attachment-preview']").exists()).toBe(false);
    });

    // The photo fades in from nothing, so whatever is under it shows through its fade: the preview
    // and the tile's fill stay whole for the fade's length, and the photo sharpens over them, never
    // over the row behind. Both go after it, so a photo with clear areas ends on the row alone. Only
    // a photo that loaded clears the fill: one that failed keeps its neutral tile.
    test("is drawn blurred and stays whole through the photo's fade, then goes with the tile's fill, which only a loaded photo clears", () => {
        const file = "components/attachments.partial.obs";
        expect(ruleOf(file, ".chat-attach-blur")["filter"]).toMatch(/^blur\(/);
        expect(ruleOf(file, ".chat-attach-blur")["transition"]).toBe("opacity var(--chat-d-img-in) var(--chat-ease-state) var(--chat-d-img-in)");
        expect(ruleOf(file, ".chat-attach-pic:has(> .chat-attach-shot:not(.chat-img-hold)) > .chat-attach-blur")["opacity"]).toBe("0");
        expect(ruleOf(file, ".chat-attach-tile")["transition"]).toBe("background-color var(--chat-d-img-in) var(--chat-ease-state) var(--chat-d-img-in)");
        expect(ruleOf(file, ".chat-attach-tile:has(> .chat-attach-pic > .chat-attach-shot:not(.chat-img-hold):not([data-broken]))")["background-color"]).toBe("transparent");
        expect(ruleOf(file, ".chat-attach-tile:has(> .chat-attach-pic > .chat-attach-shot:not(.chat-img-hold))")).toEqual({});
    });

    // The reveal shows a broken photo as the browser draws one, so being shown is not being loaded;
    // the photo itself says it failed, which keeps its tile's fill.
    test("a photo that failed to load is marked as failed, and one that has not is not", async () => {
        const { wrapper } = await mountFiles([image(1, { preview }), image(2)]);
        const [failed, fine] = wrapper.findAll("[data-testid='attachment-photo']");

        await failed.trigger("error");

        expect(failed.attributes("data-broken")).toBe("true");
        expect(fine.attributes("data-broken")).toBeUndefined();
    });

    // The tile is still while it waits (the loading rule): its photo sits in the picture's own
    // layer, never as the tile's direct child that the old pulse looked for.
    test("a held photo is never the tile's own child, so the tile does not pulse while it waits", async () => {
        const decodes = holdDecodes();
        try {
            const { wrapper } = await mountFiles([image(1, { preview })]);
            const photo = wrapper.get("[data-testid='attachment-photo']").element;

            expect(photo.parentElement?.classList.contains("chat-attach-pic")).toBe(true);
        }
        finally {
            decodes.restore();
        }
    });
});

describe("the photo grid", () => {
    test.each([
        [1, "1"],
        [2, "2"],
        [3, "3"],
        [4, "4+"],
        [6, "4+"]
    ])("%i photos lay out as %s", async (count, layout) => {
        const { wrapper } = await mountFiles(Array.from({ length: count }, (_, i) => image(i + 1)));

        const grid = wrapper.get("[data-testid='attachment-grid']");
        expect(grid.attributes("data-layout")).toBe(layout);
        expect(wrapper.findAll("[data-testid='attachment-image']")).toHaveLength(Math.min(count, 4));
    });

    test("photos past the fourth are counted on the fourth", async () => {
        const { wrapper } = await mountFiles(Array.from({ length: 6 }, (_, i) => image(i + 1)));

        expect(wrapper.get("[data-testid='attachment-more']").text()).toBe("+2");
    });

    test("a single photo holds its declared shape before it loads", async () => {
        const { wrapper } = await mountFiles([image(1, { width: 1200, height: 900 })]);

        const tile = wrapper.get("[data-testid='attachment-image']");
        expect((tile.element as HTMLElement).style.aspectRatio).toBe("1200 / 900");
        const img = tile.get("img");
        expect(img.attributes("width")).toBe("1200");
        expect(img.attributes("height")).toBe("900");
        expect(img.attributes("alt")).toBe("photo-1.jpg");
    });

    test("a photo smaller than the smallest tile stands in it at its own size, and one of a grid is a tile like the rest", async () => {
        const { wrapper } = await mountFiles([image(1, { width: 24, height: 24 })]);
        const grid = wrapper.get("[data-testid='attachment-grid']");
        expect((grid.element as HTMLElement).style.width).toBe("64px");
        expect(grid.attributes("data-small")).toBe("true");
        expect(ruleOf("components/attachments.partial.obs", ".chat-attach-grid[data-small] .chat-attach-pic > img")["object-fit"]).toBe("scale-down");
        wrapper.unmount();

        const pair = await mountFiles([image(1, { width: 24, height: 24 }), image(2)]);
        expect(pair.wrapper.get("[data-testid='attachment-grid']").attributes("data-small")).toBeUndefined();
    });

    // The grid alone owns a single photo's width, and its one column follows the grid. A tile
    // that carried a width of its own would stretch an auto column past the grid's clamp at phone
    // width, and the grid would cut the photo off instead of shrinking it. jsdom cannot lay out, so
    // this pins the cause; the browser cell measures the box.
    test("a single photo's tile carries only its shape, and the grid's one column follows the grid", async () => {
        const { wrapper } = await mountFiles([image(1, { width: 1200, height: 900 })]);

        const tile = wrapper.get("[data-testid='attachment-image']").element as HTMLElement;
        expect(tile.style.width).toBe("");
        expect((wrapper.get("[data-testid='attachment-grid']").element as HTMLElement).style.width).toBe("320px");
        expect(ruleOf("components/attachments.partial.obs", ".chat-attach-grid[data-layout=\"1\"]")["grid-template-columns"]).toBe("minmax(0, 1fr)");
    });

    // The image waits, hidden, in its held box until the browser has decoded it; one message's
    // photos reveal together.
    test("a message's photos stay hidden until all are decoded, then show together", async () => {
        const decodes: Array<() => void> = [];
        const original = Object.getOwnPropertyDescriptor(HTMLImageElement.prototype, "decode");
        HTMLImageElement.prototype.decode = () => new Promise<void>(resolve => decodes.push(resolve));

        try {
            const { wrapper } = await mountFiles([image(1), image(2)]);
            const images = wrapper.findAll("[data-testid='attachment-image'] img");

            expect(images).toHaveLength(2);
            expect(images.every(img => img.classes("chat-img-hold"))).toBe(true);

            decodes[0]();
            await settle();
            expect(images.every(img => img.classes("chat-img-hold"))).toBe(true);

            decodes[1]();
            await settle();
            expect(images.some(img => img.classes("chat-img-hold"))).toBe(false);
            expect(images.every(img => img.classes("chat-img-in"))).toBe(true);
        }
        finally {
            if (original) {
                Object.defineProperty(HTMLImageElement.prototype, "decode", original);
            }
            else {
                delete (HTMLImageElement.prototype as { decode?: unknown }).decode;
            }
        }
    });

    test("every photo on screen is linked in one batch, drawn from its signed link", async () => {
        const { wrapper, h } = await mountFiles([image(1), image(2)]);

        expect(h.signs).toHaveLength(1);
        expect(h.signs[0].body.paths).toEqual([image(1).key, image(2).key]);
        const [first] = wrapper.findAll("[data-testid='attachment-image'] img");
        expect(first.attributes("src")).toBe(`${projectUrl}/storage/v1/object/sign/chat-attachments/${image(1).key}?token=t-0001`);
    });

    test("a photo whose link was refused says it is unavailable rather than drawing a broken image", async () => {
        const h = harness();
        h.signAnswer.value = paths => paths.map(path => ({ path, signedURL: null, error: "not found" }));
        const { wrapper } = await mountFiles([image(1)], h);

        const tile = wrapper.get("[data-testid='attachment-image']");
        expect(tile.find("img").exists()).toBe(false);
        expect(tile.attributes("data-unavailable")).toBe("true");
        expect(tile.text()).toContain("Unavailable");
    });
});

describe("file cards", () => {
    test("a file shows its name and size and downloads under its own name", async () => {
        const { wrapper } = await mountFiles([file(1, "Q3 report #1.pdf")]);

        const card = wrapper.get("[data-testid='attachment-file']");
        expect(card.get("[data-testid='attachment-file-name']").text()).toBe("Q3 report #1.pdf");
        expect(card.get("[data-testid='attachment-file-size']").text()).toBe("1.3 MB");
        expect(card.element.tagName).toBe("A");
        expect(card.attributes("href")).toBe(`${projectUrl}/storage/v1/object/sign/chat-attachments/${file(1, "").key}?token=t-0001&download=Q3%20report%20%231.pdf`);
        expect(card.attributes("rel")).toBe("noopener");
        expect(card.attributes("aria-label")).toBe("Download Q3 report #1.pdf, 1.3 MB");
    });

    test("photos and files together draw the grid first, then the cards", async () => {
        const { wrapper } = await mountFiles([file(1, "a.pdf"), image(2), file(3, "b.pdf")]);

        const parts = wrapper.findAll("[data-testid='attachment-grid'], [data-testid='attachment-file']").map(part => part.attributes("data-testid"));
        expect(parts).toEqual(["attachment-grid", "attachment-file", "attachment-file"]);
    });
});

// Outside the chat there is no link to a file's bytes, as on a moderator's case page: each photo
// and file is its summary alone, still, and nothing offers to open what cannot be opened.
describe("files with nothing to open them", () => {
    const preview = "data:image/webp;base64,UklGRhYAAABXRUJQVlA4IAoAAAAwAQCdASoBAAEAAkA=";

    function mountBare(items: AttachmentItem[]): VueWrapper {
        wrapper = mount(Attachments, { props: { items } });
        return wrapper;
    }

    test("a photo shows its preview plainly beside its name and size, never as a tile waiting for its photo", () => {
        const w = mountBare([image(1, { preview, size: 2_400_000 })]);

        expect(w.find("[data-testid='attachment-grid']").exists()).toBe(false);
        expect(w.find("[data-testid='attachment-image']").exists()).toBe(false);
        expect(w.find(".chat-attach-blur").exists()).toBe(false);
        const summary = w.get("[data-testid='attachment-summary']");
        const shown = summary.get("[data-testid='attachment-summary-preview']");
        expect(shown.attributes("src")).toBe(preview);
        expect(shown.classes()).not.toContain("chat-img-hold");
        expect(summary.get("[data-testid='attachment-file-name']").text()).toBe("photo-1.jpg");
        expect(summary.get("[data-testid='attachment-file-size']").text()).toBe("2.3 MB");
    });

    test("a photo without a preview and a file show their names and sizes, in the order sent", () => {
        const w = mountBare([file(1, "Q3 report.pdf"), image(2)]);

        const summaries = w.findAll("[data-testid='attachment-summary']");
        expect(summaries.map(s => s.get("[data-testid='attachment-file-name']").text())).toEqual(["Q3 report.pdf", "photo-2.jpg"]);
        expect(summaries[1].find("[data-testid='attachment-summary-preview']").exists()).toBe(false);
    });

    test("nothing offers to open, zoom or download", () => {
        const w = mountBare([image(1, { preview }), file(2, "a.pdf")]);

        expect(w.findAll("button, a")).toHaveLength(0);
        expect(w.find("[data-testid='attachment-file']").exists()).toBe(false);
        expect(w.find(".chat-attach-file-get").exists()).toBe(false);
        expect(w.findAll("[data-testid='attachment-summary']").every(s => s.element.tagName === "SPAN")).toBe(true);
    });
});

/**
 * Records clicks on the page and on detached download links, including any held back. jsdom
 * has no navigation, so each is held back once recorded; a card clicked over and over is taken off
 * the page after a few, so a loop ends and fails rather than hanging the run.
 */
function recordClicks(card: Element): Array<{ href: string | null, isPrevented: boolean, ctrlKey: boolean, button: number }> & { stop: () => void } {
    const clicks: Array<{ href: string | null, isPrevented: boolean, ctrlKey: boolean, button: number }> = [];
    const record = (event: Event): void => {
        const mouse = event as MouseEvent;
        clicks.push({ href: (event.target as Element).closest("a")?.getAttribute("href") ?? null, isPrevented: event.defaultPrevented, ctrlKey: mouse.ctrlKey, button: mouse.button });
        event.preventDefault();
        if (clicks.length > 5) {
            card.remove();
        }
    };
    document.addEventListener("click", record);
    const click = HTMLAnchorElement.prototype.click;
    const replay = jest.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
        if (!this.isConnected) {
            this.addEventListener("click", record, { once: true });
        }
        click.call(this);
    });
    return Object.assign(clicks, { stop: () => {
        document.removeEventListener("click", record);
        replay.mockRestore();
    } });
}

/**
 * The tab slept past a card's link's end: time moved on and no timer ran, so the card still holds
 * the link it had, as a browser holding back a hidden tab's timers leaves it.
 */
function sleepPastEnd(h: Harness): void {
    h.now.value += 6 * 60 * 1000;
}

describe("links over time", () => {
    test("a row's links are renewed before they end while it is mounted, its card taking the new one and its photo staying as drawn, and stop once it is gone", async () => {
        const { wrapper: row, h } = await mountFiles([image(1), file(2, "a.pdf")]);
        const photo = row.get("[data-testid='attachment-photo']").element;
        const drawnFrom = photo.getAttribute("src");
        expect(h.signs).toHaveLength(1);

        h.signAnswer.value = paths => paths.map(path => ({ path, signedURL: `/object/sign/chat-attachments/${path}?token=renewed`, error: null }));
        await h.advance(4 * 60 * 1000 + 30 * 1000);
        await nextTick();

        expect(h.signs).toHaveLength(2);
        expect(h.signs[1].body.paths).toEqual([image(1).key, file(2, "").key]);
        expect(row.get("[data-testid='attachment-photo']").element).toBe(photo);
        expect(photo.getAttribute("src")).toBe(drawnFrom);
        expect(row.get("[data-testid='attachment-file']").attributes("href")).toContain("token=renewed");

        row.unmount();
        wrapper = null;
        await h.advance(60 * 60 * 1000);
        expect(h.signs).toHaveLength(2);
        expect(h.timers).toEqual([]);
    });

    test("a photo whose address stopped working draws from the renewed link, keeping its preview", async () => {
        const preview = "data:image/webp;base64,UklGRhYAAABXRUJQVlA4IAoAAAAwAQCdASoBAAEAAkA=";
        const { wrapper: row, h } = await mountFiles([image(1, { preview })]);
        h.signAnswer.value = paths => paths.map(path => ({ path, signedURL: `/object/sign/chat-attachments/${path}?token=renewed`, error: null }));
        await h.advance(4 * 60 * 1000 + 30 * 1000);

        await row.get("[data-testid='attachment-photo']").trigger("error");

        expect(row.get("[data-testid='attachment-photo']").attributes("src")).toContain("token=renewed");
        expect(row.get("[data-testid='attachment-photo']").attributes("data-broken")).toBeUndefined();
        expect(row.find("[data-testid='attachment-preview']").exists()).toBe(true);
    });

    test("a photo whose only address failed draws from the next link signed, and is whole again once that loads", async () => {
        const { wrapper: row, h } = await mountFiles([image(1)]);
        await row.get("[data-testid='attachment-photo']").trigger("error");
        expect(row.get("[data-testid='attachment-photo']").attributes("data-broken")).toBe("true");

        h.signAnswer.value = paths => paths.map(path => ({ path, signedURL: `/object/sign/chat-attachments/${path}?token=renewed`, error: null }));
        await h.advance(4 * 60 * 1000 + 30 * 1000);
        await nextTick();
        expect(row.get("[data-testid='attachment-photo']").attributes("src")).toContain("token=renewed");

        await row.get("[data-testid='attachment-photo']").trigger("load");
        expect(row.get("[data-testid='attachment-photo']").attributes("data-broken")).toBeUndefined();
    });

    test("a photo the person may no longer read goes as its link is refused", async () => {
        const { wrapper: row, h } = await mountFiles([image(1)]);
        h.signAnswer.value = paths => paths.map(path => ({ path, signedURL: null, error: "not found" }));
        await h.advance(4 * 60 * 1000 + 30 * 1000);
        await nextTick();

        expect(row.find("[data-testid='attachment-photo']").exists()).toBe(false);
        expect(row.get("[data-testid='attachment-image']").text()).toContain("Unavailable");
    });

    // The browser opens whatever href the card holds for a gesture the chat cannot follow up (a
    // middle click, the context menu), so the card asks for a fresh link as the person's pointer or
    // focus reaches it, before any gesture is made.
    test.each(["pointerenter", "focus", "touchstart"])("a card reached by %s as its link nears its end is given a fresh link before any click", async gesture => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']");

        const working = h.signAnswer.value;
        h.signAnswer.value = () => {
            throw new TypeError("Failed to fetch");
        };
        await h.advance(4 * 60 * 1000 + 5 * 1000);
        h.signAnswer.value = paths => working(paths).map(item => ({ ...item, signedURL: `${item.signedURL}-fresh` }));
        const signed = h.signs.length;

        card.element.dispatchEvent(new Event(gesture));
        await settle();
        await nextTick();

        expect(h.signs).toHaveLength(signed + 1);
        expect(card.attributes("href")).toContain("-fresh&download=a.pdf");

        // a card with a good link is not signed again
        card.element.dispatchEvent(new Event(gesture));
        await settle();
        expect(h.signs).toHaveLength(signed + 1);
    });

    test("a card whose fresh signing fails as the pointer reaches it keeps the link it has", async () => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']");

        h.signAnswer.value = () => {
            throw new TypeError("Failed to fetch");
        };
        await h.advance(4 * 60 * 1000 + 5 * 1000);

        card.element.dispatchEvent(new Event("pointerenter"));
        await settle();
        await nextTick();

        expect(card.attributes("href")).toContain("token=t-0001&download=a.pdf");
    });

    test.each(["offline", "host unreachable", "connection reset", "refused"])("a file press when %s leaves chat open with one notice", async cause => {
        const h = harness();
        h.dependencies.fetch = jest.fn(async () => {
            if (cause === "refused") {
                return { ok: false, status: 403 } as Response;
            }
            throw new TypeError(cause);
        });
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element as HTMLAnchorElement;
        const clicks = recordClicks(card);
        try {
            expect(h.dependencies.fetch).not.toHaveBeenCalled();
            card.click();
            await settle();
            expect(clicks.map(c => c.isPrevented)).toEqual([true]);
            expect(h.dependencies.fetch).toHaveBeenCalledWith(card.href, expect.objectContaining({ method: "HEAD" }));
            expect(h.dependencies.onDownloadFailed).toHaveBeenCalledTimes(1);
        }
        finally {
            clicks.stop();
        }
    });

    test.each(["frames forbidden", "row gone", "list replaced"])("one held press replays the checked link once with %s", async change => {
        const h = harness();
        let release!: (response: Response) => void;
        h.dependencies.fetch = jest.fn(() => new Promise<Response>(resolve => release = resolve));
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element as HTMLAnchorElement;
        const clicks = recordClicks(card);
        const url = card.href;
        try {
            card.click();
            card.click();
            expect(clicks.map(c => c.isPrevented)).toEqual([true, true]);
            expect(h.dependencies.fetch).toHaveBeenCalledTimes(1);
            if (change === "row gone") {
                await wrapper.setProps({ items: [] });
            }
            if (change === "list replaced") {
                await wrapper.setProps({ items: [file(2, "b.pdf")] });
            }
            release({ ok: true } as Response);
            await settle();
            expect(clicks.map(c => c.isPrevented)).toEqual([true, true, false]);
            expect(clicks[2].href).toBe(url);
            expect(document.querySelector("iframe")).toBeNull();
            expect(h.dependencies.onDownloadFailed).not.toHaveBeenCalled();
        }
        finally {
            clicks.stop();
        }
    });

    test.each([false, true])("desktop keeps the original anchor with no header check, expired %s", async expired => {
        const { wrapper, h } = await mountFiles([file(1, "a.pdf")]);
        const card = wrapper.get("[data-testid='attachment-file']").element as HTMLAnchorElement;
        const clicks = recordClicks(card);
        const onCard = jest.fn();
        card.addEventListener("click", onCard);
        Object.defineProperty(window, "rockChatDesktop", { value: {}, configurable: true });
        try {
            if (expired) {
                sleepPastEnd(h);
            }
            card.click();
            await settle();
            expect(clicks.map(c => c.isPrevented)).toEqual(expired ? [true, false] : [false]);
            expect(onCard).toHaveBeenCalledTimes(clicks.length);
            expect(h.dependencies.fetch).not.toHaveBeenCalled();
        }
        finally {
            delete window.rockChatDesktop;
            clicks.stop();
        }
    });

    // A link in its last minute still works even when renewal fails.
    test.each([
        ["a plain click", {}],
        ["a ctrl-click", { ctrlKey: true }],
        ["a command-click", { metaKey: true }],
        ["a shift-click", { shiftKey: true }]
    ])("%s on a card whose link is near its end but still works uses the link the card holds", async (_, modifiers) => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element;
        const clicks = recordClicks(card);

        try {
            h.signAnswer.value = () => {
                throw new TypeError("Failed to fetch");
            };
            await h.advance(4 * 60 * 1000 + 5 * 1000);
            const signed = h.signs.length;

            card.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true, ...modifiers }));
            await settle();
            await nextTick();
            await settle();

            const plain = Object.keys(modifiers).length === 0;
            expect(clicks.map(c => c.isPrevented)).toEqual(plain ? [true, false] : [false]);
            expect(h.dependencies.fetch).toHaveBeenCalledTimes(plain ? 1 : 0);
            expect(clicks[clicks.length - 1].href).toContain("token=t-0001&download=a.pdf");
            expect(h.signs).toHaveLength(signed);
        }
        finally {
            clicks.stop();
        }
    });

    test.each([1, 2])("a card clicked with mouse button %i while its link still works is left to the browser", async button => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element;

        h.signAnswer.value = () => {
            throw new TypeError("Failed to fetch");
        };
        await h.advance(4 * 60 * 1000 + 5 * 1000);

        expect(card.dispatchEvent(new MouseEvent("auxclick", { bubbles: true, cancelable: true, button }))).toBe(true);
    });

    // A tab the browser held back, or a computer that slept, keeps drawing a card whose link ended
    // with no timer run to say so. A plain click on it waits for a fresh link and is followed from
    // it, in the same tab, which a download needs anyway.
    test("a card clicked after its link ended unseen waits for a fresh link, then downloads from it", async () => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element;
        const clicks = recordClicks(card);

        try {
            sleepPastEnd(h);
            expect(card.getAttribute("href")).toContain("token=t-0001");
            const working = h.signAnswer.value;
            h.signAnswer.value = paths => working(paths).map(item => ({ ...item, signedURL: `${item.signedURL}-fresh` }));
            const signed = h.signs.length;

            card.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true }));
            await settle();
            await nextTick();
            await settle();

            expect(h.signs).toHaveLength(signed + 1);
            expect(clicks.map(c => c.isPrevented)).toEqual([true, false]);
            expect(clicks[1].href).toContain("-fresh&download=a.pdf");
            expect(h.dependencies.fetch).toHaveBeenCalledWith(clicks[1].href, expect.objectContaining({ method: "HEAD" }));
        }
        finally {
            clicks.stop();
        }
    });

    // A click made after an await is not the person's to the browser, which may block or misread
    // a new tab opened from it, so a gesture that asks for one is never made again for them: it is
    // held, the card takes its fresh link, and the person's next gesture opens it.
    test("a card ctrl-clicked after its link ended unseen is held and given a fresh link, with no click made in the person's name", async () => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element;
        const clicks = recordClicks(card);

        try {
            sleepPastEnd(h);
            const working = h.signAnswer.value;
            h.signAnswer.value = paths => working(paths).map(item => ({ ...item, signedURL: `${item.signedURL}-fresh` }));

            card.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true, ctrlKey: true }));
            await settle();
            await nextTick();
            await settle();

            expect(clicks.map(c => c.isPrevented)).toEqual([true]);
            expect(wrapper.get("[data-testid='attachment-file']").attributes("href")).toContain("-fresh&download=a.pdf");
        }
        finally {
            clicks.stop();
        }
    });

    test("a card middle clicked after its link ended unseen is held and given a fresh link, with no click made in the person's name", async () => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element;
        const clicks = recordClicks(card);

        try {
            sleepPastEnd(h);
            const working = h.signAnswer.value;
            h.signAnswer.value = paths => working(paths).map(item => ({ ...item, signedURL: `${item.signedURL}-fresh` }));

            const isAllowed = card.dispatchEvent(new MouseEvent("auxclick", { bubbles: true, cancelable: true, button: 1 }));
            await settle();
            await nextTick();
            await settle();

            expect(isAllowed).toBe(false);
            expect(clicks).toHaveLength(0);
            expect(wrapper.get("[data-testid='attachment-file']").attributes("href")).toContain("-fresh&download=a.pdf");
        }
        finally {
            clicks.stop();
        }
    });

    test("a card double clicked after its link ended unseen signs once and downloads once", async () => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element;
        const clicks = recordClicks(card);

        try {
            sleepPastEnd(h);
            const working = h.signAnswer.value;
            h.signAnswer.value = paths => working(paths).map(item => ({ ...item, signedURL: `${item.signedURL}-fresh` }));
            const signed = h.signs.length;

            card.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true }));
            card.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true }));
            await settle();
            await nextTick();
            await settle();

            expect(h.signs).toHaveLength(signed + 1);
            // both of the person's clicks held back, then the one follow from the fresh link
            expect(clicks.map(c => c.isPrevented)).toEqual([true, true, false]);
            expect(clicks[2].href).toContain("-fresh&download=a.pdf");
        }
        finally {
            clicks.stop();
        }
    });

    test("a card clicked after its link ended unseen, whose fresh signing fails, never opens the ended link", async () => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element;
        const clicks = recordClicks(card);

        try {
            sleepPastEnd(h);
            h.signAnswer.value = () => {
                throw new TypeError("Failed to fetch");
            };
            const signed = h.signs.length;

            card.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true }));
            await settle();
            await nextTick();
            await settle();

            expect(h.signs.length).toBeLessThanOrEqual(signed + 1);
            expect(clicks.map(c => c.isPrevented)).toEqual([true]);
        }
        finally {
            clicks.stop();
        }
    });

    test("a card clicked after its link ended unseen, with no session to sign by, asks once and opens nothing", async () => {
        const h = harness();
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);
        const card = wrapper.get("[data-testid='attachment-file']").element;
        const clicks = recordClicks(card);

        try {
            let asks = 0;
            h.dependencies.currentToken = () => {
                asks++;
                return null;
            };
            sleepPastEnd(h);

            card.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true }));
            await settle();
            await nextTick();
            await settle();

            expect(asks).toBe(1);
            expect(clicks.map(c => c.isPrevented)).toEqual([true]);
        }
        finally {
            clicks.stop();
        }
    });

    test("a file card still being sent is plain text read by its visible name, with no label of its own", async () => {
        const { wrapper } = await mountFiles([file(1, "a.pdf")], harness(), { isPending: true });

        const card = wrapper.get("[data-testid='attachment-file']");
        expect(card.element.tagName).toBe("SPAN");
        expect(card.attributes("aria-label")).toBeUndefined();
        expect(card.attributes("rel")).toBeUndefined();
    });

    // What is sent looks final from Enter: the card draws its download arrow while still being
    // sent, so the answer that makes it a link changes nothing a person sees.
    test("a file card still being sent draws its download arrow, as it will once sent", async () => {
        const { wrapper } = await mountFiles([file(1, "a.pdf")], harness(), { isPending: true });

        expect(wrapper.get("[data-testid='attachment-file']").find(".chat-attach-file-get").exists()).toBe(true);
    });

    test("a file card whose link is refused is plain text, with no label and no link relation", async () => {
        const h = harness();
        h.signAnswer.value = paths => paths.map(path => ({ path, signedURL: null, error: "Either the object does not exist or you do not have access to it" }));
        const { wrapper } = await mountFiles([file(1, "a.pdf")], h);

        const card = wrapper.get("[data-testid='attachment-file']");
        expect(card.element.tagName).toBe("SPAN");
        expect(card.attributes("aria-label")).toBeUndefined();
        expect(card.attributes("rel")).toBeUndefined();
    });
});

describe("the viewer", () => {
    test("opens on the photo chosen, steps with the arrow keys, closes on Escape and gives focus back", async () => {
        const { wrapper } = await mountFiles([image(1), image(2), image(3)]);
        const tiles = wrapper.findAll("[data-testid='attachment-image']");
        (tiles[1].element as HTMLElement).focus();

        await tiles[1].trigger("click");
        await nextTick();
        await nextTick();

        const viewer = (): HTMLImageElement | null => document.querySelector("[data-testid='attachment-viewer-image']");
        expect(viewer()?.getAttribute("alt")).toBe("photo-2.jpg");
        expect(document.querySelector("[data-testid='dialog'] .chat-dialog-title")?.textContent).toBe("photo-2.jpg");
        expect(document.querySelector("[data-testid='attachment-viewer-count']")?.textContent).toBe("2 of 3");
        // on the viewer itself, so its keys ring none of its buttons
        expect(document.activeElement).toBe(document.querySelector("[data-testid='dialog']"));

        document.querySelector("[data-testid='dialog']")?.dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowRight", bubbles: true }));
        await nextTick();
        expect(viewer()?.getAttribute("alt")).toBe("photo-3.jpg");

        // the last steps on to the first
        document.querySelector("[data-testid='dialog']")?.dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowRight", bubbles: true }));
        await nextTick();
        expect(viewer()?.getAttribute("alt")).toBe("photo-1.jpg");

        document.querySelector("[data-testid='dialog']")?.dispatchEvent(new KeyboardEvent("keydown", { key: "ArrowLeft", bubbles: true }));
        await nextTick();
        expect(viewer()?.getAttribute("alt")).toBe("photo-3.jpg");

        document.querySelector("[data-testid='dialog']")?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true }));
        await nextTick();
        await nextTick();
        expect(viewer()).toBeNull();
        expect(document.activeElement).toBe(tiles[1].element);
    });

    test("offers the photo's download under its name, and next and previous only with more than one", async () => {
        const { wrapper } = await mountFiles([image(1)]);

        await wrapper.get("[data-testid='attachment-image']").trigger("click");
        await nextTick();
        await nextTick();

        const download = document.querySelector<HTMLAnchorElement>("[data-testid='attachment-viewer-download']");
        expect(download?.getAttribute("href")).toBe(`${projectUrl}/storage/v1/object/sign/chat-attachments/${image(1).key}?token=t-0001&download=photo-1.jpg`);
        expect(download?.getAttribute("aria-label")).toBe("Download photo-1.jpg");
        expect(document.querySelector("[data-testid='attachment-viewer-next']")).toBeNull();
        expect(document.querySelector("[data-testid='attachment-viewer-prev']")).toBeNull();
    });

    test("a press on the scrim outside the photo closes it", async () => {
        const { wrapper } = await mountFiles([image(1), image(2)]);

        await wrapper.get("[data-testid='attachment-image']").trigger("click");
        await nextTick();
        await nextTick();
        const scrim = document.querySelector<HTMLElement>("[data-testid='dialog-scrim']");
        scrim?.dispatchEvent(new MouseEvent("mousedown", { bubbles: true }));
        scrim?.dispatchEvent(new MouseEvent("click", { bubbles: true }));
        await nextTick();
        await nextTick();

        expect(document.querySelector("[data-testid='attachment-viewer-image']")).toBeNull();
    });
});

describe("the viewer on a phone", () => {
    async function openOnPhone(count: number, at: number): Promise<void> {
        const files = Array.from({ length: count }, (_each, index) => image(index + 1));
        const { wrapper } = await mountFiles(files, harness(), {}, { isPhone: true });
        await wrapper.findAll("[data-testid='attachment-image']")[at].trigger("click");
        await nextTick();
        await nextTick();
    }

    const part = <T extends HTMLElement>(name: string): T | null => document.querySelector<T>(`[data-testid='attachment-viewer-${name}']`);

    /** A finger down, along and up, as the browser tells it. */
    async function draw(points: [number, number][], options: { type?: string, isCancelled?: boolean } = {}): Promise<void> {
        const send = (name: string, [x, y]: [number, number], at: number): void => {
            const event = new MouseEvent(name, { bubbles: true, clientX: x, clientY: y });
            Object.defineProperties(event, { pointerId: { value: 1 }, isPrimary: { value: true }, pointerType: { value: options.type ?? "touch" }, timeStamp: { value: at } });
            part("stage")!.dispatchEvent(event);
        };
        points.forEach((point, index) => send(index === 0 ? "pointerdown" : "pointermove", point, 1000 + index * 200));
        send(options.isCancelled ? "pointercancel" : "pointerup", points[points.length - 1], 1000 + points.length * 200);
        await nextTick();
    }

    test("starts its head with Close, says which of how many under the name, and keeps the steps for a screen reader", async () => {
        await openOnPhone(3, 1);

        const head = document.querySelector(".chat-dialog-head")!;
        expect(head.querySelector("button")).toBe(part("close"));
        expect(head.querySelector(".chat-dialog-title")?.textContent).toBe("photo-2.jpg 2 of 3");
        expect(part("next")?.getAttribute("aria-label")).toBe("Next photo");
        expect(part("image")?.getAttribute("alt")).toBe("photo-2.jpg");
        // the ones beside it are ready, and read by nobody
        expect([...document.querySelectorAll("[data-testid='attachment-viewer-beside']")].map(each => each.getAttribute("aria-hidden"))).toEqual(["true", "true"]);
    });

    test("a swipe goes to the next photo and back, and never round from an end", async () => {
        await openOnPhone(2, 0);

        await draw([[900, 300], [500, 310]]);
        expect(part("image")?.getAttribute("alt")).toBe("photo-2.jpg");
        await draw([[900, 300], [500, 310]]);
        expect(part("image")?.getAttribute("alt")).toBe("photo-2.jpg");
        await draw([[100, 300], [500, 310]]);
        expect(part("image")?.getAttribute("alt")).toBe("photo-1.jpg");
        await draw([[100, 300], [500, 310]]);
        expect(part("image")?.getAttribute("alt")).toBe("photo-1.jpg");
    });

    test("a drag down closes it, and a short one or one the browser takes puts the photo back", async () => {
        await openOnPhone(1, 0);
        const rest = part("image")!.style.transform;

        await draw([[200, 200], [200, 230]]);
        expect(part("image")!.style.transform).toBe(rest);
        await draw([[200, 200], [200, 600]], { isCancelled: true });
        expect(part("image")!.style.transform).toBe(rest);
        await draw([[200, 200], [200, 600]], { type: "mouse" });
        expect(part("image")).not.toBeNull();

        await draw([[200, 200], [200, 600]]);
        await nextTick();
        expect(part("image")).toBeNull();
    });
});

/** The declarations a component's styles give a selector, comments left out. */
function ruleOf(file: string, selector: string): Record<string, string> {
    const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell", file), "utf8");
    const style = source.slice(source.indexOf("<style"), source.indexOf("</style>")).replace(/\/\*[\s\S]*?\*\//g, "");
    const declarations: Record<string, string> = {};
    for (const match of style.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
        if (match[1].split(",").some(part => part.trim() === selector)) {
            for (const declaration of match[2].split(";")) {
                const colon = declaration.indexOf(":");
                if (colon > 0) {
                    declarations[declaration.slice(0, colon).trim()] = declaration.slice(colon + 1).trim();
                }
            }
        }
    }
    return declarations;
}

// A tray chip's remove is the icon button at one of its own sizes; the tray gives it none of its own,
// so it stays the 32px button it has always been drawn as, now that a holder's rules reach the button.
describe("a tray chip's remove", () => {
    test("takes its size from the icon button alone", () => {
        expect(ruleOf("components/attachments.partial.obs", ".chat-attach-chip-remove")).toEqual({});
    });
});

// The viewer's body is the photo's frame. Its one cell has a definite size, so the photo's limits
// are read against it: a tall photo is drawn whole rather than running past the dialog's foot, a
// wide one whole across it, and a small one at its own size, never stretched.
describe("the viewer's photo", () => {
    test("is held whole within the dialog's body, centred, and never drawn past its own size", () => {
        const body = ruleOf("ui/dialog.partial.obs", ".chat-dialog.is-media .chat-dialog-scroll");
        expect(body["grid-template"]).toBe("minmax(0, 1fr) / minmax(0, 1fr)");
        expect(body["place-items"]).toBe("center");
        expect(body.overflow).toBe("hidden");

        const photo = ruleOf("components/photoViewer.partial.obs", ".chat-attach-viewer-image");
        expect(photo["max-width"]).toBe("100%");
        expect(photo["max-height"]).toBe("100%");
        expect(photo["object-fit"]).toBe("contain");
        expect(photo.width).toBeUndefined();
        expect(photo.height).toBeUndefined();
    });
});

// A failed file is a chip like the others: its name keeps the same room, and the line under it,
// where a file's size or progress stands, holds the failure and Try again on one line.
describe("the composer's strip", () => {
    function trayOf(files: Array<Partial<TrayFile>>): AttachmentTray {
        return reactive({
            files: files.map((file, index) => ({
                localId: `local-${index}`,
                name: `file-${index}.pdf`,
                kind: "file" as const,
                type: "application/pdf",
                size: 48_000,
                width: null,
                height: null,
                localCopyUrl: null,
                status: "uploaded" as const,
                progress: 1,
                failure: null,
                uploadId: null,
                key: null,
                ...file
            })),
            notice: null,
            add: jest.fn(),
            remove: jest.fn(),
            retry: jest.fn()
        });
    }

    test("a failed file keeps a chip's shape, its failure and Try again on the one line under its name", async () => {
        const tray = trayOf([
            { name: "Q4 budget.xlsx", status: "failed", progress: 0, failure: { alone: "Couldn't upload. Try again later.", besideRetry: "Couldn't upload.", canRetry: true } }
        ]);
        const { wrapper } = await mountFiles([], harness(), { tray });

        const chip = wrapper.get("[data-testid='attachment-tray-file']");
        const name = chip.get("[data-testid='attachment-tray-name']");
        const failure = chip.get("[data-testid='attachment-tray-failure']");
        const retry = chip.get("[data-testid='attachment-tray-retry']");
        expect(name.text()).toBe("Q4 budget.xlsx");
        expect(failure.text()).toBe("Couldn't upload.");

        // the line under the name, as a file's size stands, holds both
        const line = failure.element.parentElement;
        expect(retry.element.parentElement).toBe(line);
        expect(line?.parentElement).toBe(name.element.parentElement);
        expect(line?.previousElementSibling).toBe(name.element);

        // no wrapping into a taller chip; the words give way before Try again does
        expect(ruleOf("components/attachments.partial.obs", ".chat-attach-chip[data-status=\"failed\"]")["flex-wrap"]).toBeUndefined();
        expect(ruleOf("components/attachments.partial.obs", ".chat-attach-chip-line")["white-space"]).toBe("nowrap");
        const words = ruleOf("components/attachments.partial.obs", ".chat-attach-chip-failure");
        expect(words["text-overflow"]).toBe("ellipsis");
        expect(words["min-width"]).toBe("0");
        expect(ruleOf("components/attachments.partial.obs", ".chat-attach-chip-retry").flex).toBe("none");

        await retry.trigger("click");
        expect(tray.retry).toHaveBeenCalledWith("local-0");
    });

    // jsdom lays nothing out; the browser test measures that the words are whole.
    test("a chip grows with what is said under the name, and never with the name", () => {
        const chip = ruleOf("components/attachments.partial.obs", ".chat-attach-chip");
        expect(chip.width).toBeUndefined();
        expect(chip["max-width"]).toBe("100%");
        expect(ruleOf("components/attachments.partial.obs", ".chat-attach-chip-name")).toMatchObject({ "width": "0", "min-width": "100%" });
    });

    test("a file refused for good says why alone on that line, with no Try again", async () => {
        const tray = trayOf([
            { name: "video.mov", status: "failed", progress: 0, failure: { alone: "Files can be up to 25 MB.", besideRetry: "Files can be up to 25 MB.", canRetry: false } }
        ]);
        const { wrapper } = await mountFiles([], harness(), { tray });

        const chip = wrapper.get("[data-testid='attachment-tray-file']");
        expect(chip.get("[data-testid='attachment-tray-failure']").text()).toBe("Files can be up to 25 MB.");
        expect(chip.find("[data-testid='attachment-tray-retry']").exists()).toBe(false);
    });

    test("on a phone a failed file is only marked on its square, and each one's name, words and Try again stand whole in a notice of its own", async () => {
        const failure = { alone: "Couldn't upload. Try again later.", besideRetry: "Couldn't upload.", canRetry: true };
        const tray = trayOf([
            { name: "Lake.jpg", kind: "image", localCopyUrl: "blob:lake" },
            { name: "Chairs and sound plan by the lake.jpg", status: "failed", progress: 0, failure },
            { name: "video.mov", status: "failed", progress: 0, failure: { alone: "Files can be up to 25 MB.", besideRetry: "Files can be up to 25 MB.", canRetry: false } }
        ]);
        const { wrapper } = await mountFiles([], harness(), { tray }, { isPhone: true });

        const squares = wrapper.findAll("[data-testid='attachment-tray-file']");
        expect(squares).toHaveLength(3);
        expect(squares.map(square => square.find(".chat-attach-chip-bad").exists())).toEqual([false, true, true]);
        expect(squares[1].find("[data-testid='attachment-tray-failure']").exists()).toBe(false);
        // a photo stands in place of its name, which is still read
        expect(squares[0].get("[data-testid='attachment-tray-name']").classes()).toContain("chat-sr-only");

        const notices = wrapper.findAll("[data-testid='attachment-tray-failed']");
        expect(notices.map(notice => notice.get(".chat-set-note-words").text())).toEqual([
            "Chairs and sound plan by the lake.jpg: Couldn't upload.",
            "video.mov: Files can be up to 25 MB."
        ]);
        expect(notices[1].find("[data-testid='attachment-tray-retry']").exists()).toBe(false);
        await notices[0].get("[data-testid='attachment-tray-retry']").trigger("click");
        expect(tray.retry).toHaveBeenCalledWith("local-1");

        await squares[1].get("[data-testid='attachment-tray-remove']").trigger("click");
        expect(tray.remove).toHaveBeenCalledWith("local-1");
    });

    // A name or a failure the chip cut short shows whole in the chat's one tooltip on a resting
    // pointer, never in the browser's own title, which draws in another voice and late.
    test("shows a cut-short name or failure whole in the chat's tooltip, nothing for words that fit, and no title", async () => {
        const tray = trayOf([
            { name: "a-very-long-name-for-a-quarterly-report.pdf" },
            { name: "short.pdf", status: "failed", progress: 0, failure: { alone: "Files can be up to 25 MB.", besideRetry: "Files can be up to 25 MB.", canRetry: false } }
        ]);
        const { wrapper } = await mountFiles([], harness(), { tray });
        const [long, failed] = wrapper.findAll("[data-testid='attachment-tray-file']");
        const name = long.get("[data-testid='attachment-tray-name']").element as HTMLElement;
        const failure = failed.get("[data-testid='attachment-tray-failure']").element as HTMLElement;
        const fits = failed.get("[data-testid='attachment-tray-name']").element as HTMLElement;
        for (const cut of [name, failure]) {
            Object.defineProperty(cut, "scrollWidth", { configurable: true, value: 300 });
            Object.defineProperty(cut, "clientWidth", { configurable: true, value: 120 });
        }
        const tipText = (): string | null => document.querySelector("[role='tooltip']")?.textContent?.trim() ?? null;

        expect(wrapper.findAll("[title]")).toHaveLength(0);

        jest.useFakeTimers();
        try {
            name.dispatchEvent(new MouseEvent("mouseenter"));
            jest.advanceTimersByTime(600);
            await nextTick();
            expect(tipText()).toBe("a-very-long-name-for-a-quarterly-report.pdf");

            name.dispatchEvent(new MouseEvent("mouseleave"));
            await nextTick();
            failure.dispatchEvent(new MouseEvent("mouseenter"));
            jest.advanceTimersByTime(600);
            await nextTick();
            expect(tipText()).toBe("Files can be up to 25 MB.");

            failure.dispatchEvent(new MouseEvent("mouseleave"));
            await nextTick();
            fits.dispatchEvent(new MouseEvent("mouseenter"));
            jest.advanceTimersByTime(600);
            await nextTick();
            expect(tipText()).toBeNull();
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("what the tray could not take is said in the inline notice, a note, across the strip", async () => {
        const tray = trayOf([{ name: "one.pdf" }]);
        tray.notice = "A message can carry up to 10 files.";
        const { wrapper } = await mountFiles([], harness(), { tray });

        const notice = wrapper.getComponent(InlineNotice);
        expect(notice.attributes("data-testid")).toBe("attachment-tray-notice");
        expect(notice.props("note")).toEqual({ kind: "info", text: "A message can carry up to 10 files." });
        expect(ruleOf("components/attachments.partial.obs", ".chat-attach-notice")["flex-basis"]).toBe("100%");
    });
});

// A row's column is sized to what it holds, in both looks, so a width in percent alone is read
// against nothing and the photos collapse until they load, then push the feed down under the
// reader. The grid and a file's card each ask for their own width, kept within the column.
describe("the room a message's files take", () => {
    test.each([".chat-attach-grid", ".chat-attach-file"])("%s asks for 320px of its own, never past its column", selector => {
        const declarations = ruleOf("components/attachments.partial.obs", selector);
        expect(declarations.width).toBe("320px");
        expect(declarations["max-width"]).toBe("100%");
    });
});

describe("a GIF in a message", () => {
    /** What the page reports for reduced motion, and the GIFs seen on screen, both driven by hand. */
    let isMotionReduced = false;
    let observed: Array<{ element: Element, report: (isOnScreen: boolean) => void }> = [];

    beforeEach(() => {
        isMotionReduced = false;
        observed = [];
        window.matchMedia = ((query: string) => ({ matches: query.includes("reduced-motion") && isMotionReduced, addEventListener: () => undefined, removeEventListener: () => undefined })) as unknown as typeof window.matchMedia;
        window.IntersectionObserver = class {
            private callback: IntersectionObserverCallback;
            constructor(callback: IntersectionObserverCallback) {
                this.callback = callback;
            }
            observe(element: Element): void {
                observed.push({ element, report: isOnScreen => this.callback([{ target: element, isIntersecting: isOnScreen } as unknown as IntersectionObserverEntry], this as unknown as IntersectionObserver) });
            }
            unobserve(): void {
                // nothing held
            }
            disconnect(): void {
                // nothing held
            }
        } as unknown as typeof IntersectionObserver;
        jest.spyOn(HTMLMediaElement.prototype, "play").mockImplementation(() => Promise.resolve());
        jest.spyOn(HTMLMediaElement.prototype, "pause").mockImplementation(() => undefined);
    });

    afterEach(() => {
        jest.restoreAllMocks();
    });

    test("draws in the single photo's box at its stored shape, within 320 by 360, with the GIF badge and its title for a reader", async () => {
        const { wrapper } = await mountFiles([gif(1, { width: 498, height: 280 })]);

        const box = wrapper.get("[data-testid='attachment-gif']");
        expect((box.element as HTMLElement).style.aspectRatio).toBe("498 / 280");
        expect(box.attributes("style")).toContain("width: 320px");
        expect(box.attributes("aria-label")).toBe("Thank you dance 1");
        expect(box.get("[data-testid='attachment-gif-badge']").text()).toBe("GIF");

        wrapper.unmount();
        const tall = await mountFiles([gif(2, { width: 360, height: 480 })]);
        // 360 high at 3:4 is 270 wide
        expect(tall.wrapper.get("[data-testid='attachment-gif']").attributes("style")).toContain("width: 270px");
    });

    test("a GIF with no title is still named for a reader", async () => {
        const { wrapper } = await mountFiles([gif(1, { title: "" })]);

        expect(wrapper.get("[data-testid='attachment-gif']").attributes("aria-label")).toBe("GIF");
    });

    test("plays KLIPY's mp4 as stored, muted and looping, with its still as the poster and no cross origin request", async () => {
        const item = gif(1);
        const { wrapper } = await mountFiles([item]);

        const video = wrapper.get("video");
        expect(video.attributes("src")).toBe(item.url);
        expect(video.attributes("poster")).toBe(item.still);
        expect((video.element as HTMLVideoElement).muted).toBe(true);
        expect(video.attributes("loop")).toBeDefined();
        expect(video.attributes("playsinline")).toBeDefined();
        expect(video.attributes("crossorigin")).toBeUndefined();
    });

    test("plays while on screen and pauses once it leaves", async () => {
        const play = HTMLMediaElement.prototype.play as jest.Mock;
        const pause = HTMLMediaElement.prototype.pause as jest.Mock;
        await mountFiles([gif(1)]);

        expect(play).not.toHaveBeenCalled();
        observed[0].report(true);
        expect(play).toHaveBeenCalledTimes(1);
        observed[0].report(false);
        expect(pause).toHaveBeenCalled();
    });

    test("with reduced motion it stays still, with a play button that plays it and a second press that pauses it", async () => {
        isMotionReduced = true;
        const play = HTMLMediaElement.prototype.play as jest.Mock;
        const pause = HTMLMediaElement.prototype.pause as jest.Mock;
        const { wrapper } = await mountFiles([gif(1)]);

        expect(wrapper.find("video").exists()).toBe(false);
        expect(wrapper.get("[data-testid='attachment-gif'] img").attributes("src")).toBe("https://static.klipy.com/ii/md/1.jpg");
        observed[0]?.report(true);
        expect(play).not.toHaveBeenCalled();

        const button = wrapper.get("[data-testid='attachment-gif-play']");
        expect(button.attributes("aria-label")).toBe("Play GIF");
        await button.trigger("click");
        await nextTick();
        expect(wrapper.find("video").exists()).toBe(true);
        expect(play).toHaveBeenCalledTimes(1);
        expect(wrapper.get("[data-testid='attachment-gif-play']").attributes("aria-label")).toBe("Pause GIF");

        await wrapper.get("[data-testid='attachment-gif-play']").trigger("click");
        expect(pause).toHaveBeenCalled();
    });

    test("a dead GIF is read as its words, not as a picture named for its title", async () => {
        const { wrapper } = await mountFiles([gif(1)]);

        await wrapper.get("video").trigger("error");

        const dead = wrapper.get("[data-testid='attachment-gif']");
        expect(dead.attributes("role")).toBeUndefined();
        expect(dead.attributes("aria-label")).toBeUndefined();
        expect(dead.text()).toContain("GIF unavailable");
    });

    test("a redraw of the message does not stop and start watching its GIFs", async () => {
        const watched = jest.spyOn(window.IntersectionObserver.prototype, "observe");
        const unwatched = jest.spyOn(window.IntersectionObserver.prototype, "unobserve");
        const { wrapper } = await mountFiles([gif(1), gif(2)]);
        expect(watched).toHaveBeenCalledTimes(2);

        await wrapper.setProps({ items: [gif(1), gif(2)] });
        await wrapper.setProps({ isPending: true });
        await wrapper.setProps({ isPending: false });

        expect(watched).toHaveBeenCalledTimes(2);
        expect(unwatched).not.toHaveBeenCalled();
    });

    test("a GIF's video asks for nothing until it plays, the poster holding its box", async () => {
        const { wrapper } = await mountFiles([gif(1)]);

        expect(wrapper.get("video").attributes("preload")).toBe("none");
    });

    test("a person who turns reduced motion on with the page open sees the GIF held still at once", async () => {
        const listeners: Array<(event: { matches: boolean }) => void> = [];
        window.matchMedia = ((query: string) => ({
            get matches() {
                return query.includes("reduced-motion") && isMotionReduced;
            },
            addEventListener: (_type: string, listener: (event: { matches: boolean }) => void) => listeners.push(listener),
            removeEventListener: () => undefined
        })) as unknown as typeof window.matchMedia;
        const { wrapper } = await mountFiles([gif(1)]);
        expect(wrapper.find("[data-testid='attachment-gif-play']").exists()).toBe(false);

        isMotionReduced = true;
        listeners.forEach(listener => listener({ matches: true }));
        await nextTick();

        expect(wrapper.find("[data-testid='attachment-gif-play']").exists()).toBe(true);
        // the video is gone, so nothing keeps moving under the play button
        expect(wrapper.find("video").exists()).toBe(false);
    });

    test("a flip of the setting either way starts every GIF over: a playing one stops, a held one plays on screen", async () => {
        const listeners: Array<(event: { matches: boolean }) => void> = [];
        window.matchMedia = ((query: string) => ({
            get matches() {
                return query.includes("reduced-motion") && isMotionReduced;
            },
            addEventListener: (_type: string, listener: (event: { matches: boolean }) => void) => listeners.push(listener),
            removeEventListener: () => undefined
        })) as unknown as typeof window.matchMedia;
        const play = HTMLMediaElement.prototype.play as jest.Mock;
        const { wrapper } = await mountFiles([gif(1)]);
        observed[0].report(true);
        expect(play).toHaveBeenCalledTimes(1);

        isMotionReduced = true;
        listeners.forEach(listener => listener({ matches: true }));
        await nextTick();
        expect(wrapper.find("video").exists()).toBe(false);

        // played by a press, then the setting off and on again: held still once more
        await wrapper.get("[data-testid='attachment-gif-play']").trigger("click");
        await nextTick();
        expect(wrapper.find("video").exists()).toBe(true);
        isMotionReduced = false;
        listeners.forEach(listener => listener({ matches: false }));
        await nextTick();
        expect(wrapper.find("[data-testid='attachment-gif-play']").exists()).toBe(false);
        const remounted = observed[observed.length - 1];
        remounted.report(true);
        expect(play).toHaveBeenCalledTimes(3);
        isMotionReduced = true;
        listeners.forEach(listener => listener({ matches: true }));
        await nextTick();
        expect(wrapper.find("video").exists()).toBe(false);
    });

    test("a held GIF whose still is gone draws the unavailable tile without a Play press", async () => {
        isMotionReduced = true;
        const { wrapper } = await mountFiles([gif(1)]);

        await wrapper.get("[data-testid='attachment-gif'] img").trigger("error");

        const dead = wrapper.get("[data-testid='attachment-gif']");
        expect(dead.attributes("data-unavailable")).toBe("true");
        expect(dead.text()).toContain("GIF unavailable");
    });

    test("a held GIF whose video fails after Play is unavailable too", async () => {
        isMotionReduced = true;
        const { wrapper } = await mountFiles([gif(1)]);
        await wrapper.get("[data-testid='attachment-gif-play']").trigger("click");
        await nextTick();

        await wrapper.get("video").trigger("error");

        expect(wrapper.get("[data-testid='attachment-gif']").attributes("data-unavailable")).toBe("true");
    });

    test("a GIF whose media is gone draws the unavailable tile at its stored size", async () => {
        const { wrapper } = await mountFiles([gif(1)]);

        await wrapper.get("video").trigger("error");

        const dead = wrapper.get("[data-testid='attachment-gif']");
        expect(dead.attributes("data-unavailable")).toBe("true");
        expect(dead.text()).toContain("GIF unavailable");
        expect((dead.element as HTMLElement).style.aspectRatio).toBe("498 / 280");
        expect(wrapper.find("video").exists()).toBe(false);
    });

    test("is drawn whatever the church's GIF switch says, and asks no signed link", async () => {
        // A GIF already sent stays in the conversation when the church turns GIFs off; nothing
        // here reads the switch, and KLIPY's media is never a key of ours to sign.
        const { wrapper, h } = await mountFiles([gif(1)]);

        expect(wrapper.find("[data-testid='attachment-gif']").exists()).toBe(true);
        expect(h.signs).toHaveLength(0);
    });

    test("a kind this client does not know is skipped, never drawn as a file card", async () => {
        const unknown = { ...file(3, "x.bin"), kind: "sticker" } as unknown as AttachmentItem;

        const { wrapper } = await mountFiles([unknown, file(4, "a.pdf")]);

        expect(wrapper.findAll("[data-testid='attachment-file']")).toHaveLength(1);
        expect(wrapper.get("[data-testid='attachment-file-name']").text()).toBe("a.pdf");
    });

    test("a GIF still being sent draws from its stored addresses at once", async () => {
        const item = gif(1);
        const { wrapper } = await mountFiles([item], harness(), { isPending: true });

        expect(wrapper.get("video").attributes("src")).toBe(item.url);
    });
});

describe("a photo's or a file's own menu", () => {
    beforeAll(() => {
        // jsdom has no ResizeObserver, which keeps an open menu in place
        window.ResizeObserver ??= class {
            observe(): void { /* nothing is laid out */ }
            unobserve(): void { /* as above */ }
            disconnect(): void { /* as above */ }
        } as unknown as typeof ResizeObserver;
    });

    afterEach(() => {
        delete (window as unknown as Record<string, unknown>).ClipboardItem;
        delete (navigator as unknown as Record<string, unknown>).clipboard;
    });

    async function rightClick(target: Element): Promise<MouseEvent> {
        const event = new MouseEvent("contextmenu", { bubbles: true, cancelable: true, button: 2, clientX: 20, clientY: 20 });
        target.dispatchEvent(event);
        for (let i = 0; i < 6; i++) {
            await settle();
            await nextTick();
        }
        return event;
    }

    function menuItems(): HTMLElement[] {
        return Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']"));
    }

    const words = (): string[] => menuItems().map(item => item.textContent?.trim() ?? "");

    /** A browser that can hold a picture on its clipboard. */
    function giveClipboard(write: jest.Mock): void {
        (window as unknown as Record<string, unknown>).ClipboardItem = class {
            constructor(readonly held: Record<string, unknown>) { }
        };
        Object.defineProperty(navigator, "clipboard", { configurable: true, value: { write } });
    }

    test("a photo's opens, downloads and copies it, Copy only where the browser can", async () => {
        const { wrapper } = await mountFiles([image(1)]);
        await rightClick(wrapper.get("[data-testid='attachment-image']").element);
        expect(words()).toEqual(["Open photo", "Download"]);
        wrapper.unmount();

        giveClipboard(jest.fn(async () => undefined));

        const again = await mountFiles([image(1)]);
        await rightClick(again.wrapper.get("[data-testid='attachment-image']").element);
        expect(words()).toEqual(["Open photo", "Download", "Copy photo"]);

        menuItems()[0].click();
        await settle();
        await nextTick();
        expect(document.querySelector("[data-testid='attachment-viewer-image']")).not.toBeNull();
    });

    test("Copy puts the whole photo on the clipboard as a picture, and says how it went", async () => {
        const write = jest.fn(async (items: Array<{ held: Record<string, Promise<unknown>> }>) => {
            await items[0].held["image/png"];
        });
        giveClipboard(write);
        const photo = new Blob(["photo"]);
        const h = harness(fakeCodec(new Map([[photo, { width: 4000, height: 3000 }]])));
        const onPhotoCopied = h.dependencies.onPhotoCopied = jest.fn();
        h.dependencies.fetch = jest.fn(async () => ({ ok: true, blob: async () => photo }) as unknown as Response);
        const { wrapper } = await mountFiles([image(1)], h);

        await rightClick(wrapper.get("[data-testid='attachment-image']").element);
        menuItems()[2].click();
        await settle();
        expect(onPhotoCopied).toHaveBeenLastCalledWith(true);

        h.dependencies.fetch = jest.fn(async () => ({ ok: false }) as Response);
        await rightClick(wrapper.get("[data-testid='attachment-image']").element);
        menuItems()[2].click();
        await settle();
        expect(onPhotoCopied).toHaveBeenLastCalledWith(false);
    });

    test("a file a browser shows opens in a tab; one it would only download offers no Open", async () => {
        const { wrapper } = await mountFiles([file(1, "list.pdf"), { ...file(2, "roster.xlsx"), type: "application/vnd.ms-excel" }]);
        const cards = wrapper.findAll("[data-testid='attachment-file']");

        const event = await rightClick(cards[0].element);
        expect(event.defaultPrevented).toBe(true);
        expect(words()).toEqual(["Open file", "Download"]);
        expect(menuItems()[0].getAttribute("href")).toContain("/object/sign/chat-attachments/");
        expect(menuItems()[0].getAttribute("href")).not.toContain("download=");

        await rightClick(cards[1].element);
        expect(words()).toEqual(["Download"]);
    });

    test("a file on its way up has none", async () => {
        const { wrapper } = await mountFiles([file(1, "list.pdf")], harness(), { isPending: true });

        expect((await rightClick(wrapper.get("[data-testid='attachment-file']").element)).defaultPrevented).toBe(false);
    });
});
