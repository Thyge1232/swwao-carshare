// RabbitMQ-integration for car-service: lytter på saga-events og udgiver bil-events.
import amqp from "amqplib";
import Car from "../models/Car.js";
import {
  FundsReservedEvent,
  CarUnlockSucceededEvent,
  CarUnlockFailedEvent,
} from "./events.js";

const RABBITMQ_URL = process.env.RABBITMQ_URL!;

if (!RABBITMQ_URL) {
  throw new Error("RABBITMQ_URL is missing");
}

let channel: amqp.Channel;
let connection: any;

// Forbinder med eksponentiel backoff og sætter exchange, kø og lyttere op.
export async function connectRabbitMQ() {
  let attempt = 0;
  while (true) {
    try {
      connection = await amqp.connect(RABBITMQ_URL);
      console.log("[RabbitMQ] Connected successfully");
      break;
    } catch (error) {
      attempt++;
      const delayMs = Math.min(Math.pow(2, attempt) * 1000, 30000);
      console.log(
        `[RabbitMQ] Connection attempt ${attempt} failed: ${error instanceof Error ? error.message : "Unknown error"}. Retrying in ${delayMs / 1000}s...`,
      );
      await new Promise((resolve) => setTimeout(resolve, delayMs));
    }
  }


  channel = await connection.createChannel();

  const exchangeName = "car-sharing";
  await channel.assertExchange(exchangeName, "topic", {
    durable: true,
  });

  const queueName = await channel.assertQueue("car-service-queue", {
    durable: true,
    exclusive: false,
  });

  channel.bindQueue(queueName.queue, exchangeName, "booking.funds.reserved");
  channel.bindQueue(queueName.queue, exchangeName, "car.unlock.failed");
  channel.bindQueue(queueName.queue, exchangeName, "ride.ended");

  console.log(`[RabbitMQ] Consumer listening on queue: ${queueName.queue}`);

  channel.consume(queueName.queue, async (msg) => {
    if (!msg) return;

    const content = msg.content.toString();
    const routingKey = msg.fields.routingKey;

    console.log(
      `[RabbitMQ] Received message - Routing Key: ${routingKey}, Content: ${content}`,
    );

    // Afkoder beskeden som JSON; ugyldig JSON droppes, mens andre fejl sendes tilbage i køen.
    try {
      switch (routingKey) {
        case "booking.funds.reserved":
          console.log("[RabbitMQ] Processing booking.funds.reserved event");
          const fundsEvent = JSON.parse(content) as FundsReservedEvent;
          await handleFundsReserved(fundsEvent);
          break;
        case "ride.ended":
          const rideEndedEvent = JSON.parse(content) as { bookingId: string; carId: string };
          await handleRideEnded(rideEndedEvent);
          break;
        case "car.unlock.failed":
          console.log("[RabbitMQ] Processing car.unlock.failed event");
          const unlockFailed = JSON.parse(content) as CarUnlockFailedEvent;
          await handleCarUnlockFailed(unlockFailed);
          break;
        default:
          console.log(`[RabbitMQ] Unknown routing key: ${routingKey}`);
      }
      channel.ack(msg);
    } catch (error) {
      console.error(
        `Error processing message with routing key ${routingKey}:`,
        error,
      );
      const requeue = !(error instanceof SyntaxError);
      channel.nack(msg, false, requeue);
    }
  });

  console.log("Connected to RabbitMQ");
}

// Udgiver car.created, når en bil oprettes.
export function publishCarCreated(car: {
  _id: unknown;
  licensePlate: string;
  brand?: string;
  carModel?: string;
  batteryLevel: number;
  status: string;
}) {
  const event = {
    eventType: "CarCreated",
    occurredAt: new Date().toISOString(),
    data: {
      id: car._id,
      licensePlate: car.licensePlate,
      brand: car.brand,
      carModel: car.carModel,
      batteryLevel: car.batteryLevel,
      status: car.status,
    },
  };

  channel.publish(
    "car-sharing",
    "car.created",
    Buffer.from(JSON.stringify(event)),
    {
      persistent: true,
      contentType: "application/json",
    },
  );
}

