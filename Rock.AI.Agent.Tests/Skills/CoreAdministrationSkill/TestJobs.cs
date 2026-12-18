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

using Rock.Attribute;
using Rock.Jobs;
using Rock.Jobs.PostUpdateJobs;

namespace Rock.AI.Agent.Tests.Skills.CoreAdministrationSkill;

/// <summary>
/// The base of the job classes that the job tool tests use. They stand in for jobs
/// that a plugin adds, so the tests do not depend on what a core job declares. No
/// tool is allowed to run a job class by itself, so every one fails when it runs.
/// </summary>
public abstract class TestJobBase : RockJob
{
    /// <inheritdoc/>
    public override void Execute()
    {
        throw new InvalidOperationException( "A job tool must never execute a job." );
    }
}

/// <summary>
/// A job that has settings and describes them.
/// </summary>
[TextField( "Recipient", Description = "Who gets the message.", IsRequired = true, Key = "Recipient", Order = 0 )]
[IntegerField( "Batch Size", Description = "How many to send.", IsRequired = false, Key = "BatchSize", Order = 1 )]
[TextField( "Api Password", Description = "The password of the service.", IsRequired = false, IsPassword = true, Key = "ApiPassword", Order = 2 )]
[EncryptedTextField( "Api Token", Description = "The token of the service.", IsRequired = false, Key = "ApiToken", Order = 3 )]
public class DescribedTestJob : TestJobBase
{
    /// <summary>
    /// The instructions that this job returns.
    /// </summary>
    public const string Instructions = "Sends a message to the recipient.";

    /// <inheritdoc/>
    public override string GetAgentInstructions()
    {
        return Instructions;
    }
}

/// <summary>
/// A job that cannot run without a secret.
/// </summary>
[EncryptedTextField( "Api Key", Description = "The key of the service.", IsRequired = true, Key = "ApiKey", Order = 0 )]
[TextField( "Greeting", Description = "The text to send.", IsRequired = false, Key = "Greeting", Order = 1 )]
public class RequiredSecretTestJob : TestJobBase
{
    /// <inheritdoc/>
    public override string GetAgentInstructions()
    {
        return "Sends a greeting through the service.";
    }
}

/// <summary>
/// A job that has a secret setting but does not describe its settings.
/// </summary>
[TextField( "Api Password", Description = "The password of the service.", IsRequired = false, IsPassword = true, Key = "ApiPassword" )]
public class UndescribedSecretTestJob : TestJobBase
{
}

/// <summary>
/// A job that has a setting but does not describe it, such as an older plugin job.
/// </summary>
[TextField( "Greeting", Description = "The text to send.", IsRequired = false, Key = "Greeting" )]
public class UndescribedTestJob : TestJobBase
{
}

/// <summary>
/// A plugin job whose name looks like the name of a run-once job of a Rock update.
/// </summary>
public class PostV2SurveyTestJob : TestJobBase
{
}

/// <summary>
/// A plugin job that uses the base class of the run-once jobs of a Rock update.
/// </summary>
public class PluginPostUpdateTestJob : PostUpdateJob
{
    /// <inheritdoc/>
    public override void Execute()
    {
        throw new InvalidOperationException( "A job tool must never execute a job." );
    }
}

/// <summary>
/// A job that has no settings.
/// </summary>
public class NoSettingsTestJob : TestJobBase
{
    /// <summary>
    /// The instructions that this job returns.
    /// </summary>
    public const string Instructions = "Deletes old test records.";

    /// <inheritdoc/>
    public override string GetAgentInstructions()
    {
        return Instructions;
    }
}

/// <summary>
/// A job that cannot be created.
/// </summary>
public class ThrowingConstructorTestJob : TestJobBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ThrowingConstructorTestJob"/> class.
    /// </summary>
    public ThrowingConstructorTestJob()
    {
        throw new InvalidOperationException( "The constructor failed." );
    }

    /// <inheritdoc/>
    public override string GetAgentInstructions()
    {
        return "This text must never be returned.";
    }
}

/// <summary>
/// A job that fails when it is asked for its instructions.
/// </summary>
[TextField( "Greeting", Description = "The text to send.", IsRequired = false, Key = "Greeting" )]
public class ThrowingInstructionsTestJob : TestJobBase
{
    /// <inheritdoc/>
    public override string GetAgentInstructions()
    {
        throw new InvalidOperationException( "The instructions failed." );
    }
}

/// <summary>
/// A job that the scheduler cannot create, because it needs a constructor argument.
/// </summary>
public class NoDefaultConstructorTestJob : TestJobBase
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NoDefaultConstructorTestJob"/> class.
    /// </summary>
    /// <param name="name">A value the scheduler cannot supply.</param>
    public NoDefaultConstructorTestJob( string name )
    {
        Name = name;
    }

    /// <summary>
    /// The value from the constructor.
    /// </summary>
    public string Name { get; }

    /// <inheritdoc/>
    public override string GetAgentInstructions()
    {
        return "This text must never be returned.";
    }
}
