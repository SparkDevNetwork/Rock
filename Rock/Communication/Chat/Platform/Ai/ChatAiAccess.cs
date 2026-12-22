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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

using Rock.AI.Agent;
using Rock.AI.Agent.Mcp;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Web.Cache.Entities;

namespace Rock.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// The one gate for a person's own AI in chat. Rock decides the church's switch, the person's age
    /// and how the request signed in; then the platform, asked with the person's own token, decides
    /// their own switches, whether the app is still connected, and the limits, and records the call.
    /// Both halves are asked at every call and nothing is kept, so a switch turned off stops the very
    /// next one, and a platform that does not answer refuses it.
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
        /// The Guid of the agent an outside app uses chat with.
        /// </summary>
        internal const string AppAgentGuid = "9E243883-0814-4BD3-A37E-192010400469";

        /// <summary>
        /// The youngest age whose words an AI may be given, and who may let their own AI use chat.
        /// </summary>
        private const int AdultAge = 18;

        /// <summary>
        /// The scope an outside app is granted to use an agent.
        /// </summary>
        private const string AgentScope = "mcp:invoke";

        // Chat's own site, whose first page holds chat until the church chooses another.
        private const string ChatSiteGuid = "66784033-2604-45DD-B2A8-847AA31B9A9B";

        /// <summary>
        /// The code of a call the platform had ended before it was finished.
        /// </summary>
        internal const string CallEndedCode = "ai.call_ended";

        private const string BeginFunction = "chat_ai_begin_call";

        private const string FinishFunction = "chat_ai_finish_call";

        // The longest name the person's screens draw for an app.
        private const int MaxAppNameLength = 100;

        #endregion Constants

        #region Methods

        /// <summary>
        /// Asks whether a call by a person's AI may go ahead, and has the platform record it. One
        /// that may must be ended with <see cref="FinishAsync"/>, since the next is refused until then.
        /// </summary>
        /// <param name="agent">The agent the skill runs on, with how the request signed in.</param>
        /// <param name="request">The request, whose login and session are asked again.</param>
        /// <param name="call">What the AI is about to do.</param>
        /// <param name="client">The client that calls the platform as the person.</param>
        /// <param name="rockContext">The context the app's name is read in.</param>
        /// <param name="cancellationToken">Ends the call early.</param>
        /// <returns>What the call may read, or the reason it may not go ahead.</returns>
        internal static async Task<ChatAiAccessResult> BeginAsync( AgentRequestContext agent, RockRequestContext request, ChatAiCall call, ChatPersonClient client, RockContext rockContext, CancellationToken cancellationToken )
        {
            var refusal = RefuseRequest( agent, request, client.ReadConfiguration(), rockContext );
            if ( refusal != null )
            {
                return refusal;
            }

            var isApp = agent.AgentType == AgentType.Mcp;
            var arguments = new JObject
            {
                ["p_kind"] = call.Kind,
                ["p_app_id"] = isApp ? agent.SignIn.ClientId : null,
                ["p_app_name"] = isApp ? ReadAppName( agent.SignIn.ClientId, rockContext ) : "Rock's assistant",
                ["p_consented_at"] = isApp ? agent.SignIn.ConsentDateTime.Value.ToRockDateTimeOffset().ToString( "o" ) : null,
                ["p_max_messages"] = call.MaxMessages,
                ["p_channel_id"] = call.ChannelGuid?.ToString()
            };

            // Never asked twice: the first may have arrived, and the second would find it running.
            var answer = await client.CallAsync( agent.CurrentPerson, BeginFunction, arguments, cancellationToken, false ).ConfigureAwait( false );
            if ( !answer.IsOk )
            {
                return Refuse( answer );
            }

            // An answer that is not whole is no answer, and never a yes.
            var begun = answer.Value as JObject;
            var callId = begun?["call_id"];
            var isPrivateAllowed = begun?["is_private_allowed"];
            var maxMessages = begun?["max_messages"];

            if ( callId?.Type != JTokenType.String || isPrivateAllowed?.Type != JTokenType.Boolean || maxMessages?.Type != JTokenType.Integer )
            {
                return RefuseUnreachable();
            }

            return new ChatAiAccessResult
            {
                Code = ChatAiAccessResult.OkCode,
                CallId = ( string ) callId,
                IsPrivateAllowed = ( bool ) isPrivateAllowed,
                MaxMessages = Math.Min( ( int ) maxMessages, call.MaxMessages )
            };
        }

        /// <summary>
        /// Ends a call and records how many messages the AI was given.
        /// </summary>
        /// <param name="person">The person whose AI called.</param>
        /// <param name="access">What <see cref="BeginAsync"/> answered.</param>
        /// <param name="messageCount">How many messages the AI was given.</param>
        /// <param name="isRefused">Whether the call was turned down after it began.</param>
        /// <param name="client">The client that calls the platform as the person.</param>
        /// <param name="cancellationToken">Ends when the call's time is up, before the platform's own limit.</param>
        /// <returns>
        /// Why what was read may no longer be given, or null where the call was still running: the
        /// person can turn the switch off, or disconnect the app, while it runs.
        /// </returns>
        internal static async Task<ChatAiAccessResult> FinishAsync( Person person, ChatAiAccessResult access, int messageCount, bool isRefused, ChatPersonClient client, CancellationToken cancellationToken )
        {
            var arguments = new JObject
            {
                ["p_call_id"] = access.CallId,
                ["p_message_count"] = messageCount,
                ["p_is_refused"] = isRefused
            };

            ChatPersonAnswer answer;

            try
            {
                // Told even when reading ran out of its time: until then the person's next call is
                // refused. Where it cannot be told, the platform counts the most the call could have
                // given.
                answer = await client.CallAsync( person, FinishFunction, arguments, cancellationToken ).ConfigureAwait( false );
            }
            catch ( OperationCanceledException )
            {
                return RefuseUnreachable();
            }

            if ( !answer.IsOk )
            {
                return Refuse( answer );
            }

            var wasRunning = ( answer.Value as JObject )?["was_running"];

            return wasRunning?.Type == JTokenType.Boolean && ( bool ) wasRunning
                ? null
                : Refuse( CallEndedCode, "This was stopped before it was done, so there is no answer. Ask again if the person still wants it." );
        }

        /// <summary>
        /// Turns the platform's refusal into the sentence the AI passes on.
        /// </summary>
        /// <param name="answer">The platform's answer.</param>
        /// <returns>The refusal.</returns>
        internal static ChatAiAccessResult Refuse( ChatPersonAnswer answer )
        {
            var message = answer.Message.IsNotNullOrWhiteSpace() ? answer.Message : "Chat did not allow this.";

            return Refuse( answer.Code, answer.WaitSeconds.HasValue ? $"{message} Try again in {answer.WaitSeconds.Value:N0} seconds." : message );
        }

        /// <summary>
        /// Why this call by a person's AI may not go ahead, as far as Rock can tell.
        /// </summary>
        /// <param name="agent">The agent the skill runs on, with how the request signed in.</param>
        /// <param name="request">The request, whose login and session are asked again.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context the person's place in chat is read in.</param>
        /// <returns>The refusal, with the sentence the AI passes on, or null where Rock has no objection.</returns>
        internal static ChatAiAccessResult RefuseRequest( AgentRequestContext agent, RockRequestContext request, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            // Asked before anything else, so a way in that is not allowed learns nothing of the
            // church or the person.
            return RefuseSignIn( agent, request ) ?? RefusePerson( agent.CurrentPerson, configuration, rockContext );
        }

        /// <summary>
        /// Why this person's AI may not use chat, whichever way it signed in.
        /// </summary>
        /// <param name="person">The person, or null.</param>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="rockContext">The context the person's place in chat is read in.</param>
        /// <returns>The refusal, with the sentence the AI passes on, or null where the person may turn it on.</returns>
        internal static ChatAiAccessResult RefusePerson( Person person, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            if ( person == null )
            {
                return RefuseUnknownSignIn();
            }

            if ( configuration?.IsAiConnectionAllowed != true )
            {
                return Refuse( "ai.church_off", "Your church does not let AI use chat." );
            }

            if ( !MayViewChat( person, configuration, rockContext ) )
            {
                return RefuseSession();
            }

            switch ( ReadPersonState( person, configuration, rockContext ) )
            {
                case AllowedState:
                    // The gates chat itself opens through, asked at every call and not only when
                    // a token is signed.
                    return ChatSessionHelper.Evaluate( person, new ChatSessionContext { Configuration = configuration }, rockContext ).Success ? null : RefuseSession();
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
        /// <param name="rockContext">The context chat's page is read in.</param>
        /// <returns>One of the three states.</returns>
        internal static string ReadPersonState( Person person, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            if ( person == null || configuration?.IsAiConnectionAllowed != true || !MayViewChat( person, configuration, rockContext ) )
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
        /// The address an outside app connects to, under the church's public address.
        /// </summary>
        /// <param name="person">The person who would connect one.</param>
        /// <param name="publicApplicationRoot">The church's public address.</param>
        /// <param name="rockContext">The context to read with.</param>
        /// <returns>The address, or null where the person may not use the agent or there is no public address.</returns>
        internal static string ReadServerAddress( Person person, string publicApplicationRoot, RockContext rockContext )
        {
            var agent = AIAgentCache.Get( AppAgentGuid.AsGuid(), rockContext );
            var slug = agent?.IsAuthorized( Authorization.VIEW, person ) == true ? agent.GetAdditionalSettings<McpAgentSettings>().Slug : null;

            return slug.IsNullOrWhiteSpace() ? null : ChatSessionHelper.ToPublicUrl( publicApplicationRoot, "/api/v2/mcp/" + slug );
        }

        /// <summary>
        /// Why a page may not run an agent for the person asking. Chat's own assistant runs only for
        /// somebody whose AI the gate would let in, so that nobody else gets a general AI from it.
        /// Every other agent is its page's own matter.
        /// </summary>
        /// <remarks>
        /// The reason can be the person's age, so only their own sign-in is told it. Any other, one
        /// of somebody who acts as them among them, is told that it cannot be used.
        /// </remarks>
        /// <param name="agent">The agent.</param>
        /// <param name="request">The request.</param>
        /// <param name="readConfiguration">Reads the church's chat settings, asked for only where the agent is chat's own.</param>
        /// <param name="rockContext">The context the person's place in chat is read in.</param>
        /// <returns>The refusal, with the sentence the page shows, or null where it may run the agent.</returns>
        internal static ChatAiAccessResult RefuseAgent( AIAgentCache agent, RockRequestContext request, Func<ChatPlatformConfiguration> readConfiguration, RockContext rockContext )
        {
            if ( agent.Guid != ChatAssistantSessionHelper.AgentGuid.AsGuid() )
            {
                return null;
            }

            return ChatSessionHelper.MayUseChat( request ) ? RefusePerson( request.CurrentPerson, readConfiguration(), rockContext ) : RefuseUnknownSignIn();
        }

        /// <summary>
        /// The address of the page of Rock's own assistant.
        /// </summary>
        /// <param name="person">The person who would open it.</param>
        /// <param name="rockContext">The context to read with.</param>
        /// <returns>The address on this site, or null where there is no assistant for the person.</returns>
        internal static string ReadAssistantUrl( Person person, RockContext rockContext )
        {
            var agent = AIAgentCache.Get( ChatAssistantSessionHelper.AgentGuid.AsGuid(), rockContext );
            var page = PageCache.Get( ChatAssistantSessionHelper.PageGuid.AsGuid(), rockContext );
            var isOpen = agent?.IsAuthorized( Authorization.VIEW, person ) == true && page?.IsAuthorized( Authorization.VIEW, person ) == true;

            return isOpen ? new PageReference( page.Id ).BuildUrl() : null;
        }

        /// <summary>
        /// Whether the page that holds chat lets the person in, which is how a church opens chat to
        /// some of its people only. A church whose chat has no page in Rock limits nobody by it.
        /// </summary>
        private static bool MayViewChat( Person person, ChatPlatformConfiguration configuration, RockContext rockContext )
        {
            var chosen = configuration.ChatPageGuid.HasValue ? PageCache.Get( configuration.ChatPageGuid.Value, rockContext ) : null;
            var firstPageId = chosen == null ? SiteCache.Get( ChatSiteGuid.AsGuid(), rockContext )?.DefaultPageId : null;
            var page = chosen ?? ( firstPageId.HasValue ? PageCache.Get( firstPageId.Value, rockContext ) : null );

            return page == null || page.IsAuthorized( Authorization.VIEW, person );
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
        /// Why this way of signing in may not be used for chat. Only two are allowed: Rock's
        /// own assistant on its page, and an outside app the person accepted for this agent.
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
                    return IsOwnAssistant( agent, request ) && ChatSessionHelper.MayUseChat( request ) ? null : RefuseUnknownSignIn();
                case AgentType.Mcp:
                    return RefuseApp( agent, request.CurrentUser );
                default:
                    return RefuseUnknownSignIn();
            }
        }

        /// <summary>
        /// Whether this is Rock's assistant, run by its own page. A page login alone does not say
        /// so: the mobile and TV apps, the login API and a plugin's page all end in the same kind
        /// of session.
        /// </summary>
        private static bool IsOwnAssistant( AgentRequestContext agent, RockRequestContext request )
        {
            return agent.SignIn.Kind == RequestSignInKind.PageLogin
                && agent.AgentGuid == ChatAssistantSessionHelper.AgentGuid.AsGuid()
                && request.Page?.Guid == ChatAssistantSessionHelper.PageGuid.AsGuid();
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

        /// <summary>
        /// The app's name as the Accept page showed it, which the app chose: kept to one short,
        /// visible line, as the person's own screens draw it.
        /// </summary>
        private static string ReadAppName( string clientId, RockContext rockContext )
        {
            // An app that describes itself at its own address has no row in Rock, only this answer.
            var authClient = new AuthClientService( rockContext ).GetByClientId( clientId );
            var shown = ChatAiText.ToOneLine( authClient?.Name );

            return shown.Length > 0 ? shown.Truncate( MaxAppNameLength ) : "An AI app";
        }

        private static ChatAiAccessResult RefuseUnreachable()
        {
            return Refuse( ChatPersonClient.UnavailableCode, "Chat could not be reached. Try again in a minute." );
        }

        private static ChatAiAccessResult RefuseSession()
        {
            return Refuse( ChatPersonClient.SessionRefusedCode, "Chat is not available to you right now." );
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
    /// What a person's AI is about to do.
    /// </summary>
    internal sealed class ChatAiCall
    {
        /// <summary>
        /// Gets or sets the kind of call, as the person's activity names it.
        /// </summary>
        public string Kind { get; set; }

        /// <summary>
        /// Gets or sets the most messages the call may give the AI.
        /// </summary>
        public int MaxMessages { get; set; }

        /// <summary>
        /// Gets or sets the conversation it is about, or null.
        /// </summary>
        public Guid? ChannelGuid { get; set; }
    }

    /// <summary>
    /// What the gate answered for one call by a person's AI.
    /// </summary>
    internal sealed class ChatAiAccessResult
    {
        /// <summary>
        /// The code of a call that may go ahead.
        /// </summary>
        internal const string OkCode = "ok";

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
        public bool IsAllowed => Code == OkCode;

        /// <summary>
        /// Gets or sets the platform's id for the call.
        /// </summary>
        public string CallId { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether this call may read direct messages, group
        /// messages and private channels.
        /// </summary>
        public bool IsPrivateAllowed { get; set; }

        /// <summary>
        /// Gets or sets the most messages this call may give the AI: what was asked, or what is left
        /// of the person's hour.
        /// </summary>
        public int MaxMessages { get; set; }
    }
}
