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
using System.Runtime.Serialization;

namespace Rock.Web.Cache
{
    /// <summary>
    /// This class is used to rate limit calls or block to help prevent them from being spammed.
    /// </summary>
    /// <seealso cref="Rock.Web.Cache.ItemCache{T}" />
    [DataContract]
    public class RateLimiterCache : ItemCache<RateLimiterCache>, IHasLifespan
    {
        /// <summary>
        /// The lock used to check and count actions in one step.
        /// </summary>
        private static readonly object _actionLock = new object();

        /// <summary>
        /// Gets or sets the actions per period.
        /// </summary>
        /// <value>
        /// The actions per period.
        /// </value>
        [DataMember]
        private int ActionsPerPeriod { get; set; }

        /// <summary>
        /// Gets or sets the maximum actions per period.
        /// </summary>
        /// <value>
        /// The maximum actions per period.
        /// </value>
        [DataMember]
        private int MaxActionsPerPeriod { get; set; }

        /// <summary>
        /// Gets or sets the date last action performed.
        /// </summary>
        /// <value>
        /// The date last action performed.
        /// </value>
        [DataMember]
        private DateTime DateLastActionPerformed { get; set; }

        /// <summary>
        /// Gets or sets the minimum time between actions.
        /// </summary>
        /// <value>
        /// The minimum time between actions.
        /// </value>
        [DataMember]
        private TimeSpan MinTimeBetweenActions { get; set; }

        private TimeSpan? _lifespan = null;
        /// <summary>
        /// The amount of time that this item will live in the cache before expiring. If null, then the
        /// <see cref="P:Rock.Web.Cache.ItemCache`1.DefaultLifespan" /> is used.
        /// </summary>
        [DataMember]
        public override TimeSpan? Lifespan { get => _lifespan; }

        private RateLimiterCache( TimeSpan lifespan, int maxActionsInPeriod, TimeSpan? minTimeBetweenActions = null )
        {
            ActionsPerPeriod = 0;
            DateLastActionPerformed = DateTime.MinValue;
            _lifespan = lifespan;

            MaxActionsPerPeriod = maxActionsInPeriod;

            if ( minTimeBetweenActions == null )
            {
                MinTimeBetweenActions = new TimeSpan( 0 );
            }
            else
            {
                MinTimeBetweenActions = minTimeBetweenActions.Value;
            }
        }

        /// <summary>
        /// Determines whether the RateLimiter can process a page, or if it should be blocked due to exceeding the rate limit.
        /// </summary>
        /// <param name="pageId">The page identifier.</param>
        /// <param name="clientIpAddress">The client ip address.</param>
        /// <param name="period">The period.</param>
        /// <param name="maxActionsInPeriod">The maximum actions in period.</param>
        /// <param name="minTimeBetweenActions">The minimum time between actions.</param>
        /// <returns>
        ///   <c>true</c> if the RateLimiter can process the page; otherwise, <c>false</c>.
        /// </returns>
        public static bool CanProcessPage( int pageId, string clientIpAddress, TimeSpan period, int maxActionsInPeriod, TimeSpan? minTimeBetweenActions = null )
        {
            var limiter = GetRateLimiter( $"page-${pageId}", clientIpAddress, period, maxActionsInPeriod, minTimeBetweenActions );

            if ( limiter.CanPerformAction() )
            {
                limiter.UpdateActionsPerPeriod();
                return true;
            }

            return false;
        }

        /// <summary>
        /// Checks whether another action is allowed for the key and client IP
        /// address and, if it is, counts it in the same step. Counts are kept
        /// in memory on each web node and the period is a fixed window that
        /// starts with the first counted action.
        /// </summary>
        /// <param name="key">The key that identifies the object to be rate limited.</param>
        /// <param name="clientIpAddress">The client ip address.</param>
        /// <param name="period">The period.</param>
        /// <param name="maxActionsInPeriod">The maximum actions in period.</param>
        /// <returns><c>true</c> if the action was allowed and counted; <c>false</c> if the limit has been reached.</returns>
        internal static bool TryRecordAction( string key, string clientIpAddress, TimeSpan period, int maxActionsInPeriod )
        {
            /*
                10/15/2026 - MSE

                The check and the count happen under one lock so that a burst of
                parallel requests cannot all pass the check before any of them is
                counted. CanProcessPage checks and counts in two separate steps,
                which is fine for page throttling but not for a credential guess
                limit.

                Reason: Prevent parallel requests from going over the limit.
            */
            lock ( _actionLock )
            {
                var limiter = GetRateLimiter( key, clientIpAddress, period, maxActionsInPeriod );

                if ( limiter.ActionsPerPeriod >= limiter.MaxActionsPerPeriod )
                {
                    return false;
                }

                limiter.UpdateActionsPerPeriod();
                return true;
            }
        }

        /// <summary>
        /// Gives back one action that was counted by <see cref="TryRecordAction(string, string, TimeSpan, int)"/>
        /// when it turned out it should not count against the limit. Counts are
        /// kept per web node.
        /// </summary>
        /// <param name="key">The key that identifies the object to be rate limited.</param>
        /// <param name="clientIpAddress">The client ip address.</param>
        internal static void ReleaseAction( string key, string clientIpAddress )
        {
            lock ( _actionLock )
            {
                if ( TryGet( GetClientRateLimiterCacheKey( key, clientIpAddress ), out var limiter ) && limiter.ActionsPerPeriod > 0 )
                {
                    limiter.ActionsPerPeriod -= 1;
                }
            }
        }

