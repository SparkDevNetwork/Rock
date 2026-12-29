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
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Field.Types;
using Rock.Model;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

/// <summary>
/// The tests for job settings that point at other records.
/// </summary>
public partial class CoreAdministrationSkillTests
{
    #region AddOrUpdateJob Lookup Settings

    /// <summary>
    /// The Guid of the first record of every kind in the lookup tests.
    /// </summary>
    private const string FirstGuid = "11111111-AAAA-4AAA-8AAA-111111111111";

    /// <summary>
    /// The Guid of the second record of every kind in the lookup tests.
    /// </summary>
    private const string SecondGuid = "22222222-BBBB-4BBB-8BBB-222222222222";

    /// <summary>
    /// A Guid that no record has.
    /// </summary>
    private const string UnknownGuid = "99999999-CCCC-4CCC-8CCC-999999999999";

    [TestMethod]
    [DataRow( "Workflow", "not-a-guid" )]
    [DataRow( "Workflow", UnknownGuid )]
    [DataRow( "Workflow", FirstGuid + "," + SecondGuid )]
    [DataRow( "Workflows", UnknownGuid )]
    [DataRow( "Workflows", FirstGuid + "," + UnknownGuid )]
    [DataRow( "Workflows", FirstGuid + ",not-a-guid" )]
    [DataRow( "Workflows", FirstGuid + ",," + SecondGuid )]
    [DataRow( "Categories", FirstGuid + "," + UnknownGuid )]
    [DataRow( "Status", UnknownGuid )]
    [DataRow( "Statuses", FirstGuid + "," + UnknownGuid )]
    [DataRow( "GroupTypes", FirstGuid + "," + UnknownGuid )]
    [DataRow( "Campuses", FirstGuid + "," + UnknownGuid )]
    [DataRow( "ReminderTypes", FirstGuid + "," + UnknownGuid )]
    [DataRow( "Role", UnknownGuid )]
    [DataRow( "PhoneNumber", UnknownGuid )]
    [DataRow( "Site", "987654" )]
    [DataRow( "Site", FirstGuid )]
    [DataRow( "Component", UnknownGuid )]
    [DataRow( "Component", "Not.A.Component" )]
#if REVIEW_NETFRAMEWORK
    // On .NET these lists are wrongly accepted. The field types only override
    // ConfigurationKeys() for WebForms, so the check cannot tell that the
    // setting holds a single item.
    [DataRow( "Status", FirstGuid + "," + SecondGuid )]
    [DataRow( "PhoneNumber", FirstGuid + "," + SecondGuid )]
#endif
    public void AddOrUpdateJob_WithSettingForMissingItem_RefusesAndChangesNothing( string key, string value )
    {
        using var scope = CreateJobLookupScope();

        var job = SeedJob( scope, 10, j => j.Class = typeof( LookupTestJob ).FullName );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), isActive: false, settings: JobSetting( key, value ) );

        AssertJobError( result, $"The value of '{key}' does not match an existing item" );
        Assert.DoesNotContain( value, GetAllText( result ) );
        Assert.IsNull( GetStoredJobSetting( scope, 10, key ) );
        Assert.IsTrue( GetSavedJob( scope, 10 ).IsActive.Value );
    }

    [TestMethod]
    [DataRow( "Workflow", FirstGuid )]
    [DataRow( "Workflows", FirstGuid )]
    [DataRow( "Workflows", FirstGuid + "," + SecondGuid )]
    [DataRow( "Categories", FirstGuid + "," + SecondGuid )]
    [DataRow( "Status", FirstGuid )]
    [DataRow( "Statuses", FirstGuid + "," + SecondGuid )]
    [DataRow( "GroupTypes", FirstGuid + "," + SecondGuid )]
    [DataRow( "Campuses", FirstGuid + "," + SecondGuid )]
    [DataRow( "ReminderTypes", FirstGuid + "," + SecondGuid )]
    [DataRow( "Role", FirstGuid )]
    [DataRow( "PhoneNumber", FirstGuid )]
    [DataRow( "Site", "5" )]
    [DataRow( "Component", FirstGuid )]
    [DataRow( "Component", "Test.PbxComponent" )]
    [DataRow( "Pairs", "first^1|second^2" )]
    [DataRow( "Plugin", "anything at all" )]
    [DataRow( "ThrowingValidation", "anything at all" )]
    [DataRow( "ThrowingLookup", "anything at all" )]
    public void AddOrUpdateJob_WithSettingThatIsGoodOrCannotBeChecked_SavesIt( string key, string value )
    {
        using var scope = CreateJobLookupScope();

        var job = SeedJob( scope, 10, j => j.Class = typeof( LookupTestJob ).FullName );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( key, value ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.AreEqual( value, GetStoredJobSetting( scope, 10, key ) );
    }

    [TestMethod]
    [DataRow( "Workflow" )]
    [DataRow( "Workflows" )]
    [DataRow( "Categories" )]
    [DataRow( "Statuses" )]
    [DataRow( "ReminderTypes" )]
    [DataRow( "Campuses" )]
    [DataRow( "Component" )]
    public void AddOrUpdateJob_WithBlankLookupSetting_ClearsIt( string key )
    {
        using var scope = CreateJobLookupScope();

        var job = SeedJob( scope, 10, j => j.Class = typeof( LookupTestJob ).FullName );
        SeedJobSetting( scope, job, typeof( LookupTestJob ), key, FirstGuid );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( key, "" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.AreEqual( string.Empty, GetStoredJobSetting( scope, 10, key ) );
    }

    [TestMethod]
    [DataRow( "not-a-guid" )]
    [DataRow( UnknownGuid )]
    public void AddOrUpdateJob_WithLaunchWorkflowJobForMissingWorkflowType_AddsNothing( string value )
    {
        using var scope = CreateJobLookupScope();

        var result = CreateJobSkill( scope ).AddOrUpdateJob(
            name: "Start Workflow",
            jobType: typeof( Rock.Jobs.LaunchWorkflow ).FullName,
            cronExpression: DailyCronExpression,
            settings: JobSetting( "Workflow", value ) );

        AssertJobError( result, "The value of 'Workflow' does not match an existing item" );
        Assert.DoesNotContain( value, GetAllText( result ) );
        Assert.IsFalse( scope.App.CreateRockContext().Set<ServiceJob>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithValueThatIsNotAChoice_RefusesAndChangesNothing()
    {
        using var scope = CreateJobLookupScope();

        var job = SeedJob( scope, 10, j => j.Class = typeof( LookupTestJob ).FullName );
        var skill = CreateJobSkill( scope );

        AssertJobError( skill.AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( "Choice", "3" ) ), "'Choice'" );
        Assert.IsNull( GetStoredJobSetting( scope, 10, "Choice" ) );

        var result = skill.AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( "Choice", "2" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.AreEqual( "2", GetStoredJobSetting( scope, 10, "Choice" ) );
    }

    /// <summary>
    /// The job instructions say that a blank setting uses the declared default. This
    /// fails if Rock stops doing that when it loads the settings of a job.
    /// </summary>
    [TestMethod]
    [DataRow( null )]
    [DataRow( "" )]
    public void LoadAttributes_WithJobSettingThatIsLeftOutOrBlank_UsesTheDeclaredDefault( string storedValue )
    {
        using var scope = CreateJobLookupScope();

        var job = SeedJob( scope, 10, j => j.Class = typeof( Rock.Jobs.RunSQL ).FullName );

        if ( storedValue != null )
        {
            SeedJobSetting( scope, job, typeof( Rock.Jobs.RunSQL ), "CommandTimeout", storedValue );
        }
        else
        {
            ServiceJobService.UpdateAttributesIfNeeded( typeof( Rock.Jobs.RunSQL ) );
        }

        job.LoadAttributes();

        Assert.AreEqual( "180", job.GetAttributeValue( "CommandTimeout" ) );
    }

    /// <summary>
    /// Creates the app for a job test, with two records of each kind that the settings
    /// of <see cref="LookupTestJob"/> can point at.
    /// </summary>
    /// <returns>The scope of the app.</returns>
    private static TestHelper.RockAppScope CreateJobLookupScope()
    {
        var scope = CreateJobScope();
        var rockContext = scope.App.CreateRockContext();

        AddFieldType<WorkflowTypeFieldType>( rockContext, Rock.SystemGuid.FieldType.WORKFLOW_TYPE );
        AddFieldType<WorkflowTypesFieldType>( rockContext, Rock.SystemGuid.FieldType.WORKFLOW_TYPES );
        AddFieldType<CategoriesFieldType>( rockContext, Rock.SystemGuid.FieldType.CATEGORIES );
        AddFieldType<DefinedValueFieldType>( rockContext, Rock.SystemGuid.FieldType.DEFINED_VALUE );
        AddFieldType<GroupTypesFieldType>( rockContext, Rock.SystemGuid.FieldType.GROUP_TYPES );
        AddFieldType<CampusesFieldType>( rockContext, Rock.SystemGuid.FieldType.CAMPUSES );
        AddFieldType<ReminderTypesFieldType>( rockContext, Rock.SystemGuid.FieldType.REMINDER_TYPES );
        AddFieldType<SecurityRoleFieldType>( rockContext, Rock.SystemGuid.FieldType.SECURITY_ROLE );
        AddFieldType<SystemPhoneNumberFieldType>( rockContext, Rock.SystemGuid.FieldType.SYSTEM_PHONE_NUMBER );
        AddFieldType<SiteFieldType>( rockContext, Rock.SystemGuid.FieldType.SITE );
        AddFieldType<ComponentFieldType>( rockContext, Rock.SystemGuid.FieldType.COMPONENT );
        AddFieldType<KeyValueListFieldType>( rockContext, Rock.SystemGuid.FieldType.KEY_VALUE_LIST );
        AddFieldType<SelectSingleFieldType>( rockContext, Rock.SystemGuid.FieldType.SINGLE_SELECT );
        AddFieldType<CodeEditorFieldType>( rockContext, Rock.SystemGuid.FieldType.CODE_EDITOR );
        AddFieldType<PluginFieldType>( rockContext, PluginFieldType.FieldTypeGuid );
        AddFieldType<ThrowingValidationFieldType>( rockContext, ThrowingValidationFieldType.FieldTypeGuid );
        AddFieldType<ThrowingLookupFieldType>( rockContext, ThrowingLookupFieldType.FieldTypeGuid );

        var reminderEntityType = new EntityType { Id = 9001, Guid = FirstGuid.AsGuid(), Name = "Test.PbxComponent", FriendlyName = "Test" };

        rockContext.Set<EntityType>().Add( reminderEntityType );
        rockContext.Set<Rock.Model.Site>().Add( new Rock.Model.Site { Id = 5, Guid = FirstGuid.AsGuid(), Name = "Site" } );
        MockData.CreateDefinedValue( rockContext, FirstGuid.AsGuid(), "First" );
        MockData.CreateDefinedValue( rockContext, SecondGuid.AsGuid(), "Second" );

        foreach ( var (id, guid) in new[] { (901, FirstGuid.AsGuid()), (902, SecondGuid.AsGuid()) } )
        {
            rockContext.Set<WorkflowType>().Add( new WorkflowType { Id = id, Guid = guid, Name = $"Type {id}" } );
            rockContext.Set<Category>().Add( new Category { Id = id, Guid = guid, Name = $"Category {id}" } );
            rockContext.Set<GroupType>().Add( new GroupType { Id = id, Guid = guid, Name = $"Group Type {id}" } );
            rockContext.Set<Group>().Add( new Group { Id = id, Guid = guid, Name = $"Group {id}" } );
            rockContext.Set<SystemPhoneNumber>().Add( new SystemPhoneNumber { Id = id, Guid = guid, Name = $"Number {id}" } );

            // The picker hides an inactive campus, but the campus exists.
            rockContext.Set<Campus>().Add( new Campus { Id = id, Guid = guid, Name = $"Campus {id}", IsActive = id == 901 } );
            rockContext.Set<ReminderType>().Add( new ReminderType { Id = id, Guid = guid, Name = $"Reminder {id}", EntityType = reminderEntityType, EntityTypeId = reminderEntityType.Id } );
        }

        return scope;
    }

    /// <summary>
    /// Registers a field type.
    /// </summary>
    /// <typeparam name="T">The class of the field type.</typeparam>
    /// <param name="rockContext">The context to add it to.</param>
    /// <param name="guid">The Guid of the field type.</param>
    private static void AddFieldType<T>( RockContext rockContext, string guid )
    {
        MockData.CreateFieldType( rockContext, guid.AsGuid(), typeof( T ).Name, typeof( T ).FullName, typeof( T ).Assembly.GetName().Name );
    }

    #endregion
}
