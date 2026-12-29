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
using Rock.Data;
using Rock.Lava;
using Rock.Model;
using Rock.Tests.Integration.TestData;
using Rock.Tests.Integration.TestData.Crm;
using Rock.Tests.Integration.TestFramework;
using Rock.Tests.Lava.Shared;
using Rock.Tests.Shared.Constants;

namespace Rock.Tests.Integration.Core.Lava.Blocks
{
    /// <summary>
    /// Tests for the Personalize Lava block.
    /// </summary>
    /// <remarks>
    /// The test data is added once for the class. Tests that change a person's
    /// segments (Bill Marble and Alisha Marble) set the segments they depend
    /// on before asserting, so they give the same result in any order.
    /// </remarks>
    [TestClass]
    public class PersonalizationTests : LavaIntegrationTestBase
    {
        [ClassInitialize]
        public static void ClassInitialize( TestContext context )
        {
            PersonalizationDataManager.Instance.AddDataForTestPersonalization();
        }

        #region Personalize Block

        [TestMethod]
        public void PersonalizeBlock_WithPersonInContext_UsesContextPersonNotCurrentVisitor()
        {
            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'all' -%}
Hi Ted!
{%- endpersonalize -%}
";

            var expectedOutputBill = "";
            var expectedOutputTed = "\nHi Ted!\n";

            // Establish the initial conditions by ensuring that Bill does not exist in the target segments.
            RemoveSegmentForPerson( TestGuids.TestPeople.BillMarble, "IN_SMALL_GROUP" );

            // Verify that if Bill is the current user, the content is not rendered.
            // Bill does not match the filter "IN_SMALL_GROUP".
            AssertOutputForPersonAndRequest( input, expectedOutputBill, TestGuids.TestPeople.BillMarble );

            var mergeValues = new LavaDataDictionary();
            var rockContext = RockApp.Current.CreateRockContext();
            var personService = new PersonService( rockContext );
            var person = personService.GetByGuids( new List<Guid> { TestGuids.TestPeople.TedDecker.AsGuid() } ).FirstOrDefault();

            mergeValues["Person"] = person;

            var options = new LavaRenderOptions { MergeFields = mergeValues };

            // Verify that if Bill is the current user, the content is rendered when Ted is the context Person.
            // Bill does not match the filter "IN_SMALL_GROUP", but Ted does.
            AssertOutputForPersonAndRequest( input, expectedOutputTed, TestGuids.TestPeople.BillMarble, string.Empty, options );
        }

        [TestMethod]
        public void PersonalizeBlock_WithLavaContent_ResolvesWithCurrentContext()
        {
            var input = @"
{%- personalize segment:'ALL_MEN' -%}
Hi {{ CurrentPerson.NickName }}!
{%- endpersonalize -%}
";

            // Verify that the CurrentPerson global variable can be resolved in the current context.
            AssertOutputForPersonAndRequest( input, "\nHi Bill!\n", TestGuids.TestPeople.BillMarble );
        }

        [TestMethod]
        public void PersonalizeBlock_WithNoParameters_IsHidden()
        {
            var input = @"
{%- personalize -%}
This content should not be visible to anyone, because this block is opt-in only.
{%- endpersonalize -%}
";
            var expectedOutput = @"";

            AssertOutputForPersonAndRequest( input, expectedOutput, TestGuids.TestPeople.TedDecker );
        }

        [TestMethod]
        public void PersonalizeBlock_ForSegmentsWithMatchAll_IsVisibleForPersonMatchingAllSegments()
        {
            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'all' -%}
Hello Ted!
{%- endpersonalize -%}
";
            var expectedOutput = "\nHello Ted!\n";

            AssertOutputForPersonAndRequest( input, expectedOutput, TestGuids.TestPeople.TedDecker );
        }

        [TestMethod]
        public void PersonalizeBlock_ForSegmentsWithMatchAll_IsHiddenForPersonMatchingOnlySomeSegments()
        {
            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'all' -%}
