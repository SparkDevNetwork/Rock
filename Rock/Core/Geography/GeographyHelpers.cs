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
#endif
using System.Collections.Generic;
#if NET
using System.Linq;
#endif
using System.Threading.Tasks;

#if NET
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;

using Rock.Attribute;
#endif
using Rock.Core.Geography.Classes;
using Rock.Core.Geography.GeographyExtensions.GoogleMaps;
using Rock.Enums.Geography;

namespace Rock.Core.Geography
{
    /// <summary>
    /// Provides helper methods for location-related operations, such as retrieving driving distances and durations.
    /// </summary>
    public static class GeographyHelpers
    {
#if NET
        /// <summary>
        /// Gets the straight-line distance between two points that are already
        /// in memory.
        /// </summary>
        /// <param name="origin">The point the distance is measured from.</param>
        /// <param name="destination">The point the distance is measured to.</param>
        /// <returns>The distance in meters.</returns>
        /// <remarks>
        /// This is public so Rock.NCOA can use it. It is not meant for plugins.
        /// </remarks>
        [RockInternal( "21.0", true )]
        public static double GetDistanceInMeters( Point origin, Point destination )
        {
            /*
                12/22/26 - CLAUDE

                Point.Distance() only returns meters inside a database query, where SQL Server
                does the math. In memory it treats longitude and latitude as flat coordinates and
                returns degrees. DbGeography on .NET Framework returns meters in both places.

                This uses the haversine formula with the mean radius of the earth. It is within
                about half a percent of what SQL Server returns.

                Reason: Distances calculated in memory were in degrees instead of meters.
            */
            const double earthRadiusMeters = 6371008.8;
            var originLatitude = origin.Y * Math.PI / 180;
            var destinationLatitude = destination.Y * Math.PI / 180;
            var halfLatitudeSine = Math.Sin( ( destinationLatitude - originLatitude ) / 2 );
            var halfLongitudeSine = Math.Sin( ( destination.X - origin.X ) * Math.PI / 360 );

            var haversine = ( halfLatitudeSine * halfLatitudeSine )
                + ( Math.Cos( originLatitude ) * Math.Cos( destinationLatitude ) * halfLongitudeSine * halfLongitudeSine );

            return earthRadiusMeters * 2 * Math.Asin( Math.Min( 1, Math.Sqrt( haversine ) ) );
        }

        /// <summary>
        /// The coordinate system used by all geography values in the database,
        /// which is WGS 84. This matches <c>DbGeography.DefaultCoordinateSystemId</c>.
        /// </summary>
        internal const int DefaultCoordinateSystemId = 4326;

        /// <summary>
        /// Creates a point from Well Known Text that can be saved to a geography column.
        /// </summary>
        /// <param name="wellKnownText">The text, such as <c>POINT(-112.2 33.7)</c>. Longitude is first.</param>
        /// <returns>The point, with its coordinate system set.</returns>
        /// <exception cref="FormatException">The text is valid but is not a point.</exception>
        internal static Point ParsePoint( string wellKnownText )
        {
            if ( !( new WKTReader().Read( wellKnownText ) is Point point ) )
            {
                throw new FormatException( "The text does not describe a point." );
            }

            return PrepareForDatabase( point );
        }

        /// <summary>
        /// Creates a polygon from Well Known Text that can be saved to a geography column.
        /// </summary>
        /// <param name="wellKnownText">The text, such as <c>POLYGON((-112 33, -111 33, -111 34, -112 33))</c>. Longitude is first.</param>
        /// <returns>The polygon, with its coordinate system and direction set.</returns>
        /// <exception cref="FormatException">The text is valid but is not a polygon.</exception>
        internal static Polygon ParsePolygon( string wellKnownText )
        {
            if ( !( new WKTReader().Read( wellKnownText ) is Polygon polygon ) )
            {
                throw new FormatException( "The text does not describe a polygon." );
            }

            return PrepareForDatabase( polygon );
        }

        /// <summary>
        /// Makes sure a point can be saved to, or compared with, a geography column.
        /// </summary>
        /// <param name="point">The point to prepare.</param>
        /// <returns>The same point, or <c>null</c> if <paramref name="point"/> is <c>null</c>.</returns>
        internal static Point PrepareForDatabase( Point point )
        {
            /*
                12/28/26 - CLAUDE

                NetTopologySuite leaves the SRID at 0 unless it is told otherwise. SQL
                Server rejects a geography with an SRID of 0. DbGeography on .NET
                Framework uses 4326 by default.

                Reason: SQL Server needs a valid SRID on geography values.
            */
            if ( point != null && point.SRID <= 0 )
            {
                point.SRID = DefaultCoordinateSystemId;
            }

            return point;
        }

