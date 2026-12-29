#if REVIEW_NETFRAMEWORK
// KioskDevice is legacy check-in, which is not built on .NET Core.
using System.Collections.Generic;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.CheckIn;
using Rock.Lava;
using Rock.Tests.Lava.Shared;

namespace Rock.Tests.Integration.Core.Lava.Blocks
{
    [TestClass]
    public class KioskTests : LavaIntegrationTestBase
    {
        [TestMethod]
        public void KioskDevice_Returns_CampusId()
        {
            const int checkInLabelPrinterDeviceId = 1;
            var configuraedGroupTypes = new List<int>();
            var kioskDevice = KioskDevice.Get( checkInLabelPrinterDeviceId, configuraedGroupTypes );

            var values = new LavaDataDictionary();
            values.AddOrReplace( "Kiosk", kioskDevice );
            var options = new LavaRenderOptions { MergeFields = values };

            const string template = "Kiosk CampusId = {{ Kiosk.CampusId }}";
            string outputExpected = $"Kiosk CampusId = {kioskDevice.CampusId}";

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var output = LavaRenderTestHelper.Render( engine, template, options );

                Assert.AreEqual( outputExpected, output );
            } );
        }

        [TestMethod]
        public void KioskDevice_Returns_Device()
        {
            const int checkInLabelPrinterDeviceId = 1;
            var configuraedGroupTypes = new List<int>();
            var kioskDevice = KioskDevice.Get( checkInLabelPrinterDeviceId, configuraedGroupTypes );

            var values = new LavaDataDictionary();
            values.AddOrReplace( "Kiosk", kioskDevice );
            var options = new LavaRenderOptions { MergeFields = values };

            const string template = "Kiosk Device Name = {{ Kiosk.Device.Name }}";
            string outputExpected = $"Kiosk Device Name = {kioskDevice.Device.Name}";

            LavaRenderTestHelper.ExecuteForActiveEngines( engine =>
            {
                var output = LavaRenderTestHelper.Render( engine, template, options );

                Assert.AreEqual( outputExpected, output );
            } );
        }
    }
}
#endif
