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

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Shared.TestFramework;
using Rock.Workflow;

namespace Rock.Tests.TestFramework
{
    /// <summary>
    /// Tests for <see cref="MockWorkflowHelper"/>.
    /// </summary>
    [TestClass]
    public class MockWorkflowHelperTests
    {
        [TestMethod]
        public void CreateAction_WithoutOptions_UsesDefaultSettings()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var rockContext = RockApp.Current.CreateRockContext();

                var action = MockWorkflowHelper.CreateAction<GreetingAction>( rockContext );

                Assert.AreEqual( "Hello", ActionComponent.GetActionAttributeValue( action, "Greeting" ) );
            }
        }

        [TestMethod]
        public void CreateAction_WithNullDictionaries_UsesDefaultSettings()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var rockContext = RockApp.Current.CreateRockContext();

                var action = MockWorkflowHelper.CreateAction<GreetingAction>( rockContext, new MockWorkflowActionOptions
                {
                    AttributeValues = null,
                    WorkflowAttributeValues = null,
                    AttributeToWorkflowAttributeMap = null
                } );

                Assert.AreEqual( "Hello", ActionComponent.GetActionAttributeValue( action, "Greeting" ) );
            }
        }

        [TestMethod]
        public void CreateAction_WithWorkflowAttributes_CanReadAndStoreValues()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var rockContext = RockApp.Current.CreateRockContext();

                var action = MockWorkflowHelper.CreateAction<GreetingAction>( rockContext, new MockWorkflowActionOptions
                {
                    AttributeValues = new Dictionary<string, string> { ["Greeting"] = "Welcome" },
                    WorkflowAttributeValues = new Dictionary<string, string> { ["FirstName"] = "Ted", ["Message"] = "" },
                    AttributeToWorkflowAttributeMap = new Dictionary<string, string> { ["Name"] = "FirstName", ["Result"] = "Message" }
                } );

                var isSuccess = new GreetingAction().Execute( rockContext, action, null, out _ );

                Assert.IsTrue( isSuccess );
                Assert.AreEqual( "Welcome Ted", action.Activity.Workflow.GetAttributeValue( "Message" ) );
            }
        }

        [TestMethod]
        public void CreateAction_CalledTwice_KeepsSettingsSeparate()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var rockContext = RockApp.Current.CreateRockContext();

                var firstAction = MockWorkflowHelper.CreateAction<GreetingAction>( rockContext );
                var secondAction = MockWorkflowHelper.CreateAction<GreetingAction>( rockContext, new MockWorkflowActionOptions
                {
                    AttributeValues = new Dictionary<string, string> { ["Greeting"] = "Welcome" }
                } );

                Assert.AreEqual( "Hello", ActionComponent.GetActionAttributeValue( firstAction, "Greeting" ) );
                Assert.AreEqual( "Welcome", ActionComponent.GetActionAttributeValue( secondAction, "Greeting" ) );
            }
        }

        [TestMethod]
        public void CreateAction_WithUnknownWorkflowAttribute_ThrowsException()
        {
            using ( TestHelper.CreateScopedRockApp() )
            {
                var rockContext = RockApp.Current.CreateRockContext();

                Assert.ThrowsExactly<ArgumentException>( () => MockWorkflowHelper.CreateAction<GreetingAction>( rockContext, new MockWorkflowActionOptions
                {
                    AttributeToWorkflowAttributeMap = new Dictionary<string, string> { ["Name"] = "Missing" }
                } ) );
            }
        }

        /// <summary>
        /// An action that stores a greeting in a workflow attribute.
        /// </summary>
        [TextField( "Greeting", Key = "Greeting", DefaultValue = "Hello" )]
        [WorkflowAttribute( "Name", Key = "Name" )]
        [WorkflowAttribute( "Result", Key = "Result" )]
        private class GreetingAction : ActionComponent
        {
            public override bool Execute( RockContext rockContext, WorkflowAction action, object entity, out List<string> errorMessages )
            {
                errorMessages = new List<string>();

                var message = $"{GetAttributeValue( action, "Greeting" )} {GetAttributeValue( action, "Name", true )}";
                SetWorkflowAttributeValue( action, "Result", message );

                return true;
            }
        }
    }
}
