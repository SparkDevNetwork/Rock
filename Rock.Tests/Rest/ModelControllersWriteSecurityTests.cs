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
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Security;

namespace Rock.Tests.Rest;

/// <summary>
/// Tests that every write action on a generated v2 model controller accepts
/// the same rights, so a caller who can create a record with unrestricted
/// write can also patch and delete it.
/// </summary>
/// <remarks>
/// The controllers are read by reflection because they derive from a Web
/// API type that this project does not reference directly.
/// </remarks>
[TestClass]
public class ModelControllersWriteSecurityTests
{
    private const string SecuredAttributeName = "Rock.Rest.Filters.SecuredAttribute";

    private static readonly string[] _writeActionNames = new[] { "PostItem", "PutItem", "PatchItem", "DeleteItem", "PatchAttributeValues" };

    /// <summary>
    /// These controllers have a hand-written create action that intentionally uses different rights.
    /// </summary>
    private static readonly string[] _customPostItemControllers = new[] { "EventItemsController", "PeopleController" };

    [TestMethod]
    public void WriteActions_AcceptUnrestrictedWrite()
    {
        var actions = GetWriteActions();

        // Guard against the names changing, which would leave nothing to check.
        foreach ( var name in _writeActionNames )
        {
            Assert.IsTrue( actions.Any( a => a.Name == name ), $"No {name} actions were found." );
        }

        var failures = actions
            .Where( a => !GetSecurityActions( a ).Contains( Authorization.EXECUTE_UNRESTRICTED_WRITE ) )
            .Select( a => $"{a.DeclaringType.Name}.{a.Name}" )
            .ToList();

        Assert.IsFalse( failures.Any(), $"{failures.Count} actions do not accept unrestricted write: {string.Join( ", ", failures.Take( 10 ) )}" );
    }

    [TestMethod]
    public void WriteActions_AcceptSameRightsWithinEachController()
    {
        var failures = GetWriteActions()
            .Where( a => a.Name != "PostItem" || !_customPostItemControllers.Contains( a.DeclaringType.Name ) )
            .GroupBy( a => a.DeclaringType )
            .Where( g => g.Select( a => string.Join( ",", GetSecurityActions( a ).OrderBy( s => s ) ) ).Distinct().Count() > 1 )
            .Select( g => g.Key.Name )
            .ToList();

        Assert.IsFalse( failures.Any(), $"{failures.Count} controllers have write actions with different rights: {string.Join( ", ", failures.Take( 10 ) )}" );
    }

    /// <summary>
    /// Gets the standard write actions of every v2 model controller.
    /// </summary>
    /// <returns>The methods that handle the write actions.</returns>
    private static List<MethodInfo> GetWriteActions()
    {
        return Assembly.Load( "Rock.Rest" )
            .GetTypes()
            .Where( t => t.Namespace == "Rock.Rest.v2.Models" && t.Name.EndsWith( "Controller" ) )
            .SelectMany( t => t.GetMethods( BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly ) )
            .Where( m => _writeActionNames.Contains( m.Name ) )
            .ToList();
    }

    /// <summary>
    /// Gets the rights that allow a caller to use the action.
    /// </summary>
    /// <param name="action">The method that handles the action.</param>
    /// <returns>The names of the rights.</returns>
    private static IReadOnlyCollection<string> GetSecurityActions( MethodInfo action )
    {
        var securedAttribute = action.GetCustomAttributes( false )
            .FirstOrDefault( a => a.GetType().FullName == SecuredAttributeName );

        Assert.IsNotNull( securedAttribute, $"{action.DeclaringType.Name}.{action.Name} is missing Secured." );

        return ( IReadOnlyCollection<string> ) securedAttribute.GetType().GetProperty( "SecurityActions" ).GetValue( securedAttribute );
    }
}
