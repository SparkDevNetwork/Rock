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
using System.Linq;
using System.Reflection;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Address;
using Rock.Attribute;
using Rock.Communication.Transport;
using Rock.IpAddress;
using Rock.Jobs;
using Rock.Storage.AssetStorage;
using Rock.Storage.Provider;
using Rock.UniversalSearch.IndexComponents;

namespace Rock.Tests.Security
{
    /// <summary>
    /// Tests that the secret settings of the integration components are
    /// stored encrypted and edited in a masked box.
    /// </summary>
    [TestClass]
    public class IntegrationSecretAttributeTests
    {
        [DataTestMethod]
        [DataRow( typeof( SendGridHttp ), "APIKey" )]
        [DataRow( typeof( SmartyStreets ), "AuthToken" )]
        [DataRow( typeof( SmartyStreetsInternational ), "AuthToken" )]
        [DataRow( typeof( IpRegistry ), "APIKey" )]
#if REVIEW_NETFRAMEWORK
        [DataRow( typeof( AmazonS3Component ), "AWSSecretKey" )]
#endif
        [DataRow( typeof( AzureBlobStorage ), "AccountKey" )]
        [DataRow( typeof( IndexRockSite ), "Password" )]
        [DataRow( typeof( Rock.UniversalSearch.IndexComponents.Elasticsearch ), "Password" )]
        public void IntegrationSecret_IsEncryptedPasswordField( Type componentType, string attributeKey )
        {
            var attribute = componentType.GetCustomAttributes<FieldAttribute>()
                .SingleOrDefault( a => a.Key == attributeKey );

            Assert.IsNotNull( attribute, $"{componentType.Name} has no {attributeKey} attribute." );
            Assert.IsInstanceOfType( attribute, typeof( EncryptedTextFieldAttribute ) );
            Assert.IsTrue( ( ( EncryptedTextFieldAttribute ) attribute ).IsPassword );
        }
    }
}
