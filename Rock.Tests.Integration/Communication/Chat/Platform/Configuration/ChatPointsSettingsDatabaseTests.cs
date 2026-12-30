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

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Communication.Chat.Platform.Configuration;
using Rock.Data;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Integration.Communication.Chat.Platform.Doors;
using Rock.Tests.Integration.TestFramework.Database;
using Rock.Web.Cache;

namespace Rock.Tests.Integration.Communication.Chat.Platform.Configuration
{
    /// <summary>
    /// Which of Rock's files and attributes an administrator may choose for points: a picture just
    /// uploaded for it, and a whole number attribute of every person that they may edit.
    /// </summary>
    [TestClass]
    public class ChatPointsSettingsDatabaseTests : DatabaseTestsBase
    {
        private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 96, 0, 0, 0, 96, 8, 6, 0, 0, 0 };

        [TestMethod]
        [DataRow( Rock.SystemGuid.BinaryFiletype.DEFAULT, "image/png", true, true, true, DisplayName = "a picture just uploaded" )]
        [DataRow( Rock.SystemGuid.BinaryFiletype.DEFAULT, "image/png", true, false, false, DisplayName = "something else called a PNG" )]
        [DataRow( Rock.SystemGuid.BinaryFiletype.DEFAULT, "text/html", true, true, false, DisplayName = "a PNG called something else" )]
        [DataRow( Rock.SystemGuid.BinaryFiletype.PERSON_IMAGE, "image/png", true, true, false, DisplayName = "a person's photo" )]
        [DataRow( Rock.SystemGuid.BinaryFiletype.DEFAULT, "image/png", false, true, false, DisplayName = "a file something else already keeps" )]
        public void TheIconIsOnlyAPictureUploadedForIt( string fileTypeGuid, string mimeType, bool isTemporary, bool isPng, bool isTaken )
        {
            WithFile( fileTypeGuid, mimeType, isTemporary, isPng ? Png : new byte[] { 1, 2, 3 }, guid =>
            {
                using ( var rockContext = new RockContext() )
                {
                    Assert.AreEqual( isTaken, ChatPointsIcon.WhyNot( guid, rockContext ) == null );
                    Assert.IsNotNull( ChatPointsIcon.WhyNot( Guid.NewGuid(), rockContext ), "a file that is not there" );
                }
            } );
        }

        [TestMethod]
        public void Keep_TakesTheIconFromTheCleanupAndGivesItBackOnceReplaced()
        {
            WithFile( Rock.SystemGuid.BinaryFiletype.DEFAULT, "image/png", true, Png, first =>
                WithFile( Rock.SystemGuid.BinaryFiletype.DEFAULT, "image/png", true, Png, second =>
                {
                    AssertKept( null, first, first, true );
                    AssertKept( first, second, first, false );
                    AssertKept( first, second, second, true );
                    AssertKept( second, null, second, false );
                } ) );

            void AssertKept( Guid? before, Guid? after, Guid file, bool isKept )
            {
                using ( var rockContext = new RockContext() )
                {
                    ChatPointsIcon.Keep( before, after, rockContext );
                }

                using ( var rockContext = new RockContext() )
                {
                    Assert.AreEqual( !isKept, new BinaryFileService( rockContext ).Get( file ).IsTemporary );
                }
            }
        }

