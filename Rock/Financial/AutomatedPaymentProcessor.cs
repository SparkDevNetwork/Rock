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
using System.Data.Entity;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

using Microsoft.Extensions.Logging;

using Rock.Data;
using Rock.Logging;
using Rock.Model;
using Rock.Web.Cache;

namespace Rock.Financial
{
    /// <summary>
    /// This class handles charging and then storing a payment. Payments must be made through a gateway
    /// supporting automated charging. Payments must be made for an existing person with a saved account.
    /// Use a new instance of this class for every payment.
    ///
    /// There are three modes that this operates under:
    ///
    /// 1. Charging a payment immediately (most common)
    /// 2. "Dry-run" a payment that will be made in the future (probably from text-to-give)
    /// 3. Charging a "future payment" that originated from mode 2.
    ///
    /// </summary>
    [RockLoggingCategory]
    public class AutomatedPaymentProcessor
    {
        #region Keys

        /// <summary>
        /// Commonly used keys within the transaction metadata
        /// </summary>
        public static class MetadataKey
        {
            /// <summary>
            /// The description
            /// </summary>
            public const string Description = "description";

            /// <summary>
            /// The idempotency key
            /// </summary>
            public const string IdempotencyKey = "idempotency_key";

            /// <summary>
            /// The giving system
            /// </summary>
            public const string GivingSystem = "giving_system";

            /// <summary>
            /// The transaction unique identifier
            /// </summary>
            public const string TransactionGuid = "transaction_guid";
        }

        #endregion Keys

        #region Instance Properties

        // Constructor params
        private RockContext _rockContext;
        private AutomatedPaymentArgs _automatedPaymentArgs;
        private int? _currentPersonAliasId;
        private bool _enableDuplicateChecking;
        private bool _enableScheduleAdherenceProtection;
        private FinancialTransaction _futureTransaction;

        // Declared services
        private PersonAliasService _personAliasService;
        private FinancialGatewayService _financialGatewayService;
        private FinancialAccountService _financialAccountService;
        private FinancialPersonSavedAccountService _financialPersonSavedAccountService;
        private FinancialBatchService _financialBatchService;
        private FinancialTransactionService _financialTransactionService;
        private FinancialScheduledTransactionService _financialScheduledTransactionService;

        // Loaded entities
        private Person _authorizedPerson;
        private FinancialGateway _financialGateway;
        private GatewayComponent _automatedGatewayComponent;
        private Dictionary<int, FinancialAccount> _financialAccounts;
        private FinancialPersonSavedAccount _financialPersonSavedAccount;
        private ReferencePaymentInfo _referencePaymentInfo;
        private DefinedValueCache _transactionType;
        private DefinedValueCache _financialSource;
        private FinancialScheduledTransaction _financialScheduledTransaction;
        private int? _currentNumberOfPaymentsForSchedule;

        // Results
        private Payment _payment;

        /// <summary>
        /// The logger for this instance.
        /// </summary>
        private ILogger _logger;

        /// <summary>
        /// Gets the logger for this instance.
        /// </summary>
        /// <value>The logger for this instance.</value>
        protected ILogger Logger
        {
            get
            {
                if ( _logger == null )
                {
                    _logger = RockLogger.LoggerFactory.CreateLogger( GetType().FullName );
                }

                return _logger;
            }
        }

        #endregion Instance Properties

        #region Constructors

        /// <summary>
        /// Create a new payment processor to handle a single automated payment.
        /// </summary>
        /// <param name="currentPersonAliasId">The current user's person alias ID. Possibly the REST user.</param>
        /// <param name="automatedPaymentArgs">The arguments describing how to charge the payment and store the resulting transaction</param>
        /// <param name="rockContext">The context to use for loading and saving entities</param>
        /// <param name="enableDuplicateChecking">If false, the payment will be charged even if there is a similar transaction for the same person
        /// within a short time period.</param>
        /// <param name="enableScheduleAdherenceProtection">If false and a schedule is indicated in the args, the payment will be charged even if
        /// the schedule has already been processed according to it's frequency.</param>
        public AutomatedPaymentProcessor( int? currentPersonAliasId, AutomatedPaymentArgs automatedPaymentArgs, RockContext rockContext, bool enableDuplicateChecking = true, bool enableScheduleAdherenceProtection = true )
        {
            _rockContext = rockContext;
            _automatedPaymentArgs = automatedPaymentArgs;
            _currentPersonAliasId = currentPersonAliasId;
            _enableDuplicateChecking = enableDuplicateChecking;
            _enableScheduleAdherenceProtection = enableScheduleAdherenceProtection;
            _futureTransaction = null;

            _personAliasService = new PersonAliasService( _rockContext );
            _financialGatewayService = new FinancialGatewayService( _rockContext );
            _financialAccountService = new FinancialAccountService( _rockContext );
            _financialPersonSavedAccountService = new FinancialPersonSavedAccountService( _rockContext );
            _financialBatchService = new FinancialBatchService( _rockContext );
            _financialTransactionService = new FinancialTransactionService( _rockContext );
            _financialScheduledTransactionService = new FinancialScheduledTransactionService( _rockContext );

            _payment = null;
        }

