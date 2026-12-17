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
using System.Data.Entity.Core;
using System.Data.Entity.Infrastructure;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Rock.Jobs;

/// <summary>
/// Helps jobs build the warning details they put in their status message.
/// </summary>
/// <remarks>
/// A job that completes with warnings throws a <see cref="RockJobWarningException"/>,
/// and <see cref="RockJobListener"/> does not write that exception to the Exception Log.
/// So the job must put its warning details in <see cref="RockJob.Result"/>. These
/// methods keep that text short and consistent across jobs.
/// </remarks>
internal static class RockJobStatusHelper
{
    /// <summary>
    /// The most items to show in a status message list before the rest are
    /// summarized as "and N more".
    /// </summary>
    internal const int MaximumStatusItemCount = 10;

    /// <summary>
    /// Gets the first <see cref="MaximumStatusItemCount"/> items. When there are more
    /// items, a final "and N more" item is added. Empty items are skipped.
    /// </summary>
    /// <param name="items">The items to limit.</param>
    /// <returns>The limited list of items.</returns>
    internal static List<string> GetLimitedItems( IEnumerable<string> items )
    {
        var itemList = items?
            .Where( i => i.IsNotNullOrWhiteSpace() )
            .ToList() ?? new List<string>();

        var limitedItems = itemList.Take( MaximumStatusItemCount ).ToList();
        var remainingCount = itemList.Count - limitedItems.Count;

        if ( remainingCount > 0 )
        {
            limitedItems.Add( $"and {remainingCount:N0} more" );
        }

        return limitedItems;
    }

    /// <summary>
    /// Gets one line of text for each exception, limited by <see cref="GetLimitedItems(IEnumerable{string})"/>.
    /// An <see cref="AggregateException"/> gives one line for each of its inner exceptions.
    /// </summary>
    /// <param name="exceptions">The exceptions to describe.</param>
    /// <returns>The limited list of exception details. The text is not HTML encoded.</returns>
    internal static List<string> GetLimitedExceptionDetails( IEnumerable<Exception> exceptions )
    {
        var details = exceptions?
            .SelectMany( e => GetExceptionDetails( e ) )
            ?? Enumerable.Empty<string>();

        return GetLimitedItems( details );
    }

    /// <summary>
    /// Gets one line of text for the exception. An <see cref="AggregateException"/>
    /// gives one line for each of its inner exceptions. A <see cref="RockJobWarningException"/>
    /// around an <see cref="AggregateException"/> gives its own message first, and then
    /// one line for each of those inner exceptions.
    /// </summary>
    /// <param name="exception">The exception to describe.</param>
    /// <returns>The exception details. The text is not HTML encoded.</returns>
    internal static List<string> GetExceptionDetails( Exception exception )
    {
        if ( exception == null )
        {
            return new List<string>();
        }

        if ( exception is AggregateException aggregateException )
        {
            return aggregateException.Flatten()
                .InnerExceptions
                .Select( e => GetExceptionDetail( e ) )
                .ToList();
        }

        // InnerException of an AggregateException is only its first inner exception, so
        // list them all here. Otherwise every failure after the first would be lost.
        if ( exception is RockJobWarningException && exception.InnerException is AggregateException warningDetails )
        {
            var details = GetExceptionDetails( warningDetails );
            details.Insert( 0, exception.Message );

            return details;
        }

        return new List<string> { GetExceptionDetail( exception ) };
    }

    /// <summary>
    /// Gets one line of text that joins the message of the exception and the
    /// messages of its inner exceptions. Wrapper messages that add no detail,
    /// and repeated messages, are skipped.
    /// </summary>
    /// <param name="exception">The exception to describe.</param>
    /// <returns>The exception detail.</returns>
    private static string GetExceptionDetail( Exception exception )
    {
        var messages = new List<string>();
        var currentException = exception;

        while ( currentException != null )
        {
            var isWrapperException = IsWrapperException( currentException );
            // Keep each exception on one line of the status message.
            var message = Regex.Replace( currentException.Message ?? string.Empty, @"\s*[\r\n]+\s*", " " ).Trim();

            if ( !isWrapperException && message.IsNotNullOrWhiteSpace() && !messages.Contains( message ) )
            {
                messages.Add( message );
            }

            currentException = currentException.InnerException;
        }

        return string.Join( " ", messages );
    }

    /// <summary>
    /// Determines whether the exception only wraps another exception, so its own
    /// message adds no detail to the status message.
    /// </summary>
    /// <param name="exception">The exception to check.</param>
    /// <returns><c>true</c> if the message of the exception should be skipped; otherwise <c>false</c>.</returns>
    private static bool IsWrapperException( Exception exception )
    {
        if ( exception is AggregateException || exception is TargetInvocationException )
        {
            return true;
        }

        /*
            12/14/26 - CLAUDE

            Entity Framework wraps database errors in exceptions whose message only says
            "See the inner exception for details." In a status line that text hid the real
            cause, such as a SQL timeout. So the message of these wrappers is skipped and
            the inner messages show instead. A wrapper with no inner exception keeps its
            message, so the line is never empty.

            Reason: Show the real database error in the job status, not the EF wrapper text.
        */
#if REVIEW_NET
        // EF Core only wraps errors from saves, not errors from queries.
        var isEntityFrameworkWrapper = exception is DbUpdateException;
#else
        var isEntityFrameworkWrapper = exception is EntityCommandExecutionException
            || exception is DbUpdateException
            || exception is UpdateException;
#endif

        return isEntityFrameworkWrapper && exception.InnerException != null;
    }
}
