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
using System.Data.SqlClient;
using System.Linq;
using System.Text;
using System.Web;

using Rock.Attribute;
using Rock.Communication;
using Rock.Data;
using Rock.Model;
using Rock.Reporting;
using Rock.Web.Cache;

namespace Rock.Jobs
{
    /// <summary>
    /// This job will send a Lava email template to a list of people returned from the dataview.
    /// </summary>
    [DisplayName( "Send Data View Email" )]
    [Description( "This job will send a Lava email template to a list of people returned from the dataview." )]

    [SystemCommunicationField( "System Email",
        Description = "The email template that will be sent.",
        IsRequired = true )]
    [DataViewField( "DataView",
        Description = "The dataview the email will be sent to.",
        IsRequired = true,
        EntityTypeName = "Rock.Model.Person" )]
    [IntegerField( "Database Timeout",
        Description = "The number of seconds to wait before reporting a database timeout.",
        IsRequired = false,
        DefaultIntegerValue = 180 )]
    public class SendDataViewEmail : RockJob
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SendGroupEmail"/> class.
        /// </summary>
        public SendDataViewEmail()
        {
        }

        /// <inheritdoc/>
        public override string GetAgentInstructions()
        {
            return """
                Emails every person in a data view. It sends again on every run, so check the data view count and the schedule with the person first.

                Settings:
                - DatabaseTimeout: seconds the data view query may run.
                - DataView: Guid of a data view of people, from ListDataViews.
                - SystemEmail: Guid of a system communication, from ListSystemCommunications.

                Example settings (replace each Guid that starts with 00000000 with a real one):
                [
                    { "key": "DatabaseTimeout", "value": "180" },
                    { "key": "DataView", "value": "00000000-0000-0000-0000-000000000001" },
                    { "key": "SystemEmail", "value": "00000000-0000-0000-0000-000000000002" }
                ]
                """;
        }

        /// <inheritdoc cref="RockJob.Execute()" />
        public override void Execute()
        {
            var emailTemplateGuid = GetAttributeValue( "SystemEmail" ).AsGuidOrNull();
            var dataViewGuid = GetAttributeValue( "DataView" ).AsGuidOrNull();

            if ( dataViewGuid == null || emailTemplateGuid == null )
            {
                return;
            }

            var dataView = DataViewCache.Get( ( Guid ) dataViewGuid );

            List<IEntity> resultSet;
            Exception dataViewException = null;
            try
            {
                var dataViewGetQueryArgs = new GetQueryableOptions
                {
                    DatabaseTimeoutSeconds = GetAttributeValue( "DatabaseTimeout" ).AsIntegerOrNull() ?? 180
                };

                var qry = dataView.GetQuery( dataViewGetQueryArgs );
                resultSet = qry.AsNoTracking().ToList();
            }
            catch ( Exception exception )
            {
                dataViewException = exception;
                var sqlTimeoutException = ReportingHelper.FindSqlTimeoutException( exception );

                if ( sqlTimeoutException != null )
                {
                    var exceptionMessage = $"The dataview did not complete in a timely manner. You can try again or adjust the timeout setting of this job.";
                    dataViewException = new RockDataViewFilterExpressionException( ( IDataViewFilterDefinition ) dataView.DataViewFilter, exceptionMessage, sqlTimeoutException );
                }

#if REVIEW_NETFRAMEWORK
                HttpContext context2 = HttpContext.Current;
                ExceptionLogService.LogException( dataViewException, context2 );
#else
                ExceptionLogService.LogException( dataViewException );
#endif
                this.Result = dataViewException.Message;
                throw dataViewException;
            }

            var recipients = new List<RockEmailMessageRecipient>();
            if ( resultSet.Any() )
            {
                foreach ( Person person in resultSet )
                {
                    if ( !person.IsEmailActive || person.Email.IsNullOrWhiteSpace() || person.EmailPreference == EmailPreference.DoNotEmail )
                    {
                        continue;
                    }

                    var mergeFields = Lava.LavaHelper.GetCommonMergeFields( null );
                    mergeFields.Add( "Person", person );
                    recipients.Add( new RockEmailMessageRecipient( person, mergeFields ) );
                }
            }

            var emailMessage = new RockEmailMessage( emailTemplateGuid.Value );
            emailMessage.SetRecipients( recipients );

            var emailSendErrors = new List<string>();
            emailMessage.Send( out emailSendErrors );

            this.Result = string.Format( "{0} emails sent", recipients.Count() );

            if ( emailSendErrors.Any() )
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine();
                sb.Append( string.Format( "{0} Errors: ", emailSendErrors.Count() ) );
                emailSendErrors.ForEach( e => { sb.AppendLine(); sb.Append( e ); } );
                string errorMessage = sb.ToString();
                this.Result += errorMessage;
                var exception = new Exception( errorMessage );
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