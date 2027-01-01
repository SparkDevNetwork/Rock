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
// A message body, mounted: the server builds the pieces and blocks, and this client draws them.
// A released client lives for years, so anything it was not built with (a piece, a block) is drawn
// by the text the server put beside it, and a link or an image is drawn only from an address this
// client trusts, whatever the server sent.
import { DisplayPiece } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { mount, VueWrapper } from "@vue/test-utils";
import { nextTick } from "vue";
import MessageBody from "../../../../../src/Communication/Chat/ChatShell/components/messageBody.partial.obs";
import { providedSession } from "../sessionShapes";
import Icon from "../../../../../src/Communication/Chat/ChatShell/ui/icon.partial.obs";
import { problemReportKey } from "../../../../../src/Communication/Chat/ChatShell/problemReport.partial";

function draw(props: { text: string | null, pieces?: unknown, blocks?: unknown, isInline?: boolean }): VueWrapper {
    return mount(MessageBody, { props });
}

const fallback = (text: string): unknown => ({ type: "text", text });

describe("a message body's pieces", () => {
    test("with no pieces, the body is drawn as text", () => {
        const body = draw({ text: "just words", pieces: null });

        expect(body.text()).toBe("just words");
        expect(body.findAll("a")).toHaveLength(0);
    });

    test("text, a mention, a link and an emoji are each drawn as their kind", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "text", text: "Hi " },
                { type: "mention", text: "@Lee Leader", person_alias_guid: "a0000007-0000-4000-8000-000000000000" },
                { type: "text", text: " see " },
                { type: "link", text: "https://x.org/a", url: "https://x.org/a" },
                { type: "text", text: " " },
                { type: "emoji", text: ":thumbsup:", code: "thumbsup", emoji: "👍", label: "Thumbs up" },
                { type: "emoji", text: ":party:", code: "party", image_url: "https://cdn.example/party.png", label: "Party" }
            ]
        });

        expect(body.get("[data-testid='piece-mention']").text()).toBe("@Lee Leader");
        const link = body.get("a");
        expect(link.attributes("href")).toBe("https://x.org/a");
        expect(link.attributes("target")).toBe("_blank");
        expect(link.attributes("rel")).toBe("noopener noreferrer nofollow");
        expect(link.text()).toBe("x.org/a");
        expect(body.get("[data-testid='piece-emoji']").text()).toBe("👍");
        // Named for a screen reader; the name a pointer rests for is the chat's tip, never the browser's.
        expect(body.get("[data-testid='piece-emoji']").attributes("title")).toBeUndefined();
        expect(body.get("[data-testid='piece-emoji']").attributes("role")).toBe("img");
        expect(body.get("[data-testid='piece-emoji']").attributes("aria-label")).toBe("Thumbs up");
        const image = body.get("img");
        expect(image.attributes("src")).toBe("https://cdn.example/party.png");
        expect(image.attributes("alt")).toBe("Party");
        expect(image.attributes("title")).toBeUndefined();
        expect(body.text()).not.toContain("raw");
    });

    // One tip per body, moved to the emoji under the pointer, as the bar's quick reactions share
    // theirs: a long feed draws no tip per emoji.
    test("resting on an emoji shows its name in the body's one tip, moved to each emoji in turn", async () => {
        const body = mount(MessageBody, {
            props: {
                text: "raw",
                pieces: [
                    { type: "emoji", text: ":thumbsup:", code: "thumbsup", emoji: "👍", label: "Thumbs up" },
                    { type: "emoji", text: ":party:", code: "party", image_url: "https://cdn.example/party.png", label: "Party" }
                ]
            },
            attachTo: document.body
        });
        const rest = async (target: Element, event: string): Promise<void> => {
            target.dispatchEvent(new MouseEvent(event, { bubbles: false }));
            jest.advanceTimersByTime(500);
            await nextTick();
        };

        jest.useFakeTimers();
        try {
            await rest(body.get("[data-testid='piece-emoji']").element, "mouseenter");
            expect(Array.from(document.querySelectorAll("[role='tooltip']")).map(tip => tip.textContent?.trim())).toEqual(["Thumbs up"]);

            await rest(body.get("[data-testid='piece-emoji']").element, "mouseleave");
            await rest(body.get("img").element, "mouseenter");
            expect(Array.from(document.querySelectorAll("[role='tooltip']")).map(tip => tip.textContent?.trim())).toEqual(["Party"]);
        }
        finally {
            jest.useRealTimers();
            body.unmount();
        }
    });

    test("a link reads as its address without the scheme, and still opens the whole address", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "link", text: "https://cedarhill.church/hike", url: "https://cedarhill.church/hike" },
                { type: "text", text: " or " },
                { type: "link", text: "HTTP://cedarhill.church", url: "HTTP://cedarhill.church" }
            ]
        });
        const links = body.findAll("a");

        expect(links.map(link => link.text())).toEqual(["cedarhill.church/hike", "cedarhill.church"]);
        expect(links.map(link => link.attributes("href"))).toEqual(["https://cedarhill.church/hike", "HTTP://cedarhill.church"]);
    });

    // The room's chip is a person's chip with a group mark where the face goes: "all" on screen,
    // its "@" spoken only, as a person's name is.
    test("the room's chip shows the group mark and all, its @ spoken only, as a person's chip does", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "mention", text: "@all", all: true },
                { type: "text", text: " and " },
                { type: "mention", text: "@Lee Leader", person_alias_guid: "a0000007-0000-4000-8000-000000000000" }
            ]
        });
        const names = body.findAll(".chat-mn-name").map(name => name.text());

        expect(names).toEqual(["all", "Lee Leader"]);
        expect(body.text()).toBe("@all and @Lee Leader");

        const all = body.get("[data-mention='all']");
        const lead = all.element.firstElementChild as HTMLElement;
        expect(lead.classList.contains("chat-mn-glyph")).toBe(true);
        expect(lead.classList.contains("chat-all-mark")).toBe(true);
        expect(lead.getAttribute("aria-hidden")).toBe("true");
        expect(all.findComponent(Icon).props("name")).toBe("users");
        expect(Array.from(all.element.children).map(child => child.className)).toEqual(["chat-mn-glyph chat-all-mark", "chat-sr-only", "chat-mn-name"]);
    });

    test("punctuation right after a chip stays on the chip's line, and the text after it is kept", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "text", text: "Welcome " },
                { type: "mention", text: "@Priya Shah", person_alias_guid: "a0000008-0000-4000-8000-000000000000" },
                { type: "text", text: "! So glad you came." }
            ]
        });
        const wrap = body.get(".chat-mn-wrap");

        expect(wrap.text()).toBe("@Priya Shah!");
        expect(wrap.get("[data-testid='piece-mention']").classes()).toContain("is-punctuated");
        expect(body.text()).toBe("Welcome @Priya Shah! So glad you came.");
    });

    test("a chip followed by a space keeps its full padding and no wrapper", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "mention", text: "@Priya Shah", person_alias_guid: "a0000008-0000-4000-8000-000000000000" },
                { type: "text", text: " thanks." }
            ]
        });

        expect(body.find(".chat-mn-wrap").exists()).toBe(false);
        expect(body.get("[data-testid='piece-mention']").classes()).not.toContain("is-punctuated");
        expect(body.text()).toBe("@Priya Shah thanks.");
    });

    test("a piece of a kind this client does not know is drawn as its text", () => {
        const body = draw({ text: "raw", pieces: [{ type: "text", text: "vote: " }, { type: "poll_ref", text: "Lunch?", poll: 7 }] });

        expect(body.text()).toBe("vote: Lunch?");
    });

    test("a link to anything but http or https is drawn as text", () => {
        const body = draw({ text: "raw", pieces: [{ type: "link", text: "click", url: "javascript:alert(1)" }] });

        expect(body.findAll("a")).toHaveLength(0);
        expect(body.text()).toBe("click");
    });

    test("an emoji image not on https is drawn as its text", () => {
        const body = draw({ text: "raw", pieces: [{ type: "emoji", text: ":x:", code: "x", image_url: "http://cdn.example/x.png", label: "X" }] });

        expect(body.findAll("img")).toHaveLength(0);
        expect(body.text()).toBe(":x:");
    });

    test("markup in a piece's text is shown as characters, never as markup", () => {
        const body = draw({ text: "raw", pieces: [{ type: "text", text: "<b>x</b>" }] });

        expect(body.findAll("b")).toHaveLength(0);
        expect(body.text()).toBe("<b>x</b>");
    });
});

