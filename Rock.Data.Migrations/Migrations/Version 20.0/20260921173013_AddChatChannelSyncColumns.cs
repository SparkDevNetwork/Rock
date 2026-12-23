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
namespace Rock.Data.Migrations
{
    /// <summary>
    /// Adds chat visibility and ban settings and schedules the first sync.
    /// </summary>
    [SqlMigration( 20260921173013, "20.0" )]
    internal class AddChatChannelSyncColumns : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            Sql( "ALTER TABLE [dbo].[Group] ADD [CanViewMembersOverride] BIT NULL;" );
            Sql( "ALTER TABLE [dbo].[Group] ADD [IsChatSearchIndexedOverride] BIT NULL;" );
            Sql( "ALTER TABLE [dbo].[Group] ADD [ChatChannelFirstEnabledDateTime] DATETIME NULL;" );
            // Defaulted true so that adding the setting does not quietly hide the roster on every
            // group type that already exists. False is the restrictive value here.
            Sql( "ALTER TABLE [dbo].[GroupType] ADD [CanViewMembers] BIT NOT NULL DEFAULT (1);" );
            Sql( "ALTER TABLE [dbo].[GroupType] ADD [IsChatSearchIndexed] BIT NOT NULL DEFAULT (0);" );
            Sql( "ALTER TABLE [dbo].[GroupMember] ADD [ChatBannedUntil] DATETIME NULL;" );

            SeedChatPlatformSyncJob();
        }

        /// <summary>
        /// Adds the scheduled job that sends this organization's chat picture to the chat platform. It
        /// is inactive until chat is turned on.
        /// </summary>
        /// <remarks>
        /// Hourly by default, and the church may change it. Hourly is a starting point rather than a
        /// measured cadence. The picture is sent whole every time rather than as a list of changes,
        /// so a missed run costs nothing the next one does not put right, which is what lets the
        /// cadence be the church's own decision.
        /// </remarks>
        private void SeedChatPlatformSyncJob()
        {
            Sql( $@"
DECLARE @Now DATETIME = ( SELECT GETDATE() );

IF NOT EXISTS ( SELECT [Id] FROM [ServiceJob] WHERE [Guid] = '{Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB}' )
BEGIN
    INSERT INTO [ServiceJob]
    (
        [IsSystem]
        , [IsActive]
        , [Name]
        , [Description]
        , [Class]
        , [CronExpression]
        , [NotificationStatus]
        , [Guid]
        , [CreatedDateTime]
        , [ModifiedDateTime]
        , [HistoryCount]
    )
    VALUES
    (
        0
        , 0
        , 'Chat Platform Sync'
        , 'Sends this organization''s people, channels, memberships and badges to the chat platform, as a whole picture each time.'
        , 'Rock.Jobs.ChatPlatformSync'
        , '0 0 0/1 1/1 * ? *'
        , 1
        , '{Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB}'
        , @Now
        , @Now
        , 500
    );
END" );
        }
    }
}
