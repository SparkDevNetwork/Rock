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

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// The church's chat settings. Two halves: the settings an administrator owns,
    /// and the half the platform issues when chat is enabled, which the administrator
    /// sees but never types.
    /// </summary>
    internal sealed class ChatPlatformConfiguration
    {
        #region Church half

        /// <summary>
        /// Whether a person's public profile details, their email, mobile phone, badges and the
        /// profile card template, are visible to other people by default. A person's own setting
        /// wins where they have one.
        /// </summary>
        public bool AreChatProfilesVisible { get; set; }

        /// <summary>
        /// Whether a person may be direct messaged by anyone by default.
        /// A person's own setting wins where they have one.
        /// </summary>
        public bool IsOpenDirectMessagingAllowed { get; set; }

        /// <summary>
        /// The youngest age that may use chat at all, or null for no limit.
        /// A person whose birthdate is unknown is refused rather than allowed.
        /// </summary>
        public int? MinimumAge { get; set; }

        /// <summary>
        /// A Data View naming the people who may start a direct message, or null when
        /// anyone may.
        /// </summary>
        public Guid? DirectMessageAccessDataViewGuid { get; set; }

        /// <summary>
        /// Data Views whose members carry a badge in chat.
        /// </summary>
        public List<Guid> ChatBadgeDataViewGuids { get; set; }

        /// <summary>
        /// The Lava drawn on a person's profile card below their contact details, only when they
        /// show their public profile details, or blank for none.
        /// </summary>
        public string ProfileCardLavaTemplate { get; set; }

        /// <summary>
        /// The Lava commands that template may run. None unless the church names them.
        /// </summary>
        public List<string> ProfileCardEnabledLavaCommands { get; set; }

        /// <summary>
        /// Whether people may search for and send GIFs. Off until the church turns it on; the search
        /// itself is Spark's, so no vendor key is held here.
        /// </summary>
        public bool AreGifsEnabled { get; set; }

        /// <summary>
        /// The destination for which the platform last confirmed a resend of current totals.
        /// </summary>
        public Guid? LastResentPointsAttributeGuid { get; set; }

        /// <summary>
        /// Whether a person away from chat is emailed the mentions and direct messages they missed.
        /// On unless the church turns it off: settings stored before it existed carry no value, and
        /// reading them leaves this one as it starts.
        /// </summary>
        public bool IsMissedEmailEnabled { get; set; } = true;

        /// <summary>
        /// The page that holds the chat block, which every link in a missed chat email opens, or
        /// null where none is chosen.
        /// </summary>
        public Guid? ChatPageGuid { get; set; }

        /// <summary>
        /// Whether a message's first link shows a preview of the page it opens: its site, title and
        /// description, read once by the chat platform and never by a reader's browser. Off until
        /// the church turns it on.
        /// </summary>
        public bool AreLinkPreviewsEnabled { get; set; }

        /// <summary>
        /// Whether a person may let their own AI use their chat. Off until the church turns it on,
        /// and read at every call an AI makes, so turning it off stops them all at once.
        /// </summary>
        public bool IsAiConnectionAllowed { get; set; }

        /// <summary>
        /// Whether the desktop app's Test build may sign in to this site. Its address back from the
        /// browser is one that any program can claim, so this stays off for a church. No screen has
        /// it: a site used for testing gets it in its stored settings by hand, and every save keeps it.
        /// </summary>
        public bool IsDesktopTestAppAllowed { get; set; }

        #endregion Church half

        #region Platform half

        /// <summary>
        /// The church's id on the chat platform.
        /// </summary>
        public Guid? TenantId { get; set; }

        /// <summary>
        /// The chat platform project this church talks to.
        /// </summary>
        public string ProjectUrl { get; set; }

        /// <summary>
        /// The key the browser presents to that project. Public by design.
        /// </summary>
        public string PublishableKey { get; set; }

        /// <summary>
        /// The id of the key pair registered for this church.
        /// </summary>
        public string Kid { get; set; }

        /// <summary>
        /// The church's private signing key, as a JWK. Delivered when chat was enabled,
        /// held encrypted at rest and decrypted only in memory; it never reaches a view
        /// model or a log line. It sits with the platform half because the same writer
        /// owns both, which is what keeps the settings screen from ever touching it.
        /// </summary>
        public string PrivateKey { get; set; }

        /// <summary>
        /// The database chat was turned on for, as
        /// <see cref="ChatPlatformConfigurationService.ReadDatabaseIdentity"/> names it, or null
        /// where chat was turned on before this was kept.
        /// </summary>
        public string DatabaseIdentity { get; set; }

        /// <summary>
        /// The time the chat platform would rather not hear from this church before, as it last
        /// advised. Null where it has not asked for one.
        /// </summary>
        public DateTimeOffset? SyncBackoffUntil { get; set; }

        #endregion Platform half

        /// <summary>
        /// True once this church has been set up on the chat platform, whether or not
        /// Rock can use what it was given. Asked by the Enable path alone, and the only
        /// question it may ask: a database restored onto an installation with a
        /// different encryption key cannot read the signing key, so it cannot chat, but
        /// the church is still live on the platform and setting it up a second time
        /// would strand the first.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool HasBeenEnabled => TenantId.HasValue;

        /// <summary>
        /// True when these settings were stored by a different database than the one Rock is
        /// running on, which is what a test copy of a church's Rock looks like. It holds the
        /// live church's key, so everything it did would be done to the live church. Set when
        /// the settings are read.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsOnAnotherDatabase { get; set; }

        /// <summary>
        /// What a job or Sync Now says where <see cref="IsOnAnotherDatabase"/> is true.
        /// </summary>
        internal const string OnAnotherDatabaseSentence = "Chat is paused, because this Rock runs on a different database than the one chat was turned on for. Chat Configuration says what to do.";

        /// <summary>
        /// True when Rock could not read which database it is running on, so whether this is a copy
        /// is not known. People keep their chat, and what Rock sends as the church waits until it
        /// is. Set when the settings are read.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsDatabaseUnreadable { get; set; }

        /// <summary>
        /// What a job or the settings page says where <see cref="IsDatabaseUnreadable"/> is true.
        /// </summary>
        internal const string DatabaseUnreadableSentence = "Chat could not read which database this Rock runs on, so it waits to send. It tries again by itself. If this keeps happening, open Exception List for the cause, and check that the login Rock uses for SQL Server may read sys.databases.";

        /// <summary>
        /// True when chat has everything it needs to run: a church to be, somewhere to
        /// reach, a key the browser may use, a key to sign with, and the database it was
        /// turned on for. One question with one answer for everything that runs chat,
        /// because the configuration screen and the session gates both ask it and a church
        /// that saw two different answers could not be told why.
        /// </summary>
        /// <remarks>
        /// Not the question Enable asks. The two disagree on a church whose stored key this
        /// installation cannot decrypt, and on a copy of a church's database: each is set up
        /// and it cannot chat. Both answers are true, and the alternative, a single answer,
        /// would offer that church an Enable that strands the tenant it already has.
        /// </remarks>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsConfigured => HasCredentials && !IsOnAnotherDatabase;

        /// <summary>
        /// True when this church holds everything the platform gave it, in a form Rock can use.
        /// </summary>
        private bool HasCredentials =>
            TenantId.HasValue
            && !string.IsNullOrWhiteSpace( PrivateKey )
            && !string.IsNullOrWhiteSpace( ProjectUrl )
            && !string.IsNullOrWhiteSpace( PublishableKey );

        /// <summary>
        /// True when this church has been set up on the chat platform and Rock cannot use
        /// what it was given, most often because the database was restored onto an
        /// installation with a different encryption key, so the signing key reads as absent.
        /// Named once so both admin screens say the same thing about it.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsEnabledWithoutCredentials => HasBeenEnabled && !HasCredentials;

        /// <summary>
        /// Whether Group Type Detail shows and saves a group type's chat settings, which is when
        /// either this platform or the chat provider Rock shipped before it is configured.
        /// </summary>
        /// <param name="isPreviousProviderEnabled">Whether the chat provider Rock shipped before this one is configured.</param>
        /// <returns>True when either provider is configured.</returns>
        public bool IsChatSectionShown( bool isPreviousProviderEnabled )
        {
            return isPreviousProviderEnabled || IsConfigured;
        }
    }
}
