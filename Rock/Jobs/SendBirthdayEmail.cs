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
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;
using System.Text;
using System.Web;

using Rock.Attribute;
using Rock.Communication;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;

namespace Rock.Jobs
{
    /// <summary>
    /// This job will send a Lava email template to a list of people whose birthday is today.
    /// </summary>
    [DisplayName( "Send Birthday Email" )]
    [Description( "This job will send a Lava email template to a list of people whose birthday is today." )]

    [SystemCommunicationField( "Birthday Email",
        IsRequired = true )]
    [IntegerRangeField( "Age Range",
        Description = @"The age range to include. For example, if you specify a range of 4-18, people will get the email on their 4th birthday and up till their 18th birthday. 
         Leave blank to include all ages. Note: If a person's birth year is blank, they will get an email regardless of the age range." )]
    [DefinedValueField( "Connection Statuses",
        Description = "To limit to people by connection status, specify the connection status to include",
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.PERSON_CONNECTION_STATUS,
        IsRequired = false,
        AllowMultiple = true )]

    public class SendBirthdayEmail : RockJob
    {
        /// <summary> 
        /// Empty constructor for job initialization
        /// <para>
        /// Jobs require a public empty constructor so that the
        /// scheduler can instantiate the class whenever it needs.
        /// </para>
        /// </summary>
        public SendBirthdayEmail()
        {
        }

        /// <inheritdoc/>
        public override string GetAgentInstructions()
        {
            return """
                Emails every active, living person whose birthday is today. Running it twice in one day sends the email twice, so schedule it once a day.

                Settings:
                - ConnectionStatuses: Guids of Connection Status defined values separated by commas, from ListDefinedValues. Blank includes all.
                - AgeRange: lowest and highest age, separated by a comma. Leave one side empty for no limit, such as 18, for 18 and older. People with no birth year are always included.
                - BirthdayEmail: Guid of a system communication, from ListSystemCommunications.

                Example settings (replace each Guid that starts with 00000000 with a real one):
                [
                    { "key": "ConnectionStatuses", "value": "00000000-0000-0000-0000-000000000001,00000000-0000-0000-0000-000000000002" },
                    { "key": "AgeRange", "value": "4,18" },
                    { "key": "BirthdayEmail", "value": "00000000-0000-0000-0000-000000000003" }
                ]
                """;
        }

        /// <inheritdoc cref="RockJob.Execute()" />
        public override void Execute()
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var personService = new PersonService( rockContext );

            Guid? systemEmailGuid = GetAttributeValue( "BirthdayEmail" ).AsGuidOrNull();

            var emailService = new SystemCommunicationService( rockContext );

            SystemCommunication systemEmail = null;
            if ( systemEmailGuid.HasValue )
            {
                systemEmail = emailService.Get( systemEmailGuid.Value );
            }

            if ( systemEmail == null )
            {
                // no email specified, so nothing to do
                return;
            }

            var activeStatusGuid = Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE.AsGuid();

            // only include alive people that have record status of Active
            var personQry = personService.Queryable( false, false ).Where( a => a.RecordStatusValue.Guid == activeStatusGuid && a.IsDeceased == false );
            var ageRange = ( GetAttributeValue( "AgeRange" ) ?? string.Empty ).Split( ',' );
            if ( ageRange.Length == 2 )
            {
                int? minimumAge = ageRange[0].AsIntegerOrNull();
                int? maximumAge = ageRange[1].AsIntegerOrNull();
                personQry = personQry.WhereAgeRange( minimumAge, maximumAge, true );
            }

            // only include people whose birthday is today (which can be determined from the computed DaysUntilBirthday column)
            personQry = personQry.Where( a => a.DaysUntilBirthday.HasValue && a.DaysUntilBirthday == 0 );

            var connectionStatusGuids = ( GetAttributeValue( "ConnectionStatuses" ) ?? string.Empty ).Split( ',' ).AsGuidList();

            if ( connectionStatusGuids.Any() )
            {
                personQry = personQry.Where( a => connectionStatusGuids.Contains( a.ConnectionStatusValue.Guid ) );
            }

            // only include people that have an email address and want an email
            personQry = personQry.Where( a => ( a.Email != null ) && ( a.Email != string.Empty ) && ( a.EmailPreference != EmailPreference.DoNotEmail ) && (a.IsEmailActive) );

            var recipients = new List<RockEmailMessageRecipient>();

            var personList = personQry.AsNoTracking().ToList();
            foreach ( var person in personList )
            {
                var mergeFields = Rock.Lava.LavaHelper.GetCommonMergeFields( null );
                mergeFields.Add( "Person", person );

                recipients.Add( new RockEmailMessageRecipient( person, mergeFields ) );
            }

            var emailMessage = new RockEmailMessage( systemEmail.Guid );
            emailMessage.SetRecipients( recipients );
            var errors = new List<string>();

            emailMessage.Send(out errors);
            this.Result = string.Format( "{0} birthday emails sent", recipients.Count() );

            if (errors.Any())
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine();
                sb.Append( string.Format( "{0} Errors: ", errors.Count() ) );
                errors.ForEach( e => { sb.AppendLine(); sb.Append( e ); } );
                string errorMessage = sb.ToString();
                this.Result += errorMessage;
                var exception = new Exception( errorMessage);
#if REVIEW_NETFRAMEWORK
                HttpContext context2 = HttpContext.Current;
                ExceptionLogService.LogException( exception, context2 );
#else
                ExceptionLogService.LogException( exception );
#endif
                throw exception;
            }
        }
    }
}
