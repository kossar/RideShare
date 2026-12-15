import type {
  AccountDataExportModel,
  AvatarResponse,
  BlockedUserModel,
  ChangePasswordRequest,
  ConfirmEmailRequest,
  CreateUserBlockRequest,
  ForgotPasswordRequest,
  JwtResponse,
  LoginRequest,
  LogoutRequest,
  MessageResponse,
  RefreshTokenRequest,
  RegisterRequest,
  ResetPasswordRequest,
  SessionModel,
  UpdateProfileRequest,
  UserProfileResponse,
} from "../api/types";
import {
  CAccountAvatar,
  CAccountBlocks,
  CAccountExportData,
  CAccountSessions,
  CChangePassword,
  CConfirmEmail,
  CForgotPassword,
  CLogin,
  CLogout,
  CProfile,
  CRefresh,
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
      firstName: registerInfo.firstName,
      lastName: registerInfo.lastName,
      phoneNumber: registerInfo.phoneNumber?.trim() || null,
    };
    const response = await BaseService.post<JwtResponse>(payload, CRegister);
    if (response.ok && response.data) {
      return {
        token: response.data.token ?? "",
        ...(response.data.refreshToken ? { refreshToken: response.data.refreshToken } : {}),
        firstname: response.data.firstName ?? "",
        lastname: response.data.lastName ?? "",
      };
    }
    return { messages: response.messages ?? [i18n.t("auth.registerFailed")] };
  }

  static async refreshToken(
    refreshToken: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<JwtResponse>> {
    const payload: RefreshTokenRequest = { refreshToken };
    return BaseService.post<JwtResponse>(payload, CRefresh, undefined, signal);
  }

  static async logout(
    refreshToken?: string | null,
    jwt?: string | null
  ): Promise<IFetchResponse<void>> {
    const payload: LogoutRequest = { refreshToken: refreshToken ?? null };
    return BaseService.post<void>(payload, CLogout, jwt ?? undefined);
  }

  static async getSessions(
    jwt: string,
    page = 1,
    pageSize = 20,
    signal?: AbortSignal
  ): Promise<IFetchResponse<IPagedResult<SessionModel>>> {
    return BaseService.getPaged<SessionModel>(
      `${CAccountSessions}?page=${page}&pageSize=${pageSize}`,
      jwt,
      signal
    );
  }

  static async revokeSession(sessionId: string, jwt: string): Promise<IFetchResponse<void>> {
    return BaseService.delete<void>(CAccountSessions, sessionId, jwt);
  }

  static async revokeOtherSessions(jwt: string): Promise<IFetchResponse<void>> {
    return BaseService.deleteResource<void>(CAccountSessions, jwt);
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

  static async uploadAvatar(
    file: File,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<AvatarResponse>> {
    const formData = new FormData();
    formData.append("file", file);
    return BaseService.postForm<AvatarResponse>(CAccountAvatar, formData, jwt, signal);
  }

  static async deleteAvatar(jwt: string): Promise<IFetchResponse<void>> {
    return BaseService.deleteResource<void>(CAccountAvatar, jwt);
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
    const firstName = registerInfo.firstName?.trim() ?? "";
    const lastName = registerInfo.lastName?.trim() ?? "";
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
        ...(response.data.refreshToken ? { refreshToken: response.data.refreshToken } : {}),
        firstname: response.data.firstName ?? "",
        lastname: response.data.lastName ?? "",
      };
    }
    return { messages: response.messages ?? [i18n.t("auth.loginFailed")] };
  }
}
