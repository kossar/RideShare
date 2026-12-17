import Axios, { AxiosError, AxiosHeaders, AxiosRequestConfig, AxiosResponse } from "axios";
import { CApiBaseUrl } from "../configuration";
import i18n, { normalizeLanguage, toBackendLocale } from "../i18n";
import { IFetchResponse } from "../types/IFetchResponse";
import { IMessages } from "../types/IMessages";

interface IProblemDetails {
  title?: string;
  detail?: string;
  code?: string;
  errors?: Record<string, string[]>;
}

export function isEmailVerificationRequiredError(
  response?: Pick<IFetchResponse<unknown>, "statusCode" | "errorCode"> | null
): boolean {
  return response?.statusCode === 403 && response?.errorCode === "email_verification_required";
}

export function isScheduleConflictError(
  response?: Pick<IFetchResponse<unknown>, "statusCode" | "errorCode"> | null
): boolean {
  return response?.statusCode === 409 && response?.errorCode === "schedule_conflict";
}

/**
 * Outcome of a silent token refresh attempt.
 * - `refreshed`: a new access token was issued and should be used to retry the failed request.
 * - `transient_error`: connectivity or server/rate-limit failure; preserve existing auth/refresh token.
 * - `rejected`: terminal auth failure (e.g. invalid/revoked refresh token); clear local auth state.
 * - `aborted`: session was cleared or replaced while refresh was in flight; discard without clearing current auth state.
 */
export type TokenRefreshResult =
  | { status: "refreshed"; token: string }
  | { status: "transient_error" }
  | { status: "rejected" }
  | { status: "aborted" };

export type TokenRefreshHandler = (
  failedToken?: string
) => Promise<TokenRefreshResult | string | null>;

export type UnauthorizedHandler = (failedToken?: string) => void;

export function normalizeTokenRefreshResult(
  result: TokenRefreshResult | string | null | undefined
): TokenRefreshResult {
  if (typeof result === "string") {
    return result ? { status: "refreshed", token: result } : { status: "rejected" };
  }
  if (!result) {
    return { status: "rejected" };
  }
  if (result.status === "refreshed" && !result.token) {
    return { status: "rejected" };
  }
  return result;
}

/**
 * Returns `true` when an Account/Refresh HTTP status represents a terminal auth rejection
 * (4xx client/auth errors other than transient 408 Request Timeout and 429 Too Many Requests).
 * Network failures (`0`) and `5xx` responses return `false` so still-valid refresh tokens are preserved.
 */
export function isTerminalRefreshFailure(statusCode?: number | null): boolean {
  if (typeof statusCode !== "number") {
    return false;
  }
  return statusCode >= 400 && statusCode < 500 && statusCode !== 408 && statusCode !== 429;
}

export interface IPagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasMore?: boolean;
}

export abstract class BaseService {
  private static onUnauthorized?: UnauthorizedHandler;
  private static onTokenRefresh?: TokenRefreshHandler;
  private static refreshPromises = new Map<string, Promise<TokenRefreshResult>>();
  private static onConnectivityChange?: (unreachable: boolean) => void;

  protected static axios = (() => {
    const instance = Axios.create({
      baseURL: CApiBaseUrl,
      headers: {
        "Content-Type": "application/json",
      },
    });

    instance.interceptors.request.use((config) => {
      const headers = AxiosHeaders.from(config.headers as AxiosHeaders);
      if (!headers.has("Accept-Language")) {
        headers.set("Accept-Language", toBackendLocale(normalizeLanguage(i18n.language)));
      }
      config.headers = headers;
      return config;
    });

    instance.interceptors.response.use(
      (response) => {
        BaseService.onConnectivityChange?.(false);
        return response;
      },
      async (error: AxiosError) => {
        if (!Axios.isCancel(error) && error?.code !== "ERR_CANCELED") {
          const status = error.response?.status;
          if (!error.response) {
            BaseService.onConnectivityChange?.(true);
          } else {
            BaseService.onConnectivityChange?.(false);
          }

          const originalConfig = error.config as
            (AxiosRequestConfig & { _retry?: boolean }) | undefined;
          const hadAuthHeader = Boolean(BaseService.getAuthorizationHeader(originalConfig));
          const failedToken = BaseService.getBearerToken(originalConfig);
          const requestUrl = originalConfig?.url ?? "";
          const isLogoutEndpoint = requestUrl.includes("Account/Logout");
          const isAuthEndpoint =
            requestUrl.includes("Account/Refresh") ||
            requestUrl.includes("Account/Login") ||
            requestUrl.includes("Account/Register") ||
            isLogoutEndpoint;

          if (
            status === 401 &&
            hadAuthHeader &&
            originalConfig &&
            !originalConfig._retry &&
            !isAuthEndpoint &&
            BaseService.onTokenRefresh
          ) {
            originalConfig._retry = true;
            const refreshResult = await BaseService.runSingleFlightRefresh(failedToken);
            if (refreshResult.status === "refreshed") {
              const headers = AxiosHeaders.from(originalConfig.headers as AxiosHeaders);
              headers.set("Authorization", `Bearer ${refreshResult.token}`);
              originalConfig.headers = headers;
              return BaseService.axios.request(originalConfig);
            }
            if (refreshResult.status === "rejected") {
              BaseService.onUnauthorized?.(failedToken);
            }
            return Promise.reject(error);
          }

          if (status === 401 && hadAuthHeader && !isLogoutEndpoint) {
            BaseService.onUnauthorized?.(failedToken);
          }
        }
        return Promise.reject(error);
      }
    );

    return instance;
  })();

