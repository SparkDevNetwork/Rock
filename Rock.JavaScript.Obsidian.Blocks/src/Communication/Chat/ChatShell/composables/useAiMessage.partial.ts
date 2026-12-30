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
// Once open it never leaves without a word: it is sent, the person discards it or turns their switch
// off, here or in another window, or it ends, and says why.
//
// The words live here alone: never in a draft, never in the browser's storage. The platform holds
// the AI's own, so a reload brings those back, held again. Words the person changed are nowhere else,
// so they never leave the box by themselves: when the message can't be sent any more it says why, and
// they stay to be copied until the person closes it. Only a conversation out of their reach takes them,
// as an unsent draft of it.
import { reactive } from "vue";
import { AiCalls, AiMessage, AiMessages, aiFinishFirstCode, aiGoneCode } from "../aiCalls.partial";
import { failedWords, isConnectionCause, messageForError } from "../errors.partial";
import { longestTimerMs } from "../feedLayout.partial";
import { ChatError } from "../types.partial";
import { PageEventTargets } from "./useMarkRead.partial";
import { ActionNotice } from "./useMessageActions.partial";
import { PreparedSendResult } from "./useSend.partial";
import { Terms, termsNeededCode } from "./useTerms.partial";

/** How long the page has to have been in front before the box can send, in ms. */
export const frontForMs = 1000;

/** The platform's refusal of other words under a key that already posted a message. */
const mismatchCode = "rpc.idempotency_mismatch";

/** A try that reached nothing. */
const notSent: PreparedSendResult = { ok: false, error: { code: "rpc.transport", severity: "failed" } };

const finishFirstSentence = "Send or discard the message you already opened first.";
const closeFirstSentence = "First close the message that can't be sent any more.";

/** Why the open message can't be sent any more: the platform holds it no more, or it was posted with other words. */
export type AiEnd = "gone" | "sent";

