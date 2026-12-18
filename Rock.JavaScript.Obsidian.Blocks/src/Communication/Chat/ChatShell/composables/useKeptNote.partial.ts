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

// The line under a choice this computer could not keep, said once as it happens. Every row that
// offers one of the computer's choices draws its note from here, in Settings and in the welcome
// guide alike, so the words and the moment they are spoken are the same wherever it is chosen.

import { computed, ComputedRef, watch } from "vue";
import { useChatSession } from "../chatSession.partial";
import { useAnnouncer } from "../ui/announcer.partial";
import { Note } from "../ui/inlineNotice.partial.obs";

/**
 * Where the computer's choices are kept, in the words a person would use for it here.
 *
 * @returns "this device" on a phone, else "this computer".
 */
export function useKeptHere(): ComputedRef<string> {
    const { isPhone } = useChatSession();
    return computed(() => isPhone.value ? "this device" : "this computer");
}

/**
 * The note under one choice while the computer could not keep it, with Try again, announced the
 * moment it appears and not again each time the row is drawn.
 *
 * @param isUnkept Whether the computer could not keep the choice.
 * @param retry Keeps the choice once more.
 *
 * @returns The note, or null while the choice is kept.
 */
export function useKeptNote(isUnkept: () => boolean | undefined, retry: () => void): ComputedRef<Note | null> {
    const here = useKeptHere();
    const { announce } = useAnnouncer();
    const note = computed((): Note | null => isUnkept()
        ? { kind: "error", text: `Couldn't save this on ${here.value}, so it lasts until you reload.`, retry }
        : null);

    watch(note, (now, before) => {
        if (now && !before) {
            announce(now.text, "assertive");
        }
    });

    return note;
}
