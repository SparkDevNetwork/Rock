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
// The conversation's and the thread's composers, as the block wires them to the shell: each
// one's draft and the place being typed in, the files waiting and a drop on the feed, the strip
// of failed sends with Try again and Delete, the @ search, the emoji catalog and recents, and the
// reply's send. The thread drawer draws whichever composer the block puts in its foot, so the
// reply composer's key and its strip of failed replies are worked out here beside the
// conversation's. Quotes and the editor are the message actions' and stay there.

import { computed, Ref, watch } from "vue";
import { MentionPickerSource } from "../components/mentionPicker.partial.obs";
import type { ChatShell } from "../shell.partial";
import { DisplayPiece, PendingMessage, SidebarRow } from "../types.partial";
import { AttachmentTray, canAttach } from "./useAttachments.partial";
import { ComposerDraft } from "./useDrafts.partial";
import { quoteKey } from "./useMessageActions.partial";
import { PanelKind } from "./usePanelsView.partial";
import { Typing } from "./usePresence.partial";
import { failedSends, isInConversation, isOwnedByConversation, lockedReason, retryableSends, sendFailure, SendFailure } from "./useSend.partial";
import { OpenThreadState } from "./useThreads.partial";

/** What the composers read from the block. */
export type ComposersDependencies = {
    /** The block's shell, read on every use since a birthdate replaces it. */
    shell: Readonly<Ref<ChatShell>>;

    activeChannelId: Readonly<Ref<string | null>>;

    /** The open conversation's sidebar row, which says whether its composer is locked. */
    activeRow: Readonly<Ref<SidebarRow | null>>;

    /** Whether the join bar stands in the conversation composer's place. */
    isJoinBarShown: Readonly<Ref<boolean>>;

    /** Whether the conversation's box holds words that no file of the person's goes with. */
    isBoxTaken: () => boolean;

    /** Says why no file goes with the words that box holds. */
    refuseFiles: () => void;

    /** The thread the drawer draws, whose composer sends the reply. */
    drawnThread: Readonly<Ref<OpenThreadState | null>>;

    panelKind: Readonly<Ref<PanelKind | null>>;

    /** Whether the panel column is out of view, as a phone's list in front leaves it. */
    isPanelHidden: Readonly<Ref<boolean>>;

    /** Where the conversation composer's quote and draft are kept. */
    conversationQuoteKey: Readonly<Ref<string | null>>;

    /** Where the open thread's quote and draft are kept. */
    threadQuoteKey: Readonly<Ref<string | null>>;
};

/**
 * Creates what the two composers draw and the handlers they call.
 *
 * @param dependencies What the composers read from the block.
 *
 * @returns The composers' values and handlers.
 */
