# Đặc Tả Kỹ Thuật: Nhập Chỉ Số Điện Nước Theo Lô & Biểu Giá Bậc Thang (Phase 11)

> **Tài liệu đặc tả kỹ thuật chi tiết** dành cho Phân hệ Quản lý Chỉ số Điện Nước, Biểu giá Bậc thang Lũy tiến và Tự động Sinh Hóa đơn Hàng loạt cho dự án **Dormitory Manager v2.7.0**.  
> Thiết kế để phân chia công việc tối ưu giữa **Antigravity**, **Claude Code** và **OpenAI Codex**.

---

## 1. Giới Thiệu & Bối Cảnh Nghiệp Vụ

### 1.1. Thực trạng & Vấn đề tồn đọng
Trong các phiên bản từ `v1.0.0` đến `v2.6.0`:
- Hóa đơn điện nước (`Bill`) chỉ hỗ trợ đơn giá phẳng cố định (`ElectricRate = 3500`, `WaterRate = 15000`).
- Người quản lý phải mở từng phòng để lập hóa đơn và gõ thủ công chỉ số công tơ điện nước cũ/mới, rất tốn thời gian với KTX có từ hàng chục đến hàng trăm phòng.
- Thiếu cơ chế phát hiện rò rỉ nước hoặc chập cháy tiêu thụ điện bất thường trước khi xuất hóa đơn cho sinh viên.
- Chưa có tính năng nhập hàng loạt từ file Excel (`.xlsx`) do nhân viên ghi điện nước nộp về.

### 1.2. Mục tiêu Phân hệ Phase 11
1. **Biểu giá Bậc thang Lũy tiến (Tiered Tariffs)**: Hỗ trợ cấu hình biểu giá điện bậc thang chuẩn EVN (hoặc linh hoạt theo quy định nội bộ KTX) và đơn giá nước theo khối/bậc.
2. **Quản lý Chỉ số Công tơ & Nhập theo Lô (Batch Meter Reading)**:
   - Xuất file Excel mẫu với chỉ số cũ tự động điền từ kỳ trước.
   - Nhập file Excel chỉ số mới với cơ chế kiểm tra lỗi định dạng và xác thực hợp lệ.
3. **Cảnh báo Bất thường (Anomaly Consumption Spike Warning)**: Cảnh báo khi mức tiêu thụ tháng này vượt quá 150% so với trung bình các tháng trước.
4. **1-Click Sinh Toàn Bộ Hóa Đơn (Bulk Bill Generation)**: Tự động tổng hợp tiền phòng (từ hợp đồng còn hiệu lực) + tiền điện nước tính theo biểu giá + phụ phí thành hóa đơn hoàn chỉnh cho từng phòng trong một giao dịch an toàn.

---

## 2. Kiến Trúc & Sơ Đồ Luồng Nghiệp Vụ

```mermaid
sequenceDiagram
    autonumber
    actor Admin as Quản lý / Kế toán KTX
    participant UI as UtilityManagementView
    participant ExcelSvc as UtilityExcelService
    participant CalcEngine as TariffCalculationService
    participant BillSvc as BillService
    participant DB as SQLite EF Core

    Note over Admin, UI: 1. Xuất file mẫu & Nhập chỉ số tháng mới
    Admin->>UI: Bấm "Xuất file mẫu Excel ghi số"
    UI->>ExcelSvc: ExportMeterReadingTemplateAsync(month, year)
    ExcelSvc->>DB: Lấy danh sách phòng & chỉ số kỳ trước
    ExcelSvc-->>Admin: Tải về file KTX_ChiSo_T{Month}_{Year}.xlsx
    
    Admin->>UI: Bấm "Nhập chỉ số từ Excel" & chọn file
    UI->>ExcelSvc: ImportMeterReadingsFromExcelAsync(fileStream)
    ExcelSvc->>ExcelSvc: Kiểm tra hợp lệ (Mới >= Cũ, Format)
    ExcelSvc->>DB: Lưu các bản ghi UtilityMeterReading
    ExcelSvc-->>UI: Danh sách chỉ số & Các cảnh báo đột biến (>150%)
    
    Note over Admin, UI: 2. Tính tiền theo biểu giá & Sinh hóa đơn hàng loạt
    Admin->>UI: Xem trước bảng tính tiền & Bấm "Sinh hóa đơn tự động"
    UI->>BillSvc: GenerateBatchBillsFromMeterReadingsAsync(month, year)
    loop Từng phòng có chỉ số
        BillSvc->>CalcEngine: CalculateTieredUtilityFee(usage, tariffConfig)
        CalcEngine-->>BillSvc: Chi tiết thành tiền theo từng bậc
        BillSvc->>DB: INSERT INTO Bills (RoomFee + ElectricFee + WaterFee)
    end
    BillSvc->>DB: Đánh dấu UtilityMeterReading.IsBilled = true
    BillSvc-->>UI: Kết quả sinh N hóa đơn thành công
    UI-->>Admin: Hiển thị thông báo hoàn tất & Cập nhật danh sách hóa đơn
```

---

## 3. Cấu Trúc Dữ Liệu & Thực Thể (Domain Entities & Enums)

### 3.1. Enums (`src/Dormitory.Core/Enums/`)
```csharp
// UtilityType.cs
namespace Dormitory.Core.Enums;

public enum UtilityType
{
    Electricity = 1, // Điện
    Water = 2        // Nước
}
```

