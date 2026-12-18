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
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes;
using Rock.AI.Agent.Classes.Entity;
using Rock.Configuration;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

public partial class CoreAdministrationSkillTests
{
    #region AddOrUpdateJob

    [TestMethod]
    public void AddOrUpdateJob_WithNewJob_AddsItWithItsSettings()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).AddOrUpdateJob(
            name: "Nightly Message",
            jobType: typeof( DescribedTestJob ).FullName,
            cronExpression: DailyCronExpression,
            settings: JobSetting( "Recipient", "Ted" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );

        var job = scope.App.CreateRockContext().Set<ServiceJob>().Single();

        Assert.AreEqual( "Nightly Message", job.Name );
        Assert.AreEqual( typeof( DescribedTestJob ).FullName, job.Class );
        Assert.AreEqual( DailyCronExpression, job.CronExpression );
        Assert.IsTrue( job.IsActive.Value );
        Assert.IsFalse( job.IsSystem );
        Assert.AreEqual( JobNotificationStatus.All, job.NotificationStatus );
        Assert.AreEqual( "Ted", GetStoredJobSetting( scope, job.Id, "Recipient" ) );
        Assert.Contains( "within about a minute", result.GetContent().ToString() );
        Assert.Contains( GetJobIdKey( job ), result.GetContent().ToString() );
        Assert.AreEqual( $"service-job-{GetJobIdKey( job )}", result.GetHistoryContentKey() );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithMissingRequiredValues_NamesEachOne()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).AddOrUpdateJob( isActive: true );

        AssertJobError( result, "name is required" );
        AssertJobError( result, "jobType is required" );
        AssertJobError( result, "cronExpression is required" );
        Assert.IsFalse( scope.App.CreateRockContext().Set<ServiceJob>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithMissingRequiredSetting_AddsNothing()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).AddOrUpdateJob(
            name: "Nightly Message",
            jobType: typeof( DescribedTestJob ).FullName,
            cronExpression: DailyCronExpression,
            settings: JobSetting( "BatchSize", "5" ) );

        AssertJobError( result, "'Recipient' is required" );
        Assert.IsFalse( scope.App.CreateRockContext().Set<ServiceJob>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithUnknownType_Refuses()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).AddOrUpdateJob( name: "Bad", jobType: "System.Diagnostics.Process", cronExpression: DailyCronExpression );

        AssertJobError( result, "'System.Diagnostics.Process' is not an installed job type" );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "LookupJobTypes" ) ) );
        Assert.IsFalse( scope.App.CreateRockContext().Set<ServiceJob>().Any() );
    }

    [TestMethod]
    [DataRow( "Rock.Jobs.PostInstallDataMigrations" )]
    [DataRow( "Rock.Jobs.PostUpdateDataMigrationsReplaceWebFormsBlocksWithObsidianBlocks" )]
    [DataRow( "Rock.Jobs.PostV12DataMigrationsAddInteractionIndexes" )]
    [DataRow( "rock.jobs.postv168updateindexes" )]
    public void AddOrUpdateJob_WithNewRunOnceJob_RefusesAndAddsNothing( string jobType )
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).AddOrUpdateJob( name: "Again", jobType: jobType, cronExpression: DailyCronExpression );

        AssertJobError( result, "runs once during a Rock update" );
        Assert.IsFalse( scope.App.CreateRockContext().Set<ServiceJob>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithTypeChangeToRunOnceJob_RefusesAndChangesNothing()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), jobType: "Rock.Jobs.PostInstallDataMigrations" );

        AssertJobError( result, "runs once during a Rock update" );
        Assert.AreEqual( typeof( DescribedTestJob ).FullName, GetSavedJob( scope, 10 ).Class );
    }

    [TestMethod]
    [DataRow( null )]
    [DataRow( "Rock.Jobs.PostInstallDataMigrations" )]
    public void AddOrUpdateJob_WithExistingRunOnceJob_UpdatesIt( string jobType )
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.Class = "Rock.Jobs.PostInstallDataMigrations" );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), jobType: jobType, cronExpression: "0 0 5 1/1 * ? *", isActive: false );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.IsFalse( GetSavedJob( scope, 10 ).IsActive.Value );
        Assert.AreEqual( "0 0 5 1/1 * ? *", GetSavedJob( scope, 10 ).CronExpression );
    }

    [TestMethod]
    [DataRow( typeof( PostV2SurveyTestJob ) )]
    [DataRow( typeof( PluginPostUpdateTestJob ) )]
    public void AddOrUpdateJob_WithPluginJobThatLooksLikeARunOnceJob_AddsIt( Type jobType )
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).AddOrUpdateJob( name: "Plugin Job", jobType: jobType.FullName, cronExpression: DailyCronExpression );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.AreEqual( jobType.FullName, scope.App.CreateRockContext().Set<ServiceJob>().Single().Class );
    }

    [TestMethod]
    public void AddOrUpdateJob_HasAGuardrail()
    {
        var guardrails = typeof( Rock.AI.Agent.Skills.CoreAdministrationSkill )
            .GetMethod( nameof( Rock.AI.Agent.Skills.CoreAdministrationSkill.AddOrUpdateJob ) )
            .GetCustomAttributes<AgentGuardrailAttribute>();

        Assert.IsTrue( guardrails.Any( g => g.Guardrail.IsNotNullOrWhiteSpace() ) );
    }

    [TestMethod]
    [DataRow( "every day at 4" )]
    [DataRow( "0 4 * * *" )]
    [DataRow( "0 0 25 ? * *" )]
    public void AddOrUpdateJob_WithInvalidCron_RefusesAndChangesNothing( string cronExpression )
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), cronExpression: cronExpression );

        AssertJobError( result, $"'{cronExpression}' is not a valid" );
        Assert.AreEqual( DailyCronExpression, GetSavedJob( scope, 10 ).CronExpression );
    }

    [TestMethod]
    [DataRow( "0 0 4 30 2 ? *" )]
    [DataRow( "0 0 4 1 1 ? 2020" )]
    [DataRow( "0 0 9 16 12 ? 2026" )]
    public void AddOrUpdateJob_WithScheduleThatNeverRuns_RefusesAndChangesNothing( string cronExpression )
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );
        var skill = CreateJobSkill( scope );

        var updateResult = skill.AddOrUpdateJob( GetJobIdKey( job ), cronExpression: cronExpression );
        var addResult = skill.AddOrUpdateJob( name: "New", jobType: typeof( NoSettingsTestJob ).FullName, cronExpression: cronExpression );

        foreach ( var result in new[] { updateResult, addResult } )
        {
            AssertJobError( result, $"'{cronExpression}' has no future run time" );
            Assert.IsFalse( result.GetErrorMessages().Any( m => m.Contains( "not a valid" ) ) );
        }

        Assert.AreEqual( DailyCronExpression, scope.App.CreateRockContext().Set<ServiceJob>().Single().CronExpression );
    }

    [TestMethod]
    [DataRow( "0 0 11 16 12 ? 2026" )]
    [DataRow( "0 0 4 1 1 ? 2027" )]
    [DataRow( "0 0 4 29 2 ? *" )]
    [DataRow( "0 0 0 1 1 ? 2200" )]
    [DataRow( " 0 0 0 1 1 ? 2200 " )]
    public void AddOrUpdateJob_WithScheduleThatRunsOnceOrRarely_SavesIt( string cronExpression )
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), cronExpression: cronExpression );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.AreEqual( cronExpression.Trim(), GetSavedJob( scope, 10 ).CronExpression );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithoutScheduleOnJobThatNeverRunsAgain_UpdatesIt()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.CronExpression = "0 0 4 1 1 ? 2020" );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), isActive: false );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.IsFalse( GetSavedJob( scope, 10 ).IsActive.Value );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithOneValue_LeavesTheOthersUnchanged()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.Description = "Original" );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "Recipient", "Ted" );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), isActive: false );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.Contains( "turned off", result.GetContent().ToString() );

        var savedJob = GetSavedJob( scope, 10 );

        Assert.IsFalse( savedJob.IsActive.Value );
        Assert.AreEqual( "Job 10", savedJob.Name );
        Assert.AreEqual( "Original", savedJob.Description );
        Assert.AreEqual( DailyCronExpression, savedJob.CronExpression );
        Assert.AreEqual( "admin@example.com", savedJob.NotificationEmails );
        Assert.AreEqual( "Ted", GetStoredJobSetting( scope, 10, "Recipient" ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithClearValue_ClearsTheNotificationEmails()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), notificationEmails: new SetOrClear<string> { ClearValue = true } );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.IsTrue( GetSavedJob( scope, 10 ).NotificationEmails.IsNullOrWhiteSpace() );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithNothingToChange_ReturnsError()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        AssertJobError( CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ) ), "Nothing was changed" );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithTypeChange_ClearsTheAssembly()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.Assembly = "Old.Assembly" );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), jobType: typeof( NoSettingsTestJob ).FullName );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.AreEqual( typeof( NoSettingsTestJob ).FullName, GetSavedJob( scope, 10 ).Class );
        Assert.IsTrue( GetSavedJob( scope, 10 ).Assembly.IsNullOrWhiteSpace() );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithUnknownSettingKey_RefusesAndNamesTheSettingsTool()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "Recipient", "Ted" );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( "Recipiant", "Cindy" ) );

        AssertJobError( result, "'Recipiant' is not a setting" );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "GetServiceJobAvailableAttributes" ) ) );
        Assert.AreEqual( "Ted", GetStoredJobSetting( scope, 10, "Recipient" ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithInvalidSettingValue_RefusesAndDoesNotRepeatTheValue()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "Recipient", "Ted" );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( "BatchSize", "lots" ) );

        AssertJobError( result, "'BatchSize' is not valid" );
        Assert.DoesNotContain( "lots", GetAllText( result ) );
        Assert.IsNull( GetStoredJobSetting( scope, 10, "BatchSize" ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithSettingsForTypeWithoutInstructions_Refuses()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.Class = typeof( UndescribedTestJob ).FullName );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( "Greeting", "Hello" ) );

        AssertJobError( result, "has not described its settings" );
        Assert.IsNull( GetStoredJobSetting( scope, 10, "Greeting" ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithTypeWithoutInstructions_CanStillAddAndScheduleIt()
    {
        using var scope = CreateJobScope();
        var skill = CreateJobSkill( scope );

        var addResult = skill.AddOrUpdateJob( name: "Plugin Job", jobType: typeof( UndescribedTestJob ).FullName, cronExpression: DailyCronExpression );

        Assert.AreEqual( ToolStatus.Success, addResult.GetStatus(), GetAllText( addResult ) );

        var job = scope.App.CreateRockContext().Set<ServiceJob>().Single();
        var updateResult = skill.AddOrUpdateJob( GetJobIdKey( job ), cronExpression: "0 0 5 1/1 * ? *", isActive: false );

        Assert.AreEqual( ToolStatus.Success, updateResult.GetStatus(), GetAllText( updateResult ) );
        Assert.AreEqual( "0 0 5 1/1 * ? *", GetSavedJob( scope, job.Id ).CronExpression );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithSecretSettings_RefusesThemAndSavesNothing()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "Recipient", "Ted" );

        var settings = JobSetting( "Recipient", "Cindy" );
        settings.AddRange( JobSetting( "ApiPassword", "hunter2-password" ) );
        settings.AddRange( JobSetting( "ApiToken", "hunter2-token" ) );
        settings.AddRange( JobSetting( "BatchSize", "5" ) );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), name: "New Name", isActive: false, settings: settings );

        AssertJobError( result, "'ApiPassword' is a secret, so an agent cannot set it" );
        AssertJobError( result, "'ApiToken' is a secret, so an agent cannot set it" );
        Assert.DoesNotContain( "hunter2", GetAllText( result ) );
        Assert.IsNull( GetStoredJobSetting( scope, 10, "ApiPassword" ) );
        Assert.IsNull( GetStoredJobSetting( scope, 10, "ApiToken" ) );

        // The good changes in the same call are not saved either.
        Assert.AreEqual( "Ted", GetStoredJobSetting( scope, 10, "Recipient" ) );
        Assert.IsNull( GetStoredJobSetting( scope, 10, "BatchSize" ) );
        Assert.AreEqual( "Job 10", GetSavedJob( scope, 10 ).Name );
        Assert.IsTrue( GetSavedJob( scope, 10 ).IsActive.Value );
    }

    [TestMethod]
    [DataRow( "********" )]
    [DataRow( "" )]
    [DataRow( " " )]
    [DataRow( null )]
    public void AddOrUpdateJob_WithTheMaskOrABlankAsValue_KeepsTheStoredSecret( string value )
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "Recipient", "Ted" );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "ApiPassword", "hunter2-password" );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( "ApiPassword", value ) );

        AssertJobError( result, "'ApiPassword' is a secret, so an agent cannot set it" );
        Assert.AreEqual( "hunter2-password", GetStoredJobSetting( scope, 10, "ApiPassword" ) );
        Assert.DoesNotContain( "hunter2", GetAllText( result ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithStoredSecret_ChangesAnotherSettingAndKeepsTheSecret()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "Recipient", "Ted" );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "ApiPassword", "hunter2-password" );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "ApiToken", "hunter2-token" );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( "Recipient", "Cindy" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.AreEqual( "Cindy", GetStoredJobSetting( scope, 10, "Recipient" ) );
        Assert.AreEqual( "hunter2-password", GetStoredJobSetting( scope, 10, "ApiPassword" ) );
        Assert.AreEqual( "hunter2-token", GetStoredJobSetting( scope, 10, "ApiToken" ) );
        Assert.DoesNotContain( "hunter2", GetAllText( result ) );
    }

    [TestMethod]
    [DataRow( null )]
    [DataRow( "hunter2-key" )]
    public void AddOrUpdateJob_WithNewJobThatNeedsASecret_SaysThatAPersonMustAddIt( string secret )
    {
        using var scope = CreateJobScope();

        var settings = JobSetting( "Greeting", "Hello" );

        if ( secret != null )
        {
            settings.AddRange( JobSetting( "ApiKey", secret ) );
        }

        var result = CreateJobSkill( scope ).AddOrUpdateJob(
            name: "Nightly Message",
            jobType: typeof( RequiredSecretTestJob ).FullName,
            cronExpression: DailyCronExpression,
            settings: settings );

        AssertJobError( result, "'ApiKey'" );
        AssertNeedsSecret( result, "a person must add the job, or change its type, on the Jobs page in Rock" );
        Assert.DoesNotContain( "hunter2", GetAllText( result ) );
        Assert.IsFalse( scope.App.CreateRockContext().Set<ServiceJob>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithTypeChangeToJobThatNeedsASecret_SaysThatAPersonMustChangeIt()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), jobType: typeof( RequiredSecretTestJob ).FullName );

        AssertJobError( result, "'ApiKey' is required" );
        AssertNeedsSecret( result, "a person must add the job, or change its type, on the Jobs page in Rock" );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithExistingJobThatNeedsASecret_SaysThatAPersonMustEnterIt()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.Class = typeof( RequiredSecretTestJob ).FullName );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), settings: JobSetting( "Greeting", "Hello" ) );

        AssertJobError( result, "'ApiKey' is required" );
        AssertNeedsSecret( result, "a person must enter it on the job's page in Rock" );
        Assert.IsNull( GetStoredJobSetting( scope, 10, "Greeting" ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithRequiredSecretStored_ChangesTheRestOfTheJob()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.Class = typeof( RequiredSecretTestJob ).FullName );
        SeedJobSetting( scope, job, typeof( RequiredSecretTestJob ), "ApiKey", "hunter2-key" );

        var result = CreateJobSkill( scope ).AddOrUpdateJob(
            GetJobIdKey( job ),
            cronExpression: "0 0 5 1/1 * ? *",
            isActive: false,
            settings: JobSetting( "Greeting", "Hello" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.AreEqual( "Hello", GetStoredJobSetting( scope, 10, "Greeting" ) );
        Assert.AreEqual( "hunter2-key", GetStoredJobSetting( scope, 10, "ApiKey" ) );
        Assert.AreEqual( "0 0 5 1/1 * ? *", GetSavedJob( scope, 10 ).CronExpression );
        Assert.IsFalse( GetSavedJob( scope, 10 ).IsActive.Value );
        Assert.DoesNotContain( "hunter2", GetAllText( result ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithSystemJob_RefusesTypeNameAndDescription()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.IsSystem = true );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), name: "New Name", jobType: typeof( NoSettingsTestJob ).FullName );

        AssertJobError( result, "its type cannot be changed" );
        AssertJobError( result, "its name and description cannot be changed" );
        Assert.AreEqual( typeof( DescribedTestJob ).FullName, GetSavedJob( scope, 10 ).Class );
        Assert.AreEqual( "Job 10", GetSavedJob( scope, 10 ).Name );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithSystemJob_AllowsScheduleAndNotifications()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10, j => j.IsSystem = true );

        var result = CreateJobSkill( scope ).AddOrUpdateJob(
            GetJobIdKey( job ),
            cronExpression: "0 0 5 1/1 * ? *",
            isActive: false,
            notificationStatus: JobNotificationStatus.Error,
            enableHistory: false,
            historyCount: 50 );

        var savedJob = GetSavedJob( scope, 10 );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.AreEqual( "0 0 5 1/1 * ? *", savedJob.CronExpression );
        Assert.IsFalse( savedJob.IsActive.Value );
        Assert.AreEqual( JobNotificationStatus.Error, savedJob.NotificationStatus );
        Assert.IsFalse( savedJob.EnableHistory );
        Assert.AreEqual( 50, savedJob.HistoryCount );
        Assert.IsTrue( savedJob.IsSystem );
    }

    [TestMethod]
    [DataRow( true )]
    [DataRow( false )]
    public void AddOrUpdateJob_WithJobPulse_RefusesToTurnItOff( bool isSystem )
    {
        using var scope = CreateJobScope();

        var job = SeedJobPulse( scope, isSystem );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), isActive: false );

        AssertJobError( result, "Job Pulse cannot be turned off" );
        Assert.IsTrue( GetSavedJob( scope, job.Id ).IsActive.Value );
    }

    [TestMethod]
    [DataRow( true )]
    [DataRow( false )]
    public void AddOrUpdateJob_WithJobPulse_RefusesToRescheduleIt( bool isSystem )
    {
        using var scope = CreateJobScope();

        var job = SeedJobPulse( scope, isSystem );

        var result = CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), cronExpression: DailyCronExpression );

        AssertJobError( result, "Job Pulse cannot be rescheduled" );
        Assert.AreEqual( "0 * * * * ?", GetSavedJob( scope, job.Id ).CronExpression );
    }

    [TestMethod]
    public void AddOrUpdateJob_ForPersonWithoutRights_AddsAJobWithItsSettings()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkillWithoutRights( scope ).AddOrUpdateJob(
            name: "Nightly Message",
            jobType: typeof( DescribedTestJob ).FullName,
            cronExpression: DailyCronExpression,
            settings: JobSetting( "Recipient", "Ted" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );

        var job = scope.App.CreateRockContext().Set<ServiceJob>().Single();

        Assert.AreEqual( "Nightly Message", job.Name );
        Assert.AreEqual( "Ted", GetStoredJobSetting( scope, job.Id, "Recipient" ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_ForPersonWithoutRights_UpdatesAJobAndItsSettings()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );
        SeedJobSetting( scope, job, typeof( DescribedTestJob ), "Recipient", "Ted" );

        var result = CreateJobSkillWithoutRights( scope ).AddOrUpdateJob( GetJobIdKey( job ), isActive: false, settings: JobSetting( "BatchSize", "5" ) );

        Assert.AreEqual( ToolStatus.Success, result.GetStatus(), GetAllText( result ) );
        Assert.IsFalse( GetSavedJob( scope, 10 ).IsActive.Value );
        Assert.AreEqual( "5", GetStoredJobSetting( scope, 10, "BatchSize" ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_ForPersonWithoutRights_ListsEverySettingWhenOneIsMissing()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkillWithoutRights( scope ).AddOrUpdateJob(
            name: "Nightly Message",
            jobType: typeof( DescribedTestJob ).FullName,
            cronExpression: DailyCronExpression,
            settings: JobSetting( "BatchSize", "5" ) );

        var settings = ( ( IEnumerable<AttributeResult> ) result.GetMeta()["availableAttributes"] ).ToList();

        AssertJobError( result, "'Recipient' is required" );
        CollectionAssert.AreEquivalent( new[] { "Recipient", "BatchSize", "ApiPassword", "ApiToken" }, settings.Select( s => s.Key ).ToArray() );
        Assert.IsFalse( settings.Any( s => s.IsReadOnly == true ) );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithUnknownIdKey_DoesNotAddAJob()
    {
        using var scope = CreateJobScope();

        var result = CreateJobSkill( scope ).AddOrUpdateJob( "NotAKey", name: "New", jobType: typeof( NoSettingsTestJob ).FullName, cronExpression: DailyCronExpression );

        AssertJobError( result, "'NotAKey'" );
        Assert.IsFalse( scope.App.CreateRockContext().Set<ServiceJob>().Any() );
    }

    [TestMethod]
    public void AddOrUpdateJob_WithInvalidHistoryCount_ReturnsError()
    {
        using var scope = CreateJobScope();

        var job = SeedJob( scope, 10 );

        AssertJobError( CreateJobSkill( scope ).AddOrUpdateJob( GetJobIdKey( job ), historyCount: 0 ), "historyCount must be 1 or more" );
    }

    /// <summary>
    /// Checks that the result of a job that needs a secret sends the agent to a
    /// person, and not to the settings lookup.
    /// </summary>
    /// <param name="result">The result of the tool.</param>
    /// <param name="expectedStep">What the person must do.</param>
    private static void AssertNeedsSecret( AgentToolResult result, string expectedStep )
    {
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( "a secret that an agent cannot set (ApiKey)" )
            && i.Contains( expectedStep )
            && i.Contains( "Do not ask for the value in chat" ) ), GetAllText( result ) );
        Assert.IsFalse( result.GetInstructions().Any( i => i.Contains( "GetServiceJobAvailableAttributes" ) ) );
    }

    /// <summary>
    /// Gets a job from the database.
    /// </summary>
    /// <param name="scope">The scope of the app.</param>
    /// <param name="jobId">The Id of the job.</param>
    /// <returns>The job.</returns>
    private static ServiceJob GetSavedJob( TestHelper.RockAppScope scope, int jobId )
    {
        return scope.App.CreateRockContext().Set<ServiceJob>().Single( j => j.Id == jobId );
    }

    #endregion
}
