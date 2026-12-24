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

using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data.Migrations;
using Rock.SystemKey;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks;

/// <summary>
/// Checks that the Chat Ban List block leaves Chat Configuration, and only where the Banned People tab
/// takes its place, with nothing gone but the block's own values and rules.
/// </summary>
[TestClass]
public class RemoveChatBanListBlockTests : DatabaseTestsBase
{
    private const string BlockTypeGuid = "88B7EFA9-7419-4D05-9F88-38B936E61EDD";
    private const string GroupAttributeGuid = "9F2D3674-B780-4CD3-B4AB-3DF3EA21905A";
    private const string Tenant = "{\"TenantId\":\"11111111-1111-4111-8111-111111111111\"}";
    private const string BothKeys = "{\"ApiKey\":\"key\",\"ApiSecret\":\"secret\"}";

    [TestMethod]
    public void ANewRockHasNoSuchBlock()
    {
        using var scene = new Scene();

        Assert.AreEqual( 1, scene.Count( "[RockMigration] WHERE [MigrationId] = 20261224150000" ), "the migration ran in its turn" );
        Assert.AreEqual( 0, scene.Count( $"[Block] WHERE [Guid] = '{RemoveChatBanListBlock.BlockGuid}'" ) );
        Assert.AreEqual( 0, scene.Count( "[AttributeValue] WHERE [Guid] IN ( '9E8BCC6D-0DEA-4987-9ACC-93C5E22ACEDF', 'F967E69F-1165-42E9-9AF6-9EA31D08DFA6' )" ), "its values went with it" );
        Assert.AreEqual( 1, scene.Count( $"[Block] b JOIN [Page] p ON p.[Id] = b.[PageId] WHERE p.[Guid] = '{RemoveChatBanListBlock.PageGuid}'" ), "Chat Configuration's own block stays" );
        Assert.AreEqual( 1, scene.Count( $"[Group] WHERE [Guid] = '{SystemGuid.Group.GROUP_CHAT_BAN_LIST}'" ) );
    }

    [TestMethod]
    public void AnUpdatingRockLosesTheBlockAndNothingElse()
    {
        using var scene = new Scene();
        scene.AddBlock();
        scene.AddNeighbours();
        var others = scene.Everything( isBlockLeftOut: true );

        scene.Migration.Up();

        scene.AssertRemoved();
        Assert.AreEqual( others, scene.Everything(), "only the block, its values and its rules are gone" );

        scene.Migration.Up();
        Assert.AreEqual( others, scene.Everything(), "a second run finds nothing" );
    }

    [TestMethod]
    public void ABlockMovedToAnotherPageStays()
    {
        using var scene = new Scene();
        scene.AddBlock();
        scene.Migration.Sql( $"UPDATE [Block] SET [PageId] = (SELECT [Id] FROM [Page] WHERE [Guid] = '{SystemGuid.Page.CHAT_REPORTS}') WHERE [Guid] = '{RemoveChatBanListBlock.BlockGuid}'" );

        scene.AssertRunChangesNothing();
    }

    [TestMethod]
    [DataRow( SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS )]
    [DataRow( "" )]
    public void ABlockSetToAnotherGroupStays( string group )
    {
        using var scene = new Scene();
        scene.AddBlock();
        scene.Migration.RockMigrationHelper.AddBlockAttributeValue( RemoveChatBanListBlock.BlockGuid, GroupAttributeGuid, group );

        scene.AssertRunChangesNothing();
    }

    [TestMethod]
    [DataRow( "{\"ApiKey\":\"key\",\"ApiSecret\":null}" )]
    [DataRow( "{\"ApiKey\":null,\"ApiSecret\":\"secret\"}" )]
    public void WhereStreamChatIsUsedTheBlockStays( string stream )
    {
        using var scene = new Scene();
        scene.AddBlock();
        scene.Store( SystemSetting.CHAT_CONFIGURATION, stream );

        scene.AssertRunChangesNothing();
    }

    [TestMethod]
    public void WhereRockChatWasSetUpStreamsOldKeysDoNotKeepTheBlock()
    {
        using var scene = new Scene();
        scene.AddBlock();
        scene.Store( SystemSetting.CHAT_CONFIGURATION, BothKeys );
        scene.Store( SystemSetting.CHAT_PLATFORM_CONFIGURATION, Tenant );

        scene.Migration.Up();

        scene.AssertRemoved();
    }

    /// <summary>
    /// Rock reads a setting only from an attribute with no qualifier value, null or empty.
    /// </summary>
    [TestMethod]
    [DataRow( null, true )]
    [DataRow( "", true )]
    [DataRow( "other", false )]
    public void StreamsKeysCountOnlyWhereRockReadsThem( string qualifierValue, bool isKept )
    {
        using var scene = new Scene();
        scene.AddBlock();
        scene.Store( SystemSetting.CHAT_CONFIGURATION, BothKeys );
        scene.Qualify( SystemSetting.CHAT_CONFIGURATION, qualifierValue );

        if ( isKept )
        {
            scene.AssertRunChangesNothing();
            return;
        }

        scene.Migration.Up();
        scene.AssertRemoved();
    }

