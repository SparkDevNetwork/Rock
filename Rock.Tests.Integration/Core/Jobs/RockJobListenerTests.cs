using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Quartz;
using Quartz.Impl;
using Quartz.Impl.Matchers;

using Rock.Communication.Transport;
using Rock.Configuration;
using Rock.Data;
using Rock.Jobs;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;

using SmtpServer;
using SmtpServer.Protocol;
using SmtpServer.Storage;

namespace Rock.Tests.Integration.Core.Jobs
{
    [TestClass]
    public class RockJobListenerTests : DatabaseTestsBase
    {
        public static ConcurrentStack<string> actualEmails = new ConcurrentStack<string>();
        private int smtpPort;
        private string _originalSmtpPort;
        private string _originalSmtpServer;
        private string TestJobGuidString = "84AE12A7-968B-4D28-AB39-81D36D1F230E";

        [TestInitialize]
        public void TestInitialize()
        {
            RemoveTestJob();

            smtpPort = GetFirstAvailablePort();
            UpdateSmtpPortNumber( smtpPort.ToString() );
            UpdateSmtpServerNumber( "localhost" );
            StartEmailServer();
        }

        [TestCleanup]
        public void TestCleanup()
        {
            RemoveTestJob();
            UpdateSmtpPortNumber( _originalSmtpPort );
            UpdateSmtpServerNumber( _originalSmtpServer );
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleExceptionCorrectly()
        {
            var expectedExceptionMessage = $"{Guid.NewGuid()} Rock Job Listener Exception Message";
            var jobDataMapDictionary = GetJobDataMapDictionary( TestResultType.Exception, expectedExceptionMessage );

            await RunJob( jobDataMapDictionary );

            var actualJob = GetAddTestJob( jobDataMapDictionary );

            Assert.AreEqual( expectedExceptionMessage, actualJob.LastStatusMessage );
            Assert.AreEqual( "Exception", actualJob.LastStatus );

            var exceptions = new ExceptionLogService( RockApp.Current.CreateRockContext() ).Queryable().Where( els => els.Description == expectedExceptionMessage );
            Assert.HasCount( 1, exceptions );
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleExceptionNotificationsCorrectly()
        {
            var expectedExceptionMessage = $"{Guid.NewGuid()} Rock Job Listener Exception Message";

            await RunJob( GetJobDataMapDictionary( TestResultType.Exception, expectedExceptionMessage ), JobNotificationStatus.All );

            actualEmails.TryPop( out var message );
            Assert.Contains( expectedExceptionMessage, message );
            RemoveTestJob();

            await RunJob( GetJobDataMapDictionary( TestResultType.Exception, expectedExceptionMessage ), JobNotificationStatus.Error );

            actualEmails.TryPop( out message );
            Assert.Contains( expectedExceptionMessage, message );
            RemoveTestJob();

            await RunJob( GetJobDataMapDictionary( TestResultType.Exception, expectedExceptionMessage ), JobNotificationStatus.Success );

            Assert.IsFalse( actualEmails.TryPop( out message ) );
            RemoveTestJob();

            await RunJob( GetJobDataMapDictionary( TestResultType.Exception, expectedExceptionMessage ), JobNotificationStatus.None );

            Assert.IsFalse( actualEmails.TryPop( out message ) );
            RemoveTestJob();
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleWarningNotificationsCorrectly()
        {
            var expectedExceptionMessage = $"{Guid.NewGuid()} Rock Job Listener Warning Message";

            await RunJob( GetJobDataMapDictionary( TestResultType.Warning, expectedExceptionMessage ), JobNotificationStatus.All );

            actualEmails.TryPop( out var message );
            Assert.Contains( expectedExceptionMessage, message );
            RemoveTestJob();

            await RunJob( GetJobDataMapDictionary( TestResultType.Warning, expectedExceptionMessage ), JobNotificationStatus.Error );

            actualEmails.TryPop( out message );
            Assert.Contains( expectedExceptionMessage, message );
            RemoveTestJob();

            await RunJob( GetJobDataMapDictionary( TestResultType.Warning, expectedExceptionMessage ), JobNotificationStatus.Success );

            Assert.IsFalse( actualEmails.TryPop( out message ) );
            RemoveTestJob();

            await RunJob( GetJobDataMapDictionary( TestResultType.Warning, expectedExceptionMessage ), JobNotificationStatus.None );

            Assert.IsFalse( actualEmails.TryPop( out message ) );
            RemoveTestJob();
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleSuccessNotificationsCorrectly()
        {
            var expectedExceptionMessage = $"{Guid.NewGuid()} Rock Job Listener Success";

            await RunJob( GetJobDataMapDictionary( TestResultType.Success, expectedExceptionMessage ), JobNotificationStatus.All );

            actualEmails.TryPop( out var message );
            Assert.Contains( expectedExceptionMessage, message );
            RemoveTestJob();

            await RunJob( GetJobDataMapDictionary( TestResultType.Success, expectedExceptionMessage ), JobNotificationStatus.Error );

            Assert.IsFalse( actualEmails.TryPop( out message ) );
            RemoveTestJob();

            await RunJob( GetJobDataMapDictionary( TestResultType.Success, expectedExceptionMessage ), JobNotificationStatus.Success );

            actualEmails.TryPop( out message );
            Assert.Contains( expectedExceptionMessage, message );
            RemoveTestJob();

            await RunJob( GetJobDataMapDictionary( TestResultType.Success, expectedExceptionMessage ), JobNotificationStatus.None );

            Assert.IsFalse( actualEmails.TryPop( out message ) );
            RemoveTestJob();
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleMultipleAggregateExceptionCorrectly()
        {
            var expectedExceptionMessage = $"{Guid.NewGuid()} Rock Job Listener Multiple Aggregate Exception Message";
            var jobDataMapDictionary = GetJobDataMapDictionary( TestResultType.MultipleAggregateException, expectedExceptionMessage );

            await RunJob( jobDataMapDictionary );

            var actualJob = GetAddTestJob( jobDataMapDictionary );

            Assert.AreEqual( $"One or more exceptions occurred. First Exception: {expectedExceptionMessage} 1", actualJob.LastStatusMessage );
            Assert.AreEqual( "Exception", actualJob.LastStatus );

            var exceptions = new ExceptionLogService( RockApp.Current.CreateRockContext() ).Queryable().Where( els => els.Description.Contains( expectedExceptionMessage ) );
            Assert.IsGreaterThan( 1, exceptions.Count() );
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleSingleAggregateExceptionCorrectly()
        {
            var expectedExceptionMessage = $"{Guid.NewGuid()} Rock Job Listener Single Aggregate Exception Message";
            var jobDataMapDictionary = GetJobDataMapDictionary( TestResultType.SingleAggregateException, expectedExceptionMessage );
            await RunJob( jobDataMapDictionary );

            var actualJob = GetAddTestJob( jobDataMapDictionary );

            Assert.AreEqual( expectedExceptionMessage, actualJob.LastStatusMessage );
            Assert.AreEqual( "Exception", actualJob.LastStatus );

            var exceptions = new ExceptionLogService( RockApp.Current.CreateRockContext() ).Queryable().Where( els => els.Description == expectedExceptionMessage );
            Assert.HasCount( 1, exceptions );
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleWarningExceptionCorrectly()
        {
            var expectedResultMessage = $"{Guid.NewGuid()} Rock Job Listener Completed With Warnings";
            var jobDataMapDictionary = GetJobDataMapDictionary( TestResultType.Warning, expectedResultMessage );

            await RunJob( jobDataMapDictionary );

            var actualJob = GetAddTestJob( jobDataMapDictionary );

            Assert.AreEqual( expectedResultMessage, actualJob.LastStatusMessage );
            Assert.AreEqual( "Warning", actualJob.LastStatus );

            // Job warnings belong in the job status, not the Exception Log.
            var exceptions = new ExceptionLogService( RockApp.Current.CreateRockContext() ).Queryable().Where( els => els.Description.Contains( expectedResultMessage ) );
            Assert.HasCount( 0, exceptions );
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleWarningWithMultipleAggregateException()
        {
            var expectedResultMessage = $"{Guid.NewGuid()} Rock Job Listener Completed With Warnings";
            var jobDataMapDictionary = GetJobDataMapDictionary( TestResultType.WarningWithMultipleAggregateException, expectedResultMessage );

            await RunJob( jobDataMapDictionary );

            var actualJob = GetAddTestJob( jobDataMapDictionary );

            Assert.AreEqual( expectedResultMessage, actualJob.LastStatusMessage );
            Assert.AreEqual( "Warning", actualJob.LastStatus );

            // Job warnings belong in the job status, not the Exception Log.
            var exceptions = new ExceptionLogService( RockApp.Current.CreateRockContext() ).Queryable().Where( els => els.Description.Contains( expectedResultMessage ) );
            Assert.HasCount( 0, exceptions );
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleWarningWithSingleAggregateException()
        {
            var expectedResultMessage = $"{Guid.NewGuid()} Rock Job Listener Completed With Warnings";
            var jobDataMapDictionary = GetJobDataMapDictionary( TestResultType.WarningWithSingleAggregateException, expectedResultMessage );

            await RunJob( jobDataMapDictionary );

            var actualJob = GetAddTestJob( jobDataMapDictionary );

            Assert.AreEqual( expectedResultMessage, actualJob.LastStatusMessage );
            Assert.AreEqual( "Warning", actualJob.LastStatus );

            // Job warnings belong in the job status, not the Exception Log.
            var exceptions = new ExceptionLogService( RockApp.Current.CreateRockContext() ).Queryable().Where( els => els.Description.Contains( expectedResultMessage ) );
            Assert.HasCount( 0, exceptions );
        }

        [TestMethod]
        public async Task RockJobListenerShouldStillLogNonWarningExceptionsToExceptionLog()
        {
            // Warnings are no longer written to the Exception Log. Make sure that change
            // does not hide real failures: a job that throws any other exception must
            // still add a row to the Exception Log.
            var warningMessage = $"{Guid.NewGuid()} Rock Job Listener Warning Not Logged";
            var exceptionMessage = $"{Guid.NewGuid()} Rock Job Listener Exception Still Logged";

            await RunJob( GetJobDataMapDictionary( TestResultType.Warning, warningMessage ) );
            RemoveTestJob();

            var exceptionJobDataMapDictionary = GetJobDataMapDictionary( TestResultType.Exception, exceptionMessage );
            await RunJob( exceptionJobDataMapDictionary );

            var actualJob = GetAddTestJob( exceptionJobDataMapDictionary );

            Assert.AreEqual( "Exception", actualJob.LastStatus );
            Assert.AreEqual( exceptionMessage, actualJob.LastStatusMessage );

            var exceptionLogQuery = new ExceptionLogService( RockApp.Current.CreateRockContext() ).Queryable();
            Assert.HasCount( 0, exceptionLogQuery.Where( els => els.Description.Contains( warningMessage ) ) );
            Assert.HasCount( 1, exceptionLogQuery.Where( els => els.Description == exceptionMessage ) );
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleSuccessCorrectly()
        {
            var expectedResultMessage = $"{Guid.NewGuid()} Rock Job Listener Success!";
            var expectedExceptionsCount = new ExceptionLogService( RockApp.Current.CreateRockContext() ).Queryable().Count();
            var jobDataMapDictionary = GetJobDataMapDictionary( TestResultType.Success, expectedResultMessage );

            await RunJob( jobDataMapDictionary );

            var actualExceptionsCount = new ExceptionLogService( RockApp.Current.CreateRockContext() ).Queryable().Count();

            var actualJob = GetAddTestJob( jobDataMapDictionary );

            Assert.AreEqual( expectedResultMessage, actualJob.LastStatusMessage );
            Assert.AreEqual( "Success", actualJob.LastStatus );

            Assert.AreEqual( expectedExceptionsCount, actualExceptionsCount );
        }

        /// <summary>
        /// The chat sync is tried again within seconds after a failure. Rock emails when it begins to fail,
        /// and again once it has worked in between or a day has passed. Only the job's history is asked, so
        /// a restart of Rock changes nothing.
        /// </summary>
        [TestMethod]
        public async Task TheChatSyncIsEmailedAboutWhenItBeginsToFailAndThenOnceADay()
        {
            async Task<int> Emails( Action execute )
            {
                actualEmails.Clear();
                ChatSyncStandIn.Run = execute;
                await RunJob( new Dictionary<string, string>(), JobNotificationStatus.Error, typeof( ChatSyncStandIn ) );
                return actualEmails.Count;
            }

            void Warn() => throw new RockJobWarningException( "made up warning" );
            void Crash() => throw new Exception( "made up crash" );

            Assert.AreEqual( 1, await Emails( Crash ) );
            actualEmails.TryPeek( out var email );
            Assert.Contains( "made up crash", email );
            Assert.AreEqual( 0, await Emails( Crash ) );
            Assert.AreEqual( 0, await Emails( Warn ), "another failure of the same stretch" );

            Assert.AreEqual( 0, await Emails( () => ChatSyncStandIn.Says = ChatPlatformSync.BackoffSkipPrefix + "later." ) );
            Assert.AreEqual( 0, await Emails( Warn ), "a run that waited has not worked" );

            MakeTestJobHistoryOlder( TimeSpan.FromHours( 23 ) );
            Assert.AreEqual( 0, await Emails( Warn ) );
            MakeTestJobHistoryOlder( TimeSpan.FromHours( 2 ) );
            Assert.AreEqual( 1, await Emails( Warn ), "a day has passed" );
            Assert.AreEqual( 0, await Emails( Warn ) );

            Assert.AreEqual( 0, await Emails( () => ChatSyncStandIn.Says = "All is well." ) );
            Assert.AreEqual( 1, await Emails( Warn ), "it had worked in between" );
        }

        /// <summary>
        /// A job that cannot say whether its failure is worth an email is emailed about, as every job was.
        /// </summary>
        [TestMethod]
        public async Task AJobThatCannotAnswerIsEmailedAboutAndItsRunIsSaved()
        {
            actualEmails.Clear();
            await RunJob( new Dictionary<string, string>(), JobNotificationStatus.Error, typeof( JobThatCannotAnswer ) );

            Assert.AreEqual( 1, actualEmails.Count );
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                Assert.AreEqual( "Warning", new ServiceJobService( rockContext ).Get( testJobId ).LastStatus );
            }
        }

        public class JobThatCannotAnswer : RockJob
        {
            public override void Execute()
            {
                throw new RockJobWarningException( "made up warning" );
            }

            internal override bool IsFailureEmailed( ServiceJob job )
            {
                throw new InvalidOperationException( "made up" );
            }
        }

        private void MakeTestJobHistoryOlder( TimeSpan age )
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                foreach ( var run in new ServiceJobHistoryService( rockContext ).Queryable().Where( h => h.ServiceJobId == testJobId ).ToList() )
                {
                    run.StartDateTime -= age;
                    run.StopDateTime -= age;
                }

                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// The chat sync job with a run that a test makes up.
        /// </summary>
        public class ChatSyncStandIn : ChatPlatformSync
        {
            public static Action Run { get; set; }

            public static string Says { get; set; }

            public override void Execute()
            {
                Says = null;
                Run();
                Result = Says;
            }
        }

        private async Task RunJob( Dictionary<string, string> jobDataMapDictionary, JobNotificationStatus jobNotificationStatus = JobNotificationStatus.None, Type jobType = null )
        {
            var job = GetAddTestJob( jobDataMapDictionary, jobNotificationStatus, jobType );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var jobService = new ServiceJobService( rockContext );

                if ( job != null )
                {
                    // create a scheduler specific for the job
                    var scheduleConfig = new System.Collections.Specialized.NameValueCollection();
                    var runNowSchedulerName = ( "RunNow:" + job.Guid.ToString( "N" ) ).Truncate( 40 );
                    scheduleConfig.Add( StdSchedulerFactory.PropertySchedulerInstanceName, runNowSchedulerName );
                    var schedulerFactory = new StdSchedulerFactory( scheduleConfig );
                    var sched = new StdSchedulerFactory( scheduleConfig ).GetScheduler();
                    if ( sched.IsStarted )
                    {
                        // the job is currently running as a RunNow job
                        return;
                    }

                    // Check if another scheduler is running this job
                    try
                    {
                        var otherSchedulers = new Quartz.Impl.StdSchedulerFactory().AllSchedulers
                            .Where( s => s.SchedulerName != runNowSchedulerName );

                        foreach ( var scheduler in otherSchedulers )
                        {
                            if ( scheduler.GetCurrentlyExecutingJobs().Where( j => j.JobDetail.Description == job.Id.ToString() &&
                                j.JobDetail.ConcurrentExectionDisallowed ).Any() )
                            {
                                // A job with that Id is already running and ConcurrentExectionDisallowed is true
                                System.Diagnostics.Debug.WriteLine( RockDateTime.Now.ToString() + $" Scheduler '{scheduler.SchedulerName}' is already executing job Id '{job.Id}' (name: {job.Name})" );
                                return;
                            }
                        }
                    }
                    catch { }

                    // create the quartz job and trigger
                    IJobDetail jobDetail = jobService.BuildQuartzJob( job );

                    var jobTrigger = TriggerBuilder.Create()
                        .WithIdentity( job.Guid.ToString(), job.Name )
                        .StartNow()
                        .Build();

                    // schedule the job
                    sched.ScheduleJob( jobDetail, jobTrigger );

                    // Use the RunNow listener. It inherits from RockJobListener
                    // and the things we are testing are not affected by that. This
                    // allows the jobs to run and finish must faster.
                    var listener = new RunNowRockJobListener( job.Id );
                    sched.ListenerManager.AddJobListener( listener, EverythingMatcher<JobKey>.AllJobs() );

                    // start the scheduler
                    sched.Start();

                    // Wait up to 10 seconds for the job to complete. If the job
                    // hasn't completed yet, the Shutdown call below will wait.
                    await Task.WhenAny( listener.JobCompletedTask, Task.Delay( 10 * 1000 ) );

                    // stop the scheduler when done with job
                    sched.Shutdown( true );
                }
            }
        }

        private int testJobId;

        private Dictionary<string, string> GetJobDataMapDictionary( TestResultType resultType, string expectedExceptionMessage )
        {
            return new Dictionary<string, string> {
                { TestJobAttributeKey.ExecutionResult, resultType.ConvertToInt().ToString() },
                { TestJobAttributeKey.ExecutionMessage, expectedExceptionMessage }
            };
        }

        public ServiceJob GetAddTestJob( Dictionary<string, string> jobDataMapDictionary, JobNotificationStatus jobNotificationStatus = JobNotificationStatus.None, Type jobType = null )
        {
            jobType = jobType ?? typeof( RockJobListenerTestJob );
            ServiceJobService.UpdateAttributesIfNeeded( jobType );

            var testJob = new ServiceJob
            {
                IsSystem = true,
                IsActive = true,
                Name = "Test Job",
                Description = "This job is used for testing RockJobListener",
                Class = jobType.FullName,
                Assembly = jobType.Assembly.FullName,
                CronExpression = "0 0 1 * * ?",
                NotificationStatus = jobNotificationStatus,
                Guid = TestJobGuidString.AsGuid(),
                NotificationEmails = "jobtest@spark.org"
            };

            testJob.LoadAttributes();
            foreach ( var kv in jobDataMapDictionary )
            {
                testJob.SetAttributeValue( kv.Key, kv.Value );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var serviceJobService = new ServiceJobService( rockContext );

                var job = serviceJobService.Get( testJob.Guid );
                if ( job != null )
                {
                    testJobId = job.Id;
                    return job;
                }

                serviceJobService.Add( testJob );
                rockContext.SaveChanges();
                testJob.SaveAttributeValues();
            }

            testJobId = testJob.Id;
            return testJob;
        }

        public void RemoveTestJob()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var serviceJobService = new ServiceJobService( rockContext );
                var testJob = serviceJobService.Get( TestJobGuidString.AsGuid() );
                if ( testJob == null )
                {
                    return;
                }
                serviceJobService.Delete( testJob );
                rockContext.SaveChanges();
            }
        }

        private void StartEmailServer()
        {
            var options = new SmtpServerOptionsBuilder()
                .ServerName( "localhost" )
                .Port( smtpPort )
                .Build();

            var serviceProvider = new SmtpServer.ComponentModel.ServiceProvider();
            serviceProvider.Add( new SampleMessageStore() );

            var smtpServer = new SmtpServer.SmtpServer( options, serviceProvider );
            smtpServer.StartAsync( CancellationToken.None );
        }

        private int GetFirstAvailablePort()
        {
            int port = 25;
            bool isAvailable = false;

            IPGlobalProperties ipGlobalProperties = IPGlobalProperties.GetIPGlobalProperties();
            var tcpConnInfoArray = ipGlobalProperties.GetActiveTcpListeners().ToList();

            while ( !isAvailable )
            {
                isAvailable = !tcpConnInfoArray.Any( t => t.Port == port );
                if ( !isAvailable )
                {
                    port++;
                }
            }

            return port;
        }

        public class SampleMessageStore : MessageStore
        {
            public override Task<SmtpResponse> SaveAsync( ISessionContext context, IMessageTransaction transaction, ReadOnlySequence<byte> buffer, CancellationToken cancellationToken )
            {
                using ( var stream = new MemoryStream() )
                {
                    var position = buffer.GetPosition( 0 );

                    while ( buffer.TryGet( ref position, out var memory ) )
                    {
                        var bytes = memory.ToArray();

                        stream.Write( bytes, 0, bytes.Length );
                    }

                    stream.Position = 0;

                    var message = MimeKit.MimeMessage.Load( stream );

                    actualEmails.Push( message.HtmlBody );
                }

                return Task.FromResult( SmtpResponse.Ok );
            }
        }

        private void UpdateSmtpPortNumber( string smtpPort )
        {
            var smtp = new SMTP();

            if ( string.IsNullOrWhiteSpace( _originalSmtpPort ) )
            {
                _originalSmtpPort = smtp.Port.ToString();
            }

            if ( smtp.Port.ToString() != smtpPort )
            {
                smtp.AttributeValues["Port"].Value = smtpPort;

                smtp.SaveAttributeValues();
            }
        }

        private void UpdateSmtpServerNumber( string smtpServer )
        {
            var smtp = new SMTP();

            if ( string.IsNullOrWhiteSpace( _originalSmtpServer ) )
            {
                _originalSmtpServer = smtp.Server;
            }

            if ( smtp.Server != smtpServer )
            {
                smtp.AttributeValues["Server"].Value = smtpServer;

                smtp.SaveAttributeValues();
            }
        }
    }


}
