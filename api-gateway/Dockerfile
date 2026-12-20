FROM node:20 AS build
WORKDIR /app
COPY api-gateway/package*.json ./
RUN npm ci
COPY api-gateway/ .
RUN npm run build

FROM node:20-slim
WORKDIR /app
COPY api-gateway/package*.json ./
RUN npm ci --omit=dev
COPY --from=build /app/dist ./dist
COPY proto/ ./proto/
ENV PROTO_PATH=/app/proto/booking.proto
EXPOSE 4000
CMD ["node", "dist/server.js"]
