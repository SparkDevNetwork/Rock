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
// The frame's columns, on their own: the panel column holds one panel at a time, a thread opened
// from a list backs out to that list, the column keeps drawing what it held while it closes, and
// focus returns to what opened it. A full view such as Browse channels takes the conversation's
// place, the conversation left as it was underneath, and gives it back when it closes or a room
// is opened from it. On a phone the pane in front follows both the panel and the full view.
//
// The frame is mounted in a bare host whose template holds only the elements focus is aimed at,
// over a stand-in shell holding just what the frame calls.
import { mount, VueWrapper } from "@vue/test-utils";
import { computed, defineComponent, h, nextTick, reactive, ref, shallowRef } from "vue";
import { Frame, useFrameView } from "../../../../../src/Communication/Chat/ChatShell/composables/useFrameView.partial";
import { ChatShell } from "../../../../../src/Communication/Chat/ChatShell/shell.partial";

const team = "c0000001-0000-4000-8000-000000000000";
const volunteers = "c0000002-0000-4000-8000-000000000000";
const pairWithAnna = "c0000003-0000-4000-8000-000000000000";

type Calls = string[];

/** Someone in the team and in the volunteers, whose face a member is shown. */
const tom = { person_alias_guid: "tom-hale", nick_name: "Tom", last_name: "Hale", avatar_url: null };

/** A channel's facts as a member reads them, carrying a face. */
function memberFacts(channelId: string): Record<string, unknown> {
    return { channel_id: channelId, is_member: true, member_count: 2, faces: [tom], people: [tom] };
}

/** The shell as the frame reaches it, recording each call it makes in order. */
function fakeShell(calls: Calls): { shell: ChatShell, state: { activeChannelId: string | null, hiddenPanes: { conversation: boolean, thread: boolean } } } {
    const state = reactive({ activeChannelId: null as string | null, hiddenPanes: { conversation: false, thread: false } });

    // Each room's kind by the platform's head count, which a group loses on dropping to two.
    const kinds = reactive<Record<string, string>>({ [team]: "channel", [volunteers]: "channel", [pairWithAnna]: "person" });
    const facts = reactive<Record<string, unknown>>({
        [team]: memberFacts(team),
        [volunteers]: memberFacts(volunteers)
    });
    // A thread opened holds no replies, so a landing on one stops at its first look.
    const threads = {
        state: reactive({ thread: null as { channelId: string, rootId: number, replies: unknown[], hasMore: boolean } | null }),
        openList: jest.fn(async (_channelId: string, tab?: string) => {
            calls.push(tab === "all" ? "threads.openList:all" : "threads.openList");
        }),
        closeList: jest.fn(() => {
            calls.push("threads.closeList");
        }),
        openThread: jest.fn(async (channelId: string, rootId: number) => {
            calls.push(`threads.openThread:${rootId}`);
            threads.state.thread = { channelId, rootId, replies: [], hasMore: false };
        }),
        isOpen: (channelId: string, rootId: number) => threads.state.thread?.channelId === channelId && threads.state.thread.rootId === rootId,
        closeThread: jest.fn(async () => {
            threads.state.thread = null;
        })
    };
    const searchState = reactive({
        query: "",
        ranQuery: null as string | null,
        scope: "all",
        rows: [] as Array<{ channel_id: string, parent_id: number | null, message: { id: number } }>,
        rooms: {} as Record<string, { channel_id: string }>,
        // Files lists one conversation's files, each naming the message it was sent with.
        files: { channelId: null as string | null, rows: [] as Array<{ id: string, message_id: number, parent_id: number | null }> }
    });
    const shell = {
        reveal: { state: { isMainRevealed: true } },
        state,
        // Browse's preview reading its room's history, which no order here waits on
        readPreview: jest.fn(async () => undefined),
        // no room known before sign-in, so the frame starts on the list
        openingRoom: () => null,
        selectChannel: jest.fn(async (channelId: string) => {
            calls.push(`selectChannel:${channelId}`);
            state.activeChannelId = channelId;
        }),
        threads,
        mentions: {
            state: { inbox: { rows: [] }, hasDot: false },
            openInbox: jest.fn(async () => {
                calls.push("mentions.openInbox");
            }),
            closeInbox: jest.fn(() => {
                calls.push("mentions.closeInbox");
            }),
            threadOpened: jest.fn()
        },
        rooms: {
            openDirectory: jest.fn(() => {
                calls.push("rooms.openDirectory");
            }),
            closeDirectory: jest.fn(() => {
                calls.push("rooms.closeDirectory");
            }),
            previewRoom: jest.fn((channelId: string) => {
                calls.push(`rooms.previewRoom:${channelId}`);
            }),
            searchRoomFound: jest.fn((room: { channel_id: string }) => {
                calls.push(`rooms.searchRoomFound:${room.channel_id}`);
            }),
            // The two channels' facts carry a face, as a member's do, which is what offers Members.
            // A room's facts land after it opens, so a cell can take them away and land them late.
            facts,
            factsOf: (channelId: string) => facts[channelId] ?? null
        },
        // no card open, which a profile in the column would follow
        profile: {
            state: { card: null },
            closeCard: jest.fn()
        },
        // A channel and a conversation of two with Anna.
        channels: {
            rows: [
                { channel_id: team, channel_type: "shared", name: "Team", dm_people: null, dm_other_count: null, room_kind: "channel", title: "Team" },
                { channel_id: pairWithAnna, channel_type: "dm", name: null, dm_people: [{ person_alias_guid: "anna-reyes", nick_name: "Anna", last_name: "Reyes", avatar_url: null }], dm_other_count: 1, room_kind: "person", title: "Anna Reyes" }
            ],
            kinds,
            roomKindOf: (channelId: string) => kinds[channelId] ?? null,
            rowOf: (channelId: string) => shell.channels.rows.find(row => row.channel_id === channelId)
        },
        pins: {
            state: reactive({ channelId: null as string | null }),
            open: jest.fn(async (channelId: string) => {
                calls.push(`pins.open:${channelId}`);
            }),
            close: jest.fn(() => {
                calls.push("pins.close");
            })
        },
        members: {
            open: jest.fn(async (channelId: string) => {
                calls.push(`members.open:${channelId}`);
            }),
            close: jest.fn(() => {
                calls.push("members.close");
            }),
            openAdd: jest.fn(() => {
                calls.push("members.openAdd");
            })
        },
        // Message search: each result is a message in a room, or a reply in a thread there.
        search: {
            state: searchState,
            // Begun afresh, the words it carried run at once, as the search does.
            begin: jest.fn(async (options: { scope: string, channelId: string | null, query?: string }) => {
                calls.push(`search.begin:${options.scope}:${options.channelId ?? ""}:${options.query ?? ""}`);
                Object.assign(searchState, { scope: options.scope, query: options.query ?? "", ranQuery: options.query ? options.query : null, rows: [] });
            }),
            setQuery: jest.fn((text: string) => {
                calls.push(`search.setQuery:${text}`);
                searchState.query = text;
            }),
            close: jest.fn(() => {
                calls.push("search.close");
            }),
            opened: jest.fn((messageId: number) => {
                calls.push(`search.opened:${messageId}`);
            }),
            openedFile: jest.fn((fileId: string) => {
                calls.push(`search.openedFile:${fileId}`);
            }),
            channelShown: jest.fn(async (channelId: string | null) => {
                calls.push(`search.channelShown:${channelId}`);
            })
        },
        // Every message a landing looks for is in the newest page, so no window far back opens.
        timelines: {
            state: () => ({ messages: [{ id: 1 }, { id: 2 }, { id: 3 }], hasMore: false, isLoaded: true }),
            windowOf: () => null,
            windowCount: () => 0,
            closeWindow: jest.fn(),
            stopOpening: jest.fn()
        },
        loadOlder: jest.fn(async () => undefined),
        // no quote, edit, file or GIF begun anywhere
        messageActions: { state: { quotes: {}, editing: null } },
        scheduled: { queuedEdit: { value: null } },
        trayOf: () => ({ files: [], gif: null }),
        directMessages: {
            begin: jest.fn((people?: Array<{ nick_name: string }>) => {
                calls.push(`directMessages.begin:${(people ?? []).map(p => p.nick_name).join(",")}`);
            }),
            close: jest.fn(() => {
                calls.push("directMessages.close");
            })
        }
    };

    return { shell: shell as unknown as ChatShell, state };
}

