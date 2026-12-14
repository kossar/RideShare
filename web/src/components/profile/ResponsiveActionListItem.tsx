import { Box, ListItem, Stack, type SxProps, type Theme } from "@mui/material";
import type { ReactNode } from "react";

export interface ResponsiveActionListItemProps {
  icon?: ReactNode;
  children: ReactNode;
  action?: ReactNode;
  divider?: boolean;
  sx?: SxProps<Theme>;
}

/**
 * List row that lays out an optional leading icon, wrapping body content, and trailing
 * action using a responsive flex Stack instead of MUI's absolute `secondaryAction`.
 * Wide action buttons and icon groups stack cleanly below text on narrow mobile viewports.
 */
const ResponsiveActionListItem = ({
  icon,
  children,
  action,
  divider = true,
  sx,
}: ResponsiveActionListItemProps) => {
  return (
    <ListItem
      divider={divider}
      sx={[{ px: { xs: 1, sm: 2 }, py: 1.5 }, ...(Array.isArray(sx) ? sx : sx ? [sx] : [])]}
    >
      <Stack
        direction={{ xs: "column", sm: "row" }}
        spacing={1.5}
        alignItems={{ xs: "flex-start", sm: "center" }}
        justifyContent="space-between"
        sx={{ width: "100%", minWidth: 0 }}
      >
        <Stack
          direction="row"
          spacing={1.5}
          alignItems="center"
          sx={{ minWidth: 0, width: "100%", flex: 1 }}
        >
          {icon ? (
            <Box
              sx={{
                display: "flex",
                alignItems: "center",
                flexShrink: 0,
              }}
            >
              {icon}
            </Box>
          ) : null}
          <Box
            sx={{
              minWidth: 0,
              flex: 1,
              "& .MuiListItemText-primary, & .MuiListItemText-secondary": {
                overflowWrap: "anywhere",
              },
            }}
          >
            {children}
          </Box>
        </Stack>
        {action ? (
          <Box sx={{ flexShrink: 0, alignSelf: { xs: "flex-start", sm: "center" } }}>{action}</Box>
        ) : null}
      </Stack>
    </ListItem>
  );
};

export default ResponsiveActionListItem;
