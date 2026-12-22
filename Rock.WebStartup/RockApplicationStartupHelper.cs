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
using System.ComponentModel.DataAnnotations.Schema;
using System.Configuration;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
#if NETFRAMEWORK
using System.Web;
using System.Web.Caching;
using System.Web.Http;
using System.Web.Optimization;
using System.Web.Routing;
#endif

using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Rock.Bus;
using Rock.Communication.Chat;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Configuration;
using Rock.Lava;
using Rock.Logging;
using Rock.Model;
using Rock.Net;
using Rock.Net.Geolocation;
using Rock.Observability;
using Rock.Security;
using Rock.Transactions;
using Rock.Utility;
using Rock.Utility.CaptchaApi;
using Rock.Utility.HtmlSanitization;
using Rock.Utility.Settings;
using Rock.Web;
using Rock.Web.Cache;
using Rock.Web.UI;
using Rock.WebFarm;

namespace Rock.WebStartup
{
    /// <summary>
    /// Helper that manages startup operations that need to run prior to RockWeb startup
    /// </summary>
    public static partial class RockApplicationStartupHelper
    {
        #region Constants

        #endregion Constants

        #region Properties

        /// <summary>
        /// Gets the DateTime that <seealso cref="RunApplicationStartup"/> started
        /// </summary>
        /// <value>
        /// The start date time.
        /// </value>
        [RockObsolete( "16.6" )]
        [Obsolete( "Use RockApp.Current.HostingSettings.ApplicationStartDateTime instead." )]
        public static DateTime StartDateTime
        {
            get
            {
                return RockApp.Current.HostingSettings.ApplicationStartDateTime;
            }
        }

        private static Stopwatch _debugTimingStopwatch = Stopwatch.StartNew();

        #endregion Properties

        /// <summary>
        /// If there are Task.Runs that don't handle their exceptions, this will catch those
        /// so that we can log it.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="UnobservedTaskExceptionEventArgs"/> instance containing the event data.</param>
        private static void TaskScheduler_UnobservedTaskException( object sender, UnobservedTaskExceptionEventArgs e )
        {
            Debug.WriteLine( "Unobserved Task Exception" );
            ExceptionLogService.LogException( new UnobservedTaskException( "Unobserved Task Exception", e.Exception ) );
        }

        /// <summary>
        /// Runs various startup operations that need to run prior to RockWeb startup
        /// </summary>
        internal static void RunApplicationStartup()
        {
            LogStartupMessage( "Application Starting" );

            AppDomain.CurrentDomain.AssemblyResolve += AppDomain_AssemblyResolve;

#if NETFRAMEWORK
            InitializeRockApp();
#endif
            Rock.JsonExtensions.ReferenceEqualityComparer = new Rock.Utility.EntityReferenceEqualityComparer();

            // Indicate to always log to file during initialization.
            ExceptionLogService.AlwaysLogToFile = true;

            InitializeRockOrgTimeZone();

            // Force the hosting settings to initialize so we get a valid
            // application start date time.
            _ = RockApp.Current.HostingSettings.ApplicationStartDateTime;
#pragma warning disable CS0618 // Type or member is obsolete
            RockInstanceConfig.SetApplicationStartedDateTime( RockDateTime.Now );
#pragma warning restore CS0618 // Type or member is obsolete

            // If there are Task.Runs that don't handle their exceptions, this will catch those
            // so that we can log it. Note that this event won't fire until the Task is disposed.
            // In most cases, that'll be when GC is collected. So it won't happen immediately.
            TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;

            LogStartupMessage( "Checking for Database Migrations" );
            var runMigrationFileInfo = new FileInfo( System.IO.Path.Combine( AppDomain.CurrentDomain.BaseDirectory, "App_Data\\Run.Migration" ) );
            var (isNewInstallation, installationDateTime) = IsNewInstallation();

            // If we have an install datetime and this is not a new installation,
            // then we need to set the installation datetime before running
            // migrations. This way they know it is an upgrade.
            if ( installationDateTime.HasValue && !isNewInstallation )
            {
                SetInstallationDateTime( installationDateTime.Value );
            }

            /*
                10/29/26 - CLAUDE

                The SQL migration runner replaces the EF6 DbMigrator.
                HasPendingEFMigrations and MigrateDatabase are obsolete
                and do nothing: on a database built from the baseline
                there is no __MigrationHistory table, and the EF6 migrator
                would then run every EF6 migration.

                Reason: Run Rock.Data.Migrations instead of EF6 migrations.
            */
            bool ranMigrations = RunSqlMigrations();

            // If we have an install datetime and this IS a new installation,
            // then we set the install datetime after running migrations so
            // that the migrations know it is a new install.
            if ( installationDateTime.HasValue && isNewInstallation )
            {
                SetInstallationDateTime( installationDateTime.Value );
            }

            if ( ranMigrations )
            {
                LogStartupMessage( "Database Migrations Were Applied" );
            }

            ShowDebugTimingMessage( "Database Migrations" );

            // Register Entity SaveHooks.
            LogStartupMessage( "Configuring Entity SaveHooks" );
            ConfigureEntitySaveHooks();

            ShowDebugTimingMessage( "Configure Entity SaveHooks" );

            // Now that the migrations have gotten the Schema in sync with our Models,
            // get the RockContext initialized (which can take several seconds).
            // This will help reduce the chances of multiple RockWeb instances causing problems,
            // like creating duplicate attributes, or running the same migration in parallel.
            LogStartupMessage( "Initializing RockContext" );
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                new AttributeService( rockContext ).Get( 0 );
                ShowDebugTimingMessage( "Initialize RockContext" );
            }

            LogStartupMessage( "Initializing Timezone" );
            RockDateTimeHelper.SynchronizeTimeZoneConfiguration( RockDateTime.OrgTimeZoneInfo.Id );
            ShowDebugTimingMessage( $"Initialize Timezone ({RockDateTime.OrgTimeZoneInfo.Id})" );

            ( RockApp.Current.GetDatabaseConfiguration() as DatabaseConfiguration ).IsDatabaseAvailable = true;
#pragma warning disable CS0618 // Type or member is obsolete
            RockInstanceConfig.SetDatabaseIsAvailable( true );
#pragma warning restore CS0618 // Type or member is obsolete

            // Initialize observability after the database.
            LogStartupMessage( "Initializing Observability" );
            ObservabilityHelper.ConfigureObservability( true );
            ShowDebugTimingMessage( "Initialize Observability" );

            // Initialize the logger after the database.
            LogStartupMessage( "Initializing RockLogger" );
            RockLogger.Initialize();
            RockLogger.ReloadConfiguration();
            ShowDebugTimingMessage( "RockLogger" );

            using ( ObservabilityHelper.StartActivity( "Startup: Application Startup Stage 1" ) )
            {
                RunApplicationStartupStage1( runMigrationFileInfo, ranMigrations );
            }
        }

        /// <summary>
        /// Runs the first stage of the application startup that can be traced
        /// by observability. This requires that EF be configured and that
        /// observability also be configured.
        /// </summary>
        /// <param name="runMigrationFileInfo">The FileInfo that represents the 'Run.Migration' file.</param>
        /// <param name="ranMigrations"><c>true</c> if any database migration ran.</param>
        private static void RunApplicationStartupStage1( FileInfo runMigrationFileInfo, bool ranMigrations )
        {
            // Configure the values for RockDateTime.
            // To avoid the overhead of initializing the GlobalAttributesCache prior to LoadCacheObjects(), load these from the database instead.
            LogStartupMessage( "Configuring Date Settings" );
            RockDateTime.FirstDayOfWeek = new AttributeService( RockApp.Current.CreateRockContext() ).GetSystemSettingValue( Rock.SystemKey.SystemSetting.START_DAY_OF_WEEK ).ConvertToEnumOrNull<DayOfWeek>() ?? RockDateTime.DefaultFirstDayOfWeek;

            ShowDebugTimingMessage( "Initialize RockDateTime" );

            if ( runMigrationFileInfo.Exists )
            {
                // fileInfo.Delete() won't do anything if the file doesn't exist (it doesn't throw an exception if it is not there )
                // but do the fileInfo.Exists to make this logic more readable
                runMigrationFileInfo.Delete();
                LogStartupMessage( "Removed Run.Migration File" );
            }

            // Run any plugin migrations
            LogStartupMessage( "Applying Plugin Migrations" );
            bool anyPluginMigrations = MigratePlugins();

            if ( anyPluginMigrations )
            {
                LogStartupMessage( "Plugin Migrations Were Applied" );
            }

            ShowDebugTimingMessage( "Plugin Migrations" );

            // Create the dynamic attribute value views.
            LogStartupMessage( "Creating Queryable Attribute Values" );
            InitializeQueryableAttributeValues();
            ShowDebugTimingMessage( "Queryable Attribute Values" );

            /* 2020-05-20 MDP
               Plugins use Direct SQL to update data,
               or other things could have done data updates.
               So, just in case, clear the cache since anything that is in there could be stale
            */

            LogStartupMessage( "Reloading Cache" );
            RockCache.ClearAllCachedItems( false );

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                LogStartupMessage( "Loading Cache From Database" );
                LoadEarlyCacheObjects( rockContext );

                ShowDebugTimingMessage( "Load Cache Objects" );

                LogStartupMessage( "Updatating Attributes From Web.Config Settings" );
                UpdateAttributesFromRockConfig( rockContext );

                /*
                    11/16/2026 - JPH

                    Encrypt secret attribute values still stored as plain text.
                    This runs on every start and must never stop start-up,
                    since web farm nodes can start at the same time.

                    Reason: Keep integration secrets encrypted at rest.
                */
                try
                {
                    Rock.Utility.SecretAttributeEncryptor.EncryptAll();
                }
                catch ( Exception ex )
                {
                    Rock.Model.ExceptionLogService.LogException( ex );
                }
            }

            if ( ranMigrations || anyPluginMigrations )
            {
                // If any migrations ran (version was likely updated)
                SendVersionUpdateNotifications();
                ShowDebugTimingMessage( "Send Version Update Notifications" );
            }

            // Start the message bus
            LogStartupMessage( "Starting the Message Bus" );
            RockMessageBus.StartAsync().Wait();
            var busTransportName = RockMessageBus.GetTransportName();

            if ( busTransportName.IsNullOrWhiteSpace() )
            {
                ShowDebugTimingMessage( "Message Bus" );
            }
            else
            {
                ShowDebugTimingMessage( $"Message Bus ({busTransportName})" );
            }

            // Start stage 1 of the web farm
            LogStartupMessage( "Starting the Web Farm (Stage 1)" );
            RockWebFarm.StartStage1();
            ShowDebugTimingMessage( "Web Farm (stage 1)" );

            LogStartupMessage( "Registering HTTP Modules" );
            RegisterHttpModules();
            ShowDebugTimingMessage( "Register HTTP Modules" );

