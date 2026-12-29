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
using System.ComponentModel;
using System.Linq;

using Rock.AI.Agent.Annotations;
using Rock.AI.Agent.Classes;
using Rock.AI.Agent.Classes.Entity;
using Rock.AI.Agent.Utilities.CoreAdministrationSkill;
using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.SystemGuid;

namespace Rock.AI.Agent.Skills;

internal sealed partial class CoreAdministrationSkill
{
    #region Tool(s)

    /// <summary>
    /// Adds a scheduled job or updates an existing one.
    /// </summary>
    /// <remarks>
    /// Everything is checked before anything is saved, so a call that returns an
    /// error has changed nothing. An agent cannot set a secret setting, such as a
    /// password. No result repeats the value of a setting, because the agent can send
    /// a secret by mistake.
    /// </remarks>
    [AgentGuardrail( "This saves a real job that the server runs by itself on a schedule. A job can send messages to many people, charge payments, change many records, or run SQL or Lava. Before you add a job, turn one on, or change its type, schedule, or settings, tell the user the exact job, its schedule, and its side effects. When a setting holds SQL or Lava, show all of it. Get a clear yes before proceeding. Turning a job off when the user asks for it needs no second confirmation." )]
    [Description( "Adds a new scheduled job or updates an existing one, including its schedule, notifications, and settings." )]
    [AgentUsage( "name, jobType, and cronExpression are required when adding. Supplying jobIdKey updates that job and leaves any parameter you omit unchanged. To turn a job off or on, send jobIdKey and isActive only. On a system job, the name, description, and type cannot change." )]
    [AgentToolPrerequisite( "Call ListJobs to determine the jobIdKey, or LookupJobTypes to determine the jobType. When settings is sent, call GetServiceJobAvailableAttributes with the jobType first and follow its instructions." )]
    [AgentToolGuid( "99D47913-EBC2-4089-85EC-BB3D40F3BE8B" )]
    public AgentToolResult AddOrUpdateJob(
        string jobIdKey = null,
        string name = null,
        SetOrClear<string> description = null,
        [Description( "The key of the job type from LookupJobTypes." )]
        string jobType = null,
        [Description( "A Quartz cron expression with seconds first, in the time zone of the organization. For example, 0 0 4 1/1 * ? * runs every day at 4 AM." )]
        string cronExpression = null,
        bool? isActive = null,
        [Description( "Which results send an email. Error covers both failures and warnings." )]
        JobNotificationStatus? notificationStatus = null,
        [Description( "Email addresses separated by commas." )]
        SetOrClear<string> notificationEmails = null,
        [Description( "A stored flag that does not change what Rock records. Rock records every run, and historyCount sets how many are kept." )]
        bool? enableHistory = null,
        [Description( "The number of past runs that Rock keeps. Older runs are deleted." )]
        int? historyCount = null,
        [Description( "The settings to change, as setting keys and values. A setting that is left out keeps its value. Put the value in value; name and textValue are output only and are ignored on write. Passwords and other secrets cannot be set with this tool." )]
        List<AttributeValueResult> settings = null )
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var helper = new AgentToolHelper( rockContext, AgentRequestContext, _logger );
        var isNew = jobIdKey.IsNullOrWhiteSpace();
        var hasSettings = settings != null && settings.Any();
        Rock.Model.ServiceJob job;

        if ( isNew )
        {
            // Created through the context so Entity Framework hands back a proxy. It
            // is not added until every check has passed.
#if NET
            job = rockContext.Set<Rock.Model.ServiceJob>().CreateProxy();
#else
            job = rockContext.Set<Rock.Model.ServiceJob>().Create();
#endif

            // The same defaults as the job detail screen. A new job is never a
            // system job, and there is no parameter that can make it one.
            job.IsSystem = false;
            job.IsActive = true;
            job.NotificationStatus = JobNotificationStatus.All;
        }
        else if ( !TryGetServiceJob( helper, jobIdKey, out job, out var errorResult ) )
        {
            return errorResult;
        }

        var isTypeChange = jobType.IsNotNullOrWhiteSpace() && !jobType.Trim().Equals( job.Class, StringComparison.OrdinalIgnoreCase );

