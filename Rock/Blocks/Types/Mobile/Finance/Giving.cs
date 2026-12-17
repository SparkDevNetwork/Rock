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
#if REVIEW_NETFRAMEWORK
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data.Entity;
using System.Linq;
using System.Threading.Tasks;

using MassTransit; //why?

using Rock.Attribute;
using Rock.Bus.Message;
using Rock.ClientService.Finance.FinancialPersonSavedAccount;
using Rock.ClientService.Finance.FinancialPersonSavedAccount.Options;
using Rock.Common.Mobile.Blocks.Finance.Giving;
using Rock.Common.Mobile.ViewModel;
using Rock.Configuration;
using Rock.Data;
using Rock.Financial;
using Rock.Model;
using Rock.Tasks;
using Rock.ViewModels.Finance;
using Rock.Web.Cache;
using Rock.Web.UI;
using Rock.Web.UI.Controls;

namespace Rock.Blocks.Types.Mobile.Finance
{
    /// <summary>
    /// The native giving block.
    /// </summary>
    /// <seealso cref="RockBlockType" />
    [DisplayName( "Giving" )]
    [Category( "Mobile > Finance" )]
    [Description( "Allows an individual to give. Apple and Google Pay are supported." )]
    [IconCssClass( "ti ti-heart-handshake" )]
    [SupportedSiteTypes( SiteType.Mobile )]

    #region Block Attributes

    // Transaction Settings

    [CustomDropdownListField( "Financial Gateway",
        IsRequired = true,
        Description = "Select the MyWell gateway to use for processing transactions.",
        ListSource = "SELECT fg.[Guid] AS [Value], fg.[Name] AS [Text] FROM [FinancialGateway] fg INNER JOIN [EntityType] et ON et.Id = fg.EntityTypeId WHERE et.Guid = '18EA0FAF-6546-45BE-906A-1897C24ECA8D' ORDER BY fg.[Name]",
        Key = AttributeKey.FinancialGateway,
        Order = 0 )]

    [BooleanField(
        "Enable ACH",
        Description = "Determines if adding an ACH payment method and processing a transaction with an ACH payment method is enabled.",
        Key = AttributeKey.EnableACH,
        Order = 1 )]

    [BooleanField(
        "Enable Credit Card",
        Description = "Determines if adding a credit card payment method and processing a transaction with a credit card payment method is enabled.",
        Key = AttributeKey.EnableCreditCard,
        DefaultBooleanValue = true,
        Order = 2 )]

    [BooleanField(
        "Enable Fee Coverage",
        Description = "Determines if the fee coverage feature is enabled or not.",
        Key = AttributeKey.EnableFeeCoverage,
        DefaultBooleanValue = false,
        Order = 3 )]

    [AccountsField(
        "Accounts",
        Key = AttributeKey.Accounts,
        Description = "The accounts to display.",
        Order = 4 )]

    [BooleanField(
        "Enable Multi-Account",
        Key = AttributeKey.EnableMultiAccount,
        Description = "Should the person be able specify amounts for more than one account?",
        DefaultBooleanValue = true,
        Order = 5 )]

    [BooleanField( "Scheduled Transactions",
        Key = AttributeKey.AllowScheduled,
        Description = "If the selected gateway(s) allow scheduled transactions, should that option be provided to user.",
        TrueText = "Allow",
        FalseText = "Don't Allow",
        DefaultBooleanValue = true,
        Order = 6 )]

    [LinkedPage( "Transaction List Page",
        Description = "The page to link to when an individual wants to view their transaction history.",
        Key = AttributeKey.TransactionListPage,
        IsRequired = false,
        Order = 7 )]

    [LinkedPage( "Scheduled Transaction List Page",
        Description = "The page to link to when an individual wants to view their scheduled transactions.",
        Key = AttributeKey.ScheduledTransactionListPage,
        IsRequired = false,
        Order = 8 )]

    [LinkedPage( "Saved Account List Page",
        Description = "The page to link to when an individual wants to view their payment methods.",
        Key = AttributeKey.SavedAccountListPage,
        IsRequired = false,
        Order = 9 )]

    // Person Settings

    [DefinedValueField( "Connection Status",
        Key = AttributeKey.ConnectionStatus,
        Category = AttributeCategoryKey.PersonSettings,
        Description = "The connection status to use for new individuals (default: 'Prospect'.)",
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.PERSON_CONNECTION_STATUS,
        IsRequired = true,
        AllowMultiple = false,
        DefaultValue = Rock.SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_PROSPECT,
        Order = 0 )]

    [DefinedValueField( "Record Status",
        Key = AttributeKey.RecordStatus,
        Category = AttributeCategoryKey.PersonSettings,
        Description = "The record status to use for new individuals (default: 'Pending'.)",
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.PERSON_RECORD_STATUS,
        IsRequired = true,
        AllowMultiple = false,
        DefaultValue = Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_PENDING,
        Order = 1 )]

    [GroupLocationTypeField( "Address Type",
        Key = AttributeKey.AddressType,
        Category = AttributeCategoryKey.PersonSettings,
        Description = "The location type to use for the person's address.",
        GroupTypeGuid = Rock.SystemGuid.GroupType.GROUPTYPE_FAMILY,
        IsRequired = false,
        DefaultValue = Rock.SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME,
        Order = 2 )]

    // Campus Settings

    [BooleanField(
        "Ask for Campus if Known",
        Key = AttributeKey.AskForCampusIfKnown,
        Category = AttributeCategoryKey.CampusSettings,
        Description = "If the campus for the person is already known, should the campus still be prompted for?",
        DefaultBooleanValue = true,
        Order = 0 )]

    [BooleanField(
        "Include Inactive Campuses",
        Key = AttributeKey.IncludeInactiveCampuses,
        Category = AttributeCategoryKey.CampusSettings,
        Description = "Set this to true to include inactive campuses",
        DefaultBooleanValue = false,
        Order = 1 )]

    [DefinedValueField(
        "Campus Types",
        Key = AttributeKey.IncludedCampusTypes,
        Category = AttributeCategoryKey.CampusSettings,
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.CAMPUS_TYPE,
        AllowMultiple = true,
        IsRequired = false,
        Description = "Set this to limit campuses by campus type.",
        Order = 2 )]

    [DefinedValueField(
        "Campus Statuses",
        Key = AttributeKey.IncludedCampusStatuses,
        Category = AttributeCategoryKey.CampusSettings,
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.CAMPUS_STATUS,
        AllowMultiple = true,
        IsRequired = false,
        Description = "Set this to limit campuses by campus status.",
        Order = 3 )]

    // Communication Settings

    [SystemCommunicationField( "Receipt Email",
        Key = AttributeKey.ReceiptEmail,
        Category = AttributeCategoryKey.CommunicationSettings,
        Description = "The system email to use to send the receipt.",
        IsRequired = false,
        Order = 0 )]

    [CodeEditorField( "Success Template",
        Key = AttributeKey.SuccessTemplate,
        Category = AttributeCategoryKey.CommunicationSettings,
        Description = "The template to display when a transaction is successful.",
        DefaultValue = DefaultSuccessTemplate,
        EditorHeight = 400,
        EditorMode = CodeEditorMode.Lava,
        Order = 1 )]

    // Advanced Settings

    [DefinedValueField( "Transaction Type",
        Key = AttributeKey.TransactionType,
        Description = "",
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.FINANCIAL_TRANSACTION_TYPE,
        IsRequired = true,
        AllowMultiple = false,
        DefaultValue = Rock.SystemGuid.DefinedValue.TRANSACTION_TYPE_CONTRIBUTION,
        Category = AttributeCategoryKey.Advanced,
        Order = 0 )]

    [TextField( "Batch Name Prefix",
        Key = AttributeKey.BatchNamePrefix,
        Description = "The batch prefix name to use when creating a new batch.",
        IsRequired = false,
        DefaultValue = "Online Giving",
        Category = AttributeCategoryKey.Advanced,
        Order = 1 )]

    [CustomDropdownListField( "Account Campus Context",
        Key = AttributeKey.AccountCampusContext,
        Description = "Should any context be applied to the Account List",
        ListSource = "-1^No Account Campus Context Filter Applied,0^Only Accounts with Current Campus Context,1^Accounts with No Campus and Current Campus Context",
        IsRequired = false,
        DefaultValue = "-1",
        Category = AttributeCategoryKey.Advanced,
        Order = 2 )]

    #endregion

    [SystemGuid.EntityTypeGuid( "a309c830-d373-4244-a8dc-7a69f9e263be" )]
    [SystemGuid.BlockTypeGuid( "ae11559b-03c0-42ce-b8b5-ce9c1027e650" )]
    [ContextAware( typeof( Campus ) )]
    public class Giving : RockBlockType
    {
        #region Constants

        /// <summary>
        /// The attribute category keys for the block.
        /// </summary>
        private static class AttributeCategoryKey
        {
            public const string PersonSettings = "Person Records";
            public const string CampusSettings = "Campus Settings";
            public const string CommunicationSettings = "Communication Settings";
            public const string Advanced = "Advanced";
        }

