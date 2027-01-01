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
// The thread drawer, in the panel host: the root, a divider that counts the replies or invites the
// first, the replies in the conversation's look, a Follow toggle in the header and, at its foot, the
// reply composer its owner fills, the conversation's own Composer with isThread, whose foot offers
// to send the reply to the conversation too. Escape closes it, or goes back to the threads list it
// was opened from. Where focus goes as it opens is the frame's, tested with the frame.
//
// The component these tests are written to, threadDrawer.partial.obs:
//
//   props: root: TimelineMessage | null, replies: TimelineMessage[] (oldest first),
//          pending: PendingMessage[] (default []), isFollowing: boolean, notifyMode: string | null,
//          conversationTitle: string,
//          isChannel: boolean, isDirectMessage: boolean, isPhone: boolean, isFromList: boolean,
//          personAliasGuid: string (required)
//   slots: composer (the reply composer, filled by the drawer's owner)
//   emits: close, back, follow(isFollowing: boolean), seen(messageId: number),
//          retry(localIds: string[]) (a failed reply's own Try again), discard(localId: string)
//   marks: thread-divider, thread-follow (aria-pressed), and the composer's composer-input and
//          composer-also (the foot's label around its switch).
//
// It sits in the shared panel host, ui/panelHost.partial.obs:
//
//   props: title: string (required), subtitle: string | null, isPhone: boolean,
//          backLabel: string | null (a back chevron with this label), closeLabel: string
//   slots: actions (header buttons), top (above the scroller), default (the body)
//   emits: close, back; Escape inside it, and the back chevron, emit back when there is a back
//          label, else close
//   marks: panel-host (labelled by its title), panel-title, panel-subtitle, panel-close (the X,
//          desktop only), panel-back (the chevron: always on a phone, labelled "Back" there unless
//          a back label says otherwise)
//
// The toggle changes at once; a refused change comes back as followError, shown under the header
// with Try again where another try can pass. Only an unfollow is toasted, from useThreads' unfollowNotice, once it lands.
import { mount, VueWrapper } from "@vue/test-utils";
import { h, nextTick, reactive } from "vue";
import ThreadDrawer from "../../../../../src/Communication/Chat/ChatShell/components/threadDrawer.partial.obs";
import { providedSession } from "../sessionShapes";
import Composer from "../../../../../src/Communication/Chat/ChatShell/components/composer.partial.obs";
import MessageRow from "../../../../../src/Communication/Chat/ChatShell/components/messageRow.partial.obs";
import LoadMoreRow from "../../../../../src/Communication/Chat/ChatShell/ui/loadMoreRow.partial.obs";
import Pill from "../../../../../src/Communication/Chat/ChatShell/ui/pill.partial.obs";
import InlineNotice from "../../../../../src/Communication/Chat/ChatShell/ui/inlineNotice.partial.obs";
import Skeleton from "../../../../../src/Communication/Chat/ChatShell/ui/skeleton.partial.obs";
import { readFileSync } from "fs";
import { join } from "path";
import { unfollowNotice } from "../../../../../src/Communication/Chat/ChatShell/composables/useThreads.partial";
import { createTimelines } from "../../../../../src/Communication/Chat/ChatShell/composables/useHistory.partial";
import { platformMask } from "../../../../../src/Communication/Chat/ChatShell/heldMessage.partial";
import { createSender, sendFailure } from "../../../../../src/Communication/Chat/ChatShell/composables/useSend.partial";
import { TimelineMessage } from "../../../../../src/Communication/Chat/ChatShell/types.partial";
import { createMessageMotion, messageMotionKey } from "../../../../../src/Communication/Chat/ChatShell/messageMotion.partial";
import type { Typing } from "../../../../../src/Communication/Chat/ChatShell/composables/usePresence.partial";
import TypingBubble from "../../../../../src/Communication/Chat/ChatShell/components/typingBubble.partial.obs";
import { playAnimations } from "../tailStage";
import { busyNow, createStatusStore, told } from "../statusStore";
import { typeText } from "../../messageBox";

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
const anna = "a0000002-0000-4000-8000-000000000000";

/** The place the stores record a send or an arrival in; the drawer here is woken by what it draws. */
const place = "c1/1";
const ben = "a0000003-0000-4000-8000-000000000000";

/** The channel's name as the header shows it: plain, the hash being an icon, never a character. */
const channelTitle = "young-adults";

function message(id: number, extra: Record<string, unknown> = {}): TimelineMessage {
    return {
        id,
        parent_id: null,
        person_alias_guid: anna,
        sender_nick_name: "Anna",
        sender_last_name: "Reyes",
        sender_avatar_url: null,
        sender_listed: true,
        message_type: "text",
        body: `message ${id}`,
        pieces: null,
        blocks: null,
        created_at: new Date(2026, 9, 13, 9, id % 60).toISOString(),
        edited_at: null,
        deleted_at: null,
        visibility: "visible",
        visibility_notice: null,
        ...extra
    } as unknown as TimelineMessage;
}

function rootWith(replyCount: number): TimelineMessage {
    return message(40, {
        body: "Who's in for Saturday's hike?",
        reply_count: replyCount,
        last_reply_at: replyCount > 0 ? new Date(2026, 9, 13, 9, 41).toISOString() : null,
        repliers: replyCount > 0 ? [{ person_alias_guid: ben, nick_name: "Ben", last_name: "Okafor", avatar_url: null }] : null,
        thread_following: true,
        thread_unread: false
    });
}

function replies(count: number): TimelineMessage[] {
    return Array.from({ length: count }, (_, i) => message(41 + i, { parent_id: 40, person_alias_guid: ben, sender_nick_name: "Ben", sender_last_name: "Okafor" }));
}

let wrapper: VueWrapper | null = null;

/** The props of the reply composer the drawer's owner put in its slot, kept as the shell keeps each thread's text. */
let composerProps: Record<string, unknown> = reactive({});

/**
 * Mounts the drawer with its owner's reply composer in its slot, the conversation's own Composer
 * with isThread, named for the drawer's conversation as the shell names it. A test about an
 * entrance keeps Vue's real Transition, which marks an element entering as a browser plays it; one
 * about status provides the store its faces read.
 */
function draw(props: Record<string, unknown> = {}, isTransitionKept = false, motion = createMessageMotion(), provide: Record<symbol, unknown> = {}, composer: Record<string, unknown> = {}): VueWrapper {
    const drawerProps: Record<string, unknown> = {
        root: rootWith(3),
        replies: replies(3),
        pending: [],
        isFollowing: false,
        conversationTitle: channelTitle,
        isChannel: true,
        isDirectMessage: false,
        isPhone: false,
        isFromList: false,
        personAliasGuid: me,
        // A page that never settles, as one still on its way: a loader settling at once would be asked
        // again and again while the top stays in view.
        loadOlder: jest.fn((): Promise<void> => new Promise(() => undefined)),
        ...props
    };
    composerProps = reactive({
        isThread: true,
        title: drawerProps.conversationTitle,
        isChannel: drawerProps.isChannel,
        text: "",
        mentions: [],
        conversationKey: "thread:40",
        "onUpdate:text": (text: string) => {
            composerProps.text = text;
        },
        ...composer
    });
    wrapper = mount(ThreadDrawer, inSession({
        global: { provide: { [messageMotionKey as symbol]: motion, ...provide }, ...(isTransitionKept ? { stubs: { transition: false } } : {}) },
        props: drawerProps,
        slots: { composer: () => h(Composer, { ...composerProps }) },
        attachTo: document.body
    }));
    return wrapper;
}

/** Text as a person reads it. */
function plain(text: string | undefined | null): string {
    return (text ?? "").replace(/\s+/g, " ").trim();
}

/** Lets the drawer open and place its thread, with time to spare. */
async function afterOpen(): Promise<void> {
    await nextTick();
    await new Promise(resolve => setTimeout(resolve, 150));
    await nextTick();
}

beforeAll(() => {
    // jsdom has no ResizeObserver or IntersectionObserver; the feed and the tooltips use them.
    window.ResizeObserver ??= class {
        observe(): void { /* jsdom lays nothing out. */ }
        unobserve(): void { /* As above. */ }
        disconnect(): void { /* As above. */ }
    } as unknown as typeof ResizeObserver;
    window.IntersectionObserver ??= class {
        observe(): void { /* jsdom computes no intersections. */ }
        unobserve(): void { /* As above. */ }
        disconnect(): void { /* As above. */ }
        takeRecords(): IntersectionObserverEntry[] {
            return [];
        }
    } as unknown as typeof IntersectionObserver;
});

afterEach(() => {
    wrapper?.unmount();
    wrapper = null;
    document.body.innerHTML = "";
});

// The tail's motions run through the browser's animations, which jsdom lacks, so a stand-in keeps them.
let animations: ReturnType<typeof playAnimations>;
beforeEach(() => {
    animations = playAnimations();
});
afterEach(() => {
    animations.restore();
});

test("a thread preview reports visible replies as seen only once the reader joins", async () => {
    const original = window.IntersectionObserver;
    window.IntersectionObserver = class extends original {
        constructor(private report: IntersectionObserverCallback) {
            super(report);
        }
        observe(target: Element): void {
            if (target.hasAttribute("data-reply-id")) {
                this.report([{ target, isIntersecting: true } as IntersectionObserverEntry], this);
            }
        }
    };

    try {
        const w = draw({ isPreviewing: true, replies: replies(1) });
        await afterOpen();
        expect(w.emitted("seen")).toBeUndefined();
        await w.setProps({ isPreviewing: false });
        expect(w.emitted("seen")).toEqual([[41]]);
    }
    finally {
        window.IntersectionObserver = original;
    }
});

/**
 * The panel host's scroller laid out at the sizes given, as a browser would, its scroll clamped
 * to them; the thread's body fills it from its top, so the newest end read from layout is where
 * the scroll height puts it at rest.
 */
function layOut(w: VueWrapper, sizes: { scrollHeight: number, clientHeight: number, scrollTop: number }): void {
    const scroller = w.get(".chat-panel-body").element as HTMLElement;
    const body = w.get(".chat-th-body").element as HTMLElement;
    Object.defineProperty(body, "offsetTop", { configurable: true, get: () => 0 });
    Object.defineProperty(body, "offsetHeight", { configurable: true, get: () => sizes.scrollHeight });
    Object.defineProperty(scroller, "scrollHeight", { configurable: true, get: () => sizes.scrollHeight });
    Object.defineProperty(scroller, "clientHeight", { configurable: true, get: () => sizes.clientHeight });
    Object.defineProperty(scroller, "scrollTop", {
        configurable: true,
        get: () => sizes.scrollTop,
        set: (value: number) => sizes.scrollTop = Math.max(0, Math.min(value, sizes.scrollHeight - sizes.clientHeight))
    });
}

