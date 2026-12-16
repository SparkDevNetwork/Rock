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
using System.Web;

using Rock.Configuration;
using Rock.Net;
using Rock.Web.Cache;

namespace Rock.Lava
{
    /// <summary>
    /// A file system used by the Lava Engine in a website environment to locate and load templates referenced by an include tag.
    /// </summary>
    public class WebsiteLavaFileSystem : ILavaFileSystem
    {
        /// <summary>
        /// Gets or sets the root directory of the file system.
        /// </summary>
        public string Root { get; set; }

        /// <summary>
        /// Check if the specified file exists in the file system.
        /// </summary>
        /// <param name="filePath"></param>
        /// <returns></returns>
        public bool FileExists( string filePath )
        {
            filePath = GetMatchingFileFromPath( filePath );

            return !string.IsNullOrEmpty( filePath );
        }

        /// <summary>
        /// Load the contents of a template file.
        /// </summary>
        /// <param name="context"></param>
        /// <param name="templatePath"></param>
        /// <returns></returns>
        /// <exception cref="LavaException">LavaFileSystem Template Not Found</exception>
        public string ReadTemplateFile( ILavaRenderContext context, string templatePath )
        {
            var filePath = GetMatchingFileFromPath( templatePath );
            if ( filePath != null )
            {
                return File.ReadAllText( filePath );
            }

            throw new LavaException( $"LavaFileSystem Template Not Found. The file \"{templatePath}\" does not exist." );
        }

        DateTimeOffset? ILavaFileSystem.FileLastModified( string filePath )
        {
            var resolvedPath = ResolveTemplatePath( filePath );

            if ( !IsAllowedIncludeFile( resolvedPath ) )
            {
                return null;
            }

            // Try to find exact file specified
            var file = new FileInfo( resolvedPath );
            if ( file.Exists )
            {
                return file.LastWriteTimeUtc;
            }
            else
            {
                return null;
            }
        }

        private string GetMatchingFileFromPath( string templateFilePath )
        {
            return FindAllowedIncludeFile( ResolveTemplatePath( templateFilePath ) );
        }

        /// <summary>
        /// Folders, relative to the site root, that an include may never read from.
        /// Same list as the File Editor block's restricted folders.
        /// </summary>
        private static readonly string[] RestrictedIncludeFolders = { "Bin", "App_Code", "App_Data", "App_Browsers", "App_GlobalResources", "App_LocalResources" };

        /// <summary>
        /// Folders, relative to the site root, that an include may read any file from.
        /// </summary>
        private static readonly string[] AnyFileIncludeFolders = { "Assets", "Themes", "Content" };

        /// <summary>
        /// Finds the file an include refers to, trying the exact file and then the
        /// .lava, .liquid and underscore-prefixed variants. Each candidate must be an
        /// allowed include file before it is looked for on disk.
        /// </summary>
        /// <param name="resolvedPath">The physical path the include name resolved to.</param>
        /// <returns>The full path of the first allowed file that exists, or <c>null</c>.</returns>
        internal static string FindAllowedIncludeFile( string resolvedPath )
        {
            try
            {
                if ( !IsLexicallyUnderWebRoot( resolvedPath ) )
                {
                    return null;
                }

                var file = new FileInfo( resolvedPath );
                var candidates = new List<string> { file.FullName };

                // If requested template file does not include an extension
                if ( string.IsNullOrWhiteSpace( file.Extension ) )
                {
                    // Try the .lava and .liquid extensions.
                    candidates.Add( file.FullName + ".lava" );
                    candidates.Add( file.FullName + ".liquid" );

                    // Then try prefixing the file name with an underscore.
                    if ( !file.Name.StartsWith( "_" ) )
                    {
                        candidates.Add( Path.Combine( file.DirectoryName, string.Format( "_{0}.lava", file.Name ) ) );
                        candidates.Add( Path.Combine( file.DirectoryName, string.Format( "_{0}.liquid", file.Name ) ) );
                    }
                }

                foreach ( var candidate in candidates )
                {
                    var fullPath = Path.GetFullPath( candidate );
                    if ( IsAllowedIncludeFile( fullPath ) && File.Exists( fullPath ) )
                    {
                        return fullPath;
                    }
                }
            }
            catch
            {
                // An invalid path is treated the same as a file that does not exist.
            }

            return null;
        }

