/*
<doc>
    <summary>
        Reads this church's chat picture for the chat platform: every alias, channel, membership
        and badge, restated whole, or, given a scope, only the rows the few keys one save touched
        reach. First it marks the groups that are chat channels right now.
    </summary>

    <returns>
        Six result sets, in this order, which is the order the Chat Platform Sync job reads them:
        * The moment the reading describes, in UTC, and the identity seed of Person, PersonAlias,
          Group and GroupMember.
        * The aliases section.
        * The channels section.
        * The members section.
        * The badges section.
        * What was left out, by name and reason. A configured badge, by Data View guid: missing,
          not_people or not_persisted. A person or a group, by id and name, of whom a row has a
          guid of all zeros: person or group. Not part of the payload.
        A scoped call returns two more after those six, naming the requested keys that no longer
        qualify, because the platform stamps absent only what a push names:
        * The absent channels: each requested group guid that is not a chat channel, as channel_id.
        * The absent members: each requested membership of a chat channel that the members section
          did not return, as channel_id and the person's primary person_alias_guid.
        Each section's columns are named as the chat wire contract names them.
    </returns>

    <param name='StampedAt' datatype='datetime'>The moment of the call in the organization's time: the mark to write on a group that is a chat channel and carries none yet, and what a ban's end is compared with.</param>
    <param name='ChatPeopleGroupGuid' datatype='uniqueidentifier'>The Chat People group, whose membership enrols a person in chat for good.</param>
    <param name='ChatBanListGroupGuid' datatype='uniqueidentifier'>The chat ban list group.</param>
    <param name='ChatAdministratorsGroupGuid' datatype='uniqueidentifier'>The chat administrators group.</param>
    <param name='ChatSystemAuthorGuid' datatype='uniqueidentifier'>The alias of chat itself, the author of the messages a conversation generates about its own membership.</param>
    <param name='DirectMessageGroupTypeGuid' datatype='uniqueidentifier'>The direct message group type.</param>
    <param name='SecurityRoleGroupTypeGuid' datatype='uniqueidentifier'>Optional. The security role group type, every group of which grants Rock security roles as a group marked a security role does. Defaults to Rock's own, so a web server built before this parameter existed, still calling without it while it shares the database with a newer one, reads by the same rule.</param>
    <param name='BadgeDataViewGuidsJson' datatype='nvarchar(max)'>The church's badge Data Views, as a JSON array of guids in the order the church put them.</param>
    <param name='PersonEntityTypeId' datatype='int'>The Person entity type.</param>
    <param name='ActiveRecordStatusValueId' datatype='int'>Accepted for older callers. The procedure now looks up the Inactive status.</param>
    <param name='ProfilesVisibleByDefault' datatype='bit'>Whether a person who never chose shows their profile.</param>
    <param name='OpenDirectMessagesByDefault' datatype='bit'>Whether a person who never chose accepts direct messages from anyone.</param>
    <param name='PublicApplicationRoot' datatype='nvarchar(4000)'>The public address of this Rock, ending in a slash, that photo and icon links are built on.</param>
    <param name='ScopePersonIdsJson' datatype='nvarchar(max)'>Optional. People whose own rows a save touched, as a JSON array of person ids. A person merged away since is read as the one they were merged into, here and in the memberships.</param>
    <param name='ScopeGroupGuidsJson' datatype='nvarchar(max)'>Optional. Groups whose channel and whole membership a save touched, as a JSON array of group guids. Guids rather than ids, so a deleted group can still be named.</param>
    <param name='ScopeMemberKeysJson' datatype='nvarchar(max)'>Optional. Single memberships a save touched, as a JSON array of [group guid, person id] pairs.</param>
    <param name='ScopeChannelGuidsJson' datatype='nvarchar(max)'>Optional. Groups whose channel row alone a save touched, as a JSON array of group guids: a save that changed nothing deciding who is in the channel, such as a rename, so none of its memberships is read.</param>

    <remarks>
        This is not a pure read: the marking at the top writes. It only ever touches a group that
        is a chat channel and carries no mark yet, so a run in the steady state writes nothing.
        Call it outside a transaction, as the job does, so that the mark commits on its own.

        With all four scopes null the call reads the whole church. With any of them set it is
        scoped: it marks only the requested groups, returns only the requested rows, and returns
        with each membership its channel row and its person's aliases, because the platform takes
        no membership whose channel or alias it does not hold. A scoped call returns no badges and
        no row for chat's own author, which belong to the whole restatement, but an alias row still
        carries its badge keys.

        No alias or group whose guid is all zeros is returned or named absent, because the platform
        refuses everything sent with one. Its person is sent under the aliases they have left.

        A person whose every chat group is closed keeps their alias rows, for the name and face on
        what they wrote, but takes no new direct message: chat knows them from nowhere anybody is
        now. A web server asks the same rule before it shows somebody's profile card.

        A chat bot's person is an identity people and workflows post under, never a member: its
        alias rows ship whether or not it was ever enrolled, its primary row says it is a bot and
        whether the bot is on, and it takes no direct message, no membership, no ban, no
        administrator flag and no badge, whatever group rows Rock holds for its person. On and off
        travel in their own column and never as inactive, so an off bot keeps its name and face on
        its old posts.
    </remarks>
</doc>
*/

CREATE PROCEDURE [dbo].[spChat_SyncProjection]
    @StampedAt DATETIME,
    @ChatPeopleGroupGuid UNIQUEIDENTIFIER,
    @ChatBanListGroupGuid UNIQUEIDENTIFIER,
    @ChatAdministratorsGroupGuid UNIQUEIDENTIFIER,
    @ChatSystemAuthorGuid UNIQUEIDENTIFIER,
    @DirectMessageGroupTypeGuid UNIQUEIDENTIFIER,
    @SecurityRoleGroupTypeGuid UNIQUEIDENTIFIER = 'AECE949F-704C-483E-A4FB-93D5E4720C4C',
    @BadgeDataViewGuidsJson NVARCHAR(MAX),
    @PersonEntityTypeId INT,
    @ActiveRecordStatusValueId INT = NULL,
    @ProfilesVisibleByDefault BIT,
    @OpenDirectMessagesByDefault BIT,
    @PublicApplicationRoot NVARCHAR(4000),
    @ScopePersonIdsJson NVARCHAR(MAX) = NULL,
    @ScopeGroupGuidsJson NVARCHAR(MAX) = NULL,
    @ScopeMemberKeysJson NVARCHAR(MAX) = NULL,
    @ScopeChannelGuidsJson NVARCHAR(MAX) = NULL
