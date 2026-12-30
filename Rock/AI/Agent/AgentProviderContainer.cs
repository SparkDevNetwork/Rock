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
using System.ComponentModel.Composition;
using System.Linq;

using Microsoft.Extensions.DependencyInjection;

using Rock.Attribute;
using Rock.Configuration;
using Rock.Configuration.ConnectedServices;
using Rock.Extension;

namespace Rock.AI.Agent
{
    /// <summary>
    /// The container for chat agent components.
    /// </summary>
    internal class AgentProviderContainer : Container<AgentProviderComponent, IComponentData>
    {
        /// <summary>
        /// Singleton instance
        /// </summary>
        private static readonly Lazy<AgentProviderContainer> instance =
            new Lazy<AgentProviderContainer>( () => new AgentProviderContainer() );

        /// <summary>
        /// Gets the instance handling all requests for components.
        /// </summary>
        public static AgentProviderContainer Instance => instance.Value;

        /// <summary>
        /// Gets the component with the matching Entity Type Name.
        /// </summary>
        /// <param name="entityType">Type of the entity.</param>
        /// <returns></returns>
        public static AgentProviderComponent GetComponent( string entityType )
        {
            return Instance.GetComponentByEntity( entityType );
        }

        /// <summary>
        /// Gets the name.
        /// </summary>
        /// <param name="entityType">Type of the entity.</param>
        /// <returns></returns>
        public static string GetComponentName( string entityType )
        {
            return Instance.GetComponentNameByEntity( entityType );
        }

        /// <summary>
        /// Returns the active component that will be used by the system.
        /// </summary>
        /// <returns>The instance of <see cref="AgentProviderComponent"/> that should be used by the system or <c>null</c> if no provider is configured.</returns>
        public static AgentProviderComponent GetActiveComponent()
        {
            return instance.Value.Components.Select( c => c.Value.Value ).Where( c => c.IsActive ).FirstOrDefault();
        }

        /// <summary>
        /// Determines if a chat agent could answer: a provider is active and
        /// the Rock IQ service it uses is enabled.
        /// </summary>
        /// <returns><c>true</c> if an agent could answer; otherwise <c>false</c>.</returns>
        /// <remarks>
        ///     <para>
        ///         <strong>This is an internal API</strong> that supports the Rock
        ///         infrastructure and not subject to the same compatibility standards
        ///         as public APIs. It may be changed or removed without notice in any
        ///         release and should therefore not be directly used in any plug-ins.
        ///     </para>
        /// </remarks>
        [RockInternal( "21.0" )]
        public static bool IsReady()
        {
            return GetActiveComponent() != null
                && RockApp.Current.GetRequiredService<ConnectedServicesProvider>().IsRockIntelligenceEnabled();
        }

        /// <inheritdoc/>
        [ImportMany( typeof( AgentProviderComponent ) )]
        protected override IEnumerable<Lazy<AgentProviderComponent, IComponentData>> MEFComponents { get; set; }
    }
}
