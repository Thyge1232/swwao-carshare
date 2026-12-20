// gRPC-klient mod booking-service: bruges af gateway'en til hurtige opslag af én booking.
import grpc from "@grpc/grpc-js";
import protoLoader from "@grpc/proto-loader";
import { fileURLToPath } from "url";
import path from "path";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PROTO_PATH =
  process.env.PROTO_PATH ||
  path.resolve(__dirname, "../../proto/booking.proto");

const packageDef = protoLoader.loadSync(PROTO_PATH, {
  keepCase: true,
  longs: String,
  enums: String,
  defaults: true,
  oneofs: true,
});

// gRPC sender status som tal; oversætter til de navne GraphQL-skemaet bruger.
const statusMap: Record<number, string> = {
  0: "Pending",
  1: "Confirmed",
  2: "Active",
  3: "Completed",
  4: "Cancelled",
};

const proto = grpc.loadPackageDefinition(packageDef) as any;

const GRPC_HOST = process.env.BOOKING_GRPC_URL || "localhost:5002";

export const bookingClient = new proto.booking.BookingService(
  GRPC_HOST,
  grpc.credentials.createInsecure(),
);

// Henter én booking over gRPC og mapper svarfelterne til gateway'ens format.
export function getBookingGrpc(bookingId: string): Promise<any> {
  return new Promise((resolve, reject) => {
    console.log(`[gRPC] GetBooking kaldt for booking ${bookingId}`);
    bookingClient.GetBooking(
      { booking_id: bookingId },
      (err: any, response: any) => {
        if (err) {
          console.log(`[gRPC] GetBooking fejlede: ${err.message}`);
          reject(err);
        } else {
          console.log(`[gRPC] GetBooking success for booking ${bookingId}`);
          resolve({
            id: response.id,
            carId: response.car_id,
            userId: response.user_id,
            startDate: response.start_date,
            endDate: response.end_date,
            status: statusMap[response.status] ?? "Unknown",
            version: response.version,
          });
        }
      },
    );
  });
}