AS
BEGIN
    SET NOCOUNT ON;

    -- Older web servers still pass the Active id. Resolve Inactive once for both generations.
    DECLARE @InactiveRecordStatusValueId INT = (
        SELECT [Id] FROM [dbo].[DefinedValue] WHERE [Guid] = '1DAD99D5-41A9-4865-8366-F269902B80A4'
    );
    IF @InactiveRecordStatusValueId IS NULL
        THROW 50000, 'Chat cannot determine record status because the Inactive status is missing.', 1;

    -- What counts as a name with something to show. The sync writer takes every character at or below
    -- a space out of a text before it goes on the wire, except a tab, a carriage return and a line
    -- feed, and the far side refuses a name that arrives empty, which fails the whole church. So a
    -- name is blank when it holds nothing above a space, whether it is empty, spaces, tabs and line
    -- breaks, or only the controls the writer removes. LTRIM and RTRIM take spaces alone, so they
    -- cannot say this. The pattern is matched under a binary collation so that it goes by code point
    -- and includes NUL, which the database's own collation does not reliably do.
    DECLARE @VisibleCharacterPattern NVARCHAR( 20 ) = N'%[^' + NCHAR( 0 ) + N'-' + NCHAR( 32 ) + N']%';

    -- The guid the far side takes from no row: it refuses the whole church with it. An import can
    -- write one, and a table's guids are unique, so at most one alias and one group carry it.
    DECLARE @ZeroGuid UNIQUEIDENTIFIER = '00000000-0000-0000-0000-000000000000';

    -- The scope.

    -- A scoped call reads the few keys one save touched and an unscoped one the whole church, and
    -- both run this one procedure, so a cached plan would be shared between them: a plan built for
    -- three keys reused for every row of a large church, or the reverse. So every statement that
    -- reads Rock's tables through a scope predicate is recompiled on each call, which lets the
    -- optimizer read @IsScoped as a constant. Unscoped, each (@IsScoped = 0 OR ...) folds away and
    -- the statement gets the plan it had before there was a scope. The tables those statements fill
    -- are declared first rather than made by SELECT INTO, because a table a recompiled SELECT INTO
    -- makes is a new object on every call, and every later statement that reads it would then
    -- recompile too. A statement where the scope only turns the whole result on or off keeps its
    -- cached plan, since the plan tests @IsScoped before it reads a row. The keys are staged once
    -- in small temporary tables, so no predicate parses JSON per row.
    DECLARE @IsScoped BIT = CASE
        WHEN @ScopePersonIdsJson IS NULL AND @ScopeGroupGuidsJson IS NULL AND @ScopeMemberKeysJson IS NULL AND @ScopeChannelGuidsJson IS NULL THEN 0
        ELSE 1
    END;

    -- Keys can wait while chat is out of reach, and their person can be merged away meanwhile. The
    -- alias a person was created with keeps their first id and follows them through every merge, so
    -- it says who they are now. By the old id a removal would name nobody, and the survivor, who
    -- now holds the alias, would go on reading the room.
    SELECT DISTINCT COALESCE( [PA].[PersonId], CAST( [J].[value] AS INT ) ) AS [PersonId]
    INTO #ScopePeople
    FROM OPENJSON( @ScopePersonIdsJson ) AS [J]
    LEFT JOIN [PersonAlias] AS [PA] ON [PA].[AliasPersonId] = CAST( [J].[value] AS INT );

    SELECT DISTINCT CAST( [J].[value] AS UNIQUEIDENTIFIER ) AS [GroupGuid]
    INTO #ScopeGroupGuids
    FROM OPENJSON( @ScopeGroupGuidsJson ) AS [J]
    WHERE CAST( [J].[value] AS UNIQUEIDENTIFIER ) <> @ZeroGuid;

    SELECT DISTINCT
        CAST( JSON_VALUE( [J].[value], '$[0]' ) AS UNIQUEIDENTIFIER ) AS [GroupGuid],
        COALESCE( [PA].[PersonId], CAST( JSON_VALUE( [J].[value], '$[1]' ) AS INT ) ) AS [PersonId]
    INTO #ScopeMemberKeys
    FROM OPENJSON( @ScopeMemberKeysJson ) AS [J]
    LEFT JOIN [PersonAlias] AS [PA] ON [PA].[AliasPersonId] = CAST( JSON_VALUE( [J].[value], '$[1]' ) AS INT )
    WHERE CAST( JSON_VALUE( [J].[value], '$[0]' ) AS UNIQUEIDENTIFIER ) <> @ZeroGuid;

    -- Every group the call asks about: each group key, each channel key, and the group of each
    -- membership key. A channel key is staged here alone, which is what keeps its memberships
    -- out: the members and the absent members read #ScopeGroupGuids instead. It is read straight
    -- into this table rather than staged in one of its own, because each temporary table is one
    -- more object every call creates, the whole restatement's included.
    SELECT [SGG].[GroupGuid]
    INTO #ScopeGroups
    FROM #ScopeGroupGuids AS [SGG]
    UNION
    SELECT CAST( [J].[value] AS UNIQUEIDENTIFIER )
    FROM OPENJSON( @ScopeChannelGuidsJson ) AS [J]
    WHERE CAST( [J].[value] AS UNIQUEIDENTIFIER ) <> @ZeroGuid
    UNION
    SELECT [SMK].[GroupGuid]
    FROM #ScopeMemberKeys AS [SMK];

    -- Every person the call asks about by name: each person key, and the person of each
    -- membership key. Whether they are enrolled is decided by the whole rule below, so the
    -- channels they are live members of are staged for them too.
    SELECT [SP].[PersonId]
    INTO #ScopeReach
    FROM #ScopePeople AS [SP]
    UNION
    SELECT [SMK].[PersonId]
    FROM #ScopeMemberKeys AS [SMK]
    UNION
    -- Somebody a requested group only keeps out is returned with their alias too, and that group
    -- does not say whether they are in another one that is open.
    SELECT [GM].[PersonId]
    FROM #ScopeGroupGuids AS [SGG]
    INNER JOIN [Group] AS [G] ON [G].[Guid] = [SGG].[GroupGuid]
    INNER JOIN [GroupMember] AS [GM] ON [GM].[GroupId] = [G].[Id]
    WHERE [GM].[IsChatBanned] = 1
        AND ( [GM].[ChatBannedUntil] IS NULL OR [GM].[ChatBannedUntil] > @StampedAt );

    -- The channel mark.

    -- Marks every group that is a chat channel right now and carries no mark yet. A marked group is
    -- projected whatever its settings later say, so turning chat off archives a conversation rather
    -- than losing it. Written once and never moved.
    --
    -- The first statement that writes, and it commits on its own: a mark rolled back with a failed
    -- submission would leave the next run treating the group as though it had never been a channel.
    --
    -- The condition is the half of the channel rule that says a group qualifies now. #ChatGroups
    -- holds the same words, and a test fails if the two stop agreeing.
    UPDATE [G]
    SET [G].[ChatChannelFirstEnabledDateTime] = @StampedAt
    FROM [Group] AS [G]
    INNER JOIN [GroupType] AS [GT] ON [GT].[Id] = [G].[GroupTypeId]
    WHERE [G].[ChatChannelFirstEnabledDateTime] IS NULL
        -- The groups Rock ships to run chat are never channels, whatever their type allows.
        AND [G].[Guid] NOT IN ( @ChatPeopleGroupGuid, @ChatBanListGroupGuid, @ChatAdministratorsGroupGuid )
        AND [GT].[IsChatAllowed] = 1
        AND COALESCE( [G].[IsChatEnabledOverride], [GT].[IsChatEnabledForAllGroups] ) = 1
        -- A scoped call marks only the groups it asks about, so a group that starts qualifying
        -- through a save is marked by that save's push, and nothing else is touched.
        AND ( @IsScoped = 0 OR [G].[Guid] IN ( SELECT [SG].[GroupGuid] FROM #ScopeGroups AS [SG] ) )
    OPTION ( RECOMPILE );

    -- The moment and the identity marks.

    -- The moment in UTC from the database, because it is compared against the platform's clock, and
    -- each table's identity seed. The seed, not the largest id: deleting the newest rows lowers the
    -- largest id, while a restored database moves the seed back, which the platform refuses.
    SELECT
        SYSUTCDATETIME() AS [read_at],
        CAST( IDENT_CURRENT( 'Person' ) AS BIGINT ) AS [person],
        CAST( IDENT_CURRENT( 'PersonAlias' ) AS BIGINT ) AS [person_alias],
        CAST( IDENT_CURRENT( '[Group]' ) AS BIGINT ) AS [group],
        CAST( IDENT_CURRENT( 'GroupMember' ) AS BIGINT ) AS [group_member];

    -- The staged sets.

    -- Whether a group is a chat channel is asked once, here. Read straight from the tables, the four
    -- sections would be four moments, and a membership could ship without its channel or person,
    -- which fails the whole submission on every retry. So the sections read their rows from these
    -- sets; only values hung off a staged row, such as a campus or a photo, are read live, where a
    -- change costs one stale cycle. A temporary table lives until the procedure returns.

    -- Every group that is, or ever was, a chat channel. Not filtered by the group's own state, so an
    -- archived channel still ships. Rock's own chat groups are left out, even with a mark.
    -- [IsOpen] says whether anyone may be in it now, and is the one place that is decided: the group
    -- is active and not archived, and chat is on for it and for its type.
    --
    -- A scoped call stages the groups it asks about, which are the only channels it returns, and
    -- the channels its people are live members of, which it reads only to decide whether they are
    -- enrolled.
    CREATE TABLE #ChatGroups (
        [GroupId] INT NOT NULL,
        [ChannelGuid] UNIQUEIDENTIFIER NOT NULL,
        [Name] NVARCHAR( 100 ) NOT NULL,
        [Description] NVARCHAR( MAX ) NULL,
        [IsOpen] BIT NOT NULL,
        [CampusId] INT NULL,
        [ChatChannelAvatarBinaryFileId] INT NULL,
        [GroupTypeGuid] UNIQUEIDENTIFIER NOT NULL,
        [GroupTypeName] NVARCHAR( 100 ) NOT NULL,
        [IsChatChannelPublicOverride] BIT NULL,
        [IsChatChannelPublic] BIT NOT NULL,
        [IsChatChannelAlwaysShownOverride] BIT NULL,
        [IsChatChannelReadOnlyOverride] BIT NULL,
        [IsChatChannelAlwaysShown] BIT NOT NULL,
        [IsChatChannelReadOnly] BIT NOT NULL,
        [IsLeavingChatChannelAllowedOverride] BIT NULL,
        [IsLeavingChatChannelAllowed] BIT NOT NULL,
        [CanViewMembersOverride] BIT NULL,
        [CanViewMembers] BIT NOT NULL,
        [ChatPushNotificationModeOverride] INT NULL,
        [ChatPushNotificationMode] INT NOT NULL,
        [IsChatSearchIndexedOverride] BIT NULL,
        [IsChatSearchIndexed] BIT NOT NULL,
        [IsSecurityRole] BIT NOT NULL,
        [IsRequested] BIT NOT NULL
    );

    INSERT INTO #ChatGroups
    SELECT
        [G].[Id] AS [GroupId],
        [G].[Guid] AS [ChannelGuid],
        [G].[Name],
        [G].[Description],
        CAST( CASE
            WHEN [G].[IsActive] = 1 AND [G].[IsArchived] = 0 AND [GT].[IsChatAllowed] = 1
                AND COALESCE( [G].[IsChatEnabledOverride], [GT].[IsChatEnabledForAllGroups] ) = 1 THEN 1
            ELSE 0
        END AS BIT ) AS [IsOpen],
        [G].[CampusId],
        [G].[ChatChannelAvatarBinaryFileId],
        [GT].[Guid] AS [GroupTypeGuid],
        [GT].[Name] AS [GroupTypeName],
        [G].[IsChatChannelPublicOverride],
        [GT].[IsChatChannelPublic],
        [G].[IsChatChannelAlwaysShownOverride],
        [G].[IsChatChannelReadOnlyOverride],
        [GT].[IsChatChannelAlwaysShown],
        [GT].[IsChatChannelReadOnly],
        [G].[IsLeavingChatChannelAllowedOverride],
        [GT].[IsLeavingChatChannelAllowed],
        [G].[CanViewMembersOverride],
        [GT].[CanViewMembers],
        [G].[ChatPushNotificationModeOverride],
        [GT].[ChatPushNotificationMode],
        [G].[IsChatSearchIndexedOverride],
        [GT].[IsChatSearchIndexed],
        -- Rock's own test for a group whose members hold a security role: the group says so, or
        -- its type is the security role type.
        CAST( CASE
            WHEN [G].[IsSecurityRole] = 1 OR [GT].[Guid] = @SecurityRoleGroupTypeGuid THEN 1
            ELSE 0
        END AS BIT ) AS [IsSecurityRole],
        CAST( CASE
            WHEN @IsScoped = 0 OR [G].[Guid] IN ( SELECT [SG].[GroupGuid] FROM #ScopeGroups AS [SG] ) THEN 1
            ELSE 0
        END AS BIT ) AS [IsRequested]
    FROM [Group] AS [G]
    INNER JOIN [GroupType] AS [GT] ON [GT].[Id] = [G].[GroupTypeId]
    WHERE [G].[Guid] NOT IN ( @ChatPeopleGroupGuid, @ChatBanListGroupGuid, @ChatAdministratorsGroupGuid )
        AND [G].[Guid] <> @ZeroGuid
        AND ( [G].[ChatChannelFirstEnabledDateTime] IS NOT NULL
              OR ( [GT].[IsChatAllowed] = 1
                   AND COALESCE( [G].[IsChatEnabledOverride], [GT].[IsChatEnabledForAllGroups] ) = 1 ) )
        -- One set of ids, not two conditions joined by OR: with the OR, SQL Server can only start from
        -- every group that ever was a channel and look for the people in each, which for a save of
        -- many memberships takes longer than the call is given.
        AND ( @IsScoped = 0
              OR [G].[Id] IN (
                  SELECT [RG].[Id]
                  FROM [Group] AS [RG]
                  INNER JOIN #ScopeGroups AS [SG] ON [SG].[GroupGuid] = [RG].[Guid]

                  UNION ALL

                  SELECT [GM].[GroupId]
                  FROM [GroupMember] AS [GM]
                  INNER JOIN #ScopeReach AS [SR] ON [SR].[PersonId] = [GM].[PersonId]
                  WHERE [GM].[GroupMemberStatus] = 1
                      AND [GM].[IsArchived] = 0 ) )
    OPTION ( RECOMPILE );

    CREATE UNIQUE CLUSTERED INDEX [IX_ChatGroups] ON #ChatGroups ( [GroupId] );

    -- Each live membership, and each other row that still carries a ban in force. A membership is
    -- live when it is active, not archived, and its channel is open: a channel that is archived,
    -- deactivated or has its chat turned off keeps its own row but takes no members, which is how
    -- chat goes quiet on it without anything being deleted.
    --
    -- A ban outlives the membership it was set on, so a person removed from a group while
    -- banned stays kept out of its channel, and joining again cannot bring them past it. It
    -- outlives the channel's closing too: a job can open the channel again without a push, and the
    -- next change of anybody in it opens it on the far side, which must know the ban by then. The
    -- ban's end is compared in the organization's time, which is how Rock stores it and what
    -- @StampedAt is. Read in one pass, so the extra rows cost the membership read nothing more.
    -- Such a row beside a live one is kept too: the chat doors count a ban on any of a person's
    -- rows in the group, so the platform must hear it, and the members section folds it into the
    -- person's one row there.
    CREATE TABLE #MemberRows (
        [PersonId] INT NOT NULL,
        [GroupRoleId] INT NOT NULL,
        [IsChatBanned] BIT NOT NULL,
        [ChatBannedUntil] DATETIME NULL,
        [ChannelGuid] UNIQUEIDENTIFIER NOT NULL,
        [IsLive] BIT NOT NULL
    );

    INSERT INTO #MemberRows
    SELECT
        [GM].[PersonId],
        [GM].[GroupRoleId],
        [GM].[IsChatBanned],
        [GM].[ChatBannedUntil],
        [CG].[ChannelGuid],
        CAST( CASE WHEN [GM].[GroupMemberStatus] = 1 AND [GM].[IsArchived] = 0 AND [CG].[IsOpen] = 1 THEN 1 ELSE 0 END AS BIT ) AS [IsLive]
    FROM [GroupMember] AS [GM]
    INNER JOIN #ChatGroups AS [CG] ON [CG].[GroupId] = [GM].[GroupId]
    WHERE ( ( [GM].[GroupMemberStatus] = 1 AND [GM].[IsArchived] = 0 AND [CG].[IsOpen] = 1 )
            OR ( [GM].[IsChatBanned] = 1
                 AND ( [GM].[ChatBannedUntil] IS NULL OR [GM].[ChatBannedUntil] > @StampedAt ) ) )
        -- A bot is posted as, never a member, whatever rows a church made for its person.
        AND NOT EXISTS ( SELECT 1 FROM [ChatBot] AS [CB] WHERE [CB].[PersonId] = [GM].[PersonId] )
        -- A scoped call reads each requested group's whole live membership and each requested
        -- membership, and nothing from a channel it staged only to decide enrolment, which is said
        -- first because it spares reading those channels' people.
        AND [CG].[IsRequested] = 1
        AND ( @IsScoped = 0
              OR [CG].[ChannelGuid] IN ( SELECT [SGG].[GroupGuid] FROM #ScopeGroupGuids AS [SGG] )
              OR EXISTS (
                  SELECT 1
                  FROM #ScopeMemberKeys AS [SMK]
                  WHERE [SMK].[GroupGuid] = [CG].[ChannelGuid]
                      AND [SMK].[PersonId] = [GM].[PersonId] ) )
    OPTION ( RECOMPILE );

    CREATE CLUSTERED INDEX [IX_MemberRows] ON #MemberRows ( [PersonId] );

    -- The people a scoped call returns aliases for: those it asks about, and those in the
    -- memberships it returns, so that no membership ships without its alias.
    SELECT [SR].[PersonId]
    INTO #ScopeCandidates
    FROM #ScopeReach AS [SR]
    UNION
    SELECT [MR].[PersonId]
    FROM #MemberRows AS [MR]
    WHERE @IsScoped = 1;

    -- Everyone who needs an alias row on the far side. The last arm carries the people whom only a
    -- ban keeps in the picture, and makes containment hold by construction: without it, a person
    -- who left between the two statements is a membership with no alias.
    --
    -- [IsKnown] says whether chat knows the person from somewhere that is open: a mark or a duty in
    -- chat itself, or a group anybody may be in now. Enrolment outlives a group's closing, and being
    -- found does not.
    CREATE TABLE #Enrolled (
        [PersonId] INT NOT NULL,
        [IsKnown] BIT NOT NULL
    );

    INSERT INTO #Enrolled
    SELECT
        [Q].[PersonId],
        CAST( MAX( [Q].[IsKnown] ) AS BIT ) AS [IsKnown]
    FROM (
        -- The sticky marker. Any status, any archive state: enrolment is never withdrawn.
        SELECT [GM].[PersonId], 1 AS [IsKnown]
        FROM [GroupMember] AS [GM]
        INNER JOIN [Group] AS [G] ON [G].[Id] = [GM].[GroupId]
        WHERE [G].[Guid] = @ChatPeopleGroupGuid

        UNION ALL

        -- The ban list and the administrators are ordinary memberships, so their status matters.
        SELECT [GM].[PersonId], 1
        FROM [GroupMember] AS [GM]
        INNER JOIN [Group] AS [G] ON [G].[Id] = [GM].[GroupId]
        WHERE [G].[Guid] IN ( @ChatBanListGroupGuid, @ChatAdministratorsGroupGuid )
            AND [GM].[GroupMemberStatus] = 1
            AND [GM].[IsArchived] = 0

        UNION ALL

        -- Anyone in a chat-capable group, whatever state that group is in.
        SELECT [GM].[PersonId], CAST( [CG].[IsOpen] AS INT )
        FROM [GroupMember] AS [GM]
        INNER JOIN #ChatGroups AS [CG] ON [CG].[GroupId] = [GM].[GroupId]
        WHERE [GM].[GroupMemberStatus] = 1
            AND [GM].[IsArchived] = 0

        UNION ALL

        -- Every bot's person, enrolled or not, since posts are made under its alias.
        SELECT [CB].[PersonId], 0
        FROM [ChatBot] AS [CB]

        UNION ALL

        SELECT [MR].[PersonId], CAST( [MR].[IsLive] AS INT )
        FROM #MemberRows AS [MR]
    ) AS [Q]
    -- A scoped call enrols, by the same rule, only the people it returns aliases for.
    WHERE @IsScoped = 0
        OR [Q].[PersonId] IN ( SELECT [SC].[PersonId] FROM #ScopeCandidates AS [SC] )
    GROUP BY [Q].[PersonId]
    OPTION ( RECOMPILE );

    CREATE UNIQUE CLUSTERED INDEX [IX_Enrolled] ON #Enrolled ( [PersonId] );

    -- Staged because it is read twice below, and a common table expression is evaluated per use.
    -- The primary is the person's own primary alias, or the lowest alias id when they have none
    -- that can be sent.
    SELECT
        [PA].[PersonId],
        [PA].[Guid] AS [AliasGuid],
        -- Repeated in the absent members set below; the two must pick the same alias.
        CAST( CASE WHEN ROW_NUMBER() OVER (
                        PARTITION BY [PA].[PersonId]
                        ORDER BY CASE WHEN [PA].[Id] = [P].[PrimaryAliasId] THEN 0 ELSE 1 END, [PA].[Id] ) = 1
                   THEN 1 ELSE 0 END AS BIT ) AS [IsPrimary],
        [P].[NickName],
        [P].[LastName],
        [P].[PhotoId],
        [P].[PrimaryCampusId],
        [P].[IsChatProfilePublic],
        [P].[IsChatOpenDirectMessageAllowed],
        [P].[RecordStatusValueId],
        [P].[IsDeceased],
        [E].[IsKnown],
        CAST( CASE WHEN [CB].[Id] IS NULL THEN 0 ELSE 1 END AS BIT ) AS [IsBot],
        [CB].[IsActive] AS [IsBotOn]
    INTO #Alias
    FROM [PersonAlias] AS [PA]
    INNER JOIN [Person] AS [P] ON [P].[Id] = [PA].[PersonId]
    INNER JOIN #Enrolled AS [E] ON [E].[PersonId] = [PA].[PersonId]
    LEFT JOIN [ChatBot] AS [CB] ON [CB].[PersonId] = [PA].[PersonId]
    WHERE [PA].[Guid] <> @ZeroGuid;

    CREATE CLUSTERED INDEX [IX_Alias] ON #Alias ( [PersonId] );

    -- The badge Data Views in the church's order. A badge listed twice keeps its first place, and a
    -- Data View of anything but people is left out, because holders are matched by person id.
    SELECT
        [DV].[Guid] AS [DataViewGuid],
        MIN( CAST( [J].[key] AS INT ) ) AS [SortOrder]
    INTO #BadgeViews
    FROM OPENJSON( @BadgeDataViewGuidsJson ) AS [J]
    INNER JOIN [DataView] AS [DV] ON [DV].[Guid] = CAST( [J].[value] AS UNIQUEIDENTIFIER )
    WHERE [DV].[EntityTypeId] = @PersonEntityTypeId
    GROUP BY [DV].[Guid];

    CREATE UNIQUE CLUSTERED INDEX [IX_BadgeViews] ON #BadgeViews ( [DataViewGuid] );

    -- FOR XML needs QUOTED_IDENTIFIER on, which a procedure takes from its creation, not its caller.
    SELECT
        [BP].[PersonId],
        STUFF( (
            SELECT ',' + LOWER( CAST( [DV].[Guid] AS VARCHAR( 36 ) ) )
            FROM [DataViewPersistedValue] AS [DVPV]
            INNER JOIN [DataView] AS [DV] ON [DV].[Id] = [DVPV].[DataViewId]
            INNER JOIN #BadgeViews AS [BV] ON [BV].[DataViewGuid] = [DV].[Guid]
            WHERE [DVPV].[EntityId] = [BP].[PersonId]
                AND ( [DV].[PersistedScheduleIntervalMinutes] IS NOT NULL OR [DV].[PersistedScheduleId] IS NOT NULL )
            ORDER BY [BV].[SortOrder]
            FOR XML PATH( '' ), TYPE ).value( '.', 'VARCHAR(MAX)' ), 1, 1, '' ) AS [BadgeKeys]
    INTO #Badges
    FROM (
        SELECT DISTINCT [DVPV].[EntityId] AS [PersonId]
        FROM [DataViewPersistedValue] AS [DVPV]
        INNER JOIN [DataView] AS [DV] ON [DV].[Id] = [DVPV].[DataViewId]
        INNER JOIN #BadgeViews AS [BV] ON [BV].[DataViewGuid] = [DV].[Guid]
        INNER JOIN #Enrolled AS [E] ON [E].[PersonId] = [DVPV].[EntityId]
        WHERE ( [DV].[PersistedScheduleIntervalMinutes] IS NOT NULL OR [DV].[PersistedScheduleId] IS NOT NULL )
    ) AS [BP];

    CREATE UNIQUE CLUSTERED INDEX [IX_Badges] ON #Badges ( [PersonId] );

    -- The aliases section.

    -- A person's primary alias row carries everything; their other aliases carry only the two ids,
    -- so a client holding an old alias resolves it and a merge heals itself on the next cycle. The
    -- last row is chat itself, the author of membership messages, with no person behind it, which
    -- only the whole restatement carries.
    SELECT
        [A].[AliasGuid] AS [person_alias_guid],
        [PR].[AliasGuid] AS [primary_person_alias_guid],
        -- A blank name is sent as none: the far side refuses an empty one, and the church with it.
        CASE WHEN [A].[IsPrimary] = 1 AND PATINDEX( @VisibleCharacterPattern, [A].[NickName] COLLATE Latin1_General_100_BIN2 ) > 0 THEN [A].[NickName] END AS [nick_name],
        CASE WHEN [A].[IsPrimary] = 1 AND PATINDEX( @VisibleCharacterPattern, [A].[LastName] COLLATE Latin1_General_100_BIN2 ) > 0 THEN [A].[LastName] END AS [last_name],

        -- A photo behind a binary file type that requires view security is not linked at all, because
        -- the far side serves this URL to every member of every channel the person is in.
        CASE WHEN [A].[IsPrimary] = 1 THEN
            CASE
                WHEN [BF].[Guid] IS NULL OR [BFT].[RequiresViewSecurity] = 1 THEN NULL
                ELSE CAST( @PublicApplicationRoot + N'GetImage.ashx?guid=' + LOWER( CAST( [BF].[Guid] AS NVARCHAR( 36 ) ) ) AS NVARCHAR( 400 ) )
            END
        END AS [avatar_url],

        CASE WHEN [A].[IsPrimary] = 1 THEN [CM].[Guid] END AS [campus_id],

        -- Joined here, and split into a list before it reaches the wire.
        CASE WHEN [A].[IsPrimary] = 1 AND [A].[IsBot] = 0 THEN [BK].[BadgeKeys] END AS [badge_keys],

        CASE WHEN [A].[IsPrimary] = 1 THEN COALESCE( [A].[IsChatProfilePublic], @ProfilesVisibleByDefault ) END AS [show_profile_details],
        -- Nobody starts a direct message with a bot: it would reach nobody, or whoever posts as it.
        -- Nor with somebody chat knows from closed groups alone, who may never have opened it.
        CASE WHEN [A].[IsPrimary] = 1 THEN
            CASE WHEN [A].[IsBot] = 1 OR [A].[IsKnown] = 0 THEN CAST( 0 AS BIT ) ELSE COALESCE( [A].[IsChatOpenDirectMessageAllowed], @OpenDirectMessagesByDefault ) END
        END AS [is_open_dm_allowed],

        CASE WHEN [A].[IsPrimary] = 1 THEN
            CASE WHEN [B].[PersonId] IS NULL OR [A].[IsBot] = 1 THEN CAST( 0 AS BIT ) ELSE CAST( 1 AS BIT ) END
        END AS [is_globally_banned],

        -- Pending and unset statuses pass the sign-in gate. A bot has its own on/off switch.
        CASE WHEN [A].[IsPrimary] = 1 THEN
            CAST( CASE WHEN [A].[IsBot] = 0 AND ( [A].[IsDeceased] = 1 OR [A].[RecordStatusValueId] = @InactiveRecordStatusValueId )
                       THEN 1 ELSE 0 END AS BIT )
        END AS [is_inactive],

        -- Read like the ban, from an active, unarchived membership, because it changes what the
        -- person may do in every shared channel and the platform has no other way to know it.
        CASE WHEN [A].[IsPrimary] = 1 THEN
            CASE WHEN [AD].[PersonId] IS NULL OR [A].[IsBot] = 1 THEN CAST( 0 AS BIT ) ELSE CAST( 1 AS BIT ) END
        END AS [is_chat_administrator],

        CASE WHEN [A].[IsPrimary] = 1 THEN [A].[IsBot] END AS [is_bot],

        -- Null for a person, so on and off belong to a bot alone.
        CASE WHEN [A].[IsPrimary] = 1 AND [A].[IsBot] = 1 THEN [A].[IsBotOn] END AS [bot_on]

    FROM #Alias AS [A]
    INNER JOIN #Alias AS [PR] ON [PR].[PersonId] = [A].[PersonId] AND [PR].[IsPrimary] = 1
    LEFT JOIN [Campus] AS [CM] ON [CM].[Id] = [A].[PrimaryCampusId]
    LEFT JOIN [BinaryFile] AS [BF] ON [BF].[Id] = [A].[PhotoId]
    LEFT JOIN [BinaryFileType] AS [BFT] ON [BFT].[Id] = [BF].[BinaryFileTypeId]
    LEFT JOIN #Badges AS [BK] ON [BK].[PersonId] = [A].[PersonId]
    LEFT JOIN (
        SELECT DISTINCT [GM].[PersonId]
        FROM [GroupMember] AS [GM]
        INNER JOIN [Group] AS [G] ON [G].[Id] = [GM].[GroupId]
        WHERE [G].[Guid] = @ChatBanListGroupGuid
            AND [GM].[GroupMemberStatus] = 1
            AND [GM].[IsArchived] = 0
    ) AS [B] ON [B].[PersonId] = [A].[PersonId]
    LEFT JOIN (
        SELECT DISTINCT [GM].[PersonId]
        FROM [GroupMember] AS [GM]
        INNER JOIN [Group] AS [G] ON [G].[Id] = [GM].[GroupId]
        WHERE [G].[Guid] = @ChatAdministratorsGroupGuid
            AND [GM].[GroupMemberStatus] = 1
            AND [GM].[IsArchived] = 0
    ) AS [AD] ON [AD].[PersonId] = [A].[PersonId]

    UNION ALL

    SELECT
        @ChatSystemAuthorGuid,
        @ChatSystemAuthorGuid,
        N'Rock',
        N'Chat',
        CAST( NULL AS NVARCHAR( 400 ) ),
        CAST( NULL AS UNIQUEIDENTIFIER ),
        CAST( NULL AS VARCHAR( MAX ) ),
        CAST( 1 AS BIT ),
        CAST( 0 AS BIT ),
        CAST( 0 AS BIT ),
        CAST( 0 AS BIT ),
        CAST( 0 AS BIT ),
        CAST( 0 AS BIT ),
        CAST( NULL AS BIT )
    WHERE @IsScoped = 0;

    -- The channels section.

    -- In the wire contract's column order and no other, because rows travel as positional arrays.
    --
    -- Five direct message settings are forced, because the far side refuses a direct message that is
    -- public, always shown, search indexed or campused, and any channel without a name, and Rock
    -- enforces none of them. One such row would fail the church's submission on every cycle.
    SELECT
        [CG].[ChannelGuid] AS [channel_id],

        -- Never null: a blank name would fail the whole submission.
        CASE WHEN PATINDEX( @VisibleCharacterPattern, [CG].[Name] COLLATE Latin1_General_100_BIN2 ) > 0 THEN LTRIM( RTRIM( [CG].[Name] ) ) ELSE N'Channel ' + CAST( [CG].[GroupId] AS NVARCHAR( 20 ) ) END AS [name],

        -- Not linked behind a file type that requires view security, for the same reason as a photo.
        CASE
            WHEN [BF].[Guid] IS NULL OR [BFT].[RequiresViewSecurity] = 1 THEN NULL
            ELSE @PublicApplicationRoot + N'GetImage.ashx?guid=' + LOWER( CAST( [BF].[Guid] AS NVARCHAR( 36 ) ) ) + N'&maxwidth=120&maxheight=120'
        END AS [icon_url],

        CASE WHEN [CG].[GroupTypeGuid] = @DirectMessageGroupTypeGuid THEN 'dm' ELSE 'shared' END AS [channel_type],

        -- A channel that is not open keeps its row and history but loses its reach: not public, not
        -- always shown and not searchable. A group whose members hold a Rock security
        -- role is never public, pinned or leavable either, so joining or leaving in chat, which
        -- writes Rock's group membership, never grants or drops a security role; Rock's own Manage
        -- Members right stays the only way in or out.
        CASE
            WHEN [CG].[GroupTypeGuid] = @DirectMessageGroupTypeGuid OR [CG].[IsOpen] = 0 OR [CG].[IsSecurityRole] = 1 THEN CAST( 0 AS BIT )
            ELSE COALESCE( [CG].[IsChatChannelPublicOverride], [CG].[IsChatChannelPublic] )
        END AS [is_public],

        CASE
            WHEN [CG].[GroupTypeGuid] = @DirectMessageGroupTypeGuid OR [CG].[IsOpen] = 0 OR [CG].[IsSecurityRole] = 1 THEN CAST( 0 AS BIT )
            ELSE COALESCE( [CG].[IsChatChannelAlwaysShownOverride], [CG].[IsChatChannelAlwaysShown] )
        END AS [always_shown],

        CASE
            WHEN [CG].[IsSecurityRole] = 1 THEN CAST( 0 AS BIT )
            ELSE COALESCE( [CG].[IsLeavingChatChannelAllowedOverride], [CG].[IsLeavingChatChannelAllowed] )
        END AS [leave_allowed],

        -- A direct message has no roster to hide, so the setting does not apply to it.
        CASE
            WHEN [CG].[GroupTypeGuid] = @DirectMessageGroupTypeGuid THEN CAST( 1 AS BIT )
            ELSE COALESCE( [CG].[CanViewMembersOverride], [CG].[CanViewMembers] )
        END AS [can_view_members],

        CASE WHEN [CG].[GroupTypeGuid] = @DirectMessageGroupTypeGuid THEN NULL ELSE [C].[Guid] END AS [campus_id],

        -- Rock numbers these modes and the wire names them, so the mapping is the thing that can be
        -- wrong. A test holds it against the values the contract publishes.
        CASE COALESCE( [CG].[ChatPushNotificationModeOverride], [CG].[ChatPushNotificationMode] )
            WHEN 1 THEN 'mentions'
            WHEN 2 THEN 'silent'
            ELSE 'all'
        END AS [notify_mode_default],

        CASE
            WHEN [CG].[GroupTypeGuid] = @DirectMessageGroupTypeGuid OR [CG].[IsOpen] = 0 THEN CAST( 0 AS BIT )
            ELSE COALESCE( [CG].[IsChatSearchIndexedOverride], [CG].[IsChatSearchIndexed] )
        END AS [is_search_indexed],

        -- At most 500 characters, which the far side refuses past, and a blank one sent as none.
        -- Cut short of a character that takes two UTF-16 units rather than
        -- through it, because half of one is not text the far side can read. A direct message is
        -- titled by its people and drawn with no description.
        CASE
            WHEN [CG].[GroupTypeGuid] = @DirectMessageGroupTypeGuid THEN NULL
            WHEN DATALENGTH( [DT].[Text] ) / 2 <= 500 THEN [DT].[Text]
            WHEN UNICODE( SUBSTRING( [DT].[Text], 500, 1 ) ) BETWEEN 55296 AND 56319 THEN RTRIM( LEFT( [DT].[Text], 499 ) )
            ELSE RTRIM( LEFT( [DT].[Text], 500 ) )
        END AS [description],

        -- A direct message's type is Rock's own, not a name anyone chose to show.
        CASE
            WHEN [CG].[GroupTypeGuid] = @DirectMessageGroupTypeGuid THEN NULL
            WHEN PATINDEX( @VisibleCharacterPattern, [CG].[GroupTypeName] COLLATE Latin1_General_100_BIN2 ) > 0 THEN LTRIM( RTRIM( [CG].[GroupTypeName] ) )
        END AS [group_type_name],

        -- The test that keeps such a group private above, sent on its own as well, so the far side
        -- keeps a Chat Administrator's reading of private rooms off a group whose members hold a
        -- security role, as Rock keeps a Chat Administrator's right to manage it off it. Never null,
        -- since the far side refuses a row without it rather than reading the room as open.
        [CG].[IsSecurityRole] AS [is_security_role],
        CASE
            WHEN [CG].[GroupTypeGuid] = @DirectMessageGroupTypeGuid THEN CAST( 0 AS BIT )
            ELSE COALESCE( [CG].[IsChatChannelReadOnlyOverride], [CG].[IsChatChannelReadOnly] )
        END AS [is_read_only]

    FROM #ChatGroups AS [CG]
    -- The description without the spaces, tabs and line breaks at either edge. LTRIM and RTRIM
    -- take spaces alone on the SQL Server versions Rock supports, and a description typed into a
    -- text box often ends in a line break. Null where there is nothing but whitespace.
    CROSS APPLY (
        SELECT
            PATINDEX( N'%[^ ' + NCHAR( 9 ) + NCHAR( 10 ) + NCHAR( 13 ) + N']%', [CG].[Description] ) AS [First],
            PATINDEX( N'%[^ ' + NCHAR( 9 ) + NCHAR( 10 ) + NCHAR( 13 ) + N']%', REVERSE( [CG].[Description] ) ) AS [FromEnd]
    ) AS [DE]
    CROSS APPLY (
        SELECT CASE
            WHEN [DE].[First] > 0 THEN SUBSTRING( [CG].[Description], [DE].[First], DATALENGTH( [CG].[Description] ) / 2 - [DE].[FromEnd] - [DE].[First] + 2 )
        END AS [Text]
    ) AS [DT]
    LEFT JOIN [Campus] AS [C] ON [C].[Id] = [CG].[CampusId]
    LEFT JOIN [BinaryFile] AS [BF] ON [BF].[Id] = [CG].[ChatChannelAvatarBinaryFileId]
    LEFT JOIN [BinaryFileType] AS [BFT] ON [BFT].[Id] = [BF].[BinaryFileTypeId]
    -- Every staged group, unscoped; a scoped call leaves out the ones it staged for enrolment.
    WHERE [CG].[IsRequested] = 1;

    -- The members section.

    -- Every row's channel and person are in the staged sets by construction, not by timing.
    --
    -- The ban expiry is returned in the organization's time zone, and the job moves it to UTC.
    --
    -- A person may hold several roles in one group and the far side keeps one row per person per
    -- channel, so the rows are folded: a leader in any role leads, a capability any role grants is
    -- granted, a ban in any role bans, and a ban without an end outlasts every dated one.
    --
    -- A person carried only by a ban on a row that is no membership leads nothing and is sent with
    -- no end: the far side reads a ban whose end has passed as a membership, and neither a removed
    -- person nor anybody in a closed channel may become a member by the clock. The row leaves at
    -- the first reading after the ban ends, when it is no longer staged. Beside a live row the
    -- person is a membership, so the folded ban keeps its end, an archived row's included, and the
    -- clock may lift it.
    SELECT
        [F].[ChannelGuid] AS [channel_id],
        [A].[AliasGuid] AS [person_alias_guid],
        [F].[IsLeader] AS [is_leader],
        [F].[CanMentionAll] AS [can_mention_all],
        [F].[IsBanned] AS [is_banned],
        [F].[BanExpiresAt] AS [ban_expires_at]
    FROM (
        SELECT
            [MR].[PersonId],
            [MR].[ChannelGuid],
            CAST( MAX( CASE WHEN [MR].[IsLive] = 1 THEN CAST( [GTR].[IsLeader] AS INT ) ELSE 0 END ) AS BIT ) AS [IsLeader],
            CAST( MAX( CASE WHEN [MR].[IsLive] = 1 THEN CAST( [GTR].[CanMentionAll] AS INT ) ELSE 0 END ) AS BIT ) AS [CanMentionAll],
            CAST( MAX( CAST( [MR].[IsChatBanned] AS INT ) ) AS BIT ) AS [IsBanned],
            CASE
                WHEN MAX( CAST( [MR].[IsLive] AS INT ) ) = 0 THEN NULL
                WHEN MAX( CASE WHEN [MR].[IsChatBanned] = 1 AND [MR].[ChatBannedUntil] IS NULL THEN 1 ELSE 0 END ) = 1 THEN NULL
                ELSE MAX( CASE WHEN [MR].[IsChatBanned] = 1 THEN [MR].[ChatBannedUntil] END )
            END AS [BanExpiresAt]
        FROM #MemberRows AS [MR]
        INNER JOIN [GroupTypeRole] AS [GTR] ON [GTR].[Id] = [MR].[GroupRoleId]
        GROUP BY [MR].[PersonId], [MR].[ChannelGuid]
    ) AS [F]
    INNER JOIN #Alias AS [A] ON [A].[PersonId] = [F].[PersonId] AND [A].[IsPrimary] = 1;

    -- The badges section.

    -- The sort order is the church's own badge order, so every client renders the same one. The
    -- highlight colour is returned raw, and the job derives the colour pair once for every client.
    -- A push never carries badges, so a scoped call returns none.
    SELECT
        [DV].[Guid] AS [badge_key],
        -- Never blank: the far side refuses a badge with no name, and the whole church with it.
        CASE WHEN PATINDEX( @VisibleCharacterPattern, [DV].[Name] COLLATE Latin1_General_100_BIN2 ) > 0 THEN [DV].[Name] ELSE N'Badge ' + CAST( [DV].[Id] AS NVARCHAR( 20 ) ) END AS [name],
        [DV].[IconCssClass] AS [icon_css],
        [DV].[HighlightColor] AS [highlight_color],
        [BV].[SortOrder] AS [sort_order]
    FROM #BadgeViews AS [BV]
    INNER JOIN [DataView] AS [DV] ON [DV].[Guid] = [BV].[DataViewGuid]
    -- Persisted as Rock counts it, interval or schedule: holders are read from persisted values alone.
    WHERE ( [DV].[PersistedScheduleIntervalMinutes] IS NOT NULL OR [DV].[PersistedScheduleId] IS NOT NULL )
        AND @IsScoped = 0
    ORDER BY [BV].[SortOrder];

    -- What was left out.

    -- Every configured badge whose Data View no longer exists, does not list people or is not
    -- persisted, and the person and the group with a guid of all zeros, so the job can name each
    -- one rather than let it quietly never appear. Only the whole restatement reports them. The
    -- mark says such a group is a chat channel, since the statement at the top gives it one too.
    --
    -- The one place where text from several tables meets. A database whose collation was changed can
    -- hold their columns in different ones, which SQL Server refuses to join, and with it every call,
    -- so each name is given the database's own.
    SELECT
        [L].[badge_key],
        [L].[name],
        [L].[reason]
    FROM (
        SELECT
            [J].[DataViewGuid] AS [badge_key],
            [DV].[Name] COLLATE DATABASE_DEFAULT AS [name],
            CASE
                WHEN [DV].[Id] IS NULL THEN 'missing'
                WHEN [DV].[EntityTypeId] <> @PersonEntityTypeId THEN 'not_people'
                ELSE 'not_persisted'
            END AS [reason],
            [J].[SortOrder]
        FROM (
            SELECT CAST( [value] AS UNIQUEIDENTIFIER ) AS [DataViewGuid], MIN( CAST( [key] AS INT ) ) AS [SortOrder]
            FROM OPENJSON( @BadgeDataViewGuidsJson )
            GROUP BY CAST( [value] AS UNIQUEIDENTIFIER )
        ) AS [J]
        LEFT JOIN [DataView] AS [DV] ON [DV].[Guid] = [J].[DataViewGuid]
        WHERE [DV].[Id] IS NULL
            OR [DV].[EntityTypeId] <> @PersonEntityTypeId
            OR ( [DV].[PersistedScheduleIntervalMinutes] IS NULL AND [DV].[PersistedScheduleId] IS NULL )

        UNION ALL

        SELECT
            NULL,
            CAST( [P].[Id] AS NVARCHAR( 20 ) ) + N', ' + COALESCE( [P].[NickName] COLLATE DATABASE_DEFAULT, N'' ) + N' ' + COALESCE( [P].[LastName] COLLATE DATABASE_DEFAULT, N'' ),
            'person',
            -2
        FROM [PersonAlias] AS [PA]
        INNER JOIN [Person] AS [P] ON [P].[Id] = [PA].[PersonId]
        INNER JOIN #Enrolled AS [E] ON [E].[PersonId] = [PA].[PersonId]
        WHERE [PA].[Guid] = @ZeroGuid

        UNION ALL

        SELECT
            NULL,
            CAST( [G].[Id] AS NVARCHAR( 20 ) ) + N', ' + [G].[Name] COLLATE DATABASE_DEFAULT,
            'group',
            -1
        FROM [Group] AS [G]
        WHERE [G].[Guid] = @ZeroGuid
            AND [G].[ChatChannelFirstEnabledDateTime] IS NOT NULL
    ) AS [L]
    WHERE @IsScoped = 0
    ORDER BY [L].[SortOrder];

    -- The keys that no longer qualify.

    -- Returned by a scoped call alone, after the six every call returns, so the whole restatement
    -- reads exactly what it always has. The platform stamps absent only the keys a push names, so
    -- each requested key the sections did not return is named here. Each set is its own IF with
    -- one statement in it, so that neither reads as a result set every call returns.
    IF @IsScoped = 1
    BEGIN
        -- Each requested group that is not a chat channel, by the guid its save recorded, which
        -- names it even when the group itself has been deleted.
        SELECT [SG].[GroupGuid] AS [channel_id]
        FROM #ScopeGroups AS [SG]
        WHERE NOT EXISTS (
            SELECT 1
            FROM #ChatGroups AS [CG]
            WHERE [CG].[ChannelGuid] = [SG].[GroupGuid] );
    END

    IF @IsScoped = 1
    BEGIN
        -- Each requested membership of a chat channel that the members section did not return:
        -- the membership keys, and every membership of each requested group in any status,
        -- archived or not. Compared per person and channel, as that section folds its rows, and
        -- keyed by the person's primary alias by the rule #Alias uses, whether or not the person is
        -- still enrolled. A person with no alias left has no row on the platform to stamp.
        --
        -- They can be merged away while this call runs, after their key was staged, so who they are
        -- now is asked once more here, where they are named. Distinct, since two keys can then be
        -- one person.
        SELECT DISTINCT
            [R].[ChannelGuid] AS [channel_id],
            [PA].[AliasGuid] AS [person_alias_guid]
        FROM (
            SELECT
                [SMK].[GroupGuid] AS [ChannelGuid],
                [SMK].[PersonId]
            FROM #ScopeMemberKeys AS [SMK]

            UNION

            SELECT
                [SGG].[GroupGuid],
                [GM].[PersonId]
            FROM #ScopeGroupGuids AS [SGG]
            INNER JOIN [Group] AS [G] ON [G].[Guid] = [SGG].[GroupGuid]
            INNER JOIN [GroupMember] AS [GM] ON [GM].[GroupId] = [G].[Id]
        ) AS [R]
        LEFT JOIN [PersonAlias] AS [Merged] ON [Merged].[AliasPersonId] = [R].[PersonId]
            AND [Merged].[PersonId] <> [R].[PersonId]
        -- Must pick the primary alias exactly as #Alias does: a removal keyed to a different alias
        -- never finds the row it is meant to remove. Repeated rather than shared so the full
        -- sync's #Alias stays a single join.
        CROSS APPLY (
            SELECT TOP 1 [PA].[Guid] AS [AliasGuid]
            FROM [PersonAlias] AS [PA]
            INNER JOIN [Person] AS [P] ON [P].[Id] = [PA].[PersonId]
            WHERE [PA].[PersonId] = COALESCE( [Merged].[PersonId], [R].[PersonId] )
                AND [PA].[Guid] <> @ZeroGuid
            ORDER BY CASE WHEN [PA].[Id] = [P].[PrimaryAliasId] THEN 0 ELSE 1 END, [PA].[Id]
        ) AS [PA]
        WHERE EXISTS (
                SELECT 1
                FROM #ChatGroups AS [CG]
                WHERE [CG].[ChannelGuid] = [R].[ChannelGuid] )
            AND NOT EXISTS (
                SELECT 1
                FROM #MemberRows AS [MR]
                WHERE [MR].[ChannelGuid] = [R].[ChannelGuid]
                    AND [MR].[PersonId] IN ( [R].[PersonId], [Merged].[PersonId] ) )
            -- Somebody merged since has a place of their own there, or a ban, that the members were
            -- read too early for. The merge's own push states it, so it is not called gone here.
            AND NOT EXISTS (
                SELECT 1
                FROM [GroupMember] AS [GM]
                INNER JOIN #ChatGroups AS [CG] ON [CG].[GroupId] = [GM].[GroupId]
                WHERE [CG].[ChannelGuid] = [R].[ChannelGuid]
                    AND [GM].[PersonId] = [Merged].[PersonId]
                    AND ( [GM].[IsChatBanned] = 1 OR ( [GM].[GroupMemberStatus] = 1 AND [GM].[IsArchived] = 0 ) ) );
    END
END
