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

using Rock.AI.Agent;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Enums.AI.Agent;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Rock's half of the one gate for a person's own AI in chat: the church's switch, the person's
    /// age and how the request signed in. It is asked at every call and keeps nothing, so a switch
    /// turned off stops the very next call. The person's own switches, their apps and the limits are
    /// the platform's half, asked with the person's own token after this one passes.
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
        /// The person may turn it on. Whether they have is the platform's to say.
        /// </summary>
        internal const string AllowedState = "allowed";

        /// <summary>
        /// The youngest age whose words an AI may be given, and who may let their own AI use chat.
        /// </summary>
        private const int AdultAge = 18;

        /// <summary>
        /// The scope an outside app is granted to use an agent.
        /// </summary>
        private const string AgentScope = "mcp:invoke";

        #endregion Constants

        #region Methods

        /// <summary>
        /// Why this call by a person's AI may not go ahead, as far as Rock can tell.
        /// </summary>
        /// <param name="agent">The agent the skill runs on, with how the request signed in.</param>
        /// <param name="request">The request, whose login and session are asked again.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <returns>The refusal, with the sentence the AI passes on, or null where Rock has no objection.</returns>
        internal static ChatAiAccessResult RefuseRequest( AgentRequestContext agent, RockRequestContext request, ChatPlatformConfiguration configuration )
        {
            // Asked before anything else, so a way in that is not allowed learns nothing of the
            // church or the person.
            return RefuseSignIn( agent, request ) ?? RefusePerson( agent.CurrentPerson, configuration );
        }

        /// <summary>
        /// Why this person's AI may not use chat, whichever way it signed in.
        /// </summary>
        /// <param name="person">The person, or null.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <returns>The refusal, with the sentence the AI passes on, or null where the person may turn it on.</returns>
        internal static ChatAiAccessResult RefusePerson( Person person, ChatPlatformConfiguration configuration )
        {
            if ( person == null )
            {
                return RefuseUnknownSignIn();
            }

            if ( configuration?.IsAiConnectionAllowed != true )
            {
                return Refuse( "ai.church_off", "Your church does not let AI use chat." );
            }

            switch ( ReadPersonState( person, configuration ) )
            {
                case AllowedState:
                    return null;
                case BirthDateNeededState:
                    return Refuse( "ai.birth_date_needed", "Rock needs your birth date before AI can use your chat." );
                default:
                    return Refuse( "ai.minor", "AI in chat is for people 18 and over." );
            }
        }

        /// <summary>
        /// Whether the person may use AI in chat, as the chat's own screens are told it.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <returns>One of the three states.</returns>
        internal static string ReadPersonState( Person person, ChatPlatformConfiguration configuration )
        {
            if ( person == null || configuration?.IsAiConnectionAllowed != true )
            {
                return HiddenState;
            }

            if ( IsKnownAdult( person ) )
            {
                return AllowedState;
            }

            return person.Age.HasValue || IsMarkedAsChild( person ) ? HiddenState : BirthDateNeededState;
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

        private static bool IsMarkedAsChild( Person person )
        {
            return person.AgeClassification == AgeClassification.Child || person.IsLockedAsChild;
        }

        /// <summary>
        /// Why this way of signing in may not be used for chat. Only two are allowed: a person's own
        /// login on a page, for Rock's assistant, and an outside app they accepted for this agent.
        /// </summary>
        private static ChatAiAccessResult RefuseSignIn( AgentRequestContext agent, RockRequestContext request )
        {
            var person = agent?.CurrentPerson;
            var isSamePerson = person != null && request?.CurrentPerson != null && person.Id == request.CurrentPerson.Id;

            // An agent opened to the public answers people who never signed in.
            if ( !isSamePerson || agent.AudienceType != AudienceType.Internal )
            {
                return RefuseUnknownSignIn();
            }

            switch ( agent.AgentType )
            {
                case AgentType.Chat:
                    return agent.SignIn.Kind == RequestSignInKind.PageLogin && ChatSessionHelper.MayUseChat( request ) ? null : RefuseUnknownSignIn();
                case AgentType.Mcp:
                    return RefuseApp( agent, request.CurrentUser );
                default:
                    return RefuseUnknownSignIn();
            }
        }

        private static ChatAiAccessResult RefuseApp( AgentRequestContext agent, UserLogin login )
        {
            var signIn = agent.SignIn;
            var isAgentApp = signIn.Kind == RequestSignInKind.OAuth
                && signIn.ClientId.IsNotNullOrWhiteSpace()
                && signIn.Scopes.Contains( AgentScope );

            // The login the sign-in was made with, asked by the rule every other way into chat uses.
            if ( !isAgentApp || login?.PersonId != agent.CurrentPerson.Id || !ChatSessionHelper.MayUseChat( login.UserName, login ) )
            {
                return RefuseUnknownSignIn();
            }

            var isForThisAgent = agent.AgentGuid.HasValue && signIn.AgentGuid == agent.AgentGuid;

            // Compared with when the person pressed Accept rather than with when the sign-in was last
            // renewed, so an app cannot outlast a new password by renewing. A login from outside Rock
            // has no password here, and so no date.
            var isStillAccepted = signIn.ConsentDateTime.HasValue
                && !( login.LastPasswordChangedDateTime > signIn.ConsentDateTime );

            return isForThisAgent && isStillAccepted
                ? null
                : Refuse( "ai.connect_again", "This app's connection to Rock Chat has ended. Disconnect it in the app and connect it again." );
        }

        private static ChatAiAccessResult RefuseUnknownSignIn()
        {
            return Refuse( "ai.sign_in_unknown", "This sign-in cannot be used for chat." );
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