        /// <summary>
        /// Create a new payment processor to handle a single automated payment from a future transaction (probably generated from text-to-give).
        /// </summary>
        /// <param name="futureTransaction">The transaction with a FutureProcessingDateTime</param>
        /// <param name="rockContext">The context to use for loading and saving entities</param>
        public AutomatedPaymentProcessor( FinancialTransaction futureTransaction, RockContext rockContext )
        {
            _rockContext = rockContext;
            _automatedPaymentArgs = null;
            _currentPersonAliasId = futureTransaction.CreatedByPersonAliasId;
            _futureTransaction = futureTransaction;

            // The job charging these future transactions could have a variable run frequency and be charging a days worth at a time, so the duplicate
            // checking could very easily provide false positives. Therefore, we rely on the "dry-run" to have previously validated
            _enableDuplicateChecking = false; // These future transactions should have already had a "dry-run" and been validated.
            _enableScheduleAdherenceProtection = false; // These future transactions should have already had a "dry-run" and been validated

            _personAliasService = new PersonAliasService( _rockContext );
            _financialGatewayService = new FinancialGatewayService( _rockContext );
            _financialAccountService = new FinancialAccountService( _rockContext );
            _financialPersonSavedAccountService = new FinancialPersonSavedAccountService( _rockContext );
            _financialBatchService = new FinancialBatchService( rockContext );
            _financialTransactionService = new FinancialTransactionService( _rockContext );
            _financialScheduledTransactionService = new FinancialScheduledTransactionService( _rockContext );

            _payment = null;

            CopyFutureTransactionToArgs();
        }

        #endregion Constructors

        #region Public Methods

        /// <summary>
        /// Gets a value indicating whether <see cref="ProcessCharge(out string)"/> charged
        /// the payment through the gateway but could not save the transaction to the database.
        /// When <c>true</c>, the payment must not be charged again.
        /// </summary>
        internal bool IsChargedButNotRecorded { get; private set; }

        /// <summary>
        /// Allow access to the automated gateway's most recent exception property.
        /// </summary>
        /// <returns></returns>
        public Exception GetMostRecentException()
        {
            if ( _automatedGatewayComponent == null )
            {
                return null;
            }

            var castedComponent = _automatedGatewayComponent as IAutomatedGatewayComponent;

            if ( castedComponent == null )
            {
                return null;
            }

            return castedComponent.MostRecentException;
        }

        /// <summary>
        /// Validates that the args do not seem to be a repeat charge on the same person in a short timeframe.
        /// Entities are loaded from supplied IDs where applicable to ensure existence and a valid state.
        /// </summary>
        /// <param name="errorMessage">Will be set to empty string if charge does not seem repeated. Otherwise a message will be set indicating the problem.</param>
        /// <returns>True if the charge is a repeat. False otherwise.</returns>
        public bool IsRepeatCharge( out string errorMessage )
        {
            errorMessage = string.Empty;

            if ( !_enableDuplicateChecking )
            {
                return false;
            }

            // Since an instance of this class should be used per transaction, and because the args cannot be changed after the
            // instantiation, we can "cache" the result of this function. This function is public so other code can call it explicitly,
            // and it is also called during the actual charge method, which means it is very likely to be called multiple times.
            if ( _isRepeatCharge.HasValue )
            {
                errorMessage = _isRepeatChargeErrorMessage;
                return _isRepeatCharge.Value;
            }

            LoadEntities();

            // Get all the person aliases in the giving group
            var personAliasIdQuery = _personAliasService.Queryable()
                .AsNoTracking()
                .Where( a => a.Person.GivingId == _authorizedPerson.GivingId )
                .Select( a => a.Id );

            // Check to see if a transaction exists for the person aliases within the last 5 minutes. This should help eliminate accidental repeat charges.
            var minDateTime = RockDateTime.Now.AddMinutes( -5 );
            var recentTransactionQuery = _financialTransactionService.Queryable()
                .AsNoTracking()
                .Include( t => t.TransactionDetails )
                .Where( t =>
                    // Check for transactions in the giving group
                    t.AuthorizedPersonAliasId.HasValue && personAliasIdQuery.Contains( t.AuthorizedPersonAliasId.Value ) &&
                    // Check for recent transactions
                    ( t.TransactionDateTime >= minDateTime || t.FutureProcessingDateTime >= minDateTime ) )
                .ToList();

            // Look for a recent transaction that has the same account/amount combinations
            var repeatTransaction = recentTransactionQuery.FirstOrDefault( t => t.TransactionDetails.All( d =>
                _automatedPaymentArgs.AutomatedPaymentDetails.Any( ad =>
                    ad.AccountId == d.AccountId &&
                    ad.Amount == d.Amount ) ) );

            if ( repeatTransaction != null )
            {
                errorMessage = string.Format( "Found a likely repeat charge. Check transaction id: {0}. Toggle EnableDuplicateChecking to disable this protection.", repeatTransaction.Id );
                _isRepeatCharge = true;
            }
            else
            {
                _isRepeatCharge = false;
            }

            _isRepeatChargeErrorMessage = errorMessage;
            return _isRepeatCharge.Value;
        }
        private bool? _isRepeatCharge = null;
        private string _isRepeatChargeErrorMessage = null;

