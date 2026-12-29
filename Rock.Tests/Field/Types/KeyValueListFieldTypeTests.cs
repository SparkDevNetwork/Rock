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
#if NETFRAMEWORK
using System.Collections.Generic;
using System.Web.UI;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Field.Types;
using Rock.Web.UI.Controls;

namespace Rock.Tests.Field.Types
{
    /// <summary>
    /// Unit tests for the <see cref="KeyValueListFieldType"/> field type
    /// that do not require any database access.
    /// </summary>
    [TestClass]
    public class KeyValueListFieldTypeTests
    {
        #region WebForms Configuration

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void ConfigurationValues_AllowLava_RoundTripsThroughControls( bool isLavaAllowed )
        {
            var fieldType = new KeyValueListFieldType();
            var sourceControls = CreateConfigurationControls();
            GetAllowLavaCheckBox( sourceControls ).Checked = isLavaAllowed;

            var configurationValues = fieldType.ConfigurationValues( sourceControls );

            // Start from the opposite state so the test fails if nothing is loaded.
            var targetControls = CreateConfigurationControls();
            GetAllowLavaCheckBox( targetControls ).Checked = !isLavaAllowed;
            fieldType.SetConfigurationValues( targetControls, configurationValues );

            Assert.AreEqual( isLavaAllowed.ToString(), configurationValues["allowlava"].Value );
            Assert.AreEqual( isLavaAllowed, GetAllowLavaCheckBox( targetControls ).Checked );
        }

        [TestMethod]
        public void ConfigurationValues_ContainsEveryConfigurationKey()
        {
            var fieldType = new KeyValueListFieldType();

            var configurationValues = fieldType.ConfigurationValues( null );

            CollectionAssert.AreEquivalent( fieldType.ConfigurationKeys(), configurationValues.Keys );
        }

        #endregion

        #region Support Methods

        /// <summary>
        /// Creates the controls in the same order as
        /// <see cref="KeyValueListFieldType.ConfigurationControls"/>. That method
        /// is not used because it loads the defined types from the database.
        /// </summary>
        /// <returns>The list of configuration controls.</returns>
        private static List<Control> CreateConfigurationControls()
        {
            return new List<Control>
            {
                new RockTextBox(),      // Key Prompt
                new RockTextBox(),      // Label Prompt
                new RockDropDownList(), // Defined Type
                new RockTextBox(),      // Custom Values
                new RockCheckBox(),     // Allow HTML
                new RockCheckBox(),     // Allow Lava
                new RockCheckBox()      // Display Value First
            };
        }

        /// <summary>
        /// Gets the Allow Lava check box from the configuration controls.
        /// </summary>
        /// <param name="controls">The configuration controls.</param>
        /// <returns>The Allow Lava check box.</returns>
        private static RockCheckBox GetAllowLavaCheckBox( List<Control> controls )
        {
            return ( RockCheckBox ) controls[5];
        }

        #endregion
    }
}
#endif
