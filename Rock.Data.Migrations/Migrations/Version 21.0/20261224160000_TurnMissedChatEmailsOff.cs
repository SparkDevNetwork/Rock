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
using System.IO;
using System.Linq;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.SystemKey;

namespace Rock.Data.Migrations;

/// <summary>
/// Where chat is set up, turns missed message emails off.
/// </summary>
/// <remarks>
/// An update must not start sending email by itself. An update before this one wrote the switch down as
/// on where nobody had chosen, so a stored "on" cannot be told from the default and is turned off as
/// well, also where an administrator chose it. They turn it on again in Chat Configuration.
/// </remarks>
[SqlMigration( 20261224160000, "21.0" )]
internal class TurnMissedChatEmailsOff : Migration
{
    /// <summary>
    /// Which stored setting is the one Rock reads.
    /// </summary>
    private static readonly string WhichSetting = $@"[EntityTypeId] IS NULL AND [EntityTypeQualifierColumn] = '{Rock.Model.Attribute.SYSTEM_SETTING_QUALIFIER}'
    AND ISNULL([EntityTypeQualifierValue], '') = '' AND [Key] = '{SystemSetting.CHAT_PLATFORM_CONFIGURATION}'";

    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        var settings = Parse( SqlScalar( $"SELECT TOP 1 [DefaultValue] FROM [Attribute] WHERE {WhichSetting} ORDER BY [Id]" ) as string );

        // Settings that cannot be read say nothing of whether chat is set up. Once they are repaired,
        // Rock reads a switch that is not there as off.
        if ( settings == null || !Value( settings, "TenantId" ).AsGuidOrNull().HasValue )
        {
            return;
        }

        const string name = "IsMissedEmailEnabled";

        var stored = settings.Properties().Where( p => p.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) ).ToList();
        stored.ForEach( p => p.Value = false );

        if ( !stored.Any() )
        {
            settings.Add( name, false );
        }

        // Not RockMigrationHelper.UpdateSystemSetting, which leaves the persisted copy as it was.
        Sql( $@"
UPDATE [Attribute] SET [DefaultValue] = N'{settings.ToString( Formatting.None ).Replace( "'", "''" )}', [IsDefaultPersistedValueDirty] = 1
WHERE {WhichSetting};" );
    }

    /// <summary>
    /// The settings with every value kept as written, dates included, or null where they are not JSON.
    /// </summary>
    private static JObject Parse( string json )
    {
        if ( json.IsNullOrWhiteSpace() )
        {
            return null;
        }

        try
        {
            using var reader = new JsonTextReader( new StringReader( json ) ) { DateParseHandling = DateParseHandling.None };

            return JObject.Load( reader );
        }
        catch ( JsonException )
        {
            return null;
        }
    }

    private static string Value( JObject settings, string name )
    {
        return settings.GetValue( name, StringComparison.OrdinalIgnoreCase )?.ToString();
    }
}
