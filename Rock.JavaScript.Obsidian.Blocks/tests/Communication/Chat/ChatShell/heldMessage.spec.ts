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
// A link's preview as a held message carries it. The platform reads the page a message links to
// after the message is stored and says so live with message.preview, which sets the message's
// metadata, or clears it when an edit changed the link; a message's row draws the card from it.
// The change is one of the message's own, so a delete or a hide, and a block, are never undone by
// a preview that lands after them.
import {
    applyMessageChange,
    blockedCopy,
    combine,
    isMessageChange,
    linkPreviewOf,
    quotingTitle
} from "../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { LinkPreview, MessageMetadata, TimelineMessage } from "../../../../src/Communication/Chat/ChatShell/types.partial";

const channel = "c0000001-0000-4000-8000-000000000000";

const card: LinkPreview = {
    url: "https://www.sunvalley.church/retreat",
    host: "www.sunvalley.church",
    site: "Sun Valley Church",
    title: "Fall Retreat 2026",
    description: "Three days of worship, rest and time together."
};

const stamped: MessageMetadata = { v: 1, preview: card };

function message(extra: Partial<TimelineMessage> = {}): TimelineMessage {
    return {
        id: 7,
        person_alias_guid: "a0000002-0000-4000-8000-000000000000",
        sender_nick_name: "Anna",
        message_type: "text",
        body: "Sign-ups are open: https://www.sunvalley.church/retreat",
        pieces: null,
        attachments: null,
        metadata: null,
        visibility: "visible",
        visibility_notice: null,
        edited_at: null,
        deleted_at: null,
        created_at: "2026-11-30T09:41:00Z",
        ...extra
    };
}

describe("message.preview", () => {
    test("is a change to a held message", () => {
        expect(isMessageChange("message.preview")).toBe(true);
    });

    test("sets the message's metadata, and a later one carrying none clears it", () => {
        const held = message();

        applyMessageChange(held, "message.preview", { id: 7, channel_id: channel, metadata: stamped });
        expect(held.metadata).toEqual(stamped);

        applyMessageChange(held, "message.preview", { id: 7, channel_id: channel, metadata: null });
        expect(held.metadata).toBeNull();
    });

    test("leaves the words alone", () => {
        const held = message();

        applyMessageChange(held, "message.preview", { id: 7, channel_id: channel, metadata: stamped });

        expect(held.body).toBe("Sign-ups are open: https://www.sunvalley.church/retreat");
        expect(held.edited_at).toBeNull();
    });

    test("never reaches a deleted or hidden message", () => {
        const deleted = message({ deleted_at: "2026-11-30T09:42:00Z", body: null });
        const hidden = message({ visibility: "hidden", visibility_notice: "Hidden.", body: null });

        applyMessageChange(deleted, "message.preview", { id: 7, channel_id: channel, metadata: stamped });
        applyMessageChange(hidden, "message.preview", { id: 7, channel_id: channel, metadata: stamped });

        expect(deleted.metadata).toBeNull();
        expect(hidden.metadata).toBeNull();
    });

    test("never reaches a message by someone the reader blocked", () => {
        const held = blockedCopy(message());

        applyMessageChange(held, "message.preview", { id: 7, channel_id: channel, metadata: stamped });

        expect(held.metadata).toBeNull();
    });
});

describe("the card a message draws", () => {
    test("is the preview the platform stored", () => {
        expect(linkPreviewOf(message({ metadata: stamped }))).toEqual(card);
    });

    test.each([
        ["no metadata", { metadata: null }],
        ["a preview the sender removed", { metadata: { v: 1, removed: true } }],
        ["a preview with no title", { metadata: { v: 1, preview: { ...card, title: "" } } }],
        ["a preview whose address is not text", { metadata: { v: 1, preview: { ...card, url: 42 } } as unknown as MessageMetadata }],
        ["metadata of another shape", { metadata: "unfurls" as unknown as MessageMetadata }],
        ["a message with files", { metadata: stamped, attachments: [{ id: "f1", kind: "file", name: "a.pdf" }] as unknown as TimelineMessage["attachments"] }],
        ["a deleted message", { metadata: stamped, deleted_at: "2026-11-30T09:42:00Z" }],
        ["a hidden message", { metadata: stamped, visibility: "hidden" }],
        ["a system line", { metadata: stamped, message_type: "system" }],
        ["a message by someone the reader blocked", { metadata: stamped, blocked: true }]
    ])("is none for %s", (_what, extra) => {
        expect(linkPreviewOf(message(extra as Partial<TimelineMessage>))).toBeNull();
    });

    test("carries the stored picture's path and size, and no picture of any other shape", () => {
        const image = { path: "10000000-0000-4000-8000-000000000001/3f2b6c1e-8a4d-4f7e-9b1a-2c3d4e5f6a7b.webp", width: 1280, height: 720 };
        const withImage = (value: unknown): MessageMetadata => ({ v: 1, preview: { ...card, image: value } }) as unknown as MessageMetadata;

        expect(linkPreviewOf(message({ metadata: withImage(image) }))).toEqual({ ...card, image });
        for (const bad of [
            { ...image, path: "https://cdn.example.org/a.jpg" },
            { ...image, path: "10000000-0000-4000-8000-000000000001/../x.svg" },
            { ...image, width: "1280" },
            { ...image, height: 0 },
            { ...image, width: 12.5 },
            "https://cdn.example.org/a.jpg",
            null
        ]) {
            expect(linkPreviewOf(message({ metadata: withImage(bad) }))).toEqual(card);
        }
    });

    test("leaves out a site or a description that is not text", () => {
        const preview = linkPreviewOf(message({ metadata: { v: 1, preview: { ...card, site: 3, description: {} } } as unknown as MessageMetadata }));

        expect(preview).toEqual({ ...card, site: null, description: null });
    });
});

// The strip over the box while a quote waits to be sent names whom it quotes, and for a reply in a
// direct message to a channel message, the channel too, as the platform names it: a public channel
// alone, so a private group is never named, here or on the sent message.
describe("the quote strip's title", () => {
    const ted = { sender_nick_name: "Ted", sender_last_name: "Decker" };

    test.each([
        ["a quote in the same room", { ...ted }, false, "Quoting Ted Decker"],
        ["a reply in a direct message to a public channel's message", { ...ted, room_name: "Prayer Requests" }, false, "Quoting Ted Decker in Prayer Requests"],
        ["a reply to a private group's message", { ...ted, room_name: null }, false, "Quoting Ted Decker"],
        ["the reader's own message", { ...ted }, true, "Quoting yourself"],
        ["a message whose sender is not named", { sender_nick_name: null, sender_last_name: null }, false, "Quoting a message"]
    ])("%s", (_what, quote, isOwn, title) => {
        expect(quotingTitle(quote, isOwn)).toBe(title);
    });
});

test("a fresh sender replaces the historical profile flag after reactivation, a ban or a block", () => {
    const inactive = message({ sender_is_inactive: true, sender_listed: false });
    expect(combine(inactive, message({ sender_listed: true })).sender_is_inactive).toBeUndefined();
    expect(combine(inactive, message({ sender_listed: false })).sender_is_inactive).toBeUndefined();
    expect(blockedCopy(inactive).sender_is_inactive).toBeFalsy();
});
