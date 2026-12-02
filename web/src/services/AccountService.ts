import { CLogin, CRegister } from "../configuration";
import { ILoginInfo } from "../dto/ILoginInfo";
import { IRegisterInfo } from "../dto/IRegisterInfo";
import { ValidationInitializer } from "../helpers/ValidationInitializer";
import { IAuth } from "../types/IAuth";
import { IMessages } from "../types/IMessages";
import { IRegisterValidationProps } from "../types/IRegisterValidationProps";
import { BaseService } from "./BaseService";

const EMAIL_REGEX = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export abstract class AccountService {
  static async register(registerInfo: IRegisterInfo): Promise<IMessages | IAuth> {
    const response = await BaseService.post<IAuth>(registerInfo, CRegister);
    if (response.ok && response.data) {
      return response.data;
    }
    return { messages: response.messages ?? ["Registration failed."] };
  }

  public static validateRegister(registerInfo: IRegisterInfo): IRegisterValidationProps {
    const validation = ValidationInitializer.initialRegisterValidationState();
    const firstName = registerInfo.firstname?.trim() ?? "";
    const lastName = registerInfo.lastname?.trim() ?? "";
    const email = registerInfo.email?.trim() ?? "";
    const phone = registerInfo.phoneNumber?.trim() ?? "";

    validation.firstNameError = firstName.length < 2;
    validation.lastNameError = lastName.length < 2;
    validation.emailError = !EMAIL_REGEX.test(email);
    validation.phoneError = phone.length < 2;
    validation.passwordError = this.validatePassword(registerInfo.password);
    validation.passwordConfirmationError =
      !registerInfo.passwordConfirmation ||
      registerInfo.password !== registerInfo.passwordConfirmation;

    validation.anyError =
      validation.firstNameError ||
      validation.lastNameError ||
      validation.emailError ||
      validation.phoneError ||
      validation.passwordError ||
      validation.passwordConfirmationError;

    return validation;
  }

  /**
   * Returns `true` when the password is INVALID (error state), `false` when valid.
   * Requires at least 8 characters, one uppercase letter, one lowercase letter, and one digit.
   */
  public static validatePassword(input: string | undefined): boolean {
    if (!input || input.length < 8) {
      return true;
    }
    const hasDigit = /\d/.test(input);
    const hasUpper = /[A-Z]/.test(input);
    const hasLower = /[a-z]/.test(input);
    return !(hasDigit && hasUpper && hasLower);
  }

  static async login(loginInfo: ILoginInfo): Promise<IMessages | IAuth> {
    const response = await BaseService.post<IAuth>(loginInfo, CLogin);
    if (response.ok && response.data) {
      return response.data;
    }
    return { messages: response.messages ?? ["Login failed."] };
  }
}
