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
using Rock.Field.Types;
using Rock.Tests.Integration.TestFramework;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared;
#if NETFRAMEWORK
using Rock.Web.UI.Controls;
#endif

namespace Rock.Tests.Integration.Core.Field.Types;

/// <summary>
/// Verifies the locations that are saved for drawn points and fences. The
/// results are checked by SQL Server, because that is where a fence with the
/// wrong direction becomes the whole earth except the drawn area.
/// </summary>
[TestClass]
[MethodIgnoreIf( nameof( IsFenceSupported ), GeofenceTestSupport.SkipDetails )]
public class LocationFieldTypeTests : DatabaseTestsBase
{
    [ClassInitialize]
    public static void ClassInitialize( TestContext testContext )
    {
#if NETFRAMEWORK
        SqlServerTypes.Utilities.LoadNativeAssemblies( AppDomain.CurrentDomain.BaseDirectory );
#endif
    }

    [TestMethod]
    public void GetPrivateEditValue_WithPoint_SavesPointOnly()
    {
        var value = new LocationFieldType().GetPrivateEditValue( "POINT(13.4 52.5)".ToJson(), new Dictionary<string, string>() );

        AssertLocation( value, "[GeoFence] IS NULL AND [GeoPoint].Lat = 52.5 AND [GeoPoint].Long = 13.4" );
    }

