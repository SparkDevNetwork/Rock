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

using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Utilities.CoreAdministrationSkill;
using Rock.Tests.Shared.TestFramework;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

/// <summary>
/// Tests of the helper that reads the instructions of a job class.
/// </summary>
[TestClass]
public class ServiceJobTypeHelperTests
{
    [TestMethod]
    public void GetAgentInstructions_WithInstructions_ReturnsThem()
    {
        var logger = new CapturingLogger();

        Assert.AreEqual( DescribedTestJob.Instructions, ServiceJobTypeHelper.GetAgentInstructions( typeof( DescribedTestJob ), logger ) );
        Assert.IsEmpty( logger.Exceptions );
    }

    [TestMethod]
    public void GetAgentInstructions_WithNoInstructions_ReturnsNullAndLogsNothing()
    {
        var logger = new CapturingLogger();

        Assert.IsNull( ServiceJobTypeHelper.GetAgentInstructions( typeof( UndescribedTestJob ), logger ) );
        Assert.IsEmpty( logger.Exceptions );
    }

    [TestMethod]
    [DataRow( typeof( ThrowingConstructorTestJob ) )]
    [DataRow( typeof( ThrowingInstructionsTestJob ) )]
    [DataRow( typeof( NoDefaultConstructorTestJob ) )]
    public void GetAgentInstructions_WithFaultyJob_ReturnsNullAndLogsTheException( Type jobType )
    {
        var logger = new CapturingLogger();

        Assert.IsNull( ServiceJobTypeHelper.GetAgentInstructions( jobType, logger ) );
        Assert.HasCount( 1, logger.Exceptions );
    }

    [TestMethod]
    public void GetAgentInstructions_WithClassThatIsNotARockJob_ReturnsNull()
    {
        // This is what a plugin job from before Rock v15 looks like to the helper.
        var logger = new CapturingLogger();

        Assert.IsNull( ServiceJobTypeHelper.GetAgentInstructions( typeof( object ), logger ) );
        Assert.IsNull( ServiceJobTypeHelper.GetAgentInstructions( null, logger ) );
        Assert.IsEmpty( logger.Exceptions );
    }

    [TestMethod]
    public void GetJobType_ReturnsOnlyInstalledJobTypes()
    {
        using var scope = TestHelper.CreateScopedRockApp();

        Assert.AreEqual( typeof( DescribedTestJob ), ServiceJobTypeHelper.GetJobType( typeof( DescribedTestJob ).FullName ) );
        Assert.AreEqual( typeof( Rock.Jobs.RockCleanup ), ServiceJobTypeHelper.GetJobType( " rock.jobs.rockcleanup " ) );
        Assert.IsNull( ServiceJobTypeHelper.GetJobType( typeof( TestJobBase ).FullName ) );
        Assert.IsNull( ServiceJobTypeHelper.GetJobType( typeof( DescribedTestJob ).AssemblyQualifiedName ) );
        Assert.IsNull( ServiceJobTypeHelper.GetJobType( "System.String" ) );
        Assert.IsNull( ServiceJobTypeHelper.GetJobType( null ) );
    }

    /// <summary>
    /// A logger that keeps the exceptions it gets.
    /// </summary>
    private sealed class CapturingLogger : ILogger
    {
        /// <summary>
        /// The exceptions that were logged.
        /// </summary>
        public List<Exception> Exceptions { get; } = new List<Exception>();

        /// <inheritdoc/>
        public IDisposable BeginScope<TState>( TState state )
        {
            return null;
        }

        /// <inheritdoc/>
        public bool IsEnabled( LogLevel logLevel )
        {
            return true;
        }

        /// <inheritdoc/>
        public void Log<TState>( LogLevel logLevel, EventId eventId, TState state, Exception exception, Func<TState, Exception, string> formatter )
        {
            if ( exception != null )
            {
                Exceptions.Add( exception );
            }
        }
    }
}
