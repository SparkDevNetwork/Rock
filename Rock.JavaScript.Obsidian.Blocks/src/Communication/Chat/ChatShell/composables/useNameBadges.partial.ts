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

import { computed, inject, InjectionKey, reactive, Ref, ref, shallowReactive, watch, watchEffect } from "vue";
import type { ChatBadge, TimelineMessage } from "../types.partial";
import type { ShellCall } from "../shellCall.partial";
import { createSpreadWait, resyncWaitMs } from "../shellLive.partial";
import type { RealtimeClientLike } from "./useRealtimeHub.partial";

/** Only badges the church still lists, in its order. */
export function badgesOf(badges: ChatBadge[], keys?: string[]): ChatBadge[] {
    if (!keys?.length) {
        return [];
    }
    const held = new Set(keys);
    return badges.filter(badge => held.has(badge.badge_key)).sort((a, b) => a.sort_order - b.sort_order);
}

type Reader = {
    register: (alias: string) => () => void;
    of: (alias: string) => ChatBadge[];
};

export const nameBadgesKey: InjectionKey<Reader> = Symbol("nameBadges");

/**
 * Names in a feed and its thread share a registration for each distinct author.
 *
 * @param author The author whose badges are drawn, if any are.
 * @param isStated Whether the message came from the platform with its sender. The person's own send
 * has not until its live copy brings it, so nothing is asked for it.
 */
export function useNameBadges(author: () => string | null, isStated: () => boolean): Readonly<Ref<ChatBadge[]>> {
    const reader = inject(nameBadgesKey, null);
    if (reader) {
        watch(() => isStated() ? author() : null, (alias, _, cleanup) => {
            if (alias) {
                cleanup(reader.register(alias.toLowerCase()));
            }
        }, { immediate: true });
    }

    return computed(() => {
        const alias = author();
        return alias && reader ? reader.of(alias.toLowerCase()) : [];
    });
}

export type NameBadges = Reader & {
    /** Messages as they arrive, live or in a page, each with its writer's badges. One without them says nothing. */
    carried: (messages: Pick<TimelineMessage, "person_alias_guid" | "sender_badge_keys" | "blocked">[]) => void;

    /**
     * Joins the organization's one topic, which every page hears whether or not it draws badges: a
     * badge changed, or chat was turned off, whose reason the last argument is handed.
     */
    start: (client: RealtimeClientLike, rejoin: (tries: number) => number, onClosed?: (reason: unknown) => void) => void;
    resync: () => void;
    stop: () => void;
};

/**
 * Keeps each person's badges as the newest message or read stated them. Only somebody on screen of
 * whom nothing is known is asked for, in batches after the render: after a change, or with a
 * platform that does not carry badges on a message yet.
 *
 * @param isHiddenHere Whether this person is the reader, who has turned their own profile details
 * off. Their own page does not wait for a read to show what they chose.
 */
export function createNameBadges(tenant: string, channel: () => string | null, catalog: () => ChatBadge[],
    call: ShellCall["call"], invalidateProfile: () => void, isHiddenHere: (alias: string) => boolean): NameBadges {
    const authors = reactive(new Map<string, number>());
    const answers = shallowReactive(new Map<string, string[]>());
    const joined = ref(false);
    let isDropped = false;
    let generation = 0;
    let detach: (() => void) | undefined;

    // Every page of the church hears of one person's change at once, so each reads after a wait of
    // its own and shows what it has until then. It names nobody, so what is known of anyone not on
    // screen is dropped, and asked for if they are drawn before a message brings it.
    const changeWait = createSpreadWait(() => {
        const room = channel();
        if (!room || !joined.value || catalog().length === 0) {
            clear();
            return;
        }
        generation++;
        const known = Array.from(answers.keys());
        known.filter(alias => !authors.has(alias)).forEach(alias => answers.delete(alias));
        readAll(room, known.filter(alias => authors.has(alias)));
    }, () => false);

    function clear(): void {
        changeWait.cancel();
        generation++;
        answers.clear();
    }

    function readProfileAgain(): void {
        if (catalog().length > 0) {
            invalidateProfile();
        }
    }

    // A pending read and a negative answer both reserve the name, so another row costs nothing.
    async function read(room: string, aliases: string[], version: number): Promise<void> {
        const result = await call("chat_name_badges", { p_channel_id: room, p_aliases: aliases });
        if (version !== generation) {
            return;
        }
        // a read that failed takes away what was shown, which the change it was for may have hidden
        const data = result.ok ? result.data as Record<string, string[]> : {};
        for (const alias of aliases) {
            if (authors.has(alias)) {
                answers.set(alias, data?.[alias] ?? []);
            }
        }
    }

    function readAll(room: string, aliases: string[]): void {
        for (let i = 0; i < aliases.length; i += 200) {
            void read(room, aliases.slice(i, i + 200), generation);
        }
    }

    const stopAuthors = watchEffect(() => {
        const room = channel();
        if (!room || !joined.value || catalog().length === 0) {
            return;
        }
        const missing = Array.from(authors.keys()).filter(alias => !answers.has(alias));
        missing.forEach(alias => answers.set(alias, []));
        readAll(room, missing);
    }, { flush: "post" });

    return {
        register(alias) {
            authors.set(alias, (authors.get(alias) ?? 0) + 1);
            return () => {
                const count = authors.get(alias) ?? 0;
                if (count > 1) {
                    authors.set(alias, count - 1);
                }
                else {
                    authors.delete(alias);
                }
            };
        },
        carried(messages) {
            for (const { person_alias_guid: alias, sender_badge_keys: keys, blocked } of messages) {
                if (alias && Array.isArray(keys) && !blocked) {
                    const held = answers.get(alias.toLowerCase());
                    if (held?.join() !== keys.join()) {
                        answers.set(alias.toLowerCase(), keys);
                    }
                }
            }
        },
        of: alias => isHiddenHere(alias) ? [] : badgesOf(catalog(), answers.get(alias)),
        start(client, rejoin, onClosed) {
            const topic = client.channel(`t:${tenant.toLowerCase()}:badges`, { config: { private: true } });
            topic.rejoinTimer.timerCalc = rejoin;
            let active = true;
            topic
                .on("broadcast", { event: "chat_state" }, message => {
                    // the event's own key names
                    /* eslint-disable-next-line @typescript-eslint/naming-convention */
                    const change = message.payload as { is_open?: unknown, reason?: unknown } | null | undefined;
                    if (active && change?.is_open === false) {
                        onClosed?.(change.reason);
                    }
                })
                .on("broadcast", { event: "badges.changed" }, () => {
                    if (active) {
                        changeWait.begin(resyncWaitMs);
                        readProfileAgain();
                    }
                })
                .subscribe(status => {
                    if (active) {
                        joined.value = status === "SUBSCRIBED";
                        // a change told while the topic was down never came, so what is held goes
                        if (isDropped || !joined.value) {
                            clear();
                        }
                        isDropped = !joined.value;
                        readProfileAgain();
                    }
                });
            detach = () => {
                active = false;
                joined.value = false;
                void client.removeChannel(topic);
            };
        },
        resync: clear,
        stop() {
            stopAuthors();
            detach?.();
            clear();
        }
    };
}
