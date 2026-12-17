# PR #508 — Audit và sửa readiness cho web bridge trên hai Realm, QA và VPS

Mốc owner báo cáo: 03/12/2026 19:49 Việt Nam / 23:49 Sydney.
Mốc kiểm tra CI và source: 03/12/2026 20:18 Việt Nam / 04/12/2026 00:18 Sydney.
HNMO repo, PR #508 draft, head `86d4350c7d6e5ec05b6efd970db011f795a1baef`.
Commit bridge `5f5b7a5c2a300ebde705d98be94d71c75a379ba5` thay thế bản vá `abed99163125efe647d85eca9e98e4e4476a8710`.

Hãy kiểm tra lại trên SHA trên, triển khai bản sửa và chạy regression trong checkout hoặc QA cô lập. Giữ bridge listener TCP bind IPv4 loopback `127.0.0.1`. Không mở, publish hoặc forward cổng bridge nội bộ ra Internet. Không tự push, merge, deploy, sửa cấu hình hay dừng/restart server live.

## Bảng cổng đối chiếu

Cột package và CI là cấu hình mặc định đọc từ source tại SHA trên. Cột QA là phương án kiểm thử cùng máy, chưa được kiểm tra cổng trống. Chưa có snapshot bind hoặc cấu hình DB của máy live. Khi xác minh actual trên máy owner/VPS, xuất bảng từ cấu hình hiệu lực và socket đang bind theo PID/Realm, ghi rõ endpoint nào thiếu hoặc bị tiến trình khác chiếm. Che thông tin xác thực.

Mỗi cặp là `cổng chính → cổng bridge` với `HNMO_BRIDGE_PORT_OFFSET=10000`. Mỗi cổng trong một dải GameServer có một bridge listener tương ứng.

| Thành phần | Package cùng máy / VPS package | CI `web-e2e.yml` | QA cùng máy đề xuất |
|---|---|---|---|
| HTTP/WebSocket `/relay`, dùng chung cho các Realm của stack | 8080, package mặc định `0.0.0.0` | 8081 loopback | 18081 loopback |
| Admin S6.3 / S9 / Arena | 8095 / 8096 / 8097, loopback | 8095 loopback | 18095 / 18096 / 18097, loopback |
| PostgreSQL bundled | 55432 loopback, dùng chung tiến trình DB trong package | Demo in-memory | Demo in-memory. Với QA persistent, dùng DB riêng, ví dụ 15432 loopback |
| S6.3 ConnectServer classic / web | 44405 → 54405 / 44406 → 54406 | Cùng dải mặc định | 46405 → 56405 / 46406 → 56406 |
| S6.3 GameServer | 45901–45906 → 55901–55906 với ba GameServer, hai endpoint mỗi server | 45901–45906 → 55901–55906 theo seed demo | 47901–47906 → 57901–57906 |
| S6.3 ChatServer | 45980 → 55980 | 45980 → 55980 theo seed demo | 47980 → 57980 |
| S9 ConnectServer classic / web | 44505 → 54505 / 44506 → 54506 | Workflow hiện khởi động một demo S6.3 | 46505 → 56505 / 46506 → 56506 |
| S9 GameServer / ChatServer | 46001–46006 → 56001–56006 / 46080 → 56080 | Không khởi động | 48001–48006 → 58001–58006 / 48080 → 58080 |
| Arena ConnectServer classic / web, nếu bật | 44605 → 54605 / 44606 → 54606 | Không khởi động | 46605 → 56605 / 46606 → 56606 |
| Arena GameServer / ChatServer, nếu bật | 46101–46106 → 56101–56106 / 46180 → 56180 | Không khởi động | 48101–48106 → 58101–58106 / 48180 → 58180 |
| Endpoint test actor, nếu bật | Mặc định tắt | Chỉ có nếu cấp `HNMO_ACTOR_PORT` | Cấp cổng riêng và bind loopback nếu test cần |

Nguồn bảng: `server/src/Persistence/Initialization/DataInitializationBase.cs:283–346`, `.../VersionSeasonSix/DataInitialization.cs:53–71`, `server/src/Startup/Program.cs:978–1040,1115–1147,1343–1355`, `server/src/Interfaces/HnmoSeasonInstance.cs:31–34`, `client/web/bridge/GameLauncher.cs:75–100,715`, `client/web/tools/package-hnmo.sh:205,219–233` và `.github/workflows/web-e2e.yml:30–67`.

