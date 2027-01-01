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
using System.Data.Entity.Infrastructure;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Data;
using Rock.Enums.Net;
using Rock.Enums.Security;
using Rock.Logging;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;

namespace Rock.Communication.Chat.Platform.Session
{
    /// <summary>
    /// Binds browser approval to the login on screen and the app that started the request.
    /// Only the last redirect contains a redeemable code.
    /// </summary>
    internal static class ChatDesktopSignInHelper
    {
        internal const string ChatBlockTypeGuid = "079E31A8-F2EF-4A1B-A0F7-23AA0E28CF90";
        internal const string LaunchPath = "/api/v2/chat/desktop/launch";
        private const string CookieName = "__Host-RockChatDesktop";

        // The "__Host-" prefix forbids a path, and no other request needs this cookie.
        private const string LaunchCookieName = "__Secure-RockChatDesktopLaunch";
        private const string StartPurpose = "Rock.Chat.Desktop.Start";
        private const string RequestPurpose = "Rock.Chat.Desktop.Request";
        private const string FormPurpose = "Rock.Chat.Desktop.Form";
        private const string LaunchPurpose = "Rock.Chat.Desktop.Launch";
        private const string CodePurpose = "Rock.Chat.Desktop.Code";
        private const string DesktopSettings = "{\"IsChatDesktop\":true}";

        /// <summary>
        /// How far apart the clocks of a church's web servers may be, since any of them may answer
        /// any step. The chat platform allows as much for the tokens Rock signs.
        /// </summary>
        private static readonly TimeSpan ClockAllowance = TimeSpan.FromSeconds( 60 );

        // Separate encryption purposes keep the address, cookies, form and code non-interchangeable.
        private sealed class Grant
        {
            public Guid Id { get; set; }
            public Guid Session { get; set; }

            /// <summary>
            /// Chosen once per approval, so launching twice cannot start two desktop logins.
            /// </summary>
            public Guid CodeId { get; set; }
            public string Origin { get; set; }
            public string Path { get; set; }
            public string State { get; set; }
            public string Challenge { get; set; }
            public bool IsTest { get; set; }
            public DateTime Expires { get; set; }

            /// <summary>
            /// When the grant ends for whoever reads it. <see cref="Expires"/> is by the clock of
            /// the server that wrote it.
            /// </summary>
            [JsonIgnore]
            public DateTime Deadline => Expires + ClockAllowance;

            public string Protect( string purpose )
            {
                return Encryption.EncryptStringForPurpose( JsonSerializer.Serialize( this ), purpose );
            }
        }

        private static Grant Read( string token, string purpose, RockRequestContext request )
        {
            if ( string.IsNullOrEmpty( token ) || token.Length > 4096 )
            {
                return null;
            }

            try
            {
                var json = Encryption.DecryptStringForPurpose( token, purpose );
                var grant = json == null ? null : JsonSerializer.Deserialize<Grant>( json );

                // An authentic but expired form still identifies the safe page to return to.
                return grant != null && grant.Origin == Origin( request )
                    && ( purpose == FormPurpose || grant.Deadline > DateTime.UtcNow ) ? grant : null;
            }
            catch ( Exception ex ) when ( ex is JsonException || ex is FormatException || ex is CryptographicException )
            {
                return null;
            }
        }

        internal static bool IsMissingForwardedHost( Uri uri, string forwardedProto )
        {
            return uri.Scheme != Uri.UriSchemeHttps && string.Equals( forwardedProto, "https", StringComparison.OrdinalIgnoreCase );
        }

        internal static string Origin( RockRequestContext request )
        {
            if ( IsMissingForwardedHost( request.RequestUri, request.GetHeader( "X-Forwarded-Proto" ).FirstOrDefault() ) )
            {
                RockLogger.LoggerFactory.CreateLogger( typeof( ChatDesktopSignInHelper ).FullName )
                    .LogWarning( "Desktop sign-in refused. Rock received X-Forwarded-Proto without a usable HTTPS origin. Forward X-Forwarded-Host and configure the site domain." );
                return null;
            }

            return request.RequestUri.Scheme == Uri.UriSchemeHttps
                ? request.RequestUri.GetLeftPart( UriPartial.Authority )
                : null;
        }

