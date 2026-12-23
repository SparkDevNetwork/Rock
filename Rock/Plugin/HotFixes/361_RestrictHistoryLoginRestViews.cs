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

namespace Rock.Plugin.HotFixes
{
    /// <summary>
    /// Limits View access on the v1 history logins REST controller to administrators and staff, while preserving custom
    /// security.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 361, "17.14" )]
    public class RestrictHistoryLoginRestViews : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            /*
                12/11/2026 - JPH

                Login history reads inherit the general REST controller View rules.
                Append allowances for administrators and staff plus a terminal denial, only when this controller has
                no terminal View rule. Existing specific rules and action rules continue to win. Register a missing
                controller by its generated identity so a fresh installation gets this restriction before controller
                discovery runs.

                Reason: Login history must not be readable by roles that cannot see it in Rock.
            */
            Sql( @"
DECLARE @ControllerClassName NVARCHAR(500) = 'Rock.Rest.Controllers.HistoryLoginsController';
DECLARE @ControllerGuid UNIQUEIDENTIFIER = '7FB2A06A-2372-475B-ACF5-6E8AB1485311';
DECLARE @RestControllerEntityTypeId INT = ( SELECT [Id] FROM [EntityType] WHERE [Guid] = '65CDFD5B-A9AA-48FA-8D22-669612D5EA7D' );

IF @RestControllerEntityTypeId IS NULL
BEGIN
    THROW 51000, 'History login REST security requires the RestController entity type.', 1;
END;

IF ( SELECT COUNT(*) FROM [RestController] WHERE [ClassName] = @ControllerClassName ) > 1
BEGIN
    THROW 51000, 'History login REST security found ambiguous controller registrations.', 1;
END;

DECLARE @ControllerId INT = ( SELECT [Id] FROM [RestController] WHERE [ClassName] = @ControllerClassName );

IF EXISTS
(
    SELECT 1 FROM [RestController]
    WHERE [Guid] = @ControllerGuid
        AND ( @ControllerId IS NULL OR [Id] <> @ControllerId )
)
BEGIN
    THROW 51000, 'History login REST security found a conflicting controller identifier.', 1;
END;

IF @ControllerId IS NULL
BEGIN
    INSERT INTO [RestController] ( [Name], [ClassName], [Guid] )
    VALUES ( 'HistoryLogins', @ControllerClassName, @ControllerGuid );

    SET @ControllerId = CONVERT( INT, SCOPE_IDENTITY() );
END;

IF NOT EXISTS
(
    SELECT 1 FROM [Auth]
    WHERE [EntityTypeId] = @RestControllerEntityTypeId
        AND [EntityId] = @ControllerId
        AND [Action] = 'View'
        AND [SpecialRole] = 1
)
BEGIN
    DECLARE @NextOrder BIGINT = ISNULL
    (
        ( SELECT MAX( CONVERT( BIGINT, [Order] ) ) FROM [Auth]
          WHERE [EntityTypeId] = @RestControllerEntityTypeId
            AND [EntityId] = @ControllerId
            AND [Action] = 'View' ), -1
    ) + 1;

    DECLARE @AllowedRoles TABLE ( [Sequence] INT NOT NULL, [GroupId] INT NOT NULL, [AuthGuid] UNIQUEIDENTIFIER NOT NULL );

    INSERT INTO @AllowedRoles ( [Sequence], [GroupId], [AuthGuid] )
    SELECT [r].[Sequence], [g].[Id], [r].[AuthGuid]
    FROM
    (
        VALUES
            ( 0, CONVERT( UNIQUEIDENTIFIER, '628C51A8-4613-43ED-A18D-4A6FB999273E' ), CONVERT( UNIQUEIDENTIFIER, '27020FE5-6FBE-46D5-BEB4-BE18F969AF1E' ) ),
            ( 1, CONVERT( UNIQUEIDENTIFIER, '2C112948-FF4C-46E7-981A-0257681EADF4' ), CONVERT( UNIQUEIDENTIFIER, 'EE946630-66B6-4577-BC62-2710DC6E183A' ) ),
            ( 2, CONVERT( UNIQUEIDENTIFIER, '300BA2C8-49A3-44BA-A82A-82E3FD8C3745' ), CONVERT( UNIQUEIDENTIFIER, 'DEF8C9A1-7819-45E6-83DB-B2D1E5BB8F1E' ) )
    ) AS [r] ( [Sequence], [GroupGuid], [AuthGuid] )
    INNER JOIN [Group] AS [g] ON [g].[Guid] = [r].[GroupGuid]
    WHERE NOT EXISTS
        (
            SELECT 1 FROM [Auth] AS [a]
            WHERE [a].[EntityTypeId] = @RestControllerEntityTypeId
                AND [a].[EntityId] = @ControllerId
                AND [a].[Action] = 'View'
                AND [a].[AllowOrDeny] = 'A'
                AND [a].[SpecialRole] = 0
                AND [a].[GroupId] = [g].[Id]
        )
        AND NOT EXISTS ( SELECT 1 FROM [Auth] AS [a] WHERE [a].[Guid] = [r].[AuthGuid] );

    DECLARE @AllowCount INT = ( SELECT COUNT(*) FROM @AllowedRoles );

    IF @NextOrder + @AllowCount > 2147483647
    BEGIN
        THROW 51000, 'History login REST security cannot append rules beyond the maximum security order.', 1;
    END;

    DECLARE @Now DATETIME = GETDATE();

    INSERT INTO [Auth]
    (
        [EntityTypeId], [EntityId], [Order], [Action], [AllowOrDeny],
        [SpecialRole], [GroupId], [PersonAliasId], [Guid], [CreatedDateTime], [ModifiedDateTime]
    )
    SELECT
        @RestControllerEntityTypeId, @ControllerId,
        @NextOrder + ROW_NUMBER() OVER ( ORDER BY [Sequence] ) - 1, 'View', 'A',
        0, [GroupId], NULL, [AuthGuid], @Now, @Now
    FROM @AllowedRoles;

    SET @NextOrder = @NextOrder + @AllowCount;

    IF NOT EXISTS ( SELECT 1 FROM [Auth] WHERE [Guid] = '8B0CBCB9-C8F5-4D0E-89EE-50E94966D1D2' )
    BEGIN
        INSERT INTO [Auth]
        (
            [EntityTypeId], [EntityId], [Order], [Action], [AllowOrDeny],
            [SpecialRole], [GroupId], [PersonAliasId], [Guid], [CreatedDateTime], [ModifiedDateTime]
        )
        VALUES
        (
            @RestControllerEntityTypeId, @ControllerId, @NextOrder, 'View', 'D',
            1, NULL, NULL, '8B0CBCB9-C8F5-4D0E-89EE-50E94966D1D2', @Now, @Now
        );
    END;
END;
" );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            // Down migrations are not yet supported in plug-in migrations.
        }
    }
}
