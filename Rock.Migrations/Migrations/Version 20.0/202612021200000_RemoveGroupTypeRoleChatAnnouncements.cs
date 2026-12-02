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
namespace Rock.Migrations
{
    using System;

    using Rock.Migrations.Migrations;

    /// <summary>
    /// Removes the chat right to post announcements from group type roles, since chat no longer has
    /// announcements, and has the chat sync projection send each membership without it.
    /// </summary>
    public partial class RemoveGroupTypeRoleChatAnnouncements : Rock.Migrations.RockMigration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            // The procedure first, since the one it replaces reads the column about to go.
            CreateProjectionProcedure( RockMigrationSQL._202612021200000_RemoveGroupTypeRoleChatAnnouncements_spChat_SyncProjection );

            DropColumn( "dbo.GroupTypeRole", "CanPostAnnouncements" );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            AddColumn( "dbo.GroupTypeRole", "CanPostAnnouncements", c => c.Boolean( nullable: false, defaultValue: false ) );

            // What was stored is gone, so the right goes back as it was first given: to the roles
            // chat treats as a moderator or an administrator, and to no other.
            Sql( "UPDATE [GroupTypeRole] SET [CanPostAnnouncements] = 1 WHERE [ChatRole] IN (1, 2);" );

            CreateProjectionProcedure( RockMigrationSQL._202611281500000_AddChatChannelSecurityRoleToChatSync_spChat_SyncProjection );
        }

        /// <summary>
        /// Replaces [spChat_SyncProjection] with the given text.
        /// </summary>
        /// <param name="createProcedureSql">The procedure's CREATE statement.</param>
        private void CreateProjectionProcedure( string createProcedureSql )
        {
            // A procedure keeps the ANSI_NULLS and QUOTED_IDENTIFIER settings it was created with,
            // whatever its caller's are, and this one gathers badge keys with an XML method that
            // fails outright without QUOTED_IDENTIFIER on. So both are pinned for the create and put
            // back afterwards.
            var isAnsiNullsOn = Convert.ToBoolean( SqlScalar( "SELECT CASE WHEN SESSIONPROPERTY('ANSI_NULLS') = 1 THEN 1 ELSE 0 END;" ) );
            var isQuotedIdentifierOn = Convert.ToBoolean( SqlScalar( "SELECT CASE WHEN SESSIONPROPERTY('QUOTED_IDENTIFIER') = 1 THEN 1 ELSE 0 END;" ) );

            Sql( "SET ANSI_NULLS ON;" );
            Sql( "SET QUOTED_IDENTIFIER ON;" );

            // Replace [spChat_SyncProjection] (dropping it first if it already exists).
            Sql( @"
IF EXISTS (SELECT * FROM sys.objects WHERE OBJECT_ID = OBJECT_ID(N'[dbo].[spChat_SyncProjection]') AND TYPE IN (N'P', N'PC'))
    DROP PROCEDURE [dbo].[spChat_SyncProjection];" );

            Sql( createProcedureSql );

            // Restore the original settings.
            Sql( $"SET ANSI_NULLS {( isAnsiNullsOn ? "ON" : "OFF" )};" );
            Sql( $"SET QUOTED_IDENTIFIER {( isQuotedIdentifierOn ? "ON" : "OFF" )};" );
        }
    }
}
