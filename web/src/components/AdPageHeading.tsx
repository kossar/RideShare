import { Button, Stack, Typography } from "@mui/material";
import { useContext } from "react";
import { NavLink } from "react-router-dom";
import { AppContext } from "../context/AppContext";

const AdPageHeading = (props: { title: string; buttonName: string; uri: string }) => {
  const appState = useContext(AppContext);

  return (
    <Stack
      direction={{ xs: "column", sm: "row" }}
      justifyContent="space-between"
      alignItems={{ xs: "flex-start", sm: "center" }}
      spacing={1.5}
      sx={{ mt: 3, mb: 1 }}
    >
      <Typography variant="h4" component="h1">
        {props.title}
      </Typography>
      {appState.auth.token !== null ? (
        <Button
          title={props.buttonName}
          variant="contained"
          size="large"
          component={NavLink}
          to={props.uri}
        >
          {props.buttonName}
        </Button>
      ) : null}
    </Stack>
  );
};

export default AdPageHeading;
