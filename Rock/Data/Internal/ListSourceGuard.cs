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

using Rock.Model;
using Rock.Net;
using Rock.Security;
using Rock.Web.Cache;

#if NETFRAMEWORK
using System.Web;
#endif

#if REVIEW_NET
using StateEntry = Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry;
#else
using StateEntry = System.Data.Entity.Core.Objects.ObjectStateEntry;
#endif

namespace Rock.Data.Internal
{
    /// <summary>
    /// Checks that list source settings on attributes are only added or changed
    /// by people who are allowed to, or by system code that vouches for them.
    /// </summary>
    /// <remarks>
    /// This is a guard, not a save hook. It runs on every save, including saves
    /// that disable pre and post processing. Create a new instance for each
    /// save.
    /// </remarks>
    internal sealed class ListSourceGuard
    {
        #region Fields

        /// <summary>
        /// The properties this guard checks on <see cref="AttributeQualifier"/>.
        /// </summary>
        internal static readonly IReadOnlyList<GuardedProperty> QualifierProperties = new[]
        {
            GuardedProperty.Create<AttributeQualifier>( q => q.Key ),
            GuardedProperty.Create<AttributeQualifier>( q => q.Value )
        };

        /// <summary>
        /// The properties this guard checks on <see cref="Model.Attribute"/>.
        /// </summary>
        internal static readonly IReadOnlyList<GuardedProperty> AttributeProperties = new[]
        {
            GuardedProperty.Create<Model.Attribute>( a => a.FieldTypeId )
        };

        /// <summary>
        /// The context being saved.
        /// </summary>
        private readonly DbContext _context;

        /// <summary>
        /// The qualifiers that were marked as copies and still need to be
        /// compared with their source.
        /// </summary>
        private readonly List<PendingCopy> _pendingCopies = new List<PendingCopy>();

        /// <summary>
        /// The attributes tracked by the context, by identifier. Most saves
        /// never need this, so it is only built when it is first used.
        /// </summary>
        private readonly Lazy<Dictionary<int, Model.Attribute>> _trackedAttributes;

        /// <summary>
        /// Whether the current person may write dynamic list sources. The role
        /// check is the most expensive one, so it is made at most once per save
        /// and only when something needs it.
        /// </summary>
        private readonly Lazy<bool> _isCurrentPersonAllowed;

        #endregion

        #region Properties

        /// <summary>
        /// Gets or sets a value indicating whether the context detects changes
        /// automatically.
        /// </summary>
        private bool IsAutoDetectChangesEnabled
        {
#if REVIEW_NET
            get => _context.ChangeTracker.AutoDetectChangesEnabled;
            set => _context.ChangeTracker.AutoDetectChangesEnabled = value;
#else
            get => _context.Configuration.AutoDetectChangesEnabled;
            set => _context.Configuration.AutoDetectChangesEnabled = value;
#endif
        }

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="ListSourceGuard"/> class.
        /// </summary>
        /// <param name="context">The context being saved.</param>
        public ListSourceGuard( DbContext context )
        {
            _context = context;
            _trackedAttributes = new Lazy<Dictionary<int, Model.Attribute>>( GetTrackedAttributes );
            _isCurrentPersonAllowed = new Lazy<bool>( () => Field.Helper.CanEditDynamicListSources( GetCurrentPerson() ) );
        }

        #endregion

        #region Methods

        /// <summary>
        /// Checks everything the context is about to save.
        /// </summary>
        /// <exception cref="PropertyValidationException">A list source may not be saved.</exception>
        public void CheckPendingChanges()
        {
            // When automatic detection is off, the save won't detect changes
            // either. Either way this sees exactly what will be saved.
            var isAutoDetectEnabled = IsAutoDetectChangesEnabled;

            if ( isAutoDetectEnabled )
            {
                _context.ChangeTracker.DetectChanges();
            }

            // Getting an entry from the context detects changes in everything
            // it tracks. Nothing changes during the check, so doing that again
            // for each qualifier would only make large saves very slow.
            IsAutoDetectChangesEnabled = false;

            try
            {
                CheckTrackedChanges();
                CheckPendingCopies();
            }
            finally
            {
                IsAutoDetectChangesEnabled = isAutoDetectEnabled;
            }
        }

