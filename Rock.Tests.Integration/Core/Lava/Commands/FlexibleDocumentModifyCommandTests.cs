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
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Integration.TestData;
using Rock.Tests.Integration.TestData.Core;
using Rock.Tests.Integration.TestFramework.Lava;
using Rock.Tests.Lava.Shared;
using Rock.Tests.Shared;
using Rock.Tests.Shared.Constants;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Core.Lava.Commands
{
    /// <summary>
    /// Verifies that flexible documents are secured only through their model:
    /// updates through the entity modify command are authorized by the
    /// document's model, rules on the document entity type are ignored, and
    /// the model cache reflects model changes without a restart.
    /// </summary>
    [TestClass]
    public class FlexibleDocumentModifyCommandTests : LavaIntegrationTestBase
    {
        #region Test Data

        private const string EditorRoleGuid = "6C0B6E62-3B5A-4C4F-9C8E-2F1D7A0B5E01";
        private const string EditorRoleName = "Test Flexible Document Editors";
        private const string AuthorizedModelKey = "TestFlexibleDocumentAuthorized";
        private const string OtherModelKey = "TestFlexibleDocumentOther";

        private static int _authorizedModelId;
        private static int _otherModelId;

        [ClassInitialize]
        public static void ClassInitialize( TestContext context )
        {
            using ( var rockContext = new RockContext() )
            {
                CleanupTestData( rockContext );

                var modelService = new FlexibleDocumentModelService( rockContext );

                var authorizedModel = new FlexibleDocumentModel { Key = AuthorizedModelKey, Name = "Authorized", Documentation = "Test model.", IsActive = true };
                var otherModel = new FlexibleDocumentModel { Key = OtherModelKey, Name = "Other", Documentation = "Test model.", IsActive = true };

                modelService.Add( authorizedModel );
                modelService.Add( otherModel );
                rockContext.SaveChanges();

                _authorizedModelId = authorizedModel.Id;
                _otherModelId = otherModel.Id;

                // A non-administrator (Bill Marble) in a security role that has
                // EDIT on exactly one model.
                SecurityDataManager.Instance.AddSecurityRole( rockContext, new SecurityDataManager.AddSecurityRoleActionArgs
                {
                    RoleName = EditorRoleName,
                    RoleGuid = EditorRoleGuid,
                    ReplaceIfExists = true
                } );

                TestDataHelper.Crm.AddGroupMembers( rockContext, TestDataHelper.Crm.AddGroupMemberArgs.New(
                    EditorRoleGuid,
                    TestGuids.TestPeople.BillMarble,
                    Rock.SystemGuid.GroupRole.GROUPROLE_SECURITY_GROUP_MEMBER,
                    replaceIfExists: true ) );

                var editorRole = new GroupService( rockContext ).Get( EditorRoleGuid.AsGuid() );

                Authorization.AllowSecurityRole( authorizedModel, Authorization.EDIT, editorRole, rockContext );
                rockContext.SaveChanges();

                Authorization.RefreshAction( authorizedModel.TypeId, authorizedModel.Id, Authorization.EDIT, rockContext );
                RoleCache.Get( EditorRoleGuid.AsGuid() );
            }
        }

        [ClassCleanup]
        public static void ClassCleanup()
        {
            using ( var rockContext = new RockContext() )
            {
                CleanupTestData( rockContext );
            }
        }

        private static void CleanupTestData( RockContext rockContext )
        {
            var modelKeys = new[] { AuthorizedModelKey, OtherModelKey };
            var modelService = new FlexibleDocumentModelService( rockContext );
            var documentService = new FlexibleDocumentService( rockContext );
            var authService = new AuthService( rockContext );

            var models = modelService.Queryable().Where( m => modelKeys.Contains( m.Key ) ).ToList();
            var modelIds = models.Select( m => m.Id ).ToList();
            var modelEntityTypeId = EntityTypeCache.Get<FlexibleDocumentModel>().Id;

            documentService.DeleteRange( documentService.Queryable().Where( d => modelIds.Contains( d.FlexibleDocumentModelId ) ).ToList() );
            authService.DeleteRange( authService.Queryable().Where( a => a.EntityTypeId == modelEntityTypeId && a.EntityId.HasValue && modelIds.Contains( a.EntityId.Value ) ).ToList() );
            modelService.DeleteRange( models );
            rockContext.SaveChanges();

            if ( new GroupService( rockContext ).Get( EditorRoleGuid.AsGuid() ) != null )
            {
                SecurityDataManager.Instance.DeleteSecurityRole( EditorRoleGuid );
            }
        }

        #endregion Test Data

        #region Support

        private static string RenderAsBillMarble( string template )
        {
            // One engine only: the templates write to the database, so
            // rendering them once per active engine would repeat the writes.
            var engine = LavaRenderTestHelper.CreateActiveEngines().First();
            var person = new PersonService( new RockContext() ).Get( TestGuids.TestPeople.BillMarble.AsGuid() );
            var options = new LavaRenderOptions
            {
                EnabledCommands = "RockEntityModify",
                MergeFields = new Dictionary<string, object> { { "CurrentPerson", person } }
            };

            return LavaRenderTestHelper.Render( engine, template, options ).Trim();
        }

        private static string GetUpdateTemplate( int documentId, string propertyName, string value )
        {
            return $@"
{{% modifyflexibledocument id:'{documentId}' return:'documentResult' %}}
    [[ property name:'{propertyName}' ]]{value}[[ endproperty ]]
    {{{{ documentResult.Success }}}}|{{{{ documentResult.ErrorMessage }}}}
{{% endmodifyflexibledocument %}}";
        }

        /// <summary>
        /// Creates a document directly, the way an administrator's endpoint or
        /// the agent skill would, so the tests can exercise the model-secured
        /// update path.
        /// </summary>
        private static FlexibleDocument CreateDocument( int modelId, string name )
        {
            using ( var rockContext = new RockContext() )
            {
                var document = new FlexibleDocument
                {
                    FlexibleDocumentModelId = modelId,
                    Name = name,
                    ContentJson = "{ \"status\": \"open\" }",
                    IsActive = true
                };

                new FlexibleDocumentService( rockContext ).Add( document );
                rockContext.SaveChanges();

                return document;
            }
        }

        private static FlexibleDocument GetDocument( int documentId )
        {
            using ( var rockContext = new RockContext() )
            {
                return new FlexibleDocumentService( rockContext ).Get( documentId );
            }
        }

        private static FlexibleDocument FindDocumentByName( string name )
        {
            using ( var rockContext = new RockContext() )
            {
                return new FlexibleDocumentService( rockContext ).Queryable().FirstOrDefault( d => d.Name == name );
            }
        }

        /// <summary>
        /// Gets a template that adds a document, supplying the model id only
        /// when <paramref name="modelId"/> is not <c>null</c>.
        /// </summary>
        private static string GetAddTemplate( string modelId, string name )
        {
            var modelIdProperty = modelId == null
                ? string.Empty
                : $"[[ property name:'FlexibleDocumentModelId' ]]{modelId}[[ endproperty ]]";

            return $@"
{{% modifyflexibledocument id:'0' return:'documentResult' %}}
    {modelIdProperty}
    [[ property name:'Name' ]]{name}[[ endproperty ]]
    [[ property name:'ContentJson' ]]{{}}[[ endproperty ]]
    {{{{ documentResult.Success }}}}|{{{{ documentResult.ErrorMessage }}}}
{{% endmodifyflexibledocument %}}";
        }

        #endregion Support

        [TestMethod]
        public void ModifyFlexibleDocument_UpdateWithModelEdit_Succeeds()
        {
            var document = CreateDocument( _authorizedModelId, $"Update {Guid.NewGuid():N}" );

            var output = RenderAsBillMarble( GetUpdateTemplate( document.Id, "IndexedInteger1", "42" ) );

            StringAssert.StartsWith( output, "true|" );
            Assert.AreEqual( 42, GetDocument( document.Id ).IndexedInteger1 );
        }

        [TestMethod]
        public void ModifyFlexibleDocument_UpdateWithoutModelEdit_IsRefusedAndWritesNothing()
        {
            var document = CreateDocument( _otherModelId, $"Other {Guid.NewGuid():N}" );

            var output = RenderAsBillMarble( GetUpdateTemplate( document.Id, "IndexedInteger1", "42" ) );

            StringAssert.StartsWith( output, "false|You do not have rights to modify this entity." );
            Assert.IsNull( GetDocument( document.Id ).IndexedInteger1 );
        }

        [TestMethod]
        public void ModifyFlexibleDocument_EntityTypeGrantDoesNotBypassModel()
        {
            // Rows are secured only by their model. A grant on the FlexibleDocument
            // entity type itself must not open a model the person cannot edit.
            var document = CreateDocument( _otherModelId, $"TypeGrant {Guid.NewGuid():N}" );
            var documentEntityTypeId = EntityTypeCache.Get<FlexibleDocument>().Id;

            using ( var rockContext = new RockContext() )
            {
                var editorRole = new GroupService( rockContext ).Get( EditorRoleGuid.AsGuid() );
                Authorization.AllowSecurityRole( new FlexibleDocument(), Authorization.EDIT, editorRole, rockContext );
                rockContext.SaveChanges();
                Authorization.RefreshAction( documentEntityTypeId, 0, Authorization.EDIT, rockContext );
            }

            try
            {
                var output = RenderAsBillMarble( GetUpdateTemplate( document.Id, "IndexedInteger1", "42" ) );

                StringAssert.StartsWith( output, "false|You do not have rights to modify this entity." );
                Assert.IsNull( GetDocument( document.Id ).IndexedInteger1 );
            }
            finally
            {
                using ( var rockContext = new RockContext() )
                {
                    var authService = new AuthService( rockContext );
                    var editorRoleId = new GroupService( rockContext ).Get( EditorRoleGuid.AsGuid() ).Id;
                    authService.DeleteRange( authService.Queryable().Where( a => a.EntityTypeId == documentEntityTypeId && ( a.EntityId == null || a.EntityId == 0 ) && a.GroupId == editorRoleId ).ToList() );
                    rockContext.SaveChanges();
                    Authorization.RefreshAction( documentEntityTypeId, 0, Authorization.EDIT, rockContext );
                }
            }
        }

        [TestMethod]
        public void ModifyFlexibleDocument_AddWithModelEdit_Succeeds()
        {
            // Bill Marble has EDIT on the model only, not through Global Default,
            // so the create must be authorized by the model it names.
            var name = $"Create {Guid.NewGuid():N}";

            var output = RenderAsBillMarble( GetAddTemplate( _authorizedModelId.ToString(), name ) );

            StringAssert.StartsWith( output, "true|" );
            Assert.AreEqual( _authorizedModelId, FindDocumentByName( name )?.FlexibleDocumentModelId );
        }

        [TestMethod]
        public void ModifyFlexibleDocument_AddWithoutModelEdit_IsRefusedAndWritesNothing()
        {
            var name = $"Create {Guid.NewGuid():N}";

            var output = RenderAsBillMarble( GetAddTemplate( _otherModelId.ToString(), name ) );

            StringAssert.StartsWith( output, "false|You do not have rights to modify this entity." );
            Assert.IsNull( FindDocumentByName( name ) );
        }

        [TestMethod]
        public void ModifyFlexibleDocument_AddWithoutModelId_IsRefusedAndWritesNothing()
        {
            var name = $"Create {Guid.NewGuid():N}";

            var output = RenderAsBillMarble( GetAddTemplate( null, name ) );

            StringAssert.StartsWith( output, "false|A FlexibleDocumentModelId property is required to add a flexible document." );
            Assert.IsNull( FindDocumentByName( name ) );
        }

        [TestMethod]
        public void ModifyFlexibleDocument_AddWithUnknownModelId_IsRefusedAndWritesNothing()
        {
            var name = $"Create {Guid.NewGuid():N}";

            var output = RenderAsBillMarble( GetAddTemplate( int.MaxValue.ToString(), name ) );

            StringAssert.StartsWith( output, $"false|Could not find the flexible document model with the id of '{int.MaxValue}'." );
            Assert.IsNull( FindDocumentByName( name ) );
        }

        [TestMethod]
        public void ModifyFlexibleDocument_MoveToModelWithoutEdit_IsRefusedAndWritesNothing()
        {
            // Bill can edit the document where it is, but moving it must also
            // meet the bar for creating it under the new model.
            var document = CreateDocument( _authorizedModelId, $"Move {Guid.NewGuid():N}" );

            var output = RenderAsBillMarble( GetUpdateTemplate( document.Id, "FlexibleDocumentModelId", _otherModelId.ToString() ) );

            StringAssert.StartsWith( output, "false|You do not have rights to modify this entity." );
            Assert.AreEqual( _authorizedModelId, GetDocument( document.Id ).FlexibleDocumentModelId );
        }

        [TestMethod]
        public void ModifyFlexibleDocument_UpdateWithUnchangedModelId_Succeeds()
        {
            var document = CreateDocument( _authorizedModelId, $"Same {Guid.NewGuid():N}" );

            var output = RenderAsBillMarble( GetUpdateTemplate( document.Id, "FlexibleDocumentModelId", _authorizedModelId.ToString() ) );

            StringAssert.StartsWith( output, "true|" );
            Assert.AreEqual( _authorizedModelId, GetDocument( document.Id ).FlexibleDocumentModelId );
        }

        [TestMethod]
        public void ModifyCampus_AddByNonAdministrator_IsStillDecidedByGlobalDefault()
        {
            // The model based check applies to flexible documents only. Other
            // entities keep the generic check, so a non-administrator still
            // cannot create a campus through Lava.
            var name = $"Campus {Guid.NewGuid():N}";
            var template = $@"
{{% modifycampus id:'0' return:'campusResult' %}}
    [[ property name:'Name' ]]{name}[[ endproperty ]]
    {{{{ campusResult.Success }}}}|{{{{ campusResult.ErrorMessage }}}}
{{% endmodifycampus %}}";

            var output = RenderAsBillMarble( template );

            StringAssert.StartsWith( output, "false|You do not have rights to modify this entity." );

            using ( var rockContext = new RockContext() )
            {
                Assert.IsNull( new CampusService( rockContext ).Queryable().FirstOrDefault( c => c.Name == name ) );
            }
        }

        [TestMethod]
        public void FlexibleDocumentParentAuthority_WithoutNavigationProperty_ResolvesModelFromCache()
        {
            var document = new FlexibleDocument { FlexibleDocumentModelId = _authorizedModelId };

            var parentAuthority = document.ParentAuthority;

            Assert.IsInstanceOfType( parentAuthority, typeof( FlexibleDocumentModelCache ) );
            Assert.AreEqual( _authorizedModelId, ( ( FlexibleDocumentModelCache ) parentAuthority ).Id );
        }

        [TestMethod]
        public void FlexibleDocumentIsAuthorized_WithoutNavigationProperty_UsesModelRules()
        {
            using ( var rockContext = new RockContext() )
            {
                var bill = new PersonService( rockContext ).Get( TestGuids.TestPeople.BillMarble.AsGuid() );

                var authorizedDocument = new FlexibleDocument { Id = 1, FlexibleDocumentModelId = _authorizedModelId };
                var otherDocument = new FlexibleDocument { Id = 1, FlexibleDocumentModelId = _otherModelId };

                Assert.IsTrue( authorizedDocument.IsAuthorized( Authorization.EDIT, bill ) );
                Assert.IsFalse( otherDocument.IsAuthorized( Authorization.EDIT, bill ) );
            }
        }

        [TestMethod]
        public void FlexibleDocumentModelCache_GetByKey_ReflectsChangesWithoutRestart()
        {
            var key = $"TestFlexibleDocumentCache{Guid.NewGuid():N}";

            Assert.IsNull( FlexibleDocumentModelCache.GetByKey( key ) );

            using ( var rockContext = new RockContext() )
            {
                var modelService = new FlexibleDocumentModelService( rockContext );
                var model = new FlexibleDocumentModel { Key = key, Name = "Before", Documentation = "Test model.", IsActive = true };
                modelService.Add( model );
                rockContext.SaveChanges();

                try
                {
                    var cached = FlexibleDocumentModelCache.GetByKey( key.ToLower() );
                    Assert.IsNotNull( cached );
                    Assert.AreEqual( "Before", cached.Name );

                    model.Name = "After";
                    rockContext.SaveChanges();

                    Assert.AreEqual( "After", FlexibleDocumentModelCache.GetByKey( key ).Name );
                }
                finally
                {
                    modelService.Delete( model );
                    rockContext.SaveChanges();
                }
            }

            Assert.IsNull( FlexibleDocumentModelCache.GetByKey( key ) );
        }
    }
}
