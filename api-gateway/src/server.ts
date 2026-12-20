// API-gateway: systemets eneste offentlige indgang. GraphQL til klienter, JWT-validering og videresendelse til bil- og booking-servicen.
import dotenv from "dotenv";
import express from "express";
import cors from "cors";
import axios from "axios";
import { ApolloServer } from "@apollo/server";
import { expressMiddleware } from "@as-integrations/express5";
import axiosRetry from "axios-retry";
import { authMiddleware } from "./auth.js";
import { getBookingGrpc } from "./grpcClient.js";




// HTTP-klient med automatisk genforsøg (op til 3) ved netværksfejl og 5xx-svar.
const http = axios.create();
axiosRetry(http, {
  retries: 3,
  retryDelay: (retryCount) => {
    console.log(`[Retry] Forsøg nr. ${retryCount}`);
    return axiosRetry.exponentialDelay(retryCount);
  },
  retryCondition: (error) => {
    return axiosRetry.isNetworkOrIdempotentRequestError(error) ||
      (error.response?.status != null && error.response.status >= 500);
  }
});

dotenv.config();

const PORT = process.env.PORT || 4000;
const CAR_SERVICE_URL = process.env.CAR_SERVICE_URL;
const BOOKING_SERVICE_URL = process.env.BOOKING_SERVICE_URL;

if (!CAR_SERVICE_URL) {
  throw new Error("CAR_SERVICE_URL is missing");
}

if (!BOOKING_SERVICE_URL) {
  throw new Error("BOOKING_SERVICE_URL is missing");
}

// GraphQL-skemaet: det klienter kan slå op (Query) og ændre (Mutation).
const typeDefs = `#graphql
  type Location {
    lat: Float!
    lng: Float!
  }

  type Car {
    _id: ID!
    licensePlate: String!
    brand: String
    carModel: String
    location: Location!
    batteryLevel: Int!
    isDamaged: Boolean!
    isLocked: Boolean!
    status: String!
    createdAt: String
    updatedAt: String
  }
  type Booking {
    id: ID!
    carId: ID!
    userId: ID!
    startDate: String!
    endDate: String!
    status: String!
    version: Int!
}

  input CreateCarInput {
    licensePlate: String!
    brand: String
    carModel: String
    lat: Float!
    lng: Float!
    batteryLevel: Int
  }

  input UpdateLocationInput {
    lat: Float!
    lng: Float!
  }
  
  input StartRideInput {
    carId: ID!
    startDate: String!
    endDate: String!
  }

  type Query {
    cars: [Car!]!
    car(id: ID!): Car
    booking(id: ID!): Booking
  }

  type Mutation {
    createCar(input: CreateCarInput!): Car!
    updateCarStatus(id: ID!, status: String!): Car!
    updateCarBattery(id: ID!, batteryLevel: Int!): Car!
    updateCarLocation(id: ID!, input: UpdateLocationInput!): Car!
    deleteCar(id: ID!): Boolean!
    startRide(input: StartRideInput!): Booking!
    endRide(bookingId: ID!): Booking!
  }
`;

// Tjekker om brugerens JWT indeholder admin-rollen fra Keycloak.
function isAdmin(context: any): boolean {
  const roles: string[] = context?.req?.user?.realm_access?.roles ?? [];
  return roles.includes("admin");
}

// Kaster en fejl, hvis brugeren ikke er admin.
function requireAdmin(context: any): void {
  if (!isAdmin(context)) {
    throw new Error("Forbidden: kræver admin-rolle");
  }
}

