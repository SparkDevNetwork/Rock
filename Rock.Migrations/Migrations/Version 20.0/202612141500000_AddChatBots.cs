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
namespace Rock.Migrations
{
    using System;

    using Rock.Migrations.Migrations;
    using Rock.Model;
    using Rock.Security;

    /// <summary>
    /// Adds chat bots: the ChatBot table, one row per bot with its own person, unique on that
    /// person; the Chat Bots page under Communications with its block; and the default rules for
    /// who may post as a bot and edit one: Rock administrators and Chat Administrators. The chat
    /// sync projection sends each bot's person as a bot, with its on or off and no membership.
    /// </summary>
    public partial class AddChatBots : Rock.Migrations.RockMigration
    {
        private const string ChatBotEntityTypeGuid = "38B9A8A1-82AC-4B76-AFCD-6828731BF216";
        private const string BlockEntityTypeGuid = "825D1694-A434-4C18-839D-41F02B7ACF11";
        private const string BlockTypeGuid = "9BC2C1FC-2CF0-49F3-ADB7-348ACD528A71";
        private const string RouteGuid = "ECFDE8AB-D5D6-42EF-9145-142D0F43990E";
        private const string BlockGuid = "4CEDDB84-19C3-49DE-9DA0-698B684E45CC";
        private const string FullWorksurfaceLayoutGuid = "C2467799-BB45-4251-8EE6-F0BF27201535";
        private const string RockRmsSiteGuid = "C2D29296-6A87-47A9-A753-EE4E9159C4C4";

        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            CreateTable(
                "dbo.ChatBot",
                c => new
                {
                    Id = c.Int( nullable: false, identity: true ),
                    PersonId = c.Int( nullable: false ),
                    Description = c.String(),
                    IsActive = c.Boolean( nullable: false ),
                    CreatedDateTime = c.DateTime(),
                    ModifiedDateTime = c.DateTime(),
                    CreatedByPersonAliasId = c.Int(),
                    ModifiedByPersonAliasId = c.Int(),
                    Guid = c.Guid( nullable: false ),
                    ForeignId = c.Int(),
                    ForeignGuid = c.Guid(),
                    ForeignKey = c.String( maxLength: 100 ),
                } )
                .PrimaryKey( t => t.Id )
                .ForeignKey( "dbo.PersonAlias", t => t.CreatedByPersonAliasId )
                .ForeignKey( "dbo.PersonAlias", t => t.ModifiedByPersonAliasId )
                .ForeignKey( "dbo.Person", t => t.PersonId )
                .Index( t => t.PersonId, unique: true )
                .Index( t => t.CreatedByPersonAliasId )
                .Index( t => t.ModifiedByPersonAliasId )
                .Index( t => t.Guid, unique: true );

            // The entity type is secured, so the security dialog and the default rules below can
            // name it before Rock registers it at its next start.
            RockMigrationHelper.UpdateEntityType( "Rock.Model.ChatBot", "Chat Bot", "Rock.Model.ChatBot, Rock, Version=20.0.2.0, Culture=neutral, PublicKeyToken=null", true, true, ChatBotEntityTypeGuid );

            // The first rule that matches wins, so the closing deny keeps Post and Edit to the two
            // roles until a church grants more on a bot of its own. View is left to Rock's default,
            // so anyone who reaches the page sees the bots' posts in channels they can read.
            RockMigrationHelper.AddSecurityAuthForEntityType( "Rock.Model.ChatBot", 0, ChatBot.PostAction, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "736BB9CA-E655-43A1-B7DF-38DC4ADF4909" );
            RockMigrationHelper.AddSecurityAuthForEntityType( "Rock.Model.ChatBot", 1, ChatBot.PostAction, true, Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS, ( int ) SpecialRole.None, "D40DBCB6-4F66-4394-A156-5034C3618A50" );
            RockMigrationHelper.AddSecurityAuthForEntityType( "Rock.Model.ChatBot", 2, ChatBot.PostAction, false, null, ( int ) SpecialRole.AllUsers, "C1CB8F35-5670-4CBF-9E02-CBE770D1CE1A" );
            RockMigrationHelper.AddSecurityAuthForEntityType( "Rock.Model.ChatBot", 0, Authorization.EDIT, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "083DF9CF-0685-49A1-B4EC-97098433E590" );
            RockMigrationHelper.AddSecurityAuthForEntityType( "Rock.Model.ChatBot", 1, Authorization.EDIT, true, Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS, ( int ) SpecialRole.None, "E6215519-FBB1-4A22-91DA-0D0E196AF35C" );
            RockMigrationHelper.AddSecurityAuthForEntityType( "Rock.Model.ChatBot", 2, Authorization.EDIT, false, null, ( int ) SpecialRole.AllUsers, "ABD8AF28-8A25-4BCF-B746-2499B0ADD185" );