        /// <summary>
        /// The attribute keys for the block.
        /// </summary>
        private static class AttributeKey
        {
            public const string FinancialGateway = "FinancialGateway";
            public const string Accounts = "Accounts";
            public const string EnableACH = "EnableACH";
            public const string EnableCreditCard = "EnableCreditCard";
            public const string ConnectionStatus = "ConnectionStatus";
            public const string RecordStatus = "RecordStatus";
            public const string AddressType = "AddressType";
            public const string TransactionType = "TransactionType";
            public const string BatchNamePrefix = "BatchNamePrefix";
            public const string ReceiptEmail = "ReceiptEmail";
            public const string AllowScheduled = "AllowScheduled";
            public const string EnableFeeCoverage = "EnableFeeCoverage";
            public const string AskForCampusIfKnown = "AskForCampusIfKnown";
            public const string IncludeInactiveCampuses = "IncludeInactiveCampuses";
            public const string IncludedCampusTypes = "IncludedCampusTypes";
            public const string IncludedCampusStatuses = "IncludedCampusStatuses";
            public const string SuccessTemplate = "SuccessTemplate";
            public const string EnableMultiAccount = "EnableMultiAccount";
            public const string AccountCampusContext = "AccountCampusContext";
            public const string TransactionListPage = "TransactionListPage";
            public const string ScheduledTransactionListPage = "ScheduledTransactionListPage";
            public const string SavedAccountListPage = "SavedAccountListPage";
        }

        /// <summary>
        /// The gateways that are supported in Rock Mobile.
        /// </summary>
        [Obsolete( "We now have a setting to pick the gateway. This is invalid since there may be more than one MyWell gateway." )]
        [RockObsolete( "18.0" )]
        private static class MobileSupportedGateway
        {
            public const string MyWell = "C55F91AC-07F6-484B-B2FF-6EE7D82D7E93";
        }

        #endregion

        #region Properties

        /// <summary>
        /// Gets the MyWell gateway or returns null if it does not exist.
        /// </summary>
        protected FinancialGateway MyWellGateway
        {
            get
            {
                if ( _myWellGateway == null )
                {
                    var selectedGateway = GetAttributeValue( AttributeKey.FinancialGateway ).AsGuidOrNull();

                    if ( selectedGateway.HasValue )
                    {
                        _myWellGateway = new FinancialGatewayService( RockContext ).Get( selectedGateway.Value );
                    }
                    // Fallback: If no gateway is selected, get the hardcoded MyWell gateway for backwards compatibility.
                    else
                    {
#pragma warning disable CS0618 // Type or member is obsolete
                        _myWellGateway = new FinancialGatewayService( RockContext ).Get( MobileSupportedGateway.MyWell, false );
#pragma warning restore CS0618 // Type or member is obsolete
                    }
                }

                return _myWellGateway;
            }
        }
        private FinancialGateway _myWellGateway;

        /// <summary>
        /// Gets the financial gateway component.
        /// </summary>
        private IHostedGatewayComponent MyWellGatewayComponent
        {
            get
            {
                if ( _myWellGatewayComponent == null && MyWellGateway != null )
                {
                    _myWellGatewayComponent = MyWellGateway.GetGatewayComponent() as IHostedGatewayComponent;
                }

                return _myWellGatewayComponent;
            }
        }
        private IHostedGatewayComponent _myWellGatewayComponent;

        /// <summary>
        /// Whether or not ACH is enabled.
        /// </summary>
        protected bool EnableAch => GetAttributeValue( AttributeKey.EnableACH ).AsBoolean();

        /// <summary>
        /// Whether or not credit card is enabled.
        /// </summary>
        protected bool EnableCreditCard => GetAttributeValue( AttributeKey.EnableCreditCard ).AsBoolean();

        /// <summary>
        /// Whether or not fee coverage is enabled.
        /// </summary>
        protected bool EnableFeeCoverage => GetAttributeValue( AttributeKey.EnableFeeCoverage ).AsBoolean();

        /// <summary>
        /// Gets a list of the selected accounts. The results will be filtered to this list.
        /// </summary>
        protected List<Guid> Accounts => GetAttributeValue( AttributeKey.Accounts ).SplitDelimitedValues().AsGuidList();

        /// <summary>
        /// Whether or not multiple accounts can be selected.
        /// </summary>
        protected bool EnableMultiAccount => GetAttributeValue( AttributeKey.EnableMultiAccount ).AsBoolean();

        /// <summary>
        /// Whether or not to allow scheduled transactions.
        /// </summary>
        protected bool AllowScheduled => GetAttributeValue( AttributeKey.AllowScheduled ).AsBoolean();

        /// <summary>
        /// Gets the transaction type for the block.
        /// </summary>
        protected DefinedValueCache TransactionType => DefinedValueCache.Get( GetAttributeValue( AttributeKey.TransactionType ).AsGuidOrNull() ?? Rock.SystemGuid.DefinedValue.TRANSACTION_TYPE_CONTRIBUTION.AsGuid() );

        /// <summary>
        /// Gets the batch name prefix for the block.
        /// </summary>
        protected string BatchNamePrefix => GetAttributeValue( AttributeKey.BatchNamePrefix );

        /// <summary>
        /// Whether or not to ask for the campus if it is known.
        /// </summary>
        protected bool AskForCampusIfKnown => GetAttributeValue( AttributeKey.AskForCampusIfKnown ).AsBoolean();

        /// <summary>
        /// Whether or not to include inactive campuses.
        /// </summary>
        protected bool IncludeInactiveCampuses => GetAttributeValue( AttributeKey.IncludeInactiveCampuses ).AsBoolean();

        /// <summary>
        /// The campus types to include.
        /// </summary>
        protected List<Guid> IncludedCampusTypes => GetAttributeValue( AttributeKey.IncludedCampusTypes ).SplitDelimitedValues().AsGuidList();

        /// <summary>
        /// The campus statuses to include.
        /// </summary>
        protected List<Guid> IncludedCampusStatuses => GetAttributeValue( AttributeKey.IncludedCampusStatuses ).SplitDelimitedValues().AsGuidList();

        /// <summary>
        /// The connection status to use for new individuals.
        /// </summary>
        protected DefinedValueCache ConnectionStatus => DefinedValueCache.Get( GetAttributeValue( AttributeKey.ConnectionStatus ).AsGuidOrNull() ?? Rock.SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_PROSPECT.AsGuid() );

        /// <summary>
        /// The record status to use for new individuals.
        /// </summary>
        protected DefinedValueCache RecordStatus => DefinedValueCache.Get( GetAttributeValue( AttributeKey.RecordStatus ).AsGuidOrNull() ?? Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_PENDING.AsGuid() );

        /// <summary>
        /// The address type to use for the person's address.
        /// </summary>
        protected DefinedValueCache AddressType => DefinedValueCache.Get( GetAttributeValue( AttributeKey.AddressType ).AsGuidOrNull() ?? Rock.SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME.AsGuid() );

        /// <summary>
        /// Gets the configured receipt email system communication identifier.
        /// </summary>
        protected Guid? ReceiptEmailSystemCommunicationGuid => GetAttributeValue( AttributeKey.ReceiptEmail ).AsGuidOrNull();

        /// <summary>
        /// The success template to use.
        /// </summary>
        protected string SuccessTemplate => GetAttributeValue( AttributeKey.SuccessTemplate );

        /// <summary>
        /// Gets the account campus context value.
        /// </summary>
        protected int? AccountCampusContextFilter => GetAttributeValue( AttributeKey.AccountCampusContext ).AsIntegerOrNull();

        /// <summary>
        /// Gets the transaction list page identifier.
        /// </summary>
        protected Guid? TransactionListPageGuid => GetAttributeValue( AttributeKey.TransactionListPage ).AsGuidOrNull();

        /// <summary>
        /// Gets the scheduled transaction list page identifier.
        /// </summary>
        protected Guid? ScheduledTransactionListPageGuid => GetAttributeValue( AttributeKey.ScheduledTransactionListPage ).AsGuidOrNull();

        /// <summary>
        /// Gets the saved account list page identifier.
        /// </summary>
        protected Guid? SavedAccountListPageGuid => GetAttributeValue( AttributeKey.SavedAccountListPage ).AsGuidOrNull();

        #endregion

        #region Methods

        /// <summary>
        /// Gets the credit card fee coverage percentage.
        /// </summary>
        /// <returns></returns>
        private decimal? GetCreditCardFeeCoveragePercentage()
        {
            if ( MyWellGatewayComponent is IFeeCoverageGatewayComponent feeCoverageGatewayComponent )
            {
                return feeCoverageGatewayComponent.GetCreditCardFeeCoveragePercentage( MyWellGateway );
            }

            return null;
        }

        /// <summary>
        /// Gets the ACH fee coverage amount.
        /// </summary>
        /// <returns></returns>
        private decimal? GetACHFeeCoverageAmount()
        {
            if ( MyWellGatewayComponent is IFeeCoverageGatewayComponent feeCoverageGatewayComponent )
            {
                return feeCoverageGatewayComponent.GetACHFeeCoverageAmount( MyWellGateway );
            }

            return null;
        }

        /// <summary>
        /// Gets the allowed currency types supported by both the block and the
        /// financial gateway.
        /// </summary>
        /// <param name="enableACH">Whether or not ACH is enabled=</param>
        /// <param name="enableCreditCard">Whether or not credit card is enabled=</param>
        /// <param name="gatewayComponent">The gateway component that must support the currency types.</param>
        /// <returns>A list of <see cref="DefinedValueCache"/> objects that represent the currency types.</returns>
        private static List<DefinedValueCache> GetAllowedCurrencyTypes( bool enableACH, bool enableCreditCard, IHostedGatewayComponent gatewayComponent )
        {
            var creditCardCurrency = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.CURRENCY_TYPE_CREDIT_CARD.AsGuid() );
            var achCurrency = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.CURRENCY_TYPE_ACH.AsGuid() );
            var allowedCurrencyTypes = new List<DefinedValueCache>();

