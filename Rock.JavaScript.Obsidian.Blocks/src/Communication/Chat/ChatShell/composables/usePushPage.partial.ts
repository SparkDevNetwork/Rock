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
// The page's side of push: the push worker's asks and taps answered from the block, the press
// anywhere in the page that lets a chime play, and the app icon's count kept to the sidebar's. The
// shell holds push itself; this is what the block's page hears and draws for it, with listeners
// of its own that the block attaches as it mounts and lets go of as it unmounts.

import { computed, ref, Ref, watch } from "vue";
import { avatarHue } from "../ui/brand.partial";
import { avatarInitials } from "../ui/face.partial";
import { computeBackoff } from "../platformCall.partial";
import type { ChatShell } from "../shell.partial";
import type { LightOrDark } from "./useComputerChoices.partial";
import type { Frame } from "./useFrameView.partial";

// #region Types

type Banner = { title: string, options: NotificationOptions };
type Presentation = (payload: unknown, windows: { focused: boolean }[], play: (sound: string) => boolean,
    ask: (client: unknown, channelId: string, rootId?: string) => boolean) => Promise<Banner | null>;

type DesktopEvent = { type: "press", place: string } | { type: "refused" | "shown" };

declare global {
    // eslint-disable-next-line @typescript-eslint/naming-convention
    interface Window {
        rockChatDesktop?: {
            notify: (alert: { place: string, title: string, body: string, silent: boolean }, tag?: string, face?: Uint8Array) => void;
            dismiss: () => void;
            badge: (count: number) => void;
            /** True when nothing is wrong with alerts, including when none are expected. */
            live: (healthy: boolean) => void;
            listen: (handler: (event: DesktopEvent) => void) => () => void;

            /** Offers the native menus while this chat is ready. A null handler withdraws them. */
            actions?: (handler: ((key: string) => void) | null, choices?: { paused: boolean, canChange: boolean, canMessage: boolean, morning: string }) => void;

            /** The app's light or dark, set first when one is given; not in an app older than it. */
            appearance?: (value?: LightOrDark) => Promise<LightOrDark>;

            /**
             * Whether the app opens as the computer starts, set first when given, answering what now
             * holds, which differs from what was asked where the computer refused it; not in an app
             * older than it.
             */
            startup?: (value?: boolean) => Promise<boolean>;

            /** Has the app call this when its own menus changed either of those two; not in an app older than it. */
            changed?: (handler: () => void) => void;

            /** Shows a sample notification on this computer, silent and sent nowhere; not in an app older than the welcome guide. */
            sample?: () => void;
        };
        chatPushPresentation?: Presentation;
    }
}

/** What the push worker posts to a window of the site, in the worker's own names. */
/* eslint-disable-next-line @typescript-eslint/naming-convention */
type WorkerMessage = { type?: string, channel_id?: string, root_id?: string, message_id?: string, sound?: string };

/** What the page's side of push reads from the block. */
export type PushPageDependencies = {
    /** The block's shell, read on every use since a birthdate replaces it. */
    shell: Readonly<Ref<ChatShell>>;

    /** A push's tap brings what it was for to the front. */
    openPlace: Frame["openPlace"];
};

/** The page's side of push, as the block mounts it. */
export type PushPage = {
    /** Starts hearing the push worker and every press in the page. */
    attach: () => void;

    /** Stops hearing them. */
    detach: () => void;
};

// #endregion Types

/** Draw in the signed-in renderer. Only a fixed-size bitmap crosses into the app. */
async function alertFace(name: string, photo?: string): Promise<Uint8Array | undefined> {
    const canvas = document.createElement("canvas");
    canvas.width = canvas.height = 64;
    const context = canvas.getContext("2d");
    if (!context) {
        return undefined;
    }
    context.beginPath();
    context.arc(32, 32, 32, 0, Math.PI * 2);
    context.clip();

    // Read the actual avatar colors, including the current theme, from the chat sheet.
    const avatar = document.createElement("span");
    avatar.className = "chat-av";
    avatar.style.setProperty("--chat-av-hue", String(avatarHue(name)));
    avatar.style.position = "absolute";
    document.querySelector(".chat-shell")?.append(avatar);
    const style = getComputedStyle(avatar);
    context.fillStyle = style.backgroundColor;
    context.fillRect(0, 0, 64, 64);
    context.fillStyle = style.color;
    context.font = style.fontWeight + " 24px " + style.fontFamily;
    avatar.remove();

    let pictured = false;
    if (photo) {
        try {
            const url = new URL(photo, location.href);
            if (url.origin === location.origin && url.pathname.toLowerCase() === "/getimage.ashx") {
                const response = await fetch(url.href, {
                    mode: "same-origin", credentials: "same-origin", redirect: "error", cache: "no-store", signal: AbortSignal.timeout(1200)
                });
                if (response.ok && response.headers.get("Content-Type")?.startsWith("image/")) {
                    const image = await createImageBitmap(await response.blob());
                    const side = Math.min(image.width, image.height);
                    context.drawImage(image, (image.width - side) / 2, (image.height - side) / 2, side, side, 0, 0, 64, 64);
                    image.close();
                    pictured = true;
                }
            }
        }
        catch {
            // An expired, missing or slow photo still gets the person's initials.
        }
    }
    if (!pictured) {
        context.textAlign = "center";
        context.textBaseline = "middle";
        context.fillText(avatarInitials(name), 32, 32);
    }
    return new Uint8Array(context.getImageData(0, 0, 64, 64).data.buffer);
}

