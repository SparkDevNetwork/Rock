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

using Newtonsoft.Json.Linq;

using Rock.SystemKey;

namespace Rock.Data.Migrations;

/// <summary>
/// Removes the Chat Ban List block from Chat Configuration, whose Banned People tab does its work.
/// The group and its members are not touched.
/// </summary>
/// <remarks>
/// A block somebody moved to another page stays there, and one set to list another group stays as it
/// is. So does the one of an organization that uses Stream chat, whose Chat Configuration has no
/// tabs, so the block is its only list there.
/// </remarks>
[SqlMigration( 20261224150000, "21.0" )]
internal class RemoveChatBanListBlock : Migration
{
    internal const string BlockGuid = "2C4B26B2-D16A-4536-B1E5-192C536C4AA8";

    internal const string PageGuid = "03FA9A18-545E-4158-AEA8-2C78AE582C50";

    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        if ( IsStreamChatUsed() )
        {
            return;
        }

        Sql( $@"
DECLARE @EntityTypeId int = (SELECT [Id] FROM [EntityType] WHERE [Name] = 'Rock.Model.Block');
DECLARE @BlockId int = (
    SELECT b.[Id] FROM [Block] b JOIN [Page] p ON p.[Id] = b.[PageId]
    WHERE b.[Guid] = '{BlockGuid}' AND p.[Guid] = '{PageGuid}'
        AND EXISTS (
            SELECT 1 FROM [AttributeValue] v JOIN [Attribute] a ON a.[Id] = v.[AttributeId]
            WHERE a.[EntityTypeId] = @EntityTypeId AND a.[Key] = 'Group' AND v.[EntityId] = b.[Id]
                AND v.[Value] = '{Rock.SystemGuid.Group.GROUP_CHAT_BAN_LIST}'));

IF @BlockId IS NOT NULL
BEGIN
    DELETE v FROM [AttributeValue] v JOIN [Attribute] a ON a.[Id] = v.[AttributeId]
    WHERE a.[EntityTypeId] = @EntityTypeId AND v.[EntityId] = @BlockId;

    DELETE FROM [Auth] WHERE [EntityTypeId] = @EntityTypeId AND [EntityId] = @BlockId;

    DELETE FROM [Block] WHERE [Id] = @BlockId;
END" );
    }

    /// <summary>
    /// Whether Stream's keys are stored and Rock Chat was never set up, which is when Chat
    /// Configuration shows Stream's settings.
    /// </summary>
    private bool IsStreamChatUsed()
    {
        var stream = Setting( SystemSetting.CHAT_CONFIGURATION );

        return ( Value( stream, "ApiKey" ).IsNotNullOrWhiteSpace() || Value( stream, "ApiSecret" ).IsNotNullOrWhiteSpace() )
            && !Value( Setting( SystemSetting.CHAT_PLATFORM_CONFIGURATION ), "TenantId" ).AsGuidOrNull().HasValue;
    }

    private JObject Setting( string key )
    {
        var stored = SqlScalar( $@"
SELECT TOP 1 [DefaultValue] FROM [Attribute]
WHERE [EntityTypeId] IS NULL AND [EntityTypeQualifierColumn] = '{Rock.Model.Attribute.SYSTEM_SETTING_QUALIFIER}'
    AND ISNULL([EntityTypeQualifierValue], '') = '' AND [Key] = '{key}'
ORDER BY [Id]" ) as string;

        return stored.FromJsonOrNull<JObject>();
    }

    private static string Value( JObject settings, string name )
    {
        return settings?.GetValue( name, StringComparison.OrdinalIgnoreCase )?.ToString();
    }
}
