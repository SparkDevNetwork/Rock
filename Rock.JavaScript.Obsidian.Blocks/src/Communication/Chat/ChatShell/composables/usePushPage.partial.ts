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

import { computed, Ref, watch } from "vue";
import type { ChatShell } from "../shell.partial";
import type { Frame } from "./useFrameView.partial";

// #region Types

type Banner = { title: string, options: NotificationOptions };
type Presentation = (payload: unknown, windows: { focused: boolean }[], play: (sound: string) => boolean,
    ask: (client: unknown, channelId: string, rootId?: string) => boolean) => Promise<Banner | null>;

declare global {
    interface Window {
        rockChatDesktop?: { show: () => void, badge: (count: number) => void };
        chatPushPresentation?: Presentation;
    }
}

let loading: Promise<Presentation> | null = null;

/** The same script is served by Rock to the web worker and the desktop page. */
function presentation(): Promise<Presentation> {
    if (window.chatPushPresentation) {
        return Promise.resolve(window.chatPushPresentation);
    }
    loading ??= new Promise<Presentation>((resolve, reject) => {
        const script = document.createElement("script");
        script.src = "/Scripts/Rock/Chat/chatPushWorker.js";
        script.onload = () => window.chatPushPresentation ? resolve(window.chatPushPresentation) : reject();
        script.onerror = () => reject();
        document.head.appendChild(script);
    });
    return loading;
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

    const notifications = new Set<Notification>();

    async function alert(payload: unknown, active: () => boolean): Promise<void> {
        const desktop = window.rockChatDesktop;
        if (!desktop) {
            return;
        }
        try {
            const present = await presentation();
            if (!active()) {
                return;
            }
            const banner = await present(payload, [{ focused: document.hasFocus() }],
                sound => active() && shell.value.playPushSound(sound), (_client, channel, root) => onScreen(channel, root));
            if (!banner || !active()) {
                return;
            }

            const notification = new Notification(banner.title, banner.options);
            notifications.add(notification);
            notification.onclose = () => notifications.delete(notification);
            notification.onerror = () => {
                notifications.delete(notification);
                if (active()) {
                    shell.value.state.push = "blocked";
                }
            };
            notification.onclick = () => {
                notification.close();
                const data = banner.options.data as { channel_id: string, parent_id?: string, message_id: string };
                if (active() && data.channel_id) {
                    desktop.show();
                    open(data.channel_id, data.parent_id, data.message_id);
                }
            };
        }
        catch {
            loading = null;
            if (active()) {
                shell.value.state.push = "blocked";
            }
        }
    }

    function closeAlerts(): void {
        notifications.forEach(notification => notification.close());
        notifications.clear();
    }

    if (window.rockChatDesktop) {
        watch(shell, (current, previous) => {
            previous?.listenForAlerts?.(null);
            closeAlerts();
            current.listenForAlerts?.(alert);
        }, { immediate: true });
        watch(() => shell.value.state.push, state => {
            if (state !== "on") {
                closeAlerts();
            }
        });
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
        navigator.serviceWorker?.addEventListener("message", onWorkerMessage);
        // On the window and captured, so a press anywhere counts, even one a part stops. A touch
        // lets a page play only as the finger lifts, so the lift is heard as well as the press.
        window.addEventListener("pointerdown", onPress, true);
        window.addEventListener("pointerup", onPress, true);
        window.addEventListener("keydown", onPress, true);
    }

    function detach(): void {
        shell.value.listenForAlerts?.(null);
        closeAlerts();
        navigator.serviceWorker?.removeEventListener("message", onWorkerMessage);
        window.removeEventListener("pointerdown", onPress, true);
        window.removeEventListener("pointerup", onPress, true);
        window.removeEventListener("keydown", onPress, true);
    }

    return { attach, detach };
}