  private static getAuthorizationHeader(config?: AxiosRequestConfig): unknown {
    const headers = config?.headers;
    if (!headers) {
      return undefined;
    }
    if (typeof (headers as AxiosHeaders).get === "function") {
      return (headers as AxiosHeaders).get("Authorization");
    }
    return (headers as Record<string, unknown>).Authorization;
  }

  private static getBearerToken(config?: AxiosRequestConfig): string | undefined {
    const rawHeader = this.getAuthorizationHeader(config);
    if (typeof rawHeader !== "string") {
      return undefined;
    }
    const match = /^Bearer\s+(.+)$/i.exec(rawHeader.trim());
    return match?.[1]?.trim() || undefined;
  }

  private static async runSingleFlightRefresh(failedToken?: string): Promise<TokenRefreshResult> {
    const handler = this.onTokenRefresh;
    if (!handler) {
      return { status: "rejected" };
    }
    const key = failedToken ?? "";
    const existing = this.refreshPromises.get(key);
    if (existing) {
      return existing;
    }
    const promise = (async (): Promise<TokenRefreshResult> => {
      try {
        return normalizeTokenRefreshResult(await handler(failedToken));
      } catch {
        return { status: "transient_error" };
      }
    })().finally(() => {
      if (this.refreshPromises.get(key) === promise) {
        this.refreshPromises.delete(key);
      }
    });
    this.refreshPromises.set(key, promise);
    return promise;
  }

  static setUnauthorizedHandler(handler?: UnauthorizedHandler): void {
    this.onUnauthorized = handler;
  }

  static setTokenRefreshHandler(handler?: TokenRefreshHandler): void {
    this.onTokenRefresh = handler;
    this.refreshPromises.clear();
  }

  static setConnectivityHandler(handler?: (unreachable: boolean) => void): void {
    this.onConnectivityChange = handler;
  }

  protected static getAxiosConfiguration(
    jwt?: string | null,
    signal?: AbortSignal
  ): AxiosRequestConfig | undefined {
    const config: AxiosRequestConfig = {};
    if (jwt) {
      config.headers = {
        Authorization: "Bearer " + jwt,
      };
    }
    if (signal) {
      config.signal = signal;
    }
    return Object.keys(config).length > 0 ? config : undefined;
  }

  protected static buildEntityUrl(apiEndPoint: string, id: string): string {
    const base = apiEndPoint.endsWith("/") ? apiEndPoint : `${apiEndPoint}/`;
    return `${base}${id}`;
  }

  protected static extractErrorMessages(error: AxiosError): string[] {
    const data = error.response?.data as (Partial<IMessages> & IProblemDetails) | undefined;
    const messages = data?.messages;
    if (Array.isArray(messages) && messages.length > 0) {
      return messages;
    }
    const validationErrors = data?.errors;
    if (validationErrors && typeof validationErrors === "object") {
      const flattened = Object.values(validationErrors).flat().filter(Boolean);
      if (flattened.length > 0) {
        return flattened;
      }
    }
    const title = data?.title;
    if (typeof title === "string" && title.trim().length > 0) {
      return [title];
    }
    if (!error.response) {
      return [i18n.t("errors.serverUnreachable")];
    }
    return [error.response.statusText || error.message || i18n.t("errors.unexpected")];
  }

  protected static handleError<T>(err: unknown, signal?: AbortSignal): IFetchResponse<T> {
    const error = err as AxiosError;
    if (Axios.isCancel(err) || error?.code === "ERR_CANCELED" || signal?.aborted) {
      return {
        ok: false,
        statusCode: 0,
        aborted: true,
        messages: [],
      };
    }
    const data = error.response?.data as (Partial<IMessages> & IProblemDetails) | undefined;
    const errorCode =
      typeof data?.code === "string" && data.code.trim().length > 0 ? data.code.trim() : undefined;
    return {
      ok: false,
      statusCode: error.response?.status ?? 0,
      ...(errorCode ? { errorCode } : {}),
      messages: this.extractErrorMessages(error),
    };
  }

