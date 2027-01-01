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
// The feed, mounted: the timeline in day sections, the person's own sends settling in place among
// the stored messages, and the furniture around them. The New divider marks where reading stopped;
// the unread strip points to it only while it is off screen, and Mark as read saves the read
// position at the newest message. Jump to latest appears once the reader has scrolled up and
// counts what arrived meanwhile. A room with no page yet shows the skeleton at once, with no wait.
//
// jsdom lays nothing out, so the tests stand in for the browser twice: an IntersectionObserver
// that the test reports through, and the feed's scroll sizes set by hand.
import { flushPromises, mount, VueWrapper } from "@vue/test-utils";
import { readFileSync } from "fs";
import { join } from "path";
import { defineComponent, h, nextTick, reactive, watch } from "vue";
import ChannelIntro from "../../../../../src/Communication/Chat/ChatShell/components/channelIntro.partial.obs";
import MessageFeed from "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs";
import { computerOf, providedSession } from "../sessionShapes";
import ActionBar from "../../../../../src/Communication/Chat/ChatShell/components/actionBar.partial.obs";
import MessageRow from "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs";
import Skeleton from "../../../../../src/Communication/Chat/ChatShell/ui/skeleton.partial.obs";
import LoadMoreRow from "../../../../../src/Communication/Chat/ChatShell/ui/loadMoreRow.partial.obs";
import { pageRevealKey } from "../../../../../src/Communication/Chat/ChatShell/pageLoad.partial";
import { createMessageMotion, messageMotionKey } from "../../../../../src/Communication/Chat/ChatShell/messageMotion.partial";
import { createSender, SendResult } from "../../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";
import { createTimelines, FeedWindow, TimelineState } from "../../../../../src/Communication/Chat/ChatShell/composables/useHistory.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { ChannelFacts, ChatError, PendingMessage, TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { Typing, typingWords, TypingWords } from "../../../../../src/Communication/Chat/ChatShell/composables/usePresence.partial";
import TypingBubble from "../../../../../src/Communication/Chat/ChatShell/components/typingBubble.partial.obs";
import { playAnimations, tailPlayed } from "../tailStage";

/**
 * A mount with the reader, the phone flag and the church in the session, as the shell provides
 * them: a spec names them with the rest of a mount's props, and they move into the session here.
 */
function inSession(options: { props?: Record<string, unknown>, global?: { provide?: Record<string | symbol, unknown> } } & Record<string, unknown>): never {
    const { isPhone, personAliasGuid, personName, personPhotoUrl, organizationName, ...props } = options.props ?? {};
    const session = providedSession({
        isPhone: !!isPhone,
        me: { personAliasGuid: (personAliasGuid as string | undefined) ?? "", name: (personName as string | undefined) ?? "", photoUrl: (personPhotoUrl as string | null | undefined) ?? null },
        churchName: (organizationName as string | undefined) ?? ""
    });
    return { ...options, props, global: { ...options.global, provide: { ...session, ...options.global?.provide } } } as never;
}

const me = "a0000001-0000-4000-8000-000000000000";
const ben = "a0000003-0000-4000-8000-000000000000";
const anna = "a0000002-0000-4000-8000-000000000000";

/** The place the stores record a send or an arrival in; the feed here is woken by what it draws. */
const place = "c1";

// #region Browser stand-ins

/** An IntersectionObserver the test reports through, since jsdom computes no intersections. */
class FakeIntersectionObserver {
    static all: FakeIntersectionObserver[] = [];

    readonly watched = new Set<Element>();

    constructor(private readonly callback: IntersectionObserverCallback) {
        FakeIntersectionObserver.all.push(this);
    }

    observe(element: Element): void {
        this.watched.add(element);
    }

    unobserve(element: Element): void {
        this.watched.delete(element);
    }

    disconnect(): void {
        this.watched.clear();
    }

    takeRecords(): IntersectionObserverEntry[] {
        return [];
    }

    /** Tells every observer watching the element whether it is on screen. */
    static report(element: Element, isIntersecting: boolean, top = isIntersecting ? 100 : -200): void {
        for (const observer of FakeIntersectionObserver.all) {
            if (!observer.watched.has(element)) {
                continue;
            }

            const rect = { top, bottom: top + 20, left: 0, right: 100, width: 100, height: 20, x: 0, y: top, toJSON: () => ({}) } as DOMRectReadOnly;
            const rootBounds = { top: 0, bottom: 500, left: 0, right: 100, width: 100, height: 500, x: 0, y: 0, toJSON: () => ({}) } as DOMRectReadOnly;
            const entry = {
                target: element,
                isIntersecting,
                intersectionRatio: isIntersecting ? 1 : 0,
                boundingClientRect: rect,
                intersectionRect: rect,
                rootBounds,
                time: 0
            } as IntersectionObserverEntry;
            observer.callback([entry], observer as unknown as IntersectionObserver);
        }
    }
}

/**
 * Gives the feed's scroller the sizes a browser would, and puts the reader at a scroll position.
 * The first time, the scroller is laid out where the feed scrolled itself as it mounted, at its
 * newest message, which the browser reports with a scroll before the reader moves from there.
 */
/**
 * Lays the feed's content out as tall as the scroller's height, from its top: the newest end the
 * feed reads from layout is then where the browser's scroll height puts it at rest.
 */
function layContent(wrapper: VueWrapper, height: () => number): void {
    const content = wrapper.get("[data-testid='feed-content']").element as HTMLElement;
    Object.defineProperty(content, "offsetTop", { configurable: true, get: () => 0 });
    Object.defineProperty(content, "offsetHeight", { configurable: true, get: height });
}

/**
 * Lays rows out in the feed's content as a browser would, by their place from the content's top,
 * which no transform moves: each message row named by its id, and the New divider as "divider",
 * at its top plus what `shift` reads, which a row settling above them moves. Rows not named stand
 * at the content's top with no height.
 */
function layOutRows(rows: Record<string, { top: number, height: number }>, shift: () => number = () => 0): { mockRestore: () => void } {
    const find = (element: HTMLElement): { top: number, height: number } | undefined => rows[element.dataset.testid === "unread-divider" ? "divider" : element.dataset.messageId ?? ""];
    const top = jest.spyOn(HTMLElement.prototype, "offsetTop", "get").mockImplementation(function (this: HTMLElement) {
        const row = find(this);
        return row ? row.top + shift() : 0;
    });
    const height = jest.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (this: HTMLElement) {
        return find(this)?.height ?? 0;
    });
    return {
        mockRestore: () => {
            top.mockRestore();
            height.mockRestore();
        }
    };
}

function placeScroll(wrapper: VueWrapper, scrollTop: number, scrollHeight = 2000, clientHeight = 500): void {
    const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
    const isFirstLayout = !Object.getOwnPropertyDescriptor(scroller, "scrollHeight");
    let top = isFirstLayout ? scrollHeight - clientHeight : scroller.scrollTop;
    Object.defineProperty(scroller, "scrollHeight", { configurable: true, get: () => scrollHeight });
    Object.defineProperty(scroller, "clientHeight", { configurable: true, get: () => clientHeight });
    layContent(wrapper, () => scrollHeight);
    Object.defineProperty(scroller, "scrollTop", { configurable: true, get: () => top, set: (value: number) => top = value });
    if (isFirstLayout) {
        scroller.dispatchEvent(new Event("scroll"));
    }
    top = scrollTop;
    scroller.dispatchEvent(new Event("scroll"));
}

// #endregion Browser stand-ins

/** Monday, October 12, 2026, 3 PM, in local time. */
const now = new Date(2026, 9, 12, 15, 0);

function at(hour: number, minute: number, daysBefore = 0): string {
    return new Date(2026, 9, 12 - daysBefore, hour, minute).toISOString();
}

/** A stored message, in the shape chat_get_history returns. */
function message(id: number, sender: string, createdAt: string, extra: Partial<TimelineMessage> = {}): TimelineMessage {
    return {
        id,
        person_alias_guid: sender,
        sender_nick_name: sender === anna ? "Anna" : "Jordan",
        sender_last_name: sender === anna ? "Reyes" : "Lee",
        sender_listed: true,
        message_type: "text",
        body: `m${id}`,
        pieces: null,
        blocks: null,
        created_at: createdAt,
        edited_at: null,
        deleted_at: null,
        visibility: "visible",
        visibility_notice: null,
        ...extra
    };
}

function timeline(messages: TimelineMessage[], extra: Partial<TimelineState> = {}): TimelineState {
    return reactive({
        messages,
        isLoaded: true,
        pagesRead: 0,
        hasMore: false,
        readCursor: null,
        unreadCount: 0,
        firstUnreadId: null,
        isBehind: false,
        verifiedThrough: messages.length ? messages[messages.length - 1].id : null,
        rev: null,
        loadError: null,
        ...extra
    }) as TimelineState;
}

function pendingRow(localId: string, status: "sending" | "failed" = "sending"): PendingMessage {
    return { localId, channelId: "c1", body: `pending ${localId}`, status, errorCode: status === "failed" ? "network" : null };
}

type FeedProps = {
    timeline: TimelineState;
    pending?: PendingMessage[];
    isChannel?: boolean;
    isDirectMessage?: boolean;
    isEntering?: boolean;
    isCovered?: boolean;
    isTopOpen?: boolean;
    typing?: Typing | null;
    readCursor?: number | null;
    loadOlder?: () => Promise<void>;
    landOnId?: number | null;
    isLandingUnread?: boolean;
    isReadHeld?: boolean;
    isHidden?: boolean;
    feedWindow?: FeedWindow | null;
    loadNewer?: () => Promise<void>;
};

/** Anna typing, as the presence gives it. */
const annaPerson = { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null };
const annaTyping: Typing = { typists: [{ alias: anna, person: annaPerson }], ...typingWords([annaPerson]) as TypingWords };

function draw(props: FeedProps, reveal?: { isMainRevealed: boolean }): VueWrapper {
    const provide = reveal ? { [pageRevealKey as symbol]: { state: reveal, holdFace: () => undefined } } : {};
    return mount(MessageFeed, inSession({ props: { pending: [], personAliasGuid: me, ...props }, global: { provide } }));
}

/**
 * Whether an element is drawn and shown. The unread strip and Jump to latest stay drawn while they
 * fade out, so they say they are out of sight by being hidden from assistive technology.
 */
function isShown(wrapper: VueWrapper, selector: string): boolean {
    const found = wrapper.find(selector);
    return found.exists() && (found.element as HTMLElement).style.display !== "none" && found.attributes("aria-hidden") !== "true";
}

/** Whether a comes before b in the document. */
function isBefore(a: Element, b: Element): boolean {
    return (a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0;
}

/** Text as a person reads it; some ICU builds put a narrow no-break space before AM and PM. */
function plain(text: string): string {
    return text.replace(/\s+/g, " ").trim();
}

beforeEach(() => {
    jest.useFakeTimers({ now, doNotFake: ["queueMicrotask", "nextTick"] });
    FakeIntersectionObserver.all = [];
    (window as unknown as { IntersectionObserver: unknown }).IntersectionObserver = FakeIntersectionObserver;
});

afterEach(() => {
    jest.useRealTimers();
});

// The tail's motions run through the browser's animations, which jsdom lacks, so a stand-in keeps them.
let animations: ReturnType<typeof playAnimations>;
beforeEach(() => {
    animations = playAnimations();
});
afterEach(() => {
    animations.restore();
});

// The tail glides the content box as a message arrives. A transformed box counts toward its
// scroller's range, so in a short room the glide would overflow the feed for a few frames and a
// classic scrollbar would come and narrow the column. The box stands in a clip of the feed's own,
// holding the feed's padding, so the glide is paint only and the range never moves.
describe("the feed's clip", () => {
    test("holds the moving content inside the scroller", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]) });

        const content = wrapper.get("[data-testid='feed-content']").element;
        const clip = wrapper.get("[data-testid='feed-clip']").element;
        expect(content.parentElement).toBe(clip);
        expect(clip.parentElement).toBe(wrapper.get("[data-testid='message-feed']").element);
    });
});

describe("the timeline", () => {
    test("every message, pending and failed sends included, is drawn by the message row", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50)), message(2, anna, at(14, 51))]), pending: [pendingRow("a"), pendingRow("b", "failed")] });

        expect(wrapper.findAllComponents(MessageRow)).toHaveLength(4);
    });

    test("a send says Sending… only after a quiet second, and a failure still says Not sent", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), pending: [pendingRow("a")] });

        expect(wrapper.text()).not.toContain("Sending");
        jest.advanceTimersByTime(999);
        await wrapper.vm.$nextTick();
        expect(wrapper.text()).not.toContain("Sending");
        jest.advanceTimersByTime(1);
        await wrapper.vm.$nextTick();
        expect(wrapper.text()).toContain("Sending…");

        await wrapper.setProps({ pending: [pendingRow("a", "failed")] });
        expect(wrapper.text()).not.toContain("Sending");
        expect(wrapper.text()).toContain("Not sent");
    });

    test("a reply still sending is drawn here only when it is also sent to the conversation", () => {
        const threadOnly = { ...pendingRow("thread-only"), parentId: 1, isShownInChannel: false };
        const alsoHere = { ...pendingRow("also-here"), parentId: 1, isShownInChannel: true };
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), pending: [pendingRow("a"), threadOnly, alsoHere] });

        const drawn = wrapper.findAllComponents(MessageRow).map(row => (row.props("pending") as PendingMessage | null)?.localId ?? null);
        expect(drawn).toEqual([null, "a", "also-here"]);
    });

    test("pending and failed sends sit in the timeline after the newest stored message, in today's section", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50)), message(2, anna, at(14, 51))]), pending: [pendingRow("a"), pendingRow("b", "failed")] });

        const stored = wrapper.findAll("[data-testid='message-row']").map(row => row.element);
        const pending = wrapper.findAll("[data-testid='pending-row']").map(row => row.element);
        expect(pending.map(row => row.getAttribute("data-status"))).toEqual(["sending", "failed"]);
        expect(isBefore(stored[1], pending[0])).toBe(true);

        const sections = wrapper.findAll("[data-testid='day-section']");
        expect(sections[sections.length - 1].element.contains(pending[0])).toBe(true);
        expect(sections[sections.length - 1].element.contains(pending[1])).toBe(true);
    });

    // What to do about a failed send is the strip's, over the composer; the feed only marks it.
    test("a failed send is marked Not sent, with nothing on the row to press", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), pending: [pendingRow("b", "failed")] });
        const row = wrapper.get("[data-testid='pending-row']");

        expect(row.get("[data-testid='message-state']").text()).toBe("Not sent");
        expect(row.findAll("button").filter(button => /Try again|Delete/.test(button.text()))).toHaveLength(0);
    });

    test("each stored row still carries its message id, which the read position is saved from", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]) });

        expect(wrapper.find("[data-message-id='1']").exists()).toBe(true);
    });

    test("a channel's kind reaches every row, and the feed takes Community's look from it", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), isChannel: true });

        expect(wrapper.findComponent(MessageRow).props("isChannel")).toBe(true);
        expect(wrapper.get(".chat-feed-frame").classes()).toContain("is-community");
    });

    test("a direct message reaches every row, and the feed keeps Conversational's look", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), isDirectMessage: true });

        const row = wrapper.findComponent(MessageRow);
        expect(row.props("isChannel")).toBe(false);
        expect(row.props("isDirectMessage")).toBe(true);
        expect(wrapper.get(".chat-feed-frame").classes()).not.toContain("is-community");
    });

    test("a send confirmed while the feed is open shows Sent for 2.2 seconds, then the time alone", async () => {
        const state = timeline([message(1, anna, at(14, 50))]);
        const wrapper = draw({ timeline: state, pending: [pendingRow("a")] });

        // The confirmed message goes in before the pending row comes out, naming the message it
        // became, as the send does it.
        state.messages.push(message(2, me, at(15, 0), { sender_nick_name: undefined, sender_last_name: undefined, body: "pending a", client_key: "a" }));
        (wrapper.props("pending") as PendingMessage[])[0].confirmedId = 2;
        await wrapper.setProps({ pending: [] });
        await nextTick();

        const sent = (): boolean => wrapper.find("[data-message-id='2'] [data-testid='message-state']").exists()
            && wrapper.get("[data-message-id='2'] [data-testid='message-state']").text() === "Sent";
        expect(sent()).toBe(true);

        jest.advanceTimersByTime(2199);
        await nextTick();
        expect(sent()).toBe(true);

        jest.advanceTimersByTime(1);
        await nextTick();
        expect(sent()).toBe(false);
    });

    test("an own message already there when the feed opens never shows Sent", () => {
        const wrapper = draw({ timeline: timeline([message(1, me, at(14, 59))]) });

        expect(wrapper.find("[data-testid='message-state']").exists()).toBe(false);
    });
});

// A person's own message is one thing on the page from the moment it is sent: the row still sending
// and every copy of the message share the send's key, and the feed keys its rows by it. A message
// sent here or heard arriving live while the feed is open rises in as it is drawn, once: a send's
// pending row rose, so none of its copies rises again, even drawn afresh in another group.
// A conversation opened in place of another enters, as the switch's one motion; the first one
// the block draws is simply there when its page is already held. Decided as the feed mounts and
// never again, so nothing a redraw changes can replay it. A feed that mounts before its first
// page has landed enters as that page is drawn instead, so the rise plays on its content rather
// than over an empty box, on a switch and on the page's first load alike.
// A room opened while chat cannot reach its server has nothing to draw: it says so quietly, as
// every panel with nothing loaded does, with no Try again, since the whole chat's strip holds the
// one; its rows draw in its place once its page lands.
describe("a room with nothing loaded while chat cannot reach its server", () => {
    test("says it will load when chat is back, in place of the skeleton, and draws its rows once they land", async () => {
        const state = timeline([], { isLoaded: false });
        const wrapper = mount(MessageFeed, inSession({
            props: { pending: [], personAliasGuid: me, timeline: state },
            global: { provide: { ...providedSession({ connection: "offline" }), [pageRevealKey as symbol]: { state: { isMainRevealed: false }, holdFace: () => undefined } } }
        }));

        expect(wrapper.get("[data-testid='history-waiting']").text()).toBe("This will load when chat is back online.");
        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='history-waiting'] button").exists()).toBe(false);

        state.messages.push(message(1, anna, at(14, 50)));
        state.isLoaded = true;
        await nextTick();

        expect(wrapper.find("[data-testid='history-waiting']").exists()).toBe(false);
    });

    test("a room still loading while chat reaches its server shows no waiting line", () => {
        const wrapper = draw({ timeline: timeline([], { isLoaded: false }) });

        expect(wrapper.find("[data-testid='history-waiting']").exists()).toBe(false);
    });

    test("a first page the connection may have failed waits quietly while the state shows, with no failure of its own", () => {
        const wrapper = mount(MessageFeed, inSession({
            props: { pending: [], personAliasGuid: me, timeline: timeline([], { isLoaded: false, loadError: { code: "rpc.transport", severity: "failed" } }) },
            global: { provide: providedSession({ connection: "offline" }) }
        }));

        expect(wrapper.get("[data-testid='history-waiting']").text()).toBe("This will load when chat is back online.");
        expect(wrapper.find("[data-testid='history-error']").exists()).toBe(false);
        expect(wrapper.find("button[data-testid='history-retry']").exists()).toBe(false);
    });
});

// A room whose first page failed has nothing to draw, so it says so in the skeleton's place, as a
// panel does, with Try again, which reads the room again through the one open. Nothing waits for a
// page that is not coming: no skeleton is left standing.
describe("a room whose first page failed", () => {
    function drawFailed(loadError: ChatError, connection: "ok" | "offline" = "ok"): { wrapper: VueWrapper, state: TimelineState } {
        const state = timeline([], { isLoaded: false, loadError });
        const wrapper = mount(MessageFeed, inSession({
            props: { pending: [], personAliasGuid: me, timeline: state },
            global: { provide: providedSession({ connection }) },
            attachTo: document.body
        }));
        return { wrapper, state };
    }

    afterEach(() => {
        document.body.innerHTML = "";
    });

    test("one the connection may have caused with chat reached says it couldn't load, with Try again, said aloud, and no skeleton", async () => {
        const { wrapper, state } = drawFailed({ code: "rpc.transport", severity: "failed" });
        jest.advanceTimersByTime(1500);
        await nextTick();

        expect(wrapper.get("[data-testid='history-error']").text()).toContain("Couldn't load messages.");
        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
        expect(wrapper.find("[data-testid='history-waiting']").exists()).toBe(false);
        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent).toContain("Couldn't load messages.");

        await wrapper.get("[data-testid='history-retry']").trigger("click");
        expect(wrapper.emitted("reload")).toHaveLength(1);

        state.loadError = null;
        state.messages.push(message(1, anna, at(14, 50)));
        state.isLoaded = true;
        await nextTick();

        expect(wrapper.find("[data-testid='history-error']").exists()).toBe(false);
    });

    test("one answered with our code says the server's words with Try again, even while the state shows", () => {
        const refused = { code: "rpc.rate_limited", severity: "failed" as const, text: "You're asking too quickly. Wait a moment and try again." };

        for (const connection of ["ok", "offline"] as const) {
            const { wrapper } = drawFailed(refused, connection);

            expect(wrapper.get("[data-testid='history-error']").text()).toContain("You're asking too quickly. Wait a moment and try again.");
            expect(wrapper.find("[data-testid='history-retry']").exists()).toBe(true);
            expect(wrapper.find("[data-testid='history-waiting']").exists()).toBe(false);
            wrapper.unmount();
        }
    });
});

describe("the feed's entrance", () => {
    test("a feed opened in place of another before its page has landed enters as the page is drawn", async () => {
        const state = timeline([], { isLoaded: false });
        const wrapper = draw({ timeline: state, isEntering: true });

        expect(wrapper.get("[data-testid='message-feed']").classes()).not.toContain("is-entering");

        state.messages.push(message(1, anna, at(14, 50)));
        state.isLoaded = true;
        await nextTick();

        expect(wrapper.get("[data-testid='message-feed']").classes()).toContain("is-entering");
    });

    // The day carried over the feed is drawn outside the feed's box; it rises in with the rows, so
    // a held room coming back never shows its date alone over a feed not yet in.
    test("the day over the feed rises in with the feed", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), isEntering: true });
        await nextTick();

        const isEntering = wrapper.get("[data-testid='message-feed']").classes().includes("is-entering");
        expect(isEntering).toBe(true);
        expect(wrapper.get("[data-testid='day-float']").classes()).toContain("is-entering");

        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs"), "utf8");
        expect(source).toMatch(/\.chat-day-float\.is-entering\s*\{[^}]*animation:\s*chat-feed-enter var\(--chat-d-view\) var\(--chat-ease-in\)/);
    });

    test("the first feed the block draws enters as its first page is drawn, when it mounted before the page", async () => {
        const state = timeline([], { isLoaded: false });
        const wrapper = draw({ timeline: state });

        expect(wrapper.get("[data-testid='message-feed']").classes()).not.toContain("is-entering");

        state.messages.push(message(1, anna, at(14, 50)));
        state.isLoaded = true;
        await nextTick();

        expect(wrapper.get("[data-testid='message-feed']").classes()).toContain("is-entering");
    });

    // The page's reveal fades the column in over the veil; a feed that rose under it would rise
    // again from nothing when the reveal ended, so the first load's entrance is the reveal's moment.
    test("a feed on the first load holds its entrance until the page reveals the column", async () => {
        const state = timeline([], { isLoaded: false });
        const reveal = reactive({ isMainRevealed: false });
        const wrapper = draw({ timeline: state }, reveal);

        state.messages.push(message(1, anna, at(14, 50)));
        state.isLoaded = true;
        await nextTick();
        expect(wrapper.get("[data-testid='message-feed']").classes()).not.toContain("is-entering");

        reveal.isMainRevealed = true;
        await nextTick();
        expect(wrapper.get("[data-testid='message-feed']").classes()).toContain("is-entering");
    });

    test("a feed whose first page lands after the page revealed the column enters as the page is drawn", async () => {
        const state = timeline([], { isLoaded: false });
        const reveal = reactive({ isMainRevealed: true });
        const wrapper = draw({ timeline: state }, reveal);

        state.messages.push(message(1, anna, at(14, 50)));
        state.isLoaded = true;
        await nextTick();

        expect(wrapper.get("[data-testid='message-feed']").classes()).toContain("is-entering");
    });

    test("a revealed column does not replay a feed's entrance that already played", async () => {
        const state = timeline([], { isLoaded: false });
        const reveal = reactive({ isMainRevealed: true });
        const wrapper = draw({ timeline: state }, reveal);
        state.isLoaded = true;
        await nextTick();

        const classes: boolean[] = [];
        const element = wrapper.get("[data-testid='message-feed']").element;
        new MutationObserver(() => classes.push(element.classList.contains("is-entering"))).observe(element, { attributes: true, attributeFilter: ["class"] });
        reveal.isMainRevealed = false;
        reveal.isMainRevealed = true;
        await nextTick();

        expect(classes).not.toContain(false);
    });

    test("a feed mounted with its page never enters later, even if its timeline reports loaded again", async () => {
        const state = timeline([message(1, anna, at(14, 50))]);
        const wrapper = draw({ timeline: state });

        state.isLoaded = false;
        await nextTick();
        state.isLoaded = true;
        await nextTick();

        expect(wrapper.get("[data-testid='message-feed']").classes()).not.toContain("is-entering");
    });

    test("a feed told it replaces another conversation enters, and keeps that once drawn", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), isEntering: true });

        expect(wrapper.get("[data-testid='message-feed']").classes()).toContain("is-entering");

        await wrapper.setProps({ isEntering: false });
        expect(wrapper.get("[data-testid='message-feed']").classes()).toContain("is-entering");
    });

    test("a feed drawn first does not enter, whatever it is told later", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]) });

        expect(wrapper.get("[data-testid='message-feed']").classes()).not.toContain("is-entering");

        await wrapper.setProps({ isEntering: true });
        expect(wrapper.get("[data-testid='message-feed']").classes()).not.toContain("is-entering");
    });

    // A full view over the conversation leaves the feed laid out, so its place survives; the feed
    // enters again as the view gives it back, the same rise a switch plays.
    describe("when a full view that covered it closes", () => {
        function recordEntrances(wrapper: VueWrapper): { seen: boolean[], stop: () => void } {
            const element = wrapper.get("[data-testid='message-feed']").element;
            const seen: boolean[] = [];
            const observer = new MutationObserver(() => seen.push(element.classList.contains("is-entering")));
            observer.observe(element, { attributes: true, attributeFilter: ["class"] });
            return { seen, stop: () => observer.disconnect() };
        }

        test("a feed that had not entered enters", async () => {
            const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), isCovered: true });
            const feed = wrapper.get("[data-testid='message-feed']");
            expect(feed.classes()).not.toContain("is-entering");

            await wrapper.setProps({ isCovered: false });
            await flushPromises();

            expect(feed.classes()).toContain("is-entering");
        });

        test("a feed that had entered starts its entrance over", async () => {
            const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), isEntering: true, isCovered: true });
            const { seen, stop } = recordEntrances(wrapper);

            await wrapper.setProps({ isCovered: false });
            await flushPromises();
            stop();

            // The class leaves and returns, which is what restarts a CSS animation.
            expect(seen).toEqual([false, true]);
        });

        test("opening the view does not play it", async () => {
            const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]) });

            await wrapper.setProps({ isCovered: true });
            await flushPromises();

            expect(wrapper.get("[data-testid='message-feed']").classes()).not.toContain("is-entering");
        });

        test("a feed whose page has not landed waits for the page, as every entrance does", async () => {
            const state = timeline([], { isLoaded: false });
            const wrapper = draw({ timeline: state, isCovered: true });

            await wrapper.setProps({ isCovered: false });
            await flushPromises();

            expect(wrapper.get("[data-testid='message-feed']").classes()).not.toContain("is-entering");
        });
    });
});

