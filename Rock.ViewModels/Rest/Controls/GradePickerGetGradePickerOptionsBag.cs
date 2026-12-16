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

namespace Rock.ViewModels.Rest.Controls
{
    /// <summary>
    /// The options that can be passed to the GetGrades API action of
    /// the GradePicker control.
    /// </summary>
    public class GradePickerGetGradesOptionsBag
    {
        /// <summary>
        /// Type of the container the components are within
        /// </summary>
        public bool UseAbbreviation { get; set; } = false;

        /// <summary>
        /// Whether to use a GUID instead of a grade offset as the picker value
        /// </summary>
        public bool UseGuidAsValue { get; set; } = false;

        /// <summary>
        /// The values of the grades that are currently selected in the picker.
        /// These grades are included in the results even if they are inactive,
        /// so that an existing selection is not lost.
        /// </summary>
        public List<string> SelectedValues { get; set; }
    }
}
