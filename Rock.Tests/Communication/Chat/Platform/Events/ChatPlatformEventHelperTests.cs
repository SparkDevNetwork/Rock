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
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Events;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Shared.TestFramework;

using ChatName = Rock.Communication.Chat.Platform.Events.ChatPlatformEventHelper.ChatName;
using DeliveryOptions = Rock.Communication.Chat.Platform.Events.ChatPlatformEventHelper.DeliveryOptions;
using PlatformClient = Rock.Communication.Chat.Platform.Sync.ChatPlatformSyncHelper.PlatformClient;

namespace Rock.Tests.Communication.Chat.Platform.Events
{
    /// <summary>
    /// The missed chat email as Rock delivers it from the platform's events: what it says, whom it
    /// reaches, and when an event is acknowledged.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The platform decides who missed what and hands Rock ids and counts. Rock names people and
    /// channels from its own records of the ids the event lists, never from anyone else, so a group
    /// titled by the platform's sidebar rule can never name someone that rule hid.
    /// </para>
    /// <para>
    /// Delivery is at least once. An event is acknowledged only after its email went, or once Rock
    /// knows none can go; one whose acknowledgement was lost comes back and is known by its id.
    /// </para>
    /// </remarks>
    [TestClass]
    public class ChatPlatformEventHelperTests
    {
        #region Fields

        private const string ProjectUrl = "https://example.supabase.co";

        private const string ChatPage = "https://church.example.org/chat";

        private static readonly Guid Cindy = Guid.Parse( "c1c1c1c1-0000-4000-8000-000000000001" );

        private static readonly Guid Ted = Guid.Parse( "7ed00000-0000-4000-8000-000000000002" );

        private static readonly Guid Ann = Guid.Parse( "a0000000-0000-4000-8000-000000000003" );

        private static readonly Guid Pete = Guid.Parse( "9e7e0000-0000-4000-8000-000000000004" );

        private static readonly Guid Ben = Guid.Parse( "be000000-0000-4000-8000-000000000005" );

        // In Rock and in the group, but hidden from its title by the platform's sidebar rule.
        private static readonly Guid Hidden = Guid.Parse( "41dde000-0000-4000-8000-000000000006" );

        private static readonly Guid DirectMessage = Guid.Parse( "d0000000-0000-4000-8000-00000000000d" );

        private static readonly Guid SmallGroupLeaders = Guid.Parse( "5c000000-0000-4000-8000-00000000005c" );

        private const int InactiveRecordStatusValueId = 3;

        private const int CindyPersonId = 1;

        private static readonly TimeZoneInfo Phoenix = TimeZoneInfo.CreateCustomTimeZone( "Phoenix", TimeSpan.FromHours( -7 ), "Phoenix", "Phoenix" );

        // 8:42 AM in Phoenix.
        private const string LastAt = "2026-11-28T15:42:00+00:00";

        // 9:00 AM the same day in Phoenix, when the emails are written.
        private static readonly DateTimeOffset Now = new DateTimeOffset( 2026, 11, 28, 16, 0, 0, TimeSpan.Zero );

        #endregion Fields

        #region Setup

        [TestInitialize]
        public void ForgetHandledIds()
        {
            ChatPlatformEventHelper.ForgetHandledIds();
            _database = ChatPlatformConfigurationService.OverrideDatabaseIdentity( "LIVE-SQL/Rock" );
        }

        [TestCleanup]
        public void ForgetTheDatabase()
        {
            _database.Dispose();
        }

        /// <summary>
        /// The database each call says it comes from, which no test here has.
        /// </summary>
        private IDisposable _database;

        #endregion Setup

        #region What the email says

        [TestMethod]
        public void Pair_OneMessage_NamesTheSenderAndOpensTheMessage()
        {
            var email = Compose( Payload( Pair( messages: 1 ) ) );

            Assert.AreEqual( "Ted Decker sent you a message", email.Subject );
            Assert.AreEqual( "You have unread messages in chat", email.Heading );
            Assert.AreEqual( "Ted Decker wrote to you while you were away.", email.Lead );

            var row = email.Conversations.Single();
            Assert.AreEqual( "Ted Decker", row.Title );
            Assert.AreEqual( "1 new message · 8:42 AM", row.Detail );
            Assert.AreEqual( string.Empty, row.Label );
            Assert.AreEqual( ChatPage + "?ChannelGuid=" + DirectMessage + "&Message=48211", row.Link );
            Assert.AreEqual( "person", row.FaceKind );
            Assert.AreEqual( "TD", row.Faces.Single().Initials );
        }

        [TestMethod]
        public void Pair_SeveralMessages_CountsThem()
        {
            var email = Compose( Payload( Pair( messages: 3 ) ) );

            Assert.AreEqual( "Ted Decker sent you 3 messages", email.Subject );
            Assert.AreEqual( "3 new messages · 8:42 AM", email.Conversations.Single().Detail );
        }

        [TestMethod]
        public void Group_IsTitledByItsListedPeopleAsTheSidebarIs()
        {
            var email = Compose( Payload( Group( titlePeople: new[] { Ted, Ann, Pete, Ben }, others: 0, senders: new[] { Ted, Ann }, messages: 5 ) ) );

            Assert.AreEqual( "New messages in Ted, Ann and 2 others", email.Subject );
            Assert.AreEqual( "Your group conversation has new messages.", email.Lead );

            var row = email.Conversations.Single();
            Assert.AreEqual( "Ted, Ann, Pete and Ben", row.Title );
            Assert.AreEqual( "5 new messages from Ted and Ann · 8:42 AM", row.Detail );
            Assert.AreEqual( "pair", row.FaceKind );
            CollectionAssert.AreEqual( new[] { "T", "A" }, row.Faces.Select( f => f.Initials ).ToArray() );
        }

        [TestMethod]
        public void Group_PastFourPeople_CountsTheRestAsTheSidebarDoes()
        {
            var email = Compose( Payload( Group( titlePeople: new[] { Ted, Ann, Pete, Ben }, others: 2, senders: new[] { Ted }, messages: 1 ) ) );

            Assert.AreEqual( "Ted, Ann, Pete, Ben and 2 more", email.Conversations.Single().Title );
            Assert.AreEqual( "New messages in Ted, Ann and 4 others", email.Subject );
        }

        /// <summary>
        /// A group someone renamed shows its name in the sidebar, so the email names it the same
        /// way, or the person looks for a title chat never shows.
        /// </summary>
        [TestMethod]
        public void Group_Renamed_IsTitledByItsNameAsTheSidebarIs()
        {
            var email = Compose(
                Payload( Group( titlePeople: new[] { Ted, Ann, Pete, Ben }, others: 2, senders: new[] { Ted }, messages: 1 ) ),
                new Dictionary<Guid, string> { [DirectMessage] = "Sunday Setup" } );

            Assert.AreEqual( "Sunday Setup", email.Conversations.Single().Title );
            Assert.AreEqual( "New messages in Sunday Setup", email.Subject );
        }

        /// <summary>
        /// Rock gives every direct message group a placeholder name, which the sidebar treats as no
        /// name at all; so does the email.
        /// </summary>
        [TestMethod]
        [DataRow( "Chat Direct Message" )]
        [DataRow( "  Chat Direct Message " )]
        [DataRow( "   " )]
        [DataRow( "" )]
        public void Group_WithRocksPlaceholderOrNoName_IsTitledByItsPeople( string name )
        {
            var email = Compose(
                Payload( Group( titlePeople: new[] { Ted, Ann, Pete, Ben }, others: 2, senders: new[] { Ted }, messages: 1 ) ),
                new Dictionary<Guid, string> { [DirectMessage] = name } );

            Assert.AreEqual( "Ted, Ann, Pete, Ben and 2 more", email.Conversations.Single().Title );
            Assert.AreEqual( "New messages in Ted, Ann and 4 others", email.Subject );
        }

        /// <summary>
        /// A conversation of two is always titled by the other person, whatever its group is called.
        /// </summary>
        [TestMethod]
        public void Pair_IsTitledByTheOtherPersonWhateverItsGroupIsCalled()
        {
            var email = Compose( Payload( Pair( messages: 1 ) ), new Dictionary<Guid, string> { [DirectMessage] = "Old name" } );

            Assert.AreEqual( "Ted Decker", email.Conversations.Single().Title );
            Assert.AreEqual( "Ted Decker sent you a message", email.Subject );
        }

        [TestMethod]
        public void Mention_NamesTheSenderAndTheChannel()
        {
            var email = Compose( Payload( Channel( root: null ) ) );

            Assert.AreEqual( "Ted Decker mentioned you in Small Group Leaders", email.Subject );
            Assert.AreEqual( "You were mentioned while you were away.", email.Lead );

            var row = email.Conversations.Single();
            Assert.AreEqual( "Small Group Leaders", row.Title );
            Assert.AreEqual( "Mentioned you", row.Label );
            Assert.AreEqual( "Ted Decker · 8:42 AM", row.Detail );
            Assert.AreEqual( "channel", row.FaceKind );
            Assert.AreEqual( ChatPage + "?ChannelGuid=" + SmallGroupLeaders + "&Message=48211", row.Link );
        }

        [TestMethod]
        public void ThreadMention_SaysThreadAndTheLinkOpensTheThread()
        {
            var email = Compose( Payload( Channel( root: 48100 ) ) );

            Assert.AreEqual( "Ted Decker mentioned you in a thread in Small Group Leaders", email.Subject );

            var row = email.Conversations.Single();
            Assert.AreEqual( "Mentioned you in a thread", row.Label );
            Assert.AreEqual( ChatPage + "?ChannelGuid=" + SmallGroupLeaders + "&Message=48211&ThreadRoot=48100", row.Link );
        }

        [TestMethod]
        public void Several_CountsEveryConversationListsNewestFirstAndCountsTheRest()
        {
            var older = Pair( messages: 1 );
            older["last_at"] = "2026-11-28T15:05:00+00:00";

            var email = Compose( Payload( new[] { older, Channel( root: null ) }, more: 5 ) );

            Assert.AreEqual( "You have messages in 7 conversations", email.Subject );
            Assert.AreEqual( "These came in while you were away.", email.Lead );
            CollectionAssert.AreEqual( new[] { "Small Group Leaders", "Ted Decker" }, email.Conversations.Select( r => r.Title ).ToArray() );
            Assert.AreEqual( 5, email.MoreCount );

            // The template links "Open chat to see them." through the chat link, so the count is
            // its own sentence.
            Assert.AreEqual( "And 5 more conversations.", email.More );
        }

        [TestMethod]
        public void TheFootLinksToChatSettingsAtNotifications()
        {
            var email = Compose( Payload( Pair( messages: 1 ) ) );

            Assert.AreEqual( ChatPage + "?ChatSettings=notifications", email.SettingsLink );
            Assert.AreEqual( ChatPage, email.ChatLink );
        }

        [TestMethod]
        public void APageAddressWithItsOwnQuery_KeepsIt()
        {
            var payload = ChatPlatformEventHelper.ReadMissedPayload( Payload( Pair( messages: 1 ) ) );
            var email = ChatPlatformEventHelper.ComposeMissedEmail( payload, Names(), ChannelNames(), "https://church.example.org/page/12?Theme=Dark", Phoenix, Now );

            Assert.AreEqual( "https://church.example.org/page/12?Theme=Dark&ChannelGuid=" + DirectMessage + "&Message=48211", email.Conversations.Single().Link );
            Assert.AreEqual( "https://church.example.org/page/12?Theme=Dark&ChatSettings=notifications", email.SettingsLink );
        }

