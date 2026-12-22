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
// The first load's veil over a region. Until the region is revealed it lies over it, and the
// region under it is out of reach (the frame's own rule). From the moment the region is revealed
// the veil is leaving: it fades out over the content coming in, and takes no input while it does,
// so a first click or key on the revealed region reaches it rather than the veil.
//
// The component these tests are written to, components/pageVeil.partial.obs:
//
//   props: region: "sidebar" | "main", isRevealed: boolean, isMarksShown: boolean, kind: RoomLook,
//          draft?: ComposerDraft | null, isAttachOffered?: boolean
//   marks: page-veil, the veil, while it is drawn; veil-draft, the stand-in box's editor, with
//          data-part on each of the box's places
import { readFileSync } from "fs";
import { resolve } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import PageVeil from "../../../../../src/Communication/Chat/ChatShell/components/pageVeil.partial.obs";
import ChipEditor from "../../../../../src/Communication/Chat/ChatShell/ui/chipEditor.partial.obs";
import Skeleton from "../../../../../src/Communication/Chat/ChatShell/ui/skeleton.partial.obs";
import { providedSession } from "../sessionShapes";
import { styleRules } from "../statusStore";
import { reducedMotionTokens } from "../ui/partStyle";

let wrapper: VueWrapper | null = null;

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
});

/** The veil with Vue's own transition running, as it does on a page, so its way out is seen. */
function drawVeil(region: "sidebar" | "main"): VueWrapper {
    wrapper = mount(PageVeil, {
        props: { region, isRevealed: false, isMarksShown: true, kind: "channel" },
        attachTo: document.body,
        global: { stubs: { transition: false } }
    });
    return wrapper;
}