export function useComposers(dependencies: ComposersDependencies) {
    const { shell, activeChannelId, activeRow, isJoinBarShown, drawnThread, panelKind, isPanelHidden, conversationQuoteKey, threadQuoteKey } = dependencies;

    /** The open conversation's files waiting to go, or null where its composer takes none. */
    const conversationTray = computed((): AttachmentTray | null => isJoinBarShown.value ? null : trayOf(activeChannelId.value));

    /** The drawn thread's files waiting to go, or null where its composer takes none. */
    const threadTray = computed((): AttachmentTray | null => drawnThread.value ? trayOf(drawnThread.value.channelId, drawnThread.value.rootId) : null);

    // A tray's notice speaks of its box's last act, so it ends once no box draws that tray: the
    // room switched or the thread closed, so coming back finds a box with nothing stale over it.
    // Trays are kept for the page, so without this one would wait there until a reload.
    watch([conversationTray, threadTray], (drawn, before) => {
        before.filter(tray => tray && !drawn.includes(tray)).forEach(tray => tray?.endNotice());
    });

    /** Each box's text, kept by the shell for its place, so text typed in one never shows in another. */
    const conversationDraft = computed((): ComposerDraft | null => conversationQuoteKey.value ? shell.value.drafts.of(conversationQuoteKey.value) : null);
    const threadDraft = computed((): ComposerDraft | null => threadQuoteKey.value ? shell.value.drafts.of(threadQuoteKey.value) : null);

    /**
     * The draft the loading veil's stand-in for the conversation's box holds: the open room's, and
     * before the page load has put one on screen, the room it opens first, read from the device, so
     * the stand-in stands as tall as the box will from the first paint.
     */
    const openingDraft = computed((): ComposerDraft | null => {
        const room = activeChannelId.value ?? shell.value.openingRoom();
        return room ? shell.value.drafts.of(quoteKey(room)) : null;
    });

    /**
     * Whether the conversation's box draws the control for files, which takes its place from the
     * editor. What the platform takes is known once chat has started; until then it is taken to be
     * offered, as nearly every church's is, so the stand-in keeps its height as the answer lands.
     */
    const isAttachOffered = computed((): boolean => shell.value.state.phase === "starting" || canAttach(shell.value.state.limits));

    /** The root of the thread on screen in the drawer, or null. */
    const openRootId = computed((): number | null => panelKind.value === "thread" && !isPanelHidden.value ? drawnThread.value?.rootId ?? null : null);

    /**
     * The sends whose failure the conversation's strip speaks for: those it draws, and a reply
     * only when also sent there and not while the drawer shows its thread, whose own strip has it.
     */
    const conversationSends = computed((): PendingMessage[] => {
        return activeChannelId.value ? shell.value.sender.pending(activeChannelId.value).filter(row => isOwnedByConversation(row, openRootId.value)) : [];
    });

    const conversationFailure = computed((): SendFailure | null => sendFailure(conversationSends.value));

    /**
     * The failed replies of the open conversation that neither it nor the drawer draws, oldest
     * first. The conversation says so and leads to their thread, since the list marks it Not sent.
     */
    const repliesOutOfSight = computed((): PendingMessage[] => activeChannelId.value
        ? failedSends(shell.value.sender.pending(activeChannelId.value)).filter(row => !isInConversation(row) && row.parentId !== openRootId.value)
        : []);

    // A reply can fail before history supplies the root. Its composer already has the thread id.
    const threadSends = computed((): PendingMessage[] => {
        const thread = drawnThread.value;
        return thread ? shell.value.sender.pending(thread.channelId).filter(row => row.parentId === thread.rootId) : [];
    });

    const threadFailure = computed((): SendFailure | null => sendFailure(threadSends.value));

    /**
     * What the reply composer keeps for its place, the names its chips draw and what it last said
     * aloud, is the thread's, not the conversation's.
     */
    const threadComposerKey = computed((): string | null => {
        const root = drawnThread.value?.root;
        return root ? `thread:${root.id}` : null;
    });

    /** Who else is typing where each box types, drawn as a bubble at the end of its feed; null for no one. */
    const conversationTyping = computed((): Typing | null => shell.value.presence.typingIn(conversationQuoteKey.value));
    const threadTyping = computed((): Typing | null => shell.value.presence.typingIn(threadQuoteKey.value));

    /** A composer's @ query, searched among the people of the conversation it is in; null closes the search. */
    function onMentionQuery(row: SidebarRow | null, query: string | null): void {
        if (row && query !== null) {
            shell.value.mentions.search(row, query);
        }
        else {
            shell.value.mentions.closeSearch();
        }
    }

    /**
     * A composer took focus: the @ picker's first people are fetched now, so the first @ draws
     * them at once. Focus, not opening, so a person who only reads asks nothing.
     */
    function onComposerFocus(row: SidebarRow | null): void {
        if (row) {
            shell.value.mentions.warm(row);
        }
    }

    /**
     * A box's text changed: it is kept as its place's draft, told as typing in that place, and ends
     * the notice over the box, which spoke of what the box held before. A box handing back the
     * text its draft already holds, as a send that keeps its text does, is not the person typing.
     */
    function onDraftText(place: string | null, text: string): void {
        if (!place) {
            return;
        }
        const isChanged = shell.value.drafts.of(place).text !== text;
        shell.value.drafts.write(place, text);
        if (!isChanged) {
            return;
        }

        // the drawer's thread can be of a room other than the open one
        const thread = drawnThread.value;
        if (place === conversationQuoteKey.value && activeChannelId.value) {
            conversationTray.value?.endNotice();
            shell.value.presence.typed(activeChannelId.value, null, text);
        }
        else if (place === threadQuoteKey.value && thread) {
            threadTray.value?.endNotice();
            shell.value.presence.typed(thread.channelId, thread.rootId, text);
        }
    }

    /** A thread reply's also-send choice, kept with that thread's draft. */
    function onDraftAlsoSent(place: string | null, isAlsoSent: boolean): void {
        if (place) {
            shell.value.drafts.setAlsoSent(place, isAlsoSent);
        }
    }

    /** A chip drawn in a box: its name and photo are kept with that place's draft. */
    function onDraftMention(place: string | null, piece: DisplayPiece): void {
        if (place) {
            shell.value.drafts.addMention(place, piece);
        }
    }

    /**
     * A drag carrying files may be dropped anywhere on the conversation, where its composer takes
     * files, or holds words no file goes with, which says so rather than leave the browser to open it.
     */
    function onConversationDragOver(event: DragEvent): void {
        if ((dependencies.isBoxTaken() || (conversationTray.value && isConversationOpenToFiles())) && event.dataTransfer?.types?.includes("Files")) {
            event.preventDefault();
        }
    }

    function onConversationDrop(event: DragEvent): void {
        const files = event.dataTransfer?.files;
        if (event.defaultPrevented || !files?.length) {
            return;
        }

        if (dependencies.isBoxTaken()) {
            event.preventDefault();
            dependencies.refuseFiles();
            return;
        }

        if (!conversationTray.value || !isConversationOpenToFiles()) {
            return;
        }

        event.preventDefault();
        if (!shell.value.scheduled.choice(activeChannelId.value ?? "").at) {
            conversationTray.value.add(Array.from(files));
        }
    }

    /** The reply composer's send: to the thread alone unless its switch also sends it to the conversation. */
    function onSendReply(body: string, isAlsoSent?: boolean): Promise<void> | undefined {
        if (drawnThread.value) {
            return shell.value.sendReply(drawnThread.value.rootId, body, isAlsoSent === true);
        }
    }

    /** A composer's picker opened: its categories are fetched once for the page. */
    function onEmojiPickerOpen(): void {
        void shell.value.reactions.loadCatalog();
    }

    function onEmojiChosen(code: string): void {
        shell.value.reactions.recordRecent(code);
    }

    /** A strip's failed sends, oldest first, which the sender sends one at a time in that order. */
    function onRetry(localIds: string[]): void {
        if (!shell.value.terms.asks()) {
            void shell.value.sender.retryAll(localIds);
        }
    }

    function onRetryFailed(sends: PendingMessage[]): void {
        onRetry(retryableSends(sends).map(row => row.localId));
    }

    /** A strip's Delete drops the sends it speaks for; one refused for good is deleted from its own row. */
    function onDiscardFailed(sends: PendingMessage[]): void {
        retryableSends(sends).forEach(row => shell.value.sender.discard(row.localId));
    }

    /** A place's files waiting to go, or null where the platform answered no limits for files. */
    function trayOf(channelId: string | null, rootId?: number): AttachmentTray | null {
        return channelId && canAttach(shell.value.state.limits) ? shell.value.trayOf(channelId, rootId) : null;
    }

    function isConversationOpenToFiles(): boolean {
        return shell.value.state.isComposerOpen && !lockedReason(activeRow.value, shell.value.state.service);
    }

    /** What a composer's @ picker lists: the people found for the newest query, and @all where offered; with no room, none. */
    function mentionSourceFor(row: SidebarRow | null): MentionPickerSource | null {
        const picker = shell.value.mentions.state.picker;
        return row
            ? { canMention: row.can_mention, people: picker.people, isAllOffered: picker.isAllOffered, isAllRefused: picker.isAllRefused, isSearchFailed: picker.isSearchFailed, isAwaitingAnswer: picker.isAwaitingAnswer, isAwaitingFirstAnswer: picker.isAwaitingFirstAnswer }
            : null;
    }

    return {
        conversationTray, threadTray, conversationDraft, threadDraft, openingDraft, isAttachOffered, conversationSends, conversationFailure, repliesOutOfSight, threadSends, threadFailure, threadComposerKey, conversationTyping, threadTyping,
        onMentionQuery, onComposerFocus, onDraftText, onDraftAlsoSent, onDraftMention, onConversationDragOver, onConversationDrop,
        onSendReply, onEmojiPickerOpen, onEmojiChosen, onRetry, onRetryFailed, onDiscardFailed, mentionSourceFor
    };
}