// The reply composer under the thread grows with its text and takes that height from the thread,
// as the conversation's composer takes it from the feed. Whether the reader is at the newest reply
// is theirs to change by scrolling, never measured again as the drawer changes size, so a reader
// there stays there, and their own reply arrives as the conversation's does.
describe("a reader at the newest reply", () => {
    const sending = { localId: "k1", channelId: "c1", body: "On my way", status: "sending", errorCode: null, parentId: 40, isShownInChannel: false };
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

    /** The reply composer growing by the height given, with no scroll; `isObserved` once the browser has told the drawer. */
    async function composerGrows(w: VueWrapper, sizes: { clientHeight: number }, by: number, isObserved: boolean): Promise<void> {
        sizes.clientHeight -= by;
        if (isObserved) {
            const scroller = w.get(".chat-panel-body").element;
            for (const observer of observers.filter(o => o.targets.includes(scroller))) {
                observer.callback([], observer as unknown as ResizeObserver);
            }
        }
        await nextTick();
    }

    // The other tab's sender hands over what failed there; only a reply sent on this page is theirs to follow.
    test.each([
        ["their own reply sent on this page takes a reader scrolled up to it", "here", 600],
        ["one that failed in their other tab leaves a reader scrolled up where they are", "elsewhere", 200]
    ])("%s", async (_, from, top) => {
        const timelines = createTimelines({ motion: createMessageMotion(), mask: platformMask, limits: () => ({ history_page_size: 50 }) });
        const sender = createSender({ send: () => new Promise(() => undefined), timelines, personAliasGuid: me, newLocalId: () => "k1", motion: createMessageMotion() });
        const w = draw({ isChannel: false });
        await afterOpen();
        const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 600 };
        layOut(w, sizes);
        const scroller = w.get(".chat-panel-body").element;
        scroller.dispatchEvent(new Event("scroll"));
        sizes.scrollTop = 200;
        scroller.dispatchEvent(new Event("scroll"));

        if (from === "here") {
            void sender.send("c1", "On my way", undefined, { parentId: 40, isShownInChannel: false });
        }
        else {
            sender.follow("c1/40", [{ localId: "k2", channelId: "c1", body: "On my way", parentId: 40, isShownInChannel: false, at: Date.now(), hadMedia: false, isFailed: true }]);
        }
        await w.setProps({ pending: sender.pending("c1") });
        await nextTick();
        await nextTick();

        expect(w.find("[data-testid='pending-row']").exists()).toBe(true);
        expect(sizes.scrollTop).toBe(top);
    });

    test("one reply arriving draws none of the others again", async () => {
        const drawn: number[] = [];
        const held = replies(30);
        const w = draw({ replies: held, isChannel: true });
        await afterOpen();
        for (const row of w.findAllComponents(MessageRow)) {
            const id = (row.props("message") as TimelineMessage).id;
            const instance = row.vm.$ as unknown as { u: Array<() => void> | null };
            (instance.u ??= []).push(() => drawn.push(id));
        }

        await w.setProps({ replies: [...held, message(90, { parent_id: 40, person_alias_guid: ben, sender_nick_name: "Ben", sender_last_name: "Okafor" })] });
        await nextTick();

        expect(drawn.filter(id => id < 70)).toEqual([]);
    });

    test("keeps the newest reply in view as the reply composer grows past the near-bottom reach", async () => {
        const w = draw({ isChannel: false });
        await afterOpen();
        const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 600 };
        layOut(w, sizes);

        await composerGrows(w, sizes, 100, true);

        expect(sizes.scrollTop).toBe(700);
    });

    test("scrolled up, is left where they are as the reply composer grows", async () => {
        const w = draw({ isChannel: false });
        await afterOpen();
        const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 600 };
        layOut(w, sizes);
        // the reader scrolls up from the newest reply, the browser telling the drawer along the way
        const scroller = w.get(".chat-panel-body").element;
        scroller.dispatchEvent(new Event("scroll"));
        sizes.scrollTop = 200;
        scroller.dispatchEvent(new Event("scroll"));

        await composerGrows(w, sizes, 100, true);

        expect(sizes.scrollTop).toBe(200);
    });

    // The send can land in the frame the composer grew, before the browser has said so.
    test.each([true, false])("their own reply sent once the reply composer grew arrives at the thread's end as the conversation's does (resize heard first: %s)", async isObserved => {
        const motion = createMessageMotion();
        const w = draw({ isChannel: false, replies: replies(3), pending: [] }, false, motion);
        await afterOpen();
        const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 600 };
        layOut(w, sizes);
        await composerGrows(w, sizes, 100, isObserved);

        motion.sent("k1", place);
        await w.setProps({ pending: [sending] });
        await nextTick();
        await nextTick();

        expect(w.get("[data-testid='pending-row']").attributes("data-tail-played") ?? "").toContain("chat-tail-in");
        expect(sizes.scrollTop).toBe(700);
    });

    // A push, a link or a quote in the thread lands the reader on a reply: it is put in the middle
    // of the drawer with one write, no smooth scroll, and held there while replies above or below
    // settle, until the person scrolls. The reply is laid out by its place in the thread's body,
    // which no transform moves; a reply settling above moves it down.
    describe("landed on a reply far up", () => {
        /** How far what settled above the landed reply has moved it down. */
        let above = 0;

        /** Lays reply 42 out 300px down the body, 40px tall, and records every scroll the drawer asks for. */
        function landing(w: VueWrapper, sizes: { scrollHeight: number, clientHeight: number, scrollTop: number }): { asked: string[], reply: HTMLElement } {
            above = 0;
            const scroller = w.get(".chat-panel-body").element as HTMLElement;
            const reply = w.get("[data-reply-id='42']").element as HTMLElement;
            Object.defineProperty(reply, "offsetTop", { configurable: true, get: () => 300 + above });
            Object.defineProperty(reply, "offsetHeight", { configurable: true, get: () => 40 });
            // a painted box that a transform moved, which the landing never reads
            reply.getBoundingClientRect = () => ({ top: -500, height: 40, bottom: -460, left: 0, right: 300, width: 300, x: 0, y: -500, toJSON: () => ({}) }) as DOMRect;
            const asked: string[] = [];
            Object.defineProperty(scroller, "scrollTop", {
                configurable: true,
                get: () => sizes.scrollTop,
                set: (value: number) => {
                    asked.push(`set ${value}`);
                    sizes.scrollTop = Math.max(0, Math.min(value, sizes.scrollHeight - sizes.clientHeight));
                }
            });
            reply.scrollIntoView = (options?: boolean | ScrollIntoViewOptions) => {
                asked.push(`into view ${typeof options === "object" ? options.behavior : options}`);
            };
            return { asked, reply };
        }

        /** A reply above the landed one settling taller, and the size watchers after. */
        async function settleAbove(w: VueWrapper, sizes: { scrollHeight: number }, by: number): Promise<void> {
            above += by;
            sizes.scrollHeight += by;
            const scroller = w.get(".chat-panel-body").element;
            for (const observer of observers.filter(o => o.targets.includes(scroller))) {
                observer.callback([], observer as unknown as ResizeObserver);
            }
            await nextTick();
        }

        /** Where reply 42 stands once landed: in the middle of the 400px drawer. */
        const centred = 300 - (400 - 40) / 2;

        test("is put in the middle with one write and no smooth scroll, flashed and given focus", async () => {
            const w = draw({ isChannel: false, replies: replies(20) });
            await afterOpen();
            const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 600 };
            layOut(w, sizes);
            const { asked, reply } = landing(w, sizes);
            const focus = jest.spyOn(reply, "focus");

            await w.setProps({ landOnId: 42 });
            await nextTick();
            await nextTick();

            expect(asked).toEqual([`set ${centred}`]);
            expect(w.emitted("jumped")).toHaveLength(1);
            expect(focus).toHaveBeenCalledWith({ preventScroll: true });
            expect(w.findAll("[data-reply-id='42']").length).toBe(1);
        });

        // The reply lands in the render that puts the landing's ring on, after the drawer read that
        // the reader was at the newest and before the row is put in place.
        test("is kept there by a reply arriving as the thread opens at it", async () => {
            const w = draw({ isChannel: false, root: null, replies: replies(20), landOnId: 42 });
            const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 600 };
            layOut(w, sizes);

            await w.setProps({ root: rootWith(20) });
            landing(w, sizes);
            await w.setProps({ replies: replies(21) });
            await nextTick();
            await nextTick();

            expect(sizes.scrollTop).toBe(centred);
            expect((w.get(".chat-panel-body").element as HTMLElement).style.overflowAnchor).toBe("none");
        });

        test("is held there as replies above and below settle, and the person's own scroll ends the hold", async () => {
            const w = draw({ isChannel: false, replies: replies(20) });
            await afterOpen();
            const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 600 };
            layOut(w, sizes);
            landing(w, sizes);
            const scroller = w.get(".chat-panel-body").element as HTMLElement;

            await w.setProps({ landOnId: 42 });
            await nextTick();
            await nextTick();
            scroller.dispatchEvent(new Event("scroll"));
            await settleAbove(w, sizes, 100);
            expect(sizes.scrollTop).toBe(centred + 100);
            sizes.scrollHeight += 100;
            await settleAbove(w, sizes, 0);
            expect(sizes.scrollTop).toBe(centred + 100);
            expect(scroller.style.overflowAnchor).toBe("none");

            sizes.scrollTop = centred + 60;
            scroller.dispatchEvent(new Event("scroll"));
            await settleAbove(w, sizes, 100);

            expect(sizes.scrollTop).toBe(centred + 60);
            expect(scroller.style.overflowAnchor).toBe("");
        });
    });
});

