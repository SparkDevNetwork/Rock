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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Rock.AI.Agent.Mcp;

namespace Rock.AI.Agent.Tests;

/// <summary>
/// Tests that the AI agent services can be resolved after they are registered.
/// </summary>
[TestClass]
public class ConfigureAgentServicesTests
{
    [TestMethod]
    public void ConfigureServices_RegistersTextProcessingServiceAsSingleton()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();

        var service = provider.GetRequiredService<TextProcessingService>();

        Assert.IsInstanceOfType<TextProcessingServiceImplementation>( service );
        Assert.AreSame( service, scope.ServiceProvider.GetRequiredService<TextProcessingService>() );
    }

    [TestMethod]
    public void ConfigureServices_RegistersMcpServerAsSingleton()
    {
        using var provider = CreateProvider();
        using var scope = provider.CreateScope();

        var service = provider.GetRequiredService<IMcpServer>();

        Assert.IsInstanceOfType<McpServer>( service );
        Assert.AreSame( service, scope.ServiceProvider.GetRequiredService<IMcpServer>() );
    }

    [TestMethod]
    public void ConfigureServices_RegistersChatAgentBuilderPerScope()
    {
        using var provider = CreateProvider();
        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();

        var service = firstScope.ServiceProvider.GetRequiredService<ChatAgentBuilder>();

        Assert.IsInstanceOfType<ChatAgentBuilderImplementation>( service );
        Assert.AreSame( service, firstScope.ServiceProvider.GetRequiredService<ChatAgentBuilder>() );
        Assert.AreNotSame( service, secondScope.ServiceProvider.GetRequiredService<ChatAgentBuilder>() );
    }

    /// <summary>
    /// Creates a service provider that has only the AI agent services.
    /// </summary>
    /// <returns>The service provider.</returns>
    private static ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();

        ConfigureAgentServices.ConfigureServices( services );

        return services.BuildServiceProvider( validateScopes: true );
    }
}
