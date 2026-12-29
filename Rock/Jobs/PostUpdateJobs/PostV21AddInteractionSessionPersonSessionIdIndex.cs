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
using System.ComponentModel;

using Rock.Attribute;
using Rock.Data;
using Rock.Model;

namespace Rock.Jobs
{
    /// <summary>
    /// Run once job for v21.0 to add an index on the PersonSessionId column of the InteractionSession table.
    /// </summary>
    [DisplayName( "Rock Update Helper v21.0 - Add InteractionSession PersonSessionId Index" )]
    [Description( "This job will add an index on the PersonSessionId column of the InteractionSession table." )]

    [IntegerField( "Command Timeout",
        Key = AttributeKey.CommandTimeout,
        Description = "Maximum amount of time (in seconds) to wait for each SQL command to complete. On a large database, this could take several minutes or more.",
        IsRequired = false,
        DefaultIntegerValue = 14400 )]

    public class PostV21AddInteractionSessionPersonSessionIdIndex : RockJob
    {
        private static class AttributeKey
        {
            public const string CommandTimeout = "CommandTimeout";
        }

        /// <inheritdoc />
        public override void Execute()
        {
            // Get the configured timeout, or default to 240 minutes if it is blank.
            var commandTimeout = GetAttributeValue( AttributeKey.CommandTimeout ).AsIntegerOrNull() ?? 14400;
            var jobMigration = new JobMigration( commandTimeout );

            // Development databases that ran an earlier version of the AddPersonSessionModel
            // migration already have this index, so only create it when it is missing.
            jobMigration.Sql( @"
IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [name] = N'IX_PersonSessionId' AND [object_id] = OBJECT_ID( N'[dbo].[InteractionSession]' ) )
BEGIN
    CREATE NONCLUSTERED INDEX [IX_PersonSessionId] ON [dbo].[InteractionSession] ( [PersonSessionId] ASC );
END" );

            ServiceJobService.DeleteJob( GetJobId() );
        }
    }
}
