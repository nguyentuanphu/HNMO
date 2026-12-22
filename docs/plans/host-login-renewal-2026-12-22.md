# Host sign-in renewal (Community plan, 1.0.9)

Each time the host signs in to the HNMO account, the free server gets a new period. Free servers keep every feature; this
rule only asks the host to come by.

| Days since the sign-in (default) | State | What happens |
|---|---|---|
| 0-22 | active | nothing |
| 23 | early reminder | a banner with the button "Sign in to renew" in the admin panel |
| 30 | reminder | the banner, and a notice to the game masters in the game |
| 44 | restricted | no new accounts or characters; one game realm (Season 6.3, Season 9 or Classic) can start, the Arena not; players read why |
| 51 | start lock | a running game keeps running; the next start waits for the host's sign-in |

## Rules

- Nobody is disconnected and nothing is lost: saves, backups, the database, the website, the Hub link and the admin panel
  work in every state. Under the start lock the primary realm's program still starts, with its game closed, so the host can
  sign in; the game then opens by itself.
- A restart or an update which would stop a running game is refused while the next start is locked.
- The switch, the day numbers (at least 7 days for each step), the exemption of a host and the time come from the Hub,
  signed, in the optional `hostLogin` claim of the feature policy. This computer's clock does not count.
- Days on which the Hub could not be reached are not counted. After 14 days without the Hub only the reminder is left.
- Paid plans follow their licence and are not covered. Offline accounts count the same way.
- **Default: off.** Without the Hub's setting, or when it is unreadable, malformed or not signed for this computer, nothing
  applies.

## Where

- `HostLoginClaim` (HNMO.Security.Core): the signed setting. `HostLoginRenewal` (HNMO.Integrity): the decision, without any
  input or output. `HostLoginRenewalStore`: reads the save folder for it.
- `SeasonAdmissionService.ApplyHostLogin`: which realms may start. `HostLoginStartGate` and `HostLoginRenewalService`
  (HNMO.Startup): the start of the game inside a realm's program, the notices and the rare questions to the Hub.
- `HostLoginBanner` (admin panel); `AccountWriteOperations`, `AccountController` and `CreateCharacterAction`: what is paused.
