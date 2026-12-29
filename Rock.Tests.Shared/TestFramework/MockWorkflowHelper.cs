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

using Rock.Data;
using Rock.Model;
using Rock.Web.Cache;
using Rock.Workflow;

namespace Rock.Tests.Shared.TestFramework;

/// <summary>
/// Helper methods for testing workflow actions with a mocked database.
/// </summary>
public static class MockWorkflowHelper
{
    /// <summary>
    /// Creates the <see cref="WorkflowAction"/> that is passed to the Execute
    /// method of an action component. It belongs to a new workflow that has not
    /// been saved, which is available from <c>action.Activity.Workflow</c>.
    /// </summary>
    /// <typeparam name="TComponent">The type of action component that will be executed.</typeparam>
    /// <param name="rockContext">The mocked context to add the action settings and workflow attributes to.</param>
    /// <param name="options">The options that describe the action settings and workflow, or <c>null</c> for default settings.</param>
    /// <returns>A new instance of <see cref="WorkflowAction"/>.</returns>
    public static WorkflowAction CreateAction<TComponent>( RockContext rockContext, MockWorkflowActionOptions options = null )
        where TComponent : ActionComponent
    {
        options = options ?? new MockWorkflowActionOptions();

        var workflow = CreateWorkflow( rockContext, options );
        var actionType = CreateActionType( rockContext, typeof( TComponent ), workflow, options );

        return new WorkflowAction
        {
            ActionType = actionType,
            ActionTypeId = actionType.Id,
            Activity = new WorkflowActivity
            {
                Workflow = workflow,
                Attributes = new Dictionary<string, AttributeCache>(),
                AttributeValues = new Dictionary<string, AttributeValueCache>()
            }
        };
    }

    /// <summary>
    /// Creates the workflow and its attributes.
    /// </summary>
    /// <param name="rockContext">The mocked context to add the attributes to.</param>
    /// <param name="options">The options that describe the workflow.</param>
    /// <returns>A new instance of <see cref="Rock.Model.Workflow"/>.</returns>
    private static Rock.Model.Workflow CreateWorkflow( RockContext rockContext, MockWorkflowActionOptions options )
    {
        var textFieldType = GetOrCreateFieldType( rockContext, SystemGuid.FieldType.TEXT, "Text", typeof( Field.Types.TextFieldType ) );

        // An action compares the field type of a workflow attribute to these
        // when it reads the value, and fails if they do not exist.
        GetOrCreateFieldType( rockContext, SystemGuid.FieldType.ENCRYPTED_TEXT, "Encrypted Text", typeof( Field.Types.EncryptedTextFieldType ) );
        GetOrCreateFieldType( rockContext, SystemGuid.FieldType.SSN, "SSN", typeof( Field.Types.SSNFieldType ) );

        var workflow = new Rock.Model.Workflow
        {
            Name = "Test Workflow",
            Attributes = new Dictionary<string, AttributeCache>(),
            AttributeValues = new Dictionary<string, AttributeValueCache>()
        };

        var workflowEntityTypeId = EntityTypeCache.Get( typeof( Rock.Model.Workflow ), true, rockContext ).Id;

        foreach ( var attributeValue in options.WorkflowAttributeValues ?? new Dictionary<string, string>() )
        {
            var attribute = MockData.CreateAttribute( rockContext, attributeValue.Key, attributeValue.Key, textFieldType.Id, workflowEntityTypeId );

            workflow.Attributes[attribute.Key] = AttributeCache.Get( attribute.Id, rockContext );
            workflow.AttributeValues[attribute.Key] = new AttributeValueCache
            {
                AttributeId = attribute.Id,
                Value = attributeValue.Value
            };
        }

        return workflow;
    }

    /// <summary>
    /// Creates the action type, which holds the settings of the action.
    /// </summary>
    /// <param name="rockContext">The mocked context to add the action type to.</param>
    /// <param name="componentType">The type of action component.</param>
    /// <param name="workflow">The workflow the action belongs to.</param>
    /// <param name="options">The options that describe the settings.</param>
    /// <returns>A new instance of <see cref="WorkflowActionType"/>.</returns>
    private static WorkflowActionType CreateActionType( RockContext rockContext, Type componentType, Rock.Model.Workflow workflow, MockWorkflowActionOptions options )
    {
        var attributeValues = MockBlockHelper.GetDefaultAttributeValues( componentType );

        foreach ( var attributeValue in options.AttributeValues ?? new Dictionary<string, string>() )
        {
            attributeValues[attributeValue.Key] = new AttributeValueCache { Value = attributeValue.Value };
        }

        foreach ( var setting in options.AttributeToWorkflowAttributeMap ?? new Dictionary<string, string>() )
        {
            if ( !workflow.Attributes.TryGetValue( setting.Value, out var attribute ) )
            {
                throw new ArgumentException( $"The '{setting.Key}' setting uses the workflow attribute '{setting.Value}', which is not in {nameof( options.WorkflowAttributeValues )}.", nameof( options ) );
            }

            attributeValues[setting.Key] = new AttributeValueCache { Value = attribute.Guid.ToString() };
        }

        // The action reads its settings from the cache, so the action type must
        // be in the database for the cache to find.
        var actionType = new WorkflowActionType
        {
            Id = MockData.GetNextId<WorkflowActionType>( rockContext ),
            Guid = Guid.NewGuid(),
            Name = componentType.Name,
            // Setting this prevents the attributes from being loaded from the database.
            Attributes = new Dictionary<string, AttributeCache>(),
            AttributeValues = attributeValues
        };

        rockContext.Set<WorkflowActionType>().Add( actionType );

        return actionType;
    }

    /// <summary>
    /// Gets a field type from the mocked database, or adds it if a test has
    /// not already done so.
    /// </summary>
    /// <param name="rockContext">The mocked context.</param>
    /// <param name="guid">The unique identifier of the field type.</param>
    /// <param name="name">The name of the field type.</param>
    /// <param name="type">The class of the field type.</param>
    /// <returns>The <see cref="FieldType"/>.</returns>
    private static FieldType GetOrCreateFieldType( RockContext rockContext, string guid, string name, Type type )
    {
        var fieldTypeGuid = guid.AsGuid();

        return rockContext.Set<FieldType>().FirstOrDefault( ft => ft.Guid == fieldTypeGuid )
            ?? MockData.CreateFieldType( rockContext, fieldTypeGuid, name, type.FullName );
    }
}
