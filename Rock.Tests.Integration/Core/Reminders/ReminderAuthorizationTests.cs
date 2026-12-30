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
using System.Linq;
using System.Net;
#if NETFRAMEWORK
using System.Net.Http;
using System.Web.Http;
using System.Web.Http.Results;
#endif

#if NET
using Microsoft.AspNetCore.Mvc;
#endif
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Rock.Blocks.Types.Mobile.Reminders;
using Rock.Common.Mobile.Blocks.Reminders;
using Rock.Common.Mobile.Blocks.Reminders.ReminderEdit;
using Rock.Data;
#if NET
using Rock.Enums.Core;
#endif
using Rock.Model;
using Rock.Net;
using Rock.Rest;
using Rock.Rest.v2;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared;
using Rock.Tests.Shared.TestFramework;
using Rock.ViewModels.Rest.Controls;
using Rock.Web.Cache;

using Authorization = Rock.Security.Authorization;
#if NETFRAMEWORK
using IActionResult = System.Web.Http.IHttpActionResult;
#endif

namespace Rock.Tests.Integration.Core.Reminders
{
    /// <summary>
    /// Tests that a reminder can only be loaded or saved when the person can
    /// view both the entity and a reminder type for that kind of entity.
    /// </summary>
    [TestClass]
    [TestCategory( "Core.Reminders" )]
    public class ReminderAuthorizationTests : DatabaseTestsBase
    {
        private const string SettingValue = "Reminder test setting value";

        private RockContext _rockContext;
        private Person _currentPerson;
        private Person _subject;
        private ReminderType _personReminderType;
#if NET
        private readonly RockRequestContextAccessor _requestContextAccessor = new RockRequestContextAccessor();
        private RockRequestContextAccessor.RockRequestContextHolder _attachedRequest;
#endif

        [TestInitialize]
        public void TestInitialize()
        {
            _rockContext = new RockContext();

            _currentPerson = CreatePerson( "Current" );
            _subject = CreatePerson( "Subject" );
            _personReminderType = CreateReminderType<PersonAlias>();
        }

        [TestCleanup]
        public void TestCleanup()
        {
#if NET
            if ( _attachedRequest != null )
            {
                _requestContextAccessor.DetachRequest( _attachedRequest );
            }
#endif

            // The database is shared by every test in the class.
            var reminderTypeService = new ReminderTypeService( _rockContext );
            var authService = new AuthService( _rockContext );
            var reminderTypeEntityTypeId = EntityTypeCache.GetId<ReminderType>().Value;
            var personEntityTypeId = EntityTypeCache.GetId<Person>().Value;

            _rockContext.Set<Reminder>().RemoveRange( _rockContext.Set<Reminder>() );
            reminderTypeService.DeleteRange( reminderTypeService.Queryable().Where( t => t.Name.StartsWith( "Reminder Test" ) ) );
            authService.DeleteRange( authService.Queryable().Where( a => ( a.EntityTypeId == reminderTypeEntityTypeId || a.EntityTypeId == personEntityTypeId ) && a.EntityId != 0 ) );
            _rockContext.SaveChanges();
            _rockContext.Dispose();

            Authorization.Clear();
        }

        #region Reminder Button

        [TestMethod]
        public void ButtonGet_WithViewablePerson_ReturnsNameAndReminderTypes()
        {
            var result = GetButtonReminders( EntityTypeCache.Get<PersonAlias>().Guid, _subject.PrimaryAlias.Guid );

            var bag = GetOkContent<ReminderButtonGetRemindersResultsBag>( result );
            Assert.AreEqual( "Subject Remindertest", bag.EntityName );
            Assert.AreEqual( "Person", bag.EntityTypeName );
            Assert.IsTrue( bag.ReminderTypes.Any( t => t.Value == _personReminderType.Guid.ToString() ) );
        }

        [TestMethod]
        public void ButtonGet_WithoutReminderTypeForEntityType_IsRefused()
        {
            var attributeValue = CreateAttributeValue();

            var result = GetButtonReminders( EntityTypeCache.Get<AttributeValue>().Guid, attributeValue.Guid );

            Assert.IsTrue( result is UnauthorizedResult );
        }