    [TestMethod]
    public void ATenantCountsOnlyWhereRockReadsIt()
    {
        using var scene = new Scene();
        scene.AddBlock();
        scene.Store( SystemSetting.CHAT_CONFIGURATION, BothKeys );
        scene.Store( SystemSetting.CHAT_PLATFORM_CONFIGURATION, Tenant );
        scene.Qualify( SystemSetting.CHAT_PLATFORM_CONFIGURATION, "other" );

        scene.AssertRunChangesNothing();
    }

    /// <summary>
    /// The migrated database in a transaction that is never kept.
    /// </summary>
    private sealed class Scene : IDisposable
    {
        private const string BlockEntityType = "(SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Block')";

        private readonly SqlConnection _connection;
        private readonly SqlTransaction _transaction;
        private int _blockId;

        public Scene()
        {
            var settings = new SqlConnectionStringBuilder( RockApp.Current.InitializationSettings.ConnectionString ) { TrustServerCertificate = true };
            _connection = new SqlConnection( settings.ConnectionString );
            _connection.Open();
            _transaction = _connection.BeginTransaction();
            Migration = new RemoveChatBanListBlock { Connection = _connection, Transaction = _transaction };
        }

        public RemoveChatBanListBlock Migration { get; }

        public int Count( string from )
        {
            return ( int ) Migration.SqlScalar( "SELECT COUNT(*) FROM " + from );
        }

        public void Store( string key, string json )
        {
            Migration.RockMigrationHelper.UpdateSystemSetting( key, json );
        }

        public void Qualify( string key, string value )
        {
            var literal = value == null ? "NULL" : $"'{value}'";
            Migration.Sql( $"UPDATE [Attribute] SET [EntityTypeQualifierValue] = {literal} WHERE [EntityTypeId] IS NULL AND [EntityTypeQualifierColumn] = '{Rock.Model.Attribute.SYSTEM_SETTING_QUALIFIER}' AND [Key] = '{key}'" );
            Assert.AreEqual( 1, Migration.SqlScalar( $"SELECT COUNT(*) FROM [Attribute] WHERE [EntityTypeId] IS NULL AND [Key] = '{key}'" ), "there is one such setting" );
        }

        /// <summary>
        /// The block as Rock shipped it, with a rule of its own.
        /// </summary>
        public void AddBlock()
        {
            var helper = Migration.RockMigrationHelper;
            helper.AddBlock( RemoveChatBanListBlock.PageGuid, "", BlockTypeGuid, "Chat Ban List", "Main", "", "", 1, RemoveChatBanListBlock.BlockGuid );
            helper.AddBlockAttributeValue( RemoveChatBanListBlock.BlockGuid, GroupAttributeGuid, SystemGuid.Group.GROUP_CHAT_BAN_LIST.ToLowerInvariant() );
            helper.AddBlockAttributeValue( RemoveChatBanListBlock.BlockGuid, "E4CCB79C-479F-4BEE-8156-969B2CE05973", "3905c63f-4d57-40f0-9721-c60a2f681911" );
            helper.AddBlockAttributeValue( RemoveChatBanListBlock.BlockGuid, "EB6292BE-96EA-4E08-A8CA-7245ACAA151D", "Chat Ban List" );

            _blockId = ( int ) Migration.SqlScalar( $"SELECT [Id] FROM [Block] WHERE [Guid] = '{RemoveChatBanListBlock.BlockGuid}'" );
            AddRule( "Rock.Model.Block" );
            Assert.AreEqual( 3, Count( $"[AttributeValue] v JOIN [Attribute] a ON a.[Id] = v.[AttributeId] WHERE v.[EntityId] = {_blockId} AND a.[EntityTypeId] = {BlockEntityType}" ) );
        }