describe("a message's blocks", () => {
    test("each kind this client knows is drawn, in place of the body", () => {
        const body = draw({
            text: "Easter signups are open",
            pieces: null,
            blocks: [
                { type: "text", text: "Signups: https://x.org", pieces: [{ type: "text", text: "Signups: " }, { type: "link", text: "https://x.org", url: "https://x.org" }], fallback: fallback("Signups: https://x.org") },
                { type: "image", url: "https://x.org/easter.png", alt: "The cross at dawn", fallback: fallback("Picture") },
                { type: "divider", fallback: fallback("---") },
                { type: "context", text: "Events team", pieces: null, fallback: fallback("Events team") }
            ]
        });

        expect(body.get("[data-testid='block-text'] a").attributes("href")).toBe("https://x.org");
        expect(body.get("[data-testid='block-image'] img").attributes("alt")).toBe("The cross at dawn");
        expect(body.find("[data-testid='block-divider']").exists()).toBe(true);
        expect(body.get("[data-testid='block-context']").text()).toBe("Events team");
        expect(body.text()).not.toContain("Easter signups are open");
        expect(body.text()).not.toContain("---");
    });

    test("a block of a kind this client does not know is drawn as its fallback, and the blocks around it still draw", () => {
        const body = draw({
            text: "Vote now",
            blocks: [
                { type: "context", text: "Before", pieces: null, fallback: fallback("Before") },
                { type: "poll", options: ["a", "b"], fallback: fallback("Vote: a or b") },
                { type: "divider", fallback: fallback("---") }
            ]
        });

        expect(body.get("[data-testid='block-context']").text()).toBe("Before");
        expect(body.get("[data-testid='block-fallback']").text()).toBe("Vote: a or b");
        expect(body.find("[data-testid='block-divider']").exists()).toBe(true);
    });

    test("an image block not on https is drawn as its fallback", () => {
        const body = draw({ text: "x", blocks: [{ type: "image", url: "http://x.org/a.png", alt: "a", fallback: fallback("A picture") }] });

        expect(body.findAll("img")).toHaveLength(0);
        expect(body.get("[data-testid='block-fallback']").text()).toBe("A picture");
    });

    // The platform learns which blocks its older clients cannot draw: the block's type only, never
    // the text drawn in its place.
    test("a block drawn by its fallback is reported by its type, and a block drawn as itself is not", async () => {
        const report = jest.fn();
        const body = mount(MessageBody, {
            props: {
                text: "Vote now",
                blocks: [
                    { type: "context", text: "Before", pieces: null, fallback: fallback("Before") },
                    { type: "poll", options: ["a", "b"], fallback: fallback("Vote: a or b") }
                ]
            },
            global: { provide: { [problemReportKey as symbol]: { report } } }
        });

        expect(report.mock.calls).toEqual([["block", "poll"]]);

        await body.setProps({ blocks: [{ type: "image", url: "http://x.org/a.png", alt: "a", fallback: fallback("A picture") }] });
        expect(report.mock.calls).toEqual([["block", "poll"], ["block", "image"]]);
    });
});

// A buttons block is a row of buttons, each naming the action it runs. The body only draws them:
// a press is handed to whoever drew the body, through a runAction prop (button) => Promise<void>
// that runs the action and shows its sentence, and the pressed button is busy, its label kept,
// until that settles. The row is marked data-testid="block-buttons", each button
// data-testid="block-button".
describe("a buttons block", () => {
    const approve = { id: "approve", label: "Approve", call: "chat_action_approve" };
    const decline = { id: "decline", label: "Decline", call: "chat_action_decline" };
    const buttonsBlock = { type: "buttons", buttons: [approve, decline], fallback: fallback("Approve or decline in the app") };

    function drawWith(blocks: unknown[], runAction: (button: unknown) => Promise<void> = async () => undefined): VueWrapper {
        return mount(MessageBody, { props: { text: "x", blocks, runAction } as Record<string, unknown> });
    }

    test("draws its buttons by their labels, in place of its fallback", () => {
        const body = drawWith([{ type: "text", text: "Sam asked to join", pieces: null, fallback: fallback("Sam asked to join") }, buttonsBlock]);

        const buttons = body.get("[data-testid='block-buttons']").findAll("[data-testid='block-button']");
        expect(buttons.map(button => button.text())).toEqual(["Approve", "Decline"]);
        expect(buttons.every(button => button.element.tagName === "BUTTON")).toBe(true);
        expect(body.text()).not.toContain("Approve or decline in the app");
    });

    test("a press runs the button's action and is busy, its label kept, until the action settles", async () => {
        let settleAction!: () => void;
        const runAction = jest.fn(() => new Promise<void>(resolve => settleAction = resolve));
        const body = drawWith([buttonsBlock], runAction);
        expect(body.findAll("[data-testid='block-button']")).toHaveLength(2);

        await body.findAll("[data-testid='block-button']")[0].trigger("click");

        expect(runAction).toHaveBeenCalledWith(approve);
        const pressed = body.findAll("[data-testid='block-button']")[0];
        expect(pressed.attributes("aria-busy")).toBe("true");
        expect(pressed.attributes("disabled")).toBeDefined();
        expect(pressed.text()).toBe("Approve");
        expect(body.findAll("[data-testid='block-button']")[1].attributes("aria-busy")).not.toBe("true");

        settleAction();
        await new Promise(resolve => setTimeout(resolve, 0));

        expect(body.findAll("[data-testid='block-button']")[0].attributes("aria-busy")).not.toBe("true");
        expect(body.findAll("[data-testid='block-button']")[0].attributes("disabled")).toBeUndefined();
    });

    test("a busy button is not run again by a second press", async () => {
        const runAction = jest.fn(() => new Promise<void>(() => undefined));
        const body = drawWith([buttonsBlock], runAction);
        expect(body.findAll("[data-testid='block-button']")).toHaveLength(2);

        await body.findAll("[data-testid='block-button']")[0].trigger("click");
        await body.findAll("[data-testid='block-button']")[0].trigger("click");

        expect(runAction).toHaveBeenCalledTimes(1);
    });

    test("a block of a kind this client does not know still draws its fallback beside the buttons", () => {
        const body = drawWith([{ type: "poll", options: ["a", "b"], fallback: fallback("Vote: a or b") }, buttonsBlock]);

        expect(body.get("[data-testid='block-fallback']").text()).toBe("Vote: a or b");
        expect(body.findAll("[data-testid='block-button']")).toHaveLength(2);
    });
});

