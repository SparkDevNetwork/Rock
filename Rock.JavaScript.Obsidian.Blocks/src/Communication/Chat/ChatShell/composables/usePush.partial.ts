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
// Web push on this browser. A browser that has been refused once can never be asked again, and
// Firefox and Safari ask only from a click, so the browser is asked only when the person clicks
// "Turn on notifications"; the church's setting decides when that button shows.
//
// The browser's permission belongs to whoever granted it, not to the person signed in now, so it
// never decides alone whose notifications this browser shows. A load registers only on this
// person's own yes on this browser, their Turn on, remembered here per church and person, which
// keeps the token current on every load after it. A sign-in that ends with the browser session (a
// phone-number sign-in, an impersonation, a password sign-in without Keep me logged in) never
// registers: closing the browser is no sign-out Rock sees, so the next person to open it would get
// this person's notifications.
//
// What decides whose notifications arrive here is the browser's own address, the subscription its
// token stands for, and never the order in which calls reach the platform. Letting go ends that
// address in the browser: a Turn off, a load that will not register, and the first Rock page after
// a sign-out (chatPushDismiss.js) each do. The next yes gets a new address, so a call about the old
// one that lands late, from another tab or from Rock's own sign-out, touches nothing that anybody
// listens at. It works with the platform out of reach; the platform's row is then dropped by the
// next load, or by the provider's answer that the address is gone.
//
// The address belongs to the browser, so every tab and that script take turns at it, and whoever
// would end it asks again, in its turn, whether that is still due. A page left open from the last
// person therefore never ends the next one's, nor drops the token their cookie names.
//
// The token goes to the platform under the person's token, through the one call path, and into a
// cookie: the Chat block is not on the page where a person signs out of Rock, so Rock reads the
// cookie there and takes this browser out of push itself.
//
// The church's prompt timing decides only when the header offers push unasked, and only to a
// person who has not chosen here. Chat settings shows this browser's push as one state and offers
// Turn on whatever that timing, since the person came to the setting themselves. Turn off is
// remembered as their choice; an unregister that fails keeps the cookie, so the next load asks again.
//
// Push owns this browser's alerts, so it owns their sound too: the page's player for two
// synthesized chimes, which the push worker hands each push that is not on screen. A browser lets
// a page play only after a press in it, so a push before then keeps the system's own sound.
import { ChatSettings } from "./useSession.partial";
import { CallResult } from "../platformCall.partial";
import { failedWords } from "../errors.partial";
import { ChatError } from "../types.partial";

/** What push reaches outside itself. */
export type PushDependencies = {
    /** The push settings the latest exchange answered. */
    settings: () => ChatSettings["push"];

    /** Whether the person's sign-in outlasts the browser session; one that does not never registers. */
    isSignInKept: () => boolean;

    /** Whether the browser is now signed in as somebody else, whose push is not this page's to end. */
    isAnotherSignedIn: () => boolean;

    /** The installation token and its public digest, only in the desktop app. */
    desktopDevice?: () => Promise<{ token: string, id: string }>;

    /** The path of the page the Chat block is on, which a tap on a notification opens. */
    pagePath: string;

    /** The browser's notification permission: default, granted or denied. */
    permission: () => string;

    /** Asks the browser for permission. Only ever called from a click. */
    requestPermission: () => Promise<string>;

    /** Registers the push worker for this page, answering its registration. */
    registerWorker: (pagePath: string) => Promise<WorkerRegistration>;

    /** Loads Firebase and answers this browser's messaging token. */
    getToken: (web: Record<string, unknown>, vapidKey: string, registration: unknown) => Promise<string>;

    /**
     * Takes this page's turn at the browser's push address, or at the desktop app's installation,
     * and ends it where the question, asked within the turn, says so or a sign-out was left
     * unfinished; the next token is then a new one. Rejects where it should have ended and could not.
     */
    endAddress: (isDue: () => boolean) => Promise<void>;

    /** Calls a platform function through the shell's one call path. */
    call: (name: string, args: Record<string, unknown>) => Promise<CallResult>;

    /** Keeps the token this browser may be registered under for Rock's sign-out, or clears it with null. */
    writeCookie: (token: string | null) => void;

    /** The token the cookie keeps from an earlier load, or null. */
    readCookie: () => string | null;

    /**
     * This person's choice of push on this browser, kept in its storage, or null where they never
     * chose; none keeps nothing, so only this load's Turn on registers.
     */
    choice?: { read: () => PushChoice | null, write: (choice: PushChoice) => void };
};

