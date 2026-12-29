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
using System.Linq;
using System.Threading;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Bus;
using Rock.Configuration;
using Rock.Data;
#if NET
using Rock.Enums.Crm;
using Rock.Enums.Security;
#endif
using Rock.Model;
using Rock.Security;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Utility.Enums;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Core.Model;

/// <summary>
/// Tests for <see cref="PersonService"/> that write to the database, so each
/// one gets its own. Do not add data in [ClassInitialize] here, because an
/// isolated test starts from the original database image and would lose it.
/// </summary>
[TestClass]
[TestCategory( "Core.Crm.Person" )]
[IsolatedTestDatabase]
public class PersonServiceIsolatedTests : DatabaseTestsBase
{
    [TestMethod]
    [DataRow( "PrimaryEmailLow@test.test", AccountProtectionProfile.Low )]
    [DataRow( "PrimaryEmailMedium@test.test", AccountProtectionProfile.Medium )]
    [DataRow( "PrimaryEmailHigh@test.test", AccountProtectionProfile.High )]
    [DataRow( "PrimaryEmailExtreme@test.test", AccountProtectionProfile.Extreme )]
    public void PersonWithPrimaryEmailShouldHandleAccountProtectionProfileCorrectly( string emailSearch, AccountProtectionProfile accountProtectionProfile )
    {
        var personGuid = Guid.NewGuid();
        CreatePersonWithPrimaryEmailAndProtectionProfile( personGuid, emailSearch, accountProtectionProfile );

        if ( !RockMessageBus.IsRockStarted )
        {
            RockMessageBus.IsRockStarted = true;
            RockMessageBus.StartAsync().Wait();
        }

        var securitySettingService = new SecuritySettingsService();
        securitySettingService.SecuritySettings.AccountProtectionProfilesForDuplicateDetectionToIgnore = new List<AccountProtectionProfile>();
        securitySettingService.Save();

        // Give time for cache to update.
        Thread.Sleep( 50 );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            var personService = new PersonService( rockContext );
            var person = personService.Get( personGuid );

            var personMatchQuery = new PersonService.PersonMatchQuery( person.FirstName, person.LastName, emailSearch, null )
            {
                MobilePhone = null,
                Gender = person.Gender,
                BirthDate = person.BirthDate,
                SuffixValueId = person.SuffixValueId
            };

            var foundPerson = personService.FindPerson( personMatchQuery, false );
            Assert.IsNotNull( foundPerson );
        }

        securitySettingService.SecuritySettings.AccountProtectionProfilesForDuplicateDetectionToIgnore = new List<AccountProtectionProfile> { accountProtectionProfile };
        securitySettingService.Save();

        // Give time for cache to update.
        Thread.Sleep( 50 );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            var personService = new PersonService( rockContext );
            var person = personService.Get( personGuid );

            var personMatchQuery = new PersonService.PersonMatchQuery( person.FirstName, person.LastName, emailSearch, null )
            {
                MobilePhone = null,
                Gender = person.Gender,
                BirthDate = person.BirthDate,
                SuffixValueId = person.SuffixValueId
            };

