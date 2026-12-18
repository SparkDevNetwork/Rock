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
// An installed plugin's component, fetched once a page load whoever asks first: a way in fetching
// it early as it is shown, or the part drawing it. A browser keeps a failed answer under its
// address, so the ask after a failure goes under another, whoever made the one that failed.
import { Component, markRaw } from "vue";

/** Each component's fetch, by its versioned address, while it is on its way or loaded. */
const fetches = new Map<string, Promise<Component>>();

/** How many times each component has been asked for. */
const tries = new Map<string, number>();

/**
 * Fetches a plugin's component, or gives the fetch already made.
 *
 * @param url The component's versioned address.
 *
 * @returns The component, raw so Vue never wraps it.
 */
export function loadPluginCode(url: string): Promise<Component> {
    const made = fetches.get(url);
    if (made) {
        return made;
    }

    const tried = tries.get(url) ?? 0;
    tries.set(url, tried + 1);
    const fetch = import(tried > 0 ? `${url}&try=${tried}` : url)
        .then(loaded => markRaw((loaded.default ?? loaded) as Component));
    fetches.set(url, fetch);
    fetch.catch(() => fetches.delete(url));
    return fetch;
}

/**
 * Fetches a plugin's component ahead of its first drawing, so it is drawn at once. A failure says
 * nothing here: the part drawing it asks again and says so if it fails there.
 *
 * @param url The component's versioned address.
 */
export function fetchPluginCodeEarly(url: string): void {
    loadPluginCode(url).catch(() => undefined);
}
