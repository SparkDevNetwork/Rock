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
// The message a person's own AI prepared. It waits in the conversation list until the person opens
// it; then its words are in a box of their own, held until the person goes into that box on a page
// that has been in front for a moment, so a key or a press meant for something else never sends
// words they have not looked at. Only the person sends it, once, under its own id.
//
// The words live here alone: never in a draft, never in the browser's storage. The platform holds
// them too, so a reload brings them back, held again.
import { reactive } from "vue";
import { AiCalls, AiMessage, AiMessages, aiFinishFirstCode, aiGoneCode } from "../aiCalls.partial";
import { goneSentence } from "../aiWords.partial";
import { failedWords, isConnectionCause, messageForError } from "../errors.partial";
import { longestTimerMs } from "../feedLayout.partial";
import { ChatError } from "../types.partial";
import { PageEventTargets } from "./useMarkRead.partial";
import { ActionNotice } from "./useMessageActions.partial";
import { PreparedSendResult } from "./useSend.partial";

/** How long the page has to have been in front before the box can send, in ms. */
export const frontForMs = 1000;

/** The platform's refusal of other words under a key that already posted a message. */
const mismatchCode = "rpc.idempotency_mismatch";

/** A try that reached nothing. */
const notSent: PreparedSendResult = { ok: false, error: { code: "rpc.transport", severity: "failed" } };

const finishFirstSentence = "Send or discard the message you already opened first.";
const closeFirstSentence = "Close the message that is no longer available first.";

/** What the prepared message reaches outside itself. */
export type AiMessageDependencies = {
    calls: Pick<AiCalls, "messages" | "open" | "discard">;

    /** Whether the church and Rock let the person use this at all; nobody else is asked about. */
    isAllowed: boolean;

    /** Whether the chat is inside another page, whose box is never filled. */
    isFramed: boolean;

    page: PageEventTargets;

    /** The platform's time in epoch ms, which its expiry is on. */
    now: () => number;

    /** Starts the conversation with the one person the message is for, and puts it on screen while the sender is still here. */
    reach: (message: AiMessage, isHere: () => boolean) => Promise<{ ok: true, channelId: string } | { ok: false, error: ChatError }>;

    /** Sends these words to a conversation, unless the platform no longer holds the message. */
    send: (channelId: string, message: AiMessage, body: string) => Promise<PreparedSendResult>;

    notify: (notice: ActionNotice) => void;
};

/** What the screens draw. */
export type AiMessageState = {
    /** Whether the person's own switch is on, as last read. */
    isOn: boolean;

    /** Prepared and not opened yet. */
    waiting: AiMessage | null;

    /** Opened: its words are in the box. */
    opened: AiMessage | null;

    /** The words in the box, as the person changed them. */
    text: string;

    /** Why the last try to send it was refused, or null. */
    refusal: string | null;

    /** Whether the open one can no longer be sent, which its strip says until it is closed. The box then holds only words the person changed, to be copied. */
    isGone: boolean;

    isSending: boolean;

    /** Whether a Discard is on its way, so the words can neither change nor go. */
    isDiscarding: boolean;

    /** Whether Send and Enter do nothing yet. */
    isHeld: boolean;
};

export type AiMessageHolder = {
    readonly state: Readonly<AiMessageState>;

    /** Whether the box holds words the person changed, which are nowhere else; the AI's own come back after a reload. */
    readonly isChanged: boolean;

    /** Reads what the platform holds, as chat opens and as it comes back into view. */
    refresh: () => Promise<void>;

    /** Opens the waiting message. Answers it once its words are here, or null, having said why. */
    open: () => Promise<AiMessage | null>;

    /** The person changed the words. */
    edit: (text: string) => void;

    /** The person went into the box themselves, by a click or by Tab. */
    engage: () => void;

    /** Sends the words in the box, unless they are held. A conversation started for them opens only while the person is still here. */
    send: (body: string, isHere: () => boolean) => Promise<void>;

    /** Drops the open message, or closes one that is gone, with the words kept in it. */
    discard: () => Promise<void>;

    /** The open message can no longer be sent, and its strip says so. The AI's words go; words the person changed stay to be copied. */
    lose: () => void;

    /** Takes everything away, as when the person turns their switch off. */
    clear: () => void;

    /** Ends it, as the shell goes away. */
    stop: () => void;
};