            // Conditionally enable credit card.
            if ( enableCreditCard && gatewayComponent.SupportsSavedAccount( creditCardCurrency ) )
            {
                allowedCurrencyTypes.Add( creditCardCurrency );
            }

            // Conditionally enable ACH.
            if ( enableACH && gatewayComponent.SupportsSavedAccount( achCurrency ) )
            {
                allowedCurrencyTypes.Add( achCurrency );
            }

            return allowedCurrencyTypes;
        }

        /// <summary>
        /// Gets a list of the supported frequencies for the current financial gateway.
        /// </summary>
        /// <returns></returns>
        private List<DefinedValueCache> GetSupportedFrequencies()
        {
            var supportedFrequencies = new List<DefinedValueCache>();

            if ( AllowScheduled && this.MyWellGatewayComponent != null )
            {
                supportedFrequencies = this.MyWellGatewayComponent.SupportedPaymentSchedules;

                // We want to remove the one-time frequency if it is supported.
                // In mobile, we are opting for the flow that if someone wants to
                // give a one-time gift, they will just enter the amount and give
                // with "Set up recurring" unchecked.
                var oneTimeFrequency = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_ONE_TIME );
                if ( supportedFrequencies.Where( f => f.IdKey == oneTimeFrequency.IdKey ).Any() )
                {
                    // Remove the one-time frequency.
                    supportedFrequencies = supportedFrequencies.Where( f => f.IdKey != oneTimeFrequency.IdKey ).ToList();
                }
            }

            return supportedFrequencies;
        }

        /// <summary>
        /// Retrieves the campuses that are configured for the block.
        /// </summary>
        /// <returns></returns>
        private List<CampusCache> GetConfiguredCampuses()
        {
            var campusList = CampusCache.All( this.IncludeInactiveCampuses );
            if ( IncludedCampusTypes?.Any() == true )
            {
                var includedCampusTypeIds = IncludedCampusTypes.Select( a => DefinedValueCache.GetId( a ) ).ToList();

                campusList = campusList.Where( a => a.CampusTypeValueId.HasValue && includedCampusTypeIds.Contains( a.CampusTypeValueId.Value ) ).ToList();
            }

            if ( IncludedCampusStatuses?.Any() == true )
            {
                var includedCampusStatusIds = IncludedCampusStatuses.Select( a => DefinedValueCache.GetId( a ) ).ToList();

                campusList = campusList.Where( a => a.CampusStatusValueId.HasValue && includedCampusStatusIds.Contains( a.CampusStatusValueId.Value ) ).ToList();
            }

            return campusList;
        }

        /// <summary>
        /// Gets the available accounts in chunks to prevent SQL complexity errors.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        private List<AccountItemBag> GetAvailableAccounts( RockContext rockContext )
        {
            if ( !Accounts.Any() )
            {
                // If no accounts are specified, return an empty list.
                return new List<AccountItemBag>();
            }

            var financialAccountService = new FinancialAccountService( rockContext );
            var accountList = new List<AccountItemBag>();
            var availableAccounts = financialAccountService.Queryable()
            .Where( f =>
                f.IsActive
                    && f.IsPublic.HasValue
                    && f.IsPublic.Value
                    && ( f.StartDate == null || f.StartDate <= RockDateTime.Today )
                    && ( f.EndDate == null || f.EndDate >= RockDateTime.Today ) )
            .Include( f => f.ImageBinaryFile );
            availableAccounts = availableAccounts.Where( a => Accounts.Contains( a.Guid ) );

            // Filter by the campus context if configured and there is a context campus.
            var contextCampus = RequestContext.GetContextEntity<Campus>();
            if ( contextCampus != null && AccountCampusContextFilter > -1 )
            {
                availableAccounts = availableAccounts.Where( a => ( AccountCampusContextFilter == 0 && a.CampusId == contextCampus.Id )
                    || ( AccountCampusContextFilter == 1 && ( a.CampusId == null || a.CampusId == contextCampus.Id ) ) );
            }

            availableAccounts = availableAccounts.OrderBy( f => f.Order );
            var accountIds = availableAccounts.Select( f => f.Id ).ToList();

            while ( accountIds.Any() )
            {
                // Process the accounts in chunks of 1000 to prevent any potential SQL complexity errors.
                List<int> accountIdsChunk = accountIds.Take( 1000 ).ToList();
                var accountsChunk = availableAccounts.Where( a => accountIdsChunk.Contains( a.Id ) );

                var childList = accountsChunk
                    .Where( f =>
                        f.ParentAccountId.HasValue
                        && accountIds.Contains( f.ParentAccountId.Value ) )
                    .ToList();

                // Enumerate through all active accounts that are public
                foreach ( var account in accountsChunk )
                {
                    var accountItem = new AccountItemBag
                    {
                        Id = account.Id,
                        IdKey = account.IdKey,
                        PublicName = account.PublicName,
                        ParentAccountId = account.ParentAccountId,
                        PublicDescriptionHtml = account.PublicDescription
                    };

                    if ( account.ImageBinaryFile != null )
                    {
                        accountItem.ImageSource = account.ImageBinaryFile.Url;
                    }

                    accountList.Add( accountItem );
                }

                accountIds = accountIds.Where( a => !accountIdsChunk.Contains( a ) ).ToList();
            }

            return accountList;
        }

        /// <summary>
        /// Returns a list of the saved accounts for the provided person.
        /// </summary>
        /// <returns></returns>
        private List<Common.Mobile.Blocks.Finance.Giving.SavedFinancialAccountListItemBag> GetCurrentPersonSavedAccounts()
        {
            if ( RequestContext.CurrentPerson == null )
            {
                return null;
            }

            var savedAccountClientService = new FinancialPersonSavedAccountClientService( RockContext, RequestContext.CurrentPerson );

            if ( MyWellGatewayComponent == null )
            {
                return null;
            }

            var accountOptions = new SavedFinancialAccountOptions
            {
                FinancialGatewayGuids = new List<Guid>
                {
                    MyWellGateway.Guid
                },
                CurrencyTypeGuids = GetAllowedCurrencyTypes( EnableAch, EnableCreditCard, MyWellGatewayComponent ).Select( a => a.Guid ).ToList()
            };

            return savedAccountClientService.GetSavedFinancialAccountsForPersonAsAccountListItems( RequestContext.CurrentPerson.Id, accountOptions )
                .Select( vm => new Common.Mobile.Blocks.Finance.Giving.SavedFinancialAccountListItemBag
                {
                    AccountNumberMasked = vm.AccountNumberMasked,
                    Category = vm.Category,
                    CurrencyTypeGuid = vm.CurrencyTypeGuid,
                    Description = vm.Description,
                    Image = vm.Image,
                    Text = vm.Text,
                    Value = vm.Value,
                    Guid = vm.Value.AsGuid()
                } ).ToList();
        }

        /// <summary>
        /// Gets giving data for the block. If there is a current person, their saved accounts will be included.
        /// </summary>
        /// <returns>A bag containing basic giving information.</returns>
        private GivingInfoBag GetGivingData( string scheduledTransactionId, out string errorMessage )
        {
            errorMessage = "";

            var supportedFrequencies = GetSupportedFrequencies().Select( dvc => new ListItemViewModel
            {
                Text = dvc.Value,
                Value = dvc.IdKey
            } ).ToList();

            var campuses = GetConfiguredCampuses().Select( campus => new ListItemViewModel
            {
                Text = campus.Name,
                Value = campus.Guid.ToString()
            } ).ToList();

            var givingInfo = new GivingInfoBag
            {
                Accounts = GetAvailableAccounts( RockContext ),
                SupportedFrequencies = supportedFrequencies,
                Campuses = campuses,
            };

            if ( RequestContext.CurrentPerson != null )
            {
                givingInfo.PaymentMethods = GetCurrentPersonSavedAccounts();
            }

            if ( scheduledTransactionId.IsNotNullOrWhiteSpace() )
            {
                // Load the data for the scheduled transaction, capturing any errors.
                givingInfo.ScheduledTransactionInfo = GetScheduledTransactionInfo( scheduledTransactionId, out errorMessage );

                if ( errorMessage.IsNotNullOrWhiteSpace() )
                {
                    return null;
                }
            }

            return givingInfo;
        }

        /// <summary>
        /// Returns a bag of scheduled transaction info.
        /// </summary>
        /// <param name="scheduledTransactionId">The transaction identifier.</param>
        /// <param name="errorMessage">Outputs an error message if applicable.</param>
        /// <returns>A <see cref="ScheduledTransactionInfoBag"/> or null if there's an error.</returns>
        private ScheduledTransactionInfoBag GetScheduledTransactionInfo( string scheduledTransactionId, out string errorMessage )
        {
            errorMessage = "";

            if ( scheduledTransactionId.IsNullOrWhiteSpace() )
            {
                errorMessage = "Scheduled transaction ID is required.";
                return null;
            }

            var scheduledTransactionService = new FinancialScheduledTransactionService( RockContext );
            var scheduledTransaction = scheduledTransactionService.Get( scheduledTransactionId, !this.PageCache.Layout.Site.DisablePredictableIds );

            if ( scheduledTransaction == null )
            {
                errorMessage = "Scheduled transaction not found.";
                return null;
            }

            // Ensure the scheduled transaction belongs to the current person's giving unit.
            if ( !IsAuthorizedForScheduledTransaction( scheduledTransaction ) )
            {
                errorMessage = "You are not authorized to access this scheduled transaction.";
                return null;
            }

            // Check if the scheduled transaction is inactive.
            if ( !scheduledTransaction.IsActive )
            {
                errorMessage = "This scheduled transaction is inactive.";
                return null;
            }

            List<AccountAmountSelectionBag> amountSelections = scheduledTransaction.ScheduledTransactionDetails
                .Select( detail => new AccountAmountSelectionBag
                {
                    AccountId = detail.Account.IdKey,
                    Amount = detail.Amount
                } )
                .ToList();

            return new ScheduledTransactionInfoBag
            {
                AmountSelections = amountSelections,
                NextPaymentDate = scheduledTransaction.NextPaymentDate,
                Frequency = new ListItemViewModel
                {
                    Text = scheduledTransaction.TransactionFrequencyValue?.Value,
                    Value = scheduledTransaction.TransactionFrequencyValue?.IdKey
                },
                SavedAccount = new ListItemViewModel
                {
                    // A gift paid by Apple Pay or Google Pay has no saved account,
                    // so name its currency type for the shell to show instead.
                    Text = scheduledTransaction.FinancialPaymentDetail?.FinancialPersonSavedAccount?.Name
                        ?? scheduledTransaction.FinancialPaymentDetail?.CurrencyTypeValue?.Value,
                    Value = scheduledTransaction.FinancialPaymentDetail?.FinancialPersonSavedAccount?.Guid.ToString()
                }
            };
        }

        /// <summary>
        /// Gets the transaction payment information.
        /// </summary>
        /// <param name="options">The options for the transaction.</param>
        /// <param name="person">The person processing the transaction.</param>
        /// <param name="givingAsBusiness">Whether or not the transaction is being processed for a business.</param>
        /// <param name="errorMessage">A populated error message (if one occurs).</param>
        /// <returns></returns>
        private ReferencePaymentInfo GetTxnPaymentInfo( TransactionRequestInfoBag options, Person person, bool givingAsBusiness, out string errorMessage )
        {
            ReferencePaymentInfo paymentInfo = GetPaymentInfo( options, out errorMessage );
            if ( errorMessage.IsNotNullOrWhiteSpace() )
            {
                return null;
            }
            else if ( paymentInfo == null )
            {
                errorMessage = "There was a problem creating the payment information";
                return null;
            }
            else
            {
                if ( givingAsBusiness )
                {
                    paymentInfo.BusinessName = person.LastName;
                }

                paymentInfo.FirstName = person.FirstName;
                paymentInfo.LastName = person.LastName;
            }

            if ( paymentInfo.GatewayPersonIdentifier.IsNullOrWhiteSpace() )
            {
                var financialGatewayComponent = this.MyWellGatewayComponent;

                if ( errorMessage.IsNotNullOrWhiteSpace() )
                {
                    return null;
                }

                var customerToken = financialGatewayComponent.CreateCustomerAccount( MyWellGateway, paymentInfo, out errorMessage );
                if ( errorMessage.IsNotNullOrWhiteSpace() || customerToken.IsNullOrWhiteSpace() )
                {
                    errorMessage = errorMessage.IsNotNullOrWhiteSpace() ? errorMessage : "Unknown Error";
                    return null;
                }

                paymentInfo.GatewayPersonIdentifier = customerToken;
            }

            errorMessage = string.Empty;
            return paymentInfo;
        }

        /// <summary>
        /// Gets the payment information.
        /// </summary>
        private ReferencePaymentInfo GetPaymentInfo( TransactionRequestInfoBag bag, out string errorMessage )
        {
            errorMessage = null;

            var isSavedAccount = bag.SavedAccountId.IsNotNullOrWhiteSpace();
            var paymentInfo = isSavedAccount ? GetSavedAccountReferenceInfo( bag.SavedAccountId ) : new ReferencePaymentInfo();

            if ( paymentInfo == null )
            {
                errorMessage = "The selected payment method was not found.";
                return null;
            }

            paymentInfo.Email = bag.Email;

            var commonTransactionAccountDetails = new List<FinancialTransactionDetail>();
            PopulateTransactionDetails( commonTransactionAccountDetails, bag );

            paymentInfo.Amount = commonTransactionAccountDetails.Sum( tad => tad.Amount );
            paymentInfo.AccountAllocations = commonTransactionAccountDetails
                .Select( tad => new FinancialTransactionService.AccountAllocation( tad.AccountId, tad.Amount ) )
                .ToList();

            var totalFeeCoverageAmounts = commonTransactionAccountDetails.Where( a => a.FeeCoverageAmount.HasValue ).Select( a => a.FeeCoverageAmount.Value );
            if ( totalFeeCoverageAmounts.Any() )
            {
                paymentInfo.FeeCoverageAmount = totalFeeCoverageAmounts.Sum();
            }

            paymentInfo.AdditionalParameters = bag.AdditionalParameters;

            if ( !isSavedAccount )
            {
                paymentInfo.Street1 = bag.Street1;
                paymentInfo.Street2 = bag.Street2;
                paymentInfo.City = bag.City;
                paymentInfo.State = bag.State;
                paymentInfo.PostalCode = bag.PostalCode;
                paymentInfo.Country = bag.Country;
                paymentInfo.ReferenceNumber = bag.PaymentToken;
                paymentInfo.InitialCurrencyTypeValue = DefinedValueCache.Get( bag.CurrencyTypeValue );
            }
            else
            {
                paymentInfo.AdditionalParameters.AddOrReplace( "automation", true.ToString() );
            }

            // Set the transaction type to contribution.
            paymentInfo.TransactionTypeValueId = TransactionType.Id;

            return paymentInfo;
        }

        /// <summary>
        /// Processes a transaction based on the provided information.
        /// </summary>
        /// <param name="bag">The options for this transaction.</param>
        /// <param name="errorMessage">The error message to set if an error occurs or there was an invalid configuration=</param>
        /// <returns></returns>
        private TransactionResultBag ProcessTransaction( TransactionRequestInfoBag bag, out string errorMessage )
        {
            var gateway = MyWellGatewayComponent;
            var financialGateway = MyWellGateway;

            if ( gateway == null || financialGateway == null )
            {
                errorMessage = "The financial gateway is not configured correctly.";
                return null;
            }

            // Validate the saved account before creating any person records.
            if ( bag.SavedAccountId.IsNotNullOrWhiteSpace() && GetCurrentPersonSavedAccount( bag.SavedAccountId ) == null )
            {
                errorMessage = "The selected payment method was not found.";
                return null;
            }

            // The frequency is only used when scheduled gifts are allowed, and
            // then it must be a valid transaction frequency.
            if ( AllowScheduled )
            {
                var frequency = DefinedValueCache.Get( bag.FrequencyValueId, false );

                if ( frequency == null || frequency.DefinedTypeId != DefinedTypeCache.Get( Rock.SystemGuid.DefinedType.FINANCIAL_FREQUENCY.AsGuid() )?.Id )
                {
                    errorMessage = "A valid frequency is required.";
                    return null;
                }
            }

            Person person = GetPerson( bag, true );

            if ( person == null )
            {
                errorMessage = "There was a problem creating the person information";
                return null;
            }

            if ( !person.PrimaryAliasId.HasValue )
            {
                errorMessage = "There was a problem creating the person's primary alias";
                return null;
            }

            var paymentInfo = GetTxnPaymentInfo( bag, person, false, out errorMessage );
            if ( paymentInfo == null )
            {
                return null;
            }

            PaymentSchedule schedule = GetSchedule( bag.ProcessDate, bag.FrequencyValueId );
            var mergeFields = RequestContext.GetCommonMergeFields();

            // Let the success template tell an immediate charge apart from a gift that
            // was handed to the gateway as a schedule, and know whether a receipt email
            // is actually going to be sent.
            mergeFields.Add( "IsScheduled", schedule != null );
            mergeFields.Add( "IsReceiptEmailConfigured", ReceiptEmailSystemCommunicationGuid.HasValue );

            if ( schedule != null )
            {
                schedule.PersonId = person.Id;

                var scheduledTransaction = gateway.AddScheduledPayment( financialGateway, schedule, paymentInfo, out errorMessage );
                if ( scheduledTransaction == null )
                {
                    return null;
                }

                SaveScheduledTransaction( financialGateway, gateway, person, paymentInfo, schedule, scheduledTransaction, bag );
                mergeFields.Add( "Transaction", scheduledTransaction );
            }
            else
            {
                var transaction = gateway.Charge( financialGateway, paymentInfo, out errorMessage );
                if ( transaction == null )
                {
                    return null;
                }

                SaveTransaction( financialGateway, gateway, person, paymentInfo, transaction, bag );
                mergeFields.Add( "Transaction", transaction );
            }

            return new TransactionResultBag
            {
                SuccessTemplate = SuccessTemplate.ResolveMergeFields( mergeFields )
            };
        }

        /// <summary>
        /// Saves the transaction by updating its details, associating it with a batch, and processing related operations.
        /// </summary>
        /// <param name="financialGateway">The financial gateway associated with the transaction.</param>
        /// <param name="gateway">The hosted gateway component handling the payment gateway operations.</param>
        /// <param name="person">The individual associated with the transaction.</param>
        /// <param name="paymentInfo">The payment information for the transaction.</param>
        /// <param name="transaction">The financial transaction to save.</param>
        /// <param name="options">The transaction request options containing additional details.</param>
        private void SaveTransaction( FinancialGateway financialGateway, IHostedGatewayComponent gateway, Person person, PaymentInfo paymentInfo, FinancialTransaction transaction, TransactionRequestInfoBag options )
        {
            transaction.AuthorizedPersonAliasId = person.PrimaryAliasId;
            transaction.TransactionDateTime = RockDateTime.Now;
            transaction.FinancialGatewayId = financialGateway.Id;
            transaction.TransactionTypeValueId = TransactionType.Id;

            transaction.Summary = paymentInfo.Comment1;

            if ( transaction.FinancialPaymentDetail == null )
            {
                transaction.FinancialPaymentDetail = new FinancialPaymentDetail();
            }

            transaction.FinancialPaymentDetail.SetFromPaymentInfo( paymentInfo, gateway as GatewayComponent, RockContext );

            var source = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.FINANCIAL_SOURCE_TYPE_MOBILE_APPLICATION.AsGuid() );
            transaction.SourceTypeValueId = source.Id;

            PopulateTransactionDetails( transaction.TransactionDetails, options );

            var batchService = new FinancialBatchService( RockContext );

            // Get the batch
            var batch = batchService.GetForNewTransaction( transaction, BatchNamePrefix );

            var batchChanges = new History.HistoryChangeList();
            FinancialBatchService.EvaluateNewBatchHistory( batch, batchChanges );

            transaction.LoadAttributes( RockContext );

            var financialTransactionService = new FinancialTransactionService( RockContext );

            // If this is a new Batch, SaveChanges so that we can get the Batch.Id
            if ( batch.Id == 0 )
            {
                RockContext.SaveChanges();
            }

            transaction.BatchId = batch.Id;

            // use the financialTransactionService to add the transaction instead of batch.Transactions to avoid lazy-loading the transactions already associated with the batch
            financialTransactionService.Add( transaction );

            RockContext.SaveChanges();
            transaction.SaveAttributeValues();

            batchService.IncrementControlAmount( batch.Id, transaction.TotalAmount, batchChanges );
            RockContext.SaveChanges();

            Task.Run( () => GiftWasGivenMessage.PublishTransactionEvent( transaction.Id, GiftEventTypes.GiftSuccess ) );

            HistoryService.SaveChanges(
                RockContext,
                typeof( FinancialBatch ),
                Rock.SystemGuid.Category.HISTORY_FINANCIAL_BATCH.AsGuid(),
                batch.Id,
                batchChanges
            );

            SendReceipt( transaction.Id );
        }

        /// <summary>
        /// Saves a scheduled transaction.
        /// </summary>
        /// <param name="financialGateway">The financial gateway.</param>
        /// <param name="gateway">The hosted gateway component.</param>
        /// <param name="person">The person associated with the transaction.</param>
        /// <param name="paymentInfo">The payment information for the transaction.</param>
        /// <param name="schedule">The payment schedule for the transaction.</param>
        /// <param name="scheduledTransaction">The scheduled transaction to save.</param>
        /// <param name="options">The options for the transaction.</param>
        private void SaveScheduledTransaction( FinancialGateway financialGateway, IHostedGatewayComponent gateway, Person person, PaymentInfo paymentInfo, PaymentSchedule schedule, FinancialScheduledTransaction scheduledTransaction, TransactionRequestInfoBag options )
        {
            scheduledTransaction.TransactionFrequencyValueId = schedule.TransactionFrequencyValue.Id;
            scheduledTransaction.StartDate = schedule.StartDate;
            scheduledTransaction.AuthorizedPersonAliasId = person.PrimaryAliasId.Value;
            scheduledTransaction.FinancialGatewayId = financialGateway.Id;
            scheduledTransaction.TransactionTypeValueId = TransactionType.Id;

            if ( scheduledTransaction.FinancialPaymentDetail == null )
            {
                scheduledTransaction.FinancialPaymentDetail = new FinancialPaymentDetail();
            }

            scheduledTransaction.FinancialPaymentDetail.SetFromPaymentInfo( paymentInfo, gateway as GatewayComponent, RockContext );

            var source = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.FINANCIAL_SOURCE_TYPE_MOBILE_APPLICATION.AsGuid() );
            scheduledTransaction.SourceTypeValueId = source.Id;

            PopulateTransactionDetails( scheduledTransaction.ScheduledTransactionDetails, options );

            scheduledTransaction.Summary = paymentInfo.Comment1;

            var transactionService = new FinancialScheduledTransactionService( RockContext );
            transactionService.Add( scheduledTransaction );
            RockContext.SaveChanges();

            Task.Run( () => ScheduledGiftWasModifiedMessage.PublishScheduledTransactionEvent( scheduledTransaction.Id, ScheduledGiftEventTypes.ScheduledGiftCreated ) );
        }

        /// <summary>
        /// Gets the payment schedule.
        /// </summary>
        private PaymentSchedule GetSchedule( DateTime? startDate, string frequencyIdKey )
        {
            // ProcessDate arrives bound to the host server's clock, which is not
            // necessarily the organization's time zone. Normalize it to a Rock date so
            // the comparisons below are made against a single clock.
            startDate = startDate.HasValue
                ? RockDateTime.ConvertLocalDateTimeToRockDateTime( startDate.Value ).Date
                : RockDateTime.Today;

            // Figure out if this is a one-time transaction or a future scheduled transaction
            if ( AllowScheduled )
            {
                // If a one-time gift was selected for today's date, then treat as a onetime immediate transaction (not scheduled)
                int oneTimeFrequencyId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_ONE_TIME ).Id;
                var selectedFrequency = DefinedValueCache.Get( frequencyIdKey, false );
                if ( selectedFrequency?.Id == oneTimeFrequencyId && startDate <= RockDateTime.Today )
                {
                    // one-time immediate payment
                    return null;
                }

                var schedule = new PaymentSchedule();
                schedule.TransactionFrequencyValue = selectedFrequency;
                if ( startDate.HasValue && startDate > RockDateTime.Today )
                {
                    schedule.StartDate = startDate.Value;
                }
                else
                {
                    schedule.StartDate = DateTime.MinValue;
                }

                return schedule;
            }

            return null;
        }

        /// <summary>
        /// Gets the person.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="create">if set to <c>true</c> [create].</param>
        /// <returns></returns>
        private Person GetPerson( TransactionRequestInfoBag options, bool create )
        {
            Person person = null;
            var personService = new PersonService( RockContext );

            Group familyGroup = null;

            int personId = RequestContext.CurrentPerson?.Id as int? ?? 0;

            if ( personId != 0 )
            {
                person = personService.Get( personId );
            }

            if ( create )
            {
                // If this is a nameless person, we need to make a new person record and merge it.
                Person namelessPerson = null;
                if ( person != null && person.IsNameless() )
                {
                    namelessPerson = person;
                    person = null;
                }

                if ( person == null )
                {
                    // Check to see if there's only one person with same email, first name, and last name
                    if ( options.Email.IsNotNullOrWhiteSpace() &&
                        options.FirstName.IsNotNullOrWhiteSpace() &&
                        options.LastName.IsNotNullOrWhiteSpace() )
                    {
                        // Same logic as PledgeEntry.ascx.cs
                        var personQuery = new PersonService.PersonMatchQuery( options.FirstName, options.LastName, options.Email, options.Phone?.Trim() ?? string.Empty );
                        person = personService.FindPerson( personQuery, true );
                    }

                    if ( person == null )
                    {

                        // Create Person
                        person = new Person
                        {
                            FirstName = options.FirstName,
                            LastName = options.LastName,
                            IsEmailActive = true,
                            EmailPreference = EmailPreference.EmailAllowed,
                            RecordTypeValueId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() ).Id
                        };
                        if ( ConnectionStatus != null )
                        {
                            person.ConnectionStatusValueId = ConnectionStatus.Id;
                        }

                        if ( RecordStatus != null )
                        {
                            person.RecordStatusValueId = RecordStatus.Id;
                        }

                        // Create Person/Family
                        familyGroup = PersonService.SaveNewPerson( person, RockContext, null, false );
                    }

                    if ( namelessPerson != null )
                    {
                        personService.MergeNamelessPersonToExistingPerson( namelessPerson, person );
                    }
                }
            }

            // Person should never be null at this point.
            if ( create && person != null )
            {
                if ( familyGroup == null )
                {
                    var groupLocationService = new GroupLocationService( RockContext );

                    Guid addressTypeGuid = Guid.Empty;
                    if ( AddressType == null )
                    {
                        addressTypeGuid = new Guid( Rock.SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME );
                    }
                    else
                    {
                        addressTypeGuid = AddressType.Guid;
                    }

                    var groupLocation = personService.GetFirstLocation( person.Id, DefinedValueCache.Get( addressTypeGuid ).Id );

                    if ( groupLocation?.Id != null )
                    {
                        familyGroup = groupLocationService.Queryable()
                            .Where( gl => gl.Id == groupLocation.Id )
                            .Select( gl => gl.Group )
                            .FirstOrDefault();
                    }
                    else
                    {
                        familyGroup = person.GetFamily( RockContext );
                    }
                }

                RockContext.SaveChanges();

                if ( familyGroup != null )
                {
                    GroupService.AddNewGroupAddress(
                        RockContext,
                        familyGroup,
                        AddressType.Guid.ToString(),
                        options.Street1, options.Street2, options.City, options.State, options.PostalCode, options.Country,
                        true );
                }
            }

            return person;
        }

        /// <summary>
        /// Populates the transaction details for a FinancialTransaction or ScheduledFinancialTransaction
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="transactionDetails">The transaction details.</param>
        /// <param name="options">The options.</param>
        private void PopulateTransactionDetails<T>( ICollection<T> transactionDetails, TransactionRequestInfoBag options ) where T : ITransactionDetail, new()
        {
            // Materialize into a stable order so fee distribution is deterministic.
            var selected = options.AccountAmountSelections
                .Where( kvp => kvp.Amount > 0m )
                .OrderBy( kvp => kvp.AccountId )
                .ToList();

            if ( selected.Count == 0 )
            {
                return;
            }

            var feeCoverageGatewayComponent = MyWellGatewayComponent as IFeeCoverageGatewayComponent;
            var canCoverFees = feeCoverageGatewayComponent != null && options.EnableCoverTheFees && options.FeeCoverageAmount.HasValue;
            var allocations = selected
                .Select( s =>
                {
                    // Get the account from the "AccountId" (which is likely a Guid, or less-likely, an IdKey).
                    var account = FinancialAccountCache.Get( s.AccountId, !PageCache.Layout.Site.DisablePredictableIds );

                    return new FinancialTransactionService.AccountAllocation( account.Id, s.Amount );
                } )
                .ToList();

            // The FinancialTransactionService.PopulateTransactionDetails method will handle the distribution of fee
            // coverage amounts across the accounts, so we can just pass in the total fee coverage amount and
            // let it handle the rest. It will update this in the transactionDetails collection.
            FinancialTransactionService.PopulateTransactionDetails<T>(
                transactionDetails,
                allocations,
                enableCoverTheFees: canCoverFees,
                totalFeeCoverageAmount: options.FeeCoverageAmount );
        }

        /// <summary>
        /// Gets the reference information.
        /// </summary>
        /// <param name="savedAccountId">The saved account unique identifier.</param>
        private ReferencePaymentInfo GetSavedAccountReferenceInfo( string savedAccountId )
        {
            return GetCurrentPersonSavedAccount( savedAccountId )?.GetReferencePayment();
        }

        /// <summary>
        /// Creates a gateway customer from the Apple Pay or Google Pay token
        /// in the update request and returns the payment information that
        /// moves a scheduled transaction to it. No saved account is created,
        /// the same as a new gift made with Apple Pay or Google Pay.
        /// </summary>
        /// <param name="options">The update request holding the wallet token.</param>
        /// <param name="errorMessage">The error message if the customer could not be created.</param>
        /// <returns>The payment information, or <c>null</c> if an error occurred.</returns>
        private ReferencePaymentInfo GetPlatformPaymentReferenceInfo( UpdateScheduledTransactionBag options, out string errorMessage )
        {
            var person = RequestContext.CurrentPerson;
            var currencyTypeValue = DefinedValueCache.Get( options.CurrencyTypeValue.AsGuid() );
            var isWalletCurrencyType = currencyTypeValue != null
                && ( currencyTypeValue.Guid == Rock.SystemGuid.DefinedValue.CURRENCY_TYPE_APPLE_PAY.AsGuid()
                    || currencyTypeValue.Guid == Rock.SystemGuid.DefinedValue.CURRENCY_TYPE_ANDROID_PAY.AsGuid() );

            if ( person == null || !isWalletCurrencyType )
            {
                errorMessage = "The selected payment method is not supported.";
                return null;
            }

            if ( options.PaymentToken.IsNullOrWhiteSpace() )
            {
                errorMessage = "No payment token was received from Apple Pay or Google Pay.";
                return null;
            }

            var paymentInfo = new ReferencePaymentInfo
            {
                ReferenceNumber = options.PaymentToken,
                InitialCurrencyTypeValue = currencyTypeValue,
                FirstName = person.FirstName,
                LastName = person.LastName,
                Email = options.Email.IsNotNullOrWhiteSpace() ? options.Email : person.Email,
                Street1 = options.Street1,
                Street2 = options.Street2,
                City = options.City,
                State = options.State,
                PostalCode = options.PostalCode,
                Country = options.Country,
                AdditionalParameters = options.AdditionalParameters ?? new Dictionary<string, string>(),
                TransactionTypeValueId = TransactionType.Id
            };

            var customerToken = MyWellGatewayComponent.CreateCustomerAccount( MyWellGateway, paymentInfo, out errorMessage );
            if ( errorMessage.IsNotNullOrWhiteSpace() || customerToken.IsNullOrWhiteSpace() )
            {
                errorMessage = errorMessage.IsNotNullOrWhiteSpace() ? errorMessage : "Unable to set up the selected payment method.";
                return null;
            }

            paymentInfo.GatewayPersonIdentifier = customerToken;
            errorMessage = string.Empty;

            return paymentInfo;
        }

        /// <summary>
        /// Gets the saved account if it belongs to the current person and
        /// the gateway used by this block.
        /// </summary>
        /// <param name="savedAccountId">The saved account identifier.</param>
        /// <returns>The saved account or <c>null</c> if not found or not authorized.</returns>
        private FinancialPersonSavedAccount GetCurrentPersonSavedAccount( string savedAccountId )
        {
            var currentPerson = RequestContext.CurrentPerson;

            if ( currentPerson == null || savedAccountId.IsNullOrWhiteSpace() || MyWellGateway == null )
            {
                return null;
            }

            var savedAccount = new FinancialPersonSavedAccountService( RockContext ).Get( savedAccountId, !this.PageCache.Layout.Site.DisablePredictableIds );

            if ( savedAccount == null
                || savedAccount.PersonAlias?.PersonId != currentPerson.Id
                || savedAccount.FinancialGatewayId != MyWellGateway.Id )
            {
                return null;
            }

            return savedAccount;
        }

        /// <summary>
        /// Determines whether the current person may access the given scheduled
        /// transaction. The transaction must belong to the current person's giving
        /// unit (their own GivingId, or the GivingId of a business they manage).
        /// </summary>
        /// <param name="scheduledTransaction">The scheduled transaction to check.</param>
        /// <returns><c>true</c> if the current person may access the transaction; otherwise <c>false</c>.</returns>
        private bool IsAuthorizedForScheduledTransaction( FinancialScheduledTransaction scheduledTransaction )
        {
            var currentPerson = RequestContext.CurrentPerson;
            if ( currentPerson == null )
            {
                return false;
            }

            var transactionGivingId = scheduledTransaction.AuthorizedPersonAlias?.Person?.GivingId;
            if ( transactionGivingId.IsNullOrWhiteSpace() )
            {
                return false;
            }

            var personService = new PersonService( RockContext );
            var validGivingIds = new List<string> { currentPerson.GivingId };
            validGivingIds.AddRange( personService.GetBusinesses( currentPerson.Id ).Select( b => b.GivingId ) );

            return validGivingIds.Contains( transactionGivingId );
        }

        /// <summary>
        /// Processes the account amount selections based on the campus (see <seealso cref="FinancialAccountCache.UsesCampusChildAccounts" />).
        /// </summary>
        /// <param name="options"></param>
        private List<AccountAmountSelectionBag> ProcessAccountAmountSelections( TransactionRequestInfoBag options )
        {
            CampusCache campus = null;
            if ( options.CampusId.IsNotNullOrWhiteSpace() )
            {
                campus = CampusCache.Get( options.CampusId, !this.PageCache.Layout.Site.DisablePredictableIds );
            }

            var accountAmountSelectionsList = new List<AccountAmountSelectionBag>();

            foreach ( var accountAmountSelection in options.AccountAmountSelections )
            {
                var financialAccount = FinancialAccountCache.Get( accountAmountSelection.AccountId, !this.PageCache.Layout.Site.DisablePredictableIds );

                // If they sent us an invalid account, we need to bail out
                // the entire transaction, so return null.
                // Invalid meaning it was not found in the database or they sent us an account that's not enabled
                // in block settings.
                if ( financialAccount == null || !Accounts.Contains( financialAccount.Guid ) )
                {
                    return null;
                }

                financialAccount = financialAccount.GetMappedAccountForCampus( campus );

                accountAmountSelectionsList.Add( new AccountAmountSelectionBag
                {
                    AccountId = financialAccount.IdKey,
                    Amount = accountAmountSelection.Amount
                } );
            }

            return accountAmountSelectionsList;
        }

        /// <summary>
        /// Resolves edit selections to the accounts that will receive the gift.
        /// </summary>
        internal static Dictionary<int, decimal> ResolveScheduledTransactionAccountAmounts(
            List<AccountAmountSelectionBag> amountSelections,
            ICollection<FinancialScheduledTransactionDetail> existingDetails,
            CampusCache selectedCampus,
            bool allowIntegerIdentifiers )
        {
            if ( amountSelections?.Any() != true
                || amountSelections.Any( selection => selection?.AccountId.IsNotNullOrWhiteSpace() != true ) )
            {
                return null;
            }

            var selections = amountSelections
                .Select( selection => new
                {
                    Account = FinancialAccountCache.Get( selection.AccountId, allowIntegerIdentifiers ),
                    selection.Amount
                } )
                .ToList();
            if ( selections.Any( selection => selection.Account == null ) )
            {
                return null;
            }

            var selectedAccountIds = new HashSet<int>( selections.Select( selection => selection.Account.Id ) );
            var existingAccountIds = new HashSet<int>( existingDetails.Select( detail => detail.AccountId ) );
            var existingAccounts = existingAccountIds.Select( id => FinancialAccountCache.Get( id ) ).Where( account => account != null ).ToList();
            var existingCampusIds = existingAccounts.Where( account => account.CampusId.HasValue )
                .Select( account => account.CampusId.Value )
                .Distinct()
                .ToList();
            var campus = selectedCampus ?? ( existingCampusIds.Count == 1 ? CampusCache.Get( existingCampusIds[0] ) : null );

            // Older clients can submit the displayed parent key for a saved child. A child
            // submitted by its own key already has an explicit allocation.
            var existingChildrenByParent = existingAccounts
                .Where( account => account.CampusId.HasValue
                    && ( selectedCampus == null || account.CampusId == selectedCampus.Id )
                    && !selectedAccountIds.Contains( account.Id ) )
                .ToLookup( account => account.ParentAccountId );

            var accountAmounts = new Dictionary<int, decimal>();
            foreach ( var selection in selections )
            {
                var account = selection.Account;
                if ( account.UsesCampusChildAccounts && ( selectedCampus != null || !existingAccountIds.Contains( account.Id ) ) )
                {
                    var existingChildren = existingChildrenByParent[account.Id].Take( 2 ).ToList();
                    if ( selectedCampus == null && existingChildren.Count > 1 )
                    {
                        // A parent alone cannot identify which saved child the user selected.
                        return null;
                    }

                    account = existingChildren.Count == 1 ? existingChildren[0] : account.GetMappedAccountForCampus( campus );
                }

                accountAmounts.TryGetValue( account.Id, out var amount );
                accountAmounts[account.Id] = amount + selection.Amount;
            }

            return accountAmounts;
        }

        /// <summary>
        /// Sends the receipt for the transaction.
        /// </summary>
        /// <param name="transactionId">The processed transaction.</param>
        private void SendReceipt( int transactionId )
        {
            if ( ReceiptEmailSystemCommunicationGuid != null )
            {
                // Queue a bus message to send receipts
                var sendPaymentReceiptsTask = new ProcessSendPaymentReceiptEmails.Message
                {
                    SystemEmailGuid = ReceiptEmailSystemCommunicationGuid.Value,
                    TransactionId = transactionId
                };

                sendPaymentReceiptsTask.Send();
            }
        }

        /// <summary>
        /// Deletes the scheduled transaction.
        /// </summary>
        /// <param name="key">The scheduled transaction identifier.</param>
        /// <param name="errorMessage"></param>
        protected bool DeleteScheduledTransaction( string key, out string errorMessage )
        {
            FinancialScheduledTransactionService financialScheduledTransactionService = new FinancialScheduledTransactionService( RockContext );
            var scheduledTransaction = financialScheduledTransactionService.Get( key, !PageCache.Layout.Site.DisablePredictableIds );

            if ( scheduledTransaction == null )
            {
                errorMessage = "Could not find the scheduled transaction.";
                return false;
            }

            if ( !IsAuthorizedForScheduledTransaction( scheduledTransaction ) )
            {
                errorMessage = "You are not authorized to delete this scheduled transaction.";
                return false;
            }

            scheduledTransaction.FinancialGateway.LoadAttributes( RockContext );

            if ( financialScheduledTransactionService.Cancel( scheduledTransaction, out errorMessage ) )
            {
                try
                {
                    financialScheduledTransactionService.GetStatus( scheduledTransaction, out errorMessage );
                }
                catch
                {
                    // ignore
                }

                RockContext.SaveChanges();
                return true;
            }
            else
            {
                return false;
            }
        }

        /// <summary>
        /// Gets whether or not apple pay is enabled on the mywell gateway.
        /// </summary>
        /// <returns></returns>
        private bool GetIsApplePayEnabled()
        {
            return MyWellGateway?.GetAttributeValue( "ApplePay" ).Equals( "Yes" ) ?? false;
        }

        /// <summary>
        /// Gets whether or not google pay is enabled on the mywell gateway.
        /// </summary>
        /// <returns></returns>
        private bool GetIsGooglePayEnabled()
        {
            return MyWellGateway?.GetAttributeValue( "GooglePay" ).Equals( "Yes" ) ?? false;
        }

        #endregion

        #region IRockMobileBlockType

        /// <inheritdoc />
        public override object GetMobileConfigurationValues()
        {
            return new
            {
                EnableFeeCoverage = EnableFeeCoverage,
                EnableMultiAccount = EnableMultiAccount,
                EnableAch = EnableAch,
                EnableCreditCard = EnableCreditCard,
                AllowScheduled = AllowScheduled,
                CreditCardFeeCoveragePercentage = GetCreditCardFeeCoveragePercentage(),
                ACHFeeCoverageAmount = GetACHFeeCoverageAmount(),
                AskForCampusIfKnown = AskForCampusIfKnown,
                TransactionListPageGuid = TransactionListPageGuid,
                ScheduledTransactionListPageGuid = ScheduledTransactionListPageGuid,
                SavedAccountListPageGuid = SavedAccountListPageGuid,

                // Since this block only supports the MyWell gateway, we can fetch the public key
                // from the gateway attributes safely.
                PublicKey = MyWellGateway?.GetAttributeValue( "PublicApiKey" ),
                IsApplePayEnabled = GetIsApplePayEnabled(),
                IsGooglePayEnabled = GetIsGooglePayEnabled()
            };
        }

        #endregion

        #region Block Actions

        /// <summary>
        /// Gets the initial data for the block.
        /// </summary>
        /// <returns></returns>
        [BlockAction]
        public BlockActionResult GetInitialData( GetGivingInfoOptionsBag options )
        {
            if ( MyWellGateway == null )
            {
                return ActionBadRequest( "The Giving block is only compatible with the MyWell gateway." );
            }

            var givingData = GetGivingData( options.ScheduledTransactionId, out string errorMessage );

            if ( givingData == null && errorMessage.IsNotNullOrWhiteSpace() )
            {
                return ActionBadRequest( errorMessage );
            }

            return ActionOk( givingData );
        }

        /// <summary>
        /// Gets the saved payment methods for the current person.
        /// </summary>
        /// <returns></returns>
        [BlockAction]
        public BlockActionResult GetPaymentMethods()
        {
            return ActionOk( GetCurrentPersonSavedAccounts() );
        }

        /// <summary>
        /// Adds a new payment method for the current person.
        /// </summary>
        /// <param name="options">The options to add the new payment method with.</param>
        /// <returns></returns>
        [BlockAction]
        public BlockActionResult AddSavedAccountFromToken( SavedAccountTokenBag options )
        {
            if ( RequestContext.CurrentPerson == null )
            {
                return ActionBadRequest( "You must be logged in to add a payment method." );
            }

            if ( options == null || options.Token.IsNullOrWhiteSpace() || options.CurrencyTypeValueId.IsNullOrWhiteSpace() )
            {
                return ActionBadRequest( "Invalid request. Token and Currency Type are required parameters." );
            }

            var financialPersonSavedAccountService = new FinancialPersonSavedAccountService( RockContext );

            var savedAccount = financialPersonSavedAccountService.CreateAccountFromToken( MyWellGateway, options, RequestContext.CurrentPerson, TransactionType.Id, out var errorMessage );

            if ( savedAccount == null )
            {
                return ActionBadRequest( errorMessage );
            }

            return ActionOk( savedAccount.Guid );
        }

        /// <summary>
        /// Processes a transaction from the client.
        /// </summary>
        /// <param name="options"></param>
        /// <returns></returns>
        [BlockAction]
        public BlockActionResult ProcessTransaction( TransactionRequestInfoBag options )
        {
            var accountsAndAmounts = ProcessAccountAmountSelections( options );

            if( accountsAndAmounts == null || accountsAndAmounts.Count == 0 )
            {
                return ActionBadRequest( "There was an error processing your transaction. An invalid or no valid financial account was provided." );
            }

            options.AccountAmountSelections = accountsAndAmounts;

            var transactionResult = ProcessTransaction( options, out var errorMessage );

            if ( errorMessage.IsNotNullOrWhiteSpace() )
            {
                return ActionBadRequest( errorMessage );
            }

            return ActionOk( transactionResult );
        }

        /// <summary>
        /// Updates a scheduled transaction.
        /// </summary>
        /// <param name="options">The options to update the scheduled transaction with.</param>
        /// <returns>The result of the update.</returns>
        public BlockActionResult UpdateScheduledTransaction( UpdateScheduledTransactionBag options )
        {
            return UpdateScheduledTransaction( options, null );
        }

        /// <summary>
        /// Updates a scheduled transaction.
        /// </summary>
        /// <param name="options">The options to update the scheduled transaction with.</param>
        /// <param name="campusId">The campus selected for the edited gift, if supplied by the client.</param>
        /// <returns></returns>
        /// <exception cref="Exception"></exception>
        [BlockAction]
        public BlockActionResult UpdateScheduledTransaction( UpdateScheduledTransactionBag options, string campusId = null )
        {
            if ( options == null || options.ScheduledTransactionId.IsNullOrWhiteSpace() )
            {
                return ActionBadRequest( "Scheduled Transaction Id is required." );
            }

            if ( MyWellGatewayComponent == null )
            {
                return ActionBadRequest( "The Giving block is only compatible with the MyWell gateway." );
            }

            var scheduledTransaction = new FinancialScheduledTransactionService( RockContext ).Get( options.ScheduledTransactionId, !this.PageCache.Layout.Site.DisablePredictableIds );
            if ( scheduledTransaction == null )
            {
                return ActionNotFound( "Scheduled transaction not found." );
            }

            if ( !IsAuthorizedForScheduledTransaction( scheduledTransaction ) )
            {
                return ActionUnauthorized( "You are not authorized to update this scheduled transaction." );
            }

            var allowIntegerIdentifiers = !this.PageCache.Layout.Site.DisablePredictableIds;
            CampusCache selectedCampus = null;
            if ( campusId.IsNotNullOrWhiteSpace() )
            {
                selectedCampus = CampusCache.Get( campusId, allowIntegerIdentifiers );
                if ( selectedCampus == null )
                {
                    return ActionBadRequest( "The selected campus was not found." );
                }
            }

            var accountAmounts = ResolveScheduledTransactionAccountAmounts(
                options.AmountSelections, scheduledTransaction.ScheduledTransactionDetails, selectedCampus, allowIntegerIdentifiers );
            if ( accountAmounts == null )
            {
                return ActionBadRequest( "The selected financial accounts could not be resolved." );
            }

            var financialScheduledTransactionDetailService = new FinancialScheduledTransactionDetailService( RockContext );

            string errorMessage;

            /*
                11/16/2026 - PS

                A schedule paid by Apple Pay or Google Pay has no saved account,
                so the shell has nothing to select for it. No selection (null,
                or the empty Guid older shells send) now keeps the current
                method instead of throwing, and a wallet token switches the
                schedule to the wallet.

                The shell sends a saved account's Guid, which never equals the
                IdKey below, so re-selecting the schedule's own card has always
                gone through the saved account path. That is left as is because
                it is the path every card edit has used since 19.1.

                Reason: Let the mobile shell keep or switch the payment method,
                including to Apple Pay or Google Pay.
            */
            var currentSavedAccount = scheduledTransaction.FinancialPaymentDetail?.FinancialPersonSavedAccount;
            var isSavedAccountSelected = options.SavedAccountId.IsNotNullOrWhiteSpace() && options.SavedAccountId.AsGuidOrNull() != Guid.Empty;
            var isCurrentSavedAccountSelected = currentSavedAccount != null && options.SavedAccountId == currentSavedAccount.IdKey;

            // A wallet request with no token must fail in the helper below
            // instead of falling through to "keep the current method", which
            // would report success without switching anything.
            var usePlatformPayment = options.PaymentToken.IsNotNullOrWhiteSpace() || options.CurrencyTypeValue.IsNotNullOrWhiteSpace();
            var useExistingPaymentMethod = !usePlatformPayment && ( !isSavedAccountSelected || isCurrentSavedAccountSelected );

            ReferencePaymentInfo referencePaymentInfo;

            if ( usePlatformPayment )
            {
                referencePaymentInfo = GetPlatformPaymentReferenceInfo( options, out errorMessage );
                if ( referencePaymentInfo == null )
                {
                    return ActionBadRequest( errorMessage );
                }
            }
            else if ( useExistingPaymentMethod )
            {
                if ( scheduledTransaction.FinancialPaymentDetail == null )
                {
                    return ActionBadRequest( "Please select a payment method." );
                }

                // use save payment method as original transaction
                referencePaymentInfo = new ReferencePaymentInfo
                {
                    GatewayPersonIdentifier = scheduledTransaction.FinancialPaymentDetail.GatewayPersonIdentifier,
                    FinancialPersonSavedAccountId = scheduledTransaction.FinancialPaymentDetail.FinancialPersonSavedAccountId,
                    ReferenceNumber = MyWellGatewayComponent.GetReferenceNumber( scheduledTransaction, out errorMessage )
                };
            }
            else
            {
                var savedAccount = GetCurrentPersonSavedAccount( options.SavedAccountId );
                if ( savedAccount == null )
                {
                    return ActionBadRequest( "The selected payment method was not found." );
                }

                referencePaymentInfo = savedAccount.GetReferencePayment();
            }

            referencePaymentInfo.Amount = accountAmounts.Values.Sum();

            /*
                06/03/2026 - NA

                We pass allowIntegerIdentifier: true (rather than the !DisablePredictableIds
                pattern used elsewhere in this file) because AccountAllocations is internal
                data flowing from the client through Rock to the gateway. The integer
                AccountId is required by the gateway regardless of whether the site has
                disabled predictable IDs in its user-facing surfaces, and a non-Vue caller
                (REST, automation, integration test) might legitimately send an integer
                here. Rejecting it would silently produce a bogus AccountId of 0 in the
                allocation list.

                Reason: Payment Gateways can use the FinancialAccount.Id.
            */
            referencePaymentInfo.AccountAllocations = options.AmountSelections
                .Select( a => new FinancialTransactionService.AccountAllocation(
                    FinancialAccountCache.Get( a.AccountId, allowIntegerIdentifier: true )?.Id ?? 0,
                    a.Amount ) )
                .ToList();

            // Update the transaction frequency with the new value.
            scheduledTransaction.TransactionFrequencyValueId = DefinedValueCache.Get( options.FrequencyValueId, !this.PageCache.Layout.Site.DisablePredictableIds )?.Id
                ?? scheduledTransaction.TransactionFrequencyValueId;

            // NextProcessDate arrives bound to the host server's clock, the same as
            // ProcessDate in GetSchedule, so normalize it to a Rock date before storing it.
            scheduledTransaction.StartDate = RockDateTime.ConvertLocalDateTimeToRockDateTime( options.NextProcessDate ).Date;

            // If we are using the existing payment method, DO NOT clear out the FinancialPaymentDetail record.
            if ( !useExistingPaymentMethod )
            {
                scheduledTransaction.FinancialPaymentDetail.ClearPaymentInfo();
            }

            var updated = MyWellGatewayComponent.UpdateScheduledPayment( scheduledTransaction, referencePaymentInfo, out errorMessage );
            if ( !updated )
            {
                return ActionBadRequest( errorMessage ?? "Unable to update the scheduled payment." );
            }

            scheduledTransaction.FinancialPaymentDetail.SetFromPaymentInfo( referencePaymentInfo, this.MyWellGatewayComponent as GatewayComponent, RockContext );

            foreach ( var detail in scheduledTransaction.ScheduledTransactionDetails.ToList() )
            {
                if ( accountAmounts.TryGetValue( detail.AccountId, out var amount ) )
                {
                    detail.Amount = amount;
                    accountAmounts.Remove( detail.AccountId );
                }
                else
                {
                    scheduledTransaction.ScheduledTransactionDetails.Remove( detail );
                    financialScheduledTransactionDetailService.Delete( detail );
                }
            }

            foreach ( var accountAmount in accountAmounts )
            {
                scheduledTransaction.ScheduledTransactionDetails.Add( new FinancialScheduledTransactionDetail
                {
                    AccountId = accountAmount.Key,
                    Amount = accountAmount.Value
                } );
            }

            RockContext.SaveChanges();
            Task.Run( () => ScheduledGiftWasModifiedMessage.PublishScheduledTransactionEvent( scheduledTransaction.Id, ScheduledGiftEventTypes.ScheduledGiftUpdated ) );

            return ActionOk();
        }

        /// <summary>
        /// Deletes a scheduled transaction.
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        [BlockAction]
        public BlockActionResult DeleteScheduledTransaction( string key )
        {
            if ( !DeleteScheduledTransaction( key, out var errorMessage ) )
            {
                return ActionBadRequest( errorMessage.IsNotNullOrWhiteSpace() ? errorMessage : "Failed to delete scheduled transaction." );
            }

            return ActionOk();
        }

        #endregion

        #region Default Templates

        /// <summary>
        /// The default template that is used for the <see cref="SuccessTemplate"/> property."/>
        /// </summary>
        private const string DefaultSuccessTemplate = @"<Grid>
    <StackLayout HorizontalOptions=""Center""
        StyleClass=""mt-48, px-24""
        Spacing=""24"">
        <Rock:Icon IconClass=""circle-check""
            IconFamily=""TablerIcons""
            StyleClass=""text-success-strong""
            FontSize=""80""
            HorizontalOptions=""Center"" />

        <Label Text=""Thank you for your generosity!""
            HorizontalTextAlignment=""Center""
            HorizontalOptions=""Center""
            StyleClass=""title1, text-interface-strongest, bold"" />

        <StackLayout Spacing=""8"">
            <Label Text=""Your gift of {{ Transaction.TotalAmount | FormatAsCurrency }} has been received.""
                HorizontalTextAlignment=""Center""
                HorizontalOptions=""Center""
                StyleClass=""text-interface-strong, body"" />

            {% if IsReceiptEmailConfigured == true and IsScheduled == false %}
                <Label Text=""We sent a confirmation email to {{ Transaction.AuthorizedPersonAlias.Person.Email }}.""
                    HorizontalTextAlignment=""Center""
                    HorizontalOptions=""Center""
                    StyleClass=""text-interface-medium, body"" />
            {% endif %}
        </StackLayout>
    </StackLayout>
</Grid>";

        #endregion
    }
}
#endif
