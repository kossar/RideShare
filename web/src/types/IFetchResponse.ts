export interface IFetchResponse<TData> {
  ok: boolean;
  statusCode: number;
  errorCode?: string;
  data?: TData;
  messages?: string[];
  aborted?: boolean;
}