describe("the person's own message is one row from send to stored", () => {
    test("a copy that arrives while the row is still out takes the row's place, in the same element", async () => {
        const state = timeline([message(1, anna, at(14, 50))]);
        const wrapper = draw({ timeline: state, pending: [pendingRow("k1")] });
        await nextTick();
        const drawn = wrapper.get("[data-testid='pending-row']").element;

        state.messages.push(message(2, me, at(15, 0), { client_key: "k1", body: "pending k1" }));
        await nextTick();

        expect(wrapper.find("[data-testid='pending-row']").exists()).toBe(false);
        expect(wrapper.findAll(".chat-msg")).toHaveLength(2);
        expect(wrapper.get("[data-message-id='2']").element).toBe(drawn);
    });

    // Anna's message takes the next id while the send is out, so the row moves out of the
    // person's group to below hers, and the stored copy then moves back above it: each time into
    // another group, which is a new element, and neither rises a second time.
    test("moved between groups by another person's newer message, the person's own send rises only once", async () => {
        const motion = createMessageMotion();
        const state = timeline([message(1, me, at(14, 58))]);
        const wrapper = mount(MessageFeed, inSession({ props: { timeline: state, pending: [], personAliasGuid: me }, global: { provide: { [messageMotionKey as symbol]: motion } } }));
        motion.sent("k1", place);
        await wrapper.setProps({ pending: [pendingRow("k1")] });
        await nextTick();
        expect(wrapper.get("[data-testid='pending-row']").attributes("data-tail-played") ?? "").toContain("chat-tail-in");

        const annas = message(3, anna, at(15, 0));
        motion.arrived(annas, place);
        state.messages.push(annas);
        await nextTick();
        await nextTick();
        expect(wrapper.get("[data-testid='pending-row']").attributes("data-tail-played") ?? "").not.toContain("chat-tail-in");
        expect(wrapper.get("[data-message-id='3']").attributes("data-tail-played") ?? "").toContain("chat-tail-in");

        state.messages.splice(1, 0, message(2, me, at(15, 0), { client_key: "k1", body: "pending k1" }));
        await wrapper.setProps({ pending: [] });
        await nextTick();
        await nextTick();

        expect(wrapper.findAll(".chat-msg")).toHaveLength(3);
        expect(wrapper.get("[data-message-id='2']").attributes("data-tail-played") ?? "").not.toContain("chat-tail-in");
    });

    test("the person's message sent from another tab is news here, and rises in", async () => {
        const motion = createMessageMotion();
        motion.sent("k1", place);
        const state = timeline([message(1, anna, at(14, 50))]);
        const wrapper = mount(MessageFeed, inSession({ props: { timeline: state, pending: [], personAliasGuid: me }, global: { provide: { [messageMotionKey as symbol]: motion } } }));
        await nextTick();

        const fromAnotherTab = message(2, me, at(15, 0), { client_key: "from-another-tab" });
        motion.arrived(fromAnotherTab, place);
        state.messages.push(fromAnotherTab);
        await nextTick();
        await nextTick();

        expect(wrapper.get("[data-message-id='2']").attributes("data-tail-played") ?? "").toContain("chat-tail-in");
    });

    // A message the timeline gains with nothing recorded, as a page, a catch-up or a switch back
    // brings it, is simply there; so is a send's row drawn by a feed opened after it was sent.
    test("a message the timeline gains with no arrival recorded, and a send made before the feed opened, do not rise", async () => {
        const motion = createMessageMotion();
        motion.sent("k1", place);
        const state = timeline([message(1, anna, at(14, 50))]);
        const wrapper = mount(MessageFeed, inSession({ props: { timeline: state, pending: [pendingRow("k1")], personAliasGuid: me }, global: { provide: { [messageMotionKey as symbol]: motion } } }));
        await nextTick();

        state.messages.push(message(2, anna, at(15, 0)));
        await nextTick();

        expect(wrapper.findAll(tailPlayed("chat-tail-in"))).toHaveLength(0);
    });
});

// The send's answer and the message's live copy race each other to the page, and either may never
// come. The person's own message shows Sent for 2.2 seconds from the first copy that lands, which
// is when its row goes, and a later copy neither restarts nor cancels it. Every order is driven by
// hand: the answer is a deferred the test resolves, the live copy is applied to the timelines as
// the shell applies a live event, and the timelines tell the sender what lands, as the shell does.
describe("the Sent hold, from whichever copy of the message comes first", () => {
    type Deferred<T> = { promise: Promise<T>, resolve: (value: T) => void };

    function deferred<T>(): Deferred<T> {
        let resolve!: (value: T) => void;
        const promise = new Promise<T>(r => resolve = r);
        return { promise, resolve };
    }

    type Race = { wrapper: VueWrapper, answer: Deferred<SendResult>, send: () => Promise<boolean>, liveCopy: (fields?: Record<string, unknown>) => void, other: (id: number) => void };

    /** The feed fed by a real sender and real timelines, whose send answers when the test says so. */
    async function race(isChannel = false, isPersonLeader = false): Promise<Race> {
        const answer = deferred<SendResult>();
        let sender: ReturnType<typeof createSender> | null = null;
        const motion = createMessageMotion();
        const timelines = createTimelines({
            motion,
            mask: platformMask,
            limits: () => ({ history_page_size: 50 }),
            fetchPage: async () => ({ messages: [message(1, anna, at(14, 50))], read_cursor: null, unread_count: 0, has_more: false }),
            onLanded: m => sender?.landed(m)
        });
        await timelines.loadNewest("c1");
        sender = createSender({
            send: () => answer.promise,
            timelines,
            personAliasGuid: me,
            newLocalId: () => "local-1",
            motion
        });
        const created = (id: number, sender: string, key: string | null): Record<string, unknown> => ({
            id, channel_id: "c1", parent_id: null, shown_in_channel: false, person_alias_guid: sender,
            message_type: "text", body: id === 2 ? "On my way" : `m${id}`, created_at: at(15, 0), client_key: key
        });
        const Host = defineComponent({
            setup: () => () => h(MessageFeed, { timeline: timelines.state("c1"), pending: sender?.pending("c1") ?? [], personAliasGuid: me, isChannel, isPersonLeader })
        });
        const wrapper = mount(Host, { global: { provide: { ...providedSession({ me: { personAliasGuid: me } }), [messageMotionKey as symbol]: motion } } });

        return {
            wrapper,
            answer,
            send: () => (sender as ReturnType<typeof createSender>).send("c1", "On my way"),
            liveCopy: (fields = {}) => timelines.applyEvent("c1", "message.created", { ...created(2, me, "local-1"), ...fields }),
            other: (id: number) => timelines.applyEvent("c1", "message.created", created(id, anna, null))
        };
    }

    const confirmedAnswer: SendResult = { ok: true, id: 2, createdAt: at(15, 0) };

    async function flush(): Promise<void> {
        for (let i = 0; i < 5; i++) {
            await Promise.resolve();
            await nextTick();
        }
    }

    function isSent(wrapper: VueWrapper): boolean {
        const state = wrapper.find("[data-message-id='2'] [data-testid='message-state']");
        return state.exists() && state.text() === "Sent";
    }

    test("the answer first: Sent from the answer, and the live copy after it changes nothing", async () => {
        const r = await race();
        const sending = r.send();
        await flush();

        r.answer.resolve(confirmedAnswer);
        await sending;
        await flush();
        expect(isSent(r.wrapper)).toBe(true);

        jest.advanceTimersByTime(400);
        r.liveCopy();
        await flush();
        expect(isSent(r.wrapper)).toBe(true);

        jest.advanceTimersByTime(1799);
        await flush();
        expect(isSent(r.wrapper)).toBe(true);

        jest.advanceTimersByTime(1);
        await flush();
        expect(isSent(r.wrapper)).toBe(false);
    });

    test("the live copy first: Sent from the live copy, the answer after it not restarting it", async () => {
        const r = await race();
        const sending = r.send();
        await flush();

        r.liveCopy();
        await flush();
        expect(r.wrapper.find("[data-testid='pending-row']").exists()).toBe(false);
        expect(isSent(r.wrapper)).toBe(true);
        jest.advanceTimersByTime(400);

        r.answer.resolve(confirmedAnswer);
        await sending;
        await flush();
        expect(isSent(r.wrapper)).toBe(true);

        jest.advanceTimersByTime(1799);
        await flush();
        expect(isSent(r.wrapper)).toBe(true);

        jest.advanceTimersByTime(1);
        await flush();
        expect(isSent(r.wrapper)).toBe(false);
    });

    test("an answer that never comes: the live copy alone shows Sent for 2.2 seconds, then the time", async () => {
        const r = await race();
        void r.send();
        await flush();

        r.liveCopy();
        await flush();
        expect(isSent(r.wrapper)).toBe(true);

        jest.advanceTimersByTime(2199);
        await flush();
        expect(isSent(r.wrapper)).toBe(true);

        jest.advanceTimersByTime(1);
        await flush();
        expect(isSent(r.wrapper)).toBe(false);
    });

    // Anna's message takes the next id while the send is out, so the person's message is drawn
    // above hers in a group of its own once a copy of it lands: one row, which does not rise a
    // second time and still says Sent.
    test.each([["a direct message", false], ["a channel", true]] as const)("in %s, another person's newer message before the answer: one row, no second rise, Sent still shown", async (_kind, isChannel) => {
        const r = await race(isChannel);
        const sending = r.send();
        await flush();
        const drawn = r.wrapper.get("[data-testid='pending-row']").element;

        r.other(3);
        await flush();
        r.answer.resolve(confirmedAnswer);
        await sending;
        await flush();

        // Either the row's own element, moved with its group, or a new one that does not rise.
        const settled = r.wrapper.get("[data-message-id='2']").element;
        expect(settled === drawn || !((settled as HTMLElement).dataset.tailPlayed?.includes("chat-tail-in") === true)).toBe(true);
        expect(r.wrapper.findAll(".chat-msg")).toHaveLength(3);
        expect(r.wrapper.find("[data-testid='pending-row']").exists()).toBe(false);
        expect(isSent(r.wrapper)).toBe(true);

        r.liveCopy();
        await flush();
        expect(r.wrapper.findAll(".chat-msg")).toHaveLength(3);
    });

    // The row a send is drawn as is the element its message settles in: a new element would cut
    // the rise short at the answer, and a class that changed with Sent would play it again after.
    test.each([["a direct message", false], ["a channel", true]] as const)("in %s, the sending row becomes the sent message in place and rises once", async (_kind, isChannel) => {
        const r = await race(isChannel);
        const sending = r.send();
        await flush();
        const drawn = r.wrapper.get("[data-testid='pending-row']").element;
        expect(((drawn as HTMLElement).dataset.tailPlayed?.includes("chat-tail-in") === true)).toBe(true);

        r.answer.resolve(confirmedAnswer);
        await sending;
        await flush();
        expect(r.wrapper.get("[data-message-id='2']").element).toBe(drawn);
        expect(isSent(r.wrapper)).toBe(true);
        expect(((drawn as HTMLElement).dataset.tailPlayed?.includes("chat-tail-in") === true)).toBe(true);
        expect(r.wrapper.findAll(".chat-msg")).toHaveLength(2);

        jest.advanceTimersByTime(2200);
        await flush();
        expect(isSent(r.wrapper)).toBe(false);
        expect(r.wrapper.get("[data-message-id='2']").element).toBe(drawn);
        expect(((drawn as HTMLElement).dataset.tailPlayed?.includes("chat-tail-in") === true)).toBe(true);
    });

    // A leader's own send carries the Leader pill from its first frame to its last, one element
    // throughout, though only the live copy says who leads and, in a room that hides its roster,
    // says no for everyone.
    test("a leader's own send in a channel keeps one Leader pill from sending to the live copy", async () => {
        const r = await race(true, true);
        const sending = r.send();
        await flush();
        const pill = r.wrapper.get("[data-testid='pending-row'] [data-testid='leader-pill']").element;

        r.answer.resolve(confirmedAnswer);
        await sending;
        await flush();
        expect(r.wrapper.get("[data-message-id='2'] [data-testid='leader-pill']").element).toBe(pill);

        r.liveCopy({ sender_is_leader: false, sender_listed: true });
        await flush();
        expect(r.wrapper.get("[data-message-id='2'] [data-testid='leader-pill']").element).toBe(pill);
    });
});

describe("day sections", () => {
    test("each day is its own section with its own pill", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(9, 0, 1)), message(2, anna, at(9, 0))]) });

        const sections = wrapper.findAll("[data-testid='day-section']");
        expect(sections).toHaveLength(2);
        expect(sections.map(section => section.get("[data-testid='day-pill']").text())).toEqual(["Yesterday", "Today"]);
    });

    /**
     * Lays a pill out at a height in the feed's view, however far the feed is scrolled, and draws it
     * there, or where a motion in flight draws it.
     */
    function placeAt(element: Element, top: number, drawnBy = 0): void {
        const scroller = element.closest<HTMLElement>("[data-testid='message-feed']");
        Object.defineProperty(element, "offsetTop", { configurable: true, get: () => top + (scroller?.scrollTop ?? 0) });
        const drawn = top + drawnBy;
        element.getBoundingClientRect = () => ({ top: drawn, bottom: drawn + 26, left: 0, right: 300, width: 300, height: 26, x: 0, y: drawn, toJSON: () => ({}) }) as DOMRect;
    }

    /**
     * Lays the label's box out at a height in the frame, which a transform never moves. The feed
     * stands at the frame's top in these tests, so the frame's heights are the feed's too.
     */
    function layOut(element: Element, top: number, height: number): void {
        Object.defineProperty(element, "offsetTop", { configurable: true, get: () => top });
        Object.defineProperty(element, "offsetHeight", { configurable: true, get: () => height });
    }

    // A label stuck inside the feed sits on whatever text scrolls under it, since the feed's fade
    // cannot hide that text without hiding the label too. The day of what is at the feed's top is
    // drawn over the feed instead, above the band the fade hides.
    test("the day the reader has scrolled into is labelled above the feed, not by a pill stuck inside it", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(9, 0, 1)), message(2, anna, at(9, 0))]) });
        const float = wrapper.get("[data-testid='day-float']");
        const pills = wrapper.findAll("[data-testid='day-pill']").map(pill => pill.element);
        const scroller = wrapper.get("[data-testid='message-feed']").element;

        expect(scroller.contains(float.element)).toBe(false);
        expect(float.attributes("aria-hidden")).toBe("true");

        // At the top, every day's own pill is in view below the label's place, so none is labelled.
        layOut(float.element, 108, 26);
        placeAt(pills[0], 160);
        placeAt(pills[1], 400);
        placeScroll(wrapper, 0);
        await nextTick();
        expect(float.classes()).not.toContain("is-on");

        // Yesterday's pill has gone up under the label's place.
        placeAt(pills[0], 108);
        placeScroll(wrapper, 52);
        await nextTick();
        expect(float.classes()).toContain("is-on");
        expect(float.text()).toBe("Yesterday");

        placeAt(pills[0], -200);
        placeAt(pills[1], 100);
        placeScroll(wrapper, 360);
        await nextTick();
        expect(float.text()).toBe("Today");
    });

    // A fade over the top hid a message's bubble but left its reactions and time showing, so the
    // feed meets the header at a clean edge; its foot still fades under Jump to latest.
    test("no day pill sticks inside the feed, and nothing fades over the feed's top, only its foot", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const pill = /\.chat-day-pill\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";
        const float = /\.chat-day-float\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";
        const mask = /\.chat-feed-skeleton\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

        expect(pill).not.toMatch(/position:\s*sticky/);
        expect(float).toMatch(/top:\s*var\(--chat-day-top\)/);
        expect(mask).toMatch(/mask-image:\s*linear-gradient\(to bottom,\s*var\(--chat-mask-solid\) 0,\s*var\(--chat-mask-solid\) calc\(100% - var\(--chat-feed-bottom-mask\)\),\s*transparent 100%\)/);
        expect(style).not.toMatch(/--chat-feed-top-mask|--chat-day-fade|--chat-day-bottom/);
    });

    // Once scrolled, a line and a soft shadow mark the edge the messages go under, the strip's own
    // edge; at rest the feed meets the header clean.
    test("draws a line and a soft shadow at its top once scrolled off its start, and none at rest", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(9, 0)), message(2, anna, at(9, 5))]) });

        placeScroll(wrapper, 0);
        await nextTick();
        expect(wrapper.classes()).not.toContain("is-scrolled");

        placeScroll(wrapper, 120);
        await nextTick();
        expect(wrapper.classes()).toContain("is-scrolled");

        placeScroll(wrapper, 0);
        await nextTick();
        expect(wrapper.classes()).not.toContain("is-scrolled");

        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const edge = /\.chat-feed-frame::before\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";
        const scrolled = /\.chat-feed-frame\.is-scrolled:not\(\.is-top-open\)::before\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";
        expect(edge).toMatch(/border-bottom:\s*1px solid var\(--chat-line\)/);
        expect(edge).toMatch(/box-shadow:\s*var\(--chat-shadow-strip\)/);
        expect(edge).toMatch(/opacity:\s*0/);
        expect(scrolled).toMatch(/opacity:\s*1/);
    });

    // A feed under its holder's own content, as the look at a found conversation stands under New
    // message's To and its notice, has no header rule to meet, so it draws no line once scrolled:
    // the To and the notice sit over the history with no band of their own.
    test("draws no line at its top, scrolled or not, when its top stands open under its holder's content", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(9, 0)), message(2, anna, at(9, 5))]), isTopOpen: true });

        placeScroll(wrapper, 120);
        await nextTick();
        expect(wrapper.classes()).toContain("is-top-open");

        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const scrolled = /\.chat-feed-frame\.is-scrolled:not\(\.is-top-open\)::before\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";
        expect(scrolled).toMatch(/opacity:\s*1/);
        expect(style).not.toMatch(/\.chat-feed-frame\.is-scrolled::before/);
    });

    test("finds its day pills itself, never by a test id", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs"), "utf8");

        expect(source.slice(source.indexOf("<script"))).not.toMatch(/data-testid/);
    });

    /**
     * The label's box is the band over the feed's top: the label's own height and the fade under
     * it, here from 108 to 146.
     */
    function placeBand(element: Element, top: number): void {
        layOut(element, top, 38);
    }

    /** Draws two days with their pills laid out at the given heights, the label's band at 108, and drawn where a motion has them. */
    async function twoDaysAt(wrapper: VueWrapper, yesterday: number, today: number, drawnBy = 0): Promise<void> {
        const pills = wrapper.findAll("[data-testid='day-pill']").map(pill => pill.element);
        placeBand(wrapper.get("[data-testid='day-float']").element, 108);
        placeAt(pills[0], yesterday, drawnBy);
        placeAt(pills[1], today, drawnBy);
        placeScroll(wrapper, 400);
        await nextTick();
    }

    function shown(wrapper: VueWrapper): { label: string | null, offset: string | undefined, carried: boolean[] } {
        const float = wrapper.get("[data-testid='day-float']");
        return {
            label: float.classes().includes("is-on") ? float.text() : null,
            offset: (float.element as HTMLElement).style.getPropertyValue("--chat-day-offset"),
            carried: wrapper.findAll("[data-testid='day-pill']").map(pill => pill.classes().includes("is-carried"))
        };
    }

    // The bug: a day's pill rising into the band showed its lower part faded in under the label,
    // which still said the day before. The pill that enters the band is carried by the label from
    // there: the label takes its day and stands where the pill is, the pill itself is not drawn,
    // and the label parks once it reaches its place. So the band only ever shows one pill.
    test("a day's pill that reaches the band is carried up by the label, and is never drawn under it", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(9, 0, 1)), message(2, anna, at(9, 0))]) });

        // Today's pill is below the band, solid in the feed; the label says the day above it.
        await twoDaysAt(wrapper, -200, 160);
        expect(shown(wrapper)).toEqual({ label: "Yesterday", offset: "0px", carried: [true, false] });

        // Its top crosses into the fade: the label says Today where the pill is, and only once.
        await twoDaysAt(wrapper, -220, 140);
        expect(shown(wrapper)).toEqual({ label: "Today", offset: "32px", carried: [false, true] });

        await twoDaysAt(wrapper, -240, 120);
        expect(shown(wrapper)).toEqual({ label: "Today", offset: "12px", carried: [false, true] });

        // At the label's place and past it, the label stays parked there.
        await twoDaysAt(wrapper, -252, 108);
        expect(shown(wrapper)).toEqual({ label: "Today", offset: "0px", carried: [false, true] });

        await twoDaysAt(wrapper, -500, -140);
        expect(shown(wrapper)).toEqual({ label: "Today", offset: "0px", carried: [false, true] });
    });

    test("scrolling back down the band, the label lets the pill go as it leaves the band, in one frame, however far it jumped", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(9, 0, 1)), message(2, anna, at(9, 0))]) });

        await twoDaysAt(wrapper, -240, 120);
        expect(shown(wrapper).label).toBe("Today");

        // A fling or a jump moves the pill straight out of the band below it.
        await twoDaysAt(wrapper, -100, 260);
        expect(shown(wrapper)).toEqual({ label: "Yesterday", offset: "0px", carried: [true, false] });

        // A jump the other way lands with Today's pill far above; nothing is left between.
        await twoDaysAt(wrapper, -900, -500);
        expect(shown(wrapper)).toEqual({ label: "Today", offset: "0px", carried: [false, true] });
    });

    // The feed rises 6px into place as a conversation opens, and the landing scroll runs while it
    // does; a message arriving glides the stack up from 17px below. A pill is placed by where the
    // feed lays it out, so the label carries the same pill the same distance during either motion
    // as after it, and never keeps a wrong day once the motion ends.
    test.each([
        ["the feed rising in", 6],
        ["the stack gliding up", 17]
    ])("during %s the label carries the pill by where it is laid out, not where the motion draws it", async (_motion, drawnBy) => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(9, 0, 1)), message(2, anna, at(9, 0))]) });

        // Laid out, Today's pill stands at 140, 32px into the band.
        await twoDaysAt(wrapper, -220, 140, drawnBy);
        const during = shown(wrapper);
        await twoDaysAt(wrapper, -220, 140);
        expect(during).toEqual({ label: "Today", offset: "32px", carried: [false, true] });
        expect(shown(wrapper)).toEqual(during);

        // Laid out at 143, 3px above the band's foot: the motion would put it past the foot, uncarried.
        await twoDaysAt(wrapper, -217, 143, drawnBy);
        expect(shown(wrapper)).toEqual({ label: "Today", offset: "35px", carried: [false, true] });
    });

    // A reflow moves the pills with no scroll: the column resized, a panel opened beside it.
    test("the label is placed again when the feed changes size, without a scroll", async () => {
        const watching: Array<{ callback: ResizeObserverCallback, targets: Element[] }> = [];
        const previous = window.ResizeObserver;
        window.ResizeObserver = class {
            private readonly entry: { callback: ResizeObserverCallback, targets: Element[] };
            constructor(callback: ResizeObserverCallback) {
                this.entry = { callback, targets: [] };
                watching.push(this.entry);
            }
            observe(target: Element): void {
                this.entry.targets.push(target);
            }
            unobserve(): void { /* Nothing is watched apart. */ }
            disconnect(): void {
                this.entry.targets = [];
            }
        } as unknown as typeof ResizeObserver;

        try {
            const wrapper = draw({ timeline: timeline([message(1, anna, at(9, 0, 1)), message(2, anna, at(9, 0))]) });
            const scroller = wrapper.get("[data-testid='message-feed']").element;
            await twoDaysAt(wrapper, -200, 160);
            expect(shown(wrapper).label).toBe("Yesterday");

            // Narrower, the text above wraps longer and Today's pill rises into the band.
            const pills = wrapper.findAll("[data-testid='day-pill']").map(pill => pill.element);
            placeAt(pills[0], -260);
            placeAt(pills[1], 120);
            for (const observer of watching.filter(o => o.targets.includes(scroller))) {
                observer.callback([], observer as unknown as ResizeObserver);
            }
            await nextTick();

            expect(shown(wrapper)).toEqual({ label: "Today", offset: "12px", carried: [false, true] });
        }
        finally {
            window.ResizeObserver = previous;
        }
    });

    test("at the top of history every pill is drawn where its day starts, and nothing is labelled", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(9, 0, 1)), message(2, anna, at(9, 0))]) });

        // The first pill starts below the band, as the feed's top room puts it.
        await twoDaysAt(wrapper, 160, 400);
        expect(shown(wrapper)).toEqual({ label: null, offset: "0px", carried: [false, false] });

        // A pixel into the band, the label already carries it, so the pill never fades under it.
        await twoDaysAt(wrapper, 145, 385);
        expect(shown(wrapper)).toEqual({ label: "Yesterday", offset: "37px", carried: [true, false] });
    });

    test("the label's box is the pill's own height, it moves only by the carried pill's offset, and the carried pill stays readable to assistive technology", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const float = /\.chat-day-float\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";
        const floatLabel = /\.chat-day-float span\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";
        const carried = /\.chat-day-pill\.is-carried\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

        expect(float).toMatch(/height:\s*var\(--chat-day-height\);/);
        expect(float).toMatch(/align-items:\s*flex-start/);
        expect(floatLabel).toMatch(/transform:\s*translateY\(var\(--chat-day-offset\)\)/);
        // Hidden by opacity, not visibility, so the pill still names its day to a screen reader.
        expect(carried).toMatch(/opacity:\s*0/);
        expect(carried).not.toMatch(/visibility/);
    });
});