    [ConditionalTestMethod]
    [DataRow( "Phoenix", "POLYGON((-112.3 33.5, -112.1 33.5, -112.1 33.8, -112.3 33.8, -112.3 33.5))" )]
    [DataRow( "Berlin", "POLYGON((13.2 52.4, 13.6 52.4, 13.6 52.6, 13.2 52.6, 13.2 52.4))" )]
    [DataRow( "Sydney", "POLYGON((151.1 -33.9, 151.3 -33.9, 151.3 -33.7, 151.1 -33.7, 151.1 -33.9))" )]
    [DataRow( "Sao Paulo", "POLYGON((-46.8 -23.7, -46.5 -23.7, -46.5 -23.5, -46.8 -23.5, -46.8 -23.7))" )]
    [DataRow( "London, across the prime meridian", "POLYGON((-0.2 51.4, 0.1 51.4, 0.1 51.6, -0.2 51.6, -0.2 51.4))" )]
    [DataRow( "Kenya, across the equator", "POLYGON((36.7 -0.2, 36.9 -0.2, 36.9 0.1, 36.7 0.1, 36.7 -0.2))" )]
    [DataRow( "Fiji, across the 180 degree line", "POLYGON((179.8 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2))" )]
    public void GetPrivateEditValue_WithPolygon_SavesFenceOnly( string description, string fenceText )
    {
        var fieldType = new LocationFieldType();
        var value = fieldType.GetPrivateEditValue( fenceText.ToJson(), new Dictionary<string, string>() );

        AssertSavedFence( value, fenceText );

        // The same fence must find the location that was just saved.
        Assert.AreEqual( value, fieldType.GetPrivateEditValue( fenceText.ToJson(), new Dictionary<string, string>() ), description );
    }

#if NETFRAMEWORK
    /// <summary>
    /// GeoPicker does not exist on .NET, so only .NET Framework can run this.
    /// </summary>
    [ConditionalTestMethod]
    [DataRow( "Phoenix, clockwise", "33.5,-112.3|33.8,-112.3|33.8,-112.1|33.5,-112.1|33.5,-112.3", "POLYGON((-112.3 33.5, -112.1 33.5, -112.1 33.8, -112.3 33.8, -112.3 33.5))" )]
    [DataRow( "Phoenix, counter-clockwise", "33.5,-112.3|33.5,-112.1|33.8,-112.1|33.8,-112.3|33.5,-112.3", "POLYGON((-112.3 33.5, -112.1 33.5, -112.1 33.8, -112.3 33.8, -112.3 33.5))" )]
    [DataRow( "Berlin, clockwise", "52.4,13.2|52.6,13.2|52.6,13.6|52.4,13.6|52.4,13.2", "POLYGON((13.2 52.4, 13.6 52.4, 13.6 52.6, 13.2 52.6, 13.2 52.4))" )]
    [DataRow( "Berlin, counter-clockwise", "52.4,13.2|52.4,13.6|52.6,13.6|52.6,13.2|52.4,13.2", "POLYGON((13.2 52.4, 13.6 52.4, 13.6 52.6, 13.2 52.6, 13.2 52.4))" )]
    [DataRow( "Sydney, clockwise", "-33.9,151.1|-33.7,151.1|-33.7,151.3|-33.9,151.3|-33.9,151.1", "POLYGON((151.1 -33.9, 151.3 -33.9, 151.3 -33.7, 151.1 -33.7, 151.1 -33.9))" )]
    [DataRow( "Sydney, counter-clockwise", "-33.9,151.1|-33.9,151.3|-33.7,151.3|-33.7,151.1|-33.9,151.1", "POLYGON((151.1 -33.9, 151.3 -33.9, 151.3 -33.7, 151.1 -33.7, 151.1 -33.9))" )]
    [DataRow( "Sao Paulo, clockwise", "-23.7,-46.8|-23.5,-46.8|-23.5,-46.5|-23.7,-46.5|-23.7,-46.8", "POLYGON((-46.8 -23.7, -46.5 -23.7, -46.5 -23.5, -46.8 -23.5, -46.8 -23.7))" )]
    [DataRow( "Sao Paulo, counter-clockwise", "-23.7,-46.8|-23.7,-46.5|-23.5,-46.5|-23.5,-46.8|-23.7,-46.8", "POLYGON((-46.8 -23.7, -46.5 -23.7, -46.5 -23.5, -46.8 -23.5, -46.8 -23.7))" )]
    [DataRow( "London, across the prime meridian, clockwise", "51.4,-0.2|51.6,-0.2|51.6,0.1|51.4,0.1|51.4,-0.2", "POLYGON((-0.2 51.4, 0.1 51.4, 0.1 51.6, -0.2 51.6, -0.2 51.4))" )]
    [DataRow( "London, across the prime meridian, counter-clockwise", "51.4,-0.2|51.4,0.1|51.6,0.1|51.6,-0.2|51.4,-0.2", "POLYGON((-0.2 51.4, 0.1 51.4, 0.1 51.6, -0.2 51.6, -0.2 51.4))" )]
    [DataRow( "Kenya, across the equator, clockwise", "-0.2,36.7|0.1,36.7|0.1,36.9|-0.2,36.9|-0.2,36.7", "POLYGON((36.7 -0.2, 36.9 -0.2, 36.9 0.1, 36.7 0.1, 36.7 -0.2))" )]
    [DataRow( "Kenya, across the equator, counter-clockwise", "-0.2,36.7|-0.2,36.9|0.1,36.9|0.1,36.7|-0.2,36.7", "POLYGON((36.7 -0.2, 36.9 -0.2, 36.9 0.1, 36.7 0.1, 36.7 -0.2))" )]
    [DataRow( "Fiji, across the 180 degree line, clockwise", "-17.2,179.8|-16.7,179.8|-16.7,-179.9|-17.2,-179.9|-17.2,179.8", "POLYGON((179.8 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2))" )]
    [DataRow( "Fiji, across the 180 degree line, counter-clockwise", "-17.2,179.8|-17.2,-179.9|-16.7,-179.9|-16.7,179.8|-17.2,179.8", "POLYGON((179.8 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2))" )]
    public void GetPrivateEditValue_WithFenceFromGeoPicker_SavesDrawnArea( string description, string drawnPath, string expectedText )
    {
        var fenceText = GeoPicker.ConvertPolyToWellKnownText( drawnPath );
        var value = new LocationFieldType().GetPrivateEditValue( fenceText.ToJson(), new Dictionary<string, string>() );

        AssertSavedFence( value, expectedText );
    }
#endif

    /// <summary>
    /// Used by <see cref="MethodIgnoreIfAttribute"/>.
    /// </summary>
    private static bool IsFenceSupported()
    {
        return GeofenceTestSupport.IsSupported;
    }

    /// <summary>
    /// Asserts that the location has only a fence, and that SQL Server sees it
    /// as the expected area. All of the test fences are under 10,000 square km.
    /// </summary>
    private static void AssertSavedFence( string locationGuid, string expectedText )
    {
        AssertLocation( locationGuid, $@"[GeoPoint] IS NULL
    AND [GeoFence].STArea() < 10000000000
    AND [GeoFence].STEquals( geography::STGeomFromText( '{expectedText}', 4326 ) ) = 1" );
    }

    private static void AssertLocation( string locationGuid, string condition )
    {
        Assert.IsNotNull( locationGuid.AsGuidOrNull(), $"Expected the Guid of a location but got '{locationGuid}'." );

        using var rockContext = RockApp.Current.CreateRockContext();
        var matches = rockContext.Database
            .SqlQuery<int>( $"SELECT [Id] FROM [Location] WHERE [Guid] = '{locationGuid}' AND {condition}" )
            .ToList();

        Assert.HasCount( 1, matches, $"The location was not saved as expected. Condition: {condition}" );
    }
}
