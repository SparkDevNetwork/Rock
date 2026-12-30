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
#if NETFRAMEWORK
using System.Data.Entity;
using System.Data.Entity.Core;
#else
using System.Data.Common;
#endif
using System.Linq;
#if NETFRAMEWORK
using System.Net.Http;
#endif
using System.Reflection;
#if NETFRAMEWORK
using System.Web.Http;
using System.Web.Http.Results;
#endif

#if NET
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
#endif
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Data;
#if NET
using Rock.Enums.Core;
using Rock.Enums.Group;
#endif
using Rock.Model;
using Rock.Net;
using Rock.Rest;
using Rock.Rest.v2;
using Rock.Security;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.TestFramework;
using Rock.ViewModels.Cms;
using Rock.Web.Cache;

#if NETFRAMEWORK
using IActionResult = System.Web.Http.IHttpActionResult;
#endif

namespace Rock.Tests.Integration.Rest.ControllersTests
{
    /// <summary>
    /// Tests which entities can be set and read with the context entity API.
    /// </summary>
    [TestClass]
    [TestCategory( "Rest.ContextEntities" )]
    public class UtilitiesControllerContextEntityTests : DatabaseTestsBase
    {
        private const string SettingValue = "Context test setting value";

        private static readonly List<Type> _allowedTypes = new List<Type> { typeof( Campus ), typeof( Location ), typeof( Schedule ) };

        private RockContext _rockContext;
#if NET
        private static readonly RockRequestContextAccessor _requestContextAccessor = new RockRequestContextAccessor();
        private static RockRequestContextAccessor.RockRequestContextHolder _attachedRequest;
#endif

        [ClassInitialize]
        public static void ClassInitialize( TestContext testContext )
        {
            // Rock does this at startup. Migrations leave some entity types without
            // a friendly name, and finding a context entity by name needs one.
            EntityTypeService.RegisterEntityTypes();
            EntityTypeCache.Clear();
        }

        [TestInitialize]
        public void TestInitialize()
        {
            _rockContext = new RockContext();
        }

        [TestCleanup]
        public void TestCleanup()
        {
#if NET
            if ( _attachedRequest != null )
            {
                _requestContextAccessor.DetachRequest( _attachedRequest );
                _attachedRequest = null;
            }
#endif

            _rockContext.Dispose();
            Authorization.Clear();
        }

        #region Set Context

        [TestMethod]
        public void Post_WithCampus_ReturnsName()
        {
            var campus = AddCampus();

            AssertPosted( campus, campus.Name );
        }

        [TestMethod]
        public void Post_WithNamedLocation_ReturnsName()
        {
            AssertPosted( AddEntity( new Location { Name = "Context Test Room" } ), "Context Test Room" );
        }

        [TestMethod]
        public void Post_WithNamedLocationThatHasAddress_ReturnsOnlyName()
        {
            AssertPosted( AddLocationWithAddress( "Context Test Building" ), "Context Test Building" );
        }

        [TestMethod]
        public void Post_WithNamedSchedule_ReturnsName()
        {
            AssertPosted( AddEntity( new Schedule { Name = "Context Test Schedule" } ), "Context Test Schedule" );
        }

        [TestMethod]
        public void Post_WithUnnamedLocation_IsRefused()
        {
            AssertRefused( AddLocationWithAddress( null ) );
        }

        [TestMethod]
        public void Post_WithUnnamedSchedule_IsRefused()
        {
            AssertRefused( AddEntity( new Schedule { WeeklyDayOfWeek = DayOfWeek.Sunday, WeeklyTimeOfDay = TimeSpan.FromHours( 9 ) } ) );
        }

        [TestMethod]
        public void Post_WithAttributeValue_IsRefused()
        {
            AssertRefused( AddAttributeValue() );
        }

        [TestMethod]
        public void Post_WithPerson_IsRefused()
        {
            AssertRefused( new PersonService( _rockContext ).Queryable().First() );
        }