/**
 * Creates the page's side of push. The app icon's count is kept from here on.
 *
 * @param dependencies What the page's side of push reads from the block.
 *
 * @returns How the block attaches and lets go of its listeners.
 */
export function usePushPage(dependencies: PushPageDependencies): PushPage {
    const { shell, openPlace } = dependencies;

    /** The count on the app icon, from the sidebar, so reading what it counts clears it. */
    const appBadge = computed((): number => shell.value.appBadge());

    /** A press anywhere in the page, which a browser requires before the page may play a sound. */
    function onPress(): void {
        shell.value.notePress();
    }

    /**
     * The push worker asks whether a push's channel is on screen, so it can leave the banner out,
     * and after a tap tells this window which channel to open. A reply's push names its root: the
     * ask is then about the thread alone, since a reply kept to its thread is seen only in the
     * drawer, and the tap opens the thread at the reply over its conversation.
     */
    function onWorkerMessage(event: MessageEvent): void {
        const message = (event.data ?? {}) as WorkerMessage;
        if (message.type === "chat.push.is-open") {
            const isOpen = onScreen(message.channel_id, message.root_id);
            event.ports[0]?.postMessage({ open: isOpen });
        }
        // The worker hands one chat window the sound of a push not on screen; the answer says
        // whether it played, so the banner then shows silently or keeps the system sound.
        else if (message.type === "chat.push.play") {
            event.ports[0]?.postMessage({ played: shell.value.playPushSound(message.sound) });
        }
        else if (message.type === "chat.push.open" && message.channel_id) {
            open(message.channel_id, message.root_id, message.message_id);
        }
    }

    function onScreen(channelId?: string, root?: string): boolean {
        const rootId = messageIdOf(root);
        return rootId !== null ? shell.value.isThreadOnScreen(rootId) : !!channelId && shell.value.isChannelOnScreen(channelId);
    }

    function open(channelId: string, root?: string, message?: string): void {
        openPlace(channelId.toLowerCase(), messageIdOf(root), messageIdOf(message));
    }

    const desktop = window.rockChatDesktop;
    const isReady = ref(false);
    let stopListening: (() => void) | undefined;
    let retry: ReturnType<typeof setTimeout> | undefined;
    let script: HTMLScriptElement | undefined;
    let rules: Promise<Presentation>;

    /**
     * The newest alert this page took for each message, and for each message's reactions, whose
     * alerts are one banner of their own. Two dispatches about a message can finish in either
     * order, so the platform's number says which is newer, never the order they arrive in.
     */
    const newest = new Map<string, { order: number }>();

    // Start with the page. Alerts arriving during a failed load wait for the same rules
    // as the worker, and recheck their registration before playing or drawing anything.
    function loadRules(ready: (present: Presentation) => void, attempt = 0): void {
        if (window.chatPushPresentation) {
            isReady.value = true;
            ready(window.chatPushPresentation);
            return;
        }
        script = document.createElement("script");
        script.src = "/Scripts/Rock/Chat/chatPushWorker.js";
        script.onload = script.onerror = () => {
            script?.remove();
            if (window.chatPushPresentation) {
                isReady.value = true;
                ready(window.chatPushPresentation);
                return;
            }
            const limits = shell.value.state.limits;
            retry = setTimeout(() => loadRules(ready, attempt + 1),
                computeBackoff(attempt, limits.reconnect_base_ms, limits.reconnect_cap_ms, Math.random));
        };
        document.head.appendChild(script);
    }

    async function alert(payload: unknown, registered: () => boolean): Promise<void> {
        const owner = shell.value.state.alertOwner;
        const isOurs = (): boolean => !!owner && owner === shell.value.state.alertOwner && registered();
        const present = await rules;
        // The person's other computers hear this too, each with its own copy, which holds back nothing here.
        if (!isOurs()) {
            return;
        }

        const { data: sent } = payload as { data?: Pick<WorkerMessage, "message_id"> & { tag?: string, dispatch?: string } };
        const about = sent?.tag || sent?.message_id || "";
        // A platform older than the number sends none, and there the last to arrive is the newest.
        const mine = { order: Number(sent?.dispatch) || 0 };
        if ((newest.get(about)?.order ?? 0) > mine.order) {
            return;
        }
        newest.set(about, mine);
        const active = (): boolean => isOurs() && newest.get(about) === mine;

        const banner = await present(payload, [{ focused: document.hasFocus() }],
            sound => active() && shell.value.playPushSound(sound), (_client, channel, root) => onScreen(channel, root));
        if (!banner || !active()) {
            return;
        }
        const { data, body, silent, tag } = banner.options;
        let face: Uint8Array | undefined;
        if (tag && data.sender_name) {
            face = await alertFace(data.sender_name, data.sender_photo).catch(() => undefined);
            // An edit or a second reaction can overtake a slow photo for the first alert.
            if (!active()) {
                return;
            }
        }
        const place = JSON.stringify([owner, data.channel_id, data.parent_id, data.message_id]);
        // Earlier apps validate the original four fields and ignore extra arguments.
        desktop?.notify({ place, title: banner.title.slice(0, 100), body: (body ?? "").slice(0, 300), silent: !!silent }, tag, face);
    }

    function onDesktopEvent(event: DesktopEvent): void {
        const { state } = shell.value;
        if (event.type === "press") {
            // A press may reach a fresh page before sign-in. openPlace holds that link.
            let place: unknown;
            try {
                place = JSON.parse(event.place);
            }
            catch {
                return;
            }
            if (Array.isArray(place) && state.alertOwner && place[0] === state.alertOwner && typeof place[1] === "string"
                && (state.phase === "starting" || state.phase === "ready")) {
                open(place[1], place[2], place[3]);
            }
        }
        else if (state.push === "on" || state.push === "blocked") {
            state.push = event.type === "refused" ? "blocked" : "on";
        }
    }

    if (desktop) {
        rules = new Promise(resolve => loadRules(resolve));
        watch(shell, (current, previous) => {
            previous?.listenForAlerts?.(null);
            current.listenForAlerts?.(alert);
        }, { immediate: true });

        watch(() => shell.value.state.alertOwner, current => {
            // The window may reload with another person already signed in.
            const key = "rock-chat:alert-owner";
            try {
                const owner = localStorage.getItem(key);
                if (owner && owner !== current) {
                    desktop.dismiss();
                }
                localStorage.setItem(key, current ?? "");
            }
            catch {
                // Without storage there is no way to verify who drew the old alerts.
                desktop.dismiss();
            }
        }, { immediate: true, flush: "sync" });

        const registered = computed(() => shell.value.state.push === "on" || shell.value.state.push === "blocked");
        watch(() => {
            const state = shell.value.state;
            return state.push === "off" || state.push === "not_kept"
                || (registered.value && !!state.alertOwner && isReady.value && state.phase === "ready" && state.isPersonalJoined === true);
        }, healthy => desktop.live(healthy), { immediate: true });
        watch(registered, (on, wasOn) => {
            if (wasOn && !on) {
                newest.clear();
                desktop.dismiss();
            }
        }, { flush: "sync" });
        watch(() => shell.value.state.gate === "sign_in_required", signedOut => {
            if (signedOut) {
                desktop.dismiss();
                document.documentElement.setAttribute("data-sign-in-required", "true");
            }
            else {
                document.documentElement.removeAttribute("data-sign-in-required");
            }
        }, { immediate: true });
    }

    /** A message id the worker posted as a string, or null when it is not one. */
    function messageIdOf(value: string | undefined): number | null {
        const id = Number(value);
        return value && Number.isSafeInteger(id) && id > 0 ? id : null;
    }

    // From the first sidebar the page loads, a count of none included, so a badge a mention push
    // left behind is cleared once the person has read it.
    watch([appBadge, (): string => shell.value.state.phase], ([count, phase]) => {
        if (phase !== "ready") {
            return;
        }

        if (window.rockChatDesktop) {
            window.rockChatDesktop.badge(count);
            return;
        }

        // Only where the site is installed as an app does the browser draw it; elsewhere a no-op.
        const badging = navigator as Navigator & { setAppBadge?: (count?: number) => Promise<void>, clearAppBadge?: () => Promise<void> };
        const done = count > 0 ? badging.setAppBadge?.(count) : badging.clearAppBadge?.();
        void done?.catch(() => undefined);
    });

    function attach(): void {
        if (desktop) {
            stopListening = desktop.listen(onDesktopEvent);
        }
        else {
            navigator.serviceWorker?.addEventListener("message", onWorkerMessage);
        }
        // On the window and captured, so a press anywhere counts, even one a part stops. A touch
        // lets a page play only as the finger lifts, so the lift is heard as well as the press.
        window.addEventListener("pointerdown", onPress, true);
        window.addEventListener("pointerup", onPress, true);
        window.addEventListener("keydown", onPress, true);
    }

    function detach(): void {
        newest.clear();
        shell.value.listenForAlerts?.(null);
        stopListening?.();
        desktop?.live(false);
        clearTimeout(retry);
        if (script) {
            script.onload = script.onerror = null;
            script.remove();
        }
        navigator.serviceWorker?.removeEventListener("message", onWorkerMessage);
        window.removeEventListener("pointerdown", onPress, true);
        window.removeEventListener("pointerup", onPress, true);
        window.removeEventListener("keydown", onPress, true);
    }

    return { attach, detach };
}
