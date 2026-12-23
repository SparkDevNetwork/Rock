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
using System.Threading;
using System.Threading.Tasks;

using Rock.Model;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// What became of a press that enables chat, turns it off or on, or confirms this Rock.
    /// </summary>
    internal sealed class LifecycleResult
    {
        /// <summary>
        /// Whether Rock did what was asked. Chat may still be opening or closing: see <see cref="State"/>.
        /// </summary>
        public bool IsSuccess { get; set; }

        /// <summary>
        /// Why nothing was done, for the person who pressed, or null.
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Where chat stands now.
        /// </summary>
        public ChatState State { get; set; }
    }

    /// <summary>
    /// Enables chat, turns it off and on, and has it go on after a move or a restore. It only puts the
    /// steps in order: the settings, what chat ships, the sync and the platform's door each have their
    /// own owner.
    /// </summary>
    /// <remarks>
    /// Each press saves what is wanted in one transaction and then tells the platform, which alone
    /// decides whether people may come in. Where the platform cannot be told, or is not ready,
    /// <see cref="Continue"/> goes on until it is, also after Rock starts again.
    /// </remarks>
    internal static class ChatLifecycle
    {
        internal const string NotAdministratorMessage = "A Rock administrator can do this.";

        /// <summary>
        /// Whether somebody may enable chat, turn it off or on, or confirm this Rock. A caller with a
        /// request also asks that they signed in themselves.
        /// </summary>
        /// <param name="person">The person, or null for nobody.</param>
        /// <returns>True for a Rock administrator.</returns>
        internal static bool MayManage( Person person )
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Counts what enabling chat would make. Writes nothing.
        /// </summary>
        /// <param name="setup">What the form holds now.</param>
        /// <returns>The counts.</returns>
        internal static SetupPreview Preview( ChatSetup setup )
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Enables chat: Spark sets the organization up, Rock saves everything at once, and the first
        /// full copy follows by itself. Pressed again while it runs, it joins the press before.
        /// </summary>
        /// <param name="setup">What the form holds.</param>
        /// <param name="by">Who presses.</param>
        /// <param name="token">Ends the call to Spark.</param>
        /// <returns>What became of it. Where it fails, nothing in Rock has changed and it may be pressed again.</returns>
        internal static Task<LifecycleResult> EnableAsync( ChatSetup setup, Person by, CancellationToken token )
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Turns chat off. Nobody can use it from the moment this is saved, on any of Rock's servers.
        /// Everything is kept.
        /// </summary>
        /// <param name="by">Who presses.</param>
        /// <returns>
        /// What became of it. <see cref="ChatState.Off"/> once the platform has confirmed that nothing
        /// begun before is left; until then <see cref="ChatState.Closing"/>, which goes on by itself.
        /// </returns>
        internal static Task<LifecycleResult> TurnOffAsync( Person by )
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Turns chat on again. It opens once the platform holds a full copy read after this, so that
        /// nobody removed while it was off comes back in, and once the sessions from before have ended.
        /// </summary>
        /// <param name="by">Who presses.</param>
        /// <returns>What became of it.</returns>
        internal static Task<LifecycleResult> TurnOnAsync( Person by )
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Has chat go on once a Rock administrator said that this Rock moved, or that it may go on from a
        /// restored backup.
        /// </summary>
        /// <remarks>
        /// In this order. The platform closes chat, so that nobody reads and nothing is sent on what it
        /// held before. It is told this Rock's name, forgets how far Rock had come and stops listening to
        /// any other Rock. Then a full copy is required, and chat opens only with one read after that:
        /// the platform itself does not ask when a copy was read.
        /// </remarks>
        /// <param name="by">Who presses.</param>
        /// <returns>What became of it. Safe to repeat.</returns>
        internal static Task<LifecycleResult> ConfirmMovedAsync( Person by )
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// Finishes an opening or a closing the platform has not confirmed, and learns that a
        /// subscription ended or was renewed. Called at every start of Rock, after every full sync and by
        /// the chat card. Returns at once.
        /// </summary>
        internal static void Continue()
        {
            throw new NotImplementedException();
        }
    }
}
