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
using System.Linq.Expressions;

#if NETFRAMEWORK
using System.Data.Entity.Spatial;
#endif

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Core.Geography.Classes;
using Rock.Data;
using Rock.Field.Types;
using Rock.Model;
using Rock.Reporting;
using Rock.Tests.Integration.Reporting.DataFilter;
using Rock.Tests.Integration.TestFramework;
using Rock.Tests.Shared;
using Rock.Web.Cache;

using GroupDistanceFromFilter = Rock.Reporting.DataFilter.Group.DistanceFromFilter;
using GroupDistanceFromSelect = Rock.Reporting.DataSelect.Group.DistanceFromSelect;
using InLocationGeofenceFilter = Rock.Reporting.DataFilter.Person.InLocationGeofenceFilter;
using PersonDistanceFromFilter = Rock.Reporting.DataFilter.Person.DistanceFromFilter;
using PersonDistanceFromSelect = Rock.Reporting.DataSelect.Person.DistanceFromSelect;

namespace Rock.Tests.Integration.Core.Model;

/// <summary>
/// Verifies that geography values are saved, read and compared the same way on
/// both frameworks. The expected values come from SQL Server itself, because
/// the framework libraries are what is being tested.
/// </summary>
[TestClass]
[MethodIgnoreIf( nameof( IsFenceSupported ), GeofenceTestSupport.SkipDetails )]
public class GeographyTests : DataFilterTestBase
{
    private const string PointText = "POINT(-112.20765 33.70836)";

    private const string FenceText = "POLYGON((-112.3 33.5, -112.0 33.5, -112.0 33.8, -112.3 33.8, -112.3 33.5))";

    /// <summary>
    /// The same area as <see cref="FenceText"/>, drawn in the other direction.
    /// </summary>
    private const string ClockwiseFenceText = "POLYGON((-112.3 33.5, -112.3 33.8, -112.0 33.8, -112.0 33.5, -112.3 33.5))";

    /// <summary>
    /// A fence in Berlin that covers everything on earth except the drawn area.
    /// </summary>
    private const string InsideOutFenceText = "POLYGON((13.2 52.4, 13.2 52.6, 13.6 52.6, 13.6 52.4, 13.2 52.4))";

    /// <summary>
    /// A fence in Fiji that crosses the 180 degree line. Its lines cross each
    /// other when the longitudes are placed on a flat map.
    /// </summary>
    private const string IrregularDateLineFenceText = "POLYGON((179.8 -17.3, 179.95 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.3))";

    [ClassInitialize]
    public static void ClassInitialize( TestContext testContext )
    {
#if NETFRAMEWORK
        SqlServerTypes.Utilities.LoadNativeAssemblies( AppDomain.CurrentDomain.BaseDirectory );
#endif
    }

    #region Saving

    [TestMethod]
    public void SetLocationPointFromLatLong_SavesValidPoint()
    {
        var location = new Location();
        location.SetLocationPointFromLatLong( 33.70836, -112.20765 );

        AssertSavedPoint( Save( location ) );
    }

    [TestMethod]
    public void GeographyPoint_ToDatabase_SavesValidPoint()
    {
        var location = new Location();
#if NET
        location.GeoPoint = ( NetTopologySuite.Geometries.Point ) new GeographyPoint( 33.70836, -112.20765 ).ToDatabase();
#else
        location.GeoPoint = new GeographyPoint( 33.70836, -112.20765 ).ToDatabase();
#endif

        AssertSavedPoint( Save( location ) );

        Assert.AreEqual( new GeographyPoint( 33.70836, -112.20765 ), GeographyPoint.FromDatabase( location.GeoPoint ) );
    }

    [TestMethod]
    public void GetByGeoPoint_WithNewPoint_SavesItOnce()
    {
        var first = GetByPoint( PointText );
        var second = GetByPoint( PointText );

        AssertSavedPoint( first.Id );
        Assert.AreEqual( first.Id, second.Id );
        Assert.AreEqual( 33.70836, first.Latitude );
        Assert.AreEqual( -112.20765, first.Longitude );
    }