        /// <summary>
        /// Clears all counted actions for the key and client IP address. Counts
        /// are kept per web node. The entry is kept and still expires at the end
        /// of its original period.
        /// </summary>
        /// <param name="key">The key that identifies the object to be rate limited.</param>
        /// <param name="clientIpAddress">The client ip address.</param>
        internal static void ResetAction( string key, string clientIpAddress )
        {
            lock ( _actionLock )
            {
                // Clear the count in place instead of removing the entry. Removing
                // it would send a cache message to the other web nodes and clear
                // their counts, and the next attempt would add it back with
                // another message.
                if ( TryGet( GetClientRateLimiterCacheKey( key, clientIpAddress ), out var limiter ) )
                {
                    limiter.ActionsPerPeriod = 0;
                }
            }
        }

        /// <summary>
        /// Determines whether the key and client IP address have used up all of their allowed actions for the
        /// current period. Counts are kept per web node.
        /// </summary>
        /// <param name="key">The key that identifies the object to be rate limited.</param>
        /// <param name="clientIpAddress">The client ip address.</param>
        /// <returns><c>true</c> if no more actions are allowed in the current period; otherwise <c>false</c>.</returns>
        internal static bool IsActionLimitReached( string key, string clientIpAddress )
        {
            lock ( _actionLock )
            {
                return TryGet( GetClientRateLimiterCacheKey( key, clientIpAddress ), out var limiter )
                    && limiter.ActionsPerPeriod >= limiter.MaxActionsPerPeriod;
            }
        }

        /// <summary>
        /// Performs the action.
        /// </summary>
        private void UpdateActionsPerPeriod()
        {
            ActionsPerPeriod++;
            DateLastActionPerformed = DateTime.Now;
        }

        /// <summary>
        /// Determines whether the RateLimiter can perform an action, or whether it exceeds the maximum actions
        /// for a given time period or the minimum time between actions.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if the RateLimiter can perform the action; otherwise, <c>false</c>.
        /// </returns>
        private bool CanPerformAction()
        {
            if ( ActionsPerPeriod >= MaxActionsPerPeriod )
            {
                return false;
            }

            if ( DateLastActionPerformed.Add( MinTimeBetweenActions ) > DateTime.Now )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Gets the rate limiter.
        /// </summary>
        /// <param name="key">The key that identifies the object to be rate limited.</param>
        /// <param name="clientIpAddress">The client ip address.</param>
        /// <param name="period">The period.</param>
        /// <param name="maxActionsInPeriod">The maximum actions in period.</param>
        /// <param name="minTimeBetweenActions">The minimum time between actions.</param>
        /// <returns></returns>
        private static RateLimiterCache GetRateLimiter( string key, string clientIpAddress, TimeSpan period, int maxActionsInPeriod, TimeSpan? minTimeBetweenActions = null )
        {
            var cacheKey = GetClientRateLimiterCacheKey( key, clientIpAddress );
            return GetOrAddExisting( cacheKey, () => InitializeNewRateLimiterCache( period, maxActionsInPeriod, minTimeBetweenActions ) );
        }

        /// <summary>
        /// Initializes the new rate limiter cache.
        /// </summary>
        /// <param name="period">The period.</param>
        /// <param name="maxActionsInPeriod">The maximum actions in period.</param>
        /// <param name="minTimeBetweenActions">The minimum time between actions.</param>
        /// <returns></returns>
        private static RateLimiterCache InitializeNewRateLimiterCache( TimeSpan period, int maxActionsInPeriod, TimeSpan? minTimeBetweenActions = null )
        {
            return new RateLimiterCache( period, maxActionsInPeriod, minTimeBetweenActions );
        }

        /// <summary>
        /// The longest client IP address that is used in a cache key. Longer
        /// values are cut to this length.
        /// </summary>
        private const int MaxClientIpAddressKeyLength = 64;

        /// <summary>
        /// Gets the rate limiter cache key. The same client IP address always
        /// gets the same key, whatever its spacing or letter case.
        /// </summary>
        /// <remarks>
        /// Only the first <see cref="MaxClientIpAddressKeyLength"/> characters of
        /// the address are used, so longer values that start the same share a key.
        /// </remarks>
        /// <param name="key">The key that identifies the object to be rate limited.</param>
        /// <param name="clientIpAddress">The client ip address.</param>
        /// <returns>The cache key for the key and client IP address.</returns>
        private static string GetClientRateLimiterCacheKey( string key, string clientIpAddress )
        {
            // The address can come from a forwarded header, so it is capped to keep a long value from making a large cache key.
            var addressKey = clientIpAddress?.Trim().ToLowerInvariant() ?? string.Empty;

            if ( addressKey.Length > MaxClientIpAddressKeyLength )
            {
                addressKey = addressKey.Substring( 0, MaxClientIpAddressKeyLength );
            }

            return $"{key}-{addressKey}";
        }
    }
}
