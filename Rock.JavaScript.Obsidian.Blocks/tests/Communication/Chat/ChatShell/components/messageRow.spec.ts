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
// One message row, mounted, in both looks: a channel's Community rows and a direct message's
// Conversational bubbles, picked by the conversation's kind alone. A stored message and the person's own message that
// is still sending or failed draw through the same row, so a send settles in place rather than
// jumping from a list below the timeline. Every state draws its words and a marker the styles and
// the screenshots key on. A mention the server admitted is a chip; anything the server has not
// admitted, a pending body above all, is plain text and never the raw token.
import { readdirSync, readFileSync } from "fs";
import { join } from "path";
import { mount, VueWrapper } from "@vue/test-utils";
import { defineComponent, nextTick, reactive } from "vue";
import MessageRow from "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs";
import { providedSession } from "../sessionShapes";
import Avatar from "../../../../../src/Communication/Chat/ChatShell/ui/avatar.partial.obs";
import Icon from "../../../../../src/Communication/Chat/ChatShell/ui/icon.partial.obs";
import BlockCard from "../../../../../src/Communication/Chat/ChatShell/components/blockCard.partial.obs";
import MessageQuote from "../../../../../src/Communication/Chat/ChatShell/components/messageQuote.partial.obs";
import MessageReactions from "../../../../../src/Communication/Chat/ChatShell/components/messageReactions.partial.obs";
import LinkPreview from "../../../../../src/Communication/Chat/ChatShell/components/linkPreview.partial.obs";
import { ActionBarDock, useActionBar } from "../../../../../src/Communication/Chat/ChatShell/composables/useActionBar.partial";
import { PendingMessage, QuotedMessage, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { problemReportKey } from "../../../../../src/Communication/Chat/ChatShell/problemReport.partial";
import { harness, settle } from "../attachmentFakes";
import { attachmentViewsKey, createAttachments } from "../../../../../src/Communication/Chat/ChatShell/composables/useAttachments.partial";
import { isEditableMessage, isSenderBlockable } from "../../../../../src/Communication/Chat/ChatShell/composables/useMessageActions.partial";
import { createMessageMotion, MessageMotion, messageMotionKey } from "../../../../../src/Communication/Chat/ChatShell/messageMotion.partial";
import { caretToEnd, typeOver, typeText } from "../../messageBox";

/**
 * The session's files, as the shell provides them to every row: nothing copied or linked yet.
 * Without them a row's files are drawn as they are outside the chat, as summaries.
 */
const noLinksYet = { localCopyOf: () => null, links: { subscribe: () => () => undefined, linkOf: () => null, isFresh: () => true, fresh: async () => null } };

/**
 * A mount with the reader, the phone flag and the church in the session, as the shell provides
 * them: a spec names them with the rest of a mount's props, and they move into the session here.
 */
function inSession(options: { props?: Record<string, unknown>, global?: { provide?: Record<string | symbol, unknown> } } & Record<string, unknown>): never {
    const { isPhone, isChatAdministrator, canDirectMessage, connection, personAliasGuid, personName, personPhotoUrl, organizationName, ...props } = options.props ?? {};
    const session = providedSession({
        isPhone: !!isPhone,
        isChatAdministrator: !!isChatAdministrator,
        canDirectMessage: !!canDirectMessage,
        connection: (connection as "ok" | "offline" | "ourSide" | undefined) ?? "ok",
        me: { personAliasGuid: (personAliasGuid as string | undefined) ?? "", name: (personName as string | undefined) ?? "", photoUrl: (personPhotoUrl as string | null | undefined) ?? null },
        churchName: (organizationName as string | undefined) ?? ""
    });
    return { ...options, props, global: { ...options.global, provide: { [attachmentViewsKey as symbol]: noLinksYet, ...session, ...options.global?.provide } } } as never;
}

const me = "a0000001-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";
const lee = "a0000007-0000-4000-8000-000000000000";
const stranger = "a0000009-0000-4000-8000-000000000000";

/** 9:02 AM on the day the tests are about, in local time. */
const nineOhTwo = new Date(2026, 9, 12, 9, 2).toISOString();

/** A stored message, in the shape chat_get_history returns, from Anna unless told otherwise. */
function message(extra: Partial<TimelineMessage> = {}): TimelineMessage {
    return {
        id: 42,
        person_alias_guid: anna,
        sender_nick_name: "Anna",
        sender_last_name: "Reyes",
        sender_avatar_url: null,
        sender_listed: true,
        message_type: "text",
        body: "Morning all",
        pieces: null,
        blocks: null,
        created_at: nineOhTwo,
        edited_at: null,
        deleted_at: null,
        visibility: "visible",
        visibility_notice: null,
        ...extra
    };
}

/** The person's own message as the send confirms it: no sender names, the server's pieces. */
function ownConfirmed(extra: Partial<TimelineMessage> = {}): TimelineMessage {
    return message({ person_alias_guid: me, sender_nick_name: undefined, sender_last_name: undefined, ...extra });
}

function pendingRow(extra: Partial<PendingMessage> = {}): PendingMessage {
    return { localId: "local-1", channelId: "c1", body: "On my way", status: "sending", errorCode: null, ...extra };
}

type RowProps = {
    message?: TimelineMessage | null;
    pending?: PendingMessage | null;
    isOwn?: boolean;
    isPersonLeader?: boolean;
    personAliasGuid?: string;
    isChannel?: boolean;
    position?: "single" | "first" | "middle" | "last";
    isDirectMessage?: boolean;
    isSendingSlow?: boolean;
    isJustSent?: boolean;
    senderNames?: ReadonlyMap<string, string>;
    isEditing?: boolean;
    editError?: { code: string, severity: string, text?: string | null } | null;
    isEditSaving?: boolean;
    isPhone?: boolean;
    isPreviewing?: boolean;
    isInThread?: boolean;
    isChatAdministrator?: boolean;
    canDirectMessage?: boolean;
    connection?: "ok" | "offline" | "ourSide";
    reactionHost?: unknown;
    blockedRun?: TimelineMessage[] | null;
};

function draw(props: RowProps, motion?: MessageMotion): VueWrapper {
    return mount(MessageRow, inSession({ props: { personAliasGuid: me, ...props }, global: motion ? { provide: { [messageMotionKey as symbol]: motion } } : {} }));
}

/** Text as a person reads it; some ICU builds put a narrow no-break space before AM and PM. */
function plain(text: string | undefined): string {
    return (text ?? "").replace(/\s+/g, " ").trim();
}

/** What a person reads of an element: its text, less what it keeps hidden. */
function shownText(element: Element): string {
    const copy = element.cloneNode(true) as Element;
    copy.querySelectorAll("[hidden]").forEach(hidden => hidden.remove());
    return plain(copy.textContent ?? "");
}

/** The sources of the row and of the looks it draws in, each a file whose name starts with the row's. */
function rowSources(): string[] {
    const components = join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components");
    return readdirSync(components).filter(name => /^messageRow\w*\.partial\.obs$/.test(name)).map(name => readFileSync(join(components, name), "utf8"));
}

/** The style blocks of the row's files, each taken from its own file and then joined. */
function rowStyles(): string {
    return rowSources().map(source => source.slice(source.indexOf("<style"), source.indexOf("</style>"))).join("\n");
}

/** The row's outermost element, which carries its role, label and markers. */
function root(wrapper: VueWrapper): HTMLElement {
    return wrapper.element as HTMLElement;
}

/** A finger's pointer event; jsdom has no PointerEvent, so a mouse event carries the pointer's fields. */
function touch(type: string): Event {
    const event = new MouseEvent(type, { bubbles: true, cancelable: true, clientX: 10, clientY: 10 });
    Object.defineProperty(event, "pointerType", { value: "touch" });
    Object.defineProperty(event, "isPrimary", { value: true });
    Object.defineProperty(event, "pointerId", { value: 1 });
    return event;
}

/**
 * A finger held on an element past the long-press duration and lifted, with the click its lift
 * makes, as a phone sends them. The click is what a hold must not let through.
 *
 * @returns The click the lift made.
 */
async function hold(target: Element, options: { isClickSent?: boolean } = {}): Promise<MouseEvent> {
    await nextTick();
    jest.useFakeTimers();
    try {
        target.dispatchEvent(touch("pointerdown"));
        jest.advanceTimersByTime(450);
    }
    finally {
        jest.useRealTimers();
    }
    window.dispatchEvent(touch("pointerup"));
    const click = new MouseEvent("click", { bubbles: true, cancelable: true });
    if (options.isClickSent !== false) {
        target.dispatchEvent(click);
    }
    await nextTick();
    await nextTick();
    return click;
}

/** A finger's tap: down, up and the click, with no hold between. */
async function tap(target: Element): Promise<MouseEvent> {
    target.dispatchEvent(touch("pointerdown"));
    window.dispatchEvent(touch("pointerup"));
    const click = new MouseEvent("click", { bubbles: true, cancelable: true });
    target.dispatchEvent(click);
    await nextTick();
    return click;
}

const mentionLee = { type: "mention", text: "@Lee Leader", person_alias_guid: lee };
const mentionMe = { type: "mention", text: "@Jordan Lee", person_alias_guid: me };
const mentionAll = { type: "mention", text: "@all", all: true };

describe("every message row", () => {
    test("is an article labelled by the sender and the time, focusable by a jump", () => {
        const row = root(draw({ message: message() }));

        expect(row.getAttribute("role")).toBe("article");
        expect(plain(row.getAttribute("aria-label") ?? "")).toBe("Anna Reyes, 9:02 AM");
        expect(row.getAttribute("tabindex")).toBe("-1");
        expect(row.getAttribute("data-testid")).toBe("message-row");
    });

    test("the reader's own message is labelled You", () => {
        const row = root(draw({ message: ownConfirmed(), isOwn: true }));

        expect(plain(row.getAttribute("aria-label") ?? "")).toBe("You, 9:02 AM");
        expect(row.classList.contains("is-own")).toBe(true);
    });

    test.each([["a direct message", false], ["a channel", true]] as const)("is the same article in %s", (_kind, isChannel) => {
        const row = root(draw({ message: message(), isChannel }));

        expect(row.getAttribute("role")).toBe("article");
        expect(plain(row.getAttribute("aria-label") ?? "")).toBe("Anna Reyes, 9:02 AM");
    });

    // The row names its own message, in a feed or a thread alike, so the message box and a sheet
    // closing find the row of the message they are on wherever it is drawn; a send on its way has
    // no message yet and names none.
    test.each([false, true])("carries its own message's id, in a thread too (in thread: %s)", isInThread => {
        const drawn = message();
        expect(root(draw({ message: drawn, isInThread })).getAttribute("data-message-id")).toBe(String(drawn.id));
    });
});

// A message arriving is the tail's motion, played by the feed or the thread it is drawn in: the
// stack glides and the new row fades in riding it. The row has no arrival of its own, so nothing a
// row is handed can start a rise over on a row already on screen.
describe("the arrival", () => {
    test("is not the row's: it takes no word of it and draws no rise of its own", async () => {
        const wrapper = draw({ pending: pendingRow(), isOwn: true });
        await wrapper.setProps({ pending: null, message: ownConfirmed(), isJustSent: true });

        expect(Object.keys(wrapper.props())).not.toContain("isArriving");
        expect(root(wrapper).classList.contains("is-arriving")).toBe(false);
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
        expect(source).not.toMatch(/is-arriving|chat-msg-in/);
    });
});

describe("the look, by the conversation's kind", () => {
    test("a channel draws Community's head row with the name on every group, with no layout input", () => {
        const channel = draw({ message: message(), isChannel: true, position: "first" });

        expect(root(channel).classList.contains("is-community")).toBe(true);
        expect(channel.get("[data-testid='message-head'] [data-testid='sender-name']").text()).toBe("Anna Reyes");
        expect(channel.findComponent(Avatar).props("size")).toBe(36);
    });

    test("a direct message draws Conversational bubbles, the name hidden in a two-person one", () => {
        const direct = draw({ message: message(), isDirectMessage: true, position: "single" });
        const group = draw({ message: message(), position: "first" });

        expect(root(direct).classList.contains("is-conversational")).toBe(true);
        expect(direct.find("[data-testid='message-head']").exists()).toBe(false);
        expect(direct.find("[data-testid='sender-name']").exists()).toBe(false);
        expect(direct.findComponent(Avatar).props("size")).toBe(34);

        expect(root(group).classList.contains("is-conversational")).toBe(true);
        expect(group.find("[data-testid='message-head']").exists()).toBe(false);
        expect(group.get("[data-testid='sender-name']").text()).toBe("Anna Reyes");
    });
});

describe("the states, in Conversational", () => {
    test("sending: a send gone quiet says Sending… and is marked sending", () => {
        const wrapper = draw({ pending: pendingRow(), isOwn: true, isSendingSlow: true });

        expect(root(wrapper).getAttribute("data-state")).toBe("sending");
        expect(wrapper.get("[data-testid='message-state']").text()).toBe("Sending…");
        expect(wrapper.text()).toContain("On my way");
    });

    test("a fresh send says nothing yet, in either look, but is still marked sending", () => {
        const direct = draw({ pending: pendingRow(), isOwn: true });
        const channel = draw({ pending: pendingRow(), isOwn: true, isChannel: true });

        expect(root(direct).getAttribute("data-state")).toBe("sending");
        expect(direct.find("[data-testid='message-state']").exists()).toBe(false);
        // the time sits where Sent will join it, so the row does not grow when Sending… or Sent comes
        expect(plain(direct.get("[data-testid='message-meta']").text())).not.toContain("Sending");
        expect(direct.text()).not.toContain("Sending");
        expect(channel.find("[data-testid='message-state']").exists()).toBe(false);
        expect(channel.text()).not.toContain("Sending");
    });

    test("a pending row keeps the test ids the end-to-end runs and older tests read", () => {
        const row = root(draw({ pending: pendingRow(), isOwn: true }));

        expect(row.getAttribute("data-testid")).toBe("pending-row");
        expect(row.getAttribute("data-status")).toBe("sending");
        expect(row.getAttribute("role")).toBe("article");
    });

    test("sent: the time, then Sent with its check, while the row is just sent", () => {
        const wrapper = draw({ message: ownConfirmed(), isOwn: true, isJustSent: true });

        expect(root(wrapper).getAttribute("data-state")).toBe("sent");
        expect(wrapper.get("[data-testid='message-state']").text()).toBe("Sent");
        expect(plain(wrapper.get("[data-testid='message-meta']").text())).toContain("9:02 AM");
    });

    test("once the hold ends, the time alone", () => {
        const wrapper = draw({ message: ownConfirmed(), isOwn: true });

        expect(wrapper.find("[data-testid='message-state']").exists()).toBe(false);
        expect(plain(wrapper.get("[data-testid='message-meta']").text())).toBe("9:02 AM");
    });

    // The strip over the composer says it aloud and acts on every failed send; the message says it
    // was not sent, where Sending… was, and its marker is the one control for this message alone.
    test("failed: Not sent under the bubble, where Sending… was, as the one thing to press", () => {
        const wrapper = draw({ pending: pendingRow({ status: "failed", errorCode: "network" }), isOwn: true });
        const meta = wrapper.get("[data-testid='message-meta']");

        expect(root(wrapper).getAttribute("data-state")).toBe("failed");
        expect(root(wrapper).getAttribute("data-status")).toBe("failed");
        expect(wrapper.get("[data-testid='message-state']").text()).toBe("Not sent");
        expect(meta.find("[data-testid='message-failed-actions']").exists()).toBe(true);
        expect(meta.findAll("button")).toHaveLength(1);
        expect(wrapper.find("[aria-live]").exists()).toBe(false);
    });

    // A highlight word marks what someone wrote; a deleted message's sentence is the chat's own words.
    test.each([["Conversational", false], ["Community", true]] as const)("a deleted message's sentence is never marked by a highlight word, in %s", (_layout, isChannel) => {
        const drawWithWords = (row: TimelineMessage): VueWrapper => mount(MessageRow, {
            props: { personAliasGuid: me, message: row, isChannel },
            global: { provide: providedSession({ highlightWords: ["message"] }) }
        });

        const live = drawWithWords(message({ body: "a message for you", pieces: [{ type: "text", text: "a message for you" }] }));
        expect(live.findAll("mark.chat-hl").map(mark => mark.text())).toEqual(["message"]);

        const deleted = drawWithWords(message({ deleted_at: nineOhTwo, body: null }));
        expect(deleted.get("[data-testid='message-body']").text()).toBe("This message was deleted.");
        expect(deleted.findAll("mark.chat-hl")).toHaveLength(0);
    });

    test("deleted: the sentence in place of the body, and nothing else of it", () => {
        const wrapper = draw({ message: message({ deleted_at: nineOhTwo, body: "secret", edited_at: nineOhTwo }) });

        expect(root(wrapper).getAttribute("data-state")).toBe("deleted");
        expect(wrapper.get("[data-testid='message-body']").text()).toBe("This message was deleted.");
        expect(wrapper.text()).not.toContain("secret");
        expect(wrapper.find("[data-testid='message-edited']").exists()).toBe(false);
    });

    test.each(["hidden", "removed"])("%s: the server's sentence in place of the body", visibility => {
        const notice = visibility === "hidden" ? "Hidden by a moderator." : "Removed by Cedar Hill staff: this broke the community guidelines.";
        const wrapper = draw({ message: message({ visibility, visibility_notice: notice, body: null }) });

        expect(root(wrapper).getAttribute("data-state")).toBe(visibility);
        expect(wrapper.get("[data-testid='message-body']").text()).toBe(notice);
    });

    // Chat has no announcements, so a row still typed one is a type this client does not know:
    // its text drawn plainly, with no pill, tint or ring, in either layout.
    test.each([false, true])("a row typed announcement draws as an unknown type, no pill and no tint (channel layout: %s)", isChannel => {
        const wrapper = draw({ message: message({ message_type: "announcement", body: "Doors open at 6" }), isChannel, position: "single" });

        expect(root(wrapper).getAttribute("data-state")).toBe("unknown");
        expect(root(wrapper).classList.contains("is-announcement")).toBe(false);
        expect(wrapper.find("[data-testid='announcement-pill']").exists()).toBe(false);
        expect(wrapper.get("[data-testid='message-body']").text()).toBe("Doors open at 6");
    });

    test("a type this client does not know draws the text the server sent, marked unknown", () => {
        const body = "This message can't be shown in this version of Rock. Open it on the Cedar Hill app.";
        const wrapper = draw({ message: message({ message_type: "poll", body }) });

        expect(root(wrapper).getAttribute("data-state")).toBe("unknown");
        expect(wrapper.get("[data-testid='message-body']").text()).toBe(body);
    });

    // The platform learns which types its older clients draw by their text: the type only, never
    // the body drawn in its place.
    test("a type this client does not know is reported by its type, and a known one is not", async () => {
        const report = jest.fn();
        const wrapper = mount(MessageRow, inSession({
            props: { personAliasGuid: me, message: message({ message_type: "text", body: "Doors open at 6" }) },
            global: { provide: { [problemReportKey as symbol]: { report } } }
        }));
        expect(report).not.toHaveBeenCalled();

        await wrapper.setProps({ message: message({ message_type: "poll", body: "Can't be shown here." }) });
        expect(report.mock.calls).toEqual([["message_type", "poll"]]);
    });

    test.each([
        ["one emoji", "🎉", true],
        ["six emoji", "🎉🎉🎉🎉🎉🎉", true],
        ["a joined emoji", "👩‍👩‍👧", true],
        ["seven emoji", "🎉🎉🎉🎉🎉🎉🎉", false],
        ["an emoji with words", "🎉 yes", false],
        ["words", "yes", false]
    ])("%s is jumbo: %s", (_what, body, isJumbo) => {
        const wrapper = draw({ message: message({ body }) });

        expect(root(wrapper).classList.contains("is-jumbo")).toBe(isJumbo);
    });

    test("emoji the server built from shortcodes count toward jumbo", () => {
        const pieces = [
            { type: "emoji", text: ":tada:", code: "tada", emoji: "🎉", label: "Party popper" },
            { type: "emoji", text: ":tada:", code: "tada", emoji: "🎉", label: "Party popper" }
        ];
        const wrapper = draw({ message: message({ body: ":tada::tada:", pieces }) });

        expect(root(wrapper).classList.contains("is-jumbo")).toBe(true);
    });

    test("edited, at the group's last message: · Edited in the meta under it", () => {
        const wrapper = draw({ message: message({ edited_at: nineOhTwo }), position: "last" });

        expect(wrapper.get("[data-testid='message-meta'] [data-testid='message-edited']").text()).toBe("Edited");
    });

    test("edited, mid-group: its time line says Edited alone, with no time", () => {
        const wrapper = draw({ message: message({ edited_at: nineOhTwo }), position: "middle" });

        const meta = wrapper.get("[data-testid='message-meta']");
        expect((meta.element as HTMLElement).hidden).toBe(false);
        expect(shownText(meta.element)).toBe("Edited");
        expect(meta.get("[data-testid='message-edited']").text()).toBe("Edited");
        // the time is kept, hidden, so the view's tail can fade it where it stood as its row gives it up
        const stamp = meta.get("[data-tail='stamp']").element as HTMLElement;
        expect(stamp.hidden).toBe(true);
        expect(plain(stamp.textContent ?? "")).toBe("9:02 AM·");
    });

    test("the server's sentence about the person's own send stays under it", () => {
        const wrapper = draw({ message: ownConfirmed({ notice: "Only Anna will see this." }), isOwn: true });

        expect(wrapper.get("[data-testid='message-notice']").text()).toBe("Only Anna will see this.");
    });
});

describe("the group's furniture, in Conversational", () => {
    test("another person's group head shows their name; later rows do not", () => {
        expect(draw({ message: message(), position: "first" }).get("[data-testid='sender-name']").text()).toBe("Anna Reyes");
        expect(draw({ message: message(), position: "single" }).get("[data-testid='sender-name']").text()).toBe("Anna Reyes");
        expect(draw({ message: message(), position: "middle" }).find("[data-testid='sender-name']").exists()).toBe(false);
        expect(draw({ message: message(), position: "last" }).find("[data-testid='sender-name']").exists()).toBe(false);
    });

    test("the name line is hidden in a direct message and on the reader's own messages", () => {
        expect(draw({ message: message(), position: "first", isDirectMessage: true }).find("[data-testid='sender-name']").exists()).toBe(false);
        expect(draw({ message: ownConfirmed(), isOwn: true, position: "first" }).find("[data-testid='sender-name']").exists()).toBe(false);
    });

    test("the 34px avatar sits at another person's group's last message only", () => {
        const last = draw({ message: message(), position: "last" });
        const avatar = last.findComponent(Avatar);
        expect(avatar.exists()).toBe(true);
        expect(avatar.props("size")).toBe(34);

        expect(draw({ message: message(), position: "single" }).findComponent(Avatar).exists()).toBe(true);
        expect(draw({ message: message(), position: "first" }).findComponent(Avatar).exists()).toBe(false);
        expect(draw({ message: message(), position: "middle" }).findComponent(Avatar).exists()).toBe(false);
    });

    test("the reader's own messages draw no avatar", () => {
        expect(draw({ message: ownConfirmed(), isOwn: true, position: "last" }).findComponent(Avatar).exists()).toBe(false);
    });

    test("the meta sits under the group's last message only", () => {
        expect(draw({ message: message(), position: "first" }).find("[data-testid='message-meta']:not([hidden])").exists()).toBe(false);
        expect(plain(draw({ message: message(), position: "last" }).get("[data-testid='message-meta']").text())).toBe("9:02 AM");
    });

    // The row keeps its time line and shows it by its state, so a 300-row room mounts no motion per
    // row; the view's tail fades out the one a row stops showing, read from where it stood.
    test("a time line its row stops showing is the same element, kept hidden, and shown again in place", async () => {
        const wrapper = draw({ message: message(), position: "last" });
        const meta = wrapper.get("[data-testid='message-meta']").element as HTMLElement;
        expect(meta.hidden).toBe(false);

        await wrapper.setProps({ position: "middle" });
        expect(wrapper.get("[data-testid='message-meta']").element).toBe(meta);
        expect(meta.hidden).toBe(true);
        expect(meta.dataset.tail).toBe("meta");

        await wrapper.setProps({ position: "last" });
        expect(wrapper.get("[data-testid='message-meta']").element).toBe(meta);
        expect(meta.hidden).toBe(false);
    });

    // Edited has one home, the time line: a row giving up its time keeps the line, saying Edited
    // alone, so nothing new appears where the time stood for a time line going to be drawn over.
    test("an edited row giving up its time keeps its time line shown, the same element, saying Edited alone", async () => {
        const wrapper = draw({ message: message({ edited_at: nineOhTwo }), position: "last" });
        const meta = wrapper.get("[data-testid='message-meta']").element as HTMLElement;
        expect(plain(meta.textContent ?? "")).toBe("9:02 AM·Edited");

        await wrapper.setProps({ position: "middle" });

        expect(wrapper.get("[data-testid='message-meta']").element).toBe(meta);
        expect(meta.hidden).toBe(false);
        expect(shownText(meta)).toBe("Edited");
        expect(wrapper.findAll("[data-testid='message-edited']")).toHaveLength(1);
        expect(wrapper.find(".chat-msg-edited").exists()).toBe(false);
    });

    test("a hidden time line holds no Sent, so its arriving motion never runs unseen", () => {
        const wrapper = draw({ message: ownConfirmed(), isOwn: true, isJustSent: true, position: "first" });

        expect((wrapper.get("[data-testid='message-meta']").element as HTMLElement).hidden).toBe(true);
        expect(wrapper.find(".chat-meta-sent").exists()).toBe(false);
    });

    test("a failed send mid-group still shows its own Not sent line", () => {
        const wrapper = draw({ pending: pendingRow({ status: "failed" }), isOwn: true, position: "first" });

        expect(wrapper.get("[data-testid='message-state']").text()).toBe("Not sent");
    });

    test("the row says which place in its group it holds, for its corners", () => {
        expect(root(draw({ message: message(), position: "middle" })).getAttribute("data-position")).toBe("middle");
    });
});

describe("Community, in a channel", () => {
    test("a group's head row draws a 36px avatar, the bold name and the time", () => {
        const wrapper = draw({ message: message(), isChannel: true, position: "first" });

        const head = wrapper.get("[data-testid='message-head']");
        expect(head.get("[data-testid='sender-name']").text()).toBe("Anna Reyes");
        expect(plain(head.get("[data-testid='message-time']").text())).toBe("9:02 AM");
        expect(wrapper.findComponent(Avatar).props("size")).toBe(36);
    });

    // The long time is the chat's tip, timed and drawn like every other, never the browser's title.
    test("resting on the head's time shows the long time in the chat's tip, with no title", async () => {
        const wrapper = mount(MessageRow, inSession({ props: { personAliasGuid: me, message: message(), isChannel: true, position: "first" }, attachTo: document.body }));
        const time = wrapper.get("[data-testid='message-time']");
        expect(time.attributes("title")).toBeUndefined();

        jest.useFakeTimers();
        try {
            await time.trigger("mouseenter");
            jest.advanceTimersByTime(500);
            await nextTick();
            const tips = Array.from(document.querySelectorAll("[role='tooltip']")).map(tip => plain(tip.textContent ?? ""));
            expect(tips).toHaveLength(1);
            expect(tips[0]).toMatch(/9:02 AM/);
            expect(tips[0].length).toBeGreaterThan("9:02 AM".length);
        }
        finally {
            jest.useRealTimers();
            wrapper.unmount();
        }
    });

    test("the head names every group, the reader's own and another person's", () => {
        const own = draw({ message: ownConfirmed({ sender_nick_name: "Jordan", sender_last_name: "Lee" }), isOwn: true, isChannel: true, position: "single" });
        const other = draw({ message: message(), isChannel: true, position: "single" });

        expect(own.get("[data-testid='sender-name']").text()).toBe("Jordan Lee");
        expect(own.findComponent(Avatar).exists()).toBe(true);
        expect(other.get("[data-testid='sender-name']").text()).toBe("Anna Reyes");
    });

    test.each(["sending", "failed"] as const)("the reader's own %s row that starts a group is headed with their name and photo", status => {
        const wrapper = mount(MessageRow, inSession({
            props: {
                personAliasGuid: me,
                pending: pendingRow({ status }),
                isOwn: true,
                isChannel: true,
                position: "single",
                personName: "Jordan Lee",
                personPhotoUrl: "/GetImage.ashx?id=7",
                organizationName: "Cedar Hill Church"
            }
        }));

        expect(wrapper.get("[data-testid='sender-name']").text()).toBe("Jordan Lee");
        expect(wrapper.findComponent(Avatar).props("people")).toEqual([{ name: "Jordan Lee", photoUrl: "/GetImage.ashx?id=7" }]);
    });

    test("an own row with no name from the session is still the reader's, never the church's", () => {
        const wrapper = mount(MessageRow, inSession({
            props: { personAliasGuid: me, pending: pendingRow(), isOwn: true, isChannel: true, position: "single", organizationName: "Cedar Hill Church" }
        }));

        expect(wrapper.get("[data-testid='sender-name']").text()).toBe("You");
        expect(wrapper.findComponent(Avatar).props("people")).toEqual([{ name: "You", photoUrl: null }]);
    });

    test("a continuation row has no head, and its time in the gutter without AM or PM", () => {
        const wrapper = draw({ message: message(), isChannel: true, position: "middle" });

        expect(wrapper.find("[data-testid='message-head']").exists()).toBe(false);
        expect(wrapper.findComponent(Avatar).exists()).toBe(false);
        expect(plain(wrapper.get("[data-testid='gutter-time']").text())).toBe("9:02");
    });

    test("edited reads (edited) inline after the text", () => {
        const wrapper = draw({ message: message({ edited_at: nineOhTwo }), isChannel: true });

        expect(wrapper.get("[data-testid='message-edited']").text()).toBe("(edited)");
    });

    test("Sending… and Sent ride inline after the text", () => {
        const sending = draw({ pending: pendingRow(), isOwn: true, isChannel: true, isSendingSlow: true });
        const sent = draw({ message: ownConfirmed(), isOwn: true, isJustSent: true, isChannel: true });

        expect(sending.get("[data-testid='message-state']").text()).toBe("Sending…");
        expect(sent.get("[data-testid='message-state']").text()).toBe("Sent");
    });

    test("a failed send's Not sent rides inline after the text, where Sending… was, as the one thing to press", () => {
        const wrapper = draw({ pending: pendingRow({ status: "failed" }), isOwn: true, isChannel: true });
        const state = wrapper.get(".chat-cm-text .chat-cm-state");

        expect(root(wrapper).getAttribute("data-state")).toBe("failed");
        expect(state.classes()).toContain("is-failed");
        expect(state.find("[data-testid='message-failed-actions']").exists()).toBe(true);
        expect(wrapper.get("[data-testid='message-state']").text()).toBe("Not sent");
        expect(wrapper.find("[data-testid='message-meta']").exists()).toBe(false);
        expect(wrapper.findAll(".chat-cm-main button")).toHaveLength(1);
        expect(wrapper.find("[aria-live]").exists()).toBe(false);
    });

    test("tombstones draw as in Conversational", () => {
        const deleted = draw({ message: message({ deleted_at: nineOhTwo }), isChannel: true });

        expect(deleted.get("[data-testid='message-body']").text()).toBe("This message was deleted.");
    });

    test("a mention of the reader by name washes the row and says so", () => {
        const byName = draw({ message: message({ body: `hi <@${me}>`, pieces: [{ type: "text", text: "hi " }, mentionMe] }), isChannel: true });

        expect(root(byName).classList.contains("is-mention-me")).toBe(true);
        expect(plain(root(byName).getAttribute("aria-label") ?? "")).toBe("Anna Reyes, 9:02 AM, mentions you");
    });

    // @all reaches the reader as surely as their name, so it takes the same wash; the words and
    // the label say everyone rather than you, so the reader knows which it was.
    test("a mention of everyone washes the row and says Mentioned everyone, after the time", () => {
        const w = draw({ message: message({ body: "hi <@all>", pieces: [{ type: "text", text: "hi " }, mentionAll] }), isChannel: true, position: "first" });

        expect(root(w).classList.contains("is-mention-me")).toBe(true);
        const head = w.get("[data-testid='message-head']");
        const parts = Array.from(head.element.children).map(c => (c as HTMLElement).dataset.testid);
        expect(head.get("[data-testid='mention-tag']").text()).toBe("Mentioned everyone");
        expect(parts.indexOf("mention-tag")).toBe(parts.indexOf("message-time") + 1);
        expect(head.get("[data-testid='mention-tag']").attributes("aria-hidden")).toBe("true");
        expect(plain(root(w).getAttribute("aria-label") ?? "")).toBe("Anna Reyes, 9:02 AM, mentions everyone");
    });

    test("a row without a head says Mentioned everyone at the end of its text", () => {
        const w = draw({ message: message({ body: "hi <@all>", pieces: [{ type: "text", text: "hi " }, mentionAll] }), isChannel: true, position: "middle" });

        const tag = w.get(".chat-cm-text").get("[data-testid='mention-tag']");
        expect(tag.text()).toBe("Mentioned everyone");
        expect(root(w).classList.contains("is-mention-me")).toBe(true);
    });

    // Naming the reader is the nearer of the two, so a row that does both says you.
    test("a row naming the reader and everyone says Mentioned you", () => {
        const w = draw({ message: message({ body: "x", pieces: [mentionMe, { type: "text", text: " " }, mentionAll] }), isChannel: true, position: "first" });

        expect(w.get("[data-testid='mention-tag']").text()).toBe("Mentioned you");
        expect(plain(root(w).getAttribute("aria-label") ?? "")).toBe("Anna Reyes, 9:02 AM, mentions you");
    });

    test("the reader's own @all is not a mention of them", () => {
        const w = draw({ message: ownConfirmed({ body: "hi <@all>", pieces: [{ type: "text", text: "hi " }, mentionAll] }), isOwn: true, isChannel: true, position: "first" });

        expect(root(w).classList.contains("is-mention-me")).toBe(false);
        expect(w.find("[data-testid='mention-tag']").exists()).toBe(false);
        expect(root(w).getAttribute("aria-label") ?? "").not.toContain("mentions");
    });

    // A person previewing a room they have not joined is not in "everyone" yet.
    test("a room the reader is only previewing does not mention them by @all", () => {
        const w = draw({ message: message({ body: "hi <@all>", pieces: [{ type: "text", text: "hi " }, mentionAll] }), isChannel: true, position: "first", isPreviewing: true });

        expect(root(w).classList.contains("is-mention-me")).toBe(false);
        expect(w.find("[data-testid='mention-tag']").exists()).toBe(false);
        expect(root(w).getAttribute("aria-label") ?? "").not.toContain("mentions");
        expect(w.find("[data-mention='all']").exists()).toBe(true);
    });

    // The platform marks the room's mention as such; a piece without that mark names no room,
    // whatever its text says, so the wash and the chip read the one mark alike.
    test("a mention piece only says all, without the room's mark, is not a mention of everyone", () => {
        const w = draw({ message: message({ body: "hi", pieces: [{ type: "text", text: "hi " }, { type: "mention", text: "@all" }] }), isChannel: true, position: "first" });

        expect(root(w).classList.contains("is-mention-me")).toBe(false);
        expect(w.find("[data-mention='all']").exists()).toBe(false);
    });

    test("a deleted @all leaves no mention treatment", () => {
        const w = draw({ message: message({ body: "hi <@all>", pieces: [mentionAll], deleted_at: nineOhTwo }), isChannel: true, position: "first" });

        expect(root(w).classList.contains("is-mention-me")).toBe(false);
        expect(w.find("[data-testid='mention-tag']").exists()).toBe(false);
    });

    // The wash is color alone, so the words carry the same signal for anyone who cannot see it.
    test("a head row says Mentioned you in its head, after the time", () => {
        const w = draw({ message: message({ body: `hi <@${me}>`, pieces: [{ type: "text", text: "hi " }, mentionMe] }), isChannel: true, position: "first" });

        const head = w.get("[data-testid='message-head']");
        const parts = Array.from(head.element.children).map(c => (c as HTMLElement).dataset.testid);
        expect(head.get("[data-testid='mention-tag']").text()).toBe("Mentioned you");
        expect(parts.indexOf("mention-tag")).toBe(parts.indexOf("message-time") + 1);
        expect(head.get("[data-testid='mention-tag']").findComponent(Icon).props("name")).toBe("at");
        // The row's label already says ", mentions you", so the words are not read a second time.
        expect(head.get("[data-testid='mention-tag']").attributes("aria-hidden")).toBe("true");
    });

    // A row under its group's head has no name line, so the words ride at the end of the text,
    // where (edited) rides, and never add a line.
    test("a row without a head says Mentioned you at the end of its text", () => {
        const w = draw({ message: message({ body: `hi <@${me}>`, pieces: [{ type: "text", text: "hi " }, mentionMe] }), isChannel: true, position: "middle" });

        expect(w.find("[data-testid='message-head']").exists()).toBe(false);
        const text = w.get(".chat-cm-text");
        const tag = text.get("[data-testid='mention-tag']");
        expect(tag.text()).toBe("Mentioned you");
        expect(text.element.lastElementChild).toBe(tag.element);
        expect(tag.attributes("aria-hidden")).toBe("true");
        expect(root(w).classList.contains("is-mention-me")).toBe(true);
        expect(plain(root(w).getAttribute("aria-label") ?? "")).toBe("Anna Reyes, 9:02 AM, mentions you");
    });

    // A system line is a quiet note of what happened and a card a post from the church; neither is
    // a message to the reader, so neither takes the wash, the words or the label's suffix.
    test.each([
        ["a system line", { message_type: "system", person_alias_guid: null, system_kind: "added" }],
        ["a block card", { message_type: "system", blocks: [{ type: "text", text: "hi", pieces: null, fallback: { type: "text", text: "hi" } }] }]
    ] as const)("%s that names the reader or everyone has no mention treatment", (_kind, extra) => {
        const w = draw({
            message: message({ body: `Grace Kim added <@${me}> <@all>`, pieces: [{ type: "text", text: "Grace Kim added " }, mentionMe, { type: "text", text: " " }, mentionAll], ...extra } as Partial<TimelineMessage>),
            isChannel: true,
            position: "first"
        });

        expect(["system", "card"]).toContain(root(w).getAttribute("data-state"));
        expect(root(w).classList.contains("is-mention-me")).toBe(false);
        expect(w.find("[data-testid='mention-tag']").exists()).toBe(false);
        expect(root(w).getAttribute("aria-label") ?? "").not.toContain("mentions you");
    });

    test("the reader's own message naming themselves is not a mention of them", () => {
        const w = draw({ message: ownConfirmed({ body: `me <@${me}>`, pieces: [{ type: "text", text: "me " }, mentionMe] }), isOwn: true, isChannel: true, position: "first" });

        expect(root(w).classList.contains("is-mention-me")).toBe(false);
        expect(w.find("[data-testid='mention-tag']").exists()).toBe(false);
    });

    test("the wash is a rounded card inset from the row's edges, with no edge bar", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const rule = /\.chat-msg\.is-community\.is-mention-me\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

        expect(rule).toMatch(/background-color:\s*var\(--chat-row-mention\)/);
        expect(rule).toMatch(/border-radius:\s*var\(--chat-r-row\)/);
        expect(rule).toMatch(/margin-inline:\s*var\(--chat-cm-inset\)/);
        expect(rule).not.toMatch(/(^|[\s;])margin(-top|-bottom|-block)?:/);
        // The text column stays where every other row has it: the inset comes out of the padding.
        expect(rule).toMatch(/padding-inline:\s*calc\(var\(--chat-cm-pad\)\s*-\s*var\(--chat-cm-inset\)\)/);
        expect(rule).not.toMatch(/box-shadow/);
    });

    // Rows sit in a flex group, where margins never collapse, so a margin around the wash would add
    // space. A clear 1px edge above and below, taken from the padding, keeps every row's height and
    // still parts two washed rows in a row; the wash is drawn inside it.
    test("a washed row is exactly as tall as an unwashed one, and two washed rows stand apart", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        /** The declarations of the rule written for exactly this selector. */
        const block = (selector: string): string => {
            const at = style.search(new RegExp(selector.split(".").join("\\.") + "\\s*\\{"));
            return at < 0 ? "" : style.slice(style.indexOf("{", at) + 1, style.indexOf("}", at));
        };
        /** A declaration's pixel value, read from the start of a line so a longer property never matches. */
        const px = (rule: string, property: string): number => parseFloat(new RegExp("(?:^|[\\s;])" + property + ":\\s*([\\d.]+)px").exec(rule)?.[1] ?? "NaN");

        const washed = block(".chat-msg.is-community.is-mention-me");
        expect(washed).toMatch(/border-block:\s*1px solid transparent/);
        expect(washed).toMatch(/background-clip:\s*padding-box/);

        // Every row, a head too, pads its content by the one equal padding; the washed row gives
        // its clear 1px edge out of it, above and below alike.
        const row = block(".chat-msg.is-community");
        expect(row).toMatch(/(^|[\s;])padding:\s*var\(--chat-cm-row-pad\) var\(--chat-cm-pad\)/);
        expect(washed).toMatch(/padding-block:\s*calc\(var\(--chat-cm-row-pad\) - 1px\)/);
        expect(px(block(".chat-msg.is-community.is-head"), "padding-top")).toBeNaN();
        expect(block(".chat-msg.is-community.is-mention-me.is-head")).toBe("");
    });

    // A column narrower than the feed, the thread drawer, pads its community rows less. The row
    // reads that from the column it is drawn in, 20px where the column says nothing, so the drawer
    // never reaches into the row's own rule to change it.
    test("a community row pads its sides by its column's say, 20px unless the column sets it", () => {
        const read = (file: string): string => {
            const source = readFileSync(join(__dirname, `../../../../../src/Communication/Chat/ChatShell/components/${file}`), "utf8");
            return source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        };
        const row = /\.chat-msg\.is-community\s*\{([^}]*)\}/.exec(read("messageRow.partial.obs"))?.[1] ?? "";
        expect(row).toMatch(/--chat-cm-pad:\s*var\(--chat-cm-column-pad,\s*20px\)/);

        const drawer = read("threadDrawer.partial.obs");
        expect(drawer).not.toMatch(/:deep\(/);
        const drawerBody = /\.chat-th-body\.is-community:not\(\.is-phone\)\s*\{([^}]*)\}/.exec(drawer)?.[1] ?? "";
        expect(drawerBody).toMatch(/--chat-cm-column-pad:\s*16px/);
    });

    // The space between two people is a margin over the new person's head row, outside its box, so
    // no hover, wash or flash covers it; a same-person run takes none.
    test("a new person's head row stands the space between people above it, outside the row", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const rule = /(?:^|\n)\.chat-msg\.is-community\.is-head\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

        expect(rule).toMatch(/margin-top:\s*var\(--chat-cm-person-gap\)/);
        expect(rule).not.toMatch(/padding/);
    });

    test("a channel's chips and thread pill stand 4px under the text", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRowCommunity.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const rule = /\.chat-msg\.is-community \.chat-reacts\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

        expect(rule).toMatch(/margin-top:\s*4px/);
    });

    // The chip that reached the reader takes a thin ring, so it stands off a wash: the reader's own
    // chip in every row, the @all chip in a washed row. The ring is the church's line, as the wash
    // is the church's tint.
    test("the reader's chip is ringed everywhere and the @all chip in a washed row, in the mention ring", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const washed = /\.chat-msg\.is-community\.is-mention-me\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";
        const sheet = readFileSync(join(__dirname, "../../../../../../RockWeb/Styles/Blocks/Communication/Chat/chat.css"), "utf8");
        const chip = /(?:^|\n)\.chat-mn\.is-all\s*\{([^}]*)\}/.exec(sheet)?.[1] ?? "";
        const own = /(?:^|\n)\.chat-mn\.is-you\s*\{([^}]*)\}/.exec(sheet)?.[1] ?? "";

        // The row hands the @all ring to the chip, which draws it itself: the row reaches into no part.
        expect(washed).toMatch(/--chat-mn-ring:\s*inset 0 0 0 1px var\(--chat-mention-ring\)/);
        expect(chip).toMatch(/box-shadow:\s*var\(--chat-mn-ring,\s*none\)/);
        expect(own).toMatch(/box-shadow:\s*inset 0 0 0 1px var\(--chat-mention-ring\)/);
        expect(own).not.toMatch(/background|color/);
        expect(style).not.toMatch(/:deep\(\.chat-mn/);
        expect(style).not.toMatch(/amber|--chat-warning/i);
    });

    // A mention and a jump are one idea, "this is for you, here": the jump flashes the wash's own
    // inset, rounded shape at the flash's strength, under the words, held and then let go back to
    // whatever the row is at rest, a wash or nothing.
    test("a jump flashes the wash's shape under the words, held and let go", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const block = (selector: string): string => {
            const at = style.search(new RegExp("(^|\\n)" + selector.replace(/[.():]/g, "\\$&") + "\\s*\\{"));
            return at < 0 ? "" : style.slice(style.indexOf("{", at) + 1, style.indexOf("}", at));
        };

        const flash = block(".chat-msg.is-community.is-flashing::before");
        expect(flash).toMatch(/inset:\s*1px var\(--chat-cm-inset\)/);
        expect(flash).toMatch(/border-radius:\s*var\(--chat-r-row\)/);
        expect(flash).toMatch(/background:\s*var\(--chat-flash\)/);
        expect(flash).toMatch(/animation:\s*chat-flash var\(--chat-d-flash\)/);
        expect(flash).toMatch(/z-index:\s*-1/);
        expect(block(".chat-msg.is-community.is-flashing")).toMatch(/isolation:\s*isolate/);
        // A washed row already stands in by the inset, so its flash fills it.
        expect(block(".chat-msg.is-community.is-mention-me.is-flashing::before")).toMatch(/inset:\s*0/);
        expect(style).not.toMatch(/chat-cm-flash/);
    });

    // In bubbles the flash is the same idea behind the bubble and its files, with 4px of air.
    test("a bubble's jump flashes behind the bubble, 4px clear of it", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRowBubble.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const block = (selector: string): string => {
            const at = style.search(new RegExp("(^|\\n)" + selector.replace(/[.():]/g, "\\$&") + "\\s*\\{"));
            return at < 0 ? "" : style.slice(style.indexOf("{", at) + 1, style.indexOf("}", at));
        };

        const flash = block(".chat-msg.is-flashing .chat-bub-anchor::before");
        expect(flash).toMatch(/inset:\s*0/);
        expect(flash).toMatch(/box-shadow:\s*0 0 0 4px var\(--chat-flash\)/);
        expect(flash).toMatch(/z-index:\s*-1/);
        expect(flash).toMatch(/animation:\s*chat-flash var\(--chat-d-flash\)/);
        expect(block(".chat-msg.is-flashing .chat-bub-anchor")).toMatch(/isolation:\s*isolate/);
        expect(style).not.toMatch(/\.chat-bubble\.is-flashing/);
    });

    test("the wash's words, Mentioned you, are in the church's ink", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRowCommunity.partial.obs"), "utf8");
        const rule = /\.chat-cm-mention\s*\{([^}]*)\}/.exec(source.slice(source.indexOf("<style")))?.[1] ?? "";

        expect(rule).toMatch(/color:\s*var\(--chat-brand-ink\)/);
    });

    // The row stands in from the feed's edge, and its bar, docked to the row, would follow it in;
    // it is pushed back out by the same inset, so the bar holds its place against the feed.
    test("a washed row's action bar keeps its place against the feed", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRowCommunity.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const block = (selector: string): string => {
            const at = style.search(new RegExp("(^|\\n)" + selector.replace(/[.()>*]/g, "\\$&") + "\\s*\\{"));
            return at < 0 ? "" : style.slice(style.indexOf("{", at) + 1, style.indexOf("}", at));
        };

        // The dock is a box along the row's top edge, which the bar is placed against.
        const dock = block(".chat-tools-dock");
        expect(dock).toMatch(/position:\s*absolute/);
        expect(dock).toMatch(/(^|[\s;])top:\s*0/);
        expect(dock).toMatch(/(^|[\s;])right:\s*0/);
        expect(dock).toMatch(/(^|[\s;])left:\s*0/);
        const washed = block(".is-mention-me > .chat-tools-dock");
        expect(washed).toMatch(/right:\s*calc\(-1 \* var\(--chat-cm-inset\)\)/);
        // The bar's top is measured from inside the row's clear 1px top edge; the dock lifts it back by it.
        expect(washed).toMatch(/top:\s*-1px/);
        const row = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
        expect(row).not.toMatch(/:deep\(\.chat-tools\)/);
    });

    // A click's focus drops the ring and squares an ordinary row; a washed row keeps its corners.
    test("a click's focus keeps the wash's corners", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const plain = /\.chat-msg\.is-community:focus:not\(:focus-visible\)\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";
        const washed = /\.chat-msg\.is-community\.is-mention-me:focus:not\(:focus-visible\)\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

        expect(plain).toMatch(/border-radius:\s*0/);
        expect(washed).toMatch(/border-radius:\s*var\(--chat-r-row\)/);
        // Each corner is a radius the sheet names, never a value handed on under a name of the row's own.
        expect(style).not.toMatch(/--chat-cm-radius/);
    });
});

