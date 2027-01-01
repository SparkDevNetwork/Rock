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
using System.Net;

using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks;
using Rock.Blocks.Group;
using Rock.Configuration;
using Rock.Data;
using Rock.Data.Migrations;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Group.GroupMemberDetail;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

using Authorization = Rock.Security.Authorization;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks;

/// <summary>
/// What Chat Administrators who are not staff may open in Rock: the Chat Bots page, and the page that
/// bans a person from chat, which lets them into no other group.
/// </summary>
[TestClass]
public class ChatAdministratorPagesTests : DatabaseTestsBase
{
    [TestMethod]
    [DataRow( SystemGuid.Page.CHAT_BOTS )]
    [DataRow( SystemGuid.Page.CHAT_BAN )]
    public void ChatAdministratorsMayOpenThePageAndNobodyElseGainsIt( string pageGuid )
    {
        using var scene = new ChatDoorScene();
        var chatAdministrator = scene.AddChatPerson( "Cleo" );
        scene.MakeChatAdministrator( chatAdministrator );
        var staff = scene.Fixture.AddPerson( "Staff" );
        scene.Fixture.AddMember( SystemGuid.Group.GROUP_STAFF_MEMBERS.AsGuid(), staff );
        var member = scene.AddChatPerson( "Mia" );
        Authorization.Clear();

        var page = PageCache.Get( pageGuid.AsGuid() );
        Assert.IsNotNull( page, "the page is there" );
        string Rights( Person person ) => string.Join( " ", new[] { Authorization.VIEW, Authorization.EDIT, Authorization.ADMINISTRATE }.Where( a => page.IsAuthorized( a, person ) ) );

        Assert.AreEqual( "View", Rights( scene.Person( chatAdministrator ) ) );
        Assert.AreEqual( "", Rights( scene.Person( staff ) ) );
        Assert.AreEqual( "", Rights( scene.Person( member ) ) );
        Assert.AreEqual( "", Rights( null ) );

        using var context = new RockContext();
        Assert.AreEqual( "View Edit Administrate", Rights( ChatSyncProjectionFixture.RockAdministrator( context ) ) );
    }

    /// <summary>
    /// The right is on the Chat Ban List alone, and no wider than who is on it.
    /// </summary>
    [TestMethod]
    public void ChatAdministratorsManageWhoIsOnTheChatBanListAndNothingElse()
    {
        using var scene = new ChatDoorScene();
        var chatAdministrator = scene.AddChatPerson( "Cleo" );
        scene.MakeChatAdministrator( chatAdministrator );
        var staff = scene.Fixture.AddPerson( "Staff" );
        scene.Fixture.AddMember( SystemGuid.Group.GROUP_STAFF_MEMBERS.AsGuid(), staff );
        var member = scene.AddChatPerson( "Mia" );
        Authorization.Clear();

        using var context = new RockContext();
        string Rights( string groupGuid, Person person )
        {
            var group = new GroupService( context ).Get( groupGuid.AsGuid() );
            return string.Join( " ", new[] { Authorization.VIEW, Authorization.EDIT, Authorization.MANAGE_MEMBERS, Authorization.ADMINISTRATE }.Where( a => group.IsAuthorized( a, person ) ) );
        }

        var cleo = scene.Person( chatAdministrator );
        Assert.AreEqual( "ManageMembers", Rights( SystemGuid.Group.GROUP_CHAT_BAN_LIST, cleo ) );
        Assert.AreEqual( "", Rights( SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS, cleo ), "they make nobody else one" );
        Assert.AreEqual( "", Rights( SystemGuid.Group.GROUP_ADMINISTRATORS, cleo ) );
        Assert.AreEqual( "", Rights( SystemGuid.Group.GROUP_CHAT_DIRECT_MESSAGES, cleo ) );

        Assert.AreEqual( "View", Rights( SystemGuid.Group.GROUP_CHAT_BAN_LIST, scene.Person( staff ) ), "as before" );
        Assert.AreEqual( "", Rights( SystemGuid.Group.GROUP_CHAT_BAN_LIST, scene.Person( member ) ) );
        Assert.AreEqual( "", Rights( SystemGuid.Group.GROUP_CHAT_BAN_LIST, null ) );
    }