type Mounted = {
    frame: Frame;
    shell: ChatShell;
    calls: Calls;
    state: ReturnType<typeof fakeShell>["state"];
    wrapper: VueWrapper;
    hasJoinBar: { value: boolean };
    hasPanelField: { value: boolean };
    hasPanelRow: { value: boolean };
};

/**
 * Mounts the frame in a host drawing the targets focus moves to: the sidebar's Browse row, the
 * header's buttons and title, the full view's first control, and the conversation's join bar or
 * composer.
 */
function mountFrame(linkedReply: { channelId: string, rootId: number, messageId: number | null } | null = null): Mounted {
    const calls: Calls = [];
    const { shell, state } = fakeShell(calls);
    const hasJoinBar = ref(false);
    const hasPanelField = ref(false);
    const hasPanelRow = ref(false);
    let frame!: Frame;

    const Host = defineComponent({
        setup() {
            const rootElement = ref<HTMLElement>();
            frame = useFrameView({
                shell: shallowRef(shell),
                activeChannelId: computed(() => state.activeChannelId),
                rootElement,
                linkedReply,
                campuses: [],
                showNotice: () => undefined
            });

            // the frame notes the column focus comes into, as the block's frame does
            return () => h("div", { ref: rootElement, onFocusin: frame.onFocusIn }, [
                h("button", { "data-testid": "browse-channels" }, "Browse channels"),
                h("section", { ref: frame.mainElement, "data-testid": "frame-main" }, [
                    h("button", { "data-testid": "header-title", "data-focus-stop": "header" }, "Title"),
                    h("button", { "data-testid": "header-search", "data-focus-stop": "search-button" }, "Search"),
                    h("button", { "data-testid": "header-threads", "data-focus-stop": "threads-button" }, "Threads"),
                    h("button", { "data-testid": "header-pins", "data-focus-stop": "pins-button" }, "Pinned messages"),
                    hasJoinBar.value
                        ? h("button", { "data-testid": "join-channel", "data-focus-stop": "join" }, "Join channel")
                        : h("textarea", { "data-testid": "composer-input", "data-focus-stop": "composer" }),
                    frame.mainView.value
                        ? h("div", { ref: frame.mainViewElement, "data-testid": "main-view" }, [h("input", { "data-autofocus": "" })])
                        : null
                ]),
                h("aside", { ref: frame.panelElement }, [
                    hasPanelField.value ? h("input", { "data-testid": "panel-field", "data-autofocus": "" }) : null,
                    h("button", { "data-testid": "panel-close", "data-focus-stop": "panel-close" }, "Close"),
                    hasPanelRow.value ? h("button", { "data-testid": "panel-row" }, "A row") : null
                ])
            ]);
        }
    });

    const wrapper = mount(Host, { attachTo: document.body });
    return { frame, shell, calls, state, wrapper, hasJoinBar, hasPanelField, hasPanelRow };
}

async function settle(): Promise<void> {
    for (let i = 0; i < 10; i++) {
        await Promise.resolve();
    }
}

/** Reports the block's own width, as its ResizeObserver does. */
function resize(frame: Frame, width: number): void {
    frame.onResize([{ contentRect: { width } } as unknown as ResizeObserverEntry]);
}

function focused(): string | null {
    return document.activeElement?.getAttribute("data-testid") ?? (document.activeElement?.hasAttribute("data-autofocus") ? "autofocus" : null);
}

let mounted: Mounted | null = null;

afterEach(() => {
    mounted?.wrapper.unmount();
    mounted = null;
    jest.useRealTimers();
});

describe("where the person asked for something", () => {
    const goOn: Array<[string, (mounted: Mounted) => unknown]> = [
        ["another room", ({ state }) => state.activeChannelId = volunteers],
        ["a room left and come back to", ({ state }) => {
            state.activeChannelId = volunteers;
            state.activeChannelId = team;
        }],
        ["a full view", ({ frame }) => frame.openMainView("newdm")],
        ["a panel", ({ frame }) => frame.onListPanel("activity")],
        ["a thread", ({ frame }) => frame.openThreadDrawer(team, 7, null)],
        ["words written", ({ frame }) => frame.wentOn()],
        ["another such ask", ({ frame }) => frame.askedHere()]
    ];

    test.each(goOn)("is left by %s, and by nothing else", async (_what, move) => {
        mounted = mountFrame();
        mounted.state.activeChannelId = team;
        await settle();
        const isHere = mounted.frame.askedHere();
        await settle();
        expect(isHere()).toBe(true);

        move(mounted);

        expect(isHere()).toBe(false);
    });

    test.each([[false], [true]])("a link's reply opens its thread once its room has, unless New message was opened meanwhile (%s)", async hasGone => {
        mounted = mountFrame({ channelId: team, rootId: 7, messageId: null });
        const { frame, shell, state } = mounted;
        let opened!: (outcome: "opened") => void;
        (shell.selectChannel as jest.Mock).mockReturnValue(new Promise(resolve => { opened = resolve; }));
        state.activeChannelId = team;
        await settle();
        if (hasGone) {
            await frame.openMainView("newdm");
        }

        opened("opened");
        await settle();

        expect(shell.threads.openThread).toHaveBeenCalledTimes(hasGone ? 0 : 1);
    });

    test("is left as a phone goes back to its list", async () => {
        mounted = mountFrame();
        resize(mounted.frame, 390);
        mounted.state.activeChannelId = team;
        await settle();
        const isHere = mounted.frame.askedHere();

        mounted.frame.stepBack();

        expect(isHere()).toBe(false);
    });
});

