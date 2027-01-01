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

namespace Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration
{
    /// <summary>
    /// What keeps part of chat from working, each cause by itself.
    /// </summary>
    public class ChatConfigurationAttentionBag
    {
        /// <summary>
        /// Gets or sets where chat's page is found, and who may view it is set.
        /// </summary>
        public string ChatPageUrl { get; set; }

        /// <summary>
        /// Gets or sets the day the subscription ends, as in "March 14", or null when no end is known.
        /// </summary>
        public string EndsOnText { get; set; }

        /// <summary>
        /// Gets or sets where the Chat Platform Events job is edited.
        /// </summary>
        public string EventsJobUrl { get; set; }

        /// <summary>
        /// Gets or sets whether the database's compatibility level is below the one the sync needs.
        /// </summary>
        public bool IsDatabaseTooOld { get; set; }

        /// <summary>
        /// Gets or sets whether the Chat Platform Events job runs and has not succeeded for a while.
        /// </summary>
        public bool IsEventsJobFailing { get; set; }

        /// <summary>
        /// Gets or sets whether the Chat Platform Events job is missing or inactive.
        /// </summary>
        public bool IsEventsJobOff { get; set; }

        /// <summary>
        /// Gets or sets whether Rock's job engine is not running.
        /// </summary>
        public bool IsJobEngineOff { get; set; }

        /// <summary>
        /// Gets or sets whether Rock has no public web address.
        /// </summary>
        public bool IsPublicAddressMissing { get; set; }

        /// <summary>
        /// Gets or sets whether the Chat Platform Sync job is missing or inactive.
        /// </summary>
        public bool IsSyncJobOff { get; set; }

        /// <summary>
        /// Gets or sets whether the sync has not finished for longer than it should take.
        /// </summary>
        public bool IsSyncLate { get; set; }

        /// <summary>
        /// Gets or sets when the sync last finished, as in "yesterday at 9:15 PM", or null when it never has.
        /// </summary>
        public string LastSyncedText { get; set; }

        /// <summary>
        /// Gets or sets why no missed message emails are sent, or null when nothing is wrong or they
        /// are off.
        /// </summary>
        public string MissedEmailProblem { get; set; }

        /// <summary>
        /// Gets or sets how many people only chat's page keeps out of chat, or null when it keeps out
        /// nobody or that is not known yet.
        /// </summary>
        public int? PeopleKeptOutByPageCount { get; set; }

        /// <summary>
        /// Gets or sets where Rock's public web address is set.
        /// </summary>
        public string PublicAddressUrl { get; set; }

        /// <summary>
        /// Gets or sets where the subscription is renewed.
        /// </summary>
        public string RenewUrl { get; set; }

        /// <summary>
        /// Gets or sets why a report may reach nobody by email, or null when at least two people can be
        /// emailed. It says nothing of whether there is a report.
        /// </summary>
        public string ReportEmailProblem { get; set; }

        /// <summary>
        /// Gets or sets where the Chat Platform Sync job is edited.
        /// </summary>
        public string SyncJobUrl { get; set; }
    }
}
