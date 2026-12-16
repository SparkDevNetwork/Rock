using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
using Rock.Jobs;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.Constants;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Core.Jobs
{
    /// <summary>
    /// Defines test class SendFollowingEventNotificationTests.
    /// </summary>
    [TestClass]
    public class SendFollowingEventNotificationTests : DatabaseTestsBase
    {
        #region Tests

        /// <summary>
        /// Verify that the test data in the target database is valid.
        /// </summary>
        [TestMethod]
        [IsolatedTestDatabase]
        public void SendFollowingEventNotification()
        {
            var rockContext = RockApp.Current.CreateRockContext();

            var groupService = new GroupService( rockContext );
            var groupTypeService = new GroupTypeService( rockContext );
            var personService = new PersonService( rockContext );

            var rsrStaffWorkersGroupGuid = SystemGuid.Group.GROUP_STAFF_MEMBERS.AsGuid();
            var rsrStaffWorkers = groupService.GetByGuid( rsrStaffWorkersGroupGuid );
            Assert.IsNotNull( rsrStaffWorkers );

            var smallGroupGuid = SystemGuid.GroupType.GROUPTYPE_SMALL_GROUP.AsGuid();
            var smallGroupType = groupTypeService.Get( smallGroupGuid );
            Assert.IsNotNull( smallGroupType );

            /*
                12/1/26 - CLAUDE

                The follower is Bill Marble, who is not in the Staff group, the
                job's eligible followers. The test database has no SMTP server,
                so an eligible follower with a notice (such as the test person's
                birthday) would make the job fail when it sends email. The
                legacy sample data's Admin, who this test used before, was not
                staff either. Alisha Marble, Rock's administrator in the sample
                data, is staff.

                Reason: Keep the job from sending email in the test.
            */
            var follower = personService.Get( TestGuids.TestPeople.BillMarble.AsGuid() );
            Assert.IsNotNull( follower );

            var followerAlias = follower.Aliases.First();

            var personGuid = "B1550760-3793-4419-BA43-24E02AB9AF67".AsGuid();
            var person = personService.Get( personGuid );
            if ( person == null )
            {
                person = new Person
                {
                    FirstName = "Test",
                    LastName = $"Tester-{personGuid}",
                    Email = $"{personGuid}@test.com",
                    Guid = personGuid,
                    IsEmailActive = true
                };

                person.SetBirthDate( new System.DateTime( 1977, 12, 01 ) );

                personService.Add( person );
                rockContext.SaveChanges();
            }

            var personAlias = person.Aliases.First();

            if ( !groupService.GroupHasMember( rsrStaffWorkersGroupGuid, person.Id ) )
            {
                var groupMemberService = new GroupMemberService( rockContext );
                groupMemberService.AddOrRestoreGroupMember( rsrStaffWorkers, person.Id, 1 );
                rockContext.SaveChanges();
            }

            var eventTypeService = new FollowingEventTypeService( rockContext );

            // JoinedSmallGroup
            var eventTypeGuid = SystemGuid.FollowingEventType.JOINED_SMALL_GROUP.AsGuid();
            var eventType = eventTypeService.Get( eventTypeGuid );
            Assert.IsNotNull( eventType );

            var followingEventSubscriptionService = new FollowingEventSubscriptionService( rockContext );

            // Person event subscription
            var personEventSubscriptionGuid = "50D538EA-BAAD-4E75-9843-26165E8DFE92".AsGuid();
            var personEventSubscription = followingEventSubscriptionService.Get( personEventSubscriptionGuid );

            if ( personEventSubscription == null )
            {
                personEventSubscription = new FollowingEventSubscription
                {
                    Guid = personEventSubscriptionGuid,
                    PersonAliasId = personAlias.Id,
                    EventTypeId = eventType.Id
                };

                followingEventSubscriptionService.Add( personEventSubscription );
                rockContext.SaveChanges();
            }

            // Follower event subscription
            var followerEventSubscriptionGuid = "50874360-8A6C-4FC3-8A94-C1BEDE874664".AsGuid();
            var followerEventSubscription = followingEventSubscriptionService.Get( followerEventSubscriptionGuid );

            if ( followerEventSubscription == null )
            {
                followerEventSubscription = new FollowingEventSubscription
                {
                    Guid = followerEventSubscriptionGuid,
                    PersonAliasId = followerAlias.Id,
                    EventTypeId = eventType.Id
                };

                followingEventSubscriptionService.Add( followerEventSubscription );
                rockContext.SaveChanges();
            }

            /*
                12/1/26 - CLAUDE

                The sample data has staff following people who have real
                following events, so the job would send email for them, and the
                test database has no SMTP server. Only the following added below
                is wanted, so the sample data's followings are removed first.
                The test runs on an isolated database, so no other test sees this.

                Reason: Run the job against the test's own following only.
            */
            var followingService = new FollowingService( rockContext );
            var sampleDataFollowings = followingService.Queryable()
                .Where( following => following.ForeignKey.StartsWith( "SampleData:" ) )
                .ToList();
            followingService.DeleteRange( sampleDataFollowings );
            rockContext.SaveChanges();

            // Add following
            var personAliasEntityType = EntityTypeCache.Get( typeof( Rock.Model.PersonAlias ) );

            var followingGuid = "1F70FF92-D382-4D38-8BD1-F64F7B537334".AsGuid();
            var following = followingService.Get( followingGuid );
            if ( following == null )
            {
                following = new Following
                {
                    Guid = followingGuid,
                    EntityTypeId = personAliasEntityType.Id,
                    EntityId = personAlias.Id, // folowee
                    PersonAliasId = followerAlias.Id
                };

                followingService.Add( following );
                rockContext.SaveChanges();
            }

            var job = new SendFollowingEvents();
            var followingEventSystemEmailGuid = "CA7576CD-0A10-4ADA-A068-62EE598178F5".AsGuid();
            var testAttributeValues = new Dictionary<string, string>();
            testAttributeValues.AddOrReplace( "EligibleFollowers", rsrStaffWorkersGroupGuid.ToString() );
            testAttributeValues.AddOrReplace( "EmailTemplate", followingEventSystemEmailGuid.ToString() );
            job.ExecuteInternal( testAttributeValues );
        }

        #endregion Tests
    }
}
