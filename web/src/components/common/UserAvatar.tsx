import { Avatar, type SxProps, type Theme } from "@mui/material";
import { useEffect, useState } from "react";
import { resolveAssetUrl } from "../../configuration";

export interface UserAvatarProps {
  firstName?: string | null;
  lastName?: string | null;
  avatarUrl?: string | null;
  size?: number;
  sx?: SxProps<Theme>;
}

export function getAvatarInitials(firstName?: string | null, lastName?: string | null): string {
  const first = firstName?.trim()?.[0] ?? "";
  const last = lastName?.trim()?.[0] ?? "";
  const combined = `${first}${last}`.toUpperCase();
  return combined || "?";
}

const UserAvatar = ({ firstName, lastName, avatarUrl, size = 40, sx }: UserAvatarProps) => {
  const resolvedSrc = resolveAssetUrl(avatarUrl);
  const [imageFailed, setImageFailed] = useState(false);

  useEffect(() => {
    setImageFailed(false);
  }, [resolvedSrc]);

  const initials = getAvatarInitials(firstName, lastName);
  const displayName = [firstName?.trim(), lastName?.trim()].filter(Boolean).join(" ");
  const activeSrc = !imageFailed ? resolvedSrc : undefined;

  return (
    <Avatar
      src={activeSrc}
      alt={activeSrc && displayName ? displayName : undefined}
      imgProps={{
        onError: () => setImageFailed(true),
      }}
      sx={{
        width: size,
        height: size,
        bgcolor: "primary.main",
        color: "primary.contrastText",
        fontSize: `${Math.max(11, Math.round(size * 0.42))}px`,
        fontWeight: 700,
        flexShrink: 0,
        ...sx,
      }}
    >
      {initials}
    </Avatar>
  );
};

export default UserAvatar;
