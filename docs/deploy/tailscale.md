# Tailscale Sharing for Home-Hosted HNMO Servers

Use Tailscale **Share** to let friends connect to a home-hosted HNMO server without opening router ports or exposing your management plane.

## Rule: Share the single game machine — never invite friends to your tailnet

- **Tag the game server as `tag:game`:** expose only game and web ports (`80`/`443` or `8080`, `44406`, `45901–45906`, `45980`, plus enabled realm offsets `+100` S9, `+200` Arena, `+300` Classic).
- **Keep management on `tag:mgmt` (owner-only):** SSH, RDP, AdminPanel (`8095–8098`), PostgreSQL (`55432`), and management hubs (`dktx`) must stay restricted to `autogroup:owner` / the owner account.
- **Share only the single `tag:game` machine:** in the Tailscale Admin Console, open the game machine menu and select **Share…** to send a single-machine invite link to friends. Never add friends as tailnet users.

## Paired Management Devices

To manage HNMO remotely over your private Tailscale network (for example from `dktx`):

1. On the host computer, create a short-lived one-time pairing code (`POST /api/control/pairing/start` with `Viewer`, `Operator`, or `Administrator` role).
2. From the management device on your tailnet (or configured `TrustedControlProxies`), redeem the code (`POST /api/control/pairing/redeem`).
3. Use the returned per-device bearer token on control API calls. Paired device hashes live in `save/paired-devices.json` (protected with owner + `SYSTEM` ACL / `0600` and excluded from backups).
4. List or revoke individual devices anytime (`GET /api/control/devices`, `POST /api/control/devices/{deviceId}/revoke`) without rotating tokens on other devices.
