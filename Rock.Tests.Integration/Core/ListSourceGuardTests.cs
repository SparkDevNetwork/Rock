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
#if NETFRAMEWORK
using System.Data.Entity.Infrastructure;
#endif
using System.IO;
using System.Linq;
#if NETFRAMEWORK
using System.Web;
using System.Web.UI.WebControls;
#endif

#if NET
using Microsoft.EntityFrameworkCore;
#endif
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using Rock.Attribute;
using Rock.Blocks;
using Rock.Blocks.Engagement;
using Rock.Blocks.WorkFlow.FormBuilder;
using Rock.Blocks.Workflow.FormBuilder;
using Rock.Data;
#if NET
using Rock.Enums.Group;
#endif
using Rock.Field;
using Rock.Field.Types;
using Rock.Lava;
using Rock.Model;
using Rock.Model.Groups.Group.Options;
using Rock.Net;
using Rock.Security;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility.EntityCoding;
using Rock.ViewModels.Blocks.Engagement.ConnectionOpportunityDetail;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;
#if NETFRAMEWORK
using Rock.Web.UI;
using Rock.Web.UI.Controls;
#endif

// DatabaseTestsBase is in this namespace on newer branches of Rock.
namespace Rock.Tests.Integration.TestFramework.Database
{
}

// The form list block is in one of these, depending on the branch of Rock.
namespace Rock.Blocks.WorkFlow.FormBuilder
{
}

namespace Rock.Blocks.Workflow.FormBuilder
{
}

namespace Rock.Tests.Integration.Core
{
    using Attribute = Rock.Model.Attribute;
    using FieldType = Rock.Model.FieldType;
    using HttpStatusCode = System.Net.HttpStatusCode;

    /// <summary>
    /// Tests the check that is made on list source settings when they are saved.
    /// </summary>
    [TestClass]
    public class ListSourceGuardTests : DatabaseTestsBase
    {
        #region Constants

        private const string Sql = "SELECT [Guid] AS [Value], [Name] AS [Text] FROM [Campus]";

        private const string Lava = "{% for i in (1..3) %}{{ i }},{% endfor %}";

        private const string PlainList = "1^One,2^Two";

        private const string TextFieldTypeGuid = SystemGuid.FieldType.TEXT;

        private const string SelectSingleFieldTypeGuid = SystemGuid.FieldType.SINGLE_SELECT;

        private const string SelectMultiFieldTypeGuid = SystemGuid.FieldType.MULTI_SELECT;

        private const string ValueListFieldTypeGuid = SystemGuid.FieldType.VALUE_LIST;

        private const string KeyValueListFieldTypeGuid = SystemGuid.FieldType.KEY_VALUE_LIST;

        private const string InheritedFieldTypeGuid = "0B0C2F57-1C5C-4E0A-9C0B-3C1B6E5A7D11";

        private const string UnknownFieldTypeGuid = "0B0C2F57-1C5C-4E0A-9C0B-3C1B6E5A7D12";

        private const string TestColumn = "ListSourceGuardTest";

        #endregion

        #region Test Setup

        private static Person _person;

        private static Person _administrator;

        private static Person _inactiveAdministrator;

        [ClassInitialize]
        public static void Initialize( TestContext context )
        {
            AddFieldType( InheritedFieldTypeGuid, typeof( InheritedSelectFieldType ).FullName );
            AddFieldType( UnknownFieldTypeGuid, "Rock.Tests.FieldTypeThatDoesNotExist" );

            _person = AddPerson( null );
            _administrator = AddPerson( GroupMemberStatus.Active );
            _inactiveAdministrator = AddPerson( GroupMemberStatus.Inactive );

            RockCache.ClearAllCachedItems( false );
        }

        [TestCleanup]
        public void ListSourceGuardTestCleanup()
        {
#if NETFRAMEWORK
            HttpContext.Current = null;
#else
            new RockRequestContextAccessor().RockRequestContext = null;
#endif
        }

        #endregion

        #region Added Qualifiers

        [TestMethod]
        [DataRow( SelectSingleFieldTypeGuid, "values", Sql )]
        [DataRow( SelectSingleFieldTypeGuid, "values", Lava )]
        [DataRow( SelectSingleFieldTypeGuid, "VALUES", Sql )]
        [DataRow( SelectSingleFieldTypeGuid, "customvalues", Sql )]
        [DataRow( SelectMultiFieldTypeGuid, "values", Sql )]
        [DataRow( ValueListFieldTypeGuid, "customvalues", Sql )]
        [DataRow( ValueListFieldTypeGuid, "values", Sql )]
        [DataRow( KeyValueListFieldTypeGuid, "customvalues", Lava )]
        [DataRow( KeyValueListFieldTypeGuid, "values", Sql )]
        [DataRow( InheritedFieldTypeGuid, "values", Sql )]
        [DataRow( UnknownFieldTypeGuid, "values", Sql )]
        public void SaveChanges_WithAddedDynamicList_IsRejectedForEveryoneButAdministrators( string fieldTypeGuid, string key, string value )
        {
            foreach ( var disablePrePostProcessing in new[] { false, true } )
            {
                foreach ( var person in new[] { null, _person } )
                {
                    SetCurrentPerson( person );

                    AssertRejected( context => context.Set<Attribute>().Add( CreateAttribute( fieldTypeGuid, key, value ) ), disablePrePostProcessing );
                }

                SetCurrentPerson( _administrator );

                AssertSaved( context => context.Set<Attribute>().Add( CreateAttribute( fieldTypeGuid, key, value ) ), disablePrePostProcessing );
            }
        }

        [TestMethod]
        [DataRow( SelectSingleFieldTypeGuid, "values", PlainList )]
        [DataRow( SelectSingleFieldTypeGuid, "values", "" )]
        [DataRow( SelectSingleFieldTypeGuid, "values", null )]
        [DataRow( SelectSingleFieldTypeGuid, "values", "Select one,Select two" )]
        [DataRow( SelectSingleFieldTypeGuid, "values", "1/2,{" )]
        [DataRow( SelectSingleFieldTypeGuid, "fieldtype", Sql )]
        [DataRow( TextFieldTypeGuid, "values", Sql )]
        public void SaveChanges_WithAddedSettingThatIsNotDynamicList_IsSavedForAnyone( string fieldTypeGuid, string key, string value )
        {
            AssertSaved( context => context.Set<Attribute>().Add( CreateAttribute( fieldTypeGuid, key, value ) ), false );
            AssertSaved( context => context.Set<Attribute>().Add( CreateAttribute( fieldTypeGuid, key, value ) ), true );
        }

        [TestMethod]
        public void SaveChanges_WithQualifierAddedToTrackedAttribute_UsesFieldTypeOfTrackedAttribute()
        {
            AssertRejected( context =>
            {
                var attribute = AddSavedAttribute( context, SelectSingleFieldTypeGuid );
                context.Set<AttributeQualifier>().Add( new AttributeQualifier { AttributeId = attribute.Id, Key = "values", Value = Sql } );
            } );

            AssertSaved( context =>
            {
                var attribute = AddSavedAttribute( context, TextFieldTypeGuid );
                context.Set<AttributeQualifier>().Add( new AttributeQualifier { AttributeId = attribute.Id, Key = "values", Value = Sql } );
            }, true );
        }

        [TestMethod]
        public void SaveChanges_WithQualifierAddedToUntrackedAttribute_UsesFieldTypeOfCachedAttribute()
        {
            var textAttributeId = AddSavedAttribute( TextFieldTypeGuid );
            var listAttributeId = AddSavedAttribute( SelectSingleFieldTypeGuid );

            AssertSaved( context => context.Set<AttributeQualifier>().Add( new AttributeQualifier { AttributeId = textAttributeId, Key = "values", Value = Sql } ), true );
            AssertRejected( context => context.Set<AttributeQualifier>().Add( new AttributeQualifier { AttributeId = listAttributeId, Key = "values", Value = Sql } ) );
        }

