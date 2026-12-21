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
// A person's own AI in chat, joined to the rest of the shell: the settings, the message it prepared,
// and the way that message goes, which is the ordinary send under the message's own id.
import { InjectionKey } from "vue";
import { AiMessage, createAiCalls } from "./aiCalls.partial";
import { AiMessageDependencies, AiMessageHolder, createAiMessage } from "./composables/useAiMessage.partial";
import { AiSettingsHolder, createAiSettings } from "./composables/useAiSettings.partial";
import { DirectMessages } from "./composables/useDirectMessage.partial";
import { Profile } from "./composables/useProfile.partial";
import { Rooms } from "./composables/useRooms.partial";
import { Sender } from "./composables/useSend.partial";
import { ShellCall } from "./shellCall.partial";
import { PersonRow } from "./types.partial";

/**
 * Whether the person may let an AI use chat, as Rock says at the start: not at all, only once they
 * give their birth date, or allowed, when their own switch decides.
 */
export type AiAvailability = "hidden" | "birth_date_needed" | "allowed";

/** What Rock's session says about AI. */
export type AiSession = {
    aiState?: string | null;

    /** The address an app outside Rock connects to; without it, chat cannot say how to connect one. */
    aiServerAddress?: string | null;

    /** The page of the church's own assistant; without it, chat does not offer it. */
    aiAssistantUrl?: string | null;
};

/** What the AI part reaches in the rest of the shell. */
export type ShellAiDependencies = Pick<AiMessageDependencies, "page" | "now" | "notify"> & {
    session: AiSession;
    call: ShellCall["call"];
    modules: {
        directMessages: Pick<DirectMessages, "reach" | "chosen" | "boxText" | "edit">;
        rooms: Pick<Rooms, "conversationStarted">;
        profile: Pick<Profile, "readPerson">;
        sender: Pick<Sender, "sendPrepared">;
    };

    /** Puts a conversation on screen. */
    openRoom: (channelId: string) => Promise<unknown>;

    /** Puts words of the person's own in a conversation's box. */
    holdText: (channelId: string, text: string) => void;

    /** The person is sending there, so their typing turn and a Mark unread's hold end. */
    sending: (channelId: string, rootId: number | null) => void;

    /** A send went, for what counts them. */
    sent: () => void;

    announce: (text: string) => void;
};

/** The AI part a shell holds. */
export type ShellAi = {
    availability: AiAvailability;
    serverAddress: string | null;
    assistantUrl: string | null;
    message: AiMessageHolder;
    settings: AiSettingsHolder;

    /** The one person a message is for, where there is no conversation with them yet. */
    personOf: (message: AiMessage) => Promise<PersonRow | null>;

    stop: () => void;
};

/** Where Settings finds the AI part, from whichever shell is current. */
export const shellAiKey: InjectionKey<{ readonly current: ShellAi }> = Symbol("chat-ai");

/**
 * Creates the AI part.
 *
 * @param dependencies What it reaches in the rest of the shell.
 *
 * @returns The part.
 */
export function createShellAi(dependencies: ShellAiDependencies): ShellAi {
    const { session, modules } = dependencies;
    const calls = createAiCalls(dependencies.call);
    const availability: AiAvailability = session.aiState === "allowed" || session.aiState === "birth_date_needed" ? session.aiState : "hidden";
    const people = new Map<string, PersonRow>();

    async function personOf(message: AiMessage): Promise<PersonRow | null> {
        const alias = message.recipientId;
        if (!alias) {
            return null;
        }

        const known = people.get(alias);
        if (known) {
            return known;
        }

        const read = await modules.profile.readPerson(alias, null);
        const person: PersonRow = {
            person_alias_guid: alias,
            // unread, they still have the name the platform gave with the message
            nick_name: read?.nick_name ?? message.conversationName,
            last_name: read?.last_name ?? "",
            avatar_url: read?.avatar_url ?? null
        };
        if (read) {
            people.set(alias, person);
        }
        return person;
    }

    const message = createAiMessage({
        calls,
        isAllowed: availability === "allowed",
        isFramed: dependencies.page.window.top !== dependencies.page.window,
        page: dependencies.page,
        now: dependencies.now,
        notify: dependencies.notify,
        reach: async prepared => {
            const person = await personOf(prepared);
            if (!person) {
                return { ok: false, error: { code: "rpc.person_not_found", severity: "failed" } };
            }
            const { directMessages } = modules;
            const reached = await directMessages.reach(person);
            if (reached.ok) {
                // What the person was writing to them in New message goes on in the conversation that takes its
                // place. It moves before that loads, since by then New message may hold words to somebody else.
                const { chosen } = directMessages;
                const own = chosen.length === 1 && chosen[0].person_alias_guid.toLowerCase() === prepared.recipientId ? directMessages.boxText : "";
                if (own.trim()) {
                    dependencies.holdText(reached.channelId, own);
                    directMessages.edit("");
                }
                // The conversation has to be on screen before the message, so the person sees it go.
                modules.rooms.conversationStarted(reached.channelId, [person]);
                await dependencies.openRoom(reached.channelId);
            }
            return reached;
        },
        send: async (channelId, prepared, body) => {
            dependencies.sending(channelId, prepared.rootId);
            const result = await modules.sender.sendPrepared(channelId, body, prepared.id,
                prepared.rootId === null ? undefined : { parentId: prepared.rootId, isShownInChannel: false });
            dependencies.sent();
            return result;
        }
    });

    const settings = createAiSettings({
        calls,
        switched: isOn => {
            if (isOn) {
                void message.refresh();
            }
            else {
                message.clear();
            }
        },
        announce: dependencies.announce
    });

    return {
        availability,
        serverAddress: session.aiServerAddress?.trim() || null,
        assistantUrl: session.aiAssistantUrl?.trim() || null,
        message,
        settings,
        personOf,
        stop: () => {
            message.stop();
            settings.stop();
        }
    };
}
