import { Drawer } from "@mui/material";
import RideChatPanel, { POLL_INTERVAL_MS } from "./RideChatPanel";

export { POLL_INTERVAL_MS };

export interface RideChatDrawerProps {
  open: boolean;
  transportId: string | null;
  counterpartUserId?: string | null;
  counterpartName?: string | null;
  subtitle?: string | null;
  readOnly?: boolean;
  jwt: string;
  onClose: () => void;
  onMessagesRead?: (transportId: string) => void;
}

const RideChatDrawer = ({
  open,
  transportId,
  counterpartUserId,
  counterpartName,
  subtitle,
  readOnly = false,
  jwt,
  onClose,
  onMessagesRead,
}: RideChatDrawerProps) => {
  return (
    <Drawer
      anchor="right"
      open={open}
      onClose={onClose}
      PaperProps={{
        sx: {
          width: { xs: "100%", sm: 420 },
          display: "flex",
          flexDirection: "column",
        },
      }}
    >
      <RideChatPanel
        active={open}
        transportId={transportId}
        counterpartUserId={counterpartUserId}
        counterpartName={counterpartName}
        subtitle={subtitle}
        readOnly={readOnly}
        jwt={jwt}
        onClose={onClose}
        onMessagesRead={onMessagesRead}
      />
    </Drawer>
  );
};

export default RideChatDrawer;