### 3.2. Thực thể Biểu giá (`UtilityTariff` & `TariffTier`)
```csharp
// UtilityTariff.cs
namespace Dormitory.Core.Entities;

public class UtilityTariff
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty; // Ví dụ: "Biểu giá điện sinh hoạt 2026"
    public UtilityType Type { get; set; }
    public bool IsTiered { get; set; } = true; // true: Lũy tiến bậc thang; false: Đồng giá
    public decimal FlatRate { get; set; } // Đơn giá nếu IsTiered = false
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    
    public ICollection<TariffTier> Tiers { get; set; } = new List<TariffTier>();
}

// TariffTier.cs
namespace Dormitory.Core.Entities;

public class TariffTier
{
    public int Id { get; set; }
    public int UtilityTariffId { get; set; }
    public UtilityTariff? UtilityTariff { get; set; }
    
    public int TierNumber { get; set; } // Bậc 1, 2, 3...
    public decimal FromUnit { get; set; } // Từ kWh/m3 (ví dụ: 0, 51, 101)
    public decimal? ToUnit { get; set; }  // Đến kWh/m3 (null nếu là bậc vô hạn)
    public decimal UnitPrice { get; set; } // Đơn giá bậc (VND)
}
```

### 3.3. Thực thể Ghi Chỉ Số Công Tơ (`UtilityMeterReading`)
```csharp
// UtilityMeterReading.cs
namespace Dormitory.Core.Entities;

public class UtilityMeterReading
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public Room? Room { get; set; }
    
    public int Month { get; set; }
    public int Year { get; set; }
    public DateTime ReadingDate { get; set; } = DateTime.Now;
    
    // Điện
    public decimal OldElectricIndex { get; set; }
    public decimal NewElectricIndex { get; set; }
    public decimal ElectricUsage => Math.Max(0, NewElectricIndex - OldElectricIndex);
    
    // Nước
    public decimal OldWaterIndex { get; set; }
    public decimal NewWaterIndex { get; set; }
    public decimal WaterUsage => Math.Max(0, NewWaterIndex - OldWaterIndex);
    
    // Trạng thái lập hóa đơn: SUY RA từ BillId (không lưu cột riêng, tránh lệch trạng thái khi xóa hóa đơn)
    public int? BillId { get; set; }
    public Bill? Bill { get; set; }
    public bool IsBilled => BillId.HasValue;
    
    // Cảnh báo bất thường
    public bool HasElectricAnomaly { get; set; }
    public bool HasWaterAnomaly { get; set; }
    public string? AnomalyNotes { get; set; }

    // Ghi chú của nhân viên ghi số (cột "Ghi chú" trong file Excel)
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
}
```

> ⚠️ **Đã chốt lại (2026-11-25):** mọi mốc thời gian dùng `DateTime.UtcNow` (không dùng `DateTime.Now`), `IsBilled` là thuộc tính suy ra. Xem chi tiết toàn bộ quyết định ở **Mục 6**.

---

## 4. Phân Rã Công Việc Cho Các AI (Work Breakdown & Task Delegation)

| Task ID | Nội dung công việc | Phân công phụ trách | Mô tả & Bằng chứng nghiệm thu |
| :--- | :--- | :---: | :--- |
| **Task 1** | **Domain Entities & Enums**<br>- `UtilityType.cs`<br>- `UtilityTariff.cs`<br>- `TariffTier.cs`<br>- `UtilityMeterReading.cs` | 🤖 **Codex** | Sinh 4 tệp C# trong `src/Dormitory.Core`. Code English 100%, XML docs tiếng Việt 100%. `dotnet build` thành công. |
| **Task 2** | **EF Core Config, DbContext, Schema Upgrader & Seed Data**<br>- Mapping trong `DormitoryDbContext` + `IDormitoryDbContext`<br>- `DatabaseSchemaUpgrader` (KHÔNG dùng EF Migrations — xem 6.1)<br>- Seed biểu giá điện bậc thang 5 bậc theo QĐ 2892/QĐ-BCT (xem 6.6) | 🤖 **Codex** | Ticket: [handoff-codex-task1-2.md](handoff-codex-task1-2.md). DB cũ (tạo bằng `EnsureCreated`) được nâng cấp tự động khi khởi động; test nâng cấp xanh. |
| **Task 3** | **Tariff Calculation Engine & Unit Tests**<br>- `ITariffCalculationService`<br>- `TariffCalculationService`<br>- Unit tests tính toán lũy tiến bậc thang | 🤖 **Codex** (Implementation & Tests)<br>+ 🧠 **Claude** (Review) | Xử lý thuật toán chia bậc chính xác đến từng đồng. Viết 15+ Unit tests kiểm tra các biên bậc thang. 100% tests pass. |
| **Task 4** | **Excel Import/Export Service & Parser Tests**<br>- `IUtilityExcelService` (ClosedXML)<br>- Xuất template Excel chuẩn<br>- Đọc và validate file Excel nộp về | 🤖 **Codex** (Parser & Unit Tests)<br>+ 🧠 **Claude** (Review) | Viết Unit tests mô phỏng file Excel hợp lệ, file chỉ số âm, file sai định dạng. Toàn bộ tests pass. |
| **Task 5** | **Presentation Layer: Avalonia UI & ViewModels**<br>- `UtilityManagementViewModel.cs`<br>- `UtilityBatchImportDialogViewModel.cs`<br>- `UtilityTariffDialogViewModel.cs`<br>- Views & Dialogs AXAML | 🧠 **Claude Code** (Chuyên gia UX & XAML) | Dựng giao diện đẹp mắt, bảng dữ liệu lọc theo phòng/tòa/tháng, highlight màu đỏ các dòng có chỉ số bất thường, nút bấm thao tác mượt mà. |
| **Task 6** | **Tích Hợp Bulk Bill Generation, E2E & Packaging**<br>- Nối `IBillService` sinh hóa đơn theo biểu giá<br>- Đăng ký DI trong `App.axaml.cs`<br>- Thêm menu sidebar `⚡ Điện Nước`<br>- Viết Headless E2E Test | 🌟 **Antigravity** (Orchestrator) | Toàn bộ 510+ tests pass (bao gồm E2E test cho hành trình import & sinh bill). Đóng gói và phát hành `v2.7.0`. |

