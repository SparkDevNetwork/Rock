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
using System.Text.RegularExpressions;

using Rock.Data;
using Rock.Enums.Net;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.ViewModels.Blocks.Communication.Chat.ChatShell;

namespace Rock.Communication.Chat.Platform.Session
{
    /// <summary>
    /// Binds browser approval to the login on screen and the app that started the request.
    /// Only the redirect contains a redeemable code.
    /// </summary>
    internal static class ChatDesktopSignInHelper
    {
        internal const string ChatBlockTypeGuid = "079E31A8-F2EF-4A1B-A0F7-23AA0E28CF90";
        private const string CookieName = "__Host-RockChatDesktop";
        private const string RequestPurpose = "Rock.Chat.Desktop.Request";
        private const string FormPurpose = "Rock.Chat.Desktop.Form";
        private const string CodePurpose = "Rock.Chat.Desktop.Code";
        private const string DesktopSettings = "{\"IsChatDesktop\":true}";

        // Separate encryption purposes keep the cookie, form and code non-interchangeable.
        private sealed class Grant
        {
            public Guid Id { get; set; }
            public Guid Session { get; set; }
            public string Origin { get; set; }
            public string Path { get; set; }
            public string State { get; set; }
            public string Challenge { get; set; }
            public bool IsTest { get; set; }
            public DateTime Expires { get; set; }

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

            var json = Encryption.DecryptStringForPurpose( token, purpose );
            var grant = json == null ? null : JsonSerializer.Deserialize<Grant>( json );
            return grant != null && grant.Expires > RockDateTime.Now && grant.Origin == Origin( request ) ? grant : null;
        }

        private static string Origin( RockRequestContext request )
        {
            return request.RequestUri.Scheme == Uri.UriSchemeHttps
                ? request.RequestUri.GetLeftPart( UriPartial.Authority )
                : null;
        }

        private static bool IsRandomValue( string value )
        {
            return value?.Length == 43 && Regex.IsMatch( value, @"\A[A-Za-z0-9_-]{42}[AEIMQUYcgkosw048]\z" );
        }

        /// <summary>
        /// Remove the state before Rock creates login return URLs or records a page view.
        /// The public request id alone cannot authorize the form or recover the state.
        /// </summary>
        internal static void Begin( RockRequestContext request )
        {
            var state = request.QueryString["DesktopState"];
            var challenge = request.QueryString["DesktopChallenge"];
            var origin = Origin( request );
            if ( origin == null || !IsRandomValue( state ) || !IsRandomValue( challenge ) )
            {
                return;
            }

            var grant = new Grant
            {
                Id = Guid.NewGuid(),
                State = state,
                Challenge = challenge,
                IsTest = request.QueryString["DesktopTest"] == "1",
                Origin = origin,
                Path = request.RequestUri.AbsolutePath,
                Expires = RockDateTime.Now.AddMinutes( 30 )
            };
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
        /// Only a real login gets an account name and a form bound to that session.
        /// </summary>
        internal static ChatShellInitializationBox Approval( RockRequestContext request, string id )
        {
            request.Response.SetHttpHeader( "Content-Security-Policy", "frame-ancestors 'none'" );
            request.Response.SetHttpHeader( "X-Frame-Options", "DENY" );
            request.Response.SetHttpHeader( "Referrer-Policy", "same-origin" );
            request.Response.SetHttpHeader( "Cache-Control", "no-store" );
            var box = new ChatShellInitializationBox { IsDesktopSignIn = true };
            var grant = Read( request.GetCookieValue( CookieName ), RequestPurpose, request );
            if ( grant != null && grant.Id.ToString( "N" ) == id && grant.Path == request.RequestUri.AbsolutePath
                && ChatSessionHelper.MayUseChat( request )
                && CanContinue( request.PersonSession, new SecuritySettingsService().SecuritySettings ) )
            {
                grant.Session = request.PersonSession.Guid;
                box.DesktopAccount = $"{request.CurrentPerson.FullName} ({request.CurrentUser.UserName})";
                box.DesktopRequestToken = grant.Protect( FormPurpose );
            }

            return box;
        }

        /// <summary>
        /// Checks Rock's protected form against the current login before issuing a code.
        /// </summary>
        internal static Uri Open( RockRequestContext request, RockContext context, string token, bool switchAccount )
        {
            var grant = Read( token, FormPurpose, request );
            if ( grant == null || grant.Session != request.PersonSession?.Guid
                || grant.Id != Read( request.GetCookieValue( CookieName ), RequestPurpose, request )?.Id
                || !ChatSessionHelper.MayUseChat( request )
                || !CanContinue( request.PersonSession, new SecuritySettingsService().SecuritySettings ) )
            {
                return null;
            }

            if ( switchAccount )
            {
                new PersonSessionService( context ).SignOut( request );
                request.RegenerateBrowserSessionId();
                return new Uri( ContinueUrl( grant ) );
            }

            var scheme = grant.IsTest ? "com.rockrms.chat.test" : "com.rockrms.chat";
            var state = grant.State;
            grant.Id = Guid.NewGuid();
            grant.State = null;
            grant.Path = null;
            grant.Expires = RockDateTime.Now.AddSeconds( 60 );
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
            if ( expires <= RockDateTime.Now || !IsRandomValue( verifier ) || !IsRandomValue( challenge ) )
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
            if ( grant == null || !IsProofValid( verifier, grant.Challenge, grant.Expires ) )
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
            if ( grant.Expires <= RockDateTime.Now )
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
        /// End only desktop sessions, including those using another login for this person.
        /// </summary>
        internal static void EndSignIns( RockContext context, int personId )
        {
            var sessions = new PersonSessionService( context ).Queryable()
                .Where( s => s.PersonAlias.PersonId == personId && s.IsActive && s.AdditionalSettingsJson == DesktopSettings );
            foreach ( var session in sessions.ToList() )
            {
                session.IsActive = false;
            }

            context.SaveChanges();
        }
    }
}
