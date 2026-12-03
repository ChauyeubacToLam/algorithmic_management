# VTQT Activity – Tài liệu thiết kế kỹ thuật

| | |
|---|---|
| Phiên bản | 0.1 (nháp) |
| Ngày | 02/12/2026 |
| Phạm vi | Phòng Vật tư Quốc tế (VTQT), 6–7 nhân viên Sourcing – Purchasing |
| Quan hệ với dự án khác | Dự án độc lập, **không** dùng chung mã nguồn hay cơ sở dữ liệu với VTQT Hub |
| Đề án liên quan | Đề án 01/ĐA-VTQT "Quản trị năng suất, chất lượng và hiệu suất công việc khâu Sourcing – Purchasing" |

---

## 1. Mục tiêu

### 1.1. Câu hỏi hệ thống phải trả lời

| # | Câu hỏi | Dùng để |
|---|---|---|
| Q1 | Mỗi người trong một ngày thực sự làm những việc gì, mỗi việc tốn bao nhiêu thời gian? | Hiểu công việc thật, thay cho cảm nhận |
| Q2 | Mỗi loại PO (Non-MP, MP nội địa, nhập khẩu, NCC mới) tốn bao nhiêu giờ thao tác ở từng bước trong 13 bước? | Đặt định mức, hiệu chỉnh hệ số độ phức tạp của đề án |
| Q3 | Phòng thêm hoặc bớt một người thì xử lý được thêm hoặc bớt bao nhiêu PO? | Hoạch định nhân sự |
| Q4 | Ai làm tốt bước nào, ai còn yếu bước nào? | Đào tạo, phân việc, phát huy thế mạnh |
| Q5 | Thời gian bị mất vào đâu: làm lại, nhập trùng, copy tay, đi đòi? | Chọn việc để tự động hóa hoặc sửa quy trình |
| Q6 | Ai đang làm việc không tên (giúp đồng nghiệp, kèm người mới, việc chung)? | Ghi nhận đúng, không để người giúp bị thiệt |

Mỗi tính năng trong tài liệu này phải phục vụ ít nhất một câu hỏi ở bảng trên. Tính năng nào không phục vụ câu nào thì không làm.

### 1.2. Nguyên tắc thiết kế

1. **Thu theo danh sách cho phép.** Chỉ ghi chi tiết với ứng dụng và trang web công việc. Mọi thứ khác chỉ ghi "khác" kèm thời lượng, không ghi tiêu đề, không chụp ảnh.
2. **An toàn không dựa vào giấu mã nguồn.** Kẻ xấu có toàn bộ mã nguồn vẫn không đọc được dữ liệu và không giả mạo được thiết bị.
3. **Mọi kết quả gán việc đều ghi phương pháp gán và độ tin cậy.** Không có con số nào trông chính xác mà không truy được nguồn gốc.
4. **Lỗi phải báo ra.** Bộ thu nào hỏng thì phải báo về, không âm thầm bỏ qua.
5. **Định mức tính theo trung vị của cả phòng**, không theo từng người. *Khuyến nghị, chủ dự án quyết định:* không đưa số liệu thời gian trực tiếp vào điểm quý, để tránh hiệu ứng ratchet (người lao động cố ý làm chậm khi biết đang bị đo để đặt định mức, xem Gibbons 1998).

---

## 2. Kiến trúc tổng thể

```
┌──────────────── Máy nhân viên (7 máy) ────────────────┐
│ Agent (.exe C#)                                       │
│  ├─ Bộ thu: cửa sổ, rời máy, khóa máy, UIA, COM,      │
│  │          file, chụp ảnh                            │
│  ├─ Bộ đệm mã hóa (DPAPI)                             │
│  └─ Mỗi giờ: nén → mã hóa (khóa công khai) → gửi      │
└──────────────────────────┬────────────────────────────┘
                           │ HTTPS, ký HMAC theo từng máy
                           ▼
┌─────────── Cổng nhận (Google Apps Script) ────────────┐
│ Kiểm tra chữ ký → ghi file vào Drive → ghi biên nhận  │
└──────────┬───────────────────────────────┬────────────┘
           ▼                               ▼
   Google Drive (400 GB)            Supabase (dự án mới, Free)
   /VTQT-Activity/...               biên nhận, sự kiện, kết quả gán
           │                               ▲
           ▼                               │
┌──────── Job xử lý ban đêm (máy của trưởng phòng) ─────┐
│ Tải gói → kiểm tra hash → giải mã (khóa bí mật)       │
│ → OCR (Windows OCR) → tách mã PO, NCC, form           │
│ → gán việc vào PO và bước → ghi Supabase              │
│ → xóa gói quá 90 ngày                                 │
└───────────────────────────────────────────────────────┘
           ▲ Lớp 1: xuất D365, email (Graph), OneDrive
           │
   Báo cáo: Power BI Desktop đọc view trên Supabase
```

| Thành phần | Công nghệ | Chạy ở đâu | Ai viết |
|---|---|---|---|
| Agent | C# .NET 8 (`net8.0-windows`), một file `.exe` tự chứa | Máy nhân viên, quyền người dùng thường | Tự viết |
| Cổng nhận | Google Apps Script (Web App) | Tài khoản Google của trưởng phòng | Tự viết |
| Kho ảnh | Google Drive | Tài khoản Google của trưởng phòng | – |
| Cơ sở dữ liệu | Supabase (PostgreSQL), dự án mới, gói Free | Cloud | Tự viết migration |
| Job xử lý | C# .NET 8, ứng dụng console, chạy bằng Task Scheduler | Máy của trưởng phòng | Tự viết |
| Báo cáo | Power BI Desktop (Công ty đã có license) | Máy của trưởng phòng | Tự dựng |

Trên máy nhân viên chỉ chạy một phần mềm duy nhất là agent. Không cài extension, không cài thêm thư viện hay phần mềm nào khác.

