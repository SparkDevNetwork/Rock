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
using System.Threading;

namespace Rock.Net
{
    /// <summary>
    /// Internal implementation to provide the current RockRequestContext
    /// through dependency injection.
    /// </summary>
    class RockRequestContextAccessor : IRockRequestContextAccessor
    {
        /// <summary>
        /// The rock request context for the current async execution context.
        /// </summary>
        private static readonly AsyncLocal<RockRequestContextHolder> _rockRequestContext = new AsyncLocal<RockRequestContextHolder>();

        /// <summary>
        /// <para>
        /// Gets the current Rock request context active at the time this
        /// property is accessed.
        /// </para>
        /// <para>
        /// <strong>Only use this property if dependency injection is not available.</strong>
        /// </para>
        /// </summary>
        internal static RockRequestContext Current => _rockRequestContext.Value?.Context;

        /// <inheritdoc/>
        public RockRequestContext RockRequestContext
        {
            get
            {
                return _rockRequestContext.Value?.Context;
            }
            set
            {
                var holder = _rockRequestContext.Value;

                if ( holder != null )
                {
                    // Clear current RockRequestContext trapped in the AsyncLocals.
                    holder.Context = null;
                }

                if ( value != null )
                {
                    // Use an indirect object to hold the real context. This
                    // allows us to clear it even in other execution contexts
                    // that have inherited the AsyncLocal.
                    _rockRequestContext.Value = new RockRequestContextHolder { Context = value };
                }
            }
        }

        /// <summary>
        /// Registers <paramref name="requestContext"/> as the context for a
        /// web request. Unlike the setter, a holder inherited by the current
        /// flow is replaced but not cleared.
        /// </summary>
        /// <remarks>
        /// The returned holder is the request's single registration. Store it
        /// with the request and pass it to <see cref="ReattachRequest(RockRequestContextHolder)"/>
        /// and <see cref="DetachRequest(RockRequestContextHolder)"/> so every
        /// pipeline step shares it and the end of the request clears it for
        /// every flow that captured it.
        /// </remarks>
        /// <param name="requestContext">The context for the request.</param>
        /// <returns>The holder that now carries <paramref name="requestContext"/>.</returns>
        internal RockRequestContextHolder AttachRequest( RockRequestContext requestContext )
        {
            if ( requestContext == null )
            {
                throw new ArgumentNullException( nameof( requestContext ) );
            }

            /*
                10/28/26 - CLAUDE

                A holder inherited by this flow belongs to another request or to
                nothing. Clearing it would remove the context from a request that
                may still be running, and since a request now has a single holder
                that re-seating does not replace once cleared, that request would
                stay without a context. Every request clears its own holder when
                it ends, so there is nothing to clear here.

                Reason: Attaching a request must not clear another request's context.
            */
            var holder = new RockRequestContextHolder { Context = requestContext };

            _rockRequestContext.Value = holder;

            return holder;
        }

        /// <summary>
        /// Makes <paramref name="holder"/> the current holder for this flow
        /// when the request's registration did not flow into it, such as a
        /// pipeline step that resumed on a different execution context. Does
        /// nothing once the request has been detached.
        /// </summary>
        /// <param name="holder">The holder returned by <see cref="AttachRequest(RockRequestContext)"/>.</param>
        internal void ReattachRequest( RockRequestContextHolder holder )
        {
            if ( holder?.Context == null )
            {
                return;
            }

            // Install the same holder rather than a new one so that the end
            // of the request clears it for work started in any step. The
            // value being replaced is not cleared, since it may belong to
            // another flow.
            if ( _rockRequestContext.Value != holder )
            {
                _rockRequestContext.Value = holder;
            }
        }

        /// <summary>
        /// Ends the request's registration. The holder is cleared, so every
        /// flow that captured it (including background work) sees no context
        /// from now on, matching how ASP.NET Core clears <c>HttpContext</c>
        /// when a request completes.
        /// </summary>
        /// <param name="holder">The holder returned by <see cref="AttachRequest(RockRequestContext)"/>.</param>
        internal void DetachRequest( RockRequestContextHolder holder )
        {
            if ( holder == null )
            {
                return;
            }

            holder.Context = null;

            if ( _rockRequestContext.Value == holder )
            {
                _rockRequestContext.Value = null;
            }
        }

        /// <summary>
        /// Makes <paramref name="context"/> the current context for this flow
        /// until the returned object is disposed. Unlike the setter, the holder
        /// this flow inherited is left alone, so the context that started the
        /// work is not cleared.
        /// </summary>
        /// <param name="context">The context to make current.</param>
        /// <returns>An object that, when disposed, clears the scope's holder and restores the previous one.</returns>
        internal IDisposable BeginScope( RockRequestContext context )
        {
            var previousHolder = _rockRequestContext.Value;
            var scopeHolder = new RockRequestContextHolder { Context = context };

            _rockRequestContext.Value = scopeHolder;

            return new HolderScope( previousHolder, scopeHolder );
        }

        /// <summary>
        /// Ends a scope started by <see cref="BeginScope(RockRequestContext)"/>.
        /// </summary>
        private sealed class HolderScope : IDisposable
        {
            private readonly RockRequestContextHolder _previousHolder;
            private readonly RockRequestContextHolder _scopeHolder;

            /// <summary>
            /// Initializes a new instance of the <see cref="HolderScope"/> class.
            /// </summary>
            /// <param name="previousHolder">The holder to restore.</param>
            /// <param name="scopeHolder">The holder installed by the scope.</param>
            public HolderScope( RockRequestContextHolder previousHolder, RockRequestContextHolder scopeHolder )
            {
                _previousHolder = previousHolder;
                _scopeHolder = scopeHolder;
            }

            /// <inheritdoc/>
            public void Dispose()
            {
                // Clear it for anything the scoped work started that is
                // still running, the same as the end of a request.
                _scopeHolder.Context = null;

                if ( _rockRequestContext.Value == _scopeHolder )
                {
                    _rockRequestContext.Value = _previousHolder;
                }
            }
        }

        /// <summary>
        /// The indirect object stored in the AsyncLocal. Clearing
        /// <see cref="Context"/> removes the context from every execution
        /// flow that inherited this holder.
        /// </summary>
        internal sealed class RockRequestContextHolder
        {
            /// <summary>
            /// The context carried by this holder, or <c>null</c> once it
            /// has been cleared.
            /// </summary>
            public RockRequestContext Context;
        }
    }
}
