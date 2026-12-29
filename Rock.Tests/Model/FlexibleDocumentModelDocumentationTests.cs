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
using System.Collections.Generic;
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Model;

namespace Rock.Tests.Model
{
    /// <summary>
    /// Verifies the structured documentation contract stored in
    /// <see cref="FlexibleDocumentModel.Documentation"/>: prose falls back to
    /// null, a valid contract round-trips through the stored text, and each
    /// validation rule names its offender. Link validation needs the entity
    /// type cache and is covered by the integration tests.
    /// </summary>
    [TestClass]
    public class FlexibleDocumentModelDocumentationTests
    {
        #region Parse

        [TestMethod]
        public void Parse_WithProseDocumentation_ReturnsNull()
        {
            var prose = "Each document is one shared CVE issue. ContentJson is a JSON object with cveId (string, required) and severity.";

            Assert.IsNull( FlexibleDocumentModelDocumentation.Parse( prose ) );
        }

        [TestMethod]
        public void Parse_WithEmptyDocumentation_ReturnsNull()
        {
            Assert.IsNull( FlexibleDocumentModelDocumentation.Parse( null ) );
            Assert.IsNull( FlexibleDocumentModelDocumentation.Parse( "   " ) );
        }

        [TestMethod]
        public void Parse_WithMalformedJsonObject_ReturnsNull()
        {
            Assert.IsNull( FlexibleDocumentModelDocumentation.Parse( "{ \"properties\": [ " ) );
        }

        [TestMethod]
        public void ToDocumentationText_RoundTripsThroughParse()
        {
            var original = CreateValidDocumentation();

            var text = original.ToDocumentationText();
            var parsed = FlexibleDocumentModelDocumentation.Parse( text );

            Assert.IsNotNull( parsed );
            Assert.AreEqual( original.Version, parsed.Version );
            Assert.AreEqual( original.Ownership, parsed.Ownership );
            Assert.AreEqual( original.Notes, parsed.Notes );
            CollectionAssert.AreEqual( original.Properties.Select( p => p.Name ).ToList(), parsed.Properties.Select( p => p.Name ).ToList() );
            CollectionAssert.AreEqual( original.Properties.Select( p => p.Type ).ToList(), parsed.Properties.Select( p => p.Type ).ToList() );
            CollectionAssert.AreEqual( original.IndexedColumns.Keys.ToList(), parsed.IndexedColumns.Keys.ToList() );
            Assert.AreEqual( "contactMethod", parsed.IndexedColumns["IndexedText1"].Property );
            Assert.IsTrue( JToken.DeepEquals( original.ExamplePayload, parsed.ExamplePayload ) );
            Assert.AreEqual( 0, parsed.Validate().Count );
        }

        [TestMethod]
        public void ToDocumentationText_UsesCamelCaseAndKeepsColumnNames()
        {
            var text = CreateValidDocumentation().ToDocumentationText();

            StringAssert.Contains( text, "\"properties\"" );
            StringAssert.Contains( text, "\"isRequired\"" );
            StringAssert.Contains( text, "\"examplePayload\"" );
            StringAssert.Contains( text, "\"IndexedText1\"" );
            Assert.IsFalse( text.Contains( "\"Properties\"" ) );
        }

        [TestMethod]
        public void Parse_KeepsDateLikeStringsInExamplePayloadAsStrings()
        {
            var documentation = CreateValidDocumentation();
            documentation.Properties.Add( new FlexibleDocumentPropertyDefinition { Name = "reportedDate", Type = "date", IsRequired = true, Description = "When it was reported." } );
            ( ( JObject ) documentation.ExamplePayload )["reportedDate"] = "2026-09-18";

            var parsed = FlexibleDocumentModelDocumentation.Parse( documentation.ToDocumentationText() );

            Assert.AreEqual( JTokenType.String, parsed.ExamplePayload["reportedDate"].Type );
            Assert.AreEqual( 0, parsed.Validate().Count );
        }

        #endregion Parse

        #region Validate

        [TestMethod]
        public void Validate_WithValidContract_ReturnsNoErrors()
        {
            var errors = CreateValidDocumentation().Validate();

            Assert.AreEqual( 0, errors.Count, string.Join( " | ", errors ) );
        }

        [TestMethod]
        public void Validate_WithArrayExamplePayload_ReportsExample()
        {
            // Document content must be an object, so the example must be too.
            var documentation = CreateValidDocumentation();
            documentation.ExamplePayload = new JArray( documentation.ExamplePayload, documentation.ExamplePayload.DeepClone() );

            AssertSingleErrorContains( documentation, "examplePayload must be a JSON object", "not an array" );
        }

