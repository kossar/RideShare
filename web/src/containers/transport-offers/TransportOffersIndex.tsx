import { Alert, Box, Button, Container, Pagination, Skeleton, Typography } from "@mui/material";
import { useCallback, useContext, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { useSearchParams } from "react-router-dom";
import AdPageHeading from "../../components/AdPageHeading";
import AdFilterBar, {
  AdFilterState,
  AdSortOption,
  buildAdListEndpoint,
  EMPTY_AD_FILTERS,
  parseAdFiltersFromSearchParams,
  toAdSearchParams,
} from "../../components/ads/AdFilterBar";
import CardContainer from "../../components/card/CardContainer";
import { CTransportOffers } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { ITransportAdListItem } from "../../dto/ITransportAdListModel";
import { BaseService } from "../../services/BaseService";

const PAGE_SIZE = 10;

const TransportOffersIndex = () => {
  const { t } = useTranslation();
  const { auth } = useContext(AppContext);
  const [searchParams, setSearchParams] = useSearchParams();
  const [transportOffers, setTransportOffers] = useState<ITransportAdListItem[]>([]);
  const [totalPages, setTotalPages] = useState(1);
  const [totalCount, setTotalCount] = useState(0);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reloadTick, setReloadTick] = useState(0);

  const filters = useMemo(() => parseAdFiltersFromSearchParams(searchParams), [searchParams]);

  const updateFilters = useCallback(
    (next: AdFilterState) => {
      setSearchParams(toAdSearchParams(next));
    },
    [setSearchParams]
  );

  useEffect(() => {
    let active = true;
    const loadData = async () => {
      setLoading(true);
      setLoadError(null);
      const endpoint = buildAdListEndpoint(CTransportOffers, filters, PAGE_SIZE);
      const result = await BaseService.getPaged<ITransportAdListItem>(endpoint, auth.token);
      if (active) {
        if (result.ok && result.data) {
          const nextTotalPages = Math.max(1, result.data.totalPages);
          if (result.data.totalPages > 0 && filters.page > result.data.totalPages) {
            setSearchParams(toAdSearchParams({ ...filters, page: result.data.totalPages }), {
              replace: true,
            });
            return;
          }
          setTransportOffers(result.data.items);
          setTotalPages(nextTotalPages);
          setTotalCount(result.data.totalCount);
        } else {
          setLoadError(result.messages?.filter(Boolean).join(" ") || "");
        }
        setLoading(false);
      }
    };

    void loadData();
    return () => {
      active = false;
    };
  }, [auth.token, filters, reloadTick, setSearchParams]);

  return (
    <Container maxWidth="md" component="div" sx={{ mb: 4 }}>
      <AdPageHeading
        title={t("ads.offersTitle")}
        buttonName={t("ads.offersCta")}
        uri="/transportoffers/create"
      />
      <AdFilterBar
        filters={filters}
        totalCount={totalCount}
        loading={loading}
        hasError={loadError !== null}
        onApply={updateFilters}
        onReset={() => updateFilters({ ...EMPTY_AD_FILTERS, sortBy: filters.sortBy })}
        onSortChange={(sortBy: AdSortOption) => updateFilters({ ...filters, sortBy, page: 1 })}
      />
      {loading ? (
        <Box sx={{ mt: 2, display: "flex", flexDirection: "column", gap: 2 }}>
          <Skeleton variant="rounded" height={120} />
          <Skeleton variant="rounded" height={120} />
        </Box>
      ) : loadError !== null ? (
        <Alert
          severity="error"
          sx={{ mt: 2 }}
          action={
            <Button color="inherit" size="small" onClick={() => setReloadTick((n) => n + 1)}>
              {t("common.retry")}
            </Button>
          }
        >
          {loadError || t("ads.loadOffersFailed")}
        </Alert>
      ) : transportOffers.length === 0 ? (
        <Typography color="text.secondary" sx={{ mt: 3 }}>
          {t("ads.noOffersFound")}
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
                page={filters.page}
                onChange={(_, nextPage) => updateFilters({ ...filters, page: nextPage })}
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
