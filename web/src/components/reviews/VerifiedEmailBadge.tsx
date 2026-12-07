import { VerifiedOutlined as VerifiedIcon } from "@mui/icons-material";
import { Chip } from "@mui/material";
import { useTranslation } from "react-i18next";

export interface VerifiedEmailBadgeProps {
  verified?: boolean | null;
}

const VerifiedEmailBadge = ({ verified }: VerifiedEmailBadgeProps) => {
  const { t } = useTranslation();

  if (!verified) {
    return null;
  }

  return (
    <Chip
      size="small"
      variant="outlined"
      color="success"
      icon={<VerifiedIcon fontSize="small" />}
      label={t("profile.emailVerifiedBadge")}
      aria-label={t("profile.emailVerifiedAria")}
      sx={{ fontWeight: 600 }}
    />
  );
};

export default VerifiedEmailBadge;
