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
using System.ComponentModel.DataAnnotations;
using System.Data.Entity;
using System.Linq;

using Rock;
using Rock.Attribute;
using Rock.Cms.StructuredContent;
using Rock.Communication;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Blocks.Communication.CommunicationEntry;
using Rock.Model;
using Rock.Security;
using Rock.Security.SecurityGrantRules;
using Rock.Tasks;
using Rock.Utility;
using Rock.ViewModels.Blocks.Communication.CommunicationEntry;
using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

using CommunicationType = Rock.Model.CommunicationType;

namespace Rock.Blocks.Communication
{
    /// <summary>
    /// User control for creating a new communication.  This block should be used on same page as the CommunicationDetail block and only visible when editing a new or transient communication
    /// </summary>
    /// <seealso cref="Rock.Blocks.RockBlockType" />
    [DisplayName( "Communication Entry" )]
    [Category( "Communication" )]
    [Description( "Used for creating and sending a new communications such as email, SMS, etc. to recipients." )]
    [SupportedSiteTypes( SiteType.Web )]

    #region Block Attributes

    [SecurityAction( Authorization.APPROVE, "The roles and/or users that have access to approve new communications." )]

    [BooleanField( "Enable Lava",
        Key = AttributeKey.EnableLava,
        Description = "When enabled, allows lava in the message. When disabled, lava is removed from the message without resolving it.",
        DefaultBooleanValue = false,
        IsRequired = true,
        Order = 0 )]

    [LavaCommandsField( "Enabled Lava Commands",
        Key = AttributeKey.EnabledLavaCommands,
        Description = "The Lava commands that should be enabled for this block if Enable Lava is checked.",
        IsRequired = false,
        Order = 1 )]

    [BooleanField( "Enable Person Parameter",
        Key = AttributeKey.EnablePersonParameter,
        Description = "When enabled, allows passing a 'Person' or 'PersonId' querystring parameter with a person Id to the block to create a communication for that person.",
        DefaultBooleanValue = false,
        IsRequired = false,
        Order = 2 )]

    [ComponentsField( "Rock.Communication.MediumContainer, Rock",
        "Mediums",
        Key = AttributeKey.Mediums,
        Description = "The Mediums that should be available to user to send through (If none are selected, all active mediums will be available).",
        IsRequired = false,
        Order = 3 )]

    [CommunicationTemplateField( "Default Template",
        Key = AttributeKey.DefaultTemplate,
        Description = "The default template to use for a new communication. (Note: This will only be used if the template is for the same medium as the communication.)",
        IsRequired = false,
        Order = 4 )]

    [IntegerField( "Maximum Recipients",
        Key = AttributeKey.MaximumRecipients,
        Description = "The maximum number of recipients allowed before communication will need to be approved.",
        IsRequired = false,
        DefaultIntegerValue = 0,
        Order = 5 )]

    [BooleanField( "Send When Approved",
        Key = AttributeKey.SendWhenApproved,
        Description = @"When enabled, the block will send the communication immediately if it matches the approval criteria. If this is set to false, the block will not send the email and instead will defer the sending to the next run of the ""Send Communications"" job.",
        DefaultBooleanValue = true,
        Order = 6 )]

    [CustomDropdownListField( "Mode",
        Description = "The mode to use ('Simple' mode will prevent users from searching/adding new people to communication).",
        ListSource = "Full,Simple",
        Key = AttributeKey.Mode,
        IsRequired = true,
        DefaultValue = "Full",
        Order = 7 )]

    [BooleanField( "Allow CC/Bcc",
        Key = AttributeKey.AllowCcBcc,
        Description = "Allow CC and BCC addresses to be entered for email communications?",
        DefaultBooleanValue = false,
        Order = 8 )]

    [BooleanField( "Show Attachment Uploader",
        Key = AttributeKey.ShowAttachmentUploader,
        Description = "Should the attachment uploader be shown for email communications?",
        DefaultBooleanValue = true,
        Order = 9 )]

    [SystemPhoneNumberField( "Allowed SMS Numbers",
        Key = AttributeKey.AllowedSMSNumbers,
        Description = "Set the allowed FROM numbers to appear when in SMS mode (if none are selected all numbers will be included).",
        IsRequired = false,
        AllowMultiple = true,
        Order = 10 )]

    [BooleanField( "Simple Communications Are Bulk",
        Key = AttributeKey.SendSimpleAsBulk,
        Description = "Should simple mode communications be sent as a bulk communication?",
        DefaultBooleanValue = true,
        Order = 11 )]

    [BinaryFileTypeField( "Attachment Binary File Type",
        Key = AttributeKey.AttachmentBinaryFileType,
        Description = "The FileType to use for files that are attached to an sms or email communication.",
        IsRequired = true,
        DefaultBinaryFileTypeGuid = Rock.SystemGuid.BinaryFiletype.COMMUNICATION_ATTACHMENT,
        Order = 12 )]

    [BooleanField( "Default As Bulk",
        Key = AttributeKey.DefaultAsBulk,
        Description = "Should new entries be flagged as bulk communication by default?",
        DefaultBooleanValue = false,
        Order = 13 )]

    [BooleanField( "Show Email Metrics Reminder Options",
        Key = AttributeKey.ShowEmailMetricsReminderOptions,
        Description = "Should the email metrics reminder options be shown after a communication is sent?",
        DefaultBooleanValue = false,
        Order = 14 )]

    [BooleanField( "Show Additional Email Recipients",
        Key = AttributeKey.ShowAdditionalEmailRecipients,
        Description = "Allow additional email recipients to be entered for email communications?",
        DefaultBooleanValue = false,
        Order = 15 )]

    [BooleanField( "Show Duplicate Prevention Option",
        Key = AttributeKey.ShowDuplicatePreventionOption,
        Description = "Set this to true to show an option to prevent communications from being sent to people with the same email/SMS addresses. Typically, in Rock you’d want to send two emails as each will be personalized to the individual.",
        DefaultBooleanValue = false,
        Order = 16 )]

    [BooleanField( "Enable Communication List Selection",
        Key = AttributeKey.EnableCommunicationListSelection,
        Description = "Set this to true to let the sender choose a Communication List as the recipient source instead of adding recipients individually.",
        DefaultBooleanValue = false,
        Order = 17 )]

    [TextField( "Document Root Folder",
        Key = AttributeKey.DocumentRootFolder,
        Description = "The folder to use as the root when browsing or uploading documents.",
        IsRequired = false,
        DefaultValue = "~/Content",
        Category = AttributeCategory.HtmlEditorSettings,
        Order = 16 )]

    [TextField( "Image Root Folder",
        Key = AttributeKey.ImageRootFolder,
        Description = "The folder to use as the root when browsing or uploading images.",
        IsRequired = false,
        DefaultValue = "~/Content",
        Category = AttributeCategory.HtmlEditorSettings,
        Order = 17 )]

    [BooleanField( "User Specific Folders",
        Key = AttributeKey.UserSpecificFolders,
        Description = "Should the root folders be specific to current user?",
        DefaultBooleanValue = false,
        Category = AttributeCategory.HtmlEditorSettings,
        Order = 18 )]

    [BooleanField( "Enable Asset Manager",
        Key = AttributeKey.EnableAssetManager,
        Description = "Allows individuals to have access to the asset manager. This includes browsing existing files as well as modifying existing and uploading new files.",
        DefaultBooleanValue = false,
        Category = AttributeCategory.HtmlEditorSettings,
        Order = 19 )]

    #endregion Block Attributes

    [Rock.SystemGuid.EntityTypeGuid( "26C0C9A1-1383-48D5-A062-E05622A1CBF2" )]
    [Rock.SystemGuid.BlockTypeGuid( "F6A780EB-66A7-475D-A42E-3C29AD5A89D3" )]
    public class CommunicationEntry : RockBlockType
    {
        #region Categories

        private static class AttributeCategory
        {
            public const string HtmlEditorSettings = "HTML Editor Settings";
        }

        #endregion

        #region Keys

        /// <summary>
        /// Keys to use for Block Attributes.
        /// </summary>
        private static class AttributeKey
        {
            public const string AllowCcBcc = "AllowCcBcc";
            public const string AttachmentBinaryFileType = "AttachmentBinaryFileType";
            public const string EnabledLavaCommands = "EnabledLavaCommands";
            public const string MaximumRecipients = "MaximumRecipients";
            public const string SendWhenApproved = "SendWhenApproved";
            public const string AllowedSMSNumbers = "AllowedSMSNumbers";
            public const string SendSimpleAsBulk = "IsBulk";
            public const string ImageRootFolder = "ImageRootFolder";
            public const string DocumentRootFolder = "DocumentRootFolder";
            public const string Mode = "Mode";
            public const string UserSpecificFolders = "UserSpecificFolders";
            public const string DefaultAsBulk = "DefaultAsBulk";
            public const string ShowAttachmentUploader = "ShowAttachmentUploader";
            public const string Mediums = "Mediums";
            public const string DefaultTemplate = "DefaultTemplate";
            public const string EnableLava = "EnableLava";
            public const string EnablePersonParameter = "EnablePersonParameter";
            public const string ShowEmailMetricsReminderOptions = "ShowEmailMetricsReminderOptions";
            public const string ShowAdditionalEmailRecipients = "ShowAdditionalEmailRecipients";
            public const string ShowDuplicatePreventionOption = "ShowDuplicatePreventionOption";
            public const string EnableAssetManager = "EnableAssetManager";
            public const string EnableCommunicationListSelection = "EnableCommunicationListSelection";
        }

        /// <summary>
        /// Keys to use for SMS Medium Attributes.
        /// </summary>
        private static class SmsMediumAttributeKey
        {
            public const string CharacterLimit = "CharacterLimit";
        }

        /// <summary>
        /// Keys to use for Page parameters.
        /// </summary>
        private static class PageParameterKey
        {
            // Allows Communication Id, Guid, or IdKey values.
            public const string CommunicationId = "CommunicationId";

            // "Person" allows Person Id, Guid, or IdKey values,
            // while the older "PersonId" only supports Id.
            public const string Person = "Person";
            public const string PersonId = "PersonId";

            // "Medium" allows Medium [Entity Type] Id, Guid, or IdKey values,
            // while the older "MediumId" only supports Id.
            public const string Medium = "Medium";
            public const string MediumId = "MediumId";

            public const string Edit = "Edit";
            public const string TemplateGuid = "TemplateGuid";
        }

        #endregion

        #region Fields

        /// <summary>
        /// The backing field for the <see cref="PersonId"/> property.
        /// </summary>
        private int? _personId;

        /// <summary>
        /// The backing field for the <see cref="MediumEntityTypeId"/> property.
        /// </summary>
        private int? _mediumEntityTypeId;

        #endregion

        #region Properties

        /// <summary>
        /// Gets the mode to use ( 'Simple' mode will prevent users from searching/adding new people to communication).
        /// </summary>
        private Mode Mode
        {
            get
            {
                var mode = GetAttributeValue( AttributeKey.Mode );

                // Full mode when mode is empty or when mode == "Full".
                if ( mode.IsNullOrWhiteSpace() || mode.Equals( "Full", StringComparison.OrdinalIgnoreCase ) )
                {
                    return Mode.Full;
                }
                else
                {
                    return Mode.Simple;
                }
            }
        }

        /// <summary>
        /// Gets a value indicating whether lava is supported.
        /// </summary>
        /// <value>
        /// <see langword="true"/> if lava in the message should be resolved; otherwise, <see langword="false"/> if lava should be removed from the message without resolving it.
        /// </value>
        private bool IsLavaEnabled => GetAttributeValue( AttributeKey.EnableLava ).AsBoolean();

        /// <summary>
        /// Gets the maximum number of recipients allowed before communication will need to be approved.
        /// </summary>
        private int MaximumRecipients => GetAttributeValue( AttributeKey.MaximumRecipients ).AsInteger();

        /// <summary>
        /// Gets a value indicating whether new communications should be flagged as bulk communications.
        /// </summary>
        private bool DefaultAsBulk => GetAttributeValue( AttributeKey.DefaultAsBulk ).AsBoolean();

        /// <summary>
        /// Should simple mode communications be sent as a bulk communication?
        /// </summary>
        private bool IsSendSimpleAsBulkEnabled => GetAttributeValue( AttributeKey.SendSimpleAsBulk ).AsBoolean();

        /// <summary>
        /// When enabled, allows passing a 'Person' or 'PersonId' querystring parameter with a person Id to the block to create a communication for that person.
        /// </summary>
        private bool IsPersonPageParameterEnabled => GetAttributeValue( AttributeKey.EnablePersonParameter ).AsBoolean();

        /// <summary>
        /// Gets the Mediums that should be available to user to send through (If none are selected, all active mediums will be available).
        /// </summary>
        private List<Guid> DisplayedMediumGuids => GetAttributeValue( AttributeKey.Mediums ).SplitDelimitedValues().AsGuidList();

        /// <summary>
        /// Gets the default template to use for a new communication.
        /// </summary>
        /// <remarks>
        /// (Note: This will only be used if the template is for the same medium as the communication.)
        /// </remarks>
        private Guid? DefaultTemplateGuid => GetAttributeValue( AttributeKey.DefaultTemplate ).AsGuidOrNull();

        /// <summary>
        /// Gets the Lava commands that should be enabled for this HTML block if Enable Lava is checked.
        /// </summary>
        private string EnabledLavaCommands => GetAttributeValue( AttributeKey.EnabledLavaCommands );

        /// <summary>
        /// Should communication be sent once it's approved (vs. just being queued for scheduled job to send)?
        /// </summary>
        private bool IsSendWhenApprovedEnabled => GetAttributeValue( AttributeKey.SendWhenApproved ).AsBoolean();

        /// <summary>
        /// Gets the FileType to use for files that are attached to an sms or email communication.
        /// </summary>
        private Guid AttachmentBinaryFileTypeGuid => GetAttributeValue( AttributeKey.AttachmentBinaryFileType ).AsGuidOrNull() ?? Rock.SystemGuid.BinaryFiletype.COMMUNICATION_ATTACHMENT.AsGuid();

        /// <summary>
        /// Gets the allowed FROM numbers that appear when in SMS mode (if none are selected all numbers will be included).
        /// </summary>
        private List<Guid> AllowedSmsNumbers => GetAttributeValue( AttributeKey.AllowedSMSNumbers ).SplitDelimitedValues( whitespace: true ).AsGuidList();

        /// <summary>
        /// Gets the folder to use as the root when browsing or uploading documents.
        /// This is the current user's own folder when <see cref="IsUserSpecificRoot"/> is enabled.
        /// </summary>
        private string DocumentRootFolder => GetUserSpecificRootFolder( GetAttributeValue( AttributeKey.DocumentRootFolder ) );

        /// <summary>
        /// Gets the folder to use as the root when browsing or uploading images.
        /// This is the current user's own folder when <see cref="IsUserSpecificRoot"/> is enabled.
        /// </summary>
        private string ImageFolderRoot => GetUserSpecificRootFolder( GetAttributeValue( AttributeKey.ImageRootFolder ) );

        /// <summary>
        /// Should the attachment uploader be shown for email communications?
        /// </summary>
        private bool IsAttachmentUploaderShown => GetAttributeValue( AttributeKey.ShowAttachmentUploader ).AsBoolean();

        /// <summary>
        /// Should the root folders be specific to current user?
        /// </summary>
        private bool IsUserSpecificRoot => GetAttributeValue( AttributeKey.UserSpecificFolders ).AsBoolean();

