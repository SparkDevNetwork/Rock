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
using System.IO;
using System.Text.RegularExpressions;
using System.Web;

using Rock.Web.Cache;
using Rock.Web.UI;

namespace Rock.Lava.Blocks
{
    /// <summary>
    /// Tag which allows a snippet of JavaScript to be executed in the browser.
    /// </summary>
    public class JavascriptBlock : LavaBlockBase
    {
        private static readonly Regex Syntax = new Regex( @"(\w+)" );

        string _markup = string.Empty;

        /// <inheritdoc />
        /// <remarks>
        /// The content of a javascript block is JavaScript source, not Lava. It must not be
        /// parsed with {% liquid %} body semantics when nested inside a {% lava %} tag —
        /// otherwise JS keywords like <c>for</c> or <c>if</c> at the start of a line would
        /// be misread as Lava tags.
        /// </remarks>
        public override bool IsContentLavaCode => false;

        /// <summary>
        /// Initializes the specified tag name.
        /// </summary>
        /// <param name="tagName">Name of the tag.</param>
        /// <param name="markup">The markup.</param>
        /// <param name="tokens">The tokens.</param>
        /// <exception cref="System.Exception">Could not find the variable to place results in.</exception>
        public override void OnInitialize( string tagName, string markup, List<string> tokens )
        {
            _markup = markup;

            base.OnInitialize( tagName, markup, tokens );
        }

        /// <summary>
        /// Renders the specified context.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="result">The result.</param>
        public override void OnRender( ILavaRenderContext context, TextWriter result )
        {
            var settings = GetAttributesFromMarkup( _markup, context );
            var parms = settings.Attributes;

            using ( TextWriter twJavascript = new StringWriter() )
            {
                base.OnRender( context, twJavascript );

                if ( parms["url"].IsNullOrWhiteSpace() )
                {
                    string javascript = "";

                    if ( !parms["disableanonymousfunction"].AsBoolean() )
                    {
                        javascript = $@"(function(){{
  {twJavascript.ToString()}
}})({parms["references"]});";
                    }
                    else
                    {
                        javascript = twJavascript.ToString();
                    }

                    WriteScript( $"{Environment.NewLine}<script>{javascript}</script>{Environment.NewLine}", parms, result );
                }
                else
                {
                    var url = ResolveRockUrl( context, parms["url"] );

                    WriteScript( $"{Environment.NewLine}<script src='{url}' type='text/javascript'></script>{Environment.NewLine}", parms, result );
                }
            }
        }

        /// <summary>
        /// Writes the script to the header of the current page, or to the
        /// result if there is no page. A script with an identifier is only
        /// added to the page once.
        /// </summary>
        /// <param name="scriptText">The HTML of the script element.</param>
        /// <param name="parms">The parameters of the block.</param>
        /// <param name="result">The writer to use when there is no page.</param>
        private static void WriteScript( string scriptText, Dictionary<string, string> parms, TextWriter result )
        {
            var hasIdentifier = parms.ContainsKey( "id" );

            // An empty identifier has never written anything.
            if ( hasIdentifier && parms["id"].IsNullOrWhiteSpace() )
            {
                return;
            }

#if REVIEW_NETFRAMEWORK
            if ( HttpContext.Current?.Handler is RockPage page )
            {
                if ( !hasIdentifier )
                {
                    page.Header.Controls.Add( new System.Web.UI.LiteralControl( scriptText ) );

                    return;
                }

                var controlId = "js-" + parms["id"];

                if ( page.Header.FindControl( controlId ) == null )
                {
                    page.Header.Controls.Add( new System.Web.UI.LiteralControl( scriptText ) { ID = controlId } );
                }

                return;
            }
#endif

            // The .NET Core page can't add to its header yet, so it always
            // ends up here, the same as the stylesheet block.
            result.Write( scriptText );
        }

        /// <summary>
        /// Resolves the rock URL.
        /// </summary>
        /// <param name="context">The lava render context.</param>
        /// <param name="url">The URL.</param>
        /// <returns>The resolved rock URL.</returns>
        private string ResolveRockUrl( ILavaRenderContext context, string url )
        {
            // Some requests (i.e. Obsidian block action requests) won't have a RockPage,
            // so try to resolve the URL using the RockRequestContext first.
            var rockRequestContext = context?.GetRockRequestContext();
            if ( rockRequestContext != null )
            {
                return rockRequestContext.ResolveRockUrl( url );
            }

#if REVIEW_NETFRAMEWORK
            var page = HttpContext.Current?.Handler as RockPage;
            if ( page == null )
            {
                // If we are not operating in the context of a page, return the unresolved URL.
                return url;
            }

            if ( url.StartsWith( "~~" ) )
            {
                string theme = "Rock";
                if ( page.Theme.IsNotNullOrWhiteSpace() )
                {
                    theme = page.Theme;
                }
                else if ( page.Site != null && page.Site.Theme.IsNotNullOrWhiteSpace() )
                {
                    theme = page.Site.Theme;
                }

                url = "~/Themes/" + theme + ( url.Length > 2 ? url.Substring( 2 ) : string.Empty );
            }

            return page.ResolveUrl( url );
#else
            return url;
#endif
        }

        internal static LavaElementAttributes GetAttributesFromMarkup( string markup, ILavaRenderContext context )
        {
            var settings = LavaElementAttributes.NewFromMarkup( markup, context );

            settings.AddOrIgnore( "cacheduration", "0" );
            settings.AddOrIgnore( "references", string.Empty );
            settings.AddOrIgnore( "disableanonymousfunction", "false" );
            settings.AddOrIgnore( "url", string.Empty );

            return settings;
        }
    }
}