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

using Rock.AI.Agent.Classes.Skills.CoreAdministrationSkill;
using Rock.AI.Agent.Utilities.CoreAdministrationSkill;
using Rock.Model;
using Rock.Tests.Shared.TestFramework;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

/// <summary>
/// Tests of the rules that find the problems on a job. Each test starts with a
/// healthy job and changes only what its rule is about, so it also proves that no
/// other rule reports the same change.
/// </summary>
[TestClass]
public class ServiceJobHealthEvaluatorTests
{
    /// <summary>
    /// The time of the check, a Wednesday at 10 AM.
    /// </summary>
    private static readonly DateTime _now = new DateTime( 2026, 12, 16, 10, 0, 0 );

    /// <summary>
    /// When the healthy job last completed, which is today just after 4 AM.
    /// </summary>
    private static readonly DateTime _lastRun = new DateTime( 2026, 12, 16, 4, 1, 0 );

    [TestMethod]
    public void GetFindings_WithHealthyJob_ReturnsNone()
    {
        AssertFindings( CreateHealthyJob() );
    }

    [TestMethod]
    [DataRow( "Exception" )]
    [DataRow( "Error Loading Job" )]
    public void GetFindings_WithFailedStatus_ReturnsFailing( string status )
    {
        var job = CreateHealthyJob();
        job.LastStatus = status;

        AssertFindings( job, ServiceJobFindingCode.Failing );
    }

    [TestMethod]
    public void GetFindings_WithWarningStatus_ReturnsWarningAndPointsToTheMessage()
    {
        var job = CreateHealthyJob();
        job.LastStatus = "Warning";

        AssertFindings( job, ServiceJobFindingCode.Warning );
    }

    [TestMethod]
    public void GetFindings_WhenScheduledRunDidNotHappen_ReturnsOverdue()
    {
        var job = CreateHealthyJob();
        job.LastRunDateTime = _lastRun.AddDays( -1 );
        job.LastSuccessfulRunDateTime = _lastRun.AddDays( -1 );
        job.ModifiedDateTime = _lastRun.AddDays( -1 );

        AssertFindings( job, ServiceJobFindingCode.Overdue );
    }

    [TestMethod]
    public void GetFindings_WhenRunIsLateWithinTheGracePeriod_ReturnsNone()
    {
        var job = CreateHealthyJob();
        job.LastRunDateTime = _lastRun.AddDays( -1 );
        job.LastSuccessfulRunDateTime = _lastRun.AddDays( -1 );
        job.ModifiedDateTime = _lastRun.AddDays( -1 );

        AssertFindings( job, context => context.Now = new DateTime( 2026, 12, 16, 4, 10, 0 ) );
        AssertFindings( job, context => context.Now = new DateTime( 2026, 12, 16, 4, 16, 0 ), ServiceJobFindingCode.Overdue );
    }

    [TestMethod]
    public void GetFindings_WhenJobWasTurnedOnToday_IsNotOverdueForEarlierRuns()
    {
        var job = CreateHealthyJob();
        job.LastRunDateTime = _lastRun.AddDays( -2 );
        job.LastSuccessfulRunDateTime = _lastRun.AddDays( -2 );
        job.ModifiedDateTime = _now.AddHours( -1 );

        AssertFindings( job );
    }

    [TestMethod]
    public void GetFindings_WithInactiveJob_DoesNotCheckTheSchedule()
    {
        var job = CreateHealthyJob();
        job.IsActive = false;
        job.LastRunDateTime = _lastRun.AddYears( -1 );
        job.LastSuccessfulRunDateTime = null;
        job.ModifiedDateTime = _lastRun.AddYears( -1 );
        job.CronExpression = "not a schedule";

        AssertFindings( job );
    }

    [TestMethod]
    public void GetFindings_WhenRunTakesMuchLongerThanTheLast_ReturnsStuck()
    {
        var job = CreateRunningJob( lastDuration: TimeSpan.FromMinutes( 10 ) );

        // The limit is five times the last duration.
        AssertFindings( job, context => context.RunningSinceDateTime = _now.AddMinutes( -49 ) );
        AssertFindings( job, context => context.RunningSinceDateTime = _now.AddMinutes( -51 ), ServiceJobFindingCode.Stuck );
    }

