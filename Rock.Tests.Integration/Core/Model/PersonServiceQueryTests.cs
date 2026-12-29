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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
#if NET
using Rock.Enums.Crm;
using Rock.Enums.Group;
#endif
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Core.Model;

/// <summary>
/// Tests the family queries and the updates of every person in
/// <see cref="PersonService"/>, which are written differently for each
/// framework. They change data, so each one gets its own database.
/// </summary>
[TestClass]
[TestCategory( "Core.Crm.Person" )]
[IsolatedTestDatabase]
public class PersonServiceQueryTests : DatabaseTestsBase
{
    #region Families

    [TestMethod]
    [DataRow( false, false, "Second,First" )]
    [DataRow( false, true, "Second,First,Deceased" )]
    [DataRow( true, false, "Self,Second,Self,First" )]
    public void GetGroupMembers_ReturnsMembersOfEveryFamilyInOrder( bool includeSelf, bool includeDeceased, string expectedNames )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var familyTypeId = GroupTypeCache.GetFamilyGroupType().Id;
        var otherTypeId = GroupTypeCache.Get( SystemGuid.GroupType.GROUPTYPE_SMALL_GROUP ).Id;
        var self = AddPerson( rockContext, "Self" );
        var first = AddPerson( rockContext, "First" );
        var second = AddPerson( rockContext, "Second" );
        var deceased = AddPerson( rockContext, "Deceased", isDeceased: true );
        var stranger = AddPerson( rockContext, "Stranger" );

        // The family added last is the one this person puts first.
        AddGroup( rockContext, familyTypeId, (self, 2), (first, null), (deceased, null) );
        AddGroup( rockContext, familyTypeId, (self, 1), (second, null) );
        AddGroup( rockContext, otherTypeId, (self, 0), (stranger, null) );

        var members = new PersonService( rockContext )
            .GetGroupMembers( familyTypeId, self.Id, includeSelf, includeDeceased )
            .ToList();

        // Only the order of the families is defined, so sort within each one.
        var names = members
            .Select( m => m.GroupId )
            .Distinct()
            .SelectMany( groupId => members.Where( m => m.GroupId == groupId ).OrderBy( m => m.Person.FirstName != "Self" ).ThenByDescending( m => m.Person.FirstName ) )
            .Select( m => m.Person.FirstName );