---

## 3. Agent

### 3.1. Đóng gói và chạy

- **Đóng gói:** .NET 8, publish `--self-contained -p:PublishSingleFile=true`, ra một file `VTQTActivity.exe` (~140 MB). Không cần cài .NET runtime. **Không bật** `EnableCompressionInSingleFile`: bản nén phải giải nén assembly vào RAM, đo được working set 226 MB, vượt ngân sách; bản không nén ~85 MB.
- **Cài đặt:** chép vào `%LOCALAPPDATA%\VTQTActivity\`. Tự khởi động khi đăng nhập Windows bằng khóa `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. **Không cần quyền admin.**
- **Giao diện:** một icon ở khay hệ thống, có trạng thái (đang ghi / tạm dừng / lỗi bộ thu) và cửa sổ tự khai báo (mục 3.6).
- **Ngân sách tài nguyên (mục tiêu, đo lại ở giai đoạn A):** CPU trung bình < 2%, RAM < 150 MB, bộ đệm trên ổ đĩa tối đa 2 GB. Khi đầy, xóa ảnh cũ nhất trước, giữ lại sự kiện.
- **Manifest:** khai báo `PerMonitorV2` DPI awareness để tọa độ chụp ảnh đúng trên mọi mức scale.

### 3.2. Các bộ thu

| Bộ thu | API (có sẵn trong Windows và .NET) | Ghi gì | Khi nào |
|---|---|---|---|
| Cửa sổ đang dùng | `SetWinEventHook(EVENT_SYSTEM_FOREGROUND)`, kèm quét lại mỗi 1 giây | Tên tiến trình, tiêu đề cửa sổ | Mỗi lần đổi cửa sổ hoặc đổi tiêu đề |
| Rời máy | `GetLastInputInfo` | Số giây không có thao tác chuột hoặc phím. **Không ghi nội dung phím** | Liên tục |
| Khóa máy, ngủ | `WTSRegisterSessionNotification`, `PowerModeChanged` | Khóa / mở khóa / ngủ / thức | Theo sự kiện |
| UI Automation | COM `IUIAutomation` (UIA3, khai báo interface `[ComImport]` ngay trong mã vì `dotnet build` không hỗ trợ `<COMReference>`), dùng `CacheRequest` | Edge/Chrome: URL trên thanh địa chỉ, các ô D365 (mã PO, Vendor, tên form). Outlook bản cũ và New Outlook (`olk.exe`): subject, người gửi, tên miền người nhận | Khi đổi cửa sổ hoặc đổi trang; tối đa 1 lần mỗi 2 giây |
| Outlook COM | `Outlook.Application` (chỉ khi chạy `OUTLOOK.EXE` bản cũ) | Subject, tên miền người nhận của mục đang chọn hoặc đang soạn | Khi Outlook ở trên cùng. Tự tắt nếu Outlook hiện cảnh báo bảo mật |
| Excel COM | `Excel.Application` | Tên file, tên sheet, địa chỉ ô đang chọn. **Chỉ đọc** | Khi Excel ở trên cùng và `Application.Ready = true` |
| File | `FileSystemWatcher` trên thư mục đồng bộ OneDrive hồ sơ mua hàng và thư mục Downloads | Tên file, thao tác (tạo/sửa/đổi tên), thời điểm. Không đọc nội dung | Theo sự kiện |
| Chụp ảnh | GDI `BitBlt` vùng cửa sổ đang dùng (dùng `PrintWindow` với `PW_RENDERFULLCONTENT` cho cửa sổ Chromium khi cần) | Ảnh **cửa sổ đang dùng**, thang xám, JPEG chất lượng 80 (`JpegBitmapEncoder` của WPF) | Mục 3.3 |

**Ghi chú kỹ thuật:**
- .NET 8 không có `Marshal.GetActiveObject`. Để lấy đối tượng Excel/Outlook đang chạy, dùng P/Invoke `oleaut32!GetActiveObject` kết hợp `CLSIDFromProgID`.
- Các lời gọi COM chạy trong một luồng STA riêng, giới hạn 2 giây mỗi lời gọi. Gặp `RPC_E_CALL_REJECTED` hoặc hết thời gian thì bỏ qua lượt đó, không thử lại ngay.
- Edge/Chrome chỉ bật cây trợ năng khi có client UIA truy vấn, việc này có thể làm trình duyệt tốn thêm CPU. Phải đo ở giai đoạn A.
- Không dùng `Windows.Graphics.Capture`: trên Windows 10 API này luôn vẽ viền vàng quanh cửa sổ được chụp.

### 3.3. Quy tắc chụp ảnh

Chỉ chụp khi cửa sổ đang dùng thuộc danh sách cho phép (mục 3.4) **và** gặp một trong các điều kiện sau:
1. Đổi cửa sổ, hoặc đổi trang (URL hoặc tiêu đề thay đổi). Chờ 1,5 giây cho trang tải xong rồi mới chụp.
2. Vẫn ở nguyên một cửa sổ: chụp 60 giây một lần.

**Bỏ ảnh trùng:** tính dHash 64 bit của ảnh thu nhỏ. Khoảng cách Hamming so với ảnh trước **trong cùng đoạn** (cùng cửa sổ, cùng trang/PO/sheet/thư) ≤ 4 thì không lưu, chỉ tăng bộ đếm "màn hình không đổi" (`same_shots`). Ảnh đầu của mỗi đoạn luôn được lưu, vì các form D365 khác PO có dHash gần như giống nhau.

Không chụp khi đang rời máy, đang khóa máy, hoặc cửa sổ thuộc nhóm "khác".

### 3.4. Danh sách cho phép (cấu hình `rules/allowlist.json`, có phiên bản)

