// MongoDB-model for en bil med status, låsetilstand og aktuel booking.
import mongoose, { Schema, Document } from "mongoose";

export interface ICar extends Document {
  licensePlate: string;
  brand?: string;
  carModel?: string;
  location: {
    lat: number;
    lng: number;
  };
  batteryLevel: number;
  isDamaged: boolean;
  isLocked: boolean;
  status: "AVAILABLE" | "RESERVED" | "IN_USE";
  currentBookingId: string | null;
}

const carSchema = new Schema<ICar>(
  {
    licensePlate: { type: String, required: true, unique: true },
    brand: String,
    carModel: String,

    location: {
      lat: { type: Number, required: true },
      lng: { type: Number, required: true }
    },

    batteryLevel: { type: Number, min: 0, max: 100, default: 100 },
    isDamaged: { type: Boolean, default: false },
    isLocked: { type: Boolean, default: true },

    status: {
      type: String,
      enum: ["AVAILABLE", "RESERVED", "IN_USE"],
      default: "AVAILABLE"
    },
    currentBookingId: { type: String, default: null }
  },
  { timestamps: true }
);

export default mongoose.model<ICar>("Car", carSchema);