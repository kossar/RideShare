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
            .ShouldNot()
            .HaveDependencyOnAny(
                InfrastructureNamespace,
                "Microsoft.EntityFrameworkCore")
            .GetResult();

        result.IsSuccessful.Should().BeTrue(
            $"API controllers must go through Application services rather than accessing Infrastructure or EF Core directly. Failing types: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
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
}