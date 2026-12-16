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
using System;
using System.Linq;
using System.Net;
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks;
using Rock.Blocks.Communication.Chat;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;
using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// Chat Configuration's save, driven through the block itself.
    /// </summary>
    /// <remarks>
    /// The line under the missed message email's settings is built from the settings as stored and
    /// the job that sends the emails, which only the block reads together, so a save that changes
    /// either answer is checked here rather than against the settings service alone.
    /// </remarks>
    [TestClass]
    public class ChatConfigurationSaveTests : DatabaseTestsBase
    {
        private const string NoChatPageLine = "Choose a chat page to send these emails.";

        [TestMethod]
        public void ChoosingAChatPageAnswersWithTheLineAsTheSaveLeftIt()
        {
            // This platform answers unknown calls with 404. The rest of the form must still work.
            using ( ChatPlatformSyncHelper.OverrideImmediateSync( new PlatformStandIn() ) )
            using ( var fixture = new ChatSyncProjectionFixture() )
            {
                const string kid = "kid-chat-configuration";
                fixture.StoreConfiguration( new ChatPlatformConfiguration
                {
                    TenantId = Guid.NewGuid(),
                    ProjectUrl = "https://example.supabase.co",
                    PublishableKey = "sb_publishable_test",
                    Kid = kid,
                    PrivateKey = ChatSyncProjectionFixture.CreateSigningKey( kid ).PrivateJwk,
                    IsMissedEmailEnabled = true
                } );

                var opened = Load();
                Assert.IsNull( opened.ArePointsEnabled );
                Assert.IsNotNull( opened.PointsAttributes );
                Assert.AreEqual( NoChatPageLine, opened.MissedEmailStatus?.Message, "the screen opens asking for a chat page" );

                opened.ChatPage = new PageRouteValueBag { Page = new ListItemBag { Value = Rock.SystemGuid.Page.EXTERNAL_HOMEPAGE } };

                BlockActionResult saved;
                using ( var rockContext = new RockContext() )
                {
                    saved = CreateBlock( rockContext ).SaveConfiguration( opened );
                }

                Assert.AreEqual( HttpStatusCode.OK, saved.StatusCode, saved.Error );
                var line = saved.Content as ChatMissedEmailStatusBag;
                Assert.IsNotNull( line, "the save answers with no line, so the screen keeps the one it opened with" );
                Assert.AreNotEqual( NoChatPageLine, line.Message, "the line still asks for the page just chosen" );

                var reopened = Load().MissedEmailStatus;
                Assert.AreEqual( reopened.Heading, line.Heading, "the save's line is the one the screen would open with" );
                Assert.AreEqual( reopened.Message, line.Message );
                Assert.AreEqual( reopened.IsWarning, line.IsWarning );
            }
        }

        [TestMethod]
        public void Points_RejectsANonIntegerPersonAttributeBeforeContactingThePlatform()
        {
            var other = AttributeCache.GetPersonAttributes()
                .First( a => a.IsActive && a.EntityTypeQualifierColumn.IsNullOrWhiteSpace()
                    && a.FieldType.Guid != Rock.SystemGuid.FieldType.INTEGER.AsGuid() );

            using ( ChatPlatformSyncHelper.OverrideImmediateSync( new PlatformStandIn() ) )
            using ( var rockContext = new RockContext() )
            {
                var result = CreateBlock( rockContext ).SaveConfiguration( new ChatConfigurationBag
                {
                    ArePointsEnabled = true,
                    PointsAttributeGuid = other.Guid.ToString()
                } );

                Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
                StringAssert.Contains( result.Error, "whole number" );
            }
        }

        #region Support

        /// <summary>
        /// The settings as the screen opens with them.
        /// </summary>
        private static ChatConfigurationBag Load()
        {
            using ( var rockContext = new RockContext() )
            {
                var box = ( ChatConfigurationInitializationBox ) CreateBlock( rockContext ).GetObsidianBlockInitialization();
                Assert.IsTrue( box.IsChatConfigured, "the church's chat settings were not stored" );

                return box.Configuration;
            }
        }

        /// <summary>
        /// Builds the block as a page request does, for a Rock administrator.
        /// </summary>
        /// <remarks>
        /// The block reads only its own authorization and the page's site, so any placed block will
        /// do; a Chat Configuration one is preferred when it exists.
        /// </remarks>
        private static ChatConfiguration CreateBlock( RockContext rockContext )
        {
            var blockTypeGuid = typeof( ChatConfiguration ).GetCustomAttribute<Rock.SystemGuid.BlockTypeGuidAttribute>().Guid;

            var blockId = new BlockService( rockContext ).Queryable()
                .Where( b => b.PageId.HasValue )
                .OrderByDescending( b => b.BlockType.Guid == blockTypeGuid )
                .ThenBy( b => b.Id )
                .Select( b => b.Id )
                .First();

            var blockCache = BlockCache.Get( blockId );

            var administratorsGuid = Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid();
            var administrator = new GroupMemberService( rockContext ).Queryable()
                .Where( m => m.Group.Guid == administratorsGuid )
                .OrderBy( m => m.Id )
                .Select( m => m.Person )
                .First();

            return new ChatConfiguration
            {
                RockContext = rockContext,
                RequestContext = ChatSyncProjectionFixture.RequestFor( administrator ),
                BlockCache = blockCache,
                PageCache = blockCache.Page
            };
        }

        #endregion Support
    }
}
