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
using System.ComponentModel;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Ai;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Doors;
using Rock.Communication.Chat.Platform.Session;
using Rock.Utility.ExtensionMethods;
using Rock.ViewModels.Blocks.Communication.Chat.ChatLeaderboard;
using Rock.Web.UI.Controls;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// Who has Chat Points, for the people chat admits, on any page of the organization's own.
    /// </summary>
    /// <remarks>
    /// The chat platform decides whom the person looking may see on it. Looking never enrols
    /// anyone in chat.
    /// </remarks>

    [DisplayName( "Chat Leaderboard" )]
    [Category( "Communication > Chat" )]
    [Description( "Shows who has Chat Points in the last 7 days, the last 30 days and of all time, drawn by a Lava template." )]
    [IconCssClass( "ti ti-trophy" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    #region Block Attributes

    [CodeEditorField( "Template",
        Key = AttributeKey.Template,
        Description = "The Lava that draws the leaderboard. It can use Period ('week' for the last 7 days, 'month' for the last 30, or 'all'), People (each with Place, Name, PhotoUrl, Points and ProfileUrl), Mine (Place, Points and IsTied), PeopleCount and PointsIconUrl. Names are what people typed, so write them with the Escape filter.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 400,
        IsRequired = false,
        DefaultValue = DefaultTemplate,
        Order = 0 )]

    [LavaCommandsField( "Enabled Lava Commands",
        Key = AttributeKey.EnabledLavaCommands,
        Description = "The Lava commands the template may use.",
        IsRequired = false,
        Order = 1 )]

    [IntegerField( "Number of People",
        Key = AttributeKey.NumberOfPeople,
        Description = "How many people to show at most, up to 2,000.",
        IsRequired = false,
        DefaultIntegerValue = DefaultNumberOfPeople,
        Order = 2 )]

    #endregion Block Attributes

    [Rock.SystemGuid.EntityTypeGuid( "F19A3543-C059-48A4-8F6F-8B1DD1A9E205" )]
    [Rock.SystemGuid.BlockTypeGuid( "C334BA0C-A171-47B5-A392-A92220E2AD27" )]
    public class ChatLeaderboard : RockBlockType
    {
        #region Keys

        private static class AttributeKey
        {
            public const string Template = "Template";

            public const string EnabledLavaCommands = "EnabledLavaCommands";

            public const string NumberOfPeople = "NumberOfPeople";
        }

        #endregion Keys

        #region Fields

        private const string DefaultTemplate = "{% include '~/Assets/Lava/ChatLeaderboard.lava' %}";

        private const int DefaultNumberOfPeople = 50;

        #endregion Fields

        #region Properties

        /// <summary>
        /// Gets or sets who asks the platform as the person. Replaced by tests.
        /// </summary>
        internal ChatPersonClient Client { get; set; } = ChatPersonClient.Default;

        #endregion Properties

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            // The chat's token sheet, which the period and the states without a list are drawn with.
            RequestContext.Response.AddCssLink( RequestContext.ResolveRockUrl( "~/Styles/Blocks/Communication/Chat/chat.css" ), true );

            return null;
        }

        #endregion Methods

        #region Block Actions

        /// <summary>
        /// Reads the leaderboard for one period, drawn by the block's template.
        /// </summary>
        /// <param name="period">The period: week, month or all.</param>
        /// <returns>The leaderboard, or a sentence saying why the person is shown none.</returns>
        [BlockAction]
        public async Task<BlockActionResult> GetLeaderboard( string period )
        {
            if ( period == null || !ChatDoorHelper.LeaderboardPeriods.ContainsKey( period ) )
            {
                return ActionBadRequest( "Choose one of the periods shown." );
            }

            var person = GetCurrentPerson();
            if ( person == null )
            {
                return ActionOk( new ChatLeaderboardBag { Notice = "Sign in to see who has points." } );
            }

            var configuration = ChatPlatformConfigurationService.Read();
            if ( !ChatSessionHelper.IsAdmitted( RequestContext, configuration, RockContext ) )
            {
                return ActionOk( new ChatLeaderboardBag { Notice = ChatDoorHelper.LeaderboardClosedNotice } );
            }

            var count = GetAttributeValue( AttributeKey.NumberOfPeople ).AsIntegerOrNull() ?? DefaultNumberOfPeople;
            var leaderboard = await ChatDoorHelper.ReadLeaderboardAsync( person, period, count, Render, configuration, Client, RockContext, CancellationToken.None );

            return leaderboard != null
                ? ActionOk( leaderboard )
                : new BlockActionResult( HttpStatusCode.ServiceUnavailable, "Chat did not answer. Try again in a moment." );
        }

        /// <summary>
        /// Draws the block's template, or the one Rock ships where the setting is blank.
        /// </summary>
        private string Render( System.Collections.Generic.Dictionary<string, object> leaderboard )
        {
            var fields = RequestContext.GetCommonMergeFields();
            foreach ( var field in leaderboard )
            {
                fields[field.Key] = field.Value;
            }

            var template = GetAttributeValue( AttributeKey.Template );

            return ( template.IsNullOrWhiteSpace() ? DefaultTemplate : template ).ResolveMergeFields( fields, null, GetAttributeValue( AttributeKey.EnabledLavaCommands ) );
        }

        #endregion Block Actions
    }
}
