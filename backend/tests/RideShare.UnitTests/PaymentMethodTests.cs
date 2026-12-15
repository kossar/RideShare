using FluentAssertions;
using RideShare.Application.DTOs.Ad;
using RideShare.Application.DTOs.Location;
using RideShare.Application.DTOs.TransportOffer;
using RideShare.Application.DTOs.Vehicle;
using RideShare.Application.Helpers;
using RideShare.Application.Validators;
using RideShare.Domain.Entities;
using RideShare.Domain.Enums;
using Xunit;

namespace RideShare.UnitTests;

public class PaymentMethodTests
{
    private static CreateUpdateTransportOfferModel BuildValidOffer(
        decimal price = 15m,
        List<string>? acceptedPaymentMethods = null,
        string? paymentInstructions = null) => new()
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = price,
            AcceptedPaymentMethods = acceptedPaymentMethods,
            PaymentInstructions = paymentInstructions,
            IsAd = true,
            StartAt = DateTime.UtcNow.AddDays(2)
        };

    [Fact]
    public void TransportOffer_ConfigurePayment_EnforcesInvariants()
    {
        var offer = new TransportOffer();

        offer.ConfigurePayment(0m, null, "  Free ride, coffee optional  ");
        offer.AcceptsCash.Should().BeFalse();
        offer.AcceptsBankTransfer.Should().BeFalse();
        offer.GetAcceptedPaymentMethods().Should().BeEmpty();
        offer.PaymentInstructions.Should().Be("Free ride, coffee optional");

        offer.ConfigurePayment(
            12m,
            [EPaymentMethod.BankTransfer, EPaymentMethod.Cash, EPaymentMethod.BankTransfer],
            "   ");
        offer.AcceptsCash.Should().BeTrue();
        offer.AcceptsBankTransfer.Should().BeTrue();
        offer.GetAcceptedPaymentMethods().Should().BeEquivalentTo([EPaymentMethod.Cash, EPaymentMethod.BankTransfer]);
        offer.PaymentInstructions.Should().BeNull();

        var missingMethods = () => offer.ConfigurePayment(10m, Array.Empty<EPaymentMethod>(), null);
        missingMethods.Should().Throw<ArgumentException>();

        var negativePrice = () => offer.ConfigurePayment(-1m, [EPaymentMethod.Cash], null);
        negativePrice.Should().Throw<ArgumentOutOfRangeException>();

        var invalidEnum = () => offer.ConfigurePayment(10m, [(EPaymentMethod)999], null);
        invalidEnum.Should().Throw<ArgumentOutOfRangeException>();

        var tooLongInstructions = () => offer.ConfigurePayment(
            10m,
            [EPaymentMethod.BankTransfer],
            new string('x', TransportOffer.MaxPaymentInstructionsLength + 1));
        tooLongInstructions.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void PaymentMethodHelper_ParsesAndFormatsMethodsSafely()
    {
        PaymentMethodHelper.IsValidPaymentMethod("Cash").Should().BeTrue();
        PaymentMethodHelper.IsValidPaymentMethod("banktransfer").Should().BeTrue();
        PaymentMethodHelper.IsValidPaymentMethod("1").Should().BeFalse();
        PaymentMethodHelper.IsValidPaymentMethod("Crypto").Should().BeFalse();
        PaymentMethodHelper.IsValidPaymentMethod(null).Should().BeFalse();

        PaymentMethodHelper.ParseMethods(["cash", "BankTransfer", "Cash", "invalid"])
            .Should().Equal(EPaymentMethod.Cash, EPaymentMethod.BankTransfer);

        PaymentMethodHelper.ToMethodNames(acceptsCash: false, acceptsBankTransfer: false).Should().BeEmpty();
        PaymentMethodHelper.ToMethodNames(acceptsCash: true, acceptsBankTransfer: false).Should().Equal("Cash");
        PaymentMethodHelper.ToMethodNames(acceptsCash: false, acceptsBankTransfer: true).Should().Equal("BankTransfer");
        PaymentMethodHelper.ToMethodNames(acceptsCash: true, acceptsBankTransfer: true).Should().Equal("Cash", "BankTransfer");
    }

    [Fact]
    public void OfferRequestValidators_RequireMethodWhenPricePositive_AllowEmptyWhenFree_AndCapInstructionsAt300()
    {
        var createValidator = new CreateUpdateTransportOfferModelValidator();
        var updateValidator = new UpdateTransportOfferRequestValidator();

        createValidator.Validate(BuildValidOffer(price: 0m, acceptedPaymentMethods: null)).IsValid.Should().BeTrue();
        createValidator.Validate(BuildValidOffer(price: 0m, acceptedPaymentMethods: [])).IsValid.Should().BeTrue();
        createValidator.Validate(BuildValidOffer(price: 15m, acceptedPaymentMethods: null)).IsValid.Should().BeFalse();
        createValidator.Validate(BuildValidOffer(price: 15m, acceptedPaymentMethods: [])).IsValid.Should().BeFalse();
        createValidator.Validate(BuildValidOffer(price: 15m, acceptedPaymentMethods: ["Bitcoin"])).IsValid.Should().BeFalse();
        createValidator.Validate(BuildValidOffer(price: 15m, acceptedPaymentMethods: ["1"])).IsValid.Should().BeFalse();
        createValidator.Validate(BuildValidOffer(
            price: 15m,
            acceptedPaymentMethods: ["cash", "banktransfer"],
            paymentInstructions: new string('a', 300))).IsValid.Should().BeTrue();
        createValidator.Validate(BuildValidOffer(
            price: 15m,
            acceptedPaymentMethods: ["BankTransfer"],
            paymentInstructions: new string('a', 301))).IsValid.Should().BeFalse();

        var updateInvalid = new UpdateTransportOfferRequest
        {
            StartLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tallinn", Address = "Viru 1" },
            DestinationLocation = new CreateUpdateLocationModel { Country = "Estonia", City = "Tartu", Address = "Raekoja 1" },
            Vehicle = new CreateUpdateVehicleModel { Make = "Skoda", Model = "Octavia", Number = "123ABC" },
            AvailableSeatCount = 3,
            Price = 10m,
            AcceptedPaymentMethods = [],
            StartAt = DateTime.UtcNow.AddDays(2)
        };
        updateValidator.Validate(updateInvalid).IsValid.Should().BeFalse();

        updateInvalid.AcceptedPaymentMethods = ["BankTransfer"];
        updateInvalid.PaymentInstructions = "EE123456789012345678";
        updateValidator.Validate(updateInvalid).IsValid.Should().BeTrue();
    }

    [Fact]
    public void AdFilterParamsValidator_ValidatesPaymentMethodEnum()
    {
        var validator = new AdFilterParamsValidator();

        validator.Validate(new AdFilterParams { PaymentMethod = null }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { PaymentMethod = "" }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { PaymentMethod = "Cash" }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { PaymentMethod = "banktransfer" }).IsValid.Should().BeTrue();
        validator.Validate(new AdFilterParams { PaymentMethod = "Bitcoin" }).IsValid.Should().BeFalse();
        validator.Validate(new AdFilterParams { PaymentMethod = "1" }).IsValid.Should().BeFalse();
    }
}