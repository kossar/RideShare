import type { components, paths } from "./generated";

export type ApiPaths = paths;
export type ApiSchemas = components["schemas"];

export type LoginRequest = ApiSchemas["API.DTO.v1.Models.Identity.Login"];
export type RegisterRequest = ApiSchemas["API.DTO.v1.Models.Identity.Register"];
export type JwtResponse = ApiSchemas["API.DTO.v1.Models.Identity.JwtResponse"];
export type MessageResponse = ApiSchemas["API.DTO.v1.Models.Message"];

export type TransportAdListModel = ApiSchemas["API.DTO.v1.Models.Ad.TransportAdListModel"];
export type TransportNeedModel = ApiSchemas["API.DTO.v1.Models.TransportNeed.TransportNeedModel"];
export type CreateUpdateTransportNeedModel =
  ApiSchemas["API.DTO.v1.Models.TransportNeed.CreateUpdateTransportNeedModel"];
export type TransportOfferModel =
  ApiSchemas["API.DTO.v1.Models.TransportOffer.TransportOfferModel"];
export type CreateUpdateTransportOfferModel =
  ApiSchemas["API.DTO.v1.Models.TransportOffer.CreateUpdateTransportOfferModel"];
export type CreateUpdateLocationModel =
  ApiSchemas["API.DTO.v1.Models.Location.CreateUpdateLocationModel"];
export type VehicleModel = ApiSchemas["API.DTO.v1.Models.Vehicle.VehicleModel"];
export type CreateUpdateVehicleModel =
  ApiSchemas["API.DTO.v1.Models.Vehicle.CreateUpdateVehicleModel"];
