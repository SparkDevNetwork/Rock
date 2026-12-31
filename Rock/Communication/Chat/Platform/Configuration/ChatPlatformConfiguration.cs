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
        /// A person whose birthdate is unknown is asked for it before they enter.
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
        /// The binary file of the picture shown beside each point, or null for a plain "+1".
        /// </summary>
        public Guid? PointsIconGuid { get; set; }

        /// <summary>
        /// The Person attribute each person's total is written to, or null for Rock's own Chat Points.
        /// </summary>
        public Guid? PointsAttributeGuid { get; set; }

        /// <summary>
        /// The destination for which the platform last confirmed a resend of current totals.
        /// </summary>
        public Guid? LastResentPointsAttributeGuid { get; set; }

        /// <summary>
        /// Whether a person away from chat is emailed the mentions and direct messages they missed.
        /// Off until the church turns it on, so that no update starts sending email by itself.
        /// </summary>
        public bool IsMissedEmailEnabled { get; set; }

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
        /// Where View Profile leads, with {PersonGuid} or {PersonId} in the place of the person, or
        /// null for Rock's own person page.
        /// </summary>
        public string ViewProfileAddress { get; set; }

        /// <summary>
        /// The links the church adds to the menu a person opens on their own name. Null where it never
        /// saved any, and then the menu has the link chat ships; empty where it took them all out.
        /// </summary>
        public List<ChatMenuLink> MenuLinks { get; set; }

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

        #region Whether chat runs

        /// <summary>
        /// Whether the organization wants chat on. Only turning chat on or off changes it: neither a
        /// subscription that ends nor a pause does, so nothing but a person turns chat back on.
        /// </summary>
        /// <remarks>
        /// Settings that name a tenant and say nothing of this are from before it was kept, when an
        /// organization that was set up had chat on. They still turn up where nothing could read them
        /// during the update and they were repaired afterwards.
        /// </remarks>
        public bool IsWanted
        {
            get => _isWanted ?? TenantId.HasValue;
            set => _isWanted = value;
        }

        private bool? _isWanted;

        /// <summary>
        /// Whether the chat platform last said that people may use this organization's chat. Where
        /// nothing is stored of it, as for <see cref="IsWanted"/>.
        /// </summary>
        public bool IsDoorOpen
        {
            get => _isDoorOpen ?? TenantId.HasValue;
            set => _isDoorOpen = value;
        }

        private bool? _isDoorOpen;

        /// <summary>
        /// How many times the platform has closed this organization's chat, as it last said. A
        /// session from before a closing carries a lower number and is refused.
        /// </summary>
        public long DoorEpoch { get; set; }

        /// <summary>
        /// When the subscription ends, or null where no end is known.
        /// </summary>
        public DateTimeOffset? ServiceEndsAt { get; set; }

        /// <summary>
        /// When somebody last asked for chat to open, or null where nobody waits for it. Only a full copy
        /// begun after this opens it: somebody taken out of a room while chat was closed is still in the
        /// one before.
        /// </summary>
        public DateTimeOffset? OpeningSince { get; set; }

        /// <summary>
        /// Whether the platform must still be told to close chat before anything else is asked of it. It is
        /// told once for each closing, since each ends the proof of the copies read before. Whether
        /// everything begun before has ended is then only asked.
        /// </summary>
        public bool IsClosingOwed { get; set; }

        /// <summary>
        /// Why the platform has not yet opened or closed chat as asked, or null where nothing went wrong.
        /// </summary>
        public string DoorFailure { get; set; }

        /// <summary>
        /// When something last changed that the platform must read a full copy after, or null where
        /// nothing waits for one.
        /// </summary>
        public DateTimeOffset? SyncRequiredSince { get; set; }

        /// <summary>
        /// The moment before which nobody begins that copy on its own account, or null where it may
        /// begin at once. Set where a job asked for it, so a job that removes people all day leads to
        /// a copy every few minutes and not one after another.
        /// </summary>
        public DateTimeOffset? SyncDueAt { get; set; }

        /// <summary>
        /// The full copy begun last, stored before anything of it is read, or null where none was.
        /// </summary>
        public ChatSyncCopy LastSyncCopy { get; set; }

        /// <summary>
        /// The newest full copy the platform said it has applied, or null where it said so of none.
        /// </summary>
        public ChatSyncCopy AppliedSyncCopy { get; set; }

        /// <summary>
        /// Why the last full sync failed, or null where it did not.
        /// </summary>
        public string SyncFailure { get; set; }

        /// <summary>
        /// How many people only chat's page kept out of chat when the list of people kept out was last
        /// read, or null where that is not known.
        /// </summary>
        public int? PeopleKeptOutByPageCount { get; set; }

        /// <summary>
        /// Whether the platform saw this Rock go back in time, as restoring a backup does, and
        /// nobody has yet said that chat may go on from it. Somebody removed from a room since the
        /// backup is in it again here.
        /// </summary>
        public bool IsPausedAfterRestore { get; set; }

        /// <summary>
        /// Whether the platform names another Rock as the one this organization's chat belongs to, as it
        /// does to an old server left running after a move. What it sent would bring back people the
        /// new one has removed.
        /// </summary>
        public bool IsHeldByAnotherRock { get; set; }

        /// <summary>
        /// What chat ships that was already shown to this organization once. One that staff then
        /// hid, stopped or closed is never brought back.
        /// </summary>
        public List<Guid> WokenObjectGuids { get; set; }

        /// <summary>
        /// What each thing chat ships was before chat was put to sleep, by its Guid: a job's 1 for one
        /// that ran, a page's <see cref="Rock.Model.DisplayInNavWhen"/>. Null while nothing is asleep
        /// that was awake.
        /// </summary>
        public Dictionary<Guid, int> StatesBeforeSleep { get; set; }

        #endregion Whether chat runs

        #region State

        /// <summary>
        /// Where chat stands, worked out from what is stored and from the database Rock runs on. The
        /// one answer every caller asks, itself or through <see cref="MaySync"/>,
        /// <see cref="IsOpenToPeople"/> and <see cref="AreSettingsShown"/>.
        /// </summary>
        /// <remarks>
        /// The order is the rule. An organization once set up is never <see cref="ChatState.NotSetUp"/>
        /// again, whatever Rock can or cannot read, because setting it up a second time would strand
        /// the tenant it has. A Rock chat does not belong to is paused before anything else is asked.
        /// </remarks>
        [Newtonsoft.Json.JsonIgnore]
        public ChatState State
        {
            get
            {
                if ( !TenantId.HasValue )
                {
                    return ChatState.NotSetUp;
                }

                if ( IsPaused )
                {
                    return ChatState.Paused;
                }

                if ( !HasCredentials || IsDatabaseUnreadable )
                {
                    return ChatState.Unreadable;
                }

                if ( !IsWanted )
                {
                    return IsDoorOpen ? ChatState.Closing : ChatState.Off;
                }

                if ( ServiceEndsAt.HasValue && ServiceEndsAt.Value <= DateTimeOffset.UtcNow )
                {
                    return ChatState.Ended;
                }

                return IsDoorOpen ? ChatState.On : ChatState.Opening;
            }
        }

        /// <summary>
        /// True when Rock may send as this organization: it holds the credentials, and this is the
        /// Rock they belong to. True while chat is closed as well, since it only opens again once
        /// the platform holds a new copy.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool MaySync => IsSyncKept && !IsDatabaseUnreadable;

        /// <summary>
        /// True when a change must reach the platform, now or later. Where <see cref="MaySync"/> is
        /// not true as well, only the database's name is missing, and the change waits for it.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsSyncKept => HasCredentials && !IsPaused;

        /// <summary>
        /// True when people may use chat, and what chat posts or sends for them may go out.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsOpenToPeople => State == ChatState.On;

        /// <summary>
        /// True when Rock's screens show chat's settings: chat is wanted, and this Rock could run
        /// it. Says nothing about whether people may use chat or whether anything may be sent.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool AreSettingsShown => IsWanted && IsSyncKept;

        /// <summary>
        /// True when Rock offers staff what chat ships. Not while chat was never set up, was turned off
        /// or has ended. A pause, or settings that cannot be read, hides nothing: chat is still theirs.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsAwake => TenantId.HasValue && IsWanted && State != ChatState.Ended;

        #endregion State

        /// <summary>
        /// True when these settings were stored by a different database than the one Rock is
        /// running on, which is what a test copy of a church's Rock looks like. It holds the
        /// live church's key, so everything it did would be done to the live church. Set when
        /// the settings are read.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsOnAnotherDatabase { get; set; }

        /// <summary>
        /// True when a person has to say whether this is the Rock chat belongs to, or may go on from
        /// here. Until then nothing is sent and nobody comes in.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsPaused => IsOnAnotherDatabase || IsPausedAfterRestore || IsHeldByAnotherRock;

        /// <summary>
        /// What a job or Sync Now says where <see cref="IsOnAnotherDatabase"/> is true.
        /// </summary>
        internal const string OnAnotherDatabaseSentence = "Chat is paused, because this Rock runs on a different database than the one chat was turned on for. Chat Configuration says what to do.";

        /// <summary>
        /// What a job or Sync Now says where <see cref="IsPausedAfterRestore"/> is true.
        /// </summary>
        internal const string RestoredSentence = "Chat is paused, because this Rock looks like it was restored from a backup, and people removed since then would be let back in. Chat Configuration says what to do.";

        /// <summary>
        /// What a job or Sync Now says where <see cref="IsHeldByAnotherRock"/> is true.
        /// </summary>
        internal const string HeldByAnotherRockSentence = "Chat is paused, because somebody confirmed that this organization's chat moved to another Rock. Chat Configuration says what to do.";

        /// <summary>
        /// What a job or Sync Now says where <see cref="State"/> is <see cref="ChatState.Paused"/>.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        internal string PausedSentence => IsOnAnotherDatabase ? OnAnotherDatabaseSentence
            : IsHeldByAnotherRock ? HeldByAnotherRockSentence
            : RestoredSentence;

        /// <summary>
        /// True when Rock could not read which database it is running on, so whether this is a copy
        /// is not known. Nobody uses chat and nothing is sent as the church until it is. Set when the
        /// settings are read.
        /// </summary>
        [Newtonsoft.Json.JsonIgnore]
        public bool IsDatabaseUnreadable { get; set; }

        /// <summary>
        /// What a job or the settings page says where <see cref="IsDatabaseUnreadable"/> is true.
        /// </summary>
        internal const string DatabaseUnreadableSentence = "Chat could not read which database this Rock runs on, so it is closed and waits to send. It tries again by itself. If this keeps happening, open Exception List for the cause, and check that the login Rock uses for SQL Server may read sys.databases.";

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
        public bool IsEnabledWithoutCredentials => TenantId.HasValue && !HasCredentials;

        /// <summary>
        /// Whether Group Type Detail shows and saves a group type's chat settings, which is when
        /// either this platform's settings are shown or the chat provider Rock shipped before it is
        /// configured.
        /// </summary>
        /// <param name="isPreviousProviderEnabled">Whether the chat provider Rock shipped before this one is configured.</param>
        /// <returns>True when either has settings to show.</returns>
        public bool IsChatSectionShown( bool isPreviousProviderEnabled )
        {
            return isPreviousProviderEnabled || AreSettingsShown;
        }
    }

    /// <summary>
    /// What is kept of one full copy sent to the chat platform.
    /// </summary>
    internal sealed class ChatSyncCopy
    {
        /// <summary>
        /// The id it is sent under, the same however often it is sent.
        /// </summary>
        public Guid SubmissionId { get; set; }

        /// <summary>
        /// When Rock began to read it, by the clock <see cref="ChatPlatformConfiguration.SyncRequiredSince"/>
        /// is set by. It holds everything saved before then.
        /// </summary>
        public DateTimeOffset BeganAt { get; set; }

        /// <summary>
        /// Whether the platform took a list of the people the minimum age keeps out that was read
        /// after it had applied this copy.
        /// </summary>
        public bool IsAgeListTaken { get; set; }
    }
}
