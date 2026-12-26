#if REVIEW_NETFRAMEWORK
using System;
using System.Net.Http;
using System.Web.Http;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Data;
using Rock.Rest.Controllers;
using Rock.Tests.Integration.Core;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Rest.ControllersTests
{
    [TestClass]
    public class AttendanceControllerTests : DatabaseTestsBase
    {
        /// <summary>
        /// Creates the controller with a request whose current person is an administrator,
        /// since recording attendance checks the current person's rights.
        /// </summary>
        private static AttendancesController CreateControllerAsAdmin()
        {
            var controller = new AttendancesController();
            controller.Request = new HttpRequestMessage();
            controller.Configuration = new HttpConfiguration();

            using ( var rockContext = new RockContext() )
            {
                controller.Request.Properties["Person"] = CoreDataManager.Current.GetAdminPersonOrThrow( rockContext );
            }

            return controller;
        }

        [TestMethod]
        public void AddAttendance()
        {
            int groupId = 111;
            int locationId = 14;
            int scheduleId = 19;
            DateTime occurrenceDate = new DateTime( 2019, 8, 12 );
            int? personId = 4;
            int? personAliasId = null;

            var attendancesController = CreateControllerAsAdmin();

            var attendance = attendancesController.AddAttendance( groupId, locationId, scheduleId, occurrenceDate, personId, personAliasId );
            Assert.IsNotNull( attendance );
        }

        [TestMethod]
        public void AddAttendanceNoPerson()
        {
            int groupId = 111;
            int locationId = 14;
            int scheduleId = 19;
            DateTime occurrenceDate = new DateTime( 2019, 8, 5 );
            int? personId = null;
            int? personAliasId = null;

            var attendancesController = CreateControllerAsAdmin();
            Rock.Model.Attendance attendance = new Rock.Model.Attendance();
            System.Web.Http.HttpResponseException exception = null;

            try
            {
                attendance = attendancesController.AddAttendance( groupId, locationId, scheduleId, occurrenceDate, personId, personAliasId );
            }
            catch ( System.Web.Http.HttpResponseException ex )
            {
                exception = ex;
            }
            finally
            {
                Assert.AreEqual( System.Net.HttpStatusCode.BadRequest, exception.Response.StatusCode );
            }
        }
    }
}
#endif
