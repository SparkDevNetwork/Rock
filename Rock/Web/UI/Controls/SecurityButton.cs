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
using System.Web;
using System.Web.UI;
using System.Web.UI.HtmlControls;

namespace Rock.Web.UI.Controls
{
    /// <summary>
    /// A Button for setting security for a particular secured item
    /// </summary>
    [ToolboxData( "<{0}:SecurityButton runat=server></{0}:SecurityButton>" )]
    public class SecurityButton : HtmlAnchor
    {
        /// <summary>
        /// Gets or sets the entity type id.
        /// </summary>
        /// <value>
        /// The entity type id.
        /// </value>
        [
        Bindable( true ),
        Description( "The type of entity to secure." )
        ]
        public int EntityTypeId
        {
            get { return ViewState["EntityTypeId"] as int? ?? 0; }
            set { ViewState["EntityTypeId"] = value; }
        }

        /// <summary>
        /// Gets or sets the entity id.
        /// </summary>
        /// <value>
        /// The entity id.
        /// </value>
        [
        Bindable( true ),
        Description( "The id of the entity to secure." )
        ]
        public int EntityId
        {
            get { return ViewState["EntityId"] as int? ?? 0; }
            set { ViewState["EntityId"] = value; }
        }

        /// <summary>
        /// Called by the ASP.NET page framework to notify server controls that use composition-based implementation to create any child controls they contain in preparation for posting back or rendering.
        /// </summary>
        protected override void CreateChildControls()
        {
            base.CreateChildControls();

            HtmlGenericControl buttonIcon = new HtmlGenericControl( "i" );
            buttonIcon.Attributes.Add( "class", "ti ti-lock" );
            this.Controls.Add( buttonIcon );
        }

        /// <summary>
        /// Outputs server control content to a provided <see cref="T:System.Web.UI.HtmlTextWriter" /> object and stores tracing information about the control if tracing is enabled.
        /// </summary>
        /// <param name="writer">The <see cref="T:System.Web.UI.HtmlTextWriter" /> object that receives the control content.</param>
        public override void RenderControl( HtmlTextWriter writer )
        {
            var title = Title;
            var titleUpper = title.ToUpper();
            const string SECURE_UPPER = "SECURE";
            const string SECURE_TITLE = "Secure";

            // If the control is specifying "Secure some title" ex. "Secure Person"
            if ( titleUpper.StartsWith( SECURE_UPPER ) )
            {
                // The information after "Secure" ex. "Secure Person" would be just "Person" in the substring
                var titleSubString = title.SubstringSafe( 6 ).Trim();

                // If there is a Title substring part and the controls Title property does not start with "Secure " <-- with a space
                if ( !titleSubString.IsNullOrWhiteSpace() && !titleUpper.StartsWith( $"{SECURE_UPPER} " ) )
                {
                    title = $"{SECURE_TITLE} {titleSubString}";
                }
            }
            // Otherwise show the title as "Secure " plus the controls Title property ex. "Secure Person"
            else
            {
                title = $"{SECURE_TITLE} {title}";
            }

            this.HRef = GetSecureDialogHref( EntityTypeId, EntityId, title, this.Page.ResolveUrl );

            base.RenderControl( writer );
        }

        /// <summary>
        /// Gets the javascript: link that opens the Secure dialog for an entity.
        /// Used by both the <see cref="SecurityButton"/> and the <see cref="SecurityField"/> grid column.
        /// </summary>
        /// <param name="entityTypeId">The entity type identifier.</param>
        /// <param name="entityId">The entity identifier.</param>
        /// <param name="title">The dialog title, passed to the Secure page as the "t" parameter.</param>
        /// <param name="resolveUrl">The function that resolves an app-relative (~/) URL.</param>
        /// <returns>The value for the href attribute.</returns>
        internal static string GetSecureDialogHref( int entityTypeId, int entityId, string title, Func<string, string> resolveUrl )
        {
            /*
                11/30/2026 - MSE

                The title is often a record name that a person with only EDIT access can change.
                The browser percent-decodes the body of a javascript: link before it runs, so
                escaping only the quotes in the title (the old EscapeQuotes approach) let an
                encoded backslash or quote end the JavaScript string early. Encode the URL as a
                JavaScript string, then double every percent sign so that the decoded script
                still holds the URL text exactly as it was built. An ampersand in the title is
                handled by UrlEncode (%26 becomes %2526 here, %26 after the browser decodes it),
                so the 01/26/2024 ampersand workaround is no longer needed.

                Reason: Prevent a record name from running as script in the Secure link.
            */
            string url = resolveUrl( string.Format( "~/Secure/{0}/{1}?t={2}&pb=&sb=Done", entityTypeId, entityId, HttpUtility.UrlEncode( title ) ) );
            string script = HttpUtility.JavaScriptStringEncode( url ).Replace( "%", "%25" );
            return "javascript: Rock.controls.modal.show($(this), '" + script + "')";
        }
    }
}