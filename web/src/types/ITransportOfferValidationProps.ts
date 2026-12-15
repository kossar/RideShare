export type ITransportOfferValidationProps = {
  anyError: boolean;
  availableSeatCountError: boolean;
  availableSeatCountErrorText: string;
  priceError?: boolean;
  priceErrorText?: string;
  acceptedPaymentMethodsError?: boolean;
  acceptedPaymentMethodsErrorText?: string;
  paymentInstructionsError?: boolean;
  paymentInstructionsErrorText?: string;
  startAtError: boolean;
  startAtErrorText: string;
};
