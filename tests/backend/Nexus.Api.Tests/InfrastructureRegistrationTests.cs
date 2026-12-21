using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Identity;
using Nexus.Infrastructure;
using Nexus.Infrastructure.Identity;

namespace Nexus.Api.Tests;

public class InfrastructureRegistrationTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void AddInfrastructure_fails_fast_when_the_connection_string_is_missing(string? value)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Nexus"] = value })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddInfrastructure(configuration));

        Assert.Contains("ConnectionStrings:Nexus", exception.Message);
    }

    [Fact]
    public void Identity_and_the_password_maximum_are_registered_once()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Nexus"] = TestDatabase.Unreachable })
            .Build();
        var services = new ServiceCollection();
        services.AddInfrastructure(configuration);

        Assert.Single(services, d => d.ServiceType == typeof(IPasswordValidator<NexusUser>) && d.ImplementationType == typeof(MaximumLengthPasswordValidator));
        Assert.Single(services, d => d.ServiceType == typeof(UserManager<NexusUser>));
    }
}