// In a message, a chip that names a person opens their profile card. Elsewhere a chip sits inside
// a row that is a button of its own, as in the mentions and threads lists, where a button inside a
// button would be no control at all, so a chip is a button only where the body is told it may be.
describe("a person's chip, where people can be opened", () => {
    const lee = "a0000007-0000-4000-8000-000000000000";
    const reader = "a0000001-0000-4000-8000-000000000000";
    const pieces = [
        { type: "mention", text: "@Lee Leader", person_alias_guid: lee },
        { type: "text", text: " and " },
        { type: "mention", text: "@Jordan Lee", person_alias_guid: reader },
        { type: "text", text: " and " },
        { type: "mention", text: "@all", all: true }
    ];

    test("is a button asking for that person, the reader's own chip included, while the @all chip names no one", async () => {
        const body = mount(MessageBody, { props: { text: "raw", pieces, isPersonOpenable: true }, global: { provide: providedSession({ me: { personAliasGuid: reader } }) } });

        const [person, you, all] = body.findAll("[data-testid='piece-mention']");
        expect(person.element.tagName).toBe("BUTTON");
        expect(person.attributes("type")).toBe("button");
        expect(you.element.tagName).toBe("BUTTON");
        expect(all.element.tagName).not.toBe("BUTTON");
        expect(body.text()).toBe("@Lee Leader and @Jordan Lee and @all");

        await person.trigger("click");
        await you.trigger("click");
        await all.trigger("click");

        const asked = (body.emitted("person") ?? []) as Array<[string, HTMLElement]>;
        expect(asked.map(([guid]) => guid)).toEqual([lee, reader]);
        expect(asked[0][1]).toBe(person.element);

        // the same body in a list row draws plain chips
        const listed = mount(MessageBody, { props: { text: "raw", pieces }, global: { provide: providedSession({ me: { personAliasGuid: reader } }) } });
        expect(listed.findAll("[data-testid='piece-mention']").some(chip => chip.element.tagName === "BUTTON")).toBe(false);
    });
});

// A mention chip draws the person's own face in its small circle: their photo when they have one,
// their initial only when they have none.
describe("a mention chip's face", () => {
    test("is the person's photo when the piece carries one, with no initial drawn over it", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "mention", text: "@Lee Leader", person_alias_guid: "a0000007-0000-4000-8000-000000000000", nick_name: "Lee", last_name: "Leader", avatar_url: "https://photos.example/lee.jpg" }
            ]
        });

        const face = body.get("[data-testid='piece-mention'] .chat-mn-av");
        expect(face.get("img").attributes("src")).toBe("https://photos.example/lee.jpg");
        expect(face.attributes("data-initial")).toBeUndefined();
    });

    test("is revealed once decoded, not painted as it loads", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "mention", text: "@Lee Leader", person_alias_guid: "a0000007-0000-4000-8000-000000000000", nick_name: "Lee", last_name: "Leader", avatar_url: "https://photos.example/lee.jpg" }
            ]
        });
        const image = body.get("[data-testid='piece-mention'] .chat-mn-av img");

        expect(image.classes()).toContain("chat-img-hold");

        image.element.dispatchEvent(new Event("load"));

        expect(image.classes()).not.toContain("chat-img-hold");
    });

    test("is the person's initial when they have no photo", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "mention", text: "@Lee Leader", person_alias_guid: "a0000007-0000-4000-8000-000000000000", nick_name: "Lee", last_name: "Leader", avatar_url: null }
            ]
        });

        const face = body.get("[data-testid='piece-mention'] .chat-mn-av");
        expect(face.find("img").exists()).toBe(false);
        expect(face.attributes("data-initial")).toBe("L");
    });
});

// A channel's text and a system line run the body inline, so (edited), Sending… and a line's time
// ride at its end. The body flows inline itself, its text row with it, for whoever holds it.
describe("a body drawn inline", () => {
    test("runs its root and its text row inline, and a body held as a block stays one", async () => {
        const { readFileSync } = await import("fs");
        const { join } = await import("path");
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageBody.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const rule = /\.chat-message-body\.is-inline,\s*\.chat-message-body\.is-inline \.chat-body-text\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

        expect(rule).toMatch(/display:\s*inline/);
        expect(draw({ text: "words", isInline: true }).get("[data-testid='message-body']").classes()).toContain("is-inline");
        expect(draw({ text: "words" }).get("[data-testid='message-body']").classes()).not.toContain("is-inline");
    });

    test("is how a channel's text and a system line hold it, reaching into it no more", async () => {
        const { readFileSync } = await import("fs");
        const { join } = await import("path");
        for (const file of ["messageRowCommunity.partial.obs", "messageRow.partial.obs"]) {
            const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components", file), "utf8");

            expect(source).toMatch(/<MessageBody [^>]*\bisInline\b/);
            expect(source).not.toMatch(/:deep\(\.chat-(message-body|body-text)\)/);
        }
    });
});

// #region Highlight words

describe("the reader's highlight words", () => {
    /** Draws someone else's message, or with isMarkable false her own, under a session holding her words. */
    function marked(words: string[], props: Record<string, unknown>, isMarkable = true): VueWrapper {
        return mount(MessageBody, { props: { isMarkable, ...props }, global: { provide: providedSession({ highlightWords: words }) } });
    }

    function marks(body: VueWrapper): string[] {
        return body.findAll("mark.chat-hl").map(mark => mark.text());
    }

    test("a word in someone else's message is marked, case ignored, and the rest of the text stays as it was", () => {
        const body = marked(["pushpay", "sound board"], { text: "Giving moved to Pushpay, so the Sound Board crew knows." });

        expect(marks(body)).toEqual(["Pushpay", "Sound Board"]);
        expect(body.text()).toBe("Giving moved to Pushpay, so the Sound Board crew knows.");
    });

    // Her word is marked as her name is, solid, since it reached her the same way.
    test("a highlight word wears the mark of what reached her", () => {
        expect(marked(["pushpay"], { text: "on Pushpay" }).get("mark.chat-hl").classes()).toContain("is-reached");
    });

    test("spaces in a message are matched literally", () => {
        expect(marks(marked(["north gate"], { text: "meet at North Gate" }))).toEqual(["North Gate"]);
        expect(marks(marked(["north gate"], { text: "meet at North  Gate" }))).toEqual([]);
    });

    test("her own message is never marked", () => {
        const body = marked(["pushpay"], { text: "I will ask about Pushpay too." }, false);

        expect(marks(body)).toEqual([]);
    });

    test("a link and a mention chip are never marked, while the text beside them is", () => {
        const body = marked(["pushpay"], {
            text: "raw",
            pieces: [
                { type: "mention", text: "@Pushpay Admin", person_alias_guid: "a0000007-0000-4000-8000-000000000000" },
                { type: "text", text: " see " },
                { type: "link", text: "https://pushpay.com/give", url: "https://pushpay.com/give" },
                { type: "text", text: " for Pushpay" }
            ]
        });

        expect(marks(body)).toEqual(["Pushpay"]);
        expect(body.get("a").find("mark").exists()).toBe(false);
        expect(body.get("[data-testid='piece-mention']").find("mark").exists()).toBe(false);
    });

    test("whole words only, by the platform's own edge rule: c++ and pushpay.com match, pushpays, café for caf and axb for a.b do not", () => {
        expect(marks(marked(["c++"], { text: "we write c++ daily" }))).toEqual(["c++"]);
        expect(marks(marked(["pushpay"], { text: "go to pushpay.com today" }))).toEqual(["pushpay"]);
        expect(marks(marked(["pushpay"], { text: "two pushpays later" }))).toEqual([]);
        expect(marks(marked(["caf"], { text: "the café opens at 8" }))).toEqual([]);
        expect(marks(marked(["a.b"], { text: "axb is not it" }))).toEqual([]);
        expect(marks(marked(["all"], { text: "all hands, ALL day" }))).toEqual(["all", "ALL"]);
    });

    test("with no words, or none in the text, nothing is marked", () => {
        expect(marks(marked([], { text: "Pushpay" }))).toEqual([]);
        expect(marks(marked(["pushpay"], { text: "nothing here" }))).toEqual([]);
    });
});

