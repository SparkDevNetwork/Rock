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
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Model;
using Rock.Transactions;

namespace Rock.Tests.Transactions
{
    [TestClass]
    public class RockQueueTests
    {
        private const string MarkerValue = "transaction-body-marker-41ad";

        [TestInitialize]
        public void TestInitialize()
        {
            RockQueue.Clear();
        }

        [TestCleanup]
        public void TestCleanup()
        {
            RockQueue.Clear();
        }

        [TestMethod]
        public void Drain_WithFailingTransaction_ReportsTypeAndInnerException()
        {
            var errors = new List<Exception>();

            RockQueue.Enqueue( new ThrowingTransaction { Marker = MarkerValue } );
            RockQueue.Drain( e => errors.Add( e ) );

            Assert.HasCount( 1, errors );
            Assert.Contains( nameof( ThrowingTransaction ), errors[0].Message );
            Assert.IsInstanceOfType( errors[0].InnerException, typeof( InvalidOperationException ) );
        }

        [TestMethod]
        public void Drain_WithFailingTransaction_DoesNotIncludeTransactionContents()
        {
            var errors = new List<Exception>();

            RockQueue.Enqueue( new ThrowingTransaction { Marker = MarkerValue } );
            RockQueue.Drain( e => errors.Add( e ) );

            Assert.HasCount( 1, errors );
            Assert.DoesNotContain( MarkerValue, errors[0].Message, "The error message should not contain the transaction contents." );
        }

        [TestMethod]
        [DataRow( false )]
        [DataRow( true )]
        public void Clear_WithAggregateTransaction_DiscardsItsItem( bool useFastQueue )
        {
            var processedItems = new List<string>();

            RockQueue.Enqueue( new RecordingTransaction( ("discarded", processedItems) ), useFastQueue );
            RockQueue.Clear();
            RockQueue.Enqueue( new RecordingTransaction( ("kept", processedItems) ) );
            RockQueue.Drain( e => throw e );

            CollectionAssert.AreEqual( new[] { "kept" }, processedItems );
        }

        [TestMethod]
        public void Clear_WithAggregateAsyncTransaction_DiscardsItsItem()
        {
            var processedItems = new List<string>();

            RockQueue.Enqueue( new RecordingAsyncTransaction( ("discarded", processedItems) ) );
            RockQueue.Clear();
            RockQueue.Enqueue( new RecordingAsyncTransaction( ("kept", processedItems) ) );
            RockQueue.Drain( e => throw e );

            CollectionAssert.AreEqual( new[] { "kept" }, processedItems );
        }

        /// <summary>
        /// With nothing left to process, these return before they use the
        /// database, which does not exist in unit tests.
        /// </summary>
        [TestMethod]
        public void Clear_WithTransactionThatStoresItsOwnItems_LeavesNothingToProcess()
        {
            var historyTransaction = new SaveHistoryTransaction( new List<History> { new History() } );
            var dataViewTransaction = new UpdateDataViewStatisticsTransaction( new UpdateDataViewStatisticsTransaction.DataViewInfo { DataViewId = 1 } );

            RockQueue.Clear();

            historyTransaction.Execute();
            dataViewTransaction.Execute();
        }

        private class RecordingTransaction : AggregateTransaction<(string Name, List<string> ProcessedItems)>
        {
            public RecordingTransaction( (string Name, List<string> ProcessedItems) item )
                : base( item )
            {
            }

            protected override void Execute( IList<(string Name, List<string> ProcessedItems)> items )
            {
                items.ToList().ForEach( i => i.ProcessedItems.Add( i.Name ) );
            }
        }

        private class RecordingAsyncTransaction : AggregateAsyncTransaction<(string Name, List<string> ProcessedItems)>
        {
            public RecordingAsyncTransaction( (string Name, List<string> ProcessedItems) item )
                : base( item )
            {
            }

            protected override Task ExecuteAsync( IList<(string Name, List<string> ProcessedItems)> items )
            {
                items.ToList().ForEach( i => i.ProcessedItems.Add( i.Name ) );

                return Task.CompletedTask;
            }
        }

        public class ThrowingTransaction : ITransaction
        {
            public string Marker { get; set; }

            public void Execute()
            {
                throw new InvalidOperationException( "Test failure." );
            }
        }
    }
}
