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
#if NET
using System;

namespace Rock.Web.UI.Controls;

/// <summary>
/// The CodeEditor Mode
/// </summary>
public enum CodeEditorMode
{
    /// <summary>
    /// text
    /// </summary>
    Text = 0,

    /// <summary>
    /// CSS
    /// </summary>
    Css = 1,

    /// <summary>
    /// HTML
    /// </summary>
    Html = 2,

    /// <summary>
    /// The lava
    /// </summary>
    Lava = 3,

    /// <summary>
    /// java script
    /// </summary>
    JavaScript = 4,

    /// <summary>
    /// less
    /// </summary>
    Less = 5,

    /// <summary>
    /// powershell
    /// </summary>
    Powershell = 6,

    /// <summary>
    /// SQL
    /// </summary>
    Sql = 7,

    /// <summary>
    /// type script
    /// </summary>
    TypeScript = 8,

    /// <summary>
    /// c sharp
    /// </summary>
    CSharp = 9,

    /// <summary>
    /// markdown
    /// </summary>
    Markdown = 10,

    /// <summary>
    /// The XML
    /// </summary>
    Xml = 11
}

/// <summary>
/// The CodeEditor Theme
/// </summary>
[RockObsolete( "19.0" )]
[Obsolete( "The editor theme is now set by Rock and cannot be changed." )]
public enum CodeEditorTheme
{
    /// <summary>
    /// rock
    /// </summary>
    Rock = 0,

    /// <summary>
    /// chrome
    /// </summary>
    Chrome = 1,

    /// <summary>
    /// crimson editor
    /// </summary>
    CrimsonEditor = 2,

    /// <summary>
    /// dawn
    /// </summary>
    Dawn = 3,

    /// <summary>
    /// dreamweaver
    /// </summary>
    Dreamweaver = 4,

    /// <summary>
    /// eclipse
    /// </summary>
    Eclipse = 5,

    /// <summary>
    /// solarized light
    /// </summary>
    SolarizedLight = 6,

    /// <summary>
    /// textmate
    /// </summary>
    Textmate = 7,

    /// <summary>
    /// tomorrow
    /// </summary>
    Tomorrow = 8,

    /// <summary>
    /// xcode
    /// </summary>
    Xcode = 9,

    /// <summary>
    /// github
    /// </summary>
    Github = 10,

    /// <summary>
    /// ambiance dark
    /// </summary>
    AmbianceDark = 11,

    /// <summary>
    /// chaos dark
    /// </summary>
    ChaosDark = 12,

    /// <summary>
    /// clouds midnight dark
    /// </summary>
    CloudsMidnightDark = 13,

    /// <summary>
    /// cobalt dark
    /// </summary>
    CobaltDark = 14,

    /// <summary>
    /// idle fingers dark
    /// </summary>
    IdleFingersDark = 15,

    /// <summary>
    /// kr theme dark
    /// </summary>
    krThemeDark = 16,

    /// <summary>
    /// merbivore dark
    /// </summary>
    MerbivoreDark = 17,

    /// <summary>
    /// merbivore soft dark
    /// </summary>
    MerbivoreSoftDark = 18,

    /// <summary>
    /// mono industrial dark
    /// </summary>
    MonoIndustrialDark = 19,

    /// <summary>
    /// monokai dark
    /// </summary>
    MonokaiDark = 20,

    /// <summary>
    /// pastel on dark
    /// </summary>
    PastelOnDark = 21,

    /// <summary>
    /// solarized dark
    /// </summary>
    SolarizedDark = 22,

    /// <summary>
    /// terminal dark
    /// </summary>
    TerminalDark = 23,

    /// <summary>
    /// tomorrow night dark
    /// </summary>
    TomorrowNightDark = 24,

    /// <summary>
    /// tomorrow night blue dark
    /// </summary>
    TomorrowNightBlueDark = 25,

    /// <summary>
    /// tomorrow night bright dark
    /// </summary>
    TomorrowNightBrightDark = 26,

    /// <summary>
    /// tomorrow night eighties dark
    /// </summary>
    TomorrowNightEightiesDark = 27,

    /// <summary>
    /// twilight dark
    /// </summary>
    TwilightDark = 28,

    /// <summary>
    /// vibrant ink dark
    /// </summary>
    VibrantInkDark = 29,
}
#endif
