using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading.Tasks;
#if REVIEW_NETFRAMEWORK
using System.Web;
#endif

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Lava;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.Security
{
    /// <summary>
    /// Tests for <see cref="PersonTokenScope"/>.
    /// </summary>
    [TestClass]
    public class PersonTokenScopeTests
    {
        private static readonly Person _allowedPerson = new Person { Id = 1001 };

        private static readonly Person _otherPerson = new Person { Id = 1002 };

        private TestHelper.RockAppScope _appScope;

        /// <summary>
        /// Creates the application, which provides the encryption key on .NET.
        /// </summary>
        [TestInitialize]
        public void TestInitialize()
        {
            _appScope = TestHelper.CreateScopedRockApp();
        }

        /// <summary>
        /// Removes the application.
        /// </summary>
        [TestCleanup]
        public void TestCleanup()
        {
            _appScope?.Dispose();
        }

        [TestMethod]
        public void IsTokenAllowed_WithNoActiveScope_AllowsAnyone()
        {
            Assert.IsTrue( PersonTokenScope.IsTokenAllowed( _otherPerson.Id ) );
        }

        [TestMethod]
        public void IsTokenAllowed_InsideScope_AllowsOnlyTheScopedPerson()
        {
            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                Assert.IsTrue( PersonTokenScope.IsTokenAllowed( _allowedPerson.Id ) );
                Assert.IsFalse( PersonTokenScope.IsTokenAllowed( _otherPerson.Id ) );
            }
        }

        [TestMethod]
        public void IsTokenAllowed_InsideScopeForNullPerson_AllowsNoOne()
        {
            using ( PersonTokenScope.RestrictTo( null ) )
            {
                Assert.IsFalse( PersonTokenScope.IsTokenAllowed( _allowedPerson.Id ) );
            }
        }

        [TestMethod]
        public void IsTokenAllowed_AfterScopeIsDisposed_AllowsAnyoneAgain()
        {
            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                Assert.IsFalse( PersonTokenScope.IsTokenAllowed( _otherPerson.Id ) );
            }

            Assert.IsTrue( PersonTokenScope.IsTokenAllowed( _otherPerson.Id ) );
        }

        [TestMethod]
        public void IsTokenAllowed_InNestedScopes_AllowsOnlyPeopleEveryScopeAllows()
        {
            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                using ( PersonTokenScope.RestrictTo( _otherPerson ) )
                {
                    Assert.IsFalse( PersonTokenScope.IsTokenAllowed( _allowedPerson.Id ) );
                    Assert.IsFalse( PersonTokenScope.IsTokenAllowed( _otherPerson.Id ) );
                }

                Assert.IsTrue( PersonTokenScope.IsTokenAllowed( _allowedPerson.Id ) );
            }
        }

        [TestMethod]
        public async Task IsTokenAllowed_InTaskStartedInsideScope_HonorsTheScope()
        {
            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                var isAllowed = await Task.Run( () => PersonTokenScope.IsTokenAllowed( _otherPerson.Id ) );

                Assert.IsFalse( isAllowed );
            }
        }

        [TestMethod]
        public void Dispose_CalledAgainAfterANewerScopeBegins_LeavesTheNewerScopeActive()
        {
            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                var staleScope = PersonTokenScope.RestrictTo( _allowedPerson );
                staleScope.Dispose();

                using ( PersonTokenScope.RestrictTo( null ) )
                {
                    staleScope.Dispose();

                    Assert.IsFalse( PersonTokenScope.IsTokenAllowed( _allowedPerson.Id ) );
                }
            }
        }

        [TestMethod]
        public void ConfirmationCode_WithNoActiveScope_IsAvailable()
        {
            var userLogin = CreateUserLogin( _otherPerson.Id );

            Assert.IsFalse( string.IsNullOrEmpty( userLogin.ConfirmationCode ) );
            Assert.IsFalse( string.IsNullOrEmpty( userLogin.ConfirmationCodeEncoded ) );
        }

        [TestMethod]
        public void ConfirmationCode_InsideScope_IsAvailableOnlyForTheScopedPerson()
        {
            var allowedLogin = CreateUserLogin( _allowedPerson.Id );
            var otherLogin = CreateUserLogin( _otherPerson.Id );

            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                Assert.IsFalse( string.IsNullOrEmpty( allowedLogin.ConfirmationCode ) );
                Assert.IsFalse( string.IsNullOrEmpty( allowedLogin.ConfirmationCodeEncoded ) );
                Assert.IsNull( otherLogin.ConfirmationCode );
                Assert.IsNull( otherLogin.ConfirmationCodeEncoded );
            }

            Assert.IsFalse( string.IsNullOrEmpty( otherLogin.ConfirmationCode ) );
        }

        [TestMethod]
        public void ConfirmationCode_InsideScopeForLoginWithNoPerson_IsNull()
        {
            var userLogin = CreateUserLogin( null );

            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                Assert.IsNull( userLogin.ConfirmationCode );
            }

            Assert.IsFalse( string.IsNullOrEmpty( userLogin.ConfirmationCode ) );
        }

        [TestMethod]
        public void EncryptFilter_InsideScope_ReturnsNull()
        {
            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                Assert.IsNull( LavaFilters.Encrypt( "Text" ) );
            }

            Assert.AreEqual( "Text", Encryption.DecryptString( LavaFilters.Encrypt( "Text" ) ) );
        }

        [TestMethod]
        public void DecryptFilter_InsideScope_ReturnsNull()
        {
            var encryptedText = LavaFilters.Encrypt( "Text" );

            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                Assert.IsNull( LavaFilters.Decrypt( encryptedText ) );
            }

            Assert.AreEqual( "Text", LavaFilters.Decrypt( encryptedText ) );
        }

