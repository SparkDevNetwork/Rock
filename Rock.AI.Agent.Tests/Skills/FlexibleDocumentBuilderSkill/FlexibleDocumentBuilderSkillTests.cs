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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Classes;
using Rock.AI.Agent.Classes.Skills.FlexibleDocumentBuilderSkill;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;

namespace Rock.AI.Agent.Tests.Skills.FlexibleDocumentBuilderSkill;

/// <summary>
/// Mocked-database unit tests for the content rules of
/// <see cref="Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill.AddOrUpdateFlexibleDocument"/>:
/// content must be a JSON object, and the model documentation version is
/// recorded in it.
/// </summary>
[TestClass]
public class FlexibleDocumentBuilderSkillTests
{
    #region AddOrUpdateFlexibleDocument

    [TestMethod]
    public void AddOrUpdateFlexibleDocument_AddWithArrayContent_ReturnsErrorAndAddsNothing()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.EDIT, model.Id );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.AddOrUpdateFlexibleDocument( definition: new FlexibleDocumentDefinition
        {
            ModelKey = model.Key,
            ContentJson = new SetOrClear<string> { Value = "[{\"status\":\"open\"}]" }
        } );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "contentJson must be a JSON object, not an array" ) ), string.Join( " | ", result.GetErrorMessages() ) );
        Assert.IsFalse( rockContext.Set<FlexibleDocument>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateFlexibleDocument_AddWithScalarContent_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.EDIT, model.Id );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.AddOrUpdateFlexibleDocument( definition: new FlexibleDocumentDefinition
        {
            ModelKey = model.Key,
            ContentJson = new SetOrClear<string> { Value = "42" }
        } );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "contentJson must be a JSON object" ) ), string.Join( " | ", result.GetErrorMessages() ) );
    }

    [TestMethod]
    public void AddOrUpdateFlexibleDocument_AddWithObjectContent_StampsModelVersion()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 3 );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.EDIT, model.Id );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.AddOrUpdateFlexibleDocument( definition: new FlexibleDocumentDefinition
        {
            ModelKey = model.Key,
            Name = new SetOrClear<string> { Value = "Stamped" },
            ContentJson = new SetOrClear<string> { Value = "{\"status\":\"open\",\"_modelVersion\":99}" }
        } );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " | ", result.GetErrorMessages() ?? Enumerable.Empty<string>() ) );

        var document = rockContext.Set<FlexibleDocument>().Single();
        Assert.AreEqual( "{\"status\":\"open\",\"_modelVersion\":3}", document.ContentJson );
    }

    [TestMethod]
    public void AddOrUpdateFlexibleDocument_AddWithPrimaryLinkWithoutRelatedEntityEdit_ReturnsErrorAndAddsNothing()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        var campus = SeedCampus( rockContext, 20 );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.EDIT, model.Id );
        MockAuthorizationHelper.AllowAllUsers<Campus>( rockContext, Authorization.VIEW );
        MockAuthorizationHelper.DenyAllUsers<RelatedEntity>( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.AddOrUpdateFlexibleDocument( definition: new FlexibleDocumentDefinition
        {
            ModelKey = model.Key,
            ContentJson = new SetOrClear<string> { Value = "{\"status\":\"open\"}" },
            PrimaryLink = new SetOrClear<FlexibleDocumentPrimaryLinkDefinition>
            {
                Value = new FlexibleDocumentPrimaryLinkDefinition
                {
                    LinkedEntityTypeGuid = Rock.SystemGuid.EntityType.CAMPUS,
                    LinkedEntityIdKey = campus.IdKey
                }
            }
        } );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "not authorized to edit RelatedEntity links" ) ), string.Join( " | ", result.GetErrorMessages() ) );
        Assert.IsFalse( rockContext.Set<FlexibleDocument>().Any() );
        Assert.IsFalse( rockContext.Set<RelatedEntity>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateFlexibleDocument_ReplacePrimaryLinkTarget_ClearsRelationshipMetadata()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        var document = SeedDocument( rockContext, 30, model );
        SeedCampus( rockContext, 20 );
        var newCampus = SeedCampus( rockContext, 21 );
        var link = SeedPrimaryLink( rockContext, 40, document, 20 );
        AllowLinkWrites( rockContext, model );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.AddOrUpdateFlexibleDocument( document.IdKey, new FlexibleDocumentDefinition
        {
            PrimaryLink = CreatePrimaryLink( newCampus )
        } );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " | ", result.GetErrorMessages() ?? Enumerable.Empty<string>() ) );
        Assert.AreEqual( 1, rockContext.Set<RelatedEntity>().Count() );
        Assert.AreEqual( newCampus.Id, link.TargetEntityId );
        Assert.IsNull( link.QualifierValue );
        Assert.IsNull( link.Quantity );
        Assert.IsNull( link.Note );
        Assert.IsNull( link.AdditionalSettingsJson );
    }

    [TestMethod]
    public void AddOrUpdateFlexibleDocument_ReapplySamePrimaryLinkTarget_KeepsRelationshipMetadata()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        var document = SeedDocument( rockContext, 30, model );
        var campus = SeedCampus( rockContext, 20 );
        var link = SeedPrimaryLink( rockContext, 40, document, 20 );
        AllowLinkWrites( rockContext, model );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.AddOrUpdateFlexibleDocument( document.IdKey, new FlexibleDocumentDefinition
        {
            PrimaryLink = CreatePrimaryLink( campus )
        } );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " | ", result.GetErrorMessages() ?? Enumerable.Empty<string>() ) );
        Assert.AreEqual( campus.Id, link.TargetEntityId );
        Assert.AreEqual( "qualifier", link.QualifierValue );
        Assert.AreEqual( 2, link.Quantity );
        Assert.AreEqual( "note", link.Note );
        Assert.AreEqual( "{\"a\":1}", link.AdditionalSettingsJson );
    }

    #endregion AddOrUpdateFlexibleDocument

    #region DeleteFlexibleDocument

    [TestMethod]
    public void DeleteFlexibleDocument_WithLinkWithoutRelatedEntityEdit_ReturnsErrorAndKeepsDocument()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        var document = SeedDocument( rockContext, 30, model );
        SeedIncomingLink( rockContext, 40, document, SeedCampus( rockContext, 20 ) );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.EDIT, model.Id );
        MockAuthorizationHelper.DenyAllUsers<RelatedEntity>( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.DeleteFlexibleDocument( document.IdKey );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "not authorized to edit RelatedEntity links" ) ), string.Join( " | ", result.GetErrorMessages() ) );
        Assert.IsTrue( rockContext.Set<FlexibleDocument>().Any() );
        Assert.IsTrue( rockContext.Set<RelatedEntity>().Any() );
    }

    [TestMethod]
    public void DeleteFlexibleDocument_WithLinkAndRelatedEntityEdit_DeletesDocumentAndLink()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        var document = SeedDocument( rockContext, 30, model );
        SeedIncomingLink( rockContext, 40, document, SeedCampus( rockContext, 20 ) );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.EDIT, model.Id );
        MockAuthorizationHelper.AllowAllUsers<RelatedEntity>( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.DeleteFlexibleDocument( document.IdKey );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " | ", result.GetErrorMessages() ?? Enumerable.Empty<string>() ) );
        Assert.IsFalse( rockContext.Set<FlexibleDocument>().Any() );
        Assert.IsFalse( rockContext.Set<RelatedEntity>().Any() );
    }

    #endregion DeleteFlexibleDocument

    #region GetFlexibleDocument

    [TestMethod]
    public void GetFlexibleDocument_WithLinkToUnviewableEntity_LeavesLinkOut()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        var document = SeedDocument( rockContext, 30, model );
        SeedIncomingLink( rockContext, 40, document, SeedCampus( rockContext, 20 ) );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.VIEW, model.Id );
        MockAuthorizationHelper.DenyAllUsers<Campus>( rockContext, Authorization.VIEW );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.GetFlexibleDocument( document.IdKey );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " | ", result.GetErrorMessages() ?? Enumerable.Empty<string>() ) );
        Assert.AreEqual( 0, ( ( FlexibleDocumentDetailResult ) result.GetContent() ).Links.Count );
    }

    [TestMethod]
    public void GetFlexibleDocument_WithLinkToViewableEntity_ReturnsLink()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        var document = SeedDocument( rockContext, 30, model );
        var campus = SeedCampus( rockContext, 20 );
        SeedIncomingLink( rockContext, 40, document, campus );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.VIEW, model.Id );
        MockAuthorizationHelper.AllowAllUsers<Campus>( rockContext, Authorization.VIEW );
        MockAuthorizationHelper.AllowAllUsers<RelatedEntity>( rockContext, Authorization.VIEW );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.GetFlexibleDocument( document.IdKey );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " | ", result.GetErrorMessages() ?? Enumerable.Empty<string>() ) );
        var link = ( ( FlexibleDocumentDetailResult ) result.GetContent() ).Links.Single();
        Assert.AreEqual( campus.IdKey, link.LinkedEntityIdKey );
    }

    [TestMethod]
    public void GetFlexibleDocument_WithUnviewableLinkRow_LeavesLinkOut()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        var document = SeedDocument( rockContext, 30, model );
        SeedIncomingLink( rockContext, 40, document, SeedCampus( rockContext, 20 ) );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.VIEW, model.Id );
        MockAuthorizationHelper.AllowAllUsers<Campus>( rockContext, Authorization.VIEW );
        MockAuthorizationHelper.DenyAllUsers<RelatedEntity>( rockContext, Authorization.VIEW );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.GetFlexibleDocument( document.IdKey );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " | ", result.GetErrorMessages() ?? Enumerable.Empty<string>() ) );
        Assert.AreEqual( 0, ( ( FlexibleDocumentDetailResult ) result.GetContent() ).Links.Count );
    }

    #endregion GetFlexibleDocument

    #region ApplyStoredDocumentationVersion

    [TestMethod]
    public void ApplyStoredDocumentationVersion_WithOmittedVersion_KeepsStoredVersion()
    {
        var documentation = new FlexibleDocumentModelDocumentation { Version = 1 };

        var error = Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill.ApplyStoredDocumentationVersion( CreateModel( 3 ), null, documentation );

        Assert.IsNull( error );
        Assert.AreEqual( 3, documentation.Version );
    }

    [TestMethod]
    public void ApplyStoredDocumentationVersion_WithLowerVersion_ReturnsError()
    {
        var documentation = new FlexibleDocumentModelDocumentation { Version = 2 };

        var error = Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill.ApplyStoredDocumentationVersion( CreateModel( 3 ), 2, documentation );

        StringAssert.Contains( error, "lower than the model's current version 3" );
    }

    [TestMethod]
    public void ApplyStoredDocumentationVersion_WithSameOrHigherVersion_Accepts()
    {
        Assert.IsNull( Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill.ApplyStoredDocumentationVersion( CreateModel( 3 ), 3, new FlexibleDocumentModelDocumentation { Version = 3 } ) );
        Assert.IsNull( Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill.ApplyStoredDocumentationVersion( CreateModel( 3 ), 4, new FlexibleDocumentModelDocumentation { Version = 4 } ) );
    }

    [TestMethod]
    public void ApplyStoredDocumentationVersion_WithProseDocumentation_TreatsStoredVersionAsOne()
    {
        var model = new FlexibleDocumentModel { Key = "Prose", Documentation = "Plain prose written before the structured contract." };
        var documentation = new FlexibleDocumentModelDocumentation { Version = 5 };

        Assert.IsNull( Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill.ApplyStoredDocumentationVersion( model, null, documentation ) );
        Assert.AreEqual( 1, documentation.Version );
    }

    #endregion ApplyStoredDocumentationVersion
    #region GetFlexibleDocumentModel

    [TestMethod]
    public void GetFlexibleDocumentModel_WithNullEntriesInStoredDocumentation_ReturnsRawText()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var currentPerson = MockData.CreatePerson( rockContext, "Current", "Person" );
        var model = SeedModel( rockContext, 10, 1 );
        model.Documentation = "{\"version\":2,\"properties\":[null],\"links\":[null]}";
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.VIEW, model.Id );

        var skill = CreateSkill( scope.App, rockContext, currentPerson );

        var result = skill.GetFlexibleDocumentModel( key: model.Key );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " | ", result.GetErrorMessages() ?? Enumerable.Empty<string>() ) );
        var detail = ( FlexibleDocumentModelDetailResult ) result.GetContent();
        Assert.IsNull( detail.Documentation );
        Assert.AreEqual( model.Documentation, detail.DocumentationText );
    }

    [TestMethod]
    public void GetReadableDocumentation_WithValidContract_ReturnsContract()
    {
        Assert.IsNotNull( Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill.GetReadableDocumentation( CreateModel( 2 ) ) );
    }

    #endregion GetFlexibleDocumentModel


    #region Support

    /// <summary>
    /// Creates an unsaved model whose structured documentation has the
    /// specified version.
    /// </summary>
    private static FlexibleDocumentModel CreateModel( int documentationVersion )
    {
        return new FlexibleDocumentModel
        {
            Key = "VersionedModel",
            Documentation = $"{{ \"version\": {documentationVersion}, \"properties\": [ {{ \"name\": \"status\", \"type\": \"string\", \"isRequired\": true, \"description\": \"The status.\" }} ], \"ownership\": \"Unused.\", \"examplePayload\": {{ \"status\": \"open\" }} }}"
        };
    }

    /// <summary>
    /// Seeds a document of the model and returns it.
    /// </summary>
    private static FlexibleDocument SeedDocument( RockContext rockContext, int id, FlexibleDocumentModel model )
    {
        var document = new FlexibleDocument
        {
            Id = id,
            Guid = Guid.NewGuid(),
            FlexibleDocumentModelId = model.Id,
            FlexibleDocumentModel = model,
            Name = $"Document {id}",
            ContentJson = "{\"status\":\"open\"}",
            IsActive = true
        };

        rockContext.Set<FlexibleDocument>().Add( document );

        return document;
    }

    /// <summary>
    /// Seeds a campus to link documents to and returns it.
    /// </summary>
    private static Campus SeedCampus( RockContext rockContext, int id )
    {
        var campus = new Campus
        {
            Id = id,
            Guid = Guid.NewGuid(),
            Name = $"Campus {id}"
        };

        rockContext.Set<Campus>().Add( campus );

        return campus;
    }

    /// <summary>
    /// Allows everyone to edit the model's documents and to view and edit
    /// links and campuses, so link writes are authorized.
    /// </summary>
    private static void AllowLinkWrites( RockContext rockContext, FlexibleDocumentModel model )
    {
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.EDIT, model.Id );
        MockAuthorizationHelper.AllowAllUsers<FlexibleDocumentModel>( rockContext, Authorization.VIEW, model.Id );
        MockAuthorizationHelper.AllowAllUsers<Campus>( rockContext, Authorization.VIEW );
        MockAuthorizationHelper.AllowAllUsers<RelatedEntity>( rockContext, Authorization.EDIT );
        MockAuthorizationHelper.AllowAllUsers<RelatedEntity>( rockContext, Authorization.VIEW );
    }

    /// <summary>
    /// Builds a primaryLink value pointing at the campus.
    /// </summary>
    private static SetOrClear<FlexibleDocumentPrimaryLinkDefinition> CreatePrimaryLink( Campus campus )
    {
        return new SetOrClear<FlexibleDocumentPrimaryLinkDefinition>
        {
            Value = new FlexibleDocumentPrimaryLinkDefinition
            {
                LinkedEntityTypeGuid = Rock.SystemGuid.EntityType.CAMPUS,
                LinkedEntityIdKey = campus.IdKey
            }
        };
    }

    /// <summary>
    /// Seeds the document's primary link to a campus, with relationship
    /// metadata set, and returns it.
    /// </summary>
    private static RelatedEntity SeedPrimaryLink( RockContext rockContext, int id, FlexibleDocument document, int campusId )
    {
        var link = new RelatedEntity
        {
            Id = id,
            Guid = Guid.NewGuid(),
            SourceEntityTypeId = Rock.Web.Cache.EntityTypeCache.Get<FlexibleDocument>().Id,
            SourceEntityId = document.Id,
            TargetEntityTypeId = Rock.Web.Cache.EntityTypeCache.Get<Campus>().Id,
            TargetEntityId = campusId,
            PurposeKey = RelatedEntityPurposeKey.FlexibleDocumentPrimary,
            QualifierValue = "qualifier",
            Quantity = 2,
            Note = "note",
            AdditionalSettingsJson = "{\"a\":1}"
        };

        rockContext.Set<RelatedEntity>().Add( link );

        return link;
    }

    /// <summary>
    /// Seeds a link owned by another entity that points at the document.
    /// </summary>
    private static void SeedIncomingLink( RockContext rockContext, int id, FlexibleDocument document, Campus source )
    {
        rockContext.Set<RelatedEntity>().Add( new RelatedEntity
        {
            Id = id,
            Guid = Guid.NewGuid(),
            SourceEntityTypeId = Rock.Web.Cache.EntityTypeCache.Get<Campus>().Id,
            SourceEntityId = source.Id,
            TargetEntityTypeId = Rock.Web.Cache.EntityTypeCache.Get<FlexibleDocument>().Id,
            TargetEntityId = document.Id,
            PurposeKey = "TEST-LINK"
        } );
    }

    private static Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill CreateSkill( IServiceProvider serviceProvider, RockContext rockContext, Rock.Model.Person currentPerson )
    {
        return AgentSkillTestFactory.CreateSkill<Rock.AI.Agent.Skills.FlexibleDocumentBuilderSkill>( serviceProvider, new TestAgentRequestContext( rockContext, currentPerson ) );
    }

    /// <summary>
    /// Seeds an active model whose structured documentation has the specified
    /// version, and returns it.
    /// </summary>
    private static FlexibleDocumentModel SeedModel( RockContext rockContext, int id, int documentationVersion )
    {
        var model = new FlexibleDocumentModel
        {
            Id = id,
            Guid = Guid.NewGuid(),
            Key = $"TestModel{id}",
            Name = $"Test Model {id}",
            IsActive = true,
            Documentation = $"{{ \"version\": {documentationVersion}, \"properties\": [ {{ \"name\": \"status\", \"type\": \"string\", \"isRequired\": true, \"description\": \"The status.\" }} ], \"ownership\": \"Unused.\", \"examplePayload\": {{ \"status\": \"open\" }} }}"
        };

        rockContext.Set<FlexibleDocumentModel>().Add( model );

        return model;
    }

    #endregion Support
}
