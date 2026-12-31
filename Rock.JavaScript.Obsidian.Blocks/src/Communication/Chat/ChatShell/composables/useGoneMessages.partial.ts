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
// What a view of messages does as one is deleted: the conversation's feed, the thread's drawer and
// a bot's posts alike. Which messages are drawn is one rule, isGone, with one exception in chat: a
// message the reader is still editing stays, saying it was deleted, until they close their words.
//
// A row that goes closes up. It fades where it stood while the rows around it take their new places
// at once, and the room it leaves closes over the block's base time: the row above it holds that
// room under itself and gives it up, so what follows moves by layout alone and a reader at the
// newest message is kept there by the view's own follow. A row off screen, or with less motion
// asked for, is simply gone, and either way the reader's place is kept.
import { computed, ComputedRef, inject, nextTick, onBeforeUnmount, Ref, watch } from "vue";
import { isGone } from "../heldMessage.partial";
import { TimelineMessage } from "../types.partial";
import { tokenDuration } from "../ui/brand.partial";
import { isMotionReduced } from "../ui/viewport.partial";
import { editTextsKey } from "./useMessageActions.partial";
import { NewestEnd, topIn } from "./useNewestEnd.partial";

/** What a view hands over to have its deleted messages close up. */
export type GoneMessagesOptions = {
    /** Every message the view holds, a gone one included. */
    held: () => readonly TimelineMessage[];

    /** The box that holds what the view draws. */
    content: Ref<HTMLElement | null>;

    scroller: () => HTMLElement | null;

    /** The view's reader, whose place is kept. */
    reader: NewestEnd;

    /** The rows are drawn without the ones that went, some of them afresh in another group. */
    onClosed?: () => void;

    /** The keyboard was on a row that went and no row is left to take it. */
    onFocusLost?: () => void;
};

/** What a message's row carries its id in, in the feed and the drawer alike. */
const idAttribute = "data-message-id";

/** A place in the view a gap is measured from: a message's row, a day's pill or a divider. */
type Mark = { key: string, element: HTMLElement, top: number, bottom: number };

/** The two marks that stay round what went. */
type Gap = { above: Mark | null, below: Mark | null };

const markSelector = "[data-row-key], [data-mark-key]";
const closeId = "chat-gone-close";

const keyOf = (element: HTMLElement): string => element.dataset.rowKey ?? `mark:${element.dataset.markKey}`;

/**
 * The row standing at a message's place once it has gone: the first after it, else the last before.
 *
 * @param place Where the rows are drawn.
 * @param messageId The message that went.
 *
 * @returns The row, or null when none is drawn.
 */
export function rowBeside(place: HTMLElement | null | undefined, messageId: number): HTMLElement | null {
    const rows = [...place?.querySelectorAll<HTMLElement>(`[${idAttribute}]`) ?? []];
    return rows.find(row => Number(row.getAttribute(idAttribute)) > messageId) ?? rows[rows.length - 1] ?? null;
}

/**
 * The messages a view draws of those it holds. The same list when none is gone, so a view with
 * nothing deleted draws exactly what it holds.
 *
 * @param held Every message the view holds.
 *
 * @returns The messages drawn, in the order held.
 */
export function useDrawnMessages(held: () => TimelineMessage[]): ComputedRef<TimelineMessage[]> {
    const edits = inject(editTextsKey, null);
    const isDrawn = (message: TimelineMessage): boolean => !isGone(message) || typeof edits?.keptEditText(message.id) === "string";

    return computed(() => {
        const messages = held();
        return messages.every(isDrawn) ? messages : messages.filter(isDrawn);
    });
}

/**
 * Closes a view up over the messages that go while it is open.
 *
 * @param drawn The messages the view draws, from useDrawnMessages.
 * @param options What the view hands over.
 */
