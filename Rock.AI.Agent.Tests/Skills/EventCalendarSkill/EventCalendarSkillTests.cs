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
using System.Text.Json;
using System.Text.RegularExpressions;

using Microsoft.SemanticKernel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Classes;
using Rock.Data;
using Rock.Enums.AI.Agent;
using Rock.Model;
using Rock.Security;
using Rock.Tests.Shared.TestAccess.AI.Agent;
using Rock.Tests.Shared.TestFramework;
using Rock.Utility;

namespace Rock.AI.Agent.Tests.Skills.EventCalendarSkill;

/// <summary>
/// Mocked-database unit tests for <see cref="Rock.AI.Agent.Skills.EventCalendarSkill"/>.
/// </summary>
[TestClass]
public partial class EventCalendarSkillTests
{
    #region Support

    /// <summary>
    /// Creates the skill with the specified calendars selected in its
    /// Calendars setting.
    /// </summary>
    private static Rock.AI.Agent.Skills.EventCalendarSkill CreateSkill( IServiceProvider serviceProvider, RockContext rockContext, Rock.Model.Person currentPerson, params EventCalendar[] configuredCalendars )
    {
        return CreateSkill( serviceProvider, rockContext, currentPerson, AudienceType.Internal, configuredCalendars );
    }

    /// <summary>
    /// Creates the skill for an agent with the specified audience and with
    /// the specified calendars selected in its Calendars setting.
    /// </summary>
    private static Rock.AI.Agent.Skills.EventCalendarSkill CreateSkill( IServiceProvider serviceProvider, RockContext rockContext, Rock.Model.Person currentPerson, AudienceType audienceType, params EventCalendar[] configuredCalendars )
    {
        var configurationValues = new Dictionary<string, string>
        {
            ["Calendars"] = configuredCalendars.Select( c => c.Guid.ToString() ).ToList().AsDelimited( "," )
        };

        var requestContext = new TestAgentRequestContext( rockContext, currentPerson, audienceType: audienceType );

        return AgentSkillTestFactory.CreateSkill<Rock.AI.Agent.Skills.EventCalendarSkill>( serviceProvider, configurationValues, requestContext );
    }

    /// <summary>
    /// Calls a tool the same way a real request does. The tool is registered
    /// with KernelFunctionFactory and the agent serializer options, like
    /// ChatAgentFactory does. Each argument is turned into text first, like
    /// McpServer.ProcessToolsCallAsync and the Semantic Kernel OpenAI
    /// connector both do, so Semantic Kernel parses the dates.
    /// </summary>
    /// <param name="skill">The skill that has the tool.</param>
    /// <param name="toolName">The name of the tool method.</param>
    /// <param name="argumentsJson">The arguments as the JSON object the language model sends.</param>
    private static AgentToolResult InvokeTool( Rock.AI.Agent.Skills.EventCalendarSkill skill, string toolName, string argumentsJson )
    {
        var serializerOptions = AgentSerializerOptions.GetOptions( AgentType.Mcp, AudienceType.Internal );
        var method = typeof( Rock.AI.Agent.Skills.EventCalendarSkill ).GetMethod( toolName );

        var function = KernelFunctionFactory.CreateFromMethod(
            method: method,
            target: skill,
            functionName: toolName,
            jsonSerializerOptions: serializerOptions );

        var arguments = JsonSerializer.Deserialize<KernelArguments>( argumentsJson, serializerOptions );

        foreach ( var key in arguments.Keys.ToList() )
        {
            arguments[key] = arguments[key]?.ToString();
        }

        return function.InvokeAsync( new Kernel(), arguments ).GetAwaiter().GetResult().GetValue<AgentToolResult>();
    }

    /// <summary>
    /// Seeds a calendar that everybody can view and only the editor can edit.
    /// </summary>
    private static EventCalendar SeedCalendarWithEditor( RockContext rockContext, int id, string name, Rock.Model.Person editor )
    {
        var calendar = SeedCalendar( rockContext, id, name, Authorization.VIEW );

        var editRule = MockAuthorizationHelper.AddRule<EventCalendar>( rockContext, Authorization.EDIT, "A", id, SpecialRole.None, personAliasId: editor.PrimaryAliasId );

        // Authorization reads the person from the rule's alias, and the mocked
        // context performs no navigation-property fixup.
        editRule.PersonAlias = editor.Aliases.First();

        return calendar;
    }

    /// <summary>
    /// Seeds a calendar and allows everybody to do the specified actions on it.
    /// A calendar denies every action that has no rule.
    /// </summary>
    private static EventCalendar SeedCalendar( RockContext rockContext, int id, string name, params string[] allowedActions )
    {
        var calendar = new EventCalendar
        {
            Id = id,
            Guid = Guid.NewGuid(),
            Name = name,
            IsActive = true
        };

        rockContext.Set<EventCalendar>().Add( calendar );

        foreach ( var action in allowedActions )
        {
            MockAuthorizationHelper.AllowAllUsers<EventCalendar>( rockContext, action, id );
        }

        return calendar;
    }

    /// <summary>
    /// Seeds a calendar that everybody can view and edit but not approve on.
    /// </summary>
    private static EventCalendar SeedEditableCalendar( RockContext rockContext, int id, string name )
    {
        return SeedCalendar( rockContext, id, name, Authorization.VIEW, Authorization.EDIT );
    }