Bill should not see this because he only matches the 'ALL_MEN' segment.
{%- endpersonalize -%}
";
            var expectedOutput = @"";

            // Establish the initial conditions by ensuring that Bill does not exist in the target segments.
            RemoveSegmentForPerson( TestGuids.TestPeople.BillMarble, "IN_SMALL_GROUP" );

            AssertOutputForPersonAndRequest( input, expectedOutput, TestGuids.TestPeople.BillMarble );
        }

        [TestMethod]
        public void PersonalizeBlock_ForSegmentsWithMatchAll_IsHiddenForInvalidSegmentKey()
        {
            var input = @"
{%- personalize segment:'ALL_MEN,INVALID_KEY' matchtype:'all' -%}
Bill should not see this because one of the personalize segments is invalid and cannot be matched.
{%- endpersonalize -%}
";
            var expectedOutput = @"";

            AssertOutputForPersonAndRequest( input, expectedOutput, TestGuids.TestPeople.BillMarble );
        }

        [TestMethod]
        public void PersonalizeBlock_ForSegmentsWithMatchAny_IsVisibleForPersonMatchingSomeSegments()
        {
            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'any' -%}
Hello Bill!
{%- endpersonalize -%}
";
            var expectedOutput = "\nHello Bill!\n";

            AssertOutputForPersonAndRequest( input, expectedOutput, TestGuids.TestPeople.BillMarble );
        }

        [TestMethod]
        public void PersonalizeBlock_ForSegmentsWithMatchAny_IsHiddenForPersonMatchingNoSegments()
        {
            // Establish the initial conditions by ensuring that Alisha does not exist in the target segments.
            RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "IN_SMALL_GROUP" );
            RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "ALL_MEN" );

            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'any' -%}
Alisha should not see this because she does not match any of the specified segments.
{%- endpersonalize -%}
";
            var expectedOutput = @"";

            AssertOutputForPersonAndRequest( input, expectedOutput, TestGuids.TestPeople.AlishaMarble );
        }

        [TestMethod]
        public void PersonalizeBlock_ForSegmentsWithMatchNone_IsVisibleForPersonMatchingNoSegments()
        {
            // Establish the initial conditions by ensuring that Alisha does not exist in the target segments.
            RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "IN_SMALL_GROUP" );
            RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "ALL_MEN" );

            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'none' -%}
Hello Alisha!
{%- endpersonalize -%}
";
            var expectedOutput = "\nHello Alisha!\n";

            AssertOutputForPersonAndRequest( input, expectedOutput, TestGuids.TestPeople.AlishaMarble );
        }

        [TestMethod]
        public void PersonalizeBlock_ForSegmentsWithMatchNone_IsHiddenForPersonMatchingAnySegments()
        {
            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'none' -%}
Bill should not see this because he matches the 'Small Group' segment.
{%- endpersonalize -%}
";
            var expectedOutput = @"";

            AssertOutputForPersonAndRequest( input, expectedOutput, TestGuids.TestPeople.BillMarble );
        }

        [TestMethod]
        public void PersonalizeBlock_ForRequestFiltersWithMatchAll_IsVisibleForRequestMatchingAllFilters()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1,QUERY_2' matchtype:'all' -%}