        if ( isNew )
        {
            AddMissingJobValueErrors( helper, name, jobType, cronExpression );
        }
        else
        {
            AddProtectedJobErrors( helper, job, name, description, isTypeChange, cronExpression, isActive );
        }

        AddJobValueErrors( helper, name, cronExpression, notificationEmails, historyCount );

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        var changes = new List<string>();

        if ( isTypeChange || hasSettings )
        {
            var settingsErrorResult = ApplyJobTypeAndSettings( helper, job, jobType, settings, isTypeChange, rockContext );

            if ( settingsErrorResult != null )
            {
                return settingsErrorResult;
            }

            AddChange( changes, "type", isTypeChange );

            if ( hasSettings )
            {
                changes.Add( $"settings ({settings.Select( s => s.Key ).Distinct().ToList().AsDelimited( ", " )})" );
            }
        }

        AddChange( changes, "name", name.IsNotNullOrWhiteSpace() );
        AddChange( changes, "description", description != null );
        AddChange( changes, "schedule", cronExpression.IsNotNullOrWhiteSpace() );
        AddChange( changes, isActive == false ? "turned off" : "turned on", isActive.HasValue );
        AddChange( changes, "notification status", notificationStatus.HasValue );
        AddChange( changes, "notification emails", notificationEmails != null );
        AddChange( changes, "history setting", enableHistory.HasValue );
        AddChange( changes, "history count", historyCount.HasValue );

        if ( !changes.Any() )
        {
            return Error( "Nothing was changed, because no value to change was supplied." );
        }

        helper.UpdateProperty( job, j => j.Name, name?.Trim() );
        helper.UpdateProperty( job, j => j.Description, description );
        helper.UpdateProperty( job, j => j.CronExpression, cronExpression?.Trim() );
        helper.UpdateProperty( job, j => j.IsActive, isActive );
        helper.UpdateProperty( job, j => j.NotificationStatus, notificationStatus );
        helper.UpdateProperty( job, j => j.NotificationEmails, notificationEmails );
        helper.UpdateProperty( job, j => j.EnableHistory, enableHistory );
        helper.UpdateProperty( job, j => j.HistoryCount, historyCount );

        if ( isNew && !helper.HasErrors )
        {
            new ServiceJobService( rockContext ).Add( job );
        }

        helper.SaveChangesIfNoErrors();

        if ( helper.HasErrors )
        {
            return helper.ErrorResult;
        }

        var message = isNew
            ? $"The '{job.Name}' job (IdKey {job.IdKey}) has been added."
            : $"The '{job.Name}' job (IdKey {job.IdKey}) has been updated: {changes.AsDelimited( ", " )}.";

        // There is no job cache to clear. Job Pulse compares the saved jobs with the
        // scheduler and loads the difference.
        return Success( $"{message} Job Pulse picks up the change within about a minute." )
            .WithHistoryContent( message, ServiceJobResultHelper.GetHistoryKey( job.IdKey ) );
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Adds an error for each value that is required to add a job and is missing.
    /// </summary>
    /// <param name="helper">The helper that gets the errors.</param>
    /// <param name="name">The name of the job.</param>
    /// <param name="jobType">The key of the job type.</param>
    /// <param name="cronExpression">The schedule.</param>
    private static void AddMissingJobValueErrors( AgentToolHelper helper, string name, string jobType, string cronExpression )
    {
        if ( name.IsNullOrWhiteSpace() )
        {
            helper.AddError( $"{nameof( name )} is required when adding a job." );
        }

        if ( jobType.IsNullOrWhiteSpace() )
        {
            helper.AddError( $"{nameof( jobType )} is required when adding a job. Call the {nameof( LookupJobTypes )} function to determine it." );
        }

        if ( cronExpression.IsNullOrWhiteSpace() )
        {
            helper.AddError( $"{nameof( cronExpression )} is required when adding a job." );
        }
    }

