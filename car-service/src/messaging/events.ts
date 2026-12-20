// Typedefinitioner for de RabbitMQ-beskeder, car-service sender og modtager.
export interface FundsReservedEvent {
  bookingId: string;
  carId: string;
  reservationId: string;
}

export interface CarUnlockSucceededEvent {
  carId: string;
  bookingId: string;
}

export interface CarUnlockFailedEvent {
  carId: string;
  bookingId: string;
  reason: string;
}

export interface RideRequestedEvent {
  bookingId: string;
  carId: string;
  userId: string;
}

export interface CarCreatedEvent {
  eventType: string;
  occurredAt: string;
  data: {
    id: string;
    licensePlate: string;
    brand?: string;
    carModel?: string;
    batteryLevel: number;
    status: string;
  };
}
