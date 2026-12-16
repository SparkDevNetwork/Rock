-- Renames primary and foreign keys whose names were left behind by table
-- and column renames to the names EF6 conventions give them, so the schema
-- check's name ratchet passes. Each rename runs only when the key still has
-- its old name on that table and the new name is free, so the script can
-- run again safely.

DECLARE @Renames TABLE (
    [RowNumber] [int] IDENTITY(1,1) NOT NULL,
    [TableName] [nvarchar](128) NOT NULL,
    [OldName] [nvarchar](128) NOT NULL,
    [NewName] [nvarchar](128) NOT NULL
);

INSERT INTO @Renames ( [TableName], [OldName], [NewName] )
VALUES
     ( N'dbo.AchievementAttempt', N'FK_dbo.StreakAchievementAttempt_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.AchievementAttempt_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.AchievementAttempt', N'FK_dbo.StreakAchievementAttempt_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.AchievementAttempt_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.AchievementAttempt', N'FK_dbo.StreakAchievementAttempt_dbo.StreakTypeAchievementType_StreakTypeAchievementTypeId', N'FK_dbo.AchievementAttempt_dbo.AchievementType_AchievementTypeId' )
    ,( N'dbo.AchievementType', N'FK_dbo.StreakTypeAchievementType_dbo.Category_CategoryId', N'FK_dbo.AchievementType_dbo.Category_CategoryId' )
    ,( N'dbo.AchievementType', N'FK_dbo.StreakTypeAchievementType_dbo.EntityType_AchievementEntityTypeId', N'FK_dbo.AchievementType_dbo.EntityType_ComponentEntityTypeId' )
    ,( N'dbo.AchievementType', N'FK_dbo.StreakTypeAchievementType_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.AchievementType_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.AchievementType', N'FK_dbo.StreakTypeAchievementType_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.AchievementType_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.AchievementType', N'FK_dbo.StreakTypeAchievementType_dbo.StepStatus_AchievementStepStatusId', N'FK_dbo.AchievementType_dbo.StepStatus_AchievementStepStatusId' )
    ,( N'dbo.AchievementType', N'FK_dbo.StreakTypeAchievementType_dbo.StepType_AchievementStepTypeId', N'FK_dbo.AchievementType_dbo.StepType_AchievementStepTypeId' )
    ,( N'dbo.AchievementType', N'FK_dbo.StreakTypeAchievementType_dbo.WorkflowType_AchievementEndWorkflowTypeId', N'FK_dbo.AchievementType_dbo.WorkflowType_AchievementFailureWorkflowTypeId' )
    ,( N'dbo.AchievementType', N'FK_dbo.StreakTypeAchievementType_dbo.WorkflowType_AchievementStartWorkflowTypeId', N'FK_dbo.AchievementType_dbo.WorkflowType_AchievementStartWorkflowTypeId' )
    ,( N'dbo.AchievementType', N'FK_dbo.StreakTypeAchievementType_dbo.WorkflowType_AchievementSuccessWorkflowTypeId', N'FK_dbo.AchievementType_dbo.WorkflowType_AchievementSuccessWorkflowTypeId' )
    ,( N'dbo.AchievementTypePrerequisite', N'FK_dbo.StreakTypeAchievementTypePrerequisite_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.AchievementTypePrerequisite_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.AchievementTypePrerequisite', N'FK_dbo.StreakTypeAchievementTypePrerequisite_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.AchievementTypePrerequisite_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.AchievementTypePrerequisite', N'FK_dbo.StreakTypeAchievementTypePrerequisite_dbo.StreakTypeAchievementType_PrerequisiteStreakTypeAchievementTypeId', N'FK_dbo.AchievementTypePrerequisite_dbo.AchievementType_PrerequisiteAchievementTypeId' )
    ,( N'dbo.AchievementTypePrerequisite', N'FK_dbo.StreakTypeAchievementTypePrerequisite_dbo.StreakTypeAchievementType_StreakTypeAchievementTypeId', N'FK_dbo.AchievementTypePrerequisite_dbo.AchievementType_AchievementTypeId' )
    ,( N'dbo.AssetStorageProvider', N'FK_dbo.AssetStorageSystem_dbo.EntityType_EntityTypeId', N'FK_dbo.AssetStorageProvider_dbo.EntityType_EntityTypeId' )
    ,( N'dbo.AssetStorageProvider', N'FK_dbo.AssetStorageSystem_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.AssetStorageProvider_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.AssetStorageProvider', N'FK_dbo.AssetStorageSystem_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.AssetStorageProvider_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.BackgroundCheck', N'FK_dbo.BackgroundCheck_dbo.ConnectionRequest', N'FK_dbo.BackgroundCheck_dbo.ConnectionRequest_ConnectionRequestId' )
    ,( N'dbo.Badge', N'FK_dbo.PersonBadge_dbo.EntityType_EntityTypeId', N'FK_dbo.Badge_dbo.EntityType_BadgeComponentEntityTypeId' )
    ,( N'dbo.Badge', N'FK_dbo.PersonBadge_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.Badge_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.Badge', N'FK_dbo.PersonBadge_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.Badge_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.ConnectionOpportunityConnectorGroup', N'FK_dbo.ConnectionOpportunityGroupCampus_dbo.Campus_CampusId', N'FK_dbo.ConnectionOpportunityConnectorGroup_dbo.Campus_CampusId' )
    ,( N'dbo.ConnectionOpportunityConnectorGroup', N'FK_dbo.ConnectionOpportunityGroupCampus_dbo.ConnectionOpportunity_ConnectionOpportunityId', N'FK_dbo.ConnectionOpportunityConnectorGroup_dbo.ConnectionOpportunity_ConnectionOpportunityId' )
    ,( N'dbo.ConnectionOpportunityConnectorGroup', N'FK_dbo.ConnectionOpportunityGroupCampus_dbo.Group_ConnectorGroupId', N'FK_dbo.ConnectionOpportunityConnectorGroup_dbo.Group_ConnectorGroupId' )
    ,( N'dbo.ConnectionOpportunityConnectorGroup', N'FK_dbo.ConnectionOpportunityGroupCampus_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.ConnectionOpportunityConnectorGroup_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.ConnectionOpportunityConnectorGroup', N'FK_dbo.ConnectionOpportunityGroupCampus_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.ConnectionOpportunityConnectorGroup_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.ContactRelationshipChange', N'FK_dbo.ContactRelationshipChanges_dbo.Contact_ContactId', N'FK_dbo.ContactRelationshipChange_dbo.Contact_ContactId' )
    ,( N'dbo.ContactRelationshipChange', N'PK_dbo.ContactRelationshipChanges', N'PK_dbo.ContactRelationshipChange' )
    ,( N'dbo.ContentChannel', N'FK_dbo.ContentChannel_dbo.ContentType_ContentTypeId', N'FK_dbo.ContentChannel_dbo.ContentChannelType_ContentChannelTypeId' )
    ,( N'dbo.ContentChannelItem', N'FK_dbo.ContentItem_dbo.ContentChannel_ContentChannelId', N'FK_dbo.ContentChannelItem_dbo.ContentChannel_ContentChannelId' )
    ,( N'dbo.ContentChannelItem', N'FK_dbo.ContentItem_dbo.ContentType_ContentTypeId', N'FK_dbo.ContentChannelItem_dbo.ContentChannelType_ContentChannelTypeId' )
    ,( N'dbo.ContentChannelItem', N'FK_dbo.ContentItem_dbo.PersonAlias_ApprovedByPersonAliasId', N'FK_dbo.ContentChannelItem_dbo.PersonAlias_ApprovedByPersonAliasId' )
    ,( N'dbo.ContentChannelItem', N'FK_dbo.ContentItem_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.ContentChannelItem_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.ContentChannelItem', N'FK_dbo.ContentItem_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.ContentChannelItem_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.ContentChannelType', N'FK_dbo.ContentType_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.ContentChannelType_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.ContentChannelType', N'FK_dbo.ContentType_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.ContentChannelType_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.EventItemOccurrence', N'FK_dbo.EventItemCampus_dbo.Campus_CampusId', N'FK_dbo.EventItemOccurrence_dbo.Campus_CampusId' )
    ,( N'dbo.EventItemOccurrence', N'FK_dbo.EventItemCampus_dbo.EventItem_EventItemId', N'FK_dbo.EventItemOccurrence_dbo.EventItem_EventItemId' )
    ,( N'dbo.EventItemOccurrence', N'FK_dbo.EventItemCampus_dbo.PersonAlias_ContactPersonAliasId', N'FK_dbo.EventItemOccurrence_dbo.PersonAlias_ContactPersonAliasId' )
    ,( N'dbo.EventItemOccurrence', N'FK_dbo.EventItemCampus_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.EventItemOccurrence_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.EventItemOccurrence', N'FK_dbo.EventItemCampus_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.EventItemOccurrence_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.EventItemOccurrenceGroupMap', N'FK_dbo.EventItemCampusGroupMap_dbo.EventItemCampus_EventItemCampusId', N'FK_dbo.EventItemOccurrenceGroupMap_dbo.EventItemOccurrence_EventItemOccurrenceId' )
    ,( N'dbo.EventItemOccurrenceGroupMap', N'FK_dbo.EventItemCampusGroupMap_dbo.Group_GroupId', N'FK_dbo.EventItemOccurrenceGroupMap_dbo.Group_GroupId' )
    ,( N'dbo.EventItemOccurrenceGroupMap', N'FK_dbo.EventItemCampusGroupMap_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.EventItemOccurrenceGroupMap_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.EventItemOccurrenceGroupMap', N'FK_dbo.EventItemCampusGroupMap_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.EventItemOccurrenceGroupMap_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.EventItemOccurrenceGroupMap', N'FK_dbo.EventItemCampusGroupMap_dbo.RegistrationInstance_RegistrationInstanceId', N'FK_dbo.EventItemOccurrenceGroupMap_dbo.RegistrationInstance_RegistrationInstanceId' )
    ,( N'dbo.FinancialPaymentDetail', N'FK_dbo.FinancialPaymentDetail_dbo.FinancialPersonSavedAccount', N'FK_dbo.FinancialPaymentDetail_dbo.FinancialPersonSavedAccount_FinancialPersonSavedAccountId' )
    ,( N'dbo.Group', N'FK_dbo.Group_dbo.SignatureDocumentType_RequiredSignatureDocumentTypeId', N'FK_dbo.Group_dbo.SignatureDocumentTemplate_RequiredSignatureDocumentTemplateId' )
    ,( N'dbo.HistoryLogin', N'FK_dbo.HistoryLogin_dboSite_SourceSiteId', N'FK_dbo.HistoryLogin_dbo.Site_SourceSiteId' )
    ,( N'dbo.HistoryLogin', N'FK_dbo.HistoryLogin_dboUserLogin_UserLoginId', N'FK_dbo.HistoryLogin_dbo.UserLogin_UserLoginId' )
    ,( N'dbo.LearningClassActivityCompletion', N'FK_dbo.LearningActivityCompletion_dbo.Communication_SentNotificationCommunicationId', N'FK_dbo.LearningClassActivityCompletion_dbo.Communication_SentNotificationCommunicationId' )
    ,( N'dbo.LearningClassActivityCompletion', N'FK_dbo.LearningActivityCompletion_dbo.LearningParticipant_StudentId', N'FK_dbo.LearningClassActivityCompletion_dbo.LearningParticipant_StudentId' )
    ,( N'dbo.LearningClassActivityCompletion', N'FK_dbo.LearningActivityCompletion_dbo.PersonAlias_CompletedByPersonAliasId', N'FK_dbo.LearningClassActivityCompletion_dbo.PersonAlias_CompletedByPersonAliasId' )
    ,( N'dbo.LearningClassActivityCompletion', N'FK_dbo.LearningActivityCompletion_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.LearningClassActivityCompletion_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.LearningClassActivityCompletion', N'FK_dbo.LearningActivityCompletion_dbo.PersonAlias_GradedByPersonAliasId', N'FK_dbo.LearningClassActivityCompletion_dbo.PersonAlias_GradedByPersonAliasId' )
    ,( N'dbo.LearningClassActivityCompletion', N'FK_dbo.LearningActivityCompletion_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.LearningClassActivityCompletion_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.Metric', N'FK_dbo.Metric_dbo.PersonAlias_StewardPersonAliasId', N'FK_dbo.Metric_dbo.PersonAlias_MetricChampionPersonAliasId' )
    ,( N'dbo.PageShortLink', N'FK_dbo.SiteUrlMap_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.PageShortLink_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.PageShortLink', N'FK_dbo.SiteUrlMap_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.PageShortLink_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.PageShortLink', N'FK_dbo.SiteUrlMap_dbo.Site_SiteId', N'FK_dbo.PageShortLink_dbo.Site_SiteId' )
    ,( N'dbo.Person', N'FK_dbo.Person_dbo.DefinedValue_PersonStatusValueId', N'FK_dbo.Person_dbo.DefinedValue_ConnectionStatusValueId' )
    ,( N'dbo.RegistrationTemplate', N'FK_dbo.RegistrationTemplate_dbo.SignatureDocumentType_RequiredSignatureDocumentTypeId', N'FK_dbo.RegistrationTemplate_dbo.SignatureDocumentTemplate_RequiredSignatureDocumentTemplateId' )
    ,( N'dbo.SignatureDocument', N'FK_dbo.SignatureDocument_dbo.SignatureDocumentType_SignatureDocumentTypeId', N'FK_dbo.SignatureDocument_dbo.SignatureDocumentTemplate_SignatureDocumentTemplateId' )
    ,( N'dbo.SignatureDocumentTemplate', N'FK_dbo.SignatureDocumentType_dbo.BinaryFileType_BinaryFileTypeId', N'FK_dbo.SignatureDocumentTemplate_dbo.BinaryFileType_BinaryFileTypeId' )
    ,( N'dbo.SignatureDocumentTemplate', N'FK_dbo.SignatureDocumentType_dbo.EntityType_ProviderEntityTypeId', N'FK_dbo.SignatureDocumentTemplate_dbo.EntityType_ProviderEntityTypeId' )
    ,( N'dbo.SignatureDocumentTemplate', N'FK_dbo.SignatureDocumentType_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.SignatureDocumentTemplate_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.SignatureDocumentTemplate', N'FK_dbo.SignatureDocumentType_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.SignatureDocumentTemplate_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.Streak', N'FK_dbo.SequenceEnrollment_dbo.Location_LocationId', N'FK_dbo.Streak_dbo.Location_LocationId' )
    ,( N'dbo.Streak', N'FK_dbo.SequenceEnrollment_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.Streak_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.Streak', N'FK_dbo.SequenceEnrollment_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.Streak_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.Streak', N'FK_dbo.SequenceEnrollment_dbo.PersonAlias_PersonAliasId', N'FK_dbo.Streak_dbo.PersonAlias_PersonAliasId' )
    ,( N'dbo.Streak', N'FK_dbo.SequenceEnrollment_dbo.Sequence_SequenceId', N'FK_dbo.Streak_dbo.StreakType_StreakTypeId' )
    ,( N'dbo.StreakType', N'FK_dbo.Sequence_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.StreakType_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.StreakType', N'FK_dbo.Sequence_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.StreakType_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.StreakTypeExclusion', N'FK_dbo.SequenceOccurrenceExclusion_dbo.Location_LocationId', N'FK_dbo.StreakTypeExclusion_dbo.Location_LocationId' )
    ,( N'dbo.StreakTypeExclusion', N'FK_dbo.SequenceOccurrenceExclusion_dbo.PersonAlias_CreatedByPersonAliasId', N'FK_dbo.StreakTypeExclusion_dbo.PersonAlias_CreatedByPersonAliasId' )
    ,( N'dbo.StreakTypeExclusion', N'FK_dbo.SequenceOccurrenceExclusion_dbo.PersonAlias_ModifiedByPersonAliasId', N'FK_dbo.StreakTypeExclusion_dbo.PersonAlias_ModifiedByPersonAliasId' )
    ,( N'dbo.StreakTypeExclusion', N'FK_dbo.SequenceOccurrenceExclusion_dbo.Sequence_SequenceId', N'FK_dbo.StreakTypeExclusion_dbo.StreakType_StreakTypeId' );

