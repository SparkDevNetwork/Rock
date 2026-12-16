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
using System.Text.RegularExpressions;

using Rock.Attribute;
using Rock.Communication;
using Rock.Configuration;
using Rock.Crm.RecordSource;
using Rock.Data;
using Rock.Enums.Blocks.Security.AccountEntry;
using Rock.Model;
using Rock.Security;
using Rock.Security.Authentication;
using Rock.Security.Authentication.Passwordless;
using Rock.ViewModels.Blocks.Security.AccountEntry;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Blocks.Security
{
    /// <summary>
    /// Allows the user to register.
    /// </summary>
    /// <seealso cref="Rock.Blocks.RockBlockType" />
    [DisplayName( "Account Entry" )]
    [Category( "Security" )]
    [Description( "Allows the user to register." )]
    [IconCssClass( "ti ti-user-shield" )]
    [SupportedSiteTypes( SiteType.Web )]

    #region Block Attributes

    [BooleanField(
        "Require Email For Username",
        Key = AttributeKey.RequireEmailForUsername,
        Description = "When enabled the label on the Username will be changed to Email and the field will validate to ensure that the input is formatted as an email.",
        DefaultBooleanValue = false,
        Order = 0 )]

    [TextField(
        "Username Field Label",
        Key = AttributeKey.UsernameFieldLabel,
        Description = "The label to use for the username field.  For example, this allows an organization to customize it to 'Username / Email' in cases where both are supported.",
        IsRequired = false,
        DefaultValue = "Username",
        Order = 1 )]

    [BooleanField(
        "Check For Duplicates",
        Key = AttributeKey.Duplicates,
        Description = "Should people with the same email and last name be presented as a possible pre-existing record for user to choose from.",
        DefaultBooleanValue = true,
        Order = 2 )]

    [TextField(
        "Found Duplicate Caption",
        Key = AttributeKey.FoundDuplicateCaption,
        IsRequired = false,
        DefaultValue = "There are already one or more people in our system that have the same email address and last name as you do.  Are any of these people you?",
        Category = "Captions",
        Order = 3 )]

    [TextField(
        "Existing Account Caption",
        Key = AttributeKey.ExistingAccountCaption,
        IsRequired = false,
        DefaultValue = "{0}, you already have an existing account.  Would you like us to email you the username?",
        Category = "Captions",
        Order = 4 )]

    [TextField(
        "Sent Login Caption",
        IsRequired = false,
        DefaultValue = "Your username has been emailed to you.  If you've forgotten your password, the email includes a link to reset your password.",
        Category = "Captions",
        Order = 5,
        Key = AttributeKey.SentLoginCaption )]

    [TextField(
        "Confirm Caption",
        Key = AttributeKey.ConfirmCaption,
        IsRequired = false,
        DefaultValue = "Because you've selected an existing person, we need to have you confirm the email address you entered belongs to you. We've sent you an email that contains a link for confirming.  Please click the link in your email to continue.",
        Category = "Captions",
        Order = 6 )]

    [TextField(
        "Success Caption",
        Key = AttributeKey.SuccessCaption,
        IsRequired = false,
        DefaultValue = "{0}, Your account has been created",
        Category = "Captions",
        Order = 7 )]

    [LinkedPage(
        "Confirmation Page",
        Key = AttributeKey.ConfirmationPage,
        Description = "Page for user to confirm their account (if blank will use 'ConfirmAccount' page route)",
        IsRequired = false,
        Category = "Pages",
        Order = 8 )]

    [LinkedPage(
        "Login Page",
        Key = AttributeKey.LoginPage,
        Description = "Page to navigate to when a user elects to log in (if blank will use 'Login' page route)",
        IsRequired = false,
        Category = "Pages",
        Order = 9 )]

    [SystemCommunicationField(
        "Forgot Username",
        Key = AttributeKey.ForgotUsernameTemplate,
        Description = "Forgot Username Email Template",
        IsRequired = false,
        DefaultValue = Rock.SystemGuid.SystemCommunication.SECURITY_FORGOT_USERNAME,
        Category = "Email Templates",
        Order = 10 )]

    [SystemCommunicationField(
        "Confirm Account",
        Key = AttributeKey.ConfirmAccountTemplate,
        Description = "Confirm Account Email Template",
        IsRequired = false,
        DefaultValue = Rock.SystemGuid.SystemCommunication.SECURITY_CONFIRM_ACCOUNT,
        Category = "Email Templates",
        Order = 11 )]

    [SystemCommunicationField(
        "Account Created",
        Key = AttributeKey.AccountCreatedTemplate,
        Description = "Account Created Email Template",
        IsRequired = false,
        DefaultValue = Rock.SystemGuid.SystemCommunication.SECURITY_ACCOUNT_CREATED,
        Category = "Email Templates",
        Order = 12 )]

    [DefinedValueField(
        "Connection Status",
        Key = AttributeKey.ConnectionStatus,
        Description = "The connection status to use for new individuals (default = 'Prospect').",
        DefinedTypeGuid = "2E6540EA-63F0-40FE-BE50-F2A84735E600",
        IsRequired = true,
        AllowMultiple = false,
        DefaultValue = Rock.SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_PROSPECT,
        Order = 13 )]

    [DefinedValueField(
        "Record Status",
        Key = AttributeKey.RecordStatus,
        Description = "The record status to use for new individuals (default = 'Pending').",
        DefinedTypeGuid = "8522BADD-2871-45A5-81DD-C76DA07E2E7E",
        IsRequired = true,
        AllowMultiple = false,
        DefaultValue = Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_PENDING,
        Order = 14 )]

    [DefinedValueField(
        "Record Source",
        Key = AttributeKey.RecordSource,
        Description = "The record source to use for new individuals (default = 'External Website'). If a 'RecordSource' page parameter is found, it will be used instead.",
        IsRequired = true,
        AllowMultiple = false,
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.RECORD_SOURCE_TYPE,
        DefaultValue = Rock.SystemGuid.DefinedValue.RECORD_SOURCE_TYPE_EXTERNAL_WEBSITE,
        Order = 15 )]

    [CustomDropdownListField(
        "Address",
        Key = AttributeKey.Address,
        Description = "How should Address be displayed.",
        ListSource = ListSource.HIDE_OPTIONAL_REQUIRED,
        IsRequired = false,
        DefaultValue = "Optional",
        Order = 16 )]

    [GroupLocationTypeField(
        "Location Type",
        Key = AttributeKey.LocationType,
        Description = "The type of location that address should use.",
        GroupTypeGuid = Rock.SystemGuid.GroupType.GROUPTYPE_FAMILY,
        IsRequired = false,
        DefaultValue = Rock.SystemGuid.DefinedValue.GROUP_LOCATION_TYPE_HOME,
        Order = 17 )]

    [BooleanField(
        "Show Phone Numbers",
        Key = AttributeKey.ShowPhoneNumbers,
        Description = "Allows showing the phone numbers.",
        DefaultBooleanValue = false,
        Order = 18 )]

    [IntegerField(
        "Minimum Age",
        Key = AttributeKey.MinimumAge,
        Description = "The minimum age allowed to create an account. Warning = The Children's Online Privacy Protection Act disallows children under the age of 13 from giving out personal information without their parents' permission.",
        IsRequired = false,
        DefaultIntegerValue = 13,
        Order = 19 )]

    [DefinedValueField(
        "Phone Types",
        Key = AttributeKey.PhoneTypes,
        Description = "The phone numbers to display for editing.",
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.PERSON_PHONE_TYPE,
        IsRequired = false,
        AllowMultiple = true,
        Order = 20 )]

    [DefinedValueField(
        "Phone Types Required",
        Key = AttributeKey.PhoneTypesRequired,
        Description = "The phone numbers that are required.",
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.PERSON_PHONE_TYPE,
        IsRequired = false,
        AllowMultiple = true,
        Order = 21 )]

    [BooleanField(
        "Require Campus",
        Key = AttributeKey.RequireCampus,
        Description = "Require that a campus be selected. The campus will not be displayed if there is only one available campus, in which case if this is set to true then the single campus is automatically used.",
        DefaultBooleanValue = false,
        Order = 22 )]

    [BooleanField(
        "Show Campus",
        Key = AttributeKey.ShowCampusSelector,
        Description = "Allows selection of primary a campus. If there is only one active campus then the campus field will not show.",
        DefaultBooleanValue = false,
        Order = 23 )]

    [TextField(
        "Campus Selector Label",
        Key = AttributeKey.CampusSelectorLabel,
        Description = "The label for the campus selector (only effective when \"Show Campus Selector\" is enabled).",
        IsRequired = false,
        DefaultValue = "Campus",
        Order = 24 )]

    [DefinedValueField(
        "Campus Types",
        Key = AttributeKey.CampusTypes,
        Description = "This setting filters the list of campuses by type that are displayed in the campus drop-down.",
        IsRequired = false,
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.CAMPUS_TYPE,
        AllowMultiple = true,
        Order = 25 )]

    [DefinedValueField(
        "Campus Statuses",
        Key = AttributeKey.CampusStatuses,
        Description = "This setting filters the list of campuses by statuses that are displayed in the campus drop-down.",
        IsRequired = false,
        DefinedTypeGuid = Rock.SystemGuid.DefinedType.CAMPUS_STATUS,
        AllowMultiple = true,
        Order = 26 )]

    [BooleanField( "Save Communication History",
        Key = AttributeKey.CreateCommunicationRecord,
        Description = "Should a record of communication from this block be saved to the recipient's profile?",
        DefaultBooleanValue = false,
        BooleanControlType = Rock.Enums.Controls.BooleanControlType.Checkbox,
        Order = 27 )]

    [CustomDropdownListField(
        "Gender",
        Key = AttributeKey.Gender,
        Description = "How should Gender be displayed.",
        ListSource = ListSource.HIDE_OPTIONAL_REQUIRED,
        IsRequired = false,
        DefaultValue = "Optional",
        Order = 28 )]

    [AttributeCategoryField(
        "Attribute Categories",
        Key = AttributeKey.AttributeCategories,
        Description = "The Attribute Categories to display attributes from.",
        AllowMultiple = true,
        EntityTypeName = "Rock.Model.Person",
        IsRequired = false,
        Order = 29 )]

    [BooleanField(
        "Disable Username Availability Checking",
        Key = AttributeKey.DisableUsernameAvailabilityCheck,
        Description = "Disables username availability checking.",
        DefaultBooleanValue = false,
        Order = 30 )]

    [SystemCommunicationField(
        "Confirm Account (Passwordless)",
        Key = AttributeKey.ConfirmAccountPasswordlessTemplate,
        Description = "Confirm Account (Passwordless) Email Template",
        IsRequired = false,
        DefaultValue = Rock.SystemGuid.SystemCommunication.SECURITY_CONFIRM_ACCOUNT_PASSWORDLESS,
        Category = "Email Templates",
        Order = 31 )]

    [TextField(
        "Confirm Caption (Passwordless)",
        Key = AttributeKey.ConfirmCaptionPasswordless,
        IsRequired = false,
        DefaultValue = "Because you've selected an existing person, we need to have you confirm the email address you entered belongs to you. We’ve sent you an email that contains a code for confirming.  Please enter the code from your email to continue.",
        Category = "Captions",
        Order = 32 )]

    [BooleanField(
        "Disable Captcha Support",
        Key = AttributeKey.DisableCaptchaSupport,
        Description = "If set to 'Yes' the CAPTCHA verification step will not be performed.",
        DefaultBooleanValue = false,
        Order = 33 )]

    [BooleanField(
        "Show Birth Date",
        Key = AttributeKey.ShowBirthDate,
        Description = "Determine if the birth date field should be shown.",
        DefaultBooleanValue = false,
        Order = 34 )]

    #endregion

    [Rock.Cms.DefaultBlockRole( Rock.Enums.Cms.BlockRole.Primary )]
    [Rock.SystemGuid.EntityTypeGuid( "75704274-FDB8-4A0C-AE0E-510F1977BE0A" )]
    [Rock.SystemGuid.BlockTypeGuid( "E5C34503-DDAD-4881-8463-0E1E20B1675D" )]
    public class AccountEntry : RockBlockType
    {
        #region Keys and Values

        private static class AttributeKey
        {
            public const string RequireEmailForUsername = "RequireEmailForUsername";
            public const string UsernameFieldLabel = "UsernameFieldLabel";
            public const string Duplicates = "Duplicates";
            public const string FoundDuplicateCaption = "FoundDuplicateCaption";
            public const string ExistingAccountCaption = "ExistingAccountCaption";
            public const string SentLoginCaption = "SentLoginCaption";
            public const string ConfirmCaption = "ConfirmCaption";
            public const string SuccessCaption = "SuccessCaption";
            public const string ConfirmationPage = "ConfirmationPage";
            public const string LoginPage = "LoginPage";
            public const string ForgotUsernameTemplate = "ForgotUsernameTemplate";
            public const string ConfirmAccountTemplate = "ConfirmAccountTemplate";
            public const string AccountCreatedTemplate = "AccountCreatedTemplate";
            public const string ConnectionStatus = "ConnectionStatus";
            public const string RecordStatus = "RecordStatus";
            public const string RecordSource = "RecordSource";
            public const string Address = "Address";
            public const string LocationType = "LocationType";
            public const string ShowPhoneNumbers = "ShowPhoneNumbers";
            public const string MinimumAge = "MinimumAge";
            public const string PhoneTypes = "PhoneTypes";
            public const string PhoneTypesRequired = "PhoneTypesRequired";
            public const string ShowCampusSelector = "ShowCampusSelector";
            public const string CampusSelectorLabel = "CampusSelectorLabel";
            public const string CampusTypes = "CampusTypes";
            public const string CampusStatuses = "CampusStatuses";
            public const string CreateCommunicationRecord = "CreateCommunicationRecord";
            public const string Gender = "Gender";
            public const string AttributeCategories = "AttributeCategories";
            public const string DisableUsernameAvailabilityCheck = "DisableUsernameAvailabilityCheck";
            public const string ConfirmAccountPasswordlessTemplate = "ConfirmAccountPasswordlessTemplate";
            public const string ConfirmCaptionPasswordless = "ConfirmCaptionPasswordless";
            public const string DisableCaptchaSupport = "DisableCaptchaSupport";
            public const string RequireCampus = "RequireCampus";
            public const string ShowBirthDate = "ShowBirthDate";
        }

        private static class PageParameterKey
        {
            public const string Status = "status";
            public const string State = "State";
            public const string AreUsernameAndPasswordRequired = "AreUsernameAndPasswordRequired";
            public const string ReturnUrl = "returnurl";
        }

        private static class ListSource
        {
            public const string HIDE_OPTIONAL_REQUIRED = "Hide,Optional,Required";
        }

        #endregion

        #region IRockObsidianBlockType Implementation

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            return GetInitializationBox();
        }

        #endregion

        #region Block Actions

        /// <summary>
        /// Sends the individual a forgot username email with database authentication usernames if they select a duplicate person who already has a database login.
        /// </summary>
        /// <param name="bag">The forgot username request bag.</param>
        [BlockAction]
        public BlockActionResult ForgotUsername( AccountEntryForgotUsernameRequestBag bag )
        {
            var disableCaptcha = Captcha.CaptchaService.ShouldDisableCaptcha( GetAttributeValue( AttributeKey.DisableCaptchaSupport ).AsBoolean() );

            if ( !disableCaptcha && !RequestContext.IsCaptchaValid )
            {
                return ActionBadRequest( "Captcha was not valid." );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var person = GetSelectedDuplicatePerson( bag.PersonId, bag.Email, bag.LastName, rockContext );
                if ( person == null )
                {
                    return ActionOk();
                }

                var users = new List<UserLogin>();
                var userLoginService = new UserLoginService( rockContext );
                foreach ( UserLogin user in userLoginService.GetByPersonId( person.Id ).Where( u => u.EntityType != null ) )
                {
                    var component = AuthenticationContainer.GetComponent( user.EntityType.Name );
                    if ( component.ServiceType == AuthenticationServiceType.Internal )
                    {
                        users.Add( user );
                    }
                }

                var url = this.GetLinkedPageUrl( AttributeKey.ConfirmationPage );
                if ( string.IsNullOrWhiteSpace( url ) )
                {
                    url = "/ConfirmAccount";
                }

                var mergeObjects = GetMergeFields(
                    null,
                    new Dictionary<string, object>
                    {
                        { "ConfirmAccountUrl", this.RequestContext.RootUrlPath + url },
                        { "Results",
                            new Dictionary<string, object>[]
                            {
                                new Dictionary<string, object>
                                {
                                    { "Person", person },
                                    { "Users", users },
                                }
                            }
                        }
                    } );

                var emailMessage = new RockEmailMessage( GetAttributeValue( AttributeKey.ForgotUsernameTemplate ).AsGuid() )
                {
                    AppRoot = "/",
                    ThemeRoot = this.RequestContext.ResolveRockUrl( "~~/" ),
                    CreateCommunicationRecord = GetAttributeValue( AttributeKey.CreateCommunicationRecord ).AsBoolean()
                };
                emailMessage.AddRecipient( new RockEmailMessageRecipient( person, mergeObjects ) );
                emailMessage.Send();

                return ActionOk();
            }
        }

        /// <summary>
        /// Registers a new account.
        /// </summary>
        /// <param name="box">The register request box.</param>
        [BlockAction]
        public BlockActionResult Register( AccountEntryRegisterRequestBox box )
        {
            var disableCaptcha = Captcha.CaptchaService.ShouldDisableCaptcha( GetAttributeValue( AttributeKey.DisableCaptchaSupport ).AsBoolean() );

            if ( !disableCaptcha && !RequestContext.IsCaptchaValid )
            {
                return ActionBadRequest( "Captcha was not valid." );
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                /*
                    10/15/2026 - MSE

                    Register only uses the state posted with the request. Without
                    the empty string fallback, an empty posted state made
                    GetInitializationBox read the State page parameter instead.

                    Reason: Register must not trust a state from the page URL.
                */
                var config = GetInitializationBox( box.State ?? string.Empty );

                /*
                    10/15/2026 - MSE

                    The passwordless state is returned to the browser when the
                    code is sent, before anyone enters it. Only a state from a
                    successful code entry has a registration code, so any other
                    passwordless state is refused here, before any person is
                    looked up or created and before any email is sent.

                    Reason: Passwordless state is not proof the code was entered.
                */
                if ( IsFromPasswordlessAuthentication( box, out var passwordlessState ) && passwordlessState.RegistrationCode.IsNullOrWhiteSpace() )
                {
                    return ActionBadRequest( "Code invalid or expired" );
                }

                if ( !IsRequestValid( box, config, rockContext, out var errorMessage ) )
                {
                    return ActionBadRequest( errorMessage );
                }

                if ( box.SelectedPersonId > 0 )
                {
                    // The individual elected to create new account for existing person.
                    var person = GetSelectedDuplicatePerson( box.SelectedPersonId, box.PersonInfo.Email, box.PersonInfo.LastName, rockContext );
                    return RegisterExistingPerson( person, box, config, rockContext );
                }

                if ( box.SelectedPersonId == 0 )
                {
                    // The individual elected to create new account even though there are people who match the supplied person info.
                    return RegisterNewPerson( box, config, rockContext );
                }

                var duplicatePeople = GetDuplicatePeople( box.SelectedPersonId, box.PersonInfo.Email, box.PersonInfo.LastName, rockContext );

                if ( !duplicatePeople.Any() )
                {
                    // The supplied person info does not match any existing people so create a new account.
                    return RegisterNewPerson( box, config, rockContext );
                }

                // Show the duplicates to the individual to select from.
                return ActionOk( new AccountEntryRegisterResponseBox
                {
                    Step = AccountEntryStep.DuplicatePersonSelection,
                    DuplicatePersonSelectionStepBag = new AccountEntryDuplicatePersonSelectionStepBag
                    {
                        DuplicatePeople = GetDuplicatePersonItemBags( box, duplicatePeople ),
                        Caption = GetAttributeValue( AttributeKey.FoundDuplicateCaption )
                    }
                } );
            }
        }

        #endregion

        #region Private Methods

        private List<AccountEntryDuplicatePersonItemBag> GetDuplicatePersonItemBags( AccountEntryRegisterRequestBox box, List<Person> duplicatePeople )
        {
            var items = new List<AccountEntryDuplicatePersonItemBag>();

            var enteredFirstName = box.PersonInfo?.FirstName;
            var enteredLastName = box.PersonInfo?.LastName;

            foreach ( var duplicatePerson in duplicatePeople )
            {
                var isFirstNameMatching = string.Equals( enteredFirstName, duplicatePerson.FirstName, StringComparison.InvariantCultureIgnoreCase );
                var isLastNameMatching = string.Equals( enteredLastName, duplicatePerson.LastName, StringComparison.InvariantCultureIgnoreCase );
                var title = duplicatePerson.TitleValueId.HasValue ? $"{DefinedValueCache.GetValue( duplicatePerson.TitleValueId )} " : string.Empty;
                var suffix = duplicatePerson.SuffixValueId.HasValue ? $" {DefinedValueCache.GetValue( duplicatePerson.SuffixValueId )}" : string.Empty;

                string safeFirstName;
                string safeLastName;
                if ( duplicatePerson.TitleValueId.HasValue || duplicatePerson.SuffixValueId.HasValue )
                {
                    // Since the registering person doesn't set a title or suffix during registration,
                    // and the matched person has at least one of those values,
                    // the matched person's first name should be obscured and the last name should be shown only if it matches.
                    safeFirstName = Obscure( duplicatePerson.FirstName );
                    safeLastName = isLastNameMatching ? duplicatePerson.LastName : Obscure( duplicatePerson.LastName );
                }
                else
                {
                    safeFirstName = isFirstNameMatching ? duplicatePerson.FirstName : Obscure( duplicatePerson.FirstName );
                    safeLastName = isLastNameMatching ? duplicatePerson.LastName : Obscure( duplicatePerson.LastName );
                }

                items.Add( new AccountEntryDuplicatePersonItemBag
                {
                    Id = duplicatePerson.Id,
                    FullName = $"{title}{safeFirstName} {safeLastName}{suffix}"
                } );
            }

            return items;
        }

        /// <summary>
        /// Authenticates the individual associated with the <paramref name="userLogin"/>.
        /// </summary>
        /// <param name="userLogin">The user login to authenticate.</param>
        private void AuthenticateUser( UserLogin userLogin )
        {
            UserLoginService.UpdateLastLogin( new UpdateLastLoginArgs { UserName = userLogin.UserName } );
            var securitySettings = new SecuritySettingsService().SecuritySettings;

#if REVIEW_NETFRAMEWORK
            // 2FA: An individual is authenticated after registering for a new person
            // or an existing person with a user confirmed account
            // or a brand new account. The account-entry flow satisfies the second
            // factor, so the session is stamped with MFA recency to avoid
            // re-prompting.
            var personAliasId = userLogin.Person?.PrimaryAliasId
                ?? new UserLoginService( RockContext ).GetInclude( userLogin.Id, u => u.Person )?.Person?.PrimaryAliasId
                ?? throw new InvalidOperationException( $"UserLogin {userLogin.Id} has no associated PersonAlias; cannot start session." );

            var personSessionService = new PersonSessionService( RockContext );
            var session = personSessionService.StartComponentSession(
                RequestContext,
                personAliasId,
                userLogin.Id,
                userLogin.EntityTypeId.Value,
                isPersistent: true,
                mfaRecency: RockDateTime.Now );

            session.ExpiresDateTime = RockDateTime.Now.Add( TimeSpan.FromMinutes( securitySettings.PasswordlessSignInSessionDuration ) );

            personSessionService.SignInWithSession( session, RequestContext );
#else
            throw new NotImplementedException();
#endif
        }

        /// <summary>
        /// Determines if a <paramref name="person"/> can use database authentication.
        /// </summary>
        /// <param name="person">The person to check.</param>
        /// <param name="rockContext">The Rock context.</param>
        /// <returns><c>true</c> if the person can use database authentication; otherwise, <c>false</c>.</returns>
        private bool CanPersonAuthenticateWithExistingUserLogin( Person person, RockContext rockContext )
        {
            var userLoginService = new UserLoginService( rockContext );
            var userLogins = userLoginService.GetByPersonId( person.Id )
                .Include( p => p.EntityType )
                .Where( l => l.IsLockedOut != true )
                .ToList();

            var passwordlessGuid = SystemGuid.EntityType.AUTHENTICATION_PASSWORDLESS.AsGuid();
            return userLogins.Any( ul =>
            {
                var component = AuthenticationContainer.GetComponent( ul.EntityType.Name );
                return !component.RequiresRemoteAuthentication && component.EntityType.Guid != passwordlessGuid;
            } );
        }

        /// <summary>
        /// Creates a passwordless user login.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="username">The user login username.</param>
        /// <param name="rockContext">The context.</param>
        /// <returns>The created user login.</returns>
        private UserLogin CreatePasswordlessUserLogin( Person person, string username, RockContext rockContext )
        {
            /*
                10/19/2023 - JMH

                The individual is registering as a result of a passwordless login for a new email/mobile phone.
                Since their email/mobile phone was already confirmed by using passwordless login,
                the new UserLogin should be marked as confirmed.

                Reason: Passwordless Login
             */
            return UserLoginService.Create(
                rockContext,
                person,
                AuthenticationServiceType.External,
                EntityTypeCache.Get( typeof( PasswordlessAuthentication ) ).Id,
                username,
                null,
                isConfirmed: true );
        }

        /// <summary>
        /// Creates a <see cref="Person"/>.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <param name="rockContext">The Rock context.</param>
        /// <returns>The created person.</returns>
        private Person CreatePerson( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config, RockContext rockContext )
        {
            var person = new Person
            {
                FirstName = box.PersonInfo.FirstName,
                LastName = box.PersonInfo.LastName,
                Email = box.PersonInfo.Email,
                IsEmailActive = true,
                EmailPreference = EmailPreference.EmailAllowed,
                RecordTypeValueId = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON.AsGuid() ).Id,
                Gender = box.PersonInfo.Gender ?? Gender.Unknown,
                ConnectionStatusValueId = DefinedValueCache.Get( GetAttributeValue( AttributeKey.ConnectionStatus ).AsGuid() )?.Id,
                RecordStatusValueId = DefinedValueCache.Get( GetAttributeValue( AttributeKey.RecordStatus ).AsGuid() )?.Id,
                RecordSourceValueId = GetRecordSourceValueId()
            };

            if ( config.IsBirthDateShown )
            {
                var birthday = box.PersonInfo.Birthday;
                if ( birthday != null )
                {
                    person.BirthMonth = birthday.Month;
                    person.BirthDay = birthday.Day;
                    if ( birthday.Year != DateTime.MinValue.Year )
                    {
                        person.BirthYear = birthday.Year;
                    }
                }
            }

            var isSmsNumberAssigned = false;

            if ( box.PersonInfo?.PhoneNumbers != null )
            {
                foreach ( var item in box.PersonInfo.PhoneNumbers )
                {
                    var cleanNumber = PhoneNumber.CleanNumber( item.PhoneNumber );

                    if ( cleanNumber.IsNullOrWhiteSpace() )
                    {
                        continue;
                    }

                    var phoneNumber = new PhoneNumber
                    {
                        NumberTypeValueId = DefinedValueCache.Get( item.Guid ).Id,
                        Number = cleanNumber,
                        IsUnlisted = item.IsUnlisted,
                        IsMessagingEnabled = item.IsSmsEnabled && !isSmsNumberAssigned,
                        CountryCode = PhoneNumber.CleanNumber( item.CountryCode )
                    };

                    // Only allow one number to have SMS enabled.
                    isSmsNumberAssigned = isSmsNumberAssigned || phoneNumber.IsMessagingEnabled;

                    person.PhoneNumbers.Add( phoneNumber );
                }
            }

            int? campusId = null;
            if ( config.IsCampusPickerShown && box.PersonInfo.Campus.HasValue )
            {
                campusId = CampusCache.GetId( box.PersonInfo.Campus.Value );
            }

            PersonService.SaveNewPerson( person, rockContext, campusId, true );

            // Save address
            var address = box.PersonInfo.Address;
            if ( config.IsAddressShown
                 && address != null
                 && address.Street1.IsNotNullOrWhiteSpace()
                 && address.City.IsNotNullOrWhiteSpace()
                 && address.PostalCode.IsNotNullOrWhiteSpace() )
            {
                var locationTypeGuid = GetAttributeValue( AttributeKey.LocationType ).AsGuid();
                if ( locationTypeGuid != Guid.Empty )
                {
                    var familyGroupTypeGuid = SystemGuid.GroupType.GROUPTYPE_FAMILY.AsGuid();
                    var groupService = new GroupService( rockContext );
                    var groupLocationService = new GroupLocationService( rockContext );
                    var locationService = new LocationService( rockContext );

                    var family = groupService.Queryable()
                        .Where( g => g.GroupType.Guid == familyGroupTypeGuid )
                        .Where( g => g.Members.Any( m => m.PersonId == person.Id ) )
                        .FirstOrDefault();

                    var location = locationService.Get( address.Street1, address.Street2, address.City, address.State, address.PostalCode, address.Country );
                    var groupLocation = new GroupLocation
                    {
                        GroupId = family.Id,
                        Location = location,
                        GroupLocationTypeValueId = DefinedValueCache.Get( locationTypeGuid ).Id,
                        IsMailingLocation = true,
                        IsMappedLocation = true
                    };
                    groupLocationService.Add( groupLocation );

                    rockContext.SaveChanges();
                }
            }

            // Save any attribute values
            person.LoadAttributes( rockContext );
            var personAttributes = GetAttributeCategoryAttributes( rockContext );
            person.SetPublicAttributeValues(
                box.PersonInfo.AttributeValues,
                person,
                // Do not enforce security; otherwise, some attribute values may not be set for unauthenticated users.
                enforceSecurity: false,
                attributeFilter: a1 => personAttributes.Any( a => a.Guid == a1.Guid ) );

            /*
                2024/02/27 - JSC

                To prevent the DbContext from trying to save AttributeValues with
	            both an empty and a DefaultValue we need to update the persons AttributeValue
	            so that any values which are set to the default get replaced with an empty string.
	            When person.SaveAttributeValues is called the empty value will not be persisted.
	            We don't want to modify the behavior of Attribute/Helper.SaveAttributeValues
	            as there are times when we DO want to persist default values 
	            (e.g. when a user explicitly edits a page with those values shown).
	
                 Reason: New registration creates AttributeValues with configured DefaultValues.
            */
            var attributesWithDefaults = person.Attributes
                .Where( a => a.Value.DefaultValue.IsNotNullOrWhiteSpace() )
                .Select( a => a.Value );

            foreach ( var attributeWithDefault in attributesWithDefaults )
            {
                var personAttributeValue = person.GetAttributeValue( attributeWithDefault.Key );

                // If the cacheValue is null or the default then set an empty value for it
                // Otherwise the default value will be returned and persisted in Attribute.Helper.SaveAttributeValues.
                if ( personAttributeValue == null || personAttributeValue.Equals( attributeWithDefault.DefaultValue, StringComparison.OrdinalIgnoreCase ) )
                {
                    person.SetAttributeValue( attributeWithDefault.Key, string.Empty );
                }
            }

            person.SaveAttributeValues( rockContext );

            return person;
        }

        /// <summary>
        /// Gets the record source to use for new individuals.
        /// </summary>
        /// <returns>
        /// The identifier of the Record Source Type <see cref="DefinedValue"/> to use.
        /// </returns>
        private int? GetRecordSourceValueId()
        {
            return RecordSourceHelper.GetSessionRecordSourceValueId()
                ?? DefinedValueCache.Get( GetAttributeValue( AttributeKey.RecordSource ).AsGuid() )?.Id;
        }

        /// <summary>
        /// Creates a user login.
        /// </summary>
        /// <param name="person">The person.</param>
        /// <param name="isConfirmed">Whether the user login is confirmed.</param>
        /// <param name="username">The user login username.</param>
        /// <param name="password">The user login password.</param>
        /// <param name="rockContext">The context.</param>
        /// <returns>The created user login.</returns>
        private UserLogin CreateDatabaseUserLogin( Person person, bool isConfirmed, string username, string password, RockContext rockContext )
        {
            return UserLoginService.Create(
                rockContext,
                person,
                AuthenticationServiceType.Internal,
                EntityTypeCache.Get( SystemGuid.EntityType.AUTHENTICATION_DATABASE.AsGuid() ).Id,
                username,
                password,
                isConfirmed );
        }

        /// <summary>
        /// Tries to finalize a passwordless authentication session if one exists.
        /// </summary>
        /// <param name="person">The registered person.</param>
        /// <param name="remoteAuthenticationSession">The remote authentication session.</param>
        /// <param name="rockContext">The context.</param>
        /// <returns><c>true</c> if a passwordless authentication session was finalized; otherwise, <c>false</c>.</returns>
        private void FinalizePasswordlessAuthentication( Person person, RemoteAuthenticationSession remoteAuthenticationSession, RockContext rockContext )
        {
            var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );
            remoteAuthenticationSessionService.CompleteRemoteAuthenticationSession( remoteAuthenticationSession, person.PrimaryAliasId.Value );
            rockContext.SaveChanges();
        }

        /// <summary>
        /// Gets the attributes for the specified attribute categories.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <returns>The attributes for the specified attribute categories.</returns>
        private List<AttributeCache> GetAttributeCategoryAttributes( RockContext rockContext )
        {
            var attributeService = new AttributeService( rockContext );
            var attributes = new List<AttributeCache>();

            foreach ( var categoryGuid in this.GetAttributeValues( AttributeKey.AttributeCategories ).AsGuidList() )
            {
                var category = CategoryCache.Get( categoryGuid );

                if ( category != null )
                {
                    foreach ( var attribute in attributeService.GetByCategoryId( category.Id, false ) )
                    {
                        if ( !attributes.Any( a => a.Guid == attribute.Guid ) )
                        {
                            attributes.Add( AttributeCache.Get( attribute ) );
                        }
                    }
                }
            }

            return attributes;
        }

        /// <summary>
        /// Gets the list of <see cref="Person"/> records that match the specified criteria.
        /// </summary>
        /// <param name="personId">The person identifier.</param>
        /// <param name="email">The person's email address.</param>
        /// <param name="lastName">The person's last name.</param>
        /// <param name="rockContext">The Rock context</param>
        /// <returns>The list of matching people.</returns>
        private List<Person> GetDuplicatePeople( int? personId, string email, string lastName, RockContext rockContext )
        {
            var personService = new PersonService( rockContext );
            var people = GetDuplicatePeopleQuery( personId, email, lastName, personService )
                .AsNoTracking()
                .ToList();

            return people
                // Remove duplicates that share the same name, age, and family role.
                .GroupBy( p => new
                {
                    p.TitleValueId,
                    FirstishName = p.NickName + p.FirstName,
                    p.LastName,
                    p.SuffixValueId,
                    p.Age,
                    Role = p.GetFamilyRole()?.Id
                } )
                .Select( g => g.OrderBy( p => p.Id ).First() )

                // Remove duplicates that have the same title, nickname, and suffix.
                .GroupBy( p => new
                {
                    p.TitleValueId,
                    p.NickName,
                    p.SuffixValueId,
                } )
                .Select( g => g.OrderBy( p => p.Id ).First() )
                // Remove duplicates that have the same title, first name, and suffix.
                .GroupBy( p => new
                {
                    p.TitleValueId,
                    p.FirstName,
                    p.SuffixValueId,
                } )
                .Select( g => g.OrderBy( p => p.Id ).First() )
                .ToList();
        }

        /// <summary>
        /// Gets the queryable of <see cref="Person"/> records that match the specified criteria.
        /// </summary>
        /// <param name="personId">The person identifier.</param>
        /// <param name="email">The person's email address.</param>
        /// <param name="lastName">The person's last name.</param>
        /// <param name="personService">The person service.</param>
        /// <returns>The queryable or matching people.</returns>
        private IQueryable<Person> GetDuplicatePeopleQuery( int? personId, string email, string lastName, PersonService personService )
        {
            if ( !GetAttributeValue( AttributeKey.Duplicates ).AsBoolean() )
            {
                return Enumerable.Empty<Person>().AsQueryable();
            }

            // Skip duplicate check if user opted to create new account.
            if ( personId == 0 )
            {
                return Enumerable.Empty<Person>().AsQueryable();
            }

            var accountProtectionLevelsToIgnore = new SecuritySettingsService().SecuritySettings.AccountProtectionProfilesForDuplicateDetectionToIgnore;

            return personService.Queryable()
                .Where( p => p.Email.ToLower() == email.ToLower() )
                .Where( p => p.LastName.ToLower() == lastName.ToLower() )
                .Where( p => !accountProtectionLevelsToIgnore.Contains( p.AccountProtectionProfile ) );
        }

        /// <summary>
        /// Gets the existing account step caption.
        /// </summary>
        /// <param name="person">The person for whom the caption will be personalized.</param>
        /// <returns>The existing account step caption.</returns>
        private string GetExistingAccountCaption( Person person )
        {
            var caption = GetAttributeValue( AttributeKey.ExistingAccountCaption );

            if ( caption.Contains( "{0}" ) )
            {
                return string.Format( caption, person.FirstName );
            }

            return caption;
        }

        /// <summary>
        /// Gets the block's initialization box.
        /// </summary>
        /// <param name="encryptedStateOverride">The encrypted passwordless state override. If not specified, the encrypted passwordless state is retrieved from page parameters.</param>
        /// <returns>The initialization box.</returns>
        private AccountEntryInitializationBox GetInitializationBox( string encryptedStateOverride = null )
        {
            // Automatically set the phone number or email if this user is coming from the passwordless login flow.
            var passwordlessLoginStateString = encryptedStateOverride ?? Uri.UnescapeDataString( PageParameter( PageParameterKey.State ) );
            var passwordlessLoginState = PasswordlessAuthentication.GetDecryptedAuthenticationState( passwordlessLoginStateString );
            var currentPerson = GetCurrentPerson();

            var showPhoneNumbers = GetAttributeValue( AttributeKey.ShowPhoneNumbers ).AsBoolean();
            var showBirthDate = GetAttributeValue( AttributeKey.ShowBirthDate ).AsBoolean();
            var requiredPhoneTypes = GetAttributeValue( AttributeKey.PhoneTypesRequired )
                .Split( ',' )
                .Where( guidString => guidString.IsNotNullOrWhiteSpace() )
                .Select( Guid.Parse )
                .ToList();

            var selectedPhoneTypeGuids = GetAttributeValue( AttributeKey.PhoneTypes )
                .Split( ',' )
                .Where( guidString => guidString.IsNotNullOrWhiteSpace() )
                .Select( Guid.Parse )
                .ToList();

            var knownNumbers = new Dictionary<Guid, string>();
            if ( passwordlessLoginState != null )
            {
                knownNumbers.Add( SystemGuid.DefinedValue.PERSON_PHONE_TYPE_MOBILE.AsGuid(), passwordlessLoginState.PhoneNumber );
            }
            else if ( currentPerson != null && showPhoneNumbers )
            {
                foreach ( var phoneNumber in currentPerson.PhoneNumbers )
                {
                    knownNumbers.Add( phoneNumber.NumberTypeValue.Guid, phoneNumber.Number );
                }
            }

            var phoneNumberTypeDefinedType = DefinedTypeCache.Get( SystemGuid.DefinedType.PERSON_PHONE_TYPE.AsGuid() );

            var phoneNumberBags = phoneNumberTypeDefinedType.DefinedValues
                .Where( v => selectedPhoneTypeGuids.Contains( v.Guid ) || knownNumbers.ContainsKey( v.Guid ) )
                .Select( v => new AccountEntryPhoneNumberBag
                {
                    Guid = v.Guid,
                    IsHidden = passwordlessLoginState != null && knownNumbers.ContainsKey( v.Guid ) && knownNumbers[v.Guid].IsNotNullOrWhiteSpace(),
                    IsRequired = requiredPhoneTypes.Contains( v.Guid ) || ( passwordlessLoginState != null && knownNumbers.ContainsKey( v.Guid ) ),
                    IsSmsEnabled = false,
                    IsUnlisted = false,
                    Label = v.Value,
                    PhoneNumber = knownNumbers.GetValueOrDefault( v.Guid, null )
                } )
                .ToList();

            var isEmailRequiredForUsername = GetAttributeValue( AttributeKey.RequireEmailForUsername ).AsBoolean();

            var accountEntryRegisterStepBox = new AccountEntryRegisterResponseBox
            {
                Step = AccountEntryStep.Registration
            };

            if ( PageParameter( PageParameterKey.Status ).ToLower() == "success" && currentPerson != null )
            {
                accountEntryRegisterStepBox = new AccountEntryRegisterResponseBox()
                {
                    Step = AccountEntryStep.Completed,
                    CompletedStepBag = new AccountEntryCompletedStepBag()
                    {
                        Caption = GetSuccessCaption( currentPerson ),
                        IsPlainCaption = true,
                        IsRedirectAutomatic = true,
                    }
                };
            }

            var areUsernameAndPasswordRequired = PageParameter( PageParameterKey.AreUsernameAndPasswordRequired ).AsBoolean();

            // Use an empty Person if none is available.
            // We should always include an AccountEntryPersonInfoBag.
            // The Obsidian block expects any configured attributes
            // (in addition to other config values like phones & addresses)
            // to be set in the AccountEntryPersonInfoBag.
            if ( currentPerson == null )
            {
                currentPerson = new Person() { Email = passwordlessLoginState?.Email };
            }

            if ( showPhoneNumbers )
            {
                foreach ( var bag in phoneNumberBags )
                {
                    var phoneNumber = currentPerson.PhoneNumbers.FirstOrDefault( x => x.Number == bag.PhoneNumber );

                    if ( phoneNumber != null )
                    {
                        bag.PhoneNumber = phoneNumber.Number;
                        bag.IsSmsEnabled = phoneNumber.IsMessagingEnabled;
                        bag.IsUnlisted = phoneNumber.IsUnlisted;
                    }
                }
            }

            var accountEntryPersonInfoBag = new AccountEntryPersonInfoBag
            {
                FirstName = currentPerson.FirstName,
                Gender = currentPerson.Gender,
                Campus = currentPerson.PrimaryCampus?.Guid,
                Email = currentPerson.Email,
                LastName = currentPerson.LastName,
                PhoneNumbers = phoneNumberBags
            };

            if ( showBirthDate )
            {
                if ( currentPerson.BirthDate.HasValue )
                {
                    accountEntryPersonInfoBag.Birthday = new ViewModels.Controls.BirthdayPickerBag()
                    {
                        Day = currentPerson.BirthDate.Value.Day,
                        Month = currentPerson.BirthDate.Value.Month,
                        Year = currentPerson.BirthDate.Value.Year,
                    };
                }
            }

            var homeAddress = currentPerson.GetHomeLocation();
            if ( homeAddress != null )
            {
                accountEntryPersonInfoBag.Address = new ViewModels.Controls.AddressControlBag
                {
                    Street1 = homeAddress.Street1,
                    Street2 = homeAddress.Street2,
                    City = homeAddress.City,
                    State = homeAddress.State,
                    PostalCode = homeAddress.PostalCode,
                    Country = homeAddress.Country
                };
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var personAttributes = GetAttributeCategoryAttributes( rockContext );

                // Load the attributes for the current person if possible.
                currentPerson.LoadAttributes( rockContext );

                accountEntryPersonInfoBag = accountEntryPersonInfoBag ?? new AccountEntryPersonInfoBag();
                accountEntryPersonInfoBag.Attributes = currentPerson.GetPublicAttributesForEdit( currentPerson, enforceSecurity: false, attributeFilter: a1 => personAttributes.Any( a => a.Guid == a1.Guid ) );
                accountEntryPersonInfoBag.AttributeValues = currentPerson.GetPublicAttributeValuesForEdit( currentPerson, enforceSecurity: false, attributeFilter: a1 => personAttributes.Any( a => a.Guid == a1.Guid ) );
            }

            return new AccountEntryInitializationBox
            {
                ArePhoneNumbersShown = GetAttributeValue( AttributeKey.ShowPhoneNumbers ).AsBoolean(),

                CampusPickerLabel = GetAttributeValue( AttributeKey.CampusSelectorLabel ),
                ConfirmationSentCaption = GetAttributeValue( AttributeKey.ConfirmCaption ),
                Email = passwordlessLoginState?.Email,
                ExistingAccountCaption = GetAttributeValue( AttributeKey.ExistingAccountCaption ),
                // Account info (username and password) should only be hidden if registering through the passwordless
                // authentication flow AND if username and password are not required.
                IsAccountInfoHidden = passwordlessLoginState != null && !areUsernameAndPasswordRequired,
                IsAddressRequired = string.Equals( GetAttributeValue( AttributeKey.Address ), "Required", StringComparison.OrdinalIgnoreCase ),
                IsAddressShown = !string.Equals( GetAttributeValue( AttributeKey.Address ), "Hide", StringComparison.OrdinalIgnoreCase ),
                IsBirthDateShown = showBirthDate,
                IsCampusRequired = GetAttributeValue( AttributeKey.RequireCampus ).AsBoolean(),
                IsCampusPickerShown = GetAttributeValue( AttributeKey.ShowCampusSelector ).AsBoolean(),
                IsEmailHidden = ( passwordlessLoginState?.Email.IsNotNullOrWhiteSpace() ?? false ) || isEmailRequiredForUsername,
                IsEmailRequiredForUsername = isEmailRequiredForUsername,
                IsUsernameAvailabilityCheckDisabled = GetAttributeValue( AttributeKey.DisableUsernameAvailabilityCheck ).AsBoolean(),
                LoginPageUrl = this.GetLinkedPageUrl( AttributeKey.LoginPage ) ?? "/Login",
                MinimumAge = GetAttributeValue( AttributeKey.MinimumAge ).AsInteger(),
                PhoneNumbers = phoneNumberBags,
                SentLoginCaption = GetAttributeValue( AttributeKey.SentLoginCaption ),
                State = passwordlessLoginStateString,
                SuccessCaption = GetAttributeValue( AttributeKey.SuccessCaption ),
                UsernameFieldLabel = GetAttributeValue( AttributeKey.UsernameFieldLabel ),
                UsernameRegex = isEmailRequiredForUsername ? @"\w+([-+.]\w+)*@\w+([-.]\w+)*\.\w+([-.]\w+)*" : Rock.Web.Cache.GlobalAttributesCache.Get().GetValue( "core.ValidUsernameRegularExpression" ),
                UsernameRegexDescription = isEmailRequiredForUsername ? string.Empty : GlobalAttributesCache.Get().GetValue( "core.ValidUsernameCaption" ),
                AccountEntryRegisterStepBox = accountEntryRegisterStepBox,
                IsGenderPickerShown = !string.Equals( GetAttributeValue( AttributeKey.Gender ), "Hide", StringComparison.OrdinalIgnoreCase ),
                IsGenderPickerRequired = string.Equals( GetAttributeValue( AttributeKey.Gender ), "Required", StringComparison.OrdinalIgnoreCase ),
                AccountEntryPersonInfoBag = accountEntryPersonInfoBag,
                DisableCaptchaSupport = Captcha.CaptchaService.ShouldDisableCaptcha( GetAttributeValue( AttributeKey.DisableCaptchaSupport ).AsBoolean() ),
                CampusStatusFilter = GetAttributeValue( AttributeKey.CampusStatuses ).SplitDelimitedValues( true ).AsGuidList(),
                CampusTypeFilter = GetAttributeValue( AttributeKey.CampusTypes ).SplitDelimitedValues( true ).AsGuidList()
            };
        }

        /// <summary>
        /// Gets the merge fields.
        /// </summary>
        /// <param name="currentPersonOverride">The current person override if not already on the request.</param>
        /// <param name="additionalMergeFields">Additional merge fields to add to the result.</param>
        /// <returns>The merge fields.</returns>
        private Dictionary<string, object> GetMergeFields( Person currentPersonOverride = null, IDictionary<string, object> additionalMergeFields = null )
        {
            var mergeFields = RequestContext.GetCommonMergeFields( currentPersonOverride );

            if ( additionalMergeFields?.Any() == true )
            {
                foreach ( var mergeField in additionalMergeFields )
                {
                    mergeFields.Add( mergeField.Key, mergeField.Value );
                }
            }

            return mergeFields;
        }

        /// <summary>
        /// Gets the redirect URL after login.
        /// </summary>
        /// <returns>The redirect URL after login.</returns>
        private string GetRedirectUrlAfterRegistration()
        {
            var returnUrl = GetSafeDecodedUrl( PageParameter( PageParameterKey.ReturnUrl ) );

            if ( returnUrl.IsNotNullOrWhiteSpace() )
            {
                return returnUrl;
            }

            return $"{this.RequestContext.RootUrlPath}/page/{PageCache.Id}?status=success";
        }

        /// <summary>
        /// Returns the decoded URL if it is safe or <c>null</c> if it is not.
        /// </summary>
        /// <returns>The <paramref name="url"/> if it is safe; otherwise <c>null</c>.</returns>
        private string GetSafeDecodedUrl( string url )
        {
            if ( url.IsNullOrWhiteSpace() )
            {
                return url;
            }

            var decodedUrl = url.GetFullyUrlDecodedValue();

            if ( !PageCache.Layout.Site.IsSafeRedirectUrl( decodedUrl, RequestContext.RequestUri ) )
            {
                return null;
            }

            return decodedUrl;
        }

        /// <summary>
        /// Gets the <see cref="Person"/> record that matches the specified criteria.
        /// </summary>
        /// <param name="personId">The person identifier.</param>
        /// <param name="email">The person's email address.</param>
        /// <param name="lastName">The person's last name.</param>
        /// <param name="rockContext">The Rock context.</param>
        /// <returns>The matching person.</returns>
        private Person GetSelectedDuplicatePerson( int? personId, string email, string lastName, RockContext rockContext )
        {
            // Make sure the user picked a valid, matching person and not a random person ID.
            var personService = new PersonService( rockContext );
            return GetDuplicatePeopleQuery( personId, email, lastName, personService )
                .Where( p => p.Id == personId.Value )
                .FirstOrDefault();
        }

        /// <summary>
        /// Gets the success caption.
        /// </summary>
        /// <param name="person">The person for whom the caption will be personalized.</param>
        /// <returns>The success step caption.</returns>
        private string GetSuccessCaption( Person person )
        {
            var caption = GetAttributeValue( AttributeKey.SuccessCaption );

            if ( caption.Contains( "{0}" ) )
            {
                return string.Format( caption, person.FirstName );
            }

            return caption;
        }

        /// <summary>
        /// Determines if an address is valid.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <returns><c>true</c> if the address is not required or if it is valid; otherwise, <c>false</c>.</returns>
        private bool IsAddressValidIfRequired( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config )
        {
            if ( !config.IsAddressShown || !config.IsAddressRequired )
            {
                return true;
            }

            var address = box.PersonInfo.Address;

            if ( address == null
                 || address.Street1.IsNullOrWhiteSpace()
                 || address.City.IsNullOrWhiteSpace()
                 || address.PostalCode.IsNullOrWhiteSpace() )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines if the gender is valid.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <returns><c>true</c> if the gender is not required or if it is valid; otherwise, <c>false</c>.</returns>
        private bool IsGenderValidIfRequired( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config )
        {
            if ( !config.IsGenderPickerShown || !config.IsGenderPickerRequired )
            {
                return true;
            }

            var gender = box.PersonInfo.Gender;

            if ( gender == null || gender == Gender.Unknown )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines if an campus is valid.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <returns><c>true</c> if the address is not required or if it is valid; otherwise, <c>false</c>.</returns>
        private bool IsCampusValidIfRequired( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config )
        {
            if ( !config.IsCampusPickerShown || !config.IsCampusRequired )
            {
                return true;
            }

            var selectableCampusesCount = CampusCache.All()
                .Where( c => c.IsActive.HasValue && c.IsActive.Value
                        && config.CampusTypeFilter.ContainsOrEmpty( DefinedValueCache.GetGuid( c.CampusTypeValueId ?? -1 ) ?? Guid.Empty )
                        && config.CampusStatusFilter.ContainsOrEmpty( DefinedValueCache.GetGuid( c.CampusStatusValueId ?? -1 ) ?? Guid.Empty )
                ).Count();

            if ( selectableCampusesCount == 0 )
            {
                return true;
            }

            var campus = box.PersonInfo.Campus;

            if ( !( campus.HasValue && campus.Value != Guid.Empty ) )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines whether the account entry is from passwordless authentication.
        /// </summary>
        /// <param name="bag">The bag.</param>
        private bool IsFromPasswordlessAuthentication( AccountEntryRegisterRequestBox box, out PasswordlessAuthenticationState state )
        {
            if ( box.State.IsNullOrWhiteSpace() )
            {
                state = null;
                return false;
            }

            state = PasswordlessAuthentication.GetDecryptedAuthenticationState( box?.State );
            return state != null;
        }

        /// <summary>
        /// Determines if the new person is old enough for a new account.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
        private static bool IsOldEnough( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config )
        {
            if ( !config.IsBirthDateShown )
            {
                return true;
            }

            if ( config.MinimumAge < 1 )
            {
                return true;
            }

            var birthdayParts = box.PersonInfo?.Birthday;
            if ( birthdayParts == null )
            {
                return false;
            }

            var birthdate = RockDateTime.New( birthdayParts.Year, birthdayParts.Month, birthdayParts.Day );
            var youngestAllowedBirthdate = RockDateTime.Now.AddYears( -config.MinimumAge );
            if ( birthdate > youngestAllowedBirthdate )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines if the password format is valid.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
        private static bool IsPasswordFormatValid( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config )
        {
            // Skip password validation if account info is hidden from the user.
            if ( config.IsAccountInfoHidden )
            {
                return true;
            }

            if ( !UserLoginService.IsPasswordValid( box.AccountInfo?.Password ) )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Tries to finalize a passwordless authentication session if one exists.
        /// </summary>
        /// <param name="rockContext">The context.</param>
        /// <returns><c>true</c> if a passwordless authentication session was finalized; otherwise, <c>false</c>.</returns>
        private bool IsPasswordlessAuthenticationValid( PasswordlessAuthenticationState passwordlessAuthenticationState, RockContext rockContext, out RemoteAuthenticationSession remoteAuthenticationSession )
        {
            // Only the registration code proves the individual entered the
            // code that was sent to the mobile number or email.
            if ( passwordlessAuthenticationState.RegistrationCode.IsNullOrWhiteSpace() )
            {
                remoteAuthenticationSession = null;
                return false;
            }

            var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );
            remoteAuthenticationSession = remoteAuthenticationSessionService.VerifyRemoteAuthenticationSession( passwordlessAuthenticationState.UniqueIdentifier, passwordlessAuthenticationState.RegistrationCode, passwordlessAuthenticationState.CodeIssueDate, passwordlessAuthenticationState.CodeLifetime );

            if ( remoteAuthenticationSession == null )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines if the register request is valid.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <param name="rockContext">The Rock context.</param>
        /// <param name="errorMessage">The error message that will be set if the request is invalid.</param>
        /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
        private bool IsRequestValid( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config, RockContext rockContext, out string errorMessage )
        {
            if ( box == null )
            {
                // The API consumer isn't sending the request properly.
                errorMessage = "Request missing";
                return false;
            }

            if ( !IsOldEnough( box, config ) )
            {
                errorMessage = $"We are sorry, you must be at least {config.MinimumAge} {( config.MinimumAge == 1 ? "year" : "years" )} old to create an account.";
                return false;
            }

            if ( !IsUsernameValidIfEmailAddressFormatRequired( box, config ) )
            {
                errorMessage = "Username must be a valid email address.";
                return false;
            }

            if ( !IsUsernameValidIfRegexFormatRequired( box, config ) )
            {
                errorMessage = GetAttributeValue( AttributeKey.UsernameFieldLabel ) + " is not valid. " + GlobalAttributesCache.Get().GetValue( "core.ValidUsernameCaption" );
                return false;
            }

            if ( !IsPasswordFormatValid( box, config ) )
            {
                errorMessage = UserLoginService.FriendlyPasswordRules();
                return false;
            }

            if ( !IsUsernameAvailable( box, config, rockContext ) )
            {
                errorMessage = "The " + GetAttributeValue( AttributeKey.UsernameFieldLabel ).ToLower() + " you selected is already in use.";
                return false;
            }

            if ( !IsAddressValidIfRequired( box, config ) )
            {
                errorMessage = "Address is required";
                return false;
            }

            if ( !IsGenderValidIfRequired( box, config ) )
            {
                errorMessage = "Gender is required";
                return false;
            }

            if ( !IsCampusValidIfRequired( box, config ) )
            {
                errorMessage = "Campus is required";
                return false;
            }

            errorMessage = null;
            return true;
        }

        /// <summary>
        /// Determines if the username is available.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
        private static bool IsUsernameAvailable( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config, RockContext rockContext )
        {
            // Skip username check if account info is hidden from the user.
            if ( config.IsAccountInfoHidden )
            {
                return true;
            }

            var userLoginService = new UserLoginService( rockContext );
            var userLogin = userLoginService.GetByUserName( box.AccountInfo?.Username );

            if ( userLogin != null )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines if the username is in email format, if required.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
        private static bool IsUsernameValidIfEmailAddressFormatRequired( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config )
        {
            // Skip username validation if account info was hidden from the user or if email format is not required.
            if ( config.IsAccountInfoHidden || !config.IsEmailRequiredForUsername )
            {
                return true;
            }

            var match = Regex.Match( box.AccountInfo?.Username, @"\w+([-+.]\w+)*@\w+([-.]\w+)*\.\w+([-.]\w+)*" );
            if ( !match.Success )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Determines if the username is in the correct regex format, if required.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block initialization box.</param>
        /// <returns><c>true</c> if valid; otherwise, <c>false</c>.</returns>
        private static bool IsUsernameValidIfRegexFormatRequired( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config )
        {
            // Skip username validation if account info was hidden from the user or if email format is required.
            if ( config.IsAccountInfoHidden || config.IsEmailRequiredForUsername )
            {
                return true;
            }

            var regexString = GlobalAttributesCache.Get().GetValue( "core.ValidUsernameRegularExpression" );
            var match = Regex.Match( box.AccountInfo?.Username, regexString );
            if ( !match.Success )
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Obscures the <paramref name="value"/> by concatenating its first character and 5 asterisks (*).
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The obscured value.</returns>
        private static string Obscure( string value )
        {
            return $"{value.SubstringSafe( 0, 1 )}*****";
        }

        /// <summary>
        /// Registers a new <see cref="UserLogin"/> for an existing <see cref="Person"/>.
        /// </summary>
        /// <param name="person">The person for which the account will be registered.</param>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block configuration box.</param>
        /// <param name="rockContext">The Rock context.</param>
        private BlockActionResult RegisterExistingPerson( Person person, AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config, RockContext rockContext )
        {
            if ( person == null )
            {
                return ActionBadRequest( "Invalid Person" );
            }

            var isFromPasswordlessAuthentication = IsFromPasswordlessAuthentication( box, out var passwordlessAuthenticationState );

            /*
                10/7/2026 - MSE

                The form's attribute values are only saved to an existing
                person after a passwordless code is verified. Registering as
                an existing person with a username and password does not save
                them. The person can update them after signing in.

                Reason: Account Entry existing person registration.
            */

            if ( !isFromPasswordlessAuthentication && CanPersonAuthenticateWithExistingUserLogin( person, rockContext ) )
            {
                return ActionOk( new AccountEntryRegisterResponseBox
                {
                    Step = AccountEntryStep.ExistingAccount,
                    ExistingAccountStepBag = new AccountEntryExistingAccountStepBag
                    {
                        Caption = GetExistingAccountCaption( person )
                    }
                } );
            }

            UserLogin userLogin;
            var isAccountCreated = false;
            if ( isFromPasswordlessAuthentication )
            {
                var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );

                // The registration code proves the individual entered the code
                // sent to the mobile number or email they started passwordless
                // sign in with.
                if ( !IsPasswordlessAuthenticationValid( passwordlessAuthenticationState, rockContext, out var remoteAuthenticationSession ) )
                {
                    return ActionBadRequest( "Code invalid or expired" );
                }

                if ( !PasswordlessAuthentication.IsPasswordlessAuthenticationAllowedForProtectionProfile( person ) )
                {
                    return ActionBadRequest( new SecuritySettingsService().SecuritySettings.MessageForDisabledPasswordlessSignIn );
                }

                /*
                    10/7/2026 - MSE

                    The individual used passwordless authentication and the
                    registration data they added matches an existing Person
                    who they opted to authenticate as.

                    A new one-time passcode (OTP) is emailed to the existing
                    Person and the individual must supply it in another
                    registration request. That OTP gets its own remote
                    authentication session for the existing Person's email
                    so that only the emailed code is accepted.

                    Reason: Passwordless Authentication
                */

                /*
                    10/15/2026 - MSE

                    The emailed OTP is now always required, even when the
                    mobile number or email the individual started
                    passwordless sign in with belongs to the existing Person.
                    The state is returned to the browser when the original
                    code is sent, before anyone enters it, so the original
                    code in the state does not prove the individual received
                    it. Linking right away let anyone who knew a person's
                    email or mobile number and last name sign in as that
                    person without a code.

                    Reason: Passwordless state is not proof the code was entered.
                */
                if ( person.Email.IsNullOrWhiteSpace() )
                {
                    // There is no way to confirm the individual has
                    // access to the existing Person so create a new one.
                    return RegisterNewPerson( box, config, rockContext );
                }

                if ( box.Code.IsNullOrWhiteSpace() )
                {
                    return SendPasswordlessAccountConfirmation( person, passwordlessAuthenticationState, rockContext );
                }

                // The code must be the one that was emailed for this
                // person, not just any code for the person's email.
                var isConfirmationSentToPerson = passwordlessAuthenticationState.ConfirmationPersonId == person.Id
                    && passwordlessAuthenticationState.ConfirmationCodeIssueDate.HasValue
                    && passwordlessAuthenticationState.ConfirmationCode.IsNotNullOrWhiteSpace();

                if ( !isConfirmationSentToPerson )
                {
                    return ActionBadRequest( "Code invalid or expired" );
                }

                var confirmationChallengeKey = PasswordlessAuthentication.AttemptLimiter.GetConfirmationChallengeKey( passwordlessAuthenticationState );

                if ( !PasswordlessAuthentication.AttemptLimiter.TryReserveAttempt( confirmationChallengeKey, passwordlessAuthenticationState.CodeLifetime ) )
                {
                    // Ends it again in case ending it on the last allowed wrong code failed.
                    EndPasswordlessAccountConfirmation( person, passwordlessAuthenticationState );

                    return ActionBadRequest( "Too many incorrect codes. Please request a new code." );
                }

                var isConfirmationCodeCorrect = string.Equals( box.Code.Trim(), passwordlessAuthenticationState.ConfirmationCode, StringComparison.OrdinalIgnoreCase );

                var confirmationRemoteAuthenticationSession = isConfirmationCodeCorrect
                    ? remoteAuthenticationSessionService.VerifyRemoteAuthenticationSession(
                        person.Email,
                        passwordlessAuthenticationState.ConfirmationCode,
                        passwordlessAuthenticationState.ConfirmationCodeIssueDate.Value,
                        passwordlessAuthenticationState.CodeLifetime )
                    : null;

                if ( confirmationRemoteAuthenticationSession == null )
                {
                    // The last allowed wrong code ends the confirmation, so every web node refuses it from now on.
                    if ( PasswordlessAuthentication.AttemptLimiter.IsLimitReached( confirmationChallengeKey ) )
                    {
                        EndPasswordlessAccountConfirmation( person, passwordlessAuthenticationState );
                    }

                    return ActionBadRequest( "Code invalid or expired" );
                }

                // A correct code is not a wrong guess, so it gives its attempt back.
                PasswordlessAuthentication.AttemptLimiter.ReleaseAttempt( confirmationChallengeKey );

                /*
                    10/15/2026 - MSE

                    The existing Person's email is proven by the emailed OTP.
                    The mobile number or email the individual started with is
                    proven by the registration code in the state (checked
                    above), which is only added after the code sent to it was
                    entered. A state from the send step, before anyone entered
                    the code, is refused.

                    So the passwordless login is for the started identifier.
                    This lets someone who shares a family email, or who
                    started with their own mobile number, link to their record
                    and sign in with that identifier next time. The started
                    mobile number is not added to the Person, so an existing
                    mobile number on the record is not replaced.

                    The login must also belong to the existing Person. If it
                    belongs to someone else the request is refused with the
                    same message as an invalid code, so it does not reveal
                    that the login exists.

                    Reason: Only link a passwordless login the codes prove.
                */
                var userLoginService = new UserLoginService( rockContext );
                var username = PasswordlessAuthentication.GetUsername( passwordlessAuthenticationState.UniqueIdentifier );
                userLogin = userLoginService.GetByUserName( username );

                if ( userLogin != null && userLogin.PersonId != person.Id )
                {
                    return ActionBadRequest( "Code invalid or expired" );
                }

                UpdatePerson( person, box.PersonInfo, rockContext );

                if ( userLogin == null )
                {
                    // Create new UserLogin for existing person.
                    userLogin = CreatePasswordlessUserLogin( person, username, rockContext );

                    isAccountCreated = true;
                }

                FinalizePasswordlessAuthentication( person, remoteAuthenticationSession, rockContext );
                FinalizePasswordlessAuthentication( person, confirmationRemoteAuthenticationSession, rockContext );

                PasswordlessAuthentication.AttemptLimiter.Reset( confirmationChallengeKey );
            }
            else
            {
                userLogin = CreateDatabaseUserLogin( person, false, box.AccountInfo.Username, box.AccountInfo.Password, rockContext );
                isAccountCreated = true;
            }

            if ( userLogin.IsConfirmed == false )
            {
                SendAccountConfirmationEmail( userLogin );

                return ActionOk( new AccountEntryRegisterResponseBox
                {
                    Step = AccountEntryStep.ConfirmationSent,
                    ConfirmationSentStepBag = new AccountEntryConfirmationSentStepBag
                    {
                        Caption = GetAttributeValue( AttributeKey.ConfirmCaption )
                    }
                } );
            }
            else
            {
                AuthenticateUser( userLogin );

                if ( isAccountCreated )
                {
                    SendAccountCreatedEmail( userLogin, person );
                }

                return ActionOk( new AccountEntryRegisterResponseBox
                {
                    Step = AccountEntryStep.Completed,
                    CompletedStepBag = new AccountEntryCompletedStepBag
                    {
                        Caption = GetSuccessCaption( person ),
                        RedirectUrl = GetRedirectUrlAfterRegistration(),
                        IsRedirectAutomatic = isFromPasswordlessAuthentication
                    }
                } );
            }
        }

        private void UpdatePerson( Person person, AccountEntryPersonInfoBag bag, RockContext rockContext )
        {

            // Save any attribute values
            person.LoadAttributes( rockContext );
            var personAttributes = GetAttributeCategoryAttributes( rockContext );
            person.SetPublicAttributeValues(
                bag.AttributeValues,
                this.GetCurrentPerson(),
                // Do not enforce security; otherwise, some attribute values may not be set for unauthenticated users.
                enforceSecurity: false,
                attributeFilter: a1 => personAttributes.Any( a => a.Guid == a1.Guid ) );
            person.SaveAttributeValues( rockContext );
        }

        /// <summary>
        /// Registers a new <see cref="Person"/> and a new <see cref="UserLogin"/> for that <see cref="Person"/>.
        /// </summary>
        /// <param name="box">The register request box.</param>
        /// <param name="config">The block configuration box.</param>
        /// <param name="rockContext">The Rock context.</param>
        private BlockActionResult RegisterNewPerson( AccountEntryRegisterRequestBox box, AccountEntryInitializationBox config, RockContext rockContext )
        {
            var isFromPasswordlessAuthentication = IsFromPasswordlessAuthentication( box, out var passwordlessAuthenticationState );
            RemoteAuthenticationSession remoteAuthenticationSession = null;

            /*
                10/15/2026 - MSE

                The passwordless state is verified before the person is
                created, so a refused state does not leave a new person
                behind. The remote authentication session is completed after
                the logins are created, so the same state cannot be used to
                register again.

                Reason: Passwordless state is not proof the code was entered.
            */
            if ( isFromPasswordlessAuthentication && !IsPasswordlessAuthenticationValid( passwordlessAuthenticationState, rockContext, out remoteAuthenticationSession ) )
            {
                return ActionBadRequest( "Code invalid or expired" );
            }

            var person = CreatePerson( box, config, rockContext );

            UserLogin userLogin;

            // Create confirmed UserLogin.
            if ( isFromPasswordlessAuthentication )
            {
                userLogin = CreatePasswordlessUserLogin( person, PasswordlessAuthentication.GetUsername( passwordlessAuthenticationState.UniqueIdentifier ), rockContext );

                /*  
                    10/19/2023 - JMH

                    Also create a Database login if the username and password were provided.
                    This will happen when the individual uses passwordless login for a new email/mobile phone,
                    and if 2FA is enabled in Security Settings for the individual's protection profile,
                    requiring that Rock also gather username & password for their next 2FA login.

                    Reason: Two-Factor Authentication
                 */
                if ( box.AccountInfo?.Username?.IsNotNullOrWhiteSpace() == true && box.AccountInfo.Password.IsNotNullOrWhiteSpace() )
                {
                    CreateDatabaseUserLogin( person, true, box.AccountInfo.Username, box.AccountInfo.Password, rockContext );
                }

                FinalizePasswordlessAuthentication( person, remoteAuthenticationSession, rockContext );
            }
            else
            {
                userLogin = CreateDatabaseUserLogin( person, true, box.AccountInfo.Username, box.AccountInfo.Password, rockContext );
            }

            AuthenticateUser( userLogin );

            SendAccountCreatedEmail( userLogin, person );

            return ActionOk( new AccountEntryRegisterResponseBox
            {
                Step = AccountEntryStep.Completed,
                CompletedStepBag = new AccountEntryCompletedStepBag
                {
                    Caption = GetSuccessCaption( person ),
                    RedirectUrl = GetRedirectUrlAfterRegistration(),
                    IsRedirectAutomatic = true
                }
            } );
        }

        /// <summary>
        /// Sends the account confirmation email.
        /// </summary>
        /// <param name="userLogin">The user login.</param>
        private void SendAccountConfirmationEmail( UserLogin userLogin )
        {
            try
            {
                var url = this.GetLinkedPageUrl( AttributeKey.ConfirmationPage );
                if ( url.IsNullOrWhiteSpace() )
                {
                    url = "/ConfirmAccount";
                }

                var mergeFields = GetMergeFields(
                    null,
                    new Dictionary<string, object>
                    {
                        { "ConfirmAccountUrl", this.RequestContext.RootUrlPath + url },
                        { "Person", userLogin.Person },
                        { "User", userLogin }
                    } );

                var message = new RockEmailMessage( GetAttributeValue( AttributeKey.ConfirmAccountTemplate ).AsGuid() );
                message.SetRecipients( new List<RockEmailMessageRecipient>
                {
                    new RockEmailMessageRecipient( userLogin.Person, mergeFields )
                } );
                message.AppRoot = "/";
                message.ThemeRoot = this.RequestContext.ResolveRockUrl( "~~/" );
                message.CreateCommunicationRecord = false;
                message.Send();
            }
            catch ( SystemException ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        /// <summary>
        /// Sends the account created email.
        /// </summary>
        /// <param name="userLogin">The user login that was created.</param>
        /// <param name="person">The person associated with the user login.</param>
        private void SendAccountCreatedEmail( UserLogin userLogin, Person person )
        {
            try
            {
                var url = this.GetLinkedPageUrl( AttributeKey.ConfirmationPage );
                if ( url.IsNullOrWhiteSpace() )
                {
                    url = "/ConfirmAccount";
                }

                var mergeObjects = GetMergeFields(
                    person,
                    new Dictionary<string, object>
                    {
                        { "ConfirmAccountUrl", this.RequestContext.RootUrlPath + url },
                        { "Person", person },
                        { "User", userLogin }
                    } );

                var emailMessage = new RockEmailMessage( GetAttributeValue( AttributeKey.AccountCreatedTemplate ).AsGuid() );
                emailMessage.AddRecipient( new RockEmailMessageRecipient( person, mergeObjects ) );
                emailMessage.AppRoot = "/";
                emailMessage.ThemeRoot = this.RequestContext.ResolveRockUrl( "~~/" );
                emailMessage.CreateCommunicationRecord = GetAttributeValue( AttributeKey.CreateCommunicationRecord ).AsBoolean();
                emailMessage.Send();
            }
            catch ( SystemException ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        /// <summary>
        /// Starts a new remote authentication session for the existing
        /// person's email and emails the one-time passcode to them.
        /// </summary>
        /// <param name="person">The existing person.</param>
        /// <param name="passwordlessAuthenticationState">The passwordless authentication state.</param>
        /// <param name="rockContext">The Rock context.</param>
        /// <returns>The response that shows the "Passwordless Confirmation Sent" step.</returns>
        private BlockActionResult SendPasswordlessAccountConfirmation( Person person, PasswordlessAuthenticationState passwordlessAuthenticationState, RockContext rockContext )
        {
            var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );
            var codeIssueDate = RockDateTime.Now;
            RemoteAuthenticationSession remoteAuthenticationSession;

            try
            {
                remoteAuthenticationSession = remoteAuthenticationSessionService.StartRemoteAuthenticationSession(
                    RequestContext.ClientInformation.IpAddress,
                    new SecuritySettingsService().SecuritySettings.PasswordlessSignInDailyIpThrottle,
                    person.Email,
                    codeIssueDate,
                    passwordlessAuthenticationState.CodeLifetime );

                rockContext.SaveChanges();
            }
            catch ( RemoteAuthenticationIpLimitReachedException )
            {
                return ActionBadRequest( "Unable to send a confirmation code. Please try again later." );
            }

            passwordlessAuthenticationState.ConfirmationPersonId = person.Id;
            passwordlessAuthenticationState.ConfirmationCode = remoteAuthenticationSession.Code;
            passwordlessAuthenticationState.ConfirmationCodeIssueDate = codeIssueDate;

            SendPasswordlessAccountConfirmationEmail( person, remoteAuthenticationSession.Code );

            return ActionOk( new AccountEntryRegisterResponseBox
            {
                Step = AccountEntryStep.PasswordlessConfirmationSent,
                PasswordlessConfirmationSentStepBag = new AccountEntryPasswordlessConfirmationSentStepBag
                {
                    Caption = GetAttributeValue( AttributeKey.ConfirmCaptionPasswordless ),
                    State = PasswordlessAuthentication.GetEncryptedAuthenticationState( passwordlessAuthenticationState )
                }
            } );
        }

        /// <summary>
        /// Ends the remote authentication session of the confirmation code emailed
        /// to the existing person, if it is still active, so its code is refused on
        /// every web node from now on.
        /// </summary>
        /// <param name="person">The existing person the confirmation code was emailed to.</param>
        /// <param name="passwordlessAuthenticationState">The passwordless authentication state that holds the confirmation code.</param>
        private void EndPasswordlessAccountConfirmation( Person person, PasswordlessAuthenticationState passwordlessAuthenticationState )
        {
            using ( var rockContext = new RockContext() )
            {
                var remoteAuthenticationSessionService = new RemoteAuthenticationSessionService( rockContext );
                var remoteAuthenticationSession = remoteAuthenticationSessionService.VerifyRemoteAuthenticationSession(
                    person.Email,
                    passwordlessAuthenticationState.ConfirmationCode,
                    passwordlessAuthenticationState.ConfirmationCodeIssueDate.Value,
                    passwordlessAuthenticationState.CodeLifetime );

                if ( remoteAuthenticationSession == null )
                {
                    return;
                }

                remoteAuthenticationSessionService.EndRemoteAuthenticationSession( remoteAuthenticationSession );
                rockContext.SaveChanges();
            }
        }

        /// <summary>
        /// Sends the account confirmation (passwordless) email.
        /// </summary>
        /// <param name="person">The person.</param>
        private void SendPasswordlessAccountConfirmationEmail( Person person, string code )
        {
            try
            {
                var mergeFields = GetMergeFields(
                    null,
                    new Dictionary<string, object>
                    {
                        { "Person", person },
                        { "Code", code }
                    } );

                var message = new RockEmailMessage( GetAttributeValue( AttributeKey.ConfirmAccountPasswordlessTemplate ).AsGuid() );
                message.SetRecipients( new List<RockEmailMessageRecipient>
                {
                    new RockEmailMessageRecipient( person, mergeFields )
                } );
                message.AppRoot = "/";
                message.ThemeRoot = this.RequestContext.ResolveRockUrl( "~~/" );
                message.CreateCommunicationRecord = false;
                message.Send();
            }
            catch ( SystemException ex )
            {
                ExceptionLogService.LogException( ex );
            }
        }

        #endregion
    }
}
