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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;

namespace Rock.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// The calls Rock makes for a chat bot under its sync credential: the bot's posts in the
    /// channels a viewer can read, its last post for the list, posting, editing and removing as
    /// it, scheduling a post for later, and the channels a poster may post in as it. In their own file because the transport's
    /// file was past the length one file should hold; the calls are the transport's all the same.
    /// </summary>
    /// <remarks>
    /// Rock decides who may do what with a bot, under Rock security, before any call; each call
    /// names the bot by its person's primary alias and the signed-in person as the viewer or the
    /// actor, so the platform starts every read from what that person can read, and posts only
    /// where they could post themselves. The platform never learns a right; it only refuses.
    /// </remarks>
    public static partial class ChatPlatformSyncHelper
    {
        #region The calls

        internal sealed partial class PlatformClient
        {
            private const string BotTimelinePath = "/rest/v1/rpc/chat_bot_timeline";

            private const string BotLastPostsPath = "/rest/v1/rpc/chat_bot_last_posts";

            private const string BotPostPath = "/rest/v1/rpc/chat_bot_post";

            private const string BotPostEditPath = "/rest/v1/rpc/chat_bot_post_edit";

            private const string BotPostRemovePath = "/rest/v1/rpc/chat_bot_post_remove";

            private const string BotSchedulePath = "/rest/v1/rpc/chat_bot_schedule";

            private const string BotScheduleEditPath = "/rest/v1/rpc/chat_bot_schedule_edit";

            private const string BotScheduleCancelPath = "/rest/v1/rpc/chat_bot_schedule_cancel";

            private const string BotChannelsPath = "/rest/v1/rpc/chat_bot_channels";

            private const string BotMentionablePath = "/rest/v1/rpc/chat_bot_mentionable";

            private const string RockEmojisPath = "/rest/v1/rpc/chat_rock_emojis";

            // Every code the platform raises has this shape, which its raise refuses to break.
            private static readonly Regex PlatformCodeShape = new Regex( @"^(auth|authz|rpc|sync|rt|push|door)\.[a-z][a-z0-9_]*$", RegexOptions.Compiled );

            /// <summary>
            /// Reads a page of the bot's posts in the channels the viewer can read, newest first,
            /// with the workflows the record shows posting as it.
            /// </summary>
            /// <param name="botAlias">The bot's person's primary alias.</param>
            /// <param name="viewerAlias">The signed-in person's primary alias.</param>
            /// <param name="cursor">The oldest message already shown, or null for the newest page.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The page, or the refusal. Never an exception.</returns>
            public async Task<BotCall<BotTimeline>> ReadBotTimelineAsync( Guid botAlias, Guid viewerAlias, long? cursor, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_bot_alias"] = botAlias.ToString( "D" ),
                    ["p_viewer_alias"] = viewerAlias.ToString( "D" ),
                    ["p_cursor"] = cursor
                };

                var answer = await CallBotAsync( BotTimelinePath, request, cancellationToken ).ConfigureAwait( false );
                if ( !answer.IsOk )
                {
                    return BotCall<BotTimeline>.From( answer );
                }

                var body = answer.Value as JObject;
                if ( body == null )
                {
                    return BotCall<BotTimeline>.Failed( "the chat platform answered a bot's posts with something that is not a page of them" );
                }

                return BotCall<BotTimeline>.Ok( ReadBotTimeline( body ) );
            }

            /// <summary>
            /// A page of a bot's posts as the platform answers it.
            /// </summary>
            /// <param name="body">The answer: its posts, its workflows, what is coming up and the next older page's cursor.</param>
            /// <returns>The page.</returns>
            internal static BotTimeline ReadBotTimeline( JObject body )
            {
                return new BotTimeline
                {
                    Posts = ( body["posts"] as JArray ?? new JArray() ).OfType<JObject>().Select( ReadBotPost ).Where( p => p != null ).ToList(),
                    Workflows = ( body["workflows"] as JArray ?? new JArray() )
                        .OfType<JObject>()
                        .Where( row => row["workflow_type_id"]?.Type == JTokenType.Integer )
                        .Select( row => new BotWorkflowPost
                        {
                            WorkflowTypeId = ( int ) row["workflow_type_id"],
                            LastPostedAt = ReadTime( row["last_posted_at"] )
                        } )
                        .ToList(),
                    ComingUp = ( body["coming_up"] as JArray )?.OfType<JObject>().Select( ReadBotQueuedPost ).Where( row => row != null ).ToList(),
                    NextCursor = body["next_cursor"]?.Type == JTokenType.Integer ? ( long? ) body["next_cursor"] : null
                };
            }

            /// <summary>
            /// One scheduled post as the platform writes it in a bot's timeline, or null where it is
            /// not a whole row.
            /// </summary>
            /// <param name="row">The row: its channel, words, time, scheduler and why it did not post.</param>
            /// <returns>The scheduled post, or null.</returns>
            private static BotQueuedPost ReadBotQueuedPost( JObject row )
            {
                var id = ReadGuid( row["id"] );
                var sendAt = ReadTime( row["send_at"] );
                if ( !id.HasValue || row["revision"]?.Type != JTokenType.Integer || !sendAt.HasValue )
                {
                    return null;
                }

                return new BotQueuedPost
                {
                    Id = id.Value,
                    Revision = ( int ) row["revision"],
                    Channel = row["channel"] as JObject,
                    Body = ( string ) row["body"],
                    Pieces = row["pieces"] as JArray,
                    SendAt = sendAt.Value,
                    ScheduledByAlias = ReadGuid( row["scheduled_by_alias"] ),
                    NotPostedReason = ( string ) row["not_posted_reason"]
                };
            }

            /// <summary>
            /// Reads each bot's newest live post in a channel the viewer can read, for the list.
            /// </summary>
            /// <param name="viewerAlias">The signed-in person's primary alias.</param>
            /// <param name="botAliases">The bots' persons' primary aliases.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>One row per bot that has such a post, or the refusal. Never an exception.</returns>
            public async Task<BotCall<List<BotLastPost>>> ReadBotLastPostsAsync( Guid viewerAlias, IReadOnlyCollection<Guid> botAliases, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_viewer_alias"] = viewerAlias.ToString( "D" ),
                    ["p_bot_aliases"] = new JArray( botAliases.Select( a => a.ToString( "D" ) ) )
                };

                var answer = await CallBotAsync( BotLastPostsPath, request, cancellationToken ).ConfigureAwait( false );
                if ( !answer.IsOk )
                {
                    return BotCall<List<BotLastPost>>.From( answer );
                }

                return BotCall<List<BotLastPost>>.Ok( ( answer.Value?["posts"] as JArray ?? new JArray() )
                    .OfType<JObject>()
                    .Select( row => new BotLastPost
                    {
                        BotAlias = ReadGuid( row["bot_alias"] ) ?? Guid.Empty,
                        At = ReadTime( row["created_at"] ),
                        Preview = ( string ) row["preview"]
                    } )
                    .Where( row => row.BotAlias != Guid.Empty )
                    .ToList() );
            }

            /// <summary>
            /// Posts as the bot in a channel: for a person, where they could post themselves; for a
            /// workflow, under the bot's own room limit. Once, since only a caller with a key may ask
            /// again after a lost answer without the post showing twice.
            /// </summary>
            /// <param name="botAlias">The bot's person's primary alias.</param>
            /// <param name="channelGuid">The channel, which is the chat group's Guid.</param>
            /// <param name="body">The message, posted as written.</param>
            /// <param name="actorAlias">The person posting, or null for a workflow.</param>
            /// <param name="workflowTypeId">The workflow's type, for a workflow's post; else null.</param>
            /// <param name="workflowId">The workflow, for a workflow's post; else null.</param>
            /// <param name="postKey">The key the platform knows the post by when it is asked for again, or null for none.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The new message's id, or the refusal. Never an exception.</returns>
            public async Task<BotCall<long>> PostAsBotAsync( Guid botAlias, Guid channelGuid, string body, Guid? actorAlias, int? workflowTypeId, int? workflowId, Guid? postKey, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_bot_alias"] = botAlias.ToString( "D" ),
                    ["p_channel"] = channelGuid.ToString( "D" ),
                    ["p_body"] = body,
                    ["p_actor_alias"] = actorAlias?.ToString( "D" )
                };

                // Named only for a workflow's post, so a person's reads the same to the platform
                // whatever it adds for workflows.
                if ( workflowTypeId.HasValue )
                {
                    request["p_workflow_type_id"] = workflowTypeId.Value;
                    request["p_workflow_id"] = workflowId;
                }

                if ( postKey.HasValue )
                {
                    request[PostKeyArgument] = postKey.Value.ToString( "D" );
                }

                return ReadMessageId( await CallBotAsync( BotPostPath, request, cancellationToken ).ConfigureAwait( false ) );
            }

            /// <summary>
            /// Edits one of the bot's posts. The platform answers as for a message that does not
            /// exist unless the message is the bot's.
            /// </summary>
            /// <param name="botAlias">The bot's person's primary alias.</param>
            /// <param name="messageId">The message.</param>
            /// <param name="body">Its new words.</param>
            /// <param name="actorAlias">The person editing.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The message's id, or the refusal. Never an exception.</returns>
            public async Task<BotCall<long>> EditBotPostAsync( Guid botAlias, long messageId, string body, Guid actorAlias, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_bot_alias"] = botAlias.ToString( "D" ),
                    ["p_message_id"] = messageId,
                    ["p_body"] = body,
                    ["p_actor_alias"] = actorAlias.ToString( "D" )
                };

                return ReadMessageId( await CallBotAsync( BotPostEditPath, request, cancellationToken ).ConfigureAwait( false ) );
            }

            /// <summary>
            /// Removes one of the bot's posts, tied to the bot as an edit is.
            /// </summary>
            /// <param name="botAlias">The bot's person's primary alias.</param>
            /// <param name="messageId">The message.</param>
            /// <param name="actorAlias">The person removing it.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The message's id, or the refusal. Never an exception.</returns>
            public async Task<BotCall<long>> RemoveBotPostAsync( Guid botAlias, long messageId, Guid actorAlias, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_bot_alias"] = botAlias.ToString( "D" ),
                    ["p_message_id"] = messageId,
                    ["p_actor_alias"] = actorAlias.ToString( "D" )
                };

                return ReadMessageId( await CallBotAsync( BotPostRemovePath, request, cancellationToken ).ConfigureAwait( false ) );
            }

            /// <summary>
            /// Schedules a post as the bot for a person, in a channel they could post in themselves.
            /// The platform answers an id it has already taken from them with that first post, so the
            /// same post asked for again after a lost answer is never made twice.
            /// </summary>
            /// <param name="botAlias">The bot's person's primary alias.</param>
            /// <param name="scheduledId">The post's own id, made by the page once for each post meant.</param>
            /// <param name="channelGuid">The channel, which is the chat group's Guid.</param>
            /// <param name="body">The message, posted as written.</param>
            /// <param name="sendAt">When it posts.</param>
            /// <param name="actorAlias">The person scheduling it.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The scheduled post's id, or the refusal. Never an exception.</returns>
            public async Task<BotCall<Guid>> ScheduleBotPostAsync( Guid botAlias, Guid scheduledId, Guid channelGuid, string body, DateTimeOffset sendAt, Guid actorAlias, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_bot_alias"] = botAlias.ToString( "D" ),
                    ["p_scheduled_id"] = scheduledId.ToString( "D" ),
                    ["p_channel"] = channelGuid.ToString( "D" ),
                    ["p_body"] = body,
                    ["p_send_at"] = WriteTime( sendAt ),
                    ["p_actor_alias"] = actorAlias.ToString( "D" )
                };

                return ReadScheduledId( await CallBotAsync( BotSchedulePath, request, cancellationToken ).ConfigureAwait( false ) );
            }

            /// <summary>
            /// Changes a scheduled post's words and time; the person editing becomes the one it posts
            /// for. The platform answers as for a post that is not there unless it is the bot's, in a
            /// channel the person can read, and refuses one changed since the revision named.
            /// </summary>
            /// <param name="botAlias">The bot's person's primary alias.</param>
            /// <param name="scheduledId">The scheduled post.</param>
            /// <param name="revision">The revision of it the person saw.</param>
            /// <param name="body">Its new words.</param>
            /// <param name="sendAt">When it posts, or null to keep the exact moment it has.</param>
            /// <param name="actorAlias">The person editing.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The scheduled post's id, or the refusal. Never an exception.</returns>
            public async Task<BotCall<Guid>> EditScheduledBotPostAsync( Guid botAlias, Guid scheduledId, int revision, string body, DateTimeOffset? sendAt, Guid actorAlias, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_bot_alias"] = botAlias.ToString( "D" ),
                    ["p_scheduled_id"] = scheduledId.ToString( "D" ),
                    ["p_revision"] = revision,
                    ["p_body"] = body,
                    ["p_actor_alias"] = actorAlias.ToString( "D" )
                };

                if ( sendAt.HasValue )
                {
                    request["p_send_at"] = WriteTime( sendAt.Value );
                }

                return ReadScheduledId( await CallBotAsync( BotScheduleEditPath, request, cancellationToken ).ConfigureAwait( false ) );
            }

            /// <summary>
            /// Cancels a scheduled post, tied to the bot as an edit is. Only Rock knows who may post
            /// as the bot, and only the platform whose the post is at that moment, so Rock says which
            /// rule holds and the platform applies it.
            /// </summary>
            /// <param name="botAlias">The bot's person's primary alias.</param>
            /// <param name="scheduledId">The scheduled post.</param>
            /// <param name="revision">The revision of it the person saw.</param>
            /// <param name="actorAlias">The person canceling it.</param>
            /// <param name="isOwnOnly">Whether they may cancel only a post that is theirs, as someone who may not post as the bot.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The scheduled post's id, or the refusal. Never an exception.</returns>
            public async Task<BotCall<Guid>> CancelScheduledBotPostAsync( Guid botAlias, Guid scheduledId, int revision, Guid actorAlias, bool isOwnOnly, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_bot_alias"] = botAlias.ToString( "D" ),
                    ["p_scheduled_id"] = scheduledId.ToString( "D" ),
                    ["p_revision"] = revision,
                    ["p_actor_alias"] = actorAlias.ToString( "D" ),
                    ["p_own_only"] = isOwnOnly
                };

                return ReadScheduledId( await CallBotAsync( BotScheduleCancelPath, request, cancellationToken ).ConfigureAwait( false ) );
            }

            /// <summary>
            /// An instant as the platform's calls take it, in UTC.
            /// </summary>
            private static string WriteTime( DateTimeOffset at )
            {
                return at.ToUniversalTime().ToString( "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture );
            }

            /// <summary>
            /// The shared channels the person could post in themselves, which are the only ones
            /// they may post in as the bot.
            /// </summary>
            /// <param name="botAlias">The bot's person's primary alias.</param>
            /// <param name="actorAlias">The person who would post.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The channels in chat's own shape, or the refusal. Never an exception.</returns>
            public async Task<BotCall<JArray>> ReadBotChannelsAsync( Guid botAlias, Guid actorAlias, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_bot_alias"] = botAlias.ToString( "D" ),
                    ["p_actor_alias"] = actorAlias.ToString( "D" )
                };

                var answer = await CallBotAsync( BotChannelsPath, request, cancellationToken ).ConfigureAwait( false );
                if ( !answer.IsOk )
                {
                    return BotCall<JArray>.From( answer );
                }

                return answer.Value?["channels"] is JArray rows
                    ? BotCall<JArray>.Ok( new JArray( rows.OfType<JObject>() ) )
                    : BotCall<JArray>.Failed( "the chat platform answered a list of channels with something that is not one" );
            }

            /// <summary>
            /// The people a post as the bot may mention in a channel: only where the room shows its
            /// members to the bot, so a mention never tells who is in a room that hides them.
            /// </summary>
            /// <param name="botAlias">The bot's person's primary alias.</param>
            /// <param name="channelGuid">The channel.</param>
            /// <param name="actorAlias">The person who would post.</param>
            /// <param name="query">What they typed after the at sign.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The people in chat's own mention shape, or the refusal. Never an exception.</returns>
            public async Task<BotCall<JArray>> ReadBotMentionableAsync( Guid botAlias, Guid channelGuid, Guid actorAlias, string query, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_bot_alias"] = botAlias.ToString( "D" ),
                    ["p_channel"] = channelGuid.ToString( "D" ),
                    ["p_actor_alias"] = actorAlias.ToString( "D" ),
                    ["p_query"] = query ?? string.Empty
                };

                var answer = await CallBotAsync( BotMentionablePath, request, cancellationToken ).ConfigureAwait( false );
                if ( !answer.IsOk )
                {
                    return BotCall<JArray>.From( answer );
                }

                return answer.Value?["people"] is JArray rows
                    ? BotCall<JArray>.Ok( new JArray( rows.OfType<JObject>() ) )
                    : BotCall<JArray>.Failed( "the chat platform answered a list of people with something that is not one" );
            }

            /// <summary>
            /// The church's emoji catalog in the picker's order, the same list chat gives the
            /// church's people. The platform reads the church from the sync credential alone.
            /// </summary>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The emoji in chat's own shape, or the refusal. Never an exception.</returns>
            public async Task<BotCall<JArray>> ReadRockEmojisAsync( CancellationToken cancellationToken )
            {
                var answer = await CallBotAsync( RockEmojisPath, new JObject(), cancellationToken ).ConfigureAwait( false );
                if ( !answer.IsOk )
                {
                    return BotCall<JArray>.From( answer );
                }

                var catalog = ReadEmojiCatalog( answer.Value );

                return catalog != null
                    ? BotCall<JArray>.Ok( catalog )
                    : BotCall<JArray>.Failed( "the chat platform answered the emoji catalog with something that is not one" );
            }

            /// <summary>
            /// A post's or its edit's answer, which names the message by its id. An answer without one
            /// came from a call that was made.
            /// </summary>
            private static BotCall<long> ReadMessageId( BotCall<JToken> answer )
            {
                if ( !answer.IsOk )
                {
                    return BotCall<long>.From( answer );
                }

                var id = answer.Value?["id"];

                return id?.Type == JTokenType.Integer
                    ? BotCall<long>.Ok( ( long ) id )
                    : BotCall<long>.Lost( "the chat platform answered a post without its message's id" );
            }

            /// <summary>
            /// The answer to a call on the queue, which names the scheduled post by its own id. An
            /// answer without one came from a call that was made.
            /// </summary>
            private static BotCall<Guid> ReadScheduledId( BotCall<JToken> answer )
            {
                if ( !answer.IsOk )
                {
                    return BotCall<Guid>.From( answer );
                }

                var id = ReadGuid( answer.Value?["id"] );

                return id.HasValue
                    ? BotCall<Guid>.Ok( id.Value )
                    : BotCall<Guid>.Lost( "the chat platform answered a scheduled post without its id" );
            }

            /// <summary>
            /// Posts one bot call under the platform token, signing in first where it is needed.
            /// Unlike the other calls, a refusal keeps the platform's sentence beside its code, so a
            /// refusal Rock has no words of its own for still reads as a sentence. Never repeated: a
            /// call that was sent and not answered may have been made, and is told apart from one
            /// that never went out.
            /// </summary>
            private async Task<BotCall<JToken>> CallBotAsync( string path, JObject request, CancellationToken cancellationToken )
            {
                var isSent = false;

                try
                {
                    if ( !await EnsureSignedInAsync( cancellationToken ).ConfigureAwait( false ) )
                    {
                        return BotCall<JToken>.Failed( "this organization could not sign in to the chat platform" );
                    }

                    var content = new StringContent( request.ToString( Formatting.None ), Encoding.UTF8, "application/json" );

                    using ( var message = BuildSyncRequest( path, content ) )
                    {
                        isSent = true;

                        using ( var response = await _httpClient.SendAsync( message, cancellationToken ).ConfigureAwait( false ) )
                        {
                            var text = response.Content == null ? null : await response.Content.ReadAsStringAsync().ConfigureAwait( false );
                            var body = ReadJson( text );

                            if ( response.IsSuccessStatusCode )
                            {
                                return BotCall<JToken>.Ok( body );
                            }

                            if ( IsPostKeyUnknown( request, body ) )
                            {
                                request.Remove( PostKeyArgument );
                                return await CallBotAsync( path, request, cancellationToken ).ConfigureAwait( false );
                            }

                            NoteRefusal( ( string ) ( body as JObject )?["message"] );
                            var failure = "the chat platform refused the call: HTTP " + ( int ) response.StatusCode;

                            // A gateway that gave up waiting says nothing of what the platform behind it did.
                            return ReadBotRefusal( body ) ?? ( ( int ) response.StatusCode >= 500 ? BotCall<JToken>.Lost( failure ) : BotCall<JToken>.Failed( failure, IsTurnedAway( response.StatusCode ) ) );
                        }
                    }
                }
                catch ( Exception exception )
                {
                    var failure = "the chat platform could not be reached: " + exception.GetBaseException().Message;

                    return isSent ? BotCall<JToken>.Lost( failure ) : BotCall<JToken>.Failed( failure );
                }
            }

            /// <summary>
            /// A refused call's code and sentence, as the data API reports a raise: the code in its
            /// message, the person's sentence in its hint. Its details are the log's text, such as
            /// the seconds a send limit waits, and never reach a person. Null where the answer names
            /// no code in the shape the platform raises them in: the data API's own errors carry a
            /// hint for a developer, such as which function it guessed was meant, which is no
            /// sentence for a person.
            /// </summary>
            /// <param name="body">The refusal's body.</param>
            /// <returns>The refusal, or null.</returns>
            internal static BotCall<JToken> ReadBotRefusal( JToken body )
            {
                var refusal = body as JObject;
                var code = ( string ) refusal?["message"];

                return code != null && PlatformCodeShape.IsMatch( code ) ? BotCall<JToken>.Refused( code, ( string ) refusal["hint"] ) : null;
            }

            /// <summary>
            /// An answer's JSON, with times left as written, or null where it is not JSON.
            /// </summary>
            private static JToken ReadJson( string text )
            {
                if ( text.IsNullOrWhiteSpace() )
                {
                    return null;
                }

                try
                {
                    using ( var reader = new JsonTextReader( new StringReader( text ) ) { DateParseHandling = DateParseHandling.None } )
                    {
                        return JToken.Load( reader );
                    }
                }
                catch ( JsonException )
                {
                    // A gateway that answered in its own words rather than the project's.
                    return null;
                }
            }
        }

        #endregion The calls

        #region The helper's calls

        /// <summary>
        /// One post as the platform writes it in a bot's timeline and in a post's answer, or null
        /// where it is not a whole post.
        /// </summary>
        /// <param name="row">The post: its message, its channel, and the record's source, actor and workflow type.</param>
        /// <returns>The post, or null.</returns>
        internal static BotPost ReadBotPost( JObject row )
        {
            var message = row?["message"] as JObject;
            var channel = row?["channel"] as JObject;

            if ( message == null || channel == null || message["id"]?.Type != JTokenType.Integer )
            {
                return null;
            }

            return new BotPost
            {
                MessageId = ( long ) message["id"],
                Message = message,
                Channel = channel,
                Source = ( string ) row["source"],
                ActorAlias = Guid.TryParse( ( string ) row["actor_alias"], out var actor ) ? actor : ( Guid? ) null,
                WorkflowTypeId = row["workflow_type_id"]?.Type == JTokenType.Integer ? ( int? ) row["workflow_type_id"] : null
            };
        }

        /// <summary>
        /// The church's emoji catalog as the platform answers it, in the picker's order, or null
        /// where the answer holds no list.
        /// </summary>
        /// <param name="answer">The answer, with its list of emoji.</param>
        /// <returns>The emoji, or null.</returns>
        internal static JArray ReadEmojiCatalog( JToken answer )
        {
            // Only whole entries are kept, so the picker never draws a row it cannot read.
            return answer?["emojis"] is JArray rows ? new JArray( rows.OfType<JObject>() ) : null;
        }

        /// <summary>
        /// The transport the bot calls use: the process's client, so a call made just after a push
        /// reuses its sign-in.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <returns>The client.</returns>
        internal static PlatformClient BotTransportFor( ChatPlatformConfiguration configuration )
        {
            return TransportFor( configuration );
        }

        #endregion The helper's calls

        #region Types

        /// <summary>
        /// What a bot call came to: its value, the platform's refusal with its code and sentence,
        /// or why there was no answer to read.
        /// </summary>
        /// <typeparam name="T">The value's type.</typeparam>
        internal sealed class BotCall<T>
        {
            /// <summary>
            /// The answer, where the call was answered.
            /// </summary>
            public T Value { get; private set; }

            /// <summary>
            /// The platform's refusal code, such as rpc.rate_limited, or null.
            /// </summary>
            public string Code { get; private set; }

            /// <summary>
            /// The platform's sentence for its refusal, or null where it gave none.
            /// </summary>
            public string Sentence { get; private set; }

            /// <summary>
            /// Why there was no answer to read, for a log: the platform unreached, or an answer of
            /// the wrong shape. Null where the call was answered or refused.
            /// </summary>
            public string Failure { get; private set; }

            /// <summary>
            /// Whether the call went out and its answer never came back, so what it asked for may have
            /// been done. A write that was lost is never made again unasked.
            /// </summary>
            public bool IsLost { get; private set; }

            /// <summary>
            /// Whether the call itself was turned away in words that are not the platform's, so the
            /// same call would be again.
            /// </summary>
            public bool IsTurnedAway { get; private set; }

            /// <summary>
            /// Whether the call was answered.
            /// </summary>
            public bool IsOk => Code == null && Failure == null;

            /// <summary>
            /// An answer.
            /// </summary>
            public static BotCall<T> Ok( T value ) => new BotCall<T> { Value = value };

            /// <summary>
            /// The platform's refusal.
            /// </summary>
            public static BotCall<T> Refused( string code, string sentence ) => new BotCall<T> { Code = code, Sentence = sentence };

            /// <summary>
            /// No answer to read.
            /// </summary>
            public static BotCall<T> Failed( string failure, bool isTurnedAway = false ) => new BotCall<T> { Failure = failure, IsTurnedAway = isTurnedAway };

            /// <summary>
            /// No answer to read, from a call that went out.
            /// </summary>
            public static BotCall<T> Lost( string failure ) => new BotCall<T> { Failure = failure, IsLost = true };

            /// <summary>
            /// Another call's refusal or failure, carried over.
            /// </summary>
            public static BotCall<T> From<TOther>( BotCall<TOther> other ) => new BotCall<T> { Code = other.Code, Sentence = other.Sentence, Failure = other.Failure, IsLost = other.IsLost, IsTurnedAway = other.IsTurnedAway };
        }

        /// <summary>
        /// One of a bot's posts as the platform answers it.
        /// </summary>
        internal sealed class BotPost
        {
            /// <summary>
            /// The message's id.
            /// </summary>
            public long MessageId { get; set; }

            /// <summary>
            /// The message in chat's own feed shape, masks applied, as members see it.
            /// </summary>
            public JObject Message { get; set; }

            /// <summary>
            /// The channel it went to, in chat's own room pick shape.
            /// </summary>
            public JObject Channel { get; set; }

            /// <summary>
            /// person, schedule, workflow or import.
            /// </summary>
            public string Source { get; set; }

            /// <summary>
            /// The person who posted it, as their primary alias, or null for a workflow or an import.
            /// </summary>
            public Guid? ActorAlias { get; set; }

            /// <summary>
            /// The workflow type whose workflow posted it, or null.
            /// </summary>
            public int? WorkflowTypeId { get; set; }
        }

        /// <summary>
        /// A post scheduled as a bot, waiting to go or not posted, as the platform answers it.
        /// </summary>
        internal sealed class BotQueuedPost
        {
            /// <summary>
            /// The scheduled post's id, made by the page that scheduled it; no message's.
            /// </summary>
            public Guid Id { get; set; }

            /// <summary>
            /// Which version of it this is, which a change or a cancel of it names.
            /// </summary>
            public int Revision { get; set; }

            /// <summary>
            /// The channel it goes to, in chat's own room pick shape; null for its own scheduler once
            /// they can no longer read the channel.
            /// </summary>
            public JObject Channel { get; set; }

            /// <summary>
            /// Its words as typed; null where the viewer blocked the bot.
            /// </summary>
            public string Body { get; set; }

            /// <summary>
            /// Its words as chat draws them, or null.
            /// </summary>
            public JArray Pieces { get; set; }

            /// <summary>
            /// When it posts.
            /// </summary>
            public DateTimeOffset SendAt { get; set; }

            /// <summary>
            /// The person it posts for: who scheduled it, or last edited it.
            /// </summary>
            public Guid? ScheduledByAlias { get; set; }

            /// <summary>
            /// Why it did not post: off, cannot_post, listed_word, late or chat_was_off; null while it waits.
            /// </summary>
            public string NotPostedReason { get; set; }
        }

        /// <summary>
        /// A page of a bot's posts, with the workflows the record shows posting as it.
        /// </summary>
        internal sealed class BotTimeline
        {
            /// <summary>
            /// The posts, newest first.
            /// </summary>
            public List<BotPost> Posts { get; set; } = new List<BotPost>();

            /// <summary>
            /// One row per workflow type the record shows posting as the bot in a readable channel.
            /// </summary>
            public List<BotWorkflowPost> Workflows { get; set; } = new List<BotWorkflowPost>();

            /// <summary>
            /// What is scheduled as the bot, in the channels the viewer can read and what they
            /// scheduled themselves: what did not post first, then in time order. Null on an older
            /// page, which carries none.
            /// </summary>
            public List<BotQueuedPost> ComingUp { get; set; }

            /// <summary>
            /// The oldest post on this page, which the next older page is read from; null where
            /// this page is the last.
            /// </summary>
            public long? NextCursor { get; set; }
        }

        /// <summary>
        /// One workflow type's last post as a bot.
        /// </summary>
        internal sealed class BotWorkflowPost
        {
            /// <summary>
            /// The workflow type.
            /// </summary>
            public int WorkflowTypeId { get; set; }

            /// <summary>
            /// When it last posted as the bot.
            /// </summary>
            public DateTimeOffset? LastPostedAt { get; set; }
        }

        /// <summary>
        /// A bot's newest live post in a channel the viewer can read.
        /// </summary>
        internal sealed class BotLastPost
        {
            /// <summary>
            /// The bot's person's primary alias.
            /// </summary>
            public Guid BotAlias { get; set; }

            /// <summary>
            /// When it was posted.
            /// </summary>
            public DateTimeOffset? At { get; set; }

            /// <summary>
            /// Its words on one line.
            /// </summary>
            public string Preview { get; set; }
        }

        #endregion Types
    }
}