describe("mentions", () => {
    test("a confirmed own send draws the server's mention as @Name, never the token", () => {
        const wrapper = draw({
            message: ownConfirmed({ body: `Hi <@${lee}>`, pieces: [{ type: "text", text: "Hi " }, mentionLee] }),
            isOwn: true
        });

        expect(wrapper.get("[data-testid='piece-mention']").text()).toContain("Lee Leader");
        expect(wrapper.text()).not.toContain("<@");
    });

    test("a mention of someone else is a person chip; of the reader, the you chip; of the room, the @all chip", () => {
        const wrapper = draw({
            message: message({ body: "x", pieces: [mentionLee, { type: "text", text: " " }, mentionMe, { type: "text", text: " " }, mentionAll] }),
            isChannel: true
        });

        const chips = wrapper.findAll("[data-testid='piece-mention']");
        expect(chips.map(chip => chip.attributes("data-mention"))).toEqual(["person", "you", "all"]);
        expect(chips[1].attributes("aria-label")).toBe("@Jordan Lee, you");
        expect(chips[2].attributes("aria-label")).toBe("@all, everyone in this channel");
    });

    // A direct message reaches the reader whole, so a bubble naming them needs no wash or words:
    // the you chip says it, and its label says "you" to a screen reader.
    test("a bubble naming the reader is neither washed nor tagged; its you chip carries it", () => {
        const w = draw({ message: message({ body: `hi <@${me}>`, pieces: [{ type: "text", text: "hi " }, mentionMe] }), position: "single" });

        expect(root(w).classList.contains("is-conversational")).toBe(true);
        expect(root(w).classList.contains("is-mention-me")).toBe(false);
        expect(w.find("[data-testid='mention-tag']").exists()).toBe(false);
        expect(w.get("[data-testid='piece-mention']").attributes("aria-label")).toBe("@Jordan Lee, you");
    });

    test("a bubble naming everyone is neither washed nor tagged", () => {
        const w = draw({ message: message({ body: "hi <@all>", pieces: [{ type: "text", text: "hi " }, mentionAll] }), position: "single" });

        expect(root(w).classList.contains("is-conversational")).toBe(true);
        expect(root(w).classList.contains("is-mention-me")).toBe(false);
        expect(w.find("[data-testid='mention-tag']").exists()).toBe(false);
        expect(root(w).getAttribute("aria-label") ?? "").not.toContain("mentions");
    });

    test("the @all chip in a direct message or group says conversation, not channel", () => {
        const wrapper = draw({ message: message({ body: "x", pieces: [mentionAll] }) });

        expect(wrapper.get("[data-testid='piece-mention']").attributes("aria-label")).toBe("@all, everyone in this conversation");
    });

    test("the reader's alias guid matches a mention in any letter case", () => {
        const upper = { ...mentionMe, person_alias_guid: me.toUpperCase() };
        const wrapper = draw({ message: message({ body: "x", pieces: [upper] }) });

        expect(wrapper.get("[data-testid='piece-mention']").attributes("data-mention")).toBe("you");
    });

    test("a token the server left as text, naming no one mentionable, is not a chip", () => {
        const wrapper = draw({ message: message({ body: `ask <@${stranger}>`, pieces: [{ type: "text", text: "ask " }, { type: "text", text: `<@${stranger}>` }] }) });

        expect(wrapper.findAll("[data-testid='piece-mention']")).toHaveLength(0);
        expect(wrapper.text()).toContain("ask");
    });

    test("a pending row draws a held name as @Name and an unknown one as @someone, never a chip or the token", () => {
        const wrapper = draw({
            pending: pendingRow({ body: `Hi <@${lee}> and <@${stranger}>` }),
            isOwn: true,
            senderNames: new Map([[lee, "Lee Leader"]])
        });

        expect(wrapper.get("[data-testid='message-body']").text()).toBe("Hi @Lee Leader and @someone");
        expect(wrapper.findAll("[data-testid='piece-mention']")).toHaveLength(0);
        expect(wrapper.text()).not.toContain("<@");
    });

    test("a failed row draws its mentions the same way", () => {
        const wrapper = draw({
            pending: pendingRow({ status: "failed", body: `<@${lee}> <@all>` }),
            isOwn: true,
            senderNames: new Map([[lee, "Lee Leader"]])
        });

        expect(wrapper.get("[data-testid='message-body']").text()).toBe("@Lee Leader @all");
        expect(wrapper.text()).not.toContain("<@");
    });
});