        /*
            12/08/2026 - MSE

            An include can name any path, so the physical file is checked before
            it is looked for or read. Allowed: any file under Assets, Themes or
            Content; .lava files under Plugins; .lava and .liquid files anywhere
            else in the site except the ASP.NET system folders. Never a file
            outside the site and never a web.config file.

            Each probed variant is checked on its own, with the extension taken
            from the normalized path, so a trailing dot or a missing extension
            cannot get another file type read. A "~" in the site-relative path
            is refused because 8.3 short names (APP_DA~1) would not match the
            restricted folder names. Any error refuses the file.

            Before the path is normalized it must start with the site root as
            plain text and hold no "~". On .NET Framework, normalizing a path
            with a "~" expands short names on disk, which for a UNC path opens
            a network connection to the named server.

            Reason: Lava includes must not read files outside the template folders.
        */

        /// <summary>
        /// Determines whether the file at the specified physical path may be read by an include.
        /// </summary>
        /// <param name="path">The physical path of the file.</param>
        /// <returns><c>true</c> if the file may be read; otherwise <c>false</c>.</returns>
        internal static bool IsAllowedIncludeFile( string path )
        {
            try
            {
                if ( !IsLexicallyUnderWebRoot( path ) )
                {
                    return false;
                }

                var fullPath = Path.GetFullPath( path );
                var rootPath = Path.GetFullPath( RockApp.Current.HostingSettings.WebRootPath ).TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar );

                // Never outside the site and never the site root itself.
                if ( !fullPath.StartsWith( rootPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase ) )
                {
                    return false;
                }

                var relativePath = fullPath.Substring( rootPath.Length + 1 );

                // Short (8.3) names such as APP_DA~1 contain "~" and would not match the restricted folder names.
                if ( relativePath.Contains( "~" ) )
                {
                    return false;
                }

                var fullPathLower = fullPath.ToLowerInvariant();
                if ( fullPathLower.Contains( "web.config" ) || fullPathLower.Contains( "web~1.con" ) || fullPathLower.Contains( "web.connectionstrings.config" ) || fullPathLower.Contains( "webcon~1.con" ) )
                {
                    return false;
                }

                var extension = Path.GetExtension( fullPath );
                var isLava = string.Equals( extension, ".lava", StringComparison.OrdinalIgnoreCase );
                var isLiquid = string.Equals( extension, ".liquid", StringComparison.OrdinalIgnoreCase );

                // The folder rules only apply to a file inside a folder; a file in the site root is "elsewhere".
                var separatorIndex = relativePath.IndexOf( Path.DirectorySeparatorChar );
                if ( separatorIndex > 0 )
                {
                    var firstFolder = relativePath.Substring( 0, separatorIndex );

                    if ( Array.Exists( RestrictedIncludeFolders, f => string.Equals( f, firstFolder, StringComparison.OrdinalIgnoreCase ) ) )
                    {
                        return false;
                    }

                    if ( Array.Exists( AnyFileIncludeFolders, f => string.Equals( f, firstFolder, StringComparison.OrdinalIgnoreCase ) ) )
                    {
                        return true;
                    }

                    if ( string.Equals( firstFolder, "Plugins", StringComparison.OrdinalIgnoreCase ) )
                    {
                        return isLava;
                    }
                }

                return isLava || isLiquid;
            }
            catch
            {
                // Fail closed: a path that cannot be checked is never read.
                return false;
            }
        }

