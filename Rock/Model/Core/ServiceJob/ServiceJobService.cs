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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;

using Quartz;
using Quartz.Impl;
using Quartz.Impl.Matchers;

using Rock.Attribute;
using Rock.Bus.Locking;
using Rock.Configuration;
using Rock.Data;
using Rock.Jobs;
using Rock.ViewModels.Blocks.Core.ServiceJobDetail;
using Rock.ViewModels.Utility;

namespace Rock.Model
{
    /// <summary>
    /// Service/Data access class for <see cref="Rock.Model.ServiceJob"/> entity objects.
    /// </summary>
    public partial class ServiceJobService
    {
        /// <summary>
        /// The identifiers of the jobs that <see cref="RunNowAsync(ServiceJob)"/> is starting or running in this process.
        /// </summary>
        private static readonly ConcurrentDictionary<int, bool> _runNowJobIds = new ConcurrentDictionary<int, bool>();

        /// <summary>
        /// Returns a queryable collection of active <see cref="Rock.Model.ServiceJob">Jobs</see>
        /// </summary>
        /// <returns>A queryable collection that contains all active <see cref="Rock.Model.ServiceJob">Jobs</see></returns>
        public IQueryable<ServiceJob> GetActiveJobs()
        {
            return Queryable().Where( t => t.IsActive == true );
        }

        /// <summary>
        /// Returns a queryable collection of all <see cref="Rock.Model.ServiceJob">Jobs</see>
        /// </summary>
        /// <returns>A queryable collection of all <see cref="Rock.Model.ServiceJob"/>Jobs</returns>
        public IQueryable<ServiceJob> GetAllJobs()
        {
            return Queryable();
        }

        /// <summary>
        /// Runs the now.
        /// </summary>
        /// <param name="job">The job.</param>
        /// <returns><c>true</c> if XXXX, <c>false</c> otherwise.</returns>
        internal bool RunNow( ServiceJob job )
        {
            var task = Task.Run( async () => await RunNowAsync( job ) );
            task.Wait();
            return task.Result;
        }

        /// <summary>
        /// Determines whether the job is running now, either on its schedule or from a Run Now request,
        /// on any server. This never affects a job that is running or about to start.
        /// </summary>
        /// <param name="jobId">The job identifier.</param>
        /// <returns><c>true</c> if the job is running; otherwise <c>false</c>.</returns>
        internal static bool IsJobRunning( int jobId )
        {
            if ( _runNowJobIds.ContainsKey( jobId ) )
            {
                return true;
            }

            /*
                12/29/2026 - MSE

                RockTriggerListener holds this lock for as long as a job runs. Look at the lock without taking it.
                Taking it, even for a moment, could make RockTriggerListener veto a job that is starting at that time.
                When distributed locking is turned off there is no lock to look at, so only the jobs started by
                Run Now in this process are known.

                Reason: Checking if a job is running must never stop a job from running.
            */
            var lockProvider = RockApp.Current.GetRequiredService<IDistributedLockProvider>() as SqlServerDistributedLockProvider;

            return lockProvider?.IsLockHeld( typeof( RockTriggerListener ), jobId.ToString() ) == true;
        }

