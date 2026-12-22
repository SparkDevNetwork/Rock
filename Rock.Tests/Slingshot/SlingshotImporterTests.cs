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
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Slingshot;

namespace Rock.Tests.Slingshot;

/// <summary>
/// Tests the import of Slingshot files.
/// </summary>
[TestClass]
public class SlingshotImporterTests
{
    [TestMethod]
    [DataRow( @"C:\Import\Person_1.jpg", "image/jpeg" )]
    [DataRow( "Family_2.PNG", "image/png" )]
    [DataRow( "Person_3.gif", "image/gif" )]
    [DataRow( "Person_4.unknown", "application/octet-stream" )]
    [DataRow( "Person_5", "application/octet-stream" )]
    public void GetMimeTypeFromFileName_ReturnsTypeOfExtension( string fileName, string expected )
    {
        var method = typeof( SlingshotImporter ).GetMethod( "GetMimeTypeFromFileName", BindingFlags.NonPublic | BindingFlags.Static );

        Assert.AreEqual( expected, method.Invoke( null, new object[] { fileName } ) );
    }
}
