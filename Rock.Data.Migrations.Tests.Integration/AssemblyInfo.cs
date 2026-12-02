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
using Microsoft.VisualStudio.TestTools.UnitTesting;

/*
    12/2/26 - CLAUDE

    Test classes run in parallel; tests within a class still run one at a
    time, which is the setting these tests were checked with. This is safe
    because nothing here swaps
    RockApp.Current: it is set once in MigrationTestInitializer, and the
    tests call SqlMigrationRunner.Run directly.

    Reason: Cut the run time of the migration tests.
*/
[assembly: Parallelize( Workers = 0, Scope = ExecutionScope.ClassLevel )]
