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
#if NETFRAMEWORK
using System.Web.UI;
#endif

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Field;
using Rock.Field.Types;

namespace Rock.Tests.Field
{
    /// <summary>
    /// Tests for the <see cref="FieldType"/> base formatting members and the
    /// obsolete overloads that take a <see cref="Control"/>.
    /// </summary>
    [TestClass]
    public class FieldTypeTests
    {
        #region Base FormatValue

        [TestMethod]
        public void FormatValue_WithNullConfiguration_ReturnsValue()
        {
            var fieldType = new PlainFieldType();

            Assert.AreEqual( "abc", fieldType.FormatValue( "abc", null, false ) );
        }

        [TestMethod]
        public void FormatValue_Condensed_TruncatesValue()
        {
            var fieldType = new PlainFieldType();
            var value = new string( 'a', 150 );

            var formattedValue = fieldType.FormatValue( value, new Dictionary<string, string>(), true );

            Assert.AreEqual( value.Truncate( 100 ), formattedValue );
        }

        #endregion

        #region Obsolete Control Overloads

#if NETFRAMEWORK
#pragma warning disable CS0618 // Type or member is obsolete

        [TestMethod]
        public void ObsoleteFormatValue_ForwardsToNewOverload()
        {
            var fieldType = new UrlLinkFieldType();
            var url = "https://x.example/?a=1&b=2";

            Assert.AreEqual( fieldType.FormatValue( url, new Dictionary<string, string>(), false ), fieldType.FormatValue( ( Control ) null, url, new Dictionary<string, ConfigurationValue>(), false ) );
            Assert.AreEqual( fieldType.FormatValueAsHtml( url, new Dictionary<string, string>(), true ), fieldType.FormatValueAsHtml( ( Control ) null, url, new Dictionary<string, ConfigurationValue>(), true ) );
            Assert.AreEqual( fieldType.FormatValueAsHtml( null, null, url, new Dictionary<string, string>(), true ), fieldType.FormatValueAsHtml( ( Control ) null, null, null, url, new Dictionary<string, ConfigurationValue>(), true ) );
        }

        [TestMethod]
        public void ObsoleteMembers_WithLegacyOverride_UseLegacyFormatValue()
        {
            var fieldType = new LegacyPluginFieldType();
            var configurationValues = new Dictionary<string, ConfigurationValue>();

            Assert.AreEqual( "legacy:x", fieldType.FormatValue( ( Control ) null, "x", configurationValues, false ) );
            Assert.AreEqual( "legacy:x", fieldType.FormatValue( ( Control ) null, 1, 2, "x", configurationValues, false ) );
            Assert.AreEqual( "legacy:x", fieldType.FormatValueAsHtml( ( Control ) null, "x", configurationValues, false ) );
            Assert.AreEqual( "legacy:x", fieldType.FormatValueAsHtml( ( Control ) null, 1, 2, "x", configurationValues, false ) );
            Assert.AreEqual( "legacy:x", fieldType.SortValue( ( Control ) null, "x", configurationValues ) );
        }

        [TestMethod]
        public void NewOverloads_WithLegacyOverride_UseLegacyFormatValue()
        {
            var fieldType = new LegacyPluginFieldType();

            Assert.AreEqual( "legacy:x", fieldType.FormatValue( "x", new Dictionary<string, string>(), false ) );
            Assert.AreEqual( "legacy:x", fieldType.FormatValue( 1, 2, "x", new Dictionary<string, string>(), false ) );
            Assert.AreEqual( "legacy:x", fieldType.FormatValueAsHtml( "x", new Dictionary<string, string>(), false ) );
            Assert.AreEqual( "legacy:x", fieldType.FormatValueAsHtml( 1, 2, "x", null, false ) );
            Assert.AreEqual( "legacy:x", fieldType.SortValue( "x", new Dictionary<string, string>() ) );
        }

        [TestMethod]
        public void LegacyOverrideCallingBaseWithNullConfiguration_ReturnsValueWithoutLooping()
        {
            var fieldType = new LegacyPluginCallingBaseFieldType();

            Assert.AreEqual( "x!", fieldType.FormatValue( ( Control ) null, "x", null, false ) );
            Assert.AreEqual( "x!", fieldType.FormatValueAsHtml( ( Control ) null, "x", null, false ) );
            Assert.AreEqual( "x!", fieldType.FormatValue( "x", null, false ) );
            Assert.AreEqual( "x!", fieldType.FormatValueAsHtml( "x", new Dictionary<string, string>(), false ) );
        }

