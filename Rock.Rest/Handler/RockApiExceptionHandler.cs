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
using System.Net;
using System.Net.Http;
using System.Web.Http.ExceptionHandling;
using System.Web.Http.Results;

using Rock.Security;

namespace Rock.Rest
{
    /// <summary>
    /// 
    /// </summary>
    public class RockApiExceptionHandler : ExceptionHandler
    {
        /// <summary>
        /// Determines whether the exception should be handled.
        /// </summary>
        /// <param name="context">The exception handler context.</param>
        /// <returns>
        /// true if the exception should be handled; otherwise, false.
        /// </returns>
        public override bool ShouldHandle( ExceptionHandlerContext context )
        {
            return true;
        }

        /// <summary>
        /// When overridden in a derived class, handles the exception synchronously.
        /// </summary>
        /// <param name="context">The exception handler context.</param>
        public override void Handle( ExceptionHandlerContext context )
        {
            // The caller sent a value that can't be saved. The message is safe
            // to show to everyone and tells them what to correct.
            if ( context.Exception is PropertyValidationException validationException )
            {
                context.Result = new ResponseMessageResult( context.Request.CreateErrorResponse( HttpStatusCode.BadRequest, validationException.Message ) );
                return;
            }

            // Only active administrators may view the error details.
            context.RequestContext.IncludeErrorDetail = Rock.Web.ErrorDetailsAccess.IsActiveAdministrator();

            ExceptionResult result = context.Result as ExceptionResult;

            // fix up context.Result.IncludeErrorMessage if it didn't get set when we set context.RequestContext.IncludeErrorDetail
            // see comments in https://aspnetwebstack.codeplex.com/workitem/1248
            if ( result != null && result.IncludeErrorDetail != context.RequestContext.IncludeErrorDetail )
            {
                
                context.Result = new ExceptionResult( result.Exception, context.RequestContext.IncludeErrorDetail, result.ContentNegotiator, context.Request, result.Formatters );
            }

            base.Handle( context );
        }
    }
}