---

## 5. Quy Chuẩn Kiểm Thử & Tiêu Chí Hoàn Thành (Quality Gates)

1. **Unit Test Coverage**:
   - Thuật toán chia bậc điện nước phải có test cho: Tiêu thụ = 0, Tiêu thụ nằm trọn trong Bậc 1, Tiêu thụ chạm biên Bậc 2/3, Tiêu thụ vượt bậc cao nhất, Biểu giá đồng giá (FlatRate).
   - Parser Excel phải có test cho: Dữ liệu trống, Chỉ số mới nhỏ hơn chỉ số cũ, Phòng không tồn tại, Format file không phải `.xlsx`.
2. **Kiểm tra đồ thị GitNexus**:
   - Chạy `impact` trước khi sửa đổi `Bill.cs` hoặc `IBillService.cs`.
   - Chạy `detect_changes` trước mỗi commit.
3. **Bảo toàn số lượng Test**:
   - Bộ test hiện tại (498/498 tests) không được phép bị gãy bất kỳ test nào sau khi tích hợp Phase 11.

---

## 6. Quyết Định Kỹ Thuật Đã Chốt (Claude Code — 2026-11-25)

> Mục này **ưu tiên cao hơn** các mục 1–5 khi có mâu thuẫn. Mọi AI thực thi Task 1–6 phải bám theo hợp đồng (interface, DTO, quy tắc) dưới đây; muốn thay đổi phải cập nhật mục này trước.

### 6.1. Nâng cấp lược đồ CSDL — KHÔNG dùng EF Migrations

**Bối cảnh:** dự án tạo CSDL bằng `context.Database.EnsureCreatedAsync()` trong `DataSeeder.SeedAsync` và chưa từng có EF Migrations. `EnsureCreated` **không làm gì** nếu file DB đã tồn tại, nên DB của người dùng đang chạy v2.6.0 sẽ không có bảng mới. Nếu chuyển sang `Database.Migrate()` thì sẽ lỗi trên DB cũ (bảng đã tồn tại, không có `__EFMigrationsHistory`).

**Quyết định:**
- **Cấm** `dotnet ef migrations add`, `Database.Migrate()`/`MigrateAsync()`.
- Thêm lớp tĩnh `Dormitory.Infrastructure.Data.DatabaseSchemaUpgrader` với `public static Task UpgradeAsync(DormitoryDbContext context)`:
  1. Lấy `context.Database.GenerateCreateScript()` (DDL do EF sinh — luôn khớp model).
  2. Biến đổi bằng Regex (multiline): `CREATE TABLE "` → `CREATE TABLE IF NOT EXISTS "`, `CREATE INDEX "` → `CREATE INDEX IF NOT EXISTS "`, `CREATE UNIQUE INDEX "` → `CREATE UNIQUE INDEX IF NOT EXISTS "`.
  3. Thực thi toàn bộ script trong **một transaction**. Idempotent: chạy N lần không lỗi.
- Gọi `UpgradeAsync` trong `DataSeeder.SeedAsync` **ngay sau** `EnsureCreatedAsync()` và **trước** mọi bước seed.
- Giới hạn đã biết: cơ chế này chỉ **thêm bảng/index mới**, không thêm **cột mới** vào bảng có sẵn. Task 6 (thêm cột vào `Bills`) phải bổ sung helper `ALTER TABLE ... ADD COLUMN` có kiểm tra `PRAGMA table_info` trước.
- **Lợi ích phụ:** sửa luôn lỗi tồn đọng — DB tạo từ v2.5.0 trở về trước chưa có bảng `VisitorLogs`, `AttendanceRecords` của Phase 10 (không có đường nâng cấp nào trong code); upgrader sẽ tạo bù.
- Khôi phục bản sao lưu cũ (`DatabaseService.RestoreDatabaseAsync`): app **không tự khởi động lại** sau khi phục hồi, nên bản sao lưu v2.5/v2.6 sẽ thiếu bảng mới cho tới lần mở app kế tiếp (khi `SeedAsync` chạy upgrader). **Việc cần làm (chưa làm):** gọi `DatabaseSchemaUpgrader.UpgradeAsync` ở cuối `RestoreDatabaseAsync` (chạy impact trước).
- **Thứ tự bắt buộc khi có cột mới (Task 6):** chạy các lệnh `ALTER TABLE ... ADD COLUMN` **trước** script `CREATE ... IF NOT EXISTS`, vì script chứa mọi index; một `CREATE INDEX` trỏ vào cột chưa tồn tại sẽ lỗi và rollback toàn bộ transaction (lỗi này bị `App.axaml.cs` nuốt bằng `Console.WriteLine`).

