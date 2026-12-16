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
using System.Linq;
using System.Runtime.Serialization;

using Rock.Data;
using Rock.Model;

namespace Rock.Web.Cache
{
    /// <summary>
    /// Cached metadata for a <see cref="FlexibleDocumentModel"/>: the registry
    /// entry that describes one type of <see cref="FlexibleDocument"/>. The cache
    /// holds the model's contract (key, name, documentation, active state) and
    /// answers security questions for the documents that inherit from it. It never
    /// holds documents, payloads, or document counts; those stay in the database.
    /// </summary>
    [Serializable]
    [DataContract]
    public class FlexibleDocumentModelCache : ModelCache<FlexibleDocumentModelCache, FlexibleDocumentModel>
    {
        #region Properties

        /// <summary>
        /// Gets the unique key that identifies the model, such as <c>ProjectChecklist</c>.
        /// Lava templates and agent tools address a model by this value.
        /// </summary>
        [DataMember]
        public string Key { get; private set; }

        /// <summary>
        /// Gets the display name of the model.
        /// </summary>
        [DataMember]
        public string Name { get; private set; }

        /// <summary>
        /// Gets the short description of what the model is for.
        /// </summary>
        [DataMember]
        public string Description { get; private set; }

        /// <summary>
        /// Gets the long-form contract that tells humans and agents what documents
        /// of this model contain and how the indexed columns are used.
        /// </summary>
        [DataMember]
        public string Documentation { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the model is part of the core system.
        /// System models cannot be modified or deleted through the agent tools.
        /// </summary>
        [DataMember]
        public bool IsSystem { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the model is active. The agent skill's
        /// AddOrUpdateFlexibleDocument refuses to add documents to an inactive
        /// model; the Lava entity commands, REST, and C# callers do not check it.
        /// </summary>
        [DataMember]
        public bool IsActive { get; private set; }

        #endregion Properties

        #region Methods

        /// <summary>
        /// Copies the cached values from the specified entity.
        /// </summary>
        /// <param name="entity">The source <see cref="FlexibleDocumentModel"/>.</param>
        public override void SetFromEntity( IEntity entity )
        {
            base.SetFromEntity( entity );

            if ( !( entity is FlexibleDocumentModel model ) )
            {
                return;
            }

            Key = model.Key;
            Name = model.Name;
            Description = model.Description;
            Documentation = model.Documentation;
            IsSystem = model.IsSystem;
            IsActive = model.IsActive;
        }

        /// <summary>
        /// Gets the structured contract stored in <see cref="Documentation"/>.
        /// </summary>
        /// <returns>
        /// The parsed <see cref="FlexibleDocumentModelDocumentation"/>, or
        /// <c>null</c> when the column holds prose, in which case callers render
        /// <see cref="Documentation"/> as plain text.
        /// </returns>
        public FlexibleDocumentModelDocumentation GetDocumentation()
        {
            return FlexibleDocumentModelDocumentation.Parse( Documentation );
        }

        /// <summary>
        /// Returns the cached model with the specified unique key, or <c>null</c>
        /// when no model has that key.
        /// </summary>
        /// <remarks>
        /// The comparison is case-insensitive to agree with the database's unique
        /// index on the <c>Key</c> column, which uses Rock's default
        /// case-insensitive collation.
        /// </remarks>
        /// <param name="key">The model key, such as <c>ProjectChecklist</c>.</param>
        /// <returns>The matching <see cref="FlexibleDocumentModelCache"/>, or <c>null</c>.</returns>
        public static FlexibleDocumentModelCache GetByKey( string key )
        {
            return GetByKey( key, null );
        }

        /// <summary>
        /// Returns the cached model with the specified unique key, or <c>null</c>
        /// when no model has that key.
        /// </summary>
        /// <param name="key">The model key, such as <c>ProjectChecklist</c>.</param>
        /// <param name="rockContext">The context to use when the cache must be loaded from the database.</param>
        /// <returns>The matching <see cref="FlexibleDocumentModelCache"/>, or <c>null</c>.</returns>
        public static FlexibleDocumentModelCache GetByKey( string key, RockContext rockContext )
        {
            /*
                9/15/2026 - CLAUDE

                The lookup scans All() rather than keeping a static key-to-id
                dictionary the way LavaApplicationCache does for slugs. The set of
                models is small, and All() is backed by the distributed all-ids
                list that UpdateCachedEntity maintains, so a model added on one
                web farm node is found on every node without a per-node flush
                and without any in-process locking.

                Reason: Web-farm-correct key lookups with no static index to keep in sync.
            */
            if ( key.IsNullOrWhiteSpace() )
            {
                return null;
            }

            var trimmedKey = key.Trim();

            return All( rockContext )
                .FirstOrDefault( m => string.Equals( m.Key, trimmedKey, StringComparison.OrdinalIgnoreCase ) );
        }

        /// <summary>
        /// Returns the model's name, falling back to its key.
        /// </summary>
        /// <returns>A display string for the model.</returns>
        public override string ToString()
        {
            return Name.IsNullOrWhiteSpace() ? Key : Name;
        }

        #endregion Methods
    }
}
