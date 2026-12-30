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
using System.Linq;

using Rock.Model;
using Rock.Security;
using Rock.ViewModels.Utility;
using Rock.Web.Cache;

namespace Rock.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// The Person attribute each person's Chat Points total is written to: Rock's own Chat Points,
    /// or another whole number one the church chose.
    /// </summary>
    internal static class ChatPointsAttribute
    {
        /// <summary>
        /// Rock's own attribute, which totals are written to until the church chooses another.
        /// </summary>
        internal static readonly Guid Own = Rock.SystemGuid.Attribute.PERSON_CHAT_POINTS.AsGuid();

        /// <summary>
        /// Whether an attribute can hold everyone's total: an active whole number that every person has.
        /// </summary>
        /// <param name="attribute">The attribute, or null.</param>
        /// <returns><c>true</c> when it can.</returns>
        internal static bool CanHoldTotals( AttributeCache attribute )
        {
            return attribute != null
                && attribute.IsActive
                && attribute.EntityTypeId == EntityTypeCache.GetId<Person>()
                && attribute.EntityTypeQualifierColumn.IsNullOrWhiteSpace()
                && attribute.FieldTypeId == FieldTypeCache.GetId( Rock.SystemGuid.FieldType.INTEGER.AsGuid() );
        }

        /// <summary>
        /// Says why somebody cannot have totals written to an attribute. Chat writes over whatever is in
        /// it, so it has to be one they may change themselves.
        /// </summary>
        /// <param name="attributeGuid">The attribute, other than Rock's own.</param>
        /// <param name="person">The person who chose it.</param>
        /// <returns>A sentence for the administrator, or null where they can.</returns>
        internal static string WhyNot( Guid attributeGuid, Person person )
        {
            return IsOffered( AttributeCache.Get( attributeGuid ), person ) ? null
                : "Where Totals Are Kept has to be an active whole number Person attribute that you may edit.";
        }

        /// <summary>
        /// Lists the attributes somebody may choose from, Rock's own first. The one stored is among
        /// them even where they may not choose it, so that the screen shows what is so.
        /// </summary>
        /// <param name="stored">The attribute stored, or null for Rock's own.</param>
        /// <param name="person">The person who has the settings open.</param>
        /// <returns>The attributes by name, with the key after a name that several have.</returns>
        internal static List<ListItemBag> List( Guid? stored, Person person )
        {
            var others = AttributeCache.GetByEntityType( EntityTypeCache.GetId<Person>() )
                .Where( attribute => attribute.Guid != Own && ( attribute.Guid == stored || IsOffered( attribute, person ) ) )
                .OrderBy( attribute => attribute.Name )
                .ThenBy( attribute => attribute.Key )
                .ToList();
            var isNameShared = others.ToLookup( attribute => attribute.Name, StringComparer.OrdinalIgnoreCase );

            var list = new List<ListItemBag> { new ListItemBag { Value = Own.ToString(), Text = "Chat Points" } };
            list.AddRange( others.Select( attribute => new ListItemBag
            {
                Value = attribute.Guid.ToString(),
                Text = isNameShared[attribute.Name].Count() > 1 ? $"{attribute.Name} ({attribute.Key})" : attribute.Name
            } ) );

            if ( stored.HasValue && list.All( item => item.Value != stored.Value.ToString() ) )
            {
                list.Add( new ListItemBag { Value = stored.Value.ToString(), Text = "A deleted attribute" } );
            }

            return list;
        }

        private static bool IsOffered( AttributeCache attribute, Person person )
        {
            return CanHoldTotals( attribute ) && attribute.IsAuthorized( Authorization.EDIT, person );
        }
    }
}
