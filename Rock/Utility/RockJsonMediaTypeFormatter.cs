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
#if REVIEW_NETFRAMEWORK
using System.Data.Entity;
using System.Linq;
using System.Net.Http.Formatting;
using System.Text;
using System.Web;
#endif

using Rock.Configuration;
using Rock.Web.Cache;

namespace Rock.Utility
{
#if REVIEW_NETFRAMEWORK
    /// <summary>
    /// 
    /// </summary>
    public class RockJsonMediaTypeFormatter : JsonMediaTypeFormatter
    {
        /// <summary>
        /// 
        /// </summary>
        private class LoadAttributesOptions
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="LoadAttributesOptions"/> class.
            /// </summary>
            /// <param name="loadAttributesEnabled">if set to <c>true</c> [load attributes enabled].</param>
            /// <param name="serializeInSimpleMode">if set to <c>true</c> [serialize in simple mode].</param>
            /// <param name="limitToAttributeKeyList">The limit to attribute key list.</param>
            /// <param name="person">The person.</param>
            public LoadAttributesOptions( bool loadAttributesEnabled, bool serializeInSimpleMode, string[] limitToAttributeKeyList, Rock.Model.Person person )
            {
                LoadAttributesEnabled = loadAttributesEnabled;
                SerializeInSimpleMode = serializeInSimpleMode;
                LimitToAttributeKeyList = limitToAttributeKeyList ?? new string[0];
                Person = person;
            }

            /// <summary>
            /// The context items key
            /// </summary>
            public static readonly string ContextItemsKey = $"{typeof( RockJsonMediaTypeFormatter ).FullName}:LoadAttributesOptions";

            /// <summary>
            /// Gets or sets a value indicating whether [load attributes].
            /// </summary>
            /// <value>
            ///   <c>true</c> if [load attributes]; otherwise, <c>false</c>.
            /// </value>
            public readonly bool LoadAttributesEnabled;

            /// <summary>
            /// Gets or sets the limit to attribute key list.
            /// </summary>
            /// <value>
            /// The limit to attribute key list.
            /// </value>
            public readonly string[] LimitToAttributeKeyList;

            /// <summary>
            /// Gets or sets a value indicating whether [serialize in simple mode].
            /// </summary>
            /// <value>
            /// <c>true</c> if [serialize in simple mode]; otherwise, <c>false</c>.
            /// </value>
            public readonly bool SerializeInSimpleMode;

            /// <summary>
            /// Gets or sets the person that initiated the REST request
            /// </summary>
            /// <value>
            /// The person.
            /// </value>
            public readonly Rock.Model.Person Person;

            public override string ToString()
            {
                return $"LoadAttributesEnabled:{LoadAttributesEnabled}&{SerializeInSimpleMode}, {Person}";
            }
        }

        /// <summary>
        /// Returns a specialized instance of the <see cref="T:System.Net.Http.Formatting.MediaTypeFormatter" /> that can format a response for the given parameters.
        /// </summary>
        /// <param name="type">The type to format.</param>
        /// <param name="request">The request.</param>
        /// <param name="mediaType">The media type.</param>
        /// <returns>
        /// Returns <see cref="T:System.Net.Http.Formatting.MediaTypeFormatter" />.
        /// </returns>
        public override MediaTypeFormatter GetPerRequestFormatterInstance( Type type, System.Net.Http.HttpRequestMessage request, System.Net.Http.Headers.MediaTypeHeaderValue mediaType )
        {
            var qryParams = System.Web.HttpUtility.ParseQueryString( request.RequestUri.Query );
            string loadAttributes = qryParams["LoadAttributes"] ?? string.Empty;

            string[] limitToAttributeKeyList = qryParams["AttributeKeys"]?.Split( new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries ).Select( a => a.Trim() ).ToArray();

            // if "simple" or True is specified in the LoadAttributes param, tell the formatter to serialize in Simple mode
            bool serializeInSimpleMode = loadAttributes.Equals( "simple", StringComparison.OrdinalIgnoreCase ) || ( loadAttributes.AsBooleanOrNull() ?? false );

            // if either "simple", "expanded", or True is specified in the LoadAttributes param, tell the formatter to load the attributes on the way out
            bool loadAttributesEnabled = serializeInSimpleMode || loadAttributes.Equals( "expanded", StringComparison.OrdinalIgnoreCase );

            Rock.Model.Person person = null;

            // NOTE: request.Properties["Person"] gets set in Rock.Rest.Filters.SecurityAttribute.OnActionExecuting
            if ( loadAttributesEnabled && request.Properties.ContainsKey( "Person" ) )
            {
                person = request.Properties["Person"] as Rock.Model.Person;
            }

            // store the request options in HttpContext.Current.Items so they are thread safe, and only for this request
            var loadAttributesOptions = new LoadAttributesOptions( loadAttributesEnabled, serializeInSimpleMode, limitToAttributeKeyList, person );
            HttpContext.Current.Items[LoadAttributesOptions.ContextItemsKey] = loadAttributesOptions;

            return base.GetPerRequestFormatterInstance( type, request, mediaType );
        }

