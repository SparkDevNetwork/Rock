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
namespace Rock.Data.Migrations;

/// <summary>
/// Adds the tables behind a person's own AI in chat: what the person allows, what the AI did, and
/// the message it prepared for them to send.
/// </summary>
[SqlMigration( 20261221150000, "21.0" )]
internal class AddChatAi : Migration
{
    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        Sql( @"
CREATE TABLE [dbo].[ChatAiPermission] (
    [Id] INT IDENTITY NOT NULL,
    [PersonAliasId] INT NOT NULL,
    [ClientId] NVARCHAR(400) NULL,
    [AppName] NVARCHAR(100) NULL,
    [IsEnabled] BIT NOT NULL,
    [IsPrivateAllowed] BIT NOT NULL,
    [ConsentDateTime] DATETIME NULL,
    [LastUsedDateTime] DATETIME NULL,
    [DisconnectedDateTime] DATETIME NULL,
    [Guid] UNIQUEIDENTIFIER NOT NULL,
    [ForeignId] INT NULL,
    [ForeignGuid] UNIQUEIDENTIFIER NULL,
    [ForeignKey] NVARCHAR(100) NULL,
    CONSTRAINT [PK_dbo.ChatAiPermission] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_dbo.ChatAiPermission_dbo.PersonAlias_PersonAliasId] FOREIGN KEY ([PersonAliasId]) REFERENCES [dbo].[PersonAlias] ([Id]) ON DELETE CASCADE
);
CREATE UNIQUE INDEX [IX_PersonAliasIdClientId] ON [dbo].[ChatAiPermission] ([PersonAliasId], [ClientId]);
CREATE UNIQUE INDEX [IX_Guid] ON [dbo].[ChatAiPermission] ([Guid]);

CREATE TABLE [dbo].[ChatAiActivity] (
    [Id] INT IDENTITY NOT NULL,
    [PersonAliasId] INT NOT NULL,
    [ActivityDateTime] DATETIME NOT NULL,
    [ActivityType] INT NOT NULL,
    [Outcome] INT NOT NULL,
    [ClientId] NVARCHAR(400) NULL,
    [AppName] NVARCHAR(100) NOT NULL,
    [ConversationName] NVARCHAR(200) NULL,
    [MessageCount] INT NOT NULL,
    [WaitingMessageGuid] UNIQUEIDENTIFIER NULL,
    [Guid] UNIQUEIDENTIFIER NOT NULL,
    [ForeignId] INT NULL,
    [ForeignGuid] UNIQUEIDENTIFIER NULL,
    [ForeignKey] NVARCHAR(100) NULL,
    CONSTRAINT [PK_dbo.ChatAiActivity] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_dbo.ChatAiActivity_dbo.PersonAlias_PersonAliasId] FOREIGN KEY ([PersonAliasId]) REFERENCES [dbo].[PersonAlias] ([Id]) ON DELETE CASCADE
);
CREATE INDEX [IX_PersonAliasIdActivityDateTime] ON [dbo].[ChatAiActivity] ([PersonAliasId], [ActivityDateTime]);
CREATE INDEX [IX_ActivityDateTime] ON [dbo].[ChatAiActivity] ([ActivityDateTime]);
CREATE UNIQUE INDEX [IX_Guid] ON [dbo].[ChatAiActivity] ([Guid]);

CREATE TABLE [dbo].[ChatAiWaitingMessage] (
    [Id] INT IDENTITY NOT NULL,
    [PersonAliasId] INT NOT NULL,
    [IsOpened] BIT NOT NULL,
    [ChannelGuid] UNIQUEIDENTIFIER NULL,
    [RecipientPersonAliasGuid] UNIQUEIDENTIFIER NULL,
    [ThreadRootId] BIGINT NULL,
    [EncryptedText] NVARCHAR(MAX) NOT NULL,
    [ClientId] NVARCHAR(400) NULL,
    [AppName] NVARCHAR(100) NOT NULL,
    [PreparedDateTime] DATETIME NOT NULL,
    [ExpiresDateTime] DATETIME NOT NULL,
    [Guid] UNIQUEIDENTIFIER NOT NULL,
    [ForeignId] INT NULL,
    [ForeignGuid] UNIQUEIDENTIFIER NULL,
    [ForeignKey] NVARCHAR(100) NULL,
    CONSTRAINT [PK_dbo.ChatAiWaitingMessage] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_dbo.ChatAiWaitingMessage_dbo.PersonAlias_PersonAliasId] FOREIGN KEY ([PersonAliasId]) REFERENCES [dbo].[PersonAlias] ([Id]) ON DELETE CASCADE
);
CREATE UNIQUE INDEX [IX_PersonAliasIdIsOpened] ON [dbo].[ChatAiWaitingMessage] ([PersonAliasId], [IsOpened]);
CREATE UNIQUE INDEX [IX_Guid] ON [dbo].[ChatAiWaitingMessage] ([Guid]);" );
    }
}
