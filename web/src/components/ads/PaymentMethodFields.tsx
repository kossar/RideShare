import AccountBalanceOutlinedIcon from "@mui/icons-material/AccountBalanceOutlined";
import PaymentsOutlinedIcon from "@mui/icons-material/PaymentsOutlined";
import { Box, Chip, FormHelperText, Stack, TextField, Typography } from "@mui/material";
import { useTranslation } from "react-i18next";
import type { PaymentMethod } from "../../api/types";

const PAYMENT_OPTIONS: ReadonlyArray<{
  value: PaymentMethod;
  labelKey: string;
}> = [
  { value: "Cash", labelKey: "ads.payment.cash" },
  { value: "BankTransfer", labelKey: "ads.payment.bankTransfer" },
];

export interface PaymentMethodFieldsProps {
  acceptedPaymentMethods: PaymentMethod[];
  paymentInstructions: string;
  price?: number | null;
  methodsError?: string;
  instructionsError?: string;
  onChange: (next: {
    acceptedPaymentMethods: PaymentMethod[];
    paymentInstructions: string;
  }) => void;
}

const PaymentMethodFields = ({
  acceptedPaymentMethods,
  paymentInstructions,
  price,
  methodsError,
  instructionsError,
  onChange,
}: PaymentMethodFieldsProps) => {
  const { t } = useTranslation();
  const isPaid = typeof price === "number" && Number.isFinite(price) && price > 0;

  const toggleMethod = (method: PaymentMethod) => {
    const exists = acceptedPaymentMethods.includes(method);
    const nextMethods = exists
      ? acceptedPaymentMethods.filter((m) => m !== method)
      : [...acceptedPaymentMethods, method];
    onChange({
      acceptedPaymentMethods: nextMethods,
      paymentInstructions,
    });
  };

  return (
    <Box
      sx={{
        mt: 2,
        p: 2,
        border: 1,
        borderColor: methodsError ? "error.main" : "divider",
        borderRadius: 1.5,
      }}
    >
      <Typography variant="subtitle2" color="text.primary" sx={{ mb: 0.75 }}>
        {t("ads.payment.sectionTitle")}
        {isPaid ? " *" : ""}
      </Typography>
      {!isPaid ? (
        <Typography variant="caption" color="text.secondary" display="block" sx={{ mb: 1 }}>
          {t("ads.payment.freeHint")}
        </Typography>
      ) : null}

      <Stack direction="row" spacing={1} flexWrap="wrap" useFlexGap sx={{ mb: 1 }}>
        {PAYMENT_OPTIONS.map((opt) => {
          const selected = acceptedPaymentMethods.includes(opt.value);
          return (
            <Chip
              key={opt.value}
              clickable
              size="small"
              aria-pressed={selected}
              color={selected ? "primary" : "default"}
              variant={selected ? "filled" : "outlined"}
              icon={
                opt.value === "BankTransfer" ? (
                  <AccountBalanceOutlinedIcon fontSize="small" />
                ) : (
                  <PaymentsOutlinedIcon fontSize="small" />
                )
              }
              label={t(opt.labelKey)}
              onClick={() => toggleMethod(opt.value)}
            />
          );
        })}
      </Stack>

      {methodsError ? (
        <FormHelperText error sx={{ mb: 1 }}>
          {methodsError}
        </FormHelperText>
      ) : null}

      <TextField
        id="payment-instructions"
        label={t("ads.payment.instructionsLabel")}
        placeholder={t("ads.payment.instructionsPlaceholder")}
        multiline
        minRows={2}
        fullWidth
        size="small"
        inputProps={{ maxLength: 300 }}
        value={paymentInstructions}
        onChange={(e) =>
          onChange({
            acceptedPaymentMethods,
            paymentInstructions: e.target.value,
          })
        }
        error={Boolean(instructionsError)}
        helperText={
          instructionsError ||
          `${t("ads.payment.instructionsHelper")} (${paymentInstructions.length}/300)`
        }
      />
    </Box>
  );
};

export default PaymentMethodFields;
