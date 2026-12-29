# <copyright>
# Copyright by the Spark Development Network
#
# Licensed under the Rock Community License (the "License");
# you may not use this file except in compliance with the License.
# You may obtain a copy of the License at
#
# http://www.rockrms.com/license
#
# Unless required by applicable law or agreed to in writing, software
# distributed under the License is distributed on an "AS IS" BASIS,
# WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
# See the License for the specific language governing permissions and
# limitations under the License.
# </copyright>
#

# Takes a picture of a saved email in classic Outlook for Windows.
#
# Usage:
#   powershell -NoProfile -STA -ExecutionPolicy Bypass -File view-in-outlook.ps1 -Folder <email folder>
#
# Saves message-outlook.png in the email's folder. Outlook shows a window for a few seconds.
# The script closes only the window it opened. It never closes Outlook, and never sends or saves mail.
# Exit code 2 means classic Outlook is not on this computer, so the email was NOT checked in Outlook.

param(
    [Parameter( Mandatory = $true )][string] $Folder,

    # The width of the window in pixels, before Windows display scaling.
    [int] $Width = 1000
)

$ErrorActionPreference = 'Stop'

$source = Join-Path $Folder 'message-embedded-images.eml'
$picture = Join-Path ( Resolve-Path $Folder ) 'message-outlook.png'

if ( -not ( Test-Path $source ) ) {
    Write-Output "There is no message-embedded-images.eml in $Folder."
    exit 1
}

# OUTLOOK.EXE is classic Outlook. The new Outlook is olk.exe, and it cannot be controlled this way.
$outlookPath = ( Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\OUTLOOK.EXE' -ErrorAction SilentlyContinue ).'(default)'

if ( -not $outlookPath -or -not ( Test-Path $outlookPath ) ) {
    Write-Output 'Classic Outlook is not on this computer. The email was NOT checked in Outlook.'
    exit 2
}

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

public static class EmailCheckWindow
{
    private delegate bool EnumWindowsCallback( IntPtr window, IntPtr state );

    [StructLayout( LayoutKind.Sequential )]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport( "user32.dll" )] private static extern bool EnumWindows( EnumWindowsCallback callback, IntPtr state );
    [DllImport( "user32.dll", CharSet = CharSet.Unicode )] private static extern int GetWindowText( IntPtr window, StringBuilder text, int length );
    [DllImport( "user32.dll" )] private static extern bool GetWindowRect( IntPtr window, out Rect rect );
    [DllImport( "user32.dll" )] private static extern bool IsWindowVisible( IntPtr window );
    [DllImport( "user32.dll" )] private static extern bool PrintWindow( IntPtr window, IntPtr target, uint flags );
    [DllImport( "user32.dll" )] private static extern bool SetProcessDPIAware();
    [DllImport( "user32.dll" )] private static extern bool SetWindowPos( IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags );
    [DllImport( "user32.dll" )] private static extern uint GetDpiForWindow( IntPtr window );

    public static void UseRealPixels() { SetProcessDPIAware(); }

    public static double GetScale( IntPtr window ) { return GetDpiForWindow( window ) / 96.0; }

    /// <summary>Finds a window by the start of its title.</summary>
    public static IntPtr Find( string title )
    {
        var found = IntPtr.Zero;

        EnumWindows( ( window, state ) =>
        {
            var text = new StringBuilder( 512 );
            GetWindowText( window, text, text.Capacity );

            if ( IsWindowVisible( window ) && text.ToString().StartsWith( title, StringComparison.Ordinal ) )
            {
                found = window;
                return false;
            }

            return true;
        }, IntPtr.Zero );

        return found;
    }

    /// <summary>Sizes the window without bringing it to the front. It can be taller than the screen.</summary>
    public static void Resize( IntPtr window, int width, int height )
    {
        const uint NoZOrder = 0x0004, NoActivate = 0x0010, NoSizeLimit = 0x0400;
        SetWindowPos( window, IntPtr.Zero, 20, 20, width, height, NoZOrder | NoActivate | NoSizeLimit );
    }

    /// <summary>
    /// Saves a picture of the window, without the empty space under the email.
    /// Returns false when the email may go past the bottom of the window.
    /// </summary>
    public static bool Capture( IntPtr window, string path, double scale )
    {
        Rect rect;
        GetWindowRect( window, out rect );
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;

        using ( var bitmap = new Bitmap( width, height, PixelFormat.Format32bppRgb ) )
        {
            using ( var graphics = Graphics.FromImage( bitmap ) )
            {
                const uint RenderFullContent = 2;
                var target = graphics.GetHdc();
                var isPrinted = PrintWindow( window, target, RenderFullContent );
                graphics.ReleaseHdc( target );

                if ( !isPrinted )
                {
                    throw new InvalidOperationException( "Windows could not take a picture of the Outlook window." );
                }
            }

            // Rows at the bottom that all look the same are empty space. The window frame and the
            // scroll bar are left out of the comparison.
            var frame = (int) ( 24 * scale );
            var sides = (int) ( 40 * scale );
            var bottom = height - frame;
            var data = bitmap.LockBits( new Rectangle( 0, 0, width, height ), ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb );
            var lastRow = bottom;

            try
            {
                var expected = new int[width];
                var row = new int[width];
                Marshal.Copy( IntPtr.Add( data.Scan0, bottom * data.Stride ), expected, 0, width );

                for ( ; lastRow > 0; lastRow-- )
                {
                    Marshal.Copy( IntPtr.Add( data.Scan0, ( lastRow - 1 ) * data.Stride ), row, 0, width );
                    var isSame = true;

                    for ( var x = sides; x < width - sides && isSame; x++ )
                    {
                        isSame = row[x] == expected[x];
                    }

                    if ( !isSame )
                    {
                        break;
                    }
                }
            }
            finally
            {
                bitmap.UnlockBits( data );
            }

            var isComplete = bottom - lastRow > 150 * scale;
            var pictureHeight = isComplete ? Math.Min( height, lastRow + (int) ( 40 * scale ) ) : height;

            using ( var cropped = bitmap.Clone( new Rectangle( 0, 0, width, pictureHeight ), bitmap.PixelFormat ) )
            {
                cropped.Save( path, ImageFormat.Png );
            }

            return isComplete;
        }
    }
}
'@