        /// <summary>
        /// Called during serialization to write an object of the specified type to the specified stream.
        /// </summary>
        /// <param name="type">The type of the object to write.</param>
        /// <param name="value">The object to write.</param>
        /// <param name="writeStream">The stream to write to.</param>
        /// <param name="effectiveEncoding">The encoding to use when writing.</param>
        public override void WriteToStream( Type type, object value, System.IO.Stream writeStream, Encoding effectiveEncoding )
        {
            bool isSelectAndExpand = false;
            List<object> selectAndExpandList = null;
            if ( value is IQueryable<object> && typeof( IQueryable<Rock.Data.IEntity> ).IsAssignableFrom( type ) )
            {
                Type valueType = value.GetType();

                // if this is an OData 'SelectAndExpand', we have convert stuff to Dictionary manually to get the stuff to serialize the way we want
                if ( valueType.IsGenericType && valueType.GenericTypeArguments[0].Name == "SelectAllAndExpand`1" )
                {
                    isSelectAndExpand = true;

                    var selectExpandQry = value as IQueryable<object>;

                    selectAndExpandList = selectExpandQry.ToList();
                }
            }

            var loadAttributesOptions = HttpContext.Current.Items[LoadAttributesOptions.ContextItemsKey] as LoadAttributesOptions;
            if ( loadAttributesOptions == null )
            {
                // shouldn't happen, but just in case
                loadAttributesOptions = new LoadAttributesOptions( false, false, null, null );
            }

            // query should be filtered by now, so iterate thru items and load attributes before the response is serialized
            if ( loadAttributesOptions.LoadAttributesEnabled )
            {
                IEnumerable<Attribute.IHasAttributes> items = null;

                if ( value is IEnumerable<Attribute.IHasAttributes> )
                {
                    // if the REST call specified that Attributes should be loaded and we are returning a list of IHasAttributes..
                    // Also, do a ToList() to fetch the query into a list (instead re-querying multiple times)
                    items = ( value as IEnumerable<Attribute.IHasAttributes> ).ToList();

                    // Assign the items list back to value
                    value = items;
                }
                else if ( value is Attribute.IHasAttributes )
                {
                    // if the REST call specified that Attributes should be loaded and we are returning a single IHasAttributes..
                    items = new List<Attribute.IHasAttributes>( new Attribute.IHasAttributes[] { value as Attribute.IHasAttributes } );
                }
                else if ( isSelectAndExpand && selectAndExpandList != null )
                {
                    //// 'SelectAndExpand' buries the Entity in a private field called 'Instance', 
                    //// so use reflection to get that and load the attributes for each

                    var itemsList = new List<Attribute.IHasAttributes>();
                    foreach ( var selectExpandItem in selectAndExpandList )
                    {
                        var entityProperty = selectExpandItem.GetType().GetProperty( "Instance" );
                        var entity = entityProperty.GetValue( selectExpandItem ) as Attribute.IHasAttributes;
                        if ( entity != null )
                        {
                            itemsList.Add( entity );
                        }

                        entityProperty.SetValue( selectExpandItem, entity );
                    }

                    items = itemsList;
                }

                List<AttributeCache> limitToAttributes = null;
                if ( loadAttributesOptions.LimitToAttributeKeyList?.Any() == true && type.IsGenericType )
                {
                    var entityTypeType = type.GenericTypeArguments[0];
                    if ( entityTypeType != null )
                    {
                        var entityType = EntityTypeCache.Get( entityTypeType );
                        var entityTypeAttributesList = AttributeCache.GetByEntityType( entityType.Id );
                        limitToAttributes = entityTypeAttributesList?.Where( a => loadAttributesOptions.LimitToAttributeKeyList.Contains( a.Key, StringComparer.OrdinalIgnoreCase ) ).ToList();
                    }
                }

                if ( items != null )
                {
                    using ( var rockContext = RockApp.Current.CreateRockContext() )
                    {
                        foreach ( var item in items )
                        {
                            Rock.Attribute.Helper.LoadAttributes( item, rockContext, limitToAttributes );
                        }

                        FilterAttributes( rockContext, items, loadAttributesOptions.Person );
                    }
                }
            }

            // Special Code if an $expand clause is specified and a $select clause is NOT specified
            // This fixes a couple of issues:
            //  1) our special loadAttributes stuff didn't work if $expand is specified
            //  2) Only non-virtual,non-inherited fields were included (for example: Person.PrimaryAliasId, etc, wasn't getting included) if $expand was specified
            if ( isSelectAndExpand )
            {
                using ( var rockContext = RockApp.Current.CreateRockContext() )
                {
                    List<Dictionary<string, object>> valueAsDictionary = GetSelectAndExpandDictionaryObject( type, selectAndExpandList, rockContext, loadAttributesOptions );
                    base.WriteToStream( type, valueAsDictionary, writeStream, effectiveEncoding );
                }

                return;
            }

            base.WriteToStream( type, value, writeStream, effectiveEncoding );
        }