        /// <summary>
        /// The face in the email is the face in chat: the chat page hashes the shown name to a hue
        /// and draws it at fixed saturations, so the email does the same arithmetic.
        /// </summary>
        [TestMethod]
        public void FacesTakeTheirColourFromTheNameAsChatDoes()
        {
            // The chat page's own function gives these for these names.
            Assert.AreEqual( 172, ChatPlatformEventHelper.AvatarHue( "Ted Decker" ) );
            Assert.AreEqual( 345, ChatPlatformEventHelper.AvatarHue( "Ann Marble" ) );
            Assert.AreEqual( 18, ChatPlatformEventHelper.AvatarHue( "Zoë 😀 Ng" ) );

            var face = Compose( Payload( Pair( messages: 1 ) ) ).Conversations.Single().Faces.Single();
            Assert.AreEqual( "#D4F7F3", face.Background );
            Assert.AreEqual( "#2E7067", face.Color );
        }

        #endregion What the email says

        #region Whom it reaches and what it carries

        [TestMethod]
        public void Run_SendsOneEmailToThePersonWithNoRecordAndNoCopies_AndAcknowledgesIt()
        {
            var eventId = Guid.NewGuid();
            var world = new World();
            world.Template.Cc = "office@church.example.org";
            world.Template.Bcc = "audit@church.example.org";
            world.Platform.ClaimsInTurn( Claim( Event( eventId, Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            var sent = world.Sent.Single();
            Assert.IsFalse( sent.CreateCommunicationRecord, "the email would leave a communication record of who wrote to whom" );
            Assert.IsFalse( sent.CreateCommunicationRecordImmediately );
            Assert.AreEqual( 0, sent.CCEmails.Count, "the template's copy went out" );
            Assert.AreEqual( 0, sent.BCCEmails.Count, "the template's blind copy went out" );
            Assert.AreEqual( "cindy@example.org", sent.GetRecipients().Single().To );

            Assert.AreEqual( 1, report.Sent );
            Assert.IsFalse( report.IsFailure );
            CollectionAssert.AreEqual( new[] { eventId.ToString( "D" ) }, world.Platform.AckedIds() );
        }

        [TestMethod]
        public void Run_CarriesNoMessageTextAndNoPhotoAddress()
        {
            var conversation = Pair( messages: 1 );

            // Text that has no place in an event: if one ever carried it, the email still would not.
            conversation["text"] = "the pastor's private note";
            conversation["photo_url"] = "https://church.example.org/GetImage.ashx?id=7";

            var world = new World();
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( new[] { conversation }, more: 0 ) ) ) );

            world.Run();

            var fields = JsonConvert.SerializeObject( world.Sent.Single().AdditionalMergeFields["MissedChat"] );
            StringAssert.DoesNotMatch( fields, new System.Text.RegularExpressions.Regex( "private note|GetImage|photo", System.Text.RegularExpressions.RegexOptions.IgnoreCase ) );
            StringAssert.Contains( fields, "\"Initials\":\"TD\"" );
        }