        [TestMethod]
        public void Validate_WithVersionBelowOne_ReportsVersion()
        {
            var documentation = CreateValidDocumentation();
            documentation.Version = 0;

            AssertSingleErrorContains( documentation, "version" );
        }

        [TestMethod]
        public void Validate_WithNoProperties_ReportsProperties()
        {
            var documentation = CreateValidDocumentation();
            documentation.Properties.Clear();

            var errors = documentation.Validate();

            Assert.IsTrue( errors.Any( e => e.StartsWith( "properties is required" ) ), string.Join( " | ", errors ) );
        }

        [TestMethod]
        public void Validate_WithUnknownPropertyType_NamesTheProperty()
        {
            var documentation = CreateValidDocumentation();
            documentation.Properties[0].Type = "text";

            AssertSingleErrorContains( documentation, "property 'contactMethod'", "'text'" );
        }

        [TestMethod]
        public void Validate_WithDuplicatePropertyName_ReportsDuplicate()
        {
            var documentation = CreateValidDocumentation();
            documentation.Properties.Add( new FlexibleDocumentPropertyDefinition { Name = "ContactMethod", Type = "string", Description = "Duplicate by case." } );

            AssertSingleErrorContains( documentation, "property 'ContactMethod'", "more than once" );
        }

        [TestMethod]
        public void Validate_WithInvalidPropertyName_ReportsName()
        {
            var documentation = CreateValidDocumentation();
            documentation.Properties.Add( new FlexibleDocumentPropertyDefinition { Name = "contact-method", Type = "string", Description = "Hyphenated." } );

            AssertSingleErrorContains( documentation, "property 'contact-method'", "letter followed by" );
        }

        [TestMethod]
        public void Validate_WithAllowedValuesOnNonStringProperty_ReportsProperty()
        {
            var documentation = CreateValidDocumentation();
            var attempt = documentation.Properties.First( p => p.Name == "attempt" );
            attempt.AllowedValues = new List<string> { "1", "2" };

            AssertSingleErrorContains( documentation, "property 'attempt'", "allowedValues" );
        }

        [TestMethod]
        public void Validate_WithMissingPropertyDescription_ReportsProperty()
        {
            var documentation = CreateValidDocumentation();
            documentation.Properties[0].Description = " ";

            AssertSingleErrorContains( documentation, "property 'contactMethod'", "description" );
        }

        [TestMethod]
        public void Validate_WithUnknownIndexedColumn_ReportsKey()
        {
            var documentation = CreateValidDocumentation();
            documentation.IndexedColumns["IndexedText3"] = new FlexibleDocumentIndexedColumnDefinition { Meaning = "Nope." };

            AssertSingleErrorContains( documentation, "'IndexedText3'" );
        }

        [TestMethod]
        public void Validate_WithIndexedColumnNamingUndeclaredProperty_ReportsColumnAndProperty()
        {
            var documentation = CreateValidDocumentation();
            documentation.IndexedColumns["IndexedText2"] = new FlexibleDocumentIndexedColumnDefinition { Property = "outcome", Meaning = "Outcome." };

            AssertSingleErrorContains( documentation, "indexedColumns.IndexedText2", "'outcome'" );
        }

        [TestMethod]
        public void Validate_WithIndexedColumnMissingMeaning_ReportsColumn()
        {
            var documentation = CreateValidDocumentation();
            documentation.IndexedColumns["IndexedText1"].Meaning = null;

            AssertSingleErrorContains( documentation, "indexedColumns.IndexedText1", "meaning" );
        }

        [TestMethod]
        public void Validate_WithDerivedIndexedColumn_AllowsMissingProperty()
        {
            var documentation = CreateValidDocumentation();
            documentation.IndexedColumns["IndexedDate1"] = new FlexibleDocumentIndexedColumnDefinition { Meaning = "When the contact happened, set by the endpoint." };

            Assert.AreEqual( 0, documentation.Validate().Count );
        }

        [TestMethod]
        public void Validate_WithMissingOwnership_ReportsOwnership()
        {
            var documentation = CreateValidDocumentation();
            documentation.Ownership = null;

            AssertSingleErrorContains( documentation, "ownership is required" );
        }

        [TestMethod]
        public void Validate_WithOwnershipClaimingPrivacy_ReportsClaim()
        {
            var documentation = CreateValidDocumentation();
            documentation.Ownership = "Documents are Private to the leader who wrote them.";

            AssertSingleErrorContains( documentation, "ownership says 'private'" );
        }

