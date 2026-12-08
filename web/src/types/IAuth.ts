export interface IAuth {
  token: string | null;
  refreshToken?: string | null;
  firstname: string;
  lastname: string;
}