        private static bool IsRandomValue( string value )
        {
            return value?.Length == 43 && Regex.IsMatch( value, @"\A[A-Za-z0-9_-]{42}[AEIMQUYcgkosw048]\z" );
        }

        /// <summary>
        /// Seals what the app sent, for the address its browser opens. Web servers, traces and the
        /// browser's history all keep addresses, so the state itself must never be in one. Nothing
        /// is stored, because anyone may ask. Returns null for a request Rock does not take.
        /// </summary>
        internal static string Start( RockRequestContext request, string state, string challenge, bool isTest )
        {
            if ( !IsRandomValue( state ) || !IsRandomValue( challenge ) )
            {
                return null;
            }

            // Any program can claim the Test app's address, so only a site that tests it answers to it.
            if ( isTest && !ChatPlatformConfigurationService.Read().IsDesktopTestAppAllowed )
            {
                return null;
            }

            return new Grant
            {
                State = state,
                Challenge = challenge,
                IsTest = isTest,
                Origin = Origin( request ),
                Expires = DateTime.UtcNow.AddSeconds( 60 )
            }.Protect( StartPurpose );
        }

        /// <summary>
        /// Moves the app's request from the address into this browser's cookie before Rock creates
        /// login return URLs or records a page view. The address has a minute to arrive here. The
        /// cookie then leaves half an hour for the login. The public request id alone cannot
        /// authorize the form or recover the state.
        /// </summary>
        internal static void Begin( RockRequestContext request )
        {
            var origin = Origin( request );
            if ( origin == null )
            {
                return;
            }

            var path = request.RequestUri.AbsolutePath;
            var grant = Read( request.QueryString["DesktopRequest"], StartPurpose, request );
            if ( grant == null )
            {
                request.Response.RedirectToUrl( ExpiredUrl( origin, path ) );
                return;
            }

            grant.Id = Guid.NewGuid();
            grant.Path = path;
            grant.Expires = DateTime.UtcNow.AddMinutes( 30 );
            request.Response.AddCookie( new BrowserCookie
            {
                Name = CookieName,
                Path = "/",
                Secure = true,
                HttpOnly = true,
                IsEssential = true,
                SameSite = CookieSameSiteMode.Lax,
                Value = grant.Protect( RequestPurpose ),
                Expires = grant.Expires
            } );
            request.Response.SetHttpHeader( "Referrer-Policy", "no-referrer" );
            request.Response.SetHttpHeader( "Cache-Control", "no-store" );
            request.Response.RedirectToUrl( ContinueUrl( grant ) );
        }

        private static string ContinueUrl( Grant grant )
        {
            return $"{grant.Origin}{grant.Path}?DesktopSignIn={grant.Id:N}";
        }

        /// <summary>
        /// The chat page, explaining how to start again.
        /// </summary>
        private static string ExpiredUrl( string origin, string path )
        {
            return $"{origin}{path}?DesktopSignIn=expired";
        }

        private static Grant PendingRequest( RockRequestContext request, string id )
        {
            var grant = Read( request.GetCookieValue( CookieName ), RequestPurpose, request );
            return grant != null && grant.Id.ToString( "N" ) == id && grant.Path == request.RequestUri.AbsolutePath ? grant : null;
        }

        private static bool HasLogin( RockRequestContext request )
        {
            return ChatSessionHelper.MayUseChat( request )
                && CanContinue( request.PersonSession, new SecuritySettingsService().SecuritySettings );
        }

        /// <summary>
        /// A live request can resume after login. A stale tab should only explain how to start again.
        /// </summary>
        internal static bool NeedsLogin( RockRequestContext request, string id )
        {
            return PendingRequest( request, id ) != null && !HasLogin( request );
        }

        /// <summary>
        /// Only a real login gets an account name and a form bound to that session.
        /// </summary>
        internal static ChatShellInitializationBox Approval( RockRequestContext request, string id )
        {
            request.Response.SetHttpHeader( "Content-Security-Policy", "frame-ancestors 'none'" );
            request.Response.SetHttpHeader( "X-Frame-Options", "DENY" );
            request.Response.SetHttpHeader( "Referrer-Policy", "same-origin" );
            request.Response.SetHttpHeader( "Cache-Control", "no-store" );
            var box = new ChatShellInitializationBox();
            var grant = PendingRequest( request, id );
            if ( grant != null && HasLogin( request ) )
            {
                grant.Session = request.PersonSession.Guid;
                box.DesktopAccount = $"{request.CurrentPerson.FullName} ({request.CurrentUser.UserName})";
                box.DesktopPhotoUrl = request.CurrentPerson.PhotoId.HasValue ? request.CurrentPerson.PhotoUrl : null;
                box.DesktopRequestToken = grant.Protect( FormPurpose );
            }

            return box;
        }