        /// <summary>
        /// Validates that the frequency of the scheduled transaction appears to be adhered to
        /// </summary>
        /// <param name="errorMessage">Will be set to empty string if charge appears to follow the schedule frequency. Otherwise a message will be set indicating the problem.</param>
        /// <returns>True if the charge appears to follow the schedule. False otherwise</returns>
        public bool IsAccordingToSchedule( out string errorMessage )
        {
            errorMessage = string.Empty;

            if ( !_enableScheduleAdherenceProtection || !_automatedPaymentArgs.ScheduledTransactionId.HasValue )
            {
                return true;
            }

            // Since an instance of this class should be used per transaction, and because the args cannot be changed after the
            // instantiation, we can "cache" the result of this function. This function is public so other code can call it explicitly,
            // and it is also called during the actual charge method, which means it is very likely to be called multiple times.
            if ( _isAccordingToSchedule.HasValue )
            {
                errorMessage = _isAccordingToScheduleErrorMessage;
                return _isAccordingToSchedule.Value;
            }

            LoadEntities();
            var instructionsToIgnore = "Toggle EnableScheduleAdherenceProtection to disable this protection.";

            if ( _financialScheduledTransaction == null )
            {
                errorMessage = string.Format( "The scheduled transaction did not resolve. {0}", instructionsToIgnore );
                _isAccordingToScheduleErrorMessage = errorMessage;
                _isAccordingToSchedule = false;
                return _isAccordingToSchedule.Value;
            }

            // Allow a 1 day margin of error since this is not meant to be restrictive (just prevent big errors)
            var yesterday = RockDateTime.Now.AddDays( -1 );
            var tomorrow = RockDateTime.Now.AddDays( 1 );

            if ( tomorrow < _financialScheduledTransaction.StartDate )
            {
                errorMessage = string.Format( "The schedule start date is in the future. {0}", instructionsToIgnore );
                _isAccordingToScheduleErrorMessage = errorMessage;
                _isAccordingToSchedule = false;
                return _isAccordingToSchedule.Value;
            }

            if ( _financialScheduledTransaction.EndDate.HasValue && yesterday > _financialScheduledTransaction.EndDate )
            {
                errorMessage = string.Format( "The schedule end date is in the past. {0}", instructionsToIgnore );
                _isAccordingToScheduleErrorMessage = errorMessage;
                _isAccordingToSchedule = false;
                return _isAccordingToSchedule.Value;
            }

            if ( _financialScheduledTransaction.NumberOfPayments.HasValue )
            {
                if ( !_currentNumberOfPaymentsForSchedule.HasValue )
                {
                    _currentNumberOfPaymentsForSchedule = _financialTransactionService.Queryable()
                        .AsNoTracking()
                        .Count( t => t.ScheduledTransactionId == _financialScheduledTransaction.Id );
                }

                if ( _currentNumberOfPaymentsForSchedule.Value >= _financialScheduledTransaction.NumberOfPayments.Value )
                {
                    errorMessage = string.Format( "The scheduled transaction already has the maximum number of occurrences. {0}", instructionsToIgnore );
                    _isAccordingToScheduleErrorMessage = errorMessage;
                    _isAccordingToSchedule = false;
                    return _isAccordingToSchedule.Value;
                }
            }

            // The idea here is to provide protection but not be overly restrictive.
            // Given requirement example: for a weekly schedule, check if there was a transaction in the last 3 days
            // From that example I derived the 40% accuracy factor
            var minDateTime = RockDateTime.Now;
            var accuracyFactor = 0.4d;

            // I used 28 for the number of days in a month to keep calculations simple since that is the smallest month
            // I used AddDays since it accepts doubles
            switch ( _financialScheduledTransaction.TransactionFrequencyValue.Guid.ToString().ToUpper() )
            {
                case SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_ONE_TIME:
                    minDateTime = DateTime.MinValue;
                    break;
                case SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_WEEKLY:
                    minDateTime = minDateTime.AddDays( -7 * accuracyFactor );
                    break;
                case SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_BIWEEKLY:
                case SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_TWICEMONTHLY:
                    minDateTime = minDateTime.AddDays( -14 * accuracyFactor );
                    break;
                case SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_MONTHLY:
                    minDateTime = minDateTime.AddDays( -1 * accuracyFactor );
                    break;
                case SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_QUARTERLY:
                    minDateTime = minDateTime.AddDays( -3 * 28 * accuracyFactor );
                    break;
                case SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_TWICEYEARLY:
                    minDateTime = minDateTime.AddDays( -6 * 28 * accuracyFactor );
                    break;
                case SystemGuid.DefinedValue.TRANSACTION_FREQUENCY_YEARLY:
                    minDateTime = minDateTime.AddDays( -364 * accuracyFactor );
                    break;
                default:
                    errorMessage = string.Format(
                        "The scheduled transaction frequency ID is not valid: {0}. {1}",
                        _financialScheduledTransaction.TransactionFrequencyValueId,
                        instructionsToIgnore );
                    _isAccordingToScheduleErrorMessage = errorMessage;
                    _isAccordingToSchedule = false;
                    return _isAccordingToSchedule.Value;
            }

            var previousOccurrenceTransaction = _financialTransactionService.Queryable()
                .AsNoTracking()
                .Where( t => t.ScheduledTransactionId == _financialScheduledTransaction.Id )
                .Where( t => t.TransactionDateTime.HasValue && t.TransactionDateTime.Value >= minDateTime )
                .FirstOrDefault();

            if ( previousOccurrenceTransaction != null )
            {
                errorMessage = string.Format(
                    "The schedule seems to have already been processed for the given frequency on {0}. Check transaction ID: {1}. {2}",
                    previousOccurrenceTransaction.TransactionDateTime.Value.ToShortDateString(),
                    previousOccurrenceTransaction.Id,
                    instructionsToIgnore );
                _isAccordingToScheduleErrorMessage = errorMessage;
                _isAccordingToSchedule = false;
                return _isAccordingToSchedule.Value;
            }

            _isAccordingToScheduleErrorMessage = errorMessage;
            _isAccordingToSchedule = true;
            return _isAccordingToSchedule.Value;
        }
        private bool? _isAccordingToSchedule = null;
        private string _isAccordingToScheduleErrorMessage = null;