/** A person's own choice of push on one browser: their Turn on or their Turn off. */
export type PushChoice = "on" | "off";

/**
 * This browser's push as Chat settings draws it: offered, the browser's own box up, a Turn on on
 * its way, on, refused by the browser, not set up where the platform sent no Firebase values, or
 * not kept for a sign-in that ends with the browser session. Desktop distinguishes a person's
 * explicit Off from an offer to try again after registration failed.
 */
export type PushState = "off" | "offered" | "asking" | "turning_on" | "on" | "blocked" | "unavailable" | "not_kept";

/** The part of a ServiceWorkerRegistration push reads: the worker in each slot. */
export type WorkerRegistration = Pick<ServiceWorkerRegistration, "installing" | "waiting" | "active">;

/**
 * How long a new push worker may take to become active. A small script activates in well under a
 * second; past this the load gives up and the next one tries again.
 */
const workerActivationMs = 10000;

/** Push as the shell holds it. */
export type PushRegistration = {
    /** Registers where this person said yes here, or else lets go the browser's address. */
    start: () => Promise<ChatError | undefined>;

    /** Whether the "Turn on notifications" button shows. */
    isOffered: () => boolean;

    /** The person sent a message, which is when an after_send prompt shows. */
    noteSend: () => void;

    /**
     * The button was clicked: asks the browser where it must, and registers on a yes; answers why
     * the register failed, or null where it succeeded, was overtaken or the browser was not allowed.
     */
    turnOn: () => Promise<ChatError | null>;

    /** Takes this browser out of push and remembers it here; answers why notifications may still arrive, or null. */
    turnOff: () => Promise<ChatError | null>;

    /** This browser's push as Chat settings draws it. */
    state: () => PushState;

    /** Whether this installation is still listening for that device. */
    acceptsDesktop: (id: unknown) => boolean;

    /** Stops: nothing on its way registers, and nothing new starts. */
    stop: () => void;
};

/**
 * Creates push for this browser.
 *
 * @param dependencies What push reaches outside itself.
 *
 * @returns The registration.
 */
