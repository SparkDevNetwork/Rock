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

using Rock.Attribute;
using Rock.Constants;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.ViewModels.Blocks.Reporting.InteractionComponentDetail;
using Rock.Web;
using Rock.Web.Cache;

namespace Rock.Blocks.Reporting
{
    /// <summary>
    /// Presents the details of a interaction using Lava
    /// </summary>
    [DisplayName( "Interaction Component Detail" )]
    [Category( "Reporting" )]
    [Description( "Presents the details of a interaction channel using Lava" )]
    [IconCssClass( "ti ti-question-mark" )]
    [SupportedSiteTypes( Model.SiteType.Web )]

    #region Block Attributes

    [CodeEditorField( "Default Template",
        Description = "The Lava template to use as default.",
        EditorMode = Rock.Web.UI.Controls.CodeEditorMode.Lava,
        EditorHeight = 400,
        IsRequired = false,
        Order = 0,
        DefaultValue = DEFAULT_LAVA_TEMPLATE,
        Key = AttributeKey.DefaultTemplate )]

    #endregion Block Attribute

    [Rock.SystemGuid.EntityTypeGuid( "29e5a6bf-fe7f-406e-afc1-64eab506ddb0" )]
    // was [Rock.SystemGuid.BlockTypeGuid( "bc2034d1-416b-4fb4-9fff-e202fa666203" )]
    [Rock.SystemGuid.BlockTypeGuid( "926261B2-CF4C-4B1F-A384-CD83696CFBC2" )]
    public class InteractionComponentDetail : RockBlockType, IBreadCrumbBlock
    {
        #region Keys

        private static class AttributeKey
        {
            public const string DefaultTemplate = "DefaultTemplate";
        }

        private static class NavigationUrlKey
        {
            public const string ParentPage = "ParentPage";
        }

        private static class PageParameterKey
        {
            public const string ComponentId = "ComponentId";
            public const string InteractionChannelId = "ChannelId";
        }

        private static class MergeFieldKeys
        {
            public const string Person = "Person";
            public const string InteractionChannel = "InteractionChannel";
            public const string InteractionComponent = "InteractionComponent";
            public const string InteractionComponentEntity = "InteractionComponentEntity";
            public const string InteractionComponentEntityName = "InteractionComponentEntityName";
        }

        #endregion

        #region Attribute Field Constants

        protected const string DEFAULT_LAVA_TEMPLATE = @"<div class='row'>
        <div class='col-md-6'>
            <dl><dt>Name</dt><dd>{{ InteractionComponent.Name }}<dd/></dl>
        </div>
        {% if InteractionComponentEntity != '' %}
            <div class='col-md-6'>
                <dl>
                    <dt>Entity Name</dt><dd>{{ InteractionComponentEntity }}<dd/>
                </dl>
            </div>
        {% endif %}
    </div>";

        #endregion Attribute Field Constants

        #region Methods

        /// <inheritdoc/>
        public override object GetObsidianBlockInitialization()
        {
            var box = GetInitializationBox();
            return box;
        }

        /// <inheritdoc/>
        protected override string GetInitialHtmlContent()
        {
            var box = GetInitializationBox();
            return box.Content;
        }

