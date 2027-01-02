# HNMO 1.1.0 — Release Notes & Upgrade Checklist (Draft)

> **Staging Draft:** Do not publish or bump `VERSION` / `docs/release/latest-notes.json` until Wave 5 sign-off.

---

## English (EN)

### What's New in 1.1.0
- **AdminPanel Guides & Contextual Help (`/admin-guide`, `/config-helper`, `/help-hub`):**
  - Unified EN/VI documentation, searchable Config Helper, and updated Admin FAQs covering folder separation, offline/online setup, and cookie-blocked local admin fallback.
- **Streamline Setup Wizard & Difficulty Preset InfoTips (`/setup`, `/finish-setup`):**
  - Inline EN/VI quick-help cards on Setup Wizard steps (`SO-AL-01..02`) and `(i)` InfoTips explaining `Easy`, `Medium`, and `Hard` difficulty presets before applying.
- **30-Clip Video Guides Library (`/video-guides` & Contextual Drawer):**
  - Organized into 6 categories (30 guides `g01..g30`) with diacritic-insensitive Vietnamese search, click-to-load `youtube-nocookie.com` / `download.hnmo.au` allowlisted playback, 24h ETag manifest caching, and complete offline EN/VI step-by-step fallback cards.
- **Fail-Closed Host Referral Card:**
  - Host referral invite card fails closed when disabled or unconfigured.

### Upgrade Checklist (1.1.0)
1. **Back up before upgrading:** Export a `.hnmo` backup and verify your pre-update DB snapshot in `/updates` or `/db-log-retention`.
2. **Keep folders separate:** Ensure `HNMO Server` and `HNMO-Client` remain in separate writable local folders (never UNC network paths).
3. **Verify AdminPanel routes & language toggle:** Switch EN/VI in the top bar and confirm `/admin-guide`, `/config-helper`, and `/video-guides` load offline fallback cards cleanly.
4. **Multi-Season smoke check:** Confirm Season 6.3, Season 9, Arena, and Classic 0.97d start cleanly and Auto Play on Classic 0.97d is decided on `/autoplay` alone.
5. **Re-check external keys after PC migration:** If moving to a new machine, re-enter DPAPI-encrypted SMTP, Stripe, or Discord credentials.

---

## Tiếng Việt (VI)

### Điểm mới trong bản 1.1.0
- **Trung tâm Hướng dẫn & Trợ lý Cấu hình AdminPanel (`/admin-guide`, `/config-helper`, `/help-hub`):**
  - Bộ tài liệu EN/VI thống nhất, công cụ tra cứu cấu hình nhanh và 4 mục FAQ mới (tách thư mục Server/Client, chạy offline/online, đăng nhập admin cục bộ khi trình duyệt chặn cookie).
- **Hướng dẫn nhanh trong Trình thiết lập & Preset độ khó (`/setup`, `/finish-setup`):**
  - Thêm thẻ hướng dẫn từng bước ngay trong Setup Wizard và nút `(i)` giải thích chi tiết các preset `Easy`, `Medium`, `Hard` trước khi áp dụng.
- **Thư viện 30 Video Hướng dẫn (`/video-guides` & Nút xem nhanh theo trang):**
  - Chia thành 6 nhóm (30 bài `g01..g30`), hỗ trợ tìm kiếm tiếng Việt không dấu, phát video chỉ khi bấm từ nguồn an toàn (`download.hnmo.au` / `youtube-nocookie.com`), cache manifest 24 giờ qua ETag và luôn có thẻ hướng dẫn chữ EN/VI đầy đủ khi ngoại tuyến.
- **Thẻ Mời Host (Fail-Closed):**
  - Tự động ẩn an toàn khi chưa cấu hình hoặc tắt tính năng.

### Danh sách kiểm tra khi nâng cấp (1.1.0)
1. **Sao lưu trước khi nâng cấp:** Xuất bản sao lưu `.hnmo` và kiểm tra bản chụp DB tự động tại `/updates` hoặc `/db-log-retention`.
2. **Giữ tách biệt thư mục:** Đảm bảo `HNMO Server` và `HNMO-Client` nằm ở hai thư mục cục bộ có quyền ghi riêng (không dùng đường dẫn mạng UNC).
3. **Kiểm tra AdminPanel & chuyển ngôn ngữ:** Thử chuyển EN/VI ở thanh trên cùng và mở `/admin-guide`, `/config-helper`, `/video-guides` để xác nhận thẻ hướng dẫn ngoại tuyến hiển thị đúng.
4. **Kiểm tra nhanh 4 phiên bản:** Xác nhận Season 6.3, Season 9, Arena và Classic 0.97d khởi chạy ổn định; Tự động chơi trên Classic 0.97d chỉ được điều khiển tại `/autoplay`.
5. **Nhập lại khóa nếu chuyển máy mới:** Nếu khôi phục sang PC khác, nhập lại khóa SMTP, Stripe hoặc Discord (được mã hóa DPAPI theo máy).
