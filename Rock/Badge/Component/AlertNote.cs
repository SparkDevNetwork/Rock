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
using System.ComponentModel.Composition;
using System.Data;
using System.Data.Entity;
using System.IO;
using System.Linq;

using Microsoft.Extensions.DependencyInjection;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Net;
using Rock.Web.Cache;
using Rock.Web.UI.Controls;

namespace Rock.Badge.Component
{

    /// <summary>
    /// 
    /// </summary>
    [Description( "Displays if the entity has an alert note." )]
    [Export( typeof( BadgeComponent ) )]
    [ExportMetadata( "ComponentName", "Alert Note" )]

    [NoteTypeField( "Note Types",
        Description = "The note types you want to look for alerts on.",
        AllowMultiple = true,
        EntityType = typeof( Rock.Model.Person ),
        IsRequired = true,
        DefaultValue = SystemGuid.NoteType.PERSON_TIMELINE_NOTE,
        Order = 0 )]
    [CodeEditorField( "Badge Content",
        Description = "",
        EditorMode = CodeEditorMode.Lava,
        IsRequired = true,
        DefaultValue = "<span class='label label-danger'>Alert Note Exists</span>",
        Order = 1 )]

    [Rock.SystemGuid.EntityTypeGuid( "139E9BD6-2159-49F0-B8C8-29C7E251BE50")]
    public class AlertNote : BadgeComponent
    {
        /// <inheritdoc/>
        public override void Render( BadgeCache badge, IEntity entity, TextWriter writer )
        {
            List<Guid> noteTypes = new List<Guid>();

            if ( !string.IsNullOrEmpty( GetAttributeValue( badge, "NoteTypes" ) ) )
            {
                noteTypes = Array.ConvertAll( GetAttributeValue( badge, "NoteTypes" ).Split( ',' ), s => new Guid( s ) ).ToList();
            }

            var currentPerson = RockApp.Current.GetRequiredService<IRockRequestContextAccessor>().RockRequestContext?.CurrentPerson;
            var currentPersonId = currentPerson?.Id;

            // check for alert note
            var alertNotes = new NoteService( RockApp.Current.CreateRockContext() ).Queryable().AsNoTracking()
                                .Include( n => n.CreatedByPersonAlias )
                                .Where( n => noteTypes.Contains( n.NoteType.Guid )
                                        && n.EntityId.Value == entity.Id
                                        && n.IsAlert == true
                                        && ( !n.IsPrivateNote || n.CreatedByPersonAlias.PersonId == currentPersonId )
                                        )
                                .ToList();

            var alertNotesExist = alertNotes.Any( n => n.IsAuthorized( Rock.Security.Authorization.VIEW, currentPerson ) );

            if ( alertNotesExist )
            {
                writer.Write( GetAttributeValue( badge, "BadgeContent" ) );
            }
        }
    }
}