Số GameServer của package phụ thuộc dữ liệu cài đặt, xem `server/src/Web/AdminPanel/Components/Install.razor.cs:91`. Seed demo tạo ba GameServer. Cấu hình seed suy ra chín cổng bridge nếu cả hai ConnectServer, sáu endpoint GameServer và ChatServer đều bind. Report local ghi tám listener. Đối chiếu chính xác bằng log bind và socket inventory của lần chạy có thể tái hiện. Ghi cổng thiếu, bị tắt hoặc chưa có bằng chứng.

## Phát hiện đã đối chiếu

1. **Có đường báo ready dù web game không kết nối được.** `DefaultTcpGameServerListener.cs:107–140,241–261`, `ConnectServer/ClientListener.cs:66–112` và `ChatServer/ChatServerListener.cs:51–83` start listener chính trước rồi ghi lỗi nếu bind bridge thất bại. `client/web/bridge/Program.cs:717–735` chọn cổng bridge khi gửi địa chỉ browser qua loopback. Nếu dial thất bại, WebSocket đóng `EndpointUnavailable`. Launcher `GameLauncher.cs:547–592` chỉ chờ TCP trên ConnectServer chính và Admin, sau đó có thể báo `Ready`. `/health` luôn trả `ok` (`Program.cs:357`). `/api/control/status` gán `webGame=true` và probe các cổng chính (`ControlEndpoints.cs:85–129`). CI startup chỉ probe `44406` và HTTP (`web-e2e.yml:56–63`). Smoke package Unix/Windows cũng thiếu handshake game qua `/relay`.
2. **Có thể quảng bá S9 trước khi thực sự chơi được.** `GameLauncher.cs:147–182,888–987` dùng process còn sống để báo `running` và tính `started`. `ControlEndpoints.cs:208–221` trả `ok=true` sau sync. `/data/seasons.json` (`Program.cs:584–606`) lấy `connect.s9`/`connect.arena` theo cờ enabled và cổng suy ra. `s9` ở root biểu thị có asset pack. `client/web/src/net/realmDiscovery.ts:89–148` diễn giải cổng hợp lệ là tuyến có thể dùng. Giữ ý nghĩa asset flag và bổ sung trạng thái kết nối theo Realm.
3. **Cổng launcher dự kiến, cổng bind và cổng quảng bá có thể lệch.** `HNMO_PORT_OFFSET` chỉ dịch các endpoint Connect/Game/Chat của demo in-memory. Realm persistent dịch cổng trong DB theo nhánh kiểm tra ConnectServer mặc định `44406`, còn launcher tính `ConnectServerPort +100/+200`. Kiểm tra cả DB đã nâng cấp, cổng admin sửa tay và host dùng ConnectServer custom. GameServer đăng ký `AlternativePublishedPort` nếu có nhưng mở bridge theo `ListenerPort` (`DefaultTcpGameServerListener.cs:94–140,241–254`). Web client dùng host/port thực tế trả về trong `ConnectionInfo` (`client/web/src/net/session.ts:124–141,207–230`). Bridge cần ánh xạ từ endpoint quảng bá đến endpoint bind của đúng Realm.
4. **Cấu hình offset và địa chỉ cần fail rõ ràng.** `ProxyHeader.cs:30–40,81–90,208–210` đọc offset theo tiến trình, mặc định `10000`, `0` tắt. Chuỗi sai rơi về mặc định, offset âm làm hàm trả null, phép cộng `int` hiện thiếu kiểm tra overflow trước khi cộng. `Program.cs:704–724` chọn địa chỉ DNS đầu tiên được phép, giữ nguyên address family khi dial. `localhost` có thể resolve `::1` trong khi `Listener.cs:68` bind bridge IPv4 loopback. Offset lệch giữa relay và server có thể dẫn đến dial sai, mất browser IP hoặc mất kết nối. Với `/relay`, kiểm tra route hiệu lực sau khi ánh xạ theo allowlist endpoint game đã đăng ký. Hiện `RelayPorts.cs:16–21` kiểm tra cổng từ query trước khi cộng offset.
5. **Crash Watch không xử lý riêng lỗi bind khi child còn sống.** Các catch ở listener chỉ log lỗi. `GameLauncher.cs:1141–1211` xử lý exit/restart của secondary. `StopSecondary()` (`992–1042`) yêu cầu graceful shutdown rồi có thể kill, chờ tối đa 5 giây ở từng bước và xóa process handle sau đó. Kiểm tra orphan/rebind, restart khi child cũ chưa thoát, và race enable/disable khi còn health result hoặc retry từ lần chạy trước.

