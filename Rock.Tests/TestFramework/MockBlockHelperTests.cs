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
using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Attribute;
using Rock.Blocks;
using Rock.Configuration;
#if NET
using Rock.Enums.Core;
#endif
using Rock.Model;
using Rock.Security;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility.ExtensionMethods;

namespace Rock.Tests.TestFramework
{
    /// <summary>
    /// Tests for <see cref="MockBlockHelper"/>.
    /// </summary>
    [TestClass]
    public class MockBlockHelperTests
    {
        [TestMethod]
        public void CreateBlock_UsesPassedRockContext()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var rockContext = RockApp.Current.CreateRockContext();

                var block = MockBlockHelper.CreateBlock<TestBlock>( rockContext );

                Assert.AreSame( rockContext, block.RockContext );
            }
        }

        [TestMethod]
        public void CreateBlock_WithoutOptions_UsesDefaultSettingsAndAnonymousRequest()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var block = MockBlockHelper.CreateBlock<TestBlock>( RockApp.Current.CreateRockContext() );

                Assert.AreEqual( "Hello", block.GetAttributeValue( "Greeting" ) );
                Assert.IsNull( block.RequestContext.CurrentPerson );
            }
        }

        [TestMethod]
        public void CreateBlock_WithOptions_UsesPersonSettingsAndPageParameters()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var person = new Person { Id = 1001 };

                var block = MockBlockHelper.CreateBlock<TestBlock>( RockApp.Current.CreateRockContext(), new MockBlockOptions
                {
                    CurrentPerson = person,
                    AttributeValues = new Dictionary<string, string> { ["Greeting"] = "Welcome" },
                    PageParameters = new Dictionary<string, string> { ["GroupId"] = "42" }
                } );

                Assert.AreEqual( "Welcome", block.GetAttributeValue( "Greeting" ) );
                Assert.AreSame( person, block.RequestContext.CurrentPerson );
                Assert.AreEqual( "42", block.RequestContext.GetPageParameter( "GroupId" ) );
            }
        }

        [TestMethod]
        public void CreateBlock_WithNullDictionaries_UsesDefaultSettings()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var block = MockBlockHelper.CreateBlock<TestBlock>( RockApp.Current.CreateRockContext(), new MockBlockOptions
                {
                    AttributeValues = null,
                    PageParameters = null
                } );

                Assert.AreEqual( "Hello", block.GetAttributeValue( "Greeting" ) );
                Assert.IsEmpty( block.RequestContext.GetPageParameters() );
            }
        }

        [TestMethod]
        public void CreateBlock_ProvidesParentPageUrl()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var block = MockBlockHelper.CreateBlock<TestBlock>( RockApp.Current.CreateRockContext() );

                Assert.AreEqual( $"/page/{block.PageCache.ParentPage.Id}", block.GetParentPageUrlForTest() );
            }
        }

        [TestMethod]
        public void CreateBlock_CalledTwice_KeepsBlocksSeparate()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var rockContext = RockApp.Current.CreateRockContext();

                var firstBlock = MockBlockHelper.CreateBlock<TestBlock>( rockContext );
                var secondBlock = MockBlockHelper.CreateBlock<TestBlock>( rockContext, new MockBlockOptions
                {
                    AttributeValues = new Dictionary<string, string> { ["Greeting"] = "Welcome" }
                } );

                Assert.AreNotEqual( firstBlock.BlockCache.Id, secondBlock.BlockCache.Id );
                Assert.AreEqual( "Hello", firstBlock.GetAttributeValue( "Greeting" ) );
                Assert.AreEqual( "Welcome", secondBlock.GetAttributeValue( "Greeting" ) );
            }
        }

        [TestMethod]
        public void CreateBlock_WithSeededPage_UsesPageAndDefaultSettings()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var rockContext = RockApp.Current.CreateRockContext();
                var page = MockBlockHelper.SeedPage( rockContext, hasParentPage: false );

                var block = MockBlockHelper.CreateBlock<TestBlock>( rockContext, page );

                Assert.AreEqual( page.Id, block.PageCache.Id );
                Assert.IsNull( block.PageCache.ParentPage );
                Assert.AreEqual( "Hello", block.GetAttributeValue( "Greeting" ) );
            }
        }

        [TestMethod]
        public void CreateBlock_AllowsBlockToAddCssLink()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var block = MockBlockHelper.CreateBlock<TestBlock>( RockApp.Current.CreateRockContext() );

                // A fingerprinted link needs services that are only registered when Rock starts.
                block.ResponseContext.AddCssLink( "/Styles/test.css", true );
            }
        }

        [TestMethod]
        public void CreateBlock_ProvidesSiteSettings()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var block = MockBlockHelper.CreateBlock<TestBlock>( RockApp.Current.CreateRockContext() );

                Assert.IsFalse( block.PageCache.Layout.Site.DisablePredictableIds );
            }
        }

        [TestMethod]
        public void CreateBlock_WithPermissionForOnePerson_OnlyAuthorizesThatPerson()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var rockContext = RockApp.Current.CreateRockContext();
                var ted = MockData.CreatePerson( rockContext, "Ted", "Decker" );
                var cindy = MockData.CreatePerson( rockContext, "Cindy", "Decker" );

                var block = MockBlockHelper.CreateBlock<TestBlock>( rockContext, new MockBlockOptions { CurrentPerson = ted } );
                MockAuthorizationHelper.AddRule<Block>( rockContext, Authorization.EDIT, "A", block.BlockId, SpecialRole.None, ted.PrimaryAliasId );

                Assert.IsTrue( block.BlockCache.IsAuthorized( Authorization.EDIT, ted ) );
                Assert.IsFalse( block.BlockCache.IsAuthorized( Authorization.EDIT, cindy ) );
            }
        }

        /// <summary>
        /// A block with a single setting.
        /// </summary>
        [TextField( "Greeting", Key = "Greeting", DefaultValue = "Hello" )]
        private class TestBlock : RockBlockType
        {
            public string GetParentPageUrlForTest()
            {
                return this.GetParentPageUrl();
            }
        }
    }
}