describe("the page veil", () => {
    test.each(["sidebar", "main"] as const)("over the %s, stands in until the region is revealed", region => {
        const w = drawVeil(region);

        const veil = w.find("[data-testid='page-veil']");
        expect(veil.exists()).toBe(true);
        expect(veil.attributes("inert")).toBeUndefined();
    });

    test.each(["sidebar", "main"] as const)("over the %s, takes no input from the moment the region is revealed, while it fades", async region => {
        const w = drawVeil(region);

        await w.setProps({ isRevealed: true });
        await nextTick();

        const leaving = document.querySelector("[data-testid='page-veil']");
        expect(leaving).not.toBeNull();
        expect(leaving?.hasAttribute("inert")).toBe(true);
    });

    test.each(["sidebar", "main"] as const)("over the %s, draws the status line it is given, hidden from screen readers, and changes its words in place", async region => {
        const w = drawVeil(region);
        expect(w.find("[data-testid='veil-status']").exists()).toBe(false);

        await w.setProps({ statusLine: "Connecting to chat\u2026" });
        const line = w.get("[data-testid='veil-status']");
        expect(line.attributes("aria-hidden")).toBe("true");
        expect(line.text()).toBe("Connecting to chat\u2026");
        expect(line.find(".chat-dot").exists()).toBe(true);

        await w.setProps({ statusLine: "Still connecting. Chat will open as soon as it can." });
        expect(w.get("[data-testid='veil-status']").text()).toBe("Still connecting. Chat will open as soon as it can.");
    });

    test("a channel's header drops its description mark while the status line takes the second line", async () => {
        const w = drawVeil("main");
        const headLines = (): number => w.get("[data-testid='veil-header']").findAll(".chat-skel-lines > .chat-skel-bone").length;
        expect(headLines()).toBe(2);

        await w.setProps({ statusLine: "Connecting to chat\u2026" });

        expect(headLines()).toBe(1);
        expect(w.find("[data-testid='veil-header'] .chat-skel-lines [data-testid='veil-status']").exists()).toBe(true);
    });

    // The marks are the shared still part, so the veil never draws a loading fill of its own: a
    // channel's head is a tile, a conversation's a face, each with its name.
    test("over the main column, draws its head and rows as skeletons, with no fill of its own", async () => {
        const w = drawVeil("main");
        const head = w.get("[data-testid='veil-header']").getComponent(Skeleton);

        expect(head.props("shape")).toBe("header");
        expect(head.props("isTile")).toBe(true);
        expect(w.find(".chat-skeleton").exists()).toBe(false);

        await w.setProps({ kind: "direct" });
        expect(w.get("[data-testid='veil-header']").getComponent(Skeleton).props("isTile")).toBe(false);
    });

    test("under reduced motion the status line's dot stands still, by the one rule every live dot shares", () => {
        // the shared dot pulses through the loop stop, which reduced motion sets to none, so the pulse never runs
        const dot = readFileSync(resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell/ui/dot.partial.obs"), "utf8");
        expect(dot).toMatch(/\n\.chat-dot\.is-pulse\s*\{[^}]*animation: var\(--chat-loop-stop, chat-pulse\) /);
        expect(reducedMotionTokens()).toMatch(/--chat-loop-stop:\s*none;/);
    });

    // The list arrives as headed sections, channels in 44px rows with tiles and direct messages in
    // 52px rows with faces, so the veil over it draws the same and nothing changes shape at reveal.
    test("over the sidebar, draws the list's headings with channel rows under Channels and conversation rows under Direct messages", () => {
        const veil = drawVeil("sidebar");
        const sections = veil.findAll("[data-testid='veil-section']");

        expect(sections.map(section => section.get("[data-testid='veil-heading']").text())).toEqual(["Channels", "Direct messages"]);
        const shapes = sections.map(section => [...new Set(section.findAllComponents(Skeleton).map(row => row.props("shape")))]);
        expect(shapes).toEqual([["channel"], ["person"]]);
    });

    test("the status line fades in on its way onto either veil, the column's header as the list's top", () => {
        const source = readFileSync(resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/pageVeil.partial.obs"), "utf8");
        const rule = source.slice(source.indexOf("<style")).match(/\n\.chat-veil-status \{([^}]*)\}/);

        expect(rule?.[1]).toMatch(/animation:\s*chat-reveal-in var\(--chat-t-base\)/);
    });

    // The column's veil lies over the whole column, its foot padding included, so it pads that foot
    // as the column does: its stand-in composer stands where the real one will, above Rock's admin
    // footer for an editor, and nothing moves when the veil lifts. The list's veil sets its own
    // padding, since the list ends above the sidebar's own foot.
    test("the column's veil pads the admin footer's room, as the column under it does", () => {
        const source = readFileSync(resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/pageVeil.partial.obs"), "utf8");
        const rule = source.slice(source.indexOf("<style")).match(/\n\.chat-veil \{([^}]*)\}/);

        expect(rule?.[1]).toMatch(/padding-bottom:\s*var\(--chat-page-foot, 0px\);/);
    });

    // The marks are the first paint's own, so nothing fades them in: a fade would show an empty
    // column first, the flash the skeleton is there to prevent.
    test("draws the marks at once, with no fade in", () => {
        const source = readFileSync(resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/pageVeil.partial.obs"), "utf8");
        const styles = source.slice(source.indexOf("<style"));
        const rules = [...styles.matchAll(/\n([^{}\n]*\.chat-veil-(?:marks|header|feed)[^{}]*)\{([^}]*)\}/g)];

        expect(rules.length).toBeGreaterThan(0);
        expect(rules.filter(rule => /animation/.test(rule[2])).map(rule => rule[1].trim())).toEqual([]);
    });
});

// The box's height is its editor's, which a saved draft makes taller, and the editor's width is
// what the box's controls leave it. So the column's stand-in holds the draft of the room it opens
// in the editor that will hold it, unseen, between places as wide as those controls: it stands as
// tall as the box holding that draft from the first paint, and nothing changes size or shows twice
// as the veil lifts.
describe("the column's stand-in box", () => {
    const shell = resolve(__dirname, "../../../../../src/Communication/Chat/ChatShell");

    function drawStandIn(props: Record<string, unknown>, isPhone = false): VueWrapper {
        wrapper = mount(PageVeil, {
            props: { region: "main", isRevealed: false, isMarksShown: true, kind: "channel", ...props },
            global: { provide: providedSession({ isPhone }) },
            attachTo: document.body
        });
        return wrapper;
    }

    const mention = { type: "mention", text: "@Ted Decker", person_alias_guid: "5c3f8e7a-1b2d-4c6e-8f90-a1b2c3d4e5f6" };

    /** Each line as it is drawn: what kind it is and how it reads. */
    function linesOf(box: Element): [string | undefined, string | null][] {
        return Array.from(box.querySelectorAll<HTMLElement>(".chat-ed > *")).map(line => [line.dataset.line === "plain" ? undefined : line.dataset.line, line.textContent]);
    }

    test("holds the draft of the room it opens as plain words, taking no typing", () => {
        const w = drawStandIn({ draft: { text: "The first line\nthe second\n<@5c3f8e7a-1b2d-4c6e-8f90-a1b2c3d4e5f6> and the third", mentions: [mention], isAlsoSent: false } });
        const draft = w.get(".chat-veil-composer [data-testid='veil-draft']").element;

        expect(linesOf(draft).map(([, words]) => words)).toEqual(["The first line", "the second", expect.stringMatching(/Ted Decker and the third$/)]);
        expect(draft.querySelectorAll(".chat-mn")).toHaveLength(1);
        expect(w.find("[contenteditable]").exists()).toBe(false);
    });

    test("the formatted stand-in has the same lines as the live box, including its hidden fences", () => {
        const text = "*one*\n- two\n```\nthree\n```";
        const draft = drawStandIn({ draft: { text, mentions: [], isAlsoSent: false } }).get("[data-testid='veil-draft']").element;
        const live = mount(ChipEditor, { props: { text }, attachTo: document.body });
        expect(linesOf(draft)).toEqual([[undefined, "one"], ["bullet", "two"], ["code", "three"]]);
        expect(linesOf(live.element)).toEqual(linesOf(draft));
        live.unmount();
    });

    test("with no draft, holds one empty line, so it stands one line tall as the box at rest", () => {
        expect(linesOf(drawStandIn({ draft: null }).get("[data-testid='veil-draft']").element)).toEqual([[undefined, ""]]);
    });

    test("draws the room's own mention as one chip, in a conversation too", () => {
        const all = { type: "mention", text: "@all", all: true };
        const draft = drawStandIn({ kind: "direct", draft: { text: "<@all> hi", mentions: [all], isAlsoSent: false } }).get("[data-testid='veil-draft']").element;

        expect(Array.from(draft.querySelectorAll(".chat-mn")).map(chip => chip.textContent)).toEqual(["all"]);
        expect(linesOf(draft)).toEqual([[undefined, "all hi"]]);
    });

    const partsOf = (w: VueWrapper): (string | undefined)[] => Array.from(w.get(".chat-veil-composer").element.children).map(child => (child as HTMLElement).dataset.part);

    test("sets the editor between places for the box's controls, the files' place only where files can go", async () => {
        const w = drawStandIn({ draft: null, isAttachOffered: true });
        expect(partsOf(w)).toEqual(["emoji", "attach", "draft", "format", "later", "send"]);

        await w.setProps({ isAttachOffered: false });
        expect(partsOf(w)).toEqual(["emoji", "draft", "format", "later", "send"]);
    });

    test.each([true, false])("on a phone the plus has its place whether or not files can go, and holds the clock (%s)", isAttachOffered => {
        expect(partsOf(drawStandIn({ draft: null, isAttachOffered }, true))).toEqual(["emoji", "add", "draft", "format", "send"]);
    });

    // A control added to the composer's box takes width from its editor, so the stand-in needs its
    // place too: this fails until both change together.
    test("has a place for each of the composer's controls, in their order", () => {
        const composer = readFileSync(resolve(shell, "components/composer.partial.obs"), "utf8");
        const form = composer.slice(composer.indexOf("<form ref=\"boxElement\""), composer.indexOf("</form>"));
        const controls = Array.from(form.matchAll(/data-testid(?:="|': ')composer-([a-z-]+)/g)).map(match => match[1]);

        // the files' control is the GIF and files menu or the paperclip, one place; its file input is never drawn
        expect(controls).toEqual(["emoji", "add", "attach", "file-input", "input", "format", "send"]);
        // Send later's clock is a part of its own, between them
        expect(form).toMatch(/composer-format"[\s\S]*<LaterMenu[\s\S]*composer-send"/);
    });

    test("draws the draft unseen, the real box's to show, and each place a control's width", () => {
        const veilPath = resolve(shell, "components/pageVeil.partial.obs");

        expect(styleRules(veilPath, /^\.chat-veil-draft$/).join(";")).toMatch(/visibility:\s*hidden;/);
        expect(styleRules(veilPath, /^\.chat-veil-place$/).join(";")).toMatch(/width:\s*var\(--chat-icon-btn-s\);/);
        expect(styleRules(veilPath, /^\.chat-veil-place$/).join(";")).toMatch(/flex:\s*none;/);
    });
});

