# AI Question Bank & Exam Extraction — Operator's Guide

**Audience:** whoever configures, runs, and monitors TeacherOS.
**What it does:** a teacher uploads a document (Word, text, PDF, or scanned image); a
background job OCRs it (for scans), extracts questions with an LLM, classifies and
de-duplicates them, and saves them to a searchable bank pending teacher review. Approved
questions can then be composed into exams.

---

## 1. Configuration

Everything lives in `appsettings.json` (or environment variables / user-secrets).

### AI provider (`Ai` section)

| Setting | Purpose | Default |
| --- | --- | --- |
| `Ai:Provider` | `Auto`, `Anthropic`, `OpenAI`, `Gemini`, or `Stub` | `Auto` |
| `Ai:ApiKey` | API key (or use the env vars below) | — |
| `Ai:Model` | Completion model | `claude-opus-4-8` |
| `Ai:BaseUrl` | OpenAI-compatible endpoint (Groq/OpenRouter/…) | api.openai.com |
| `Ai:EmbeddingModel` | Embedding model (OpenAI embeddings API) | `text-embedding-3-small` |
| `Ai:EmbeddingApiKey` | Key for embeddings (see note below) | — |

Env vars (preferred over putting keys in config): `ANTHROPIC_API_KEY`, `OPENAI_API_KEY`,
`GEMINI_API_KEY`. In `Auto` mode the provider is inferred from the key (`sk-ant-…` →
Anthropic, `AIza…`/`AQ.…` → Gemini, anything else → OpenAI, none → Stub).

**Important — embeddings need an OpenAI-style key.** Anthropic and Gemini have no embeddings
API, so duplicate detection and semantic search use OpenAI embeddings. If your main provider
is Anthropic or Gemini, also set `OPENAI_API_KEY` (or `Ai:EmbeddingApiKey`). Without one,
embeddings fall back to the offline stub — dedup/search still *run* but on placeholder vectors,
so they are only meaningful in dev.

**No key at all → full offline stub mode.** Extraction, classification, OCR, and embeddings all
return deterministic sample data. The whole pipeline works end-to-end for demos/tests, but the
output is placeholder text, not real questions.

### What each provider supports

| Provider | Extraction / Classification | OCR (images) | OCR (PDF) | Embeddings |
| --- | --- | --- | --- | --- |
| Anthropic | ✅ | ✅ | ✅ | ❌ (use OpenAI key) |
| Gemini | ✅ | ✅ | ✅ | ❌ (use OpenAI key) |
| OpenAI | ✅ | ✅ | ❌ | ✅ |