        [TestMethod]
        public void TotalsMayOnlyGoToAnAttributeTheAdministratorMayEdit()
        {
            using ( var scene = new ChatDoorScene() )
            {
                var plainId = scene.AddChatPerson( "Plain" );
                var administratorId = scene.AddChatPerson( "Administrator" );
                scene.Fixture.AddMember( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid(), administratorId );

                var kudos = AddAttribute( "Kudos", Rock.SystemGuid.FieldType.INTEGER );
                var words = AddAttribute( "Words", Rock.SystemGuid.FieldType.TEXT );

                try
                {
                    using ( var rockContext = new RockContext() )
                    {
                        var plain = new PersonService( rockContext ).Get( plainId );
                        var administrator = new PersonService( rockContext ).Get( administratorId );

                        Assert.IsNull( ChatPointsAttribute.WhyNot( kudos, administrator ) );
                        Assert.IsNotNull( ChatPointsAttribute.WhyNot( kudos, plain ), "one they may not edit" );
                        Assert.IsNotNull( ChatPointsAttribute.WhyNot( words, administrator ), "one that holds no number" );
                        Assert.IsNotNull( ChatPointsAttribute.WhyNot( Guid.NewGuid(), administrator ), "one that is not there" );

                        var offered = ChatPointsAttribute.List( null, administrator );
                        Assert.AreEqual( "Chat Points", offered.First().Text );
                        CollectionAssert.Contains( offered.Select( o => o.Value ).ToList(), kudos.ToString() );
                        CollectionAssert.DoesNotContain( offered.Select( o => o.Value ).ToList(), words.ToString() );
                        CollectionAssert.DoesNotContain( ChatPointsAttribute.List( null, plain ).Select( o => o.Value ).ToList(), kudos.ToString() );

                        // What is stored shows whoever has the settings open, and even once it is gone.
                        CollectionAssert.Contains( ChatPointsAttribute.List( kudos, plain ).Select( o => o.Text ).ToList(), "Kudos" );
                        Assert.AreEqual( "A deleted attribute", ChatPointsAttribute.List( Guid.NewGuid(), administrator ).Last().Text );
                    }
                }
                finally
                {
                    using ( var rockContext = new RockContext() )
                    {
                        var service = new AttributeService( rockContext );
                        service.DeleteRange( service.Queryable().Where( a => a.Guid == kudos || a.Guid == words ).ToList() );
                        rockContext.SaveChanges();
                    }
                }
            }
        }

        /// <summary>
        /// Adds a Person attribute that only Rock administrators may edit.
        /// </summary>
        private static Guid AddAttribute( string name, string fieldTypeGuid )
        {
            var attribute = new Rock.Model.Attribute
            {
                Guid = Guid.NewGuid(),
                Name = name,
                Key = name + Guid.NewGuid().ToString( "N" ),
                EntityTypeId = EntityTypeCache.GetId<Person>(),
                FieldTypeId = FieldTypeCache.GetId( fieldTypeGuid.AsGuid() ).Value,
                IsActive = true
            };

            using ( var rockContext = new RockContext() )
            {
                new AttributeService( rockContext ).Add( attribute );
                rockContext.SaveChanges();

                Authorization.AllowSecurityRole( attribute, Authorization.EDIT, new GroupService( rockContext ).Get( Rock.SystemGuid.Group.GROUP_ADMINISTRATORS.AsGuid() ), rockContext );

                var rule = new Auth
                {
                    EntityTypeId = EntityTypeCache.GetId<Rock.Model.Attribute>().Value,
                    EntityId = attribute.Id,
                    Order = 100,
                    Action = Authorization.EDIT,
                    AllowOrDeny = "D",
                    SpecialRole = SpecialRole.AllUsers
                };
                new AuthService( rockContext ).Add( rule );
                rockContext.SaveChanges();
                Authorization.RefreshAction( rule.EntityTypeId, attribute.Id, rule.Action, rockContext );
            }

            return attribute.Guid;
        }

        /// <summary>
        /// Runs a step while Rock holds a file, which is gone afterwards.
        /// </summary>
        private static void WithFile( string fileTypeGuid, string mimeType, bool isTemporary, byte[] content, Action<Guid> step )
        {
            var guid = Guid.NewGuid();
            using ( var rockContext = new RockContext() )
            {
                new BinaryFileService( rockContext ).Add( new BinaryFile
                {
                    Guid = guid,
                    IsTemporary = isTemporary,
                    BinaryFileTypeId = new BinaryFileTypeService( rockContext ).Get( fileTypeGuid.AsGuid() ).Id,
                    FileName = "point.png",
                    MimeType = mimeType,
                    FileSize = content.Length,
                    DatabaseData = new BinaryFileData { Content = content }
                } );
                rockContext.SaveChanges();
            }

            try
            {
                step( guid );
            }
            finally
            {
                using ( var rockContext = new RockContext() )
                {
                    var service = new BinaryFileService( rockContext );
                    service.Delete( service.Get( guid ) );
                    rockContext.SaveChanges();
                }
            }
        }
    }
}