// A link's preview lands on a reply after it was drawn. On the newest reply it changes the tail's
// height, so the tail is told, as the conversation's feed tells its own; a preview on an older
// reply is not the tail's.
describe("a link's preview, as the drawer hands it to its tail", () => {
    test("the tail's state moves when the newest reply's preview lands, and not for an older one's", () => {
        const tails = jest.requireActual<typeof import("../../../../../src/Communication/Chat/ChatShell/composables/useFeedTail.partial")>("../../../../../src/Communication/Chat/ChatShell/composables/useFeedTail.partial");
        const handed: { drawn: () => unknown }[] = [];
        const real = tails.useFeedTail;
        const spy = jest.spyOn(tails, "useFeedTail").mockImplementation(options => {
            handed.push(options);
            return real(options);
        });
        try {
            const thread = replies(2);
            draw({ replies: thread });
            const tail = handed[handed.length - 1];
            const metadata = { v: 1, preview: { url: "https://www.sunvalley.church/", host: "www.sunvalley.church", site: null, title: "Sun Valley", description: null } };
            const before = JSON.stringify(tail.drawn());

            thread[0].metadata = metadata;
            expect(JSON.stringify(tail.drawn())).toBe(before);

            thread[1].metadata = metadata;
            expect(JSON.stringify(tail.drawn())).not.toBe(before);
        }
        finally {
            spy.mockRestore();
        }
    });
});

describe("the header", () => {
    test("titles the thread and names its conversation, labelled by its title", () => {
        const w = draw();

        expect(w.get("[data-testid='panel-title']").text()).toBe("Thread");
        expect(w.get("[data-testid='panel-subtitle']").text()).toBe(channelTitle);
        expect(w.get("[data-testid='panel-host']").attributes("aria-label")).toBe("Thread");
    });

    test("names a direct message's conversation by its title", () => {
        const w = draw({ conversationTitle: "Anna Reyes", isChannel: false, isDirectMessage: true });

        expect(w.get("[data-testid='panel-subtitle']").text()).toBe("Anna Reyes");
    });

    test("closes from its X on a wide block, with no back chevron", async () => {
        const w = draw();

        const close = w.get("[data-testid='panel-close']");
        expect(close.attributes("aria-label")).toBe("Close thread");
        expect(w.find("[data-testid='panel-back']").exists()).toBe(false);

        await close.trigger("click");
        expect(w.emitted("close")).toHaveLength(1);
    });
});

