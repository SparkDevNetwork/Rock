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
using System.Web;

using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Web.UI.Controls;

namespace Rock.Jobs
{
    /// <summary>
    /// This job runs quick SQL queries on a schedule.
    /// </summary>
    [DisplayName( "Run SQL" )]
    [Description( "This job runs quick SQL queries on a schedule." )]

    [CodeEditorField( "SQL Query",
        Description = "SQL query to run",
        EditorMode = CodeEditorMode.Sql,
        IsRequired = true,
        DefaultValue = "",
        Category = "General",
        Order = 0,
        Key = "SQLQuery" )]
    [IntegerField( "Command Timeout",
        Description = "Maximum amount of time (in seconds) to wait for the SQL Query to complete. Leave blank to use the SQL default (30 seconds).",
        IsRequired = false,
        DefaultIntegerValue = 180,
        Category = "General",
        Order = 1,
        Key = "CommandTimeout" )]
    public class RunSQL : RockJob
    {
        /// <summary> 
        /// Empty constructor for job initialization
        /// <para>
        /// Jobs require a public empty constructor so that the
        /// scheduler can instantiate the class whenever it needs.
        /// </para>
        /// </summary>
        public RunSQL()
        {
        }

        /// <inheritdoc/>
        public override string GetAgentInstructions()
        {
            return """
                Runs a SQL statement directly on the Rock database. It can change or delete any data, and it cannot be undone. Show the exact SQL to the person and get a clear yes before you save or run it.

                Settings:
                - SQLQuery: the SQL to run.
                - CommandTimeout: seconds the SQL may run. It uses 180 when it is blank or left out of a new job.

                Example settings:
                [
                    { "key": "SQLQuery", "value": "DELETE FROM [_com_example_ImportLog] WHERE [CreatedDateTime] < DATEADD( DAY, -30, GETDATE() )" },
                    { "key": "CommandTimeout", "value": "180" }
                ]
                """;
        }

        /// <summary>
        /// Job that will run quick SQL queries on a schedule.
        /// </summary>
        public override void Execute()
        {
            
            // run a SQL query to do something
            string query = GetAttributeValue( "SQLQuery" );
            int? commandTimeout = GetAttributeValue( "CommandTimeout").AsIntegerOrNull();
            try
            {
                int rows = DbService.ExecuteCommand( query, System.Data.CommandType.Text, null, commandTimeout );
            }
            catch ( System.Exception ex )
            {
#if REVIEW_NETFRAMEWORK
                HttpContext context2 = HttpContext.Current;
                ExceptionLogService.LogException( ex, context2 );
#else
                ExceptionLogService.LogException( ex );
#endif
                throw;
            }
        }

    }
}
