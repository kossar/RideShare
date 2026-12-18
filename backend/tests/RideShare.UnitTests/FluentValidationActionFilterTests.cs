using System.Text.Json;
using FluentAssertions;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using RideShare.API.Configuration;
using Xunit;

namespace RideShare.UnitTests;

public class FluentValidationActionFilterTests
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("Email", "email")]
    [InlineData("AvailableSeatCount", "availableSeatCount")]
    [InlineData("InstantBookMinRating", "instantBookMinRating")]
    [InlineData("StartLocation.City", "startLocation.city")]
    [InlineData("StartLocation.Address", "startLocation.address")]
    [InlineData("StopLocations[0].City", "stopLocations[0].city")]
    [InlineData("StopLocations[12].EstimatedOffsetMinutes", "stopLocations[12].estimatedOffsetMinutes")]
    [InlineData("Matrix[0][1].Value", "matrix[0][1].value")]
    [InlineData("[0].City", "[0].city")]
    [InlineData("ID", "id")]
    [InlineData("maxPrice", "maxPrice")]
    [InlineData("sortBy", "sortBy")]
    [InlineData("departureWindows[0]", "departureWindows[0]")]
    [InlineData("status", "status")]
    [InlineData("id", "id")]
    public void NormalizePropertyName_ConvertsSegmentsToCamelCaseAndPreservesIndexesAndEmptyKey(
        string? input,
        string expected)
    {
        FluentValidationActionFilter.NormalizePropertyName(input).Should().Be(expected);
    }

    [Fact]
    public async Task OnActionExecutionAsync_NormalizesErrorKeysToCamelCaseAndPreservesObjectLevelErrors()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IValidator<SamplePayload>, SamplePayloadValidator>();
        var serviceProvider = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = serviceProvider
        };
        httpContext.Request.Path = "/api/v1/sample";
        httpContext.Response.Body = new MemoryStream();

        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var actionArguments = new Dictionary<string, object?>
        {
            ["request"] = new SamplePayload()
        };
        var executingContext = new ActionExecutingContext(
            actionContext,
            filters: [],
            actionArguments,
            controller: new object());

        var nextCalled = false;
        var filter = new FluentValidationActionFilter();

        await filter.OnActionExecutionAsync(
            executingContext,
            () =>
            {
                nextCalled = true;
                return Task.FromResult(new ActionExecutedContext(actionContext, filters: [], controller: new object()));
            });

        nextCalled.Should().BeFalse();
        executingContext.Result.Should().BeOfType<EmptyResult>();
        httpContext.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        httpContext.Response.ContentType.Should().StartWith(ApiProblemDetails.MediaType);

        httpContext.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<ValidationProblemDetails>(
            httpContext.Response.Body,
            JsonOptions);

        problem.Should().NotBeNull();
        problem!.Errors.Should().ContainKey("email");
        problem.Errors["email"].Should().BeEquivalentTo(["Email is required.", "Email format is invalid."]);
        problem.Errors.Should().ContainKey("startLocation.city");
        problem.Errors.Should().ContainKey("stopLocations[0].city");
        problem.Errors.Should().ContainKey("departureWindows[0]");
        problem.Errors.Should().ContainKey("");
        problem.Errors[""].Should().ContainSingle().Which.Should().Be("Object-level rule failed.");

        problem.Errors.Should().NotContainKey("Email");
        problem.Errors.Should().NotContainKey("StartLocation.City");
        problem.Errors.Should().NotContainKey("StopLocations[0].City");
    }

    private sealed class SamplePayload;

    private sealed class SamplePayloadValidator : AbstractValidator<SamplePayload>
    {
        public override Task<ValidationResult> ValidateAsync(
            ValidationContext<SamplePayload> context,
            CancellationToken cancellation = default)
        {
            var failures = new List<ValidationFailure>
            {
                new("Email", "Email is required."),
                new("email", "Email format is invalid."),
                new("StartLocation.City", "City is required."),
                new("StopLocations[0].City", "Stop city is required."),
                new("departureWindows[0]", "Invalid departure window."),
                new("", "Object-level rule failed.")
            };

            return Task.FromResult(new ValidationResult(failures));
        }
    }
}