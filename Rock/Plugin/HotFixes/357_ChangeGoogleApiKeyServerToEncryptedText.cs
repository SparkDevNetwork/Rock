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
    /// Changes the Google API Key Server global attribute to masked encrypted text.
    /// </summary>
    /// <seealso cref="Rock.Plugin.Migration" />
    [MigrationNumber( 357, "18.10" )]
    public class ChangeGoogleApiKeyServerToEncryptedText : Migration
    {
        /// <summary>
        /// Operations to be performed during the upgrade process.
        /// </summary>
        public override void Up()
        {
            Sql( $@"
DECLARE @EncryptedTextFieldTypeId INT = ( SELECT TOP 1 [Id] FROM [FieldType] WHERE [Guid] = '{SystemGuid.FieldType.ENCRYPTED_TEXT}' );
DECLARE @AttributeId INT = ( SELECT TOP 1 [Id] FROM [Attribute] WHERE [Guid] = '{SystemGuid.Attribute.GLOBAL_GOOGLE_API_KEY_SERVER}' );

IF @EncryptedTextFieldTypeId IS NOT NULL AND @AttributeId IS NOT NULL
BEGIN
    UPDATE [Attribute]
    SET [FieldTypeId] = @EncryptedTextFieldTypeId
    WHERE [Id] = @AttributeId
        AND [FieldTypeId] <> @EncryptedTextFieldTypeId;

    UPDATE [AttributeQualifier]
    SET [Value] = 'True'
    WHERE [AttributeId] = @AttributeId
        AND [Key] = 'ispassword'
        AND [Value] <> 'True';

    IF NOT EXISTS ( SELECT 1 FROM [AttributeQualifier] WHERE [AttributeId] = @AttributeId AND [Key] = 'ispassword' )
    BEGIN
        INSERT INTO [AttributeQualifier] ( [IsSystem], [AttributeId], [Key], [Value], [Guid] )
        VALUES ( 0, @AttributeId, 'ispassword', 'True', NEWID() );
    END;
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