        [TestMethod]
        public void ButtonGet_WithUnviewablePerson_IsRefused()
        {
            DenyView( _subject );

            var result = GetButtonReminders( EntityTypeCache.Get<PersonAlias>().Guid, _subject.PrimaryAlias.Guid );

            Assert.IsTrue( result is UnauthorizedResult );
        }

        [TestMethod]
        public void ButtonGet_WithUnviewableReminderType_IsRefused()
        {
            DenyViewOnPersonReminderTypes();

            var result = GetButtonReminders( EntityTypeCache.Get<PersonAlias>().Guid, _subject.PrimaryAlias.Guid );

            Assert.IsTrue( result is UnauthorizedResult );
        }

        [TestMethod]
        public void ButtonAdd_WithViewablePerson_AddsReminder()
        {
            var result = AddButtonReminder( _subject );

            Assert.IsNotNull( GetOkContent<string>( result ) );
            Assert.AreEqual( 1, CountReminders( _subject ) );
        }

        [TestMethod]
        public void ButtonAdd_WithUnviewablePerson_IsRefused()
        {
            DenyView( _subject );

            var result = AddButtonReminder( _subject );

            Assert.IsTrue( result is UnauthorizedResult );
            Assert.AreEqual( 0, CountReminders( _subject ) );
        }

        #endregion

        #region Mobile Reminder Edit

        [TestMethod]
        public void MobileLoad_WithoutEntity_ReturnsReminderTypes()
        {
            // The mobile app does this when a person reminder is started
            // before a person has been picked.
            var bag = LoadMobile( null, EntityTypeCache.Get<PersonAlias>().Guid, null );

            Assert.IsNull( bag.Reminder );
            Assert.IsTrue( bag.ReminderTypes.Any( t => t.Guid == _personReminderType.Guid ) );
        }

        [TestMethod]
        public void MobileLoad_WithViewablePerson_ReturnsName()
        {
            var bag = LoadMobile( null, EntityTypeCache.Get<PersonAlias>().Guid, _subject.PrimaryAlias.Guid );

            Assert.AreEqual( "Subject Remindertest", bag.Reminder.Name );
            Assert.IsTrue( bag.ReminderTypes.Any( t => t.Guid == _personReminderType.Guid ) );
        }

        [TestMethod]
        public void MobileLoad_WithoutReminderTypeForEntityType_ReturnsNothing()
        {
            var attributeValue = CreateAttributeValue();

            var bag = LoadMobile( null, EntityTypeCache.Get<AttributeValue>().Guid, attributeValue.Guid );

            Assert.IsNull( bag.Reminder );
            Assert.AreEqual( 0, bag.ReminderTypes.Count );
        }

        [TestMethod]
        public void MobileLoad_WithUnviewablePerson_ReturnsNothing()
        {
            DenyView( _subject );

            var bag = LoadMobile( null, EntityTypeCache.Get<PersonAlias>().Guid, _subject.PrimaryAlias.Guid );

            Assert.IsNull( bag.Reminder );
            Assert.AreEqual( 0, bag.ReminderTypes.Count );
        }

        [TestMethod]
        public void MobileLoad_WithMissingEntity_ReturnsNothing()
        {
            var bag = LoadMobile( null, EntityTypeCache.Get<PersonAlias>().Guid, Guid.NewGuid() );

            Assert.IsNull( bag.Reminder );
            Assert.AreEqual( 0, bag.ReminderTypes.Count );
        }

        [TestMethod]
        public void MobileLoad_WithOwnReminder_ReturnsReminder()
        {
            var reminder = CreateReminder( _subject );

            var bag = LoadMobile( reminder.Guid, null, null );

            Assert.AreEqual( "Subject Remindertest", bag.Reminder.Name );
            Assert.AreEqual( "Original note", bag.Reminder.Note );
        }

        [TestMethod]
        public void MobileLoad_WithOwnReminderForUnviewablePerson_ReturnsNothing()
        {
            var reminder = CreateReminder( _subject );
            DenyView( _subject );

            var bag = LoadMobile( reminder.Guid, null, null );

            Assert.IsNull( bag.Reminder );
            Assert.AreEqual( 0, bag.ReminderTypes.Count );
        }