        [TestMethod]
        public void SaveChanges_WithAutoDetectChangesDisabled_StillChecksWhatIsSaved()
        {
            AssertRejected( context =>
            {
                SetAutoDetectChanges( context, false );
                context.Set<Attribute>().Add( CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql ) );
            } );
        }

        [TestMethod]
        [DataRow( true )]
        [DataRow( false )]
        public void SaveChanges_WithCheckedQualifier_KeepsAutoDetectChangesSetting( bool isEnabled )
        {
            Func<bool> getIsEnabled = null;

            void AddQualifier( RockContext context )
            {
                getIsEnabled = GetAutoDetectChangesReader( context );
                SetAutoDetectChanges( context, isEnabled );
                context.Set<Attribute>().Add( CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql ) );
            }

            AssertRejected( AddQualifier );
            Assert.AreEqual( isEnabled, getIsEnabled() );

            SetCurrentPerson( _administrator );

            AssertSaved( AddQualifier, true );
            Assert.AreEqual( isEnabled, getIsEnabled() );
        }

        [TestMethod]
        public void SaveChanges_WithRejectedQualifier_HasMessageThatNamesSettingWithoutContent()
        {
            var exception = AssertRejected( context => context.Set<Attribute>().Add( CreateAttribute( ValueListFieldTypeGuid, "customvalues", Sql ) ) );

            Assert.AreEqual( "The 'Favorite Color' attribute can't be saved because its 'Custom Values' setting contains SQL or Lava. Only Rock Administrators can add or change SQL or Lava in this setting.", exception.Message );
            Assert.AreEqual( "Value", exception.PropertyName );
            Assert.AreEqual( typeof( AttributeQualifier ), exception.ReflectedType );
        }

        [TestMethod]
        public void SaveChanges_WithHtmlInAttributeName_HasMessageWithoutHtml()
        {
            var exception = AssertRejected( context =>
            {
                var attribute = CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql );

                attribute.Name = "<b\n>Color</b> & Size";
                context.Set<Attribute>().Add( attribute );
            } );

            Assert.StartsWith( "The 'b\nColor/b & Size' attribute can't be saved", exception.Message );
        }

        [TestMethod]
        public void SaveChanges_WithCurrentPersonFromDisposedContext_StillChecksPerson()
        {
            Person GetDetachedPerson( Person person )
            {
                using ( var context = new RockContext() )
                {
                    return new PersonService( context ).Queryable().Single( p => p.Id == person.Id );
                }
            }

            void AddAttribute( RockContext context )
            {
                context.Set<Attribute>().Add( CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql ) );
            }

            SetCurrentPerson( GetDetachedPerson( _person ) );
            AssertRejected( AddAttribute );

            SetCurrentPerson( GetDetachedPerson( _administrator ) );
            AssertSaved( AddAttribute, true );
        }

        [TestMethod]
        public void SaveChanges_WithInactiveAdministrator_IsRejected()
        {
            SetCurrentPerson( _inactiveAdministrator );

            AssertRejected( context => context.Set<Attribute>().Add( CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql ) ) );
        }

        #endregion

        #region Modified Qualifiers

        [TestMethod]
        public void SaveChanges_WithValueChangedToDynamicList_IsRejected()
        {
            AssertRejected( context => AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", PlainList ).Value = Sql, false );
            AssertRejected( context => AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", PlainList ).Value = Sql, true );
            AssertRejected( context => AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", Sql ).Value = Sql + " WHERE 1=1" );

            SetCurrentPerson( _administrator );

            AssertSaved( context => AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", PlainList ).Value = Sql, true );
        }

        [TestMethod]
        public void SaveChanges_WithKeyChangedToListSource_IsRejected()
        {
            AssertRejected( context => AddSavedQualifier( context, SelectSingleFieldTypeGuid, "other", Sql ).Key = "values" );
        }

        [TestMethod]
        public void SaveChanges_WithQualifierMovedToListAttribute_IsRejected()
        {
            var listAttributeId = AddSavedAttribute( SelectSingleFieldTypeGuid );

            AssertRejected( context => AddSavedQualifier( context, TextFieldTypeGuid, "values", Sql ).AttributeId = listAttributeId );
        }

        [TestMethod]
        public void SaveChanges_WithQualifierMovedToNewListAttribute_IsRejected()
        {
            AssertRejected( context =>
            {
                var qualifier = AddSavedQualifier( context, TextFieldTypeGuid, "values", Sql );

                AddTracked( context, CreateAttribute( SelectSingleFieldTypeGuid, "other", "1" ) ).AttributeQualifiers.Add( qualifier );
            } );
        }

        [TestMethod]
        public void SaveChanges_WithExistingDynamicListThatDidNotChange_IsSavedForAnyone()
        {
            AssertSaved( context => AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", Sql ).IsSystem = true, true );
            AssertSaved( context => AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", Sql ).Attribute.Name = "New Name", true );
        }

        [TestMethod]
        public void SaveChanges_WithDynamicListChangedToPlainListOrDeleted_IsSavedForAnyone()
        {
            AssertSaved( context => AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", Sql ).Value = PlainList, true );
            AssertSaved( context => context.Set<AttributeQualifier>().Remove( AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", Sql ) ), true );
        }

        [TestMethod]
        public void SaveChanges_WithQualifierReplacedByIdenticalOne_IsRejected()
        {
            AssertRejected( context =>
            {
                var qualifier = AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", Sql );
                var attribute = qualifier.Attribute;

                context.Set<AttributeQualifier>().Remove( qualifier );
                attribute.AttributeQualifiers.Add( new AttributeQualifier { Key = "values", Value = Sql } );
            } );
        }

        #endregion

        #region Field Type Changes

        [TestMethod]
        public void SaveChanges_WithFieldTypeChangedToList_ChecksSavedQualifiers()
        {
            // The qualifiers are not loaded, so the check has to find them.
            void ChangeFieldType( RockContext context )
            {
                var attributeId = AddSavedAttribute( TextFieldTypeGuid, "values", Sql );

                context.Set<Attribute>().Single( a => a.Id == attributeId ).FieldTypeId = GetFieldTypeId( SelectSingleFieldTypeGuid );
            }

            AssertRejected( ChangeFieldType, false );
            AssertRejected( ChangeFieldType, true );

            SetCurrentPerson( _administrator );

            AssertSaved( ChangeFieldType, true );
        }

        [TestMethod]
        public void SaveChanges_WithFieldTypeChangedToListWhileQualifierIsDeletedOrCleared_IsSavedForAnyone()
        {
            AssertSaved( context =>
            {
                var qualifier = AddSavedQualifier( context, TextFieldTypeGuid, "values", Sql );

                qualifier.Attribute.FieldTypeId = GetFieldTypeId( SelectSingleFieldTypeGuid );
                qualifier.Value = PlainList;
            }, true );

            AssertSaved( context =>
            {
                var qualifier = AddSavedQualifier( context, TextFieldTypeGuid, "values", Sql );

                qualifier.Attribute.FieldTypeId = GetFieldTypeId( SelectSingleFieldTypeGuid );
                context.Set<AttributeQualifier>().Remove( qualifier );
            }, true );
        }

        [TestMethod]
        public void SaveChanges_WithFieldTypeChangedToOtherFieldTypeOrPlainList_IsSavedForAnyone()
        {
            AssertSaved( context => AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", Sql ).Attribute.FieldTypeId = GetFieldTypeId( TextFieldTypeGuid ), true );
            AssertSaved( context => AddSavedQualifier( context, TextFieldTypeGuid, "values", PlainList ).Attribute.FieldTypeId = GetFieldTypeId( SelectSingleFieldTypeGuid ), true );
        }

        [TestMethod]
        public void SaveChanges_WithFieldTypeChangedToList_NeedsTrustOnAttributeAndQualifier()
        {
            void ChangeFieldType( RockContext context, bool markAttribute, bool markQualifier )
            {
                var qualifier = AddSavedQualifier( context, TextFieldTypeGuid, "values", Sql );

                qualifier.Attribute.FieldTypeId = GetFieldTypeId( SelectSingleFieldTypeGuid );

                if ( markAttribute )
                {
                    context.MarkTrusted( qualifier.Attribute, TrustReason.CompiledCode );
                }

                if ( markQualifier )
                {
                    context.MarkTrusted( qualifier, TrustReason.CompiledCode );
                }
            }

            AssertRejected( context => ChangeFieldType( context, false, false ) );
            AssertRejected( context => ChangeFieldType( context, true, false ) );
            AssertRejected( context => ChangeFieldType( context, false, true ) );
            AssertSaved( context => ChangeFieldType( context, true, true ), true );
        }

        #endregion

        #region Trust Marks

        [TestMethod]
        public void MarkTrusted_WithReasonThatDoesNotFitOverload_Throws()
        {
            using ( var context = new RockContext() )
            {
                var qualifier = new AttributeQualifier();

                AssertThrows<ArgumentException>( () => context.MarkTrusted( qualifier, TrustReason.VerbatimCopy ) );
                AssertThrows<ArgumentException>( () => context.MarkTrusted( qualifier, TrustReason.CompiledCode, 1 ) );
                AssertThrows<ArgumentNullException>( () => context.MarkTrusted( null, TrustReason.CompiledCode ) );
            }
        }

        [TestMethod]
        public void MarkTrusted_WithEntityThatNoGuardChecks_StoresNothing()
        {
            using ( var context = new RockContext() )
            {
                var group = new Group();

                context.MarkTrusted( group, TrustReason.CompiledCode );

                Assert.IsNull( context.GetTrustMark( group ) );
            }
        }

        [TestMethod]
        public void SaveChanges_WithQualifierMarkedAsCompiledCode_IsSavedForAnyone()
        {
            void AddAttribute( RockContext context, bool isMarked )
            {
                var attribute = CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql );

                context.Set<Attribute>().Add( attribute );

                if ( isMarked )
                {
                    context.MarkTrusted( attribute.AttributeQualifiers.Single(), TrustReason.CompiledCode );
                }
            }

            foreach ( var disablePrePostProcessing in new[] { false, true } )
            {
                AssertRejected( context => AddAttribute( context, false ), disablePrePostProcessing );
                AssertSaved( context => AddAttribute( context, true ), disablePrePostProcessing );
            }
        }

        [TestMethod]
        public void SaveChanges_WithValueOrKeyChangedAfterMark_IsRejected()
        {
            AssertRejected( context =>
            {
                var attribute = CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql );
                context.Set<Attribute>().Add( attribute );

                var qualifier = attribute.AttributeQualifiers.Single();

                context.MarkTrusted( qualifier, TrustReason.CompiledCode );
                qualifier.Value += " WHERE 1=1";
            } );

            AssertRejected( context =>
            {
                var attribute = CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql );
                context.Set<Attribute>().Add( attribute );

                var qualifier = attribute.AttributeQualifiers.Single();

                context.MarkTrusted( qualifier, TrustReason.CompiledCode );
                qualifier.Key = "customvalues";
            } );
        }

        [TestMethod]
        public void SaveChanges_WithMarkOnOneQualifier_DoesNotTrustOthers()
        {
            AssertRejected( context =>
            {
                var trusted = AddTracked( context, CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql ) );

                context.Set<Attribute>().Add( CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql ) );
                context.MarkTrusted( trusted.AttributeQualifiers.Single(), TrustReason.CompiledCode );
            } );
        }

        [TestMethod]
        public void SaveChanges_WithVerbatimCopy_IsSavedOnlyWhenItMatchesSavedSource()
        {
            var savedId = GetQualifiers( AddSavedAttribute( SelectSingleFieldTypeGuid, "values", Sql ) ).Single().Id;

            void AddCopy( RockContext context, string key, string value, int? sourceId )
            {
                var attribute = CreateAttribute( SelectSingleFieldTypeGuid, key, value );

                context.Set<Attribute>().Add( attribute );

                if ( sourceId.HasValue )
                {
                    context.MarkTrusted( attribute.AttributeQualifiers.Single(), TrustReason.VerbatimCopy, sourceId.Value );
                }
            }

            foreach ( var disablePrePostProcessing in new[] { false, true } )
            {
                AssertSaved( context => AddCopy( context, "values", Sql, savedId ), disablePrePostProcessing );

                AssertRejected( context => AddCopy( context, "values", Sql, null ), disablePrePostProcessing );
                AssertRejected( context => AddCopy( context, "values", Sql + " WHERE 1=1", savedId ), disablePrePostProcessing );
                AssertRejected( context => AddCopy( context, "values", Sql.ToLower(), savedId ), disablePrePostProcessing );
                AssertRejected( context => AddCopy( context, "customvalues", Sql, savedId ), disablePrePostProcessing );
                AssertRejected( context => AddCopy( context, "values", Sql, int.MaxValue ), disablePrePostProcessing );
            }
        }

        [TestMethod]
        public void SaveChanges_WithVerbatimCopyOfSourceThatIsChangedButNotSaved_IsRejected()
        {
            AssertRejected( context =>
            {
                var source = AddSavedQualifier( context, SelectSingleFieldTypeGuid, "values", PlainList );

                SetAutoDetectChanges( context, false );

                var copy = AddTracked( context, CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql ) );

                source.Value = Sql;
                context.MarkTrusted( copy.AttributeQualifiers.Single(), TrustReason.VerbatimCopy, source.Id );
            } );
        }

#if REVIEW_NETFRAMEWORK
        // This counts queries with Database.Log, which EF Core does not have.
        [TestMethod]
        public void SaveChanges_WithManyVerbatimCopies_LoadsSourcesWithOneQuery()
        {
            var sources = Enumerable.Range( 0, 10 )
                .SelectMany( i => GetQualifiers( AddSavedAttribute( SelectSingleFieldTypeGuid, "values", Sql + " -- " + i ) ) )
                .ToList();

            var queryCount = 0;

            AssertSaved( context =>
            {
                foreach ( var source in sources )
                {
                    var attribute = AddTracked( context, CreateAttribute( SelectSingleFieldTypeGuid, "values", source.Value ) );

                    context.MarkTrusted( attribute.AttributeQualifiers.Single(), TrustReason.VerbatimCopy, source.Id );
                }

                context.Database.Log = sql => queryCount += sql.Contains( "FROM [dbo].[AttributeQualifier] AS" ) ? 1 : 0;
            }, true );

            Assert.AreEqual( 1, queryCount );
        }
#endif

        [TestMethod]
        public void SaveChanges_WithSuccess_RemovesMarksOfSavedEntitiesOnly()
        {
            using ( var context = new RockContext() )
            {
                var attribute = AddTracked( context, CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql ) );
                var savedQualifier = attribute.AttributeQualifiers.Single();
                var otherQualifier = new AttributeQualifier { Key = "values", Value = Sql };

                context.MarkTrusted( savedQualifier, TrustReason.CompiledCode );
                context.MarkTrusted( otherQualifier, TrustReason.CompiledCode );

                context.SaveChanges( true );

                Assert.IsNull( context.GetTrustMark( savedQualifier ) );
                Assert.IsNotNull( context.GetTrustMark( otherQualifier ) );

                // The earlier mark must not cover a later change.
                savedQualifier.Value = Sql + " WHERE 1=1";
                AssertThrows<PropertyValidationException>( () => context.SaveChanges( true ) );
            }
        }

        #endregion

        #region Bulk Insert

        [TestMethod]
        public void BulkInsert_WithDynamicList_IsSavedOnlyWithTrust()
        {
            var listAttributeId = AddSavedAttribute( SelectSingleFieldTypeGuid );
            var textAttributeId = AddSavedAttribute( TextFieldTypeGuid );

            void Insert( int attributeId, string value, bool isMarked, Action<RockContext, List<AttributeQualifier>> insert )
            {
                using ( var context = new RockContext() )
                {
                    var qualifier = new AttributeQualifier { AttributeId = attributeId, Key = "values", Value = value };

                    if ( isMarked )
                    {
                        context.MarkTrusted( qualifier, TrustReason.CompiledCode );
                    }

                    insert( context, new List<AttributeQualifier> { qualifier } );
                }
            }

            void AssertInsertRejected( Action<RockContext, List<AttributeQualifier>> insert )
            {
                AssertThrows<PropertyValidationException>( () => Insert( listAttributeId, Sql, false, insert ) );
                Assert.IsEmpty( GetQualifiers( listAttributeId ) );
            }

            void AssertInsertSaved( int attributeId, string value, bool isMarked )
            {
                Insert( attributeId, value, isMarked, ( context, qualifiers ) => context.BulkInsert( qualifiers ) );

                Assert.AreEqual( value, GetQualifiers( attributeId ).Single().Value );
                DeleteQualifiers( attributeId );
            }

            AssertInsertRejected( ( context, qualifiers ) => context.BulkInsert( qualifiers ) );
            AssertInsertRejected( ( context, qualifiers ) => context.BulkInsert( qualifiers, true ) );
            AssertInsertRejected( ( context, qualifiers ) => context.BulkInsert( qualifiers, false ) );
            AssertInsertRejected( ( context, qualifiers ) => context.BulkInsertWithConditionalCacheUse( qualifiers, false ) );

            AssertInsertSaved( listAttributeId, PlainList, false );
            AssertInsertSaved( textAttributeId, Sql, false );
            AssertInsertSaved( listAttributeId, Sql, true );

            SetCurrentPerson( _administrator );

            AssertInsertSaved( listAttributeId, Sql, false );
        }

        #endregion

        #region Attribute Helper

        [TestMethod]
        [DataRow( "SELECT 1 AS [Value]\r\nFROM [Campus]", false )]
        [DataRow( "SELECT 1 AS [Value]\nFROM [Campus]\n", false )]
        [DataRow( "SELECT 2 AS [Value]\nFROM [Campus]", true )]
        public void SaveAttributeEdits_OnlyTreatsRealChangesAsEdits( string postedValue, bool isRejected )
        {
            const string savedValue = "SELECT 1 AS [Value]\nFROM [Campus]";

            SetCurrentPerson( _person );

            var attributeId = AddSavedAttribute( SelectSingleFieldTypeGuid, "values", savedValue );
            var edits = CreateAttribute( SelectSingleFieldTypeGuid, "values", postedValue );

            edits.Id = attributeId;
            edits.Name = "Renamed";

            using ( var context = new RockContext() )
            {
                void Save() => Rock.Attribute.Helper.SaveAttributeEdits( edits, null, TestColumn, "1", context );

                if ( isRejected )
                {
                    AssertThrows<PropertyValidationException>( ( Action ) Save );
                }
                else
                {
                    Save();
                }
            }

            Assert.AreEqual( isRejected ? "Favorite Color" : "Renamed", GetAttribute( attributeId ).Name );
            Assert.AreEqual( savedValue, GetQualifiers( attributeId ).Single().Value );
        }

        [TestMethod]
        public void SaveAttributeEdits_WithMarkedQualifiers_HandsMarksToSavedRows()
        {
            var sourceId = GetQualifiers( AddSavedAttribute( SelectSingleFieldTypeGuid, "values", Sql ) ).Single().Id;

            List<Attribute> SaveCopies( bool isMarked )
            {
                // Each attribute is saved on its own, so this also verifies that
                // the first save doesn't drop the mark of the second attribute.
                var copies = new List<Attribute>
                {
                    CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql ),
                    CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql )
                };

                using ( var context = new RockContext() )
                {
                    foreach ( var qualifier in copies.SelectMany( a => a.AttributeQualifiers ).Where( _ => isMarked ) )
                    {
                        context.MarkTrusted( qualifier, TrustReason.VerbatimCopy, sourceId );
                    }

                    // This deletes all other attributes that have the same
                    // qualifier value, so use one that other tests don't.
                    Rock.Attribute.Helper.SaveAttributeEdits( copies, null, TestColumn, "copies", context );
                }

                return copies;
            }

            AssertThrows<PropertyValidationException>( () => SaveCopies( false ) );

            foreach ( var copy in SaveCopies( true ) )
            {
                Assert.AreEqual( Sql, GetQualifiers( GetAttribute( copy.Guid ).Id ).Single().Value );
            }
        }

        [TestMethod]
        public void UpdateAttribute_WithSqlDeclaredInCode_IsSavedWithoutPerson()
        {
            var qualifierValue = Guid.NewGuid().ToString();

            using ( var context = new RockContext() )
            {
                var field = new CustomDropdownListFieldAttribute( "Campus", "", Sql );

                Assert.IsTrue( Rock.Attribute.Helper.UpdateAttribute( field, null, TestColumn, qualifierValue, context ) );
            }

            Assert.AreEqual( Sql, GetQualifiers( GetAttribute( qualifierValue ).Id ).Single( q => q.Key == "values" ).Value );
        }

        [TestMethod]
        public void UpdateAttribute_WithChangedSetting_UpdatesQualifiersInPlace()
        {
            var qualifierValue = Guid.NewGuid().ToString();
            var field = new CustomDropdownListFieldAttribute( "Campus", "", Sql );

            using ( var context = new RockContext() )
            {
                Rock.Attribute.Helper.UpdateAttribute( field, null, TestColumn, qualifierValue, context );
            }

            var attributeId = GetAttribute( qualifierValue ).Id;
            var expected = GetQualifiers( attributeId ).Select( q => new { q.Id, q.Key, q.Value } ).ToList();

            // The field type changes too, so the SQL that stays the same also
            // needs to be trusted.
            using ( var context = new RockContext() )
            {
                var attribute = context.Set<Attribute>().Include( a => a.AttributeQualifiers ).Single( a => a.Id == attributeId );

                attribute.FieldTypeId = GetFieldTypeId( TextFieldTypeGuid );
                attribute.AttributeQualifiers.First( q => q.Key != "values" ).Value = "changed";
                attribute.AttributeQualifiers.Add( new AttributeQualifier { Key = "old", Value = "1" } );
                context.SaveChanges();
            }

            using ( var context = new RockContext() )
            {
                Assert.IsTrue( Rock.Attribute.Helper.UpdateAttribute( field, null, TestColumn, qualifierValue, context ) );
            }

            CollectionAssert.AreEqual( expected, GetQualifiers( attributeId ).Select( q => new { q.Id, q.Key, q.Value } ).ToList() );
            Assert.AreEqual( GetFieldTypeId( SelectSingleFieldTypeGuid ), GetAttribute( attributeId ).FieldTypeId );
        }

        [TestMethod]
        public void UpdateAttribute_WithPendingChangesOfCaller_DoesNotTrustThem()
        {
            var pendingAttribute = CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql );

            using ( var context = new RockContext() )
            {
                context.Set<Attribute>().Add( pendingAttribute );

                AssertThrows<PropertyValidationException>( () =>
                    Rock.Attribute.Helper.UpdateAttribute( new CustomDropdownListFieldAttribute( "Campus", "", Sql ), null, TestColumn, "pending", context ) );

                // This logs the rejection, so it does not throw.
                Rock.Attribute.Helper.UpdateAttributes( typeof( EntityWithSqlSetting ), null, TestColumn, "pending", context );

                AssertThrows<PropertyValidationException>( () => context.SaveChanges() );
            }

            Assert.IsNull( GetAttribute( pendingAttribute.Guid ) );
        }

        [CustomDropdownListField( "Campus", "", Sql )]
        private class EntityWithSqlSetting
        {
        }

        #endregion

        #region Field Helper

        [TestMethod]
        public void RemoveDynamicListSources_UsesSameRuleAsSave()
        {
            // Text that no other test saves.
            var sql = Sql + " -- " + Guid.NewGuid();
            var lava = Lava + Guid.NewGuid();
            var configurationValues = new Dictionary<string, string> { ["values"] = sql, ["customvalues"] = lava, ["other"] = sql };

            var forOther = Rock.Field.Helper.RemoveDynamicListSources( configurationValues, _person );
            var forAdministrator = Rock.Field.Helper.RemoveDynamicListSources( configurationValues, _administrator );

            Assert.AreEqual( "", forOther["values"] );
            Assert.AreEqual( "", forOther["customvalues"] );
            Assert.AreEqual( sql, forOther["other"] );
            Assert.AreEqual( sql, forAdministrator["values"] );
        }

        [TestMethod]
        [DataRow( SelectSingleFieldTypeGuid, true )]
        [DataRow( TextFieldTypeGuid, false )]
        public void RemoveDynamicListSources_OnlyKeepsSavedTextFromListSourceFieldTypes( string savedFieldTypeGuid, bool isKept )
        {
            var sql = Sql + "\n-- " + Guid.NewGuid();

            AddSavedAttribute( savedFieldTypeGuid, "values", sql + "\n" );

            // The way a text box posts the saved text.
            var postedSql = sql.Replace( "\n", "\r\n" );
            var configurationValues = new Dictionary<string, string> { ["customvalues"] = postedSql };
            var result = Rock.Field.Helper.RemoveDynamicListSources( configurationValues, _person );

            Assert.AreEqual( isKept ? postedSql : "", result["customvalues"] );
        }

        #endregion

