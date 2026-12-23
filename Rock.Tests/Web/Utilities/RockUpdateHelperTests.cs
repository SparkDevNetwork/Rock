using System;
using System.Collections.Generic;
using System.Web;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock;
using Rock.Configuration;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.Web.Utilities
{
    [TestClass]
    public class RockUpdateHelperTests
    {
#if REVIEW_NETFRAMEWORK
        [TestMethod]
        public void GetEnvDataAsJsonShouldReturnCorrectData()
        {
            using var app = TestHelper.CreateScopedRockApp();

            var request = new HttpRequest( "test", "http://localhost/test", "" );
            var data = Rock.Web.Utilities.RockUpdateHelper.GetEnvDataAsJson( request, "test" );

            var actualResult = data.FromJsonOrNull<Dictionary<string, string>>();
            Assert.AreEqual( "test", actualResult["AppRoot"] );
            Assert.AreEqual( ( IntPtr.Size == 4 ) ? "32bit" : "64bit", actualResult["Architecture"] );
            Assert.AreEqual( RockApp.Current.HostingSettings.DotNetVersion, actualResult["AspNetVersion"] );
            Assert.AreEqual( Environment.OSVersion.ToString(), actualResult["ServerOs"] );
        }
#endif

#if NETFRAMEWORK
        // Release numbers are the .NET Framework registry values; on .NET Core
        // GetDotNetVersion reports the runtime version instead.
        [TestMethod]
        [DataRow( 528040, ".NET Framework 4.8" )]
        [DataRow( 500000, ".NET Framework 4.7.2" )]
        [DataRow( 461808, ".NET Framework 4.7.2" )]
        [DataRow( 461308, ".NET Framework 4.7.1" )]
        [DataRow( 460798, ".NET Framework 4.7" )]
        [DataRow( 394802, ".NET Framework 4.6.2" )]
        [DataRow( 394254, ".NET Framework 4.6.1" )]
        [DataRow( 393295, ".NET Framework 4.6" )]
        [DataRow( 379893, ".NET Framework 4.5.2" )]
        [DataRow( 378675, ".NET Framework 4.5.1" )]
        [DataRow( 378389, ".NET Framework 4.5" )]
        [DataRow( 378388, "Unknown" )]
        public void GetDotNetVersionShouldReturnCorrectString( int releaseNumber, string expectedResult )
        {
            var actualResult = Rock.Configuration.HostingSettings.GetDotNetVersion( releaseNumber );
            Assert.AreEqual( expectedResult, actualResult );
        }
#endif
    }
}