### 6.2. Thực thể & ánh xạ EF (Task 1–2)

- 4 tệp Core theo mục 3 (đã chỉnh mục 3.3). `Room.cs` và `Bill.cs` **không** thêm navigation collection (cấu hình `WithMany()` rỗng) để không chạm thực thể có rủi ro CRITICAL.
- `UtilityTariff`: `Name` bắt buộc, tối đa 200; `FlatRate` precision (18,2); **unique filtered index** `IX_UtilityTariffs_Type_Active` trên `Type` với `HasFilter("\"IsActive\" = 1")` → mỗi loại tối đa **một** biểu giá đang hoạt động.
- `TariffTier`: `FromUnit`, `ToUnit`, `UnitPrice` precision (18,2); unique `(UtilityTariffId, TierNumber)`; xóa biểu giá → cascade xóa bậc.
- `UtilityMeterReading`: 4 chỉ số precision (18,2); `AnomalyNotes`, `Note` tối đa 500; **unique `(RoomId, Month, Year)`**; index `(Year, Month)`; FK `Room` `Restrict`; FK `Bill` **`SetNull`** (xóa hóa đơn → bản ghi chỉ số tự mở khóa vì `IsBilled` suy ra từ `BillId`).
- Thêm 3 `DbSet` (`UtilityTariffs`, `TariffTiers`, `UtilityMeterReadings`) vào **cả** `DormitoryDbContext` và `IDormitoryDbContext`.
- **Giới hạn SQLite:** EF Core SQLite lưu `decimal` dạng TEXT → **không** `OrderBy`, `Sum`, `Average`, `Min/Max` hay so sánh `<`/`>` trên cột decimal trong truy vấn LINQ-to-SQL. Sắp xếp theo cột int (`TierNumber`, `Year`, `Month`); tính toán decimal sau khi `ToListAsync()`.

### 6.3. Thuật toán tính tiền bậc thang (Task 3)

- **Ngữ nghĩa bậc:** bậc *n* bao phủ khoảng nửa mở `(FromUnit, ToUnit]`; bậc cuối `ToUnit = null` (vô hạn). Số đơn vị rơi vào bậc = `clamp(usage − FromUnit, 0, ToUnit − FromUnit)`.
  - Lý do: dữ liệu kiểu `0 / 51 / 101` (spec cũ) bỏ hở khoảng 50–51 khi số tiêu thụ là số thập phân. Hiển thị "1 – 100 kWh" cho người dùng là việc của UI.
- **Quy tắc hợp lệ** (`ValidateTariff` trả danh sách lỗi tiếng Việt; rỗng = hợp lệ):
  - `IsTiered = false`: `FlatRate ≥ 0`; bỏ qua danh sách bậc.
  - `IsTiered = true`: có ≥ 1 bậc; `TierNumber` liên tục 1..n; bậc 1 `FromUnit = 0`; `FromUnit(n) = ToUnit(n−1)`; `ToUnit > FromUnit`; **chỉ** bậc cuối có `ToUnit = null` và bậc cuối **bắt buộc** null; `UnitPrice ≥ 0`.
- **Làm tròn:** `Amount` từng dòng = `Units × UnitPrice` (không làm tròn); `TotalAmount = Math.Round(Σ Amount, 0, MidpointRounding.AwayFromZero)` (VND, làm tròn **một lần** ở tổng).
- `usage < 0` → `ArgumentOutOfRangeException`; biểu giá không hợp lệ → `InvalidOperationException` (thông điệp ghép các lỗi). `usage = 0` → `TotalAmount = 0`, `Lines` rỗng. Bỏ các dòng có `Units = 0`.
- Đồng giá: 1 dòng `TierNumber = 1, FromUnit = 0, ToUnit = null, UnitPrice = FlatRate`.
- Ví dụ kiểm thử bắt buộc (biểu giá 6.6): 250 kWh = 100×1.901 + 100×2.289 + 50×2.894 = **563.700 đ**.

### 6.4. Chỉ số công tơ — nguồn chân lý & cảnh báo (Task 4)

- **Nguồn chân lý:** `UtilityMeterReading`. `Bill` chỉ **sao chép (snapshot)** chỉ số tại thời điểm sinh hóa đơn. Hóa đơn tạo tay qua `CreateBillAsync` giữ nguyên hành vi cũ, không tạo/sửa bản ghi chỉ số.
- **Chỉ số cũ của kỳ (Month, Year)** cho một phòng, theo thứ tự ưu tiên:
  1. `NewIndex` của bản ghi chỉ số gần nhất **trước** kỳ (so sánh `Year*100 + Month`) → `MeterIndexSource.PreviousReading`;
  2. `NewElectricIndex`/`NewWaterIndex` của `Bill` gần nhất trước kỳ (kỳ đầu sau nâng cấp chưa có bản ghi chỉ số) → `MeterIndexSource.LastBill`;
  3. Không có → `null`, `MeterIndexSource.None`.