        /// <summary>
        /// The approval still belongs to this browser's request and to the login on screen.
        /// </summary>
        private static bool IsCurrent( Grant grant, RockRequestContext request )
        {
            return grant.Deadline > DateTime.UtcNow && grant.Session == request.PersonSession?.Guid
                && grant.Id == Read( request.GetCookieValue( CookieName ), RequestPurpose, request )?.Id
                && HasLogin( request );
        }

        private static BrowserCookie LaunchCookie()
        {
            return new BrowserCookie
            {
                Name = LaunchCookieName,
                Path = LaunchPath,
                Secure = true,
                HttpOnly = true,
                IsEssential = true,
                SameSite = CookieSameSiteMode.Strict
            };
        }

        /// <summary>
        /// Checks Rock's protected form against the current login. Returns the launch address
        /// once approved, or the chat page when the person must sign in or start again.
        /// </summary>
        internal static Uri Open( RockRequestContext request, RockContext context, string token, bool switchAccount )
        {
            var grant = Read( token, FormPurpose, request );
            if ( grant == null )
            {
                return null;
            }

            if ( !IsCurrent( grant, request ) )
            {
                return new Uri( ExpiredUrl( grant.Origin, grant.Path ) );
            }

            if ( switchAccount )
            {
                new PersonSessionService( context ).SignOut( request );
                request.RegenerateBrowserSessionId();
                return new Uri( ContinueUrl( grant ) );
            }

            // The cookie holds the approval, not a code, so a logged cookie cannot be redeemed.
            grant.CodeId = Guid.NewGuid();
            grant.Expires = DateTime.UtcNow.AddSeconds( 60 );
            var cookie = LaunchCookie();
            cookie.Value = grant.Protect( LaunchPurpose );
            cookie.Expires = grant.Deadline;
            request.Response.AddCookie( cookie );
            return new Uri( grant.Origin + LaunchPath );
        }

        /// <summary>
        /// Spends the approval and issues the code, in the app's address and nowhere else.
        /// </summary>
        internal static Uri Launch( RockRequestContext request )
        {
            var token = request.GetCookieValue( LaunchCookieName );
            if ( token == null )
            {
                return null;
            }

            request.RemoveCookie( LaunchCookie() );
            var grant = Read( token, LaunchPurpose, request );
            if ( grant == null || !IsCurrent( grant, request ) )
            {
                return null;
            }

            var scheme = grant.IsTest ? "com.rockrms.chat.test" : "com.rockrms.chat";
            var state = grant.State;
            grant.Id = grant.CodeId;
            grant.State = null;
            grant.Path = null;
            grant.Expires = DateTime.UtcNow.AddSeconds( 60 );
            var code = grant.Protect( CodePurpose );
            return new Uri( $"{scheme}:/signed-in?code={Uri.EscapeDataString( code )}&state={Uri.EscapeDataString( state )}&site={Uri.EscapeDataString( grant.Origin )}" );
        }

        /// <summary>
        /// An empty Origin header counts as present.
        /// </summary>
        internal static bool IsAppRequest( bool hasOrigin, string mediaType )
        {
            return !hasOrigin && string.Equals( mediaType, "application/json", StringComparison.OrdinalIgnoreCase );
        }

        /// <summary>
        /// Checks the app's random secret against the browser's SHA-256 challenge.
        /// </summary>
        internal static bool IsProofValid( string verifier, string challenge, DateTime expires )
        {
            if ( expires <= DateTime.UtcNow || !IsRandomValue( verifier ) || !IsRandomValue( challenge ) )
            {
                return false;
            }

            using ( var sha = SHA256.Create() )
            {
                var expected = Convert.FromBase64String( challenge.Replace( '-', '+' ).Replace( '_', '/' ) + "=" );
                return Encryption.ConstantTimeEquals( sha.ComputeHash( Encoding.ASCII.GetBytes( verifier ) ), expected );
            }
        }

