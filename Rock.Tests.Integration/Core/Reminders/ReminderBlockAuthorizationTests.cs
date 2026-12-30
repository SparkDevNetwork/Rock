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
using System.Net;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Rock.Blocks.Reminders;
using Rock.Data;
#if NET
using Rock.Enums.Core;
#endif
using Rock.Model;
using Rock.Net;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared;
using Rock.Tests.Shared.TestFramework;
using Rock.ViewModels.Blocks.Reminders.ReminderLinks;
using Rock.ViewModels.Blocks.Reminders.ReminderList;
using Rock.Web.Cache;

using Authorization = Rock.Security.Authorization;

namespace Rock.Tests.Integration.Core.Reminders;

/// <summary>
/// Tests that the Reminder List and Reminder Links blocks only use an entity
/// when the person can view both the entity and a reminder type for it.
/// </summary>
[TestClass]
[TestCategory( "Core.Reminders" )]
public class ReminderBlockAuthorizationTests : DatabaseTestsBase
{
    private RockContext _rockContext;
    private Person _currentPerson;
    private Person _subject;
    private Group _group;
    private ReminderType _personReminderType;
    private ReminderType _groupReminderType;

    [ClassInitialize]
    public static void ClassInitialize( TestContext testContext )
    {
        // Rock does this at startup. Migrations leave some entity types without
        // a friendly name, and finding a page's context entity needs one.
        EntityTypeService.RegisterEntityTypes();
        EntityTypeCache.Clear();
    }

    [TestInitialize]
    public void TestInitialize()
    {
        _rockContext = new RockContext();

        _currentPerson = CreatePerson( "Current" );
        _subject = CreatePerson( "Subject" );
        _group = CreateGroup();
        _personReminderType = CreateReminderType<PersonAlias>();
        _groupReminderType = CreateReminderType<Group>();
    }

    [TestCleanup]
    public void TestCleanup()
    {
        // The database is shared by every test in the class.
        var reminderTypeService = new ReminderTypeService( _rockContext );
        var authService = new AuthService( _rockContext );
        var securedEntityTypeIds = new List<int>
        {
            EntityTypeCache.GetId<ReminderType>().Value,
            EntityTypeCache.GetId<Person>().Value,
            EntityTypeCache.GetId<Group>().Value
        };

        _rockContext.Set<Reminder>().RemoveRange( _rockContext.Set<Reminder>() );
        reminderTypeService.DeleteRange( reminderTypeService.Queryable().Where( t => t.Name.StartsWith( "Reminder Test" ) ) );
        authService.DeleteRange( authService.Queryable().Where( a => securedEntityTypeIds.Contains( a.EntityTypeId ) && a.EntityId != 0 && a.SpecialRole == SpecialRole.AllUsers ) );
        _rockContext.SaveChanges();
        _rockContext.Dispose();

        Authorization.Clear();
    }

    #region Reminder List

    [TestMethod]
    public void List_WithViewablePerson_ReturnsSelectedPersonAndReminders()
    {
        CreateReminder( _personReminderType, _subject.PrimaryAlias.Id );

        var bag = LoadList<PersonAlias>( _subject.PrimaryAlias.Id );

        Assert.AreEqual( "Subject Remindertest", bag.SelectedEntity.Text );
        Assert.AreEqual( _subject.PrimaryAlias.Guid.ToString(), bag.SelectedEntity.Value );
        Assert.AreEqual( 1, bag.Reminders.Count );
    }

    [TestMethod]
    public void List_WithUnviewablePerson_DoesNotReturnSelectedPerson()
    {
        DenyView( _subject );

        var bag = LoadList<PersonAlias>( _subject.PrimaryAlias.Id );

        Assert.IsNull( bag.SelectedEntity );
    }

    [TestMethod]
    public void List_WithoutViewablePersonReminderType_DoesNotReturnSelectedPerson()
    {
        DenyViewOnReminderTypes<PersonAlias>();

        var bag = LoadList<PersonAlias>( _subject.PrimaryAlias.Id );

        Assert.IsNull( bag.SelectedEntity );
    }

    [TestMethod]
    public void List_WithViewableGroup_ReturnsSelectedGroup()
    {
        AllowView( _group );

        var bag = LoadList<Group>( _group.Id );

        Assert.AreEqual( "Remindertest Group", bag.SelectedEntity.Text );
        Assert.AreEqual( _group.Guid.ToString(), bag.SelectedEntity.Value );
    }