Request acknowledged!
{%- endpersonalize -%}
";
            var expectedOutput = "\nRequest acknowledged!\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true&parameter2=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForRequestFilterMarkedAsInactive_IsHidden()
        {
            var input = @"
{%- personalize requestfilter:'SEGMENT_INACTIVE' matchtype:'none' -%}
This content should be visible.
//- Why? The request filter exists and is matched by the query parameter, but it is inactive and so it does not register as a match.
{%- endpersonalize -%}
{%- personalize requestfilter:'SEGMENT_INACTIVE' -%}
This content should be hidden.
//- Why? The request filter is inactive.
{%- endpersonalize -%}
";
            // The second block in this template renders nothing, which still
            // leaves the newline that followed its closing tag.
            var expectedOutput = "\nThis content should be visible.\n\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?inactive=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForSegmentMarkedAsInactive_IsHidden()
        {
            var input = @"
{%- personalize segment:'SEGMENT_INACTIVE' matchtype:'none' -%}
This content should be visible.
//- Why? The segment exists, and it can't match because it is inactive.
{%- endpersonalize -%}
{%- personalize segment:'SEGMENT_INACTIVE' -%}
This content should be hidden.
//- Why? The segment is inactive.
{%- endpersonalize -%}
";
            // The second block in this template renders nothing, which still
            // leaves the newline that followed its closing tag.
            var expectedOutput = "\nThis content should be visible.\n\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true&parameter2=xyzzy" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForRequestFiltersWithMatchAll_IsHiddenForUnmatchedQueryParameter()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1,QUERY_2' matchtype:'all' -%}
This content should be hidden because the query parameter 'parameter2' does not match the required value 'true'.
{%- endpersonalize -%}
";
            var expectedOutput = @"";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true&parameter2=xyzzy" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForRequestFiltersWithMatchAll_IsHiddenForRequestMatchingOnlySomeFilters()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1,QUERY_2' matchtype:'all' -%}
Request does not match the block filter, does not include a match for QUERY_1.
{%- endpersonalize -%}
";
            var expectedOutput = @"";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter2=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForRequestFiltersWithMatchAny_IsVisibleForRequestMatchingSomeFilters()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1,QUERY_2' matchtype:'any' -%}
Request matches filter: QUERY_2.
{%- endpersonalize -%}
";
            var expectedOutput = "\nRequest matches filter: QUERY_2.\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter2=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForRequestFiltersWithMatchAny_IsHiddenForRequestMatchingNoFilters()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1,QUERY_2' matchtype:'any' -%}
Request does not match any filter.
{%- endpersonalize -%}
";
            var expectedOutput = @"";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter0=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForRequestFiltersWithMatchNone_IsVisibleForRequestMatchingNoFilters()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1,QUERY_2' matchtype:'none' -%}
Request does not match any filter.
{%- endpersonalize -%}
";
            var expectedOutput = "\nRequest does not match any filter.\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter0=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForRequestFiltersWithMatchNone_IsHiddenForRequestMatchingAnyFilters()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1,QUERY_2' matchtype:'none' -%}
Request matches filter: QUERY_2.
{%- endpersonalize -%}
";
            var expectedOutput = @"";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter2=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForMatchAnyWithFiltersAndSegments_IsVisibleForRequestMatchingOnlyOneFilter()
        {
            var input = @"
{%- personalize segment: 'ALL_MEN' requestfilter:'QUERY_1,QUERY_2' matchtype:'any' -%}
Segment Matches=None, Filter Matches=QUERY_2, Visible=True.
{%- endpersonalize -%}
";
            var expectedOutput = "\nSegment Matches=None, Filter Matches=QUERY_2, Visible=True.\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                personGuid: TestGuids.TestPeople.AlishaMarble,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter2=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_ForMatchAnyWithFiltersAndSegments_IsVisibleForRequestMatchingOnlyOneSegment()
        {
            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' requestfilter:'QUERY_1,QUERY_2' matchtype:'any' -%}
Segment Matches=ALL_MEN, Filter Matches=None, Visible=True
{%- endpersonalize -%}
";
            var expectedOutput = "\nSegment Matches=ALL_MEN, Filter Matches=None, Visible=True\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                personGuid: TestGuids.TestPeople.BillMarble,
                inputUrl: "http://rock.rocksolidchurchdemo.com" );
        }

        [TestMethod]
        public void PersonalizeBlock_WithMatchedInactiveRequestFilter_IgnoresInactiveRequestFilter()
        {
            var input = @"
{%- personalize requestfilter:'REQUEST_INACTIVE,QUERY_1,QUERY_2' matchtype:'any' -%}
Filter Matches=REQUEST_INACTIVE (inactive), QUERY_2, Visible=True.
{%- endpersonalize -%}
";
            var expectedOutput = "\nFilter Matches=REQUEST_INACTIVE (inactive), QUERY_2, Visible=True.\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter2=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_HavingPluralParameterNames_IsProcessedWithSpecifiedParameters()
        {
            var input = @"
{%- personalize segments:'ALL_MEN' requestfilters:'QUERY_1,QUERY_2' matchtype:'any' -%}
Segment Matches=ALL_MEN, Filter Matches=QUERY_2, Visible=True.
{%- endpersonalize -%}
";
            var expectedOutput = "\nSegment Matches=ALL_MEN, Filter Matches=QUERY_2, Visible=True.\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                personGuid: TestGuids.TestPeople.BillMarble,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter2=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_WithOtherwiseClauseAndPositiveMatch_ShowsContentForMatch()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1' -%}
Match!
{%- otherwise -%}
No match!
{%- endpersonalize -%}
";
            var expectedOutput = "\nMatch!\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_WithOtherwiseClauseAndNegativeMatch_ShowsContentForNoMatch()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1' -%}
Match!
{%- otherwise -%}
No match!
{%- endpersonalize -%}
";
            var expectedOutput = "\nNo match!\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com" );
        }

        [TestMethod]
        public void PersonalizeBlock_WithNestedLavaTags_RendersLavaOutput()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1' -%}
    {%- assign isTrue = true -%}
    {%- if isTrue -%}Visible content.{%- else -%}Hidden content.{%- endif -%}
{%- endpersonalize -%}
";
            // The assign tag inside the block leaves behind the line it sat on.
            var expectedOutput = "\n    \n    Visible content.\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true" );
        }

        [TestMethod]
        public void PersonalizeBlock_WithOtherwiseClauseAndNestedTags_ProcessesNestedTagsCorrectly()
        {
            var input = @"
{%- personalize requestfilter:'QUERY_1' -%}
    {%- assign isTrue = false -%}
    {%- if isTrue -%}
       Hidden content.
    {%- else -%}
        Query 1 Matched!
    {%- endif -%}
{%- otherwise -%}
    {%- assign isTrue = false -%}
    {%- if isTrue -%}
       Hidden content.
    {%- else -%}
        Query 1 Not Matched!
    {%- endif -%}
{%- endpersonalize -%}
";

            // The assign and if tags inside the block each leave behind the
            // line they sat on.
            AssertOutputForPersonAndRequest( input,
                "\n    \n    \n        Query 1 Matched!\n    \n",
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true" );

            AssertOutputForPersonAndRequest( input,
                "\n    \n    \n        Query 1 Not Matched!\n    \n",
                inputUrl: "http://rock.rocksolidchurchdemo.com" );
        }

        #endregion

        #region PersonalizationItems Filter

        [TestMethod]
        public void PersonalizationItemsFilter_ForCurrentVisitor_ReturnsItemsForCurrentPerson()
        {
            var input = @"
{%- assign items = CurrentVisitor | PersonalizationItems:'Segments,RequestFilters' -%}
{%- for item in items -%}
({{ item.Type }}) {{ item.Key }}
{%- endfor -%}
";
            var expectedOutput = "(Segment) ALL_MEN(Segment) ATTENDER(Segment) HAS_GIVEN(Segment) IN_SMALL_GROUP(Segment) MARRIED(RequestFilter) QUERY_1(RequestFilter) QUERY_2";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                personGuid: TestGuids.TestPeople.TedDecker,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true&parameter2=true"
                );
        }

        [TestMethod]
        public void PersonalizationItemsFilter_ForEmptyInput_ReturnsRequestFiltersOnly()
        {
            var input = @"
{%- assign items = '' | PersonalizationItems:'Segments,RequestFilters' -%}
{%- for item in items -%}
({{ item.Type }}) {{ item.Key }}
{%- endfor -%}
";
            var expectedOutput = "(RequestFilter) QUERY_1(RequestFilter) QUERY_2";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true&parameter2=true" );
        }

        [TestMethod]
        public void PersonalizationItemsFilter_ForPersonAndRequest_ReturnsAllSegmentsAndFilters()
        {
            var input = @"
{%- assign items = '<personGuid>' | PersonalizationItems:'Segments,RequestFilters' -%}
{%- for item in items -%}
({{ item.Type }}) {{ item.Key }}
{%- endfor -%}
";
            input = input.Replace( "<personGuid>", TestGuids.TestPeople.TedDecker );
            var expectedOutput = "(Segment) ALL_MEN(Segment) ATTENDER(Segment) HAS_GIVEN(Segment) IN_SMALL_GROUP(Segment) MARRIED(RequestFilter) QUERY_1(RequestFilter) QUERY_2";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true&parameter2=true" );
        }

        [TestMethod]
        public void PersonalizationItemsFilter_WithNoActiveRequest_ReturnsActiveSegmentsOnly()
        {
            var input = @"
{%- assign items = '<personGuid>' | PersonalizationItems:'Segments,RequestFilters' -%}
{%- for item in items -%}
({{ item.Type }}) {{ item.Key }}
{%- endfor -%}
";
            input = input.Replace( "<personGuid>", TestGuids.TestPeople.TedDecker );
            var expectedOutput = "(Segment) ALL_MEN(Segment) ATTENDER(Segment) HAS_GIVEN(Segment) IN_SMALL_GROUP(Segment) MARRIED";

            AssertOutputForPersonAndRequest( input,
                expectedOutput );
        }

        [TestMethod]
        public void PersonalizationItemsFilter_WithDefaultOptions_ReturnsAllSegmentsAndFilters()
        {
            var input = @"
{%- assign items = '<personGuid>' | PersonalizationItems -%}
{%- for item in items -%}
({{ item.Type }}) {{ item.Key }}
{%- endfor -%}
";
            input = input.Replace( "<personGuid>", TestGuids.TestPeople.TedDecker );
            var expectedOutput = "(Segment) ALL_MEN(Segment) ATTENDER(Segment) HAS_GIVEN(Segment) IN_SMALL_GROUP(Segment) MARRIED(RequestFilter) QUERY_1(RequestFilter) QUERY_2";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true&parameter2=true" );
        }

        [TestMethod]
        public void PersonalizationItemsFilter_DocumentationExample1_IsValid()
        {
            // Example Input: http://rock.rocksolidchurchdemo.com?parameter1=true&parameter2=true
            var input = @"
{%- assign items = CurrentVisitor | PersonalizationItems:'Segments,RequestFilters' -%}
{%- for item in items -%}
({{ item.Type }}) {{ item.Key }}
{%- endfor -%}
";
            var expectedOutput = "(Segment) ALL_MEN(Segment) ATTENDER(Segment) HAS_GIVEN(Segment) IN_SMALL_GROUP(Segment) MARRIED(RequestFilter) QUERY_1(RequestFilter) QUERY_2";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                personGuid: TestGuids.TestPeople.TedDecker,
                inputUrl: "http://rock.rocksolidchurchdemo.com?parameter1=true&parameter2=true"
                );
        }

        #endregion

        #region AddSegment Filter

        [TestMethod]
        public void AddSegmentFilter_InHttpContextWithValidSegment_AddsPersonSegmentToCookie()
        {
            var template1 = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'all' -%}
