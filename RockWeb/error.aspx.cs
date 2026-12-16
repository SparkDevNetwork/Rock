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
using System.Linq;
using System.Web;
using System.Web.UI;
using System.Web.UI.WebControls;
using Rock;
using Rock.Communication;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Web.Cache;

namespace RockWeb
{
    /// <summary>
    /// 
    /// </summary>
    public partial class Error : System.Web.UI.Page
    {
        /// <summary>
        /// Handles the Init event of the Page control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected void Page_Init( object sender, EventArgs e )
        {
            // Ensure that the request is not cached by CDNs
            Response.Headers.Add( "Cache-Control", "private" );
            
            var proxySafeUri = Request.UrlProxySafe();

            // If this is an API call, set status code and exit
            if ( proxySafeUri.Query.Contains( proxySafeUri.Authority + ResolveUrl( "~/api/" ) ) )
            {
                Response.StatusCode = 500;
                Response.Write( "An error has occurred. See the ExceptionLog in Rock for details." );
                Response.Flush();
                Response.End();
                return;
            }

            // If this is an call to the handler page, set status code and exit
            string[] handlers = new string[] {
                proxySafeUri.Authority + ResolveUrl( "~/FileUploader.ashx" ),
                proxySafeUri.Authority + ResolveUrl( "~/ImageUploader.ashx" )
            };

            if ( handlers.Any( a => proxySafeUri.Query.Contains( a ) ) )
            {
                Response.StatusCode = 500;
                Response.Write( "An error has occurred. See the ExceptionLog in Rock for details." );
                Response.Flush();
                Response.End();
                return;
            }
        }

        /// <summary>
        /// Handles the Load event of the Page control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
        protected void Page_Load( object sender, EventArgs e )
        {
            try
            {
                lLogoSvg.Text = System.IO.File.ReadAllText( RockApp.Current.MapPath( "~/Assets/Images/rock-logo-sm.svg" ) );

                string errorType = Request["type"];
                if ( string.IsNullOrWhiteSpace( errorType ) )
                {
                    errorType = "exception";
                }

                if ( errorType.Equals( "security", StringComparison.OrdinalIgnoreCase ) )
                {
                    ShowSecurityError();
                }
                else
                {
                    ShowException();
                }
            }
            catch 
            {
                // intentionally ignore exception
            }
            finally
            {
                // Tell the browsers to not cache.
                Response.Cache.SetCacheability( System.Web.HttpCacheability.NoCache );
                Response.Cache.SetExpires( DateTime.UtcNow.AddHours( -1 ) );
                Response.Cache.SetNoStore();
            }
        }

        /// <summary>
        /// Shows the security error.
        /// </summary>
        private void ShowSecurityError()
        {
            pnlSecurity.Visible = true;
            pnlException.Visible = false;
        }

