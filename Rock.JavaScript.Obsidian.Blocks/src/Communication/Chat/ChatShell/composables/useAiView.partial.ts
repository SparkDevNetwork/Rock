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
// Where the message a person's own AI prepared is drawn: the line over the list while it waits, or
// while it is open where the person does not see it, and one box in the place it would be sent, the conversation, its
// thread, or New message for a person with no conversation yet. It never changes what is on screen
// by itself; only a press on the line does.
import { computed, onScopeDispose, Ref, ref, watch } from "vue";
import type { AiMessage } from "../aiCalls.partial";
import { closedWords, EndedWords, endedSentence, goneWords, readyTitle, sentWords, wordsOnly } from "../aiWords.partial";
import type { ChatShell } from "../shell.partial";
import type { ChannelFacts, SidebarRow } from "../types.partial";
import type { AiMessageState } from "./useAiMessage.partial";
import type { Frame } from "./useFrameView.partial";
import { ActionNotice, quoteKey } from "./useMessageActions.partial";
import { closedThreadSentence, lockedReason } from "./useSend.partial";
import type { OpenThreadState } from "./useThreads.partial";

/** How often the words for its age are drawn again while one is on screen, in ms. */
const ageEveryMs = 30_000;

/** Why a room refuses a send only for now, so the message waits rather than being lost. */
const passingCodes = ["rpc.read_only", "rpc.maintenance"];

/** What the prepared message's view reads from the frame. */
export type AiViewDependencies = Pick<Frame, "returnFocus" | "askedHere" | "openMainView" | "openPlace" | "onSelect" | "mainView" | "isConversationHidden" | "isPanelHidden"> & {
    shell: Readonly<Ref<ChatShell>>;
    activeChannelId: Readonly<Ref<string | null>>;

    /** The thread the drawer draws. */
    drawnThread: Readonly<Ref<OpenThreadState | null>>;

    showNotice: (notice: ActionNotice) => void;
};

/** The box the prepared message stands in for. */
export type AiPlace = "conversation" | "thread" | "new";

/** What the box takes wherever it stands; its place adds what the place alone knows. */
export type AiBoxValues = Pick<AiMessageState, "text" | "refusal" | "isHeld" | "isSending"> & {
    message: AiMessage;

    /** Why it can't be sent any more, or null. */
    ended: EndedWords | null;
    isDraftKept: boolean;
    firstName: string | null;
    now: number;
    isChannel: boolean;
    maxLength: number;
    onEngage: () => void;
    onEdit: (text: string) => void;
    onSend: (body: string) => void;
    onDiscard: () => void;
    onFilesRefused: () => void;
};

/** What the frame draws of it. */
export type AiView = {
    /** The message the line over the list names, or null for no line. */
    line: Readonly<Ref<AiMessage | null>>;

    /** What the line is headed. */
    lineTitle: Readonly<Ref<string>>;

    /** The box it is drawn in now, or null while its place is not on screen. */
    place: Readonly<Ref<AiPlace | null>>;

    /** What the box takes, wherever it is. */
    box: Readonly<Ref<AiBoxValues | null>>;

    /** The server's time, for its age. */
    now: Readonly<Ref<number>>;

    /** The line was pressed. */
    onLine: () => Promise<void>;

    /** A file was dropped where the message stands. */
    refuseFiles: () => void;
};

/**
 * Creates the view of the prepared message.
 *
 * @param dependencies What it reads from the frame.
 *
 * @returns What the frame draws.
 */
