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
using System.Threading;

using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks.Group;
using Rock.Configuration;
using Rock.Data;
using Rock.Data.Migrations;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.Core.Blocks;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks;

/// <summary>
/// Who may see in Rock that two people have a conversation: the people in it and Rock's own
/// administrators, never the staff who may see any other group.
/// </summary>
[TestClass]
public class DirectMessageGroupSecurityTests : DatabaseTestsBase
{
    [TestMethod]
    public void OnlyAdministratorsSeeAConversationInAPersonsHistoryAndAmongTheGroups()
    {
        using var scene = new ChatDoorScene();
        var ada = scene.AddGrownUp( "Ada" );
        var bo = scene.AddGrownUp( "Bo" );
        var conversation = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;
        var staff = scene.Fixture.AddPerson( "Staff" );
        scene.Fixture.AddMember( SystemGuid.Group.GROUP_STAFF_MEMBERS.AsGuid(), staff );
        Authorization.Clear();

        var groupId = scene.Group( conversation ).Id;
        var groupEntityTypeId = EntityTypeCache.GetId<Rock.Model.Group>().Value;
        bool IsLogged()
        {
            using var context = new RockContext();
            return new HistoryService( context ).Queryable().Any( h => h.EntityId == ada && h.RelatedEntityTypeId == groupEntityTypeId && h.RelatedEntityId == groupId );
        }

        Assert.IsTrue( SpinWait.SpinUntil( IsLogged, TimeSpan.FromSeconds( 30 ) ), "Rock did not write the person's history" );

        int administrator;
        using ( var context = new RockContext() )
        {
            administrator = ChatSyncProjectionFixture.RockAdministrator( context ).Id;
        }

        Assert.IsTrue( HistoryLogTests.LinesFor( ada, administrator ).Contains( ChatDoorNames.DirectMessage ), "an administrator sees it" );
        Assert.IsNotNull( MembersOf( groupId, administrator ) );

        Assert.IsFalse( HistoryLogTests.LinesFor( ada, staff ).Contains( ChatDoorNames.DirectMessage ), "a staff member reads in the history that the person has a conversation" );
        Assert.IsNull( MembersOf( groupId, staff ), "a staff member lists who is in a conversation" );
    }

    /// <summary>
    /// The people in a conversation see its group through their role in it, whatever its parent
    /// says, and nobody but an administrator edits it there: chat changes it through its own doors.
    /// </summary>
    [TestMethod]
    public void APersonInAConversationStillSeesItsGroup()
    {
        using var scene = new ChatDoorScene();
        var ada = scene.AddGrownUp( "Ada" );
        var bo = scene.AddGrownUp( "Bo" );
        var staff = scene.Fixture.AddPerson( "Staff" );
        scene.Fixture.AddMember( SystemGuid.Group.GROUP_STAFF_MEMBERS.AsGuid(), staff );
        var chatAdministrator = scene.AddChatPerson( "Cleo" );
        scene.MakeChatAdministrator( chatAdministrator );
        var conversation = scene.Start( ada, scene.Alias( bo ) ).ChannelGuid.Value;

        // A church may let its staff manage the members of every group.
        using var context = new RockContext();
        var everyGroup = new Auth { EntityTypeId = EntityTypeCache.GetId<Rock.Model.Group>().Value, EntityId = 0, Action = Authorization.MANAGE_MEMBERS, AllowOrDeny = "A", GroupId = GroupCache.GetId( SystemGuid.Group.GROUP_STAFF_MEMBERS.AsGuid() ) };
        new AuthService( context ).Add( everyGroup );
        context.SaveChanges();
        using var restore = new Restore( () =>
        {
            new AuthService( context ).Delete( everyGroup );
            context.SaveChanges();
            Authorization.Clear();
        } );
        Authorization.Clear();

        var group = new GroupService( context ).Get( conversation );
        string Rights( Person person ) => string.Join( " ", new[] { Authorization.VIEW, Authorization.EDIT, Authorization.MANAGE_MEMBERS }.Where( a => group.IsAuthorized( a, person ) ) );

        Assert.AreEqual( "View Edit ManageMembers", Rights( ChatSyncProjectionFixture.RockAdministrator( context ) ) );
        Assert.AreEqual( "View", Rights( scene.Person( ada ) ) );
        Assert.AreEqual( "View", Rights( scene.Person( bo ) ) );
        Assert.IsTrue( new GroupService( context ).Get( scene.AddPrivateRoom( "Greeters" ) ).IsAuthorized( Authorization.MANAGE_MEMBERS, scene.Person( staff ) ), "the right is there for any other group" );
        Assert.AreEqual( "", Rights( scene.Person( staff ) ), "but not to let oneself into a conversation" );
        Assert.AreEqual( "", Rights( scene.Person( chatAdministrator ) ) );
        Assert.AreEqual( "", Rights( null ) );
    }

