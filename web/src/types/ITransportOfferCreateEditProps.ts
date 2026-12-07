import type { TransportOfferDraft } from "./adWizardTypes";
import { ITransportOfferValidationProps } from "./ITransportOfferValidationProps";

export type ITransportOfferCreateEditProps = {
  transportOffer: TransportOfferDraft;
  errors: ITransportOfferValidationProps;
  setTransportOffer: (transportOffer: TransportOfferDraft) => void;
};
