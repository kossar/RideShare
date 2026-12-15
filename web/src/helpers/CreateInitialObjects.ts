import type {
  LocationDraft,
  TransportNeedDraft,
  TransportOfferDraft,
  VehicleDraft,
} from "../types/adWizardTypes";

export class CreateInitialObjects {
  static initLocation(): LocationDraft {
    return {
      country: "",
      province: undefined,
      city: "",
      address: "",
      description: undefined,
    };
  }

  static initTransportNeed(): TransportNeedDraft {
    return {
      id: "",
      startLocation: this.initLocation(),
      destinationLocation: this.initLocation(),
      description: undefined,
      startAt: null,
      personCount: 0,
      price: undefined,
      isAd: true,
      luggageSize: null,
      petsAllowed: null,
      smokingAllowed: null,
      flexiblePickup: null,
    };
  }

  static initTransportOffer(): TransportOfferDraft {
    return {
      id: "",
      startLocation: this.initLocation(),
      destinationLocation: this.initLocation(),
      stopLocations: [],
      vehicle: this.initVehicle(),
      description: undefined,
      startAt: null,
      availableSeatCount: 0,
      price: undefined,
      acceptedPaymentMethods: ["Cash"],
      paymentInstructions: "",
      isAd: true,
      luggageSize: null,
      petsAllowed: null,
      smokingAllowed: null,
      flexiblePickup: null,
      instantBookEnabled: false,
      instantBookVerifiedOnly: false,
      instantBookExcludeRecentNoShows: false,
      instantBookMinRating: null,
    };
  }

  static initVehicle(): VehicleDraft {
    return {
      make: undefined,
      model: undefined,
      color: undefined,
      defaultSeatCount: null,
      number: "",
    };
  }
}