| Nhóm | Điều kiện | Mức ghi |
|---|---|---|
| Ứng dụng công việc | `EXCEL.EXE`, `WINWORD.EXE`, `OUTLOOK.EXE`, `olk.exe`, `slack.exe`, `Acrobat.exe`, `AcroRd32.exe`, trình xem PDF của Edge | Đầy đủ: tiêu đề, UIA/COM, ảnh |
| Web công việc | Tên miền D365 (`*.dynamics.com`), `*.sharepoint.com`, `outlook.office.com`, cổng hải quan, trang web các NCC (lấy từ danh mục NCC) | Đầy đủ |
| Web chưa phân loại | Mọi tên miền khác | Chỉ ghi **tên miền** và thời lượng. Không tiêu đề, không ảnh |
| Khác | Mọi tiến trình khác | Chỉ ghi "khác" và thời lượng |

Danh sách NCC trong nhóm web công việc được cập nhật từ dữ liệu PO (mục 7). Ở giai đoạn thử nghiệm, danh sách đi kèm file `.exe`. Sau đó agent tải bản cấu hình có chữ ký (mục 8.3).

### 3.5. Rời máy và đang đọc

Nhân viên ngồi đọc hợp đồng thì không chạm chuột, phím, nhưng vẫn đang làm việc. Quy tắc:

| Không có thao tác | Cửa sổ trên cùng | Ghi là |
|---|---|---|
| < 3 phút | Bất kỳ | Đang làm |
| 3–10 phút | PDF, Word, Excel, email, D365 | Có thể đang đọc (`reading`) |
| 3–10 phút | Khác | Rời máy |
| > 10 phút | Bất kỳ | Rời máy |

### 3.6. Tự khai báo

Mỗi sáng khi đăng nhập, agent tự chạy một bản gán việc rút gọn trên dữ liệu hôm trước, chỉ dùng tiêu đề và UIA, không có OCR. Sau đó hiện cửa sổ hỏi về:
- các đoạn **≥ 15 phút** chưa gán được PO;
- các đoạn **rời máy ≥ 15 phút** trong giờ làm việc.

Lựa chọn trả lời: các PO đã thấy trong 14 ngày gần nhất / Giúp đồng nghiệp (chọn PO hoặc tên người) / Gọi điện hoặc Zalo với NCC / Trình ký / Xuống kho / Họp / Việc chung / Cá nhân, nghỉ / Không nhớ.

Trả lời là **không bắt buộc**. Câu trả lời đi vào gói giờ tiếp theo dưới dạng sự kiện `self_report`. Cách này giúp agent **không cần quyền đọc** gì từ server.

### 3.7. Định dạng sự kiện (JSON Lines)

Mỗi dòng là một sự kiện. Ví dụ dưới đây dùng dữ liệu giả:

```json
{"v":1,"id":"0f6c…","kind":"window","device":"PC03","t0":"2026-12-02T09:12:05+07:00","t1":"2026-12-02T09:31:40+07:00","proc":"msedge.exe","cls":"work","title":"Purchase order -- Finance and Operations","url":"https://xxx.operations.dynamics.com/?mi=PurchTable","src":["title","uia"],"fields":{"po":"PO00008914","vendor":"Britestone","form":"PurchTable"},"active_s":905,"reading_s":160,"idle_s":110,"shots":["091205_01.jpg","091305_02.jpg"]}
```

| `kind` | Ý nghĩa |
|---|---|
| `window` | Một đoạn liên tục trên một cửa sổ, cắt tại mỗi ranh giới giờ. `cls`: `work` (đầy đủ), `web` (chỉ `domain` + thời lượng), `khác` (chỉ thời lượng) |
| `idle` | Rời máy |
| `lock` / `unlock` / `sleep` / `wake` | Trạng thái phiên Windows |
| `pause` / `resume` | Nhân viên bấm Tạm dừng / Tiếp tục ở khay (thời gian giữa hai sự kiện không được ghi) |
| `file` | Sự kiện file |
| `self_report` | Câu trả lời tự khai báo |
| `collector_status` | Trạng thái từng bộ thu: `ok`, `failed` (kèm lý do), `disabled` |

Giờ luôn ghi theo ISO 8601 kèm múi giờ `+07:00`. Trên Supabase lưu bằng `timestamptz`.

### 3.8. Gói giờ và mã hóa

Hết mỗi giờ, agent tạo một gói gồm `events.jsonl`, các ảnh `.jpg` và `manifest.json`:

```json
{"bundle_id":"uuid","device":"PC03","period":["2026-12-02T09:00:00+07:00","2026-12-02T10:00:00+07:00"],
 "agent_version":"0.1.0","allowlist_version":"2026-12-01","files":[{"name":"events.jsonl","sha256":"…","bytes":48213}, …],
 "collectors":{"uia":"ok","outlook_com":"disabled:security_prompt","excel_com":"ok","capture":"ok"}}
```

Gói được nén bằng `System.IO.Compression` (định dạng zip) rồi **mã hóa lai**:

```
"VTQA1" | key_id (16 byte) | RSA-OAEP-SHA256(khóa AES 32 byte) (384 byte, RSA 3072)
       | nonce (12 byte) | AES-256-GCM(ciphertext) | tag (16 byte)
```

- Agent chỉ giữ **khóa công khai**, nhúng trong cấu hình. Lộ khóa này không gây hại.
- Mỗi gói dùng một khóa AES ngẫu nhiên mới.
- Bộ đệm trên máy (gói chưa gửi, sự kiện đang ghi) được bảo vệ thêm bằng DPAPI (`CurrentUser`).
- Gói lớn hơn 20 MB được chia thành nhiều phần.
- Agent chỉ xóa gói trên máy khi cổng nhận trả về biên nhận có `sha256` khớp.

---

## 4. Cổng nhận (Google Apps Script)

### 4.1. Triển khai

