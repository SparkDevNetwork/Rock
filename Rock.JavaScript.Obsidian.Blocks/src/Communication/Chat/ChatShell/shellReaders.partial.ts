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
// What every part however deep reads of the shell's own records, provided once by the block: the
// first screen's reveal, the files' local copies and links, GIF search, what happened to each
// message, each face's status, and the problem report. Each reads through the one shell that is
// current, since a birthdate answer builds the shell again, so no part holds a shell that stopped.

import { provide, Ref } from "vue";
import { attachmentViewsKey } from "./composables/useAttachments.partial";
import { gifsKey } from "./composables/useGifs.partial";
import { shellAiKey } from "./shellAi.partial";
import { nameBadgesKey } from "./composables/useNameBadges.partial";
import { presenceStatusKey } from "./composables/usePresenceStatus.partial";
import { messageMotionKey } from "./messageMotion.partial";
import { pageRevealKey } from "./pageLoad.partial";
import { problemReportKey } from "./problemReport.partial";
import type { ChatShell } from "./shell.partial";

/**
 * Provides the shell's records to every part under the block, each read through the current shell.
 * Called once, by the block.
 *
 * @param shell The block's shell, read on every use since a birthdate replaces it.
 */
export function provideShellReaders(shell: Readonly<Ref<ChatShell>>): void {
    // Every photo and face joins the first screen's reveal: it reads when the page releases and
    // reports what it is still decoding through this. The shell is rebuilt after a birthdate
    // answer, so the reveal is read through it each time.
    provide(pageRevealKey, {
        get state() {
            return shell.value.reveal.state;
        },
        holdFace: decoded => shell.value.reveal.holdFace(decoded)
    });

    // Every row's files read the session's local copies and links through this, which follows the
    // shell when it is built again, so a row never holds a session that has gone.
    provide(attachmentViewsKey, {
        localCopyOf: id => shell.value.attachments.localCopyOf(id),
        links: {
            download: (item, anchor) => shell.value.attachments.links.download(item, anchor),
            copyPhoto: item => shell.value.attachments.links.copyPhoto(item),
            subscribe: items => shell.value.attachments.links.subscribe(items),
            linkOf: item => shell.value.attachments.links.linkOf(item),
            photoOf: item => shell.value.attachments.links.photoOf(item),
            photoFailed: item => shell.value.attachments.links.photoFailed(item),
            isFresh: item => shell.value.attachments.links.isFresh(item),
            fresh: item => shell.value.attachments.links.fresh(item)
        }
    });

    // Every composer's GIF search, which follows the shell when it is built again in the same way.
    provide(gifsKey, {
        isOn: () => shell.value.gifs.isOn(),
        search: (query, page, signal) => shell.value.gifs.search(query, page, signal),
        covers: () => shell.value.gifs.covers(),
        turnOff: () => shell.value.gifs.turnOff()
    });

    // Settings reads the person's own AI here, from whichever shell is current.
    provide(shellAiKey, {
        get current() {
            return shell.value.ai;
        }
    });

    // Every row and view reads what happened to its messages through this, from whichever shell is
    // current, so a row drawn after the shell is built again never reads a record that has stopped.
    // Read only: the shell's own stores are what record.
    provide(messageMotionKey, {
        now: () => shell.value.motion.now(),
        of: key => shell.value.motion.of(key),
        typingOf: place => shell.value.motion.typingOf(place),
        versionOf: place => shell.value.motion.versionOf(place),
        scope: () => shell.value.motion.scope()
    });

    provide(nameBadgesKey, {
        register: alias => shell.value.nameBadges.register(alias),
        of: alias => shell.value.nameBadges.of(alias)
    });

    // Every face that draws a status reads it here, from whichever shell is current. A face
    // registers its people with the shell it mounted under; the frame is drawn again for a new
    // shell, so no face outlives the store it registered with. Read only: presence alone writes it.
    provide(presenceStatusKey, {
        statusOf: guid => shell.value.presence.status.statusOf(guid),
        register: (people, rank) => shell.value.presence.status.register(people, rank),
        now: () => shell.value.presence.status.now()
    });

    // A message type or block drawn by its fallback is told to the platform, through whichever shell is current.
    provide(problemReportKey, {
        report: (kind, code, count, detail) => shell.value.problems.report(kind, code, count, detail)
    });
}