        /// <summary>
        /// Determines whether the path starts with the site root as plain text, without
        /// any file system call. Device paths, UNC paths (unless the site itself is on a
        /// share) and any "~" after the root are refused.
        /// </summary>
        /// <param name="path">The physical path to check.</param>
        /// <returns><c>true</c> if the path is lexically under the site root; otherwise <c>false</c>.</returns>
        private static bool IsLexicallyUnderWebRoot( string path )
        {
            var rootPath = RockApp.Current.HostingSettings.WebRootPath?.TrimEnd( Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar );

            if ( string.IsNullOrEmpty( path ) || string.IsNullOrEmpty( rootPath ) )
            {
                return false;
            }

            if ( path.Length > 2 && IsDirectorySeparator( path[0] ) && IsDirectorySeparator( path[1] ) )
            {
                // \\?\ and \\.\ device paths are never allowed.
                if ( path[2] == '?' || path[2] == '.' )
                {
                    return false;
                }

                // A UNC path is only possible when the site root is itself on a share.
                if ( rootPath.Length < 2 || !IsDirectorySeparator( rootPath[0] ) || !IsDirectorySeparator( rootPath[1] ) )
                {
                    return false;
                }
            }

            if ( path.Length <= rootPath.Length + 1
                || !path.StartsWith( rootPath, StringComparison.OrdinalIgnoreCase )
                || !IsDirectorySeparator( path[rootPath.Length] ) )
            {
                return false;
            }

            return path.IndexOf( '~', rootPath.Length ) < 0;
        }

        /// <summary>
        /// Determines whether the character is a directory separator.
        /// </summary>
        /// <param name="c">The character.</param>
        /// <returns><c>true</c> if the character is a directory separator; otherwise <c>false</c>.</returns>
        private static bool IsDirectorySeparator( char c )
        {
            return c == Path.DirectorySeparatorChar || c == Path.AltDirectorySeparatorChar;
        }

        /// <summary>
        /// Resolves the absolute path for the input template.
        /// </summary>
        /// <param name="templatePath">The template path.</param>
        /// <returns></returns>
        public string ResolveTemplatePath( string templatePath )
        {
            if ( templatePath == null )
            {
                throw new Exception( string.Format( "LavaFileSystem Illegal Template Name. (\"{0}\") ", templatePath ) );
            }

            /*
	            07/07/2020 - MSB 

                We need to be careful here because if this is being run from a job or workflow the HttpContext.Current will
                most likely be null. We shouldn't be relying on HttpContext.Current for information here unless we know it will not be null.
	
	            Reason: Update Persisted Datasets Job with Lava includes.
            */

            if ( templatePath.StartsWith( "~~" ) )
            {
                var rockPage = RockRequestContextAccessor.Current?.Page;

#if REVIEW_NETFRAMEWORK
                if ( rockPage == null && HttpContext.Current?.Items?.Contains( "Rock:PageId" ) == true )
                {
                    rockPage = PageCache.Get( HttpContext.Current.Items["Rock:PageId"].ToString().AsInteger() );
                }
#endif

                return RockApp.Current.MapPath( templatePath, rockPage?.Layout.Site.Theme ?? "Rock" );
            }
            else if ( templatePath.StartsWith( "~" ) )
            {
                return RockApp.Current.MapPath( templatePath );
            }

#if NETFRAMEWORK
            if ( HttpContext.Current != null )
            {
                if ( templatePath.StartsWith( "~~" ) &&
                    HttpContext.Current.Items != null &&
                    HttpContext.Current.Items.Contains( "Rock:PageId" ) )
                {
                    var rockPage = PageCache.Get( HttpContext.Current.Items["Rock:PageId"].ToString().AsInteger() );
                    if ( rockPage != null &&
                        rockPage.Layout != null &&
                        rockPage.Layout.Site != null )
                    {
                        templatePath = "~/Themes/" + rockPage.Layout.Site.Theme + ( templatePath.Length > 2 ? templatePath.Substring( 2 ) : string.Empty );
                    }
                }

                /*
                    10/26/2026 - CLAUDE

                    Only relative paths reach this point, since "~" and "~~" paths
                    return above. Server.MapPath resolved them against the request
                    URL's folder, which differs from page to page. RockApp.MapPath
                    does not accept relative paths, so treat them as relative to
                    the app root, the same as the fallback below does when there
                    is no HttpContext.

                    Reason: Resolve relative include paths the same way everywhere.
                */
                return RockApp.Current.MapPath( "~/" + templatePath );
            }
#endif

            return Path.Combine( AppDomain.CurrentDomain.BaseDirectory, templatePath.Replace( "~~", "Themes/Rock" ).Replace( "~/", "" ) );
        }
    }
}