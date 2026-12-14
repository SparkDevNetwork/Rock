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
using System.Linq;

using Rock.Web.Cache;

namespace Rock.Model
{
    public partial class ChatBotService
    {
        /// <summary>
        /// Makes a bot with its own person: a REST user with no login, named for the bot, so chat
        /// shows the bot's name and photo on every post as it shows anyone's. Saved by the caller.
        /// </summary>
        /// <param name="name">The bot's name.</param>
        /// <param name="description">What it posts about.</param>
        /// <param name="photoId">Its photo's binary file, or null for none.</param>
        /// <returns>The bot, added to this service's context with its person.</returns>
        internal ChatBot Create( string name, string description, int? photoId )
        {
            var person = new Person
            {
                // A REST user's name is its last name alone, as Rock's REST keys are named.
                LastName = name,
                RecordTypeValueId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_RESTUSER.AsGuid() ),
                RecordStatusValueId = DefinedValueCache.GetId( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE.AsGuid() ),
                PhotoId = photoId
            };

            new PersonService( ( Data.RockContext ) Context ).Add( person );

            var bot = new ChatBot
            {
                Person = person,
                Description = description,
                IsActive = true
            };

            Add( bot );

            return bot;
        }

        /// <summary>
        /// Whether a person is a bot's own person. Read through the unique index on the person, so
        /// the session gate and the direct message door ask it on every call at a seek's cost.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <returns><c>true</c> where a bot is this person.</returns>
        public bool IsBotPerson( int personId )
        {
            return Queryable().Any( b => b.PersonId == personId );
        }
    }
}
