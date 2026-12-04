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
    using Rock.Model;
    using Rock.Security;

    /// <summary>
    /// Adds the Chat Reports queue after Chat Administrator Reads and the page for one report's
    /// case under it, with their blocks, routes and the rules for who may open them: Rock
    /// administrators and Chat Administrators, nobody else. Adds the email that tells Chat
    /// Administrators a report needs review.
    /// </summary>
    public partial class AddChatReportsPages : Rock.Migrations.RockMigration
    {
        private const string ListEntityTypeGuid = "7A4A9223-FAE4-4B3F-9957-4E503A86B24A";

        private const string ListBlockTypeGuid = "17958D8F-340F-4C60-9B34-A87CE33CE6A6";

        private const string DetailEntityTypeGuid = "68963F69-E03D-4A20-A2F4-CEB2461770D3";

        private const string DetailBlockTypeGuid = "9C2742D3-6C2C-4F29-9253-8DB9F17A6A74";

        private const string ListRouteGuid = "F3C1C79F-15C4-4C35-AFF2-06F4F018B460";

        private const string DetailRouteGuid = "CD9F3FC3-B4FC-4478-959D-21340B8E2BED";

        private const string ListBlockGuid = "469E0762-5FE3-4BF3-8689-08021105CE40";

        private const string DetailBlockGuid = "E4D3B83A-C58E-406D-BC8F-3BA0B47F6B41";

        private const string FullWidthLayoutGuid = "D65F783D-87A9-4CC9-8110-E83466A0EADB";

        private const string RockRmsSiteGuid = "C2D29296-6A87-47A9-A753-EE4E9159C4C4";

        /// <summary>
        /// The alert's body. The church may edit it; the merge fields are named in the events
        /// job's own code. It carries why a report was made, where for a channel, and a link,
        /// never what was said nor who reported or was reported, so neither the mail provider nor
        /// an inbox holds who is accused of what. Rock orange stands in for the church's colour on
        /// the button, since an email cannot read the theme; the link's text sits on a span the
        /// shared header never styles, as in the missed chat email.
        /// </summary>
        internal const string CaseOpenedBody = @"{{ 'Global' | Attribute:'EmailHeader' }}
<h1 style=""color:#0D1117;font-size:20px;line-height:1.3;margin:0 0 6px;"">A chat report needs review</h1>
<p style=""color:#3D444D;margin:0 0 6px;"">Someone reported {% if ChatCase.IsMessage %}a message{% else %}a person{% endif %} in {{ ChatCase.Room | Escape }}.</p>
<p style=""color:#3D444D;margin:0 0 18px;"">Reason: {{ ChatCase.Reasons | Escape }}</p>
<p style=""margin:0 0 18px;""><a href=""{{ ChatCase.Link | Escape }}"" style=""display:inline-block;background:#CD4B00;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;padding:9px 16px;border-radius:8px;""><span style=""color:#ffffff;"">Review the report</span></a></p>
<p style=""color:#66667E;font-size:12.5px;margin:18px 0 0;padding-top:18px;border-top:1px solid #E4E4EC;"">You got this because you are a Chat Administrator. The report's details are on its page in Rock, not in this email.</p>
{{ 'Global' | Attribute:'EmailFooter' }}";

        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            // Rock registers a block type when it starts, but the blocks below need theirs to name now.
            RockMigrationHelper.UpdateEntityType( "Rock.Blocks.Communication.Chat.ChatReports", "Chat Reports", "Rock.Blocks.Communication.Chat.ChatReports, Rock.Blocks, Version=20.0.2.0, Culture=neutral, PublicKeyToken=null", false, false, ListEntityTypeGuid );
            RockMigrationHelper.AddOrUpdateEntityBlockType( "Chat Reports", "Lists the chat messages and people members reported, and the messages moderators removed, for a moderator to review.", "Rock.Blocks.Communication.Chat.ChatReports", "Communication > Chat", ListBlockTypeGuid );
            RockMigrationHelper.UpdateEntityType( "Rock.Blocks.Communication.Chat.ChatReportDetail", "Chat Report Detail", "Rock.Blocks.Communication.Chat.ChatReportDetail, Rock.Blocks, Version=20.0.2.0, Culture=neutral, PublicKeyToken=null", false, false, DetailEntityTypeGuid );
            RockMigrationHelper.AddOrUpdateEntityBlockType( "Chat Report Detail", "One chat report's case, with its reports and history, and the moderator's actions on it.", "Rock.Blocks.Communication.Chat.ChatReportDetail", "Communication > Chat", DetailBlockTypeGuid );

            RockMigrationHelper.AddPage( true, Rock.SystemGuid.Page.COMMUNICATIONS_ROCK_SETTINGS, FullWidthLayoutGuid, "Chat Reports", "Chat messages and people members reported, for a moderator to review.", Rock.SystemGuid.Page.CHAT_REPORTS, "ti ti-flag", Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS );
            RockMigrationHelper.AddOrUpdatePageRoute( Rock.SystemGuid.Page.CHAT_REPORTS, "communications/chat-reports", ListRouteGuid );
            RockMigrationHelper.AddBlock( true, Rock.SystemGuid.Page.CHAT_REPORTS.AsGuid(), null, RockRmsSiteGuid.AsGuid(), ListBlockTypeGuid.AsGuid(), "Chat Reports", "Main", @"", @"", 0, ListBlockGuid );

            RockMigrationHelper.AddPage( true, Rock.SystemGuid.Page.CHAT_REPORTS, FullWidthLayoutGuid, "Chat Report Detail", "One chat report's case.", Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, "ti ti-flag" );
            RockMigrationHelper.AddOrUpdatePageRoute( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, "communications/chat-reports/{CaseId}", DetailRouteGuid );
            RockMigrationHelper.AddBlock( true, Rock.SystemGuid.Page.CHAT_REPORT_DETAIL.AsGuid(), null, RockRmsSiteGuid.AsGuid(), DetailBlockTypeGuid.AsGuid(), "Chat Report Detail", "Main", @"", @"", 0, DetailBlockGuid );

            // A case is reached from the queue, never from a menu.
            Sql( $"UPDATE [Page] SET [DisplayInNavWhen] = {( int ) DisplayInNavWhen.Never} WHERE [Guid] = '{Rock.SystemGuid.Page.CHAT_REPORT_DETAIL}'" );

            // The first rule that matches wins, so each closing deny keeps out anyone a page above
            // lets in, Admin Tools' grants to Communication and Web Administration included. Edit
            // and Administrate are closed too: Rock's block action endpoint accepts either in place
            // of View, and both would otherwise come down from the pages above.
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORTS, 0, Authorization.VIEW, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "562106BD-C090-4470-BD9E-D50C690118B0" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORTS, 1, Authorization.VIEW, true, Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS, ( int ) SpecialRole.None, "53C54E73-74A6-4F8F-863F-961745FFD1C4" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORTS, 2, Authorization.VIEW, false, null, ( int ) SpecialRole.AllUsers, "39916CA5-CB08-445C-800F-D611A70A02B5" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORTS, 0, Authorization.EDIT, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "68A02176-0E93-481B-B01D-5A6F526B4B04" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORTS, 1, Authorization.EDIT, false, null, ( int ) SpecialRole.AllUsers, "F92F15FC-B04D-4C93-86F9-51C1593EB59C" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORTS, 0, Authorization.ADMINISTRATE, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "737E0A60-761B-487A-9629-9E60E52E9BE5" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORTS, 1, Authorization.ADMINISTRATE, false, null, ( int ) SpecialRole.AllUsers, "CA6824F1-44A1-4DAB-B193-9615B89FCD81" );

            // The case page's Edit is the moderator's: removing, restoring, dismissing, reopening.
            // Chat Administrators hold it beside Rock administrators.
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, 0, Authorization.VIEW, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "903E102A-1945-48E3-A461-DBA00701CDCA" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, 1, Authorization.VIEW, true, Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS, ( int ) SpecialRole.None, "5AE559DE-BF35-4A16-837A-FD8571D61DAC" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, 2, Authorization.VIEW, false, null, ( int ) SpecialRole.AllUsers, "659F445E-A2B3-48DD-86E8-9C00C22E42DE" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, 0, Authorization.EDIT, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "32B073FC-1CED-4B73-9BED-35C626804E73" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, 1, Authorization.EDIT, true, Rock.SystemGuid.Group.GROUP_CHAT_ADMINISTRATORS, ( int ) SpecialRole.None, "763050FE-18C1-4A25-B4DB-EB06FDB778EE" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, 2, Authorization.EDIT, false, null, ( int ) SpecialRole.AllUsers, "2F6A2151-8164-46A1-8A64-B5F6BD09455E" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, 0, Authorization.ADMINISTRATE, true, Rock.SystemGuid.Group.GROUP_ADMINISTRATORS, ( int ) SpecialRole.None, "79196BEC-B924-400A-8A32-1F845B2026A5" );
            RockMigrationHelper.AddSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL, 1, Authorization.ADMINISTRATE, false, null, ( int ) SpecialRole.AllUsers, "502A4818-0CF9-4A86-AB45-8FADFB990681" );

            // No sender: the job sends from a no-reply address at the organization's domain where
            // the church sends from it, since a reply reaches nobody. No copies: the job clears any
            // the church adds, since a copy would tell its reader that a report was made.
            RockMigrationHelper.UpdateSystemCommunication(
                "Chat",
                "Chat Report Needs Review",
                "",
                "",
                "",
                "",
                "",
                "A chat report needs review",
                CaseOpenedBody,
                Rock.SystemGuid.SystemCommunication.CHAT_CASE_OPENED );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            RockMigrationHelper.DeleteSystemCommunication( Rock.SystemGuid.SystemCommunication.CHAT_CASE_OPENED );

            RockMigrationHelper.DeleteSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL );
            RockMigrationHelper.DeleteBlock( DetailBlockGuid );

            // Each page's route goes with it; the case page first, as the queue's child.
            RockMigrationHelper.DeletePage( Rock.SystemGuid.Page.CHAT_REPORT_DETAIL );
            RockMigrationHelper.DeleteBlockType( DetailBlockTypeGuid );

            RockMigrationHelper.DeleteSecurityAuthForPage( Rock.SystemGuid.Page.CHAT_REPORTS );
            RockMigrationHelper.DeleteBlock( ListBlockGuid );
            RockMigrationHelper.DeletePage( Rock.SystemGuid.Page.CHAT_REPORTS );
            RockMigrationHelper.DeleteBlockType( ListBlockTypeGuid );
        }
    }
}
