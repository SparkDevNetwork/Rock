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
using System.ComponentModel;
using System.Linq;

using Rock;
using Rock.Attribute;
using Rock.Model;
using Rock.ViewModels.Blocks.Tv.RemoteAuthentication;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Blocks.Tv
{
    /// <summary>
    /// Authenticates an individual for a remote system (for example, a TV app)
    /// using a short-lived security code.
    /// </summary>
    [DisplayName( "Remote Authentication" )]
    [Category( "TV > TV Apps" )]
    [Description( "Authenticates an individual for a remote system." )]
    [IconCssClass( "ti ti-device-tv" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    #region Block Attributes

    [SiteField( "Site",
        Description = "The optional site that the remote authentication is tied to.",
        IsRequired = false,
        Order = 0,
        Key = AttributeKey.Site )]

    [IntegerField( "Code Expiration Duration",
        Description = "The length of time in minutes that a code is good for.",
        IsRequired = true,
        DefaultIntegerValue = 10,
        Order = 1,
        Key = AttributeKey.CodeExpirationDuration )]

    [CodeEditorField( "Header Content",
        Description = "Lava template to create the header.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 300,
        IsRequired = false,
        DefaultValue = DefaultHeaderContent,
        Order = 2,
        Key = AttributeKey.HeaderContent )]

    [CodeEditorField( "Footer Content",
        Description = "Lava template to create the footer.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 300,
        IsRequired = false,
        DefaultValue = "",
        Order = 3,
        Key = AttributeKey.FooterContent )]

    [CodeEditorField( "Success Message",
        Description = "Lava template that will be displayed after a successful authentication.",
        EditorMode = CodeEditorMode.Lava,
        EditorHeight = 300,
        IsRequired = false,
        DefaultValue = DefaultSuccessMessage,
        Order = 4,
        Key = AttributeKey.SuccessMessage )]

    #endregion Block Attributes

    [Rock.SystemGuid.EntityTypeGuid( "5A74867D-6BB7-4461-95C0-A568C6ADAA8B" )]
    // was [Rock.SystemGuid.BlockTypeGuid( "7DEFD622-FD5B-4D55-8774-EC2E77AF09C6" )]
    [Rock.SystemGuid.BlockTypeGuid( "3080C707-4594-4DDD-95B5-DEF82141DE6A" )]
    public class RemoteAuthentication : RockBlockType
    {
        #region Keys

        private static class AttributeKey
        {
            public const string Site = "Site";
            public const string HeaderContent = "HeaderContent";
            public const string FooterContent = "FooterContent";
            public const string CodeExpirationDuration = "CodeExpirationDuration";
            public const string SuccessMessage = "SuccessMessage";
        }

        private static class PageParameterKey
        {
            public const string AuthCode = "AuthCode";
        }

        #endregion Keys

        #region Attribute Strings

        private const string DefaultHeaderContent = @"<div class=""mb-4"">
    <h1>Hello
    {{ CurrentPerson.NickName }}</h1>
    <span>Enter your security code below to authenticate your application.</span>
</div>";

        private const string DefaultSuccessMessage = @"<div>
    <h1>Success!</h1>
    <span>{{ CurrentPerson.NickName }}, you have successfully authenticated to your application.</span>
</div>";

        #endregion Attribute Strings

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var options = new RemoteAuthenticationOptionsBag();

            if ( RequestContext.CurrentPerson == null )
            {
                options.WarningMessage = "This page requires that a person be authenticated to use.";
                return options;
            }

            var mergeFields = RequestContext.GetCommonMergeFields();
            options.HeaderHtml = GetAttributeValue( AttributeKey.HeaderContent ).ResolveMergeFields( mergeFields );
            options.FooterHtml = GetAttributeValue( AttributeKey.FooterContent ).ResolveMergeFields( mergeFields );

            /*
                12/1/26 - MSE

                An AuthCode page parameter only prefills the code and shows which TV app asked and
                when. Nothing is written here: the person must click Confirm, and the Authenticate
                action requires the confirmation token issued below to this person for this request.

                Reason: Opening a link must not approve a TV sign-in.
            */
            int? pendingSessionId = null;
            var authCode = PageParameter( PageParameterKey.AuthCode )?.Trim().ToUpperInvariant();

            if ( authCode.IsNotNullOrWhiteSpace() )
            {
                options.PrefilledCode = authCode;

                var authSession = FindPendingSession( authCode, out var errorMessage );

                if ( authSession == null )
                {
                    options.ErrorMessage = errorMessage;
                }
                else
                {
                    pendingSessionId = authSession.Id;
                    options.RequestingApplicationName = SiteCache.Get( authSession.SiteId ?? 0 )?.Name ?? "your TV application";
                    options.RequestedDateTime = authSession.SessionStartDateTime;
                }
            }

            options.ConfirmationToken = CreateConfirmationToken( pendingSessionId );

            return options;
        }

        /// <summary>
        /// Attempts to authenticate the current person against a remote authentication
        /// session for the supplied security code.
        /// </summary>
        /// <param name="authCode">The security code entered by the person or supplied via page parameter.</param>
        /// <param name="confirmationToken">The confirmation token issued to the person when the page loaded.</param>
        /// <returns>A bag describing success or failure of the attempt.</returns>
        [BlockAction]
        public BlockActionResult Authenticate( string authCode, string confirmationToken = null )
        {
            if ( RequestContext.CurrentPerson == null )
            {
                return ActionUnauthorized( "This page requires that a person be authenticated to use." );
            }

            if ( RequestContext.HttpMethod != "POST" )
            {
                return ActionBadRequest( "This action must be submitted from the page." );
            }

            var token = TryDecryptConfirmationToken( confirmationToken );

            if ( token == null )
            {
                return ActionBadRequest( "This page has expired. Please reload the page and try again." );
            }

            var result = AttemptAuthentication( authCode, token.RemoteAuthenticationSessionId );
            return ActionOk( result );
        }

        /// <summary>
        /// Finds the pending remote authentication session for the code. This does not
        /// make any changes to the session.
        /// </summary>
        /// <param name="authCode">The security code to look up.</param>
        /// <param name="errorMessage">The message to display if no valid session was found.</param>
        /// <returns>The pending session or <c>null</c> if the code is not valid or has expired.</returns>
        private RemoteAuthenticationSession FindPendingSession( string authCode, out string errorMessage )
        {
            var normalizedCode = authCode?.Trim().ToUpperInvariant() ?? string.Empty;
            if ( normalizedCode.IsNullOrWhiteSpace() )
            {
                errorMessage = "The code provided is not valid. Please confirm that you have correctly entered the code.";
                return null;
            }

            var codeExpirationDuration = GetAttributeValue( AttributeKey.CodeExpirationDuration ).AsInteger();
            var codeExpirationDateTime = RockDateTime.Now.AddMinutes( codeExpirationDuration * -1 );

            // Fallback window so expired codes can be distinguished from codes that never existed.
            var expirationWindowDate = codeExpirationDateTime.AddHours( -2 );

            var siteId = ResolveConfiguredSiteId();

            var remoteAuthenticationService = new RemoteAuthenticationSessionService( RockContext );

            var authSession = remoteAuthenticationService.Queryable()
                .Where( s => s.SiteId == siteId
                    && s.Code != null
                    && s.Code.ToUpper() == normalizedCode
                    && s.AuthorizedPersonAliasId == null
                    && s.SessionStartDateTime > expirationWindowDate )
                .FirstOrDefault();

            if ( authSession == null )
            {
                errorMessage = "The code provided is not valid. Please confirm that you have correctly entered the code.";
                return null;
            }

            if ( authSession.SessionStartDateTime < codeExpirationDateTime )
            {
                errorMessage = "The code you provided has expired. Please create a new code and try again.";
                return null;
            }

            errorMessage = null;
            return authSession;
        }

        /// <summary>
        /// Attempts to match and complete a remote authentication session for the
        /// current person using the given security code.
        /// </summary>
        /// <param name="authCode">The security code to validate.</param>
        /// <param name="expectedSessionId">The identifier of the session that was shown to the person when the page loaded, if any.</param>
        /// <returns>The authentication result bag.</returns>
        private RemoteAuthenticationAuthenticateResultBag AttemptAuthentication( string authCode, int? expectedSessionId )
        {
            var result = new RemoteAuthenticationAuthenticateResultBag();

            var authSession = FindPendingSession( authCode, out var errorMessage );

            if ( authSession == null )
            {
                result.ErrorMessage = errorMessage;
                return result;
            }

            if ( expectedSessionId.HasValue && authSession.Id != expectedSessionId.Value )
            {
                result.ErrorMessage = "This code does not match the sign-in request shown on this page. Please reload the page and try again.";
                return result;
            }

            authSession.AuthorizedPersonAliasId = RequestContext.CurrentPerson.PrimaryAliasId;
            authSession.SessionAuthenticatedDateTime = RockDateTime.Now;
            authSession.AuthenticationIpAddress = RequestContext.ClientInformation.IpAddress;

            RockContext.SaveChanges();

            var mergeFields = RequestContext.GetCommonMergeFields();
            result.IsSuccess = true;
            result.SuccessHtml = GetAttributeValue( AttributeKey.SuccessMessage ).ResolveMergeFields( mergeFields );

            return result;
        }

        /// <summary>
        /// Resolves the optional site block setting to a site identifier for session matching.
        /// </summary>
        /// <returns>The configured site identifier, or <c>null</c> when no site is configured.</returns>
        private int? ResolveConfiguredSiteId()
        {
            /*
                7/13/26 - MSE

                Return the configured Id directly instead of resolving through SiteCache. A cache lookup
                returned the same Id but fell back to null when the site was missing, which would broaden
                the session query to match site-agnostic sessions on an auth block.

                Reason: Avoid a null-site fallback that widens which sessions an auth code can match.
            */
            return GetAttributeValue( AttributeKey.Site ).AsIntegerOrNull();
        }

        /// <summary>
        /// Creates the encrypted confirmation token that must be sent back
        /// with the request to authenticate a session.
        /// </summary>
        /// <param name="pendingSessionId">The identifier of the session shown to the person, if any.</param>
        /// <returns>The encrypted token.</returns>
        private string CreateConfirmationToken( int? pendingSessionId )
        {
            var payload = new ConfirmationTokenPayload
            {
                BlockId = BlockCache.Id,
                PersonAliasId = RequestContext.CurrentPerson.PrimaryAliasId.Value,
                RemoteAuthenticationSessionId = pendingSessionId,
                ExpiresAt = RockDateTime.Now.Add( ConfirmationTokenLifetime )
            };

            return Rock.Security.Encryption.EncryptString( payload.ToJson() );
        }

        /// <summary>
        /// Decrypts and validates the confirmation token. The token must have been
        /// issued by this block to the current person and must not have expired.
        /// </summary>
        /// <param name="token">The encrypted token.</param>
        /// <returns>The token payload or <c>null</c> if the token is not valid.</returns>
        private ConfirmationTokenPayload TryDecryptConfirmationToken( string token )
        {
            if ( token.IsNullOrWhiteSpace() )
            {
                return null;
            }

            ConfirmationTokenPayload payload;

            try
            {
                payload = Rock.Security.Encryption.DecryptString( token ).FromJsonOrNull<ConfirmationTokenPayload>();
            }
            catch
            {
                // A token that cannot be decrypted or parsed was not issued by this block, so treat it as invalid.
                return null;
            }

            if ( payload == null
                || payload.BlockId != BlockCache.Id
                || payload.PersonAliasId != RequestContext.CurrentPerson?.PrimaryAliasId
                || payload.ExpiresAt < RockDateTime.Now )
            {
                return null;
            }

            return payload;
        }

        #endregion Methods

        #region Support Classes

        /// <summary>
        /// How long a confirmation token is valid after the page is loaded.
        /// </summary>
        private static readonly TimeSpan ConfirmationTokenLifetime = TimeSpan.FromMinutes( 30 );

        /// <summary>
        /// The data stored in the encrypted confirmation token.
        /// </summary>
        private class ConfirmationTokenPayload
        {
            public int BlockId { get; set; }

            public int PersonAliasId { get; set; }

            public int? RemoteAuthenticationSessionId { get; set; }

            public DateTime ExpiresAt { get; set; }
        }

        #endregion Support Classes
    }
}
