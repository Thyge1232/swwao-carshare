// Opstart for car-service: forbinder til MongoDB og RabbitMQ, før HTTP-serveren lyttes.
import dotenv from "dotenv";
import mongoose from "mongoose";
import app from "./app.js"
import { connectRabbitMQ } from "./messaging/rabbitmq.js";

dotenv.config();

const PORT = process.env.PORT || 3001;
const MONGO_URI = process.env.MONGO_URI;

if (!MONGO_URI) {
    throw new Error("MONGO_URI is missing");
}

await mongoose.connect(MONGO_URI);

console.log("Connected to MongoDB");

await connectRabbitMQ();

app.listen(PORT, () => {
  console.log(`Car service running on port ${PORT}`);
});