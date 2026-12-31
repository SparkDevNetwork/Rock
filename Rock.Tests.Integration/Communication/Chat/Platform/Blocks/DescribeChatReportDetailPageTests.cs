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
using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data.Migrations;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Blocks;

/// <summary>
/// Checks that the Chat Report Detail page says what it shows, and that an organization's own words
/// for it stay.
/// </summary>
[TestClass]
public class DescribeChatReportDetailPageTests : DatabaseTestsBase
{
    private const string Ours = "A reported message or person, with what was reported and what was done about it.";

    [TestMethod]
    [DataRow( null, Ours )]
    [DataRow( "One chat report's case.", Ours )]
    [DataRow( "Read this before you act.", "Read this before you act." )]
    public void OnlyOurOwnWordsAreReplaced( string before, string after )
    {
        var settings = new SqlConnectionStringBuilder( RockApp.Current.InitializationSettings.ConnectionString ) { TrustServerCertificate = true };
        using var connection = new SqlConnection( settings.ConnectionString );
        connection.Open();

        // Never kept.
        using var transaction = connection.BeginTransaction();

        if ( before != null )
        {
            using var write = new SqlCommand( "UPDATE [Page] SET [Description] = @before WHERE [Guid] = @page", connection, transaction );
            write.Parameters.AddWithValue( "@before", before );
            write.Parameters.AddWithValue( "@page", SystemGuid.Page.CHAT_REPORT_DETAIL );
            Assert.AreEqual( 1, write.ExecuteNonQuery() );

            new DescribeChatReportDetailPage { Connection = connection, Transaction = transaction }.Up();
        }

        // With nothing written first, the migrated database already says it.
        using var read = new SqlCommand( "SELECT [Description] FROM [Page] WHERE [Guid] = @page", connection, transaction );
        read.Parameters.AddWithValue( "@page", SystemGuid.Page.CHAT_REPORT_DETAIL );
        Assert.AreEqual( after, read.ExecuteScalar() );
    }
}
