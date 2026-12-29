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
using System;
using System.Linq;
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Model;

namespace Rock.Tests.Rest
{
    /// <summary>
    /// Tests the v1 REST controllers for data views and reports, which must not
    /// accept a category of another entity type when a record is added or
    /// moved, and must not add or change any action method, since the stored
    /// REST security rules are keyed by the action method signature. Also tests
    /// the v1 REST controller for categories, which must not accept a parent
    /// category of another entity type when a category is added or moved.
    /// </summary>
    /// <remarks>
    /// The controllers are read by reflection because they derive from a Web
    /// API type that this project does not reference directly.
    /// </remarks>
    [TestClass]
    public class ReportingCategoryTypeTests
    {
        private static readonly Assembly _restAssembly = Assembly.Load( "Rock.Rest" );

        #region Helpers

        private static Type GetControllerType( string controllerName )
        {
            return _restAssembly.GetType( "Rock.Rest.Controllers." + controllerName, true );
        }

        private static bool IsCategoryCheckRequired( string controllerName, int? storedCategoryId, int? categoryId )
        {
            return InvokeCheckRequired( controllerName, "IsCategoryCheckRequired", storedCategoryId, categoryId );
        }

        private static bool IsParentCategoryCheckRequired( int? storedParentCategoryId, int? parentCategoryId )
        {
            return InvokeCheckRequired( "CategoriesController", "IsParentCategoryCheckRequired", storedParentCategoryId, parentCategoryId );
        }

        private static bool InvokeCheckRequired( string controllerName, string methodName, int? storedId, int? id )
        {
            var method = GetControllerType( controllerName ).GetMethod( methodName, BindingFlags.NonPublic | BindingFlags.Static );

            Assert.IsNotNull( method, $"{controllerName}.{methodName} was not found." );

            return ( bool ) method.Invoke( null, new object[] { storedId, id } );
        }

        private static void AssertDeclaresProtectedOverride( string controllerName, string methodName, Type parameterType )
        {
            var method = GetControllerType( controllerName ).GetMethod(
                methodName,
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null,
                new[] { parameterType },
                null );

            Assert.IsNotNull( method, $"{controllerName} does not override {methodName}( {parameterType.Name} )." );
            Assert.IsTrue( method.IsFamily, $"{controllerName}.{methodName} must be protected." );
            Assert.AreNotEqual( method.DeclaringType, method.GetBaseDefinition().DeclaringType, $"{controllerName}.{methodName} must override the base method." );
        }

        private static void AssertDeclaresNoPublicActions( string controllerName )
        {
            var publicActionNames = GetControllerType( controllerName )
                .GetMethods( BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly )
                .Where( m => !m.IsSpecialName )
                .Select( m => m.Name )
                .ToArray();

            Assert.AreEqual( 0, publicActionNames.Length, $"{controllerName} must not declare public methods: {string.Join( ", ", publicActionNames )}." );
        }

        #endregion

        #region Category Check

        [TestMethod]
        [DataRow( "DataViewsController" )]
        [DataRow( "ReportsController" )]
        public void IsCategoryCheckRequired_NewRecordWithCategory_IsTrue( string controllerName )
        {
            Assert.IsTrue( IsCategoryCheckRequired( controllerName, null, 233 ) );
        }

        [TestMethod]
        [DataRow( "DataViewsController" )]
        [DataRow( "ReportsController" )]
        public void IsCategoryCheckRequired_NewRecordWithoutCategory_IsFalse( string controllerName )
        {
            Assert.IsFalse( IsCategoryCheckRequired( controllerName, null, null ) );
        }

        [TestMethod]
        [DataRow( "DataViewsController" )]
        [DataRow( "ReportsController" )]
        public void IsCategoryCheckRequired_CategoryChanged_IsTrue( string controllerName )
        {
            Assert.IsTrue( IsCategoryCheckRequired( controllerName, 131, 233 ) );
        }

        [TestMethod]
        [DataRow( "DataViewsController" )]
        [DataRow( "ReportsController" )]
        public void IsCategoryCheckRequired_CategoryUnchanged_IsFalse( string controllerName )
        {
            Assert.IsFalse( IsCategoryCheckRequired( controllerName, 131, 131 ) );
        }

        [TestMethod]
        [DataRow( "DataViewsController" )]
        [DataRow( "ReportsController" )]
        public void IsCategoryCheckRequired_CategoryCleared_IsFalse( string controllerName )
        {
            Assert.IsFalse( IsCategoryCheckRequired( controllerName, 131, null ) );
        }

        #endregion

        #region Parent Category Check

        [TestMethod]
        public void IsParentCategoryCheckRequired_NewCategoryWithParent_IsTrue()
        {
            Assert.IsTrue( IsParentCategoryCheckRequired( null, 233 ) );
        }

        [TestMethod]
        public void IsParentCategoryCheckRequired_NewCategoryWithoutParent_IsFalse()
        {
            Assert.IsFalse( IsParentCategoryCheckRequired( null, null ) );
        }

        [TestMethod]
        public void IsParentCategoryCheckRequired_ParentChanged_IsTrue()
        {
            Assert.IsTrue( IsParentCategoryCheckRequired( 131, 233 ) );
        }

        [TestMethod]
        public void IsParentCategoryCheckRequired_ParentUnchanged_IsFalse()
        {
            Assert.IsFalse( IsParentCategoryCheckRequired( 131, 131 ) );
        }

        [TestMethod]
        public void IsParentCategoryCheckRequired_ParentCleared_IsFalse()
        {
            Assert.IsFalse( IsParentCategoryCheckRequired( 131, null ) );
        }

        #endregion

        #region Overrides

        [TestMethod]
        public void DataViewsController_OverridesCheckCanEdit()
        {
            AssertDeclaresProtectedOverride( "DataViewsController", "CheckCanEdit", typeof( DataView ) );
        }

        [TestMethod]
        public void DataViewsController_OverridesCheckCanEditAfterUpdate()
        {
            AssertDeclaresProtectedOverride( "DataViewsController", "CheckCanEditAfterUpdate", typeof( DataView ) );
        }

        [TestMethod]
        public void ReportsController_OverridesCheckCanEdit()
        {
            AssertDeclaresProtectedOverride( "ReportsController", "CheckCanEdit", typeof( Report ) );
        }

        [TestMethod]
        public void ReportsController_OverridesCheckCanEditAfterUpdate()
        {
            AssertDeclaresProtectedOverride( "ReportsController", "CheckCanEditAfterUpdate", typeof( Report ) );
        }

        [TestMethod]
        public void CategoriesController_OverridesCheckCanEdit()
        {
            AssertDeclaresProtectedOverride( "CategoriesController", "CheckCanEdit", typeof( Category ) );
        }

        [TestMethod]
        public void CategoriesController_OverridesCheckCanEditAfterUpdate()
        {
            AssertDeclaresProtectedOverride( "CategoriesController", "CheckCanEditAfterUpdate", typeof( Category ) );
        }

        [TestMethod]
        [DataRow( "DataViewsController" )]
        [DataRow( "ReportsController" )]
        public void Controller_DeclaresNoPublicActions( string controllerName )
        {
            AssertDeclaresNoPublicActions( controllerName );
        }

        #endregion
    }
}
#endif
