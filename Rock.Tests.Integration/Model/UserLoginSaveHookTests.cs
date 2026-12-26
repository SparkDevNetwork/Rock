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
using System.Data.Entity;
using System.Linq;

#if NET
using Microsoft.EntityFrameworkCore;
#endif
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Model;

/// <summary>
/// Full integration tests for deleting a <see cref="UserLogin"/>. These verify
/// that the <c>UserLogin.SaveHook</c> ends the login's sessions in the same
/// transaction as the delete, which depends on the real save pipeline and the
/// <c>ON DELETE SET NULL</c> foreign key.
/// </summary>
[TestClass]
public class UserLoginSaveHookTests : DatabaseTestsBase
{
    /// <summary>
    /// Deleting a login ends its active sessions and leaves every other
    /// session alone.
    /// </summary>
    /// <param name="isSessionTracked">Whether the context that deletes the login has already loaded the sessions.</param>
    [TestMethod]
    [IsolatedTestDatabase]
    [DataRow( false )]
    [DataRow( true )]
    public void Delete_EndsOnlyTheActiveSessionsOfTheLogin( bool isSessionTracked )
    {
        var (userLoginId, personAliasId) = CreateUserLogin();
        var (otherUserLoginId, _) = CreateUserLogin();

        var componentGuid = AddSession( personAliasId, userLoginId, PersonSessionCreationSource.Component );
        var apiKeyGuid = AddSession( personAliasId, userLoginId, PersonSessionCreationSource.ApiKey );
        var endedGuid = AddSession( personAliasId, userLoginId, PersonSessionCreationSource.Component, isActive: false );
        var otherLoginGuid = AddSession( personAliasId, otherUserLoginId, PersonSessionCreationSource.Component );
        var userTokenGuid = AddSession( personAliasId, null, PersonSessionCreationSource.UserToken );
        var endedDateTime = GetSession( endedGuid ).InactiveDateTime;

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            if ( isSessionTracked )
            {
                var trackedSessions = new PersonSessionService( rockContext ).Queryable().Where( s => s.UserLoginId == userLoginId ).ToList();
                Assert.HasCount( 3, trackedSessions );
            }

            var userLoginService = new UserLoginService( rockContext );
            userLoginService.Delete( userLoginService.Get( userLoginId ) );
            rockContext.SaveChanges();

            Assert.IsNull( userLoginService.Get( userLoginId ) );
        }

        foreach ( var guid in new[] { componentGuid, apiKeyGuid } )
        {
            var session = GetSession( guid );

            Assert.IsFalse( session.IsActive, $"The {session.CreationSource} session must end with its login." );
            Assert.IsNotNull( session.InactiveDateTime, "InactiveDateTime must be stamped when the session ends." );
            Assert.IsNull( session.UserLoginId );
        }

        Assert.AreEqual( endedDateTime, GetSession( endedGuid ).InactiveDateTime, "A session that had already ended must keep its original end time." );
        Assert.IsTrue( GetSession( otherLoginGuid ).IsActive, "A session of another login must stay active." );
        Assert.IsTrue( GetSession( userTokenGuid ).IsActive, "A session without a login must stay active." );
    }

    /// <summary>
    /// The sessions are ended in the same transaction as the delete, so a
    /// delete that fails leaves them active.
    /// </summary>
    [TestMethod]
    [IsolatedTestDatabase]
    public void Delete_WhenSaveFails_LeavesSessionsActive()
    {
        var (userLoginId, personAliasId) = CreateUserLogin();
        var sessionGuid = AddSession( personAliasId, userLoginId, PersonSessionCreationSource.Component );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            var userLoginService = new UserLoginService( rockContext );
            userLoginService.Delete( userLoginService.Get( userLoginId ) );

            // The unknown person alias violates a foreign key, which fails the whole save.
            rockContext.Set<PersonSession>().Add( BuildSession( int.MaxValue, null, PersonSessionCreationSource.UserToken ) );

            Assert.Throws<Exception>( () => rockContext.SaveChanges() );
        }

        var session = GetSession( sessionGuid );

        Assert.IsTrue( session.IsActive );
        Assert.IsNull( session.InactiveDateTime );
        Assert.AreEqual( userLoginId, session.UserLoginId );
    }

    #region Support Methods

    /// <summary>
    /// Creates a person with a confirmed database login.
    /// </summary>
    /// <returns>The identifier of the login and of the person's primary alias.</returns>
    private static (int UserLoginId, int PersonAliasId) CreateUserLogin()
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var personGuid = Guid.NewGuid();
        var person = new Person
        {
            FirstName = "UserLoginSaveHookTest",
            LastName = personGuid.ToString(),
            Guid = personGuid,
        };
        PersonService.SaveNewPerson( person, rockContext );

        var userLogin = new UserLogin
        {
            UserName = $"ultest-{personGuid}",
            PersonId = person.Id,
            EntityTypeId = EntityTypeCache.Get( Rock.SystemGuid.EntityType.AUTHENTICATION_DATABASE ).Id,
            IsConfirmed = true,
        };
        new UserLoginService( rockContext ).Add( userLogin );
        rockContext.SaveChanges();

        var personAliasId = new PersonAliasService( rockContext ).GetPrimaryAliasId( person.Id );
        Assert.IsNotNull( personAliasId, "Seeded person must have a primary alias." );

        return (userLogin.Id, personAliasId.Value);
    }

    /// <summary>
    /// Saves a new session in its own context.
    /// </summary>
    /// <returns>The unique identifier of the session.</returns>
    private static Guid AddSession( int personAliasId, int? userLoginId, PersonSessionCreationSource creationSource, bool isActive = true )
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        var session = BuildSession( personAliasId, userLoginId, creationSource );
        session.IsActive = isActive;
        rockContext.Set<PersonSession>().Add( session );
        rockContext.SaveChanges();

        return session.Guid;
    }

    /// <summary>
    /// Builds an active session that has not been saved.
    /// </summary>
    private static PersonSession BuildSession( int personAliasId, int? userLoginId, PersonSessionCreationSource creationSource )
    {
        return new PersonSession
        {
            Guid = Guid.NewGuid(),
            PersonAliasId = personAliasId,
            UserLoginId = userLoginId,
            CreationSource = creationSource,
            IsActive = true,
            IssuedDateTime = RockDateTime.Now,
            LastActivityDateTime = RockDateTime.Now,
        };
    }

    /// <summary>
    /// Reads a session from the database in its own context.
    /// </summary>
    private static PersonSession GetSession( Guid guid )
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        return rockContext.Set<PersonSession>().AsNoTracking().Single( s => s.Guid == guid );
    }

    #endregion Support Methods
}
