using System.Reflection;
using FluentAssertions;
using RideShare.Application.Common;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Identity;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.Transport;
using RideShare.Application.DTOs.TransportNeed;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Validators;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class ValidatorTests
{
    [Fact]
    public void LoginValidator_AcceptsValidAndRejectsMissingFields()
    {
        var validator = new LoginValidator();

        validator.Validate(new Login { Email = "a@b.ee", Password = "secret" }).IsValid.Should().BeTrue();
        validator.Validate(new Login { Email = "", Password = "" }).IsValid.Should().BeFalse();
        validator.Validate(new Login { Email = new string('a', 129), Password = "secret" }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void LoginValidator_EnforcesPasswordMaximumLengthOf128()
    {
        var validator = new LoginValidator();

        validator.Validate(new Login { Email = "a@b.ee", Password = new string('p', 128) }).IsValid.Should().BeTrue();

        var overLimitResult = validator.Validate(new Login { Email = "a@b.ee", Password = new string('p', 129) });
        overLimitResult.IsValid.Should().BeFalse();
        overLimitResult.Errors.Should().Contain(e =>
            e.PropertyName == nameof(Login.Password) &&
            e.ErrorCode == "MaximumLengthValidator");
    }

    [Fact]
    public void RegisterValidator_EnforcesEmailNamesPasswordAndConfirmation()
    {
        var validator = new RegisterValidator();

        var valid = new Register
        {
            Email = "user@rideshare.ee",
            FirstName = "Ott",
            LastName = "Kossar",
            Password = "Password1",
            PasswordConfirmation = "Password1"
        };
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.Email = "not-an-email";
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.Email = "user@rideshare.ee";
        valid.Password = "short";
        valid.PasswordConfirmation = "short";
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.Password = "Password1";
        valid.PasswordConfirmation = "Mismatch1";
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.PasswordConfirmation = "Password1";
        valid.PhoneNumber = "+372 5551 2345";
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.PhoneNumber = new string('9', 65);
        validator.Validate(valid).IsValid.Should().BeFalse();
    }

    [Fact]
    public void RegisterValidator_EnforcesPasswordAndConfirmationMaximumLengthOf128()
    {
        var validator = new RegisterValidator();
        var maxPassword = "P1" + new string('a', 126);
        var overMaxPassword = "P1" + new string('a', 127);

        var atLimit = new Register
        {
            Email = "user@rideshare.ee",
            FirstName = "Ott",
            LastName = "Kossar",
            Password = maxPassword,
            PasswordConfirmation = maxPassword
        };
        validator.Validate(atLimit).IsValid.Should().BeTrue();

        var bothOverLimit = new Register
        {
            Email = "user@rideshare.ee",
            FirstName = "Ott",
            LastName = "Kossar",
            Password = overMaxPassword,
            PasswordConfirmation = overMaxPassword
        };
        var bothOverResult = validator.Validate(bothOverLimit);
        bothOverResult.IsValid.Should().BeFalse();
        bothOverResult.Errors.Should().Contain(e =>
            e.PropertyName == nameof(Register.Password) &&
            e.ErrorCode == "MaximumLengthValidator");
        bothOverResult.Errors.Should().Contain(e =>
            e.PropertyName == nameof(Register.PasswordConfirmation) &&
            e.ErrorCode == "MaximumLengthValidator");

        var confirmationOnlyOverLimit = new Register
        {
            Email = "user@rideshare.ee",
            FirstName = "Ott",
            LastName = "Kossar",
            Password = "Password1",
            PasswordConfirmation = overMaxPassword
        };
        var confirmationOnlyResult = validator.Validate(confirmationOnlyOverLimit);
        confirmationOnlyResult.IsValid.Should().BeFalse();
        confirmationOnlyResult.Errors.Should().Contain(e =>
            e.PropertyName == nameof(Register.PasswordConfirmation) &&
            e.ErrorCode == "MaximumLengthValidator");
    }

    [Fact]
    public void UpdateProfileRequestValidator_EnforcesRequiredEmailAndMaxLengths()
    {
        var validator = new UpdateProfileRequestValidator();

        var valid = new UpdateProfileRequest
        {
            FirstName = "Mari",
            LastName = "Tamm",
            Email = "mari@rideshare.ee",
            PhoneNumber = "+372 5550 0000"
        };
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.FirstName = "";
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.FirstName = "Mari";
        valid.Email = "not-an-email";
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.Email = "mari@rideshare.ee";
        valid.PhoneNumber = new string('1', 65);
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.PhoneNumber = "+372 5550 0000";
        valid.DeviceName = new string('d', 256);
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.DeviceName = new string('d', 257);
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.DeviceName = null;
        valid.CurrentPassword = new string('p', 128);
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.CurrentPassword = new string('p', 129);
        var overlongPwdResult = validator.Validate(valid);
        overlongPwdResult.IsValid.Should().BeFalse();
        overlongPwdResult.Errors.Should().Contain(e =>
            e.PropertyName == nameof(UpdateProfileRequest.CurrentPassword) &&
            e.ErrorCode == "MaximumLengthValidator");
    }

    [Fact]
    public void ForgotAndResetPasswordValidators_EnforceEmailTokenAndPasswordRules()
    {
        var forgotValidator = new ForgotPasswordRequestValidator();
        forgotValidator.Validate(new ForgotPasswordRequest { Email = "user@rideshare.ee" }).IsValid.Should().BeTrue();
        forgotValidator.Validate(new ForgotPasswordRequest { Email = "" }).IsValid.Should().BeFalse();
        forgotValidator.Validate(new ForgotPasswordRequest { Email = "invalid-email" }).IsValid.Should().BeFalse();

        var resetValidator = new ResetPasswordRequestValidator();
        var validReset = new ResetPasswordRequest
        {
            Email = "user@rideshare.ee",
            Token = "valid-token",
            NewPassword = "NewPassword2!",
            ConfirmNewPassword = "NewPassword2!"
        };
        resetValidator.Validate(validReset).IsValid.Should().BeTrue();

        validReset.Token = "";
        resetValidator.Validate(validReset).IsValid.Should().BeFalse();

        validReset.Token = "valid-token";
        validReset.NewPassword = "short";
        validReset.ConfirmNewPassword = "short";
        resetValidator.Validate(validReset).IsValid.Should().BeFalse();

        validReset.NewPassword = "NewPassword2!";
        validReset.ConfirmNewPassword = "Mismatch3!";
        resetValidator.Validate(validReset).IsValid.Should().BeFalse();

        var confirmValidator = new ConfirmEmailRequestValidator();
        confirmValidator.Validate(new ConfirmEmailRequest { Email = "user@rideshare.ee", Token = "token-123" }).IsValid.Should().BeTrue();
        confirmValidator.Validate(new ConfirmEmailRequest { Email = "", Token = "token-123" }).IsValid.Should().BeFalse();
        confirmValidator.Validate(new ConfirmEmailRequest { Email = "not-an-email", Token = "token-123" }).IsValid.Should().BeFalse();
        confirmValidator.Validate(new ConfirmEmailRequest { Email = "user@rideshare.ee", Token = "" }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void TransportMatchValidators_EnforceSeatsPriceAndVehicle()
    {
        var offerValidator = new OfferForNeedRequestValidator();
        var validOffer = new OfferForNeedRequest
        {
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 12m
        };
        offerValidator.Validate(validOffer).IsValid.Should().BeTrue();

        validOffer.AvailableSeatCount = 0;
        offerValidator.Validate(validOffer).IsValid.Should().BeFalse();

        validOffer.AvailableSeatCount = 3;
        validOffer.Vehicle = null!;
        offerValidator.Validate(validOffer).IsValid.Should().BeFalse();

        // ExistingOfferId mode validation
        offerValidator.Validate(new OfferForNeedRequest
        {
            ExistingOfferId = Guid.NewGuid()
        }).IsValid.Should().BeTrue();

        offerValidator.Validate(new OfferForNeedRequest
        {
            ExistingOfferId = Guid.Empty
        }).IsValid.Should().BeFalse();

        offerValidator.Validate(new OfferForNeedRequest
        {
            ExistingOfferId = Guid.NewGuid(),
            VehicleId = Guid.NewGuid()
        }).IsValid.Should().BeFalse();

        offerValidator.Validate(new OfferForNeedRequest
        {
            ExistingOfferId = Guid.NewGuid(),
            Vehicle = new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "123ABC" }
        }).IsValid.Should().BeFalse();

        var sameStopId = Guid.NewGuid();
        offerValidator.Validate(new OfferForNeedRequest
        {
            ExistingOfferId = Guid.NewGuid(),
            PickupStopId = sameStopId,
            DropoffStopId = sameStopId
        }).IsValid.Should().BeFalse();

        offerValidator.Validate(new OfferForNeedRequest
        {
            VehicleId = Guid.NewGuid(),
            AvailableSeatCount = 2,
            Price = 10m,
            PickupStopId = Guid.NewGuid()
        }).IsValid.Should().BeFalse();

        var requestValidator = new RequestForOfferRequestValidator();
        requestValidator.Validate(new RequestForOfferRequest { PersonCount = 2, Price = 10m }).IsValid.Should().BeTrue();
        requestValidator.Validate(new RequestForOfferRequest { PersonCount = 0 }).IsValid.Should().BeFalse();
        requestValidator.Validate(new RequestForOfferRequest { PersonCount = 1, Price = -5m }).IsValid.Should().BeFalse();

        var updateRequestValidator = new UpdateTransportRequestValidator();
        updateRequestValidator.Validate(new UpdateTransportRequest { PersonCount = 2, Price = 15m, Description = "Near gate" }).IsValid.Should().BeTrue();
        updateRequestValidator.Validate(new UpdateTransportRequest { PersonCount = 0 }).IsValid.Should().BeFalse();
        updateRequestValidator.Validate(new UpdateTransportRequest { PersonCount = 51 }).IsValid.Should().BeFalse();
        updateRequestValidator.Validate(new UpdateTransportRequest { PersonCount = 1, Price = -1m }).IsValid.Should().BeFalse();
        updateRequestValidator.Validate(new UpdateTransportRequest { PersonCount = 1, Description = new string('x', 513) }).IsValid.Should().BeFalse();

        var cancelValidator = new CancelTransportRequestValidator();
        cancelValidator.Validate(new CancelTransportRequest()).IsValid.Should().BeTrue();
        cancelValidator.Validate(new CancelTransportRequest { Reason = null }).IsValid.Should().BeTrue();
        cancelValidator.Validate(new CancelTransportRequest { Reason = "" }).IsValid.Should().BeTrue();
        cancelValidator.Validate(new CancelTransportRequest { Reason = new string('x', 300) }).IsValid.Should().BeTrue();
        cancelValidator.Validate(new CancelTransportRequest { Reason = new string('x', 301) }).IsValid.Should().BeFalse();

        var noShowValidator = new ReportNoShowRequestValidator();
        noShowValidator.Validate(new ReportNoShowRequest()).IsValid.Should().BeTrue();
        noShowValidator.Validate(new ReportNoShowRequest { Reason = null }).IsValid.Should().BeTrue();
        noShowValidator.Validate(new ReportNoShowRequest { Reason = "" }).IsValid.Should().BeTrue();
        noShowValidator.Validate(new ReportNoShowRequest { Reason = new string('x', 300) }).IsValid.Should().BeTrue();
        noShowValidator.Validate(new ReportNoShowRequest { Reason = new string('x', 301) }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void AdFilterParamsValidator_RejectsInvalidRangesAndBounds()
    {
        var validator = new AdFilterParamsValidator();
        validator.Validate(new AdFilterParams
        {
            OriginCity = "Tallinn",
            DestinationCity = "Tartu",
            MaxPrice = 20m,
            MinSeats = 2,
            FromDate = DateTime.UtcNow.AddDays(1),
            ToDate = DateTime.UtcNow.AddDays(2)
        }).IsValid.Should().BeTrue();

        validator.Validate(new AdFilterParams { MaxPrice = -1m }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { MinSeats = 0 }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { OriginCity = new string('a', 129) }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams
        {
            FromDate = DateTime.UtcNow.AddDays(5),
            ToDate = DateTime.UtcNow.AddDays(2)
        }).IsValid.Should().BeFalse();

        validator.Validate(new AdFilterParams { LuggageSize = "Medium" }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { LuggageSize = "small" }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { LuggageSize = "ExtraLarge" }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { LuggageSize = "1" }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void TransportValidators_SupportSavedResourceIdsAndEnforceRecurrenceLimit()
    {
        var offerValidator = new CreateUpdateTransportOfferModelValidator();
        var savedOffer = new CreateUpdateTransportOfferModel
        {
            StartLocationId = Guid.NewGuid(),
            DestinationLocationId = Guid.NewGuid(),
            VehicleId = Guid.NewGuid(),
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1),
            RecurrenceDates = Enumerable.Range(2, 11).Select(d => DateTime.UtcNow.AddDays(d)).ToList()
        };
        offerValidator.Validate(savedOffer).IsValid.Should().BeTrue();

        // 12 additional dates (13 total) exceeds the cap
        savedOffer.RecurrenceDates.Add(DateTime.UtcNow.AddDays(20));
        offerValidator.Validate(savedOffer).IsValid.Should().BeFalse();

        // Nested location/vehicle still validated when non-null even if *Id is set (PUT safety)
        savedOffer.RecurrenceDates = null;
        savedOffer.Vehicle = new CreateUpdateVehicleModel { Number = "" };
        offerValidator.Validate(savedOffer).IsValid.Should().BeFalse();
    }

    [Fact]
    public void CreateUpdateLocationModelValidator_EnforcesRequiredAndMaxLengths()
    {
        var validator = new CreateUpdateLocationModelValidator();

        var valid = new CreateUpdateLocationModel
        {
            Country = "Estonia",
            City = "Tallinn",
            Address = "Viru 1"
        };
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.Country = "";
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.Country = "Estonia";
        valid.Description = new string('x', 513);
        validator.Validate(valid).IsValid.Should().BeFalse();
    }

    [Fact]
    public void VehicleValidators_EnforceNumberRequiredAndMaxLengths()
    {
        var createValidator = new CreateUpdateVehicleModelValidator();
        var updateValidator = new UpdateVehicleRequestValidator();

        createValidator.Validate(new CreateUpdateVehicleModel { Make = "Audi", Model = "A4", Number = "123ABC" }).IsValid.Should().BeTrue();
        createValidator.Validate(new CreateUpdateVehicleModel { Number = "" }).IsValid.Should().BeFalse();
        createValidator.Validate(new CreateUpdateVehicleModel { Number = new string('1', 33) }).IsValid.Should().BeFalse();

        updateValidator.Validate(new UpdateVehicleRequest { Id = Guid.NewGuid(), Number = "123ABC" }).IsValid.Should().BeTrue();
        updateValidator.Validate(new UpdateVehicleRequest { Id = Guid.NewGuid(), Number = "" }).IsValid.Should().BeFalse();
        updateValidator.Validate(new UpdateVehicleRequest { Number = "123ABC" }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void TransportNeedValidators_EnforcePositivePersonCountNonNegativePriceAndLocations()
    {
        var validator = new CreateUpdateTransportNeedModelValidator();
        var valid = new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            PersonCount = 2,
            Price = 15m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.PersonCount = 0;
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.PersonCount = 2;
        valid.Price = -1m;
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.Price = 10m;
        valid.StartLocation = null!;
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" };
        valid.LuggageSize = nameof(ELuggageSize.Large);
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.LuggageSize = "InvalidSize";
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.LuggageSize = "2";
        validator.Validate(valid).IsValid.Should().BeFalse();
    }

    [Fact]
    public void TransportOfferValidator_EnforcesSeatsPriceVehicleAndLocations()
    {
        var validator = new CreateUpdateTransportOfferModelValidator();
        var valid = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "XC60", Number = "777AAA" },
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.AvailableSeatCount = 0;
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.AvailableSeatCount = 3;
        valid.Vehicle = null!;
        validator.Validate(valid).IsValid.Should().BeFalse();

        valid.Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "XC60", Number = "777AAA" };
        valid.LuggageSize = nameof(ELuggageSize.Small);
        validator.Validate(valid).IsValid.Should().BeTrue();

        valid.LuggageSize = "Oversized";
        validator.Validate(valid).IsValid.Should().BeFalse();
    }

    [Fact]
    public void AdFilterParamsValidator_ValidatesSortByAllowlist()
    {
        var validator = new AdFilterParamsValidator();

        foreach (var allowed in AdFilterParams.AllowedSortByValues)
        {
            validator.Validate(new AdFilterParams { SortBy = allowed }).IsValid.Should().BeTrue();
            validator.Validate(new AdFilterParams { SortBy = allowed.ToUpperInvariant() }).IsValid.Should().BeTrue();
        }

        validator.Validate(new AdFilterParams { SortBy = null }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { SortBy = "invalidSort" }).IsValid.Should().BeFalse();

        validator.Validate(new AdFilterParams { MinRating = 1.0 }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { MinRating = 4.5 }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { MinRating = 5.0 }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { MinRating = 0.9 }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { MinRating = 5.1 }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { MinRating = double.NaN }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { MinRating = double.PositiveInfinity }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { VerifiedEmailOnly = true }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void AdFilterParamsValidator_ValidatesDepartureWindowsAndUtcOffsetMinutes()
    {
        var validator = new AdFilterParamsValidator();

        validator.Validate(new AdFilterParams
        {
            DepartureWindows = ["Night", "Morning", "Afternoon", "Evening"],
            UtcOffsetMinutes = 0
        }).IsValid.Should().BeTrue();

        validator.Validate(new AdFilterParams
        {
            DepartureWindows = ["morning", "EVENING"],
            UtcOffsetMinutes = -720
        }).IsValid.Should().BeTrue();

        validator.Validate(new AdFilterParams
        {
            DepartureWindows = ["Morning"],
            UtcOffsetMinutes = 840
        }).IsValid.Should().BeTrue();

        validator.Validate(new AdFilterParams
        {
            DepartureWindows = [],
            UtcOffsetMinutes = 120
        }).IsValid.Should().BeTrue();

        validator.Validate(new AdFilterParams { DepartureWindows = ["Midnight"] }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { DepartureWindows = [""] }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { DepartureWindows = ["1"] }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { DepartureWindows = ["Morning", "Invalid"] }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { UtcOffsetMinutes = -721 }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { UtcOffsetMinutes = 841 }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void UpdateTransportNeedAndOfferValidators_EnforceSameRulesWithoutCreateOnlyFields()
    {
        var needValidator = new UpdateTransportNeedRequestValidator();
        var validNeed = new UpdateTransportNeedRequest
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            PersonCount = 2,
            Price = 15m,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        needValidator.Validate(validNeed).IsValid.Should().BeTrue();

        validNeed.PersonCount = 0;
        needValidator.Validate(validNeed).IsValid.Should().BeFalse();

        var offerValidator = new UpdateTransportOfferRequestValidator();
        var validOffer = new UpdateTransportOfferRequest
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "A" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "B" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Volvo", Model = "XC60", Number = "777AAA" },
            AvailableSeatCount = 3,
            Price = 20m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        offerValidator.Validate(validOffer).IsValid.Should().BeTrue();

        validOffer.AvailableSeatCount = 0;
        offerValidator.Validate(validOffer).IsValid.Should().BeFalse();
    }

    [Fact]
    public void TransportOfferValidator_EnforcesInstantBookMinRatingBounds()
    {
        var validator = new CreateUpdateTransportOfferModelValidator();
        var baseModel = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Riia 1" },
            Vehicle = new CreateUpdateVehicleModel { Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 15m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2),
            InstantBookEnabled = true,
            InstantBookVerifiedOnly = true,
            InstantBookMinRating = 4.5m
        };

        validator.Validate(baseModel).IsValid.Should().BeTrue();

        baseModel.InstantBookMinRating = 1.0m;
        validator.Validate(baseModel).IsValid.Should().BeTrue();

        baseModel.InstantBookMinRating = 5.0m;
        validator.Validate(baseModel).IsValid.Should().BeTrue();

        baseModel.InstantBookMinRating = 0.9m;
        validator.Validate(baseModel).IsValid.Should().BeFalse();

        baseModel.InstantBookMinRating = 5.1m;
        validator.Validate(baseModel).IsValid.Should().BeFalse();
    }

    [Fact]
    public void VehicleValidators_EnforceColorMaxLengthAndDefaultSeatCountBounds()
    {
        var createValidator = new CreateUpdateVehicleModelValidator();
        var updateValidator = new UpdateVehicleRequestValidator();

        var validCreate = new CreateUpdateVehicleModel
        {
            Make = "Skoda",
            Model = "Octavia",
            Color = new string('B', 64),
            DefaultSeatCount = 4,
            Number = "123ABC"
        };
        createValidator.Validate(validCreate).IsValid.Should().BeTrue();

        createValidator.Validate(new CreateUpdateVehicleModel
        {
            Number = "123ABC",
            Color = null,
            DefaultSeatCount = null
        }).IsValid.Should().BeTrue();

        createValidator.Validate(new CreateUpdateVehicleModel
        {
            Number = "123ABC",
            Color = new string('B', 65)
        }).IsValid.Should().BeFalse();

        createValidator.Validate(new CreateUpdateVehicleModel
        {
            Number = "123ABC",
            DefaultSeatCount = 0
        }).IsValid.Should().BeFalse();

        createValidator.Validate(new CreateUpdateVehicleModel
        {
            Number = "123ABC",
            DefaultSeatCount = 51
        }).IsValid.Should().BeFalse();

        updateValidator.Validate(new UpdateVehicleRequest
        {
            Make = "Volvo",
            Model = "V60",
            Color = "Silver",
            DefaultSeatCount = 50,
            Number = "555VOL"
        }).IsValid.Should().BeTrue();

        updateValidator.Validate(new UpdateVehicleRequest
        {
            Number = "555VOL",
            DefaultSeatCount = 0
        }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void TransportOfferAndNeedValidators_RejectIdenticalStartAndDestinationLocations()
    {
        var offerValidator = new CreateUpdateTransportOfferModelValidator();
        var updateOfferValidator = new UpdateTransportOfferRequestValidator();
        var needValidator = new CreateUpdateTransportNeedModelValidator();
        var updateNeedValidator = new UpdateTransportNeedRequestValidator();
        var sharedId = Guid.NewGuid();

        // 1. Identical saved location IDs
        var sameIdOffer = new CreateUpdateTransportOfferModel
        {
            StartLocationId = sharedId,
            DestinationLocationId = sharedId,
            VehicleId = Guid.NewGuid(),
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        offerValidator.Validate(sameIdOffer).IsValid.Should().BeFalse();

        var sameIdNeed = new CreateUpdateTransportNeedModel
        {
            StartLocationId = sharedId,
            DestinationLocationId = sharedId,
            PersonCount = 1,
            Price = 10m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        needValidator.Validate(sameIdNeed).IsValid.Should().BeFalse();

        // 2. Identical normalized Country/City/Address (case & whitespace insensitive)
        var sameAddressOffer = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = " estonia ", City = " TALLINN ", Address = " viru 1 " },
            Vehicle = new CreateUpdateVehicleModel { Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        offerValidator.Validate(sameAddressOffer).IsValid.Should().BeFalse();

        var sameAddressUpdateOffer = new UpdateTransportOfferRequest
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "estonia", City = "tallinn", Address = "viru 1" },
            Vehicle = new CreateUpdateVehicleModel { Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        updateOfferValidator.Validate(sameAddressUpdateOffer).IsValid.Should().BeFalse();

        var sameAddressNeed = new CreateUpdateTransportNeedModel
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "estonia", City = " tartu ", Address = " raekoja 1 " },
            PersonCount = 1,
            Price = 8m,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        needValidator.Validate(sameAddressNeed).IsValid.Should().BeFalse();

        var sameAddressUpdateNeed = new UpdateTransportNeedRequest
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "estonia", City = "tartu", Address = "raekoja 1" },
            PersonCount = 1,
            Price = 8m,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        updateNeedValidator.Validate(sameAddressUpdateNeed).IsValid.Should().BeFalse();

        // 3. Identical coordinates even if street text differs
        var sameCoordsOffer = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru väljak 1",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru keskus",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            Vehicle = new CreateUpdateVehicleModel { Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 12m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        offerValidator.Validate(sameCoordsOffer).IsValid.Should().BeFalse();

        // 4. Intra-city ride with different addresses and different/null coordinates remains valid
        var intraCityValid = new CreateUpdateTransportOfferModel
        {
            StartLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Viru väljak 1",
                Latitude = 59.4370,
                Longitude = 24.7536
            },
            DestinationLocation = new CreateUpdateLocationModel
            {
                Country = "Estonia",
                City = "Tallinn",
                Address = "Ülemiste tee 1",
                Latitude = 59.4219,
                Longitude = 24.7939
            },
            Vehicle = new CreateUpdateVehicleModel { Number = "123ABC" },
            AvailableSeatCount = 2,
            Price = 5m,
            AcceptedPaymentMethods = ["Cash"],
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(1)
        };
        offerValidator.Validate(intraCityValid).IsValid.Should().BeTrue();
    }

    [Fact]
    public void AdFilterParamsValidator_RejectsIdenticalOriginAndDestination()
    {
        var validator = new AdFilterParamsValidator();

        validator.Validate(new AdFilterParams
        {
            OriginCity = "Tallinn",
            DestinationCity = " tallinn "
        }).IsValid.Should().BeFalse();

        validator.Validate(new AdFilterParams
        {
            OriginLat = 59.4370,
            OriginLng = 24.7536,
            DestLat = 59.4370,
            DestLng = 24.7536
        }).IsValid.Should().BeFalse();

        // Single-sided city or coordinates remain valid
        validator.Validate(new AdFilterParams { OriginCity = "Tallinn" }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { DestinationCity = "Tallinn" }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams
        {
            OriginCity = "Tallinn",
            DestinationCity = "Tartu",
            OriginLat = 59.4370,
            OriginLng = 24.7536,
            DestLat = 58.3780,
            DestLng = 26.7290
        }).IsValid.Should().BeTrue();
    }

    [Fact]
    public void AdFilterParams_AllPropertiesDeclareCamelCaseQueryParamName()
    {
        var props = typeof(AdFilterParams).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        props.Should().HaveCount(24);

        foreach (var prop in props)
        {
            var attr = prop.GetCustomAttribute<QueryParamNameAttribute>();
            attr.Should().NotBeNull($"{prop.Name} must declare [QueryParamName]");
            var expectedCamelCase = char.ToLowerInvariant(prop.Name[0]) + prop.Name[1..];
            attr!.Name.Should().Be(expectedCamelCase, $"{prop.Name} QueryParamName must be camelCase");
        }
    }

    [Fact]
    public void AdFilterParamsValidator_UsesCamelCasePropertyNamesForAllFieldErrors()
    {
        var validator = new AdFilterParamsValidator();

        validator.Validate(new AdFilterParams { OriginCity = new string('a', 129) })
            .Errors.Should().Contain(e => e.PropertyName == "originCity");

        validator.Validate(new AdFilterParams { DestinationCity = new string('a', 129) })
            .Errors.Should().Contain(e => e.PropertyName == "destinationCity");

        validator.Validate(new AdFilterParams { MaxPrice = -1m })
            .Errors.Should().Contain(e => e.PropertyName == "maxPrice");

        validator.Validate(new AdFilterParams { MinSeats = 0 })
            .Errors.Should().Contain(e => e.PropertyName == "minSeats");

        ApiDateInput unspecifiedDate = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Unspecified);
        validator.Validate(new AdFilterParams { FromDate = unspecifiedDate })
            .Errors.Should().Contain(e => e.PropertyName == "fromDate");

        validator.Validate(new AdFilterParams { ToDate = unspecifiedDate })
            .Errors.Should().Contain(e => e.PropertyName == "toDate");

        validator.Validate(new AdFilterParams { OriginLat = 91.0, OriginLng = 24.0 })
            .Errors.Should().Contain(e => e.PropertyName == "originLat");

        validator.Validate(new AdFilterParams { OriginLat = 59.0, OriginLng = 181.0 })
            .Errors.Should().Contain(e => e.PropertyName == "originLng");

        validator.Validate(new AdFilterParams { DestLat = -91.0, DestLng = 26.0 })
            .Errors.Should().Contain(e => e.PropertyName == "destLat");

        validator.Validate(new AdFilterParams { DestLat = 58.0, DestLng = -181.0 })
            .Errors.Should().Contain(e => e.PropertyName == "destLng");

        validator.Validate(new AdFilterParams { MaxDetourKm = 0.5 })
            .Errors.Should().Contain(e => e.PropertyName == "maxDetourKm");

        validator.Validate(new AdFilterParams { SortBy = "invalid" })
            .Errors.Should().Contain(e => e.PropertyName == "sortBy");

        validator.Validate(new AdFilterParams { LuggageSize = "Invalid" })
            .Errors.Should().Contain(e => e.PropertyName == "luggageSize");

        validator.Validate(new AdFilterParams { PaymentMethod = "Crypto" })
            .Errors.Should().Contain(e => e.PropertyName == "paymentMethod");

        validator.Validate(new AdFilterParams { MinRating = 0.5 })
            .Errors.Should().Contain(e => e.PropertyName == "minRating");

        validator.Validate(new AdFilterParams { MinRating = double.NaN })
            .Errors.Should().Contain(e => e.PropertyName == "minRating");

        validator.Validate(new AdFilterParams { UtcOffsetMinutes = -721 })
            .Errors.Should().Contain(e => e.PropertyName == "utcOffsetMinutes");

        validator.Validate(new AdFilterParams { DepartureWindows = ["Midnight"] })
            .Errors.Should().Contain(e => e.PropertyName == "departureWindows[0]");
    }
}