- **Ghi lại / nhập lại:** bản ghi cùng `(RoomId, Month, Year)` chưa lập hóa đơn → ghi đè (cảnh báo "Sẽ ghi đè"); đã lập hóa đơn → **lỗi** "Phòng đã được lập hóa đơn kỳ này". Không xóa được bản ghi đã lập hóa đơn.
- **Cảnh báo đột biến:** lấy các bản ghi của phòng **trước** kỳ, sắp giảm dần theo `(Year, Month)`, lọc `usage > 0` (phía client), lấy tối đa **3** bản → trung bình `avg`. Không có lịch sử → không cảnh báo. Cảnh báo khi `usage > avg × 1.5` (lớn hơn **nghiêm ngặt**). Tính riêng điện và nước. Hằng số đặt trong `Dormitory.Application.Common.UtilityConstants`: `AnomalyThresholdRatio = 1.5m`, `AnomalyLookbackPeriods = 3`. `AnomalyNotes` ví dụ: `"Điện: 320 kWh, gấp 2,1 lần TB 3 kỳ trước (152 kWh)"`.
- Thay công tơ (chỉ số mới < cũ hợp lệ) **ngoài phạm vi** Phase 11: luôn báo lỗi.

### 6.5. File Excel ghi chỉ số (Task 4)

- Tên tệp: `KTX_ChiSo_T{MM}_{yyyy}.xlsx` (chỉ là tên tệp hiển thị cho người dùng). Sheet `ChiSo`, hàng 1 là tiêu đề, dữ liệu từ hàng 2.
- Cột: `A` **Mã phòng (RoomId — cột ẩn)** · `B` Tòa · `C` Phòng · `D` Điện cũ · `E` Điện mới · `F` Nước cũ · `G` Nước mới · `H` Ghi chú. Cột A–D, F tô xám (chỉ đọc theo quy ước, không khóa sheet). Template điền sẵn chỉ số cũ theo 6.4; phòng `None` để trống.
- **Nhận diện phòng:** theo `RoomId` (cột A) và **đối chiếu** `Tòa + Phòng` (vì `RoomNumber` chỉ duy nhất trong một tòa — index `(Building, RoomNumber)`); lệch → lỗi. Cột A trống → khớp theo `Tòa + Phòng` (trim, không phân biệt hoa thường). Không thấy → lỗi "Phòng không tồn tại".
- **Kiểm tra tệp:** chỉ nhận đuôi `.xlsx` (không phân biệt hoa thường), ≤ 5 MB; ClosedXML mở lỗi → `FileErrors` "Tệp không đúng định dạng Excel .xlsx"; sai tiêu đề cột → `FileErrors`.
- **Kiểm tra dòng:** cả 2 ô chỉ số mới trống → `IsSkipped` (phòng chưa ghi kỳ này); chỉ 1 ô trống → lỗi; không phải số / âm → lỗi; phòng lặp trong tệp → lỗi ở các dòng sau; `Mới < Cũ` → lỗi; giá trị làm tròn 2 chữ số thập phân.
- **Chỉ số cũ khi nhập:** nếu hệ thống có (`Source ≠ None`) → dùng giá trị hệ thống, tệp khác → cảnh báo "Chỉ số cũ trong tệp (x) khác hệ thống (y), dùng giá trị hệ thống"; nếu `None` → dùng giá trị trong tệp (trống = 0).
- **Hai bước:** `PreviewImportAsync` **không ghi DB** (UI hiển thị lỗi/cảnh báo/đột biến) → `CommitImportAsync` kiểm tra lại (trạng thái lập hóa đơn có thể đã đổi) và lưu **chỉ các dòng hợp lệ, không bỏ qua** trong **một transaction**.

### 6.6. Dữ liệu seed biểu giá (Task 2)

Seed **chỉ khi** bảng `UtilityTariffs` trống (cả DB mới lẫn DB nâng cấp):

| Biểu giá | Loại | Trạng thái | Nội dung |
| :--- | :--- | :---: | :--- |
| "Điện sinh hoạt bậc thang (QĐ 2892/QĐ-BCT, từ 01/11/2026, chưa thuế)" | Electricity, `IsTiered = true` | **Hoạt động** | (0,100] 1.901 · (100,200] 2.289 · (200,400] 2.894 · (400,700] 3.456 · (700,∞) 3.844 đ/kWh |
| "Điện đồng giá nội bộ" | Electricity, `IsTiered = false` | Tắt | `FlatRate = 3500` (bằng mặc định `Bill.ElectricRate` hiện tại) |
| "Nước đồng giá" | Water, `IsTiered = false` | **Hoạt động** | `FlatRate = 15000` (bằng mặc định `Bill.WaterRate` hiện tại) |

- Nguồn: trang CSKH EVNSPC xác nhận **QĐ 2892/QĐ-BCT ngày 31/10/2026, áp dụng từ 01/11/2026, giá chưa thuế** (biểu giá cũ 6 bậc QĐ 1279/QĐ-BCT đã hết hiệu lực). Bảng 5 bậc lấy từ nguồn thứ cấp (EVNHCMC qua bài tổng hợp, datsolar.com) — **là dữ liệu mẫu**, quản lý cần đối chiếu văn bản gốc và chỉnh trong giao diện Biểu giá. Giá **chưa gồm VAT**; Phase 11 không tính VAT.

### 6.7. Hợp đồng interface (Application layer)

DTO đặt tại `src/Dormitory.Application/DTOs/UtilityDtos.cs`; interface tại `src/Dormitory.Application/Interfaces/`. `TariffCalculationService` (thuần, không truy cập DB) đặt tại `src/Dormitory.Application/Services/`; các service còn lại đặt tại `src/Dormitory.Infrastructure/Services/` (ClosedXML ở Infrastructure).

