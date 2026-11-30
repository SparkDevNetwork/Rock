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

import { SlidingDateRange } from "@Obsidian/Utility/slidingDateRange";
import { ListItemBag } from "@Obsidian/ViewModels/Utility/listItemBag";

/** The person preferences the filters are kept in, named as the block reads them. */
export const enum PreferenceKey {
    FilterPerson = "filter-person",
    FilterChannel = "filter-channel",
    FilterReadDateRange = "filter-read-date-range"
}

/** The filters the settings modal edits. */
export type GridSettingsOptions = {
    person?: ListItemBag | null;
    channel?: ListItemBag | null;
    readDateRange?: SlidingDateRange | null;
};
