using System.Linq;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.Constants;
using Rock.ViewModels.Rest.Controls;
using Rock.ViewModels.Workflow;
using Rock.Web.Cache;
using Rock.Workflow;

namespace Rock.Tests.Integration.Workflow
{
    [TestClass]
    public class WorkflowPersonEntryProcessorTests : DatabaseTestsBase
    {
        private const int DatabaseWorkflowTypeId = 1_000;

        [TestMethod]
        [IsolatedTestDatabase]
        public void SameNameOfLoggedInPersonAndSpouse_UsesExistingPeople()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var personService = new PersonService( rockContext );
                var personAliasService = new PersonAliasService( rockContext );
                var config = PrepareTest( rockContext );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Ted",
                        LastName = "Decker",
                        Email = "ted@rocksolidchurchdemo.com"
                    },
                    Spouse = new PersonBasicEditorBag
                    {
                        FirstName = "Cynthia",
                        LastName = "Decker",
                        Email = "cindy@fakeinbox.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                var tedDecker = personService.Get( TestGuids.TestPeople.TedDecker );
                var cindyDecker = personService.Get( TestGuids.TestPeople.CindyDecker );

                processor.SetFormPersonEntryValues( config.Form, tedDecker.Id, personEntryValues, tedDecker, cindyDecker );

                var personAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.PersonAttribute.Key ).AsGuid();
                var spouseAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.SpouseAttribute.Key ).AsGuid();
                var formPerson = personAliasService.GetPerson( personAliasGuid );
                var formSpouse = personAliasService.GetPerson( spouseAliasGuid );

                // The specific test, is that Ted Decker is logged in. In the UI
                // we don't change anything. Ted and Cindy should be used.
                Assert.AreEqual( tedDecker.Id, formPerson.Id );
                Assert.AreEqual( cindyDecker.Id, formSpouse.Id );
                Assert.AreEqual( tedDecker.PrimaryFamilyId.Value, formPerson.PrimaryFamilyId.Value );
                Assert.AreEqual( tedDecker.PrimaryFamilyId.Value, formSpouse.PrimaryFamilyId.Value );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void MatchedNameOfPersonAndSpouse_UsesExistingPeople()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var personService = new PersonService( rockContext );
                var personAliasService = new PersonAliasService( rockContext );
                var config = PrepareTest( rockContext );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Craig",
                        LastName = "Lowe",
                        Email = "craig.lowe@example.org"
                    },
                    Spouse = new PersonBasicEditorBag
                    {
                        FirstName = "Tricia",
                        LastName = "Lowe",
                        Email = "trish@fakeinbox.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                var craigLowe = personService.Get( TestGuids.TestPeople.CraigLowe );
                var trishLowe = personService.GetSpouse( craigLowe );

                processor.SetFormPersonEntryValues( config.Form, craigLowe.Id, personEntryValues, null, null );

                var personAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.PersonAttribute.Key ).AsGuid();
                var spouseAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.SpouseAttribute.Key ).AsGuid();
                var formPerson = personAliasService.GetPerson( personAliasGuid );
                var formSpouse = personAliasService.GetPerson( spouseAliasGuid );

                // The specific test, nobody is logged in. In the UI we fill out
                // information for Craig and Trish Lowe. Craig and Trish should be
                // matched and used. (Ted Decker cannot be used: person matching
                // never considers people with a High or Extreme protection
                // profile, and Ted has Extreme in the sample data.)
                Assert.AreEqual( craigLowe.Id, formPerson.Id );
                Assert.AreEqual( trishLowe.Id, formSpouse.Id );
                Assert.AreEqual( craigLowe.PrimaryFamilyId.Value, formPerson.PrimaryFamilyId.Value );
                Assert.AreEqual( craigLowe.PrimaryFamilyId.Value, formSpouse.PrimaryFamilyId.Value );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void ChangingNameOfLoggedInPerson_CreatesNewPersonAndSpouseInNewFamily()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var personService = new PersonService( rockContext );
                var personAliasService = new PersonAliasService( rockContext );
                var config = PrepareTest( rockContext );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Scott",
                        LastName = "Smith",
                        Email = "ssmith@rocksolidchurchdemo.com"
                    },
                    Spouse = new PersonBasicEditorBag
                    {
                        FirstName = "Cynthia",
                        LastName = "Decker",
                        Email = "cindy@fakeinbox.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                var tedDecker = personService.Get( TestGuids.TestPeople.TedDecker );
                var cindyDecker = personService.Get( TestGuids.TestPeople.CindyDecker );

                processor.SetFormPersonEntryValues( config.Form, tedDecker.Id, personEntryValues, tedDecker, cindyDecker );

                var personAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.PersonAttribute.Key ).AsGuid();
                var spouseAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.SpouseAttribute.Key ).AsGuid();
                var formPerson = personAliasService.GetPerson( personAliasGuid );
                var formSpouse = personAliasService.GetPerson( spouseAliasGuid );

                // The specific test, is that Ted Decker is logged in. In the UI
                // we change his name to Scott Smith, but leave the spouse alone.
                // Scott Smith should be created as a new person in a new family.
                // The existing Cindy Decker record is left intact, no new spouse
                // is created for Scott.
                //
                // NOTE: We kno wthis might not be the ideal behavior, but it is
                // the best we could come up with and mirrors the legacy behavior.
                // Any change to this behavior should be reviewed carefully.
                Assert.AreNotEqual( tedDecker.Id, formPerson.Id );
                Assert.AreEqual( cindyDecker.Id, formSpouse.Id );
                Assert.AreNotEqual( tedDecker.PrimaryFamilyId.Value, formPerson.PrimaryFamilyId.Value );
                Assert.AreEqual( tedDecker.PrimaryFamilyId.Value, formSpouse.PrimaryFamilyId.Value );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void ChangingNameOfLoggedInSpouse_CreatesNewSpouseInSameFamily()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var personService = new PersonService( rockContext );
                var personAliasService = new PersonAliasService( rockContext );
                var config = PrepareTest( rockContext );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Ted",
                        LastName = "Decker",
                        Email = "ted@rocksolidchurchdemo.com"
                    },
                    Spouse = new PersonBasicEditorBag
                    {
                        FirstName = "Sandy",
                        LastName = "Smith",
                        Email = "sandy@fakeinbox.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                var tedDecker = personService.Get( TestGuids.TestPeople.TedDecker );
                var cindyDecker = personService.Get( TestGuids.TestPeople.CindyDecker );

                processor.SetFormPersonEntryValues( config.Form, tedDecker.Id, personEntryValues, tedDecker, cindyDecker );

                var personAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.PersonAttribute.Key ).AsGuid();
                var spouseAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.SpouseAttribute.Key ).AsGuid();
                var formPerson = personAliasService.GetPerson( personAliasGuid );
                var formSpouse = personAliasService.GetPerson( spouseAliasGuid );

                // The specific test, is that Ted Decker is logged in. In the UI
                // we change the spouse to Sandy Smith. Ted and Cindy's records
                // should be left alone, but Sandy should be created as a new record
                // in the same family as Ted and Cindy.
                //
                // NOTE: We kno wthis might not be the ideal behavior, but it is
                // the best we could come up with and mirrors the legacy behavior.
                // Any change to this behavior should be reviewed carefully.
                Assert.AreEqual( tedDecker.Id, formPerson.Id );
                Assert.AreNotEqual( cindyDecker.Id, formSpouse.Id );
                Assert.AreEqual( tedDecker.PrimaryFamilyId.Value, formPerson.PrimaryFamilyId.Value );
                Assert.AreEqual( tedDecker.PrimaryFamilyId.Value, formSpouse.PrimaryFamilyId.Value );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void ChangingNameOfLoggedInPersonToMatchedPerson_CreatesNewSpouseInMatchedFamily()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var personService = new PersonService( rockContext );
                var personAliasService = new PersonAliasService( rockContext );
                var config = PrepareTest( rockContext );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Craig",
                        LastName = "Lowe",
                        Email = "craig.lowe@example.org"
                    },
                    Spouse = new PersonBasicEditorBag
                    {
                        FirstName = "Cynthia",
                        LastName = "Decker",
                        Email = "cindy@fakeinbox.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                var tedDecker = personService.Get( TestGuids.TestPeople.TedDecker );
                var cindyDecker = personService.Get( TestGuids.TestPeople.CindyDecker );
                var craigLowe = personService.Get( TestGuids.TestPeople.CraigLowe );
                var trishLowe = personService.GetSpouse( craigLowe );

                processor.SetFormPersonEntryValues( config.Form, tedDecker.Id, personEntryValues, tedDecker, cindyDecker );

                var personAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.PersonAttribute.Key ).AsGuid();
                var spouseAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.SpouseAttribute.Key ).AsGuid();
                var formPerson = personAliasService.GetPerson( personAliasGuid );
                var formSpouse = personAliasService.GetPerson( spouseAliasGuid );

                // The specific test, is that Ted Decker is logged in. In the UI
                // we change his name to Craig Lowe, but leave the spouse alone.
                // We expect that Ted and Cindy are not modified. Craig is matched
                // to the existing Craig, and then a new spouse is created for him.
                // This results in 3 adults in the Lowe family. (Craig is used
                // because person matching never considers people with a High or
                // Extreme protection profile, and Bill Marble has High in the
                // sample data.)
                //
                // NOTE: We kno wthis might not be the ideal behavior, but it is
                // the best we could come up with and mirrors the legacy behavior.
                // Any change to this behavior should be reviewed carefully.
                Assert.AreEqual( craigLowe.Id, formPerson.Id );
                Assert.AreNotEqual( cindyDecker.Id, formSpouse.Id );
                Assert.AreNotEqual( trishLowe.Id, formSpouse.Id );
                Assert.AreEqual( craigLowe.PrimaryFamilyId.Value, formPerson.PrimaryFamilyId.Value );
                Assert.AreEqual( craigLowe.PrimaryFamilyId.Value, formSpouse.PrimaryFamilyId.Value );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void ChangingNameOfLoggedInSpouseToMatchedPerson_CreatesNewSpouseInOriginalFamily()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var personService = new PersonService( rockContext );
                var personAliasService = new PersonAliasService( rockContext );
                var config = PrepareTest( rockContext );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Ted",
                        LastName = "Decker",
                        Email = "ted@rocksolidchurchdemo.com"
                    },
                    Spouse = new PersonBasicEditorBag
                    {
                        FirstName = "Alisha",
                        LastName = "Marble",
                        Email = "alisha.marble@rocksolidchurchdemo.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                var tedDecker = personService.Get( TestGuids.TestPeople.TedDecker );
                var cindyDecker = personService.Get( TestGuids.TestPeople.CindyDecker );
                var alishaMarble = personService.Get( TestGuids.TestPeople.AlishaMarble );

                processor.SetFormPersonEntryValues( config.Form, tedDecker.Id, personEntryValues, tedDecker, cindyDecker );

                var personAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.PersonAttribute.Key ).AsGuid();
                var spouseAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.SpouseAttribute.Key ).AsGuid();
                var formPerson = personAliasService.GetPerson( personAliasGuid );
                var formSpouse = personAliasService.GetPerson( spouseAliasGuid );

                // The specific test, is that Ted Decker is logged in. In the UI
                // we change the spouse to Alisha Marble. Ted, Cindy and Alisha's
                // records should be left alone. A new Alisha Marble should be
                // created, in the same family as Ted and Cindy.
                //
                // NOTE: We kno wthis might not be the ideal behavior, but it is
                // the best we could come up with and mirrors the legacy behavior.
                // Any change to this behavior should be reviewed carefully.
                Assert.AreEqual( tedDecker.Id, formPerson.Id );
                Assert.AreNotEqual( cindyDecker.Id, formSpouse.Id );
                Assert.AreNotEqual( alishaMarble.Id, formSpouse.Id );
                Assert.AreEqual( tedDecker.PrimaryFamilyId.Value, formPerson.PrimaryFamilyId.Value );
                Assert.AreEqual( tedDecker.PrimaryFamilyId.Value, formSpouse.PrimaryFamilyId.Value );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void NewPersonAndEmptySpouse_DoesNotCreateSpouse()
        {
            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var personService = new PersonService( rockContext );
                var personAliasService = new PersonAliasService( rockContext );
                var config = PrepareTest( rockContext );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Test",
                        LastName = "Person",
                        Email = "test.person@rocksolidchurchdemo.com"
                    },
                    Spouse = new PersonBasicEditorBag()
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );
                var originalPersonCount = personService.Queryable().Count();

                processor.SetFormPersonEntryValues( config.Form, null, personEntryValues, null, null );

                var personAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.PersonAttribute.Key ).AsGuidOrNull();
                var spouseAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.SpouseAttribute.Key ).AsGuidOrNull();
                var newPersonCount = personService.Queryable().Count() - originalPersonCount;

                Assert.IsNotNull( personAliasGuid, "Person alias should be non-null." );
                Assert.IsNull( spouseAliasGuid, "Spouse alias should be null." );
                Assert.AreEqual( 1, newPersonCount, "Number of new person records should be 1." );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void CampusNotOffered_IsNotSaved()
        {
            using ( var rockContext = new RockContext() )
            {
                // A campus status filter that no campus has, so no campus is offered.
                var recordStatusActiveId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE.AsGuid(), rockContext ).Id;
                var config = PrepareTest( rockContext, form => form.PersonEntryCampusStatusValueId = recordStatusActiveId );
                var campus = CampusCache.All( rockContext ).First();

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Campus",
                        LastName = "NotOffered",
                        Email = "campus.notoffered@example.com"
                    },
                    CampusGuid = campus.Guid
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                processor.SetFormPersonEntryValues( config.Form, null, personEntryValues, null, null );

                var person = new PersonService( rockContext ).Queryable().Single( p => p.LastName == "NotOffered" );

                Assert.That.IsNull( person.PrimaryFamily.CampusId );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void MaritalStatusFromAnotherDefinedType_IsNotSaved()
        {
            using ( var rockContext = new RockContext() )
            {
                var config = PrepareTest( rockContext, form => form.PersonEntryMaritalStatusEntryOption = WorkflowActionFormPersonEntryOption.Optional );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Marital",
                        LastName = "OtherType",
                        Email = "marital.othertype@example.com"
                    },
                    MaritalStatusGuid = Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_PENDING.AsGuid()
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                processor.SetFormPersonEntryValues( config.Form, null, personEntryValues, null, null );

                var person = new PersonService( rockContext ).Queryable().Single( p => p.LastName == "OtherType" );

                Assert.That.IsNull( person.MaritalStatusValueId );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void MaritalStatusOffered_IsSaved()
        {
            using ( var rockContext = new RockContext() )
            {
                var config = PrepareTest( rockContext, form => form.PersonEntryMaritalStatusEntryOption = WorkflowActionFormPersonEntryOption.Optional );
                var marriedId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_MARITAL_STATUS_MARRIED.AsGuid(), rockContext ).Id;

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Marital",
                        LastName = "Offered",
                        Email = "marital.offered@example.com"
                    },
                    MaritalStatusGuid = Rock.SystemGuid.DefinedValue.PERSON_MARITAL_STATUS_MARRIED.AsGuid()
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                processor.SetFormPersonEntryValues( config.Form, null, personEntryValues, null, null );

                var person = new PersonService( rockContext ).Queryable().Single( p => p.LastName == "Offered" );

                Assert.That.AreEqual( marriedId, person.MaritalStatusValueId );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void SpouseWhenSpouseEntryHidden_IsNotCreated()
        {
            using ( var rockContext = new RockContext() )
            {
                var config = PrepareTest( rockContext, form => form.PersonEntrySpouseEntryOption = WorkflowActionFormPersonEntryOption.Hidden );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Spouse",
                        LastName = "Hidden",
                        Email = "spouse.hidden@example.com"
                    },
                    Spouse = new PersonBasicEditorBag
                    {
                        FirstName = "Unoffered",
                        LastName = "Hidden",
                        Email = "unoffered.hidden@example.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                processor.SetFormPersonEntryValues( config.Form, null, personEntryValues, null, null );

                var personService = new PersonService( rockContext );

                Assert.That.IsTrue( personService.Queryable().Any( p => p.FirstName == "Spouse" && p.LastName == "Hidden" ) );
                Assert.That.IsFalse( personService.Queryable().Any( p => p.FirstName == "Unoffered" && p.LastName == "Hidden" ) );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void EmailWhenTemplateHidesEmail_IsNotSaved()
        {
            using ( var rockContext = new RockContext() )
            {
                var config = PrepareTest( rockContext );

                var template = new WorkflowFormBuilderTemplate
                {
                    Name = "Email Hidden Template",
                    IsActive = true,
                    AllowPersonEntry = true,
                    PersonEntrySettingsJson = new Rock.Workflow.FormBuilder.FormPersonEntrySettings
                    {
                        Email = WorkflowActionFormPersonEntryOption.Hidden,
                        Gender = WorkflowActionFormPersonEntryOption.Required,
                        SpouseEntry = WorkflowActionFormPersonEntryOption.Hidden
                    }.ToJson()
                };

                new WorkflowFormBuilderTemplateService( rockContext ).Add( template );
                rockContext.SaveChanges();

                var workflowType = new WorkflowType
                {
                    Name = "Email Hidden Workflow Type",
                    WorkTerm = "Work",
                    IsActive = true,
                    FormBuilderTemplateId = template.Id
                };

                new WorkflowTypeService( rockContext ).Add( workflowType );
                rockContext.SaveChanges();

                config.Action.Activity.Workflow.WorkflowTypeId = workflowType.Id;

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Template",
                        LastName = "EmailHidden",
                        Email = "template.emailhidden@example.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                processor.SetFormPersonEntryValues( config.Form, null, personEntryValues, null, null );

                var person = new PersonService( rockContext ).Queryable().Single( p => p.LastName == "EmailHidden" );

                Assert.That.IsTrue( person.Email.IsNullOrWhiteSpace() );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void NewPersonWithTemplate_GetsTemplateStatuses()
        {
            using ( var rockContext = new RockContext() )
            {
                var config = PrepareTest( rockContext );
                var visitorId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_VISITOR.AsGuid(), rockContext ).Id;
                var pendingId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_PENDING.AsGuid(), rockContext ).Id;

                var template = new WorkflowFormBuilderTemplate
                {
                    Name = "Status Template",
                    IsActive = true,
                    AllowPersonEntry = true,
                    PersonEntrySettingsJson = new Rock.Workflow.FormBuilder.FormPersonEntrySettings
                    {
                        ConnectionStatusValueId = visitorId,
                        RecordStatusValueId = pendingId,
                        Email = WorkflowActionFormPersonEntryOption.Required,
                        SpouseEntry = WorkflowActionFormPersonEntryOption.Hidden
                    }.ToJson()
                };

                new WorkflowFormBuilderTemplateService( rockContext ).Add( template );
                rockContext.SaveChanges();

                var workflowType = new WorkflowType
                {
                    Name = "Status Workflow Type",
                    WorkTerm = "Work",
                    IsActive = true,
                    FormBuilderTemplateId = template.Id
                };

                new WorkflowTypeService( rockContext ).Add( workflowType );
                rockContext.SaveChanges();

                config.Action.Activity.Workflow.WorkflowTypeId = workflowType.Id;

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Template",
                        LastName = "Statuses",
                        Email = "template.statuses@example.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                processor.SetFormPersonEntryValues( config.Form, null, personEntryValues, null, null );

                var person = new PersonService( rockContext ).Queryable().Single( p => p.LastName == "Statuses" );

                Assert.That.AreEqual( visitorId, person.ConnectionStatusValueId );
                Assert.That.AreEqual( pendingId, person.RecordStatusValueId );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void NewSpouseWhenMaritalStatusHidden_BothAreMarried()
        {
            using ( var rockContext = new RockContext() )
            {
                var config = PrepareTest( rockContext );
                var marriedId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_MARITAL_STATUS_MARRIED.AsGuid(), rockContext ).Id;

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Husband",
                        LastName = "HiddenStatus",
                        Email = "husband.hiddenstatus@example.com"
                    },
                    Spouse = new PersonBasicEditorBag
                    {
                        FirstName = "Wife",
                        LastName = "HiddenStatus",
                        Email = "wife.hiddenstatus@example.com"
                    },
                    MaritalStatusGuid = Rock.SystemGuid.DefinedValue.PERSON_MARITAL_STATUS_SINGLE.AsGuid()
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );

                processor.SetFormPersonEntryValues( config.Form, null, personEntryValues, null, null );

                var people = new PersonService( rockContext ).Queryable().Where( p => p.LastName == "HiddenStatus" ).ToList();

                Assert.That.AreEqual( 2, people.Count );
                Assert.That.IsTrue( people.All( p => p.MaritalStatusValueId == marriedId ) );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void EmailWhenEmailHidden_IsNotUsedToMatch()
        {
            using ( var rockContext = new RockContext() )
            {
                var personAliasService = new PersonAliasService( rockContext );
                var config = PrepareTest( rockContext, form => form.PersonEntryEmailEntryOption = WorkflowActionFormPersonEntryOption.Hidden );

                var personEntryValues = new PersonEntryValuesBag
                {
                    Person = new PersonBasicEditorBag
                    {
                        FirstName = "Ted",
                        LastName = "Decker",
                        Email = "ted@rocksolidchurchdemo.com"
                    }
                };

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );
                var tedDecker = new PersonService( rockContext ).Get( TestGuids.TestPeople.TedDecker );

                processor.SetFormPersonEntryValues( config.Form, null, personEntryValues, null, null );

                var personAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.PersonAttribute.Key ).AsGuid();
                var formPerson = personAliasService.GetPerson( personAliasGuid );

                Assert.That.AreNotEqual( tedDecker.Id, formPerson.Id );
            }
        }

        [TestMethod]
        [IsolatedTestDatabase]
        public void HideIfKnownWithoutAutofill_UsesCurrentPerson()
        {
            using ( var rockContext = new RockContext() )
            {
                var personAliasService = new PersonAliasService( rockContext );
                var config = PrepareTest( rockContext, form =>
                {
                    form.PersonEntryHideIfCurrentPersonKnown = true;
                    form.PersonEntryAutofillCurrentPerson = false;
                } );

                var processor = new WorkflowPersonEntryProcessor( config.Action, rockContext );
                var tedDecker = new PersonService( rockContext ).Get( TestGuids.TestPeople.TedDecker );

                processor.SetFormPersonEntryValues( config.Form, tedDecker.Id, null, null, null );

                var personAliasGuid = config.Action.Activity.Workflow.GetAttributeValue( config.PersonAttribute.Key ).AsGuid();
                var formPerson = personAliasService.GetPerson( personAliasGuid );

                Assert.That.AreEqual( tedDecker.Id, formPerson.Id );
            }
        }

        private static TestConfiguration PrepareTest( RockContext rockContext, Action<WorkflowActionForm> configureForm = null )
        {
            var attributeService = new AttributeService( rockContext );

            var personFormAttribute = new Rock.Model.Attribute
            {
                EntityTypeId = EntityTypeCache.Get<Rock.Model.Workflow>( true, rockContext ).Id,
                FieldTypeId = 1,
                Name = "Test Person",
                Key = "TestPerson",
                EntityTypeQualifierColumn = "WorkflowTypeId",
                EntityTypeQualifierValue = DatabaseWorkflowTypeId.ToString()
            };

            var spouseFormAttribute = new Rock.Model.Attribute
            {
                EntityTypeId = EntityTypeCache.Get<Rock.Model.Workflow>( true, rockContext ).Id,
                FieldTypeId = 1,
                Name = "Test Spouse",
                Key = "TestSpouse",
                EntityTypeQualifierColumn = "WorkflowTypeId",
                EntityTypeQualifierValue = DatabaseWorkflowTypeId.ToString()
            };

            attributeService.Add( personFormAttribute );
            attributeService.Add( spouseFormAttribute );

            rockContext.SaveChanges();

            var form = new WorkflowActionForm
            {
                PersonEntryPersonAttributeGuid = personFormAttribute.Guid,
                PersonEntrySpouseAttributeGuid = spouseFormAttribute.Guid,
                PersonEntryAutofillCurrentPerson = true,
                PersonEntryRecordStatusValueId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_RECORD_STATUS_ACTIVE.AsGuid(), rockContext ).Id,
                PersonEntryConnectionStatusValueId = DefinedValueCache.Get( Rock.SystemGuid.DefinedValue.PERSON_CONNECTION_STATUS_PARTICIPANT.AsGuid(), rockContext ).Id,
                PersonEntryCampusIsVisible = true,
                PersonEntryGenderEntryOption = WorkflowActionFormPersonEntryOption.Required,
                PersonEntryEmailEntryOption = WorkflowActionFormPersonEntryOption.Required,
                PersonEntrySpouseLabel = "Spouse",
                PersonEntrySpouseEntryOption = WorkflowActionFormPersonEntryOption.Required,
            };

            configureForm?.Invoke( form );

            var formCache = new WorkflowActionFormCache();
            formCache.SetFromEntity( form );

            var action = new WorkflowAction
            {
                Activity = new WorkflowActivity
                {
                    Workflow = new Rock.Model.Workflow
                    {
                        WorkflowTypeId = DatabaseWorkflowTypeId
                    }
                }
            };
            action.Activity.Workflow.LoadAttributes( rockContext );

            return new TestConfiguration
            {
                PersonAttribute = personFormAttribute,
                SpouseAttribute = spouseFormAttribute,
                Action = action,
                Form = formCache
            };
        }

        private class TestConfiguration
        {
            public Rock.Model.Attribute PersonAttribute { get; set; }

            public Rock.Model.Attribute SpouseAttribute { get; set; }

            public WorkflowAction Action { get; set; }

            public WorkflowActionFormCache Form { get; set; }
        }
    }
}