```csharp
// ===== Tính tiền (Task 3) =====
public interface ITariffCalculationService
{
    TariffCalculationResult Calculate(decimal usage, UtilityTariff tariff);
    IReadOnlyList<string> ValidateTariff(UtilityTariff tariff);
}

public record TierChargeLine(int TierNumber, decimal FromUnit, decimal? ToUnit,
                             decimal Units, decimal UnitPrice, decimal Amount);

public class TariffCalculationResult
{
    public UtilityType Type { get; init; }
    public int TariffId { get; init; }
    public string TariffName { get; init; } = string.Empty;
    public decimal Usage { get; init; }
    public decimal TotalAmount { get; init; }
    public IReadOnlyList<TierChargeLine> Lines { get; init; } = Array.Empty<TierChargeLine>();
}

// ===== Quản lý biểu giá (Task 3 — phục vụ UtilityTariffDialog ở Task 5) =====
public interface IUtilityTariffService
{
    Task<List<UtilityTariffDto>> GetTariffsAsync(UtilityType? type = null);
    Task<UtilityTariffDto?> GetActiveTariffAsync(UtilityType type);
    Task<UtilityTariffDto> SaveTariffAsync(SaveUtilityTariffRequest request); // Id null = tạo mới; KHÔNG tự kích hoạt; lỗi hợp lệ → ArgumentException
    Task ActivateTariffAsync(int tariffId);   // tắt biểu giá cùng loại khác + bật biểu giá này trong 1 transaction
    Task<bool> DeleteTariffAsync(int tariffId); // không xóa biểu giá đang hoạt động → InvalidOperationException
}

public class TariffTierDto { public int TierNumber { get; set; } public decimal FromUnit { get; set; } public decimal? ToUnit { get; set; } public decimal UnitPrice { get; set; } }
public class UtilityTariffDto
{
    public int Id { get; set; } public string Name { get; set; } = string.Empty; public UtilityType Type { get; set; }
    public bool IsTiered { get; set; } public decimal FlatRate { get; set; } public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; } public List<TariffTierDto> Tiers { get; set; } = new();
}
public class SaveUtilityTariffRequest
{
    public int? Id { get; set; } public string Name { get; set; } = string.Empty; public UtilityType Type { get; set; }
    public bool IsTiered { get; set; } public decimal FlatRate { get; set; } public List<TariffTierDto> Tiers { get; set; } = new();
}

// ===== Chỉ số công tơ (Task 4) =====
public enum MeterIndexSource { None = 0, PreviousReading = 1, LastBill = 2 } // đặt trong DTOs (chỉ dùng ở Application)

public interface IMeterReadingService
{
    Task<List<MeterReadingDto>> GetReadingsAsync(int month, int year, string? building = null, bool anomaliesOnly = false);
    Task<Dictionary<int, PreviousMeterIndex>> GetPreviousIndicesAsync(int month, int year); // key = RoomId, mọi phòng
    Task<MeterReadingDto> UpsertReadingAsync(UpsertMeterReadingRequest request);            // nhập tay 1 phòng, tự tính cảnh báo
    Task<bool> DeleteReadingAsync(int id);                                                  // đã lập hóa đơn → InvalidOperationException
}

public class PreviousMeterIndex { public int RoomId { get; set; } public decimal? ElectricIndex { get; set; } public decimal? WaterIndex { get; set; } public MeterIndexSource Source { get; set; } }
public class UpsertMeterReadingRequest
{
    public int RoomId { get; set; } public int Month { get; set; } public int Year { get; set; }
    public decimal OldElectricIndex { get; set; } public decimal NewElectricIndex { get; set; }
    public decimal OldWaterIndex { get; set; } public decimal NewWaterIndex { get; set; } public string? Note { get; set; }
}
public class MeterReadingDto
{
    public int Id { get; set; } public int RoomId { get; set; } public string Building { get; set; } = string.Empty; public string RoomNumber { get; set; } = string.Empty;
    public int Month { get; set; } public int Year { get; set; } public DateTime ReadingDate { get; set; }
    public decimal OldElectricIndex { get; set; } public decimal NewElectricIndex { get; set; } public decimal ElectricUsage { get; set; }
    public decimal OldWaterIndex { get; set; } public decimal NewWaterIndex { get; set; } public decimal WaterUsage { get; set; }
    public bool IsBilled { get; set; } public int? BillId { get; set; } public string? BillCode { get; set; }
    public bool HasElectricAnomaly { get; set; } public bool HasWaterAnomaly { get; set; } public string? AnomalyNotes { get; set; } public string? Note { get; set; }
}

// ===== Excel (Task 4) =====
public interface IUtilityExcelService
{
    Task<byte[]> ExportMeterReadingTemplateAsync(int month, int year, string? building = null);
    Task<MeterReadingImportPreview> PreviewImportAsync(Stream fileStream, string fileName, int month, int year); // không ghi DB
    Task<MeterReadingImportResult> CommitImportAsync(MeterReadingImportPreview preview);                         // 1 transaction
}

public class MeterReadingImportRow
{
    public int RowNumber { get; set; } public int? RoomId { get; set; } public string Building { get; set; } = string.Empty; public string RoomNumber { get; set; } = string.Empty;
    public decimal? OldElectricIndex { get; set; } public decimal? NewElectricIndex { get; set; } public decimal? OldWaterIndex { get; set; } public decimal? NewWaterIndex { get; set; }
    public string? Note { get; set; } public bool HasElectricAnomaly { get; set; } public bool HasWaterAnomaly { get; set; } public string? AnomalyNotes { get; set; }
    public bool IsSkipped { get; set; } public List<string> Errors { get; set; } = new(); public List<string> Warnings { get; set; } = new();
    public bool IsValid => Errors.Count == 0;
}
public class MeterReadingImportPreview
{
    public int Month { get; set; } public int Year { get; set; } public string FileName { get; set; } = string.Empty;
    public List<string> FileErrors { get; set; } = new(); public List<MeterReadingImportRow> Rows { get; set; } = new();
    public bool CanCommit => FileErrors.Count == 0 && Rows.Any(r => r.IsValid && !r.IsSkipped);
}
public class MeterReadingImportResult { public int Inserted { get; set; } public int Updated { get; set; } public int Skipped { get; set; } public int Failed { get; set; } public List<string> Errors { get; set; } = new(); }

// ===== Sinh hóa đơn hàng loạt (Task 6 — bổ sung vào IBillService) =====
Task<BatchBillPreview> PreviewBatchBillsAsync(int month, int year, BatchBillOptions options);
Task<BatchBillGenerationResult> GenerateBatchBillsFromMeterReadingsAsync(int month, int year, BatchBillOptions options);

public class BatchBillOptions { public DateTime DueDate { get; set; } public decimal OtherServiceFee { get; set; } = 50000; }
public class BatchBillPreviewLine
{
    public int RoomId { get; set; } public string Building { get; set; } = string.Empty; public string RoomNumber { get; set; } = string.Empty;
    public decimal RoomFee { get; set; } public TariffCalculationResult Electric { get; set; } = new(); public TariffCalculationResult Water { get; set; } = new();
    public decimal OtherServiceFee { get; set; } public decimal TotalAmount { get; set; } public string? SkipReason { get; set; }
}
public class BatchBillPreview { public int Month { get; set; } public int Year { get; set; } public List<BatchBillPreviewLine> Lines { get; set; } = new(); public decimal GrandTotal { get; set; } }
public class BatchBillGenerationResult { public int Created { get; set; } public int Skipped { get; set; } public List<string> CreatedBillCodes { get; set; } = new(); public List<string> SkipReasons { get; set; } = new(); }
```