            // Rock registers a block type when it starts, but the block below needs its type now.
            RockMigrationHelper.UpdateEntityType( "Rock.Blocks.Communication.Chat.ChatBots", "Chat Bots", "Rock.Blocks.Communication.Chat.ChatBots, Rock.Blocks, Version=20.0.2.0, Culture=neutral, PublicKeyToken=null", false, false, BlockEntityTypeGuid );
            RockMigrationHelper.AddOrUpdateEntityBlockType( "Chat Bots", "Lists the church's chat bots, shows what each posted, and lets the people allowed post as a bot and manage bots.", "Rock.Blocks.Communication.Chat.ChatBots", "Communication > Chat", BlockTypeGuid );

            RockMigrationHelper.AddPage( true, Rock.SystemGuid.Page.COMMUNICATIONS_ROCK_SETTINGS, FullWorksurfaceLayoutGuid, "Chat Bots", "The church's chat bots: what each posted, and posting as one.", Rock.SystemGuid.Page.CHAT_BOTS, "ti ti-robot", Rock.SystemGuid.Page.CHAT_REPORTS );
            RockMigrationHelper.AddOrUpdatePageRoute( Rock.SystemGuid.Page.CHAT_BOTS, "communications/chat-bots", RouteGuid );
            RockMigrationHelper.AddBlock( true, Rock.SystemGuid.Page.CHAT_BOTS.AsGuid(), null, RockRmsSiteGuid.AsGuid(), BlockTypeGuid.AsGuid(), "Chat Bots", "Main", @"", @"", 0, BlockGuid );

            // After the table, which the procedure reads.
            CreateProjectionProcedure( RockMigrationSQL._202612141500000_AddChatBots_spChat_SyncProjection );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            // Before the table goes, since this procedure reads it.
            CreateProjectionProcedure( RockMigrationSQL._202612021200000_RemoveGroupTypeRoleChatAnnouncements_spChat_SyncProjection );

            RockMigrationHelper.DeleteBlock( BlockGuid );
            RockMigrationHelper.DeletePage( Rock.SystemGuid.Page.CHAT_BOTS );
            RockMigrationHelper.DeleteBlockType( BlockTypeGuid );

            RockMigrationHelper.DeleteSecurityAuth( "736BB9CA-E655-43A1-B7DF-38DC4ADF4909" );
            RockMigrationHelper.DeleteSecurityAuth( "D40DBCB6-4F66-4394-A156-5034C3618A50" );
            RockMigrationHelper.DeleteSecurityAuth( "C1CB8F35-5670-4CBF-9E02-CBE770D1CE1A" );
            RockMigrationHelper.DeleteSecurityAuth( "083DF9CF-0685-49A1-B4EC-97098433E590" );
            RockMigrationHelper.DeleteSecurityAuth( "E6215519-FBB1-4A22-91DA-0D0E196AF35C" );
            RockMigrationHelper.DeleteSecurityAuth( "ABD8AF28-8A25-4BCF-B746-2499B0ADD185" );

            DropForeignKey( "dbo.ChatBot", "PersonId", "dbo.Person" );
            DropForeignKey( "dbo.ChatBot", "ModifiedByPersonAliasId", "dbo.PersonAlias" );
            DropForeignKey( "dbo.ChatBot", "CreatedByPersonAliasId", "dbo.PersonAlias" );
            DropIndex( "dbo.ChatBot", new[] { "Guid" } );
            DropIndex( "dbo.ChatBot", new[] { "ModifiedByPersonAliasId" } );
            DropIndex( "dbo.ChatBot", new[] { "CreatedByPersonAliasId" } );
            DropIndex( "dbo.ChatBot", new[] { "PersonId" } );
            DropTable( "dbo.ChatBot" );
        }

        /// <summary>
        /// Replaces [spChat_SyncProjection] with the given text.
        /// </summary>
        /// <param name="createProcedureSql">The procedure's CREATE statement.</param>
        private void CreateProjectionProcedure( string createProcedureSql )
        {
            // A procedure keeps the ANSI_NULLS and QUOTED_IDENTIFIER settings it was created with,
            // whatever its caller's are, and this one gathers badge keys with an XML method that
            // fails outright without QUOTED_IDENTIFIER on. So both are pinned for the create and put
            // back afterwards.
            var isAnsiNullsOn = Convert.ToBoolean( SqlScalar( "SELECT CASE WHEN SESSIONPROPERTY('ANSI_NULLS') = 1 THEN 1 ELSE 0 END;" ) );
            var isQuotedIdentifierOn = Convert.ToBoolean( SqlScalar( "SELECT CASE WHEN SESSIONPROPERTY('QUOTED_IDENTIFIER') = 1 THEN 1 ELSE 0 END;" ) );

            Sql( "SET ANSI_NULLS ON;" );
            Sql( "SET QUOTED_IDENTIFIER ON;" );

            Sql( @"
IF EXISTS (SELECT * FROM sys.objects WHERE OBJECT_ID = OBJECT_ID(N'[dbo].[spChat_SyncProjection]') AND TYPE IN (N'P', N'PC'))
    DROP PROCEDURE [dbo].[spChat_SyncProjection];" );

            Sql( createProcedureSql );

            Sql( $"SET ANSI_NULLS {( isAnsiNullsOn ? "ON" : "OFF" )};" );
            Sql( $"SET QUOTED_IDENTIFIER {( isQuotedIdentifierOn ? "ON" : "OFF" )};" );
        }
    }
}