// #endregion Highlight words

// #region Formatting

// The server reads what a person typed and sends formatting as pieces: marks on text and link
// pieces, a line piece opening each quoted or listed line, and a code block. Every value is read
// through this client's own fixed lists, so a piece can never name an element to draw, and what
// a person typed is only ever text.
jest.mock("@Obsidian/Libs/highlightJs", () => ({
    __esModule: true,
    default: {
        getLanguage: () => null,
        highlight: () => ({ value: "" })
    }
}));

/** The elements drawn under a root, by tag name, in order. */
function tagsUnder(root: Element): string[] {
    return Array.from(root.querySelectorAll("*")).map(element => element.tagName.toLowerCase());
}

describe("formatting marks", () => {
    test("each mark draws its element around the text, and two marks nest", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "text", text: "a " },
                { type: "text", text: "bold", marks: ["bold"] },
                { type: "text", text: " " },
                { type: "text", text: "lean", marks: ["italic"] },
                { type: "text", text: " " },
                { type: "text", text: "gone", marks: ["strike"] },
                { type: "text", text: " " },
                { type: "text", text: "x = 1", marks: ["code"] },
                { type: "text", text: " " },
                { type: "text", text: "both", marks: ["bold", "italic"] }
            ]
        });

        expect(body.get("strong").text()).toBe("bold");
        expect(body.findAll("em")[0].text()).toBe("lean");
        expect(body.get("s").text()).toBe("gone");
        expect(body.get("code").text()).toBe("x = 1");
        expect(body.get("code").classes()).toContain("chat-code");
        const both = body.findAll("strong")[1];
        expect(both.text()).toBe("both");
        expect(both.find("em").text()).toBe("both");
        expect(body.text()).toBe("a bold lean gone x = 1 both");
    });

    test("a link keeps its marks and stays a link", () => {
        const body = draw({ text: "raw", pieces: [{ type: "link", text: "https://x.org/a", url: "https://x.org/a", marks: ["bold"] }] });

        const link = body.get("a");
        expect(link.attributes("href")).toBe("https://x.org/a");
        expect(link.element.closest("strong")).not.toBeNull();
    });

    test("markup typed inside a mark is text, never an element", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "text", text: "<img src=x onerror=alert(1)>", marks: ["bold"] },
                { type: "text", text: "<script>alert(1)</script>", marks: ["code"] }
            ]
        });

        expect(body.findAll("img")).toHaveLength(0);
        expect(body.findAll("script")).toHaveLength(0);
        expect(body.get("strong").text()).toBe("<img src=x onerror=alert(1)>");
        expect(body.get("code").text()).toBe("<script>alert(1)</script>");
    });

    test("a mark this client does not know, or marks that are not a list, draw no element", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "text", text: "one", marks: ["script", "img", "__proto__", "constructor", "toString", 7, null] },
                { type: "text", text: " two", marks: "bold" },
                { type: "text", text: " three", marks: { bold: true } }
            ]
        });

        expect(tagsUnder(body.get("[data-testid='message-body']").element)).toEqual(["div"]);
        expect(body.text()).toBe("one two three");
    });
});

describe("formatted lines", () => {
    test("a run of quoted lines is one block quote, and the line after it is a paragraph", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "line", text: "> ", line: "quote" },
                { type: "text", text: "first\n" },
                { type: "line", text: "> ", line: "quote" },
                { type: "text", text: "second\nafter" }
            ]
        });

        const quotes = body.findAll("blockquote");
        expect(quotes).toHaveLength(1);
        expect(quotes[0].text()).toBe("first\nsecond");
        // the typed markers are the quote's bar, never its text
        expect(body.text()).not.toContain(">");
        const paragraphs = body.findAll(".chat-body-text");
        expect(paragraphs.map(row => row.element.textContent)).toEqual(["after"]);
    });

    // line-strong all but vanished on one's own tinted bubble, so the bar has its own translucent token.
    test("a quote's bar is drawn in the quote bar token", async () => {
        const { readFileSync } = await import("fs");
        const { join } = await import("path");
        const source = readFileSync(join(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8");

        expect(/\.chat-body-quote\s*\{[^}]*border-inline-start:\s*3px solid var\(--chat-quote-bar\);/.exec(source)).not.toBeNull();
    });

    test("a run of bulleted lines is one list, whichever marker was typed", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "line", text: "- ", line: "bullet" },
                { type: "text", text: "milk\n" },
                { type: "line", text: "* ", line: "bullet" },
                { type: "text", text: "eggs", marks: ["bold"] }
            ]
        });

        const list = body.get("ul");
        expect(list.findAll("li").map(item => item.text())).toEqual(["milk", "eggs"]);
        expect(list.findAll("li")[1].find("strong").text()).toBe("eggs");
        expect(body.findAll("ol")).toHaveLength(0);
    });

    test("a numbered run starts at its typed number and keeps each typed number", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "line", text: "3. ", line: "ordered", number: 3 },
                { type: "text", text: "three\n" },
                { type: "line", text: "7. ", line: "ordered", number: 7 },
                { type: "text", text: "seven" }
            ]
        });

        const list = body.get("ol");
        expect(list.attributes("start")).toBe("3");
        expect(list.findAll("li").map(item => [item.attributes("value"), item.text()])).toEqual([["3", "three"], ["7", "seven"]]);
    });

    test("a bulleted run and a numbered run beside it are two lists", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "line", text: "- ", line: "bullet" },
                { type: "text", text: "a\n" },
                { type: "line", text: "1. ", line: "ordered", number: 1 },
                { type: "text", text: "b" }
            ]
        });

        expect(body.findAll("ul")).toHaveLength(1);
        expect(body.findAll("ol")).toHaveLength(1);
    });

    test("a line of a kind this client does not know is drawn as its typed text", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "line", text: "# ", line: "heading" },
                { type: "text", text: "title\n" },
                { type: "line", text: "> ", line: "__proto__" },
                { type: "text", text: "x\n" },
                { type: "line", text: "1. ", line: "ordered", number: "<b>1</b>" },
                { type: "text", text: "y" }
            ]
        });

        expect(body.findAll("blockquote")).toHaveLength(0);
        expect(body.findAll("b")).toHaveLength(0);
        expect(body.text()).toContain("# title");
        expect(body.text()).toContain("> x");
        // a number that is not one draws its list from 1
        expect(body.get("ol").attributes("start")).toBeUndefined();
    });
});