export function createPushRegistration(dependencies: PushDependencies): PushRegistration {
    let isStopped = false;
    let hasSent = false;

    /** How often this page let go. A register begun before the latest holds an address that has ended. */
    let timesLetGo = 0;

    /** Set while the browser's own permission box is up. */
    let isAsking = false;

    /** Set from a Turn on's click until it settles, so the row is busy and a second click does nothing. */
    let isTurningOn = false;

    /** The token this browser registered under on this load, which Turn off takes out. */
    let registeredToken: string | null = null;
    let desktopId: string | null = null;

    const readChoice = (): PushChoice | null => {
        try {
            return dependencies.choice?.read() ?? null;
        }
        catch {
            // a browser that blocks its storage remembers nothing, so only this load's Turn on registers
            return null;
        }
    };

    const writeChoice = (choice: PushChoice): void => {
        try {
            dependencies.choice?.write(choice);
        }
        catch {
            // as above
        }
    };

    /**
     * Whether a load registers: only on this person's own yes here, under a sign-in that outlasts
     * the browser session, while the browser still allows notifications.
     */
    const mayRegisterOnLoad = (): boolean => dependencies.isSignInKept() && (!!dependencies.desktopDevice || dependencies.permission() === "granted")
        && (dependencies.desktopDevice ? readChoice() !== "off" : readChoice() === "on");

    /**
     * Whether a register under way is still wanted: the sign-in and the choice are the browser's,
     * so a sign-out or a Turn off in another tab ends it too.
     */
    const isWanted = (): boolean => dependencies.isSignInKept() && readChoice() !== "off";

    const readCookie = (): string | null => {
        try {
            return dependencies.readCookie() || null;
        }
        catch {
            return null;
        }
    };

    /** Whether the platform sent the Firebase values push needs. */
    const isAvailable = (): boolean => !!dependencies.desktopDevice
        || (dependencies.settings().web !== null && dependencies.settings().vapid_key !== null);

    /**
     * Registers the worker, gets the token and gives it to the platform. Every await is checked
     * against the stop, a letting go and the person's sign-in and choice, so a page closed, signed
     * out or turned off halfway registers nothing afterwards.
     *
     * @returns Why it failed, or null where it registered or was overtaken.
     */
    async function register(): Promise<ChatError | null> {
        const push = dependencies.settings();
        const generation = timesLetGo;
        const isCurrent = (): boolean => !isStopped && generation === timesLetGo && isWanted();
        const failed = (text?: string | null): ChatError => ({
            code: "push.register_failed",
            severity: "failed",
            text: text ?? failedWords(dependencies.desktopDevice ? "Couldn't turn on notifications for this computer." : "Couldn't turn on notifications for this browser.").alone
        });

        try {
            // This page's turn comes after any letting go under way, whose address a token asked for
            // now would still stand for. A sign-out that cannot be finished ends the register too:
            // the browser may still be sent what is meant for the person who left.
            await dependencies.endAddress(() => false);
            if (!isCurrent()) {
                return null;
            }

            const device = dependencies.desktopDevice ? await dependencies.desktopDevice() : null;
            let token: string;
            if (device) {
                token = device.token;
            }
            else {
                const registration = await dependencies.registerWorker(dependencies.pagePath);
                if (!isCurrent()) {
                    return null;
                }

                await whenActive(registration);
                if (!isCurrent()) {
                    return null;
                }

                token = await dependencies.getToken(push.web as Record<string, unknown>, push.vapid_key as string, registration);
            }
            // a token no register was sent for reaches nobody, so it is left as it is
            if (!isCurrent()) {
                return null;
            }

            // Written before the call, since an answer that is lost can still leave a registration,
            // which Rock's sign-out must be able to find. The desktop app reads this cookie as
            // alerts being on, so there it waits for the answer; alerts there reach only the person
            // signed in, whatever is registered.
            if (!device) {
                dependencies.writeCookie(token);
            }

            const result = await dependencies.call("chat_register_device", { p_token: token, p_platform: device ? "desktop" : "web" }).catch(() => null);
            if (isStopped) {
                return null;
            }

            // Let go while the call was on its way: the address has ended, and the row that landed
            // after it, which even a lost answer can leave, goes too.
            if (!isCurrent()) {
                await drop(token);
                return null;
            }

            if (!result?.ok) {
                return failed(result?.error.text);
            }

            registeredToken = token;
            if (device) {
                desktopId = device.id;
                dependencies.writeCookie(token);
            }
            return null;
        }
        catch {
            // Push is extra: a browser that blocks it, or a Firebase that will not answer, leaves
            // chat working as before, and the next load tries again.
            return isCurrent() ? failed() : null;
        }
    }

    /**
     * Has the platform forget a token, whoever registered it, since it lets the holder of a token
     * remove it. The cookie is cleared only while it still names that token: a Turn on since then
     * has written its own. A failure leaves the cookie, so the next load asks again and Rock's
     * sign-out still reaches it.
     *
     * @returns Why it is not forgotten, no token to name included, or null.
     */
    async function drop(token: string | null): Promise<ChatError | null> {
        const result = token ? await dependencies.call("chat_unregister_device", { p_token: token }).catch(() => null) : null;
        if (result?.ok) {
            if (readCookie() === token) {
                dependencies.writeCookie(null);
            }
            return null;
        }

        return {
            code: "push.unregister_failed",
            severity: "failed",
            text: result?.error.text ?? failedWords("Couldn't turn off notifications for this browser.").alone
        };
    }

    /**
     * Takes this browser out of push, whoever registered it: ends its address, and has the platform
     * forget the token it was registered under. Nothing of it happens where somebody else is signed
     * in by then, or where this person said yes meanwhile. Either half alone stops the
     * notifications, so only both failing is a failure.
     */
    async function letGo(): Promise<ChatError | null> {
        timesLetGo++;
        const own = registeredToken;
        registeredToken = null;
        desktopId = null;

        let isDue = true;
        let token: string | null = null;
        const hasEnded = await dependencies.endAddress(() => {
            isDue = !dependencies.isAnotherSignedIn() && !mayRegisterOnLoad();
            // Read within the turn. The cookie names the token in use now, which another tab can have
            // changed since this page registered its own.
            token = isDue ? readCookie() ?? own : null;
            return isDue;
        }).then(() => true, () => false);

        const failure = isDue ? await drop(token) : null;
        return hasEnded ? null : failure;
    }

    /**
     * Settles once the registration has an active worker. On a browser's first visit the worker
     * is still installing, and a token asked for then waits on a push subscription that never
     * settles. navigator.serviceWorker.ready cannot be used: it waits for a worker whose scope
     * holds this page, and the push worker's scope is its own folder.
     */
    function whenActive(registration: WorkerRegistration): Promise<void> {
        // An update installs beside a worker that is already active, which push can use at once.
        const worker = registration.active ?? registration.waiting ?? registration.installing;
        if (worker?.state === "activated") {
            return Promise.resolve();
        }

        if (!worker) {
            return Promise.reject(new Error("The push registration holds no worker."));
        }

        return new Promise<void>((resolve, reject) => {
            const timer = window.setTimeout(() => finish(new Error("The push worker did not activate.")), workerActivationMs);

            function finish(error?: Error): void {
                window.clearTimeout(timer);
                worker?.removeEventListener("statechange", onStateChange);
                if (error) {
                    reject(error);
                }
                else {
                    resolve();
                }
            }

            function onStateChange(): void {
                if (worker?.state === "activated") {
                    finish();
                }
                else if (worker?.state === "redundant") {
                    finish(new Error("The push worker was discarded."));
                }
            }

            worker.addEventListener("statechange", onStateChange);
        });
    }

    return {
        start: async (): Promise<ChatError | undefined> => {
            if (isStopped || !isAvailable()) {
                return undefined;
            }

            if (mayRegisterOnLoad()) {
                const failure = await register();
                return dependencies.desktopDevice && failure ? failure : undefined;
            }

            // Nothing is said of a failure; the cookie keeps the token and the next load tries again.
            await letGo();
            return undefined;
        },

        // Unasked only to a person who has not chosen here, under a kept sign-in, while the
        // browser can still ask or already allows, and not from a Turn on's click or once this
        // load registered.
        isOffered: (): boolean => {
            if (dependencies.desktopDevice || isStopped || !isAvailable() || !dependencies.isSignInKept() || dependencies.permission() === "denied"
                || readChoice() !== null || registeredToken !== null || isTurningOn) {
                return false;
            }

            const prompt = dependencies.settings().prompt;
            return prompt === "offer" || (prompt === "after_send" && hasSent);
        },

        noteSend: (): void => {
            hasSent = true;
        },

        // One busy state from the click until the register settles, whether or not the browser
        // asks: the row draws it at once, and a second click while it lasts does nothing.
        turnOn: async (): Promise<ChatError | null> => {
            if (isStopped || !isAvailable() || !dependencies.isSignInKept() || isTurningOn) {
                return null;
            }

            isTurningOn = true;
            try {
                const generation = timesLetGo;
                // A browser that already allows notifications, by anyone's yes, needs no asking.
                if (!dependencies.desktopDevice && dependencies.permission() !== "granted") {
                    isAsking = true;
                    const answer = await dependencies.requestPermission().finally(() => {
                        isAsking = false;
                    });
                    // a box closed or answered no is the person's own answer, so nothing is said
                    if (isStopped || generation !== timesLetGo || answer !== "granted") {
                        return null;
                    }
                }

                writeChoice("on");
                return await register();
            }
            finally {
                isTurningOn = false;
            }
        },

        turnOff: async (): Promise<ChatError | null> => {
            if (isStopped) {
                return null;
            }

            writeChoice("off");
            return await letGo();
        },

        acceptsDesktop: id => !isStopped && desktopId !== null && desktopId === id && mayRegisterOnLoad(),

        state: (): PushState => {
            if (!isAvailable()) {
                return "unavailable";
            }

            if (!dependencies.isSignInKept()) {
                return "not_kept";
            }

            if (isAsking) {
                return "asking";
            }

            if (isTurningOn) {
                return "turning_on";
            }

            if (dependencies.desktopDevice) {
                if (readChoice() === "off") {
                    return "off";
                }
                return desktopId ? "on" : "offered";
            }

            const permission = dependencies.permission();
            if (permission === "denied") {
                return "blocked";
            }

            // a Turn off in another tab reads as off here too, before this page loads again
            return permission === "granted" && registeredToken !== null && readChoice() !== "off" ? "on" : "offered";
        },

        stop: (): void => {
            isStopped = true;
        }
    };
}

