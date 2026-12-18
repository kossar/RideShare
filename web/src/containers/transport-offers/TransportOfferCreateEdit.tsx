import { Alert, Button, Card, CardContent, Container, Stack, Typography } from "@mui/material";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { Link as RouterLink, useNavigate } from "react-router-dom";
import type {
  CreateUpdateTransportOfferModel,
  TransportAdListModel,
  TransportOfferModel,
  VehicleModel,
} from "../../api/types";
import LocationCreateEdit from "../../components/LocationCreateEdit";
import WizardSubmitFeedback from "../../components/ads/WizardSubmitFeedback";
import OppositeSideSuggestionsCard from "../../components/ads/OppositeSideSuggestionsCard";
import RecurrenceDatePicker from "../../components/ads/RecurrenceDatePicker";
import ReturnTripSection from "../../components/ads/ReturnTripSection";
import RouteSwapBar from "../../components/ads/RouteSwapBar";
import StopLocationsEditor, { type StopRowError } from "../../components/ads/StopLocationsEditor";
import AddStepper from "../../components/stepper/AddStepper";
import TransportOfferCreateEditSummary from "../../components/TransportOfferCreateEditSummary";
import TransportOfferMainCreateEdit from "../../components/TransportOfferMainCreateEdit";
import VehicleCreateEdit from "../../components/VehicleCreateEdit";
import { CTransportOffers, CVehicles } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { useSnackbar } from "../../context/SnackbarContext";
import {
  areWizardLocationsIdentical,
  resolveReturnLocationIds,
  reverseStopLocations,
  toCreateLocationPayload,
  toStopLocationPayloads,
  validateReturnTrip,
} from "../../helpers/adWizardHelpers";
import { CreateInitialObjects } from "../../helpers/CreateInitialObjects";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { useWizardLocations } from "../../hooks/useWizardLocations";
import { BaseService, isEmailVerificationRequiredError } from "../../services/BaseService";
import { TransportService } from "../../services/TransportService";
import type { LocationDraft, TransportOfferDraft, VehicleDraft } from "../../types/adWizardTypes";
import {
  locationValidation,
  transportOfferValidation,
  validateStopLocations,
  vehicleValidation,
} from "../../validation/schemas";

const initialTransportOffer = CreateInitialObjects.initTransportOffer();

