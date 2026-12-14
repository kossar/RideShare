import { Box, Divider, Grid, ListItem, Typography } from "@mui/material";

const SummaryLine = (props: {
  itemName: string;
  mainText: string | undefined;
  subText?: string | undefined;
}) => {
  return (
    <>
      <ListItem sx={{ display: "block", py: 1 }}>
        <Box sx={{ width: "100%" }}>
          <Grid container rowSpacing={0.5} columnSpacing={2}>
            <Grid item xs={12} sm={4} sx={{ minWidth: 0 }}>
              <Typography
                variant="body1"
                component="p"
                color="text.secondary"
                sx={{ overflowWrap: "break-word" }}
              >
                {props.itemName}
              </Typography>
            </Grid>
            <Grid item xs={12} sm={8} sx={{ minWidth: 0 }}>
              <Typography variant="subtitle2" component="p" sx={{ overflowWrap: "break-word" }}>
                {props.mainText}
              </Typography>
              {props.subText && props.subText.length > 0 && (
                <Typography
                  variant="subtitle2"
                  component="p"
                  sx={{ overflowWrap: "break-word", mt: 0.25 }}
                >
                  {props.subText}
                </Typography>
              )}
            </Grid>
          </Grid>
        </Box>
      </ListItem>
      <Divider component="li" />
    </>
  );
};

export default SummaryLine;
