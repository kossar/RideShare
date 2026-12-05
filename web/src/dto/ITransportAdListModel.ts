export interface ITransportAdListItem {
  id: string;
  startLocationCity: string;
  destinationLocationCity: string;
  startLatitude?: number | null;
  startLongitude?: number | null;
  destinationLatitude?: number | null;
  destinationLongitude?: number | null;
  personSeatCount: number;
  price: number;
  isTransportNeed: boolean;
  startAt: Date;
  createdAt: Date;
  posterAverageRating?: number | null;
  posterReviewCount?: number;
}
