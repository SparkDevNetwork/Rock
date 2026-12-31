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
// Everything drawn over the frame, as one owner: a room's details and its choices, the person's
// Chat settings, a person's card and what it opens, a member row's Message and face, and the
// message actions' surfaces, which are the quote waiting in each composer, the editor open in a
// conversation or its thread, the delete confirm (a moderator's remove too), the block
// confirmation, Leave's question and the report's. Each closes with what
// it belongs to, and focus goes somewhere the person can see as it does, through the frame's one
// focus helper.
//
// The shell's message actions, rooms, profile, blocks and reports hold the state; this reads it for the
// place each part sits in, the conversation or the open thread, and moves focus as each one ends,
// so it needs the block's frame and elements, which the shell's half never sees.

import { computed, getCurrentScope, nextTick, onBeforeUnmount, provide, ref, Ref, shallowRef, watch, WatchStopHandle } from "vue";
import { failedWords, placeSentence } from "../errors.partial";
import { isOwnMessage } from "../feedLayout.partial";
import type { ChatShell } from "../shell.partial";
import { CardPlace, ChatError, ChatPerson, ColumnKind, PersonProfile, PersonRow, TimelineMessage } from "../types.partial";
import { calledName, personName } from "../ui/face.partial";
import type { MenuItem } from "../ui/menu.partial.obs";
import { ActionNotice, editTextsKey, MessageActionRequest, MessageActionsState, quoteKey, removedNotice } from "./useMessageActions.partial";
import { PersonProfileResult } from "./useProfile.partial";
import { ReportSubject } from "./useReports.partial";
import { shownMembers } from "./useMembers.partial";
import { RoomChoice } from "./usePrefs.partial";
import { leaveSentence } from "./useRooms.partial";
import { Frame } from "./useFrameView.partial";
import { FocusStopOptions } from "./useFrameFocus.partial";
import { rowBeside } from "./useGoneMessages.partial";

/** What the overlays read from the block: the shell and the open room, and the frame's panes, views and focus helper. */
export type OverlaysViewDependencies = {
    /** The block's shell, read on every use since a birthdate replaces it. */
    shell: Readonly<Ref<ChatShell>>;

    activeChannelId: Readonly<Ref<string | null>>;

    personAliasGuid: Readonly<Ref<string>>;

    /** The block's root, which holds every message and which focus goes back into as a dialog closes. */
    rootElement: Readonly<Ref<HTMLElement | undefined>>;

    /** The frame, whose panes and views the overlays open and close, and whose helper places focus. */
    frame: Pick<Frame, "panelKind" | "mainView" | "panelElement" | "mainElement" | "isPhone" | "drawnThread" | "rooms"
        | "closePanel" | "notePersonOpener" | "openPersonPanel" | "openFromMainView" | "openMainView" | "onListPanel" | "focusStop" | "returnFocus" | "askedHere">;

    /** Opens the reaction picker in the column that asked, for a message, under what asked. */
    openReactionPicker: (column: ColumnKind, channelId: string, message: TimelineMessage, opener: HTMLElement) => void;

    closeReactionPicker: () => void;

    showNotice: (notice: ActionNotice) => void;

    /** The church, which a channel's Rock group is at. */
    churchName: string;
};

/** Where a dialog asked from a card or a message was asked: the card's opener, the message, and whether it is in the thread drawer. */
type ReturnPlace = { anchor: HTMLElement | null, messageId: number | null, isInThread: boolean };

const nowhere: ReturnPlace = { anchor: null, messageId: null, isInThread: false };

/** What the overlays draw and the handlers their parts call. */
export type OverlaysView = ReturnType<typeof useOverlaysView>;

/**
 * Creates the dialogs', the card's and the message actions' state and the handlers their parts call.
 *
 * @param dependencies What the overlays read from the block.
 *
 * @returns The overlays' values and handlers.
 */