        [TestMethod]
        public void Post_WithCampusThatCannotBeViewed_IsRefused()
        {
            var campus = AddCampus();

            AddEntity( new Auth
            {
                EntityTypeId = campus.TypeId,
                EntityId = campus.Id,
                Action = Authorization.VIEW,
                AllowOrDeny = "D",
                SpecialRole = SpecialRole.AllUsers
            } );
            Authorization.Clear();

            AssertRefused( campus );
        }

        [TestMethod]
        public void Post_WhenRefused_AlwaysReturnsTheSameMessage()
        {
            var campusTypeKey = EntityTypeCache.Get<Campus>().Guid.ToString();
            var campusKey = AddCampus().Guid.ToString();
            var attributeValue = AddAttributeValue();
            var attributeValueTypeKey = EntityTypeCache.Get<AttributeValue>().Guid.ToString();

            var messages = new List<string>
            {
                GetRefusedMessage( attributeValueTypeKey, attributeValue.Guid.ToString() ),
                GetRefusedMessage( attributeValueTypeKey, Guid.NewGuid().ToString() ),
                GetRefusedMessage( Guid.NewGuid().ToString(), campusKey ),
                GetRefusedMessage( "Not.A.Type", campusKey ),
                GetRefusedMessage( campusTypeKey, Guid.NewGuid().ToString() ),
                GetRefusedMessage( campusTypeKey, "not-a-key" ),
                GetRefusedMessage( campusTypeKey, "1" ),
                GetRefusedMessage( campusTypeKey, campusKey, Guid.NewGuid().ToString() )
            };

            Assert.AreEqual( 1, messages.Distinct().Count(), string.Join( " | ", messages.Distinct() ) );
        }

        [TestMethod]
        public void Post_WithEveryEntityType_OnlyAcceptsAllowedTypes()
        {
            // An administrator can view almost everything, so a refusal here
            // is because of the entity type and not the person's access.
            var administrator = GetAdministrator();
            var acceptedTypes = new List<string>();
            var testedCount = 0;

            foreach ( var entityType in EntityTypeCache.All().Where( t => t.IsEntity ) )
            {
                var type = entityType.GetEntityType();

                if ( type == null || _allowedTypes.Contains( type ) || !type.IsClass || !typeof( IEntity ).IsAssignableFrom( type ) )
                {
                    continue;
                }

                var entity = GetFirstEntity( type );

                if ( entity == null )
                {
                    continue;
                }

                testedCount++;

                if ( !IsRefused( CreateController( administrator ).PostContextEntity( entityType.Guid.ToString(), entity.Guid.ToString() ) ) )
                {
                    acceptedTypes.Add( type.Name );
                }
            }

            Assert.IsTrue( testedCount > 50, $"Only {testedCount} entity types had a record to test." );
            Assert.AreEqual( 0, acceptedTypes.Count, string.Join( ", ", acceptedTypes ) );
        }

        #endregion

        #region Get Context

        [TestMethod]
        public void Get_WithAllowedEntities_ReturnsNames()
        {
            var campus = AddCampus();
            var bags = GetContextEntities(
                campus,
                AddLocationWithAddress( "Context Test Building" ),
                AddEntity( new Schedule { Name = "Context Test Schedule" } ) );

            CollectionAssert.AreEquivalent(
                new[] { campus.Name, "Context Test Building", "Context Test Schedule" },
                bags.Select( b => b.EntityName ).ToList() );
        }

        [TestMethod]
        public void Get_WithUnnamedEntities_ReturnsNothing()
        {
            var bags = GetContextEntities(
                AddLocationWithAddress( null ),
                AddEntity( new Schedule { WeeklyDayOfWeek = DayOfWeek.Sunday, WeeklyTimeOfDay = TimeSpan.FromHours( 9 ) } ) );

            Assert.AreEqual( 0, bags.Count );
        }

