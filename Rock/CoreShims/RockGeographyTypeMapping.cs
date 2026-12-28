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
using System.Data.SqlTypes;
using System.Linq;

using Microsoft.EntityFrameworkCore.SqlServer.Storage.Internal;
using Microsoft.EntityFrameworkCore.SqlServer.Storage.ValueConversion.Internal;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

using NetTopologySuite;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;

using Rock.Core.Geography;

namespace Rock.CoreShims;

/*
    12/28/26 - CLAUDE

    The NetTopologySuite reader throws an exception when the outer ring of a polygon
    looks clockwise on a flat map, and the writer refuses to save one. DbGeography on
    .NET Framework does neither. Existing databases have two kinds of these fences:

    1. Fences that an older version of the map pickers saved inside out. They cover
       everything on earth except the area that was drawn.
    2. Correct fences that cross the 180 degree line, such as 179.8 to -179.9.

    One of them in the results made the whole query fail. The classes in this file load
    and save them exactly as they are, without correcting them.

    The first kind can be fixed in the database by turning those fences the right way
    around. This file is still needed after that. The second kind is correct, and both
    frameworks save new fences that way.

    Reason: Fences must load and save the same way that they do on .NET Framework.
*/

/// <summary>
/// Makes Entity Framework use <see cref="RockGeographyTypeMapping{TGeometry}"/>
/// for geography columns.
/// </summary>
#pragma warning disable EF1001 // Internal EF Core API usage.
internal class RockGeographyTypeMappingSourcePlugin : SqlServerNetTopologySuiteTypeMappingSourcePlugin
{
    /// <summary>
    /// Initializes a new instance of the <see cref="RockGeographyTypeMappingSourcePlugin"/> class.
    /// </summary>
    /// <param name="geometryServices">The services used by the default mapping.</param>
    public RockGeographyTypeMappingSourcePlugin( NtsGeometryServices geometryServices )
        : base( geometryServices )
    {
    }

    /// <inheritdoc/>
    public override RelationalTypeMapping FindMapping( in RelationalTypeMappingInfo mappingInfo )
    {
        var mapping = base.FindMapping( mappingInfo );

        if ( mapping == null || !mapping.StoreType.Equals( "geography", StringComparison.OrdinalIgnoreCase ) )
        {
            return mapping;
        }

        return ( RelationalTypeMapping ) Activator.CreateInstance(
            typeof( RockGeographyTypeMapping<> ).MakeGenericType( mapping.ClrType ),
            mapping.StoreType );
    }
}