describe("the panel column", () => {
    test("holds one panel at a time: a list opened over another lets the first go", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();

        await frame.onListPanel("threads");
        await frame.onListPanel("activity");

        expect(frame.panelKind.value).toBe("activity");
        expect(frame.activityTab.value).toBe("mentions");
        expect(calls).toEqual(["threads.openList", "threads.closeList", "search.begin:all::", "mentions.openInbox"]);
    });

    test("a thread opened from the threads list backs out to the list", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("threads");

        frame.openThreadFromList(7, team);
        await settle();
        expect(frame.panelKind.value).toBe("thread");
        expect(frame.threadOrigin.value).toBe("threads");

        await frame.onThreadBack();
        expect(frame.panelKind.value).toBe("threads");
    });

    // A thread pill pressed again, or a push for a reply of the thread on screen, opens what is open:
    // both reach the drawer through the landing, which opens it here.
    test("opening the thread it draws changes nothing, keeping the list it was opened from", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("threads");
        frame.openThreadFromList(7, team);
        await settle();
        const openCount = frame.threadOpenCount();
        calls.splice(0);

        void frame.openThreadDrawer(team, 7, null);
        void frame.openThreadDrawer(team, 7, null);
        await settle();

        expect(frame.panelKind.value).toBe("thread");
        expect(frame.threadOrigin.value).toBe("threads");
        expect(frame.threadOpenCount()).toBe(openCount);
        // The landing it carries is the landing's own to let go of and land again, so the open
        // thread is only waited on.
        expect(calls).toEqual(["threads.openThread:7", "threads.openThread:7"]);

        await frame.onThreadBack();
        expect(frame.panelKind.value).toBe("threads");
    });

    test("the column draws its panel through the close, and focus returns to the button that opened it", async () => {
        jest.useFakeTimers();
        mounted = mountFrame();
        const { frame, state, wrapper } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("threads");

        frame.closePanel();
        await wrapper.vm.$nextTick();

        expect(frame.panelKind.value).toBeNull();
        expect(frame.shownPanel.value).toBe("threads");
        expect(focused()).toBe("header-threads");

        jest.runAllTimers();
        expect(frame.shownPanel.value).toBeNull();
    });

    // Members, like Threads, is about the open conversation, so another conversation keeps it open
    // and lists its own people, focus staying where the person has it.
    test("the members list stays open and re-points at another conversation, focus kept inside it", async () => {
        mounted = mountFrame();
        const { frame, calls, state, wrapper } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("members");
        wrapper.find<HTMLElement>("[data-testid='panel-close']").element.focus();

        state.activeChannelId = volunteers;
        await settle();
        await wrapper.vm.$nextTick();

        expect(frame.panelKind.value).toBe("members");
        expect(calls).toEqual([`members.open:${team}`, `members.open:${volunteers}`]);
        expect(focused()).toBe("panel-close");
    });

    // The header offers Members only where a room has a roster to show, never in a conversation
    // of two, so the list does not follow the person there: it closes, as the header's own does.
    test("the members list closes rather than following into a conversation of two, which offers none", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("members");
        expect(frame.isMembersOffered.value).toBe(true);

        state.activeChannelId = pairWithAnna;
        await settle();

        expect(frame.isMembersOffered.value).toBe(false);
        expect(frame.panelKind.value).toBeNull();
        expect(calls).toEqual([`members.open:${team}`, "members.close"]);

        await frame.onListPanel("members");
        expect(frame.panelKind.value).toBeNull();
    });

    // A group whose list the person is reading drops to two as they remove someone from it; the
    // list stays open on the people left, focus on the row after the one that went, though a
    // conversation of two offers no Members to open it again.
    test("the members list stays open on a group that drops to two people", async () => {
        mounted = mountFrame();
        const { frame, shell, calls, state } = mounted;
        const kinds = (shell.channels as unknown as { kinds: Record<string, string> }).kinds;
        kinds[team] = "group";
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("members");
        expect(frame.panelKind.value).toBe("members");

        kinds[team] = "person";
        await settle();

        expect(frame.isMembersOffered.value).toBe(false);
        expect(frame.panelKind.value).toBe("members");
        expect(calls).toEqual([`members.open:${team}`]);
    });

    // Another channel's facts land after it opens, so its faces are not known yet as the list
    // follows it there; the list stays open on it while they load and keeps it once they show faces.
    test("the members list follows into a channel whose facts are still loading and stays once they show faces", async () => {
        mounted = mountFrame();
        const { frame, shell, calls, state } = mounted;
        const facts = (shell.rooms as unknown as { facts: Record<string, unknown> }).facts;
        delete facts[volunteers];
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("members");

        state.activeChannelId = volunteers;
        await settle();

        expect(frame.panelKind.value).toBe("members");
        expect(calls).toEqual([`members.open:${team}`, `members.open:${volunteers}`]);

        facts[volunteers] = memberFacts(volunteers);
        await settle();

        expect(frame.isMembersOffered.value).toBe(true);
        expect(frame.panelKind.value).toBe("members");
        expect(calls).toEqual([`members.open:${team}`, `members.open:${volunteers}`]);
    });

    // The same channel's facts landing with no face to show, as for a channel the reader is not
    // in, close the list once they arrive, as the header offers no Members there.
    test("the members list followed into a channel whose facts are loading closes once they land with no faces", async () => {
        mounted = mountFrame();
        const { frame, shell, calls, state } = mounted;
        const facts = (shell.rooms as unknown as { facts: Record<string, unknown> }).facts;
        delete facts[volunteers];
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("members");

        state.activeChannelId = volunteers;
        await settle();
        expect(frame.panelKind.value).toBe("members");

        facts[volunteers] = { channel_id: volunteers, is_member: false, member_count: 2, faces: [], people: [] };
        await settle();

        expect(frame.isMembersOffered.value).toBe(false);
        expect(frame.panelKind.value).toBeNull();
        expect(calls).toEqual([`members.open:${team}`, `members.open:${volunteers}`, "members.close"]);
    });

    // The roster read afresh for another conversation takes its old rows away, so focus on one
    // goes where the panel starts, its filter, rather than with the row off the page.
    test("a list re-pointed at another conversation keeps focus in the panel when the row that had it goes", async () => {
        mounted = mountFrame();
        const { frame, shell, state, wrapper, hasPanelField, hasPanelRow } = mounted;
        state.activeChannelId = team;
        hasPanelField.value = true;
        hasPanelRow.value = true;
        await settle();
        await frame.onListPanel("members");
        (shell.members.open as jest.Mock).mockImplementation(async () => {
            hasPanelRow.value = false;
        });
        wrapper.get<HTMLElement>("[data-testid='panel-row']").element.focus();

        state.activeChannelId = volunteers;
        await settle();
        await wrapper.vm.$nextTick();

        expect(frame.panelKind.value).toBe("members");
        expect(focused()).toBe("panel-field");
    });

    test("the threads list follows the open conversation", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("threads");

        state.activeChannelId = volunteers;
        await settle();

        expect(frame.panelKind.value).toBe("threads");
        expect(calls).toEqual(["threads.openList", "threads.openList"]);
    });
});

// The Pinned panel is one more list of the open conversation's, opened from the header as Threads
// is: it takes another list's place, follows the conversation, and gives focus back to its button.
describe("the Pinned panel", () => {
    test("opens the open conversation's pins, taking the threads list's place, and its button closes it", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();

        await frame.onListPanel("threads");
        await frame.onListPanel("pins");

        expect(frame.panelKind.value).toBe("pins");
        expect(frame.shownList.value).toBe("pins");
        expect(calls).toEqual(["threads.openList", "threads.closeList", `pins.open:${team}`]);

        await frame.onListPanel("pins");
        expect(frame.panelKind.value).toBeNull();
        expect(calls[calls.length - 1]).toBe("pins.close");
    });

    test("focus returns to the header's Pinned button as it closes", async () => {
        mounted = mountFrame();
        const { frame, state, wrapper } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("pins");

        frame.closePanel();
        await wrapper.vm.$nextTick();

        expect(focused()).toBe("header-pins");
    });

    test("follows the open conversation, and closes with no conversation open", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("pins");

        state.activeChannelId = pairWithAnna;
        await settle();
        expect(frame.panelKind.value).toBe("pins");
        expect(calls).toEqual([`pins.open:${team}`, `pins.open:${pairWithAnna}`]);

        state.activeChannelId = null;
        await settle();
        expect(frame.panelKind.value).toBeNull();
        expect(calls[calls.length - 1]).toBe("pins.close");
    });

    test("a thread opened from the conversation takes its place and lets the list go", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("pins");

        await frame.openThreadDrawer(team, 7, null);

        expect(frame.panelKind.value).toBe("thread");
        expect(calls).toContain("pins.close");
    });
});

// Activity is the one inbox across conversations, opened from the sidebar's head: Mentions and the
// threads the reader follows under one Segmented. It opens on Mentions while a mention waits,
// else on the tab last chosen; it stays as it is when the conversation changes.
describe("Activity", () => {
    test("opens on Mentions while a mention waits, else on the tab last chosen", async () => {
        mounted = mountFrame();
        const { frame, shell, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();

        await frame.onListPanel("activity");
        expect(frame.activityTab.value).toBe("mentions");
        frame.onActivityTab("threads");
        await settle();
        expect(calls).toEqual(["search.begin:all::", "mentions.openInbox", "mentions.closeInbox", "threads.openList:all"]);

        frame.closePanel();
        await frame.onListPanel("activity");
        expect(frame.activityTab.value).toBe("threads");

        frame.closePanel();
        (shell.mentions.state as { hasDot: boolean }).hasDot = true;
        await frame.onListPanel("activity");
        expect(frame.activityTab.value).toBe("mentions");
    });

    test("a thread opened from its Threads backs out to Activity on Threads", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("activity");
        frame.onActivityTab("threads");
        await settle();

        frame.openThreadFromList(7, team);
        await settle();
        expect(frame.threadOrigin.value).toBe("activity");

        await frame.onThreadBack();
        expect(frame.panelKind.value).toBe("activity");
        expect(frame.activityTab.value).toBe("threads");
    });

    test("a conversation's empty threads list asking for every followed thread opens Activity on Threads", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("threads");

        frame.onThreadsTab("all");
        await settle();

        expect(frame.panelKind.value).toBe("activity");
        expect(frame.activityTab.value).toBe("threads");
        expect(calls).toEqual(["threads.openList", "threads.closeList", "search.begin:all::", "threads.openList:all"]);
    });

    test("stays as it is when the conversation changes", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("activity");

        state.activeChannelId = volunteers;
        await settle();

        expect(frame.panelKind.value).toBe("activity");
        expect(calls).toEqual(["search.begin:all::", "mentions.openInbox"]);
    });
});

/** Puts files on the stand-in's Files list, of one conversation. */
function filesFound(shell: ChatShell, channelId: string, rows: Array<{ id: string, message_id: number, parent_id: number | null }>): void {
    const files = (shell as unknown as { search: { state: { files: { channelId: string | null, rows: unknown[] } } } }).search.state.files;
    files.channelId = channelId;
    files.rows = rows;
}

/** Puts results on the stand-in's search: messages and replies, and the rooms the answer named. */
function searchFinds(shell: ChatShell, rows: Array<{ channel_id: string, parent_id: number | null, message: { id: number } }>, rooms: Record<string, { channel_id: string }> = {}): void {
    const search = (shell as unknown as { search: { state: { rows: unknown[], rooms: Record<string, unknown> } } }).search;
    search.state.rows = rows;
    search.state.rooms = rooms;
}

