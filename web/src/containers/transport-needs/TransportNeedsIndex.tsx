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
import { CTransportNeeds } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { ITransportAdListItem } from "../../dto/ITransportAdListModel";
import { BaseService } from "../../services/BaseService";

const PAGE_SIZE = 10;

const TransportNeedsIndex = () => {
  const { t } = useTranslation();
  const { auth } = useContext(AppContext);
  const [searchParams, setSearchParams] = useSearchParams();
  const [transportNeeds, setTransportNeeds] = useState<ITransportAdListItem[]>([]);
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
      const endpoint = buildAdListEndpoint(CTransportNeeds, filters, PAGE_SIZE);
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
          setTransportNeeds(result.data.items);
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
        title={t("ads.needsTitle")}
        buttonName={t("ads.needsCta")}
        uri="/transportneeds/create"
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
          {loadError || t("ads.loadNeedsFailed")}
        </Alert>
      ) : transportNeeds.length === 0 ? (
        <Typography color="text.secondary" sx={{ mt: 3 }}>
          {t("ads.noNeedsFound")}
        </Typography>
      ) : (
        <>
          {transportNeeds.map((transportNeed) => (
            <CardContainer key={transportNeed.id} transportAd={transportNeed} />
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

export default TransportNeedsIndex;
