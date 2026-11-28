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
