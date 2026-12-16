# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

KubeVisualizer connects to a live Kubernetes cluster and renders its resources and
their relationships as an interactive React Flow graph, with live updates as the
cluster changes. It's an internal learning/showcase tool: **simple and fast over
enterprise-grade**. One static admin token for login, no database, no persistence —
the cluster itself is the source of truth. Don't introduce patterns (repositories, CQRS, DI-heavy abstractions,
Redux, etc.) that this deliberately avoided.

## Commands

Run from the repo root unless noted.

```bash
# Start everything (installs frontend deps on first run, starts backend + frontend,
# opens the browser). Runs in the foreground; Ctrl+C stops all three processes.
./start.ps1          # Windows/PowerShell
npm install && npm run dev   # any shell, equivalent

# Backend only
cd backend && dotnet run                 # http://localhost:5080
cd backend && dotnet build

# Backend tests (xUnit v3; needs no cluster)
dotnet test --project backend.Tests
dotnet test --project backend.Tests --filter-class KubeVisualizer.Api.Tests.GraphDiffTests
dotnet test --project backend.Tests --filter-method "*Helm_release*"

# Frontend only
cd frontend && npm run dev               # http://localhost:5173, proxies /api and /hubs to :5080
cd frontend && npm run lint              # eslint .
cd frontend && npx tsc --noEmit -p tsconfig.app.json   # type-check without building

# Production build (frontend static assets published into backend's wwwroot happens
# only via the Dockerfile; this script just builds each half separately)
npm run build

# Docker (multi-stage: builds frontend, then backend serves it as static files)
docker build -t kube-visualizer:latest .
```

CI (`.github/workflows/ci.yml`) runs on every PR and on `main`: backend build + tests, frontend
lint + type-check + build, a `kubectl kustomize` render of `k8s/`, and a Docker image
build for amd64 and arm64. It never publishes. Images are
pushed to `ghcr.io/<owner>/kubevisualizer` only by `.github/workflows/release.yml`
(on `v*.*.*` tags or a manual run), which calls the CI workflow first and then builds
a multi-arch (amd64 + arm64) image. The Dockerfile build stages run on `$BUILDPLATFORM`
and cross-target `$TARGETARCH` - keep it that way so the arm64 image never needs QEMU.

**Releasing** (README "Releasing"): first a PR that bumps `newTag` in
`k8s/overlays/homelab/kustomization.yaml` to `X.Y.Z`. After it merges, tag the merge
commit `vX.Y.Z` and push the tag. Then write the GitHub release notes. On a tag push,
`release.yml`'s `overlay-tag` job fails before CI and publishing when `newTag` doesn't
match, because GitOps users deploy the overlay at `?ref=vX.Y.Z`. Don't bump `newTag`
in a feature PR.

**Tests** (`backend.Tests/`, xUnit v3): cover the pure graph logic —
`RelationshipResolver`, `GraphBuilder`, `GraphDiff` — plus one broadcast tick of
`ClusterWatchService` (`RebuildAndBroadcastAsync`, `internal` for the tests, with a
hand-written recording hub) and its initial-graph broadcast (`PublishInitialGraphAsync`), how an informer treats a kind the cluster does not serve
(`Informer`, also `internal`, driven with fake list/watch delegates), the hand-written
CRD models (`CustomResourceTests`, from JSON manifests), the kubeconfig lookup (`KubeClientFactory.BuildConfig`,
which takes the environment as a lookup function, so tests never touch the real one)
and the `Features:SecretReveal` flag (`SecretRevealTests`: the real endpoint mapping on
a loopback Kestrel, without auth, with a Kubernetes client whose HTTP calls end in a
recording `DelegatingHandler`, so it proves that reveal off means no Secret read; the
fake response must set `RequestMessage` or the client throws; it also covers binary
values and API error mapping), and the health threshold parsing (`HealthSettingsTests`).
Fixtures are `k8s.Models` objects
built with the factories in `backend.Tests/K8s.cs` and loaded into a `ClusterSnapshot`
via `K8s.Snapshot(...)`; when adding a resource kind or relation, extend those and add
the cases next to the existing ones. The suite runs on Microsoft.Testing.Platform
(`test.runner` in `global.json` — without it `dotnet test` refuses xunit.v3 4.x on
this SDK), so filters are xUnit's `--filter-class`/`--filter-method`, not VSTest's
`--filter`, and there are no VSTest packages (`Microsoft.NET.Test.Sdk`,
`xunit.runner.visualstudio`) to add. A watch event replaces
the whole object in the snapshot, so tests that simulate a change should swap
objects/collections rather than mutate them in place: node data shares label and
annotation dictionaries with the k8s model.