        /// <summary>
        /// A group's title comes from the people the platform listed for it alone. Rock knows the
        /// hidden member too, and still never names them.
        /// </summary>
        [TestMethod]
        public void Run_AGroupNeverNamesSomeoneTheEventDidNotList()
        {
            var world = new World();
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Group( titlePeople: new[] { Ted, Ann }, others: 0, senders: new[] { Ted }, messages: 2 ) ) ) ) );

            world.Run();

            var sent = world.Sent.Single();
            var fields = JsonConvert.SerializeObject( sent.AdditionalMergeFields["MissedChat"] );
            StringAssert.DoesNotMatch( fields, new System.Text.RegularExpressions.Regex( "Hidden|Person" ) );
            StringAssert.Contains( fields, "Ted and Ann" );
        }

        [TestMethod]
        [DataRow( 13, 10, 0 )]
        [DataRow( 13, null, 1 )]
        [DataRow( 13, 13, 1 )]
        [DataRow( null, 10, 1 )]
        public void Run_EmailsNobodyKnownToBeUnderTheMinimumAge( int? minimumAge, int? age, int emails )
        {
            var world = new World { MinimumAge = minimumAge };
            world.Cindy.SetBirthDate( age.HasValue ? RockDateTime.Today.AddYears( -age.Value ) : ( DateTime? ) null );
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            Assert.AreEqual( emails, world.Sent.Count );
        }

        [TestMethod]
        [DataRow( AgeClassification.Child, 0 )]
        [DataRow( AgeClassification.Adult, 1 )]
        [DataRow( AgeClassification.Unknown, 1 )]
        public void Run_EmailsNobodyMarkedAsAChildWhoseAgeIsNotKnown( AgeClassification mark, int emails )
        {
            var world = new World { MinimumAge = 13 };
            world.Cindy.SetBirthDate( null );
            world.Cindy.AgeClassification = mark;
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            Assert.AreEqual( emails, world.Sent.Count );
        }

        /// <summary>
        /// Whoever may not see chat's page is not emailed a link to it.
        /// </summary>
        [TestMethod]
        [DataRow( false, 0 )]
        [DataRow( true, 1 )]
        public void Run_EmailsOnlySomeoneWhoMaySeeChatsPage( bool isAllowed, int emails )
        {
            var world = new World { MayOpenChatPage = ( person, rockContext ) => isAllowed };
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            Assert.AreEqual( emails, world.Sent.Count );
        }

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void Run_PendingOrMissingRecordStatus_AllowsEmail( bool pending )
        {
            var world = new World();
            world.Cindy.RecordStatusValueId = pending ? 2 : ( int? ) null;
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            Assert.AreEqual( 1, world.Sent.Count );
        }

        [TestMethod]
        [DataRow( "no email" )]
        [DataRow( "inactive email" )]
        [DataRow( "do not email" )]
        [DataRow( "inactive record" )]
        [DataRow( "deceased" )]
        [DataRow( "not in Rock" )]
        public void Run_APersonWhoCannotBeEmailed_IsAcknowledgedAndNotSent( string why )
        {
            var eventId = Guid.NewGuid();
            var world = new World();
            var cindy = world.Cindy;

            switch ( why )
            {
                case "no email": cindy.Email = null; break;
                case "inactive email": cindy.IsEmailActive = false; break;
                case "do not email": cindy.EmailPreference = EmailPreference.DoNotEmail; break;
                case "inactive record": cindy.RecordStatusValueId = InactiveRecordStatusValueId; break;
                case "deceased": cindy.IsDeceased = true; break;
                case "not in Rock": world.RockContext.Set<PersonAlias>().Remove( world.CindyAlias ); break;
            }

            world.Platform.ClaimsInTurn( Claim( Event( eventId, Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            Assert.AreEqual( 0, world.Sent.Count );
            Assert.AreEqual( 1, report.NotSent );
            Assert.IsFalse( report.IsFailure );
            CollectionAssert.AreEqual( new[] { eventId.ToString( "D" ) }, world.Platform.AckedIds(), "an event no email can come of would be claimed again every lease" );
        }

        [TestMethod]
        public void Run_ATemplateWithNoSender_SendsFromNoReplyAtTheChurchsDomain()
        {
            var world = new World();
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            Assert.AreEqual( "no-reply@church.example.org", world.Sent.Single().FromEmail );
        }

        /// <summary>
        /// A no-reply address is made only at a domain the church sends from, its Safe Sender
        /// Domains. Anywhere else it would name a mailbox at someone else's domain, such as a free
        /// mail provider's, where a reply would land, so the sender is left to Rock's own fallback.
        /// The match is Rock's own, exact but for case, so a listing Rock would not call safe never
        /// makes a sender Rock then swaps for the organization's address behind a Reply-To.
        /// </summary>
        [TestMethod]
        [DataRow( "office@outlook.com", "church.example.org" )]
        [DataRow( "office@church.example.org", "" )]
        [DataRow( "office@mail.church.example.org", "church.example.org" )]
        [DataRow( "office@church.example.org", "mail.church.example.org" )]
        [DataRow( "office@church.example.org", ".church.example.org" )]
        [DataRow( "office@church.example.org", "@church.example.org" )]
        [DataRow( "office@church.example.org", " church.example.org" )]
        [DataRow( "office@church.example.org", "church.example.org " )]
        public void Run_ATemplateWithNoSender_AndADomainTheChurchDoesNotSendFrom_LeavesTheSenderToRock( string organizationEmail, string safeSenderDomains )
        {
            var world = new World { OrganizationEmail = organizationEmail };
            world.SafeSenderDomains.Clear();
            world.SafeSenderDomains.AddRange( safeSenderDomains.Split( new[] { ',' }, StringSplitOptions.RemoveEmptyEntries ) );
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            var from = world.Sent.Single().FromEmail;
            Assert.IsTrue( string.IsNullOrWhiteSpace( from ), "the sender named a domain the church does not send from: " + from );
        }

        [TestMethod]
        public void Run_ATemplateWithNoSender_MatchesTheSafeSenderDomainInAnyCase()
        {
            var world = new World { OrganizationEmail = "Office@Church.Example.org" };
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            Assert.AreEqual( "no-reply@Church.Example.org", world.Sent.Single().FromEmail );
        }

        [TestMethod]
        public void Run_ARenamedGroup_IsTitledByTheNameRockHolds()
        {
            var world = new World();
            world.RockContext.Set<Rock.Model.Group>().Add( new Rock.Model.Group { Id = 21, Guid = DirectMessage, Name = "Sunday Setup", GroupTypeId = 2 } );
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Group( titlePeople: new[] { Ted, Ann }, others: 1, senders: new[] { Ted }, messages: 2 ) ) ) ) );

            world.Run();

            var fields = JsonConvert.SerializeObject( world.Sent.Single().AdditionalMergeFields["MissedChat"] );
            StringAssert.Contains( fields, "\"Title\":\"Sunday Setup\"" );
            StringAssert.Contains( fields, "\"Subject\":\"New messages in Sunday Setup\"" );
        }

        /// <summary>
        /// An email held while the person was Busy can go out the day after its message, so a time
        /// from before today carries its day, as chat's own day labels do.
        /// </summary>
        [TestMethod]
        [DataRow( "2026-11-28T15:42:00+00:00", "1 new message · 8:42 AM" )]
        [DataRow( "2026-11-28T06:42:00+00:00", "1 new message · Yesterday 11:42 PM" )]
        [DataRow( "2026-11-25T15:42:00+00:00", "1 new message · Wednesday 8:42 AM" )]
        [DataRow( "2026-11-01T15:42:00+00:00", "1 new message · November 1 8:42 AM" )]
        [DataRow( "2025-11-01T15:42:00+00:00", "1 new message · November 1, 2025 8:42 AM" )]
        public void Run_ATimeFromBeforeToday_CarriesItsDay( string lastAt, string detail )
        {
            var conversation = Pair( messages: 1 );
            conversation["last_at"] = lastAt;

            // 9:00 AM on Saturday, November 28, in Phoenix.
            var world = new World { Clock = () => new DateTime( 2026, 11, 28, 16, 0, 0, DateTimeKind.Utc ) };
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( new[] { conversation }, more: 0 ) ) ) );

            world.Run();

            var fields = JsonConvert.SerializeObject( world.Sent.Single().AdditionalMergeFields["MissedChat"] );
            StringAssert.Contains( fields, "\"Detail\":\"" + detail + "\"" );
        }

        [TestMethod]
        public void Run_ATemplateWithASender_KeepsIt()
        {
            var world = new World();
            world.Template.From = "chat@church.example.org";
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            Assert.AreEqual( "chat@church.example.org", world.Sent.Single().FromEmail );
        }

        #endregion Whom it reaches and what it carries

        #region When an event is acknowledged

        [TestMethod]
        public void Run_AcknowledgesOnlyAfterTheEmailWent()
        {
            var world = new World();
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            CollectionAssert.AreEqual( new[] { "claim", "send", "ack" }, world.Steps.ToArray() );
        }

        [TestMethod]
        public void Run_AnEmailThatFails_IsNotAcknowledged()
        {
            var eventId = Guid.NewGuid();
            var world = new World { SendSucceeds = false };
            world.Platform.ClaimsInTurn( Claim( Event( eventId, Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            Assert.AreEqual( 1, report.Failed );
            Assert.IsTrue( report.IsFailure );
            Assert.AreEqual( 0, world.Platform.AckedIds().Length, "a failed email was acknowledged, so it would never be sent" );
        }

        /// <summary>
        /// A run of many emails takes minutes, and chat may be turned off on another server meanwhile.
        /// </summary>
        [TestMethod]
        public void Run_ChatTurnedOffBeforeTheEmailGoes_SendsNoneAndAcknowledgesNothing()
        {
            var world = new World { IsChatOpen = false };
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            Assert.AreEqual( 0, world.Sent.Count );
            Assert.AreEqual( 1, report.Failed );
            Assert.AreEqual( 0, world.Platform.AckedIds().Length );
        }

        [TestMethod]
        public void Run_AnEmailThatThrows_IsNotAcknowledged()
        {
            var world = new World { SendThrows = true };
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            Assert.AreEqual( 1, report.Failed );
            Assert.AreEqual( 0, world.Platform.AckedIds().Length );
        }

        [TestMethod]
        public void Run_AnUnknownKind_IsLeftUnacknowledged()
        {
            var eventId = Guid.NewGuid();
            var world = new World();
            world.Platform.ClaimsInTurn( Claim( Event( eventId, new JObject(), kind: "chat.message" ) ) );

            var report = world.Run();

            Assert.AreEqual( 1, report.Unhandled );
            Assert.AreEqual( 0, world.Sent.Count );
            Assert.AreEqual( 0, world.Platform.AckedIds().Length, "an event of a kind this Rock cannot handle was dropped" );
        }

        /// <summary>
        /// At least once: an email sent whose acknowledgement was lost comes back after its lease,
        /// and its id says it was already sent.
        /// </summary>
        [TestMethod]
        public void Run_AnEventWhoseAcknowledgementWasLost_IsAcknowledgedAgainWithoutASecondEmail()
        {
            var eventId = Guid.NewGuid();
            var claim = Claim( Event( eventId, Payload( Pair( messages: 1 ) ) ) );

            var world = new World();
            world.Platform.AckFails = true;
            world.Platform.ClaimsInTurn( claim );

            var first = world.Run();
            Assert.IsTrue( first.IsFailure );
            Assert.AreEqual( 1, world.Sent.Count );

            world.Platform.AckFails = false;
            world.Platform.ClaimsInTurn( claim );

            var second = world.Run();

            Assert.AreEqual( 1, world.Sent.Count, "the repeat sent a second email" );
            Assert.AreEqual( 1, second.Repeated );
            Assert.IsTrue( world.Platform.AckedIds().Contains( eventId.ToString( "D" ) ) );
        }

        /// <summary>
        /// The same, where Rock restarted between the two claims and so remembers nothing itself.
        /// </summary>
        [TestMethod]
        public void Run_AnEventWhoseAcknowledgementWasLostBeforeARestart_SendsNoSecondEmail()
        {
            var eventId = Guid.NewGuid();
            var claim = Claim( Event( eventId, Payload( Pair( messages: 1 ) ) ) );

            var world = new World();
            world.Platform.AckFails = true;
            world.Platform.ClaimsInTurn( claim );
            Assert.IsTrue( world.Run().IsFailure );
            Assert.AreEqual( 1, world.Sent.Count );

            ChatPlatformEventHelper.ForgetHandledIds();
            world.Platform.AckFails = false;
            world.Platform.ClaimsInTurn( claim );
            var second = world.Run();

            Assert.AreEqual( 1, world.Sent.Count, "the restart sent the email again" );
            Assert.AreEqual( 1, second.Repeated );
            Assert.IsTrue( world.Platform.AckedIds().Contains( eventId.ToString( "D" ) ) );
        }

        /// <summary>
        /// The platform offers an event for up to a day, so what was handled is known for longer.
        /// </summary>
        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void Run_AnEventOfferedAgainALongOutageLater_SendsNoSecondEmail( bool isRestarted )
        {
            var claim = Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) );
            var world = new World();
            var start = world.Clock();
            world.Platform.AckFails = true;
            world.Platform.ClaimsInTurn( claim );
            world.Run();
            Assert.AreEqual( 1, world.Sent.Count );

            if ( isRestarted )
            {
                ChatPlatformEventHelper.ForgetHandledIds();
            }

            world.Clock = () => start.AddHours( 24 );
            world.Platform.AckFails = false;
            world.Platform.ClaimsInTurn( claim );

            Assert.AreEqual( 1, world.Run().Repeated );
            Assert.AreEqual( 1, world.Sent.Count, "the email went out again" );
        }

        /// <summary>
        /// Without knowing which rooms the person may still see, no name goes out; the event comes
        /// back for another try.
        /// </summary>
        [TestMethod]
        public void Run_WhichRoomsAreOpenCannotBeRead_SendsNothingAndComesBack()
        {
            var world = new World { RoomsOpenTo = rooms => throw new InvalidOperationException( "the database could not be reached" ) };
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            Assert.AreEqual( 1, world.Run().Failed );
            Assert.AreEqual( 0, world.Sent.Count );
            Assert.AreEqual( 0, world.Platform.AckedIds().Length );
        }

        /// <summary>
        /// The platform keeps a report for as long as chat is closed and offers it again once it is
        /// open, however long that was. An alert that went and was never confirmed is known then,
        /// also where that first confirmation fails and the event is held back for its lease.
        /// </summary>
        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void Alert_OfferedAgainAfterAMonthClosed_SendsNoSecondEmail( bool isRestarted )
        {
            var claim = Claim( Event( Guid.NewGuid(), ReportedPayload(), kind: "chat.reported" ) );
            var world = new World();
            var start = world.Clock();
            world.AddChatAdministrators( Ann );
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );

            void RunAt( DateTime time, bool isConfirmed, string offered )
            {
                if ( isRestarted )
                {
                    ChatPlatformEventHelper.ForgetHandledIds();
                }

                world.Clock = () => time;
                world.Platform.AckFails = !isConfirmed;
                world.Platform.ClaimsInTurn( offered );
                world.Run();
            }

            RunAt( start, false, claim );
            Assert.AreEqual( 1, world.SentTo( "ann@example.org" ) );

            var reopened = start.AddDays( 30 );
            RunAt( reopened, false, claim );
            RunAt( reopened.AddMinutes( 1 ), true, Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );
            RunAt( reopened.AddMinutes( 6 ), true, claim );

            Assert.AreEqual( 1, world.SentTo( "ann@example.org" ), "the report was mailed twice" );
            Assert.AreEqual( 2, world.Sent.Count );
        }

        /// <summary>
        /// The same for the one administrator who was mailed while another's email failed.
        /// </summary>
        [TestMethod]
        public void Alert_ThatReachedOnlySomeBeforeAMonthClosed_ComesBackForTheOthersAlone()
        {
            var claim = Claim( Event( Guid.NewGuid(), ReportedPayload(), kind: "chat.reported" ) );
            var world = new World { RefusedAddress = "pete@example.org" };
            var start = world.Clock();
            world.AddChatAdministrators( Ann, Pete );
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );
            world.Platform.ClaimsInTurn( claim );
            world.Run();

            ChatPlatformEventHelper.ForgetHandledIds();
            world.Clock = () => start.AddDays( 30 );
            world.RefusedAddress = null;
            world.Platform.ClaimsInTurn( claim );
            world.Run();

            Assert.AreEqual( 1, world.SentTo( "ann@example.org" ), "the first administrator was mailed twice" );
            Assert.AreEqual( 1, world.SentTo( "pete@example.org" ) );
        }

        /// <summary>
        /// The ids kept do not grow without end: one the platform no longer offers is forgotten, but
        /// only once Rock has seen all the platform holds, since a full page may not have reached it.
        /// </summary>
        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void Run_AHandledIdNoLongerOffered_IsForgottenOnceTheWholeQueueWasSeen( bool isWholeQueueSeen )
        {
            var handled = Guid.NewGuid();
            var world = new World();
            var start = world.Clock();
            world.Platform.AckFails = true;
            world.Platform.ClaimsInTurn( Claim( Event( handled, Payload( Pair( messages: 1 ) ) ) ) );
            world.Run();

            string PageOf( int count ) => Claim( Enumerable.Range( 0, count ).Select( _ => Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ).ToArray() );
            world.Clock = () => start.AddDays( 3 );
            world.Platform.AckFails = false;
            world.Platform.ClaimsInTurn( Enumerable.Range( 0, ChatPlatformEventHelper.PagesPerRun ).Select( _ => PageOf( isWholeQueueSeen ? 1 : PlatformClient.MaximumClaim ) ).ToArray() );
            world.Run();

            Assert.AreEqual( !isWholeQueueSeen, world.StoredHandledIds.Contains( handled.ToString() ) );
        }

        [TestMethod]
        public void Run_EveryAcknowledgementLanded_StoresNothing()
        {
            var world = new World();
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            world.Run();

            Assert.AreEqual( 1, world.Sent.Count );
            Assert.AreEqual( 0, world.HandledIdsSaves, "an ordinary minute writes nothing" );
        }

        /// <summary>
        /// A store that could not be written is said, memory protects meanwhile, and the next run
        /// writes it, so a restart after that sends nothing twice.
        /// </summary>
        [TestMethod]
        public void Run_AHandledIdThatCouldNotBeStored_IsStoredByTheNextRun()
        {
            var eventId = Guid.NewGuid();
            var claim = Claim( Event( eventId, Payload( Pair( messages: 1 ) ) ) );
            var world = new World { SaveHandledIdsThrows = true };
            world.Platform.AckFails = true;
            world.Platform.ClaimsInTurn( claim );
            StringAssert.Contains( world.Run().Describe(), "could not store" );

            world.SaveHandledIdsThrows = false;
            world.Platform.ClaimsInTurn( Claim() );
            world.Run();
            StringAssert.Contains( world.StoredHandledIds, eventId.ToString() );

            ChatPlatformEventHelper.ForgetHandledIds();
            world.Platform.AckFails = false;
            world.Platform.ClaimsInTurn( claim );
            world.Run();
            Assert.AreEqual( 1, world.Sent.Count );
        }

        /// <summary>
        /// One entry nobody can read costs neither the entries beside it nor the mail, and an entry
        /// past its time is dropped at the next write.
        /// </summary>
        [TestMethod]
        [DataRow( "\"not an id\":1795881600,", true )]
        [DataRow( "\"5d0f4bb1-3df0-4d0e-9a55-0c7a3a1c1a11\":\"soon\",", true )]
        [DataRow( "\"5d0f4bb1-3df0-4d0e-9a55-0c7a3a1c1a11\":9000000000000000,", true )]
        [DataRow( "\"5d0f4bb1-3df0-4d0e-9a55-0c7a3a1c1a11\":1,", false )]
        public void Run_ABadStoredEntry_IsLeftOutAndTheOthersCount( string entry, bool isWarned )
        {
            var handled = Guid.NewGuid();
            var world = new World();
            var seconds = new DateTimeOffset( world.Clock() ).AddMinutes( -5 ).ToUnixTimeSeconds();
            world.StoredHandledIds = "{" + entry + "\"" + handled + "\":" + seconds + "}";
            world.Platform.AckFails = true;
            world.Platform.ClaimsInTurn( Claim( Event( handled, Payload( Pair( messages: 1 ) ) ), Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            Assert.AreEqual( 1, report.Repeated, "the entry that can be read counts" );
            Assert.AreEqual( 1, world.Sent.Count, "the new event is mailed" );
            Assert.AreEqual( isWarned, ( ( RecordingLogger ) world.Logger ).Lines.Any( l => l.Contains( "could not be read and are left out" ) ) );
            Assert.AreEqual( 2, JObject.Parse( world.StoredHandledIds ).Count );
        }

        [TestMethod]
        public void Run_AStoredValueThatIsNoListAtAll_StopsNoMail()
        {
            var world = new World { StoredHandledIds = "nonsense" };
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );

            Assert.IsFalse( world.Run().IsFailure );
            Assert.AreEqual( 1, world.Sent.Count );
        }

        [TestMethod]
        public void Run_TheSameEventTwiceInOneClaim_SendsOnce()
        {
            var eventId = Guid.NewGuid();
            var world = new World();
            world.Platform.ClaimsInTurn( Claim( Event( eventId, Payload( Pair( messages: 1 ) ) ), Event( eventId, Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            Assert.AreEqual( 1, world.Sent.Count );
            Assert.AreEqual( 1, report.Repeated );
        }

        [TestMethod]
        public void Run_ClaimsAnotherPageOnlyAfterAFullOne_AndAtMostFour()
        {
            var world = new World();
            var full = Claim( Enumerable.Range( 0, PlatformClient.MaximumClaim ).Select( _ => Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ).ToArray() );
            world.Platform.ClaimsInTurn( full, full, full, full, full );

            world.Run();

            Assert.AreEqual( ChatPlatformEventHelper.PagesPerRun, world.Platform.Claims.Count );
            Assert.AreEqual( "{\"p_kinds\":[\"chat.missed\",\"chat.reported\",\"chat.points\"],\"p_limit\":50}", world.Platform.Claims[0] );

            var shortPage = new World();
            shortPage.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ), full );

            shortPage.Run();

            Assert.AreEqual( 1, shortPage.Platform.Claims.Count, "a short page means nothing more is waiting" );
        }

        #endregion When an event is acknowledged

        #region While missed chat emails are off

        /// <summary>
        /// Off, Rock claims and acknowledges what the platform holds without reading it, so turning
        /// emails back on never sends something stale. Nothing is built and nothing is logged.
        /// </summary>
        [TestMethod]
        public void Run_WhileOff_AcknowledgesEveryEventUnreadAndSendsNothing()
        {
            var world = new World { ReadChatPageUrl = () => null };
            var readable = Guid.NewGuid();
            var unreadable = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim(
                Event( readable, Payload( Pair( messages: 1 ) ) ),
                Event( unreadable, new JObject { ["not"] = "a missed email" } ) ) );

            var report = world.Run();

            Assert.AreEqual( 0, world.Sent.Count );
            Assert.IsFalse( world.Steps.Contains( "send" ), "an email was attempted while off" );
            CollectionAssert.AreEquivalent( new[] { readable.ToString(), unreadable.ToString() }, world.Platform.AckedIds(), "every claimed event is acknowledged, read or not" );
            Assert.AreEqual( 2, report.Claimed );
            Assert.AreEqual( 2, report.Dropped );
            Assert.AreEqual( 0, report.NotSent, "an event dropped unread is not one Rock read and refused" );
            Assert.IsFalse( report.IsFailure, "a church that turned emails off needs nobody's attention" );
            Assert.AreEqual( "Missed message emails are off; 2 were dropped unsent.", report.Describe() );
            Assert.AreEqual( 0, ( ( RecordingLogger ) world.Logger ).Lines.Count, "the drain logged something" );
        }

        /// <summary>
        /// The switch is the missed email's alone, so an event of any other kind the job claims is
        /// handled as it would be with the emails on, never acknowledged unsent by this switch.
        /// </summary>
        [TestMethod]
        public void Run_WhileOff_DropsOnlyMissedEmailEvents()
        {
            var world = new World { ReadChatPageUrl = () => null };
            var missed = Guid.NewGuid();
            var other = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim(
                Event( missed, Payload( Pair( messages: 1 ) ) ),
                Event( other, new JObject(), kind: "chat.message" ) ) );

            var report = world.Run();

            CollectionAssert.AreEqual( new[] { missed.ToString() }, world.Platform.AckedIds(), "only the missed email's event is acknowledged unsent" );
            Assert.AreEqual( 1, report.Dropped );
            Assert.AreEqual( 1, report.Unhandled, "the other kind went where it goes with the emails on" );
            Assert.AreEqual( 0, world.Sent.Count );
            Assert.AreEqual( "2 claimed: 0 sent, 0 not sent, 0 repeated, 1 of an unhandled kind, 0 failed. Missed message emails are off; 1 was dropped unsent.", report.Describe() );
        }

        [TestMethod]
        public void Run_WhileOff_DrainsUpToFourFullPages()
        {
            var world = new World { ReadChatPageUrl = () => null };
            var full = Claim( Enumerable.Range( 0, PlatformClient.MaximumClaim ).Select( _ => Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ).ToArray() );
            world.Platform.ClaimsInTurn( full, full, full, full, full );

            var report = world.Run();

            Assert.AreEqual( ChatPlatformEventHelper.PagesPerRun, world.Platform.Claims.Count );
            Assert.AreEqual( ChatPlatformEventHelper.PagesPerRun * PlatformClient.MaximumClaim, report.Dropped );
            Assert.AreEqual( 0, world.Sent.Count );
        }

        /// <summary>
        /// The switch is read again before each page's claim, so an off saved during a run stops
        /// that run's later pages.
        /// </summary>
        [TestMethod]
        public void Run_TurnedOffBetweenPages_DropsTheLaterPagesUnsent()
        {
            var reads = 0;
            var world = new World { ReadChatPageUrl = () => ++reads == 1 ? ChatPage : null };
            var firstPage = Enumerable.Range( 0, PlatformClient.MaximumClaim ).Select( _ => Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ).ToArray();
            var late = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim( firstPage ), Claim( Event( late, Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            Assert.AreEqual( 2, world.Platform.Claims.Count );
            Assert.AreEqual( PlatformClient.MaximumClaim, world.Sent.Count, "the first page, claimed while on, is sent" );
            Assert.AreEqual( 1, report.Dropped, "the second page, claimed after the switch went off, is not" );
            CollectionAssert.Contains( world.Platform.AckedIds(), late.ToString() );
            StringAssert.EndsWith( report.Describe(), "Then missed message emails were turned off; 1 was dropped unsent." );
        }

        /// <summary>
        /// An inactive template is one more way the church turns these emails off, so its events
        /// drain as they do while off; the job warns, since the person's switch cannot see it.
        /// </summary>
        [TestMethod]
        public void Run_WithTheTemplateInactive_DropsUnsentAndWarns()
        {
            var world = new World();
            world.Template.IsActive = false;
            var eventId = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim( Event( eventId, Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            Assert.AreEqual( 0, world.Sent.Count );
            CollectionAssert.AreEqual( new[] { eventId.ToString() }, world.Platform.AckedIds() );
            Assert.AreEqual( 1, report.Dropped );
            Assert.IsTrue( report.IsFailure );
            Assert.AreEqual( "The Chat Missed Messages system communication is inactive. Missed message emails are off; 1 was dropped unsent.", report.Describe() );
        }

        [TestMethod]
        public void Run_WithTheTemplateMissing_DropsUnsentAndWarns()
        {
            var world = new World();
            world.RockContext.Set<SystemCommunication>().Remove( world.Template );
            var eventId = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim( Event( eventId, Payload( Pair( messages: 1 ) ) ) ) );

            var report = world.Run();

            Assert.AreEqual( 0, world.Sent.Count );
            CollectionAssert.AreEqual( new[] { eventId.ToString() }, world.Platform.AckedIds() );
            Assert.IsTrue( report.IsFailure );
            StringAssert.StartsWith( report.Describe(), "The Chat Missed Messages system communication is missing." );
        }

        [TestMethod]
        public void TheJob_HasNoChatPageOfItsOwn()
        {
            // The chat page moved to Chat Configuration, beside the switch it decides with.
            var fields = typeof( Rock.Jobs.ChatPlatformEvents ).GetCustomAttributes( typeof( Rock.Attribute.FieldAttribute ), true );

            Assert.AreEqual( 0, fields.Length );
        }

        #endregion While missed chat emails are off

        #region Whether missed chat emails go out

        [TestMethod]
        public void MissedEmailSwitch_OnWithAPageAndAPublicAddress_IsOnAndLinksToThePage()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var configuration = new ChatPlatformConfiguration { IsMissedEmailEnabled = true, ChatPageGuid = ChatPageFixture.AddChatPage() };

                var read = ChatPlatformEventHelper.ReadMissedEmailSwitch( configuration );

                Assert.AreEqual( ChatPlatformEventHelper.MissedEmailState.On, read.State );
                Assert.AreEqual( $"https://church.example.org/page/{ChatPageFixture.ChatPageId}", read.ChatPageUrl );
                Assert.IsTrue( ChatPlatformEventHelper.IsMissedEmailOn( configuration ) );
            }
        }

        [TestMethod]
        public void MissedEmailSwitch_TurnedOff_IsOffWhateverElseIsSet()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var configuration = new ChatPlatformConfiguration { IsMissedEmailEnabled = false, ChatPageGuid = ChatPageFixture.AddChatPage() };

                var read = ChatPlatformEventHelper.ReadMissedEmailSwitch( configuration );

                Assert.AreEqual( ChatPlatformEventHelper.MissedEmailState.SwitchedOff, read.State );
                Assert.IsNull( read.ChatPageUrl );
                Assert.IsFalse( ChatPlatformEventHelper.IsMissedEmailOn( configuration ) );
            }
        }

        [TestMethod]
        public void MissedEmailSwitch_WithNoPageThatHoldsChat_IsOff()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                ChatPageFixture.AddChatPage();
                var noPage = new ChatPlatformConfiguration { IsMissedEmailEnabled = true };
                var deleted = new ChatPlatformConfiguration { IsMissedEmailEnabled = true, ChatPageGuid = Guid.NewGuid() };

                Assert.AreEqual( ChatPlatformEventHelper.MissedEmailState.NoChatPage, ChatPlatformEventHelper.ReadMissedEmailSwitch( noPage ).State );
                Assert.AreEqual( ChatPlatformEventHelper.MissedEmailState.NoChatPage, ChatPlatformEventHelper.ReadMissedEmailSwitch( deleted ).State );
                Assert.IsFalse( ChatPlatformEventHelper.IsMissedEmailOn( noPage ) );
                Assert.IsFalse( ChatPlatformEventHelper.IsMissedEmailOn( deleted ) );
            }
        }

        [TestMethod]
        [DataRow( " " )]
        [DataRow( "http://www.organization.com/", DisplayName = "the sample one Rock ships" )]
        public void MissedEmailSwitch_WithNoPublicAddress_IsOff( string address )
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var configuration = new ChatPlatformConfiguration { IsMissedEmailEnabled = true, ChatPageGuid = ChatPageFixture.AddChatPage( publicApplicationRoot: address ) };

                var read = ChatPlatformEventHelper.ReadMissedEmailSwitch( configuration );

                Assert.AreEqual( ChatPlatformEventHelper.MissedEmailState.NoPublicAddress, read.State );
                Assert.IsNull( read.ChatPageUrl );
                Assert.IsFalse( ChatPlatformEventHelper.IsMissedEmailOn( configuration ) );
            }
        }

        #endregion Whether missed chat emails go out

        #region The report alert

        /// <summary>
        /// The alert reaches the Chat Administrators the case page would let in, never the person
        /// the case is about, though they are a Chat Administrator too.
        /// </summary>
        [TestMethod]
        public void Alert_GoesToChatAdministratorsWhoMayReadCases_NeverTheSubject()
        {
            var eventId = Guid.NewGuid();
            var world = new World();
            world.AddChatAdministrators( Ann, Ted, Pete );

            // Pete is on the Chat Ban List, say, so the case page refuses him.
            world.MayReadCases = ( person, rockContext ) => person.PrimaryAliasGuid != Pete;
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );
            world.Platform.ClaimsInTurn( Claim( Event( eventId, ReportedPayload(), kind: "chat.reported" ) ) );

            var report = world.Run();

            CollectionAssert.AreEqual( new[] { "ann@example.org" }, world.Sent.Select( m => m.GetRecipients().Single().To ).ToArray(),
                "the alert reaches the subject or someone the case page refuses" );
            Assert.AreEqual( 1, report.Sent );
            CollectionAssert.AreEqual( new[] { eventId.ToString( "D" ) }, world.Platform.AckedIds() );
            Assert.AreEqual( "{\"p_case_id\":123}", world.Platform.CaseReads.Single() );
        }

        /// <summary>
        /// The alert says a report needs review, why, where for a channel, and links to the case.
        /// It never carries what was said, nor who reported or was reported, and it leaves no copy.
        /// </summary>
        [TestMethod]
        public void Alert_CarriesNoMessageTextAndNoNames_AndLeavesNoCopy()
        {
            var world = new World();
            world.AddChatAdministrators( Ann );
            world.CaseTemplate.Cc = "office@church.example.org";
            world.CaseTemplate.Bcc = "audit@church.example.org";
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), ReportedPayload(), kind: "chat.reported" ) ) );

            world.Run();

            var sent = world.Sent.Single();
            Assert.IsFalse( sent.CreateCommunicationRecord, "a communication record would keep who was reported in Rock's history" );
            Assert.IsFalse( sent.CreateCommunicationRecordImmediately );
            Assert.AreEqual( 0, sent.CCEmails.Count, "the template's copy went out" );
            Assert.AreEqual( 0, sent.BCCEmails.Count, "the template's blind copy went out" );

            var fields = JsonConvert.SerializeObject( sent.AdditionalMergeFields["ChatCase"] );
            StringAssert.DoesNotMatch( fields, new System.Text.RegularExpressions.Regex( "private note|cruel|Cindy|Ted|Decker", System.Text.RegularExpressions.RegexOptions.IgnoreCase ),
                "the alert carried message text, a note or a name: " + fields );
            StringAssert.Contains( fields, "Harassment" );
            StringAssert.Contains( fields, "Spam" );
            StringAssert.Contains( fields, "Small Group Leaders" );
            StringAssert.Contains( fields, "https://church.example.org/communications/chat-reports/123" );
        }

        /// <summary>
        /// A channel's name is merged as the plain text it is, and the alert's template escapes it,
        /// as the missed chat email does: encoded here as well, "Kids & Youth" would read
        /// "Kids &amp;amp; Youth" in the email. Lava in a merged value is never run.
        /// </summary>
        [TestMethod]
        public void Alert_ARoomNameIsMergedAsPlainText()
        {
            var world = new World();
            world.AddChatAdministrators( Ann );
            world.RockContext.Set<Rock.Model.Group>().Single( g => g.Guid == SmallGroupLeaders ).Name = "<b>Leaders</b> {{ 'Lava' }}";
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), ReportedPayload(), kind: "chat.reported" ) ) );

            world.Run();

            var fields = JObject.FromObject( world.Sent.Single().AdditionalMergeFields["ChatCase"] );
            Assert.AreEqual( "<b>Leaders</b> {{ 'Lava' }}", ( string ) fields["Room"] );
        }

        /// <summary>
        /// A direct message's or a group's name is its people, so the alert names neither: only a
        /// channel is named.
        /// </summary>
        [TestMethod]
        [DataRow( 2, "a direct message" )]
        [DataRow( 3, "a group conversation" )]
        public void Alert_InAConversation_NamesNoRoom( int people, string room )
        {
            var world = new World();
            world.AddChatAdministrators( Ann );
            world.AddConversation( DirectMessage, "Ted and Cindy", people );
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: DirectMessage );
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), ReportedPayload(), kind: "chat.reported" ) ) );

            world.Run();

            var fields = JObject.FromObject( world.Sent.Single().AdditionalMergeFields["ChatCase"] );
            Assert.AreEqual( room, ( string ) fields["Room"] );
            StringAssert.DoesNotMatch( fields.ToString(), new System.Text.RegularExpressions.Regex( "Ted|Cindy" ) );
        }

        /// <summary>
        /// A case worked before its alert went needs no review, and a case the church does not
        /// have is nobody's to review: both are acknowledged without an email.
        /// </summary>
        [TestMethod]
        [DataRow( "dismissed" )]
        [DataRow( "absent" )]
        public void Alert_ACaseClosedOrAbsent_IsAcknowledgedUnsent( string state )
        {
            var eventId = Guid.NewGuid();
            var world = new World();
            world.AddChatAdministrators( Ann );
            world.Platform.CaseAnswer = state == "absent"
                ? "{\"case\":null,\"reports\":[],\"events\":[]}"
                : CaseAnswer( subject: Ted, channel: SmallGroupLeaders, status: state );
            world.Platform.ClaimsInTurn( Claim( Event( eventId, ReportedPayload(), kind: "chat.reported" ) ) );

            var report = world.Run();

            Assert.AreEqual( 0, world.Sent.Count );
            Assert.AreEqual( 1, report.NotSent );
            CollectionAssert.AreEqual( new[] { eventId.ToString( "D" ) }, world.Platform.AckedIds() );
        }

        /// <summary>
        /// A report that nobody may be emailed about waits, and the run reads as one that was offered
        /// nothing, since the only Chat Administrator may read it and the report be about them. It goes as
        /// soon as somebody may have it.
        /// </summary>
        [TestMethod]
        [DataRow( "refused" )]
        [DataRow( "subject" )]
        [DataRow( "no address" )]
        [DataRow( "no administrator" )]
        public void Alert_ThatNobodyMayReceive_WaitsWithoutAWord( string why )
        {
            var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
            var claim = Claim( ids.Select( id => Event( id, ReportedPayload(), kind: "chat.reported" ) ).ToArray() );
            var world = new World { MayReadCases = ( person, rockContext ) => why != "refused" };
            var ann = world.RockContext.Set<Person>().Single( p => p.Email == "ann@example.org" );
            if ( why != "no administrator" )
            {
                world.AddChatAdministrators( Ann );
            }

            ann.Email = why == "no address" ? null : ann.Email;
            world.Platform.CaseAnswer = CaseAnswer( subject: why == "subject" ? Ann : Ted, channel: SmallGroupLeaders );
            world.Platform.ClaimsInTurn( claim );

            var first = world.Run();

            Assert.AreEqual( 0, world.Sent.Count );
            Assert.AreEqual( 0, world.Platform.AckedIds().Length, "nobody will ever hear of it" );
            Assert.IsFalse( first.IsFailure );
            Assert.AreEqual( new World().Run().Describe(), first.Describe(), "the job's page tells of a report" );
            Assert.AreEqual( 0, ( ( RecordingLogger ) world.Logger ).Lines.Count, "so does Rock's log" );

            world.AddChatAdministrators( Pete );
            world.MayReadCases = ( person, rockContext ) => true;
            world.Platform.ClaimsInTurn( claim );
            var second = world.Run();

            Assert.AreEqual( 2, world.SentTo( "pete@example.org" ) );
            Assert.IsNull( second.Problem );
            Assert.AreEqual( 2, world.Platform.AckedIds().Length );
        }

        /// <summary>
        /// A switched off email is said by every run, so that it never means there is a report.
        /// </summary>
        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void Alert_SwitchedOff_IsSaidWithOrWithoutAReport( bool isReport )
        {
            var world = new World();
            world.AddChatAdministrators( Ann );
            world.CaseTemplate.IsActive = false;
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );
            world.Platform.ClaimsInTurn( isReport ? Claim( Event( Guid.NewGuid(), ReportedPayload(), kind: "chat.reported" ) ) : Claim() );

            var report = world.Run();

            Assert.AreEqual( "The Chat Report Needs Review system communication is missing or inactive.", report.Problem );
            Assert.IsFalse( report.IsFailure );
            Assert.AreEqual( 0, world.Sent.Count );
        }

        /// <summary>
        /// A case that could not be read is not acknowledged, so the alert comes back after the lease.
        /// </summary>
        [TestMethod]
        public void Alert_ACaseThatCannotBeRead_ComesBack()
        {
            var world = new World();
            world.AddChatAdministrators( Ann );
            world.Platform.CaseAnswer = null;
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), ReportedPayload(), kind: "chat.reported" ) ) );

            var report = world.Run();

            Assert.AreEqual( 0, world.Sent.Count );
            Assert.AreEqual( 1, report.Failed );
            Assert.AreEqual( 0, world.Platform.AckedIds().Length );
        }

        /// <summary>
        /// A run of full pages can outlast an event's lease, so an alert that failed on one page is
        /// offered again on a later one. It is tried again there, not acknowledged as done.
        /// </summary>
        [TestMethod]
        public void Alert_ThatFailedAndIsOfferedAgainInTheSameRun_IsSentBeforeItIsAcknowledged()
        {
            var alertId = Guid.NewGuid();
            var alert = Event( alertId, ReportedPayload(), kind: "chat.reported" );
            var others = Enumerable.Range( 1, PlatformClient.MaximumClaim - 1 ).Select( _ => Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) );
            var world = new World();
            world.AddChatAdministrators( Ann );
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );
            world.Platform.CaseReadsThatFail = 1;
            world.Platform.ClaimsInTurn( Claim( new[] { alert }.Concat( others ).ToArray() ), Claim( alert ) );

            var report = world.Run();

            Assert.AreEqual( 1, report.Failed );
            Assert.AreEqual( 1, world.SentTo( "ann@example.org" ), "staff never got the alert" );
            Assert.AreEqual( 1, world.Platform.AckedIds().Count( id => id == alertId.ToString() ) );
        }

        /// <summary>
        /// One administrator's email that went says nothing of another's that did not. The alert
        /// comes back for the one who lacks it, and nobody is mailed twice, whether or not Rock
        /// restarted in between.
        /// </summary>
        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void Alert_ThatReachedOnlySomeAdministrators_ComesBackForTheOthersAlone( bool isRestarted )
        {
            var eventId = Guid.NewGuid();
            var claim = Claim( Event( eventId, ReportedPayload(), kind: "chat.reported" ) );
            var world = new World { RefusedAddress = "pete@example.org" };
            world.AddChatAdministrators( Ann, Pete );
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );
            world.Platform.ClaimsInTurn( claim );

            var first = world.Run();

            Assert.AreEqual( 1, world.SentTo( "ann@example.org" ) );
            Assert.AreEqual( 1, first.Failed, "the failure is hidden by the email that went" );
            Assert.IsTrue( first.IsFailure );
            Assert.AreEqual( 0, world.Platform.AckedIds().Length );

            if ( isRestarted )
            {
                ChatPlatformEventHelper.ForgetHandledIds();
            }

            world.RefusedAddress = null;
            world.Platform.ClaimsInTurn( claim );
            var second = world.Run();

            Assert.AreEqual( 1, second.Sent );
            Assert.AreEqual( 1, world.SentTo( "ann@example.org" ), "the first administrator was mailed twice" );
            Assert.AreEqual( 1, world.SentTo( "pete@example.org" ) );
            CollectionAssert.AreEqual( new[] { eventId.ToString() }, world.Platform.AckedIds() );
        }

        /// <summary>
        /// Who was mailed is remembered only while somebody still waits for theirs.
        /// </summary>
        [TestMethod]
        public void Alert_ThatReachedEveryAdministrator_StoresNothing()
        {
            var world = new World();
            world.AddChatAdministrators( Ann, Pete );
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), ReportedPayload(), kind: "chat.reported" ) ) );

            world.Run();

            Assert.AreEqual( 2, world.Sent.Count );
            Assert.AreEqual( 0, world.HandledIdsSaves );
        }

        /// <summary>
        /// Missed chat emails off is the missed email's switch alone: a report's alert still goes.
        /// </summary>
        [TestMethod]
        public void Alert_GoesWhileMissedEmailsAreOff()
        {
            var world = new World { ReadChatPageUrl = () => null };
            world.AddChatAdministrators( Ann );
            world.Platform.CaseAnswer = CaseAnswer( subject: Ted, channel: SmallGroupLeaders );
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), ReportedPayload(), kind: "chat.reported" ) ) );

            world.Run();

            Assert.AreEqual( 1, world.Sent.Count );
        }

        #endregion The report alert

        #region What is logged

        /// <summary>
        /// The logs name no one and quote nothing: every line carries ids, kinds, counts and a
        /// reason, whatever became of the event.
        /// </summary>
        [TestMethod]
        public void Run_LogsHoldNoNamesAddressesOrPayloads()
        {
            var logger = new RecordingLogger();

            var refused = new World { Logger = logger };
            refused.Cindy.EmailPreference = EmailPreference.DoNotEmail;
            refused.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );
            refused.Run();

            var failed = new World { Logger = logger, SendThrows = true, SendFailureText = "could not send to cindy@example.org" };
            failed.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Group( titlePeople: new[] { Ted, Ann }, others: 0, senders: new[] { Ted }, messages: 2 ) ) ) ) );
            failed.Run();

            var unknown = new World { Logger = logger };
            unknown.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), new JObject { ["secret"] = "Ted Decker" }, kind: "chat.message" ) ) );
            unknown.Run();

            var lostAck = new World { Logger = logger };
            lostAck.Platform.AckFails = true;
            lostAck.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Channel( root: null ) ) ) ) );
            lostAck.Run();

            var drained = new World { Logger = logger, ReadChatPageUrl = () => null };
            drained.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( messages: 1 ) ) ) ) );
            drained.Run();

            Assert.IsTrue( logger.Lines.Count >= 4, "a run that refused, failed or left an event logged nothing" );

            foreach ( var line in logger.Lines )
            {
                StringAssert.DoesNotMatch( line, new System.Text.RegularExpressions.Regex( "Cindy|Decker|Ted|Ann|Small Group|@|example\\.org" ), "a log line named someone or something: " + line );
            }
        }

        #endregion What is logged

        #region Support

        private static ChatPlatformEventHelper.MissedEmail Compose( JObject payload )
        {
            return Compose( payload, ChannelNames() );
        }

        private static ChatPlatformEventHelper.MissedEmail Compose( JObject payload, Dictionary<Guid, string> groupNames )
        {
            var read = ChatPlatformEventHelper.ReadMissedPayload( payload );
            Assert.IsNotNull( read, "the payload could not be read" );

            return ChatPlatformEventHelper.ComposeMissedEmail( read, Names(), groupNames, ChatPage, Phoenix, Now );
        }

        private static Dictionary<Guid, ChatName> Names()
        {
            return new Dictionary<Guid, ChatName>
            {
                [Ted] = new ChatName { NickName = "Ted", LastName = "Decker" },
                [Ann] = new ChatName { NickName = "Ann", LastName = "Marble" },
                [Pete] = new ChatName { NickName = "Pete", LastName = "Foster" },
                [Ben] = new ChatName { NickName = "Ben", LastName = "Jones" }
            };
        }

        private static Dictionary<Guid, string> ChannelNames()
        {
            return new Dictionary<Guid, string> { [SmallGroupLeaders] = "Small Group Leaders" };
        }

        private static JObject Payload( JObject conversation )
        {
            return Payload( new[] { conversation }, more: 0 );
        }

        private static JObject Payload( JObject[] conversations, int more )
        {
            return new JObject
            {
                ["person"] = Cindy.ToString(),
                ["conversations"] = new JArray( conversations ),
                ["more"] = more
            };
        }

        private static JObject Pair( int messages )
        {
            return new JObject
            {
                ["channel"] = DirectMessage.ToString(),
                ["kind"] = "pair",
                ["first"] = 48211,
                ["root"] = null,
                ["messages"] = messages,
                ["mentions"] = 0,
                ["senders"] = new JArray( Ted.ToString() ),
                ["title_people"] = new JArray( Ted.ToString() ),
                ["others"] = 0,
                ["last_at"] = LastAt
            };
        }

        private static JObject Group( Guid[] titlePeople, int others, Guid[] senders, int messages )
        {
            return new JObject
            {
                ["channel"] = DirectMessage.ToString(),
                ["kind"] = "group",
                ["first"] = 48190,
                ["root"] = null,
                ["messages"] = messages,
                ["mentions"] = 0,
                ["senders"] = new JArray( senders.Select( g => g.ToString() ) ),
                ["title_people"] = new JArray( titlePeople.Select( g => g.ToString() ) ),
                ["others"] = others,
                ["last_at"] = LastAt
            };
        }

        private static JObject Channel( long? root )
        {
            return new JObject
            {
                ["channel"] = SmallGroupLeaders.ToString(),
                ["kind"] = "channel",
                ["first"] = 48211,
                ["root"] = root.HasValue ? ( JToken ) root.Value : JValue.CreateNull(),
                ["messages"] = 1,
                ["mentions"] = 1,
                ["senders"] = new JArray( Ted.ToString() ),
                ["title_people"] = new JArray(),
                ["others"] = 0,
                ["last_at"] = LastAt
            };
        }

        private static JObject Event( Guid eventId, JObject payload, string kind = "chat.missed" )
        {
            return new JObject
            {
                ["event_id"] = eventId.ToString(),
                ["kind"] = kind,
                ["payload"] = payload,
                ["attempts"] = 1,
                ["created_at"] = LastAt
            };
        }

        private static JObject Points( Guid eventId, Guid alias, int total )
        {
            return Event( eventId, new JObject { ["person_alias_guid"] = alias.ToString(), ["total"] = total }, "chat.points" );
        }

        [TestMethod]
        public void Points_ARepeatedClaimUsesTheCurrentTotalEvenWhenItFellToZero()
        {
            var attribute = Guid.NewGuid();
            var totals = new List<int>();
            var world = new World
            {
                ReadChatPageUrl = () => null,
                PointsAttributeGuid = attribute,
                ResolvePointsWriter = guid => ( personId, total ) =>
                {
                    Assert.AreEqual( attribute, guid );
                    Assert.AreEqual( CindyPersonId, personId );
                    totals.Add( total );
                }
            };
            var id = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim( Points( id, Cindy, 42 ) ), Claim( Points( id, Cindy, 0 ) ) );
            world.Platform.AckFails = true;
            Assert.IsTrue( world.Run().IsFailure );
            world.Platform.AckFails = false;
            Assert.IsFalse( world.Run().IsFailure );
            CollectionAssert.AreEqual( new[] { 42, 0 }, totals );
            CollectionAssert.AreEqual( new[] { id.ToString() }, world.Platform.AckedIds() );
        }

        /// <summary>
        /// A total under a record merged away in Rock is not the kept person's: chat has not heard
        /// of the merge yet, and says the joined total under their own alias once it has.
        /// </summary>
        [TestMethod]
        public void Points_ATotalForARecordMergedAwayWaitsUntilChatKnowsOfTheMerge()
        {
            var writes = new List<(int PersonId, int Total)>();
            var world = new World
            {
                ReadChatPageUrl = () => null,
                PointsAttributeGuid = Guid.NewGuid(),
                ResolvePointsWriter = guid => ( personId, total ) => writes.Add( (personId, total) )
            };
            world.Cindy.PrimaryAliasId = world.CindyAlias.Id;
            var mergedAway = Guid.NewGuid();
            world.RockContext.Set<PersonAlias>().Add( new PersonAlias { Id = 900, Guid = mergedAway, PersonId = CindyPersonId, Person = world.Cindy } );

            var id = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim( Points( id, mergedAway, 0 ) ), Claim( Points( id, Cindy, 3 ) ) );

            var before = world.Run();
            Assert.AreEqual( 0, writes.Count, "the kept person was given the merged-away record's total" );
            Assert.AreEqual( 1, before.Failed );
            Assert.AreEqual( 0, world.Platform.AckedIds().Length, "the event comes back" );

            Assert.AreEqual( 1, world.Run().PointsHandled );
            CollectionAssert.AreEqual( new[] { (CindyPersonId, 3) }, writes );
        }

        /// <summary>
        /// Chat knows a person whose record names no good primary alias by their oldest one, so
        /// their total is written and not waited for.
        /// </summary>
        [TestMethod]
        public void Points_APersonWithAStalePrimaryAliasStillReceivesTheirTotal()
        {
            var writes = new List<(int PersonId, int Total)>();
            var world = new World
            {
                ReadChatPageUrl = () => null,
                PointsAttributeGuid = Guid.NewGuid(),
                ResolvePointsWriter = guid => ( personId, total ) => writes.Add( (personId, total) )
            };
            world.Cindy.PrimaryAliasId = 999999;
            world.Platform.ClaimsInTurn( Claim( Points( Guid.NewGuid(), Cindy, 7 ) ) );

            Assert.AreEqual( 1, world.Run().PointsHandled );
            CollectionAssert.AreEqual( new[] { (CindyPersonId, 7) }, writes );
        }

        [TestMethod]
        public void Points_WithNoneChosenTheCoreAttributeReceivesTheResendAndCurrentTotal()
        {
            var writes = new List<Guid>();
            var world = new World { ResolvePointsWriter = guid => ( personId, total ) => writes.Add( guid ) };
            var core = Rock.SystemGuid.Attribute.PERSON_CHAT_POINTS.AsGuid();
            world.Platform.ClaimsInTurn( Claim( Points( Guid.NewGuid(), Cindy, 7 ) ), Claim( Points( Guid.NewGuid(), Cindy, 8 ) ) );
            Assert.IsFalse( world.Run().IsFailure );
            Assert.AreEqual( core, world.LastResentPointsAttributeGuid );
            world.PointsAttributeGuid = Guid.NewGuid();
            Assert.IsFalse( world.Run().IsFailure );
            CollectionAssert.AreEqual( new[] { core, world.PointsAttributeGuid.Value }, writes );
            Assert.AreEqual( 2, world.Platform.Resends );
        }

        [TestMethod]
        public void Points_TheJobAsksOncePerDestinationAndRetriesAfterALostAnswer()
        {
            var destination = Guid.NewGuid();
            var world = new World();
            Assert.IsFalse( world.Run().IsFailure );
            Assert.AreEqual( 0, world.Platform.Resends );

            world.PointsAttributeGuid = destination;
            world.ResolvePointsWriter = guid => ( personId, total ) => { };
            world.Platform.ResendFails = true;
            world.Platform.ClaimsInTurn( Claim( Event( Guid.NewGuid(), Payload( Pair( 1 ) ) ) ) );
            Assert.IsTrue( world.Run().IsFailure );
            Assert.AreEqual( 1, world.Sent.Count );
            Assert.IsNull( world.LastResentPointsAttributeGuid );
            Assert.AreEqual( 1, world.Platform.Resends );

            world.Platform.ResendFails = false;
            Assert.IsFalse( world.Run().IsFailure );
            Assert.AreEqual( destination, world.LastResentPointsAttributeGuid );
            Assert.AreEqual( 2, world.Platform.Resends );
            Assert.IsFalse( world.Run().IsFailure );
            Assert.AreEqual( 2, world.Platform.Resends );

            world.PointsAttributeGuid = Guid.NewGuid();
            Assert.IsFalse( world.Run().IsFailure );
            Assert.AreEqual( world.PointsAttributeGuid, world.LastResentPointsAttributeGuid );
            Assert.AreEqual( 3, world.Platform.Resends );
        }

        /// <summary>
        /// Totals that arrive while the chosen attribute is gone are kept nowhere, so the one used
        /// before it is owed them all when it is chosen again.
        /// </summary>
        [TestMethod]
        public void Points_TheAttributeUsedBeforeIsSentEverythingAgainAfterTotalsWereLost()
        {
            var first = Guid.NewGuid();
            var deleted = Guid.NewGuid();
            var world = new World
            {
                PointsAttributeGuid = first,
                ResolvePointsWriter = guid => guid == deleted ? ( Action<int, int> ) null : ( personId, total ) => { }
            };
            Assert.IsFalse( world.Run().IsFailure );
            Assert.AreEqual( 1, world.Platform.Resends );

            world.PointsAttributeGuid = deleted;
            world.Platform.ClaimsInTurn( Claim( Points( Guid.NewGuid(), Cindy, 7 ) ) );
            Assert.AreEqual( 1, world.Run().PointsHandled );

            world.PointsAttributeGuid = first;
            Assert.IsFalse( world.Run().IsFailure );
            Assert.AreEqual( 2, world.Platform.Resends );
        }

        [TestMethod]
        public void Points_NoAttributeDrainsAndADeletedAttributeWarnsWithoutBlockingTheQueue()
        {
            var world = new World { ResolvePointsWriter = guid => null };
            var id = Guid.NewGuid();
            var deleted = Guid.NewGuid();
            var mail = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim( Points( id, Guid.NewGuid(), 7 ) ),
                Claim( Points( deleted, Cindy, 7 ), Event( mail, Payload( Pair( 1 ) ) ) ) );
            Assert.IsFalse( world.Run().IsFailure );
            world.PointsAttributeGuid = Guid.NewGuid();
            var report = world.Run();
            StringAssert.Contains( report.Describe(), "Chat Points Person attribute" );
            StringAssert.Contains( report.Describe(), "Where Totals Are Kept" );
            Assert.IsFalse( report.IsFailure );
            Assert.AreEqual( 0, world.Platform.Resends );
            Assert.AreEqual( 1, report.PointsHandled );
            Assert.AreEqual( 1, world.Sent.Count );
            CollectionAssert.AreEqual( new[] { id.ToString(), deleted.ToString(), mail.ToString() }, world.Platform.AckedIds() );
        }

        [TestMethod]
        public void Points_RestoringTheSameAttributeRecoversTotalsDrainedWhileItWasMissing()
        {
            var destination = Guid.NewGuid();
            var world = new World { PointsAttributeGuid = destination, LastResentPointsAttributeGuid = destination };
            world.Platform.ClaimsInTurn( Claim( Points( Guid.NewGuid(), Cindy, 7 ) ) );
            Assert.AreEqual( 1, world.Run().PointsHandled );
            world.ResolvePointsWriter = guid => ( personId, total ) => { };
            Assert.IsFalse( world.Run().IsFailure );
            Assert.AreEqual( 1, world.Platform.Resends );
            Assert.AreEqual( destination, world.LastResentPointsAttributeGuid );
        }

        [TestMethod]
        public void Points_AnAttributeLookupExceptionRetriesOnlyPoints()
        {
            var world = new World { ResolvePointsWriter = guid => throw new InvalidOperationException() };
            var mail = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim( Points( Guid.NewGuid(), Cindy, 7 ), Event( mail, Payload( Pair( 1 ) ) ) ) );
            var report = world.Run();
            Assert.IsTrue( report.IsFailure );
            Assert.AreEqual( 1, report.Failed );
            Assert.AreEqual( 1, world.Sent.Count );
            CollectionAssert.AreEqual( new[] { mail.ToString() }, world.Platform.AckedIds() );
        }

        [TestMethod]
        public void Points_FailureDoesNotReportAnEmailSwitchChange()
        {
            var world = new World
            {
                ReadChatPageUrl = () => null,
                PointsAttributeGuid = Guid.NewGuid(),
                ResolvePointsWriter = guid => ( personId, total ) => throw new InvalidOperationException()
            };
            world.Platform.ClaimsInTurn( Claim( Points( Guid.NewGuid(), Cindy, 7 ) ) );

            var summary = world.Run().Describe();
            StringAssert.Contains( summary, "1 claimed" );
            StringAssert.Contains( summary, "1 failed." );
            StringAssert.Contains( summary, "Missed message emails are off" );
        }

        [TestMethod]
        public void Points_OnlyTheBadRowsRetryAndMailStillGoes()
        {
            var written = new List<int>();
            var world = new World
            {
                PointsAttributeGuid = Guid.NewGuid(),
                ResolvePointsWriter = guid => ( personId, total ) =>
                {
                    if ( personId == 2 )
                    {
                        throw new InvalidOperationException();
                    }

                    written.Add( personId );
                }
            };
            var first = Guid.NewGuid();
            var last = Guid.NewGuid();
            var mail = Guid.NewGuid();
            world.Platform.ClaimsInTurn( Claim(
                Points( first, Cindy, 7 ), Points( Guid.NewGuid(), Ted, 3 ), Points( Guid.NewGuid(), Guid.NewGuid(), 4 ),
                Points( Guid.NewGuid(), Cindy, -1 ), Points( last, Ann, 9 ), Event( mail, Payload( Pair( 1 ) ) ) ) );

            var report = world.Run();
            Assert.AreEqual( 3, report.Failed );
            Assert.AreEqual( 1, world.Sent.Count );
            CollectionAssert.AreEqual( new[] { 1, 3 }, written );
            CollectionAssert.AreEqual( new[] { first.ToString(), last.ToString(), mail.ToString() }, world.Platform.AckedIds() );
        }

        private static JObject ReportedPayload()
        {
            return new JObject
            {
                ["case_id"] = 123,
                ["subject_kind"] = "message"
            };
        }

        /// <summary>
        /// The platform's answer for case 123: two reports of a message, each with a note and a
        /// snapshot holding the message's text and its author's name.
        /// </summary>
        private static string CaseAnswer( Guid subject, Guid channel, string status = "open" )
        {
            var snapshot = new JArray( new JObject
            {
                ["id"] = 9,
                ["body"] = "the pastor's private note",
                ["sender_nick_name"] = "Ted",
                ["sender_last_name"] = "Decker",
                ["created_at"] = LastAt
            } );

            return new JObject
            {
                ["case"] = new JObject
                {
                    ["id"] = 123,
                    ["subject_kind"] = "message",
                    ["message_id"] = 9,
                    ["channel_id"] = channel.ToString(),
                    ["subject_alias"] = subject.ToString(),
                    ["status"] = status,
                    ["opened_at"] = LastAt,
                    ["resolved_at"] = null,
                    ["resolved_by"] = null,
                    ["source"] = "report",
                    ["snapshot"] = null
                },
                ["reports"] = new JArray(
                    new JObject { ["reporter"] = Cindy.ToString(), ["reason"] = "harassment", ["note"] = "Ted was cruel", ["snapshot"] = snapshot, ["created_at"] = LastAt },
                    new JObject { ["reporter"] = Ann.ToString(), ["reason"] = "spam", ["note"] = null, ["snapshot"] = snapshot, ["created_at"] = LastAt } ),
                ["events"] = new JArray()
            }.ToString( Formatting.None );
        }

        private static string Claim( params JObject[] events )
        {
            return new JArray( events ).ToString( Formatting.None );
        }

        /// <summary>
        /// One church's Rock and its platform: Cindy, who missed the messages, the people who wrote,
        /// the channel, the template, and a platform that answers claims from a script.
        /// </summary>
        private sealed class World
        {
            public World()
            {
                RockContext = MockDatabaseHelper.CreateRockContextMock().Object;

                RockContext.Set<DefinedValue>().Add( new DefinedValue
                {
                    Id = InactiveRecordStatusValueId,
                    Guid = Guid.Parse( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE )
                } );

                Cindy = AddPerson( CindyPersonId, Cindy_, "Cindy", "Decker", "cindy@example.org", out var cindyAlias );
                CindyAlias = cindyAlias;
                AddPerson( 2, Ted, "Ted", "Decker", "ted@example.org", out _ );
                AddPerson( 3, Ann, "Ann", "Marble", "ann@example.org", out _ );
                AddPerson( 4, Hidden, "Hidden", "Person", "hidden@example.org", out _ );
                AddPerson( 5, Pete, "Pete", "Lane", "pete@example.org", out _ );

                RockContext.Set<Rock.Model.Group>().Add( new Rock.Model.Group { Id = 20, Guid = SmallGroupLeaders, Name = "Small Group Leaders", GroupTypeId = 1 } );

                Template = new SystemCommunication
                {
                    Id = 30,
                    Guid = Guid.Parse( Rock.SystemGuid.SystemCommunication.CHAT_MISSED_MESSAGES ),
                    Title = "Chat Missed Messages",
                    IsActive = true,
                    From = string.Empty,
                    Subject = "{{ MissedChat.Subject }}",
                    Body = "{{ MissedChat.Heading }}"
                };
                RockContext.Set<SystemCommunication>().Add( Template );

                CaseTemplate = new SystemCommunication
                {
                    Id = 31,
                    Guid = Guid.Parse( Rock.SystemGuid.SystemCommunication.CHAT_CASE_OPENED ),
                    Title = "Chat Report Needs Review",
                    IsActive = true,
                    From = string.Empty,
                    Subject = "A chat report needs review",
                    Body = "{{ ChatCase.Reasons }}"
                };
                RockContext.Set<SystemCommunication>().Add( CaseTemplate );

                RockContext.Set<GroupType>().Add( new GroupType { Id = 40, Guid = Guid.Parse( Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE ) } );
                RockContext.Set<Rock.Model.Group>().Add( new Rock.Model.Group { Id = 21, Guid = Guid.Parse( Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS ), Name = "Chat Administrators", GroupTypeId = 1, IsActive = true } );

                Platform = new FakePlatform( Steps );
            }

            private static Guid Cindy_ => ChatPlatformEventHelperTests.Cindy;

            public RockContext RockContext { get; }

            public Person Cindy { get; }

            public PersonAlias CindyAlias { get; }

            public SystemCommunication Template { get; }

            public SystemCommunication CaseTemplate { get; }

            /// <summary>
            /// Whether a person may open the case pages; everyone unless a test says otherwise.
            /// </summary>
            public Func<Person, RockContext, bool> MayReadCases { get; set; } = ( person, rockContext ) => true;

            /// <summary>
            /// Whether a person may see the page that holds chat; everyone unless a test says otherwise.
            /// </summary>
            public Func<Person, RockContext, bool> MayOpenChatPage { get; set; } = ( person, rockContext ) => true;

            private int _nextMemberId = 500;

            /// <summary>
            /// Makes these people active members of Chat Administrators.
            /// </summary>
            public void AddChatAdministrators( params Guid[] aliasGuids )
            {
                foreach ( var aliasGuid in aliasGuids )
                {
                    var alias = RockContext.Set<PersonAlias>().Single( a => a.Guid == aliasGuid );
                    RockContext.Set<GroupMember>().Add( new GroupMember { Id = _nextMemberId++, GroupId = 21, PersonId = alias.PersonId, Person = alias.Person, GroupMemberStatus = GroupMemberStatus.Active } );
                }
            }

            /// <summary>
            /// A direct message or group conversation of this many people, under the name given.
            /// </summary>
            public void AddConversation( Guid guid, string name, int people )
            {
                RockContext.Set<Rock.Model.Group>().Add( new Rock.Model.Group { Id = 22, Guid = guid, Name = name, GroupTypeId = 40 } );

                for ( var i = 0; i < people; i++ )
                {
                    RockContext.Set<GroupMember>().Add( new GroupMember { Id = _nextMemberId++, GroupId = 22, PersonId = i + 1, GroupMemberStatus = GroupMemberStatus.Active } );
                }
            }

            public Guid? PointsAttributeGuid { get; set; }

            public Guid? LastResentPointsAttributeGuid { get; set; }

            /// <summary>
            /// The setting the handled ids are stored in, which outlives a restart.
            /// </summary>
            public string StoredHandledIds { get; set; }

            public int HandledIdsSaves { get; private set; }

            public bool SaveHandledIdsThrows { get; set; }

            public Func<Guid, Action<int, int>> ResolvePointsWriter { get; set; } = guid => null;

            /// <summary>
            /// Which rooms the person may still see: all of them, unless a test closes some.
            /// </summary>
            public Func<IReadOnlyCollection<Guid>, HashSet<Guid>> RoomsOpenTo { get; set; } = rooms => new HashSet<Guid>( rooms );

            public FakePlatform Platform { get; }

            public List<string> Steps { get; } = new List<string>();

            public List<RockEmailMessage> Sent { get; } = new List<RockEmailMessage>();

            public bool SendSucceeds { get; set; } = true;

            /// <summary>
            /// The one address the mail server refuses, or null for none.
            /// </summary>
            public string RefusedAddress { get; set; }

            public int SentTo( string address )
            {
                return Sent.Count( m => m.GetRecipients().Single().To == address );
            }

            public bool SendThrows { get; set; }

            public string SendFailureText { get; set; } = "the mail server refused";

            public ILogger Logger { get; set; } = new RecordingLogger();

            /// <summary>
            /// The chat page's address as the switch reads it before each page's claim; null while
            /// missed chat emails are off.
            /// </summary>
            public Func<string> ReadChatPageUrl { get; set; } = () => ChatPage;

            public int? MinimumAge { get; set; }

            public string OrganizationEmail { get; set; } = "office@church.example.org";

            public List<string> SafeSenderDomains { get; } = new List<string> { "church.example.org" };

            // 9:00 AM in Phoenix on the day of every event's last message.
            public Func<DateTime> Clock { get; set; } = () => new DateTime( 2026, 11, 28, 16, 0, 0, DateTimeKind.Utc );

            /// <summary>
            /// Whether chat is open by the settings as saved when an email is about to go.
            /// </summary>
            public bool IsChatOpen { get; set; } = true;

            public ChatPlatformEventHelper.RunReport Run()
            {
                var configuration = new ChatPlatformConfiguration
                {
                    TenantId = Guid.Parse( "11111111-1111-4111-8111-111111111111" ),
                    IsWanted = true,
                    IsDoorOpen = true,
                    ProjectUrl = ProjectUrl,
                    PublishableKey = "sb_publishable_test"
                };

                using ( var client = new PlatformClient( configuration, Platform ) { PlatformToken = "stub.platform.token" } )
                {
                    return ChatPlatformEventHelper.Run( RockContext, client, new DeliveryOptions
                    {
                        PointsAttributeGuid = PointsAttributeGuid,
                        LastResentPointsAttributeGuid = LastResentPointsAttributeGuid,
                        RememberPointsResend = guid => LastResentPointsAttributeGuid = guid,
                        ReadHandledIds = () => StoredHandledIds,
                        SaveHandledIds = value =>
                        {
                            if ( SaveHandledIdsThrows )
                            {
                                throw new InvalidOperationException( "the database could not be reached" );
                            }

                            HandledIdsSaves++;
                            StoredHandledIds = value;
                        },
                        ResolvePointsWriter = ResolvePointsWriter,
                        ReadChatPageUrl = ReadChatPageUrl,
                        ReadCasePageUrl = caseId => "https://church.example.org/communications/chat-reports/" + caseId,
                        MayReadCases = MayReadCases,
                        MayOpenChatPage = MayOpenChatPage,
                        ReadRoomsOpenTo = ( rockContext, personId, rooms ) => RoomsOpenTo( rooms ),
                        TimeZone = Phoenix,
                        MinimumAge = MinimumAge,
                        OrganizationEmail = OrganizationEmail,
                        SafeSenderDomains = SafeSenderDomains,
                        Clock = Clock,
                        Logger = Logger,
                        IsChatOpen = () => IsChatOpen,
                        Send = message =>
                        {
                            Steps.Add( "send" );

                            if ( SendThrows )
                            {
                                throw new InvalidOperationException( SendFailureText );
                            }

                            var isTaken = SendSucceeds && message.GetRecipients().Single().To != RefusedAddress;
                            if ( isTaken )
                            {
                                Sent.Add( message );
                            }

                            return isTaken;
                        }
                    } );
                }
            }

            private Person AddPerson( int id, Guid aliasGuid, string nickName, string lastName, string email, out PersonAlias alias )
            {
                var person = new Person
                {
                    Id = id,
                    NickName = nickName,
                    FirstName = nickName,
                    LastName = lastName,
                    Email = email,
                    IsEmailActive = true,
                    EmailPreference = EmailPreference.EmailAllowed,
                    RecordStatusValueId = 1,
                    PrimaryAliasGuid = aliasGuid
                };

                alias = new PersonAlias { Id = id + 100, Guid = aliasGuid, PersonId = id, Person = person };

                RockContext.Set<Person>().Add( person );
                RockContext.Set<PersonAlias>().Add( alias );

                return person;
            }
        }

        /// <summary>
        /// The platform's two event calls: claims answered from a script, acknowledgements recorded.
        /// </summary>
        private sealed class FakePlatform : HttpMessageHandler
        {
            private readonly List<string> _steps;

            private readonly Queue<string> _claims = new Queue<string>();

            public FakePlatform( List<string> steps )
            {
                _steps = steps;
            }

            public List<string> Claims { get; } = new List<string>();

            public List<string> Acks { get; } = new List<string>();

            /// <summary>
            /// What a read of a case answers, or null for a call that fails.
            /// </summary>
            public string CaseAnswer { get; set; }

            /// <summary>
            /// How many reads of a case fail before the rest are answered.
            /// </summary>
            public int CaseReadsThatFail { get; set; }

            public List<string> CaseReads { get; } = new List<string>();

            public bool AckFails { get; set; }

            public bool ResendFails { get; set; }

            public int Resends { get; private set; }

            public void ClaimsInTurn( params string[] answers )
            {
                foreach ( var answer in answers )
                {
                    _claims.Enqueue( answer );
                }
            }

            public string[] AckedIds()
            {
                return Acks
                    .Where( body => body != null )
                    .SelectMany( body => JObject.Parse( body )["p_event_ids"].Select( id => ( string ) id ) )
                    .ToArray();
            }

            protected override Task<HttpResponseMessage> SendAsync( HttpRequestMessage request, CancellationToken cancellationToken )
            {
                var body = request.Content?.ReadAsStringAsync().Result;
                var path = request.RequestUri.AbsolutePath;

                if ( path.EndsWith( "/rpc/chat_rock_points_setting" ) && body == "{\"p_resend\":true}" )
                {
                    Resends++;
                    return Task.FromResult( ResendFails ? Answer( HttpStatusCode.BadGateway, "{}" ) : Answer( HttpStatusCode.OK, "{\"enabled\":true}" ) );
                }

                if ( path.EndsWith( "/rpc/chat_rock_events_claim" ) )
                {
                    _steps.Add( "claim" );
                    Claims.Add( body );

                    return Task.FromResult( Answer( HttpStatusCode.OK, _claims.Count > 0 ? _claims.Dequeue() : "[]" ) );
                }

                if ( path.EndsWith( "/rpc/chat_rock_events_ack" ) )
                {
                    _steps.Add( "ack" );

                    if ( AckFails )
                    {
                        return Task.FromResult( Answer( HttpStatusCode.BadGateway, "bad gateway" ) );
                    }

                    Acks.Add( body );
                    return Task.FromResult( Answer( HttpStatusCode.OK, "{\"acked\":1}" ) );
                }

                if ( path.EndsWith( "/rpc/chat_rock_case" ) )
                {
                    _steps.Add( "case" );
                    CaseReads.Add( body );

                    return Task.FromResult( CaseAnswer == null || CaseReads.Count <= CaseReadsThatFail ? Answer( HttpStatusCode.BadGateway, "bad gateway" ) : Answer( HttpStatusCode.OK, CaseAnswer ) );
                }

                return Task.FromResult( Answer( HttpStatusCode.NotFound, "{}" ) );
            }

            private static HttpResponseMessage Answer( HttpStatusCode code, string body )
            {
                return new HttpResponseMessage( code ) { Content = new StringContent( body, System.Text.Encoding.UTF8, "application/json" ) };
            }
        }

        /// <summary>
        /// A logger that keeps every line as written, its values filled in.
        /// </summary>
        private sealed class RecordingLogger : ILogger
        {
            public List<string> Lines { get; } = new List<string>();

            public IDisposable BeginScope<TState>( TState state )
            {
                return null;
            }

            public bool IsEnabled( LogLevel logLevel )
            {
                return true;
            }

            public void Log<TState>( LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter )
            {
                Lines.Add( formatter( state, exception ) + ( exception == null ? string.Empty : " " + exception ) );
            }
        }

        #endregion Support
    }
}
