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
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

using Rock.Communication.Chat.Platform.Contract;
using Rock.Communication.Chat.Platform.Doors;

namespace Rock.Tests.Communication.Chat.Platform
{
    /// <summary>
    /// Tests the wire contract that ships with Rock as an embedded resource.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The chat platform receives each synced row as a positional JSON array rather than as named
    /// fields, so the column order in this file is a wire that both sides have to agree about. Two
    /// columns of the same width swapped on one side shift every value one place and no row-width
    /// check can see it. The contract exists to make that disagreement loud, and the hash over its
    /// column lists is what the submission carries so the platform can refuse a payload built from
    /// a different one.
    /// </para>
    /// <para>
    /// Every hash in this file is recomputed here from the recipe the artifact itself states, never
    /// by calling the code under test to check itself. That is deliberate: the recipe is prose in a
    /// generated file and this is the only place a second implementation of it is written down, so
    /// a loader that reads the recipe wrongly has to disagree with something rather than agree with
    /// itself.
    /// </para>
    /// </remarks>
    [TestClass]
    public class ChatWireContractTests
    {
        #region Fields

        /// <summary>
        /// The four synced tables, in the order the platform applies them: an alias row has to
        /// exist before a membership can reference it. The order is part of the hash, so it is part
        /// of the wire.
        /// </summary>
        private static readonly string[] _expectedTables = new[]
        {
            "chat_aliases",
            "chat_channels",
            "chat_channel_members",
            "chat_badges"
        };

        #endregion

        #region Methods

        /// <summary>
        /// Reads the contract from the assembly's manifest rather than from a file beside the
        /// tests, which is what proves the artifact is actually packaged into Rock.
        /// </summary>
        /// <returns>The parsed contract.</returns>
        private static JObject ReadEmbeddedContract()
        {
            var assembly = typeof( ChatWireContract ).Assembly;
            var resourceName = assembly.GetManifestResourceNames()
                .FirstOrDefault( n => n.EndsWith( "chat-wire-contract.json", StringComparison.Ordinal ) );

            Assert.IsNotNull( resourceName, "the wire contract is not embedded in the assembly that carries the chat platform code" );

            using ( var stream = assembly.GetManifestResourceStream( resourceName ) )
            {
                Assert.IsNotNull( stream, "the wire contract resource exists in the manifest but could not be opened" );

                using ( var reader = new StreamReader( stream, Encoding.UTF8 ) )
                {
                    return JObject.Parse( reader.ReadToEnd() );
                }
            }
        }

        /// <summary>
        /// Builds the hash the way the artifact says it is built: one line per table in the order
        /// the tables are listed, the table name, a colon, the wire column names joined by commas,
        /// each line closed by a line feed, hashed as UTF-8 and rendered lowercase hex.
        /// </summary>
        /// <param name="tables">The table name and its ordered column names, in order.</param>
        /// <returns>The hash, lowercase hex.</returns>
        private static string HashFromRecipe( IEnumerable<KeyValuePair<string, IEnumerable<string>>> tables )
        {
            var builder = new StringBuilder();

            foreach ( var table in tables )
            {
                builder.Append( table.Key );
                builder.Append( ':' );
                builder.Append( string.Join( ",", table.Value ) );
                builder.Append( '\n' );
            }

            using ( var sha = SHA256.Create() )
            {
                var digest = sha.ComputeHash( Encoding.UTF8.GetBytes( builder.ToString() ) );

                return BitConverter.ToString( digest ).Replace( "-", string.Empty ).ToLowerInvariant();
            }
        }

        /// <summary>
        /// Reads the table name and ordered column names out of the parsed contract.
        /// </summary>
        /// <param name="contract">The parsed contract.</param>
        /// <returns>One entry per table, in the order the contract lists them.</returns>
        private static List<KeyValuePair<string, IEnumerable<string>>> TablesOf( JObject contract )
        {
            return contract["tables"]
                .Select( t => new KeyValuePair<string, IEnumerable<string>>(
                    t["name"].Value<string>(),
                    t["columns"].Select( c => c.Value<string>() ).ToList() ) )
                .ToList();
        }

