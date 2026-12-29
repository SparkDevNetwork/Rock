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
#if NETFRAMEWORK
using System.Data.Entity.Core;
using System.Data.Entity.Infrastructure;
#endif
using System.Linq;
using System.Reflection;

#if NET
using Microsoft.EntityFrameworkCore;
#endif
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Jobs;

namespace Rock.Tests.Jobs;

[TestClass]
public class RockJobStatusHelperTests
{
    private const string CommandDefinitionWrapperMessage = "An error occurred while executing the command definition. See the inner exception for details.";
    private const string UpdateEntriesWrapperMessage = "An error occurred while updating the entries. See the inner exception for details.";
    private const string TimeoutMessage = "Execution Timeout Expired. The timeout period elapsed prior to completion of the operation or the server is not responding.";

    #region Entity Framework Wrappers

#if NETFRAMEWORK
    // EF Core does not wrap errors from queries.
    [TestMethod]
    public void GetExceptionDetails_WithEntityCommandExecutionException_ShowsInnerMessageOnly()
    {
        var exception = new EntityCommandExecutionException( CommandDefinitionWrapperMessage, new TimeoutException( TimeoutMessage ) );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 1, details );
        Assert.AreEqual( TimeoutMessage, details[0] );
        Assert.DoesNotContain( "See the inner exception", details[0] );
    }

    [TestMethod]
    public void GetExceptionDetails_WithReflectionWrappedEntityCommandExecutionException_ShowsInnerMessageOnly()
    {
        // This is the shape IndexEntities sees when BulkIndexDocuments hits a SQL timeout.
        var exception = new TargetInvocationException(
            new EntityCommandExecutionException( CommandDefinitionWrapperMessage, new TimeoutException( TimeoutMessage ) ) );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 1, details );
        Assert.AreEqual( TimeoutMessage, details[0] );
    }

    [TestMethod]
    public void GetExceptionDetails_WithDbUpdateExceptionWrappingUpdateException_ShowsInnerMessageOnly()
    {
        var innerMessage = "Cannot insert duplicate key row in object 'dbo.Person' with unique index 'IX_Guid'.";
        var updateException = new UpdateException( UpdateEntriesWrapperMessage, new Exception( innerMessage ) );
        var exception = new DbUpdateException( UpdateEntriesWrapperMessage, updateException );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 1, details );
        Assert.AreEqual( innerMessage, details[0] );
    }

    [TestMethod]
    public void GetExceptionDetails_WithEntityFrameworkWrapperAndNoInnerException_ShowsWrapperMessage()
    {
        var commandException = new EntityCommandExecutionException( CommandDefinitionWrapperMessage );
        var updateException = new DbUpdateException( UpdateEntriesWrapperMessage );

        var commandDetails = RockJobStatusHelper.GetExceptionDetails( commandException );
        var updateDetails = RockJobStatusHelper.GetExceptionDetails( updateException );

        Assert.HasCount( 1, commandDetails );
        Assert.AreEqual( CommandDefinitionWrapperMessage, commandDetails[0] );
        Assert.HasCount( 1, updateDetails );
        Assert.AreEqual( UpdateEntriesWrapperMessage, updateDetails[0] );
    }

    [TestMethod]
    public void GetExceptionDetails_WithJobMessageAboveEntityFrameworkWrapper_KeepsJobMessage()
    {
        var exception = new Exception(
            "Error indexing Content Channel Item.",
            new EntityCommandExecutionException( CommandDefinitionWrapperMessage, new TimeoutException( TimeoutMessage ) ) );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 1, details );
        Assert.AreEqual( $"Error indexing Content Channel Item. {TimeoutMessage}", details[0] );
    }
#else
    [TestMethod]
    public void GetExceptionDetails_WithDbUpdateException_ShowsInnerMessageOnly()
    {
        var innerMessage = "Cannot insert duplicate key row in object 'dbo.Person' with unique index 'IX_Guid'.";
        var exception = new DbUpdateException( UpdateEntriesWrapperMessage, new Exception( innerMessage ) );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 1, details );
        Assert.AreEqual( innerMessage, details[0] );
    }

    [TestMethod]
    public void GetExceptionDetails_WithDbUpdateExceptionAndNoInnerException_ShowsWrapperMessage()
    {
        var details = RockJobStatusHelper.GetExceptionDetails( new DbUpdateException( UpdateEntriesWrapperMessage ) );

        Assert.HasCount( 1, details );
        Assert.AreEqual( UpdateEntriesWrapperMessage, details[0] );
    }

    [TestMethod]
    public void GetExceptionDetails_WithJobMessageAboveDbUpdateException_KeepsJobMessage()
    {
        var exception = new Exception(
            "Error indexing Content Channel Item.",
            new DbUpdateException( UpdateEntriesWrapperMessage, new TimeoutException( TimeoutMessage ) ) );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 1, details );
        Assert.AreEqual( $"Error indexing Content Channel Item. {TimeoutMessage}", details[0] );
    }
#endif

    #endregion Entity Framework Wrappers

    #region Other Wrappers

    [TestMethod]
    public void GetExceptionDetails_WithAggregateException_GivesOneLinePerInnerException()
    {
        var exception = new AggregateException(
            "One or more errors occurred.",
            new Exception( "First failure." ),
            new InvalidOperationException( "Second failure." ) );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 2, details );
        Assert.AreEqual( "First failure.", details[0] );
        Assert.AreEqual( "Second failure.", details[1] );
    }

    [TestMethod]
    public void GetExceptionDetails_WithTargetInvocationException_ShowsInnerMessageOnly()
    {
        var exception = new TargetInvocationException( new InvalidOperationException( "The real failure." ) );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 1, details );
        Assert.AreEqual( "The real failure.", details[0] );
    }

    [TestMethod]
    public void GetExceptionDetails_WithRepeatedInnerMessage_ShowsMessageOnce()
    {
        var exception = new Exception( "Same message.", new Exception( "Same message." ) );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 1, details );
        Assert.AreEqual( "Same message.", details[0] );
    }

    #endregion Other Wrappers

    #region Job Warnings

    [TestMethod]
    public void GetExceptionDetails_WithJobWarningAroundAggregateException_ShowsMessageThenEveryInnerMessage()
    {
        // This is the shape the Rock Cleanup expired saved account task throws.
        var exception = new RockJobWarningException( "1 removed, 2 could not be removed.",
            new AggregateException( new Exception( "First failure." ), new Exception( "Second failure." ) ) );

        var details = RockJobStatusHelper.GetExceptionDetails( exception );

        Assert.HasCount( 3, details );
        Assert.AreEqual( "1 removed, 2 could not be removed.", details[0] );
        Assert.AreEqual( "First failure.", details[1] );
        Assert.AreEqual( "Second failure.", details[2] );
    }

    [TestMethod]
    public void GetLimitedExceptionDetails_WithManyFailuresInJobWarning_KeepsMessageAndLimitsFailures()
    {
        var failures = Enumerable.Range( 1, 15 ).Select( i => new Exception( $"Failure {i}." ) );
        var exception = new RockJobWarningException( "0 removed, 15 could not be removed.", new AggregateException( failures ) );

        var details = RockJobStatusHelper.GetLimitedExceptionDetails( new[] { exception } );

        Assert.HasCount( RockJobStatusHelper.MaximumStatusItemCount + 1, details );
        Assert.AreEqual( "0 removed, 15 could not be removed.", details[0] );
        Assert.AreEqual( "and 6 more", details[RockJobStatusHelper.MaximumStatusItemCount] );
    }

    #endregion Job Warnings
}
