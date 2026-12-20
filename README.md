# swwao-carshare

An event-driven **car-sharing microservices platform** built with **.NET 9**, **Node.js / TypeScript**, **GraphQL**, **gRPC**, **RabbitMQ**, **PostgreSQL**, **MongoDB**, **Keycloak**, and **Kubernetes**.

Developed as a group exam project for *Software Architecture (SWWAO)* at Aarhus University (Spring 2026, Group 2).

> **Why this repo is interesting:** It demonstrates how polyglot microservices coordinate distributed transactions without two-phase commit—combining **GraphQL** at the edge, **gRPC** for low-latency synchronous reads, **RabbitMQ choreography (Saga pattern)** with compensating rollbacks, **optimistic concurrency**, and **JWT/RBAC** via Keycloak.

---

## At a Glance (for reviewers and newcomers)

**In one sentence:** This is the backend for a car-sharing service — users find a car, start a ride (payment is reserved and the car is unlocked), and end the ride (the car is locked and becomes available again).

| Question | Short answer |
| --- | --- |
| What can a user do? | List cars, start a ride, view their own booking, end a ride |
| What can an admin do? | Create, update, and delete cars |
| Architecture style | Event-driven microservices with a database per service |
| Languages | TypeScript / Node.js 20 (gateway, car catalogue) and C# / .NET 9 (booking, payment, notifications) |
| Interfaces | GraphQL (public edge), REST (internal service calls), gRPC (internal booking reads) |
| Messaging | RabbitMQ topic exchange `car-sharing`, choreographed saga with compensating events |
| Data stores | PostgreSQL (bookings, payments) and MongoDB (cars) |
| Security | Keycloak OIDC, RS256 JWT validation, `admin` role checks and ownership checks |
| Operations | Docker Compose locally, Kubernetes manifests and a GitLab CI build pipeline |
| How to run it | `docker compose up --build` after following the Quick Start below |

### A ride in plain language

1. The client calls `startRide` (GraphQL) with a car id and the user's JWT.
2. The gateway asks booking-service to create a booking in status `Pending`.
3. booking-service publishes `booking.ride.requested`.
4. payment-service records a simulated payment and publishes `booking.funds.reserved`.
5. Two consumers react in parallel: booking-service moves the booking to `Confirmed`, and car-service reserves and attempts to unlock the car.
6. If the unlock succeeds, car-service publishes `car.unlock.succeeded`: the booking becomes `Active`, and notification-service logs a confirmation SMS.
7. If the unlock fails (10% chance is simulated), car-service releases the car and publishes `car.unlock.failed`: the booking is `Cancelled`, `booking.cancelled` makes payment-service refund the payment, and notification-service logs a failure SMS.
8. When the user calls `endRide`, the gateway checks ownership via gRPC, booking-service marks the booking `Completed` and publishes `ride.ended`, and car-service locks the car and sets it back to `AVAILABLE`.

### Scope, simplifications and known gaps

This is an exam project focused on software architecture, so several parts are deliberately simulated:

- **Payments are simulated:** each ride creates a payment with amount `0` and status `Succeeded`; no external payment provider is called. Refunds flip the status to `Refunded`.
- **Car unlocking is simulated:** `attemptUnlockCar` randomly fails about 10% of the time to exercise the rollback path.
- **Notifications are simulated:** messages are written to the service log instead of being sent by SMS or email.
- **No frontend is included:** the GraphQL schema in api-gateway is the public contract.
- **`car.created` has no consumer yet:** car-service publishes it, but no queue in this repo binds to it.
- **No automated test suite is included:** the repo is verified by building both ecosystems and by running the stack with Docker Compose.
- **Secrets are placeholders:** real credentials are not committed; copy `.env.example` to `.env` and replace `CHANGE_ME`.

### Where to look first (code map)

| If you want to see... | Open |
| --- | --- |
| Gateway, GraphQL schema and resolvers | `api-gateway/src/server.ts` |
| JWT validation and admin/ownership checks | `api-gateway/src/auth.ts` and the resolvers in `server.ts` |
| gRPC client, server and contract | `api-gateway/src/grpcClient.ts`, `booking-service/Services/BookingGrpcService.cs`, `proto/booking.proto` |
| Saga state machine for bookings | `booking-service/Services/RabbitMqConsumer.cs` |
| Car reservation, unlock simulation and rollback | `car-service/src/messaging/rabbitmq.ts` |
| Payment creation and refund | `payment-service/Services/RabbitMqConsumer.cs` |
| Optimistic concurrency control | `booking-service/data/DbContext.cs` (PostgreSQL `xmin`), `payment-service/data/DbContext.cs` (`Version`) |
| Local orchestration | `docker-compose.yml` |
| Kubernetes and CI/CD | `k8s/` and `.gitlab-ci.yml` |

### Event reference (RabbitMQ)

All events go through the durable topic exchange `car-sharing`.

