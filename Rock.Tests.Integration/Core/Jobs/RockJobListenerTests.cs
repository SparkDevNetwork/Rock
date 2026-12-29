using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Quartz;
using Quartz.Impl;
using Quartz.Impl.Matchers;

using Rock.Communication.Transport;
using Rock.Configuration;
using Rock.Data;
#if NET
using Rock.Enums.Core;
#endif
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

            smtpPort = GetAvailablePort();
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

            var exceptions = GetLoggedExceptions( expectedExceptionMessage );
            Assert.HasCount( 1, exceptions );
            Assert.AreEqual( expectedExceptionMessage, exceptions[0].Message );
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

            var exceptions = GetLoggedExceptions( expectedExceptionMessage );
            Assert.HasCount( 1, exceptions );

            var aggregateException = Assert.IsInstanceOfType<AggregateException>( exceptions[0] );
            Assert.HasCount( 2, aggregateException.InnerExceptions );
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

            var exceptions = GetLoggedExceptions( expectedExceptionMessage );
            Assert.HasCount( 1, exceptions );
            Assert.AreEqual( expectedExceptionMessage, exceptions[0].Message );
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
            var exceptions = GetLoggedExceptions( expectedResultMessage );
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
            var exceptions = GetLoggedExceptions( expectedResultMessage );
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
            var exceptions = GetLoggedExceptions( expectedResultMessage );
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

            Assert.HasCount( 0, GetLoggedExceptions( warningMessage ) );
            Assert.HasCount( 1, GetLoggedExceptions( exceptionMessage ) );
        }

        [TestMethod]
        public async Task RockJobListenerShouldHandleSuccessCorrectly()
        {
            var expectedResultMessage = $"{Guid.NewGuid()} Rock Job Listener Success!";
            var expectedExceptionsCount = CurrentRockAppScope.LoggedExceptions.Count;
            var jobDataMapDictionary = GetJobDataMapDictionary( TestResultType.Success, expectedResultMessage );

            await RunJob( jobDataMapDictionary );

            var actualExceptionsCount = CurrentRockAppScope.LoggedExceptions.Count;

            var actualJob = GetAddTestJob( jobDataMapDictionary );

            Assert.AreEqual( expectedResultMessage, actualJob.LastStatusMessage );
            Assert.AreEqual( "Success", actualJob.LastStatus );

            Assert.AreEqual( expectedExceptionsCount, actualExceptionsCount );
        }

        /// <summary>
        /// Gets the exceptions sent to the Exception Log that have the message,
        /// or have an inner exception with the message.
        /// </summary>
        /// <param name="message">The text to look for.</param>
        /// <returns>The logged exceptions.</returns>
        private static List<Exception> GetLoggedExceptions( string message )
        {
            return CurrentRockAppScope.LoggedExceptions
                .Where( ex => ex.ToString().Contains( message ) )
                .ToList();
        }

        private async Task RunJob( Dictionary<string, string> jobDataMapDictionary, JobNotificationStatus jobNotificationStatus = JobNotificationStatus.None )
        {
            var job = GetAddTestJob( jobDataMapDictionary, jobNotificationStatus );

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
#if NET
                    var sched = await new StdSchedulerFactory( scheduleConfig ).GetScheduler();
#else
                    var sched = new StdSchedulerFactory( scheduleConfig ).GetScheduler();
#endif
                    if ( sched.IsStarted )
                    {
                        // the job is currently running as a RunNow job
                        return;
                    }

                    // Check if another scheduler is running this job
                    try
                    {
#if NET
                        var otherSchedulers = ( await new Quartz.Impl.StdSchedulerFactory().GetAllSchedulers() )
                            .Where( s => s.SchedulerName != runNowSchedulerName );
#else
                        var otherSchedulers = new Quartz.Impl.StdSchedulerFactory().AllSchedulers
                            .Where( s => s.SchedulerName != runNowSchedulerName );
#endif

                        foreach ( var scheduler in otherSchedulers )
                        {
#if NET
                            var executingJobs = await scheduler.GetCurrentlyExecutingJobs();
                            var isAlreadyRunning = executingJobs.Any( j => j.JobDetail.Description == job.Id.ToString() &&
                                j.JobDetail.ConcurrentExecutionDisallowed );
#else
                            var isAlreadyRunning = scheduler.GetCurrentlyExecutingJobs().Where( j => j.JobDetail.Description == job.Id.ToString() &&
                                j.JobDetail.ConcurrentExectionDisallowed ).Any();
#endif
                            if ( isAlreadyRunning )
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
#if NET
                    await sched.ScheduleJob( jobDetail, jobTrigger );
#else
                    sched.ScheduleJob( jobDetail, jobTrigger );
#endif

                    // Use the RunNow listener. It inherits from RockJobListener
                    // and the things we are testing are not affected by that. This
                    // allows the jobs to run and finish must faster.
                    var listener = new RunNowRockJobListener( job.Id );
                    sched.ListenerManager.AddJobListener( listener, EverythingMatcher<JobKey>.AllJobs() );

                    // start the scheduler
#if NET
                    await sched.Start();
#else
                    sched.Start();
#endif

                    // Wait up to 10 seconds for the job to complete. If the job
                    // hasn't completed yet, the Shutdown call below will wait.
                    await Task.WhenAny( listener.JobCompletedTask, Task.Delay( 10 * 1000 ) );

                    // stop the scheduler when done with job
#if NET
                    await sched.Shutdown( true );
#else
                    sched.Shutdown( true );
#endif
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

        public ServiceJob GetAddTestJob( Dictionary<string, string> jobDataMapDictionary, JobNotificationStatus jobNotificationStatus = JobNotificationStatus.None )
        {
            ServiceJobService.UpdateAttributesIfNeeded( typeof( RockJobListenerTestJob ) );

            var testJob = new ServiceJob
            {
                IsSystem = true,
                IsActive = true,
                Name = "Test Job",
                Description = "This job is used for testing RockJobListener",
                Class = typeof( RockJobListenerTestJob ).FullName,
                Assembly = typeof( RockJobListenerTestJob ).Assembly.FullName,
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

        /// <summary>
        /// Gets a port that is not in use. The operating system picks the port so
        /// that test runs at the same time, such as one for each target framework,
        /// don't pick the same one.
        /// </summary>
        /// <returns>The port number.</returns>
        private int GetAvailablePort()
        {
            var listener = new TcpListener( IPAddress.Any, 0 );

            listener.Start();

            try
            {
                return ( ( IPEndPoint ) listener.LocalEndpoint ).Port;
            }
            finally
            {
                listener.Stop();
            }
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