        [TestMethod]
        public void LegacySortValueOverride_IsUsedByNewOverloadWithoutLooping()
        {
            var fieldType = new LegacyPluginSortFieldType();

            Assert.AreEqual( "sort:x", fieldType.SortValue( "x", new Dictionary<string, string>() ) );
            Assert.AreEqual( "sort:x", fieldType.SortValue( ( Control ) null, "x", new Dictionary<string, ConfigurationValue>() ) );
        }

        [TestMethod]
        public void LegacyOverride_FormattingAnotherLegacyFieldType_UsesThatTypesOverride()
        {
            var fieldType = new LegacyPluginNestingFieldType();

            Assert.AreEqual( "outer(legacy:x)", fieldType.FormatValue( "x", new Dictionary<string, string>(), false ) );
        }

        [TestMethod]
        public void ObsoleteValueAsFieldType_ForwardsToNewOverload()
        {
            var fieldType = new BooleanFieldType();

            Assert.IsTrue( ( bool ) fieldType.ValueAsFieldType( ( Control ) null, "True", new Dictionary<string, ConfigurationValue>() ) );
        }

#pragma warning restore CS0618 // Type or member is obsolete
#endif

        #endregion

        #region ValueAsFieldType

        [TestMethod]
        public void ValueAsFieldType_Boolean_ReturnsBool()
        {
            var value = new BooleanFieldType().ValueAsFieldType( "True", new Dictionary<string, ConfigurationValue>() );

            Assert.IsTrue( ( bool ) value );
        }

        [TestMethod]
        public void ValueAsFieldType_Date_ReturnsDateTime()
        {
            var value = new DateFieldType().ValueAsFieldType( "2026-12-08", new Dictionary<string, ConfigurationValue>() );

            Assert.AreEqual( new DateTime( 2026, 12, 8 ), value );
        }

        [TestMethod]
        public void ValueAsFieldType_Integer_ReturnsDecimal()
        {
            var value = new IntegerFieldType().ValueAsFieldType( "5", new Dictionary<string, ConfigurationValue>() );

            Assert.AreEqual( 5m, value );
        }

        [TestMethod]
        public void ValueAsFieldType_Categories_ReturnsString()
        {
            var value = new CategoriesFieldType().ValueAsFieldType( "a,b", new Dictionary<string, ConfigurationValue>() );

            Assert.AreEqual( "a,b", value );
        }

        #endregion

        #region Support Classes

        /// <summary>
        /// A field type that overrides nothing, so it shows the base behavior.
        /// </summary>
        private class PlainFieldType : FieldType
        {
        }

#if NETFRAMEWORK
        /// <summary>
        /// Mimics a legacy plugin field type that only overrides the
        /// obsolete FormatValue that takes a Control.
        /// </summary>
        private class LegacyPluginFieldType : FieldType
        {
#pragma warning disable CS0672 // Member overrides obsolete member
            public override string FormatValue( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed )
#pragma warning restore CS0672 // Member overrides obsolete member
            {
                return "legacy:" + value;
            }
        }

        /// <summary>
        /// Mimics a legacy plugin field type (such as Survey System) that
        /// calls the base method with null configuration values.
        /// </summary>
        private class LegacyPluginCallingBaseFieldType : FieldType
        {
#pragma warning disable CS0672 // Member overrides obsolete member
            public override string FormatValue( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed )
#pragma warning restore CS0672 // Member overrides obsolete member
            {
#pragma warning disable CS0618 // Type or member is obsolete
                return base.FormatValue( parentControl, value, null, condensed ) + "!";
#pragma warning restore CS0618 // Type or member is obsolete
            }
        }

        /// <summary>
        /// Mimics a legacy plugin field type (such as Steps To Care's Note
        /// Template) that overrides SortValue and calls the base method.
        /// </summary>
        private class LegacyPluginSortFieldType : FieldType
        {
#pragma warning disable CS0672 // Member overrides obsolete member
            public override object SortValue( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues )
#pragma warning restore CS0672 // Member overrides obsolete member
            {
#pragma warning disable CS0618 // Type or member is obsolete
                return "sort:" + base.SortValue( parentControl, value, configurationValues );
#pragma warning restore CS0618 // Type or member is obsolete
            }
        }

        /// <summary>
        /// A legacy plugin field type whose override formats a value with a
        /// different legacy field type, to check the loop guard is per type.
        /// </summary>
        private class LegacyPluginNestingFieldType : FieldType
        {
#pragma warning disable CS0672 // Member overrides obsolete member
            public override string FormatValue( Control parentControl, string value, Dictionary<string, ConfigurationValue> configurationValues, bool condensed )
#pragma warning restore CS0672 // Member overrides obsolete member
            {
                return "outer(" + new LegacyPluginFieldType().FormatValue( value, new Dictionary<string, string>(), condensed ) + ")";
            }
        }
#endif

        #endregion
    }
}
