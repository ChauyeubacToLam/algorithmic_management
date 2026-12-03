# VTQT Activity – Agent (giai đoạn A: thử 1 máy)

Agent ghi lại hoạt động làm việc trên máy nhân viên **vào bộ đệm trên chính máy đó**. Ở giai đoạn A agent **không gửi gì đi**: chưa đóng gói theo giờ, chưa mã hóa khóa công khai, chưa có cổng nhận, job xử lý, Supabase hay cửa sổ tự khai báo (những phần này thuộc giai đoạn C). Thiết kế đầy đủ nằm trong [`docs/01_THIET_KE_KY_THUAT.md`](../docs/01_THIET_KE_KY_THUAT.md).

- Một file `VTQTActivity.exe` tự chứa .NET 8, chạy bằng quyền người dùng thường, **không cần admin**, không cài thêm gì.
- Không dùng gói NuGet bên thứ ba nào, chỉ dùng .NET 8 và API có sẵn của Windows/Office.

## 1. Build

Cần **.NET 8 SDK**. Lúc build cần có mạng: SDK tải các gói runtime và gói tham chiếu Windows SDK **của Microsoft** từ nuget.org (xem `nuget.config`). Đây không phải thư viện bên thứ ba.

```powershell
cd E:\VTQT_Activity
.\build.ps1
```

Nếu máy build đầy ổ C:, đưa mọi cache sang ổ khác:

```powershell
.\build.ps1 -Dotnet E:\dotnet8win\dotnet\dotnet.exe -CacheRoot E:\
```

`build.ps1` làm lần lượt: build agent, build `tools\ocr-test`, chạy tự kiểm tra (`--selfcheck`), rồi publish ra `dist\agent\VTQTActivity.exe` (khoảng 140 MB) kèm file `VTQTActivity.exe.sha256`. Hãy lưu lại mã băm này cho bản phát hành.

> Exe **không nén**: bản nén chỉ khoảng 63 MB nhưng phải giải nén assembly vào RAM, làm working set lên 226 MB, vượt ngân sách 150 MB. Bản không nén chỉ dùng khoảng 85 MB.

## 2. Cài trên máy thử

1. Chép `VTQTActivity.exe` sang máy nhân viên (ổ USB, thư mục chia sẻ…).
2. Đăng nhập bằng **tài khoản của nhân viên đó** rồi chạy:
   ```powershell
   .\VTQTActivity.exe --install
   ```
   Lệnh này chép exe vào `%LOCALAPPDATA%\VTQTActivity\`, ghi khóa tự khởi động `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\VTQTActivity` và chạy agent.
3. Ở khay hệ thống xuất hiện chấm tròn: **xanh** = đang ghi, **vàng** = tạm dừng, **đỏ** = có bộ thu lỗi (bấm chuột phải để xem bộ thu nào). Menu có *Tạm dừng / Tiếp tục ghi* và *Mở thư mục dữ liệu*.

Các lệnh khác:

| Lệnh | Việc |
|---|---|
| `VTQTActivity.exe --stop` | Dừng agent đang chạy (ghi nốt đoạn đang mở) |
| `VTQTActivity.exe --uninstall` | Dừng agent, xóa khóa tự khởi động, xóa exe. **Giữ** thư mục dữ liệu |
| `VTQTActivity.exe --dump [yyyy-MM-dd] [thư_mục_ra]` | Giải mã một ngày để kiểm tra (mục 4) |
| `VTQTActivity.exe --selfcheck` | Tự kiểm tra các hàm: regex PO/NMP, dHash, đang làm/đang đọc/rời máy, danh sách cho phép, DPAPI |

> Exe là ứng dụng cửa sổ (không phải console). Khi chạy lệnh trong PowerShell, thêm `| Out-Host` để PowerShell chờ lệnh chạy xong và hiện kết quả. Đặt `[Console]::OutputEncoding = [Text.Encoding]::UTF8` trước để tiếng Việt hiện đúng.

## 3. Dữ liệu nằm ở đâu

```
%LOCALAPPDATA%\VTQTActivity\
  VTQTActivity.exe
  agent-error.log                    lỗi không mong đợi (nếu có)
  buffer\
    2026-12-02\
      events.jsonl.dpapi             mỗi dòng = base64(DPAPI(một sự kiện JSON))
      shots\091205_01.jpg.dpapi      ảnh cửa sổ, JPEG thang xám chất lượng 80, mã hóa DPAPI