Block 1.
{%- endpersonalize -%}
{{ CurrentPerson | AddSegment:'IN_SMALL_GROUP,ALL_MEN' }}
";
            var template2 = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'all' -%}
Block 2.
{%- endpersonalize -%}
";

            // This Lava filter has side-effects, so we need to reset the initial conditions before testing
            // each engine.
            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                // Establish the initial conditions by ensuring that Alisha does not exist in the target segments.
                RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "IN_SMALL_GROUP" );
                RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "ALL_MEN" );

                using ( var request = new SimulatedWebRequest( "http://rock.rocksolidchurchdemo.com" ) )
                {
                    AssertOutputForPerson( engine,
                        template1 + template2,
                        "\nBlock 2.\n",
                        TestGuids.TestPeople.AlishaMarble );

                    // Verify that the personalization cookie exists in the response.
                    Assert.IsTrue( request.HasResponseCookie( ".ROCK_SEGMENT_FILTERS" ), "Cookie not created" );

                    // Remove the segments from the database, so that only the cookie still has them.
                    RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "IN_SMALL_GROUP" );
                    RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "ALL_MEN" );

                    // Test that the new segment is available when the second template is rendered
                    // in the same HttpContext. Cookies are preserved because we are using the same simulated HttpRequest.
                    AssertOutputForPerson( engine,
                        template2,
                        "\nBlock 2.\n",
                        TestGuids.TestPeople.AlishaMarble );
                }
            } );
        }

        [TestMethod]
        public void AddSegmentFilter_NoHttpContextWithValidSegment_AddsPersonSegmentToDataStore()
        {
            var template1 = @"
{%- personalize segment:'IN_SMALL_GROUP' matchtype:'any' -%}
Block 1.
{%- endpersonalize -%}
{{ CurrentPerson | AddSegment:'IN_SMALL_GROUP' }}
";
            var template2 = @"
{%- personalize segment:'IN_SMALL_GROUP' matchtype:'any' -%}
Block 2.
{%- endpersonalize -%}
";

            // This Lava filter has side-effects, so we need to reset the initial conditions before testing
            // each engine.
            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                // Establish the initial conditions by ensuring that Alisha does not exist in the target segment.
                RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "IN_SMALL_GROUP" );

                // Step 1: Verify the initial condition that Alisha does not exist in the target segment.
                AssertOutputForPersonAndRequest( engine,
                    template2,
                    string.Empty,
                    TestGuids.TestPeople.AlishaMarble );

                // Step 2: Verify the target segment is added and is available within the same render context.
                AssertOutputForPersonAndRequest( engine,
                    template1 + template2,
                    "\nBlock 2.\n",
                    TestGuids.TestPeople.AlishaMarble );

                // Step 3: Verify the target segment is available in a subsequent render context.
                AssertOutputForPersonAndRequest( engine,
                    template2,
                    "\nBlock 2.\n",
                    TestGuids.TestPeople.AlishaMarble );
            } );
        }

        [TestMethod]
        public void AddSegmentFilter_ForInvalidSegmentKey_IsNotAdded()
        {
            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'all' -%}
