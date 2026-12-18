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
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Utility.Enums;

namespace Rock.Jobs
{
    /// <summary>
    /// Processes Elevated Security
    /// </summary>
    [DisplayName( "Process Elevated Security" )]
    [Description( "Updates the person account protection profiles." )]

    public class ProcessElevatedSecurity : RockJob
    {
        #region Constructor

        /// <summary> 
        /// Empty constructor for job initialization
        /// <para>
        /// Jobs require a public empty constructor so that the
        /// scheduler can instantiate the class whenever it needs.
        /// </para>
        /// </summary>
        public ProcessElevatedSecurity()
        {
        }

        #endregion Constructor

        #region fields

        /// <summary>
        /// The job status messages
        /// </summary>
        private List<string> _jobStatusMessages = null;

        #endregion

        /// <summary>
        /// Updates the person account protection profile.
        /// </summary>
        /// <returns></returns>
        private int UpdatePersonAccountProtectionProfile()
        {
            var rowsUpdated = 0;
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                rowsUpdated = PersonService.UpdateAccountProtectionProfileAll( rockContext );
            }

            return rowsUpdated;
        }

        /// <inheritdoc/>
        public override string GetAgentInstructions()
        {
            return """
                Updates the account protection profile of each person from their logins, groups, and giving data. A higher profile adds limits, such as who can merge the record. It sends no messages.

                This job takes no settings.
                """;
        }

        /// <inheritdoc cref="RockJob.Execute()" />
        public override void Execute()
        {
            _jobStatusMessages = new List<string>();
            var rowsUpdated = UpdatePersonAccountProtectionProfile();
            if ( rowsUpdated > 0 )
            {
                _jobStatusMessages.Add( $"{rowsUpdated} account protection {"profile".PluralizeIf( rowsUpdated > 1 )} updated" );
            }

            if ( _jobStatusMessages.Any() )
            {
                this.UpdateLastStatusMessage( _jobStatusMessages.AsDelimited( ", ", " and " ) );
            }
            else
            {
                this.UpdateLastStatusMessage( "No processed account protection profiles." );
            }
        }
    }
}
