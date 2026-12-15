# KubeVisualizer

An interactive, dark-themed architecture diagram for a live Kubernetes cluster.
Connects to your cluster, discovers Namespaces / Deployments / ReplicaSets / Pods /
Services / Ingresses / ConfigMaps / Secrets / Nodes, and renders them - and the
relationships between them - as a [React Flow](https://reactflow.dev) graph that
updates live as the cluster changes.

Built as an internal learning/showcase tool: simple and fast over
enterprise-grade. No auth, no database - the cluster itself is the source of truth.

![Graph overview](docs/screenshots/graph-overview.png)
![Pod details panel](docs/screenshots/pod-details.png)
![Secret reveal](docs/screenshots/secret-reveal.png)

## Architecture

```
Kubernetes API
   |  (KubernetesClient: kubeconfig locally, ServiceAccount in-cluster)
ASP.NET Core backend
   |
REST API (initial/on-demand state)  +  SignalR (live deltas)
   |
React frontend
   |
React Flow visualization (dagre auto-layout, custom nodes/edges, details panel)
```

The backend does all Kubernetes-domain translation and hands the frontend a plain
graph:

```csharp
public record KubeGraph(IReadOnlyList<KubeNode> Nodes, IReadOnlyList<KubeEdge> Edges);
public record KubeNode(string Id, string Type, string Name, object Data);
public record KubeEdge(string Source, string Target, string Relation, object? Data = null);
```

- `backend/` - ASP.NET Core (net11.0), minimal APIs + SignalR. See `Kubernetes/` (cluster
  access + watch loops), `Graph/` (translation to the graph model), `Hubs/` (live push),
  `Models/NodeData/` (the typed shape each resource kind's `Data` carries).
- `frontend/` - React + TypeScript + Vite + React Flow + Tailwind + shadcn/ui. See
  `src/nodes/` (custom node components), `src/panels/` (details panel), `src/graph/`
  (state, layout, filters, live-update wiring).
- `fixtures/sample-app.yaml` - a small Deployment+Service+Ingress+ConfigMap+Secret you
  can apply to any cluster to have something concrete to look at.
- `k8s/` - manifests for running the built image inside a cluster (ServiceAccount,
  ClusterRole, ClusterRoleBinding, Deployment, Service).

## Prerequisites

- [.NET SDK 11](https://dotnet.microsoft.com/download) (`dotnet --version`)
- [Node.js 22.13+](https://nodejs.org) (current LTS: 26) and npm (`node --version`)
- A working `kubectl` pointed at the cluster you want to visualize (`kubectl get pods`
  should work) - the backend uses the exact same kubeconfig.

## Quick start

```bash
git clone <this-repo-url> KubeVisualizer
cd KubeVisualizer
kubectl get pods          # sanity check: your current kubectl context works
npm install && npm run dev  # or ./start.ps1 on Windows
```

Your browser opens at `http://localhost:5173`. Details below.

## Running locally

From the repo root, on Windows/PowerShell:

```powershell
./start.ps1
```

Or, equivalently (any shell):

```bash
npm install
npm run dev
```

Either way: this installs dependencies on first run, starts the backend (`dotnet run`,
on `http://localhost:5080`) and the frontend (Vite, on `http://localhost:5173`)
together, and opens your browser to `http://localhost:5173` once it's ready.
Ctrl+C stops everything.

### Pointing at a different cluster (`start.ps1` only)

To use a specific kubeconfig file instead of your default one (for example a
cluster's `admin.conf`) without changing your `kubectl` context:

```powershell
./start.ps1 --admin C:\path\to\admin.conf
```

If that kubeconfig's API server address isn't reachable from your machine (e.g. it
contains an internal IP), override just the host. The port and scheme are kept:

```powershell
./start.ps1 --admin .\admin.conf --remote k8s.example.com
```

`--remote` disables TLS certificate verification, because `admin.conf`
certificates rarely list the external name/IP. Run `./start.ps1 --help` for all
options. **Never commit a kubeconfig.** `admin.conf` is already in `.gitignore`.

Want something to look at right away? Apply the sample fixture to your cluster:

```bash
kubectl apply -f fixtures/sample-app.yaml
```

This creates a `learning` namespace with a couple of Deployments, a Service, an
Ingress, a ConfigMap, and a Secret - and a good target for trying live updates:

```bash
kubectl scale deployment/api -n learning --replicas=5   # watch new Pods appear
kubectl delete pod <pod-name> -n learning                # watch it disappear
```

Remove it again with `kubectl delete -f fixtures/sample-app.yaml`.

### Kubeconfig requirements

The backend auto-detects its environment:

- **Locally**: falls back to your kubeconfig (`~/.kube/config`, or `$KUBECONFIG`),
  using whatever context is currently active (`kubectl config current-context`).
  Anything `kubectl get pods` can see, the app can see.
- **In-cluster**: if it detects the standard ServiceAccount environment
  (`KubernetesClientConfiguration.IsInCluster()`), it uses that instead - see below.

### Running each half separately

```bash
# backend
cd backend
dotnet run                 # http://localhost:5080

# frontend (separate terminal)
cd frontend
npm install
npm run dev                # http://localhost:5173, proxies /api and /hubs to :5080
```

## Running inside Kubernetes

Build and load the image, then apply the manifests:

```bash
docker build -t kube-visualizer:latest .

# kind:
kind load docker-image kube-visualizer:latest
# minikube:
minikube image load kube-visualizer:latest
# Docker Desktop Kubernetes: no load step needed, it shares the local image cache

kubectl apply -k k8s/
kubectl port-forward svc/kube-visualizer 8080:80
```

Then open `http://localhost:8080`. The container serves the built frontend and the
API from one process - there's nothing else to deploy.

### CI and prebuilt images

- **CI** (`.github/workflows/ci.yml`) runs on every pull request and on `main`:
  backend build, frontend lint / type-check / build, and an image build. It never
  publishes anything.
- **Release** (`.github/workflows/release.yml`) builds the multi-arch image
  (`linux/amd64` + `linux/arm64`) and pushes it to GHCR. It runs the CI checks first.

To cut a release, tag a commit on `main`:

```bash
git tag v1.2.3 && git push origin v1.2.3
docker pull ghcr.io/<owner>/kubevisualizer:1.2.3   # also :1.2, :latest, :sha-<short>
```

The Release workflow can also be started manually (Actions -> Release -> Run workflow)
to publish an unreleased commit; that image is tagged `:sha-<short>` only.

### Required RBAC

`k8s/clusterrole.yaml` grants a dedicated `kube-visualizer` ServiceAccount read-only
(`get`/`list`/`watch`) access, cluster-wide, to:

- core: `namespaces`, `pods`, `services`, `configmaps`, `secrets`, `nodes`,
  `persistentvolumeclaims`
- `apps`: `deployments`, `replicasets`
- `networking.k8s.io`: `ingresses`

This is intentionally the minimum needed to discover and render the resource kinds
the app visualizes. It's cluster-scoped (`ClusterRole` + `ClusterRoleBinding`, not
namespaced) because the tool's purpose is visualizing the whole cluster.

The Deployment runs hardened: non-root (UID 1654, the `app` user of the .NET images),
read-only root filesystem (only an `emptyDir` on `/tmp` is writable), no privilege
escalation, all Linux capabilities dropped and the `RuntimeDefault` seccomp profile.

**Security note on Secrets**: Kubernetes RBAC can't restrict a role to "read key
names but not values" - that distinction exists only in this app's code. The graph
API never includes Secret values, and the only endpoint that decodes them
(`GET /api/resources/secret/{ns}/{name}/reveal`) is called solely by the UI's
explicit per-key "Reveal" button. But since this app has **no authentication**,
anyone who can reach it over the network can reveal any Secret the ServiceAccount
can read - i.e. every Secret in the cluster. That's an acceptable tradeoff for an
internal tool on a trusted network; it is not something you should expose publicly
or to an untrusted network without adding an auth layer in front of it.

## Using it

- **Toolbar**: namespace filter, resource-type filter (checkboxes - Deployments,
  Pods, Services, Ingresses, ConfigMaps, Secrets are shown by default; ReplicaSets
  and Nodes are hidden by default to reduce clutter, matching Kubernetes' own
  ownership-chain redundancy), search (`⌘K`), fit-view, refresh, and a live
  connection indicator.
- **Click any node** to open its details panel on the right. Secrets always show
  keys only; click the eye icon next to a key to fetch and reveal that value.
- **Drag nodes** to rearrange them within a session (not persisted - reload resets
  to the auto-layout). Click a node to dim everything not directly connected to it.
- Namespaces render as large dashed containers; each namespace's contents are
  auto-laid-out left-to-right following ownership (Deployment → ReplicaSet → Pod)
  and reference (Service → Pod, Ingress → Service, Pod → ConfigMap/Secret) direction.

## Scope / known limits

- Designed for small/medium clusters (the backend lists + watches 9 resource kinds
  cluster-wide from a single instance, and rebuilds the whole graph on every
  debounced change) - not validated against clusters with thousands of nodes.
- No auth, no persistence, no multi-cluster support. One backend instance talks to
  one cluster via one kubeconfig context or ServiceAccount.
- Volumes are shown for `EmptyDir`/`HostPath`/`PersistentVolumeClaim` sources;
  ConfigMap/Secret-backed volumes are represented via the existing "references" edge
  instead of a duplicate Volume node.