        /// <summary>
        /// Somebody banned, another list of the same people, and a value and a rule of something else
        /// that happens to have the block's Id.
        /// </summary>
        public void AddNeighbours()
        {
            const string otherBlockGuid = "0E5A1C7B-5D0E-4D0B-9C0B-6E6A7B1F2A20";
            var helper = Migration.RockMigrationHelper;
            helper.AddBlock( RemoveChatBanListBlock.PageGuid, "", BlockTypeGuid, "Ours", "Main", "", "", 2, otherBlockGuid );
            helper.AddBlockAttributeValue( otherBlockGuid, GroupAttributeGuid, SystemGuid.Group.GROUP_CHAT_BAN_LIST );
            AddRule( "Rock.Model.Page" );

            Migration.Sql( $@"
INSERT INTO [AttributeValue] ( [IsSystem], [AttributeId], [EntityId], [Value], [Guid] )
SELECT TOP 1 0, a.[Id], {_blockId}, 'theirs', NEWID() FROM [Attribute] a
WHERE a.[EntityTypeId] = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Person')
    AND NOT EXISTS (SELECT 1 FROM [AttributeValue] v WHERE v.[AttributeId] = a.[Id] AND v.[EntityId] = {_blockId})
ORDER BY a.[Id];

INSERT INTO [GroupMember] ( [IsSystem], [GroupId], [GroupTypeId], [PersonId], [GroupRoleId], [GroupMemberStatus], [IsArchived], [Guid], [CommunicationPreference], [IsNotified], [IsChatMuted], [IsChatBanned] )
SELECT 0, g.[Id], g.[GroupTypeId], (SELECT MIN( [Id] ) FROM [Person]), t.[DefaultGroupRoleId], 1, 0, NEWID(), 0, 0, 0, 0
FROM [Group] g JOIN [GroupType] t ON t.[Id] = g.[GroupTypeId] WHERE g.[Guid] = '{SystemGuid.Group.GROUP_CHAT_BAN_LIST}';" );

            Assert.AreEqual( 1, Count( $"[AttributeValue] WHERE [EntityId] = {_blockId} AND [Value] = 'theirs'" ) );
            Assert.AreEqual( 1, Count( $"[GroupMember] m JOIN [Group] g ON g.[Id] = m.[GroupId] WHERE g.[Guid] = '{SystemGuid.Group.GROUP_CHAT_BAN_LIST}'" ) );
        }

        /// <summary>
        /// Every row the migration could reach, as one text.
        /// </summary>
        /// <param name="isBlockLeftOut">Whether to leave out the block with its values and rules.</param>
        public string Everything( bool isBlockLeftOut = false )
        {
            var id = isBlockLeftOut ? _blockId : 0;

            return string.Join( Environment.NewLine,
                Rows( $"SELECT * FROM [Block] WHERE [Id] <> {id} ORDER BY [Id]" ),
                Rows( $"SELECT v.[Id], v.[AttributeId], v.[EntityId], v.[Value] FROM [AttributeValue] v JOIN [Attribute] a ON a.[Id] = v.[AttributeId] WHERE NOT ( v.[EntityId] = {id} AND v.[EntityId] IS NOT NULL AND ISNULL( a.[EntityTypeId], 0 ) = {BlockEntityType} ) OR v.[EntityId] IS NULL ORDER BY v.[Id]" ),
                Rows( $"SELECT * FROM [Auth] WHERE NOT ( [EntityId] = {id} AND [EntityTypeId] = {BlockEntityType} ) OR [EntityId] IS NULL ORDER BY [Id]" ),
                Rows( "SELECT [Id], [Guid], [Key], [DefaultValue], [EntityTypeQualifierValue] FROM [Attribute] ORDER BY [Id]" ),
                Rows( "SELECT [Id], [Guid], [Name], [IsActive], [IsArchived] FROM [Group] ORDER BY [Id]" ),
                Rows( "SELECT [Id], [Guid], [GroupId], [PersonId], [GroupMemberStatus], [IsArchived] FROM [GroupMember] ORDER BY [Id]" ),
                Rows( "SELECT [Id], [Guid], [InternalName] FROM [Page] ORDER BY [Id]" ) );
        }

        public void AssertRunChangesNothing()
        {
            var before = Everything();
            Migration.Up();
            Assert.AreEqual( 1, Count( $"[Block] WHERE [Guid] = '{RemoveChatBanListBlock.BlockGuid}'" ), "the block stays" );
            Assert.AreEqual( before, Everything(), "and everything of it" );
        }

        public void AssertRemoved()
        {
            Assert.AreEqual( 0, Count( $"[Block] WHERE [Guid] = '{RemoveChatBanListBlock.BlockGuid}'" ), "the block is gone" );
            Assert.AreEqual( 0, Count( $"[AttributeValue] v JOIN [Attribute] a ON a.[Id] = v.[AttributeId] WHERE v.[EntityId] = {_blockId} AND a.[EntityTypeId] = {BlockEntityType}" ), "with its values" );
            Assert.AreEqual( 0, Count( $"[Auth] WHERE [EntityId] = {_blockId} AND [EntityTypeId] = {BlockEntityType}" ), "and its rules" );
        }

        private void AddRule( string entityType )
        {
            Migration.Sql( $"INSERT INTO [Auth] ([EntityTypeId], [EntityId], [Order], [Action], [AllowOrDeny], [SpecialRole], [GroupId], [Guid]) VALUES ((SELECT [Id] FROM [EntityType] WHERE [Name] = '{entityType}'), {_blockId}, 0, 'View', 'A', 0, 2, NEWID())" );
        }

        private string Rows( string select )
        {
            return Migration.SqlScalar( $"SELECT CAST( ( {select} FOR JSON PATH, INCLUDE_NULL_VALUES ) AS NVARCHAR(MAX) )" ) as string;
        }

        public void Dispose()
        {
            _transaction.Dispose();
            _connection.Dispose();
        }
    }
}