        /// <summary>
        /// The normal login checks apply again at redemption, even if the browser was signed in a moment ago.
        /// </summary>
        internal static bool CanContinue( PersonSession session, SecuritySettings settings )
        {
            return settings != null && ChatSessionHelper.MayUseChatSession( session, session?.UserLogin, session?.PersonAlias?.Person )
                && !session.IsImpersonated() && !PersonSessionService.IsUserLoginRevoked( session )
                && !PersonSessionService.IsRejectedByIssueDate( session, settings.RejectAuthenticationCookiesIssuedBefore )
                && session.UserLogin.EntityTypeId > 0 && session.UserLogin.IsPasswordChangeRequired != true
                && ( settings.RequireTwoFactorAuthenticationForAccountProtectionProfiles?.Contains( session.PersonAlias.Person.AccountProtectionProfile ) != true
                    || session.IsAccountProtectionTwoFactorRequirementSatisfied() );
        }

        /// <summary>
        /// Preserve the original authentication times, including the absence of a second factor.
        /// </summary>
        internal static void ApplyGrant( PersonSession desktop, PersonSession browser, Guid id )
        {
            desktop.Guid = id;
            desktop.IssuedDateTime = browser.IssuedDateTime;
            desktop.LastStepUpAuthenticationDateTime = browser.LastStepUpAuthenticationDateTime;
            desktop.LastMultiFactorAuthenticationDateTime = browser.LastMultiFactorAuthenticationDateTime;
            desktop.AdditionalSettingsJson = DesktopSettings;
        }

        /// <summary>
        /// The unique session Guid consumes a code on every web node before any cookie is written.
        /// </summary>
        internal static bool SignIn( RockRequestContext request, RockContext context, string code, string verifier )
        {
            var grant = Read( code, CodePurpose, request );
            if ( grant == null || !IsProofValid( verifier, grant.Challenge, grant.Deadline ) )
            {
                return false;
            }

            var sessions = new PersonSessionService( context );
            var browser = sessions.Queryable( "UserLogin,PersonAlias.Person" ).FirstOrDefault( s => s.Guid == grant.Session );
            if ( !CanContinue( browser, new SecuritySettingsService().SecuritySettings ) )
            {
                return false;
            }

            var desktop = sessions.StartComponentSession( request, browser.PersonAliasId, browser.UserLoginId.Value,
                browser.AuthenticationComponentId ?? browser.UserLogin.EntityTypeId.Value, isPersistent: true );
            ApplyGrant( desktop, browser, grant.Id );
            if ( grant.Deadline <= DateTime.UtcNow )
            {
                return false;
            }

            try
            {
                sessions.SignInWithSession( desktop, request );
            }
            catch ( DbUpdateException ex ) when ( PersonSessionService.IsUniqueConstraintViolation( ex ) )
            {
                return false;
            }

            UserLoginService.UpdateLastLogin( new UpdateLastLoginArgs { UserName = browser.UserLogin.UserName } );
            return true;
        }

        /// <summary>
        /// Ends every sign-in of a person, by whichever login: their desktop apps, their browsers and
        /// any other app signed in to Rock, the one that asks included.
        /// </summary>
        /// <param name="context">The context to save in.</param>
        /// <param name="personId">The person.</param>
        /// <remarks>
        /// A browser left signed in on a lost computer signs the desktop app in again with two clicks,
        /// so the app's sign-ins never end alone. Rock tells a browser's sign-in from a phone app's by
        /// nothing it stores, so both end. The one that asks ends as well, as Rock ends every session of
        /// a login it deletes. An integration's key, an email link, and an administrator who acts as
        /// this person are no sign-ins of theirs, and stay.
        /// </remarks>
        internal static void EndSignIns( RockContext context, int personId )
        {
            var sessions = new PersonSessionService( context ).Queryable()
                .Where( s => s.PersonAlias.PersonId == personId && s.IsActive
                    && ( s.CreationSource == PersonSessionCreationSource.Component || s.CreationSource == PersonSessionCreationSource.Legacy ) );
            foreach ( var session in sessions.ToList() )
            {
                session.IsActive = false;
            }

            context.SaveChanges();
        }
    }
}
