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
// REST controllers use a different base class in newer versions of .NET.
#if NETFRAMEWORK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Web.Http;

using Microsoft.Extensions.DependencyInjection;

using Rock.Configuration;
using Rock.Net;

namespace Rock.Tests.Shared.TestFramework;

/// <summary>
/// Helper methods for testing REST controllers with a mocked database.
/// </summary>
/// <remarks>
/// A test calls the action methods of the controller directly. This means that
/// attributes such as <c>[Authenticate]</c> and <c>[Secured]</c> are not used,
/// so these tests do not prove who is allowed to call an action.
/// </remarks>
public static class MockControllerHelper
{
    /// <summary>
    /// Creates a REST controller that is ready to have its action methods called.
    /// </summary>
    /// <remarks>
    /// Any constructor parameters are provided by the current <see cref="RockApp"/>,
    /// the same way that Rock does it. Register the services a controller needs
    /// when calling <see cref="TestHelper.CreateScopedRockApp(Action{ServiceCollection})"/>.
    /// </remarks>
    /// <typeparam name="TController">The type of controller to create.</typeparam>
    /// <param name="options">The options that describe the request, or <c>null</c> for an anonymous request.</param>
    /// <returns>A new instance of the controller.</returns>
    public static TController CreateController<TController>( MockControllerOptions options = null )
        where TController : ApiController
    {
        options = options ?? new MockControllerOptions();

        var controller = ActivatorUtilities.CreateInstance<TController>( RockApp.Current );

        controller.Configuration = new HttpConfiguration();
        controller.Request = CreateRequest( options );
        controller.Request.SetConfiguration( controller.Configuration );

        SetRequestContext( controller, options );

        return controller;
    }

    /// <summary>
    /// Creates the request for a controller.
    /// </summary>
    /// <param name="options">The options that describe the request.</param>
    /// <returns>A new instance of <see cref="HttpRequestMessage"/>.</returns>
    private static HttpRequestMessage CreateRequest( MockControllerOptions options )
    {
        var queryParameters = options.QueryParameters ?? new Dictionary<string, string>();
        var queryString = queryParameters
            .Select( p => $"{Uri.EscapeDataString( p.Key )}={Uri.EscapeDataString( p.Value ?? string.Empty )}" )
            .JoinStrings( "&" );

        var request = new HttpRequestMessage
        {
            RequestUri = new Uri( $"http://localhost/api/test?{queryString}" )
        };

        if ( options.CurrentPerson != null )
        {
            // The GetPerson() method of the controller looks for the person here.
            request.Properties["Person"] = options.CurrentPerson;
        }

        return request;
    }

    /// <summary>
    /// Sets the request context of controllers that inherit from ApiControllerBase.
    /// </summary>
    /// <param name="controller">The controller to update.</param>
    /// <param name="options">The options that describe the request.</param>
    private static void SetRequestContext( ApiController controller, MockControllerOptions options )
    {
        // Rock sets this while it processes a request, so the setter is private.
        // Reflection avoids a reference to Rock.Rest, which would add several
        // packages to the test project of every plugin.
        for ( var type = controller.GetType(); type != null; type = type.BaseType )
        {
            if ( type.FullName == "Rock.Rest.ApiControllerBase" )
            {
                type.GetProperty( nameof( RockRequestContext ) )
                    .SetValue( controller, MockBlockHelper.CreateRequestContext( options.QueryParameters, options.CurrentPerson ) );

                return;
            }
        }
    }
}
#endif
