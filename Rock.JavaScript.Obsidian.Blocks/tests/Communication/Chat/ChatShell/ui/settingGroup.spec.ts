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
// A settings group: its label over a rounded group of rows. A group that is a list of people is a
// list, and a row taken out of it leaves by the Leave motion: it fades and shrinks where it stands,
// still holding its place, and only once it has gone does the box close and the rows below glide
// up by the list's one move. The last row's going is told, so an empty list's words follow it.
import { mount } from "@vue/test-utils";
import { defineComponent, h, nextTick, ref, TransitionGroup } from "vue";
import SettingGroup from "../../../../../src/Communication/Chat/ChatShell/ui/settingGroup.partial.obs";
import SettingRow from "../../../../../src/Communication/Chat/ChatShell/ui/settingRow.partial.obs";
import { provideSurfacePages, SurfacePages } from "../../../../../src/Communication/Chat/ChatShell/ui/surfacePages.partial";
import { providedSession } from "../sessionShapes";
import { ruleOf, styleOf } from "./partStyle";

/** A list group of named rows, the names its own to change. */
function mountList(names: string[]): { names: ReturnType<typeof ref<string[]>>, wrapper: ReturnType<typeof mount> } {
    const shown = ref(names);
    const wrapper = mount(defineComponent({
        setup: () => () => h(SettingGroup, { label: "Blocked people", isList: true }, {
            default: () => shown.value!.map(name => h(SettingRow, { key: name, title: name, "data-name": name }))
        })
    }), { global: { stubs: { transition: false, "transition-group": false } } });

    return { names: shown, wrapper };
}