    [TestMethod]
    public void List_WithUnviewableGroup_DoesNotReturnSelectedGroup()
    {
        DenyView( _group );

        var bag = LoadList<Group>( _group.Id );

        Assert.IsNull( bag.SelectedEntity );
    }

    [TestMethod]
    public void List_WithoutViewableGroupReminderType_DoesNotReturnSelectedGroup()
    {
        AllowView( _group );
        DenyViewOnReminderTypes<Group>();

        var bag = LoadList<Group>( _group.Id );

        Assert.IsNull( bag.SelectedEntity );
    }

    #endregion Reminder List

    #region Reminder Links

    [TestMethod]
    public void LinksLoad_WithViewablePerson_ReturnsNameAndReminderTypes()
    {
        var bag = LoadLinks<Person>( _subject.Guid );

        Assert.AreEqual( "Subject Remindertest", bag.EntityDescription );
        Assert.IsTrue( bag.CanAddReminder );
        Assert.IsTrue( bag.ReminderTypes.Any( t => t.Value == _personReminderType.Id.ToString() ) );
    }

    [TestMethod]
    public void LinksLoad_WithoutReminderTypeForEntityType_ReturnsNothing()
    {
        var attributeValue = CreateAttributeValue();

        var bag = LoadLinks<AttributeValue>( attributeValue.Guid );

        Assert.IsNull( bag.EntityDescription );
        Assert.IsFalse( bag.CanAddReminder );
        Assert.AreEqual( 0, bag.ReminderTypes.Count );
    }

    [TestMethod]
    public void LinksLoad_WithUnviewablePerson_ReturnsNothing()
    {
        DenyView( _subject );

        var bag = LoadLinks<Person>( _subject.Guid );

        Assert.IsNull( bag.EntityDescription );
        Assert.IsFalse( bag.CanAddReminder );
    }

    [TestMethod]
    public void LinksLoad_WithoutViewableReminderType_ReturnsNothing()
    {
        DenyViewOnReminderTypes<PersonAlias>();

        var bag = LoadLinks<Person>( _subject.Guid );

        Assert.IsNull( bag.EntityDescription );
        Assert.IsFalse( bag.CanAddReminder );
    }

    [TestMethod]
    public void LinksSave_WithViewablePerson_AddsReminder()
    {
        var result = SaveLinks();

        Assert.AreEqual( HttpStatusCode.OK, result.StatusCode );
        Assert.AreEqual( 1, CountReminders() );
    }

    [TestMethod]
    public void LinksSave_WithUnviewablePerson_IsRefused()
    {
        DenyView( _subject );

        var result = SaveLinks();

        Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
        Assert.AreEqual( 0, CountReminders() );
    }

    [TestMethod]
    public void LinksSave_WithUnviewableReminderType_IsRefused()
    {
        DenyView( _personReminderType );

        var result = SaveLinks();

        Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
        Assert.AreEqual( 0, CountReminders() );
    }

    #endregion Reminder Links

    #region Support Methods

    /// <summary>
    /// Loads the Reminder List block with the entity in the page parameters.
    /// </summary>
    private GetRemindersResponseBag LoadList<TEntity>( int entityId )
    {
        var block = new ReminderList
        {
            BlockCache = new BlockCache
            {
                AttributeValues = new Dictionary<string, AttributeValueCache>
                {
                    ["ShowFilters"] = new AttributeValueCache { Value = "True" }
                }
            },
            RequestContext = CreateRequestContext( new Dictionary<string, string>
            {
                ["EntityTypeId"] = EntityTypeCache.GetId( typeof( TEntity ) ).ToString(),
                ["EntityId"] = entityId.ToString()
            } ),
            RockContext = _rockContext
        };

        var result = block.GetReminders();

        Assert.AreEqual( HttpStatusCode.OK, result.StatusCode );

        return ( GetRemindersResponseBag ) result.Content;
    }

    private ReminderLinksContextDataBag LoadLinks<TEntity>( Guid entityGuid )
    {
        var result = CreateLinksBlock<TEntity>( entityGuid ).GetReminderLinksData();

        Assert.AreEqual( HttpStatusCode.OK, result.StatusCode );

        return ( ReminderLinksContextDataBag ) result.Content;
    }

    private Rock.Blocks.BlockActionResult SaveLinks()
    {
        return CreateLinksBlock<Person>( _subject.Guid ).SaveReminder( new SaveReminderRequestBag
        {
            ReminderTypeId = _personReminderType.Id,
            ReminderDate = RockDateTime.Today.AddDays( 1 ),
            Note = "New note"
        } );
    }

