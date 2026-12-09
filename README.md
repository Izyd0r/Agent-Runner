# Agent-Runner (AgentHub)

**Agent-Runner (AgentHub)** is a full-stack Kanban task board paired with an autonomous local AI coding assistant. Teams can organize tasks, configure role-based access control (RBAC), assign tasks to local LLM agents powered by **Ollama**, watch execution logs live, and have completed changes submitted as GitHub Pull Requests.

---

## Quick Start (One-Command Docker Setup)

### Prerequisites
- **Docker** and **Docker Compose v2** (`docker compose version`)

No local `.NET SDK`, `Node.js`, `Ollama`, or `SMTP` server installation is required.

### 1. Start the full stack
From the repository root, run:

```bash
docker compose up --build
```

Wait until all containers report ready/healthy, then open:

| Service | URL | Purpose |
|---|---|---|
| **AgentHub Web App** | `http://localhost:8080` | Main React UI (proxied to `AgentHub.Api`) |
| **Mailpit Web Inbox** | `http://localhost:8025` | Local test mail server capturing password reset emails (SMTP on `:1025`) |
| **Ollama API** | `http://localhost:11434` | Local LLM inference server |

### 2. Pull a local AI model (for running agents)
In a second terminal, pull a tool-capable coding model into the running `ollama` container:

```bash
docker compose exec ollama ollama pull qwen2.5-coder:3b
```

*(For stronger results on machines with more RAM/VRAM, you can pull `qwen2.5-coder:7b` instead.)*

Refresh the model dropdown inside the project **Agents** tab and the pulled model will appear automatically.

### 3. Stop / reset the stack
- Stop containers while preserving SQLite database, cloned repos, and pulled models:
  ```bash
  docker compose down
  ```
- Stop containers **and wipe all persistent volumes** (fresh database & clean Ollama storage):
  ```bash
  docker compose down -v
  ```

---

## Services & Architecture

`compose.yaml` starts four integrated services:

1. **`web`** (`./web/Dockerfile`, Nginx + React/Vite build): serves the production SPA on port `8080` with `VITE_USE_MOCK_API=false` and reverse-proxies `/api/*` to `api:8080`.
2. **`api`** (`./AgentHub.Api/Dockerfile`, ASP.NET Core 10 + Git): runs the REST API, ASP.NET Identity auth, EF Core SQLite (`App_Data/app.db`), DataProtection key ring (encrypting stored GitHub PATs), background run queue, and Git workspace manager (`/workspaces`).
3. **`ollama`** (`ollama/ollama:latest`): runs the local LLM server on port `11434` using persistent volume `ollama_data`.
4. **`mailpit`** (`axllent/mailpit:latest`): captures outgoing SMTP messages on port `1025` and displays them in a browser inbox on port `8025`.

---

## Testing Features Walkthrough

### Testing Registration & Password Reset Emails (Mailpit)
1. Open `http://localhost:8080/auth` and register a new user account.
2. Click **Forgot password** and submit your email address.
3. Open **Mailpit** at `http://localhost:8025`.
4. Open the captured reset email and click the **Reset password** button (links automatically back to `http://localhost:8080/auth?mode=reset...`).

### Testing AI Agent Runs & GitHub Integration
1. Create a project and set a `https://github.com/owner/repo` repository URL.
2. *(Optional)* Add a GitHub Fine-Grained Personal Access Token (needs `Contents: Read & Write` and `Pull requests: Read & Write` on the target repo).
   - If you run **without a token**, the agent still clones public repos, edits files, runs tests, and commits changes to the isolated local worktree in `/workspaces` without pushing to GitHub.
3. Open **Agents** tab -> create an agent selecting your pulled Ollama model.
4. Open **Board** tab -> create a task, assign it to the agent, open the task drawer, and click **Run prompt** to stream live logs.

### Using an Already-Running Host Ollama (GPU / Native Install)
If Ollama is already running natively on your machine on port `11434`:
- Either stop your native Ollama service before `docker compose up --build`, **or**
- Point the API container to your host Ollama instance and skip starting the `ollama` container:
  ```bash
  OLLAMA_BASE_URL=http://host.docker.internal:11434 docker compose up --build web api mailpit
  ```

---

## Running Automated Tests

### Option A: Inside Docker (Recommended, Zero Local SDK Setup)
`compose.yaml` defines on-demand test services under the `tests` profile:

```bash
# Backend Unit + Integration tests (136 tests via xUnit + SQLite)
docker compose --profile tests run --rm api-tests

# Frontend TypeScript check + Vitest component/unit tests (88 tests via Vitest + MSW)
docker compose --profile tests run --rm web-tests
```

### Option B: Locally with Native Tools
Required tools for running everything natively without Docker:
- **.NET 10 SDK** (backend API & xUnit test suites)
- **Node.js 22+** and **npm** (frontend build, Vitest, Cypress, Playwright)
- **Git** (required by `AgentHub.Api` workspace cloning/worktrees)

Commands:

```bash
# 1. Backend unit + integration tests (136 tests)
dotnet test Agent-Runner.slnx

# 2. Frontend type-check, Vitest suite (88 tests), and V8 coverage
cd web
npm install
npm run lint
npm test
npm run test:coverage

# 3. Cypress browser component tests (Drag & Drop, portals, clipboard)
npm run test:ct

# 4. Playwright End-to-End tests (uses standalone mock API by default)
npx playwright install
npm run test:e2e
```

---

## Instant Standalone UI Demo (No Docker, No Backend, No AI)

The frontend includes an in-browser mock API (`VITE_USE_MOCK_API` enabled by default outside Docker) so you can inspect every screen, RBAC role, Kanban drag-and-drop flow, and simulated live agent log stream with only Node.js:

```bash
cd web
npm install
npm run dev
```

Open `http://localhost:3000/?autostart=1` (or sign in manually with `jane@agenthub.dev` / `password123`).

---

## Local Development Mode (Hot Reload + Scalar API Docs)

To run the backend in `Development` mode with `dotnet watch` and interactive **Scalar OpenAPI** docs (`http://localhost:5000/scalar`):

```bash
docker compose -f compose.yaml -f compose.dev.yaml up --build
```

---

## Environment Variables Reference

| Variable | Default (Docker Compose) | Description |
|---|---|---|
| `OLLAMA_BASE_URL` | `http://ollama:11434` | URL of the Ollama server reachable from the `api` container |
| `SMTP_HOST` | `mailpit` | SMTP hostname used by `SmtpEmailSender` |
| `SMTP_PORT` | `1025` | SMTP port used by `SmtpEmailSender` |
| `SMTP_FROM` | `noreply@agenthub.local` | Sender address for password reset emails |
| `FRONTEND_URL` | `http://localhost:8080` | Base URL embedded in password reset email links |
| `VITE_USE_MOCK_API` | `false` *(in Docker)* / `true` *(local dev)* | Controls whether the frontend uses `/api/*` or the browser mock fetch |
