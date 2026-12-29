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

#if REVIEW_NETFRAMEWORK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Web.Http;
using System.Web.Http.Controllers;
using System.Web.Http.Description;
using System.Web.Http.ModelBinding;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Model;
using Rock.Rest.Swagger;
using Rock.Rest.Utility;
using Rock.Rest.v2.Models;

using Swashbuckle.Swagger;

namespace Rock.Tests.Rest;

/// <summary>
/// Tests that the v2 People POST endpoint reads and documents the phone numbers
/// of the person, and that nothing else accepts related records.
/// </summary>
[TestClass]
public class IncludeRelatedRecordsAttributeTests
{
    private const string PersonSchemaId = "Rock.Model.Person";

    private const string RequiredPersonJson = @"""isSystem"":false,""gender"":0,""emailPreference"":0,""communicationPreference"":0";

    #region Reading

    [TestMethod]
    public async Task PostItem_ReadsPhoneNumberWithOnlyNumberAndType()
    {
        var (person, modelState) = await ReadPersonAsync( "PostItem", @"""phoneNumbers"":[{""number"":""6025550142"",""numberTypeValueId"":12}]" );

        Assert.IsTrue( modelState.IsValid );
        Assert.HasCount( 1, person.PhoneNumbers );
        Assert.AreEqual( "6025550142", person.PhoneNumbers.First().Number );
        Assert.AreEqual( 12, person.PhoneNumbers.First().NumberTypeValueId );
        Assert.IsFalse( person.PhoneNumbers.First().IsMessagingEnabled );
    }

    [TestMethod]
    public async Task PostItem_RejectsPhoneNumberWithoutNumber()
    {
        var (_, modelState) = await ReadPersonAsync( "PostItem", @"""phoneNumbers"":[{""numberTypeValueId"":12}]" );

        Assert.IsFalse( modelState.IsValid );
    }

    [TestMethod]
    public async Task PostItem_IgnoresOtherRelatedRecords()
    {
        var (person, modelState) = await ReadPersonAsync( "PostItem", @"
            ""users"":[{""userName"":""intruder""}],
            ""members"":[{""groupId"":2}],
            ""aliases"":[{""aliasPersonId"":1}],
            ""photo"":{""fileName"":""a.png""},
            ""phoneNumbers"":[{""number"":""6025550142"",""person"":{""lastName"":""Nested""},""numberTypeValue"":{""value"":""Nested""}}]" );

        Assert.IsTrue( modelState.IsValid );
        Assert.IsEmpty( person.Users );
        Assert.IsEmpty( person.Members );
        Assert.IsEmpty( person.Aliases );
        Assert.IsNull( person.Photo );
        Assert.HasCount( 1, person.PhoneNumbers );
        Assert.IsNull( person.PhoneNumbers.First().Person );
        Assert.IsNull( person.PhoneNumbers.First().NumberTypeValue );
    }

    [TestMethod]
    public async Task PutItem_StillIgnoresPhoneNumbers()
    {
        var (person, modelState) = await ReadPersonAsync( "PutItem", @"""phoneNumbers"":[{""number"":""6025550142""}]" );

        Assert.IsTrue( modelState.IsValid );
        Assert.IsEmpty( person.PhoneNumbers );
    }

    #endregion

    #region Swagger

    [TestMethod]
    public void PostItemSchema_IncludesPhoneNumbers()
    {
        var (bodyRef, registry) = GetBodySchema( "PostItem" );

        Assert.AreEqual( "#/definitions/Rock.Model.PersonWithPhoneNumbers", bodyRef );

        var body = registry.Definitions["Rock.Model.PersonWithPhoneNumbers"];
        Assert.AreEqual( "#/definitions/Rock.Model.PersonPhoneNumber", body.properties["phoneNumbers"].items.@ref );
        Assert.IsTrue( body.properties.ContainsKey( "lastName" ) );
        Assert.IsFalse( body.properties.ContainsKey( "users" ) );
        CollectionAssert.AreEqual( new[] { "number" }, registry.Definitions["Rock.Model.PersonPhoneNumber"].required.ToArray() );
    }

    [TestMethod]
    public void PostItemSchema_DoesNotChangeTheModelSchemas()
    {
        var (_, registry) = GetBodySchema( "PostItem" );

        Assert.IsFalse( registry.Definitions[PersonSchemaId].properties.ContainsKey( "phoneNumbers" ) );
        Assert.Contains( "personId", registry.Definitions["Rock.Model.PhoneNumber"].required );
    }

    [TestMethod]
    public void PutItemSchema_IsThePersonModel()
    {
        Assert.AreEqual( $"#/definitions/{PersonSchemaId}", GetBodySchema( "PutItem" ).BodyRef );
    }

    #endregion

    #region Support Methods

    /// <summary>
    /// Reads a request body the way the v2 API does for an action.
    /// </summary>
    /// <param name="actionName">The name of the action on the v2 people controller.</param>
    /// <param name="json">The JSON properties to send besides those a person requires.</param>
    /// <returns>The person that is passed to the action and any errors found in the body.</returns>
    private static async Task<(Person Person, ModelStateDictionary ModelState)> ReadPersonAsync( string actionName, string json )
    {
        using var config = new HttpConfiguration();
        config.Formatters.Insert( 0, new ApiPickerJsonMediaTypeFormatter() );

        var action = GetAction( config, actionName );
        var request = new HttpRequestMessage( HttpMethod.Post, "http://localhost/api/v2/models/people" )
        {
            Content = new StringContent( $"{{{RequiredPersonJson},{json}}}", Encoding.UTF8, "application/json" )
        };
        request.SetConfiguration( config );

        var actionContext = new HttpActionContext( new HttpControllerContext { Configuration = config, Request = request }, action );
        var binding = new RockActionValueBinder().GetBinding( action ).ParameterBindings.Single( b => b.Descriptor.ParameterName == "value" );

        await binding.ExecuteBindingAsync( config.Services.GetModelMetadataProvider(), actionContext, default );

        return (( Person ) actionContext.ActionArguments["value"], actionContext.ModelState);
    }

    /// <summary>
    /// Runs the v2 operation filter for an action.
    /// </summary>
    /// <param name="actionName">The name of the action on the v2 people controller.</param>
    /// <returns>The reference to the schema of the body and the registry that holds the schemas.</returns>
    private static (string BodyRef, SchemaRegistry Registry) GetBodySchema( string actionName )
    {
        using var config = new HttpConfiguration();
        var action = GetAction( config, actionName );
        var registry = new SchemaRegistry(
            ApiPickerJsonMediaTypeFormatter.CreateV2Formatter().SerializerSettings,
            new Dictionary<Type, Func<Schema>>(),
            new ISchemaFilter[] { new RockV2SchemaFilter() },
            new IModelFilter[0],
            false,
            t => t.FullName,
            false,
            false,
            true );

        var body = new Parameter { name = "value", @in = "body", schema = registry.GetOrRegister( typeof( Person ) ) };
        var operation = new Operation
        {
            parameters = new List<Parameter> { body },
            responses = new Dictionary<string, Response>()
        };
        var apiDescription = new ApiDescription
        {
            ActionDescriptor = action,
            HttpMethod = HttpMethod.Post,
            RelativePath = "api/v2/models/people"
        };

        foreach ( var parameter in action.GetParameters() )
        {
            apiDescription.ParameterDescriptions.Add( new ApiParameterDescription { Name = parameter.ParameterName, ParameterDescriptor = parameter } );
        }

        new RockV2OperationFilter().Apply( operation, registry, apiDescription );

        return (body.schema.@ref, registry);
    }

    /// <summary>
    /// Gets the descriptor of an action on the v2 people controller.
    /// </summary>
    /// <param name="config">The configuration to use.</param>
    /// <param name="actionName">The name of the action.</param>
    /// <returns>The action descriptor.</returns>
    private static ReflectedHttpActionDescriptor GetAction( HttpConfiguration config, string actionName )
    {
        var controller = new HttpControllerDescriptor( config, "People", typeof( PeopleController ) );

        return new ReflectedHttpActionDescriptor( controller, typeof( PeopleController ).GetMethod( actionName ) );
    }

    #endregion
}
#endif
