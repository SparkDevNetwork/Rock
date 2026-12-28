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
#if NETFRAMEWORK
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Web.UI.Controls;

namespace Rock.Tests.Web.UI.Controls;

/// <summary>
/// Tests the conversion of drawn fences. The Obsidian version of these tests
/// is geo.spec.ts in the Rock.JavaScript.Obsidian project.
/// </summary>
[TestClass]
public class GeoPickerTests
{
    [TestMethod]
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
    public void ConvertPolyToWellKnownText_ReturnsCounterClockwiseFence( string description, string drawnPath, string expectedText )
    {
        Assert.AreEqual( expectedText, GeoPicker.ConvertPolyToWellKnownText( drawnPath ), description );
    }
}
#endif
