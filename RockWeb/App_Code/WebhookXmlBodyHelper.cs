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
using System.Collections.Generic;
using System.IO;
using System.Xml;
using System.Xml.Linq;

using Newtonsoft.Json;

/// <summary>
/// Reads XML request bodies sent to the webhook handlers. The body comes from
/// the caller, so DTDs are skipped, external resources are never resolved and
/// deeply nested or overly complex bodies are refused before any document is built.
/// </summary>
public static class WebhookXmlBodyHelper
{
    /*
        12/01/2026 - MSE

        Webhook bodies come from anyone who can reach the site, without signing in.
        Any DTD in them is skipped instead of processed and external resources are
        never resolved: processing an attacker's DTD lets a small body expand into a
        huge document (entities or attribute defaults) and tie up the server.
        Standard entities and character references still work. A body that uses a
        custom entity is refused like other unsafe bodies (the entity is undeclared
        once the DTD is ignored); DTD attribute defaults are not applied. RawBody
        still has the original text.

        The body is read once first to check element nesting. Converting a deeply
        nested document to JSON or walking it recurses once per level and can
        overflow the stack, which cannot be caught and stops the whole process.
        Bodies deeper than MaxElementDepth never produced a Body value on the JSON
        path (JSON.NET's own depth limit), so they are refused before the document
        is built.

        The same read also refuses two flat shapes whose cost grows with the square
        of the body size: long runs of adjacent text and CDATA sections (JSON.NET's
        XML conversion) and many namespace declarations (XmlDocument loading, JSON
        conversion and XDocument.ToString). A body of about 1 MB in either shape
        took several seconds of CPU per request. Real webhook bodies have a few of
        each, far below the limits.

        Reason: Prevent DTD expansion, deep nesting and parser CPU abuse in webhook request bodies.
    */

    /// <summary>
    /// The deepest element nesting a webhook XML body may have.
    /// </summary>
    private const int MaxElementDepth = 64;

    /// <summary>
    /// The most text, CDATA and whitespace sections a webhook XML body may have
    /// next to each other with no element, comment or processing instruction
    /// between them.
    /// </summary>
    private const int MaxAdjacentTextNodes = 256;

    /// <summary>
    /// The most namespace declarations a webhook XML body may have in scope at
    /// one element, and the most distinct prefix and namespace pairs it may
    /// declare in total.
    /// </summary>
    private const int MaxNamespaceDeclarations = 64;

    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    /// <summary>
    /// Parses an XML request body into the object the webhooks expose as Body
    /// (the XML converted to JSON and deserialized).
    /// </summary>
    /// <param name="rawBody">The raw request body.</param>
    /// <returns>The deserialized JSON object.</returns>
    /// <exception cref="XmlException">The body is not valid XML or is too complex.</exception>
    public static object ParseToJsonObject( string rawBody )
    {
        ThrowIfTooComplex( rawBody, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            CheckCharacters = false
        } );

        /*
            12/01/2026 - MSE

            The document is loaded with XmlTextReader, not XmlReader.Create as in the
            Lava Applications request parsing (hotfix-19.10). XmlReader.Create always
            normalizes line endings, so a pretty-printed body with CRLF line breaks
            would give text values with LF instead of CRLF. XmlDocument.LoadXml, which
            these webhooks used before, reads through XmlTextReader and keeps CRLF, so
            this keeps Body exactly as it was for every legitimate sender.

            Reason: Keep Body byte-identical to what LoadXml produced.
        */
        using ( var stringReader = new StringReader( rawBody ) )
        using ( var xmlReader = new XmlTextReader( stringReader ) { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null } )
        {
            var doc = new XmlDocument { XmlResolver = null };
            doc.Load( xmlReader );

            string jsonText = JsonConvert.SerializeXmlNode( doc );
            return JsonConvert.DeserializeObject( jsonText );
        }
    }

    /// <summary>
    /// Parses an XML request body into an <see cref="XDocument"/>, with the same
    /// whitespace handling as <see cref="XDocument.Parse(string)"/>.
    /// </summary>
    /// <param name="xml">The XML text.</param>
    /// <returns>The parsed document.</returns>
    /// <exception cref="XmlException">The text is not valid XML or is too complex.</exception>
    public static XDocument ParseXDocument( string xml )
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreWhitespace = true
        };

        ThrowIfTooComplex( xml, settings );

        using ( var stringReader = new StringReader( xml ) )
        using ( var xmlReader = XmlReader.Create( stringReader, settings ) )
        {
            return XDocument.Load( xmlReader );
        }
    }

    /// <summary>
    /// Reads the XML once and throws if any element is nested
    /// <see cref="MaxElementDepth"/> or more levels deep, if more than
    /// <see cref="MaxAdjacentTextNodes"/> text or CDATA sections follow each
    /// other, or if it declares more than <see cref="MaxNamespaceDeclarations"/>
    /// namespaces.
    /// </summary>
    /// <param name="xml">The XML text.</param>
    /// <param name="settings">The reader settings.</param>
    /// <exception cref="XmlException">The XML is not valid or is too complex.</exception>
    private static void ThrowIfTooComplex( string xml, XmlReaderSettings settings )
    {
        // Namespace declarations in scope at the most recent element of each depth.
        var namespacesInScope = new int[MaxElementDepth];
        var distinctNamespaces = new HashSet<string>();
        var adjacentTextNodes = 0;

        using ( var stringReader = new StringReader( xml ) )
        using ( var xmlReader = XmlReader.Create( stringReader, settings ) )
        {
            while ( xmlReader.Read() )
            {
                switch ( xmlReader.NodeType )
                {
                    case XmlNodeType.Text:
                    case XmlNodeType.CDATA:
                    case XmlNodeType.Whitespace:
                    case XmlNodeType.SignificantWhitespace:
                        adjacentTextNodes++;
                        if ( adjacentTextNodes > MaxAdjacentTextNodes )
                        {
                            throw new XmlException( "The XML body has too many adjacent text sections." );
                        }

                        continue;

                    case XmlNodeType.Element:
                        int depth = xmlReader.Depth;
                        if ( depth >= MaxElementDepth )
                        {
                            throw new XmlException( "The XML body is nested too deeply." );
                        }

                        int inScope = depth > 0 ? namespacesInScope[depth - 1] : 0;
                        while ( xmlReader.MoveToNextAttribute() )
                        {
                            if ( xmlReader.NamespaceURI == XmlnsNamespace )
                            {
                                inScope++;
                                string prefix = xmlReader.Prefix == "xmlns" ? xmlReader.LocalName : string.Empty;
                                distinctNamespaces.Add( prefix + " " + xmlReader.Value );
                            }
                        }

                        if ( inScope > MaxNamespaceDeclarations || distinctNamespaces.Count > MaxNamespaceDeclarations )
                        {
                            throw new XmlException( "The XML body declares too many namespaces." );
                        }

                        namespacesInScope[depth] = inScope;
                        break;
                }

                adjacentTextNodes = 0;
            }
        }
    }
}
