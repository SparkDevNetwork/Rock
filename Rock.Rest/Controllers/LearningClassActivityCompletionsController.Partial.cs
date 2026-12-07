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
using System.Web.Http;

using Rock.Data;
using Rock.Model;

namespace Rock.Rest.Controllers
{
    /// <summary>
    /// LearningClassActivityCompletions REST API
    /// </summary>
    public partial class LearningClassActivityCompletionsController
    {
        /// <inheritdoc/>
        protected override void CheckCanEdit( LearningClassActivityCompletion entity )
        {
            base.CheckCanEdit( entity );

            if ( entity == null )
            {
                throw new HttpResponseException( HttpStatusCode.BadRequest );
            }

            // Writing a completion changes grades, so require EDIT_GRADES on the class
            // the same way the Learning Class Activity Completion Detail block does.
            if ( !entity.IsAuthorized( Rock.Security.Authorization.EDIT_GRADES, GetPerson() ) )
            {
                throw new HttpResponseException( HttpStatusCode.Unauthorized );
            }
        }

        /// <inheritdoc/>
        protected override void CheckCanEditAfterUpdate( LearningClassActivityCompletion entity )
        {
            base.CheckCanEditAfterUpdate( entity );

            // Check EDIT_GRADES on the activity named by the updated LearningClassActivityId.
            using ( var rockContext = new RockContext() )
            {
                var activity = new LearningClassActivityService( rockContext ).Get( entity.LearningClassActivityId );
                if ( activity == null )
                {
                    throw new HttpResponseException( HttpStatusCode.Unauthorized );
                }

                if ( !activity.IsAuthorized( Rock.Security.Authorization.EDIT_GRADES, GetPerson() ) )
                {
                    throw new HttpResponseException( HttpStatusCode.Unauthorized );
                }
            }
        }
    }
}