// Search is split by where it is opened. The header's Search is a panel of its own kind that
// searches the open conversation alone. Activity searches every conversation: its field runs the
// same search over its Mentions and Threads, the sidebar's row and the header results' last row
// open it with their words, and its results take its tabs' place until the field is cleared. A
// result lands where it lives, and a reply in its thread comes back to the list it was opened from.
describe("Search", () => {
    test("the header's takes the column's place, the list there let go before the search begins scoped to the conversation", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("threads");

        await frame.openSearch();

        expect(frame.panelKind.value).toBe("search");
        expect(frame.shownList.value).toBe("search");
        expect(calls).toEqual(["threads.openList", "threads.closeList", `search.begin:conversation:${team}:`]);
    });

    test("the header's needs a conversation open", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;

        await frame.openSearch();

        expect(frame.panelKind.value).toBeNull();
        expect(calls).toEqual([]);
    });

    test("a conversation's search closes with the conversation, as Pinned does, when none is shown any more", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openSearch();

        state.activeChannelId = null;
        await settle();

        expect(frame.panelKind.value).toBeNull();
        expect(calls[calls.length - 1]).toBe("search.close");
    });

    test("the header's button pressed again closes it, letting the search go, with focus back on the button", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openSearch();

        await frame.openSearch();
        await settle();

        expect(frame.panelKind.value).toBeNull();
        expect(calls[calls.length - 1]).toBe("search.close");
        expect(focused()).toBe("header-search");
    });

    test("Activity's search opens Activity with no conversation open, its words run across every conversation, the results in its tabs' place", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;

        await frame.openActivitySearch("hike");

        expect(frame.panelKind.value).toBe("activity");
        expect(frame.shownList.value).toBe("search");
        // Only the results are shown, so Mentions is not opened behind them: opening the inbox is
        // the visit, which would put its dot out and move its New line though nobody saw it.
        expect(calls).toEqual(["search.begin:all::hike"]);
    });

    test("Activity's results closing let go of the search, with no list behind them to let go of", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;
        await frame.openActivitySearch("hike");

        frame.closePanel();

        expect(calls).toEqual(["search.begin:all::hike", "search.close"]);
    });

    test("Activity opened from its button starts with no search, on its tabs", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;
        await frame.openActivitySearch("hike");
        frame.closePanel();

        await frame.onListPanel("activity");

        expect(frame.shownList.value).toBe("mentions");
        expect(calls.slice(-2)).toEqual(["search.begin:all::", "mentions.openInbox"]);
    });

    test("Activity's field tells the search its words, and clearing it brings the tabs back with no search", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;
        await frame.openActivitySearch("hike");

        frame.onActivityQuery("hiker");
        expect(calls[calls.length - 1]).toBe("search.setQuery:hiker");
        expect(frame.shownList.value).toBe("search");

        frame.onActivityQuery("");
        await settle();
        // The results gone let go of the search, and the tabs shown again open their list, the same
        // visit a tab chosen makes.
        expect(calls.slice(-3)).toEqual(["search.begin:all::", "search.close", "mentions.openInbox"]);
        expect(frame.shownList.value).toBe("mentions");
    });

    test("a reply found by the header's opens in its thread with a way back to Search, which comes back as it was", async () => {
        mounted = mountFrame();
        const { frame, calls, shell, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openSearch();
        searchFinds(shell, [{ channel_id: team, parent_id: 7, message: { id: 9 } }]);

        frame.onSearchOpen(9);
        await settle();

        expect(frame.panelKind.value).toBe("thread");
        expect(frame.threadOrigin.value).toBe("search");
        expect(calls).toContain("search.opened:9");
        expect(calls).toContain("threads.openThread:7");

        await frame.onThreadBack();
        expect(frame.panelKind.value).toBe("search");
        expect(calls).not.toContain("search.close");
    });

    test("a reply found by Activity's opens in its thread with a way back to Activity, which comes back on the results", async () => {
        mounted = mountFrame();
        const { frame, calls, shell } = mounted;
        await frame.openActivitySearch("hike");
        searchFinds(shell, [{ channel_id: team, parent_id: 7, message: { id: 9 } }]);

        frame.onSearchOpen(9);
        await settle();

        expect(frame.panelKind.value).toBe("thread");
        expect(frame.threadOrigin.value).toBe("activity");

        await frame.onThreadBack();
        expect(frame.panelKind.value).toBe("activity");
        expect(frame.shownList.value).toBe("search");
        expect(calls).not.toContain("search.close");
    });

    test("a result in a room with no sidebar row has its stand-in row built before the room opens", async () => {
        mounted = mountFrame();
        const { frame, calls, shell } = mounted;
        await frame.openActivitySearch("hike");
        searchFinds(shell, [{ channel_id: volunteers, parent_id: null, message: { id: 2 } }], { [volunteers]: { channel_id: volunteers } });

        frame.onSearchOpen(2);
        await settle();

        const found = calls.indexOf(`rooms.searchRoomFound:${volunteers}`);
        expect(found).toBeGreaterThan(-1);
        expect(found).toBeLessThan(calls.indexOf(`selectChannel:${volunteers}`));
        expect(frame.landingMessageId.value).toBe(2);
        expect(frame.panelKind.value).toBe("activity");
        expect(frame.shownList.value).toBe("search");
    });

    test("a reply in a room with no sidebar row has its stand-in row built and the room opened under the thread", async () => {
        mounted = mountFrame();
        const { frame, calls, shell } = mounted;
        await frame.openActivitySearch("hike");
        searchFinds(shell, [{ channel_id: volunteers, parent_id: 7, message: { id: 9 } }], { [volunteers]: { channel_id: volunteers } });

        frame.onSearchOpen(9);
        await settle();

        const found = calls.indexOf(`rooms.searchRoomFound:${volunteers}`);
        expect(found).toBeGreaterThan(-1);
        expect(found).toBeLessThan(calls.indexOf(`selectChannel:${volunteers}`));
        expect(frame.panelKind.value).toBe("thread");
        expect(frame.threadOrigin.value).toBe("activity");
    });

    test("tells the header's search of each room switch while it is open, and of none once it is closed", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openSearch();

        state.activeChannelId = volunteers;
        await settle();
        expect(calls).toContain(`search.channelShown:${volunteers}`);
        expect(frame.panelKind.value).toBe("search");

        frame.closePanel();
        state.activeChannelId = team;
        await settle();
        expect(calls).not.toContain(`search.channelShown:${team}`);
    });

    test("on a phone, the header's goes over the conversation and Activity's over the list", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        resize(frame, 390);
        state.activeChannelId = team;
        await settle();

        await frame.openSearch();
        expect(frame.paneOrder.value).toEqual(["list", "conversation", "panel"]);

        frame.closePanel();
        await frame.onBack();
        expect(frame.pane.value).toBe("list");

        await frame.openActivitySearch("hike");
        expect(frame.paneOrder.value).toEqual(["list", "panel"]);
    });

    test("on a phone, a result in the conversation under it comes over the results, and Back uncovers them", async () => {
        mounted = mountFrame();
        const { frame, shell, state } = mounted;
        resize(frame, 390);
        state.activeChannelId = team;
        await settle();
        await frame.openSearch();
        searchFinds(shell, [{ channel_id: team, parent_id: null, message: { id: 2 } }]);

        frame.onSearchOpen(2);
        await settle();
        expect(frame.pane.value).toBe("conversation");
        expect(frame.paneOrder.value).toEqual(["list", "panel", "conversation"]);

        await frame.onBack();
        expect(frame.pane.value).toBe("panel");
        expect(frame.panelKind.value).toBe("search");
    });

    // The phone's Search, from the header's More menu, is a way to the results as Back is: the
    // results it holds are under the conversation, out of sight, so the press brings them over it
    // rather than closing what the person cannot see.
    test("on a phone, Search while a result's conversation covers the results brings them back over it, as they were", async () => {
        mounted = mountFrame();
        const { frame, calls, shell, state } = mounted;
        resize(frame, 390);
        state.activeChannelId = team;
        await settle();
        await frame.openSearch();
        searchFinds(shell, [{ channel_id: team, parent_id: null, message: { id: 2 } }]);
        frame.onSearchOpen(2);
        await settle();
        expect(frame.pane.value).toBe("conversation");

        await frame.openSearch();
        await settle();

        expect(frame.panelKind.value).toBe("search");
        expect(frame.pane.value).toBe("panel");
        expect(frame.paneOrder.value).toEqual(["list", "conversation", "panel"]);
        expect(calls).not.toContain("search.close");
        expect(calls.filter(call => call.startsWith("search.begin"))).toHaveLength(1);

        // Shown, the same press closes them, as beside the conversation, and the conversation is in front.
        await frame.openSearch();
        expect(frame.panelKind.value).toBeNull();
        expect(frame.pane.value).toBe("conversation");
    });

    test("a file listed by the header's Files lands on its message, the list beside it marking it", async () => {
        mounted = mountFrame();
        const { frame, calls, shell, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openSearch();
        filesFound(shell, team, [{ id: "f1", message_id: 2, parent_id: null }]);

        frame.onFileOpen("f1");
        await settle();

        expect(calls).toContain("search.openedFile:f1");
        expect(frame.landingMessageId.value).toBe(2);
        expect(frame.panelKind.value).toBe("search");
    });

    test("a file sent in a thread reply opens in its thread with a way back to Search", async () => {
        mounted = mountFrame();
        const { frame, calls, shell, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openSearch();
        filesFound(shell, team, [{ id: "f1", message_id: 9, parent_id: 7 }]);

        frame.onFileOpen("f1");
        await settle();

        expect(frame.panelKind.value).toBe("thread");
        expect(frame.threadOrigin.value).toBe("search");
        expect(calls).toContain("threads.openThread:7");
        await frame.onThreadBack();
        expect(frame.panelKind.value).toBe("search");
    });

    test("on a phone, a result's conversation left for its newest by Jump to latest still goes Back to the results", async () => {
        mounted = mountFrame();
        const { frame, shell, state } = mounted;
        resize(frame, 390);
        state.activeChannelId = team;
        await settle();
        await frame.openSearch();
        searchFinds(shell, [{ channel_id: team, parent_id: null, message: { id: 2 } }]);
        frame.onSearchOpen(2);
        await settle();

        frame.leaveWindow(team);
        await settle();
        await frame.onBack();

        expect(frame.pane.value).toBe("panel");
        expect(frame.panelKind.value).toBe("search");
    });
});