Block 1.
{%- endpersonalize -%}
{{ CurrentPerson | AddSegment:'INVALID_SEGMENT' }}
{%- personalize segment:'INVALID_SEGMENT' matchtype:'all' -%}
Block 2.
{%- endpersonalize -%}
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'all' -%}
Block 3.
{%- endpersonalize -%}
";
            var expectedOutput = "\nBlock 1.\n\nBlock 3.\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                TestGuids.TestPeople.TedDecker );
        }

        [TestMethod]
        public void AddSegmentFilter_ForExistingSegmentKey_HasNoEffect()
        {
            var input = @"
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'all' -%}
Block 1.
{%- endpersonalize -%}
{{ CurrentPerson | AddSegment:'ALL_MEN' }}
{%- personalize segment:'ALL_MEN,IN_SMALL_GROUP' matchtype:'all' -%}
Block 2.
{%- endpersonalize -%}
";
            var expectedOutput = "\nBlock 1.\n\nBlock 2.\n";

            AssertOutputForPersonAndRequest( input,
                expectedOutput,
                TestGuids.TestPeople.TedDecker );
        }

        [TestMethod]
        public void AddSegmentFilter_DocumentationExample_ProducesExpectedOutput()
        {
            var template = @"
{%- assign items = CurrentVisitor | PersonalizationItems:'Segments' -%}
<p><strong>Before:</strong></p>
{%- for item in items -%}
    <br>{{ item.Type }} - {{ item.Key }}
{%- endfor -%}
<p><strong>After:</strong></p>
{{ CurrentPerson | AddSegment:'IN_SMALL_GROUP,HAS_GIVEN' }}
{%- assign items = CurrentVisitor | PersonalizationItems:'Segments' -%}
{%- for item in items -%}
    <br>{{ item.Type }} - {{ item.Key }}
{%- endfor -%}
";
            // The loop tags are trimmed, so each list renders on one line, and
            // the filter writes a space either side of the separator.
            var expectedOutput = "<p><strong>Before:</strong></p><br>Segment - ALL_MEN<br>Segment - MARRIED<p><strong>After:</strong></p>\n"
                + "<br>Segment - ALL_MEN<br>Segment - HAS_GIVEN<br>Segment - IN_SMALL_GROUP<br>Segment - MARRIED";
            // This Lava filter has side-effects, so we need to reset the initial conditions before testing
            // each engine.
            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                // Establish the initial conditions by ensuring that Bill does not exist in the target segments.
                RemoveSegmentForPerson( TestGuids.TestPeople.BillMarble, "IN_SMALL_GROUP" );
                RemoveSegmentForPerson( TestGuids.TestPeople.BillMarble, "HAS_GIVEN" );

                AssertOutputForPersonAndRequest( engine,
                    template,
                    expectedOutput,
                    TestGuids.TestPeople.BillMarble );
            } );
        }

        #endregion

        #region Adaptive Message Block

        [TestMethod]
        public void AdaptiveMessageBlock_WithSegments_ShowsAdaptationForPersonInSegment()
        {
            AddAdaptiveMessageForSegment( "TEST_SEGMENT_MESSAGE", "IN_SMALL_GROUP" );
            RemoveSegmentForPerson( TestGuids.TestPeople.AlishaMarble, "IN_SMALL_GROUP" );

            var input = "{% adaptivemessage messagekey:'TEST_SEGMENT_MESSAGE' trackviews:'false' %}"
                + "[{% for item in messageAdaptations %}{{ item.Name }}{% endfor %}]"
                + "{% endadaptivemessage %}";

            AssertOutputForPersonAndRequest( input, "[Small Group Adaptation]", TestGuids.TestPeople.TedDecker, options: new LavaRenderOptions { EnabledCommands = "adaptivemessage" } );
            AssertOutputForPersonAndRequest( input, "[]", TestGuids.TestPeople.AlishaMarble, options: new LavaRenderOptions { EnabledCommands = "adaptivemessage" } );
        }

        /// <summary>
        /// Adds an adaptive message with one adaptation that is only for people
        /// in a segment.
        /// </summary>
        /// <param name="messageKey">The key of the adaptive message.</param>
        /// <param name="segmentKey">The key of the segment.</param>
        private static void AddAdaptiveMessageForSegment( string messageKey, string segmentKey )
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var messageService = new AdaptiveMessageService( rockContext );

            if ( messageService.Queryable().Any( m => m.Key == messageKey ) )
            {
                return;
            }

            var message = new AdaptiveMessage { Name = messageKey, Key = messageKey };
            messageService.Add( message );
            rockContext.SaveChanges();

            var adaptation = new AdaptiveMessageAdaptation { Name = "Small Group Adaptation", AdaptiveMessageId = message.Id };
            new AdaptiveMessageAdaptationService( rockContext ).Add( adaptation );
            rockContext.SaveChanges();

            new AdaptiveMessageAdaptationSegmentService( rockContext ).Add( new AdaptiveMessageAdaptationSegment
            {
                AdaptiveMessageAdaptationId = adaptation.Id,
                PersonalizationSegmentId = new PersonalizationSegmentService( rockContext ).Queryable().Single( s => s.SegmentKey == segmentKey ).Id
            } );
            rockContext.SaveChanges();

            Rock.Web.Cache.AdaptiveMessageCache.Clear();
            Rock.Web.Cache.Entities.AdaptiveMessageAdaptationCache.Clear();
        }

        #endregion

        private void AssertOutputForPersonAndRequest( string inputTemplate, string expectedOutput, string personGuid = "", string inputUrl = "", LavaRenderOptions options = null )
        {
            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                AssertOutputForPersonAndRequest( engine, inputTemplate, expectedOutput, personGuid, inputUrl, options );
            } );
        }

        private void AssertOutputForPersonAndRequest( ILavaEngine engine, string inputTemplate, string expectedOutput, string personGuid = "", string inputUrl = "", LavaRenderOptions options = null )
        {
            if ( !string.IsNullOrWhiteSpace( inputUrl ) )
            {
                using ( new SimulatedWebRequest( inputUrl ) )
                {
                    AssertOutputForPerson( engine, inputTemplate, expectedOutput, personGuid, options );
                }
            }
            else
            {
                AssertOutputForPerson( engine, inputTemplate, expectedOutput, personGuid, options );
            }
        }

        private void AssertOutputForPerson( ILavaEngine engine, string inputTemplate, string expectedOutput, string personGuid = "", LavaRenderOptions options = null )
        {
            if ( options == null )
            {
                options = new LavaRenderOptions();
            }

            if ( options.MergeFields == null )
            {
                options.MergeFields = new LavaDataDictionary();
            }

            var mergeValues = options.MergeFields;
            if ( !string.IsNullOrWhiteSpace( personGuid ) )
            {
                var rockContext = RockApp.Current.CreateRockContext();
                var personService = new PersonService( rockContext );
                var person = personService.GetByGuids( new List<Guid> { personGuid.AsGuid() } ).FirstOrDefault();

                mergeValues["CurrentVisitor"] = person.PrimaryAlias;
                mergeValues["CurrentPerson"] = person;
            }

            var output = LavaRenderTestHelper.Render( engine, inputTemplate, options );

            Assert.AreEqual( expectedOutput, output );
        }

        private void RemoveSegmentForPerson( string personGuid, string segmentKey )
        {
            var rockContext = RockApp.Current.CreateRockContext();
            var segmentService = new PersonalizationSegmentService( rockContext );

            var removeSegmentIdList = segmentService.Queryable()
                .Where( s => s.SegmentKey == segmentKey )
                .Select( s => s.Id );

            var person = TestDataHelper.GetTestPerson( personGuid );
            segmentService.RemoveSegmentsForPerson( person.Id, removeSegmentIdList );

            rockContext.SaveChanges();
        }
    }
}
