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
using System.ComponentModel.Composition;

using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Workflow.Action
{
    /// <summary>
    /// Runs Lava and sets an attribute's value to the result.
    /// </summary>
    [ActionCategory( "Utility" )]
    [Description( "Creates a new short link." )]
    [Export( typeof( ActionComponent ) )]
    [ExportMetadata( "ComponentName", "Create Short Link" )]

    [SiteField("Site", "The site to use for the generated short url", true, "", "", 0, "Site", true )]
    [WorkflowTextOrAttribute( "Token", "Token",
        "The token to use for the short link. This is the unique value that will be appended to the site's domain to make the link unique. If left blank, a random token will be generated. <span class='tip tip-lava'></span>",
        false, "", "", 1, "Token", new string[] { "Rock.Field.Types.TextFieldType" } )]
    [WorkflowTextOrAttribute( "Target URL", "Target Url",
        "The URL that the short link will redirect to. <span class='tip tip-lava'></span>",
        true, "", "", 2, "Url", new string[] { "Rock.Field.Types.TextFieldType", "Rock.Field.Types.UrlLinkFieldType" } )]
    [CategoryField( "Category", "The category to use for the generated short url", false, "Rock.Model.PageShortLink", "", "", false, "", "", 3, "Category" )]
    [BooleanField( "Is Pinned", "This is the boolean value used to indicate if the short link is pinned.", false, "", 4, "IsPinned" )]
    [WorkflowAttribute( "Attribute", "The attribute to store the generated short link's URL to.",
        false, "", "", 5, "Attribute", new string[] { "Rock.Field.Types.TextFieldType", "Rock.Field.Types.UrlLinkFieldType" } )]
    [IntegerField( "Random Token Length", "The number of characters to use when generating a random unique token.", false, 7, "", 6 )]
    [BooleanField( "Allow Token Re-use", "If a short link already exists with the same token, should it be updated to the new URL? If this is not allowed, this action will fail due to existing short link.", true, "", 7, "Overwrite" )]
    [Rock.SystemGuid.EntityTypeGuid( "AA995907-DAC1-4B7A-ACEF-AEC6CD057E72")]
    public class CreateShortLink : ActionComponent
    {
        /// <summary>
        /// Executes the specified workflow.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="action">The action.</param>
        /// <param name="entity">The entity.</param>
        /// <param name="errorMessages">The error messages.</param>
        /// <returns></returns>
        public override bool Execute( RockContext rockContext, WorkflowAction action, Object entity, out List<string> errorMessages )
        {
            errorMessages = new List<string>();

            var service = new PageShortLinkService( rockContext );

            // Get the merge fields
            var mergeFields = GetMergeFields( action );

            // Get the site
            int siteId = GetAttributeValue( action, "Site", true ).AsInteger();
            SiteCache site = SiteCache.Get( siteId );
            if ( site == null )
            {
                errorMessages.Add( string.Format( "Invalid Site Value" ) );
                return false;
            }

            // Get the token
            string token = GetAttributeValue( action, "Token", true ).ResolveMergeFields( mergeFields );
            if ( token.IsNullOrWhiteSpace() )
            {
                int tokenLen = GetAttributeValue( action, "RandomTokenLength" ).AsIntegerOrNull() ?? 7;
                token = service.GetUniqueToken( site.Id, tokenLen );
            }

            // Get the target url
            string url = GetAttributeValue( action, "Url", true ).ResolveMergeFields( mergeFields ).RemoveCrLf().Trim();
            if ( url.IsNullOrWhiteSpace() )
            {
                errorMessages.Add( "A valid Target URL was not specified." );
                return false;
            }

            int? categoryId = GetAttributeValue( action, "Category", true ).AsIntegerOrNull();

            if ( categoryId.HasValue )
            {
                var category = CategoryCache.Get( categoryId.Value );
                if ( category == null || category.EntityTypeId != EntityTypeCache.GetId<PageShortLink>() )
                {
                    categoryId = null;
                }
            }

            bool isPinned = GetAttributeValue( action, "IsPinned", true ).AsBoolean();

            // Save the short link
            var link = service.GetByToken( token, site.Id );

            /*
                11/30/2026 - MSE

                GetByToken falls back to a link on any site when the configured site has no
                link with this token. Tokens are unique per site, so only a link on the
                configured site may be reused or overwritten here. Otherwise a new link is
                created on the configured site.

                Reason: Keep this action from changing short links that belong to another site.
            */
            if ( link != null && link.SiteId != site.Id )
            {
                link = null;
            }

            if ( link != null )
            {
                if ( !GetAttributeValue( action, "Overwrite" ).AsBoolean() )
                {
                    errorMessages.Add( string.Format( "The selected token ('{0}') already exists. Please specify a unique token, or configure action to allow token re-use.", token ) );
                    return false;
                }
                else
                {
                    link.Url = url;
                }
            }
            else
            {
                link = new PageShortLink();
                link.SiteId = site.Id;
                link.Token = token;
                link.Url = url;
                link.CategoryId = categoryId;
                link.IsPinned = isPinned;

                service.Add( link );
            }
            rockContext.SaveChanges();

            // Save the resulting short link url
            var attribute = AttributeCache.Get( GetAttributeValue( action, "Attribute" ).AsGuid(), rockContext );
            if ( attribute != null )
            {
                string shortLink = link.ShortLinkUrl;

                SetWorkflowAttributeValue( action, attribute.Guid, shortLink );
                action.AddLogEntry( string.Format( "Set '{0}' attribute to '{1}'.", attribute.Name, shortLink ) );
            }

            return true;
        }

    }
}