        /// <summary>
        /// Shows the exception.
        /// </summary>
        private void ShowException()
        {
            Exception ex = GetSavedValue( "RockLastException" ) as Exception;
            if ( ex != null )
            {
                bool partialPostback = Request.Headers["X-Requested-With"] == "XMLHttpRequest";

                int? siteId = ( GetSavedValue( "Rock:SiteId" ) ?? string.Empty ).ToString().AsIntegerOrNull();
                if ( !partialPostback && siteId.HasValue )
                {
                    var site = SiteCache.Get( siteId.Value );
                    if ( site != null && !string.IsNullOrWhiteSpace( site.ErrorPage ) )
                    {
                        Context.Response.Redirect( site.ErrorPage, false );
                        Context.ApplicationInstance.CompleteRequest();
                        return;
                    }
                }

                pnlSecurity.Visible = false;
                pnlException.Visible = true;

                int? errorLevel = ( GetSavedValue( "RockExceptionOrder" ) ?? string.Empty ).ToString().AsIntegerOrNull();

                ClearSavedValue( "RockExceptionOrder" );
                ClearSavedValue( "RockLastException" );

                // Level 66 is only set when Rock fails to start, when no one can sign in.
                bool showDetails = errorLevel.HasValue && errorLevel.Value == 66;
                if ( !showDetails )
                {
                    // Only active administrators may view the error details.
                    showDetails = Rock.Web.ErrorDetailsAccess.IsActiveAdministrator();
                }

                if ( ex is HttpRequestValidationException )
                {
                    lErrorInfo.Text = "<h3>Exception Log:</h3>";
                    lErrorInfo.Text += "<div class=\"alert alert-danger\">";
                    lErrorInfo.Text += "<h4>Invalid Content</h4>";
                    lErrorInfo.Text += "<p>One or more of the fields contained invalid characters. Please make sure that your entries do not contain any angle brackets like &lt; or &gt;.";
                    lErrorInfo.Text += "</div>";
                }
                else
                {
                    if ( showDetails )
                    {
                        lErrorInfo.Text = "<h3>Exception Log:</h3>";
                        ProcessException( ex, " " );
                    }
                }

                if ( partialPostback )
                {
                    Response.StatusCode = 500;
                    Response.Clear();

                    if ( ex is HttpRequestValidationException )
                    {
                        Response.Write( "One or more of the fields contains invalid characters. Please make sure that your entries do not contain any angle brackets like &lt; or &gt;." );
                    }
                    else if ( ex is PropertyValidationException || ex.InnerException is PropertyValidationException )
                    {
                        // The message is written for the person who is saving, and
                        // tells them what to correct.
                        var validationException = ex as PropertyValidationException ?? ex.InnerException;

                        Response.Write( HttpUtility.HtmlEncode( validationException.Message ) );
                    }
                    else
                    {
                        if ( showDetails )
                        {
                            var stackTrace = HttpUtility.HtmlEncode( ex.StackTrace );
                            // go get the important exception
                            while ( ex.InnerException != null )
                            {
                                ex = ex.InnerException;
                                if ( ex != null )
                                {
                                    stackTrace = HttpUtility.HtmlEncode( ex.StackTrace ) + "<br/>" + stackTrace;
                                }
                            }

                            Response.Write( string.Format( "{0}<p><pre>{1}</pre>", HttpUtility.HtmlEncode( ex.Message ), stackTrace ) );
                        }
                        else
                        {
                            Response.Write( "An error has occurred while processing your request.  Your organization's administrators have been notified of this problem." );
                        }
                    }

                    Response.Flush();
                    Response.End();
                    return;
                }
            }
        }

        /// <summary>
        /// Processes the exception.
        /// </summary>
        /// <param name="ex">The ex.</param>
        /// <param name="exLevel">The ex level.</param>
        private void ProcessException( Exception ex, string exLevel )
        {
            lErrorInfo.Text += "<div class=\"alert alert-danger\">";
            lErrorInfo.Text += "<h4>" + exLevel + ex.GetType().Name + " in " + HttpUtility.HtmlEncode( ex.Source ) + "</h4>";
            lErrorInfo.Text += "<p><strong>Message</strong><br>" + HttpUtility.HtmlEncode( ex.Message ) + "</p>";
            lErrorInfo.Text += "<p><strong>Stack Trace</strong><br><pre>" + HttpUtility.HtmlEncode( ex.StackTrace ) + "</pre></p>";
            lErrorInfo.Text += "</div>";

            // check for inner exception
            if ( ex.InnerException != null )
            {
                ProcessException( ex.InnerException, "-" + exLevel );
            }
        }

        /// <summary>
        /// Gets the saved value.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <returns></returns>
        private object GetSavedValue( string key )
        {
            // Values saved for this request come first.
            object item = Context.Items[key];

            if ( item == null && Context.Session != null )
            {
                item = Context.Session[key];
            }

            if ( item == null )
            {
                item = Context.Cache[key];
            }

            return item;
        }

        /// <summary>
        /// Clears the saved value.
        /// </summary>
        /// <param name="key">The key.</param>
        private void ClearSavedValue( string key )
        {
            Context.Items.Remove( key );

            if ( Context.Session != null )
            {
                Context.Session.Remove( key );
            }

            Context.Cache.Remove( key );
        }
    }
}