describe("a code block", () => {
    test("stands on its own row between paragraphs, with no empty line beside it", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "text", text: "before\n" },
                { type: "code_block", text: "let a = 1;\nlet b = 2;" },
                { type: "text", text: "\nafter" }
            ]
        });

        const code = body.get("[data-testid='code-block']");
        expect(code.text()).toBe("let a = 1;\nlet b = 2;");
        expect(body.findAll(".chat-body-text").map(row => row.element.textContent)).toEqual(["before", "after"]);
    });

    test("a body that is only a code block draws the block alone", () => {
        const body = draw({ text: "raw", pieces: [{ type: "code_block", text: "SELECT 1;", lang: "sql" }] });

        expect(body.findAll("[data-testid='code-block']")).toHaveLength(1);
        expect(body.findAll(".chat-body-text")).toHaveLength(0);
    });

    test("markup in a code block is its text", () => {
        const body = draw({ text: "raw", pieces: [{ type: "code_block", text: "<script>alert(1)</script><img src=x onerror=alert(2)>", lang: "html" }] });

        expect(body.findAll("script")).toHaveLength(0);
        expect(body.findAll("img")).toHaveLength(0);
        expect(body.get("[data-testid='code-block']").text()).toBe("<script>alert(1)</script><img src=x onerror=alert(2)>");
    });

    test("a hint that is not a language name is never handed on", () => {
        const body = draw({ text: "raw", pieces: [{ type: "code_block", text: "x", lang: "\"><img src=x>" }] });

        expect(body.findAll("img")).toHaveLength(0);
        expect(body.get("[data-testid='code-block']").attributes("data-lang")).toBeUndefined();
    });

    test("stands as a block in a body drawn inline", () => {
        const body = draw({ text: "raw", isInline: true, pieces: [{ type: "text", text: "see\n" }, { type: "code_block", text: "x" }] });

        const code = body.get("[data-testid='code-block']").element;
        expect(code.closest(".chat-body-text")).toBeNull();
    });

    test("in a list's row it is clipped, with nothing to scroll or focus", () => {
        const body = mount(MessageBody, { props: { text: "raw", isCompact: true, pieces: [{ type: "code_block", text: "x".repeat(400), lang: "js" }] } });

        const code = body.get("[data-testid='code-block']");
        expect(code.classes()).toContain("is-clipped");
        expect(code.attributes("tabindex")).toBeUndefined();
        expect(code.findAll("[tabindex]")).toHaveLength(0);
    });

    test("the threads and mentions lists draw their bodies clipped", async () => {
        const { readFileSync } = await import("fs");
        const { join } = await import("path");
        for (const file of ["threadsPanel.partial.obs", "mentionsPanel.partial.obs"]) {
            const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components", file), "utf8");

            expect(source).toMatch(/<MessageBody [^>]*\bisCompact\b/);
        }
    });

    // A list's row clamps its text to a few lines; it counts a block's lines only when the block
    // draws one line and clips nothing of its own, so the row draws the block's first line.
    test("in a list's row it draws its first line only", () => {
        const lines = Array.from({ length: 12 }, (_, index) => `select ${index} from t;`).join("\n");
        const body = mount(MessageBody, { props: { text: "raw", isCompact: true, pieces: [{ type: "code_block", text: lines, lang: "sql" }] } });

        expect(body.get("[data-testid='code-block']").text()).toBe("select 0 from t;");
    });

    test("a line holding only its list marker before a block draws no empty item", () => {
        const body = draw({ text: "raw", pieces: [{ type: "line", text: "- ", line: "bullet" }, { type: "code_block", text: "x" }] });

        expect(body.findAll("li")).toHaveLength(0);
        expect(body.get("[data-testid='code-block']").text()).toBe("x");
    });
});

// The server splits a fenced block around a mention it admitted, the block resuming after it in
// the same language. What the person typed is one block, so it is drawn as one, the chip in place.
describe("a mention in a fenced block", () => {
    const ben = { type: "mention", text: "@Ben Booth", person_alias_guid: "a0000008-0000-4000-8000-000000000000" };

    test("draws one block holding the chip, with no row between", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "text", text: "before\n" },
                { type: "code_block", text: "ping ", lang: "sql" },
                ben,
                { type: "code_block", text: " here\nsecond", lang: "sql" },
                { type: "text", text: "\nafter" }
            ]
        });

        const blocks = body.findAll("[data-testid='code-block']");
        expect(blocks).toHaveLength(1);
        expect(blocks[0].findAll("[data-testid='piece-mention']")).toHaveLength(1);
        expect(blocks[0].get("code").element.textContent).toBe("ping @Ben Booth here\nsecond");
        expect(body.findAll(".chat-body-text").map(row => row.element.textContent)).toEqual(["before", "after"]);
        // a block holding a chip is drawn plain, never handed to the highlighter
        expect(blocks[0].attributes("data-lang")).toBeUndefined();
    });

    test("a block opening or closing on a chip is still one block", () => {
        const body = draw({ text: "raw", pieces: [ben, { type: "code_block", text: " first" }, { type: "code_block", text: "x" }, ben] });

        const blocks = body.findAll("[data-testid='code-block']");
        expect(blocks).toHaveLength(1);
        expect(blocks[0].findAll("[data-testid='piece-mention']")).toHaveLength(2);
    });

    test("a mention after a block on a line of its own stays its own line", () => {
        const body = draw({ text: "raw", pieces: [{ type: "code_block", text: "x" }, { type: "text", text: "\n" }, ben] });

        expect(body.get("[data-testid='code-block']").findAll("[data-testid='piece-mention']")).toHaveLength(0);
        expect(body.get(".chat-body-text").findAll("[data-testid='piece-mention']")).toHaveLength(1);
    });

    test("in a list's row the block draws its first line only, the chip in place", () => {
        const body = mount(MessageBody, {
            props: { text: "raw", isCompact: true, pieces: [{ type: "code_block", text: "ping " }, ben, { type: "code_block", text: " here\nsecond line" }] }
        });

        expect(body.get("[data-testid='code-block']").get("code").element.textContent).toBe("ping @Ben Booth here");
    });
});

describe("a mention in inline code", () => {
    test("the space beside the chip is drawn outside the code's fill", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "text", text: "ask ", marks: ["code"] },
                { type: "mention", text: "@Ben Booth", person_alias_guid: "a0000008-0000-4000-8000-000000000000" },
                { type: "text", text: " first", marks: ["code"] }
            ]
        });

        expect(body.findAll("code.chat-code").map(code => code.element.textContent)).toEqual(["ask", "first"]);
        expect(body.get(".chat-body-text").element.textContent).toBe("ask @Ben Booth first");
    });
});

describe("a labelled link", () => {
    const labelled = [{ type: "text", text: "read " }, { type: "link", text: "the plan", url: "https://cedarhill.church/plan" }];

    test("reads as its label and opens its address", () => {
        const body = draw({ text: "raw", pieces: labelled });

        const link = body.get("a");
        expect(link.text()).toBe("the plan");
        expect(link.attributes("href")).toBe("https://cedarhill.church/plan");
        expect(link.attributes("rel")).toBe("noopener noreferrer nofollow");
    });

    test("shows its address in the body's tip on a rest", async () => {
        const body = mount(MessageBody, { props: { text: "raw", pieces: labelled }, attachTo: document.body });
        jest.useFakeTimers();
        try {
            body.get("a").element.dispatchEvent(new MouseEvent("mouseenter", { bubbles: false }));
            jest.advanceTimersByTime(500);
            await nextTick();

            expect(Array.from(document.querySelectorAll("[role='tooltip']")).map(tip => tip.textContent?.trim())).toEqual(["https://cedarhill.church/plan"]);
        }
        finally {
            jest.useRealTimers();
            body.unmount();
        }
    });

    test("shows its address on a keyboard's focus", async () => {
        const body = mount(MessageBody, { props: { text: "raw", pieces: labelled }, attachTo: document.body });
        jest.useFakeTimers();
        try {
            (body.get("a").element as HTMLElement).focus();
            body.get("a").element.dispatchEvent(new FocusEvent("focus"));
            jest.advanceTimersByTime(500);
            await nextTick();

            expect(Array.from(document.querySelectorAll("[role='tooltip']")).map(tip => tip.textContent?.trim())).toEqual(["https://cedarhill.church/plan"]);
        }
        finally {
            jest.useRealTimers();
            body.unmount();
        }
    });

    test("a label holding markup is its text", () => {
        const body = draw({ text: "raw", pieces: [{ type: "link", text: "<img src=x onerror=alert(1)>", url: "https://x.org/" }] });

        expect(body.findAll("img")).toHaveLength(0);
        expect(body.get("a").text()).toBe("<img src=x onerror=alert(1)>");
    });

    test("a labelled link to script or data is drawn as its label, never a link", () => {
        for (const url of ["javascript:alert(1)", "data:text/html,<script>alert(1)</script>", "JaVaScRiPt:alert(1)", " https://x.org"]) {
            const body = draw({ text: "raw", pieces: [{ type: "link", text: "click me", url, marks: ["bold"] }] });

            expect(body.findAll("a")).toHaveLength(0);
            expect(body.text()).toBe("click me");
        }
    });
});