export function useGoneMessages(drawn: ComputedRef<TimelineMessage[]>, options: GoneMessagesOptions): void {
    const { content, reader } = options;

    /** The rows fading out, each taken off the page as its fade ends. */
    const fading = new Set<HTMLElement>();

    /** The messages held and not drawn, as one value, so only one going or coming back is heard. */
    const goneIds = (): string => {
        const messages = options.held();
        if (drawn.value.length === messages.length) {
            return "";
        }
        const shown = new Set(drawn.value.map(message => message.id));
        return messages.filter(message => !shown.has(message.id)).map(message => message.id).join();
    };

    function marksIn(box: HTMLElement, scroller: HTMLElement): Mark[] {
        return [...box.querySelectorAll<HTMLElement>(markSelector)].map(element => {
            const top = topIn(scroller, element);
            return { key: keyOf(element), element, top, bottom: top + element.offsetHeight };
        });
    }

    /**
     * How much two marks and what is between them take as laid out now, from the content's own edge
     * where there is no mark. Their own heights count: as the rows join one group the one above can
     * give up its time and the one below its name, and neither one's words may move for that.
     */
    function roomOf(gap: Gap, box: HTMLElement, scroller: HTMLElement): number {
        const top = topIn(scroller, box);
        return (gap.below ? topIn(scroller, gap.below.element) + gap.below.element.offsetHeight : top + box.offsetHeight)
            - (gap.above ? topIn(scroller, gap.above.element) : top);
    }

    /**
     * A row's picture where it stands, for its fade, in a copy of the group that places it. It is
     * nobody's row: every mark a view finds a row or a part by is taken off it.
     */
    function pictureOf(row: HTMLElement, box: HTMLElement, scroller: HTMLElement): HTMLElement {
        const group = row.closest<HTMLElement>(".chat-grp");
        const picture = row.cloneNode(true) as HTMLElement;
        picture.querySelectorAll(".chat-tools-dock").forEach(dock => dock.remove());
        for (const element of [picture, ...picture.querySelectorAll<HTMLElement>("*")]) {
            // a copy would play its row's own entrance or ring from the start
            element.style.animation = "none";
            for (const name of element.getAttributeNames()) {
                if (name === "id" || name === "tabindex" || (name.startsWith("data-") && !name.startsWith("data-v-"))) {
                    element.removeAttribute(name);
                }
            }
        }

        const holder = group ? group.cloneNode(false) as HTMLElement : picture;
        if (group) {
            holder.append(picture);
        }
        const stands = group ?? row;
        Object.assign(holder.style, {
            position: "absolute",
            top: `${topIn(scroller, row) - topIn(scroller, box)}px`,
            left: `${stands.getBoundingClientRect().left - box.getBoundingClientRect().left}px`,
            width: `${stands.offsetWidth}px`,
            margin: "0",
            pointerEvents: "none"
        });
        holder.setAttribute("aria-hidden", "true");
        holder.setAttribute("inert", "");
        return holder;
    }

    function fade(picture: HTMLElement, box: HTMLElement): void {
        const motion = picture.animate?.([{ opacity: 1 }, { opacity: 0 }], { duration: tokenDuration(box, "--chat-t-fast", 0), easing: "linear", id: "chat-gone-fade" });
        if (!motion) {
            return;
        }
        const finish = (): void => {
            fading.delete(picture);
            picture.remove();
        };
        fading.add(picture);
        motion.onfinish = finish;
        motion.oncancel = finish;
        box.append(picture);
    }

    /**
     * Gives the room a row left back to it and closes it: held under the row above, or over the row
     * below where none is above. The room is put where the row stood by measuring, since the margins
     * of a pill and the group under it share one space.
     */
    function close(gap: Gap, was: number, box: HTMLElement, scroller: HTMLElement): void {
        const side = gap.above ? "marginBottom" : "marginTop";
        const element = (gap.above ?? gap.below)?.element;
        const left = was - roomOf(gap, box, scroller);
        if (!element || left < 1 || typeof element.animate !== "function") {
            return;
        }

        const base = parseFloat(getComputedStyle(element)[side]) || 0;
        const kept = element.style[side];
        element.style[side] = `${base + left}px`;
        const start = base + left + Math.max(0, was - roomOf(gap, box, scroller));
        element.style[side] = kept;
        element.animate([{ [side]: `${start}px` }, { [side]: `${base}px` }], {
            duration: tokenDuration(box, "--chat-t-base", 0),
            easing: getComputedStyle(box).getPropertyValue("--chat-ease-state").trim() || "ease",
            id: closeId
        });
    }

    /** The gaps the rows going leave between the marks that stay, each once however many went in it. */
    function gapsOf(marks: Mark[], going: ReadonlySet<Element>, stays: (mark: Mark) => Mark | null): (Gap & { was: number })[] {
        const gaps: (Gap & { was: number })[] = [];
        let from = -1;
        marks.forEach((mark, index) => {
            if (!going.has(mark.element) || index <= from) {
                return;
            }
            let above = index - 1;
            while (above >= 0 && !stays(marks[above])) {
                above--;
            }
            let below = index + 1;
            while (below < marks.length && !stays(marks[below])) {
                below++;
            }
            from = below;
            gaps.push({ above: marks[above] ? stays(marks[above]) : null, below: marks[below] ? stays(marks[below]) : null, was: 0 });
        });
        return gaps;
    }

    // Before the render that draws the view without them, while every row still stands.
    watch(goneIds, async (now, was) => {
        const box = content.value;
        const scroller = options.scroller();
        const before = new Set(was.split(","));
        const ids = new Set(now.split(",").filter(id => id !== "" && !before.has(id)));
        const rows = box ? [...box.querySelectorAll<HTMLElement>(`[${idAttribute}]`)].filter(row => ids.has(row.getAttribute(idAttribute) ?? "")) : [];
        if (!box || !scroller || rows.length === 0) {
            return;
        }

        const going = new Set<Element>(rows);
        reader.read();
        const place = reader.keepWithout(idAttribute, row => going.has(row));
        const marks = marksIn(box, scroller);
        const end = topIn(scroller, box) + box.offsetHeight;
        const view = { top: scroller.scrollTop, bottom: scroller.scrollTop + scroller.clientHeight };
        const seen = rows.filter(row => {
            const top = topIn(scroller, row);
            return top < view.bottom && top + row.offsetHeight > view.top && (place.from === null || top > place.from);
        });
        const isMoving = seen.length > 0 && !isMotionReduced();
        const pictures = isMoving ? seen.map(row => pictureOf(row, box, scroller)) : [];
        const active = document.activeElement;
        const wasFocused = !!active && active !== document.body;

        await nextTick();
        if (!box.isConnected) {
            return;
        }

        if (isMoving) {
            const drawnNow = new Map([...box.querySelectorAll<HTMLElement>(markSelector)].map(element => [keyOf(element), element]));
            // a run by people the reader blocked stands on as one line when one of its messages goes
            const went = new Set<Element>(seen.filter(row => !drawnNow.has(keyOf(row))));
            const stays = (mark: Mark): Mark | null => {
                const element = drawnNow.get(mark.key);
                return element ? { ...mark, element } : null;
            };
            const gaps = gapsOf(marks, went, stays);
            for (const gap of gaps) {
                gap.was = (gap.below?.bottom ?? end) - (gap.above?.top ?? topIn(scroller, box));
                // a gap still closing here goes on from the room it has left, which was just read
                for (const mark of [gap.above, gap.below]) {
                    mark?.element.getAnimations?.().filter(motion => motion.id === closeId).forEach(motion => motion.cancel());
                }
            }
            gaps.forEach(gap => close(gap, gap.was, box, scroller));
            pictures.filter((_picture, index) => went.has(seen[index])).forEach(picture => fade(picture, box));
        }
        place.keep();
        options.onClosed?.();

        // The keyboard goes on from where the message stood; a menu or a sheet of its row went with it.
        if (wasFocused && document.activeElement === document.body) {
            const beside = rowBeside(box, Math.max(...rows.map(row => Number(row.getAttribute(idAttribute)))));
            if (beside) {
                beside.focus({ preventScroll: true });
            }
            else {
                options.onFocusLost?.();
            }
        }
    }, { flush: "pre" });

    onBeforeUnmount(() => fading.forEach(picture => picture.remove()));
}
