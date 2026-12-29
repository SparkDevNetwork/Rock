using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Tests.Shared.TestFramework;
using Rock.Workflow.Action;

namespace Rock.Tests.Core.Workflow.Action
{
    [TestClass]
    [TestCategory( "Core.Workflow" )]
    public class BackgroundCheckRequestTests
    {
        [TestMethod]
        public void CanBeInstantiated()
        {
            Assert.IsNotNull( new BackgroundCheckRequest() );
        }

        [TestMethod]
        public void HasExecuteMethod()
        {
            var BackgroundAction = new BackgroundCheckRequest();
            Assert.IsTrue( BackgroundAction.GetType().GetMethod( "Execute" ) != null );
        }

        [TestMethod]
        public void Execute_WithoutProvider_FailsWithInvalidGuidError()
        {
            using var app = TestHelper.CreateScopedRockApp();
            var rockContext = app.App.CreateRockContext();
            var action = MockWorkflowHelper.CreateAction<BackgroundCheckRequest>( rockContext );

            var result = new BackgroundCheckRequest().Execute( rockContext, action, null, out var errors );

            Assert.IsFalse( result );
            Assert.ContainsSingle( errors );
            Assert.AreEqual( "Invalid Background Check Provider Guid!", errors[0] );
        }

        [TestMethod]
        public void Execute_WithUnknownProvider_FailsWithInvalidProviderError()
        {
            using var app = TestHelper.CreateScopedRockApp();
            var rockContext = app.App.CreateRockContext();
            var action = MockWorkflowHelper.CreateAction<BackgroundCheckRequest>( rockContext, new MockWorkflowActionOptions
            {
                AttributeValues = new Dictionary<string, string>
                {
                    ["Provider"] = "5D9E1A5C-0B0E-4C55-9A53-2A6B7C1F4E80"
                }
            } );

            var result = new BackgroundCheckRequest().Execute( rockContext, action, null, out var errors );

            Assert.IsFalse( result );
            Assert.ContainsSingle( errors );
            Assert.AreEqual( "Invalid Background Check Provider!", errors[0] );
        }
    }
}