// Saga-trin: når turen slutter, låses bilen og bliver AVAILABLE igen.
async function handleRideEnded(event: { bookingId: string; carId: string }) {
  const car = await Car.findByIdAndUpdate(
    event.carId,
    { $set: { status: "AVAILABLE", isLocked: true } },
    { new: true }
  );
  if (car) {
    console.log(`[Saga] Bil ${event.carId} er låst og tilgængelig igen (booking ${event.bookingId} afsluttet).`);
  } else {
    console.error(`[Saga] Bil ${event.carId} ikke fundet ved ride.ended.`);
  }
}

// Saga-trin: reserverer en ledig bil, forsøger oplåsning og udgiver succes eller fejl.
async function handleFundsReserved(event: FundsReservedEvent) {
  try {
    const car = await Car.findOneAndUpdate(
      { _id: event.carId, status: "AVAILABLE" },
      { $set: { status: "RESERVED", currentBookingId: event.bookingId } },
      { returnDocument: "after" }
    );

    if (!car) {
      console.log(
        `Car ${event.carId} er ikke AVAILABLE eller findes ikke, booking ${event.bookingId} fejler`,
      );
      publishCarUnlockFailed(
        event.carId,
        event.bookingId,
        "Bilen er optaget eller findes ikke",
      );
      return;
    }

    console.log(`Car ${event.carId} reserveret til booking ${event.bookingId}`);

    const unlockSuccess = await attemptUnlockCar(
      car._id.toString(),
      event.bookingId,
    );
    if (unlockSuccess) {
      await Car.findByIdAndUpdate(event.carId, {
        $set: { isLocked: false, status: "IN_USE" },
      });
      publishCarUnlockSucceeded(event.carId, event.bookingId);
    } else {
      publishCarUnlockFailed(
        event.carId,
        event.bookingId,
        "Bil kunne ikke låses op",
      );
    }
  } catch (error) {
    console.error(`Fejl i handleFundsReserved:`, error);
    publishCarUnlockFailed(
      event.carId,
      event.bookingId,
      `Fejl: ${error instanceof Error ? error.message : "Ukendt"}`,
    );
  }
}

// Kompenserende handling: frigiver bilen igen, når oplåsningen fejler.
async function handleCarUnlockFailed(event: CarUnlockFailedEvent) {
  try {
    const car = await Car.findOneAndUpdate(
      { _id: event.carId, currentBookingId: event.bookingId },
      { $set: { status: "AVAILABLE", isLocked: true, currentBookingId: null } },
      { new: true }
    );
    if (car) {
      console.log(
        `Car ${event.carId} unlock failed for booking ${event.bookingId}. Reason: ${event.reason}. Car status reverted to AVAILABLE and locked.`,
      );
    }
  } catch (error) {
    console.error(`Error handling car unlock failed:`, error);
    throw error;
  }
}

// Simuleret oplåsning: 10 % af forsøgene fejler for at afprøve sagaens rollback.
async function attemptUnlockCar(
  carId: string,
  bookingId: string,
): Promise<boolean> {
  try {
    const failureRate = 0.1;
    const isUnlocked = Math.random() > failureRate;

    if (isUnlocked) {
      console.log(`[Lock Service] Car ${carId} unlocked successfully`);
      return true;
    } else {
      console.log(`[Lock Service] Car ${carId} failed to unlock`);
      return false;
    }
  } catch (error) {
    console.error(`[Lock Service] Error unlocking car ${carId}:`, error);
    return false;
  }
}

// Udgiver besked om, at bilen er låst op.
function publishCarUnlockSucceeded(carId: string, bookingId: string) {
  const event: CarUnlockSucceededEvent = {
    carId,
    bookingId,
  };

  channel.publish(
    "car-sharing",
    "car.unlock.succeeded",
    Buffer.from(JSON.stringify(event)),
    {
      persistent: true,
      contentType: "application/json",
    },
  );

  console.log(
    `[Saga] CarUnlockSucceeded published for car ${carId}, booking ${bookingId}`,
  );
}

// Udgiver besked om, at oplåsningen fejlede, så resten af sagaen kan rulles tilbage.
function publishCarUnlockFailed(
  carId: string,
  bookingId: string,
  reason: string,
) {
  const event: CarUnlockFailedEvent = {
    carId,
    bookingId,
    reason,
  };

  channel.publish(
    "car-sharing",
    "car.unlock.failed",
    Buffer.from(JSON.stringify(event)),
    {
      persistent: true,
      contentType: "application/json",
    },
  );

  console.log(
    `[Saga] CarUnlockFailed published for car ${carId}, booking ${bookingId}. Reason: ${reason}`,
  );
}
