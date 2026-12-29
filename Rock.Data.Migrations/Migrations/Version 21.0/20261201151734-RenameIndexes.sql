-- Renames indexes whose names do not follow EF6 conventions to the names the
-- schema check's name ratchet expects.
--
-- Rules, for each rename:
--   * Our index is found by its exact old name on that table (binary
--     comparison plus length, so case and trailing spaces count). If it is
--     not there, the row is skipped: it was already renamed, or a church
--     removed or renamed it.
--   * If some other index on that table already uses the new name (as SQL
--     Server compares names, ignoring case), it is a church's own index and
--     is renamed out of the way first, to <new name>_custom, or _custom2,
--     _custom3 and so on if that is taken.
--   * An old name that SQL Server considers equal to the new one (it differs
--     only in case or a trailing space) is renamed through a temporary name.
--
-- Before the renames, the plain IX_AccountId on FinancialTransactionDetail is
-- dropped, because IX_AccountId_TransactionId_Amount has the same key column
-- and also includes Amount and TransactionId, and takes its name.

IF EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [object_id] = OBJECT_ID( N'dbo.FinancialTransactionDetail' ) AND [name] COLLATE Latin1_General_BIN2 = N'IX_AccountId_TransactionId_Amount' )
    AND EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [object_id] = OBJECT_ID( N'dbo.FinancialTransactionDetail' ) AND [name] COLLATE Latin1_General_BIN2 = N'IX_AccountId' )
BEGIN
    DROP INDEX [IX_AccountId] ON [dbo].[FinancialTransactionDetail];
END

DECLARE @Renames TABLE (
    [RowNumber] [int] IDENTITY(1,1) NOT NULL,
    [TableName] [nvarchar](128) NOT NULL,
    [OldName] [nvarchar](128) NOT NULL,
    [NewName] [nvarchar](128) NOT NULL
);

INSERT INTO @Renames ( [TableName], [OldName], [NewName] )
VALUES
     ( N'dbo.AdaptiveMessageCategory', N'IX_AdaptiveMessageCategory', N'IX_AdaptiveMessageId_CategoryId' )
    ,( N'dbo.AnalyticsSourceAttendance', N'IX_AttendanceType_CurrentPerson_StartDateTime', N'IX_AttendanceTypeId_CurrentPersonKey_StartDateTime' )
    ,( N'dbo.AnalyticsSourceFamilyHistorical', N'IX_FamilyIdCurrentRow', N'IX_FamilyId_CurrentRowIndicator' )
    ,( N'dbo.AnalyticsSourceFinancialTransaction', N'IX_GivingID_TransactionDateTime_TransactionTypeValueId', N'IX_GivingId_TransactionTypeValueId_TransactionDateTime' )
    ,( N'dbo.AnalyticsSourcePersonHistorical', N'IX_PersonIdCurrentRow', N'IX_PersonId_CurrentRowIndicator' )
    ,( N'dbo.AttendanceOccurrence', N'IX_GroupId_LocationID_ScheduleID_Date', N'IX_GroupId_LocationId_ScheduleId_OccurrenceDate' )
    ,( N'dbo.Attribute', N'IX_EntityTypeId_EntityTypeQualifierColumn_EntityTypeQualifierValue_Key', N'IX_EntityTypeId_EntityTypeQualifierColumn_EntityTypeQualifierValue' )
    ,( N'dbo.AttributeQualifier', N'IX_AttributeIdKey', N'IX_AttributeId_Key' )
    ,( N'dbo.AttributeValue', N'IX_AttributeIdEntityId', N'IX_AttributeId_EntityId' )
    ,( N'dbo.AttributeValueHistorical', N'IX_AttributeValueIdCurrentRow', N'IX_AttributeValueId_CurrentRowIndicator' )
    ,( N'dbo.CommunicationRecipient', N'IX_ResponseCodeCreatedDateTime', N'IX_ResponseCode_CreatedDateTime' )
    ,( N'dbo.ContentChannelItemAssociation', N'IX_ContentChannelItemAssociation', N'IX_ContentChannelItemId_ChildContentChannelItemId' )
    ,( N'dbo.ContentCollectionSource', N'IX_ContentLibraryId', N'IX_ContentCollectionId' )
    ,( N'dbo.EventItemOccurrence', N'IX_Email', N'IX_ContactEmail' )
    ,( N'dbo.FieldType', N'IX_FieldTypeClass', N'IX_Class_Assembly' )
    ,( N'dbo.FinancialTransaction', N'IX_TransactionDateTime_SourceType_AuthorizedPerson_PaymentDetails', N'IX_TransactionDateTime' )
    ,( N'dbo.FinancialTransaction', N'IX_TransactionDateTime_TransactionTypeValueId_Person', N'IX_TransactionTypeValueId_AuthorizedPersonAliasId_TransactionDateTime' )
    ,( N'dbo.FinancialTransactionDetail', N'IX_AccountId_TransactionId_Amount', N'IX_AccountId' )
    ,( N'dbo.GroupHistorical', N'IX_GroupIdCurrentRow', N'IX_GroupId_CurrentRowIndicator' )
    ,( N'dbo.GroupLocationHistorical', N'IX_LocationIdCurrentRow', N'IX_GroupLocationId_CurrentRowIndicator' )
    ,( N'dbo.GroupMember', N'IX_GroupMemberGroupIdGroupRoleIdGroupMemberStatus', N'IX_GroupId_GroupRoleId_GroupMemberStatus' )
    ,( N'dbo.GroupMemberAssignment', N'IX_GroupMemberIdLocationIdScheduleId', N'IX_GroupMemberId_LocationId_ScheduleId' )
    ,( N'dbo.GroupMemberHistorical', N'IX_GroupMemberIdCurrentRow', N'IX_GroupMemberId_CurrentRowIndicator' )
    ,( N'dbo.GroupSync', N'IX_GroupIdGroupTypeRoleId', N'IX_GroupId_GroupTypeRoleId' )
    ,( N'dbo.History', N'IX_EntityTypeId_Verb', N'IX_EntityTypeId_Verb_RelatedEntityTypeId_RelatedEntityId_CreatedDateTime' )
    ,( N'dbo.HistoryLogin', N'IX_LoginAttemptDateTime', N'IX_LoginAttemptDateTime_SourceSiteId' )
    ,( N'dbo.InteractionComponent', N'IX_EntityId_ChannelId', N'IX_EntityId_InteractionChannelId' )
    ,( N'dbo.InteractiveExperienceOccurrence', N'IX_InteractiveExperienceScheduleIdCampusIdOccurrenceDateTime', N'IX_InteractiveExperienceScheduleId_CampusId_OccurrenceDateTime' )
    ,( N'dbo.PageContext', N'IX_PageIdEntityIdParameter', N'IX_PageId_Entity_IdParameter' )
    ,( N'dbo.PageShortLink', N'IX_Token ', N'IX_Token' )
    ,( N'dbo.Person', N'IX_PersonStatusValueId', N'IX_ConnectionStatusValueId' )
    ,( N'dbo.PersonPreference', N'IX_PersonAliasIdKey', N'IX_PersonAliasId_Key' )
    ,( N'dbo.WebFarmNodeMetric', N'IX_WebFarmNode_MetricType_MetricValueDateTime', N'IX_WebFarmNodeId_MetricType_MetricValueDateTime' )
    ,( N'dbo.WorkflowAction', N'IX_CompletedDateTIme', N'IX_CompletedDateTime' )
    ,( N'dbo.WorkflowActivity', N'IX_CompletedDateTimeActivatedDateTIme', N'IX_CompletedDateTime_ActivatedDateTime' );

