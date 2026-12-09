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
// A link to one message is the chat page's own address naming the message's conversation and the
// message, and for a reply its thread's root: the page parameters Rock reads into the block, a
// push's tap and a missed-message email's button already use. It carries ids only, never the
// message's words or its room's name. The same format is read back when such a link is pressed
// inside chat, so it can open in place.
import { forgetLinkedPlace, linkedPlaceOf, messageLinkOf } from "../../../../src/Communication/Chat/ChatShell/messageLink.partial";

const channel = "c0000001-0000-4000-8000-000000000000";
const page = "https://church.example.org/chat";

describe("a message's link", () => {
    test("names the conversation and the message on the chat page", () => {
        expect(messageLinkOf(page, channel, { id: 42, parent_id: null })).toBe(`${page}?ChannelGuid=${channel}&Message=42`);
    });

    test("a reply names its thread's root before the message, as a push's tap does", () => {
        expect(messageLinkOf(page, channel, { id: 43, parent_id: 40 })).toBe(`${page}?ChannelGuid=${channel}&ThreadRoot=40&Message=43`);
    });

    // A page reached by its id keeps it; a link the page itself was opened with, and its hash, go,
    // so a link copied on a page opened from another link names only this message.
    test("keeps the page's own parameters and drops the chat's and the hash", () => {
        const opened = `https://church.example.org/Default.aspx?PageId=412&channelguid=c0000009-0000-4000-8000-000000000000&ThreadRoot=7&MESSAGE=8&ChatSettings=notifications#top`;

        expect(messageLinkOf(opened, channel, { id: 42, parent_id: null })).toBe(`https://church.example.org/Default.aspx?PageId=412&ChannelGuid=${channel}&Message=42`);
    });

    test("carries only ids, never the message's words", () => {
        const link = messageLinkOf(page, channel, { id: 42, parent_id: null, body: "the secret plan" } as { id: number, parent_id: number | null });

        expect(link).not.toContain("secret");
        expect([...new URL(link).searchParams.keys()]).toEqual(["ChannelGuid", "Message"]);
    });
});

describe("reading a link pressed in chat", () => {
    test("a link to a message on this page names its conversation and message", () => {
        expect(linkedPlaceOf(`${page}?ChannelGuid=${channel.toUpperCase()}&Message=42`, page)).toEqual({ channelId: channel, rootId: null, messageId: 42 });
    });

    test("a link to a reply names its root too, the parameters read whatever their case", () => {
        expect(linkedPlaceOf(`${page}?channelguid=${channel}&threadroot=40&message=43`, `${page}?ChannelGuid=c0000002-0000-4000-8000-000000000000`)).toEqual({ channelId: channel, rootId: 40, messageId: 43 });
    });

    test("a link to a conversation alone names no message", () => {
        expect(linkedPlaceOf(`${page}?ChannelGuid=${channel}`, page)).toEqual({ channelId: channel, rootId: null, messageId: null });
    });

    test("a link relative to the page is read against it", () => {
        expect(linkedPlaceOf(`/chat?ChannelGuid=${channel}&Message=42`, page)).toEqual({ channelId: channel, rootId: null, messageId: 42 });
    });

    // Only this page's links open in place; anything else is the browser's to open.
    test("another page, another site or no conversation is not a link to this chat", () => {
        expect(linkedPlaceOf(`https://church.example.org/other?ChannelGuid=${channel}&Message=42`, page)).toBeNull();
        expect(linkedPlaceOf(`https://elsewhere.example.org/chat?ChannelGuid=${channel}&Message=42`, page)).toBeNull();
        expect(linkedPlaceOf(`${page}?Message=42`, page)).toBeNull();
        expect(linkedPlaceOf("mailto:someone@example.org", page)).toBeNull();
    });

    // As Rock reads a link typed or pasted wrong: anything malformed is dropped.
    test("a malformed conversation is not a link; a malformed message or root is dropped", () => {
        expect(linkedPlaceOf(`${page}?ChannelGuid=not-a-guid&Message=42`, page)).toBeNull();
        expect(linkedPlaceOf(`${page}?ChannelGuid=${channel}&ThreadRoot=x&Message=-4`, page)).toEqual({ channelId: channel, rootId: null, messageId: null });
        expect(linkedPlaceOf(`${page}?ChannelGuid=${channel}&Message=1.5`, page)).toEqual({ channelId: channel, rootId: null, messageId: null });
    });
});

// A page opened at a link has read it into the block; the address then lets it go, so a reload,
// or a phone's tab the browser discarded and restores, opens chat as the person left it rather
// than landing on the message again or saying again that it isn't available. The entry is
// rewritten in place, its state kept, so Back still leaves the page as it did.
describe("letting go of the link a page opened at", () => {
    function host(href: string): { location: { href: string }, history: { state: unknown, replaceState: jest.Mock } } {
        const state = { rockChat: { depth: 0 } };
        return { location: { href }, history: { state, replaceState: jest.fn() } };
    }

    test("drops the conversation, the root and the message, whatever their case, keeping the page's own parameters, its hash and its entry's state", () => {
        const opened = host("https://church.example.org/Default.aspx?PageId=412&channelguid=c0000009-0000-4000-8000-000000000000&ThreadRoot=7&MESSAGE=8&ChatSettings=notifications#top");

        forgetLinkedPlace(opened);

        expect(opened.history.replaceState).toHaveBeenCalledTimes(1);
        expect(opened.history.replaceState).toHaveBeenCalledWith(opened.history.state, "", "https://church.example.org/Default.aspx?PageId=412&ChatSettings=notifications#top");
    });

    test("leaves an address that names no link as it is", () => {
        const plain = host(`${page}?PageId=412`);

        forgetLinkedPlace(plain);

        expect(plain.history.replaceState).not.toHaveBeenCalled();
    });
});