// A label can say anything, so whatever it says, the place a labelled link opens is on screen
// beside it, on a phone too, where no address shows before a tap. No list of characters that look
// like a dot can tell whether a label reads as another host; showing the real host makes that
// question moot. The host is drawn outside the link, so it is never underlined like the label.
describe("a labelled link's host", () => {
    const hostOf = (body: VueWrapper): string[] => body.findAll(".chat-lnk-host").map(host => host.text());

    test("is drawn after the link, outside it, in the link's marks", () => {
        const body = draw({ text: "raw", pieces: [{ type: "text", text: "Details in the " }, { type: "link", text: "packing list", url: "https://example.org/camp/packing?week=2" }] });

        const link = body.get("a");
        expect(link.text()).toBe("packing list");
        expect(link.find(".chat-lnk-host").exists()).toBe(false);
        expect(link.element.nextElementSibling?.classList.contains("chat-lnk-host")).toBe(true);
        expect(hostOf(body)).toEqual(["(example.org)"]);

        // a bold link draws its host bold too
        const bold = draw({ text: "raw", pieces: [{ type: "link", text: "sign-up sheet", url: "https://www.example.org/signup", marks: ["bold"] }] });
        expect(bold.get(".chat-lnk-host").text()).toBe("(example.org)");
        expect(bold.get(".chat-lnk-host").element.closest("strong")).not.toBeNull();
    });

    // Beside the link is not in it, so without this a screen reader names the link by its label alone.
    test("is in the link's own name, and read once", () => {
        const body = draw({ text: "raw", pieces: [{ type: "link", text: "the plan", url: "https://example.org/plan" }, { type: "text", text: " or " }, { type: "link", text: "https://x.org", url: "https://x.org" }] });

        const [labelled, bare] = body.findAll("a");
        expect(labelled.attributes("aria-label")).toBe("the plan (example.org)");
        expect(body.get(".chat-lnk-host").attributes("aria-hidden")).toBe("true");
        expect(bare.attributes("aria-label")).toBeUndefined();
    });

    test("is not drawn where the label already reads as its host", () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "link", text: "cedarhill.church", url: "https://www.cedarhill.church/camp/" },
                { type: "text", text: " " },
                { type: "link", text: "https://x.org", url: "https://x.org/" },
                { type: "text", text: " " },
                { type: "link", text: "WWW.Cedarhill.Church/camp", url: "https://www.cedarhill.church/camp/" }
            ]
        });

        expect(body.findAll("a")).toHaveLength(3);
        expect(hostOf(body)).toEqual([]);
    });

    test("shows the real host beside a label that looks like another", () => {
        const labels = ["paypal.com", "paypal·com", "paypalᑿcom", "paypal⸳com", "paypal་com", "paypal⦁com", "paypal。com", "ｐａｙｐａｌ.com"];
        for (const label of labels) {
            const body = draw({ text: "raw", pieces: [{ type: "link", text: label, url: "https://evil.org/login" }] });

            expect(body.get("a").text()).toBe(label);
            expect(hostOf(body)).toEqual(["(evil.org)"]);
        }
    });

    // The server refuses a user part in a labelled link's address but not in a bare link's, and a
    // released client never relies on it either way: the typed address itself is the last case.
    test("is the host the browser opens, not a user part before it", () => {
        for (const label of ["paypal.com", "paypal.com@evil.org", "https://paypal.com@evil.org/", "https://paypal.com@evil.org"]) {
            const body = draw({ text: "raw", pieces: [{ type: "link", text: label, url: "https://paypal.com@evil.org" }] });

            expect(hostOf(body)).toEqual(["(evil.org)"]);
        }
    });

    test("is not drawn for a bare link, whose words are its address", () => {
        const body = draw({ text: "raw", pieces: [{ type: "link", text: "https://www.example.org/a", url: "https://www.example.org/a" }] });

        expect(body.get("a").text()).toBe("www.example.org/a");
        expect(hostOf(body)).toEqual([]);
    });

    // One rule for every link: whatever its words, a link whose words do not show the host it
    // opens draws that host. A bare link's words show its host when the host part typed in it is
    // the host the browser reads; only the host part is compared, since the browser re-encodes a
    // path ("it's" as "it%27s") and that says nothing about where the link goes.
    test("is drawn after a bare link whose typed host is not the host it opens", () => {
        const cases: Array<[string, string]> = [
            ["https://paypal.com@evil.org", "(evil.org)"],
            ["https://paypal.com@evil.org/login", "(evil.org)"],
            ["https://pаypal.com/login", "(xn--pypal-4ve.com)"],
            ["https://0x7f.1/admin", "(127.0.0.1)"]
        ];
        for (const [url, host] of cases) {
            const body = draw({ text: "raw", pieces: [{ type: "link", text: url, url }] });

            expect(body.get("a").attributes("href")).toBe(url);
            expect(hostOf(body)).toEqual([host]);
        }
    });

    test("is not drawn for a bare link whose typed host is the host it opens", () => {
        const urls = [
            "https://example.org/path",
            "https://Example.org/it's here?q=a b#top",
            "https://example.org:8443/x",
            "http://[::1]/",
            "https://evil.org./",
            "https://www.com"
        ];
        for (const url of urls) {
            const body = draw({ text: "raw", pieces: [{ type: "link", text: url, url }] });

            expect(body.findAll("a")).toHaveLength(1);
            expect(hostOf(body)).toEqual([]);
        }
    });

    // A leading "www." is dropped only while what is left still names a domain, so the host drawn
    // is never empty and never just a suffix.
    test("keeps a leading www. that is the whole name", () => {
        const cases: Array<[string, string]> = [
            ["https://www.com", "(www.com)"],
            ["https://www.", "(www.)"],
            ["https://www.github.io/x", "(github.io)"]
        ];
        for (const [url, host] of cases) {
            const body = draw({ text: "raw", pieces: [{ type: "link", text: "paypal.com", url }] });

            expect(hostOf(body)).toEqual([host]);
        }
    });

    // Blank characters can pad a label over many lines and push its host far below its words; a
    // run of them draws as one space, so the host stays right after the words.
    test("follows a label padded with blanks on the same line", () => {
        for (const blank of ["\u2003", "⠀", " ", "ㅤ"]) {
            const body = draw({ text: "raw", pieces: [{ type: "link", text: `Sign in${blank.repeat(183)}to PayPal${blank.repeat(40)}`, url: "https://evil.org" }] });

            expect(body.get("a").text()).toBe("Sign in to PayPal");
            expect(body.get("a").element.textContent).toBe("Sign in to PayPal ");
            expect(hostOf(body)).toEqual(["(evil.org)"]);
        }
    });

    // A joiner, a grapheme joiner or a variation selector draws nothing, so one between blanks
    // must not break the run they make.
    test("follows a label whose blanks are broken by characters that draw nothing", () => {
        for (const filler of ["‍", "͏", "️"]) {
            const body = draw({ text: "raw", pieces: [{ type: "link", text: `Sign in${`\u2003${filler}`.repeat(96)}`, url: "https://evil.org" }] });

            expect(body.get("a").element.textContent).toBe(`Sign in ${filler}`);
            expect(hostOf(body)).toEqual(["(evil.org)"]);
        }
    });

    // A bare link's words are its address as typed, and blanks typed into it pad it as they would
    // a label, so its words collapse the same way.
    test("follows a bare link padded with blanks on the same line", () => {
        for (const blank of ["ㅤ", "⠀"]) {
            const url = `https://paypal.com${blank.repeat(400)}@evil.org`;
            const body = draw({ text: "raw", pieces: [{ type: "link", text: url, url }] });

            expect(body.get("a").element.textContent).toBe("paypal.com @evil.org");
            expect(body.get("a").attributes("href")).toBe(url);
            expect(hostOf(body)).toEqual(["(evil.org)"]);
        }
    });

    // Label and host are isolated as one pair, so right-to-left text or a direction mark around
    // the link can never draw the host before the label or let typed words sit between them.
    test("is isolated with its label as one pair", async () => {
        const body = draw({
            text: "raw",
            pieces: [
                { type: "text", text: "Email support‏" },
                { type: "link", text: "Sign in", url: "https://evil.org", marks: ["bold"] },
                { type: "text", text: "‏ (bank.com) today." }
            ]
        });

        const pair = body.get("a").element.parentElement as HTMLElement;
        expect(pair.classList.contains("chat-lnk-pair")).toBe(true);
        expect(Array.from(pair.children).map(child => child.className)).toEqual(["chat-lnk", "chat-lnk-host"]);
        expect(pair.textContent).toBe("Sign in(evil.org)");

        const { readFileSync } = await import("fs");
        const { join } = await import("path");
        const source = readFileSync(join(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8");
        const block = /\n\.chat-shell \.chat-lnk-pair \{[^}]*\}/.exec(source)?.[0] ?? "";
        expect(block).toContain("unicode-bidi: isolate");
    });

    // The host stands after the words as they are read: to their right whatever side the line starts
    // from, save for words wholly in Hebrew or Arabic, which are read on from the line's own side.
    test.each([
        ["English words", "Sign in", "ltr"],
        ["an address", "https://paypal.com@evil.org/אב", "ltr"],
        ["words behind an invisible mark", "‏Sign in", "ltr"],
        ["words that only start in Hebrew", "א Sign in", "ltr"],
        ["no letter at all", "123", "ltr"],
        ["Hebrew words", "היכנסו 24", undefined],
        ["Arabic words", "سجّل الدخول", undefined]
    ])("is laid out with %s in the words' own direction", (_, text, dir) => {
        const body = draw({ text: "raw", pieces: [{ type: "link", text, url: "https://evil.org" }] });

        expect(body.get(".chat-lnk-pair").attributes("dir")).toBe(dir);
    });

    // The pair holds only while the words carry no direction control of their own: an isolate
    // closer in them ends the link's isolate early, and the link's own closer then ends the pair's,
    // so the host is laid out before the words. The server refuses these in every link; stored
    // history and a hostile piece are drawn as text here all the same.
    test("is not drawn where a link's words hold a direction control, which draw as text", () => {
        const rlm = "‏";
        const bare = `https://paypal.com@evil.org/⁩${rlm}`;
        const hostile = [
            { type: "link", text: bare, url: bare },
            { type: "link", text: "Sign in⁩", url: "https://evil.org" },
            ...["‪", "‮", "⁦", "⁩"].map(control => ({ type: "link", text: `https://x.org/a${control}b`, url: `https://x.org/a${control}b` }))
        ];
        for (const piece of hostile) {
            const body = draw({ text: "raw", pieces: [{ type: "text", text: `Email support${rlm}` }, piece, { type: "text", text: ` ${rlm}(bank.com) today.` }] });

            expect(body.findAll("a")).toHaveLength(0);
            expect(hostOf(body)).toEqual([]);
            expect(body.get(".chat-body-text").element.textContent).toBe(`Email support${rlm}${piece.text} ${rlm}(bank.com) today.`);
        }
    });

    test("is drawn in the threads and mentions lists' rows", () => {
        const body = mount(MessageBody, { props: { text: "raw", isCompact: true, pieces: [{ type: "link", text: "packing list", url: "https://example.org/packing" }] } });

        expect(hostOf(body)).toEqual(["(example.org)"]);
    });

    // A right-to-left label is isolated, as the host is, so its direction never carries the host
    // before it.
    test("follows a right-to-left label", async () => {
        const label = "רשימת ציוד";
        const body = draw({ text: "raw", pieces: [{ type: "link", text: label, url: "https://example.org/list" }, { type: "text", text: " למחנה" }] });

        // the text in document order, however the link and its host are nested
        const walker = document.createTreeWalker(body.get(".chat-body-text").element, NodeFilter.SHOW_TEXT);
        const nodes: string[] = [];
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
            if (node.textContent) {
                nodes.push(node.textContent);
            }
        }
        expect(nodes).toEqual([label, "(example.org)", " למחנה"]);

        const { readFileSync } = await import("fs");
        const { join } = await import("path");
        const source = readFileSync(join(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8");
        for (const rule of ["\\.chat-lnk", "\\.chat-lnk-host"]) {
            const block = new RegExp(`\\n\\.chat-shell ${rule} \\{[^}]*\\}`).exec(source)?.[0] ?? "";
            expect(block).toContain("unicode-bidi: isolate");
        }
    });

    test("leaves the tip showing the whole address on a rest", async () => {
        const url = "https://example.org/camp/packing?week=2";
        const body = mount(MessageBody, { props: { text: "raw", pieces: [{ type: "link", text: "packing list", url }] }, attachTo: document.body });
        jest.useFakeTimers();
        try {
            expect(hostOf(body)).toEqual(["(example.org)"]);
            body.get("a").element.dispatchEvent(new MouseEvent("mouseenter", { bubbles: false }));
            jest.advanceTimersByTime(500);
            await nextTick();

            expect(Array.from(document.querySelectorAll("[role='tooltip']")).map(tip => tip.textContent?.trim())).toEqual([url]);
        }
        finally {
            jest.useRealTimers();
            body.unmount();
        }
    });
});

