import type {
  AccountDataExportModel,
  BlockedUserModel,
  ChangePasswordRequest,
  ConfirmEmailRequest,
  CreateUserBlockRequest,
  ForgotPasswordRequest,
  JwtResponse,
  LoginRequest,
  MessageResponse,
  RegisterRequest,
  ResetPasswordRequest,
  UpdateProfileRequest,
  UserProfileResponse,
} from "../api/types";
import {
  CAccountBlocks,
  CAccountExportData,
  CChangePassword,
  CConfirmEmail,
  CForgotPassword,
  CLogin,
  CProfile,
  CRegister,
  CResendConfirmationEmail,
  CResetPassword,
} from "../configuration";
import { ValidationInitializer } from "../helpers/ValidationInitializer";
import i18n from "../i18n";
import { IAuth } from "../types/IAuth";
import { IFetchResponse } from "../types/IFetchResponse";
import { IMessages } from "../types/IMessages";
import { IRegisterValidationProps } from "../types/IRegisterValidationProps";
import { BaseService, type IPagedResult } from "./BaseService";

const EMAIL_REGEX = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export abstract class AccountService {
  static async register(registerInfo: RegisterRequest): Promise<IMessages | IAuth> {
    const payload: RegisterRequest = {
      email: registerInfo.email,
      password: registerInfo.password,
      passwordConfirmation: registerInfo.passwordConfirmation,
      firstname: registerInfo.firstname,
      lastname: registerInfo.lastname,
      phoneNumber: registerInfo.phoneNumber?.trim() || null,
    };
    const response = await BaseService.post<JwtResponse>(payload, CRegister);
    if (response.ok && response.data) {
      return {
        token: response.data.token ?? "",
        firstname: response.data.firstname ?? "",
        lastname: response.data.lastname ?? "",
      };
    }
    return { messages: response.messages ?? [i18n.t("auth.registerFailed")] };
  }

  static async getProfile(
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<UserProfileResponse>> {
    return BaseService.getResource<UserProfileResponse>(CProfile, jwt, signal);
  }

  static async updateProfile(
    payload: UpdateProfileRequest,
    jwt: string
  ): Promise<IFetchResponse<UserProfileResponse>> {
    return BaseService.putResource<UserProfileResponse>(CProfile, payload, jwt);
  }

  static async deleteProfile(jwt: string): Promise<IFetchResponse<void>> {
    return BaseService.deleteResource<void>(CProfile, jwt);
  }

  static async changePassword(
    payload: ChangePasswordRequest,
    jwt: string
  ): Promise<IFetchResponse<JwtResponse>> {
    return BaseService.post<JwtResponse>(payload, CChangePassword, jwt);
  }

  static async forgotPassword(
    payload: ForgotPasswordRequest
  ): Promise<IFetchResponse<MessageResponse>> {
    return BaseService.post<MessageResponse>(payload, CForgotPassword);
  }

  static async resetPassword(
    payload: ResetPasswordRequest
  ): Promise<IFetchResponse<MessageResponse>> {
    return BaseService.post<MessageResponse>(payload, CResetPassword);
  }

  static async confirmEmail(
    payload: ConfirmEmailRequest,
    signal?: AbortSignal
  ): Promise<IFetchResponse<MessageResponse>> {
    return BaseService.post<MessageResponse>(payload, CConfirmEmail, undefined, signal);
  }

  static async resendConfirmationEmail(
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<MessageResponse>> {
    return BaseService.post<MessageResponse>({}, CResendConfirmationEmail, jwt, signal);
  }

  static async getBlocks(
    jwt: string,
    page = 1,
    pageSize = 20,
    signal?: AbortSignal
  ): Promise<IFetchResponse<IPagedResult<BlockedUserModel>>> {
    return BaseService.getPaged<BlockedUserModel>(
      `${CAccountBlocks}?page=${page}&pageSize=${pageSize}`,
      jwt,
      signal
    );
  }

  static async blockUser(
    blockedUserId: string,
    jwt: string
  ): Promise<IFetchResponse<BlockedUserModel>> {
    const payload: CreateUserBlockRequest = { blockedUserId };
    return BaseService.post<BlockedUserModel>(payload, CAccountBlocks, jwt);
  }

  static async unblockUser(blockedUserId: string, jwt: string): Promise<IFetchResponse<void>> {
    return BaseService.delete<void>(CAccountBlocks, blockedUserId, jwt);
  }

  static async exportData(
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<AccountDataExportModel>> {
    return BaseService.getResource<AccountDataExportModel>(CAccountExportData, jwt, signal);
  }

  public static validateRegister(registerInfo: RegisterRequest): IRegisterValidationProps {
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
  public static validatePassword(input: string | null | undefined): boolean {
    if (!input || input.length < 8) {
      return true;
    }
    const hasDigit = /\d/.test(input);
    const hasUpper = /[A-Z]/.test(input);
    const hasLower = /[a-z]/.test(input);
    return !(hasDigit && hasUpper && hasLower);
  }

  static async login(loginInfo: LoginRequest): Promise<IMessages | IAuth> {
    const payload: LoginRequest = {
      email: loginInfo.email,
      password: loginInfo.password,
    };
    const response = await BaseService.post<JwtResponse>(payload, CLogin);
    if (response.ok && response.data) {
      return {
        token: response.data.token ?? "",
        firstname: response.data.firstname ?? "",
        lastname: response.data.lastname ?? "",
      };
    }
    return { messages: response.messages ?? [i18n.t("auth.loginFailed")] };
  }
}
