export type AddStepperProps = {
  steps: Array<string>;
  stepItem: JSX.Element;
  activeStep: number;
  setActiveStep: (step: number) => void;
  submit: () => Promise<void>;
  submitting?: boolean;
};