// The header's full row needs the conversation's least width, which a block keeps beside a panel
// only from the panel's and that width together; narrower, a tablet's or a phone's, it is compact.
describe("the compact header", () => {
    test("is compact below a panel and the conversation's least width together, a phone included, and full from there", () => {
        mounted = mountFrame();
        const { frame } = mounted;

        resize(frame, 872);
        expect(frame.isCompact.value).toBe(false);
        expect(frame.isPhone.value).toBe(false);

        resize(frame, 871);
        expect(frame.isCompact.value).toBe(true);
        expect(frame.isPhone.value).toBe(false);

        // a tablet held upright, inside a Rock page's own rail
        resize(frame, 680);
        expect(frame.isCompact.value).toBe(true);
        expect(frame.isPhone.value).toBe(false);

        resize(frame, 390);
        expect(frame.isCompact.value).toBe(true);
        expect(frame.isPhone.value).toBe(true);

        resize(frame, 1400);
        expect(frame.isCompact.value).toBe(false);
    });

    // A phone's header leads with Back and holds its panels in More whatever a sheet sets the
    // panel and the conversation's least widths to, so a phone is compact by rule, not by sums.
    test("is compact on a phone even when the sheet's panel and least widths add up to less than a phone's", () => {
        mounted = mountFrame();
        const { frame, wrapper } = mounted;
        const root = wrapper.element as HTMLElement;
        root.style.setProperty("--chat-w-panel", "100px");
        root.style.setProperty("--chat-w-main-min", "100px");

        resize(frame, 390);
        expect(frame.isPhone.value).toBe(true);
        expect(frame.isCompact.value).toBe(true);
    });
});

// In a window too narrow for the sidebar, the conversation and a panel side by side (narrower
// than the sidebar, the panel and the conversation's least width, as the sheet names them), an
// open panel folds the sidebar away; closing the panel brings it back. While folded, the header's
// sidebar button opens it over the conversation, and choosing a conversation folds it again.
describe("the narrow fold", () => {
    test("folds the sidebar while a panel is open below the sidebar, panel and conversation's least width, and restores it on close", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();
        resize(frame, 1100);

        expect(frame.sidebarFold.value).toBeNull();
        await frame.onListPanel("members");
        expect(frame.sidebarFold.value).toBe("folded");

        frame.closePanel();
        expect(frame.sidebarFold.value).toBeNull();
    });

    test("does not fold where all three fit, nor on a phone", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("members");

        resize(frame, 1168);
        expect(frame.sidebarFold.value).toBeNull();
        resize(frame, 1167);
        expect(frame.sidebarFold.value).toBe("folded");
        resize(frame, 600);
        expect(frame.sidebarFold.value).toBeNull();
    });

    test("the header's sidebar button opens it over the conversation, and choosing a conversation folds it again", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();
        resize(frame, 1100);
        await frame.onListPanel("threads");

        frame.onSidebarOver();
        expect(frame.sidebarFold.value).toBe("over");

        await frame.onSelect(volunteers);
        expect(frame.sidebarFold.value).toBe("folded");
        expect(frame.isSidebarHidden.value).toBe(true);
    });

    // A tablet's block has no room for a panel beside the conversation even with the sidebar
    // folded, so the panel is laid over the conversation as a sheet instead, under which the
    // conversation keeps its column beside the sidebar; folding the sidebar there would gain the
    // conversation nothing it could use.
    test("does not fold on a tablet, where the panel is laid over the conversation and the sidebar under the shade", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();
        resize(frame, 712);

        expect(frame.isPanelOver.value).toBe(true);
        expect(frame.isShadeShown.value).toBe(false);
        expect(frame.isMainInert.value).toBe(false);

        await frame.onListPanel("members");
        expect(frame.sidebarFold.value).toBeNull();
        expect(frame.isShadeShown.value).toBe(true);
        expect(frame.isMainInert.value).toBe(true);
        expect(frame.isSidebarInert.value).toBe(true);
        expect(frame.isSidebarHidden.value).toBe(false);
        expect(frame.isPanelInert.value).toBe(false);

        // the shade closes the panel, as it puts the sidebar's own sheet away
        frame.onShade();
        expect(frame.panelKind.value).toBeNull();
        expect(frame.isShadeShown.value).toBe(false);
        expect(frame.isMainInert.value).toBe(false);
        expect(frame.isSidebarInert.value).toBe(false);

        // from a panel and the conversation's least width the panel sits beside it again
        resize(frame, 872);
        expect(frame.isPanelOver.value).toBe(false);
        resize(frame, 390);
        expect(frame.isPanelOver.value).toBe(false);
    });

    // A pin's landing is in the conversation the sheet covers, so the sheet gives way to it, as
    // a phone's pane does; beside the conversation the list stays.
    test("a pin opened from the panel laid over the conversation closes the panel, and keeps it beside the conversation", async () => {
        mounted = mountFrame();
        const { frame, state, shell } = mounted;
        state.activeChannelId = team;
        await settle();
        (shell.pins.state as { channelId: string | null }).channelId = team;

        resize(frame, 1400);
        await frame.onListPanel("pins");
        await frame.onPinOpen(2);
        expect(frame.panelKind.value).toBe("pins");

        resize(frame, 712);
        await frame.onPinOpen(2);
        expect(frame.panelKind.value).toBeNull();
    });

    // The panel is laid over the conversation only where, beside it, the conversation would fall
    // under its least width beside a column. From the panel and that width together the sidebar
    // folds instead, as a laptop's does, and the conversation keeps that width beside the panel,
    // so a window of about 900px keeps a conversation to read. Both widths are the sheet's own.
    test("lays the panel over the conversation only below the panel and the conversation's least width beside a column, as the sheet names them, and folds the sidebar from there", async () => {
        mounted = mountFrame();
        const { frame, state, wrapper } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("members");

        resize(frame, 755);
        expect(frame.isPanelOver.value).toBe(true);
        expect(frame.sidebarFold.value).toBeNull();

        resize(frame, 756);
        expect(frame.isPanelOver.value).toBe(false);
        expect(frame.sidebarFold.value).toBe("folded");
        expect(frame.isShadeShown.value).toBe(false);
        expect(frame.isMainInert.value).toBe(false);
        expect(frame.isSidebarInert.value).toBe(true);

        // still a compact header, which needs the conversation's full least width
        resize(frame, 871);
        expect(frame.isPanelOver.value).toBe(false);
        expect(frame.isCompact.value).toBe(true);

        // the line moves with the sheet's widths: a 400px panel beside a 400px conversation
        const root = wrapper.element as HTMLElement;
        root.style.setProperty("--chat-w-panel", "400px");
        root.style.setProperty("--chat-w-conversation-min", "400px");
        resize(frame, 799);
        expect(frame.isPanelOver.value).toBe(true);
        resize(frame, 800);
        expect(frame.isPanelOver.value).toBe(false);
    });

    // Every landing in the conversation, a result's, a mention's, a link's, is made in the column
    // the sheet covers, so the sheet gives way to it, as a pin's does; beside the conversation
    // the panel stays to choose the next.
    test("a landing in the conversation closes the panel laid over it, and keeps it beside the conversation", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();

        resize(frame, 812);
        await frame.onListPanel("threads");
        await frame.landInConversation(team, 2);
        expect(frame.panelKind.value).toBe("threads");

        resize(frame, 712);
        // put away at once, before the landing's open, so focus never lands under the sheet
        const landing = frame.landInConversation(team, 3);
        expect(frame.panelKind.value).toBeNull();
        expect(frame.isMainInert.value).toBe(false);
        await landing;
    });

    test("a result opened from the search laid over the conversation closes it, and beside the conversation the results stay", async () => {
        mounted = mountFrame();
        const { frame, shell, state } = mounted;
        state.activeChannelId = team;
        await settle();

        resize(frame, 812);
        await frame.openSearch();
        searchFinds(shell, [{ channel_id: team, parent_id: null, message: { id: 2 } }]);
        frame.onSearchOpen(2);
        await settle();
        expect(frame.panelKind.value).toBe("search");

        resize(frame, 712);
        frame.onSearchOpen(2);
        await settle();
        expect(frame.panelKind.value).toBeNull();
    });

    // A quote in a reply that jumps to a message in the conversation lands beneath the sheet, so
    // the sheet gives way, as a phone's thread pane does.
    test("a quote in the thread laid over the conversation jumping to a message in the conversation closes the panel", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();
        resize(frame, 712);

        await frame.landOnReply({ channelId: team, rootId: 7, messageId: null });
        expect(frame.panelKind.value).toBe("thread");

        await frame.onJump(2, true);
        expect(frame.panelKind.value).toBeNull();
    });

    // A push's tap for a conversation brings it to the front: the sheet over it gives way, as a
    // phone's panel does; beside the conversation the panel stays.
    test("a push's tap for the open conversation closes the panel laid over it, and keeps it beside the conversation", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();

        resize(frame, 812);
        await frame.onListPanel("threads");
        frame.openPlace(team, null, null);
        await settle();
        expect(frame.panelKind.value).toBe("threads");

        resize(frame, 712);
        frame.openPlace(team, null, null);
        await settle();
        expect(frame.panelKind.value).toBeNull();
    });

    // The row chosen folds away with the sidebar and out of reach, so focus goes to the
    // message box, as it does when the sidebar remains visible.
    test("a conversation chosen from the sidebar over the conversation gives focus to its message box as the sidebar folds", async () => {
        mounted = mountFrame();
        const { frame, state, wrapper } = mounted;
        state.activeChannelId = team;
        await settle();
        resize(frame, 1100);
        await frame.onListPanel("threads");
        frame.onSidebarOver();
        await settle();
        (wrapper.get("[data-testid='browse-channels']").element as HTMLElement).focus();

        await frame.onSelect(volunteers);
        await settle();

        expect(frame.sidebarFold.value).toBe("folded");
        expect(state.activeChannelId).toBe(volunteers);
        expect(focused()).toBe("composer-input");
    });
});