        [TestMethod]
        public void EmbeddedContract_OnTheRockAssembly_NamesTheFourWireTablesInOrder()
        {
            var contract = ReadEmbeddedContract();
            var tables = TablesOf( contract );

            CollectionAssert.AreEqual( _expectedTables, tables.Select( t => t.Key ).ToArray(), "the wire tables are not the four the platform applies, or not in the order it applies them" );

            foreach ( var table in tables )
            {
                Assert.IsTrue( table.Value.Any(), string.Format( "{0} carries no wire columns", table.Key ) );
            }
        }

        [TestMethod]
        public void WireHash_RecomputedFromTheEmbeddedLists_EqualsThePublishedHash()
        {
            var contract = ReadEmbeddedContract();

            var recomputed = HashFromRecipe( TablesOf( contract ) );

            Assert.AreEqual( contract["wire_hash"].Value<string>(), recomputed, "the published hash is not the hash of the column lists it is published beside" );
        }

        [TestMethod]
        public void WireHash_ComputedByTheContractType_EqualsTheIndependentRecomputation()
        {
            var contract = ReadEmbeddedContract();

            var recomputed = HashFromRecipe( TablesOf( contract ) );

            Assert.AreEqual( recomputed, ChatWireContract.ComputedHash, "the hash this assembly computes is not the hash the artifact's own recipe produces" );
            Assert.AreEqual( contract["wire_hash"].Value<string>(), ChatWireContract.PublishedHash, "the published hash this assembly reports is not the one in the artifact" );
        }

        [TestMethod]
        public void WireHash_WithTwoColumnsSwapped_DiffersFromThePublishedHash()
        {
            var contract = ReadEmbeddedContract();
            var tables = TablesOf( contract );

            var first = tables[0];
            var columns = first.Value.ToList();

            Assert.IsGreaterThanOrEqualTo( 2, columns.Count, "the first table needs two columns for this mutation to mean anything" );

            var swapped = columns.ToList();
            swapped[0] = columns[1];
            swapped[1] = columns[0];

            tables[0] = new KeyValuePair<string, IEnumerable<string>>( first.Key, swapped );

            Assert.AreNotEqual( contract["wire_hash"].Value<string>(), HashFromRecipe( tables ), "swapping two columns of the same table leaves the hash alone, so the hash cannot see a reordered wire" );
        }

        [TestMethod]
        public void WireHash_WithTwoTablesSwapped_DiffersFromThePublishedHash()
        {
            var contract = ReadEmbeddedContract();
            var tables = TablesOf( contract );

            var reordered = tables.ToList();
            reordered[0] = tables[1];
            reordered[1] = tables[0];

            Assert.AreNotEqual( contract["wire_hash"].Value<string>(), HashFromRecipe( reordered ), "swapping two tables leaves the hash alone, so the order the drain applies them in is not covered" );
        }

        [TestMethod]
        public void ErrorCodes_EveryPublishedCode_MatchesThePublishedPattern()
        {
            var contract = ReadEmbeddedContract();
            var pattern = new Regex( contract["error_codes"]["pattern"].Value<string>() );
            var codes = contract["error_codes"]["codes"].Select( c => c.Value<string>() ).ToList();

            Assert.IsTrue( codes.Any(), "the contract carries no error codes, so nothing on this side can branch on one" );

            foreach ( var code in codes )
            {
                Assert.IsTrue( pattern.IsMatch( code ), string.Format( "the published code {0} does not match the pattern published beside it", code ) );
            }

            Assert.IsFalse( pattern.IsMatch( "Rpc.UnknownErrorCode" ), "the pattern accepts an uppercase code, so it constrains nothing" );
            Assert.IsFalse( pattern.IsMatch( "nope.unknown_error_code" ), "the pattern accepts a family that is not one of the published families" );
        }


        /// <summary>
        /// The body is one object keyed by four section names, and the contract has to say so as
        /// data rather than in prose.
        /// </summary>
        /// <remarks>
        /// The rows of two of these tables are the same width, so two sections transposed inside an
        /// array pass a row-width check and are caught only if their declared counts happen to
        /// differ. Naming the sections is what makes the shape unambiguous, and naming them here is
        /// what lets a producer be built from the artifact instead of from a sentence about it.
        /// </remarks>
        [TestMethod]
        public void EmbeddedContract_NamesTheFourPayloadSections()
        {
            var contract = ReadEmbeddedContract();

            Assert.IsNotNull( contract["payload"], "the contract does not describe the payload, so nothing here can be built from it" );

            var sections = contract["payload"]["sections"];

            Assert.IsNotNull( sections, "the contract does not name the payload sections as data" );

            CollectionAssert.AreEquivalent(
                new[] { "aliases", "channels", "members", "badges" },
                sections.Select( s => s.Value<string>() ).ToArray(),
                "the payload sections the contract names are not the four the platform reads" );
        }

