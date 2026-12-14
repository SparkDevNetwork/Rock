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
using System.Collections.Generic;

using Rock.Data;
using Rock.Security;

namespace Rock.Model
{
    public partial class ChatBot
    {
        #region Constants

        /// <summary>
        /// The security action that lets a person post as the bot from the Chat Bots page.
        /// </summary>
        public const string PostAction = "Post";

        #endregion Constants

        #region Properties

        /// <summary>
        /// Gets the actions that may be secured on a bot: Rock's own, and Post. View reads the
        /// bot's posts in channels the person can read; Edit makes a bot, changes it, turns it on
        /// or off and sees the workflows posting as it.
        /// </summary>
        /// <value>
        /// The supported actions.
        /// </value>
        public override Dictionary<string, string> SupportedActions
        {
            get
            {
                var supportedActions = base.SupportedActions;
                supportedActions.AddOrReplace( PostAction, "The roles and/or users that may post as this bot from the Chat Bots page." );

                return supportedActions;
            }
        }

        #endregion Properties

        #region Methods

        /// <summary>
        /// Returns the bot's description.
        /// </summary>
        /// <returns>The description.</returns>
        public override string ToString()
        {
            return Description ?? string.Empty;
        }

        #endregion Methods
    }
}