        [TestMethod]
        public void Get_WithOtherEntityTypes_ReturnsOnlyAllowedEntity()
        {
            var campus = AddCampus();
            var bags = GetContextEntities(
                AddAttributeValue(),
                new PersonService( _rockContext ).Queryable().First(),
                campus );

            Assert.AreEqual( 1, bags.Count );
            Assert.AreEqual( campus.Name, bags[0].EntityName );
        }

        [TestMethod]
        [DataRow( "Rock.Model.AttributeValue" )]
        [DataRow( "Attribute Value" )]
        public void Get_WithAttributeValueInHeader_ReturnsNothing( string entityTypeName )
        {
            var controller = CreateController( null, entityTypeName, AddAttributeValue().Guid );

            Assert.AreEqual( 0, GetBags( controller ).Count );
        }

        [TestMethod]
        public void Get_WithCampusInHeader_ReturnsCampus()
        {
            var campus = AddCampus();
            var controller = CreateController( null, "Rock.Model.Campus", campus.Guid );

            Assert.AreEqual( campus.Name, GetBags( controller ).Single().EntityName );
        }

        [TestMethod]
        public void Delete_WithCampus_RemovesCampus()
        {
            var campus = AddCampus();
            var controller = CreateController();
            var entityTypeKey = EntityTypeCache.Get<Campus>().Guid.ToString();

            controller.PostContextEntity( entityTypeKey, campus.Guid.ToString() );
            Assert.AreEqual( 1, GetBags( controller ).Count );

            controller.DeleteContextEntity( entityTypeKey );
            Assert.AreEqual( 0, GetBags( controller ).Count );
        }

        #endregion

        #region Support Methods

        /// <summary>
        /// Creates the controller for a request. The person is anonymous
        /// unless one is specified.
        /// </summary>
        private static UtilitiesController CreateController( Person person = null, string headerEntityType = null, Guid? headerEntityGuid = null )
        {
            var requestContext = new TestRequestContext( person, headerEntityType, headerEntityGuid );

#if NETFRAMEWORK
            var controller = new UtilitiesController
            {
                Request = new HttpRequestMessage(),
                Configuration = new HttpConfiguration()
            };

            typeof( ApiControllerBase )
                .GetProperty( nameof( ApiControllerBase.RockRequestContext ) )
                .SetValue( controller, requestContext );

            return controller;
#else
            // The controller reads the request context from the active request.
            // The test cleanup removes it again.
            _attachedRequest = _requestContextAccessor.AttachRequest( requestContext );

            return new UtilitiesController();
#endif
        }

        private static T GetOkContent<T>( IActionResult result )
        {
#if NETFRAMEWORK
            return ( ( OkNegotiatedContentResult<T> ) result ).Content;
#else
            return ( T ) ( ( OkObjectResult ) result ).Value;
#endif
        }

        private static bool IsRefused( IActionResult result )
        {
#if NETFRAMEWORK
            return result is BadRequestErrorMessageResult;
#else
            return result is BadRequestObjectResult;
#endif
        }

        private static IActionResult Post( IEntity entity )
        {
            return CreateController().PostContextEntity( EntityTypeCache.Get( entity.TypeId ).Guid.ToString(), entity.Guid.ToString() );
        }

        private static void AssertPosted( IEntity entity, string expectedName )
        {
            var bag = GetOkContent<ContextEntityItemBag>( Post( entity ) );

            Assert.AreEqual( expectedName, bag.EntityName );
            Assert.AreEqual( entity.Guid, bag.EntityGuid );
        }

        private static void AssertRefused( IEntity entity )
        {
            Assert.IsTrue( IsRefused( Post( entity ) ) );
        }

        private static string GetRefusedMessage( string entityTypeKey, string entityKey, string pageKey = null )
        {
            var result = CreateController().PostContextEntity( entityTypeKey, entityKey, pageKey );

#if NETFRAMEWORK
            return ( ( BadRequestErrorMessageResult ) result ).Message;
#else
            return ( ( BadRequestObjectResult ) result ).Value.ToJson();
#endif
        }

