using System.Globalization;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RideShare.API.Configuration;
using RideShare.API.Controllers.Identity;
using RideShare.Application.DTOs.Common;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.Services;
using Xunit;

namespace RideShare.UnitTests;

public class ServiceResultAndControllerExtensionsTests
{
    [Fact]
    public void ServiceResult_Types_Expose_No_Public_Constructors_And_Are_Sealed()
    {
        typeof(ServiceResult).IsSealed.Should().BeTrue();
        typeof(ServiceResult).GetConstructors(BindingFlags.Public | BindingFlags.Instance).Should().BeEmpty();

        typeof(ServiceResult<>).IsSealed.Should().BeTrue();
        typeof(ServiceResult<>).GetConstructors(BindingFlags.Public | BindingFlags.Instance).Should().BeEmpty();

        typeof(ApiErrorCode).IsSealed.Should().BeTrue();
        typeof(ApiErrorCode).GetConstructors(BindingFlags.Public | BindingFlags.Instance).Should().BeEmpty();
    }

    [Fact]
    public void ServiceResult_Ok_RequiresNonNullData_AndClearsErrorState()
    {
        var act = () => ServiceResult.Ok<string>(null!);
        act.Should().Throw<ArgumentNullException>();

        var voidResult = ServiceResult.Ok();
        voidResult.IsSuccess.Should().BeTrue();
        voidResult.Outcome.Should().Be(ServiceOutcome.Success);
        voidResult.ErrorMessage.Should().BeNull();
        voidResult.ErrorCode.Should().BeNull();
        voidResult.Errors.Should().BeEmpty();

        var valueResult = ServiceResult.Ok("hello");
        valueResult.IsSuccess.Should().BeTrue();
        valueResult.Outcome.Should().Be(ServiceOutcome.Success);
        valueResult.Data.Should().Be("hello");
        valueResult.ErrorMessage.Should().BeNull();
        valueResult.ErrorCode.Should().BeNull();
        valueResult.Errors.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ServiceResult_Failures_RejectEmptyErrorMessages(string? invalidMessage)
    {
        var voidAct = () => ServiceResult.NotFound(invalidMessage!);
        voidAct.Should().Throw<ArgumentException>();

        var genericAct = () => ServiceResult.BadRequest<string>(invalidMessage!);
        genericAct.Should().Throw<ArgumentException>();

        var multiAct = () => ServiceResult.BadRequest<string>([" ", ""]);
        multiAct.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ServiceResult_MultiErrorBadRequest_TrimsAndPreservesErrors()
    {
        var result = ServiceResult.BadRequest<JwtResponse>(["  First error. ", "", "Second error."]);

        result.IsSuccess.Should().BeFalse();
        result.Outcome.Should().Be(ServiceOutcome.BadRequest);
        result.Data.Should().BeNull();
        result.Errors.Should().Equal("First error.", "Second error.");
        result.ErrorMessage.Should().Be("First error. Second error.");
    }

    [Fact]
    public void ServiceResult_Match_RoutesSuccessAndFailureBranches()
    {
        var voidOk = ServiceResult.Ok();
        voidOk.Match(() => "ok", _ => "fail").Should().Be("ok");

        var voidFail = ServiceResult.Conflict("Already exists.", ApiErrorCode.AlreadyAccepted);
        voidFail.Match(() => "ok", f => $"{f.Outcome}:{f.ErrorCode}").Should().Be("Conflict:already_accepted");

        var valOk = ServiceResult.Ok(42);
        valOk.Match(v => v * 2, _ => -1).Should().Be(84);

        var valFail = ServiceResult.Unauthorized<int>("Denied", ApiErrorCode.InvalidCredentials);
        valFail.Match(v => v.ToString(CultureInfo.InvariantCulture), f => $"{f.Outcome}:{f.ErrorCode}").Should().Be("Unauthorized:invalid_credentials");
    }

    [Fact]
    public void ApiErrorCodes_ContainsCentralizedTransportTransitionCodes()
    {
        ApiErrorCodes.AlreadyAccepted.Should().Be("already_accepted");
        ApiErrorCodes.AlreadyDeclined.Should().Be("already_declined");
        ApiErrorCodes.AlreadyCancelled.Should().Be("already_cancelled");
        ApiErrorCodes.AlreadyCompleted.Should().Be("already_completed");
        ApiErrorCodes.AlreadyNoShow.Should().Be("already_no_show");

        ApiErrorCode.AlreadyAccepted.Value.Should().Be(ApiErrorCodes.AlreadyAccepted);
        ApiErrorCode.AlreadyDeclined.Value.Should().Be(ApiErrorCodes.AlreadyDeclined);
        ApiErrorCode.AlreadyCancelled.Value.Should().Be(ApiErrorCodes.AlreadyCancelled);
        ApiErrorCode.AlreadyCompleted.Value.Should().Be(ApiErrorCodes.AlreadyCompleted);
        ApiErrorCode.AlreadyNoShow.Value.Should().Be(ApiErrorCodes.AlreadyNoShow);
    }

    [Fact]
    public void ControllerProblemExtensions_ToActionResult_MapsSuccessAndAllFailureOutcomes()
    {
        var controller = CreateController();

        var okResult = controller.ToActionResult(ServiceResult.Ok("payload"));
        var okObject = okResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okObject.Value.Should().Be("payload");

        AssertProblemStatus(controller.ToActionResult(ServiceResult.Unauthorized<string>("Auth needed", ApiErrorCode.InvalidCredentials)).Result!, 401, ApiErrorCodes.InvalidCredentials);
        AssertProblemStatus(controller.ToActionResult(ServiceResult.LockedOut<string>("Locked", ApiErrorCode.AccountLocked)).Result!, 423, ApiErrorCodes.AccountLocked);
        AssertProblemStatus(controller.ToActionResult(ServiceResult.Forbidden<string>("No access", ApiErrorCode.NoShowCooldown)).Result!, 403, ApiErrorCodes.NoShowCooldown);
        AssertProblemStatus(controller.ToActionResult(ServiceResult.NotFound<string>("Missing")).Result!, 404, ApiErrorCodes.NotFound);
        AssertProblemStatus(controller.ToActionResult(ServiceResult.Conflict<string>("Duplicate", ApiErrorCode.AlreadyCompleted)).Result!, 409, ApiErrorCodes.AlreadyCompleted);

        var badResult = controller.ToActionResult(ServiceResult.BadRequest<string>(["Err 1", "Err 2"])).Result!;
        var (badStatus, badJson) = ExecuteActionResult(controller.HttpContext, badResult);
        badStatus.Should().Be(400);
        badJson.GetProperty("code").GetString().Should().Be(ApiErrorCodes.BadRequest);
        badJson.GetProperty("errors").GetProperty("").EnumerateArray().Select(e => e.GetString()).Should().Equal("Err 1", "Err 2");
    }

    [Fact]
    public void ControllerProblemExtensions_ToCreatedAndNoContentAndToProblem_BehaveCorrectly()
    {
        var controller = CreateController();

        var created = controller.ToCreatedActionResult(ServiceResult.Ok("item"));
        var createdObj = created.Result.Should().BeOfType<ObjectResult>().Subject;
        createdObj.StatusCode.Should().Be(StatusCodes.Status201Created);
        createdObj.Value.Should().Be("item");

        var createdAt = controller.ToCreatedActionResult(
            ServiceResult.Ok(new SampleDto(Guid.Parse("11111111-1111-1111-1111-111111111111"))),
            "GetItem",
            dto => new { id = dto.Id });
        var createdAtAction = createdAt.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        createdAtAction.ActionName.Should().Be("GetItem");
        createdAtAction.RouteValues!["id"].Should().Be(Guid.Parse("11111111-1111-1111-1111-111111111111"));

        controller.ToNoContentActionResult(ServiceResult.Ok()).Should().BeOfType<NoContentResult>();
        AssertProblemStatus(controller.ToNoContentActionResult(ServiceResult.NotFound("Missing")), 404, ApiErrorCodes.NotFound);

        var actVoid = () => controller.ToProblemActionResult(ServiceResult.Ok());
        actVoid.Should().Throw<InvalidOperationException>();

        var actGeneric = () => controller.ToProblemActionResult(ServiceResult.Ok("ok"));
        actGeneric.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task AccountController_DeleteProfile_MapsBadRequestTo400_AndRevokeOtherSessions_PropagatesFailure()
    {
        var userId = Guid.NewGuid();
        var stubSessionService = new StubSessionService
        {
            RevokeOtherSessionsResult = ServiceResult.NotFound("User not found.")
        };
        var stubPrivacyService = new StubAccountPrivacyService
        {
            DeleteProfileResult = ServiceResult.BadRequest(["Identity delete failed."])
        };

        var controller = new AccountController(
            new StubAuthService(),
            stubSessionService,
            new StubAccountProfileService(),
            stubPrivacyService)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                    [
                        new Claim(ClaimTypes.NameIdentifier, userId.ToString())
                    ], "Bearer"))
                }
            }
        };

        var deleteAction = await controller.DeleteProfile(CancellationToken.None);
        var (deleteStatus, deleteJson) = ExecuteActionResult(controller.HttpContext, deleteAction);
        deleteStatus.Should().Be(400);
        deleteJson.GetProperty("code").GetString().Should().Be(ApiErrorCodes.BadRequest);

        var revokeAction = await controller.RevokeOtherSessions(CancellationToken.None);
        var (revokeStatus, revokeJson) = ExecuteActionResult(controller.HttpContext, revokeAction);
        revokeStatus.Should().Be(404);
        revokeJson.GetProperty("code").GetString().Should().Be(ApiErrorCodes.NotFound);
    }

    [Fact]
    public void ApiProblemDetails_ResolveExceptionProblem_MapsBadHttpRequestAndMultipartInvalidDataWithoutMasking500()
    {
        var multipartContext = new DefaultHttpContext();
        multipartContext.Request.ContentType = "multipart/form-data; boundary=abc";

        var payloadTooLarge = ApiProblemDetails.ResolveExceptionProblem(
            multipartContext,
            new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge));
        payloadTooLarge.StatusCode.Should().Be(StatusCodes.Status413PayloadTooLarge);
        payloadTooLarge.ErrorCode.Should().Be(ApiErrorCodes.PayloadTooLarge);

        var badRequest = ApiProblemDetails.ResolveExceptionProblem(
            new DefaultHttpContext(),
            new BadHttpRequestException("Unexpected end of request content.", StatusCodes.Status400BadRequest));
        badRequest.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        badRequest.ErrorCode.Should().Be(ApiErrorCodes.BadRequest);

        var multipartLimit = ApiProblemDetails.ResolveExceptionProblem(
            multipartContext,
            new InvalidDataException("Multipart body length limit 10485760 exceeded."));
        multipartLimit.StatusCode.Should().Be(StatusCodes.Status413PayloadTooLarge);
        multipartLimit.ErrorCode.Should().Be(ApiErrorCodes.PayloadTooLarge);

        var malformedMultipart = ApiProblemDetails.ResolveExceptionProblem(
            multipartContext,
            new InvalidDataException("Missing content-type boundary."));
        malformedMultipart.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        malformedMultipart.ErrorCode.Should().Be(ApiErrorCodes.BadRequest);

        var nonMultipartInvalidData = ApiProblemDetails.ResolveExceptionProblem(
            new DefaultHttpContext(),
            new InvalidDataException("Internal corrupt stream."));
        nonMultipartInvalidData.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        nonMultipartInvalidData.ErrorCode.Should().Be(ApiErrorCodes.InternalError);

        var unexpected = ApiProblemDetails.ResolveExceptionProblem(
            multipartContext,
            new InvalidOperationException("Internal failure"));
        unexpected.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        unexpected.ErrorCode.Should().Be(ApiErrorCodes.InternalError);
    }

    private static TestController CreateController() =>
        new()
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext()
            }
        };

    private static void AssertProblemStatus(ActionResult result, int expectedStatus, string expectedCode)
    {
        var (status, json) = ExecuteActionResult(new DefaultHttpContext(), result);
        status.Should().Be(expectedStatus);
        json.GetProperty("status").GetInt32().Should().Be(expectedStatus);
        json.GetProperty("code").GetString().Should().Be(expectedCode);
    }

    private static (int StatusCode, JsonElement Body) ExecuteActionResult(HttpContext httpContext, IActionResult actionResult)
    {
        using var ms = new MemoryStream();
        httpContext.Response.Body = ms;
        actionResult.ExecuteResultAsync(new ActionContext
        {
            HttpContext = httpContext
        }).GetAwaiter().GetResult();

        ms.Position = 0;
        using var doc = JsonDocument.Parse(ms);
        return (httpContext.Response.StatusCode, doc.RootElement.Clone());
    }

    private sealed record SampleDto(Guid Id);

    private sealed class TestController : ControllerBase;

    private sealed class StubAuthService : IAuthService
    {
        public Task<ServiceResult<JwtResponse>> LoginAsync(Login dto, string? userAgent = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<JwtResponse>> RegisterAsync(Register dto, string? userAgent = null, string? fallbackLocale = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<JwtResponse>> RefreshAsync(RefreshTokenRequest dto, string? userAgent = null, string? idempotencyKey = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<Message>> ForgotPasswordAsync(ForgotPasswordRequest dto, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<Message>> ResetPasswordAsync(ResetPasswordRequest dto, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<Message>> ConfirmEmailAsync(ConfirmEmailRequest dto, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<Message>> ResendConfirmationEmailAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubSessionService : ISessionService
    {
        public ServiceResult RevokeOtherSessionsResult { get; set; } = ServiceResult.Ok();

        public Task<ServiceResult> LogoutAsync(LogoutRequest? dto, Guid? authenticatedUserId, Guid? authenticatedSessionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<PagedResult<SessionModel>>> GetSessionsAsync(Guid userId, Guid? currentSessionId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> RevokeSessionAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> RevokeOtherSessionsAsync(Guid userId, Guid? currentSessionId, CancellationToken cancellationToken = default) => Task.FromResult(RevokeOtherSessionsResult);
        public Task<JwtResponse> CreateSessionAsync(Guid userId, string deviceName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubAccountProfileService : IAccountProfileService
    {
        public Task<ServiceResult<UserProfile>> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<UserProfile>> UpdateProfileAsync(Guid userId, UpdateProfileRequest dto, string? userAgent = null, Guid? currentSessionId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<JwtResponse>> ChangePasswordAsync(Guid userId, ChangePasswordRequest dto, string? userAgent = null, Guid? currentSessionId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<AvatarResponse>> UploadAvatarAsync(Guid userId, Stream? content, long length, string? contentType, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> DeleteAvatarAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class StubAccountPrivacyService : IAccountPrivacyService
    {
        public ServiceResult DeleteProfileResult { get; set; } = ServiceResult.Ok();

        public Task<ServiceResult<AccountDataExportModel>> ExportDataAsync(Guid userId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> DeleteProfileAsync(Guid userId, CancellationToken cancellationToken = default) => Task.FromResult(DeleteProfileResult);
    }

    private sealed class StubUserBlockService : IUserBlockService
    {
        public Task<PagedResult<BlockedUserModel>> GetBlocksAsync(Guid blockerId, int page = 1, int pageSize = 20, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult<BlockedUserModel>> BlockUserAsync(Guid blockerId, CreateUserBlockRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ServiceResult> UnblockUserAsync(Guid blockerId, Guid blockedUserId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}