        [TestMethod]
        public void Validate_WithMissingExamplePayload_ReportsExample()
        {
            var documentation = CreateValidDocumentation();
            documentation.ExamplePayload = null;

            AssertSingleErrorContains( documentation, "examplePayload is required" );
        }

        [TestMethod]
        public void Validate_WithScalarExamplePayload_ReportsExample()
        {
            var documentation = CreateValidDocumentation();
            documentation.ExamplePayload = new JValue( "just text" );

            AssertSingleErrorContains( documentation, "examplePayload must be a JSON object" );
        }

        [TestMethod]
        public void Validate_WithExampleMissingRequiredProperty_NamesProperty()
        {
            var documentation = CreateValidDocumentation();
            ( ( JObject ) documentation.ExamplePayload ).Remove( "contactMethod" );

            AssertSingleErrorContains( documentation, "examplePayload is missing the required property 'contactMethod'" );
        }

        [TestMethod]
        public void Validate_WithExampleOmittingOptionalProperty_ReturnsNoErrors()
        {
            var documentation = CreateValidDocumentation();
            ( ( JObject ) documentation.ExamplePayload ).Remove( "concerns" );

            Assert.AreEqual( 0, documentation.Validate().Count );
        }

        [TestMethod]
        public void Validate_WithExampleCarryingUndeclaredProperty_NamesProperty()
        {
            var documentation = CreateValidDocumentation();
            ( ( JObject ) documentation.ExamplePayload )["extra"] = 1;

            AssertSingleErrorContains( documentation, "examplePayload.extra is not declared" );
        }

        [TestMethod]
        public void Validate_WithExampleValueOfWrongType_NamesPropertyAndType()
        {
            var documentation = CreateValidDocumentation();
            ( ( JObject ) documentation.ExamplePayload )["attempt"] = "first";

            AssertSingleErrorContains( documentation, "examplePayload.attempt is not a integer" );
        }

        [TestMethod]
        public void Validate_WithExampleValueOutsideAllowedValues_NamesPropertyAndValues()
        {
            var documentation = CreateValidDocumentation();
            ( ( JObject ) documentation.ExamplePayload )["contactMethod"] = "Carrier Pigeon";

            AssertSingleErrorContains( documentation, "examplePayload.contactMethod is not a string from Phone, Text, Email, InPerson" );
        }

        [TestMethod]
        public void Validate_WithExampleArrayItemOfWrongType_NamesProperty()
        {
            var documentation = CreateValidDocumentation();
            ( ( JObject ) documentation.ExamplePayload )["concerns"] = new JArray( "Travel", 3 );

            AssertSingleErrorContains( documentation, "examplePayload.concerns is not a string[]" );
        }

        [TestMethod]
        public void Validate_WithSeveralViolations_ReportsAllOfThem()
        {
            var documentation = CreateValidDocumentation();
            documentation.Version = 0;
            documentation.Ownership = null;
            documentation.IndexedColumns["IndexedInteger2"] = new FlexibleDocumentIndexedColumnDefinition { Meaning = "Nope." };
            ( ( JObject ) documentation.ExamplePayload )["extra"] = true;

            var errors = documentation.Validate();

            Assert.AreEqual( 4, errors.Count, string.Join( " | ", errors ) );
        }

        [TestMethod]
        public void Validate_WithPropertyNamedModelVersionKey_ReportsName()
        {
            var documentation = CreateValidDocumentation();
            documentation.Properties.Add( new FlexibleDocumentPropertyDefinition { Name = "_modelVersion", Type = "integer", Description = "Collides with the version stamp." } );

            AssertSingleErrorContains( documentation, "property '_modelVersion'", "letter followed by" );
        }

        [TestMethod]
        public void Validate_WithExampleShowingModelVersionKey_ReturnsNoErrors()
        {
            var documentation = CreateValidDocumentation();
            ( ( JObject ) documentation.ExamplePayload )["_modelVersion"] = 1;

            Assert.AreEqual( 0, documentation.Validate().Count );
        }

        #endregion Validate

        #region Content Model Version

        [TestMethod]
        public void ModelVersionContentKey_IsUnderscoreModelVersion()
        {
            // The key is a contract with endpoints and the Coding Guide, so a
            // rename must be deliberate.
            Assert.AreEqual( "_modelVersion", FlexibleDocumentModelDocumentation.ModelVersionContentKey );
        }

