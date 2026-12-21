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
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility;
using Rock.Web.Cache;

namespace Rock.AI.Agent.Tests.Skills;

/// <summary>
/// The groups behind chat's direct messages are private conversations. These
/// tests check that no skill shows them, their titles or their members, or
/// changes who is in them, even for a person who may administer everything.
/// </summary>
[TestClass]
public class DirectMessageGroupTests
{
    private const int DirectMessageTypeId = 70;
    private const int SmallGroupTypeId = 71;
    private const int DirectMessageId = 700;
    private const int SmallGroupId = 710;
    private const string DirectMessageName = "Ted and Cindy";
    private const string SmallGroupName = "Decker Group";

    [TestMethod]
    public void LookupGroupTypes_LeavesOutDirectMessages()
    {
        using var setup = new Setup();

        var result = setup.CreateSkill<Rock.AI.Agent.Skills.GroupSkill>().LookupGroupTypes();

        AssertShowsOnlySmallGroup( result, "Small Group", "Direct Message" );
    }

    [TestMethod]
    public void GetGroupType_RefusesDirectMessages()
    {
        using var setup = new Setup();
        var skill = setup.CreateSkill<Rock.AI.Agent.Skills.GroupSkill>();

        Assert.AreEqual( ToolStatus.Success, skill.GetGroupType( Key( SmallGroupTypeId ) ).GetStatus() );
        Assert.AreEqual( ToolStatus.Error, skill.GetGroupType( Key( DirectMessageTypeId ) ).GetStatus() );
    }

    [TestMethod]
    public void ListGroups_LeavesOutDirectMessages()
    {
        using var setup = new Setup();
        var skill = setup.CreateSkill<Rock.AI.Agent.Skills.GroupSkill>();

        AssertShowsOnlySmallGroup( skill.ListGroups( null ), SmallGroupName, DirectMessageName );
        Assert.AreEqual( ToolStatus.Error, skill.ListGroups( groupTypeIdKey: Key( DirectMessageTypeId ) ).GetStatus() );
    }

    [TestMethod]
    public void ListGroupMembers_RefusesDirectMessages()
    {
        using var setup = new Setup();
        var skill = setup.CreateSkill<Rock.AI.Agent.Skills.GroupSkill>();

        Assert.AreEqual( ToolStatus.Success, skill.ListGroupMembers( Key( SmallGroupId ) ).GetStatus() );
        AssertRefused( skill.ListGroupMembers( Key( DirectMessageId ) ) );
    }

    [TestMethod]
    public void AddOrUpdateGroupMember_RefusesToAddSomeoneToADirectMessage()
    {
        using var setup = new Setup();
        var stranger = MockData.CreatePerson( setup.RockContext, "Stranger", "Person" );

        var result = setup.CreateSkill<Rock.AI.Agent.Skills.GroupSkill>()
            .AddOrUpdateGroupMember( groupIdKey: Key( DirectMessageId ), personIdKey: Key( stranger.Id ), roleIdKey: Key( DirectMessageTypeId * 10 ) );

        AssertRefused( result );
        Assert.IsFalse( setup.RockContext.Set<GroupMember>().Any( gm => gm.PersonId == stranger.Id ) );
    }

    [TestMethod]
    public void AddOrUpdateGroupMember_RefusesToChangeADirectMessageMember()
    {
        using var setup = new Setup();

        var result = setup.CreateSkill<Rock.AI.Agent.Skills.GroupSkill>()
            .AddOrUpdateGroupMember( groupMemberIdKey: Key( DirectMessageId * 10 ), status: GroupMemberStatus.Inactive );

        AssertRefused( result );
        Assert.AreEqual( GroupMemberStatus.Active, setup.RockContext.Set<GroupMember>().First( gm => gm.GroupId == DirectMessageId ).GroupMemberStatus );
    }

    [TestMethod]
    public void DeleteGroupMember_RefusesADirectMessageMember()
    {
        using var setup = new Setup();

        var result = setup.CreateSkill<Rock.AI.Agent.Skills.GroupSkill>().DeleteGroupMember( Key( DirectMessageId * 10 ) );

        AssertRefused( result );
        Assert.IsTrue( setup.RockContext.Set<GroupMember>().Any( gm => gm.GroupId == DirectMessageId ) );
    }

    [TestMethod]
    public void ListGroupMembershipsForPerson_LeavesOutDirectMessages()
    {
        using var setup = new Setup();

        var result = setup.CreateSkill<Rock.AI.Agent.Skills.PersonSkill>().ListGroupMembershipsForPerson( Key( setup.Person.Id ) );

        AssertShowsOnlySmallGroup( result, SmallGroupName, DirectMessageName );
    }

