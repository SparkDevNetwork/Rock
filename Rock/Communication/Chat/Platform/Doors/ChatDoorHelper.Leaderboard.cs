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
using System;
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Configuration;
using Rock.Data;
using Rock.Lava;
using Rock.Model;
using Rock.ViewModels.Blocks.Communication.Chat.ChatLeaderboard;

namespace Rock.Communication.Chat.Platform.Doors
{
    /*
        The Chat Leaderboard: who has points over a week, 30 days or all time, as one person may see
        it. The chat platform decides who is listed and in what place, asked with that person's own
        token. Rock adds the address of each person's profile, and draws the lot
        through the block's template.
    */
    internal static partial class ChatDoorHelper
    {
        #region Leaderboard

        /// <summary>
        /// The most people the platform lists at once.
        /// </summary>
        internal const int MostLeaderboardPeople = 2000;

        /// <summary>
        /// Said to somebody whom chat does not admit, for whatever reason.
        /// </summary>
        internal const string LeaderboardClosedNotice = "Chat is not open to you, so there are no points to show.";

        /// <summary>
        /// Said to somebody who never opened chat, whom the platform does not know yet.
        /// </summary>
        internal const string LeaderboardOpenChatNotice = "Open chat first, then come back here to see who has points.";

        /// <summary>
        /// Said while the organization has points turned off.
        /// </summary>
        internal const string LeaderboardOffNotice = "Chat Points is turned off.";

        /// <summary>
        /// The periods the leaderboard has, as its template and its page name them, each with its days.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, int?> LeaderboardPeriods = new Dictionary<string, int?>
        {
            ["week"] = 7,
            ["month"] = 30,
            ["all"] = null
        };

        /// <summary>
        /// Reads the leaderboard as somebody chat admits may see it. Looking enrols nobody.
        /// </summary>
        /// <param name="viewer">The person looking, whom chat admits.</param>
        /// <param name="period">One of <see cref="LeaderboardPeriods"/>.</param>
        /// <param name="count">How many people to list at most.</param>
        /// <param name="render">Draws the template with the leaderboard's own merge fields.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="client">Asks the platform as the person.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <param name="cancellationToken">Ends the call early.</param>
        /// <returns>The leaderboard or why there is none, or null where the platform gave no answer.</returns>
        internal static async Task<ChatLeaderboardBag> ReadLeaderboardAsync( Person viewer, string period, int count, Func<Dictionary<string, object>, string> render,
            ChatPlatformConfiguration configuration, ChatPersonClient client, RockContext rockContext, CancellationToken cancellationToken )
        {
            if ( !IsEnrolledInChat( viewer.Id, rockContext ) )
            {
                return new ChatLeaderboardBag { Notice = LeaderboardOpenChatNotice };
            }

            var arguments = new JObject
            {
                ["p_days"] = LeaderboardPeriods[period],
                ["p_limit"] = Math.Max( 1, Math.Min( count, MostLeaderboardPeople ) )
            };

            // Comes back to the request: addresses and the template are made from it below.
            var answer = await client.CallAsync( viewer, "chat_list_points", arguments, cancellationToken );

            if ( !answer.IsOk || !( answer.Value is JObject standings ) )
            {
                // Its arguments are always ones the platform takes, so all it can call bad is that points are off.
                var notice = answer.Code == "rpc.bad_request" ? LeaderboardOffNotice
                    : answer.Code == ChatPersonClient.SessionRefusedCode || answer.Code == "authz.not_live_person" ? LeaderboardClosedNotice
                    : null;

                return notice == null ? null : new ChatLeaderboardBag { Notice = notice };
            }

            var peopleCount = ( int ) standings["people_count"];
            if ( peopleCount == 0 )
            {
                return new ChatLeaderboardBag();
            }

            var mine = standings["mine"];
            var fields = new Dictionary<string, object>
            {
                ["Period"] = period,
                ["People"] = ToLeaderboardPeople( ( JArray ) standings["people"], viewer, configuration, rockContext ),
                ["PeopleCount"] = peopleCount,
                ["Mine"] = new LeaderboardMineInfo
                {
                    Place = ( int? ) mine["place"],
                    Points = ( int ) mine["points"],
                    IsTied = ( bool ) mine["is_tied"]
                },
                ["PointsIconUrl"] = ChatPointsIcon.UrlOf( configuration.PointsIconGuid ) ?? string.Empty
            };

            return new ChatLeaderboardBag { Html = render( fields ) };
        }

