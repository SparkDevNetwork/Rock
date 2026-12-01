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
using System.Text;

using Microsoft.Extensions.Logging;

using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Observability;
using Rock.Web.Cache;

namespace Rock.Jobs
{
    /// <summary>
    /// 
    /// </summary>
    [DisplayName( "Update Personalization Data" )]
    [Description( "Job that updates Personalization Data." )]

    [IntegerField(
        "Command Timeout",
        Key = AttributeKey.CommandTimeoutSeconds,
        Description = "Maximum amount of time (in seconds) to wait for the sql operations to complete. Leave blank to use the default for this job (180).",
        IsRequired = false,
        DefaultIntegerValue = 60 * 3,
        Order = 1 )]

    public class UpdatePersonalizationData : RockJob
    {
        /// <summary>
        /// Keys to use for Attributes
        /// </summary>
        private static class AttributeKey
        {
            public const string CommandTimeoutSeconds = "CommandTimeoutSeconds";
        }

        /// <summary> 
        /// Empty constructor for job initialization
        /// <para>
        /// Jobs require a public empty constructor so that the
        /// scheduler can instantiate the class whenever it needs.
        /// </para>
        /// </summary>
        public UpdatePersonalizationData()
        {
        }

        /// <inheritdoc cref="RockJob.Execute()"/>
        public override void Execute()
        {
            var segmentList = PersonalizationSegmentCache.GetActiveSegments();

            if ( !segmentList.Any() )
            {
                this.UpdateLastStatusMessage( "No Personalization Segments configured." );
                return;
            }

            var resultsBuilder = new StringBuilder();
            var exceptions = new List<Exception>();
            int commandTimeoutSeconds = this.GetAttributeValue( AttributeKey.CommandTimeoutSeconds ).AsIntegerOrNull() ?? 180;

            foreach ( var segment in segmentList.OrderBy( s => s.Name ) )
            {
                this.UpdateLastStatusMessage( $"{segment.Name.EncodeHtml()}: Updating..." );

                using ( var activity = ObservabilityHelper.StartActivity( $"Segment: {segment.Name}" ) )
                {
                    using ( var rockContext = new RockContext() )
                    {
                        rockContext.Database.CommandTimeout = commandTimeoutSeconds;

                        /*
                            12/01/2026 - MSE

                            An exception here can carry record names (for example the
                            name of the segment's filter data view). Left unhandled, the
                            job listener puts its message into the job status as is, and
                            the job status is shown as HTML. Catch it, show an encoded
                            message, keep the raw exception for the exception log and
                            the Rock logs, and go on with the other segments.

                            Reason: Keep record names in the job status as text.
                        */
                        try
                        {
                            var segmentUpdateResults = new PersonalizationSegmentService( rockContext ).UpdatePersonAliasPersonalizationDataForSegment( segment );
                            if ( segmentUpdateResults.CountAddedSegment == 0 && segmentUpdateResults.CountRemovedFromSegment == 0 )
                            {
                                resultsBuilder.AppendLine( $"{segment.Name.EncodeHtml()} - No changes." );
                            }
                            else
                            {
                                resultsBuilder.AppendLine( $"{segment.Name.EncodeHtml()} - {segmentUpdateResults.CountAddedSegment} added and {segmentUpdateResults.CountRemovedFromSegment} removed." );
                            }
                        }
                        catch ( Exception ex )
                        {
                            var errorMessage = $"An error occurred while updating personalization segment '{segment.Name}' (ID: {segment.Id}). Error: {ex.Message}";
                            var segmentException = new Exception( errorMessage, ex );
                            exceptions.Add( segmentException );
                            ExceptionLogService.LogException( segmentException, null );
                            Logger.LogError( ex, errorMessage );
                            resultsBuilder.AppendLine( $"{segment.Name.EncodeHtml()} (ID: {segment.Id}) - Error: {ex.Message.EncodeHtml()}" );
                        }
                    }
                }
            }

            try
            {
                using ( var cleanupRockContext = new RockContext() )
                {
                    cleanupRockContext.Database.CommandTimeout = commandTimeoutSeconds;
                    var cleanedUpCount = new PersonalizationSegmentService( cleanupRockContext ).CleanupPersonAliasPersonalizationDataForSegmentsThatDontExist();
                    if ( cleanedUpCount > 0 )
                    {
                        resultsBuilder.AppendLine( $"Cleaned up {cleanedUpCount}" );
                    }
                }
            }
            catch ( Exception ex )
            {
                resultsBuilder.AppendLine( $"Cleanup Error: {ex.Message.EncodeHtml()}" );
                exceptions.Add( new Exception( $"An error occurred during cleanup: {ex.Message}", ex ) );
            }

            this.UpdateLastStatusMessage( resultsBuilder.ToString() );

            if ( exceptions.Any() )
            {
                var exceptionList = new AggregateException( "One or more exceptions occurred in Update Personalization Data.", exceptions );
                throw new RockJobWarningException( "Update Personalization Data completed with warnings", exceptionList );
            }
        }
    }
}
