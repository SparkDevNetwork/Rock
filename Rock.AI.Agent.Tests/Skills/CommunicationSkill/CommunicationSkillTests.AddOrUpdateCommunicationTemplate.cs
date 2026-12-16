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
using Rock.AI.Agent.Utilities;
using Rock.Configuration;
using Rock.Enums.AI.Agent;
using Rock.Lava;
using Rock.Lava.Fluid;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Tests.Skills.CommunicationSkill;

public partial class CommunicationSkillTests
{
    #region AddOrUpdateCommunicationTemplate

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_WithValidData_UpdatesTemplate()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var template = SeedCommunicationTemplate( rockContext, 300, "Original Name" );

        // A category and SMS from number so the navigation-property update
        // branches and the result's Category / SmsFromSystemPhoneNumber mappings
        // are all exercised.
        var category = new Category
        {
            Id = 310,
            Guid = new Guid( "b1000001-0000-4000-8000-000000000001" ),
            Name = "Template Category",
            EntityTypeId = EntityTypeCache.Get<Rock.Model.CommunicationTemplate>( true, rockContext ).Id
        };
        rockContext.Set<Category>().Add( category );

        var smsFromNumber = new SystemPhoneNumber
        {
            Id = 320,
            Guid = new Guid( "b1000002-0000-4000-8000-000000000002" ),
            Name = "Main SMS Number"
        };
        rockContext.Set<SystemPhoneNumber>().Add( smsFromNumber );

        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.AddOrUpdateCommunicationTemplate(
            communicationTemplateIdKey: IdHasher.Instance.GetHash( template.Id ),
            name: "Renamed",
            description: new SetOrClear<string> { Value = "An updated description." },
            categoryIdKey: new SetOrClear<string> { Value = IdHasher.Instance.GetHash( category.Id ) },
            isActive: true,
            fromName: new SetOrClear<string> { Value = "From Person" },
            fromEmail: new SetOrClear<string> { Value = "from@example.org" },
            replyToEmail: new SetOrClear<string> { Value = "reply@example.org" },
            cc: new SetOrClear<string> { Value = "cc@example.org" },
            bcc: new SetOrClear<string> { Value = "bcc@example.org" },
            smsFromSystemPhoneNumberIdKey: new SetOrClear<string> { Value = IdHasher.Instance.GetHash( smsFromNumber.Id ) },
            subject: new SetOrClear<string> { Value = "A subject" },
            emailContent: new SetOrClear<string> { Value = "<p>New body</p>" },
            smsMessage: new SetOrClear<string> { Value = "An SMS message." },
            pushTitle: new SetOrClear<string> { Value = "Push title" },
            pushMessage: new SetOrClear<string> { Value = "A push message." } );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        Assert.AreEqual( "Renamed", template.Name );
        Assert.AreEqual( "An updated description.", template.Description );
        Assert.AreEqual( category.Id, template.CategoryId );
        Assert.AreEqual( smsFromNumber.Id, template.SmsFromSystemPhoneNumberId );
        Assert.AreEqual( "From Person", template.FromName );
        Assert.AreEqual( "from@example.org", template.FromEmail );
        Assert.AreEqual( "reply@example.org", template.ReplyToEmail );
        Assert.AreEqual( "cc@example.org", template.CCEmails );
        Assert.AreEqual( "bcc@example.org", template.BCCEmails );
        Assert.AreEqual( "A subject", template.Subject );
        Assert.AreEqual( "<p>New body</p>", template.Message );
        Assert.AreEqual( "An SMS message.", template.SMSMessage );
        Assert.AreEqual( "Push title", template.PushTitle );
        Assert.AreEqual( "A push message.", template.PushMessage );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_WithMissingTemplate_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.AddOrUpdateCommunicationTemplate(
            communicationTemplateIdKey: IdHasher.Instance.GetHash( 999 ),
            name: "Renamed" );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_WithoutAuthorization_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var template = SeedCommunicationTemplate( rockContext, 300, "Original Name" );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.AddOrUpdateCommunicationTemplate(
            communicationTemplateIdKey: IdHasher.Instance.GetHash( template.Id ),
            name: "Renamed" );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "not authorized" ) ) );
        Assert.AreEqual( "Original Name", template.Name );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_WithInvalidCategory_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var template = SeedCommunicationTemplate( rockContext, 300, "Original Name" );
        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        // A category key that resolves to no category makes the navigation update
        // record an error, exercising the post-update error guard.
        var result = skill.AddOrUpdateCommunicationTemplate(
            communicationTemplateIdKey: IdHasher.Instance.GetHash( template.Id ),
            categoryIdKey: new SetOrClear<string> { Value = IdHasher.Instance.GetHash( 999 ) } );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_AddWithValidData_CreatesNextGenTemplate()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.AddOrUpdateCommunicationTemplate(
            name: "New Template",
            subject: new SetOrClear<string> { Value = "Welcome" },
            emailContent: new SetOrClear<string> { Value = "<p>Hello</p>" } );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new System.Collections.Generic.List<string>() ) );

        var created = rockContext.Set<Rock.Model.CommunicationTemplate>().SingleOrDefault();
        Assert.IsNotNull( created );
        Assert.AreEqual( "New Template", created.Name );
        Assert.AreEqual( CommunicationTemplateVersion.Beta, created.Version );
        Assert.AreEqual( "<p>Hello</p>", created.Message );
        Assert.IsFalse( created.IsSystem );
        Assert.IsTrue( created.IsActive );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_AddWithoutName_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.AddOrUpdateCommunicationTemplate(
            emailContent: new SetOrClear<string> { Value = "<p>Hello</p>" } );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "name" ) ) );
        Assert.IsFalse( rockContext.Set<Rock.Model.CommunicationTemplate>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_AddWithoutAuthorization_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        // No EDIT rule, so the default template security refuses the create.
        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.AddOrUpdateCommunicationTemplate( name: "Unauthorized Template" );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "not authorized to add" ) ) );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_UpdateLegacyTemplate_LeavesVersionUnchanged()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var template = SeedCommunicationTemplate( rockContext, 300, "Legacy Template" );
        template.Version = CommunicationTemplateVersion.Legacy;
        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.AddOrUpdateCommunicationTemplate(
            communicationTemplateIdKey: IdHasher.Instance.GetHash( template.Id ),
            emailContent: new SetOrClear<string> { Value = "<p>Legacy body</p>" } );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        Assert.AreEqual( CommunicationTemplateVersion.Legacy, template.Version );
        Assert.AreEqual( "<p>Legacy body</p>", template.Message );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_UpdateSystemTemplate_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var template = SeedCommunicationTemplate( rockContext, 300, "System Template" );
        template.IsSystem = true;
        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var result = skill.AddOrUpdateCommunicationTemplate(
            communicationTemplateIdKey: IdHasher.Instance.GetHash( template.Id ),
            isActive: false );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "system template" ) ) );
        Assert.IsTrue( template.IsActive );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_WithStaleContentHash_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var template = SeedCommunicationTemplate( rockContext, 300, "Newsletter" );
        template.Message = "<p>Designer edit made after the agent read the body</p>";
        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        var staleHash = EmailContentPager.ComputeContentHash( "<p>The body the agent read</p>" );

        var result = skill.AddOrUpdateCommunicationTemplate(
            communicationTemplateIdKey: IdHasher.Instance.GetHash( template.Id ),
            emailContent: new SetOrClear<string> { Value = "<p>Agent edit</p>" },
            expectedContentHash: staleHash );

        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "changed after it was read" ) ) );
        Assert.AreEqual( "<p>Designer edit made after the agent read the body</p>", template.Message );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_WithMatchingContentHash_UpdatesContent()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var template = SeedCommunicationTemplate( rockContext, 300, "Newsletter" );
        template.Message = "<p>The body the agent read</p>";
        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        // The hash the reader returns, so the update is accepted.
        var readResult = skill.GetCommunicationTemplateEmailContent( IdHasher.Instance.GetHash( template.Id ) );
        var page = ( EmailContentPageResult ) readResult.GetContent();

        var result = skill.AddOrUpdateCommunicationTemplate(
            communicationTemplateIdKey: IdHasher.Instance.GetHash( template.Id ),
            emailContent: new SetOrClear<string> { Value = "<p>Agent edit</p>" },
            expectedContentHash: page.ContentHash.ToUpperInvariant() );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );
        Assert.AreEqual( "<p>Agent edit</p>", template.Message );
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_WithInvalidLava_ReturnsError()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var template = SeedCommunicationTemplate( rockContext, 300, "Newsletter" );
        template.Message = "<p>Original</p>";
        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        try
        {
            LavaService.SetCurrentEngine( new FluidEngine() );

            // The if tag is never closed, so the template does not parse.
            var result = skill.AddOrUpdateCommunicationTemplate(
                communicationTemplateIdKey: IdHasher.Instance.GetHash( template.Id ),
                emailContent: new SetOrClear<string> { Value = "<p>{% if Person.NickName == 'Ted' %}Hi Ted</p>" } );

            Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
            Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( "emailContent" ) && m.Contains( "does not parse" ) ) );
            Assert.AreEqual( "<p>Original</p>", template.Message );
        }
        finally
        {
            LavaService.SetCurrentEngine( ( Type ) null );
        }
    }

    [TestMethod]
    public void AddOrUpdateCommunicationTemplate_WithValidLava_UpdatesContent()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var rockContext = scope.App.CreateRockContext();

        var template = SeedCommunicationTemplate( rockContext, 300, "Newsletter" );
        MockAuthorizationHelper.AllowAllUsersByDefault( rockContext, Authorization.EDIT );

        var skill = CreateSkill( scope.App, CreateRequestContext( rockContext ) );

        try
        {
            LavaService.SetCurrentEngine( new FluidEngine() );

            var result = skill.AddOrUpdateCommunicationTemplate(
                communicationTemplateIdKey: IdHasher.Instance.GetHash( template.Id ),
                emailContent: new SetOrClear<string> { Value = "<p>Hi {{ Person.NickName | Default:'friend' }}</p>" },
                smsMessage: new SetOrClear<string> { Value = "{% if Person %}Hi {{ Person.NickName }}{% endif %}" } );

            Assert.AreEqual( ToolStatus.Success, result.GetStatus(), string.Join( " ", result.GetErrorMessages() ?? new System.Collections.Generic.List<string>() ) );
            Assert.AreEqual( "<p>Hi {{ Person.NickName | Default:'friend' }}</p>", template.Message );
        }
        finally
        {
            LavaService.SetCurrentEngine( ( Type ) null );
        }
    }

    #endregion
}
