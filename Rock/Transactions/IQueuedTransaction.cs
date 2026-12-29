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
namespace Rock.Transactions
{
    /// <summary>
    /// Designates that a transaction wants to know when it will be placed into
    /// the queue.
    /// </summary>
    internal interface IQueuedTransaction
    {
        /// <summary>
        /// Called when the transaction is about to be placed into the queue.
        /// </summary>
        void OnEnqueue();

        /// <summary>
        /// Called when the transaction has been removed from the queue without
        /// being executed. Anything stored by <see cref="OnEnqueue"/> must be
        /// thrown away.
        /// </summary>
        void OnDiscard();
    }
}