| Routing key | Published by | Consumed by | Purpose |
| --- | --- | --- | --- |
| `booking.ride.requested` | booking-service | payment-service | Start a payment for a new booking |
| `booking.funds.reserved` | payment-service | booking-service, car-service | Funds reserved; confirm booking and reserve/unlock car |
| `car.unlock.succeeded` | car-service | booking-service, notification-service | Ride becomes active; notify user |
| `car.unlock.failed` | car-service | booking-service, notification-service, car-service | Trigger compensating rollback |
| `booking.cancelled` | booking-service | payment-service | Refund the payment |
| `ride.ended` | booking-service | car-service | Lock car and mark it `AVAILABLE` |
| `car.created` | car-service | — | Audit/extensibility event (currently no consumer) |

---

## System Architecture

```mermaid
flowchart LR
    Client["Client (Web / Mobile)"]
    GW["API Gateway\nNode.js · TypeScript · Apollo GraphQL\n:4000"]
    KC["Keycloak 26.1\nOIDC / JWT (RS256)\n:8080"]

    BS["Booking Service\n.NET 9 · EF Core\nHTTP :8080 · gRPC :5002"]
    CS["Car Service\nNode.js · Express 5 · Mongoose\n:3001"]
    PS["Payment Service\n.NET 9 · EF Core\n:80"]
    NS["Notification Service\n.NET 9 · Polly\n:80"]

    MQ[("RabbitMQ\nTopic exchange:\ncar-sharing")]
    PG_B[("PostgreSQL\nbookingdb")]
    PG_P[("PostgreSQL\npaymentdb")]
    MG[("MongoDB\ncarservice")]

    Client -->|"GraphQL + Bearer JWT"| GW
    GW -.->|"JWKS verification"| KC
    GW -->|"REST (POST /api/bookings)"| BS
    GW -->|"gRPC (GetBooking)"| BS
    GW -->|"REST (/cars)"| CS

    BS --> PG_B
    PS --> PG_P
    CS --> MG

    BS <--> MQ
    PS <--> MQ
    CS <--> MQ
    MQ --> NS
```

---

## Booking Saga (Event-Driven Choreography)

When a user starts a ride, the system coordinates booking creation, payment reservation, car locking/unlocking, and user notifications asynchronously through RabbitMQ (`car-sharing` topic exchange). If unlocking the car fails (simulated 10% failure rate), compensating events roll back both the car and the payment.

```mermaid
sequenceDiagram
    actor User
    participant GW as API Gateway
    participant BS as Booking Service
    participant MQ as RabbitMQ
    participant PS as Payment Service
    participant CS as Car Service
    participant NS as Notification Service

    User->>GW: mutation startRide
    GW->>BS: POST /api/bookings
    BS->>BS: Save Booking (Pending)
    BS->>MQ: booking.ride.requested

    MQ->>PS: booking.ride.requested
    PS->>PS: Persist Payment (Succeeded)
    PS->>MQ: booking.funds.reserved

    par Parallel consumers
        MQ->>BS: booking.funds.reserved (Pending → Confirmed)
        MQ->>CS: booking.funds.reserved (Reserve & unlock car)
    end

    alt Unlock succeeds
        CS->>MQ: car.unlock.succeeded
        MQ->>BS: Status → Active
        MQ->>NS: Log unlock confirmation SMS
    else Unlock fails (compensating flow)
        CS->>MQ: car.unlock.failed
        CS->>CS: Revert car to AVAILABLE & locked
        MQ->>BS: Status → Cancelled
        BS->>MQ: booking.cancelled
        MQ->>PS: Mark Payment as Refunded
        MQ->>NS: Log failure SMS
    end
```

When the user ends a ride (`mutation endRide`), the API gateway verifies ownership via gRPC (`GetBooking`), calls `POST /api/bookings/{id}/end`, marks the booking `Completed`, and publishes `ride.ended` so `car-service` locks the car and sets it back to `AVAILABLE`.

---

## Services & Tech Stack

| Service | Language / Framework | Data Store | Protocols | Responsibility |
| --- | --- | --- | --- | --- |
| [`api-gateway`](./api-gateway) | Node.js 20, TypeScript, Apollo Server, Express 5 | — | GraphQL, REST, gRPC | Public API edge, RS256 JWT validation via Keycloak JWKS, ownership & `admin` RBAC checks, HTTP retries with exponential backoff |
| [`booking-service`](./booking-service) | .NET 9, EF Core | PostgreSQL (`bookingdb`) | REST, gRPC, RabbitMQ | Booking lifecycle (`Pending` → `Confirmed` → `Active` → `Completed` / `Cancelled`) with PostgreSQL `xmin` optimistic concurrency |
| [`car-service`](./car-service) | Node.js 20, TypeScript, Express 5, Mongoose | MongoDB (`carservice`) | REST, RabbitMQ | Vehicle CRUD, availability state, simulated lock/unlock, health checks |
| [`payment-service`](./payment-service) | .NET 9, EF Core | PostgreSQL (`paymentdb`) | RabbitMQ | Persists payment reservations and executes compensating refunds on cancellation |
| [`notification-service`](./notification-service) | .NET 9, Polly | — | RabbitMQ | Consumes unlock success/failure events and outputs user notifications |
| [`proto`](./proto) | Protocol Buffers (`proto3`) | — | gRPC contract | Shared `BookingService.GetBooking` contract between gateway and booking service |

