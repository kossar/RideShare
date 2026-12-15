import HandshakeOutlinedIcon from "@mui/icons-material/HandshakeOutlined";
import { Chip } from "@mui/material";
import { useTranslation } from "react-i18next";

export interface CoTravelerBadgeProps {
  count?: number | null;
  size?: "small" | "medium";
}

const CoTravelerBadge = ({ count, size = "small" }: CoTravelerBadgeProps) => {
  const { t } = useTranslation();

  if (typeof count !== "number" || count <= 0) {
    return null;
  }

  return (
    <Chip
      size={size}
      color="success"
      variant="outlined"
      icon={<HandshakeOutlinedIcon fontSize="small" />}
      label={t("trust.rodeTogetherBefore", { count })}
    />
  );
};

export default CoTravelerBadge;