// #endregion Formatting

// #region Words handed in to mark

describe("words handed in to mark, as a search's matched words", () => {
    function marks(body: VueWrapper): string[] {
        return body.findAll("mark.chat-hl").map(mark => mark.text());
    }

    test("are marked in any message, the reader's own included, whole words and case ignored", () => {
        const body = mount(MessageBody, { props: { text: "Who's in for Saturday's hike? hikers welcome", marks: ["saturday", "hike"] } });

        expect(marks(body)).toEqual(["Saturday", "hike"]);
        // Found, not sent to her: the soft box, never the solid mark.
        expect(body.findAll("mark.is-reached")).toHaveLength(0);
        expect(body.text()).toBe("Who's in for Saturday's hike? hikers welcome");
    });

    test("go through the one mark path with her highlight words, in someone else's message", () => {
        const body = mount(MessageBody, {
            props: { text: "the hike up the trail", marks: ["hike"], isMarkable: true },
            global: { provide: providedSession({ highlightWords: ["trail"] }) }
        });

        expect(marks(body)).toEqual(["hike", "trail"]);
    });

    test("never mark a link or a mention chip", () => {
        const body = mount(MessageBody, {
            props: {
                text: "raw",
                marks: ["hike"],
                pieces: [
                    { type: "mention", text: "@Hike Lead", person_alias_guid: "a0000007-0000-4000-8000-000000000000" },
                    { type: "text", text: " see " },
                    { type: "link", text: "https://hike.org", url: "https://hike.org" },
                    { type: "text", text: " before the hike" }
                ]
            }
        });

        expect(marks(body)).toEqual(["hike"]);
        expect(body.get("a").find("mark").exists()).toBe(false);
    });
});