- Web App: *Execute as: Me* (tài khoản trưởng phòng), *Who has access: Anyone*. Bất kỳ ai cũng gọi được endpoint, nhưng mọi yêu cầu không có chữ ký hợp lệ đều bị từ chối.
- Apps Script không đọc được header HTTP, nên thông tin xác thực nằm trong thân yêu cầu.

### 4.2. Yêu cầu gửi gói

```json
{"device":"PC03","ts":"2026-12-02T10:00:07+07:00","bundle_id":"uuid","part":1,"parts":1,
 "sha256":"<sha256 của payload>","sig":"<HMAC-SHA256(token_máy, device|ts|bundle_id|part|sha256)>",
 "payload_b64":"…"}
```

Cổng nhận xử lý theo thứ tự:
1. `device` có trong danh sách và chưa bị thu hồi. Token của mỗi máy lưu trong Script Properties.
2. `ts` lệch không quá 10 phút so với giờ server.
3. Chữ ký `sig` đúng (`Utilities.computeHmacSha256Signature`).
4. `sha256` của payload sau khi giải base64 khớp với giá trị gửi lên.
5. `bundle_id` + `part` chưa nhận lần nào. Chặn gửi lại nhờ khóa chính trên bảng biên nhận.
6. Ghi file `/VTQT-Activity/2026-12-02/PC03/10-<bundle_id>-p1.bin`.
7. Ghi biên nhận vào Supabase bằng `UrlFetchApp`. Khóa bí mật của Supabase nằm trong Script Properties.
8. Trả về `{"ok":true,"sha256":"…"}`.

### 4.3. Đăng ký và thu hồi máy

- Khi cài agent, trưởng phòng ngồi tại máy nhân viên:
  1. Mở trang quản trị của cổng nhận (hàm `doGet`, chỉ chạy khi người mở là chủ sở hữu script), bấm "Thêm máy PC03". Trang sinh token ngẫu nhiên 256 bit, lưu vào Script Properties và hiện token một lần duy nhất.
  2. Dán token vào cửa sổ đăng ký của agent. Agent lưu token bằng DPAPI (`CurrentUser`).
  3. Token không đi qua email, chat hay bất kỳ kênh trung gian nào.
- Thu hồi: xóa token của máy trong Script Properties. Từ đó mọi gói của máy này bị từ chối.

### 4.4. Hạn mức cần kiểm tra ở giai đoạn A

| Mục | Ước tính nhu cầu | Cần xác nhận |
|---|---|---|
| Số lượt gọi | ~9 gói/người/ngày, tức ~63 lượt/ngày | Hạn mức Web App với tài khoản thường |
| Kích thước mỗi lượt | ~9–12 MB sau khi mã hóa base64 (mức trung bình) | Giới hạn kích thước `postData` |
| Thời gian chạy mỗi lượt | Vài giây | Giới hạn 6 phút mỗi lần chạy |
| UrlFetch tới Supabase | ~63 lượt/ngày | Hạn mức UrlFetch hằng ngày |

Nếu cổng nhận bị spam làm cạn hạn mức thì agent vẫn giữ gói trong bộ đệm 2 GB và gửi lại sau, không mất dữ liệu.

---

## 5. Google Drive

```
/VTQT-Activity/
  2026-12-02/
    PC03/
      09-<bundle_id>-p1.bin      gói đã mã hóa
      09-<bundle_id>.ocr.json.bin  kết quả OCR đầy đủ, mã hóa lại bằng khóa công khai
  _backup/
    segments-2026-W49.csv.bin    bản sao lưu hằng tuần kết quả gán (mã hóa)
```

- **Thời hạn lưu:** 90 ngày, áp dụng cho gói và file OCR. Job xử lý xóa vĩnh viễn bằng `files.delete` (bỏ qua thùng rác, nên không tốn dung lượng thêm 30 ngày).
- Bản sao lưu `_backup` giữ lâu dài. Bản này bù cho việc gói Supabase Free không có backup tự động.
- Tài khoản Google của trưởng phòng bắt buộc bật xác minh 2 bước, nên dùng passkey hoặc khóa bảo mật vật lý.

---

## 6. Job xử lý ban đêm

### 6.1. Chạy

- Ứng dụng console C# .NET 8 trên máy trưởng phòng. Task Scheduler chạy lúc 06:30 hằng ngày, bật tùy chọn "chạy ngay khi có thể nếu lỡ lịch".
- Truy cập Drive bằng OAuth Desktop client (dự án Google Cloud miễn phí), phạm vi `drive`. Token lưu bằng DPAPI.
- **Khóa bí mật RSA:** tạo trên máy trưởng phòng, lưu trong kho chứng chỉ Windows ở chế độ **không xuất được**. Trước khi nhập vào kho, xuất **một lần** ra file PFX có mật khẩu mạnh, chép ra 2 USB cất ở 2 nơi. **Mất khóa này là mất toàn bộ ảnh.** Đổi khóa mỗi năm; `key_id` trong gói cho biết gói dùng khóa nào.
- Xử lý theo từng gói, chạy lại không tạo dữ liệu trùng. Trạng thái của gói nằm trong bảng `bundle_receipt`.

### 6.2. Các bước

1. Lấy danh sách gói có trạng thái `received`.
2. Tải về, kiểm tra `sha256` với biên nhận. Không khớp thì đánh dấu `failed`.
3. Giải mã **trong bộ nhớ**. Không ghi bản rõ xuống ổ đĩa.
4. Đọc `events.jsonl` và ghi vào bảng `activity_event`.
5. Chạy **OCR** từng ảnh bằng `Windows.Media.Ocr` với tiếng Việt và tiếng Anh. Lưu toàn bộ chữ đọc được thành file `.ocr.json`, mã hóa rồi đẩy lên Drive. Chỉ các trường đã tách được (mã PO, NCC, form, số tiền) mới đi vào sự kiện.
6. Chạy bộ gán việc (mục 7) cho từng người, từng ngày.
7. Ghi kết quả vào `activity_segment`, đánh dấu gói là `processed`.
8. Kiểm tra khoảng trống: giờ làm việc có `unlock` mà không có gói nào, hoặc thiếu gói giữa chuỗi, thì ghi `bundle_receipt.status = 'missing'`.
9. Xóa gói và file OCR quá 90 ngày. Xóa `activity_event` quá 30 ngày.
10. Chủ nhật: xuất `activity_segment` của tuần ra CSV, mã hóa và đẩy vào `_backup`.

