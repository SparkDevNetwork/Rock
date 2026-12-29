using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
#if NET
using Rock.Enums.Connection;
#endif
using Rock.Model;
using Rock.Tasks;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Engagement.Connections
{
    [TestClass]
    [IsolatedTestDatabase]
    public class ConnectionOpportunityTests : DatabaseTestsBase
    {
        /// <summary>
        /// The Serve Children's Opportunity.
        /// </summary>
        private const string ServeChildrenOpportunityGuid = "2C09211F-E19E-4685-9B67-4EDAA9945A97";

        /// <summary>
        /// Saving a new request must tell the bus about it, but not until the
        /// transaction commits. Otherwise the handler could look for a request
        /// that is not in the database yet.
        /// </summary>
        [TestMethod]
        public async Task ConnectionRequest_AddedInTransaction_SendsChangeMessageAfterCommit()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var connectionRequest = CreateConnectionRequest( rockContext );
                var wasSentBeforeCommit = false;

                rockContext.WrapTransaction( () =>
                {
                    new ConnectionRequestService( rockContext ).Add( connectionRequest );
                    rockContext.SaveChanges();

                    // The message is sent from a background thread, so give it
                    // time to be sent too early.
                    Thread.Sleep( 250 );

                    wasSentBeforeCommit = CurrentRockAppScope.GetBusMessages<ProcessConnectionRequestChange.Message>()
                        .Any( m => m.ConnectionRequestGuid == connectionRequest.Guid );
                } );

                var message = await CurrentRockAppScope.WaitForBusMessageAsync<ProcessConnectionRequestChange.Message>( m => m.ConnectionRequestGuid == connectionRequest.Guid );

                Assert.IsFalse( wasSentBeforeCommit, "The message was sent before the transaction was committed." );
                Assert.AreEqual( EntityContextState.Added, message.State );
                Assert.AreEqual( connectionRequest.ConnectionOpportunityId, message.ConnectionOpportunityId );
                Assert.AreEqual( new PersonAliasService( rockContext ).GetPersonId( connectionRequest.PersonAliasId ), message.PersonId );
            }
        }

        /// <summary>
        /// The bus handler must launch the workflows that are triggered by a new
        /// connection request.
        /// </summary>
        [TestMethod]
        public void ProcessConnectionRequestChange_ForAddedRequest_LaunchesRequestStartedWorkflow()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var connectionRequest = CreateConnectionRequest( rockContext );
                new ConnectionRequestService( rockContext ).Add( connectionRequest );

                // Whatever workflow type id. 13 is 'External Inquiry'. Make sure
                // it is persisted so the workflow gets saved to the database.
                var workflowType = new WorkflowTypeService( rockContext ).Get( 13 );
                workflowType.IsPersisted = true;

                var connectionWorkflow = new ConnectionWorkflow
                {
                    WorkflowTypeId = workflowType.Id,
                    TriggerType = ConnectionWorkflowTriggerType.RequestStarted,
                    ConnectionOpportunityId = connectionRequest.ConnectionOpportunityId
                };
                new ConnectionWorkflowService( rockContext ).Add( connectionWorkflow );

                rockContext.SaveChanges();
                ConnectionWorkflowService.RemoveCachedTriggers();

                new ProcessConnectionRequestChange().Execute( new ProcessConnectionRequestChange.Message
                {
                    State = EntityContextState.Added,
                    ConnectionRequestGuid = connectionRequest.Guid,
                    ConnectionOpportunityId = connectionRequest.ConnectionOpportunityId,
                    PersonId = new PersonAliasService( rockContext ).GetPersonId( connectionRequest.PersonAliasId )
                } );

                var launchedWorkflows = new ConnectionRequestWorkflowService( rockContext )
                    .Queryable()
                    .Where( w => w.ConnectionRequestId == connectionRequest.Id && w.ConnectionWorkflowId == connectionWorkflow.Id )
                    .ToList();

                Assert.HasCount( 1, launchedWorkflows );
                Assert.AreEqual( workflowType.Id, launchedWorkflows[0].Workflow.WorkflowTypeId );
            }
        }

        /// <summary>
        /// Creates a connection request that has not been added to the context.
        /// </summary>
        /// <param name="rockContext">The context to read the opportunity with.</param>
        /// <returns>The connection request.</returns>
        private static ConnectionRequest CreateConnectionRequest( RockContext rockContext )
        {
            var connectionOpportunity = new ConnectionOpportunityService( rockContext ).Get( ServeChildrenOpportunityGuid.AsGuid() );

            return new ConnectionRequest
            {
                ConnectionOpportunityId = connectionOpportunity.Id,
                ConnectionTypeId = connectionOpportunity.ConnectionTypeId,
                PersonAliasId = connectionOpportunity.ModifiedByPersonAliasId.Value,
                ConnectionStatusId = connectionOpportunity.ConnectionType.ConnectionStatuses
                    .Where( s => s.IsDefault )
                    .Select( s => s.Id )
                    .First()
            };
        }
    }
}
