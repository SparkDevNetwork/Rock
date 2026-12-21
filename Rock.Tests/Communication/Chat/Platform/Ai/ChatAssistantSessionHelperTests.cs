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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Ai;
using Rock.Model;
using Rock.Tests.Shared.TestFramework;

namespace Rock.Tests.Communication.Chat.Platform.Ai
{
    /// <summary>
    /// Which of the assistant's conversations are past their day.
    /// </summary>
    [TestClass]
    public class ChatAssistantSessionHelperTests
    {
        [TestMethod]
        public void OldSessions_AreTheChatAssistantsOwn_ByWhenTheyBegan()
        {
            var rockContext = MockDatabaseHelper.CreateRockContextMock().Object;
            var now = new DateTime( 2026, 12, 21, 12, 0, 0 );
            var assistant = new AIAgent { Id = 1, Guid = ChatAssistantSessionHelper.AgentGuid.AsGuid() };
            var another = new AIAgent { Id = 2, Guid = Guid.NewGuid() };

            void Seed( int id, AIAgent agent, double hoursOld, double lastMessageHoursAgo )
            {
                rockContext.Set<AIAgentSession>().Add( new AIAgentSession { Id = id, AIAgentId = agent.Id, AIAgent = agent, StartDateTime = now.AddHours( -hoursOld ), LastMessageDateTime = now.AddHours( -lastMessageHoursAgo ) } );
            }

            Seed( 1, assistant, 25, 25 );
            Seed( 2, assistant, 200, 0 );
            Seed( 3, assistant, 23, 0 );
            Seed( 4, another, 200, 200 );

            CollectionAssert.AreEquivalent( new[] { 1, 2 }, ChatAssistantSessionHelper.OldSessions( rockContext, now ).Select( s => s.Id ).ToList() );
        }
    }
}