## Hướng sửa

- Tạo snapshot endpoint hiệu lực theo Realm và lần khởi động. Mỗi dòng có role, server ID/client variant, bind address, cổng chính, host/cổng quảng bá, bridge bind/cổng, trạng thái bind và lý do lỗi. Nguồn là cấu hình runtime đã resolve từ launcher/server/DB và endpoint đã đăng ký. Dùng một phép tính bridge port chung, cộng an toàn và xác nhận offset relay trùng child khi web yêu cầu giữ browser IP. Phân biệt `0` có chủ đích với cấu hình sai. Chuẩn hóa đường dial loopback sang `127.0.0.1` cho topology IPv4 này. Giữ diagnostics chi tiết ở local/admin.
- Chạy preflight trước launch/restart/soft enable và khi áp dụng đổi network config. So toàn bộ năm nhóm HTTP/Admin/DB/game/bridge và endpoint tùy chọn trên cùng network namespace, theo địa chỉ bind thực tế. Bắt primary–primary, primary–bridge, bridge–bridge, wildcard đụng loopback, overflow/range, cổng do process lạ giữ, và advertised route lệch. Kiểm tra bind thực tế sau preflight vì cổng có thể bị chiếm giữa hai bước. Extend `HostSettingsValidator.cs:26–61` và `/api/control/ports` từ danh sách cổng hiệu lực. Với QA demo, set `HNMO_PORT_OFFSET=2000` ở server và set ConnectServer web base `46406` trong cấu hình relay/portal/fixture, cùng URL admin/web riêng và `HNMO_BRIDGE_PORT_OFFSET=10000` ở cả hai tiến trình. Dùng data, settings, temp, logs, tài khoản riêng. Bind Admin và HTTP QA loopback. Với listener chính hiện bind `Any`, chạy QA trong network namespace hoặc VM riêng nếu cần cô lập khỏi mạng host.
- Giữ `/health` cho liveness. Thêm hoặc sửa readiness theo Realm để launcher, control panel, discovery, CI và package smoke cùng dựa vào kết quả. Kiểm tra đúng tiến trình/Realm và handshake thực qua `/relay`: lấy danh sách server → lấy `ConnectionInfo` → bắt tay GameServer đúng mode mã hóa. Kiểm tất cả endpoint mà web quảng bá. Xác nhận ChatServer qua luồng giao thức phù hợp nếu deployment coi chat là bắt buộc. Trong QA/smoke, dùng tài khoản fixture để login, lấy character và vào map; health định kỳ chỉ dùng probe giao thức có deadline và không cần thông tin đăng nhập. Trạng thái web mất bridge phải chuyển degraded/unready, còn `desktopReady` phản ánh đường desktop. Khi S9 đang start, bị lỗi hoặc đang drain, discovery không cấp cổng chơi cho S9. Nếu vẫn cần trả `ok` cho thao tác ghi cấu hình, payload phải có trạng thái vận hành và nguyên nhân riêng.
- Với lỗi bind riêng bridge, chọn cơ chế rebind có deadline/backoff theo listener hoặc khởi động lại riêng Realm có kiểm soát. Chứng minh recovery sau khi nhả cổng, không nhân đôi accept worker hay mất browser IP do fallback ngầm. Disable S9 phải hủy attempt/retry, rút route sớm, xác nhận process cũ và cả cổng chính lẫn bridge đã nhả rồi mới cho enable lại. Giữ S6.3 hoạt động trong suốt chu kỳ. Nếu S9 chưa thoát, giữ ownership và báo lỗi thay vì coi đã stop.
- Trên VPS, đặt relay cùng host và cùng network namespace với game server, hoặc chạy relay riêng trong namespace/host của từng Realm và định tuyến WSS tại reverse proxy. Hai container bridge network khác nhau có loopback riêng. Công khai HTTPS/WSS qua reverse proxy, giữ Admin/PostgreSQL/bridge nội bộ; chỉ cho phép cổng chính cần cho desktop nếu triển khai desktop. Kiểm tra WebSocket upgrade, route trả về từ ConnectServer và browser IP qua proxy tin cậy (`Program.cs:267–286`, `HNMO_KNOWN_PROXIES`). Không cấu hình Internet NAT/port-forward đến bridge listener.

