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

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Field.Types
{
    /// <summary>
    /// Field Type that stores a Connection Type plus optional Opportunity, Status, and Type Source
    /// selections as a single attribute value.
    /// </summary>
    /// <remarks>
    /// Stored as a pipe-delimited string in fixed slot order:
    /// <c>ConnectionType.Guid|ConnectionOpportunity.Guid|ConnectionStatus.Guid|ConnectionTypeSource.Guid</c>.
    /// Any slot may be empty. The persisted Type anchors the editor and is used to scope
    /// the three children. Obsidian-only.
    /// </remarks>
    [FieldTypeUsage( FieldTypeUsage.System )]
    [RockPlatformSupport( Utility.RockPlatform.Obsidian )]
    [Rock.SystemGuid.FieldTypeGuid( Rock.SystemGuid.FieldType.CONNECTION_TYPE_SETTINGS )]
    public class ConnectionTypeSettingsFieldType : FieldType, IEntityReferenceFieldType
    {
        #region Keys

        /// <summary>
        /// Keys used in the public configuration value dictionary sent to the editor.
        /// </summary>
        private static class ConfigKey
        {
            public const string ConnectionTypes = "connectionTypes";
            public const string ConnectionOpportunitiesByType = "connectionOpportunitiesByType";
            public const string ConnectionStatusesByType = "connectionStatusesByType";
            public const string ConnectionTypeSourcesByType = "connectionTypeSourcesByType";
        }

        #endregion Keys

        #region Formatting

        /// <inheritdoc/>
        public override string GetTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            Helper.ParseConnectionTypeSettingsDelimitedGuids( privateValue, out var typeGuid, out var opportunityGuid, out _, out _ );

            if ( !typeGuid.HasValue && !opportunityGuid.HasValue )
            {
                return string.Empty;
            }

            var typeName = typeGuid.HasValue ? ConnectionTypeCache.Get( typeGuid.Value )?.Name : null;
            string opportunityName = null;

            if ( opportunityGuid.HasValue )
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    opportunityName = new ConnectionOpportunityService( rockContext )
                        .Queryable()
                        .AsNoTracking()
                        .Where( o => o.Guid == opportunityGuid.Value )
                        .Select( o => o.Name )
                        .FirstOrDefault();
                }
            }

            if ( typeName != null && opportunityName != null )
            {
                return $"{typeName} > {opportunityName}";
            }

            return opportunityName ?? typeName ?? string.Empty;
        }

        /// <inheritdoc/>
        public override string GetPublicValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return GetTextValue( privateValue, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public override string FormatValue( string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed )
        {
            /*
                12/8/26 - CLAUDE

                The base FormatValue now calls GetTextValue, which for this
                field type returns the connection type and opportunity names.
                This override keeps the previous output: the raw value,
                truncated when condensed.

                Reason: Preserve existing FormatValue output.
            */
            if ( condensed )
            {
                return privateValue.Truncate( CondensedTruncateLength );
            }

            return privateValue;
        }

        #endregion Formatting

        #region Edit Control

        /// <inheritdoc/>
        public override string GetPublicEditValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            GetModelsFromAttributeValue( privateValue, out var type, out var opportunity, out var status, out var source );

            var edit = new ConnectionTypeSettingsEditValue
            {
                ConnectionType = type?.ToListItemBag(),
                ConnectionOpportunity = opportunity?.ToListItemBag(),
                ConnectionStatus = status?.ToListItemBag(),
                ConnectionTypeSource = source?.ToListItemBag()
            };

            return edit.ToCamelCaseJson( false, true );
        }

        /// <inheritdoc/>
        public override string GetPrivateEditValue( string publicValue, Dictionary<string, string> privateConfigurationValues )
        {
            var edit = publicValue.FromJsonOrNull<ConnectionTypeSettingsEditValue>();

            var typeGuid = edit?.ConnectionType?.Value.AsGuidOrNull();
            var opportunityGuid = edit?.ConnectionOpportunity?.Value.AsGuidOrNull();
            var statusGuid = edit?.ConnectionStatus?.Value.AsGuidOrNull();
            var sourceGuid = edit?.ConnectionTypeSource?.Value.AsGuidOrNull();

            if ( typeGuid == null && opportunityGuid == null && statusGuid == null && sourceGuid == null )
            {
                return null;
            }

            return $"{typeGuid}|{opportunityGuid}|{statusGuid}|{sourceGuid}";
        }

        /// <inheritdoc/>
        public override Dictionary<string, string> GetPublicConfigurationValues( Dictionary<string, string> privateConfigurationValues, ConfigurationValueUsage usage, string privateValue )
        {
            var publicConfigurationValues = base.GetPublicConfigurationValues( privateConfigurationValues, usage, privateValue );

            if ( usage != ConfigurationValueUsage.Edit && usage != ConfigurationValueUsage.Configure )
            {
                return publicConfigurationValues;
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                // A connection type the person cannot view also hides its
                // opportunities, statuses and sources.
                var visibleTypes = ConnectionTypeCache.All()
                    .Where( t => t.IsActive && Helper.IsVisibleInList( t, t.Guid, privateValue ) )
                    .OrderBy( t => t.Name )
                    .ToList();
                var visibleTypeIds = visibleTypes.Select( t => t.Id ).ToList();

                var types = visibleTypes
                    .Select( t => new ListItemBag { Value = t.Guid.ToString(), Text = t.Name } )
                    .ToList();

                var opportunitiesByType = new ConnectionOpportunityService( rockContext )
                    .Queryable()
                    .Include( o => o.ConnectionType )
                    .AsNoTracking()
                    .Where( o => o.IsActive && visibleTypeIds.Contains( o.ConnectionTypeId ) )
                    .OrderBy( o => o.Name )
                    .ToList()
                    .Where( o => Helper.IsVisibleInList( o, o.Guid, privateValue ) )
                    .Select( o => new
                    {
                        TypeGuid = o.ConnectionType.Guid,
                        Bag = new ListItemBag { Value = o.Guid.ToString(), Text = o.Name }
                    } )
                    .GroupBy( o => o.TypeGuid )
                    .ToDictionary( g => g.Key.ToString(), g => g.Select( o => o.Bag ).ToList() );

                var statusesByType = new ConnectionStatusService( rockContext )
                    .Queryable()
                    .Include( s => s.ConnectionType )
                    .AsNoTracking()
                    .Where( s => s.IsActive && s.ConnectionTypeId.HasValue && visibleTypeIds.Contains( s.ConnectionTypeId.Value ) )
                    .OrderBy( s => s.Order ).ThenBy( s => s.Name )
                    .ToList()
                    .Where( s => Helper.IsVisibleInList( s, s.Guid, privateValue ) )
                    .Select( s => new
                    {
                        TypeGuid = s.ConnectionType.Guid,
                        Bag = new ListItemBag { Value = s.Guid.ToString(), Text = s.Name }
                    } )
                    .GroupBy( s => s.TypeGuid )
                    .ToDictionary( g => g.Key.ToString(), g => g.Select( s => s.Bag ).ToList() );

                var sourcesByType = new ConnectionTypeSourceService( rockContext )
                    .Queryable()
                    .Include( s => s.ConnectionType )
                    .AsNoTracking()
                    .Where( s => visibleTypeIds.Contains( s.ConnectionTypeId ) )
                    .OrderBy( s => s.Name )
                    .ToList()
                    .Where( s => Helper.IsVisibleInList( s, s.Guid, privateValue ) )
                    .Select( s => new
                    {
                        TypeGuid = s.ConnectionType.Guid,
                        Bag = new ListItemBag { Value = s.Guid.ToString(), Text = s.Name }
                    } )
                    .GroupBy( s => s.TypeGuid )
                    .ToDictionary( g => g.Key.ToString(), g => g.Select( s => s.Bag ).ToList() );

                publicConfigurationValues[ConfigKey.ConnectionTypes] = types.ToCamelCaseJson( false, true );
                publicConfigurationValues[ConfigKey.ConnectionOpportunitiesByType] = opportunitiesByType.ToCamelCaseJson( false, true );
                publicConfigurationValues[ConfigKey.ConnectionStatusesByType] = statusesByType.ToCamelCaseJson( false, true );
                publicConfigurationValues[ConfigKey.ConnectionTypeSourcesByType] = sourcesByType.ToCamelCaseJson( false, true );
            }

            return publicConfigurationValues;
        }

        #endregion Edit Control

        #region Value Hinting

        /// <inheritdoc/>
        internal override FieldTypeHints GetFieldHints( Dictionary<string, string> privateConfigurationValues )
        {
            return new FieldTypeHints
            {
                IsCompleteList = false,
                ValueFormat = "Up to four guids separated by pipes, in the order connection type, connection opportunity, connection status, connection source, as in a1|b2|c3|d4. Any part may be left empty to leave that selection unset, and trailing parts may be omitted entirely, so a value with only the first two pipes sets just the type and opportunity.",
                Instructions = "Each guid identifies a row in its own table: ConnectionType, ConnectionOpportunity, ConnectionStatus, and DefinedValue for the source. The opportunity, status and source all belong to the connection type named in the first part, so they are only meaningful alongside it."
            };
        }

        #endregion

        #region Parse Helpers

        /// <summary>
        /// Splits the persisted pipe-delimited value into its four guid slots.
        /// </summary>
        /// <param name="value">The persisted attribute value.</param>
        /// <param name="connectionTypeGuid">The Connection Type guid, if present.</param>
        /// <param name="connectionOpportunityGuid">The Connection Opportunity guid, if present.</param>
        /// <param name="connectionStatusGuid">The Connection Status guid, if present.</param>
        /// <param name="connectionTypeSourceGuid">The Connection Type Source guid, if present.</param>
        [Obsolete( "Use the ParseConnectionTypeSettingsDelimitedGuids method on Rock.Field.Helper instead." )]
        [RockObsolete( "20.0" )]
        public static void ParseDelimitedGuids( string value, out Guid? connectionTypeGuid, out Guid? connectionOpportunityGuid, out Guid? connectionStatusGuid, out Guid? connectionTypeSourceGuid )
        {
            Helper.ParseConnectionTypeSettingsDelimitedGuids( value, out connectionTypeGuid, out connectionOpportunityGuid, out connectionStatusGuid, out connectionTypeSourceGuid );
        }

        private static void GetModelsFromAttributeValue( string value, out ConnectionType type, out ConnectionOpportunity opportunity, out ConnectionStatus status, out ConnectionTypeSource source )
        {
            type = null;
            opportunity = null;
            status = null;
            source = null;

            Helper.ParseConnectionTypeSettingsDelimitedGuids( value, out var typeGuid, out var opportunityGuid, out var statusGuid, out var sourceGuid );

            if ( !typeGuid.HasValue && !opportunityGuid.HasValue && !statusGuid.HasValue && !sourceGuid.HasValue )
            {
                return;
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( typeGuid.HasValue )
                {
                    type = new ConnectionTypeService( rockContext ).Queryable().AsNoTracking().FirstOrDefault( t => t.Guid == typeGuid.Value );
                }

                if ( opportunityGuid.HasValue )
                {
                    opportunity = new ConnectionOpportunityService( rockContext ).Queryable().AsNoTracking().FirstOrDefault( o => o.Guid == opportunityGuid.Value );
                }

                if ( statusGuid.HasValue )
                {
                    status = new ConnectionStatusService( rockContext ).Queryable().AsNoTracking().FirstOrDefault( s => s.Guid == statusGuid.Value );
                }

                if ( sourceGuid.HasValue )
                {
                    source = new ConnectionTypeSourceService( rockContext ).Queryable().AsNoTracking().FirstOrDefault( s => s.Guid == sourceGuid.Value );
                }
            }
        }

        #endregion Parse Helpers

        #region IEntityReferenceFieldType

        /// <inheritdoc/>
        List<ReferencedEntity> IEntityReferenceFieldType.GetReferencedEntities( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            Helper.ParseConnectionTypeSettingsDelimitedGuids( privateValue, out var typeGuid, out var opportunityGuid, out var statusGuid, out var sourceGuid );

            if ( !typeGuid.HasValue && !opportunityGuid.HasValue && !statusGuid.HasValue && !sourceGuid.HasValue )
            {
                return null;
            }

            var references = new List<ReferencedEntity>();

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                if ( typeGuid.HasValue )
                {
                    var id = new ConnectionTypeService( rockContext ).GetId( typeGuid.Value );
                    if ( id.HasValue )
                    {
                        references.Add( new ReferencedEntity( EntityTypeCache.GetId<ConnectionType>().Value, id.Value ) );
                    }
                }

                if ( opportunityGuid.HasValue )
                {
                    var id = new ConnectionOpportunityService( rockContext ).GetId( opportunityGuid.Value );
                    if ( id.HasValue )
                    {
                        references.Add( new ReferencedEntity( EntityTypeCache.GetId<ConnectionOpportunity>().Value, id.Value ) );
                    }
                }

                if ( statusGuid.HasValue )
                {
                    var id = new ConnectionStatusService( rockContext ).GetId( statusGuid.Value );
                    if ( id.HasValue )
                    {
                        references.Add( new ReferencedEntity( EntityTypeCache.GetId<ConnectionStatus>().Value, id.Value ) );
                    }
                }

                if ( sourceGuid.HasValue )
                {
                    var id = new ConnectionTypeSourceService( rockContext ).GetId( sourceGuid.Value );
                    if ( id.HasValue )
                    {
                        references.Add( new ReferencedEntity( EntityTypeCache.GetId<ConnectionTypeSource>().Value, id.Value ) );
                    }
                }
            }

            return references.Count > 0 ? references : null;
        }

        /// <inheritdoc/>
        List<ReferencedProperty> IEntityReferenceFieldType.GetReferencedProperties( Dictionary<string, string> privateConfigurationValues )
        {
            return new List<ReferencedProperty>
            {
                new ReferencedProperty( EntityTypeCache.GetId<ConnectionType>().Value, nameof( ConnectionType.Name ) ),
                new ReferencedProperty( EntityTypeCache.GetId<ConnectionOpportunity>().Value, nameof( ConnectionOpportunity.Name ) ),
                new ReferencedProperty( EntityTypeCache.GetId<ConnectionStatus>().Value, nameof( ConnectionStatus.Name ) ),
                new ReferencedProperty( EntityTypeCache.GetId<ConnectionTypeSource>().Value, nameof( ConnectionTypeSource.Name ) )
            };
        }

        #endregion IEntityReferenceFieldType

        /// <summary>
        /// Wire shape of the public edit value: one nullable ListItemBag per persisted slot.
        /// </summary>
        private class ConnectionTypeSettingsEditValue
        {
            public ListItemBag ConnectionType { get; set; }
            public ListItemBag ConnectionOpportunity { get; set; }
            public ListItemBag ConnectionStatus { get; set; }
            public ListItemBag ConnectionTypeSource { get; set; }
        }
    }
}
