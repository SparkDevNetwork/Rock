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
namespace Rock.Data.Migrations
{
    using Rock.Model;
    using Rock.Security;

    /// <summary>
    /// Adds chat bots: the ChatBot table, one row per bot with its own person, unique on that
    /// person; the Chat Bots page under Communications with its block; and the default rules for
    /// who may post as a bot and edit one: Rock administrators and Chat Administrators. The chat
    /// sync projection sends each bot's person as a bot, with its on or off and no membership.
    /// </summary>
    [SqlMigration( 20261214150000, "20.0" )]
    internal class AddChatBots : Migration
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
            Sql( @"
CREATE TABLE [dbo].[ChatBot] (
    [Id] INT IDENTITY NOT NULL,
    [PersonId] INT NOT NULL,
    [Description] NVARCHAR(MAX) NULL,
    [IsActive] BIT NOT NULL,
    [CreatedDateTime] DATETIME NULL,
    [ModifiedDateTime] DATETIME NULL,
    [CreatedByPersonAliasId] INT NULL,
    [ModifiedByPersonAliasId] INT NULL,
    [Guid] UNIQUEIDENTIFIER NOT NULL,
    [ForeignId] INT NULL,
    [ForeignGuid] UNIQUEIDENTIFIER NULL,
    [ForeignKey] NVARCHAR(100) NULL,
    CONSTRAINT [PK_dbo.ChatBot] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_dbo.ChatBot_dbo.Person_PersonId] FOREIGN KEY ([PersonId]) REFERENCES [dbo].[Person] ([Id]),
    CONSTRAINT [FK_dbo.ChatBot_dbo.PersonAlias_CreatedByPersonAliasId] FOREIGN KEY ([CreatedByPersonAliasId]) REFERENCES [dbo].[PersonAlias] ([Id]),
    CONSTRAINT [FK_dbo.ChatBot_dbo.PersonAlias_ModifiedByPersonAliasId] FOREIGN KEY ([ModifiedByPersonAliasId]) REFERENCES [dbo].[PersonAlias] ([Id])
);
CREATE UNIQUE INDEX [IX_PersonId] ON [dbo].[ChatBot] ([PersonId]);
CREATE INDEX [IX_CreatedByPersonAliasId] ON [dbo].[ChatBot] ([CreatedByPersonAliasId]);
CREATE INDEX [IX_ModifiedByPersonAliasId] ON [dbo].[ChatBot] ([ModifiedByPersonAliasId]);
CREATE UNIQUE INDEX [IX_Guid] ON [dbo].[ChatBot] ([Guid]);" );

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
            RockMigrationHelper.AddOrUpdateEntityBlockType( "Chat Bots", "Lists the organization's chat bots, shows what each posted, and lets the people allowed post as a bot and manage bots.", "Rock.Blocks.Communication.Chat.ChatBots", "Communication > Chat", BlockTypeGuid );

            RockMigrationHelper.AddPage( true, Rock.SystemGuid.Page.COMMUNICATIONS_ROCK_SETTINGS, FullWorksurfaceLayoutGuid, "Chat Bots", "The organization's chat bots: what each posted, and posting as one.", Rock.SystemGuid.Page.CHAT_BOTS, "ti ti-robot", Rock.SystemGuid.Page.CHAT_REPORTS );
            RockMigrationHelper.AddOrUpdatePageRoute( Rock.SystemGuid.Page.CHAT_BOTS, "communications/chat-bots", RouteGuid );
            RockMigrationHelper.AddBlock( true, Rock.SystemGuid.Page.CHAT_BOTS.AsGuid(), null, RockRmsSiteGuid.AsGuid(), BlockTypeGuid.AsGuid(), "Chat Bots", "Main", @"", @"", 0, BlockGuid );

            // It joins the menu when chat is turned on.
            Sql( $"UPDATE [Page] SET [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never} WHERE [Guid] = '{Rock.SystemGuid.Page.CHAT_BOTS}'" );

            // After the table, which the procedure reads.
            Sql( "DROP PROCEDURE IF EXISTS [dbo].[spChat_SyncProjection];" );
            SqlResource( "spChat_SyncProjection" );
        }
    }
}
