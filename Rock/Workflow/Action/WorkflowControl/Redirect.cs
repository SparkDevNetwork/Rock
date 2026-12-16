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
using System.ComponentModel.Composition;
using System.Linq;
using System.Web;

using Rock.Attribute;
using Rock.Data;
using Rock.Enums.Workflow;
using Rock.Model;
using Rock.Net;
using Rock.ViewModels.Workflow;

namespace Rock.Workflow.Action
{
    /// <summary>
    /// Redirects the user to a different page.
    /// </summary>
    [ActionCategory( "Workflow Control" )]
    [Description( "Redirects the user to a different page." )]
    [Export( typeof( ActionComponent ) )]
    [ExportMetadata( "ComponentName", "Redirect to Page" )]


    [WorkflowTextOrAttribute( "Url",
        "Url Attribute",
        Description = "The full URL to redirect to, for example: http://www.rockrms.com  <span class='tip tip-lava'></span>",
        Key = AttributeKey.Url,
        IsRequired = true,
        DefaultValue = "",
        Category = "",
        FieldTypeClassNames = new string[] { "Rock.Field.Types.TextFieldType", "Rock.Field.Types.UrlLinkFieldType", "Rock.Field.Types.AudioUrlFieldType", "Rock.Field.Types.VideoUrlFieldType" },
        Order = 0 )]

    [CustomDropdownListField(
        "Processing Options",
        Key = AttributeKey.ProcessingOptions,
        Description = "Select how the workflow should proceed based on the action's outcome: <ul><li>Always Continue: proceed regardless of redirect status,</li><li>Only Continue on Redirect: continue workflow only on successful redirects, or</li><li>Fail and Stop: halt the Workflow and mark the Action as failed unless skipped by the 'Run If' filter.</li></ul>",
        ListSource = "0^Always Continue,1^Only Continue on Redirect,2^Fail and Stop",
        IsRequired = true,
        DefaultValue = "0",
        Category = "",
        Order = 1 )]

    [Rock.SystemGuid.EntityTypeGuid( "E2F3DFC1-415D-45C9-B84E-D91562139FDA")]
    public class Redirect : ActionComponent, IInteractiveAction
    {

        #region Attribute Keys

        private static class AttributeKey
        {
            public const string Url = "Url";
            public const string ProcessingOptions = "ProcessingOptions";
        }

        #endregion Attribute Keys

        /// <summary>
        /// Executes the specified workflow.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="action">The action.</param>
        /// <param name="entity">The entity.</param>
        /// <param name="errorMessages">The error messages.</param>
        /// <returns></returns>
        public override bool Execute( RockContext rockContext, WorkflowAction action, object entity, out List<string> errorMessages )
        {
            errorMessages = new List<string>();

            if ( IsObsidianBlock() )
            {
                return false;
            }

            string setting = GetAttributeValue( action, AttributeKey.Url );
            string url = setting;
            Guid guid = url.AsGuid();
            if ( guid.IsEmpty() )
            {
                url = url.ResolveMergeFields( GetMergeFields( action ) );
            }
            else
            {
                url = action.GetWorkflowAttributeValue( guid );
            }

            url = url?.Trim();

#if REVIEW_NETFRAMEWORK
            if ( url.IsNotNullOrWhiteSpace() && !IsAllowedRedirectUrl( url, setting, !guid.IsEmpty(), ( HttpContext.Current?.Handler as Rock.Web.UI.RockPage )?.Site, HttpContext.Current?.Request?.UrlProxySafe() ) )
            {
                action.AddLogEntry( "Redirect URL was not used because it is not an allowed destination.", true );
                url = string.Empty;
            }
#endif

            var processOpt = GetAttributeValue( action, AttributeKey.ProcessingOptions );
#if REVIEW_NETFRAMEWORK
            bool canSendRedirect = !string.IsNullOrWhiteSpace( url ) && HttpContext.Current != null;

            if ( canSendRedirect )
            {
                HttpContext.Current.Response.Redirect( url, false );
            }

            if ( processOpt == "1" )
            {
                // 1) if HttpContext.Current is null, this workflow action might be running as a job (there is no browser session associated), so Redirect couldn't have been sent to a browser
                // 2) if there was no url specified, the redirect wouldn't have executed either
                return canSendRedirect;
            }
            else
            {
                return processOpt != "2";
            }
#else
            // No redirect is sent on .NET yet, so "Only Continue on Redirect" (1)
            // must not continue.
            return processOpt != "1" && processOpt != "2";
#endif
        }