DECLARE @RowNumber [int] = 1;
DECLARE @RowCount [int] = ( SELECT COUNT(*) FROM @Renames );
DECLARE @TableName [nvarchar](128);
DECLARE @OldName [nvarchar](128);
DECLARE @NewName [nvarchar](128);
DECLARE @ObjectId [int];
DECLARE @IndexId [int];
DECLARE @ConflictName [nvarchar](128);
DECLARE @CustomName [nvarchar](128);
DECLARE @CustomNumber [int];
DECLARE @Suffix [nvarchar](20);
DECLARE @QualifiedName [nvarchar](400);

WHILE @RowNumber <= @RowCount
BEGIN
    SELECT
        @TableName = [TableName]
        , @OldName = [OldName]
        , @NewName = [NewName]
    FROM @Renames
    WHERE [RowNumber] = @RowNumber;

    SET @ObjectId = OBJECT_ID( @TableName );
    SET @IndexId = NULL;

    SELECT @IndexId = [index_id]
    FROM [sys].[indexes]
    WHERE [object_id] = @ObjectId
        AND [name] COLLATE Latin1_General_BIN2 = @OldName
        AND DATALENGTH( [name] ) = DATALENGTH( @OldName );

    IF @IndexId IS NOT NULL
    BEGIN
        -- Move a church's index that already uses the new name out of the way.
        SET @ConflictName = NULL;

        SELECT @ConflictName = [name]
        FROM [sys].[indexes]
        WHERE [object_id] = @ObjectId
            AND [index_id] <> @IndexId
            AND [name] = @NewName;

        IF @ConflictName IS NOT NULL
        BEGIN
            SET @CustomNumber = 1;

            WHILE 1 = 1
            BEGIN
                SET @Suffix = CASE WHEN @CustomNumber = 1 THEN N'_custom' ELSE N'_custom' + CAST( @CustomNumber AS [nvarchar](10) ) END;
                SET @CustomName = LEFT( @NewName, 128 - LEN( @Suffix ) ) + @Suffix;

                IF NOT EXISTS ( SELECT 1 FROM [sys].[indexes] WHERE [object_id] = @ObjectId AND [name] = @CustomName )
                BEGIN
                    BREAK;
                END

                SET @CustomNumber = @CustomNumber + 1;
            END

            SET @QualifiedName = @TableName + N'.' + QUOTENAME( @ConflictName );
            EXEC [sp_rename] @objname = @QualifiedName, @newname = @CustomName, @objtype = N'INDEX';
        END

        -- A name SQL Server considers equal to the new one goes through a
        -- temporary name, since a rename to an equal name is not allowed.
        IF @OldName = @NewName
        BEGIN
            SET @QualifiedName = @TableName + N'.' + QUOTENAME( @OldName );
            EXEC [sp_rename] @objname = @QualifiedName, @newname = N'IX_RockIndexRenameTemporary', @objtype = N'INDEX';
            SET @OldName = N'IX_RockIndexRenameTemporary';
        END

        SET @QualifiedName = @TableName + N'.' + QUOTENAME( @OldName );
        EXEC [sp_rename] @objname = @QualifiedName, @newname = @NewName, @objtype = N'INDEX';
    END

    SET @RowNumber = @RowNumber + 1;
END