            var foundPerson = personService.FindPerson( personMatchQuery, false );
            Assert.IsNull( foundPerson );
        }
    }

    [TestMethod]
    public void ShouldAssignAppropriateValueToAgeClassification()
    {
        var rockContext = RockApp.Current.CreateRockContext();
        var personService = new PersonService( rockContext );

        var personTurnedAdult = new Person
        {
            FirstName = "Adult",
            LastName = "AgeClassificationTest",
            AgeClassification = AgeClassification.Child,
            IsLockedAsChild = false
        };
        personTurnedAdult.SetBirthDate( RockDateTime.Now.AddYears( -20 ) );

        // Adult locked as child
        var adultLockedAsChild = new Person
        {
            FirstName = "AdultLockedAsChild",
            LastName = "AgeClassificationTest",
            AgeClassification = AgeClassification.Child,
            IsLockedAsChild = true
        };
        adultLockedAsChild.SetBirthDate( RockDateTime.Now.AddYears( -20 ) );

        // Person without birthday
        var personWithoutBirthday = new Person
        {
            FirstName = "PersonWithoutBirthday",
            LastName = "AgeClassificationTest"
        };
        personWithoutBirthday.SetBirthDate( null );

        var personWithUnkownAgeClassificiationLockedAsChild = new Person
        {
            FirstName = "PersonWithoutBirthday",
            LastName = "AgeClassificationTest",
            AgeClassification = AgeClassification.Unknown,
            IsLockedAsChild = true
        };

        var personWithoutFamilyOrBirthday = new Person
        {
            FirstName = "PersonWithoutFamilyOrBirthday",
            LastName = "AgeClassificationTest",
            AgeClassification = AgeClassification.Unknown,
            IsLockedAsChild = true // locking the person as child so that the Age Classification does not change While being inserted into database
        };
        personWithoutFamilyOrBirthday.SetBirthDate( null );

        PersonService.SaveNewPerson( personTurnedAdult, rockContext );
        PersonService.SaveNewPerson( adultLockedAsChild, rockContext );
        PersonService.SaveNewPerson( personWithoutBirthday, rockContext );
        PersonService.SaveNewPerson( personWithUnkownAgeClassificiationLockedAsChild, rockContext );

        Group familyGroup = PersonService.SaveNewPerson( personWithoutFamilyOrBirthday, rockContext );
        GroupMemberService groupMemberService = new GroupMemberService( rockContext );
        groupMemberService.Delete( groupMemberService.Queryable().Where( gm => gm.PersonId == personWithoutFamilyOrBirthday.Id && gm.GroupId == familyGroup.Id ).First() ); // remove from family
        personService.Queryable()
            .Where( p => p.Id == personWithoutFamilyOrBirthday.Id )
            .First().IsLockedAsChild = false; // reset the locking as Child that was done to prevent changes to AgeClassification attribute of the person on being saved to the database.
        rockContext.SaveChanges();

        PersonService.UpdatePersonAgeClassificationAll( rockContext );
        rockContext.SaveChanges();

        var personTurnedAdultFromDatabaseAgeClassification = personService.Queryable()
            .Where( p => p.Id == personTurnedAdult.Id )
            .Select( p => p.AgeClassification )
            .First();
        var adultLockedAsChildFromDatabaseAgeClassification = personService.Queryable()
            .Where( p => p.Id == adultLockedAsChild.Id )
            .Select( p => p.AgeClassification )
            .First();
        var personWithoutBirthdayFromDatabaseAgeClassification = personService.Queryable()
            .Where( p => p.Id == personWithoutBirthday.Id )
            .Select( p => p.AgeClassification )
            .First();
        var personWithUnkownAgeClassificiationLockedAsChildAgeClassification = personService.Queryable()
            .Where( p => p.Id == personWithUnkownAgeClassificiationLockedAsChild.Id )
            .Select( p => p.AgeClassification )
            .First();
        var personWithoutFamilyOrBirthdayAgeClassification = personService.Queryable()
            .Where( p => p.Id == personWithoutFamilyOrBirthday.Id )
            .Select( p => p.AgeClassification )
            .First();

        // Assertions

        Assert.AreEqual( AgeClassification.Adult, personTurnedAdultFromDatabaseAgeClassification, "Age Classification of adult person should be set to Adult" );
        Assert.AreEqual( AgeClassification.Child, adultLockedAsChildFromDatabaseAgeClassification, "Age Classification of adult person locked as child should not be set to Adult" );
        Assert.AreEqual( AgeClassification.Adult, personWithoutBirthdayFromDatabaseAgeClassification,
            "Age Classification of person without birthday but is not a child in any family should be set to Adult" );
        Assert.AreEqual( AgeClassification.Unknown, personWithUnkownAgeClassificiationLockedAsChildAgeClassification,
            "Age Classification of person without age classification but locked as child should not be altered" );
        Assert.AreEqual( AgeClassification.Unknown, personWithoutFamilyOrBirthdayAgeClassification, "Age Classification of person without age or family should be set to Unknown" );
    }

    /// <summary>
    /// Adds a person with the email address and account protection profile.
    /// </summary>
    private static void CreatePersonWithPrimaryEmailAndProtectionProfile( Guid guid, string email, AccountProtectionProfile accountProtectionProfile )
    {
        var rockContext = RockApp.Current.CreateRockContext();

        var person = new Person()
        {
            RecordTypeValueId = DefinedValueCache.GetId( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() ),
            FirstName = "I Have A",
            LastName = "CommonLastName",
            Guid = guid,
            Email = email,
            AccountProtectionProfile = accountProtectionProfile
        };

        PersonService.SaveNewPerson( person, rockContext );
    }
}