        /// <summary>
        /// Determines if this action is being executed in the context of the
        /// new Obsidian block.
        /// </summary>
        /// <returns><c>true</c> if being executed in the context of the new Obsidian block; <c>false</c> if legacy WebForms.</returns>
        private bool IsObsidianBlock()
        {
            // If we are being processed by the new Obsidian Workflow Entry
            // block, then don't continue processing this action as it will be
            // handled by the block. This specific case handles the scenario of
            // a block action submitting a form and then eventually hitting
            // this action.
            if ( RockRequestContextAccessor.Current?.RequestUri?.AbsolutePath?.StartsWith( "/api/v2/BlockActions", StringComparison.OrdinalIgnoreCase ) == true )
            {
                return true;
            }

#if REVIEW_NETFRAMEWORK
            if ( HttpContext.Current?.Handler is System.Web.UI.Page page )
            {
                var obsidianWorkflowEntryBlock = page.ControlsOfTypeRecursive<Rock.Web.UI.RockBlockTypeWrapper>()
                    .Where( bw => bw.BlockCache?.BlockType?.Guid == Rock.SystemGuid.BlockType.WORKFLOW_ENTRY.AsGuid() )
                    .FirstOrDefault();

                // If we are being processed by the new Obsidian Workflow
                // Entry block, then don't continue processing this action
                // as it will be handled by the block. This specific case
                // handles the scenario of an initial page load causing the
                // workflow to process and hit here.
                if ( obsidianWorkflowEntryBlock != null )
                {
                    return true;
                }
            }
#endif

            return false;
        }