#if NETFRAMEWORK
        #region Attribute Editors

        [TestMethod]
        public void AttributeEditor_OnlyRunsListSourceThatIsSaved()
        {
            var sql = Sql + " -- " + Guid.NewGuid();

            int GetOptionCount( Person person )
            {
                var editor = new TestAttributeEditor { ID = "editor" };
                var qualifiers = new Dictionary<string, ConfigurationValue> { ["values"] = new ConfigurationValue( sql ) };

                CreatePage( person ).Controls.Add( editor );
                editor.Initialize();
                editor.SetAttributeFieldType( GetFieldTypeId( SelectSingleFieldTypeGuid ), qualifiers );

                Assert.AreEqual( sql, editor.AttributeQualifiers["values"].Value, "The text must stay in the editor." );

                return GetCampusOptionCount( editor );
            }

            Assert.AreEqual( 0, GetOptionCount( null ) );
            Assert.AreEqual( 0, GetOptionCount( _person ) );
            Assert.AreNotEqual( 0, GetOptionCount( _administrator ) );

            AddSavedAttribute( SelectSingleFieldTypeGuid, "values", sql );

            Assert.AreNotEqual( 0, GetOptionCount( _person ) );
        }

        [TestMethod]
        public void FieldVisibilityRulesEditor_OnlyRunsListSourceThatIsSaved()
        {
            var sql = Sql + " -- " + Guid.NewGuid();

            int GetOptionCount( Person person )
            {
                var attribute = CreateAttribute( SelectSingleFieldTypeGuid, "values", sql );
                var rules = new FieldVisibilityRules();
                var editor = new FieldVisibilityRulesEditor
                {
                    ID = "editor",
                    ComparableFields = new Dictionary<Guid, FieldVisibilityRuleField>
                    {
                        [attribute.Guid] = new FieldVisibilityRuleField { Guid = attribute.Guid, Attribute = attribute }
                    }
                };

                rules.RuleList.Add( new FieldVisibilityRule { ComparedToFormFieldGuid = attribute.Guid } );

                CreatePage( person ).Controls.Add( editor );
                editor.SetFieldVisibilityRules( rules );

                return GetCampusOptionCount( editor );
            }

            Assert.AreEqual( 0, GetOptionCount( null ) );
            Assert.AreEqual( 0, GetOptionCount( _person ) );
            Assert.AreNotEqual( 0, GetOptionCount( _administrator ) );

            AddSavedAttribute( SelectSingleFieldTypeGuid, "values", sql );

            Assert.AreNotEqual( 0, GetOptionCount( _person ) );
        }

        /// <summary>
        /// Gets the number of options that came from running the SQL.
        /// </summary>
        private static int GetCampusOptionCount( System.Web.UI.Control parent )
        {
            var campusGuids = CampusCache.All().Select( c => c.Guid ).ToList();

            return parent.ControlsOfTypeRecursive<ListControl>()
                .Sum( c => c.Items.Cast<ListItem>().Count( i => campusGuids.Contains( i.Value.AsGuid() ) ) );
        }

        #endregion