describe("the New divider and the unread strip", () => {
    function unread(): VueWrapper {
        return draw({
            timeline: timeline([message(1, anna, at(11, 0)), message(2, anna, at(11, 30)), message(3, anna, at(11, 31))], { readCursor: 1, unreadCount: 7, firstUnreadId: 2 })
        });
    }

    test("the divider reads New and sits above the first unread message the platform found", () => {
        const wrapper = unread();

        const divider = wrapper.get("[data-testid='unread-divider']");
        expect(divider.text()).toBe("New");
        expect(isBefore(wrapper.get("[data-message-id='1']").element, divider.element)).toBe(true);
        expect(isBefore(divider.element, wrapper.get("[data-message-id='2']").element)).toBe(true);
    });

    // The New marker is a text badge, so it has the badge's square-ish corner, not a pill.
    test("the New marker has the badge corner", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const marker = /\.chat-new-divider span\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

        expect(marker).toMatch(/border-radius:\s*var\(--chat-r-badge\)/);
    });

    // The strip lies over the feed's top, so while it may show the feed starts its content below
    // it: scrolled to the very top, the first day and message are under neither the strip nor the
    // band the label keeps. The room stays while the strip comes and goes, so nothing moves then.
    test("the feed keeps room for the strip at its top while there is something unread, whether or not the strip shows", async () => {
        const wrapper = unread();
        const frame = wrapper.get(".chat-feed-frame");
        expect(frame.classes()).toContain("has-strip-room");

        FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
        await nextTick();
        expect(frame.classes()).toContain("has-strip-room");

        await wrapper.get("[data-testid='mark-read']").trigger("click");
        expect(frame.classes()).not.toContain("has-strip-room");

        const read = draw({ timeline: timeline([message(1, anna, at(11, 0))], { readCursor: 1, unreadCount: 0, firstUnreadId: null }) });
        expect(read.get(".chat-feed-frame").classes()).not.toContain("has-strip-room");
    });

    test("the divider stands above a post Rock made in the reader's name when the platform says it is the first unread", () => {
        // The reader's own message by its sender, which the feed itself would never call new.
        const wrapper = draw({
            timeline: timeline([message(1, anna, at(11, 0)), message(2, me, at(11, 30)), message(3, anna, at(11, 31))], { readCursor: 1, unreadCount: 2, firstUnreadId: 2 })
        });

        const divider = wrapper.get("[data-testid='unread-divider']");
        expect(isBefore(wrapper.get("[data-message-id='1']").element, divider.element)).toBe(true);
        expect(isBefore(divider.element, wrapper.get("[data-message-id='2']").element)).toBe(true);
    });

    test("the divider stands at the page's top when the first unread is older than the page loaded", () => {
        const wrapper = draw({
            timeline: timeline([message(40, anna, at(11, 0)), message(41, anna, at(11, 30))], { readCursor: 3, unreadCount: 99, firstUnreadId: 4 })
        });

        const divider = wrapper.get("[data-testid='unread-divider']");
        expect(isBefore(divider.element, wrapper.get("[data-message-id='40']").element)).toBe(true);
    });

    test("the strip waits for the actual first unread before giving a time in either label", async () => {
        const state = timeline([message(40, anna, at(11, 0))], { readCursor: 3, unreadCount: 74, firstUnreadId: 4, hasMore: true });
        const wrapper = draw({ timeline: state });
        FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
        await nextTick();
        const strip = wrapper.get(".chat-strip-jump");
        expect(strip.text()).toBe("74 new messages");
        expect(strip.attributes("aria-label")).toBe("74 new messages. Jump to the first");
        await strip.trigger("click");
        expect(wrapper.emitted("jumpToUnread")).toEqual([[4]]);

        state.messages.unshift(message(4, anna, at(12, 6, 1)));
        await nextTick();
        expect(strip.text()).toContain("since 12:06 PM");
        expect(strip.attributes("aria-label")).toBe("74 new messages since 12:06 PM. Jump to the first");
    });

    // How far the person read is weighed against the message the divider stands above, not the
    // first unread: read past the first unread but not to the page's top, the divider still stands
    // there, as the open's read counted from that position places it, so nothing appears as it lands.
    test("opened again with its row's read position between the first unread and the page's top, the divider stands at the page's top", () => {
        const wrapper = draw({
            timeline: timeline([message(40, anna, at(11, 0)), message(41, anna, at(11, 30))], { readCursor: 3, unreadCount: 99, firstUnreadId: 4 }),
            readCursor: 20
        });

        const divider = wrapper.get("[data-testid='unread-divider']");
        expect(isBefore(divider.element, wrapper.get("[data-message-id='40']").element)).toBe(true);
    });

    test("no divider and no strip with nothing unread", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(11, 0))], { readCursor: 1, unreadCount: 0, firstUnreadId: null }) });

        expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(false);
    });

    // A conversation read past its divider and left holds the page it was read from. Its sidebar
    // row says how far the person read, however that was saved (here, on another device, or
    // restated by a sidebar read after a reconnect): opened again it draws no divider and keeps no
    // strip room, so the open's read, which says the same, takes nothing away above the rows.
    test("opened again with its row's read position past the first unread, it draws no divider and keeps no strip room", () => {
        const wrapper = draw({
            timeline: timeline([message(1, anna, at(11, 0)), message(2, anna, at(11, 30)), message(3, anna, at(11, 31))], { readCursor: 1, unreadCount: 2, firstUnreadId: 2 }),
            readCursor: 3
        });

        expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);
        expect(wrapper.get(".chat-feed-frame").classes()).not.toContain("has-strip-room");
    });

    // The divider marks where the visit's unread began: a save made while reading, as the page
    // losing focus makes, moves the row's read position on, and the divider stands.
    test("a save while the conversation is open leaves its divider and strip room standing", async () => {
        const state = timeline([message(1, anna, at(11, 0)), message(2, anna, at(11, 30)), message(3, anna, at(11, 31))], { readCursor: 1, unreadCount: 2, firstUnreadId: 2 });
        const wrapper = draw({ timeline: state, readCursor: 1 });

        await wrapper.setProps({ readCursor: 3 });
        await nextTick();

        expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(true);
        expect(wrapper.get(".chat-feed-frame").classes()).toContain("has-strip-room");
    });

    // A held divider hidden as the feed mounted is only the one read before: news that came after
    // it, as a catch-up page brings, still gets its divider.
    test("a held divider hidden at the open still lets a later page's newer first unread draw one", async () => {
        const state = timeline([message(1, anna, at(11, 0)), message(2, anna, at(11, 30)), message(3, anna, at(11, 31))], { readCursor: 1, unreadCount: 2, firstUnreadId: 2 });
        const wrapper = draw({ timeline: state, readCursor: 3 });
        expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);

        state.messages.push(message(4, anna, at(11, 40)), message(5, anna, at(11, 45)));
        state.readCursor = 3;
        state.unreadCount = 2;
        state.firstUnreadId = 4;
        await nextTick();

        const divider = wrapper.get("[data-testid='unread-divider']");
        expect(isBefore(wrapper.get("[data-message-id='3']").element, divider.element)).toBe(true);
        expect(isBefore(divider.element, wrapper.get("[data-message-id='4']").element)).toBe(true);
    });

    test("the strip shows only while the divider is off screen", async () => {
        const wrapper = unread();
        const divider = wrapper.get("[data-testid='unread-divider']").element;

        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(false);

        FakeIntersectionObserver.report(divider, false);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);

        FakeIntersectionObserver.report(divider, true);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(false);
    });

    // The strip is there to bring the reader to the line, so once they were at it it is done for the visit.
    test("the strip does not come back once the line has been on screen, until a message is marked unread", async () => {
        const state = timeline([4, 5, 6].map(id => message(id, anna, at(11, 30 + id))), { firstUnreadId: 4, unreadCount: 3 });
        const wrapper = draw({ timeline: state, readCursor: 3 });
        const divider = (): Element => wrapper.get("[data-testid='unread-divider']").element;
        FakeIntersectionObserver.report(divider(), false);
        FakeIntersectionObserver.report(divider(), true);
        FakeIntersectionObserver.report(divider(), false);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(false);

        state.firstUnreadId = 5;
        state.unreadCount = 2;
        state.unreadMark = { at: 1, cursor: 4, undoes: null } as TimelineState["unreadMark"];
        await wrapper.setProps({ isReadHeld: true });
        FakeIntersectionObserver.report(divider(), true);
        FakeIntersectionObserver.report(divider(), false);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);
    });

    test("a line at the top of the page, for a first unread further back, is not where reading stopped, so the strip comes back", async () => {
        const wrapper = draw({ timeline: timeline([message(14, anna, at(11, 34))], { firstUnreadId: 4, unreadCount: 11, hasMore: true }), readCursor: 3 });
        const divider = wrapper.get("[data-testid='unread-divider']").element;
        FakeIntersectionObserver.report(divider, true);
        FakeIntersectionObserver.report(divider, false);
        await nextTick();

        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);
    });

    // It leaves the way it came, so it stays drawn as it goes, in its off state and out of reach.
    test("the strip stays drawn as it goes, switched off and out of reach rather than removed", async () => {
        const wrapper = unread();
        const divider = wrapper.get("[data-testid='unread-divider']").element;
        FakeIntersectionObserver.report(divider, false);
        await nextTick();
        expect(wrapper.get("[data-testid='unread-strip']").classes()).toContain("is-on");

        FakeIntersectionObserver.report(divider, true);
        await nextTick();
        const strip = wrapper.get("[data-testid='unread-strip']");
        expect((strip.element as HTMLElement).style.display).not.toBe("none");
        expect(strip.classes()).not.toContain("is-on");
        expect(strip.attributes("aria-hidden")).toBe("true");
        expect(strip.attributes("inert")).toBeDefined();
    });

    test("the strip says how many are new since the first of them", async () => {
        const wrapper = unread();
        FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
        await nextTick();

        const strip = plain(wrapper.get("[data-testid='unread-strip']").text());
        expect(strip).toContain("7 new messages");
        expect(strip).toContain("since 11:30 AM");
        expect(wrapper.get("[data-testid='mark-read']").text()).toBe("Mark as read");
    });

    test("Mark as read saves the read position at the newest stored message", async () => {
        const wrapper = draw({
            timeline: timeline([message(1, anna, at(11, 0)), message(2, anna, at(11, 30)), message(3, anna, at(11, 31))], { readCursor: 1, unreadCount: 2, firstUnreadId: 2 }),
            pending: [pendingRow("a")]
        });
        FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
        await nextTick();

        await wrapper.get("[data-testid='mark-read']").trigger("click");

        expect(wrapper.emitted("markRead")).toEqual([[3]]);
    });

    // Announcing has one home, so the feed's words never talk over another part's.
    test("Mark as read is said through the announcer, and the feed keeps no live region of its own", async () => {
        // The announcer speaks from the page, so the cell starts with nothing said there.
        document.body.replaceChildren();
        const wrapper = draw({
            timeline: timeline([message(1, anna, at(11, 0)), message(2, anna, at(11, 30))], { readCursor: 1, unreadCount: 1, firstUnreadId: 2 })
        });
        FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
        await nextTick();

        await wrapper.get("[data-testid='mark-read']").trigger("click");

        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent).toBe("Marked as read");
        expect(wrapper.find("[role='status']").exists()).toBe(false);
        expect(wrapper.find("[aria-live]").exists()).toBe(false);
    });

    // The strip's arrow takes its colour from its button, as every icon does, so the feed never
    // restyles the inside of the icon.
    test("the strip's arrow is the jump's own colour, and the feed restyles no part from outside it", () => {
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs"), "utf8");
        const style = source.slice(source.indexOf("<style"), source.indexOf("</style>"));
        const jump = /\.chat-strip-jump\s*\{([^}]*)\}/.exec(style)?.[1] ?? "";

        expect(jump).toMatch(/color:\s*var\(--chat-danger-ink\)/);
        expect(style).not.toMatch(/:deep\(/);
    });


    test("the reader's own send takes the divider and the strip away, and saves no read position", async () => {
        const wrapper = unread();
        FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);

        await wrapper.setProps({ pending: [pendingRow("a")] });
        await nextTick();

        expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(false);
        expect(wrapper.emitted("markRead")).toBeUndefined();
    });

    test("after a send, a catch-up whose divider falls past the newest message at the send brings the divider and the strip back", async () => {
        const state = timeline([message(1, anna, at(11, 0)), message(2, anna, at(11, 30)), message(3, anna, at(11, 31))], { readCursor: 1, unreadCount: 7, firstUnreadId: 2 });
        const wrapper = draw({ timeline: state });

        await wrapper.setProps({ pending: [pendingRow("a")] });
        await nextTick();
        expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);

        // A reconnect's newest page: the send stored, then Anna wrote after it.
        state.messages.push(message(4, me, at(11, 40)), message(5, anna, at(11, 45)));
        state.readCursor = 4;
        state.unreadCount = 1;
        state.firstUnreadId = 5;
        await nextTick();

        const divider = wrapper.get("[data-testid='unread-divider']");
        expect(isBefore(wrapper.get("[data-message-id='4']").element, divider.element)).toBe(true);
        expect(isBefore(divider.element, wrapper.get("[data-message-id='5']").element)).toBe(true);
        FakeIntersectionObserver.report(divider.element, false);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);
    });

    test("after a send, a catch-up whose divider falls at or before the newest message at the send keeps them hidden", async () => {
        const state = timeline([message(1, anna, at(11, 0)), message(2, anna, at(11, 30)), message(3, anna, at(11, 31))], { readCursor: 1, unreadCount: 7, firstUnreadId: 2 });
        const wrapper = draw({ timeline: state });
        FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
        await nextTick();

        await wrapper.setProps({ pending: [pendingRow("a")] });
        await nextTick();

        // The same read position comes back with the send stored after it, and an answer that
        // still names an unread message from before the send.
        state.messages.push(message(4, me, at(11, 40)));
        state.readCursor = 1;
        state.unreadCount = 3;
        state.firstUnreadId = 2;
        await nextTick();

        expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(false);
    });

    test("a send that only fails still takes them away, since the reader has moved on", async () => {
        const wrapper = unread();

        await wrapper.setProps({ pending: [pendingRow("a", "failed")] });
        await nextTick();

        expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);
    });

    test("the strip says the platform's count, since the first unread it found, with the reader's own messages among them", async () => {
        // The platform's count already leaves out the reader's own and the system line.
        const wrapper = draw({
            timeline: timeline([
                message(1, anna, at(11, 0)),
                message(2, me, at(11, 20)),
                message(3, anna, at(11, 30)),
                message(4, me, at(11, 31)),
                message(5, anna, at(11, 32)),
                message(6, anna, at(11, 33), { message_type: "system" })
            ], { readCursor: 1, unreadCount: 2, firstUnreadId: 3 })
        });
        FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
        await nextTick();

        const strip = plain(wrapper.get("[data-testid='unread-strip']").text());
        expect(strip).toContain("2 new messages");
        expect(strip).toContain("since 11:30 AM");
    });
});

describe("Jump to latest", () => {
    // The composer's Busy note sits in the composer's own flow, never over the feed, so the pill
    // stands in one place in every conversation and never moves as her Busy starts or ends while
    // the reader is scrolled up.
    test("in a two-person conversation stands where it does in every other, whatever her status", () => {
        const pair = draw({ timeline: timeline([message(1, anna, at(14, 0))]), isDirectMessage: true });
        const group = draw({ timeline: timeline([message(1, anna, at(14, 0))]) });

        expect(pair.classes()).toEqual(group.classes());
        // the feed is told nothing of anyone's status, so nothing about it can move the pill
        expect(Object.keys(pair.props()).filter(name => /busy|status|note/i.test(name))).toEqual([]);
    });

    test("is hidden at the bottom and shows once the reader scrolls up", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0))]) });

        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);

        placeScroll(wrapper, 0);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(true);
        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("Jump to latest");

        placeScroll(wrapper, 1500);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    // It leaves the way it came, so it stays drawn as it goes, in its off state and out of reach.
    test("stays drawn as it goes, switched off and out of reach rather than removed", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0))]) });
        placeScroll(wrapper, 0);
        await nextTick();
        expect(wrapper.get("[data-testid='jump-latest']").classes()).toContain("is-on");

        placeScroll(wrapper, 1500);
        await nextTick();
        const jump = wrapper.get("[data-testid='jump-latest']");
        expect((jump.element as HTMLElement).style.display).not.toBe("none");
        expect(jump.classes()).not.toContain("is-on");
        expect(jump.attributes("aria-hidden")).toBe("true");
        expect(jump.attributes("inert")).toBeDefined();
    });

    // The column's notices float beside the feed on the same 14px over its foot as the pill, so the
    // feed tells the element holding it how far the pill reaches over them: its height, with the
    // notices' own gap. Read from the sources, so a pill or a gap that changes size moves this too.
    test("tells the element holding the feed how far it reaches over the notices while it shows, and nothing at the newest", async () => {
        const read = (path: string): string => readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell", path), "utf8");
        const pillHeight = Number(/\.chat-jump \{[^}]*?\bheight: (\d+)px;/.exec(read("components/messageFeed.partial.obs"))?.[1]);
        const noticeGap = Number(/\.chat-notices \{[^}]*?\bgap: (\d+)px;/.exec(read("ui/notice.partial.obs"))?.[1]);
        expect(Number.isNaN(pillHeight + noticeGap)).toBe(false);
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0))]) });
        const footReach = (): unknown => (wrapper.vm as unknown as { footReach: unknown }).footReach;

        expect(footReach()).toBe(0);

        placeScroll(wrapper, 0);
        await nextTick();
        expect(footReach()).toBe(pillHeight + noticeGap);

        placeScroll(wrapper, 1500);
        await nextTick();
        expect(footReach()).toBe(0);
    });

    test("counts the messages that arrive while the reader is scrolled up", async () => {
        const state = timeline([message(1, anna, at(14, 0))]);
        const wrapper = draw({ timeline: state });
        placeScroll(wrapper, 0);
        await nextTick();

        state.messages.push(message(2, anna, at(14, 1)), message(3, anna, at(14, 2)), message(4, anna, at(14, 3)));
        await nextTick();
        await nextTick();

        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("3 new messages");

        // pressed, it fades out as it was, and counts from nothing when it is next needed
        await wrapper.get("[data-testid='jump-latest']").trigger("click");
        placeScroll(wrapper, 1500);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("3 new messages");
        expect(wrapper.get("[data-testid='jump-latest']").classes()).toContain("has-count");

        placeScroll(wrapper, 0);
        await nextTick();
        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("Jump to latest");
    });

    test("a message by someone the reader blocked, arriving collapsed, is not news and is not counted", async () => {
        const state = timeline([message(1, anna, at(14, 0))]);
        const wrapper = draw({ timeline: state });
        placeScroll(wrapper, 0);
        await nextTick();

        state.messages.push(message(2, anna, at(14, 1), { body: null, sender_nick_name: null, blocked: true }), message(3, anna, at(14, 2)));
        await nextTick();
        await nextTick();

        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("1 new message");
        expect(wrapper.findAll("[data-state='blocked']")).toHaveLength(1);
    });

    // One near-bottom rule, 72 px, decides both whether Jump shows and whether a new message is
    // followed, so Jump never shows and then vanishes as the feed snaps down anyway. It covers a
    // group's typing bubble, so the bubble's coming and going never moves a reader it counts as up.
    test("a reader 80 px up stays put when another person sends, and Jump counts it", async () => {
        const state = timeline([message(1, anna, at(14, 0))]);
        const wrapper = draw({ timeline: state });
        placeScroll(wrapper, 1420);
        await nextTick();

        state.messages.push(message(2, anna, at(14, 1)));
        await nextTick();
        await nextTick();

        expect((wrapper.get("[data-testid='message-feed']").element as HTMLElement).scrollTop).toBe(1420);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(true);
        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("1 new message");
    });

    test("a reader 60 px up follows another person's message to the bottom, and Jump stays hidden", async () => {
        const state = timeline([message(1, anna, at(14, 0))]);
        const wrapper = draw({ timeline: state });
        placeScroll(wrapper, 1440);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);

        state.messages.push(message(2, anna, at(14, 1)));
        await nextTick();
        await nextTick();

        expect((wrapper.get("[data-testid='message-feed']").element as HTMLElement).scrollTop).toBe(2000 - 500);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    // A message can land mid-scroll, before the browser has run the scroll handler for where the
    // reader now is, so the count is decided from the feed's position at that moment.
    test("counts a message that lands before the scroll handler has caught up with the reader", async () => {
        const state = timeline([message(1, anna, at(14, 0))]);
        const wrapper = draw({ timeline: state });
        placeScroll(wrapper, 1500);
        await nextTick();

        const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
        Object.defineProperty(scroller, "scrollTop", { configurable: true, writable: true, value: 1426 });
        state.messages.push(message(2, anna, at(14, 1)));
        await nextTick();
        await nextTick();

        expect(scroller.scrollTop).toBe(1426);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(true);
        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("1 new message");
    });

    // The browser drops a wheel turned while a scroll a script began is still gliding, so the feed
    // ends its own glide there. In the rig the glide stands where the press put it, one screen short.
    describe("a wheel turned while it glides", () => {
        async function pressJump(deltaY: number): Promise<{ scroller: HTMLElement, writes: number[], state: ReturnType<typeof timeline> }> {
            const state = timeline([message(1, anna, at(14, 0))]);
            const wrapper = draw({ timeline: state });
            placeScroll(wrapper, 0);
            await nextTick();
            const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
            await wrapper.get("[data-testid='jump-latest']").trigger("click");
            const top = scroller.scrollTop;
            expect(top).toBe(1000);
            const writes: number[] = [];
            let now = top;
            Object.defineProperty(scroller, "scrollTop", { configurable: true, get: () => now, set: (value: number) => {
                writes.push(value);
                now = value;
            } });

            scroller.dispatchEvent(new WheelEvent("wheel", { deltaY }));
            await nextTick();
            return { scroller, writes, state };
        }

        test("upwards, ends it where it stands, and the reader is no longer taken to the newest message", async () => {
            const { scroller, writes, state } = await pressJump(-100);
            expect(writes).toEqual([1000]);

            state.messages.push(message(2, anna, at(14, 1)));
            await nextTick();
            await nextTick();

            expect(scroller.scrollTop).toBe(1000);
        });

        test("downwards, the way it is going, leaves it be", async () => {
            const { writes } = await pressJump(100);

            expect(writes).toEqual([]);
        });
    });

    test("from the keyboard, hands focus to the newest message, since the button hides once there", async () => {
        const wrapper = mount(MessageFeed, inSession({
            props: { pending: [], personAliasGuid: me, timeline: timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]) },
            attachTo: document.body
        }));
        placeScroll(wrapper, 0);
        await nextTick();

        const jump = wrapper.get("[data-testid='jump-latest']");
        (jump.element as HTMLElement).focus();
        await jump.trigger("click");

        expect(document.activeElement).toBe(wrapper.get("[data-message-id='2']").element);
        wrapper.unmount();
    });
});

// What the view's tail moves is marked on the rows the feed really draws: a group's face and name
// line by its group's key, each row's box and time line as its row's.
describe("the marks the tail reads", () => {
    test("a group's face and name line carry its first row's key, and every row its box and time line", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50)), message(2, anna, at(14, 51)), message(3, ben, at(14, 52))]) });
        const rows = wrapper.findAll("[data-testid='message-row']").map(row => row.element as HTMLElement);
        const keys = rows.map(row => row.dataset.rowKey);

        expect(rows[0].querySelector("[data-tail^='name:']")?.getAttribute("data-tail")).toBe(`name:${keys[0]}`);
        expect(rows[1].querySelector("[data-tail^='face:']")?.getAttribute("data-tail")).toBe(`face:${keys[0]}`);
        expect(rows[0].querySelector("[data-tail^='face:']")).toBeNull();
        expect(rows[2].querySelector("[data-tail^='face:']")?.getAttribute("data-tail")).toBe(`face:${keys[2]}`);
        expect(rows[2].querySelector("[data-tail^='name:']")?.getAttribute("data-tail")).toBe(`name:${keys[2]}`);
        expect(rows.every(row => row.querySelectorAll("[data-tail='box']").length === 1 && row.querySelectorAll("[data-tail='meta']").length === 1)).toBe(true);
    });
});

// Someone else typing is drawn as their next message would be, the feed's newest row, after the
// person's own sends too. It is no message: it is never seen, and Jump to latest neither shows for
// it nor counts it.
describe("someone else typing", () => {
    test("is the feed's newest row, after the stored messages and the person's own sends", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), pending: [pendingRow("a")], isDirectMessage: true, typing: annaTyping });
        const bubble = wrapper.get("[data-testid='typing-bubble']").element;
        const rows = wrapper.findAll("[data-testid='message-row'], [data-testid='pending-row']").map(row => row.element);

        expect(rows).toHaveLength(2);
        expect(rows.every(row => isBefore(row, bubble))).toBe(true);
        expect(wrapper.get("[data-testid='feed-content']").element.contains(bubble)).toBe(true);
        // its layout is its own, so no group rule of the feed's can turn its grid into another box
        expect(bubble.classList.contains("chat-grp")).toBe(false);
    });

    // The bubble is laid out as her next row: with her run newest it continues the run, which
    // gives it the face its last row had and keeps the time under her newest message; with anyone
    // else's newest it starts a group of its own, as her message will.
    test("after the typist's own run it is that run's next row: the face moves to it and the time stays under her message", () => {
        const wrapper = draw({ timeline: timeline([message(1, me, at(14, 50)), message(2, anna, at(14, 58))]), typing: annaTyping });
        const hers = wrapper.get("[data-message-id='2']");

        expect(wrapper.findComponent(TypingBubble).props("isInRun")).toBe(true);
        expect(wrapper.find("[data-testid='typing-names']").exists()).toBe(false);
        expect(hers.attributes("data-position")).toBe("first");
        expect(hers.find("[data-testid='sender-avatar']").exists()).toBe(false);
        expect(hers.find("[data-testid='message-meta']:not([hidden])").exists()).toBe(true);
        expect(hers.find("[data-testid='sender-name']").exists()).toBe(true);
    });

    // Her message sent after the window starts a group, so the bubble starts one as the window
    // closes, rather than her message jogging the feed as it lands.
    test("in her run it starts a group of its own once her run's five minutes are over, and her message gets its face back", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 58))]), typing: annaTyping });
        expect(wrapper.findComponent(TypingBubble).props("isInRun")).toBe(true);

        jest.advanceTimersByTime(3 * 60 * 1000);
        await nextTick();
        expect(wrapper.findComponent(TypingBubble).props("isInRun")).toBe(true);

        jest.advanceTimersByTime(1);
        await nextTick();
        expect(wrapper.findComponent(TypingBubble).props("isInRun")).toBe(false);
        expect(wrapper.get("[data-message-id='1']").attributes("data-position")).toBe("single");
    });

    test("after someone else's message it starts a group of its own, and that message keeps its face", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50)), message(2, ben, at(14, 58))]), typing: annaTyping });
        const bens = wrapper.get("[data-message-id='2']");

        expect(wrapper.findComponent(TypingBubble).props("isInRun")).toBe(false);
        expect(wrapper.get("[data-testid='typing-names']").text()).toBe("Anna Reyes");
        expect(bens.attributes("data-position")).toBe("single");
        expect(bens.find("[data-testid='sender-avatar']").exists()).toBe(true);
    });

    test("her run gets its face back as she stops", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 58))]), typing: annaTyping });

        await wrapper.setProps({ typing: null });

        expect(wrapper.get("[data-message-id='1']").attributes("data-position")).toBe("single");
        expect(wrapper.find("[data-message-id='1'] [data-testid='sender-avatar']").exists()).toBe(true);
    });

    // The name line glides from the bubble into her group as her message lands, so it says what her
    // group's will: a name that changed as it landed would swap in one frame.
    test("her group's name line, as her message lands, reads what the bubble's said", async () => {
        const state = timeline([message(1, ben, at(14, 58))]);
        const wrapper = draw({ timeline: state, typing: annaTyping });
        const said = wrapper.get("[data-testid='typing-names']").text();

        state.messages.push(message(2, anna, at(14, 59)));
        await wrapper.setProps({ typing: null });

        expect(wrapper.get("[data-message-id='2'] [data-testid='sender-name']").text()).toBe(said);
    });

    test("is not drawn while the first page is still loading", async () => {
        const state = timeline([], { isLoaded: false });
        const wrapper = draw({ timeline: state, isDirectMessage: true, typing: annaTyping });
        expect(wrapper.find("[data-testid='typing-bubble']").exists()).toBe(false);

        state.messages.push(message(1, anna, at(14, 50)));
        state.isLoaded = true;
        await nextTick();
        expect(wrapper.find("[data-testid='typing-bubble']").exists()).toBe(true);
    });

    test("is not drawn with no one typing", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), isDirectMessage: true });

        expect(wrapper.find("[data-testid='typing-bubble']").exists()).toBe(false);
    });

    test("a group's bubble has its name line, a direct message's has none", () => {
        const group = draw({ timeline: timeline([message(1, anna, at(14, 50))]), typing: annaTyping });
        const direct = draw({ timeline: timeline([message(1, anna, at(14, 50))]), isDirectMessage: true, typing: annaTyping });

        expect(group.findComponent(TypingBubble).props("isGroup")).toBe(true);
        expect(group.get("[data-testid='typing-names']").text()).toBe("Anna Reyes");
        expect(direct.findComponent(TypingBubble).props("isGroup")).toBe(false);
        expect(direct.find("[data-testid='typing-names']").exists()).toBe(false);
    });

    // What ended someone's typing, and whether it was her message, is the record's: the bubble
    // compares no messages and keeps no memory of what it drew.
    test("the bubble is given no messages, only who types and where it stands", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), typing: annaTyping });

        expect(Object.keys(wrapper.findComponent(TypingBubble).props()).sort()).toEqual(["groupKey", "isGroup", "isInRun", "typing"]);
    });

    test("is never watched as seen, so it is never read as a message", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), isDirectMessage: true, typing: annaTyping });
        await nextTick();

        const bubble = wrapper.get("[data-testid='typing-bubble']").element;
        expect(FakeIntersectionObserver.all.some(observer => [...observer.watched].some(watched => watched === bubble || bubble.contains(watched)))).toBe(false);
    });

    test("scrolled up, typing coming and going is not counted by Jump to latest, and a message after it is counted once", async () => {
        const state = timeline([message(1, anna, at(14, 0))]);
        const wrapper = draw({ timeline: state, isDirectMessage: true });
        placeScroll(wrapper, 0);
        await nextTick();

        await wrapper.setProps({ typing: annaTyping });
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(true);
        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("Jump to latest");

        state.messages.push(message(2, anna, at(14, 1)));
        await wrapper.setProps({ typing: null });
        await nextTick();
        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("1 new message");
    });

    test("leaves the unread strip and the New divider as they were, above it", async () => {
        const state = timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))], { readCursor: 1, unreadCount: 1, firstUnreadId: 2 });
        const wrapper = draw({ timeline: state, isDirectMessage: true });
        const before = wrapper.get("[data-testid='unread-strip']").text();

        await wrapper.setProps({ typing: annaTyping });

        expect(wrapper.get("[data-testid='unread-strip']").text()).toBe(before);
        expect(isBefore(wrapper.get("[data-testid='unread-divider']").element, wrapper.get("[data-testid='typing-bubble']").element)).toBe(true);
    });
});

