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
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Routing;

using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Communication.Chat.Platform.Shipped;
using Rock.Communication.Chat.Platform.Contract;
using Rock.Communication.Chat.Platform.Sync;
using Rock.Configuration;
using Rock.Data;
using Rock.Jobs;
using Rock.Model;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Sync
{
    /// <summary>
    /// A small church made on the spot, and the reading the projection takes of it.
    /// </summary>
    /// <remarks>
    /// Everything it makes carries one foreign key, and everything with that foreign key is deleted
    /// when it is disposed. The projection reads the whole database, so these tests find their own
    /// rows by the identifiers they made rather than by position or by count.
    /// </remarks>
    internal sealed class ChatSyncProjectionFixture : IDisposable
    {
        #region Fields

        private readonly List<int> _createdGroupTypeIds = new List<int>();

        private readonly List<int> _createdFamilyGroupIds = new List<int>();

        private readonly List<Guid> _badgeDataViewGuids = new List<Guid>();

        private readonly List<Action<RockContext>> _restores = new List<Action<RockContext>>();

        #endregion Fields

        #region Constructors

        /// <summary>
        /// Makes the group types the tests hang their channels off.
        /// </summary>
        public ChatSyncProjectionFixture()
        {
            ForeignKey = "chat-sync-projection " + Guid.NewGuid();

            using ( var rockContext = new RockContext() )
            {
                SharedGroupTypeId = AddChatGroupType( rockContext, "Chat Shared Channel Fixture", null );

                var directMessageGuid = Rock.SystemGuid.GroupType.GROUPTYPE_CHAT_DIRECT_MESSAGE.AsGuid();
                var directMessage = new GroupTypeService( rockContext ).Queryable().FirstOrDefault( t => t.Guid == directMessageGuid );

                if ( directMessage == null )
                {
                    // The projection asks whether a group type is the direct message one by its
                    // guid, so a stand-in with a different guid would not be a direct message at
                    // all and every invariant below would pass by accident.
                    DirectMessageGroupTypeId = AddChatGroupType( rockContext, "Chat Direct Message Fixture", directMessageGuid );
                }
                else
                {
                    DirectMessageGroupTypeId = directMessage.Id;
                }
            }

            // Chat is offered only to a church that gave Rock its public address, and the test
            // database holds the one Rock ships.
            if ( ChatAddress.PublicRoot() == null )
            {
                GlobalAttributesCache.Get().SetValue( "PublicApplicationRoot", "https://rock.example.org/", true );
                _restores.Add( context =>
                {
                    context.Database.ExecuteSqlCommand( "DELETE v FROM [AttributeValue] v JOIN [Attribute] a ON a.[Id] = v.[AttributeId] WHERE a.[Key] = 'PublicApplicationRoot' AND a.[EntityTypeId] IS NULL" );
                    GlobalAttributesCache.Remove();
                } );
            }
        }

        #endregion Constructors

        #region Properties

        /// <summary>
        /// The mark every row this fixture made carries.
        /// </summary>
        public string ForeignKey { get; }

        /// <summary>
        /// A group type that allows chat on every one of its groups.
        /// </summary>
        public int SharedGroupTypeId { get; }

        /// <summary>
        /// The direct message group type, as the projection recognises it.
        /// </summary>
        public int DirectMessageGroupTypeId { get; }

        #endregion Properties

        #region Methods

        /// <summary>
        /// Adds a group of one of this fixture's types.
        /// </summary>
        /// <param name="groupTypeId">The type.</param>
        /// <param name="name">The name, which may be blank.</param>
        /// <param name="edit">Anything else to set before it is saved.</param>
        /// <returns>The group's guid.</returns>
        public Guid AddChannel( int groupTypeId, string name, Action<Group> edit = null )
        {
            using ( var rockContext = new RockContext() )
            {
                var group = new Group
                {
                    Guid = Guid.NewGuid(),
                    GroupTypeId = groupTypeId,
                    Name = name,
                    IsActive = true,
                    IsArchived = false,
                    IsSystem = false,
                    ForeignKey = ForeignKey
                };

                edit?.Invoke( group );

                new GroupService( rockContext ).Add( group );
                rockContext.SaveChanges();

                return group.Guid;
            }
        }

        /// <summary>
        /// Adds a person, with the family and primary alias Rock gives every new person.
        /// </summary>
        /// <param name="lastName">A name to tell them apart by.</param>
        /// <returns>The person's id.</returns>
        public int AddPerson( string lastName )
        {
            using ( var rockContext = new RockContext() )
            {
                var person = new Person
                {
                    Guid = Guid.NewGuid(),
                    FirstName = "Projection",
                    LastName = lastName,
                    Gender = Gender.Unknown,
                    ForeignKey = ForeignKey
                };

                // Adding a person makes that person a family, and the family is a group this
                // fixture is responsible for taking away again.
                var family = PersonService.SaveNewPerson( person, rockContext, null, false );
                if ( family != null )
                {
                    _createdFamilyGroupIds.Add( family.Id );
                }

                return person.Id;
            }
        }

        /// <summary>
        /// Adds a second, non-primary alias to a person.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <returns>The new alias's guid.</returns>
        public Guid AddExtraAlias( int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                // No alias person id, because the one that equals the person id is the primary
                // alias and there is a unique index behind that.
                var alias = new PersonAlias
                {
                    Guid = Guid.NewGuid(),
                    PersonId = personId,
                    ForeignKey = ForeignKey
                };

                new PersonAliasService( rockContext ).Add( alias );
                rockContext.SaveChanges();

                return alias.Guid;
            }
        }

        /// <summary>
        /// Adds another role to one of this fixture's group types.
        /// </summary>
        /// <param name="groupTypeId">The type, which must be one this fixture made.</param>
        /// <param name="name">The role's name.</param>
        /// <param name="isLeader">Whether holding the role makes a person a leader of the group.</param>
        /// <returns>The role's id.</returns>
        public int AddRole( int groupTypeId, string name, bool isLeader )
        {
            using ( var rockContext = new RockContext() )
            {
                var role = new GroupTypeRole
                {
                    Guid = Guid.NewGuid(),
                    GroupTypeId = groupTypeId,
                    Name = name,
                    IsLeader = isLeader,
                    ForeignKey = ForeignKey
                };

                rockContext.Set<GroupTypeRole>().Add( role );
                rockContext.SaveChanges();

                return role.Id;
            }
        }

        /// <summary>
        /// Writes whether a role may mention everyone as its row, the form the projection reads it in.
        /// </summary>
        /// <param name="roleId">The role, which must be one this fixture made.</param>
        /// <param name="canMentionAll">Whether holding the role lets a person mention everyone in a channel.</param>
        /// <remarks>
        /// Nothing runs when a role is saved, so the row is the whole of what a change in Group Type
        /// Detail leaves behind for the next reading.
        /// </remarks>
        public void SetRoleCanMentionAllDirectly( int roleId, bool canMentionAll )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand(
                    "UPDATE [GroupTypeRole] SET [CanMentionAll] = @p1 WHERE [Id] = @p0",
                    roleId,
                    canMentionAll );
            }
        }

        /// <summary>
        /// Puts a person in a group.
        /// </summary>
        /// <param name="channelGuid">The group.</param>
        /// <param name="personId">The person.</param>
        /// <param name="edit">Anything else to set before it is saved.</param>
        public void AddMember( Guid channelGuid, int personId, Action<GroupMember> edit = null )
        {
            using ( var rockContext = new RockContext() )
            {
                var group = new GroupService( rockContext ).Queryable( "GroupType" ).First( g => g.Guid == channelGuid );

                var member = new GroupMember
                {
                    Guid = Guid.NewGuid(),
                    GroupId = group.Id,
                    GroupTypeId = group.GroupTypeId,
                    PersonId = personId,
                    GroupRoleId = group.GroupType.DefaultGroupRoleId.Value,
                    GroupMemberStatus = GroupMemberStatus.Active,
                    IsArchived = false,
                    ForeignKey = ForeignKey
                };

                edit?.Invoke( member );

                new GroupMemberService( rockContext ).Add( member );
                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Changes a group this fixture made.
        /// </summary>
        /// <param name="channelGuid">The group.</param>
        /// <param name="edit">What to change.</param>
        public void EditChannel( Guid channelGuid, Action<Group> edit )
        {
            using ( var rockContext = new RockContext() )
            {
                var group = new GroupService( rockContext ).Queryable().First( g => g.Guid == channelGuid );
                edit( group );
                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Writes a group's name past Rock's own validation, for the states a row can only reach
        /// from outside Rock.
        /// </summary>
        /// <param name="channelGuid">The group.</param>
        /// <param name="name">The name to write.</param>
        public void SetChannelNameDirectly( Guid channelGuid, string name )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [Group] SET [Name] = @p1 WHERE [Guid] = @p0", channelGuid, name );
            }
        }

        /// <summary>
        /// Writes a group type's name past Rock's own validation, for the states a row can only
        /// reach from outside Rock.
        /// </summary>
        /// <param name="groupTypeId">The group type this fixture made.</param>
        /// <param name="name">The name to write.</param>
        public void SetGroupTypeNameDirectly( int groupTypeId, string name )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [GroupType] SET [Name] = @p1 WHERE [Id] = @p0", groupTypeId, name );
            }
        }

        /// <summary>
        /// Gives a group an icon, as a file of a binary file type made for it.
        /// </summary>
        /// <param name="channelGuid">The group.</param>
        /// <param name="requiresViewSecurity">Whether the file's type requires view security.</param>
        /// <returns>The file's guid.</returns>
        /// <remarks>
        /// Written as rows rather than saved through Rock, because the projection reads only the
        /// file's guid and its type, and a save would ask a storage provider for content nothing
        /// here reads.
        /// </remarks>
        public Guid SetChannelIcon( Guid channelGuid, bool requiresViewSecurity )
        {
            var fileGuid = Guid.NewGuid();

            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand(
                    "INSERT INTO [BinaryFileType] ( [IsSystem], [Name], [CacheToServerFileSystem], [RequiresViewSecurity], [Guid], [ForeignKey] ) "
                    + "VALUES ( 0, @p0, 0, @p1, NEWID(), @p2 );"
                    + "INSERT INTO [BinaryFile] ( [IsTemporary], [IsSystem], [BinaryFileTypeId], [FileName], [MimeType], [Guid], [ForeignKey] ) "
                    + "VALUES ( 0, 0, SCOPE_IDENTITY(), N'icon.png', N'image/png', @p3, @p2 );"
                    + "UPDATE [Group] SET [ChatChannelAvatarBinaryFileId] = ( SELECT [Id] FROM [BinaryFile] WHERE [Guid] = @p3 ) WHERE [Guid] = @p4;",
                    "Chat icon fixture " + fileGuid.ToString( "N" ).Substring( 0, 8 ),
                    requiresViewSecurity,
                    ForeignKey,
                    fileGuid,
                    channelGuid );
            }

            return fileGuid;
        }

        /// <summary>
        /// Leaves memberships intact and lets the deceased flag vary independently of status.
        /// </summary>
        public void SetRecordStatusDirectly( int personId, string statusGuid, bool deceased )
        {
            using ( var rockContext = new RockContext() )
            {
                var status = statusGuid == null ? ( int? ) null : DefinedValueCache.Get( statusGuid.AsGuid() ).Id;
                rockContext.Database.ExecuteSqlCommand(
                    "UPDATE [Person] SET [RecordStatusValueId] = @p1, [IsDeceased] = @p2 WHERE [Id] = @p0",
                    personId, ( object ) status ?? DBNull.Value, deceased );
            }
        }

        /// <summary>
        /// Gives a text column another collation than the database's, as one is left with when a
        /// database's collation is changed. Put back when disposed.
        /// </summary>
        /// <param name="table">The table.</param>
        /// <param name="column">The column, which no index may hold.</param>
        /// <param name="type">The column's type, such as NVARCHAR(50).</param>
        /// <param name="nullability">NULL or NOT NULL, as the column has it.</param>
        public void SetOtherCollationDirectly( string table, string column, string type, string nullability )
        {
            var sql = $"ALTER TABLE [{table}] ALTER COLUMN [{column}] {type} COLLATE {{0}} {nullability}";
            _restores.Add( context => context.Database.ExecuteSqlCommand( string.Format( sql, "DATABASE_DEFAULT" ) ) );

            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( string.Format( sql, "Latin1_General_100_CS_AS" ) );
            }
        }

        /// <summary>
        /// Writes a person's nick name past Rock's own save path, for the states a row can only
        /// reach from outside Rock.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <param name="nickName">The nick name to write.</param>
        public void SetNickNameDirectly( int personId, string nickName )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [NickName] = @p1 WHERE [Id] = @p0", personId, nickName );
            }
        }

        /// <summary>
        /// Writes a person's last name past Rock's own save path, for the states a row can only
        /// reach from outside Rock.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <param name="lastName">The last name to write.</param>
        public void SetLastNameDirectly( int personId, string lastName )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [Person] SET [LastName] = @p1 WHERE [Id] = @p0", personId, lastName );
            }
        }

        /// <summary>
        /// Puts many more people in a group, each as a copy of one person already in it, written as
        /// rows past Rock's save path so that no save hook sees them.
        /// </summary>
        /// <param name="channelGuid">The group.</param>
        /// <param name="templatePersonId">A person this fixture made who is already a member of the group.</param>
        /// <param name="count">How many people to add.</param>
        /// <remarks>
        /// Each copy gets its own guid and its own primary alias, and carries this fixture's foreign
        /// key, so disposing takes them away with everything else. Columns are copied by name from
        /// the catalog, so a column Rock adds later is copied too.
        /// </remarks>
        public void SeedMembersDirectly( Guid channelGuid, int templatePersonId, int count )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.CommandTimeout = 120;
                rockContext.Database.ExecuteSqlCommand(
                    @"
DECLARE @TemplateMemberId INT = (
    SELECT TOP 1 [GM].[Id]
    FROM [GroupMember] AS [GM]
    INNER JOIN [Group] AS [G] ON [G].[Id] = [GM].[GroupId]
    WHERE [G].[Guid] = @p0 AND [GM].[PersonId] = @p1 );

DECLARE @PersonColumns NVARCHAR(MAX) = (
    SELECT STRING_AGG( QUOTENAME( [name] ), ',' )
    FROM sys.columns
    WHERE [object_id] = OBJECT_ID( 'Person' )
        AND [is_identity] = 0 AND [is_computed] = 0
        AND [name] NOT IN ( 'Guid', 'PrimaryAliasId', 'PrimaryFamilyId', 'GivingGroupId' ) );

DECLARE @MemberColumns NVARCHAR(MAX) = (
    SELECT STRING_AGG( QUOTENAME( [name] ), ',' )
    FROM sys.columns
    WHERE [object_id] = OBJECT_ID( 'GroupMember' )
        AND [is_identity] = 0 AND [is_computed] = 0
        AND [name] NOT IN ( 'Guid', 'PersonId' ) );

CREATE TABLE #Seeded ( [Id] INT NOT NULL );

DECLARE @Sql NVARCHAR(MAX) = N'INSERT INTO [Person] ( ' + @PersonColumns + N', [Guid] ) OUTPUT inserted.[Id] INTO #Seeded '
    + N'SELECT ' + @PersonColumns + N', NEWID() FROM [Person] '
    + N'CROSS JOIN ( SELECT TOP ( @Count ) 1 AS [N] FROM sys.all_objects AS [A] CROSS JOIN sys.all_objects AS [B] ) AS [Numbers] '
    + N'WHERE [Person].[Id] = @TemplatePersonId;';
EXEC sp_executesql @Sql, N'@Count INT, @TemplatePersonId INT', @p2, @p1;

INSERT INTO [PersonAlias] ( [PersonId], [AliasPersonId], [AliasPersonGuid], [Guid], [ForeignKey] )
SELECT [P].[Id], [P].[Id], [P].[Guid], NEWID(), [P].[ForeignKey]
FROM [Person] AS [P]
INNER JOIN #Seeded AS [S] ON [S].[Id] = [P].[Id];

UPDATE [P]
SET [P].[PrimaryAliasId] = [PA].[Id]
FROM [Person] AS [P]
INNER JOIN #Seeded AS [S] ON [S].[Id] = [P].[Id]
INNER JOIN [PersonAlias] AS [PA] ON [PA].[AliasPersonId] = [P].[Id];

SET @Sql = N'INSERT INTO [GroupMember] ( ' + @MemberColumns + N', [PersonId], [Guid] ) '
    + N'SELECT ' + @MemberColumns + N', [S].[Id], NEWID() FROM [GroupMember] CROSS JOIN #Seeded AS [S] '
    + N'WHERE [GroupMember].[Id] = @TemplateMemberId;';
EXEC sp_executesql @Sql, N'@TemplateMemberId INT', @TemplateMemberId;

DROP TABLE #Seeded;",
                    channelGuid,
                    templatePersonId,
                    count );
            }
        }

        /// <summary>
        /// Stores chat settings as enabling chat and the settings screen would, so that code which
        /// reads the church's own settings finds them. Put back when disposed.
        /// </summary>
        /// <param name="configuration">The settings, with the signing key in the clear.</param>
        public void StoreConfiguration( ChatPlatformConfiguration configuration )
        {
            var stored = SystemSettings.GetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION );
            _restores.Add( context => SystemSettings.SetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION, stored ) );

            // Chat is set up only once, so what an earlier call or test left goes first.
            SystemSettings.SetValue( Rock.SystemKey.SystemSetting.CHAT_PLATFORM_CONFIGURATION, string.Empty );
            ChatPlatformConfigurationService.SaveChurchSettings( configuration, ChatPlatformConfigurationService.ChurchSettings.Keys );

            // No screen sets these.
            using ( var rockContext = new RockContext() )
            {
                ChatPlatformConfigurationService.Change( rockContext, saved =>
                {
                    saved.ChatPageGuid = configuration.ChatPageGuid;
                    saved.AreLinkPreviewsEnabled = configuration.AreLinkPreviewsEnabled;
                } );
            }

            using ( KeepRouteTable() )
            {
                EnableAndOpen( new ConnectedServicesChatEntry
                {
                    TenantId = configuration.TenantId.Value,
                    ProjectUrl = configuration.ProjectUrl,
                    PublishableKey = configuration.PublishableKey,
                    Kid = configuration.Kid,
                    PrivateKey = configuration.PrivateKey
                } );
            }

            // Both jobs are installed asleep, and turning chat on wakes them.
            SetJobsActive( true );
            _restores.Add( context => SetJobsActive( false ) );
        }

        /// <summary>
        /// Takes the View right on chat's page from one person, as a church does on the page's own
        /// security screen. Given back when disposed.
        /// </summary>
        /// <param name="personId">The person.</param>
        public void BarFromChatPage( int personId )
        {
            AddChatPageRule( -1, "D", personId );
        }

        /// <summary>
        /// Secures the page chat ships: a rule on who may view it, for one person, one role or
        /// everybody. Taken away again when the fixture ends.
        /// </summary>
        /// <param name="order">Where the rule stands; the first that fits a person decides.</param>
        /// <param name="allowOrDeny">"A" or "D".</param>
        /// <param name="personId">The person it is for, or null.</param>
        /// <param name="groupId">The role it is for, or null.</param>
        public void AddChatPageRule( int order, string allowOrDeny, int? personId = null, int? groupId = null )
        {
            var page = PageCache.Get( Rock.Communication.Chat.Platform.Shipped.ChatAddress.ChatPageGuid.AsGuid() );

            using ( var rockContext = new RockContext() )
            {
                var rule = new Auth
                {
                    EntityTypeId = page.TypeId,
                    EntityId = page.Id,
                    Order = order,
                    Action = Rock.Security.Authorization.VIEW,
                    AllowOrDeny = allowOrDeny,
                    PersonAliasId = personId.HasValue ? new PersonService( rockContext ).Get( personId.Value ).PrimaryAliasId : null,
                    GroupId = groupId,
                    SpecialRole = personId.HasValue || groupId.HasValue ? SpecialRole.None : SpecialRole.AllUsers
                };
                new AuthService( rockContext ).Add( rule );
                rockContext.SaveChanges();

                _restores.Add( context =>
                {
                    context.Database.ExecuteSqlCommand( "DELETE FROM [Auth] WHERE [Id] = @p0", rule.Id );
                    Rock.Security.Authorization.Clear();
                } );
            }

            Rock.Security.Authorization.Clear();
        }

        /// <summary>
        /// Somebody in Rock's own administrators role.
        /// </summary>
        /// <param name="context">The context to read with.</param>
        public static Person RockAdministrator( RockContext context )
        {
            var guid = Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid();

            return new GroupMemberService( context ).Queryable().Where( m => m.Group.Guid == guid ).OrderBy( m => m.Id ).Select( m => m.Person ).First();
        }

        /// <summary>
        /// Stores what enabling chat returned and wakes what chat ships, as enabling does.
        /// </summary>
        /// <param name="entry">The credentials.</param>
        /// <returns>True where chat was not set up before.</returns>
        public static bool Enable( ConnectedServicesChatEntry entry )
        {
            using ( var context = new RockContext() )
            {
                var isFirst = false;
                context.WrapTransaction( () =>
                {
                    isFirst = ChatPlatformConfigurationService.SavePlatformCredentials( context, entry );
                    if ( isFirst )
                    {
                        ChatShippedObjects.Wake( context );
                    }
                } );

                return isFirst;
            }
        }

        /// <summary>
        /// Enables chat, and opens it as the platform would once it holds a copy.
        /// </summary>
        /// <param name="entry">The credentials.</param>
        public static void EnableAndOpen( ConnectedServicesChatEntry entry )
        {
            Enable( entry );

            using ( var context = new RockContext() )
            {
                ChatPlatformConfigurationService.Change( context, stored =>
                {
                    stored.IsDoorOpen = true;
                    stored.OpeningSince = null;
                    stored.SyncRequiredSince = null;
                } );
            }
        }

        /// <summary>
        /// Puts the addresses this process answers to back as they were when disposed. Enabling chat
        /// registers every page's, for the whole test run, and they name the pages of one database.
        /// </summary>
        public static IDisposable KeepRouteTable()
        {
            return new RouteTableKeeper();
        }

        private sealed class RouteTableKeeper : IDisposable
        {
            private readonly List<RouteBase> _routes = RouteTable.Routes.ToList();

            /// <inheritdoc />
            public void Dispose()
            {
                RouteTable.Routes.Clear();
                _routes.ForEach( RouteTable.Routes.Add );
            }
        }

        private static void SetJobsActive( bool isActive )
        {
            var jobs = new[] { Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_SYNC_JOB.AsGuid(), Rock.SystemGuid.ServiceJob.CHAT_PLATFORM_EVENTS_JOB.AsGuid() };

            using ( var rockContext = new RockContext() )
            {
                foreach ( var job in new ServiceJobService( rockContext ).Queryable().Where( j => jobs.Contains( j.Guid ) ) )
                {
                    job.IsActive = isActive;
                }

                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Makes a new signing key pair, as enabling chat gives a church.
        /// </summary>
        /// <param name="kid">The key's id.</param>
        /// <returns>The private key as the settings store it, and the public key as the platform registers it.</returns>
        public static (string PrivateJwk, JObject PublicJwk) CreateSigningKey( string kid )
        {
            using ( var ecdsa = System.Security.Cryptography.ECDsa.Create( System.Security.Cryptography.ECCurve.NamedCurves.nistP256 ) )
            {
                var key = new Microsoft.IdentityModel.Tokens.ECDsaSecurityKey( ecdsa ) { KeyId = kid };
                var jwk = Microsoft.IdentityModel.Tokens.JsonWebKeyConverter.ConvertFromECDsaSecurityKey( key );
                jwk.Kid = kid;
                jwk.Use = "sig";
                jwk.Alg = "ES256";

                var publicJwk = new JObject
                {
                    ["kty"] = "EC",
                    ["crv"] = "P-256",
                    ["kid"] = kid,
                    ["x"] = jwk.X,
                    ["y"] = jwk.Y
                };

                return (JsonConvert.SerializeObject( jwk ), publicJwk);
            }
        }

        /// <summary>
        /// Builds a signed-in request for a block test without writing a real login or cookie.
        /// </summary>
        /// <param name="person">The person signed in.</param>
        /// <param name="response">Where the answer's cookies are kept, for a test that reads them.</param>
        /// <returns>The request.</returns>
        public static Rock.Net.RockRequestContext RequestFor( Person person, Rock.Net.IRockResponseContext response = null )
        {
            var request = response == null ? new Rock.Net.RockRequestContext() : new Rock.Net.RockRequestContext( response );
            var login = new UserLogin { Id = 1, UserName = "chat.test", Person = person, PersonId = person.Id, IsConfirmed = true };
            request.SetPersonSession( new PersonSession
            {
                CreationSource = Rock.Enums.Security.PersonSessionCreationSource.Component,
                UserLoginId = login.Id,
                UserLogin = login,
                PersonAlias = new PersonAlias { PersonId = person.Id, Person = person }
            } );
            return request;
        }

        /// <summary>
        /// Makes the code that follows run as though inside a web request, as a save from a block
        /// or the API does, until the result is disposed.
        /// </summary>
        /// <returns>The request, ended when disposed.</returns>
        /// <remarks>
        /// Rock marks a request with an ambient value that flows to the code the request calls, so
        /// setting it here is exactly what a real request does, minus the request.
        /// </remarks>
        public static IDisposable InsideRequest()
        {
            var accessor = new Rock.Net.RockRequestContextAccessor
            {
                RockRequestContext = new Rock.Net.RockRequestContext()
            };

            return new RequestScope( accessor );
        }

        /// <summary>
        /// Adds a persisted person Data View and puts it on the church's badge list.
        /// </summary>
        /// <param name="name">The Data View's name.</param>
        /// <returns>The Data View's guid, which is the badge's key.</returns>
        public Guid AddBadge( string name )
        {
            return AddBadge( name, dataView => dataView.PersistedScheduleIntervalMinutes = 60 );
        }

        /// <summary>
        /// Adds a person Data View persisted on a named schedule rather than an interval, and puts
        /// it on the church's badge list.
        /// </summary>
        /// <param name="name">The Data View's name.</param>
        /// <returns>The Data View's guid, which is the badge's key.</returns>
        public Guid AddBadgeOnSchedule( string name )
        {
            int scheduleId;

            using ( var rockContext = new RockContext() )
            {
                var schedule = new Schedule
                {
                    Guid = Guid.NewGuid(),
                    Name = name + " schedule",
                    ForeignKey = ForeignKey
                };

                new ScheduleService( rockContext ).Add( schedule );
                rockContext.SaveChanges();

                scheduleId = schedule.Id;
            }

            return AddBadge( name, dataView => dataView.PersistedScheduleId = scheduleId );
        }

        /// <summary>
        /// Adds a persisted group Data View and puts it on the church's badge list, as a settings
        /// call that skipped the picker could.
        /// </summary>
        /// <param name="name">The Data View's name.</param>
        /// <returns>The Data View's guid.</returns>
        public Guid AddGroupDataViewBadge( string name )
        {
            return AddBadge( name, dataView =>
            {
                dataView.EntityTypeId = EntityTypeCache.GetId<Group>().Value;
                dataView.PersistedScheduleIntervalMinutes = 60;
            } );
        }

        /// <summary>
        /// Adds a person Data View that is not persisted and puts it on the church's badge list.
        /// </summary>
        /// <param name="name">The Data View's name.</param>
        /// <returns>The Data View's guid.</returns>
        public Guid AddUnpersistedBadge( string name )
        {
            return AddBadge( name, dataView => { } );
        }

        /// <summary>
        /// Puts a Data View that does not exist on the church's badge list, as one deleted after it
        /// was chosen would leave it.
        /// </summary>
        /// <returns>The guid on the list.</returns>
        public Guid AddMissingBadge()
        {
            var badgeGuid = Guid.NewGuid();
            _badgeDataViewGuids.Add( badgeGuid );

            return badgeGuid;
        }

        /// <summary>
        /// Puts a badge on the church's badge list a second time, after everything already on it.
        /// </summary>
        /// <param name="badgeGuid">The Data View.</param>
        public void RepeatBadge( Guid badgeGuid )
        {
            _badgeDataViewGuids.Add( badgeGuid );
        }

        /// <summary>
        /// Puts a person in a badge Data View's persisted values, as a refresh of it would.
        /// </summary>
        /// <param name="badgeGuid">The Data View.</param>
        /// <param name="personId">The person.</param>
        public void GiveBadge( Guid badgeGuid, int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand(
                    "INSERT INTO [DataViewPersistedValue] ( [DataViewId], [EntityId] ) SELECT [Id], @p1 FROM [DataView] WHERE [Guid] = @p0",
                    badgeGuid,
                    personId );
            }
        }

        /// <summary>
        /// Adds a person Data View, persisted and refreshed to hold exactly these people, for a
        /// setting that names one, such as the church's Direct Message Access. Not a badge.
        /// </summary>
        /// <param name="personIds">The people it holds.</param>
        /// <returns>The Data View's guid.</returns>
        public Guid AddPersonDataView( params int[] personIds )
        {
            using ( var rockContext = new RockContext() )
            {
                var dataView = new DataView
                {
                    Guid = Guid.NewGuid(),
                    Name = "People " + Guid.NewGuid().ToString( "N" ).Substring( 0, 8 ),
                    EntityTypeId = EntityTypeCache.GetId<Person>().Value,
                    PersistedScheduleIntervalMinutes = 60,
                    PersistedLastRefreshDateTime = RockDateTime.Now,
                    ForeignKey = ForeignKey
                };

                rockContext.Set<DataView>().Add( dataView );
                rockContext.SaveChanges();

                foreach ( var personId in personIds )
                {
                    rockContext.Database.ExecuteSqlCommand(
                        "INSERT INTO [DataViewPersistedValue] ( [DataViewId], [EntityId] ) VALUES ( @p0, @p1 )",
                        dataView.Id,
                        personId );
                }

                return dataView.Guid;
            }
        }

        /// <summary>
        /// Writes a badge Data View's name past Rock's own validation, for the states a row can
        /// only reach from outside Rock.
        /// </summary>
        /// <param name="badgeGuid">The Data View.</param>
        /// <param name="name">The name to write.</param>
        public void SetBadgeNameDirectly( Guid badgeGuid, string name )
        {
            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand( "UPDATE [DataView] SET [Name] = @p1 WHERE [Guid] = @p0", badgeGuid, name );
            }
        }

        /// <summary>
        /// Turns chat on for every group of an existing group's type, and clears that group's own
        /// chat setting, as an administrator could. Put back, marks included, when disposed.
        /// </summary>
        /// <param name="groupGuid">The existing group, such as one Rock ships.</param>
        /// <returns>The group type's id.</returns>
        public int EnableChatForGroupTypeOf( Guid groupGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                var database = rockContext.Database;
                var groupTypeId = database.SqlQuery<int>( "SELECT [GroupTypeId] FROM [Group] WHERE [Guid] = @p0", groupGuid ).First();
                var groupOverride = database.SqlQuery<bool?>( "SELECT [IsChatEnabledOverride] FROM [Group] WHERE [Guid] = @p0", groupGuid ).First();
                var isChatAllowed = database.SqlQuery<bool>( "SELECT [IsChatAllowed] FROM [GroupType] WHERE [Id] = @p0", groupTypeId ).First();
                var isChatEnabledForAllGroups = database.SqlQuery<bool>( "SELECT [IsChatEnabledForAllGroups] FROM [GroupType] WHERE [Id] = @p0", groupTypeId ).First();
                var unmarkedGroupIds = string.Join( ",", database.SqlQuery<int>(
                    "SELECT [Id] FROM [Group] WHERE [GroupTypeId] = @p0 AND [ChatChannelFirstEnabledDateTime] IS NULL", groupTypeId ).ToList() );

                // A stamp run while this is on marks every group of the type, so those marks go too.
                _restores.Add( context => context.Database.ExecuteSqlCommand(
                    "UPDATE [GroupType] SET [IsChatAllowed] = @p1, [IsChatEnabledForAllGroups] = @p2 WHERE [Id] = @p0;"
                    + "UPDATE [Group] SET [IsChatEnabledOverride] = @p4 WHERE [Guid] = @p3;"
                    + "UPDATE [Group] SET [ChatChannelFirstEnabledDateTime] = NULL WHERE [Id] IN ( SELECT CAST( [value] AS INT ) FROM STRING_SPLIT( @p5, ',' ) );",
                    groupTypeId,
                    isChatAllowed,
                    isChatEnabledForAllGroups,
                    groupGuid,
                    ( object ) groupOverride ?? DBNull.Value,
                    unmarkedGroupIds ) );

                database.ExecuteSqlCommand(
                    "UPDATE [GroupType] SET [IsChatAllowed] = 1, [IsChatEnabledForAllGroups] = 1 WHERE [Id] = @p0;"
                    + "UPDATE [Group] SET [IsChatEnabledOverride] = NULL WHERE [Guid] = @p1;",
                    groupTypeId,
                    groupGuid );

                return groupTypeId;
            }
        }

        /// <summary>
        /// Lets a group take only people who already belong to one of two groups, by a requirement
        /// Rock checks before it adds anyone. Taken away again when disposed.
        /// </summary>
        /// <param name="channelGuid">The group.</param>
        /// <param name="firstGroupGuid">A group a person may already be in, which may be the group itself.</param>
        /// <param name="secondGroupGuid">The other group they may be in.</param>
        /// <remarks>
        /// Rock runs the requirement on a connection of its own. It is made to wait for a write not
        /// yet committed, as it would in a database without snapshot reads, since Rock lets a
        /// person in whose requirement timed out.
        /// </remarks>
        public void RequireMembershipOfEither( Guid channelGuid, Guid firstGroupGuid, Guid secondGroupGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                var groupService = new GroupService( rockContext );

                new GroupRequirementService( rockContext ).Add( new GroupRequirement
                {
                    GroupId = groupService.GetId( channelGuid ),
                    MustMeetRequirementToAddMember = true,
                    ForeignKey = ForeignKey,
                    GroupRequirementType = new GroupRequirementType
                    {
                        Name = "Belongs to either group",
                        RequirementCheckType = RequirementCheckType.Sql,
                        SqlExpression = $"SELECT [PersonId] FROM [GroupMember] WITH ( READCOMMITTEDLOCK ) WHERE [GroupId] IN ( {groupService.GetId( firstGroupGuid )}, {groupService.GetId( secondGroupGuid )} )",
                        ForeignKey = ForeignKey
                    }
                } );
                rockContext.SaveChanges();
            }

            _restores.Add( context => context.Database.ExecuteSqlCommand(
                "DELETE FROM [GroupRequirement] WHERE [ForeignKey] = @p0;"
                + "DELETE FROM [GroupRequirementType] WHERE [ForeignKey] = @p0;",
                ForeignKey ) );
        }

        /// <summary>
        /// Has a workflow stop every save of a membership of this person's, as a church's own
        /// trigger may. Taken away again when disposed.
        /// </summary>
        /// <param name="personId">The person.</param>
        public void StopMembershipSavesOf( int personId )
        {
            StopSaves<GroupMember>( "PersonId", personId );
        }

        /// <summary>
        /// Has a workflow stop every save and delete of the records a column names, as a church's
        /// own trigger may. Taken away again when disposed.
        /// </summary>
        /// <typeparam name="T">The kind of record.</typeparam>
        /// <param name="column">The column that names them.</param>
        /// <param name="value">Its value on them.</param>
        public void StopSaves<T>( string column, int value )
        {
            using ( var rockContext = new RockContext() )
            {
                // An action that reports an error is what stops the save.
                var actionType = new WorkflowActionType { Name = "Stop", EntityTypeId = EntityTypeCache.Get( typeof( Rock.Workflow.Action.LogError ) ).Id };
                var activityType = new WorkflowActivityType { Name = "Start", IsActive = true, IsActivatedWithWorkflow = true };
                activityType.ActionTypes.Add( actionType );
                var workflowType = new WorkflowType { Name = "Stop a save", WorkTerm = "Stop", IsActive = true, ForeignKey = ForeignKey };
                workflowType.ActivityTypes.Add( activityType );

                foreach ( var when in new[] { WorkflowTriggerType.PreSave, WorkflowTriggerType.PreDelete } )
                {
                    new WorkflowTriggerService( rockContext ).Add( new WorkflowTrigger
                    {
                        IsActive = true,
                        EntityTypeId = EntityTypeCache.Get( typeof( T ) ).Id,
                        EntityTypeQualifierColumn = column,
                        EntityTypeQualifierValue = value.ToString(),
                        EntityTypeQualifierValuePrevious = value.ToString(),
                        WorkflowTriggerType = when,
                        WorkflowName = "Stop",
                        WorkflowType = workflowType,
                        ForeignKey = ForeignKey
                    } );
                }

                rockContext.SaveChanges();
            }

            WorkflowTriggersCache.Remove();

            _restores.Add( context =>
            {
                context.Database.ExecuteSqlCommand(
                    "DELETE FROM [WorkflowTrigger] WHERE [ForeignKey] = @p0;"
                    + "DELETE FROM [WorkflowActionType] WHERE [ActivityTypeId] IN ( SELECT a.[Id] FROM [WorkflowActivityType] a INNER JOIN [WorkflowType] t ON t.[Id] = a.[WorkflowTypeId] WHERE t.[ForeignKey] = @p0 );"
                    + "DELETE FROM [WorkflowActivityType] WHERE [WorkflowTypeId] IN ( SELECT [Id] FROM [WorkflowType] WHERE [ForeignKey] = @p0 );"
                    + "DELETE FROM [WorkflowType] WHERE [ForeignKey] = @p0;",
                    ForeignKey );
                WorkflowTriggersCache.Remove();
            } );
        }

        /// <summary>
        /// Adds the Chat People group, as the plugin migration that ships it does, when this
        /// database does not have it. Taken away again when disposed if it was added here.
        /// </summary>
        /// <remarks>
        /// The test database is built from the EF migrations alone and never runs the plugin
        /// migrations, so the group that marks a person enrolled in chat is missing there, and
        /// anything that enrols someone writes no marker.
        /// </remarks>
        public void EnsureChatPeopleGroup()
        {
            var chatPeople = Rock.SystemGuid.Group.GROUP_CHAT_PEOPLE.AsGuid();

            using ( var rockContext = new RockContext() )
            {
                var exists = rockContext.Database.SqlQuery<int>( "SELECT COUNT(*) FROM [Group] WHERE [Guid] = @p0", chatPeople ).First() > 0;
                if ( exists )
                {
                    return;
                }

                rockContext.Database.ExecuteSqlCommand(
                    "INSERT INTO [Group] ( [IsSystem], [GroupTypeId], [Name], [IsSecurityRole], [IsActive], [Order], [IsChatEnabledOverride], [Guid] ) "
                    + "SELECT 1, [Id], N'Chat People', 0, 1, 0, 0, @p0 FROM [GroupType] WHERE [Guid] = @p1",
                    chatPeople,
                    Rock.SystemGuid.GroupType.GROUPTYPE_APPLICATION_GROUP.AsGuid() );
            }

            _restores.Add( context => context.Database.ExecuteSqlCommand(
                "DELETE FROM [GroupMember] WHERE [GroupId] IN ( SELECT [Id] FROM [Group] WHERE [Guid] = @p0 );"
                + "DELETE FROM [Group] WHERE [Guid] = @p0;",
                chatPeople ) );
        }

        /// <summary>
        /// Writes a channel mark on an existing group, as a run before a rule changed could have
        /// left it. Put back when disposed.
        /// </summary>
        /// <param name="groupGuid">The group.</param>
        public void MarkChannelDirectly( Guid groupGuid )
        {
            var mark = ChannelMark( groupGuid );

            _restores.Add( context => context.Database.ExecuteSqlCommand(
                "UPDATE [Group] SET [ChatChannelFirstEnabledDateTime] = @p1 WHERE [Guid] = @p0",
                groupGuid,
                ( object ) mark ?? DBNull.Value ) );

            using ( var rockContext = new RockContext() )
            {
                rockContext.Database.ExecuteSqlCommand(
                    "UPDATE [Group] SET [ChatChannelFirstEnabledDateTime] = @p1 WHERE [Guid] = @p0",
                    groupGuid,
                    RockDateTime.Now );
            }
        }

        /// <summary>
        /// Marks the groups that are chat channels right now and reads the whole church, exactly as
        /// a run would.
        /// </summary>
        /// <returns>The reading.</returns>
        public ProjectedPayload Project()
        {
            using ( var rockContext = new RockContext() )
            {
                var result = ChatPlatformSync.Project( rockContext, Configuration() );

                return new ProjectedPayload( result );
            }
        }

        /// <summary>
        /// Reads the whole church's channel rows the way a build from before one of the procedure's
        /// parameters existed calls it: every other parameter by name, that one not sent.
        /// </summary>
        /// <param name="parameterName">The parameter the earlier build does not know, such as "@SecurityRoleGroupTypeGuid".</param>
        /// <returns>Each channel row, its columns by the names the procedure gives them.</returns>
        /// <remarks>
        /// Two Rock web servers of different builds can share one database, and a migration the newer
        /// one runs replaces the procedure under the older one, which goes on calling it with the
        /// parameters it was built with.
        /// </remarks>
        public IList<IDictionary<string, object>> ProjectChannelsWithout( string parameterName )
        {
            var parameters = ChatPlatformSyncHelper.ProjectionParameters( Configuration() );

            if ( !parameters.Remove( parameterName ) )
            {
                throw new ArgumentException( string.Format( "the projection is not called with {0}", parameterName ), nameof( parameterName ) );
            }

            var sections = JObject.Parse( ChatWireContract.Json )["payload"]["sections"].Select( s => ( string ) s ).ToList();

            using ( var rockContext = new RockContext() )
            {
                return ChatPlatformSyncHelper.ReadProjection( rockContext, parameters, ChatPlatformSync.ProjectionTimeoutSeconds, reader =>
                {
                    // The moment and the identity marks come first, then one result set per section
                    // in the contract's order.
                    for ( var skipped = 0; skipped <= sections.IndexOf( "channels" ); skipped++ )
                    {
                        reader.NextResult();
                    }

                    var rows = new List<IDictionary<string, object>>();

                    while ( reader.Read() )
                    {
                        var row = new Dictionary<string, object>( StringComparer.Ordinal );

                        for ( var column = 0; column < reader.FieldCount; column++ )
                        {
                            row[reader.GetName( column )] = reader.IsDBNull( column ) ? null : reader.GetValue( column );
                        }

                        rows.Add( row );
                    }

                    return rows;
                } );
            }
        }

        /// <summary>
        /// The names of the columns the procedure returns for one section, in the order it returns them.
        /// </summary>
        /// <param name="section">The payload section, such as "members".</param>
        /// <returns>The result set's column names.</returns>
        /// <remarks>
        /// The sync reads a section's columns by name and ignores any the contract does not list, so
        /// a column the procedure still returns after the contract dropped it is read by nothing and
        /// shows in no payload. Only the result set itself shows it.
        /// </remarks>
        public IList<string> ProjectedColumnNames( string section )
        {
            var parameters = ChatPlatformSyncHelper.ProjectionParameters( Configuration() );
            var sections = JObject.Parse( ChatWireContract.Json )["payload"]["sections"].Select( s => ( string ) s ).ToList();
            var sectionIndex = sections.IndexOf( section );

            // A section the contract does not list would skip no result set and quietly answer the
            // header's columns, so a misspelled name is refused rather than read as a pass.
            if ( sectionIndex < 0 )
            {
                throw new ArgumentException( $"The wire contract lists no section named \"{section}\".", nameof( section ) );
            }

            using ( var rockContext = new RockContext() )
            {
                return ChatPlatformSyncHelper.ReadProjection( rockContext, parameters, ChatPlatformSync.ProjectionTimeoutSeconds, reader =>
                {
                    // The moment and the identity marks come first, then one result set per section
                    // in the contract's order.
                    for ( var skipped = 0; skipped <= sectionIndex; skipped++ )
                    {
                        reader.NextResult();
                    }

                    var names = new List<string>();

                    for ( var column = 0; column < reader.FieldCount; column++ )
                    {
                        names.Add( reader.GetName( column ) );
                    }

                    return ( IList<string> ) names;
                } );
            }
        }

        /// <summary>
        /// Reads back only what one save touched, as the immediate sync does after the save commits.
        /// </summary>
        /// <param name="changes">The keys the save touched.</param>
        /// <returns>The push body.</returns>
        public ChatPlatformSyncHelper.PushBody ProjectChanges( ChatPlatformSyncHelper.ImmediateChanges changes )
        {
            using ( var rockContext = new RockContext() )
            {
                return ChatPlatformSyncHelper.ProjectChanges( rockContext, Configuration(), changes );
            }
        }

        /// <summary>
        /// The guid of a person's primary alias, which is the key a membership row carries.
        /// </summary>
        /// <param name="personId">The person.</param>
        /// <returns>The alias guid.</returns>
        public Guid PrimaryAliasGuid( int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                return new PersonService( rockContext ).Get( personId ).PrimaryAlias.Guid;
            }
        }

        /// <summary>
        /// Takes a person out of a group by deleting every membership they hold in it.
        /// </summary>
        /// <param name="channelGuid">The group.</param>
        /// <param name="personId">The person.</param>
        public void DeleteMember( Guid channelGuid, int personId )
        {
            using ( var rockContext = new RockContext() )
            {
                var service = new GroupMemberService( rockContext );
                var members = service.Queryable().Where( m => m.Group.Guid == channelGuid && m.PersonId == personId ).ToList();

                service.DeleteRange( members );
                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// The mark a group is carrying, if any.
        /// </summary>
        /// <param name="channelGuid">The group.</param>
        /// <returns>The mark, or null.</returns>
        public DateTime? ChannelMark( Guid channelGuid )
        {
            using ( var rockContext = new RockContext() )
            {
                return new GroupService( rockContext ).Queryable()
                    .Where( g => g.Guid == channelGuid )
                    .Select( g => g.ChatChannelFirstEnabledDateTime )
                    .First();
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            using ( var rockContext = new RockContext() )
            {
                // Newest first, so a group changed twice ends where it began.
                for ( var i = _restores.Count - 1; i >= 0; i-- )
                {
                    _restores[i]( rockContext );
                }

                DeletePeopleAndChannels( rockContext, ForeignKey );

                // A Data View's persisted values go with it; its schedule is let go of after it. A
                // channel icon goes once the group that pointed at it has, and its type after it.
                rockContext.Database.ExecuteSqlCommand(
                    "DELETE FROM [DataView] WHERE [ForeignKey] = @p0;"
                    + "DELETE FROM [Schedule] WHERE [ForeignKey] = @p0;"
                    + "DELETE FROM [BinaryFile] WHERE [ForeignKey] = @p0;"
                    + "DELETE FROM [BinaryFileType] WHERE [ForeignKey] = @p0;",
                    ForeignKey );

                foreach ( var familyGroupId in _createdFamilyGroupIds )
                {
                    rockContext.Database.ExecuteSqlCommand(
                        "DELETE FROM [GroupMember] WHERE [GroupId] = @p0;"
                        + "DELETE FROM [GroupLocation] WHERE [GroupId] = @p0;"
                        + "UPDATE [Person] SET [PrimaryFamilyId] = NULL WHERE [PrimaryFamilyId] = @p0;"
                        + "DELETE FROM [Group] WHERE [Id] = @p0;",
                        familyGroupId );
                }

                foreach ( var groupTypeId in _createdGroupTypeIds )
                {
                    // The type points at its own default role, so that has to be let go of before
                    // the role can be taken away.
                    rockContext.Database.ExecuteSqlCommand(
                        "UPDATE [GroupType] SET [DefaultGroupRoleId] = NULL WHERE [Id] = @p0;"
                        + "DELETE FROM [GroupTypeRole] WHERE [GroupTypeId] = @p0;"
                        + "DELETE FROM [GroupTypeAssociation] WHERE [GroupTypeId] = @p0 OR [ChildGroupTypeId] = @p0;"
                        + "DELETE FROM [GroupType] WHERE [Id] = @p0;",
                        groupTypeId );
                }
            }
        }

        /// <summary>
        /// Takes away everything carrying one foreign key, in the order the foreign keys allow.
        /// </summary>
        /// <remarks>
        /// A person is not a row on their own. Rock hangs a search key off every alias, so the
        /// aliases cannot go until those have, and the person cannot go until the aliases have.
        /// </remarks>
        internal static void DeletePeopleAndChannels( RockContext rockContext, string foreignKey )
        {
            rockContext.Database.ExecuteSqlCommand(
                "DELETE FROM [GroupMember] WHERE [ForeignKey] = @p0;"
                // A bot names its person, so it goes before the person can.
                + "DELETE FROM [ChatBot] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 );"
                + "DELETE FROM [GroupMember] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 );"
                // Rock writes down every change of a security rule, with whom it was for.
                + "DELETE FROM [AuthAuditLog] WHERE [GroupId] IN ( SELECT [Id] FROM [Group] WHERE [ForeignKey] = @p0 ) OR [PersonAliasId] IN "
                + "( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 ) );"
                + "DELETE FROM [Group] WHERE [ForeignKey] = @p0;"
                + "DELETE FROM [PersonSearchKey] WHERE [PersonAliasId] IN "
                + "( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 ) );"
                // A merge of two people with different last names records the one that went.
                + "DELETE FROM [PersonPreviousName] WHERE [PersonAliasId] IN "
                + "( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 ) );"
                // How a person came in: the record of it, their sessions, link tokens and logins. Rock writes
                // that record a second late on another thread, so the table is held until the person is gone.
                + "DELETE FROM [HistoryLogin] WITH (TABLOCKX) WHERE [PersonAliasId] IN "
                + "( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 ) );"
                + "DELETE FROM [PersonSession] WHERE [PersonAliasId] IN "
                + "( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 ) );"
                + "DELETE FROM [PersonToken] WHERE [PersonAliasId] IN "
                + "( SELECT [Id] FROM [PersonAlias] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 ) );"
                + "DELETE FROM [UserLogin] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 );"
                + "UPDATE [Person] SET [PrimaryAliasId] = NULL WHERE [ForeignKey] = @p0;"
                + "DELETE FROM [PersonAlias] WHERE [PersonId] IN ( SELECT [Id] FROM [Person] WHERE [ForeignKey] = @p0 );"
                + "DELETE FROM [Person] WHERE [ForeignKey] = @p0;",
                foreignKey );
        }

        #endregion Methods

        #region Private Methods

        /// <summary>
        /// The settings a reading needs. Nothing here reaches the chat platform, so only the two
        /// defaults the projection reads and the badge list matter. The badge list is the badges
        /// this fixture made, in the order it made them.
        /// </summary>
        internal ChatPlatformConfiguration Configuration()
        {
            return new ChatPlatformConfiguration
            {
                AreChatProfilesVisible = true,
                IsOpenDirectMessagingAllowed = true,
                ChatBadgeDataViewGuids = _badgeDataViewGuids.ToList()
            };
        }

        private Guid AddBadge( string name, Action<DataView> persist )
        {
            using ( var rockContext = new RockContext() )
            {
                var dataView = new DataView
                {
                    Guid = Guid.NewGuid(),
                    Name = name,
                    EntityTypeId = EntityTypeCache.GetId<Person>().Value,
                    ForeignKey = ForeignKey
                };

                persist( dataView );

                rockContext.Set<DataView>().Add( dataView );
                rockContext.SaveChanges();

                _badgeDataViewGuids.Add( dataView.Guid );

                return dataView.Guid;
            }
        }

        private int AddChatGroupType( RockContext rockContext, string name, Guid? guid )
        {
            var groupType = new GroupType
            {
                Guid = guid ?? Guid.NewGuid(),
                Name = name + " " + Guid.NewGuid().ToString( "N" ).Substring( 0, 8 ),
                IsChatAllowed = true,
                IsChatEnabledForAllGroups = true,
                IsChatChannelPublic = true,
                IsChatChannelAlwaysShown = true,
                IsLeavingChatChannelAllowed = true,
                CanViewMembers = true,
                IsChatSearchIndexed = true,
                IsSystem = false,
                ShowInGroupList = false,
                ShowInNavigation = false,
                ForeignKey = ForeignKey
            };

            var service = new GroupTypeService( rockContext );
            service.Add( groupType );
            rockContext.SaveChanges();

            var role = new GroupTypeRole
            {
                Guid = Guid.NewGuid(),
                GroupTypeId = groupType.Id,
                Name = "Member",
                ForeignKey = ForeignKey
            };

            rockContext.Set<GroupTypeRole>().Add( role );
            rockContext.SaveChanges();

            groupType.DefaultGroupRoleId = role.Id;
            rockContext.SaveChanges();

            _createdGroupTypeIds.Add( groupType.Id );

            return groupType.Id;
        }

        #endregion Private Methods

        #region Support Classes

        /// <summary>
        /// Ends a simulated request when disposed.
        /// </summary>
        private sealed class RequestScope : IDisposable
        {
            private readonly Rock.Net.RockRequestContextAccessor _accessor;

            public RequestScope( Rock.Net.RockRequestContextAccessor accessor )
            {
                _accessor = accessor;
            }

            public void Dispose()
            {
                _accessor.RockRequestContext = null;
            }
        }

        #endregion Support Classes
    }

    /// <summary>
    /// One reading, with its positional rows addressable by the names the wire contract gives them.
    /// </summary>
    internal sealed class ProjectedPayload
    {
        #region Fields

        private readonly JObject _payload;

        private readonly JObject _contract;

        #endregion Fields

        #region Constructors

        public ProjectedPayload( ChatPlatformSync.ProjectionResult result )
        {
            Result = result;

            // Dates are deliberately not parsed. A reader that recognised them would hand back a
            // local DateTime, and the whole question about a time on this wire is what was written,
            // not what a reader could make of it. The body is read as the UTF-8 bytes the runner
            // hands to the transport, which is the form the platform receives.
            var body = result.Payload;

            using ( var stream = new MemoryStream( body.Array ?? new byte[0], body.Offset, body.Count, false ) )
            using ( var text = new StreamReader( stream, new UTF8Encoding( false ) ) )
            using ( var reader = new JsonTextReader( text ) { DateParseHandling = DateParseHandling.None } )
            {
                _payload = JObject.Load( reader );
            }

            _contract = JObject.Parse( ChatWireContract.Json );
        }

        #endregion Constructors

        #region Properties

        /// <summary>
        /// The reading this was parsed from.
        /// </summary>
        public ChatPlatformSync.ProjectionResult Result { get; }

        #endregion Properties

        #region Methods

        /// <summary>
        /// Every row of a section.
        /// </summary>
        public IList<JArray> Rows( string section )
        {
            return ( ( JArray ) _payload[section] ).Cast<JArray>().ToList();
        }

        /// <summary>
        /// The one row of a section whose named column holds a value, or null.
        /// </summary>
        public JArray Row( string section, string column, object value )
        {
            var index = ColumnIndex( section, column );
            var wanted = value.ToStringSafe();

            return Rows( section ).FirstOrDefault( r => string.Equals( r[index].ToStringSafe(), wanted, StringComparison.OrdinalIgnoreCase ) );
        }

        /// <summary>
        /// One value out of a row, by the name the contract gives its position.
        /// </summary>
        public JToken Value( string section, JArray row, string column )
        {
            return row[ColumnIndex( section, column )];
        }

        /// <summary>
        /// Where a section's column sits in its rows.
        /// </summary>
        public int ColumnIndex( string section, string column )
        {
            // The contract pairs a section with a table by position rather than by name, so the
            // section's place in its own list is what finds the column list.
            var sections = _contract["payload"]["sections"].Select( v => ( string ) v ).ToList();
            var position = sections.IndexOf( section );

            if ( position < 0 )
            {
                throw new InvalidOperationException( string.Format( "the payload carries no {0} section", section ) );
            }

            var table = ( JObject ) _contract["tables"][position];
            var columns = table["columns"].Select( c => ( string ) c ).ToList();
            var index = columns.IndexOf( column );

            if ( index < 0 )
            {
                throw new InvalidOperationException( string.Format( "the {0} section carries no {1} column", section, column ) );
            }

            return index;
        }

        #endregion Methods
    }
}