[EmailCheckWindow]::UseRealPixels()

# The email is opened from a copy with a one-time subject. That way the script can tell its own window
# from every other window in Outlook, including another copy of the same email.
$token = 'email-check-' + [guid]::NewGuid().ToString( 'N' ).Substring( 0, 8 )
$copy = Join-Path ( [IO.Path]::GetTempPath() ) "$token.eml"
$latin1 = [Text.Encoding]::GetEncoding( 28591 )
$content = [IO.File]::ReadAllText( ( Resolve-Path $source ), $latin1 )
$headerEnd = $content.IndexOf( "`r`n`r`n" )
$headers = $content.Substring( 0, $headerEnd )
$subjectPattern = [regex] '(?im)^Subject:[^\r\n]*(?:\r\n[ \t][^\r\n]*)*'
$subject = "Subject: $token"

if ( $subjectPattern.IsMatch( $headers ) ) {
    $headers = $subjectPattern.Replace( $headers, $subject, 1 )
}
else {
    $headers = "$subject`r`n$headers"
}

[IO.File]::WriteAllText( $copy, $headers + $content.Substring( $headerEnd ), $latin1 )

$inspector = $null

try {
    Start-Process $outlookPath -ArgumentList '/eml', "`"$copy`""

    $outlook = $null

    for ( $i = 0; $i -lt 90 -and -not $inspector; $i++ ) {
        Start-Sleep -Milliseconds 500

        try {
            if ( -not $outlook ) {
                $outlook = [Runtime.InteropServices.Marshal]::GetActiveObject( 'Outlook.Application' )
            }

            foreach ( $candidate in $outlook.Inspectors ) {
                if ( $candidate.CurrentItem.Subject -eq $token ) {
                    $inspector = $candidate
                }
            }
        }
        catch {
            # Intentionally ignored: Outlook refuses calls while it is starting or busy, so try again.
        }
    }

    if ( -not $inspector ) {
        Write-Output 'Outlook did not open the email within 45 seconds. Look for a message that is waiting in Outlook. The email was NOT checked in Outlook.'
        exit 1
    }

    # A maximized window cannot be sized.
    $inspector.WindowState = 2
    Start-Sleep -Milliseconds 700

    $window = [EmailCheckWindow]::Find( $token )

    if ( $window -eq [IntPtr]::Zero ) {
        Write-Output 'The Outlook window was not found. The email was NOT checked in Outlook.'
        exit 1
    }

    $scale = [EmailCheckWindow]::GetScale( $window )
    $isComplete = $false

    # Most emails fit in the first size. Try taller windows only when they are needed.
    foreach ( $height in 2400, 5000, 10000 ) {
        [EmailCheckWindow]::Resize( $window, [int] ( $Width * $scale ), [int] ( $height * $scale ) )
        Start-Sleep -Seconds 2
        $isComplete = [EmailCheckWindow]::Capture( $window, $picture, $scale )

        if ( $isComplete ) {
            break
        }
    }

    Write-Output "$picture | Outlook $( $outlook.Version ), display scaling $( $scale * 100 )%"

    if ( -not $isComplete ) {
        Write-Output '  The email may be longer than the picture. Open message-embedded-images.eml in Outlook to see the rest.'
    }
}
finally {
    Remove-Item $copy -Force -ErrorAction SilentlyContinue

    # Outlook can refuse this while it is still drawing a long email, so try for a few seconds.
    for ( $i = 0; $i -lt 20 -and $inspector; $i++ ) {
        try {
            # 1 closes the window without saving.
            $inspector.Close( 1 )
            $inspector = $null
        }
        catch {
            Start-Sleep -Milliseconds 500
        }
    }

    if ( $inspector ) {
        Write-Output "Outlook did not close the window named $token. Close it by hand."
    }
}