#endif

        #region Copies

        [TestMethod]
        public void ConnectionTypeCopy_WithDynamicList_IsSavedForAnyone()
        {
            SetCurrentPerson( _person );

            var connectionType = new ConnectionType { Name = "List Source Test" };

            using ( var context = new RockContext() )
            {
                new ConnectionTypeService( context ).Add( connectionType );
                context.SaveChanges();
            }

            var entityTypeId = EntityTypeCache.Get<ConnectionOpportunity>().Id;
            var sourceId = AddSavedEntityAttribute( entityTypeId, "ConnectionTypeId", connectionType.Id );

            using ( var context = new RockContext() )
            {
                var copyId = new ConnectionTypeService( context ).Copy( connectionType.Id );

                AssertCopied( sourceId, entityTypeId, "ConnectionTypeId", copyId );
            }
        }

        [TestMethod]
        public void GroupCopy_WithDynamicList_IsSavedForAnyone()
        {
            SetCurrentPerson( _person );

            var group = new Group { Name = "List Source Test", GroupTypeId = GroupTypeCache.Get( SystemGuid.GroupType.GROUPTYPE_SMALL_GROUP ).Id };

            using ( var context = new RockContext() )
            {
                new GroupService( context ).Add( group );
                context.SaveChanges();
            }

            var entityTypeId = EntityTypeCache.Get<GroupMember>().Id;
            var sourceId = AddSavedEntityAttribute( entityTypeId, "GroupId", group.Id );
            var copyId = GroupService.CopyGroup( new CopyGroupOptions { GroupId = group.Id } );

            AssertCopied( sourceId, entityTypeId, "GroupId", copyId.Value );
        }

        [TestMethod]
        public void FormCopy_WithDynamicList_IsSavedForAnyone()
        {
            SetCurrentPerson( _person );

            var form = AddForm();

            using ( var context = new RockContext() )
            {
                var result = CreateBlock<FormList>( context ).CloneForm( form.Guid );

                Assert.AreEqual( HttpStatusCode.OK, result.StatusCode, result.Error );
            }

            using ( var context = new RockContext() )
            {
                var copy = context.Set<WorkflowType>().Single( t => t.Name == form.Name + " - Copy" );
                var activityCopy = copy.ActivityTypes.Single();
                var fields = activityCopy.ActionTypes.Single().WorkflowForm.FormAttributes.OrderBy( a => a.Order ).ToList();

                AssertCopied( form.WorkflowAttributeId, EntityTypeCache.Get<Rock.Model.Workflow>().Id, "WorkflowTypeId", copy.Id );
                AssertCopied( form.ActivityAttributeId, EntityTypeCache.Get<WorkflowActivity>().Id, "ActivityTypeId", activityCopy.Id );

                Assert.HasCount( 2, fields );
                Assert.AreEqual( copy.Id.ToString(), fields[0].Attribute.EntityTypeQualifierValue, "The field must use the attribute of the copy." );
                Assert.AreEqual( activityCopy.Id.ToString(), fields[1].Attribute.EntityTypeQualifierValue, "The field must use the attribute of the copy." );
            }
        }

        [TestMethod]
        public void FormCopy_ThatFailsPartway_LeavesNothingBehind()
        {
            const string message = "The form fields can't be saved.";

            SetCurrentPerson( _person );

            var form = AddForm();
            var stateBefore = GetSavedFormState();
            var copiedAttributeIds = new List<int>();

            using ( var context = new RockContext() )
            {
                // The fields are saved near the end, after the form, its
                // attributes and its activity.
#if NETFRAMEWORK
                ( ( IObjectContextAdapter ) context ).ObjectContext.SavingChanges += ( sender, e ) =>
#else
                context.SavingChanges += ( sender, e ) =>
#endif
                {
                    var fields = context.ChangeTracker.Entries<WorkflowActionFormAttribute>()
                        .Where( entry => entry.State == EntityState.Added )
                        .Select( entry => entry.Entity.AttributeId )
                        .ToList();

                    if ( fields.Any() )
                    {
                        copiedAttributeIds.AddRange( fields );

                        throw new PropertyValidationException( typeof( WorkflowActionFormAttribute ), nameof( WorkflowActionFormAttribute.AttributeId ), "is a test", message );
                    }
                };

                var result = CreateBlock<FormList>( context ).CloneForm( form.Guid );

                Assert.AreEqual( HttpStatusCode.BadRequest, result.StatusCode );
                Assert.AreEqual( message, result.Error ?? result.Content );
            }

            Assert.HasCount( 2, copiedAttributeIds, "The copy must fail after its attributes are saved." );
            Assert.AreEqual( stateBefore, GetSavedFormState() );

            foreach ( var attributeId in copiedAttributeIds )
            {
                Assert.IsNull( AttributeCache.Get( attributeId ), "The cache must not have an attribute that was rolled back." );
            }
        }

        [TestMethod]
        public void ConnectionOpportunitySave_WithRejectedList_SavesNothing()
        {
            SetCurrentPerson( _person );

            var opportunity = AddConnectionOpportunity();
            var bag = new PublicEditableAttributeBag
            {
                Name = "Favorite Color",
                Key = "FavoriteColor",
                IsActive = true,
                FieldTypeGuid = SelectSingleFieldTypeGuid.AsGuid(),
                ConfigurationValues = new Dictionary<string, string> { ["customValues"] = PlainList }
            };

            SaveConnectionOpportunity( opportunity.Id, "Plain List", bag );

            Assert.AreEqual( "Plain List", GetConnectionOpportunityName( opportunity.Id ) );
            Assert.AreEqual( 1, GetConnectionRequestAttributeCount( opportunity.Id ) );

            bag.Key = "FavoriteColor2";
            bag.ConfigurationValues["customValues"] = Sql;

            var exception = AssertThrows<PropertyValidationException>( () => SaveConnectionOpportunity( opportunity.Id, "Dynamic List", bag ) );

            Assert.Contains( "'Favorite Color'", exception.Message );
            Assert.AreEqual( "Plain List", GetConnectionOpportunityName( opportunity.Id ), "No part of the edit may be saved." );
            Assert.AreEqual( 1, GetConnectionRequestAttributeCount( opportunity.Id ), "No part of the edit may be saved." );
        }

        private static TBlock CreateBlock<TBlock>( RockContext context )
            where TBlock : RockBlockType, new()
        {
            return new TBlock
            {
                RockContext = context,
                RequestContext = CreateRequestContext( _person )
            };
        }

        private static RockRequestContext CreateRequestContext( Person person )
        {
            var requestContext = new Mock<RockRequestContext> { CallBase = true };

            requestContext.SetupGet( c => c.CurrentPerson ).Returns( person );

            return requestContext.Object;
        }

        /// <summary>
        /// Adds a form with one field from the workflow and one from its
        /// activity, that both have SQL in their settings.
        /// </summary>
        private static TestForm AddForm()
        {
            using ( var context = new RockContext() )
            {
                var section = new WorkflowActionFormSection { Title = "Section" };
                var workflowForm = new WorkflowActionForm { FormSections = new List<WorkflowActionFormSection> { section } };

                var activityType = new WorkflowActivityType
                {
                    Name = "Activity",
                    IsActive = true,
                    ActionTypes = new List<WorkflowActionType>
                    {
                        new WorkflowActionType
                        {
                            Name = "Form",
                            EntityTypeId = EntityTypeCache.Get<Rock.Workflow.Action.UserEntryForm>().Id,
                            WorkflowForm = workflowForm
                        }
                    }
                };

                var workflowType = new WorkflowType
                {
                    Name = $"Form {Guid.NewGuid()}",
                    WorkTerm = "Form",
                    IsActive = true,
                    IsFormBuilder = true,
                    ActivityTypes = new List<WorkflowActivityType> { activityType }
                };

                new WorkflowTypeService( context ).Add( workflowType );
                context.SaveChanges();

                Authorization.AllowPerson( workflowType, Authorization.EDIT, _person, context );

                var form = new TestForm
                {
                    Guid = workflowType.Guid,
                    Name = workflowType.Name,
                    WorkflowAttributeId = AddSavedEntityAttribute( EntityTypeCache.Get<Rock.Model.Workflow>().Id, "WorkflowTypeId", workflowType.Id ),
                    ActivityAttributeId = AddSavedEntityAttribute( EntityTypeCache.Get<WorkflowActivity>().Id, "ActivityTypeId", activityType.Id )
                };

                workflowForm.FormAttributes.Add( new WorkflowActionFormAttribute { AttributeId = form.WorkflowAttributeId, ActionFormSectionId = section.Id, Order = 0 } );
                workflowForm.FormAttributes.Add( new WorkflowActionFormAttribute { AttributeId = form.ActivityAttributeId, ActionFormSectionId = section.Id, Order = 1 } );
                context.SaveChanges();

                return form;
            }
        }

        /// <summary>
        /// Gets the identifiers of everything a form is made of.
        /// </summary>
        private static string GetSavedFormState()
        {
            using ( var context = new RockContext() )
            {
                return new
                {
                    Attributes = GetSavedState(),
                    WorkflowTypes = context.Set<WorkflowType>().Select( t => t.Id ).OrderBy( id => id ).ToList(),
                    ActivityTypes = context.Set<WorkflowActivityType>().Select( t => t.Id ).OrderBy( id => id ).ToList(),
                    ActionTypes = context.Set<WorkflowActionType>().Select( t => t.Id ).OrderBy( id => id ).ToList(),
                    Forms = context.Set<WorkflowActionForm>().Select( f => f.Id ).OrderBy( id => id ).ToList(),
                    Sections = context.Set<WorkflowActionFormSection>().Select( f => f.Id ).OrderBy( id => id ).ToList(),
                    Fields = context.Set<WorkflowActionFormAttribute>().Select( f => f.Id ).OrderBy( id => id ).ToList()
                }.ToJson();
            }
        }

        private static ConnectionOpportunity AddConnectionOpportunity()
        {
            using ( var context = new RockContext() )
            {
                var opportunity = new ConnectionOpportunity
                {
                    Name = "Original",
                    PublicName = "Original",
                    ConnectionType = new ConnectionType { Name = "List Source Test" }
                };

                new ConnectionOpportunityService( context ).Add( opportunity );
                context.SaveChanges();

                return opportunity;
            }
        }

        private static void SaveConnectionOpportunity( int opportunityId, string name, PublicEditableAttributeBag attribute )
        {
            using ( var context = new RockContext() )
            {
                var opportunity = new ConnectionOpportunityService( context ).Get( opportunityId );
                var block = CreateBlock<ConnectionOpportunityDetail>( context );

                block.BlockCache = BlockCache.All().First( b => b.PageId.HasValue );
                block.PageCache = PageCache.Get( block.BlockCache.PageId.Value );
                block.RequestContext.SetPageParameters( new Dictionary<string, string>
                {
                    ["ConnectionOpportunityId"] = opportunity.IdKey,
                    ["ConnectionTypeId"] = opportunity.ConnectionType.IdKey
                } );

                var result = block.Save( new ValidPropertiesBox<ConnectionOpportunityBag>
                {
                    Bag = new ConnectionOpportunityBag
                    {
                        IdKey = opportunity.IdKey,
                        Name = name,
                        ConnectionRequestAttributes = new List<PublicEditableAttributeBag> { attribute }
                    },
                    ValidProperties = new List<string> { nameof( ConnectionOpportunityBag.Name ) }
                } );

                Assert.AreEqual( HttpStatusCode.OK, result.StatusCode, result.Error );
            }
        }

        private static string GetConnectionOpportunityName( int opportunityId )
        {
            return new ConnectionOpportunityService( new RockContext() ).Get( opportunityId ).Name;
        }

        private static int GetConnectionRequestAttributeCount( int opportunityId )
        {
            return new AttributeService( new RockContext() )
                .GetByEntityTypeQualifier( EntityTypeCache.Get<ConnectionRequest>().Id, "ConnectionOpportunityId", opportunityId.ToString(), true )
                .Count();
        }

        private class TestForm
        {
            public Guid Guid { get; set; }

            public string Name { get; set; }

            public int WorkflowAttributeId { get; set; }

            public int ActivityAttributeId { get; set; }
        }

        private static Attribute CreateEntityAttribute( int entityTypeId, string qualifierColumn, int qualifierValue )
        {
            var attribute = CreateAttribute( SelectSingleFieldTypeGuid, "values", Sql );

            attribute.EntityTypeId = entityTypeId;
            attribute.EntityTypeQualifierColumn = qualifierColumn;
            attribute.EntityTypeQualifierValue = qualifierValue.ToString();

            return attribute;
        }

        private static int AddSavedEntityAttribute( int entityTypeId, string qualifierColumn, int qualifierValue )
        {
            return SaveTrusted( CreateEntityAttribute( entityTypeId, qualifierColumn, qualifierValue ) );
        }

        private static void AssertCopied( int sourceAttributeId, int entityTypeId, string qualifierColumn, int copyId )
        {
            var qualifierValue = copyId.ToString();

            Assert.AreEqual( Sql, GetQualifiers( sourceAttributeId ).Single().Value, "The source must keep its own setting." );

            using ( var context = new RockContext() )
            {
                var copy = context.Set<Attribute>()
                    .Include( a => a.AttributeQualifiers )
                    .Single( a => a.EntityTypeId == entityTypeId
                        && a.EntityTypeQualifierColumn == qualifierColumn
                        && a.EntityTypeQualifierValue == qualifierValue
                        && a.Key == "FavoriteColor" );

                Assert.AreEqual( Sql, copy.AttributeQualifiers.Single().Value );
            }

            // The same rows are rejected when they are not a trusted copy.
            AssertRejected( context => context.Set<Attribute>().Add( CreateEntityAttribute( entityTypeId, qualifierColumn, copyId ) ) );
        }

        #endregion

        #region Import

        [TestMethod]
        [DataRow( false, false )]
        [DataRow( true, false )]
        [DataRow( false, true )]
        public void Import_WithDynamicList_IsRejectedForEveryoneButAdministrators( bool isDryRun, bool isAnonymous )
        {
            SetCurrentPerson( isAnonymous ? null : _person );

            var attributeId = AddSavedAttribute( SelectSingleFieldTypeGuid );
            var decoder = new EntityDecoder( new RockContext() );
            var isImported = decoder.Import( CreateImport( attributeId, Sql ), isDryRun, out var messages );

            Assert.IsFalse( isImported );
            Assert.IsEmpty( GetQualifiers( attributeId ) );

            var message = messages.Single();
            Assert.Contains( "Favorite Color", message );
            Assert.DoesNotContain( "SELECT", message, message );
        }

        [TestMethod]
        public void Import_IsSavedForAdministratorsAndPlainLists()
        {
            void AssertImported( string value )
            {
                var attributeId = AddSavedAttribute( SelectSingleFieldTypeGuid );
                var isImported = new EntityDecoder( new RockContext() ).Import( CreateImport( attributeId, value ), false, out var messages );

                Assert.IsTrue( isImported, string.Join( "\n", messages ) );
                Assert.AreEqual( value, GetQualifiers( attributeId ).Single().Value );
            }

            SetCurrentPerson( _person );
            AssertImported( PlainList );

            SetCurrentPerson( _administrator );
            AssertImported( Sql );
        }

        private static ExportedEntitiesContainer CreateImport( int attributeId, string value )
        {
            var encodedQualifier = new EncodedEntity
            {
                EntityType = typeof( AttributeQualifier ).FullName,
                Guid = Guid.NewGuid()
            };

            encodedQualifier.Properties["Key"] = "values";
            encodedQualifier.Properties["Value"] = value;
            encodedQualifier.References.Add( new Reference( GetAttribute( attributeId ), "AttributeId" ) );

            var container = new ExportedEntitiesContainer();
            container.Entities.Add( encodedQualifier );

            return container;
        }

        #endregion

        #region Person Tokens

        [TestMethod]
        public void FieldConfigurationLava_CannotCreatePersonTokens()
        {
            LavaService.GetCurrentEngine().RegisterFilters( typeof( TokenTestFilters ) );

            const string template = "{{ 5 | TestIsTokenAllowed }}";

            // The filter works, and tokens are allowed everywhere else.
            Assert.AreEqual( "Yes", template.ResolveMergeFields( new Dictionary<string, object>() ) );

            var listValues = Rock.Field.Helper.GetConfiguredValues( new Dictionary<string, string> { ["values"] = template } );
            var socialMedia = new SocialMediaAccountFieldType().GetHtmlValue( "https://example.com/rock", new Dictionary<string, string>
            {
                ["baseurl"] = "https://example.com/",
                ["texttemplate"] = template
            } );

            Assert.AreEqual( "No", listValues.Keys.Single() );
            Assert.AreEqual( "No", socialMedia );
            Assert.AreEqual( "Yes", template.ResolveMergeFields( new Dictionary<string, object>() ) );
        }

        /// <summary>
        /// Reports if Lava is currently allowed to create a token.
        /// </summary>
        private static class TokenTestFilters
        {
            public static string TestIsTokenAllowed( object input )
            {
                return PersonTokenScope.IsTokenAllowed( input.ToString().AsInteger() ) ? "Yes" : "No";
            }
        }

        #endregion

        #region Support Methods

        /// <summary>
        /// Asserts that the action throws the exception. The method that
        /// MSTest has for this is not the same on every branch of Rock.
        /// </summary>
        private static TException AssertThrows<TException>( Action action )
            where TException : Exception
        {
            Exception exception = null;

            try
            {
                action();
            }
            catch ( Exception ex )
            {
                exception = ex;
            }

            Assert.AreEqual( typeof( TException ), exception?.GetType() );

            return ( TException ) exception;
        }

        /// <summary>
        /// A field type from a plugin that inherits from one in core.
        /// </summary>
        private class InheritedSelectFieldType : SelectSingleFieldType
        {
        }

