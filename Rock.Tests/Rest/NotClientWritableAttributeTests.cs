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
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json;

using Rock.Data;
using Rock.Model;
using Rock.Rest.Utility;

namespace Rock.Tests.Rest
{
    /// <summary>
    /// Tests the marker that keeps REST clients from setting properties that
    /// only Rock may set, such as where a BinaryFile is stored.
    /// </summary>
    [TestClass]
    public class NotClientWritableAttributeTests
    {
        [TestMethod]
        public void GetPropertyNames_BinaryFile_ReturnsOnlyTheStorageProperties()
        {
            var names = NotClientWritableAttribute.GetPropertyNames( typeof( BinaryFile ) );

            CollectionAssert.AreEquivalent(
                new[] { nameof( BinaryFile.Path ), nameof( BinaryFile.StorageEntityTypeId ), nameof( BinaryFile.StorageEntitySettings ) },
                names.ToArray() );
        }

        [TestMethod]
        public void GetPropertyNames_Registration_ReturnsOnlyThePaymentPlan()
        {
            var names = NotClientWritableAttribute.GetPropertyNames( typeof( Registration ) );

            CollectionAssert.AreEquivalent(
                new[] { nameof( Registration.PaymentPlanFinancialScheduledTransactionId ) },
                names.ToArray() );
        }

        [TestMethod]
        public void GetPropertyNames_ModelWithoutAttribute_ReturnsEmpty()
        {
            Assert.IsEmpty( NotClientWritableAttribute.GetPropertyNames( typeof( DefinedValue ) ) );
            Assert.IsEmpty( NotClientWritableAttribute.GetPropertyNames( typeof( BinaryFileType ) ) );
        }

        [TestMethod]
        public void ClearAndRestore_ModelWithoutAttribute_DoNotTouchTheContext()
        {
            // A null context would throw if the helpers asked it for the
            // entry, so this proves models without the attribute are skipped
            // before EF runs change detection.
            var definedValue = new DefinedValue();

            NotClientWritableAttribute.ClearValues( null, definedValue, typeof( DefinedValue ) );
            NotClientWritableAttribute.RestoreOriginalValues( null, definedValue, typeof( DefinedValue ) );
        }

        [TestMethod]
        public void GetPropertyNames_SameType_ReturnsCachedResult()
        {
            var first = NotClientWritableAttribute.GetPropertyNames( typeof( BinaryFile ) );
            var second = NotClientWritableAttribute.GetPropertyNames( typeof( BinaryFile ) );

            Assert.AreSame( first, second );
        }

        [TestMethod]
        public void MarkedProperties_ThatAreNotRequired_AreAllNullable()
        {
            // ClearValues sets a marked property to its default value. A save hook
            // fills in the required ones, but any other must be able to hold null
            // or creating a record would store a meaningless zero.
            Type[] types;
            try
            {
                types = typeof( BinaryFile ).Assembly.GetTypes();
            }
            catch ( ReflectionTypeLoadException ex )
            {
                types = ex.Types.Where( t => t != null ).ToArray();
            }

            var markedProperties = types
                .SelectMany( t => t.GetProperties( BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly ) )
                .Where( p => p.IsDefined( typeof( NotClientWritableAttribute ), true ) )
                .Where( p => p.GetCustomAttribute<DataMemberAttribute>()?.IsRequired != true )
                .ToList();

            Assert.HasCount( 4, markedProperties );

            foreach ( var property in markedProperties )
            {
                var type = property.PropertyType;
                var isNullable = !type.IsValueType || Nullable.GetUnderlyingType( type ) != null;

                Assert.IsTrue( isNullable, $"{property.DeclaringType.FullName}.{property.Name} must be nullable to carry NotClientWritable." );
            }
        }

        [TestMethod]
        public void GetDefaultValue_ReturnsZeroOnlyForNonNullableValueTypes()
        {
            Assert.AreEqual( 0, NotClientWritableAttribute.GetDefaultValue( typeof( int ) ) );
            Assert.IsNull( NotClientWritableAttribute.GetDefaultValue( typeof( int? ) ) );
            Assert.IsNull( NotClientWritableAttribute.GetDefaultValue( typeof( string ) ) );
        }

#if REVIEW_NETFRAMEWORK
        // The v2 formatter is only used on .NET Framework so far.
        [TestMethod]
        [DataRow( typeof( PhoneNumber ), "{ \"isSystem\": false, \"personId\": 1, \"number\": \"6235550100\", \"isMessagingEnabled\": false }" )]
        [DataRow( typeof( RegistrationRegistrant ), "{ \"registrationId\": 1 }" )]
        [DataRow( typeof( GroupMember ), "{ \"isSystem\": false, \"groupId\": 1, \"personId\": 1, \"groupRoleId\": 1, \"groupMemberStatus\": 1 }" )]
        [DataRow( typeof( ConnectionRequest ), "{ \"connectionOpportunityId\": 1, \"personAliasId\": 1, \"connectionStatusId\": 1, \"connectionState\": 0 }" )]
        [DataRow( typeof( AttributeMatrixItem ), "{ \"attributeMatrixId\": 1, \"order\": 0 }" )]
        [DataRow( typeof( GroupMemberAssignment ), "{ \"groupMemberId\": 1 }" )]
        public void V2Formatter_DoesNotRequireMarkedProperties( Type modelType, string json )
        {
            Assert.IsNotNull( JsonConvert.DeserializeObject( json, modelType, GetV2SerializerSettings() ) );
        }

        [TestMethod]
        public void V2Formatter_StillRequiresOtherProperties()
        {
            var exception = Assert.ThrowsExactly<JsonSerializationException>( () =>
                JsonConvert.DeserializeObject( "{}", typeof( AttributeMatrixItem ), GetV2SerializerSettings() ) );

            StringAssert.Contains( exception.Message, "attributeMatrixId" );
        }

        /// <summary>
        /// Gets the settings the v2 API uses to read a body, set to throw
        /// instead of leaving the error for the model state.
        /// </summary>
        /// <returns>The serializer settings.</returns>
        private static JsonSerializerSettings GetV2SerializerSettings()
        {
            return ApiPickerJsonMediaTypeFormatter.CreateV2Formatter().SerializerSettings;
        }
#endif

        [TestMethod]
        public void RequiredMarkedProperties_AreOnlyTheOnesFilledInByRock()
        {
            // Marking a property changes the v1 and v2 REST API, so adding one
            // must be deliberate. A required one also needs a save hook (or a
            // getter) that fills it in, because creating a record clears it.
            Type[] types;
            try
            {
                types = typeof( BinaryFile ).Assembly.GetTypes();
            }
            catch ( ReflectionTypeLoadException ex )
            {
                types = ex.Types.Where( t => t != null ).ToArray();
            }

            var markedProperties = types
                .SelectMany( t => t.GetProperties( BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly ) )
                .Where( p => p.IsDefined( typeof( NotClientWritableAttribute ), true ) )
                .Where( p => p.GetCustomAttribute<DataMemberAttribute>()?.IsRequired == true )
                .Select( p => $"{p.DeclaringType.Name}.{p.Name}" )
                .ToArray();

            CollectionAssert.AreEquivalent(
                new[]
                {
                    "AttributeMatrixItem.AttributeMatrixTemplateId",
                    "ConnectionRequest.ConnectionTypeId",
                    "GroupMember.GroupTypeId",
                    "GroupMemberAssignment.GroupId",
                    "PhoneNumber.FullNumber",
                    "RegistrationRegistrant.RegistrationTemplateId"
                },
                markedProperties );
        }
    }
}