        /// <summary>
        /// Gets the select and expand dictionary object.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="selectAndExpandList">The select and expand list.</param>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="loadAttributesOptions">The load attributes options.</param>
        /// <returns></returns>
        private static List<Dictionary<string, object>> GetSelectAndExpandDictionaryObject( Type type, List<object> selectAndExpandList, Rock.Data.RockContext rockContext, LoadAttributesOptions loadAttributesOptions )
        {
            // The normal SelectAllAndExpand converts stuff into dictionaries, but some stuff ends up missing
            // So, this will do all that manually using reflection and our own dictionary of each Entity
            var valueAsDictionary = new List<Dictionary<string, object>>();
            var isPersonModel = type.IsGenericType && type.GenericTypeArguments[0] == typeof( Rock.Model.Person );
            Dictionary<int, Rock.Model.PersonAlias> personAliasLookup = null;
            if ( isPersonModel )
            {
                var personIds = selectAndExpandList.Select( a => ( a.GetPropertyValue( "Instance" ) as Rock.Model.Person ).Id ).ToList();

                // NOTE: If this is a really long list of PersonIds (20000+ or so), this might time out or get an error, 
                // so if it is more than 20000 just get *all* the PersonAlias records which would probably be much faster than a giant where clause
                var personAliasQry = new Rock.Model.PersonAliasService( rockContext ).Queryable().AsNoTracking();
                if ( personIds.Count < 20000 )
                {
                    personAliasLookup = personAliasQry.Where( a => personIds.Contains( a.PersonId ) && a.AliasPersonId == a.PersonId ).ToDictionary( k => k.PersonId, v => v );
                }
                else
                {
                    personAliasLookup = personAliasQry.Where( a => a.AliasPersonId == a.PersonId ).ToDictionary( k => k.PersonId, v => v );
                }
            }

            foreach ( var selectExpandItem in selectAndExpandList )
            {
                var entityProperty = selectExpandItem.GetType().GetProperty( "Instance" );
                var entity = entityProperty.GetValue( selectExpandItem ) as Rock.Data.IEntity;
                if ( entity is Rock.Model.Person )
                {
                    // if this is a SelectAndExpand of Person, we manually need to load Aliases so that the PrimaryAliasId is populated
                    var person = entity as Rock.Model.Person;
                    if ( !person.Aliases.Any() )
                    {
                        var primaryAlias = personAliasLookup.GetValueOrNull( person.Id );
                        if ( primaryAlias != null )
                        {
                            person.Aliases.Add( personAliasLookup[person.Id] );
                        }
                    }
                }

                Dictionary<string, object> valueDictionary = new Dictionary<string, object>();

                // add the "Expanded" stuff first to emulate the default behavior
                var expandedStuff = selectExpandItem.GetPropertyValue( "Container" );
                while ( expandedStuff != null )
                {
                    var expandedName = expandedStuff.GetPropertyValue( "Name" ) as string;
                    var expandedValue = expandedStuff.GetPropertyValue( "Value" );
                    valueDictionary.Add( expandedName, expandedValue );
                    expandedStuff = expandedStuff.GetPropertyValue( "Next" );
                }

                // add each of the Entity's properties
                foreach ( var entityKeyValue in entity.ToDictionary() )
                {
                    valueDictionary.Add( entityKeyValue.Key, entityKeyValue.Value );
                }

                // if LoadAttributes was specified, add those last
                if ( loadAttributesOptions.LoadAttributesEnabled && ( entity is Attribute.IHasAttributes ) )
                {
                    // Add Attributes and AttributeValues
                    valueDictionary.Add( "Attributes", ( entity as Attribute.IHasAttributes ).Attributes );
                    valueDictionary.Add( "AttributeValues", ( entity as Attribute.IHasAttributes ).AttributeValues );
                }

                valueAsDictionary.Add( valueDictionary );
            }

            return valueAsDictionary;
        }