        [TestMethod]
        public void MobileCreate_WithViewablePerson_AddsReminder()
        {
            var result = SaveMobile( null, _personReminderType, _subject.PrimaryAlias.Guid );

            Assert.AreEqual( HttpStatusCode.OK, result.StatusCode );
            Assert.AreEqual( 1, CountReminders( _subject ) );
        }

        [TestMethod]
        public void MobileCreate_WithUnviewablePerson_IsRefused()
        {
            DenyView( _subject );

            var result = SaveMobile( null, _personReminderType, _subject.PrimaryAlias.Guid );

            Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
            Assert.AreEqual( 0, CountReminders( _subject ) );
        }

        [TestMethod]
        public void MobileCreate_WithUnviewableReminderType_IsRefused()
        {
            DenyView( _personReminderType );

            var result = SaveMobile( null, _personReminderType, _subject.PrimaryAlias.Guid );

            Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
            Assert.AreEqual( 0, CountReminders( _subject ) );
        }

        [TestMethod]
        public void MobileUpdate_WithSameEntityType_UpdatesReminder()
        {
            var reminder = CreateReminder( _subject );
            var otherPersonReminderType = CreateReminderType<PersonAlias>();

            var result = SaveMobile( reminder.Guid, otherPersonReminderType, _subject.PrimaryAlias.Guid );

            Assert.AreEqual( HttpStatusCode.OK, result.StatusCode );
            AssertReminder( reminder.Guid, otherPersonReminderType.Id, "Changed note" );
        }

        [TestMethod]
        public void MobileUpdate_WithReminderTypeForAnotherEntityType_IsRefused()
        {
            // The reminder only stores an integer entity Id, so changing the
            // entity type would point it at an unrelated record.
            var reminder = CreateReminder( _subject );
            var campusReminderType = CreateReminderType<Campus>();

            var result = SaveMobile( reminder.Guid, campusReminderType, _subject.PrimaryAlias.Guid );

            Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
            AssertReminder( reminder.Guid, _personReminderType.Id, "Original note" );
        }

        [TestMethod]
        public void MobileUpdate_WithUnviewableReminderType_IsRefused()
        {
            var reminder = CreateReminder( _subject );
            var privateReminderType = CreateReminderType<PersonAlias>();
            DenyView( privateReminderType );

            var result = SaveMobile( reminder.Guid, privateReminderType, _subject.PrimaryAlias.Guid );

            Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
            AssertReminder( reminder.Guid, _personReminderType.Id, "Original note" );
        }

        #endregion

        #region Support Methods

        private IActionResult GetButtonReminders( Guid entityTypeGuid, Guid entityGuid )
        {
            return CreateController().ReminderButtonGetReminders( new ReminderButtonGetRemindersOptionsBag
            {
                EntityTypeGuid = entityTypeGuid,
                EntityGuid = entityGuid
            } );
        }

        private IActionResult AddButtonReminder( Person person )
        {
            return CreateController().ReminderButtonAddReminder( new ReminderButtonAddReminderOptionsBag
            {
                EntityTypeGuid = EntityTypeCache.Get<PersonAlias>().Guid,
                EntityGuid = person.PrimaryAlias.Guid,
                ReminderTypeGuid = _personReminderType.Guid,
                ReminderDate = RockDateTime.Today.AddDays( 1 ).ToString( "s" ),
                Note = "New note"
            } );
        }

        private static T GetOkContent<T>( IActionResult result )
        {
#if NETFRAMEWORK
            return ( ( OkNegotiatedContentResult<T> ) result ).Content;
#else
            return ( T ) ( ( OkObjectResult ) result ).Value;
#endif
        }

        private ControlsController CreateController()
        {
#if NETFRAMEWORK
            var controller = new ControlsController
            {
                Request = new HttpRequestMessage(),
                Configuration = new HttpConfiguration()
            };

            controller.Request.Properties["Person"] = _currentPerson;
            typeof( ApiControllerBase )
                .GetProperty( nameof( ApiControllerBase.RockRequestContext ) )
                .SetValue( controller, CreateRequestContext() );

            return controller;
#else
            // The controller reads the current person from the active request.
            // The test cleanup removes it again.
            _attachedRequest = _requestContextAccessor.AttachRequest( CreateRequestContext() );

            return new ControlsController();
#endif
        }

        private RockRequestContext CreateRequestContext()
        {
            var requestContext = new Mock<RockRequestContext>
            {
                CallBase = true
            };

            requestContext.Setup( c => c.CurrentPerson ).Returns( _currentPerson );

            return requestContext.Object;
        }