export function useOverlaysView(dependencies: OverlaysViewDependencies) {
    const { shell, activeChannelId, personAliasGuid, rootElement, frame, closeReactionPicker } = dependencies;
    const { panelKind, mainView, panelElement, mainElement, isPhone, drawnThread, closePanel, notePersonOpener, openPersonPanel, openFromMainView, openMainView, onListPanel, focusStop, returnFocus, askedHere } = frame;
    const { roomTitles, roomKinds } = frame.rooms;

    // #region Values

    /** Whether the open conversation's details are open in a phone's sheet; anywhere wider they are a panel in the column. */
    const isDetailsOpen = ref(false);
    let detailsOpener: HTMLElement | null = null;

    const isSettingsOpen = ref(false);

    /**
     * What asked for the profile card, which it is placed beside, and a count that draws each card
     * afresh. Where focus goes when the profile closes is the frame's, which every card tells.
     */
    const cardAnchor = shallowRef<HTMLElement | null>(null);
    const cardOpenCount = ref(0);

    /** Where the card stands, at the opener, or beside the panel its opener is in. */
    const cardPlace = ref<CardPlace>("opener");

    /** Where what opened the card was as it was pressed, and what focus goes back to once that has gone. */
    const cardPressed = shallowRef<DOMRect | null>(null);
    let cardReturn: ReturnPlace = nowhere;

    /** The face of a Members row the card was opened from, which the card's own face lines up with; null from anywhere else. */
    const cardFace = shallowRef<HTMLElement | null>(null);

    /**
     * Whom the person menu is about: the name, face or chip it was asked on, and their profile as
     * it is read, which says whether the two may write to each other.
     */
    const personAsked = shallowRef<{ opener: HTMLElement, personAliasGuid: string, channelId: string | null, read: Promise<PersonProfileResult> } | null>(null);

    /** Whether the person menu offers Message: at once for anyone the reader might write to, then as their profile says. */
    const isPersonMessageable = ref(false);

    /** Moved on by every change a member row's Message may not outlive; see the sync watcher below. */
    let memberMessageGeneration = 0;

    /**
     * What the block confirmation open now was asked from: the card's opener, the message it sits
     * in or was asked on, and whether that is in the thread drawer or the conversation.
     */
    let blockReturn: ReturnPlace = { anchor: null, messageId: null, isInThread: false };

    /** What the report's question open now was asked from, as for the block confirmation. */
    let reportReturn: ReturnPlace = { anchor: null, messageId: null, isInThread: false };

    /** Finds the Leave that asked its question, or what stands in its place by then, for focus as it closes. */
    let leaveReturn: () => HTMLElement | null = () => null;

    const deleteReturn: ReturnPlace = { anchor: null, messageId: null, isInThread: false };
    let forwardReturn: ReturnPlace = { anchor: null, messageId: null, isInThread: false };

    /** The wait for a just-blocked message to be drawn again, by Block or by a report with Also block, which finds focus again there. */
    let stopBlockRefocus: WatchStopHandle | null = null;

    // The block's own scope, so a wait begun once a block lands still ends when the block goes.
    const viewScope = getCurrentScope();

    // Every editor drawn under the block keeps its words with the shell open now, read at each use,
    // so a session begun afresh for someone else finds nothing the last person typed.
    provide(editTextsKey, {
        keepEditText: (...kept): void => shell.value.messageActions.keepEditText(...kept),
        keptEditText: (messageId: number): string | null => shell.value.messageActions.keptEditText(messageId),
        keptEditPieces: messageId => shell.value.messageActions.keptEditPieces(messageId),
        endIfLoginOver: () => shell.value.messageActions.endIfLoginOver()
    });

    // #endregion Values

    // #region Computed Values

    /** Where the conversation composer's quote waits. */
    const conversationQuoteKey = computed((): string | null => activeChannelId.value ? quoteKey(activeChannelId.value) : null);

    /** Where the open thread's quote waits, apart from its conversation's. */
    const threadQuoteKey = computed((): string | null => drawnThread.value ? quoteKey(drawnThread.value.channelId, drawnThread.value.rootId) : null);

    const conversationQuote = computed((): TimelineMessage | null => quoteAt(conversationQuoteKey.value));

    const threadQuote = computed((): TimelineMessage | null => quoteAt(threadQuoteKey.value));

    /** The message the delete confirm is open for, or null. */
    const confirmingDelete = computed((): MessageActionsState["confirmingDelete"] => shell.value.messageActions.state.confirmingDelete);

    /** Whether the confirm asks a moderator's remove of another's message rather than a delete of the person's own. */
    const isConfirmingRemove = computed((): boolean => confirmingDelete.value?.kind === "remove");

    const deleteTitle = computed((): string => isConfirmingRemove.value ? "Remove this message?" : "Delete this message?");

    /**
     * Where the message goes from, as the confirm says it: a channel by its name, written with no
     * "#", or this conversation. A remove says what takes its place, since it can be undone in Rock.
     */
    const deleteBody = computed((): string => {
        const channelId = confirmingDelete.value?.channelId;
        const where = channelId && roomKinds.value[channelId] === "channel" ? roomTitles.value[channelId] : "this conversation";
        return isConfirmingRemove.value
            ? `It will be replaced with "${removedNotice}" for everyone in ${where}.`
            : `It will be removed for everyone in ${where}. You can't undo this.`;
    });

    const deleteConfirmLabel = computed((): string => isConfirmingRemove.value ? "Remove" : "Delete");

    /** Whether Also block is offered: not for someone the person already blocked. */
    const canReportAlsoBlock = computed((): boolean => {
        const subject = shell.value.reports.state.subject;
        return !!subject && !shell.value.blocks.isBlocked(subject.person.person_alias_guid);
    });

    /** The block confirmation's title, which names the person as the card or the message did. */
    const blockTitle = computed((): string => {
        const person = shell.value.blocks.state.confirming;
        const name = person ? personName(person) : "";
        return name ? `Block ${name}?` : "Block this person?";
    });

    /** Leave's question names the room it was asked about, as the sidebar does. */
    const leaveTitle = computed((): string => `Leave ${shell.value.rooms.state.leaveQuestion?.title ?? ""}?`);

    const leaveBody = computed((): string => {
        const question = shell.value.rooms.state.leaveQuestion;
        return question ? leaveSentence(question, dependencies.churchName) : "";
    });

    const personMenuItems = computed((): MenuItem[] => [
        ...(isPersonMessageable.value ? [{ key: "message", label: "Message", icon: "message" }] : []),
        { key: "profile", label: "View profile", icon: "id-card" }
    ]);

    // #endregion Computed Values

    // #region Event Handlers

    /**
     * The card's Message: the conversation the two already have, else New message with the person
     * chosen. The card goes first, so it never stands over what opens.
     *
     * @param person Who to write to.
     * @param focus How focus moves, where the opening comes some time after its press.
     */
    function onCardMessage(person: PersonRow & Pick<PersonProfile, "dm_channel_id">, focus?: FocusStopOptions): void {
        shell.value.profile.closeCard();
        closePanel();
        if (person.dm_channel_id) {
            void openFromMainView(person.dm_channel_id, undefined, focus);
            return;
        }

        void openMainView("newdm", [{ person_alias_guid: person.person_alias_guid, nick_name: person.nick_name, last_name: person.last_name, avatar_url: person.avatar_url }], focus);
    }

    /** The details' Leave, about the conversation open now. */
    function onLeave(returnTo: () => HTMLElement | null): void {
        if (activeChannelId.value) {
            askLeave(activeChannelId.value, returnTo);
        }
    }

    /** Opens Leave's question about a room. */
    function askLeave(channelId: string, returnTo: () => HTMLElement | null): void {
        leaveReturn = returnTo;
        shell.value.rooms.askLeave(channelId);
    }

    function leaveReturnTarget(): HTMLElement | null {
        return leaveReturn();
    }

    function onCancelLeave(): void {
        shell.value.rooms.cancelLeave();
    }

    function onConfirmLeave(): void {
        void shell.value.rooms.confirmLeave();
    }

    function onTypeName(name: string): void {
        if (activeChannelId.value) {
            shell.value.rooms.typeName(activeChannelId.value, name);
        }
    }

    function onRename(name: string): void {
        const channelId = activeChannelId.value;
        if (channelId) {
            void shell.value.rooms.rename(channelId, name, () => activeChannelId.value === channelId && (panelKind.value === "details" || isDetailsOpen.value));
        }
    }

    /** The title is the way back even when the menu item that opened the details has gone. */
    function openDetails(title: HTMLElement): void {
        if (!isPhone.value) {
            void onListPanel("details");
            return;
        }

        detailsOpener = title;
        isDetailsOpen.value = true;
    }

    function detailsReturnTarget(): HTMLElement | null {
        const title = detailsOpener;
        detailsOpener = null;
        return title;
    }

    /** Closes the details where they are open: a phone's sheet, or the panel. */
    function closeDetails(): void {
        isDetailsOpen.value = false;
        if (panelKind.value === "details") {
            closePanel();
        }
    }

    /** A room's notify mode, star or hide: the open room's from its details or its header, any room's from its row's menu. */
    function onRoomChoice(channelId: string | null, choice: RoomChoice): void {
        void shell.value.prefs.choose(channelId, choice);
    }

    /** The card's Details: the profile moves into the panel column in full, and the card gives way to it. */
    function onCardDetails(): void {
        openPersonPanel();
    }

    /** The profile panel's Block asks as the card's does, the panel staying open under the confirmation. */
    function onPanelBlock(person: PersonProfile): void {
        askBlock(person);
    }

    /** The profile panel's Report asks as the card's does, the panel staying open under the question. */
    function onPanelReport(person: PersonProfile): void {
        askReport(personSubject(person));
    }

    /** Needs no confirmation, since everything comes back as it was; the panel stays on the person. */
    function onPanelUnblock(person: PersonProfile): void {
        void shell.value.blocks.unblock(person, false);
    }

    /** The person's own profile panel's Chat settings: the panel goes, so it never stands beside the dialog. */
    function onPanelSettings(): void {
        closePanel();
        isSettingsOpen.value = true;
    }

    /** A conversation the two share, from the profile panel: it opens in the conversation's place, the panel closing. */
    function onPanelOpenRoom(channelId: string): void {
        closePanel();
        void openFromMainView(channelId);
    }

    /** The card goes first, so the confirmation never stands under it, and focus comes back to what opened the card. */
    function onCardBlock(person: PersonProfile): void {
        shell.value.profile.closeCard();
        askBlock(person, cardReturn);
    }

    /** The card goes first, so the question never stands under it, and focus comes back to what opened the card. */
    function onCardReport(person: PersonProfile): void {
        const subject = personSubject(person);
        shell.value.profile.closeCard();
        askReport(subject, cardReturn);
    }

    /** Needs no confirmation, since everything comes back as it was. */
    function onCardUnblock(person: PersonProfile): void {
        shell.value.profile.closeCard();
        void shell.value.blocks.unblock(person, false);
    }

    function onSettingsUnblock(person: ChatPerson): void {
        void shell.value.blocks.unblock(person, true);
    }

    /** The card goes first, so it never stands over the dialog. */
    function onCardSettings(): void {
        shell.value.profile.closeCard();
        isSettingsOpen.value = true;
    }

    /**
     * The dialog gives focus back to what opened it; a card that opened it has gone, so focus then
     * goes to the sidebar's foot, or on a phone the title.
     */
    function closeSettings(): void {
        isSettingsOpen.value = false;
        void nextTick(() => {
            const active = document.activeElement;
            if (active && active !== document.body && rootElement.value?.contains(active)) {
                return;
            }

            if (isPhone.value) {
                focusStop(["header"], { within: "main" });
            }
            else {
                focusStop(["sidebar-me"]);
            }
        });
    }

    /** A member row's Message: the conversation with that person, or a draft for them, as New message would open it. */
    async function onMemberMessage(personAliasGuid: string): Promise<void> {
        const askedShell = shell.value;
        const channelId = askedShell.members.state.channelId;
        const member = shownMembers(askedShell.members.state).find(m => m.person_alias_guid === personAliasGuid);
        if (!member || !channelId) {
            return;
        }

        await messagePerson(askedShell.profile.readPerson(personAliasGuid, channelId), null);
    }

    /** A right-click on a name, a face or a mention's chip: whom it names is read as the menu opens. */
    function onPersonAsked(opener: HTMLElement): void {
        const personAliasGuid = opener.dataset.personOpener ?? "";
        const isInPanel = !!panelElement.value?.contains(opener);
        const channelId = (isInPanel ? panelKind.value === "members" ? shell.value.members.state.channelId : drawnThread.value?.channelId : null) ?? activeChannelId.value;
        const isSelf = isSamePerson(personAliasGuid);
        const read = shell.value.profile.readPerson(personAliasGuid, channelId);
        const asked = { opener, personAliasGuid, channelId, read };
        personAsked.value = asked;
        isPersonMessageable.value = !isSelf && shell.value.isNewMessageShown;
        void read.then(result => {
            if (result.ok && personAsked.value === asked) {
                isPersonMessageable.value = isMessageable(result.person);
            }
        });
    }

    /** The person menu's choice: their profile as a press on their name opens it, or the conversation with them. */
    function onPersonMenu(key: string): void {
        const asked = personAsked.value;
        if (key === "profile") {
            asked?.opener.click();
        }
        else if (asked) {
            void messagePerson(asked.read, asked.opener);
        }
    }

    /** Whether the two may write to each other, as the profile says. */
    function isMessageable(person: PersonProfile): boolean {
        return person.can_message && !person.is_inactive;
    }

    /**
     * Opens the conversation with someone once their profile is read, or says why it may not be.
     * A slow answer never replaces what the person went on to: another conversation, another
     * panel, or the box they are typing in.
     *
     * @param read Their profile, on its way.
     * @param opener What in the conversation asked, whose focus is no sign of going on; null from the panel.
     */
    async function messagePerson(read: Promise<PersonProfileResult>, opener: HTMLElement | null): Promise<void> {
        const askedShell = shell.value;
        const channelId = activeChannelId.value;
        const panel = panelKind.value;
        const generation = ++memberMessageGeneration;
        const isHere = askedHere();
        const result = await read;
        if (generation !== memberMessageGeneration || shell.value !== askedShell || activeChannelId.value !== channelId || panelKind.value !== panel) {
            return;
        }

        // Told to a person writing in the room beside the panel too, since nothing opens.
        if (!result.ok) {
            dependencies.showNotice({ code: "member-message", text: placeSentence(result.error, failedWords("Couldn't open the conversation.").alone), icon: "alert", tone: "failure", error: result.error });
            return;
        }

        if (!isHere()) {
            return;
        }

        // Message was offered before the profile could say otherwise, so the refusal is told in
        // the words their card says it in.
        if (!isMessageable(result.person)) {
            const called = calledName(result.person);
            const text = result.person.is_blocked ? `You blocked ${called}.` : `Direct messages aren't available with ${called}.`;
            dependencies.showNotice({ code: "member-message", text, icon: "alert", tone: "failure" });
            return;
        }

        // It never covers the conversation they have gone back to writing in.
        if (document.activeElement !== opener && mainElement.value?.contains(document.activeElement)) {
            return;
        }

        // What asked goes as the conversation or the panel does, so focus is lost, and moved, only if it is still there.
        onCardMessage(result.person, { isOnlyLost: true });
    }

    /**
     * Someone the sidebar's search found, opened as their card's Message would be. Where they could
     * not be read New message opens with them, which looks again and says what failed.
     */
    async function onFoundPerson(person: PersonRow): Promise<void> {
        const isHere = askedHere();
        const result = await shell.value.profile.readPerson(person.person_alias_guid, null);
        if (isHere()) {
            onCardMessage({ ...person, dm_channel_id: result.ok ? result.person.dm_channel_id : null });
        }
    }

    /**
     * A member row's face or name: the card is anchored on the row's button, beside the panel, its
     * face level with the row's, and Escape gives focus back to the row.
     */
    function onMemberPerson(personAliasGuid: string, who: HTMLElement, face: HTMLElement | null): void {
        const channelId = shell.value.members.state.channelId;
        if (!channelId) {
            return;
        }

        // Safari leaves a pressed button unfocused, and the card hands focus back to what held it.
        who.focus({ preventScroll: true });
        openCard(who, personAliasGuid, channelId, face, "panel");
    }

    /** The details' member count gives way to the members panel, which takes focus. */
    function onDetailsMembers(): void {
        isDetailsOpen.value = false;
        if (panelKind.value !== "members") {
            void onListPanel("members");
        }
    }

    /** Up in the empty conversation composer: the newest message the person could edit opens in place. */
    function onEditLast(): void {
        if (activeChannelId.value) {
            shell.value.messageActions.startEditNewest(activeChannelId.value);
        }
    }

    /** Up in the empty thread composer: the newest of the person's replies in that thread opens in place. */
    function onEditLastReply(): void {
        const thread = drawnThread.value;
        if (thread) {
            shell.value.messageActions.startEditNewest(thread.channelId, thread.rootId);
        }
    }

    function onCancelQuote(key: string | null): void {
        if (key) {
            shell.value.messageActions.cancelQuote(key);
        }
    }

    /**
     * A message's bar or menu asked for an action, in the conversation or, with its root, the open
     * thread. A quote waits in the composer of the place it was asked in, which takes focus.
     */
    function onMessageAction(request: MessageActionRequest, rootId: number | null): void {
        const channelId = rootId === null ? activeChannelId.value : drawnThread.value?.channelId ?? null;
        if (!channelId) {
            if (request.kind === "server") {
                request.onSettled?.();
            }
            return;
        }

        const actions = shell.value.messageActions;
        switch (request.kind) {
            case "quote":
                actions.startQuote(quoteKey(channelId, rootId), request.message);
                focusComposerIn(rootId);
                break;

            case "edit":
                actions.startEdit(channelId, request.message.id);
                break;

            // A closed editor hands focus back to the composer it was opened beside, so typing
            // carries on there, unless they are typing elsewhere by the time the save is answered; a
            // refused save keeps the editor and its focus.
            case "saveEdit":
                void actions.saveEdit(request.body, rootId, request.message.pieces).then(isSaved => {
                    if (isSaved) {
                        void returnFocus(["composer"], { within: rootId === null ? "main" : "panel", isTyping: true });
                    }
                });
                break;

            case "cancelEdit":
                actions.cancelEdit(request.message.id);
                focusComposerIn(rootId);
                break;

            case "copy":
                void actions.copy(request.message, request.text);
                break;

            // the conversation's link, or for a reply in the drawer its thread's
            case "link":
                void actions.copyLink(channelId, request.message);
                break;

            case "delete":
                deleteReturn.isInThread = rootId !== null;
                actions.askDelete(channelId, request.message);
                break;

            case "pin":
            case "unpin":
                void actions.setPinned(channelId, request.message, request.kind === "pin");
                break;

            // a thread keeps a place of its own, so only the conversation's feed offers it
            case "markUnread":
                if (rootId === null) {
                    void actions.markUnread(channelId, request.message);
                }
                break;

            // the row took focus as it was pressed, so the card going leaves it there
            case "removePreview":
                void actions.removePreview(channelId, request.message);
                break;

            // the confirmation names the sender as the message does
            case "block":
                askBlock({
                    person_alias_guid: request.message.person_alias_guid ?? "",
                    nick_name: request.message.sender_nick_name ?? null,
                    last_name: request.message.sender_last_name ?? null,
                    avatar_url: request.message.sender_avatar_url ?? null
                }, { anchor: null, messageId: request.message.id, isInThread: rootId !== null });
                break;

            // the question names the sender as the message does, or no one where it is withheld
            case "report":
                askReport({
                    kind: "message",
                    channelId,
                    messageId: request.message.id,
                    person: {
                        person_alias_guid: request.message.person_alias_guid ?? "",
                        nick_name: request.message.sender_nick_name ?? null,
                        last_name: request.message.sender_last_name ?? null,
                        avatar_url: request.message.sender_avatar_url ?? null
                    }
                }, { anchor: null, messageId: request.message.id, isInThread: rootId !== null });
                break;

            case "remove":
                deleteReturn.isInThread = rootId !== null;
                actions.askRemove(channelId, request.message);
                break;

            // the dialog gives focus back to the message it was asked on as it closes
            case "forward":
                forwardReturn = { anchor: null, messageId: request.message.id, isInThread: rootId !== null };
                shell.value.forwards.ask(channelId, request.message);
                break;

            // the author's direct message opens with the message quoted, and its box takes focus
            case "replyInDm":
                void shell.value.replyInDm(channelId, request.message, askedHere()).then(isOpening => {
                    if (isOpening) {
                        focusComposerIn(null);
                    }
                });
                break;

            case "server":
                void actions.runAction(channelId, request.message.id, request.action).finally(() => request.onSettled?.());
                break;

            case "react":
                void shell.value.reactions.toggleCode(channelId, request.message.id, request.code);
                break;

            case "openPicker":
                dependencies.openReactionPicker(rootId === null ? "conversation" : "thread", channelId, request.message, request.opener);
                break;

            // the person is read for the room the author or chip was pressed in
            case "person":
                openCard(request.anchor, request.personAliasGuid, channelId);
                break;
        }
    }

    function onCancelDelete(): void {
        deleteReturn.messageId = confirmingDelete.value?.message.id ?? null;
        shell.value.messageActions.cancelDelete();
    }

    function onConfirmDelete(): void {
        deleteReturn.messageId = confirmingDelete.value?.message.id ?? null;
        void shell.value.messageActions.confirmDelete();
    }

    function onCancelBlock(): void {
        shell.value.blocks.cancel();
    }

    function onCancelReport(): void {
        shell.value.reports.cancel();
    }

    /**
     * Sends the report; a refusal keeps the question and its focus, and a report taken closes it.
     * Taken with the person blocked too, focus follows their message to its quiet line, as Block's.
     */
    function onConfirmReport(): void {
        refocusOnceBlocked(shell.value.reports.confirm().then(outcome => outcome === "blocked"), reportReturn);
    }

    /** Blocks the person, focus following their message to its quiet line. */
    function onConfirmBlock(): void {
        refocusOnceBlocked(shell.value.blocks.confirm(), blockReturn);
    }

    // #endregion Event Handlers

    // #region Functions

    /** Opens a person's card for a room, or for none, at what was pressed unless told otherwise, drawn afresh each time. */
    function openCard(anchor: HTMLElement, personAliasGuid: string, channelId: string | null, face: HTMLElement | null = null, place: CardPlace = "opener"): void {
        cardAnchor.value = anchor;
        cardPressed.value = anchor.getBoundingClientRect();
        cardReturn = askedFrom(anchor);
        cardPlace.value = place;
        cardFace.value = face;
        cardOpenCount.value++;
        notePersonOpener(anchor);
        shell.value.profile.openCard(personAliasGuid, channelId);
        // A phone has no room for a glance beside the face, so the profile opens full screen at once.
        if (isPhone.value) {
            openPersonPanel();
        }
    }

    /** Whether an alias is the reader's own, as the page names them. */
    function isSamePerson(alias: string): boolean {
        return alias.toLowerCase() === personAliasGuid.value.toLowerCase();
    }

    /** The message open in the editor when it belongs to a conversation, else null. */
    function editingIdIn(channelId: string | null): number | null {
        const editing = shell.value.messageActions.state.editing;
        return editing && editing.channelId === channelId ? editing.messageId : null;
    }

    /** The refusal the open editor's last save met, when the editor belongs to a conversation. */
    function editErrorIn(channelId: string | null): ChatError | null {
        const editing = shell.value.messageActions.state.editing;
        return editing && editing.channelId === channelId ? editing.error : null;
    }

    /** Whether the open editor's save is out, when the editor belongs to a conversation. */
    function isEditSavingIn(channelId: string | null): boolean {
        const editing = shell.value.messageActions.state.editing;
        return !!editing && editing.channelId === channelId && editing.isSaving;
    }

    /** The message quoted under a key, if any. */
    function quoteAt(key: string | null): TimelineMessage | null {
        return key ? shell.value.messageActions.state.quotes[key] ?? null : null;
    }

    /** Whether a quote is the person's own, under any of their aliases when the page said so. */
    function isOwnQuote(quote: TimelineMessage | null): boolean {
        return !!quote && isOwnMessage(quote, personAliasGuid.value);
    }

    /**
     * Focuses the composer of the conversation, or of the thread drawer for a root, once it is
     * drawn. The person asked to type there, so a phone's keyboard rising is what they want.
     */
    function focusComposerIn(rootId: number | null): void {
        void nextTick(() => focusStop(["composer"], { within: rootId === null ? "main" : "panel", isTyping: true }));
    }

    /**
     * Once a block is taken, the person's message is drawn again as a quiet line after the screen
     * has been read again, which replaces the row focus went back to, so focus is found again there
     * if it fell. Block's confirmation and a report with Also block both end here. The wait ends
     * with the block, and once the reader has moved to another conversation or thread, where taking
     * focus later would pull them away from what they went to.
     */
    function refocusOnceBlocked(isBlocked: Promise<boolean>, place: ReturnPlace): void {
        const messageId = place.messageId;
        void isBlocked.then(isTaken => {
            if (!isTaken || messageId === null || viewScope?.active === false) {
                return;
            }

            const channelId = activeChannelId.value;
            const rootId = drawnThread.value?.rootId ?? null;
            const isMoved = (): boolean => activeChannelId.value !== channelId || (drawnThread.value?.rootId ?? null) !== rootId;
            const isBlockedCopy = (): boolean => [
                ...(channelId ? shell.value.timelines.state(channelId).messages : []),
                ...(drawnThread.value?.replies ?? []),
                ...(drawnThread.value?.root ? [drawnThread.value.root] : [])
            ].some(message => message.id === messageId && message.blocked === true);

            // ended once: the first look, made at once, may already find the outcome
            let isEnded = false;
            const wait = (): WatchStopHandle => watch(() => isMoved() ? "moved" : isBlockedCopy() ? "drawn" : "waiting", outcome => {
                if (outcome === "waiting" || isEnded) {
                    return;
                }
                isEnded = true;
                stopBlockRefocus?.();
                stopBlockRefocus = null;
                if (outcome === "moved") {
                    return;
                }
                void nextTick(() => {
                    const active = document.activeElement;
                    if (!active || active === document.body || !active.isConnected) {
                        returnTarget(place)?.focus({ preventScroll: true });
                    }
                });
            }, { immediate: true });
            const stop = viewScope ? viewScope.run(wait) ?? null : wait();
            if (isEnded) {
                stop?.();
            }
            else {
                stopBlockRefocus = stop;
            }
        });
    }

    /**
     * The message's row by id where it was asked, the thread drawer or the conversation, or the
     * quiet line of the run of blocked messages it has folded into there, which names every id it
     * holds. A later blocked line, or the same person's in the other place, is never taken for it.
     */
    function messageElement(messageId: number, isInThread: boolean): HTMLElement | null {
        const place = isInThread ? panelElement.value : mainElement.value;
        return place?.querySelector<HTMLElement>(`[data-message-id='${messageId}'], [data-reply-id='${messageId}'], [data-state='blocked'][data-blocked-ids~='${messageId}']`) ?? null;
    }

    /**
     * Opens the block confirmation for a person, from their card or one of their messages, with
     * what focus goes back to: what opened the card, else the message.
     */
    function askBlock(person: ChatPerson, from: ReturnPlace = nowhere): void {
        stopBlockRefocus?.();
        stopBlockRefocus = null;
        blockReturn = from;
        shell.value.blocks.ask(person);
    }

    /**
     * Opens the report's question for a message or a person, with what focus goes back to, as the
     * block confirmation does.
     */
    function askReport(subject: ReportSubject, from: ReturnPlace = nowhere): void {
        stopBlockRefocus?.();
        stopBlockRefocus = null;
        reportReturn = from;
        shell.value.reports.ask(subject);
    }

    /** A person reported from their card or profile, in the room the card was opened in. */
    function personSubject(person: PersonProfile): ReportSubject {
        return {
            kind: "person",
            channelId: shell.value.profile.state.card?.channelId ?? activeChannelId.value ?? "",
            person: { person_alias_guid: person.person_alias_guid, nick_name: person.nick_name, last_name: person.last_name, avatar_url: person.avatar_url }
        };
    }

    /** Where something pressed is, read as it is pressed: it can have left its message by the time focus is given back. */
    function askedFrom(anchor: HTMLElement): ReturnPlace {
        const row = anchor.closest<HTMLElement>("[data-message-id], [data-reply-id]");
        return {
            anchor,
            messageId: row ? Number(row.dataset.messageId ?? row.dataset.replyId) : null,
            isInThread: !!panelElement.value?.contains(anchor)
        };
    }

    /** What the card gives focus back to once what opened it has gone: its message or, deleted, the one beside it, else the column it was in. */
    function cardReturnTarget(): HTMLElement | null {
        return returnTarget(cardReturn) ?? focusStop([cardReturn.isInThread ? "panel-start" : "composer", "header"]);
    }

    /**
     * What a card, or a dialog asked from one or from a message, gives focus back to: what opened
     * the card, else the message, else the row beside it when it was deleted meanwhile.
     */
    function returnTarget(place: ReturnPlace): HTMLElement | null {
        const { anchor, messageId, isInThread } = place;
        if (anchor?.isConnected) {
            return anchor;
        }
        if (messageId === null) {
            return null;
        }
        return messageElement(messageId, isInThread)
            ?? rowBeside(isInThread ? panelElement.value : mainElement.value, messageId);
    }

    /** What the block confirmation gives focus back to as it closes. */
    function blockReturnTarget(): HTMLElement | null {
        return returnTarget(blockReturn);
    }

    /** What the report's question gives focus back to as it closes. */
    function reportReturnTarget(): HTMLElement | null {
        return returnTarget(reportReturn);
    }

    // More leaves with the action bar. Return directly to its message, even when the
    // browser left focus in the composer during a pointer click on More.
    function deleteReturnTarget(): HTMLElement | null {
        const target = returnTarget(deleteReturn);
        deleteReturn.messageId = null;
        return target;
    }

    /** What the forward dialog gives focus back to as it closes: the message it was asked on. */
    function forwardReturnTarget(): HTMLElement | null {
        return returnTarget(forwardReturn);
    }

    // #endregion Functions

    // #region Watchers

    // The blocked people are read as Chat settings opens, so the list is never older than the dialog.
    watch(isSettingsOpen, isOpen => {
        shell.value.blocks.state.isListShown = isOpen;
        if (isOpen) {
            void shell.value.blocks.load();
        }
    });

    // A Message belongs to this opening of Members, even if the same room's panel is closed and
    // reopened before Vue's next render, so it is invalidated at each change, not after batching.
    watch([shell, activeChannelId, panelKind], () => {
        memberMessageGeneration++;
    }, { flush: "sync" });

    // A picker or a card belongs to a message on screen, so another conversation or a full view
    // over it closes them, and the frame closes a profile in the panel column with its card; so
    // are the details, which belong to the conversation, and the question their Leave or Browse's asks.
    watch([activeChannelId, mainView], () => {
        closeReactionPicker();
        if (shell.value.profile.state.card) {
            shell.value.profile.closeCard();
        }
        isDetailsOpen.value = false;
        shell.value.rooms.cancelLeave();
    });

    // A room the person is no longer in, however that came about, leaves nothing to ask.
    watch(() => {
        const question = shell.value.rooms.state.leaveQuestion;
        return !!question && !shell.value.rooms.isMember(question.channelId);
    }, isOver => {
        if (isOver) {
            shell.value.rooms.cancelLeave();
        }
    });

    // Rock is asked each time a phone's sheet opens whether the person may rename the room, as its
    // rename door would answer now; the panel asks as it opens.
    watch(isDetailsOpen, isOpen => {
        if (isOpen && activeChannelId.value) {
            void shell.value.rooms.detailsOpened(activeChannelId.value);
        }
    });

    // Once the person has left, the room's details have nothing left to show.
    watch(() => activeChannelId.value ? shell.value.rooms.leaveOf(activeChannelId.value).kind : null, kind => {
        if (kind === "left") {
            closeDetails();
        }
    });

    // #endregion Watchers

    onBeforeUnmount(() => {
        memberMessageGeneration++;
    });

    return {
        isDetailsOpen, isSettingsOpen, cardAnchor, cardPressed, cardReturnTarget, cardPlace, cardFace, cardOpenCount, onCardMessage, onFoundPerson, onLeave, askLeave, leaveTitle, leaveBody, leaveReturnTarget, onCancelLeave, onConfirmLeave, onRename, onTypeName, openDetails, detailsReturnTarget, closeDetails, onRoomChoice,
        onCardDetails, onPanelBlock, onPanelUnblock, onPanelReport, onPanelSettings, onPanelOpenRoom, onCardBlock, onCardUnblock, onCardReport, onSettingsUnblock, onCardSettings, closeSettings, onMemberMessage, onMemberPerson, onDetailsMembers, personMenuItems, onPersonAsked, onPersonMenu,
        conversationQuoteKey, threadQuoteKey, conversationQuote, threadQuote, confirmingDelete, deleteTitle, deleteBody, deleteConfirmLabel, isOwnQuote,
        editingIdIn, editErrorIn, isEditSavingIn, onEditLast, onEditLastReply, onCancelQuote, onMessageAction, onCancelDelete, onConfirmDelete, deleteReturnTarget,
        askBlock, blockTitle, blockReturnTarget, onCancelBlock, onConfirmBlock,
        canReportAlsoBlock, reportReturnTarget, onCancelReport, onConfirmReport,
        forwardReturnTarget
    };
}
