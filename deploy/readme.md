# Local stack

Runs both APIs with the database they use, each in its own container: [compose.yaml](compose.yaml).

```
public-api  :8081 ─┬─► db   PostgreSQL 17   :5432
private-api :8082 ─┘
```

| Container | What it is | Defined by |
|---|---|---|
| `db` | a real PostgreSQL, seeded at startup | [db/init.sql](db/init.sql) |
| `public-api`, `private-api` | our APIs, built from their Dockerfiles | `src/Apis/*/Dockerfile` |

## Run

From the repo root, with `GITHUB_USERNAME` and `GITHUB_TOKEN` set (to restore `Csnet.Shared` during the image build):

```bash
docker compose -f deploy/compose.yaml up -d --build --wait

curl http://localhost:8081/      # library chain
curl http://localhost:8081/db    # row read from PostgreSQL

docker compose -f deploy/compose.yaml down   # no volume: the DB starts empty and is seeded again next time
```

## Endpoints (both APIs)

| Endpoint | Uses | Answer |
|---|---|---|
| `GET /` | the libraries | `Hello World from LibC -> ...` (public) / `LibB -> ...` (private) |
| `GET /db` | PostgreSQL, table `greetings` | `Hello World from PostgreSQL (PublicApi)` / `(PrivateApi)` |
| `GET /external` | `GET {ExternalApi:BaseUrl}/hello` with header `X-Api-Key` | fails here: no external API runs in this stack |

## Configuration given to the APIs

| Config | Source | In compose |
|---|---|---|
| general settings | `appsettings.json` | inside the image |
| `ConnectionStrings:Default` | env var `ConnectionStrings__Default` | `environment:` |
| `ExternalApi:ApiKey` | file `/run/secrets/ExternalApi__ApiKey` | `secrets:` from [dev-secrets/](dev-secrets/) |

The DB password and the API key are **throwaway local values**, valid only against these containers. That is why
they are committed (`dev-secrets/`, not the git-ignored `secrets/`). Real values never go in the repo.

## Run an API outside Docker (`dotnet run`)

Start only the database, then run the API on your machine. `appsettings.Development.json` already points to
`localhost:5432`:

```bash
docker compose -f deploy/compose.yaml up -d --wait db
dotnet run --project src/Apis/Csnet.PublicApi
```
