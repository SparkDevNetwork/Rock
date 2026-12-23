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
using System.Runtime.Serialization;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Enums.Lms;
using Rock.Lava;
using Rock.Lava.Fluid;
using Rock.Lms;
using Rock.Model;
using Rock.Net;
using Rock.Security;

namespace Rock.Tests.Lms
{
    /// <summary>
    /// Tests how the learning activity components render the content written for an activity.
    /// </summary>
    [TestClass]
    public class ActivityComponentContentTests
    {
        private static readonly string[] ContentSettingKeys = { "content", "header", "instructions", "rubric", "headerContent", "footerContent" };

        private ILavaEngine _originalEngine;

        private bool _originalRockLiquidIsEnabled;

        #region Setup

        [TestInitialize]
        public void Initialize()
        {
#pragma warning disable CS0618 // Type or member is obsolete
            _originalEngine = LavaService.GetCurrentEngine();
            _originalRockLiquidIsEnabled = LavaService.RockLiquidIsEnabled;

            // RockLiquid is on until Rock starts, and it would render the content in place of the engine below.
            LavaService.RockLiquidIsEnabled = false;
#pragma warning restore CS0618 // Type or member is obsolete

            var engine = new FluidEngine();
            engine.Initialize( new LavaEngineConfigurationOptions() );
            engine.RegisterFilter( typeof( ActivityComponentContentTests ).GetMethod( nameof( RenderLimits ) ) );

            LavaService.SetCurrentEngine( engine );
        }

        [TestCleanup]
        public void Cleanup()
        {
            if ( _originalEngine != null )
            {
                LavaService.SetCurrentEngine( _originalEngine );
            }
            else
            {
                LavaService.SetCurrentEngine( ( Type ) null );
            }

#pragma warning disable CS0618 // Type or member is obsolete
            LavaService.RockLiquidIsEnabled = _originalRockLiquidIsEnabled;
#pragma warning restore CS0618 // Type or member is obsolete
        }

        #endregion

        #region Tests

        [TestMethod]
        [DataRow( typeof( AcknowledgmentComponent ), "content" )]
        [DataRow( typeof( AssessmentComponent ), "header" )]
        [DataRow( typeof( ContentArticleComponent ), "header" )]
        [DataRow( typeof( FileUploadComponent ), "instructions" )]
        [DataRow( typeof( FileUploadComponent ), "rubric" )]
        [DataRow( typeof( PointAssessmentComponent ), "instructions" )]
        [DataRow( typeof( PointAssessmentComponent ), "rubric" )]
        [DataRow( typeof( VideoWatchComponent ), "headerContent" )]
        [DataRow( typeof( VideoWatchComponent ), "footerContent" )]
        public void GetActivityConfiguration_WithLavaInContent_RendersWithoutPersonTokensOrCommands( Type componentType, string settingKey )
        {
            var component = ( LearningActivityComponent ) FormatterServices.GetUninitializedObject( componentType );
            var content = GetStructuredContent( "{{ Greeting }} {{ 'now' | RenderLimits }}" );
            var componentData = ContentSettingKeys.ToDictionary( key => key, key => content );

            var configuration = component.GetActivityConfiguration( new LearningClassActivity(), componentData, PresentedFor.Student, null, new TestRequestContext() );

            StringAssert.Contains( configuration[settingKey], "Hello tokens=False commands=[]" );
            Assert.IsTrue( PersonTokenScope.IsTokenAllowed( 1 ), "The restriction should end when the content has rendered." );
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Reports the limits that are in effect while a template renders.
        /// </summary>
        /// <param name="context">The context of the template that is rendering.</param>
        /// <param name="input">Not used, but every filter needs an input.</param>
        /// <returns>Whether person tokens are allowed and which Lava commands are enabled.</returns>
        public static string RenderLimits( ILavaRenderContext context, object input )
        {
            return $"tokens={PersonTokenScope.IsTokenAllowed( 1 )} commands=[{string.Join( ",", context.GetEnabledCommands() )}]";
        }

        private static string GetStructuredContent( string text )
        {
            return new JObject
            {
                ["blocks"] = new JArray
                {
                    new JObject
                    {
                        ["type"] = "paragraph",
                        ["data"] = new JObject { ["text"] = text }
                    }
                }
            }.ToString();
        }

        #endregion

        #region Support Classes

        private class TestRequestContext : RockRequestContext
        {
            public override Dictionary<string, object> GetCommonMergeFields( Person currentPersonOverride = null, CommonMergeFieldsOptions options = null )
            {
                return new Dictionary<string, object> { ["Greeting"] = "Hello" };
            }
        }

        #endregion
    }
}