describe("a send that fails", () => {
    test("is scrolled into view, out from under the feed's bottom fade", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), pending: [pendingRow("a")] });
        await nextTick();
        // the strip over the composer takes its height from the feed
        placeScroll(wrapper, 1500, 2060);

        await wrapper.setProps({ pending: [pendingRow("a", "failed")] });
        await nextTick();
        await nextTick();

        expect((wrapper.get("[data-testid='message-feed']").element as HTMLElement).scrollTop).toBe(2060 - 500);
    });
});

// The person's other tab hands over what failed there, and it is drawn here as a row of this feed.
// Only a message sent on this page says that the person is at the newest end.
describe("a message that failed in the person's other tab", () => {
    const saved = { localId: "other-tab", channelId: "c1", body: "From the other tab", at: now.getTime(), hadMedia: false, isFailed: true };

    function setTab(visibility: "hidden" | "visible"): void {
        Object.defineProperty(document, "visibilityState", { value: visibility, configurable: true });
        document.dispatchEvent(new Event("visibilitychange"));
    }

    afterEach(() => setTab("visible"));

    /** The feed over a real sender and real timelines, whose sends wait for the test's answer. */
    async function opened(): Promise<{ wrapper: VueWrapper, sender: ReturnType<typeof createSender>, arrive: (id: number) => void, fail: (code?: string) => void, scroller: () => HTMLElement, lineBefore: () => string | undefined }> {
        const motion = createMessageMotion();
        const timelines = createTimelines({
            motion,
            mask: platformMask,
            limits: () => ({ history_page_size: 50 }),
            fetchPage: async () => ({ messages: [1, 2, 3].map(id => message(id, anna, at(11, id))), read_cursor: 3, unread_count: 0, first_unread_id: null, has_more: false })
        });
        await timelines.loadNewest("c1");
        let fail: (code: string) => void = () => undefined;
        const sender = createSender({
            send: () => new Promise<SendResult>(resolve => fail = code => resolve({ ok: false, error: { code, severity: "failed" } })),
            timelines,
            personAliasGuid: me,
            newLocalId: () => "sent-here",
            motion
        });
        const Host = defineComponent({
            setup: () => () => h(MessageFeed, { timeline: timelines.state("c1"), pending: sender.pending("c1"), personAliasGuid: me, readCursor: 3 } as never)
        });
        const wrapper = mount(Host, { global: { provide: { ...providedSession({ me: { personAliasGuid: me } }), [messageMotionKey as symbol]: motion } } });
        await flushPromises();
        return {
            wrapper,
            sender,
            arrive: id => timelines.applyEvent("c1", "message.created", message(id, anna, at(12, id))),
            fail: (code = "rpc.transport") => fail(code),
            scroller: () => wrapper.get("[data-testid='message-feed']").element as HTMLElement,
            lineBefore: () => {
                const line = wrapper.find("[data-testid='unread-divider']");
                return line.exists() ? wrapper.findAll("[data-message-id]").find(row => isBefore(line.element, row.element))?.attributes("data-message-id") : undefined;
            }
        };
    }

    test.each(["no failed message", "one that failed before the news", "one that failed after it"])("leaves the New line of a tab come back to where reading stopped, with %s", async when => {
        const room = await opened();
        setTab("hidden");
        if (when.includes("before")) {
            room.sender.follow("c1", [saved]);
            await flushPromises();
        }
        room.arrive(4);
        await flushPromises();
        if (when.includes("after")) {
            room.sender.follow("c1", [saved]);
            await flushPromises();
        }
        setTab("visible");
        await flushPromises();

        expect(room.lineBefore()).toBe("4");
    });

    test("is drawn at the foot and leaves a reader up in the history where they are", async () => {
        const room = await opened();
        placeScroll(room.wrapper, 200);

        room.sender.follow("c1", [saved]);
        await flushPromises();

        expect(room.wrapper.get("[data-testid='pending-row']").text()).toContain("From the other tab");
        expect(room.scroller().scrollTop).toBe(200);
    });

    test("a message sent on this page takes the reader to it, and one that then fails leaves them where they have scrolled since", async () => {
        const room = await opened();
        placeScroll(room.wrapper, 200);

        void room.sender.send("c1", "Sent here");
        await flushPromises();
        expect(room.scroller().scrollTop).toBe(1500);

        placeScroll(room.wrapper, 200);
        room.fail();
        await flushPromises();
        expect(room.wrapper.get("[data-testid='pending-row']").attributes("data-status")).toBe("failed");
        expect(room.scroller().scrollTop).toBe(200);
    });

    // The box says nothing of a message refused for good, and on a phone no list is on screen.
    test("one sent here and refused for good is told where Jump to latest stands to a reader who scrolled up, until they reach it", async () => {
        const room = await opened();
        placeScroll(room.wrapper, 200);
        void room.sender.send("c1", "Sent here");
        await flushPromises();
        placeScroll(room.wrapper, 200);
        const jump = (): DOMWrapper<Element> => room.wrapper.get("[data-testid='jump-latest']");
        expect(jump().text()).toBe("Jump to latest");

        room.fail("rpc.bad_body");
        await flushPromises();
        expect(room.scroller().scrollTop).toBe(200);
        expect(jump().classes()).toContain("is-on");
        expect(jump().text()).toBe("Your message wasn't sent");

        // news that lands meanwhile does not hide it
        room.arrive(4);
        await flushPromises();
        expect(jump().text()).toBe("Your message wasn't sent");

        placeScroll(room.wrapper, 1500);
        await flushPromises();
        placeScroll(room.wrapper, 200);
        await flushPromises();
        expect(jump().text()).toBe("Jump to latest");
    });

    test.each([
        ["one that can still go, which the box speaks for", async (room: Awaited<ReturnType<typeof opened>>) => {
            void room.sender.send("c1", "Sent here");
            await flushPromises();
            placeScroll(room.wrapper, 200);
            room.fail();
        }],
        ["one refused in the other tab", async (room: Awaited<ReturnType<typeof opened>>) => {
            room.sender.follow("c1", [{ ...saved, refusal: { code: "rpc.bad_body", severity: "failed" } }]);
        }]
    ])("Jump to latest keeps its words for %s", async (_, happen) => {
        const room = await opened();
        placeScroll(room.wrapper, 200);

        await happen(room);
        await flushPromises();

        expect(room.wrapper.get("[data-testid='pending-row']").attributes("data-status")).toBe("failed");
        expect(room.wrapper.get("[data-testid='jump-latest']").text()).toBe("Jump to latest");
    });

    test("a message sent as the last one lands takes the reader to it, though as many wait as before", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0))]), pending: [pendingRow("a")] });
        await nextTick();
        placeScroll(wrapper, 200);

        await wrapper.setProps({ pending: [pendingRow("b")] });
        await nextTick();

        expect((wrapper.get("[data-testid='message-feed']").element as HTMLElement).scrollTop).toBe(1500);
    });
});

// Nothing arrives overnight in a quiet room, so only the clock says that its day is over.
describe("a page left open past midnight", () => {
    test("names yesterday's messages Yesterday, and dates the last reply under one of them", async () => {
        const root = message(1, anna, at(14, 50), { reply_count: 1, last_reply_at: at(14, 55), repliers: [] });
        const wrapper = draw({ timeline: timeline([root]), isChannel: true });
        expect(wrapper.get("[data-testid='day-pill']").text()).toBe("Today");
        expect(plain(wrapper.get("[data-testid='thread-summary']").attributes("aria-label")!)).toContain("2:55 PM");

        jest.advanceTimersByTime(8 * 3_600_000);
        await nextTick();
        expect(wrapper.get("[data-testid='day-pill']").text()).toBe("Today");

        jest.advanceTimersByTime(3_600_000);
        await nextTick();
        expect(wrapper.get("[data-testid='day-pill']").text()).toBe("Yesterday");
        expect(plain(wrapper.get("[data-testid='thread-summary']").attributes("aria-label")!)).toContain("yesterday");

        jest.advanceTimersByTime(24 * 3_600_000);
        await nextTick();
        expect(wrapper.get("[data-testid='day-pill']").text()).toBe("Monday");
    });

    // a computer asleep runs no timer, so its midnight is still to come as the page is looked at
    test("is right as the page is looked at again after the computer slept through midnight", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]) });
        jest.setSystemTime(new Date(2026, 9, 13, 8, 0));

        document.dispatchEvent(new Event("visibilitychange"));
        await nextTick();

        expect(wrapper.get("[data-testid='day-pill']").text()).toBe("Yesterday");
    });
});

// A room left open holds hundreds of messages, and each arrival is drawn while the person types.
describe("what one arrival draws again", () => {
    test.each([40, 200])("with %s messages drawn, only the rows beside it", async count => {
        const drawn: number[] = [];
        const state = timeline(Array.from({ length: count }, (_, index) => message(index + 1, index % 3 ? anna : ben, new Date(now.getTime() - (count - index) * 60_000).toISOString())));
        const options = inSession({ props: { pending: [], personAliasGuid: me, timeline: state, isChannel: true } }) as unknown as { global: Record<string, unknown> };
        options.global.mixins = [{
            updated(this: { $options: { __name?: string }, message?: TimelineMessage }) {
                if (this.$options.__name?.startsWith("messageRow.") && this.message) {
                    drawn.push(this.message.id);
                }
            }
        }];
        mount(MessageFeed, options as never);
        await nextTick();
        await nextTick();
        drawn.length = 0;

        state.messages.push(message(count + 1, anna, now.toISOString()));
        await nextTick();
        await nextTick();

        expect(drawn.filter(id => id < count)).toEqual([]);
    });
});

// The composer under the feed grows with its text, its strip of files and its failure strip, and
// takes that height from the feed. A reader at the newest message keeps it in view as the feed
// shrinks; a reader scrolled up is left where they are.
describe("the feed giving height to the composer", () => {
    let resized: Array<{ callback: ResizeObserverCallback, targets: Element[] }> = [];
    let previous: typeof ResizeObserver;

    beforeEach(() => {
        resized = [];
        previous = window.ResizeObserver;
        window.ResizeObserver = class {
            private readonly entry: { callback: ResizeObserverCallback, targets: Element[] };
            constructor(callback: ResizeObserverCallback) {
                this.entry = { callback, targets: [] };
                resized.push(this.entry);
            }
            observe(target: Element): void {
                this.entry.targets.push(target);
            }
            unobserve(): void { /* Nothing is watched apart. */ }
            disconnect(): void {
                this.entry.targets = [];
            }
        } as unknown as typeof ResizeObserver;
    });

    afterEach(() => {
        window.ResizeObserver = previous;
    });

    /** Shrinks the feed's box to a new height, as the composer below it growing does, with no scroll. */
    async function shrinkTo(wrapper: VueWrapper, clientHeight: number): Promise<void> {
        const scroller = wrapper.get("[data-testid='message-feed']").element;
        Object.defineProperty(scroller, "clientHeight", { configurable: true, get: () => clientHeight });
        for (const observer of resized.filter(o => o.targets.includes(scroller))) {
            observer.callback([], observer as unknown as ResizeObserver);
        }
        await nextTick();
    }

    test("a reader at the newest message keeps it in view as the composer's strip appears", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]) });
        placeScroll(wrapper, 1500, 2000, 500);
        await nextTick();

        await shrinkTo(wrapper, 430);

        const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
        expect(scroller.scrollTop).toBe(2000 - 430);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    test("a reader scrolled up is left where they are", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]) });
        placeScroll(wrapper, 800, 2000, 500);
        await nextTick();

        await shrinkTo(wrapper, 430);

        expect((wrapper.get("[data-testid='message-feed']").element as HTMLElement).scrollTop).toBe(800);
    });
});