DECLARE @RowNumber [int] = 1;
DECLARE @RowCount [int] = ( SELECT COUNT(*) FROM @Renames );
DECLARE @TableName [nvarchar](128);
DECLARE @OldName [nvarchar](128);
DECLARE @NewName [nvarchar](128);
DECLARE @QualifiedOldName [nvarchar](300);

WHILE @RowNumber <= @RowCount
BEGIN
    SELECT
        @TableName = [TableName]
        , @OldName = [OldName]
        , @NewName = [NewName]
    FROM @Renames
    WHERE [RowNumber] = @RowNumber;

    IF EXISTS ( SELECT 1 FROM [sys].[objects] WHERE [name] = @OldName AND [parent_object_id] = OBJECT_ID( @TableName ) AND [type] IN ( 'F', 'PK' ) )
        AND NOT EXISTS ( SELECT 1 FROM [sys].[objects] WHERE [name] = @NewName AND [schema_id] = SCHEMA_ID( N'dbo' ) )
    BEGIN
        SET @QualifiedOldName = N'[dbo].' + QUOTENAME( @OldName );

        EXEC [sp_rename] @objname = @QualifiedOldName, @newname = @NewName, @objtype = N'OBJECT';
    END

    SET @RowNumber = @RowNumber + 1;
END
