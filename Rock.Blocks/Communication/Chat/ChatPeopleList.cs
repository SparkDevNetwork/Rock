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

using Rock.Communication.Chat.Platform.Doors;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks.Communication.Chat.ChatConfiguration;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// The Chat Administrators or the banned people, as Chat Configuration shows and changes them: the
    /// active members of one Rock group, under that group's own security.
    /// </summary>
    internal sealed class ChatPeopleList
    {
        private readonly RockContext _rockContext;
        private readonly Person _person;
        private readonly Rock.Model.Group _group;

        /// <summary>
        /// Opens one of the lists.
        /// </summary>
        /// <param name="groupGuid">The group that keeps it.</param>
        /// <param name="person">Whoever looks, whose rights on the group count.</param>
        /// <param name="rockContext">The context to read and save in.</param>
        internal ChatPeopleList( string groupGuid, Person person, RockContext rockContext )
        {
            _rockContext = rockContext;
            _person = person;
            _group = new GroupService( rockContext ).Get( groupGuid.AsGuid() );
        }

        /// <summary>
        /// Whether the person looking may add to the group and take from it.
        /// </summary>
        internal bool IsEditable => _group?.IsAuthorized( Authorization.EDIT, _person ) == true;

        /// <summary>
        /// Whether a group sync keeps the list, and would undo a change made by hand.
        /// </summary>
        internal bool IsSynced => _group != null && new GroupSyncService( _rockContext ).Queryable().Any( s => s.GroupId == _group.Id );

        /// <summary>
        /// The list as Rock has it now.
        /// </summary>
        /// <returns>The list, or null where there is no such group or the person looking may not view it.</returns>
        internal ChatConfigurationPeopleBag Read()
        {
            if ( _group?.IsAuthorized( Authorization.VIEW, _person ) != true )
            {
                return null;
            }

            // Somebody may hold two roles in the group, and is one person on the list.
            var members = new GroupMemberService( _rockContext ).Queryable()
                .Where( m => m.GroupId == _group.Id && m.GroupMemberStatus == GroupMemberStatus.Active && m.Person.PrimaryAliasGuid.HasValue )
                .Select( m => new { m.Id, m.PersonId, AliasGuid = m.Person.PrimaryAliasGuid.Value, m.Note, m.DateTimeAdded } )
                .ToList()
                .GroupBy( m => m.PersonId )
                .Select( g => g.OrderBy( m => m.Id ).First() )
                .ToList();
            var people = ChatReports.PeopleByAlias( members.Select( m => m.AliasGuid ), _rockContext );

            return new ChatConfigurationPeopleBag
            {
                IsEditable = IsEditable,
                IsSynced = IsSynced,
                People = members
                    .Select( m => new ChatConfigurationPersonBag
                    {
                        Key = IdHasher.Instance.GetHash( m.Id ),
                        Person = people[m.AliasGuid],
                        Note = m.Note,
                        AddedDateTime = m.DateTimeAdded
                    } )
                    .OrderBy( p => p.Person.LastName, StringComparer.CurrentCultureIgnoreCase )
                    .ThenBy( p => p.Person.NickName, StringComparer.CurrentCultureIgnoreCase )
                    .ToList()
            };
        }

        /// <summary>
        /// Puts somebody on the list.
        /// </summary>
        /// <param name="personAliasGuid">The person.</param>
        /// <param name="note">Why, or null to leave what the row says.</param>
        /// <returns>Null, or why they could not be, and then nothing was saved.</returns>
        internal string Add( Guid personAliasGuid, string note )
        {
            var person = new PersonAliasService( _rockContext ).GetPerson( personAliasGuid );
            if ( person == null || person.IsDeceased )
            {
                return "Rock could not find that person.";
            }

            var isOnList = new GroupMemberService( _rockContext ).Queryable()
                .Any( m => m.GroupId == _group.Id && m.PersonId == person.Id && m.GroupMemberStatus == GroupMemberStatus.Active );

            if ( isOnList && note.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var member = ChatDoorHelper.AddOrRestoreMember( _rockContext, _group.Id, person.Id );
            member.Note = note.IsNotNullOrWhiteSpace() ? note.Trim() : member.Note;

            if ( !isOnList )
            {
                // A row brought back would otherwise tell of the first time, and why that was.
                member.DateTimeAdded = RockDateTime.Now;
                member.Note = note?.Trim();
            }

            if ( !member.IsValidGroupMember( _rockContext ) )
            {
                return string.Join( " ", member.ValidationResults.Select( r => r.ErrorMessage ) );
            }

            _rockContext.SaveChanges();

            return null;
        }

        /// <summary>
        /// Takes somebody off the list, in every role they hold there. One who is off it already stays off.
        /// </summary>
        /// <param name="key">The row's key, as the list gave it.</param>
        /// <returns>Null, or why they could not be, and then nothing was saved.</returns>
        internal string Remove( string key )
        {
            var service = new GroupMemberService( _rockContext );
            var memberId = IdHasher.Instance.GetId( key );
            var personId = service.Queryable( true ).Where( m => m.Id == memberId && m.GroupId == _group.Id ).Select( m => ( int? ) m.PersonId ).FirstOrDefault();

            foreach ( var member in service.Queryable( true ).Where( m => m.GroupId == _group.Id && m.PersonId == personId ).ToList() )
            {
                if ( !service.CanDelete( member, out var problem ) )
                {
                    return problem;
                }

                service.Delete( member );
            }

            _rockContext.SaveChanges();

            return null;
        }
    }
}
