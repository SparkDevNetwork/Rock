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
// What the person allows their own AI, and what it did: read as Settings shows them, never before.
// A switch saves by the chat's one save rule, so it shows at once and goes back if it is refused.
import { reactive } from "vue";
import { AiActivity, AiApp, AiCalls, AiSettingKey, AiSettings } from "../aiCalls.partial";
import { failureWords, isConnectionCause } from "../errors.partial";
import { startOfDay } from "../feedLayout.partial";
import { ChatError } from "../types.partial";
import { Note } from "../ui/inlineNotice.partial.obs";
import { createSaveRule, failureNote, SaveOutcome } from "./saveRule.partial";

/** What the settings reach outside themselves. */
export type AiSettingsDependencies = {
    calls: Pick<AiCalls, "settings" | "save" | "disconnect" | "activity">;

    /** The person turned their AI on or off, once the platform holds it. */
    switched: (isOn: boolean) => void;

    /** Says a failure to a screen reader. */
    announce: (text: string) => void;
};

/** What the settings' screens draw. */
export type AiSettingsState = {
    /** What the person allows, or null until it is read. */
    settings: AiSettings | null;

    /** Why it could not be read, or null. */
    error: ChatError | null;

    /** The note under each switch: only a refused save's. */
    notes: Partial<Record<AiSettingKey, Note>>;

    /** The apps being disconnected, by id. */
    leaving: Record<string, boolean>;

    /** Why an app could not be disconnected, by its id. */
    appNotes: Record<string, Note>;

    /** What the AI did, newest first; null until it is read. */
    activity: AiActivity[] | null;

    hasMoreActivity: boolean;
    isActivityLoading: boolean;
    activityError: ChatError | null;
};

/** The settings a shell holds. */
export type AiSettingsHolder = {
    state: AiSettingsState;

    /** Reads what the person allows, as its section opens. */
    load: () => Promise<void>;

    /** Turns one of the two switches. */
    save: (key: AiSettingKey, value: boolean) => Promise<void>;

    disconnect: (app: AiApp) => Promise<void>;

    /** Reads what the AI did from the newest, as its page opens. */
    loadActivity: () => Promise<void>;

    /** The page after the last row. */
    moreActivity: () => Promise<void>;

    /** Chat is reached again: reads what the connection kept from being read, as the pages say it will. */
    resync: () => void;

    stop: () => void;
};

/**
 * Creates the holder of the person's AI settings.
 *
 * @param dependencies What it reaches outside itself.
 *
 * @returns The holder.
 */
export function createAiSettings(dependencies: AiSettingsDependencies): AiSettingsHolder {
    const { calls } = dependencies;
    const state = reactive<AiSettingsState>({
        settings: null, error: null, notes: {}, leaving: {}, appNotes: {},
        activity: null, hasMoreActivity: false, isActivityLoading: false, activityError: null
    });
    let isStopped = false;
    let reads = 0;
    let activityReads = 0;
    const rule = createSaveRule(() => isStopped);

    /** Takes what the platform answered; a switch whose save is still out keeps what the person chose. */
    function take(read: AiSettings, asked: number): void {
        const held = state.settings;
        state.settings = {
            ...read,
            isOn: held && rule.isOut("isOn", asked) ? held.isOn : read.isOn,
            isPrivateAllowed: held && rule.isOut("isPrivateAllowed", asked) ? held.isPrivateAllowed : read.isPrivateAllowed,
            // only a read counts; a change's answer leaves the count as it was
            activityCount: read.activityCount ?? held?.activityCount ?? null
        };
    }

    async function load(): Promise<void> {
        const read = ++reads;
        const asked = rule.savedThrough();
        state.error = null;
        const answer = await calls.settings(startOfDay(new Date()).toISOString());
        if (isStopped || read !== reads) {
            return;
        }
        if (answer.ok) {
            take(answer.data, asked);
        }
        else {
            state.error = answer.error;
        }
    }

    async function save(key: AiSettingKey, value: boolean): Promise<void> {
        const settings = state.settings;
        if (!settings || isStopped) {
            return;
        }

        delete state.notes[key];
        const isSaved = await rule.save(key, {
            was: settings[key],
            value,
            show: shown => {
                if (state.settings) {
                    state.settings[key] = shown;
                }
            },
            ask: async (): Promise<SaveOutcome> => {
                const answer = await calls.save(key, value);
                return answer.ok ? { isSaved: true } : { isSaved: false, failure: failureWords(answer.error) };
            },
            refused: failure => {
                state.notes[key] = failureNote(failure, () => void save(key, value));
                dependencies.announce(`Not saved. ${failure.alone}`);
            }
        });
        if (isSaved && !isStopped && key === "isOn") {
            dependencies.switched(value);
        }
    }

    async function disconnect(app: AiApp): Promise<void> {
        if (isStopped || state.leaving[app.id]) {
            return;
        }

        state.leaving[app.id] = true;
        delete state.appNotes[app.id];
        const asked = rule.savedThrough();
        const answer = await calls.disconnect(app.id);
        delete state.leaving[app.id];
        if (isStopped) {
            return;
        }
        if (answer.ok) {
            // a read asked before it would bring the app back
            reads++;
            take(answer.data, asked);
            return;
        }
        const failure = failureWords(answer.error);
        state.appNotes[app.id] = failureNote(failure, () => void disconnect(app));
        dependencies.announce(failure.alone);
    }

    async function readActivity(before: AiActivity | null): Promise<void> {
        const read = ++activityReads;
        state.isActivityLoading = true;
        state.activityError = null;
        const answer = await calls.activity(before);
        if (isStopped || read !== activityReads) {
            return;
        }
        state.isActivityLoading = false;
        if (!answer.ok) {
            state.activityError = answer.error;
            return;
        }
        state.activity = before ? [...(state.activity ?? []), ...answer.data.rows] : answer.data.rows;
        state.hasMoreActivity = answer.data.hasMore;
    }

    async function moreActivity(): Promise<void> {
        const rows = state.activity;
        if (rows?.length && state.hasMoreActivity && !state.isActivityLoading) {
            await readActivity(rows[rows.length - 1]);
        }
    }

    return {
        state,
        load,
        save,
        disconnect,

        loadActivity: () => {
            state.activity = null;
            return readActivity(null);
        },

        moreActivity,

        resync: () => {
            if (state.error && isConnectionCause(state.error)) {
                void load();
            }
            if (state.activityError && isConnectionCause(state.activityError)) {
                void (state.activity ? moreActivity() : readActivity(null));
            }
        },

        stop: () => {
            isStopped = true;
            rule.stop();
        }
    };
}
