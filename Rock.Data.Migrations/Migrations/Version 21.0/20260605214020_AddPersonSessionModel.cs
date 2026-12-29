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
using Rock.Model;
using Rock.Security;

namespace Rock.Data.Migrations;

/// <summary>
/// Adds the PersonSession table, its indexes, and the InteractionSession.PersonSessionId
/// column that links interaction activity back to the authenticated session.
/// </summary>
[SqlMigration( 20260605214020, "21.0" )]
internal class AddPersonSessionModel : Migration
{
    /// <summary>
    /// Operations to be performed during the upgrade process.
    /// </summary>
    public override void Up()
    {
        CreatePersonSessionTable();
        AddPersonSessionUniqueIndexes();
        AddInteractionSessionPersonSessionId();
        AddInteractionSessionPersonSessionIdIndexJob();
        AddPersonSessionSecurity();
    }

    /// <summary>
    /// Creates the PersonSession table with its primary key, foreign keys
    /// and the standard EF6 indexes.
    /// </summary>
    private void CreatePersonSessionTable()
    {
        /*
            11/30/26 - CLAUDE

            Converted from the EF6 migration 202606052140203_AddPersonSessionModel,
            which the merge of develop orphaned when develop replaced EF6
            migrations with SQL migrations. Every statement is guarded because
            development databases that ran the EF6 migration already have
            these objects but have no [RockMigration] row for this migration.

            The UserLoginId foreign key is ON DELETE SET NULL so deleting a
            UserLogin (also how an API key is revoked) leaves the historical
            PersonSession row in place rather than cascading the deletion
            through all of the user's sessions.

            Reason: Keep the PersonSession schema now that EF6 migrations are gone.
        */
        Sql( @"
IF OBJECT_ID( 'dbo.PersonSession', 'U' ) IS NULL
BEGIN
    CREATE TABLE [dbo].[PersonSession] (
        [Id] [int] NOT NULL IDENTITY,
        [PersonAliasId] [int] NOT NULL,
        [UserLoginId] [int],
        [IsActive] [bit] NOT NULL,
        [IssuedDateTime] [datetime] NOT NULL,
        [InactiveDateTime] [datetime],
        [ExpiresDateTime] [datetime],
        [LastActivityDateTime] [datetime] NOT NULL,
        [LastStepUpAuthenticationDateTime] [datetime],
        [LastMultiFactorAuthenticationDateTime] [datetime],
        [IsPersistent] [bit] NOT NULL,
        [InteractionDeviceTypeId] [int],
        [AuthenticationComponentId] [int],
        [CreationSource] [int] NOT NULL,
        [AdditionalSettingsJson] [nvarchar](max),
        [CreatedDateTime] [datetime],
        [ModifiedDateTime] [datetime],
        [CreatedByPersonAliasId] [int],
        [ModifiedByPersonAliasId] [int],
        [Guid] [uniqueidentifier] NOT NULL,
        [ForeignId] [int],
        [ForeignGuid] [uniqueidentifier],
        [ForeignKey] [nvarchar](100),
        CONSTRAINT [PK_dbo.PersonSession] PRIMARY KEY ([Id])
    );
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[foreign_keys] WHERE [name] = 'FK_dbo.PersonSession_dbo.EntityType_AuthenticationComponentId' )
BEGIN
    ALTER TABLE [dbo].[PersonSession] ADD CONSTRAINT [FK_dbo.PersonSession_dbo.EntityType_AuthenticationComponentId] FOREIGN KEY ([AuthenticationComponentId]) REFERENCES [dbo].[EntityType] ([Id]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[foreign_keys] WHERE [name] = 'FK_dbo.PersonSession_dbo.PersonAlias_CreatedByPersonAliasId' )
BEGIN
    ALTER TABLE [dbo].[PersonSession] ADD CONSTRAINT [FK_dbo.PersonSession_dbo.PersonAlias_CreatedByPersonAliasId] FOREIGN KEY ([CreatedByPersonAliasId]) REFERENCES [dbo].[PersonAlias] ([Id]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[foreign_keys] WHERE [name] = 'FK_dbo.PersonSession_dbo.InteractionDeviceType_InteractionDeviceTypeId' )
BEGIN
    ALTER TABLE [dbo].[PersonSession] ADD CONSTRAINT [FK_dbo.PersonSession_dbo.InteractionDeviceType_InteractionDeviceTypeId] FOREIGN KEY ([InteractionDeviceTypeId]) REFERENCES [dbo].[InteractionDeviceType] ([Id]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[foreign_keys] WHERE [name] = 'FK_dbo.PersonSession_dbo.PersonAlias_ModifiedByPersonAliasId' )
BEGIN
    ALTER TABLE [dbo].[PersonSession] ADD CONSTRAINT [FK_dbo.PersonSession_dbo.PersonAlias_ModifiedByPersonAliasId] FOREIGN KEY ([ModifiedByPersonAliasId]) REFERENCES [dbo].[PersonAlias] ([Id]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[foreign_keys] WHERE [name] = 'FK_dbo.PersonSession_dbo.PersonAlias_PersonAliasId' )
BEGIN
    ALTER TABLE [dbo].[PersonSession] ADD CONSTRAINT [FK_dbo.PersonSession_dbo.PersonAlias_PersonAliasId] FOREIGN KEY ([PersonAliasId]) REFERENCES [dbo].[PersonAlias] ([Id]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[foreign_keys] WHERE [name] = 'FK_dbo.PersonSession_dbo.UserLogin_UserLoginId' )
BEGIN
    ALTER TABLE [dbo].[PersonSession] ADD CONSTRAINT [FK_dbo.PersonSession_dbo.UserLogin_UserLoginId] FOREIGN KEY ([UserLoginId]) REFERENCES [dbo].[UserLogin] ([Id]) ON DELETE SET NULL;
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_PersonAliasId' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE INDEX [IX_PersonAliasId] ON [dbo].[PersonSession]([PersonAliasId]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_UserLoginId' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE INDEX [IX_UserLoginId] ON [dbo].[PersonSession]([UserLoginId]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_InteractionDeviceTypeId' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE INDEX [IX_InteractionDeviceTypeId] ON [dbo].[PersonSession]([InteractionDeviceTypeId]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_AuthenticationComponentId' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE INDEX [IX_AuthenticationComponentId] ON [dbo].[PersonSession]([AuthenticationComponentId]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_IsActive' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE INDEX [IX_IsActive] ON [dbo].[PersonSession]([IsActive]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_LastActivityDateTime' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE INDEX [IX_LastActivityDateTime] ON [dbo].[PersonSession]([LastActivityDateTime]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_CreatedByPersonAliasId' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE INDEX [IX_CreatedByPersonAliasId] ON [dbo].[PersonSession]([CreatedByPersonAliasId]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_ModifiedByPersonAliasId' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE INDEX [IX_ModifiedByPersonAliasId] ON [dbo].[PersonSession]([ModifiedByPersonAliasId]);
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_Guid' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE UNIQUE INDEX [IX_Guid] ON [dbo].[PersonSession]([Guid]);
END" );
    }

    /// <summary>
    /// Adds the filtered unique indexes that back the race-free
    /// upsert-with-unique-key pattern used by
    /// PersonSessionService.FindOrCreateApiKeySession and
    /// FindOrCreateLegacyUpgradeSession.
    /// </summary>
    private void AddPersonSessionUniqueIndexes()
    {
        /*
            11/30/26 - CLAUDE

            ApiKey sessions allow one active row per UserLogin (CreationSource = 4,
            IsActive = 1). Legacy upgrade sessions allow one row per UserLogin and
            IssuedDateTime (CreationSource = 5). Component, Impersonation and
            UserToken sessions deliberately have no uniqueness constraint, since
            several concurrent sessions per UserLogin are legitimate for them.

            The legacy index uses its EF6 name, IX_UserLoginId_IssuedDateTime. The
            ApiKey index cannot use its EF6 name, IX_UserLoginId, because the
            plain foreign key index above already has it. Filtered indexes are
            named IX_{key columns} followed by a descriptive suffix, so it is
            IX_UserLoginId_ActiveApiKey. Databases that ran the EF6 migration
            have it as IX_ApiKey_UserLoginId and get it renamed.

            Reason: Filtered unique indexes enforce one session per key under concurrency.
        */
        Sql( @"
IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] IN ( 'IX_UserLoginId_ActiveApiKey', 'IX_ApiKey_UserLoginId' ) AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX [IX_UserLoginId_ActiveApiKey] ON [dbo].[PersonSession]
    (
        [UserLoginId] ASC
    ) WHERE [UserLoginId] IS NOT NULL AND [CreationSource] = 4 AND [IsActive] = 1;
END

IF EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_ApiKey_UserLoginId' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    EXEC sp_rename N'dbo.PersonSession.IX_ApiKey_UserLoginId', N'IX_UserLoginId_ActiveApiKey', N'INDEX';
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] IN ( 'IX_UserLoginId_IssuedDateTime', 'IX_Legacy_UserLoginId_IssuedDateTime' ) AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    CREATE UNIQUE NONCLUSTERED INDEX [IX_UserLoginId_IssuedDateTime] ON [dbo].[PersonSession]
    (
        [UserLoginId] ASC,
        [IssuedDateTime] ASC
    ) WHERE [UserLoginId] IS NOT NULL AND [CreationSource] = 5;
END

IF EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = 'IX_Legacy_UserLoginId_IssuedDateTime' AND [object_id] = OBJECT_ID( 'dbo.PersonSession' ) )
BEGIN
    EXEC sp_rename N'dbo.PersonSession.IX_Legacy_UserLoginId_IssuedDateTime', N'IX_UserLoginId_IssuedDateTime', N'INDEX';
END" );
    }

    /// <summary>
    /// Adds the InteractionSession.PersonSessionId column with its foreign key.
    /// The index is added by a job, see <see cref="AddInteractionSessionPersonSessionIdIndexJob"/>.
    /// </summary>
    private void AddInteractionSessionPersonSessionId()
    {
        Sql( @"
IF COL_LENGTH( 'dbo.InteractionSession', 'PersonSessionId' ) IS NULL
BEGIN
    ALTER TABLE [dbo].[InteractionSession] ADD [PersonSessionId] [int];
END

IF NOT EXISTS ( SELECT 1 FROM [sys].[foreign_keys] WHERE [name] = 'FK_dbo.InteractionSession_dbo.PersonSession_PersonSessionId' )
BEGIN
    ALTER TABLE [dbo].[InteractionSession] ADD CONSTRAINT [FK_dbo.InteractionSession_dbo.PersonSession_PersonSessionId] FOREIGN KEY ([PersonSessionId]) REFERENCES [dbo].[PersonSession] ([Id]);
END" );
    }

    /// <summary>
    /// Adds a post update job to add the InteractionSession.PersonSessionId index.
    /// This is done in a job rather than in the migration because building an
    /// index on a large InteractionSession table can take several minutes. It
    /// runs at 2 AM because the build blocks writes to the table.
    /// </summary>
    private void AddInteractionSessionPersonSessionIdIndexJob()
    {
        RockMigrationHelper.AddPostUpdateServiceJob(
            name: "Rock Update Helper v21.0 - Add InteractionSession PersonSessionId Index",
            description: "This job will add an index on the PersonSessionId column of the InteractionSession table.",
            jobType: "Rock.Jobs.PostV21AddInteractionSessionPersonSessionIdIndex",
            cronExpression: "0 0 2 1/1 * ? *",
            guid: Rock.SystemGuid.ServiceJob.DATA_MIGRATIONS_210_ADD_INTERACTION_SESSION_PERSON_SESSION_ID_INDEX );
    }

    /// <summary>
    /// Adds the default rules that only let Rock Administrators view sessions.
    /// </summary>
    private void AddPersonSessionSecurity()
    {
        /*
            12/15/26 - CLAUDE

            An entity type without its own rules inherits the Global Default
            rules, which let all users view. Overriding IsAllowedByDefault does
            not change that, because it is only used when no rule matches at
            all. Edit and Administrate are already limited to Rock
            Administrators by the Global Default rules.

            Reason: Sessions show who is signed in and how, so they are not viewable by everyone.
        */
        RockMigrationHelper.UpdateEntityType( "Rock.Model.PersonSession", Rock.SystemGuid.EntityType.PERSON_SESSION, true, true );

        RockMigrationHelper.AddSecurityAuthForEntityType( "Rock.Model.PersonSession",
            0,
            Authorization.VIEW,
            true,
            Rock.SystemGuid.Group.GROUP_ADMINISTRATORS,
            ( int ) SpecialRole.None,
            "62951003-C9CE-43AF-B90A-18BEBCE1EC6B" );

        RockMigrationHelper.AddSecurityAuthForEntityType( "Rock.Model.PersonSession",
            1,
            Authorization.VIEW,
            false,
            null,
            ( int ) SpecialRole.AllUsers,
            "BD7E9E8A-056A-46CC-9325-7C6D677D4364" );
    }
}