    [TestMethod]
    public void GetFindings_WhenShortJobRunsAFewMinutes_IsNotStuck()
    {
        var job = CreateRunningJob( lastDuration: TimeSpan.FromSeconds( 1 ) );

        AssertFindings( job, context => context.RunningSinceDateTime = _now.AddMinutes( -29 ) );
        AssertFindings( job, context => context.RunningSinceDateTime = _now.AddMinutes( -31 ), ServiceJobFindingCode.Stuck );
    }

    [TestMethod]
    public void GetFindings_WhenRunPassesSixHours_IsStuckEvenIfTheLastRunWasLong()
    {
        var job = CreateRunningJob( lastDuration: TimeSpan.FromHours( 5 ) );

        AssertFindings( job, context => context.RunningSinceDateTime = _now.AddMinutes( -359 ) );
        AssertFindings( job, context => context.RunningSinceDateTime = _now.AddMinutes( -361 ), ServiceJobFindingCode.Stuck );
    }

    [TestMethod]
    public void GetFindings_WithJobThatNeverRan_ReturnsNeverRun()
    {
        var job = CreateHealthyJob();
        job.LastStatus = null;
        job.LastRunDateTime = null;
        job.LastSuccessfulRunDateTime = null;
        job.LastRunDurationSeconds = null;
        job.CreatedDateTime = _now.AddHours( -1 );
        job.ModifiedDateTime = _now.AddHours( -1 );

        AssertFindings( job, ServiceJobFindingCode.NeverRun );
    }

    [TestMethod]
    public void GetFindings_WithOnDemandJobThatNeverRan_ReturnsNone()
    {
        var job = CreateHealthyJob();
        job.CronExpression = ServiceJob.NeverScheduledCronExpression;
        job.LastStatus = null;
        job.LastRunDateTime = null;
        job.LastSuccessfulRunDateTime = null;
        job.LastRunDurationSeconds = null;

        AssertFindings( job );
    }

    [TestMethod]
    public void GetFindings_WhenStatusWasClearedByARestart_IsNotNeverRun()
    {
        var job = CreateHealthyJob();
        job.LastStatus = string.Empty;

        Assert.IsNull( ServiceJobHealthEvaluator.GetStatus( job ) );
        AssertFindings( job );
    }

    [TestMethod]
    public void GetFindings_WhenSeveralRunsPassedWithoutSuccess_ReturnsNoRecentSuccess()
    {
        var job = CreateHealthyJob();
        job.LastStatus = "Warning";

        // Runs at 4 AM on the 14th, 15th, and 16th did not succeed.
        job.LastSuccessfulRunDateTime = _lastRun.AddDays( -3 );
        AssertFindings( job, ServiceJobFindingCode.Warning, ServiceJobFindingCode.NoRecentSuccess );

        job.LastSuccessfulRunDateTime = _lastRun.AddDays( -2 );
        AssertFindings( job, ServiceJobFindingCode.Warning );
    }

    [TestMethod]
    public void GetFindings_WhenJobNeverSucceeded_ReturnsNoRecentSuccess()
    {
        var job = CreateHealthyJob();
        job.LastStatus = "Exception";
        job.LastSuccessfulRunDateTime = null;

        AssertFindings( job, ServiceJobFindingCode.Failing, ServiceJobFindingCode.NoRecentSuccess );
    }

    [TestMethod]
    [DataRow( null )]
    [DataRow( "" )]
    [DataRow( "every night" )]
    public void GetFindings_WithInvalidCron_ReturnsInvalidSchedule( string cronExpression )
    {
        var job = CreateHealthyJob();
        job.CronExpression = cronExpression;

        AssertFindings( job, ServiceJobFindingCode.InvalidSchedule );
        Assert.IsNull( ServiceJobHealthEvaluator.GetNextRunDateTime( job, _now ) );
    }

    [TestMethod]
    public void GetFindings_WhenRunIsLongerThanTheInterval_ReturnsOverlapping()
    {
        var job = CreateHealthyJob();
        job.CronExpression = "0 0/5 * * * ?";
        job.LastRunDateTime = _now.AddMinutes( -1 );
        job.LastSuccessfulRunDateTime = _now.AddMinutes( -1 );
        job.ModifiedDateTime = _now.AddMinutes( -1 );

        job.LastRunDurationSeconds = 290;
        AssertFindings( job );

        job.LastRunDurationSeconds = 310;
        AssertFindings( job, ServiceJobFindingCode.Overlapping );
    }