**Digital vs. scanned PDFs.** A PDF with a real text layer (exported/"Save as PDF", not a photo
of paper) is read **directly** — no vision model, so it works on **any** provider including
text-only ones like Groq's `openai/gpt-oss-*`. Only a *scanned* (image-only) PDF, or an image
upload, needs OCR, which requires a **vision-capable** model (`gpt-4o`, `claude-*`,
`gemini-*-flash`); text-only models cannot OCR. So for scans, use Anthropic or Gemini; for digital
PDFs, any provider is fine. Transient `429` rate limits (e.g. Groq's free 8k-tokens/minute tier)
are retried automatically, honoring `Retry-After`.

### Other settings

- `ConnectionStrings:Default` — SQL Server, used by both EF Core and Hangfire.
- `Storage:RootPath` — where uploaded documents are stored (must be outside `wwwroot`).

---

## 2. Running it

```bash
docker compose up -d                     # SQL Server on localhost:1433
dotnet ef database update \              # apply migrations (the API also auto-migrates on boot)
  --project src/TeacherOS.Infrastructure --startup-project src/TeacherOS.Api
dotnet run --project src/TeacherOS.Api   # starts API + Hangfire server + SignalR hub
```

- **Hangfire** creates its own `HangFire` schema on first run — no separate migration.
- **Job dashboard** is at `/hangfire` (Development environment only; no auth is wired on it,
  so never expose it in Production).
- **Live progress** is pushed over the SignalR hub at `/hubs/document-processing`.

---

## 3. The pipeline

An upload moves through these statuses (visible in the UI and in `DocumentUploads.Status`):

```
Uploaded → Parsing(OCR for scans) → Extracting → Classifying → Validating
        → Embedding → Deduplicating → ReadyForReview
```

Terminal states: **ReadyForReview** (questions saved, awaiting teacher approval),
**Completed** (ran fine but nothing saved — e.g. every question was a duplicate), or
**Failed** (see `StatusDetail` for the reason).

Key behaviours:

- **Background & retried.** The job runs in Hangfire with up to **3 retries** for transient
  errors. It is **idempotent** — a retry replaces that document's questions, never duplicates.
- **Duplicate detection.** A question is dropped as a duplicate when its embedding is **≥ 0.95
  cosine similarity** to an existing approved/pending question *in the same subject* (or to an
  earlier question in the same upload).
- **Review gate.** Extracted questions are saved as `PendingReview`; only after a teacher
  approves them do they count for exam generation.
- **Tenant isolation.** Every row is tenant-scoped; the background job re-establishes the
  uploading user's tenant, so centers never see each other's documents or questions.

**Supported uploads:** `.docx`, `.txt/.text/.md`, `.pdf`, `.png/.jpg/.jpeg/.webp/.gif`.
(`.bmp/.tiff` are rejected — poorly supported by vision models.)

---

## 4. API surface

All endpoints require a Teacher / CenterAdmin / PlatformAdmin JWT.

| Method & path | Purpose |
| --- | --- |
| `POST /api/v1/documents/upload` | multipart: `file`, `subjectId`, `gradeLevel` → queues extraction |
| `GET /api/v1/documents` · `GET /api/v1/documents/{id}` | list / status of uploads |
| `GET /api/v1/questions` | filter bank (subject, type, difficulty, review status, tag, text) |
| `GET /api/v1/questions/{id}` | question detail (choices, answer) |
| `POST /api/v1/questions/{id}/review` | body `{ "approve": true|false }` |
| `GET /api/v1/questions/semantic-search?q=&subjectId=&topK=` | meaning-based search |
| `POST /api/v1/exams/generate` | build a Draft exam from approved questions |

In the SPA: **Question Bank** in the nav → *Extract from a document* (upload + live queue),
the bank browser (filter, Semantic toggle, approve/reject), and *Generate exam*.

---

## 5. Troubleshooting

| Symptom | Likely cause / fix |
| --- | --- |
| Document stuck / `Failed` | Read `StatusDetail` (shown in the queue). Check the Hangfire dashboard for the job's exception. |
| "PDF OCR isn't available…" | The PDF is a **scan** (no text layer) and your provider isn't vision-capable. Digital PDFs read fine on any provider; for scans, set an Anthropic or Gemini key. |
| Questions look like `[SAMPLE …]` | No API key configured → stub mode. Set a real key. |
| Dedup/semantic search behaves oddly in dev | Stub embeddings (no OpenAI key). Set `OPENAI_API_KEY`. |
| "All extracted questions already exist" | Working as intended — dedup matched them all; nothing new to review. |
| Semantic search returns nothing | No approved/embedded questions yet, or the subject filter excludes them. |
| SignalR/live status silent (cross-origin dev) | Ensure the SPA origin is in `Cors:AllowedOrigins`; the hub needs credentialed CORS (already configured). |
| Generated exam has fewer questions than asked | Not enough *approved* questions match — approve more, or lower the count. |

---

## 6. Cost & scaling

- **Per scanned document:** ~1 vision (OCR) + 1 extraction + 1 classification call, plus one
  batched embedding call. Digital `.docx`/text skip the OCR call. Retries are capped at 3.
- **Duplicate detection & semantic search** load candidate embeddings into memory and compute
  cosine in-process, scoped per subject. This is fine into the low millions of questions per
  subject. Beyond that, the upgrade path is SQL Server 2025's native `VECTOR` type to push the
  similarity math into the query — the embeddings are already stored as float32 blobs ready for
  that migration.

---

## 7. Known limitations

- **Digital PDFs** are read from their text layer on any provider; only **scanned** (image-only)
  PDFs need OCR, which works on Anthropic and Gemini but not the OpenAI/text-only provider.
- **Exam mapping.** The exam engine has four question types and needs single-answer MCQs, so
  multi-answer MCQs, matching, ordering, and programming questions become **manually-graded
  Essays** (with their options folded into the prompt) when generated into an exam.
- **Semantic search without a subject filter** scans the whole tenant's embedded bank in memory;
  prefer passing `subjectId` on large banks.
