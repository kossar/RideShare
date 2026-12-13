using FluentAssertions;
using NetArchTest.Rules;
using RideShare.API.Controllers;
using RideShare.Application;
using RideShare.Domain.Common;
using RideShare.Infrastructure.Persistence;
using Xunit;

namespace RideShare.ArchitectureTests;

public class ArchitectureTests
{
    private const string DomainNamespace = "RideShare.Domain";
    private const string ApplicationNamespace = "RideShare.Application";
    private const string InfrastructureNamespace = "RideShare.Infrastructure";
    private const string ApiNamespace = "RideShare.API";

    // Ratchet allowlists for pre-existing controller/hub boundary violations.
    // New offenders fail immediately; remove entries here as follow-up refactors land.
    private static readonly string[] IdentityRatchetAllowlist =
    [
        // Injects UserManager<User> directly for user moderation actions.
        $"{ApiNamespace}.Controllers.AdminController"
    ];

    private static readonly string[] ApplicationInterfacesRatchetAllowlist =
    [
        // Injects IGeocodingService directly instead of an Application service.
        $"{ApiNamespace}.Controllers.LocationsController",
        // Injects IUnitOfWork directly to verify participant membership on hub join.
        $"{ApiNamespace}.Hubs.RidesHub",
        // Implements IRealtimeSessionRevoker inside RideShare.API.Hubs.
        $"{ApiNamespace}.Hubs.SignalRConnectionRegistry"
    ];

    private static readonly string[] ConfigurationRatchetAllowlist =
    [
        // Reads Frontend:BaseUrl / Cors:AllowedOrigins from IConfiguration directly.
        $"{ApiNamespace}.Controllers.TransportsController"
    ];

    private static readonly string[] DomainEntitiesRatchetAllowlist = [];

    [Fact]
    public void Domain_Should_Not_Depend_On_Outer_Layers_Or_EfCore()
    {
        var result = Types
            .InAssembly(typeof(DomainEntity).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                ApplicationNamespace,
                InfrastructureNamespace,
                ApiNamespace,
                "Microsoft.EntityFrameworkCore")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            $"Domain must have zero outward dependencies. Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void Application_Should_Not_Depend_On_Infrastructure_Api_Or_EfCore()
    {
        var result = Types
            .InAssembly(typeof(DependencyInjection).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                InfrastructureNamespace,
                ApiNamespace,
                "Microsoft.EntityFrameworkCore",
                "Microsoft.AspNetCore")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            $"Application must not depend on Infrastructure, API, EF Core, or ASP.NET Core. Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void Infrastructure_Should_Not_Depend_On_Api()
    {
        var result = Types
            .InAssembly(typeof(AppDbContext).Assembly)
            .ShouldNot()
            .HaveDependencyOn(ApiNamespace)
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            $"Infrastructure must not depend on API. Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void Api_Controllers_Should_Not_Depend_On_Infrastructure_Or_EfCore()
    {
        var result = Types
            .InAssembly(typeof(LocationsController).Assembly)
            .That()
            .ResideInNamespaceStartingWith($"{ApiNamespace}.Controllers")
            .Or()
            .ResideInNamespaceStartingWith($"{ApiNamespace}.Hubs")
            .ShouldNot()
            .HaveDependencyOnAny(
                InfrastructureNamespace,
                "Microsoft.EntityFrameworkCore")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            $"API controllers and hubs must go through Application services rather than accessing Infrastructure or EF Core directly. Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void Api_Controllers_And_Hubs_Should_Not_Depend_On_Identity()
    {
        AssertControllersAndHubsDoNotDependOn(
            "Microsoft.AspNetCore.Identity",
            IdentityRatchetAllowlist,
            "API controllers and hubs must delegate identity operations to Application services rather than injecting UserManager/SignInManager.");
    }

    [Fact]
    public void Api_Controllers_And_Hubs_Should_Not_Depend_On_Application_Interfaces()
    {
        AssertControllersAndHubsDoNotDependOn(
            $"{ApplicationNamespace}.Interfaces",
            ApplicationInterfacesRatchetAllowlist,
            "API controllers and hubs must invoke Application services rather than injecting repositories or IUnitOfWork directly.");
    }

    [Fact]
    public void Api_Controllers_And_Hubs_Should_Not_Depend_On_Configuration()
    {
        AssertControllersAndHubsDoNotDependOn(
            "Microsoft.Extensions.Configuration",
            ConfigurationRatchetAllowlist,
            "API controllers and hubs must receive typed options or Application service results rather than reading IConfiguration directly.");
    }

    [Fact]
    public void Api_Controllers_And_Hubs_Should_Not_Depend_On_Domain_Entities()
    {
        AssertControllersAndHubsDoNotDependOn(
            $"{DomainNamespace}.Entities",
            DomainEntitiesRatchetAllowlist,
            "API controllers and hubs must work with Application DTOs rather than constructing or mutating Domain entities directly.");
    }

    [Fact]
    public void Solution_Should_Not_Reference_AutoMapper()
    {
        var assemblies = new[]
        {
            typeof(DomainEntity).Assembly,
            typeof(DependencyInjection).Assembly,
            typeof(AppDbContext).Assembly,
            typeof(LocationsController).Assembly
        };

        foreach (var assembly in assemblies)
        {
            var result = Types
                .InAssembly(assembly)
                .ShouldNot()
                .HaveDependencyOn("AutoMapper")
                .GetResult();

            result.IsSuccessful.Should().BeTrue(
                $"{assembly.GetName().Name} should not depend on AutoMapper.");
        }
    }

    private static void AssertControllersAndHubsDoNotDependOn(
        string forbiddenNamespace,
        IReadOnlyCollection<string> ratchetAllowlist,
        string ruleDescription)
    {
        var result = Types
            .InAssembly(typeof(LocationsController).Assembly)
            .That()
            .ResideInNamespaceStartingWith($"{ApiNamespace}.Controllers")
            .Or()
            .ResideInNamespaceStartingWith($"{ApiNamespace}.Hubs")
            .ShouldNot()
            .HaveDependencyOn(forbiddenNamespace)
            .GetResult();

        var failingTypes = (result.FailingTypeNames ?? Array.Empty<string>())
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        var unexpectedViolations = failingTypes
            .Except(ratchetAllowlist, StringComparer.Ordinal)
            .ToArray();

        unexpectedViolations.Should().BeEmpty(
            $"{ruleDescription} Forbidden dependency: {forbiddenNamespace}. " +
            $"New violations: {string.Join(", ", unexpectedViolations)}.");

        var staleAllowlistEntries = ratchetAllowlist
            .Except(failingTypes, StringComparer.Ordinal)
            .ToArray();

        staleAllowlistEntries.Should().BeEmpty(
            $"Ratchet allowlist entries for {forbiddenNamespace} no longer violate the rule and must be removed: " +
            $"{string.Join(", ", staleAllowlistEntries)}.");
    }
}