        /// <summary>
        /// Makes sure a polygon can be saved to, or compared with, a geography column.
        /// </summary>
        /// <param name="polygon">The polygon to prepare.</param>
        /// <returns>
        /// The polygon, or a reversed copy if its outer ring was clockwise.
        /// <c>null</c> if <paramref name="polygon"/> is <c>null</c>.
        /// </returns>
        internal static Polygon PrepareForDatabase( Polygon polygon )
        {
            if ( polygon == null )
            {
                return null;
            }

            /*
                12/28/26 - CLAUDE

                The direction of the outer ring tells SQL Server which side is the
                inside. A clockwise ring means everything on earth except the area that
                was drawn, which is never what a person drawing a fence wants. EF Core
                throws an exception instead of saving one.

                Reason: Clockwise fences could not be saved.
            */
            var srid = polygon.SRID > 0 ? polygon.SRID : DefaultCoordinateSystemId;

            // Only use the unwrapped copy to find the direction. .NET Framework saves the longitudes as they are.
            if ( !polygon.IsEmpty && IsClockwise( UnwrapLongitudes( polygon ).Shell ) )
            {
                polygon = ( Polygon ) polygon.Reverse();
            }

            polygon.SRID = srid;

            return polygon;
        }

        /// <summary>
        /// Determines whether a fence that is already in memory contains a point.
        /// </summary>
        /// <param name="fence">The fence to look in.</param>
        /// <param name="point">The point to look for.</param>
        /// <returns><c>true</c> if the point is inside the fence or on its edge; otherwise, <c>false</c>.</returns>
        internal static bool IsPointInFence( Geometry fence, Point point )
        {
            /*
                12/28/26 - CLAUDE

                Older versions of Rock saved some fences inside out. The isInsideOut check
                makes them match the same points as on .NET Framework. It can be removed once
                no database has any of these fences.

                UnwrapLongitudes and the 360 degree offsets must stay. Every fence that
                crosses the 180 degree line needs them, including new ones.

                Reason: Fences must match the same points as on .NET Framework.
            */
            var isInsideOut = false;

            if ( fence is Polygon polygon && !polygon.IsEmpty )
            {
                polygon = UnwrapLongitudes( polygon );
                isInsideOut = IsClockwise( polygon.Shell );
                fence = polygon;
            }

            // The unwrapped fence can use longitudes past 180, so look for the point there too.
            var points = new[] { 0, 360, -360 }
                .Select( offset => new Point( point.X + offset, point.Y ) );

            // A clockwise fence covers everything except the area inside the ring, the same as in SQL Server.
            return isInsideOut
                ? !points.Any( p => fence.Contains( p ) )
                : points.Any( p => fence.Intersects( p ) );
        }

        /// <summary>
        /// Determines whether a ring is drawn in clockwise order.
        /// </summary>
        /// <param name="ring">The ring to check, with continuous longitudes. See <see cref="UnwrapLongitudes"/>.</param>
        /// <returns><c>true</c> if the ring is clockwise; <c>false</c> if it is counter-clockwise or has no area.</returns>
        private static bool IsClockwise( LinearRing ring )
        {
            /*
                12/28/26 - CLAUDE

                LinearRing.IsCCW only looks at the highest point. If the ring goes up to that
                point and comes back along the same line, IsCCW is false for both directions.
                The signed area looks at the whole ring, the same as the map pickers do. It is
                positive for a clockwise ring.

                The area of a ring with all of its points on one line is not always exactly
                zero because of rounding. The smallest area here is about 0.01 square meters.

                Reason: Fences with a spike at the top matched almost every location.
            */
            const double smallestArea = 1e-12;

            return NetTopologySuite.Algorithm.Area.OfRingSigned( ring.CoordinateSequence ) > smallestArea;
        }

        /// <summary>
        /// Makes the longitudes of a polygon that crosses the 180 degree line continuous.
        /// </summary>
        /// <param name="polygon">The polygon to change.</param>
        /// <returns>A changed copy, or the same polygon if it does not cross the line.</returns>
        internal static Polygon UnwrapLongitudes( Polygon polygon )
        {
            /*
                12/28/26 - CLAUDE

                NetTopologySuite treats coordinates as a flat map. On that map a fence from
                179.8 to -179.9 goes the long way around the earth, so its direction is wrong
                and it does not contain the points it should. Using 180.1 in place of -179.9
                fixes both. The result is only for calculations and is not saved.

                Reason: Fences that cross the 180 degree line were saved inside out.
            */
            var filter = new UnwrapLongitudeFilter();
            var unwrapped = ( Polygon ) polygon.Copy();

            unwrapped.Apply( filter );

            // A ring around a pole does not end where it started, so it can't be made continuous.
            var isClosed = unwrapped.IsEmpty || unwrapped.Shell.StartPoint.X == unwrapped.Shell.EndPoint.X;

            return filter.GeometryChanged && isClosed ? unwrapped : polygon;
        }

        /// <summary>
        /// Changes each longitude so it is never more than 180 degrees from the one before it.
        /// </summary>
        private sealed class UnwrapLongitudeFilter : ICoordinateSequenceFilter
        {
            private double? _previousLongitude;
            private int _offset;

            /// <inheritdoc/>
            public bool Done => false;

            /// <inheritdoc/>
            public bool GeometryChanged { get; private set; }

