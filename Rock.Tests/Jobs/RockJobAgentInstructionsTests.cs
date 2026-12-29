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
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.Attribute;
using Rock.Field;
using Rock.Field.Types;
using Rock.Jobs;
using Rock.Jobs.PostUpdateJobs;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility;

namespace Rock.Tests.Jobs;

/// <summary>
/// Checks that every core job describes itself to AI agents, and that the settings
/// example it gives can really be saved.
/// </summary>
[TestClass]
public class RockJobAgentInstructionsTests
{
    #region Fields

    /// <summary>
    /// The text that comes before the settings example in the instructions.
    /// </summary>
    private static readonly Regex _exampleExpression = new Regex( @"^Example settings[^\n]*:\s*(?<json>\[.*\])\s*$", RegexOptions.Multiline | RegexOptions.Singleline );

    /// <summary>
    /// The name of a job that runs once after Rock is updated or installed, such as
    /// PostV180UpdateIndexes or PostInstallDataMigrations.
    /// </summary>
    private static readonly Regex _runOnceNameExpression = new Regex( @"^Post(V\d|Update|Install)" );

    /// <summary>
    /// The field types that store one or more Guids.
    /// </summary>
    private static readonly HashSet<Type> _guidFieldTypes = new HashSet<Type>
    {
        typeof( CampusesFieldType ),
        typeof( CategoriesFieldType ),
        typeof( CategoryFieldType ),
        typeof( ComponentFieldType ),
        typeof( ContentChannelFieldType ),
        typeof( DataViewFieldType ),
        typeof( DefinedValueFieldType ),
        typeof( FinancialGatewayFieldType ),
        typeof( GroupFieldType ),
        typeof( GroupRoleFieldType ),
        typeof( GroupTypeFieldType ),
        typeof( GroupTypesFieldType ),
        typeof( LocationFieldType ),
        typeof( ReminderTypesFieldType ),
        typeof( SecurityRoleFieldType ),
        typeof( SystemCommunicationFieldType ),
        typeof( SystemPhoneNumberFieldType ),
        typeof( WorkflowTypeFieldType ),
        typeof( WorkflowTypesFieldType )
    };

    /// <summary>
    /// The field types that accept any text.
    /// </summary>
    private static readonly HashSet<Type> _textFieldTypes = new HashSet<Type>
    {
        typeof( CodeEditorFieldType ),
        typeof( LavaFieldType ),
        typeof( TextFieldType )
    };

    #endregion

    #region Tests

    /// <summary>
    /// A new core job without instructions fails here. An agent cannot set the
    /// settings of such a job, so write an override of
    /// <see cref="RockJob.GetAgentInstructions"/> that says what the job does, what
    /// its side effects are, and how to write each setting.
    /// </summary>
    [TestMethod]
    [DynamicData( nameof( RegularJobTypes ) )]
    public void GetAgentInstructions_OfEveryRegularJob_ReturnsText( Type jobType )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var instructions = GetInstructions( jobType );

