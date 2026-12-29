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
using System.Configuration;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Bus;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Integration.TestFramework.Lava;
using Rock.Tests.Shared.TestFramework;
using Rock.Tests.Shared.Utility;
using Rock.WebStartup;

namespace Rock.Tests.Integration.TestFramework
{
    [TestClass]
    [DeploymentItem( "app.TestSettings.config" )]
    public sealed class IntegrationTestInitializer
    {
        [TestMethod]
        public void ForceDeployment()
        {
            // This method is required to workaround an issue with the MSTest deployment process.
            // It exists to ensure that the DeploymentItem attributes decorating this class are processed,
            // so that the required files are copied to the test deployment directory.
            // For further details, see https://github.com/microsoft/testfx/issues/634.
        }

        /// <summary>
        /// This will run before any tests in this assembly are run.
        /// </summary>
        /// <param name="context">The context.</param>
        [AssemblyInitialize]
        public static async Task AssemblyInitialize( TestContext context )
        {
#if NETFRAMEWORK
            /*
                12/26/26 - CLAUDE

                Rock finds plugin types by scanning the output folder for *.dll
                files. On .NET Framework this test project builds as an .exe, so
                the types it defines have to be registered here. On .NET it still
                builds a .dll, which the scan finds.

                Reason: Let Rock find the types defined in this test project.
            */
            Rock.Reflection.SetAppCodeAssembly( System.Reflection.Assembly.GetExecutingAssembly() );
#endif

            await InitializeTestEnvironment( context );
        }

        /// <summary>
        /// Initialize the basic test environment. This should only perform
        /// the bare minimum required to get the Rock internals up and
        /// running for tests.
        /// </summary>
        /// <param name="context">The test context.</param>
        /// <returns>A task that indicates when the operation has completed.</returns>
        public static async Task InitializeTestEnvironment( TestContext context )
        {
            TestConfigurationHelper.SetDefaultCulture();

            AddTestContextSettingsFromConfigurationFile( context );

            TestHelper.ConfigureRockApp( null );

            DatabaseTestsBase.InitializeContainer( new TestDatabaseContainer() );

            LogHelper.SetTestContext( context );

            LogHelper.Log( $"Initialize Test Environment: started..." );

            // Only the factory is registered here. The engines it builds read the
            // shortcodes defined as LavaShortcode rows, so they cannot be built
            // until a test has a database, and they are built per test.
            LavaIntegrationEngineFactory.RegisterEngineFactory();

            LogHelper.Log( $"Initializing Rock Message Bus..." );
            await RockMessageBus.StartTestMemoryBusAsync();
            LogHelper.Log( $"Initializing Rock Message Bus: completed." );

            /*
                12/2/26 - CLAUDE

                CS-Script registers an AppDomain.AssemblyResolve handler the
                first time a test uses it (the Lava execute command does). From
                then on, every Type.GetType call that misses searches the disk
                for the assembly. Each new test database clears RockCache, and
                rebuilding EntityTypeCache makes hundreds of those calls, so
                every test class after the first execute test spent 20 to 70
                seconds in its first test. Core.Lava.* went from about 18
                minutes to about 5 with resolving turned off, and the execute
                tests still pass because the test process already has every
                assembly they reference loaded.

                Reason: CS-Script's assembly resolver made every later test class start slowly.
            */
#if NETFRAMEWORK
            // Rock does not use CS-Script on .NET Core, where {% execute %} is
            // not built.
            CSScriptLibrary.CSScript.AssemblyResolvingEnabled = false;
#endif

            LogHelper.Log( "Initializing Save Hooks..." );
            RockApplicationStartupHelper.ConfigureEntitySaveHooks();
            LogHelper.Log( "Initializing Save Hooks: completed." );

            LogHelper.Log( $"Initialize Test Environment: completed." );
        }

        public static void AddTestContextSettingsFromConfigurationFile( TestContext context )
        {
            // Copy the application configuration settings to the TestContext.
            foreach ( var key in ConfigurationManager.AppSettings.AllKeys )
            {
                context.Properties[key] = ConfigurationManager.AppSettings[key];
            }
        }
    }
}
