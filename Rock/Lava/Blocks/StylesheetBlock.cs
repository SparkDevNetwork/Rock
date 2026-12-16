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

using Rock.Configuration;
using Rock.Net;
using Rock.Web.Cache;
using Rock.Web.UI;

namespace Rock.Lava.Blocks
{
    /// <summary>
    /// Sql stores the result of provided SQL query into a variable.
    ///
    /// {% sql results %}
    /// SELECT [FirstName], [LastName] FROM [Person]
    /// {% endsql %}
    /// </summary>
    public class StylesheetBlock : LavaBlockBase
    {
        private static readonly Regex Syntax = new Regex( @"(\w+)" );

        string _markup = string.Empty;

        /// <inheritdoc />
        /// <remarks>
        /// The content of a stylesheet block is CSS, not Lava. It must not be parsed with
        /// {% liquid %} body semantics when nested inside a {% lava %} tag.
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
            var rockRequestContext = context.GetRockRequestContext();

#if REVIEW_NETFRAMEWORK
            // Get the current page object if it is available.
            RockPage page = null;

            if ( HttpContext.Current != null )
            {
                page = HttpContext.Current.Handler as RockPage;
            }
#endif

            var settings = GetAttributesFromMarkup( _markup, context );
            var parms = settings.Attributes;

            using ( TextWriter twStylesheet = new StringWriter() )
            {
                base.OnRender( context, twStylesheet );

                var stylesheet = twStylesheet.ToString();

                if ( parms.ContainsKey( "compile" ) )
                {
#if REVIEW_NETFRAMEWORK
                    if ( parms["compile"] == "less" )
                    {
                        if ( parms.ContainsKey( "import" ) )
                        {
                            // import statements should go at the end to allow for default variable assignment in the beginning
                            // to help reduce the number of Less errors we automatically add the bootstrap and core rock variables files
                            var importStatements = string.Empty;

                            var importSource = "~/Styles/Bootstrap/variables.less,~/Styles/_rock-variables.less," + parms["import"];

                            var importFiles = importSource.Split( ',' );
                            foreach ( var importFile in importFiles )
                            {
                                var filePath = string.Empty;
                                string fullPath = string.Empty;

                                if ( !importFile.StartsWith( "~" ) )
                                {
                                    filePath = $"~~/Styles/{importFile}";
                                }
                                else
                                {
                                    filePath = importFile;
                                }

                                if ( rockRequestContext != null )
                                {
                                    try
                                    {
                                        filePath = rockRequestContext.ResolveRockUrl( filePath );
                                        fullPath = RockApp.Current.MapPath( "~/" ) + filePath;
                                    }
                                    catch
                                    {
                                        // Intentionally ignore any errors. This prevents a single
                                        // bad import from breaking the entire stylesheet.
                                    }
                                }
#if NETFRAMEWORK
                                else if ( page != null )
                                {
                                    filePath = page.ResolveRockUrl( filePath );
                                    fullPath = RockApp.Current.MapPath( "~/" ) + filePath;
                                }
#endif

                                // Only files the Less compiler is allowed to read are imported.
                                if ( fullPath.IsNotNullOrWhiteSpace() && StylesheetLessCompiler.IsAllowedPath( fullPath ) && File.Exists( fullPath ) )
                                {
                                    importStatements = $"{importStatements}{Environment.NewLine}@import \"{fullPath}\";";
                                }
                            }

                            stylesheet = $"{stylesheet}{Environment.NewLine}{importStatements}";
                        }

                        // ok we have our less stylesheet let's see if it's been cached (less can take ~100ms to compile so let's try not to do that if necessary)
                        if ( parms.ContainsKey( "cacheduration" ) )
                        {
                            var cacheKey = "Lava:StylesheetLess:" + stylesheet.Sha256Hash();
                            var cachedStylesheet = RockCache.Get( cacheKey ) as string;

                            if ( cachedStylesheet.IsNotNullOrWhiteSpace() )
                            {
                                stylesheet = cachedStylesheet;
                            }
                            else
                            {
                                stylesheet = StylesheetLessCompiler.Compile( stylesheet );

                                // check if we should cache this
                                if ( parms.ContainsKey( "cacheduration" ) && stylesheet.IsNotNullOrWhiteSpace() )
                                {
                                    int cacheDuration = 0;
                                    Int32.TryParse( parms["cacheduration"], out cacheDuration );

                                    if ( cacheDuration > 0 )
                                    {
                                        RockCache.AddOrUpdate( cacheKey, null, stylesheet, RockDateTime.Now.AddSeconds( cacheDuration ) );
                                    }
                                }

                            }
                        }
                        else
                        {
                            stylesheet = StylesheetLessCompiler.Compile( stylesheet );
                        }
                    }
#endif

                    if ( stylesheet == string.Empty )
                    {
                        if ( parms.ContainsKey( "id" ) )
                        {
                            result.Write( $"An error occurred compiling the Less for this stylesheet (id: {parms["id"]})." );
                        }
                        else
                        {
                            result.Write( "An error occurred compiling the Less for this stylesheet." );
                        }
                        return;
                    }
                }

                var styleText = $"{Environment.NewLine}<style>{stylesheet}</style>{Environment.NewLine}";

#if REVIEW_NETFRAMEWORK
                if ( page != null )
                {
                    if ( parms.ContainsKey( "id" ) )
                    {
                        var identifier = parms["id"];
                        if ( identifier.IsNotNullOrWhiteSpace() )
                        {
                            var controlId = "css-" + identifier;

                            var cssControl = page.Header.FindControl( controlId );
                            if ( cssControl == null )
                            {
                                cssControl = new System.Web.UI.LiteralControl( styleText );
                                cssControl.ID = controlId;
                                page.Header.Controls.Add( cssControl );
                            }
                        }
                    }
                    else
                    {
                        page.Header.Controls.Add( new System.Web.UI.LiteralControl( styleText ) );
                    }
                }
                else
#endif
                {
                    result.Write( styleText );
                }
            }
        }

        internal static LavaElementAttributes GetAttributesFromMarkup( string markup, ILavaRenderContext context )
        {
            var settings = LavaElementAttributes.NewFromMarkup( markup, context );

            settings.AddOrIgnore( "cacheduration", "0" );

            return settings;
        }
    }
}