#if REVIEW_NETFRAMEWORK
        // The ReadCookie and Client filters are not implemented on .NET yet.
        [TestMethod]
        public void ReadCookieFilter_InsideScope_ReturnsNull()
        {
            var previousContext = HttpContext.Current;

            try
            {
                var request = new HttpRequest( string.Empty, "http://localhost/", string.Empty );
                request.Cookies.Add( new HttpCookie( "TestCookie", "TestValue" ) );
                HttpContext.Current = new HttpContext( request, new HttpResponse( TextWriter.Null ) );

                Assert.AreEqual( "TestValue", LavaFilters.ReadCookie( "TestCookie" ) );

                using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
                {
                    Assert.IsNull( LavaFilters.ReadCookie( "TestCookie" ) );
                }
            }
            finally
            {
                HttpContext.Current = previousContext;
            }
        }

        [TestMethod]
        public void ClientLoginFilter_InsideScope_ReturnsNull()
        {
            var previousContext = HttpContext.Current;

            try
            {
                var request = new HttpRequest( string.Empty, "http://localhost/", string.Empty );
                HttpContext.Current = new HttpContext( request, new HttpResponse( TextWriter.Null ) );
                HttpContext.Current.User = new GenericPrincipal( new GenericIdentity( "test" ), new string[0] );

                Assert.AreEqual( "test", LavaFilters.Client( "Global", "Login" ) );

                using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
                {
                    Assert.IsNull( LavaFilters.Client( "Global", "Login" ) );
                }
            }
            finally
            {
                HttpContext.Current = previousContext;
            }
        }
#endif

        [TestMethod]
        [DataRow( "ApiKey.StartsWith(\"a\")" )]
        [DataRow( "Password.Length > 0" )]
        [DataRow( "ApiKey != null" )]
        public void WhereFilter_InsideScope_RejectsStoredCredentials( string filter )
        {
            var userLogins = new List<UserLogin> { CreateCredentialedUserLogin() };

            Assert.AreEqual( 1, CountMatches( LavaFilters.Where( userLogins, filter ) ) );

            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                AssertWhereIsRejected( userLogins, filter );
            }
        }

        [TestMethod]
        public void WhereFilter_InsideScope_StillFiltersOtherMembers()
        {
            var userLogins = new List<UserLogin> { CreateCredentialedUserLogin() };

            using ( PersonTokenScope.RestrictTo( _allowedPerson ) )
            {
                Assert.AreEqual( 1, CountMatches( LavaFilters.Where( userLogins, "UserName == \"test\"" ) ) );
                Assert.AreEqual( 0, CountMatches( LavaFilters.Where( userLogins, "UserName == \"other\"" ) ) );
            }
        }

        private static void AssertWhereIsRejected( List<UserLogin> userLogins, string filter )
        {
            string message = null;

            try
            {
                LavaFilters.Where( userLogins, filter );
            }
            catch ( Exception ex )
            {
                message = ex.Message;
            }

            Assert.IsNotNull( message, "The filter was not rejected." );
            Assert.IsTrue( message.Contains( "can not be used in an entity search" ), message );
        }

        private static UserLogin CreateCredentialedUserLogin()
        {
            return new UserLogin { Id = 1, UserName = "test", ApiKey = "abc", Password = "def" };
        }

        private static int CountMatches( object result )
        {
            return ( ( IEnumerable ) result ).Cast<object>().Count();
        }

        private static UserLogin CreateUserLogin( int? personId )
        {
            return new UserLogin { Id = 1, UserName = "test", PersonId = personId };
        }
    }
}