    [TestMethod]
    [DataRow( JobNotificationStatus.None )]
    [DataRow( JobNotificationStatus.Success )]
    public void GetFindings_WhenFailureSendsNoEmail_ReturnsUnwatched( JobNotificationStatus notificationStatus )
    {
        var job = CreateHealthyJob();
        job.NotificationStatus = notificationStatus;

        // A healthy job is not reported, because there is nothing to tell.
        AssertFindings( job );

        job.LastStatus = "Exception";
        AssertFindings( job, ServiceJobFindingCode.Failing, ServiceJobFindingCode.Unwatched );
    }

    [TestMethod]
    public void GetFindings_WhenThereIsNoRecipient_ReturnsUnwatched()
    {
        var job = CreateHealthyJob();
        job.LastStatus = "Warning";
        job.NotificationEmails = null;

        AssertFindings( job, ServiceJobFindingCode.Warning, ServiceJobFindingCode.Unwatched );

        // The email template can have its own recipient.
        AssertFindings( job, context => context.HasSharedNotificationRecipient = true, ServiceJobFindingCode.Warning );
    }

    [TestMethod]
    public void GetFindings_WhenFailingJobHasNoHistory_ReturnsNoHistory()
    {
        var job = CreateHealthyJob();
        job.EnableHistory = false;

        AssertFindings( job );

        job.LastStatus = "Exception";
        AssertFindings( job, ServiceJobFindingCode.Failing, ServiceJobFindingCode.NoHistory );

        // Rock records runs even when the flag is off.
        AssertFindings( job, context => context.HasRecordedRuns = true, ServiceJobFindingCode.Failing );
    }

    /// <summary>
    /// Creates a job that runs every day at 4 AM and has no problems.
    /// </summary>
    /// <returns>The job.</returns>
    private static ServiceJob CreateHealthyJob()
    {
        return new ServiceJob
        {
            Id = 10,
            Name = "Healthy",
            CronExpression = "0 0 4 1/1 * ? *",
            IsActive = true,
            NotificationStatus = JobNotificationStatus.All,
            NotificationEmails = "admin@example.com",
            EnableHistory = true,
            LastStatus = "Success",
            LastRunDateTime = _lastRun,
            LastSuccessfulRunDateTime = _lastRun,
            LastRunDurationSeconds = 60,
            CreatedDateTime = _now.AddYears( -1 ),
            ModifiedDateTime = _lastRun
        };
    }

    /// <summary>
    /// Creates a job that is running.
    /// </summary>
    /// <param name="lastDuration">How long the run before this one took.</param>
    /// <returns>The job.</returns>
    private static ServiceJob CreateRunningJob( TimeSpan lastDuration )
    {
        var job = CreateHealthyJob();

        job.LastStatus = "Running";
        job.LastRunDurationSeconds = ( int ) lastDuration.TotalSeconds;

        return job;
    }

    /// <summary>
    /// Checks that a job has exactly the expected problems.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <param name="expectedCodes">The expected problems, in any order.</param>
    private static void AssertFindings( ServiceJob job, params ServiceJobFindingCode[] expectedCodes )
    {
        AssertFindings( job, _ => { }, expectedCodes );
    }

    /// <summary>
    /// Checks that a job has exactly the expected problems.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <param name="configure">Changes the facts about the job before the check.</param>
    /// <param name="expectedCodes">The expected problems, in any order.</param>
    private static void AssertFindings( ServiceJob job, Action<ServiceJobHealthContext> configure, params ServiceJobFindingCode[] expectedCodes )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var context = new ServiceJobHealthContext { Now = _now };

        configure( context );

        var findings = ServiceJobHealthEvaluator.GetFindings( job, context );

        CollectionAssert.AreEquivalent(
            expectedCodes,
            findings.Select( f => f.Code ).ToArray(),
            $"Found: {findings.Select( f => $"{f.Code}: {f.Detail}" ).ToList().AsDelimited( " | " )}" );
        Assert.IsTrue( findings.All( f => f.Detail.IsNotNullOrWhiteSpace() && !f.Detail.Contains( "\n" ) ) );
    }
}