        Assert.AreEqual( expectedNames, string.Join( ",", names ) );
    }

    [TestMethod]
    public void GetSpouse_WithTwoMatches_ReturnsClosestInAge()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var husband = AddPerson( rockContext, "Husband", Gender.Male, birthYear: 1980 );
        var olderMatch = AddPerson( rockContext, "Older", Gender.Female, birthYear: 1950 );
        var closestMatch = AddPerson( rockContext, "Closest", Gender.Female, birthYear: 1981 );

        AddGroup( rockContext, GroupTypeCache.GetFamilyGroupType().Id, (husband, null), (olderMatch, null), (closestMatch, null) );

        var spouse = new PersonService( rockContext ).GetSpouse( husband );

        Assert.AreEqual( "Closest", spouse?.FirstName );
    }

    #endregion

    #region Updates of Every Person

    [TestMethod]
    public void UpdateGivingId_ReplacesWrongValue()
    {
        var personId = AddPersonWithWrongValue( "[GivingId] = 'wrong'" );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            PersonService.UpdateGivingId( personId, rockContext );
        }

        Assert.AreEqual( $"P{personId}", GetPerson( personId ).GivingId );
    }

    [TestMethod]
    public void UpdateGivingIdAll_ReplacesWrongValue()
    {
        var personId = AddPersonWithWrongValue( "[GivingId] = 'wrong'" );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            PersonService.UpdateGivingIdAll( rockContext );
        }

        Assert.AreEqual( $"P{personId}", GetPerson( personId ).GivingId );
    }

    [TestMethod]
    public void UpdateGivingLeaderIdAll_ReplacesWrongValue()
    {
        var personId = AddPersonWithWrongValue( "[GivingLeaderId] = 0" );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            PersonService.UpdateGivingLeaderIdAll( rockContext );
        }

        Assert.AreEqual( personId, GetPerson( personId ).GivingLeaderId );
    }

    [TestMethod]
    public void UpdatePrimaryFamilyAll_ReplacesMissingValue()
    {
        var personId = AddPersonWithWrongValue( "[PrimaryFamilyId] = NULL" );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            PersonService.UpdatePrimaryFamilyAll( rockContext );
        }

        var primaryFamily = GetPerson( personId ).PrimaryFamily;

        Assert.IsNotNull( primaryFamily );
        Assert.IsTrue( primaryFamily.Members.Any( m => m.PersonId == personId ) );
    }

    [TestMethod]
    public void UpdateBirthDateAll_ReplacesWrongValue()
    {
        var personId = AddPersonWithWrongValue( "[BirthDate] = '2001-02-03'" );

        PersonService.UpdateBirthDateAll();

        // The property is calculated from the year, month and day, so read the
        // column itself.
        var birthDate = DbService.ExecuteScalar( $"SELECT [BirthDate] FROM [Person] WHERE [Id] = {personId}" );

        Assert.AreEqual( new DateTime( 1980, 6, 15 ), birthDate );
    }

    #endregion

    #region Support Methods

    /// <summary>
    /// Adds a person in a family and then changes a column without the checks
    /// that would normally keep it correct.
    /// </summary>
    /// <param name="assignment">The SQL that sets the column.</param>
    /// <returns>The identifier of the person.</returns>
    private static int AddPersonWithWrongValue( string assignment )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var person = AddPerson( rockContext, "Wrong" );

        AddGroup( rockContext, GroupTypeCache.GetFamilyGroupType().Id, (person, null) );

        var changedCount = DbService.ExecuteCommand( $"UPDATE [Person] SET {assignment} WHERE [Id] = {person.Id}" );

        Assert.AreEqual( 1, changedCount );

        return person.Id;
    }

    /// <summary>
    /// Reads a person from the database.
    /// </summary>
    /// <param name="personId">The identifier of the person.</param>
    /// <returns>The person.</returns>
    private static Person GetPerson( int personId )
    {
        return new PersonService( RockApp.Current.CreateRockContext() ).Get( personId );
    }

    /// <summary>
    /// Adds a married person who is not in a family.
    /// </summary>
    /// <param name="rockContext">The database context.</param>
    /// <param name="firstName">The first name.</param>
    /// <param name="gender">The gender.</param>
    /// <param name="birthYear">The year of birth.</param>
    /// <param name="isDeceased">Whether the person has died.</param>
    /// <returns>The new person.</returns>
    private static Person AddPerson( RockContext rockContext, string firstName, Gender gender = Gender.Male, int birthYear = 1980, bool isDeceased = false )
    {
        var person = new Person
        {
            FirstName = firstName,
            LastName = "Querytest",
            Gender = gender,
            RecordTypeValueId = DefinedValueCache.GetId( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() ),
            RecordStatusValueId = DefinedValueCache.GetId( ( isDeceased ? SystemGuid.DefinedValue.PERSON_RECORD_STATUS_INACTIVE : SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE ).AsGuid() ),
            MaritalStatusValueId = DefinedValueCache.GetId( SystemGuid.DefinedValue.PERSON_MARITAL_STATUS_MARRIED.AsGuid() )
        };

        // The save hook sets IsDeceased from the reason.
        if ( isDeceased )
        {
            person.RecordStatusReasonValueId = DefinedValueCache.GetId( SystemGuid.DefinedValue.PERSON_RECORD_STATUS_REASON_DECEASED.AsGuid() );
        }

        person.SetBirthDate( new DateTime( birthYear, 6, 15 ) );

        new PersonService( rockContext ).Add( person );
        rockContext.SaveChanges();

        return person;
    }

    /// <summary>
    /// Adds a group. Members of a family are added as adults.
    /// </summary>
    /// <param name="rockContext">The database context.</param>
    /// <param name="groupTypeId">The identifier of the group type.</param>
    /// <param name="members">The people to add, and where each one puts this group among their own groups.</param>
    private static void AddGroup( RockContext rockContext, int groupTypeId, params (Person Person, int? GroupOrder)[] members )
    {
        var groupType = GroupTypeCache.Get( groupTypeId );
        var adultRoleGuid = SystemGuid.GroupRole.GROUPROLE_FAMILY_MEMBER_ADULT.AsGuid();
        var role = groupType.Roles.FirstOrDefault( r => r.Guid == adultRoleGuid ) ?? groupType.Roles.First();
        var group = new Group
        {
            Name = "Query Test",
            GroupTypeId = groupTypeId,
            Members = new List<GroupMember>()
        };

        foreach ( var member in members )
        {
            group.Members.Add( new GroupMember
            {
                PersonId = member.Person.Id,
                GroupRoleId = role.Id,
                GroupTypeId = groupTypeId,
                GroupMemberStatus = GroupMemberStatus.Active,
                GroupOrder = member.GroupOrder
            } );
        }

        new GroupService( rockContext ).Add( group );
        rockContext.SaveChanges();
    }

    #endregion
}