        Assert.IsTrue( instructions.IsNotNullOrWhiteSpace(), $"{jobType.Name} must override {nameof( RockJob.GetAgentInstructions )}." );
        Assert.DoesNotContain( "—", instructions );
    }

    /// <summary>
    /// The tests of this class get their jobs by reflection. This fails if that
    /// search breaks, because the other tests would then pass without a check.
    /// </summary>
    [TestMethod]
    public void RegularJobTypes_FindsTheCoreJobs()
    {
        var jobTypes = RegularJobTypes.ToList();

        Assert.IsGreaterThanOrEqualTo( 73, jobTypes.Count );
        CollectionAssert.Contains( jobTypes, typeof( RockCleanup ) );
        CollectionAssert.Contains( jobTypes, typeof( JobPulse ) );
        CollectionAssert.Contains( jobTypes, typeof( SendCommunications ) );
        CollectionAssert.DoesNotContain( jobTypes, typeof( PostInstallDataMigrations ) );
    }

    /// <summary>
    /// A run-once job returns <c>null</c>, so an agent cannot change its settings.
    /// </summary>
    [TestMethod]
    public void GetAgentInstructions_OfEveryRunOnceJob_ReturnsNull()
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var jobTypes = GetAllJobTypes().Where( IsRunOnceJob ).ToList();

        Assert.IsGreaterThan( 50, jobTypes.Count );

        foreach ( var jobType in jobTypes )
        {
            Assert.IsNull( GetInstructions( jobType ), $"{jobType.Name} runs once, so it must not have instructions." );
        }
    }

    /// <summary>
    /// Every setting is explained, and a job without settings says so.
    /// </summary>
    [TestMethod]
    [DynamicData( nameof( RegularJobTypes ) )]
    public void GetAgentInstructions_OfEveryRegularJob_ExplainsEachSetting( Type jobType )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var instructions = GetInstructions( jobType );
        var explainedKeys = Regex.Matches( instructions, @"^- (?<key>[^:\n]+):", RegexOptions.Multiline )
            .Cast<Match>()
            .Select( m => m.Groups["key"].Value )
            .ToList();
        var settingKeys = GetSettings( jobType ).Select( s => s.Key ).ToList();

        CollectionAssert.AreEquivalent( settingKeys, explainedKeys );

        if ( !settingKeys.Any() )
        {
            Assert.Contains( "takes no settings", instructions );
        }
    }

    /// <summary>
    /// Rock uses the declared default when a setting is left out or blank. So text
    /// about a blank value must name that default, and not what the job class would do
    /// with a blank.
    /// </summary>
    [TestMethod]
    [DynamicData( nameof( RegularJobTypes ) )]
    public void GetAgentInstructions_OfEveryRegularJob_DescribesABlankValueAsTheDefault( Type jobType )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var instructions = GetInstructions( jobType );

        foreach ( var setting in GetSettings( jobType ).Where( s => s.DefaultValue.IsNotNullOrWhiteSpace() ) )
        {
            var line = instructions.Split( '\n' ).Single( l => l.StartsWith( $"- {setting.Key}:" ) );

            if ( line.IndexOf( "blank", StringComparison.OrdinalIgnoreCase ) < 0 )
            {
                continue;
            }

            var isNumber = int.TryParse( setting.DefaultValue, out _ );
            var expectedText = isNumber ? $"uses {setting.DefaultValue}" : "uses the default";

            Assert.IsTrue( Regex.IsMatch( line, $@"\b{expectedText}\b" ), $"{jobType.Name}.{setting.Key} has the default '{setting.DefaultValue}', but the text is: {line}" );
        }
    }

    /// <summary>
    /// The example holds only real settings with values that their field types
    /// accept, and it holds every required setting. It holds no secret, because an
    /// agent cannot set one.
    /// </summary>
    [TestMethod]
    [DynamicData( nameof( RegularJobTypes ) )]
    public void GetAgentInstructions_OfEveryRegularJob_HasAnExampleThatCanBeSaved( Type jobType )
    {
        using var scope = TestHelper.CreateScopedRockApp();
        var settings = GetSettings( jobType );
        var match = _exampleExpression.Match( GetInstructions( jobType ) );

        if ( !settings.Any() )
        {
            Assert.IsFalse( match.Success, "A job without settings must not have an example." );
            return;
        }

        Assert.IsTrue( match.Success, "The instructions have settings but no example." );

        var example = match.Groups["json"].Value.FromJsonOrThrow<List<ExampleSetting>>();
        var exampleKeys = example.Select( e => e.Key ).ToList();

        CollectionAssert.AllItemsAreUnique( exampleKeys );
        CollectionAssert.IsSubsetOf( exampleKeys, settings.Select( s => s.Key ).ToList() );
        CollectionAssert.IsSubsetOf( settings.Where( s => s.IsRequired && !IsSecret( s ) ).Select( s => s.Key ).ToList(), exampleKeys );

        foreach ( var exampleSetting in example )
        {
            var setting = settings.Single( s => s.Key == exampleSetting.Key );

            Assert.IsFalse( IsSecret( setting ), $"{jobType.Name}.{setting.Key} is a secret that an agent cannot set, so leave it out of the example." );

            var problem = GetValueProblem( setting, exampleSetting.Value );

            Assert.IsNull( problem, $"{jobType.Name}.{setting.Key} has the example value '{exampleSetting.Value}'. {problem}" );
        }
    }

    /// <summary>
    /// The value check of the example test must reject bad values, or that test
    /// proves nothing.
    /// </summary>
    [TestMethod]
    public void GetValueProblem_WithBadValues_FindsEachOne()
    {
        using var scope = TestHelper.CreateScopedRockApp();

        Assert.IsNotNull( GetValueProblem( new IntegerFieldAttribute( "Count" ), "many" ) );
        Assert.IsNotNull( GetValueProblem( new BooleanFieldAttribute( "Is On" ), "Maybe" ) );
        Assert.IsNotNull( GetValueProblem( new WorkflowTypeFieldAttribute( "Workflow" ), "12" ) );
        Assert.IsNotNull( GetValueProblem( new CustomDropdownListFieldAttribute( "Choice", "", "1^One,2^Two" ), "3" ) );
        Assert.IsNotNull( GetValueProblem( new KeyValueListFieldAttribute( "Pairs" ), "first=1" ) );
        Assert.IsNotNull( GetValueProblem( new IntegerRangeFieldAttribute( "Range" ), "1 to 5" ) );
        Assert.IsNotNull( GetValueProblem( new DateFieldAttribute( "Date" ), "2026-12-16" ), "A field type that this test does not know must fail." );

        Assert.IsNull( GetValueProblem( new IntegerFieldAttribute( "Count" ), "5" ) );
        Assert.IsNull( GetValueProblem( new BooleanFieldAttribute( "Is On" ), "True" ) );
        Assert.IsNull( GetValueProblem( new CustomDropdownListFieldAttribute( "Choice", "", "1^One,2^Two" ), "2" ) );
    }

    /// <summary>
    /// The secret check of the example test must find every kind of secret, or that
    /// test proves nothing.
    /// </summary>
    [TestMethod]
    public void IsSecret_WithEachKindOfSetting_FindsTheSecrets()
    {
        using var scope = TestHelper.CreateScopedRockApp();

        Assert.IsTrue( IsSecret( new EncryptedTextFieldAttribute( "Token" ) ) );
        Assert.IsTrue( IsSecret( new TextFieldAttribute( "Password" ) { IsPassword = true } ) );
        Assert.IsTrue( IsSecret( GetSettings( typeof( IndexRockSite ) ).Single( s => s.Key == "Password" ) ) );

        Assert.IsFalse( IsSecret( new TextFieldAttribute( "Name" ) ) );
        Assert.IsFalse( IsSecret( new IntegerFieldAttribute( "Count" ) ) );
    }

    #endregion

    #region Support

    /// <summary>
    /// The core jobs that an administrator schedules.
    /// </summary>
    public static IEnumerable<Type> RegularJobTypes => GetAllJobTypes().Where( t => !IsRunOnceJob( t ) );

    /// <summary>
    /// Gets every job class in Rock that can be created.
    /// </summary>
    /// <returns>The job classes.</returns>
    private static IEnumerable<Type> GetAllJobTypes()
    {
        return typeof( RockJob ).Assembly
            .GetTypes()
            .Where( t => typeof( RockJob ).IsAssignableFrom( t ) && !t.IsAbstract )
            .OrderBy( t => t.FullName );
    }

    /// <summary>
    /// Determines whether a job runs once after Rock is updated or installed.
    /// </summary>
    /// <remarks>
    /// A Rock update adds such a job and the job deletes itself when it is done. No
    /// person or agent sets it up, so it has no instructions. Most of these classes
    /// are in the PostUpdateJobs folder, but three are next to the regular jobs, and
    /// most of them share the namespace of the regular jobs. So this goes by the base
    /// class and by the name that Rock gives to these jobs. It is a rule and not a
    /// list of names, so a new regular job is always checked.
    /// </remarks>
    /// <param name="jobType">The job class.</param>
    /// <returns><c>true</c> if the job runs once.</returns>
    private static bool IsRunOnceJob( Type jobType )
    {
        return typeof( PostUpdateJob ).IsAssignableFrom( jobType )
            || _runOnceNameExpression.IsMatch( jobType.Name );
    }

    /// <summary>
    /// Reads the instructions of a job the same way the agent tools do.
    /// </summary>
    /// <param name="jobType">The job class.</param>
    /// <returns>The instructions, with line feeds only.</returns>
    private static string GetInstructions( Type jobType )
    {
        return ( ( RockJob ) Activator.CreateInstance( jobType ) ).GetAgentInstructions()?.Replace( "\r\n", "\n" );
    }

    /// <summary>
    /// Gets the settings that a job class declares.
    /// </summary>
    /// <param name="jobType">The job class.</param>
    /// <returns>The settings.</returns>
    private static List<FieldAttribute> GetSettings( Type jobType )
    {
        return jobType.GetCustomAttributes<FieldAttribute>( true ).ToList();
    }

    /// <summary>
    /// Gets the field type of a setting.
    /// </summary>
    /// <param name="setting">The setting.</param>
    /// <returns>A new instance of the field type.</returns>
    private static FieldType GetField( FieldAttribute setting )
    {
        var fieldType = typeof( FieldType ).Assembly
            .GetTypes()
            .Single( t => t.GetCustomAttribute<Rock.SystemGuid.FieldTypeGuidAttribute>( false )?.Guid == setting.FieldTypeGuid );

        return ( FieldType ) Activator.CreateInstance( fieldType );
    }

    /// <summary>
    /// Determines whether a setting holds a secret, by the same rules as the agent
    /// tools.
    /// </summary>
    /// <param name="setting">The setting.</param>
    /// <returns><c>true</c> if an agent cannot set it.</returns>
    private static bool IsSecret( FieldAttribute setting )
    {
        var configurationValues = setting.FieldConfigurationValues.ToDictionary( v => v.Key, v => v.Value.Value );

        return GetField( setting ).IsSensitive()
            || SensitiveAttributeHelper.IsSensitiveAttribute( configurationValues, false, null, false );
    }

    /// <summary>
    /// Finds out why a value cannot be stored in a setting.
    /// </summary>
    /// <param name="setting">The setting.</param>
    /// <param name="value">The value.</param>
    /// <returns>The reason, or <c>null</c> if the value is valid.</returns>
    private static string GetValueProblem( FieldAttribute setting, string value )
    {
        var field = GetField( setting );
        var fieldType = field.GetType();

        // The integer field type returns true for text that is not a number, and
        // only sets the message.
        if ( !field.IsValid( value, setting.IsRequired, out var message ) || message.IsNotNullOrWhiteSpace() )
        {
            return message ?? "The field type does not accept it.";
        }

        // A blank value is how an optional setting is left empty.
        if ( value.IsNullOrWhiteSpace() || _textFieldTypes.Contains( fieldType ) )
        {
            return null;
        }

        var parts = value.Split( ',' );

        // Most field types accept any text, so check the format that each one reads.
        if ( _guidFieldTypes.Contains( fieldType ) )
        {
            return parts.All( p => Guid.TryParseExact( p, "D", out _ ) ) ? null : "Expected Guids separated by commas.";
        }

        if ( fieldType == typeof( IntegerFieldType ) || fieldType == typeof( SiteFieldType ) )
        {
            return int.TryParse( value, out _ ) ? null : "Expected a whole number.";
        }

        if ( fieldType == typeof( BooleanFieldType ) )
        {
            return value == "True" || value == "False" ? null : "Expected True or False.";
        }

        if ( fieldType == typeof( IntegerRangeFieldType ) )
        {
            return parts.Length == 2 && parts.All( p => p == string.Empty || int.TryParse( p, out _ ) ) ? null : "Expected two whole numbers separated by a comma.";
        }

        if ( fieldType == typeof( KeyValueListFieldType ) )
        {
            return value.Split( '|' ).All( p => p.Split( '^' ).Length == 2 ) ? null : "Expected key^value pairs separated by pipes.";
        }

        if ( fieldType == typeof( LavaCommandsFieldType ) )
        {
            var commands = Rock.Lava.LavaHelper.GetLavaCommands().Concat( new[] { "All" } ).ToList();

            return parts.All( commands.Contains ) ? null : "Expected names of Lava commands separated by commas.";
        }

        if ( fieldType == typeof( SelectSingleFieldType ) || fieldType == typeof( SelectMultiFieldType ) )
        {
            // These choices come from a query, and this test has no database. The only
            // core job that does this stores Ids.
            if ( setting.FieldConfigurationValues["values"].Value.TrimStart().StartsWith( "SELECT", StringComparison.OrdinalIgnoreCase ) )
            {
                return parts.All( p => int.TryParse( p, out _ ) ) ? null : "Expected Ids separated by commas.";
            }

            var choices = Rock.Field.Helper.GetConfiguredValues( setting.FieldConfigurationValues ).Keys;
            var selected = fieldType == typeof( SelectMultiFieldType ) ? parts : new[] { value };

            return selected.All( choices.Contains ) ? null : $"Expected one of: {string.Join( ", ", choices )}.";
        }

        return $"This test does not know the format of {fieldType.Name}. Add it.";
    }

    /// <summary>
    /// One setting in the example, in the form that the agent tool accepts.
    /// </summary>
    private sealed class ExampleSetting
    {
        /// <summary>
        /// The key of the setting.
        /// </summary>
        public string Key { get; set; }

        /// <summary>
        /// The value of the setting.
        /// </summary>
        public string Value { get; set; }
    }

    #endregion
}
