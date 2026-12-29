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
#if NET
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Rock.Model;
using Rock.Net;
using Rock.Rest;
using Rock.Rest.Filters;
using Rock.Rest.v2;
using Rock.Rest.v2.Models;
using Rock.Tests.Shared.TestFramework;
using Rock.ViewModels.Rest.Models;

namespace Rock.Tests.Rest;

/// <summary>
/// Checks that the v2 API endpoints send the same responses on .NET as they
/// do on .NET Framework.
/// </summary>
[TestClass]
public class NetCoreResponseTests
{
    #region Create

    [TestMethod]
    public void Create_ReturnsCreatedWithAddressOfNewItem()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var accessor = new RockRequestContextAccessor();
        var requestContextMock = new Mock<RockRequestContext> { CallBase = true };
        requestContextMock.Setup( m => m.RootUrlPath ).Returns( "https://rock.example.com" );
        var holder = accessor.AttachRequest( requestContextMock.Object );

        try
        {
            // A mocked entity counts as a proxy, so the helper saves it as is
            // instead of asking the mocked database set for a proxy.
            var tag = new Mock<Tag> { CallBase = true }.Object;
            tag.Name = "Test";

            var helper = new CrudEndpointHelper<Tag, TagService>( new TagsController() )
            {
                IsSecurityIgnored = true
            };

            var result = helper.Create( tag );

            Assert.IsInstanceOfType<CreatedResult>( result, ( ( result as ObjectResult )?.Value ).ToJson() );

            var createdResult = ( CreatedResult ) result;
            var responseBag = ( CreatedAtResponseBag ) createdResult.Value;
            var expectedLocation = $"https://rock.example.com/api/v2/models/tags/{tag.Id}";

            Assert.AreEqual( 201, createdResult.StatusCode );
            Assert.AreEqual( expectedLocation, createdResult.Location );
            Assert.AreEqual( tag.Guid, responseBag.Guid );
            Assert.AreEqual( expectedLocation, responseBag.Location );
        }
        finally
        {
            accessor.DetachRequest( holder );
        }
    }

    #endregion

    #region Lava Application Endpoints

    [TestMethod]
    public async Task LavaContentResult_SendsStatusContentTypeAndCacheHeader()
    {
        var (response, body) = await ExecuteAsync( new LavaAppController.LavaContentResult( HttpStatusCode.NotFound, "{\"name\":\"\u00e9\"}", "application/json", "no-store" ) );

        Assert.AreEqual( 404, response.StatusCode );
        Assert.AreEqual( "application/json; charset=utf-8", response.ContentType );
        Assert.AreEqual( "no-store", response.Headers["Cache-Control"].ToString() );
        Assert.AreEqual( "{\"name\":\"\u00e9\"}", body );
    }

    [TestMethod]
    public async Task LavaContentResult_WithoutContent_SendsOnlyStatus()
    {
        var (response, body) = await ExecuteAsync( new LavaAppController.LavaContentResult( HttpStatusCode.Unauthorized, null, "text/html", string.Empty ) );

        Assert.AreEqual( 401, response.StatusCode );
        Assert.IsNull( response.ContentType );
        Assert.IsFalse( response.Headers.ContainsKey( "Cache-Control" ) );
        Assert.AreEqual( string.Empty, body );
    }

    #endregion

    #region Controls

    [TestMethod]
    public void InternalServerError_DoesNotShowDetailsToAnonymousCaller()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var controller = ( ControlsController ) System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject( typeof( ControlsController ) );

        var result = ( ObjectResult ) controller.InternalServerError( new InvalidOperationException( "private details" ) );
        var json = result.Value.ToJson();

        Assert.AreEqual( 500, result.StatusCode );
        StringAssert.Contains( json, "An error has occurred." );
        Assert.IsFalse( json.Contains( "private details" ) );
    }

    #endregion

    #region Security

    [TestMethod]
    public async Task SecuredAttribute_NotAuthorized_SendsPlainUnauthorizedStatus()
    {
        using var scope = TestHelper.CreateScopedRockApp();

        // No authentication scheme is registered here, so a result that needs
        // one would throw instead of sending the status code.
        var httpContext = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        httpContext.Request.Method = "POST";

        var descriptor = new ControllerActionDescriptor
        {
            ControllerName = "Test",
            ControllerTypeInfo = typeof( NetCoreResponseTests ).GetTypeInfo(),
            MethodInfo = typeof( NetCoreResponseTests ).GetMethod( nameof( SecuredAttribute_NotAuthorized_SendsPlainUnauthorizedStatus ) )
        };
        var actionContext = new ActionContext( httpContext, new RouteData(), descriptor );
        var executingContext = new ActionExecutingContext( actionContext, new List<IFilterMetadata>(), new Dictionary<string, object>(), null );
        var isActionRun = false;

        await new SecuredAttribute().OnActionExecutionAsync( executingContext, () =>
        {
            isActionRun = true;
            return Task.FromResult<ActionExecutedContext>( null );
        } );

        Assert.IsFalse( isActionRun );
        Assert.IsNotNull( executingContext.Result );

        await executingContext.Result.ExecuteResultAsync( actionContext );

        Assert.AreEqual( 401, httpContext.Response.StatusCode );
    }

    #endregion

    #region Support Methods

    /// <summary>
    /// Runs a result and reads what it sent.
    /// </summary>
    /// <param name="result">The result to run.</param>
    /// <returns>The response and its body.</returns>
    private static async Task<(HttpResponse Response, string Body)> ExecuteAsync( IActionResult result )
    {
        var httpContext = new DefaultHttpContext();
        var stream = new MemoryStream();
        httpContext.Response.Body = stream;

        await result.ExecuteResultAsync( new ActionContext { HttpContext = httpContext } );

        return (httpContext.Response, Encoding.UTF8.GetString( stream.ToArray() ));
    }

    #endregion
}
#endif
