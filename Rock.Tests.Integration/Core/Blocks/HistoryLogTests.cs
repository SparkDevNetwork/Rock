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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Rock.Blocks.Core;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Tests.Integration.Communication.Chat.Platform.Sync;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.ViewModels.Core.Grid;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Core.Blocks;

/// <summary>
/// Which lines of a person's history the History Log block shows to whom.
/// </summary>
[TestClass]
public class HistoryLogTests : DatabaseTestsBase
{
    private static readonly Guid HistoryLogBlockType = Guid.Parse( "C6C2DF41-A50D-4975-B21C-4EFD6FF3E8D0" );

    /// <summary>
    /// A line is hidden from somebody who may not view the record it is about, and only that line:
    /// a record of another type can have the same number.
    /// </summary>
    [TestMethod]
    public void OnlyTheLinesAboutARecordTheViewerMayNotSeeAreHidden()
    {
        using var fixture = new ChatSyncProjectionFixture();
        var person = fixture.AddPerson( "Reyes" );
        var staff = fixture.AddPerson( "Staff" );
        fixture.AddMember( SystemGuid.Group.GROUP_STAFF_MEMBERS.AsGuid(), staff );
        var closed = fixture.AddChannel( fixture.SharedGroupTypeId, "Closed" );
        var groupTypeId = EntityTypeCache.GetId<Rock.Model.Group>().Value;

        using var context = new RockContext();
        var groupId = new GroupService( context ).Get( closed ).Id;
        var rule = new Auth { EntityTypeId = groupTypeId, EntityId = groupId, Action = Authorization.VIEW, AllowOrDeny = "D", SpecialRole = SpecialRole.AllUsers };
        new AuthService( context ).Add( rule );

        void AddLine( string caption, int? relatedTypeId, int? relatedId )
        {
            new HistoryService( context ).Add( new History
            {
                EntityTypeId = EntityTypeCache.GetId<Person>().Value,
                EntityId = person,
                CategoryId = CategoryCache.GetId( SystemGuid.Category.HISTORY_PERSON_DEMOGRAPHIC_CHANGES.AsGuid() ).Value,
                Verb = "MODIFY",
                ChangeType = "Property",
                ValueName = caption,
                Caption = caption,
                RelatedEntityTypeId = relatedTypeId,
                RelatedEntityId = relatedId
            } );
        }

        AddLine( "The closed group", groupTypeId, groupId );
        AddLine( "The place with its number", EntityTypeCache.GetId<Location>(), groupId );
        AddLine( "A number of no type", null, groupId );
        AddLine( "Nothing else", null, null );
        context.SaveChanges();
        Authorization.Clear();

        try
        {
            var shown = LinesFor( person, staff );

            Assert.IsFalse( shown.Contains( "The closed group" ) );
            StringAssert.Contains( shown, "The place with its number" );
            StringAssert.Contains( shown, "A number of no type" );
            StringAssert.Contains( shown, "Nothing else" );
        }
        finally
        {
            new AuthService( context ).Delete( rule );
            context.SaveChanges();
            Authorization.Clear();
        }
    }

    /// <summary>
    /// Everything the History Log block of a person's page lists to somebody, as one text.
    /// </summary>
    internal static string LinesFor( int personId, int viewerId )
    {
        using var context = new RockContext();
        var service = new PersonService( context );
        var request = ChatSyncProjectionFixture.RequestFor( service.Get( viewerId ), new Mock<IRockResponseContext>().Object );
        request.SetContextEntity( service.Get( personId ) );
        var blockTypeId = BlockTypeCache.Get( HistoryLogBlockType ).Id;
        var blockCache = new BlockService( context ).Queryable().Where( b => b.BlockTypeId == blockTypeId ).ToList()
            .Select( b => BlockCache.Get( b.Id ) )
            .First( b => b.GetAttributeValue( "ContextEntityType" ).AsGuid() == SystemGuid.EntityType.PERSON.AsGuid() );

        var block = new HistoryLog { RockContext = context, RequestContext = request, BlockCache = blockCache, PageCache = blockCache.Page };

        return ( ( GridDataBag ) block.GetGridData().Content ).Rows.ToJson();
    }
}