    [TestMethod]
    public void ListAuthorizationForEntity_RefusesDirectMessages()
    {
        using var setup = new Setup();
        var skill = setup.CreateSkill<Rock.AI.Agent.Skills.CoreAdministrationSkill>();
        var groupEntityTypeKey = Key( EntityTypeCache.Get<Rock.Model.Group>( true, setup.RockContext ).Id );

        Assert.AreEqual( ToolStatus.Success, skill.ListAuthorizationForEntity( groupEntityTypeKey, Key( SmallGroupId ), Authorization.VIEW ).GetStatus() );
        AssertRefused( skill.ListAuthorizationForEntity( groupEntityTypeKey, Key( DirectMessageId ), Authorization.VIEW ) );
    }

    [TestMethod]
    public void AddOrUpdateNote_RefusesDirectMessages()
    {
        using var setup = new Setup();
        var noteType = new Rock.Model.NoteType
        {
            Id = 10,
            Guid = Guid.NewGuid(),
            Name = "Group Note",
            UserSelectable = true,
            EntityTypeId = EntityTypeCache.Get<Rock.Model.Group>( true, setup.RockContext ).Id
        };
        setup.RockContext.Set<Rock.Model.NoteType>().Add( noteType );

        var skill = setup.CreateSkill<Rock.AI.Agent.Skills.NoteSkill>();

        AssertRefused( skill.AddOrUpdateNote( noteTypeIdKey: Key( noteType.Id ), entityIdKey: Key( DirectMessageId ), note: "A note." ) );
    }

    private static string Key( int id )
    {
        return IdHasher.Instance.GetHash( id );
    }

    private static void AssertRefused( AgentToolResult result )
    {
        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsFalse( result.ToJson().Contains( DirectMessageName ) );
    }

    private static void AssertShowsOnlySmallGroup( AgentToolResult result, string expected, string unexpected )
    {
        Assert.AreEqual( ToolStatus.Success, result.GetStatus() );

        var text = new[] { result.GetContent(), result.GetResults(), result.GetHistoryContent() }.ToJson();

        StringAssert.Contains( text, expected );
        Assert.IsFalse( text.Contains( unexpected ), text );
    }

    /// <summary>
    /// A person who may do everything, and is in both a direct message and a
    /// small group.
    /// </summary>
    private sealed class Setup : IDisposable
    {
        private readonly TestHelper.RockAppScope _scope;

        public RockContext RockContext { get; }

        public Rock.Model.Person Person { get; }

        public Setup()
        {
            _scope = TestHelper.CreateScopedRockApp();
            RockContext = _scope.App.CreateRockContext();
            Person = MockData.CreatePerson( RockContext, "Ted", "Decker" );

            MockAuthorizationHelper.AllowAllUsersByDefault( RockContext, Authorization.VIEW );
            MockAuthorizationHelper.AllowAllUsersByDefault( RockContext, Authorization.EDIT );
            MockAuthorizationHelper.AllowAllUsersByDefault( RockContext, Authorization.ADMINISTRATE );

            AddGroup( DirectMessageTypeId, Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid(), "Direct Message", DirectMessageId, DirectMessageName );
            AddGroup( SmallGroupTypeId, Guid.NewGuid(), "Small Group", SmallGroupId, SmallGroupName );
        }

        public TSkill CreateSkill<TSkill>()
            where TSkill : AgentSkillComponent
        {
            return AgentSkillTestFactory.CreateSkill<TSkill>( _scope.App, new TestAgentRequestContext( RockContext, Person, audienceType: AudienceType.Internal ) );
        }

        public void Dispose()
        {
            _scope.Dispose();
        }

        private void AddGroup( int groupTypeId, Guid groupTypeGuid, string groupTypeName, int groupId, string name )
        {
            var groupType = new GroupType { Id = groupTypeId, Guid = groupTypeGuid, Name = groupTypeName, GroupTerm = "Group", GroupMemberTerm = "Member" };
            var role = new GroupTypeRole { Id = groupTypeId * 10, Guid = Guid.NewGuid(), Name = "Member", GroupTypeId = groupTypeId, GroupType = groupType };
            var group = new Rock.Model.Group { Id = groupId, Guid = Guid.NewGuid(), Name = name, GroupTypeId = groupTypeId, GroupType = groupType, IsActive = true };
            var member = new GroupMember
            {
                Id = groupId * 10,
                Guid = Guid.NewGuid(),
                GroupId = groupId,
                Group = group,
                GroupTypeId = groupTypeId,
                GroupRoleId = role.Id,
                GroupRole = role,
                PersonId = Person.Id,
                Person = Person,
                GroupMemberStatus = GroupMemberStatus.Active,
                GroupMemberAttributeValues = new List<GroupMember.GroupMemberQueryableAttributeValue>()
            };

            groupType.Roles.Add( role );
            group.Members.Add( member );

            RockContext.Set<GroupType>().Add( groupType );
            RockContext.Set<GroupTypeRole>().Add( role );
            RockContext.Set<Rock.Model.Group>().Add( group );
            RockContext.Set<GroupMember>().Add( member );
        }
    }
}
