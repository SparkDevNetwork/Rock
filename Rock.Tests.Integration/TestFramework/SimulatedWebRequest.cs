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
#if NET
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Net;
#endif

#if NETFRAMEWORK
using Http.TestLibrary;
#else
using Moq;

using Rock.Net;
using Rock.Tests.Shared.Utility;
#endif

namespace Rock.Tests.Integration.TestFramework;

/// <summary>
/// Simulates a web request until it is disposed. The request is available
/// from <c>HttpContext.Current</c> on .NET Framework, and from the current
/// request context on .NET.
/// </summary>
internal sealed class SimulatedWebRequest : IDisposable
{
#if NETFRAMEWORK
    private readonly HttpSimulator _simulator = new HttpSimulator();
#else
    private readonly RockRequestContextAccessor _accessor = new RockRequestContextAccessor();

    private readonly TrackingResponseContext _response = new TrackingResponseContext();
#endif

    /// <summary>
    /// Starts a simulated GET request.
    /// </summary>
    /// <param name="url">The full address of the request.</param>
    public SimulatedWebRequest( string url )
    {
        var uri = new Uri( url );

#if NETFRAMEWORK
        _simulator.SimulateRequest( uri );
#else
        var queryString = System.Web.HttpUtility.ParseQueryString( uri.Query );
        var requestMock = new Mock<IRequest>( MockBehavior.Strict );

        requestMock.SetupGet( r => r.RemoteAddress ).Returns( IPAddress.Loopback );
        requestMock.SetupGet( r => r.RequestUri ).Returns( uri );
        requestMock.SetupGet( r => r.Method ).Returns( "GET" );
        requestMock.SetupGet( r => r.QueryString ).Returns( queryString );
        requestMock.SetupGet( r => r.RouteData ).Returns( new Dictionary<string, object>() );
        requestMock.SetupGet( r => r.Headers ).Returns( new NameValueCollection( StringComparer.OrdinalIgnoreCase ) );
        requestMock.SetupGet( r => r.Cookies ).Returns( new Dictionary<string, string>() );
        requestMock.SetupGet( r => r.CookiesValuesAreUrlDecoded ).Returns( false );

        _accessor.RockRequestContext = new RockRequestContext( requestMock.Object, _response, currentUser: null );
#endif
    }

    /// <summary>
    /// Determines if the response sets a cookie.
    /// </summary>
    /// <param name="name">The name of the cookie.</param>
    /// <returns><c>true</c> if the response sets the cookie; otherwise, <c>false</c>.</returns>
    public bool HasResponseCookie( string name )
    {
#if NETFRAMEWORK
        return Array.IndexOf( System.Web.HttpContext.Current.Response.Cookies.AllKeys, name ) >= 0;
#else
        return _response.AddedCookies.Any( c => c.Name == name );
#endif
    }

    /// <inheritdoc/>
    public void Dispose()
    {
#if NETFRAMEWORK
        _simulator.Dispose();
#else
        _accessor.RockRequestContext = null;
#endif
    }
}
