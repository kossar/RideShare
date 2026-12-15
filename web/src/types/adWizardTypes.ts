import type { CreateUpdateTransportNeedModel, PaymentMethod } from "../api/types";

export interface LocationDraft {
  id?: string;
  country: string | undefined;
  province: string | undefined;
  city: string;
  address: string;
  description: string | undefined;
  latitude?: number | null;
  longitude?: number | null;
}

export interface VehicleDraft {
  id?: string;
  make: string | undefined;
  model: string | undefined;
  color?: string | undefined;
  defaultSeatCount?: number | null;
  number: string;
}

export interface TransportNeedDraft {
  id: string;
  startLocation: LocationDraft;
  destinationLocation: LocationDraft;
  personCount: number | undefined;
  price: number | undefined;
  isAd: boolean;
  description: string | undefined;
  startAt: Date | null;
  luggageSize?: CreateUpdateTransportNeedModel["luggageSize"];
  petsAllowed?: boolean | null;
  smokingAllowed?: boolean | null;
  flexiblePickup?: boolean | null;
}

export interface StopLocationDraft {
  id?: string;
  city: string;
  address: string;
  latitude?: number | null;
  longitude?: number | null;
  estimatedOffsetMinutes?: number | null;
  priceFromStart?: number | null;
}

export interface TransportOfferDraft {
  id: string;
  startLocation: LocationDraft;
  destinationLocation: LocationDraft;
  stopLocations: StopLocationDraft[];
  vehicle: VehicleDraft;
  availableSeatCount: number | undefined;
  price: number | undefined;
  acceptedPaymentMethods: PaymentMethod[];
  paymentInstructions?: string | null;
  isAd: boolean;
  description: string | undefined;
  startAt: Date | null;
  luggageSize?: CreateUpdateTransportNeedModel["luggageSize"];
  petsAllowed?: boolean | null;
  smokingAllowed?: boolean | null;
  flexiblePickup?: boolean | null;
  instantBookEnabled: boolean;
  instantBookVerifiedOnly: boolean;
  instantBookExcludeRecentNoShows: boolean;
  instantBookMinRating?: number | null;
}