    /// <summary>
    /// Seeds an event item that is on the specified calendars. The mocked
    /// context performs no navigation-property fixup, so they are wired by hand.
    /// </summary>
    private static EventItem SeedEventItem( RockContext rockContext, int id, string name, params EventCalendar[] calendars )
    {
        var eventItem = new EventItem
        {
            Id = id,
            Guid = Guid.NewGuid(),
            Name = name,
            IsActive = true
        };

        rockContext.Set<EventItem>().Add( eventItem );

        foreach ( var calendar in calendars )
        {
            var eventCalendarItem = new EventCalendarItem
            {
                Id = ( id * 100 ) + calendar.Id,
                Guid = Guid.NewGuid(),
                EventItemId = id,
                EventItem = eventItem,
                EventCalendarId = calendar.Id,
                EventCalendar = calendar
            };

            rockContext.Set<EventCalendarItem>().Add( eventCalendarItem );
            eventItem.EventCalendarItems.Add( eventCalendarItem );
        }

        return eventItem;
    }

    /// <summary>
    /// Seeds an occurrence of the event item with its own schedule.
    /// </summary>
    private static EventItemOccurrence SeedOccurrence( RockContext rockContext, int id, EventItem eventItem, string iCalendarContent )
    {
        var schedule = new Schedule
        {
            Id = id + 1000,
            Guid = Guid.NewGuid(),
            iCalendarContent = iCalendarContent
        };

        schedule.EnsureEffectiveStartEndDates();
        rockContext.Set<Schedule>().Add( schedule );

        var occurrence = new EventItemOccurrence
        {
            Id = id,
            Guid = Guid.NewGuid(),
            EventItemId = eventItem.Id,
            EventItem = eventItem,
            ScheduleId = schedule.Id,
            Schedule = schedule
        };

        rockContext.Set<EventItemOccurrence>().Add( occurrence );

        return occurrence;
    }

    /// <summary>
    /// Seeds an audience defined type with the specified values.
    /// </summary>
    private static List<DefinedValue> SeedAudiences( RockContext rockContext, params string[] values )
    {
        var definedType = new DefinedType
        {
            Id = 700,
            Guid = SystemGuid.DefinedType.MARKETING_CAMPAIGN_AUDIENCE_TYPE.AsGuid(),
            Name = "Audience Type",
            IsActive = true
        };

        rockContext.Set<DefinedType>().Add( definedType );

        return values
            .Select( v => MockData.CreateDefinedValue( rockContext, Guid.NewGuid(), v, definedType.Id ) )
            .Select( dv =>
            {
                dv.IsActive = true;
                return dv;
            } )
            .ToList();
    }

    /// <summary>
    /// Gets the iCalendar text of an event that starts on Saturday, September
    /// 12, 2026 at 6 PM and lasts for two hours.
    /// </summary>
    /// <param name="extraLines">The additional lines for the event, such as a recurrence rule.</param>
    private static string GetCalendarContent( params string[] extraLines )
    {
        var lines = new[]
            {
                "BEGIN:VCALENDAR",
                "PRODID:-//github.com/rianjs/ical.net//NONSGML ical.net 4.0//EN",
                "VERSION:2.0",
                "BEGIN:VEVENT",
                "DTEND:20260912T200000",
                "DTSTAMP:20260801T090000",
                "DTSTART:20260912T180000"
            }
            .Concat( extraLines )
            .Concat( [
                "SEQUENCE:0",
                "UID:11111111-2222-3333-4444-555555555555",
                "END:VEVENT",
                "END:VCALENDAR"
            ] );

        return string.Join( "\r\n", lines ) + "\r\n";
    }

    private static string Key( IEntity entity )
    {
        return IdHasher.Instance.GetHash( entity.Id );
    }

    private static SetOrClear<string> Set( string value )
    {
        return new SetOrClear<string> { Value = value };
    }

    private static SetOrClear<string> Clear()
    {
        return new SetOrClear<string> { ClearValue = true };
    }

    /// <summary>
    /// Asserts that the result is an error that names the bad value and the
    /// tool that provides valid ones.
    /// </summary>
    private static void AssertReferenceError( AgentToolResult result, string badValue, string lookupToolName )
    {
        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( $"'{badValue}'" ) ), "The error must name the bad value." );
        Assert.IsTrue( result.GetInstructions().Any( i => i.Contains( lookupToolName ) ), "The instructions must name the tool to call." );
    }

    /// <summary>
    /// Asserts that none of the text the agent receives has the values in it.
    /// </summary>
    private static void AssertTextNotPresent( AgentToolResult result, params string[] values )
    {
        var text = new { Content = result.GetContent(), Errors = result.GetErrorMessages(), Instructions = result.GetInstructions() }.ToJson();

        foreach ( var value in values )
        {
            Assert.IsFalse( text.Contains( value ), $"The result must not contain '{value}'." );
        }
    }

    private static void AssertError( AgentToolResult result, string expectedText )
    {
        Assert.AreEqual( ToolStatus.Error, result.GetStatus() );
        Assert.IsTrue( result.GetErrorMessages().Any( m => m.Contains( expectedText ) ), $"Expected '{expectedText}' but got: {string.Join( " ", result.GetErrorMessages() )}" );
    }

    /// <summary>
    /// Asserts that the JSON the agent receives has no date and time with a
    /// "Z" or an offset on the end.
    /// </summary>
    private static void AssertNoTimeZoneInResult( AgentToolResult result )
    {
        var serializerOptions = AgentSerializerOptions.GetOptions( AgentType.Mcp, AudienceType.Internal );
        var json = JsonSerializer.Serialize( result, serializerOptions );
        var match = Regex.Match( json, @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?(Z|[+-]\d{2}:\d{2})""" );

        Assert.IsFalse( match.Success, $"The result has a time zone in '{match.Value}': {json}" );
    }

    #endregion
}