### 6.8. Thay đổi `Bill` (chỉ ở Task 6 — rủi ro GitNexus **CRITICAL**)

`impact Bill` (upstream) = **CRITICAL** (16 phần tử, 116 luồng). `ElectricFee`/`WaterFee` được dùng ở ~15 nơi (PDF, Email, Report, Export, Dashboard, `BillListView.axaml`) và `BillDto` **tự tính lại** độc lập; ánh xạ `Bill → BillDto` lặp ở 3 chỗ trong `BillService`. Vì vậy **Task 1–4 không được sửa** `Bill.cs`, `BillDto`, `IBillService`. Thiết kế cho Task 6:

- Thêm vào `Bill` **và** `BillDto`: `decimal? ElectricAmount`, `decimal? WaterAmount`, `string? UtilityChargeDetails` (JSON snapshot các `TierChargeLine`, tối đa 4000).
- `ElectricFee => ElectricAmount ?? ElectricUsage * ElectricRate` (tương tự cho nước) ở **cả** `Bill` và `BillDto` → hóa đơn cũ (null) giữ nguyên số tiền, đối soát VietQR/webhook không đổi.
- Hóa đơn bậc thang lưu `ElectricRate = Math.Round(ElectricAmount / ElectricUsage, 2)` (đơn giá bình quân, chỉ để hiển thị; usage = 0 → giữ đơn giá phẳng của biểu giá hoặc 0).
- Cập nhật đủ 3 điểm ánh xạ trong `BillService` + rà `grep "new BillDto"` toàn solution.
- Cột mới thêm qua helper `ALTER TABLE "Bills" ADD COLUMN` có kiểm tra `PRAGMA table_info` trong `DatabaseSchemaUpgrader`.
- **Quy tắc sinh hàng loạt:** chỉ xử lý bản ghi chỉ số kỳ đó chưa lập hóa đơn; bỏ qua (kèm `SkipReason`) phòng đã có `Bill` cùng kỳ (kể cả hóa đơn tạo tay); thiếu biểu giá hoạt động cho điện hoặc nước → ném `InvalidOperationException` trước khi tạo bất kỳ hóa đơn nào; toàn bộ trong **một transaction**; gán `UtilityMeterReading.BillId`.
- **BillCode:** giữ `HD-{yyyyMM}-{RoomNumber}` (regex đối soát chỉ nhận `[A-Za-z0-9_-]`, không ghép được tên tòa có dấu/khoảng trắng). Nếu mã đã tồn tại (trùng số phòng giữa các tòa) → `HD-{yyyyMM}-{RoomNumber}-R{RoomId}`. Tính trước toàn bộ mã **trước** khi mở transaction để một xung đột không làm hỏng cả lô.

### 6.9. Tiến độ & Lỗi tồn đọng phát hiện thêm