const TransportOfferCreateEdit = () => {
  const { t } = useTranslation();
  const appState = useContext(AppContext);
  const { showSnackbar } = useSnackbar();
  const navigate = useNavigate();

  const steps = useMemo(
    () => [
      t("wizard.steps.startLocation"),
      t("wizard.steps.destinationLocation"),
      t("wizard.steps.vehicle"),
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
  const [transportOffer, setTransportOffer] = useState(initialTransportOffer);
  const [transportOfferErrors, setTransportOfferErrors] = useState(() =>
    ValidationInitializer.initialTransportOfferValidationState()
  );
  const [startLocationErrors, setStartLocationErrors] = useState(() =>
    ValidationInitializer.initialLocationValidationState()
  );
  const [destinationLocationErrors, setDestinationLocationErrors] = useState(() =>
    ValidationInitializer.initialLocationValidationState()
  );
  const [vehicleErrors, setVehicleErrors] = useState(() =>
    ValidationInitializer.initialVehicleValidationState()
  );
  const [savedVehicles, setSavedVehicles] = useState<VehicleModel[]>([]);
  const [selectedVehicleId, setSelectedVehicleId] = useState("");
  const userEditedVehicleRef = useRef(false);
  const userEditedSeatsRef = useRef(false);
  const [saveStartLocationToProfile, setSaveStartLocationToProfile] = useState(false);
  const [saveDestLocationToProfile, setSaveDestLocationToProfile] = useState(false);
  const [saveVehicleToProfile, setSaveVehicleToProfile] = useState(false);
  const [recurrenceDates, setRecurrenceDates] = useState<string[]>([]);
  const [scheduleName, setScheduleName] = useState("");
  const [returnTripEnabled, setReturnTripEnabled] = useState(false);
  const [returnStartAt, setReturnStartAt] = useState<Date | null>(null);
  const [returnStartAtError, setReturnStartAtError] = useState<string | undefined>(undefined);
  const [stopLocationsErrors, setStopLocationsErrors] = useState<StopRowError[]>([]);
  const [outboundCreated, setOutboundCreated] = useState<TransportOfferModel | null>(null);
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
      setTransportOffer((curr) =>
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
      setTransportOffer((curr) =>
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
    setTransportOffer((curr) => ({
      ...curr,
      startLocation: curr.destinationLocation,
      destinationLocation: curr.startLocation,
      stopLocations: reverseStopLocations(curr.stopLocations),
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

  useEffect(() => {
    const token = appState.auth.token;
    if (!token) return;
    const controller = new AbortController();
    const loadVehicles = async () => {
      const vehRes = await BaseService.getPaged<VehicleModel>(
        `${CVehicles}?page=1&pageSize=50`,
        token,
        controller.signal
      );
      if (controller.signal.aborted || vehRes.aborted) {
        return;
      }
      if (vehRes.ok && vehRes.data) {
        const vehicles = vehRes.data.items;
        setSavedVehicles(vehicles);
        const defaultVehicle = vehicles[0];
        if (defaultVehicle?.id && !userEditedVehicleRef.current) {
          setSelectedVehicleId(defaultVehicle.id);
          setSaveVehicleToProfile(false);
          setTransportOffer((curr) =>
            curr.vehicle.number.trim()
              ? curr
              : {
                  ...curr,
                  availableSeatCount:
                    !userEditedSeatsRef.current &&
                    typeof defaultVehicle.defaultSeatCount === "number" &&
                    defaultVehicle.defaultSeatCount >= 1
                      ? defaultVehicle.defaultSeatCount
                      : curr.availableSeatCount,
                  vehicle: {
                    make: defaultVehicle.make ?? "",
                    model: defaultVehicle.model ?? "",
                    color: defaultVehicle.color ?? "",
                    defaultSeatCount: defaultVehicle.defaultSeatCount ?? null,
                    number: defaultVehicle.number ?? "",
                  },
                }
          );
        }
      }
    };
    void loadVehicles();
    return () => {
      controller.abort();
    };
  }, [appState.auth.token]);

  const editVehicle = useCallback((vehicle: VehicleDraft): void => {
    userEditedVehicleRef.current = true;
    setOutboundCreated(null);
    setSelectedVehicleId("");
    setTransportOffer((prev) => ({
      ...prev,
      availableSeatCount:
        !userEditedSeatsRef.current &&
        typeof vehicle.defaultSeatCount === "number" &&
        vehicle.defaultSeatCount >= 1 &&
        vehicle.defaultSeatCount <= 50
          ? vehicle.defaultSeatCount
          : prev.availableSeatCount,
      vehicle,
    }));
  }, []);

  const selectSavedVehicle = useCallback(
    (vehicleId: string): void => {
      userEditedVehicleRef.current = true;
      setOutboundCreated(null);
      setSelectedVehicleId(vehicleId);
      setSaveVehicleToProfile(false);
      const found = savedVehicles.find((v) => v.id === vehicleId);
      if (found) {
        setTransportOffer((prev) => ({
          ...prev,
          availableSeatCount:
            !userEditedSeatsRef.current &&
            typeof found.defaultSeatCount === "number" &&
            found.defaultSeatCount >= 1
              ? found.defaultSeatCount
              : prev.availableSeatCount,
          vehicle: {
            make: found.make ?? "",
            model: found.model ?? "",
            color: found.color ?? "",
            defaultSeatCount: found.defaultSeatCount ?? null,
            number: found.number ?? "",
          },
        }));
      }
    },
    [savedVehicles]
  );

  const editTransportOffer = useCallback((newTransportOffer: TransportOfferDraft): void => {
    setOutboundCreated(null);
    setTransportOffer((prev) => {
      if (newTransportOffer.availableSeatCount !== prev.availableSeatCount) {
        userEditedSeatsRef.current = true;
      }
      return newTransportOffer;
    });
  }, []);

  const setStep = (step: number) => {
    setSubmitError(null);
    if (step > activeStep) {
      switch (step - 1) {
        case 0: {
          const startLocationValidationResult = locationValidation(transportOffer.startLocation);
          setStartLocationErrors(startLocationValidationResult);

          if (!startLocationValidationResult.anyError) {
            setActiveStep(step);
          }
          return;
        }
        case 1: {
          const destinationLocationValidationResult = locationValidation(
            transportOffer.destinationLocation
          );
          if (
            !destinationLocationValidationResult.anyError &&
            areWizardLocationsIdentical(
              transportOffer.startLocation,
              transportOffer.destinationLocation,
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
          const vehicleValidationResult = vehicleValidation(transportOffer.vehicle);
          setVehicleErrors(vehicleValidationResult);
          if (!vehicleValidationResult.anyError) {
            setActiveStep(step);
          }
          return;
        }
        case 3: {
          const transportOfferValidationResult = transportOfferValidation(transportOffer);
          const returnCheck = validateReturnTrip(
            returnTripEnabled,
            returnStartAt,
            transportOffer.startAt
          );
          const stopsCheck = validateStopLocations(transportOffer.stopLocations, t);
          setTransportOfferErrors(transportOfferValidationResult);
          setReturnStartAtError(returnCheck.errorKey ? t(returnCheck.errorKey) : undefined);
          setStopLocationsErrors(stopsCheck.rowErrors);
          if (!transportOfferValidationResult.anyError && returnCheck.valid && stopsCheck.valid) {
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
            location={transportOffer.startLocation}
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
            location={transportOffer.destinationLocation}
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
          <VehicleCreateEdit
            vehicle={transportOffer.vehicle}
            vehicleErrors={vehicleErrors}
            setVehicle={editVehicle}
            savedVehicles={savedVehicles}
            selectedVehicleId={selectedVehicleId}
            onSelectSavedVehicle={selectSavedVehicle}
            saveToProfile={saveVehicleToProfile}
            onSaveToProfileChange={(checked) => {
              setOutboundCreated(null);
              setSaveVehicleToProfile(checked);
            }}
          />
        );
      case 3:
        return (
          <>
            <TransportOfferMainCreateEdit
              errors={transportOfferErrors}
              transportOffer={transportOffer}
              setTransportOffer={editTransportOffer}
            />
            <StopLocationsEditor
              stops={transportOffer.stopLocations}
              errors={stopLocationsErrors}
              onChange={(nextStops) => {
                setOutboundCreated(null);
                setStopLocationsErrors([]);
                setTransportOffer((prev) => ({ ...prev, stopLocations: nextStops }));
              }}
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
          <TransportOfferCreateEditSummary
            transportOffer={transportOffer}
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
        transportOffer.startLocation,
        transportOffer.destinationLocation,
        selectedStartLocationId,
        selectedDestLocationId,
        t("common.defaultCountry")
      )
    ) {
      showSubmitError(t("validation.destinationMatchesStart"));
      return;
    }
    if (!transportOffer.startAt) {
      showSubmitError(t("validation.startAtRequired"));
      return;
    }
    if (
      typeof transportOffer.availableSeatCount !== "number" ||
      transportOffer.availableSeatCount < 1
    ) {
      showSubmitError(t("validation.seatCountRequired"));
      return;
    }
    const returnCheck = validateReturnTrip(
      returnTripEnabled,
      returnStartAt,
      transportOffer.startAt
    );
    if (!returnCheck.valid) {
      const msg = returnCheck.errorKey ? t(returnCheck.errorKey) : t("wizard.saveFailed");
      setReturnStartAtError(msg);
      showSubmitError(msg);
      return;
    }

    const defaultCountry = t("common.defaultCountry");
    const token = appState.auth.token!;
    const vehiclePayload = selectedVehicleId
      ? undefined
      : {
          make: transportOffer.vehicle.make || null,
          model: transportOffer.vehicle.model || null,
          color: transportOffer.vehicle.color?.trim() || null,
          defaultSeatCount:
            typeof transportOffer.vehicle.defaultSeatCount === "number" &&
            Number.isFinite(transportOffer.vehicle.defaultSeatCount)
              ? transportOffer.vehicle.defaultSeatCount
              : null,
          number: transportOffer.vehicle.number,
        };

    let createdOutbound = outboundCreated;
    const outboundStops = toStopLocationPayloads(transportOffer.stopLocations);
    if (!createdOutbound) {
      const outboundPayload: CreateUpdateTransportOfferModel = {
        startLocationId: selectedStartLocationId || null,
        destinationLocationId: selectedDestLocationId || null,
        vehicleId: selectedVehicleId || null,
        startLocation: selectedStartLocationId
          ? undefined
          : toCreateLocationPayload(transportOffer.startLocation, defaultCountry),
        destinationLocation: selectedDestLocationId
          ? undefined
          : toCreateLocationPayload(transportOffer.destinationLocation, defaultCountry),
        stopLocations: outboundStops.length > 0 ? outboundStops : null,
        vehicle: vehiclePayload,
        saveStartLocationToProfile: !selectedStartLocationId && saveStartLocationToProfile,
        saveDestinationLocationToProfile: !selectedDestLocationId && saveDestLocationToProfile,
        saveVehicleToProfile: !selectedVehicleId && saveVehicleToProfile,
        availableSeatCount: transportOffer.availableSeatCount,
        price: transportOffer.price ?? 0,
        acceptedPaymentMethods: transportOffer.acceptedPaymentMethods ?? [],
        paymentInstructions: transportOffer.paymentInstructions?.trim() || null,
        isAd: transportOffer.isAd,
        description: transportOffer.description || null,
        startAt: transportOffer.startAt.toISOString(),
        luggageSize: transportOffer.luggageSize ?? null,
        petsAllowed: transportOffer.petsAllowed ?? null,
        smokingAllowed: transportOffer.smokingAllowed ?? null,
        flexiblePickup: transportOffer.flexiblePickup ?? null,
        instantBookEnabled: Boolean(transportOffer.instantBookEnabled),
        instantBookVerifiedOnly: Boolean(
          transportOffer.instantBookEnabled && transportOffer.instantBookVerifiedOnly
        ),
        instantBookExcludeRecentNoShows: Boolean(
          transportOffer.instantBookEnabled && transportOffer.instantBookExcludeRecentNoShows
        ),
        instantBookMinRating: transportOffer.instantBookEnabled
          ? (transportOffer.instantBookMinRating ?? null)
          : null,
        recurrenceDates: recurrenceDates.length > 0 ? recurrenceDates : null,
        scheduleName:
          recurrenceDates.length > 0 && scheduleName.trim() ? scheduleName.trim() : null,
      };

      const transportOfferResult = await BaseService.post<TransportOfferModel>(
        outboundPayload,
        CTransportOffers,
        token
      );
      if (!transportOfferResult.ok || !transportOfferResult.data) {
        if (isEmailVerificationRequiredError(transportOfferResult)) {
          showEmailVerificationRequired();
        } else {
          showSubmitError(transportOfferResult.messages?.join(" ") ?? t("wizard.saveFailed"));
        }
        return;
      }
      createdOutbound = transportOfferResult.data;
    }

    if (returnTripEnabled && returnStartAt) {
      const canReuseOutboundVehicle = Boolean(selectedVehicleId) || saveVehicleToProfile;
      const returnVehicleId = canReuseOutboundVehicle
        ? selectedVehicleId || createdOutbound.vehicleId || null
        : null;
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
      const returnStops = toStopLocationPayloads(
        reverseStopLocations(transportOffer.stopLocations)
      );
      const returnPayload: CreateUpdateTransportOfferModel = {
        startLocationId: returnStartLocationId,
        destinationLocationId: returnDestLocationId,
        vehicleId: returnVehicleId,
        startLocation: returnStartLocationId
          ? undefined
          : toCreateLocationPayload(transportOffer.destinationLocation, defaultCountry),
        destinationLocation: returnDestLocationId
          ? undefined
          : toCreateLocationPayload(transportOffer.startLocation, defaultCountry),
        stopLocations: returnStops.length > 0 ? returnStops : null,
        vehicle: returnVehicleId ? undefined : vehiclePayload,
        saveStartLocationToProfile: false,
        saveDestinationLocationToProfile: false,
        saveVehicleToProfile: false,
        availableSeatCount: transportOffer.availableSeatCount,
        price: transportOffer.price ?? 0,
        acceptedPaymentMethods: transportOffer.acceptedPaymentMethods ?? [],
        paymentInstructions: transportOffer.paymentInstructions?.trim() || null,
        isAd: transportOffer.isAd,
        description: transportOffer.description || null,
        startAt: returnStartAt.toISOString(),
        luggageSize: transportOffer.luggageSize ?? null,
        petsAllowed: transportOffer.petsAllowed ?? null,
        smokingAllowed: transportOffer.smokingAllowed ?? null,
        flexiblePickup: transportOffer.flexiblePickup ?? null,
        instantBookEnabled: Boolean(transportOffer.instantBookEnabled),
        instantBookVerifiedOnly: Boolean(
          transportOffer.instantBookEnabled && transportOffer.instantBookVerifiedOnly
        ),
        instantBookExcludeRecentNoShows: Boolean(
          transportOffer.instantBookEnabled && transportOffer.instantBookExcludeRecentNoShows
        ),
        instantBookMinRating: transportOffer.instantBookEnabled
          ? (transportOffer.instantBookMinRating ?? null)
          : null,
        recurrenceDates: null,
        scheduleName: null,
      };

      const returnResult = await BaseService.post<TransportOfferModel>(
        returnPayload,
        CTransportOffers,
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
    if (createdOutbound.id && transportOffer.isAd) {
      const suggestionsRes = await TransportService.getSuggestions(
        "Offer",
        createdOutbound.id,
        token,
        1,
        5
      );
      if (suggestionsRes?.ok && suggestionsRes.data && suggestionsRes.data.totalCount > 0) {
        setPostCreateState({
          adId: createdOutbound.id,
          originCity: createdOutbound.startLocation?.city ?? transportOffer.startLocation.city,
          destinationCity:
            createdOutbound.destinationLocation?.city ?? transportOffer.destinationLocation.city,
          items: suggestionsRes.data.items,
          totalCount: suggestionsRes.data.totalCount,
        });
        return;
      }
    }
    navigate("/transportoffers");
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" sx={{ mb: 2, px: 2 }}>
            {t("ads.offersCta")}
          </Typography>
          {postCreateState ? (
            <Stack spacing={2}>
              <Alert severity="success">{t("wizard.createdSuccess")}</Alert>
              <OppositeSideSuggestionsCard
                sourceAdType="Offer"
                items={postCreateState.items}
                totalCount={postCreateState.totalCount}
                originCity={postCreateState.originCity}
                destinationCity={postCreateState.destinationCity}
              />
              <Stack direction="row" spacing={1.5} flexWrap="wrap" useFlexGap>
                <Button
                  variant="contained"
                  component={RouterLink}
                  to={`/transportoffers/${postCreateState.adId}`}
                >
                  {t("ads.suggestions.viewCreatedListing")}
                </Button>
                <Button variant="outlined" component={RouterLink} to="/transportoffers">
                  {t("ads.suggestions.backToListings")}
                </Button>
              </Stack>
            </Stack>
          ) : (
            <>
              {activeStep <= 1 ? (
                <RouteSwapBar
                  startLocation={transportOffer.startLocation}
                  destinationLocation={transportOffer.destinationLocation}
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

export default TransportOfferCreateEdit;
