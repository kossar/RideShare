import ExpandMoreIcon from "@mui/icons-material/ExpandMore";
import {
  Accordion,
  AccordionDetails,
  AccordionSummary,
  Alert,
  Box,
  Button,
  Container,
  Skeleton,
  Stack,
  TextField,
  Typography,
} from "@mui/material";
import { FormEvent, useEffect, useState } from "react";
import { useSearchParams } from "react-router-dom";
import type { FaqItemModel } from "../../api/types";
import { CFaq } from "../../configuration";
import { BaseService } from "../../services/BaseService";

const FaqIndex = () => {
  const [searchParams, setSearchParams] = useSearchParams();
  const appliedSearch = searchParams.get("search") ?? "";

  const [draftSearch, setDraftSearch] = useState(appliedSearch);
  const [items, setItems] = useState<FaqItemModel[]>([]);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [reloadTick, setReloadTick] = useState(0);

  useEffect(() => {
    setDraftSearch(appliedSearch);
  }, [appliedSearch]);

  useEffect(() => {
    let active = true;
    const loadFaqs = async () => {
      setLoading(true);
      setLoadError(null);
      const endpoint = appliedSearch.trim()
        ? `${CFaq}?search=${encodeURIComponent(appliedSearch.trim())}`
        : CFaq;
      const res = await BaseService.getAll<FaqItemModel>(endpoint);
      if (active) {
        if (res.ok && res.data) {
          setItems(res.data);
        } else {
          setLoadError(res.messages?.filter(Boolean).join(" ") || "KKK laadimine ebaõnnestus.");
        }
        setLoading(false);
      }
    };

    void loadFaqs();
    return () => {
      active = false;
    };
  }, [appliedSearch, reloadTick]);

  const handleSearch = (event: FormEvent) => {
    event.preventDefault();
    const trimmed = draftSearch.trim();
    if (trimmed) {
      setSearchParams({ search: trimmed });
    } else {
      setSearchParams({});
    }
  };

  const handleReset = () => {
    setDraftSearch("");
    setSearchParams({});
  };

  return (
    <Container maxWidth="md" sx={{ my: 4 }}>
      <Typography variant="h4" component="h1" gutterBottom>
        Korduma kippuvad küsimused (KKK)
      </Typography>

      <Box component="form" onSubmit={handleSearch} sx={{ mb: 3 }}>
        <Stack direction={{ xs: "column", sm: "row" }} spacing={1.5}>
          <TextField
            label="Otsi küsimuste seast"
            size="small"
            fullWidth
            value={draftSearch}
            onChange={(e) => setDraftSearch(e.target.value)}
          />
          <Button type="submit" variant="contained">
            Otsi
          </Button>
          <Button
            type="button"
            variant="outlined"
            onClick={handleReset}
            disabled={!draftSearch && !appliedSearch}
          >
            Lähtesta
          </Button>
        </Stack>
      </Box>

      {loading ? (
        <Stack spacing={1.5}>
          <Skeleton variant="rounded" height={56} />
          <Skeleton variant="rounded" height={56} />
          <Skeleton variant="rounded" height={56} />
        </Stack>
      ) : loadError ? (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => setReloadTick((n) => n + 1)}>
              Proovi uuesti
            </Button>
          }
        >
          {loadError}
        </Alert>
      ) : items.length === 0 ? (
        <Typography color="text.secondary" sx={{ mt: 2 }}>
          Ühtegi vastavat küsimust ei leitud.
        </Typography>
      ) : (
        <Box>
          {items.map((item) => (
            <Accordion key={item.id}>
              <AccordionSummary
                expandIcon={<ExpandMoreIcon />}
                aria-controls={`faq-content-${item.id}`}
                id={`faq-header-${item.id}`}
              >
                <Typography fontWeight={600}>{item.question}</Typography>
              </AccordionSummary>
              <AccordionDetails id={`faq-content-${item.id}`}>
                <Typography variant="body1" color="text.secondary">
                  {item.answer}
                </Typography>
              </AccordionDetails>
            </Accordion>
          ))}
        </Box>
      )}
    </Container>
  );
};

export default FaqIndex;
