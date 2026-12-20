// Express-appen for car-service: sundhedstjek og REST-ruter til biler.
import express, { Request, Response } from "express";
import cors from "cors";
import mongoose from "mongoose";
import carRoutes from "./routes/cars.js";

const app = express();
app.use(cors());
app.use(express.json());

app.get("/health/live", (req: Request, res: Response) => {
  res.status(200).json({ status: "UP" });
});

// Readiness afhænger af, at MongoDB-forbindelsen er oppe.
app.get("/health/ready", (req: Request, res: Response) => {

  const isMongoConnected = mongoose.connection.readyState === 1;

  if (isMongoConnected) {
    res.status(200).json({ status: "READY" });
  } else {
    res.status(503).json({
      status: "NOT_READY",
      details: { mongodb: isMongoConnected ? "CONNECTED" : "DISCONNECTED" }
    });
  }
});

app.use("/cars", carRoutes);

export default app;