        /// <summary>
        /// Filters the attributes.
        /// </summary>
        /// <param name="rockContext">The rock context.</param>
        /// <param name="items">The items.</param>
        /// <param name="person">The person.</param>
        private static void FilterAttributes( Data.RockContext rockContext, IEnumerable<Attribute.IHasAttributes> items, Rock.Model.Person person )
        {
            if ( !items.Any() )
            {
                return;
            }

            var itemType = items.First().GetType();

            var entityType = EntityTypeCache.Get( itemType );
            if ( entityType == null )
            {
                // shouldn't happen
                return;
            }

            var entityTypeAttributes = AttributeCache.GetByEntityType( entityType.Id );

            // only return attributes that the person has VIEW auth to
            // NOTE: There are some Attributes that even Admin doesn't have VIEW auth so (For example, some of obsolete DISC attributes)
            foreach ( var attribute in entityTypeAttributes )
            {
                if ( !attribute.IsAuthorized( Rock.Security.Authorization.VIEW, person ) )
                {
                    foreach ( var item in items )
                    {
                        if ( item.AttributeValues.ContainsKey( attribute.Key ) )
                        {
                            item.AttributeValues.Remove( attribute.Key );
                        }

                        if ( item.Attributes.ContainsKey( attribute.Key ) )
                        {
                            item.Attributes.Remove( attribute.Key );
                        }
                    }
                }
            }

            /*
                10/15/2026 - MSE

                Component settings (payment gateway credentials, storage provider keys,
                job and workflow action passwords) are stored as attribute values. Those
                attributes usually have no security of their own, so VIEW falls through
                to the global default and every REST reader passes the check above. A
                sensitive attribute is only kept when the person can edit the attribute
                or the item that owns the value. Edit on the attribute defaults to Rock
                Administration, and edit on the item lets an admin delegate a single
                gateway the same way the Gateway Detail block does.

                Reason: Keep component secrets out of v1 REST responses for people who cannot edit them.
            */
            var isHiddenSensitiveAttribute = new Dictionary<int, bool>();

            foreach ( var item in items )
            {
                if ( item.Attributes == null )
                {
                    continue;
                }

                var keysToRemove = new List<string>();

                foreach ( var keyValue in item.Attributes )
                {
                    var attribute = keyValue.Value;

                    if ( attribute == null )
                    {
                        continue;
                    }

                    if ( !isHiddenSensitiveAttribute.TryGetValue( attribute.Id, out var isHidden ) )
                    {
                        isHidden = SensitiveAttributeHelper.IsSensitiveAttribute( attribute )
                            && !attribute.IsAuthorized( Rock.Security.Authorization.EDIT, person );
                        isHiddenSensitiveAttribute.Add( attribute.Id, isHidden );
                    }

                    if ( isHidden )
                    {
                        keysToRemove.Add( keyValue.Key );
                    }
                }

                if ( !keysToRemove.Any() )
                {
                    continue;
                }

                if ( item is Rock.Security.ISecured securedItem && securedItem.IsAuthorized( Rock.Security.Authorization.EDIT, person ) )
                {
                    continue;
                }

                foreach ( var key in keysToRemove )
                {
                    item.Attributes.Remove( key );
                    item.AttributeValues?.Remove( key );
                }
            }
        }

