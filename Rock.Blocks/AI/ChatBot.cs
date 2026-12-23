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

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Rock;
using Rock.AI.Agent;
using Rock.Attribute;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Configuration;
using Rock.Configuration.ConnectedServices;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Enums.Cms;
using Rock.Model;
using Rock.Security;
using Rock.Utility;
using Rock.Utility.ExtensionMethods;
using Rock.Web.Cache;
using Rock.Web.Cache.Entities;

namespace Rock.Blocks.AI
{
    /// <summary>
    /// Allows the user to try out the chat agent.
    /// </summary>

    [DisplayName( "Chat Bot" )]
    [Category( "AI" )]
    [Description( "Allows the user to try out the chat agent." )]
    [IconCssClass( "ti ti-robot" )]
    [SupportedSiteTypes( SiteType.Web )]
    [ConfigurationChangedReload( BlockReloadMode.Block )]

    [CustomDropdownListField( "Default Agent",
        Description = "The default AI agent to use for this chat bot. If not specified then the first available chat agent will be used.",
        IsRequired = false,
        Key = AttributeKey.DefaultAgent,
        ListSource = "SELECT [Guid] AS [Value], [Name] AS [Text] FROM [AIAgent] ORDER BY [Name]",
        Order = 0 )]

    [BooleanField( "Docked Mode",
        Description = "In Docked mode, the chat bot will appear as a docked panel on the page.",
        Key = AttributeKey.DockedMode,
        Order = 1 )]

    [SystemGuid.EntityTypeGuid( "c08511a6-d9f5-40f4-a9cc-50cbe40a4ab8" )]
    [SystemGuid.BlockTypeGuid( "91a66c59-830e-49b5-a196-dcf93d0dde92" )]
    public class ChatBot : RockBlockType
    {
        #region Constants

        private static readonly string DockedChatBotInitScript = @"(function () {
    const panelContent = sessionStorage.getItem(""Rock.AI.ChatBot.DockedChatPanel"");

    if (!panelContent) {
        return;
    }

