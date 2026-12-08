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
using System.Collections.Generic;

#if NETFRAMEWORK
using System.Web.UI;
#endif

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Enums.Security;
using Rock.Model;
using Rock.Security;

namespace Rock.Field.Types
{
    /// <summary>
    /// Lava Field Type.  Stored as text
    /// </summary>
    [FieldTypeUsage( FieldTypeUsage.System )]
    [RockPlatformSupport( Utility.RockPlatform.WebForms, Utility.RockPlatform.Obsidian )]
    [Rock.SystemGuid.FieldTypeGuid( Rock.SystemGuid.FieldType.LAVA )]
    public class LavaFieldType : CodeEditorFieldType, IEntityContextFieldType
    {
        #region Formatting

        /// <inheritdoc/>
        public override string GetTextValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            return GetTextValue( privateValue, null, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public override string GetHtmlValue( string privateValue, Dictionary<string, string> privateConfigurationValues )
        {
            // Default method tries to HTML encode which we don't want to do.
            return GetHtmlValue( privateValue, null, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public override string FormatValue( string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed )
        {
            /*
                12/8/26 - CLAUDE

                The base FormatValue now calls GetTextValue, which for this
                field type resolves the Lava. This override keeps the previous
                output: the raw value, truncated when condensed. It also keeps
                the entity overload below from resolving the Lava a second
                time, since that overload resolves it and then calls the base,
                which calls this method.

                Reason: Preserve existing FormatValue output for Lava values.
            */
            if ( condensed )
            {
                return privateValue.Truncate( CondensedTruncateLength );
            }

            return privateValue;
        }

        /// <inheritdoc/>
        public override string FormatValue( int? entityTypeId, int? entityId, string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed )
        {
            string newValue = privateValue;

            if ( privateValue.IsLavaTemplate() )
            {
                // The context stays open while the Lava resolves so the
                // template can lazy load properties of the entity.
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    var mergeFields = Rock.Lava.LavaHelper.GetCommonMergeFields( null );
                    if ( entityTypeId.HasValue && entityId.HasValue )
                    {
                        var entity = new EntityTypeService( rockContext ).GetEntity( entityTypeId.Value, entityId.Value );
                        if ( entity != null )
                        {
                            mergeFields.Add( "Entity", entity );
                        }
                    }
                    newValue = privateValue.ResolveMergeFields( mergeFields ).Trim();
                }
            }

            return base.FormatValue( entityTypeId, entityId, newValue, privateConfigurationValues, condensed );
        }

        /// <inheritdoc/>
        public override string FormatValueAsHtml( int? entityTypeId, int? entityId, string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed = false )
        {
            // implementing this as the base method encodes the HTML and we don't want to do that with the Lava control
            return FormatValue( entityTypeId, entityId, privateValue, privateConfigurationValues, condensed );
        }

        /// <inheritdoc/>
        public override string FormatValueAsHtml( string privateValue, Dictionary<string, string> privateConfigurationValues, bool condensed = false )
        {
            // implementing this as the base method encodes the HTML and we don't want to do that with the Lava control
            return FormatValue( privateValue, privateConfigurationValues, condensed );
        }

        #endregion

        #region Editor Control

        /// <inheritdoc/>
        public override StringValidationRule GetValidationRules( Dictionary<string, string> privateConfigurationValues )
        {
            return StringValueValidator.GetEffectiveRules( StringValidationProfile.Unrestricted );
        }

        #endregion

        #region Persistence

        /// <inheritdoc/>
        public override bool IsPersistedValueSupported( Dictionary<string, string> privateConfigurationValues )
        {
            // Lava could cause a different result with each render.
            return false;
        }

        #endregion

        #region IEntityContextFieldType

        /// <inheritdoc/>
        public string GetTextValue( string privateValue, int entityTypeId, int entityId, Dictionary<string, string> privateConfigurationValues )
        {
            if ( !privateValue.IsLavaTemplate() )
            {
                return privateValue;
            }

            using ( var rockContext = RockApp.Current.CreateRockContext() )
            {
                var entity = Reflection.GetIEntityForEntityType( entityTypeId, entityId, rockContext );

                return GetTextValue( privateValue, entity, privateConfigurationValues );
            }
        }

        /// <inheritdoc/>
        public string GetTextValue( string privateValue, IEntity entity, Dictionary<string, string> privateConfigurationValues )
        {
            if ( !privateValue.IsLavaTemplate() )
            {
                return privateValue;
            }

            var mergeFields = Rock.Lava.LavaHelper.GetCommonMergeFields( null );

            if ( entity != null )
            {
                mergeFields.Add( "Entity", entity );
            }

            return privateValue.ResolveMergeFields( mergeFields ).Trim();
        }

        /// <inheritdoc/>
        public string GetHtmlValue( string privateValue, int entityTypeId, int entityId, Dictionary<string, string> privateConfigurationValues )
        {
            return GetTextValue( privateValue, entityTypeId, entityId, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public string GetHtmlValue( string privateValue, IEntity entity, Dictionary<string, string> privateConfigurationValues )
        {
            return GetTextValue( privateValue, entity, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public string GetCondensedTextValue( string privateValue, int entityTypeId, int entityId, Dictionary<string, string> privateConfigurationValues )
        {
            var value = GetTextValue( privateValue, entityTypeId, entityId, privateConfigurationValues );

            return value?.Truncate( CondensedTruncateLength );
        }

        /// <inheritdoc/>
        public string GetCondensedTextValue( string privateValue, IEntity entity, Dictionary<string, string> privateConfigurationValues )
        {
            var value = GetTextValue( privateValue, entity, privateConfigurationValues );

            return value?.Truncate( CondensedTruncateLength );
        }

        /// <inheritdoc/>
        public string GetCondensedHtmlValue( string privateValue, int entityTypeId, int entityId, Dictionary<string, string> privateConfigurationValues )
        {
            // Don't truncate since we might end up with an un-closed tag.
            return GetHtmlValue( privateValue, entityTypeId, entityId, privateConfigurationValues );
        }

        /// <inheritdoc/>
        public string GetCondensedHtmlValue( string privateValue, IEntity entity, Dictionary<string, string> privateConfigurationValues )
        {
            // Don't truncate since we might end up with an un-closed tag.
            return GetHtmlValue( privateValue, entity, privateConfigurationValues );
        }

        #endregion

        #region Value Hinting

        /// <inheritdoc/>
        internal override FieldTypeHints GetFieldHints( Dictionary<string, string> privateConfigurationValues )
        {
            return new FieldTypeHints
            {
                IsCompleteList = false,
                ValueFormat = "A Lava template, stored exactly as written rather than as the text it produces. It is resolved when the value is displayed, so a value containing curly brace tags is intentional and must not be pre-rendered before storing."
            };
        }

        #endregion
    }
}