        /// <summary>
        /// Called during serialization to get the <see cref="T:Newtonsoft.Json.JsonWriter" />.
        /// </summary>
        /// <param name="type">The type of the object to write.</param>
        /// <param name="writeStream">The stream to write to.</param>
        /// <param name="effectiveEncoding">The encoding to use when writing.</param>
        /// <returns>
        /// The writer to use during serialization.
        /// </returns>
        public override Newtonsoft.Json.JsonWriter CreateJsonWriter( Type type, System.IO.Stream writeStream, Encoding effectiveEncoding )
        {
            var loadAttributesOptions = HttpContext.Current.Items[LoadAttributesOptions.ContextItemsKey] as LoadAttributesOptions;
            if ( loadAttributesOptions == null )
            {
                // shouldn't happen, but just in case
                loadAttributesOptions = new LoadAttributesOptions( false, false, null, null );
            }

            if ( loadAttributesOptions.LoadAttributesEnabled && loadAttributesOptions.SerializeInSimpleMode )
            {
                // Use the RockJsonTextWriter when we need to Serialize Model.AttributeValues and Model.Attributes in simple mode
                return new RockJsonTextWriter( new System.IO.StreamWriter( writeStream ), loadAttributesOptions.SerializeInSimpleMode );
            }
            else
            {
                return base.CreateJsonWriter( type, writeStream, effectiveEncoding );
            }
        }
    }
