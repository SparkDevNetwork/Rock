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

namespace Rock.Plugin.HotFixes
{
    /// <summary>
    /// Adds the FormatAsCurrency filter to the amounts printed by the saved Pledge Entry
    /// receipt text, Benevolence Request Statement template and Charge Future Transactions
    /// failure message, the Pledge Confirmation system communication and the default mobile
    /// Scheduled Transaction List template.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 362, "20.1" )]
    public class FormatCurrencyInDefaultFinanceTemplates : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            /*
                12/11/26 - ZK

                Since 19.1 Lava prints a decimal with no format filter with its trailing
                zeros trimmed, so 12.50 prints as 12.5. Several shipped templates printed
                money that way. The code defaults were fixed, but a block or job keeps its
                own saved copy of the default text from the day its settings were saved,
                and those copies differ from install to install. The amount text itself
                never changed, so only that exact shipped text is replaced. A template that
                already formats the amount, or that changed the amount text in any way, is
                left alone, and running this again changes nothing. The two amounts that
                had no currency symbol are matched together with the text around them, so
                a customized template that added its own symbol never shows it twice.

                Reason: Show shipped finance template amounts as currency on existing installs.
            */
            FormatAttributeValueAmountsUp();
            FormatPledgeConfirmationAmountUp();
            FormatMobileScheduledTransactionListAmountUp();
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            // Down migrations are not yet supported in plug-in migrations.
        }

        /// <summary>
        /// Adds the FormatAsCurrency filter to the amount in the saved setting values of the
        /// Pledge Entry and Benevolence Request Statement Lava blocks and the Charge Future
        /// Transactions job. Attributes are found by block type or job class and key because
        /// the attribute guids are not the same on every install. A binary collation keeps
        /// the match exact (case and spacing), so an already formatted amount never matches.
        /// </summary>
        private void FormatAttributeValueAmountsUp()
        {
            Sql( @"
DECLARE @Tokens TABLE (
    [Id] int IDENTITY(1,1) NOT NULL,
    [EntityTypeGuid] uniqueidentifier NULL,
    [QualifierColumn] nvarchar(50) NOT NULL,
    [BlockTypeGuid] uniqueidentifier NULL,
    [QualifierValue] nvarchar(200) NULL,
    [AttributeKey] nvarchar(1000) NOT NULL,
    [OldText] nvarchar(200) NOT NULL,
    [NewText] nvarchar(200) NOT NULL )

/* Pledge Entry: ReceiptText */
INSERT INTO @Tokens ( [EntityTypeGuid], [QualifierColumn], [BlockTypeGuid], [QualifierValue], [AttributeKey], [OldText], [NewText] ) VALUES
      ( NULL, N'BlockTypeId', '0455ECBD-D54D-4485-BF4D-F469048AE10F', NULL, N'ReceiptText'
        , N'${{FinancialPledge.TotalAmount}}', N'{{ FinancialPledge.TotalAmount | FormatAsCurrency }}' )

/* Benevolence Request Statement Lava: LavaTemplate */
INSERT INTO @Tokens ( [EntityTypeGuid], [QualifierColumn], [BlockTypeGuid], [QualifierValue], [AttributeKey], [OldText], [NewText] ) VALUES
      ( NULL, N'BlockTypeId', 'C2D8FCA3-BC8F-44FF-85AA-440BF41CEF5D', NULL, N'LavaTemplate'
        , N'<td>{{ result.Amount }}</td>', N'<td>{{ result.Amount | FormatAsCurrency }}</td>' )

/* Charge Future Transactions job: TextToGiveFailureMessage */
INSERT INTO @Tokens ( [EntityTypeGuid], [QualifierColumn], [BlockTypeGuid], [QualifierValue], [AttributeKey], [OldText], [NewText] ) VALUES
      ( '52766196-A72F-4F60-997A-78E19508843D', N'Class', NULL, N'Rock.Jobs.ChargeFutureTransactions', N'TextToGiveFailureMessage'
        , N'gift for {{Transaction.TotalAmount}}', N'gift for {{ Transaction.TotalAmount | FormatAsCurrency }}' )

DECLARE @TokenId int = 1
DECLARE @MaxTokenId int = ( SELECT MAX( [Id] ) FROM @Tokens )
DECLARE @AttributeId int
DECLARE @OldText nvarchar(200)
DECLARE @NewText nvarchar(200)

WHILE @TokenId <= @MaxTokenId
BEGIN
    SET @AttributeId = NULL

    SELECT @AttributeId = [a].[Id]
         , @OldText = [t].[OldText]
         , @NewText = [t].[NewText]
      FROM @Tokens AS [t]
      LEFT OUTER JOIN [BlockType] AS [bt]
        ON [bt].[Guid] = [t].[BlockTypeGuid]
      LEFT OUTER JOIN [EntityType] AS [et]
        ON [et].[Guid] = [t].[EntityTypeGuid]
     INNER JOIN [Attribute] AS [a]
        ON [a].[EntityTypeQualifierColumn] = [t].[QualifierColumn]
       AND [a].[EntityTypeQualifierValue] = COALESCE( [t].[QualifierValue], CAST( [bt].[Id] AS nvarchar(50) ) )
       AND ( [t].[EntityTypeGuid] IS NULL OR [a].[EntityTypeId] = [et].[Id] )
       AND [a].[Key] = [t].[AttributeKey]
     WHERE [t].[Id] = @TokenId

    IF @@ROWCOUNT = 1 AND @AttributeId IS NOT NULL
    BEGIN
        UPDATE [AttributeValue]
           SET [Value] = REPLACE( [Value] COLLATE Latin1_General_BIN2, @OldText, @NewText )
             , [IsPersistedValueDirty] = 1
         WHERE [AttributeId] = @AttributeId
           AND CHARINDEX( @OldText, [Value] COLLATE Latin1_General_BIN2 ) > 0
    END

    SET @TokenId = @TokenId + 1
END" );
        }

        /// <summary>
        /// Adds the FormatAsCurrency filter to the commitment amount in the Pledge Confirmation
        /// system communication body. The hard coded dollar sign is part of the replaced text
        /// because the filter adds the organization's currency symbol.
        /// </summary>
        private void FormatPledgeConfirmationAmountUp()
        {
            Sql( @"
UPDATE [SystemCommunication]
   SET [Body] = REPLACE( [Body] COLLATE Latin1_General_BIN2
           , N'${{ FinancialPledge.TotalAmount }}', N'{{ FinancialPledge.TotalAmount | FormatAsCurrency }}' )
 WHERE [Guid] = '73E8D035-61BB-495A-A87F-39007B98834C'
   AND CHARINDEX( N'${{ FinancialPledge.TotalAmount }}', [Body] COLLATE Latin1_General_BIN2 ) > 0" );
        }

        /// <summary>
        /// Adds the FormatAsCurrency filter to the total amount in the Default mobile Scheduled
        /// Transaction List template. The template XAML is stored in the defined value's
        /// description. The hard coded dollar sign is part of the replaced text because the
        /// filter adds the organization's currency symbol.
        /// </summary>
        private void FormatMobileScheduledTransactionListAmountUp()
        {
            Sql( @"
UPDATE [DefinedValue]
   SET [Description] = REPLACE( [Description] COLLATE Latin1_General_BIN2
           , N'${{ ScheduledTransactionInfo.TotalAmount }}', N'{{ ScheduledTransactionInfo.TotalAmount | FormatAsCurrency }}' )
 WHERE [Guid] = 'AE0A060A-EDC6-43B2-86B9-5FAA4C148CF0'
   AND CHARINDEX( N'${{ ScheduledTransactionInfo.TotalAmount }}', [Description] COLLATE Latin1_General_BIN2 ) > 0" );
        }
    }
}
