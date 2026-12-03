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
    /// Changes the Power BI account client secret, access token and refresh token attributes to masked encrypted text.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 356, "17.14" )]
    public class ChangePowerBiAccountSecretsToEncryptedText : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            Sql( $@"
DECLARE @EncryptedTextFieldTypeId INT = ( SELECT TOP 1 [Id] FROM [FieldType] WHERE [Guid] = '{SystemGuid.FieldType.ENCRYPTED_TEXT}' );

DECLARE @AttributeIds TABLE ( [Id] INT PRIMARY KEY );

INSERT INTO @AttributeIds ( [Id] )
SELECT [Id]
FROM [Attribute]
WHERE [Guid] IN (
    '{SystemGuid.Attribute.DEFINED_TYPE_POWERBI_ACCOUNTS_CLIENT_SECRET}',
    '{SystemGuid.Attribute.DEFINED_TYPE_POWERBI_ACCOUNTS_ACCESS_TOKEN}',
    '{SystemGuid.Attribute.DEFINED_TYPE_POWERBI_ACCOUNTS_REFRESH_TOKEN}'
);

IF @EncryptedTextFieldTypeId IS NOT NULL
BEGIN
    UPDATE [a]
    SET [a].[FieldTypeId] = @EncryptedTextFieldTypeId
    FROM [Attribute] AS [a]
    INNER JOIN @AttributeIds AS [ids] ON [ids].[Id] = [a].[Id]
    WHERE [a].[FieldTypeId] <> @EncryptedTextFieldTypeId;

    UPDATE [aq]
    SET [aq].[Value] = 'True'
    FROM [AttributeQualifier] AS [aq]
    INNER JOIN @AttributeIds AS [ids] ON [ids].[Id] = [aq].[AttributeId]
    WHERE [aq].[Key] = 'ispassword'
        AND [aq].[Value] <> 'True';

    INSERT INTO [AttributeQualifier] ( [IsSystem], [AttributeId], [Key], [Value], [Guid] )
    SELECT 0, [ids].[Id], 'ispassword', 'True', NEWID()
    FROM @AttributeIds AS [ids]
    WHERE NOT EXISTS (
        SELECT 1
        FROM [AttributeQualifier] AS [aq]
        WHERE [aq].[AttributeId] = [ids].[Id]
            AND [aq].[Key] = 'ispassword'
    );
END;" );
        }

        /// <summary>
        /// Operations to be performed during the downgrade process.
        /// </summary>
        public override void Down()
        {
        }
    }
}
