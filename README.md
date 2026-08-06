# Scheduled Notification Service

A backend service that lets you create scheduled notifications and sends them out to a set of predefined users. Sending is simulated (no real email/SMS provider) — a "successful send" just means the message got saved to the database as sent.

The project is split into two runnable apps that share the same database:

- **Notification.API** – the HTTP API used to create/view/cancel notifications.
- **Notification.Worker** – a background process that picks up due notifications and "sends" them.

## Tech Stack

- .NET 8 / ASP.NET Core Web API
- Entity Framework Core (SQL Server)
- Worker Service (`BackgroundService`) for background processing

## Project Structure

```
ScheduledNotificationService.sln
├── Notification.API            # HTTP API (controllers)
├── Notification.Worker         # Background worker (processes notifications)
├── Notification.Application    # Services + DTOs
├── Notification.Domain         # Entities (Notification, NotificationDelivery, User)
└── Notification.Infrastructure # EF Core DbContext + DB seeding
```

## How to Run

> ⚠️ There is currently no Docker setup. Both projects need to be run manually and both need SQL Server to be reachable.

1. Update the connection string in `appsettings.json` (in `Notification.API`) to point at your own SQL Server instance:
   ```json
   "ConnectionStrings": {
     "DefaultConnection": "Server=YOUR_SERVER;Database=ScheduledNotificationServiceDB;Trusted_Connection=True;TrustServerCertificate=True;"
   }
   ```
2. Apply migrations / create the database (run from the API project folder):
   ```bash
   dotnet ef database update
   ```
3. Start the API:
   ```bash
   cd Notification.API
   dotnet run
   ```
   The API will seed the 5 predefined users automatically on first startup (see `DbInitializer.cs`).
4. Start the worker in a separate terminal:
   ```bash
   cd Notification.Worker
   dotnet run
   ```
   Make sure the worker's own `appsettings.json` also points at the same database.

The worker polls the database every 10 seconds for notifications that are due.

## Predefined Users

Seeded automatically on startup if the `Users` table is empty:

| Id | Name  | Email             |
|----|-------|-------------------|
| 1  | Anna  | anna@example.com  |
| 2  | Aram  | aram@example.com  |
| 3  | Lilit | lilit@example.com |
| 4  | David | david@example.com |
| 5  | Emma  | emma@example.com  |

## API Endpoints

### `POST /notifications`
Creates a new notification.

**Request body:**
```json
{
  "title": "System Maintenance",
  "message": "The system will be unavailable tonight.",
  "scheduledAt": "2026-08-01T20:00:00Z"
}
```

**Response:** `200 OK`
```
Notification created successfully.
```

### `GET /notifications`
Returns all notifications, newest first.

### `GET /notifications/{id}`
Returns full details of a single notification, including per-user delivery status.

**Response example:**
```json
{
  "id": 3,
  "title": "System Maintenance",
  "message": "The system will be unavailable tonight.",
  "scheduledAt": "2026-08-01T20:00:00Z",
  "status": "Completed",
  "createdAt": "2026-07-30T10:12:00Z",
  "deliveries": [
    { "userId": 1, "status": "Sent", "attemptCount": 1, "sentAt": "2026-08-01T20:00:05Z", "lastError": null },
    { "userId": 2, "status": "Sent", "attemptCount": 2, "sentAt": "2026-08-01T20:00:15Z", "lastError": "Simulated failure" }
  ]
}
```
Returns `404 Not Found` if the notification doesn't exist.

### `POST /notifications/{id}/cancel`
Cancels a notification, but only if it hasn't started processing yet (status must still be `Pending`). Returns `400 Bad Request` otherwise.

### `GET /health`
Simple health check.
```json
{ "status": "Healthy" }
```

## Database Design

Three tables, kept intentionally simple:

**Users**
- `Id`, `Name`, `Email`

**Notifications**
- `Id`, `Title`, `Message`, `ScheduledAt`, `Status`, `CreatedAt`

