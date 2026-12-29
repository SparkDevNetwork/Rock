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
using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Lava;
using Rock.Model;
using Rock.Tests.Integration.TestData;
using Rock.Tests.Lava.Shared;
using Rock.Tests.Shared.Constants;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Core.Lava.Filters
{
    /// <summary>
    /// Tests for Lava Filters that apply to Rock Entities.
    /// </summary>
    /// <remarks>
    /// These tests require the standard Rock sample data set to be present in the target database.
    /// </remarks>
    [TestClass]
    public class EntityFilterTests : LavaIntegrationTestBase
    {
        #region IsInDataView

        private const string DataViewNameAdultMembersAndAttendees = "Adult Member & Attendees";
        private const string DataViewNameAdultMembersAndAttendeesFemales = "Adult Member & Attendees > Females";

        [TestMethod]
        public void IsInDataView_WithEntityInDataView_ReturnsTrue()
        {
            // Sam Hanks exists in the Data View because he is an adult member. (Ted Decker
            // has the Leading status in the sample data, which the Data View does not include.)
            IsInDataView_AssertResult( $"'{TestGuids.TestPeople.SamHanks}'", DataViewNameAdultMembersAndAttendees, "true" );
        }

        [TestMethod]
        public void IsInDataView_WithEntityNotInDataView_ReturnsFalse()
        {
            // Brian Jones does not exist in the Data View because he is not an adult.
            IsInDataView_AssertResult( $"'{TestGuids.TestPeople.BrianJones}'", DataViewNameAdultMembersAndAttendees, "false" );
        }

        [TestMethod]
        public void IsInDataView_WithInputAsEntityObject_CorrectlyIdentifiesTargetEntity()
        {
            var values = AddTestPersonToMergeDictionary( TestGuids.TestPeople.SamHanks.AsGuid() );
            var options = new LavaRenderOptions { MergeFields = values };

            var template = @"
{%- assign inDataView = CurrentPerson | IsInDataView:'<dataViewRef>' -%}
{{ inDataView }}";

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var inDataView = LavaRenderTestHelper.Render( engine,
                    template.Replace( "<dataViewRef>", DataViewNameAdultMembersAndAttendees ),
                    options );

                Assert.AreEqual( "true", inDataView );

                var notInDataView = LavaRenderTestHelper.Render( engine,
                    template.Replace( "<dataViewRef>", DataViewNameAdultMembersAndAttendeesFemales ),
                    options );

                Assert.AreEqual( "false", notInDataView );
            } );
        }

        [TestMethod]
        public void IsInDataView_WithInputAsEntityId_CorrectlyIdentifiesTargetEntity()
        {
            var values = AddTestPersonToMergeDictionary( TestGuids.TestPeople.SamHanks.AsGuid() );
            var person = ( Person ) values["CurrentPerson"];

            // Verify input as integer.
            IsInDataView_AssertResult( person.Id.ToString(), DataViewNameAdultMembersAndAttendees, "true" );
            IsInDataView_AssertResult( person.Id.ToString(), DataViewNameAdultMembersAndAttendeesFemales, "false" );
            // Verify input as numeric string.
            IsInDataView_AssertResult( $"'{person.Id}'", DataViewNameAdultMembersAndAttendees, "true" );
            IsInDataView_AssertResult( $"'{person.Id}'", DataViewNameAdultMembersAndAttendeesFemales, "false" );
        }

        [TestMethod]
        public void IsInDataView_WithInputAsEntityGuid_CorrectlyIdentifiesTargetEntity()
        {
            IsInDataView_AssertResult( $"'{TestGuids.TestPeople.SamHanks}'", DataViewNameAdultMembersAndAttendees, "true" );
            IsInDataView_AssertResult( $"'{TestGuids.TestPeople.SamHanks}'", DataViewNameAdultMembersAndAttendeesFemales, "false" );
        }

        [TestMethod]
        public void IsInDataView_WithInputAsInvalidEntityReference_ReturnsFalse()
        {
            IsInDataView_AssertResult( "'#invalid_entity_reference#'", DataViewNameAdultMembersAndAttendees, "false" );
        }

        [TestMethod]
        public void IsInDataView_WithParameterDataViewAsGuid_CorrectlyIdentifiesTargetDataView()
        {
            var dataView = IsInDataView_GetTestDataView();
            IsInDataView_AssertResult( $"'{TestGuids.TestPeople.SamHanks}'", dataView.Guid.ToString(), "true" );
        }

        [TestMethod]
        public void IsInDataView_WithParameterDataViewAsId_CorrectlyIdentifiesTargetDataView()
        {
            var dataView = IsInDataView_GetTestDataView();
            IsInDataView_AssertResult( $"'{TestGuids.TestPeople.SamHanks}'", dataView.Id.ToString(), "true" );
        }

        [TestMethod]
        public void IsInDataView_WithParameterDataViewAsInvalidReference_ReturnsFalse()
        {
            // The Data View "#Invalid#" does not exist, so the filter should return False.
            IsInDataView_AssertResult( $"'{TestGuids.TestPeople.BrianJones}'", "#Invalid#", "false" );
        }

        [TestMethod]
        public void IsInDataView_WithInputAsUnmatchedEntityReference_ReturnsFalse()
        {
            // The Entity Reference does not match any existing entity, so the filter should return False.
            IsInDataView_AssertResult( $"'{TestGuids.NoMatch}'", DataViewNameAdultMembersAndAttendees, "false" );
        }

        private DataView IsInDataView_GetTestDataView()
        {
            var dataView = new DataViewService( RockApp.Current.CreateRockContext() ).Queryable()
                .Where( dv => dv.Name == DataViewNameAdultMembersAndAttendees )
                .FirstOrDefault();

            Assert.IsNotNull( dataView, "Test DataView not found." );
            return dataView;
        }

        private void IsInDataView_AssertResult( string inputValue, string dataViewRef, string expectedValue )
        {
            var template = @"
{%- assign inDataView = <entityRef> | IsInDataView:'<dataViewRef>' -%}
{{ inDataView }}"
                .Replace( "<entityRef>", inputValue )
                .Replace( "<dataViewRef>", dataViewRef );

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var output = LavaRenderTestHelper.Render( engine, template );

                Assert.AreEqual( expectedValue, output );
            } );
        }

        #endregion

        #region GuidToId

        [TestMethod]
        public void GuidToId_DocumentationExample1_ReturnsExpectedOutput()
        {
            var tedDecker = TestDataHelper.GetTestPerson( TestGuids.TestPeople.TedDecker );

            var template = @"
{%- assign tedDeckerGuid = '<personGuid>' -%}
{%- assign personEntityTypeId = '<personEntityTypeGuid>' | GuidToId:'EntityType' -%}
{%- assign tedDeckerId = tedDeckerGuid | GuidToId:personEntityTypeId -%}
Ted Decker's record can be identified by Guid '{{ tedDeckerGuid }}' or Id '{{ tedDeckerId }}'.
"
                .Replace( "<personGuid>", tedDecker.Guid.ToString() )
                .Replace( "<personEntityTypeGuid>", SystemGuid.EntityType.PERSON );

            // Each of the three assign tags leaves behind the newline that
            // followed it, which is where the blank lines come from.
            // Ted's Id depends on the order the sample data loads people, so it
            // is read from the database rather than written into the test.
            var expectedOutput = $"Ted Decker's record can be identified by Guid '8fedc6ee-8630-41ed-9fc5-c7157fd1eaa4' or Id '{tedDecker.Id}'.\n";

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var output = LavaRenderTestHelper.Render( engine, template );

                Assert.AreEqual( expectedOutput, output );
            } );
        }

        [TestMethod]
        public void GuidToId_WithInvalidInput_ThrowsErrorMessage()
        {
            var template = @"
{%- assign personEntityTypeId = '#invalid#' | GuidToId:'EntityType' -%}
";
            var expectedMessage = "Lava Error: Invalid Input Guid Value.";

            var options = new LavaRenderOptions
            {
                ExceptionHandlingStrategy = ExceptionHandlingStrategySpecifier.Throw
            };

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var exception = Assert.Throws<LavaException>( () =>
                {
                    LavaRenderTestHelper.Render( engine, template, options );
                } );

                Assert.AreEqual( expectedMessage, exception.Message );
            } );
        }

        [TestMethod]
        public void GuidToId_WithSingleValueInput_ReturnsGuidValue()
        {
            var entityTypeMap = GetEntityTypeGuidToIdMap();
            var entityTypeGuid = entityTypeMap.Keys.First();
            var template = @"
{{ '$entityTypeGuid' | GuidToId:'EntityType' }}
"
                .Replace( "$entityTypeGuid", entityTypeGuid );

            var expectedOutput = "\n" + entityTypeMap.Values.First() + "\n";

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var output = LavaRenderTestHelper.Render( engine, template );

                Assert.AreEqual( expectedOutput, output );
            } );
        }

        [TestMethod]
        public void GuidToId_WithDelimitedListInput_ReturnsGuidCollection()
        {
            var entityTypeMap = GetEntityTypeGuidToIdMap();
            var entityTypeGuidList = entityTypeMap.Keys.JoinStrings( "," );
            var template = @"
{%- assign entityTypeIdList = '$guidList' | GuidToId:'EntityType' -%}
{{ entityTypeIdList | Join:',' }}
"
                .Replace( "$guidList", entityTypeGuidList );

            var expectedOutput = "9,2,3\n";

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var output = LavaRenderTestHelper.Render( engine, template );

                Assert.AreEqual( expectedOutput, output );
            } );
        }

        [TestMethod]
        public void GuidToId_WithArrayInput_ReturnsGuidCollection()
        {
            var entityTypeMap = GetEntityTypeGuidToIdMap();
            var template = @"
{%- assign entityTypeIdList = EntityTypeGuidList | GuidToId:'EntityType' -%}
{{ entityTypeIdList | Join:',' }}
";

            var expectedOutput = "9,2,3\n";

            var options = new LavaRenderOptions
            {
                MergeFields = LavaDataDictionary.FromKeyValue( "EntityTypeGuidList", entityTypeMap.Keys )
            };

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var output = LavaRenderTestHelper.Render( engine, template, options );

                Assert.AreEqual( expectedOutput, output );
            } );
        }

        [TestMethod]
        public void GuidToId_WithInvalidEntityId_ThrowsErrorMessage()
        {
            var template = @"
{%- assign entityTypeId = '94FF79FE-4BB0-4F9E-AD74-14766433FC06' | GuidToId:'#InvalidEntityType#' -%}
";
            var expectedMessage = "Lava Error: Invalid Entity Type.";

            var options = new LavaRenderOptions
            {
                ExceptionHandlingStrategy = ExceptionHandlingStrategySpecifier.Throw
            };

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var exception = Assert.Throws<LavaException>( () =>
                {
                    LavaRenderTestHelper.Render( engine, template, options );
                } );

                Assert.AreEqual( expectedMessage, exception.Message );
            } );
        }

        private Dictionary<string, string> GetEntityTypeGuidToIdMap()
        {
            var entityTypeMap = new Dictionary<string, string>()
            {
                { SystemGuid.EntityType.BLOCK, null },
                { SystemGuid.EntityType.PAGE, null },
                { SystemGuid.EntityType.SITE, null },
            };

            foreach ( var entityTypeGuid in entityTypeMap.Keys.ToList() )
            {
                entityTypeMap[entityTypeGuid] = EntityTypeCache.GetId( entityTypeGuid ).ToString();
            }

            return entityTypeMap;
        }

        #endregion

        private LavaDataDictionary AddTestPersonToMergeDictionary( Guid personGuid, LavaDataDictionary dictionary = null, string mergeKey = "CurrentPerson" )
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var tedDeckerPerson = new PersonService( rockContext ).Queryable()
                .First( x => x.Guid == personGuid );

            if ( dictionary == null )
            {
                dictionary = new LavaDataDictionary();
            }
            dictionary.AddOrReplace( mergeKey, tedDeckerPerson );

            return dictionary;
        }
    }
}