        private ReminderEdit CreateMobileBlock()
        {
            return new ReminderEdit
            {
                BlockCache = new BlockCache(),
                RequestContext = CreateRequestContext()
            };
        }

        private ResponseBag LoadMobile( Guid? reminderGuid, Guid? entityTypeGuid, Guid? entityGuid )
        {
            var result = CreateMobileBlock().GetReminderEditData( reminderGuid, entityTypeGuid, entityGuid );

            Assert.AreEqual( HttpStatusCode.OK, result.StatusCode );

            return ( ResponseBag ) result.Content;
        }

        private Rock.Blocks.BlockActionResult SaveMobile( Guid? reminderGuid, ReminderType reminderType, Guid entityGuid )
        {
            return CreateMobileBlock().CreateOrUpdateReminder( reminderGuid, new ReminderInfoBag
            {
                ReminderTypeGuid = reminderType.Guid,
                EntityGuid = entityGuid,
                ReminderDate = RockDateTime.Today.AddDays( 1 ),
                Note = "Changed note"
            } );
        }

        private Person CreatePerson( string firstName )
        {
            var person = new Person
            {
                FirstName = firstName,
                LastName = "Remindertest"
            };

            PersonService.SaveNewPerson( person, _rockContext );

            return new PersonService( _rockContext ).Get( person.Id );
        }

        private ReminderType CreateReminderType<TEntity>()
        {
            var reminderType = new ReminderType
            {
                Name = "Reminder Test " + Guid.NewGuid(),
                EntityTypeId = EntityTypeCache.GetId( typeof( TEntity ) ).Value,
                IsActive = true
            };

            new ReminderTypeService( _rockContext ).Add( reminderType );
            _rockContext.SaveChanges();

            return reminderType;
        }

        private Reminder CreateReminder( Person person )
        {
            var reminder = new Reminder
            {
                EntityId = person.PrimaryAlias.Id,
                ReminderTypeId = _personReminderType.Id,
                PersonAliasId = _currentPerson.PrimaryAlias.Id,
                ReminderDate = RockDateTime.Today.AddDays( 1 ),
                Note = "Original note"
            };

            new ReminderService( _rockContext ).Add( reminder );
            _rockContext.SaveChanges();

            return reminder;
        }

        private AttributeValue CreateAttributeValue()
        {
            var attribute = new AttributeService( _rockContext ).Queryable().First( a => a.EntityTypeId == null );
            var attributeValue = new AttributeValue
            {
                AttributeId = attribute.Id,
                EntityId = _subject.Id,
                Value = SettingValue
            };

            new AttributeValueService( _rockContext ).Add( attributeValue );
            _rockContext.SaveChanges();

            return attributeValue;
        }

        private void DenyViewOnPersonReminderTypes()
        {
            var entityTypeId = EntityTypeCache.GetId<PersonAlias>().Value;

            foreach ( var reminderType in new ReminderTypeService( _rockContext ).Queryable().Where( t => t.EntityTypeId == entityTypeId ).ToList() )
            {
                DenyView( reminderType );
            }
        }

        private void DenyView( IEntity entity )
        {
            new AuthService( _rockContext ).Add( new Auth
            {
                EntityTypeId = entity.TypeId,
                EntityId = entity.Id,
                Order = 0,
                Action = Authorization.VIEW,
                AllowOrDeny = "D",
                SpecialRole = SpecialRole.AllUsers
            } );
            _rockContext.SaveChanges();

            Authorization.Clear();
        }

        private int CountReminders( Person person )
        {
            var personAliasId = person.PrimaryAlias.Id;

            using ( var rockContext = new RockContext() )
            {
                return new ReminderService( rockContext ).Queryable().Count( r => r.EntityId == personAliasId );
            }
        }

        private static void AssertReminder( Guid reminderGuid, int reminderTypeId, string note )
        {
            using ( var rockContext = new RockContext() )
            {
                var reminder = new ReminderService( rockContext ).Get( reminderGuid );

                Assert.AreEqual( reminderTypeId, reminder.ReminderTypeId );
                Assert.AreEqual( note, reminder.Note );
            }
        }

        #endregion
    }
}
