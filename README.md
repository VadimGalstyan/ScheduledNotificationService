# Scheduled Notification Service

A backend service that creates scheduled notifications and sends them asynchronously to a predefined set of users. Sending is simulated (no real email/SMS/push provider) with a 10% failure rate per attempt.

## Architecture

The solution is split into 4 projects:

- **Notification.API** — ASP.NET Core Web API. Handles HTTP requests only (create, list, get, cancel). Never sends notifications directly.
- **Notification.Worker** — .NET Worker Service (`BackgroundService`). Polls the database every 10 seconds, claims due notifications, and processes deliveries.
- **Notification.Application** — DTOs and application services shared by the API.
- **Notification.Domain** — Domain entities (`Notification`, `NotificationDelivery`, `User`).
- **Notification.Infrastructure** — EF Core `DbContext`, migrations, and predefined-user seeding.

## Running the Project

### With Docker (recommended)

Requires Docker Desktop with WSL2 backend enabled.

```bash
docker compose up --build
```

This single command:
- Starts SQL Server in a container
- Waits for SQL Server to become healthy
- Builds and starts the API, which applies EF Core migrations and seeds the 5 predefined users automatically
- Builds and starts the Worker, which begins polling for due notifications

No manual database, migration, or seed command is required.

Once running:
- API: `http://localhost:5000`
- Swagger UI (Development only): `http://localhost:5000/swagger`

### Without Docker (local development)

1. Update `appsettings.json` connection strings in both `Notification.API` and `Notification.Worker` to point to a local SQL Server instance.
2. Apply migrations:
   ```bash
   dotnet ef database update --project Notification.Infrastructure --startup-project Notification.API
   ```
3. Run the API and the Worker in separate terminals:
   ```bash
   dotnet run --project Notification.API
   dotnet run --project Notification.Worker
   ```

## API

### `POST /notifications`

Creates a new notification.

Request body:
```json
{
  "title": "System Maintenance",
  "message": "The system will be unavailable tonight.",
  "scheduledAt": "2026-08-01T20:00:00Z"
}
```

Responses:
- `201 Created` — notification created, returns the created notification.
- `400 Bad Request` — missing/invalid `title`, `message`, or `scheduledAt`.

### `GET /notifications`

Returns all notifications, most recent first, with their current status.

### `GET /notifications/{id}`

Returns full details for one notification, including per-user delivery status, attempt count, sent timestamp, and last error (if any).

- `200 OK`
- `404 Not Found` — no notification with that id.

### `POST /notifications/{id}/cancel`

