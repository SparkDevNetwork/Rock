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
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Model;
using Rock.NCOA;

namespace Rock.Tests.Crm;

/// <summary>
/// Tests how NCOA results are compared to the campus locations. This only runs
/// on .NET, because distances on .NET Framework need the native SQL Server
/// spatial library, which this project does not load.
/// </summary>
[TestClass]
public class NcoaTests
{
    /// <summary>
    /// The campus is in Phoenix and the minimum move distance is 50 miles.
    /// Coordinates that can't be read count as close, so nobody is
    /// inactivated by mistake.
    /// </summary>
    [TestMethod]
    [DataRow( "33.4255", "-111.94", true, DisplayName = "Tempe, about 8 miles away" )]
    [DataRow( "32.2226", "-110.9747", false, DisplayName = "Tucson, about 106 miles away" )]
    [DataRow( "", "", true, DisplayName = "Blank coordinates" )]
    [DataRow( "unknown", "unknown", true, DisplayName = "Invalid coordinates" )]
    public void IsCloseToCampus_ComparesDistanceInMiles( string latitude, string longitude, bool expected )
    {
        var method = typeof( Ncoa ).GetMethod( "IsCloseToCampus", BindingFlags.NonPublic | BindingFlags.Instance );
        var campusPoints = ( IList ) System.Activator.CreateInstance( method.GetParameters()[2].ParameterType );
        campusPoints.Add( Location.GetGeoPoint( 33.4484, -112.074 ) );

        var history = new NcoaHistory { MoveDistance = 200, UpdatedBarcode = "1" };
        var records = new List<NcoaReturnRecord>
        {
            new NcoaReturnRecord { Barcode = "1", Latitude = latitude, Longitude = longitude }
        };

        var result = ( bool ) method.Invoke( new Ncoa(), new object[] { history, 50m, campusPoints, records } );

        Assert.AreEqual( expected, result );
    }
}
#endif
