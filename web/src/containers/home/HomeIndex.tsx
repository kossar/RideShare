import { useContext, useEffect, useState } from "react";
import { Box, Container, Skeleton, Typography } from "@mui/material";
import { AppContext } from "../../context/AppContext";
import Welcome from "../../components/home/Welcome";
import CardContainer from "../../components/card/CardContainer";
import { ITransportAdListItem } from "../../dto/ITransportAdListModel";
import { BaseService } from "../../services/BaseService";
import { CTransportAds } from "../../configuration";

const HomeIndex = () => {
  const { auth } = useContext(AppContext);
  const [items, setItems] = useState<ITransportAdListItem[]>([]);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let active = true;
    const loadData = async () => {
      setLoading(true);
      const result = await BaseService.getAll<ITransportAdListItem>(
        `${CTransportAds}${10}`,
        auth.token
      );
      if (active) {
        if (result.ok && result.data) {
          setItems(result.data);
        }
        setLoading(false);
      }
    };

    void loadData();
    return () => {
      active = false;
    };
  }, [auth.token]);

  return (
    <>
      {auth.token === null ? <Welcome /> : null}
      <Container maxWidth="sm" component="div">
        <Typography variant="h4" component="h1" mt={2}>
          Viimased kuulutused
        </Typography>
        {loading ? (
          <Box sx={{ mt: 2, display: "flex", flexDirection: "column", gap: 2 }}>
            <Skeleton variant="rounded" height={120} />
            <Skeleton variant="rounded" height={120} />
          </Box>
        ) : items.length === 0 ? (
          <Typography color="text.secondary" sx={{ mt: 3 }}>
            Hetkel aktiivseid kuulutusi ei ole.
          </Typography>
        ) : (
          items.map((item) => <CardContainer key={item.id} transportAd={item} />)
        )}
      </Container>
    </>
  );
};

export default HomeIndex;
