import { Alert, Card, CardContent, Container, Typography } from "@mui/material";
import { useCallback, useContext, useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import type {
  CreateUpdateLocationModel,
  CreateUpdateTransportOfferModel,
  TransportOfferModel,
  VehicleModel,
} from "../../api/types";
import LocationCreateEdit from "../../components/LocationCreateEdit";
import RecurrenceDatePicker from "../../components/ads/RecurrenceDatePicker";
import AddStepper from "../../components/stepper/AddStepper";
import TransportOfferCreateEditSummary from "../../components/TransportOfferCreateEditSummary";
import TransportOfferMainCreateEdit from "../../components/TransportOfferMainCreateEdit";
import VehicleCreateEdit from "../../components/VehicleCreateEdit";
import { CLocations, CTransportOffers, CVehicles } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { CreateInitialObjects } from "../../helpers/CreateInitialObjects";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { BaseService } from "../../services/BaseService";
import type { LocationDraft, TransportOfferDraft, VehicleDraft } from "../../types/adWizardTypes";
import {
  locationValidation,
  transportOfferValidation,
  vehicleValidation,
} from "../../validation/schemas";

const initialTransportOffer = CreateInitialObjects.initTransportOffer();

const TransportOfferCreateEdit = () => {
  const { t } = useTranslation();
  const appState = useContext(AppContext);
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
  const [savedLocations, setSavedLocations] = useState<CreateUpdateLocationModel[]>([]);
  const [savedVehicles, setSavedVehicles] = useState<VehicleModel[]>([]);
  const [selectedStartLocationId, setSelectedStartLocationId] = useState("");
  const [selectedDestLocationId, setSelectedDestLocationId] = useState("");
  const [selectedVehicleId, setSelectedVehicleId] = useState("");
  const userEditedVehicleRef = useRef(false);
  const [recurrenceDates, setRecurrenceDates] = useState<string[]>([]);
  const [scheduleName, setScheduleName] = useState("");
  const [submitError, setSubmitError] = useState<string | null>(null);

  useEffect(() => {
    const token = appState.auth.token;
    if (!token) return;
    const controller = new AbortController();
    const loadSaved = async () => {
      const [locRes, vehRes] = await Promise.all([
        BaseService.getPaged<CreateUpdateLocationModel>(
          `${CLocations}?page=1&pageSize=50`,
          token,
          controller.signal
        ),
        BaseService.getPaged<VehicleModel>(
          `${CVehicles}?page=1&pageSize=50`,
          token,
          controller.signal
        ),
      ]);
      if (controller.signal.aborted || locRes.aborted || vehRes.aborted) {
        return;
      }
      if (locRes.ok && locRes.data) setSavedLocations(locRes.data.items);
      if (vehRes.ok && vehRes.data) {
        const vehicles = vehRes.data.items;
        setSavedVehicles(vehicles);
        const defaultVehicle = vehicles[0];
        if (defaultVehicle?.id && !userEditedVehicleRef.current) {
          setSelectedVehicleId(defaultVehicle.id);
          setTransportOffer((curr) =>
            curr.vehicle.number.trim()
              ? curr
              : {
                  ...curr,
                  vehicle: {
                    make: defaultVehicle.make ?? "",
                    model: defaultVehicle.model ?? "",
                    number: defaultVehicle.number ?? "",
                  },
                }
          );
        }
      }
    };
    void loadSaved();
    return () => {
      controller.abort();
    };
  }, [appState.auth.token]);

  const editStartLocation = useCallback((location: LocationDraft): void => {
    setSelectedStartLocationId("");
    setTransportOffer((prev) => ({ ...prev, startLocation: location }));
  }, []);

  const editDestinationLocation = useCallback((location: LocationDraft): void => {
    setSelectedDestLocationId("");
    setTransportOffer((prev) => ({ ...prev, destinationLocation: location }));
  }, []);

  const editVehicle = useCallback((vehicle: VehicleDraft): void => {
    userEditedVehicleRef.current = true;
    setSelectedVehicleId("");
    setTransportOffer((prev) => ({ ...prev, vehicle }));
  }, []);

  const selectSavedStartLocation = useCallback(
    (locationId: string): void => {
      setSelectedStartLocationId(locationId);
      const found = savedLocations.find((l) => l.id === locationId);
      if (found) {
        setTransportOffer((prev) => ({
          ...prev,
          startLocation: {
            country: found.country ?? "",
            province: found.province ?? "",
            city: found.city ?? "",
            address: found.address ?? "",
            description: found.description ?? "",
            latitude: found.latitude ?? null,
            longitude: found.longitude ?? null,
          },
        }));
      }
    },
    [savedLocations]
  );

  const selectSavedDestLocation = useCallback(
    (locationId: string): void => {
      setSelectedDestLocationId(locationId);
      const found = savedLocations.find((l) => l.id === locationId);
      if (found) {
        setTransportOffer((prev) => ({
          ...prev,
          destinationLocation: {
            country: found.country ?? "",
            province: found.province ?? "",
            city: found.city ?? "",
            address: found.address ?? "",
            description: found.description ?? "",
            latitude: found.latitude ?? null,
            longitude: found.longitude ?? null,
          },
        }));
      }
    },
    [savedLocations]
  );

  const selectSavedVehicle = useCallback(
    (vehicleId: string): void => {
      userEditedVehicleRef.current = true;
      setSelectedVehicleId(vehicleId);
      const found = savedVehicles.find((v) => v.id === vehicleId);
      if (found) {
        setTransportOffer((prev) => ({
          ...prev,
          vehicle: {
            make: found.make ?? "",
            model: found.model ?? "",
            number: found.number ?? "",
          },
        }));
      }
    },
    [savedVehicles]
  );

  const editTransportOffer = useCallback((newTransportOffer: TransportOfferDraft): void => {
    setTransportOffer(newTransportOffer);
  }, []);

  const setStep = (step: number) => {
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

          setTransportOfferErrors(transportOfferValidationResult);
          if (!transportOfferValidationResult.anyError) {
            setActiveStep(step);
          }
          return;
        }
      }

      return;
    } else {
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
            onSelectSavedLocation={selectSavedStartLocation}
          />
        );
      case 1:
        return (
          <LocationCreateEdit
            location={transportOffer.destinationLocation}
            locationErrors={destinationLocationErrors}
            setLocation={editDestinationLocation}
            savedLocations={savedLocations}
            selectedLocationId={selectedDestLocationId}
            onSelectSavedLocation={selectSavedDestLocation}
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
            <RecurrenceDatePicker
              dates={recurrenceDates}
              onChange={setRecurrenceDates}
              scheduleName={scheduleName}
              onScheduleNameChange={setScheduleName}
            />
          </>
        );
      default:
        return (
          <TransportOfferCreateEditSummary
            transportOffer={transportOffer}
            recurrenceDates={recurrenceDates}
            scheduleName={scheduleName}
          />
        );
    }
  };

  const addItem = async () => {
    setSubmitError(null);
    if (!transportOffer.startAt) {
      setSubmitError(t("validation.startAtRequired"));
      return;
    }
    const defaultCountry = t("common.defaultCountry");
    const payload: CreateUpdateTransportOfferModel = {
      startLocationId: selectedStartLocationId || null,
      destinationLocationId: selectedDestLocationId || null,
      vehicleId: selectedVehicleId || null,
      startLocation: selectedStartLocationId
        ? undefined
        : {
            country: transportOffer.startLocation.country || defaultCountry,
            province: transportOffer.startLocation.province || null,
            city: transportOffer.startLocation.city,
            address: transportOffer.startLocation.address,
            description: transportOffer.startLocation.description || null,
            latitude: transportOffer.startLocation.latitude ?? null,
            longitude: transportOffer.startLocation.longitude ?? null,
          },
      destinationLocation: selectedDestLocationId
        ? undefined
        : {
            country: transportOffer.destinationLocation.country || defaultCountry,
            province: transportOffer.destinationLocation.province || null,
            city: transportOffer.destinationLocation.city,
            address: transportOffer.destinationLocation.address,
            description: transportOffer.destinationLocation.description || null,
            latitude: transportOffer.destinationLocation.latitude ?? null,
            longitude: transportOffer.destinationLocation.longitude ?? null,
          },
      vehicle: selectedVehicleId
        ? undefined
        : {
            make: transportOffer.vehicle.make || null,
            model: transportOffer.vehicle.model || null,
            number: transportOffer.vehicle.number,
          },
      availableSeatCount: transportOffer.availableSeatCount,
      price: transportOffer.price,
      isAd: transportOffer.isAd,
      description: transportOffer.description || null,
      startAt: transportOffer.startAt.toISOString(),
      luggageSize: transportOffer.luggageSize ?? null,
      petsAllowed: transportOffer.petsAllowed ?? null,
      smokingAllowed: transportOffer.smokingAllowed ?? null,
      flexiblePickup: transportOffer.flexiblePickup ?? null,
      recurrenceDates: recurrenceDates.length > 0 ? recurrenceDates : null,
      scheduleName: recurrenceDates.length > 0 && scheduleName.trim() ? scheduleName.trim() : null,
    };

    const transportOfferResult = await BaseService.post<TransportOfferModel>(
      payload,
      CTransportOffers,
      appState.auth.token!
    );
    if (transportOfferResult.ok && transportOfferResult.data) {
      navigate("/transportoffers");
    } else {
      setSubmitError(transportOfferResult.messages?.join(" ") ?? t("wizard.saveFailed"));
    }
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" sx={{ mb: 2, px: 2 }}>
            {t("ads.offersCta")}
          </Typography>
          {submitError ? (
            <Alert severity="error" sx={{ mb: 2 }}>
              {submitError}
            </Alert>
          ) : null}
          <AddStepper
            steps={steps}
            stepItem={renderStepItem()}
            activeStep={activeStep}
            setActiveStep={setStep}
            submit={addItem}
          />
        </CardContent>
      </Card>
    </Container>
  );
};

export default TransportOfferCreateEdit;
