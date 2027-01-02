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
           `save/hnmo-settings.json`. Note: closing a plain console window or logging off
           on Windows only gives ~5 s before Windows forces it closed; use the tray icon's
           "Stop HNMO" (or Windows service mode) so realms can finish saving players.
           (Tiếng Việt: Bấm đúp "Start HNMO.bat" để chạy ngầm có biểu tượng khay hệ thống;
           muốn hiện cửa sổ console hãy chạy `Start HNMO.bat /window` hoặc đặt `"ConsoleWindow": true`.
           Lưu ý: đóng cửa sổ console thường hoặc đăng xuất trên Windows chỉ cho ~5 giây trước
           khi bị buộc tắt; hãy dùng "Stop HNMO" ở khay hệ thống hoặc chế độ dịch vụ Windows để lưu xong người chơi.)
  macOS:   extract HNMO-macos.zip and double-click "Start HNMO.app". It runs in the
           background (no Dock icon or Terminal window opens). The first start
           sets up the folder and database and can take up to a few minutes; wait for the
           ready dialog ("Sign up as host" / "Open admin panel").
           Your save is under ~/Library/Application Support/HNMO/save.
           Logs: ~/Library/Application Support/HNMO/save/logs/console.log
           (also launcher.log, server.log, database.log, update.log).
           Tip: ~/Library is hidden in Finder — press Cmd+Shift+G and paste
           ~/Library/Application Support/HNMO.
           To stop: choose "Stop HNMO" on http://127.0.0.1:8095/server-control or
           run "~/Library/Application Support/HNMO/stop-hnmo.sh" in Terminal.
           The portable HNMO.zip still supports Start HNMO.command and
           keeps saves inside its HNMO folder.
           (Tiếng Việt: Giải nén HNMO-macos.zip rồi bấm đúp "Start HNMO.app". Ứng dụng
           chạy nền, không hiện biểu tượng trên Dock hay cửa sổ Terminal. Lần đầu mở có thể mất
           vài phút để cài đặt thư mục và cơ sở dữ liệu; hãy chờ hộp thoại sẵn sàng
           ("Đăng ký làm chủ server" / "Mở trang quản trị").
           Dữ liệu lưu tại ~/Library/Application Support/HNMO/save.
           Nhật ký: ~/Library/Application Support/HNMO/save/logs/console.log
           (cùng launcher.log, server.log, database.log, update.log).
           Mẹo: ~/Library bị ẩn trong Finder — bấm Cmd+Shift+G rồi dán
           ~/Library/Application Support/HNMO.
           Dừng server: chọn "Tắt HNMO" trong trang quản trị http://127.0.0.1:8095/server-control
           hoặc chạy "~/Library/Application Support/HNMO/stop-hnmo.sh" trong Terminal.)
  Ubuntu/Debian: open "HNMO-linux-x64.deb" (or "HNMO-linux-arm64.deb") in the software installer, choose Install,
           then open HNMO from the applications menu. The first launch copies the
           files to `~/.local/share/HNMO` (or `$XDG_DATA_HOME/HNMO`).
           (Tiếng Việt: Mở "HNMO-linux-x64.deb" hoặc "HNMO-linux-arm64.deb" bằng trình cài ứng dụng, chọn Cài đặt,
           rồi mở HNMO từ danh sách ứng dụng.)
  Other compatible Linux desktops: use the extracted HNMO.zip with
           ./start-hnmo.sh. PostgreSQL is included for x64 and ARM64 on Linux
           and macOS. Builds made without the bundled database can use an
           existing PostgreSQL installation.
  RHEL / Oracle Linux / Fedora: extract the Linux tar.gz archive (with game data)
           into a folder in your home directory (for example ~/HNMO) and run
           ./start-hnmo.sh. Requires `libicu` (on RHEL/Oracle Linux/Fedora:
           `sudo dnf install libicu`; on minimal Ubuntu/Debian using tar.gz
           instead of `.deb`, install the distro `libicu` package). Open the public
           web and desktop game ports in firewalld if needed (web: 8080, or 443
           with 80->443 behind a reverse proxy/tunnel; desktop S6.3: 44406,
           45901-45906, 45980; add +100 for S9: 44506, 46001-46006, 46080;
           +200 for Arena: 44606, 46101-46106, 46180; +300 for Classic 0.97d:
           44706, 46201-46206, 46280 for each enabled realm; never open
           loopback-only admin, bridge, or database ports):
             sudo firewall-cmd --permanent --add-port=8080/tcp --add-port=44406/tcp --add-port=45901-45906/tcp --add-port=45980/tcp
             sudo firewall-cmd --reload
           SELinux: keep SELinux enabled; running from your home folder works
           without changes. If you place files under /opt for systemd, label them
           with semanage fcontext -a -t bin_t "/opt/hnmo(/.*)?" and
           restorecon -Rv /opt/hnmo (systemd /opt context not tested in CI).
           (Tiếng Việt: Trên RHEL / Oracle Linux / Fedora, hãy giải nén bản tar.gz
           vào thư mục trong home như ~/HNMO rồi chạy ./start-hnmo.sh. Cần có
           `libicu` (RHEL/Oracle Linux/Fedora: `sudo dnf install libicu`; trên
           Ubuntu/Debian tối giản dùng tar.gz thay vì `.deb` cần cài gói `libicu`).
           Mở các cổng TCP công khai trong firewalld bằng hai lệnh ở trên (web:
           8080, hoặc 443 kèm 80->443 sau reverse proxy/tunnel; desktop S6.3:
           44406, 45901-45906, 45980; cộng thêm +100 cho S9: 44506, 46001-46006,
           46080; +200 cho Arena: 44606, 46101-46106, 46180; +300 cho Classic
           0.97d: 44706, 46201-46206, 46280 cho mỗi cụm đang bật; tuyệt đối không
           mở các cổng nội bộ chỉ chạy loopback). Giữ nguyên SELinux —
           chạy từ thư mục home không cần chỉnh sửa, còn nếu đặt ở /opt cho
           systemd thì gán nhãn bằng semanage fcontext và restorecon, lưu ý ngữ
           cảnh systemd /opt chưa được kiểm thử trên CI.)
  To stop on macOS or Linux, choose "Stop HNMO" on the admin panel's Server control page (http://127.0.0.1:8095/server-control).
  The log (what the old window showed): the admin panel's "Server log" page, or
  save/logs (launcher.log, server.log, database.log).

  When HNMO has started, open the website in your browser at http://localhost:8080/: server
  information, rankings, the event schedule, accounts. The game loads in the background;
  "Enter the game" starts it (also at http://localhost:8080/index.html). The very
  first start sets up the save game and takes up to a few minutes.

PLAY ON IPHONE (TAILSCALE)
  EN: Install Tailscale on this PC and on your iPhone, sign in to the same Tailscale
      account, then open the Tailscale link shown in the HNMO host window (or Admin panel).
  VI: Cài Tailscale trên máy tính này và trên iPhone, đăng nhập cùng tài khoản Tailscale,
      rồi mở liên kết Tailscale hiển thị trong cửa sổ HNMO (hoặc trang quản trị).

  Windows may warn "Windows protected your PC" (the files aren't signed):
  click "More info" and "Run anyway". (Tiếng Việt: Bấm "More info" -> "Run anyway".)
  macOS may block an unsigned download from the internet. On macOS 15 (Sequoia),
  right-click → Open no longer bypasses Gatekeeper: open the app once (click Done),
  then go to System Settings → Privacy & Security, choose Open Anyway for
  Start HNMO, and confirm with your password or Touch ID.
  (Tiếng Việt: macOS có thể chặn bản tải chưa ký từ internet. Trên macOS 15 (Sequoia),
  chuột phải → Mở không còn bỏ qua Gatekeeper: hãy mở ứng dụng một lần (bấm Xong),
  sau đó vào Cài đặt hệ thống → Quyền riêng tư & Bảo mật → chọn Vẫn mở cho
  Start HNMO và xác nhận bằng mật khẩu hoặc Touch ID.)
  Admin panel (Server control): http://127.0.0.1:8095/server-control (Start/Stop/Restart each realm and service, logs, backups, startup).
  On Windows, right-click the HNMO icon next to the clock > Open the admin panel (or click Sign up in the HNMO host window on first run). On first run, the sign-up link opens http://127.0.0.1:8095/create-host-account.
  If a restore or an update stopped halfway and the realms can't start: on Windows press "Get my data back" in the HNMO window; on Linux run ./start-hnmo.sh --rescue (on macOS Start HNMO.app: cd "~/Library/Application Support/HNMO" && ./start-hnmo.sh --rescue) while HNMO is running.
  (Tiếng Việt: Nếu khôi phục hoặc cập nhật bị dừng giữa chừng: trên Windows bấm "Lấy lại dữ liệu" trong cửa sổ HNMO; trên Linux chạy ./start-hnmo.sh --rescue, trên macOS với Start HNMO.app chạy cd "~/Library/Application Support/HNMO" && ./start-hnmo.sh --rescue khi HNMO đang chạy.)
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
    1. On first start, no browser opens automatically. On Windows, click "Sign up" (or the offline host link) in the HNMO host window;
       on macOS with Start HNMO.app, click "Sign up as host" in the ready dialog (can take up to a few minutes on first start; no Terminal opens);
       on Linux or portable macOS HNMO.zip, open the sign-up link printed in your terminal (run ./start-hnmo.sh to print it) to create the host account:
       sign in with Google first, or use the offline link for a name and password of 12 or more characters. Nothing is made for you.
       Once created, it signs you in and opens the setup wizard (http://127.0.0.1:8095/finish-setup), where e-mail, contact, game address, and server brand are configured.
       No browser on this computer? With HNMO running, run the command in the HNMO folder (on macOS Start HNMO.app: ~/Library/Application Support/HNMO): ./start-hnmo.sh --create-admin --email you@example.com --server-name "My Server"
       (Start HNMO.bat --create-admin --email ... on Windows); it shows the host agreement
       (--language vi for Vietnamese), asks whether you accept it, then asks for the password. A lost password:
       ./start-hnmo.sh --reset-admin-password (only works on this computer, as the user that started HNMO).
       Going back to an HNMO older than 1.0.9? First, with HNMO running: ./start-hnmo.sh --move-world-data-back
       ("Start HNMO.bat" --move-world-data-back on Windows). It puts the Season 6.3 data back where the older
       version looks for it, with everything played since and the current settings of the shared admin panel,
       and asks before it starts. The older version doesn't start without it.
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
  http://127.0.0.1:8095/ (an admin login is always needed there; it stays closed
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
  What happened is in save/logs/update.log; the backup is in save/backups
  (on macOS Start HNMO.app: under ~/Library/Application Support/HNMO/save/).

  Manual update from a zip: stop HNMO first ("Stop HNMO" in the admin panel, or
  the tray icon next to the clock), keep the "save" folder as it is, right-click the
  new zip -> Properties -> tick "Unblock" on Windows 11, unpack over the HNMO folder,
  start HNMO again, and wait until it reaches 100%. Both the built-in updater and
  unpacking a zip replace "web/appsettings.json" with the release copy; keep custom
  ports and host settings in "save/hnmo-settings.json" (or Admin panel -> "Host
  settings"), which stays untouched inside "save/".
  (Tiếng Việt: Cập nhật thủ công từ file zip: tắt HNMO trước ("Tắt HNMO" trong Trang
  quản trị hoặc từ biểu tượng khay hệ thống), giữ nguyên thư mục "save", bấm chuột
  phải vào file zip mới -> Properties -> chọn "Unblock" trên Windows 11, giải nén đè
  vào thư mục HNMO, mở lại HNMO và chờ chạy đủ 100%. Cả trình cập nhật tích hợp lẫn
  giải nén đè đều thay file "web/appsettings.json" bằng bản mới; hãy giữ cài đặt cổng
  và server trong "save/hnmo-settings.json" hoặc mục "Cài đặt server" của Trang
  quản trị để không bị mất trong "save/".)

PLAYERS AT ONCE
  The Community plan lets up to 10 players be in the game at once, Season 6.3, Season 9,
  the Arena and Classic 0.97d together (an account playing in two of them counts once);
  see "Server plan" in the admin panel. A plan file from the owner (license.hnmo) works too:
  put it next to "Start HNMO" and restart. The server's log says what it allows
  ("HNMO license: ...") and this computer's id, which the owner needs for a plan tied to
  this computer.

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
    NAT, and open/forward only the public TCP ports below (never open
    loopback-only admin, bridge, or database ports):
      - Web: 8080, or 443 (with 80 -> 443) behind a reverse proxy or tunnel
      - Desktop S6.3 (base): 44406, 45901-45906, 45980
      - Desktop S9 (+100, if enabled): 44506, 46001-46006, 46080
      - Desktop Arena (+200, if enabled): 44606, 46101-46106, 46180
      - Desktop Classic 0.97d (+300, if enabled): 44706, 46201-46206, 46280
      - Optional: Only if you use an external Classic Windows client (1.04.03 / 0.97d): TCP 44405 (+100 S9 44505 / +200 Arena 44605 / +300 Classic 44705).
    (Tiếng Việt — Server VPS / IP công khai: Bạn bè truy cập thẳng địa chỉ
    web công khai và không cần Tailscale. Chỉ mở các cổng TCP công khai gồm
    Web: 8080 hoặc 443 kèm 80->443 sau reverse proxy/tunnel; Desktop S6.3:
    44406, 45901-45906, 45980; S9 +100: 44506, 46001-46006, 46080; Arena +200:
    44606, 46101-46106, 46180; Classic 0.97d +300: 44706, 46201-46206, 46280
    cho mỗi cụm đang bật; không bao giờ mở các cổng nội bộ chỉ chạy loopback.
    Chỉ mở nếu dùng client Classic Windows bên ngoài (1.04.03 / 0.97d): TCP 44405 (+100 S9 44505 / +200 Arena 44605 / +300 Classic 44705).)

LICENSES
  HNMO: licenses/LICENSE.txt. Parts made by others: licenses/THIRD-PARTY-NOTICES.txt.
