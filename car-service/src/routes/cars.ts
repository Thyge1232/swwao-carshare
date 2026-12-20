// REST-ruter for biler: CRUD, status, batteri og position (kaldt af API-gateway'en).
import { Router } from "express";
import Car from "../models/Car.js";
import { publishCarCreated } from "../messaging/rabbitmq.js";

const router = Router();

router.get("/", async (req, res) => {
  const cars = await Car.find();
  res.json(cars);
});

router.get("/:id", async (req, res) => {
  const car = await Car.findById(req.params.id);

  if (!car) {
    return res.status(404).json({ message: "Car not found" });
  }

  res.json(car);
});

// Opretter en bil og udgiver car.created; fejl i udgivelsen stopper ikke oprettelsen.
router.post("/", async (req, res) => {
  const car = await Car.create(req.body);

  try {
    publishCarCreated({
      _id: car._id,
      licensePlate: car.licensePlate,
      brand: car.brand,
      carModel: car.carModel,
      batteryLevel: car.batteryLevel,
      status: car.status
    });
  } catch (error) {
    console.error("[RabbitMQ] Failed to publish CarCreated event:", error);
  }

  res.status(201).json(car);
});

router.patch("/:id/status", async (req, res) => {
  const { status } = req.body;

  const car = await Car.findByIdAndUpdate(
    req.params.id,
    { status },
    { new: true, runValidators: true }
  );

  if (!car) {
    return res.status(404).json({ message: "Car not found" });
  }

  res.json(car);
});

router.patch("/:id/battery", async (req, res) => {
  const { batteryLevel } = req.body;

  const car = await Car.findByIdAndUpdate(
    req.params.id,
    { batteryLevel },
    { new: true, runValidators: true }
  );

  if (!car) {
    return res.status(404).json({ message: "Car not found" });
  }

  res.json(car);
});

router.patch("/:id/location", async (req, res) => {
  const { lat, lng } = req.body;

  const car = await Car.findByIdAndUpdate(
    req.params.id,
    { location: { lat, lng } },
    { new: true, runValidators: true }
  );

  if (!car) {
    return res.status(404).json({ message: "Car not found" });
  }

  res.json(car);
});

router.delete("/:id", async (req, res) => {
  const car = await Car.findByIdAndDelete(req.params.id);

  if (!car) {
    return res.status(404).json({ message: "Car not found" });
  }

  res.status(204).send();
});

export default router;