        /// <summary>
        /// Checks the qualifiers and attributes that are added or changed.
        /// </summary>
        private void CheckTrackedChanges()
        {
            foreach ( var entry in GetStateEntries( EntityState.Added, EntityState.Modified ) )
            {
                if ( entry.Entity is AttributeQualifier qualifier )
                {
                    if ( IsDynamicListSource( qualifier ) && IsAddedOrChanged( entry ) )
                    {
                        CheckQualifier( qualifier, GetAttribute( qualifier ) );
                    }
                }
                else if ( entry.State == EntityState.Modified && entry.Entity is Model.Attribute attribute )
                {
                    if ( IsFieldTypeChanged( entry ) && IsListSourceFieldType( attribute.FieldTypeId ) )
                    {
                        CheckFieldTypeChange( attribute );
                    }
                }
            }
        }

        /// <summary>
        /// Checks records that are about to be inserted without going through
        /// the change tracker.
        /// </summary>
        /// <param name="qualifiers">The qualifiers that will be inserted.</param>
        /// <exception cref="PropertyValidationException">A list source may not be saved.</exception>
        public void CheckInsertedRecords( IEnumerable<AttributeQualifier> qualifiers )
        {
            foreach ( var qualifier in qualifiers )
            {
                if ( IsDynamicListSource( qualifier ) )
                {
                    CheckQualifier( qualifier, GetTrackedAttribute( qualifier.AttributeId ) );
                }
            }

            CheckPendingCopies();
        }

        /// <summary>
        /// Checks a qualifier whose value contains SQL or Lava.
        /// </summary>
        /// <param name="qualifier">The qualifier that is added or changed.</param>
        /// <param name="attribute">The attribute it belongs to, or <c>null</c> if the context doesn't track it.</param>
        private void CheckQualifier( AttributeQualifier qualifier, Model.Attribute attribute )
        {
            var fieldTypeId = attribute?.FieldTypeId ?? AttributeCache.Get( qualifier.AttributeId )?.FieldTypeId;

            if ( !IsListSourceFieldType( fieldTypeId ) )
            {
                return;
            }

            if ( !IsMarkAccepted( qualifier, attribute ) && !_isCurrentPersonAllowed.Value )
            {
                throw CreateException( qualifier, attribute );
            }
        }

        /// <summary>
        /// Checks the saved qualifiers of an attribute that is changing to one
        /// of the list source field types. Settings that had no effect before
        /// are about to be used as a list source.
        /// </summary>
        /// <param name="attribute">The attribute with the new field type.</param>
        private void CheckFieldTypeChange( Model.Attribute attribute )
        {
            var trackedQualifiers = GetStateEntries( EntityState.Modified, EntityState.Deleted, EntityState.Unchanged )
                .Where( e => e.Entity is AttributeQualifier )
                .ToDictionary( e => ( ( AttributeQualifier ) e.Entity ).Id );

            var savedQualifiers = _context.Set<AttributeQualifier>()
                .AsNoTracking()
                .Where( q => q.AttributeId == attribute.Id )
                .ToList();

            var isFieldTypeTrusted = IsFieldTypeMarkAccepted( attribute );

            foreach ( var savedQualifier in savedQualifiers )
            {
                var qualifier = savedQualifier;

                if ( trackedQualifiers.TryGetValue( savedQualifier.Id, out var entry ) )
                {
                    if ( entry.State == EntityState.Deleted )
                    {
                        continue;
                    }

                    qualifier = ( AttributeQualifier ) entry.Entity;
                }

                if ( !IsDynamicListSource( qualifier ) )
                {
                    continue;
                }

                var isTrusted = isFieldTypeTrusted && IsMarkAccepted( qualifier, attribute );

                if ( !isTrusted && !_isCurrentPersonAllowed.Value )
                {
                    throw CreateException( qualifier, attribute );
                }
            }
        }

