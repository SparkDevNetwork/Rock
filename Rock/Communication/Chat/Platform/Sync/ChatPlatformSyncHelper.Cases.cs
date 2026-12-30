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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Newtonsoft.Json.Linq;

namespace Rock.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// The moderation cases Rock reads and acts on under its sync credential. In their own file
    /// because the transport's file was past the length one file should hold; the calls are the
    /// transport's all the same.
    /// </summary>
    /// <remarks>
    /// The platform keeps the cases and sends ids only: who reported, whom, in which room. Every
    /// name is Rock's to give, and only Rock decides who may see a case. Text reaches Rock only as
    /// the snapshot a report or a removal kept, which is what a member reading the room saw.
    /// </remarks>
    public static partial class ChatPlatformSyncHelper
    {
        #region The calls

        internal sealed partial class PlatformClient
        {
            private const string CasesPath = "/rest/v1/rpc/chat_rock_cases";

            private const string CasePath = "/rest/v1/rpc/chat_rock_case";

            private const string CaseActPath = "/rest/v1/rpc/chat_rock_case_act";

            /// <summary>
            /// How long a link to a case's file opens it: as long as the links chat gives its people,
            /// so a video can be watched to its end.
            /// </summary>
            private const int CaseFileLinkSeconds = 300;

            /// <summary>
            /// The most cases the platform answers in one page.
            /// </summary>
            internal const int CasesPage = 500;

            /// <summary>
            /// The most cases a list holds, the newest opened. An estimate: a church works its
            /// queue, so thousands of cases of one status is a queue nobody reads to the end.
            /// </summary>
            internal const int MaximumCases = 2000;

            /// <summary>
            /// Lists the church's cases under its sync credential, newest opened first.
            /// </summary>
            /// <param name="query">The status and window, each open where it is null.</param>
            /// <param name="cancellationToken">Ends the list when its time is up.</param>
            /// <returns>The cases, or why there are none. Never an exception.</returns>
            /// <remarks>
            /// A page at a time, each after the whole cursor of the last case read, until a short
            /// page or <see cref="MaximumCases"/>. One page failing fails the list, since a queue
            /// shown in part would read as the cases left out being worked.
            /// </remarks>
            public async Task<ModerationCases> ReadCasesAsync( CasesQuery query, CancellationToken cancellationToken )
            {
                // Sent even when null: the platform reads a missing status as open, and null as every status.
                var filters = new JObject
                {
                    ["p_status"] = query.Status
                };

                if ( query.From.HasValue )
                {
                    filters["p_from"] = query.From.Value.ToString( "o", CultureInfo.InvariantCulture );
                }

                if ( query.To.HasValue )
                {
                    filters["p_to"] = query.To.Value.ToString( "o", CultureInfo.InvariantCulture );
                }

                var cases = new List<ModerationCase>();
                JObject cursor = null;

                while ( true )
                {
                    var request = ( JObject ) filters.DeepClone();
                    if ( cursor != null )
                    {
                        request.Merge( cursor );
                    }

                    request["p_limit"] = CasesPage;

                    var answer = await PostAsync( CasesPath, request, cancellationToken ).ConfigureAwait( false );
                    if ( answer.Failure != null )
                    {
                        return new ModerationCases { Failure = answer.Failure };
                    }

                    if ( !( ( answer.Body as JObject )?["cases"] is JArray rows ) )
                    {
                        return new ModerationCases { Failure = "the chat platform answered a list of cases with something that is not one" };
                    }

                    foreach ( var row in rows )
                    {
                        var moderationCase = ReadCase( row as JObject );
                        if ( moderationCase == null )
                        {
                            return new ModerationCases { Failure = "the chat platform answered a list of cases with a row that is not a case" };
                        }

                        cases.Add( moderationCase );
                    }

                    if ( rows.Count < CasesPage || cases.Count >= MaximumCases )
                    {
                        return new ModerationCases { Cases = cases };
                    }

                    // The time goes back exactly as written, so the next page neither repeats nor
                    // skips a case opened in the same microsecond.
                    var last = ( JObject ) rows.Last;
                    cursor = new JObject
                    {
                        ["p_before_at"] = last["opened_at"],
                        ["p_before_id"] = last["id"]
                    };
                }
            }

            /// <summary>
            /// Reads one case of the church with its reports and history.
            /// </summary>
            /// <param name="caseId">The case.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The case, no case where the church has none by that id, or why the read failed.</returns>
            public async Task<ModerationCaseRead> ReadCaseAsync( long caseId, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_case_id"] = caseId
                };

                return ReadCaseAnswer( await PostAsync( CasePath, request, cancellationToken ).ConfigureAwait( false ) );
            }

            /// <summary>
            /// Acts on one case as a moderator: removes or restores its message, dismisses it or
            /// opens it again.
            /// </summary>
            /// <param name="caseId">The case.</param>
            /// <param name="action">remove, restore, dismiss or reopen.</param>
            /// <param name="moderatorAlias">The acting person's primary alias, which the case's history keeps.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The case after the act, or the refusal's code, or why the call failed.</returns>
            /// <remarks>
            /// Once, without a retry: an act whose answer was lost may have landed, and the person
            /// acting sees the case as it is when they reload.
            /// </remarks>
            public async Task<ModerationCaseRead> ActOnCaseAsync( long caseId, string action, Guid moderatorAlias, CancellationToken cancellationToken )
            {
                var request = new JObject
                {
                    ["p_case_id"] = caseId,
                    ["p_action"] = action,
                    ["p_moderator_alias"] = moderatorAlias.ToString( "D" )
                };

                return ReadCaseAnswer( await PostAsync( CaseActPath, request, cancellationToken ).ConfigureAwait( false ) );
            }

            /// <summary>
            /// Has Storage sign a link to a file that a case keeps. The link opens the file for
            /// anybody who holds it, so it is made for one press and never stored or logged.
            /// </summary>
            /// <param name="fileId">The file, which the caller found in a case the person may read.</param>
            /// <param name="cancellationToken">Ends the call when its time is up.</param>
            /// <returns>The link; or that there is no such file any more; or why the call failed. Never an exception.</returns>
            public async Task<(string Link, bool IsGone, string Failure)> SignCaseFileAsync( Guid fileId, CancellationToken cancellationToken )
            {
                var path = $"/object/sign/chat-attachments/{_configuration.TenantId:D}/{fileId:D}";
                var answer = await PostAsync( "/storage/v1" + path, new JObject { ["expiresIn"] = CaseFileLinkSeconds }, cancellationToken ).ConfigureAwait( false );

                // Storage's words for a file it does not have, or that no case keeps.
                if ( answer.RefusalCode == "Object not found" )
                {
                    return (null, true, null);
                }

                var signed = ( string ) ( answer.Body as JObject )?["signedURL"];
                if ( signed?.StartsWith( path + "?" ) != true )
                {
                    return (null, false, answer.Failure ?? "Storage answered a file's link with something that is not one");
                }

                return (Url( "/storage/v1" + signed ), false, null);
            }

            /// <summary>
            /// The answer of a read of one case or an act on it, which are the same shape.
            /// </summary>
            private static ModerationCaseRead ReadCaseAnswer( (JToken Body, string Failure, string RefusalCode, string RefusalDetail) answer )
            {
                if ( answer.Failure != null )
                {
                    return new ModerationCaseRead { Failure = answer.Failure, RefusalCode = answer.RefusalCode };
                }

                var body = answer.Body as JObject;
                if ( body == null || !body.ContainsKey( "case" ) )
                {
                    return new ModerationCaseRead { Failure = "the chat platform answered a case with something that is not one" };
                }

                // No case is an answer, not a failure: the church has none by that id.
                if ( body["case"].Type == JTokenType.Null )
                {
                    return new ModerationCaseRead();
                }

                var moderationCase = ReadCase( body["case"] as JObject );
                if ( moderationCase == null )
                {
                    return new ModerationCaseRead { Failure = "the chat platform answered a case with something that is not one" };
                }

                // The detail's reports carry their notes and snapshots, so they replace the list's.
                moderationCase.Reports = ReadReports( body["reports"] );
                moderationCase.Events = ( body["events"] as JArray ?? new JArray() )
                    .OfType<JObject>()
                    .Select( row => new ModerationCaseEvent
                    {
                        Action = ( string ) row["action"],
                        ByAlias = ReadGuid( row["by_alias"] ),
                        At = ReadTime( row["at"] ) ?? DateTimeOffset.MinValue,
                        Snapshot = row["snapshot"] as JArray
                    } )
                    .Where( e => e.Action.IsNotNullOrWhiteSpace() )
                    .ToList();

                return new ModerationCaseRead { Case = moderationCase };
            }

            /// <summary>
            /// One case as the platform writes it, or null where it is not a whole case.
            /// </summary>
            internal static ModerationCase ReadCase( JObject row )
            {
                var id = row?["id"]?.Type == JTokenType.Integer ? ( long? ) row["id"] : null;
                var channelId = ReadGuid( row?["channel_id"] );
                var subjectAlias = ReadGuid( row?["subject_alias"] );
                var openedAt = ReadTime( row?["opened_at"] );
                var subjectKind = ( string ) row?["subject_kind"];

                if ( !id.HasValue || !channelId.HasValue || !subjectAlias.HasValue || !openedAt.HasValue || subjectKind.IsNullOrWhiteSpace() )
                {
                    return null;
                }

                return new ModerationCase
                {
                    Id = id.Value,
                    SubjectKind = subjectKind,
                    MessageId = row["message_id"]?.Type == JTokenType.Integer ? ( long? ) row["message_id"] : null,
                    ChannelId = channelId.Value,
                    SubjectAlias = subjectAlias.Value,
                    Status = ( string ) row["status"],

                    // A case from before moderators could open one came from a report.
                    Source = ( string ) row["source"] ?? "report",
                    OpenedAt = openedAt.Value,
                    ResolvedAt = ReadTime( row["resolved_at"] ),
                    ResolvedBy = ReadGuid( row["resolved_by"] ),
                    Snapshot = row["snapshot"] as JArray,
                    Reports = ReadReports( row["reports"] ),

                    // Every person whose words the message holds: its author, and for a bot's post
                    // everyone who posted or edited it as the bot. Missing from an older platform,
                    // which leaves the author alone to the snapshots.
                    Writers = ( row["writers"] as JArray ?? new JArray() )
                        .Select( ReadGuid )
                        .Where( alias => alias.HasValue )
                        .Select( alias => alias.Value )
                        .ToList(),

                    // Who really posted a bot's post, which the platform tells Rock's case reads alone.
                    BotPost = row["bot_post"] is JObject botPost
                        ? new ModerationBotPost
                        {
                            ActorAlias = ReadGuid( botPost["actor_alias"] ),
                            WorkflowTypeId = botPost["workflow_type_id"]?.Type == JTokenType.Integer ? ( int? ) botPost["workflow_type_id"] : null
                        }
                        : null
                };
            }

            /// <summary>
            /// A case's reports, first first, without any row that names no reporter.
            /// </summary>
            private static List<ModerationReport> ReadReports( JToken reports )
            {
                return ( reports as JArray ?? new JArray() )
                    .OfType<JObject>()
                    .Select( row => new ModerationReport
                    {
                        Reporter = ReadGuid( row["reporter"] ) ?? Guid.Empty,
                        Reason = ( string ) row["reason"],
                        Note = ( string ) row["note"],
                        Snapshot = row["snapshot"] as JArray,
                        CreatedAt = ReadTime( row["created_at"] ) ?? DateTimeOffset.MinValue
                    } )
                    .Where( r => r.Reporter != Guid.Empty )
                    .ToList();
            }
        }

        #endregion The calls

        #region The helper's reads

        /// <summary>
        /// Lists the church's moderation cases.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="query">The status and window.</param>
        /// <param name="cancellationToken">Ends the list when its time is up.</param>
        /// <returns>The cases, or why there are none.</returns>
        internal static Task<ModerationCases> ReadCasesAsync( Configuration.ChatPlatformConfiguration configuration, CasesQuery query, CancellationToken cancellationToken )
        {
            return TransportFor( configuration ).ReadCasesAsync( query, cancellationToken );
        }

        /// <summary>
        /// Reads one moderation case with its reports and history.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="caseId">The case.</param>
        /// <param name="cancellationToken">Ends the call when its time is up.</param>
        /// <returns>The case, no case, or why the read failed.</returns>
        internal static Task<ModerationCaseRead> ReadCaseAsync( Configuration.ChatPlatformConfiguration configuration, long caseId, CancellationToken cancellationToken )
        {
            return TransportFor( configuration ).ReadCaseAsync( caseId, cancellationToken );
        }

        /// <summary>
        /// Acts on one moderation case as the person named.
        /// </summary>
        /// <param name="configuration">The church's chat settings.</param>
        /// <param name="caseId">The case.</param>
        /// <param name="action">remove, restore, dismiss or reopen.</param>
        /// <param name="moderatorAlias">The acting person's primary alias.</param>
        /// <param name="cancellationToken">Ends the call when its time is up.</param>
        /// <returns>The case after the act, the refusal, or why the call failed.</returns>
        internal static Task<ModerationCaseRead> ActOnCaseAsync( Configuration.ChatPlatformConfiguration configuration, long caseId, string action, Guid moderatorAlias, CancellationToken cancellationToken )
        {
            return TransportFor( configuration ).ActOnCaseAsync( caseId, action, moderatorAlias, cancellationToken );
        }

        /// <summary>
        /// A report's reason in the words the report dialog shows it in. The reasons themselves are
        /// the platform's list; one this Rock has no words for is shown as the platform names it,
        /// so a moderator still sees why.
        /// </summary>
        /// <param name="reason">The reason as the platform sends it.</param>
        /// <returns>The reason's words.</returns>
        internal static string ReportReasonLabel( string reason )
        {
            switch ( reason )
            {
                case "harassment":
                    return "Harassment or bullying";

                case "inappropriate":
                    return "Inappropriate content";

                case "spam":
                    return "Spam";

                case "at_risk":
                    return "Someone may be at risk";

                case "other":
                    return "Something else";

                default:
                    return reason ?? string.Empty;
            }
        }

        #endregion The helper's reads

        #region Types

        /// <summary>
        /// What a list of cases asks for. Each filter is open where it is null.
        /// </summary>
        internal sealed class CasesQuery
        {
            /// <summary>
            /// open, dismissed or actioned, or null for every status.
            /// </summary>
            public string Status { get; set; }

            /// <summary>
            /// The earliest opening listed, or null for no earliest.
            /// </summary>
            public DateTimeOffset? From { get; set; }

            /// <summary>
            /// The instant the list ends before, or null for no end.
            /// </summary>
            public DateTimeOffset? To { get; set; }
        }

        /// <summary>
        /// Who posted a chat bot's post: the person, or for a workflow its type.
        /// </summary>
        internal sealed class ModerationBotPost
        {
            /// <summary>
            /// The person who posted it as the bot, or null for a workflow or an import.
            /// </summary>
            public Guid? ActorAlias { get; set; }

            /// <summary>
            /// The type of the workflow that posted it, or null.
            /// </summary>
            public int? WorkflowTypeId { get; set; }
        }

        /// <summary>
        /// One moderation case, in the platform's ids: the names are Rock's to give.
        /// </summary>
        internal sealed class ModerationCase
        {
            /// <summary>
            /// The case's id, unique in the church.
            /// </summary>
            public long Id { get; set; }

            /// <summary>
            /// message or person.
            /// </summary>
            public string SubjectKind { get; set; }

            /// <summary>
            /// The message a message case is about; null for a person.
            /// </summary>
            public long? MessageId { get; set; }

            /// <summary>
            /// The room, which is a chat group's Guid: the message's, or where a person was reported from.
            /// </summary>
            public Guid ChannelId { get; set; }

            /// <summary>
            /// Whom the case is about, a message's author included, as their primary alias when it opened.
            /// </summary>
            public Guid SubjectAlias { get; set; }

            /// <summary>
            /// open, dismissed or actioned.
            /// </summary>
            public string Status { get; set; }

            /// <summary>
            /// report, or moderator for a case a moderator's own removal opened.
            /// </summary>
            public string Source { get; set; }

            /// <summary>
            /// When the case opened.
            /// </summary>
            public DateTimeOffset OpenedAt { get; set; }

            /// <summary>
            /// When a moderator closed it, or null.
            /// </summary>
            public DateTimeOffset? ResolvedAt { get; set; }

            /// <summary>
            /// Who closed it, as their alias, or null.
            /// </summary>
            public Guid? ResolvedBy { get; set; }

            /// <summary>
            /// What the first removal kept of the message and those before it, in the chat's feed
            /// shape, newest first; null where nothing was removed.
            /// </summary>
            public JArray Snapshot { get; set; }

            /// <summary>
            /// The reports, first first; a list carries their reporters and reasons only.
            /// </summary>
            public List<ModerationReport> Reports { get; set; } = new List<ModerationReport>();

            /// <summary>
            /// What moderators did, oldest first; read with one case only.
            /// </summary>
            public List<ModerationCaseEvent> Events { get; set; } = new List<ModerationCaseEvent>();

            /// <summary>
            /// For a message, everyone whose words it holds, as the aliases they wrote under: its
            /// author, and for a bot's post every person who posted or edited it as the bot. The
            /// platform alone knows who wrote as a bot, and says so only to Rock's case reads.
            /// </summary>
            public List<Guid> Writers { get; set; } = new List<Guid>();

            /// <summary>
            /// For a message posted as a chat bot, who posted it; null for anything else.
            /// </summary>
            public ModerationBotPost BotPost { get; set; }

            /// <summary>
            /// Whether the case is about the person holding these aliases: they are its subject, or
            /// they wrote the message, under their own name or as a bot. Nobody moderates a case
            /// about themselves, so the case list, the case page, every act on a case and the alert
            /// email all ask this one rule.
            /// </summary>
            /// <param name="aliases">Every alias of the person asking.</param>
            /// <returns>True where the case is about them.</returns>
            public bool IsAbout( ICollection<Guid> aliases )
            {
                if ( aliases.Contains( SubjectAlias ) || Writers.Any( aliases.Contains ) )
                {
                    return true;
                }

                if ( SubjectKind != "message" || !MessageId.HasValue )
                {
                    return false;
                }

                // The message's own row in any snapshot names its author under the alias they wrote
                // it with, which a merge may since have made someone's second alias.
                var snapshots = new[] { Snapshot }.Concat( Reports.Select( r => r.Snapshot ) );

                return snapshots
                    .Where( s => s != null )
                    .SelectMany( s => s.OfType<JObject>() )
                    .Where( row => row["id"]?.Type == JTokenType.Integer && ( long ) row["id"] == MessageId.Value )
                    .Select( row => Guid.TryParse( ( string ) row["person_alias_guid"], out var author ) ? author : Guid.Empty )
                    .Any( aliases.Contains );
            }

            /// <summary>
            /// For a message posted as a chat bot, who wrote it, as the case page tells a moderator:
            /// the case page is opened only by those who moderate chat, the one place the hidden
            /// poster is told. It names the poster, then everyone else whose words the message holds,
            /// from the case's writers, so a moderator never blames the poster for words another
            /// holder of Post put there, whatever was edited after the report.
            /// </summary>
            /// <param name="person">Each alias's person: a key the same for every alias of one person, and their name.</param>
            /// <param name="workflowTypeName">A workflow type's name, or null for one Rock no longer has.</param>
            /// <returns>The sentence, or null for anything but a bot's post, or where the record names nobody.</returns>
            public string BotPostedBy( Func<Guid, (string Key, string Name)> person, Func<int, string> workflowTypeName )
            {
                if ( BotPost == null )
                {
                    return null;
                }

                var bot = person( SubjectAlias );
                string poster;
                string posterKey = null;

                if ( BotPost.WorkflowTypeId.HasValue )
                {
                    var workflowType = workflowTypeName( BotPost.WorkflowTypeId.Value );
                    poster = workflowType != null ? $"the {workflowType} workflow" : "a workflow";
                }
                else if ( BotPost.ActorAlias.HasValue )
                {
                    var actor = person( BotPost.ActorAlias.Value );
                    poster = actor.Name;
                    posterKey = actor.Key;
                }
                else
                {
                    return null;
                }

                // The writers hold the bot itself, as the message's author, and the poster under
                // their alias now; a merge can leave the record naming them by an older one, so each
                // person is told apart by who they are, not by the alias they wrote under.
                var others = Writers
                    .Select( person )
                    .Where( p => p.Key != bot.Key && p.Key != posterKey )
                    .GroupBy( p => p.Key )
                    .Select( g => g.First().Name )
                    .OrderBy( name => name )
                    .ToList();

                var postedBy = $"Posted by {poster} as {bot.Name}";

                return others.Any() ? $"{postedBy}; also written by {others.AsDelimited( ", ", " and " )}" : postedBy;
            }
        }

        /// <summary>
        /// One person's report under a case.
        /// </summary>
        internal sealed class ModerationReport
        {
            /// <summary>
            /// The reporter's primary alias when they reported.
            /// </summary>
            public Guid Reporter { get; set; }

            /// <summary>
            /// harassment, inappropriate, spam, at_risk or other.
            /// </summary>
            public string Reason { get; set; }

            /// <summary>
            /// The reporter's own words, or null.
            /// </summary>
            public string Note { get; set; }

            /// <summary>
            /// For a message, what the reporter saw, in the chat's feed shape, newest first; null for a person.
            /// </summary>
            public JArray Snapshot { get; set; }

            /// <summary>
            /// When they reported.
            /// </summary>
            public DateTimeOffset CreatedAt { get; set; }
        }

        /// <summary>
        /// One thing a moderator did to a case.
        /// </summary>
        internal sealed class ModerationCaseEvent
        {
            /// <summary>
            /// removed, restored, dismissed or reopened.
            /// </summary>
            public string Action { get; set; }

            /// <summary>
            /// Who did it, as their alias, or null.
            /// </summary>
            public Guid? ByAlias { get; set; }

            /// <summary>
            /// When.
            /// </summary>
            public DateTimeOffset At { get; set; }

            /// <summary>
            /// What a removal hid of the message and those before it, in the chat's feed shape,
            /// newest first; null for any other act, and from an older platform.
            /// </summary>
            public JArray Snapshot { get; set; }
        }

        /// <summary>
        /// What a list of cases returned: every case it asked for, or why there are none.
        /// </summary>
        internal sealed class ModerationCases
        {
            /// <summary>
            /// The cases, newest opened first; null where the list failed.
            /// </summary>
            public List<ModerationCase> Cases { get; set; }

            /// <summary>
            /// Why the list failed, or null where it did not.
            /// </summary>
            public string Failure { get; set; }
        }

        /// <summary>
        /// What a read of one case or an act on it returned.
        /// </summary>
        internal sealed class ModerationCaseRead
        {
            /// <summary>
            /// The case, or null where the church has none by that id or the call failed.
            /// </summary>
            public ModerationCase Case { get; set; }

            /// <summary>
            /// Why the call failed, or null where it did not.
            /// </summary>
            public string Failure { get; set; }

            /// <summary>
            /// The code the platform refused with, such as rpc.not_removable, or null.
            /// </summary>
            public string RefusalCode { get; set; }
        }

        #endregion Types
    }
}