**NotificationDeliveries** (one row per user per notification — tracks the send attempt for that specific user)
- `Id`, `NotificationId`, `UserId`, `Status`, `AttemptCount`, `SentAt`, `LastError`

The reasoning behind splitting `Notification` and `NotificationDelivery` into two tables: a notification is sent to *all* users, and each user's delivery can succeed, fail, or retry independently. Keeping a separate delivery row per user lets us track retry count and status per recipient, instead of one status for the whole notification. The notification's overall status is then derived from the state of its deliveries.

## Notification Statuses

| Status               | Meaning                                                              |
|-----------------------|-----------------------------------------------------------------------|
| `Pending`             | Created, waiting for `ScheduledAt`, or still has retries pending      |
| `Processing`          | Currently being worked on by the worker                              |
| `Completed`           | All deliveries reached `Sent`                                        |
| `CompletedWithErrors` | Processing finished but at least one delivery hit `MaxRetryReached`   |
| `Cancelled`           | Cancelled by the user before processing started                      |

**Transitions:**
```
Pending → Processing → Completed
                     → CompletedWithErrors
                     → Pending (if some deliveries still have retries left)

Pending → Cancelled
```

## Delivery Statuses (per user)

| Status           | Meaning                                             |
|-------------------|------------------------------------------------------|
| `Pending`         | Not attempted yet                                    |
| `Sent`            | Successfully sent                                     |
| `Failed`          | Attempt failed, but under 3 attempts, will retry      |
| `MaxRetryReached` | Failed 3 times, no more retries                       |

## Retry Mechanism

Each send attempt has a simulated 10% chance of failing (`random.Next(1, 101) > 10` = success). On failure:

- `AttemptCount` is incremented.
- If `AttemptCount < 3`, status goes back to `Failed` so it gets picked up again on the next worker cycle.
- If `AttemptCount >= 3`, status becomes `MaxRetryReached` and it is not retried again.

Since attempt count and status are stored in the database (not in memory), a worker restart doesn't lose retry progress — the next run just continues from where the deliveries were left.

## Concurrency Handling

Two safeguards are in place so multiple worker instances don't double-process the same notification:

1. Before processing, the worker "claims" a notification with a conditional update:
   ```csharp
   await context.Notifications
       .Where(x => x.Id == id && x.Status == "Pending")
       .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Processing"));
   ```
   This is an atomic UPDATE at the database level. If two workers try to claim the same notification, only one `UPDATE` actually matches a `Pending` row and affects a record — the other gets `0` rows affected and skips it.
2. Delivery creation checks for an existing row per user before inserting, so re-running processing for the same notification won't create duplicate delivery rows.

Errors for one user's delivery don't stop processing for the rest — deliveries are processed as a list and a failure only affects that delivery's own status.

## Known Limitations

- **No Docker setup.** The app currently needs to be run manually (`dotnet run` on both API and Worker) with a reachable SQL Server instance and a manual `dotnet ef database update`.
- **No web page.** Notifications currently need to be created via the API directly (e.g. with Swagger, Postman, or curl).
- **Sending is not truly transactional with locking** — the current claim mechanism (`ExecuteUpdateAsync`) protects against duplicate processing, but if the worker crashes mid-way through processing an already-claimed notification (status `Processing`), that notification will not be picked up again automatically since the query only looks for `Status == "Pending"`. This means a notification could get stuck in `Processing` if the worker dies partway through. A more complete solution would add a timeout/lease mechanism so stuck notifications can be reclaimed.
- **Single worker polling loop, no distributed locking beyond the claim update** — fine for this scale, but wouldn't scale well to a very large number of notifications/users (see written answers for more on this).
- **No authentication/authorization** on the API endpoints.
- **No request validation** beyond basic model binding (e.g. no explicit check that `title`/`message` aren't empty or that `scheduledAt` isn't in the past).

## Notes

Simulated sending, simulated 10% failure rate, and simulated latency all live in `NotificationWorker.SendDeliveries`. Swap that method's contents out for a real provider call (email/SMS/push) to make it production-real — see the written answers file for more detail on what that would involve.