/// <summary>
/// Maps a geography column without requiring the outer ring of a polygon to
/// be counter-clockwise.
/// </summary>
/// <typeparam name="TGeometry">The type of the property.</typeparam>
internal class RockGeographyTypeMapping<TGeometry> : SqlServerGeometryTypeMapping<TGeometry>
    where TGeometry : Geometry
{
    /// <inheritdoc/>
    protected override ValueConverter<TGeometry, SqlBytes> SpatialConverter { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="RockGeographyTypeMapping{TGeometry}"/> class.
    /// </summary>
    /// <param name="storeType">The type of the database column.</param>
    public RockGeographyTypeMapping( string storeType )
        : base( NtsGeometryServices.Instance, storeType )
    {
        SpatialConverter = new GeometryValueConverter<TGeometry>(
            new SqlServerBytesReader( new AnyDirectionGeometryServices() ) { IsGeography = true },
            new AnyDirectionGeographyWriter() );
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RockGeographyTypeMapping{TGeometry}"/> class
    /// as a copy of another one.
    /// </summary>
    /// <param name="parameters">The parameters of the copy.</param>
    /// <param name="converter">The converter of the original.</param>
    private RockGeographyTypeMapping( RelationalTypeMappingParameters parameters, ValueConverter<TGeometry, SqlBytes> converter )
        : base( parameters, converter )
    {
        SpatialConverter = converter;
    }

    /// <inheritdoc/>
    protected override RelationalTypeMapping Clone( RelationalTypeMappingParameters parameters )
    {
        return new RockGeographyTypeMapping<TGeometry>( parameters, SpatialConverter );
    }
}
#pragma warning restore EF1001 // Internal EF Core API usage.

/// <summary>
/// Gives <see cref="SqlServerBytesReader"/> a factory that accepts polygons with
/// a clockwise outer ring.
/// </summary>
internal class AnyDirectionGeometryServices : NtsGeometryServices
{
    /// <inheritdoc/>
    protected override GeometryFactory CreateGeometryFactoryCore( PrecisionModel precisionModel, ElevationModel elevationModel, int srid, CoordinateSequenceFactory coordinateSequenceFactory )
    {
        return new AnyDirectionGeometryFactory( precisionModel, elevationModel, srid, coordinateSequenceFactory, this );
    }

    private class AnyDirectionGeometryFactory : GeometryFactory
    {
        public AnyDirectionGeometryFactory( PrecisionModel precisionModel, ElevationModel elevationModel, int srid, CoordinateSequenceFactory coordinateSequenceFactory, NtsGeometryServices services )
            : base( precisionModel, elevationModel, srid, coordinateSequenceFactory, services )
        {
        }

        /// <inheritdoc/>
        public override Polygon CreatePolygon( LinearRing shell, LinearRing[] holes )
        {
            // The reader found no counter-clockwise ring to use as the shell, so it passed them all as holes.
            if ( shell == null && holes?.Length > 0 )
            {
                return base.CreatePolygon( holes[0], holes.Skip( 1 ).ToArray() );
            }

            return base.CreatePolygon( shell, holes );
        }
    }
}

/// <summary>
/// Writes geography values, including polygons with a clockwise outer ring.
/// </summary>
internal class AnyDirectionGeographyWriter : SqlServerBytesWriter
{
    /// <summary>
    /// Initializes a new instance of the <see cref="AnyDirectionGeographyWriter"/> class.
    /// </summary>
    public AnyDirectionGeographyWriter()
    {
        IsGeography = true;
    }

    /// <inheritdoc/>
    public override byte[] Write( Geometry geometry )
    {
        var bytes = WriteAnyDirection( geometry );

        if ( geometry is Polygon polygon )
        {
            var unwrapped = GeographyHelpers.UnwrapLongitudes( polygon );

            if ( !ReferenceEquals( unwrapped, polygon ) )
            {
                SetIsValid( bytes, unwrapped.IsValid );
            }
        }

        return bytes;
    }

    /// <summary>
    /// Changes the flag that tells SQL Server whether the shape is valid.
    /// </summary>
    /// <param name="bytes">The value that was written.</param>
    /// <param name="isValid"><c>true</c> if the shape is valid.</param>
    private static void SetIsValid( byte[] bytes, bool isValid )
    {
        /*
            12/28/26 - CLAUDE

            The base writer checks the shape on a flat map. The lines of a correct fence
            that crosses the 180 degree line can cross each other there. SQL Server then
            throws error 24144 for every search that reaches the fence.

            The value starts with four bytes for the SRID and one for the version. The
            next byte has the flags, and 0x04 means that the shape is valid. See
            Microsoft's [MS-SSCLRT] document.

            Reason: Correct fences were saved as not valid.
        */
        const int flagsIndex = 5;
        const byte validFlag = 0x04;

        if ( isValid )
        {
            bytes[flagsIndex] |= validFlag;
        }
        else
        {
            bytes[flagsIndex] &= unchecked( ( byte ) ~validFlag );
        }
    }

    /// <summary>
    /// Writes a value without requiring the outer ring of a polygon to be counter-clockwise.
    /// </summary>
    /// <param name="geometry">The value to write.</param>
    /// <returns>The bytes to send to SQL Server.</returns>
    private byte[] WriteAnyDirection( Geometry geometry )
    {
        var isClockwise = geometry is Polygon polygon && !polygon.IsEmpty && !polygon.Shell.IsCCW;

        if ( !isClockwise )
        {
            return base.Write( geometry );
        }

        // The direction is only checked for geography values. A geometry value has the same
        // format, except that a geography value has the latitude first.
        var swapped = geometry.Copy();

        swapped.Apply( new SwapCoordinatesFilter() );
        swapped.SRID = geometry.SRID;

        return new SqlServerBytesWriter { IsGeography = false }.Write( swapped );
    }

    private class SwapCoordinatesFilter : IEntireCoordinateSequenceFilter
    {
        /// <inheritdoc/>
        public bool Done => false;

        /// <inheritdoc/>
        public bool GeometryChanged => true;

        /// <inheritdoc/>
        public void Filter( CoordinateSequence sequence )
        {
            for ( var i = 0; i < sequence.Count; i++ )
            {
                var x = sequence.GetX( i );

                sequence.SetX( i, sequence.GetY( i ) );
                sequence.SetY( i, x );
            }
        }
    }
}
#endif
