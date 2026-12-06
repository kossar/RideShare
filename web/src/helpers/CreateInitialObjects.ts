import { ILocation } from "../dto/ILocation";
import { ITransportNeed } from "../dto/ITransportNeed";
import { ITransportOffer } from "../dto/ITransportOffer";
import { IVehicle } from "../dto/IVehicle";

export class CreateInitialObjects {
  static initLocation(): ILocation {
    return {
      country: "",
      province: undefined,
      city: "",
      address: "",
      description: undefined,
    };
  }

  static initTransportNeed(): ITransportNeed {
    return {
      id: "",
      startLocation: this.initLocation(),
      destinationLocation: this.initLocation(),
      description: undefined,
      startAt: null,
      personCount: 0,
      price: undefined,
      isAd: true,
    };
  }

  static initTransportOffer(): ITransportOffer {
    return {
      id: "",
      startLocation: this.initLocation(),
      destinationLocation: this.initLocation(),
      vehicle: this.initVehicle(),
      description: undefined,
      startAt: null,
      availableSeatCount: 0,
      price: undefined,
      isAd: true,
    };
  }

  static initVehicle(): IVehicle {
    return {
      make: undefined,
      model: undefined,
      number: "",
    };
  }
}
