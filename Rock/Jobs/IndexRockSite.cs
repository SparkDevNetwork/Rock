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
using System.ComponentModel;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.UniversalSearch;
using Rock.UniversalSearch.Crawler;
using Rock.UniversalSearch.IndexModels;

namespace Rock.Jobs
{
    /// <summary>
    /// This job indexes the specified site.
    /// </summary>
    [DisplayName( "Index Rock Site" )]
    [Description( "This job indexes the specified site." )]

    [SiteField( "Site",
        Description = "The site that will be indexed",
        IsRequired = true,
        Order = 0 )]
    [TextField( "Login Id",
        Description = "The login to impersonate when navigating to secured pages. Leave blank if secured pages should not be indexed.",
        IsRequired = false,
        Order = 1,
        Key = "LoginId" )]
    [EncryptedTextField( "Password",
        Description = "The password associated with the Login Id.",
        IsRequired = false,
        IsPassword = true,
        Order = 2,
        Key = "Password" )]

    public class IndexRockSite : RockJob
    {
        private int _indexedPageCount = 0;
        private Site _site;

        /// <summary> 
        /// Empty constructor for job initialization
        /// <para>
        /// Jobs require a public empty constructor so that the
        /// scheduler can instantiate the class whenever it needs.
        /// </para>
        /// </summary>
        public IndexRockSite()
        {
        }

        /// <inheritdoc/>
        public override string GetAgentInstructions()
        {
            return """
                Crawls the pages of one Rock site and adds them to Universal Search. It requests every page it finds, so it adds load to the site.

                Settings:
                - Site: integer Id of a site, not a Guid or an IdKey. Get the IdKey from LookupSites and convert it with ConvertIdKeyToId.
                - LoginId: user name to sign in with, so pages behind a login are indexed. Blank crawls as a visitor.
                - Password: password for LoginId. It is a secret that a person must enter on the job's page in Rock. Do not ask for it in chat.

                When the site needs a login, save the job turned off, have the person enter the password on the job's page, and then turn it on.

                Example settings:
                [
                    { "key": "Site", "value": "3" },
                    { "key": "LoginId", "value": "" }
                ]
                """;
        }

        /// <inheritdoc cref="RockJob.Execute()"/>
        public override void Execute()
        {
            var siteId = GetAttributeValue( "Site" ).AsIntegerOrNull();
            string loginId = GetAttributeValue( "LoginId" );

            // A plain text value is still stored until start-up encrypts it.
            string storedPassword = GetAttributeValue( "Password" );
            string password = Rock.Security.Encryption.DecryptString( storedPassword ) ?? storedPassword;

            Uri startingUri;

            if ( siteId.HasValue )
            {
                _site = new SiteService( RockApp.Current.CreateRockContext() ).Get( siteId.Value );

                if ( _site != null )
                {
                    var startingUrl = _site.IndexStartingLocation;

                    if ( Uri.TryCreate( startingUrl, UriKind.Absolute, out startingUri ) && ( startingUri.Scheme == Uri.UriSchemeHttp || startingUri.Scheme == Uri.UriSchemeHttps ) )
                    {
                        // ensure that an index is configured for site pages, if not create it
                        IndexContainer.CreateIndex( typeof( SitePageIndex ), false );

                        // release the crawler, like the kraken... but not...
                        var pages = new Crawler().CrawlSite( _site, loginId, password );

                        this.Result = string.Format( "Crawler indexed {0} pages.", pages, _indexedPageCount );
                    }
                    else
                    {
                        this.Result = "An invalid starting URL was provided.";
                    }
                }
                else
                {
                    this.Result = "Could not locate the site provided.";
                }
            }
            else
            {
                this.Result = "An invalid site was provided.";
            }


        }
    }
}
