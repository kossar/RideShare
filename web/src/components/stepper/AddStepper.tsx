import * as React from "react";
import Box from "@mui/material/Box";
import CircularProgress from "@mui/material/CircularProgress";
import Stepper from "@mui/material/Stepper";
import Step from "@mui/material/Step";
import StepLabel from "@mui/material/StepLabel";
import Button from "@mui/material/Button";
import Typography from "@mui/material/Typography";
import { useTranslation } from "react-i18next";
import { AddStepperProps } from "../../types/AddStepperProps";

export default function AddStepper(props: AddStepperProps) {
  const { t } = useTranslation();
  const [skipped, setSkipped] = React.useState(new Set<number>());
  const [internalSubmitting, setInternalSubmitting] = React.useState(false);
  const submittingRef = React.useRef(false);

  const isSubmitting = Boolean(props.submitting) || internalSubmitting;

  const isStepSkipped = (step: number) => {
    return skipped.has(step);
  };

  const handleNext = () => {
    let newSkipped = skipped;
    if (isStepSkipped(props.activeStep)) {
      newSkipped = new Set(newSkipped.values());
      newSkipped.delete(props.activeStep);
    }

    props.setActiveStep(props.activeStep + 1);
    setSkipped(newSkipped);
  };

  const handleBack = () => {
    props.setActiveStep(props.activeStep - 1);
  };

  const handleReset = () => {
    props.setActiveStep(0);
  };

  const handleSubmit = async () => {
    if (submittingRef.current || isSubmitting) {
      return;
    }
    submittingRef.current = true;
    setInternalSubmitting(true);
    try {
      await props.submit();
    } finally {
      submittingRef.current = false;
      setInternalSubmitting(false);
    }
  };

  const isLastStep = props.activeStep === props.steps.length - 1;

  return (
    <Box sx={{ width: "100%" }}>
      <Stepper
        activeStep={props.activeStep}
        alternativeLabel
        sx={{
          flexWrap: { xs: "wrap", sm: "nowrap" },
          justifyContent: { xs: "center", sm: "flex-start" },
          rowGap: { xs: 1.5, sm: 0 },
          "& .MuiStep-root": {
            flex: { xs: "0 0 33.333%", sm: 1 },
            maxWidth: { xs: "33.333%", sm: "none" },
            minWidth: 0,
            px: { xs: 0.5, sm: 1 },
          },
          "& .MuiStepConnector-root": {
            display: { xs: "none", sm: "block" },
          },
          "& .MuiStepLabel-labelContainer": {
            width: "100%",
            minWidth: 0,
          },
          "& .MuiStepLabel-label": {
            fontSize: { xs: "0.75rem", sm: "0.875rem" },
            lineHeight: 1.3,
            mt: { xs: 0.75, sm: 2 },
            overflowWrap: "break-word",
          },
        }}
      >
        {props.steps.map((label, index) => {
          const stepProps: { completed?: boolean } = {};
          if (isStepSkipped(index)) {
            stepProps.completed = false;
          }
          return (
            <Step key={label} {...stepProps}>
              <StepLabel>{label}</StepLabel>
            </Step>
          );
        })}
      </Stepper>
      {props.activeStep === props.steps.length ? (
        <React.Fragment>
          <Typography sx={{ mt: 2, mb: 1 }}>{t("wizard.allStepsCompleted")}</Typography>
          <Box sx={{ display: "flex", flexDirection: "row", pt: 2 }}>
            <Box sx={{ flex: "1 1 auto" }} />
            <Button onClick={handleReset}>{t("common.reset")}</Button>
          </Box>
        </React.Fragment>
      ) : (
        <React.Fragment>
          <Typography sx={{ m: 2 }} variant="h6" component="h2">
            {props.steps[props.activeStep]}
          </Typography>

          {props.stepItem}

          {props.feedback}

          <Box sx={{ display: "flex", flexDirection: "row", pt: 2 }}>
            <Button
              color="inherit"
              disabled={props.activeStep === 0 || isSubmitting}
              onClick={handleBack}
              sx={{ mr: 1 }}
            >
              {t("common.back")}
            </Button>
            <Box sx={{ flex: "1 1 auto" }} />
            <Button
              variant={isLastStep ? "contained" : "text"}
              disabled={isSubmitting}
              startIcon={
                isLastStep && isSubmitting ? <CircularProgress size={16} color="inherit" /> : null
              }
              onClick={isLastStep ? () => void handleSubmit() : handleNext}
            >
              {isLastStep ? t("common.finishAndSave") : t("common.next")}
            </Button>
          </Box>
        </React.Fragment>
      )}
    </Box>
  );
}