    /// <summary>
    /// Adds an error for each change that a system job or Job Pulse does not allow.
    /// </summary>
    /// <param name="helper">The helper that gets the errors.</param>
    /// <param name="job">The existing job.</param>
    /// <param name="name">The new name.</param>
    /// <param name="description">The new description.</param>
    /// <param name="isTypeChange">Whether the call changes the type of the job.</param>
    /// <param name="cronExpression">The new schedule.</param>
    /// <param name="isActive">The new active flag.</param>
    private static void AddProtectedJobErrors( AgentToolHelper helper, Rock.Model.ServiceJob job, string name, SetOrClear<string> description, bool isTypeChange, string cronExpression, bool? isActive )
    {
        var isJobPulse = IsJobPulse( job );

        if ( job.IsSystem || isJobPulse )
        {
            if ( isTypeChange )
            {
                helper.AddError( $"The '{job.Name}' job is a system job, so its type cannot be changed." );
            }

            // The job detail screen does not allow these either.
            if ( name.IsNotNullOrWhiteSpace() || description != null )
            {
                helper.AddError( $"The '{job.Name}' job is a system job, so its name and description cannot be changed." );
            }
        }

        if ( !isJobPulse )
        {
            return;
        }

        if ( isActive == false )
        {
            helper.AddError( "Job Pulse cannot be turned off. It schedules every other job, so all of them would stop with no error." );
        }

        if ( cronExpression.IsNotNullOrWhiteSpace() && cronExpression.Trim() != job.CronExpression )
        {
            helper.AddError( "Job Pulse cannot be rescheduled. It schedules every other job, and all of them depend on it to run about once a minute." );
        }
    }

    /// <summary>
    /// Adds an error for each value that Rock could not store or use.
    /// </summary>
    /// <param name="helper">The helper that gets the errors.</param>
    /// <param name="name">The new name.</param>
    /// <param name="cronExpression">The new schedule.</param>
    /// <param name="notificationEmails">The new notification emails.</param>
    /// <param name="historyCount">The new history count.</param>
    private static void AddJobValueErrors( AgentToolHelper helper, string name, string cronExpression, SetOrClear<string> notificationEmails, int? historyCount )
    {
        if ( name?.Trim().Length > 100 )
        {
            helper.AddError( $"{nameof( name )} can have at most 100 characters." );
        }

        if ( cronExpression.IsNotNullOrWhiteSpace() )
        {
            if ( cronExpression.Trim().Length > 120 )
            {
                helper.AddError( $"{nameof( cronExpression )} can have at most 120 characters." );
            }
            else if ( !ServiceJobService.IsValidCronDescription( cronExpression.Trim() ) )
            {
                helper.AddError( $"'{cronExpression}' is not a valid Quartz cron expression. It needs six or seven parts, starting with seconds, and either the day of the month or the day of the week must be a question mark." );
            }
            else if ( !HasFutureRun( cronExpression.Trim() ) )
            {
                helper.AddError( $"'{cronExpression}' has no future run time, so the job would never run. Check the day, the month, and the year." );
            }
        }

        if ( notificationEmails?.Value?.Length > 1000 )
        {
            helper.AddError( $"{nameof( notificationEmails )} can have at most 1000 characters." );
        }

        if ( historyCount < 1 )
        {
            helper.AddError( $"{nameof( historyCount )} must be 1 or more." );
        }
    }

    /// <summary>
    /// Determines whether a valid schedule can be used, because it runs again or
    /// because it is the one that Rock uses for a job that a person runs by hand.
    /// </summary>
    /// <param name="cronExpression">The valid cron expression.</param>
    /// <returns><c>true</c> if the schedule can be used.</returns>
    private static bool HasFutureRun( string cronExpression )
    {
        // Quartz looks only 100 years ahead, so it finds no run for the year 2200.
        return cronExpression == Rock.Model.ServiceJob.NeverScheduledCronExpression
            || ServiceJobService.GetNextScheduledDateTime( cronExpression, RockDateTime.Now ).HasValue;
    }

