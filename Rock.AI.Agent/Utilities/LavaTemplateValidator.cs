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
using System.Runtime.CompilerServices;

using Rock.AI.Agent.Classes;
using Rock.Lava;

namespace Rock.AI.Agent.Utilities;

/// <summary>
/// Checks that text an agent tool is about to save is valid Lava, so a tool can
/// refuse the save with the parse error instead of storing a template that fails
/// when it renders.
/// </summary>
internal static class LavaTemplateValidator
{
    #region Methods

    /// <summary>
    /// Parses the value being set as Lava and adds an error to the helper when it
    /// does not parse. A value that is not set, or is being cleared, is not checked.
    /// </summary>
    /// <param name="helper">The tool helper that collects the errors.</param>
    /// <param name="parameter">The value the tool is about to save.</param>
    /// <param name="parameterExpression">The name of the parameter, used in the error message.</param>
    internal static void ValidateLava( AgentToolHelper helper, SetOrClear<string> parameter, [CallerArgumentExpression( nameof( parameter ) )] string parameterExpression = null )
    {
        if ( parameter == null || parameter.ClearValue )
        {
            return;
        }

        ValidateLava( helper, parameter.Value, parameterExpression );
    }

    /// <summary>
    /// Parses the value as Lava and adds an error to the helper when it does not
    /// parse. An empty value is not checked.
    /// </summary>
    /// <param name="helper">The tool helper that collects the errors.</param>
    /// <param name="value">The text the tool is about to save.</param>
    /// <param name="parameterExpression">The name of the parameter, used in the error message.</param>
    internal static void ValidateLava( AgentToolHelper helper, string value, [CallerArgumentExpression( nameof( value ) )] string parameterExpression = null )
    {
        if ( helper == null )
        {
            throw new ArgumentNullException( nameof( helper ) );
        }

        var parseError = GetLavaParseError( value );

        if ( parseError != null )
        {
            helper.AddError( $"{parameterExpression} contains Lava that does not parse. {parseError}" );
        }
    }

    /// <summary>
    /// Gets the parse error for the text, or <c>null</c> when it parses.
    /// </summary>
    /// <param name="value">The text to parse as Lava.</param>
    /// <returns>The user facing parse error, or <c>null</c> when the text is valid or empty.</returns>
    internal static string GetLavaParseError( string value )
    {
        if ( value.IsNullOrWhiteSpace() )
        {
            return null;
        }

        // ParseTemplate returns null when no Lava engine is running. Nothing can
        // render the text in that case either, so there is nothing to check.
        var parseResult = LavaService.ParseTemplate( value );

        if ( parseResult == null || !parseResult.HasErrors )
        {
            return null;
        }

        return parseResult.GetLavaException()?.GetUserMessage() ?? "The Lava could not be parsed.";
    }

    #endregion
}