        /// <summary>
        /// Every header the platform requires is described, including the identity marks, which are
        /// how a restored database is told apart from a live one.
        /// </summary>
        [TestMethod]
        public void EmbeddedContract_DescribesEveryRequiredSubmitHeader()
        {
            var contract = ReadEmbeddedContract();
            var names = contract["submit_headers"].Select( h => h["name"].Value<string>() ).ToList();

            foreach ( var required in new[]
            {
                "x-sync-submission-id",
                "x-sync-read-at",
                "x-sync-counts",
                "x-sync-marks",
                "x-sync-rock-version",
                "x-sync-contract"
            } )
            {
                Assert.IsTrue( names.Contains( required ), string.Format( "the contract does not describe the {0} header, which every submission has to carry", required ) );
            }
        }

        /// <summary>
        /// The two dictionary headers carry their key sets as data, because a key set is the one
        /// part of a submission a producer cannot derive from the rest of the contract.
        /// </summary>
        /// <remarks>
        /// The counts keys are the short payload section names and deliberately not the four table
        /// names. A producer built from the table list is refused at ingest on every cycle, with
        /// nothing in this repository saying why, so the assertion below is written as the
        /// difference rather than as a list: it fails against an artifact that says table names,
        /// which is what the copy that shipped here before said.
        /// </remarks>
        [TestMethod]
        public void EmbeddedContract_CarriesTheKeySetsOfTheTwoDictionaryHeadersAsData()
        {
            var contract = ReadEmbeddedContract();

            var counts = contract["submit_headers"].FirstOrDefault( h => h["name"].Value<string>() == "x-sync-counts" );
            var marks = contract["submit_headers"].FirstOrDefault( h => h["name"].Value<string>() == "x-sync-marks" );

            Assert.IsNotNull( counts, "the contract describes no x-sync-counts header at all" );
            Assert.IsNotNull( marks, "the contract describes no x-sync-marks header at all" );

            Assert.IsNotNull( counts["keys"], "the counts header does not carry its key set as data, so a producer can only be built from prose about it" );
            Assert.IsNotNull( marks["keys"], "the marks header does not carry its key set as data" );

            var countsKeys = counts["keys"].Select( k => k.Value<string>() ).ToArray();
            var marksKeys = marks["keys"].Select( k => k.Value<string>() ).ToArray();

            CollectionAssert.AreEquivalent(
                contract["payload"]["sections"].Select( s => s.Value<string>() ).ToArray(),
                countsKeys,
                "the counts keys are not the payload section names" );

            CollectionAssert.AreEquivalent(
                new[] { "person", "person_alias", "group", "group_member" },
                marksKeys,
                "the marks keys are not the four Rock tables the platform compares" );

            CollectionAssert.AreNotEquivalent(
                _expectedTables,
                countsKeys,
                "the counts keys are the four table names, which is the header the platform refuses on every cycle" );
        }

        /// <summary>
        /// The copy shipping here is the copy the platform generated, whole. The hash covers the
        /// column lists alone by design, so everything else in the file can drift without moving
        /// it, and this is what notices.
        /// </summary>
        /// <remarks>
        /// Compared as a set rather than as a count, because a count agrees by accident as soon as
        /// one code is added on one side and one removed on the other.
        /// </remarks>
        [TestMethod]
        public void EmbeddedContract_CarriesEverySyncErrorCodeTheIngestFunctionCanReturn()
        {
            var contract = ReadEmbeddedContract();
            var codes = contract["error_codes"]["codes"].Select( c => c.Value<string>() ).ToList();

            foreach ( var code in new[]
            {
                "sync.bad_counts",
                "sync.bad_header",
                "sync.bad_marks",
                "sync.bad_submission_id",
                "sync.busy",
                "sync.contract_mismatch",
                "sync.duplicate_submission",
                "sync.future_read",
                "sync.kill_switch",
                "sync.marks_regressed",
                "sync.stale_read",
                "sync.superseded",
                "sync.unknown_submission"
            } )
            {
                Assert.IsTrue( codes.Contains( code ), string.Format( "the contract does not carry {0}, so nothing here can branch on a refusal that names it", code ) );
            }
        }