            /*
                10/15/2026 - MSE

                Load the AI provider container so its component attributes
                are updated and any plain text secret keys are encrypted.

                Reason: Keep AI provider secret keys encrypted at rest.
            */
            try
            {
                LogStartupMessage( "Loading AI Providers" );
#pragma warning disable CS0618 // Type or member is obsolete
                _ = Rock.AI.Provider.AIProviderContainer.Instance;
#pragma warning restore CS0618 // Type or member is obsolete
                ShowDebugTimingMessage( "Load AI Providers" );
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex, null );
            }

            // Initialize the Lava engine.
            LogStartupMessage( "Initializing Lava Engine" );
            InitializeLava();
            ShowDebugTimingMessage( $"Initialize Lava Engine ({LavaService.CurrentEngineName})" );

            // setup and launch the jobs infrastructure if running under IIS
            if ( RockApp.Current.InitializationSettings.IsRunScheduledJobsEnabled )
            {
                LogStartupMessage( "Initializing Job Scheduler" );
#if REVIEW_NET
                /*
                    11/16/26 - CLAUDE

                    On .NET this returns a Task. Wait for it, like the message
                    bus start above, so the scheduler exists before stage 2
                    starts it and any error surfaces here instead of being lost.

                    Reason: Avoid a race where the scheduler silently never starts.
                */
                ServiceJobService.InitializeJobScheduler().Wait();
#else
                ServiceJobService.InitializeJobScheduler();
#endif
                ShowDebugTimingMessage( "Job Scheduler Initialized" );
            }

            // Start stage 2 of the web farm
            LogStartupMessage( "Starting the Web Farm (Stage 2)" );
            RockWebFarm.StartStage2();
            ShowDebugTimingMessage( "Web Farm (stage 2)" );

            // Start the RockQueue fast-queue processing.
            LogStartupMessage( "Starting the Rock Fast Queue" );
            Rock.Transactions.RockQueue.StartFastQueue();
            ShowDebugTimingMessage( "Rock Fast Queue" );

            // Register all the AI skills into the database.
            LogStartupMessage( "Registering AI Skills" );
            AISkillService.RegisterSkills();
            ShowDebugTimingMessage( "AI Skills" );

            // Start the Automation system.
            LogStartupMessage( "Starting the Automation System" );
            using ( var scope = RockApp.Current.CreateScope() )
            {
                AutomationTriggerCache.CreateAllMonitors( scope.ServiceProvider.GetRequiredService<Core.Automation.AutomationTriggerContainer>() );
                AutomationEventCache.CreateAllExecutors( scope.ServiceProvider.GetRequiredService<Core.Automation.AutomationEventContainer>() );
            }
            ShowDebugTimingMessage( "Automation System" );

            bool anyThemesUpdated = UpdateThemes();
            if ( anyThemesUpdated )
            {
                LogStartupMessage( "Themes are updated" );
            }

            // Update the geolocation database.
            Task.Run( () => IpGeoLookup.Instance.UpdateDatabase() );
        }

#if NETFRAMEWORK
        /// <summary>
        /// Initializes the rock application instance so that it is available
        /// during the lifetime of the application. This provides all
        /// configuration data to the running application.
        /// </summary>
        private static void InitializeRockApp()
        {
            var sc = new ServiceCollection();

            ConfigureServices( sc );

            // If we are running under Visual Studio then turn on scope validation
            // to help catch misconfigurations.
            var serviceOptions = new ServiceProviderOptions
            {
                ValidateOnBuild = System.Web.Hosting.HostingEnvironment.IsDevelopmentEnvironment,
                ValidateScopes = System.Web.Hosting.HostingEnvironment.IsDevelopmentEnvironment
            };

            RockApp.Current = new RockApp( sc.BuildServiceProvider( serviceOptions ) );
        }