        /// <summary>
        /// The people as the template may read them: their own words, photo and numbers, never their
        /// record or a key to it, since a template is written for everyone who looks.
        /// </summary>
        /// <param name="listed">The people the platform listed, in order.</param>
        /// <param name="viewer">The person looking.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The people in the same order.</returns>
        private static List<LeaderboardPersonInfo> ToLeaderboardPeople( JArray listed, Person viewer, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var aliasGuids = listed.Select( person => ( Guid ) person["person_alias_guid"] ).ToList();
            var known = new PersonAliasService( rockContext ).Queryable()
                .AsNoTracking()
                .Where( alias => aliasGuids.Contains( alias.Guid ) )
                .Select( alias => new { alias.Guid, alias.Person } )
                .ToDictionary( alias => alias.Guid, alias => alias.Person );
            var profileUrls = known.Keys
                .Zip( PersonProfileUrlsOf( configuration, viewer, known.Values ), ( aliasGuid, url ) => (aliasGuid, url) )
                .ToDictionary( profile => profile.aliasGuid, profile => profile.url );

            return listed.Select( person => new LeaderboardPersonInfo
            {
                Place = ( int ) person["place"],
                Points = ( int ) person["points"],
                Name = $"{( string ) person["nick_name"]} {( string ) person["last_name"]}".Trim(),
                PhotoUrl = ( string ) person["avatar_url"] ?? InitialsUrlOf( ( string ) person["nick_name"], ( string ) person["last_name"] ),

                // Somebody removed from Rock a moment ago is still the platform's to list, by name alone.
                ProfileUrl = profileUrls.GetValueOrNull( ( Guid ) person["person_alias_guid"] ) ?? string.Empty
            } ).ToList();
        }

        /// <summary>
        /// The picture of somebody without a photo. Rock's own address for it names their gender and
        /// whether they are a child, which everyone who opens the page could read.
        /// </summary>
        private static string InitialsUrlOf( string nickName, string lastName )
        {
            var initials = $"{nickName.Truncate( 1, false )}{lastName.Truncate( 1, false )}";

            return RockApp.Current.ResolveRockUrl( $"~/GetAvatar.ashx?Text={initials.UrlEncode()}" );
        }

        /// <summary>
        /// One person on the leaderboard, as its template reads them.
        /// </summary>
        private sealed class LeaderboardPersonInfo : LavaDataObject
        {
            /// <summary>
            /// Gets or sets their place, which people with as many points share.
            /// </summary>
            public int Place { get; set; }

            /// <summary>
            /// Gets or sets their points in the period.
            /// </summary>
            public int Points { get; set; }

            /// <summary>
            /// Gets or sets their name as chat shows it. A template has to escape it.
            /// </summary>
            public string Name { get; set; }

            /// <summary>
            /// Gets or sets the address of their photo, or of their initials.
            /// </summary>
            public string PhotoUrl { get; set; }

            /// <summary>
            /// Gets or sets where View Profile leads for them, or blank where the person looking may not go there.
            /// </summary>
            public string ProfileUrl { get; set; }
        }

        /// <summary>
        /// The leaderboard's own reader, as its template reads them.
        /// </summary>
        private sealed class LeaderboardMineInfo : LavaDataObject
        {
            /// <summary>
            /// Gets or sets their place, or null while they have no points.
            /// </summary>
            public int? Place { get; set; }

            /// <summary>
            /// Gets or sets their points in the period.
            /// </summary>
            public int Points { get; set; }

            /// <summary>
            /// Gets or sets whether somebody else has the same place.
            /// </summary>
            public bool IsTied { get; set; }
        }

        #endregion Leaderboard
    }
}