        /// <summary>
        /// Schedules the Job to run immediately using the Quartz Scheduler
        /// and waits for the job to finish.
        /// Returns <c>false</c> with an <c>out</c> if the job is already running as a RunNow job or if an exception occurs.
        /// NOTE: This will take at least 10 seconds to ensure the Quartz scheduler successfully started the job, plus any additional time that might
        /// still be needed to complete the job.
        /// </summary>
        /// <param name="job">The job.</param>
        /// <returns></returns>
        internal static async Task<bool> RunNowAsync( ServiceJob job )
        {
            if ( job == null )
            {
                return false;
            }

            // use a new RockContext instead of using this.Context so we can SaveChanges without affecting other RockContext's with pending changes.
            var rockContext = RockApp.Current.CreateRockContext();

            /*
                12/29/2026 - MSE

                Two requests for the same job can get here at the same time. The checks below only see a scheduler
                that has already started, so both requests would try to create it and the second one would fail with
                an exception and a false "Error Loading Job" history record. Only let the first request continue.

                Reason: A repeated Run Now request must not be recorded as a job failure.
            */
            if ( !_runNowJobIds.TryAdd( job.Id, true ) )
            {
                return false;
            }

            try
            {
                // create a scheduler specific for the job
                var scheduleConfig = new NameValueCollection();

                var jobId = job.Id;

                var runNowSchedulerName = ( "RunNow:" + job.Guid.ToString( "N" ) ).Truncate( 40 );
                scheduleConfig.Add( StdSchedulerFactory.PropertySchedulerInstanceName, runNowSchedulerName );
                var schedulerFactory = new StdSchedulerFactory( scheduleConfig );
#if REVIEW_NET
                var sched = await new StdSchedulerFactory( scheduleConfig ).GetScheduler();
#else
                var sched = new StdSchedulerFactory( scheduleConfig ).GetScheduler();
#endif

                if ( sched.IsStarted )
                {
                    // the job is currently running as a RunNow job
                    return false;
                }

                // Probe the distributed lock as a hint. If we cannot grab it
                // immediately, some other scheduler (on this node or elsewhere
                // in the farm) is running the job — bail with false so the
                // caller can surface "already running" to the user. If we do
                // grab it, dispose immediately and proceed; the race window
                // between this probe and the actual fire is acceptable because
                // RockTriggerListener.VetoJobExecution will re-acquire and
                // veto if another node wins the race in that window. This
                // replaces a Quartz-internals enumeration
                // (StdSchedulerFactory().AllSchedulers) that only saw local
                // schedulers and does not compose across the farm.
                var lockProvider = RockApp.Current.GetRequiredService<IDistributedLockProvider>();
                using ( var probe = lockProvider.TryAcquire( typeof( RockTriggerListener ), jobId.ToString(), TimeSpan.Zero ) )
                {
                    if ( !probe.IsAcquired )
                    {
                        return false;
                    }
                }

                // create the quartz job and trigger
                var jobDetail = new ServiceJobService( rockContext ).BuildQuartzJob( job );
                var jobDataMap = jobDetail.JobDataMap;

                if ( jobDataMap != null )
                {
                    // Force the <string, string> dictionary so that within Jobs, it is always okay to use
                    // JobDataMap.GetString(). This mimics Rock attributes always being stored as strings.
                    // If we allow non-strings, like integers, then JobDataMap.GetString() throws an exception.
                    jobDetail.JobDataMap.PutAll( jobDataMap.ToDictionary( kvp => kvp.Key, kvp => ( object ) kvp.Value ) );
                }

                var jobTrigger = TriggerBuilder.Create()
                    .WithIdentity( job.Guid.ToString(), job.Name )
                    .StartNow()
                    .Build();

                // schedule the job
#if REVIEW_NET
                await sched.ScheduleJob( jobDetail, jobTrigger );
#else
                sched.ScheduleJob( jobDetail, jobTrigger );
#endif

                // set up the listener to report back from the job when it completes
                var listener = new RunNowRockJobListener( job.Id );
                sched.ListenerManager.AddJobListener( listener, EverythingMatcher<JobKey>.AllJobs() );

                // Register the trigger listener so Run Now goes through the same
                // pre-execution gate as scheduled runs: cross-node distributed
                // lock acquisition (VetoJobExecution in RockTriggerListener) plus
                // the legacy "another scheduler already running this job" check.
                // Without this, a Run Now on one node would bypass distributed
                // coordination and could race a scheduled fire on another node.
                sched.ListenerManager.AddTriggerListener( new RockTriggerListener(), EverythingMatcher<TriggerKey>.AllTriggers() );

                // start the scheduler
#if REVIEW_NET
                await sched.Start();
#else
                sched.Start();
#endif

                // Wait up to 10 seconds for the job to complete. If the job
                // hasn't completed yet, the Shutdown call below will wait.
                await Task.WhenAny( listener.JobCompletedTask, Task.Delay( 10 * 1000 ) );

                // stop the scheduler when done with job
#if REVIEW_NET
                await sched.Shutdown( true );
#else
                sched.Shutdown( true );
#endif

                return true;
            }
            catch ( Exception ex )
            {
                // create a friendly error message
                ExceptionLogService.LogException( ex, null );
                var errorMessage = string.Format( "Error doing a 'Run Now' on job: {0}. \n\n{2}", job.Name, job.Assembly, ex.Message );
                job.LastStatusMessage = errorMessage;
                job.LastStatus = "Error Loading Job";
                rockContext.SaveChanges();

                var jobHistoryService = new ServiceJobHistoryService( rockContext );
                jobHistoryService.AddErrorServiceJobHistory( job );
                rockContext.SaveChanges();

                return false;
            }
            finally
            {
                _runNowJobIds.TryRemove( job.Id, out _ );
            }
        }

