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

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;

namespace Rock.Jobs
{
    /// <summary>
    /// This job runs through all items in a channel, and using the configured Lava attribute 'Template Key' (for each item),
    /// the job will update another attribute specified by the 'Target Key' (on that item) with the results.
    /// </summary>
    [DisplayName( "Content Channel Item Self Update" )]
    [Description( "This job runs through all items in a channel, and using the configured Lava attribute 'Template Key' (for each item), the job will update another attribute specified by the 'Target Key' (on that item) with the results.  The 'ContentChannelItem' will be available to the Lava as a merge field." )]

    #region Job Attributes

    [ContentChannelField( "Content Channel",
        Description = "The content channel the job should operate over.",
        IsRequired = true,
        Order = 0,
        Key = AttributeKey.ContentChannel )]

    [KeyValueListField( "Attribute Links",
        Description = "Provide the attribute keys for the Source Lava Template and the Target Attribute. This will take the Lava from the source template, run it and put the results into the target attribute.",
        IsRequired = true,
        KeyPrompt = "Template Key",
        ValuePrompt = "Target Key",
        AllowHtml = true,
        Order = 1,
        Key = AttributeKey.AttributeLinks )]

    #endregion Job Attributes

    public class ContentChannelItemSelfUpdate : RockJob
    {
        private static class AttributeKey
        {
            public const string ContentChannel = "ContentChannel";
            public const string AttributeLinks = "AttributeLinks";
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ContentChannelItemSelfUpdate"/> class.
        /// </summary>
        public ContentChannelItemSelfUpdate()
        {
        }

        /// <inheritdoc/>
        public override string GetAgentInstructions()
        {
            return """
                Runs the Lava stored in one attribute of each item in a content channel, and saves the result in another attribute of the same item. It overwrites the target attribute on every item.

                Settings:
                - ContentChannel: Guid of a content channel, from ListContentChannels.
                - AttributeLinks: pairs of item attribute keys. Each pair is the key that holds the Lava, then ^, then the key that gets the result. Separate pairs with |.

                Example settings (replace each Guid that starts with 00000000 with a real one):
                [
                    { "key": "ContentChannel", "value": "00000000-0000-0000-0000-000000000001" },
                    { "key": "AttributeLinks", "value": "SummaryTemplate^Summary|TitleTemplate^DisplayTitle" }
                ]
                """;
        }

        /// <inheritdoc cref="RockJob.Execute()"/>
        public override void Execute()
        {
            var contentChannelGuid = GetAttributeValue( AttributeKey.ContentChannel ).AsGuidOrNull();

            if ( !contentChannelGuid.HasValue )
            {
                this.Result = $"The Service Job {GetAttributeValue( "Name" )} did not specify a valid Content Channel";
                ExceptionLogService.LogException( this.Result );
                return;
            }

            var errors = new List<string>();
            List<Exception> exceptions = new List<Exception>();
            var rockContext = RockApp.Current.CreateRockContext();
            var contentChannelId = new ContentChannelService( rockContext ).GetId( contentChannelGuid.Value );
            var contentChannelItems = new ContentChannelItemService( rockContext ).Queryable().Where( i => i.ContentChannelId == contentChannelId ).ToList();

            var attributeLinks = Field.Helper.GetKeyValueListValuesFromString( GetAttributeValue( AttributeKey.AttributeLinks ), null, false );
            var itemMergeFields = new Dictionary<string, object>( Lava.LavaHelper.GetCommonMergeFields( null ) );
            var jobResultStringBuilder = new StringBuilder();
            var totalItems = contentChannelItems.Count();
            var updatedItems = 0;
            var updatedAttributes = 0;
            var itemId = 0;

            foreach ( var contentChannelItem in contentChannelItems )
            {
                itemMergeFields.AddOrReplace( "ContentChannelItem", contentChannelItem );

                foreach ( var attributeLink in attributeLinks )
                {
                    try
                    {
                        // merge the template lava and put the rendered text into the target key
                        contentChannelItem.LoadAttributes();
                        var lavaTemplate = contentChannelItem.GetAttributeValue( attributeLink.Key );
                        var lavaOutput = contentChannelItem.GetAttributeValue( attributeLink.Value.ToString() );
                        if ( lavaTemplate == null || lavaOutput == null )
                        {
                            var errorMessage = $"Template with key '{attributeLink.Key}' or target with key '{attributeLink.Value}' not found.";
                            errors.Add( errorMessage );
                            continue;
                        }

                        var mergedContent = lavaTemplate.ResolveMergeFields( itemMergeFields );

                        if ( lavaOutput.Equals( mergedContent ) )
                        {
                            continue;
                        }

                        contentChannelItem.SetAttributeValue( attributeLink.Value.ToString(), mergedContent );
                        updatedAttributes++;

                        if ( contentChannelItem.Id != itemId )
                        {
                            itemId = contentChannelItem.Id;
                            updatedItems++;
                        }
                    }
                    catch ( Exception ex )
                    {
                        exceptions.Add( ex );
                        jobResultStringBuilder.AppendLine( $"<i class='ti ti-circle-filled text-danger'></i> error(s) occurred. See exception log for details." );
                        ExceptionLogService.LogException( ex );
                        continue;
                    }

                    contentChannelItem.SaveAttributeValues( rockContext );
                }
            }

            jobResultStringBuilder.AppendLine( $"Updated {updatedAttributes} ContentChannelItem {"attribute".PluralizeIf( updatedAttributes != 1 )} in {updatedItems} of {totalItems} ContentChannelItems" );

            foreach ( var error in errors )
            {
                jobResultStringBuilder.AppendLine( $"<i class='ti ti-circle-filled text-warning'></i> {error}" );
            }

            this.Result = jobResultStringBuilder.ToString();

            rockContext.SaveChanges();

            if ( exceptions.Any() || errors.Any() )
            {
                var exceptionList = new AggregateException( "One or more exceptions occurred in ContentChannelItemSelfUpdate.", exceptions );
                throw new RockJobWarningException( "ContentChannelItemSelfUpdate completed with warnings", exceptionList );
            }
        }
    }
}
