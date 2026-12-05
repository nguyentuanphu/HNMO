Main Claude — chuyển bản vá lifecycle speech balloon từ HNMO #508 sang #509 và kiểm chứng thời gian hết hạn trên S6.3/S9.

Mốc audit: 03/12/2026 21:58 Việt Nam · 04/12/2026 01:58 Sydney.
Nguồn #508: 86d4350c7d6e5ec05b6efd970db011f795a1baef.
Đích #509 tại mốc audit: d731cf663df2779d81e496c44ed834e80d697f44.

Làm trên worktree local riêng từ head #509, giữ nguyên i129/i135 và các chỉnh sửa desktop. Nếu #509 đã tiến thêm, ghi cả SHA tại mốc audit và SHA thực tế dùng làm base rồi kiểm tra hunk nào đã có. Bàn giao diff hoặc commit local cùng kết quả test. Không push, merge, cập nhật PR hay chạy lại CI từ xa. Phạm vi điều tra là lifecycle của balloon.

Bằng chứng CI

- #509, run 47077418867, e2e (7), job 144152174282. `object-message.spec.ts:93` fail cả lần đầu và retry tại dòng 105, `Expected: > 0; Received: 0`. Log tổng hợp lúc 09:48:26 UTC ngày 03/12. Source dòng 102–105 dispatch packet, đợi DOM có label, rồi mới đọc `remainingMs` qua một browser round trip khác. Shard kết thúc 1 failed, 4 flaky. Packaging, Desktop Client (C++), Web client và Editor localization đều SUCCESS trên SHA này. Log không đo được khoảng cách thực giữa các lần đọc trong browser, nên nguyên nhân cụ thể của lần fail vẫn cần trace để xác nhận.
  [Log #509](https://github.com/nguyentuanphu/HNMO/actions/runs/47077418867/job/144152174282)
  [Spec #509](https://github.com/nguyentuanphu/HNMO/blob/d731cf663df2779d81e496c44ed834e80d697f44/client/web/tests/e2e/object-message.spec.ts#L93-L109)

- #508, run 47107911077, e2e (7), job 144258521958. Shard SUCCESS, 38 passed và 2 flaky. Case expiry ở dòng 102 qua lần đầu. Case hiển thị một balloon ở dòng 54 vẫn flaky tại dòng 74, `toHaveCount(1)` nhận `0` sau các lần đọc riêng. Workflow tổng thể vẫn FAILURE. Dùng kết quả này làm bằng chứng cho case expiry trên shard, còn thời điểm biến mất cần đo trực tiếp.
  [Log #508](https://github.com/nguyentuanphu/HNMO/actions/runs/47107911077/job/144258521958)
  [Spec #508](https://github.com/nguyentuanphu/HNMO/blob/86d4350c7d6e5ec05b6efd970db011f795a1baef/client/web/tests/e2e/object-message.spec.ts#L37-L119)

Thứ tự áp dụng bản vá đã đối chiếu

1. `31270d30dc3b4bb7fe12fa3729ef8b16120c033b` là commit sửa expiry trực tiếp. Chỉ đổi `client/web/tests/e2e/object-message.spec.ts`. Helper nhận một hoặc nhiều dòng, dispatch liên tiếp trong cùng `page.evaluate()` và lấy `remainingMs` ngay sau đó. Case expiry đổi sang `lifetime > 6000` và polling `lifetime + 30_000`. Chuyển phần dispatch và snapshot đồng bộ. Thay assertion eventual expiry bằng phép đo có hạn trên và hạn dưới ở bước 3.
   [Commit 31270d30](https://github.com/nguyentuanphu/HNMO/commit/31270d30dc3b4bb7fe12fa3729ef8b16120c033b)

2. `47974ae8b3723969aeaf7a207de1792793092b9a` bổ sung cách đọc state và `.label-speech` trong cùng một lượt trong page. Chuyển hunk `two lines`, vốn dựa vào helper nhận mảng ở bước 1. Bỏ qua hunk real-click. Ba commit nằm giữa là `2a5cdcd9` (pet-zen), `6a5a7021` (auto-play-town) và `ffc185134` (trade). Không có dependency từ các commit đó cho hunk này. Cũng không cần kéo cả #508, bản vá bridge hay account safety. Đã thử `git apply` thành công trên bản sao spec đúng SHA #509 với patch 31270d30 rồi hunk `two lines` của 47974ae8.
   [Commit 47974ae8](https://github.com/nguyentuanphu/HNMO/commit/47974ae8b3723969aeaf7a207de1792793092b9a)
   [Khoảng commit](https://github.com/nguyentuanphu/HNMO/compare/31270d30dc3b4bb7fe12fa3729ef8b16120c033b...47974ae8b3723969aeaf7a207de1792793092b9a)
   [Handover #506](https://github.com/nguyentuanphu/HNMO/issues/506#issuecomment-7378688057)

3. Bổ sung regression đo thời gian trong browser. Dùng cùng cơ chế quan sát DOM cho case một balloon vì case đó vẫn flaky trên #508. Giữ kiểm tra đúng speaker, đúng nội dung, một label và chat không đổi. Mặc định diff chỉ nằm trong spec. Nếu phép đo chứng minh lỗi runtime thì tách riêng bản sửa web tối thiểu và kèm trace trước/sau. Kiểm tra `git diff --check "$base"` và `git diff --name-status "$base"` trước khi bàn giao, kể cả thay đổi đã commit local.

Đồng hồ thực tế và yêu cầu regression

- `src/game/online.ts:163–166` nhận `ObjectMessage`, tìm speaker và gọi callback. `src/main.ts:2327–2328, 827–830` nối callback vào `show(..., performance.now())`. `src/game/speechBalloons.ts` giống hệt trên hai SHA, blob `40f88e53e3a571550dd320d9c3947eda71be2439`. `show()` trim message, từ chối speaker rỗng hoặc text rỗng và đặt deadline bằng `now + (160 + 2 * text.length) * 40 ms`. Dòng mới hợp lệ gia hạn từ lúc nhận dòng mới và giữ tối đa hai dòng.
- `src/main.ts:425–428` đọc debug bằng `list(performance.now())`. Tại deadline, debug ngừng trả balloon ngay khi được đọc, kể cả khi frame chưa dọn DOM. `updateLabels()` ở dòng 831–880 prune trước rồi tạo/cập nhật/xóa `.label-speech` trong frame, với điều kiện speaker còn trong viewport đối tượng, trong phạm vi 18 ô và qua kiểm tra projection. Lệnh gọi ở dòng 1043, sau cập nhật camera. Frame có FPS gate. DOM có thể xuất hiện sau lúc tạo state và biến mất sau lúc debug hết hạn. Speaker rời phạm vi hoặc map đổi cũng có thể xóa label sớm, nên giữ fixture đứng yên và tách các trường hợp đó khỏi phép đo expiry.
- `lifetime > 6000` chỉ là cận dưới của snapshot lúc tạo. Với text TTL khoảng 7 giây, một regression khiến state sống 15 giây vẫn có thể qua polling `lifetime + 30_000`. DOM chỉ bị kiểm tra sau khi state đã biến mất. Vì vậy, dùng timeout Playwright để chờ kết quả trả về, và dùng timestamp trong browser để phán định cả hai deadline.
  [Clock và TTL](https://github.com/nguyentuanphu/HNMO/blob/d731cf663df2779d81e496c44ed834e80d697f44/client/web/src/game/speechBalloons.ts)
  [Packet handler](https://github.com/nguyentuanphu/HNMO/blob/d731cf663df2779d81e496c44ed834e80d697f44/client/web/src/game/online.ts#L155-L170)
  [DOM và cleanup](https://github.com/nguyentuanphu/HNMO/blob/d731cf663df2779d81e496c44ed834e80d697f44/client/web/src/main.ts#L826-L880)

- Trong một `page.evaluate()` cho mỗi lượt đo, import encoder và dựng packet trước. Đăng ký observer trước dispatch, lấy `t0 = performance.now()` ngay trước dispatch đồng bộ, rồi chụp snapshot state tức thì. Dùng payload ASCII duy nhất và speaker cố định trong camera, đủ gần, không có traffic speech khác. Tính TTL kỳ vọng độc lập từ payload đã trim, không lấy `remainingMs` hoặc import helper TTL của ứng dụng làm giá trị kỳ vọng.
- Theo dõi trong page bằng `requestAnimationFrame` và `MutationObserver`, ghi thời điểm state tạo, label đầu tiên có đúng text và có layout/visibility, mẫu cuối còn state/DOM và mẫu đầu mất từng phần. Phân biệt DOM đã hiện với thời điểm paint nếu chỉ có bằng chứng DOM. Kiểm tra state và label còn tồn tại gần sát trước deadline, rồi cả hai biến mất đúng cửa sổ và không xuất hiện lại. Ghi timestamps, số label, `visibilityState`, frame/sample gaps và trạng thái map/speaker. Dọn observer, callback và timer cả khi fail.
- Đề xuất window ban đầu cho QA foreground: label xuất hiện trong 750 ms, state/DOM còn ở sát mốc `TTL − 250 ms`, và cả hai mất chậm nhất ở `TTL + 250 ms`. Xác nhận các biên bằng mẫu quan sát kẹp quanh chuyển trạng thái. Chốt dung sai theo nhịp frame thực tế của fixture trước khi chạy acceptance. Khoảng trống quan sát quá lớn quanh một biên thì báo INCONCLUSIVE và giữ trace. Không nới deadline theo timeout RPC hay theo TTL runtime trả về.
- Negative controls trên patch tạm, dùng cùng assertion với bản bình thường. (A) Ép state hết hạn sớm sau khi label đã hiện, giữ snapshot TTL ban đầu đúng, rồi chứng minh assertion cận dưới fail. (B) Kéo dài deadline của state khoảng 2 giây hoặc giữ nó vô hạn sau snapshot, chứng minh assertion cận trên fail dù 2 giây vẫn nằm trong polling cũ. (C) Giữ riêng DOM label sau khi debug state đã hết hạn, chứng minh lỗi DOM được bắt độc lập. Chạy control trên lifecycle thực với fixture và đồng hồ như bản bình thường, lưu thông báo fail đúng biên, hoàn nguyên mọi mutation trước khi chạy lại baseline. Một timeout chung hoặc lỗi vào world không đạt yêu cầu chứng minh control.

Lệnh kiểm thử

Từ root worktree, khi đã có hai SHA trong local objects:

    base=$(git rev-parse HEAD)
    spec=client/web/tests/e2e/object-message.spec.ts
    git log --oneline --ancestry-path 31270d30dc3b4bb7fe12fa3729ef8b16120c033b^..47974ae8b3723969aeaf7a207de1792793092b9a -- "$spec"
    git show --format= 31270d30dc3b4bb7fe12fa3729ef8b16120c033b -- "$spec" > /tmp/hnmo-balloon-31270d30.patch
    git apply --check /tmp/hnmo-balloon-31270d30.patch
    git apply /tmp/hnmo-balloon-31270d30.patch
    git show 47974ae8b3723969aeaf7a207de1792793092b9a -- "$spec"
    git diff --check "$base"
    git diff --name-status "$base"

Áp dụng hunk `two lines` thủ công hoặc bằng patch riêng. Nếu base mới đã có một phần fix, áp dụng phần còn thiếu sau khi đối chiếu diff. Từ `client/web`:

    npm ci
    npx playwright install chromium
    npm run typecheck
    npm run build
    node --test tests/speech-balloons.test.mjs

Dùng stack QA riêng. Với demo local, chạy hai terminal từ `client/web` theo `tests/e2e/README.md`:

    HNMO_DEVELOPER_HUB=off dotnet run --project ../../server/src/Startup -c Release -- -demo -autostart -resolveIP:loopback
    HNMO_DEVELOPER_HUB=off dotnet run --project bridge -c Release

Demo mặc định cần được kiểm tra xem thực sự phục vụ season nào. Dùng URL và cấu hình QA của từng realm, tránh cổng live. Đặt `QA_S6_URL` và `QA_S9_URL` đến stack thực tế rồi chạy tuần tự:

    BASE_URL="$QA_S6_URL" HNMO_SEASON_COLUMN=s6 npx playwright test tests/e2e/object-message.spec.ts --grep 'ObjectMessage shows|two lines|balloon expires|leaving the map' --workers=1 --retries=0 --repeat-each=5 --trace=on --reporter=line
    BASE_URL="$QA_S9_URL" HNMO_SEASON_COLUMN=s9 npx playwright test tests/e2e/object-message.spec.ts --grep 'ObjectMessage shows|two lines|balloon expires|leaving the map' --workers=1 --retries=0 --repeat-each=5 --trace=on --reporter=line

Giữ `balloon expires` trong tên case regression để lệnh trên chạy đúng. Trước khi tính kết quả, xác nhận season thực đã vào bằng server/realm metadata hoặc log kết nối của stack. Helper `enterWorld()` chỉ click season column nếu selector hiện hữu, nên riêng biến `HNMO_SEASON_COLUMN` chưa chứng minh realm khi màn chọn server bị bỏ qua. Nếu thiếu realm, asset hoặc tài khoản QA, ghi BLOCKED cho realm đó. Ở lượt audit chuẩn bị prompt, ba unit test hiện có đã pass khi chạy trên source TTL đúng SHA bằng Node, với đường import đổi tạm từ JS build sang TS source. Browser runtime và negative controls vẫn cần chạy trên stack QA.

Tiêu chí bàn giao

- Báo riêng PASS / FAIL / BLOCKED / INCONCLUSIVE cho S6.3 và S9, gắn SHA code, realm đã xác minh, lệnh và số lượt. PASS cho từng realm khi đủ 5 lượt zero retry, label hiện đúng một lần, hai dòng stack đúng, chat không đổi, state và DOM qua cả hai biên expiry, và đổi map dọn balloon cũ.
- Đính kèm bảng `realm | SHA | TTL dự kiến | first DOM visible | last present / first absent của state | last present / first absent của DOM | max sampling gap | kết quả`, cùng đường dẫn trace/log local. Báo riêng ba negative controls và assertion đã bắt từng lỗi.
- Ghi danh sách file đổi và các hunk đã chuyển. Xác nhận diff local giữ nguyên desktop i129/i135. Chỉ kết luận về speech balloon trên bằng chứng đã chạy cho từng realm.