#endif

    /// <summary>
    /// Decides which attributes hold secrets that REST readers may only receive
    /// when they can edit them. Kept apart from <see cref="RockJsonMediaTypeFormatter"/>
    /// so callers do not need a reference to the Web API formatting assembly.
    /// </summary>
    internal static class SensitiveAttributeHelper
    {
        /// <summary>
        /// Determines whether the attribute holds a secret, such as a password
        /// field or a component setting (gateway credentials, provider keys).
        /// Readers need EDIT on the attribute, not only VIEW, to receive its values.
        /// </summary>
        /// <param name="attribute">The attribute.</param>
        /// <returns><c>true</c> if the attribute is sensitive; otherwise, <c>false</c>.</returns>
        internal static bool IsSensitiveAttribute( AttributeCache attribute )
        {
            if ( attribute == null )
            {
                return false;
            }

            /*
                10/15/2026 - MSE

                The component checks fail closed. When the entity type named by the
                attribute or its qualifier has no cache entry, or its class cannot be
                loaded (for example a plugin gateway that was uninstalled while its
                gateway rows and credentials stay in the database) and it is not a
                model entity, the attribute is treated as a component setting. The
                entity types are read through EntityTypeCache, so a query runs only
                on a cache miss.

                Reason: Keep credentials of uninstalled or renamed components out of v1 REST responses.
            */
            var isAttributeEntityTypeComponent = attribute.EntityTypeId.HasValue
                && IsComponentEntityType( EntityTypeCache.Get( attribute.EntityTypeId.Value ) );

            var isQualifierEntityTypeComponent = false;

            if ( IsEntityTypeQualifierColumn( attribute.EntityTypeQualifierColumn ) )
            {
                var qualifierEntityTypeId = attribute.EntityTypeQualifierValue.AsIntegerOrNull();

                if ( qualifierEntityTypeId.HasValue )
                {
                    isQualifierEntityTypeComponent = IsComponentEntityType( EntityTypeCache.Get( qualifierEntityTypeId.Value ) );
                }
            }

            return IsSensitiveAttribute( attribute.ConfigurationValues, isAttributeEntityTypeComponent, attribute.EntityTypeQualifierColumn, isQualifierEntityTypeComponent );
        }

        /// <summary>
        /// Determines whether an attribute with the specified details holds a secret.
        /// An attribute is sensitive when it is a password field, when it belongs to
        /// a component type (component level settings such as the SMTP password), or
        /// when it is qualified by a component entity type (component instance settings
        /// such as financial gateway, asset storage provider and workflow action settings).
        /// </summary>
        /// <param name="configurationValues">The attribute configuration values.</param>
        /// <param name="isAttributeEntityTypeComponent"><c>true</c> if the attribute belongs to a component type (see <see cref="IsComponentEntityType(Func{Type}, bool)"/>).</param>
        /// <param name="entityTypeQualifierColumn">The attribute entity type qualifier column.</param>
        /// <param name="isQualifierEntityTypeComponent"><c>true</c> if the qualifier value names a component type (see <see cref="IsComponentEntityType(Func{Type}, bool)"/>).</param>
        /// <returns><c>true</c> if the attribute is sensitive; otherwise, <c>false</c>.</returns>
        internal static bool IsSensitiveAttribute( IDictionary<string, string> configurationValues, bool isAttributeEntityTypeComponent, string entityTypeQualifierColumn, bool isQualifierEntityTypeComponent )
        {
            // TextField and EncryptedTextField both use this key for password fields.
            if ( configurationValues != null
                && configurationValues.TryGetValue( "ispassword", out var isPassword )
                && isPassword.AsBoolean() )
            {
                return true;
            }

            if ( isAttributeEntityTypeComponent )
            {
                return true;
            }

            return isQualifierEntityTypeComponent && IsEntityTypeQualifierColumn( entityTypeQualifierColumn );
        }

        /// <summary>
        /// Determines whether the cached entity type is a component type, failing
        /// closed when it is missing or its class cannot be loaded.
        /// </summary>
        /// <param name="entityTypeCache">The cached entity type, or <c>null</c> when it was not found.</param>
        /// <returns><c>true</c> if the entity type is, or may be, a component type; otherwise, <c>false</c>.</returns>
        private static bool IsComponentEntityType( EntityTypeCache entityTypeCache )
        {
            if ( entityTypeCache == null )
            {
                return true;
            }

            return IsComponentEntityType( entityTypeCache.GetEntityType, entityTypeCache.IsEntity );
        }

        /// <summary>
        /// Determines whether an entity type is a component type. When its class
        /// cannot be loaded, it is treated as a component unless it is a model entity.
        /// </summary>
        /// <param name="getEntityType">Loads the class of the entity type. It may return <c>null</c> or throw when the class cannot be loaded.</param>
        /// <param name="isEntity"><c>true</c> if the entity type is a model entity.</param>
        /// <returns><c>true</c> if the entity type is, or may be, a component type; otherwise, <c>false</c>.</returns>
        internal static bool IsComponentEntityType( Func<Type> getEntityType, bool isEntity )
        {
            Type entityType;

            try
            {
                entityType = getEntityType();
            }
            catch
            {
                // Type.GetType can throw (for example FileLoadException or
                // BadImageFormatException) for a broken plugin assembly.
                return true;
            }

            if ( entityType == null )
            {
                return !isEntity;
            }

            return typeof( Rock.Extension.Component ).IsAssignableFrom( entityType );
        }

        /// <summary>
        /// Determines whether the qualifier column holds an entity type identifier,
        /// such as EntityTypeId, ComponentEntityTypeId or StorageEntityTypeId.
        /// </summary>
        /// <param name="entityTypeQualifierColumn">The entity type qualifier column.</param>
        /// <returns><c>true</c> if the column holds an entity type identifier; otherwise, <c>false</c>.</returns>
        private static bool IsEntityTypeQualifierColumn( string entityTypeQualifierColumn )
        {
            return entityTypeQualifierColumn != null
                && entityTypeQualifierColumn.EndsWith( "EntityTypeId", StringComparison.OrdinalIgnoreCase );
        }
    }
}