```

- DPAPI phạm vi **CurrentUser**: chỉ chính tài khoản Windows đã ghi mới giải mã được. Chép file sang máy khác hoặc tài khoản khác thì không đọc được.
- Bộ đệm tối đa **2 GB**. Khi vượt, agent xóa ảnh cũ nhất trước và giữ lại sự kiện (kiểm tra mỗi 5 phút).
- Đoạn cửa sổ được cắt ở mỗi ranh giới giờ (09:00, 10:00…) cho khớp với gói giờ ở giai đoạn C.

### Định dạng sự kiện (mục 3.7)

Trường chung: `v`, `id`, `kind`, `device` (tên máy), `t0`, `t1` (ISO 8601 kèm `+07:00`).

| `kind` | Trường riêng |
|---|---|
| `window`, `cls:"work"` | `proc`, `title`, `url` (trình duyệt), `src` (`title`/`uia`/`com`), `fields` {`po`, `pos`[], `nmp`, `nmps`[], `vendor`, `form`, `workbook`, `sheet`, `cell`, `subject`, `sender_domain`, `mail_domains`[]}, `active_s`, `reading_s`, `idle_s`, `shots`[], `same_shots` |
| `window`, `cls:"web"` | Web ngoài danh sách cho phép: chỉ `domain` và thời lượng |
| `window`, `cls:"khác"` | Ứng dụng khác: chỉ thời lượng (không tên tiến trình, không tiêu đề, không ảnh) |
| `idle` | Rời máy (`last_input`) |
| `lock` / `unlock` / `sleep` / `wake` | Trạng thái phiên Windows |
| `pause` / `resume` | Nhân viên bấm Tạm dừng / Tiếp tục ở khay |
| `file` | `action` (created/changed/renamed/deleted), `folder`, `name`, `rel`, `old_name`, `fields.codes` |
| `collector_status` | `collectors` {tên: `ok` / `failed:<lý do>` / `disabled:<lý do>`}, `stats` (số lần gọi đúng/lỗi, ms), `perf` {`cpu_pct`, `ws_mb`, `private_ws_mb`, `peak_*`}, `shots_saved`, `shots_same`, `buffer_mb`, `allowlist_version`. Ghi khi khởi động, khi dừng, mỗi 10 phút, và trong vòng 60 giây sau khi trạng thái một bộ thu thay đổi |

Các bộ thu: `foreground`, `idle`, `session`, `uia`, `outlook_com`, `excel_com`, `file_watch`, `capture`, `buffer`, `engine`.

## 4. Kiểm tra dữ liệu một ngày

Chạy **trên máy thử, bằng tài khoản nhân viên đó**:

```powershell
[Console]::OutputEncoding = [Text.Encoding]::UTF8
& "$env:LOCALAPPDATA\VTQTActivity\VTQTActivity.exe" --dump 2026-12-02 D:\kiemtra\2026-12-02 | Out-Host
```

Lệnh in số sự kiện theo từng `kind` và số ảnh (kèm dung lượng trung bình), rồi ghi bản rõ ra `events.jsonl` và các file `*.jpg`. **Bản rõ không còn được mã hóa**: xem xong thì xóa.

Chạy OCR trên các ảnh vừa giải mã (máy chạy cần .NET 8; trên máy build dùng `dotnet run`):

```powershell
dotnet run -c Release --project E:\VTQT_Activity\tools\ocr-test -- D:\kiemtra\2026-12-02 --truth D:\kiemtra\dapan.csv
```

- Công cụ liệt kê ngôn ngữ OCR có trên máy (cần `vi` và `en`) và báo thiếu gói nào kèm cách cài.
- `dapan.csv` gồm mỗi dòng `tên_ảnh.jpg,PO00008914`: mã PO đúng nhìn thấy trên ảnh. Công cụ in tỷ lệ đọc đúng; mục tiêu là ≥ 90%.
- Không có `--truth` thì công cụ chỉ đếm số ảnh đọc được ít nhất một mã.
- Thêm `--show-text` để xem toàn bộ chữ OCR đọc được.
- Ảnh nào không ra mã ở cỡ gốc thì được phóng to x2 và đọc lại.

## 5. Danh sách cho phép

File `rules/allowlist.json` được **nhúng vào exe lúc build**. Sửa file thì phải tăng `version` rồi build lại; `version` được ghi vào mọi `collector_status`.

- `work_apps`, `work_web`, `vendor_domains`: những gì được ghi đầy đủ (tiêu đề, UIA/COM, ảnh). `reading: true` nghĩa là ngồi yên 3–10 phút trên cửa sổ đó được tính là *đang đọc*.
- `vendor_domains`: tên miền trang web NCC. Đang để trống, cần bổ sung từ danh mục NCC.
- `d365.po_labels`, `d365.vendor_labels`: nhãn các ô D365 dùng để lấy PO chính và Vendor. **Phải kiểm tra lại trên D365 thật** (tiếng Anh hay tiếng Việt).
- `watch_folders`: đường dẫn `onedrive_hoso` đang là chỗ trống `<THU_MUC_HO_SO_MUA_HANG>`. Chừng nào chưa điền đường dẫn thật, bộ thu `file_watch` sẽ báo `failed:missing:onedrive_hoso` (cố ý báo lỗi).

`VTQTActivity.exe --rules <file.json>` nạp một file khác thay cho bản nhúng. Lệnh này **chỉ dùng khi phát triển**; từ giai đoạn C, cấu hình sẽ phải có chữ ký (mục 8.3).

## 6. Gỡ cài đặt

```powershell
& "$env:LOCALAPPDATA\VTQTActivity\VTQTActivity.exe" --uninstall | Out-Host
Remove-Item -Recurse "$env:LOCALAPPDATA\VTQTActivity"   # chỉ khi không cần giữ dữ liệu
```

## 7. Nghiệm thu giai đoạn A (mục 12)

| # | Tiêu chí | Cách kiểm |
|---|---|---|
| 1 | Agent chạy liên tục **1 tuần** không lỗi | Biểu tượng khay không đỏ; `agent-error.log` không có hoặc rỗng; mỗi ngày làm việc có `collector_status` `reason: heartbeat` đều 10 phút một lần khi máy mở |
| 2 | CPU trung bình **< 2 %**, RAM **< 150 MB** | Trường `perf` của `collector_status`: `cpu_pct` (% toàn máy), `private_ws_mb` (cột Memory của Task Manager), `peak_ws_mb` |
| 3 | Mọi bộ thu báo trạng thái | `collectors` có đủ 10 bộ thu; không có `failed` kéo dài. `outlook_com` = `disabled:timeout_security_prompt` là chấp nhận được (UIA thay thế) |
| 4 | Có số ảnh/ngày thật | `--dump` in số ảnh và KB/ảnh mỗi ngày; so với ước tính 200–1.000 ảnh/ngày, khoảng 150 KB/ảnh (mục 11) |
| 5 | OCR đọc đúng mã PO trên **≥ 9/10** ảnh D365 mẫu | `tools/ocr-test` với `--truth` trên ít nhất 10 ảnh D365 thật |
| 6 | Đo thêm (mục 3.2, rủi ro 4) | Edge tốn thêm bao nhiêu CPU khi agent đọc UIA (so sánh Task Manager khi có/không có agent); `stats.uia.ms` |
| 7 | Kiểm tra bằng mắt | Ảnh chỉ có của ứng dụng/trang công việc; web ngoài danh sách chỉ có `domain`; ứng dụng khác chỉ có `khác` + thời lượng |

## 8. Giới hạn đã biết

- Thời gian rời máy lấy theo `GetLastInputInfo`, nên người dùng có công cụ giữ máy thức (phần mềm giả lập chuột…) sẽ được tính là đang làm.
- dHash 9×8 thô: trên cùng một trang, ô dữ liệu đổi ít (vd sửa một số) có thể bị coi là "màn hình không đổi". Ảnh đầu của mỗi đoạn mới (đổi trang, đổi PO, đổi sheet, đổi thư) luôn được lưu.
- UIA của Outlook (cả bản cũ lẫn New Outlook) chỉ lấy tên miền email và mã PO thấy trên cửa sổ. Chưa kiểm chứng trên Outlook thật.
- Người có quyền admin trên máy có thể tắt agent (mục 10). Giai đoạn A chưa ký Authenticode.