/** What the prepared message reaches outside itself. */
export type AiMessageDependencies = {
    calls: Pick<AiCalls, "messages" | "open" | "discard" | "activity">;

    /** Whether the church and Rock let the person use this at all; nobody else is asked about. */
    isAllowed: boolean;

    /** Whether the chat is inside another page, whose box is never filled. */
    isFramed: boolean;

    page: PageEventTargets;

    /** Lets go of what a refusal for the chat terms says, once the person has agreed to them. */
    untilAgreed?: Terms["untilAgreed"];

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

    /** Why the open one can't be sent any more, which its strip says until it is closed, or null. The box then holds only words the person changed, to be copied. */
    ended: AiEnd | null;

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

    /** Drops the open message, or closes one that has ended, with the words kept in it. */
    discard: () => Promise<void>;

    /** The open message's conversation is out of the person's reach, so it has ended. */
    lose: () => void;

    /** The person turned their switch off: everything goes but words they changed. */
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
        isOn: false, waiting: null, opened: null, text: "", refusal: null, ended: null, isSending: false, isDiscarding: false, isHeld: true
    });

    // What this window already sent, or closed once it had ended, so no late read offers it again.
    const finished = new Set<string>();

    // The words this window tried to send without hearing back, by the message's id, so one posted
    // all the same is not blamed on another window.
    const unanswered = new Map<string, string>();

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
        state.ended = null;
        isEngaged = false;
        hold();
    }

    /** Whether the box holds words the person changed. One that has ended holds no others. */
    function isChanged(): boolean {
        return !!state.opened && state.text !== (state.ended ? "" : state.opened.text);
    }

    /** The open message can't be sent any more. The AI's words go; words the person changed stay, held, until they close it. */
    function end(why: AiEnd): void {
        if (!state.opened) {
            return;
        }
        const own = isChanged() ? state.text : "";
        setOpened(state.opened);
        state.text = own;
        state.ended = why;
    }

    /**
     * Ends the message the platform let go of, by what its own record says became of it. One the
     * person sent or discarded elsewhere, with no words of theirs here, makes way for the one the
     * platform holds open now.
     */
    async function endByRecord(message: AiMessage, next: AiMessage | null): Promise<void> {
        // the same words sent again are answered with whether they were the ones posted
        if (isChanged() && unanswered.get(message.id) === state.text) {
            return;
        }
        const answer = await calls.activity(null);
        if (isStopped || state.opened?.id !== message.id || state.ended || state.isSending || state.isDiscarding) {
            return;
        }
        // offline, the next read asks again
        if (!answer.ok && isConnectionCause(answer.error)) {
            return;
        }
        const outcome = answer.ok ? answer.data.rows.find(row => row.id === message.id)?.outcome : undefined;
        if (!isChanged() && (outcome === "sent" || outcome === "discarded")) {
            setOpened(next);
            return;
        }
        end(outcome === "sent" ? "sent" : "gone");
    }

    /** Takes what the platform holds. Words the person changed stay as they are, whatever it holds. */
    function take(messages: AiMessages): void {
        state.isOn = messages.isOn;
        setWaiting(messages.waiting && !finished.has(messages.waiting.id) ? messages.waiting : null);
        // its own answer says how a send went
        if (state.isSending) {
            return;
        }

        const opened = messages.opened && !finished.has(messages.opened.id) ? messages.opened : null;
        if (opened?.id === state.opened?.id) {
            return;
        }
        // turned off, only words the person changed are kept to say so
        if (state.opened && !state.ended && (state.isOn || isChanged())) {
            void endByRecord(state.opened, opened);
            return;
        }
        // one that has ended stays until it is closed, or another is opened and it holds no words
        if (!state.ended || opened && !isChanged()) {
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

    async function open(): Promise<AiMessage | null> {
        const waiting = state.waiting;
        if (!waiting || isOpening) {
            return null;
        }

        if (state.opened && (!state.ended || isChanged())) {
            tell(state.ended ? closeFirstSentence : finishFirstSentence);
            return null;
        }

        isOpening = true;
        try {
            const answer = await change(() => calls.open(waiting.id));
            if (isStopped) {
                return null;
            }
            if (answer.ok) {
                return state.opened;
            }

            if (!isConnectionCause(answer.error)) {
                void refresh();
            }
            if (answer.error.code === aiGoneCode) {
                if (state.waiting?.id === waiting.id) {
                    setWaiting(null);
                }
                // its strip says so, in the place it was for
                setOpened(waiting);
                end("gone");
                return state.opened;
            }
            tell(answer.error.code === aiFinishFirstCode ? finishFirstSentence : messageForError(answer.error), answer.error);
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
        if (!message || state.isHeld || state.ended || state.isSending || state.isDiscarding || !body.trim()) {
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
                unanswered.set(message.id, body);
            }
            // turned off or lost while it was on its way: there is no strip to go back to
            if (state.opened?.id === message.id && !state.ended) {
                if (result.error.code === aiGoneCode) {
                    end("gone");
                    return;
                }
                state.refusal = messageForError(result.error);
                if (result.error.code === termsNeededCode) {
                    dependencies.untilAgreed?.(() => {
                        if (state.opened?.id === message.id) {
                            state.refusal = null;
                        }
                    });
                }
                isEngaged = false;
                hold();
            }
            return;
        }

        finished.add(message.id);
        if (isPostedBefore && state.opened?.id === message.id && isChanged()) {
            end("sent");
            return;
        }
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
        // the platform clears one that has ended whenever it is read, so closing it waits for nothing
        if (state.ended) {
            finished.add(message.id);
            setOpened(null);
            void refresh();
            return;
        }

        state.isDiscarding = true;
        state.refusal = null;
        await change(async () => {
            const answer = await calls.discard(message.id);
            state.isDiscarding = false;
            if (!isStopped && state.opened?.id === message.id) {
                // before the answer is taken, so another message it holds finds the box free
                if (answer.ok || answer.error.code === aiGoneCode) {
                    setOpened(null);
                }
                else {
                    state.refusal = failedWords("Couldn't discard this message.").alone;
                }
            }
            return answer;
        });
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
        if (isChanged()) {
            end(state.ended ?? "gone");
        }
        else {
            setOpened(null);
        }
    }

    return {
        state,
        get isChanged() {
            return isChanged();
        },
        refresh,
        open,
        edit: text => {
            if (state.opened && !state.ended && !state.isSending && !state.isDiscarding) {
                state.text = text;
            }
        },
        engage: () => {
            if (state.opened && !state.ended) {
                isEngaged = true;
                hold();
            }
        },
        send,
        discard,
        lose: () => end(state.ended ?? "gone"),
        clear,
        stop: () => {
            isStopped = true;
            clearTimeout(front);
            page.removeEventListener("visibilitychange", onVisibility);
            frame.removeEventListener("focus", lookAtFront);
            frame.removeEventListener("blur", lookAtFront);
            clear();
            setOpened(null);
        }
    };
}