        /// <summary>
        /// Allow CC and Bcc addresses to be entered for email communications?
        /// </summary>
        private bool IsCcBccEntryAllowed => GetAttributeValue( AttributeKey.AllowCcBcc ).AsBoolean();

        /// <summary>
        /// Should the email metrics reminder options be shown after a communication is sent?
        /// </summary>
        private bool AreEmailMetricsReminderOptionsShown => GetAttributeValue( AttributeKey.ShowEmailMetricsReminderOptions ).AsBoolean();

        /// <summary>
        /// Allow additional email recipients to be entered for email communications?
        /// </summary>
        private bool AreAdditionalEmailRecipientsAllowed => GetAttributeValue( AttributeKey.ShowAdditionalEmailRecipients ).AsBoolean();

        /// <summary>
        /// Gets the Edit page parameter indicating whether the block should be in edit mode.
        /// </summary>
        private bool EditPageParameter => PageParameter( PageParameterKey.Edit ).AsBoolean();

        /// <summary>
        /// Gets the Person entity key passed to the "Person" or "PersonId" page parameter.
        /// </summary>
        private string PersonOrPersonIdPageParameter
        {
            get
            {
                var personPageParameter = PageParameter( PageParameterKey.Person );

                if ( personPageParameter.IsNotNullOrWhiteSpace() )
                {
                    return personPageParameter;
                }
                else
                {
                    // Only allow the PersonId to contain an ID, but return it as a string so it can be used as an entity key.
                    return PageParameter( PageParameterKey.PersonId ).AsIntegerOrNull()?.ToString();
                }
            }
        }

        /// <summary>
        /// Gets the Person entity identifier representing the key passed to the "Person" or "PersonId" page parameter.
        /// </summary>
        private int? PersonId
        {
            get
            {
                if ( !_personId.HasValue )
                {
                    var personId = new PersonService( RockContext )
                        .GetQueryableByKey( PersonOrPersonIdPageParameter, !this.PageCache.Layout.Site.DisablePredictableIds )
                        .Select( p => p.Id )
                        .FirstOrDefault();

                    if ( personId > 0 )
                    {
                        _personId = personId;
                    }
                }

                return _personId;
            }
        }

        /// <summary>
        /// Gets the Communication entity key passed to the "CommunicationId" page parameter.
        /// </summary>
        private string CommunicationIdPageParameter => PageParameter( PageParameterKey.CommunicationId );

        /// <summary>
        /// Gets the Medium entity type key passed to the "Medium" or "MediumId" page parameter.
        /// </summary>
        private string MediumOrMediumIdPageParameter
        {
            get
            {
                var mediumPageParameter = PageParameter( PageParameterKey.Medium );

                if ( mediumPageParameter.IsNotNullOrWhiteSpace() )
                {
                    return mediumPageParameter;
                }
                else
                {
                    // Only allow the MediumId to contain an ID, but return it as a string so it can be used as an entity key.
                    return PageParameter( PageParameterKey.MediumId ).AsIntegerOrNull()?.ToString();
                }
            }
        }

        /// <summary>
        /// Gets the Medium entity type identifier representing the key passed to the "Medium" or "MediumId" page parameter.
        /// </summary>
        private int? MediumEntityTypeId
        {
            get
            {
                if ( !_mediumEntityTypeId.HasValue )
                {
                    var mediumEntityTypeId = new EntityTypeService( RockContext )
                        .GetQueryableByKey( MediumOrMediumIdPageParameter, !this.PageCache.Layout.Site.DisablePredictableIds )
                        .Select( et => et.Id )
                        .FirstOrDefault();

                    if ( mediumEntityTypeId > 0 )
                    {
                        _mediumEntityTypeId = mediumEntityTypeId;
                    }
                }

                return _mediumEntityTypeId;
            }
        }

        /// <summary>
        /// Gets the TemplateGuid page parameter.
        /// </summary>
        private Guid? TemplateGuidPageParameter => PageParameter( PageParameterKey.TemplateGuid ).AsGuidOrNull();

        /// <summary>
        /// Set this to true to show an option to prevent communications from being sent to people with the same email/SMS addresses. Typically, in Rock you’d want to send two emails as each will be personalized to the individual.
        /// </summary>
        private bool IsDuplicatePreventionOptionShown => GetAttributeValue( AttributeKey.ShowDuplicatePreventionOption ).AsBoolean();

        /// <summary>
        /// Gets a value indicating whether the communication list selector is enabled by block configuration.
        /// </summary>
        private bool IsCommunicationListSelectionEnabled => GetAttributeValue( AttributeKey.EnableCommunicationListSelection ).AsBoolean();

        /// <summary>
        /// Determines if the asset manager will be enabled when using the HTML editor.
        /// </summary>
        private bool EnableAssetManager => GetAttributeValue( AttributeKey.EnableAssetManager ).AsBoolean();

        #endregion

        #region Base Control Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var currentPerson = GetCurrentPerson();
                var communication = LoadCommunication( rockContext );
                var authorization = GetAuthorization( currentPerson, communication );

                var box = new CommunicationEntryInitializationBox();

                if ( authorization.CanViewBlock )
                {
                    // Communication is either new or can be editted.

                    box.AreAdditionalEmailRecipientsAllowed = this.AreAdditionalEmailRecipientsAllowed;
                    box.AreEmailMetricsReminderOptionsShown = this.AreEmailMetricsReminderOptionsShown;
                    box.IsDuplicatePreventionOptionShown = this.IsDuplicatePreventionOptionShown;
                    box.Authorization = authorization;
                    box.EnableAssetManager = EnableAssetManager && IsAssetManagerViewAuthorized();
                    box.IsCcBccEntryAllowed = this.IsCcBccEntryAllowed;
                    box.IsHidden = false;
                    box.IsEditMode = this.EditPageParameter;
                    box.IsLavaEnabled = this.IsLavaEnabled;
                    box.MaximumRecipientsBeforeApprovalRequired = this.MaximumRecipients;
                    box.Mediums = GetMediums( currentPerson );
                    box.Mode = this.Mode;
                    box.SecurityGrantToken = GetSecurityGrantToken();
                    box.Title = GetTitle( communication );

                    var communicationData = GetInitialCommunicationData( rockContext, communication, currentPerson, box.Mediums.Select( m => m.Value.AsGuid() ) );
                    box.Communication = communicationData.Communication;
                    box.MediumOptions = communicationData.MediumOptions;
                    box.IsCommunicationListSelectionEnabled = this.IsCommunicationListSelectionEnabled;

                    // The Full-mode selector defaults to the communication's current list, so the
                    // groups are always sent when the feature is on (even for a communication that
                    // already carries a list). Without them the dropdown has no option matching the
                    // loaded list and collapses its selection to the "Manual Recipient List" sentinel.
                    if ( box.IsCommunicationListSelectionEnabled )
                    {
                        box.CommunicationListGroups = GetCommunicationListGroupBags( rockContext, currentPerson );
                    }
                }
                else
                {
                    // The person does not have authorization to view the block.
                    // If there is a CommunicationDetail block on this page, it'll be shown instead.
                    box.IsHidden = true;
                }

