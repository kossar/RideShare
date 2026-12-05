export interface ILocation {
  id?: string;
  country: string | undefined;
  province: string | undefined;
  city: string;
  address: string;
  description: string | undefined;
  latitude?: number | null;
  longitude?: number | null;
}

export interface ILocationAdd {
  country: string;
  city: string;
  address: string;
  locationInfo: string | undefined;
}
