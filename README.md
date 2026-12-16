# KubeVisualizer

An interactive, dark-themed architecture diagram for a live Kubernetes cluster.
Connects to your cluster, discovers Namespaces / Deployments / ReplicaSets /
StatefulSets / DaemonSets / CronJobs / Jobs / Pods / Services / Ingresses / ConfigMaps /
Secrets / PersistentVolumeClaims / PersistentVolumes / Nodes - plus Traefik IngressRoutes and Gateway API
Gateways / HTTPRoutes where those are installed - and renders them - and the
relationships between them - as a [React Flow](https://reactflow.dev) graph that
updates live as the cluster changes.

Built as an internal learning/showcase tool: simple and fast over
enterprise-grade. One admin token for login, no database - the cluster itself is the
source of truth.

![Graph overview](docs/screenshots/graph-overview.png)
![Pod details panel](docs/screenshots/pod-details.png)
![Secret reveal (optional, off by default)](docs/screenshots/secret-reveal.png)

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
- `backend.Tests/` - xUnit tests for the graph logic in `backend/Graph/` (relationship
  resolution, graph building, diffing), the live-update broadcast, how a watch treats a
  resource kind whose CRD is not installed, the Traefik / Gateway API models and the
  kubeconfig lookup. They run on hand-built `k8s.Models` objects and fake API calls, so
  no cluster is needed.
- `frontend/` - React + TypeScript + Vite + React Flow + Tailwind + shadcn/ui. See
  `src/nodes/` (custom node components), `src/panels/` (details panel), `src/graph/`
  (state, layout, filters, live-update wiring).
- `fixtures/sample-app.yaml` - a small demo app (Deployments, a StatefulSet with its
  PVCs, a DaemonSet, a CronJob, Services, an Ingress, a ConfigMap, a Secret) you can
  apply to any cluster to have something concrete to look at.
  `fixtures/sample-routes.yaml` adds a Traefik IngressRoute and a Gateway API
  Gateway + HTTPRoute for it, on clusters that have those CRDs (k3s does).
- `k8s/` - Kustomize manifests for running the image inside a cluster: `base/`
  (Namespace, ServiceAccount, ClusterRole, ClusterRoleBinding, Deployment, Service) and
  `overlays/homelab/` (GHCR image, Ingress with TLS).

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

Your browser opens at `http://localhost:5173` and asks for the admin token - set one
first, see [Authentication](#authentication). Details below.

## Authentication

The app has a single user: the admin, who signs in with one static token. The app
never generates or stores the token - it only reads it from configuration (key
`Auth:Token`, environment variable `Auth__Token`) and compares against it.

**1. Generate a token** (at least 20 characters) and keep it in your password manager:

```powershell
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))   # PowerShell
```

```bash
openssl rand -base64 32        # or: head -c 32 /dev/urandom | base64
```

Your password manager's built-in generator works just as well.

**2. Give it to the backend:**

- **Local development** - user secrets (kept outside the repo), from `backend/`:

  ```bash
  dotnet user-secrets set Auth:Token '<token>'
  ```

  or set `$env:Auth__Token = '<token>'` before `./start.ps1`.
- **In a cluster** - a Secret that the Deployment maps to `Auth__Token`:

  ```bash
  kubectl -n kube-visualizer create secret generic kube-visualizer-auth \
    --from-literal=token='<token>'
  kubectl -n kube-visualizer rollout restart deploy/kube-visualizer
  ```

**No token, no access.** If the token is missing or shorter than 20 characters the app
still starts and logs a warning, but nobody can sign in, every protected endpoint
answers `401`, and the login page explains what to set.

How it behaves:

- Signing in sets an `HttpOnly`, `SameSite=Strict` session cookie (`Secure` over
  HTTPS), valid for 7 days and renewed while you use the app. "Sign out" in the
  toolbar ends it.
- Everything needs a session - the REST API, the live-update hub and, when turned on,
  the [Secret reveal](#secret-reveal) endpoint - except `/api/auth/*`, the `/healthz/*`
  probes and the static frontend files.
- Login attempts are limited to 10 per minute per client address.
- To rotate the token, change the Secret / setting and restart: all existing sessions
  become invalid, because the cookie encryption key is derived from the token.

## Secret reveal

The details panel of a Secret always lists its key names. Showing the **values** (the
eye icon next to each key) is a separate feature, and it is **off by default**: the
reveal endpoint (`GET /api/resources/secret/{ns}/{name}/reveal`) then doesn't exist
(`404`), the app never reads a Secret's values from the cluster, and the panel shows
no eye icons.

With reveal on, text values are shown as they are. A value that is not text (a
keystore, a DER certificate) is shown base64-encoded and labelled `base64`, so that a
copied value is never a garbled version of the real one.

To turn it on, set the configuration key `Features:SecretReveal` (environment variable
`Features__SecretReveal`) to `true` and restart the backend. Any other value, or none,
keeps it off.

- **Local development** - from `backend/`:

  ```bash
  dotnet user-secrets set Features:SecretReveal true
  ```

  or set `$env:Features__SecretReveal = 'true'` before `./start.ps1`.
- **In a cluster** - uncomment the `Features__SecretReveal` entry in
  `k8s/base/deployment.yaml`, or add it to the container's `env` from an overlay, then
  re-apply. A quick test without changing the manifests:

  ```bash
  kubectl -n kube-visualizer set env deploy/kube-visualizer Features__SecretReveal=true
  ```

  Re-applying the manifests (`kubectl apply -k`) does **not** undo this. Apply only
  removes what an earlier apply set, and this env var was added outside the manifests.
  Turn reveal off explicitly:

  ```bash
  kubectl -n kube-visualizer set env deploy/kube-visualizer Features__SecretReveal-
  ```

The backend logs at startup whether reveal is on. To check the Deployment's setting
and what the running pod started with:

```bash
kubectl -n kube-visualizer set env deploy/kube-visualizer --list | grep Features__
kubectl -n kube-visualizer logs deploy/kube-visualizer | grep "Secret reveal"
```

With reveal on, a signed-in user can read every Secret the ServiceAccount can read: see
the [security note on Secrets](#security-note-on-secrets) before you turn it on.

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

This creates a `learning` namespace with a couple of Deployments, a StatefulSet, a
DaemonSet, a CronJob, Services, an Ingress, a ConfigMap, and a Secret - and a good
target for trying live updates:

```bash
kubectl scale deployment/api -n learning --replicas=5   # watch new Pods appear
kubectl delete pod <pod-name> -n learning                # watch it disappear
kubectl scale statefulset/db -n learning --replicas=3   # a new Pod and its own PVC
```

The CronJob starts a short Job every two minutes, so Jobs and their Pods come and go
on their own.

Remove it again with `kubectl delete -f fixtures/sample-app.yaml` (deleting the
namespace also removes the StatefulSet's PVCs).

### Kubeconfig requirements

The backend auto-detects its environment:

- **Locally**: uses your kubeconfig, looked up like `kubectl` does, with the context
  that is currently active (`kubectl config current-context`). Anything
  `kubectl get pods` can see, the app can see. The first of these that is set wins:
  1. `KUBEVIS_KUBECONFIG` - one file; this is what `./start.ps1 --admin` sets.
  2. `KUBECONFIG` - one file, or several separated by `;` on Windows (`:` elsewhere).
     Several files are merged the way `kubectl` merges them (the first file to define
     a value wins), and files that don't exist are skipped.
  3. `~/.kube/config`.

  The backend stops at startup with a `KubeConfigException` if it finds no kubeconfig.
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

### Running the tests

```bash
dotnet test --project backend.Tests     # from the repo root; no cluster needed
```

The tests run on Microsoft.Testing.Platform (switched on in `global.json`), so filters
use xUnit's own options, e.g. `--filter-class KubeVisualizer.Api.Tests.GraphDiffTests`
or `--filter-method "*Helm_release*"`.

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
kubectl -n kube-visualizer port-forward svc/kube-visualizer 8080:80
```

Then open `http://localhost:8080` and sign in - create the `kube-visualizer-auth`
Secret first, see [Authentication](#authentication). The container serves the built frontend and the
API from one process - there's nothing else to deploy. Everything lives in its own
`kube-visualizer` namespace (`kubectl delete -k k8s/` removes it again).

### Homelab / GitOps deployment

`k8s/overlays/homelab` needs no local image build: it pulls a pinned release from
GHCR and adds an Ingress with a TLS certificate issued by
[cert-manager](https://cert-manager.io).

Prerequisites: an ingress controller with a default IngressClass, cert-manager with a
`ClusterIssuer`, a DNS record for the host, and a published image - push a release
tag first (see [CI and prebuilt images](#ci-and-prebuilt-images)) and either make the
GHCR package public or add an `imagePullSecrets` patch.

1. In `k8s/overlays/homelab/` set the image tag (`kustomization.yaml`) and the host
   and `cert-manager.io/cluster-issuer` (`ingress.yaml`).
2. Deploy:

   ```bash
   kubectl apply -k k8s/overlays/homelab
   kubectl -n kube-visualizer rollout status deploy/kube-visualizer
   ```

3. Open `https://<your-host>`.

Create the admin token Secret as described in [Authentication](#authentication) -
without it the app is reachable but nobody can sign in. The overlay also sets
`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, so the app trusts the ingress controller's
`X-Forwarded-*` headers: the session cookie is marked `Secure` and the login rate limit
counts per real client address.

**From a GitOps repo (Flux / Argo CD)** you don't need to fork or copy the manifests.
Point a `kustomization.yaml` in your own repo at the overlay and patch what differs:

```yaml
apiVersion: kustomize.config.k8s.io/v1beta1
kind: Kustomization
resources:
  - https://github.com/<owner>/KubeVisualizer//k8s/overlays/homelab?ref=v1.2.3
images:
  - name: ghcr.io/nolah-insiron/kubevisualizer
    newName: ghcr.io/<owner>/kubevisualizer   # only if you publish your own image
    newTag: 1.2.3
patches:
  - target: { kind: Ingress, name: kube-visualizer }
    patch: |-
      - op: replace
        path: /metadata/annotations/cert-manager.io~1cluster-issuer
        value: my-issuer
      - op: replace
        path: /spec/rules/0/host
        value: kube.home.example
      - op: replace
        path: /spec/tls/0/hosts/0
        value: kube.home.example
```

Both Flux's `Kustomization` and an Argo CD `Application` can sync that directory as is.

### CI and prebuilt images

- **CI** (`.github/workflows/ci.yml`) runs on every pull request and on `main`:
  backend build and tests, frontend lint / type-check / build, a render of the Kustomize
  manifests, and an image build for both `linux/amd64` and `linux/arm64`. It never
  publishes anything.
- **Release** (`.github/workflows/release.yml`) builds the multi-arch image
  (`linux/amd64` + `linux/arm64`) and pushes it to GHCR. On a tag it first checks that
  the homelab overlay pins that same version, then runs the CI checks.

### Releasing

The homelab overlay pins the image tag (`newTag` in
`k8s/overlays/homelab/kustomization.yaml`), and GitOps users point at `?ref=vX.Y.Z`. So
the commit that gets tagged must already pin its own version:

1. **Bump the overlay.** Open a PR that sets `newTag: X.Y.Z`, and merge it. Until step 3
   has published the image, the overlay on `main` points at a tag that does not exist
   yet, so don't sync a deployment from `main` in between.
2. **Tag the merge commit** and push the tag:

   ```bash
   git switch main && git pull
   git tag vX.Y.Z && git push origin vX.Y.Z
   ```

3. **Let the Release workflow run.** It fails before publishing anything if `newTag` is
   not `X.Y.Z`. On success the image is
   `ghcr.io/<owner>/kubevisualizer:X.Y.Z`, also tagged `:X.Y`, `:latest` and
   `:sha-<short>`.
4. **Publish release notes** for `vX.Y.Z` on GitHub, with upgrade steps if the
   ClusterRole or the configuration changed.

The Release workflow can also be started manually (Actions -> Release -> Run workflow)
to publish an unreleased commit. That image is tagged `:sha-<short>` only, and the
overlay is not checked.

### Required RBAC

`k8s/base/clusterrole.yaml` grants a dedicated `kube-visualizer` ServiceAccount read-only
(`get`/`list`/`watch`) access, cluster-wide, to:

- core: `namespaces`, `pods`, `services`, `configmaps`, `secrets`, `nodes`,
  `persistentvolumeclaims`, `persistentvolumes`
- `apps`: `deployments`, `replicasets`, `statefulsets`, `daemonsets`
- `batch`: `jobs`, `cronjobs`
- `networking.k8s.io`: `ingresses`
- `storage.k8s.io`: `storageclasses`
- `traefik.io`: `ingressroutes`; `gateway.networking.k8s.io`: `gateways`, `httproutes` -
  only read where those CRDs exist

The backend waits for the first list of every kind before it builds the graph, so with
a ClusterRole that lacks one of these the graph stays empty and `/healthz/ready` answers
503 (the log names the kind that fails). Re-apply `k8s/` when upgrading to a version
that reads more kinds.

The Traefik and Gateway API kinds are the exception: they are optional. On a cluster
without their CRDs they are simply absent from the graph (one info line per kind in the
log), and a ClusterRole without their rules costs a warning, not the graph. The backend
looks for them again every minute, so installing Traefik or the Gateway API later needs
no restart.

This is intentionally the minimum needed to discover and render the resource kinds
the app visualizes. It's cluster-scoped (`ClusterRole` + `ClusterRoleBinding`, not
namespaced) because the tool's purpose is visualizing the whole cluster.

The Deployment runs hardened: non-root (UID 1654, the `app` user of the .NET images),
read-only root filesystem (only an `emptyDir` on `/tmp` is writable), no privilege
escalation, all Linux capabilities dropped and the `RuntimeDefault` seccomp profile.

### Health probes

- `/healthz/live` - the process answers. Used by the liveness probe and the Docker
  `HEALTHCHECK`. It stays healthy while the Kubernetes API is unreachable, because
  restarting the pod would not fix that.
- `/healthz/ready` - the initial cluster state is loaded and no resource kind's watch
  has been failing for longer than `Health:WatchFailureThreshold` (default 2 minutes,
  env var `Health__WatchFailureThreshold`). Write it as `hh:mm:ss`, e.g. `00:05:00`.
  Any other form (`5m`, `300`) stops the backend at startup with an error naming the
  setting. Used by the readiness
  probe, so the Service only sends traffic to a pod whose graph is loaded and current.
  Short API blips don't flip it: the watches relist on their own.

Both are unauthenticated and answer `200 Healthy` or `503 Unhealthy`.

### Security note on Secrets

Kubernetes RBAC can't restrict a role to "read key names but not values" - that
distinction exists only in this app's code. The graph API never includes Secret
values, and the only endpoint that decodes them
(`GET /api/resources/secret/{ns}/{name}/reveal`) is off by default
(see [Secret reveal](#secret-reveal)). The ServiceAccount itself can still read every
Secret in the cluster, so the pod's identity is sensitive either way.

With reveal on, the endpoint is called solely by the UI's explicit per-key "Reveal"
button, and whoever holds the admin token can reveal any Secret the ServiceAccount can
read - i.e. every Secret in the cluster - so treat the token like cluster-admin
credentials. Leave reveal off unless you need to read values from the UI.

The login is a deliberately small extra layer (one static token, no accounts, no MFA),
not a reason to expose the app publicly: keep it on your internal network, and that
goes for the homelab overlay's Ingress host too.

## Using it

- **Toolbar**: namespace filter, resource-type filter (checkboxes - everything is
  shown by default except ReplicaSets and pod-local Volumes, which mostly repeat what
  the Deployment and the Pod already say; hiding a type in the middle of an ownership
  chain, e.g. Jobs, keeps its neighbours connected), search (`⌘K`), fit-view, reset layout, refresh, a live
  connection indicator, and sign out.
- **Click any node** to open its details panel on the right. Secrets always show
  keys only. If [Secret reveal](#secret-reveal) is turned on, click the eye icon next
  to a key to fetch and reveal that value.
- **Drag nodes** to rearrange them. A dragged node keeps its place across live
  updates and reloads (stored in this browser's localStorage, per node id); the
  toolbar's **Reset layout** button forgets all of them and returns to the auto-layout.
  Click a node to dim everything not directly connected to it.
- **Which Node a pod runs on**: select a pod to draw a dotted line to its Node, or a
  Node to draw the lines from all its pods. These links are hidden otherwise - one per
  pod would bury the graph.
- Namespaces render as large dashed containers; each namespace's contents are
  auto-laid-out left-to-right following ownership (Deployment → ReplicaSet → Pod,
  StatefulSet / DaemonSet → Pod, CronJob → Job → Pod)
  and reference (Service → Pod, Ingress → Service, Pod → ConfigMap/Secret) direction.
- **Storage**: a PVC links to the PersistentVolume it is bound to. PVs sit in a lane
  of their own below the namespaces (like Nodes, they belong to no namespace); their
  details show capacity, access modes, reclaim policy, the StorageClass with its
  provisioner, what backs the volume (NFS server and path, hostPath, local path, CSI
  driver and volume handle) and, for node-local storage, which node holds the data.
  Under a namespace filter only the PVs bound to that namespace's claims stay visible.
- **Routing beyond Ingress**: a Traefik `IngressRoute` (`traefik.io/v1alpha1`) links
  to the Services its routes name; a Gateway API `Gateway` links to the `HTTPRoute`s
  attached to it, and each `HTTPRoute` to its backend Services
  (`gateway.networking.k8s.io/v1`). Unlike an Ingress these may point into another
  namespace, so their edges can cross namespace boxes.

## Scope / known limits

- Designed for small/medium clusters (the backend lists + watches 16 resource kinds, 19 with the optional ones,
  cluster-wide from a single instance, and rebuilds the whole graph on every
  debounced change) - not validated against clusters with thousands of nodes.
- A single admin token instead of user accounts, no persistence, no multi-cluster support. One backend instance talks to
  one cluster via one kubeconfig context or ServiceAccount.
- Volumes are shown for `EmptyDir`/`HostPath`/`PersistentVolumeClaim` sources;
  ConfigMap/Secret-backed volumes are represented via the existing "references" edge
  instead of a duplicate Volume node.
- Of Traefik's and the Gateway API's kinds only HTTP routing is shown: no
  `IngressRouteTCP`/`UDP`, `Middleware` or `TraefikService` nodes (an IngressRoute lists
  its middlewares and non-Service backends in its details), no `GRPCRoute`/`TLSRoute`,
  and only the `traefik.io` API group - not the `traefik.containo.us` one that Traefik
  v3 dropped.