**Thời gian chạy ước tính:** OCR khoảng 3.500 ảnh mỗi ngày ở mức trung bình, mất khoảng 10–30 phút trên một máy văn phòng. Đo lại ở giai đoạn C.

---

## 7. Bộ gán việc

### 7.1. Dữ liệu PO tham chiếu (Lớp 1)

| Giai đoạn | Nguồn | Cách lấy |
|---|---|---|
| Thử nghiệm | Xuất Excel từ D365 hằng ngày: số PO, NCC, PIC, loại PO, NCC mới hay cũ, ngày tạo, ngày duyệt, ngày nhận hàng, trạng thái | Trưởng phòng xuất và thả vào thư mục `/VTQT-Activity/_d365/`. Job đọc và ghi vào `po_ref` |
| Chính thức | D365 OData (thực thể đầu PO, lịch sử workflow) | BP ERP tạo app registration trên Entra và cấp quyền đọc |
| Chính thức | Microsoft Graph, metadata email của 7 hộp thư (`Mail.ReadBasic.All`, giới hạn bằng Application Access Policy) | IT cấp quyền |

### 7.2. Tách khóa nhận diện từ mỗi sự kiện

Ưu tiên theo thứ tự: ô UIA > COM > tiêu đề hoặc URL > OCR > sự kiện file.

| Khóa | Cách nhận |
|---|---|
| Mã PO | Regex `PO\d{8}`, `NMP\d{5}` |
| NCC | So khớp mờ với danh sách NCC trong `po_ref`; tên miền email → NCC |
| Form D365 | Tham số `mi=` trên URL, hoặc tiêu đề form đọc bằng UIA/OCR |
| File hồ sơ | Tên file theo quy định Bước 13: `SốPO_TênVT_NCC_PIC` |

### 7.3. Khám phá loại việc từ dữ liệu (từ dưới lên)

Không dùng danh mục mã việc soạn sẵn. Mã việc được **rút ra từ dữ liệu thu được**:

1. **Tạo dấu vân tay cho mỗi lượt làm việc** (sau bước gộp ở mục 7.4): ứng dụng, form D365, loại file (tên file đã bỏ mã PO và số), tên miền email (đã quy về nhóm: NCC / forwarder / nội bộ / Kế toán / Kho…), kênh Slack, từ khóa lấy từ tiêu đề và OCR, độ dài lượt, vị trí trong vòng đời PO (trước PO / sau duyệt / sau nhập kho).
2. **Gom cụm** các lượt có dấu vân tay giống nhau (luật đơn giản trước: cùng tổ hợp ứng dụng + form + nhóm người nhận + từ khóa chính; chỉ dùng thuật toán phân cụm khi luật không đủ).
3. **Đặt tên:** mỗi tuần, trưởng phòng xem danh sách cụm mới (mỗi cụm có ví dụ, tổng thời gian, số người làm), đặt tên và cấp mã (`V001`, `V002`…). Cụm nhỏ hoặc không rõ nghĩa thì để `V000 – chưa phân loại`.
4. **Bảng mã việc** (`rules/task_codes.json`, có phiên bản) lưu: mã, tên, quy tắc nhận diện, đơn vị tính (mỗi PO / mỗi dòng hàng / mỗi lần thanh toán / không gắn PO), ngày tạo.
5. Từ đó mỗi lượt làm việc được gán **mã việc + PO (nếu có)**. Thời gian chuẩn của mã việc = trung vị thời gian các lượt cùng mã, kèm P25, P75 và số mẫu `n`.
6. Mã việc ổn định sau 3–4 tuần; sau đó chỉ thêm mã khi xuất hiện cụm mới lặp lại.

Cửa sổ tự khai báo (mục 3.6) dùng danh sách mã việc hiện có, kèm ô "việc khác, ghi rõ" để phát hiện loại việc mới.

### 7.3a. Quy tắc gợi ý ban đầu

Trong 1–2 tuần đầu chưa có bảng mã, dùng các quy tắc dưới đây để gom cụm nhanh hơn. Đây chỉ là gợi ý; tên và mã cuối cùng do bước 3 ở trên quyết định:

| Dấu hiệu | Bước |
|---|---|
| Email tới tên miền NCC, subject có `RFQ`, `quotation`, `báo giá` | 2 – Chọn NCC |
| Excel có tên file chứa `BCTKVT`, `so sanh` | 2 |
| Excel có tên file chứa `Bang tinh`; Slack kênh `Planning_pur` | 4 – Duyệt YCMH |
| D365 form `PurchTable` đang tạo hoặc sửa | 5 – Tạo PO |
| Slack kênh `b_approval` | 6 – Duyệt PO |
| File hoặc email có `DNTT`, `de nghi thanh toan` trước ngày nhận hàng | 7 – Trả trước |
| Email có `AWB`, `B/L`, `booking`; nói chuyện với forwarder | 8 – Vận chuyển |
| Email có `CI`, `PKL`, `tờ khai`; hộp thư `import@` | 9 – Nhập khẩu |
| D365 form nhập kho hoặc PNK; Slack kênh `warehouse` | 10 – Nhập kho |
| Slack kênh `qc_purchasing` | 11 – IQC |
| `DNTT` sau ngày nhận hàng | 12 – Trả sau |
| Đổi tên hoặc chép file vào thư mục hồ sơ OneDrive | 13 – Lưu hồ sơ |

