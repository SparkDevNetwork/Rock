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
    /// Tests the v1 REST controller for registration templates, which must not
    /// accept a category of another entity type when a registration template
    /// is added or moved, and must not add or change any action method, since
    /// the stored REST security rules are keyed by the action method signature.
    /// </summary>
    /// <remarks>
    /// The controller is read by reflection because it derives from a Web API
    /// type that this project does not reference directly.
    /// </remarks>
    [TestClass]
    public class RegistrationTemplateCategoryTypeTests
    {
        private const string ControllerName = "RegistrationTemplatesController";

        private static readonly Assembly _restAssembly = Assembly.Load( "Rock.Rest" );

        #region Helpers

        private static Type GetControllerType()
        {
            return _restAssembly.GetType( "Rock.Rest.Controllers." + ControllerName, true );
        }

        private static bool IsCategoryCheckRequired( int? storedCategoryId, int? categoryId )
        {
            var method = GetControllerType().GetMethod( "IsCategoryCheckRequired", BindingFlags.NonPublic | BindingFlags.Static );

            Assert.IsNotNull( method, $"{ControllerName}.IsCategoryCheckRequired was not found." );

            return ( bool ) method.Invoke( null, new object[] { storedCategoryId, categoryId } );
        }

        private static void AssertDeclaresProtectedOverride( string methodName )
        {
            var method = GetControllerType().GetMethod(
                methodName,
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                null,
                new[] { typeof( RegistrationTemplate ) },
                null );

            Assert.IsNotNull( method, $"{ControllerName} does not override {methodName}( RegistrationTemplate )." );
            Assert.IsTrue( method.IsFamily, $"{ControllerName}.{methodName} must be protected." );
            Assert.AreNotEqual( method.DeclaringType, method.GetBaseDefinition().DeclaringType, $"{ControllerName}.{methodName} must override the base method." );
        }

        #endregion

        #region Category Check

        [TestMethod]
        public void IsCategoryCheckRequired_NewTemplateWithCategory_IsTrue()
        {
            Assert.IsTrue( IsCategoryCheckRequired( null, 173 ) );
        }

        [TestMethod]
        public void IsCategoryCheckRequired_NewTemplateWithoutCategory_IsFalse()
        {
            Assert.IsFalse( IsCategoryCheckRequired( null, null ) );
        }

        [TestMethod]
        public void IsCategoryCheckRequired_CategoryChanged_IsTrue()
        {
            Assert.IsTrue( IsCategoryCheckRequired( 173, 174 ) );
        }

        [TestMethod]
        public void IsCategoryCheckRequired_CategoryUnchanged_IsFalse()
        {
            Assert.IsFalse( IsCategoryCheckRequired( 233, 233 ) );
        }

        [TestMethod]
        public void IsCategoryCheckRequired_CategoryCleared_IsFalse()
        {
            Assert.IsFalse( IsCategoryCheckRequired( 173, null ) );
        }

        #endregion

        #region Overrides

        [TestMethod]
        public void RegistrationTemplatesController_OverridesCheckCanEdit()
        {
            AssertDeclaresProtectedOverride( "CheckCanEdit" );
        }

        [TestMethod]
        public void RegistrationTemplatesController_OverridesCheckCanEditAfterUpdate()
        {
            AssertDeclaresProtectedOverride( "CheckCanEditAfterUpdate" );
        }

        [TestMethod]
        public void RegistrationTemplatesController_DeclaresNoPublicActions()
        {
            var publicActionNames = GetControllerType()
                .GetMethods( BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly )
                .Where( m => !m.IsSpecialName )
                .Select( m => m.Name )
                .ToArray();

            Assert.AreEqual( 0, publicActionNames.Length, $"{ControllerName} must not declare public methods: {string.Join( ", ", publicActionNames )}." );
        }

        #endregion
    }
}
#endif