## Regression và điều kiện GO

- Dựng đồng thời S6.3 và S9 cùng máy, thêm Arena nếu được hỗ trợ trong profile, sau đó chạy QA độc lập song song. Xuất bảng `config → advertised → bind → PID → handshake` cho từng endpoint. Chứng minh mỗi WebSocket tới đúng Realm và client desktop vẫn vào được đúng Realm. Chạy một profile cổng mặc định và một profile custom/persistent đã có dữ liệu.
- Dùng fixture giữ lần lượt cổng bridge ConnectServer, một GameServer được quảng bá và ChatServer. Xác nhận đúng cổng bị lỗi, readiness theo Realm chuyển đúng trạng thái, HTTP liveness vẫn OK, desktop vẫn vào được khi chỉ bridge lỗi. Nhả cổng, xác nhận recovery theo thời hạn đã định và WebSocket login/enter-world thành công sau recovery.
- Kiểm tra offset lệch cả hai chiều, `0` có chủ đích, âm/không phải số/vượt dải/overflow, va chạm giữa Realm, cổng bridge thuộc tiến trình lạ, `localhost` ưu tiên IPv6 và `AlternativePublishedPort` khác cổng bind. Test public relay chỉ chấp nhận endpoint game được cấu hình cho đúng Realm.
- Lặp soft enable/disable S9 khi cold start, khi cổng bị chiếm và khi đang retry. Test restart riêng listener/Realm, restart cả stack và crash rồi khởi động lại trong QA. Xác nhận không có quảng bá ready sớm, cổng cũ đã nhả, mỗi cổng chỉ có một chủ, S6.3 không rớt phiên và probe lần chạy cũ không ghi đè lần mới.
- Chạy lại Network/ConnectServer/ChatServer/Server tests, Web game E2E, và package smoke Windows/Linux/macOS theo runner sẵn có. Bổ sung gate protocol vào startup CI và package smoke để lần sau fail ngay nếu web không vào được. Giữ regression `BridgeIpPolicyTest` cho throttle, ban, login history và giới hạn kết nối theo browser IP. Kiểm chứng bridge không truy cập được từ interface ngoài loopback trên QA/VPS test.
- Chỉ đề xuất GO khi có bằng chứng đáp ứng các mục trên tại SHA bàn giao. Gửi diff và danh sách file, lệnh chạy, SHA, UTC timestamp, bảng cổng, log lỗi/recovery, run/job ID và trạng thái PASS/FAIL/BLOCKED của từng profile. Nếu thiếu môi trường hay cổng hiệu lực của host, ghi đúng phần chưa xác minh.

## Snapshot bằng chứng

Owner report ghi 181 network tests, 4239 server tests PASS local và tám bridge listeners. Kết quả CI đọc lúc 20:18 Việt Nam trên đúng head: Web client `47107911210`, Client pipe self-check `47107910982`, Server tests `47107911122` và HNMO package `47107911103` đều SUCCESS. Web game tests `47107911077` còn chạy, shard e2e (3) đã FAIL, job `144258522197`. Chưa quy lỗi shard này cho bridge. Giữ NO-GO cho nghiệm thu bridge deployment đến khi có test dual-Realm, readiness âm tính và recovery.

- PR: #508
- Commit bridge: `5f5b7a5c2a300ebde705d98be94d71c75a379ba5`
- Báo cáo local: #506 (comment 7378688057)
- CI E2E: run `47107911077`