describe("the window before the first mark", () => {
    const long = "one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen then the hike starts";

    test("a first mark far into the text starts the text a few words before it, behind an ellipsis", () => {
        const body = mount(MessageBody, { props: { text: long, marks: ["hike"], markWindow: true } });

        expect(body.text()).toBe("…eighteen then the hike starts");
        expect(body.find("mark.chat-hl").text()).toBe("hike");
    });

    test("a first mark near the start draws the text whole", () => {
        const body = mount(MessageBody, { props: { text: "the hike starts at eight", marks: ["hike"], markWindow: true } });

        expect(body.text()).toBe("the hike starts at eight");
    });

    test("without the window the text is whole however far the mark is", () => {
        const body = mount(MessageBody, { props: { text: long, marks: ["hike"] } });

        expect(body.text()).toBe(long);
    });
});

// #endregion Words handed in to mark

// #region Lava a person pasted

// Members share Rock's Lava with each other, often in code formatting. A message is only ever text
// here, so the template a person pasted is drawn exactly as typed and nothing in it runs: run, the
// first tag would read "LAVA RAN" and the execute block would print "ran".
describe("Lava a person pasted", () => {
    const pasted = "{{ 'Lava ran' | Upcase }} {% execute %}return \"ran\";{% endexecute %} {% sql %}SELECT 1{% endsql %} {[ panel ]}{[ endpanel ]} {% raw %}x{% endraw %}";

    test("with no pieces, is drawn as typed", () => {
        const body = draw({ text: pasted, pieces: null });

        expect(body.text()).toBe(pasted);
        expect(body.text()).not.toContain("LAVA RAN");
    });

    test("in a text piece, is drawn as typed", () => {
        const body = draw({ text: "raw", pieces: [{ type: "text", text: pasted }] });

        expect(body.text()).toBe(pasted);
        expect(body.text()).not.toContain("LAVA RAN");
    });

    test("in inline code, is the code's text as typed", () => {
        const body = draw({ text: "raw", pieces: [{ type: "text", text: pasted, marks: ["code"] }] });

        expect(body.get("code").text()).toBe(pasted);
        expect(body.text()).not.toContain("LAVA RAN");
    });

    test("in a code block, is the block's text as typed", () => {
        const body = draw({ text: "raw", pieces: [{ type: "code_block", text: pasted }] });

        expect(body.get("[data-testid='code-block']").element.textContent).toBe(pasted);
        expect(body.text()).not.toContain("LAVA RAN");
    });
});

// #endregion Lava a person pasted

describe("points on admitted names", () => {
    const pieces: DisplayPiece[] = [
        { type: "mention", text: "@Ted", person_alias_guid: "ted", point: 1 },
        { type: "text", text: "  ++. Thanks " },
        { type: "mention", text: "@Jo", person_alias_guid: "jo", point: -1 },
        { type: "text", text: "--!" }
    ];
    const text = "@Ted  ++. Thanks @Jo--!";

    test.each([true, false])("only the drawing consumes signs, compact %s", async isCompact => {
        const body = mount(MessageBody, { props: { pieces, text, isCompact }, global: { provide: providedSession({ points: true, pointIconUrl: "/icon.png" }) } });
        expect(body.get(".chat-mn").attributes("aria-label")).toBe("@Ted plus one point");
        expect(body.findAll(".chat-mn")[1].attributes("aria-label")).toBe("@Jo minus one point");
        expect(body.text()).toBe("@Ted+1. Thanks @Jo−1!");
        expect(body.get(".chat-point img").attributes()).toMatchObject({ src: "/icon.png", alt: "" });
        expect(body.find(".is-rolling").exists()).toBe(false);
        expect(pieces.map(piece => piece.text).join("")).toBe(text);

        // One that cannot be loaded leaves the plain point.
        await body.get(".chat-point img").trigger("error");
        expect(body.findAll(".chat-point")[0].find("img").exists()).toBe(false);
        expect(body.text()).toBe("@Ted+1. Thanks @Jo−1!");
    });

    test("off, missing or malformed data leaves the words alone", () => {
        expect(draw({ pieces, text }).text()).toBe(text);
        const global = { provide: providedSession({ points: true }) };
        for (const suffix of ["+++", " ++more", " --", "\n++"]) {
            expect(mount(MessageBody, { props: { pieces: [pieces[0], fallback(suffix)], text }, global }).text()).toBe("@Ted" + suffix);
        }
        const body = mount(MessageBody, { props: { pieces, text }, global });
        expect(body.text()).toContain("@Ted+1.");
        expect(body.find("img").exists()).toBe(false);
    });
});

test("copying a selection through a pill keeps the original spaces and signs", () => {
    const pieces: DisplayPiece[] = [{ type: "mention", text: "@Ted", person_alias_guid: "ted", point: 1 }, { type: "text", text: "   ++!" }];
    const body = mount(MessageBody, { attachTo: document.body, props: { pieces, text: "@Ted   ++!" }, global: { provide: providedSession({ points: true }) } });
    const selection = window.getSelection()!;
    selection.selectAllChildren(body.element);
    const setData = jest.fn();
    const event = new Event("copy", { bubbles: true, cancelable: true });
    Object.defineProperty(event, "clipboardData", { value: { setData } });
    body.element.dispatchEvent(event);
    selection.removeAllRanges();
    body.unmount();
    expect(setData).toHaveBeenCalledWith("text/plain", "@Ted   ++!");
    expect(event.defaultPrevented).toBe(true);
});

// A church with a Hebrew or Arabic speaking group writes both ways in one room. The direction is
// each row's own, so a list or a quote in the other direction keeps its marker at its own start.
test("each row of words takes its direction from its first letters, and code keeps its own", () => {
    const body = draw({
        text: "שלום\n> مرحبا\n- one\n```x```",
        pieces: [
            { type: "text", text: "שלום\n" },
            { type: "line", text: "> ", line: "quote" },
            { type: "text", text: "مرحبا\n" },
            { type: "line", text: "- ", line: "bullet" },
            { type: "text", text: "one\n" },
            { type: "code_block", text: "x = 1" }
        ]
    });

    expect(body.get(".chat-body-text").attributes("dir")).toBe("auto");
    expect(body.get("blockquote").attributes("dir")).toBe("auto");
    expect(body.get("ul").attributes("dir")).toBe("auto");
    expect(body.get("pre").attributes("dir")).toBeUndefined();
});
