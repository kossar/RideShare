import Axios, { AxiosError, AxiosRequestConfig } from "axios";
import { CApiBaseUrl } from "../configuration";
import i18n from "../i18n";
import { IFetchResponse } from "../types/IFetchResponse";
import { IMessages } from "../types/IMessages";

interface IProblemDetails {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

export interface IPagedResult<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export abstract class BaseService {
  private static onUnauthorized?: () => void;
  private static onConnectivityChange?: (unreachable: boolean) => void;

  protected static axios = (() => {
    const instance = Axios.create({
      baseURL: CApiBaseUrl,
      headers: {
        "Content-Type": "application/json",
      },
    });

    instance.interceptors.response.use(
      (response) => {
        BaseService.onConnectivityChange?.(false);
        return response;
      },
      (error: AxiosError) => {
        if (!Axios.isCancel(error) && error?.code !== "ERR_CANCELED") {
          const status = error.response?.status;
          if (!error.response || (typeof status === "number" && status >= 500)) {
            BaseService.onConnectivityChange?.(true);
          } else {
            BaseService.onConnectivityChange?.(false);
          }
          const hadAuthHeader = Boolean(error.config?.headers?.Authorization);
          if (status === 401 && hadAuthHeader) {
            BaseService.onUnauthorized?.();
          }
        }
        return Promise.reject(error);
      }
    );

    return instance;
  })();

  static setUnauthorizedHandler(handler?: () => void): void {
    this.onUnauthorized = handler;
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
    return {
      ok: false,
      statusCode: error.response?.status ?? 0,
      messages: this.extractErrorMessages(error),
    };
  }

  static async getPaged<TEntity>(
    apiEndPoint: string,
    jwt?: string | null,
    signal?: AbortSignal
  ): Promise<IFetchResponse<IPagedResult<TEntity>>> {
    try {
      const response = await this.axios.get(
        apiEndPoint,
        BaseService.getAxiosConfiguration(jwt, signal)
      );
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
        messages: [response.statusText || i18n.t("errors.requestFailed")],
      };
    } catch (err) {
      return this.handleError<IPagedResult<TEntity>>(err, signal);
    }
  }

  static async delete<TEntity>(
    apiEndPoint: string,
    id: string,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.delete(
        this.buildEntityUrl(apiEndPoint, id),
        BaseService.getAxiosConfiguration(jwt, signal)
      );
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
        messages: [response.statusText || i18n.t("errors.deleteFailed")],
      };
    } catch (err) {
      return this.handleError<TEntity>(err, signal);
    }
  }

  static async put<TEntity>(
    apiEndPoint: string,
    id: string,
    entity: unknown,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.put(
        this.buildEntityUrl(apiEndPoint, id),
        entity,
        BaseService.getAxiosConfiguration(jwt, signal)
      );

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
        messages: [response.statusText || i18n.t("errors.updateFailed")],
      };
    } catch (err) {
      return this.handleError<TEntity>(err, signal);
    }
  }

  static async post<TEntity>(
    entity: unknown,
    apiEndPoint: string,
    jwt?: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.post(
        apiEndPoint,
        entity,
        BaseService.getAxiosConfiguration(jwt, signal)
      );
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
        messages: [response.statusText || i18n.t("errors.requestFailed")],
      };
    } catch (err) {
      return this.handleError<TEntity>(err, signal);
    }
  }

  static async getAll<TEntity>(
    apiEndPoint: string,
    jwt?: string | null,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity[]>> {
    try {
      const response = await this.axios.get<TEntity[]>(
        apiEndPoint,
        BaseService.getAxiosConfiguration(jwt, signal)
      );

      return {
        ok: response.status >= 200 && response.status < 300,
        statusCode: response.status,
        data: response.data,
      };
    } catch (err) {
      return this.handleError<TEntity[]>(err, signal);
    }
  }

  static async get<TEntity>(
    apiEndPoint: string,
    id: string,
    jwt?: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.get<TEntity>(
        this.buildEntityUrl(apiEndPoint, id),
        BaseService.getAxiosConfiguration(jwt, signal)
      );

      return {
        ok: response.status >= 200 && response.status < 300,
        statusCode: response.status,
        data: response.data,
      };
    } catch (err) {
      return this.handleError<TEntity>(err, signal);
    }
  }

  static async getResource<TEntity>(
    apiEndPoint: string,
    jwt?: string | null,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.get<TEntity>(
        apiEndPoint,
        BaseService.getAxiosConfiguration(jwt, signal)
      );

      return {
        ok: response.status >= 200 && response.status < 300,
        statusCode: response.status,
        data: response.data,
      };
    } catch (err) {
      return this.handleError<TEntity>(err, signal);
    }
  }

  static async putResource<TEntity>(
    apiEndPoint: string,
    entity: unknown,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.put<TEntity>(
        apiEndPoint,
        entity,
        BaseService.getAxiosConfiguration(jwt, signal)
      );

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
        messages: [response.statusText || i18n.t("errors.updateFailed")],
      };
    } catch (err) {
      return this.handleError<TEntity>(err, signal);
    }
  }

  static async deleteResource<TEntity>(
    apiEndPoint: string,
    jwt: string,
    signal?: AbortSignal
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.delete<TEntity>(
        apiEndPoint,
        BaseService.getAxiosConfiguration(jwt, signal)
      );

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
        messages: [response.statusText || i18n.t("errors.deleteFailed")],
      };
    } catch (err) {
      return this.handleError<TEntity>(err, signal);
    }
  }
}