/** The sound a push asks for: the ordinary chime, or the one for mentions, direct messages and highlight words. */
export type PushSound = "message" | "mention";

/** The part of the browser's AudioContext the player uses. */
export type SoundAudio = Pick<AudioContext, "state" | "currentTime" | "destination" | "createOscillator" | "createGain" | "resume">;

/**
 * The page's player for the two chimes: the push worker hands it each push that is not on
 * screen, and Chat settings' Play previews a chime at the volume shown.
 */
export type SoundPlayer = {
    /** A pointer or key press anywhere in the page, the first of which makes the audio context. */
    notePress: () => void;
    /** Plays a chime at a volume of 0 to 100; false where this page may not play yet, so the banner keeps its sound. */
    play: (sound: PushSound, volume: number) => boolean;
    /**
     * Plays a chime the person pressed Play for. A context made in that very press reports
     * suspended until it starts, so it is woken and the chime plays once it runs.
     */
    preview: (sound: PushSound, volume: number) => void;
};

/**
 * Each chime's notes in hertz, synthesized so no sound file ships or loads: one soft note for a
 * message, and a rising fifth for what names the person, which reads as more urgent.
 */
const chimeNotes: Record<PushSound, number[]> = {
    message: [659.25],
    mention: [880, 1318.5]
};