#endif

        /// <summary>
        /// Registers the services that Rock and its plugins need. On .NET the
        /// host must also register <see cref="IConnectionStringProvider"/>,
        /// <see cref="IInitializationSettings"/>, <see cref="IHostingSettings"/>
        /// and <see cref="IWebHostEnvironment"/> as singletons, and the editable
        /// <see cref="InitializationSettings"/> as transient.
        /// </summary>
        /// <param name="sc">The collection to add the services to.</param>
        internal static void ConfigureServices( IServiceCollection sc )
        {
            // Register basic hosting services.
#if NETFRAMEWORK
            sc.AddSingleton<IConnectionStringProvider, WebFormsConnectionStringProvider>();
            sc.AddSingleton<IInitializationSettings>( provider => new WebFormsInitializationSettings( provider.GetRequiredService<IConnectionStringProvider>(), true ) );
            sc.AddSingleton<IHostingSettings, HostingSettings>();
#endif
            sc.AddSingleton<IDatabaseConfiguration, DatabaseConfiguration>();
            sc.AddSingleton<IChatProvider, StreamChatProvider>();
            sc.AddSingleton<ICaptchaProvider, CaptchaProofOfWorkProvider>();
            sc.AddSingleton<IHtmlAllowListSanitizer, HtmlAllowListSanitizer>();
            sc.AddSingleton<IRockRequestContextAccessor, RockRequestContextAccessor>();
            sc.AddSingleton<IUserAgentParser, UserAgentParser>();
#if NETFRAMEWORK
            sc.AddSingleton<IWebHostEnvironment>( provider => new Utility.WebHostEnvironment
            {
                WebRootPath = AppDomain.CurrentDomain.BaseDirectory
            } );
#endif

            sc.AddSingleton<Configuration.ConnectedServices.ConnectedServicesProvider>();
            sc.AddSingleton<MetadataHelper>();
            sc.AddSingleton<ObsidianFingerprintManager>();
            sc.AddSingleton<CssProcessor>();
            sc.AddSingleton<ILavaEngineFactory, LavaEngineFactory>();
            sc.AddSingleton<DebugTraceObserver>();

            // Distributed locking primitive. Registered as a singleton; the
            // SQL Server implementation is the default. If the
            // DisableDistributedLocking app setting is true, register the
            // no-op provider instead. This is a break-glass fallback that
            // restores Rock's pre-distributed-locking behavior (every acquire
            // succeeds, no cross-node coordination) and is not intended for
            // normal operation.
            if ( ConfigurationManager.AppSettings["DisableDistributedLocking"].AsBoolean() )
            {
                sc.AddSingleton<Rock.Bus.Locking.IDistributedLockProvider, Rock.Bus.Locking.NoOpDistributedLockProvider>();
            }
            else
            {
                sc.AddSingleton<Rock.Bus.Locking.IDistributedLockProvider, Rock.Bus.Locking.SqlServerDistributedLockProvider>();
            }

            sc.AddScoped<RockContext>();

            sc.AddRockLogging();

#if REVIEW_NETFRAMEWORK
            // Register the class to initialize for InitializationSettings. This
            // is transient so that we always get the current values from the
            // source.
            sc.AddTransient<InitializationSettings, WebFormsInitializationSettings>();
#endif

            // Register Light Containers.
            sc.AddSingleton( typeof( Extension.LightComponentLoader<> ), typeof( Extension.LightComponentLoader<> ) );
            sc.AddScoped<Core.Automation.AutomationTriggerContainer>();
            sc.AddScoped<Core.Automation.AutomationEventContainer>();
            sc.AddScoped<AI.Agent.AgentSkillContainer>();

            sc.AddSingleton<IRockContextFactory, RockContextFactory>();

            foreach ( var configurationType in Rock.Reflection.FindTypes( typeof( Plugin.IConfigureServices ) ) )
            {
                try
                {
                    var configurationInstance = Activator.CreateInstance( configurationType.Value ) as Plugin.IConfigureServices;
                    configurationInstance.ConfigureServices( sc );

                }
                catch ( Exception ex )
                {
                    // We are too early in the startup to use any meaningful
                    // logging. So just write it to the debug console for now.
                    Debug.WriteLine( $"Error configuring services for {configurationType.Value.FullName}: {ex.Message}" );
                }
            }
        }

        /// <summary>
        /// Initializes the Rock organization time zone.
        /// </summary>
        private static void InitializeRockOrgTimeZone()
        {
            string orgTimeZoneSetting = RockApp.Current.InitializationSettings.OrganizationTimeZone;

            if ( string.IsNullOrWhiteSpace( orgTimeZoneSetting ) )
            {
                RockDateTime.Initialize( TimeZoneInfo.Local );
            }
            else
            {
                // if Web.Config has the OrgTimeZone set to the special "Local" (intended for Developer Mode), just use the Local DateTime. However, a production install of Rock will always have a real Time Zone string
                if ( orgTimeZoneSetting.Equals( "Local", StringComparison.OrdinalIgnoreCase ) )
                {
                    RockDateTime.Initialize( TimeZoneInfo.Local );
                }
                else
                {
                    RockDateTime.Initialize( TimeZoneInfo.FindSystemTimeZoneById( orgTimeZoneSetting ) );
                }
            }
        }

        /// <summary>
        /// Registers the HTTP modules.
        /// see http://blog.davidebbo.com/2011/02/register-your-http-modules-at-runtime.html
        /// </summary>
        private static void RegisterHttpModules()
        {
#if REVIEW_NETFRAMEWORK
            var activeHttpModules = Rock.Web.HttpModules.HttpModuleContainer.GetActiveComponents();

            foreach ( var httpModule in activeHttpModules )
            {
                HttpApplication.RegisterModule( httpModule.GetType() );
            }
#endif
        }

        /// <summary>
        /// Loads the cache objects that are most likely required for basic
        /// functionality. The rest of the cache will be hydrated on a
        /// background task.
        /// </summary>
        private static void LoadEarlyCacheObjects( RockContext rockContext )
        {
            // If any individual task fails, just log the exception and keep
            // going. Otherwise Rock will fail to start - which makes it hard
            // to see what the exception was anyway.
            try
            {
                EntityTypeCache.All( rockContext );
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }

            try
            {
                FieldTypeCache.All( rockContext );
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }

            try
            {
                // Force authorizations to be cached
                Rock.Security.Authorization.Get();
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        /// <summary>
        /// Adds/Updates any attributes that were defined in web.config 's rockConfig section
        /// This is usually used for Plugin Components that need to get any changed values from web.config before startup
        /// </summary>
        private static void UpdateAttributesFromRockConfig( RockContext rockContext )
        {
            var rockConfig = RockConfig.Config;
            if ( rockConfig?.AttributeValues == null )
            {
                return;
            }

            if ( rockConfig.AttributeValues.Count > 0 )
            {
                foreach ( AttributeValueConfig attributeValueConfig in rockConfig.AttributeValues )
                {
                    AttributeService attributeService = new AttributeService( rockContext );
                    AttributeValueService attributeValueService = new AttributeValueService( rockContext );
                    var attribute = attributeService.Get(
                        attributeValueConfig.EntityTypeId.AsInteger(),
                        attributeValueConfig.EntityTypeQualifierColumm,
                        attributeValueConfig.EntityTypeQualifierValue,
                        attributeValueConfig.AttributeKey );

                    if ( attribute == null )
                    {
                        attribute = new Rock.Model.Attribute();
                        attribute.FieldTypeId = FieldTypeCache.Get( new Guid( Rock.SystemGuid.FieldType.TEXT ) ).Id;
                        attribute.EntityTypeId = attributeValueConfig.EntityTypeId.AsInteger();
                        attribute.EntityTypeQualifierColumn = attributeValueConfig.EntityTypeQualifierColumm;
                        attribute.EntityTypeQualifierValue = attributeValueConfig.EntityTypeQualifierValue;
                        attribute.Key = attributeValueConfig.AttributeKey;
                        attribute.Name = attributeValueConfig.AttributeKey.SplitCase();
                        attributeService.Add( attribute );
                        rockContext.SaveChanges();
                    }

                    var attributeValue = attributeValueService.GetByAttributeIdAndEntityId( attribute.Id, attributeValueConfig.EntityId.AsInteger() );
                    if ( attributeValue == null && !string.IsNullOrWhiteSpace( attributeValueConfig.Value ) )
                    {
                        attributeValue = new Rock.Model.AttributeValue();
                        attributeValue.AttributeId = attribute.Id;
                        attributeValue.EntityId = attributeValueConfig.EntityId.AsInteger();
                        attributeValueService.Add( attributeValue );
                    }

                    if ( attributeValue.Value != attributeValueConfig.Value )
                    {
                        attributeValue.Value = attributeValueConfig.Value;
                        rockContext.SaveChanges();
                    }
                }
            }
        }

        /// <summary>
        /// Sends a message to Spark with version info, etc
        /// If any exceptions occur, they will be logged and ignored
        /// </summary>
        private static void SendVersionUpdateNotifications()
        {
            try
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    Rock.Utility.SparkLinkHelper.SendToSpark( rockContext );
                }
            }
            catch ( Exception ex )
            {
                // Just catch any exceptions, log it, and keep moving... 
                try
                {
                    var startupException = new RockStartupException( "Error sending version update notifications", ex );
                    LogError( startupException );
                    ExceptionLogService.LogException( startupException, null );
                }
                catch
                {
                    // ignore
                }
            }
        }

        /// <summary>
        /// <para>
        /// Determines whether this startup is for a new installation. This is
        /// done by checking if the RockInstanceId attribute exists and has a
        /// CreatedDateTime. If not then we do some additional checks on when the
        /// Person table was created to determine if this is a new installation.
        /// </para>
        /// <para>
        /// If a DateTime value is returned, it should be used to set the
        /// installation date time for this instance. In this case, if <c>true</c>
        /// is returned, then the CreatedDateTime value should be set after all
        /// the migrations have run. If <c>false</c> is returned, then the value
        /// should be set before the migrations have run.
        /// </para>
        /// </summary>
        /// <returns><c>true</c> if this is a new installation, along with a DateTime value to use for the installation.</returns>
        private static (bool, DateTime?) IsNewInstallation()
        {
            try
            {
                // Check if we already have an install datetime saved in the
                // database. If so, then this is not a new installation.
                var installDateTime = DbService.ExecuteScalar(
                    @"SELECT [CreatedDateTime]
                    FROM [Attribute]
                    WHERE [Key] = 'RockInstanceId' AND [EntityTypeQualifierColumn] = 'SystemSetting'" ) as DateTime?;

                if ( installDateTime.HasValue )
                {
                    return (false, null);
                }

                // No existing value. This means we are either a new installation,
                // or an existing installation that is being started for the
                // first time with this new logic. To determine which, check when
                // the Person table was created compared to the current SQL time.
                installDateTime = DbService.ExecuteScalar(
                    @"SELECT [create_date]
                    FROM [sys].[tables]
                    WHERE [name] = 'Person';" ) as DateTime?;
                var sqlDateTime = DbService.ExecuteScalar( "SELECT GETDATE();" ) as DateTime?;

                // If the Person table was created within the last 2 hours,
                // then assume this is a new installation.
                if ( installDateTime.HasValue && sqlDateTime.HasValue )
                {
                    var timeDifference = sqlDateTime.Value - installDateTime.Value;

                    if ( timeDifference.TotalMinutes <= 120 )
                    {
                        return (true, installDateTime.Value);
                    }
                    else
                    {
                        return (false, installDateTime.Value);
                    }
                }

                // If the Person table has not been created, then this is for
                // sure a new installation.
                return (false, RockDateTime.Now);
            }
            catch
            {
                // If we run into an error, then assume it is a new installation
                // since the error probably indicates that the database is not yet
                // initialized.
                return (true, RockDateTime.Now);
            }
        }

        /*
            10/30/26 - CLAUDE

            The SQL migration runner replaced EF6 migrations, so nothing calls
            this. Its old body would run every EF6 migration against a
            database built from the baseline, which has no __MigrationHistory
            table, so it now reports that nothing is pending.

            Reason: EF6 migrations are no longer run.
        */
        /// <summary>
        /// Previously checked for pending EF6 migrations. Rock's migrations
        /// are now run by the SQL migration runner, so there are never any.
        /// </summary>
        /// <returns>Always <c>false</c>.</returns>
        [RockObsolete( "21.0" )]
        [Obsolete( "Rock's migrations are run by the SQL migration runner. There are never pending EF6 migrations." )]
        public static bool HasPendingEFMigrations()
        {
            return false;
        }

        /// <summary>
        /// Sets the installation date and time for the Rock instance in the system settings database.
        /// </summary>
        /// <remarks>This method updates the 'CreatedDateTime' field for the system setting identified by
        /// 'RockInstanceId'. Use this method to initialize or modify the installation timestamp for the application
        /// instance.</remarks>
        /// <param name="installationDateTime">The date and time to record as the installation timestamp. Represents the value to be stored in the
        /// database.</param>
        private static void SetInstallationDateTime( DateTime installationDateTime )
        {
            DbService.ExecuteCommand( @"UPDATE [Attribute]
                SET [CreatedDateTime] = @Date
                WHERE [Key] = 'RockInstanceId' AND [EntityTypeQualifierColumn] = 'SystemSetting'",
                System.Data.CommandType.Text,
                new Dictionary<string, object>
                {
                    ["@Date"] = installationDateTime
                } );
        }

        /// <summary>
        /// Runs the migrations in <c>Rock.Data.Migrations</c>: the baseline on a
        /// new database, then every migration not yet recorded in <c>[RockMigration]</c>.
        /// A database built by EF6 has its history imported first. What the
        /// runner reports goes to <c>MigrationLog.csv</c>, after the system
        /// information, so a start that finds nothing to do writes nothing there.
        /// </summary>
        /// <returns><c>true</c> if at least one migration ran.</returns>
        private static bool RunSqlMigrations()
        {
            var isSystemInfoLogged = false;

            Action<string> logMigrationMessage = message =>
            {
                if ( !isSystemInfoLogged )
                {
                    isSystemInfoLogged = true;
                    LogMigrationSystemInfo();
                }

                WriteMigrationLog( message );
            };

            try
            {
                var result = SqlMigrationRunner.Run( new SqlMigrationRunnerOptions
                {
                    ConnectionString = RockApp.Current.GetRequiredService<IConnectionStringProvider>().ConnectionString,
                    RockVersion = new Version( Rock.VersionInfo.VersionInfo.GetRockProductVersionNumber() ),
                    Assemblies = new[] { Assembly.Load( "Rock.Data.Migrations" ) },
                    IsDevelopmentEnvironment = IsDevelopmentEnvironment(),
                    Log = logMigrationMessage
                } );

                return result.AppliedMigrationNames.Any();
            }
            catch ( SqlMigrationException ex )
            {
                // Testers send in MigrationLog.csv, so it says why startup stopped.
                logMigrationMessage( $"ERROR: {ex.Message}{( ex.InnerException != null ? $" {ex.InnerException.Message}" : string.Empty )}" );

                // The startup code shows a RockStartupException's message as
                // the reason startup stopped, rather than wrapping it.
                throw new RockStartupException( ex.Message, ex.InnerException );
            }
            catch ( Exception ex )
            {
                logMigrationMessage( $"ERROR: {ex.Message}" );

                throw;
            }
        }

        /// <summary>
        /// Writes the Rock version and the database server's details to
        /// <c>MigrationLog.csv</c>, so a log sent in from a test install shows
        /// what it ran on.
        /// </summary>
        private static void LogMigrationSystemInfo()
        {
            try
            {
                var databaseConfig = RockApp.Current.GetDatabaseConfiguration();

                WriteMigrationLog( $"Rock Version: {VersionInfo.VersionInfo.GetRockProductVersionFullName()} ({VersionInfo.VersionInfo.GetRockProductVersionNumber()})" );

                if ( databaseConfig.Version.IsNotNullOrWhiteSpace() )
                {
                    WriteMigrationLog( $"Database Version: {databaseConfig.Version}" );
                    WriteMigrationLog( $"Database Compatibility Version: {databaseConfig.GetVersionFriendlyName()}" );

                    if ( databaseConfig.Platform == DatabasePlatform.AzureSql )
                    {
                        WriteMigrationLog( $"Azure Service Tier Objective: {databaseConfig.ServiceObjective}" );
                    }

                    WriteMigrationLog( $"Allow Snapshot Isolation: {databaseConfig.IsSnapshotIsolationAllowed.ToYesNo()}" );
                    WriteMigrationLog( $"Is Read Committed Snapshot On: {databaseConfig.IsReadCommittedSnapshotEnabled.ToYesNo()}" );
                }

                WriteMigrationLog( $"Processor Count: {Environment.ProcessorCount}" );
                WriteMigrationLog( $"Working Memory: {Environment.WorkingSet.FormatAsMemorySize()}" );
            }
            catch ( Exception ex )
            {
                // The database may not exist yet (a new development database),
                // so the reason goes to the file rather than the exception log.
                WriteMigrationLog( $"System information is not available: {ex.Message}" );
            }
        }

        /// <summary>
        /// Appends a line to <c>App_Data\Logs\MigrationLog.csv</c> in the format
        /// the EF6 migration logger used.
        /// </summary>
        /// <param name="message">The message.</param>
        private static void WriteMigrationLog( string message )
        {
            if ( IsDevelopmentEnvironment() )
            {
                Debug.WriteLine( message );
            }

            try
            {
                var directory = Path.Combine( AppDomain.CurrentDomain.BaseDirectory, "App_Data", "Logs" );

                if ( !Directory.Exists( directory ) )
                {
                    Directory.CreateDirectory( directory );
                }

                File.AppendAllText( Path.Combine( directory, "MigrationLog.csv" ), $"{RockDateTime.Now:MM/dd/yyyy HH:mm:ss.fff},{message}\r\n" );
            }
            catch
            {
                // Intentionally ignored: the log is diagnostic, and failing to
                // write it must not stop startup.
            }
        }

        /*
            10/30/26 - CLAUDE

            The SQL migration runner replaced EF6 migrations, so nothing calls
            this. Running the EF6 DbMigrator against a database the runner
            maintains would rerun every EF6 migration.

            Reason: EF6 migrations are no longer run.
        */
        /// <summary>
        /// Previously ran pending EF6 migrations. Rock's migrations are now
        /// run by the SQL migration runner, so this does nothing.
        /// </summary>
        /// <param name="hasPendingEFMigrations">Ignored.</param>
        /// <returns>Always <c>false</c>, meaning no migration ran.</returns>
        [RockObsolete( "21.0" )]
        [Obsolete( "Rock's migrations are run by the SQL migration runner at startup. This does nothing." )]
        public static bool MigrateDatabase( bool hasPendingEFMigrations )
        {
            return false;
        }

        /// <summary>
        /// Searches all assemblies for <see cref="IEntitySaveHook"/> subclasses
        /// that need to be registered in the default save hook provider.
        /// </summary>
        internal static void ConfigureEntitySaveHooks()
        {
            var hookProvider = Rock.Data.DbContext.SharedSaveHookProvider;
            var entityHookType = typeof( EntitySaveHook<> );

            var hookTypes = Rock.Reflection.FindTypes( typeof( Rock.Data.IEntitySaveHook ) )
                .Select( a => a.Value )
                .ToList();

            foreach ( var hookType in hookTypes )
            {
                if ( !hookType.IsDescendentOf( entityHookType ) )
                {
                    continue;
                }

                var genericTypes = hookType.GetGenericArgumentsOfBaseType( entityHookType );
                var entityType = genericTypes[0];

                if ( entityType.Assembly == hookType.Assembly )
                {
                    hookProvider.AddHook( entityType, hookType );
                }
            }
        }

        /// <summary>
        /// Migrates the plugins.
        /// </summary>
        /// <returns></returns>
        /// <exception cref="System.Exception">Could not connect to the SQL database! Please check the 'RockContext' connection string in the web.ConnectionString.config file.
        /// or</exception>
        private static bool MigratePlugins()
        {
            bool migrationsWereRun = false;
            var pluginAssemblies = Rock.Reflection.GetPluginAssemblies().ToList();

            // also include the plugins that are in Rock.dll
            pluginAssemblies.Add( typeof( Rock.Plugin.Migration ).Assembly );

            // Iterate each thru each assembly, and run any migrations that it might have
            // If an assembly has a plugin migration that throws an exception, the exception
            // will be logged and stop running any more migrations for that assembly
            foreach ( var pluginMigration in pluginAssemblies )
            {
                try
                {
                    bool ranPluginMigration = RunPluginMigrations( pluginMigration );
                    migrationsWereRun = migrationsWereRun || ranPluginMigration;
                }
                catch ( Exception ex )
                {
                    // Don't throw exceptions caused by plugins, just log them
                    // and keep going so we don't prevent Rock from starting.
                    ExceptionLogService.LogException( ex );
                }
            }

            return migrationsWereRun;
        }


        /// <summary>
        /// Update the themes.
        /// </summary>
        /// <returns></returns>
        private static bool UpdateThemes()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var themeService = new ThemeService( rockContext );

                if ( themeService.UpdateThemes() )
                {
                    rockContext.SaveChanges();

                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Runs the plugin migrations for the specified plugin assembly
        /// </summary>
        /// <param name="pluginAssembly">The plugin assembly.</param>
        /// <returns></returns>
        /// <exception cref="RockStartupException">
        /// The '{assemblyName}' plugin assembly contains duplicate migration numbers ({ migrationNumberAttr.Number}).
        /// or
        /// ##Plugin Migration error occurred in {assemblyMigrations.Key}, {migrationType.Value.Name}##
        /// </exception>
        public static bool RunPluginMigrations( Assembly pluginAssembly )
        {
            if ( pluginAssembly == null )
            {
                return false;
            }

            string pluginAssemblyName = pluginAssembly.GetName().Name;

            // Migrate any plugins from the plugin assembly that have pending migrations
            List<Type> pluginMigrationTypes = Rock.Reflection.SearchAssembly( pluginAssembly, typeof( Rock.Plugin.Migration ) ).Select( a => a.Value ).ToList();

            // If any plugin migrations types were found
            if ( !pluginMigrationTypes.Any() )
            {
                return false;
            }

            bool result = false;

            // Get the current rock version
            var rockVersion = new Version( Rock.VersionInfo.VersionInfo.GetRockProductVersionNumber() );

            // put the migrations to run in a Dictionary so that we can run them in the correct order
            // based on MigrationNumberAttribute
            var migrationTypesByNumber = new Dictionary<int, Type>();

            // Iterate plugin migrations
            foreach ( var migrationType in pluginMigrationTypes )
            {
                // Get the MigrationNumberAttribute for the migration
                var migrationNumberAttr = migrationType.GetCustomAttribute<Rock.Plugin.MigrationNumberAttribute>();
                if ( migrationNumberAttr != null )
                {
                    // If the migration's minimum Rock version is less than or equal to the current rock version, add it to the list
                    var minRockVersion = new Version( migrationNumberAttr.MinimumRockVersion );
                    if ( minRockVersion.CompareTo( rockVersion ) <= 0 )
                    {
                        // Check to make sure no another migration has same number
                        if ( migrationTypesByNumber.ContainsKey( migrationNumberAttr.Number ) )
                        {
                            throw new RockStartupException( $"The '{pluginAssemblyName}' plugin assembly contains duplicate migration numbers ({migrationNumberAttr.Number})." );
                        }

                        migrationTypesByNumber.Add( migrationNumberAttr.Number, migrationType );
                    }
                }
            }

            // Create EF service for plugin migrations
            var rockContext = RockApp.Current.CreateRockContext();
            var pluginMigrationService = new PluginMigrationService( rockContext );

            // Get the versions that have already been installed
            var installedMigrationNumbers = pluginMigrationService.Queryable()
                .Where( m => m.PluginAssemblyName == pluginAssemblyName )
                .Select( a => a.MigrationNumber ).ToArray();

            // narrow it down to migrations that haven't already been installed
            migrationTypesByNumber = migrationTypesByNumber
                .Where( a => !installedMigrationNumbers.Contains( a.Key ) )
                .ToDictionary( k => k.Key, v => v.Value );

            // Iterate each migration in the assembly in MigrationNumber order
            /*
                 4/8/2026 - DH, KH, NA

                 This approach allows Plugin\HotFixes\* data migrations to run in a non-sequential order
                 without skipping any applicable migrations for the current Rock version that have not
                 yet been run.

                 For example, if migration #200 has not yet run on an instance, but #201 was previously
                 executed (due to being included in an earlier hotfix release), the logic ensures that
                 #200 will still execute when encountered.

                 As a result, HotFix migration numbering must remain globally sequential across all
                 branches. The next HotFix number should always be the next highest number available,
                 regardless of the branch where the change is introduced.

                 Reason: Ensure all data migrations execute reliably, even when delivered out of order
                         across versions.
            */
            var migrationTypesToRun = migrationTypesByNumber.OrderBy( a => a.Key ).Select( a => a.Value ).ToList();

            if ( !migrationTypesToRun.Any() )
            {
                return result;
            }

            var configConnectionString = RockApp.Current.InitializationSettings.ConnectionString;

            try
            {
                using ( var sqlConnection = new SqlConnection( configConnectionString ) )
                {
                    try
                    {
                        sqlConnection.Open();
                    }
                    catch ( SqlException ex )
                    {
                        throw new RockStartupException( "Error connecting to the SQL database. Please check the 'RockContext' connection string in the web.ConnectionString.config file.", ex );
                    }

                    // Iterate thru each plugin migration in this assembly, if one fails, will log the exception and stop running migrations for this assembly
                    foreach ( Type migrationType in migrationTypesToRun )
                    {

                        int migrationNumber = migrationType.GetCustomAttribute<Rock.Plugin.MigrationNumberAttribute>().Number;

                        using ( var sqlTxn = sqlConnection.BeginTransaction() )
                        {
                            bool transactionActive = true;
                            try
                            {
                                // Create an instance of the migration and run the up migration
                                var migration = Activator.CreateInstance( migrationType ) as Rock.Plugin.Migration;
                                migration.SqlConnection = sqlConnection;
                                migration.SqlTransaction = sqlTxn;
                                migration.Up();
                                sqlTxn.Commit();
                                transactionActive = false;

                                // Save the plugin migration version so that it is not run again
                                var pluginMigration = new PluginMigration();
                                pluginMigration.PluginAssemblyName = pluginAssemblyName;
                                pluginMigration.MigrationNumber = migrationNumber;
                                pluginMigration.MigrationName = migrationType.Name;
                                pluginMigrationService.Add( pluginMigration );
                                rockContext.SaveChanges();

                                result = true;
                            }
                            catch ( Exception ex )
                            {
                                if ( transactionActive )
                                {
                                    sqlTxn.Rollback();
                                }

                                throw new RockStartupException( $"## {pluginAssemblyName} Plugin Migration error occurred in {migrationNumber}, {migrationType.Name}##", ex );
                            }
                        }
                    }
                }
            }
            catch ( RockStartupException rockStartupException )
            {
                // if a plugin migration got an error, it gets wrapped with a RockStartupException
                // If this occurs, we'll log the migration that occurred,  and stop running migrations for this assembly
                System.Diagnostics.Debug.WriteLine( rockStartupException.Message );
                LogError( rockStartupException );
            }
            catch ( Exception ex )
            {
                // If an exception occurs in an an assembly, log the error, and stop running migrations for this assembly
                var startupException = new RockStartupException( $"Error running migrations from {pluginAssemblyName}" );
                System.Diagnostics.Debug.WriteLine( startupException.Message );
                LogError( ex );
            }

            return result;
        }

        #region Stage 2 Startup

        /// <summary>
        /// Gets a value indicating whether the transaction queue is currently
        /// being drained.
        /// </summary>
        public static bool QueueInUse { get; private set; }

        /// <summary>
        /// The thread themes are being compiled on.
        /// </summary>
        public static Thread CompileThemesThread { get; private set; }

        /// <summary>
        /// The thread block types are being compiled on.
        /// </summary>
        public static Thread BlockTypeCompilationThread { get; private set; }

        // This is used to cancel our CompileThemesThread and BlockTypeCompilationThread if they aren't done when Rock shuts down
        private static CancellationTokenSource _threadCancellationTokenSource = new CancellationTokenSource();

#if NETFRAMEWORK
        // cache callback object
        private static CacheItemRemovedCallback _onCacheRemove = null;
#endif

        /// <summary>
        /// Runs the second stage of the application startup.
        /// </summary>
        /// <param name="appCodeAssembly">The assembly containing the application code from WebForms.</param>
        public static void RunApplicationStartupStage2( Assembly appCodeAssembly )
        {
            using ( ObservabilityHelper.StartActivity( "Startup: Application Startup Stage 2" ) )
            {
                ApplicationStartupStage2( appCodeAssembly );
            }
        }

        /// <summary>
        /// The second stage of the application startup.
        /// </summary>
        /// <param name="appCodeAssembly">The assembly containing the application code from WebForms.</param>
        private static void ApplicationStartupStage2( Assembly appCodeAssembly )
        {
            ShowDebugTimingMessage( $"Application Start: (App PID: {Rock.WebFarm.RockWebFarm.ProcessId}-{AppDomain.CurrentDomain.Id})" );

            Rock.Bus.RockMessageBus.IsRockStarted = false;
            QueueInUse = false;

            /* 2020-05-20 MDP
                * Prior to Application_Start, Rock.WebStartup has an AssemblyInitializer class that runs as a PreApplicationStartMethod.
                *
                * This will call RockApplicationStartupHelper which will take care of the following
                *   -- EF Migrations
                *   -- Rock Plugin Migrations (except for ones that are in App_Code)
                *   -- Sending Version update notifications to Spark
                *   -- Pre-loading EntityTypeCache, FieldTypeCache, and AttributeCache
                *   -- Loading any attributes defined in web.config
                *   -- Registering HttpModules
                *   -- Initializing Lava
                *   -- Starting the Job Scheduler (if configured to run)
             */

            /* 2020-05-20 MDP
             * The remaining items need to be run here in Application_Start since they depend on things that don't happen until now
             * like Routes, plugin stuff in App_Code
             */

            try
            {
#if NETFRAMEWORK
                // AssemblyInitializer will catch any exception that it gets and sets AssemblyInitializerException.
                // Doing this lets us do any error handling (now that RockWeb has started)
                if ( AssemblyInitializer.AssemblyInitializerException != null )
                {
                    throw AssemblyInitializer.AssemblyInitializerException;
                }
#endif

                // register the App_Code assembly in the Rock.Reflection helper so that Reflection methods can search for types in it
                Rock.Reflection.SetAppCodeAssembly( appCodeAssembly );

                // Probably won't be any, but run any migrations that might be
                // the additional assemblies. Any Any that are dll's get run in RunApplicationStartup())
                RunPluginMigrations( appCodeAssembly );

#if NETFRAMEWORK
                // Register Routes
                RouteTable.Routes.Clear();
                Rock.Web.RockRouteHandler.RegisterRoutes();

                // Configure Rock Rest API
                GlobalConfiguration.Configure( Rock.Rest.WebApiConfig.Register );

                // set the encryption protocols that are permissible for external SSL connections
                System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls | System.Net.SecurityProtocolType.Tls11 | System.Net.SecurityProtocolType.Tls12;
#endif

                ShowDebugTimingMessage( "Register Routes" );

                /*
                    11/16/26 - CLAUDE

                    The IISCallBack cache item is the 60 second timer that drains
                    the transaction queue on WebForms. It depends on HttpRuntime.Cache,
                    which does not exist on .NET Core. A .NET Core host must run
                    its own timer that calls DrainTransactionQueue() instead.
                    Keep-alive is an IIS idle timeout workaround and has no
                    Core equivalent.

                    Reason: HttpRuntime.Cache is WebForms only.
                */
#if NETFRAMEWORK
                // add call back to keep IIS process awake at night and to provide a timer for the queued transactions
                AddCallBack();
#endif

                // register any EntityTypes or FieldTypes that are discovered in Rock or any plugins (including ones in ~/App_Code)
                EntityTypeService.RegisterEntityTypes();
                FieldTypeService.RegisterFieldTypes();

#if NETFRAMEWORK
                BundleConfig.RegisterBundles( BundleTable.Bundles );

                SqlServerTypes.Utilities.LoadNativeAssemblies( RockApp.Current.MapPath( "~" ) );
#endif

                ShowDebugTimingMessage( "Register Types" );

                LogStartupMessage( $"Application Started Successfully (App PID: {Rock.WebFarm.RockWebFarm.ProcessId}-{AppDomain.CurrentDomain.Id})" );
                if ( IsDevelopmentEnvironment() )
                {
                    Debug.WriteLine( string.Format( "[{0,5:#} ms] Total Startup Time", ( RockDateTime.Now - RockApp.Current.HostingSettings.ApplicationStartDateTime ).TotalMilliseconds ) );
                }

                ExceptionLogService.AlwaysLogToFile = false;

                Task.Run( () => WarmupCache() );

                // Perform any Rock startups
                RunStartups();

                if ( RockApp.Current?.InitializationSettings.IsRunScheduledJobsEnabled == true )
                {
                    LogStartupMessage( "Starting Job Scheduler" );
                    Debug.WriteLine( "Starting Job Scheduler" );
                    ServiceJobService.StartQuartzScheduler();
                    Debug.WriteLine( "Job Scheduler Started" );
                    LogStartupMessage( "Job Scheduler Started" );
                }
            }
            catch ( Exception ex )
            {
                if ( IsDevelopmentEnvironment() )
                {
                    System.Diagnostics.Debug.WriteLine( string.Format( "##Startup Exception##: {0}\n{1}", ex.Message, ex.StackTrace ) );
                }

                SetError66();
                var startupException = new RockStartupException( "Error occurred during application startup", ex );
                LogError( startupException );
                throw startupException;
            }

            StartBlockTypeCompilationThread();

            StartWorkflowActionUpdateAttributesThread();

            StartCompileThemesThread();

            StartEnsureChromeEngineThread();

            Rock.Bus.RockMessageBus.IsRockStarted = true;

            // Enable enforcement if it has been requested in the security settings.
            DbContext.EnableStringValidation = new SecuritySettingsService().SecuritySettings.EnableServerModelValidation;
        }

        /// <summary>
        /// Warms the cache up by loading various cache types into memory that
        /// are most likely required for normal operation. This ensures that if
        /// Rock starts up without a request coming in that many things will
        /// be in cache already before the first request comes in.
        /// </summary>
        private static void WarmupCache()
        {
            Activity.Current = null;

            using ( var activity = ObservabilityHelper.StartActivity( "Startup: Warmup Cache" ) )
            {
                var sw = Stopwatch.StartNew();

                // These have probably already been loaded, but make sure they are still hot.
                EntityTypeCache.All();
                FieldTypeCache.All();

                // Load additional cache items that are most likely going to be required for
                // normal operation.
                AttributeCache.All();
                GroupTypeCache.All();
                BlockTypeCache.All();
                BlockCache.All();
                DefinedTypeCache.All();
                DefinedValueCache.All();
                CategoryCache.All();

                sw.Stop();

                ShowDebugTimingMessage( "Warmup Cache", sw.Elapsed.TotalMilliseconds );
            }
        }

        /// <summary>
        /// Starts the compile themes thread.
        /// </summary>
        private static void StartCompileThemesThread()
        {
            // compile less files
            CompileThemesThread = new Thread( () =>
            {
                /* Set to background thread so that this thread doesn't prevent Rock from shutting down. */
                Thread.CurrentThread.IsBackground = true;

                // Compile the next-generation themes.
                var stopwatchCompileTheme = Stopwatch.StartNew();
#pragma warning disable CS0618 // Type or member is obsolete
                var compileMessages = ThemeService.CompileAll( _threadCancellationTokenSource.Token );
#pragma warning restore CS0618 // Type or member is obsolete
                stopwatchCompileTheme.Stop();

                if ( IsDevelopmentEnvironment() )
                {
                    Debug.WriteLine( string.Format( "[{0,5:#} ms] Themes Compiled", stopwatchCompileTheme.Elapsed.TotalMilliseconds ) );

                    if ( compileMessages.Any() )
                    {
                        Debug.WriteLine( "ThemeService.CompileAll messages:" );
                        compileMessages.ForEach( m => Debug.WriteLine( $"> {m}" ) );
                    }
                }

                // Start compiling the legacy themes.
                var stopwatchCompileLess = Stopwatch.StartNew();

                string messages = string.Empty;
                bool onlyCompileIfNeeded = true;

                // Pass in a CancellationToken so we can stop compiling if Rock shuts down before it is done
                RockTheme.CompileAll( onlyCompileIfNeeded, out messages, _threadCancellationTokenSource.Token );
                if ( IsDevelopmentEnvironment() )
                {
                    if ( messages.IsNullOrWhiteSpace() )
                    {
                        if ( stopwatchCompileLess.Elapsed.TotalSeconds < 1 )
                        {
                            System.Diagnostics.Debug.WriteLine( string.Format( "[{0,5:#} ms] Less Files Compiled", stopwatchCompileLess.Elapsed.TotalMilliseconds ) );
                        }
                        else
                        {
                            System.Diagnostics.Debug.WriteLine( string.Format( "[{0,5:#} seconds] Less Files Compiled", +stopwatchCompileLess.Elapsed.TotalSeconds ) );
                        }
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine( "RockTheme.CompileAll messages: " + messages );
                    }
                }
            } );

            CompileThemesThread.Start();
        }

        private static void StartEnsureChromeEngineThread()
        {
            new Thread( () =>
            {
                /* Set to background thread so that this thread doesn't prevent Rock from shutting down. */
                Thread.CurrentThread.IsBackground = true;

                try
                {
                    Rock.Pdf.PdfGenerator.EnsureChromeEngineInstalled();
                }
                catch ( Exception ex )
                {
                    LogError( ex );
                }
            } ).Start();
        }

        /// <summary>
        /// Starts the workflow action update attributes thread.
        /// </summary>
        private static void StartWorkflowActionUpdateAttributesThread()
        {
            // Update attributes for new workflow actions, instead of doing them on demand
            // Not sure why we did this but this is the commit c23a4021d2ce7be96a30bae8c431c113f942f26f
            new Thread( () =>
            {
                /* Set to background thread so that this thread doesn't prevent Rock from shutting down. */
                Thread.CurrentThread.IsBackground = true;

                Rock.Workflow.ActionContainer.Instance.UpdateAttributes();
            } ).Start();
        }

        /// <summary>
        /// Starts the block type compilation thread.
        /// </summary>
        private static void StartBlockTypeCompilationThread()
        {
            BlockTypeCompilationThread = new Thread( () =>
            {
                Activity.Current = null;

                using ( ObservabilityHelper.StartActivity( "Startup: Block Type Compilation" ) )
                {
                    // This is used to cancel our BlockTypeCompilationThread if it isn't done when Rock shuts down
                    _threadCancellationTokenSource = new CancellationTokenSource();
                    // Set to background thread so that this thread doesn't prevent Rock from shutting down.
                    Thread.CurrentThread.IsBackground = true;

                    // Set priority to Below Normal. This was originally set to Lowest so that RockPage.VerifyBlockTypeInstanceProperties() gets priority.
                    Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;

                    Stopwatch stopwatchCompileBlockTypes = Stopwatch.StartNew();

                    // get a list of all block types that are used by blocks
                    var allUsedBlockTypeIds = new BlockTypeService( RockApp.Current.CreateRockContext() ).Queryable()
                        .Where( a => a.Blocks.Any() )
                        .OrderBy( a => a.Category )
                        .Select( a => a.Id ).ToArray();

                    // Pass in a CancellationToken so we can stop compiling if Rock shuts down before it is done
                    BlockTypeService.VerifyBlockTypeInstanceProperties( allUsedBlockTypeIds, _threadCancellationTokenSource.Token );

                    BlockTypeService.RegisterBlockTypes( RockApp.Current.MapPath( "~" ), false );

                    UpdateCompilerAttributesOnBlockTypes();

                    Debug.WriteLine( string.Format( "[{0,5:#} seconds] Block Types Compiled", stopwatchCompileBlockTypes.Elapsed.TotalSeconds ) );
                }
            } );

            BlockTypeCompilationThread.Start();
        }

        /// <summary>
        /// Updates the block types with values from C# attributes when they
        /// are available. This gives us peformance benefits to store them on
        /// the block type and also solves issues if the block type C# type is
        /// not available for some reason.
        /// </summary>
        private static void UpdateCompilerAttributesOnBlockTypes()
        {
            var blockTypesWithCompiledType = BlockTypeCache.All()
               .Select( bt => new
               {
                   BlockType = bt,
                   CompiledType = bt.GetCompiledType(),
               } );

            foreach ( var blockTypeWithCompiledType in blockTypesWithCompiledType )
            {
                var type = blockTypeWithCompiledType.CompiledType;
                var siteTypes = BlockTypeService.GetSiteTypeFlagsForType( type );

                var defaultRole = blockTypeWithCompiledType.BlockType.DefaultRole;

                if ( type != null )
                {
                    defaultRole = BlockTypeService.GetDefaultRoleForType( type );
                }

                if ( blockTypeWithCompiledType.BlockType.SiteTypeFlags != siteTypes || blockTypeWithCompiledType.BlockType.DefaultRole != defaultRole )
                {
                    using ( var rockContext = RockApp.Current.CreateRockContext() )
                    {
                        var blockTypeService = new BlockTypeService( rockContext );
                        var blockType = blockTypeService.Queryable()
                            .Where( bt => bt.Id == blockTypeWithCompiledType.BlockType.Id )
                            .FirstOrDefault();
                        if ( blockType == null )
                        {
                            continue;
                        }
                        blockType.SiteTypeFlags = siteTypes;
                        blockType.DefaultRole = defaultRole;
                        rockContext.SaveChanges();
                    }
                }
            }
        }

        /// <summary>
        /// Run any custom startup methods
        /// </summary>
        public static void RunStartups()
        {
            try
            {
                var startups = new Dictionary<int, List<IRockStartup>>();
                foreach ( var startupType in Rock.Reflection.FindTypes( typeof( IRockStartup ) ).Select( a => a.Value ).ToList() )
                {
                    var startup = Activator.CreateInstance( startupType ) as IRockStartup;
                    startups.TryAdd( startup.StartupOrder, new List<IRockStartup>() );
                    startups[startup.StartupOrder].Add( startup );
                }

                foreach ( var startupList in startups.OrderBy( s => s.Key ).Select( s => s.Value ) )
                {
                    foreach ( var startup in startupList )
                    {
                        startup.OnStartup();
                    }
                }
            }
            catch ( Exception ex )
            {
                ExceptionLogService.LogException( ex, null );
            }
        }

        /// <summary>
        /// Sets flag for serious error
        /// </summary>
        private static void SetError66()
        {
#if REVIEW_NETFRAMEWORK
            /*
                11/25/2026 - MSE

                Level 66 makes the error page show exception details to everyone.
                Only use it for startup failures, when no one can sign in to view
                the details. Other errors leave it unset so only active administrators
                see the details (see Rock.Web.ErrorDetailsAccess).

                Reason: Exception details must not be shown to everyone.
            */
            HttpContext context = HttpContext.Current;
            if ( context != null )
            {
                if ( context.Session != null )
                {
                    context.Session["RockExceptionOrder"] = "66";
                }
                else
                {
                    context.Cache["RockExceptionOrder"] = "66";
                }
            }
#endif
        }

#if NETFRAMEWORK
        /// <summary>
        /// Adds the call back that is used to Drain the Transaction Queue every 60 seconds
        /// and do KeepAlive (if Configured)
        /// </summary>
        public static void AddCallBack()
        {
            if ( HttpRuntime.Cache["IISCallBack"] == null )
            {
                _onCacheRemove = new CacheItemRemovedCallback( CacheItemRemoved );
                HttpRuntime.Cache.Insert(
                    "IISCallBack",
                    60,
                    null,
                    RockDateTime.SystemDateTime.AddSeconds( 60 ),
                    Cache.NoSlidingExpiration,
                    CacheItemPriority.NotRemovable,
                    _onCacheRemove );
            }
        }
#endif

        #endregion

        #region App Shutdown

        /// <summary>
        /// Shuts down Rock application services and prepares the application domain for restart.
        /// </summary>
        /// <remarks>Shuts down the job scheduler when configured to run in the IIS context, stops the
        /// message bus and web farm, cancels background compilation, drains the transaction queue, marks online users
        /// offline, and requests the keep-alive URL to restart Rock after an application domain shutdown.</remarks>
        public static void RunApplicationShutdown()
        {
            // Close out jobs infrastructure if running under IIS
            if ( RockApp.Current?.InitializationSettings.IsRunScheduledJobsEnabled == true )
            {
                ServiceJobService.ShutdownQuartzScheduler();
            }

            // Log the reason that the application end was fired
#if NETFRAMEWORK
            var shutdownReason = System.Web.Hosting.HostingEnvironment.ShutdownReason;
#else
            var shutdownReason = "None";
#endif

            // Stop the bus and farm
            RockMessageBus.IsRockStarted = false;
            RockWebFarm.Shutdown( shutdownReason );

            // Tell our CompileThemesThread and BlockTypeCompilationThread to cancel if they aren't done when Rock shuts down
            _threadCancellationTokenSource?.Cancel();

            // Send debug info to debug window
            Debug.WriteLine( $"shutdownReason: {shutdownReason}" );

            var shutdownMessage = $"Application Ended: {shutdownReason} (App PID: {RockWebFarm.ProcessId}-{AppDomain.CurrentDomain.Id})";
            ShowDebugTimingMessage( shutdownMessage );
            LogShutdownMessage( shutdownMessage );

            // Process the transaction queue
            DrainTransactionQueue();

#if NETFRAMEWORK
            // Auto-restart appdomain restarts (triggered by web.config changes, new dlls in the bin folder, etc.)
            // These types of restarts don't cause the worker process to restart, but they do cause ASP.NET to unload
            // the current AppDomain and start up a new one. This will launch a web request which will auto-start Rock
            // in these cases.
            // https://weblog.west-wind.com/posts/2013/oct/02/use-iis-application-initialization-for-keeping-aspnet-apps-alive
            var client = new WebClient();
            client.DownloadString( GetKeepAliveUrl() );
#endif
        }

        #endregion

        #region Keep Alive

#if NETFRAMEWORK
        /// <summary>
        /// Called every 60 seconds to Drain Transaction Queue and Keep Alive (if configured)
        /// </summary>
        /// <param name="k">The k.</param>
        /// <param name="v">The v.</param>
        /// <param name="r">The r.</param>
        public static void CacheItemRemoved( string k, object v, CacheItemRemovedReason r )
        {
            try
            {
                if ( r == CacheItemRemovedReason.Expired )
                {
                    // Process the transaction queue on another thread
                    Task.Run( () => DrainTransactionQueue() );

                    // add cache item again
                    AddCallBack();

                    bool enableKeepAlive = Rock.Web.SystemSettings.GetValue( Rock.SystemKey.SystemSetting.ENABLE_KEEP_ALIVE ).AsBoolean();
                    if ( enableKeepAlive )
                    {
                        DoKeepAlive();
                    }
                }
                else
                {
                    if ( r != CacheItemRemovedReason.Removed )
                    {
                        throw new Exception( string.Format( "The IISCallBack cache object was removed without expiring.  Removed Reason: {0}", r.ConvertToString() ) );
                    }
                }
            }
            catch ( Exception ex )
            {
                LogError( ex );
            }
        }

        /// <summary>
        /// Does the keep alive. Do this if Rock.SystemKey.SystemSetting.ENABLE_KEEP_ALIVE is enabled.
        /// </summary>
        private static void DoKeepAlive()
        {
            /* 04-07-2022 MDP

            We call DoKeepAlive to help prevent IIS from falling asleep, but if IIS AppPool's Idle Time-out
            is set to 0, this is not needed. The the Rock Solid Internal Hosting guide recommends that the
            Idle Time-Out is set to 0, so we have DoKeepAlive disabled by default. If needed,
            Rock.SystemKey.SystemSetting.ENABLE_KEEP_ALIVE can be enabled in Rock's System Settings. 

            */

            var keepAliveUrl = GetKeepAliveUrl();

            // call a page on the site to keep IIS alive
            if ( !string.IsNullOrWhiteSpace( keepAliveUrl ) )
            {
                try
                {
                    WebRequest request = WebRequest.Create( keepAliveUrl );
                    WebResponse response = request.GetResponse();
                }
                catch ( Exception ex )
                {
                    LogError( new Exception( "Error doing KeepAlive request.", ex ) );
                }
            }
        }

        /// <summary>
        /// Gets the keep alive URL.
        /// </summary>
        /// <returns></returns>
        private static string GetKeepAliveUrl()
        {
            var keepAliveUrl = GlobalAttributesCache.Value( "KeepAliveUrl" );
            if ( string.IsNullOrWhiteSpace( keepAliveUrl ) )
            {
                keepAliveUrl = GlobalAttributesCache.Value( "InternalApplicationRoot" ) ?? string.Empty;
                keepAliveUrl = keepAliveUrl.EnsureTrailingForwardslash() + "KeepAlive.aspx";
            }

            return keepAliveUrl;
        }
#endif

        /// <summary>
        /// Drains the transaction queue.
        /// </summary>
        public static void DrainTransactionQueue()
        {
            // process the transaction queue
            if ( !QueueInUse )
            {
                QueueInUse = true;

                /*
                 * 2026-04-27 - DSH
                 * 
                 * Do not use a finally block here to turn QueueInUse back off.
                 * There is a rare case with try/catch/finally where an exception
                 * thrown inside a catch block can cause the finally block to not
                 * execute under specific conditions, such as no exception handler
                 * further upstream to catch the exception. This can lead to the
                 * QueueInUse flag being left in the true state, which would prevent
                 * the transaction queue from being processed until the application
                 * is restarted.
                 */
                try
                {
                    RockQueue.Drain( ( ex ) => WriteErrorToRockLog( ex, "Rock.Transactions", null ) );
                    QueueInUse = false;
                }
                catch ( Exception ex )
                {
                    QueueInUse = false;
                    WriteErrorToRockLog( ex, "Rock.Transactions", "An error occurred while draining the transaction queue." );
                }
            }
        }

        #endregion

        #region Queryable Attribute Values

        /// <summary>
        /// Initialize all the custom SQL views that handle the queryable
        /// attribute values for SQL based joins.
        /// </summary>
        /// <remarks>
        /// At this stage, the RockContext is initialized but standard framework
        /// methods that generate EF queries may or may not work so be careful.
        /// </remarks>
        internal static void InitializeQueryableAttributeValues()
        {
            // Find all core entity types and then all plugin entity types.
            var types = Reflection.SearchAssembly( typeof( IEntity ).Assembly, typeof( IEntity ) )
                .Union( Reflection.FindTypes( typeof( IRockEntity ) ) )
                .Select( t => t.Value )
                .Where( t => !t.IsAbstract
                    && t.GetCustomAttribute<NotMappedAttribute>() == null
                    && t.GetCustomAttribute<HasQueryableAttributesAttribute>() != null )
                .ToList();

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entityTypeService = new EntityTypeService( rockContext );
                var knownViews = new List<string>();

                // Execute query to get all existing views and their definitions.
                var existingViews = rockContext.Database.SqlQuery<SqlViewDefinition>( @"
SELECT
    [o].[name] AS [Name],
    [m].[definition] AS [Definition]
FROM [sys].[sql_modules] AS [m]
INNER JOIN [sys].[objects] AS [o] ON [o].[object_id] = [m].[object_id]
WHERE [o].[name] LIKE 'AttributeValue_%' AND [o].[type] = 'V'
" ).ToList();

                // Don't use the cache since it might not be safe yet.
                var entityTypeIds = entityTypeService.Queryable()
                    .Where( et => et.IsEntity )
                    .Select( et => new
                    {
                        et.Id,
                        et.Name
                    } )
                    .ToList()
                    .ToDictionary( et => et.Name, et => et.Id );

                // Check each type we found by way of reflection.
                foreach ( var type in types )
                {
                    var hasQueryableAttributesAttribute = type
                        .GetCustomAttribute<HasQueryableAttributesAttribute>();

                    var entityTableName = type.GetCustomAttribute<TableAttribute>()?.Name;

                    // If the entity is not attributed with HasQueryableAttributesAttribute or
                    // has not specified a table name, then we can't set up the view.
                    if ( hasQueryableAttributesAttribute == null || entityTableName.IsNullOrWhiteSpace() )
                    {
                        continue;
                    }

                    // Try to get from our custom cache, otherwise create a new one.
                    if ( !entityTypeIds.TryGetValue( type.FullName, out var entityTypeId ) )
                    {
                        entityTypeId = new EntityTypeService( rockContext ).Get( type, true, null ).Id;
                    }

                    try
                    {
                        var viewName = CreateOrUpdateAttributeValueView( rockContext, type, entityTypeId, entityTableName, existingViews );

                        knownViews.Add( viewName );
                    }
                    catch ( Exception ex )
                    {
                        ExceptionLogService.LogException( new Exception( $"Failed to initialize attribute value view for '{type.FullName}'.", ex ) );
                    }
                }

                // Drop any old views we no longer need.
                var oldViewNames = existingViews
                    .Select( v => v.Name )
                    .Where( v => !knownViews.Contains( v ) )
                    .ToList();

                foreach ( var viewName in oldViewNames )
                {
                    try
                    {
                        rockContext.Database.ExecuteSqlCommand( $"DROP VIEW [{viewName}]" );
                    }
                    catch ( Exception ex )
                    {
                        ExceptionLogService.LogException( new Exception( $"Failed to drop attribute value view '{viewName}'.", ex ) );
                    }
                }
            }
        }

        /// <remarks>
        /// At this stage, the RockContext is initialized but standard framework
        /// methods that generate EF queries may or may not work so be careful.
        /// </remarks>
        /// <param name="rockContext">The context to use when accessing the database.</param>
        /// <param name="type">The CLR type for the model we are generating the SQL View for.</param>
        /// <param name="entityTypeId">The identifier of the <see cref="EntityType"/> representing <paramref name="type"/>. This will be used to filter attributes.</param>
        /// <param name="entityTableName">The name of the table that stores the data rows for <paramref name="type"/>.</param>
        /// <param name="viewDefinitions">The SQL views that are already defined in the database.</param>
        private static string CreateOrUpdateAttributeValueView( RockContext rockContext, Type type, int entityTypeId, string entityTableName, List<SqlViewDefinition> viewDefinitions )
        {
            var viewName = $"AttributeValue_{entityTableName}";

            var existingDefinition = viewDefinitions.Where( v => v.Name == viewName )
                .Select( v => v.Definition )
                .FirstOrDefault();

            var query = GenerateQueryForAttributeValueView( type, entityTypeId, entityTableName, rockContext );

            var sql = $@"CREATE VIEW [dbo].[{viewName}]
AS
{query}";

            // We only need to create the view if it doesn't exist or doesn't match.
            if ( existingDefinition == null )
            {
                // View doesn't exist.
                rockContext.Database.ExecuteSqlCommand( sql );
            }
            else if ( existingDefinition != sql )
            {
                // View exists but doesn't match definition.
                rockContext.Database.ExecuteSqlCommand( $"DROP VIEW [dbo].[{viewName}]" );
                rockContext.Database.ExecuteSqlCommand( sql );
            }

            return viewName;
        }

        /// <summary>
        /// Generates the SQL query that will be used to gather all the attribute
        /// value data for the <paramref name="type"/>.
        /// </summary>
        /// <param name="type">The CLR type for the model we are generating the SQL View for.</param>
        /// <param name="entityTypeId">The identifier of the <see cref="EntityType"/> representing <paramref name="type"/>. This will be used to filter attributes.</param>
        /// <param name="entityTableName">The name of the table that stores the data rows for <paramref name="type"/>.</param>
        /// <param name="rockContext">The context that will be used to load additional data from the database.</param>
        /// <returns>The SQL query to retrieve all the attribute values.</returns>
        private static string GenerateQueryForAttributeValueView( Type type, int entityTypeId, string entityTableName, RockContext rockContext )
        {
            if ( type == typeof( EventItem ) )
            {
                return GenerateQueryForEventItemAttributeValueView( entityTypeId, rockContext );
            }

            var qualifierChecks = string.Empty;
            var additionalJoins = string.Empty;

            // Find all properties that have been decorated as valid for use
            // with attribute qualification. We can't use cache yet because
            // it might not be ready for use.
            var qualifierColumns = type.GetProperties()
                .Where( p => p.GetCustomAttribute<EnableAttributeQualificationAttribute>() != null
                    && p.DeclaringType == type )
                .Select( p => p.Name )
                .ToList();

            var typeQualificationAttribute = type.GetCustomAttribute<EnableAttributeQualificationAttribute>();

            if ( typeQualificationAttribute != null )
            {
                qualifierColumns = qualifierColumns.Union( typeQualificationAttribute.PropertyNames ).ToList();
            }

            // If we found any then construct an additional where clause to be
            // used to limit to those qualifications.
            if ( qualifierColumns.Any() )
            {
                var checks = qualifierColumns
                    .Select( c => $"([A].[EntityTypeQualifierColumn] = '{c}' AND [A].[EntityTypeQualifierValue] = [E].[{c}])" )
                    .JoinStrings( "\n        OR " );

                qualifierChecks = $"\n        OR {checks}";
            }

            if ( type == typeof( Group ) || type == typeof( GroupMember ) )
            {
                additionalJoins = "\nLEFT OUTER JOIN [GroupTypeInheritance] AS [GTI] ON [GTI].[Id] = [E].[GroupTypeId]";
                qualifierChecks += "\n        OR ([A].[EntityTypeQualifierColumn] = 'GroupTypeId' AND [A].[EntityTypeQualifierValue] = [GTI].[InheritedGroupTypeId])";
            }
            else if ( type == typeof( GroupType ) )
            {
                additionalJoins = "\nLEFT OUTER JOIN [GroupTypeInheritance] AS [GTI] ON [GTI].[Id] = [E].[Id]";
                qualifierChecks += "\n        OR ([A].[EntityTypeQualifierColumn] = 'Id' AND [A].[EntityTypeQualifierValue] = [GTI].[InheritedGroupTypeId])";
            }

            return $@"SELECT
    CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[Id] ELSE CAST([A].[Id] + 10000000000 AS BIGINT) END AS [Id],
    [E].[Id] AS [EntityId],
    [A].[Id] AS [AttributeId],
    [A].[Key],
    [A].[Name],
    [A].[IsPublic],
    [A].[IsGridColumn],
    CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[Value] ELSE ISNULL([A].[DefaultValue], '') END AS [Value],
    CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedTextValue] ELSE [A].[DefaultPersistedTextValue] END AS [PersistedTextValue],
    CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedHtmlValue] ELSE [A].[DefaultPersistedHtmlValue] END AS [PersistedHtmlValue],
    CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedCondensedTextValue] ELSE [A].[DefaultPersistedCondensedTextValue] END AS [PersistedCondensedTextValue],
    CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedCondensedHtmlValue] ELSE [A].[DefaultPersistedCondensedHtmlValue] END AS [PersistedCondensedHtmlValue],
    CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[IsPersistedValueDirty] ELSE [A].[IsDefaultPersistedValueDirty] END AS [IsPersistedValueDirty],
    CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[ValueChecksum] ELSE [A].[DefaultValueChecksum] END AS [ValueChecksum]