    [TestMethod]
    public void AnUpdatingRockGetsTheRulesOnceAndKeepsItsOwn()
    {
        using var scene = new MigrationScene();
        var rules = scene.Rules();
        Assert.AreEqual( "Edit 0 A Administrators, Edit 1 D 1, ManageMembers 0 A Administrators, ManageMembers 1 D 1, View 0 A Administrators, View 1 D 1", rules, "a new Rock has them" );

        scene.Migration.Up();
        Assert.AreEqual( rules, scene.Rules(), "a second run adds nothing" );

        scene.Clear();
        scene.Migration.Up();
        Assert.AreEqual( rules, scene.Rules(), "a Rock without them gets them" );

        scene.Clear();
        scene.AddRule( "View" );
        scene.Migration.Up();
        Assert.AreEqual( "Edit 0 A Administrators, Edit 1 D 1, ManageMembers 0 A Administrators, ManageMembers 1 D 1, View 0 A 1", scene.Rules(), "an organization's own rule stays, alone" );
    }

    /// <summary>
    /// Puts something back when disposed.
    /// </summary>
    private sealed class Restore : IDisposable
    {
        private readonly Action _undo;

        public Restore( Action undo )
        {
            _undo = undo;
        }

        public void Dispose()
        {
            _undo();
        }
    }

    /// <summary>
    /// The migrated database in a transaction that is never kept.
    /// </summary>
    private sealed class MigrationScene : IDisposable
    {
        private const string OfParent = "[EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Group') AND [EntityId] = (SELECT [Id] FROM [Group] WHERE [Guid] = '" + SystemGuid.Group.GROUP_CHAT_DIRECT_MESSAGES + "')";

        private readonly SqlConnection _connection;
        private readonly SqlTransaction _transaction;

        public MigrationScene()
        {
            var settings = new SqlConnectionStringBuilder( RockApp.Current.InitializationSettings.ConnectionString ) { TrustServerCertificate = true };
            _connection = new SqlConnection( settings.ConnectionString );
            _connection.Open();
            _transaction = _connection.BeginTransaction();
            Migration = new KeepDirectMessageGroupsPrivate { Connection = _connection, Transaction = _transaction };
        }

        public KeepDirectMessageGroupsPrivate Migration { get; }

        /// <summary>
        /// The parent's rules in order, each with its order, whether it allows, and whom.
        /// </summary>
        public string Rules()
        {
            return ( string ) Migration.SqlScalar( $@"
SELECT STRING_AGG( CONCAT( a.[Action], ' ', a.[Order], ' ', a.[AllowOrDeny], ' ',
    CASE WHEN g.[Guid] = '{SystemGuid.Group.GROUP_ADMINISTRATORS}' THEN 'Administrators' ELSE CAST( a.[SpecialRole] AS varchar(9) ) END ), ', ' ) WITHIN GROUP ( ORDER BY a.[Action], a.[Order] )
FROM [Auth] a LEFT JOIN [Group] g ON g.[Id] = a.[GroupId] WHERE {OfParent}" );
        }

        public void Clear()
        {
            Migration.Sql( $"DELETE FROM [Auth] WHERE {OfParent}" );
        }

        public void AddRule( string action )
        {
            Migration.Sql( $"INSERT INTO [Auth] ([EntityTypeId], [EntityId], [Order], [Action], [AllowOrDeny], [SpecialRole], [Guid]) SELECT (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Group'), [Id], 0, '{action}', 'A', 1, NEWID() FROM [Group] WHERE [Guid] = '{SystemGuid.Group.GROUP_CHAT_DIRECT_MESSAGES}'" );
        }

        public void Dispose()
        {
            _transaction.Dispose();
            _connection.Dispose();
        }
    }

    /// <summary>
    /// The names the group member list gives somebody, or null where it refuses them.
    /// </summary>
    private static List<string> MembersOf( int groupId, int viewerId )
    {
        using var context = new RockContext();
        var block = new GroupMemberList { RequestContext = ChatSyncProjectionFixture.RequestFor( new PersonService( context ).Get( viewerId ) ) };
        var content = block.GetGroupMemberList( groupId, new GroupMemberList.FilterOptions { Take = 10 }, null ).Content as GroupMemberList.GroupMemberListResponse;

        return content?.GroupMembers.Select( m => m.FullName ).ToList();
    }

    private static class ChatDoorNames
    {
        public const string DirectMessage = "Chat Direct Message";
    }
}