        /*
            12/02/2026 - MSE

            A redirect URL can carry a value a page parameter filled in, so trust is decided on the
            raw setting, not on the rendered URL:
            - Read from a workflow attribute: only a local path, this site, the organization
              website, the public application root or an Allowed Redirect Domain.
            - Typed with Lava: the rendered URL must pass the same check, stay on the host the
              administrator typed before the first Lava tag (for example
              https://www.example.org/page?id={{ ... }}), or be a relative reference with no
              scheme that does not start with "/", "\" or "~" (for example ?WorkflowId=5), so a
              merge value cannot pick the host.
            - Typed without Lava: the administrator's own text is used as before, except that a
              scheme other than http or https (javascript:, data:, mailto: and so on) is refused.

            Reason: Prevent an open redirect or script URL through a page parameter.
        */
        /// <summary>
        /// Determines whether the browser may be sent to the URL.
        /// </summary>
        /// <param name="url">The trimmed URL to check, after any Lava was rendered.</param>
        /// <param name="setting">The raw Url setting of the action, before any Lava was rendered.</param>
        /// <param name="attributeSourced"><c>true</c> if the URL was read from a workflow attribute; <c>false</c> if it was typed into the action setting.</param>
        /// <param name="site">The site of the current page.</param>
        /// <param name="requestUri">The URI of the current request.</param>
        /// <returns><c>true</c> if the URL may be used; otherwise, <c>false</c>.</returns>
        private static bool IsAllowedRedirectUrl( string url, string setting, bool attributeSourced, Rock.Web.Cache.SiteCache site, Uri requestUri )
        {
            if ( url.IsNullOrWhiteSpace() )
            {
                return false;
            }

            if ( attributeSourced )
            {
                return site != null && site.IsSafeRedirectUrl( url, requestUri );
            }

            // Browsers ignore whitespace and control characters inside a scheme, so
            // ignore them here too when looking for one.
            var compact = new string( url.Where( c => c > ' ' && c != '\u007f' ).ToArray() );
            var colonIndex = compact.IndexOf( ':' );
            var hasScheme = colonIndex > 0 && char.IsLetter( compact[0] ) && compact.Take( colonIndex ).All( c => char.IsLetterOrDigit( c ) || c == '+' || c == '-' || c == '.' );

            setting = setting ?? string.Empty;
            var lavaIndex = new[] { "{{", "{%", "{[" }
                .Select( tag => setting.IndexOf( tag, StringComparison.Ordinal ) )
                .Where( index => index >= 0 )
                .DefaultIfEmpty( -1 )
                .Min();

            if ( lavaIndex >= 0 )
            {
                // A relative reference such as "?WorkflowId=5" or "page/5" can only resolve
                // against the current page. Browsers drop leading whitespace and control
                // characters, so "/", "\" or "~" is checked after they are removed.
                var isRelativeReference = !hasScheme
                    && compact.Length > 0
                    && compact[0] != '/'
                    && compact[0] != '\\'
                    && compact[0] != '~'
                    && !url.Any( char.IsControl );

                if ( isRelativeReference )
                {
                    return true;
                }

                if ( site == null )
                {
                    return false;
                }

                if ( site.IsSafeRedirectUrl( url, requestUri ) )
                {
                    return true;
                }

                var literalHost = GetLiteralHost( setting.Substring( 0, lavaIndex ) );

                return literalHost != null && url.IsSafeRedirectUrl( new[] { literalHost } );
            }

            if ( !hasScheme )
            {
                return true;
            }

            // Only web addresses may carry a scheme.
            var scheme = compact.Substring( 0, colonIndex );

            return scheme.Equals( Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase )
                || scheme.Equals( Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Gets the host of the text typed before the first Lava tag, when that text is an
        /// absolute http(s) URL whose host is already closed by a "/", "?" or "#".
        /// </summary>
        /// <param name="literalPrefix">The setting text before the first Lava tag.</param>
        /// <returns>The host, or <c>null</c> if the Lava could still change the host.</returns>
        private static string GetLiteralHost( string literalPrefix )
        {
            var prefix = literalPrefix.TrimStart();
            var schemeEnd = prefix.IndexOf( "://", StringComparison.Ordinal );
            if ( schemeEnd < 0 )
            {
                return null;
            }

            var scheme = prefix.Substring( 0, schemeEnd );
            if ( !scheme.Equals( Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase ) && !scheme.Equals( Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase ) )
            {
                return null;
            }

            var hostStart = schemeEnd + 3;
            var hostEnd = prefix.IndexOfAny( new[] { '/', '?', '#', '\\', '@' }, hostStart );
            if ( hostEnd <= hostStart || prefix[hostEnd] == '\\' || prefix[hostEnd] == '@' )
            {
                return null;
            }

            var authority = prefix.Substring( hostStart, hostEnd - hostStart );

            return Uri.TryCreate( $"{scheme}://{authority}/", UriKind.Absolute, out var uri ) ? uri.Host : null;
        }

        #region IInteractiveAction

        /// <inheritdoc/>
        InteractiveActionResult IInteractiveAction.StartAction( WorkflowAction action, RockContext rockContext, RockRequestContext requestContext )
        {
            var mergeFields = GetMergeFields( action, requestContext );
            /*
                10/26/2026 - MSE

                A Url read from a selected workflow attribute is data and is not rendered
                as Lava; only typed text is rendered, as the legacy Execute path already does.

                Reason: Attribute values can hold untrusted input and must not run as Lava.
            */
            var url = GetTextOrAttributeValue( action, AttributeKey.Url, mergeFields )?.Trim();

            if ( url.IsNotNullOrWhiteSpace() && !IsAllowedRedirectUrl( url, GetActionAttributeValue( action, AttributeKey.Url ), IsAttributeSourcedSetting( action, AttributeKey.Url ), requestContext?.Page?.Layout?.Site, requestContext?.RequestUri ) )
            {
                action.AddLogEntry( "Redirect URL was not used because it is not an allowed destination.", true );
                url = string.Empty;
            }

            var processOpt = GetAttributeValue( action, AttributeKey.ProcessingOptions );
            var canSendRedirect = url.IsNotNullOrWhiteSpace();

            var result = new InteractiveActionResult
            {
                IsSuccess = true,
                ProcessingType = InteractiveActionContinueMode.ContinueWhileUnattended,
                ActionData = new InteractiveActionDataBag
                {
                    Message = new InteractiveMessageBag
                    {
                        Type = InteractiveMessageType.Redirect,
                        Content = url
                    }
                }
            };

            if ( processOpt == "1" )
            {
                result.IsSuccess = canSendRedirect;
            }
            else if ( processOpt == "2" )
            {
                result.IsSuccess = false;
                result.ProcessingType = InteractiveActionContinueMode.Stop;
            }

            return result;
        }

        /// <inheritdoc/>
        InteractiveActionResult IInteractiveAction.UpdateAction( WorkflowAction action, Dictionary<string, string> componentData, RockContext rockContext, RockRequestContext requestContext )
        {
            throw new NotSupportedException();
        }

        #endregion
    }
}