        /// <summary>
        /// Gets the initialization box.
        /// </summary>
        private InteractionComponentDetailInitializationBox GetInitializationBox()
        {
            var interactionComponent = new InteractionComponentService( RockContext ).Get(
                PageParameter( PageParameterKey.ComponentId ),
                !PageCache.Layout.Site.DisablePredictableIds
            );

            var box = new InteractionComponentDetailInitializationBox();

            if ( interactionComponent != null && !interactionComponent.IsAuthorized( Authorization.VIEW, GetCurrentPerson() ) )
            {
                box.ErrorMessage = EditModeMessage.NotAuthorizedToView( InteractionComponent.FriendlyTypeName );
                return box;
            }

            if ( interactionComponent != null )
            {
                IEntity interactionEntity = null;
                if ( interactionComponent.EntityId.HasValue && interactionComponent.InteractionChannel.ComponentEntityTypeId.HasValue )
                {
                    interactionEntity = GetComponentEntity( RockContext, interactionComponent );

                    if ( interactionEntity is ISecured securedEntity && !securedEntity.IsAuthorized( Authorization.VIEW, GetCurrentPerson() ) )
                    {
                        interactionEntity = null;
                    }
                }

                var mergeFields = RequestContext.GetCommonMergeFields( GetCurrentPerson() );
                mergeFields.TryAdd( MergeFieldKeys.Person, GetCurrentPerson() );
                mergeFields.Add( MergeFieldKeys.InteractionChannel, interactionComponent.InteractionChannel );
                mergeFields.Add( MergeFieldKeys.InteractionComponent, interactionComponent );
                mergeFields.Add( MergeFieldKeys.InteractionComponentEntity, interactionEntity );

                if ( interactionEntity != null )
                {
                    mergeFields.Add( MergeFieldKeys.InteractionComponentEntityName, interactionEntity.ToString() );
                }
                else
                {
                    mergeFields.Add( MergeFieldKeys.InteractionComponentEntityName, string.Empty );
                }

                box.ComponentName = interactionComponent.Name;

                /*
                    10/19/2026 - MSE

                    Interaction data, summaries, person names, device text and component names
                    can be set by anonymous visitors, signed-in people and mobile or TV apps.
                    Render the channel template and the Default Template with {{ }} output values
                    HTML encoded, while keeping the template's own markup. This also covers
                    saved and custom templates without changing any saved setting.

                    Reason: Prevent stored interaction values from rendering as HTML in the component detail.
                */
                box.Content = interactionComponent.InteractionChannel.ComponentDetailTemplate.IsNotNullOrWhiteSpace() ?
                    interactionComponent.InteractionChannel.ComponentDetailTemplate.ResolveMergeFields( mergeFields, encodeStrings: true ) :
                    GetAttributeValue( AttributeKey.DefaultTemplate ).ResolveMergeFields( mergeFields, encodeStrings: true );
            }
            else
            {
                box.ErrorMessage = "<strong>Missing Component Information</strong> <span> <p> Make sure you have navigated to this page correctly. </p> </span>";
            }

            return box;
        }

        /// <summary>
        /// Gets the Component Entity
        /// </summary>
        /// <param name="rockContext">The db context.</param>
        /// <param name="interactionComponent">The interaction component.</param>
        private IEntity GetComponentEntity( RockContext rockContext, InteractionComponent interactionComponent )
        {
            IEntity componentEntity = null;
            var componentEntityType = EntityTypeCache.Get( interactionComponent.InteractionChannel.ComponentEntityTypeId.Value ).GetEntityType();
            IService serviceInstance = Reflection.GetServiceForEntityType( componentEntityType, rockContext );
            if ( serviceInstance != null )
            {
                System.Reflection.MethodInfo getMethod = serviceInstance.GetType().GetMethod( "Get", new Type[] { typeof( int ) } );
                componentEntity = getMethod.Invoke( serviceInstance, new object[] { interactionComponent.EntityId.Value } ) as Rock.Data.IEntity;
            }

            return componentEntity;
        }

        /// <inheritdoc/>
        public BreadCrumbResult GetBreadCrumbs( PageReference pageReference )
        {
            var key = pageReference.GetPageParameter( PageParameterKey.ComponentId );
            var pageParameters = new Dictionary<string, string>();
            var additionalParameters = new Dictionary<string, string>();

            var data = new InteractionComponentService( RockContext )
                .GetSelect( key, ic => new
                {
                    ic.Name,
                    ic.InteractionChannelId
                } );

            if ( data != null )
            {
                pageParameters.Add( PageParameterKey.ComponentId, key );
                additionalParameters.Add( PageParameterKey.InteractionChannelId, data.InteractionChannelId.ToString() );
            }

            var breadCrumbPageRef = new PageReference( pageReference.PageId, 0, pageParameters );
            /*
                10/19/2026 - MSE

                Breadcrumb names are written into the page as HTML without encoding, and a
                component name can come from outside Rock (for example a mobile or TV
                application creating a component), so the name is HTML encoded here.

                Reason: Prevent script injection through an interaction component name.
            */
            var breadCrumb = new BreadCrumbLink( data?.Name?.EncodeHtml() ?? "Interaction Component", breadCrumbPageRef );

            return new BreadCrumbResult
            {
                BreadCrumbs = new List<IBreadCrumb> { breadCrumb },
                AdditionalParameters = additionalParameters
            };
        }

        #endregion Methods
    }
}