### 7.4. Thuật toán gán

1. **Chuẩn hóa:** cắt các đoạn `idle`, `lock`, `sleep` khỏi thời gian làm việc.
2. **Gán trực tiếp:** đoạn nào có khóa PO thì gán PO đó.
3. **Gộp thành lượt làm việc:** các đoạn liên tiếp cùng PO, mỗi khoảng hở ≤ 10 phút, được gộp thành một lượt. Những đoạn không có khóa nằm kẹp giữa lượt (ví dụ một PDF không có mã) được gán theo PO của lượt.
4. **Đối chiếu Lớp 1:** đoạn chưa gán mà trong vòng ±2 phút có sự kiện D365, email hoặc file của một PO cụ thể thì gán PO đó.
5. **NCC → PO:** chỉ nhận ra NCC (qua tên miền email hoặc trang web NCC). NCC đó có đúng 1 PO đang mở của người này thì gán PO đó; có nhiều PO thì chọn PO có bước hiện tại khớp với hoạt động. Không chọn được thì để `unknown`.
6. **Việc chung:** một đoạn chứa từ 2 PO trở lên (file theo dõi tổng, email gửi nhiều đơn) thì chia đều thời gian cho các PO đó. Đoạn không gắn với PO nào nhưng thuộc file theo dõi chung thì gán `shared`.
7. **Giúp đồng nghiệp:** PO được gán có PIC khác người đang làm thì đánh dấu `assist`, ghi nhận thời gian cho người giúp.
8. **Tự khai báo:** áp các câu trả lời tự khai báo, đè lên kết quả có độ tin cậy thấp hơn.
9. **Còn lại:** đoạn không gán được ghi `unknown`.

| Phương pháp | Độ tin cậy mặc định |
|---|---|
| `uia`, `com` (đọc trực tiếp ô có mã PO) | 0,95 |
| `title` | 0,90 |
| `ocr` | 0,85 |
| `self_report` | 0,85 |
| `correlate` (Lớp 1) | 0,75 |
| `context` (kẹp giữa lượt) | 0,70 |
| `vendor` (NCC → PO) | 0,60 |

Các giá trị trên là mặc định ban đầu, sẽ hiệu chỉnh theo kết quả tuần đối chứng (giai đoạn B).

---

## 8. Cơ sở dữ liệu (Supabase, dự án mới)

### 8.1. Lược đồ

```sql
create table person (
  id            uuid primary key default gen_random_uuid(),
  code          text unique not null,          -- mã nhân viên
  full_name     text not null,
  windows_login text unique,
  email         text unique,
  active        boolean not null default true
);

create table device (
  id          text primary key,                -- 'PC03'
  person_id   uuid not null references person(id),
  hostname    text not null,
  enrolled_at timestamptz not null default now(),
  revoked_at  timestamptz
);

create table bundle_receipt (
  bundle_id     uuid not null,
  part          smallint not null default 1,
  device_id     text not null references device(id),
  period_start  timestamptz not null,
  period_end    timestamptz not null,
  sha256        text not null,
  bytes         bigint not null,
  drive_file_id text not null,
  received_at   timestamptz not null default now(),
  status        text not null default 'received'
                check (status in ('received','processed','failed','missing')),
  processed_at  timestamptz,
  error         text,
  primary key (bundle_id, part)
);

create table activity_event (            -- giữ 30 ngày
  id          bigint generated always as identity primary key,
  bundle_id   uuid not null,
  person_id   uuid not null references person(id),
  kind        text not null,
  started_at  timestamptz not null,
  ended_at    timestamptz not null,
  process     text,
  title       text,
  url         text,
  fields      jsonb not null default '{}',
  sources     text[] not null default '{}',
  active_s    int, reading_s int, idle_s int
);
create index on activity_event (person_id, started_at);

create table po_ref (
  po_number      text primary key,
  vendor         text,
  pic_person_id  uuid references person(id),
  po_type        text check (po_type in ('nonmp','mp_domestic','import')),
  new_vendor     boolean,
  created_at     timestamptz,
  approved_at    timestamptz,
  received_at    timestamptz,
  closed_at      timestamptz,
  snapshot_date  date not null
);

create table activity_segment (          -- giữ lâu dài
  id           bigint generated always as identity primary key,
  person_id    uuid not null references person(id),
  started_at   timestamptz not null,
  ended_at     timestamptz not null,
  minutes      numeric(6,2) generated always as
               (extract(epoch from ended_at - started_at) / 60) stored,
  category     text not null check (category in
               ('po','assist','shared','meeting','offline','personal','unknown')),
  po_number    text,
  step         smallint check (step between 0 and 13),
  task_code    text,                     -- mã việc rút ra từ dữ liệu (mục 7.3)
  method       text not null check (method in
               ('uia','com','title','ocr','self_report','correlate','context','vendor','none')),
  confidence   numeric(3,2) not null,
  rule_version text not null
);
create index on activity_segment (person_id, started_at);
create index on activity_segment (po_number);

create table rule_version (
  version      text primary key,
  published_at timestamptz not null default now(),
  sha256       text not null,
  note         text
);
```

### 8.2. Quyền

- Bật RLS trên mọi bảng. **Không có policy nào cho vai trò `anon`/`authenticated`**: không client nào đọc hay ghi trực tiếp vào bảng.
- Cổng nhận và job xử lý dùng khóa bí mật của Supabase. Khóa chỉ nằm ở Script Properties và trong DPAPI trên máy trưởng phòng.
- Power BI kết nối bằng một role PostgreSQL riêng `report_reader`, chỉ có quyền `select` trên các view báo cáo (mục 9), không có quyền với bảng gốc.