/**
 * Creates the holder of the prepared message.
 *
 * @param dependencies What it reaches outside itself.
 *
 * @returns The holder.
 */
export function createAiMessage(dependencies: AiMessageDependencies): AiMessageHolder {
    const { calls } = dependencies;
    const { document: page, window: frame } = dependencies.page;
    const isAsked = dependencies.isAllowed && !dependencies.isFramed;
    const state = reactive<AiMessageState>({
        isOn: false, waiting: null, opened: null, text: "", refusal: null, isGone: false, isSending: false, isDiscarding: false, isHeld: true
    });

    // What this window already sent, so a read from before a send never offers its message again.
    const finished = new Set<string>();

    // The ids this window tried to send without hearing back, so one posted all the same is not
    // blamed on another window.
    const unanswered = new Set<string>();

    let isEngaged = false;
    let isFrontLongEnough = false;
    let isStopped = false;
    let isOpening = false;
    let changing = 0;
    let generation = 0;
    let expiry: ReturnType<typeof setTimeout> | undefined;
    let front: ReturnType<typeof setTimeout> | undefined;

    function hold(): void {
        state.isHeld = !isEngaged || !isFrontLongEnough;
    }

    /** Starts the page's time in front again, or ends it. */
    function lookAtFront(): void {
        clearTimeout(front);
        isFrontLongEnough = false;
        hold();
        if (page.visibilityState === "visible" && page.hasFocus?.()) {
            front = setTimeout(() => {
                isFrontLongEnough = true;
                hold();
            }, frontForMs);
        }
    }

    function tell(text: string, error?: ChatError): void {
        dependencies.notify({ code: error?.code ?? mismatchCode, text, icon: "alert", ...(error ? { error } : {}) });
    }

    function setWaiting(message: AiMessage | null): void {
        clearTimeout(expiry);
        const left = message?.expiresAt ? Date.parse(message.expiresAt) - dependencies.now() : null;
        state.waiting = left !== null && left <= 0 ? null : message;
        if (state.waiting && left !== null) {
            expiry = setTimeout(() => state.waiting = null, Math.min(left, longestTimerMs));
        }
    }

    /** Puts a message's words in the box, held, or empties it. */
    function setOpened(message: AiMessage | null): void {
        state.opened = message;
        state.text = message?.text ?? "";
        state.refusal = null;
        state.isGone = false;
        isEngaged = false;
        hold();
    }

    /** Takes what the platform holds. The words being edited stay as they are; only another message replaces them. */
    function take(messages: AiMessages): void {
        state.isOn = messages.isOn;
        setWaiting(messages.waiting && !finished.has(messages.waiting.id) ? messages.waiting : null);
        // its own answer says how a send went
        if (state.isSending) {
            return;
        }

        const opened = messages.opened && !finished.has(messages.opened.id) ? messages.opened : null;
        if (opened ? opened.id !== state.opened?.id : state.opened && !state.isGone) {
            setOpened(opened);
        }
    }

    /** Runs a call that changes what the platform holds; an answer already on its way is then too old to draw. */
    async function change(ask: () => ReturnType<AiCalls["messages"]>): ReturnType<AiCalls["messages"]> {
        generation++;
        changing++;
        try {
            const answer = await ask();
            if (answer.ok && !isStopped && changing === 1) {
                take(answer.data);
            }
            return answer;
        }
        finally {
            changing--;
        }
    }

    async function refresh(): Promise<void> {
        if (!isAsked || isStopped || changing > 0) {
            return;
        }

        const asked = ++generation;
        const answer = await calls.messages();
        if (!answer.ok || isStopped || asked !== generation) {
            return;
        }

        take(answer.data);
    }

    /** Whether the box holds words the person changed. One that is gone holds no others. */
    function isChanged(): boolean {
        return !!state.opened && state.text !== (state.isGone ? "" : state.opened.text);
    }

    function lose(): void {
        const own = isChanged() ? state.text : "";
        setOpened(state.opened);
        state.text = own;
        state.isGone = !!state.opened;
    }

    async function open(): Promise<AiMessage | null> {
        const waiting = state.waiting;
        if (!waiting || isOpening) {
            return null;
        }

        if (state.opened && (!state.isGone || isChanged())) {
            tell(state.isGone ? closeFirstSentence : finishFirstSentence);
            return null;
        }

        isOpening = true;
        try {
            // a gone one still counts as open on the platform
            if (state.isGone) {
                await discard();
                if (state.opened) {
                    return null;
                }
            }
            const answer = await change(() => calls.open(waiting.id));
            if (isStopped) {
                return null;
            }
            if (answer.ok) {
                return state.opened;
            }

            const isGone = answer.error.code === aiGoneCode;
            tell(isGone ? goneSentence : answer.error.code === aiFinishFirstCode ? finishFirstSentence : messageForError(answer.error), answer.error);
            if (isGone && state.waiting?.id === waiting.id) {
                setWaiting(null);
            }
            if (!isConnectionCause(answer.error)) {
                void refresh();
            }
            return null;
        }
        finally {
            isOpening = false;
        }
    }

    /** Sends the words to the message's conversation, starting one first where there is none. */
    async function deliver(message: AiMessage, body: string, isHere: () => boolean): Promise<PreparedSendResult> {
        try {
            if (!message.channelId) {
                const reached = await dependencies.reach(message, isHere);
                if (!reached.ok) {
                    return reached;
                }
                // Kept with the message, so a refused send is tried again where it now belongs.
                message.channelId = reached.channelId;
            }
            return isStopped ? notSent : await dependencies.send(message.channelId, message, body);
        }
        catch (error) {
            console.error("Chat error sending a prepared message", error);
            return notSent;
        }
    }

    async function send(body: string, isHere: () => boolean): Promise<void> {
        const message = state.opened;
        if (!message || state.isHeld || state.isGone || state.isSending || state.isDiscarding || !body.trim()) {
            return;
        }

        state.isSending = true;
        state.text = body;
        state.refusal = null;
        const result = await deliver(message, body, isHere);
        state.isSending = false;
        if (isStopped) {
            return;
        }

        const isPostedBefore = !result.ok && result.error.code === mismatchCode;
        if (!result.ok && !isPostedBefore) {
            if (isConnectionCause(result.error)) {
                unanswered.add(message.id);
            }
            // turned off or lost while it was on its way: there is no strip to go back to
            if (state.opened?.id === message.id && !state.isGone) {
                if (result.error.code === aiGoneCode) {
                    lose();
                    return;
                }
                state.refusal = messageForError(result.error);
                isEngaged = false;
                hold();
            }
            return;
        }

        finished.add(message.id);
        if (state.opened?.id === message.id) {
            setOpened(null);
        }
        if (isPostedBefore) {
            tell(unanswered.has(message.id)
                ? "This message was already sent, without your last changes."
                : "This message was already sent from another window.");
        }
    }

    /** The strip goes only once the platform's copy has, so the words are never gone here and kept there. */
    async function discard(): Promise<void> {
        const message = state.opened;
        if (!message || state.isSending || state.isDiscarding) {
            return;
        }

        state.isDiscarding = true;
        state.refusal = null;
        const answer = await change(() => calls.discard(message.id));
        state.isDiscarding = false;
        // turned off meanwhile, or taken away by the answer itself
        if (isStopped || state.opened?.id !== message.id) {
            return;
        }

        if (answer.ok || answer.error.code === aiGoneCode) {
            setOpened(null);
        }
        else {
            state.refusal = failedWords("Couldn't discard this message.").alone;
        }
    }

    function onVisibility(): void {
        lookAtFront();
        if (page.visibilityState === "visible") {
            void refresh();
        }
    }

    if (isAsked) {
        page.addEventListener("visibilitychange", onVisibility);
        frame.addEventListener("focus", lookAtFront);
        frame.addEventListener("blur", lookAtFront);
        lookAtFront();
    }

    function clear(): void {
        generation++;
        state.isOn = false;
        setWaiting(null);
        setOpened(null);
    }

    return {
        state,
        get isChanged() {
            return isChanged();
        },
        refresh,
        open,
        edit: text => {
            if (state.opened && !state.isGone && !state.isSending && !state.isDiscarding) {
                state.text = text;
            }
        },
        engage: () => {
            if (state.opened && !state.isGone) {
                isEngaged = true;
                hold();
            }
        },
        send,
        discard,
        lose,
        clear,
        stop: () => {
            isStopped = true;
            clearTimeout(front);
            page.removeEventListener("visibilitychange", onVisibility);
            frame.removeEventListener("focus", lookAtFront);
            frame.removeEventListener("blur", lookAtFront);
            clear();
        }
    };
}