/** The loudest a chime gets at full volume; a sine at full scale is harsh beside a system sound. */
const chimePeak = 0.3;

/** When each note starts after the one before, how long it takes to fade, and when its oscillator stops, in seconds. */
const noteGap = 0.12;
const noteFade = 0.35;
const noteLength = 0.4;

/**
 * Creates the page's sound player. A browser keeps a page silent until the person presses
 * something in it, so the audio context is made at the first press and never before: a context
 * made earlier would start suspended and play nothing.
 *
 * @param createAudio Makes the browser's audio context; one that throws or answers null means this browser plays nothing.
 *
 * @returns The player.
 */
export function createSoundPlayer(createAudio: () => SoundAudio | null): SoundPlayer {
    let audio: SoundAudio | null = null;
    let isMade = false;

    /** Plays a chime on a running context: true once its notes are set going. */
    function chime(sound: PushSound, volume: number): boolean {
        if (!audio || audio.state !== "running") {
            return false;
        }
        // An exponential ramp cannot reach zero, so silence is the smallest gain it takes.
        const peak = Math.max(0.0001, chimePeak * Math.min(100, Math.max(0, volume)) / 100);
        try {
            chimeNotes[sound].forEach((frequency, index) => {
                const context = audio as SoundAudio;
                const oscillator = context.createOscillator();
                const gain = context.createGain();
                const at = context.currentTime + index * noteGap;
                oscillator.type = "sine";
                oscillator.frequency.value = frequency;
                gain.gain.setValueAtTime(0.0001, at);
                gain.gain.exponentialRampToValueAtTime(peak, at + 0.01);
                gain.gain.exponentialRampToValueAtTime(0.0001, at + noteFade);
                oscillator.connect(gain);
                gain.connect(context.destination);
                oscillator.start(at);
                oscillator.stop(at + noteLength);
            });
        }
        catch {
            return false;
        }
        return true;
    }

    return {
        notePress: (): void => {
            if (isMade) {
                // A context the browser suspended since, as some do on a tab left in the
                // background, is woken by the person's next press.
                if (audio?.state === "suspended") {
                    void audio.resume().catch(() => undefined);
                }
                return;
            }
            isMade = true;
            try {
                audio = createAudio();
            }
            catch {
                // no audio in this browser: every push keeps its system sound
                audio = null;
            }
        },

        // A push answers at once whether it played, so the banner keeps its sound where it cannot;
        // it never wakes a context, as a chime played on a later press would come long after.
        play: (sound: PushSound, volume: number): boolean => chime(sound, volume),

        preview: (sound: PushSound, volume: number): void => {
            if (audio?.state === "suspended") {
                void audio.resume().then(() => chime(sound, volume)).catch(() => undefined);
                return;
            }
            chime(sound, volume);
        }
    };
}