describe("system lines and block posts", () => {
    test.each([["a direct message", false], ["a channel", true]] as const)("a system line in %s draws its text with no name and no avatar", (_kind, isChannel) => {
        const wrapper = draw({ message: message({ message_type: "system", person_alias_guid: null, body: "Grace Kim added Sam Ortiz to the conversation." }), isChannel });

        expect(wrapper.text()).toContain("Grace Kim added Sam Ortiz to the conversation.");
        expect(root(wrapper).getAttribute("data-state")).toBe("system");
        expect(wrapper.find("[data-testid='sender-name']").exists()).toBe(false);
        expect(wrapper.findComponent(Avatar).exists()).toBe(false);
    });

    /** The icon a system line draws beside its text. */
    function systemIconOf(wrapper: VueWrapper): string | undefined {
        const slot = wrapper.get(".chat-sys-icon");
        return wrapper.findAllComponents(Icon).find(icon => slot.element.contains(icon.element))?.props("name") as string | undefined;
    }

    // The icon follows the kind Rock gave the line, never its words: "removed the conversation's
    // name" says removed, and is a rename.
    test.each([
        ["renamed", "Grace Kim removed the conversation's name.", "pencil"],
        ["renamed", "Grace Kim named the conversation Trail crew.", "pencil"],
        ["joined", "Grace Kim joined the channel.", "door"],
        ["left", "Grace Kim left the conversation.", "door"],
        ["added", "Grace Kim added Sam Ortiz.", "users"],
        ["removed", "Grace Kim removed Sam Ortiz.", "users"]
    ] as const)("a channel's %s line, \"%s\", draws the %s icon", (systemKind, body, icon) => {
        const wrapper = draw({ message: message({ message_type: "system", person_alias_guid: null, body, system_kind: systemKind }), isChannel: true });

        expect(systemIconOf(wrapper)).toBe(icon);
    });

    test("a channel's line with no kind draws the info mark, whatever its words say", () => {
        const wrapper = draw({ message: message({ message_type: "system", person_alias_guid: null, body: "Grace Kim joined the channel.", system_kind: null }), isChannel: true });

        expect(systemIconOf(wrapper)).toBe("info");
    });

    test("a direct message's system line always draws the quiet info mark", () => {
        const wrapper = draw({ message: message({ message_type: "system", person_alias_guid: null, body: "Grace Kim named the conversation Trail crew.", system_kind: "renamed" }), isChannel: false });

        expect(systemIconOf(wrapper)).toBe("info");
    });

    test.each([["a direct message", false], ["a channel", true]] as const)("a block post in %s is a card with its sender, its blocks and an unknown block's fallback", (_kind, isChannel) => {
        const blocks = [
            { type: "text", text: "Easter signups are open", pieces: null, fallback: { type: "text", text: "Easter signups are open" } },
            { type: "poll", options: ["a", "b"], fallback: { type: "text", text: "Vote: a or b" } }
        ];
        const wrapper = draw({ message: message({ message_type: "system", body: "Easter signups are open", blocks }), isChannel });

        const card = wrapper.get("[data-testid='block-card']");
        expect(card.get("[data-testid='block-text']").text()).toBe("Easter signups are open");
        expect(card.get("[data-testid='block-fallback']").text()).toBe("Vote: a or b");
        expect(wrapper.get("[data-testid='sender-name']").text()).toBe("Anna Reyes");
    });

    test.each([["a direct message", false, "conversation"], ["a channel", true, "channel"]] as const)("a system line's @all chip in %s says %s", (_kind, isChannel, place) => {
        const wrapper = draw({ message: message({ message_type: "system", person_alias_guid: null, body: "hi <@all>", pieces: [{ type: "text", text: "hi " }, mentionAll] }), isChannel });

        expect(root(wrapper).getAttribute("data-state")).toBe("system");
        expect(wrapper.get("[data-testid='piece-mention']").attributes("aria-label")).toBe(`@all, everyone in this ${place}`);
    });

    test.each([["a direct message", false, "conversation"], ["a channel", true, "channel"]] as const)("a block post's @all chip in %s says %s", (_kind, isChannel, place) => {
        const blocks = [{ type: "text", text: "hi @all", pieces: [{ type: "text", text: "hi " }, mentionAll], fallback: { type: "text", text: "hi @all" } }];
        const wrapper = draw({ message: message({ message_type: "system", body: "hi <@all>", blocks }), isChannel });

        expect(wrapper.get("[data-testid='block-card'] [data-testid='piece-mention']").attributes("aria-label")).toBe(`@all, everyone in this ${place}`);
    });
});

describe("a reply also sent to the conversation", () => {
    // Drawn as an ordinary message under a label in the quote label's recipe: the thread icon and
    // "Replied to a thread", a button that opens the thread it belongs to, landed on the reply,
    // emitted as openThread({ rootId, messageId }). Marked data-testid="thread-reply-label".
    function alsoSent(extra: Partial<TimelineMessage> = {}): TimelineMessage {
        return message({ id: 51, parent_id: 40, shown_in_channel: true, body: "Count me in", ...extra });
    }

    test.each([["a channel", true], ["a direct message", false]] as const)("draws the label as a button in %s", (_kind, isChannel) => {
        const wrapper = draw({ message: alsoSent(), isChannel, position: "single" });

        const label = wrapper.get("[data-testid='thread-reply-label']");
        expect(label.element.tagName).toBe("BUTTON");
        expect(plain(label.text())).toBe("Replied to a thread");
        const icons = wrapper.findAllComponents(Icon).filter(icon => label.element.contains(icon.element));
        expect(icons.map(icon => icon.props("name"))).toContain("thread");
        expect(wrapper.get("[data-testid='message-body']").text()).toBe("Count me in");
    });

    test("opens its thread at the reply", async () => {
        const wrapper = draw({ message: alsoSent(), isChannel: true, position: "single" });

        await wrapper.get("[data-testid='thread-reply-label']").trigger("click");

        expect(wrapper.emitted("openThread")).toEqual([[{ rootId: 40, messageId: 51 }]]);
    });

    test("is not drawn on a root", () => {
        const wrapper = draw({ message: message({ parent_id: null, shown_in_channel: false }), isChannel: true, position: "single" });

        expect(wrapper.find("[data-testid='thread-reply-label']").exists()).toBe(false);
    });
});

