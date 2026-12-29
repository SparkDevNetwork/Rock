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
/*
    12/2/26 - CLAUDE

    The {% execute %} command is retiring in v21, so it is not ported to .NET
    Core and is only built for .NET Framework. It is the only code on .NET
    Core that used CS-Script, so the CS-Script package is no longer
    referenced there either. On .NET Core the command is not registered, so
    a template that uses it gets an unknown tag error.

    Reason: {% execute %} is retiring in v21 and is not ported to .NET Core.
*/
#if NETFRAMEWORK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

using CSScriptLibrary;

namespace Rock.Lava.Blocks
{
    /// <summary>
    /// Renders a Lava template as a C# function with a string return value, executes the function and returns the output.
    /// </summary>
    public class ExecuteBlock : LavaBlockBase, ILavaSecured
    {
        private RuntimeType _runtimeType = RuntimeType.SCRIPT;
        private List<string> _imports = new List<string>();

        /// <inheritdoc />
        /// <remarks>
        /// The content of an execute block is C# code, not Lava. It must not be parsed
        /// with {% liquid %} body semantics when this block is nested inside a {% lava %} tag.
        /// </remarks>
        public override bool IsContentLavaCode => false;

        /// <summary>
        /// Initializes the specified tag name.
        /// </summary>
        /// <param name="tagName">Name of the tag.</param>
        /// <param name="markup">The markup.</param>
        /// <param name="tokens">The tokens.</param>
        public override void OnInitialize( string tagName, string markup, List<string> tokens )
        {
            var settings = LavaElementAttributes.NewFromMarkup( markup );
            var parms = settings.Attributes;

            if ( parms.Any( p => p.Key == "type" ) )
            {
                if (parms["type"].ToLower() == "class" )
                {
                    _runtimeType = RuntimeType.CLASS;
                }
                else
                {
                    _runtimeType = RuntimeType.SCRIPT;
                }
            }

            if ( parms.Any( p => p.Key == "import" ) )
            {
                _imports = parms["import"].Split( ',' ).ToList();
            }

            base.OnInitialize( tagName, markup, tokens );
        }

        /// <summary>
        /// Renders the specified context.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="result">The result.</param>
        public override void OnRender( ILavaRenderContext context, TextWriter result )
        {
            // first ensure that entity commands are allowed in the context
            if ( !this.IsAuthorized( context ) )
            {
                result.Write( string.Format( LavaBlockBase.NotAuthorizedMessage, this.SourceElementName ) );
                return;
            }

            using ( TextWriter temp = new StringWriter() )
            {
                base.OnRender( context, temp );

                var userScript = temp.ToString();

                if ( _runtimeType == RuntimeType.SCRIPT )
                {
                    // add default convenience import
                    _imports.Insert( 0, "Rock.Data" );
                    _imports.Insert( 0, "Rock.Model" );
                    _imports.Insert( 0, "Rock" );
                    _imports.Insert( 0, "System" );

                    // treat this as a script
                    string imports = string.Empty;

                    // create needed imports
                    foreach ( string import in _imports )
                    {
                        string importStatement = string.Format( "using {0};", CleanInput( import ).Trim() );

                        // ensure the import statement isn't already used
                        if ( !imports.Contains( importStatement ) )
                        {
                            imports = imports + Environment.NewLine + importStatement;
                        }
                    }


                    // build class for the script
                    string script = string.Format( @"{0}
                                     public class Script
                                     {{
                                         public string Execute()
                                         {{
                                             {1}
                                         }}
                                     }}", imports, userScript );

                    dynamic csScript = CSScript.Evaluator.LoadCode<ILavaScript>( script );

                    string scriptResult = csScript.Execute();
                    result.Write( scriptResult );
                }
                else
                {
                    // treat this like a class
                    dynamic csScript = CSScript.Evaluator.LoadCode<ILavaScript>( userScript );
                    string scriptResult = csScript.Execute();
                    result.Write( scriptResult );
                }


            }
        }

        /// <summary>
        /// Cleans the input.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <returns></returns>
        private string CleanInput( string input )
        {
            return input.Replace( "\"", "" ).Replace( @"\", "" );
        }

        #region ILavaSecured

        /// <inheritdoc/>
        public string RequiredPermissionKey
        {
            get
            {
                return "Execute";
            }
        }

        #endregion
    }

    /// <summary>
    /// Enum for the type of runtime
    /// </summary>
    enum RuntimeType
    {
        SCRIPT, CLASS
    }


    /// <summary>
    /// Generic interface for the lava classes to ensure we call Execute and not care about the class name they use
    /// </summary>
    public interface ILavaScript
    {
        /// <summary>
        /// Executes this instance.
        /// </summary>
        /// <returns></returns>
        string Execute();
    }
}
#endif
