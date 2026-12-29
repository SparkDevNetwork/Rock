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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;

namespace Rock.Tests.Integration.Rest;

/// <summary>
/// Tests that properties copied from a parent record are filled in by Rock
/// after the REST API discards the value a client sent for them.
/// </summary>
[TestClass]
public class NotClientWritablePropertiesTests : DatabaseTestsBase
{
    [TestMethod]
    public void ClearValues_OnNewRegistrant_StoresTemplateOfRegistration()
    {
        using var rockContext = new RockContext();

        var registration = CreateRegistration( rockContext );
        var otherRegistration = CreateRegistration( rockContext );
        var registrant = new RegistrationRegistrant
        {
            RegistrationId = registration.Id,
            RegistrationTemplateId = otherRegistration.RegistrationTemplateId.Value
        };

        new RegistrationRegistrantService( rockContext ).Add( registrant );
        NotClientWritableAttribute.ClearValues( rockContext, registrant, typeof( RegistrationRegistrant ) );
        rockContext.SaveChanges();

        Assert.AreEqual( registration.RegistrationTemplateId, GetStoredTemplateId( registrant.Id ) );
    }

    [TestMethod]
    public void RestoreOriginalValues_OnRegistrant_KeepsStoredTemplate()
    {
        using var rockContext = new RockContext();

        var registration = CreateRegistration( rockContext );
        var registrant = CreateRegistrant( rockContext, registration );

        registrant.RegistrationTemplateId = 0;
        NotClientWritableAttribute.RestoreOriginalValues( rockContext, registrant, typeof( RegistrationRegistrant ) );
        rockContext.SaveChanges();

        Assert.AreEqual( registration.RegistrationTemplateId, GetStoredTemplateId( registrant.Id ) );
    }

    [TestMethod]
    public void ChangingRegistration_OnRegistrant_UpdatesTemplate()
    {
        using var rockContext = new RockContext();

        var registrant = CreateRegistrant( rockContext, CreateRegistration( rockContext ) );
        var newRegistration = CreateRegistration( rockContext );

        registrant.RegistrationId = newRegistration.Id;
        rockContext.SaveChanges();

        Assert.AreEqual( newRegistration.RegistrationTemplateId, GetStoredTemplateId( registrant.Id ) );
    }

    [TestMethod]
    public void ChangingMatrix_OnMatrixItem_UpdatesTemplate()
    {
        using var rockContext = new RockContext();

        var newMatrix = CreateMatrix( rockContext );
        var item = new AttributeMatrixItem { AttributeMatrixId = CreateMatrix( rockContext ).Id };
        new AttributeMatrixItemService( rockContext ).Add( item );
        rockContext.SaveChanges();

        item.AttributeMatrixId = newMatrix.Id;
        rockContext.SaveChanges();

        using var checkContext = new RockContext();
        Assert.AreEqual( newMatrix.AttributeMatrixTemplateId, new AttributeMatrixItemService( checkContext ).Get( item.Id ).AttributeMatrixTemplateId );
    }

    /// <summary>
    /// Creates a registration that has its own instance and template.
    /// </summary>
    /// <param name="rockContext">The context to save with.</param>
    /// <returns>The saved registration.</returns>
    private static Registration CreateRegistration( RockContext rockContext )
    {
        var template = new RegistrationTemplate { Name = $"Template {Guid.NewGuid()}", Description = string.Empty, IsActive = true };
        new RegistrationTemplateService( rockContext ).Add( template );
        rockContext.SaveChanges();

        var instance = new RegistrationInstance { Name = "Instance", RegistrationTemplateId = template.Id, IsActive = true };
        new RegistrationInstanceService( rockContext ).Add( instance );
        rockContext.SaveChanges();

        var registration = new Registration { RegistrationInstanceId = instance.Id, FirstName = "Ted", LastName = "Decker" };
        new RegistrationService( rockContext ).Add( registration );
        rockContext.SaveChanges();

        return registration;
    }

    /// <summary>
    /// Creates a registrant on the registration.
    /// </summary>
    /// <param name="rockContext">The context to save with.</param>
    /// <param name="registration">The registration to add the registrant to.</param>
    /// <returns>The saved registrant.</returns>
    private static RegistrationRegistrant CreateRegistrant( RockContext rockContext, Registration registration )
    {
        var registrant = new RegistrationRegistrant { RegistrationId = registration.Id };
        new RegistrationRegistrantService( rockContext ).Add( registrant );
        rockContext.SaveChanges();

        return registrant;
    }

    /// <summary>
    /// Creates an attribute matrix that has its own template.
    /// </summary>
    /// <param name="rockContext">The context to save with.</param>
    /// <returns>The saved matrix.</returns>
    private static AttributeMatrix CreateMatrix( RockContext rockContext )
    {
        var template = new AttributeMatrixTemplate { Name = $"Matrix {Guid.NewGuid()}", IsActive = true };
        new AttributeMatrixTemplateService( rockContext ).Add( template );
        rockContext.SaveChanges();

        var matrix = new AttributeMatrix { AttributeMatrixTemplateId = template.Id };
        new AttributeMatrixService( rockContext ).Add( matrix );
        rockContext.SaveChanges();

        return matrix;
    }

    /// <summary>
    /// Reads the registration template a registrant has in the database.
    /// </summary>
    /// <param name="registrantId">The registrant identifier.</param>
    /// <returns>The stored registration template identifier.</returns>
    private static int GetStoredTemplateId( int registrantId )
    {
        using var rockContext = new RockContext();

        return new RegistrationRegistrantService( rockContext ).Get( registrantId ).RegistrationTemplateId;
    }
}
