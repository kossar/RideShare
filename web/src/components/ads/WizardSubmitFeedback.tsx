import { Alert, Box, Stack } from "@mui/material";
import EmailVerificationRequiredBanner from "../EmailVerificationRequiredBanner";
import { useScrollOnError } from "../../hooks/useScrollOnError";

export interface WizardSubmitFeedbackProps {
  jwt: string | null | undefined;
  emailVerificationRequired: boolean;
  submitError: string | null;
  triggerCount: number;
}

/**
 * Renders wizard submission errors and email verification warnings near the
 * submit controls and scrolls them into view on failure.
 */
const WizardSubmitFeedback = ({
  jwt,
  emailVerificationRequired,
  submitError,
  triggerCount,
}: WizardSubmitFeedbackProps) => {
  const hasFeedback = emailVerificationRequired || Boolean(submitError);
  const feedbackRef = useScrollOnError(hasFeedback, triggerCount, true);

  if (!hasFeedback) {
    return null;
  }

  return (
    <Box
      ref={feedbackRef}
      tabIndex={-1}
      data-testid="wizard-submit-feedback"
      sx={{
        mt: 2,
        scrollMarginTop: { xs: "76px", md: "84px" },
        outline: "none",
      }}
    >
      <Stack spacing={1.5}>
        {emailVerificationRequired ? <EmailVerificationRequiredBanner jwt={jwt} /> : null}
        {submitError ? <Alert severity="error">{submitError}</Alert> : null}
      </Stack>
    </Box>
  );
};

export default WizardSubmitFeedback;