### 8.3. Cấu hình có chữ ký (giai đoạn C trở đi)

`allowlist.json` và `step_rules.json` được ký ECDSA P-256 bằng khóa của trưởng phòng. Agent chỉ nạp cấu hình có chữ ký hợp lệ. Cấu hình được phát qua `doGet` của cổng nhận.

### 8.4. Ước tính dung lượng database (giới hạn gói Free: 500 MB)

| Bảng | Giả định | Dung lượng (kể cả chỉ mục, ước tính ×2) |
|---|---|---|
| `activity_event` (30 ngày) | 1.500 sự kiện/người/ngày × 7 người × ~400 byte × ~22 ngày làm việc | ~185 MB |
| `activity_segment` (1 năm, có thêm cột `task_code`) | 150 đoạn/người/ngày × 7 × ~250 byte × 250 ngày | ~130 MB |
| Bảng khác | – | < 20 MB |
| **Tổng sau 1 năm** | | **~335 MB** |

Chữ OCR đầy đủ **không** lưu trong database. Sau khoảng 18 tháng, gộp `activity_segment` cũ thành số liệu theo ngày và xóa chi tiết, hoặc chuyển lên gói Pro.

Lưu ý: dự án Supabase Free bị tạm dừng nếu không có hoạt động trong 7 ngày. Job xử lý ghi dữ liệu hằng ngày nên dự án luôn hoạt động.

---

## 9. Báo cáo

Power BI Desktop trên máy trưởng phòng, đọc các view sau:

| View | Nội dung | Câu hỏi |
|---|---|---|
| `v_day_person` | Dòng thời gian một ngày của từng người: PO, bước, nhóm việc | Q1 |
| `v_po_time` | Tổng giờ thao tác theo PO và bước, ghép với `po_ref` | Q2 |
| `v_step_norm` | Trung vị và P80 số phút theo `(po_type, new_vendor, step)` của cả phòng; kèm cỡ mẫu `n` | Q2, Q3 |
| `v_capacity_inputs` | Giờ làm việc khả dụng, tỷ lệ `unknown`, `offline`, `shared` | Q3 |
| `v_person_step` | Thời gian từng người ở từng bước so với trung vị phòng, cùng loại PO; chỉ hiện khi `n ≥ 10` | Q4 |
| `v_waste` | Thời gian làm lại (cùng PO quay lại bước trước), copy giữa các ứng dụng, nhập trùng | Q5 |
| `v_assist` | Giờ giúp đồng nghiệp, việc chung | Q6 |
| `v_quality` | Tỷ lệ `unknown`, phân bố độ tin cậy, gói `missing`/`failed`, bộ thu lỗi | Theo dõi chất lượng dữ liệu |

### 9.1. Mô hình năng lực (Q3)

```
Năng lực PO/tháng  =  (Số người × giờ làm việc/tháng × (1 − tỷ lệ việc không gắn PO) × mức tải mục tiêu)
                      ÷  Σ_loại ( tỷ trọng loại PO × giờ thao tác trung vị của loại đó )
```

- Mức tải mục tiêu là 0,80–0,85. Vượt mức này thì PO dồn ứ nhanh theo lý thuyết hàng đợi.
- Phải đối chiếu thêm với **nút cổ chai ngoài phòng**: thời gian chờ duyệt (Bước 6), chờ NCC, chờ Log. Thêm người mua hàng không rút ngắn được các khâu này.
- Người mới tính năng suất giảm trong 3 tháng đầu. Hệ số cụ thể sẽ đo từ dữ liệu.

### 9.2. Hồ sơ năng lực (Q4)

- So sánh trong cùng loại PO, theo quý, chỉ khi có ít nhất 10 mẫu.
- Luôn đặt thời gian cạnh chất lượng từ đề án (FPY, sổ ghi lỗi, giá trị K6). Làm nhanh nhưng FPY thấp thì không tính là giỏi.

---

## 10. Bảo mật

| Mối đe dọa | Biện pháp |
|---|---|
| Giải nén `.exe` để tìm khóa | `.exe` không chứa bí mật nào. Khóa công khai lộ ra không gây hại. Token của từng máy sinh lúc cài, lưu bằng DPAPI |
| Lấy token của một máy | Chỉ gửi được dữ liệu dưới danh nghĩa máy đó. Không đọc, không xóa được gì. Thu hồi được từng máy |
| Sửa `.exe` để gửi dữ liệu giả hoặc tắt agent | Ký số `.exe` (Authenticode); agent tự kiểm tra chữ ký khi chạy. Server phát hiện khoảng trống (mục 6.2, bước 8) và dữ liệu bất thường. Nhân viên không có quyền admin trên máy |
| Phát lại yêu cầu cũ | `ts` lệch tối đa 10 phút và `bundle_id` là khóa duy nhất |
| Chặn trên đường truyền | HTTPS (TLS do Google cung cấp); payload đã mã hóa đầu cuối |
| Lộ tài khoản Google hoặc chia sẻ nhầm link Drive | Mọi gói đều mã hóa bằng khóa công khai; không có khóa bí mật thì chỉ thấy dữ liệu vô nghĩa |
| Lộ dữ liệu trên máy nhân viên | Bộ đệm mã hóa DPAPI; gửi xong thì xóa |
| Lộ dữ liệu trên máy trưởng phòng | Khóa bí mật không xuất được; giải mã trong bộ nhớ; ổ đĩa nên bật BitLocker |
| Cài bản cập nhật hoặc cấu hình giả | Chỉ nạp bản có chữ ký hợp lệ (Authenticode cho `.exe`, ECDSA cho cấu hình) |
| Lỗ hổng từ thư viện bên ngoài | Agent và job **không dùng gói NuGet bên thứ ba**, chỉ dùng .NET và API Windows. Build trên máy sạch, lưu mã băm của bản phát hành |
| Database | RLS chặn toàn bộ truy cập client; Power BI chỉ đọc view; khóa bí mật không bao giờ nằm trên máy nhân viên |
| Spam cổng nhận làm cạn hạn mức | Agent giữ gói tối đa 2 GB và gửi lại sau; theo dõi tỷ lệ yêu cầu bị từ chối |

