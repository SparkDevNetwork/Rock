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
namespace Rock.Data.Migrations;

/// <summary>
/// Adds the Escape filter to the Message merge field in the Fallback Chat Notification system communication.
/// </summary>
/// <seealso cref="Rock.Data.Migration" />
[SqlMigration( 20261201211707, "18.10", ReplacesHotFixNumber = 355 )]
internal class EscapeFallbackChatNotificationMessage : Migration
{
    /// <summary>
    /// Operations to be performed during the upgrade process.
    /// </summary>
    public override void Up()
    {
        /*
            12/01/2026 - CH

            Only the Message token is replaced, so any other edits an admin made
            to the body are kept. A body that no longer contains the plain token
            is left alone, so running this again changes nothing.

            Reason: Show the chat message as text in the fallback notification email.
        */
        Sql( @"
UPDATE [SystemCommunication]
   SET [Body] = REPLACE( [Body], N'{{ Message }}', N'{{ Message | Escape }}' )
 WHERE [Guid] = '007C9AA2-057C-412F-A1F1-04805300D523'
   AND [Body] LIKE N'%{{ Message }}%'" );
    }
}
