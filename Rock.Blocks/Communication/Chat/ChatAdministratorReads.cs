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
using System.ComponentModel;
using System.Linq;

using Rock.Attribute;
using Rock.Data;
using Rock.Model;
using Rock.Obsidian.UI;

namespace Rock.Blocks.Communication.Chat
{
    /// <summary>
    /// Lists each time a Chat Administrator opened a private chat channel they were not in.
    /// </summary>

    [DisplayName( "Chat Administrator Reads" )]
    [Category( "Communication > Chat" )]
    [Description( "Lists each time a Chat Administrator opened a private chat channel they were not in, as the chat platform recorded it." )]
    [IconCssClass( "ti ti-eye" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    [Rock.SystemGuid.EntityTypeGuid( "91ECBBE7-E635-406A-A8F0-9963B03F4222" )]
    [Rock.SystemGuid.BlockTypeGuid( "8330F6E2-FAFC-4EA9-BC33-B3BA41D17C0A" )]
    public class ChatAdministratorReads : RockListBlockType<ChatAdministratorReads.ReadRow>
    {
        /// <inheritdoc/>
        protected override IQueryable<ReadRow> GetListQueryable( RockContext rockContext )
        {
            throw new NotImplementedException();
        }

        /// <inheritdoc/>
        protected override GridBuilder<ReadRow> GetGridBuilder()
        {
            throw new NotImplementedException();
        }

        /// <summary>
        /// One read as the grid shows it.
        /// </summary>
        public class ReadRow
        {
        }
    }
}