        private static ConcurrentDictionary<string, bool> _verifiedJobTypeAttributes = new ConcurrentDictionary<string, bool>();

        /// <summary>
        /// Updates the attributes on the Job's Job Type if they haven't been verified yet
        /// </summary>
        /// <param name="jobCompiledType">Type of the job compiled.</param>
        public static void UpdateAttributesIfNeeded( Type jobCompiledType )
        {
            if ( !_verifiedJobTypeAttributes.ContainsKey( jobCompiledType.FullName ) )
            {
                int? jobEntityTypeId = Rock.Web.Cache.EntityTypeCache.Get( "Rock.Model.ServiceJob" ).Id;
                Rock.Attribute.Helper.UpdateAttributes( jobCompiledType, jobEntityTypeId, "Class", jobCompiledType.FullName );
                _verifiedJobTypeAttributes.TryAdd( jobCompiledType.FullName, true );
            }
        }

        /// <summary>
        /// Builds a Quartz Job for a specified <see cref="Rock.Model.ServiceJob">Job</see>
        /// </summary>
        /// <param name="job">The <see cref="Rock.Model.ServiceJob"/> to create a Quarts Job for.</param>
        /// <returns>A object that implements the <see cref="Quartz.IJobDetail"/> interface</returns>
        public IJobDetail BuildQuartzJob( ServiceJob job )
        {
            var type = job.GetCompiledType();
            if ( type == null )
            {
                return null;
            }

            UpdateAttributesIfNeeded( type );

#pragma warning disable CS0618 // Type or member is obsolete
            JobDataMap map = new JobDataMap();
#pragma warning restore CS0618 // Type or member is obsolete

            // create the quartz job object
            IJobDetail jobDetail = JobBuilder.Create( type )
            .WithDescription( job.Id.ToString() )
            .WithIdentity( job.Guid.ToString(), job.Name )
            .UsingJobData( map )
            .Build();

            return jobDetail;
        }

        /// <summary>
        /// Builds a Quartz schedule trigger
        /// </summary>
        /// <param name="job">The <see cref="Rock.Model.ServiceJob">Job</see> to create a <see cref="Quartz.ITrigger"/> compatible Trigger.</param>
        /// <returns>A Quartz trigger that implements <see cref="Quartz.ITrigger"/> for the specified job.</returns>
        public ITrigger BuildQuartzTrigger( ServiceJob job )
        {

            string cronExpression;
            if ( IsValidCronDescription( job.CronExpression ) )
            {
                cronExpression = job.CronExpression;
            }
            else
            {
                // Invalid cron expression, so specify to never run.
                // If they view the job in ScheduledJobDetail they'll see that it isn't a valid expression.
                cronExpression = ServiceJob.NeverScheduledCronExpression;
            }

            // create quartz trigger
            ITrigger trigger = ( ICronTrigger ) TriggerBuilder.Create()
                .WithIdentity( job.Guid.ToString(), job.Name )
                .WithCronSchedule( cronExpression, x =>
                {
                    x.InTimeZone( RockDateTime.OrgTimeZoneInfo );
                    x.WithMisfireHandlingInstructionDoNothing();
                } )
                .StartNow()
                .Build();

            return trigger;
        }

        /// <summary>
        /// Determines whether the Cron Expression is valid for Quartz
        /// </summary>
        /// <param name="cronExpression">The cron expression.</param>
        /// <returns>bool.</returns>
        public static bool IsValidCronDescription( string cronExpression )
        {
            return Quartz.CronExpression.IsValidExpression( cronExpression );
        }