    [ConditionalTestMethod]
    public void GetByGeoFence_WithNewFence_SavesItOnce()
    {
        var first = GetByFence( FenceText );
        var second = GetByFence( FenceText );

        AssertSavedFence( first.Id );
        Assert.AreEqual( first.Id, second.Id );
    }

#if NET
    /// <summary>
    /// .NET Framework saves this as everything on earth except the fence.
    /// </summary>
    [TestMethod]
    public void GetByGeoFence_WithClockwiseFence_SavesDrawnArea()
    {
        var polygon = ( NetTopologySuite.Geometries.Polygon ) new NetTopologySuite.IO.WKTReader().Read( ClockwiseFenceText );
        var location = new LocationService( RockApp.Current.CreateRockContext() ).GetByGeoFence( polygon );

        AssertSavedFence( location.Id );
    }

    /// <summary>
    /// This fence crosses the 180 degree line in Fiji.
    /// </summary>
    [TestMethod]
    [DataRow( "POLYGON((179.8 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2))" )]
    [DataRow( "POLYGON((179.8 -17.2, 179.8 -16.7, -179.9 -16.7, -179.9 -17.2, 179.8 -17.2))" )]
    [DataRow( "POLYGON((-179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2, -179.9 -17.2))" )]
    public void GetByGeoFence_AcrossDateLine_SavesDrawnArea( string fenceText )
    {
        var location = GetByFence( fenceText );

        var squareKilometers = Query<double>( $"SELECT [GeoFence].STArea() / 1000000 FROM [Location] WHERE [Id] = {location.Id}" );

        Assert.AreEqual( 1768, squareKilometers.Single(), 1 );

        // The longitudes must be saved as they were given, the same as on .NET Framework.
        CollectionAssert.AreEquivalent( new[] { 179.8, -179.9 }, location.GeoFenceCoordinates.Select( c => c[1] ).Distinct().ToList() );
    }
#endif

    [TestMethod]
    public void GetGeographySqlParameter_SendsValidPoint()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var parameter = Location.GetGeographySqlParameter( "@Point", 33.70836, -112.20765 );

        var result = rockContext.Database
            .SqlQuery<string>( "SELECT CONCAT( @Point.STSrid, '|', STR( @Point.Lat, 10, 5 ), '|', STR( @Point.Long, 10, 5 ) )", parameter )
            .ToList()
            .Single();

