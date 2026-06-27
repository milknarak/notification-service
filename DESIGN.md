## 1. Architecture & data model

### Component view

```
                         ┌──────────────┐
   client ──HTTP──▶ API  │  Ingest API  │  validate, persist as Queued, enqueue, return fast (202)
                         └──────┬───────┘
                                │ enqueue (broker: Kafka / SQS / RabbitMQ / Redis Streams)
                                ▼
                       ┌─────────────────┐
                       │   Work queue    │  partitioned by channel / shard
                       └────────┬────────┘
                                │ pull (competing consumers)
                                ▼
        ┌──────────────────────────────────────────────┐
        │            Worker pool (N instances)         │
        │  claim → send via provider → update status   │
        │  retry w/ backoff · circuit breaker · DLQ    │
        └───────┬───────────────────────────┬───────────┘
                │                            │
          ┌─────▼─────┐                ┌─────▼─────┐
          │  Email    │                │   SMS     │   provider adapters (INotificationProvider)
          │ provider  │                │ provider  │
          └───────────┘                └───────────┘
                │
                ▼
        ┌───────────────┐        ┌─────────────────────────┐
        │  Primary DB   │  CDC▶  │  Reporting store / OLAP │  (read path, see #5)
        │ (Postgres)    │        │  rollups / replica      │
        └───────────────┘        └─────────────────────────┘
```

### Core tables (Postgres in production; SQLite in Part A)

`notifications` — one row per recipient-message
| column | type | notes |
|---|---|---|
| id | uuid (PK) | |
| broadcast_id | uuid (FK, null) | groups a broadcast |
| recipient | text | |
| channel | text/enum | email / sms |
| message | text | (or `template_id` + `params`) |
| status | text/enum | Queued / Sending / Sent / Failed |
| failure_reason | text null | |
| attempts | int | |
| idempotency_key | text (unique) | dedup, see #3 |
| created_at / updated_at | timestamptz | |

Indexes: `(status)` and `(created_at)` back the report; `(broadcast_id)`; partial index `WHERE status IN ('Queued','Sending')` for the worker claim query; unique `(idempotency_key)`.

`notification_attempts` (optional) — append-only audit: `id, notification_id, attempt_no, provider_response, latency_ms, occurred_at`.

`broadcasts` — `id, name, total, created_at` for the large-send case (#2).

---

## 2. High load: broadcast to 100k–1M recipients in one request

**Principle: the request does not do the work.** It records intent and returns immediately.

- **Ingest is O(1)-ish for the caller.** API writes one `broadcasts` row + the recipient list (bulk `COPY`/batch insert, or a reference to an uploaded list), enqueues *chunked* jobs (e.g. 1k recipients/job), and returns `202` with a `broadcast_id`. No fan-out happens in the request thread.
- **Materialise in chunks**, not all at once — stream/iterate recipients so memory stays flat regardless of 100k vs 1M.
- **Competing-consumers worker pool** pulls jobs from the broker. Scale throughput by adding workers (horizontal), bounded by provider limits, not by one process.
- **Respect provider limits**: per-provider **rate limiting** + token bucket, and **back-pressure** — if a provider/queue is saturated, jobs stay queued rather than overwhelming downstream. The queue is the shock absorber.
- **Partition** by channel (and optionally by shard/tenant) so a slow SMS provider doesn't block email.
- **Batch DB writes**: update statuses in batches (e.g. 500/commit) to avoid row-at-a-time overhead.
- Result: a 1M broadcast is just 1000 × 1k-chunk jobs draining at the rate the providers allow — steady, not a spike that topples the box.

---

## 3. Reliability: persisted to store, but crash during/after send — no loss, no duplicates

**Goal: at-least-once delivery + idempotency = effectively once.**

- **Persist before send (transactional outbox).** The notification (and its enqueue intent) are committed to the DB in one transaction *before* any provider call. If we crash before sending, the row is still `Queued` and will be picked up again — nothing is lost.
- **Claim with a lease / visibility timeout.** A worker moves `Queued → Sending` with a lease (owner + expiry). If it crashes mid-send, the lease expires and another worker reclaims the row. (Most brokers give this natively; in a DB-backed queue it's `SELECT … FOR UPDATE SKIP LOCKED` + `lease_until`.)
- **Idempotency key per notification.** Each send carries a stable `idempotency_key`. The provider call (real ones support this) and our own `unique(idempotency_key)` constraint mean a **re-delivered/retried** message is de-duplicated rather than sent twice.
- **The crash window** — "sent at provider but we crashed before recording Sent" — is the classic at-least-once gap. We accept a possible **retry**, and the idempotency key makes that retry a no-op at the provider, so the recipient sees it once. Status is reconciled on the next attempt (or via provider delivery webhooks).
- **No silent failures** (matches my working rule): every terminal outcome is written with a reason; unrecoverable ones go to a **dead-letter queue** for inspection, never dropped.

---

## 4. Provider down intermittently then recovers

- **Retry with exponential backoff + jitter** for transient errors (the Part A code does linear backoff over `MaxAttempts`; production uses exponential + jitter to avoid thundering-herd on recovery).
- **Circuit breaker per provider**: after a failure threshold, open the circuit and stop hammering a dead provider; periodically half-open to probe. While open, jobs stay queued (back-pressure) instead of burning attempts.
- **Classify errors**: transient (503/timeout/429) → retry; permanent (invalid recipient) → fail fast, no retry. (Part A already splits `Transient` vs permanent in `ProviderSendResult`.)
- **Dead-letter queue** for messages that exhaust retries → alert + manual/automated replay once the provider is healthy.
- **Auto-resume**: because work lives in a durable queue, when the provider recovers the breaker closes and the backlog drains automatically — no manual kickoff.
- Optional: **failover** to a secondary provider for the same channel.

---

## 5. Reporting when data grows to tens of millions of rows

Paginating history and computing summaries with `COUNT(*) … GROUP BY` over 10M+ rows gets slow. Plan:

- **Don't `COUNT(*)` the whole table for the summary.** Maintain a **rollup/counter table** (e.g. counts per status per day) updated incrementally (triggers, CDC, or a streaming aggregator). The summary endpoint then reads a tiny pre-aggregated table — O(buckets), not O(rows). A **materialized view** refreshed on a schedule is a simpler alternative.
- **Keyset (cursor) pagination, not OFFSET.** `OFFSET 1_000_000` scans and discards a million rows. Instead page by `WHERE (created_at, id) < (:cursor) ORDER BY created_at DESC, id DESC LIMIT :n` using the composite index — constant time per page regardless of depth.
- **Time-based partitioning** (e.g. monthly partitions on `created_at`). Reports/queries prune to relevant partitions; old partitions can be archived/dropped cheaply.
- **Separate read path**: serve reporting from a **read replica** or an **OLAP store** (ClickHouse / BigQuery / a warehouse) fed by CDC, so analytics never contend with the write/send hot path.
- **Retention**: move/cold-archive notifications older than N months so the hot table stays small.

---

### Summary of the through-line
Part A is the same shape collapsed into one process: validate → persist `Queued` → send via provider abstraction with retry → record terminal status → aggregate for reporting. Part B keeps every one of those seams (the queue boundary, the provider interface, the status model, the report query) and makes each one **durable, horizontal, and observable**.
