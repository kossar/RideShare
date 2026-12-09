import { useCallback, useEffect, useRef, useState } from "react";
import type { CreateUpdateLocationModel, TransportAdListModel } from "../api/types";
import { CLocations, CTransportNeeds, CTransportOffers } from "../configuration";
import {
  deduplicateSavedLocations,
  pickDefaultSavedLocations,
  rankSavedLocations,
  toLocationDraft,
} from "../helpers/adWizardHelpers";
import { CreateInitialObjects } from "../helpers/CreateInitialObjects";
import { BaseService } from "../services/BaseService";
import type { LocationDraft } from "../types/adWizardTypes";

interface UseWizardLocationsOptions {
  token: string | null;
  onSetStartLocation: (location: LocationDraft, onlyIfEmpty?: boolean) => void;
  onSetDestLocation: (location: LocationDraft, onlyIfEmpty?: boolean) => void;
  onSwapLocations: () => void;
}

/**
 * Loads and ranks the user's saved locations, auto-preselects defaults for origin and
 * destination steps, and provides selection/swap handlers for ad creation wizards.
 */
export function useWizardLocations({
  token,
  onSetStartLocation,
  onSetDestLocation,
  onSwapLocations,
}: UseWizardLocationsOptions) {
  const [savedLocations, setSavedLocations] = useState<CreateUpdateLocationModel[]>([]);
  const [selectedStartLocationId, setSelectedStartLocationId] = useState("");
  const [selectedDestLocationId, setSelectedDestLocationId] = useState("");
  const userEditedStartRef = useRef(false);
  const userEditedDestRef = useRef(false);

  const onSetStartRef = useRef(onSetStartLocation);
  onSetStartRef.current = onSetStartLocation;
  const onSetDestRef = useRef(onSetDestLocation);
  onSetDestRef.current = onSetDestLocation;

  useEffect(() => {
    if (!token) return;
    const controller = new AbortController();

    const loadSaved = async () => {
      const [locSettled, offersSettled, needsSettled] = await Promise.allSettled([
        BaseService.getPaged<CreateUpdateLocationModel>(
          `${CLocations}?page=1&pageSize=50`,
          token,
          controller.signal
        ),
        BaseService.getPaged<TransportAdListModel>(
          `${CTransportOffers}/mine?page=1&pageSize=20`,
          token,
          controller.signal
        ),
        BaseService.getPaged<TransportAdListModel>(
          `${CTransportNeeds}/mine?page=1&pageSize=20`,
          token,
          controller.signal
        ),
      ]);

      if (controller.signal.aborted) {
        return;
      }

      const locRes = locSettled.status === "fulfilled" ? locSettled.value : null;
      if (!locRes || locRes.aborted || !locRes.ok || !locRes.data) {
        return;
      }

      const recentAds: TransportAdListModel[] = [
        ...(offersSettled.status === "fulfilled" &&
        offersSettled.value.ok &&
        offersSettled.value.data
          ? offersSettled.value.data.items
          : []),
        ...(needsSettled.status === "fulfilled" && needsSettled.value.ok && needsSettled.value.data
          ? needsSettled.value.data.items
          : []),
      ];

      const ranked = deduplicateSavedLocations(rankSavedLocations(locRes.data.items, recentAds));
      setSavedLocations(ranked);

      const defaults = pickDefaultSavedLocations(ranked);
      if (defaults.start?.id && !userEditedStartRef.current) {
        setSelectedStartLocationId(defaults.start.id);
        onSetStartRef.current(toLocationDraft(defaults.start), true);
      }
      if (defaults.destination?.id && !userEditedDestRef.current) {
        setSelectedDestLocationId(defaults.destination.id);
        onSetDestRef.current(toLocationDraft(defaults.destination), true);
      }
    };

    void loadSaved();
    return () => {
      controller.abort();
    };
  }, [token]);

  const editStartLocation = useCallback(
    (location: LocationDraft): void => {
      userEditedStartRef.current = true;
      setSelectedStartLocationId("");
      onSetStartLocation(location, false);
    },
    [onSetStartLocation]
  );

  const editDestinationLocation = useCallback(
    (location: LocationDraft): void => {
      userEditedDestRef.current = true;
      setSelectedDestLocationId("");
      onSetDestLocation(location, false);
    },
    [onSetDestLocation]
  );

  const selectSavedStartLocation = useCallback(
    (locationId: string): void => {
      userEditedStartRef.current = true;
      setSelectedStartLocationId(locationId);
      if (!locationId) {
        onSetStartLocation(CreateInitialObjects.initLocation(), false);
        return;
      }
      const found = savedLocations.find((l) => l.id === locationId);
      if (found) {
        onSetStartLocation(toLocationDraft(found), false);
      }
    },
    [savedLocations, onSetStartLocation]
  );

  const selectSavedDestLocation = useCallback(
    (locationId: string): void => {
      userEditedDestRef.current = true;
      setSelectedDestLocationId(locationId);
      if (!locationId) {
        onSetDestLocation(CreateInitialObjects.initLocation(), false);
        return;
      }
      const found = savedLocations.find((l) => l.id === locationId);
      if (found) {
        onSetDestLocation(toLocationDraft(found), false);
      }
    },
    [savedLocations, onSetDestLocation]
  );

  const swapLocations = useCallback((): void => {
    userEditedStartRef.current = true;
    userEditedDestRef.current = true;
    const prevStartId = selectedStartLocationId;
    const prevDestId = selectedDestLocationId;
    setSelectedStartLocationId(prevDestId);
    setSelectedDestLocationId(prevStartId);
    onSwapLocations();
  }, [selectedStartLocationId, selectedDestLocationId, onSwapLocations]);

  return {
    savedLocations,
    selectedStartLocationId,
    selectedDestLocationId,
    editStartLocation,
    editDestinationLocation,
    selectSavedStartLocation,
    selectSavedDestLocation,
    swapLocations,
  };
}