describe("a full view", () => {
    test("takes the main column, the conversation left open underneath and out of view, and gives it back on close", async () => {
        mounted = mountFrame();
        const { frame, calls, state, wrapper } = mounted;
        state.activeChannelId = team;
        await settle();

        (wrapper.find("[data-testid='browse-channels']").element as HTMLElement).focus();
        await frame.openMainView("directory");

        expect(frame.mainView.value).toBe("directory");
        expect(calls).toEqual(["rooms.openDirectory"]);
        expect(state.activeChannelId).toBe(team);
        expect(state.hiddenPanes.conversation).toBe(true);
        expect(focused()).toBe("autofocus");

        frame.closeMainView();
        await settle();

        expect(frame.mainView.value).toBeNull();
        expect(calls).toEqual(["rooms.openDirectory", "rooms.closeDirectory"]);
        expect(state.hiddenPanes.conversation).toBe(false);
        expect(focused()).toBe("composer-input");
    });

    test("closed with no conversation under it gives focus back to what opened it", async () => {
        mounted = mountFrame();
        const { frame, wrapper } = mounted;
        (wrapper.find("[data-testid='browse-channels']").element as HTMLElement).focus();
        await frame.openMainView("directory");

        // the host draws a composer whether or not a conversation is open, so take it away
        wrapper.find("[data-testid='composer-input']").element.remove();
        frame.closeMainView();
        await settle();

        expect(focused()).toBe("browse-channels");
    });

    test("closes the open panel or thread as it opens", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.onListPanel("threads");

        await frame.openMainView("directory");

        expect(frame.panelKind.value).toBeNull();
        expect(calls).toEqual(["threads.openList", "threads.closeList", "rooms.openDirectory"]);
    });

    test("opening a room from it previews that room before it opens, closes the view and lands on Join", async () => {
        mounted = mountFrame();
        const { frame, calls, state, hasJoinBar } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openMainView("directory");
        hasJoinBar.value = true;

        await frame.openFromMainView(volunteers);
        await settle();

        expect(calls).toEqual(["rooms.openDirectory", `rooms.previewRoom:${volunteers}`, "rooms.closeDirectory", `selectChannel:${volunteers}`]);
        expect(frame.mainView.value).toBeNull();
        expect(state.activeChannelId).toBe(volunteers);
        expect(focused()).toBe("join-channel");
    });

    // The preview's end keeps the room on screen, so Open puts its room there before letting the
    // preview go, and the page the person just read is kept for the open to draw.
    test("opening a room from it puts the room on screen before the preview is let go", async () => {
        mounted = mountFrame();
        const { frame, shell, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openMainView("directory");
        frame.onPreview(volunteers);
        const select = shell.selectChannel as unknown as jest.Mock;
        const read = shell.readPreview as unknown as jest.Mock;
        select.mockImplementation(() => {
            state.activeChannelId = volunteers;
            return new Promise<void>(() => undefined);
        });
        let shownAtLetGo: string | null = null;
        read.mockImplementation(async (channelId: string | null) => {
            if (channelId === null) {
                shownAtLetGo = state.activeChannelId;
            }
        });

        void frame.openFromMainView(volunteers);
        await settle();

        expect(read).toHaveBeenLastCalledWith(null);
        expect(shownAtLetGo).toBe(volunteers);
    });

    test("opening the conversation already underneath from it still closes the view", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openMainView("directory");

        await frame.openFromMainView(team);

        expect(frame.mainView.value).toBeNull();
    });

    test("a sidebar row chosen closes it, the conversation underneath included", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openMainView("directory");

        await frame.onSelect(team);

        expect(frame.mainView.value).toBeNull();
        expect(calls).toContain("rooms.closeDirectory");
    });

    test("another conversation opening by any other way closes it", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openMainView("directory");

        Object.assign(state, { activeChannelId: volunteers, conversationChoice: { channelId: volunteers, position: "newest" } });
        await settle();

        expect(frame.mainView.value).toBeNull();
        expect(calls).toEqual(["rooms.openDirectory", "rooms.closeDirectory"]);
    });
});