**Giới hạn đã biết:** người có quyền admin trên máy có thể can thiệp vào agent. Biện pháp ở đây là **phát hiện** (khoảng trống, dữ liệu bất thường), không ngăn chặn được hoàn toàn. Trước khi triển khai cho cả 7 máy, nên nhờ một người độc lập kiểm thử bảo mật.

---

## 11. Ước tính dung lượng ảnh

**Giả định:** chụp cửa sổ đang dùng, thang xám, JPEG chất lượng 80, trung bình ~150 KB/ảnh; 7 người; 90 ngày ≈ 66 ngày làm việc.

| Mức | Ảnh/người/ngày | Ảnh/ngày cả phòng | Ảnh trong 90 ngày | Dung lượng Drive | Tải lên mỗi ngày |
|---|---|---|---|---|---|
| Thấp | 200 | 1.400 | ~92.000 | ~14 GB | ~0,2 GB |
| **Trung bình** | **500** | **3.500** | **~231.000** | **~35 GB** | **~0,5 GB** |
| Cao | 1.000 | 7.000 | ~462.000 | ~69 GB | ~1,0 GB |

Dung lượng Drive 400 GB đủ cho cả mức cao. Lưu ý dung lượng Google One dùng chung với Gmail và Google Photos của cùng tài khoản. Số liệu thật đo ở giai đoạn A.

---

## 12. Kế hoạch triển khai

| Giai đoạn | Nội dung | Thời gian | Tiêu chí đạt (mục tiêu ban đầu, chỉnh sau khi đo) |
|---|---|---|---|
| **A. Thử 1 máy** | Agent ghi vào bộ đệm trên máy, **chưa gửi đi**. Viết script đọc file và chạy OCR thủ công | 1 tuần | Agent chạy liên tục không lỗi; CPU < 2%, RAM < 150 MB; mọi bộ thu báo trạng thái; có số ảnh/ngày thật; OCR đọc đúng mã PO trên ≥ 9/10 ảnh D365 mẫu |
| **B. Khám phá loại việc + đối chứng** | Gom cụm, đặt tên mã việc hằng tuần; 2 người tự ghi nhật ký khối 15 phút để đối chứng | 3–4 tuần | Bảng mã việc ổn định; đo tỷ lệ gán đúng PO, đúng mã việc và tỷ lệ `unknown` |
| **C. Chạy đủ luồng** | Cổng nhận, Drive, job xử lý, Supabase; cài cho 7 máy | 2 tuần | Không mất gói (`missing` = 0 ngoài thời gian tắt máy); job chạy xong trước 08:00 |
| **D. Lớp 1 tự động** | D365 OData, Graph email | Tùy BP ERP và IT | Bỏ được bước xuất Excel tay |
| **E. Báo cáo** | Các view và báo cáo Power BI | 2 tuần | Q1–Q6 có báo cáo; sau 3 tháng có định mức đầu tiên |

---

## 13. Cấu trúc mã nguồn dự kiến

```
VTQT_Activity\
  docs\
    01_THIET_KE_KY_THUAT.md
  agent\            C# .NET 8 – VTQTActivity.exe
  processor\        C# .NET 8 – job xử lý ban đêm
  gateway\          Google Apps Script – Code.gs
  rules\            allowlist.json, step_rules.json (có phiên bản)
  supabase\
    migrations\
```

---

## 14. Rủi ro và câu hỏi mở

| # | Vấn đề | Cách xử lý | Ai xác nhận |
|---|---|---|---|
| 1 | Hạn mức Apps Script (kích thước, số lượt) chưa rõ với tài khoản thường | Đo ở giai đoạn A; vượt hạn mức thì chia gói nhỏ hơn hoặc giảm tần suất | Tự kiểm tra |
| 2 | Phần mềm bảo mật của Công ty có thể chặn agent | Ký số `.exe`; nhờ IT đưa vào danh sách tin cậy | IT |
| 3 | Windows OCR cần gói ngôn ngữ tiếng Việt | Kiểm tra `OcrEngine.AvailableRecognizerLanguages` trên máy trưởng phòng | Tự kiểm tra |
| 4 | Đọc UIA làm Edge tốn thêm CPU; giao diện D365 thay đổi sau mỗi lần Microsoft cập nhật | Đo ở giai đoạn A; giới hạn tần suất đọc; OCR làm nguồn dự phòng | Tự kiểm tra |
| 5 | Outlook bản cũ hiện cảnh báo bảo mật khi đọc người nhận qua COM | Tự tắt COM, chuyển sang UIA | Tự động |
| 6 | Máy trưởng phòng tắt thì job không chạy | Chạy bù khi bật máy; dữ liệu nằm chờ trên Drive, không mất | – |
| 7 | Mất khóa bí mật RSA thì mất toàn bộ ảnh | 2 bản PFX offline cất ở 2 nơi | Trưởng phòng |
| 8 | Supabase Free không có backup tự động | Sao lưu CSV hằng tuần lên Drive (mục 6.2, bước 10) | – |
| 9 | Chỉ một người viết và bảo trì toàn bộ hệ thống | Tài liệu này; mã nguồn có chú thích; cấu hình tách khỏi code | Chủ dự án |
| 10 | Định nghĩa giờ làm việc (giờ hành chính, ca, làm thêm) | Cần chốt để tính khoảng trống và năng lực | Trưởng phòng |
| 11 | Danh sách cột xuất Excel từ D365 | Cần mẫu xuất thật để viết bộ đọc | BP ERP |