export function useAiView(dependencies: AiViewDependencies): AiView {
    const { shell, activeChannelId, drawnThread, mainView } = dependencies;
    const held = computed(() => shell.value.ai.message);
    const state = computed(() => held.value.state);
    const opened = computed(() => state.value.opened);
    const now = ref(serverNow());

    function serverNow(): number {
        return shell.value.presence.status.now();
    }

    /**
     * The message the line was pressed for, until it is shown. One read after the person went on
     * stays here, so it takes no box from them and the line offers it until it is pressed again.
     */
    const askedId = ref<string | null>(null);

    /** The message the line was pressed for, until it has been on screen: while it is only closed, the line keeps it and says why. */
    let unseenId: string | null = null;

    /** Whether the person is still where they last pressed the line. */
    let isHere = (): boolean => false;

    /** Kept words of a reply, whose thread may be gone, and the conversation they were shown over instead. */
    const stray = ref<{ id: string, channelId: string | null } | null>(null);

    const place = computed((): AiPlace | null => {
        const message = opened.value;
        // On its way to a conversation it is a row there, as any message being sent is. A closed
        // conversation has no box to take from the person, so there it is shown at once, with why.
        if (!message || message.id === askedId.value && !isClosed.value || state.value.isSending && message.channelId) {
            return null;
        }
        if (stray.value?.id === message.id && stray.value.channelId === activeChannelId.value) {
            return "conversation";
        }
        if (!message.channelId) {
            const chosen = shell.value.directMessages.chosen;
            return mainView.value === "newdm" && chosen.length === 1 && chosen[0].person_alias_guid.toLowerCase() === message.recipientId ? "new" : null;
        }
        if (message.rootId !== null) {
            const thread = drawnThread.value;
            return thread?.channelId === message.channelId && thread.rootId === message.rootId ? "thread" : null;
        }
        return message.channelId === activeChannelId.value ? "conversation" : null;
    });

    /** A phone shows one pane at a time, so the box can be in its place behind the list. */
    const isInView = computed((): boolean => !!place.value && !(place.value === "thread" ? dependencies.isPanelHidden : dependencies.isConversationHidden).value);

    /** One already open is gone back to before a newer one can be opened, so it has the line first. */
    const line = computed((): AiMessage | null => {
        if (opened.value && !isInView.value && (!state.value.ended || held.value.isChanged) && !state.value.isSending) {
            return opened.value;
        }
        return state.value.waiting;
    });

    const row = computed((): SidebarRow | null => opened.value?.channelId ? shell.value.channels.rowOf(opened.value.channelId) ?? null : null);

    /** Who may post there: by the sidebar's row, else by the room's facts, which one just left still has. */
    const posting = computed((): SidebarRow | ChannelFacts | null => row.value ?? (opened.value?.channelId ? shell.value.rooms.factsOf(opened.value.channelId) : null));

    /** Whether it answers the open thread, whose first message was deleted. */
    const isThreadClosed = computed((): boolean => {
        const thread = drawnThread.value;
        return !!thread?.root?.deleted_at && thread.channelId === opened.value?.channelId && thread.rootId === opened.value.rootId;
    });

    /**
     * Whether a block, a leave, a ban or a room now for its leaders closes the conversation to the
     * person, or its first message's deletion closes the thread. One that
     * only refuses for now, as while the church is read only, keeps the message behind its locked bar.
     */
    const isClosed = computed((): boolean => isThreadClosed.value || posting.value?.can_post === false && !passingCodes.includes(posting.value.can_post_code ?? ""));

    /** Why the open message can't be sent any more, or null. A closed conversation's own reason is the truest. */
    const ended = computed((): EndedWords | null => {
        if (state.value.ended === "sent") {
            return sentWords;
        }
        const reason = isThreadClosed.value ? closedThreadSentence : isClosed.value ? lockedReason(posting.value) : null;
        return reason ? closedWords(reason) : state.value.ended || isClosed.value ? goneWords : null;
    });

    const lineTitle = computed((): string => {
        const message = line.value;
        return !message ? "" : message.id === opened.value?.id && ended.value ? ended.value.title : readyTitle(message);
    });

    const firstName = computed((): string | null => {
        const people = place.value === "new" ? shell.value.directMessages.chosen : row.value?.dm_people;
        return people?.length === 1 ? people[0].nick_name : null;
    });

    const box = computed((): AiBoxValues | null => {
        const message = opened.value;
        if (!message || !place.value) {
            return null;
        }
        const draft = message.channelId ? shell.value.drafts.of(quoteKey(message.channelId, message.rootId ?? undefined)).text : shell.value.directMessages.boxText;
        return {
            message,
            text: state.value.text,
            refusal: state.value.refusal,
            ended: ended.value,
            isHeld: state.value.isHeld || !!ended.value,
            isSending: state.value.isSending || state.value.isDiscarding,
            isDraftKept: draft.trim() !== "",
            firstName: firstName.value,
            now: now.value,
            isChannel: row.value?.room_kind === "channel",
            maxLength: row.value?.max_length ?? 0,
            onEngage: () => held.value.engage(),
            onEdit: (text: string) => held.value.edit(text),
            onSend: (body: string) => void send(body),
            onDiscard: () => void discard(),
            onFilesRefused: refuseFiles
        };
    });

    /** Where the keyboard goes once the box is the person's own again, or their message's. */
    function focusBox(within: AiPlace | null): void {
        void dependencies.returnFocus(["composer", "header"], { within: within === "thread" ? "panel" : "main" });
    }

    /** Says that the message can't be sent any more where no strip is on screen to say it. */
    function tellEnded(): void {
        dependencies.showNotice({ code: "ai-message-ended", text: endedSentence(ended.value ?? goneWords), icon: "alert" });
    }

    /** Lets go of an ended message with none of the person's own words, which nothing on screen leads to, saying why. */
    function letGo(): void {
        if (isInView.value || held.value.isChanged || state.value.isSending || state.value.isDiscarding) {
            return;
        }
        tellEnded();
        held.value.lose();
        void held.value.discard();
    }

    async function send(body: string): Promise<void> {
        if (ended.value) {
            return;
        }
        const from = place.value;
        const sending = held.value.send(body, dependencies.askedHere());
        // the box went with the press, and what is written next is the person's own
        if (from !== "new") {
            focusBox(from);
        }
        await sending;
        // sent from here, then left: its strip is in a place that is not on screen
        if (state.value.ended && held.value.isChanged && !isInView.value) {
            tellEnded();
        }
        if (from === "new" || opened.value) {
            focusBox(place.value ?? "conversation");
        }
    }

    async function discard(): Promise<void> {
        const from = place.value;
        if (ended.value) {
            held.value.lose();
        }
        await held.value.discard();
        focusBox(from);
    }

    function refuseFiles(): void {
        dependencies.showNotice({ code: "ai-words-only", text: wordsOnly, icon: "alert" });
    }

    /** Puts the open message's place on screen, while the person is still where they pressed the line. */
    async function show(message: AiMessage, isHere: () => boolean): Promise<void> {
        const from = shell.value;
        if (!message.channelId) {
            const person = await from.ai.personOf(message);
            if (person && isHere() && opened.value?.id === message.id) {
                // A message the person is already writing to them is gone back to as it is, not looked up again.
                const { chosen } = from.directMessages;
                const isWriting = chosen.length === 1 && chosen[0].person_alias_guid.toLowerCase() === message.recipientId;
                // The line pressed goes as the view opens, so focus is lost, and moved, only if it is still there.
                await dependencies.openMainView("newdm", isWriting ? undefined : [person], { isOnlyLost: true });
            }
            return;
        }

        // The thread of one that has ended may be gone with it, so its words are shown over the conversation.
        const isOverConversation = message.rootId !== null && !!state.value.ended;
        if (message.rootId === null || isOverConversation) {
            void dependencies.onSelect(message.channelId);
        }
        else {
            dependencies.openPlace(message.channelId, message.rootId, null);
        }

        // Shares the open just asked for.
        const isRefused = await from.reloadChannel(message.channelId) === "refused";
        if (opened.value?.id !== message.id) {
            return;
        }
        if (isRefused) {
            // The room is out of reach, and its strip with it. Words the person changed wait as any
            // unsent draft of theirs there does, should the room come back.
            from.ai.message.lose();
            if (from.ai.message.isChanged) {
                from.drafts.append(quoteKey(message.channelId, message.rootId ?? undefined), state.value.text);
            }
            tellEnded();
            await from.ai.message.discard();
        }
        else if (isOverConversation) {
            stray.value = { id: message.id, channelId: message.channelId };
        }
    }

    async function onLine(): Promise<void> {
        const message = line.value;
        if (!message) {
            return;
        }
        isHere = dependencies.askedHere();
        const isOpened = message.id === opened.value?.id;
        // its answer is on its way already, for where the person is now
        if (!isOpened && message.id === askedId.value) {
            return;
        }
        askedId.value = message.id;
        unseenId = message.id;
        // words kept in one that has ended are gone back to, since nothing takes their box
        const target = isOpened ? message : await held.value.open() ?? (state.value.ended ? opened.value : null);
        if (target && !isHere()) {
            return;
        }
        askedId.value = null;
        if (target) {
            await show(target, isHere);
            // the person left before its strip was on screen
            if (state.value.ended && opened.value?.id === unseenId) {
                letGo();
            }
        }
    }

    // On screen, the message has its box, and keeps it should its conversation open again.
    watch(() => isInView.value ? opened.value?.id : null, shownId => {
        if (shownId && shownId === unseenId) {
            askedId.value = null;
            unseenId = null;
        }
    });

    // Ended or closed out of sight, a message with none of the person's own words goes with a notice:
    // nothing is lost that they wrote, and there is no strip to say why. One they pressed the line for
    // and were not shown yet stays while it is only closed, and the line says why. One whose press is
    // being answered to a person still there is about to be shown.
    watch(() => !opened.value ? null : state.value.ended ?? (isClosed.value ? "closed" : null), why => {
        const id = opened.value?.id;
        if (why && !(id === askedId.value && isHere()) && !(why === "closed" && id === unseenId)) {
            letGo();
        }
    });

    // Its age is only drawn, so the clock that moves it runs only while there is one to draw.
    let age: ReturnType<typeof setInterval> | undefined;
    watch(() => !!(line.value || opened.value), isDrawn => {
        clearInterval(age);
        if (isDrawn) {
            now.value = serverNow();
            age = setInterval(() => now.value = serverNow(), ageEveryMs);
        }
    }, { immediate: true });
    onScopeDispose(() => clearInterval(age));

    return { line, lineTitle, place, box, now, onLine, refuseFiles };
}