// New message is the second full view: it takes the conversation's place as Browse channels does,
// begins afresh or with the person a profile card's Message chose, and lets go of the direct
// messages' New message whenever it closes, by its X or by any conversation opening.
describe("New message as a full view", () => {
    const anna = { person_alias_guid: "a0000002-0000-4000-8000-000000000000", nick_name: "Anna", last_name: "Reyes", avatar_url: null };

    test("takes the main column, beginning afresh, the conversation left open underneath and out of view", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();

        await frame.openMainView("newdm");

        expect(frame.mainView.value).toBe("newdm");
        expect(calls).toEqual(["directMessages.begin:"]);
        expect(state.activeChannelId).toBe(team);
        expect(state.hiddenPanes.conversation).toBe(true);
        expect(focused()).toBe("autofocus");
    });

    test("begins with the person chosen when a profile card's Message opens it", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;

        await frame.openMainView("newdm", [anna]);

        expect(frame.mainView.value).toBe("newdm");
        expect(calls).toEqual(["directMessages.begin:Anna"]);
    });

    test("closing it lets go of New message and gives the conversation back", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        state.activeChannelId = team;
        await settle();
        await frame.openMainView("newdm");

        frame.closeMainView();
        await settle();

        expect(frame.mainView.value).toBeNull();
        expect(calls).toEqual(["directMessages.begin:", "directMessages.close"]);
        expect(focused()).toBe("composer-input");
    });

    test("takes Browse channels' place, which closes first", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;
        await frame.openMainView("directory");

        await frame.openMainView("newdm");

        expect(frame.mainView.value).toBe("newdm");
        expect(calls).toEqual(["rooms.openDirectory", "rooms.closeDirectory", "directMessages.begin:"]);
    });

    test("Browse channels taking its place keeps New message, which comes back as it was and closes of itself", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;
        await frame.openMainView("newdm");

        await frame.openMainView("directory");
        frame.closeMainView();
        await settle();

        expect(frame.mainView.value).toBe("newdm");
        expect(calls).toEqual(["directMessages.begin:", "rooms.openDirectory", "rooms.closeDirectory"]);

        frame.closeMainView();
        expect(frame.mainView.value).toBeNull();
        expect(calls[calls.length - 1]).toBe("directMessages.close");
    });

    test("a conversation opening, as the first message's does, closes it", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        await frame.openMainView("newdm");

        Object.assign(state, { activeChannelId: volunteers, conversationChoice: { channelId: volunteers, position: "newest" } });
        await settle();

        expect(frame.mainView.value).toBeNull();
        expect(calls).toEqual(["directMessages.begin:", "directMessages.close"]);
    });

    test("on a phone, is the conversation pane with focus in its To field, and Back gives focus to what opened it", async () => {
        mounted = mountFrame();
        const { frame, wrapper, calls } = mounted;
        resize(frame, 390);
        (wrapper.find("[data-testid='browse-channels']").element as HTMLElement).focus();

        await frame.openMainView("newdm");
        expect(calls).toEqual(["directMessages.begin:"]);
        expect(frame.pane.value).toBe("conversation");
        expect(focused()).toBe("autofocus");

        await frame.onBack();
        expect(frame.pane.value).toBe("list");
        expect(focused()).toBe("browse-channels");
    });

    test("on a phone, Browse channels takes no first focus, which would raise the keyboard over its list", async () => {
        mounted = mountFrame();
        const { frame, wrapper } = mounted;
        resize(frame, 390);
        (wrapper.find("[data-testid='browse-channels']").element as HTMLElement).focus();

        await frame.openMainView("directory");

        expect(frame.pane.value).toBe("conversation");
        expect(focused()).not.toBe("autofocus");
    });
});

// Add people, wherever it is asked from: a channel or a group opens its dialog. Rock keeps a
// conversation of two as it is, so it has no Add people and nothing opens there.
describe("Add people", () => {
    test("in a channel or a group opens the dialog", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;

        await frame.openAddPeople(team);

        expect(calls).toEqual(["members.openAdd"]);
        expect(frame.mainView.value).toBeNull();
    });

    test("in a conversation of two opens nothing", async () => {
        mounted = mountFrame();
        const { frame, calls } = mounted;

        await frame.openAddPeople(pairWithAnna);

        expect(calls).toEqual([]);
        expect(frame.mainView.value).toBeNull();
    });
});

describe("on a phone", () => {
    test("the pane in front follows both the full view and the panel", async () => {
        mounted = mountFrame();
        const { frame, calls, state } = mounted;
        resize(frame, 390);
        await settle();
        expect(frame.pane.value).toBe("list");

        // Browse channels is the conversation pane, with nothing open under it
        await frame.openMainView("directory");
        expect(frame.pane.value).toBe("conversation");
        expect(frame.isSidebarHidden.value).toBe(true);

        // Back shows the list, the view kept behind it, and Browse brings the same view forward
        await frame.onBack();
        expect(frame.pane.value).toBe("list");
        expect(frame.mainView.value).toBe("directory");
        await frame.openMainView("directory");
        expect(frame.pane.value).toBe("conversation");
        expect(calls.filter(c => c === "rooms.openDirectory")).toHaveLength(1);

        // a room opened from it is the conversation pane
        await frame.openFromMainView(volunteers);
        await settle();
        expect(frame.pane.value).toBe("conversation");
        expect(state.activeChannelId).toBe(volunteers);

        // a panel comes over it, and the view opening again takes the panel's place
        await frame.onListPanel("threads");
        expect(frame.pane.value).toBe("panel");
        await frame.openMainView("directory");
        expect(frame.pane.value).toBe("conversation");
        expect(frame.panelKind.value).toBeNull();
    });

    test("Back from the full view gives focus to the Browse row it was opened from", async () => {
        mounted = mountFrame();
        const { frame, wrapper } = mounted;
        resize(frame, 390);
        (wrapper.find("[data-testid='browse-channels']").element as HTMLElement).focus();
        await frame.openMainView("directory");

        await frame.onBack();

        expect(focused()).toBe("browse-channels");
    });

    test("no field is focused on its own as the view opens, which would raise the keyboard", async () => {
        mounted = mountFrame();
        const { frame } = mounted;
        resize(frame, 390);

        await frame.openMainView("directory");

        expect(focused()).not.toBe("autofocus");
    });
});

// A panel or pane is still sliding in when focus is put inside it. A focus that scrolls would
// scroll the clipping box around it, the panel column growing from 0px or the frame with a phone's
// pane waiting off to its right, which drags the content in from the edge instead of letting it
// slide. jsdom does not scroll, so these cells pin the focus call that keeps the box still.
describe("focus into what is opening", () => {
    /** Each focus the frame makes from here on, by the element's test id and the options it passed. */
    function recordFocus(): Array<{ target: string | null, options: FocusOptions | undefined }> {
        const focuses: Array<{ target: string | null, options: FocusOptions | undefined }> = [];
        const focus = HTMLElement.prototype.focus;
        jest.spyOn(HTMLElement.prototype, "focus").mockImplementation(function (this: HTMLElement, options?: FocusOptions) {
            focuses.push({ target: this.getAttribute("data-testid") ?? (this.hasAttribute("data-autofocus") ? "autofocus" : null), options });
            focus.call(this, options);
        });

        return focuses;
    }

    afterEach(() => {
        jest.restoreAllMocks();
    });

    test.each(["threads", "mentions", "members"] as const)("the %s list's first control takes focus without scrolling the opening column", async kind => {
        mounted = mountFrame();
        const { frame, state, hasPanelField } = mounted;
        state.activeChannelId = team;
        hasPanelField.value = true;
        await settle();
        const focuses = recordFocus();

        await frame.onListPanel(kind);

        expect(focuses).toEqual([{ target: "panel-field", options: { preventScroll: true } }]);
    });

    test.each(["threads", "mentions", "members"] as const)("the %s list with no control yet puts focus on its X without scrolling the opening column", async kind => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        state.activeChannelId = team;
        await settle();
        const focuses = recordFocus();

        await frame.onListPanel(kind);

        expect(focuses).toEqual([{ target: "panel-close", options: { preventScroll: true } }]);
        expect(focused()).toBe("panel-close");
    });

    test("on a phone, a list opened as the panel pane takes focus without scrolling the frame", async () => {
        mounted = mountFrame();
        const { frame, state } = mounted;
        resize(frame, 390);
        state.activeChannelId = team;
        await settle();
        const focuses = recordFocus();

        await frame.onListPanel("threads");

        expect(frame.pane.value).toBe("panel");
        expect(focuses).toEqual([{ target: "panel-close", options: { preventScroll: true } }]);
    });

    test("on a phone, a row's conversation sliding in takes focus at its title without scrolling the frame", async () => {
        mounted = mountFrame();
        const { frame } = mounted;
        resize(frame, 390);
        await settle();
        const focuses = recordFocus();

        await frame.onSelect(team);

        expect(focuses).toEqual([{ target: "header-title", options: { preventScroll: true } }]);
    });

    test.each([[false, "directory"], [false, "newdm"], [true, "newdm"]] as const)("a full view opening (phone %s, %s) takes focus without scrolling what holds it", async (isPhone, kind) => {
        mounted = mountFrame();
        const { frame } = mounted;
        resize(frame, isPhone ? 390 : 1200);
        await settle();
        const focuses = recordFocus();

        await frame.openMainView(kind);

        expect(focuses).toEqual([{ target: "autofocus", options: { preventScroll: true } }]);
    });
});