        /// <summary>
        /// The ingest no longer refuses a submission for its size, so the copy here no longer
        /// carries the code that refusal named.
        /// </summary>
        [TestMethod]
        public void EmbeddedContract_NoLongerCarriesTheSizeRefusal()
        {
            var contract = ReadEmbeddedContract();
            var codes = contract["error_codes"]["codes"].Select( c => c.Value<string>() ).ToList();

            Assert.IsFalse( codes.Contains( "sync.payload_too_large" ), "the contract still carries a size refusal the ingest can no longer return" );
        }

        /// <summary>
        /// The doors refuse a conversation larger, and a name longer, than the platform's own
        /// limits, read from the contract the platform generates, so the two never hold two values.
        /// </summary>
        [TestMethod]
        public void Limits_TheDoorsGroupSizeAndNameLength_AreTheContractsLimits()
        {
            var limits = ReadEmbeddedContract()["limits"];

            Assert.IsNotNull( limits, "the contract carries no limits, so the doors can only hold their own" );
            Assert.AreEqual( limits["dm_max_others"].Value<int>(), ChatDoorHelper.MaxOthers, "the most people a conversation takes besides its starter" );
            Assert.AreEqual( limits["dm_name_max_length"].Value<int>(), ChatDoorHelper.MaxNameLength, "the longest name a conversation carries" );
        }

        /// <summary>
        /// A limit the contract does not carry is a build that ships without its contract's
        /// limits, so it fails loudly rather than falling back to a value of Rock's own.
        /// </summary>
        [TestMethod]
        public void Limit_ThatTheContractDoesNotCarry_Throws()
        {
            Assert.ThrowsExactly<InvalidOperationException>( () => ChatWireContract.Limit( "no_such_limit" ) );
        }

        /// <summary>
        /// Every kind of line the doors post is one the platform's system kind lists, and the doors
        /// can say every kind it lists, so a line's icon never falls back for a kind Rock forgot.
        /// </summary>
        [TestMethod]
        public void SystemKinds_TheDoorsPost_AreTheContractsSystemKinds()
        {
            var listed = ReadEmbeddedContract()["enum_types"]
                .Children<JObject>()
                .FirstOrDefault( e => e["name"].Value<string>() == "chat_system_kind" );

            Assert.IsNotNull( listed, "the contract lists no chat_system_kind type" );

            var rockKinds = Enum.GetValues( typeof( ChatDoorHelper.SystemKind ) )
                .Cast<ChatDoorHelper.SystemKind>()
                .Select( ChatDoorHelper.ToWire )
                .ToArray();

            CollectionAssert.AreEquivalent( listed["values"].Select( v => v.Value<string>() ).ToArray(), rockKinds );
        }

        /// <summary>
        /// The copy here is the platform's as of GIFs: the three refusals a GIF search or send can
        /// answer, and the word a message of a GIF alone reads as, with the claims left as they were.
        /// </summary>
        [TestMethod]
        public void EmbeddedContract_CarriesTheGifCodesAndPreview()
        {
            var contract = ReadEmbeddedContract();
            var codes = contract["error_codes"]["codes"].Select( c => c.Value<string>() ).ToList();

            CollectionAssert.IsSubsetOf( new[] { "rpc.gifs_off", "rpc.bad_gif", "rpc.gif_search_busy" }, codes );
            Assert.AreEqual( "GIF", contract["attachment_previews"]?["gif"]?.Value<string>() );
            Assert.IsNull( contract["jwt_claims"]["gifs"], "no reader function reads the GIF claim, so the contract does not list it" );
        }

        /// <summary>
        /// Every door code Rock raises is a code the contract lists, so a client that branches on
        /// the final refusals sees every refusal Rock's doors can answer. The codes are read from
        /// the chat code itself, so a door code added there and not listed here goes red.
        /// </summary>
        [TestMethod]
        public void ErrorCodes_EveryDoorCodeRockRaises_IsListed()
        {
            var listed = ReadEmbeddedContract()["error_codes"]["codes"].Select( c => c.Value<string>() ).ToList();
            var chatFolder = Path.Combine( RepositoryRoot(), "Rock", "Communication", "Chat" );
            var raised = Directory.GetFiles( chatFolder, "*.cs", SearchOption.AllDirectories )
                .SelectMany( file => Regex.Matches( File.ReadAllText( file ), "\"(door\\.[a-z][a-z0-9_]*)\"" ).Cast<Match>() )
                .Select( m => m.Groups[1].Value )
                .Distinct()
                .ToList();

            Assert.IsTrue( raised.Count >= 6, "the door's codes were not found in the chat code" );
            CollectionAssert.IsSubsetOf( raised, listed );
        }

