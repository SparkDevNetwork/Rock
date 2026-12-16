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
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Linq.Expressions;

using Rock.Data;
using Rock.Reporting;
using Rock.Web.Cache;

namespace Rock.Model
{
    /// <summary>
    /// Represents a Report (based off of a <see cref="Rock.Model.DataView"/> in Rock).
    /// </summary>
    public partial class Report : Model<Report>, ICategorized
    {
        /// <summary>
        /// Gets the parent security authority for the Report which is its Category
        /// </summary>
        /// <value>
        /// The parent authority of the DataView.
        /// </value>
        public override Security.ISecured ParentAuthority
        {
            get
            {
                if ( this.Category != null )
                {
                    return this.Category;
                }

                return base.ParentAuthority;
            }
        }

        /// <summary>
        /// Gets a value indicating whether this instance is valid.
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is valid; otherwise, <c>false</c>.
        /// </value>
        public override bool IsValid
        {
            get
            {
                var result = base.IsValid;

#if REVIEW_NETFRAMEWORK
                if ( !string.IsNullOrWhiteSpace( this.QueryHint ) && QueryHintDbCommandInterceptor.GetSafeQueryHint( this.QueryHint ) == null )
                {
                    this.ValidationResults.Add( new ValidationResult( "Query Hint must be one or more of the following, separated by commas: RECOMPILE, OPTIMIZE FOR UNKNOWN, FORCE ORDER, MAXDOP n.", new[] { nameof( QueryHint ) } ) );
                    result = false;
                }
#endif

                return result;
            }
        }

        /// <summary>
        /// Gets the attribute value expression.
        /// </summary>
        /// <param name="attributeValues">The attribute values.</param>
        /// <param name="attributeValueParameter">The attribute value parameter.</param>
        /// <param name="parentIdProperty">The parent identifier property.</param>
        /// <param name="attributeId">The attribute identifier.</param>
        /// <param name="usePersistedTextValue">When <c>true</c>, selects the attribute value's persisted display text as a string instead of the raw stored value.</param>
        /// <returns></returns>
        private Expression GetAttributeValueExpression( IQueryable<AttributeValue> attributeValues, ParameterExpression attributeValueParameter, Expression parentIdProperty, int attributeId, bool usePersistedTextValue = false )
        {
            MemberExpression attributeIdProperty = Expression.Property( attributeValueParameter, "AttributeId" );
            MemberExpression entityIdProperty = Expression.Property( attributeValueParameter, "EntityId" );
            Expression attributeIdConstant = Expression.Constant( attributeId );

            Expression attributeIdCompare = Expression.Equal( attributeIdProperty, attributeIdConstant );
            Expression entityIdCompre = Expression.Equal( entityIdProperty, Expression.Convert( parentIdProperty, typeof( int? ) ) );
            Expression andExpression = Expression.And( attributeIdCompare, entityIdCompre );

            /*
                11/13/26 - CLAUDE

                Use the queryable's own expression rather than wrapping the queryable in
                Expression.Constant. EF6 accepts either, but EF Core treats a constant
                IQueryable as an in-memory collection and cannot translate the subquery.

                Reason: Keep attribute report columns translatable on EF Core.
            */
            var match = new Expression[] {
                attributeValues.Expression,
                Expression.Lambda<Func<AttributeValue, bool>>( andExpression, new ParameterExpression[] { attributeValueParameter })
            };

            Expression whereExpression = Expression.Call( typeof( Queryable ), "Where", new Type[] { typeof( AttributeValue ) }, match );

            var attributeValueFieldName = "Value";
            Type attributeValueFieldType = typeof( string );

            if ( usePersistedTextValue )
            {
                // The persisted display text is always a string column and needs no
                // field type resolution.
                attributeValueFieldName = "PersistedTextValue";
            }
            else
            {
                var attributeCache = AttributeCache.Get( attributeId );
                if ( attributeCache != null )
                {
                    attributeValueFieldName = attributeCache.FieldType.Field.AttributeValueFieldName;
                    attributeValueFieldType = attributeCache.FieldType.Field.AttributeValueFieldType;
                }
            }

            MemberExpression valueProperty = Expression.Property( attributeValueParameter, attributeValueFieldName );

            Expression valueLambda = Expression.Lambda( valueProperty, new ParameterExpression[] { attributeValueParameter } );

            Expression selectValue = Expression.Call( typeof( Queryable ), "Select", new Type[] { typeof( AttributeValue ), attributeValueFieldType }, whereExpression, valueLambda );

            Expression firstOrDefault = Expression.Call( typeof( Queryable ), "FirstOrDefault", new Type[] { attributeValueFieldType }, selectValue );

            return firstOrDefault;
        }

        /// <summary>
        /// Returns a <see cref="System.String"/> that represents this instance.
        /// </summary>
        /// <returns>
        /// A <see cref="System.String"/> that represents this instance.
        /// </returns>
        public override string ToString()
        {
            return this.Name;
        }
    }
}