// A conversation opens at its newest message and a reader there stays there. Whether the reader is
// at the newest message is theirs to change by scrolling, not something to measure again whenever
// the feed happens to change, so rows that grow (a photo, a font, a reaction) and a page that
// replaces the held one at the same count keep a reader at the newest message and leave a reader
// scrolled up alone.
describe("a feed holding its reader at the newest message", () => {
    const channel = "c0000001-0000-4000-8000-000000000000";
    let observers: Array<{ callback: ResizeObserverCallback, targets: Element[] }> = [];
    let previous: typeof ResizeObserver;

    beforeEach(() => {
        observers = [];
        previous = window.ResizeObserver;
        window.ResizeObserver = class {
            private readonly entry: { callback: ResizeObserverCallback, targets: Element[] };
            constructor(callback: ResizeObserverCallback) {
                this.entry = { callback, targets: [] };
                observers.push(this.entry);
            }
            observe(target: Element): void {
                this.entry.targets.push(target);
            }
            unobserve(): void { /* Nothing is watched apart. */ }
            disconnect(): void {
                this.entry.targets = [];
            }
        } as unknown as typeof ResizeObserver;
    });

    afterEach(() => {
        window.ResizeObserver = previous;
    });

    /**
     * The scroller's sizes as a browser lays them out, changeable as content settles; a scroll is
     * clamped to them. It is laid out where the feed scrolled itself as it mounted, at its newest
     * message, which the browser reports with a scroll.
     */
    function layOut(wrapper: VueWrapper, sizes: { scrollHeight: number, clientHeight: number, scrollTop: number }): void {
        const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
        Object.defineProperty(scroller, "scrollHeight", { configurable: true, get: () => sizes.scrollHeight });
        Object.defineProperty(scroller, "clientHeight", { configurable: true, get: () => sizes.clientHeight });
        layContent(wrapper, () => sizes.scrollHeight);
        Object.defineProperty(scroller, "scrollTop", {
            configurable: true,
            get: () => sizes.scrollTop,
            set: (value: number) => sizes.scrollTop = Math.max(0, Math.min(value, sizes.scrollHeight - sizes.clientHeight))
        });
        sizes.scrollTop = Math.max(0, sizes.scrollHeight - sizes.clientHeight);
        scroller.dispatchEvent(new Event("scroll"));
    }

    /**
     * Lets the feed's own smooth scrolls start but not finish, as on the frames after one is asked
     * for: each request is recorded and the scroller stays where it is.
     */
    function holdSmoothScrolls(wrapper: VueWrapper): number[] {
        const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
        const requested: number[] = [];
        scroller.scrollTo = ((options: ScrollToOptions) => {
            requested.push(options.top ?? 0);
        }) as typeof scroller.scrollTo;
        return requested;
    }

    /** A scroll event with the scroller where it is, as the browser reports a frame after the feed scrolled itself. */
    function echoScroll(wrapper: VueWrapper): void {
        wrapper.get("[data-testid='message-feed']").element.dispatchEvent(new Event("scroll"));
    }

    /** Scrolls the reader to a place, as their own scrolling does. */
    function scrollReader(wrapper: VueWrapper, top: number): void {
        const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
        scroller.scrollTop = top;
        scroller.dispatchEvent(new Event("scroll"));
    }

    /** Tells every size observer its target changed, as the browser does after layout. */
    async function resize(): Promise<void> {
        for (const observer of observers) {
            observer.callback([], observer as unknown as ResizeObserver);
        }
        await nextTick();
    }

    function page(ids: number[], hasMore: boolean) {
        return {
            messages: [...ids].sort((a, b) => b - a).map(id => message(id, anna, at(14, id % 60))),
            read_cursor: null,
            unread_count: 0,
            first_unread_id: null,
            has_more: hasMore
        };
    }

    test("a held conversation whose newest page replaces it at the same count opens at the newest message, its new rows watched", async () => {
        let answer = page([1, 2, 3], true);
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 3 }), fetchPage: async () => answer });
        await timelines.loadNewest(channel);
        timelines.leave(channel);

        const wrapper = draw({ timeline: timelines.state(channel) });
        const sizes = { scrollHeight: 600, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 600);
        expect(sizes.scrollTop).toBe(100);

        // the room was busy, so the newest page replaces the held one, and its rows are taller
        answer = page([20, 21, 22], true);
        await timelines.loadNewest(channel);
        sizes.scrollHeight = 900;
        await nextTick();
        await nextTick();

        const rows = wrapper.findAll("[data-message-id]");
        expect(rows.map(row => row.attributes("data-message-id"))).toEqual(["20", "21", "22"]);
        expect(rows.every(row => row.attributes("data-observed") === "true")).toBe(true);
        expect(sizes.scrollTop).toBe(400);
    });

    test("a row that grows after the feed is drawn keeps a reader at the newest message", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]) });
        const sizes = { scrollHeight: 600, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 600);
        expect(sizes.scrollTop).toBe(100);

        // no new message and the feed's own box unchanged: an image decoding, a font swapping in
        sizes.scrollHeight = 760;
        await resize();

        expect(sizes.scrollTop).toBe(260);
        // the content, not only the box, is what is watched
        const watched = observers.flatMap(observer => observer.targets);
        expect(watched.some(target => (target as HTMLElement).dataset.testid === "feed-content")).toBe(true);
    });

    test("a reader at the newest message whose last row grew still follows the next message, and Jump stays hidden", async () => {
        const state = timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]);
        const wrapper = draw({ timeline: state });
        const sizes = { scrollHeight: 600, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 600);

        // the last row grows well past the near-the-bottom margin with no scroll, then someone sends
        sizes.scrollHeight = 760;
        state.messages.push(message(3, anna, at(14, 2)));
        await nextTick();
        sizes.scrollHeight = 820;
        await nextTick();
        await nextTick();

        expect(sizes.scrollTop).toBe(320);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    test("a reader scrolled up stays where they are when content grows and when the timeline is replaced", async () => {
        let answer = page([1, 2, 3], true);
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 3 }), fetchPage: async () => answer });
        await timelines.loadNewest(channel);

        const wrapper = draw({ timeline: timelines.state(channel) });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 700);

        sizes.scrollHeight = 2300;
        await resize();
        expect(sizes.scrollTop).toBe(700);

        answer = page([20, 21, 22], true);
        await timelines.loadNewest(channel);
        await nextTick();
        await nextTick();
        expect(sizes.scrollTop).toBe(700);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(true);
    });

    // The browser reports a scroll the feed made a frame later, after the frame's layout. A row
    // that grew in that frame puts the reader more than the margin above the bottom by then, but
    // the reader has not moved, so they are still at the newest message and kept there.
    test("the feed's scroll to follow a message, reported after the next row grew, leaves the reader at the newest message", async () => {
        const state = timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]);
        const wrapper = draw({ timeline: state });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);

        state.messages.push(message(3, anna, at(14, 2)));
        sizes.scrollHeight = 2100;
        await nextTick();
        await nextTick();
        expect(sizes.scrollTop).toBe(1600);

        sizes.scrollHeight = 2300;
        echoScroll(wrapper);
        await resize();

        expect(sizes.scrollTop).toBe(1800);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    test("a photo that loads in the frame after the feed was kept at the newest message for the one before it keeps the reader there", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]) });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);

        sizes.scrollHeight = 2200;
        await resize();
        expect(sizes.scrollTop).toBe(1700);

        // the next photo decodes before the browser reports the scroll that kept the reader there
        sizes.scrollHeight = 2350;
        echoScroll(wrapper);
        await resize();

        expect(sizes.scrollTop).toBe(1850);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    // A row in Mentions or Threads opens its conversation at the message. Until the timeline holds
    // it the room keeps its skeleton, so the newest page is never painted first and then left.
    describe("a landing named as the room opens", () => {
        /**
         * Lays message 1's row out 800px down the feed's content once it is drawn, 40px tall: 700px
         * above the feed's top at its newest end. A landing reads where the row is laid out, which
         * no transform moves, so that is what is laid out here.
         */
        function placeLanding(): { mockRestore: () => void } {
            return layOutRows({ "1": { top: 800, height: 40 } });
        }

        function isFlashing(wrapper: VueWrapper, id: number): boolean {
            return wrapper.findAllComponents(MessageRow).some(row => row.props("message")?.id === id && row.props("isFlashing"));
        }

        async function ticks(): Promise<void> {
            for (let i = 0; i < 4; i++) {
                await nextTick();
            }
        }

        // Opened after the first load, as a mention is, the feed is blank until the landing is held.
        test("not yet held, draws no skeleton and paints no message row", async () => {
            const wrapper = draw({ timeline: timeline([2, 3].map(id => message(id, anna, at(14, id))), { hasMore: true }), landOnId: 1 });
            await ticks();

            expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
            expect(wrapper.findAll("[data-message-id]")).toHaveLength(0);
            expect(wrapper.emitted("firstShown")).toBeUndefined();
        });

        test("once held, the first paint already has the message in view with no glide, then flashes it", async () => {
            const spy = placeLanding();
            try {
                const state = timeline([2, 3].map(id => message(id, anna, at(14, id))), { hasMore: true });
                const wrapper = draw({ timeline: state, landOnId: 1 });
                const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
                layOut(wrapper, sizes);
                const requested = holdSmoothScrolls(wrapper);

                state.messages.unshift(message(1, anna, at(14, 1)));
                await ticks();

                expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
                expect(sizes.scrollTop).toBe(1500 - 700 - (500 - 40) / 2);
                expect(requested).toEqual([]);
                expect(isFlashing(wrapper, 1)).toBe(true);
                expect(wrapper.emitted("firstShown")).toBeTruthy();
            }
            finally {
                spy.mockRestore();
            }
        });

        test("mounted with its message already held, opens at it with no glide", async () => {
            const spy = placeLanding();
            try {
                const wrapper = draw({ timeline: timeline([1, 2, 3].map(id => message(id, anna, at(14, id)))), landOnId: 1 });
                const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
                layOut(wrapper, sizes);
                const requested = holdSmoothScrolls(wrapper);
                await ticks();

                expect(sizes.scrollTop).toBe(1500 - 700 - (500 - 40) / 2);
                expect(requested).toEqual([]);
                expect(isFlashing(wrapper, 1)).toBe(true);
            }
            finally {
                spy.mockRestore();
            }
        });

        // Told before any row there is seen, so what the jump went over is not taken as read.
        test("tells of the jump, opened at the message or brought to it later, and not of opening at the newest", async () => {
            const spy = placeLanding();
            try {
                const rows = (): TimelineState => timeline([1, 2, 3].map(id => message(id, anna, at(14, id))));
                const opened = draw({ timeline: rows(), landOnId: 1 });
                await ticks();
                expect(opened.emitted("jumped")).toHaveLength(1);

                const later = draw({ timeline: rows() });
                await ticks();
                expect(later.emitted("jumped")).toBeUndefined();
                await later.setProps({ landOnId: 1 });
                await ticks();
                expect(later.emitted("jumped")).toHaveLength(1);
            }
            finally {
                spy.mockRestore();
            }
        });

        // Another row's flash or greeting ending, a live mention's among them, says nothing about
        // the landed message's: only its own flash ending lets it go.
        test("keeps the landed message's flash until that message's own flash ends", async () => {
            const spy = placeLanding();
            try {
                const wrapper = draw({ timeline: timeline([1, 2, 3].map(id => message(id, anna, at(14, id)))), landOnId: 1 });
                layOut(wrapper, { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 });
                await ticks();
                expect(isFlashing(wrapper, 1)).toBe(true);

                await wrapper.get("[data-message-id='2']").trigger("animationend", { animationName: "chat-flash" });
                expect(isFlashing(wrapper, 1)).toBe(true);

                await wrapper.get("[data-message-id='1']").trigger("animationend", { animationName: "chat-flash" });
                expect(isFlashing(wrapper, 1)).toBe(false);
            }
            finally {
                spy.mockRestore();
            }
        });

        // A timeline replaced after a reconnect far behind, or an older range let go, lets the
        // landed message go; the person scrolling back past it later reads it there, and the feed
        // neither glides them to it nor flashes it again.
        test("lands once: the message let go and held again is not landed on again", async () => {
            const spy = placeLanding();
            try {
                const state = timeline([1, 2, 3].map(id => message(id, anna, at(14, id))));
                const wrapper = draw({ timeline: state, landOnId: 1 });
                layOut(wrapper, { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 });
                await ticks();
                await wrapper.get("[data-message-id='1']").trigger("animationend", { animationName: "chat-flash" });
                const requested = holdSmoothScrolls(wrapper);

                state.messages.splice(0, 3, ...[7, 8, 9].map(id => message(id, anna, at(14, id))));
                await ticks();
                state.messages.unshift(...[1, 2, 3].map(id => message(id, anna, at(14, id))));
                await ticks();

                expect(isFlashing(wrapper, 1)).toBe(false);
                expect(requested).toEqual([]);
            }
            finally {
                spy.mockRestore();
            }
        });

        // The unread strip's press opens the conversation at the first unread far back: the feed
        // paints with the New divider just under the band the day label keeps, where the strip's
        // own jump puts it, and flashes nothing, since it is where reading stopped, not a find.
        test("opened at the first unread by the unread strip, paints the New divider under the top band with no glide and no flash", async () => {
            // the divider 600px above the feed's top at its newest end, the first unread under it
            const spy = layOutRows({ divider: { top: 900, height: 20 }, "10": { top: 920, height: 40 } });
            try {
                const state = timeline([40, 41, 42].map(id => message(id, anna, at(14, id))), { hasMore: true, readCursor: 9, unreadCount: 30, firstUnreadId: 10 });
                const window = reactive({ messages: [8, 9, 10, 11, 12].map(id => message(id, anna, at(13, id))), hasMore: true, hasNewer: true, isLoaded: true }) as FeedWindow;
                const wrapper = draw({ timeline: state, feedWindow: window, readCursor: 9, landOnId: 10, isLandingUnread: true });
                const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
                layOut(wrapper, sizes);
                const requested = holdSmoothScrolls(wrapper);
                await ticks();

                expect(isBefore(wrapper.get("[data-testid='unread-divider']").element, wrapper.get("[data-message-id='10']").element)).toBe(true);
                expect(sizes.scrollTop).toBe(1500 - 600 - 52);
                expect(requested).toEqual([]);
                expect(isFlashing(wrapper, 10)).toBe(false);
            }
            finally {
                spy.mockRestore();
            }
        });

        // The open showed the newest messages, so the row's read position already names the
        // newest as the strip is pressed; the feed drawn afresh at the first unread still draws the
        // visit's line the strip pointed at, above it.
        test("opened at the first unread by the unread strip after the open's read reached the newest, still draws the New divider above it", () => {
            const state = timeline([40, 41, 42].map(id => message(id, anna, at(14, id))), { hasMore: true, readCursor: 9, unreadCount: 30, firstUnreadId: 10 });
            const window = reactive({ messages: [8, 9, 10, 11, 12].map(id => message(id, anna, at(13, id))), hasMore: true, hasNewer: true, isLoaded: true }) as FeedWindow;
            const wrapper = draw({ timeline: state, feedWindow: window, readCursor: 42, landOnId: 10, isLandingUnread: true });

            const divider = wrapper.get("[data-testid='unread-divider']");
            expect(isBefore(wrapper.get("[data-message-id='9']").element, divider.element)).toBe(true);
            expect(isBefore(divider.element, wrapper.get("[data-message-id='10']").element)).toBe(true);
        });

        // Any other landing keeps the line as the row's read position names it.
        test("opened at a found message after the open's read reached the newest, draws no New divider", () => {
            const state = timeline([40, 41, 42].map(id => message(id, anna, at(14, id))), { hasMore: true, readCursor: 9, unreadCount: 30, firstUnreadId: 10 });
            const window = reactive({ messages: [8, 9, 10, 11, 12].map(id => message(id, anna, at(13, id))), hasMore: true, hasNewer: true, isLoaded: true }) as FeedWindow;
            const wrapper = draw({ timeline: state, feedWindow: window, readCursor: 42, landOnId: 10 });

            expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);
        });

        test("that stops, paints the newest page at the newest message with no flash", async () => {
            const wrapper = draw({ timeline: timeline([2, 3].map(id => message(id, anna, at(14, id))), { hasMore: true }), landOnId: 1 });
            const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
            layOut(wrapper, sizes);
            sizes.scrollTop = 0;

            await wrapper.setProps({ landOnId: null });
            await ticks();

            expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
            expect(wrapper.findAll("[data-message-id]")).toHaveLength(2);
            expect(sizes.scrollTop).toBe(1500);
            expect(isFlashing(wrapper, 2) || isFlashing(wrapper, 3)).toBe(false);
            expect(wrapper.emitted("firstShown")).toBeTruthy();
        });
    });

    // While the first unread is older than every row held, the divider stands at the page's top.
    // Scrolling there only paged older messages in above, a page or two a press, the divider
    // moving up with them; the press asks for the conversation opened at the first unread instead,
    // one step however far back.
    test("the unread strip's press with the first unread older than every row held asks for the conversation opened at it, and scrolls and pages nothing", async () => {
        const loadOlder = jest.fn(async () => undefined);
        const wrapper = draw({
            timeline: timeline([20, 21, 22].map(id => message(id, anna, at(14, id))), { hasMore: true, readCursor: 4, unreadCount: 18, firstUnreadId: 5 }),
            loadOlder
        });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        const requested = holdSmoothScrolls(wrapper);
        const divider = wrapper.get("[data-testid='unread-divider']").element;
        divider.getBoundingClientRect = () => ({ top: -600, bottom: -580, height: 20, left: 0, right: 100, width: 100, x: 0, y: -600, toJSON: () => ({}) });
        FakeIntersectionObserver.report(divider, false);
        await nextTick();

        await wrapper.get(".chat-strip-jump").trigger("click");
        await flushPromises();

        expect(wrapper.emitted("jumpToUnread")).toEqual([[5]]);
        expect(requested).toEqual([]);
        expect(loadOlder).not.toHaveBeenCalled();
    });

    // Every landing in an open feed, the unread strip's press and a find alike, puts its message in
    // place with one write and holds that row still while photos, link cards and reactions settle
    // above or below it, until the person scrolls. Each cell lays its rows out by their place in the
    // content, which no transform moves; a row settling above moves every row under it down.
    describe("a landing placed once and held", () => {
        /** How far what settled above the laid-out rows has moved them down. */
        let above = 0;
        let rows: { mockRestore: () => void } | null = null;

        beforeEach(() => {
            above = 0;
        });

        afterEach(() => {
            rows?.mockRestore();
            rows = null;
        });

        /** Lays the rows named out, each moved down by what settled above it. */
        function layRows(laid: Record<string, { top: number, height: number }>): void {
            rows?.mockRestore();
            rows = layOutRows(laid, () => above);
        }

        /**
         * Every scroll the feed asks for from here, in order: a place set at once, or a glide or a
         * jump asked of the browser, which leaves the scroller where it is, as on the frames after
         * one is asked for.
         */
        function recordScrolls(wrapper: VueWrapper, sizes: { scrollHeight: number, clientHeight: number, scrollTop: number }): string[] {
            const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
            const asked: string[] = [];
            Object.defineProperty(scroller, "scrollTop", {
                configurable: true,
                get: () => sizes.scrollTop,
                set: (value: number) => {
                    asked.push(`set ${value}`);
                    sizes.scrollTop = Math.max(0, Math.min(value, sizes.scrollHeight - sizes.clientHeight));
                }
            });
            scroller.scrollTo = ((options: ScrollToOptions) => {
                asked.push(`${options.behavior === "smooth" ? "glide" : "jump"} ${options.top}`);
            }) as typeof scroller.scrollTo;
            return asked;
        }

        /** The feed's entrance, by its class coming and going from here, which is what plays it. */
        function recordEntrances(wrapper: VueWrapper): boolean[] {
            const element = wrapper.get("[data-testid='message-feed']").element;
            const seen: boolean[] = [];
            new MutationObserver(() => seen.push(element.classList.contains("is-entering"))).observe(element, { attributes: true, attributeFilter: ["class"] });
            return seen;
        }

        function scrollerOf(wrapper: VueWrapper): HTMLElement {
            return wrapper.get("[data-testid='message-feed']").element as HTMLElement;
        }

        /** A row above the landing settling taller, as a photo or a link card does, and the size watchers after. */
        async function settleAbove(sizes: { scrollHeight: number }, by: number): Promise<void> {
            above += by;
            sizes.scrollHeight += by;
            await resize();
        }

        /** A row below the landing settling taller, or a message arriving there, and the size watchers after. */
        async function settleBelow(sizes: { scrollHeight: number }, by: number): Promise<void> {
            sizes.scrollHeight += by;
            await resize();
        }

        async function ticks(): Promise<void> {
            for (let i = 0; i < 4; i++) {
                await nextTick();
            }
        }

        function isFlashing(wrapper: VueWrapper, id: number): boolean {
            return wrapper.findAllComponents(MessageRow).some(row => row.props("message")?.id === id && row.props("isFlashing"));
        }

        /** Where the first unread stands once the press lands: its divider 52px under the feed's top, where reading starts. */
        const atReadingTop = 900 - 52 - 20;

        /**
         * A room with four unread from message 2, at its newest end (1500 of 2000) with the New
         * divider off screen: the divider 880px down the content and 20px tall, message 2 under it,
         * message 4 at 1000 for a find.
         */
        async function unreadRoom(ids = [1, 2, 3, 4, 5]): Promise<{ state: TimelineState, wrapper: VueWrapper, sizes: { scrollHeight: number, clientHeight: number, scrollTop: number }, asked: string[] }> {
            const state = timeline(ids.map(id => message(id, anna, at(14, id))), { readCursor: 1, unreadCount: 4, firstUnreadId: 2 });
            const wrapper = draw({ timeline: state });
            const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
            layOut(wrapper, sizes);
            const first = String(ids.find(id => id >= 2));
            layRows({ divider: { top: 880, height: 20 }, [first]: { top: 900, height: 40 }, "4": { top: 1000, height: 40 } });
            FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
            await nextTick();
            return { state, wrapper, sizes, asked: recordScrolls(wrapper, sizes) };
        }

        async function press(wrapper: VueWrapper): Promise<void> {
            await wrapper.get(".chat-strip-jump").trigger("click");
            await ticks();
        }

        /** Where a find on a row 800px down the content lands: in the middle of the feed. */
        const centred = 800 - (500 - 40) / 2;

        /** A room of five at its newest end (1500 of 2000), message 13 laid out where given and message 14 at 1000, which finds land on. */
        function findRoom(top = 800, extra: Partial<FeedProps> = {}): { state: TimelineState, wrapper: VueWrapper, sizes: { scrollHeight: number, clientHeight: number, scrollTop: number }, asked: string[] } {
            const state = timeline([11, 12, 13, 14, 15].map(id => message(id, anna, at(14, id))));
            const wrapper = draw({ timeline: state, ...extra });
            const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
            layOut(wrapper, sizes);
            layRows({ "13": { top, height: 40 }, "14": { top: 1000, height: 40 } });
            return { state, wrapper, sizes, asked: recordScrolls(wrapper, sizes) };
        }

        async function find(wrapper: VueWrapper, id = 13): Promise<void> {
            await wrapper.setProps({ landOnId: id });
            await ticks();
        }

        test("the unread strip's press puts the first unread where reading starts, its divider above it, with one write and no glide", async () => {
            const { wrapper, sizes, asked } = await unreadRoom();

            await press(wrapper);
            echoScroll(wrapper);
            await resize();

            expect(asked).toEqual([`set ${atReadingTop}`]);
            expect(sizes.scrollTop).toBe(atReadingTop);
            expect(wrapper.emitted("jumpToUnread")).toBeUndefined();
        });

        // A first unread inside the rows held but no longer among them, as one deleted since the
        // page was read, has nothing further back to open: the divider stands above the next row,
        // and the press puts that row where reading starts.
        test("the unread strip's press with the first unread gone from the rows held puts the next row where reading starts", async () => {
            const { wrapper, sizes, asked } = await unreadRoom([1, 3, 4, 5]);

            await press(wrapper);

            expect(asked).toEqual([`set ${atReadingTop}`]);
            expect(sizes.scrollTop).toBe(atReadingTop);
            expect(wrapper.emitted("jumpToUnread")).toBeUndefined();
        });

        // The press puts the rows in place at once, so the strip it ends goes with them, in the
        // frame they are drawn. Waiting for the browser's report of the divider kept the strip
        // solid over the still rows for a few frames, and its fade after drew two lines of words
        // over each other at the feed's top.
        test("the unread strip's press takes the strip away with the rows it puts in place, before the browser reports the divider, and at once rather than fading over them", async () => {
            const { wrapper } = await unreadRoom();
            expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);

            await press(wrapper);

            const strip = wrapper.get("[data-testid='unread-strip']");
            expect(strip.classes()).not.toContain("is-on");
            expect(strip.classes()).toContain("is-cut");
        });

        // Only a landing cuts it: the person scrolling the divider into view, or the strip coming
        // back after a landing, keeps its fade both ways.
        test("after the press, the strip is done for the visit: scrolling away from the line does not bring it back", async () => {
            const { wrapper } = await unreadRoom();
            await press(wrapper);
            FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
            await nextTick();

            expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(false);
        });

        test("a find that leaves the New divider off screen keeps the strip", async () => {
            const { wrapper } = await unreadRoom();
            layRows({ divider: { top: 880, height: 20 }, "2": { top: 900, height: 40 }, "4": { top: 1800, height: 40 } });

            await find(wrapper, 4);

            expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);
        });

        test("held there, a row above settling puts the first unread back, and the browser's report of that write decides nothing", async () => {
            const { wrapper, sizes } = await unreadRoom();
            await press(wrapper);

            echoScroll(wrapper);
            await settleAbove(sizes, 100);
            echoScroll(wrapper);
            await settleAbove(sizes, 60);

            expect(sizes.scrollTop).toBe(atReadingTop + 160);
        });

        test("held there, rows below settling and arriving move nothing", async () => {
            const { wrapper, sizes, asked } = await unreadRoom();
            await press(wrapper);

            await settleBelow(sizes, 100);
            echoScroll(wrapper);
            await settleBelow(sizes, 200);

            expect(sizes.scrollTop).toBe(atReadingTop);
            expect(asked).toEqual([`set ${atReadingTop}`]);
        });

        test("the person's own scroll ends the hold: what settles above after moves nothing, and back at the newest end they follow what arrives", async () => {
            const { wrapper, sizes } = await unreadRoom();
            await press(wrapper);
            expect(sizes.scrollTop).toBe(atReadingTop);

            scrollReader(wrapper, atReadingTop - 30);
            await settleAbove(sizes, 100);
            expect(sizes.scrollTop).toBe(atReadingTop - 30);

            scrollReader(wrapper, sizes.scrollHeight - sizes.clientHeight);
            await settleBelow(sizes, 100);

            expect(sizes.scrollTop).toBe(sizes.scrollHeight - sizes.clientHeight);
            expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
        });

        // The person takes the scroller with a wheel, a finger, a press on the scrollbar or a key
        // before the browser has reported any scroll of theirs: the hold is over at once, so a row
        // settling in that frame is not put back against them.
        test.each(["wheel", "touchstart", "pointerdown", "keydown"])("a %s on the feed ends the hold before any scroll", async type => {
            const { wrapper, sizes } = await unreadRoom();
            await press(wrapper);
            expect(sizes.scrollTop).toBe(atReadingTop);

            scrollerOf(wrapper).dispatchEvent(new Event(type));
            await settleAbove(sizes, 100);

            expect(sizes.scrollTop).toBe(atReadingTop);
        });

        // The browser keeps the first row it sees still as rows above it settle, and reports that as
        // a scroll the feed did not ask for. While the feed holds a row itself it turns that off.
        test("while it holds, the feed's scroll anchoring is off, and on again once the hold ends and once the feed is gone", async () => {
            const { wrapper } = await unreadRoom();
            const scroller = scrollerOf(wrapper);
            // a browser without scroll anchoring knows no such style until one is set
            expect(scroller.style.overflowAnchor ?? "").toBe("");

            await press(wrapper);
            expect(scroller.style.overflowAnchor).toBe("none");

            scrollReader(wrapper, atReadingTop - 30);
            expect(scroller.style.overflowAnchor).toBe("");

            await press(wrapper);
            expect(scroller.style.overflowAnchor).toBe("none");
            wrapper.unmount();

            expect(scroller.style.overflowAnchor).toBe("");
        });

        test("a landing whose place is within the newest message's reach is at the newest message, and follows what arrives", async () => {
            const { wrapper, sizes, asked } = findRoom(1700);

            await find(wrapper);
            expect(asked).toEqual([`set ${1700 - (500 - 40) / 2}`]);
            await settleBelow(sizes, 100);

            expect(sizes.scrollTop).toBe(1600);
            expect(scrollerOf(wrapper).style.overflowAnchor).toBe("");
        });

        test("an older page going in above a held find leaves the find where it stands", async () => {
            const { state, wrapper, sizes } = findRoom(800, { loadOlder: async () => undefined });
            await find(wrapper);
            expect(sizes.scrollTop).toBe(centred);

            state.messages.unshift(...[7, 8, 9, 10].map(id => message(id, anna, at(13, id))));
            above += 600;
            sizes.scrollHeight += 600;
            await ticks();
            await resize();

            expect(sizes.scrollTop).toBe(centred + 600);
        });

        // Reading with no landing, the row at the top of the view is the one the reader is on: an
        // older page going in above it leaves it where it stands, and so do rows above settling
        // after, until the person scrolls again.
        test("an older page going in above a reader with no landing keeps the row at the top where it stands, through what settles after", async () => {
            const state = timeline([10, 11, 12, 13, 14].map(id => message(id, anna, at(14, id))), { hasMore: true });
            const wrapper = draw({ timeline: state, loadOlder: async () => undefined });
            const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
            layOut(wrapper, sizes);
            layRows({ "10": { top: 400, height: 300 }, "11": { top: 700, height: 300 }, "12": { top: 1000, height: 300 }, "13": { top: 1300, height: 300 }, "14": { top: 1600, height: 300 } });
            scrollReader(wrapper, 800);

            // the page is laid out once it is drawn, after the feed read where the reader stood
            state.messages.unshift(...[6, 7, 8, 9].map(id => message(id, anna, at(13, id))));
            await nextTick();
            above += 600;
            sizes.scrollHeight += 600;
            await ticks();
            expect(sizes.scrollTop).toBe(1400);

            await settleAbove(sizes, 100);

            expect(sizes.scrollTop).toBe(1500);
        });

        test("a find in the open feed, off screen, is put in the middle with one write, enters, flashes and takes focus, and stays there as a card settles above", async () => {
            const { wrapper, sizes, asked } = findRoom();
            const entrances = recordEntrances(wrapper);
            const focus = jest.spyOn(wrapper.get("[data-message-id='13']").element as HTMLElement, "focus");

            await find(wrapper);

            expect(asked).toEqual([`set ${centred}`]);
            expect(entrances).toContain(true);
            expect(wrapper.get("[data-testid='message-feed']").classes()).toContain("is-entering");
            expect(isFlashing(wrapper, 13)).toBe(true);
            expect(focus).toHaveBeenCalledWith({ preventScroll: true });

            await settleAbove(sizes, 100);
            expect(sizes.scrollTop).toBe(centred + 100);
        });

        test("a find already on screen moves to the middle at once with no entrance", async () => {
            const { wrapper, sizes, asked } = findRoom(1600);
            const entrances = recordEntrances(wrapper);

            await find(wrapper);

            expect(asked).toEqual([`set ${1600 - (500 - 40) / 2}`]);
            expect(sizes.scrollTop).toBe(1600 - (500 - 40) / 2);
            expect(entrances).toEqual([]);
            expect(isFlashing(wrapper, 13)).toBe(true);
        });

        test("with less motion asked for, a find is placed by the same one write and does not enter", async () => {
            const previous = window.matchMedia;
            window.matchMedia = ((query: string) => ({ matches: query.includes("reduced-motion"), addEventListener: () => undefined, removeEventListener: () => undefined })) as unknown as typeof window.matchMedia;
            try {
                const { wrapper, asked } = findRoom();
                const entrances = recordEntrances(wrapper);

                await find(wrapper);

                expect(asked).toEqual([`set ${centred}`]);
                expect(entrances).toEqual([]);
            }
            finally {
                window.matchMedia = previous;
            }
        });

        // The message lands in the render that puts the landing's ring on, after the feed read that
        // the reader was at the newest and before the row is put in place.
        test("a message arriving as a find is put in place leaves the reader at the find, and is counted for Jump to latest", async () => {
            const { state, wrapper, sizes } = findRoom();

            await wrapper.setProps({ landOnId: 13 });
            state.messages.push(message(16, anna, at(14, 16)));
            await ticks();

            expect(sizes.scrollTop).toBe(centred);
            expect(scrollerOf(wrapper).style.overflowAnchor).toBe("none");
            expect(wrapper.get("[data-testid='jump-latest']").text()).toContain("1 new message");
        });

        // The send is answered as it is by the platform: its message goes in, naming the send, and the
        // row still sending comes out, in one change.
        test("a send answered after its sender went to a find leaves them at the find", async () => {
            const { state, wrapper, sizes } = findRoom(800, { pending: [pendingRow("k1")] });
            await find(wrapper);
            expect(sizes.scrollTop).toBe(centred);

            state.messages.push(message(16, me, at(14, 16), { body: "pending k1", client_key: "k1" }));
            await wrapper.setProps({ pending: [] });
            await ticks();

            expect(sizes.scrollTop).toBe(centred);
            expect(scrollerOf(wrapper).style.overflowAnchor).toBe("none");
            await settleAbove(sizes, 100);
            expect(sizes.scrollTop).toBe(centred + 100);
        });

        test("a send answered after its sender scrolled up leaves them where they read", async () => {
            const { state, wrapper, sizes } = findRoom(800, { pending: [pendingRow("k1")] });
            await wrapper.setProps({ pending: [pendingRow("k1"), pendingRow("k2")] });
            await ticks();
            expect(sizes.scrollTop).toBe(1500);
            sizes.scrollTop = 600;
            echoScroll(wrapper);

            state.messages.push(message(16, me, at(14, 16), { body: "pending k1", client_key: "k1" }));
            await wrapper.setProps({ pending: [pendingRow("k2")] });
            await ticks();

            expect(sizes.scrollTop).toBe(600);
        });

        test("a send answered while its sender is still at the newest message keeps them there", async () => {
            const { state, wrapper, sizes } = findRoom();
            await wrapper.setProps({ pending: [pendingRow("k1")] });
            await ticks();
            expect(sizes.scrollTop).toBe(1500);

            sizes.scrollHeight += 60;
            state.messages.push(message(16, me, at(14, 16), { body: "pending k1", client_key: "k1" }));
            await wrapper.setProps({ pending: [] });
            await ticks();

            expect(sizes.scrollTop).toBe(1560);
        });

        test("a feed drawn afresh at a landing keeps it there as rows settle above after its paint", async () => {
            const state = timeline([1, 2, 3, 4, 5].map(id => message(id, anna, at(14, id))));
            layRows({ "3": { top: 800, height: 40 } });
            const wrapper = draw({ timeline: state, landOnId: 3 });
            const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
            layOut(wrapper, sizes);
            await ticks();
            expect(sizes.scrollTop).toBe(centred);

            await settleAbove(sizes, 100);

            expect(sizes.scrollTop).toBe(centred + 100);
        });

        test("a held row taken away ends the hold with no write", async () => {
            const { state, wrapper, sizes, asked } = findRoom();
            await find(wrapper);

            state.messages.splice(2, 1);
            await ticks();
            await settleAbove(sizes, 100);

            expect(asked).toEqual([`set ${centred}`]);
            expect(scrollerOf(wrapper).style.overflowAnchor).toBe("");
        });

        // Mark as read takes the strip's room from the top of the feed's clip: neither the content
        // nor the scroller changes size, so only the clip's own box says the rows moved up.
        test("Mark as read while a find is held keeps the found row where it stands as the strip's room goes", async () => {
            const { wrapper, sizes } = await unreadRoom();
            await find(wrapper, 4);
            expect(sizes.scrollTop).toBe(1000 - (500 - 40) / 2);

            await wrapper.get("[data-testid='mark-read']").trigger("click");
            above -= 38;
            const clip = wrapper.get("[data-testid='feed-clip']").element;
            for (const observer of observers.filter(o => o.targets.includes(clip))) {
                observer.callback([], observer as unknown as ResizeObserver);
            }
            await nextTick();

            expect(sizes.scrollTop).toBe(1000 - (500 - 40) / 2 - 38);
        });

        // What is held is the first unread message, not the divider over it: a reread that finds
        // everything read takes the divider and the strip's room away, and the message stays.
        test("a held unread landing whose divider goes keeps the first unread where it stands", async () => {
            const { state, wrapper, sizes } = await unreadRoom();
            await press(wrapper);

            (state as { firstUnreadId: number | null }).firstUnreadId = null;
            await ticks();
            expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);
            above -= 20 + 38;
            sizes.scrollHeight -= 20 + 38;
            await resize();

            expect(sizes.scrollTop).toBe(atReadingTop - 58);
        });

        test("a send while held takes the reader to the newest message and ends the hold, so a row settling after does not pull them back", async () => {
            const { wrapper, sizes } = await unreadRoom();
            await press(wrapper);
            expect(sizes.scrollTop).toBe(atReadingTop);

            await wrapper.setProps({ pending: [pendingRow("k1")] });
            await ticks();
            expect(sizes.scrollTop).toBe(1500);
            expect(scrollerOf(wrapper).style.overflowAnchor).toBe("");

            await settleAbove(sizes, 100);

            expect(sizes.scrollTop).toBe(1600);
        });

        test("Jump to latest while held ends the hold at once and glides to the newest message, so a row settling on the way does not pull the reader back", async () => {
            const { wrapper, sizes, asked } = await unreadRoom();
            await press(wrapper);
            expect(sizes.scrollTop).toBe(atReadingTop);

            await wrapper.get("[data-testid='jump-latest']").trigger("click");
            expect(asked).toContain("glide 1500");
            expect(scrollerOf(wrapper).style.overflowAnchor).toBe("");

            await settleAbove(sizes, 100);

            expect(sizes.scrollTop).toBe(1600);
        });

        test("a message arriving while held far up is not followed, is counted on Jump, and leaves the held row where it stands", async () => {
            const { state, wrapper, sizes } = await unreadRoom();
            await press(wrapper);
            expect(sizes.scrollTop).toBe(atReadingTop);

            state.messages.push(message(6, anna, at(14, 6)));
            sizes.scrollHeight += 100;
            await ticks();
            await resize();

            expect(sizes.scrollTop).toBe(atReadingTop);
            expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("1 new message");
        });

        test("a second landing while held is one write to the new message, which is then the one held", async () => {
            const { wrapper, sizes, asked } = findRoom();
            await find(wrapper, 13);

            await find(wrapper, 14);
            await settleAbove(sizes, 100);

            expect(asked).toEqual([`set ${centred}`, `set ${1000 - (500 - 40) / 2}`, `set ${1100 - (500 - 40) / 2}`]);
            expect(sizes.scrollTop).toBe(1100 - (500 - 40) / 2);
        });
    });

    // The first unread a page or so back: the conversation opened around it reaches the rows held,
    // so its rows join them above, with no feed drawn afresh, and the press lands at the New divider
    // in that one step. The browser reports the frame that drew those rows after the feed placed the
    // reader, and photos, link cards and reactions in the rows just joined settle in the frames
    // after; none of it moves the first unread from where reading starts until the person scrolls.
    describe("the unread strip's press whose first unread joins the rows held", () => {
        /** How far what settled above the first unread has moved it down. */
        let above = 0;
        let laid: { mockRestore: () => void };

        // once joined, the New divider stands 1900px down the content and the first unread under it
        beforeEach(() => {
            above = 0;
            laid = layOutRows({ divider: { top: 1900, height: 20 }, "5": { top: 1920, height: 40 } }, () => above);
        });

        afterEach(() => {
            laid.mockRestore();
        });

        /** Where the first unread stands once placed: the divider 52px under the feed's top. */
        const toPlace = 1920 - 52 - 20;

        /**
         * Presses the strip and, as the shell names the landing, joins the window's rows above the
         * rows held, up to the frame that drew them: the browser's report of that frame and the
         * size watchers after it. Every scroll the feed asks for from the press on is recorded in
         * order: a place set at once, or a glide or a jump asked of the browser.
         */
        async function pressAndJoin(): Promise<{ wrapper: VueWrapper, sizes: { scrollHeight: number, clientHeight: number, scrollTop: number }, asked: string[] }> {
            const state = timeline([20, 21, 22].map(id => message(id, anna, at(14, id))), { hasMore: true, readCursor: 4, unreadCount: 18, firstUnreadId: 5 });
            const wrapper = draw({ timeline: state, readCursor: 4, loadOlder: async () => undefined });
            const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
            layOut(wrapper, sizes);
            FakeIntersectionObserver.report(wrapper.get("[data-testid='unread-divider']").element, false);
            await nextTick();
            await wrapper.get(".chat-strip-jump").trigger("click");
            expect(wrapper.emitted("jumpToUnread")).toEqual([[5]]);

            const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
            const asked: string[] = [];
            Object.defineProperty(scroller, "scrollTop", {
                configurable: true,
                get: () => sizes.scrollTop,
                set: (value: number) => {
                    asked.push(`set ${value}`);
                    sizes.scrollTop = Math.max(0, Math.min(value, sizes.scrollHeight - sizes.clientHeight));
                }
            });
            scroller.scrollTo = ((options: ScrollToOptions) => {
                asked.push(`${options.behavior === "smooth" ? "glide" : "jump"} ${options.top}`);
            }) as typeof scroller.scrollTo;

            await wrapper.setProps({ landOnId: 5, isLandingUnread: true });
            state.messages.unshift(...[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19].map(id => message(id, anna, at(14, id))));
            sizes.scrollHeight = 3000;
            for (let i = 0; i < 4; i++) {
                await nextTick();
            }

            echoScroll(wrapper);
            await resize();
            return { wrapper, sizes, asked };
        }

        /** Grows the rows below the reader by the height given, as an arrival or a settling row does, and lets the size watchers run. */
        async function growBelow(sizes: { scrollHeight: number }, by: number): Promise<void> {
            sizes.scrollHeight += by;
            await resize();
        }

        /** A row above the first unread settling taller, and the size watchers after. */
        async function growAbove(sizes: { scrollHeight: number }, by: number): Promise<void> {
            above += by;
            sizes.scrollHeight += by;
            await resize();
        }

        test("puts the first unread where reading starts with one write, the last before any frame, and the frame that drew the rows above decides nothing", async () => {
            const { sizes, asked } = await pressAndJoin();

            expect(asked.filter(ask => !ask.startsWith("set"))).toEqual([]);
            expect(asked[asked.length - 1]).toBe(`set ${toPlace}`);
            expect(sizes.scrollTop).toBe(toPlace);
        });

        test("rows below settling after the place move nothing", async () => {
            const { wrapper, sizes } = await pressAndJoin();

            for (const by of [40, 100, 60]) {
                await growBelow(sizes, by);
                echoScroll(wrapper);
            }

            expect(sizes.scrollTop).toBe(toPlace);
        });

        test("a row above settling after the place puts the first unread back where reading starts", async () => {
            const { wrapper, sizes } = await pressAndJoin();

            await growAbove(sizes, 200);
            echoScroll(wrapper);
            await growAbove(sizes, 100);

            expect(sizes.scrollTop).toBe(toPlace + 300);
        });

        test("the person's own scroll ends the hold, and back down at the newest end they are at the newest message, and what arrives is followed", async () => {
            const { wrapper, sizes } = await pressAndJoin();
            expect(sizes.scrollTop).toBe(toPlace);

            for (const top of [toPlace + 100, 2100, 2400, 2500]) {
                sizes.scrollTop = top;
                echoScroll(wrapper);
            }
            await growBelow(sizes, 100);

            expect(sizes.scrollTop).toBe(2600);
        });

        test("a wheel ends the hold, so a row above settling then is not put back against the person, and their scroll back down follows what arrives", async () => {
            const { wrapper, sizes } = await pressAndJoin();
            expect(sizes.scrollTop).toBe(toPlace);

            wrapper.get("[data-testid='message-feed']").element.dispatchEvent(new Event("wheel"));
            await growAbove(sizes, 100);
            expect(sizes.scrollTop).toBe(toPlace);

            for (const top of [2300, 2600]) {
                sizes.scrollTop = top;
                echoScroll(wrapper);
            }
            await growBelow(sizes, 100);

            expect(sizes.scrollTop).toBe(2700);
        });

        test("with less motion asked for, the place is the same one write, and rows settling after do not take the reader back", async () => {
            const previous = window.matchMedia;
            window.matchMedia = ((query: string) => ({ matches: query.includes("reduced-motion"), addEventListener: () => undefined, removeEventListener: () => undefined })) as unknown as typeof window.matchMedia;
            try {
                const { sizes, asked } = await pressAndJoin();

                await growBelow(sizes, 100);

                expect(asked.filter(ask => !ask.startsWith("set"))).toEqual([]);
                expect(sizes.scrollTop).toBe(toPlace);
            }
            finally {
                window.matchMedia = previous;
            }
        });

        // A send that fails while held brings the reader to the newest end at once, where the
        // failure shows. The hold is over then, so the person's scroll up from there takes them
        // from the newest message as any scroll up does.
        test("a send failing while held takes the reader to the newest end, and their own scroll up from there leaves the newest message", async () => {
            const { wrapper, sizes, asked } = await pressAndJoin();
            expect(sizes.scrollTop).toBe(toPlace);

            await wrapper.setProps({ pending: [{ localId: "local-1", channelId: "c1", body: "Still here", status: "failed", errorCode: null }] });
            await nextTick();
            await nextTick();
            expect(asked[asked.length - 1]).toBe("set 2500");
            expect(sizes.scrollTop).toBe(2500);

            for (const top of [2450, 2300]) {
                sizes.scrollTop = top;
                echoScroll(wrapper);
            }
            await growAbove(sizes, 100);

            expect(sizes.scrollTop).toBe(2300);
        });

        // The shell keys the feed by its room, so a room opened while one is held is a new feed:
        // the hold in the old one is nothing to it.
        test("a room opened while held is a feed of its own, at its newest message, and rows settling keep it there", async () => {
            const { wrapper, sizes } = await pressAndJoin();
            expect(sizes.scrollTop).toBe(toPlace);
            wrapper.unmount();

            const next = draw({ timeline: timeline([1, 2, 3].map(id => message(id, anna, at(15, id)))) });
            const nextSizes = { scrollHeight: 2700, clientHeight: 500, scrollTop: 0 };
            layOut(next, nextSizes);
            await nextTick();
            await growBelow(nextSizes, 100);

            expect(nextSizes.scrollTop).toBe(2300);
        });
    });

    test("Jump to latest's glide that ends at the newest end leaves the reader at the newest message, so what settles after keeps them there", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]) });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 1000);
        await nextTick();
        holdSmoothScrolls(wrapper);

        await wrapper.get("[data-testid='jump-latest']").trigger("click");
        for (const top of [1010, 1200, 1450, 1500]) {
            scrollReader(wrapper, top);
        }
        await nextTick();
        sizes.scrollHeight = 2300;
        await resize();

        expect(sizes.scrollTop).toBe(1800);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    test("Jump to latest takes the reader to the newest message, so rows settling on the way keep them going there", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]) });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 1000);
        await nextTick();
        const requested = holdSmoothScrolls(wrapper);

        await wrapper.get("[data-testid='jump-latest']").trigger("click");
        // the scroll down has begun, and a photo above decodes
        sizes.scrollTop = 1050;
        echoScroll(wrapper);
        sizes.scrollHeight = 2300;
        await resize();

        expect(sizes.scrollTop).toBe(1800);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
        expect(requested).toEqual([1500]);
    });

    // A glide across many screens is a blur that takes too long, so from far back the reader is
    // put one screen from the end at once and glides the rest, as the jump's design has it.
    test("Jump to latest from five screens up moves one screen from the end at once, then glides", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]) });
        const sizes = { scrollHeight: 3000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 0);
        await nextTick();
        const requested = holdSmoothScrolls(wrapper);

        await wrapper.get("[data-testid='jump-latest']").trigger("click");

        expect(sizes.scrollTop).toBe(2000);
        expect(requested).toEqual([2500]);
    });

    test("Jump to latest from one screen up only glides", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]) });
        const sizes = { scrollHeight: 3000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 2000);
        scrollReader(wrapper, 1900);
        await nextTick();
        const requested = holdSmoothScrolls(wrapper);

        await wrapper.get("[data-testid='jump-latest']").trigger("click");

        expect(sizes.scrollTop).toBe(1900);
        expect(requested).toEqual([2500]);
    });

    test("a reader just above the bottom whom shrinking content leaves at the end is at the newest message, so Jump to latest hides and an arrival is followed", async () => {
        const state = timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]);
        const wrapper = draw({ timeline: state });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 1400);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(true);

        // content gets shorter (a deletion), and the browser clamps the reader to the end
        sizes.scrollHeight = 1900;
        sizes.scrollTop = 1400;
        echoScroll(wrapper);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);

        state.messages.push(message(3, anna, at(14, 2)));
        sizes.scrollHeight = 2000;
        await nextTick();
        await resize();

        expect(sizes.scrollTop).toBe(1500);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    test("a reader the browser leaves a rounding's width short of the end, as zoom and high-density screens do, is at the newest message", async () => {
        const state = timeline([message(1, anna, at(14, 0)), message(2, anna, at(14, 1))]);
        const wrapper = draw({ timeline: state });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 1400);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(true);

        // the content shrinks and the clamped scroll lands 1.4px above the whole-pixel end, the
        // sum of the sizes' and the scroll's roundings
        sizes.scrollHeight = 1900;
        sizes.scrollTop = 1398.6;
        echoScroll(wrapper);
        await nextTick();

        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    // Someone typing is the feed's newest row, inside the content the feed watches, so it is kept in
    // view by the rule every growth is: a reader at the newest message follows it as it rises in
    // and as it settles away, and one scrolled up is not moved by either.
    test("a reader at the newest message follows someone else's typing bubble into view, and back as it goes", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, me, at(14, 1))]), isDirectMessage: true });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        expect(sizes.scrollTop).toBe(1500);

        await wrapper.setProps({ typing: annaTyping });
        sizes.scrollHeight = 2048;
        await resize();
        expect(sizes.scrollTop).toBe(1548);

        // she stops without sending: the content shrinks back and the browser clamps the reader to the end
        await wrapper.setProps({ typing: null });
        sizes.scrollHeight = 2000;
        sizes.scrollTop = 1500;
        echoScroll(wrapper);
        await resize();
        expect(sizes.scrollTop).toBe(1500);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    // A group's bubble is 70 px; a reader nearer the end than that is at the newest message and
    // follows it, so its settling away never clamps a reader counted as scrolled up.
    test("a reader within a group bubble's height of the end follows the bubble into view and back as it goes", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, me, at(14, 1))]) });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 1440);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);

        await wrapper.setProps({ typing: annaTyping });
        sizes.scrollHeight = 2070;
        await resize();
        expect(sizes.scrollTop).toBe(1570);

        await wrapper.setProps({ typing: null });
        sizes.scrollHeight = 2000;
        sizes.scrollTop = 1500;
        echoScroll(wrapper);
        await resize();
        expect(sizes.scrollTop).toBe(1500);
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
    });

    test("a reader scrolled up is not moved by someone else's typing bubble coming or going", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0)), message(2, me, at(14, 1))]), isDirectMessage: true });
        const sizes = { scrollHeight: 2000, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);
        scrollReader(wrapper, 700);

        await wrapper.setProps({ typing: annaTyping });
        sizes.scrollHeight = 2048;
        await resize();
        expect(sizes.scrollTop).toBe(700);

        await wrapper.setProps({ typing: null });
        sizes.scrollHeight = 2000;
        await resize();
        expect(sizes.scrollTop).toBe(700);
    });

    // Her message takes the bubble's place: the feed follows it as it follows any arrival.
    test("a reader at the newest message follows the typist's message that takes the bubble's place", async () => {
        const state = timeline([message(1, anna, at(14, 0)), message(2, me, at(14, 1))]);
        const wrapper = draw({ timeline: state, isDirectMessage: true, typing: annaTyping });
        const sizes = { scrollHeight: 2048, clientHeight: 500, scrollTop: 0 };
        layOut(wrapper, sizes);

        state.messages.push(message(3, anna, at(14, 2)));
        await wrapper.setProps({ typing: null });
        sizes.scrollHeight = 2070;
        await nextTick();
        await nextTick();

        expect(sizes.scrollTop).toBe(1570);
        expect(wrapper.find("[data-testid='typing-bubble']").exists()).toBe(false);
    });
});

