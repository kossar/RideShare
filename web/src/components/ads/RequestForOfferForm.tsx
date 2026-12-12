import { zodResolver } from "@hookform/resolvers/zod";
import { Box, Button, CircularProgress, Grid, Stack, TextField } from "@mui/material";
import { useEffect, useMemo, useRef } from "react";
import { useForm } from "react-hook-form";
import { useTranslation } from "react-i18next";
import { createRequestFormSchema, type RequestFormValues } from "../../validation/schemas";

export interface RequestForOfferFormProps {
  defaultCount: number;
  defaultPrice: number;
  instantBookEnabled?: boolean;
  onSubmit: (values: RequestFormValues) => Promise<void>;
  onCancel: () => void;
}

const RequestForOfferForm = ({
  defaultCount,
  defaultPrice,
  instantBookEnabled = false,
  onSubmit,
  onCancel,
}: RequestForOfferFormProps) => {
  const { t, i18n } = useTranslation();

  const schema = useMemo(
    () => createRequestFormSchema(Math.max(1, defaultCount), t),
    [defaultCount, t]
  );

  const {
    register,
    handleSubmit,
    reset,
    trigger,
    formState: { errors, isSubmitting },
  } = useForm<RequestFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      personCount: 1,
      price: defaultPrice,
      description: "",
    },
  });

  const errorsRef = useRef(errors);
  errorsRef.current = errors;
  useEffect(() => {
    const fields = Object.keys(errorsRef.current) as Array<keyof RequestFormValues>;
    if (fields.length > 0) {
      void trigger(fields);
    }
  }, [i18n.language, trigger]);

  useEffect(() => {
    reset({
      personCount: 1,
      price: defaultPrice,
      description: "",
    });
  }, [defaultPrice, reset]);

  return (
    <Box
      component="form"
      noValidate
      onSubmit={handleSubmit(onSubmit)}
      sx={{ "& .MuiTextField-root": { my: 1 } }}
    >
      <Grid container spacing={2}>
        <Grid item xs={12} sm={6}>
          <TextField
            required
            type="number"
            label={t("ads.fields.personCount")}
            fullWidth
            size="small"
            error={Boolean(errors.personCount)}
            helperText={errors.personCount?.message}
            {...register("personCount", { valueAsNumber: true })}
          />
        </Grid>
        <Grid item xs={12} sm={6}>
          <TextField
            required
            type="number"
            label={t("matching.offeredPriceEur")}
            inputProps={{ step: "0.01" }}
            fullWidth
            size="small"
            error={Boolean(errors.price)}
            helperText={errors.price?.message}
            {...register("price", { valueAsNumber: true })}
          />
        </Grid>
        <Grid item xs={12}>
          <TextField
            label={t("ads.fields.additionalInfo")}
            fullWidth
            size="small"
            multiline
            rows={2}
            error={Boolean(errors.description)}
            helperText={errors.description?.message}
            {...register("description")}
          />
        </Grid>
      </Grid>
      <Stack direction="row" spacing={1.5} sx={{ mt: 1.5 }}>
        <Button
          type="submit"
          variant="contained"
          disabled={isSubmitting}
          startIcon={isSubmitting ? <CircularProgress size={16} color="inherit" /> : null}
        >
          {instantBookEnabled ? t("matching.instantBookSend") : t("matching.sendRequest")}
        </Button>
        <Button variant="outlined" onClick={onCancel}>
          {t("common.cancel")}
        </Button>
      </Stack>
    </Box>
  );
};

export default RequestForOfferForm;
