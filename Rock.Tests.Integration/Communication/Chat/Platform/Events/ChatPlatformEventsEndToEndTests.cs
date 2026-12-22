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
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;
using Moq.Protected;

using Newtonsoft.Json.Linq;

using Rock.Communication;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Events;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Communication.Transport;
using Rock.Data;
using Rock.Lava;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Integration.TestFramework.Lava;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Events
{
    /// <summary>
    /// The missed chat email made for real: the platform's sweep decides, Rock claims, renders the
    /// seeded template through Lava and the email transport, and acknowledges.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The unit tests stop at the merge fields, since the template's header and footer read
    ///         global attributes from the database, and at a stand-in platform. These render the
    ///         real template and, where a platform is named, make the real claim and acknowledgement.
    ///     </para>
    ///     <para>
    ///         The round trip runs only against a local platform stack, as
    ///         <see cref="LocalChatPlatform"/> describes, since it moves the platform's clock and runs
    ///         its sweep by hand. Every rendered email is written to the test's output, so its
    ///         pictures can be taken from the run.
    ///     </para>
    /// </remarks>
    [TestClass]
    public class ChatPlatformEventsEndToEndTests : DatabaseTestsBase
    {
        private const string ChatPageUrl = "https://church.example.org/chat";

        private const string OrganizationEmail = "info@church.example.org";

        // Lava a member might paste or put in a name: an output tag, commands, a shortcode and a raw block.
        private const string PastedLava = "{{ 'Lava ran' | Upcase }} {% execute %}return \"ran\";{% endexecute %} {% sql %}SELECT 1{% endsql %} {[ panel ]}{[ endpanel ]} {% raw %}x{% endraw %}";

        /*
            12/8/26 - CLAUDE

            The test's output, where each rendered email is written, is the base class's TestContext.
            A property of the same name here hid it, so the test framework set this one and left the
            base's null, and the base's per-test start, which reads the running test's name from it,
            failed before every test in this class whenever the database harness was on.

            Reason: One TestContext, the one the base class reads.
        */

        [ClassInitialize]
        public static void ClassInitialize( TestContext context )
        {
            // A run of one class may start with no Lava engine, and the template would then render
            // to nothing; the engine is the one Rock runs.
            if ( LavaService.GetCurrentEngine() == null )
            {
                LavaService.SetCurrentEngine( LavaIntegrationEngineFactory.CreateFluidEngine( shouldRegisterDynamicShortcodes: false ) );
            }
        }

        #region The round trip

        [TestMethod]
        [TestCategory( "ChatPlatformEndToEnd" )]
        public void AMissedDirectMessageIsClaimedEmailedAndAcknowledged()
        {
            var platform = LocalChatPlatform.FromEnvironment();

            using ( var fixture = new ChatSyncProjectionFixture() )
            using ( ChatPlatformSyncHelper.OverrideImmediateSync( new HttpClientHandler() ) )
            {
                var configuration = platform.ProvisionChurch();
                var tenantId = configuration.TenantId.Value;
                fixture.StoreConfiguration( configuration );
                fixture.EnsureChatPeopleGroup();
                var lobby = fixture.AddChannel( fixture.SharedGroupTypeId, "Lobby" );

                var ted = AddPerson( fixture, lobby, "Ted", "Decker", "ted.decker@example.org" );
                var cindy = AddPerson( fixture, lobby, "Cindy", "Decker", "cindy.decker@example.org" );

                // The sweep's cursor is put just below the message, so this run reads this message
                // alone whatever else the stack holds.
                platform.RunSql( @"delete from private.chat_missed_marks;
insert into private.chat_missed_marks (taken_at, max_id)
values (now() - interval '7 minutes', (select coalesce(max(id), 0) from public.messages));" );

                const string body = "Are you coming tonight?";
                var posted = ChatDoorHelper.SendWorkflowDirectMessage( ted, cindy, body, configuration );
                Assert.AreEqual( "ok", posted.Code, posted.Message );
                var messageId = posted.MessageId.Value;

                // Five minutes pass with Cindy away: no input mark, and the message unread.
                var moved = platform.RunSql( $@"update public.messages set created_at = now() - interval '6 minutes' where id = {messageId};
insert into private.chat_missed_marks (taken_at, max_id) values (now() - interval '6 minutes', {messageId});
select private.chat_missed_sweep() as result, (select channel_id from public.messages where id = {messageId}) as channel;" );
                var channel = ( Guid ) moved[0]["channel"];
                Assert.AreEqual( 1, CountEvents( platform, tenantId ), "the sweep left one event for this church: " + moved[0]["result"] );

                var sent = new List<RockEmailMessage>();
                var report = RunJob( configuration, sent );

                Assert.IsFalse( report.IsFailure, report.Describe() );
                Assert.AreEqual( 1, report.Claimed, report.Describe() );
                Assert.AreEqual( 1, report.Sent, report.Describe() );
                Assert.AreEqual( 1, sent.Count, "one email went through the transport" );

                var email = sent[0];
                TestContext.WriteLine( "EMAIL dm-live" + Environment.NewLine + email.Subject + Environment.NewLine + email.Message + Environment.NewLine + "END EMAIL" );

                Assert.AreEqual( "cindy.decker@example.org", email.GetRecipients().Single().To, "to the person who missed it" );
                Assert.AreEqual( "Ted Decker sent you a message", email.Subject );
                Assert.IsTrue( email.Message.Contains( $"{ChatPageUrl}?ChannelGuid={channel}&amp;Message={messageId}" ), "its button opens the message" );
                Assert.IsTrue( email.Message.Contains( $"{ChatPageUrl}?ChatSettings=notifications" ), "its foot opens Chat settings at Notifications" );
                Assert.IsFalse( email.Message.Contains( body ), "the message's text is not in the email" );
                Assert.IsFalse( email.CCEmails?.Any() == true || email.BCCEmails?.Any() == true, "no copies" );

                Assert.AreEqual( 0, CountEvents( platform, tenantId ), "the acknowledgement emptied the church's outbox" );
                Assert.AreEqual( 0, RunJob( configuration, sent ).Claimed, "a second run claims nothing" );
                Assert.AreEqual( 1, sent.Count );
            }
        }

        [TestMethod]
        [TestCategory( "ChatPlatformEndToEnd" )]
        public void WithTheChurchsEmailsOffTheJobEmptiesTheOutboxUnsentAndBackOnSendsNothingStale()
        {
            var platform = LocalChatPlatform.FromEnvironment();

            using ( var fixture = new ChatSyncProjectionFixture() )
            using ( ChatPlatformSyncHelper.OverrideImmediateSync( new HttpClientHandler() ) )
            {
                // The church has a chat page and Rock a public address, so only its switch decides.
                var configuration = platform.ProvisionChurch();
                var tenantId = configuration.TenantId.Value;
                configuration.ChatPageGuid = Rock.SystemGuid.Page.EXTERNAL_HOMEPAGE.AsGuid();
                configuration.IsMissedEmailEnabled = false;
                fixture.StoreConfiguration( configuration );
                fixture.EnsureChatPeopleGroup();
                var lobby = fixture.AddChannel( fixture.SharedGroupTypeId, "Lobby" );

                var ted = AddPerson( fixture, lobby, "Ted", "Decker", "ted.decker@example.org" );
                var cindy = AddPerson( fixture, lobby, "Cindy", "Decker", "cindy.decker@example.org" );

                Assert.IsFalse( ChatPlatformEventHelper.IsMissedEmailOn( ChatPlatformConfigurationService.Read() ), "the stored switch is off" );

                // While the church's switch is off the platform still decides and queues: it never
                // sees Rock's switch, only Spark's.
                var whileOff = MissDirectMessage( platform, ted, cindy, "Sent while emails are off", configuration );
                Assert.AreEqual( 1, CountEvents( platform, tenantId ), "the sweep queued one event while the church's emails were off" );

                var sent = new List<RockEmailMessage>();
                var off = RunJob( configuration, sent, isSwitchStored: true );

                Assert.IsFalse( off.IsFailure, off.Describe() );
                Assert.IsTrue( off.WereEmailsOff, off.Describe() );
                Assert.AreEqual( 1, off.Claimed, off.Describe() );
                Assert.AreEqual( 1, off.Dropped, off.Describe() );
                Assert.AreEqual( 0, off.Sent, off.Describe() );
                Assert.AreEqual( 0, sent.Count, "no email went through the transport" );
                Assert.AreEqual( 0, CountEvents( platform, tenantId ), "the run emptied the church's outbox" );

                // Back on: nothing that waited while off is sent.
                configuration.IsMissedEmailEnabled = true;
                ChatPlatformConfigurationService.SaveChurchSettings( configuration, ChatPlatformConfigurationService.ChurchSettings.Keys );
                Assert.IsTrue( ChatPlatformEventHelper.IsMissedEmailOn( ChatPlatformConfigurationService.Read() ), "the stored switch is on" );

                var backOn = RunJob( configuration, sent, isSwitchStored: true );
                Assert.IsFalse( backOn.IsFailure, backOn.Describe() );
                Assert.AreEqual( 0, backOn.Claimed, "nothing stale was left to claim" );
                Assert.AreEqual( 0, sent.Count, "no stale email" );

                // The dropped event still started Cindy's gap between emails; fifteen minutes pass,
                // and the next message she misses is emailed, naming only itself.
                platform.RunSql( $"update private.chat_missed_mailed set mailed_at = now() - interval '16 minutes' where tenant_id = '{tenantId}';" );
                var afterOn = MissDirectMessage( platform, ted, cindy, "Sent after emails are back on", configuration );

                var fresh = RunJob( configuration, sent, isSwitchStored: true );
                Assert.IsFalse( fresh.IsFailure, fresh.Describe() );
                Assert.AreEqual( 1, fresh.Sent, fresh.Describe() );
                Assert.AreEqual( 1, sent.Count, "one email, for the message missed after the switch came back on" );

                var email = sent[0];
                Assert.AreEqual( "Ted Decker sent you a message", email.Subject, "one message, not the dropped one with it" );
                Assert.IsTrue( email.Message.Contains( $"Message={afterOn}" ), "its button opens the message missed after on" );
                Assert.IsFalse( email.Message.Contains( $"Message={whileOff}" ), "the dropped message is not linked" );
                Assert.AreEqual( 0, CountEvents( platform, tenantId ) );
            }
        }

        #endregion The round trip

        #region The template

        [TestMethod]
        public void EachCaseOfTheEmailRendersThroughTheTemplate()
        {
            var people = new Dictionary<string, Guid>();
            var names = new Dictionary<Guid, ChatPlatformEventHelper.ChatName>();
            foreach ( var (nick, last) in new[] { ("Ted", "Decker"), ("Ann", "Marble"), ("Pete", "Foster"), ("Ben", "Jones") } )
            {
                var guid = Guid.NewGuid();
                people[nick] = guid;
                names[guid] = new ChatPlatformEventHelper.ChatName { NickName = nick, LastName = last };
            }

            var leaders = Guid.NewGuid();
            var worship = Guid.NewGuid();
            var named = Guid.NewGuid();
            var channelNames = new Dictionary<Guid, string> { [leaders] = "Small Group Leaders", [worship] = "Worship Team", [named] = "Sunday Setup" };
            var at = new DateTimeOffset( 2026, 11, 28, 15, 42, 0, TimeSpan.Zero );

            JObject Row( string kind, Guid channel, long first, long? root, int messages, int mentions, string[] senders, string[] title, int others, int minutesAgo ) => new JObject
            {
                ["channel"] = channel.ToString(),
                ["kind"] = kind,
                ["first"] = first,
                ["root"] = root.HasValue ? ( JToken ) root.Value : JValue.CreateNull(),
                ["messages"] = messages,
                ["mentions"] = mentions,
                ["senders"] = new JArray( senders.Select( s => people[s].ToString() ) ),
                ["title_people"] = new JArray( title.Select( s => people[s].ToString() ) ),
                ["others"] = others,
                ["last_at"] = at.AddMinutes( -minutesAgo ).ToString( "o" )
            };

            var ted = Guid.NewGuid();
            var group = Guid.NewGuid();
            var cases = new Dictionary<string, JObject>
            {
                ["dm"] = Payload( 0, Row( "pair", ted, 48211, null, 3, 0, new[] { "Ted" }, new[] { "Ted" }, 0, 0 ) ),
                ["group"] = Payload( 0, Row( "group", group, 48190, null, 5, 0, new[] { "Ted", "Ann" }, new[] { "Ted", "Ann", "Pete", "Ben" }, 2, 2 ) ),
                ["group-named"] = Payload( 0, Row( "group", named, 48190, null, 5, 0, new[] { "Ted", "Ann" }, new[] { "Ted", "Ann", "Pete", "Ben" }, 2, 2 ) ),
                ["mention"] = Payload( 0, Row( "channel", leaders, 48211, null, 1, 1, new[] { "Ted" }, new string[0], 0, 0 ) ),
                ["thread"] = Payload( 0, Row( "channel", leaders, 48211, 48100, 1, 1, new[] { "Ted" }, new string[0], 0, 0 ) ),
                ["many"] = Payload( 2,
                    Row( "pair", ted, 48211, null, 3, 0, new[] { "Ted" }, new[] { "Ted" }, 0, 0 ),
                    Row( "channel", leaders, 48160, null, 1, 1, new[] { "Ann" }, new string[0], 0, 11 ),
                    Row( "group", group, 48102, null, 2, 0, new[] { "Pete" }, new[] { "Pete", "Ben" }, 0, 22 ),
                    Row( "pair", Guid.NewGuid(), 48033, null, 1, 0, new[] { "Ann" }, new[] { "Ann" }, 0, 37 ),
                    Row( "channel", worship, 47990, 47900, 1, 1, new[] { "Pete" }, new string[0], 0, 44 ) )
            };

            using ( var rockContext = new RockContext() )
            {
                var template = new SystemCommunicationService( rockContext ).Get( Rock.SystemGuid.SystemCommunication.CHAT_MISSED_MESSAGES.AsGuid() );
                Assert.IsNotNull( template, "the template is seeded" );
                var recipient = new Person { NickName = "Cindy", FirstName = "Cindy", LastName = "Decker", Email = "cindy.decker@example.org", IsEmailActive = true };

                foreach ( var entry in cases )
                {
                    var payload = ChatPlatformEventHelper.ReadMissedPayload( entry.Value );
                    var composed = ChatPlatformEventHelper.ComposeMissedEmail( payload, names, channelNames, ChatPageUrl, TimeZoneInfo.Utc, at );

                    var created = CommunicationHelper.CreateEmailMessage( recipient, new Dictionary<string, object> { ["MissedChat"] = composed.ToMergeFields() }, template, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance );
                    var message = ( RockEmailMessage ) created.Message;
                    ChatPlatformEventHelper.PrepareMissedMessage( message, template, OrganizationEmail, new[] { "church.example.org" } );

                    var sent = new List<RockEmailMessage>();
                    Assert.IsTrue( Transport( sent ).Send( message, 0, new Dictionary<string, string>(), out var errors ), string.Join( "; ", errors ) );
                    var email = sent.Single();
                    TestContext.WriteLine( "EMAIL " + entry.Key + Environment.NewLine + email.Subject + Environment.NewLine + email.Message + Environment.NewLine + "END EMAIL" );

                    Assert.AreEqual( composed.Subject, email.Subject, entry.Key );
                    Assert.IsFalse( email.Message.Contains( "{{" ) || email.Message.Contains( "{%" ) || email.Message.Contains( "Liquid error" ) || email.Message.Contains( "Lava Error" ),
                        "every merge field and tag rendered: " + entry.Key );
                    Assert.IsTrue( email.Message.Contains( System.Net.WebUtility.HtmlEncode( composed.Heading ) ), entry.Key );
                    foreach ( var row in composed.Conversations )
                    {
                        Assert.IsTrue( email.Message.Contains( System.Net.WebUtility.HtmlEncode( row.Title ) ), "the row's title: " + row.Title );
                        Assert.IsTrue( email.Message.Contains( row.Link.Replace( "&", "&amp;" ) ), "the row's button: " + row.Link );
                    }

                    Assert.AreEqual( composed.Conversations.Count, CountOf( email.Message, ">Open</span></a>" ), "one button a row: " + entry.Key );
                    Assert.AreEqual( composed.MoreCount > 0, composed.More.IsNotNullOrWhiteSpace() && email.Message.Contains( System.Net.WebUtility.HtmlEncode( composed.More ) ), "the count of the rest: " + entry.Key );
                    Assert.AreEqual( composed.MoreCount > 0, Regex.IsMatch( email.Message, "<a href=\"" + Regex.Escape( ChatPageUrl ) + "\"[^>]*><span[^>]*>Open chat to see them\\.</span></a>" ), "the rest open chat: " + entry.Key );
                    Assert.IsTrue( email.Message.Contains( ChatPageUrl + "?ChatSettings=notifications" ), "the settings link: " + entry.Key );
                }
            }
        }

        /// <summary>
        /// Where the church does not send from its organization's domain, the email names no
        /// no-reply sender, and Rock's transport sends it from the organization's own address with
        /// no Reply-To, so no mailbox anyone else holds is named.
        /// </summary>
        [TestMethod]
        public void AnEmailAtADomainTheChurchDoesNotSendFromGoesOutFromTheOrganizationsAddress()
        {
            var organizationEmail = GlobalAttributesCache.Get().GetValue( "OrganizationEmail" );
            Assert.IsFalse( organizationEmail.IsNullOrWhiteSpace(), "the database names the organization's address" );
            Assert.IsFalse( organizationEmail.EndsWith( "@church.example.org", StringComparison.OrdinalIgnoreCase ), "the organization's address is at a domain the list below leaves out" );

            var ted = Guid.NewGuid();
            var names = new Dictionary<Guid, ChatPlatformEventHelper.ChatName> { [ted] = new ChatPlatformEventHelper.ChatName { NickName = "Ted", LastName = "Decker" } };
            var at = new DateTimeOffset( 2026, 11, 28, 15, 42, 0, TimeSpan.Zero );
            var payload = ChatPlatformEventHelper.ReadMissedPayload( Payload( 0, new JObject
            {
                ["channel"] = Guid.NewGuid().ToString(),
                ["kind"] = "pair",
                ["first"] = 48211,
                ["root"] = JValue.CreateNull(),
                ["messages"] = 1,
                ["mentions"] = 0,
                ["senders"] = new JArray( ted.ToString() ),
                ["title_people"] = new JArray( ted.ToString() ),
                ["others"] = 0,
                ["last_at"] = at.ToString( "o" )
            } ) );
            var composed = ChatPlatformEventHelper.ComposeMissedEmail( payload, names, new Dictionary<Guid, string>(), ChatPageUrl, TimeZoneInfo.Utc, at );

            using ( var rockContext = new RockContext() )
            {
                var template = new SystemCommunicationService( rockContext ).Get( Rock.SystemGuid.SystemCommunication.CHAT_MISSED_MESSAGES.AsGuid() );
                Assert.IsTrue( template.From.IsNullOrWhiteSpace(), "the template names no sender" );
                var recipient = new Person { NickName = "Cindy", FirstName = "Cindy", LastName = "Decker", Email = "cindy.decker@example.org", IsEmailActive = true };

                var created = CommunicationHelper.CreateEmailMessage( recipient, new Dictionary<string, object> { ["MissedChat"] = composed.ToMergeFields() }, template, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance );
                var message = ( RockEmailMessage ) created.Message;
                ChatPlatformEventHelper.PrepareMissedMessage( message, template, organizationEmail, new[] { "church.example.org" } );

                var sent = new List<RockEmailMessage>();
                Assert.IsTrue( Transport( sent ).Send( message, 0, new Dictionary<string, string>(), out var errors ), string.Join( "; ", errors ) );
                var email = sent.Single();

                Assert.AreEqual( organizationEmail, email.FromEmail, "from the organization's own address" );
                Assert.IsTrue( email.ReplyToEmail.IsNullOrWhiteSpace(), "no Reply-To: " + email.ReplyToEmail );
            }
        }

        /// <summary>
        /// Names people choose, a sender's and a group conversation's, reach the email as values the
        /// template writes, so Lava in them is shown as typed and never run, in the subject and the
        /// body alike. Run, its first tag would read "LAVA RAN".
        /// </summary>
        [TestMethod]
        public void LavaInASendersNameOrAConversationsNameIsShownAsTypedAndNeverRun()
        {
            var ted = Guid.NewGuid();
            var ann = Guid.NewGuid();
            var names = new Dictionary<Guid, ChatPlatformEventHelper.ChatName>
            {
                [ted] = new ChatPlatformEventHelper.ChatName { NickName = PastedLava, LastName = "Decker" },
                [ann] = new ChatPlatformEventHelper.ChatName { NickName = "Ann", LastName = "Marble" }
            };
            var pair = Guid.NewGuid();
            var group = Guid.NewGuid();
            var at = new DateTimeOffset( 2026, 11, 28, 15, 42, 0, TimeSpan.Zero );

            JObject Row( string kind, Guid channel, string[] title ) => new JObject
            {
                ["channel"] = channel.ToString(),
                ["kind"] = kind,
                ["first"] = 48211,
                ["root"] = JValue.CreateNull(),
                ["messages"] = 2,
                ["mentions"] = 0,
                ["senders"] = new JArray( ted.ToString() ),
                ["title_people"] = new JArray( title ),
                ["others"] = 0,
                ["last_at"] = at.ToString( "o" )
            };

            var cases = new Dictionary<string, JObject>
            {
                ["a sender's name"] = Payload( 0, Row( "pair", pair, new[] { ted.ToString() } ) ),
                ["a conversation's name"] = Payload( 0, Row( "group", group, new[] { ted.ToString(), ann.ToString() } ) )
            };
            var groupNames = new Dictionary<Guid, string> { [group] = PastedLava };

            using ( var rockContext = new RockContext() )
            {
                var template = new SystemCommunicationService( rockContext ).Get( Rock.SystemGuid.SystemCommunication.CHAT_MISSED_MESSAGES.AsGuid() );
                var recipient = new Person { NickName = "Cindy", FirstName = "Cindy", LastName = "Decker", Email = "cindy.decker@example.org", IsEmailActive = true };

                foreach ( var entry in cases )
                {
                    var composed = ChatPlatformEventHelper.ComposeMissedEmail( ChatPlatformEventHelper.ReadMissedPayload( entry.Value ), names, groupNames, ChatPageUrl, TimeZoneInfo.Utc, at );
                    Assert.IsTrue( composed.Conversations.Single().Title.Contains( PastedLava ), "the row is titled by the name: " + entry.Key );

                    var created = CommunicationHelper.CreateEmailMessage( recipient, new Dictionary<string, object> { ["MissedChat"] = composed.ToMergeFields() }, template, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance );
                    var message = ( RockEmailMessage ) created.Message;
                    ChatPlatformEventHelper.PrepareMissedMessage( message, template, OrganizationEmail, new[] { "church.example.org" } );

                    var sent = new List<RockEmailMessage>();
                    Assert.IsTrue( Transport( sent ).Send( message, 0, new Dictionary<string, string>(), out var errors ), string.Join( "; ", errors ) );
                    var email = sent.Single();

                    Assert.AreEqual( composed.Subject, email.Subject, entry.Key );
                    Assert.IsTrue( email.Message.Contains( System.Net.WebUtility.HtmlEncode( composed.Conversations.Single().Title ) ), "the row's title as typed: " + entry.Key );
                    Assert.IsFalse( email.Subject.Contains( "LAVA RAN" ) || email.Message.Contains( "LAVA RAN" ), "nothing in the name ran: " + entry.Key );
                }
            }
        }

        /// <summary>
        /// A channel's name, written by staff, reaches the report alert as a value its template
        /// escapes, so Lava in it is shown as typed and never run.
        /// </summary>
        [TestMethod]
        public void LavaInAChannelsNameIsShownAsTypedInTheReportAlertAndNeverRun()
        {
            using ( var rockContext = new RockContext() )
            {
                var template = new SystemCommunicationService( rockContext ).Get( Rock.SystemGuid.SystemCommunication.CHAT_CASE_OPENED.AsGuid() );
                Assert.IsNotNull( template, "the template is seeded" );
                var recipient = new Person { NickName = "Cindy", FirstName = "Cindy", LastName = "Decker", Email = "cindy.decker@example.org", IsEmailActive = true };
                var mergeFields = new Dictionary<string, object>
                {
                    ["ChatCase"] = new Dictionary<string, object>
                    {
                        ["IsMessage"] = true,
                        ["Room"] = PastedLava,
                        ["Reasons"] = "Spam",
                        ["Link"] = ChatPageUrl
                    }
                };

                var created = CommunicationHelper.CreateEmailMessage( recipient, mergeFields, template, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance );
                var message = ( RockEmailMessage ) created.Message;
                ChatPlatformEventHelper.PrepareMissedMessage( message, template, OrganizationEmail, new[] { "church.example.org" } );

                var sent = new List<RockEmailMessage>();
                Assert.IsTrue( Transport( sent ).Send( message, 0, new Dictionary<string, string>(), out var errors ), string.Join( "; ", errors ) );
                var email = sent.Single();

                Assert.IsTrue( email.Message.Contains( System.Net.WebUtility.HtmlEncode( PastedLava ) ), "the room as typed" );
                Assert.IsFalse( email.Subject.Contains( "LAVA RAN" ) || email.Message.Contains( "LAVA RAN" ), "nothing in the name ran" );
            }
        }

        /// <summary>
        /// The church's email header styles every cell, heading and link the body draws: under 600
        /// px it stretches every cell under its columns to the whole width, it greys headings, and
        /// it recolours links on hover and once visited with !important. Classic Outlook for
        /// Windows drops an inline !important, so there the sheet's would win any colour fight on
        /// a link. The body therefore leaves link colour to a span the header never names, keeps
        /// its heading's colour plain, which beats the header's plain grey, and pins with
        /// !important only the cell widths, which only the phone rule contests and only clients
        /// that honour an inline !important run.
        /// </summary>
        [TestMethod]
        public void TheTemplatePinsWhatTheChurchsEmailHeaderStyles()
        {
            var body = Rock.Data.Migrations.AddChatPlatformEventsJob.MissedMessagesBody;

            foreach ( System.Text.RegularExpressions.Match declaration in Regex.Matches( body, @"[A-Za-z-]+\s*:[^;""]*!important" ) )
            {
                StringAssert.StartsWith( declaration.Value, "width:", "an !important outside a cell's width, which classic Outlook drops: " + declaration.Value );
            }

            // A class the header names would bring its rules in, such as its button's blue hover.
            foreach ( System.Text.RegularExpressions.Match attribute in Regex.Matches( body, @"\sclass=""([^""]*)""" ) )
            {
                var named = attribute.Groups[1].Value.Split( ' ' ).Intersect( new[] { "button", "columns", "column", "btn", "lead", "wrapper", "container", "row", "body" } );
                Assert.IsFalse( named.Any(), "a class the header styles: " + attribute.Value );
            }

            var cells = Regex.Matches( body, @"<td\b[^>]*>" ).Cast<System.Text.RegularExpressions.Match>().Select( m => m.Value ).ToList();
            Assert.IsTrue( cells.Count >= 4, "the rows' cells were found" );
            foreach ( var cell in cells )
            {
                StringAssert.Matches( cell, new Regex( @"style=""[^""]*width:\s*[^;""]+!important" ), "a cell the header can stretch" );

                // A width attribute is the cell's whole width; its padding would otherwise add to it.
                var attribute = Regex.Match( cell, @"\swidth=""(\d+)""" );
                if ( attribute.Success )
                {
                    StringAssert.Contains( cell, "width:" + attribute.Groups[1].Value + "px !important", "a cell whose two widths differ" );
                }
            }

            StringAssert.Contains( body, @"<td width=""40""", "the face's cell is the face's width, so the gap to the title is its padding alone" );
            StringAssert.Matches( body, new Regex( @"<td[^>]*width:1% !important;white-space:nowrap;" ), "the button's cell is as narrow as its button" );

            foreach ( System.Text.RegularExpressions.Match heading in Regex.Matches( body, @"<h1\b[^>]*>" ) )
            {
                StringAssert.Contains( heading.Value, "color:#0D1117;", "a heading the header greys" );
            }

            // Each link's text and underline belong to a span, so the header's hover, active and
            // visited colours change only the link, which nothing visible reads.
            var links = Regex.Matches( body, @"<a\b([^>]*)>(.*?)</a>", RegexOptions.Singleline ).Cast<System.Text.RegularExpressions.Match>().ToList();
            Assert.IsTrue( links.Count >= 3, "the button, the rest and the settings links were found" );
            foreach ( var link in links )
            {
                StringAssert.Contains( link.Groups[1].Value, "text-decoration:none;", "a link that would draw the header's underline in its own colour: " + link.Value );

                var text = Regex.Match( link.Groups[2].Value, @"^<span style=""([^""]*)"">([^<]+)</span>$" );
                Assert.IsTrue( text.Success, "a link whose text is not one span: " + link.Value );
                StringAssert.Matches( text.Groups[1].Value, new Regex( @"(^|;)color:#[0-9A-Fa-f]{6};" ), "a link text without its own colour: " + link.Value );
            }

            // The settings link is the only way to turn these emails off, and the rest's link sits
            // in the same grey text, where colour alone would not show either is a link.
            foreach ( var label in new[] { "Turn these emails off", "Open chat to see them." } )
            {
                var link = links.Single( l => l.Groups[2].Value.Contains( label ) );
                StringAssert.Matches( link.Groups[2].Value, new Regex( @"^<span style=""[^""]*text-decoration:underline;" ), "an underline on the link's text: " + label );
            }
        }

        #endregion The template

        #region Support

        private static JObject Payload( int more, params JObject[] conversations )
        {
            return new JObject
            {
                ["person"] = Guid.NewGuid().ToString(),
                ["conversations"] = new JArray( conversations ),
                ["more"] = more
            };
        }

        private static int CountOf( string text, string part )
        {
            var count = 0;
            for ( var at = text.IndexOf( part, StringComparison.Ordinal ); at >= 0; at = text.IndexOf( part, at + part.Length, StringComparison.Ordinal ) )
            {
                count++;
            }

            return count;
        }

        /// <summary>
        /// A person in chat through the lobby, with the name and address the email reads.
        /// </summary>
        private static int AddPerson( ChatSyncProjectionFixture fixture, Guid lobby, string nickName, string lastName, string email )
        {
            var personId = fixture.AddPerson( lastName );
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand(
                    "UPDATE [Person] SET [NickName] = @p1, [FirstName] = @p1, [Email] = @p2, [IsEmailActive] = 1, [EmailPreference] = 0, [IsChatOpenDirectMessageAllowed] = 1 WHERE [Id] = @p0",
                    personId, nickName, email );
            }

            fixture.AddMember( lobby, personId );

            return personId;
        }

        /// <summary>
        /// A direct message from one person to another that the platform's sweep finds missed:
        /// sent, then dated six minutes back with the sweep's marks read around it alone, as five
        /// minutes passing with the recipient away.
        /// </summary>
        private static long MissDirectMessage( LocalChatPlatform platform, int from, int to, string body, ChatPlatformConfiguration configuration )
        {
            // The sweep's cursor is put just below the message, so the run reads this message alone
            // whatever else the stack holds.
            platform.RunSql( @"delete from private.chat_missed_marks;
insert into private.chat_missed_marks (taken_at, max_id)
values (now() - interval '7 minutes', (select coalesce(max(id), 0) from public.messages));" );

            var posted = ChatDoorHelper.SendWorkflowDirectMessage( from, to, body, configuration );
            Assert.AreEqual( "ok", posted.Code, posted.Message );
            var messageId = posted.MessageId.Value;

            platform.RunSql( $@"update public.messages set created_at = now() - interval '6 minutes' where id = {messageId};
insert into private.chat_missed_marks (taken_at, max_id) values (now() - interval '6 minutes', {messageId});
select private.chat_missed_sweep();" );

            return messageId;
        }

        private static int CountEvents( LocalChatPlatform platform, Guid tenantId )
        {
            return ( int ) platform.RunSql( $"select count(*)::int as n from private.chat_rock_events where tenant_id = '{tenantId}' and dead_at is null;" )[0]["n"];
        }

        /// <summary>
        /// One run of the job's work against the church's platform, its emails sent through Rock's
        /// email transport with only the last step, the hand-off to a mail server, captured.
        /// </summary>
        /// <param name="isSwitchStored">Whether the run reads the church's stored switch and chat page, as the job does, rather than a fixed chat page.</param>
        private static ChatPlatformEventHelper.RunReport RunJob( ChatPlatformConfiguration configuration, List<RockEmailMessage> sent, bool isSwitchStored = false )
        {
            ChatPlatformEventHelper.ForgetHandledIds();

            using ( var rockContext = new RockContext() )
            {
                var transport = Transport( sent );
                var options = new ChatPlatformEventHelper.DeliveryOptions
                {
                    OrganizationEmail = OrganizationEmail,
                    Send = message => transport.Send( message, 0, new Dictionary<string, string>(), out _ )
                };

                if ( !isSwitchStored )
                {
                    options.ReadChatPageUrl = () => ChatPageUrl;
                }

                return ChatPlatformEventHelper.Run( rockContext, ChatPlatformSyncHelper.TransportFor( configuration ), options );
            }
        }

        /// <summary>
        /// Rock's email transport, which resolves the template's Lava per recipient, with its send
        /// to a mail server replaced by a capture.
        /// </summary>
        private static EmailTransportComponent Transport( List<RockEmailMessage> sent )
        {
            var transport = new Mock<EmailTransportComponent> { CallBase = true };
            transport.Protected()
                .Setup<EmailSendResponse>( "SendEmail", ItExpr.IsAny<RockEmailMessage>() )
                .Returns( ( RockEmailMessage message ) =>
                {
                    sent.Add( message );
                    return new EmailSendResponse { Status = CommunicationRecipientStatus.Delivered, StatusNote = "Captured." };
                } );

            return transport.Object;
        }

        #endregion Support
    }
}
