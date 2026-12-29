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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Reporting;
using Rock.Reporting.DataFilter;

namespace Rock.Tests.Reporting
{
    /// <summary>
    /// Tests how attribute data filters decide whether a stored field selection
    /// names an attribute the person may view.
    /// </summary>
    [TestClass]
    public class EntityFieldFilterTests
    {
        private static readonly Guid _securedGuid = new Guid( "a4000001-0000-0000-0000-000000000002" );

        private static readonly Guid _openGuid = new Guid( "a4000001-0000-0000-0000-000000000009" );

        #region Helpers

        private static List<EntityField> CreateFields()
        {
            var secured = new EntityField( "Secured", FieldKind.Attribute, typeof( string ), _securedGuid, null )
            {
                LegacyName = "Secured"
            };
            var open = new EntityField( "Topic", FieldKind.Attribute, typeof( string ), _openGuid, null );

            return new List<EntityField> { secured, open };
        }

        private static bool IsViewable( string fieldSelection )
        {
            return EntityFieldFilter.IsFieldSelectionViewable( CreateFields(), fieldSelection, guid => guid != _securedGuid );
        }

        #endregion

        [TestMethod]
        public void IsFieldSelectionViewable_UniqueNameOfDeniedAttribute_ReturnsFalse()
        {
            Assert.IsFalse( IsViewable( $"Attribute_Secured_{_securedGuid:N}" ) );
        }

        [TestMethod]
        public void IsFieldSelectionViewable_LegacyNameOfDeniedAttribute_ReturnsFalse()
        {
            Assert.IsFalse( IsViewable( "Secured" ) );
        }

        [TestMethod]
        public void IsFieldSelectionViewable_NameWithSpacesOfDeniedAttribute_ReturnsFalse()
        {
            Assert.IsFalse( IsViewable( "Secu red" ) );
        }

        [TestMethod]
        public void IsFieldSelectionViewable_ViewableAttribute_ReturnsTrue()
        {
            Assert.IsTrue( IsViewable( $"Attribute_Topic_{_openGuid:N}" ) );
        }

        [TestMethod]
        public void IsFieldSelectionViewable_UnknownField_ReturnsTrue()
        {
            Assert.IsTrue( IsViewable( "Attribute_Missing_00000000000000000000000000000000" ) );
        }

        [TestMethod]
        public void IsFieldSelectionViewable_EmptySelection_ReturnsTrue()
        {
            Assert.IsTrue( IsViewable( "" ) );
        }
    }
}