        [TestMethod]
        public void SetContentModelVersion_WithObject_AddsVersion()
        {
            var stamped = FlexibleDocumentModelDocumentation.SetContentModelVersion( "{\"status\":\"open\"}", 3 );

            Assert.AreEqual( "{\"status\":\"open\",\"_modelVersion\":3}", stamped );
        }

        [TestMethod]
        public void SetContentModelVersion_WithCallerSuppliedVersion_OverwritesIt()
        {
            var stamped = FlexibleDocumentModelDocumentation.SetContentModelVersion( "{\"_modelVersion\":99,\"status\":\"open\"}", 2 );

            Assert.AreEqual( 2, ( int ) JObject.Parse( stamped )["_modelVersion"] );
        }

        [TestMethod]
        public void SetContentModelVersion_KeepsDateStringsAndDecimalScale()
        {
            var stamped = FlexibleDocumentModelDocumentation.SetContentModelVersion( "{\"when\":\"2026-12-14T09:30:00\",\"amount\":10.50}", 1 );

            Assert.AreEqual( "{\"when\":\"2026-12-14T09:30:00\",\"amount\":10.50,\"_modelVersion\":1}", stamped );
        }

        [TestMethod]
        public void SetContentModelVersion_WithArray_ReturnsArrayUnchanged()
        {
            var json = "[{\"status\":\"open\"}]";

            Assert.AreEqual( json, FlexibleDocumentModelDocumentation.SetContentModelVersion( json, 2 ) );
        }

        [TestMethod]
        public void SetContentModelVersion_WithEmptyContent_ReturnsItUnchanged()
        {
            Assert.IsNull( FlexibleDocumentModelDocumentation.SetContentModelVersion( null, 2 ) );
            Assert.AreEqual( string.Empty, FlexibleDocumentModelDocumentation.SetContentModelVersion( string.Empty, 2 ) );
        }

        #endregion Content Model Version

        #region Support Methods

        /// <summary>
        /// Builds a contract that passes every rule, modeled on the volunteer
        /// follow-up example in the spec. Tests break one rule at a time.
        /// </summary>
        private static FlexibleDocumentModelDocumentation CreateValidDocumentation()
        {
            return new FlexibleDocumentModelDocumentation
            {
                Version = 1,
                Properties = new List<FlexibleDocumentPropertyDefinition>
                {
                    new FlexibleDocumentPropertyDefinition { Name = "contactMethod", Type = "string", IsRequired = true, Description = "How the contact was made.", AllowedValues = new List<string> { "Phone", "Text", "Email", "InPerson" } },
                    new FlexibleDocumentPropertyDefinition { Name = "summary", Type = "string", IsRequired = true, Description = "What was discussed." },
                    new FlexibleDocumentPropertyDefinition { Name = "attempt", Type = "integer", IsRequired = true, Description = "Attempt number, starting at 1." },
                    new FlexibleDocumentPropertyDefinition { Name = "isReadyToServe", Type = "boolean", IsRequired = true, Description = "Whether the volunteer is ready to be scheduled." },
                    new FlexibleDocumentPropertyDefinition { Name = "concerns", Type = "string[]", IsRequired = false, Description = "Blockers the volunteer raised." }
                },
                IndexedColumns = new Dictionary<string, FlexibleDocumentIndexedColumnDefinition>
                {
                    ["IndexedText1"] = new FlexibleDocumentIndexedColumnDefinition { Property = "contactMethod", Meaning = "Contact method, for filtering." },
                    ["IndexedInteger1"] = new FlexibleDocumentIndexedColumnDefinition { Property = "attempt", Meaning = "Attempt number, for sorting." }
                },
                Ownership = "The team leader who made the contact. Descriptive only; confers no access.",
                ExamplePayload = new JObject
                {
                    ["contactMethod"] = "Phone",
                    ["summary"] = "Talked through the Sunday schedule.",
                    ["attempt"] = 1,
                    ["isReadyToServe"] = false,
                    ["concerns"] = new JArray( "Travel schedule" )
                },
                Notes = "A new document is created for each contact rather than editing an old one."
            };
        }

        /// <summary>
        /// Asserts the contract has exactly one violation and that it contains
        /// each expected fragment.
        /// </summary>
        private static void AssertSingleErrorContains( FlexibleDocumentModelDocumentation documentation, params string[] fragments )
        {
            var errors = documentation.Validate();

            Assert.AreEqual( 1, errors.Count, string.Join( " | ", errors ) );

            foreach ( var fragment in fragments )
            {
                StringAssert.Contains( errors[0], fragment );
            }
        }

        #endregion Support Methods
    }
}
