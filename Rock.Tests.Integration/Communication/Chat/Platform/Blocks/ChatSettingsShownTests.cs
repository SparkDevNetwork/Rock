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
using System.Collections.Generic;
using System.Data.Entity;
using System.Linq;
using System.Net;
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Blocks;
using Rock.Blocks.Crm.PersonDetail;
using Rock.Blocks.Group;
using Rock.Communication.Chat;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Crm.PersonDetail.EditPerson;
using Rock.ViewModels.Blocks.Group.GroupDetail;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks
{
    /// <summary>
    /// The group page and the person page show and save chat's settings on a church that has only
    /// this chat, with no keys for the chat provider Rock shipped before it.
    /// </summary>
    [TestClass]
    public class ChatSettingsShownTests : DatabaseTestsBase
    {
        [TestMethod]
        public void TheGroupPageShowsAndSavesARoomsChatSettings()
        {
            WithoutStreamKeys( scene =>
            {
                var room = scene.Fixture.AddChannel( scene.Fixture.SharedGroupTypeId, "Set by staff" );
                var group = scene.Group( room );

                using ( var rockContext = new RockContext() )
                {
                    // The group page takes only the types shown in the group tree.
                    new GroupTypeService( rockContext ).Get( group.GroupTypeId ).ShowInNavigation = true;
                    rockContext.SaveChanges();

                    var block = CreateBlock<GroupDetail>( rockContext, "GroupId", group.Id );
                    var options = ( GroupTypeOptionsBag ) block.GetGroupTypeOptions( group.GroupTypeId ).Content;
                    Assert.IsTrue( options.IsChatSectionVisible, "the group page shows the Chat section" );

                    var save = block.Save( new ValidPropertiesBox<GroupBag>
                    {
                        Bag = new GroupBag { IdKey = group.IdKey, IsChatEnabledOverride = false },
                        ValidProperties = new List<string> { nameof( GroupBag.IsChatEnabledOverride ) }
                    } );
                    Assert.AreEqual( HttpStatusCode.OK, save.StatusCode, save.Error );
                }

                Assert.AreEqual( false, scene.Group( room ).IsChatEnabledOverride, "and turning chat off there is saved" );
            } );
        }

        [TestMethod]
        public void ThePersonPageShowsAndSavesAPersonsChatSettings()
        {
            WithoutStreamKeys( scene =>
            {
                var personId = scene.AddChatPerson( "SetByStaff", isOpenDmAllowed: true );

                using ( var rockContext = new RockContext() )
                {
                    var block = CreateBlock<EditPerson>( rockContext, "PersonId", personId );
                    var box = ( DetailBlockBox<EditPersonBag, EditPersonOptionsBag> ) block.GetObsidianBlockInitialization();
                    Assert.IsNull( box.ErrorMessage, box.ErrorMessage );
                    Assert.IsTrue( box.Options.IsChatVisible, "the person page shows the chat settings" );

                    var save = block.Save( new ValidPropertiesBox<EditPersonBag>
                    {
                        Bag = new EditPersonBag { IdKey = box.Entity.IdKey, IsChatOpenDirectMessageAllowed = false },
                        ValidProperties = new List<string> { nameof( EditPersonBag.IsChatOpenDirectMessageAllowed ) }
                    } );
                    Assert.AreEqual( HttpStatusCode.OK, save.StatusCode, save.Error );
                }

                Assert.AreEqual( false, scene.Person( personId ).IsChatOpenDirectMessageAllowed, "and turning off open direct messages there is saved" );
            } );
        }

        /// <summary>
        /// Runs a test in a church with this chat set up and no keys for the provider before it.
        /// </summary>
        private static void WithoutStreamKeys( Action<ChatDoorScene> test )
        {
            var stored = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.CHAT_CONFIGURATION );

            try
            {
                ChatHelper.SaveChatConfiguration( new ChatConfiguration() );

                using ( var scene = new ChatDoorScene() )
                {
                    test( scene );
                }
            }
            finally
            {
                Rock.Web.SystemSettings.SetValue( Rock.SystemKey.SystemSetting.CHAT_CONFIGURATION, stored );
            }
        }

        /// <summary>
        /// Builds a block as a page request does, for a Rock administrator.
        /// </summary>
        private static TBlock CreateBlock<TBlock>( RockContext rockContext, string pageParameter, int id )
            where TBlock : RockBlockType, new()
        {
            var blockTypeGuid = typeof( TBlock ).GetCustomAttribute<Rock.SystemGuid.BlockTypeGuidAttribute>().Guid;

            // The other pages that hold the group page's block take only the types they are about.
            var groupViewerGuid = Rock.SystemGuid.Page.GROUP_VIEWER.AsGuid();

            var blockCache = BlockCache.Get( new BlockService( rockContext ).Queryable()
                .Where( b => b.PageId.HasValue )
                .OrderByDescending( b => b.BlockType.Guid == blockTypeGuid )
                .ThenByDescending( b => b.Page.Guid == groupViewerGuid )
                .ThenBy( b => b.Id )
                .Select( b => b.Id )
                .First() );

            var administratorsGuid = Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid();
            var administrator = new GroupMemberService( rockContext ).Queryable()
                .Where( m => m.Group.Guid == administratorsGuid )
                .OrderBy( m => m.Id )
                .Select( m => m.Person )
                .First();

            var requestContext = ChatSyncProjectionFixture.RequestFor( administrator );
            requestContext.SetPageParameters( new Dictionary<string, string> { [pageParameter] = id.ToString() } );

            return new TBlock
            {
                RockContext = rockContext,
                RequestContext = requestContext,
                BlockCache = blockCache,
                PageCache = blockCache.Page
            };
        }
    }
}