describe("a block post's buttons", () => {
    test("a press reaches the feed's owner as the message's server action", async () => {
        const card = message(7, anna, at(14, 50), {
            message_type: "system",
            body: "Count me in",
            blocks: [{
                type: "buttons",
                fallback: { type: "text", text: "Count me in" },
                buttons: [{ id: "join", label: "Count me in", call: "chat_action_join" }]
            }]
        } as Partial<TimelineMessage>);
        const wrapper = draw({ timeline: timeline([card]), isChannel: true });
        await nextTick();

        await wrapper.get("[data-testid='block-button']").trigger("click");

        const asked = wrapper.emitted("messageAction") as [{ kind: string, message: TimelineMessage, action: { id: string, call: string } }][] | undefined;
        expect(asked?.length).toBe(1);
        expect(asked?.[0][0].kind).toBe("server");
        expect(asked?.[0][0].message.id).toBe(7);
        expect(asked?.[0][0].action).toMatchObject({ id: "join", call: "chat_action_join" });
    });
});

describe("the history skeleton", () => {
    // The skeleton is the first load's final frame for a room still loading: drawn on the first
    // render, still, and gone the moment the first page lands, with no wait before it and no fade
    // after it. The first load is a feed mounted before the reveal showed the column.
    test("shows on the first load's first render of a room with no page yet, with no wait, and is gone at once when the page lands", async () => {
        const state = timeline([], { isLoaded: false });
        const wrapper = draw({ timeline: state }, { isMainRevealed: false });

        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(true);

        state.isLoaded = true;
        state.messages.push(message(1, anna, at(14, 0)));
        await nextTick();
        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
        // no exit of its own: nothing in the feed's styles fades it out
        const source = readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/messageFeed.partial.obs"), "utf8");
        expect(source).not.toMatch(/chat-skeleton-|is-leaving|is-gone/);
    });

    test("stands over the feed rather than in it, so the first page lands under it in place", async () => {
        const wrapper = draw({ timeline: timeline([], { isLoaded: false }) }, { isMainRevealed: false });

        const skeleton = wrapper.get("[data-testid='history-skeleton']").element;
        expect(wrapper.get("[data-testid='message-feed']").element.contains(skeleton)).toBe(false);
        expect(wrapper.element.contains(skeleton)).toBe(true);
    });

    test("draws a channel's rows as the shared skeleton's feed groups and a direct message's as its bubbles", () => {
        const channel = draw({ timeline: timeline([], { isLoaded: false }), isChannel: true }, { isMainRevealed: false });
        const direct = draw({ timeline: timeline([], { isLoaded: false }), isDirectMessage: true }, { isMainRevealed: false });

        const shapes = (wrapper: VueWrapper): string[] => wrapper.findAllComponents(Skeleton).map(row => row.props("shape"));
        expect(shapes(channel)).toEqual(Array(5).fill("group"));
        expect(shapes(direct)).toEqual(Array(5).fill("bubble"));
        expect(channel.findAll("[data-testid='skeleton-row']")).toHaveLength(5);
        expect(direct.findAll("[data-testid='skeleton-row']")).toHaveLength(5);
    });

    // A switch, a Browse preview or a found conversation mounts its feed once the first load has
    // revealed the column: a page there lands in tens of milliseconds, so a skeleton would only
    // flash. The feed stays blank until its rows are drawn, then they rise in.
    test("never shows on a fast switch: a feed mounted once the first load revealed the column draws nothing until its page lands", async () => {
        const state = timeline([], { isLoaded: false });
        const wrapper = draw({ timeline: state, isEntering: true }, { isMainRevealed: true });

        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
        expect(wrapper.findAll("[data-message-id]")).toHaveLength(0);

        state.isLoaded = true;
        state.messages.push(message(1, anna, at(14, 0)));
        await nextTick();
        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
        expect(wrapper.findAll("[data-message-id]")).toHaveLength(1);
    });

    // Changed by decision: a switch on a slow network once stayed blank for seconds with no sign of
    // loading. A switch whose page has not landed after the slow wait shows the skeleton, gone the
    // moment the page lands; one that lands inside the wait never shows it.
    test("shows on a slow switch once the page has waited a second, and is gone the moment it lands", async () => {
        const state = timeline([], { isLoaded: false });
        const wrapper = draw({ timeline: state, isEntering: true }, { isMainRevealed: true });

        jest.advanceTimersByTime(999);
        await nextTick();
        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);

        jest.advanceTimersByTime(1);
        await nextTick();
        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(true);

        state.isLoaded = true;
        state.messages.push(message(1, anna, at(14, 0)));
        await nextTick();
        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
        expect(wrapper.findAll("[data-message-id]")).toHaveLength(1);
    });

    test("never shows on a switch whose page lands inside the wait, however long the feed then stays", async () => {
        const state = timeline([], { isLoaded: false });
        const wrapper = draw({ timeline: state, isEntering: true }, { isMainRevealed: true });

        jest.advanceTimersByTime(900);
        state.isLoaded = true;
        state.messages.push(message(1, anna, at(14, 0)));
        await nextTick();
        jest.advanceTimersByTime(5000);
        await nextTick();

        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
        // the wait left nothing behind: only the clock for the day runs on
        expect(jest.getTimerCount()).toBe(1);
    });

    test("never shows for a room whose first page is already there, whose rows are drawn on the first render", () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 0))]), isEntering: true }, { isMainRevealed: true });

        expect(wrapper.find("[data-testid='history-skeleton']").exists()).toBe(false);
        expect(wrapper.findAll("[data-message-id]")).toHaveLength(1);
    });
});

// Older messages load as the reader scrolls up to the top, as a thread's do, with no button to
// press; the page lands above without moving what the reader is looking at.
describe("loading older messages", () => {
    /** A loader whose pages wait unanswered, after the answers given for its first asks. */
    function loader(...first: Array<() => Promise<void>>): jest.Mock<Promise<void>, []> {
        const load = jest.fn((): Promise<void> => new Promise(() => undefined));
        first.forEach(answer => load.mockImplementationOnce(answer));
        return load;
    }

    async function landed(): Promise<void> {
        for (let i = 0; i < 5; i++) {
            await Promise.resolve();
        }
        await nextTick();
    }

    test("asks for them once as the top of the feed comes into view, with no button to press", async () => {
        const loadOlder = loader();
        const wrapper = draw({ timeline: timeline([message(5, anna, at(14, 50))], { hasMore: true }), loadOlder });
        await nextTick();

        expect(wrapper.text()).not.toContain("Show older messages");
        const top = wrapper.get("[data-testid='feed-older']").element;
        FakeIntersectionObserver.report(top, true);
        FakeIntersectionObserver.report(top, true);

        expect(loadOlder).toHaveBeenCalledTimes(1);
    });

    // A page that lands short leaves the top still in view, which the observer never reports again.
    test("asks again at once when the page that landed leaves the top still in view", async () => {
        const loadOlder = loader(() => Promise.resolve());
        const wrapper = draw({ timeline: timeline([message(5, anna, at(14, 50))], { hasMore: true }), loadOlder });
        await nextTick();

        FakeIntersectionObserver.report(wrapper.get("[data-testid='feed-older']").element, true);
        await landed();

        expect(loadOlder).toHaveBeenCalledTimes(2);
    });

    // A failed page is not asked again by itself, which would only fail again while the top stays
    // in view; the control at the top says so and asks again when pressed.
    test("after a failed page asks nothing more by itself, and Try again asks again", async () => {
        const loadOlder = loader(() => Promise.reject(new Error("offline")));
        const wrapper = draw({ timeline: timeline([message(5, anna, at(14, 50))], { hasMore: true }), loadOlder });
        await nextTick();

        const top = wrapper.get("[data-testid='feed-older']").element;
        FakeIntersectionObserver.report(top, true);
        await landed();
        FakeIntersectionObserver.report(top, false);
        FakeIntersectionObserver.report(top, true);
        await landed();
        expect(loadOlder).toHaveBeenCalledTimes(1);

        const again = wrapper.get("[data-testid='feed-older-more']");
        expect(again.text()).toBe("Try again");
        await again.trigger("click");
        expect(loadOlder).toHaveBeenCalledTimes(2);
    });

    // Scrolling asks for older messages; a keyboard, which moves by message, asks with a control.
    test("keeps a control at the top that asks for older messages when pressed, and says while they load", async () => {
        const loadOlder = loader();
        const wrapper = draw({ timeline: timeline([message(5, anna, at(14, 50))], { hasMore: true }), loadOlder });
        await nextTick();

        const load = wrapper.get("[data-testid='feed-older-more']");
        expect(load.text()).toBe("Load older messages");
        expect(wrapper.get("[data-testid='feed-older']").element.contains(load.element)).toBe(true);
        await load.trigger("click");
        expect(loadOlder).toHaveBeenCalledTimes(1);
        expect(wrapper.get("[data-testid='feed-older-more']").text()).toBe("Loading");
    });

    // A found conversation's preview is drawn with nothing to act on, so it pages nothing.
    test("draws no control and asks nothing where it is given no way to load older messages", async () => {
        const wrapper = draw({ timeline: timeline([message(5, anna, at(14, 50))], { hasMore: true }) });
        await nextTick();

        expect(wrapper.find("[data-testid='feed-older-more']").exists()).toBe(false);
    });

    // Loading more is one part, so the feed's older messages page as every list does.
    test("is the shared load-more row, standing at the start of a list that grows upward", async () => {
        const loadOlder = loader();
        const wrapper = draw({ timeline: timeline([message(5, anna, at(14, 50))], { hasMore: true }), loadOlder });
        await nextTick();

        const row = wrapper.getComponent(LoadMoreRow);
        expect(row.props("edge")).toBe("start");
        expect(row.props("label")).toBe("Load older messages");
        expect(row.attributes("data-testid")).toBe("feed-older");
    });

    test("an older page landing above keeps the reader where they were", async () => {
        const state = timeline([message(5, anna, at(14, 50)), message(6, anna, at(14, 51))], { hasMore: true });
        const wrapper = draw({ timeline: state });
        placeScroll(wrapper, 0, 2000, 500);
        // laid out as a browser would: 300px a drawn row, so the height grows only once the page is drawn
        const height = (): number => 1400 + 300 * wrapper.findAll("[data-message-id]").length;
        const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
        Object.defineProperty(scroller, "scrollHeight", { configurable: true, get: height });
        layContent(wrapper, height);
        // each row under the ones before it, so rows going in above move it down
        const rows = jest.spyOn(HTMLElement.prototype, "offsetTop", "get").mockImplementation(function (this: HTMLElement) {
            const drawn = wrapper.findAll("[data-message-id]").map(row => row.element);
            return drawn.includes(this) ? 1400 + 300 * drawn.indexOf(this) : 0;
        });
        const heights = jest.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (this: HTMLElement) {
            return this.dataset.messageId ? 300 : 0;
        });
        try {
            state.messages.unshift(message(3, anna, at(14, 40)), message(4, anna, at(14, 45)));
            await nextTick();
            await nextTick();

            expect(scroller.scrollTop).toBe(600);
        }
        finally {
            rows.mockRestore();
            heights.mockRestore();
        }
    });
});

// Another text size draws every row at another height at once, which the browser's own anchoring
// does not hold through, so the feed keeps the row being read where it stands.
describe("the text size changing", () => {
    test("keeps the message being read where it stands", async () => {
        const computer = computerOf();
        const wrapper = mount(MessageFeed, inSession({
            props: { pending: [], personAliasGuid: me, timeline: timeline([1, 2, 3, 4, 5, 6].map(id => message(id, anna, at(14, 40 + id)))) },
            global: { provide: providedSession({ computer, me: { personAliasGuid: me } }) }
        }));
        // the rows grow as the chat's root is drawn again with the new size, not as it is chosen
        let isLargeDrawn = false;
        watch(computer.textSize, size => isLargeDrawn = size === "large");
        const rowHeight = (): number => isLargeDrawn ? 400 : 300;
        const drawn = (): Element[] => wrapper.findAll("[data-message-id]").map(row => row.element);
        const rows = jest.spyOn(HTMLElement.prototype, "offsetTop", "get").mockImplementation(function (this: HTMLElement) {
            return drawn().includes(this) ? rowHeight() * drawn().indexOf(this) : 0;
        });
        const heights = jest.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockImplementation(function (this: HTMLElement) {
            return this.dataset.messageId ? rowHeight() : 0;
        });
        try {
            // the third message's top, 100px above the top of what shows
            placeScroll(wrapper, 700, 1800, 500);
            const scroller = wrapper.get("[data-testid='message-feed']").element as HTMLElement;
            Object.defineProperty(scroller, "scrollHeight", { configurable: true, get: () => 6 * rowHeight() });
            layContent(wrapper, () => 6 * rowHeight());

            computer.setTextSize("large");
            await nextTick();

            expect(scroller.scrollTop).toBe(900);
        }
        finally {
            rows.mockRestore();
            heights.mockRestore();
        }
    });
});

describe("the channel intro", () => {
    const volunteers: ChannelFacts = {
        channel_id: "c1",
        name: "Volunteers",
        icon_url: null,
        channel_type: "shared",
        is_member: true,
        can_post: true,
        can_post_code: null,
        can_post_reason: null,
        max_length: 5000,
        can_leave: true,
        description: "Serve teams across the church",
        group_type_name: "Serving Team",
        campus_id: null,
        is_public: true,
        member_count: 42,
        leaders: [],
        faces: [],
        people: []
    };

    function drawWithFacts(state: TimelineState, extra: Record<string, unknown> = {}): VueWrapper {
        return mount(MessageFeed, inSession({ props: { pending: [], personAliasGuid: me, isChannel: true, timeline: state, facts: volunteers, campuses: [], notifyMode: "mentions", ...extra } }));
    }

    test("is drawn at the top of a channel once its oldest page is loaded, before the first day", () => {
        const wrapper = drawWithFacts(timeline([message(1, anna, at(14, 50))]));

        const intro = wrapper.getComponent(ChannelIntro);
        expect(intro.props("facts")).toEqual(volunteers);
        expect(intro.props("notifyMode")).toBe("mentions");
        expect(intro.props("isEmpty")).toBe(false);
        expect(isBefore(intro.element, wrapper.get("[data-testid='day-section']").element)).toBe(true);
        expect(wrapper.get("[data-testid='message-feed']").element.contains(intro.element)).toBe(true);
    });

    test("stays at the top of a short channel, the free room between it and the messages kept by the composer", () => {
        const wrapper = drawWithFacts(timeline([message(1, anna, at(14, 50))]));
        const fill = wrapper.get("[data-testid='feed-fill']").element;

        expect(isBefore(wrapper.getComponent(ChannelIntro).element, fill)).toBe(true);
        expect(isBefore(fill, wrapper.get("[data-testid='day-section']").element)).toBe(true);
    });

    test("tells the intro the person's join was refused, for its foot", () => {
        const wrapper = drawWithFacts(timeline([]), { isJoinRefused: true });

        expect(wrapper.getComponent(ChannelIntro).props("isJoinRefused")).toBe(true);
    });

    test("tells the intro an empty channel is empty, for its foot", () => {
        const wrapper = drawWithFacts(timeline([]));

        expect(wrapper.getComponent(ChannelIntro).props("isEmpty")).toBe(true);
    });

    test("is not drawn while older messages are still to load", () => {
        const wrapper = drawWithFacts(timeline([message(1, anna, at(14, 50))], { hasMore: true }));

        expect(wrapper.findComponent(ChannelIntro).exists()).toBe(false);
    });

    test("is not drawn before the first page lands", () => {
        const wrapper = drawWithFacts(timeline([], { isLoaded: false }));

        expect(wrapper.findComponent(ChannelIntro).exists()).toBe(false);
    });

    test("is not drawn before the room's facts are read", () => {
        const wrapper = drawWithFacts(timeline([message(1, anna, at(14, 50))]), { facts: null });

        expect(wrapper.findComponent(ChannelIntro).exists()).toBe(false);
    });

    test.each([
        ["a direct message", "person", [anna], 1],
        ["a group", "group", [anna, ben], 5]
    ])("is drawn at the top of %s from its row", (_kind, kind, aliases, others) => {
        const people = aliases.map(alias => ({ person_alias_guid: alias, nick_name: "Anna", last_name: "Reyes", avatar_url: null }));
        const wrapper = drawWithFacts(timeline([message(1, anna, at(14, 50))]), {
            isChannel: false,
            isDirectMessage: kind === "person",
            facts: null,
            sidebarRow: { channel_id: "c1", room_kind: kind, title: "Anna Reyes", dm_people: people, dm_other_count: others }
        });

        const intro = wrapper.getComponent(ChannelIntro);
        expect(intro.props()).toMatchObject({ facts: null, title: "Anna Reyes", isDirectMessage: kind === "person", people, otherCount: others });
        expect(isBefore(intro.element, wrapper.get("[data-testid='day-section']").element)).toBe(true);
    });

    // A named group's row sends its name alone; its people come with its facts.
    test("draws a named group's people from its facts, and nothing else of them", () => {
        const people = [{ person_alias_guid: ben, nick_name: "Ben", last_name: "Hale", avatar_url: null }];
        const wrapper = drawWithFacts(timeline([message(1, anna, at(14, 50))]), {
            isChannel: false,
            facts: { ...volunteers, channel_type: "dm", people },
            sidebarRow: { channel_id: "c1", room_kind: "group", title: "Setup crew", dm_people: null, dm_other_count: 3 }
        });

        expect(wrapper.getComponent(ChannelIntro).props()).toMatchObject({ facts: null, title: "Setup crew", people, otherCount: 3 });
    });

    // New message's strip over that look already says whose conversation it is.
    test("is not drawn in the look at a found conversation, which is given no row", () => {
        const wrapper = drawWithFacts(timeline([message(1, anna, at(14, 50))]), { isChannel: false, isDirectMessage: true, facts: null });

        expect(wrapper.findComponent(ChannelIntro).exists()).toBe(false);
    });

    test("appears once the last older page is loaded", async () => {
        const state = timeline([message(5, anna, at(14, 50))], { hasMore: true });
        const wrapper = drawWithFacts(state);

        state.messages.unshift(message(1, anna, at(14, 40)));
        state.hasMore = false;
        await nextTick();

        expect(wrapper.findComponent(ChannelIntro).exists()).toBe(true);
    });
});