        /// <summary>
        /// Determines whether system code vouched for the qualifier with a
        /// reason this guard accepts, and the values are still the same.
        /// </summary>
        /// <param name="qualifier">The qualifier.</param>
        /// <param name="attribute">The attribute it belongs to, or <c>null</c> if the context doesn't track it.</param>
        /// <returns><c>true</c> if the mark is accepted; otherwise <c>false</c>.</returns>
        private bool IsMarkAccepted( AttributeQualifier qualifier, Model.Attribute attribute )
        {
            var mark = _context.GetTrustMark( qualifier );

            if ( mark == null || !mark.Matches( qualifier, QualifierProperties ) )
            {
                return false;
            }

            switch ( mark.Reason )
            {
                case TrustReason.CompiledCode:
                    return true;

                case TrustReason.VerbatimCopy:
                    if ( !mark.SourceEntityId.HasValue )
                    {
                        return false;
                    }

                    // Accepted for now. All sources are loaded with a single
                    // query at the end.
                    _pendingCopies.Add( new PendingCopy( qualifier, attribute, mark.SourceEntityId.Value ) );
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Determines whether system code vouched for the field type of the
        /// attribute. A copy is always a new attribute, so that reason does not
        /// explain a changed field type.
        /// </summary>
        /// <param name="attribute">The attribute.</param>
        /// <returns><c>true</c> if the mark is accepted; otherwise <c>false</c>.</returns>
        private bool IsFieldTypeMarkAccepted( Model.Attribute attribute )
        {
            var mark = _context.GetTrustMark( attribute );

            return mark != null
                && mark.Reason == TrustReason.CompiledCode
                && mark.Matches( attribute, AttributeProperties );
        }

        /// <summary>
        /// Checks that every qualifier that was marked as a copy matches the
        /// saved qualifier it was copied from.
        /// </summary>
        private void CheckPendingCopies()
        {
            if ( _pendingCopies.Count == 0 )
            {
                return;
            }

            var sourceIds = _pendingCopies.Select( c => c.SourceId ).Distinct().ToList();
            var sources = new Dictionary<int, AttributeQualifier>();

            // Read what is really in the database. A source that is tracked by
            // the context might have been changed without being saved.
            for ( int i = 0; i < sourceIds.Count; i += 1_000 )
            {
                var batchIds = sourceIds.Skip( i ).Take( 1_000 ).ToList();

                var batch = _context.Set<AttributeQualifier>()
                    .AsNoTracking()
                    .Where( q => batchIds.Contains( q.Id ) )
                    .ToList();

                foreach ( var source in batch )
                {
                    sources[source.Id] = source;
                }
            }

            foreach ( var copy in _pendingCopies )
            {
                var isMatch = sources.TryGetValue( copy.SourceId, out var source )
                    && source.Key == copy.Qualifier.Key
                    && source.Value == copy.Qualifier.Value;

                if ( !isMatch && !_isCurrentPersonAllowed.Value )
                {
                    throw CreateException( copy.Qualifier, copy.Attribute );
                }
            }
        }

        /// <summary>
        /// Determines whether the qualifier is a setting that can be used as a
        /// list source and contains SQL or Lava.
        /// </summary>
        /// <param name="qualifier">The qualifier.</param>
        /// <returns><c>true</c> if the qualifier contains SQL or Lava; otherwise <c>false</c>.</returns>
        private static bool IsDynamicListSource( AttributeQualifier qualifier )
        {
            return Field.Helper.IsListSourceKey( qualifier.Key ) && Field.Helper.IsDynamicListSource( qualifier.Value );
        }

        /// <summary>
        /// Determines whether the field type uses list sources. Returns
        /// <c>true</c> when the field type is not known, so that it is checked.
        /// </summary>
        /// <param name="fieldTypeId">The field type identifier.</param>
        /// <returns><c>true</c> if list sources must be checked; otherwise <c>false</c>.</returns>
        private static bool IsListSourceFieldType( int? fieldTypeId )
        {
            var fieldType = fieldTypeId.HasValue ? FieldTypeCache.Get( fieldTypeId.Value ) : null;
            var field = fieldType?.Field;

            // A text field stands in for a field type that can't be loaded, such
            // as one from a plugin that is missing. That doesn't tell us what
            // the setting will do once it can be loaded again.
            var isKnown = field != null && string.Equals( field.GetType().FullName, fieldType.Class, StringComparison.OrdinalIgnoreCase );

            return !isKnown || Field.Helper.IsListSourceFieldType( field );
        }

        /// <summary>
        /// Determines whether the qualifier is new, or has a change that could
        /// turn it into a different list source.
        /// </summary>
        /// <param name="entry">The entry of the qualifier.</param>
        /// <returns><c>true</c> if the qualifier must be checked; otherwise <c>false</c>.</returns>
        private static bool IsAddedOrChanged( StateEntry entry )
        {
            return entry.State == EntityState.Added
                || IsPropertyModified( entry, nameof( AttributeQualifier.Key ) )
                || IsPropertyModified( entry, nameof( AttributeQualifier.Value ) )
                || IsPropertyModified( entry, nameof( AttributeQualifier.AttributeId ) );
        }

        /// <summary>
        /// Determines whether the field type of an existing attribute changed.
        /// </summary>
        /// <param name="entry">The entry of the attribute.</param>
        /// <returns><c>true</c> if the field type changed; otherwise <c>false</c>.</returns>
        private static bool IsFieldTypeChanged( StateEntry entry )
        {
            // Compare the values too. Every property of an attribute is flagged
            // as modified when only its categories change.
            return IsPropertyModified( entry, nameof( Model.Attribute.FieldTypeId ) )
                && !Equals( entry.OriginalValues[nameof( Model.Attribute.FieldTypeId )], entry.CurrentValues[nameof( Model.Attribute.FieldTypeId )] );
        }

        /// <summary>
        /// Determines whether a property of a changed entity is flagged as
        /// modified.
        /// </summary>
        /// <param name="entry">The entry of the entity.</param>
        /// <param name="propertyName">The name of the property.</param>
        /// <returns><c>true</c> if the property is flagged as modified; otherwise <c>false</c>.</returns>
        private static bool IsPropertyModified( StateEntry entry, string propertyName )
        {
#if REVIEW_NET
            return entry.Property( propertyName ).IsModified;
#else
            return entry.GetModifiedProperties().Contains( propertyName );
#endif
        }

        /// <summary>
        /// Gets the attribute a tracked qualifier belongs to.
        /// </summary>
        /// <param name="qualifier">The qualifier.</param>
        /// <returns>The attribute or <c>null</c> if the context doesn't track it.</returns>
        private Model.Attribute GetAttribute( AttributeQualifier qualifier )
        {
            // Reading the property on the qualifier could run a query for each
            // qualifier. Reading it through the entry never does.
            return _context.Entry( qualifier ).Reference( q => q.Attribute ).CurrentValue
                ?? GetTrackedAttribute( qualifier.AttributeId );
        }

        /// <summary>
        /// Gets an attribute that is tracked by the context.
        /// </summary>
        /// <param name="attributeId">The attribute identifier.</param>
        /// <returns>The attribute or <c>null</c> if the context doesn't track it.</returns>
        private Model.Attribute GetTrackedAttribute( int attributeId )
        {
            return _trackedAttributes.Value.TryGetValue( attributeId, out var attribute ) ? attribute : null;
        }

        /// <summary>
        /// Gets all the saved attributes that are tracked by the context.
        /// </summary>
        /// <returns>The attributes by identifier.</returns>
        private Dictionary<int, Model.Attribute> GetTrackedAttributes()
        {
            return GetStateEntries( EntityState.Modified, EntityState.Unchanged )
                .Select( e => e.Entity )
                .OfType<Model.Attribute>()
                .ToDictionary( a => a.Id );
        }

        /// <summary>
        /// Gets the entries of the context in any of the specified states.
        /// </summary>
        /// <param name="states">The states to include.</param>
        /// <returns>The matching entries.</returns>
        private IEnumerable<StateEntry> GetStateEntries( params EntityState[] states )
        {
            /*
                12/16/26 - CLAUDE

                The states are separate values instead of one combined value,
                because EntityState is a flags enum in EF6 but not in EF Core.
                There "Added | Modified" still compiles but matches nothing, so
                this security check would allow everything.

                Reason: EntityState values can't be combined in EF Core.
            */
#if REVIEW_NET
            return _context.ChangeTracker.Entries()
                .Where( e => states.Contains( e.State ) )
                .ToList();
#else
            return _context.GetObjectContext()
                .ObjectStateManager
                .GetObjectStateEntries( states.Aggregate( ( a, b ) => a | b ) );
#endif
        }

        /// <summary>
        /// Gets the person who is making the change.
        /// </summary>
        /// <returns>The current person or <c>null</c> if there isn't one.</returns>
        private static Person GetCurrentPerson()
        {
            // Don't use the aliases of the person here. They may not be loaded,
            // and loading them fails if the context of the person is disposed.
#if NETFRAMEWORK
            if ( HttpContext.Current?.Items["CurrentPerson"] is Person person )
            {
                return person;
            }
#endif

            return RockRequestContextAccessor.Current?.CurrentPerson;
        }

        /// <summary>
        /// Creates the exception for a qualifier that may not be saved. The
        /// message names the setting but never includes its content.
        /// </summary>
        /// <param name="qualifier">The qualifier.</param>
        /// <param name="attribute">The attribute it belongs to, or <c>null</c> if the context doesn't track it.</param>
        /// <returns>The exception to throw.</returns>
        private static PropertyValidationException CreateException( AttributeQualifier qualifier, Model.Attribute attribute )
        {
            var attributeName = attribute?.Name ?? AttributeCache.Get( qualifier.AttributeId )?.Name;

            // Some blocks show error messages as HTML, so make sure the name
            // can't contain any.
            attributeName = attributeName?.Replace( "<", string.Empty ).Replace( ">", string.Empty );

            var settingName = qualifier.Key.Equals( "customvalues", StringComparison.OrdinalIgnoreCase ) ? "Custom Values" : "Values";
            var reason = "contains SQL or Lava";

            var message = attributeName.IsNotNullOrWhiteSpace()
                ? $"The '{attributeName}' attribute can't be saved because its '{settingName}' setting {reason}."
                : $"The attribute can't be saved because its '{settingName}' setting {reason}.";

            message += " Only Rock Administrators can add or change SQL or Lava in this setting.";

            return new PropertyValidationException( typeof( AttributeQualifier ), nameof( AttributeQualifier.Value ), reason, message );
        }

        #endregion

        #region Support Classes

        /// <summary>
        /// A qualifier that still needs to be compared with its source.
        /// </summary>
        private sealed class PendingCopy
        {
            /// <summary>
            /// Gets the qualifier that will be saved.
            /// </summary>
            public AttributeQualifier Qualifier { get; }

            /// <summary>
            /// Gets the attribute the qualifier belongs to, or <c>null</c> if
            /// the context doesn't track it.
            /// </summary>
            public Model.Attribute Attribute { get; }

            /// <summary>
            /// Gets the identifier of the qualifier that was copied.
            /// </summary>
            public int SourceId { get; }

            /// <summary>
            /// Initializes a new instance of the <see cref="PendingCopy"/> class.
            /// </summary>
            /// <param name="qualifier">The qualifier that will be saved.</param>
            /// <param name="attribute">The attribute the qualifier belongs to.</param>
            /// <param name="sourceId">The identifier of the qualifier that was copied.</param>
            public PendingCopy( AttributeQualifier qualifier, Model.Attribute attribute, int sourceId )
            {
                Qualifier = qualifier;
                Attribute = attribute;
                SourceId = sourceId;
            }
        }

        #endregion
    }
}
