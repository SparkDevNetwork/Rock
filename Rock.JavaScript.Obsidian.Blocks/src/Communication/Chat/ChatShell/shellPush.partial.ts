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
// This browser's push and the page's two chimes, as the shell offers them: the registration made
// once the first conversation is on screen, the person's Turn on and Turn off, the count of sends
// that offers it, and the player the push worker hands a push's sound to. It has its own state and
// lifetime (the registration, the player made at the first press), so it lives beside the shell
// rather than inside it.
import { keep } from "./composables/useComputerChoices.partial";
import { createPushRegistration, createSoundPlayer, PushChoice, PushDependencies, PushRegistration, PushSound } from "./composables/usePush.partial";
import type { NotifySettings } from "./composables/usePrefs.partial";
import type { ShellOptions, ShellState } from "./shell.partial";
import { ChatError } from "./types.partial";

/** What push and the chimes read from the shell. */
export type ShellPushDependencies = {
    state: ShellState;

    /** Everything the shell reaches outside itself that push and the chimes use. */
    options: Pick<ShellOptions, "push" | "storage" | "createAudio">;

    tenantId: string;
    personAliasGuid: string;

    /** The push settings the latest exchange answered. */
    settings: PushDependencies["settings"];
    backoff: (attempt: number) => number;

    /** Calls a platform function straight through the call path. */
    call: PushDependencies["call"];

    /** The person's notification settings, whose volumes each chime plays at. */
    notify: () => NotifySettings;

    /** Tells the person about a failure. */
    report: (error: ChatError) => void;
};

/** Push and the chimes, as the shell joins them to the rest. */
export type ShellPush = {
    /** Registers push once the first channel is on screen; a browser with none starts nothing. */
    start: () => Promise<void>;

    /** Delivers only events for the current registration. */
    alert: (payload: unknown) => void;
    listen: (listener: ((payload: unknown, active: () => boolean) => void) | null) => void;

    /** Counts a send toward offering notifications, which waits for the person's first send. */
    noteSend: () => void;

    /** The person turned on notifications for this browser. */
    turnOn: () => Promise<void>;

    /** The person turned off notifications for this browser. */
    turnOff: () => Promise<void>;

    /** A pointer or key press anywhere in the page, the first of which lets it play sounds. */
    notePress: () => void;

    /** Plays a push's sound at the person's volume: true once it plays, false where it cannot. */
    playPushSound: (sound: unknown) => boolean;

    /** Plays a chime at a volume, as Chat settings' Play does. */
    previewSound: (sound: PushSound, volume: number) => void;

    /** Stops push, which no longer offers itself. */
    stop: () => void;
};

/**
 * Creates this browser's push and the page's chimes.
 *
 * @param dependencies What push and the chimes read from the shell.
 *
 * @returns Push and the chimes.
 */
export function createShellPush(dependencies: ShellPushDependencies): ShellPush {
    const { state, options, tenantId, personAliasGuid, report } = dependencies;

    let push: PushRegistration | null = null;
    let listener: Parameters<ShellPush["listen"]>[0] = null;

    function alert(payload: unknown): void {
        const id = (payload as Record<string, unknown> | null)?.device_id;
        const registration = push;
        const active = (): boolean => registration === push && registration?.acceptsDesktop(id) === true && state.phase === "ready";
        if (active()) {
            listener?.(payload, active);
        }
    }

    // The page's player for the two chimes, kept for the page whatever push does, so a press made
    // before push starts still lets the page play.
    const sounds = createSoundPlayer(() => options.createAudio?.() ?? null);

    const pushOffKey = `rock-chat:push-off:${tenantId.toLowerCase()}:${personAliasGuid.toLowerCase()}`;

    /** A choice the browser could not keep, which holds until the page goes. */
    let unkeptChoice: PushChoice | null = null;

    let retry: ReturnType<typeof setTimeout> | null = null;

    function cancelRetry(): void {
        if (retry !== null) {
            clearTimeout(retry);
            retry = null;
        }
    }

    // Registration can fail at the same time as a refresh. Share the delay calculation,
    // keeping the two timers independent so neither retry can displace the other.
    function retryRegistration(registration: PushRegistration, attempt: number): void {
        if (options.push?.desktopDevice) {
            retry = setTimeout(() => void register(registration, attempt + 1), dependencies.backoff(attempt));
        }
    }

    async function register(registration: PushRegistration, attempt: number): Promise<void> {
        const failure = await registration.start();
        if (push !== registration) {
            return;
        }
        state.isPushOffered = registration.isOffered();
        state.push = registration.state();
        if (failure) {
            retryRegistration(registration, attempt);
        }
    }

    async function start(): Promise<void> {
        if (!options.push) {
            return;
        }

        push = createPushRegistration({
            ...options.push,
            settings: dependencies.settings,
            call: (name, args) => dependencies.call(name, args),
            // Per church and person, so each person on a shared browser keeps their own
            // choice. The key and its values are the ones a Turn off and Turn on always
            // wrote, "true" for off and "false" for on, so a yes given before is kept.
            choice: {
                read: () => {
                    if (unkeptChoice) {
                        return unkeptChoice;
                    }
                    const stored = options.storage?.getItem(pushOffKey);
                    return stored === "true" ? "off" : stored === "false" ? "on" : null;
                },
                write: choice => {
                    unkeptChoice = keep(pushOffKey, choice === "off" ? "true" : "false", () => options.storage) ? null : choice;
                    if (unkeptChoice) {
                        report({ code: "push.choice_not_kept", severity: "failed", text: "Couldn't save your notifications choice here, so it lasts until you reload." });
                    }
                }
            }
        });
        // drawn now, as a browser's first registration can take half a minute
        state.isPushOffered = push.isOffered();
        state.push = push.state();
        await register(push, 0);
    }

    function noteSend(): void {
        push?.noteSend();
        state.isPushOffered = push?.isOffered() ?? false;
    }

    async function turnOn(): Promise<void> {
        if (!push) {
            return;
        }

        // Busy from the click, the header's offer gone at once; on waits for the register to
        // settle, and a register that fails is told.
        cancelRetry();
        const turning = push.turnOn();
        state.isPushOffered = push.isOffered();
        state.push = push.state();
        const failure = await turning;
        if (!push) {
            return;
        }
        state.isPushOffered = push.isOffered();
        state.push = push.state();
        if (failure) {
            retryRegistration(push, 0);
            report(failure);
        }
    }

    async function turnOff(): Promise<void> {
        cancelRetry();
        const turning = push?.turnOff();
        if (options.push?.desktopDevice && push) {
            state.push = push.state();
        }
        const failure = await turning ?? null;
        state.push = push?.state() ?? "unavailable";
        if (failure) {
            report(failure);
        }
    }

    function playPushSound(sound: unknown): boolean {
        // only a sound this client knows is played; any other keeps the banner's own
        if (sound !== "message" && sound !== "mention") {
            return false;
        }
        const notify = dependencies.notify();
        return sounds.play(sound, sound === "message" ? notify.message_volume : notify.mention_volume);
    }

    function stop(): void {
        cancelRetry();
        push?.stop();
        push = null;
        state.isPushOffered = false;
    }

    return {
        alert,
        listen: handler => {
            listener = handler;
        },
        start,
        noteSend,
        turnOn,
        turnOff,
        notePress: () => sounds.notePress(),
        playPushSound,
        previewSound: (sound, volume) => {
            sounds.preview(sound, volume);
        },
        stop
    };
}