describe("a settings group", () => {
    test("a list group is a list, its rows its items", () => {
        const { wrapper } = mountList(["Sam", "Ben"]);

        const list = wrapper.get("[role='list']");
        expect(list.classes()).toContain("chat-sg");
        expect(list.findAll("[data-name]").every(row => row.attributes("role") === "listitem")).toBe(true);
    });

    // The rows below glide by the list's one move only once a row has gone, so the transition group
    // moves nothing of itself: a row whose ask opens or closes as it starts to leave neither glides
    // itself nor sets the rows below gliding while it fades.
    test("a row taken out of a list leaves by the Leave motion, the transition group moving nothing of itself", async () => {
        const { names, wrapper } = mountList(["Sam", "Ben", "Ana"]);

        expect(wrapper.getComponent(TransitionGroup).props("moveClass")).toBeUndefined();

        names.value = ["Ben", "Ana"];
        await nextTick();

        const leaving = wrapper.get("[data-name='Sam']");
        expect(leaving.classes()).toContain("is-leaving");
    });

    test("holds its leaving rows inside it while they fade", () => {
        expect(ruleOf(styleOf("settingGroup.partial.obs"), ".chat-sg")).toMatch(/position:\s*relative/);
    });

    // Its rows are its width, so it is what they measure to say whether a choice stands beside its
    // words or under them, wherever the group is drawn and whatever the screen.
    test("is the width its rows measure themselves by", () => {
        expect(ruleOf(styleOf("settingGroup.partial.obs"), ".chat-sg")).toMatch(/container:\s*chat-sg\s*\/\s*inline-size;/);
    });

    describe("the Leave motion's order", () => {
        /** A browser's layout in one respect: each row 44 px tall, stacked from the group's top. */
        const rowHeight = 44;

        beforeEach(() => {
            jest.spyOn(HTMLElement.prototype, "offsetTop", "get").mockImplementation(function (this: HTMLElement) {
                return Array.from(this.parentElement?.children ?? []).indexOf(this) * rowHeight;
            });
        });

        afterEach(() => {
            jest.restoreAllMocks();
        });

        /** Waits out a leave: Vue ends it a frame after its last class goes on. */
        async function leaveEnds(): Promise<void> {
            for (let frame = 0; frame < 3; frame++) {
                await new Promise<void>(resolve => requestAnimationFrame(() => resolve()));
            }
            await nextTick();
        }

        function rowOf(wrapper: ReturnType<typeof mount>, name: string): HTMLElement | null {
            return wrapper.element.querySelector<HTMLElement>(`[data-name='${name}']`);
        }

        test("a middle row fades holding its place, and only once it has gone do the rows below glide up", async () => {
            const { names, wrapper } = mountList(["Sam", "Ben", "Ana"]);

            names.value = ["Sam", "Ana"];
            await nextTick();
            // while it fades it is still a row of the list, and nothing has moved
            expect(rowOf(wrapper, "Ben")?.classList).toContain("is-leaving");
            expect(rowOf(wrapper, "Ana")?.classList).not.toContain("chat-move");

            await leaveEnds();
            expect(rowOf(wrapper, "Ben")).toBeNull();
            expect(rowOf(wrapper, "Ana")?.classList).toContain("chat-move");
            expect(rowOf(wrapper, "Sam")?.classList).not.toContain("chat-move");
            expect(wrapper.getComponent(SettingGroup).emitted("empty")).toBeUndefined();
        });

        test("the last row fades holding its place, and nothing glides once it has gone", async () => {
            const { names, wrapper } = mountList(["Sam", "Ben", "Ana"]);

            names.value = ["Sam", "Ben"];
            await nextTick();
            expect(rowOf(wrapper, "Ana")?.classList).toContain("is-leaving");

            await leaveEnds();
            expect(rowOf(wrapper, "Ana")).toBeNull();
            expect(wrapper.element.querySelectorAll(".chat-move")).toHaveLength(0);
            expect(wrapper.getComponent(SettingGroup).emitted("empty")).toBeUndefined();
        });

        test("the only row fades holding its place, and the list says it is empty only once it has gone", async () => {
            const { names, wrapper } = mountList(["Sam"]);

            names.value = [];
            await nextTick();
            expect(rowOf(wrapper, "Sam")?.classList).toContain("is-leaving");
            expect(wrapper.getComponent(SettingGroup).emitted("empty")).toBeUndefined();

            await leaveEnds();
            expect(rowOf(wrapper, "Sam")).toBeNull();
            expect(wrapper.getComponent(SettingGroup).emitted("empty")).toHaveLength(1);
        });

        // A sheet held at the screen's bottom glides its own edge as its content closes, over the
        // same move, so the rows below hold on the screen while the edge and the rows above come
        // down. The surface owns that screen motion; the list measures its rows in its own box
        // alone, and the rows below glide up in it however the list's top moves on the screen.
        test("in a surface held at its bottom, the rows below a row that has gone glide up in the list, whatever its top does on the screen", async () => {
            const { names, wrapper } = mountList(["Sam", "Ben", "Ana"]);
            const list = wrapper.get("[role='list']").element as HTMLElement;
            jest.spyOn(list, "getBoundingClientRect").mockImplementation(() => {
                const top = 500 + (3 - list.children.length) * rowHeight;
                return { x: 0, y: top, left: 0, top, right: 300, bottom: top + list.children.length * rowHeight, width: 300, height: list.children.length * rowHeight, toJSON: () => ({}) } as DOMRect;
            });

            names.value = ["Sam", "Ana"];
            await nextTick();
            await leaveEnds();

            expect(rowOf(wrapper, "Ben")).toBeNull();
            expect(rowOf(wrapper, "Ana")?.classList).toContain("chat-move");
            expect(rowOf(wrapper, "Sam")?.classList).not.toContain("chat-move");
        });

        // The list draws its own closing, so it tells the surface it stands in; the surface glides
        // its edge only with a move its content says it draws, and sets every other change at once.
        test("tells the surface it stands in that its box closes by its own move, once a row has gone and not while it fades", async () => {
            let pages: SurfacePages | null = null;
            const shown = ref(["Sam", "Ben", "Ana"]);
            mount(defineComponent({
                setup() {
                    pages = provideSurfacePages({ isOpen: () => true, surface: () => undefined });
                    return () => h(SettingGroup, { label: "Blocked people", isList: true }, {
                        default: () => shown.value.map(name => h(SettingRow, { key: name, title: name, "data-name": name }))
                    });
                }
            }), { global: { provide: { ...providedSession({ isPhone: true }) }, stubs: { transition: false, "transition-group": false } } });
            const followMove = jest.spyOn(pages as unknown as SurfacePages, "followMove");

            shown.value = ["Sam", "Ana"];
            await nextTick();
            expect(followMove).not.toHaveBeenCalled();

            await leaveEnds();
            expect(followMove).toHaveBeenCalledTimes(1);
        });

        describe("on a page busy with other work", () => {
            /** The leaving row's fade, which the test ends, or cuts short, when it chooses. */
            let fade: { end: () => void, cut: () => void };

            beforeEach(() => {
                // A browser reads the Leave motion's fade on a leaving row, as settingRow draws it.
                const computed = window.getComputedStyle.bind(window);
                jest.spyOn(window, "getComputedStyle").mockImplementation((element: Element) => {
                    const style = computed(element);
                    if (!element.classList.contains("is-leaving")) {
                        return style;
                    }
                    const fadeStyle: Record<string, string> = { transitionProperty: "opacity, transform", transitionDuration: "0.12s, 0.12s", transitionDelay: "0s, 0s" };
                    return new Proxy(style, {
                        get: (target, name) => typeof name === "string" && name in fadeStyle ? fadeStyle[name] : Reflect.get(target, name)
                    });
                });

                // The fade's own animation, whose first frame a busy page draws only after its work,
                // so it ends as long after the end class goes on as the test says.
                const finished = new Promise<void>((resolve, reject) => {
                    fade = { end: resolve, cut: () => reject(new DOMException("The fade was cut short", "AbortError")) };
                });
                finished.catch(() => undefined);
                Object.defineProperty(HTMLElement.prototype, "getAnimations", {
                    configurable: true,
                    value: function (this: HTMLElement) {
                        return this.classList.contains("is-left") ? [{ finished }] : [];
                    }
                });
            });

            afterEach(() => {
                delete (HTMLElement.prototype as Partial<HTMLElement>).getAnimations;
            });

            /** Waits as long as the fade takes and more, with the fade not yet drawn to its end. */
            async function longerThanTheFade(): Promise<void> {
                await new Promise<void>(resolve => setTimeout(resolve, 200));
                await nextTick();
            }

            // A busy page, such as one redrawing a conversation that an unblock reads again, draws
            // the fade's first frame late. A row taken away by the clock rather than by its fade
            // went with its fade cut short, or with no fade seen at all.
            test("a row stays until its own fade has played to its end, however late the page starts drawing it", async () => {
                const { names, wrapper } = mountList(["Sam", "Ben", "Ana"]);

                names.value = ["Sam", "Ana"];
                await nextTick();
                await longerThanTheFade();
                expect(rowOf(wrapper, "Ben")?.classList).toContain("is-left");
                expect(rowOf(wrapper, "Ana")?.classList).not.toContain("chat-move");

                fade.end();
                await leaveEnds();
                expect(rowOf(wrapper, "Ben")).toBeNull();
                expect(rowOf(wrapper, "Ana")?.classList).toContain("chat-move");
            });

            test("a row whose fade is cut short still goes, and the rows below still glide up", async () => {
                const { names, wrapper } = mountList(["Sam", "Ben", "Ana"]);

                names.value = ["Sam", "Ana"];
                await nextTick();
                await leaveEnds();
                fade.cut();
                await leaveEnds();

                expect(rowOf(wrapper, "Ben")).toBeNull();
                expect(rowOf(wrapper, "Ana")?.classList).toContain("chat-move");
            });

            test("the only row's going is told once its own fade has ended, not before", async () => {
                const { names, wrapper } = mountList(["Sam"]);

                names.value = [];
                await nextTick();
                await longerThanTheFade();
                expect(wrapper.getComponent(SettingGroup).emitted("empty")).toBeUndefined();

                fade.end();
                await leaveEnds();
                expect(rowOf(wrapper, "Sam")).toBeNull();
                expect(wrapper.getComponent(SettingGroup).emitted("empty")).toHaveLength(1);
            });
        });

        // Where less motion is asked for, the move takes no time and no transition ever ends, so a
        // row given the move would keep its class and its listener for good. The rows below simply
        // stand in their new places.
        test("where less motion is asked for, the rows below stand in their places with no move left on them", async () => {
            const matchMedia = window.matchMedia;
            window.matchMedia = ((query: string) => ({ media: query, matches: query === "(prefers-reduced-motion: reduce)" })) as unknown as typeof window.matchMedia;
            const listening = jest.spyOn(HTMLElement.prototype, "addEventListener");
            try {
                const { names, wrapper } = mountList(["Sam", "Ben", "Ana"]);

                names.value = ["Sam", "Ana"];
                await nextTick();
                await leaveEnds();

                const ana = rowOf(wrapper, "Ana") as HTMLElement;
                expect(ana.classList).not.toContain("chat-move");
                expect(ana.style.transform).toBe("");
                expect(ana.style.transition).toBe("");
                // the leaving row's own fade listens for its end; the row that stayed must not
                const anaListens = listening.mock.calls.filter(([type], call) => type === "transitionend" && listening.mock.contexts[call] === ana);
                expect(anaListens).toHaveLength(0);
            }
            finally {
                window.matchMedia = matchMedia;
            }
        });
    });

    // A group spaces itself from what comes before it, so a page that opens on a group, as Blocked
    // people does, starts at the surface's own padding rather than a gap twice as tall.
    test("keeps its space above only after something else, none at the top of what holds it", () => {
        const style = styleOf("settingGroup.partial.obs");

        expect(ruleOf(style, ".chat-sg-sec")).not.toMatch(/margin-top/);
        // 16px unless the surface sets its own, as the settings window's sections do
        expect(ruleOf(style, ".chat-sg-sec:not(:first-child)")).toMatch(/margin-top:\s*var\(--chat-sg-gap, 16px\)/);
    });
});
