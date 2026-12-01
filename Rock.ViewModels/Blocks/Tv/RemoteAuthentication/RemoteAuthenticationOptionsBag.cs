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

namespace Rock.ViewModels.Blocks.Tv.RemoteAuthentication
{
    /// <summary>
    /// The initialization options for the Remote Authentication block.
    /// </summary>
    public class RemoteAuthenticationOptionsBag
    {
        /// <summary>
        /// Gets or sets a warning message shown when the person is not authenticated
        /// or another blocking condition is present.
        /// </summary>
        public string WarningMessage { get; set; }

        /// <summary>
        /// Gets or sets the resolved Lava HTML for the form header.
        /// </summary>
        public string HeaderHtml { get; set; }

        /// <summary>
        /// Gets or sets the resolved Lava HTML for the form footer.
        /// </summary>
        public string FooterHtml { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether authentication already succeeded
        /// during block initialization. Always <c>false</c> because opening the page
        /// never completes a sign-in; kept for compatibility.
        /// </summary>
        public bool IsSuccess { get; set; }

        /// <summary>
        /// Gets or sets the resolved Lava HTML shown after a successful authentication.
        /// </summary>
        public string SuccessHtml { get; set; }

        /// <summary>
        /// Gets or sets an error message shown when the prefilled code from the
        /// AuthCode page parameter is not valid or has expired. When set, the form
        /// remains available so the person can enter another code.
        /// </summary>
        public string ErrorMessage { get; set; }

        /// <summary>
        /// Gets or sets the security code from the AuthCode page parameter,
        /// used to prefill the code entry box.
        /// </summary>
        public string PrefilledCode { get; set; }

        /// <summary>
        /// Gets or sets the name of the application that requested the prefilled
        /// code. Only set when the prefilled code matches a pending sign-in request.
        /// </summary>
        public string RequestingApplicationName { get; set; }

        /// <summary>
        /// Gets or sets the date and time the prefilled code was requested.
        /// </summary>
        public DateTime? RequestedDateTime { get; set; }

        /// <summary>
        /// Gets or sets the confirmation token that must be sent back when the
        /// person submits or confirms a code.
        /// </summary>
        public string ConfirmationToken { get; set; }
    }
}
