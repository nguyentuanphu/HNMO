---
title: Kubernetes
sidebar_position: 5
description: Hosting the distributed deployment of HNMO on Kubernetes with Dapr and a Helm chart.
---

# Kubernetes

:::warning[Experimental]
Like the [distributed deployment](distributed.md) it's based on, this is
experimental. It requires a good understanding of Kubernetes and of the
[distributed deployment](distributed.md).
:::

The Helm chart in `deploy/kubernetes/hnmo`
deploys the same containers as the [docker compose file](distributed.md), but
lets Kubernetes and Dapr do what the compose file does by hand:

| Workload | Kind | Instances |
|---|---|---|
| Central server (connect servers, login, guild, friend, chat server) | StatefulSet | Exactly one |
| Admin panel | StatefulSet | One |
| Game servers | One StatefulSet per game server | `gameServer.replicas` servers, one pod each |

All of them are StatefulSets, because the names of their pods have to be stable:
each pod gets its own queues in RabbitMQ, which are named after the pod. For the
central server, it also ensures that there are never two of them, not even
during an update — it keeps its state in memory.

The Dapr sidecars are injected by Dapr, the Dapr components (pub/sub with
RabbitMQ, state with Redis, secrets from Kubernetes secrets) are part of the
chart.

## Game servers

The chart creates one single-replica StatefulSet per game server:

* **Server N has id `gameServer.idOffset` + N.** The chart sets `GS_ID`
  explicitly. A game server definition must exist for each id.
* **Each server has Dapr app id `game-server-{id}`.** Live administration uses
  request/response calls to that exact server; existing notifications still use
  pub/sub. StatefulSet names include the server id and keep RabbitMQ queue
  identities stable.
* **They listen on the same ports,** `gameServer.listenerPort` and the following
  ones, one per client version (see
  [`GS_LISTENER_PORT`](distributed.md#gs_listener_port)). The chat server,
  however, listens on the port which is configured in the database, so it has to
  match `centralServer.service.chatServerPort` — see
  [upgrading an existing installation](../reference/ports.md#upgrading-an-existing-installation)
  if your database was initialized by an older version.

When upgrading a chart which used one shared game-server StatefulSet, first
scale that old StatefulSet to zero and wait for all players to be saved and
logged off. Then upgrade the chart. This avoids running old and new pods with
the same game server ids simultaneously. Server ids remain unchanged in the
database.

The game clients connect to the game servers directly, so they must be reachable
from outside the cluster. With `gameServer.exposure: hostPort` (the default),
each game server listens on these ports of its node, and announces the IP of its
node to the clients (`gameServer.resolveIp: hostIP`). Because they all use the
same ports, Kubernetes schedules at most one game server per node. If the IP
which Kubernetes knows for a node isn't the one the clients can reach, set
`gameServer.resolveIp` to e.g. `public`.

On shutdown, a game server saves and disconnects its players. It gets
`gameServer.terminationGracePeriodSeconds` for that. Its Dapr sidecar stays up
until the game server is done, so that the players get logged off at the central
server.

## Requirements

* **Dapr** in the cluster, e.g. with its Helm chart (the address of the Dapr Helm
  repository is in the [Dapr documentation](https://docs.dapr.io/operations/hosting/kubernetes/kubernetes-deploy/)):

  ```bash
  helm repo add dapr <Dapr Helm repository URL>
  helm install dapr dapr/dapr --namespace dapr-system --create-namespace --wait
  ```

* **The HNMO images.** There are no up-to-date published images yet. Build
  them from the sources and push them to a registry your cluster can pull from:

  ```bash
  cd src
  docker build -f Dapr/CentralServer.Host/Dockerfile -t <registry>/hnmo-central:<tag> .
  docker build -f Dapr/GameServer.Host/Dockerfile -t <registry>/hnmo-game:<tag> .
  docker build -f Dapr/AdminPanel.Host/Dockerfile -t <registry>/hnmo-admin:<tag> .
  ```

* **PostgreSQL, RabbitMQ and Redis.** For development and tests, the chart
  deploys simple instances of them (`infrastructure.enabled`). For production,
  use your own and configure `database`, `rabbitmq` and `redis`.
* **Database connections.** `database.maxConnections` (default `300`, like the
  packaged HNMO) starts the bundled PostgreSQL with that `max_connections` and is
  passed to every HNMO program as `HNMO_DB_MAX_CONNECTIONS`, which sizes their
  connection pools. With your own database, set it to that database's
  `max_connections`, or `0` to let the programs read it from the database. Each
  program's pools are sized as if at most three programs share the limit: with
  more game server replicas, raise the database's limit.

## Installation

```bash
helm install hnmo deploy/kubernetes/hnmo --namespace hnmo --create-namespace \
  --set image.registry=<registry> --set image.tag=<tag> \
  --set adminPanel.bootstrapUser.name=admin --set adminPanel.bootstrapUser.password=<password>
```

Then open the admin panel, e.g. with `kubectl port-forward`, or through the
ingress (`ingress.enabled`), which routes `/admin` to the admin panel and
`/serverInfo` to the central server. Install the database on the
[Setup page](../admin-panel/setup.md). The central and game servers become ready
afterwards — see the [health endpoints](distributed.md#health-endpoints).

The game clients connect to the connect servers through the service
`<release>-central-server`, which is a `LoadBalancer` by default
(`centralServer.service`).

See `values.yaml` (`deploy/kubernetes/hnmo/values.yaml`)
for all settings.

## Limitations

* **One release per namespace.** The connection strings are stored in the secret
  `connectionstrings`, whose name is fixed.
* **The game servers need a node each,** when they're exposed with `hostPort`.
  Other ways, e.g. one `LoadBalancer` service per game server, need an IP per
  game server which the game server knows, which isn't supported yet.
* **No live map** through the ingress: it's served by each game server under
  `/gameServer/<id>/`, which would need a route per pod.
* Observability: set `otlpEndpoint` to the OTLP endpoint of your collector.

The chart protects each game server's internal administration routes with Dapr's
app API token (`dapr.io/app-token-secret`). It creates and reuses a random Secret
across upgrades. To manage rotation yourself, set `gameServer.appTokenSecret` to
an existing Secret containing the `token` key. The application and its sidecar
must receive the same token; restart both after rotating it. Unauthenticated
requests to the pod's administration routes are rejected.

The chart reuses its generated Secret through Helm's `lookup`, which returns
nothing when a tool renders the chart with `helm template` (for example Argo CD).
There, a new token would be generated on every sync. In such GitOps setups,
create the Secret yourself and set `gameServer.appTokenSecret`.
