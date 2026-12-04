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

  protected static axios = (() => {
    const instance = Axios.create({
      baseURL: CApiBaseUrl,
      headers: {
        "Content-Type": "application/json",
      },
    });

    instance.interceptors.response.use(
      (response) => response,
      (error: AxiosError) => {
        const hadAuthHeader = Boolean(error.config?.headers?.Authorization);
        if (error.response?.status === 401 && hadAuthHeader) {
          BaseService.onUnauthorized?.();
        }
        return Promise.reject(error);
      }
    );

    return instance;
  })();

  static setUnauthorizedHandler(handler?: () => void): void {
    this.onUnauthorized = handler;
  }

  protected static getAxiosConfiguration(jwt?: string | null): AxiosRequestConfig | undefined {
    if (!jwt) return undefined;
    return {
      headers: {
        Authorization: "Bearer " + jwt,
      },
    };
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

  static async getPaged<TEntity>(
    apiEndPoint: string,
    jwt?: string | null
  ): Promise<IFetchResponse<IPagedResult<TEntity>>> {
    try {
      const response = await this.axios.get(apiEndPoint, BaseService.getAxiosConfiguration(jwt));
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
      const error = err as AxiosError;
      return {
        ok: false,
        statusCode: error.response?.status ?? 0,
        messages: this.extractErrorMessages(error),
      };
    }
  }

  static async delete<TEntity>(
    apiEndPoint: string,
    id: string,
    jwt: string
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.delete(
        this.buildEntityUrl(apiEndPoint, id),
        BaseService.getAxiosConfiguration(jwt)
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
      const error = err as AxiosError;
      return {
        ok: false,
        statusCode: error.response?.status ?? 0,
        messages: this.extractErrorMessages(error),
      };
    }
  }

  static async put<TEntity>(
    apiEndPoint: string,
    id: string,
    entity: unknown,
    jwt: string
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.put(
        this.buildEntityUrl(apiEndPoint, id),
        entity,
        BaseService.getAxiosConfiguration(jwt)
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
      const error = err as AxiosError;
      return {
        ok: false,
        statusCode: error.response?.status ?? 0,
        messages: this.extractErrorMessages(error),
      };
    }
  }

  static async post<TEntity>(
    entity: unknown,
    apiEndPoint: string,
    jwt?: string
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.post(
        apiEndPoint,
        entity,
        BaseService.getAxiosConfiguration(jwt)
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
      const error = err as AxiosError;
      return {
        ok: false,
        statusCode: error.response?.status ?? 0,
        messages: this.extractErrorMessages(error),
      };
    }
  }

  static async getAll<TEntity>(
    apiEndPoint: string,
    jwt?: string | null
  ): Promise<IFetchResponse<TEntity[]>> {
    try {
      const response = await this.axios.get<TEntity[]>(
        apiEndPoint,
        BaseService.getAxiosConfiguration(jwt)
      );

      return {
        ok: response.status >= 200 && response.status < 300,
        statusCode: response.status,
        data: response.data,
      };
    } catch (err) {
      const error = err as AxiosError;
      return {
        ok: false,
        statusCode: error.response?.status ?? 0,
        messages: this.extractErrorMessages(error),
      };
    }
  }

  static async get<TEntity>(
    apiEndPoint: string,
    id: string,
    jwt?: string
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.get<TEntity>(
        this.buildEntityUrl(apiEndPoint, id),
        BaseService.getAxiosConfiguration(jwt)
      );

      return {
        ok: response.status >= 200 && response.status < 300,
        statusCode: response.status,
        data: response.data,
      };
    } catch (err) {
      const error = err as AxiosError;
      return {
        ok: false,
        statusCode: error.response?.status ?? 0,
        messages: this.extractErrorMessages(error),
      };
    }
  }

  static async getResource<TEntity>(
    apiEndPoint: string,
    jwt?: string | null
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.get<TEntity>(
        apiEndPoint,
        BaseService.getAxiosConfiguration(jwt)
      );

      return {
        ok: response.status >= 200 && response.status < 300,
        statusCode: response.status,
        data: response.data,
      };
    } catch (err) {
      const error = err as AxiosError;
      return {
        ok: false,
        statusCode: error.response?.status ?? 0,
        messages: this.extractErrorMessages(error),
      };
    }
  }

  static async putResource<TEntity>(
    apiEndPoint: string,
    entity: unknown,
    jwt: string
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.put<TEntity>(
        apiEndPoint,
        entity,
        BaseService.getAxiosConfiguration(jwt)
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
      const error = err as AxiosError;
      return {
        ok: false,
        statusCode: error.response?.status ?? 0,
        messages: this.extractErrorMessages(error),
      };
    }
  }

  static async deleteResource<TEntity>(
    apiEndPoint: string,
    jwt: string
  ): Promise<IFetchResponse<TEntity>> {
    try {
      const response = await this.axios.delete<TEntity>(
        apiEndPoint,
        BaseService.getAxiosConfiguration(jwt)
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
      const error = err as AxiosError;
      return {
        ok: false,
        statusCode: error.response?.status ?? 0,
        messages: this.extractErrorMessages(error),
      };
    }
  }
}
