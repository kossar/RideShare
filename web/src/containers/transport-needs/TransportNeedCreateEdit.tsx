import { Alert, Card, CardContent, Container, Typography } from "@mui/material";
import { useCallback, useContext, useEffect, useMemo, useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import type {
  CreateUpdateLocationModel,
  CreateUpdateTransportNeedModel,
  TransportNeedModel,
} from "../../api/types";
import LocationCreateEdit from "../../components/LocationCreateEdit";
import RecurrenceDatePicker from "../../components/ads/RecurrenceDatePicker";
import TransportNeedMainCreateEdit from "../../components/TransportNeedMainCreateEdit";
import AddStepper from "../../components/stepper/AddStepper";
import TransportNeedCreateEditSummary from "../../components/TransportNeedCreateEditSummary";
import { CLocations, CTransportNeeds } from "../../configuration";
import { AppContext } from "../../context/AppContext";
import { CreateInitialObjects } from "../../helpers/CreateInitialObjects";
import { ValidationInitializer } from "../../helpers/ValidationInitializer";
import { BaseService } from "../../services/BaseService";
import type { LocationDraft, TransportNeedDraft } from "../../types/adWizardTypes";
import { locationValidation, transportNeedValidation } from "../../validation/schemas";

const initialTransportNeed = CreateInitialObjects.initTransportNeed();

const TransportNeedCreateEdit = () => {
  const { t } = useTranslation();
  const appState = useContext(AppContext);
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
  const [savedLocations, setSavedLocations] = useState<CreateUpdateLocationModel[]>([]);
  const [selectedStartLocationId, setSelectedStartLocationId] = useState("");
  const [selectedDestLocationId, setSelectedDestLocationId] = useState("");
  const [recurrenceDates, setRecurrenceDates] = useState<string[]>([]);
  const [scheduleName, setScheduleName] = useState("");
  const [submitError, setSubmitError] = useState<string | null>(null);

  useEffect(() => {
    const token = appState.auth.token;
    if (!token) return;
    let active = true;
    const loadSaved = async () => {
      const res = await BaseService.getPaged<CreateUpdateLocationModel>(
        `${CLocations}?page=1&pageSize=50`,
        token
      );
      if (active && res.ok && res.data) {
        setSavedLocations(res.data.items);
      }
    };
    void loadSaved();
    return () => {
      active = false;
    };
  }, [appState.auth.token]);

  const editStartLocation = useCallback((location: LocationDraft): void => {
    setSelectedStartLocationId("");
    setTransportNeed((prev) => ({ ...prev, startLocation: location }));
  }, []);

  const editDestinationLocation = useCallback((location: LocationDraft): void => {
    setSelectedDestLocationId("");
    setTransportNeed((prev) => ({ ...prev, destinationLocation: location }));
  }, []);

  const selectSavedStartLocation = useCallback(
    (locationId: string): void => {
      setSelectedStartLocationId(locationId);
      const found = savedLocations.find((l) => l.id === locationId);
      if (found) {
        setTransportNeed((prev) => ({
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
        setTransportNeed((prev) => ({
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

  const editTransportNeed = useCallback((newTransportNeed: TransportNeedDraft): void => {
    setTransportNeed(newTransportNeed);
  }, []);

  const setStep = (step: number) => {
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
          setDestinationLocationErrors(destinationLocationValidationResult);
          if (!destinationLocationValidationResult.anyError) {
            setActiveStep(step);
          }
          return;
        }
        case 2: {
          const transportNeedValidationResult = transportNeedValidation(transportNeed);

          setTransportNeedErrors(transportNeedValidationResult);
          if (!transportNeedValidationResult.anyError) {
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
            location={transportNeed.startLocation}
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
            location={transportNeed.destinationLocation}
            locationErrors={destinationLocationErrors}
            setLocation={editDestinationLocation}
            savedLocations={savedLocations}
            selectedLocationId={selectedDestLocationId}
            onSelectSavedLocation={selectSavedDestLocation}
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
          <TransportNeedCreateEditSummary
            transportNeed={transportNeed}
            recurrenceDates={recurrenceDates}
            scheduleName={scheduleName}
          />
        );
    }
  };

  const addItem = async () => {
    setSubmitError(null);
    if (!transportNeed.startAt) {
      setSubmitError(t("validation.startAtRequired"));
      return;
    }
    const defaultCountry = t("common.defaultCountry");
    const payload: CreateUpdateTransportNeedModel = {
      startLocationId: selectedStartLocationId || null,
      destinationLocationId: selectedDestLocationId || null,
      startLocation: selectedStartLocationId
        ? undefined
        : {
            country: transportNeed.startLocation.country || defaultCountry,
            province: transportNeed.startLocation.province || null,
            city: transportNeed.startLocation.city,
            address: transportNeed.startLocation.address,
            description: transportNeed.startLocation.description || null,
            latitude: transportNeed.startLocation.latitude ?? null,
            longitude: transportNeed.startLocation.longitude ?? null,
          },
      destinationLocation: selectedDestLocationId
        ? undefined
        : {
            country: transportNeed.destinationLocation.country || defaultCountry,
            province: transportNeed.destinationLocation.province || null,
            city: transportNeed.destinationLocation.city,
            address: transportNeed.destinationLocation.address,
            description: transportNeed.destinationLocation.description || null,
            latitude: transportNeed.destinationLocation.latitude ?? null,
            longitude: transportNeed.destinationLocation.longitude ?? null,
          },
      personCount: transportNeed.personCount,
      price: transportNeed.price,
      isAd: transportNeed.isAd,
      description: transportNeed.description || null,
      startAt: transportNeed.startAt.toISOString(),
      luggageSize: transportNeed.luggageSize ?? null,
      petsAllowed: transportNeed.petsAllowed ?? null,
      smokingAllowed: transportNeed.smokingAllowed ?? null,
      flexiblePickup: transportNeed.flexiblePickup ?? null,
      recurrenceDates: recurrenceDates.length > 0 ? recurrenceDates : null,
      scheduleName: recurrenceDates.length > 0 && scheduleName.trim() ? scheduleName.trim() : null,
    };

    const transportNeedResult = await BaseService.post<TransportNeedModel>(
      payload,
      CTransportNeeds,
      appState.auth.token!
    );
    if (transportNeedResult.ok && transportNeedResult.data) {
      navigate("/transportneeds");
    } else {
      setSubmitError(transportNeedResult.messages?.join(" ") ?? t("wizard.saveFailed"));
    }
  };

  return (
    <Container maxWidth="sm" component="div">
      <Card sx={{ my: 6 }}>
        <CardContent>
          <Typography variant="h4" component="h1" sx={{ mb: 2, px: 2 }}>
            {t("ads.needsCta")}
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

export default TransportNeedCreateEdit;
