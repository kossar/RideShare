import { Box, Button, Typography } from "@mui/material";
import { NavLink } from "react-router-dom";

export default function CardLogin(props: { name: string }) {
  return (
    <Box
      component={"div"}
      sx={{
        display: { xs: "flex" },
        flexDirection: { xs: "column", md: "row" },
        alignItems: "center",
        justifyContent: "flex-end",
      }}
    >
      <Typography variant="body2" component={"p"} mr={1}>
        {props.name}
      </Typography>
      <Button
        title="Logi sisse"
        variant="contained"
        size="small"
        component={NavLink}
        to="/identity/login"
      >
        Logi sisse
      </Button>
    </Box>
  );
}
