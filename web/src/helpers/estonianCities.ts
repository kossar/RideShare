export interface CityCoordinate {
  name: string;
  lat: number;
  lng: number;
}

export const ESTONIAN_CITIES: readonly CityCoordinate[] = [
  { name: "Tallinn", lat: 59.437, lng: 24.7536 },
  { name: "Tartu", lat: 58.378, lng: 26.729 },
  { name: "Pärnu", lat: 58.3859, lng: 24.4971 },
  { name: "Narva", lat: 59.3772, lng: 28.1903 },
  { name: "Paide", lat: 58.8856, lng: 25.5572 },
  { name: "Põltsamaa", lat: 58.6525, lng: 25.9706 },
  { name: "Viljandi", lat: 58.3639, lng: 25.59 },
  { name: "Rakvere", lat: 59.3464, lng: 26.3558 },
  { name: "Haapsalu", lat: 58.9431, lng: 23.5414 },
  { name: "Kuressaare", lat: 58.2528, lng: 22.485 },
  { name: "Võru", lat: 57.8339, lng: 27.0194 },
  { name: "Valga", lat: 57.7778, lng: 26.0473 },
  { name: "Jõhvi", lat: 59.3592, lng: 27.4211 },
  { name: "Rapla", lat: 59.0072, lng: 24.7928 },
];

export function findCityNameByCoords(latStr: string, lngStr: string): string {
  const lat = Number.parseFloat(latStr);
  const lng = Number.parseFloat(lngStr);
  if (!Number.isFinite(lat) || !Number.isFinite(lng)) return "";
  const match = ESTONIAN_CITIES.find(
    (c) => Math.abs(c.lat - lat) < 0.01 && Math.abs(c.lng - lng) < 0.01
  );
  return match?.name ?? "";
}