describe("the body", () => {
    // as the conversation's feed: the replies the tail glides stand in a clip that holds the
    // panel body's padding, so a glide never changes the scroll range or flashes a scrollbar
    test("stands in the panel body's clip, so its glide is paint only", () => {
        const w = draw();

        const clip = w.get(".chat-th-body").element.parentElement;
        expect(clip?.classList.contains("chat-panel-clip")).toBe(true);
        expect(clip?.parentElement?.classList.contains("chat-panel-body")).toBe(true);
    });

    test("draws the root, then the replies, in the channel's look", () => {
        const w = draw();

        const rows = w.findAllComponents(MessageRow);
        expect(rows.map(r => (r.props("message") as TimelineMessage | null)?.id)).toEqual([40, 41, 42, 43]);
        expect(rows.every(r => r.props("isChannel") === true)).toBe(true);
    });

    test.each([true, false])("thread times carry the date and split one author's run at midnight (channel: %s)", async isChannel => {
        jest.useFakeTimers({ now: new Date(2026, 10, 25, 23, 59, 59), doNotFake: ["queueMicrotask", "nextTick"] });
        try {
            const at = (year: number, day: number, hour: number, minute: number): string => new Date(year, 10, day, hour, minute).toISOString();
            const root = { ...rootWith(3), created_at: at(2025, 18, 15, 19) };
            const times = [at(2026, 18, 15, 19), at(2026, 24, 23, 59), at(2026, 25, 0, 1)];
            const w = draw({ root, replies: replies(3).map((row, i) => ({ ...row, created_at: times[i] })), isChannel, isDirectMessage: !isChannel });
            await nextTick();
            const rows = w.findAllComponents(MessageRow);
            expect(rows.map(row => row.props("position"))).toEqual(["single", "single", "single", "single"]);
            const labels = (): string[] => rows.map(row => plain(row.get(isChannel ? ".chat-cm-time" : ".chat-meta-time").text()));
            expect(labels()).toEqual(["Nov 18, 2025, 3:19 PM", "Nov 18, 3:19 PM", "Yesterday, 11:59 PM", "12:01 AM"]);
            expect(plain(rows[1].attributes("aria-label")!)).toContain("Nov 18, 3:19 PM");
            jest.advanceTimersByTime(1000);
            await nextTick();
            expect(labels().slice(-2)).toEqual(["Nov 24, 11:59 PM", "Yesterday, 12:01 AM"]);
            expect(plain(rows[3].attributes("aria-label")!)).toContain("Yesterday, 12:01 AM");
        }
        finally {
            jest.useRealTimers();
        }
    });

    test.each([false, true])("only the first channel reply in an older group shows a date line (phone: %s)", isPhone => {
        const oldReplies = replies(3).map((row, i) => ({ ...row, created_at: new Date(2001, 9, 13, 9, 41 + i).toISOString() }));
        const w = draw({ root: rootWith(3), replies: oldReplies, isPhone });
        const [, first, middle, last] = w.findAllComponents(MessageRow);
        expect(plain(first.get(".chat-cm-time").text())).toBe("Oct 13, 2001, 9:41 AM");
        expect(first.get(".chat-cm-author").classes()).toContain("is-dated");
        expect(last.props("position")).toBe("last");
        for (const [index, row] of [middle, last].entries()) {
            expect(row.find("[data-testid='message-head']").exists()).toBe(false);
            const time = row.get("[data-testid='gutter-time']");
            expect(plain(time.text())).toBe(`9:${42 + index}`);
            expect(time.attributes("aria-hidden")).toBe("true");
            expect(plain(row.attributes("aria-label")!)).toContain(`Oct 13, 2001, 9:${42 + index} AM`);
        }
    });

    test("an older bubble group keeps its dated time below the last reply", () => {
        const oldReplies = replies(2).map((row, i) => ({ ...row, created_at: new Date(2001, 9, 13, 9, 41 + i).toISOString() }));
        const w = draw({ root: rootWith(2), replies: oldReplies, isChannel: false, isDirectMessage: true });
        const [, first, last] = w.findAllComponents(MessageRow);
        expect(first.get(".chat-meta").attributes("hidden")).toBeDefined();
        expect(last.get(".chat-meta").attributes("hidden")).toBeUndefined();
        expect(plain(last.get(".chat-meta-time").text())).toBe("Oct 13, 2001, 9:42 AM");
    });

    test("draws no thread pill under the root and no reply label over a reply also sent", () => {
        const w = draw({ replies: [...replies(2), message(43, { parent_id: 40, shown_in_channel: true })] });

        expect(w.find("[data-testid='thread-summary']").exists()).toBe(false);
        expect(w.find("[data-testid='thread-reply-label']").exists()).toBe(false);
    });

    test("draws this root's replies still on their way after the stored ones, and no other root's", () => {
        const sending = { localId: "mine", channelId: "c1", body: "On my way", status: "sending", errorCode: null, parentId: 40, isShownInChannel: false };
        const elsewhere = { ...sending, localId: "elsewhere", parentId: 99 };
        const plainSend = { ...sending, localId: "conversation", parentId: null };
        const w = draw({ pending: [sending, elsewhere, plainSend] });

        const rows = w.findAllComponents(MessageRow);
        expect(rows.map(r => (r.props("pending") as { localId: string } | null)?.localId ?? null)).toEqual([null, null, null, null, "mine"]);
    });

    test("draws a direct message's thread in its look", () => {
        const w = draw({ conversationTitle: "Anna Reyes", isChannel: false, isDirectMessage: true });

        expect(w.findAllComponents(MessageRow).every(r => r.props("isChannel") === false)).toBe(true);
    });

    // The thread's messages are one Tab stop, as the conversation's are: the newest reply holds it
    // until another is focused, and Up and Down move along the root and every reply, the person's own too.
    test("its messages are one Tab stop, on the newest reply, and Up and Down move along them", async () => {
        draw({ replies: [...replies(2), message(43, { parent_id: 40, person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Lee" })] });
        await nextTick();
        const rowOf = (id: number): HTMLElement => document.querySelector<HTMLElement>(`[data-message-id='${id}']`) as HTMLElement;

        expect(document.querySelectorAll("[data-testid='message-row'][tabindex='0']").length).toBe(1);
        expect(rowOf(43).tabIndex).toBe(0);

        rowOf(40).focus();
        const down = new KeyboardEvent("keydown", { key: "ArrowDown", bubbles: true, cancelable: true });
        rowOf(40).dispatchEvent(down);
        expect(down.defaultPrevented).toBe(true);
        expect(document.activeElement).toBe(rowOf(41));
    });
});

// A reply the person sends is one row from the moment it is sent, as in the conversation: the row
// still sending and every copy of the reply share the send's key, and a reply this session sent
// never rises a second time when it is drawn afresh. What rises is what was sent here or heard live
// while the drawer was open; a reply a page or a reread brings is simply there.
describe("the person's own reply", () => {
    const sending = { localId: "k1", channelId: "c1", body: "On my way", status: "sending", errorCode: null, parentId: 40, isShownInChannel: false };
    const mine = (id: number, key: string): TimelineMessage => message(id, { parent_id: 40, person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Lee", client_key: key });

    test("a copy that arrives while its row is still out takes the row's place, in the same element", async () => {
        const w = draw({ replies: replies(1), pending: [sending] });
        await nextTick();
        const drawn = w.get("[data-testid='pending-row']").element;

        await w.setProps({ replies: [...replies(1), mine(50, "k1")] });

        expect(w.find("[data-testid='pending-row']").exists()).toBe(false);
        expect(w.get("[data-reply-id='50']").element).toBe(drawn);
    });

    test("moved between groups by another person's newer reply, it rises only once; another tab's reply rises", async () => {
        const recent = { created_at: new Date().toISOString() };
        const earlier = { ...mine(45, "k0"), ...recent };
        const motion = createMessageMotion();
        motion.sent("k0", place);
        const w = draw({ isChannel: false, replies: [earlier], pending: [] }, false, motion);
        await afterOpen();
        motion.sent("k1", place);
        await w.setProps({ pending: [sending] });
        await nextTick();
        expect(w.get("[data-testid='pending-row']").attributes("data-tail-played") ?? "").toContain("chat-tail-in");

        const ben51 = message(51, { parent_id: 40, ...recent });
        motion.arrived(ben51, place);
        await w.setProps({ replies: [earlier, ben51] });
        await nextTick();
        expect(w.get("[data-testid='pending-row']").attributes("data-tail-played") ?? "").not.toContain("chat-tail-in");

        const anotherTab = { ...mine(52, "another-tab"), ...recent };
        motion.arrived(anotherTab, place);
        await w.setProps({ replies: [earlier, { ...mine(50, "k1"), ...recent }, ben51, anotherTab], pending: [] });
        await nextTick();

        expect(w.get("[data-reply-id='50']").attributes("data-tail-played") ?? "").not.toContain("chat-tail-in");
        expect(w.get("[data-reply-id='51']").attributes("data-tail-played") ?? "").toContain("chat-tail-in");
        expect(w.get("[data-reply-id='52']").attributes("data-tail-played") ?? "").toContain("chat-tail-in");
    });

    test("a reply that settles while the thread is open shows Sent for 2.2 seconds, then the time alone; another tab's never does", async () => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        try {
            const row = { ...sending };
            const w = draw({ replies: replies(1), pending: [row], sentKeys: new Set(["k1"]) });
            await nextTick();

            // The confirmed reply goes in before the row comes out, naming the message it
            // became, as the send does it.
            await w.setProps({ replies: [...replies(1), mine(50, "k1"), mine(52, "another-tab")] });
            row.confirmedId = 50;
            await w.setProps({ pending: [] });
            await nextTick();

            const state = (id: number): string | null => {
                const found = w.find(`[data-reply-id='${id}'] [data-testid='message-state']`);
                return found.exists() ? found.text() : null;
            };
            expect(state(50)).toBe("Sent");
            expect(state(52)).toBeNull();

            jest.advanceTimersByTime(2199);
            await nextTick();
            expect(state(50)).toBe("Sent");

            jest.advanceTimersByTime(1);
            await nextTick();
            expect(state(50)).toBeNull();
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("a leader's own reply in a channel keeps one Leader pill from sending to stored, whatever its copy says", async () => {
        const w = draw({ replies: replies(1), pending: [sending], isPersonLeader: true });
        await nextTick();
        const pill = w.get("[data-testid='pending-row'] [data-testid='leader-pill']").element;

        await w.setProps({ replies: [...replies(1), { ...mine(50, "k1"), sender_is_leader: false }] });

        expect(w.get("[data-reply-id='50'] [data-testid='leader-pill']").element).toBe(pill);
    });
});

describe("the divider", () => {
    test.each([[3, "3 replies"], [1, "1 reply"]])("counts %i replies as %s", (count, words) => {
        const w = draw({ root: rootWith(count), replies: replies(count) });

        expect(plain(w.get("[data-testid='thread-divider']").text())).toBe(words);
    });

    test("counts every reply of the thread, not only the ones loaded", () => {
        const w = draw({ root: rootWith(50), replies: replies(3) });

        expect(plain(w.get("[data-testid='thread-divider']").text())).toBe("50 replies");
    });

    test.each([[99, "99 replies"], [100, "99+ replies"], [120, "99+ replies"]])("counts %i replies as %s, as the thread pill does", (count, words) => {
        const w = draw({ root: rootWith(count), replies: replies(3) });

        expect(plain(w.get("[data-testid='thread-divider']").text())).toBe(words);
    });

    test("invites the first reply when there is none", () => {
        const w = draw({ root: rootWith(0), replies: [] });

        expect(plain(w.get("[data-testid='thread-divider']").text())).toBe("No replies yet. Start the thread below.");
    });
});

describe("the Follow toggle", () => {
    test("reads Follow and asks to follow", async () => {
        const w = draw({ isFollowing: false });

        const toggle = w.get("[data-testid='thread-follow']");
        expect(plain(toggle.text())).toBe("Follow");
        expect(toggle.attributes("aria-pressed")).toBe("false");

        await toggle.trigger("click");
        expect(w.emitted("follow")).toEqual([[true]]);
    });

    test("reads Following and asks to stop", async () => {
        const w = draw({ isFollowing: true });

        const toggle = w.get("[data-testid='thread-follow']");
        expect(plain(toggle.text())).toBe("Following");
        expect(toggle.attributes("aria-pressed")).toBe("true");

        await toggle.trigger("click");
        expect(w.emitted("follow")).toEqual([[false]]);
    });

    test.each([
        [false, null, "Follow to be notified about every reply."],
        [true, null, "You're notified about every reply."],
        [false, "all", "Follow to be notified about every reply."],
        [true, "all", "You're notified about every reply."],
        [false, "mentions", "Follow to be notified about every reply."],
        [true, "mentions", "You're notified about every reply."],
        [false, "silent", "Notifications off for this channel."],
        [true, "silent", "Notifications off for this channel."]
    ])("following %s in a conversation heard at %s, is described by what following means there, and shows it as its tooltip on hover", async (isFollowing, notifyMode, words) => {
        jest.useFakeTimers();
        try {
            const w = draw({ isFollowing, notifyMode });
            const toggle = w.get("[data-testid='thread-follow']");

            expect(document.getElementById(toggle.attributes("aria-describedby") ?? "")?.textContent?.trim()).toBe(words);
            // The sentence is the button's description, never its name.
            expect(plain(toggle.text())).toBe(isFollowing ? "Following" : "Follow");

            await toggle.trigger("mouseenter");
            jest.advanceTimersByTime(600);
            await nextTick();

            expect(document.querySelector("[role='tooltip']")?.textContent?.trim()).toBe(words);

            await toggle.trigger("mouseleave");
            expect(document.querySelector("[role='tooltip']")).toBeNull();
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("calls a direct message or group a conversation where it says its notifications are off", () => {
        const w = draw({ isFollowing: true, notifyMode: "silent", isChannel: false, isDirectMessage: true });

        const toggle = w.get("[data-testid='thread-follow']");
        expect(plain(document.getElementById(toggle.attributes("aria-describedby") ?? "")?.textContent)).toBe("Notifications off for this conversation.");
    });

    test("still follows and stops in a conversation at Off, and says so again once its notifications are back on", async () => {
        const w = draw({ isFollowing: false, notifyMode: "silent" });
        const toggle = w.get("[data-testid='thread-follow']");
        const described = (): string => plain(document.getElementById(toggle.attributes("aria-describedby") ?? "")?.textContent);

        await toggle.trigger("click");
        await w.setProps({ isFollowing: true });
        await toggle.trigger("click");

        expect(w.emitted("follow")).toEqual([[true], [false]]);
        expect(described()).toBe("Notifications off for this channel.");

        await w.setProps({ notifyMode: "mentions" });

        expect(described()).toBe("You're notified about every reply.");
    });

    test("is not offered while the thread's first page is on its way, since whether the reader follows is not known yet", () => {
        const w = draw({ root: null, replies: [], isLoading: true, isFollowing: false });

        expect(w.find("[data-testid='thread-follow']").exists()).toBe(false);
    });

    test("is offered once the first page has answered", async () => {
        const w = draw({ root: null, replies: [], isLoading: true });
        await w.setProps({ root: rootWith(3), replies: replies(3), isLoading: false, isFollowing: true });

        expect(plain(w.get("[data-testid='thread-follow']").text())).toBe("Following");
    });

    test("is one toggle however often the thread loads again, in the production runtime the block ships with", async () => {
        // The built block keeps template comments and runs Vue's production runtime, which keeps
        // no element for a comment it patches in place; the test renderer runs the development
        // runtime, which does. So this mounts the drawer in a module registry of its own, with
        // Vue's production build, where a comment in the header's slot once broke the next reload.
        const previousEnvironment = process.env.NODE_ENV;
        process.env.NODE_ENV = "production";
        let production!: { mount: typeof mount, nextTick: typeof nextTick, drawer: typeof ThreadDrawer };
        jest.isolateModules(() => {
            production = {
                mount: jest.requireActual("@vue/test-utils").mount,
                nextTick: jest.requireActual("vue").nextTick,
                drawer: jest.requireActual("../../../../../src/Communication/Chat/ChatShell/components/threadDrawer.partial.obs").default
            };
        });
        process.env.NODE_ENV = previousEnvironment;

        // The production runtime logs a render that threw rather than rethrowing it.
        const logged = jest.spyOn(console, "error");
        const w = production.mount(production.drawer, {
            props: { root: null, replies: [], isLoading: true, personAliasGuid: me, loadOlder: (): Promise<void> => new Promise(() => undefined) },
            attachTo: document.body
        });
        wrapper = w;

        for (let load = 0; load < 3; load++) {
            await w.setProps({ root: rootWith(3), replies: replies(3), isLoading: false, isFollowing: false });
            // The answer redrawn in place, as a follow change does, before the thread loads again.
            await w.setProps({ isFollowing: true });
            await production.nextTick();
            await w.setProps({ isLoading: true });
        }
        await w.setProps({ isLoading: false });

        const loggedErrors = logged.mock.calls.length;
        logged.mockRestore();
        expect(loggedErrors).toBe(0);
        expect(document.querySelectorAll("[data-testid='thread-follow']")).toHaveLength(1);
    });

    // While the whole chat's state shows, a first page it explains waits quietly, with no Try again.
    test("a first page the connection failed says it will load when chat is back, quietly", async () => {
        const w = draw({ root: null, replies: [], isLoading: false, error: { code: "rpc.transport", severity: "failed" } }, false, undefined, providedSession({ connection: "offline" }));

        expect(plain(w.get("[data-testid='thread-error']").text())).toBe("This will load when chat is back online.");
        expect(w.get("[data-testid='thread-error']").attributes("data-kind")).toBe("info");
    });

    test("is not offered after the first page failed, since whether the reader follows is still not known", async () => {
        const w = draw({ root: null, replies: [], isLoading: true });
        await w.setProps({ isLoading: false, error: { code: "net.offline", severity: "degraded", text: null } });

        expect(w.find("[data-testid='thread-error']").exists()).toBe(true);
        expect(w.find("[data-testid='thread-follow']").exists()).toBe(false);
    });

    test("stays offered after a page of older replies failed, with that failure said", async () => {
        const w = draw({ root: rootWith(3), replies: replies(3), isLoading: false, isFollowing: true });
        await w.setProps({ olderError: { code: "net.offline", severity: "degraded", text: null } });

        expect(w.find("[data-testid='thread-error']").exists()).toBe(true);
        expect(plain(w.get("[data-testid='thread-follow']").text())).toBe("Following");
    });

    test("a refused change shows its sentence and Try again under the header, said at once, and Try again asks it again with focus on the toggle", async () => {
        const w = draw({ root: rootWith(3), replies: replies(3), isLoading: false, isFollowing: true, followError: { rootId: 40, isFollowing: false, failure: { alone: "You're offline. Try again when you're back.", besideRetry: "You're offline.", canRetry: true } } });
        await nextTick();

        const error = w.get("[data-testid='thread-follow-error']");
        expect(plain(error.text())).toBe("You're offline. Try again");
        // said at once through the announcer, the one home of what is said
        expect(document.querySelector("[data-testid='announcer-assertive']")?.textContent).toBe("You're offline.");

        await error.get("[data-testid='note-retry']").trigger("click");

        expect(w.emitted("follow")).toEqual([[false]]);
        expect(document.activeElement).toBe(w.get("[data-testid='thread-follow']").element);
    });

    // A failed reread keeps the replies held, so only the note says some may be missing: over the
    // box, where it shows however far up the thread is scrolled.
    test("a reread that failed is said over the box at once, with Try again, and focus goes to the newest reply", async () => {
        const w = draw({ root: rootWith(3), replies: replies(3), isLoading: false });
        await w.setProps({ refreshError: { code: "rpc.timeout", severity: "failed", text: null } });

        const note = w.get("[data-testid='thread-refresh-error']");
        expect(plain(note.text())).toBe("Couldn't load new replies. Try again");
        expect(document.querySelector("[data-testid='announcer-assertive']")?.textContent).toBe("Couldn't load new replies.");
        expect(w.findAll("[data-reply-id]")).toHaveLength(3);

        await note.get("[data-testid='note-retry']").trigger("click");
        expect(w.emitted("refresh")).toHaveLength(1);
        expect(document.activeElement).toBe(w.findAll("[data-reply-id]")[2].element);
    });

    test("a reread refused for good says why with no Try again, and one the connection state explains says nothing", async () => {
        const refused = draw({ root: rootWith(3), replies: replies(3), isLoading: false, refreshError: { code: "authz.not_readable", severity: "permission", text: null } });
        expect(refused.get("[data-testid='thread-refresh-error']").text()).not.toBe("");
        expect(refused.find("[data-testid='thread-refresh-error'] [data-testid='note-retry']").exists()).toBe(false);
        refused.unmount();

        const held = draw({ root: rootWith(3), replies: replies(3), isLoading: false, refreshError: { code: "rpc.transport", severity: "failed" } }, false, undefined, providedSession({ connection: "offline" }));
        expect(held.find("[data-testid='thread-refresh-error']").exists()).toBe(false);
    });

    // The whole chat's state was announced as it showed, and it explains a change the connection
    // may have failed, so nothing more is said beside it, as the note under the header is held.
    test("a change the connection state explains is not said aloud beside the strip", async () => {
        const transport = { code: "rpc.transport", severity: "failed" as const };
        const failure = { alone: "Chat is having trouble right now. Try again in a moment.", besideRetry: "Chat is having trouble right now.", canRetry: true, connectionError: transport };
        draw({ root: rootWith(3), replies: replies(3), isLoading: false, isFollowing: true, followError: { rootId: 40, isFollowing: false, failure } }, false, undefined, providedSession({ connection: "offline" }));
        await nextTick();

        expect(document.querySelector("[data-testid='announcer-assertive']")?.textContent ?? "").toBe("");
    });

    test("a refusal another try cannot pass shows its sentence under the header with no Try again", async () => {
        const w = draw({ root: rootWith(3), replies: replies(3), isLoading: false, isFollowing: true, followError: { rootId: 40, isFollowing: false, failure: { alone: "You're no longer in this channel.", besideRetry: "You're no longer in this channel.", canRetry: false } } });
        await nextTick();

        const error = w.get("[data-testid='thread-follow-error']");
        expect(plain(error.text())).toBe("You're no longer in this channel.");
        expect(error.find("[data-testid='note-retry']").exists()).toBe(false);
    });

    test("shows no refusal while there is none", () => {
        const w = draw({ root: rootWith(3), replies: replies(3), isLoading: false, isFollowing: true });

        expect(w.find("[data-testid='thread-follow-error']").exists()).toBe(false);
    });

    // Following shows as the bell itself; only unfollowing says what it means, as a notify mode does.
    test("toasts only an unfollow, in the design's words", () => {
        expect(unfollowNotice.text).toBe("You won't be notified about new replies");
    });
});

describe("the reply composer", () => {
    // The drawer's owner fills the foot with the same Composer it fills the conversation's, so the
    // drawer passes nothing of a composer's along and says nothing of what it sends.
    test("is what the drawer's composer slot holds, the drawer declaring none of a composer's props or events", () => {
        wrapper = mount(ThreadDrawer, inSession({
            global: { provide: { [messageMotionKey as symbol]: createMessageMotion() } },
            props: { root: rootWith(3), replies: replies(3), personAliasGuid: me, loadOlder: (): Promise<void> => new Promise(() => undefined) },
            slots: { composer: () => h("div", { "data-testid": "slotted-composer" }) },
            attachTo: document.body
        }));
        const drawer = ThreadDrawer as unknown as { props: Record<string, unknown>, emits: string[] };
        const forwardedProps = ["isLocked", "lockedReason", "maxLength", "draft", "tray", "quote", "isQuoteOwn", "emojiSource", "mentionSource", "lastFailure", "busyPerson"];
        const forwardedEvents = ["send", "cancelQuote", "draftText", "draftAlsoSent", "draftMention", "editLast", "emojiPickerOpen", "emojiChosen", "mentionQuery", "composerFocus", "composerBlur", "overLimit"];

        expect(wrapper.find("[data-testid='panel-host'] [data-testid='slotted-composer']").exists()).toBe(true);
        expect(wrapper.findComponent(Composer).exists()).toBe(false);
        expect(Object.keys(drawer.props).filter(name => forwardedProps.includes(name))).toEqual([]);
        expect(drawer.emits.filter(name => forwardedEvents.includes(name))).toEqual([]);
    });

    test("asks for a reply in the thread", () => {
        const w = draw();

        expect(w.get("[data-testid='composer-input']").attributes("data-placeholder")).toBe("Reply in thread");
    });

    test("offers to send the reply to the channel too, by the channel's name", () => {
        const w = draw();

        expect(plain(w.get("[data-testid='composer-also']").text())).toBe(`Also send to ${channelTitle}`);
        expect(w.find("[data-testid='composer-hint']").exists()).toBe(false);
    });

    test("offers to send the reply to a direct message as the conversation", () => {
        const w = draw({ conversationTitle: "Anna Reyes", isChannel: false, isDirectMessage: true });

        expect(plain(w.get("[data-testid='composer-also']").text())).toBe("Also send to the conversation");
    });

    // A reply notifies the other person of a direct message no more than a message does, and on a
    // phone the drawer covers the conversation's own composer, so the reply box says it too.
    test("in a thread of a two-person direct message, says the other person is Busy over the reply box, as the conversation's composer does", () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        const busyPerson = { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null };
        store.store.told([told(anna, busyNow(null), "Anna")]);

        const w = draw({ conversationTitle: "Anna Reyes", isChannel: false, isDirectMessage: true }, false, createMessageMotion(), store.provide, { busyPerson });

        expect(w.findComponent(Composer).props("busyPerson")).toEqual(busyPerson);
        const note = w.get("[data-testid='composer-busy-note']");
        expect(note.element.closest(".chat-composer")).toBe(w.findComponent(Composer).element);
        const id = w.get("[data-testid='composer-input']").attributes("aria-describedby");
        expect(plain(document.getElementById(id ?? "")?.textContent)).toBe("Anna is busy and won't be notified.");
    });

    test("in a channel's thread, says nothing of anyone's status over the reply box", () => {
        const store = createStatusStore({ isSeeded: false, clock: "page" });
        store.store.told([told(anna, busyNow(null), "Anna")]);

        const w = draw({}, false, createMessageMotion(), store.provide);

        expect(w.findComponent(Composer).props("busyPerson")).toBeNull();
        expect(w.find("[data-testid='composer-busy-note']").exists()).toBe(false);
    });
});

// Someone typing a reply in this thread is drawn as the thread's newest row, as the conversation
// draws its own, and kept in view the way a new reply is: followed by a reader at the bottom, and
// out of sight below one scrolled up, who is not moved.
describe("the marks the tail reads", () => {
    test("a group's face and name line carry its first reply's key, and every reply its box and time line", () => {
        const w = draw({ isChannel: false, replies: [...replies(2), message(43, { parent_id: 40 })] });
        const rows = w.findAll("[data-reply-id]").map(row => row.element as HTMLElement);
        const keys = rows.map(row => row.dataset.rowKey);

        expect(rows[0].querySelector("[data-tail^='name:']")?.getAttribute("data-tail")).toBe(`name:${keys[0]}`);
        expect(rows[1].querySelector("[data-tail^='face:']")?.getAttribute("data-tail")).toBe(`face:${keys[0]}`);
        expect(rows[0].querySelector("[data-tail^='face:']")).toBeNull();
        expect(rows[2].querySelector("[data-tail^='face:']")?.getAttribute("data-tail")).toBe(`face:${keys[2]}`);
        expect(rows.every(row => row.querySelectorAll("[data-tail='box']").length === 1 && row.querySelectorAll("[data-tail='meta']").length === 1)).toBe(true);
    });
});

describe("someone typing a reply", () => {
    const annaTyping: Typing = { typists: [{ alias: anna, person: { person_alias_guid: anna, nick_name: "Anna", last_name: "Reyes", avatar_url: null } }], names: "Anna", sentence: "Anna is typing…" };

    test("is the thread's newest row, after the last reply, in a group with its name line", () => {
        const w = draw({ isChannel: false, typing: annaTyping });
        const bubble = w.get("[data-testid='typing-bubble']").element;
        const rows = w.findAll("[data-reply-id]").map(row => row.element);

        expect(rows.every(row => (row.compareDocumentPosition(bubble) & Node.DOCUMENT_POSITION_FOLLOWING) !== 0)).toBe(true);
        // its layout is its own, so no group rule of the drawer's can turn its grid into another box
        expect(bubble.classList.contains("chat-grp")).toBe(false);
        expect(w.get("[data-testid='typing-names']").text()).toBe("Anna");
    });

    // As in the conversation, a reply of hers newest makes the bubble her run's next row.
    test("after the typist's own newest reply it is her run's next row, the face moving to it", () => {
        jest.useFakeTimers({ now: new Date(2026, 9, 13, 9, 44), doNotFake: ["queueMicrotask", "nextTick"] });
        try {
            const hers = message(44, { parent_id: 40 });
            const w = draw({ isChannel: false, replies: [...replies(3), hers], typing: annaTyping });
            const row = w.get("[data-reply-id='44']");

            expect(w.findComponent(TypingBubble).props("isInRun")).toBe(true);
            expect(w.find("[data-testid='typing-names']").exists()).toBe(false);
            expect(row.find("[data-testid='sender-avatar']").exists()).toBe(false);
            expect(row.find("[data-testid='message-meta']:not([hidden])").exists()).toBe(true);
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("in her run it is a group of its own once her run's five minutes are over", async () => {
        jest.useFakeTimers({ now: new Date(2026, 9, 13, 9, 44), doNotFake: ["queueMicrotask", "nextTick"] });
        try {
            const w = draw({ isChannel: false, replies: [...replies(3), message(44, { parent_id: 40 })], typing: annaTyping });
            expect(w.findComponent(TypingBubble).props("isInRun")).toBe(true);

            jest.advanceTimersByTime(5 * 60 * 1000 + 1);
            await nextTick();
            expect(w.findComponent(TypingBubble).props("isInRun")).toBe(false);
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("after someone else's reply it is a group of its own", () => {
        jest.useFakeTimers({ now: new Date(2026, 9, 13, 9, 44), doNotFake: ["queueMicrotask", "nextTick"] });
        try {
            const w = draw({ isChannel: false, typing: annaTyping });

            expect(w.findComponent(TypingBubble).props("isInRun")).toBe(false);
        }
        finally {
            jest.useRealTimers();
        }
    });

    test("is not drawn before the thread's first page is there", async () => {
        const w = draw({ isChannel: false, root: null, replies: [], isLoading: true, typing: annaTyping });
        expect(w.find("[data-testid='typing-bubble']").exists()).toBe(false);

        await w.setProps({ root: rootWith(3), replies: replies(3), isLoading: false });
        expect(w.find("[data-testid='typing-bubble']").exists()).toBe(true);
    });

    test("in a direct message it has no name line, and with no one typing it is not drawn", async () => {
        const w = draw({ isChannel: false, isDirectMessage: true, typing: annaTyping });
        expect(w.findComponent(TypingBubble).props("isGroup")).toBe(false);
        expect(w.find("[data-testid='typing-names']").exists()).toBe(false);

        await w.setProps({ typing: null });
        expect(w.find("[data-testid='typing-bubble']").exists()).toBe(false);
    });

    test("is given no replies, only who types and where it stands", () => {
        const w = draw({ isChannel: false, typing: annaTyping });

        expect(Object.keys(w.findComponent(TypingBubble).props()).sort()).toEqual(["groupKey", "isGroup", "isInRun", "typing"]);
    });

    test("the reply composer is the same with someone typing as without, and is given no typing", async () => {
        const w = draw({ isChannel: false });
        await nextTick();
        const alone = w.get("[data-testid='composer-input']").element.closest(".chat-composer")?.outerHTML;

        await w.setProps({ typing: annaTyping });

        expect(w.findComponent(Composer).props()).not.toHaveProperty("typingLine");
        expect(w.get("[data-testid='composer-input']").element.closest(".chat-composer")?.outerHTML).toBe(alone);
    });

    test("a reader at the bottom follows it into view", async () => {
        const w = draw({ isChannel: false });
        await nextTick();
        await nextTick();
        const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 600 };
        layOut(w, sizes);

        await w.setProps({ typing: annaTyping });
        sizes.scrollHeight = 1065;
        await nextTick();
        await nextTick();

        expect(sizes.scrollTop).toBe(665);
    });

    test("a reader scrolled up is not moved", async () => {
        const w = draw({ isChannel: false });
        await nextTick();
        await nextTick();
        const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 600 };
        layOut(w, sizes);
        // the reader scrolls up from the newest reply, the browser telling the drawer along the way
        const scroller = w.get(".chat-panel-body").element;
        scroller.dispatchEvent(new Event("scroll"));
        sizes.scrollTop = 200;
        scroller.dispatchEvent(new Event("scroll"));

        await w.setProps({ typing: annaTyping });
        sizes.scrollHeight = 1065;
        await nextTick();
        await nextTick();

        expect(sizes.scrollTop).toBe(200);
    });
});

describe("the reply composer's @ picker", () => {
    test("opens on @ from the drawer's mention source, tells the drawer's owner the query, and takes Enter for the chip", async () => {
        const mentionSource = { canMention: true, people: [{ person_alias_guid: ben, nick_name: "Ben", last_name: "Okafor" }], isAllOffered: false };
        const w = draw({}, false, createMessageMotion(), {}, { mentionSource });

        const editor = w.get("[data-testid='composer-input']").element;
        typeText(editor, "Thanks @be");
        await nextTick();
        await nextTick();

        expect(document.querySelector("[data-testid='mention-picker']")).not.toBeNull();
        expect(w.findComponent(Composer).emitted("mentionQuery")?.slice(-1)).toEqual([["be"]]);

        await w.get("[data-testid='composer-input']").trigger("keydown", { key: "Enter" });
        await nextTick();

        expect(w.findComponent(Composer).emitted("send")).toBeUndefined();
        expect(editor.querySelectorAll("[data-testid='editor-chip']")).toHaveLength(1);
        expect(document.querySelector("[data-testid='mention-picker']")).toBeNull();
    });

    test("tells the drawer's owner when the reply composer takes focus, so the picker's people are fetched before the @", () => {
        const w = draw({}, false, createMessageMotion(), {}, { mentionSource: { canMention: true, people: [], isAllOffered: false } });

        (w.get("[data-testid='composer-input']").element as HTMLElement).focus();

        expect(w.findComponent(Composer).emitted("focus")).toHaveLength(1);
    });
});

describe("Escape", () => {
    test("closes a thread opened from the conversation", async () => {
        const w = draw();

        await w.get("[data-testid='panel-host']").trigger("keydown", { key: "Escape" });

        expect(w.emitted("close")).toHaveLength(1);
        expect(w.emitted("back")).toBeUndefined();
    });

    test("returns to the threads list a thread was opened from, as its back chevron does", async () => {
        const w = draw({ isFromList: true });

        const back = w.get("[data-testid='panel-back']");
        expect(back.attributes("aria-label")).toBe("Back to Threads");

        await w.get("[data-testid='panel-host']").trigger("keydown", { key: "Escape" });
        expect(w.emitted("back")).toHaveLength(1);
        expect(w.emitted("close")).toBeUndefined();

        await back.trigger("click");
        expect(w.emitted("back")).toHaveLength(2);
    });
});

// The person's own reply is edited in place in the drawer like any message: Up in the empty reply
// box asks for the newest of their replies, and the reply open in the editor draws it with any
// refusal under it, asking the block to save or cancel as a conversation's row does.
describe("editing the person's own reply", () => {
    const ownReply = (): TimelineMessage => message(44, { parent_id: 40, person_alias_guid: me, sender_nick_name: "Jordan", sender_last_name: "Ellis", body: "Count me in" });

    test("Up in the empty reply box asks to edit the newest reply", async () => {
        const w = draw();

        await w.get("[data-testid='composer-input']").trigger("keydown", { key: "ArrowUp" });

        expect(w.findComponent(Composer).emitted("editLast")).toHaveLength(1);
    });

    test("the reply open in the editor is drawn in place, with the refusal it met", async () => {
        const w = draw({
            replies: [...replies(2), ownReply()],
            editingId: 44,
            editError: { code: "rpc.not_editable", severity: "failed", text: "This message can't be edited." }
        });
        await nextTick();

        expect(w.findAll("[data-testid='message-editor']")).toHaveLength(1);
        expect(w.get("[data-testid='edit-error']").text()).toBe("This message can't be edited.");

        await w.get("[data-testid='edit-cancel']").trigger("click");

        expect(w.emitted("messageAction")).toEqual([[expect.objectContaining({ kind: "cancelEdit" })]]);
    });
});

// The root is drawn on its own, outside the replies' groups, and can be a block post: a press on
// its button must still reach the drawer's owner, or the button stays busy and nothing is run.
describe("a block post as the root", () => {
    test("a press on its button reaches the drawer's owner as the message's server action", async () => {
        const card = message(40, {
            message_type: "system",
            body: "Count me in",
            reply_count: 1,
            blocks: [{
                type: "buttons",
                fallback: { type: "text", text: "Count me in" },
                buttons: [{ id: "join", label: "Count me in", call: "chat_action_join" }]
            }]
        });
        const drawer = draw({ root: card, replies: replies(1) });
        await nextTick();

        await drawer.get("[data-testid='block-button']").trigger("click");

        const asked = drawer.emitted("messageAction") as [{ kind: string, message: TimelineMessage, action: { id: string, call: string } }][] | undefined;
        expect(asked?.length).toBe(1);
        expect(asked?.[0][0].kind).toBe("server");
        expect(asked?.[0][0].message.id).toBe(40);
        expect(asked?.[0][0].action).toMatchObject({ id: "join", call: "chat_action_join" });
    });
});

// The root's bar and menu are the conversation's: the person's own root offers Edit, as their own
// row does there, and someone else's does not. Whether a message is the person's is the server's
// is_own, which also covers a root sent under another of their aliases.
describe("the root's menu", () => {
    /** Rests the pointer on the root until its bar shows. */
    async function hoverRoot(w: VueWrapper): Promise<void> {
        await w.get("[data-hot-id='40']").trigger("pointerover");
        await new Promise(resolve => setTimeout(resolve, 170));
        await nextTick();
    }

    /** Opens the root's More menu and reads its item labels, key hints left out. */
    async function rootMenu(w: VueWrapper): Promise<string[]> {
        await hoverRoot(w);
        (w.get("[data-testid='action-bar'] button[aria-label='More actions']").element as HTMLElement).click();
        await nextTick();
        await nextTick();

        return Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).map(item => {
            const copy = item.cloneNode(true) as HTMLElement;
            copy.querySelectorAll("kbd").forEach(kbd => kbd.remove());
            return (copy.textContent ?? "").trim();
        });
    }

    test("offers Edit on the person's own root", async () => {
        const ownRoot = message(40, { person_alias_guid: "a0000009-0000-4000-8000-000000000000", is_own: true, sender_nick_name: "Jordan", sender_last_name: "Ellis", reply_count: 3 });
        const w = draw({ root: ownRoot });
        await nextTick();

        expect(await rootMenu(w)).toContain("Edit message");
    });

    test("leaves Edit off someone else's root", async () => {
        const w = draw({ root: { ...rootWith(3), is_own: false } });
        await nextTick();

        const items = await rootMenu(w);
        expect(items).toContain("Copy text");
        expect(items).not.toContain("Edit message");
    });

    test("its Quote asks the drawer's owner to quote the root, as a conversation row's does", async () => {
        const root = rootWith(3);
        const w = draw({ root });
        await nextTick();
        await hoverRoot(w);

        (w.get("[data-testid='action-bar'] button[aria-label='Quote']").element as HTMLElement).click();
        await nextTick();

        expect(w.emitted("messageAction")).toEqual([[{ kind: "quote", message: root }]]);
    });

    test("its Copy text asks the drawer's owner to copy the root, as a conversation row's does", async () => {
        const root = rootWith(3);
        const w = draw({ root });
        await nextTick();
        await rootMenu(w);

        const copy = Array.from(document.querySelectorAll<HTMLElement>("[role='menu'] [role='menuitem']")).find(item => (item.textContent ?? "").includes("Copy text"));
        copy?.click();
        await nextTick();

        expect(w.emitted("messageAction")).toEqual([[{ kind: "copy", message: root }]]);
    });
});

// A thread waterfalls in when it opens: the root, the replies line and each run of replies rise
// one after another as the first page is drawn. A reply that arrives later rises on its own, as
// in the conversation, and the opening does not play again.
describe("the thread's entrance", () => {
    function entered(w: VueWrapper): { isEntering: boolean, order: string[] } {
        return {
            isEntering: w.get(".chat-panel-body").classes().includes("is-entering"),
            // the place the panel's cascade gives each row, the one the sheet spaces them by
            order: w.findAll(".chat-enter").map(e => (e.element as HTMLElement).style.getPropertyValue("--chat-enter-at"))
        };
    }

    test("the root, the replies line and the replies rise in, in order, as the first page is drawn", async () => {
        const w = draw({ root: null, replies: [], isLoading: true });
        expect(entered(w).isEntering).toBe(false);

        const mixed = [...replies(1), message(42, { parent_id: 40 }), ...replies(1).map(r => ({ ...r, id: 43 }))];
        await w.setProps({ root: rootWith(3), replies: mixed, isLoading: false });

        const drawn = entered(w);
        expect(drawn.isEntering).toBe(true);
        expect(drawn.order).toEqual(["0", "1", "2", "3", "4"]);
        expect(w.get("[data-testid='thread-divider']").classes()).toContain("chat-enter");
    });

    test("no row carries an entrance index of its own, which no rule reads; the panel gives each its place", async () => {
        const w = draw({ root: rootWith(1), replies: replies(1) });
        await nextTick();

        expect(w.findAll(".chat-enter").map(e => (e.element as HTMLElement).style.getPropertyValue("--chat-enter-i")).filter(value => value !== "")).toEqual([]);
    });

    test("a reply that arrives after the thread opened does not rise in, and the rest go on rising", async () => {
        const w = draw({ root: rootWith(1), replies: replies(1).map(r => ({ ...r, person_alias_guid: anna, sender_nick_name: "Anna", sender_last_name: "Reyes" })) });
        expect(entered(w).isEntering).toBe(true);

        const before = w.findAll(".chat-enter").length;
        await w.setProps({ replies: [...replies(1).map(r => ({ ...r, person_alias_guid: anna, sender_nick_name: "Anna", sender_last_name: "Reyes" })), message(60, { parent_id: 40, person_alias_guid: ben, sender_nick_name: "Ben", sender_last_name: "Okafor" })] });
        expect(entered(w).isEntering).toBe(true);
        const settledRows = w.findAll(".chat-enter").filter(e => e.attributes("data-chat-settled") !== undefined);
        expect(settledRows.length).toBe(w.findAll(".chat-enter").length - before);
        expect(settledRows.length).toBeGreaterThan(0);
    });
});

// The thread keeps one action bar, as the conversation's feed does: it shows once the pointer
// rests on a message and then moves from message to message at once.
describe("the thread's action bar", () => {
    test("is one bar, which moves to the next message the pointer reaches once it shows", async () => {
        jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        try {
            const w = draw();
            await nextTick();

            await w.get("[data-hot-id='41']").trigger("pointerover");
            jest.advanceTimersByTime(149);
            await nextTick();
            expect(w.findAll("[data-testid='action-bar']")).toHaveLength(0);

            jest.advanceTimersByTime(1);
            await nextTick();
            await nextTick();
            expect(w.get("[data-hot-id='41']").find("[data-testid='action-bar']").exists()).toBe(true);

            await w.get("[data-hot-id='42']").trigger("pointerover");
            await nextTick();
            expect(w.findAll("[data-testid='action-bar']")).toHaveLength(1);
            expect(w.get("[data-hot-id='42']").find("[data-testid='action-bar']").exists()).toBe(true);
        }
        finally {
            jest.useRealTimers();
        }
    });

    describe("once shown", () => {
        beforeEach(() => {
            jest.useFakeTimers({ doNotFake: ["queueMicrotask", "nextTick"] });
        });

        afterEach(() => {
            jest.useRealTimers();
        });

        async function settle(): Promise<void> {
            await nextTick();
            await nextTick();
        }

        async function wait(ms: number): Promise<void> {
            jest.advanceTimersByTime(ms);
            await settle();
        }

        /** The reply the one bar is drawn on, or null with none drawn. */
        function barOn(w: VueWrapper): number | null {
            const drawn = w.findAll("[data-testid='action-bar']");
            expect(drawn.length).toBeLessThanOrEqual(1);
            const row = drawn[0]?.element.closest<HTMLElement>("[data-hot-id]");
            return row ? Number(row.dataset.hotId) : null;
        }

        async function showOn(w: VueWrapper, id: number): Promise<void> {
            await w.get(`[data-hot-id='${id}']`).trigger("pointerover");
            await wait(150);
        }

        // A drawer opened on another thread is a fresh drawer, and its first bar enters as any other.
        test("the first bar in a drawer just opened plays its entrance", async () => {
            const w = draw({}, true);
            await settle();

            await showOn(w, 41);

            expect(barOn(w)).toBe(41);
            // The message box around the bar plays the entrance.
            expect(w.get("[data-testid='message-box']").classes()).toContain("chat-tools-enter-active");
        });

        test("hides 220ms after the pointer leaves the thread, and a pointer back inside that keeps it", async () => {
            const w = draw();
            await settle();
            await showOn(w, 41);
            const body = w.get(".chat-th-body");

            await body.trigger("pointerleave");
            await wait(150);
            await w.get("[data-hot-id='42']").trigger("pointerover");
            await wait(1000);
            expect(barOn(w)).toBe(42);

            await body.trigger("pointerleave");
            await wait(219);
            expect(barOn(w)).toBe(42);
            await wait(1);
            expect(barOn(w)).toBeNull();
        });

        test("the keyboard bar leaves when its reply scrolls past the drawer viewport", async () => {
            const w = draw();
            await settle();
            const sizes = { scrollHeight: 1000, clientHeight: 400, scrollTop: 0 };
            layOut(w, sizes);
            const body = w.get(".chat-th-body").element;
            Object.defineProperty(body, "clientHeight", { value: sizes.scrollHeight });
            const row = w.get("[data-message-id='41']").element as HTMLElement;
            Object.defineProperties(row, { offsetTop: { value: 100 }, offsetHeight: { value: 40 } });
            const matches = row.matches.bind(row);
            jest.spyOn(row, "matches").mockImplementation(selector => selector === ":focus-visible" || matches(selector));
            row.focus();
            await settle();
            expect(barOn(w)).toBe(41);

            sizes.scrollTop = 140;
            w.get(".chat-panel-body").element.dispatchEvent(new Event("scroll"));
            await settle();
            expect(barOn(w)).toBeNull();
        });

        test("a scroll of the thread hides it at once", async () => {
            const w = draw();
            await settle();
            await showOn(w, 41);

            w.get(".chat-panel-body").element.dispatchEvent(new Event("scroll"));
            await settle();

            expect(barOn(w)).toBeNull();
        });
    });
});

// A reply that failed is marked on its row; the strip over the reply composer, which its owner
// works out, says each failure as it happens.
describe("the person's failed replies", () => {
    const failed = (localId: string, extra: Record<string, unknown> = {}): Record<string, unknown> =>
        ({ localId, channelId: "c1", body: localId, status: "failed", errorCode: "rpc.transport", reason: { alone: "You're offline. Try again when you're back.", besideRetry: "You're offline.", canRetry: true }, parentId: 40, isShownInChannel: false, ...extra });

    test("say a reply's failure as it happens, from the sender's news", async () => {
        const pending = [failed("a")];
        draw({ pending }, false, createMessageMotion(), {}, { sendFailure: sendFailure(pending as never) });

        composerProps.lastFailure = { localId: "a", count: 1 };
        await nextTick();

        expect(document.querySelector("[data-testid='announcer-assertive']")?.textContent).toBe("Your message wasn't sent. You're offline.");
    });
});

// The thread's failed replies are mended one at a time from their own Not sent marker, as a
// conversation's are, and reach the drawer's owner by the same two events as the strip.
describe("a failed reply's own choices", () => {
    const failedReply = (localId: string): Record<string, unknown> =>
        ({ localId, channelId: "c1", body: localId, status: "failed", errorCode: "rpc.transport", parentId: 40, isShownInChannel: false });

    test("Try again on one reply asks for that reply alone, and Delete drops that reply alone", async () => {
        const w = draw({ pending: [failedReply("a"), failedReply("b")] });
        const markers = w.findAll("[data-testid='message-failed-actions']");
        expect(markers).toHaveLength(2);

        await markers[1].trigger("click");
        await nextTick();
        await w.findAll("[role='menuitem']")[0].trigger("click");
        expect(w.emitted("retry")).toEqual([[["b"]]]);

        await w.findAll("[data-testid='message-failed-actions']")[0].trigger("click");
        await nextTick();
        await w.findAll("[role='menuitem']")[1].trigger("click");
        expect(w.emitted("discard")).toEqual([["a"]]);
    });
});

// Older replies are asked for only once the thread is placed at its newest, so the top mark in
// view while it opens asks for nothing; once placed with the mark still in view, it asks.
describe("loading older replies", () => {
    const original = window.IntersectionObserver;
    let report: (isIntersecting: boolean) => void = () => undefined;

    beforeEach(() => {
        window.IntersectionObserver = class {
            constructor(callback: IntersectionObserverCallback) {
                report = isIntersecting => callback([{ isIntersecting } as IntersectionObserverEntry], this as unknown as IntersectionObserver);
            }
            observe(): void { /* reported by the test */ }
            unobserve(): void { /* as above */ }
            disconnect(): void { /* as above */ }
            takeRecords(): IntersectionObserverEntry[] {
                return [];
            }
        } as unknown as typeof IntersectionObserver;
    });

    afterEach(() => {
        window.IntersectionObserver = original;
    });

    // The row stands only once the thread is placed at its newest, so the drawer's top, in view
    // as it opens, never asks before; placed with the top still in view, the browser says so.
    test("asks for nothing before the thread is placed, and asks once it is placed with the top still in view", async () => {
        const loadOlder = jest.fn((): Promise<void> => new Promise(() => undefined));
        const w = draw({ root: null, replies: [], hasMore: true, loadOlder });
        await afterOpen();
        report(true);
        expect(loadOlder).not.toHaveBeenCalled();

        await w.setProps({ root: rootWith(3), replies: replies(3) });
        await afterOpen();
        report(true);
        expect(loadOlder).toHaveBeenCalledTimes(1);
    });

    test("is the shared load-more row, standing at the start of a list that grows upward", async () => {
        const w = draw({ hasMore: true });
        await afterOpen();

        const row = w.getComponent(LoadMoreRow);
        expect(row.props("edge")).toBe("start");
        expect(row.props("label")).toBe("Load older replies");
    });

    // A page that lands short leaves the top in view, which the observer never reports again.
    test("given its loader, asks again at once when a page lands and leaves the top in view", async () => {
        const loadOlder = jest.fn((): Promise<void> => Promise.resolve());
        loadOlder.mockImplementationOnce(() => Promise.resolve()).mockImplementation(() => new Promise(() => undefined));
        const w = draw({ hasMore: true, loadOlder });
        await afterOpen();

        report(true);
        await afterOpen();

        expect(loadOlder).toHaveBeenCalledTimes(2);
        expect(w.emitted("loadOlder")).toBeUndefined();
    });

    test("a failed page is the one inline notice, said once, and its Try again asks again", async () => {
        document.body.replaceChildren();
        const loadOlder = jest.fn((): Promise<void> => new Promise(() => undefined));
        const w = draw({ hasMore: true, loadOlder });
        await afterOpen();

        await w.setProps({ olderError: { code: "net.offline", severity: "degraded", text: null } });
        await nextTick();

        const notice = w.getComponent(InlineNotice);
        expect(notice.attributes("data-testid")).toBe("thread-error");
        expect(w.findComponent(LoadMoreRow).exists()).toBe(false);
        expect(document.querySelector("[data-testid='announcer-assertive']")?.textContent).toBe(plain(notice.find(".chat-set-note-words").text()));

        await notice.get("[data-testid='note-retry']").trigger("click");
        expect(loadOlder).toHaveBeenCalledTimes(1);
    });

    // A failure the retry meets again keeps the same words, and is said again all the same.
    test("a page that fails again with the same words is said again", async () => {
        document.body.replaceChildren();
        const w = draw({ hasMore: true, loadOlder: jest.fn((): Promise<void> => new Promise(() => undefined)) });
        await afterOpen();
        await w.setProps({ olderError: { code: "net.offline", severity: "degraded", text: null } });
        await new Promise(resolve => setTimeout(resolve, 10));

        const region = document.querySelector("[data-testid='announcer-assertive']")!;
        const writes: MutationRecord[] = [];
        const observer = new MutationObserver(records => writes.push(...records));
        observer.observe(region, { childList: true, characterData: true, subtree: true });
        await w.setProps({ olderError: { code: "net.offline", severity: "degraded", text: null } });
        await new Promise(resolve => setTimeout(resolve, 10));
        observer.disconnect();

        expect(writes.length).toBeGreaterThan(0);
        expect(region.textContent).toBe(plain(w.get("[data-testid='thread-error'] .chat-set-note-words").text()));
    });

    // The row, or a notice's Try again, can be taken away by the page it asked for; the keyboard
    // carries on where the thread grew instead of falling to the page's body.
    describe("hands focus on as its control goes", () => {
        const offline = { code: "net.offline", severity: "degraded", text: null };

        function olderReplies(): TimelineMessage[] {
            return [36, 37].map(id => message(id, { parent_id: 40, person_alias_guid: ben, sender_nick_name: "Ben", sender_last_name: "Okafor" }));
        }

        async function pressRow(w: VueWrapper): Promise<void> {
            const button = w.get("[data-testid='thread-older-more']");
            (button.element as HTMLElement).focus();
            await button.trigger("click");
        }

        test("a page asked from the row that fails, to the notice's Try again", async () => {
            const w = draw({ hasMore: true, loadOlder: jest.fn((): Promise<void> => new Promise(() => undefined)) });
            await afterOpen();
            await pressRow(w);

            await w.setProps({ olderError: offline });
            await nextTick();

            expect(document.activeElement).toBe(w.get("[data-testid='thread-error'] [data-testid='note-retry']").element);
        });

        test("the last page, asked from the row, to the first reply it brought", async () => {
            const w = draw({ hasMore: true, loadOlder: jest.fn((): Promise<void> => new Promise(() => undefined)) });
            await afterOpen();
            await pressRow(w);

            await w.setProps({ replies: [...olderReplies(), ...replies(3)], hasMore: false });
            await nextTick();

            expect(document.activeElement).toBe(w.get("[data-reply-id='36']").element);
        });

        test("a Try again that brings a page, to the row while more wait", async () => {
            const w = draw({ hasMore: true, loadOlder: jest.fn((): Promise<void> => new Promise(() => undefined)) });
            await afterOpen();
            await w.setProps({ olderError: offline });
            const retry = w.get("[data-testid='thread-error'] [data-testid='note-retry']");
            (retry.element as HTMLElement).focus();
            await retry.trigger("click");

            await w.setProps({ olderError: null, replies: [...olderReplies(), ...replies(3)] });
            await nextTick();

            expect(document.activeElement).toBe(w.get("[data-testid='thread-older-more']").element);
        });

        test("a page asked by scrolling leaves focus where it is", async () => {
            const w = draw({ hasMore: true, loadOlder: jest.fn((): Promise<void> => new Promise(() => undefined)) });
            await afterOpen();
            const composer = document.querySelector<HTMLElement>("[contenteditable], textarea")!;
            composer.focus();
            report(true);

            await w.setProps({ olderError: offline });
            await nextTick();

            expect(document.activeElement).toBe(composer);
        });
    });
});

describe("the drawer's states, drawn by the shared parts", () => {
    const source = (): string => readFileSync(join(__dirname, "../../../../../src/Communication/Chat/ChatShell/components/threadDrawer.partial.obs"), "utf8");

    test("a thread on its way draws skeleton rows of the look its conversation draws", () => {
        const channel = draw({ root: null, replies: [], isLoading: true, isChannel: true });
        expect(channel.findAllComponents(Skeleton).map(row => row.props("shape"))).toEqual(Array(3).fill("group"));
        channel.unmount();

        const direct = draw({ root: null, replies: [], isLoading: true, isChannel: false, isDirectMessage: true });
        expect(direct.findAllComponents(Skeleton).map(row => row.props("shape"))).toEqual(Array(3).fill("bubble"));
        expect(source()).not.toMatch(/chat-th-sk\b|class="chat-skeleton/);
    });

    test("a first page that failed is the inline notice, said through the announcer", async () => {
        document.body.replaceChildren();
        const w = draw({ root: null, replies: [], isLoading: true });
        await w.setProps({ isLoading: false, error: { code: "net.offline", severity: "degraded", text: null } });
        await nextTick();

        const notice = w.getComponent(InlineNotice);
        expect(notice.attributes("data-testid")).toBe("thread-error");
        expect(document.querySelector("[data-testid='announcer-assertive']")?.textContent).toBe(plain(notice.find(".chat-set-note-words").text()));
    });

    test("keeps no live region of its own", () => {
        expect(source()).not.toMatch(/role="(status|alert)"|aria-live/);
    });

    test("draws Follow as the shared pill, pressed while following, with its tip", async () => {
        const w = draw({ isFollowing: true });

        const pill = w.getComponent(Pill);
        expect(pill.attributes("data-testid")).toBe("thread-follow");
        expect(pill.props("selected")).toBe(true);
        await w.setProps({ isFollowing: false });
        expect(pill.props("selected")).toBe(false);
        expect(source()).not.toMatch(/\.chat-th-follow/);
    });
});


test.each([false, true])("only the asker can thank human replies, including grouped rows, phone %s", async isPhone => {
    const setHelped = jest.fn();
    const root = { ...rootWith(4), is_own: true, person_alias_guid: me };
    const rows = [...replies(2), message(43, { parent_id: 40, sender_is_bot: true }), message(44, { parent_id: 40, person_alias_guid: me })];
    const drawer = draw({ root, replies: rows, isPhone }, false, createMessageMotion(), providedSession({
        points: true, me: { personAliasGuid: me }, isPhone, setHelped, pointIconUrl: "/icon.png"
    }));
    const buttons = drawer.findAll("button[data-testid='helped']");
    expect(buttons).toHaveLength(2);
    expect(buttons[1].attributes("aria-pressed")).toBe("false");
    expect(buttons[1].text()).toBe("This helped");
    expect(buttons[1].get("img").attributes("src")).toBe("/icon.png");
    await buttons[1].trigger("click");
    expect(setHelped).toHaveBeenCalledWith(42, true);
    await drawer.setProps({ replies: [{ ...rows[0], helped: true }] });
    const pressed = drawer.get("button[data-testid='helped']");
    expect(pressed.text()).toBe("Helped");
    expect(pressed.get("img").attributes("src")).toBe("/icon.png");
    await drawer.setProps({ root: rootWith(4), replies: [{ ...rows[0], helped: true }] });
    expect(drawer.find("[data-testid='helped']").exists()).toBe(false);
    expect(drawer.text()).toContain("Helped Anna");
});

test("a withdrawn question keeps the thread but has no reply controls", async () => {
    const root = { ...rootWith(2), person_alias_guid: me };
    const drawer = draw({ root, replies: replies(2) }, false, createMessageMotion(), providedSession({ points: true, me: { personAliasGuid: me } }));
    expect(drawer.get("[data-testid='helped']").text()).toBe("This helped");
    for (const hidden of [{ deleted_at: new Date().toISOString() }, { visibility: "hidden" }, { blocked: true }]) {
        await drawer.setProps({ root: { ...root, ...hidden } });
        expect(drawer.find("[data-testid='helped']").exists()).toBe(false);
    }
});
