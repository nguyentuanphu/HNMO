HNMO
====

Everything in this folder: the game, its server and admin panel, and a small
database that keeps your progress. You play in a web browser. The same folder runs on
Windows, Ubuntu/Linux and macOS (runtime/ has what each system needs).

START
  Windows: double-click "Start HNMO.bat". No window stays open: HNMO's icon appears
           next to the clock (right-click it: open the game, the admin panel, the log, or
           Stop HNMO). Your progress is saved.
           Visible console window (troubleshooting): run `Start HNMO.bat /window` (or
           `--window`), set `HNMO_WINDOW=1`, or set `"ConsoleWindow": true` in
           `save/hnmo-settings.json`.
           (Tiếng Việt: Bấm đúp "Start HNMO.bat" để chạy ngầm có biểu tượng khay hệ thống;
           muốn hiện cửa sổ console hãy chạy `Start HNMO.bat /window` hoặc đặt `"ConsoleWindow": true`.)
  macOS:   extract HNMO-macos.zip and double-click "Start HNMO.app". Your save
           is under Library/Application Support/HNMO in your home folder.
           The portable HNMO.zip still supports Start HNMO.command and
           keeps saves inside its HNMO folder.
           (Tiếng Việt: Giải nén HNMO-macos.zip rồi bấm đúp "Start HNMO.app".)
  Ubuntu/Debian: open "HNMO-linux.deb" in the software installer, choose Install,
           then open HNMO from the applications menu. The first launch copies the
           files to `~/.local/share/HNMO` (or `$XDG_DATA_HOME/HNMO`).
           (Tiếng Việt: Mở "HNMO-linux.deb" bằng trình cài ứng dụng, chọn Cài đặt,
           rồi mở HNMO từ danh sách ứng dụng.)
  Other compatible Linux desktops: use the extracted HNMO.zip with
           ./start-hnmo.sh. PostgreSQL is included for x64 and ARM64 on Linux
           and macOS. Builds made without the bundled database can use an
           existing PostgreSQL installation.
  RHEL / Oracle Linux / Fedora: extract the Linux tar.gz archive (with game data)
           into a folder in your home directory (for example ~/HNMO) and run
           ./start-hnmo.sh. Requires `libicu` (on RHEL/Oracle Linux/Fedora:
           `sudo dnf install libicu`; on minimal Ubuntu/Debian using tar.gz
           instead of `.deb`, install the distro `libicu` package). Open the game
           and web ports in firewalld if needed:
             sudo firewall-cmd --permanent --add-port=8080/tcp --add-port=44405/tcp --add-port=55901/tcp
             sudo firewall-cmd --reload
           SELinux: keep SELinux enabled; running from your home folder works
           without changes. If you place files under /opt for systemd, label them
           with semanage fcontext -a -t bin_t "/opt/hnmo(/.*)?" and
           restorecon -Rv /opt/hnmo (systemd /opt context not tested in CI).
           (Tiếng Việt: Trên RHEL / Oracle Linux / Fedora, hãy giải nén bản tar.gz
           vào thư mục trong home như ~/HNMO rồi chạy ./start-hnmo.sh. Cần có
           `libicu` (RHEL/Oracle Linux/Fedora: `sudo dnf install libicu`; trên
           Ubuntu/Debian tối giản dùng tar.gz thay vì `.deb` cần cài gói `libicu`).
           Mở cổng firewalld bằng hai lệnh firewall-cmd ở trên; giữ nguyên SELinux —
           chạy từ thư mục home không cần chỉnh sửa, còn nếu đặt ở /opt cho
           systemd thì gán nhãn bằng semanage fcontext và restorecon, lưu ý ngữ
           cảnh systemd /opt chưa được kiểm thử trên CI.)
  To stop on macOS or Linux, choose "Stop HNMO" on the admin panel's Server control page (http://localhost:8095/server-control).
  The log (what the old window showed): the admin panel's "Server log" page, or
  save/logs (launcher.log, server.log, database.log).

  The website opens in your browser at http://localhost:8080/ when it's ready: server
  information, rankings, the event schedule, accounts. The game loads in the background;
  "Enter the game" starts it (also at http://localhost:8080/index.html). The very
  first start sets up the save game and takes up to a few minutes.

PLAY ON IPHONE (TAILSCALE)
  EN: Install Tailscale on this PC and on your iPhone, sign in to the same Tailscale
      account, then open the Tailscale link (or scan the QR code) shown on /control.
  VI: Cài Tailscale trên máy tính này và trên iPhone, đăng nhập cùng tài khoản Tailscale,
      rồi mở liên kết Tailscale (hoặc quét mã QR) hiển thị trên trang /control.

  Windows may warn "Windows protected your PC" (the files aren't signed):
  click "More info" and "Run anyway". (Tiếng Việt: Bấm "More info" -> "Run anyway".)
  macOS may ask you to approve a build downloaded from the official HNMO release.
  Open System Settings → Privacy & Security and choose Open Anyway for Start HNMO.
  (Tiếng Việt: Mở Cài đặt hệ thống → Quyền riêng tư & Bảo mật → Vẫn mở cho Start HNMO.)
  Admin panel (Server control): http://localhost:8095/server-control (Start/Stop/Restart each realm and service, logs, backups, startup).
  On Windows, right-click the HNMO icon next to the clock > Open the admin panel. On first run (before the host account exists) or if the admin panel cannot start, http://localhost:8080/control opens setup/rescue; otherwise it redirects straight to Server control.
  Windows 11 "Smart App Control blocked a file": Windows marks everything that came from
  the internet. Before unzipping: right-click HNMO.zip, Properties, tick "Unblock", OK,
  then Extract All again. Already unzipped: open PowerShell in the HNMO folder and run
    Get-ChildItem -Recurse | Unblock-File

SAVE GAME
  Progress is saved in the "save" folder: accounts, characters, items, guilds, coins.
  To back it up, stop the game and copy the "save" folder. To start over, stop the
  game and delete the "save" folder.

ACCOUNTS AND COINS
  On the website (Account section) or /account.html
  (friends use your address instead of localhost).
  - Sign in with Google: set a Google client id in the admin panel, Plugins,
    "Website (admin address, Google sign-in)".
  - Create an account: new accounts get free cash shop coins.
  - My coins: shows an account's coins.
  First, once, on the host computer:
    1. Open http://localhost:8080/control when HNMO starts for the first time: it shows progress and asks for the host account (name,
       private e-mail, password of 12 or more characters). Nothing is made for you. Once created, it sends you straight
       to the admin panel (http://localhost:8095/server-control).
       No browser on this computer? With HNMO running: ./start-hnmo.sh --create-admin --email you@example.com
       (Start HNMO.bat --create-admin --email ... on Windows); it asks for the password. A lost password:
       ./start-hnmo.sh --reset-admin-password (only works on this computer, as the user that started HNMO).
    The website connection (the Administrator API key players' registration and sign-in need) is made
    together with the host account and saved in save/api-key.txt: nothing more to do. Only if
    setup says it could not be made, or you upgraded from a version which did not make it:
    2. In the admin panel open "API keys", create a key with the role "Administrator", copy it, and check Server control / Host settings.
  Test accounts also work: test0 ... test9, test300, test400 (password = name).

IN THE GAME
  Log in, pick or create a character (Dark Wizard, Dark Knight and Fairy Elf;
  the other classes unlock later in the game). Click to walk, right-drag to turn,
  mouse wheel to zoom. Press Enter to chat; "/move devias" travels to Devias.

ADMIN PANEL
  http://localhost:8095/  - on the host computer.
  Through the website: a random, hard-to-guess address made for this folder, shown on
  http://localhost:8080/control (an admin login is always needed there; it stays closed
  until an admin user exists). Change it in the admin panel, Plugins, "Website (admin
  address, Google sign-in)". Leave it empty to allow the admin panel only on the host computer.
  From afar the 6-digit code of an authenticator app is needed: set it up first on the
  host computer (admin panel, "2FA & Security"). After the code was right once, that
  browser is trusted for 30 days (only the password then); "Forget every trusted browser"
  on that page ends it everywhere. The same address opens every panel:
  Season 9's under ".../s9/", the Arena's under ".../arena/", one sign-in for all.
  From afar, Host settings shows only the server plan (ports and folders: host computer only).

UPDATES
  Admin panel, "HNMO update": shows this folder's version and the newest one, with its
  notes. "Update to <version>" downloads only the files that changed, makes a backup of the save
  game, stops HNMO, puts the new files in and starts it again (a few minutes; players
  are disconnected meanwhile). The save game stays as it is. If the new version doesn't
  start, the old files and the save game from before the update come back by themselves.
  What happened is in save/logs/update.log; the backup is in save/backups.

PLAYERS AT ONCE
  The Free plan lets up to 10 players be in the game at once, Season 6.3, Season 9 and the
  Arena together (an account playing in two of them counts once). A paid plan raises that:
  admin panel, "Server plan". A plan file from the owner (license.hnmo) works too: put it
  next to "Start HNMO" and restart. The server's log says what it allows ("HNMO license: ...")
  and this computer's id, which the owner needs for a plan tied to this computer.

PLAY WITH FRIENDS
  One person runs this folder (the host); friends need only a web browser.

  Same Wi-Fi: friends open http://HOST-IP:8080/ (Windows: "ipconfig" shows the
  host's IPv4 address, e.g. 192.168.1.20). Allow "HNMO" through the firewall when
  Windows asks (Private networks).

  Friends elsewhere, without opening ports - Tailscale (free):
    1. The host and every friend install Tailscale (tailscale.com) and sign in.
    2. The host shares ONLY this game computer with each friend: Tailscale admin
       console -> Machines -> this game computer -> "Share", and sends them the
       invite link. Never use "Invite users" to add friends to your whole tailnet
       (where your other management devices live).
    3. Friends open http://HOST-TAILSCALE-IP:8080/ (the host's 100.x.y.z address,
       shown in the Tailscale app).

  VPS / public server (host has a public IP or domain):
    Friends connect directly to your public website address and need NO Tailscale
    at all. Set GameAddress in the admin panel (Host settings) if behind cloud
    NAT, and open/forward TCP ports 8080 and 44406 (plus +100/+200/+300 for extra
    realms).

LICENSES
  HNMO: licenses/LICENSE.txt. Parts made by others: licenses/THIRD-PARTY-NOTICES.txt.
