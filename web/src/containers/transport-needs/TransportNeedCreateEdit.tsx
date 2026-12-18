import { Alert, Button, Card, CardContent, Container, Stack, Typography } from "@mui/material";
import { useCallback, useContext, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useNavigate } from "react-router-dom";
import type {
  CreateUpdateTransportNeedModel,
  TransportAdListModel,
  TransportNeedModel,
} from "../../api/types";
import LocationCreateEdit from "../../components/LocationCreateEdit";
import WizardSubmitFeedback from "../../components/ads/WizardSubmitFeedback";
import OppositeSideSuggestionsCard from "../../components/ads/OppositeSideSuggestionsCard";
import RecurrenceDatePicker from "../../components/ads/RecurrenceDatePicker";
import ReturnTripSection from "../../components/ads/ReturnTripSection";
import RouteSwapBar from "../../components/ads/RouteSwapBar";
import TransportNeedMainCreateEdit from "../../components/TransportNeedMainCreateEdit";
import AddStepper from "../../components/stepper/AddStepper";
import TransportNeedCreateEditSummary from "../../components/TransportNeedCreateEditSummary";
import { CTransportNeeds } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { useSnackbar } from "../../context/SnackbarContext";
import {
  areWizardLocationsIdentical,
  resolveReturnLocationIds,
  toCreateLocationPayload,
  validateReturnTrip,
} from "../../helpers/adWizardHelpers";
import { CreateInitialObjects } from "../../helpers/CreateInitialObjects";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { useWizardLocations } from "../../hooks/useWizardLocations";
import { BaseService, isEmailVerificationRequiredError } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import type { LocationDraft, TransportNeedDraft } from "../../types/adWizardTypes";
import { locationValidation, transportNeedValidation } from "../../validation/schemas";

const initialTransportNeed = CreateInitialObjects.initTransportNeed();

