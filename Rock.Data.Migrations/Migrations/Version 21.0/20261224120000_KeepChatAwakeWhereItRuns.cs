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
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Model;
using Rock.SystemKey;

namespace Rock.Data.Migrations;

/// <summary>
/// Chat is installed asleep: its jobs do not run, and its pages have no address and no place in a
/// menu until it is turned on. Earlier previews installed it awake. This keeps it awake, with every
/// setting as it was, where it is set up, and puts it to sleep where it is not.
/// </summary>
/// <remarks>
/// Everything is found by the Guid chat shipped it with. On a Rock that never had an earlier preview
/// there is nothing to find.
/// </remarks>
[SqlMigration( 20261224120000, "21.0" )]
internal class KeepChatAwakeWhereItRuns : Migration
{
    #region Constants

    private const string OldThemeName = "Chat";

    private const string ChatRouteGuid = "F2268A12-159F-464D-BDEA-FE428101C887";

    private const string LoginRouteGuid = "2470CB0E-3D72-44B4-BEFE-A995B84AD175";

    private const string AgentGuid = "9E243883-0814-4BD3-A37E-192010400469";

    /// <summary>
    /// The rule that lets everybody signed in open the assistant.
    /// </summary>
    private const string AgentAllowGuid = "62273140-6112-495B-AF6B-F8171809FE1C";

    /// <summary>
    /// The rule an earlier preview closed an organization's own page with, when it put chat on it.
    /// </summary>
    private const string AdoptedPageDenyGuid = "C16D29ED-3FE9-4C63-B495-F4FCDD100B4D";

    /// <summary>
    /// What each switch means where none was ever stored.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, bool> Switches = new Dictionary<string, bool>
    {
        ["AreChatProfilesVisible"] = false,
        ["IsOpenDirectMessagingAllowed"] = false,
        ["AreGifsEnabled"] = false,
        ["AreLinkPreviewsEnabled"] = false,
        ["IsAiConnectionAllowed"] = false,
        ["IsDesktopTestAppAllowed"] = false,
        ["IsMissedEmailEnabled"] = true
    };

    #endregion Constants

    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        // Asked before the theme is renamed, which is what tells the two shapes apart.
        var isOldSite = SqlScalar( $"SELECT 1 FROM [Site] WHERE [Guid] = '{AddChatSite.SiteGuid}' AND [Theme] = '{OldThemeName}'" ) != null;

        // Asked before the words are corrected, which are the other thing that tells them apart.
        var shownBefore = ShownBefore( isOldSite );

        RenameTheme();
        CorrectWords();

        var stored = SqlScalar( $@"
SELECT TOP 1 [DefaultValue] FROM [Attribute]
WHERE [EntityTypeId] IS NULL AND [EntityTypeQualifierColumn] = '{Rock.Model.Attribute.SYSTEM_SETTING_QUALIFIER}'
    AND [Key] = '{SystemSetting.CHAT_PLATFORM_CONFIGURATION}'
ORDER BY [Id]" ) as string;

        if ( stored.IsNullOrWhiteSpace() )
        {
            PutToSleep( isOldSite );
            return;
        }

        var settings = Parse( stored );
        if ( settings == null )
        {
            // Whether chat runs here cannot be told, so nothing is stopped. Once somebody repairs them
            // they name a tenant and say nothing of being wanted, which Rock reads as on.
            return;
        }

        if ( Value( settings, "TenantId" ).AsGuidOrNull().HasValue )
        {
            KeepAwake( settings, isOldSite, shownBefore );
        }
        else
        {
            PutToSleep( isOldSite );
        }
    }

    #region Both

