using System;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.TestData;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Core.Model
{
    [TestClass]
    public class RegistrationTests : DatabaseTestsBase
    {
        private string registrationForiegnKey;

        /// <summary>
        /// Makes sure there is a registration instance for the tests to add
        /// registrations to.
        /// </summary>
        /// <remarks>
        /// The test sample data leaves out event registrations, so there may be
        /// no registration instances. Rock's own install has registration
        /// templates, so one is created from the first template.
        /// </remarks>
        /// <param name="context">The test context.</param>
        [ClassInitialize]
        public static void ClassInitialize( TestContext context )
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var registrationInstanceService = new RegistrationInstanceService( rockContext );

            if ( registrationInstanceService.Queryable().Any() )
            {
                return;
            }

            var registrationTemplate = new RegistrationTemplateService( rockContext ).Queryable().First();

            registrationInstanceService.Add( new RegistrationInstance
            {
                Name = "Registration Tests Instance",
                RegistrationTemplateId = registrationTemplate.Id,
                IsActive = true
            } );

            rockContext.SaveChanges();
        }

        [TestInitialize]
        public void TestInitialize()
        {
            registrationForiegnKey = $"Test {Guid.NewGuid()}";
        }

        [TestCleanup]
        public void TestCleanup()
        {
            CleanUpData( registrationForiegnKey );
        }


        [TestMethod]
        public void RegistrationDateKeySavesCorrectly()
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var registrationService = new RegistrationService( rockContext );

            var registration = BuildRegistration( rockContext, Convert.ToDateTime( "2010-3-15" ) );
            registrationService.Add( registration );
            rockContext.SaveChanges();

            var registrationId = registration.Id;

            // We're bypassing the model because the model doesn't user the RegistrationDateKey from the database,
            // but it still needs to be correct for inner joins to work correctly.
            var result = rockContext.Database.
                            SqlQuery<int>( $"SELECT CreatedDateKey FROM Registration WHERE Id = {registrationId}" ).First();

            Assert.AreEqual( 20100315, result );
        }

        [TestMethod]
        public void RegistrationDateKeySavesCorrectlyWhenNull()
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var registrationService = new RegistrationService( rockContext );

            var registrationRequest = BuildRegistration( rockContext, null );
            registrationService.Add( registrationRequest );
            rockContext.SaveChanges();

            var connectionRequestId = registrationRequest.Id;

            // We're bypassing the model because the model doesn't user the ConnectionRequestDateKey from the database,
            // but it still needs to be correct for inner joins to work correctly.
            var result = rockContext.Database.
                            SqlQuery<int>( $"SELECT CreatedDateKey FROM Registration WHERE Id = {connectionRequestId}" ).First();

            Assert.AreEqual( Convert.ToInt32( RockDateTime.Now.ToString( "yyyyMMdd" ) ), result );
        }

        [TestMethod]
        public void RegistrationDateKeyJoinsCorrectly()
        {
            var expectedRecordCount = 15;
            var year = 2015;

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var registrationService = new RegistrationService( rockContext );

                var minDateValue = TestDataHelper.GetAnalyticsSourceMinDateForYear( rockContext, year );
                var maxDateValue = TestDataHelper.GetAnalyticsSourceMaxDateForYear( rockContext, year );

                for ( var i = 0; i < 15; i++ )
                {

                    var registration = BuildRegistration( rockContext,
                        TestDataHelper.GetRandomDateInRange( minDateValue, maxDateValue ) );

                    registrationService.Add( registration );
                }

                rockContext.SaveChanges();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var registrationService = new RegistrationService( rockContext );

                var registrations = registrationService.
                                Queryable().
                                Where( i => i.ForeignKey == registrationForiegnKey ).
                                Where( i => i.CreatedSourceDate.CalendarYear == year );

                Assert.AreEqual( expectedRecordCount, registrations.Count() );
                Assert.IsNotNull( registrations.First().CreatedSourceDate );
            }
        }

        private Rock.Model.Registration BuildRegistration( RockContext rockContext, DateTime? requestDate )
        {
            var registrationInstance = new RegistrationInstanceService( rockContext ).Queryable().First();
            var registration = new Rock.Model.Registration();

            registration.RegistrationInstanceId = registrationInstance.Id;
            registration.ForeignKey = registrationForiegnKey;
            registration.CreatedDateTime = requestDate;

            return registration;
        }

        private void CleanUpData( string registrationForiegnKey )
        {
            var rockContext = RockApp.Current.CreateRockContext();
            rockContext.Database.ExecuteSqlCommand( $"DELETE Registration WHERE [ForeignKey] = '{registrationForiegnKey}'" );
        }
    }
}