const TransportNeedCreateEdit = () => {
  const { t } = useTranslation();
  const appState = useContext(AppContext);
  const { showSnackbar } = useSnackbar();
  const navigate = useNavigate();

  const steps = useMemo(
    () => [
      t("wizard.steps.startLocation"),
      t("wizard.steps.destinationLocation"),
      t("wizard.steps.details"),
      t("wizard.steps.review"),
    ],
    [t]
  );

  useEffect(() => {
    if (appState.auth.token === null) {
      navigate("/");
    }
  }, [appState.auth.token, navigate]);

  const [activeStep, setActiveStep] = useState(0);
  const [transportNeed, setTransportNeed] = useState(initialTransportNeed);
  const [transportNeedErrors, setTransportNeedErrors] = useState(() =>
    ValidationInitializer.initialTransportNeedValidationState()
  );
  const [startLocationErrors, setStartLocationErrors] = useState(() =>
    ValidationInitializer.initialLocationValidationState()
  );
  const [destinationLocationErrors, setDestinationLocationErrors] = useState(() =>
    ValidationInitializer.initialLocationValidationState()
  );
  const [recurrenceDates, setRecurrenceDates] = useState<string[]>([]);
  const [scheduleName, setScheduleName] = useState("");
  const [returnTripEnabled, setReturnTripEnabled] = useState(false);
  const [returnStartAt, setReturnStartAt] = useState<Date | null>(null);
  const [returnStartAtError, setReturnStartAtError] = useState<string | undefined>(undefined);
  const [outboundCreated, setOutboundCreated] = useState<TransportNeedModel | null>(null);
  const [saveStartLocationToProfile, setSaveStartLocationToProfile] = useState(false);
  const [saveDestLocationToProfile, setSaveDestLocationToProfile] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [emailVerificationRequired, setEmailVerificationRequired] = useState(false);
  const [feedbackTriggerCount, setFeedbackTriggerCount] = useState(0);

  const showSubmitError = (message: string) => {
    setSubmitError(message);
    setFeedbackTriggerCount((c) => c + 1);
  };

  const showEmailVerificationRequired = () => {
    setEmailVerificationRequired(true);
    setFeedbackTriggerCount((c) => c + 1);
  };
  const [postCreateState, setPostCreateState] = useState<{
    adId: string;
    originCity?: string | null;
    destinationCity?: string | null;
    items: TransportAdListModel[];
    totalCount: number;
  } | null>(null);

  const handleSetStartLocation = useCallback(
    (location: LocationDraft, onlyIfEmpty?: boolean): void => {
      if (!onlyIfEmpty) {
        setOutboundCreated(null);
      }
      setTransportNeed((curr) =>
        onlyIfEmpty && (curr.startLocation.city.trim() || curr.startLocation.address.trim())
          ? curr
          : { ...curr, startLocation: location }
      );
    },
    []
  );

  const handleSetDestLocation = useCallback(
    (location: LocationDraft, onlyIfEmpty?: boolean): void => {
      if (!onlyIfEmpty) {
        setOutboundCreated(null);
      }
      setTransportNeed((curr) =>
        onlyIfEmpty &&
        (curr.destinationLocation.city.trim() || curr.destinationLocation.address.trim())
          ? curr
          : { ...curr, destinationLocation: location }
      );
    },
    []
  );

  const handleSwapLocations = useCallback((): void => {
    setOutboundCreated(null);
    setTransportNeed((curr) => ({
      ...curr,
      startLocation: curr.destinationLocation,
      destinationLocation: curr.startLocation,
    }));
    setStartLocationErrors(ValidationInitializer.initialLocationValidationState());
    setDestinationLocationErrors(ValidationInitializer.initialLocationValidationState());
  }, []);

  const {
    savedLocations,
    selectedStartLocationId,
    selectedDestLocationId,
    editStartLocation,
    editDestinationLocation,
    selectSavedStartLocation,
    selectSavedDestLocation,
    swapLocations,
  } = useWizardLocations({
    token: appState.auth.token,
    onSetStartLocation: handleSetStartLocation,
    onSetDestLocation: handleSetDestLocation,
    onSwapLocations: handleSwapLocations,
  });

  const clearDestinationSameAsStartError = useCallback((): void => {
    setDestinationLocationErrors((prev) => {
      if (!prev.sameAsStartError) return prev;
      return {
        ...prev,
        sameAsStartError: false,
        sameAsStartErrorText: undefined,
        anyError: Boolean(
          prev.countryError || prev.cityError || prev.addressError || prev.coordinatesError
        ),
      };
    });
  }, []);

  const handleEditDestinationLocation = useCallback(
    (location: LocationDraft): void => {
      clearDestinationSameAsStartError();
      editDestinationLocation(location);
    },
    [clearDestinationSameAsStartError, editDestinationLocation]
  );

  const editTransportNeed = useCallback((newTransportNeed: TransportNeedDraft): void => {
    setOutboundCreated(null);
    setTransportNeed(newTransportNeed);
  }, []);

  const setStep = (step: number) => {
    setSubmitError(null);
    if (step > activeStep) {
      switch (step - 1) {
        case 0: {
          const startLocationValidationResult = locationValidation(transportNeed.startLocation);
          setStartLocationErrors(startLocationValidationResult);

          if (!startLocationValidationResult.anyError) {
            setActiveStep(step);
          }
          return;
        }
        case 1: {
          const destinationLocationValidationResult = locationValidation(
            transportNeed.destinationLocation
          );
          if (
            !destinationLocationValidationResult.anyError &&
            areWizardLocationsIdentical(
              transportNeed.startLocation,
              transportNeed.destinationLocation,
              selectedStartLocationId,
              selectedDestLocationId,
              t("common.defaultCountry")
            )
          ) {
            destinationLocationValidationResult.sameAsStartError = true;
            destinationLocationValidationResult.sameAsStartErrorText = t(
              "validation.destinationMatchesStart"
            );
            destinationLocationValidationResult.anyError = true;
          }
          setDestinationLocationErrors(destinationLocationValidationResult);
          if (!destinationLocationValidationResult.anyError) {
            setActiveStep(step);
          }
          return;
        }
        case 2: {
          const transportNeedValidationResult = transportNeedValidation(transportNeed);
          const returnCheck = validateReturnTrip(
            returnTripEnabled,
            returnStartAt,
            transportNeed.startAt
          );
          setTransportNeedErrors(transportNeedValidationResult);
          setReturnStartAtError(returnCheck.errorKey ? t(returnCheck.errorKey) : undefined);
          if (!transportNeedValidationResult.anyError && returnCheck.valid) {
            setActiveStep(step);
          }
          return;
        }
      }

      return;
    } else {
      if (step === 0 && activeStep === steps.length) {
        setOutboundCreated(null);
      }
      setActiveStep(step);
    }
  };

  const renderStepItem = () => {
    switch (activeStep) {
      case 0:
        return (
          <LocationCreateEdit
            location={transportNeed.startLocation}
            locationErrors={startLocationErrors}
            setLocation={editStartLocation}
            savedLocations={savedLocations}
            selectedLocationId={selectedStartLocationId}
            onSelectSavedLocation={(locationId) => {
              setSaveStartLocationToProfile(false);
              selectSavedStartLocation(locationId);
            }}
            saveToProfile={saveStartLocationToProfile}
            onSaveToProfileChange={(checked) => {
              setOutboundCreated(null);
              setSaveStartLocationToProfile(checked);
            }}
          />
        );
      case 1:
        return (
          <LocationCreateEdit
            location={transportNeed.destinationLocation}
            locationErrors={destinationLocationErrors}
            setLocation={handleEditDestinationLocation}
            savedLocations={savedLocations}
            selectedLocationId={selectedDestLocationId}
            onSelectSavedLocation={(locationId) => {
              clearDestinationSameAsStartError();
              setSaveDestLocationToProfile(false);
              selectSavedDestLocation(locationId);
            }}
            saveToProfile={saveDestLocationToProfile}
            onSaveToProfileChange={(checked) => {
              setOutboundCreated(null);
              setSaveDestLocationToProfile(checked);
            }}
          />
        );
      case 2:
        return (
          <>
            <TransportNeedMainCreateEdit
              errors={transportNeedErrors}
              transportNeed={transportNeed}
              setTransportNeed={editTransportNeed}
            />
            <ReturnTripSection
              enabled={returnTripEnabled}
              onToggle={(checked) => {
                setReturnTripEnabled(checked);
                if (!checked) {
                  setReturnStartAt(null);
                  setReturnStartAtError(undefined);
                }
              }}
              returnStartAt={returnStartAt}
              onReturnStartAtChange={(nextDate) => {
                setReturnStartAt(nextDate);
                setReturnStartAtError(undefined);
              }}
              errorText={returnStartAtError}
            />
            <RecurrenceDatePicker
              dates={recurrenceDates}
              onChange={(nextDates) => {
                setOutboundCreated(null);
                setRecurrenceDates(nextDates);
              }}
              scheduleName={scheduleName}
              onScheduleNameChange={(nextName) => {
                setOutboundCreated(null);
                setScheduleName(nextName);
              }}
            />
          </>
        );
      default:
        return (
          <TransportNeedCreateEditSummary
            transportNeed={transportNeed}
            recurrenceDates={recurrenceDates}
            scheduleName={scheduleName}
            returnTripStartAt={returnTripEnabled ? returnStartAt : null}
          />
        );
    }
  };

  const addItem = async () => {
    setSubmitError(null);
    setEmailVerificationRequired(false);
    if (
      areWizardLocationsIdentical(
        transportNeed.startLocation,
        transportNeed.destinationLocation,
        selectedStartLocationId,
        selectedDestLocationId,
        t("common.defaultCountry")
      )
    ) {
      showSubmitError(t("validation.destinationMatchesStart"));
      return;
    }
    if (!transportNeed.startAt) {
      showSubmitError(t("validation.startAtRequired"));
      return;
    }
    if (typeof transportNeed.personCount !== "number" || transportNeed.personCount < 1) {
      showSubmitError(t("validation.personCountRequired"));
      return;
    }
    const returnCheck = validateReturnTrip(returnTripEnabled, returnStartAt, transportNeed.startAt);
    if (!returnCheck.valid) {
      const msg = returnCheck.errorKey ? t(returnCheck.errorKey) : t("wizard.saveFailed");
      setReturnStartAtError(msg);
      showSubmitError(msg);
      return;
    }

    const defaultCountry = t("common.defaultCountry");
    const token = appState.auth.token!;

    let createdOutbound = outboundCreated;
    if (!createdOutbound) {
      const outboundPayload: CreateUpdateTransportNeedModel = {
        startLocationId: selectedStartLocationId || null,
        destinationLocationId: selectedDestLocationId || null,
        startLocation: selectedStartLocationId
          ? undefined
          : toCreateLocationPayload(transportNeed.startLocation, defaultCountry),
        destinationLocation: selectedDestLocationId
          ? undefined
          : toCreateLocationPayload(transportNeed.destinationLocation, defaultCountry),
        saveStartLocationToProfile: !selectedStartLocationId && saveStartLocationToProfile,
        saveDestinationLocationToProfile: !selectedDestLocationId && saveDestLocationToProfile,
        personCount: transportNeed.personCount,
        price: transportNeed.price ?? 0,
        isAd: transportNeed.isAd,
        description: transportNeed.description || null,
        startAt: transportNeed.startAt.toISOString(),
        luggageSize: transportNeed.luggageSize ?? null,
        petsAllowed: transportNeed.petsAllowed ?? null,
        smokingAllowed: transportNeed.smokingAllowed ?? null,
        flexiblePickup: transportNeed.flexiblePickup ?? null,
        recurrenceDates: recurrenceDates.length > 0 ? recurrenceDates : null,
        scheduleName:
          recurrenceDates.length > 0 && scheduleName.trim() ? scheduleName.trim() : null,
      };

      const transportNeedResult = await BaseService.post<TransportNeedModel>(
        outboundPayload,
        CTransportNeeds,
        token
      );
      if (!transportNeedResult.ok || !transportNeedResult.data) {
        if (isEmailVerificationRequiredError(transportNeedResult)) {
          showEmailVerificationRequired();
        } else {
          showSubmitError(transportNeedResult.messages?.join(" ") ?? t("wizard.saveFailed"));
        }
        return;
      }
      createdOutbound = transportNeedResult.data;
    }

    if (returnTripEnabled && returnStartAt) {
      const {
        startLocationId: returnStartLocationId,
        destinationLocationId: returnDestLocationId,
      } = resolveReturnLocationIds(
        selectedStartLocationId,
        selectedDestLocationId,
        createdOutbound,
        {
          startSavedToProfile: saveStartLocationToProfile,
          destSavedToProfile: saveDestLocationToProfile,
        }
      );
      const returnPayload: CreateUpdateTransportNeedModel = {
        startLocationId: returnStartLocationId,
        destinationLocationId: returnDestLocationId,
        startLocation: returnStartLocationId
          ? undefined
          : toCreateLocationPayload(transportNeed.destinationLocation, defaultCountry),
        destinationLocation: returnDestLocationId
          ? undefined
          : toCreateLocationPayload(transportNeed.startLocation, defaultCountry),
        saveStartLocationToProfile: false,
        saveDestinationLocationToProfile: false,
        personCount: transportNeed.personCount,
        price: transportNeed.price ?? 0,
        isAd: transportNeed.isAd,
        description: transportNeed.description || null,
        startAt: returnStartAt.toISOString(),
        luggageSize: transportNeed.luggageSize ?? null,
        petsAllowed: transportNeed.petsAllowed ?? null,
        smokingAllowed: transportNeed.smokingAllowed ?? null,
        flexiblePickup: transportNeed.flexiblePickup ?? null,
        recurrenceDates: null,
        scheduleName: null,
      };

      const returnResult = await BaseService.post<TransportNeedModel>(
        returnPayload,
        CTransportNeeds,
        token
      );
      if (!returnResult.ok || !returnResult.data) {
        setOutboundCreated(createdOutbound);
        if (isEmailVerificationRequiredError(returnResult)) {
          showEmailVerificationRequired();
        } else {
          showSubmitError(
            t("wizard.returnTrip.partialFailure", {
              error: returnResult.messages?.join(" ") ?? t("wizard.saveFailed"),
            })
          );
        }
        return;
      }
    }

    showSnackbar(t("wizard.createdSuccess"), "success");
    if (createdOutbound.id && transportNeed.isAd) {
      const suggestionsRes = await TransportService.getSuggestions(
        "Need",
        createdOutbound.id,
        token,
        1,
        5
      );
      if (suggestionsRes?.ok && suggestionsRes.data && suggestionsRes.data.totalCount > 0) {
        setPostCreateState({
          adId: createdOutbound.id,
          originCity: createdOutbound.startLocation?.city ?? transportNeed.startLocation.city,
          destinationCity:
            createdOutbound.destinationLocation?.city ?? transportNeed.destinationLocation.city,
          items: suggestionsRes.data.items,
          totalCount: suggestionsRes.data.totalCount,
        });
        return;
      }
    }
    navigate("/transportneeds");
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" sx={{ mb: 2, px: 2 }}>
            {t("ads.needsCta")}
          </Typography>
          {postCreateState ? (
            <Stack spacing={2}>
              <Alert severity="success">{t("wizard.createdSuccess")}</Alert>
              <OppositeSideSuggestionsCard
                sourceAdType="Need"
                items={postCreateState.items}
                totalCount={postCreateState.totalCount}
                originCity={postCreateState.originCity}
                destinationCity={postCreateState.destinationCity}
              />
              <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
                <Button
                  variant="contained"
                  component={RouterLink}
                  to={`/transportneeds/${postCreateState.adId}`}
                >
                  {t("ads.suggestions.viewCreatedListing")}
                </Button>
                <Button variant="outlined" component={RouterLink} to="/transportneeds">
                  {t("ads.suggestions.backToListings")}
                </Button>
              </Stack>
            </Stack>
          ) : (
            <>
              {activeStep <= 1 ? (
                <RouteSwapBar
                  startLocation={transportNeed.startLocation}
                  destinationLocation={transportNeed.destinationLocation}
                  onSwap={swapLocations}
                />
              ) : null}
              <AddStepper
                steps={steps}
                stepItem={renderStepItem()}
                activeStep={activeStep}
                setActiveStep={setStep}
                submit={addItem}
                feedback={
                  <WizardSubmitFeedback
                    jwt={appState.auth.token}
                    emailVerificationRequired={emailVerificationRequired}
                    submitError={submitError}
                    triggerCount={feedbackTriggerCount}
                  />
                }
              />
            </>
          )}
        </CardContent>
      </Card>
    </Container>
  );
};

export default TransportNeedCreateEdit;
