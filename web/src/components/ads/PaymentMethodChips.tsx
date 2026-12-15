import AccountBalanceOutlinedIcon from "@mui/icons-material/AccountBalanceOutlined";
import PaymentsOutlinedIcon from "@mui/icons-material/PaymentsOutlined";
import { Chip, Stack } from "@mui/material";
import type { TFunction } from "i18next";
import { useTranslation } from "react-i18next";
import type { PaymentMethod } from "../../api/types";

export function formatPaymentMethodLabel(method: string, t: TFunction): string {
  if (method === "Cash") return t("ads.payment.cash");
  if (method === "BankTransfer") return t("ads.payment.bankTransfer");
  return method;
}

export interface PaymentMethodChipsProps {
  methods?: ReadonlyArray<PaymentMethod | string> | null;
  size?: "small" | "medium";
}

const PaymentMethodChips = ({ methods, size = "small" }: PaymentMethodChipsProps) => {
  const { t } = useTranslation();

  if (!methods || methods.length === 0) {
    return null;
  }

  return (
    <Stack direction="row" spacing={0.75} flexWrap="wrap" useFlexGap>
      {methods.map((method) => (
        <Chip
          key={method}
          size={size}
          variant="outlined"
          icon={
            method === "BankTransfer" ? (
              <AccountBalanceOutlinedIcon fontSize="small" />
            ) : (
              <PaymentsOutlinedIcon fontSize="small" />
            )
          }
          label={formatPaymentMethodLabel(method, t)}
        />
      ))}
    </Stack>
  );
};

export default PaymentMethodChips;