        /// <summary>
        /// The final refusals the clients share: every code named is an error code the contract
        /// lists, a final code is never also passable, every authz code is decided one way, and the
        /// door codes and the two GIF refusals sit in the final list, a direct message closed by a
        /// block or by the other person being unavailable closes the room to posting, and the
        /// refusal for posting an announcement, which chat no longer has, is gone from every list.
        /// </summary>
        [TestMethod]
        public void FinalRefusals_AreListedCodes_AndEveryAuthzCodeIsDecidedOnce()
        {
            var contract = ReadEmbeddedContract();
            var listed = contract["error_codes"]["codes"].Select( c => c.Value<string>() ).ToList();
            var section = contract["final_refusals"];

            Assert.IsNotNull( section, "the contract carries no final refusals" );

            var final = section["codes"].Select( c => c.Value<string>() ).ToList();
            var passable = section["passable"].Select( c => c.Value<string>() ).ToList();
            var room = section["room_refusals"].Select( c => c.Value<string>() ).ToList();

            CollectionAssert.IsSubsetOf( final, listed );
            CollectionAssert.IsSubsetOf( passable, listed );
            CollectionAssert.IsSubsetOf( room, listed );
            CollectionAssert.IsSubsetOf( room, final );
            Assert.AreEqual( 0, final.Intersect( passable ).Count(), "a refusal is final or passable, never both" );

            foreach ( var code in listed.Where( c => c.StartsWith( "authz.", StringComparison.Ordinal ) ) )
            {
                Assert.AreEqual( 1, new[] { final.Contains( code ), passable.Contains( code ) }.Count( x => x ), $"{code} is not decided as final or passable exactly once" );
            }

            CollectionAssert.IsSubsetOf( new[] { "door.bad_request", "door.not_allowed", "door.not_found", "door.not_member", "door.self", "door.target_not_eligible", "rpc.bad_gif", "rpc.gifs_off" }, final );
            CollectionAssert.AreEqual( new[] { "authz.dm_blocked", "authz.dm_unavailable", "authz.leaders_only" }, room );
            CollectionAssert.DoesNotContain( listed, "authz.no_announcement_right" );
            CollectionAssert.DoesNotContain( final, "authz.no_announcement_right" );
        }

        /// <summary>
        /// The sentences a direct message or a group is refused in say conversation and never
        /// channel; the clients carry the same four as a constant and compare it to this copy.
        /// </summary>
        [TestMethod]
        public void ConversationTexts_TheFourRefusals_SayConversation()
        {
            var texts = (JObject) ReadEmbeddedContract()["conversation_texts"];

            Assert.IsNotNull( texts, "the contract carries no conversation texts" );
            CollectionAssert.AreEquivalent(
                new[] { "authz.no_mention_all_right", "authz.not_member", "authz.not_readable", "rt.read_revoked" },
                texts.Properties().Select( p => p.Name ).ToArray() );

            foreach ( var property in texts.Properties() )
            {
                StringAssert.Contains( property.Value.Value<string>(), "conversation" );
                Assert.IsFalse( property.Value.Value<string>().IndexOf( "channel", StringComparison.OrdinalIgnoreCase ) >= 0, property.Name );
            }
        }

        /// <summary>
        /// Finds the repository root from where the tests run.
        /// </summary>
        /// <returns>
        /// The folder that holds the Rock project.
        /// </returns>
        private static string RepositoryRoot()
        {
            var directory = new DirectoryInfo( AppDomain.CurrentDomain.BaseDirectory );
            while ( directory != null && !Directory.Exists( Path.Combine( directory.FullName, "Rock", "Communication", "Chat" ) ) )
            {
                directory = directory.Parent;
            }

            Assert.IsNotNull( directory, "the test runs outside the repository" );
            return directory.FullName;
        }
        #endregion
    }
}
