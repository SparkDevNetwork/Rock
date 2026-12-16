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

namespace Rock.Tests.Integration.TestFramework.Database.Initializer
{
    /// <summary>
    /// Initializes an empty database with the Rock Sample Data package, the
    /// same data the Docker test image is built with.
    /// </summary>
    public class SampleDataset : ITestDatabaseInitializer
    {
        /// <inheritdoc/>
        public string DatasetIdentifier => TestSampleDataPackage.GetIdentity();

        /// <inheritdoc/>
        public void Initialize()
        {
            TestSampleDataLoader.Load();
        }
    }
}
