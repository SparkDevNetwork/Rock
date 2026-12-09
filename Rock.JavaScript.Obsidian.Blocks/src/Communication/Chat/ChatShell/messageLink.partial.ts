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
// A link to one message: the chat page's own address naming the message's conversation and the
// message, and for a reply its thread's root, in the page parameters Rock reads into the block's
// init box, as a push's tap and a missed-message email's button already spell them. It carries ids
// only, never a message's words or a room's name, so a link passed on says nothing about a room;
// whoever opens it reads only what the platform lets them.
//
// Both directions live here, the menu's copy writing a link and a press inside chat reading one
// back, and the page letting go of the link it was opened at, so the format has one owner.

import { TimelineMessage } from "./types.partial";

/** A place in chat a link names: a conversation, and in it a message, in its thread for a reply. */
export type LinkedPlace = {
    channelId: string;

    /** The thread's root, for a link to a reply; null otherwise. */
    rootId: number | null;

    /** The message to land on; null for a link to the conversation alone. */
    messageId: number | null;
};

/** The page parameters the chat reads from its address, which a link it writes replaces. */
const chatParameters = ["channelguid", "threadroot", "message", "chatsettings"];

/** The parameters that name a place in chat, which a page opened at a link lets go of. */
const placeParameters = ["channelguid", "threadroot", "message"];

/** A conversation's id as a link spells it: a guid, in any case. */
const channelPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** A message's id as a link spells it: digits only. */
const messagePattern = /^[0-9]{1,15}$/;

/**
 * The link to a message: the page's address with its own parameters kept, so a page reached by its
 * id still is, and the chat's and its hash replaced, so a link copied on a page opened from another
 * link names only this message. The thread's root comes before the message, as Rock's links have it.
 *
 * @param pageHref The chat page's address, as the browser shows it.
 * @param channelId The message's conversation.
 * @param message The message, by its id and, for a reply, its root.
 *
 * @returns The link.
 */
export function messageLinkOf(pageHref: string, channelId: string, message: Pick<TimelineMessage, "id" | "parent_id">): string {
    const url = new URL(pageHref);
    url.hash = "";
    for (const name of Array.from(url.searchParams.keys())) {
        if (chatParameters.includes(name.toLowerCase())) {
            url.searchParams.delete(name);
        }
    }

    url.searchParams.set("ChannelGuid", channelId);
    if (message.parent_id) {
        url.searchParams.set("ThreadRoot", String(message.parent_id));
    }
    url.searchParams.set("Message", String(message.id));

    return url.toString();
}

/**
 * The place a link pressed inside chat names, when it is a link to this chat page: the same site
 * and path, naming a conversation. Rock reads parameter names without regard to case and drops a
 * malformed id, and so does this, so a link opens in place exactly as it would on a fresh page.
 *
 * @param href The link's address, as written or relative to the page.
 * @param pageHref The chat page's address.
 *
 * @returns The place, or null for any other link.
 */
export function linkedPlaceOf(href: string, pageHref: string): LinkedPlace | null {
    let url: URL;
    let page: URL;
    try {
        page = new URL(pageHref);
        url = new URL(href, page);
    }
    catch {
        return null;
    }

    if (url.origin !== page.origin || url.pathname.toLowerCase() !== page.pathname.toLowerCase()) {
        return null;
    }

    const read = (name: string): string | null => {
        for (const [key, value] of url.searchParams) {
            if (key.toLowerCase() === name) {
                return value;
            }
        }
        return null;
    };

    const channel = read("channelguid");
    if (!channel || !channelPattern.test(channel)) {
        return null;
    }

    const idOf = (value: string | null): number | null => value && messagePattern.test(value) && Number(value) > 0 ? Number(value) : null;

    return { channelId: channel.toLowerCase(), rootId: idOf(read("threadroot")), messageId: idOf(read("message")) };
}

/**
 * Lets go of the place a page was opened at from its address, once the page has read it: the
 * conversation, the root and the message go, the page's own parameters and its hash stay. A reload,
 * or a phone's tab the browser discarded and restores, then opens chat as the person left it,
 * rather than landing on the message again or saying again that it isn't available. The entry is
 * rewritten in place with its state kept, never added to, so Back still leaves the page in one
 * step and the chat's own steps of Back keep their marks.
 *
 * @param host The page's address and its history.
 */
export function forgetLinkedPlace(host: { location: Pick<Location, "href">, history: Pick<History, "state" | "replaceState"> }): void {
    const url = new URL(host.location.href);
    const named = Array.from(url.searchParams.keys()).filter(name => placeParameters.includes(name.toLowerCase()));
    if (named.length === 0) {
        return;
    }

    for (const name of named) {
        url.searchParams.delete(name);
    }

    host.history.replaceState(host.history.state, "", url.toString());
}