    /// <summary>
    /// Creates the Reminder Links block on a page that takes its context
    /// entity from a page parameter, the same way a real page does.
    /// </summary>
    private ReminderLinks CreateLinksBlock<TEntity>( Guid entityGuid )
    {
        var page = new Page
        {
            InternalName = "Reminder Test",
            PageTitle = "Reminder Test",
            BrowserTitle = "Reminder Test",
            LayoutId = PageCache.Get( SystemGuid.Page.NOTIFICATION_LIST.AsGuid() ).LayoutId
        };

        page.PageContexts.Add( new PageContext
        {
            Entity = typeof( TEntity ).FullName,
            IdParameter = "ContextKey"
        } );

        new PageService( _rockContext ).Add( page );
        _rockContext.SaveChanges();

        var pageCache = PageCache.Get( page.Id );
        var requestContext = CreateRequestContext( new Dictionary<string, string>
        {
            ["ContextKey"] = entityGuid.ToString()
        } );
        requestContext.PrepareRequestForPage( pageCache );

        return new ReminderLinks
        {
            BlockCache = new BlockCache(),
            PageCache = pageCache,
            RequestContext = requestContext,
            RockContext = _rockContext
        };
    }

    private RockRequestContext CreateRequestContext( Dictionary<string, string> pageParameters )
    {
        var requestContext = new Mock<RockRequestContext>
        {
            CallBase = true
        };

        requestContext.Setup( c => c.CurrentPerson ).Returns( _currentPerson );
        requestContext.Object.SetPageParameters( pageParameters );

        return requestContext.Object;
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

    /// <summary>
    /// Creates a group. Only staff roles can view groups by default, so call
    /// <see cref="AllowView"/> when the current person needs to see it.
    /// </summary>
    private Group CreateGroup()
    {
        var group = new Group
        {
            Name = "Remindertest Group",
            GroupTypeId = GroupTypeCache.GetId( SystemGuid.GroupType.GROUPTYPE_GENERAL.AsGuid() ).Value
        };

        new GroupService( _rockContext ).Add( group );
        _rockContext.SaveChanges();

        return group;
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

    private void CreateReminder( ReminderType reminderType, int entityId )
    {
        new ReminderService( _rockContext ).Add( new Reminder
        {
            EntityId = entityId,
            ReminderTypeId = reminderType.Id,
            PersonAliasId = _currentPerson.PrimaryAlias.Id,
            ReminderDate = RockDateTime.Today.AddDays( -1 ),
            Note = "Original note"
        } );
        _rockContext.SaveChanges();
    }

    private AttributeValue CreateAttributeValue()
    {
        var attribute = new AttributeService( _rockContext ).Queryable().First( a => a.EntityTypeId == null );
        var attributeValue = new AttributeValue
        {
            AttributeId = attribute.Id,
            EntityId = _subject.Id,
            Value = "Reminder test setting value"
        };

        new AttributeValueService( _rockContext ).Add( attributeValue );
        _rockContext.SaveChanges();

        return attributeValue;
    }

    private void DenyViewOnReminderTypes<TEntity>()
    {
        var entityTypeId = EntityTypeCache.GetId( typeof( TEntity ) ).Value;

        foreach ( var reminderType in new ReminderTypeService( _rockContext ).Queryable().Where( t => t.EntityTypeId == entityTypeId ).ToList() )
        {
            DenyView( reminderType );
        }
    }

    private void AllowView( IEntity entity )
    {
        AddViewRule( entity, "A" );
    }

    private void DenyView( IEntity entity )
    {
        AddViewRule( entity, "D" );
    }

    private void AddViewRule( IEntity entity, string allowOrDeny )
    {
        new AuthService( _rockContext ).Add( new Auth
        {
            EntityTypeId = entity.TypeId,
            EntityId = entity.Id,
            Order = 0,
            Action = Authorization.VIEW,
            AllowOrDeny = allowOrDeny,
            SpecialRole = SpecialRole.AllUsers
        } );
        _rockContext.SaveChanges();

        Authorization.Clear();
    }

    private int CountReminders()
    {
        using var rockContext = new RockContext();
        var personAliasId = _subject.PrimaryAlias.Id;

        return new ReminderService( rockContext ).Queryable().Count( r => r.EntityId == personAliasId );
    }

    #endregion Support Methods
}