Everything else (the informers' list/watch against a real API server, auth, the
frontend — no Jest/Vitest configured) is still verified by running the app against a
real cluster (see README's fixture at
`fixtures/sample-app.yaml`).

**Manifests** (`k8s/`): Kustomize. `base/` deploys into the `kube-visualizer`
namespace with the locally built `kube-visualizer:latest` image (`kubectl apply -k k8s/`)
and reads `Auth__Token` from the optional `kube-visualizer-auth` Secret;
`overlays/homelab/` swaps in a pinned GHCR tag, adds an Ingress and enables forwarded
headers. Check changes with
`kubectl kustomize k8s/overlays/homelab`.

**Admin token**: without `Auth:Token` (min. 20 chars) nobody can log in. For local
dev run `dotnet user-secrets set Auth:Token '<token>'` in `backend/` once, or set
`$env:Auth__Token`.

**Secret reveal**: off unless `Features:SecretReveal` is `true`. To test the reveal
button locally run `dotnet user-secrets set Features:SecretReveal true` in `backend/`,
or set `$env:Features__SecretReveal = 'true'`. In `k8s/base/deployment.yaml` the env
var is only a commented example, so a deployment keeps it off.

**Kubeconfig**: the backend needs a working `kubectl` context locally or, when running
in-cluster, the standard ServiceAccount environment. Off-cluster,
`Kubernetes/KubeClientFactory.cs` looks it up in this order: `KUBEVIS_KUBECONFIG`
(`start.ps1 --admin`), then `$KUBECONFIG` (a path list, merged first-wins like
kubectl), then `~/.kube/config`. Don't switch it to the client's `BuildDefaultConfig()`:
with no kubeconfig at all that silently targets `http://localhost:8080` instead of
failing at startup.

## Architecture

### The core contract

The backend does 100% of the Kubernetes-domain translation; the frontend only ever
sees this flat shape (defined in `backend/Models/KubeGraph.cs`, mirrored in
`frontend/src/api/types.ts`):

```csharp
public record KubeGraph(IReadOnlyList<KubeNode> Nodes, IReadOnlyList<KubeEdge> Edges);
public record KubeNode(string Id, string Type, string Name, object Data);
public record KubeEdge(string Source, string Target, string Relation, object? Data = null);
```

`Type` is one of `Namespace`/`Deployment`/`ReplicaSet`/`StatefulSet`/`DaemonSet`/
`CronJob`/`Job`/`Pod`/`Service`/`Ingress`/`IngressRoute`/`Gateway`/`HTTPRoute`/
`ConfigMap`/`Secret`/`Node`/`Volume`/`PersistentVolumeClaim`/`PersistentVolume` and selects both the frontend's React Flow node
component and which typed record in `backend/Models/NodeData/` fills `Data`. `Id` is
a stable, human-readable key (`{kind}/{namespace}/{name}`, `{kind}/{name}` for
cluster-scoped kinds, `volume/{namespace}/{pod}/{volume}` for a pod's synthetic
emptyDir/hostPath Volume node), built by `Graph/IdBuilder.cs`. IDs must be unique
(`GraphDiff` and React Flow both key by them), so only ever join name parts with `/`,
which k8s names cannot contain — never with `-`. They are **not** the k8s UID, because
the UID changes across pod recreation but the frontend cares about logical identity
across graph rebuilds. `Relation` on an edge is one of `owns`/`selects`/`routes`/
`references`/`mounts`/`binds`/`scheduled-on`.

