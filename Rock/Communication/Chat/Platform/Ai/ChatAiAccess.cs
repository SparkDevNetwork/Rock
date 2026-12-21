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
using System.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// The one gate for a person's own AI in chat: the church's switch, the person's switch, their
    /// age and how the request signed in. It is asked at every call and keeps nothing, so a switch
    /// turned off stops the very next call.
    /// </summary>
    internal static class ChatAiAccess
    {
        #region Constants

        /// <summary>
        /// The person may not use this and is not told of it: the church's switch is off, or they
        /// are a minor.
        /// </summary>
        internal const string HiddenState = "hidden";

        /// <summary>
        /// Rock does not know the person's age, so they cannot turn it on until it does.
        /// </summary>
        internal const string BirthDateNeededState = "birth_date_needed";

        /// <summary>
        /// The person may turn it on and has not.
        /// </summary>
        internal const string OffState = "off";

        /// <summary>
        /// The person has turned it on.
        /// </summary>
        internal const string OnState = "on";

        /// <summary>
        /// The youngest age whose words an AI may be given, and who may let their own AI use chat.
        /// </summary>
        private const int AdultAge = 18;

        #endregion Constants

        #region Methods

        /// <summary>
        /// Decides whether this call by a person's AI may go ahead.
        /// </summary>
        /// <param name="request">The request, whose recorded sign-in is the only thing trusted to say how it signed in.</param>
        /// <param name="agentId">The agent the skill runs on.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The person's limits when it may, or the reason it may not.</returns>
        internal static ChatAiAccessResult Check( RockRequestContext request, int agentId, RockContext rockContext )
        {
            var person = request?.CurrentPerson;
            var configuration = ChatPlatformConfigurationService.Read();

            var refusal = RefusePerson( person, configuration, rockContext );
            if ( refusal != null )
            {
                return refusal;
            }

            // The request does not yet record how it signed in, and an unknown sign-in is refused.
            return Refuse( "ai.sign_in_unknown", "This sign-in cannot be used for chat." );
        }

        /// <summary>
        /// Why this person's AI may not use chat, whichever way it signed in.
        /// </summary>
        /// <param name="person">The person, or null.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>The refusal, with the sentence the AI passes on, or null where the person has turned it on.</returns>
        internal static ChatAiAccessResult RefusePerson( Person person, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            if ( person == null )
            {
                return Refuse( "ai.sign_in_unknown", "This sign-in cannot be used for chat." );
            }

            if ( configuration?.IsAiConnectionAllowed != true )
            {
                return Refuse( "ai.church_off", "Your church does not let AI use chat." );
            }

            switch ( ReadPersonState( person, configuration, rockContext ) )
            {
                case OnState:
                    return null;
                case OffState:
                    return Refuse( "ai.person_off", "Turn on Your AI in your chat settings first." );
                case BirthDateNeededState:
                    return Refuse( "ai.birth_date_needed", "Rock needs your birth date before AI can use your chat." );
                default:
                    return Refuse( "ai.minor", "AI in chat is for people 18 and over." );
            }
        }

        /// <summary>
        /// Whether the person may use AI in chat and has turned it on, as the chat's own screens
        /// are told it.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context read in.</param>
        /// <returns>One of the four states.</returns>
        internal static string ReadPersonState( Person person, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            // Asked first, so a church that never turns this on pays no read when chat opens.
            if ( person == null || configuration?.IsAiConnectionAllowed != true )
            {
                return HiddenState;
            }

            if ( !IsKnownAdult( person ) )
            {
                return person.Age.HasValue || IsMarkedAsChild( person ) ? HiddenState : BirthDateNeededState;
            }

            return ReadPersonRow( person, rockContext )?.IsEnabled == true ? OnState : OffState;
        }

        /// <summary>
        /// Whether Rock knows this person to be an adult. Any sign of a child wins, and an age
        /// nobody recorded is not an adult's.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <returns><c>true</c> only for a person known to be 18 or older with no mark of a child.</returns>
        internal static bool IsKnownAdult( Person person )
        {
            // Rock classes anyone with an adult role in a family as an adult, a seventeen year old
            // included, so that classification proves nothing here and only the age does.
            return person != null && person.Age >= AdultAge && !IsMarkedAsChild( person );
        }

        /// <summary>
        /// The row that holds the person's own switches.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="rockContext">The context read in, which tracks the row.</param>
        /// <returns>The row, or null where the person has never changed one.</returns>
        internal static ChatAiPermission ReadPersonRow( Person person, RockContext rockContext )
        {
            var aliasId = person?.PrimaryAliasId;

            return aliasId.HasValue
                ? new ChatAiPermissionService( rockContext ).Queryable().FirstOrDefault( p => p.PersonAliasId == aliasId.Value && p.ClientId == null )
                : null;
        }

        private static bool IsMarkedAsChild( Person person )
        {
            return person.AgeClassification == AgeClassification.Child || person.IsLockedAsChild;
        }

        private static ChatAiAccessResult Refuse( string code, string message )
        {
            return new ChatAiAccessResult { Code = code, Message = message };
        }

        #endregion Methods
    }

    /// <summary>
    /// What the gate answered for one call by a person's AI.
    /// </summary>
    internal sealed class ChatAiAccessResult
    {
        /// <summary>
        /// Gets or sets the outcome as a stable code: "ok", or the reason it was refused.
        /// </summary>
        public string Code { get; set; }

        /// <summary>
        /// Gets or sets the sentence the AI passes on to the person when it was refused.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets a value indicating whether the call may go ahead.
        /// </summary>
        public bool IsAllowed => Code == "ok";

        /// <summary>
        /// Gets or sets a value indicating whether this call may read direct messages, group
        /// messages and private channels.
        /// </summary>
        public bool IsPrivateAllowed { get; set; }

        /// <summary>
        /// Gets or sets the outside app calling, or null for Rock's own assistant.
        /// </summary>
        public string ClientId { get; set; }

        /// <summary>
        /// Gets or sets the name of the app or assistant, as the person's screens show it.
        /// </summary>
        public string AppName { get; set; }
    }
}
