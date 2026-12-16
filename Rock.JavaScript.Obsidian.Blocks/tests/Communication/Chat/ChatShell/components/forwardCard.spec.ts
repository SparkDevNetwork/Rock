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
// A forwarded message's card, mounted: the link preview's card shell holding a message brought from
// another conversation. A tinted mark with the forward glyph leads; then where it came from and
// when, the author's face and name, the words whole at message size, and its files. The words and
// files are the ones the platform froze when it was forwarded, so a later edit never reaches them.
//
// A room is named only where the platform names it: to a reader in the original's room, and to
// anyone else only for a public channel, since a private group's name would tell a reader outside it
// that it exists. An original deleted or hidden
// since says so in the words' place, its author line kept; one by someone the reader blocked says
// no more than the blocked row would. The card opens the original only where the platform names
// the original's room, as a link to the message inside chat that the frame opens in place;
// anywhere else it is no link at all.
//
// The component these tests are written to, components/forwardCard.partial.obs:
//
//   props: {
//       quoted: QuotedMessage,   the original as the forward carries it, with kind "forward",
//                                room_name, channel_id and parent_id where the platform gives them
//       isOwn: boolean           the forward is the reader's, so its files take the own side
//   }
//
// The card is data-testid="forward-card", its mark forward-card-mark, its lines forward-card-site,
// forward-card-author (the author's name) and forward-card-body, its gone sentence forward-card-gone and its link
// forward-card-link.
import { mount, VueWrapper } from "@vue/test-utils";
import { providedSession } from "../sessionShapes";
import ForwardCard from "../../../../../src/Communication/Chat/ChatShell/components/forwardCard.partial.obs";
import { QuotedMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";

const me = "a0000001-0000-4000-8000-000000000000";
const linda = "a0000002-0000-4000-8000-000000000000";
const room = "c0000001-0000-4000-8000-000000000000";

/** December 7 of this year, at noon, so the card names it by month and day alone. */
const thisDecember = new Date(new Date().getFullYear(), 11, 7, 12).toISOString();

function original(extra: Partial<QuotedMessage> = {}): QuotedMessage {
    return {
        id: 40,
        kind: "forward",
        room_name: "Prayer Requests",
        channel_id: room,
        parent_id: null,
        person_alias_guid: linda,
        sender_nick_name: "Linda",
        sender_last_name: "Hayes",
        sender_avatar_url: null,
        body: "Bob has a hearing appointment Monday and is convinced he does not need one.",
        pieces: null,
        attachments: null,
        visibility: "visible",
        visibility_notice: null,
        created_at: thisDecember,
        deleted_at: null,
        ...extra
    };
}

function draw(quoted: QuotedMessage, isOwn = false): VueWrapper {
    return mount(ForwardCard, { props: { quoted, isOwn }, global: { provide: providedSession({ me: { personAliasGuid: me } }) } });
}

function plain(text: string): string {
    return text.replace(/\s+/g, " ").trim();
}

describe("the card", () => {
    test("leads with the forward mark, drawn only, then where it came from, who wrote it and the words whole", () => {
        const w = draw(original());
        const card = w.get("[data-testid='forward-card']").element.firstElementChild!;
        const mark = w.get("[data-testid='forward-card-mark']");

        expect(card.firstElementChild).toBe(mark.element);
        expect(mark.attributes("aria-hidden")).toBe("true");
        expect(mark.findAll("svg path").length).toBeGreaterThan(0);
        expect(plain(w.get("[data-testid='forward-card-site']").text())).toBe("Forwarded from Prayer Requests · Dec 7");
        expect(w.get(".chat-fwd-date").text()).toContain("Dec 7");
        expect(plain(w.get("[data-testid='forward-card-author']").text())).toBe("Linda Hayes");
        expect(plain(w.get("[data-testid='forward-card-body']").text())).toBe("Bob has a hearing appointment Monday and is convinced he does not need one.");
    });

    test("never names a room the platform does not name, as a private group, and says only that it was forwarded and when", () => {
        const w = draw(original({ room_name: null }));

        expect(plain(w.get("[data-testid='forward-card-site']").text())).toBe("Forwarded · Dec 7");
        expect(plain(w.get("[data-testid='forward-card-author']").text())).toBe("Linda Hayes");
    });

    test("names a private group the platform names to a reader in it, and opens the original there", () => {
        const w = draw(original({ room_name: "Decker Group" }));

        expect(plain(w.get("[data-testid='forward-card-site']").text())).toBe("Forwarded from Decker Group · Dec 7");
        expect(w.get("[data-testid='forward-card-link']").attributes("aria-label")).toBe("Open the original message in Decker Group");
    });

    test("names the year of a message from another year", () => {
        const w = draw(original({ created_at: new Date(2024, 2, 3, 12).toISOString() }));

        expect(plain(w.get("[data-testid='forward-card-site']").text())).toBe("Forwarded from Prayer Requests · Mar 3, 2024");
    });

    test("draws the words in their pieces, a copied mention as its chip", () => {
        const w = draw(original({
            body: "Thanks @Ted",
            pieces: [{ type: "text", text: "Thanks " }, { type: "mention", text: "@Ted Decker", person_alias_guid: "a0000009-0000-4000-8000-000000000000" }]
        } as Partial<QuotedMessage>));

        expect(plain(w.get("[data-testid='forward-card-body']").text())).toContain("Ted Decker");
        expect(w.get("[data-testid='forward-card-body']").find(".chat-mn").exists()).toBe(true);
    });

    test("draws the original's files under its words", () => {
        const w = draw(original({
            attachments: [{ id: "f1", key: "t/a.pdf", kind: "file", name: "Schedule.pdf", size: 2048, type: "application/pdf" }]
        } as Partial<QuotedMessage>));

        const files = w.get("[data-testid='forward-card-files']");
        expect(files.text()).toContain("Schedule.pdf");
        expect(w.get("[data-testid='forward-card-body']").element.compareDocumentPosition(files.element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });

    test("a forward of files alone draws no empty words line", () => {
        const w = draw(original({
            body: null,
            attachments: [{ id: "f1", key: "t/a.pdf", kind: "file", name: "Schedule.pdf", size: 2048, type: "application/pdf" }]
        } as Partial<QuotedMessage>));

        expect(w.find("[data-testid='forward-card-body']").exists()).toBe(false);
        expect(w.get("[data-testid='forward-card-files']").text()).toContain("Schedule.pdf");
    });

    test("markup and Lava in the words stay their text", () => {
        const pasted = "<img src=x onerror=alert(1)> {{ 'Lava ran' | Upcase }}";
        const w = draw(original({ body: pasted }));

        expect(w.find("img").exists()).toBe(false);
        expect(plain(w.get("[data-testid='forward-card-body']").text())).toBe(pasted);
        expect(w.text()).not.toContain("LAVA RAN");
    });
});

describe("an original gone since", () => {
    test.each([
        ["deleted", { deleted_at: "2026-12-08T10:00:00Z", body: null }, "Original message was deleted."],
        ["hidden by a moderator", { visibility: "hidden", body: null }, "Original message is unavailable."],
        ["removed", { visibility: "removed", body: null }, "Original message is unavailable."]
    ])("%s says so in the words' place, its author line kept, its files gone", (_how, extra, sentence) => {
        const w = draw(original({
            ...extra,
            attachments: [{ id: "f1", key: "t/a.pdf", kind: "file", name: "Schedule.pdf", size: 2048, type: "application/pdf" }]
        } as Partial<QuotedMessage>));

        expect(plain(w.get("[data-testid='forward-card-gone']").text())).toBe(sentence);
        expect(w.find("[data-testid='forward-card-body']").exists()).toBe(false);
        expect(w.find("[data-testid='forward-card-files']").exists()).toBe(false);
        expect(plain(w.get("[data-testid='forward-card-author']").text())).toBe("Linda Hayes");
        expect(w.find("[data-testid='forward-card-link']").exists()).toBe(false);
    });

    test("one by someone the reader blocked says no more than the blocked row would: no author, words or files", () => {
        const w = draw(original({
            blocked: true,
            body: null,
            sender_nick_name: null,
            sender_last_name: null,
            person_alias_guid: null
        }));

        expect(plain(w.get("[data-testid='forward-card-gone']").text())).toBe("Message from someone you blocked.");
        expect(w.find("[data-testid='forward-card-author']").exists()).toBe(false);
        expect(w.find("[data-testid='forward-card-body']").exists()).toBe(false);
        expect(w.find("[data-testid='forward-card-link']").exists()).toBe(false);
    });

    test("a source room gone whole still draws the words the forward froze, with no author or link", () => {
        const w = draw(original({ id: null as unknown as number, channel_id: null, room_name: null, person_alias_guid: null, sender_nick_name: null, sender_last_name: null }));

        expect(plain(w.get("[data-testid='forward-card-body']").text())).toBe("Bob has a hearing appointment Monday and is convinced he does not need one.");
        expect(w.find("[data-testid='forward-card-author']").exists()).toBe(false);
        expect(w.find("[data-testid='forward-card-link']").exists()).toBe(false);
    });
});

describe("opening the original", () => {
    test("where the platform names its room, the card is a link to the message inside chat, named for where it goes", () => {
        const w = draw(original());
        const links = w.findAll("a");

        expect(links).toHaveLength(1);
        const link = w.get("[data-testid='forward-card-link']");
        expect(link.element).toBe(links[0].element);
        const href = new URL(link.attributes("href")!, "http://localhost/");
        expect(href.searchParams.get("ChannelGuid")).toBe(room);
        expect(href.searchParams.get("Message")).toBe("40");
        expect(link.attributes("target")).toBeUndefined();
        expect(link.attributes("aria-label")).toBe("Open the original message in Prayer Requests");
    });

    test("a reply forwarded links into its thread", () => {
        const w = draw(original({ parent_id: 31 }));
        const href = new URL(w.get("[data-testid='forward-card-link']").attributes("href")!, "http://localhost/");

        expect(href.searchParams.get("ThreadRoot")).toBe("31");
        expect(href.searchParams.get("Message")).toBe("40");
    });

    test("where the platform names no room, as for a reader outside it, the card is no link and no button", () => {
        const w = draw(original({ channel_id: null }));

        expect(w.find("a").exists()).toBe(false);
        expect(w.find("button").exists()).toBe(false);
    });

    test("a private room's link names no room", () => {
        const w = draw(original({ room_name: null }));

        expect(w.get("[data-testid='forward-card-link']").attributes("aria-label")).toBe("Open the original message");
    });
});