const resolvers = {
  Query: {



    // Henter alle biler fra car-service.
    cars: async () => {
      const response = await http.get(`${CAR_SERVICE_URL}/cars`);
      return response.data;
    },

    // Henter én bil via id fra car-service.
    car: async (_: unknown, args: { id: string }) => {
      const response = await http.get(`${CAR_SERVICE_URL}/cars/${args.id}`);
      return response.data;
    },
    // Henter booking via gRPC; kun ejeren eller en admin må se den.
    booking: async (_: unknown, args: { id: string }, context: any) => {
      const booking = await getBookingGrpc(args.id);
      if (booking.userId !== context.req.user.sub && !isAdmin(context)) {
        throw new Error("Forbidden: du har ikke adgang til denne booking");
      }
      return booking;
    }
  },

  Mutation: {
    // Kun for admin: opretter en bil i car-service.
    createCar: async (_: unknown, args: {
      input: {
        licensePlate: string;
        brand?: string;
        carModel?: string;
        lat: number;
        lng: number;
        batteryLevel?: number;
      }
    }, context: any) => {
      requireAdmin(context);
      const response = await http.post(`${CAR_SERVICE_URL}/cars`, {
        licensePlate: args.input.licensePlate,
        brand: args.input.brand,
        carModel: args.input.carModel,
        batteryLevel: args.input.batteryLevel,
        location: {
          lat: args.input.lat,
          lng: args.input.lng
        }
      });

      return response.data;
    },
    // Afslutter ens egen tur; ejerskab tjekkes via gRPC, før booking-service kaldes.
    endRide: async (_: unknown, args: { bookingId: string }, context: any) => {
      const booking = await getBookingGrpc(args.bookingId);
      if (booking.userId !== context.req.user.sub) {
        throw new Error("Forbidden: du kan ikke afslutte en andens booking");
      }
      const response = await http.post(
        `${BOOKING_SERVICE_URL}/api/bookings/${args.bookingId}/end`
      );
      return response.data;
    },

    // Kun for admin: opdaterer bilens status.
    updateCarStatus: async (_: unknown, args: { id: string; status: string }, context: any) => {
      requireAdmin(context);
      const response = await http.patch(
        `${CAR_SERVICE_URL}/cars/${args.id}/status`,
        { status: args.status }
      );

      return response.data;
    },

    // Kun for admin: opdaterer bilens batteriniveau.
    updateCarBattery: async (_: unknown, args: { id: string; batteryLevel: number }, context: any) => {
      requireAdmin(context);
      const response = await http.patch(
        `${CAR_SERVICE_URL}/cars/${args.id}/battery`,
        { batteryLevel: args.batteryLevel }
      );

      return response.data;
    },

    // Kun for admin: opdaterer bilens GPS-position.
    updateCarLocation: async (_: unknown, args: { id: string; input: { lat: number; lng: number } }, context: any) => {
      requireAdmin(context);
      const response = await http.patch(
        `${CAR_SERVICE_URL}/cars/${args.id}/location`,
        args.input
      );

      return response.data;
    },

    // Kun for admin: sletter en bil.
    deleteCar: async (_: unknown, args: { id: string }, context: any) => {
      requireAdmin(context);
      await http.delete(`${CAR_SERVICE_URL}/cars/${args.id}`);
      return true;
    },

    // Starter en tur: opretter bookingen hos booking-service med brugerens id fra JWT'et.
    startRide: async (_: unknown, args: { input: { carId: string; startDate: string; endDate: string } }, context: any) => {

      console.log("[Auth] JWT sub:", context.req.user.sub);

      const response = await http.post(`${BOOKING_SERVICE_URL}/api/bookings`, {
        carId: args.input.carId,
        userId: context.req.user.sub,
        startDate: args.input.startDate,
        endDate: args.input.endDate
      });
      return response.data;
    }
  }
};

const app = express();
app.use(cors());
app.use(express.json());

const server = new ApolloServer({
  typeDefs,
  resolvers
});

await server.start();

// Liveness og readiness til Kubernetes.
app.get("/health/live", (req, res) => {
  res.status(200).send("OK");
});

app.get("/health/ready", (req, res) => {
  res.status(200).send("READY");
});

// Alle GraphQL-kald kræver et gyldigt Bearer-token.
app.use("/graphql", authMiddleware);
app.use("/graphql", expressMiddleware(server, {
  context: async ({ req }) => ({ req })
}));
app.listen(PORT, () => {
  console.log(`GraphQL gateway running on port ${PORT}`);
});