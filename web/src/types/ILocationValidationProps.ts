export type ILocationValidationProps = {
  anyError: boolean;
  countryError?: boolean;
  countryErrorText?: string;
  cityError: boolean;
  cityErrorText: string;
  addressError: boolean;
  addressErrorText: string;
  coordinatesError?: boolean;
  coordinatesErrorText?: string;
  sameAsStartError?: boolean;
  sameAsStartErrorText?: string;
};