---

## Engineering Highlights

- **Polyglot microservices:** Combines .NET 9 and Node.js/TypeScript services behind a single GraphQL gateway, each owning its own database (database-per-service).
- **Resilience & messaging safety:**
  - Exponential backoff / Polly retry loops on RabbitMQ and database startup.
  - Thread-safe, persistent RabbitMQ publishing (`Persistent = true`, `ContentType = application/json`).
  - Poison-message handling: malformed JSON (`JsonException` / `SyntaxError`) is negatively acknowledged without requeueing to prevent infinite retry loops.
  - `axios-retry` with exponential backoff in the API gateway for transient upstream failures.
- **Concurrency & race-condition handling:**
  - Optimistic concurrency control using PostgreSQL `xmin` in `booking-service` and a concurrency token in `payment-service`.
  - `booking-service` handles out-of-order saga arrival (`car.unlock.succeeded` arriving before `booking.funds.reserved` finishes processing).
- **Security:**
  - JWT validation (RS256) against Keycloak JWKS in the API gateway.
  - Ownership checks on `booking(id)` and `endRide`, and `admin` role enforcement on car management mutations.
  - Multi-stage Docker builds compiling TypeScript (`api-gateway` and `car-service`) to minimal runtime images.
  - All real secrets have been stripped from the public repository and replaced with placeholders (`.env.example` and `CHANGE_ME` templates in `k8s/`).

---

## Repository Structure

```text
swwao-carshare/
├── api-gateway/           # GraphQL gateway (Node.js / TypeScript)
├── booking-service/       # Booking REST + gRPC service (.NET 9 + PostgreSQL)
├── car-service/           # Car inventory & lock simulation (Node.js + MongoDB)
├── payment-service/       # Saga payment & refund service (.NET 9 + PostgreSQL)
├── notification-service/  # Event-driven notification consumer (.NET 9)
├── proto/                 # Shared gRPC contract (booking.proto)
├── k8s/                   # Kubernetes manifests & Envoy Gateway HTTPRoute
├── docker-compose.yml     # Local development orchestration
├── .gitlab-ci.yml         # Multi-service Docker build & push pipeline
├── .env.example           # Environment variable template
└── init-db.sql            # Creates paymentdb on Postgres initialization
```

---

## Quick Start (Local)

**Prerequisites:** Docker & Docker Compose.

1. Copy the environment template and set local values:
   ```bash
   cp .env.example .env
   ```
2. Provide a Keycloak realm export at `keycloak/realm-export.json` (gitignored).
3. Build and start the full stack:
   ```bash
   docker compose up --build
   ```

| Endpoint | URL |
| --- | --- |
| GraphQL API Gateway | `http://localhost:4000/graphql` |
| Car Service | `http://localhost:3001/cars` |
| Booking Service (HTTP / gRPC) | `http://localhost:5001` / `localhost:5002` |
| RabbitMQ Management UI | `http://localhost:15672` |
| Keycloak | `http://localhost:8080` |

---

## Kubernetes & CI/CD

- **CI/CD (`.gitlab-ci.yml`):** Builds and pushes all five Docker images using the repository root as the build context.
- **Kubernetes (`k8s/`):**
  - `1-config-secrets.yaml` — ConfigMaps and Secret template (`CHANGE_ME` placeholders)
  - `2-infrastructure.yaml` — PostgreSQL, MongoDB, RabbitMQ, and Keycloak
  - `3-apps.yaml` — Deployments and Services with liveness/readiness probes and resource limits
  - `4-httproute.yaml` — Envoy Gateway `HTTPRoute` exposing `/grp-2/graphql` and Keycloak endpoints

---

## Glossary (plain language)

- **Microservice:** a small, independently deployed service that owns its own data.
- **Database per service:** each service has its own database, so services never share tables.
- **GraphQL gateway:** a single public entry point exposing one schema and calling the services behind it.
- **gRPC:** a fast binary RPC protocol, used here for internal lookups rather than external client traffic.
- **Saga:** a multi-step business transaction split across services and coordinated through events.
- **Choreography:** each service reacts to events and publishes new ones; no central orchestrator assigns steps.
- **Compensation:** an action that undoes an earlier step (here: release the car and refund the payment) when a later step fails.
- **Optimistic concurrency:** an update checks a row version/token and fails if someone else changed the row first, preventing lost updates.
- **Eventual consistency:** booking, payment, and car states may briefly differ while events are in flight, then converge.

## Local Verification

Both ecosystems compile cleanly:
- `.NET 9`: `dotnet build swwao-carshare.sln --no-incremental` (0 warnings, 0 errors)
- `TypeScript`: `npm run build` in both `api-gateway/` and `car-service/`
