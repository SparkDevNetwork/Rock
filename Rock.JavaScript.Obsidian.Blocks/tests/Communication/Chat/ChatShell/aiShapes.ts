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
// The AI part of a shell, for the specs that draw it: its state real and reactive, its calls recorded.
import { reactive } from "vue";
import { AiMessage } from "../../../../src/Communication/Chat/ChatShell/aiCalls.partial";
import { AiMessageHolder, AiMessageState } from "../../../../src/Communication/Chat/ChatShell/composables/useAiMessage.partial";
import { AiSettingsHolder, AiSettingsState } from "../../../../src/Communication/Chat/ChatShell/composables/useAiSettings.partial";
import { AiAvailability } from "../../../../src/Communication/Chat/ChatShell/shellAi.partial";

/** A stand-in for the AI part, whose state a spec sets. */
export type FakeAi = {
    availability: AiAvailability;
    serverAddress: string | null;
    assistantUrl: string | null;
    message: Omit<jest.Mocked<AiMessageHolder>, "state"> & { state: AiMessageState };
    settings: Omit<jest.Mocked<AiSettingsHolder>, "state"> & { state: AiSettingsState };
    personOf: jest.Mock;
    stop: jest.Mock;
};

/**
 * A message an AI prepared to a channel of 42, opened.
 *
 * @param changes What differs.
 *
 * @returns The message.
 */
export function preparedMessage(changes: Partial<AiMessage> = {}): AiMessage {
    return {
        id: "a1000000-0000-4000-8000-000000000001",
        appName: "Claude Code",
        conversationName: "Volunteer Team",
        channelId: "c0000001-0000-4000-8000-000000000000",
        rootId: null,
        recipientId: null,
        audience: { kind: "members", count: 42 },
        preparedAt: "2026-12-21T15:00:00Z",
        expiresAt: null,
        text: "Setup starts at 8.",
        ...changes
    };
}

/**
 * Creates the AI part.
 *
 * @param availability Whether the person may use an AI.
 *
 * @returns The part, with nothing prepared and no settings read.
 */
export function fakeAi(availability: AiAvailability = "hidden"): FakeAi {
    return {
        availability,
        serverAddress: null,
        assistantUrl: null,
        message: {
            state: reactive({ isOn: false, waiting: null, opened: null, text: "", refusal: null, ended: null, isSending: false, isDiscarding: false, isHeld: true }) as AiMessageState,
            isChanged: false,
            refresh: jest.fn(async () => undefined),
            open: jest.fn(async () => null),
            edit: jest.fn(),
            engage: jest.fn(),
            send: jest.fn(async () => undefined),
            discard: jest.fn(async () => undefined),
            lose: jest.fn(),
            retire: jest.fn(async () => ""),
            clear: jest.fn(),
            stop: jest.fn()
        },
        settings: {
            state: reactive({
                settings: null, error: null, notes: {}, leaving: {}, appNotes: {},
                activity: null, hasMoreActivity: false, isActivityLoading: false, activityError: null
            }) as AiSettingsState,
            load: jest.fn(async () => undefined),
            save: jest.fn(async () => undefined),
            disconnect: jest.fn(async () => undefined),
            loadActivity: jest.fn(async () => undefined),
            moreActivity: jest.fn(async () => undefined),
            resync: jest.fn(),
            stop: jest.fn()
        },
        personOf: jest.fn(async () => null),
        stop: jest.fn()
    };
}
