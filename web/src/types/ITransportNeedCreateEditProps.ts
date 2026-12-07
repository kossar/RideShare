import type { TransportNeedDraft } from "./adWizardTypes";
import { ITransportNeedValidationProps } from "./ITransportNeedValidationProps";

export type ITransportNeedCreateEditProps = {
  transportNeed: TransportNeedDraft;
  errors: ITransportNeedValidationProps;
  setTransportNeed: (transportNeed: TransportNeedDraft) => void;
};
