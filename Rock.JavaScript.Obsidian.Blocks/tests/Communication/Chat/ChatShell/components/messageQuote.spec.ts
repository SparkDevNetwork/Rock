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
// A message's quote, mounted: the message it quotes, drawn above it. In a direct message it is a
// quiet ghost of the original under a label saying who quoted whom; in a channel it is one reply
// line in the text column, opened by a reply arrow, with nothing reaching the author's face. Either way a click jumps to the original. An original
// that was deleted or hidden since is said so, and offers no jump.
//
// The component these tests are written to, components/messageQuote.partial.obs:
//
//   props: {
//       message: TimelineMessage,    the quoting message, carrying quoted_message_id and quoted as
//                                    every message object does: { id, person_alias_guid,
//                                    sender_nick_name, sender_last_name, sender_avatar_url, body,
//                                    pieces, visibility, visibility_notice, created_at, deleted_at }
//       isOwn: boolean,              the quoting message is the reader's
//       personAliasGuid: string,     the reader, to know a quote of their own message
//       isCommunity: boolean         a channel's reply line rather than the ghost
//   }
//   emits: jump(quotedMessageId)
//
// The quote is the element marked data-testid="message-quote", its label data-testid="quote-label"
// and its preview or gone sentence data-testid="quote-body".
import { readFileSync } from "fs";
import { join } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { providedSession } from "../sessionShapes";
import MessageQuote from "../../../../../src/Communication/Chat/ChatShell/components/messageQuote.partial.obs";
import { TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const me = "a0000001-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";
const ben = "a0000003-0000-4000-8000-000000000000";
const lee = "a0000007-0000-4000-8000-000000000000";

/** The quoted message as the platform sends it inside the quoting message. */
function quoted(extra: Record<string, unknown> = {}): Record<string, unknown> {
    return {
        id: 40,
        person_alias_guid: anna,
        sender_nick_name: "Anna",
        sender_last_name: "Reyes",
        sender_avatar_url: null,
        body: "Morning all",
        pieces: null,
        visibility: "visible",
        visibility_notice: null,
        created_at: "2026-10-15T09:00:00Z",
        deleted_at: null,
        ...extra
    };
}

const nobodyQuoted = Symbol("no quote");

/** The quoting message, from Ben unless told otherwise. */
function reply(from: string, quote: Record<string, unknown> | null | typeof nobodyQuoted = quoted()): TimelineMessage {
    return {
        id: 50,
        person_alias_guid: from,
        sender_nick_name: from === me ? "Jordan" : "Ben",
        sender_last_name: from === me ? "Ellis" : "Okafor",
        message_type: "text",
        body: "Count me in",
        pieces: null,
        blocks: null,
        created_at: "2026-10-15T09:05:00Z",
        quoted_message_id: 40,
        quoted: quote === nobodyQuoted ? null : quote
    } as unknown as TimelineMessage;
}

function draw(message: TimelineMessage, extra: { isOwn?: boolean, isCommunity?: boolean } = {}): VueWrapper {
    return mount(MessageQuote, { props: { message, isOwn: message.person_alias_guid === me, isCommunity: false, ...extra }, global: { provide: providedSession({ me: { personAliasGuid: me } }) } });
}

function quote(w: VueWrapper): ReturnType<VueWrapper["get"]> {
    return w.get("[data-testid='message-quote']");
}

function plain(text: string): string {
    return text.replace(/\s+/g, " ").trim();
}

describe("the label, by who quoted whom", () => {
    test.each([
        ["someone quoting another person", reply(ben, quoted()), "Replied to Anna"],
        ["the reader quoting another person", reply(me, quoted()), "You replied to Anna"],
        ["someone quoting the reader", reply(ben, quoted({ person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Ellis" })), "Replied to you"],
        ["the reader quoting themselves", reply(me, quoted({ person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Ellis" })), "You replied to yourself"],
        ["someone quoting their own message", reply(ben, quoted({ person_alias_guid: ben, sender_nick_name: "Ben", sender_last_name: "Okafor" })), "Replied to their message"],
        ["a quote the platform no longer sends", reply(ben, nobodyQuoted), "Replied to a message"]
    ])("%s", (_who, message, label) => {
        const w = draw(message);

        expect(plain(w.get("[data-testid='quote-label']").text())).toBe(label);
    });

    test("the reader's alias matches in any letter case", () => {
        const w = draw(reply(ben, quoted({ person_alias_guid: me.toUpperCase(), sender_nick_name: "Jordan", sender_last_name: "Ellis" })));

        expect(plain(w.get("[data-testid='quote-label']").text())).toBe("Replied to you");
    });
});

describe("the ghost quote, in a direct message", () => {
    // A box clips what overflows at its padding's edge, so two lines clamped in the padded ghost
    // showed the top of a third in its bottom padding. The words are clamped in a box of their own,
    // with no padding, inside the ghost that pads them.
    test("clamps the words to two lines in a box of their own, so no third line's top shows", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageQuote.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const rule = (selector: string): string => new RegExp("(?:^|\\n)" + selector.replace(/[.-]/g, "\\$&") + "\\s*\\{([^}]*)\\}").exec(style)?.[1] ?? "";

        const clamp = rule(".chat-quote-clamp");
        expect(clamp).toMatch(/-webkit-line-clamp:\s*2/);
        expect(clamp).toMatch(/overflow:\s*hidden/);
        expect(clamp).not.toMatch(/padding/);
        expect(rule(".chat-quote-body")).not.toMatch(/line-clamp/);

        const w = draw(reply(ben, quoted()));
        expect(w.get("[data-testid='quote-body'] .chat-quote-clamp").text()).toBe(plain(w.get("[data-testid='quote-body']").text()));
    });

    test("previews the original's text, a mention as the person's name, never the token", () => {
        const w = draw(reply(ben, quoted({ body: `Ask <@${lee}>`, pieces: [{ type: "text", text: "Ask " }, { type: "mention", text: "@Lee Leader", person_alias_guid: lee }] })));

        expect(plain(w.get("[data-testid='quote-body']").text())).toBe("Ask @Lee Leader");
        expect(w.text()).not.toContain("<@");
    });

    test("takes the own tint when it quotes the reader's message, and not otherwise", () => {
        const mine = draw(reply(ben, quoted({ person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Ellis" })));
        const annas = draw(reply(ben, quoted()));

        expect(quote(mine).classes()).toContain("is-self");
        expect(quote(annas).classes()).not.toContain("is-self");
    });

    test("is a button that asks to jump to the original, named for it", async () => {
        const w = draw(reply(ben, quoted()));

        expect(quote(w).element.tagName).toBe("BUTTON");
        expect(plain(quote(w).attributes("aria-label") ?? "")).toBe("Jump to Anna Reyes's message: Morning all");

        await quote(w).trigger("click");

        expect(w.emitted("jump")).toEqual([[40]]);
    });

    test("draws no reply line", () => {
        const w = draw(reply(ben, quoted()));

        expect(quote(w).classes()).not.toContain("is-community");
        expect(w.find("[data-testid='quote-spine']").exists()).toBe(false);
    });
});

describe("an original that is gone", () => {
    test.each([
        ["deleted", quoted({ deleted_at: "2026-10-15T09:03:00Z", body: null }), "Original message was deleted."],
        ["hidden", quoted({ visibility: "hidden", visibility_notice: "Hidden by a moderator.", body: null }), "Original message is unavailable."],
        ["removed", quoted({ visibility: "removed", visibility_notice: "Removed by staff.", body: null }), "Original message is unavailable."],
        ["no longer sent", nobodyQuoted, "Original message was deleted."]
    ] as Array<[string, Record<string, unknown> | typeof nobodyQuoted, string]>)("%s: says so, and offers no jump", async (_how, original, sentence) => {
        const w = draw(reply(ben, original));

        expect(plain(w.get("[data-testid='quote-body']").text())).toBe(sentence);
        expect(quote(w).classes()).toContain("is-gone");
        expect(quote(w).element.tagName).not.toBe("BUTTON");

        await quote(w).trigger("click");
        expect(w.emitted("jump")).toBeUndefined();
    });

    test("in a channel's reply line, the same sentence, with no jump", async () => {
        const w = draw(reply(ben, quoted({ deleted_at: "2026-10-15T09:03:00Z", body: null })), { isCommunity: true });

        expect(plain(w.get("[data-testid='quote-body']").text())).toBe("Original message was deleted.");
        expect(w.find("button").exists()).toBe(false);
    });
});

describe("the reply line, in a channel", () => {
    test("opens with a reply arrow, draws no connector, and names the quoted person over a one-line preview", () => {
        const w = draw(reply(ben, quoted()), { isCommunity: true });

        expect(quote(w).classes()).toContain("is-community");
        expect(w.find("[data-testid='quote-spine']").exists()).toBe(false);
        expect(w.get("button [data-testid='quote-arrow']").exists()).toBe(true);
        expect(w.get("[data-testid='quote-name']").text()).toBe("Anna Reyes");
        expect(plain(w.get("[data-testid='quote-body']").text())).toBe("Morning all");
    });

    test("names the reader as You", () => {
        const w = draw(reply(ben, quoted({ person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Ellis" })), { isCommunity: true });

        expect(w.get("[data-testid='quote-name']").text()).toBe("You");
    });

    test("is a button named for who was quoted, the preview and the jump", () => {
        const w = draw(reply(ben, quoted()), { isCommunity: true });

        expect(plain(w.get("button").attributes("aria-label") ?? "")).toBe("Replied to Anna: Morning all. Jump to the original");
    });

    test("a gone original keeps the reply arrow, with the sentence and no jump", () => {
        const w = draw(reply(ben, quoted({ visibility: "hidden", body: null })), { isCommunity: true });

        expect(w.find("[data-testid='quote-arrow']").exists()).toBe(true);
        expect(w.find("[data-testid='quote-spine']").exists()).toBe(false);
        expect(plain(w.get("[data-testid='quote-body']").text())).toBe("Original message is unavailable.");
    });

    test("its style starts the line at the text column and draws no connector", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageQuote.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));

        expect(style).not.toMatch(/spine/);
        expect(style).toMatch(/\.chat-quote-row\s*>\s*\*\s*\{[^}]*grid-column:\s*2/);
    });

    test("a click asks to jump to the original", async () => {
        const w = draw(reply(ben, quoted()), { isCommunity: true });

        await w.get("button").trigger("click");

        expect(w.emitted("jump")).toEqual([[40]]);
    });
});

// A quoted message of files alone reads as its files, in the platform's words.
describe("a quote of files alone", () => {
    test("reads as its files", () => {
        const photo = { id: "d1", key: "t/d1", kind: "image", name: "p.jpg", size: 9, type: "image/jpeg", width: 4, height: 3 };
        const wrapper = draw(reply(ben, quoted({ body: null, attachments: [photo, { ...photo, id: "d2" }] })));

        expect(wrapper.get("[data-testid='quote-body']").text()).toBe("2 photos");
    });
});

// A forward sent with no note has no words or files of its own; the platform sends its quote so,
// and it reads as the platform previews that forward, never as a blank quote.
describe("a quote of a forward with no note", () => {
    test.each([["a direct message", false], ["a channel", true]])("in %s reads as the platform previews the forward", (_where, isCommunity) => {
        const wrapper = draw(reply(ben, quoted({ body: null, pieces: null, attachments: null })), { isCommunity });

        expect(plain(wrapper.get("[data-testid='quote-body']").text())).toBe("Forwarded a message");
    });
});

// A GIF is shown by the one word the platform's previews use, never its title or a file name.
describe("a quote of a GIF alone", () => {
    test("reads as GIF", () => {
        const gif = { id: "g1", kind: "gif", slug: "thanks", title: "Thank you dance", url: "https://static.klipy.com/a.mp4", still: "https://static.klipy.com/a.jpg", width: 498, height: 280 };
        const wrapper = draw(reply(ben, quoted({ body: null, attachments: [gif] })));

        expect(wrapper.get("[data-testid='quote-body']").text()).toBe("GIF");
    });
});

describe("a quote of someone the reader blocked", () => {
    const withheld = quoted({ sender_nick_name: null, sender_last_name: null, body: null, blocked: true });

    test.each([false, true])("says no more of itself than the row would, and offers no jump (in a channel: %s)", isCommunity => {
        const wrapper = draw(reply(ben, withheld), { isCommunity });

        expect(wrapper.get("[data-testid='quote-body']").text()).toBe("Message from someone you blocked.");
        expect(wrapper.find("button").exists()).toBe(false);
        expect(wrapper.find("[data-testid='quote-name']").exists()).toBe(false);
    });
});

// A quote reads as the message it quotes reads: a glyph as the glyph, a link as its short address.
describe("the quote's words", () => {
    const pieces = [
        { type: "emoji", text: ":tada:", code: "tada", emoji: "🎉", label: "party popper" },
        { type: "text", text: " see " },
        { type: "link", text: "https://cedarhill.church/hike", url: "https://cedarhill.church/hike" }
    ];

    test.each([["a direct message", false], ["a channel", true]])("in %s read a glyph and a link as the message draws them", (_where, isCommunity) => {
        const w = draw(reply(ben, quoted({ body: ":tada: see https://cedarhill.church/hike", pieces })), { isCommunity });

        expect(w.get("[data-testid='quote-body']").text()).toBe("🎉 see cedarhill.church/hike");
    });
});

// A reply to a channel message in a direct message with its author: the same ghost and reply
// line, its label also naming the channel the original is in, but only as the platform names it,
// a public channel alone. It opens the original where the platform names the original's room, as
// a link to the message inside chat that the frame opens in place, and is no control elsewhere.
describe("a reply in a direct message to a channel message", () => {
    const room = "c0000001-0000-4000-8000-000000000000";
    const inChannel = (extra: Record<string, unknown> = {}): Record<string, unknown> => quoted({ kind: "reply", room_name: "Prayer Requests", channel_id: room, parent_id: null, ...extra });

    test.each([
        ["the reader's reply", me, inChannel(), "You replied to Anna in Prayer Requests"],
        ["a reply to the reader", ben, inChannel({ person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Ellis" }), "Replied to you in Prayer Requests"],
        ["a reply from a private group, never named", me, inChannel({ room_name: null }), "You replied to Anna"]
    ])("%s names the room in its label as the platform names it", (_who, from, original, label) => {
        const w = draw(reply(from, original));

        expect(plain(w.get("[data-testid='quote-label']").text())).toBe(label);
    });

    test("where the platform names the original's room, the ghost is a link to the message there, and asks for no jump in this room", async () => {
        const w = draw(reply(me, inChannel()));

        expect(quote(w).element.tagName).toBe("A");
        const href = new URL(quote(w).attributes("href")!, "http://localhost/");
        expect(href.searchParams.get("ChannelGuid")).toBe(room);
        expect(href.searchParams.get("Message")).toBe("40");
        expect(plain(quote(w).attributes("aria-label") ?? "")).toBe("Open Anna Reyes's message in Prayer Requests: Morning all");

        await quote(w).trigger("click");
        expect(w.emitted("jump")).toBeUndefined();
    });

    test("where the platform names no room, the ghost is no link and no button", () => {
        const w = draw(reply(me, inChannel({ channel_id: null })));

        expect(w.find("a").exists()).toBe(false);
        expect(w.find("button").exists()).toBe(false);
        expect(plain(w.get("[data-testid='quote-body']").text())).toBe("Morning all");
    });

    test("in a channel's look, the reply line names the room after the person and links to the original", () => {
        const w = draw(reply(me, inChannel()), { isCommunity: true });

        expect(plain(w.get("[data-testid='quote-room']").text())).toBe("in Prayer Requests");
        const link = w.get("a.chat-quote-line");
        expect(new URL(link.attributes("href")!, "http://localhost/").searchParams.get("Message")).toBe("40");
        expect(w.find("button").exists()).toBe(false);
    });

    test("an original gone since says so as any quote does, with no link", () => {
        const w = draw(reply(me, inChannel({ deleted_at: "2026-12-08T10:00:00Z", body: null })));

        expect(plain(w.get("[data-testid='quote-body']").text())).toBe("Original message was deleted.");
        expect(w.find("a").exists()).toBe(false);
    });
});

test.each([true, false])("the quoted words take their direction from their first letters, in a channel %s", isCommunity => {
    const w = draw(reply(me, quoted({ body: "מה שלומך?", pieces: null })), { isCommunity });

    expect(w.get("[data-testid='quote-body']").element.closest("[dir]") ?? w.get("[data-testid='quote-body'] [dir]").element).toHaveProperty("dir", "auto");
});