    try {
        const panelData = JSON.parse(panelContent);

        const panelElement = document.createElement(""div"");
        panelElement.innerHTML = panelData.content;

        const dockedElement = panelElement.firstChild;
        dockedElement.id = ""docked-chat-bot-loader"";
        dockedElement.style.setProperty(""--top-header-height"", panelData.top);
        // Remove the animation classes that might be there.
        Array.from(dockedElement.classList)
            .filter(function (c) { return c.startsWith(""docked-panel-slide-""); })
            .forEach(function (c) { dockedElement.classList.remove(c); });

        let addedPanel = false;
        let updatedIcon = false;

        let observer = new MutationObserver((mutations, observer) => {
            if (!document.body) {
                return;
            }

            if (!addedPanel) {
                addedPanel = true;

                document.body.style.setProperty(""--docked-panel-push-width"", panelData.width);
                document.body.dataset.dockedPanelMode = ""push"";
                document.body.appendChild(dockedElement);

                dockedElement.querySelector("".conversation-container"").scrollTop = panelData.scrollTop;
            }

            if (!updatedIcon) {
                const icon = document.body.querySelector(""button.chatbot-placeholder-button > .ti-message-chatbot"");

                if (icon) {
                    updatedIcon = true;
                    icon.classList.toggle(""ti-message-chatbot-filled"", ""ti-message-chatbot"");
                }
            }

            if (addedPanel && updatedIcon) {
                observer.disconnect();
                observer = undefined;
            }
        });

        document.addEventListener(""DOMContentLoaded"", function () {
            if (observer) {
                observer.disconnect();
                observer = undefined;
            }
        });

        observer.observe(document.documentElement, { childList: true, subtree: true });
    }
    catch (e) {
        console.error(e);
    }
})();
";

        #endregion

        #region Keys

        /// <summary>
        /// Keys for block attributes used in this block.
        /// </summary>
        private static class AttributeKey
        {
            public const string DefaultAgent = "DefaultAgent";
            public const string DockedMode = "DockedMode";
        }

        #endregion

        #region Fields

        /// <summary>
        /// The agent builder used to construct chat agent instances for this block.
        /// </summary>
        private readonly ChatAgentBuilder _agentBuilder;

        /// <summary>
        /// The configuration bag that was created during the Obsidian
        /// initialization phase.
        /// </summary>
        private Dictionary<string, object> _configurationBag;

        #endregion

        #region Properties

        /// <summary>
        /// Checks if this block instance is configured for docked mode.
        /// </summary>
        protected bool IsDockedMode => GetAttributeValue( AttributeKey.DockedMode ).AsBoolean();

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="ChatBot"/> class with the specified agent builder.
        /// </summary>
        /// <param name="serviceProvider">The service provider to get services from.</param>
        public ChatBot( IServiceProvider serviceProvider )
        {
            _agentBuilder = serviceProvider.GetRequiredService<ChatAgentBuilder>();
        }

        #endregion

        #region Methods

        /// <inheritdoc />
        public async override Task<object> GetObsidianBlockInitializationAsync()
        {
            AddStartupScripts();

            if ( IsDockedMode )
            {
                // In docked mode we defer the configuration until the client
                // requests it via block action. This way we don't create sessions
                // all over the place when the chat panel is closed.

                if ( !TryGetConfiguredAgent( out _, out var errorConfiguration ) )
                {
                    return errorConfiguration;
                }

                return new Dictionary<string, object>
                {
                    ["isDockedMode"] = true,
                };
            }

            return await GetConfigurationBag();
        }

        /// <summary>
        /// Gets the agent the block runs for the person asking.
        /// </summary>
        /// <param name="refusal">On return, what the person reads where there is none.</param>
        /// <returns>The agent, or <c>null</c> where none is configured or this person may not use it.</returns>
        private AIAgentCache GetConfiguredAgent( out string refusal )
        {
            var agentGuid = GetAttributeValue( AttributeKey.DefaultAgent ).AsGuidOrNull();

            var agent = agentGuid.HasValue
                ? AIAgentCache.Get( agentGuid.Value, RockContext )
                : GetFallbackAgent( RequestContext.CurrentPerson, RockContext );

            refusal = agent == null
                ? "No agent has been configured."
                : ChatAiAccess.RefuseAgent( agent, RequestContext, ChatPlatformConfigurationService.Read, RockContext )?.Message;

            return refusal == null ? agent : null;
        }

        /// <summary>
        /// Gets the agent a block uses when none was chosen for it: the first
        /// one the person may view that is not made for one place only.
        /// </summary>
        /// <param name="currentPerson">The person using the block.</param>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <returns>The agent, or <c>null</c> if there is none.</returns>
        internal static AIAgentCache GetFallbackAgent( Person currentPerson, RockContext rockContext )
        {
            return AIAgentCache.All( rockContext )
                .Where( a => a.AgentType == AgentType.Chat
                    && !a.GetAdditionalSettings<ChatAgentSettings>().IsOnlyUsedWhenChosen
                    && a.IsAuthorized( Authorization.VIEW, currentPerson ) )
                .OrderBy( a => a.Id )
                .FirstOrDefault();
        }

        private bool TryGetConfiguredAgent( out AIAgentCache agentCache, out object errorConfiguration )
        {
            agentCache = GetConfiguredAgent( out var refusal );

            if ( agentCache == null )
            {
                errorConfiguration = new Dictionary<string, object>
                {
                    ["error"] = refusal,
                    ["isDockedMode"] = IsDockedMode,
                };

                return false;
            }

            if ( !agentCache.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                errorConfiguration = new Dictionary<string, object>
                {
                    ["error"] = "You are not authorized to access this agent.",
                    ["isDockedMode"] = IsDockedMode,
                };

                return false;
            }

            if ( AgentProviderContainer.GetActiveComponent() == null )
            {
                errorConfiguration = new Dictionary<string, object>
                {
                    ["error"] = "The AI Agent Provider is not configured. Please contact your system administrator.",
                    ["isDockedMode"] = IsDockedMode,
                };

                return false;
            }

            if ( !RockApp.Current.GetRequiredService<ConnectedServicesProvider>().IsRockIntelligenceEnabled() )
            {
                errorConfiguration = new Dictionary<string, object>
                {
                    ["error"] = "The Rock IQ service is not enabled. Please contact your system administrator.",
                    ["isDockedMode"] = IsDockedMode,
                };

                return false;
            }

            errorConfiguration = null;

            return true;
        }

        private async Task<object> GetConfigurationBag( int? resumeSessionId = null )
        {
            if ( !TryGetConfiguredAgent( out var agentCache, out var errorConfiguration ) )
            {
                return errorConfiguration;
            }

            List<ChatSessionBag> sessions;
            int? sessionId;

            if ( IsDockedMode )
            {
                // This is a bit of a hack to make sure the session exists and
                // is valid.
                sessionId = new AIAgentSessionService( RockContext )
                    .Queryable()
                    .Where( s => s.Id == resumeSessionId
                        && s.PersonAlias.PersonId == RequestContext.CurrentPerson.Id
                        && s.AIAgentId == agentCache.Id
                        && s.SessionType == SessionType.Docked )
                    .Select( s => ( int? ) s.Id )
                    .FirstOrDefault();

                sessions = new List<ChatSessionBag>();
            }
            else
            {
                sessions = GetRecentStandardSessions( agentCache.Id );

                sessionId = IdHasher.Instance.GetId( sessions.LastOrDefault()?.IdKey );
            }

            // If no session was found, create a new session.
            if ( !sessionId.HasValue )
            {
                var agent = _agentBuilder.Build( agentCache.Id );

                await agent.StartNewSessionAsync( IsDockedMode ? SessionType.Docked : SessionType.Standard );

                if ( IsDockedMode )
                {
                    sessionId = agent.SessionId;
                }
                else
                {
                    sessions = GetRecentStandardSessions( agentCache.Id );
                    sessionId = IdHasher.Instance.GetId( sessions.Last().IdKey );
                }
            }

            var messages = GetSessionMessages( sessionId.Value );
            var anchors = GetSessionAnchors( sessionId.Value );

            _configurationBag = new Dictionary<string, object>
            {
                ["sessionIdKey"] = sessionId.Value.AsIdKey(),
                ["sessions"] = sessions,
                ["messages"] = messages,
                ["anchors"] = anchors,
                ["isDebugAllowed"] = BlockCache.IsAuthorized( Authorization.ADMINISTRATE, RequestContext.CurrentPerson ),
                ["isDockedMode"] = IsDockedMode,
                ["allowedLinkPaths"] = GetAllowedLinkPaths( agentCache.GetAdditionalSettings<ChatAgentSettings>(), RequestContext.ResolveRockUrl, RockContext ),
            };

            return _configurationBag;
        }

        /// <summary>
        /// Gets the only paths on this site that the agent's messages may link to.
        /// </summary>
        /// <param name="settings">The settings of the agent.</param>
        /// <param name="resolveRockUrl">Turns an address that starts with "~/" into a path on this site.</param>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <returns>The paths, an empty list if no link is allowed, or <c>null</c> if every link is.</returns>
        internal static List<string> GetAllowedLinkPaths( ChatAgentSettings settings, Func<string, string> resolveRockUrl, RockContext rockContext )
        {
            if ( !settings.AreLinksDisabled )
            {
                return null;
            }

            var page = settings.AllowedLinkPageGuid.HasValue
                ? PageCache.Get( settings.AllowedLinkPageGuid.Value, rockContext )
                : null;

            if ( page == null )
            {
                return new List<string>();
            }

            // A route with a parameter has no single address, so it can't be allowed.
            return page.PageRoutes
                .Where( r => r.Route.IsNotNullOrWhiteSpace() && !r.Route.Contains( "{" ) )
                .Select( r => r.Route )
                .Append( $"page/{page.Id}" )
                .Select( route => resolveRockUrl( $"~/{route}" ) )
                .ToList();
        }

        /// <inheritdoc />
        protected override string GetInitialHtmlContent()
        {
            if ( IsDockedMode )
            {
                var disabled = _configurationBag == null
                    ? "disabled=\"\""
                    : string.Empty;

                return $@"<button class=""btn btn-default rock-bookmark chatbot-placeholder-button"" {disabled}type=""button"">
    <i class=""ti ti-sparkles""></i>
</button>";
            }

            return string.Empty;
        }

        /// <summary>
        /// Adds any startup scripts required by the chat bot.
        /// </summary>
        private void AddStartupScripts()
        {
            if ( IsDockedMode )
            {
                RequestContext.Response.AddScriptToHead( "chat-bot-init", DockedChatBotInitScript );
            }
        }

        /// <summary>
        /// Retrieves a list of recent chat sessions for the current person and specified agent.
        /// </summary>
        /// <param name="agentId">The unique identifier of the agent.</param>
        /// <returns>A list of recent chat sessions.</returns>
        private List<ChatSessionBag> GetRecentStandardSessions( int agentId )
        {
            var recentDate = RockDateTime.Today.AddDays( -30 );

            return new AIAgentSessionService( RockContext )
                .Queryable()
                .Where( s => s.PersonAlias.PersonId == RequestContext.CurrentPerson.Id
                    && s.AIAgentId == agentId
                    && s.SessionType == SessionType.Standard
                    && s.LastMessageDateTime >= recentDate)
                .OrderBy( s => s.LastMessageDateTime )
                .Select( s => new
                {
                    s.Id,
                    s.LastMessageDateTime,
                    s.Name
                } )
                .ToList()
                .Select( s => new ChatSessionBag
                {
                    IdKey = s.Id.AsIdKey(),
                    LastMessageDateTime = s.LastMessageDateTime.ToRockDateTimeOffset(),
                    Name = s.Name
                } )
                .ToList();
        }

        /// <summary>
        /// Retrieves the list of chat messages for a given chat session.
        /// </summary>
        /// <param name="sessionId">The unique identifier of the chat session.</param>
        /// <returns>A list of chat messages in the session.</returns>
        private List<ChatMessageBag> GetSessionMessages( int sessionId )
        {
            return new AIAgentSessionHistoryService( RockContext )
                .Queryable()
                .Where( h => h.AIAgentSessionId == sessionId
                    && h.MessageRole != AuthorRole.Tool
                    && !h.IsSummary )
                .OrderBy( h => h.MessageDateTime )
                .ThenBy( h => h.Id )
                .Select( h => new ChatMessageBag
                {
                    Role = h.MessageRole,
                    Message = h.Message,
                    TokenCount = h.TokenCount,
                    ConsumedTokenCount = h.ConsumedTokenCount
                } )
                .ToList();
        }

        /// <summary>
        /// Retrieves the list of active anchors for a given chat session.
        /// </summary>
        /// <param name="sessionId">The unique identifier of the chat session.</param>
        /// <returns>A list of active anchors in the session.</returns>
        private List<ChatAnchorBag> GetSessionAnchors( int sessionId )
        {
            var anchors = new AIAgentSessionAnchorService( RockContext )
                .Queryable()
                .Where( s => s.AIAgentSessionId == sessionId
                    && s.IsActive )
                .Select( s => new
                {
                    s.Id,
                    s.EntityTypeId,
                    s.Name
                } )
                .ToList()
                .Select( s => new ChatAnchorBag
                {
                    Id = s.Id,
                    EntityTypeId = s.EntityTypeId,
                    EntityTypeName = EntityTypeCache.Get( s.EntityTypeId, RockContext )?.FriendlyName ?? string.Empty,
                    Name = s.Name
                } )
                .ToList();

            // Add in any transient anchors from the page context.
            var contextTypes = RequestContext.GetContextEntityTypes();

            foreach ( var contextTypeName in PageCache.PageContexts.Keys )
            {
                var contextType = contextTypes.FirstOrDefault( t => t.FullName == contextTypeName );

                if ( contextType == null )
                {
                    continue;
                }

                var contextEntityType = EntityTypeCache.Get( contextType, false, RockContext );

                if ( contextEntityType == null || anchors.Any( a => a.EntityTypeId == contextEntityType.Id ) )
                {
                    continue;
                }

                var entity = RequestContext.GetContextEntity( contextType );

                anchors.Add( new ChatAnchorBag
                {
                    Id = 0,
                    EntityTypeId = contextEntityType.Id,
                    EntityTypeName = contextEntityType.FriendlyName,
                    Name = AIAgentSessionAnchorService.GetEntityContextName( entity ),
                } );
            }
            return anchors;
        }

        /// <summary>
        /// Adds the transient anchors to the chat agent for this page.
        /// </summary>
        /// <param name="agent">The chat agent to be updated.</param>
        private async Task AddTransientAnchorsAsync( ChatAgent agent )
        {
            var contextTypes = RequestContext.GetContextEntityTypes();

            foreach ( var contextTypeName in PageCache.PageContexts.Keys )
            {
                var contextType = contextTypes.FirstOrDefault( t => t.FullName == contextTypeName );

                if ( contextType == null )
                {
                    continue;
                }

                var entity = RequestContext.GetContextEntity( contextType );

                await agent.AddTransientAnchorAsync( entity );
            }
        }

        /// <summary>
        /// Validates that the chat session belongs to the current person and the
        /// specified agent. Session identifiers come from the client, so this must
        /// be checked before a session is loaded.
        /// </summary>
        /// <param name="sessionId">The chat session identifier.</param>
        /// <param name="agentId">The identifier of the agent the block is using.</param>
        /// <param name="errorMessage">The message to display if the session is not valid.</param>
        /// <returns><c>true</c> if the session is valid; otherwise <c>false</c>.</returns>
        private bool TryValidateSession( int sessionId, int agentId, out string errorMessage )
        {
            var currentPersonId = RequestContext.CurrentPerson?.Id;
            int? sessionAgentId = null;

            if ( currentPersonId.HasValue )
            {
                sessionAgentId = new AIAgentSessionService( RockContext )
                    .Queryable()
                    .Where( s => s.Id == sessionId
                        && s.PersonAlias.PersonId == currentPersonId.Value )
                    .Select( s => ( int? ) s.AIAgentId )
                    .FirstOrDefault();
            }

            // Only say the session is from another agent when it belongs to the
            // current person, so this can't be used to discover valid session ids.
            if ( !sessionAgentId.HasValue )
            {
                errorMessage = "Invalid session.";
                return false;
            }

            // The agent can change when the block has no Default Agent and a new
            // agent is added or the person's security changes.
            if ( sessionAgentId.Value != agentId )
            {
                errorMessage = "This chat session was started with a different agent. Please start a new chat session.";
                return false;
            }

            errorMessage = null;
            return true;
        }

        /// <summary>
        /// Gets the stream of responses from the agent that will be sent to the
        /// client. If the agent fails while generating the response, the
        /// exception is logged and the last item in the stream will contain
        /// the error message.
        /// </summary>
        /// <param name="agent">The agent that will generate the response, with the user's message already added.</param>
        /// <param name="isDebugEnabled">If <c>true</c> then debug logs will be included in the response.</param>
        /// <param name="startTimestamp">The date and time the request started, used for debug log timestamps.</param>
        /// <param name="stopwatch">The stopwatch that was started when the request started, used for the response duration.</param>
        /// <returns>A stream of response bags to send to the client.</returns>
        private async IAsyncEnumerable<SendMessageResponseBag> GetResponseStreamAsync( ChatAgent agent, bool isDebugEnabled, DateTime startTimestamp, System.Diagnostics.Stopwatch stopwatch )
        {
            var internalLogs = new List<ChatDebugLog>();
            await using var responseEnumerator = agent.GetStreamingChatMessageResponsesAsync().GetAsyncEnumerator();

            while ( true )
            {
                string errorMessage = null;
                bool hasResponse;

                // The response has already started by the time the stream is
                // read, so an exception here would only drop the connection.
                // Instead, log it and send the error to the client as the last
                // item in the stream. C# does not allow a yield inside a try
                // block that has a catch clause, so the error is yielded below.
                try
                {
                    hasResponse = await responseEnumerator.MoveNextAsync();
                }
                catch ( Exception ex )
                {
                    // Wrap the exception so the Exception Log shows where it
                    // came from, the provider's exception alone does not.
                    ExceptionLogService.LogException( new Exception( $"The chat agent failed to generate a response for session {agent.SessionId}.", ex ) );
                    errorMessage = GetResponseErrorMessage( ex );
                    hasResponse = false;
                }

                if ( errorMessage != null )
                {
                    yield return new SendMessageResponseBag
                    {
                        ErrorMessage = errorMessage
                    };

                    yield break;
                }

                if ( !hasResponse )
                {
                    break;
                }

                var response = responseEnumerator.Current;

                internalLogs.Add( new ChatDebugLog( "Internal", Microsoft.Extensions.Logging.LogLevel.Trace, $"Recieved content chunk '{response.Content}'." ) );

                if ( response.Items != null && response.Items.Any() && response.Items[0] is StreamingToolCallContent sfcc )
                {
                    if ( sfcc.Description.IsNotNullOrWhiteSpace() )
                    {
                        yield return new SendMessageResponseBag
                        {
                            Tool = sfcc.Description
                        };
                    }

                    continue;
                }

                if ( string.IsNullOrEmpty( response.Content ) && response.Usage == null && response.Debug == null )
                {
                    continue;
                }

                var messageBag = new ChatMessageBag
                {
                    Role = AuthorRole.Assistant,
                    Message = response.Content,
                    TokenCount = response.Usage?.OutputTokenCount ?? 0,
                    ConsumedTokenCount = response.Usage?.TotalTokenCount ?? 0,
                    Duration = stopwatch.ElapsedMilliseconds
                };

                var responseBag = new SendMessageResponseBag
                {
                    Message = messageBag
                };

                if ( isDebugEnabled && response.Debug != null )
                {
                    responseBag.Logs = response.Debug
                        ?.Logs
                        ?.Select( l => new ChatLogBag
                        {
                            Category = l.Category,
                            LogLevel = ( int ) l.LogLevel,
                            LogLevelName = l.LogLevel.ToString(),
                            Message = l.Message,
                            Timestamp = ( long ) ( l.Timestamp - startTimestamp ).TotalMilliseconds
                        } ).ToList()
                        ?? new List<ChatLogBag>();

                    responseBag.Logs.AddRange( internalLogs.Select( l => new ChatLogBag
                    {
                        Category = l.Category,
                        LogLevel = ( int ) l.LogLevel,
                        LogLevelName = l.LogLevel.ToString(),
                        Message = l.Message,
                        Timestamp = ( long ) ( l.Timestamp - startTimestamp ).TotalMilliseconds
                    } ) );
                }

                yield return responseBag;
            }
        }

        /// <summary>
        /// Gets the error message to send to the client when the agent fails
        /// while generating a response. The innermost exception usually holds
        /// the reason the AI provider rejected the request, such as the
        /// conversation exceeding the model's context length.
        /// </summary>
        /// <param name="exception">The exception that was thrown.</param>
        /// <returns>The error message to display to the individual.</returns>
        private static string GetResponseErrorMessage( Exception exception )
        {
            var innerException = exception;

            while ( innerException.InnerException != null )
            {
                innerException = innerException.InnerException;
            }

            if ( innerException.Message.IsNullOrWhiteSpace() )
            {
                return "An error occurred while getting a response from the AI provider.";
            }

            return $"An error occurred while getting a response from the AI provider: {innerException.Message}";
        }

        #endregion

        #region Block Actions

        [BlockAction]
        public async Task<BlockActionResult> GetDockedConfiguration( string sessionKey )
        {
            return ActionOk( await GetConfigurationBag( IdHasher.Instance.GetId( sessionKey ) ) );
        }

        /// <summary>
        /// Sends a user message to the chat agent for the specified session and returns the assistant's response.
        /// </summary>
        /// <param name="message">The message from the user.</param>
        /// <returns>A block action result containing the assistant's response message and token usage metrics.</returns>
        [BlockAction]
        public async Task<BlockActionResult> SendMessage( SendMessageRequestBag request )
        {
            var agentCache = GetConfiguredAgent( out var refusal );

            if ( agentCache == null )
            {
                return ActionBadRequest( refusal );
            }

            if ( !agentCache.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( "You are not authorized to access this agent." );
            }

            var sessionId = IdHasher.Instance.GetId( request.SessionIdKey ) ?? 0;

            if ( !TryValidateSession( sessionId, agentCache.Id, out var sessionErrorMessage ) )
            {
                return ActionBadRequest( sessionErrorMessage );
            }

            // Debug output includes the agent's internal prompts and tool calls,
            // so only honor the request for debug output from administrators.
            var isDebugEnabled = request.IsDebugEnabled && BlockCache.IsAuthorized( Authorization.ADMINISTRATE, RequestContext.CurrentPerson );

            var startTimestamp = RockDateTime.Now;
            var sw = System.Diagnostics.Stopwatch.StartNew();

            var agent = _agentBuilder.Build( agentCache.Id, new ChatAgentOptions
            {
                IsDebugEnabled = isDebugEnabled,
            } );

            await agent.LoadSessionAsync( sessionId );
            await AddTransientAnchorsAsync( agent );
            await agent.AddMessageAsync( AuthorRole.User, request.Message );

            var responseStream = GetResponseStreamAsync( agent, isDebugEnabled, startTimestamp, sw );

            return new ServerSentEventsBlockActionResult<SendMessageResponseBag>( responseStream );
        }

        /// <summary>
        /// Starts a new chat session with the configured agent.
        /// </summary>
        /// <returns>A block action result containing the new session details.</returns>
        [BlockAction]
        public async Task<BlockActionResult> StartNewSession()
        {
            var agentCache = GetConfiguredAgent( out var refusal );

            if ( agentCache == null )
            {
                return ActionBadRequest( refusal );
            }

            if ( !agentCache.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( "You are not authorized to access this agent." );
            }

            var agent = _agentBuilder.Build( agentCache.Id, new ChatAgentOptions() );

            // Start a new session.
            await agent.StartNewSessionAsync( IsDockedMode ? SessionType.Docked : SessionType.Standard );

            return ActionOk( new ChatSessionBag
            {
                IdKey = agent.SessionId.Value.AsIdKey(),
                LastMessageDateTime = RockDateTime.Now.ToRockDateTimeOffset(),
            } );
        }

        /// <summary>
        /// Loads a specific chat session and returns its messages and anchors if the session belongs to the current person.
        /// </summary>
        /// <param name="sessionIdKey">The unique identifier of the session to load.</param>
        /// <returns>A block action result containing session messages and anchors, or an error if not found.</returns>
        [BlockAction]
        public BlockActionResult LoadSession( string sessionIdKey )
        {
            var agentCache = GetConfiguredAgent( out var refusal );
            var sessionId = IdHasher.Instance.GetId( sessionIdKey ) ?? 0;

            if ( agentCache == null )
            {
                return ActionBadRequest( refusal );
            }

            if ( !agentCache.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( "You are not authorized to access this agent." );
            }

            if ( !TryValidateSession( sessionId, agentCache.Id, out var sessionErrorMessage ) )
            {
                return ActionBadRequest( sessionErrorMessage );
            }

            var messages = GetSessionMessages( sessionId );
            var anchors = GetSessionAnchors( sessionId );

            return ActionOk( new Dictionary<string, object>
            {
                ["messages"] = messages,
                ["anchors"] = anchors
            } );
        }

        /// <summary>
        /// Clears a chat session of all chat history.
        /// </summary>
        /// <param name="sessionIdKey">The unique identifier of the session to clear.</param>
        /// <returns>A block action result indicating success or failure.</returns>
        [BlockAction]
        public BlockActionResult ClearSession( string sessionIdKey )
        {
            var agentCache = GetConfiguredAgent( out var refusal );
            var sessionId = IdHasher.Instance.GetId( sessionIdKey ) ?? 0;

            if ( agentCache == null )
            {
                return ActionBadRequest( refusal );
            }

            if ( !agentCache.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( "You are not authorized to access this agent." );
            }

            var sessionService = new AIAgentSessionService( RockContext );
            var session = sessionService
                .Queryable()
                .Where( s => s.PersonAlias.PersonId == RequestContext.CurrentPerson.Id
                    && s.AIAgentId == agentCache.Id
                    && s.Id == sessionId )
                .FirstOrDefault();

            if ( session == null )
            {
                return ActionBadRequest( "Session not found." );
            }

            var sessionHistoryService = new AIAgentSessionHistoryService( RockContext );
            var messages = sessionHistoryService
                .Queryable()
                .Where( h => h.AIAgentSessionId == sessionId )
                .ToList();

            sessionHistoryService.DeleteRange( messages );

            RockContext.SaveChanges();

            return ActionOk();
        }

        /// <summary>
        /// Deletes a chat session if it belongs to the current person.
        /// </summary>
        /// <param name="sessionIdKey">The unique identifier of the session to delete.</param>
        /// <returns>A block action result indicating success or failure.</returns>
        [BlockAction]
        public BlockActionResult DeleteSession( string sessionIdKey )
        {
            var agentCache = GetConfiguredAgent( out var refusal );
            var sessionId = IdHasher.Instance.GetId( sessionIdKey ) ?? 0;

            if ( agentCache == null )
            {
                return ActionBadRequest( refusal );
            }

            if ( !agentCache.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( "You are not authorized to access this agent." );
            }

            var sessionService = new AIAgentSessionService( RockContext );
            var session = sessionService
                .Queryable()
                .Where( s => s.PersonAlias.PersonId == RequestContext.CurrentPerson.Id
                    && s.AIAgentId == agentCache.Id
                    && s.Id == sessionId )
                .FirstOrDefault();

            if ( session == null )
            {
                return ActionBadRequest( "Session not found." );
            }

            sessionService.Delete( session );
            RockContext.SaveChanges();

            return ActionOk();
        }

        /// <summary>
        /// Creates a context anchor for the specified entity within a chat session.
        /// </summary>
        /// <param name="sessionIdKey">The chat session identifier.</param>
        /// <param name="entityTypeName">The name of the entity type.</param>
        /// <param name="entityId">The unique identifier of the entity.</param>
        /// <returns>A block action result containing the updated session anchors.</returns>
        [BlockAction]
        public async Task<BlockActionResult> CreateAnchor( string sessionIdKey, string entityTypeName, int entityId )
        {
            var agentCache = GetConfiguredAgent( out var refusal );
            var sessionId = IdHasher.Instance.GetId( sessionIdKey ) ?? 0;

            if ( agentCache == null )
            {
                return ActionBadRequest( refusal );
            }

            if ( !agentCache.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( "You are not authorized to access this agent." );
            }

            if ( !TryValidateSession( sessionId, agentCache.Id, out var sessionErrorMessage ) )
            {
                return ActionBadRequest( sessionErrorMessage );
            }

            var entityTypeCache = EntityTypeCache.Get( "Rock.Model." + entityTypeName, false, RockContext );

            if ( entityTypeCache == null )
            {
                return ActionBadRequest( "Unknown entity type." );
            }

            var entity = Reflection.GetIEntityForEntityType( entityTypeCache.Id, entityId, RockContext );

            // Only allow anchoring entities the person is allowed to view.
            if ( entity == null || ( entity is ISecured securedEntity && !securedEntity.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) ) )
            {
                return ActionBadRequest( "Entity not found." );
            }

            var agent = _agentBuilder.Build( agentCache.Id, new ChatAgentOptions() );

            await agent.LoadSessionAsync( sessionId );
            await agent.AddAnchorAsync( entity );

            return ActionOk( GetSessionAnchors( sessionId ) );
        }

        /// <summary>
        /// Deletes an existing context anchor from a chat session.
        /// </summary>
        /// <param name="sessionIdKey">The chat session identifier.</param>
        /// <param name="entityTypeId">The identifier of the entity type whose anchor should be removed.</param>
        /// <returns>A block action result indicating success or failure.</returns>
        [BlockAction]
        public async Task<BlockActionResult> DeleteAnchor( string sessionIdKey, int entityTypeId )
        {
            var agentCache = GetConfiguredAgent( out var refusal );
            var sessionId = IdHasher.Instance.GetId( sessionIdKey ) ?? 0;

            if ( agentCache == null )
            {
                return ActionBadRequest( refusal );
            }

            if ( !agentCache.IsAuthorized( Authorization.VIEW, RequestContext.CurrentPerson ) )
            {
                return ActionBadRequest( "You are not authorized to access this agent." );
            }

            if ( !TryValidateSession( sessionId, agentCache.Id, out var sessionErrorMessage ) )
            {
                return ActionBadRequest( sessionErrorMessage );
            }

            var agent = _agentBuilder.Build( agentCache.Id, new ChatAgentOptions() );

            await agent.LoadSessionAsync( sessionId );
            await agent.RemoveAnchorAsync( entityTypeId );

            return ActionOk();
        }

        #endregion

        #region Helper Classes

        /// <summary>
        /// Represents summary information about a single chat session for display in the chat UI.
        /// </summary>
        private class ChatSessionBag
        {
            /// <summary>
            /// The unique identifier for the chat session.
            /// </summary>
            public string IdKey { get; set; }

            /// <summary>
            /// The date and time of the last message in the session.
            /// </summary>
            public DateTimeOffset LastMessageDateTime { get; set; }

            /// <summary>
            /// The display name for the session.
            /// </summary>
            public string Name { get; set; }
        }

        /// <summary>
        /// Represents a single chat message in a session, including its role, content, and token usage.
        /// </summary>
        private class ChatMessageBag
        {
            /// <summary>
            /// The number of milliseconds it took to process this message in the AI agent.
            /// </summary>
            public long Duration { get; set; }

            /// <summary>
            /// Gets or sets the role of the message author (e.g., User or Assistant).
            /// </summary>
            public AuthorRole Role { get; set; }

            /// <summary>
            /// Gets or sets the message content.
            /// </summary>
            public string Message { get; set; }

            /// <summary>
            /// Gets or sets the token count used by this message.
            /// </summary>
            public int TokenCount { get; set; }

            /// <summary>
            /// Gets or sets the cumulative token count consumed up to and including this message.
            /// </summary>
            public int ConsumedTokenCount { get; set; }
        }

        private class ChatLogBag
        {
            public string Category { get; set; }

            public int LogLevel { get; set; }

            public string LogLevelName { get; set; }

            public string Message { get; set; }

            public long Timestamp { get; set; }
        }

        /// <summary>
        /// Represents a request to send a message to the chat agent.
        /// </summary>
        public class SendMessageRequestBag
        {
            /// <summary>
            /// Gets or sets the message to send to the chat agent.
            /// </summary>
            public string Message { get; set; }

            /// <summary>
            /// Gets or sets the identifier of the chat session.
            /// </summary>
            public string SessionIdKey { get; set; }

            /// <summary>
            /// Requests that additional debug information be included in the response.
            /// </summary>
            public bool IsDebugEnabled { get; set; }
        }

        /// <summary>
        /// Represents the response from sending a message to the chat agent.
        /// </summary>
        private class SendMessageResponseBag
        {
            /// <summary>
            /// The response message from the chat agent.
            /// </summary>
            public ChatMessageBag Message { get; set; }

            /// <summary>
            /// The tool that was called, if any.
            /// </summary>
            public string Tool { get; set; }

            /// <summary>
            /// The debug logs that were collected during processing.
            /// </summary>
            public List<ChatLogBag> Logs { get; set; }

            /// <summary>
            /// The error that stopped the response from being generated. When
            /// this is set it will be the last item in the stream and the
            /// response should be discarded.
            /// </summary>
            public string ErrorMessage { get; set; }
        }

        /// <summary>
        /// Represents a context anchor attached to a chat session, linking it to a specific entity.
        /// </summary>
        private class ChatAnchorBag
        {
            /// <summary>
            /// Gets or sets the unique identifier for the anchor.
            /// </summary>
            public int Id { get; set; }

            /// <summary>
            /// Gets or sets the entity type identifier for the anchor.
            /// </summary>
            public int EntityTypeId { get; set; }

            /// <summary>
            /// Gets or sets the name of the entity type for the anchor.
            /// </summary>
            public string EntityTypeName { get; set; }

            /// <summary>
            /// Gets or sets the display name of the anchor.
            /// </summary>
            public string Name { get; set; }
        }

        #endregion
    }
}
