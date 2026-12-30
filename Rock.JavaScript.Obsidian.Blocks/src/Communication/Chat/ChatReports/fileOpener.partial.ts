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
import { InjectionKey } from "vue";

/**
 * A page's own way to open a message's files, for one outside the chat, where no link to a file is
 * at hand. The chat itself provides none.
 */
export type FileOpener = {
    /** Whether this file can be opened from here. */
    canOpen: (fileId: string) => boolean;

    open: (fileId: string) => void;

    /** Why a file did not open, by its id. */
    problems: Record<string, string>;
};

export const fileOpenerKey: InjectionKey<FileOpener> = Symbol("chat-file-opener");