### Backend pipeline (`backend/`)

1. `Kubernetes/KubeClientFactory.cs` picks in-cluster vs. kubeconfig via
   `KubernetesClientConfiguration.IsInCluster()`.
2. `Kubernetes/ClusterWatchService.cs` (a `BackgroundService`) runs one minimal
   **informer** per resource kind, feeding `Graph/ClusterSnapshot.cs` (an in-memory
   `ConcurrentDictionary` per kind, keyed by UID — the only mutable state in the
   backend): list → replace the kind's whole dictionary → watch from the list's
   `resourceVersion` (with bookmarks) via the client's `WatchList*ForAllNamespacesAsync`
   APIs (not the older `WatchAsync` extension — that one's obsolete). A normal watch
   end — which the client surfaces as an `HttpRequestException` wrapping
   `EndOfStreamException` — re-watches from the last `resourceVersion`; `410 Gone`
   relists at once; any other error relists after a 1s→30s backoff. Only a relist
   learns about objects deleted while the watch was down, so never "just restart the
   watch". The initial graph is built once every kind has completed its first list
   (retried, so an unreachable API server at startup doesn't crash the process).
   It is then sent to every connected client as a `GraphSnapshot`
   (`PublishInitialGraphAsync`). Kestrel answers before that, with an empty graph, and
   the debounced ticks diff against the initial graph, so without this broadcast a
   browser that connected early would never get it.
   Each list/event signals a bounded `Channel<bool>`.
   - **Optional kinds** (`Informer(..., optional: true)`, used by `CustomResourceInformer`
     for Traefik `IngressRoute` and Gateway API `Gateway`/`HTTPRoute`): a 404 (CRD not
     installed) or 403 (ClusterRole older than the kind) on list or watch is not a
     failure - the store is emptied, the kind counts as synced and healthy, and it is
     tried again every minute. Never make a kind every cluster has optional: its 403
     would then show as "no such objects" instead of failing readiness.
   - `StorageClass` is watched but is no node: `GraphBuilder` only reads it to describe
     a PersistentVolume's class.
   - The client has no models for those CRDs: `Kubernetes/CustomResources/` holds
     hand-written ones with only the fields `GraphBuilder` reads (`[JsonPropertyName]`
     on every property), listed through `CustomObjects.ListCustomObjectForAllNamespacesAsync<T>`
     and watched through the untyped `WatchListCustomObjectForAllNamespacesAsync`
     (each event's object is a `JsonElement`). `CustomResourceTests` pins the property
     names to real manifests. A CRD's schema allows more than the typed kinds do
     (e.g. no `spec` at all), so read them null-safely - one throwing object would stall
     every graph update.
3. A debounce consumer loop drains that channel (coalescing rapid-fire changes over
   ~500ms — e.g. a 5-replica scale-up), rebuilds the **whole** graph via
   `Graph/GraphBuilder.cs` (cheap enough to always fully rebuild rather than
   incrementally patch), diffs it against the previous graph with
   `Graph/GraphDiff.cs`, and pushes only the delta over SignalR. A tick that throws is
   logged and skipped, and the next change tries again: the loop shares a
   `Task.WhenAll` with the never-ending informers, so an exception escaping it would
   stop live updates for good without a log line.
   - `GraphDiff` deliberately does **not** use C# record `==` for change detection:
     `KubeNode`/`KubeEdge`'s `Data` records contain `List<>`/`Dictionary<>` fields
     rebuilt fresh via LINQ on every `GraphBuilder.Build()` call, so record equality
     (reference equality on those nested collections) would treat every node as
     "changed" on every tick. It compares `JsonSerializer.Serialize()` output instead.
4. `Graph/RelationshipResolver.cs` holds the pure matching logic (owner-reference
   lookup by UID - Deployment → ReplicaSet → Pod, StatefulSet/DaemonSet/Job → Pod,
   CronJob → Job; a StatefulSet's template-created PVCs by name; the backend/parent
   references of IngressRoutes and HTTPRoutes with their defaulting rules;
   label-selector matching, config/secret/volume reference scanning, named
   `targetPort` resolution against container ports) that `GraphBuilder` calls into
   when constructing edges. Reference and mount scanning covers init containers too
   (`AllContainers`, native sidecars included). A generic ephemeral volume mounts its
   claim `{pod}-{volume}`. A Deployment's current ReplicaSet is the one with the highest
   `deployment.kubernetes.io/revision`, not the newest one, because a rollback reuses an
   old ReplicaSet.
5. `Graph/GraphCache.cs` holds the latest built graph so REST reads
   (`Endpoints/ClusterEndpoints.cs`) never rebuild or touch the k8s API. The REST API
   is deliberately small: `/api/cluster` (the whole graph; the frontend filters it
   itself), `/api/features` and `/api/auth/*`. The exception is
   `GET /api/resources/secret/{ns}/{name}/reveal`, the **only** endpoint that reads
   live from the cluster and returns decoded Secret values, called solely by the
   UI's explicit per-key reveal button. It is mapped only when
   `Features:SecretReveal` is `true` (off by default, see Feature flags below). It
   decodes strictly as UTF-8. A value that is not text comes back base64-encoded and
   listed in `binaryKeys` (the UI labels it). Kubernetes API errors map to `404`/`403`,
   or `502` with a log line, never an unhandled 500.
   Secret values never appear anywhere else (not in `SecretNodeData`, not in the
   graph payload).
6. `Hubs/ClusterHub.cs` is a read-only push channel (`GraphSnapshot` on connect,
   then `NodesUpserted`/`NodesRemoved`/`EdgesUpserted`/`EdgesRemoved`) — no
   client-to-server hub methods exist.
7. Health: `/healthz/live` (process answers — liveness probe and Docker `HEALTHCHECK`
   via `--healthcheck`) and `/healthz/ready` (`Kubernetes/ClusterSyncStatus.cs`: first
   graph built and no informer failing for over `Health:WatchFailureThreshold`, default
   2 min). The informers report into `ClusterSyncStatus`; keep liveness independent of
   the API server — a restart doesn't fix an unreachable cluster. The threshold is read
   once at startup (`HealthSettings`) and accepts only `hh:mm:ss`. An invalid value
   stops startup: plain `TimeSpan` parsing would read `120` as 120 days.

### Auth (`backend/Auth/`, `frontend/src/auth/`)

Single admin, one static token from configuration (`Auth:Token`); the app never
generates or stores it. `AuthSetup.cs` registers built-in cookie auth plus a
**fallback authorization policy**, so every endpoint (REST, the hub, debug) needs a
session unless it calls `.AllowAnonymous()` — only `/api/auth/*`, `/healthz/*` and
the SPA fallback do. Static files are served before the auth middleware. No token
configured = fail closed (401 everywhere, login impossible, warning at startup).
The cookie is encrypted with a key derived from the token (`AdminToken.CookieKey`,
`FixedKeyDataProtector`) instead of the Data Protection key ring: sessions survive
restarts without storage (read-only root filesystem), and rotating the token
invalidates them. No extra NuGet/npm packages — keep it that way.

On the frontend `auth/authStore.ts` holds the session status from
`GET /api/auth/status`; `App.tsx` renders `auth/LoginPage.tsx` instead of the graph
unless it is `authenticated`. A `401` from REST or a dropped hub connection triggers
a status re-check, and leaving the authenticated state resets the graph store.

### Feature flags (`backend/Features/`, `frontend/src/api/featureStore.ts`)

`FeatureFlags` is read once at startup from the `Features` configuration section
(env vars `Features__*`) and registered as a singleton. Every flag is **off unless set
to `true`**: a missing value or one that is not a boolean means off (fail closed), and
a change needs a restart. Today there is one flag, `Features:SecretReveal`. Off, the
reveal endpoint is not mapped at all, so nothing in the app reads a Secret's values.
`Program.cs` logs its state at startup. `GET /api/features` (behind auth, like
everything else) returns the flags. The frontend's `featureStore` loads them with the
graph (`useClusterGraph`'s refresh) and treats them as off until they have loaded.
`SecretDetails.tsx` shows the eye buttons only with `secretReveal` on. A reveal `404`
reloads the flags, to tell a deleted Secret from reveal being turned off since.
Keep new flags off by default, and gate them in the backend (not mapped or not run),
not only in the UI.

### Frontend pipeline (`frontend/src/`)

1. `graph/useClusterGraph.ts` seeds the graph via REST (`api/client.ts`) on mount,
   then opens the SignalR connection (`api/signalr.ts`) which drives the same store
   actions for live deltas. A fresh SignalR connection always gets a full
   `GraphSnapshot` on connect, which doubles as the reconnect safety net. The hub
   connection never gives up: reconnects and the first `start()` retry with 0s, 1s,
   2s … 30s (capped, ±20% jitter), and every failed attempt re-checks the session, so
   a revoked session ends in the login page instead of an endless "Offline".
2. `graph/graphStore.ts` (zustand) is the single source of truth: it keeps the raw
   `KubeNode`/`KubeEdge` maps *and* the derived React Flow `nodes`/`edges`. Any
   mutation (`loadGraph`/`upsertNodes`/`removeNodes`/`upsertEdges`/`removeEdges`)
   re-derives the flow nodes via `graph/mapKubeGraph.ts` (assigns each node a
   `parentId` of its namespace's group node, from `data.namespace`) and re-runs
   `graph/layout.ts`.
3. `graph/layout.ts` is a two-level dagre layout: each namespace's members are laid
   out independently (`rankdir: 'LR'`, following ownership/reference direction),
   namespace boxes are then packed into rows, and the cluster-scoped kinds
   (`graph/clusterScoped.ts`: `Node`, `PersistentVolume`) go below, one wrapped lane
   per kind. Their data records have no `Namespace`, their cards take edges on a top
   handle, and under a namespace filter `filters.ts` keeps only the ones a visible node
   points at (`scheduled-on`, `binds`) - a new cluster-scoped kind needs all three. Node height is *estimated* per type from its data
   (container count, port count, etc.) since dagre needs a size up front and doesn't
   measure real DOM — if a node component's content grows, bump its estimate here or
   cards will visually overlap. A node's position is preserved across relayouts once
   the user has dragged it, and is otherwise recomputed on every structural change.
   Dragged positions live in the store's `manualPositions` and in localStorage
   (`graph/savedPositions.ts`, every access in try/catch), so they survive a reload;
   the toolbar's Reset layout clears them. Positions of nodes that no longer exist are
   dropped when a non-empty graph loads - never on an empty one, which is what a
   backend that is still starting sends.
4. `graph/filters.ts` (`useVisibleGraph`) derives `hidden`/`dimmed` flags from the
   namespace/resource-type filters (`graph/uiStore.ts`) and from a selected node's
   one-hop neighborhood, without touching the underlying store. It also **bridges**
   edges across a filtered-out intermediate node (e.g. when ReplicaSets are hidden —
   their default state — it synthesizes a direct Deployment→Pod edge) so hiding a
   resource type never visually disconnects the graph. `scheduled-on` edges (one per
   pod) are hidden unless they touch the selected node; the Node card's target handle
   is on top (`NodeShell`'s `targetPosition`) because its lane is below the namespaces.
   A node component with `hasTarget`/`hasSource` off must never be the target/source of
   an edge - React Flow then logs `error#008` per edge per render and draws nothing.
5. `nodes/` has one custom React Flow component per resource type plus a shared
   `NodeShell`; `nodes/index.ts`'s `nodeTypes` map and `nodes/resourceMeta.tsx`'s
   icon/color table are keyed by the same `KubeNode.Type` strings as the backend.
   `panels/` mirrors this 1:1 for the details panel (`DetailsPanel.tsx` switches on
   type). Adding a resource kind means, on the backend: `ClusterSnapshot`, an informer
   in `ClusterWatchService`, a `NodeData` record, `GraphBuilder`, the ClusterRole
   (`k8s/base/clusterrole.yaml` - a kind the ServiceAccount cannot list blocks the
   initial graph for good) and the `K8s` test factories; on the frontend: `api/types.ts`,
   `nodes/*Node.tsx` + `nodes/index.ts`, `panels/*Details.tsx` + `DetailsPanel.tsx`,
   `resourceMeta.tsx`, a `--color-k8s-*` accent in `index.css`, `uiStore.ts` (filter +
   default visibility) and `layout.ts` (width + height estimate). The `Record<KubeNodeType, …>`
   maps make `tsc` flag whichever of those is missing.

### Path aliases & dev proxy

Frontend uses `@/*` → `src/*` (see `tsconfig.app.json` and `vite.config.ts`).
`vite.config.ts` proxies `/api` and `/hubs` (ws) to `http://localhost:5080` in dev, so
the frontend never needs CORS config against the backend locally — `Program.cs` only
enables CORS when `IsDevelopment()`.

### UI library note

shadcn/ui components in `components/ui/` are generated on **Base UI**
(`@base-ui/react`), not Radix — its composition rules are stricter than Radix's in a
couple of places that have already bitten this repo: `CommandDialog`'s children must
be wrapped in a `<Command>` root (cmdk's `Input`/`List` need that context), and any
`DropdownMenuCheckboxItem`/`DropdownMenuLabel` must live inside a `<DropdownMenuGroup>`
— omitting either throws at runtime, not at compile time, so exercise new menu/command
UI in a browser (e.g. via Playwright), not just `tsc`.

### React Flow note

The graph runs on `@xyflow/react` v13 (the renamed successor of `reactflow`). Things
that differ from most examples online, which are written for v11/v12:

- `onNodesChange`/`onEdgesChange` receive a changeset object, applied with
  `changes.applyTo(nodes)` - there is no `applyNodeChanges`.
- A node's rendered size is `node.measured`, not `node.width`/`height` (those now
  *set* a size). `graphStore`'s `rebuildFlow` creates new node objects on every change
  and carries `measured` over, so cards are not measured again each time.
- Node data must be an open record: the stores use `KubeFlowNode`/`KubeFlowEdge`
  (`graph/flowTypes.ts`), node components `KubeNodeProps<TData>`
  (`nodes/shared/kubeNodeProps.ts`).
- Its stylesheet is imported in `index.css` and lives in the CSS layer `xyflow`, which
  the `@layer` line at the top of that file orders between Tailwind's `base` and
  `utilities`. The app is always dark, hence `forceColorMode="dark"` (the default
  would follow the OS) and the `--xy-background-color` override.
- The graph mirrors the cluster, so nothing may be deleted from the UI:
  `deleteKeyCode={null}`. React Flow's default (`Backspace`) removes the selected node,
  a namespace box with all its children, and their edges.
- `graphStore.rebuildFlow` clears `selectedNodeId` once that node leaves the store.
  Otherwise `filters.ts` would dim everything around a node that no longer exists.
  `DetailsPanel` keys the detail component by node id, so a panel's local state (e.g.
  revealed Secret values) never carries over to another resource.
- The namespace dropdown (`NamespaceFilter.tsx`) is derived from the store's
  `Namespace`/`Pod` nodes, so it stays live. There is no `/api/namespaces` endpoint.

### Dependency pins

Everything tracks the latest stable release, except (re-check when upgrading):

- `typescript` stays on 6.0.x — `typescript-eslint` does not support TypeScript 7 yet
  (peer range `<6.1.0`). Bump once typescript-eslint adds support.
- `global.json` pins the .NET SDK feature band (`rollForward: latestFeature`); keep it,
  the `TargetFramework` and the Dockerfile `sdk`/`aspnet` image tags in step.