    [TestMethod]
    public void AChatAdministratorBansThroughThePageAndOnlyFromChat()
    {
        using var scene = new ChatDoorScene();
        var chatAdministrator = scene.AddChatPerson( "Cleo" );
        scene.MakeChatAdministrator( chatAdministrator );
        var reported = scene.AddChatPerson( "Rex" );
        var room = scene.AddPrivateRoom( "Greeters" );
        Authorization.Clear();

        Assert.AreEqual( HttpStatusCode.OK, Ban( scene, chatAdministrator, SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), reported ) );
        Assert.AreEqual( 1, scene.Memberships( SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), reported ).Count, "they are on the list" );

        // The page answers for no other group, whatever its address names.
        foreach ( var other in new[] { room, SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS.AsGuid() } )
        {
            Assert.IsNull( Ban( scene, chatAdministrator, other, reported ), "the page opened another group" );
            Assert.AreEqual( 0, scene.Memberships( other, reported ).Count );
        }

        var member = scene.AddChatPerson( "Mia" );
        Assert.IsNull( Ban( scene, member, SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), chatAdministrator ), "a member bans nobody" );
        Assert.AreEqual( 0, scene.Memberships( SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid(), chatAdministrator ).Count );
    }

    /// <summary>
    /// The page bans and nothing else. Its block also shows how to reach a member, writes to them from
    /// any address and moves them to another group, and a call made by hand asks it for all of that.
    /// </summary>
    [TestMethod]
    public void TheBanPageGivesNoContactDetailsAndSendsAndMovesNothing()
    {
        using var scene = new ChatDoorScene();
        var chatAdministrator = scene.AddChatPerson( "Cleo" );
        scene.MakeChatAdministrator( chatAdministrator );
        var reported = scene.AddChatPerson( "Rex" );
        using ( var rockContext = new RockContext() )
        {
            var person = new PersonService( rockContext ).Get( reported );
            person.Email = "private@example.org";
            person.IsEmailActive = true;
            person.PhoneNumbers.Add( new PhoneNumber
            {
                Number = "6235550123",
                CountryCode = "1",
                IsMessagingEnabled = true,
                NumberTypeValueId = DefinedValueCache.GetId( SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE.AsGuid() )
            } );
            rockContext.SaveChanges();
        }

        Authorization.Clear();
        var banList = SystemGuid.Group.GROUP_CHAT_BAN_LIST.AsGuid();
        Assert.AreEqual( HttpStatusCode.OK, Ban( scene, chatAdministrator, banList, reported ) );

        using var context = new RockContext();
        var member = new GroupMemberService( context ).Queryable().Single( m => m.Group.Guid == banList && m.PersonId == reported );
        GroupMemberDetail Block() => BanBlock( context, chatAdministrator, banList, member.IdKey, reported );

        var box = ( DetailBlockBox<GroupMemberBag, GroupMemberDetailOptionsBag> ) Block().GetObsidianBlockInitialization();
        Assert.IsTrue( box.IsEditable, "they may still change the ban" );
        Assert.IsFalse( box.Options.IsCommunicationButtonShown );
        Assert.IsFalse( box.Options.IsMoveButtonShown );
        Assert.IsTrue( box.Options.AreRequirementsHidden );

        var email = new SendCommunicationRequestBag { GroupMemberIdKey = member.IdKey, FromEmail = "pastor@example.org", Subject = "Hello", Message = "Hello" };
        var sms = new SendCommunicationRequestBag { GroupMemberIdKey = member.IdKey, IsSms = true, Message = "Hello" };
        var refusals = new Dictionary<string, BlockActionResult>
        {
            ["how to reach them"] = Block().GetCommunicationOptions( member.IdKey ),
            ["an email"] = Block().SendCommunication( email ),
            ["a text message"] = Block().SendCommunication( sms ),
            ["where to move them"] = Block().GetMoveGroupMemberOptions( member.IdKey, null ),
            ["a move"] = Block().MoveGroupMember( new MoveGroupMemberRequestBag { GroupMemberIdKey = member.IdKey } )
        };

        foreach ( var refusal in refusals )
        {
            Assert.AreEqual( HttpStatusCode.BadRequest, refusal.Value.StatusCode, refusal.Key );
            StringAssert.Contains( refusal.Value.Error, "not enabled", refusal.Key + ": refused by the page, whoever asks" );
        }

        // What is left to them: who is on the list, and nothing of how to reach anybody.
        var said = box.ToJson() + Block().RefreshRequirements( member.IdKey, null, member.GroupRoleId ).Content.ToJson();
        Assert.IsFalse( said.Contains( "private@example.org" ) || said.Contains( "5550123" ) || said.Contains( "555-0123" ), "a contact detail was shown" );
    }

    /// <summary>
    /// An organization that updates gets what a new one has, once, and keeps rules of its own.
    /// </summary>
    [TestMethod]
    public void AnUpdatingRockGetsTheRulesAndThePageOnceAndKeepsItsOwn()
    {
        const string bots = "[EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Page') AND [EntityId] = (SELECT [Id] FROM [Page] WHERE [Guid] = '" + SystemGuid.Page.CHAT_BOTS + "')";
        const string banList = "[EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Group') AND [EntityId] = (SELECT [Id] FROM [Group] WHERE [Guid] = '" + SystemGuid.Group.GROUP_CHAT_BAN_LIST + "')";
        const string page = "[EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Page') AND [EntityId] = (SELECT [Id] FROM [Page] WHERE [Guid] = '" + SystemGuid.Page.CHAT_BAN + "')";

        var settings = new SqlConnectionStringBuilder( RockApp.Current.InitializationSettings.ConnectionString ) { TrustServerCertificate = true };
        using var connection = new SqlConnection( settings.ConnectionString );
        connection.Open();
        using var transaction = connection.BeginTransaction();
        var migration = new LetChatAdministratorsBanAndOpenBots { Connection = connection, Transaction = transaction };
        string Rules( string where ) => migration.SqlScalar( $@"
SELECT STRING_AGG( CONCAT( a.[Action], ' ', a.[Order], ' ', a.[AllowOrDeny], ' ', ISNULL( g.[Name], CAST( a.[SpecialRole] AS varchar(9) ) ) ), ', ' ) WITHIN GROUP ( ORDER BY a.[Action], a.[Order] )
FROM [Auth] a LEFT JOIN [Group] g ON g.[Id] = a.[GroupId] WHERE {where}" ) as string;
        int Pages() => ( int ) migration.SqlScalar( $"SELECT COUNT(*) FROM [Page] p JOIN [Block] b ON b.[PageId] = p.[Id] WHERE p.[Guid] = '{SystemGuid.Page.CHAT_BAN}'" );
        string Settings() => migration.SqlScalar( $@"
SELECT STRING_AGG( CONCAT( a.[Key], ' ', v.[Value] ), ', ' ) WITHIN GROUP ( ORDER BY a.[Key] )
FROM [AttributeValue] v JOIN [Attribute] a ON a.[Id] = v.[AttributeId] JOIN [EntityType] e ON e.[Id] = a.[EntityTypeId] AND e.[Name] = 'Rock.Model.Block'
JOIN [Block] b ON b.[Id] = v.[EntityId] AND a.[EntityTypeQualifierColumn] = 'BlockTypeId' AND a.[EntityTypeQualifierValue] = CAST( b.[BlockTypeId] AS varchar(9) )
JOIN [Page] p ON p.[Id] = b.[PageId] WHERE p.[Guid] = '{SystemGuid.Page.CHAT_BAN}'" ) as string;
        string All() => string.Join( " | ", Rules( bots ), Rules( banList ), Rules( page ), Pages(), Settings() );
        void Clear()
        {
            migration.Sql( $"DELETE FROM [Auth] WHERE ( {bots} ) OR ( {banList} ) OR ( {page} )" );
            migration.Sql( $"DELETE FROM [Block] WHERE [PageId] = (SELECT [Id] FROM [Page] WHERE [Guid] = '{SystemGuid.Page.CHAT_BAN}'); DELETE FROM [PageRoute] WHERE [PageId] = (SELECT [Id] FROM [Page] WHERE [Guid] = '{SystemGuid.Page.CHAT_BAN}'); DELETE FROM [Page] WHERE [Guid] = '{SystemGuid.Page.CHAT_BAN}'" );
        }

        var shipped = All();
        Assert.AreEqual( "View 0 A APP - Chat Administrators | ManageMembers 0 A APP - Chat Administrators | Edit 0 A RSR - Rock Administration, Edit 1 D 1 | 1 | AllowSelectingFrom False, AreRequirementsPubliclyHidden True, EnableCommunications False, EnableSMS False, ShowMoveToOtherGroup False", shipped );

        migration.Up();
        Assert.AreEqual( shipped, All(), "a second run adds nothing" );

        Clear();
        migration.Up();
        Assert.AreEqual( shipped, All(), "a Rock without them gets them" );

        Clear();
        migration.Sql( $"INSERT INTO [Auth] ([EntityTypeId], [EntityId], [Order], [Action], [AllowOrDeny], [SpecialRole], [Guid]) SELECT (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Group'), [Id], 0, 'ManageMembers', 'D', 1, NEWID() FROM [Group] WHERE [Guid] = '{SystemGuid.Group.GROUP_CHAT_BAN_LIST}'" );
        migration.Up();
        Assert.AreEqual( "ManageMembers 0 D 1", Rules( banList ), "an organization's own rule stays, alone" );
    }

    /// <summary>
    /// Opens a new member of a group with a person chosen, on the page's own block, and saves it.
    /// </summary>
    /// <returns>The answer, or null where the block shows them nothing and refuses the save.</returns>
    private static HttpStatusCode? Ban( ChatDoorScene scene, int viewerId, Guid groupGuid, int personId )
    {
        using var context = new RockContext();
        GroupMemberDetail Block() => BanBlock( context, viewerId, groupGuid, "0", personId );

        var box = ( DetailBlockBox<GroupMemberBag, GroupMemberDetailOptionsBag> ) Block().GetObsidianBlockInitialization();
        var isOpen = box.ErrorMessage == null && box.IsEditable;
        var bag = box.Entity ?? new GroupMemberBag();
        bag.Person = new ListItemBag { Value = scene.Alias( personId ).ToString() };
        if ( !isOpen )
        {
            var type = GroupTypeCache.Get( new GroupService( context ).Get( groupGuid ).GroupTypeId );
            bag.GroupRoleId = type.DefaultGroupRoleId.Value;
            bag.GroupMemberStatus = GroupMemberStatus.Active;
        }

        var saved = Block().Save( new ValidPropertiesBox<GroupMemberBag>
        {
            Bag = bag,
            ValidProperties = new List<string> { nameof( GroupMemberBag.Person ), nameof( GroupMemberBag.GroupRoleId ), nameof( GroupMemberBag.GroupMemberStatus ) }
        }, false, false );

        Assert.AreEqual( isOpen, saved.StatusCode == HttpStatusCode.OK, "what the screen offers and what a save does differ: " + saved.Error );

        return isOpen ? saved.StatusCode : ( HttpStatusCode? ) null;
    }

    /// <summary>
    /// The Ban from Chat page's own block, as one request of this viewer's finds it.
    /// </summary>
    private static GroupMemberDetail BanBlock( RockContext context, int viewerId, Guid groupGuid, string memberKey, int personId )
    {
        var page = PageCache.Get( SystemGuid.Page.CHAT_BAN.AsGuid() );
        Assert.IsNotNull( page, "the page is there" );

        var request = ChatSyncProjectionFixture.RequestFor( new PersonService( context ).Get( viewerId ) );
        request.SetPageParameters( new Dictionary<string, string>
        {
            ["GroupMemberId"] = memberKey,
            ["GroupId"] = Rock.Utility.IdHasher.Instance.GetHash( new GroupService( context ).Get( groupGuid ).Id ),
            ["PersonId"] = Rock.Utility.IdHasher.Instance.GetHash( personId )
        } );

        return new GroupMemberDetail { RockContext = context, RequestContext = request, BlockCache = page.Blocks.Single( b => b.BlockType.Guid == SystemGuid.BlockType.GROUPS_GROUP_MEMBER_DETAIL.AsGuid() ), PageCache = page };
    }
}
