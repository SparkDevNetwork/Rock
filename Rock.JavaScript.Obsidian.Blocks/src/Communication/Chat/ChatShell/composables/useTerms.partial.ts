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
// Spark's chat terms, which nobody writes in chat before agreeing to: their text, whether this person
// still has to agree, and the question every way of writing asks before anything of it has happened.
// The press ends in the question and agreeing sends nothing: what the person wrote or chose stands
// where it was, and they press again. The server decides, and what it refuses on a page that did not
// know has failed like anything else; the page then asks once. Who has agreed is asked nothing.
import { reactive } from "vue";
import type { ShellCall } from "../shellCall.partial";

/** The refusal of anything written before the person agreed. */
export const termsNeededCode = "rpc.terms_needed";

/** Why the terms are asked for, in the dialog and in the welcome guide alike. */
export const termsReason = "Please read and agree to the chat terms. You can keep reading messages without agreeing.";

/** The terms as Spark wrote them: plain words in chat's own formatting, a blank line between paragraphs. */
export type TermsText = { version: number, body: string, url: string };

export type TermsState = {
    /** Whether the person must agree before they write: false until the first read says so. */
    isNeeded: boolean;

    /** Whether the dialog is up, to agree in or, from Settings, only to read. */
    isOpen: boolean;
    isReading: boolean;

    /** Whether the dialog came up in place of what the person pressed. */
    isInterrupting: boolean;
    isAgreeing: boolean;

    /** The text, or null while it is not read or where there is none. */
    text: TermsText | null;

    /** What failed last, the text's read or the agreement. */
    failed: "load" | "agree" | null;
};

export type Terms = ReturnType<typeof createTerms>;

/**
 * Creates the terms' owner.
 *
 * @param call The shell's call path.
 *
 * @returns The owner.
 */
export function createTerms(call: ShellCall["call"]) {
    const state = reactive<TermsState>({ isNeeded: false, isOpen: false, isReading: false, isInterrupting: false, isAgreeing: false, text: null, failed: null });
    const said: Array<() => void> = [];
    let hasAgreed = false;
    let isLoading = false;
    let isStopped = false;

    function close(): void {
        state.isOpen = false;
    }

    function setNeeded(isNeeded: boolean): void {
        state.isNeeded = isNeeded;
        if (!isNeeded) {
            said.splice(0).forEach(letGo => letGo());
        }
    }

    async function load(): Promise<void> {
        if (state.text || isLoading || isStopped) {
            return;
        }
        isLoading = true;
        state.failed = null;
        const result = await call("chat_get_terms", {});
        isLoading = false;
        if (isStopped) {
            return;
        }
        if (!result.ok) {
            state.failed = "load";
            return;
        }
        state.text = result.data as TermsText | null;
        if (!state.text) {
            setNeeded(false);
            close();
        }
    }

    function open(isReading: boolean, isInterrupting: boolean): void {
        if (!isStopped) {
            Object.assign(state, { isOpen: true, isReading, isInterrupting, failed: null });
            void load();
        }
    }

    return {
        state,
        load,
        close,

        /** Opens the text and nothing more: from Settings only to read, from a message not sent also to agree to. */
        read: (canAgree = false): void => open(!canAgree, false),

        /** The first read's word. One asked for before the person agreed here cannot take it back. */
        setNeeded: (isNeeded: boolean): void => setNeeded(isNeeded && !hasAgreed),

        /** Agrees to the text on screen. Agreeing again changes nothing on the server. */
        agree: async (): Promise<boolean> => {
            if (!state.text || state.isAgreeing) {
                return false;
            }
            state.isAgreeing = true;
            state.failed = null;
            const result = await call("chat_accept_terms", { p_version: state.text.version });
            state.isAgreeing = false;
            if (isStopped || !result.ok) {
                state.failed = "agree";
                return false;
            }
            hasAgreed = true;
            setNeeded(false);
            close();
            return true;
        },

        /** The server refused a call for want of agreement. Asked once: not again for another refused beside it, nor for one asked before the person agreed. */
        refused: (): void => {
            if (!state.isNeeded && !hasAgreed) {
                state.isNeeded = true;
                open(false, true);
            }
        },

        /**
         * Asks a person who has not agreed, before anything of what they pressed has happened.
         *
         * @returns Whether they are asked, so the press ends here.
         */
        asks: (): boolean => {
            if (state.isNeeded) {
                open(false, true);
            }
            return state.isNeeded;
        },

        /** What a refusal left on screen asks for the terms only until they are agreed to: lets it go then, at once where they already are. */
        untilAgreed: (letGo: () => void): void => {
            if (state.isNeeded) {
                said.push(letGo);
            }
            else {
                letGo();
            }
        },

        stop: (): void => {
            isStopped = true;
            close();
        }
    };
}
