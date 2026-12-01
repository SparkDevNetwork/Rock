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
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;
using System.Threading;

using Rock.Attribute;
using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Session;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Data;
using Rock.Enums.Controls;
using Rock.Model;
using Rock.Obsidian.UI;
using Rock.Security;
using Rock.Utility;
using Rock.ViewModels.Blocks;
using Rock.ViewModels.Blocks.Communication.Chat.ChatAdministratorReads;
using Rock.ViewModels.Controls;
using Rock.ViewModels.Core.Grid;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// Lists each time a Chat Administrator opened a private chat channel they were not in. The
    /// chat platform records the reads and sends only its ids; every name here is Rock's.
    /// </summary>
    /// <remarks>
    /// Rock's block action endpoint lets a person through with the block's Edit or Administrate in
    /// place of its View, and Edit can be granted on the block itself where the page's rules never
    /// reach. So every action here asks for View itself, and the page's View is the only way in.
    /// Only the block on the reads page answers: anyone with Administrate on a page may add a block
    /// there, and its View would then follow that page.
    /// </remarks>

    [DisplayName( "Chat Administrator Reads" )]
    [Category( "Communication > Chat" )]
    [Description( "Lists each time a Chat Administrator opened a private chat channel they were not in, as the chat platform recorded it." )]
    [IconCssClass( "ti ti-eye" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    [Rock.SystemGuid.EntityTypeGuid( "91ECBBE7-E635-406A-A8F0-9963B03F4222" )]
    [Rock.SystemGuid.BlockTypeGuid( "8330F6E2-FAFC-4EA9-BC33-B3BA41D17C0A" )]
    public class ChatAdministratorReads : RockListBlockType<ChatAdministratorReads.ReadRow>
    {
        #region Keys

        private static class PreferenceKey
        {
            public const string FilterPerson = "filter-person";

            public const string FilterChannel = "filter-channel";

            public const string FilterReadDateRange = "filter-read-date-range";
        }

        #endregion Keys

        #region Fields

        private const string NotAuthorizedMessage = "You are not authorized to view Chat Administrator reads.";

        private const string NotConfiguredMessage = "Chat is not set up for this organization, so there are no reads to list.";

        private static readonly string TooManyAliasesMessage = $"The person in the Person filter has more than {ChatPlatformSyncHelper.PlatformClient.MaximumAdministratorReaderAliases} aliases from merged records, more than the list can filter by. Clear the Person filter and narrow the list by channel or date range instead.";

        // Said for any failed call, so nothing the platform says reaches the screen.
        private const string LoadFailedMessage = "The reads could not be loaded from chat. Try again in a few minutes.";

        // Every page of the list together. An estimate: ten pages, each well under a second.
        private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds( 30 );

        private static readonly SlidingDateRangeBag DefaultReadDateRange = new SlidingDateRangeBag
        {
            RangeType = SlidingDateRangeType.Last,
            TimeUnit = TimeUnitType.Month,
            TimeValue = 12
        };

        private PersonPreferenceCollection _personPreferences;

        private bool? _isViewer;

        #endregion Fields

        #region Properties

        private PersonPreferenceCollection PersonPreferences => _personPreferences ?? ( _personPreferences = this.GetBlockPersonPreferences() );

        /// <summary>
        /// The primary alias of the person the list is filtered to, as the person picker gives it.
        /// </summary>
        private Guid? FilterPerson => PersonPreferences
            .GetValue( PreferenceKey.FilterPerson )
            .FromJsonOrNull<ListItemBag>()?.Value?.AsGuidOrNull();

        /// <summary>
        /// The group the list is filtered to, which is the channel.
        /// </summary>
        private Guid? FilterChannel => PersonPreferences
            .GetValue( PreferenceKey.FilterChannel )
            .FromJsonOrNull<ListItemBag>()?.Value?.AsGuidOrNull();

        private SlidingDateRangeBag FilterReadDateRange => PersonPreferences
            .GetValue( PreferenceKey.FilterReadDateRange )
            .ToSlidingDateRangeBagOrNull();

        /// <summary>
        /// Whether the person asking may read the list here: this is the block on the reads page,
        /// and they may read it through that block, never through the page a request names, which
        /// the block action endpoint takes as any page they may view.
        /// </summary>
        private bool IsViewer => _isViewer ?? ( _isViewer = BlockCache.PageId.HasValue
            && BlockCache.PageId == PageCache.GetId( Rock.SystemGuid.Page.CHAT_ADMINISTRATOR_READS.AsGuid() )
            && MayRead( BlockCache, GetCurrentPerson(), RockContext ) ).Value;

        #endregion Properties

        #region Methods

        /// <summary>
        /// Whether a person may read the list through the reads page or its block. Chat refuses
        /// anyone on the Chat Ban List, Chat Administrators included, so the list of what Chat
        /// Administrators read does too; where Rock cannot say whether they are banned, it refuses.
        /// </summary>
        /// <param name="entry">The reads page, or the block on it.</param>
        /// <param name="person">The person, or null for nobody signed in.</param>
        /// <param name="rockContext">The context the ban is read in.</param>
        /// <returns>Whether they may read it.</returns>
        internal static bool MayRead( ISecured entry, Person person, RockContext rockContext )
        {
            return person != null
                && entry.IsAuthorized( Authorization.VIEW, person )
                && ChatSessionHelper.IsOnBanList( person, rockContext ) == false;
        }

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var box = new ListBlockBox<ChatAdministratorReadsOptionsBag>();

            if ( !IsViewer )
            {
                box.ErrorMessage = NotAuthorizedMessage;
                return box;
            }

            // Said in place of the grid, which could only load to the same sentence.
            if ( !ChatPlatformConfigurationService.Read().IsConfigured )
            {
                box.ErrorMessage = NotConfiguredMessage;
                return box;
            }

            if ( FilterReadDateRange == null )
            {
                PersonPreferences.SetValue( PreferenceKey.FilterReadDateRange, DefaultReadDateRange.ToDelimitedSlidingDateRangeOrNull() );
                PersonPreferences.Save();
            }

            box.Options = new ChatAdministratorReadsOptionsBag
            {
                MaximumReads = ChatPlatformSyncHelper.PlatformClient.MaximumAdministratorReads
            };
            box.GridDefinition = GetGridBuilder().BuildDefinition();

            return box;
        }

        /// <inheritdoc/>
        protected override string RenewSecurityGrantToken()
        {
            return IsViewer ? base.RenewSecurityGrantToken() : string.Empty;
        }

        /// <inheritdoc/>
        protected override IQueryable<ReadRow> GetListQueryable( RockContext rockContext )
        {
            // The rows are the chat platform's, not this database's; GetGridData reads them.
            return Enumerable.Empty<ReadRow>().AsQueryable();
        }

        /// <inheritdoc/>
        protected override GridBuilder<ReadRow> GetGridBuilder()
        {
            // Not WithBlock: its merge, bulk update and communication actions have no place on an
            // audit, and the grid offers none of them without it.
            return new GridBuilder<ReadRow>()
                .AddTextField( "key", r => r.Key )
                .AddField( "person", r => r.Person )
                .AddTextField( "channel", r => r.ChannelName )
                .AddDateTimeField( "readAt", r => r.ReadAt );
        }

        /// <inheritdoc/>
        protected override bool IsAllowedToCreateEntitySet( GridEntitySetBag entitySetBag )
        {
            return false;
        }

        /// <inheritdoc/>
        protected override bool IsAllowedToCreateCommunication( GridCommunicationBag communicationBag )
        {
            return false;
        }

        /// <summary>
        /// The filters as the platform reads them.
        /// </summary>
        private ChatPlatformSyncHelper.AdministratorReadsQuery BuildQuery( RockContext rockContext )
        {
            var range = FilterReadDateRange.Validate( DefaultReadDateRange ).ActualDateRange;

            return new ChatPlatformSyncHelper.AdministratorReadsQuery
            {
                ReaderAliases = FilterPerson.HasValue ? AliasesOfPersonHolding( FilterPerson.Value, rockContext ) : null,
                ChannelId = FilterChannel,
                From = range.Start?.ToRockDateTimeOffset(),

                // Rock's range ends a millisecond before the day, month or year after it, and its
                // lists take that end as included; the platform's end is excluded, so it is that
                // millisecond on.
                To = range.End?.AddMilliseconds( 1 ).ToRockDateTimeOffset()
            };
        }

        /// <summary>
        /// Every alias the person holding this one holds, since a read is recorded under whichever
        /// alias the reader held then and a merge since may have moved it. An alias Rock no longer
        /// has is asked for alone, never dropped, which would list everyone.
        /// </summary>
        private static List<Guid> AliasesOfPersonHolding( Guid aliasGuid, RockContext rockContext )
        {
            var aliasService = new PersonAliasService( rockContext );
            var personId = aliasService.Queryable()
                .Where( a => a.Guid == aliasGuid )
                .Select( a => ( int? ) a.PersonId )
                .FirstOrDefault();

            if ( !personId.HasValue )
            {
                return new List<Guid> { aliasGuid };
            }

            return aliasService.Queryable()
                .Where( a => a.PersonId == personId.Value )
                .Select( a => a.Guid )
                .ToList();
        }

        /// <summary>
        /// Names the platform's ids: an alias by the person who holds it now, a channel by its
        /// group's current name, else the name it had when read, marked deleted.
        /// </summary>
        private static List<ReadRow> ToRows( List<ChatPlatformSyncHelper.AdministratorRead> reads, RockContext rockContext )
        {
            // A few distinct readers and channels however many reads: administrators times the
            // private channels they opened.
            var aliasGuids = reads.Select( r => r.ReaderAlias ).Distinct().ToList();
            var channelGuids = reads.Select( r => r.ChannelId ).Distinct().ToList();

            var people = new PersonAliasService( rockContext ).Queryable().AsNoTracking()
                .Where( a => aliasGuids.Contains( a.Guid ) )
                .Select( a => new
                {
                    a.Guid,
                    a.Person.Id,
                    a.Person.NickName,
                    a.Person.LastName,
                    a.Person.PhotoId,
                    a.Person.Age,
                    a.Person.Gender,
                    a.Person.RecordTypeValueId,
                    a.Person.AgeClassification,
                    a.Person.ConnectionStatusValueId
                } )
                .ToList()
                .ToDictionary( p => p.Guid, p => ToPersonField( p.Id, p.NickName, p.LastName, p.PhotoId, p.Age, p.Gender, p.RecordTypeValueId, p.AgeClassification, p.ConnectionStatusValueId ) );

            // Archived groups included: an archived channel still has its name.
            var channelNames = new GroupService( rockContext ).AsNoFilter().AsNoTracking()
                .Where( g => channelGuids.Contains( g.Guid ) )
                .Select( g => new { g.Guid, g.Name } )
                .ToList()
                .ToDictionary( g => g.Guid, g => g.Name );

            return reads
                .Select( r => new ReadRow
                {
                    Key = $"{r.ReadAt.UtcTicks}|{r.ReaderAlias}|{r.ChannelId}",
                    Person = people.TryGetValue( r.ReaderAlias, out var person ) ? person : new PersonFieldBag { NickName = "Unknown person", LastName = string.Empty },
                    ChannelName = channelNames.TryGetValue( r.ChannelId, out var name ) ? name : $"{r.ChannelName} (deleted)",
                    ReadAt = r.ReadAt.ToOrganizationDateTime()
                } )
                .ToList();
        }

        /// <summary>
        /// A person as the grid's person column shows them, as Audit List builds it.
        /// </summary>
        private static PersonFieldBag ToPersonField( int id, string nickName, string lastName, int? photoId, int? age, Gender gender, int? recordTypeValueId, AgeClassification ageClassification, int? connectionStatusValueId )
        {
            var initials = $"{nickName.Truncate( 1, false )}{lastName.Truncate( 1, false )}";

            return new PersonFieldBag
            {
                IdKey = IdHasher.Instance.GetHash( id ),
                NickName = nickName,
                LastName = lastName,
                PhotoUrl = Person.GetPersonPhotoUrl( initials, photoId, age, gender, recordTypeValueId, ageClassification ),
                ConnectionStatus = connectionStatusValueId.HasValue ? DefinedValueCache.Get( connectionStatusValueId.Value )?.Value : null
            };
        }

        #endregion Methods

        #region Block Actions

        /// <summary>
        /// Gets the reads the filters ask for. A failed load is an error, never an empty grid: an
        /// empty audit would read as nobody having read anything.
        /// </summary>
        /// <returns>The grid's rows, or a refusal or error.</returns>
        /// <remarks>
        /// Chat not set up and a filter the platform would refuse are told as they are, a bad
        /// request, since asking again changes nothing; only a call that failed is a server error.
        /// </remarks>
        public override BlockActionResult GetGridData()
        {
            if ( !IsViewer )
            {
                return ActionForbidden( NotAuthorizedMessage );
            }

            var configuration = ChatPlatformConfigurationService.Read();
            if ( !configuration.IsConfigured )
            {
                return ActionBadRequest( NotConfiguredMessage );
            }

            var query = BuildQuery( RockContext );
            if ( query.ReaderAliases?.Count > ChatPlatformSyncHelper.PlatformClient.MaximumAdministratorReaderAliases )
            {
                return ActionBadRequest( TooManyAliasesMessage );
            }

            ChatPlatformSyncHelper.AdministratorReads reads;

            // The grid asks synchronously, so the list is waited on here, without capturing the
            // request's context, as the token exchange is.
            using ( var timeout = new CancellationTokenSource( ReadTimeout ) )
            {
                reads = ChatPlatformSyncHelper.ReadAdministratorReadsAsync( configuration, query, timeout.Token ).ConfigureAwait( false ).GetAwaiter().GetResult();
            }

            if ( reads.Failure != null )
            {
                // The failure names a code or a transport error, never the platform's sentence.
                ExceptionLogService.LogException( new InvalidOperationException( "Chat Administrator Reads could not be listed: " + reads.Failure ) );
                return ActionInternalServerError( LoadFailedMessage );
            }

            return ActionOk( GetGridBuilder().Build( ToRows( reads.Reads, RockContext ) ) );
        }

        /// <inheritdoc/>
        public override BlockActionResult CreateGridEntitySet( GridEntitySetBag entitySet )
        {
            return IsViewer ? base.CreateGridEntitySet( entitySet ) : ActionForbidden( NotAuthorizedMessage );
        }

        /// <inheritdoc/>
        public override BlockActionResult CreateGridCommunication( GridCommunicationBag communication )
        {
            return IsViewer ? base.CreateGridCommunication( communication ) : ActionForbidden( NotAuthorizedMessage );
        }

        #endregion Block Actions

        #region Helper Classes

        /// <summary>
        /// One read as the grid shows it.
        /// </summary>
        public class ReadRow
        {
            /// <summary>
            /// Gets or sets what tells this row from every other: one reader reads one channel once.
            /// </summary>
            public string Key { get; set; }

            /// <summary>
            /// Gets or sets who read it, or an unknown person.
            /// </summary>
            public PersonFieldBag Person { get; set; }

            /// <summary>
            /// Gets or sets the channel's name.
            /// </summary>
            public string ChannelName { get; set; }

            /// <summary>
            /// Gets or sets when it was read, in the organization's time.
            /// </summary>
            public DateTime ReadAt { get; set; }
        }

        #endregion Helper Classes
    }
}