        /// <summary>
        /// Validates the arguments supplied to the constructor. Entities are loaded from supplied IDs where applicable to ensure existence and a valid state.
        /// </summary>
        /// <param name="errorMessage">Will be set to empty string if arguments are valid. Otherwise a message will be set indicating the problem.</param>
        /// <returns>True if the arguments are valid. False otherwise.</returns>
        public bool AreArgsValid( out string errorMessage )
        {
            errorMessage = string.Empty;

            LoadEntities();

            if ( _authorizedPerson == null )
            {
                errorMessage = "The authorizedPersonAliasId did not resolve to a person";
                return false;
            }

            if ( _financialGateway == null )
            {
                errorMessage = "The gatewayId did not resolve";
                return false;
            }

            if ( !_financialGateway.IsActive )
            {
                errorMessage = "The gateway is not active";
                return false;
            }

            if ( _automatedGatewayComponent as IAutomatedGatewayComponent == null )
            {
                errorMessage = "The gateway failed to produce an automated gateway component";
                return false;
            }

            if ( _automatedPaymentArgs.AutomatedPaymentDetails == null || !_automatedPaymentArgs.AutomatedPaymentDetails.Any() )
            {
                errorMessage = "At least one item is required in the TransactionDetails";
                return false;
            }

            if ( _financialAccounts.Count != _automatedPaymentArgs.AutomatedPaymentDetails.Count )
            {
                errorMessage = "Each detail must reference a unique financial account";
                return false;
            }

            var totalAmount = 0m;

            foreach ( var detail in _automatedPaymentArgs.AutomatedPaymentDetails )
            {
                if ( detail.Amount <= 0m )
                {
                    errorMessage = "The detail amount must be greater than $0";
                    return false;
                }

                var financialAccount = _financialAccounts[detail.AccountId];

                if ( financialAccount == null )
                {
                    errorMessage = string.Format( "The accountId '{0}' did not resolve", detail.AccountId );
                    return false;
                }

                if ( !financialAccount.IsActive )
                {
                    errorMessage = string.Format( "The account '{0}' is not active", detail.AccountId );
                    return false;
                }

                totalAmount += detail.Amount;
            }

            if ( totalAmount < 1m )
            {
                errorMessage = "The total amount must be at least $1";
                return false;
            }

            if ( _financialPersonSavedAccount == null && _automatedPaymentArgs.FinancialPersonSavedAccountId.HasValue )
            {
                errorMessage = string.Format(
                    "The saved account '{0}' is not valid for the person or gateway",
                    _automatedPaymentArgs.FinancialPersonSavedAccountId.Value );
                return false;
            }

            if ( _financialPersonSavedAccount == null )
            {
                errorMessage = string.Format( "The given person does not have a saved account for this gateway" );
                return false;
            }

            if ( _referencePaymentInfo == null )
            {
                errorMessage = string.Format( "The saved account failed to produce reference payment info" );
                return false;
            }

            if ( _transactionType == null )
            {
                errorMessage = string.Format( "The transaction type is invalid" );
                return false;
            }

            if ( _financialSource == null )
            {
                errorMessage = string.Format( "The financial source is invalid" );
                return false;
            }

            if ( _automatedPaymentArgs.ScheduledTransactionId.HasValue && _financialScheduledTransaction == null )
            {
                errorMessage = string.Format( "The scheduled transaction did not resolve" );
                return false;
            }

            if ( _financialScheduledTransaction != null && _financialScheduledTransaction.AuthorizedPersonAliasId != _automatedPaymentArgs.AuthorizedPersonAliasId )
            {
                errorMessage = string.Format( "The scheduled transaction and authorized person alias ID are not valid together" );
                return false;
            }

            if ( _financialScheduledTransaction != null && _financialScheduledTransaction.FinancialGatewayId != _automatedPaymentArgs.AutomatedGatewayId )
            {
                errorMessage = string.Format( "The scheduled transaction and gateway ID are not valid together" );
                return false;
            }

            if ( !string.IsNullOrWhiteSpace( _automatedPaymentArgs.AmountCurrencyCode)
                && !_automatedGatewayComponent.IsCurrencyCodeSupported( GetCurrencyCodeDefinedValueCache( _automatedPaymentArgs.AmountCurrencyCode ), _referencePaymentInfo.CreditCardTypeValue ) )
            {
                errorMessage = "The gateway does not support the currency and credit card combination.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Validates the arguments, changes the payment to the gateway, and then stores the resulting transaction in the database.
        /// </summary>
        /// <param name="errorMessage">Will be set to empty string if arguments are valid and payment succeeds. Otherwise a message will be set indicating the problem.</param>
        /// <returns>The resulting transaction which has been stored in the database</returns>
        public FinancialTransaction ProcessCharge( out string errorMessage )
        {
            errorMessage = string.Empty;

            if ( _payment != null )
            {
                errorMessage = "A payment has already been produced";
                return null;
            }

            if ( IsRepeatCharge( out errorMessage ) )
            {
                return null;
            }

            if ( !IsAccordingToSchedule( out errorMessage ) )
            {
                return null;
            }

            if ( !AreArgsValid( out errorMessage ) )
            {
                return null;
            }

            _referencePaymentInfo.AmountCurrencyCodeValueId = GetCurrencyCodeDefinedValueCache( _automatedPaymentArgs.AmountCurrencyCode )?.Id;
            _referencePaymentInfo.Amount = _automatedPaymentArgs.AutomatedPaymentDetails.Sum( d => d.Amount );
            _referencePaymentInfo.AccountAllocations = _automatedPaymentArgs.AutomatedPaymentDetails
                .Select( d => new FinancialTransactionService.AccountAllocation( d.AccountId, d.Amount ) )
                .ToList();
            _referencePaymentInfo.Email = _authorizedPerson.Email;

            var transactionGuid = _futureTransaction != null ? _futureTransaction.Guid : Guid.NewGuid();

            // If this is a future transaction, then stop the "dry-run" at this point and save
            if ( _automatedPaymentArgs.FutureProcessingDateTime.HasValue )
            {
                return SaveTransaction( transactionGuid );
            }

            // Generate metadata which supporting gateways can utilize to provide context information about the transaction
            var metadata = new Dictionary<string, string>
            {
                [MetadataKey.GivingSystem] = "RockRMS",
                [MetadataKey.TransactionGuid] = transactionGuid.ToString()
            };

            var description = GetDescription();
            if ( !description.IsNullOrWhiteSpace() )
            {
                metadata[MetadataKey.Description] = description;
            }

            // The Idempotency Key may be provided in the args, if not generate one
            if ( _automatedPaymentArgs.IdempotencyKey.IsNullOrWhiteSpace() )
            {
                var idempotencyKey = GenerateIdempotencyKey();
                metadata[MetadataKey.IdempotencyKey] = idempotencyKey;
            }
            else
            {
                metadata[MetadataKey.IdempotencyKey] = _automatedPaymentArgs.IdempotencyKey;
            }

            // 
            var automatedGatewayComponent = _automatedGatewayComponent as IAutomatedGatewayComponent;
            _payment = automatedGatewayComponent.AutomatedCharge( _financialGateway, _referencePaymentInfo, out errorMessage, metadata );

            if ( !string.IsNullOrEmpty( errorMessage ) )
            {
                errorMessage = string.Format( "Error charging: {0}", errorMessage );
                return null;
            }

            if ( _payment == null )
            {
                errorMessage = "Error charging: payment was not created";
                return null;
            }

            FinancialTransaction financialTransaction = null;

            try
            {
                _rockContext.WrapTransaction( () =>
                {
                    financialTransaction = SaveTransaction( transactionGuid );
                } );

                return financialTransaction;
            }
            catch ( Exception exception )
            {
                // The payment has already been charged by the gateway, so if the transaction cannot be saved to the DB, it's bad.
                // The save transaction method is safe to retry since it uses the preset guid and will not enter duplicate
                // transactions. Wait 2 seconds and try saving again.
                Thread.Sleep( 2000 );

                try
                {
                    Logger.LogDebug( $"AutomatedPaymentProcessor exception occurred while saving transaction {transactionGuid}: {exception.Message}" );

                    _rockContext.WrapTransaction( () =>
                    {
                        financialTransaction = SaveTransaction( transactionGuid );
                    } );

                    return financialTransaction;
                }
                catch
                {
                    IsChargedButNotRecorded = true;
                    errorMessage = $"Error recording charge: payment was charged by the gateway but an error occurred trying to save the transaction to the database: Guid {transactionGuid}, Total Amount {_payment?.Amount.FormatAsCurrency()}, Person {_authorizedPerson?.Id}, Exception {exception.Message}";
                    ExceptionLogService.LogException( new Exception( errorMessage, exception ) );
                    return null;
                }
            }
        }

        #endregion Public Methods

        #region Private Methods

        /// <summary>
        /// Safely load entities that have not yet been assigned a non-null value based on the arguments.
        /// </summary>
        private void LoadEntities()
        {
            if ( _automatedPaymentArgs.ScheduledTransactionId.HasValue && _financialScheduledTransaction == null )
            {
                _financialScheduledTransaction = _financialScheduledTransactionService.Queryable()
                    .AsNoTracking()
                    .Include( s => s.TransactionFrequencyValue )
                    .FirstOrDefault( s => s.Id == _automatedPaymentArgs.ScheduledTransactionId.Value );
            }

            if ( _authorizedPerson == null )
            {
                _authorizedPerson = _personAliasService.GetPersonNoTracking( _automatedPaymentArgs.AuthorizedPersonAliasId );
            }

            if ( _financialGateway == null )
            {
                _financialGateway = _financialGatewayService.GetNoTracking( _automatedPaymentArgs.AutomatedGatewayId );
            }

            if ( _financialGateway != null && _automatedGatewayComponent == null )
            {
                _automatedGatewayComponent = _financialGateway.GetGatewayComponent();
            }

            if ( _financialAccounts == null )
            {
                var accountIds = _automatedPaymentArgs.AutomatedPaymentDetails.Select( d => d.AccountId ).ToList();
                _financialAccounts = _financialAccountService.GetByIds( accountIds ).AsNoTracking().ToDictionary( fa => fa.Id, fa => fa );
            }

            if ( _authorizedPerson != null && _financialPersonSavedAccount == null && _financialGateway != null )
            {
                // Attempt to find the correct saved account based on the AutomatedPaymentArgs, linkage to a specified
                // scheduled transaction, or the default saved accounts for the specified user.

                var savedAccounts = _financialPersonSavedAccountService
                    .GetByPersonId( _authorizedPerson.Id )
                    .AsNoTracking()
                    .Where( sa => sa.FinancialGatewayId == _financialGateway.Id )
                    .Include( sa => sa.FinancialPaymentDetail )
                    .OrderByDescending( sa => sa.CreatedDateTime ?? DateTime.MinValue )
                    .ToList();

                if ( _automatedPaymentArgs.FinancialPersonSavedAccountId.HasValue )
                {
                    // If the AutomatedPaymentArgs specify a saved account to use, use that account and do not attempt to
                    // find any other saved account.

                    var savedAccountId = _automatedPaymentArgs.FinancialPersonSavedAccountId.Value;
                    _financialPersonSavedAccount = savedAccounts.FirstOrDefault( sa => sa.Id == savedAccountId );
                }
                else if ( _financialScheduledTransaction != null )
                {
                    // If this payment is for a scheduled transaction and the saved account was not specified in the
                    // AutomatedPaymentArgs, then attempt to find the correct saved account through it's association to
                    // the scheduled transaction.

                    /*
                         5/16/2022 - SMC

                         Previously, the logic for scheduled transactions would fall through to the block after this one
                         which selects either the default account or the most recently created account (due to the
                         OrderByDescending call above).  This resulted in scheduled transactions that users believed to be
                         "dead" sometimes resurecting themselves when a new saved account was added if the linkage between
                         the scheduled transaction and it's original saved account was broken.  Additionally, the logic in
                         this section did not conform to what the Rock UI displays.

                         When viewing a scheduled transaction in Rock, the payment method displayed is determined by
                         getting the associated FinancialPaymentDetail, which has an associated
                         FinancialPersonSavedAccount (i.e., Rock uses
                         FinancialScheduledTransaction.FinancialPaymentDetail.FinancialPersonSavedAccountId).  This link
                         was also incorrectly coded in the logic below, originally.  That has been fixed, but it is still
                         possible that Rock may show a different saved account than the one which will be selected by the
                         logic below.  This can only occur if the link between these entities is modified, and we assume
                         that modification in this manner is intentional, so the matching logic below is preserved as it
                         was initially designed.  In other words, Rock may show an incorrect payment method on these
                         scheduled transactions if an update was made without correctly updating the linkage the Rock UI
                         uses.

                         Reason:  Prevent charges to stale scheduled transactions.
                    */

                    _financialPersonSavedAccount =
                        // sa.ReferenceNumber == fst.TransactionCode
                        savedAccounts.FirstOrDefault( sa => !string.IsNullOrEmpty( sa.ReferenceNumber ) && sa.ReferenceNumber == _financialScheduledTransaction.TransactionCode ) ??
                        // sa.GatewayPersonIdentifier == fst.TransactionCode
                        savedAccounts.FirstOrDefault( sa => !string.IsNullOrEmpty( sa.GatewayPersonIdentifier ) && sa.GatewayPersonIdentifier == _financialScheduledTransaction.TransactionCode ) ??
                        // sa.Id.FinancialPersonSavedAccountId == fst.FinancialPaymentDetail.FinancialPersonSavedAccountId (This is the linkage used by the Rock UI - see engineering note above.)
                        savedAccounts.FirstOrDefault( sa => sa.Id == _financialScheduledTransaction.FinancialPaymentDetail?.FinancialPersonSavedAccountId ) ??
                        // sa.TransactionCode == fst.TransactionCode
                        savedAccounts.FirstOrDefault( sa => !string.IsNullOrEmpty( sa.TransactionCode ) && sa.TransactionCode == _financialScheduledTransaction.TransactionCode );
                }
                else
                {
                    // If this is not a scheduled transaction, and/or the saved account to charge was not specified in
                    // the AutomatedPaymentArgs, then try the saved account flagged as default or the most recently
                    // created saved account.

                    _financialPersonSavedAccount =
                        // Default account - this probably means we're charging a text-to-give payment.
                        savedAccounts.FirstOrDefault( sa => sa.IsDefault ) ??
                        // Most recently created account (due to OrderByDescending on CreatedDateTime).
                        savedAccounts.FirstOrDefault();
                }
            }

            if ( _financialPersonSavedAccount != null && _referencePaymentInfo == null )
            {
                _referencePaymentInfo = _financialPersonSavedAccount.GetReferencePayment();
            }

            if ( _transactionType == null )
            {
                _transactionType = DefinedValueCache.Get( _automatedPaymentArgs.TransactionTypeGuid ?? SystemGuid.DefinedValue.TRANSACTION_TYPE_CONTRIBUTION.AsGuid() );
            }

            if ( _financialSource == null )
            {
                _financialSource = DefinedValueCache.Get( _automatedPaymentArgs.FinancialSourceGuid ?? SystemGuid.DefinedValue.FINANCIAL_SOURCE_TYPE_WEBSITE.AsGuid() );
            }
        }

        /// <summary>
        /// This method stores the transaction in the database along with the appropriate details and batch information.
        /// </summary>
        private FinancialTransaction SaveTransaction( Guid transactionGuid )
        {
            Logger.LogDebug( $"AutomatedPaymentProcessor attempting to save transaction {transactionGuid}" );

            // if this is a future transaction, the payment hasn't been charged yet
            if ( _payment == null && _automatedPaymentArgs.FutureProcessingDateTime.HasValue )
            {
                _payment = new Payment
                {
                    Status = "PreProcessing",
                    StatusMessage = "This transaction is scheduled to be processed in the future",
                    TransactionCode = _financialPersonSavedAccount.Id.ToStringSafe()
                };
            }

            // Create a new transaction or update the future transaction now that it has been charged
            var financialTransaction = _futureTransaction ?? new FinancialTransaction();
            financialTransaction.TransactionCode = _payment.TransactionCode;
            financialTransaction.Guid = transactionGuid;
            financialTransaction.CreatedByPersonAliasId = _currentPersonAliasId;
            financialTransaction.ScheduledTransactionId = _automatedPaymentArgs.ScheduledTransactionId;
            financialTransaction.AuthorizedPersonAliasId = _automatedPaymentArgs.AuthorizedPersonAliasId;
            financialTransaction.ShowAsAnonymous = _automatedPaymentArgs.ShowAsAnonymous;
            financialTransaction.TransactionDateTime = _automatedPaymentArgs.FutureProcessingDateTime.HasValue ? ( DateTime? ) null : RockDateTime.Now;
            financialTransaction.FinancialGatewayId = _financialGateway.Id;
            financialTransaction.TransactionTypeValueId = _transactionType.Id;
            financialTransaction.Summary = string.Format( "{0} {1}", financialTransaction.Summary, _referencePaymentInfo.Comment1 ).Trim();
            financialTransaction.SourceTypeValueId = _financialSource.Id;
            financialTransaction.IsSettled = _payment.IsSettled;
            financialTransaction.Status = _payment.Status;
            financialTransaction.StatusMessage = _payment.StatusMessage;
            financialTransaction.SettledDate = _payment.SettledDate;
            financialTransaction.ForeignKey = _payment.ForeignKey;
            financialTransaction.FutureProcessingDateTime = _automatedPaymentArgs.FutureProcessingDateTime;
            financialTransaction.ForeignCurrencyCodeValueId = GetCurrencyCodeDefinedValueCache( _automatedPaymentArgs.AmountCurrencyCode )?.Id;

            // Create a new payment detail or update the future transaction's payment detail now that it has been charged
            var financialPaymentDetail = financialTransaction.FinancialPaymentDetail ?? new FinancialPaymentDetail();
            financialPaymentDetail.AccountNumberMasked = _payment.AccountNumberMasked;
            financialPaymentDetail.NameOnCard = _payment.NameOnCard;
            financialPaymentDetail.ExpirationMonth = _payment.ExpirationMonth;
            financialPaymentDetail.ExpirationYear = _payment.ExpirationYear;
            financialPaymentDetail.CreatedByPersonAliasId = _currentPersonAliasId;
            financialPaymentDetail.ForeignKey = _payment.ForeignKey;
            financialPaymentDetail.GatewayPersonIdentifier = _financialPersonSavedAccount?.GatewayPersonIdentifier;
            financialPaymentDetail.FinancialPersonSavedAccountId = _financialPersonSavedAccount?.Id;

            if ( _payment.CurrencyTypeValue != null )
            {
                financialPaymentDetail.CurrencyTypeValueId = _payment.CurrencyTypeValue.Id;
            }

            if ( _payment.CreditCardTypeValue != null )
            {
                financialPaymentDetail.CreditCardTypeValueId = _payment.CreditCardTypeValue.Id;
            }

            financialPaymentDetail.SetFromPaymentInfo( _referencePaymentInfo, _automatedGatewayComponent, _rockContext );
            financialTransaction.FinancialPaymentDetail = financialPaymentDetail;
            financialTransaction.FinancialPaymentDetailId = financialPaymentDetail.Id == 0 ? ( int? ) null : financialPaymentDetail.Id;

            // Future transactions already have the appropriate FinancialTransactionDetail models
            if ( _futureTransaction == null )
            {
                var doesHaveForeignCurrency = financialTransaction.ForeignCurrencyCodeValueId != null;

                foreach ( var detailArgs in _automatedPaymentArgs.AutomatedPaymentDetails )
                {

                    var transactionDetail = new FinancialTransactionDetail
                    {
                        Amount = detailArgs.Amount,
                        AccountId = detailArgs.AccountId
                    };

                    if ( doesHaveForeignCurrency )
                    {
                        transactionDetail.ForeignCurrencyAmount = detailArgs.Amount;
                    }

                    financialTransaction.TransactionDetails.Add( transactionDetail );
                }

                if ( doesHaveForeignCurrency )
                {
                    /*
                     * The amount coming from the gateway is always in the Organization's currency.
                     * As such the Amount value could be different than the original amount passed in if the 
                     * specified currency code is different then the Organization's currency code.
                     */
                    financialTransaction.SetApportionedDetailAmounts( _payment.Amount );
                }
            }

            // New transactions and future transactions need fee info
            financialTransaction.SetApportionedFeesOnDetails( _payment.FeeAmount );

            // Get an existing or new batch according to the name prefix and payment type
            FinancialBatch batch;

            if ( !financialTransaction.BatchId.HasValue )
            {
                batch = _financialBatchService.GetForNewTransaction( financialTransaction, _automatedPaymentArgs.BatchNamePrefix ?? "Online Giving" );
            }
            else
            {
                batch = _financialBatchService.Get( financialTransaction.BatchId.Value );
            }

            var batchChanges = new History.HistoryChangeList();
            var isNewBatch = batch.Id == 0;

            // If this is a new Batch, SaveChanges so that we can get the Batch.Id and also
            // add history entries about the batch creation
            if ( isNewBatch )
            {
                FinancialBatchService.EvaluateNewBatchHistory( batch, batchChanges );

                _rockContext.SaveChanges();
            }

            if ( _futureTransaction == null )
            {
                // Use the financialTransactionService to add the transaction instead of batch.Transactions
                // to avoid lazy-loading the transactions already associated with the batch
                financialTransaction.BatchId = batch.Id;
                _financialTransactionService.Add( financialTransaction );
            }

            _rockContext.SaveChanges();

            if ( _futureTransaction == null )
            {
                // Update the batch control amount
                _financialBatchService.IncrementControlAmount( batch.Id, financialTransaction.TotalAmount, batchChanges );
                _rockContext.SaveChanges();
            }

            // Save the changes history for the batch
            HistoryService.SaveChanges(
                _rockContext,
                typeof( FinancialBatch ),
                SystemGuid.Category.HISTORY_FINANCIAL_BATCH.AsGuid(),
                batch.Id,
                batchChanges
            );

            Logger.LogDebug( $"AutomatedPaymentProcessor save succeeded for transaction {transactionGuid}" );

            return financialTransaction;
        }

        /// <summary>
        /// If this payment processor is handling charging a future transaction, this method copies that future transaction into the appropriate args
        /// </summary>
        private void CopyFutureTransactionToArgs()
        {
            if ( _futureTransaction == null || _automatedPaymentArgs != null )
            {
                return;
            }

            _automatedPaymentArgs = new AutomatedPaymentArgs
            {
                AuthorizedPersonAliasId = _futureTransaction.AuthorizedPersonAliasId ?? -1,
                AutomatedGatewayId = _futureTransaction.FinancialGatewayId ?? -1,
                FinancialPersonSavedAccountId = _futureTransaction.TransactionCode.AsInteger(),
                ScheduledTransactionId = _futureTransaction.ScheduledTransactionId,
                ShowAsAnonymous = _futureTransaction.ShowAsAnonymous,
                TransactionTypeGuid = _futureTransaction.TransactionTypeValue?.Guid,
                FinancialSourceGuid = _futureTransaction.SourceTypeValue?.Guid,
                AutomatedPaymentDetails = _futureTransaction.TransactionDetails?.Select( td => new AutomatedPaymentArgs.AutomatedPaymentDetailArgs
                {
                    AccountId = td.AccountId,
                    Amount = td.Amount
                } ).ToList()
            };
        }

        /// <summary>
        /// Get a description of the transaction following the pattern:  "Source: Account Name".
        /// Example:  Online: Building Fund
        /// </summary>
        /// <returns></returns>
        private string GetDescription()
        {
            var firstAccountName = _financialAccounts?.Values.FirstOrDefault()?.Name;
            var sourceName = _financialSource?.Value;

            if ( firstAccountName.IsNullOrWhiteSpace() || sourceName.IsNullOrWhiteSpace() )
            {
                return null;
            }

            return $"{sourceName}: {firstAccountName}";
        }

        private DefinedValueCache GetCurrencyCodeDefinedValueCache( string currencyCode )
        {
            return DefinedTypeCache
                .Get( SystemGuid.DefinedType.FINANCIAL_CURRENCY_CODE )
                .DefinedValues
                .FirstOrDefault( dv => dv.Value.Equals( currencyCode, StringComparison.InvariantCultureIgnoreCase ) );
        }

        /// <summary>
        /// Generate a hash of several properties of the transaction which aim to ensure uniqueness and prevent duplicate charges
        /// </summary>
        /// <returns></returns>
        private string GenerateIdempotencyKey()
        {
            if ( _automatedPaymentArgs == null )
            {
                return null;
            }

            using ( var sha256Hash = SHA256.Create() )
            {
                var inputString = $"{RockDateTime.Now.ToString( "yyyyMMddHHmm" )}_{_automatedPaymentArgs.ToJson()}";
                var bytes = sha256Hash.ComputeHash( Encoding.UTF8.GetBytes( inputString ) );
                var builder = new StringBuilder();

                for ( int i = 0; i < bytes.Length; i++ )
                {
                    builder.Append( bytes[i].ToString( "x2" ) );
                }

                return builder.ToString();
            }
        }

        #endregion Private Methods
    }
}
