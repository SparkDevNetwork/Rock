using System;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
#if NET
using Rock.Enums.Connection;
#endif
using Rock.Model;
using Rock.Tests.Integration.TestData;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Core.Model
{
    [TestClass]
    public class ConnectionRequestTests : DatabaseTestsBase
    {
        private string connectionRequestForeignKey;

        [TestInitialize]
        public void TestInitialize()
        {
            connectionRequestForeignKey = $"Test {Guid.NewGuid()}";
        }

        [TestCleanup]
        public void TestCleanup()
        {
            CleanUpData( connectionRequestForeignKey );
        }

        [TestMethod]
        public void ConnectionRequestDateKeySavesCorrectlyWhenNull()
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var connectionRequestService = new ConnectionRequestService( rockContext );

            var connectionRequest = BuildConnectionRequest( rockContext, null );
            connectionRequestService.Add( connectionRequest );
            rockContext.SaveChanges();

            var connectionRequestId = connectionRequest.Id;

            // We're bypassing the model because the model doesn't user the ConnectionRequestDateKey from the database,
            // but it still needs to be correct for inner joins to work correctly.
            var result = rockContext.Database.
                            SqlQuery<int>( $"SELECT CreatedDateKey FROM ConnectionRequest WHERE Id = {connectionRequestId}" ).First();

            Assert.AreEqual( Convert.ToInt32( RockDateTime.Now.ToString( "yyyyMMdd" ) ), result );
        }

        [TestMethod]
        public void ConnectionRequestDateKeySavesCorrectly()
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var connectionRequestService = new ConnectionRequestService( rockContext );

            var connectionRequest = BuildConnectionRequest( rockContext, Convert.ToDateTime( "2010-3-15" ) );
            connectionRequestService.Add( connectionRequest );
            rockContext.SaveChanges();

            var connectionRequestId = connectionRequest.Id;

            // We're bypassing the model because the model doesn't user the ConnectionRequestDateKey from the database,
            // but it still needs to be correct for inner joins to work correctly.
            var result = rockContext.Database.
                            SqlQuery<int>( $"SELECT CreatedDateKey FROM ConnectionRequest WHERE Id = {connectionRequestId}" ).First();

            Assert.AreEqual( 20100315, result );
        }

        [TestMethod]
        public void ConnectionRequestDateKeyJoinsCorrectly()
        {
            var expectedRecordCount = 15;
            var year = 2015;
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var connectionRequestService = new ConnectionRequestService( rockContext );

                var minDateValue = TestDataHelper.GetAnalyticsSourceMinDateForYear( rockContext, year );
                var maxDateValue = TestDataHelper.GetAnalyticsSourceMaxDateForYear( rockContext, year );

                for ( var i = 0; i < 15; i++ )
                {

                    var connectionRequest = BuildConnectionRequest( rockContext,
                        TestDataHelper.GetRandomDateInRange( minDateValue, maxDateValue ) );

                    connectionRequestService.Add( connectionRequest );
                }

                rockContext.SaveChanges();
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var connectionRequestService = new ConnectionRequestService( rockContext );
                var connectionRequests = connectionRequestService.
                                Queryable().
                                Where( i => i.ForeignKey == connectionRequestForeignKey ).
                                Where( i => i.CreatedSourceDate.CalendarYear == year );

                Assert.AreEqual( expectedRecordCount, connectionRequests.Count() );
                Assert.IsNotNull( connectionRequests.First().CreatedSourceDate );
            }
        }

        [TestMethod]
        [DataRow( ConnectionState.Active )]
        [DataRow( ConnectionState.Inactive )]
        [DataRow( ConnectionState.FutureFollowUp )]
        public void ConnectedDateTimeIsClearedWhenRequestLeavesConnectedState( ConnectionState newState )
        {
            var connectionRequestId = CreateConnectedConnectionRequest();

            using ( var rockContext = new RockContext() )
            {
                var connectionRequest = new ConnectionRequestService( rockContext ).Get( connectionRequestId );

                connectionRequest.ConnectionState = newState;

                if ( newState == ConnectionState.FutureFollowUp )
                {
                    connectionRequest.FollowupDate = RockDateTime.Today.AddDays( 7 );
                }

                rockContext.SaveChanges();
            }

            using ( var rockContext = new RockContext() )
            {
                var connectionRequest = new ConnectionRequestService( rockContext ).Get( connectionRequestId );

                Assert.AreEqual( newState, connectionRequest.ConnectionState );
                Assert.IsNull( connectionRequest.ConnectedDateTime );
            }
        }

        [TestMethod]
        public void ConnectedDateTimeIsStampedAgainWhenReopenedRequestIsConnected()
        {
            var connectionRequestId = CreateConnectedConnectionRequest();

            using ( var rockContext = new RockContext() )
            {
                var connectionRequest = new ConnectionRequestService( rockContext ).Get( connectionRequestId );

                connectionRequest.ConnectionState = ConnectionState.Active;
                rockContext.SaveChanges();
            }

            using ( var rockContext = new RockContext() )
            {
                var connectionRequest = new ConnectionRequestService( rockContext ).Get( connectionRequestId );

                connectionRequest.ConnectionState = ConnectionState.Connected;
                rockContext.SaveChanges();
            }

            using ( var rockContext = new RockContext() )
            {
                var connectionRequest = new ConnectionRequestService( rockContext ).Get( connectionRequestId );

                Assert.AreEqual( ConnectionState.Connected, connectionRequest.ConnectionState );
                Assert.IsNotNull( connectionRequest.ConnectedDateTime );
            }
        }

        [TestMethod]
        public void ConnectedDateTimeIsKeptWhenConnectedRequestIsEdited()
        {
            var connectionRequestId = CreateConnectedConnectionRequest();
            DateTime? originalConnectedDateTime;

            using ( var rockContext = new RockContext() )
            {
                var connectionRequest = new ConnectionRequestService( rockContext ).Get( connectionRequestId );

                originalConnectedDateTime = connectionRequest.ConnectedDateTime;
                connectionRequest.Comments = "Edited while connected.";
                rockContext.SaveChanges();
            }

            using ( var rockContext = new RockContext() )
            {
                var connectionRequest = new ConnectionRequestService( rockContext ).Get( connectionRequestId );

                Assert.AreEqual( ConnectionState.Connected, connectionRequest.ConnectionState );
                Assert.IsNotNull( originalConnectedDateTime );
                Assert.AreEqual( originalConnectedDateTime, connectionRequest.ConnectedDateTime );
            }
        }

        /// <summary>
        /// Creates an active connection request and then connects it, so the
        /// save hook stamps its ConnectedDateTime.
        /// </summary>
        /// <returns>The identifier of the connected request.</returns>
        private int CreateConnectedConnectionRequest()
        {
            using ( var rockContext = new RockContext() )
            {
                var connectionRequest = BuildConnectionRequest( rockContext, null );
                connectionRequest.ConnectionState = ConnectionState.Active;

                new ConnectionRequestService( rockContext ).Add( connectionRequest );
                rockContext.SaveChanges();

                connectionRequest.ConnectionState = ConnectionState.Connected;
                rockContext.SaveChanges();

                Assert.IsNotNull( connectionRequest.ConnectedDateTime );

                return connectionRequest.Id;
            }
        }

        private ConnectionRequest BuildConnectionRequest( RockContext rockContext, DateTime? createdDate )
        {
            var connectionOpportunity = new ConnectionOpportunityService( rockContext ).Queryable().First();
            var personAlias = new PersonAliasService( rockContext ).Queryable().First();
            var connectionStatus = new ConnectionStatusService( rockContext ).Queryable().First();

            var connectionRequest = new ConnectionRequest();

            connectionRequest.ConnectionOpportunityId = connectionOpportunity.Id;
            connectionRequest.ConnectionTypeId = connectionOpportunity.ConnectionTypeId;

            connectionRequest.PersonAliasId = personAlias.Id;
            connectionRequest.ConnectionStatusId = connectionStatus.Id;
            connectionRequest.ForeignKey = connectionRequestForeignKey;
            connectionRequest.CreatedDateTime = createdDate;

            return connectionRequest;
        }

        private void CleanUpData( string connectionRequestForeignKey )
        {
            var rockContext = RockApp.Current.CreateRockContext();
            rockContext.Database.ExecuteSqlCommand( $"DELETE [ConnectionRequest] WHERE [ForeignKey] = '{connectionRequestForeignKey}'" );
        }
    }
}