    private void RenameTheme()
    {
        // Only chat's own theme, by its Guid. A theme named Chat may be the organization's.
        Sql( $@"
IF NOT EXISTS (SELECT 1 FROM [Theme] WHERE [RootPath] = '/Themes/{AddChatSite.ThemeName}')
    UPDATE [Theme] SET [Name] = '{AddChatSite.ThemeName}', [RootPath] = '/Themes/{AddChatSite.ThemeName}'
    WHERE [Guid] = '{AddChatSite.ThemeGuid}';

UPDATE [Site] SET [Theme] = '{AddChatSite.ThemeName}' WHERE [Guid] = '{AddChatSite.SiteGuid}' AND [Theme] = '{OldThemeName}';" );
    }

    /// <summary>
    /// Replaces the words chat shipped with, and only where nobody changed them.
    /// </summary>
    private void CorrectWords()
    {
        Sql( $@"
UPDATE [ServiceJob] SET [Description] = REPLACE( [Description], 'this church', 'this organization' )
WHERE ( [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB}'
        AND [Description] = 'Sends this church''s people, channels, memberships and badges to the chat platform, as a whole picture each time.' )
    OR ( [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}'
        AND [Description] = 'Takes the events the chat platform holds for this church and delivers them, such as the email for chat messages a person missed while away.' );

UPDATE [Page] SET [Description] = 'The organization''s chat bots: what each posted, and posting as one.'
WHERE [Guid] = '{SystemGuid.Page.CHAT_BOTS}' AND [Description] = 'The church''s chat bots: what each posted, and posting as one.';

UPDATE [AIAgent] SET [Instructions] = REPLACE( [Instructions], 'You help one person with their own chat at their church.', 'You help one person with their own chat at their organization.' )
WHERE [Guid] = '{AgentGuid}';" );
    }

    #endregion Both

    #region Where chat is set up

    private void KeepAwake( JObject settings, bool isOldSite, List<string> shownBefore )
    {
        if ( isOldSite )
        {
            NameTheChatPage( settings );
        }

        AddWhereMissing( settings, "IsWanted", true );
        AddWhereMissing( settings, "IsDoorOpen", true );

        foreach ( var item in Switches )
        {
            AddWhereMissing( settings, item.Key, item.Value );
        }

        AddWhereMissing( settings, "WokenObjectGuids", new JArray( shownBefore.Select( guid => guid.ToLowerInvariant() ) ) );

        // Not RockMigrationHelper.UpdateSystemSetting, which leaves the persisted copy as it was.
        Sql( $@"
UPDATE [Attribute] SET [DefaultValue] = N'{settings.ToString( Formatting.None ).Replace( "'", "''" )}', [IsDefaultPersistedValueDirty] = 1
WHERE [EntityTypeId] IS NULL AND [EntityTypeQualifierColumn] = '{Rock.Model.Attribute.SYSTEM_SETTING_QUALIFIER}'
    AND [Key] = '{SystemSetting.CHAT_PLATFORM_CONFIGURATION}';" );
    }

    /// <summary>
    /// What this organization has already been shown. Whatever it hid or stopped since stays so, and
    /// what it has not been shown yet is woken when Rock starts.
    /// </summary>
    /// <remarks>
    /// This update makes whatever an earlier preview had not made yet, asleep, so that a row is there
    /// proves nothing. One was there before if it shows or runs, still has the words it was first made
    /// with, or was edited since. The previews made them in this order, so where one was there the ones
    /// before it were too.
    /// </remarks>
    private List<string> ShownBefore( bool isOldSite )
    {
        var hasBots = isOldSite || IsPageOlder( SystemGuid.Page.CHAT_BOTS );
        var hasReports = hasBots || IsPageOlder( SystemGuid.Page.CHAT_REPORTS );
        var hasEvents = hasReports || IsJobOlder( SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB );
        var hasSync = hasEvents || IsJobOlder( SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB );
        var hasAgent = SqlScalar( $"SELECT 1 FROM [Auth] WHERE [Guid] = '{AgentAllowGuid}'" ) != null
            || SqlScalar( $"SELECT 1 FROM [AIAgent] WHERE [Guid] = '{AgentGuid}' AND ( [ModifiedDateTime] IS NOT NULL OR [Instructions] LIKE '%at their church.%' )" ) != null;

        var shown = new List<string>();

        void Add( bool isShown, params string[] guids )
        {
            if ( isShown )
            {
                shown.AddRange( guids );
            }
        }

        Add( hasSync, SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB );
        Add( hasEvents, SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB );
        Add( hasReports, SystemGuid.Page.CHAT_REPORTS );
        Add( hasBots, SystemGuid.Page.CHAT_BOTS );
        Add( isOldSite, AddChatSite.ChatPageGuid, AddChatSite.LoginPageGuid, ChatRouteGuid, LoginRouteGuid );
        Add( hasAgent, AgentGuid );

        return shown;
    }

    private bool IsJobOlder( string guid )
    {
        return SqlScalar( $@"
SELECT 1 FROM [ServiceJob] WHERE [Guid] = '{guid}' AND ( [IsActive] = 1 OR [Description] NOT IN (
    'Sends this organization''s people, channels, memberships and badges to the chat platform, as a whole picture each time.',
    'Takes the events the chat platform holds for this organization and delivers them, such as the email for chat messages a person missed while away.' ) )" ) != null;
    }

    private bool IsPageOlder( string guid )
    {
        return SqlScalar( $@"
SELECT 1 FROM [Page] WHERE [Guid] = '{guid}'
    AND ( [DisplayInNavWhen] <> {( int ) DisplayInNavWhen.Never} OR [ModifiedDateTime] IS NOT NULL OR [Description] LIKE 'The church''s chat bots%' )" ) != null;
    }

    /// <summary>
    /// Where an earlier preview put chat on a page that was there before, that page is chat's now.
    /// It takes the Guid chat ships its page with, and everything that names it follows.
    /// </summary>
    private void NameTheChatPage( JObject settings )
    {
        var page = SqlScalar( $@"
SELECT p.[Guid] FROM [Site] s
JOIN [Page] p ON p.[Id] = s.[DefaultPageId]
WHERE s.[Guid] = '{AddChatSite.SiteGuid}' AND p.[Guid] <> '{AddChatSite.ChatPageGuid}'
    AND EXISTS (SELECT 1 FROM [Block] b JOIN [BlockType] t ON t.[Id] = b.[BlockTypeId]
        WHERE b.[PageId] = p.[Id] AND t.[Guid] = '{AddChatSite.ChatBlockTypeGuid}')
    AND NOT EXISTS (SELECT 1 FROM [Page] WHERE [Guid] = '{AddChatSite.ChatPageGuid}')" ) as Guid?;

        if ( page.HasValue )
        {
            Sql( $@"
UPDATE [Page] SET [Guid] = '{AddChatSite.ChatPageGuid}' WHERE [Guid] = '{page}';

IF NOT EXISTS (SELECT 1 FROM [Block] WHERE [Guid] = '{AddChatSite.ChatBlockGuid}')
    UPDATE [Block] SET [Guid] = '{AddChatSite.ChatBlockGuid}'
    WHERE [Id] = (SELECT TOP 1 b.[Id] FROM [Block] b
        JOIN [BlockType] t ON t.[Id] = b.[BlockTypeId]
        JOIN [Page] p ON p.[Id] = b.[PageId]
        WHERE p.[Guid] = '{AddChatSite.ChatPageGuid}' AND t.[Guid] = '{AddChatSite.ChatBlockTypeGuid}' ORDER BY b.[Id]);" );

            Follow( page.Value, AddChatSite.ChatPageGuid );

            if ( Value( settings, "ChatPageGuid" ).AsGuidOrNull() == page )
            {
                settings.GetValue( "ChatPageGuid", StringComparison.OrdinalIgnoreCase ).Replace( AddChatSite.ChatPageGuid.ToLowerInvariant() );
            }
        }

        var route = SqlScalar( $@"
SELECT TOP 1 r.[Guid] FROM [PageRoute] r JOIN [Page] p ON p.[Id] = r.[PageId]
WHERE p.[Guid] = '{AddChatSite.ChatPageGuid}' AND r.[Route] = 'chat'
    AND NOT EXISTS (SELECT 1 FROM [PageRoute] WHERE [Guid] = '{ChatRouteGuid}')
ORDER BY r.[Id]" ) as Guid?;

        if ( route.HasValue )
        {
            Sql( $"UPDATE [PageRoute] SET [Guid] = '{ChatRouteGuid}' WHERE [Guid] = '{route}';" );
            Follow( route.Value, ChatRouteGuid );
        }
    }

    /// <summary>
    /// Changes a Guid in every setting that holds a link to a page, which stores the page's and
    /// sometimes the route's.
    /// </summary>
    private void Follow( Guid from, string to )
    {
        Sql( $@"
DECLARE @FieldTypeId int = (SELECT [Id] FROM [FieldType] WHERE [Guid] = '{SystemGuid.FieldType.PAGE_REFERENCE}');

UPDATE v SET [Value] = REPLACE( v.[Value], '{from}', '{to.ToLowerInvariant()}' ), [IsPersistedValueDirty] = 1
FROM [AttributeValue] v JOIN [Attribute] a ON a.[Id] = v.[AttributeId]
WHERE a.[FieldTypeId] = @FieldTypeId AND v.[Value] LIKE '%{from}%';

UPDATE [Attribute] SET [DefaultValue] = REPLACE( [DefaultValue], '{from}', '{to.ToLowerInvariant()}' ), [IsDefaultPersistedValueDirty] = 1
WHERE [FieldTypeId] = @FieldTypeId AND [DefaultValue] LIKE '%{from}%';" );
    }

    #endregion Where chat is set up

    #region Where chat is not set up

    private void PutToSleep( bool isOldSite )
    {
        // A job staff gave other work is theirs, whichever Guid it has.
        Sql( $@"
UPDATE [ServiceJob] SET [IsActive] = 0
WHERE [IsActive] = 1
    AND ( ( [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB}' AND [Class] = 'Rock.Jobs.ChatPlatformSync' )
        OR ( [Guid] = '{SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}' AND [Class] = 'Rock.Jobs.ChatPlatformEvents' ) );

UPDATE [Page] SET [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never}
WHERE [Guid] IN ( '{SystemGuid.Page.CHAT_REPORTS}', '{SystemGuid.Page.CHAT_BOTS}' );

DELETE FROM [Auth] WHERE [Guid] = '{AgentAllowGuid}';" );

        if ( !isOldSite )
        {
            return;
        }

        // An earlier preview may have put chat's block and rule on a page of the organization's.
        // Chat gets a page of its own, and only what is chat's leaves the other.
        new AddChatSite { Connection = Connection, Transaction = Transaction }.Up();

        Sql( $@"
UPDATE [Block] SET [PageId] = (SELECT [Id] FROM [Page] WHERE [Guid] = '{AddChatSite.ChatPageGuid}')
WHERE [Guid] = '{AddChatSite.ChatBlockGuid}';

DELETE FROM [Auth] WHERE [Guid] = '{AdoptedPageDenyGuid}';

-- An address is chat's only while it leads to a page of chat's.
DECLARE @Routes TABLE ( [Id] int );
INSERT INTO @Routes
SELECT r.[Id] FROM [PageRoute] r JOIN [Page] p ON p.[Id] = r.[PageId]
WHERE r.[Guid] IN ( '{ChatRouteGuid}', '{LoginRouteGuid}' )
    AND p.[Guid] IN ( '{AddChatSite.ChatPageGuid}', '{AddChatSite.LoginPageGuid}' );

UPDATE [Site] SET [DefaultPageRouteId] = NULL WHERE [DefaultPageRouteId] IN (SELECT [Id] FROM @Routes);
UPDATE [Site] SET [LoginPageRouteId] = NULL WHERE [LoginPageRouteId] IN (SELECT [Id] FROM @Routes);
UPDATE [Site] SET [ChangePasswordPageRouteId] = NULL WHERE [ChangePasswordPageRouteId] IN (SELECT [Id] FROM @Routes);
UPDATE [Site] SET [CommunicationPageRouteId] = NULL WHERE [CommunicationPageRouteId] IN (SELECT [Id] FROM @Routes);
UPDATE [Site] SET [RegistrationPageRouteId] = NULL WHERE [RegistrationPageRouteId] IN (SELECT [Id] FROM @Routes);
UPDATE [Site] SET [PageNotFoundPageRouteId] = NULL WHERE [PageNotFoundPageRouteId] IN (SELECT [Id] FROM @Routes);
UPDATE [ConnectionType] SET [ConnectionRequestDetailPageRouteId] = NULL WHERE [ConnectionRequestDetailPageRouteId] IN (SELECT [Id] FROM @Routes);

DELETE FROM [PageRoute] WHERE [Id] IN (SELECT [Id] FROM @Routes);" );
    }

    #endregion Where chat is not set up

    #region The settings

    /// <summary>
    /// The settings with every value kept as written, dates included, or null where they are not JSON.
    /// </summary>
    private static JObject Parse( string json )
    {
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

    private static void AddWhereMissing( JObject settings, string name, JToken value )
    {
        if ( settings.GetValue( name, StringComparison.OrdinalIgnoreCase ) == null )
        {
            settings.Add( name, value );
        }
    }

    #endregion The settings
}
