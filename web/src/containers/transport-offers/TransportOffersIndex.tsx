import { Box, Container, Pagination, Skeleton, Typography } from "@mui/material";
import { useContext, useEffect, useState } from "react";
import AdPageHeading from "../../components/AdPageHeading";
import CardContainer from "../../components/card/CardContainer";
import { CTransportOffers } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { ITransportAdListItem } from "../../dto/ITransportAdListModel";
import { BaseService } from "../../services/BaseService";

const PAGE_SIZE = 10;

const TransportOffersIndex = () => {
  const { auth } = useContext(AppContext);
  const [transportOffers, setTransportOffers] = useState<ITransportAdListItem[]>([]);
  const [page, setPage] = useState(1);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(true);

  useEffect(() => {
    let active = true;
    const loadData = async () => {
      setLoading(true);
      const result = await BaseService.getPaged<ITransportAdListItem>(
        `${CTransportOffers}?page=${page}&pageSize=${PAGE_SIZE}`,
        auth.token
      );
      if (active) {
        if (result.ok && result.data) {
          setTransportOffers(result.data.items);
          setTotalPages(Math.max(1, result.data.totalPages));
        }
        setLoading(false);
      }
    };

    void loadData();
    return () => {
      active = false;
    };
  }, [auth.token, page]);

  return (
    <Container maxWidth="sm" component="div">
      <AdPageHeading title="Pakkumised" buttonName="Paku küüti" uri="/transportoffers/create" />
      {loading ? (
        <Box sx={{ mt: 2, display: "flex", flexDirection: "column", gap: 2 }}>
          <Skeleton variant="rounded" height={120} />
          <Skeleton variant="rounded" height={120} />
        </Box>
      ) : transportOffers.length === 0 ? (
        <Typography color="text.secondary" sx={{ mt: 3 }}>
          Ühtegi sõidupakkumist ei leitud.
        </Typography>
      ) : (
        <>
          {transportOffers.map((transportOffer) => (
            <CardContainer key={transportOffer.id} transportAd={transportOffer} />
          ))}
          {totalPages > 1 && (
            <Box sx={{ display: "flex", justifyContent: "center", my: 3 }}>
              <Pagination
                count={totalPages}
                page={page}
                onChange={(_, nextPage) => setPage(nextPage)}
                color="primary"
              />
            </Box>
          )}
        </>
      )}
    </Container>
  );
};

export default TransportOffersIndex;
