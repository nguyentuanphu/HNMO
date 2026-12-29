# All-in-one deployment with Traefik

The compose files in this folder are documented on the documentation website:

* [All-in-one with Traefik](../../docs-website/docs/deployment/all-in-one-traefik.md)
  — the routing labels, the docker network, HTTPS, and the note that Traefik has
  to be restarted after an admin panel user was added
* [Deployment overview](../../docs-website/docs/deployment/overview.md) — how
  this variant compares to the others

Short version, for a local test:

```bash
docker network create proxy
docker compose -f docker-compose.yml up -d
```

The admin panel is then available at http://admin.docker.localhost/. It
needs a login from the start, so set `HNMO_ADMIN_USER` and `HNMO_ADMIN_PASSWORD`
in the `.env` file before the first start. Set your own `DB_ADMIN_PW` there, too:
the default password of the database is publicly known.

To additionally export logs, metrics and traces to a bundled Grafana under
http://admin.docker.localhost/grafana/, add `-f docker-compose.monitoring.yml`
to the command — see [monitoring](../../docs-website/docs/deployment/all-in-one-traefik.md#optional-monitoring-with-grafana).
