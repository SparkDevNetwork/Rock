using System;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Http;
using System.Web.Http.Controllers;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Data;
using Rock.Model;
using Rock.Rest.Controllers;
using Rock.Tests.Shared;
using Rock.Tests.Shared.TestFramework;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Rest.ControllersTests
{
    [TestClass]
    public class AuthControllerTests : DatabaseTestsBase
    {
        private const string InvalidCredentialsMessage = "Invalid user name or password.";
        private const string TestPassword = "Correct-Password-1";

        [TestMethod]
        public async Task PinAuthenticationShouldFail()
        {
            var message = await GetLoginErrorMessageAsync( "7777", "7777" );

            Assert.That.AreEqual( InvalidCredentialsMessage, message );
        }

        [TestMethod]
        public async Task UnknownUsernameShouldReturnInvalidCredentials()
        {
            var message = await GetLoginErrorMessageAsync( $"no-such-user-{Guid.NewGuid():N}", "anything" );

            Assert.That.AreEqual( InvalidCredentialsMessage, message );
        }

        [TestMethod]
        public async Task WrongPasswordShouldReturnInvalidCredentials()
        {
            await WithTestLoginAsync( isConfirmed: true, isLockedOut: false, async userName =>
            {
                var message = await GetLoginErrorMessageAsync( userName, "Wrong-Password-1" );

                Assert.That.AreEqual( InvalidCredentialsMessage, message );
            } );
        }

        [TestMethod]
        public async Task UnconfirmedAccountWithWrongPasswordShouldReturnInvalidCredentials()
        {
            await WithTestLoginAsync( isConfirmed: false, isLockedOut: false, async userName =>
            {
                var message = await GetLoginErrorMessageAsync( userName, "Wrong-Password-1" );

                Assert.That.AreEqual( InvalidCredentialsMessage, message );
            } );
        }

        [TestMethod]
        public async Task UnconfirmedAccountWithCorrectPasswordShouldReturnNotConfirmed()
        {
            await WithTestLoginAsync( isConfirmed: false, isLockedOut: false, async userName =>
            {
                var message = await GetLoginErrorMessageAsync( userName, TestPassword );

                Assert.That.AreEqual( "Account is not confirmed.", message );
            } );
        }

        [TestMethod]
        public async Task LockedOutAccountShouldReturnLockedOut()
        {
            await WithTestLoginAsync( isConfirmed: true, isLockedOut: true, async userName =>
            {
                var message = await GetLoginErrorMessageAsync( userName, TestPassword );

                Assert.That.AreEqual( "Account is locked out.", message );
            } );
        }

        /// <summary>
        /// Calls the Login endpoint and returns the error message from the
        /// 401 response it throws.
        /// </summary>
        private static async Task<string> GetLoginErrorMessageAsync( string userName, string password )
        {
            var exception = Assert.That.ThrowsException<HttpResponseException>( () =>
            {
                var controller = new AuthController
                {
                    Request = new HttpRequestMessage(),
                    RequestContext = new HttpRequestContext()
                };

                controller.Login( new Rock.Security.LoginParameters
                {
                    Username = userName,
                    Password = password
                } );
            } );

            var responseContent = await exception.Response.Content.ReadAsStringAsync();
            var error = responseContent.FromJsonOrThrow<HttpError>();

            return error.Message;
        }

        /// <summary>
        /// Creates a database login for the admin person, runs the test with its
        /// username and then deletes the login.
        /// </summary>
        private static async Task WithTestLoginAsync( bool isConfirmed, bool isLockedOut, Func<string, Task> test )
        {
            var userName = $"auth-test-{Guid.NewGuid():N}";
            int userLoginId;

            using ( var rockContext = new RockContext() )
            {
                // Every Rock database starts with the "admin" login, so use its person.
                var person = new UserLoginService( rockContext ).GetByUserName( "admin" ).Person;
                var databaseEntityTypeId = EntityTypeCache.Get( Rock.SystemGuid.EntityType.AUTHENTICATION_DATABASE.AsGuid() ).Id;

                var userLogin = UserLoginService.Create( rockContext,
                    person,
                    AuthenticationServiceType.Internal,
                    databaseEntityTypeId,
                    userName,
                    TestPassword,
                    isConfirmed );

                userLogin.IsLockedOut = isLockedOut;
                rockContext.SaveChanges();

                userLoginId = userLogin.Id;
            }

            try
            {
                await test( userName );
            }
            finally
            {
                using ( var rockContext = new RockContext() )
                {
                    var userLoginService = new UserLoginService( rockContext );
                    var userLogin = userLoginService.Get( userLoginId );

                    if ( userLogin != null )
                    {
                        userLoginService.Delete( userLogin );
                        rockContext.SaveChanges();
                    }
                }
            }
        }
    }
}