// The feed keeps one action bar, which moves to the message the pointer is on. It first shows
// once the pointer rests on a message, then follows the pointer from message to message at once,
// and hides a moment after the pointer leaves the messages. A menu or the picker open from it
// holds it where it is; a keyboard reaching a message shows it there at once.
describe("the action bar", () => {
    let mounted: VueWrapper | null = null;

    beforeAll(() => {
        // jsdom has no ResizeObserver, and floating placement keeps the bar's menu beside it with one.
        if (typeof window.ResizeObserver === "undefined") {
            window.ResizeObserver = class {
                observe(): void { /* jsdom lays nothing out, so there is nothing to watch. */ }
                unobserve(): void { /* As above. */ }
                disconnect(): void { /* As above. */ }
            } as unknown as typeof ResizeObserver;
        }
    });

    afterEach(() => {
        mounted?.unmount();
        mounted = null;
        document.body.innerHTML = "";
        jest.restoreAllMocks();
    });

    /** The four messages drawFour draws, held so a test can change one as the platform would. */
    let held: TimelineState;

    /**
     * Four messages from Anna, in a channel or a direct message, the feed in the page so focus can
     * land. A test about the bar's entrance keeps Vue's real Transition, which marks an element
     * entering as a browser plays it.
     */
    function drawFour(isChannel: boolean, isTransitionKept = false): VueWrapper {
        held = timeline([1, 2, 3, 4].map(id => message(id, anna, at(14, 40 + id))));
        mounted = mount(MessageFeed, inSession({
            props: { pending: [], personAliasGuid: me, timeline: held, isChannel, isDirectMessage: !isChannel },
            attachTo: document.body,
            global: isTransitionKept ? { stubs: { transition: false } } : {}
        }));

        // Vue drops an event stamped no later than the moment its listener was attached, as one
        // fired while the page was being drawn, and the fake clock stands still until moved.
        jest.advanceTimersByTime(1);
        return mounted;
    }

    /** Four messages from Anna in a channel, the second as given, with the feed's own props. */
    function drawCase(second: Partial<TimelineMessage>, feedProps: Record<string, unknown> = {}): VueWrapper {
        const messages = [1, 2, 3, 4].map(id => message(id, anna, at(14, 40 + id), id === 2 ? second : {}));
        mounted = mount(MessageFeed, inSession({ props: { pending: [], personAliasGuid: me, timeline: timeline(messages), isChannel: true, ...feedProps }, attachTo: document.body }));
        jest.advanceTimersByTime(1);
        return mounted;
    }

    /** Whether the bar on screen is playing its entrance, which the message box around it plays. */
    function isEntering(w: VueWrapper): boolean {
        expect(bars(w)).toHaveLength(1);
        return w.find("[data-testid='message-box']").element?.classList.contains("chat-tools-enter-active") ?? false;
    }

    /** A keyboard's focus, which a browser tells apart by :focus-visible and jsdom cannot, so is told. */
    function focusIsKeyboard(): void {
        const matches = Element.prototype.matches;
        jest.spyOn(Element.prototype, "matches").mockImplementation(function (this: Element, selector: string) {
            return selector === ":focus-visible" ? true : matches.call(this, selector);
        });
    }

    async function settle(): Promise<void> {
        await nextTick();
        await nextTick();
    }

    function bars(w: VueWrapper): Element[] {
        return w.findAll("[data-testid='action-bar']").map(found => found.element);
    }

    /** The message the one bar is drawn on, or null with none drawn. */
    function barOn(w: VueWrapper): number | null {
        const drawn = bars(w);
        expect(drawn.length).toBeLessThanOrEqual(1);
        const row = drawn[0]?.closest<HTMLElement>("[data-hot-id]");
        return row ? Number(row.dataset.hotId) : null;
    }

    async function pointTo(w: VueWrapper, id: number): Promise<void> {
        await w.get(`[data-hot-id='${id}']`).trigger("pointerover");
        await settle();
    }

    async function wait(ms: number): Promise<void> {
        jest.advanceTimersByTime(ms);
        await settle();
    }

    test.each([["a channel", true], ["a direct message", false]])("in %s, shows once the pointer has rested 150ms on a message, not before", async (_kind, isChannel) => {
        const w = drawFour(isChannel);

        await pointTo(w, 2);
        await wait(149);
        expect(barOn(w)).toBeNull();

        await wait(1);
        expect(barOn(w)).toBe(2);
    });

    test("a pointer sweeping over the messages never stops long enough to show it", async () => {
        const w = drawFour(true);

        for (const id of [1, 2, 3, 4, 3, 2, 1]) {
            await pointTo(w, id);
            await wait(100);
            expect(barOn(w)).toBeNull();
        }
    });

    test("once shown, moves to the next message the pointer reaches at once, and there is only ever one", async () => {
        const w = drawFour(true);
        await pointTo(w, 1);
        await wait(150);

        for (const id of [2, 3, 4, 3, 1]) {
            await pointTo(w, id);
            expect(barOn(w)).toBe(id);
            expect(bars(w)).toHaveLength(1);
        }

        await wait(1000);
        expect(bars(w)).toHaveLength(1);
    });

    test("is one bar for the whole feed, never one a message", async () => {
        const w = drawFour(false);
        await pointTo(w, 1);
        await wait(150);
        await pointTo(w, 3);

        expect(w.findAllComponents(ActionBar)).toHaveLength(1);
        expect(w.findAll("[data-testid='action-bar']")).toHaveLength(1);
    });

    test("hides 220ms after the pointer leaves the feed, and a pointer back inside that keeps it", async () => {
        const w = drawFour(true);
        await pointTo(w, 2);
        await wait(150);

        await w.get("[data-testid='message-feed']").trigger("pointerleave");
        await wait(150);
        await pointTo(w, 3);
        await wait(1000);
        expect(barOn(w)).toBe(3);

        await w.get("[data-testid='message-feed']").trigger("pointerleave");
        await wait(219);
        expect(barOn(w)).toBe(3);

        await wait(1);
        expect(barOn(w)).toBeNull();
    });

    test("once hidden, waits for the rest again", async () => {
        const w = drawFour(true);
        await pointTo(w, 2);
        await wait(150);
        await w.get("[data-testid='message-feed']").trigger("pointerleave");
        await wait(220);

        await pointTo(w, 4);
        await wait(149);
        expect(barOn(w)).toBeNull();

        await wait(1);
        expect(barOn(w)).toBe(4);
    });

    test("stays on its message while its menu is open, wherever the pointer goes, and leaves once it closes", async () => {
        // A mouse's focus never matches :focus-visible in a browser, so it holds no bar; jsdom
        // cannot tell, and is told.
        const matches = Element.prototype.matches;
        jest.spyOn(Element.prototype, "matches").mockImplementation(function (this: Element, selector: string) {
            return selector === ":focus-visible" ? false : matches.call(this, selector);
        });
        const w = drawFour(true);
        await pointTo(w, 2);
        await wait(150);

        (w.get("[data-testid='action-bar'] button[aria-label='More actions']").element as HTMLElement).click();
        await settle();
        expect(document.querySelector("[role='menu']")).not.toBeNull();

        await pointTo(w, 3);
        expect(barOn(w)).toBe(2);
        await w.get("[data-testid='message-feed']").trigger("pointerleave");
        await wait(1000);
        expect(barOn(w)).toBe(2);

        // A press outside closes the menu; the pointer is away from the messages, so the bar's grace starts.
        document.body.dispatchEvent(new Event("pointerdown", { bubbles: true }));
        await settle();
        expect(document.querySelector("[role='menu']")).toBeNull();

        await wait(220);
        expect(barOn(w)).toBeNull();
    });

    test("shows at once on the message a keyboard reaches", async () => {
        const matches = Element.prototype.matches;
        jest.spyOn(Element.prototype, "matches").mockImplementation(function (this: Element, selector: string) {
            return selector === ":focus-visible" ? true : matches.call(this, selector);
        });
        const w = drawFour(true);

        const row = w.get("[data-hot-id='3']").element as HTMLElement;
        row.dispatchEvent(new FocusEvent("focusin", { bubbles: true }));
        await settle();

        expect(barOn(w)).toBe(3);
    });

    test.each(["row", "bar", "menu"])("a keyboard bar follows its visible message and leaves focus there when scrolled away from the %s", async from => {
        focusIsKeyboard();
        const w = drawFour(true);
        const feed = w.get("[data-testid='message-feed']").element;
        const row = w.get("[data-hot-id='2']").element as HTMLElement;
        // A glide still draws the message where it was. Its settled place moves with scrollTop.
        layOutRows({ "2": { top: 100, height: 40 } });
        placeScroll(w, 0);
        feed.getBoundingClientRect = () => ({ top: 50, bottom: 550, width: 600, height: 500 } as DOMRect);
        row.getBoundingClientRect = () => ({ top: 150, bottom: 190, width: 600, height: 40 } as DOMRect);
        row.focus();
        await settle();
        if (from === "menu") {
            await w.get("[data-testid='action-bar'] button[aria-label='More actions']").trigger("click");
            await settle();
            expect(document.querySelector("[role='menu']")).not.toBeNull();
        }
        else if (from === "bar") {
            (w.get("[data-testid='action-bar'] button").element as HTMLElement).focus();
            await settle();
        }

        placeScroll(w, 50);
        await settle();
        expect(barOn(w)).toBe(2);

        placeScroll(w, 140);
        await settle();
        expect(barOn(w)).toBeNull();
        expect(document.querySelector("[role='menu']")).toBeNull();
        expect(document.activeElement).toBe(row);
    });

    test("a scroll hides it at once", async () => {
        const w = drawFour(true);
        await pointTo(w, 2);
        await wait(150);

        placeScroll(w, 100);
        await settle();

        expect(barOn(w)).toBeNull();
    });

    // Whether a message offers a bar is one rule, the row's: a message that offers none is not a
    // place the bar can be, so resting on it shows nothing and counts for nothing.
    test.each([
        ["a deleted message its replies keep", { deleted_at: at(14, 50), body: null, reply_count: 1 }, {}],
        ["a hidden message", { visibility: "hidden", visibility_notice: "Hidden by a moderator.", body: null }, {}],
        ["a removed message", { visibility: "removed", visibility_notice: "Removed by Cedar Hill staff.", body: null }, {}],
        ["a message open in the editor", {}, { editingId: 2 }]
    ] as Array<[string, Partial<TimelineMessage>, Record<string, unknown>]>)("%s offers no bar, so the next message's bar still waits for the rest", async (_what, second, feedProps) => {
        const w = drawCase(second, feedProps);

        expect(w.find("[data-hot-id='2']").exists()).toBe(false);
        await w.get("[data-message-id='2']").trigger("pointerover");
        await wait(1000);
        expect(barOn(w)).toBeNull();

        await pointTo(w, 3);
        expect(barOn(w)).toBeNull();
        await wait(150);
        expect(barOn(w)).toBe(3);
    });

    test("a room the person is previewing offers no bar on any message", async () => {
        const w = drawCase({}, { isPreviewing: true });

        expect(w.findAll("[data-hot-id]")).toHaveLength(0);
        await w.get("[data-message-id='2']").trigger("pointerover");
        await wait(1000);
        expect(bars(w)).toHaveLength(0);
    });

    test("goes at once when its message opens in the editor, and the next message's bar waits for the rest", async () => {
        const w = drawFour(true);
        await pointTo(w, 2);
        await wait(150);

        await w.setProps({ editingId: 2 });
        await settle();
        expect(barOn(w)).toBeNull();

        await pointTo(w, 3);
        expect(barOn(w)).toBeNull();
        await wait(150);
        expect(barOn(w)).toBe(3);
    });

    test("goes when its message opens in the editor while its menu holds it, and holds nothing after", async () => {
        const matches = Element.prototype.matches;
        jest.spyOn(Element.prototype, "matches").mockImplementation(function (this: Element, selector: string) {
            return selector === ":focus-visible" ? false : matches.call(this, selector);
        });
        const w = drawFour(true);
        await pointTo(w, 2);
        await wait(150);
        (w.get("[data-testid='action-bar'] button[aria-label='More actions']").element as HTMLElement).click();
        await settle();

        await w.setProps({ editingId: 2 });
        await settle();
        expect(barOn(w)).toBeNull();

        await pointTo(w, 3);
        expect(barOn(w)).toBeNull();
        await wait(150);
        expect(barOn(w)).toBe(3);
        await w.get("[data-testid='message-feed']").trigger("pointerleave");
        await wait(220);
        expect(barOn(w)).toBeNull();
    });

    test("a send on its way or failed offers no bar", async () => {
        const messages = [1, 2].map(id => message(id, me, at(14, 40 + id)));
        const pending: PendingMessage[] = [
            { localId: "local-1", channelId: "c1", body: "On my way", status: "sending", errorCode: null },
            { localId: "local-2", channelId: "c1", body: "Still here", status: "failed", errorCode: null }
        ];
        mounted = mount(MessageFeed, inSession({ props: { pending, personAliasGuid: me, timeline: timeline(messages), isChannel: true }, attachTo: document.body }));

        const rows = mounted.findAll("[data-testid='pending-row']");
        expect(rows).toHaveLength(2);
        for (const row of rows) {
            expect(row.attributes("data-hot-id")).toBeUndefined();
            await row.trigger("pointerover");
            await wait(1000);
            expect(bars(mounted)).toHaveLength(0);
        }
    });

    // The bar is one element for the feed's life, so its first show, the first in a conversation
    // just opened, plays the same entrance as every show after.
    test.each([["a channel", true], ["a direct message", false]])("in %s, plays its entrance the first time it shows, as every time after", async (_kind, isChannel) => {
        const w = drawFour(isChannel, true);

        await pointTo(w, 2);
        await wait(150);
        expect(barOn(w)).toBe(2);
        expect(isEntering(w)).toBe(true);

        // Vue's Transition holds a leaving element until the frames after its fade.
        await w.get("[data-testid='message-feed']").trigger("pointerleave");
        await wait(1000);
        await wait(100);
        expect(barOn(w)).toBeNull();

        await pointTo(w, 3);
        await wait(150);
        expect(barOn(w)).toBe(3);
        expect(isEntering(w)).toBe(true);
    });

    test("goes at once when its message is deleted while it shows, and the next bar plays its entrance", async () => {
        const w = drawFour(true, true);
        await pointTo(w, 2);
        await wait(150);

        held.messages[1].deleted_at = at(14, 50);
        held.messages[1].body = null;
        await settle();
        expect(barOn(w)).toBeNull();

        await pointTo(w, 3);
        await wait(150);
        expect(barOn(w)).toBe(3);
        expect(isEntering(w)).toBe(true);
    });

    test("goes when its message is deleted while its menu holds it, and holds nothing after", async () => {
        const matches = Element.prototype.matches;
        jest.spyOn(Element.prototype, "matches").mockImplementation(function (this: Element, selector: string) {
            return selector === ":focus-visible" ? false : matches.call(this, selector);
        });
        const w = drawFour(true);
        await pointTo(w, 2);
        await wait(150);
        (w.get("[data-testid='action-bar'] button[aria-label='More actions']").element as HTMLElement).click();
        await settle();

        held.messages[1].deleted_at = at(14, 50);
        held.messages[1].body = null;
        await settle();
        expect(barOn(w)).toBeNull();

        // Nothing still holds it: the next message shows its bar after the rest, and it leaves after the grace.
        await pointTo(w, 3);
        await wait(150);
        expect(barOn(w)).toBe(3);
        await w.get("[data-testid='message-feed']").trigger("pointerleave");
        await wait(220);
        expect(barOn(w)).toBeNull();
    });

    // The bar's own tools sit inside its message's row, so Tab out of them into the next message
    // must leave the bar there, not keep it held where it was.
    test("Tab from one message's bar into another message shows that message's bar at once", async () => {
        focusIsKeyboard();
        const w = drawFour(true);

        (w.get("[data-hot-id='2']").element as HTMLElement).focus();
        await settle();
        expect(barOn(w)).toBe(2);

        (w.get("[data-testid='action-bar'] button").element as HTMLElement).focus();
        await settle();
        expect(barOn(w)).toBe(2);

        (w.get("[data-hot-id='3']").element as HTMLElement).focus();
        await settle();
        expect(barOn(w)).toBe(3);

        await wait(1000);
        expect(barOn(w)).toBe(3);
    });

    test("a keyboard's focus inside the bar holds it while the pointer goes, and once focus leaves the feed it goes after its grace", async () => {
        focusIsKeyboard();
        const w = drawFour(true);
        const outside = document.createElement("button");
        document.body.appendChild(outside);

        (w.get("[data-hot-id='2']").element as HTMLElement).focus();
        await settle();
        (w.get("[data-testid='action-bar'] button").element as HTMLElement).focus();
        await settle();

        await pointTo(w, 4);
        await w.get("[data-testid='message-feed']").trigger("pointerleave");
        await wait(1000);
        expect(barOn(w)).toBe(2);

        outside.focus();
        await wait(219);
        expect(barOn(w)).toBe(2);
        await wait(1);
        expect(barOn(w)).toBeNull();
    });
});

// A failed send's own Not sent marker reaches the feed's owner as the one message's Try again or
// Delete, by its key, so one failure among several is mended alone.
describe("a failed send's own choices", () => {
    test("Try again and Delete on one failed message ask the owner for that message alone", async () => {
        const wrapper = draw({ timeline: timeline([message(1, anna, at(14, 50))]), pending: [pendingRow("a", "failed"), pendingRow("b", "failed"), pendingRow("c", "failed")] });
        const markers = wrapper.findAll("[data-testid='message-failed-actions']");
        expect(markers).toHaveLength(3);

        await markers[1].trigger("click");
        await nextTick();
        await wrapper.findAll("[role='menuitem']")[0].trigger("click");
        expect(wrapper.emitted("retry")).toEqual([[["b"]]]);

        await wrapper.findAll("[data-testid='message-failed-actions']")[1].trigger("click");
        await nextTick();
        await wrapper.findAll("[role='menuitem']")[1].trigger("click");
        expect(wrapper.emitted("discard")).toEqual([["b"]]);
    });
});

// The feed mounts as its room opens, so the first page its timeline reads after that is its open's
// first read, which its tail carries as the open's however late it lands; a page read before the
// feed mounted is not.
describe("the open's first read, as the feed hands it to its tail", () => {
    test("the tail is told the open has landed once a page is read after the feed mounts, and not before", async () => {
        const tails = jest.requireActual<typeof import("../../../../../src/Communication/Chat/ChatShell/composables/useFeedTail.partial")>("../../../../../src/Communication/Chat/ChatShell/composables/useFeedTail.partial");
        const handed: { landed?: () => boolean }[] = [];
        const real = tails.useFeedTail;
        const spy = jest.spyOn(tails, "useFeedTail").mockImplementation(options => {
            handed.push(options);
            return real(options);
        });
        try {
            const state = timeline([message(1, anna, at(14, 50))], { pagesRead: 3 });
            draw({ timeline: state });
            const tail = handed.find(options => options.landed);
            expect(tail?.landed?.()).toBe(false);

            state.pagesRead++;
            await nextTick();

            expect(tail?.landed?.()).toBe(true);
        }
        finally {
            spy.mockRestore();
        }
    });
});

// A link's preview lands on a message after it was drawn. On the newest message it changes the
// tail's height, so the tail is told, as it is of a send's row, and a reader at the newest end
// stays there as the card grows in; a preview on an older message is not the tail's.
describe("a link's preview, as the feed hands it to its tail", () => {
    test("the tail's state moves when the newest message's preview lands, and not for an older one's", () => {
        const tails = jest.requireActual<typeof import("../../../../../src/Communication/Chat/ChatShell/composables/useFeedTail.partial")>("../../../../../src/Communication/Chat/ChatShell/composables/useFeedTail.partial");
        const handed: { drawn: () => unknown }[] = [];
        const real = tails.useFeedTail;
        const spy = jest.spyOn(tails, "useFeedTail").mockImplementation(options => {
            handed.push(options);
            return real(options);
        });
        try {
            const state = timeline([message(1, anna, at(14, 50)), message(2, anna, at(14, 51))]);
            draw({ timeline: state });
            const tail = handed[handed.length - 1];
            const metadata = { v: 1, preview: { url: "https://www.sunvalley.church/", host: "www.sunvalley.church", site: null, title: "Sun Valley", description: null } };
            const before = JSON.stringify(tail.drawn());

            state.messages[0].metadata = metadata;
            expect(JSON.stringify(tail.drawn())).toBe(before);

            state.messages[1].metadata = metadata;
            expect(JSON.stringify(tail.drawn())).not.toBe(before);
        }
        finally {
            spy.mockRestore();
        }
    });
});

// The messages are one Tab stop. The stop is held by the message last focused while it is drawn,
// else by the newest; Up and Down move between every message drawn, other people's mid-run ones
// included, and keys pressed inside a message stay with what is inside it.
describe("the feed's one Tab stop", () => {
    let mounted: VueWrapper | null = null;

    afterEach(() => {
        mounted?.unmount();
        mounted = null;
    });

    function attached(props: FeedProps): VueWrapper {
        Element.prototype.scrollIntoView = jest.fn();
        mounted = mount(MessageFeed, inSession({ props: { pending: [], personAliasGuid: me, ...props }, attachTo: document.body }));
        return mounted;
    }

    function rowOf(id: number): HTMLElement {
        return document.querySelector<HTMLElement>(`[data-message-id='${id}']`) as HTMLElement;
    }

    function press(key: string): KeyboardEvent {
        const event = new KeyboardEvent("keydown", { key, bubbles: true, cancelable: true });
        (document.activeElement ?? document.body).dispatchEvent(event);
        return event;
    }

    /** Anna's run of three, then the reader's own message: Anna's middle row is a mid-run message. */
    const run = (): TimelineMessage[] => [message(1, anna, at(14, 0)), message(2, anna, at(14, 1)), message(3, anna, at(14, 2)), message(4, me, at(14, 3))];

    function stops(): number {
        return document.querySelectorAll("[data-testid='message-row'][tabindex='0']").length;
    }

    test("is one stop, on the newest message while none has been focused", async () => {
        attached({ timeline: timeline(run()) });
        await nextTick();

        expect(stops()).toBe(1);
        expect(rowOf(4).tabIndex).toBe(0);
    });

    test("Up and Down reach another person's mid-run message, and the stop follows the message last focused", async () => {
        attached({ timeline: timeline(run()) });
        await nextTick();
        rowOf(1).focus();

        expect(press("ArrowDown").defaultPrevented).toBe(true);
        expect(document.activeElement).toBe(rowOf(2));
        await nextTick();
        expect(rowOf(2).tabIndex).toBe(0);
        expect(stops()).toBe(1);

        press("End");
        expect(document.activeElement).toBe(rowOf(4));
        press("Home");
        expect(document.activeElement).toBe(rowOf(1));
    });

    test("arrows pressed on something inside a message move no message", async () => {
        attached({ timeline: timeline([message(1, anna, at(14, 0), { pieces: [{ type: "link", text: "a.org", url: "https://a.org" }] } as Partial<TimelineMessage>), message(2, anna, at(14, 1))]) });
        await nextTick();
        const link = rowOf(1).querySelector<HTMLElement>("a") as HTMLElement;
        link.focus();

        expect(press("ArrowDown").defaultPrevented).toBe(false);
        expect(document.activeElement).toBe(link);
    });

    test("Down crosses a folded line of blocked messages, keyed by its first message", async () => {
        const blocked = (id: number, minute: number): TimelineMessage => message(id, anna, at(14, minute), { body: null, sender_nick_name: null, blocked: true } as Partial<TimelineMessage>);
        attached({ timeline: timeline([message(1, me, at(14, 0)), blocked(2, 1), blocked(3, 2), message(4, me, at(14, 3))]) });
        await nextTick();
        rowOf(1).focus();

        press("ArrowDown");
        const line = document.activeElement as HTMLElement;
        expect(line.getAttribute("data-state")).toBe("blocked");
        press("ArrowDown");
        expect(document.activeElement).toBe(rowOf(4));
    });

    test("a message arriving keeps the stop on the message focused", async () => {
        const state = timeline(run());
        attached({ timeline: state });
        await nextTick();
        rowOf(2).focus();
        await nextTick();

        state.messages.push(message(5, anna, at(14, 4)));
        await nextTick();

        expect(rowOf(2).tabIndex).toBe(0);
        expect(stops()).toBe(1);
    });
});