                return box;
            }
        }

        #endregion

        #region Block Actions

        /// <summary>
        /// Gets the options for a specific medium.
        /// </summary>
        /// <param name="mediumEntityTypeGuid">The medium entity type unique identifier.</param>
        [BlockAction( "GetMediumOptions" )]
        public BlockActionResult GetMediumOptions( Guid mediumEntityTypeGuid )
        {
            if ( !mediumEntityTypeGuid.Validate( "Medium Type" ).IsNotEmpty( out var validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            var mediumOptions = GetMediumOptions( mediumEntityTypeGuid, GetCurrentPerson() );
            return ActionOk( mediumOptions );
        }

        /// <summary>
        /// Gets recipient data for a person.
        /// </summary>
        /// <param name="personAliasGuid">The person alias unique identifier.</param>
        [BlockAction( "GetRecipient" )]
        public BlockActionResult GetRecipient( Guid personAliasGuid )
        {
            if ( !personAliasGuid.Validate( "Person" ).IsNotEmpty( out var validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            var recipient = GetRecipientBags(
                RockContext,
                new RecipientQueryOptions
                {
                    PersonAliasGuids = new[] { personAliasGuid },
                    Limit = 1
                } ).FirstOrDefault();

            if ( recipient != null )
            {
                return ActionOk( recipient );
            }
            else
            {
                return ActionNotFound();
            }
        }

        /// <summary>
        /// Gets the recipient data for multiple people.
        /// </summary>
        /// <param name="bag">The bag containing the information to retrieve the recipient data.</param>
        [BlockAction( "GetRecipients" )]
        public BlockActionResult GetRecipients( CommunicationEntryGetRecipientsRequestBag bag )
        {
            if ( !bag.Validate( "Recipient Information" ).IsNotNull( out var validationResult )
                 || !bag.PersonAliasGuids.Validate( "People" ).IsNotEmpty( out validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            var recipients = GetRecipientBags(
                RockContext,
                new RecipientQueryOptions
                {
                    PersonAliasGuids = bag.PersonAliasGuids
                } );

            return ActionOk( recipients );
        }

        /// <summary>
        /// Gets template data.
        /// </summary>
        /// <param name="templateGuid">The template unique identifier.</param>
        [BlockAction( "GetTemplate" )]
        public BlockActionResult GetTemplate( Guid templateGuid )
        {
            if ( !templateGuid.Validate( "Template" ).IsNotEmpty( out var validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            // Only allow templates the template picker would offer.
            var template = GetAuthorizedTemplate( RockContext, templateGuid );

            if ( template == null )
            {
                return ActionNotFound();
            }

            // Copy the template to the bag.
            var bag = new CommunicationEntryCommunicationBag();
            CopyTemplateToCommunicationBag( RockContext, template, bag );

            return ActionOk( bag );
        }

        /// <summary>
        /// Gets the resolved members of a communication list for preview.
        /// </summary>
        /// <param name="communicationListGroupGuid">The communication list group unique identifier.</param>
        [BlockAction( "GetCommunicationListRecipients" )]
        public BlockActionResult GetCommunicationListRecipients( Guid communicationListGroupGuid )
        {
            if ( !communicationListGroupGuid.Validate( "Communication List" ).IsNotEmpty( out var validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            // Apply the same check that init uses to decide if the block is
            // shown, and only list members of a list the block offered.
            // Otherwise any group's members could be listed by Guid.
            var currentPerson = GetCurrentPerson();
            var communication = LoadCommunication( RockContext );

            if ( currentPerson == null || !GetAuthorization( currentPerson, communication ).CanViewBlock )
            {
                return ActionForbidden( "You are not authorized to view this communication." );
            }

            if ( !IsCommunicationListAllowed( RockContext, communicationListGroupGuid, communication, currentPerson ) )
            {
                return ActionBadRequest( "Invalid communication list." );
            }

            var listGroupId = new GroupService( RockContext ).GetId( communicationListGroupGuid );

            if ( !listGroupId.HasValue )
            {
                return ActionOk( new List<CommunicationEntryRecipientBag>() );
            }

            var recipients = GetRecipientBags(
                RockContext,
                new RecipientQueryOptions
                {
                    CommunicationListRecipientQueryOptions = new CommunicationListRecipientQueryOptions
                    {
                        CommunicationListGroupId = listGroupId.Value,
                            SegmentDataViewIds = new List<int>()
                    }
                } );

            return ActionOk( recipients );
        }

        /// <summary>
        /// Saves the communication.
        /// </summary>
        [BlockAction( "Save" )]
        public BlockActionResult Save( CommunicationEntrySaveRequestBag bag )
        {
            if ( !IsValid( bag, out var validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var errorResult = ValidateCommunicationRequest( rockContext, bag );

                if ( errorResult != null )
                {
                    return errorResult;
                }

                var communication = UpdateCommunication( rockContext, bag );

                if ( communication == null )
                {
                    // This should not happen, but adding just in case.
                    return ActionBadRequest( "An error occurred while saving. Please try again." );
                }
                else
                {
                    var mediumDataService = GetMediumDataService( bag.MediumEntityTypeGuid );
                    if ( mediumDataService != null )
                    {
                        mediumDataService.OnCommunicationSave( rockContext, bag );
                    }

                    communication.Status = CommunicationStatus.Draft;
                    rockContext.SaveChanges();

                    /*
                        6/18/26 - JMH

                        Materialize the communication list's current members as recipient rows when saving
                        a draft, so the saved communication appears in recipient-based UI such as the
                        Communication List grid (which is built from CommunicationRecipient rows). The
                        ListGroupId remains set, so membership still re-resolves at send time.

                        Reason: A list-based draft otherwise has zero recipient rows and is never listed.
                    */
                    if ( communication.ListGroupId.HasValue )
                    {
                        communication.RefreshCommunicationRecipientList( rockContext );
                    }

                    var responseBag = new CommunicationEntrySendResponseBag
                    {
                        CommunicationGuid = communication.Guid,
                        CommunicationStatus = communication.Status,
                        CommunicationId = communication.Id,
                        CommunicationIdKey = communication.IdKey,
                        HasDetailBlockOnCurrentPage = this.PageCache.Blocks.Any( a => a.BlockType.Guid == Rock.SystemGuid.BlockType.COMMUNICATION_DETAIL.AsGuid() ),
                        Message = "The communication has been saved",
                        RedirectToViewMode = false,
                    };

                    return ActionOk( responseBag );
                }
            }
        }

        /// <summary>
        /// Tests the communication by sending it to the currently logged in person.
        /// </summary>
        [BlockAction( "Test" )]
        public BlockActionResult Test( CommunicationEntryTestRequestBag bag )
        {
            if ( !IsValid( bag, out var validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            var currentPerson = GetCurrentPerson();
            var primaryAliasId = currentPerson?.PrimaryAliasId;

            if ( !primaryAliasId.HasValue )
            {
                return ActionBadRequest( "You must be authenticated to send a test communication." );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var errorResult = ValidateCommunicationRequest( rockContext, bag );

                if ( errorResult != null )
                {
                    return errorResult;
                }
            }

            // Get existing or new communication record.
            // Use a separate context so that changes in UpdateCommunication() are not persisted.
            var communication = UpdateCommunication( RockApp.Current.CreateRockContext(), bag );

            if ( communication == null )
            {
                return ActionBadRequest( "Unable to send test communication." );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var testCommunication = communication.CloneWithoutIdentity();
                testCommunication.CreatedByPersonAliasId = primaryAliasId;
                testCommunication.CreatedByPersonAlias = new PersonAliasService( rockContext )
                    .Queryable()
                    .Where( a => a.Id == primaryAliasId.Value )
                    .Include( a => a.Person )
                    .FirstOrDefault();
                testCommunication.EnabledLavaCommands = this.EnabledLavaCommands;
                testCommunication.FutureSendDateTime = null;
                testCommunication.Status = CommunicationStatus.Approved;
                testCommunication.ReviewedDateTime = RockDateTime.Now;
                testCommunication.ReviewerPersonAliasId = primaryAliasId;
                testCommunication.Subject = string.Format( "[Test] {0}", testCommunication.Subject );

                // A test is delivered only to the current person.
                testCommunication.CCEmails = null;
                testCommunication.BCCEmails = null;

                foreach ( var attachment in communication.Attachments )
                {
                    var cloneAttachment = attachment.Clone( false );
                    cloneAttachment.Id = 0;
                    cloneAttachment.Guid = Guid.NewGuid();
                    cloneAttachment.ForeignGuid = null;
                    cloneAttachment.ForeignId = null;
                    cloneAttachment.ForeignKey = null;

                    testCommunication.Attachments.Add( cloneAttachment );
                }

                var testRecipient = new CommunicationRecipient();

                // List recipients are owned by the sync proc and are not held in the navigation
                // collection, so only sample merge values from manually managed recipients. This
                // avoids loading a potentially large list just to seed the test.
                if ( !communication.ListGroupId.HasValue && communication.Recipients.Any() )
                {
                    testRecipient.AdditionalMergeValuesJson = communication.Recipients.First().AdditionalMergeValuesJson;
                }

                // A test is delivered to the current person rather than the list, so detach the list
                // to bypass the transport's list-membership check.
                testCommunication.ListGroup = null;
                testCommunication.ListGroupId = null;

                testRecipient.Status = CommunicationRecipientStatus.Pending;
                testRecipient.PersonAliasId = primaryAliasId.Value;
                testRecipient.MediumEntityTypeId = EntityTypeCache.GetId( bag.MediumEntityTypeGuid );
                testCommunication.Recipients.Add( testRecipient );

                var communicationService = new CommunicationService( rockContext );
                communicationService.Add( testCommunication );
                rockContext.SaveChanges();

                /*
                    10/15/2026 - MSE

                    A test is only sent to the current person, so only that person's
                    sign-in token belongs in it. Without this scope, Lava in the test
                    (or a Lava-off bypass) could mint a working token for any other
                    person. This matches the Communication Entry Wizard test send.

                    Reason: Prevent person token minting in test sends (RCVE-2026-2gmq).
                */
                using ( PersonTokenScope.RestrictTo( currentPerson ) )
                {
                    foreach ( var medium in testCommunication.GetMediums() )
                    {
                        medium.Send( testCommunication );
                    }
                }

                testRecipient = new CommunicationRecipientService( rockContext )
                    .Queryable().AsNoTracking()
                    .Where( r => r.CommunicationId == testCommunication.Id )
                    .FirstOrDefault();

                var response = new CommunicationEntryTestResponseBag();
                if ( testRecipient != null && testRecipient.Status == CommunicationRecipientStatus.Failed && testRecipient.PersonAlias != null && testRecipient.PersonAlias.Person != null )
                {
                    response.MessageType = "danger";
                    response.MessageHtml = $"Test communication to <strong>{testRecipient.PersonAlias.Person.FullName}</strong> failed: {testRecipient.StatusNote}.";
                }
                else
                {
                    response.MessageType = "success";
                    response.MessageHtml = "Test communication has been sent.";
                }

                /*
                    12/11/26 - ZK

                    The test communication used to be deleted here for every medium
                    except push notifications. Deleting a Communication cascades to
                    CommunicationRecipient, and on databases with a very large
                    CommunicationRecipient table SQL Server can choose a plan that
                    scans the whole table. That made Send Test wait 5 to 30 seconds,
                    and when the delete timed out the user saw an error even though the
                    test had been sent, and the test communication was left behind as
                    Approved. Now we always switch it to Transient, as was already done
                    for push notifications (so a "Show Details" push can still be viewed
                    on the device). Transient communications are hidden from the
                    communication list and the Rock Cleanup job deletes them.

                    Reason: Send Test should not wait on, or depend on, a slow delete.
                */
                testCommunication.Status = CommunicationStatus.Transient;

                rockContext.SaveChanges();

                return ActionOk( response );
            }
        }

        /// <summary>
        /// Sends the communication.
        /// </summary>
        [BlockAction( "Send" )]
        public BlockActionResult Send( CommunicationEntrySendRequestBag bag )
        {
            if ( !IsValid( bag, out var validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var errorResult = ValidateCommunicationRequest( rockContext, bag );

                if ( errorResult != null )
                {
                    return errorResult;
                }

                var communication = UpdateCommunication( rockContext, bag );

                if ( communication == null )
                {
                    // This should not be able to happen but adding just in case.
                    return ActionBadRequest( "Communication failed to save. Please try again." );
                }

                var mediumBehavior = GetMediumDataService( bag.MediumEntityTypeGuid );
                if ( mediumBehavior != null )
                {
                    mediumBehavior.OnCommunicationSave( rockContext, bag );
                }

                var currentPerson = GetCurrentPerson();
                var authorization = GetAuthorization( currentPerson, communication );
                if ( communication.Status == CommunicationStatus.PendingApproval && this.EditPageParameter && authorization.IsBlockApproveActionAuthorized )
                {
                    rockContext.SaveChanges();

                    return ActionOk( new CommunicationEntrySendResponseBag
                    {
                        RedirectToViewMode = true,
                    } );
                }

                var responseMessage = string.Empty;

                // Save the communication as a draft prior to checking recipients.
                communication.Status = CommunicationStatus.Draft;
                rockContext.SaveChanges();

                // Materialize list members up front so the count is accurate and the communication is
                // listed before it sends. ListGroupId stays set, so membership re-resolves at send.
                if ( communication.ListGroupId.HasValue )
                {
                    communication.RefreshCommunicationRecipientList( rockContext );
                }

                // Count via query, not the navigation collection, to avoid loading large lists.
                var recipientCount = new CommunicationRecipientService( rockContext )
                    .Queryable()
                    .AsNoTracking()
                    .Count( r => r.CommunicationId == communication.Id );

                // CC and BCC addresses receive the email too, so they count toward
                // the approval limit and the bulk email threshold.
                if ( communication.CommunicationType == CommunicationType.Email )
                {
                    recipientCount += CountEmailAddresses( communication.CCEmails ) + CountEmailAddresses( communication.BCCEmails );

                    if ( !communication.IsBulkCommunication
                         && GetMediumComponent( bag.MediumEntityTypeGuid ).Medium is Rock.Communication.Medium.Email emailMedium
                         && emailMedium.IsBulkEmailThresholdExceeded( recipientCount ) )
                    {
                        communication.IsBulkCommunication = true;
                    }
                }

                if ( recipientCount > this.MaximumRecipients && !authorization.IsBlockApproveActionAuthorized )
                {
                    // Change the status to pending approval as the current person is not authorized to approve the communication.
                    communication.Status = CommunicationStatus.PendingApproval;
                    responseMessage = "Communication has been submitted for approval.";
                }
                else
                {
                    // Approval is not required or the current person can approve.
                    communication.Status = CommunicationStatus.Approved;
                    communication.ReviewedDateTime = RockDateTime.Now;
                    communication.ReviewerPersonAliasId = currentPerson.PrimaryAliasId;

                    if ( communication.FutureSendDateTime.HasValue
                            && communication.FutureSendDateTime > RockDateTime.Now )
                    {
                        responseMessage = $"Communication will be sent {communication.FutureSendDateTime.Value.ToRelativeDateString( 0 )}.";
                    }
                    else
                    {
                        responseMessage = "Communication has been queued for sending.";
                    }
                }

                rockContext.SaveChanges();

                // Send approval email if needed (now that we have a communication id).
                if ( communication.Status == CommunicationStatus.PendingApproval )
                {
                    var approvalTransactionMsg = new ProcessSendCommunicationApprovalEmail.Message
                    {
                        CommunicationId = communication.Id
                    };
                    approvalTransactionMsg.Send();
                }

                if ( communication.Status == CommunicationStatus.Approved
                     && ( !communication.FutureSendDateTime.HasValue || communication.FutureSendDateTime.Value <= RockDateTime.Now ) )
                {
                    if ( this.IsSendWhenApprovedEnabled )
                    {
                        var transactionMsg = new ProcessSendCommunication.Message
                        {
                            CommunicationId = communication.Id
                        };
                        transactionMsg.Send();
                    }
                }

                return ActionOk( new CommunicationEntrySendResponseBag
                {
                    CommunicationStatus = communication.Status,
                    Message = responseMessage,
                    RedirectToViewMode = false,
                    CommunicationId = communication.Id,
                    CommunicationIdKey = communication.IdKey,
                    CommunicationGuid = communication.Guid,
                    HasDetailBlockOnCurrentPage = this.PageCache.Blocks.Any( a => a.BlockType.Guid == Rock.SystemGuid.BlockType.COMMUNICATION_DETAIL.AsGuid() ),
                } );
            }
        }

        /// <summary>
        /// Saves a metrics reminder communication.
        /// </summary>
        /// <param name="bag"></param>
        /// <returns></returns>
        [BlockAction( "SaveMetricsReminder" )]
        public BlockActionResult SaveMetricsReminder( CommunicationEntrySaveMetricsReminderRequestBag bag )
        {
            if ( !IsValid( bag, out var validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var communicationService = new CommunicationService( rockContext );
                var communication = communicationService.Get( bag.CommunicationGuid );

                if ( communication == null )
                {
                    return ActionNotFound();
                }

                if ( !communication.IsAuthorized( Authorization.EDIT, GetCurrentPerson() ) )
                {
                    return ActionUnauthorized();
                }

                communication.EmailMetricsReminderOffsetDays = bag.DaysUntilReminder;

                rockContext.SaveChanges();

                return ActionOk();
            }
        }

        /// <summary>
        /// Cancels a metrics reminder communication.
        /// </summary>
        /// <param name="communicationGuid"></param>
        /// <returns></returns>
        [BlockAction( "CancelMetricsReminder" )]
        public BlockActionResult CancelMetricsReminder( Guid communicationGuid )
        {
            if ( !IsValid( communicationGuid, out var validationResult ) )
            {
                return ActionBadRequest( validationResult.ErrorMessage );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var communicationService = new CommunicationService( rockContext );
                var communication = communicationService.Get( communicationGuid );

                if ( communication == null )
                {
                    return ActionNotFound();
                }

                if ( !communication.IsAuthorized( Authorization.EDIT, GetCurrentPerson() ) )
                {
                    return ActionUnauthorized();
                }

                communication.EmailMetricsReminderOffsetDays = null;

                rockContext.SaveChanges();

                return ActionOk();
            }
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Loads an existing communication based on the page parameter.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <returns>The loaded <see cref="Model.Communication"/> object or <see langword="null"/> if the communication doesn't exist or a new one is being created.</returns>
        private Model.Communication LoadCommunication( RockContext rockContext )
        {
            // Check page parameter for existing communication.
            Model.Communication communication = null;
            var communicationKey = this.CommunicationIdPageParameter;

            if ( communicationKey.IsNotNullOrWhiteSpace() )
            {
                communication = new CommunicationService( rockContext ).Get( communicationKey, !this.PageCache.Layout.Site.DisablePredictableIds );
                communication?.GetAttachments( communication.CommunicationType );
            }

            return communication;
        }

        /// <summary>
        /// Validates that the current person is allowed to save, test or send
        /// the communication described by the request. This re-applies the
        /// checks used when the block is initialized.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="bag">The bag that contains the communication details.</param>
        /// <returns>A <see cref="BlockActionResult"/> describing the error or <see langword="null"/> if the request is allowed.</returns>
        private BlockActionResult ValidateCommunicationRequest( RockContext rockContext, CommunicationEntryCommunicationBag bag )
        {
            var currentPerson = GetCurrentPerson();

            if ( currentPerson == null )
            {
                return ActionUnauthorized();
            }

            // Apply the same check that init uses to decide if the block is shown.
            var communication = LoadCommunication( rockContext );

            if ( !GetAuthorization( currentPerson, communication ).CanViewBlock )
            {
                return ActionForbidden( "You are not authorized to edit this communication." );
            }

            if ( bag.SmsFromSystemPhoneNumberGuid.HasValue && !IsSmsFromNumberAllowed( rockContext, bag, communication, currentPerson ) )
            {
                return ActionBadRequest( "Invalid From Phone." );
            }

            var isUsingCommunicationList = bag.CommunicationListGroupGuid.HasValue && !bag.CommunicationListGroupGuid.Value.IsEmpty();

            if ( isUsingCommunicationList && !IsCommunicationListAllowed( rockContext, bag.CommunicationListGroupGuid.Value, communication, currentPerson ) )
            {
                return ActionBadRequest( "Invalid communication list." );
            }

            /*
                11/13/2026 - JMH

                The block settings below decide what the page offers, so a request
                has to be held to them as well. Values the block loaded itself stay
                allowed (the medium and recipients already stored on the communication
                and the Person page parameter), or editing a saved draft would be refused.

                Reason: Apply the medium, additional recipient and Simple mode settings to every Save, Test and Send.
            */
            var storedMediumGuid = communication == null ? null : GetMediumEntityTypeGuid( communication.CommunicationType );

            if ( bag.MediumEntityTypeGuid != storedMediumGuid && !GetMediums( currentPerson ).Any( m => m.Value.AsGuid() == bag.MediumEntityTypeGuid ) )
            {
                return ActionBadRequest( "Invalid communication medium." );
            }

            if ( !this.AreAdditionalEmailRecipientsAllowed && bag.AdditionalEmailAddresses?.Any() == true )
            {
                var storedNamelessEmails = communication == null
                    ? new List<string>()
                    : GetRecipientBags( rockContext, new RecipientQueryOptions { CommunicationId = communication.Id, IsNamelessOnly = true } )
                        .Select( r => r.Email )
                        .ToList();

                if ( bag.AdditionalEmailAddresses.Any( a => !storedNamelessEmails.Contains( a, StringComparer.OrdinalIgnoreCase ) ) )
                {
                    return ActionBadRequest( "Additional email recipients are not allowed." );
                }
            }

            if ( this.Mode == Mode.Simple && bag.Recipients?.Any() == true )
            {
                var allowedAliasGuids = communication == null
                    ? new List<Guid>()
                    : GetRecipientBags( rockContext, new RecipientQueryOptions { CommunicationId = communication.Id } )
                        .Select( r => r.PersonAliasGuid )
                        .ToList();

                var pagePersonId = this.PersonId;

                if ( communication == null && this.IsPersonPageParameterEnabled && pagePersonId.HasValue )
                {
                    allowedAliasGuids.AddRange( new PersonAliasService( rockContext )
                        .GetPrimaryAliasQuery()
                        .Where( p => p.PersonId == pagePersonId.Value )
                        .Select( p => p.Guid )
                        .ToList() );
                }

                if ( bag.Recipients.Any( r => !allowedAliasGuids.Contains( r.PersonAliasGuid ) ) )
                {
                    return ActionBadRequest( "Recipients cannot be added in this mode." );
                }
            }

            return null;
        }

        /// <summary>
        /// Determines whether the communication list is one the block offers:
        /// the list already linked to the communication, or, when list
        /// selection is enabled, one of the lists in the selection dropdown.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="communicationListGroupGuid">The communication list group unique identifier sent by the client.</param>
        /// <param name="communication">The existing communication or <see langword="null"/> for a new communication.</param>
        /// <param name="currentPerson">The logged in person.</param>
        /// <returns><c>true</c> if the communication list is allowed; otherwise <c>false</c>.</returns>
        private bool IsCommunicationListAllowed( RockContext rockContext, Guid communicationListGroupGuid, Model.Communication communication, Person currentPerson )
        {
            // Init always shows the communication's current list, even when
            // list selection is turned off, so it stays allowed.
            if ( communication?.ListGroupId.HasValue == true && communication.ListGroup?.Guid == communicationListGroupGuid )
            {
                return true;
            }

            if ( !IsCommunicationListSelectionEnabled )
            {
                return false;
            }

            // Same filter used to build the communication list dropdown.
            var communicationListGroupGuidValue = communicationListGroupGuid.ToString();

            return GetCommunicationListGroupBags( rockContext, currentPerson )
                .Any( g => g.Value.Equals( communicationListGroupGuidValue, StringComparison.OrdinalIgnoreCase ) );
        }

        /// <summary>
        /// Counts the email addresses in a delimited address list.
        /// </summary>
        /// <param name="emails">The comma or semicolon delimited email addresses.</param>
        /// <returns>The number of addresses in the list.</returns>
        private static int CountEmailAddresses( string emails )
        {
            return emails.IsNullOrWhiteSpace()
                ? 0
                : emails.Replace( ';', ',' ).Split( ',' ).Count( e => e.IsNotNullOrWhiteSpace() );
        }

        /// <summary>
        /// Determines whether the SMS from number in the request is one offered
        /// by the SMS medium options, the number already stored on the
        /// communication, or the number of the selected template.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="bag">The bag that contains the communication details.</param>
        /// <param name="communication">The existing communication or <see langword="null"/> for a new communication.</param>
        /// <param name="currentPerson">The logged in person.</param>
        /// <returns><c>true</c> if the SMS from number is allowed; otherwise <c>false</c>.</returns>
        private bool IsSmsFromNumberAllowed( RockContext rockContext, CommunicationEntryCommunicationBag bag, Model.Communication communication, Person currentPerson )
        {
            var smsFromNumberGuid = bag.SmsFromSystemPhoneNumberGuid.Value;
            var allowedSmsFromNumberGuids = this.AllowedSmsNumbers;

            // Same filter used to build the SmsFromNumbers option list.
            var isOffered = SystemPhoneNumberCache
                .All( includeInactive: false )
                .Any( spn => spn.Guid == smsFromNumberGuid
                    && spn.IsAuthorized( Authorization.VIEW, currentPerson )
                    && allowedSmsFromNumberGuids.ContainsOrEmpty( spn.Guid ) );

            if ( isOffered )
            {
                return true;
            }

            if ( communication?.SmsFromSystemPhoneNumberId.HasValue == true
                 && SystemPhoneNumberCache.GetGuid( communication.SmsFromSystemPhoneNumberId.Value ) == smsFromNumberGuid )
            {
                return true;
            }

            var template = GetAuthorizedTemplate( rockContext, bag.CommunicationTemplateGuid );

            if ( template?.SmsFromSystemPhoneNumberId.HasValue == true
                 && SystemPhoneNumberCache.GetGuid( template.SmsFromSystemPhoneNumberId.Value ) == smsFromNumberGuid )
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Gets the communication template if it passes the same active and
        /// VIEW filter used by the template picker.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="templateGuid">The template unique identifier.</param>
        /// <returns>The <see cref="CommunicationTemplate"/> or <see langword="null"/> if not found or not allowed.</returns>
        private CommunicationTemplate GetAuthorizedTemplate( RockContext rockContext, Guid? templateGuid )
        {
            if ( !templateGuid.HasValue || templateGuid.Value.IsEmpty() )
            {
                return null;
            }

            var template = new CommunicationTemplateService( rockContext ).Get( templateGuid.Value );

            if ( template == null || !template.IsActive || !template.IsAuthorized( Authorization.VIEW, GetCurrentPerson() ) )
            {
                return null;
            }

            return template;
        }

        /// <summary>
        /// The Mediums that should be available to user to send through (If none are selected, all active mediums will be available).
        /// </summary>
        private List<ListItemBag> GetMediums( Person currentPerson )
        {
            var displayedMediumGuids = this.DisplayedMediumGuids;
            var mediums = new List<(string ComponentName, MediumComponent Medium)>();
            foreach ( var item in MediumContainer.Instance.Components.Values )
            {
                var mediumComponent = item.Value;
                if ( ( !displayedMediumGuids.Any() || displayedMediumGuids.Contains( mediumComponent.EntityType.Guid ) )
                        && mediumComponent.IsActive
                        && mediumComponent.IsAuthorized( Authorization.VIEW, currentPerson ) )
                {
                    mediums.Add( (item.Metadata.ComponentName, mediumComponent) );
                }
            }

            return mediums
                .OrderBy( medium =>
                    medium.Medium.CommunicationType == CommunicationType.Email ? 1 :
                    medium.Medium.CommunicationType == CommunicationType.SMS ? 2 :
                    medium.Medium.CommunicationType == CommunicationType.PushNotification ? 3 : 4
                )
                .Select( medium => new ListItemBag
                {
                    Text = medium.ComponentName,
                    Value = medium.Medium.EntityType.Guid.ToString()
                } )
                .ToList();
        }

        /// <summary>
        /// Gets the authorization for the current person and communication.
        /// </summary>
        /// <param name="currentPerson">The logged in person.</param>
        /// <param name="communication">The communication to authorize. <see langword="null"/> is allowed here and represents a brand new communication.</param>
        /// <returns></returns>
        private CommunicationEntryAuthorizationBag GetAuthorization( Person currentPerson, Model.Communication communication )
        {
            if ( communication == null )
            {
                // If this is a new communication, create a communication object temporarily so we can do the auth and edit logic.
                communication = new Rock.Model.Communication
                {
                    CreatedByPersonAlias = currentPerson.PrimaryAlias,
                    CreatedByPersonAliasId = currentPerson.PrimaryAliasId,
                    SenderPersonAlias = currentPerson.PrimaryAlias,
                    SenderPersonAliasId = currentPerson.PrimaryAliasId,
                    Status = CommunicationStatus.Transient,
                };
            }

            var isBlockApproveActionAuthorized = this.BlockCache.IsAuthorized( Authorization.APPROVE, currentPerson );
            var isBlockEditActionAuthorized = this.BlockCache.IsAuthorized( Authorization.EDIT, currentPerson );
            var isCommunicationEditActionAuthorized = communication.IsAuthorized( Authorization.EDIT, currentPerson );
            var isCommunicationCreator = communication.CreatedByPersonAlias != null && communication.CreatedByPersonAlias.PersonId == currentPerson.Id;
            var isEditableStatus =
                communication.Status == CommunicationStatus.Transient
                || communication.Status == CommunicationStatus.Draft
                || communication.Status == CommunicationStatus.Denied;

            return new CommunicationEntryAuthorizationBag
            {
                IsBlockApproveActionAuthorized = isBlockApproveActionAuthorized,
                IsBlockEditActionAuthorized = isBlockEditActionAuthorized,
                IsCommunicationEditActionAuthorized = isCommunicationEditActionAuthorized,
                CanViewBlock = ( communication.Status == CommunicationStatus.PendingApproval && this.EditPageParameter && isBlockApproveActionAuthorized )
                    || ( isEditableStatus && ( isCommunicationEditActionAuthorized || isCommunicationCreator ) ),
            };
        }

        /// <summary>
        /// Gets a medium component for a medium unique identifier.
        /// </summary>
        /// <param name="mediumGuid">The medium unique identifier.</param>
        private (string ComponentName, MediumComponent Medium) GetMediumComponent( Guid mediumGuid )
        {
            var mediumData = MediumContainer.Instance
                .Components
                .Where( kvp => kvp.Value.Value.TypeGuid == mediumGuid )
                .Select( kvp => (kvp.Value.Metadata.ComponentName, kvp.Value.Value) )
                .FirstOrDefault();

            if ( mediumData == default )
            {
                return (null, null);
            }

            return mediumData;
        }

        /// <summary>
        /// Gets the medium options for a medium unique identifier and sender.
        /// </summary>
        /// <param name="mediumGuid">The medium unique identifier.</param>
        /// <param name="sender">The person sending the communication.</param>
        private CommunicationEntryMediumOptionsBaseBag GetMediumOptions( Guid mediumGuid, Person sender )
        {
            if ( mediumGuid.IsEmpty() )
            {
                // No medium is selected so nothing to set.
                return CommunicationEntryMediumOptionsBaseBag.Unknown;
            }

            var ( _, medium ) = GetMediumComponent( mediumGuid );

            if ( medium == null )
            {
                return CommunicationEntryMediumOptionsBaseBag.Unknown;
            }

            if ( medium is Rock.Communication.Medium.Email emailMedium )
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var communication = LoadCommunication( rockContext );
                    return new CommunicationEntryEmailMediumOptionsBag
                    {
                        AdditionalMergeFields = communication?.AdditionalMergeFields,
                        BinaryFileTypeGuid = this.AttachmentBinaryFileTypeGuid,
                        BulkEmailThreshold = emailMedium.GetBulkEmailThreshold(),
                        EncryptedDocumentFolderRoot = Encryption.EncryptRootFolder( this.DocumentRootFolder ),
                        EncryptedImageFolderRoot = Encryption.EncryptRootFolder( this.ImageFolderRoot ),
                        FromName = sender?.FullName,
                        FromAddress = sender?.Email,
                        HasActiveTransport = emailMedium.Transport?.IsActive ?? false,
                        IsAttachmentUploaderShown = this.IsAttachmentUploaderShown,
                        IsUserSpecificRoot = this.IsUserSpecificRoot,
                        MediumEntityTypeId = medium.EntityType.Id,
                        Templates = GetCommunicationTemplates( emailMedium, rockContext ).ToListItemBagList(),
                        MediumEntityTypeGuid = mediumGuid,
                    };
                }
            }
            else if ( medium is Rock.Communication.Medium.Sms smsMedium )
            {
                var currentPerson = GetCurrentPerson();
                var currentPersonAliasIds = currentPerson?.Aliases?.Select( a => a.Id ).ToList() ?? new List<int>();
                var allowedSmsFromNumberGuids = this.AllowedSmsNumbers;
                return new CommunicationEntrySmsMediumOptionsBag
                {
                    BinaryFileTypeGuid = this.AttachmentBinaryFileTypeGuid,
                    CharacterLimit = smsMedium.GetAttributeValue( SmsMediumAttributeKey.CharacterLimit ).AsIntegerOrNull() ?? 160,
                    HasActiveTransport = smsMedium.Transport?.IsActive ?? false,
                    MediumEntityTypeId = medium.EntityType.Id,
                    MediumEntityTypeGuid = mediumGuid,
                    SmsFromNumbers = SystemPhoneNumberCache
                        .All( includeInactive: false )
                        .Where( spn => spn.IsAuthorized( Authorization.VIEW, currentPerson ) && allowedSmsFromNumberGuids.ContainsOrEmpty( spn.Guid ) )
                        .OrderByDescending( spn => spn.AssignedToPersonAliasId.HasValue && currentPersonAliasIds.Contains( spn.AssignedToPersonAliasId.Value ) )
                        .ThenBy( spn => spn.Order )
                        .ThenBy( spn => spn.Name )
                        .ThenBy( spn => spn.Id )
                        .ToListItemBagList(),
                };
            }
            else if ( medium is Rock.Communication.Medium.PushNotification pushMedium )
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var mobileApplications = new SiteService( rockContext )
                        .Queryable()
                        .Where( s => s.SiteType == SiteType.Mobile )
                        .Select( s => new ListItemBag
                        {
                            Text = s.Name,
                            Value = s.Guid.ToString(),
                        } )
                        .ToList();

                    return new CommunicationEntryPushMediumOptionsBag
                    {
                        CharacterLimit = 1024,
                        HasActiveTransport = pushMedium.Transport?.IsActive ?? false,
                        MediumEntityTypeId = medium.EntityType.Id,
                        MediumEntityTypeGuid = mediumGuid,
                        Applications = mobileApplications,
                        IsUsingRockMobilePushTransport = pushMedium.Transport is IRockMobilePush
                    };
                }
            }

            return CommunicationEntryMediumOptionsBaseBag.Unknown;
        }

        /// <summary>
        /// Get the medium-specific data service.
        /// </summary>
        /// <param name="mediumEntityTypeGuid">The medium type unique identifier.</param>
        private IMediumDataService GetMediumDataService( Guid mediumEntityTypeGuid )
        {
            var ( _, medium ) = GetMediumComponent( mediumEntityTypeGuid );

            if ( medium == null )
            {
                return new NoOpMediumDataService();
            }

            if ( medium is Rock.Communication.Medium.Email )
            {
                return new EmailMediumDataService();
            }
            else if ( medium is Rock.Communication.Medium.Sms )
            {
                return new SmsMediumDataService();
            }

            // Return no-op behavior by default.
            return new NoOpMediumDataService();
        }

        /// <summary>
        /// Get recipients as bags.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="options">The recipient query options.</param>
        private List<CommunicationEntryRecipientBag> GetRecipientBags( RockContext rockContext, RecipientQueryOptions options )
        {
            var query = GetRecipientQuery( rockContext, options );
            return ConvertToBags( query );
        }

        /// <summary>
        /// Gets a recipient query for the specified query options.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="options">The recipient query options.</param>
        private IQueryable<CommunicationEntryRecipientDto> GetRecipientQuery( RockContext rockContext, RecipientQueryOptions options )
        {
            var mobilePhoneDefinedValueId = DefinedValueCache.GetId( SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE.AsGuid() );
            var personalDeviceQuery = new PersonalDeviceService( rockContext ).Queryable().AsNoTracking();

            IQueryable<PersonAlias> personAliasQuery;
            if ( options?.CommunicationId.HasValue == true )
            {
                // Get the person aliases from existing communication recipients.
                personAliasQuery = new CommunicationRecipientService( rockContext ).Queryable().AsNoTracking()
                   .Where( communicationRecipient => communicationRecipient.CommunicationId == options.CommunicationId.Value )
                   .Select( communicationRecipient => communicationRecipient.PersonAlias )
                   .AsNoTracking();
            }
            else if ( options?.CommunicationListRecipientQueryOptions?.CommunicationListGroupId.HasValue == true )
            {
                // Get the person aliases by communication list.
                var communicationListRecipientQueryOptions = options.CommunicationListRecipientQueryOptions;
                personAliasQuery = Model.Communication.GetCommunicationListMembers(
                    rockContext,
                    communicationListRecipientQueryOptions.CommunicationListGroupId,
                    communicationListRecipientQueryOptions.SegmentCriteria,
                    communicationListRecipientQueryOptions.SegmentDataViewIds
                ).Select( gm => gm.Person.Aliases.FirstOrDefault( a => a.AliasPersonId == a.PersonId ) ).AsNoTracking();
            }
            else
            {
                // Get the primary person aliases directly from the person alias table.
                personAliasQuery = new PersonAliasService( rockContext ).GetPrimaryAliasQuery().AsNoTracking();
            }

            // Filter person aliases by Guid.
            if ( options?.PersonAliasGuids?.Any() == true )
            {
                personAliasQuery = personAliasQuery.Where( personAlias => options.PersonAliasGuids.Contains( personAlias.Guid ) );
            }

            // Filter person aliases by Id.
            if ( options?.PersonAliasIds?.Any() == true )
            {
                personAliasQuery = personAliasQuery.Where( personAlias => options.PersonAliasIds.Contains( personAlias.Id ) );
            }

            // Limit the number of results.
            if ( options?.Limit.HasValue == true )
            {
                personAliasQuery = personAliasQuery.Take( options.Limit.Value );
            }

            // Only include nameless people.
            if ( options?.IsNamelessOnly == true )
            {
                var recordTypeValueIdNameless = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_NAMELESS.AsGuid() ).Id;
                personAliasQuery = personAliasQuery.Where( p => p.Person.RecordTypeValueId == recordTypeValueIdNameless );
            }

            return personAliasQuery
                .Select( personAlias => new
                {
                    personAlias.Id,
                    personAlias.Guid,
                    personAlias.Person,
                    MobilePhone = personAlias.Person.PhoneNumbers.FirstOrDefault( phoneNumber => phoneNumber.NumberTypeValueId.HasValue && phoneNumber.NumberTypeValueId.Value == mobilePhoneDefinedValueId ),
                } )
                .Select( personAlias => new CommunicationEntryRecipientDto
                {
                    MobilePhone = personAlias.MobilePhone,
                    Person = personAlias.Person,
                    Recipient = new CommunicationEntryRecipientBag
                    {
                        Email = personAlias.Person.Email,
                        EmailPreference = personAlias.Person.EmailPreference.ToString(),
                        IsEmailActive = personAlias.Person.IsEmailActive,
                        IsPushAllowed = personalDeviceQuery.Any( personalDevice =>
                            personalDevice.PersonAliasId.HasValue
                            && personalDevice.NotificationsEnabled
                            && personalDevice.PersonAliasId == personAlias.Id
                        ),
                        IsDeceased = personAlias.Person.IsDeceased,
                        PersonAliasGuid = personAlias.Guid,
                        SmsNumber = personAlias.MobilePhone.NumberFormatted,
                        // Set name using the full Person entity.
                        // Name = person.FullName,
                    },
                } );
        }

        /// <summary>
        /// Converts recipients to bags.
        /// </summary>
        /// <param name="recipients">The recipients to convert.</param>
        private List<CommunicationEntryRecipientBag> ConvertToBags( IEnumerable<CommunicationEntryRecipientDto> recipients )
        {
            CommunicationEntryRecipientBag ConvertToBag( CommunicationEntryRecipientDto data )
            {
                var recipient = data.Recipient;
                var person = data.Person;
                var mobilePhone = data.MobilePhone;

                // Set name using the full Person entity.
                recipient.Name = person.FullName;
                recipient.PhotoUrl = Person.GetPersonPhotoUrl( person.Initials, person.PhotoId, person.Age, person.Gender, person.RecordTypeValueId, person.AgeClassification, 24 );
                recipient.IsEmailAllowed = person.CanReceiveEmail( isBulk: false );
                recipient.IsBulkEmailAllowed = person.CanReceiveEmail( isBulk: true );
                recipient.IsSmsAllowed = mobilePhone?.Number.IsNotNullOrWhiteSpace() == true && mobilePhone.IsMessagingEnabled;
                recipient.IsNameless = person.IsNameless();

                return recipient;
            }

            IEnumerable<CommunicationEntryRecipientBag> ConvertAll()
            {
                foreach ( var data in recipients )
                {
                    yield return ConvertToBag( data );
                }
            }

            return ConvertAll().ToList();
        }

        /// <summary>
        /// Gets the communication title.
        /// </summary>
        /// <param name="communication">The communication</param>
        private string GetTitle( Model.Communication communication )
        {
            if ( communication == null || communication.Id == 0 )
            {
                return "New Communication";
            }
            else
            {
                return communication.Name ?? communication.Subject ?? "New Communication";
            }
        }

        /// <summary>
        /// Gets initial communication data.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="communication">The communication.</param>
        /// <param name="currentPerson">The logged in person.</param>
        /// <param name="validMediumGuids">The valid medium unique identifiers.</param>
        private ( CommunicationEntryCommunicationBag Communication, CommunicationEntryMediumOptionsBaseBag MediumOptions ) GetInitialCommunicationData( RockContext rockContext, Model.Communication communication, Person currentPerson, IEnumerable<Guid> validMediumGuids )
        {
            if ( communication == null )
            {
                // A new communication is being created.
                communication = new Rock.Model.Communication
                {
                    EnabledLavaCommands = this.EnabledLavaCommands,
                    FromEmail = currentPerson.Email,
                    FromName = currentPerson.FullName,
                    Id = 0,
                    SenderPersonAliasId = currentPerson.PrimaryAliasId,
                    Status = CommunicationStatus.Transient,
                };
            }

            // Copy the communication data from the new/existing communication.
            var communicationBag = new CommunicationEntryCommunicationBag();
            CopyCommunicationToCommunicationBag( rockContext, communication, communicationBag );

            SetInitialCommunicationRecipientValues( rockContext, communication, communicationBag );
            SetInitialCommunicationListValues( rockContext, communication, communicationBag );
            SetInitialCommunicationMediumValues( rockContext, communication, communicationBag, validMediumGuids );

            var selectedMediumOptions = GetMediumOptions( communicationBag.MediumEntityTypeGuid, currentPerson );

            SetInitialCommunicationTemplateValues( rockContext, communication, communicationBag, selectedMediumOptions );
            SetInitialCommunicationBulkValues( communication, communicationBag );

            return (communicationBag, selectedMediumOptions);
        }

        /// <summary>
        /// Sets the initial bulk values in the communication bag.
        /// </summary>
        /// <param name="communication">The communication entity.</param>
        /// <param name="communicationBag">The bag containing communication information used to initialize this block.</param>
        private void SetInitialCommunicationBulkValues( Model.Communication communication, CommunicationEntryCommunicationBag communicationBag )
        {
            var isNewCommunication = communication.Id == 0;

            // If started from a grid and not edited yet, treat it as new so 'Default As Bulk' block setting will apply.
            var isNewCommunicationFromGrid = communication.Status == CommunicationStatus.Transient
                && communication.CreatedDateTime.HasValue
                && communication.ModifiedDateTime.HasValue
                && communication.CreatedDateTime.Value == communication.ModifiedDateTime.Value;

            if ( isNewCommunication || isNewCommunicationFromGrid )
            {
                communicationBag.IsBulkCommunication = this.DefaultAsBulk;
            }
            else
            {
                communicationBag.IsBulkCommunication = communication.IsBulkCommunication;
            }

            if ( isNewCommunication || isNewCommunicationFromGrid
                 && ( communicationBag.Recipients?.Count ?? 0 ) + ( communicationBag.AdditionalEmailAddresses?.Count ?? 0 ) == 1 )
            {
                communicationBag.IsBulkCommunication = false;
            }

            if ( this.Mode == Mode.Simple && this.IsSendSimpleAsBulkEnabled )
            {
                communicationBag.IsBulkCommunication = true;
            }
        }

        /// <summary>
        /// Sets the initial template values in the communication bag.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="communication">The communication entity.</param>
        /// <param name="communicationBag">The bag containing communication information used to initialize this block.</param>
        /// <param name="selectedMediumOptions">The selected medium options.</param>
        private void SetInitialCommunicationTemplateValues( RockContext rockContext, Model.Communication communication, CommunicationEntryCommunicationBag communicationBag, CommunicationEntryMediumOptionsBaseBag selectedMediumOptions )
        {
            var template = communication.CommunicationTemplate;

            if ( template == null && this.TemplateGuidPageParameter.HasValue )
            {
                // The communication doesn't have a template, so try using the template from the page parameter.
                template = new CommunicationTemplateService( rockContext ).Get( this.TemplateGuidPageParameter.Value );
            }

            if ( template == null && this.DefaultTemplateGuid.HasValue )
            {
                // The template is still null, so try using the default template from the block setting.
                template = new CommunicationTemplateService( rockContext ).Get( this.DefaultTemplateGuid.Value );
            }

            if ( template != null )
            {
                communicationBag.CommunicationTemplateGuid = template.Guid;

                if ( communication.Status == CommunicationStatus.Transient
                     && selectedMediumOptions.Templates?.Any( t => t.Value.AsGuid() == template.Guid ) == true )
                {
                    // Copy communication data from the template.
                    CopyTemplateToCommunicationBag( rockContext, template, communicationBag );
                }
            }
            else
            {
                communicationBag.CommunicationTemplateGuid = null;
            }
        }

        /// <summary>
        /// Sets the initial medium values in the communication bag.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="communication">The communication entity.</param>
        /// <param name="communicationBag">The bag containing communication information used to initialize this block.</param>
        /// <param name="validMediumGuids">The valid medium unique identifiers that can be used by this block.</param>
        private void SetInitialCommunicationMediumValues( RockContext rockContext, Model.Communication communication, CommunicationEntryCommunicationBag communicationBag, IEnumerable<Guid> validMediumGuids )
        {
            if ( communication.Id > 0 )
            {
                // Use the medium type on the existing communication.
                communicationBag.MediumEntityTypeGuid = GetMediumEntityTypeGuid( communication.CommunicationType ) ?? Guid.Empty;
            }
            else if ( MediumEntityTypeId.HasValue )
            {
                // Use the medium page parameter.
                var mediumGuid = EntityTypeCache.Get( MediumEntityTypeId.Value, rockContext )?.Guid;

                if ( mediumGuid.HasValue )
                {
                    communicationBag.MediumEntityTypeGuid = mediumGuid.Value;
                }
            }
            else
            {
                communicationBag.MediumEntityTypeGuid = Guid.Empty;
            }

            // Ensure the medium is one of the valid selections.
            if ( communicationBag.MediumEntityTypeGuid.IsEmpty() || !validMediumGuids.Contains( communicationBag.MediumEntityTypeGuid ) )
            {
                communicationBag.MediumEntityTypeGuid = validMediumGuids.FirstOrDefault();
            }
        }

        /// <summary>
        /// Sets the initial communication list values in the communication bag.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="communication">The communication entity.</param>
        /// <param name="communicationBag">The bag containing communication information used to initialize this block.</param>
        private void SetInitialCommunicationListValues( RockContext rockContext, Model.Communication communication, CommunicationEntryCommunicationBag communicationBag )
        {
            if ( communication.ListGroupId.HasValue )
            {
                var listGroup = communication.ListGroup;
                communicationBag.CommunicationListGroupGuid = listGroup.Guid;

                if ( listGroup.Attributes == null )
                {
                    listGroup.LoadAttributes();
                }

                var name = listGroup.GetAttributeValue( "PublicName" );

                if ( name.IsNullOrWhiteSpace() )
                {
                    name = listGroup.Name;
                }

                communicationBag.CommunicationListName = name;

                var segmentDataViewGuids = communication.Segments
                    .SplitDelimitedValues()
                    .AsGuidList();
                var segmentDataViewIds = new DataViewService( rockContext )
                    .GetByGuids( segmentDataViewGuids )
                    .Select( a => a.Id )
                    .ToList();

                communicationBag.CommunicationListRecipientCount = GetRecipientQuery( rockContext,
                    new RecipientQueryOptions
                    {
                        CommunicationListRecipientQueryOptions = new CommunicationListRecipientQueryOptions
                        {
                            CommunicationListGroupId = listGroup.Id,
                            SegmentCriteria = communication.SegmentCriteria,
                            SegmentDataViewIds = segmentDataViewIds
                        }
                    } )
                    .Count();
            }
            else
            {
                communicationBag.CommunicationListGroupGuid = null;
                communicationBag.CommunicationListName = null;
                communicationBag.CommunicationListRecipientCount = null;
            }
        }

        /// <summary>
        /// Gets the communication list groups the current person is authorized to view.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="currentPerson">The current person used for authorization checks.</param>
        /// <returns>The authorized communication list groups as list items, labeled by public name when set.</returns>
        private List<ListItemBag> GetCommunicationListGroupBags( RockContext rockContext, Person currentPerson )
        {
            var communicationListGroupTypeId = GroupTypeCache.Get( SystemGuid.GroupType.GROUPTYPE_COMMUNICATIONLIST.AsGuid() ).Id;
            var groupService = new GroupService( rockContext );

            var authorizedGroups = groupService
                .Queryable()
                .AsNoTracking()
                .Where( g => g.GroupTypeId == communicationListGroupTypeId && g.IsActive )
                .OrderBy( g => g.Order )
                .ThenBy( g => g.Name )
                .ToList()
                .Where( g => g.IsAuthorized( Authorization.VIEW, currentPerson ) )
                .ToList();

            return authorizedGroups.ToListItemBagList( group =>
            {
                var publicName = group.GetAttributeValue( "PublicName" );
                return publicName.IsNotNullOrWhiteSpace() ? publicName : group.Name;
            } );
        }

        /// <summary>
        /// Sets the initial recipient values in the communication bag.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="communication">The communication entity.</param>
        /// <param name="communicationBag">The bag containing communication information used to initialize this block.</param>
        private void SetInitialCommunicationRecipientValues( RockContext rockContext, Model.Communication communication, CommunicationEntryCommunicationBag communicationBag )
        {
            var recipientBags = new List<CommunicationEntryRecipientBag>();

            if ( communication.Id == 0 )
            {
                if ( this.IsPersonPageParameterEnabled )
                {
                    if ( PersonId.HasValue )
                    {
                        // Try to use the Person/PersonId page parameter to set the single recipient.
                        var personAlias = new PersonAliasService( rockContext )
                            .GetPrimaryAliasQuery()
                            .Where( p => p.PersonId == PersonId.Value )
                            .Select( p => new
                            {
                                p.Guid
                            } )
                            .FirstOrDefault();

                        if ( personAlias != null )
                        {
                            recipientBags = GetRecipientBags(
                                rockContext,
                                new RecipientQueryOptions
                                {
                                    PersonAliasGuids = new[] { personAlias.Guid },
                                    Limit = 1
                                } );
                        }
                    }
                }
            }
            else
            {
                // This is an existing communication so load the current recipients list.
                recipientBags = GetRecipientBags(
                    rockContext,
                    new RecipientQueryOptions
                    {
                        CommunicationId = communication.Id
                    } );
            }

            // Split up the known recipients and the "nameless" recipients.
            communicationBag.Recipients = recipientBags.Where( r => !r.IsNameless ).ToList();
            communicationBag.AdditionalEmailAddresses = recipientBags.Where( r => r.IsNameless ).Select( r => r.Email ).ToList();
        }

        /// <summary>
        /// Gets the medium entity type unique identifier for a communication type.
        /// </summary>
        /// <param name="communicationType">The communication type.</param>
        private Guid? GetMediumEntityTypeGuid( CommunicationType communicationType )
        {
            switch ( communicationType )
            {
                case CommunicationType.Email:
                    return SystemGuid.EntityType.COMMUNICATION_MEDIUM_EMAIL.AsGuid();
                case CommunicationType.SMS:
                    return SystemGuid.EntityType.COMMUNICATION_MEDIUM_SMS.AsGuid();
                case CommunicationType.PushNotification:
                    return SystemGuid.EntityType.COMMUNICATION_MEDIUM_PUSH_NOTIFICATION.AsGuid();
                case CommunicationType.RecipientPreference:
                default:
                    return null;
            }
        }

        /// <summary>
        /// Gets the communication templates for a given medium.
        /// </summary>
        /// <param name="medium">The medium.</param>
        /// <param name="rockContext">The Rock context.</param>
        private List<CommunicationTemplate> GetCommunicationTemplates( MediumComponent medium, RockContext rockContext )
        {
            var templates = new List<CommunicationTemplate>();

            if ( medium == null )
            {
                return templates;
            }

            var currentPerson = GetCurrentPerson();

            foreach ( var template in new CommunicationTemplateService( rockContext )
                .Queryable().AsNoTracking()
                .Where( a => a.IsActive && a.UsageType == null ) // By default, exclude templates with a specified usage type (e.g., Communication Flows)
                .OrderBy( t => t.Name ) )
            {
                if ( template == null || !template.IsAuthorized( Authorization.VIEW, currentPerson ) )
                {
                    continue;
                }

                /*
                   DV 26-JAN-2022
                  
                   If this is a Simple Email communication then filter out the Communication Wizard Templates.
                   If this is an SMS then only include templates that have SMS templates. 
                   
                   Reason: GitHub Issue #4888
                 */
                var isValidEmailTemplate = medium.CommunicationType == CommunicationType.Email && template.HasEmailTemplate() && !template.SupportsEmailWizard();
                var isValidSmsTemplate = medium.CommunicationType == CommunicationType.SMS && template.HasSMSTemplate();
                if ( isValidEmailTemplate || isValidSmsTemplate )
                {
                    templates.Add( template );
                }
            }

            return templates;
        }

        /// <inheritdoc/>
        protected override string RenewSecurityGrantToken()
        {
            return GetSecurityGrantToken();
        }

        /// <summary>
        /// Gets the root folder the HTML editor's file and image browsers may
        /// use. When the User Specific Folders setting is enabled, this is a
        /// folder named after the current user inside the configured root.
        /// </summary>
        /// <param name="rootFolder">The configured root folder. An empty value means the default ~/Content folder.</param>
        /// <returns>The root folder the current user may browse and upload to, or <c>null</c> if the current user has no usable folder.</returns>
        private string GetUserSpecificRootFolder( string rootFolder )
        {
            if ( !IsUserSpecificRoot )
            {
                return rootFolder;
            }

            var userFolderName = GetUserFolderName();

            if ( userFolderName == null )
            {
                return null;
            }

            if ( rootFolder.IsNullOrWhiteSpace() )
            {
                rootFolder = "~/Content";
            }

            return $"{rootFolder.EnsureTrailingForwardslash()}{userFolderName}/";
        }

        /// <summary>
        /// Gets the name of the current user's own folder, which is their
        /// user name when it can safely be used as a single folder name.
        /// </summary>
        /// <returns>The folder name, or <c>null</c> if there is no logged in user or the user name is not a safe folder name.</returns>
        private string GetUserFolderName()
        {
            var userName = RequestContext.CurrentUser?.UserName;

            if ( userName.IsNullOrWhiteSpace() )
            {
                return null;
            }

            // Windows ignores trailing dots and spaces in folder names, so
            // "jsmith." would be the same folder as "jsmith".
            var hasUnsafeEnds = userName != userName.Trim() || userName.EndsWith( "." );
            var hasInvalidCharacters = userName.IndexOfAny( System.IO.Path.GetInvalidFileNameChars() ) >= 0
                || userName.Contains( "/" )
                || userName.Contains( "\\" );

            if ( hasUnsafeEnds || hasInvalidCharacters )
            {
                return null;
            }

            return userName;
        }

        /// <summary>
        /// Determines whether the HTML editor's file and image browsers have
        /// a folder the current user may use. This is only <c>false</c> when
        /// User Specific Folders is enabled and the current user has no safe
        /// folder of their own.
        /// </summary>
        /// <returns><c>true</c> if the browsers have a folder to use; otherwise <c>false</c>.</returns>
        private bool IsHtmlEditorFolderAvailable()
        {
            return !IsUserSpecificRoot || GetUserFolderName() != null;
        }

        /// <summary>
        /// Gets the security grant token that will be used by UI controls on
        /// this block to ensure they have the proper permissions.
        /// </summary>
        /// <returns>A string that represents the security grant token.</string>
        private string GetSecurityGrantToken()
        {
            var securityGrant = new Rock.Security.SecurityGrant();

            // The asset manager endpoints trust this token alone. Anyone who
            // can view the block may browse and select existing files within
            // the block's root folder. Only block editors may upload, rename,
            // move or delete files and folders.
            if ( IsAssetManagerViewAuthorized() )
            {
                securityGrant.AddRule( new AssetAndFileManagerSecurityGrantRule( Rock.Security.Authorization.VIEW ) );
            }

            if ( IsAssetManagerEditAuthorized() )
            {
                securityGrant.AddRule( new AssetAndFileManagerSecurityGrantRule( Rock.Security.Authorization.EDIT ) );
                securityGrant.AddRule( new AssetAndFileManagerSecurityGrantRule( Rock.Security.Authorization.DELETE ) );

                // Uploads are checked separately from the asset manager, so
                // allow uploads to the folders and providers this block shows.
                securityGrant.AddRule( new FileUploadSecurityGrantRule( ImageFolderRoot ) );
                securityGrant.AddRule( new FileUploadSecurityGrantRule( DocumentRootFolder ) );

                if ( EnableAssetManager )
                {
                    securityGrant.AddRule( FileUploadSecurityGrantRule.ForAssetStorageProviders() );
                }
            }

            return securityGrant.ToToken();
        }

        /// <summary>
        /// Determines whether the current person may browse and select
        /// existing files with the asset manager. Requires VIEW, EDIT or
        /// ADMINISTRATE on the block. This does not depend on the Enable
        /// Asset Manager setting because the File Browser and Image Browser
        /// rely on the same grant; the setting only controls the toolbar button.
        /// Never authorized when the current user has no user specific folder.
        /// </summary>
        /// <returns><c>true</c> if the current person may browse the asset manager; otherwise <c>false</c>.</returns>
        private bool IsAssetManagerViewAuthorized()
        {
            if ( !IsHtmlEditorFolderAvailable() )
            {
                return false;
            }

            var currentPerson = GetCurrentPerson();

            return currentPerson != null
                && ( BlockCache.IsAuthorized( Rock.Security.Authorization.VIEW, currentPerson )
                    || IsAssetManagerEditAuthorized() );
        }

        /// <summary>
        /// Determines whether the current person may upload, rename, move
        /// and delete files and folders with the asset manager. Requires EDIT
        /// or ADMINISTRATE on the block. Never authorized when the current
        /// user has no user specific folder.
        /// </summary>
        /// <returns><c>true</c> if the current person may manage files in the asset manager; otherwise <c>false</c>.</returns>
        private bool IsAssetManagerEditAuthorized()
        {
            if ( !IsHtmlEditorFolderAvailable() )
            {
                return false;
            }

            var currentPerson = GetCurrentPerson();

            return currentPerson != null
                && ( BlockCache.IsAuthorized( Rock.Security.Authorization.EDIT, currentPerson )
                    || BlockCache.IsAuthorized( Rock.Security.Authorization.ADMINISTRATE, currentPerson ) );
        }

        /// <summary>
        /// Creates a lazy instance of any type, including anonymous types.
        /// </summary>
        /// <typeparam name="T">The generic lazy type.</typeparam>
        /// <param name="lazyInitializer">The lazy initializer.</param>
        private Lazy<T> CreateLazy<T>( Func<T> lazyInitializer )
        {
            return new Lazy<T>( lazyInitializer );
        }

        /// <summary>
        /// Updates a communication model with the user-entered values.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="bag">The communication bag.</param>
        private Rock.Model.Communication UpdateCommunication( RockContext rockContext, CommunicationEntryCommunicationBag bag )
        {
            var communicationService = new CommunicationService( rockContext );
            var communicationAttachmentService = new CommunicationAttachmentService( rockContext );
            var communicationRecipientService = new CommunicationRecipientService( rockContext );
            var communicationTemplateService = new CommunicationTemplateService( rockContext );
            var primaryPersonAliasQuery = new PersonAliasService( rockContext ).GetPrimaryAliasQuery();
            var personService = new PersonService( rockContext );

            var currentPersonAliasId = GetCurrentPerson().PrimaryAliasId;
            var ( _, medium ) = GetMediumComponent( bag.MediumEntityTypeGuid );
            var newRecipients = new List<CommunicationEntryRecipientBag>( bag.Recipients );

            // Include additional email recipients.
            if ( medium.CommunicationType == CommunicationType.Email && bag.AdditionalEmailAddresses?.Any() == true )
            {
                var additionalEmailRecipientPersonAliasIds = new List<int>();

                foreach ( var additionalEmailAddress in bag.AdditionalEmailAddresses )
                {
                    var additionalRecipientPerson = personService.GetPersonFromEmailAddress( additionalEmailAddress, createNamelessPersonIfNotFound: true );

                    if ( additionalRecipientPerson?.PrimaryAliasId.HasValue == true )
                    {
                        additionalEmailRecipientPersonAliasIds.Add( additionalRecipientPerson.PrimaryAliasId.Value );
                    }
                }

                if ( additionalEmailRecipientPersonAliasIds.Any() )
                {
                    var additionalEmailRecipients = GetRecipientBags( rockContext, new RecipientQueryOptions
                    {
                        PersonAliasIds = additionalEmailRecipientPersonAliasIds
                    } );

                    newRecipients.AddRange( additionalEmailRecipients );
                }
            }

            var communication = LoadCommunication( rockContext );

            var currentRecipients = CreateLazy(
                () =>
                {
                    // Tracking is required so recipients can be added/removed when updating a communication.
                    return communication.GetRecipientsQry( rockContext )
                        .Select( r => new
                        {
                            Recipient = r,
                            PersonAliasGuid = r.PersonAlias.Guid,
                            Person = r.PersonAlias.Person
                        } )
                        .ToList();
                } );

            // With a communication list selected, recipients are managed by the sync proc; avoid
            // touching communication.Recipients here so large lists are never loaded into memory.
            var isUsingCommunicationList = bag.CommunicationListGroupGuid.HasValue && !bag.CommunicationListGroupGuid.Value.IsEmpty();

            // Switching off a list back to manual leaves a discarded list snapshot. It is cleared by
            // key below instead of loading those recipients into memory.
            var isDowngradingFromCommunicationList = communication?.ListGroupId.HasValue == true && !isUsingCommunicationList;

            if ( communication == null )
            {
                communication = new Rock.Model.Communication
                {
                    Status = CommunicationStatus.Transient,
                    SenderPersonAliasId = currentPersonAliasId
                };
                communicationService.Add( communication );
            }
            else if ( !isUsingCommunicationList && !isDowngradingFromCommunicationList )
            {
                // Remove any deleted recipients.
                var newRecipientPersonAliasGuids = newRecipients.Select( r => r.PersonAliasGuid ).Distinct().ToList();
                foreach ( var currentRecipient in currentRecipients.Value )
                {
                    if ( !newRecipientPersonAliasGuids.Contains( currentRecipient.PersonAliasGuid ) )
                    {
                        communicationRecipientService.Delete( currentRecipient.Recipient );
                        communication.Recipients.Remove( currentRecipient.Recipient );
                    }
                }
            }

            if ( !isUsingCommunicationList )
            {
                // Remove the communication list from the communication.
                // The communication will no longer be linked to the
                // communication list. This allows individuals to start from
                // a list and remove certain recipients.
                communication.ListGroupId = null;
            }
            else
            {
                // Link the communication to the selected communication list so its
                // membership is resolved when the communication is sent, rather than
                // frozen as a recipient snapshot at authoring time.
                communication.ListGroupId = new GroupService( rockContext )
                    .GetId( bag.CommunicationListGroupGuid.Value );
            }

            if ( isDowngradingFromCommunicationList )
            {
                // Mark the discarded list snapshot deleted by key without loading the entities, so a
                // previously large list is never materialized into memory.
                var staleRecipientIds = communicationRecipientService.Queryable()
                    .Where( r => r.CommunicationId == communication.Id )
                    .Select( r => r.Id )
                    .ToList();

                foreach ( var staleRecipientId in staleRecipientIds )
                {
                    var stub = new CommunicationRecipient { Id = staleRecipientId };
#if REVIEW_NETFRAMEWORK
                    rockContext.Entry( stub ).State = System.Data.Entity.EntityState.Deleted;
#else
                    rockContext.Entry( stub ).State = Microsoft.EntityFrameworkCore.EntityState.Deleted;
#endif
                }
            }

            // Add any new recipients.
            foreach ( var newRecipient in newRecipients )
            {
                if ( isDowngradingFromCommunicationList || !currentRecipients.Value.Any( currentRecipient => currentRecipient.PersonAliasGuid == newRecipient.PersonAliasGuid ) )
                {
                    var primaryPersonAlias = primaryPersonAliasQuery.FirstOrDefault( p => p.Guid == newRecipient.PersonAliasGuid );
                    if ( primaryPersonAlias != null )
                    {
                        var communicationRecipient = new CommunicationRecipient
                        {
                            PersonAlias = primaryPersonAlias
                        };
                        communication.Recipients.Add( communicationRecipient );
                    }
                }
            }

            communication.EnabledLavaCommands = this.EnabledLavaCommands;
            communication.IsBulkCommunication = bag.IsBulkCommunication || ( this.Mode == Mode.Simple && this.IsSendSimpleAsBulkEnabled );
            communication.ExcludeDuplicateRecipientAddress = bag.ExcludeDuplicateRecipientAddress;

            if ( medium != null )
            {
                communication.CommunicationType = medium.CommunicationType;
            }

            if ( bag.CommunicationTemplateGuid.HasValue && bag.CommunicationTemplateGuid.Value != Guid.Empty )
            {
                communication.CommunicationTemplateId = communicationTemplateService.GetId( bag.CommunicationTemplateGuid.Value );
            }

            // Manual mode only; the sync proc sets the medium for communication list recipients, and
            // a list switched off is cleared above without loading the navigation collection.
            if ( !isUsingCommunicationList && !isDowngradingFromCommunicationList )
            {
                foreach ( var recipient in communication.Recipients )
                {
                    recipient.MediumEntityTypeId = medium?.EntityType?.Id;
                }
            }

            new StructuredContentHelper( bag.PushOpenMessageJson )
                .DetectAndApplyDatabaseChanges( communication.PushOpenMessageJson, rockContext );

            var storedCcEmails = communication.CCEmails;
            var storedBccEmails = communication.BCCEmails;

            // Copy the communication data in the request to the Communication object.
            CommunicationDetails.Copy( new CommunicationDetailsAdapter( bag, rockContext ), communication );

            if ( !this.IsCcBccEntryAllowed )
            {
                // With CC/BCC entry off, the only values the block supplies are the
                // ones already stored on the communication or set by the selected template.
                // An empty value is kept, since a template without CC or BCC clears them.
                var ccBccTemplate = GetAuthorizedTemplate( rockContext, bag.CommunicationTemplateGuid );

                if ( communication.CCEmails.IsNotNullOrWhiteSpace() && communication.CCEmails != storedCcEmails && communication.CCEmails != ccBccTemplate?.CCEmails )
                {
                    communication.CCEmails = storedCcEmails;
                }

                if ( communication.BCCEmails.IsNotNullOrWhiteSpace() && communication.BCCEmails != storedBccEmails && communication.BCCEmails != ccBccTemplate?.BCCEmails )
                {
                    communication.BCCEmails = storedBccEmails;
                }
            }

            var communicationType = communication.CommunicationType;
            List<ListItemBag> binaryFileAttachments;
            if ( communicationType == CommunicationType.Email )
            {
                binaryFileAttachments = bag.EmailAttachmentBinaryFiles;
            }
            else if ( communicationType == CommunicationType.SMS )
            {
                binaryFileAttachments = bag.SmsAttachmentBinaryFiles;
            }
            else
            {
                binaryFileAttachments = new List<ListItemBag>();
            }

            var binaryFileAttachmentGuids = binaryFileAttachments?
                .Select( b => b.Value.AsGuid() )
                .Where( g => !g.IsEmpty() )
                .ToList() ?? new List<Guid>();

            // Delete any attachments that are no longer included.
            var attachmentsToRemove = communication.Attachments
                .Where( a => !binaryFileAttachmentGuids.Contains( a.BinaryFile.Guid ) )
                .ToList();
            foreach ( var attachment in attachmentsToRemove )
            {
                communication.Attachments.Remove( attachment );
                communicationAttachmentService.Delete( attachment );
            }

            // Add any new attachments.
            if ( binaryFileAttachmentGuids.Any() )
            {
                var attachmentIdMap = new BinaryFileService( rockContext )
                    .Queryable()
                    .Where( b => binaryFileAttachmentGuids.Contains( b.Guid ) )
                    .Select( b => new
                    {
                        b.Id,
                        b.Guid
                    } )
                    .ToDictionary( a => a.Guid, a => a.Id );

                // New attachments must come from the selected template or be
                // files the current person uploaded.
                var currentPerson = GetCurrentPerson();
                var binaryFileService = new BinaryFileService( rockContext );
                var template = GetAuthorizedTemplate( rockContext, bag.CommunicationTemplateGuid );
                var templateBinaryFileIds = template != null
                    ? ( template.EmailAttachmentBinaryFileIds ?? Enumerable.Empty<int>() )
                        .Union( template.SMSAttachmentBinaryFileIds ?? Enumerable.Empty<int>() )
                        .ToList()
                    : new List<int>();

                // Sending a test saves a copy of the communication, which marks
                // its attachments as no longer temporary. So also allow files
                // the current person created, or a test before the first save
                // would cause the attachments to be dropped.
                var attachmentBinaryFileIds = attachmentIdMap.Values.ToList();
                var currentPersonId = currentPerson?.Id;
                var createdByCurrentPersonBinaryFileIds = currentPersonId.HasValue
                    ? binaryFileService.Queryable()
                        .Where( b => attachmentBinaryFileIds.Contains( b.Id )
                            && b.CreatedByPersonAlias.PersonId == currentPersonId.Value )
                        .Select( b => b.Id )
                        .ToList()
                    : new List<int>();

                foreach ( var attachmentBinaryFileId in attachmentIdMap )
                {
                    if ( !communication.Attachments.Any( x => x.BinaryFileId == attachmentBinaryFileId.Value ) )
                    {
                        if ( !templateBinaryFileIds.Contains( attachmentBinaryFileId.Value )
                             && !createdByCurrentPersonBinaryFileIds.Contains( attachmentBinaryFileId.Value )
                             && !binaryFileService.IsUploadedBinaryFileAllowedForPerson( attachmentBinaryFileId.Value, null, currentPerson ) )
                        {
                            continue;
                        }

                        communication.AddAttachment( new CommunicationAttachment { BinaryFileId = attachmentBinaryFileId.Value }, communicationType );
                    }
                }
            }

            if ( bag.FutureSendDateTime.HasValue )
            {
                communication.FutureSendDateTime = bag.FutureSendDateTime.Value.DateTime;
            }
            else
            {
                communication.FutureSendDateTime = null;
            }

            // If we are not allowing lava then remove the syntax
            if ( !this.IsLavaEnabled )
            {
                communication.Message = communication.Message.SanitizeLava();
                communication.PushMessage = communication.PushMessage.SanitizeLava();
                communication.Subject = communication.Subject.SanitizeLava();
                communication.BCCEmails = communication.BCCEmails.SanitizeLava();
                communication.CCEmails = communication.CCEmails.SanitizeLava();
                communication.FromEmail = communication.FromEmail.SanitizeLava();
                communication.FromName = communication.FromName.SanitizeLava();
                communication.ReplyToEmail = communication.ReplyToEmail.SanitizeLava();

                /*
                    10/15/2026 - MSE

                    The SMS and push transports render these fields as Lava too
                    (PushSound is not shown in the UI but can be posted to the block
                    action, and PushOpenMessage is rendered when the recipient opens a
                    Show Details push). Without this, Enable Lava = No only held for
                    email.

                    Reason: Enable Lava = No must not run Lava (RCVE-2026-2gmq).
                */
                communication.SMSMessage = communication.SMSMessage.SanitizeLava();
                communication.PushTitle = communication.PushTitle.SanitizeLava();
                communication.PushOpenMessage = communication.PushOpenMessage.SanitizeLava();
                communication.PushSound = communication.PushSound.SanitizeLava();
            }

            return communication;
        }

        /// <summary>
        /// Copies data from a communication to a communication bag.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="template">The communication entity.</param>
        /// <param name="communicationBag">The bag containing communication information for this block.</param>
        private static void CopyCommunicationToCommunicationBag( RockContext rockContext, Model.Communication communication, CommunicationEntryCommunicationBag communicationBag )
        {
            var adapter = new CommunicationDetailsAdapter( communicationBag, rockContext );

            CommunicationDetails.Copy( communication, adapter );

            adapter.SetEmailAttachments( communication.EmailAttachmentBinaryFileIds );
            adapter.SetSmsAttachments( communication.SMSAttachmentBinaryFileIds );

            // These properties are not copied in the CommunicationEntryHelper.Copy method so copy them here.
            communicationBag.CommunicationId = communication.Id;
            communicationBag.CommunicationGuid = communication.Guid;
            communicationBag.FutureSendDateTime = communication.FutureSendDateTime;
            communicationBag.Status = communication.Status;
            communicationBag.ExcludeDuplicateRecipientAddress = communication.ExcludeDuplicateRecipientAddress;
        }

        /// <summary>
        /// Copies data from a communication template to a communication bag.
        /// </summary>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="template">The communication template entity.</param>
        /// <param name="communicationBag">The bag containing communication information for this block.</param>
        private void CopyTemplateToCommunicationBag( RockContext rockContext, CommunicationTemplate template, CommunicationEntryCommunicationBag communicationBag )
        {
            // Save what was entered for fields in case the template blanks them out.
            var originalFromEmail = communicationBag.FromAddress;
            var originalFromName = communicationBag.FromName;
            var originalReplyToEmail = communicationBag.ReplyAddress;
            var originalSubject = communicationBag.Subject;

            var adapter = new CommunicationDetailsAdapter( communicationBag, rockContext );

            CommunicationDetails.Copy( template, adapter );

            adapter.SetEmailAttachments( template.EmailAttachmentBinaryFileIds );
            adapter.SetSmsAttachments( template.SMSAttachmentBinaryFileIds );

            // Resolve lava-enabled fields from the template.
            communicationBag.FromName = template.FromName.ResolveMergeFields( this.RequestContext.GetCommonMergeFields() );
            communicationBag.FromAddress = template.FromEmail.ResolveMergeFields( this.RequestContext.GetCommonMergeFields() );
            communicationBag.ReplyAddress = template.ReplyToEmail.ResolveMergeFields( this.RequestContext.GetCommonMergeFields() );

            // If FromName was cleared by the template,
            // then use the original value (similar logic to CommunicationEntryWizard).
            if ( communicationBag.FromName.IsNullOrWhiteSpace() )
            {
                communicationBag.FromName = originalFromName;
            }

            // If FromEmail was cleared by the template,
            // then use the original value (similar logic to CommunicationEntryWizard).
            if ( communicationBag.FromAddress.IsNullOrWhiteSpace() )
            {
                communicationBag.FromAddress = originalFromEmail;
            }

            // If ReplyToEmail was cleared by the template,
            // then use the original value.
            if ( communicationBag.ReplyAddress.IsNullOrWhiteSpace() )
            {
                communicationBag.ReplyAddress = originalReplyToEmail;
            }

            // If the original subject had a value, then use it;
            // otherwise, use the template's subject.
            if ( originalSubject.IsNotNullOrWhiteSpace() )
            {
                communicationBag.Subject = originalSubject;
            }
        }

        /// <summary>
        /// Validates a save request.
        /// </summary>
        private static bool IsValid( CommunicationEntrySaveRequestBag bag, out ValidationResult validationResult )
        {
            // Validation for all medium types.
            var isBasicInfoValid = bag.Validate( "Communication Information" ).IsNotNull( out validationResult )
                && bag.MediumEntityTypeGuid.Validate( "Medium Type" ).IsNotEmpty( out validationResult )
                && (
                    bag.FutureSendDateTime.Validate( "Schedule Send" ).IsNull( out validationResult )
                    || bag.FutureSendDateTime.Value.Validate( "Schedule Send" ).IsNowOrFuture( out validationResult )
                );

            if ( !isBasicInfoValid )
            {
                return false;
            }

            // Validation for specific medium types.
            if ( bag.MediumEntityTypeGuid == SystemGuid.EntityType.COMMUNICATION_MEDIUM_EMAIL.AsGuid() )
            {
                // Email
                return bag.FromName.Validate( "From Name" ).IsNotNullOrWhiteSpace( out validationResult )
                    && bag.FromAddress.Validate( "From Address" ).IsNotNullOrWhiteSpace( out validationResult )
                    && (
                        bag.AdditionalEmailAddresses.Validate( "Additional Email Recipients" ).IsNullOrEmpty( out validationResult )
                        || bag.AdditionalEmailAddresses
                            .ValidateEach( "Additional Email Recipient" )
                            .WithErrorMessage( ( invalidEmailAddress, _ ) => $"{invalidEmailAddress} is an invalid email address." )
                            .IsEmailAddress( out validationResult )
                    );
            }
            else if ( bag.MediumEntityTypeGuid == SystemGuid.EntityType.COMMUNICATION_MEDIUM_SMS.AsGuid() )
            {
                // SMS
                return bag.SmsFromSystemPhoneNumberGuid.Validate( "From Phone" ).IsNotNullOrEmpty( out validationResult )
                    && bag.SmsMessage.Validate( "Message" ).IsNotNullOrWhiteSpace( out validationResult );
            }
            else if ( bag.MediumEntityTypeGuid == SystemGuid.EntityType.COMMUNICATION_MEDIUM_PUSH_NOTIFICATION.AsGuid() )
            {
                // Push
                // No additional validation to save a push notification.
                validationResult = ValidationResult.Success;
                return true;
            }
            else
            {
                // Unsupported medium type.
                validationResult = new ValidationResult( "Medium Type is not supported." );
                return false;
            }
        }

        /// <summary>
        /// Validates a send request.
        /// </summary>
        private static bool IsValid( CommunicationEntrySendRequestBag bag, out ValidationResult validationResult )
        {
            // Validation for all medium types.
            var isBasicInfoValid = bag.Validate( "Communication Information" ).IsNotNull( out validationResult )
                && bag.MediumEntityTypeGuid.Validate( "Medium Type" ).IsNotEmpty( out validationResult )
                && (
                    bag.FutureSendDateTime.Validate( "Schedule Send" ).IsNull( out validationResult )
                    || bag.FutureSendDateTime.Value.Validate( "Schedule Send" ).IsNowOrFuture( out validationResult )
                )
                && (
                    bag.CommunicationListGroupGuid.Validate().IsNotNullOrEmpty( out validationResult )
                    || bag.Recipients.Validate( "Recipients" ).IsNotEmpty( out validationResult )
                );


            if ( !isBasicInfoValid )
            {
                return false;
            }

            // Validation for specific medium types.
            if ( bag.MediumEntityTypeGuid == SystemGuid.EntityType.COMMUNICATION_MEDIUM_EMAIL.AsGuid() )
            {
                // Email
                return bag.FromName.Validate( "From Name" ).IsNotNullOrWhiteSpace( out validationResult )
                    && bag.FromAddress.Validate( "From Address" ).IsNotNullOrWhiteSpace( out validationResult )
                    && (
                        bag.AdditionalEmailAddresses.Validate( "Additional Email Recipients" ).IsNullOrEmpty( out validationResult )
                        || bag.AdditionalEmailAddresses
                            .ValidateEach( "Additional Email Recipient" )
                            .WithErrorMessage( ( invalidEmailAddress, _ ) => $"{invalidEmailAddress} is an invalid email address." )
                            .IsEmailAddress( out validationResult )
                    );
            }
            else if ( bag.MediumEntityTypeGuid == SystemGuid.EntityType.COMMUNICATION_MEDIUM_SMS.AsGuid() )
            {
                // SMS
                return bag.SmsFromSystemPhoneNumberGuid.Validate( "From Phone" ).IsNotNullOrEmpty( out validationResult )
                    && bag.SmsMessage.Validate( "Message" ).IsNotNullOrWhiteSpace( out validationResult );
            }
            else if ( bag.MediumEntityTypeGuid == SystemGuid.EntityType.COMMUNICATION_MEDIUM_PUSH_NOTIFICATION.AsGuid() )
            {
                // Push
                return bag.PushTitle.Validate( "Title" ).HasMaxLength( 100, out validationResult )
                    && bag.PushMessage.Validate( "Message" ).HasMaxLength( 1024, out validationResult );
            }
            else
            {
                // Unsupported medium type.
                validationResult = new ValidationResult( "Medium Type is not supported." );
                return false;
            }
        }

        /// <summary>
        /// Validates a test request.
        /// </summary>
        private static bool IsValid( CommunicationEntryTestRequestBag bag, out ValidationResult validationResult )
        {
            // Validation for all medium types.
            var isBasicInfoValid = bag.Validate( "Communication Information" ).IsNotNull( out validationResult )
                && bag.MediumEntityTypeGuid.Validate( "Medium Type" ).IsNotEmpty( out validationResult )
                && (
                    bag.FutureSendDateTime.Validate( "Schedule Send" ).IsNull( out validationResult )
                    || bag.FutureSendDateTime.Value.Validate( "Schedule Send" ).IsNowOrFuture( out validationResult )
                )
                && (
                    bag.CommunicationListGroupGuid.Validate().IsNotNullOrEmpty( out validationResult )
                    || bag.Recipients.Validate( "Recipients" ).IsNotEmpty( out validationResult )
                );

            if ( !isBasicInfoValid )
            {
                return false;
            }

            // Validation for specific medium types.
            if ( bag.MediumEntityTypeGuid == SystemGuid.EntityType.COMMUNICATION_MEDIUM_EMAIL.AsGuid() )
            {
                // Email
                return bag.FromName.Validate( "From Name" ).IsNotNullOrWhiteSpace( out validationResult )
                    && bag.FromAddress.Validate( "From Address" ).IsNotNullOrWhiteSpace( out validationResult )
                    && (
                        bag.AdditionalEmailAddresses.Validate( "Additional Email Recipients" ).IsNullOrEmpty( out validationResult )
                        || bag.AdditionalEmailAddresses
                            .ValidateEach( "Additional Email Recipient" )
                            .WithErrorMessage( ( invalidEmailAddress, _ ) => $"{invalidEmailAddress} is an invalid email address." )
                            .IsEmailAddress( out validationResult )
                    );
            }
            else if ( bag.MediumEntityTypeGuid == SystemGuid.EntityType.COMMUNICATION_MEDIUM_SMS.AsGuid() )
            {
                // SMS
                return bag.SmsFromSystemPhoneNumberGuid.Validate( "From Phone" ).IsNotNullOrEmpty( out validationResult )
                    && bag.SmsMessage.Validate( "Message" ).IsNotNullOrWhiteSpace( out validationResult );
            }
            else if ( bag.MediumEntityTypeGuid == SystemGuid.EntityType.COMMUNICATION_MEDIUM_PUSH_NOTIFICATION.AsGuid() )
            {
                // Push
                return bag.PushTitle.Validate( "Title" ).HasMaxLength( 100, out validationResult )
                    && bag.PushMessage.Validate( "Message" ).HasMaxLength( 1024, out validationResult );
            }
            else
            {
                // Unsupported medium type.
                validationResult = new ValidationResult( "Medium Type is not supported." );
                return false;
            }
        }

        /// <summary>
        /// Validates a save metrics reminder request.
        /// </summary>
        private bool IsValid( CommunicationEntrySaveMetricsReminderRequestBag bag, out ValidationResult validationResult )
        {
            return this.AreEmailMetricsReminderOptionsShown.Validate()
                    .WithErrorMessage( ( _value, _friendlyName ) => "Email Metrics Reminder Feature is not enabled." )
                    .IsTrue( out validationResult )
                && bag.Validate( "Save Metrics Reminder Information" ).IsNotNull( out validationResult )
                && bag.CommunicationGuid.Validate( "Communication" ).IsNotEmpty( out validationResult )
                && bag.DaysUntilReminder.Validate( "Days Until Reminder" ).IsGreaterThanOrEqualTo( 1, out validationResult );
        }

        /// <summary>
        /// Validates a cancel metrics reminder request.
        /// </summary>
        private static bool IsValid( Guid communicationGuid, out ValidationResult validationResult )
        {
            // The Email Metrics Reminder feature does not need to be enabled to cancel an email reminder.
            return communicationGuid.Validate( "Communication" ).IsNotEmpty( out validationResult );
        }

        #endregion

        #region Helper Types

        private class RecipientQueryOptions
        {
            /// <summary>
            /// When set, gets recipients from specific person alias unique identifiers.
            /// </summary>
            public IEnumerable<Guid> PersonAliasGuids { get; set; }

            /// <summary>
            /// When set, gets recipients from specific person alias identifiers.
            /// </summary>
            public IEnumerable<int> PersonAliasIds { get; set; }

            /// <summary>
            /// When set, gets recipients from a specific communication.
            /// </summary>
            public int? CommunicationId { get; set; }

            /// <summary>
            /// When set, gets recipients from a specific communication list.
            /// </summary>
            public CommunicationListRecipientQueryOptions CommunicationListRecipientQueryOptions { get; set; }

            public int? Limit { get; set; }

            /// <summary>
            /// When <see langword="true"/>, only nameless recipients will be returned from the query.
            /// <para>
            ///     This is useful when retrieving only the "Additional Email Recipients".
            /// </para>
            /// </summary>
            public bool? IsNamelessOnly { get; set; }
        }

        private class CommunicationListRecipientQueryOptions
        {
            /// <summary>
            /// Gets or sets the communication list group identifier.
            /// </summary>
            public int? CommunicationListGroupId { get; set; }

            /// <summary>
            /// Gets or sets the data view segments identifiers.
            /// </summary>
            public List<int> SegmentDataViewIds { get; set; }

            /// <summary>
            /// Gets or sets the data view segment criteria.
            /// </summary>
            public SegmentCriteria SegmentCriteria { get; set; }
        }

        private interface IMediumDataService
        {
            void OnCommunicationSave( RockContext rockContext, CommunicationEntryCommunicationBag communication );
        }

        private class EmailMediumDataService : IMediumDataService
        {
            public void OnCommunicationSave( RockContext rockContext, CommunicationEntryCommunicationBag communication )
            {
                // When saving the communication, mark all the file attachments as not temporary.
                var binaryFileGuids = communication.EmailAttachmentBinaryFiles?.Select( bf => bf.Value.AsGuid() ).Where( g => !g.IsEmpty() ).ToList();
                if ( binaryFileGuids?.Any() == true )
                {
                    var binaryFilesQuery = new BinaryFileService( rockContext )
                        .Queryable()
                        .Where( f => binaryFileGuids.Contains( f.Guid ) );
                    foreach ( var binaryFile in binaryFilesQuery )
                    {
                        binaryFile.IsTemporary = false;
                    }
                }
            }
        }

        private class SmsMediumDataService : IMediumDataService
        {
            public void OnCommunicationSave( RockContext rockContext, CommunicationEntryCommunicationBag communication )
            {
                // When saving the communication, mark all the file attachments as not temporary.
                var binaryFileGuids = communication.SmsAttachmentBinaryFiles?.Select( bf => bf.Value.AsGuid() ).Where( g => !g.IsEmpty() ).ToList();
                if ( binaryFileGuids?.Any() == true )
                {
                    var binaryFilesQuery = new BinaryFileService( rockContext )
                        .Queryable()
                        .Where( f => binaryFileGuids.Contains( f.Guid ) );
                    foreach ( var binaryFile in binaryFilesQuery )
                    {
                        binaryFile.IsTemporary = false;
                    }
                }
            }
        }

        /// <summary>
        /// A no-op medium data service that does not do anything.
        /// </summary>
        private class NoOpMediumDataService : IMediumDataService
        {
            public void OnCommunicationSave( RockContext rockContext, CommunicationEntryCommunicationBag communication )
            {
                // Do nothing.
            }
        }

        private interface ICommunicationAttachments
        {
            IEnumerable<AttachmentDto> EmailAttachments { get; set; }

            void SetEmailAttachments( IEnumerable<int> binaryFileIds );

            IEnumerable<AttachmentDto> SmsAttachments { get; set; }

            void SetSmsAttachments( IEnumerable<int> binaryFileIds );
        }

        private static class AttachmentHelper
        {
            public static List<AttachmentDto> GetAttachments( RockContext rockContext, IEnumerable<int> binaryFileIds )
            {
                var query = new BinaryFileService( rockContext )
                    .Queryable()
                    .Where( bf => binaryFileIds.Contains( bf.Id ) );

                return GetAttachments( query );
            }

            public static List<AttachmentDto> GetAttachments( RockContext rockContext, IEnumerable<Guid> binaryFileGuids )
            {
                var query = new BinaryFileService( rockContext )
                   .Queryable()
                   .Where( bf => binaryFileGuids.Contains( bf.Guid ) );

                return GetAttachments( query );
            }

            public static List<AttachmentDto> GetAttachments( IQueryable<BinaryFile> binaryFileQuery )
            {
                return binaryFileQuery?
                    .Select( bf => new AttachmentDto
                    {
                        Id = bf.Id,
                        Guid = bf.Guid,
                        FileName = bf.FileName
                    } )
                    .ToList();
            }

            public static List<ListItemBag> ToListItemBags( IEnumerable<AttachmentDto> attachmentDtos )
            {
                return attachmentDtos?.Select( s => new ListItemBag
                {
                    Text = s.FileName,
                    Value = s.Guid.ToString()
                } )
                    .ToList();
            }
        }

        private class AttachmentDto
        {
            public int Id { get; set; }

            public Guid Guid { get; set; }

            public string FileName { get; set; }

            public ListItemBag ToListItemBag()
            {
                return new ListItemBag
                {
                    Text = FileName,
                    Value = Guid.ToString()
                };
            }
        }

        private class CommunicationEntryRecipientDto
        {
            public Person Person { get; set; }

            public CommunicationEntryRecipientBag Recipient { get; set; }

            public PhoneNumber MobilePhone { get; set; }
        }

        /// <summary>
        /// Adapts a communication bag to an ICommunicationDetails instance.
        /// </summary>
        /// <remarks>Used for copying data from a communication/template to a communication bag.</remarks>
        /// <seealso cref="Rock.Communication.ICommunicationDetails" />
        private class CommunicationDetailsAdapter : ICommunicationDetails, ICommunicationAttachments
        {
            private readonly CommunicationEntryCommunicationBag _bag;
            private readonly RockContext _rockContext;

            public CommunicationDetailsAdapter( CommunicationEntryCommunicationBag bag, RockContext rockContext )
            {
                _bag = bag ?? throw new ArgumentNullException( nameof( bag ) );
                _rockContext = rockContext ?? throw new ArgumentNullException( nameof( rockContext ) );
            }

            public Guid CommunicationGuid { get => _bag.CommunicationGuid; set => _bag.CommunicationGuid = value; }
            public Guid MediumEntityTypeGuid { get => _bag.MediumEntityTypeGuid; set => _bag.MediumEntityTypeGuid = value; }
            public Guid? CommunicationTemplateGuid { get => _bag.CommunicationTemplateGuid; set => _bag.CommunicationTemplateGuid = value; }
            public bool IsBulkCommunication { get => _bag.IsBulkCommunication; set => _bag.IsBulkCommunication = value; }
            public string FromName { get => _bag.FromName; set => _bag.FromName = value; }
            public string FromEmail { get => _bag.FromAddress; set => _bag.FromAddress = value; }
            public string ReplyToEmail { get => _bag.ReplyAddress; set => _bag.ReplyAddress = value; }
            public string CCEmails { get => _bag.CCAddresses; set => _bag.CCAddresses = value; }
            public string BCCEmails { get => _bag.BCCAddresses; set => _bag.BCCAddresses = value; }
            public string Subject { get => _bag.Subject; set => _bag.Subject = value; }
            public string Message { get => _bag.Message; set => _bag.Message = value; }
            public string MessageMetaData { get => _bag.MessageMetaData; set => _bag.MessageMetaData = value; }
            public string PushTitle { get => _bag.PushTitle; set => _bag.PushTitle = value; }
            public string PushMessage { get => _bag.PushMessage; set => _bag.PushMessage = value; }
            public string PushSound { get => _bag.PushSound; set => _bag.PushSound = value; }
            public string PushData
            {
                get
                {
                    return PushOptionsAsPushData( _bag.PushData )?.ToJson();
                }
                set
                {
                    _bag.PushData = PushDataAsPushOptions( value.FromJsonOrNull<PushData>() ) ?? value.FromJsonOrNull<CommunicationEntryPushNotificationOptionsBag>();
                }
            }
            public int? PushImageBinaryFileId { get => _bag.PushImageBinaryFileId; set => _bag.PushImageBinaryFileId = value; }
            public string PushOpenMessage
            {
                get
                {
                    if ( _bag.PushOpenMessageJson.IsNotNullOrWhiteSpace() )
                    {
                        return new StructuredContentHelper( _bag.PushOpenMessageJson ).Render();
                    }
                    else
                    {
                        return null;
                    }
                }
                set
                {
                    /* Do nothing */
                }
            }
            public string PushOpenMessageJson { get => _bag.PushOpenMessageJson; set => _bag.PushOpenMessageJson = value; }
            public string SMSMessage { get => _bag.SmsMessage; set => _bag.SmsMessage = value; }
            public IEnumerable<int> EmailAttachmentBinaryFileIds { get => this.EmailAttachments?.Select( a => a.Id ); }
            public DateTimeOffset? FutureSendDateTime { get => _bag.FutureSendDateTime; set => _bag.FutureSendDateTime = value; }
            public IEnumerable<int> SMSAttachmentBinaryFileIds { get => this.SmsAttachments?.Select( a => a.Id ); }
            public CommunicationStatus Status { get => _bag.Status; set => _bag.Status = value; }

            public PushOpenAction? PushOpenAction
            {
                get
                {
                    return _bag.PushOpenAction.HasValue
                        ? ( PushOpenAction ) ( int ) _bag.PushOpenAction.Value
                        : ( PushOpenAction? ) null;
                }
                set
                {
                    _bag.PushOpenAction = value.HasValue
                        ? ( PushOpenActionType ) ( int ) value.Value
                        : ( PushOpenActionType? ) null;
                }
            }

            public int? SmsFromSystemPhoneNumberId
            {
                get
                {
                    if ( _bag.SmsFromSystemPhoneNumberGuid.HasValue )
                    {
                        return SystemPhoneNumberCache.GetId( _bag.SmsFromSystemPhoneNumberGuid.Value );
                    }
                    else
                    {
                        return null;
                    }
                }
                set
                {
                    if ( value.HasValue )
                    {
                        _bag.SmsFromSystemPhoneNumberGuid = SystemPhoneNumberCache.GetGuid( value.Value );
                    }
                    else
                    {
                        _bag.SmsFromSystemPhoneNumberGuid = null;
                    }
                }
            }

            public IEnumerable<AttachmentDto> EmailAttachments
            {
                get
                {
                    // Convert the bag data to attachments.
                    return AttachmentHelper.GetAttachments( _rockContext, _bag.EmailAttachmentBinaryFiles?.Select( b => b.Value.AsGuid() ).Where( g => !g.IsEmpty() ) );
                }
                set
                {
                    // Update the binary files in the bag from the attachments.
                    _bag.EmailAttachmentBinaryFiles = AttachmentHelper.ToListItemBags( value );
                }
            }

            public IEnumerable<AttachmentDto> SmsAttachments
            {
                get
                {
                    // Convert the bag data to attachments.
                    return AttachmentHelper.GetAttachments( _rockContext, _bag.SmsAttachmentBinaryFiles?.Select( b => b.Value.AsGuid() ).Where( g => !g.IsEmpty() ) );
                }
                set
                {
                    // Update the binary files in the bag from the attachments.
                    _bag.SmsAttachmentBinaryFiles = AttachmentHelper.ToListItemBags( value );
                }
            }

            /// <inheritdoc/>
            public void SetEmailAttachments( IEnumerable<int> binaryFileIds )
            {
                if ( _bag.EmailAttachmentBinaryFiles == null )
                {
                    _bag.EmailAttachmentBinaryFiles = new List<ListItemBag>();
                }

                _bag.EmailAttachmentBinaryFiles.AddRange( AttachmentHelper.ToListItemBags( AttachmentHelper.GetAttachments( _rockContext, binaryFileIds ) ) );
            }

            /// <inheritdoc/>
            public void SetSmsAttachments( IEnumerable<int> binaryFileIds )
            {
                if ( _bag.SmsAttachmentBinaryFiles == null )
                {
                    _bag.SmsAttachmentBinaryFiles = new List<ListItemBag>();
                }

                _bag.SmsAttachmentBinaryFiles.AddRange( AttachmentHelper.ToListItemBags( AttachmentHelper.GetAttachments( _rockContext, binaryFileIds ) ) );
            }

            private PushData PushOptionsAsPushData( CommunicationEntryPushNotificationOptionsBag pushOptionsBag )
            {
                return pushOptionsBag == null
                    ? null
                    : new PushData
                    {
                        MobileApplicationId = pushOptionsBag.MobileApplicationGuid.HasValue ? SiteCache.GetId( pushOptionsBag.MobileApplicationGuid.Value ) : null,
                        MobilePageId = pushOptionsBag.MobilePage?.Page?.Value.IsNotNullOrWhiteSpace() == true ? PageCache.GetId( pushOptionsBag.MobilePage.Page.Value.AsGuid() ) : null,
                        MobilePageQueryString = pushOptionsBag.MobilePageQueryString,
                        Url = pushOptionsBag.LinkToPageUrl
                    };
            }

            private CommunicationEntryPushNotificationOptionsBag PushDataAsPushOptions( PushData pushData )
            {
                PageRouteValueBag mobilePage = null;
                if ( pushData?.MobilePageId.HasValue == true )
                {
                    mobilePage = Rock.Web.Cache.PageCache.GetGuid( pushData.MobilePageId.Value )?.ToString()?.ToPageRouteValueBag();
                }

                return pushData == null
                    ? null
                    : new CommunicationEntryPushNotificationOptionsBag
                    {
                        MobileApplicationGuid = pushData.MobileApplicationId.HasValue ? SiteCache.GetGuid( pushData.MobileApplicationId.Value ) : null,
                        MobilePage = mobilePage,
                        MobilePageQueryString = pushData.MobilePageQueryString,
                        LinkToPageUrl = pushData.Url
                    };
            }
        }

        #endregion
    }
}