// A failed send is marked, never painted: no tinted row, no red edge, no ring on the bubble, no
// links on the row. A send refused for good is marked the same, and its sentence sits on the row's
// own notice line under it, since it can only be deleted and the person must read why there.
describe("a failed send's row", () => {
    const refusal = { code: "authz.no_mention_all_right", severity: "permission" as const, text: "You can't mention everyone in this channel." };
    const source = rowSources().join("\n");
    const style = rowStyles();

    /** The declarations of every rule written for exactly this selector, alone. */
    function rule(selector: string): string {
        return [...style.replace(/\/\*[\s\S]*?\*\//g, "").matchAll(/([^{}]+)\{([^}]*)\}/g)]
            .filter(match => match[1].trim() === selector)
            .map(match => match[2])
            .join("");
    }

    test.each([["a direct message", false], ["a channel", true]] as const)("a send refused for good is marked Not sent, its sentence on the line under it in %s", (_kind, isChannel) => {
        const wrapper = draw({ pending: pendingRow({ status: "failed", errorCode: refusal.code, refusal, reason: { alone: refusal.text, besideRetry: refusal.text, canRetry: false } }), isOwn: true, isChannel, position: "single" });

        expect(wrapper.get("[data-testid='message-state']").text()).toBe("Not sent");
        const line = wrapper.get("[data-testid='message-refusal']");
        expect(line.text()).toBe(refusal.text);
        expect(line.classes()).toEqual(expect.arrayContaining(["chat-notice", "is-refusal"]));
        // the marker is where a screen reader hears it, once; the line is drawn for the eye
        expect(line.attributes("aria-hidden")).toBe("true");
        const marker = wrapper.get("[data-testid='message-failed-actions']").element;
        expect(marker.compareDocumentPosition(line.element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(marker.getAttribute("aria-label")).toBe("Not sent. Delete");
        expect(wrapper.element.querySelector(`#${marker.getAttribute("aria-describedby")}`)?.textContent).toBe(refusal.text);
        expect(wrapper.findAll("button").filter(button => /Try again|Delete/.test(button.text()))).toHaveLength(0);
    });

    test.each([["a direct message", false], ["a channel", true]] as const)("a failed send that can go again has no line under it in %s", (_kind, isChannel) => {
        const wrapper = draw({ pending: pendingRow({ status: "failed", errorCode: "rpc.transport", reason: { alone: "You're offline. Try again when you're back.", besideRetry: "You're offline.", canRetry: true } }), isOwn: true, isChannel, position: "single" });

        expect(wrapper.find("[data-testid='message-refusal']").exists()).toBe(false);
        expect(wrapper.get("[data-testid='message-failed-actions']").attributes("aria-label")).toBe("Not sent. Try again or delete");
    });

    test("a refused own bubble's line lines up with the bubble at the end, and no other notice moves", () => {
        expect(rule(".is-own .chat-notice.is-refusal")).toMatch(/text-align:\s*end/);
        expect(rule(".chat-notice")).not.toMatch(/text-align/);
    });

    test("the line fades in as it arrives, on the sheet's fade and time", () => {
        expect(rule(".chat-notice.is-refusal.is-arriving")).toMatch(/animation:\s*chat-fade-in var\(--chat-t-base\) var\(--chat-ease-in\)/);
    });

    // A row drawn already refused, as on coming back to its room, shows its line as it was left.
    test.each([["a direct message", false], ["a channel", true]] as const)("the line fades in only when the refusal lands on a row already drawn in %s", async (_kind, isChannel) => {
        const refused = { status: "failed" as const, errorCode: refusal.code, refusal, reason: { alone: refusal.text, besideRetry: refusal.text, canRetry: false } };
        const landing = draw({ pending: pendingRow({ status: "sending", errorCode: null }), isOwn: true, isChannel, position: "single" });
        await landing.setProps({ pending: pendingRow(refused) });

        expect(landing.get("[data-testid='message-refusal']").classes()).toContain("is-arriving");
        expect(draw({ pending: pendingRow(refused), isOwn: true, isChannel, position: "single" }).get("[data-testid='message-refusal']").classes()).not.toContain("is-arriving");
    });

    // Each message keeps its own reason where a screen reader reads the marker and a pointer rests
    // on it: no reason is shown nowhere.
    test.each([["a direct message", false], ["a channel", true]] as const)("a failed send's own reason rides its Not sent marker in %s", (_kind, isChannel) => {
        const reason = "You're offline. Try again when you're back.";
        const wrapper = draw({ pending: pendingRow({ status: "failed", errorCode: "rpc.transport", reason: { alone: reason, besideRetry: "You're offline.", canRetry: true } }), isOwn: true, isChannel, position: "single" });
        const button = wrapper.get("[data-testid='message-failed-actions']").element;
        const description = button.getAttribute("aria-describedby");

        // the reason sits on the control that names it, once: a description, never a second title
        expect(description).toBeTruthy();
        expect(wrapper.element.querySelector(`#${description}`)?.textContent).toBe(reason);
        expect(wrapper.element.querySelector(".chat-cm-state [title], .chat-meta [title]")).toBeNull();
        expect(wrapper.element.querySelector(".chat-cm-state[title], .chat-meta[title]")).toBeNull();
    });

    test("a failed send that said nothing has no reason on its marker", () => {
        const wrapper = draw({ pending: pendingRow({ status: "failed", errorCode: "rpc.unknown" }), isOwn: true, position: "single" });
        const button = wrapper.get("[data-testid='message-failed-actions']").element;

        expect(button.hasAttribute("aria-describedby")).toBe(false);
        expect(wrapper.element.querySelector(".chat-sr-only")).toBeNull();
        expect(wrapper.element.querySelector(".chat-cm-state[title], .chat-meta[title]")).toBeNull();
    });

    test("its look has no tint, edge, ring or links of its own", () => {
        expect(style).not.toMatch(/\.is-community\.is-failed\s*\{/);
        expect(style).not.toMatch(/\.is-failed \.chat-bubble\s*\{/);
        expect(style).not.toMatch(/chat-link-button|has-refusal/);
        // its choices are the marker's alone; a refusal's line is words, never a button
        expect(source).not.toMatch(/retry-send|discard-send/);
        expect(source).not.toMatch(/<button[^>]*message-refusal/);
    });

    // The state rides the text's line by the mention chip's rule: a flex box whose words keep the
    // text's baseline and whose mark is centred on them by the box, never sunk or lifted a set
    // number of pixels, which held for one font only and left the words low on the line.
    test("Sending…, Sent and Not sent keep the text's baseline, their mark centred on the words", () => {
        expect(rule(".chat-cm-state")).toMatch(/display:\s*inline-flex/);
        expect(rule(".chat-cm-state")).toMatch(/align-items:\s*center/);
        expect(rule(".chat-cm-state")).not.toMatch(/vertical-align/);
        expect(rule(".chat-cm-state-words")).toMatch(/align-self:\s*baseline/);

        const states = [
            draw({ pending: pendingRow(), isOwn: true, isChannel: true, isSendingSlow: true }),
            draw({ message: ownConfirmed(), isOwn: true, isJustSent: true, isChannel: true })
        ];
        for (const wrapper of states) {
            expect(wrapper.get(".chat-cm-state [data-testid='message-state']").classes()).toContain("chat-cm-state-words");
        }

        // Not sent is the marker's button, which is the flex child that takes the baseline, its
        // words inside it (the marker's own cells hold the rule).
        const failed = draw({ pending: pendingRow({ status: "failed" }), isOwn: true, isChannel: true });
        expect(failed.find(".chat-cm-state > [data-testid='message-failed-actions']").exists()).toBe(true);
    });
});

// A message that quotes another draws the quote above it, in the conversation's look, and a jump
// asked from the quote is the row's to pass on as jump(quotedMessageId).
describe("a message that quotes another", () => {
    const quoted = {
        id: 40,
        person_alias_guid: lee,
        sender_nick_name: "Lee",
        sender_last_name: "Leader",
        sender_avatar_url: null,
        body: "Doors open at 6",
        pieces: null,
        visibility: "visible",
        visibility_notice: null,
        created_at: nineOhTwo,
        deleted_at: null
    };

    test.each([["a direct message", false], ["a channel", true]] as const)("draws its quote above it in %s, in that look", (_kind, isChannel) => {
        const plainRow = draw({ message: message(), isChannel, position: "single" });
        expect(plainRow.findComponent(MessageQuote).exists()).toBe(false);

        const wrapper = draw({ message: message({ quoted_message_id: 40, quoted } as Partial<TimelineMessage>), isChannel, position: "single" });

        const quote = wrapper.findComponent(MessageQuote);
        expect(quote.exists()).toBe(true);
        expect(quote.props("isCommunity")).toBe(isChannel);
        // the reader reaches the quote through the session the row is drawn in, never handed down by the row
        expect(quote.props()).not.toHaveProperty("personAliasGuid");
    });

    test.each([["its head row", "single"], ["a grouped continuation row", "middle"]] as const)("in a channel, on %s, the quote is a reply line with an arrow and no connector to the face", (_row, position) => {
        const wrapper = draw({ message: message({ quoted_message_id: 40, quoted } as Partial<TimelineMessage>), isChannel: true, position });

        expect(wrapper.find("[data-testid='quote-arrow']").exists()).toBe(true);
        expect(wrapper.find("[data-testid='quote-spine']").exists()).toBe(false);
        expect(wrapper.find(".chat-cm-gutter [data-testid='message-quote']").exists()).toBe(false);
    });

    test("a restored quote waits for its preview through retry without saying the original was deleted", async () => {
        const wrapper = draw({ pending: pendingRow({ status: "failed", quotedMessageId: 40 }) });
        expect(wrapper.findComponent(MessageQuote).exists()).toBe(false);
        await wrapper.setProps({ pending: null, message: message({ quoted_message_id: 40 }) });
        expect(wrapper.findComponent(MessageQuote).exists()).toBe(false);
        await wrapper.setProps({ message: message({ quoted_message_id: 40, quoted }) });
        expect(wrapper.findComponent(MessageQuote).exists()).toBe(true);
    });

    test("passes on a jump to the original", async () => {
        const wrapper = draw({ message: message({ quoted_message_id: 40, quoted } as Partial<TimelineMessage>), position: "single" });
        expect(wrapper.findComponent(MessageQuote).exists()).toBe(true);

        wrapper.findComponent(MessageQuote).vm.$emit("jump", 40);

        expect(wrapper.emitted("jump")).toEqual([[40]]);
    });
});

// Edit in place, in both looks: the editor takes the text's place, loaded with the body and each
// admitted mention as a chip, and hands the row's owner a save with the wire text or a cancel.
// Enter saves and Escape cancels, an Escape kept from the panel behind; a save of the same text
// is only a cancel. A refusal's sentence stays under the editor with what the person typed.
describe("edit in place", () => {
    let mounted: VueWrapper | null = null;

    afterEach(() => {
        mounted?.unmount();
        mounted = null;
        document.body.innerHTML = "";
    });

    const lineup = ownConfirmed({ body: `Thanks <@${lee}>`, pieces: [{ type: "text", text: "Thanks " }, mentionLee] as TimelineMessage["pieces"] });

    function editing(props: RowProps): VueWrapper {
        mounted = mount(MessageRow, inSession({ props: { personAliasGuid: me, isOwn: true, isEditing: true, position: "single", ...props }, attachTo: document.body }));
        return mounted;
    }

    function input(w: VueWrapper): HTMLElement {
        return w.get("[data-testid='edit-input']").element as HTMLElement;
    }

    // trigger timestamps the key after mount, so Vue also delivers it to the editor's
    // parent listener when the test types in the same millisecond the box opened.
    async function key(w: VueWrapper, name: string): Promise<void> {
        await w.get("[data-testid='edit-input']").trigger("keydown", { key: name });
    }

    /** Adds text at the box's end, as typing there would. */
    async function typeAtEnd(w: VueWrapper, text: string): Promise<void> {
        caretToEnd(input(w));
        typeText(input(w), text);
        await nextTick();
    }

    function requests(w: VueWrapper): Array<Record<string, unknown>> {
        return (w.emitted("messageAction") ?? []).map(([request]) => request as Record<string, unknown>);
    }

    test.each([["a direct message", false], ["a channel", true]] as const)("takes the text's place in %s, loaded with the body and its mention as a chip", async (_kind, isChannel) => {
        const w = editing({ message: lineup, isChannel });
        await nextTick();

        expect(w.find("[data-testid='message-editor']").exists()).toBe(true);
        expect(w.find(".chat-bubble").exists()).toBe(false);
        expect(w.find(".chat-cm-text").exists()).toBe(false);
        expect(w.findAll("[data-testid='edit-input'] [data-testid='editor-chip'] .chat-mn-name").map(chip => chip.text())).toEqual(["Lee Leader"]);
        expect(plain(w.get("[data-testid='message-editor-foot']").text())).toContain("Esc to cancel, Enter to save");
        expect(w.get("[data-testid='edit-cancel']").text()).toBe("Cancel");
        expect(w.get("[data-testid='edit-save']").text()).toBe("Save");
    });

    test("takes focus as it opens", async () => {
        const w = editing({ message: lineup });
        await nextTick();
        await nextTick();

        expect(document.activeElement).toBe(input(w));
    });

    test("Enter asks to save the wire text, the mention kept as its token", async () => {
        const w = editing({ message: lineup });
        await nextTick();
        await typeAtEnd(w, " again");

        await key(w, "Enter");

        expect(requests(w)).toEqual([{ kind: "saveEdit", message: lineup, body: `Thanks <@${lee}> again` }]);
    });

    test("Save asks to save the same way", async () => {
        const w = editing({ message: lineup, isChannel: true });
        await nextTick();
        await typeAtEnd(w, "!");

        await w.get("[data-testid='edit-save']").trigger("click");

        expect(requests(w)).toEqual([{ kind: "saveEdit", message: lineup, body: `Thanks <@${lee}>!` }]);
    });

    test("Escape asks to cancel, and is not heard by the panel behind", async () => {
        jest.useFakeTimers();
        const behind = jest.fn();
        try {
            const w = editing({ message: lineup });
            await nextTick();
            // Vue drops a bubbling event stamped in the same millisecond its parent
            // listener was mounted. A separate key press happens after that mount.
            jest.advanceTimersByTime(1);
            document.addEventListener("keydown", behind);

            await key(w, "Escape");

            expect(requests(w)).toEqual([{ kind: "cancelEdit", message: lineup }]);
            expect(behind).not.toHaveBeenCalled();
        }
        finally {
            document.removeEventListener("keydown", behind);
            jest.useRealTimers();
        }
    });

    test("Cancel asks to cancel", async () => {
        const w = editing({ message: lineup });
        await nextTick();

        await w.get("[data-testid='edit-cancel']").trigger("click");

        expect(requests(w)).toEqual([{ kind: "cancelEdit", message: lineup }]);
    });

    // Emptied, Enter does nothing, as it does in an empty composer; Escape or Cancel closes it.
    test("saving the text unchanged only cancels, and Enter on an emptied editor asks nothing", async () => {
        const w = editing({ message: lineup });
        await nextTick();
        await key(w, "Enter");

        typeOver(input(w), "");
        await nextTick();
        await key(w, "Enter");

        expect(requests(w)).toEqual([{ kind: "cancelEdit", message: lineup }]);
        expect(w.find("[data-testid='message-editor']").exists()).toBe(true);
    });

    test("a refusal shows the server's sentence under the editor, which keeps what was typed", async () => {
        const w = editing({ message: lineup });
        await nextTick();
        await typeAtEnd(w, " again");
        await key(w, "Enter");

        await w.setProps({ editError: { code: "rpc.not_editable", severity: "failed", text: "This message can't be edited." } });

        expect(w.get("[data-testid='edit-error']").text()).toBe("This message can't be edited.");
        expect(w.get("[data-testid='edit-error']").attributes("role")).toBe("alert");
        expect(w.find("[data-testid='message-editor']").exists()).toBe(true);
        expect(input(w).querySelectorAll("[data-testid='editor-chip']")).toHaveLength(1);
        expect(input(w).textContent?.endsWith(" again")).toBe(true);
    });

    test("Save is held while the save is out", async () => {
        const w = editing({ message: lineup, isEditSaving: true });
        await nextTick();

        expect(w.get("[data-testid='edit-save']").attributes("disabled")).toBeDefined();
    });

    test.each([["a direct message", false], ["a channel", true]] as const)("Edited slides in once the edit is saved in %s, and not on a message edited before it was drawn", async (_kind, isChannel) => {
        const before = draw({ message: message({ edited_at: nineOhTwo }), isChannel, position: "single" });
        expect(before.get("[data-testid='message-edited']").classes()).not.toContain("is-swapping");

        const motion = createMessageMotion();
        const w = draw({ message: message(), isChannel, position: "single" }, motion);
        const edited = message({ edited_at: nineOhTwo, body: "Morning everyone" });
        motion.changed(edited, "message.edited");
        await w.setProps({ message: edited });

        expect(w.get("[data-testid='message-edited']").classes()).toContain("is-swapping");
    });

    // A copy handed in again with an edit time, as a page read again hands it, is not an edit
    // happening: only the edit the stores applied while the row was on screen slides Edited in.
    test.each([["a direct message", false], ["a channel", true]] as const)("Edited does not slide in for a copy that only states the edit in %s", async (_kind, isChannel) => {
        const w = draw({ message: message(), isChannel, position: "single" }, createMessageMotion());
        await w.setProps({ message: message({ edited_at: nineOhTwo, body: "Morning everyone" }) });

        expect(w.get("[data-testid='message-edited']").classes()).not.toContain("is-swapping");
    });
});

// A phone, or a screen with no hover, acts on a message from a sheet a tap on the message opens,
// in place of the bar. Its items are the bar's and menu's, and each runs the same request.
describe("the phone's action sheet", () => {
    let mounted: VueWrapper | null = null;

    afterEach(() => {
        mounted?.unmount();
        mounted = null;
        document.body.innerHTML = "";
    });

    function onPhone(props: RowProps): VueWrapper {
        mounted = mount(MessageRow, inSession({ props: { personAliasGuid: me, isPhone: true, position: "single", ...props }, attachTo: document.body }));
        return mounted;
    }

    function sheet(): HTMLElement | null {
        return document.querySelector<HTMLElement>("[data-testid='sheet']");
    }

    function sheetItem(label: string): HTMLElement {
        const item = Array.from(sheet()?.querySelectorAll<HTMLElement>("button") ?? []).find(button => button.textContent?.trim() === label);
        if (!item) {
            throw new Error(`No sheet item ${label}`);
        }
        return item;
    }

    // A tap follows what it lands on and does nothing on text; a long press is the message's own.
    test.each([["a direct message", false], ["a channel", true]] as const)("opens from a long press on the message in %s, never from a tap on its text", async (_kind, isChannel) => {
        const w = onPhone({ message: message(), isChannel });

        await tap(w.get(".chat-message-body").element);
        expect(sheet()).toBeNull();

        await hold(w.get(".chat-message-body").element);
        expect(sheet()).not.toBeNull();
        expect(w.find("[data-testid='action-bar']").exists()).toBe(false);
    });

    test("says it opens a dialog, and the row on a touch screen keeps the phone's callout and selection off, except while editing", () => {
        const w = onPhone({ message: message() });
        expect(root(w).getAttribute("aria-haspopup")).toBe("dialog");
        expect(root(w).classList).toContain("is-touch");

        const style = rowStyles().replace(/\/\*[\s\S]*?\*\//g, "");
        expect(style).toMatch(/\.chat-msg\.is-touch:not\(\.is-editing\)\s*\{[^}]*-webkit-touch-callout:\s*none;[^}]*user-select:\s*none;/);
        expect(root(draw({ message: message() })).getAttribute("aria-haspopup")).toBeNull();
    });

    // A long press is the message's own on a touch screen, so a link or photo under the finger is
    // never lifted to be dragged away; a pointer may still drag one out on a wide screen.
    test("a touch row cancels the drag of a link or photo in it, and a pointer row lets it go", () => {
        const pieces = [{ type: "link", text: "a.org", url: "https://a.org" }];
        const dragFrom = (w: VueWrapper): boolean => {
            const link = root(w).querySelector("a") as HTMLElement;
            const drag = new Event("dragstart", { bubbles: true, cancelable: true });
            link.dispatchEvent(drag);
            return drag.defaultPrevented;
        };

        expect(dragFrom(onPhone({ message: message({ pieces } as Partial<TimelineMessage>) }))).toBe(true);
        expect(dragFrom(draw({ message: message({ pieces } as Partial<TimelineMessage>) }))).toBe(false);
        expect(rowStyles()).not.toMatch(/user-drag/);
    });

    // A tap focuses what it lands on; on a touch screen that lights nothing, neither the row's
    // tint nor, in a channel, its gutter time, both of which read a focus inside the row.
    test("a focus inside a touch row lights no tint", () => {
        const style = rowStyles().replace(/\/\*[\s\S]*?\*\//g, "");
        const tinted = [...style.matchAll(/([^{}]+)\{[^}]*background-image:\s*linear-gradient\(var\(--chat-hover\)/g)].map(m => m[1]).join(",");
        expect(tinted).toContain(":not(.is-touch):focus-within");
        expect(tinted).not.toMatch(/is-community:focus-within/);
    });

    // A keyboard's focus still shows on a touch screen, a tablet with a keyboard or Jump to latest
    // pressed by key: the row it reaches is tinted, since a tap never matches focus-visible.
    test("a keyboard's focus on a touch row still lights its tint", () => {
        const style = rowStyles().replace(/\/\*[\s\S]*?\*\//g, "");
        const tinted = [...style.matchAll(/([^{}]+)\{[^}]*background-image:\s*linear-gradient\(var\(--chat-hover\)/g)].map(m => m[1]).join(",");
        expect(tinted).toMatch(/\.chat-msg\.is-community:focus-visible/);
    });

    test("a focus inside a touch row shows no channel gutter time", () => {
        const style = rowStyles().replace(/\/\*[\s\S]*?\*\//g, "");
        const shown = [...style.matchAll(/([^{}]+)\{[^}]*opacity:\s*1/g)].map(m => m[1]).filter(selectors => selectors.includes(".chat-cm-gutter-time")).join(",");
        expect(shown).toContain(".chat-msg:not(.is-touch):focus-within .chat-cm-gutter-time");
        expect(shown).not.toMatch(/\.chat-msg:focus-within/);
    });

    test("shows the press fill while held, over a flash", async () => {
        const w = onPhone({ message: message(), isChannel: true, isFlashing: true } as RowProps);
        await nextTick();
        jest.useFakeTimers();
        try {
            w.get(".chat-message-body").element.dispatchEvent(touch("pointerdown"));
            jest.advanceTimersByTime(120);
            await nextTick();
            expect(root(w).classList).toContain("is-pressing");
        }
        finally {
            window.dispatchEvent(touch("pointercancel"));
            jest.useRealTimers();
        }
        const style = rowStyles().replace(/\/\*[\s\S]*?\*\//g, "");
        const press = /\.chat-msg\.is-community\.is-pressing::before\s*\{([^}]*)\}/.exec(style);
        expect(press?.[1]).toMatch(/background:\s*var\(--chat-press\)/);
        expect(press?.[1]).toMatch(/animation:\s*none/);
        expect(press?.index ?? 0).toBeGreaterThan(style.indexOf(".chat-msg.is-community.is-flashing::before"));
    });

    describe("held on a link or a photo", () => {
        const linked = (): TimelineMessage => message({ body: "See https://example.org/a", pieces: [{ type: "text", text: "See " }, { type: "link", text: "example.org/a", url: "https://example.org/a" }] } as Partial<TimelineMessage>);
        const photoA = { id: "d0000000-0000-4000-8000-00000000000a", key: "t/a", kind: "image" as const, name: "a.jpg", size: 900, type: "image/jpeg", width: 400, height: 300 };
        const photoB = { ...photoA, id: "d0000000-0000-4000-8000-00000000000b", key: "t/b", name: "b.jpg" };

        function labels(): string[] {
            return Array.from(sheet()?.querySelectorAll<HTMLElement>(".chat-sheet-item") ?? []).map(button => button.textContent?.trim() ?? "");
        }

        test("a tap on a link follows it, and opens nothing", async () => {
            const w = onPhone({ message: linked() });
            const click = await tap(w.get("a.chat-lnk").element);
            expect(click.defaultPrevented).toBe(false);
            expect(sheet()).toBeNull();
        });

        test("a hold on a link puts Open link and Copy link first, and the release follows nothing", async () => {
            const w = onPhone({ message: linked() });
            const followed = jest.fn((event: Event) => event.preventDefault());
            w.get("a.chat-lnk").element.addEventListener("click", followed);

            const release = await hold(w.get("a.chat-lnk").element);

            expect(release.defaultPrevented).toBe(true);
            expect(followed).not.toHaveBeenCalled();
            expect(labels().slice(0, 3)).toEqual(["Open link", "Copy link address", "Reply in thread"]);
        });

        // The browser can end a hold with no click; the swallow then waits for the next press,
        // which disarms it, so Open link in the sheet drawn outside the row still follows its link.
        test("Open link follows the link as a tap would, after a hold that ended with no click", async () => {
            const w = onPhone({ message: linked() });
            const followed = jest.fn((event: Event) => event.preventDefault());
            w.get("a.chat-lnk").element.addEventListener("click", followed);
            await hold(w.get("a.chat-lnk").element, { isClickSent: false });

            await tap(sheetItem("Open link"));

            expect(followed).toHaveBeenCalledTimes(1);
            expect(sheet()).toBeNull();
        });

        test("Copy link asks to copy the link's address, in Copy text's words", async () => {
            const target = linked();
            const w = onPhone({ message: target });
            await hold(w.get("a.chat-lnk").element);

            sheetItem("Copy link address").click();
            await nextTick();

            expect(w.emitted("messageAction")).toEqual([[{ kind: "copy", message: target, text: "https://example.org/a" }]]);
        });

        test("a hold on text offers neither", async () => {
            const w = onPhone({ message: linked() });
            await hold(w.get(".chat-message-body").element);
            expect(labels()).not.toContain("Open link");
            expect(labels()).not.toContain("Save photo");
        });

        test("a long press while a download is checked cannot swallow the replay", async () => {
            const w = onPhone({ message: message() });
            let release!: (response: Response) => void;
            const h = harness();
            h.dependencies.fetch = jest.fn(() => new Promise<Response>(resolve => release = resolve));
            const views = createAttachments(h.dependencies);
            const downloadUrl = "https://files/a?download=a.jpg";
            views.links.fresh = async () => ({ url: "https://files/a", downloadUrl, isUnavailable: false });
            const followed = jest.fn((event: Event) => event.preventDefault());
            const click = HTMLAnchorElement.prototype.click;
            const replay = jest.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
                this.addEventListener("click", followed, { once: true });
                click.call(this);
            });
            try {
                const download = views.links.download(photoA);
                await settle();
                expect(h.dependencies.fetch).toHaveBeenCalledTimes(1);
                await hold(w.get(".chat-message-body").element, { isClickSent: false });
                expect(sheet()).not.toBeNull();
                release({ ok: true } as Response);
                await download;
                expect(followed).toHaveBeenCalledTimes(1);
                expect((followed.mock.calls[0][0].target as HTMLAnchorElement).href).toBe(downloadUrl);
            }
            finally {
                replay.mockRestore();
            }
        });

        test.each([false, true])("a hold offers Save photo first without a viewer and uses a fresh link (desktop: %s)", async desktop => {
            const fresh = jest.fn(async () => ({ url: "https://files/b", downloadUrl: "https://files/b?download=b.jpg", isUnavailable: false }));
            const h = harness();
            const views = createAttachments(h.dependencies);
            views.links.fresh = fresh;
            views.links.subscribe = () => () => undefined;
            const clicked: string[] = [];
            let connected = false;
            const anchorClick = jest.spyOn(HTMLAnchorElement.prototype, "click").mockImplementation(function (this: HTMLAnchorElement) {
                connected = this.isConnected;
                clicked.push(this.href);
            });
            try {
                mounted = mount(MessageRow, inSession({
                    props: { personAliasGuid: me, isPhone: true, position: "single", message: message({ body: null, attachments: [photoA, photoB] }) },
                    attachTo: document.body,
                    global: { provide: { [attachmentViewsKey as symbol]: views } }
                }));
                const tiles = mounted.findAll("[data-testid='attachment-image']");
                await hold(tiles[1].element);

                expect(document.querySelector(".chat-attach-viewer")).toBeNull();
                expect(labels()[0]).toBe("Save photo");

                if (desktop) {
                    Object.defineProperty(window, "rockChatDesktop", { value: {}, configurable: true });
                }
                sheetItem("Save photo").click();
                await nextTick();
                await nextTick();

                await settle();
                expect(fresh).toHaveBeenCalledWith(expect.objectContaining({ id: photoB.id }));
                if (desktop) {
                    expect(h.dependencies.fetch).not.toHaveBeenCalled();
                }
                else {
                    expect(h.dependencies.fetch).toHaveBeenCalledWith("https://files/b?download=b.jpg", expect.objectContaining({ method: "HEAD" }));
                }
                expect(clicked).toEqual(["https://files/b?download=b.jpg"]);
                expect(connected).toBe(desktop);
            }
            finally {
                delete window.rockChatDesktop;
                anchorClick.mockRestore();
            }
        });
    });

    // A hold with the composer focused: the trap would hand focus back to the composer, which
    // raises a phone's keyboard; the row takes it back instead.
    test("gives focus back to the message on close, not to what held it before", async () => {
        const composer = document.createElement("textarea");
        document.body.appendChild(composer);
        composer.focus();
        const w = onPhone({ message: message() });

        await hold(w.get(".chat-message-body").element);
        sheet()?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
        await nextTick();
        await nextTick();

        expect(sheet()).toBeNull();
        expect(document.activeElement).toBe(root(w));
    });

    test("a tap on a button in the message does not open it", async () => {
        const w = onPhone({ message: message({ parent_id: 40, shown_in_channel: true }) });

        await w.get("[data-testid='thread-reply-label']").trigger("click");

        expect(sheet()).toBeNull();
    });

    test.each([
        ["on a wide screen", { isPhone: false }],
        ["on a deleted message", { message: message({ deleted_at: nineOhTwo, body: null }) }],
        ["on a send still going", { message: null, pending: pendingRow(), isOwn: true }],
        ["in a room the person is previewing", { isPreviewing: true }],
        ["on a message open in the editor", { isEditing: true, isOwn: true }]
    ] as const)("does not open %s", async (_where, extra) => {
        const w = onPhone({ message: message(), ...extra } as RowProps);

        await hold(w.element);

        expect(sheet()).toBeNull();
    });

    test("its Quote asks for the same quote the bar would, and its Reply in thread opens the thread", async () => {
        const target = message();
        const w = onPhone({ message: target });
        await hold(w.element);

        sheetItem("Quote").click();
        await nextTick();
        expect(w.emitted("messageAction")).toEqual([[{ kind: "quote", message: target }]]);

        await hold(w.element);
        sheetItem("Reply in thread").click();
        await nextTick();
        expect(w.emitted("openThread")).toEqual([[{ rootId: 42, messageId: null }]]);
    });

    // A reply also sent is a message of its thread: its Reply in thread opens that thread at the
    // reply, never a thread rooted at the reply itself, which has none.
    test("its Reply in thread on a reply also sent opens the reply's own thread at the reply", async () => {
        const w = onPhone({ message: message({ id: 51, parent_id: 40, shown_in_channel: true }) });
        await hold(w.element);

        sheetItem("Reply in thread").click();
        await nextTick();
        expect(w.emitted("openThread")).toEqual([[{ rootId: 40, messageId: 51 }]]);
    });

    // A bubble is the message in a direct message; a channel's message has no bubble, so the
    // picker is placed on its whole row.
    test.each([["a direct message", false], ["a channel", true]] as const)("its plus asks for the picker placed on the message in %s, since the sheet closes under it", async (_kind, isChannel) => {
        const target = message();
        const w = onPhone({ message: target, isChannel, reactionHost: host([]) });
        await hold(w.element);

        sheet()?.querySelector<HTMLElement>("[data-testid='action-sheet-reactions'] button[aria-label='More reactions']")?.click();
        await nextTick();

        const [request] = (w.emitted("messageAction") ?? [])[0] as [{ kind: string, anchor: HTMLElement, opening?: { startsOn?: string } }];
        expect(request.kind).toBe("openPicker");
        expect(request.anchor).toBe(isChannel ? root(w) : w.get(".chat-bubble").element);
        expect(request.opening).toEqual({ startsOn: "full" });
    });

    // A touch screen that is no phone, a tablet, grows the picker as a box, not a sheet: asked for
    // from the sheet's plus, it grows from the box's own place in the row, beside the message, as
    // the bar's Add reaction does, never at the bubble's top corner.
    test("its plus on a touch screen that is no phone places the picker at the box's own place in the row", async () => {
        const original = window.matchMedia;
        window.matchMedia = ((query: string) => ({ matches: query === "(hover: none)", media: query, addEventListener: () => undefined, removeEventListener: () => undefined })) as unknown as typeof window.matchMedia;
        try {
            const w = onPhone({ message: message(), isPhone: false, reactionHost: host([]) });
            await hold(w.element);

            sheet()?.querySelector<HTMLElement>("[data-testid='action-sheet-reactions'] button[aria-label='More reactions']")?.click();
            await nextTick();

            const [request] = (w.emitted("messageAction") ?? [])[0] as [{ kind: string, anchor: HTMLElement }];
            expect(request.kind).toBe("openPicker");
            expect(request.anchor).toBe(w.get(".chat-tools-dock").element);
        }
        finally {
            window.matchMedia = original;
        }
    });

    // The sheet's own cells, moved here when the row came to draw it on the shared sheet: a
    // dialog from the bottom of the chat over a scrim, holding the same choices as a message's
    // bar and menu as large items, each asking the way the bar does, under a row of the church's
    // first six favorites and a plus for the full picker. It opens with focus on its first
    // reaction, and Escape or a tap on the scrim closes it.
    describe("as the sheet draws it", () => {
        const approve = { id: "approve", label: "Approve request", call: "chat_action_approve" };

        /** The church's favorites as the bootstrap carries them, in order; the sheet draws the first six. */
        const favorites = [
            { code: "thumbsup", label: "thumbs up", emoji: "👍", image_url: null },
            { code: "heart", label: "red heart", emoji: "❤️", image_url: null },
            { code: "joy", label: "face with tears of joy", emoji: "😂", image_url: null },
            { code: "open_mouth", label: "face with open mouth", emoji: "😮", image_url: null },
            { code: "cry", label: "crying face", emoji: "😢", image_url: null },
            { code: "pray", label: "folded hands", emoji: "🙏", image_url: null },
            { code: "tada", label: "party popper", emoji: "🎉", image_url: null },
            { code: "raised_hands", label: "raising hands", emoji: "🙌", image_url: null }
        ];

        const own = (extra: Partial<TimelineMessage> = {}): TimelineMessage => message({ person_alias_guid: me, ...extra });

        /** The row on a phone with its sheet opened by a tap on the message. */
        async function openSheet(props: RowProps): Promise<VueWrapper> {
            const w = onPhone({ reactionHost: host(favorites), ...props });
            await hold(w.element);
            await nextTick();
            await nextTick();
            return w;
        }

        /** The sheet's items, below its row of reactions. */
        function items(): HTMLElement[] {
            return Array.from(sheet()?.querySelectorAll<HTMLElement>("button") ?? []).filter(button => !button.closest("[data-testid='action-sheet-reactions']"));
        }

        function itemLabels(): string[] {
            return items().map(button => button.textContent?.trim() ?? "");
        }

        /** The row's buttons: the six reactions, then the plus. */
        function reactions(): HTMLElement[] {
            return Array.from(sheet()?.querySelectorAll<HTMLElement>("[data-testid='action-sheet-reactions'] button") ?? []);
        }

        test("for the person's own message: Reply in thread, Quote, Edit, Copy, the server's actions, then Delete", async () => {
            await openSheet({ message: own({ actions: [approve] }), isOwn: true });

            expect(itemLabels()).toEqual(["Reply in thread", "Quote", "Edit message", "Copy text", "Copy link to message", "Pin message", "Approve request", "Delete message"]);
            expect(sheetItem("Delete message").classList).toContain("is-danger");
        });

        test("for another person's message: Reply in thread, Quote, Copy, Mark unread and Block", async () => {
            await openSheet({ message: message() });

            expect(itemLabels()).toEqual(["Reply in thread", "Quote", "Copy text", "Copy link to message", "Mark unread", "Pin message", "Block", "Report"]);
        });

        test("Block asks for the sender as the bar's does, and is never offered on a system line or a post from the church", async () => {
            const target = message();
            const w = await openSheet({ message: target });

            sheetItem("Block").click();
            await nextTick();

            expect(w.emitted("messageAction")).toEqual([[{ kind: "block", message: target }]]);
            expect(isSenderBlockable(message({ message_type: "system" }), false)).toBe(false);
            expect(isSenderBlockable(message({ person_alias_guid: null }), false)).toBe(false);
            expect(isSenderBlockable(message(), true)).toBe(false);
        });

        /** The sheet's items and its separators in order, "---" for a separator. */
        function itemsAndSeparators(): string[] {
            return Array.from(sheet()?.querySelectorAll<HTMLElement>(".chat-sheet-item, [role='separator']") ?? []).map(item => item.getAttribute("role") === "separator" ? "---" : item.textContent?.trim() ?? "");
        }

        test("draw the menu's one list, its groups split by the same separators as the bar's More", async () => {
            await openSheet({ message: message({ actions: [approve] }), isChannel: true, isPersonLeader: true });

            expect(itemsAndSeparators()).toEqual(["Reply in thread", "Quote", "Copy text", "Copy link to message", "---", "Mark unread", "Pin message", "---", "Approve request", "---", "Block", "Report"]);
        });

        test("offer Pin in a channel to its leader and a Chat Administrator, never to a member", async () => {
            await openSheet({ message: message(), isChannel: true });
            expect(itemLabels()).not.toContain("Pin message");
            mounted?.unmount();
            mounted = null;

            await openSheet({ message: message(), isChannel: true, isChatAdministrator: true });
            expect(itemLabels()).toContain("Pin message");
        });

        // Forward and Reply in direct message follow Copy link to message for a reader with DM
        // Access, the reply only on a channel's message, and wait while chat cannot reach its server.
        test("offer Forward, and in a channel Reply in direct message, to a reader with DM Access, disabled while chat cannot reach its server", async () => {
            const target = message();
            const w = await openSheet({ message: target, isChannel: true, canDirectMessage: true });
            expect(itemLabels()).toEqual(["Reply in thread", "Quote", "Copy text", "Copy link to message", "Forward", "Reply in direct message", "Mark unread", "Block", "Report"]);
            sheetItem("Forward").click();
            await nextTick();
            expect(w.emitted("messageAction")).toEqual([[{ kind: "forward", message: target }]]);
            mounted?.unmount();
            mounted = null;

            await openSheet({ message: message(), isChannel: false, canDirectMessage: true });
            expect(itemLabels()).toContain("Forward");
            expect(itemLabels()).not.toContain("Reply in direct message");
            mounted?.unmount();
            mounted = null;

            await openSheet({ message: message(), isChannel: true, canDirectMessage: true, connection: "offline" });
            expect((sheetItem("Forward") as HTMLButtonElement).disabled).toBe(true);
            expect((sheetItem("Reply in direct message") as HTMLButtonElement).disabled).toBe(true);
            mounted?.unmount();
            mounted = null;

            await openSheet({ message: message(), isChannel: true });
            expect(itemLabels()).not.toContain("Forward");
        });

        // A moderator acts on a channel's messages; a direct message or a group has none.
        test("offer Remove message to a Chat Administrator in a channel, never in a direct message or group, nor to a member", async () => {
            const target = message();
            const w = await openSheet({ message: target, isChannel: true, isChatAdministrator: true });
            expect(itemLabels()).toEqual(["Reply in thread", "Quote", "Copy text", "Copy link to message", "Mark unread", "Pin message", "Block", "Report", "Remove message"]);
            expect(sheetItem("Remove message").classList).toContain("is-danger");
            sheetItem("Remove message").click();
            await nextTick();
            expect(w.emitted("messageAction")).toEqual([[{ kind: "remove", message: target }]]);
            mounted?.unmount();
            mounted = null;

            await openSheet({ message: message(), isChannel: false, isChatAdministrator: true });
            expect(itemLabels()).not.toContain("Remove message");
            mounted?.unmount();
            mounted = null;

            await openSheet({ message: message(), isChannel: true });
            expect(itemLabels()).not.toContain("Remove message");
            expect(itemLabels()).toContain("Report");
        });

        test("offer Unpin on a pinned message, which asks to unpin it", async () => {
            const target = message({ pinned_at: nineOhTwo });
            const w = await openSheet({ message: target });

            sheetItem("Unpin message").click();
            await nextTick();

            expect(w.emitted("messageAction")).toEqual([[{ kind: "unpin", message: target }]]);
        });

        test("leave out Reply in thread inside a thread", async () => {
            await openSheet({ message: own({ parent_id: 40 }), isOwn: true, isInThread: true });

            expect(itemLabels()).toEqual(["Quote", "Edit message", "Copy text", "Copy link to message", "Delete message"]);
        });

        // A block post draws as its card, with its own buttons, so a tap on it opens no sheet at
        // all; the rule the sheet and the bar share still leaves Edit off it.
        test("leave out Edit on the person's own block post, which cannot be edited", async () => {
            const post = own({ blocks: [{ type: "text", text: "Card", fallback: { type: "text", text: "Card" } }] as TimelineMessage["blocks"] });
            await openSheet({ message: post, isOwn: true });

            expect(sheet()).toBeNull();
            expect(isEditableMessage(post)).toBe(false);
        });

        test("each asks as the bar would, and closes the sheet", async () => {
            const target = own({ actions: [approve] });
            const w = await openSheet({ message: target, isOwn: true });

            let closes = 0;
            for (const label of ["Reply in thread", "Quote", "Edit message", "Copy text", "Copy link to message", "Approve request", "Delete message"]) {
                if (!sheet()) {
                    await hold(w.element);
                    await nextTick();
                }
                sheetItem(label).click();
                await nextTick();
                closes += sheet() ? 0 : 1;
            }

            expect(w.emitted("openThread")).toEqual([[{ rootId: 42, messageId: null }]]);
            expect(w.emitted("messageAction")).toEqual([
                [{ kind: "quote", message: target }],
                [{ kind: "edit", message: target }],
                [{ kind: "copy", message: target }],
                [{ kind: "link", message: target }],
                [{ kind: "server", message: target, action: approve }],
                [{ kind: "delete", message: target }]
            ]);
            expect(closes).toBe(7);
        });

        // A tap's open puts focus on the reactions' row itself, so no reaction is ringed as if it
        // were already chosen; a keyboard's open, Enter on the message, starts on the first reaction.
        test("is a modal dialog named Message actions; a tap's open focuses the reactions' row, not a reaction", async () => {
            await openSheet({ message: message() });

            expect(sheet()?.getAttribute("role")).toBe("dialog");
            expect(sheet()?.getAttribute("aria-modal")).toBe("true");
            expect(sheet()?.getAttribute("aria-label")).toBe("Message actions");
            const row = sheet()?.querySelector("[data-testid='action-sheet-reactions']");
            expect(document.activeElement).toBe(row);
            expect(row?.getAttribute("role")).toBe("group");
            expect(row?.getAttribute("aria-label")).toBe("Quick reactions");
            expect(reactions()).not.toContain(document.activeElement);
            expect(reactions()[0].getAttribute("aria-label")).toBe("React with thumbs up");
        });

        test("a keyboard's open, Enter on the message, focuses the first reaction", async () => {
            const w = onPhone({ reactionHost: host(favorites), message: message() });
            root(w).focus();
            root(w).dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
            await nextTick();
            await nextTick();

            expect(sheet()).not.toBeNull();
            expect(document.activeElement).toBe(reactions()[0]);
        });

        test("Enter from inside the message, as on a link, opens no sheet", async () => {
            const w = onPhone({ reactionHost: host(favorites), message: message() });
            w.get(".chat-message-body").element.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
            await nextTick();

            expect(sheet()).toBeNull();
        });

        test("its reactions are 44px rounded squares, the surface's corner", () => {
            const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
            const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
            const rule = /\n\.chat-sheet-react button\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

            expect(rule).toMatch(/width:\s*44px/);
            expect(rule).toMatch(/height:\s*44px/);
            expect(rule).toMatch(/border-radius:\s*var\(--chat-r-surface\)/);
        });

        test("its Quote shows the quote mark, not the reply arrow", async () => {
            const w = await openSheet({ message: message() });
            const quote = sheetItem("Quote");
            const icon = w.findAllComponents(Icon).find(found => quote.contains(found.element));

            expect(icon?.props("name")).toBe("quote");
        });

        test("draws nothing while closed", async () => {
            onPhone({ message: message(), reactionHost: host(favorites) });
            await nextTick();

            expect(sheet()).toBeNull();
        });

        test("Escape closes it", async () => {
            await openSheet({ message: message() });

            sheet()?.dispatchEvent(new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true }));
            await nextTick();

            expect(sheet()).toBeNull();
        });

        test("a tap on the scrim closes it; a tap inside the sheet off its items does not", async () => {
            await openSheet({ message: message() });

            sheet()?.click();
            await nextTick();
            expect(sheet()).not.toBeNull();

            // the scrim takes the whole tap, the press and the click that ends it
            const scrim = document.querySelector<HTMLElement>("[data-testid='scrim']") as HTMLElement;
            scrim.dispatchEvent(new Event("pointerdown", { bubbles: true }));
            scrim.click();
            await nextTick();
            expect(sheet()).toBeNull();
        });

        test("Tab stays inside the sheet, from its last item back to its first reaction", async () => {
            await openSheet({ message: message() });
            // Report is the last item on another person's message
            sheetItem("Report").focus();

            document.activeElement?.dispatchEvent(new KeyboardEvent("keydown", { key: "Tab", bubbles: true, cancelable: true }));

            expect(document.activeElement).toBe(reactions()[0]);
        });

        // The phone has no hover bar, so the sheet carries the reactions: the church's first six
        // favorites, each a toggle of the reader's own, and a plus for the full picker.
        describe("its reactions", () => {
            const yourPray = { code: "pray", count: 2, mine: true, emoji: "🙏", image_url: null, label: "folded hands" };

            test("are the first six favorites, then a plus for the full picker", async () => {
                await openSheet({ message: message({ reactions: [yourPray] } as Partial<TimelineMessage>) });

                expect(reactions().map(b => b.textContent?.trim()).slice(0, 6)).toEqual(["👍", "❤️", "😂", "😮", "😢", "🙏"]);
                expect(reactions().map(b => b.getAttribute("aria-label"))).toEqual([
                    "React with thumbs up",
                    "React with red heart",
                    "React with face with tears of joy",
                    "React with face with open mouth",
                    "React with crying face",
                    "Remove your folded hands",
                    "More reactions"
                ]);
                expect(reactions().slice(0, 6).map(b => b.getAttribute("aria-pressed"))).toEqual(["false", "false", "false", "false", "false", "true"]);
            });

            test("a reaction asks to react to the message with it, and closes the sheet", async () => {
                const target = message();
                const w = await openSheet({ message: target });

                reactions()[1].click();
                await nextTick();

                expect(w.emitted("messageAction")).toEqual([[{ kind: "react", message: target, code: "heart" }]]);
                expect(sheet()).toBeNull();
            });

            // The sheet has already offered six quick reactions, so its plus skips the picker's quick tray.
            test("the plus asks for the full picker for the message, past the quick tray", async () => {
                const target = message();
                const w = await openSheet({ message: target });

                reactions()[6].click();
                await nextTick();

                const requests = (w.emitted("messageAction") ?? []).map(([request]) => request as { kind: string, message: TimelineMessage, opening?: unknown });
                expect(requests.map(request => [request.kind, request.message, request.opening])).toEqual([["openPicker", target, { startsOn: "full" }]]);
                expect(requests.some(request => request.kind === "react")).toBe(false);
            });
        });
    });
});

/** What the shell hands every row of the reactions: the favorites, the full list of who reacted, the picker's message. */
function host(favorites: unknown[], listReactors: jest.Mock = jest.fn(async () => null), pickerAnchor: HTMLElement | null = null): Record<string, unknown> {
    return { favorites, listReactors, pickerAnchorOf: () => pickerAnchor };
}

// The column holds which message its picker is open on; a row asks the host only about its own
// message, so opening the picker on one message touches no other row, and the dock a row lends
// the column's bar carries no anchor of its own. A row lends that dock whenever its message can be
// acted on, a phone's too, so a picker asked for from a phone's sheet has its column; only a
// pointer's row marks itself for the bar to follow.
describe("the column's bar and its picker", () => {
    function column(rows: TimelineMessage[], reactionHost: unknown, isPhone = false): { lent: Map<number, ActionBarDock>, wrapper: VueWrapper } {
        const lent = new Map<number, ActionBarDock>();
        const holder = defineComponent({
            components: { MessageRow },
            setup() {
                const bar = useActionBar(() => null);
                const offer = bar.offer;
                bar.offer = (messageId, dock): void => {
                    lent.set(messageId, dock);
                    offer(messageId, dock);
                };
                return { rows, reactionHost };
            },
            template: `<div><MessageRow v-for="row in rows" :key="row.id" :message="row" :reactionHost="reactionHost" /></div>`
        });
        return { lent, wrapper: mount(holder, inSession({ props: { personAliasGuid: me, isPhone } })) };
    }

    test("opening the picker on a message disables only that message's who-reacted card, and lends the bar no anchor", async () => {
        const anchor = document.createElement("button");
        const target = message({ reactions: [heart] });
        const other = message({ id: target.id + 1, reactions: [heart] });
        const reactionHost = { ...host([]), pickerAnchorOf: (messageId: number) => messageId === target.id ? anchor : null };

        const { lent, wrapper } = column([target, other], reactionHost);
        await nextTick();

        const reactions = wrapper.findAllComponents(MessageReactions);
        expect(reactions.map(r => r.props("isCardDisabled"))).toEqual([true, false]);
        expect(lent.get(target.id)?.props.value).not.toHaveProperty("pickerAnchor");
    });

    test("a phone's row lends the column its dock but does not mark itself for the pointer", async () => {
        const target = message();

        const { lent, wrapper } = column([target], host([]), true);
        await nextTick();

        expect(lent.has(target.id)).toBe(true);
        expect(wrapper.get("[data-testid='message-row']").attributes("data-hot-id")).toBeUndefined();
    });

    // A row's hover tint follows the column's one bar, not the pointer, so a box held open on one
    // message leaves the message under the pointer untinted: one message is "the one" at a time.
    test.each([false, true])("hovering another message while the bar is held on one tints only the one it is on (channel: %s)", async isChannel => {
        jest.useFakeTimers();
        try {
            const first = message();
            const second = message({ id: first.id + 1 });
            let bar: ReturnType<typeof useActionBar> | null = null;
            const holder = defineComponent({
                components: { MessageRow },
                setup() {
                    bar = useActionBar(() => null);
                    return { rows: [first, second], isChannel };
                },
                template: `<div><MessageRow v-for="row in rows" :key="row.id" :message="row" :isChannel="isChannel" /></div>`
            });
            const wrapper = mount(holder, inSession({ props: { personAliasGuid: me } }));
            await nextTick();
            const [rowA, rowB] = wrapper.findAll("[data-testid='message-row']").map(row => row.element as HTMLElement);
            const over = (target: Element): void => bar!.onPointerOver({ target, pointerType: "mouse" } as unknown as PointerEvent);

            over(rowA);
            jest.advanceTimersByTime(1000);
            await nextTick();
            expect(rowA.classList.contains("is-hot")).toBe(true);
            expect(rowB.classList.contains("is-hot")).toBe(false);

            bar!.onHoldChange(true);
            over(rowB);
            jest.advanceTimersByTime(1000);
            await nextTick();
            expect(rowA.classList.contains("is-hot")).toBe(true);
            expect(rowB.classList.contains("is-hot")).toBe(false);

            const style = (file: string): string => {
                const source = readFileSync(join(__dirname, `../../../../../src/Communication/Chat/ChatShell/components/${file}`), "utf8");
                return source.slice(source.indexOf("<style"), source.indexOf("</style>"));
            };
            expect(style("messageRow.partial.obs")).toMatch(/\.chat-msg\.is-community\.is-hot,/);
            expect(style("messageRow.partial.obs")).not.toMatch(/\.chat-msg\.is-community:hover/);
            expect(style("messageRowBubble.partial.obs")).toMatch(/\.chat-msg\.is-hot \.chat-bubble/);
            expect(style("messageRowBubble.partial.obs")).not.toMatch(/\.chat-msg:hover \.chat-bubble/);
            // A channel's gutter time shows on the row the tint is on, by the same rule.
            expect(style("messageRowCommunity.partial.obs")).toMatch(/\.chat-msg\.is-hot \.chat-cm-gutter-time/);
            expect(style("messageRowCommunity.partial.obs")).not.toMatch(/\.chat-msg:hover \.chat-cm-gutter-time/);
            wrapper.unmount();
        }
        finally {
            jest.useRealTimers();
        }
    });

    // A column can hold hundreds of rows and the bar moves on every pointer pass, so a move may
    // wake only the row it leaves and the row it reaches; a row reading the bar's dock would redraw
    // every row of the column on each move.
    test("the bar moving from one message to the next redraws those two rows and no other", async () => {
        jest.useFakeTimers();
        try {
            const first = message();
            const rows = [first, ...[1, 2, 3].map(step => message({ id: first.id + step }))];
            let bar: ReturnType<typeof useActionBar> | null = null;
            const redrawn: number[] = [];
            const holder = defineComponent({
                components: { MessageRow },
                setup() {
                    bar = useActionBar(() => null);
                    return { rows };
                },
                template: `<div><MessageRow v-for="row in rows" :key="row.id" :message="row" /></div>`
            });
            const counting = {
                updated(this: { $el: unknown, $props: { message?: TimelineMessage } }): void {
                    if (this.$el instanceof HTMLElement && this.$el.dataset.testid === "message-row" && this.$props.message) {
                        redrawn.push(this.$props.message.id);
                    }
                }
            };
            const wrapper = mount(holder, inSession({ props: { personAliasGuid: me }, global: { mixins: [counting] } }));
            await nextTick();
            const [rowA, rowB] = wrapper.findAll("[data-testid='message-row']").map(row => row.element as HTMLElement);
            const over = (target: Element): void => bar!.onPointerOver({ target, pointerType: "mouse" } as unknown as PointerEvent);

            over(rowA);
            jest.advanceTimersByTime(1000);
            await nextTick();
            expect(rowA.classList.contains("is-hot")).toBe(true);

            redrawn.length = 0;
            over(rowB);
            jest.advanceTimersByTime(1000);
            await nextTick();

            expect(rowB.classList.contains("is-hot")).toBe(true);
            expect(rowA.classList.contains("is-hot")).toBe(false);
            expect([...new Set(redrawn)].sort()).toEqual([rows[0].id, rows[1].id].sort());
            wrapper.unmount();
        }
        finally {
            jest.useRealTimers();
        }
    });

    // Changed by decision: the column's messages are one Tab stop, which the feed holds and Up and
    // Down move along, other people's messages included, so the row no longer makes itself a stop
    // for its own message. Drawn alone, with no column's list, every row is focusable but no stop;
    // the feed's cells hold the list.
    test.each([false, true])("a row drawn with no column's list is focusable but no Tab stop, the person's own too (channel: %s)", isChannel => {
        expect(root(draw({ message: ownConfirmed(), isOwn: true, isChannel })).getAttribute("tabindex")).toBe("-1");
        expect(root(draw({ message: message(), isChannel })).getAttribute("tabindex")).toBe("-1");
        expect(root(draw({ message: ownConfirmed(), isOwn: true, isChannel, isPhone: true })).getAttribute("tabindex")).toBe("-1");
    });

    test("a message that cannot be acted on lends no dock, on a phone or a pointer screen", async () => {
        const gone = message({ deleted_at: nineOhTwo, body: null });

        const wide = column([gone], host([]));
        const phone = column([gone], host([]), true);
        await nextTick();

        expect(wide.lent.size).toBe(0);
        expect(phone.lent.size).toBe(0);
    });
});

const heart = { code: "heart", count: 3, mine: true, emoji: "❤️", image_url: null, label: "red heart" };

// The reactions row under a message, in both looks: the chips the message carries, a press asking
// the shell to toggle the reader's reaction, and who reacted behind each chip's card.
describe("the reactions row", () => {
    test.each([["a direct message", false], ["a channel", true]] as const)("draws the message's chips in %s, and a press asks to react", async (_kind, isChannel) => {
        const target = message({ reactions: [heart] } as Partial<TimelineMessage>);
        const w = draw({ message: target, isChannel, reactionHost: host([]) });

        const chip = w.get("[data-testid='reaction-chip']");
        expect(chip.attributes("aria-label")).toBe("red heart, 3, including you. Remove yours");

        await chip.trigger("click");
        expect(w.emitted("messageAction")).toEqual([[{ kind: "react", message: target, code: "heart" }]]);
    });

    // The add chip is what the person pressed and is looking at, so the message box's tray stands
    // at it, and focus comes back to it; the box keeps to the message should the chip go.
    test.each([["a direct message", false], ["a channel", true]] as const)("its add chip asks for the picker placed at the add chip in %s, focus coming back to it", async (_kind, isChannel) => {
        const w = draw({ message: message({ reactions: [heart] } as Partial<TimelineMessage>), isChannel, reactionHost: host([]) });

        await w.get("[data-testid='reaction-add']").trigger("click");

        const [request] = (w.emitted("messageAction") ?? [])[0] as [{ kind: string, anchor: HTMLElement, opener?: HTMLElement, opening?: unknown }];
        expect(request.kind).toBe("openPicker");
        expect(request.anchor).toBe(w.get("[data-testid='reaction-add']").element);
        expect(request.opener).toBe(w.get("[data-testid='reaction-add']").element);
        expect(request.opening).toBeUndefined();
    });

    test("tucks into the bubble, which grows its foot to make room", () => {
        const w = draw({ message: message({ reactions: [heart] } as Partial<TimelineMessage>), reactionHost: host([]) });

        expect(root(w).classList.contains("has-reactions")).toBe(true);
    });

    // The chips sit exactly half over the bubble's lower edge for their real height, on the
    // bubble's side, seated by the bubble's own rule on the chips' single root; the bubble grows
    // only its foot, by the half the chips cover plus the 4px the words keep clear of them, never
    // its width. The thread pill beside them is no taller, so the row is the chips' height and its
    // middle is theirs. Under a message's files there is no bubble edge to sit on, so the chips
    // stand 4px under the files.
    test("sits exactly half over the bubble's lower edge, or 4px under the files", () => {
        const styleOf = (file: string): string => {
            const source = readFileSync(join(__dirname, `../../../../../src/Communication/Chat/ChatShell/components/${file}`), "utf8");
            return source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        };
        const style = styleOf("messageRowBubble.partial.obs");
        const ruleOf = (selector: string, sheet = style): string => {
            // The selector alone or as one of a list the rule is written for.
            const at = sheet.search(new RegExp("(^|\\n|,\\s*)" + selector.replace(/[.()[\]:*+,]/g, "\\$&").replace(/\s+/g, "\\s+") + "\\s*[,{]"));
            return at < 0 ? "" : sheet.slice(sheet.indexOf("{", at) + 1, sheet.indexOf("}", at));
        };
        const heightOf = (rule: string): number => Number(/(?:^|[;\s])height:\s*(\d+)px/.exec(rule)?.[1] ?? NaN);
        const chip = heightOf(ruleOf(".chat-rx", styleOf("messageReactions.partial.obs")));
        const pill = heightOf(ruleOf(".chat-tsum", styleOf("threadSummary.partial.obs")));

        expect(chip).toBeGreaterThan(0);
        expect(pill).toBeLessThanOrEqual(chip);
        expect(ruleOf(".chat-reacts")).toMatch(new RegExp(`margin-top:\\s*-${chip / 2}px`));
        expect(ruleOf(".chat-reacts")).not.toMatch(/:deep/);
        expect(ruleOf(".has-thread.is-conversational:not(.has-files) .chat-bubble:not(.is-jumbo), .has-reactions.is-conversational:not(.has-files) .chat-bubble:not(.is-jumbo)")).toMatch(new RegExp(`padding-bottom:\\s*${chip / 2 + 4}px`));
        expect(ruleOf(".has-files .chat-reacts")).toMatch(/margin-top:\s*4px/);
    });

    test("draws nothing for a message with no reactions and no thread", () => {
        const w = draw({ message: message(), reactionHost: host([]) });

        expect(w.find("[data-testid='message-reactions']").exists()).toBe(false);
        expect(root(w).classList.contains("has-reactions")).toBe(false);
    });

    test("is drawn but not pressable for a person previewing the room", () => {
        const w = draw({ message: message({ reactions: [heart] } as Partial<TimelineMessage>), isPreviewing: true, reactionHost: host([]) });

        expect(w.get("[data-testid='reaction-chip']").attributes("aria-disabled")).toBe("true");
    });

    test("asks the shell for the full list of who reacted to this message", async () => {
        const page = { reactors: [], has_more: false };
        const listReactors = jest.fn(async () => page);
        const w = draw({ message: message({ reactions: [heart] } as Partial<TimelineMessage>), reactionHost: host([], listReactors) });
        const list = (w.findComponent({ name: "messageReactions.partial" }).props() as { listReactors: (code: string | null, after: unknown) => Promise<unknown> }).listReactors;

        await expect(list("heart", null)).resolves.toBe(page);
        expect(listReactors).toHaveBeenCalledWith(42, "heart", null);
    });

    test("names the reader for the chips' cards, and keeps the cards away while the picker is open", () => {
        const w = draw({
            message: message({ reactions: [heart] } as Partial<TimelineMessage>),
            personAliasGuid: "a0000001-0000-4000-8000-000000000000",
            personName: "Jordan Ellis",
            personPhotoUrl: "https://rock.example.org/jordan.jpg",
            reactionHost: host([], undefined, document.createElement("div"))
        });
        const props = w.findComponent({ name: "messageReactions.partial" }).props() as { reader: unknown, isCardDisabled: boolean };

        expect(props.reader).toEqual({ personAliasGuid: "a0000001-0000-4000-8000-000000000000", name: "Jordan Ellis", photoUrl: "https://rock.example.org/jordan.jpg" });
        expect(props.isCardDisabled).toBe(true);
    });

    // The page adds a message's first reaction in place, so the row must already hold its
    // reactions part to see the reader's chip arrive, rather than mount with it as a page draws one.
    test.each([["a direct message", false], ["a channel", true]] as const)("pops the reader's first reaction on a message in %s", async (_kind, isChannel) => {
        const motion = createMessageMotion();
        const target = reactive(message({ reactions: [] } as Partial<TimelineMessage>));
        const w = draw({ message: target, isChannel, reactionHost: host([]) }, motion);

        motion.reacted(target, heart.code, "pop");
        target.reactions!.push({ ...heart, count: 1 });
        await nextTick();
        await nextTick();

        expect(w.get("[data-testid='reaction-chip']").classes()).toContain("is-popping");
    });

    // A chip a page brings is drawn as it is: only the reader's reaction landing while the row is on
    // screen, as the reactions record it, pops.
    test.each([["a direct message", false], ["a channel", true]] as const)("does not pop the reader's chip a copy only states in %s", async (_kind, isChannel) => {
        const target = reactive(message({ reactions: [] } as Partial<TimelineMessage>));
        const w = draw({ message: target, isChannel, reactionHost: host([]) }, createMessageMotion());

        target.reactions!.push({ ...heart, count: 1 });
        await nextTick();
        await nextTick();

        expect(w.get("[data-testid='reaction-chip']").classes()).not.toContain("is-popping");
    });
});

// A message's author, by name or face, and a person's chip in its body each open that person's
// profile card: the row asks for it as one more message action, naming the person, the element
// the card opens from and where it stands: under the row for the author, at the chip for a chip.
// The room's @all chip names no one, so it opens nothing.
describe("the profile card's openers", () => {
    type PersonRequest = { kind: string, personAliasGuid: string, anchor: HTMLElement, place: string };

    function personRequests(wrapper: VueWrapper): PersonRequest[] {
        return ((wrapper.emitted("messageAction") ?? []) as Array<[PersonRequest]>).map(([request]) => request).filter(request => request.kind === "person");
    }

    test("in Community, the head's name and face are buttons asking for the author's card", async () => {
        const wrapper = draw({ message: message(), isChannel: true, position: "first" });

        const name = wrapper.get("[data-testid='sender-name']");
        expect(name.element.tagName).toBe("BUTTON");
        expect(name.text()).toBe("Anna Reyes");
        await name.trigger("click");

        const face = wrapper.get("[data-testid='sender-avatar']");
        expect(face.element.tagName).toBe("BUTTON");
        expect(face.attributes("aria-label")).toBe("Anna Reyes");
        expect(face.findComponent(Avatar).exists()).toBe(true);
        await face.trigger("click");

        const requests = personRequests(wrapper);
        expect(requests.map(r => r.personAliasGuid)).toEqual([anna, anna]);
        expect(requests[0].anchor).toBe(name.element);
        expect(requests[1].anchor).toBe(face.element);
        expect(requests.map(r => r.place)).toEqual(["row", "row"]);

        // a row still sending is not stored yet, so it names no one to open
        const sending = mount(MessageRow, inSession({
            props: { personAliasGuid: me, pending: pendingRow(), isOwn: true, isChannel: true, position: "single", personName: "Jordan Lee" }
        }));
        expect(sending.get("[data-testid='sender-name']").element.tagName).not.toBe("BUTTON");
        expect(sending.find("[data-testid='sender-avatar']").exists()).toBe(false);
    });

    test("in Conversational, the name over a group and the face at its end are the openers", async () => {
        const first = draw({ message: message(), position: "first" });
        const name = first.get("[data-testid='sender-name']");
        expect(name.element.tagName).toBe("BUTTON");
        await name.trigger("click");
        expect(personRequests(first).map(r => r.personAliasGuid)).toEqual([anna]);

        const last = draw({ message: message(), position: "last", isDirectMessage: true });
        const face = last.get("[data-testid='sender-avatar']");
        expect(face.attributes("aria-label")).toBe("Anna Reyes");
        await face.trigger("click");
        expect(personRequests(last).map(r => r.personAliasGuid)).toEqual([anna]);
    });

    test("a tap on the author on a phone asks for the card and never opens the action sheet", async () => {
        const wrapper = mount(MessageRow, inSession({ props: { personAliasGuid: me, message: message(), isChannel: true, position: "first", isPhone: true }, attachTo: document.body }));

        await wrapper.get("[data-testid='sender-name']").trigger("click");

        expect(personRequests(wrapper)).toHaveLength(1);
        expect(document.querySelector("[data-testid='sheet']")).toBeNull();
        wrapper.unmount();
        document.body.innerHTML = "";
    });

    test("a person's chip in the body is a button asking for that person's card; the @all chip is not", async () => {
        const wrapper = draw({
            message: message({ body: "x", pieces: [mentionLee, { type: "text", text: " and " }, mentionAll] }),
            isChannel: true,
            position: "first"
        });

        const [lee, all] = wrapper.findAll("[data-testid='piece-mention']");
        expect(lee.element.tagName).toBe("BUTTON");
        expect(all.element.tagName).not.toBe("BUTTON");
        await lee.trigger("click");
        await all.trigger("click");

        const requests = personRequests(wrapper);
        expect(requests.map(r => r.personAliasGuid)).toEqual([mentionLee.person_alias_guid]);
        expect(requests[0].anchor).toBe(lee.element);
        expect(requests[0].place).toBe("opener");
    });
});

describe("the Leader pill", () => {
    test("a channel's row marks a sender who leads the room, beside the name, in the one pill recipe", () => {
        const w = draw({ message: message({ sender_is_leader: true }), isChannel: true, position: "first" });

        const pill = w.get("[data-testid='message-head'] [data-testid='leader-pill']");
        expect(pill.text()).toBe("Leader");
        expect(pill.classes()).toEqual(expect.arrayContaining(["chat-badge", "is-tag"]));
        expect(pill.element.previousElementSibling?.getAttribute("data-testid")).toBe("sender-name");
    });

    test("a block card from a leader in a channel carries the pill too", () => {
        const blocks = [{ type: "text", text: "Sign up", fallback: { type: "text", text: "Sign up" } }] as unknown as TimelineMessage["blocks"];
        const w = draw({ message: message({ sender_is_leader: true, blocks }), isChannel: true });

        expect(w.get("[data-testid='message-head'] [data-testid='leader-pill']").text()).toBe("Leader");
    });

    test("a sender who does not lead the room, or a message that does not say, draws none", () => {
        expect(draw({ message: message({ sender_is_leader: false }), isChannel: true }).find("[data-testid='leader-pill']").exists()).toBe(false);
        expect(draw({ message: message(), isChannel: true }).find("[data-testid='leader-pill']").exists()).toBe(false);
    });

    test("a sender who is not listed draws none, even one who leads the room", () => {
        const w = draw({ message: message({ sender_is_leader: true, sender_listed: false }), isChannel: true, position: "first" });

        expect(w.find("[data-testid='leader-pill']").exists()).toBe(false);
    });

    test("a direct message never draws it, in its bubbles or its card", () => {
        const blocks = [{ type: "text", text: "Sign up", fallback: { type: "text", text: "Sign up" } }] as unknown as TimelineMessage["blocks"];

        expect(draw({ message: message({ sender_is_leader: true }), isChannel: false }).find("[data-testid='leader-pill']").exists()).toBe(false);
        expect(draw({ message: message({ sender_is_leader: true, blocks }), isChannel: false }).find("[data-testid='leader-pill']").exists()).toBe(false);
    });

    test("a system line never draws it", () => {
        const w = draw({ message: message({ sender_is_leader: true, message_type: "system", body: "Tom Hale joined." }), isChannel: true });

        expect(w.find("[data-testid='leader-pill']").exists()).toBe(false);
    });

    test("a pending send by a leader of the channel carries the pill from its first frame", () => {
        const w = draw({ pending: pendingRow(), isOwn: true, isChannel: true, position: "first", isPersonLeader: true });

        expect(w.get("[data-testid='message-head'] [data-testid='leader-pill']").text()).toBe("Leader");
    });

    test("the reader's own message reads the reader's own fact, whatever its copy says", () => {
        // A room that hides its roster sends its live copy saying no for everyone, its leader too.
        const kept = draw({ message: ownConfirmed({ sender_is_leader: false }), isOwn: true, isChannel: true, position: "first", isPersonLeader: true });
        expect(kept.find("[data-testid='leader-pill']").exists()).toBe(true);

        const dropped = draw({ message: ownConfirmed({ sender_is_leader: true }), isOwn: true, isChannel: true, position: "first", isPersonLeader: false });
        expect(dropped.find("[data-testid='leader-pill']").exists()).toBe(false);
    });

    test("another person's message reads its own fact, never the reader's", () => {
        const w = draw({ message: message({ sender_is_leader: false }), isChannel: true, position: "first", isPersonLeader: true });

        expect(w.find("[data-testid='leader-pill']").exists()).toBe(false);
    });

    test("the reader's own message in a direct message draws none, however they lead elsewhere", () => {
        const w = draw({ message: ownConfirmed(), isOwn: true, isChannel: false, position: "first", isPersonLeader: true });

        expect(w.find("[data-testid='leader-pill']").exists()).toBe(false);
    });

    test("a continuation row has no head and so no pill", () => {
        const w = draw({ message: message({ sender_is_leader: true }), isChannel: true, position: "middle" });

        expect(w.find("[data-testid='leader-pill']").exists()).toBe(false);
    });
});

// A bot posts under its own name and face, so its rows say what it is where Leader sits, in the same pill.
// A page that draws chat's rows with a line of its own under each, as the Chat Bots page's quiet line.
describe("the row's foot", () => {
    test("draws its owner's foot in a channel row's text column, under the words", () => {
        const w = mount(MessageRow, inSession({
            props: { personAliasGuid: me, message: message(), isChannel: true, position: "first" },
            slots: { foot: "<div data-testid='row-foot'>Posted by Ted Decker</div>" }
        }));

        const foot = w.get(".chat-cm-main [data-testid='row-foot']");
        expect(foot.text()).toBe("Posted by Ted Decker");
        expect(foot.element.compareDocumentPosition(w.get(".chat-cm-text").element) & Node.DOCUMENT_POSITION_PRECEDING).toBeTruthy();
    });

    test("draws nothing there when given nothing", () => {
        expect(draw({ message: message(), isChannel: true }).find("[data-testid='row-foot']").exists()).toBe(false);
    });
});

describe("the Bot tag", () => {
    test("a bot's message in a channel says Bot beside the name, in the one pill recipe, and is read aloud", () => {
        const w = draw({ message: message({ sender_is_bot: true }), isChannel: true, position: "first" });

        const pill = w.get("[data-testid='message-head'] [data-testid='bot-pill']");
        expect(pill.text()).toBe("Bot");
        expect(pill.classes()).toEqual(expect.arrayContaining(["chat-badge", "is-tag"]));
        expect(pill.element.previousElementSibling?.getAttribute("data-testid")).toBe("sender-name");
        expect(pill.attributes("aria-hidden")).toBeUndefined();
    });

    test("a bot's block card carries it too", () => {
        const blocks = [{ type: "text", text: "Sign up", fallback: { type: "text", text: "Sign up" } }] as unknown as TimelineMessage["blocks"];
        const w = draw({ message: message({ sender_is_bot: true, blocks }), isChannel: true });

        expect(w.get("[data-testid='message-head'] [data-testid='bot-pill']").text()).toBe("Bot");
    });

    test("a person's message, or one that does not say, draws none", () => {
        expect(draw({ message: message({ sender_is_bot: false }), isChannel: true }).find("[data-testid='bot-pill']").exists()).toBe(false);
        expect(draw({ message: message(), isChannel: true }).find("[data-testid='bot-pill']").exists()).toBe(false);
    });

    test("a continuation row has no head and so no tag", () => {
        const w = draw({ message: message({ sender_is_bot: true }), isChannel: true, position: "middle" });

        expect(w.find("[data-testid='bot-pill']").exists()).toBe(false);
    });
});

describe("the author's face, with no quote connector to paint over", () => {
    test("the face takes no stacking position, since nothing is drawn under it any more", () => {
        const style = rowStyles();

        expect(style).toMatch(/\.chat-cm-av\s*\{/);
        expect(style).not.toMatch(/\.chat-cm-av\s*\{[^}]*position:/);
    });
});

// A message's files are drawn under its text in both looks; a message of files alone draws no
// empty bubble, and a message whose text is withheld shows none of its files.
describe("a message's files", () => {
    const photo = { id: "d0000000-0000-4000-8000-000000000001", key: "t/d0000000-0000-4000-8000-000000000001", kind: "image" as const, name: "p.jpg", size: 900, type: "image/jpeg", width: 400, height: 300 };

    test.each([false, true])("files alone draw the files and no empty text (Community: %s)", isChannel => {
        const wrapper = draw({ message: message({ body: null, attachments: [photo] }), isChannel });

        expect(wrapper.find("[data-testid='attachment-grid']").exists()).toBe(true);
        expect(wrapper.find(".chat-bubble").exists()).toBe(false);
        expect(wrapper.find(".chat-cm-text").exists()).toBe(isChannel);
    });

    test("text and files draw both, the files after the text", () => {
        const wrapper = draw({ message: message({ attachments: [photo] }) });

        expect(wrapper.find(".chat-bubble").text()).toContain("Morning all");
        expect(wrapper.find("[data-testid='attachment-grid']").exists()).toBe(true);
    });

    test("a deleted or hidden message draws none of its files", () => {
        expect(draw({ message: message({ body: null, attachments: [photo], deleted_at: nineOhTwo }) }).find("[data-testid='attachment-grid']").exists()).toBe(false);
        expect(draw({ message: message({ body: null, attachments: [photo], visibility: "hidden", visibility_notice: "Hidden." }) }).find("[data-testid='attachment-grid']").exists()).toBe(false);
    });

    test("a send still going draws its files from what was picked", () => {
        const wrapper = draw({ pending: pendingRow({ body: "", attachments: [photo] }), isOwn: true, isSendingSlow: true });

        expect(wrapper.find("[data-testid='attachment-grid']").exists()).toBe(true);
        expect(wrapper.find(".chat-bubble").exists()).toBe(false);
        expect(wrapper.get("[data-testid='message-state']").text()).toBe("Sending…");
    });

    // A text bubble is as wide as its words: the bubble and its files stand in one column, each its
    // own width, the files under the words on the sender's side and the time under the files.
    describe("in a bubble", () => {
        const bubbleStyle = (): string => {
            const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRowBubble.partial.obs"), "utf8");
            return source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        };
        const ruleOf = (style: string, selector: string): string => {
            const at = style.search(new RegExp("(^|\\n)" + selector.replace(/[.()[\]:*+]/g, "\\$&") + "\\s*\\{"));
            return at < 0 ? "" : style.slice(style.indexOf("{", at) + 1, style.indexOf("}", at));
        };

        test("the bubble's width ignores the files: they stack in a column, each its own width", () => {
            const anchor = ruleOf(bubbleStyle(), ".chat-bub-anchor");

            expect(anchor).toMatch(/flex-direction:\s*column/);
            expect(anchor).toMatch(/align-items:\s*flex-start/);
            expect(ruleOf(bubbleStyle(), ".is-own .chat-bub-anchor")).toMatch(/align-items:\s*flex-end/);
        });

        test("the files follow the bubble, and the time follows the files", () => {
            const wrapper = draw({ message: message({ attachments: [photo] }) });
            const bubble = wrapper.get(".chat-bubble").element;
            const files = wrapper.get(".chat-msg-files").element;
            const time = wrapper.get("[data-testid='message-meta']").element;

            expect(bubble.parentElement).toBe(files.parentElement);
            expect(bubble.compareDocumentPosition(files) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
            expect(files.compareDocumentPosition(time) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
            expect(ruleOf(bubbleStyle(), ".chat-bubble + .chat-msg-files")).toMatch(/margin-top:\s*4px/);
        });

        test("a message with files says so, and stands 12px before the next message of its run", () => {
            expect(root(draw({ message: message({ attachments: [photo] }) })).classList.contains("has-files")).toBe(true);
            expect(root(draw({ message: message() })).classList.contains("has-files")).toBe(false);
            expect(root(draw({ message: message({ body: null, attachments: [photo], deleted_at: nineOhTwo }) })).classList.contains("has-files")).toBe(false);

            const rowSource = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
            const next = ruleOf(rowSource.slice(rowSource.indexOf("<style"), rowSource.indexOf("</style>")), ".chat-msg.is-conversational.has-files + .chat-msg");
            expect(next).toMatch(/margin-top:\s*calc\(12px - var\(--chat-grp-gap, 0px\)\)/);
        });

        // An own photo with no words is reached by the column's keys like any message, and a focus
        // rings what the person reads: with no bubble that is the files, ringed as a bubble is, on their corners.
        test("an own message of files alone rings its files when focused, as a bubble is ringed", () => {
            const alone = draw({ message: ownConfirmed({ body: null, attachments: [photo] }), isOwn: true });
            const worded = draw({ message: ownConfirmed({ attachments: [photo] }), isOwn: true });

            expect(alone.get(".chat-bub-anchor").classes()).toContain("is-files-only");
            expect(worded.get(".chat-bub-anchor").classes()).not.toContain("is-files-only");

            // Every rule, by each selector in its list; comments out, so a rule's list is its own.
            const style = bubbleStyle().replace(/\/\*[\s\S]*?\*\//g, "");
            const rulesNaming = (selector: string): string[] => [...style.matchAll(/([^{};]+)\{([^{}]*)\}/g)]
                .filter(m => m[1].split(",").map(s => s.trim()).includes(selector))
                .map(m => m[2]);
            const ringed = (selector: string): boolean => rulesNaming(selector)
                .some(body => /outline:\s*var\(--chat-focus-ring\)/.test(body) && /outline-offset:\s*2px/.test(body));

            expect(ringed(".chat-msg.is-conversational:focus-visible .chat-bub-anchor.is-files-only")).toBe(true);
            expect(ringed(".chat-msg.is-conversational:focus .chat-bub-anchor.is-files-only")).toBe(true);
            expect(rulesNaming(".chat-msg.is-conversational:focus:not(:focus-visible) .chat-bub-anchor.is-files-only")
                .some(body => /outline:\s*none/.test(body))).toBe(true);
            expect(ruleOf(style, ".chat-bub-anchor.is-files-only")).toMatch(/border-radius:\s*var\(--chat-r-surface\)/);
            // The 4px that keeps files off a bubble sits between the two only: with no bubble the
            // ring stands the same distance from the photo on every side.
            expect(ruleOf(style, ".chat-msg-files")).not.toMatch(/margin-top/);
            expect(ruleOf(style, ".chat-bubble + .chat-msg-files")).toMatch(/margin-top:\s*4px/);
        });
    });
});

// Each failed send is its own to mend: the Not sent marker is the one thing to press on the row,
// and opens Try again and Delete for that message alone, so one failure among several is dealt
// with where it stands. A send refused for good offers Delete alone, as the strip does. The strip
// over the composer keeps acting on all of a place's failures.
describe("a failed send's own choices", () => {
    const refusal = { code: "authz.no_mention_all_right", severity: "permission" as const, text: "You can't mention everyone in this channel." };
    const failed = (extra: Partial<PendingMessage> = {}): PendingMessage => pendingRow({ status: "failed", errorCode: "rpc.transport", ...extra });

    function drawAttached(props: RowProps): VueWrapper {
        return mount(MessageRow, inSession({ props: { personAliasGuid: me, ...props }, attachTo: document.body }));
    }

    async function press(wrapper: VueWrapper): Promise<void> {
        await wrapper.get("[data-testid='message-failed-actions']").trigger("click");
        await nextTick();
    }

    const labels = (wrapper: VueWrapper): string[] => wrapper.findAll("[role='menuitem']").map(item => item.text());

    test.each([["a direct message", false], ["a channel", true]] as const)("the Not sent marker is a button on a failed row in %s, and on no other row", (_kind, isChannel) => {
        const wrapper = draw({ pending: failed(), isOwn: true, isChannel, position: "single" });
        const marker = wrapper.get("[data-testid='message-failed-actions']");

        expect(marker.element.tagName).toBe("BUTTON");
        expect(marker.text()).toContain("Not sent");
        expect(marker.attributes("aria-haspopup")).toBe("menu");

        expect(draw({ pending: pendingRow(), isOwn: true, isChannel }).find("[data-testid='message-failed-actions']").exists()).toBe(false);
        expect(draw({ message: ownConfirmed(), isOwn: true, isChannel }).find("[data-testid='message-failed-actions']").exists()).toBe(false);
        expect(draw({ message: message(), isChannel }).find("[data-testid='message-failed-actions']").exists()).toBe(false);
    });

    test.each([["a direct message", false], ["a channel", true]] as const)("pressing it offers Try again and Delete for this message in %s", async (_kind, isChannel) => {
        const wrapper = draw({ pending: failed(), isOwn: true, isChannel, position: "single" });

        expect(wrapper.find("[role='menu']").exists()).toBe(false);
        await press(wrapper);

        expect(labels(wrapper)).toEqual(["Try again", "Delete"]);
    });

    test("Try again asks the owner to send this one message, by its key", async () => {
        const wrapper = draw({ pending: failed({ localId: "b" }), isOwn: true, position: "single" });

        await press(wrapper);
        await wrapper.findAll("[role='menuitem']")[0].trigger("click");

        expect(wrapper.emitted("retry")).toEqual([[["b"]]]);
        expect(wrapper.emitted("discard")).toBeUndefined();
        expect(wrapper.find("[role='menu']").exists()).toBe(false);
    });

    test("Delete asks the owner to drop this one message, by its key", async () => {
        const wrapper = draw({ pending: failed({ localId: "b" }), isOwn: true, isChannel: true, position: "single" });

        await press(wrapper);
        await wrapper.findAll("[role='menuitem']")[1].trigger("click");

        expect(wrapper.emitted("discard")).toEqual([["b"]]);
        expect(wrapper.emitted("retry")).toBeUndefined();
    });

    test("a send refused for good offers Delete alone", async () => {
        const wrapper = draw({ pending: failed({ errorCode: refusal.code, refusal, reason: { alone: refusal.text, besideRetry: refusal.text, canRetry: false } }), isOwn: true, position: "single" });

        await press(wrapper);

        expect(labels(wrapper)).toEqual(["Delete"]);
    });

    test("Enter on the marker opens the choices and Escape closes them, with focus back on the marker", async () => {
        const wrapper = drawAttached({ pending: failed(), isOwn: true, position: "single" });
        const marker = wrapper.get("[data-testid='message-failed-actions']");

        (marker.element as HTMLElement).focus();
        // a native button turns Enter into a click, which jsdom does not, so the press is both
        await marker.trigger("keydown", { key: "Enter" });
        await marker.trigger("click");
        await nextTick();
        expect(wrapper.find("[role='menu']").exists()).toBe(true);
        expect(document.activeElement?.textContent?.trim()).toBe("Try again");

        await wrapper.get("[role='menu']").trigger("keydown", { key: "Escape" });
        await nextTick();

        expect(wrapper.find("[role='menu']").exists()).toBe(false);
        expect(document.activeElement).toBe(marker.element);
        wrapper.unmount();
    });

    test("the marker keeps its reason for a screen reader and a hover, now on the control that names it", () => {
        const reason = "You're offline. Try again when you're back.";
        const wrapper = draw({ pending: failed({ reason: { alone: reason, besideRetry: "You're offline.", canRetry: true } }), isOwn: true, isChannel: true, position: "single" });
        const button = wrapper.get("[data-testid='message-failed-actions']").element;

        expect(wrapper.element.querySelector(`#${button.getAttribute("aria-describedby")}`)?.textContent).toBe(reason);
        expect(wrapper.element.querySelector(".chat-cm-state[title], .chat-meta[title]")).toBeNull();
    });
});

// The row clears its one-off motion classes when the keyframes it started finish. The keyframes
// are global (chat.css), so the row keys on their plain names; a renamed keyframe would leave a
// class stuck and the next edit would replay nothing.
describe("a row's one-off motion", () => {
    function animationEnd(wrapper: VueWrapper, animationName: string): void {
        const event = new Event("animationend", { bubbles: true });
        Object.defineProperty(event, "animationName", { value: animationName });
        root(wrapper).dispatchEvent(event);
    }

    /** The row on screen, then an edit applied to its message as the stores apply one live. */
    async function edited(isChannel = false): Promise<VueWrapper> {
        const motion = createMessageMotion();
        const wrapper = draw({ message: message(), isChannel, position: "single" }, motion);
        const now = message({ edited_at: nineOhTwo });
        motion.changed(now, "message.edited");
        await wrapper.setProps({ message: now });
        return wrapper;
    }

    test.each([["a direct message", false], ["a channel", true]] as const)("an edit crossfades and slides in Edited, and each keyframe's end clears its own class in %s", async (_kind, isChannel) => {
        const wrapper = await edited(isChannel);
        expect(wrapper.findAll(".is-crossfading").length).toBeGreaterThan(0);
        expect(wrapper.findAll(".is-swapping").length).toBeGreaterThan(0);

        animationEnd(wrapper, "chat-crossfade");
        await nextTick();
        expect(wrapper.findAll(".is-crossfading").length).toBe(0);
        expect(wrapper.findAll(".is-swapping").length).toBeGreaterThan(0);

        animationEnd(wrapper, "chat-meta-in");
        await nextTick();
        expect(wrapper.findAll(".is-swapping").length).toBe(0);
    });

    test("an unrelated animation's end clears nothing", async () => {
        const wrapper = await edited();

        animationEnd(wrapper, "chat-flash-fade");
        await nextTick();

        expect(wrapper.findAll(".is-crossfading").length).toBeGreaterThan(0);
        expect(wrapper.findAll(".is-swapping").length).toBeGreaterThan(0);
    });

    // A mention of the reader heard arriving live greets them once with the jump's flash, shorter;
    // one loaded with a page, or one that does not name them, arrives quietly.
    describe("a mention arriving live", () => {
        const naming = (): TimelineMessage => message({ body: `hi <@${me}>`, pieces: [{ type: "text", text: "hi " }, mentionMe] });

        test("flashes once as it is drawn in a channel, and not again on a re-render", async () => {
            const motion = createMessageMotion();
            motion.arrived(naming(), "conversation");
            const wrapper = draw({ message: naming(), isChannel: true, position: "single" }, motion);
            expect(root(wrapper).classList.contains("is-greeting")).toBe(true);

            animationEnd(wrapper, "chat-flash");
            await nextTick();
            expect(root(wrapper).classList.contains("is-greeting")).toBe(false);
            // The end goes on to the feed, which keeps a jumped-to row's flash through another
            // row's greeting ending: messageFeed.spec, "keeps the landed message's flash".

            await wrapper.setProps({ message: naming(), position: "first" });
            expect(root(wrapper).classList.contains("is-greeting")).toBe(false);
        });

        // A direct message's bubbles draw no mention wash, the whole conversation reaching the
        // reader, so they have nothing to greet with.
        test("a direct message's mention heard live does not flash", () => {
            const motion = createMessageMotion();
            motion.arrived(naming(), "conversation");
            const wrapper = draw({ message: naming(), position: "single" }, motion);

            expect(root(wrapper).classList.contains("is-greeting")).toBe(false);
        });

        test("a mention loaded with a page, with no arrival heard, does not flash", () => {
            const wrapper = draw({ message: naming(), isChannel: true, position: "single" }, createMessageMotion());

            expect(root(wrapper).classList.contains("is-greeting")).toBe(false);
        });

        test("a live message that does not name the reader does not flash", () => {
            const motion = createMessageMotion();
            motion.arrived(message(), "conversation");
            const wrapper = draw({ message: message(), isChannel: true, position: "single" }, motion);

            expect(root(wrapper).classList.contains("is-greeting")).toBe(false);
        });

        // A jump that lands mid-greeting takes the flash over: the greeting is done, so it never
        // comes back when the jump lets go, and the flash's end is the jump's for the feed to hear.
        test("a jump landing mid-greeting ends the greeting for good, and the flash's end is the jump's", async () => {
            const motion = createMessageMotion();
            motion.arrived(naming(), "conversation");
            const wrapper = draw({ message: naming(), isChannel: true, position: "single" }, motion);
            expect(root(wrapper).classList.contains("is-greeting")).toBe(true);

            await wrapper.setProps({ isFlashing: true });
            expect(root(wrapper).classList.contains("is-greeting")).toBe(false);

            const outside = jest.fn();
            const holder = root(wrapper).parentElement!;
            holder.addEventListener("animationend", outside);
            animationEnd(wrapper, "chat-flash");
            holder.removeEventListener("animationend", outside);
            expect(outside).toHaveBeenCalledTimes(1);

            await wrapper.setProps({ isFlashing: false });
            expect(root(wrapper).classList.contains("is-greeting")).toBe(false);
        });

        test("plays the flash's own shape at the greeting's length", () => {
            const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs"), "utf8");
            const row = source.slice(source.indexOf("<style"), source.indexOf("</style>"));

            expect(row).toMatch(/\.chat-msg\.is-community\.is-greeting::before\s*\{[^}]*animation:\s*chat-flash var\(--chat-d-greet\)/);
        });
    });
});

// Which motion a row plays is the record's to say: a delete crossfades without sliding Edited in,
// one recorded before the row mounted has played already, and a copy handed in with every field
// changed, as a page read again hands it, plays nothing.
describe("a row's motion follows what the stores recorded", () => {
    test.each([["a direct message", false], ["a channel", true]] as const)("a delete crossfades to its tombstone and does not slide Edited in, in %s", async (_kind, isChannel) => {
        const motion = createMessageMotion();
        const wrapper = draw({ message: message(), isChannel, position: "single" }, motion);
        const deleted = message({ deleted_at: nineOhTwo, body: null });
        motion.changed(deleted, "message.deleted");
        await wrapper.setProps({ message: deleted });

        expect(wrapper.findAll(".is-crossfading").length).toBeGreaterThan(0);
        expect(wrapper.findAll(".is-swapping")).toHaveLength(0);
    });

    test("a hide, then a show, each crossfade once", async () => {
        const motion = createMessageMotion();
        const wrapper = draw({ message: message(), position: "single" }, motion);
        const hidden = message({ visibility: "hidden", visibility_notice: "Hidden by a moderator", body: null });
        motion.changed(hidden, "message.visibility");
        await wrapper.setProps({ message: hidden });
        expect(wrapper.findAll(".is-crossfading").length).toBeGreaterThan(0);

        const event = new Event("animationend", { bubbles: true });
        Object.defineProperty(event, "animationName", { value: "chat-crossfade" });
        root(wrapper).dispatchEvent(event);
        await nextTick();
        expect(wrapper.findAll(".is-crossfading")).toHaveLength(0);

        motion.changed(message(), "message.visibility");
        await wrapper.setProps({ message: message() });
        expect(wrapper.findAll(".is-crossfading").length).toBeGreaterThan(0);
    });

    test("an edit recorded before the row mounted plays nothing on it", async () => {
        const motion = createMessageMotion();
        motion.changed(message(), "message.edited");
        const wrapper = draw({ message: message({ edited_at: nineOhTwo }), position: "single" }, motion);
        await nextTick();

        expect(wrapper.findAll(".is-crossfading, .is-swapping")).toHaveLength(0);
    });

    test.each([["a direct message", false], ["a channel", true]] as const)("a copy handed in with its edit, delete and hide all changed plays nothing in %s", async (_kind, isChannel) => {
        const wrapper = draw({ message: message(), isChannel, position: "single" }, createMessageMotion());

        await wrapper.setProps({ message: message({ edited_at: nineOhTwo }) });
        await wrapper.setProps({ message: message({ edited_at: nineOhTwo, visibility: "hidden", body: null }) });
        await wrapper.setProps({ message: message({ deleted_at: nineOhTwo, body: null }) });

        expect(wrapper.findAll(".is-crossfading, .is-swapping")).toHaveLength(0);
    });
});

// Each request a look can make is wired once in the row, so each is driven through both looks.
// A pinned message is marked where it stands, in a neutral ink: after the time on a Community
// head, at the text's end on a row with no head, and in a bubble's meta line before the time.
describe("the pinned marker", () => {
    test("a Community head draws Pinned after the time, and the row's name says pinned", () => {
        const w = draw({ message: message({ pinned_at: nineOhTwo }), isChannel: true, position: "first" });

        const head = w.get("[data-testid='message-head']");
        const parts = head.findAll("[data-testid]").map(part => part.attributes("data-testid"));
        expect(head.get("[data-testid='pinned-tag']").text()).toBe("Pinned");
        expect(parts.indexOf("pinned-tag")).toBe(parts.indexOf("message-time") + 1);
        expect(head.get("[data-testid='pinned-tag']").attributes("aria-hidden")).toBe("true");
        expect(root(w).getAttribute("aria-label")).toMatch(/, pinned$/);
    });

    test("a Community row with no head draws it at the text's end", () => {
        const w = draw({ message: message({ pinned_at: nineOhTwo }), isChannel: true, position: "middle" });

        expect(w.get(".chat-cm-text").find("[data-testid='pinned-tag']").exists()).toBe(true);
    });

    test("a bubble draws it in the meta line before the time, even mid-group", () => {
        const w = draw({ message: message({ pinned_at: nineOhTwo }), position: "middle" });

        const meta = w.get("[data-testid='message-meta']");
        expect(meta.attributes("hidden")).toBeUndefined();
        expect(meta.get("[data-testid='pinned-tag']").text()).toBe("Pinned");
    });

    // A line under a bubble mid-group labels the bubble above it, so it keeps more room below than
    // above; with the group's gap alone it would sit as near the next bubble and read as its label.
    test.each([["Pinned", { pinned_at: nineOhTwo }], ["Edited", { edited_at: nineOhTwo }]] as const)("a bubble's line that says %s mid-group keeps room under it, the group's last line none", (_words, change) => {
        const middle = draw({ message: message(change), position: "middle" }).get("[data-testid='message-meta']");
        const last = draw({ message: message(change), position: "last" }).get("[data-testid='message-meta']");

        expect(middle.classes()).toContain("is-mid-group");
        expect(last.classes()).not.toContain("is-mid-group");
        const style = rowStyles().replace(/\/\*[\s\S]*?\*\//g, "");
        expect(/\.chat-meta\.is-mid-group\s*\{([^}]*)\}/.exec(style)?.[1]).toMatch(/margin-bottom:\s*6px/);
    });

    test("an unpinned message and a deleted one draw none", () => {
        expect(draw({ message: message(), isChannel: true, position: "first" }).find("[data-testid='pinned-tag']").exists()).toBe(false);
        expect(draw({ message: message({ pinned_at: nineOhTwo, deleted_at: nineOhTwo, body: null }), isChannel: true, position: "first" }).find("[data-testid='pinned-tag']").exists()).toBe(false);
    });

    test("is a 12px pushpin and Pinned in the muted ink, the mention tag's anatomy", () => {
        const style = rowStyles().replace(/\/\*[\s\S]*?\*\//g, "");
        const tag = /\.chat-cm-mention\.is-pinned\s*\{([^}]*)\}/.exec(style);
        expect(tag?.[1]).toMatch(/color:\s*var\(--chat-muted\)/);
        expect(tag?.[1]).toMatch(/--chat-ic-size:\s*12px/);
    });
});

describe("a row's requests, in both looks", () => {
    const quotedMessage = { id: 40, person_alias_guid: lee, sender_nick_name: "Lee", sender_last_name: "Leader", sender_avatar_url: null, body: "Doors open at 6", pieces: null, visibility: "visible", visibility_notice: null, created_at: nineOhTwo, deleted_at: null };
    const failedRow = (): PendingMessage => pendingRow({ localId: "b", status: "failed", errorCode: "rpc.transport", reason: { alone: "x", besideRetry: "x", canRetry: true } } as Partial<PendingMessage>);

    async function chooseFailed(wrapper: VueWrapper, index: number): Promise<void> {
        await wrapper.get("[data-testid='message-failed-actions']").trigger("click");
        await nextTick();
        await wrapper.findAll("[role='menuitem']")[index].trigger("click");
    }

    test.each([["a direct message", false], ["a channel", true]] as const)("a jump from the quote is passed on in %s", (_kind, isChannel) => {
        const wrapper = draw({ message: message({ quoted_message_id: 40, quoted: quotedMessage } as Partial<TimelineMessage>), isChannel, position: "single" });

        wrapper.findComponent(MessageQuote).vm.$emit("jump", 40);

        expect(wrapper.emitted("jump")).toEqual([[40]]);
    });

    test.each([["a direct message", false], ["a channel", true]] as const)("Try again is passed on in %s", async (_kind, isChannel) => {
        const wrapper = draw({ pending: failedRow(), isOwn: true, isChannel, position: "single" });

        await chooseFailed(wrapper, 0);

        expect(wrapper.emitted("retry")).toEqual([[["b"]]]);
    });

    test.each([["a direct message", false], ["a channel", true]] as const)("Delete is passed on in %s", async (_kind, isChannel) => {
        const wrapper = draw({ pending: failedRow(), isOwn: true, isChannel, position: "single" });

        await chooseFailed(wrapper, 1);

        expect(wrapper.emitted("discard")).toEqual([["b"]]);
    });

    test.each([["a direct message", false], ["a channel", true]] as const)("a block card's button asks for the server action on its own message in %s", async (_kind, isChannel) => {
        const card = message({ message_type: "system", person_alias_guid: null, blocks: [{ type: "text", text: "hi", pieces: null, fallback: { type: "text", text: "hi" } }] } as Partial<TimelineMessage>);
        const wrapper = draw({ message: card, isChannel, position: "first" });
        const run = wrapper.findComponent(BlockCard).props("runAction") as (action: { id: string, label: string, call: unknown }) => Promise<void>;
        const action = { id: "go", label: "Go", call: {} };

        const settled = run(action);
        const request = wrapper.emitted("messageAction")?.[0]?.[0] as { kind: string, message: TimelineMessage, action: unknown, onSettled: () => void };

        expect(request.kind).toBe("server");
        expect(request.message.id).toBe(card.id);
        expect(request.action).toEqual(action);
        request.onSettled();
        await expect(settled).resolves.toBeUndefined();
    });
});

describe("a link's preview", () => {
    const stamped = { v: 1, preview: { url: "https://www.sunvalley.church/retreat", host: "www.sunvalley.church", site: "Sun Valley Church", title: "Fall Retreat 2026", description: "Rooms are limited." } };
    const linked = (extra: Partial<TimelineMessage> = {}): TimelineMessage => message({ body: "Sign-ups are open: https://www.sunvalley.church/retreat", metadata: stamped, ...extra });
    const photo = { id: "d0000000-0000-4000-8000-000000000001", key: "t/d0000000-0000-4000-8000-000000000001", kind: "image" as const, name: "p.jpg", size: 900, type: "image/jpeg", width: 400, height: 300 };

    test("in a direct message, draws inside the bubble under the words", () => {
        const wrapper = draw({ message: linked(), position: "single" });

        const bubble = wrapper.get(".chat-bubble");
        expect(bubble.find("[data-testid='link-preview']").exists()).toBe(true);
        expect(bubble.get("[data-testid='link-preview-title']").text()).toBe("Fall Retreat 2026");
    });

    test("in a channel, draws on the text column under the text", () => {
        const wrapper = draw({ message: linked(), isChannel: true, position: "single" });

        const card = wrapper.get(".chat-cm-main [data-testid='link-preview']");
        expect(wrapper.get(".chat-cm-text").element.compareDocumentPosition(card.element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });

    test.each([false, true])("draws nothing for a message with files, removed, deleted or hidden (Community: %s)", isChannel => {
        for (const row of [
            linked({ attachments: [photo] }),
            linked({ metadata: { v: 1, removed: true } }),
            linked({ deleted_at: nineOhTwo, body: null }),
            linked({ visibility: "hidden", visibility_notice: "Hidden.", body: null })
        ]) {
            expect(draw({ message: row, isChannel, position: "single" }).find("[data-testid='link-preview']").exists()).toBe(false);
        }
    });

    test.each([false, true])("offers Remove on the reader's own message only (Community: %s)", isChannel => {
        const others = draw({ message: linked(), isChannel, position: "single" });
        const own = draw({ message: linked({ person_alias_guid: me }), isOwn: true, isChannel, position: "single" });

        expect(others.find("[data-testid='link-preview-remove']").exists()).toBe(false);
        expect(own.find("[data-testid='link-preview-remove']").exists()).toBe(true);
    });

    test.each([false, true])("a row that has never had a card mounts no card part, so a long feed pays for cards only where they are (Community: %s)", isChannel => {
        for (const row of [message({ body: "see you at the meeting tonight" }), linked({ metadata: { v: 1, removed: true } }), linked({ metadata: null })]) {
            expect(draw({ message: row, isChannel, position: "single" }).findComponent(LinkPreview).exists()).toBe(false);
        }
    });

    test.each([false, true])("a card drawn with its row does not fade in, and one that lands on a row already drawn does (Community: %s)", async isChannel => {
        const drawnWith = draw({ message: linked(), isChannel, position: "single" });
        expect(drawnWith.getComponent(LinkPreview).props("isArriving")).toBe(false);

        const row = reactive(linked({ metadata: null }));
        const landed = draw({ message: row, isChannel, position: "single" });
        row.metadata = stamped;
        await nextTick();

        expect(landed.getComponent(LinkPreview).props("isArriving")).toBe(true);
        expect(landed.find("[data-testid='link-preview']").exists()).toBe(true);
    });

    test.each([false, true])("a card that goes keeps its part mounted, so it leaves through its own collapse (Community: %s)", async isChannel => {
        const row = reactive(linked());
        const wrapper = draw({ message: row, isChannel, position: "single" });
        row.metadata = { v: 1, removed: true };
        await nextTick();

        expect(wrapper.findComponent(LinkPreview).exists()).toBe(true);
        expect(wrapper.find("[data-testid='link-preview-title']").exists()).toBe(false);
    });

    test.each([false, true])("Remove asks for its message's preview to go and hands focus to the row (Community: %s)", async isChannel => {
        const target = linked({ person_alias_guid: me });
        const wrapper = mount(MessageRow, inSession({ props: { personAliasGuid: me, message: target, isOwn: true, isChannel, position: "single" }, attachTo: document.body }));

        const remove = wrapper.get("[data-testid='link-preview-remove']");
        (remove.element as HTMLElement).focus();
        await remove.trigger("click");

        expect(wrapper.emitted("messageAction")).toEqual([[{ kind: "removePreview", message: target }]]);
        expect(document.activeElement).toBe(wrapper.get("[data-testid='message-row']").element);
        wrapper.unmount();
    });
});

describe("a message by someone the reader blocked", () => {
    const blocked = (extra: Partial<TimelineMessage> = {}): TimelineMessage => message({
        sender_nick_name: null, sender_last_name: null, sender_avatar_url: null, body: null, pieces: null, actions: null, blocked: true, ...extra
    });

    test.each([true, false])("draws one quiet line with no one's name or face, in a channel %s and in a conversation", isChannel => {
        const wrapper = draw({ message: blocked(), isChannel, position: "single" });

        expect(root(wrapper).dataset.state).toBe("blocked");
        expect(plain(wrapper.get("[data-testid='blocked-text']").text())).toBe("Message from someone you blocked");
        expect(wrapper.find("[data-testid='sender-name']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='sender-avatar']").exists()).toBe(false);
        expect(wrapper.findComponent(Avatar).exists()).toBe(false);
    });

    test("offers no actions, chips or quote: there is nothing of it to act on", () => {
        const wrapper = draw({ message: blocked({ reactions: [{ code: "heart", count: 2, mine: false, emoji: "x", image_url: null, label: "Heart" }], quoted_message_id: 3 }), isChannel: true });

        expect(root(wrapper).dataset.hotId).toBeUndefined();
        expect(wrapper.find("[data-testid='message-quote']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='reaction-chip']").exists()).toBe(false);
    });

    test("a run it stands for says how many", () => {
        const wrapper = draw({ message: blocked({ id: 44 }), isChannel: true, blockedRun: [blocked({ id: 43 }), blocked({ id: 44 })] });

        expect(plain(wrapper.get("[data-testid='blocked-text']").text())).toBe("2 messages from someone you blocked");
    });

    test("a root with replies keeps its thread under the line, opened from there", async () => {
        const wrapper = draw({ message: blocked({ reply_count: 2, last_reply_at: nineOhTwo, participant_count: 2, repliers: [] }), isChannel: true });

        const pill = wrapper.get("[data-testid='thread-summary']");
        await pill.trigger("click");

        expect(wrapper.emitted("openThread")).toHaveLength(1);
    });
});

// A forward carries the original in the link preview's card, never in a quote's strip: the
// forwarder's note is the row's words, the card under them; a forward with no note draws the card
// right under the head in a channel, and in the bubble's place in a direct message, as files are.
describe("a forwarded message", () => {
    const forwarded = (extra: Partial<QuotedMessage> = {}): QuotedMessage => ({
        id: 40,
        kind: "forward",
        room_name: "Prayer Requests",
        channel_id: null,
        person_alias_guid: lee,
        sender_nick_name: "Linda",
        sender_last_name: "Hayes",
        sender_avatar_url: null,
        body: "Pray for a good report.",
        pieces: null,
        attachments: null,
        visibility: "visible",
        created_at: nineOhTwo,
        ...extra
    });
    const forward = (extra: Partial<TimelineMessage> = {}, quoted: QuotedMessage = forwarded()): TimelineMessage => message({ body: "Can we take them a meal?", quoted_message_id: 40, quoted, ...extra });

    test.each([["Conversational", false], ["Community", true]] as const)("draws the card under the note and no quote strip, in %s", (_look, isChannel) => {
        const wrapper = draw({ message: forward(), isChannel, position: "single" });

        expect(wrapper.find("[data-testid='message-quote']").exists()).toBe(false);
        const card = wrapper.get("[data-testid='forward-card']");
        expect(plain(card.get("[data-testid='forward-card-body']").text())).toBe("Pray for a good report.");
        const words = wrapper.get(isChannel ? ".chat-cm-text" : ".chat-bubble");
        expect(words.text()).toContain("Can we take them a meal?");
    });

    test("in a direct message, the card sits in the bubble under the note", () => {
        const wrapper = draw({ message: forward(), position: "single" });

        expect(wrapper.get(".chat-bubble").find("[data-testid='forward-card']").exists()).toBe(true);
    });

    test("in a channel, the card sits on the text column under the note", () => {
        const wrapper = draw({ message: forward(), isChannel: true, position: "single" });

        const card = wrapper.get(".chat-cm-main [data-testid='forward-card']");
        expect(wrapper.get(".chat-cm-text").element.compareDocumentPosition(card.element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });

    test("with no note, a direct message draws no empty bubble, the card in its place", () => {
        const wrapper = draw({ message: forward({ body: null }), position: "single" });

        expect(wrapper.find(".chat-bubble").exists()).toBe(false);
        expect(wrapper.get(".chat-bub-anchor").find("[data-testid='forward-card']").exists()).toBe(true);
    });

    test("with no note, a channel draws no empty words line, the card right under the head", () => {
        const wrapper = draw({ message: forward({ body: null }), isChannel: true, position: "single" });

        expect(wrapper.find(".chat-cm-text").exists()).toBe(false);
        expect(wrapper.find("[data-testid='forward-card']").exists()).toBe(true);
    });

    test.each([false, true])("a forward deleted or hidden itself draws its own sentence and no card (Community: %s)", isChannel => {
        for (const row of [forward({ deleted_at: nineOhTwo, body: null, quoted: null }), forward({ visibility: "hidden", visibility_notice: "Hidden.", body: null, quoted: null })]) {
            expect(draw({ message: row, isChannel, position: "single" }).find("[data-testid='forward-card']").exists()).toBe(false);
        }
    });

    test.each([false, true])("a reply in a direct message keeps today's quote, not the card (Community: %s)", isChannel => {
        const wrapper = draw({ message: forward({}, forwarded({ kind: "reply" })), isChannel, position: "single" });

        expect(wrapper.find("[data-testid='forward-card']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='message-quote']").exists()).toBe(true);
    });

    test("a forward still sending draws its card from the first frame", () => {
        const wrapper = draw({ pending: pendingRow({ body: "", quotedMessageId: 40, quoted: forwarded(), quoteKind: "forward" }), isOwn: true, position: "single" });

        expect(wrapper.find("[data-testid='forward-card']").exists()).toBe(true);
        expect(wrapper.find("[data-testid='message-quote']").exists()).toBe(false);
    });
});