        /// <summary>
        /// Gets the first time after the given time that the cron expression
        /// will fire. This uses the same time zone as the job scheduler.
        /// </summary>
        /// <param name="cronExpression">The cron expression.</param>
        /// <param name="afterDateTime">The Rock date and time to start from. This time itself is not included.</param>
        /// <returns>The next Rock date and time, or <c>null</c> if the expression is not valid or will never fire again.</returns>
        internal static DateTime? GetNextScheduledDateTime( string cronExpression, DateTime afterDateTime )
        {
            if ( cronExpression.IsNullOrWhiteSpace() || !IsValidCronDescription( cronExpression ) )
            {
                return null;
            }

            var expression = new CronExpression( cronExpression )
            {
                TimeZone = RockDateTime.OrgTimeZoneInfo
            };

            // Job dates are stored without an offset, in the organization's time
            // zone. Add the offset so daylight saving changes come out right.
            var unspecifiedDateTime = DateTime.SpecifyKind( afterDateTime, DateTimeKind.Unspecified );
            var offset = RockDateTime.OrgTimeZoneInfo.GetUtcOffset( unspecifiedDateTime );
            var nextDateTime = expression.GetNextValidTimeAfter( new DateTimeOffset( unspecifiedDateTime, offset ) );

            if ( !nextDateTime.HasValue )
            {
                return null;
            }

            return TimeZoneInfo.ConvertTime( nextDateTime.Value, RockDateTime.OrgTimeZoneInfo ).DateTime;
        }

        /// <summary>
        /// Gets a friendly cron description, or 'Invalid Cron Expression' if it isn't valid.
        /// </summary>
        /// <param name="cronExpression">The cron expression.</param>
        /// <returns>string.</returns>
        [Obsolete( "The CronExpressionDescriptor library is no longer supported." )]
        [RockObsolete( "19.0" )]
        public static string GetCronDescription( string cronExpression )
        {
            return "Not Supported";
        }

        /// <summary>
        /// Gets every class that can be scheduled as a job, in order of full name.
        /// This also makes sure that the attributes of each class exist. A class
        /// whose attributes cannot be updated is left out.
        /// </summary>
        /// <returns>A list of job classes.</returns>
        internal static List<Type> GetJobTypes()
        {
#pragma warning disable CS0618 // Type or member is obsolete
            var jobs = Rock.Reflection.FindTypes( typeof( Quartz.IJob ) ).Values
                .Union( Rock.Reflection.FindTypes( typeof( RockJob ) ).Values )
                .Distinct();
#pragma warning restore CS0618 // Type or member is obsolete
            var jobsList = jobs.ToList();
            foreach ( var job in jobs )
            {
                try
                {
                    ServiceJobService.UpdateAttributesIfNeeded( job );
                }
                catch
                {
                    jobsList.Remove( job );
                }
            }

            return jobsList
                .OrderBy( a => a.FullName )
                .ToList();
        }

        /// <summary>
        /// Gets the options that describe every job type an administrator can
        /// pick when adding a job.
        /// </summary>
        /// <returns>A list of job type options.</returns>
        internal static List<ServiceJobOptionsBag> GetJobTypeOptions()
        {
            var jobTypeOptions = new List<ServiceJobOptionsBag>();
            foreach ( var job in GetJobTypes() )
            {
                var friendlyName = GetJobTypeFriendlyName( job.FullName );
                var description = Rock.Reflection.GetDescription( job ) ?? string.Empty;
                jobTypeOptions.Add( new ServiceJobOptionsBag
                {
                    JobType = new ListItemBag
                    {
                        Text = friendlyName,
                        Value = job.FullName
                    },
                    DefaultName = friendlyName,
                    DefaultDescription = description
                } );
            }

            return jobTypeOptions;
        }

        /// <summary>
        /// Get Job Type Friendly Name
        /// </summary>
        private static string GetJobTypeFriendlyName( string jobType )
        {
            string friendlyName;
            if ( jobType.Contains( "Rock.Jobs." ) )
            {
                friendlyName = jobType.Replace( "Rock.Jobs.", string.Empty ).SplitCase();
            }
            else
            {
                friendlyName = string.Format( "{0} (Plugin)", jobType.Split( '.' ).Last().SplitCase() );
            }
            return friendlyName;
        }

        /// <summary>
        /// Deletes the job.
        /// </summary>
        /// <param name="jobId">The job identifier.</param>
        public static void DeleteJob( int jobId )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var jobService = new ServiceJobService( rockContext );
                var job = jobService.Get( jobId );

