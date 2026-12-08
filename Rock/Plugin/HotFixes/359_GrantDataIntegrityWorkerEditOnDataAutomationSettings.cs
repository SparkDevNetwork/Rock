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

using Rock.Model;
using Rock.Security;

namespace Rock.Plugin.HotFixes
{
    /// <summary>
    /// Adds a rule allowing the RSR - Data Integrity Worker role to edit the Data Automation Settings block.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 359, "17.14" )]
    public class GrantDataIntegrityWorkerEditOnDataAutomationSettings : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            /*
                12/08/2026 - MSE

                Saving the Data Automation Settings block now needs Edit or Administrate on
                the block. The stock Data Integrity Settings page gives the RSR - Data Integrity
                Worker role only View, so without this rule those workers would lose Save.
                The rule is appended after any existing rules so an administrator's own block
                rules still win, and the helper skips it if the role already has an Edit rule
                on the block or the block no longer exists.

                Reason: Keep Data Integrity Workers able to save data automation settings.
            */
            RockMigrationHelper.AddSecurityAuthForBlock( "AD705C56-1451-4FD6-BDC3-66072F54034D",
                int.MaxValue,
                Authorization.EDIT,
                true,
                SystemGuid.Group.GROUP_DATA_INTEGRITY_WORKER,
                SpecialRole.None,
                "ED236D61-621A-4C9B-878A-7D862D3D8294" );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
        }
    }
}
