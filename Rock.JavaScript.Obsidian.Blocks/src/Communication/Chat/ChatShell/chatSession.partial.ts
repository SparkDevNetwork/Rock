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

// What the whole chat session shares, provided once by the shell, so no layer between the shell
// and a part carries these on its way down.

import { computed, inject, InjectionKey, onScopeDispose, provide, Ref, ref, watch } from "vue";
import type { ChatShellInitializationBox } from "@Obsidian/ViewModels/Blocks/Communication/Chat/ChatShell/chatShellInitializationBox";
import type { PickerSource } from "./components/emojiPicker.partial.obs";
import type { MentionPickerSource } from "./components/mentionPicker.partial.obs";
import { SidebarRow, TimelineMessage } from "./types.partial";
import { BackStack, noBackStack } from "./composables/useBackStack.partial";
import type { ConnectionState } from "./connection.partial";
import type { ComputerChoices } from "./composables/useComputerChoices.partial";
import type { Terms } from "./composables/useTerms.partial";

export type ChatMe = {
    personAliasGuid: string;
    name: string;
    photoUrl: string | null;
};

/** The window a plugin supplies: the words of the ways to it, in the person's menu and in About, and the way in. */
export type PluginWindowWay = {
    title: string;

    /** A word beside the title, such as a stage of testing. */
    tag?: string;

    /** The line under the title in the About settings. */
    description?: string;
    open: () => void;
};

export type SessionContext = {
    pointsEnabled?: Readonly<Ref<boolean>>;
    pointImage?: ChatShellInitializationBox["pointImage"];

    /** The page about points a plugin supplies and the way to it, or null while chat offers none. */
    pointPage?: Readonly<Ref<{ title: string, open: () => void, fetchEarly: () => void } | null>>;

    /** The window a plugin supplies and the way to it, or none while no plugin does. */
    pluginWindow?: PluginWindowWay | null;
    openQuestion?: Readonly<Ref<TimelineMessage | null>>;
    setHelped?: (id: number, helped: boolean) => Promise<boolean>;
    isPostingLocked?: (isInThread: boolean) => boolean;

    /** Whether the open thread's first message was deleted, so it takes no more replies. */
    isThreadClosed?: Readonly<Ref<boolean>>;
    isScheduling?: Readonly<Ref<boolean>>;
    isPhone: Readonly<Ref<boolean>>;

    /**
     * Whether the block is too narrow for the header's full row, a tablet's or a phone's, so the
     * header folds its panels' buttons into More; a phone's always is.
     */
    isCompact: Readonly<Ref<boolean>>;

    /** Replaced when a birthdate answer lets a new session in. */
    me: Readonly<Ref<ChatMe>>;

    church: Readonly<{ name: string }>;

    /** Null for a part drawn alone, with no shell running. */
    emojiSource: Readonly<Ref<PickerSource>> | null;

    mentionSource: (row: SidebarRow | null) => MentionPickerSource | null;

    /** The phone's history entries, which every layer opened over the frame holds one of. */
    backStack: BackStack;

    /**
     * The reader's highlight words, which the feed marks in others' messages and the notify
     * choices name; absent, as for a part drawn alone, she has none.
     */
    highlightWords?: Readonly<Ref<readonly string[]>>;

    /**
     * Whether the reader is a Chat Administrator, who may pin in any channel they have joined;
     * absent, as for a part drawn alone, she is not.
     */
    isChatAdministrator?: Readonly<Ref<boolean>>;

    /**
     * The church's campus names by guid in lower case, from the init box, which name a person's
     * campus wherever people are listed; absent, as for a part drawn alone, no campus is named.
     */
    campusNames?: Readonly<Ref<Readonly<Record<string, string>>>>;

    /**
     * Whether chat reaches its server, as the one connection owner decides for the whole chat: a
     * place reads it to keep what it holds and say nothing of its own while the state shows, and
     * sending pauses. Absent, as for a part drawn alone, chat reaches it.
     */
    connection?: Readonly<Ref<Readonly<ConnectionState>>>;

    /**
     * Whether the reader has DM Access, which a message's Forward and Reply in direct message
     * reach; absent, as for a part drawn alone, she does not.
     */
    canDirectMessage?: Readonly<Ref<boolean>>;

    /**
     * What she set for this computer, the text size and whether Enter sends; absent, as for a part
     * drawn alone, the text is its default size and Enter sends.
     */
    computer?: ComputerChoices;

    /**
     * How many of the chat's boxes hold words the person typed, each counted by itself through
     * useUnsentWords; absent, as for a part drawn alone, nothing counts them.
     */
    unsentBoxes?: Ref<number>;

    /** How many of those no draft keeps, so a reload loses their words. */
    unkeptBoxes?: Ref<number>;

    /**
     * The platform's address, where a link card's stored picture is read from, so a reader's
     * browser never asks the linked site for anything; absent, as for a part drawn alone, a card
     * draws no picture.
     */
    projectUrl?: string;

    /** The chat terms, asked for before anything is written; absent, as for a part drawn alone, nobody is asked. */
    terms?: Readonly<Ref<Terms>>;
};

/** Exported so a spec can mount a part under a session. */
export const chatSessionKey: InjectionKey<SessionContext> = Symbol("chat-session");

/** Called once, by the shell. */
export function provideChatSession(session: SessionContext): void {
    provide(chatSessionKey, session);
}

/** A part drawn alone reads a session with no one signed in, not at a phone's width, as it draws by itself. */
export function useChatSession(): SessionContext {
    return inject(chatSessionKey, null) ?? {
        isPhone: ref(false),
        isCompact: ref(false),
        me: computed((): ChatMe => ({ personAliasGuid: "", name: "", photoUrl: null })),
        church: { name: "" },
        emojiSource: null,
        mentionSource: () => null,
        backStack: noBackStack
    };
}

/**
 * Counts a box among those holding words of the person's own, which a restart would lose, for as
 * long as it holds any. The chat's field and its message box count themselves; whatever else takes
 * typing calls this from the part that keeps the words. A search is not counted.
 *
 * @param isHolding Whether it holds words now.
 * @param isKept Whether a draft keeps them across a reload, or chat cannot say what is there.
 */
export function useUnsentWords(isHolding: () => boolean, isKept = false): void {
    const { unsentBoxes, unkeptBoxes } = useChatSession();
    if (!unsentBoxes) {
        return;
    }

    let isCounted = false;
    function count(isHeld: boolean): void {
        if (isHeld !== isCounted) {
            isCounted = isHeld;
            unsentBoxes!.value += isHeld ? 1 : -1;
            if (!isKept && unkeptBoxes) {
                unkeptBoxes.value += isHeld ? 1 : -1;
            }
        }
    }
    watch(isHolding, count, { immediate: true, flush: "sync" });
    onScopeDispose(() => count(false));
}