  private static async executeRequest<T>(
    request: () => Promise<AxiosResponse<T>>,
    fallbackErrorKey: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<T>> {
    try {
      const response = await request();
      if (response.status >= 200 && response.status < 300) {
        return {
          ok: true,
          statusCode: response.status,
          data: response.data,
        };
      }
      return {
        ok: false,
        statusCode: response.status,
        messages: [response.statusText || i18n.t(fallbackErrorKey)],
      };
    } catch (err) {
      return this.handleError<T>(err, signal);
    }
  }

  static async getPaged<TEntity>(
    apiEndPoint: string,
    jwt?: string | null,
    signal?: AbortSignal
  ): Promise<IFetchResponse<IPagedResult<TEntity>>> {
    return this.executeRequest(
      () =>
        this.axios.get<IPagedResult<TEntity>>(
          apiEndPoint,
          BaseService.getAxiosConfiguration(jwt, signal)
        ),
      "errors.requestFailed",
      signal
    );
  }

  static async delete<TEntity>(
    apiEndPoint: string,
    id: string,
    jwt: string,
    signal?: AbortSignal,
    data?: unknown
  ): Promise<IFetchResponse<TEntity>> {
    const config = BaseService.getAxiosConfiguration(jwt, signal) ?? {};
    if (data !== undefined) {
      config.data = data;
    }
    return this.executeRequest(
      () => this.axios.delete<TEntity>(this.buildEntityUrl(apiEndPoint, id), config),
      "errors.deleteFailed",
      signal
    );
  }

  static async put<TEntity>(
    apiEndPoint: string,
    id: string,
    entity: unknown,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    return this.executeRequest(
      () =>
        this.axios.put<TEntity>(
          this.buildEntityUrl(apiEndPoint, id),
          entity,
          BaseService.getAxiosConfiguration(jwt, signal)
        ),
      "errors.updateFailed",
      signal
    );
  }

  static async post<TEntity>(
    entity: unknown,
    apiEndPoint: string,
    jwt?: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    return this.executeRequest(
      () =>
        this.axios.post<TEntity>(
          apiEndPoint,
          entity,
          BaseService.getAxiosConfiguration(jwt, signal)
        ),
      "errors.requestFailed",
      signal
    );
  }

  static async postForm<TEntity>(
    apiEndPoint: string,
    formData: FormData,
    jwt?: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    const config: AxiosRequestConfig = BaseService.getAxiosConfiguration(jwt, signal) ?? {};
    config.headers = {
      ...(config.headers as Record<string, unknown> | undefined),
      "Content-Type": "multipart/form-data",
    };
    config.transformRequest = [
      (data, headers) => {
        if (headers && typeof headers.delete === "function") {
          headers.delete("Content-Type");
        }
        return data;
      },
    ];
    return this.executeRequest(
      () => this.axios.post<TEntity>(apiEndPoint, formData, config),
      "errors.requestFailed",
      signal
    );
  }

  static async getAll<TEntity>(
    apiEndPoint: string,
    jwt?: string | null,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity[]>> {
    return this.executeRequest(
      () => this.axios.get<TEntity[]>(apiEndPoint, BaseService.getAxiosConfiguration(jwt, signal)),
      "errors.requestFailed",
      signal
    );
  }

  static async get<TEntity>(
    apiEndPoint: string,
    id: string,
    jwt?: string | null,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    return this.executeRequest(
      () =>
        this.axios.get<TEntity>(
          this.buildEntityUrl(apiEndPoint, id),
          BaseService.getAxiosConfiguration(jwt, signal)
        ),
      "errors.requestFailed",
      signal
    );
  }

  static async getResource<TEntity>(
    apiEndPoint: string,
    jwt?: string | null,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    return this.executeRequest(
      () => this.axios.get<TEntity>(apiEndPoint, BaseService.getAxiosConfiguration(jwt, signal)),
      "errors.requestFailed",
      signal
    );
  }

  static async getText(
    apiEndPoint: string,
    jwt?: string | null,
    signal?: AbortSignal
  ): Promise<IFetchResponse<string>> {
    const config = BaseService.getAxiosConfiguration(jwt, signal) ?? {};
    config.responseType = "text";
    return this.executeRequest(
      () => this.axios.get<string>(apiEndPoint, config),
      "errors.requestFailed",
      signal
    );
  }

  static async putResource<TEntity>(
    apiEndPoint: string,
    entity: unknown,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    return this.executeRequest(
      () =>
        this.axios.put<TEntity>(
          apiEndPoint,
          entity,
          BaseService.getAxiosConfiguration(jwt, signal)
        ),
      "errors.updateFailed",
      signal
    );
  }

  static async patchResource<TEntity>(
    apiEndPoint: string,
    entity: unknown,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    return this.executeRequest(
      () =>
        this.axios.patch<TEntity>(
          apiEndPoint,
          entity,
          BaseService.getAxiosConfiguration(jwt, signal)
        ),
      "errors.updateFailed",
      signal
    );
  }

  static async deleteResource<TEntity>(
    apiEndPoint: string,
    jwt: string,
    signal?: AbortSignal,
    data?: unknown
  ): Promise<IFetchResponse<TEntity>> {
    const config = BaseService.getAxiosConfiguration(jwt, signal) ?? {};
    if (data !== undefined) {
      config.data = data;
    }
    return this.executeRequest(
      () => this.axios.delete<TEntity>(apiEndPoint, config),
      "errors.deleteFailed",
      signal
    );
  }
}