        /// <summary>
        /// Reads the context entities after a server block has set them.
        /// </summary>
        private static List<ContextEntityItemBag> GetContextEntities( params IEntity[] entities )
        {
            var controller = CreateController();

            foreach ( var entity in entities )
            {
                controller.RockRequestContext.SetContextEntity( entity );
            }

            return GetBags( controller );
        }

        private static List<ContextEntityItemBag> GetBags( UtilitiesController controller )
        {
            return GetOkContent<List<ContextEntityItemBag>>( controller.GetContextEntities() );
        }

        private TEntity AddEntity<TEntity>( TEntity entity ) where TEntity : class, IEntity
        {
            _rockContext.Set<TEntity>().Add( entity );
            _rockContext.SaveChanges();

            return entity;
        }

        private Campus AddCampus()
        {
            // Campus names must be unique in the database.
            return AddEntity( new Campus { Name = "Context Test " + Guid.NewGuid() } );
        }

        private Location AddLocationWithAddress( string name )
        {
            return AddEntity( new Location
            {
                Name = name,
                Street1 = "123 Context Test St",
                City = "Phoenix",
                State = "AZ",
                PostalCode = "85001",
                Country = "US"
            } );
        }

        private AttributeValue AddAttributeValue()
        {
            var attributeId = new AttributeService( _rockContext ).Queryable()
                .Where( a => a.EntityTypeId == null )
                .Select( a => a.Id )
                .First();

            return AddEntity( new AttributeValue
            {
                AttributeId = attributeId,
                EntityId = new Random().Next( 1000000, int.MaxValue ),
                Value = SettingValue
            } );
        }

        private Person GetAdministrator()
        {
            var administratorsGuid = SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid();

            return new GroupMemberService( _rockContext ).Queryable()
                .Where( m => m.Group.Guid == administratorsGuid && m.GroupMemberStatus == GroupMemberStatus.Active )
                .Select( m => m.Person )
                .First();
        }

        private static IEntity GetFirstEntity( Type type )
        {
            return ( IEntity ) typeof( UtilitiesControllerContextEntityTests )
                .GetMethod( nameof( GetFirstEntityOfType ), BindingFlags.NonPublic | BindingFlags.Static )
                .MakeGenericMethod( type )
                .Invoke( null, null );
        }

        private static IEntity GetFirstEntityOfType<TEntity>() where TEntity : class, IEntity
        {
            using ( var rockContext = new RockContext() )
            {
                try
                {
                    return rockContext.Set<TEntity>().AsNoTracking().FirstOrDefault();
                }
                catch ( InvalidOperationException )
                {
                    // The type isn't part of the database model, so there is
                    // nothing to load.
                    return null;
                }
#if NETFRAMEWORK
                catch ( EntityCommandExecutionException )
#else
                catch ( DbException )
#endif
                {
                    // Some reporting tables don't have an Id or Guid, so they
                    // can't be loaded as an entity.
                    return null;
                }
            }
        }

        #endregion

        #region Support Classes

        /// <summary>
        /// A request that can have a context entity header.
        /// </summary>
        private class TestRequestContext : RockRequestContext
        {
            public TestRequestContext( Person person, string headerEntityType, Guid? headerEntityGuid )
            {
                if ( person != null )
                {
                    SetCurrentIdentity( person, null );
                }

                if ( headerEntityType != null )
                {
                    var headers = ( IDictionary<string, IEnumerable<string>> ) typeof( RockRequestContext )
                        .GetProperty( "Headers", BindingFlags.NonPublic | BindingFlags.Instance )
                        .GetValue( this );

                    headers["X-ENTITYCONTEXT-" + headerEntityType] = new[] { headerEntityGuid.ToString() };

                    AddContextEntitiesFromHeaders();
                }
            }
        }

        #endregion
    }
}
