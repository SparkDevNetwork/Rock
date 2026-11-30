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
    /// <summary>
    /// Adds the job that takes the events the chat platform holds for this church and delivers
    /// them, and the email it sends for chat messages a person missed while away.
    /// </summary>
    public partial class AddChatPlatformEventsJob : Rock.Migrations.RockMigration
    {
        /// <summary>
        /// The email's body. The church may edit it; the merge fields are named in the job's own
        /// code. It carries no message text, only who wrote and where, and its faces are initials,
        /// never a photo. Rock orange stands in for the church's colour on the buttons and the
        /// channel mark, since an email cannot read the theme. Rock's shared header is left as every
        /// other email of the church's uses it, and the body holds its own against the header's
        /// styles. The header recolours links on hover and once visited with !important, which
        /// classic Outlook for Windows will not let an inline style beat, so each link's text and
        /// underline sit on a span the header never styles, and the link's own colour, which those
        /// rules change, shows nowhere. The heading's plain colour beats the header's plain grey.
        /// Only the cell widths are pinned with !important, against the header's phone rule that
        /// stretches each cell to the whole width, since only clients that honour an inline
        /// !important run that rule. The body uses none of the header's classes.
        /// </summary>
        internal const string MissedMessagesBody = @"{{ 'Global' | Attribute:'EmailHeader' }}
<h1 style=""color:#0D1117;font-size:20px;line-height:1.3;margin:0 0 6px;"">{{ MissedChat.Heading | Escape }}</h1>
<p style=""color:#3D444D;margin:0 0 18px;"">{{ MissedChat.Lead | Escape }}</p>
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" border=""0"" style=""border-collapse:collapse;"">
{% for row in MissedChat.Conversations %}
{% if forloop.first %}{% assign line = '' %}{% else %}{% assign line = 'border-top:1px solid #E4E4EC;' %}{% endif %}
<tr>
<td width=""40"" valign=""middle"" style=""width:40px !important;padding:14px 12px 14px 0;{{ line }}"">
{% if row.FaceKind == 'channel' %}
<div style=""width:40px;height:40px;line-height:40px;border-radius:11px;background:#FDECE0;color:#7A3608;font-weight:700;font-size:18px;text-align:center;"">#</div>
{% elsif row.FaceKind == 'pair' %}
<table role=""presentation"" width=""40"" cellpadding=""0"" cellspacing=""0"" border=""0"">
{% for face in row.Faces %}
<tr><td align=""{% if forloop.first %}left{% else %}right{% endif %}"" style=""width:auto !important;""><div style=""width:24px;height:24px;line-height:24px;border-radius:50%;background:{{ face.Background }};color:{{ face.Color }};font-weight:700;font-size:12px;text-align:center;"">{{ face.Initials | Escape }}</div></td></tr>
{% endfor %}
</table>
{% else %}
{% for face in row.Faces %}
<div style=""width:40px;height:40px;line-height:40px;border-radius:50%;background:{{ face.Background }};color:{{ face.Color }};font-weight:700;font-size:15px;text-align:center;"">{{ face.Initials | Escape }}</div>
{% endfor %}
{% endif %}
</td>
<td valign=""middle"" style=""width:auto !important;padding:14px 0;{{ line }}"">
<div style=""font-weight:600;font-size:15px;color:#0D1117;"">{{ row.Title | Escape }}</div>
<div style=""font-size:13px;color:#66667E;"">{% if row.Label != '' %}<span style=""color:#7A3608;font-weight:600;"">{{ row.Label | Escape }}</span>{% if row.Detail != '' %} &middot; {% endif %}{% endif %}{{ row.Detail | Escape }}</div>
</td>
<td align=""right"" valign=""middle"" style=""width:1% !important;white-space:nowrap;padding:14px 0 14px 12px;{{ line }}"">
<a href=""{{ row.Link | Escape }}"" style=""display:inline-block;background:#CD4B00;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;padding:9px 16px;border-radius:8px;""><span style=""color:#ffffff;"">Open</span></a>
</td>
</tr>
{% endfor %}
</table>
{% if MissedChat.MoreCount > 0 %}
<p style=""color:#66667E;font-size:13px;margin:0;padding-top:12px;border-top:1px solid #E4E4EC;"">{{ MissedChat.More | Escape }} <a href=""{{ MissedChat.ChatLink | Escape }}"" style=""color:#7A3608;text-decoration:none;""><span style=""color:#7A3608;text-decoration:underline;"">Open chat to see them.</span></a></p>
{% endif %}
<p style=""color:#66667E;font-size:12.5px;margin:18px 0 0;padding-top:18px;border-top:1px solid #E4E4EC;"">You got this because you were away from chat. Replies to this email do not reach chat. <a href=""{{ MissedChat.SettingsLink | Escape }}"" style=""color:#7A3608;text-decoration:none;""><span style=""color:#7A3608;text-decoration:underline;"">Turn these emails off in Chat settings</span></a>.</p>
{{ 'Global' | Attribute:'EmailFooter' }}";

        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            // No sender: the job sends from a no-reply address at the organization's domain where
            // the template names none and the church sends from that domain, since a reply cannot
            // reach chat. No copies: the job clears any the church adds, since a copy would tell its
            // reader who writes to whom.
            RockMigrationHelper.UpdateSystemCommunication(
                "Chat",
                "Chat Missed Messages",
                "",
                "",
                "",
                "",
                "",
                "{{ MissedChat.Subject }}",
                MissedMessagesBody,
                Rock.SystemGuid.SystemCommunication.CHAT_MISSED_MESSAGES );

            SeedChatPlatformEventsJob();
        }

        /// <summary>
        /// Adds the job, every minute, since a missed chat email is meant to arrive minutes after
        /// the message. It claims nothing until chat is set up for this church, so an installation
        /// without chat pays one cached settings read a run. The church turns the emails off in
        /// Chat Configuration, where the job then acknowledges them unsent; making the job
        /// inactive also stops them, but leaves them waiting on the platform until they expire.
        /// </summary>
        private void SeedChatPlatformEventsJob()
        {
            Sql( $@"
DECLARE @Now DATETIME = ( SELECT GETDATE() );

IF NOT EXISTS ( SELECT [Id] FROM [ServiceJob] WHERE [Guid] = '{Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}' )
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
        , 1
        , 'Chat Platform Events'
        , 'Takes the events the chat platform holds for this church and delivers them, such as the email for chat messages a person missed while away.'
        , 'Rock.Jobs.ChatPlatformEvents'
        , '0 * * * * ?'
        , 3
        , '{Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}'
        , @Now
        , @Now
        , 500
    );
END" );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            Sql( $"DELETE FROM [ServiceJob] WHERE [Guid] = '{Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB}';" );

            RockMigrationHelper.DeleteSystemCommunication( Rock.SystemGuid.SystemCommunication.CHAT_MISSED_MESSAGES );
        }
    }
}