            /// <inheritdoc/>
            public void Filter( CoordinateSequence sequence, int index )
            {
                var longitude = sequence.GetX( index );

                if ( longitude - _previousLongitude > 180 )
                {
                    _offset -= 360;
                }
                else if ( longitude - _previousLongitude < -180 )
                {
                    _offset += 360;
                }

                _previousLongitude = longitude;

                if ( _offset != 0 )
                {
                    sequence.SetX( index, longitude + _offset );
                    GeometryChanged = true;
                }
            }
        }

#endif
        /// <summary>
        /// Asynchronously geocodes the specified input string to retrieve latitude and longitude coordinates.
        /// </summary>
        /// <param name="input"></param>
        /// <returns></returns>
        public static async Task<GeographyPoint> Geocode( string input )
        {
            // For now we'll only support Google for geocoding calculations. This static method though abstracts the implementation details,
            // so that in the future if we want to support other providers, we can do so without changing the method signature.
            var googleLocationExtension = new GoogleMapsLocationExtension();

            return await googleLocationExtension.Geocode( input );
        }

        /// <summary>
        /// Asynchronously geocodes the specified input string to a point and its recommended viewport.
        /// </summary>
        /// <param name="input">The address, ZIP, city, or place to geocode.</param>
        /// <returns>The point and viewport, or <c>null</c> when the input could not be resolved.</returns>
        /// <remarks>
        /// Internal by design: this richer result backs an in-flight feature and may change or be
        /// removed, so it is not exposed to plugins. The viewport is sized to the match, making it a
        /// natural location-appropriate search boundary.
        /// </remarks>
        internal static async Task<GeocodeResult> GeocodeDetailed( string input )
        {
            // Only Google is supported for now (see Geocode); this abstracts the provider so it can
            // change without touching callers.
            var googleLocationExtension = new GoogleMapsLocationExtension();

            return await googleLocationExtension.GeocodeDetailed( input );
        }

        /// <summary>
        /// Asynchronously retrieves address autocomplete suggestions for a partial address.
        /// </summary>
        /// <param name="input">The partial address, ZIP, city, or place the visitor has typed so far.</param>
        /// <returns>The matching suggestion descriptions, or an empty list when the input is blank or nothing matched.</returns>
        /// <remarks>
        /// Internal by design: this backs an in-flight feature (an address type-ahead) and may change, so
        /// it is not exposed to plugins. Only Google is supported for now; this abstracts the provider.
        /// </remarks>
        internal static async Task<List<string>> GetAddressSuggestionsAsync( string input )
        {
            var googleLocationExtension = new GoogleMapsLocationExtension();

            return await googleLocationExtension.GetAddressSuggestionsAsync( input );
        }

        /// <summary>
        /// Asynchronously retrieves a driving matrix for the specified origin and list of destinations.
        /// </summary>
        /// <param name="origin">The starting point. Can be a full address, lat/lng, ZIP code, or place ID.</param>
        /// <param name="destinations">A list of up to 25 destination points. Each can be an address, lat/lng, ZIP code, or place ID.</param>
        /// <param name="mode">The travel mode to use for the calculation</param>
        /// <returns>A list of driving distances and durations for each destination.</returns>
        public static async Task<List<DistanceResult>> GetDrivingMatrixAsync( GeographyPoint origin, List<GeographyPoint> destinations, TravelMode mode = TravelMode.Drive )
        {
            return await GetDrivingMatrixAsync( origin, destinations, mode, RouteMatrixDetail.Full );
        }

        /// <summary>
        /// Asynchronously retrieves a driving matrix for the specified origin and list of destinations, returning only the requested detail.
        /// </summary>
        /// <param name="origin">The starting point. Can be a full address, lat/lng, ZIP code, or place ID.</param>
        /// <param name="destinations">A list of up to 25 destination points. Each can be an address, lat/lng, ZIP code, or place ID.</param>
        /// <param name="mode">The travel mode to use for the calculation.</param>
        /// <param name="detail">How much data each element returns, which also sets the billing tier. Request <see cref="RouteMatrixDetail.DistanceOnly"/> to stay within the Essentials tier when only the distance is needed.</param>
        /// <returns>A list of driving distances and durations for each destination.</returns>
        /// <remarks>
        /// Internal by design: the billing-tier control is an implementation concern that may change, so it
        /// is not exposed to plugins. The existing public overload is unchanged for backward compatibility.
        /// </remarks>
        internal static async Task<List<DistanceResult>> GetDrivingMatrixAsync( GeographyPoint origin, List<GeographyPoint> destinations, TravelMode mode, RouteMatrixDetail detail )
        {
            if ( destinations == null || destinations.Count == 0 )
            {
                return new List<DistanceResult>();
            }

            // For now we'll only support Google for driving matrix calculations. This static method though abstracts the implementation details,
            // so that in the future if we want to support other providers, we can do so without changing the method signature.
            var googleLocationExtension = new GoogleMapsLocationExtension();

            return await googleLocationExtension.GetDrivingMatrixAsync( origin, destinations, mode, detail );
        }
    }
}