    /// <summary>
    /// Sets the type of the job when it changes, and then sets the supplied settings.
    /// Nothing is saved.
    /// </summary>
    /// <param name="helper">The helper for the current call.</param>
    /// <param name="job">The job to change.</param>
    /// <param name="jobType">The key of the new job type. This is used only when the type changes.</param>
    /// <param name="settings">The settings to change, or <c>null</c>.</param>
    /// <param name="isTypeChange">Whether the call changes the type of the job.</param>
    /// <param name="rockContext">The context that the job belongs to.</param>
    /// <returns>The error to return, or <c>null</c> if everything is valid.</returns>
    private AgentToolResult ApplyJobTypeAndSettings( AgentToolHelper helper, Rock.Model.ServiceJob job, string jobType, List<AttributeValueResult> settings, bool isTypeChange, RockContext rockContext )
    {
        var hasSettings = settings != null && settings.Any();
        var typeKey = isTypeChange ? jobType : job.Class;
        var type = ServiceJobTypeHelper.GetJobType( typeKey );

        if ( type == null )
        {
            return GetUnknownJobTypeResult( typeKey );
        }

        // A new job always counts as a type change. A job that already has this type
        // can still be updated, so that an agent can turn it off.
        if ( isTypeChange && ServiceJobTypeHelper.IsRunOnceJobType( type ) )
        {
            return Error( $"The job type '{type.FullName}' runs once during a Rock update. Rock adds and removes it itself, so it cannot be added or chosen for a job." )
                .WithInstructions( $"Nothing was saved. Call the {nameof( LookupJobTypes )} function to see the job types that can be added." );
        }

        var hasInstructions = ServiceJobTypeHelper.GetAgentInstructions( type, _logger ) != null;

        if ( hasSettings && !hasInstructions )
        {
            return Error( $"The job type '{type.FullName}' has not described its settings to agents, so an agent cannot set them." )
                .WithInstructions( "Leave out settings to save the rest of the job. A person must change the settings on the job's page in Rock." );
        }

        if ( isTypeChange )
        {
            // The assembly belongs to the old class. The job detail screen clears it too.
            job.Class = type.FullName;
            job.Assembly = null;
        }

        ServiceJobService.UpdateAttributesIfNeeded( type );
        job.LoadAttributes( rockContext );

        var storedSettings = hasSettings
            ? ServiceJobSettingHelper.GetStoredSettings( job, settings, helper, rockContext, _logger )
            : new List<AttributeValueResult>();

        // This also finds the required settings that have no value, so it is called
        // even when there are no settings to change.
        if ( !helper.HasErrors )
        {
            helper.SetAttributeValues( job, storedSettings, enforceSecurity: false );

            if ( helper.HasErrors )
            {
                // The call above always lists the settings by the rights of the
                // person. This replaces that list with every setting.
                helper.AddMetadata( "availableAttributes", helper.GetAvailableAttributes( job, enforceSecurity: false ) );
            }
        }

        if ( !helper.HasErrors )
        {
            return null;
        }

        var missingSecretKeys = ServiceJobSettingHelper.GetMissingRequiredSecretKeys( job );

        if ( missingSecretKeys.Any() )
        {
            // The agent cannot correct this one, so it must not look up the settings
            // and try again.
            var personStep = isTypeChange
                ? "add the job, or change its type, on the Jobs page in Rock"
                : "enter it on the job's page in Rock";

            return helper.ErrorResult
                .WithInstructions( $"Nothing was saved. This job type needs a secret that an agent cannot set ({missingSecretKeys.AsDelimited( ", " )}), so a person must {personStep}. Do not ask for the value in chat." );
        }

        return helper.ErrorResult
            .WithInstructions( hasInstructions
                ? $"Nothing was saved. Call the {nameof( GetServiceJobAvailableAttributes )} function with the job type '{type.FullName}' to determine its settings."
                : "Nothing was saved. This job type needs settings that an agent cannot set, so a person must set it up on the Jobs page in Rock." );
    }

    /// <summary>
    /// Adds a change to the list when it was requested.
    /// </summary>
    /// <param name="changes">The list to add to.</param>
    /// <param name="text">The text that names the change.</param>
    /// <param name="isChanged">Whether the change was requested.</param>
    private static void AddChange( List<string> changes, string text, bool isChanged )
    {
        if ( isChanged )
        {
            changes.Add( text );
        }
    }

    #endregion
}