FROM [{entityTableName}] AS [E]
CROSS JOIN [Attribute] AS [A]
LEFT OUTER JOIN [AttributeValue] AS [AV] ON [AV].[AttributeId] = [A].[Id] AND [AV].[EntityId] = [E].[Id]{additionalJoins}
WHERE [A].[EntityTypeId] = {entityTypeId}
    AND [A].[IsActive] = 1
    AND (
        (ISNULL([A].[EntityTypeQualifierColumn], '') = '' AND ISNULL([A].[EntityTypeQualifierValue], '') = ''){qualifierChecks}
    )
";
        }

        /// <summary>
        /// Generates the SQL query that will be used to gather all the attribute
        /// value data for <see cref="EventItem"/>. This is a special query
        /// because the attributes are pulled from <see cref="EventCalendarItem"/>.
        /// So we have to run some special logic to pull all the attributes and
        /// values and then make sure we don't have any duplicates.
        /// </summary>
        /// <param name="entityTypeId">The identifier of the <see cref="EntityType"/> that represents <see cref="EventItem"/>. This will be used to filter attributes.</param>
        /// <param name="rockContext">The context that will be used to load additional data from the database.</param>
        /// <returns>The SQL query to retrieve all the attribute values.</returns>
        private static string GenerateQueryForEventItemAttributeValueView( int entityTypeId, RockContext rockContext )
        {
            var eventCalendarItemEntityTypeId = new EntityTypeService( rockContext ).Get( typeof( EventCalendarItem ), true, null ).Id;

            return $@"SELECT
    [PQ].*
FROM
(
    SELECT
        [UQ].*,
        ROW_NUMBER() OVER (PARTITION BY [UQ].[EntityId], [UQ].[Key] ORDER BY [UQ].[AttributeId]) AS [row_number]
    FROM
    (
        SELECT
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[Id] ELSE CAST([A].[Id] + 10000000000 AS BIGINT) END AS [Id],
            [E].[Id] AS [EntityId],
            [A].[Id] AS [AttributeId],
            [A].[Key],
            [A].[Name],
            [A].[IsPublic],
            [A].[IsGridColumn],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[Value] ELSE ISNULL([A].[DefaultValue], '') END AS [Value],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedTextValue] ELSE [A].[DefaultPersistedTextValue] END AS [PersistedTextValue],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedHtmlValue] ELSE [A].[DefaultPersistedHtmlValue] END AS [PersistedHtmlValue],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedCondensedTextValue] ELSE [A].[DefaultPersistedCondensedTextValue] END AS [PersistedCondensedTextValue],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedCondensedHtmlValue] ELSE [A].[DefaultPersistedCondensedHtmlValue] END AS [PersistedCondensedHtmlValue],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[IsPersistedValueDirty] ELSE [A].[IsDefaultPersistedValueDirty] END AS [IsPersistedValueDirty],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[ValueChecksum] ELSE [A].[DefaultValueChecksum] END AS [ValueChecksum]
        FROM [EventItem] AS [E]
        CROSS JOIN [Attribute] AS [A]
        LEFT OUTER JOIN [AttributeValue] AS [AV] ON [AV].[AttributeId] = [A].[Id] AND [AV].[EntityId] = [E].[Id]
        WHERE [A].[EntityTypeId] = {entityTypeId}
            AND [A].[IsActive] = 1
            AND (
                (ISNULL([A].[EntityTypeQualifierColumn], '') = '' AND ISNULL([A].[EntityTypeQualifierValue], '') = '')
            )
        UNION
        SELECT
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[Id] ELSE CAST([A].[Id] + 10000000000 AS BIGINT) END AS [Id],
            [E].[Id] AS [EntityId],
            [A].[Id] AS [AttributeId],
            [A].[Key],
            [A].[Name],
            [A].[IsPublic],
            [A].[IsGridColumn],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[Value] ELSE ISNULL([A].[DefaultValue], '') END AS [Value],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedTextValue] ELSE [A].[DefaultPersistedTextValue] END AS [PersistedTextValue],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedHtmlValue] ELSE [A].[DefaultPersistedHtmlValue] END AS [PersistedHtmlValue],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedCondensedTextValue] ELSE [A].[DefaultPersistedCondensedTextValue] END AS [PersistedCondensedTextValue],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[PersistedCondensedHtmlValue] ELSE [A].[DefaultPersistedCondensedHtmlValue] END AS [PersistedCondensedHtmlValue],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[IsPersistedValueDirty] ELSE [A].[IsDefaultPersistedValueDirty] END AS [IsPersistedValueDirty],
            CASE WHEN ISNULL([AV].[Value], '') != '' THEN [AV].[ValueChecksum] ELSE [A].[DefaultValueChecksum] END AS [ValueChecksum]
        FROM [EventItem] AS [E]
        INNER JOIN [EventCalendarItem] AS [ECI] ON [ECI].[EventItemId] = [E].[Id]
        CROSS JOIN [Attribute] AS [A]
        LEFT OUTER JOIN [AttributeValue] AS [AV] ON [AV].[AttributeId] = [A].[Id] AND [AV].[EntityId] = [ECI].[Id]
        WHERE [A].[EntityTypeId] = {eventCalendarItemEntityTypeId}
            AND [A].[IsActive] = 1
            AND (
                (ISNULL([A].[EntityTypeQualifierColumn], '') = '' AND ISNULL([A].[EntityTypeQualifierValue], '') = '')
                OR ([A].[EntityTypeQualifierColumn] = 'EventCalendarId' AND [A].[EntityTypeQualifierValue] = [ECI].[EventCalendarId])
            )
    ) AS [UQ]
) AS [PQ]
WHERE [PQ].[row_number] = 1
";
        }

        /// <summary>
        /// Contains the name and original SQL used to create a view.
        /// </summary>
        private class SqlViewDefinition
        {
            /// <summary>
            /// Gets or sets the name of the view.
            /// </summary>
            public string Name { get; set; }

            /// <summary>
            /// Gets or sets the original SQL used to create the view.
            /// </summary>
            public string Definition { get; set; }
        }

        #endregion

        #region Lava

        /// <summary>
        /// Initializes the Lava Service.
        /// </summary>
        private static void InitializeLava()
        {
            InitializeLavaEngines();

            InitializeGlobalLavaEngineInstance();
        }

        private static void InitializeLavaEngines()
        {
            // Register the Fluid Engine factory.
            LavaService.RegisterEngine( ( engineServiceType, options ) =>
            {
                return RockApp.Current.GetRequiredService<ILavaEngineFactory>().CreateEngine( options as LavaEngineConfigurationOptions );
            } );
        }

        private static LavaEngineConfigurationOptions GetDefaultEngineConfiguration()
        {
            var defaultEnabledLavaCommands = GlobalAttributesCache.Value( "DefaultEnabledLavaCommands" ).SplitDelimitedValues( "," ).ToList();

            var engineOptions = new LavaEngineConfigurationOptions
            {
                FileSystem = new WebsiteLavaFileSystem(),
                HostService = new WebsiteLavaHost(),
                CacheService = new WebsiteLavaTemplateCacheService(),
                DefaultEnabledCommands = defaultEnabledLavaCommands,
                InitializeDynamicShortcodes = true
            };

            return engineOptions;
        }

        /// <summary>
        /// Initialize the global Lava Engine instance.
        /// </summary>
        private static void InitializeGlobalLavaEngineInstance()
        {
            // Initialize the Lava engine.
            var options = GetDefaultEngineConfiguration();

            LavaService.SetCurrentEngine( typeof( ILavaEngine ), options );

            // Subscribe to exception notifications from the Lava Engine.
            var engine = LavaService.GetCurrentEngine();

            engine.ExceptionEncountered += Engine_ExceptionEncountered;
        }

        private static void Engine_ExceptionEncountered( object sender, LavaEngineExceptionEventArgs e )
        {
#if REVIEW_NETFRAMEWORK
            ExceptionLogService.LogException( e.Exception, System.Web.HttpContext.Current );
#else
            ExceptionLogService.LogException( e.Exception );
#endif
        }

        #endregion

        #region Logging

        /// <summary>
        /// Logs the error to database (or filesystem if database isn't available)
        /// </summary>
        /// <param name="ex">The ex.</param>
        private static void LogError( Exception ex )
        {
            ExceptionLogService.LogException( ex, null );
        }

        /// <summary>
        /// Logs the shutdown message to App_Data\Logs
        /// </summary>
        /// <param name="message">The message.</param>
        public static void LogShutdownMessage( string message )
        {
            LogMessage( message );
        }

        /// <summary>
        /// Shows the debug timing message if running in a development environment
        /// </summary>
        /// <param name="message">The message.</param>
        public static void ShowDebugTimingMessage( string message )
        {
            _debugTimingStopwatch.Stop();
            ShowDebugTimingMessage( message, _debugTimingStopwatch.Elapsed.TotalMilliseconds );
            _debugTimingStopwatch.Restart();
        }

        /// <summary>
        /// Shows the debug timing message if running in a development environment
        /// </summary>
        /// <param name="message">The message describing the operation.</param>
        /// <param name="duration">The duration of the operation in milliseconds.</param>
        public static void ShowDebugTimingMessage( string message, double duration )
        {
            if ( IsDevelopmentEnvironment() )
            {
                Debug.WriteLine( $"[{duration,5:#0} ms] {message}" );
            }
        }

        /// <summary>
        /// Determines if Rock is running in a development environment.
        /// </summary>
        /// <returns><c>true</c> if this is a development environment; otherwise <c>false</c>.</returns>
        private static bool IsDevelopmentEnvironment()
        {
            /*
                12/22/26 - CLAUDE

                The startup error handler calls this, and RockApp.Current is
                null when creating the RockApp is what failed. This must not
                throw, or the original startup error would never be logged.

                Reason: Keep the original startup error from being hidden.
            */
#if REVIEW_NETFRAMEWORK
            return System.Web.Hosting.HostingEnvironment.IsDevelopmentEnvironment;
#else
            return RockApp.Current?.HostingSettings.IsDevelopmentEnvironment == true;
#endif
        }

        /// <summary>
        /// Logs the startup message to App_Data\Logs
        /// </summary>
        /// <param name="message">The message.</param>
        public static void LogStartupMessage( string message )
        {
            LogMessage( message );
        }

        /// <summary>
        /// Logs the message to App_Data\Logs
        /// </summary>
        /// <param name="message">The message.</param>
        private static void LogMessage( string message )
        {
            try
            {
                string directory = AppDomain.CurrentDomain.BaseDirectory;
                directory = Path.Combine( directory, "App_Data", "Logs" );

                if ( !Directory.Exists( directory ) )
                {
                    Directory.CreateDirectory( directory );
                }

                string filePath = Path.Combine( directory, "RockApplication.csv" );
                string when = RockDateTime.Now.ToString();

                File.AppendAllText( filePath, $"{when},{message}\r\n" );
            }
            catch
            {
                // ignore
            }
        }

        /// <summary>
        /// A handler for Rock Logging exception messages via Rock Logger.
        /// If a message is provided, it will log that message otherwise
        /// it will log the exception message.
        /// </summary>
        /// <param name="ex">The exception to log.</param>
        /// <param name="loggerCategory">The category of the logger.</param>
        /// <param name="message">The message to log.</param>
        private static void WriteErrorToRockLog( Exception ex, string loggerCategory, string message )
        {
            if ( string.IsNullOrWhiteSpace( loggerCategory ) )
            {
                loggerCategory = "RockWeb.Global";
            }

            var logger = RockLogger.LoggerFactory.CreateLogger( loggerCategory );

            if ( !string.IsNullOrWhiteSpace( message ) )
            {
                logger.LogError( ex, message );
            }
            else
            {
                logger.LogError( ex.Message );
            }
        }

        #endregion

        /// <summary>
        /// Handles the AssemblyResolve event of the AppDomain.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="args">The <see cref="ResolveEventArgs"/> instance containing the event data.</param>
        /// <returns>The <see cref="Assembly"/> to use or <c>null</c> if not found.</returns>
        private static Assembly AppDomain_AssemblyResolve( object sender, ResolveEventArgs args )
        {
            // args.Name contains the fully qualified assembly name, including
            // culture and public key information. Extract just the assembly name.
            var assemblyName = args.Name.Split( ',' )[0];

            if ( assemblyName.IsNotNullOrWhiteSpace() )
            {
                var assemblyFile = Path.Combine( AppDomain.CurrentDomain.BaseDirectory, "Bin", $"{assemblyName}.dll" );

                // If the assembly file exists, load it.
                if ( File.Exists( assemblyFile ) )
                {
                    try
                    {
                        return Assembly.LoadFrom( assemblyFile );
                    }
                    catch
                    {
                        return null;
                    }
                }
            }

            return null;
        }
    }
}
