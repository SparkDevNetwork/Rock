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

using System;

namespace Rock.Configuration.ConnectedServices.DataTransferObjects
{
    /// <summary>
    /// Represents the request to set whether a connected service is enabled.
    /// </summary>
    internal class SetEnabledRequest
    {
        /// <summary>
        /// A value indicating whether the service should be enabled.
        /// </summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// Names one attempt, however often it is sent, so that a service is set up once although an
        /// answer was lost. Left out for a service that needs none.
        /// </summary>
        public Guid? OperationId { get; set; }

        /// <summary>
        /// The database Rock runs on, so that an organization's service is not handed to a copy of its
        /// Rock. Left out for a service that does not ask.
        /// </summary>
        public string RockIdentity { get; set; }
    }
}
