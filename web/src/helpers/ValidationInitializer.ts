import i18n from "../i18n";
import { ILocationValidationProps } from "../types/ILocationValidationProps";
import { IMessages } from "../types/IMessages";
import { IRegisterValidationProps } from "../types/IRegisterValidationProps";
import { ITransportNeedValidationProps } from "../types/ITransportNeedValidationProps";
import { ITransportOfferValidationProps } from "../types/ITransportOfferValidationProps";
import { IVehicleValidationProps } from "../types/IVehicleValidationProps";

export abstract class ValidationInitializer {
  public static initialRegisterValidationState(): IRegisterValidationProps {
    return {
      anyError: false,
      firstNameError: false,
      firstNameErrorText: i18n.t("validation.firstNameRequired"),
      lastNameError: false,
      lastNameErrorText: i18n.t("validation.lastNameRequired"),
      phoneError: false,
      phoneErrorText: i18n.t("validation.phoneRequired"),
      emailError: false,
      emailErrorText: i18n.t("validation.emailRequired"),
      passwordError: false,
      passwordErrorText: i18n.t("validation.passwordComplexity"),
      passwordConfirmationError: false,
      passwordConfirmationErrorText: i18n.t("validation.passwordsDoNotMatch"),
    };
  }

  public static initialLocationValidationState(): ILocationValidationProps {
    return {
      anyError: false,
      cityError: false,
      cityErrorText: i18n.t("validation.cityRequired"),
      addressError: false,
      addressErrorText: i18n.t("validation.addressRequired"),
    };
  }

  public static initialTransportNeedValidationState(): ITransportNeedValidationProps {
    return {
      anyError: false,
      personCountError: false,
      personCountErrorText: i18n.t("validation.personCountRequired"),
      startAtError: false,
      startAtErrorText: i18n.t("validation.startAtRequired"),
    };
  }

  public static initialTransportOfferValidationState(): ITransportOfferValidationProps {
    return {
      anyError: false,
      availableSeatCountError: false,
      availableSeatCountErrorText: i18n.t("validation.seatCountRequired"),
      acceptedPaymentMethodsError: false,
      acceptedPaymentMethodsErrorText: undefined,
      paymentInstructionsError: false,
      paymentInstructionsErrorText: undefined,
      startAtError: false,
      startAtErrorText: i18n.t("validation.startAtRequired"),
    };
  }

  public static initialVehicleValidationState(): IVehicleValidationProps {
    return {
      anyError: false,
      numberError: false,
      numberErrorText: i18n.t("validation.vehicleNumberRequired"),
      colorError: false,
      colorErrorText: undefined,
      defaultSeatCountError: false,
      defaultSeatCountErrorText: undefined,
    };
  }

  public static initMessages(): IMessages {
    return {
      messages: [],
    };
  }
}