                if ( job != null )
                {
                    jobService.Delete( job );
                    rockContext.SaveChanges();
                    return;
                }
            }
        }

        /// <summary>
        /// Starts the quartz scheduler.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         <strong>This is an internal API</strong> that supports the Rock
        ///         infrastructure and not subject to the same compatibility standards
        ///         as public APIs. It may be changed or removed without notice in any
        ///         release and should therefore not be directly used in any plug-ins.
        ///     </para>
        /// </remarks>
        [RockInternal( "1.15" )]
        public static void StartQuartzScheduler()
        {
            QuartzScheduler?.StartDelayed( TimeSpan.FromSeconds( 10 ) );
        }

        /// <summary>
        /// Shutdowns the quartz scheduler.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         <strong>This is an internal API</strong> that supports the Rock
        ///         infrastructure and not subject to the same compatibility standards
        ///         as public APIs. It may be changed or removed without notice in any
        ///         release and should therefore not be directly used in any plug-ins.
        ///     </para>
        /// </remarks>
        [RockInternal( "1.15" )]
        public static void ShutdownQuartzScheduler()
        {
#if REVIEW_NET
            QuartzScheduler?.Shutdown().Wait();
#else
            QuartzScheduler?.Shutdown();
#endif
        }

        /// <summary>
        /// Gets the quartz scheduler.
        /// </summary>
        /// <value>The quartz scheduler.</value>
        internal static IScheduler QuartzScheduler { get; private set; } = null;

#if REVIEW_NET
        internal static async Task InitializeJobScheduler()
#else
        internal static void InitializeJobScheduler()
#endif
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                // create scheduler
                ISchedulerFactory schedulerFactory = new StdSchedulerFactory();
#if REVIEW_NET
                QuartzScheduler = await schedulerFactory.GetScheduler();
#else
                QuartzScheduler = schedulerFactory.GetScheduler();
#endif

                // get list of active jobs
                ServiceJobService jobService = new ServiceJobService( rockContext );
                var activeJobList = jobService.GetActiveJobs().OrderBy( a => a.Name ).ToList();
                foreach ( ServiceJob job in activeJobList )
                {
                    const string ErrorLoadingStatus = "Error Loading Job";

                    try
                    {
                        IJobDetail jobDetail = jobService.BuildQuartzJob( job );
                        if ( jobDetail == null )
                        {
                            continue;
                        }

                        ITrigger jobTrigger = jobService.BuildQuartzTrigger( job );

                        // Schedule the job (unless the cron expression is set to never run for an on-demand job like rebuild streaks)
                        if ( job.CronExpression != ServiceJob.NeverScheduledCronExpression )
                        {
#if REVIEW_NET
                            await QuartzScheduler.ScheduleJob( jobDetail, jobTrigger );
#else
                            QuartzScheduler.ScheduleJob( jobDetail, jobTrigger );
#endif
                        }

                        //// if the last status was an error, but we now loaded successful, clear the error
                        // also, if the last status was 'Running', clear that status because it would have stopped if the app restarted
                        if ( job.LastStatus == ErrorLoadingStatus || job.LastStatus == "Running" )
                        {
                            job.LastStatusMessage = string.Empty;
                            job.LastStatus = string.Empty;
                            rockContext.SaveChanges();
                        }
                    }
                    catch ( Exception exception )
                    {
                        // create a friendly error message
                        string message = $"Error loading the job: {job.Name}.\n\n{exception.Message}";

                        // log the error
                        var startupException = new Exception( message, exception );

                        ExceptionLogService.LogException( startupException, null );

                        job.LastStatusMessage = message;
                        job.LastStatus = ErrorLoadingStatus;
                        job.LastStatus = ErrorLoadingStatus;
                        rockContext.SaveChanges();

                        var jobHistoryService = new ServiceJobHistoryService( rockContext );
                        jobHistoryService.AddErrorServiceJobHistory( job );
                        rockContext.SaveChanges();
                    }
                }

                // set up the listener to report back from jobs as they complete
                QuartzScheduler.ListenerManager.AddJobListener( new RockJobListener(), EverythingMatcher<JobKey>.AllJobs() );

                // set up a trigger listener that can prevent a job from running if another scheduler is
                // already running it (i.e., someone running it manually).
                QuartzScheduler.ListenerManager.AddTriggerListener( new RockTriggerListener(), EverythingMatcher<JobKey>.AllTriggers() );

                // start the scheduler
                // Note, wait to start until Rock is fully started.
            }
        }
    }
}