- ✅ **Task 1 + Task 2 hoàn thành** (Claude Code, 2026-11-25): 4 tệp Core, mapping EF, `DatabaseSchemaUpgrader`, seed biểu giá; 22 test mới (`UtilityEntityTests`, `DatabaseSchemaUpgraderTests`), toàn bộ 520/520 pass.
- ✅ **Task 3 hoàn thành** (Claude Code, 2026-11-30): `TariffCalculationService` (Application, thuần) + `UtilityTariffService` (Infrastructure, dùng `DormitoryDbContext` để mở transaction — kích hoạt biểu giá tắt bản cũ rồi mới bật bản mới qua 2 lần `SaveChanges` để không vi phạm index duy nhất có lọc; sửa biểu giá không được đổi loại tiện ích). 48 test mới, toàn bộ 568/568 pass. **Chưa đăng ký DI** — gộp vào Task 6 cùng các service khác.
- ✅ **Task 4 hoàn thành** (Claude Code, 2026-12-06): `MeterReadingService` (xem theo kỳ/tòa/đột biến, đề xuất chỉ số cũ, ghi tay một phòng, xóa) + `UtilityExcelService` (xuất mẫu, xem trước không ghi CSDL, lưu trong một transaction có kiểm tra lại). Quy tắc dùng chung (chỉ số cũ, đột biến) đặt ở `MeterReadingRules`; hằng số ở `UtilityConstants`. Chi tiết chốt thêm khi cài đặt: (1) nhập tay dùng chỉ số cũ do người dùng gửi (UI điền sẵn từ `GetPreviousIndicesAsync`), chỉ nhập Excel mới ép dùng giá trị hệ thống; (2) số lưu dạng chữ trong Excel không nhận dấu phân cách hàng nghìn — `12,5` và `12.5` đều là 12,5; (3) cột A có mã phòng nhưng Tòa/Phòng để trống → chấp nhận theo mã; (4) dòng trống hoàn toàn bị bỏ qua không tính vào kết quả; (5) mọi giá trị làm tròn 2 chữ số `AwayFromZero`. 58 test mới, toàn bộ 626/626 pass. **Chưa đăng ký DI** (Task 6).
- ✅ **Task 5 hoàn thành** (Claude Code, 2026-12-07): màn hình `⚡ Điện Nước` (`UtilityManagementViewModel` + `UtilityManagementView`: thẻ KPI, lọc kỳ/tòa/chỉ phòng đột biến, dòng đột biến tô đỏ, không cho sửa/xóa chỉ số đã lập hóa đơn), hộp thoại ghi tay `MeterReadingDialog`, xem trước nhập Excel `UtilityImportDialog` (tên trong bảng Task 5 cũ là `UtilityBatchImportDialogViewModel`), quản lý biểu giá `UtilityTariffDialog` (đồng giá / bậc thang, "Từ" của bậc sau tự nối theo "Đến" của bậc trước, thử tính tiền). Chốt khi cài đặt: (1) **DI và menu sidebar chuyển từ Task 6 sang Task 5** vì giao diện cần chúng — Task 6 chỉ còn sinh hóa đơn; (2) nhập tay: chỉ số cũ điền sẵn từ hệ thống, người dùng sửa được nhưng thấy cảnh báo khi khác hệ thống (chờ chủ dự án chốt câu hỏi mở về việc có ép khớp không); (3) đổi bộ lọc liên tục chỉ lần nạp mới nhất được ghi kết quả. 59 test mới (55 unit + 4 E2E), toàn bộ 685/685 pass.
- ✅ **Đã sửa lỗi có từ trước (ngoài phạm vi Task 5):** nút thao tác trong template dòng của `ViolationListView`, `EquipmentListView`, `BillListView`, `ReportListView` dùng `{Binding #Root.((vm:...)DataContext).XCommand}` ném `Unable to resolve type vm:...` khi dựng dòng, vì binding reflection chỉ tra tên kiểu lúc chạy. Nay dùng `{CompiledBinding ...}` (phân giải kiểu lúc biên dịch), có `RowActionButtonsE2ETests` canh. Màn Điện Nước vẫn dùng `Click` ở code-behind / lệnh trên từng bậc.
- ✅ **Đã sửa lỗi cách ly test (có từ trước):** E2E headless dùng `AppBuilder.Configure<App>()` nên trước đây `App` chạy `DataSeeder.SeedAsync` trên **CSDL thật của người dùng** mỗi lần `dotnet test`. Nay `TestAppBuilder` đặt `App.SkipStartupTasks = true` → bỏ qua seed/nâng cấp CSDL và Webhook Listener khi kiểm thử (đã xác minh hash file CSDL thật không đổi sau khi chạy toàn bộ test).
- 🔶 **Task 6 đợt 1** (Claude Code, 2026-12-25): cột tiền điện nước lưu sẵn trên `Bills`, nâng cấp và khôi phục CSDL cũ, sửa quy tắc chỉ số cũ (**thay mục 6.4**: lấy kỳ gần nhất trong cả chỉ số và hóa đơn, cùng kỳ thì theo hóa đơn, bỏ qua chỉ số 0 trên hóa đơn). Phương án và phần còn chờ chốt: [plan-task6-batch-billing.md](plan-task6-batch-billing.md).

### 6.10. Câu hỏi mở (chặn Task 6, không chặn Task 1–5)

1. **Tiền phòng khi sinh hàng loạt:** lấy `Room.PricePerMonth` (giống `CreateBillAsync` hiện tại) hay tổng `Contract.MonthlyRate` của các hợp đồng còn hiệu lực trong kỳ (như mục 1.2)? Phòng trống nhưng có tiêu thụ điện nước thì xử lý sao?
2. **Biểu giá điện mặc định:** kích hoạt bậc thang EVN (seed hiện tại) hay đồng giá nội bộ 3.500 đ như các bản trước? (Đổi được trong UI, chỉ ảnh hưởng mặc định.)