Cancels a notification, but only if it is still `Pending` (i.e., the worker hasn't started processing it yet).

- `200 OK` — cancelled.
- `400 Bad Request` — notification is not in a cancellable state (already processing/completed).
- `404 Not Found`

### `GET /health`

Simple liveness check, returns `{ "status": "Healthy" }`.

## Predefined Users

Five users are seeded automatically on API startup (only if the `Users` table is empty):

| ID | Name  | Email             |
|----|-------|-------------------|
| 1  | Anna  | anna@example.com  |
| 2  | Aram  | aram@example.com  |
| 3  | Lilit | lilit@example.com |
| 4  | David | david@example.com |
| 5  | Emma  | emma@example.com  |

## Data Model

### `Notification`

| Field       | Type      | Notes                                  |
|-------------|-----------|-----------------------------------------|
| Id          | int (PK)  |                                          |
| Title       | string    | required                                |
| Message     | string    | required                                |
| ScheduledAt | DateTime  | required, UTC                           |
| Status      | string    | see lifecycle below                     |
| CreatedAt   | DateTime  | set on creation                         |

### `User`

| Field | Type     | Notes           |
|-------|----------|-----------------|
| Id    | int (PK) |                 |
| Name  | string   |                 |
| Email | string   |                 |

### `NotificationDelivery`

One row per (notification, user) pair — represents the delivery of a single notification to a single user.

| Field          | Type      | Notes                                             |
|----------------|-----------|----------------------------------------------------|
| Id             | int (PK)  |                                                      |
| NotificationId | int (FK)  |                                                      |
| UserId         | int (FK)  |                                                      |
| Status         | string    | `Pending`, `Sent`, `Failed`, `MaxRetryReached`      |
| AttemptCount   | int       | incremented on each send attempt                    |
| SentAt         | DateTime? | set when successfully sent                          |
| LastError      | string?   | populated on failed attempts                        |

A **unique index on (NotificationId, UserId)** enforces that a user can only have one delivery row per notification, preventing duplicate delivery records at the database level regardless of application-level race conditions.

### Why this design

- Splitting `Notification` and `NotificationDelivery` into separate tables lets the system track per-user delivery state (retry count, error, sent time) independently, which is required for partial-failure handling and per-user retries.
- Status is tracked at both the notification level (overall lifecycle) and the delivery level (per-user outcome), so the API can answer both "is this notification done?" and "did user X actually get it?".
- `AttemptCount` and `LastError` are persisted per delivery, not kept in memory, so a worker restart does not lose retry progress — the next worker instance picks up exactly where the previous one left off.

## Notification Statuses and Transitions

**Notification-level status:**

```
Pending → Processing → Completed
                     → CompletedWithErrors
Pending → Cancelled   (only allowed while still Pending)
```

- `Pending` — created, waiting for `ScheduledAt` to arrive (or waiting to be picked up by a worker).
- `Processing` — a worker has claimed the notification and is actively creating/sending deliveries.
- `Completed` — all deliveries reached `Sent`.
- `CompletedWithErrors` — processing finished, but at least one delivery permanently failed (`MaxRetryReached`) and none are recoverable.
- `Cancelled` — cancelled by the user via the API before processing began.

If some deliveries are still `Failed` with `AttemptCount < 3` after a processing pass, the notification is set back to `Pending` so the next worker poll retries the outstanding deliveries.

**Delivery-level status:**

```
Pending → Sent
Pending → Failed → (retry) → Sent
Failed → MaxRetryReached   (after 3rd failed attempt)
```

- `Pending` — not yet attempted, or a fresh delivery row created for a new notification.
- `Sent` — delivery succeeded; terminal state.
- `Failed` — attempt failed but `AttemptCount < 3`; eligible for retry on the next pass.
- `MaxRetryReached` — failed 3 times; terminal state, no further attempts.

## Retry Mechanism

- Each send attempt simulates a 10% failure chance.
- On failure, `AttemptCount` is incremented and `LastError` is recorded.
- If `AttemptCount < 3` after the failed attempt, the delivery status is set to `Failed` and it will be retried on a subsequent worker pass (the worker re-selects deliveries with `Status IN (Pending, Failed)` and `AttemptCount < 3`).
- On the 3rd failed attempt, the delivery status is set to `MaxRetryReached` — it is excluded from all future send attempts. This is a terminal state; no further retries occur.
- Once every delivery for a notification is either `Sent` or `MaxRetryReached` (i.e., no more `Failed` deliveries with retries remaining), the notification is marked `Completed` (if all were `Sent`) or `CompletedWithErrors` (if any hit `MaxRetryReached`).

Retry state lives entirely in the database (`AttemptCount`, `Status`, `LastError` on `NotificationDelivery`), so a worker restart does not reset progress — the next run reads the same rows and continues from the stored attempt count.

## Concurrency Handling

Two or more worker instances can run against the same database simultaneously. To prevent duplicate processing:

1. **Atomic claim per notification.** Before processing a due notification, the worker performs a conditional update: `UPDATE Notifications SET Status = 'Processing' WHERE Id = @id AND Status = 'Pending'`. This is a single SQL statement, so the database guarantees only one worker's update affects a row when two workers race for the same notification — the second worker's update affects zero rows and it skips that notification.
2. **Unique index on `(NotificationId, UserId)`** in `NotificationDeliveries` provides a database-level guarantee against duplicate delivery rows, as a safety net beyond the existence check performed in application code.
3. **Stale processing recovery.** If a worker crashes or is killed while a notification is `Processing`, that notification would otherwise remain stuck. A `ProcessingStartedAt` timestamp is recorded when a notification is claimed; on each polling cycle, any notification stuck in `Processing` past a timeout threshold is automatically reset to `Pending` so another worker instance can pick it up and resume.
4. **Errors are isolated per delivery.** Each delivery's send attempt is wrapped so that an exception or failure for one user does not stop processing for the remaining users in the same notification, or for other notifications in the same polling cycle.

## Known Limitations

- Polling-based scheduling (10-second interval) means there can be up to a ~10 second delay between `ScheduledAt` and actual processing; this is acceptable for this assignment's scale but would not suit high-precision scheduling.
- The stale-processing recovery uses a fixed timeout; a notification that is genuinely still being processed (e.g., a very large user list) past that timeout could theoretically be reclaimed by a second worker. In practice this is mitigated by the atomic claim (only one worker can move a given notification from `Processing` back to active work at a time), but it is a known trade-off of timeout-based recovery over more robust approaches (e.g., a distributed lock with lease renewal).
- SQL Server credentials are set directly in `docker-compose.yml` for simplicity; in a production setup these should be provided via environment files or a secrets manager.
- No authentication/authorization is implemented on the API, as it was out of scope for this assignment.

## Scaling Considerations

To handle a much larger volume of notifications and users, the polling-based worker would need to be replaced or augmented with:
- A message queue (e.g., RabbitMQ, Azure Service Bus) so that due notifications are pushed to workers instead of polled, and delivery fan-out per user becomes independent queued work items that can be distributed across many worker instances.
- Batched/paged reads instead of loading the full user list into memory per polling cycle.
- Sharding or partitioning delivery processing by notification ID or user ID range to allow horizontal scaling of workers without contention.
- Indexing and possibly denormalizing `NotificationDeliveries` queries, since `(Status, AttemptCount)` filtering benefits from a covering index at scale.

## Integrating a Real Provider

To send real email/SMS/push notifications instead of simulating:
- Replace the random success/failure simulation in `SendDeliveries` with an actual call to a provider SDK/API (e.g., SendGrid, Twilio, Firebase Cloud Messaging).
- Treat provider-specific errors (rate limits, invalid recipient, transient network errors) distinctly — some should count toward retry attempts, others (e.g., permanently invalid email) should fail immediately without retrying.
- Add provider credentials via configuration/secrets, and consider a provider-abstraction interface so multiple channels (email, SMS, push) can be supported per user/notification.
- Consider adding rate limiting to respect the provider's API limits, especially with a large user base.
