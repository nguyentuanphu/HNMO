# HNMO: everything a friend needs

There are two ways to play. Pick one.

## 1. Play together with the host (no download)

All you need is a web browser and Tailscale (free).

1. Install Tailscale: <https://tailscale.com/download>, and sign in.
2. Ask the host to **Share** only that single game computer from their Tailscale admin page (**Machines -> their game computer -> Share**) and send you the invite link — accept it. *(Hosts should never use "Invite users" to add friends to their whole tailnet, where other personal or management devices live.)*
3. The host starts HNMO and sends you their Tailscale address (it looks like
   `100.x.y.z`, shown in the Tailscale app on their computer).
4. Open `http://100.x.y.z:8080/` in your browser (with the host's address).
5. Click **Create one** to make an account (you get free coins), then log in and
   create your character.

> **Playing on a VPS or public server?** If the host gave you a public website address or domain (not a `100.x.y.z` Tailscale address), open that address directly in your browser — you do **not** need Tailscale at all.

Your character lives on the host's computer, so you can only play while the host
has HNMO running.

## 2. Play on your own computer (offline or as a host)

1. Download **[HNMO.zip](https://hnmo.au/download)**
   (about 700 MB; this link always gives the newest version).
2. Right-click the zip and choose **Extract All**. You get a folder called `HNMO`.
3. Open it and double-click **Start HNMO.bat**. Keep the window that opens; closing
   it stops the game.
   - If Windows says "Windows protected your PC", click **More info** and
     **Run anyway** (the files aren't signed).
   - The very first start sets up the save game and takes a few minutes.
4. The game opens in your browser at <http://localhost:8080/>. Log in with a test
   account (`test300` / `test300`) or create your own at
   <http://localhost:8080/account.html>.

Nothing else needs to be installed. Your progress is saved in the `save` folder
inside `HNMO`; to back it up, stop the game and copy that folder.

To let others join *your* game:

- **Home PC (Tailscale):** open the Tailscale admin page -> **Machines**, pick **only this game computer** -> **Share** (never use "Invite users" to add friends to your whole tailnet, where your other management devices live), and send them the invite link plus your `100.x.y.z` Tailscale address.
- **VPS / public server:** give friends your public website address directly — they connect directly and need **no Tailscale at all**.
  - **Host public TCP ports (EN / VI):** Web `8080` (or `443` with `80` → `443` behind a reverse proxy/tunnel); Desktop S6.3 (`s6`) `44406`, `45901-45906`, `45980`, plus `+100` for S9 (`44506`, `46001-46006`, `46080`), `+200` for Arena (`44606`, `46101-46106`, `46180`), and `+300` for Classic 0.97d (`44706`, `46201-46206`, `46280`) for each enabled realm. Never open loopback-only admin, bridge, or database ports.
    - Only if you use an external Classic Windows client (1.04.03 / 0.97d): TCP `44405` (`+100` S9 `44505` / `+200` Arena `44605` / `+300` Classic `44705`).
  - **Cổng TCP công khai cho máy chủ (VI):** Web `8080` (hoặc `443` kèm `80` → `443` sau reverse proxy/tunnel); Desktop S6.3 (`s6`) `44406`, `45901-45906`, `45980`, cộng `+100` cho S9 (`44506`, `46001-46006`, `46080`), `+200` cho Arena (`44606`, `46101-46106`, `46180`), và `+300` cho Classic 0.97d (`44706`, `46201-46206`, `46280`) theo từng cụm đang bật. Tuyệt đối không mở cổng nội bộ chỉ chạy loopback.
    - Chỉ mở nếu dùng client Classic Windows bên ngoài (1.04.03 / 0.97d): TCP `44405` (`+100` S9 `44505` / `+200` Arena `44605` / `+300` Classic `44705`).

The `README.txt` inside the `HNMO` folder explains more: accounts and coins, the
admin panel, and the first-time setup of the account page.

## In the game

- Click to walk, right-drag to turn the camera, mouse wheel to zoom.
- Enter opens the chat; `/move devias` travels to Devias.

## Something doesn't work?

- **The page doesn't load (part 1):** check that Tailscale is connected on both
  computers and that the host's HNMO window is still open.
- **"Wrong password":** the account doesn't exist yet on that game; create it at
  `/account.html` first.
- **The HNMO window says "HNMO couldn't start" or "HNMO stopped":** read the message in it. Usually HNMO is
  already running, or another program uses one of its ports (8080, 44406, 45901-45906, 45980);
  close the other one and try again.
