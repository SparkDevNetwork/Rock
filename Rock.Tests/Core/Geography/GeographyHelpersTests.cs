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
#if NET
using System;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Core.Geography;
using Rock.Model;

namespace Rock.Tests.Core.Geography;

/// <summary>
/// Tests the geography helpers that only exist on .NET.
/// </summary>
[TestClass]
public class GeographyHelpersTests
{
    /// <summary>
    /// The expected values are the geodesic distances, which is what SQL Server
    /// returns. The formula may be off by up to half a percent.
    /// </summary>
    [TestMethod]
    [DataRow( 0, 0, 1, 0, 110574 )]
    [DataRow( 0, 0, 0, 1, 111320 )]
    [DataRow( 0, 179.5, 0, -179.5, 111320 )]
    [DataRow( 60, 10, 60, 11, 55800 )]
    [DataRow( 33.4484, -112.074, 33.4484, -112.074, 0 )]
    public void GetDistanceInMeters_ReturnsMeters( double latitude1, double longitude1, double latitude2, double longitude2, double expectedMeters )
    {
        var origin = Location.GetGeoPoint( latitude1, longitude1 );
        var destination = Location.GetGeoPoint( latitude2, longitude2 );

        Assert.AreEqual( expectedMeters, GeographyHelpers.GetDistanceInMeters( origin, destination ), ( expectedMeters * 0.006 ) + 0.001 );
    }

    [TestMethod]
    public void ParsePoint_SetsCoordinateSystem()
    {
        var point = GeographyHelpers.ParsePoint( "POINT(-112.2 33.7)" );

        Assert.AreEqual( 4326, point.SRID );
        Assert.AreEqual( -112.2, point.X );
        Assert.AreEqual( 33.7, point.Y );
    }

    [TestMethod]
    [DataRow( "POLYGON((-112 33, -111 33, -111 34, -112 34, -112 33))" )]
    [DataRow( "POLYGON((-112 33, -112 34, -111 34, -111 33, -112 33))" )]
    public void ParsePolygon_SetsCoordinateSystemAndDirection( string wellKnownText )
    {
        var polygon = GeographyHelpers.ParsePolygon( wellKnownText );

        Assert.AreEqual( 4326, polygon.SRID );
        Assert.IsTrue( polygon.Shell.IsCCW );
        Assert.AreEqual( 1, polygon.Area );
    }

    [TestMethod]
    public void Parse_WithOtherShape_Throws()
    {
        Assert.ThrowsExactly<FormatException>( () => GeographyHelpers.ParsePoint( "LINESTRING(0 0, 1 1)" ) );
        Assert.ThrowsExactly<FormatException>( () => GeographyHelpers.ParsePolygon( "POINT(-112.2 33.7)" ) );
    }

    [TestMethod]
    public void PrepareForDatabase_KeepsExistingCoordinateSystem()
    {
        var point = new NetTopologySuite.Geometries.Point( 1, 2 ) { SRID = 4269 };

        Assert.AreEqual( 4269, GeographyHelpers.PrepareForDatabase( point ).SRID );
    }
}
#endif