        Assert.AreEqual( "4326|33.70836|-112.20765", result.Replace( " ", string.Empty ) );
    }

    [TestMethod]
    public void LocationFieldType_GetPrivateEditValue_WithPoint_SavesValidPoint()
    {
        var value = new LocationFieldType().GetPrivateEditValue( PointText.ToJson(), new Dictionary<string, string>() );

        AssertSavedPoint( new LocationService( RockApp.Current.CreateRockContext() ).Get( value.AsGuid() ).Id );
    }

    [ConditionalTestMethod]
    public void LocationFieldType_GetPrivateEditValue_WithPolygon_SavesValidFence()
    {
        var value = new LocationFieldType().GetPrivateEditValue( FenceText.ToJson(), new Dictionary<string, string>() );

        AssertSavedFence( new LocationService( RockApp.Current.CreateRockContext() ).Get( value.AsGuid() ).Id );
    }

    [TestMethod]
    public void InteractionSessionLocation_SavesValidPoint()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var sessionLocation = new InteractionSessionLocation
        {
            IpAddress = "192.0.2.1",
            LookupDateTime = RockDateTime.Now,
            GeoPoint = Location.GetGeoPoint( 33.70836, -112.20765 )
        };

        rockContext.Set<InteractionSessionLocation>().Add( sessionLocation );
        rockContext.SaveChanges();

        var matches = Query<int>( $@"
SELECT [Id]
FROM [InteractionSessionLocation]
WHERE [Id] = {sessionLocation.Id}
    AND [GeoPoint].STSrid = 4326
    AND [GeoPoint].STDistance( geography::Point( 33.70836, -112.20765, 4326 ) ) < 0.01" );

        Assert.HasCount( 1, matches );
    }

    /// <summary>
    /// Older versions of Rock saved some fences inside out, and .NET Framework
    /// saves a fence that crosses the 180 degree line in a way that looks
    /// inside out on a flat map. Neither may stop the location from being used.
    /// </summary>
    [ConditionalTestMethod]
    [DataRow( InsideOutFenceText, 510065017 )]
    [DataRow( "POLYGON((179.8 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2))", 1768 )]
    public void Location_WithFenceThatLooksInsideOut_CanBeEdited( string fenceText, int expectedSquareKilometers )
    {
        var locationId = SaveWithSql( fenceText );

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            var location = new LocationService( rockContext ).Get( locationId );

            Assert.HasCount( 5, location.GeoFenceCoordinates );

            location.Name = "Geography Test Location";
            rockContext.SaveChanges();
        }

        // Editing something else must not change the fence.
        var squareKilometers = Query<double>( $"SELECT [GeoFence].STArea() / 1000000 FROM [Location] WHERE [Id] = {locationId} AND [Name] = 'Geography Test Location'" );

        Assert.AreEqual( expectedSquareKilometers, squareKilometers.Single(), 1 );
    }

    /// <summary>
    /// A fence that was loaded must be saved to another location, and used in
    /// a search, exactly as it is.
    /// </summary>
    [ConditionalTestMethod]
    [DataRow( InsideOutFenceText, 510065017 )]
    [DataRow( "POLYGON((179.8 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2))", 1768 )]
    [DataRow( IrregularDateLineFenceText, 1856 )]
    public void Location_WithFenceThatLooksInsideOut_CanBeCopiedAndSearched( string fenceText, int expectedSquareKilometers )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var fence = new LocationService( rockContext ).Get( SaveWithSql( fenceText ) ).GeoFence;

        var copyId = Save( new Location { GeoFence = fence } );
        var squareKilometers = Query<double>( $"SELECT [GeoFence].STArea() / 1000000 FROM [Location] WHERE [Id] = {copyId}" );

        Assert.AreEqual( expectedSquareKilometers, squareKilometers.Single(), 1 );

        // One point is in Berlin, inside the drawn ring of the first fence. The other is in Fiji.
        var berlinId = Save( new Location { GeoPoint = Location.GetGeoPoint( 52.5, 13.4 ) } );
        var fijiId = Save( new Location { GeoPoint = Location.GetGeoPoint( -17, 179.9 ) } );
        var foundIds = new LocationService( rockContext ).Queryable()
            .Where( l => ( l.Id == berlinId || l.Id == fijiId ) && l.GeoPoint.Intersects( fence ) )
            .Select( l => l.Id )
            .ToList();

        // Both fences contain the point in Fiji and not the one in Berlin.
        CollectionAssert.AreEqual( new[] { fijiId }, foundIds );
    }

    /// <summary>
    /// SQL Server can't search a fence that is marked as not valid.
    /// </summary>
    [ConditionalTestMethod]
    public void GetByGeoFence_WithIrregularFenceAcrossDateLine_SavesValidFence()
    {
        var location = GetByFence( IrregularDateLineFenceText );

        Assert.AreEqual( 1, Query<int>( $"SELECT CAST( [GeoFence].STIsValid() AS INT ) FROM [Location] WHERE [Id] = {location.Id}" ).Single() );
        Assert.AreEqual( location.Id, GetByFence( IrregularDateLineFenceText ).Id );
    }

    [ConditionalTestMethod]
    public void Location_WithInsideOutFence_IsCorrectedByDrawnFence()
    {
        var locationId = SaveWithSql( InsideOutFenceText );
        var drawnFence = GetByFence( "POLYGON((13.2 52.4, 13.6 52.4, 13.6 52.6, 13.2 52.6, 13.2 52.4))" ).GeoFence;

        using ( var rockContext = RockApp.Current.CreateRockContext() )
        {
            new LocationService( rockContext ).Get( locationId ).GeoFence = drawnFence;
            rockContext.SaveChanges();
        }

        var squareKilometers = Query<double>( $"SELECT [GeoFence].STArea() / 1000000 FROM [Location] WHERE [Id] = {locationId}" );

        Assert.AreEqual( 604.5, squareKilometers.Single(), 1 );
    }

    #endregion

    #region Reading

    [ConditionalTestMethod]
    public void Location_WithFence_ReturnsLatitudeFirst()
    {
        var location = GetByFence( FenceText );

        Assert.HasCount( 5, location.GeoFenceCoordinates );
        CollectionAssert.AreEqual( new[] { 33.5, -112.3 }, location.GeoFenceCoordinates[0] );
        CollectionAssert.AreEqual( new[] { 33.5, -112.0 }, location.GeoFenceCoordinates[1] );
        Assert.AreEqual( "33.5,-112.3|33.5,-112|33.8,-112|33.8,-112.3|33.5,-112.3", location["GeoFence"] );
        Assert.AreEqual( "An area with 4 points", location.ToString() );
        Assert.AreEqual( "_~mkE~qllT?_ry@_ry@??~qy@~qy@?", location.EncodeGooglePolygon() );

        var mapPoints = new MapItem( location ).PolygonPoints;

        Assert.HasCount( 5, mapPoints );
        Assert.AreEqual( 33.5, mapPoints[0].Latitude );
        Assert.AreEqual( -112.3, mapPoints[0].Longitude );
    }

    [TestMethod]
    public void Location_WithPoint_ReturnsLatitudeFirst()
    {
        var location = GetByPoint( PointText );

        Assert.AreEqual( "33.70836,-112.20765", location["GeoPoint"] );
        Assert.AreEqual( "A point at 33.70836, -112.20765", location.ToString() );

        var mapPoint = new MapItem( location ).Point;

        Assert.AreEqual( 33.70836, mapPoint.Latitude );
        Assert.AreEqual( -112.20765, mapPoint.Longitude );
    }

    [ConditionalTestMethod]
    public void Location_ToJson_WritesWellKnownText()
    {
        var pointJson = GetByPoint( PointText ).ToJson();
        var fenceJson = GetByFence( FenceText ).ToJson();

        StringAssert.Contains( pointJson, "\"GeoPoint\":{\"Geography\":{\"CoordinateSystemId\":4326,\"WellKnownText\":\"POINT (-112.20765 33.70836)\"}}" );
        StringAssert.Contains( fenceJson, "\"GeoFence\":{\"Geography\":{\"CoordinateSystemId\":4326,\"WellKnownText\":\"POLYGON ((-112.3 33.5, -112 33.5, -112 33.8, -112.3 33.8, -112.3 33.5))\"}}" );

        // What was written must be usable after it is read back.
        var pointCopy = pointJson.FromJsonOrThrow<Location>();
        var fenceCopy = fenceJson.FromJsonOrThrow<Location>();

        AssertSavedPoint( Save( new Location { GeoPoint = pointCopy.GeoPoint } ) );
        AssertSavedFence( Save( new Location { GeoFence = fenceCopy.GeoFence } ) );
    }

    [ConditionalTestMethod]
    [DataRow( "POINT (-112.20765 33.70836)" )]
    [DataRow( "POLYGON ((-112.3 33.5, -112 33.5, -112 33.8, -112.3 33.8, -112.3 33.5))" )]
    [DataRow( "MULTIPOLYGON (((-112.3 33.5, -112 33.5, -112 33.8, -112.3 33.5)), ((-111.3 33.5, -111 33.5, -111 33.8, -111.3 33.5)))" )]
    public void AnalyticsSourcePostalCode_FromJson_ReadsAnyShape( string wellKnownText )
    {
        // This property can hold any shape, unlike the ones on Location.
        var geographyJson = $"\"GeoFence\":{{\"Geography\":{{\"CoordinateSystemId\":4326,\"WellKnownText\":\"{wellKnownText}\"}}}}";

        var postalCode = $"{{{geographyJson}}}".FromJsonOrThrow<AnalyticsSourcePostalCode>();

        StringAssert.Contains( postalCode.ToJson(), geographyJson );
    }

    #endregion

    #region Fence Matching

    [ConditionalTestMethod]
    public void DeviceService_GetByGeocode_MatchesOnlyInsideFence()
    {
        var kioskTypeId = DefinedValueCache.Get( SystemGuid.DefinedValue.DEVICE_TYPE_CHECKIN_KIOSK ).Id;
        using var rockContext = RockApp.Current.CreateRockContext();
        var device = new Device
        {
            Name = "Geography Test Kiosk",
            DeviceTypeValueId = kioskTypeId,
            LocationId = GetByFence( FenceText ).Id
        };

        var deviceService = new DeviceService( rockContext );
        deviceService.Add( device );
        rockContext.SaveChanges();
        DeviceCache.Clear();

        Assert.AreEqual( device.Id, deviceService.GetByGeocode( 33.6, -112.1, kioskTypeId )?.Id );
        Assert.IsNull( deviceService.GetByGeocode( 33.9, -112.1, kioskTypeId ) );
        Assert.AreEqual( device.Id, DeviceCache.GetByGeocode( 33.6, -112.1, kioskTypeId )?.Id );
        Assert.IsNull( DeviceCache.GetByGeocode( 33.9, -112.1, kioskTypeId ) );
    }

    /// <summary>
    /// The first two fences cross the 180 degree line in Fiji. The last one is
    /// inside out, so it covers everything except the drawn area in Berlin.
    /// </summary>
    [ConditionalTestMethod]
    [DataRow( "POLYGON((179.8 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2))", -17, -179.95, -17, 179.7 )]
    [DataRow( "POLYGON((179.8 -17.2, 180.1 -17.2, 180.1 -16.7, 179.8 -16.7, 179.8 -17.2))", -17, -179.95, -17, 179.7 )]
    [DataRow( InsideOutFenceText, -33.8, 151.2, 52.5, 13.4 )]
    public void DeviceCache_GetByGeocode_WithFenceThatLooksInsideOut_MatchesSqlServer( string fenceText, double insideLatitude, double insideLongitude, double outsideLatitude, double outsideLongitude )
    {
        var kioskTypeId = DefinedValueCache.Get( SystemGuid.DefinedValue.DEVICE_TYPE_CHECKIN_KIOSK ).Id;
        using var rockContext = RockApp.Current.CreateRockContext();
        var device = new Device
        {
            Name = "Geography Test Kiosk With Old Fence",
            DeviceTypeValueId = kioskTypeId,
            LocationId = SaveWithSql( fenceText )
        };

        var deviceService = new DeviceService( rockContext );
        deviceService.Add( device );
        rockContext.SaveChanges();
        DeviceCache.Clear();

        try
        {
            Assert.AreEqual( device.Id, deviceService.GetByGeocode( insideLatitude, insideLongitude, kioskTypeId )?.Id );
            Assert.IsNull( deviceService.GetByGeocode( outsideLatitude, outsideLongitude, kioskTypeId ) );
            Assert.AreEqual( device.Id, DeviceCache.GetByGeocode( insideLatitude, insideLongitude, kioskTypeId )?.Id );
            Assert.IsNull( DeviceCache.GetByGeocode( outsideLatitude, outsideLongitude, kioskTypeId ) );
        }
        finally
        {
            // The inside-out fence matches almost everywhere, which would affect the other tests.
            deviceService.Delete( device );
            rockContext.SaveChanges();
            DeviceCache.Clear();
        }
    }

    [ConditionalTestMethod]
    public void CampusCache_ContainsGeoPoint_MatchesOnlyInsideFence()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var campus = new CampusService( rockContext ).Queryable().OrderBy( c => c.Id ).First();
        // This fence must be different from the one the other tests look for.
        var fence = GetByFence( FenceText.Replace( "33.8", "33.81" ) ).GeoFence;
        var location = new Location { GeoFence = fence };
        location.SetLocationPointFromLatLong( 33.70836, -112.20765 );
        campus.LocationId = Save( location );
        rockContext.SaveChanges();
        CampusCache.Clear();

        var campusCache = CampusCache.Get( campus.Id );

        Assert.AreEqual( 33.70836, campusCache.Location.Latitude );
        Assert.AreEqual( -112.20765, campusCache.Location.Longitude );
        Assert.IsTrue( campusCache.ContainsGeoPoint( 33.6, -112.1 ) );
        Assert.IsFalse( campusCache.ContainsGeoPoint( 33.9, -112.1 ) );
    }

    /// <summary>
    /// The fence crosses the 180 degree line in Fiji. .NET Framework and .NET
    /// save it with different longitudes.
    /// </summary>
    [ConditionalTestMethod]
    [DataRow( "POLYGON((179.8 -17.2, -179.9 -17.2, -179.9 -16.7, 179.8 -16.7, 179.8 -17.2))" )]
    [DataRow( "POLYGON((179.8 -17.2, 180.1 -17.2, 180.1 -16.7, 179.8 -16.7, 179.8 -17.2))" )]
    public void CampusCache_ContainsGeoPoint_MatchesAcrossDateLine( string fenceText )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var campus = new CampusService( rockContext ).Queryable().OrderBy( c => c.Id ).First();
        campus.LocationId = SaveWithSql( fenceText );
        rockContext.SaveChanges();
        NamedLocationCache.Clear();
        CampusCache.Clear();

        var campusCache = CampusCache.Get( campus.Id );

        Assert.IsTrue( campusCache.ContainsGeoPoint( -17, 179.9 ) );
        Assert.IsTrue( campusCache.ContainsGeoPoint( -17, -179.95 ) );
        Assert.IsFalse( campusCache.ContainsGeoPoint( -17, 179.7 ) );
        Assert.IsFalse( campusCache.ContainsGeoPoint( -17, -179.8 ) );
    }

    [ConditionalTestMethod]
    public void CampusCache_ContainsGeoPoint_WithInsideOutFence_MatchesOutsideDrawnArea()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var campus = new CampusService( rockContext ).Queryable().OrderBy( c => c.Id ).First();
        campus.LocationId = SaveWithSql( InsideOutFenceText );
        rockContext.SaveChanges();
        NamedLocationCache.Clear();
        CampusCache.Clear();

        var campusCache = CampusCache.Get( campus.Id );

        // The first point is in Berlin, inside the drawn ring. The other is in Phoenix.
        Assert.IsFalse( campusCache.ContainsGeoPoint( 52.5, 13.4 ) );
        Assert.IsTrue( campusCache.ContainsGeoPoint( 33.6, -112.1 ) );
    }

    #endregion

    #region Reporting

    [TestMethod]
    [DataRow( 2 )]
    [DataRow( 8 )]
    [DataRow( 40 )]
    public void DistanceFromFilter_WithPoint_MatchesSqlServer( int miles )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var data = new Dictionary<string, string>
        {
            ["location"] = PointText.ToJson(),
            ["locationTypeGuid"] = SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME,
            ["miles"] = miles.ToString()
        };

        var personFilter = new PersonDistanceFromFilter();
        var groupFilter = new GroupDistanceFromFilter();

        var people = GetMatchingIds<Person>( personFilter, new PersonService( rockContext ), personFilter.GetSelectionFromObsidianComponentData( typeof( Person ), data, rockContext, null ) );
        var groups = GetMatchingIds<Rock.Model.Group>( groupFilter, new GroupService( rockContext ), groupFilter.GetSelectionFromObsidianComponentData( typeof( Rock.Model.Group ), data, rockContext, null ) );

        var withinDistance = $"[l].[GeoPoint].STDistance( geography::Point( 33.70836, -112.20765, 4326 ) ) <= {miles} * 1609.344";

        AssertSameIds( GetExpectedPersonIds( withinDistance ), people );
        AssertSameIds( GetExpectedGroupIds( withinDistance ), groups );
    }

    [ConditionalTestMethod]
    public void GeofenceFilters_WithFence_MatchSqlServer()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var data = new Dictionary<string, string>
        {
            ["location"] = FenceText.ToJson(),
            ["locationTypeGuid"] = SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME,
            ["miles"] = "1"
        };

        var distanceFilter = new PersonDistanceFromFilter();
        var groupFilter = new GroupDistanceFromFilter();
        var geofenceFilter = new InLocationGeofenceFilter();
        var personService = new PersonService( rockContext );

        var distancePeople = GetMatchingIds<Person>( distanceFilter, personService, distanceFilter.GetSelectionFromObsidianComponentData( typeof( Person ), data, rockContext, null ) );
        var geofencePeople = GetMatchingIds<Person>( geofenceFilter, personService, geofenceFilter.GetSelectionFromObsidianComponentData( typeof( Person ), data, rockContext, null ) );
        var groups = GetMatchingIds<Rock.Model.Group>( groupFilter, new GroupService( rockContext ), groupFilter.GetSelectionFromObsidianComponentData( typeof( Rock.Model.Group ), data, rockContext, null ) );

        var insideFence = $"[l].[GeoPoint].STIntersects( geography::STGeomFromText( '{FenceText}', 4326 ) ) = 1";

        AssertSameIds( GetExpectedPersonIds( insideFence ), distancePeople );
        AssertSameIds( GetExpectedPersonIds( insideFence ), geofencePeople );
        AssertSameIds( GetExpectedGroupIds( insideFence ), groups );
    }

    [TestMethod]
    public void DistanceFromSelect_TruncatesMiles()
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        var data = new Dictionary<string, string>
        {
            ["location"] = PointText.ToJson(),
            ["addressType"] = SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME
        };

        var locationGuid = GetByPoint( PointText ).Guid;
        var personSelection = new PersonDistanceFromSelect().GetSelectionFromObsidianComponentData( typeof( Person ), data, rockContext, null );
        var groupSelection = new GroupDistanceFromSelect().GetSelectionFromObsidianComponentData( typeof( Rock.Model.Group ), data, rockContext, null );

        StringAssert.StartsWith( personSelection, locationGuid.ToString() );
        StringAssert.StartsWith( groupSelection, locationGuid.ToString() );

        var selection = $"{locationGuid}|{SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME}";
        var person = Expression.Parameter( typeof( Person ), "p" );
        var personExpression = new PersonDistanceFromSelect().GetExpression( rockContext, Expression.Property( person, "Id" ), selection );
        var group = Expression.Parameter( typeof( Rock.Model.Group ), "g" );
        var groupExpression = new GroupDistanceFromSelect().GetExpression( rockContext, Expression.Property( group, "Id" ), selection );

        var personMiles = new PersonService( rockContext ).Queryable()
            .Select( Expression.Lambda<Func<Person, double?>>( personExpression, person ) )
            .ToList();
        var groupMiles = new GroupService( rockContext ).Queryable()
            .Select( Expression.Lambda<Func<Rock.Model.Group, double?>>( groupExpression, group ) )
            .ToList();

        // Ted Decker's home is 9.4155 miles away, which rounding would show as 9.42.
        Assert.Contains( 9.41, personMiles.Where( m => m.HasValue ).Select( m => Math.Round( m.Value, 6 ) ).ToList() );
        Assert.Contains( 9.41, groupMiles.Where( m => m.HasValue ).Select( m => Math.Round( m.Value, 6 ) ).ToList() );
    }

    #endregion

    #region Support Methods

    /// <summary>
    /// Used by <see cref="MethodIgnoreIfAttribute"/>.
    /// </summary>
    private static bool IsFenceSupported()
    {
        return GeofenceTestSupport.IsSupported;
    }

    private static Location GetByPoint( string wellKnownText )
    {
        var locationService = new LocationService( RockApp.Current.CreateRockContext() );

#if NET
        return locationService.GetByGeoPoint( ( NetTopologySuite.Geometries.Point ) new NetTopologySuite.IO.WKTReader().Read( wellKnownText ) );
#else
        return locationService.GetByGeoPoint( DbGeography.FromText( wellKnownText ) );
#endif
    }

    private static Location GetByFence( string wellKnownText )
    {
        var locationService = new LocationService( RockApp.Current.CreateRockContext() );

#if NET
        return locationService.GetByGeoFence( ( NetTopologySuite.Geometries.Polygon ) new NetTopologySuite.IO.WKTReader().Read( wellKnownText ) );
#else
        return locationService.GetByGeoFence( DbGeography.PolygonFromText( wellKnownText, DbGeography.DefaultCoordinateSystemId ) );
#endif
    }

    private static int Save( Location location )
    {
        using var rockContext = RockApp.Current.CreateRockContext();
        new LocationService( rockContext ).Add( location );
        rockContext.SaveChanges();

        return location.Id;
    }

    /// <summary>
    /// Saves a fence exactly as it is written, without any corrections.
    /// </summary>
    private static int SaveWithSql( string fenceText )
    {
        var locationId = Save( new Location() );

        using var rockContext = RockApp.Current.CreateRockContext();
        rockContext.Database.ExecuteSqlCommand( $"UPDATE [Location] SET [GeoFence] = geography::STGeomFromText( '{fenceText}', 4326 ) WHERE [Id] = {locationId}" );

        return locationId;
    }

    private static List<T> Query<T>( string sql )
    {
        using var rockContext = RockApp.Current.CreateRockContext();

        return rockContext.Database.SqlQuery<T>( sql ).ToList();
    }

    private static void AssertSavedPoint( int locationId )
    {
        var matches = Query<int>( $@"
SELECT [Id]
FROM [Location]
WHERE [Id] = {locationId}
    AND [GeoPoint].STSrid = 4326
    AND [GeoPoint].STDistance( geography::Point( 33.70836, -112.20765, 4326 ) ) < 0.01" );

        Assert.HasCount( 1, matches, "The saved point is missing, moved, or has the wrong SRID." );
    }

    private static void AssertSavedFence( int locationId )
    {
        // The area is what shows a fence saved inside out.
        var squareKilometers = Query<double>( $@"
SELECT [GeoFence].STArea() / 1000000
FROM [Location]
WHERE [Id] = {locationId} AND [GeoFence].STSrid = 4326" );

        Assert.HasCount( 1, squareKilometers, "The saved fence is missing or has the wrong SRID." );
        Assert.AreEqual( 926, squareKilometers[0], 1 );
    }

    private static List<int> GetExpectedPersonIds( string condition )
    {
        return Query<int>( $@"
SELECT DISTINCT [gm].[PersonId]
FROM [GroupMember] AS [gm]
INNER JOIN [Group] AS [g] ON [g].[Id] = [gm].[GroupId]
INNER JOIN [GroupType] AS [gt] ON [gt].[Id] = [g].[GroupTypeId]
INNER JOIN [GroupLocation] AS [gl] ON [gl].[GroupId] = [g].[Id]
INNER JOIN [DefinedValue] AS [dv] ON [dv].[Id] = [gl].[GroupLocationTypeValueId]
INNER JOIN [Location] AS [l] ON [l].[Id] = [gl].[LocationId]
WHERE [gt].[Guid] = '{SystemGuid.GroupType.GROUPTYPE_FAMILY}'
    AND [dv].[Guid] = '{SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME}'
    AND [gl].[IsMappedLocation] = 1
    AND {condition}" );
    }

    private static List<int> GetExpectedGroupIds( string condition )
    {
        // The filter ignores its location type setting on both frameworks, so
        // this does not look at the type of the location.
        return Query<int>( $@"
SELECT DISTINCT [gl].[GroupId]
FROM [GroupLocation] AS [gl]
INNER JOIN [Group] AS [g] ON [g].[Id] = [gl].[GroupId]
INNER JOIN [Location] AS [l] ON [l].[Id] = [gl].[LocationId]
WHERE [g].[IsArchived] = 0
    AND {condition}" );
    }

    private List<int> GetMatchingIds<T>( DataFilterComponent filter, Service<T> service, string selection )
        where T : Entity<T>, new()
    {
        // The property returns a new object every time.
        var parameter = service.ParameterExpression;
        var predicate = filter.GetExpression( typeof( T ), service, parameter, selection );

        return GetFilteredEntityQuery<T>( ( RockContext ) service.Context, predicate, parameter )
            .Select( e => e.Id )
            .ToList();
    }

    private static void AssertSameIds( List<int> expected, List<int> actual )
    {
        Assert.IsNotEmpty( expected );
        CollectionAssert.AreEquivalent( expected, actual.Distinct().ToList() );
    }

    #endregion
}
