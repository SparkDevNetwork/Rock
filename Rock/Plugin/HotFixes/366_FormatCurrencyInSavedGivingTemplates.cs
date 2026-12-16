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
    /// Formats as currency the amounts printed by the saved mobile Giving Success Template
    /// and the saved Transaction Entry V2 Fee Coverage Message.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 366, "20.1" )]
    public class FormatCurrencyInSavedGivingTemplates : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            /*
                12/14/26 - ZK

                Since 19.1 Lava prints a decimal with no format filter with its trailing
                zeros trimmed, so 50.00 prints as 50.0. The 17.0 mobile Giving Success
                Template and the 13.2 Transaction Entry V2 Fee Coverage Message printed
                money that way. The code defaults already format the amount, but a block
                keeps its own saved copy of the default text from the day its settings
                were saved. This follows hotfix migration 362: only the exact shipped
                amount text is replaced, so a template that already formats the amount,
                or that changed the amount text in any way, is left alone, and running
                this again changes nothing. The hard coded dollar sign is part of the
                replaced text because the new text adds the organization's currency symbol.

                The Fee Coverage Message uses AmountHTML, not CalculatedAmount with a
                filter. The block passes AmountHTML, already formatted as currency, on
                every path, and its current default uses it. CalculatedAmount is null
                when an individual gives with a saved card, so the shipped text printed
                "($)" there.

                Reason: Show saved giving template amounts as currency on existing installs.
            */
            FormatAttributeValueAmountsUp();
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
            // Down migrations are not yet supported in plug-in migrations.
        }

        /// <summary>
        /// Formats as currency the amount in the saved setting values of the mobile Giving
        /// block's Success Template and the Transaction Entry V2 block's Fee Coverage
        /// Message. Attributes are found by block type and key because the attribute guids
        /// are not the same on every install. A binary collation keeps the match exact (case
        /// and spacing), so an already formatted amount never matches.
        /// </summary>
        private void FormatAttributeValueAmountsUp()
        {
            Sql( @"
DECLARE @Tokens TABLE (
    [Id] int IDENTITY(1,1) NOT NULL,
    [BlockTypeGuid] uniqueidentifier NOT NULL,
    [AttributeKey] nvarchar(1000) NOT NULL,
    [OldText] nvarchar(200) NOT NULL,
    [NewText] nvarchar(200) NOT NULL )

/* Mobile Giving: SuccessTemplate */
INSERT INTO @Tokens ( [BlockTypeGuid], [AttributeKey], [OldText], [NewText] ) VALUES
      ( 'AE11559B-03C0-42CE-B8B5-CE9C1027E650', N'SuccessTemplate'
        , N'Your gift of ${{ Transaction.TotalAmount }}', N'Your gift of {{ Transaction.TotalAmount | FormatAsCurrency }}' )

/* Transaction Entry V2: FeeCoverageMessage */
INSERT INTO @Tokens ( [BlockTypeGuid], [AttributeKey], [OldText], [NewText] ) VALUES
      ( '6316D801-40C0-4EED-A2AD-55C13870664D', N'FeeCoverageMessage'
        , N'(${{ CalculatedAmount }})', N'({{ AmountHTML }})' )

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
     INNER JOIN [BlockType] AS [bt]
        ON [bt].[Guid] = [t].[BlockTypeGuid]
     INNER JOIN [Attribute] AS [a]
        ON [a].[EntityTypeQualifierColumn] = N'BlockTypeId'
       AND [a].[EntityTypeQualifierValue] = CAST( [bt].[Id] AS nvarchar(50) )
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
    }
}