#if NETFRAMEWORK
        private class TestPage : RockPage
        {
        }

        /// <summary>
        /// Creates a page that the person is logged in to.
        /// </summary>
        private static TestPage CreatePage( Person person )
        {
            var page = new TestPage();

            SetCurrentPerson( person );

            // Newer versions get the person from the request context, which is
            // normally created when the page starts processing the request.
            typeof( RockPage ).GetProperty( nameof( RockPage.RequestContext ) ).SetValue( page, CreateRequestContext( person ) );

            Assert.AreSame( person, page.CurrentPerson, "The page must know who is logged in." );

            return page;
        }

        private class TestAttributeEditor : AttributeEditor
        {
            /// <summary>
            /// Does what normally happens when the page initializes.
            /// </summary>
            public void Initialize()
            {
                EnsureChildControls();
                LoadFieldTypes();
            }
        }
#endif

        private static PropertyValidationException AssertRejected( Action<RockContext> change, bool disablePrePostProcessing = true )
        {
            using ( var context = new RockContext() )
            {
                change( context );

                var stateBefore = GetSavedState();
                var exception = AssertThrows<PropertyValidationException>( () => context.SaveChanges( disablePrePostProcessing ) );

                Assert.AreEqual( stateBefore, GetSavedState(), "Nothing may be written when the save is rejected." );

                return exception;
            }
        }

        private static void AssertSaved( Action<RockContext> change, bool disablePrePostProcessing )
        {
            using ( var context = new RockContext() )
            {
                change( context );

                var stateBefore = GetSavedState();

                context.SaveChanges( disablePrePostProcessing );

                Assert.AreNotEqual( stateBefore, GetSavedState(), "The change must be written." );
            }
        }

        /// <summary>
        /// Gets everything that is saved about the attributes that
        /// <see cref="CreateAttribute"/> creates.
        /// </summary>
        private static string GetSavedState()
        {
            using ( var context = new RockContext() )
            {
                var attributes = context.Set<Attribute>()
                    .Where( a => a.Key == "FavoriteColor" )
                    .OrderBy( a => a.Id )
                    .Select( a => new { a.Id, a.Name, a.FieldTypeId } )
                    .ToList();

                var qualifiers = context.Set<AttributeQualifier>()
                    .Where( q => q.Attribute.Key == "FavoriteColor" )
                    .OrderBy( q => q.Id )
                    .Select( q => new { q.Id, q.AttributeId, q.Key, q.Value, q.IsSystem } )
                    .ToList();

                return new { attributes, qualifiers }.ToJson();
            }
        }

        private static Attribute CreateAttribute( string fieldTypeGuid, string key, string value )
        {
            return new Attribute
            {
                Name = "Favorite Color",
                Key = "FavoriteColor",
                FieldTypeId = GetFieldTypeId( fieldTypeGuid ),
                EntityTypeQualifierColumn = TestColumn,
                EntityTypeQualifierValue = "1",
                AttributeQualifiers = new List<AttributeQualifier>
                {
                    new AttributeQualifier { Key = key, Value = value }
                }
            };
        }

        /// <summary>
        /// Saves the attribute no matter what its settings contain.
        /// </summary>
        private static int SaveTrusted( Attribute attribute )
        {
            using ( var context = new RockContext() )
            {
                context.Set<Attribute>().Add( attribute );

                foreach ( var qualifier in attribute.AttributeQualifiers )
                {
                    context.MarkTrusted( qualifier, TrustReason.CompiledCode );
                }

                context.SaveChanges();

                return attribute.Id;
            }
        }

        private static int AddSavedAttribute( string fieldTypeGuid )
        {
            var attribute = CreateAttribute( fieldTypeGuid, null, null );

            attribute.AttributeQualifiers.Clear();

            return SaveTrusted( attribute );
        }

        private static int AddSavedAttribute( string fieldTypeGuid, string key, string value )
        {
            return SaveTrusted( CreateAttribute( fieldTypeGuid, key, value ) );
        }

        private static Attribute AddSavedAttribute( RockContext context, string fieldTypeGuid )
        {
            var attributeId = AddSavedAttribute( fieldTypeGuid );

            return context.Set<Attribute>().Single( a => a.Id == attributeId );
        }

        private static AttributeQualifier AddSavedQualifier( RockContext context, string fieldTypeGuid, string key, string value )
        {
            var attributeId = AddSavedAttribute( fieldTypeGuid, key, value );

            return context.Set<AttributeQualifier>().Include( q => q.Attribute ).Single( q => q.AttributeId == attributeId );
        }

        private static Attribute GetAttribute( int id )
        {
            return new AttributeService( new RockContext() ).Get( id );
        }

        private static Attribute GetAttribute( Guid guid )
        {
            return new AttributeService( new RockContext() ).Get( guid );
        }

        private static Attribute GetAttribute( string qualifierValue )
        {
            return new AttributeService( new RockContext() ).Queryable()
                .Single( a => a.EntityTypeQualifierColumn == TestColumn && a.EntityTypeQualifierValue == qualifierValue );
        }

        private static List<AttributeQualifier> GetQualifiers( int attributeId )
        {
            using ( var context = new RockContext() )
            {
                return context.Set<AttributeQualifier>().AsNoTracking()
                    .Where( q => q.AttributeId == attributeId )
                    .OrderBy( q => q.Id )
                    .ToList();
            }
        }

        private static void DeleteQualifiers( int attributeId )
        {
            using ( var context = new RockContext() )
            {
                var qualifiers = context.Set<AttributeQualifier>();

                qualifiers.RemoveRange( qualifiers.Where( q => q.AttributeId == attributeId ) );
                context.SaveChanges();
            }
        }

        private static int GetFieldTypeId( string guid )
        {
            return FieldTypeCache.Get( guid.AsGuid() ).Id;
        }

        private static void AddFieldType( string guid, string className )
        {
            using ( var context = new RockContext() )
            {
                new FieldTypeService( context ).Add( new FieldType
                {
                    Guid = guid.AsGuid(),
                    Name = className.Split( '.', '+' ).Last(),
                    Assembly = typeof( ListSourceGuardTests ).Assembly.GetName().Name,
                    Class = className
                } );

                context.SaveChanges();
            }
        }

        private static Person AddPerson( GroupMemberStatus? administratorStatus )
        {
            using ( var context = new RockContext() )
            {
                var person = new Person
                {
                    FirstName = "List",
                    LastName = "Tester",
                    RecordTypeValueId = DefinedValueCache.Get( SystemGuid.DefinedValue.PERSON_RECORD_TYPE_PERSON ).Id
                };

                PersonService.SaveNewPerson( person, context );

                if ( administratorStatus.HasValue )
                {
                    var group = new GroupService( context ).Get( SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid() );

                    new GroupMemberService( context ).Add( new GroupMember
                    {
                        GroupId = group.Id,
                        PersonId = person.Id,
                        GroupRoleId = group.GroupType.DefaultGroupRoleId.Value,
                        GroupMemberStatus = administratorStatus.Value
                    } );

                    context.SaveChanges();
                }

                // Load it again, so that it includes the alias.
                return new PersonService( new RockContext() ).Queryable().Include( p => p.Aliases ).Single( p => p.Id == person.Id );
            }
        }

        /// <summary>
        /// Adds the attribute to the context and returns it. The add method of
        /// EF6 returns the entity, but the one of EF Core returns its entry.
        /// </summary>
        private static Attribute AddTracked( RockContext context, Attribute attribute )
        {
            context.Set<Attribute>().Add( attribute );

            return attribute;
        }

        /// <summary>
        /// Gets a function that reads the setting, even after the context has
        /// been disposed. EF Core only allows that through a change tracker
        /// that was read from the context earlier.
        /// </summary>
        private static Func<bool> GetAutoDetectChangesReader( RockContext context )
        {
#if NETFRAMEWORK
            var configuration = context.Configuration;

            return () => configuration.AutoDetectChangesEnabled;
#else
            var changeTracker = context.ChangeTracker;

            return () => changeTracker.AutoDetectChangesEnabled;
#endif
        }

        private static void SetAutoDetectChanges( RockContext context, bool isEnabled )
        {
#if NETFRAMEWORK
            context.Configuration.AutoDetectChangesEnabled = isEnabled;
#else
            context.ChangeTracker.AutoDetectChangesEnabled = isEnabled;
#endif
        }

        private static void SetCurrentPerson( Person person )
        {
#if NETFRAMEWORK
            HttpContext.Current = new HttpContext( new HttpRequest( "", "http://localhost/", "" ), new HttpResponse( new StringWriter() ) );
            HttpContext.Current.Items["CurrentPerson"] = person;
#else
            var requestContext = new RockRequestContext();

            requestContext.SetCurrentIdentity( person, null );
            new RockRequestContextAccessor().RockRequestContext = requestContext;
#endif
        }

        #endregion
    }
}