// One helper puts focus on the first stop of an order that is drawn, each found by its own mark,
// so no lookup reads a test id. A phone skips the composer, whose focus would raise the keyboard.
// The host here draws its stops with their marks alone, as nothing in production is found by a test id.
describe("the one focus helper", () => {
    type Drawn = { join: boolean, composer: boolean, threadsButton: boolean, more: boolean, message: boolean, summary: boolean, isSidebarInert: boolean };

    function mountMarked(): { frame: Frame, state: ReturnType<typeof fakeShell>["state"], wrapper: VueWrapper, drawn: Drawn } {
        const { shell, state } = fakeShell([]);
        const drawn = reactive<Drawn>({ join: false, composer: true, threadsButton: true, more: false, message: true, summary: true, isSidebarInert: false });
        let frame!: Frame;

        const Host = defineComponent({
            setup() {
                const rootElement = ref<HTMLElement>();
                frame = useFrameView({
                    shell: shallowRef(shell),
                    activeChannelId: computed(() => state.activeChannelId),
                    rootElement,
                    linkedReply: null,
                    campuses: [],
                    showNotice: () => undefined
                });

                // the frame notes the column focus comes into, as the block's frame does
                return () => h("div", { ref: rootElement, onFocusin: frame.onFocusIn }, [
                    // the sidebar's head, out of reach as a phone's list behind the conversation is
                    h("div", { inert: drawn.isSidebarInert || undefined }, [
                        h("button", { "data-focus-stop": "activity-button" }, "Activity"),
                        h("button", { "data-focus-stop": "new-message" }, "New message")
                    ]),
                    h("section", { ref: frame.mainElement }, [
                        h("b", { tabindex: -1, "data-focus-stop": "header" }, "Title"),
                        drawn.threadsButton ? h("button", { "data-focus-stop": "threads-button" }, "Threads") : null,
                        drawn.more ? h("span", { "data-focus-stop": "more" }, [h("button", "More")]) : null,
                        // A message lives in the feed, which what the drawer's close gives focus to must be in view of.
                        h("div", { "data-chat-scroller": "" }, [
                            drawn.message
                                ? h("div", { "data-message-id": "40", tabindex: -1 }, [drawn.summary ? h("button", { "data-focus-stop": "thread-summary" }, "3 replies") : null])
                                : null
                        ]),
                        drawn.join ? h("button", { "data-focus-stop": "join" }, "Join channel") : null,
                        drawn.composer ? h("div", { contenteditable: "true", tabindex: 0, "data-focus-stop": "composer" }) : null,
                        frame.mainView.value ? h("div", { ref: frame.mainViewElement }, [h("input", { "data-autofocus": "" })]) : null
                    ]),
                    h("aside", { ref: frame.panelElement }, [h("button", { "data-focus-stop": "panel-close" }, "Close")])
                ]);
            }
        });

        const wrapper = mount(Host, { attachTo: document.body });
        mounted = { frame, calls: [], state, wrapper, hasJoinBar: { value: false }, hasPanelField: { value: false }, hasPanelRow: { value: false } };
        return { frame, state, wrapper, drawn };
    }

    /** The stop focus is on, by its mark, or the header or the root message it fell back to. */
    function focusedStop(): string | null {
        const active = document.activeElement;
        if (!active || active === document.body) {
            return null;
        }

        return active.closest("[data-focus-stop]")?.getAttribute("data-focus-stop")
            ?? (active.hasAttribute("data-message-id") ? "message" : null);
    }

    test("focuses Join when drawn, the composer on desktop when not, the header otherwise, and on a phone skips the composer", async () => {
        const { frame, drawn } = mountMarked();
        drawn.join = true;
        await nextTick();

        frame.focusStop(["join", "composer", "header"]);
        expect(focusedStop()).toBe("join");

        drawn.join = false;
        await nextTick();
        frame.focusStop(["join", "composer", "header"]);
        expect(focusedStop()).toBe("composer");

        resize(frame, 390);
        frame.focusStop(["join", "composer", "header"]);
        expect(focusedStop()).toBe("header");

        resize(frame, 1200);
        drawn.composer = false;
        await nextTick();
        frame.focusStop(["join", "composer", "header"]);
        expect(focusedStop()).toBe("header");
    });

    // A place that cannot hold focus, as a plain box with no tabindex, is not where focus went: the
    // helper says so and goes on down the order, so a caller never reads a focus that did not take.
    test("returns an element only when focus took there, else goes on down the order", async () => {
        const { frame, wrapper } = mountMarked();
        await nextTick();
        const plain = document.createElement("div");
        wrapper.element.appendChild(plain);

        expect(frame.focusStop([plain])).toBeNull();

        const focused = frame.focusStop([plain, "header"]);
        expect(focused).toBe(document.activeElement);
        expect(focusedStop()).toBe("header");
        plain.remove();
    });

    test("a room opened from a full view lands on Join, else the composer on desktop, else the title", async () => {
        const { frame, state, drawn } = mountMarked();
        state.activeChannelId = team;
        await settle();

        drawn.join = true;
        await frame.openMainView("directory");
        await frame.openFromMainView(volunteers);
        await settle();
        expect(focusedStop()).toBe("join");

        drawn.join = false;
        await frame.openMainView("directory");
        await frame.openFromMainView(team);
        await settle();
        expect(focusedStop()).toBe("composer");

        resize(frame, 390);
        await frame.openMainView("directory");
        await frame.openFromMainView(volunteers);
        await settle();
        expect(focusedStop()).toBe("header");
    });

    test("a full view closing gives focus to the composer, else what opened it, else the title", async () => {
        const { frame, state, wrapper, drawn } = mountMarked();
        state.activeChannelId = team;
        await settle();
        const newMessage = wrapper.get("[data-focus-stop='new-message']").element as HTMLElement;

        newMessage.focus();
        await frame.openMainView("newdm");
        frame.closeMainView();
        await settle();
        expect(focusedStop()).toBe("composer");

        drawn.composer = false;
        newMessage.focus();
        await frame.openMainView("newdm");
        frame.closeMainView();
        await settle();
        expect(focusedStop()).toBe("new-message");

        newMessage.focus();
        await frame.openMainView("newdm");
        newMessage.remove();
        frame.closeMainView();
        await settle();
        expect(focusedStop()).toBe("header");
    });

    test("a panel closing gives focus to the header button that opened it, else More, else the title", async () => {
        const { frame, state, drawn } = mountMarked();
        state.activeChannelId = team;
        await settle();

        await frame.onListPanel("threads");
        frame.closePanel();
        await settle();
        expect(focusedStop()).toBe("threads-button");

        drawn.threadsButton = false;
        drawn.more = true;
        await frame.onListPanel("threads");
        frame.closePanel();
        await settle();
        expect(focusedStop()).toBe("more");

        drawn.more = false;
        await frame.onListPanel("threads");
        frame.closePanel();
        await settle();
        expect(focusedStop()).toBe("header");
    });

    // A stop in a pane out of reach, as the list behind a phone's conversation, cannot take focus,
    // so the order goes on past it rather than ending on a focus that silently fails.
    test("passes over a stop in a pane out of reach and goes on down its order", async () => {
        const { frame, state, drawn } = mountMarked();
        state.activeChannelId = team;
        drawn.more = true;
        await settle();

        frame.focusStop(["activity-button", "more", "header"]);
        expect(focusedStop()).toBe("activity-button");

        drawn.isSidebarInert = true;
        await nextTick();
        frame.focusStop(["activity-button", "more", "header"]);
        expect(focusedStop()).toBe("more");

        drawn.more = false;
        await nextTick();
        frame.focusStop(["activity-button", "more", "header"]);
        expect(focusedStop()).toBe("header");
    });

    test("a drawer closing gives focus to the root's thread pill, else the root message, else the title", async () => {
        const { frame, state, drawn } = mountMarked();
        state.activeChannelId = team;
        await settle();

        await frame.openThreadDrawer(team, 40, null);
        frame.closeThreadDrawer();
        await settle();
        expect(focusedStop()).toBe("thread-summary");

        drawn.summary = false;
        await frame.openThreadDrawer(team, 40, null);
        frame.closeThreadDrawer();
        await settle();
        expect(focusedStop()).toBe("message");

        drawn.message = false;
        await frame.openThreadDrawer(team, 40, null);
        frame.closeThreadDrawer();
        await settle();
        expect(focusedStop()).toBe("header");
    });
});
