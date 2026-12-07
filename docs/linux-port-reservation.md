# Linux Host Port Reservation (`i179`)

On Linux, the default ephemeral port range (`net.ipv4.ip_local_port_range`) is `32768-60999`.
HNMO's default ConnectServer, GameServer, and bridge/chat ports fall inside this range:

- ConnectServer: `44405`–`44606`
- GameServer / Chat / internal ports: `45901`–`45999` and `55901`–`55999`

When outbound client/database connections or earlier test processes allocate ephemeral ports, Linux can assign one of these ports as a source port, causing `SocketException (98): Address already in use` when HNMO starts.

## Recommended sysctl configuration on Linux hosts

Reserve the HNMO port ranges so the kernel never hands them out as ephemeral source ports:

```bash
sudo sysctl -w net.ipv4.ip_local_reserved_ports=44405-44606,45901-45999,55901-55999
```

To persist across reboots, write `/etc/sysctl.d/99-hnmo-ports.conf`:

```ini
net.ipv4.ip_local_reserved_ports = 44405-44606,45901-45999,55901-55999
```

Then reload:

```bash
sudo sysctl --system
```
