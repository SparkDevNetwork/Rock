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

namespace Rock.Data.Migrations;

/// <summary>
/// Leaves a person's alias or a group out of the chat sync when its Guid is all zeros, which chat
/// refuses together with everything sent beside it, reads a person merged away as the one they
/// were merged into, and tells chat of a ban while its room is closed as well.
/// </summary>
[SqlMigration( 20261222050000, "21.0" )]
internal class KeepChatRoomsClosed : Migration
{
    /// <summary>
    /// Applies the upgrade.
    /// </summary>
    public override void Up()
    {
        Sql( "DROP PROCEDURE IF EXISTS [dbo].[spChat_SyncProjection];" );
        SqlResource( "spChat_SyncProjection" );
    }
}