// Mark unread moves the person's place back above a message while they are in the conversation.
// The timeline records the mark as an event of the visit, and the feed takes it as the send's
// raise is taken: the fence drops to the new position and a line faded by Mark as read draws again.
describe("Mark unread in the open conversation", () => {
    /** The conversation opened on three of Anna's messages, read up to the position given. */
    async function opened(readCursor: number, firstUnreadId: number | null): Promise<{ wrapper: VueWrapper, timelines: ReturnType<typeof createTimelines> }> {
        const timelines = createTimelines({
            motion: createMessageMotion(),
            mask: platformMask,
            limits: () => ({ history_page_size: 50 }),
            fetchPage: async () => ({
                messages: [message(3, anna, at(11, 31)), message(2, anna, at(11, 30)), message(1, anna, at(11, 0))],
                read_cursor: readCursor,
                unread_count: firstUnreadId === null ? 0 : 3 - readCursor,
                first_unread_id: firstUnreadId,
                has_more: false
            })
        });
        await timelines.loadNewest("c1");
        const wrapper = draw({ timeline: timelines.state("c1"), readCursor });
        await nextTick();
        return { wrapper, timelines };
    }

    function divider(wrapper: VueWrapper): ReturnType<VueWrapper["get"]> {
        return wrapper.get("[data-testid='unread-divider']");
    }

    test("above a mark the strip counts new arrivals once while Jump is hidden, even across the mark answer", async () => {
        const { wrapper, timelines } = await opened(3, null);
        timelines.markUnread("c1", 2, 1);
        await wrapper.setProps({ isReadHeld: true, readCursor: 1 });
        placeScroll(wrapper, 0);
        FakeIntersectionObserver.report(divider(wrapper).element, false, 800);
        const send = (id: number, extra: Partial<TimelineMessage> = {}): void =>
            timelines.applyEvent("c1", "message.created", message(id, anna, at(12, id), extra));
        send(4);
        send(5);
        // The server counted through 4. Live delivery has already passed the answer.
        timelines.markUnread("c1", 2, 1, 3, 4);
        await nextTick();
        expect(wrapper.get(".chat-strip-jump").text()).toContain("4 new messages");
        send(5);
        send(6, { blocked: true });
        send(7, { message_type: "system" });
        send(8, { person_alias_guid: me });
        send(9);
        send(10);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(false);
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);
        expect(wrapper.get(".chat-strip-jump").attributes("aria-label")).toBe("6 new messages since 11:30 AM. Jump to the first");
        FakeIntersectionObserver.report(divider(wrapper).element, true);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(true);
    });

    test("after Mark as read, Mark unread on an older message draws the line unfaded, with its strip", async () => {
        const { wrapper, timelines } = await opened(1, 2);
        await wrapper.get("[data-testid='mark-read']").trigger("click");
        expect(divider(wrapper).classes()).toContain("is-read");

        timelines.markUnread("c1", 3, 2);
        await nextTick();

        expect(divider(wrapper).classes()).not.toContain("is-read");
        expect(isBefore(wrapper.get("[data-message-id='2']").element, divider(wrapper).element)).toBe(true);
        expect(isBefore(divider(wrapper).element, wrapper.get("[data-message-id='3']").element)).toBe(true);
        expect(wrapper.get(".chat-feed-frame").classes()).toContain("has-strip-room");

        FakeIntersectionObserver.report(divider(wrapper).element, false);
        await nextTick();
        expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);
    });

    test("a mark below where a send raised the fence draws its line, and the next send raises it again", async () => {
        const { wrapper, timelines } = await opened(3, null);
        await wrapper.setProps({ pending: [pendingRow("a")] });

        timelines.markUnread("c1", 2, 1);
        await nextTick();
        expect(isBefore(divider(wrapper).element, wrapper.get("[data-message-id='2']").element)).toBe(true);

        await wrapper.setProps({ pending: [pendingRow("a"), pendingRow("b")] });
        expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);
    });

    test("is said politely with the time of the message it was marked from", async () => {
        document.body.replaceChildren();
        const { timelines } = await opened(3, null);

        timelines.markUnread("c1", 2, 1);
        await nextTick();

        expect(plain(document.querySelector("[data-testid='announcer-polite']")?.textContent ?? "")).toBe("Marked unread from 11:30 AM");
    });

    // A refused mark changed nothing at the platform, so the visit's line goes back as it stood,
    // faded by Mark as read again where it had been.
    test("undone, the line goes back as it stood", async () => {
        const { wrapper, timelines } = await opened(1, 2);
        await wrapper.get("[data-testid='mark-read']").trigger("click");

        const undo = timelines.markUnread("c1", 3, 2);
        await nextTick();
        undo();
        await nextTick();

        expect(divider(wrapper).classes()).toContain("is-read");
        expect(isBefore(divider(wrapper).element, wrapper.get("[data-message-id='2']").element)).toBe(true);
    });

    // A row is told seen once, as it comes into view, and the held visit let those go by. When the
    // hold ends, by a phone coming back to the room or any other way, the rows on screen are told
    // again, so what the person reads from then is saved without scrolling anything new into view.
    describe("its hold ending", () => {
        // a row is told seen only in a page the reader is looking at, which jsdom's is not
        beforeEach(() => {
            Object.defineProperty(document, "visibilityState", { value: "visible", configurable: true });
        });

        afterEach(() => {
            delete (document as { visibilityState?: string }).visibilityState;
        });

        test("tells the rows on screen seen again, and none that left the screen", async () => {
            const { wrapper } = await opened(1, 2);
            await wrapper.setProps({ isReadHeld: true });
            FakeIntersectionObserver.report(wrapper.get("[data-message-id='1']").element, true);
            FakeIntersectionObserver.report(wrapper.get("[data-message-id='2']").element, true);
            FakeIntersectionObserver.report(wrapper.get("[data-message-id='3']").element, true);
            FakeIntersectionObserver.report(wrapper.get("[data-message-id='1']").element, false);
            const told = wrapper.emitted("seen")?.length ?? 0;
            expect(told).toBe(3);

            await wrapper.setProps({ isReadHeld: false });

            expect((wrapper.emitted("seen") ?? []).slice(told).map(e => e[0]).sort()).toEqual([2, 3]);
        });

        test("tells nothing again while the hold goes on", async () => {
            const { wrapper } = await opened(1, 2);
            FakeIntersectionObserver.report(wrapper.get("[data-message-id='3']").element, true);
            const told = wrapper.emitted("seen")?.length ?? 0;
            expect(told).toBe(1);

            await wrapper.setProps({ isReadHeld: true });

            expect(wrapper.emitted("seen")?.length ?? 0).toBe(told);
        });
    });

    // A conversation under Browse channels, New message or a phone's list or thread stays laid
    // out, its rows still meeting its own scroller, but none is in front of the person: nothing is
    // told seen until it is uncovered, and then the rows on screen are.
    describe("covered by another pane", () => {
        beforeEach(() => {
            Object.defineProperty(document, "visibilityState", { value: "visible", configurable: true });
        });

        afterEach(() => {
            delete (document as { visibilityState?: string }).visibilityState;
        });

        // Only a tab come back to with something new in it starts a new visit: a thread or a panel
        // is beside the conversation, and a tab where nothing came is as it was left.
        test.each(["tab", "thread", "panel"])("returning from a %s keeps the visit’s line, but for a tab something came in while it was hidden", async away => {
            const { wrapper, timelines } = await opened(1, 2);
            await wrapper.setProps({ readCursor: 3 });
            FakeIntersectionObserver.report(divider(wrapper).element, false);
            for (const arrivals of [0, 1]) {
                if (away === "tab") {
                    Object.defineProperty(document, "visibilityState", { value: "hidden", configurable: true });
                    document.dispatchEvent(new Event("visibilitychange"));
                }
                else {
                    await wrapper.setProps({ isHidden: true, isCovered: away === "panel" });
                }
                if (arrivals) {
                    timelines.applyEvent("c1", "message.created", message(4, anna, at(11, 32)));
                    await nextTick();
                    await nextTick();
                }
                const told = wrapper.emitted("seen")?.length ?? 0;
                FakeIntersectionObserver.report(wrapper.get(`[data-message-id='${3 + arrivals}']`).element, true);
                expect(wrapper.emitted("seen")?.length ?? 0).toBe(told);
                Object.defineProperty(document, "visibilityState", { value: "visible", configurable: true });
                document.dispatchEvent(new Event("visibilitychange"));
                await wrapper.setProps({ isHidden: false, isCovered: false });
                expect(wrapper.emitted("seen")?.slice(-1)).toEqual([[3 + arrivals]]);
                const isNewVisit = away === "tab" && arrivals > 0;
                const firstNew = isNewVisit ? 4 : 2;
                expect(isBefore(wrapper.get(`[data-message-id='${firstNew - 1}']`).element, divider(wrapper).element)).toBe(true);
                expect(isBefore(divider(wrapper).element, wrapper.get(`[data-message-id='${firstNew}']`).element)).toBe(true);
                expect(isShown(wrapper, "[data-testid='unread-strip']")).toBe(true);
                expect(wrapper.get(".chat-strip-jump").text()).toContain(isNewVisit ? "1 new message" : `${2 + arrivals} new messages`);
                expect(wrapper.get(".chat-strip-jump").text()).toContain(isNewVisit ? "since 11:32 AM" : "since 11:30 AM");
            }
        });

        describe("a tab come back to", () => {
            function setTab(visibility: "hidden" | "visible"): void {
                Object.defineProperty(document, "visibilityState", { value: visibility, configurable: true });
                document.dispatchEvent(new Event("visibilitychange"));
            }

            function lineBefore(wrapper: VueWrapper): string | undefined {
                const line = wrapper.find("[data-testid='unread-divider']");
                return line.exists()
                    ? wrapper.findAll("[data-message-id]").find(row => isBefore(line.element, row.element))?.attributes("data-message-id")
                    : undefined;
            }

            test("draws the line above the first message that came while it was hidden, and none for the next one seen arriving", async () => {
                const { wrapper, timelines } = await opened(3, null);
                setTab("hidden");
                timelines.applyEvent("c1", "message.created", message(4, me, at(11, 32)));
                timelines.applyEvent("c1", "message.created", message(5, anna, at(11, 33)));
                timelines.applyEvent("c1", "message.created", message(6, anna, at(11, 34)));
                await nextTick();
                setTab("visible");
                await wrapper.setProps({ readCursor: 6 });
                expect(lineBefore(wrapper)).toBe("5");

                timelines.applyEvent("c1", "message.created", message(7, anna, at(11, 35)));
                await nextTick();
                expect(lineBefore(wrapper)).toBe("5");
            });

            test.each([
                ["an empty channel, never read", null, 0, "4"],
                ["an empty channel, read to its start", 0, 0, "4"],
                ["a channel never read, with nothing unread in what was there before her", null, 3, "4"]
            ])("draws it above the first message of %s", async (_, readCursor, held, before) => {
                const timelines = createTimelines({
                    motion: createMessageMotion(),
                    mask: platformMask,
                    limits: () => ({ history_page_size: 50 }),
                    fetchPage: async () => ({
                        messages: held ? [message(held, anna, at(11, 31))] : [],
                        read_cursor: readCursor,
                        unread_count: 0,
                        first_unread_id: null,
                        has_more: false
                    })
                });
                await timelines.loadNewest("c1");
                const wrapper = draw({ timeline: timelines.state("c1"), readCursor });
                await nextTick();
                setTab("hidden");
                timelines.applyEvent("c1", "message.created", message(4, anna, at(11, 32)));
                await nextTick();
                setTab("visible");
                await nextTick();
                expect(lineBefore(wrapper)).toBe(before);
            });

            test("draws none in a channel never read whose first messages load after the page was hidden", async () => {
                const timelines = createTimelines({
                    motion: createMessageMotion(),
                    mask: platformMask,
                    limits: () => ({ history_page_size: 50 }),
                    fetchPage: async () => ({
                        messages: [message(2, anna, at(11, 30)), message(3, anna, at(11, 31))],
                        read_cursor: null,
                        unread_count: 0,
                        first_unread_id: null,
                        has_more: false
                    })
                });
                const wrapper = draw({ timeline: timelines.state("c1"), readCursor: null });
                await nextTick();
                setTab("hidden");
                setTab("visible");
                await timelines.loadNewest("c1");
                await nextTick();
                await nextTick();
                expect(wrapper.findAll("[data-message-id]")).toHaveLength(2);
                expect(lineBefore(wrapper)).toBeUndefined();
            });

            test("draws it for what the page holds at the return, though its reading of the server's clock runs behind", async () => {
                const now = jest.spyOn(Date, "now").mockReturnValue(new Date(at(12, 0)).getTime() - 900);
                try {
                    const { wrapper, timelines } = await opened(3, null);
                    setTab("hidden");
                    timelines.applyEvent("c1", "message.created", message(4, anna, at(12, 0)));
                    await nextTick();
                    setTab("visible");
                    await nextTick();
                    expect(lineBefore(wrapper)).toBe("4");
                }
                finally {
                    now.mockRestore();
                }
            });

            test("draws it for what the catch-up brings after the return, and not for what is sent after it", async () => {
                const returnedAt = new Date(at(12, 0)).getTime();
                const now = jest.spyOn(Date, "now").mockReturnValue(returnedAt);
                try {
                    const { wrapper, timelines } = await opened(3, null);
                    setTab("hidden");
                    setTab("visible");
                    timelines.applyEvent("c1", "message.created", message(4, anna, at(12, 1)));
                    await nextTick();
                    expect(lineBefore(wrapper)).toBeUndefined();

                    await wrapper.setProps({ readCursor: 4 });
                    setTab("hidden");
                    setTab("visible");
                    timelines.applyEvent("c1", "message.created", message(5, anna, at(11, 59)));
                    await nextTick();
                    expect(lineBefore(wrapper)).toBe("5");
                }
                finally {
                    now.mockRestore();
                }
            });

            test("keeps the line at the first message not read yet, where reading had not reached the newest", async () => {
                const { wrapper, timelines } = await opened(1, 2);
                await wrapper.setProps({ readCursor: 2 });
                setTab("hidden");
                timelines.applyEvent("c1", "message.created", message(4, anna, at(11, 32)));
                await nextTick();
                setTab("visible");
                await nextTick();
                expect(lineBefore(wrapper)).toBe("3");
            });

            test("draws none where the person answered from another device meanwhile, nor moves a mark unread", async () => {
                const { wrapper, timelines } = await opened(3, null);
                setTab("hidden");
                timelines.applyEvent("c1", "message.created", message(4, anna, at(11, 32)));
                timelines.applyEvent("c1", "message.created", message(5, me, at(11, 33)));
                await nextTick();
                setTab("visible");
                await nextTick();
                expect(lineBefore(wrapper)).toBeUndefined();

                timelines.markUnread("c1", 2, 1);
                await wrapper.setProps({ isReadHeld: true, readCursor: 1 });
                setTab("hidden");
                timelines.applyEvent("c1", "message.created", message(6, anna, at(11, 34)));
                await nextTick();
                setTab("visible");
                await nextTick();
                expect(lineBefore(wrapper)).toBe("2");
            });

            test("a send after the return takes the line away, and a late catch-up draws none above it", async () => {
                const { wrapper, timelines } = await opened(3, null);
                setTab("hidden");
                timelines.applyEvent("c1", "message.created", message(4, anna, at(11, 32)));
                await nextTick();
                setTab("visible");
                await nextTick();
                expect(lineBefore(wrapper)).toBe("4");

                await wrapper.setProps({ pending: [pendingRow("a")] });
                expect(lineBefore(wrapper)).toBeUndefined();
                timelines.applyEvent("c1", "message.created", message(5, anna, at(11, 33)));
                await nextTick();
                expect(lineBefore(wrapper)).toBeUndefined();
            });
        });

        test("returning from another room starts at the unseen arrivals, skipping own and blocked messages", async () => {
            const state = timeline([message(1, anna, at(10, 0)), message(2, anna, at(10, 1))], { readCursor: 1, firstUnreadId: 2, unreadCount: 1 });
            const first = draw({ timeline: state, readCursor: 1 });
            await first.setProps({ readCursor: 2 });
            first.unmount();
            state.messages.push(message(3, me, at(11, 0)), message(4, anna, at(11, 1), { blocked: true }),
                message(5, anna, at(11, 2)), message(6, anna, at(11, 3)));
            const wrapper = draw({ timeline: state, readCursor: 2 });
            await wrapper.setProps({ readCursor: 6 });
            expect(isBefore(wrapper.get("[data-message-id='4']").element, divider(wrapper).element)).toBe(true);
            expect(isBefore(divider(wrapper).element, wrapper.get("[data-message-id='5']").element)).toBe(true);
            FakeIntersectionObserver.report(divider(wrapper).element, false);
            await nextTick();
            expect(wrapper.get(".chat-strip-jump").attributes("aria-label")).toBe("2 new messages since 11:02 AM. Jump to the first");
        });

        test("a visible arrival starts no line and a reply from another device leaves none on reopening unless marked unread", async () => {
            const { wrapper, timelines } = await opened(3, null);
            timelines.applyEvent("c1", "message.created", message(4, anna, at(11, 32)));
            await nextTick();
            expect(wrapper.find("[data-testid='unread-divider']").exists()).toBe(false);
            wrapper.unmount();
            timelines.applyEvent("c1", "message.created", message(5, me, at(11, 33)));
            const state = timelines.state("c1");
            const returned = draw({ timeline: state, readCursor: 3 });
            expect(returned.find("[data-testid='unread-divider']").exists()).toBe(false);
            returned.unmount();
            timelines.markUnread("c1", 4, 3);
            const marked = draw({ timeline: state, readCursor: 3, isReadHeld: true });
            expect(isBefore(divider(marked).element, marked.get("[data-message-id='4']").element)).toBe(true);
        });

        test("tells no row seen while covered, and the rows on screen once uncovered", async () => {
            const { wrapper } = await opened(1, 2);
            await wrapper.setProps({ isHidden: true });
            const told = wrapper.emitted("seen")?.length ?? 0;
            FakeIntersectionObserver.report(wrapper.get("[data-message-id='3']").element, true);

            expect(wrapper.emitted("seen")?.length ?? 0).toBe(told);

            await wrapper.setProps({ isHidden: false });

            expect((wrapper.emitted("seen") ?? []).slice(told).map(e => e[0])).toEqual([3]);
        });
    });
});

describe("a window at a message far back", () => {
    // The live timeline holds the newest messages, 40 to 45; the window around message 10 is
    // drawn alone, and the live timeline's read state is the only one the feed reads.
    function live(extra: Partial<TimelineState> = {}): TimelineState {
        return timeline([40, 41, 42, 43, 44, 45].map(id => message(id, anna, at(14, id))), { hasMore: true, ...extra });
    }

    function feedWindow(ids: number[] = [8, 9, 10, 11, 12]): FeedWindow {
        return reactive({ messages: ids.map(id => message(id, anna, at(13, id))), hasMore: true, hasNewer: true, isLoaded: true }) as FeedWindow;
    }

    function drawnIds(wrapper: VueWrapper): number[] {
        return wrapper.findAll("[data-message-id]").map(row => Number(row.attributes("data-message-id")));
    }

    test("draws the window's rows alone, never the live timeline's", () => {
        const wrapper = draw({ timeline: live(), feedWindow: feedWindow(), landOnId: 10 });

        expect(drawnIds(wrapper)).toEqual([8, 9, 10, 11, 12]);
    });

    test("shows Jump to latest even at the window's end, and its press leaves the window", async () => {
        const wrapper = draw({ timeline: live(), feedWindow: feedWindow(), landOnId: 10 });
        placeScroll(wrapper, 1500);
        await nextTick();

        expect(isShown(wrapper, "[data-testid='jump-latest']")).toBe(true);
        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("Jump to latest");

        await wrapper.get("[data-testid='jump-latest']").trigger("click");
        expect(wrapper.emitted("leaveWindow")).toEqual([[false]]);
    });

    // The feed drawn at the newest is a new one, and the pill that had focus goes with the old,
    // so the press says whether it had focus and the new feed gives its newest row focus.
    test("pressed from the keyboard, says it had focus as it leaves the window", async () => {
        const wrapper = mount(MessageFeed, inSession({
            props: { pending: [], personAliasGuid: me, timeline: live(), feedWindow: feedWindow(), landOnId: 10 },
            attachTo: document.body
        }));
        placeScroll(wrapper, 1500);
        await nextTick();

        const jump = wrapper.get("[data-testid='jump-latest']");
        (jump.element as HTMLElement).focus();
        await jump.trigger("click");

        expect(wrapper.emitted("leaveWindow")).toEqual([[true]]);
        wrapper.unmount();
    });

    test("a feed drawn at the newest after a keyboard's Jump to latest gives its newest row focus as it paints", async () => {
        const wrapper = mount(MessageFeed, inSession({
            props: { pending: [], personAliasGuid: me, timeline: live(), isNewestFocused: true },
            attachTo: document.body
        }));
        await nextTick();
        await nextTick();

        expect(document.activeElement).toBe(wrapper.get("[data-message-id='45']").element);
        wrapper.unmount();
    });

    test("a feed drawn at the newest by the pointer leaves focus where it was", async () => {
        const wrapper = mount(MessageFeed, inSession({
            props: { pending: [], personAliasGuid: me, timeline: live() },
            attachTo: document.body
        }));
        await nextTick();
        await nextTick();

        expect(wrapper.element.contains(document.activeElement)).toBe(false);
        wrapper.unmount();
    });

    // The pill always shows in a window and stands over the feed's foot, so the end row that
    // pages newer messages, its Try again included, keeps the pill's room below it.
    test("gives the end row the pill's room while newer messages remain, and not once they are all in", async () => {
        const window = feedWindow();
        const wrapper = draw({ timeline: live(), feedWindow: window, landOnId: 10, loadNewer: async () => undefined });
        await nextTick();

        expect(wrapper.find("[data-testid='feed-newer']").exists()).toBe(true);
        expect(wrapper.get(".chat-feed-frame").classes()).toContain("has-newer");

        window.hasNewer = false;
        await nextTick();
        expect(wrapper.get(".chat-feed-frame").classes()).not.toContain("has-newer");
    });

    // The row that pages newer messages stands over the pill's room, its button saying Try again
    // when a page fails, which is when a failure's notice shows. So the feed tells the element
    // holding it the button's top over the notices' own 14px, with their gap: the pill's room under
    // the row, the row's own foot and the button. Once every newer message is in, the pill alone.
    test("tells the element holding the feed how far the row that pages newer messages reaches over the notices, then the pill's reach once it goes", async () => {
        const read = (path: string): string => readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell", path), "utf8");
        const feedSource = read("components/messageFeed.partial.obs");
        const noticeSource = read("ui/notice.partial.obs");
        const footRoom = Number(/\.chat-feed-frame\.has-jump \{[^}]*?--chat-feed-bottom-mask: (\d+)px;/.exec(feedSource)?.[1]);
        const rowFoot = Number(/\.chat-more \{[^}]*?\bpadding: \d+px \d+px (\d+)px;/.exec(read("ui/loadMoreRow.partial.obs"))?.[1]);
        const buttonHeight = Number(/\.chat-btn\.is-sm \{[^}]*?\bheight: (\d+)px;/.exec(read("ui/button.partial.obs"))?.[1]);
        const pillHeight = Number(/\.chat-jump \{[^}]*?\bheight: (\d+)px;/.exec(feedSource)?.[1]);
        const noticeGap = Number(/\.chat-notices \{[^}]*?\bgap: (\d+)px;/.exec(noticeSource)?.[1]);
        const noticeFoot = Number(/\.chat-notices \{[^}]*?\bbottom: calc\((\d+)px/.exec(noticeSource)?.[1]);
        expect(Number.isNaN(footRoom + rowFoot + buttonHeight + pillHeight + noticeGap + noticeFoot)).toBe(false);

        const window = feedWindow();
        const wrapper = draw({ timeline: live(), feedWindow: window, landOnId: 10, loadNewer: async () => undefined });
        await nextTick();
        const footReach = (): unknown => (wrapper.vm as unknown as { footReach: unknown }).footReach;

        expect(wrapper.find("[data-testid='feed-newer']").exists()).toBe(true);
        expect(footReach()).toBe(footRoom + rowFoot + buttonHeight + noticeGap - noticeFoot);

        window.hasNewer = false;
        await nextTick();
        expect(footReach()).toBe(pillHeight + noticeGap);
    });

    test("counts live arrivals on the pill and draws none of them", async () => {
        const state = live();
        const wrapper = draw({ timeline: state, feedWindow: feedWindow(), landOnId: 10 });
        placeScroll(wrapper, 1500);
        await nextTick();

        state.messages.push(message(46, anna, at(14, 46)), message(47, me, at(14, 47)));
        await nextTick();
        await nextTick();

        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("1 new message");
        expect(drawnIds(wrapper)).toEqual([8, 9, 10, 11, 12]);
    });

    test("draws no typing and no pending or failed rows, which belong to the newest end", async () => {
        const wrapper = draw({ timeline: live(), feedWindow: feedWindow(), landOnId: 10, typing: annaTyping, pending: [pendingRow("a"), pendingRow("b", "failed")] });
        await nextTick();

        expect(drawnIds(wrapper)).toEqual([8, 9, 10, 11, 12]);
        expect(wrapper.find("[data-testid='typing-bubble']").exists() && isShown(wrapper, "[data-testid='typing-bubble']")).toBe(false);
        expect(wrapper.text()).not.toContain("pending a");
        expect(wrapper.text()).not.toContain("pending b");
    });

    test("draws the New divider only where its message is in the window, never at the window's top", () => {
        const above = draw({ timeline: live({ firstUnreadId: 3, unreadCount: 40 }), feedWindow: feedWindow(), landOnId: 10 });
        const below = draw({ timeline: live({ firstUnreadId: 42, unreadCount: 4 }), feedWindow: feedWindow(), landOnId: 10 });
        const inside = draw({ timeline: live({ firstUnreadId: 11, unreadCount: 30 }), feedWindow: feedWindow(), landOnId: 10 });

        expect(above.find("[data-testid='unread-divider']").exists()).toBe(false);
        expect(below.find("[data-testid='unread-divider']").exists()).toBe(false);
        expect(isBefore(inside.get("[data-testid='unread-divider']").element, inside.get("[data-message-id='11']").element)).toBe(true);
        expect(isBefore(inside.get("[data-message-id='10']").element, inside.get("[data-testid='unread-divider']").element)).toBe(true);
    });

    test("Mark unread on a window row draws the divider there and says it once", async () => {
        document.body.replaceChildren();
        const state = live({ readCursor: 45 });
        const wrapper = draw({ timeline: state, feedWindow: feedWindow(), landOnId: 10, readCursor: 45 });
        await nextTick();

        state.firstUnreadId = 10;
        state.readCursor = 9;
        state.unreadMark = { at: 1, cursor: 9, undoes: null };
        await nextTick();

        expect(isBefore(wrapper.get("[data-testid='unread-divider']").element, wrapper.get("[data-message-id='10']").element)).toBe(true);
        expect(plain(document.querySelector("[data-testid='announcer-polite']")?.textContent ?? "")).toBe("Marked unread from 1:10 PM");
    });

    test("Mark as read saves the live timeline's newest, not the window's last row", async () => {
        const wrapper = draw({ timeline: live({ firstUnreadId: 11, unreadCount: 30 }), feedWindow: feedWindow(), landOnId: 10 });
        await nextTick();

        await wrapper.get("[data-testid='mark-read']").trigger("click");

        expect(drawnIds(wrapper)).toEqual([8, 9, 10, 11, 12]);
        expect(wrapper.emitted("markRead")).toEqual([[45]]);
    });

    test("a newer page drawn below keeps the reader where they were, at the window's end too", async () => {
        const window = feedWindow();
        const wrapper = draw({ timeline: live(), feedWindow: window, landOnId: 10, loadNewer: async () => undefined });
        // the landing places the reader first, then they scroll to the window's end
        await flushPromises();
        placeScroll(wrapper, 1500);
        await nextTick();

        window.messages.push(message(13, anna, at(13, 13)), message(14, anna, at(13, 14)));
        await nextTick();
        await nextTick();

        expect((wrapper.get("[data-testid='message-feed']").element as HTMLElement).scrollTop).toBe(1500);
        expect(wrapper.findAll("[data-testid='feed-newer']").length).toBe(1);
    });

    test("at the join draws the live timeline in place, counts nothing new and replays no mark", async () => {
        document.body.replaceChildren();
        const state = live({ unreadMark: { at: 1, cursor: 9, undoes: null } });
        const window = feedWindow([36, 37, 38, 39, 40]);
        const wrapper = draw({ timeline: state, feedWindow: window, landOnId: 38 });
        placeScroll(wrapper, 1500);
        await nextTick();

        // the window's rows go into the live timeline, then the window goes
        state.messages.unshift(...window.messages.slice(0, 4));
        await wrapper.setProps({ feedWindow: null });
        await nextTick();
        await nextTick();

        expect(drawnIds(wrapper)).toEqual([36, 37, 38, 39, 40, 41, 42, 43, 44, 45]);
        expect(wrapper.get("[data-testid='jump-latest']").text()).toBe("Jump to latest");
        expect(document.querySelector("[data-testid='announcer-polite']")?.textContent ?? "").toBe("");
    });
});
