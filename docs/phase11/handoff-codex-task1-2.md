# 📋 Handoff Ticket: Phase 11 — Task 1 + Task 2 (Thực thể, EF Mapping, Schema Upgrader, Seed)

- **Target Agent**: OpenAI Codex
- **Trạng thái**: ✅ **ĐÃ HOÀN THÀNH bởi Claude Code (2026-11-25)** theo yêu cầu người dùng — 22 test mới, toàn bộ 520/520 (499 unit + 21 E2E) pass. Ticket giữ lại làm hồ sơ và mẫu cho các task sau.
- **Người giao / Reviewer**: Claude Code (sẽ review trước khi tích hợp)
- **Ngày giao**: 2026-11-25 · Nhánh gốc: `master` @ `356935a` (498/498 tests pass)
- **Mục tiêu (Objective)**: Thêm 4 tệp domain của Phase 11, ánh xạ EF Core, cơ chế nâng cấp lược đồ cho DB cũ (không dùng EF Migrations) và seed biểu giá mặc định — **không làm thay đổi hành vi** của bất kỳ tính năng hiện có nào.
- **Tài liệu bắt buộc đọc trước**: `docs/phase11/spec-metering-tariffs.md` — **Mục 3** (thực thể) và **Mục 6.1, 6.2, 6.6** (quyết định đã chốt; Mục 6 thắng khi mâu thuẫn).

---

## 1. Tệp trong phạm vi (Files in Scope)

| Tệp | Hành động |
| :--- | :--- |
| `src/Dormitory.Core/Enums/UtilityType.cs` | Tạo mới |
| `src/Dormitory.Core/Entities/UtilityTariff.cs` | Tạo mới |
| `src/Dormitory.Core/Entities/TariffTier.cs` | Tạo mới |
| `src/Dormitory.Core/Entities/UtilityMeterReading.cs` | Tạo mới (theo Mục 3.3 **đã chỉnh**: `IsBilled => BillId.HasValue`, có `Note`, `CreatedAt`, `UpdatedAt`) |
| `src/Dormitory.Infrastructure/Data/DormitoryDbContext.cs` | Sửa: thêm 3 `DbSet` + 3 khối cấu hình cuối `OnModelCreating` |
| `src/Dormitory.Application/Interfaces/IDormitoryDbContext.cs` | Sửa: thêm 3 `DbSet` |
| `src/Dormitory.Infrastructure/Data/DatabaseSchemaUpgrader.cs` | Tạo mới |
| `src/Dormitory.Infrastructure/Data/DataSeeder.cs` | Sửa: gọi upgrader sau `EnsureCreatedAsync()`; thêm khối seed biểu giá ở **cuối** `SeedAsync` |
| `tests/Dormitory.UnitTests/Entities/UtilityEntityTests.cs` | Tạo mới |
| `tests/Dormitory.UnitTests/Data/DatabaseSchemaUpgraderTests.cs` | Tạo mới |

**Ngoài danh sách trên: KHÔNG sửa tệp nào khác.**

## 2. Quy tắc an toàn & Ràng buộc (Safety Constraints)

1. **CẤM** `dotnet ef ...`, `Database.Migrate()`, `MigrateAsync()`, thư mục `Migrations/`.
2. **CẤM** sửa `Bill.cs`, `Room.cs`, `BillDto`, `IBillService`, `BillService` (GitNexus impact `Bill` = **CRITICAL**). Quan hệ tới `Room`/`Bill` cấu hình bằng `.WithMany()` **không đối số** (không thêm navigation collection).
3. Định danh C# 100% tiếng Anh; **không dùng `KTX`** trong identifier. XML docs + comment 100% tiếng Việt (theo phong cách `/// <summary>` của `Bill.cs`).
4. `Dormitory.Core` không `using` thư viện ngoài (không attribute EF/DataAnnotations — mọi cấu hình nằm trong `DormitoryDbContext`).
5. Mốc thời gian mặc định `DateTime.UtcNow`.
6. Không đổi signature/hành vi các method hiện có; khối seed mới không được làm thay đổi dữ liệu seed cũ.
7. Trước khi sửa `DormitoryDbContext`/`DataSeeder.SeedAsync`, chạy impact (bước 0) và ghi kết quả vào báo cáo.

## 3. Các bước thực hiện (Step-by-step)

**Bước 0 — Impact (bắt buộc)**
```bash
node .gitnexus/run.cjs impact "SeedAsync" --direction upstream --repo .
node .gitnexus/run.cjs impact "OnModelCreating" --direction upstream --repo .
```
(Kỳ vọng: `SeedAsync` MEDIUM, gọi từ `App.axaml.cs` và `tests/Dormitory.E2ETests/TestFixture.cs`. Nếu ra HIGH/CRITICAL → dừng, báo lại.)

**Bước 1 — Task 1: 4 tệp Core** theo Mục 3 spec. `UtilityType { Electricity = 1, Water = 2 }`.

**Bước 2 — Mapping EF** (cuối `OnModelCreating`, theo Mục 6.2):
```csharp
modelBuilder.Entity<UtilityTariff>(entity =>
{
    entity.HasKey(t => t.Id);
    entity.Property(t => t.Name).IsRequired().HasMaxLength(200);
    entity.Property(t => t.FlatRate).HasPrecision(18, 2);
    entity.HasIndex(t => t.Type).IsUnique()
        .HasFilter("\"IsActive\" = 1")
        .HasDatabaseName("IX_UtilityTariffs_Type_Active");
    entity.HasMany(t => t.Tiers).WithOne(x => x.UtilityTariff)
        .HasForeignKey(x => x.UtilityTariffId).OnDelete(DeleteBehavior.Cascade);
});
modelBuilder.Entity<TariffTier>(entity =>
{
    entity.HasKey(x => x.Id);
    entity.Property(x => x.FromUnit).HasPrecision(18, 2);
    entity.Property(x => x.ToUnit).HasPrecision(18, 2);
    entity.Property(x => x.UnitPrice).HasPrecision(18, 2);
    entity.HasIndex(x => new { x.UtilityTariffId, x.TierNumber }).IsUnique();
});
modelBuilder.Entity<UtilityMeterReading>(entity =>
{
    entity.HasKey(r => r.Id);
    entity.Property(r => r.OldElectricIndex).HasPrecision(18, 2);
    entity.Property(r => r.NewElectricIndex).HasPrecision(18, 2);
    entity.Property(r => r.OldWaterIndex).HasPrecision(18, 2);
    entity.Property(r => r.NewWaterIndex).HasPrecision(18, 2);
    entity.Property(r => r.AnomalyNotes).HasMaxLength(500);
    entity.Property(r => r.Note).HasMaxLength(500);
    entity.HasIndex(r => new { r.RoomId, r.Month, r.Year }).IsUnique();
    entity.HasIndex(r => new { r.Year, r.Month });
    entity.HasOne(r => r.Room).WithMany().HasForeignKey(r => r.RoomId).OnDelete(DeleteBehavior.Restrict);
    entity.HasOne(r => r.Bill).WithMany().HasForeignKey(r => r.BillId).OnDelete(DeleteBehavior.SetNull);
});
```
DbSet tên: `UtilityTariffs`, `TariffTiers`, `UtilityMeterReadings` (cả `DormitoryDbContext` dạng `=> Set<T>()` lẫn `IDormitoryDbContext`).

**Bước 3 — `DatabaseSchemaUpgrader`** (Mục 6.1):
- `public static class DatabaseSchemaUpgrader` với `public static async Task UpgradeAsync(DormitoryDbContext context)` và `public static string MakeIdempotent(string createScript)` (public để test thuần chuỗi — Infrastructure **không có** `InternalsVisibleTo`, không thêm).
- `MakeIdempotent`: Regex `RegexOptions.Multiline`, thay `^CREATE TABLE "` / `^CREATE INDEX "` / `^CREATE UNIQUE INDEX "` thành bản có `IF NOT EXISTS`. Định dạng script thực tế (đã kiểm chứng): mỗi lệnh bắt đầu đầu dòng, ví dụ `CREATE UNIQUE INDEX "IX_Bills_BillCode" ON "Bills" ("BillCode");`.
- `UpgradeAsync`: `GenerateCreateScript()` → `MakeIdempotent` → `BeginTransactionAsync` → `ExecuteSqlRawAsync(script)` → `CommitAsync`. (Microsoft.Data.Sqlite chạy được nhiều lệnh trong một command.)
- `DataSeeder.SeedAsync`: thêm `await DatabaseSchemaUpgrader.UpgradeAsync(context);` ngay sau dòng `EnsureCreatedAsync()`.

**Bước 4 — Seed biểu giá** (Mục 6.6): khối `if (!await context.UtilityTariffs.AnyAsync()) { ... }` ở **cuối** `SeedAsync` (độc lập với các khối seed khác để DB đã có dữ liệu vẫn nhận biểu giá). Đúng 3 biểu giá, 5 bậc điện:
`(0,100] 1901 · (100,200] 2289 · (200,400] 2894 · (400,700] 3456 · (700,null) 3844` — tức `FromUnit` = 0/100/200/400/700, `ToUnit` = 100/200/400/700/null, `TierNumber` 1..5. Chỉ biểu giá điện bậc thang và nước đồng giá 15000 có `IsActive = true`; "Điện đồng giá nội bộ" 3500 có `IsActive = false`. Tên biểu giá đúng như bảng 6.6.

> **Đã thay đổi ngày 25/12/2026:** điện đồng giá 3.500 đ/kWh là mặc định, bậc thang để sẵn nhưng tắt. Xem mục 6.6 của [spec-metering-tariffs.md](spec-metering-tariffs.md).

**Bước 5 — Unit tests** (xUnit + FluentAssertions, SQLite `DataSource=:memory:` + `EnsureCreated()` như `tests/Dormitory.UnitTests/Entities/VisitorAndAttendanceEntityTests.cs`):

`UtilityEntityTests` (≥ 8 test):
- `ElectricUsage`/`WaterUsage` đúng; trả 0 khi mới < cũ.
- `IsBilled` false khi `BillId` null, true khi có.
- Lưu/đọc `UtilityTariff` kèm `Tiers` (decimal giữ đúng giá trị, `ToUnit` null đọc lại null).
- Vi phạm unique `(RoomId, Month, Year)` → `DbUpdateException`.
- Hai biểu giá **cùng loại** cùng `IsActive = true` → `DbUpdateException`; cùng loại nhưng một cái tắt → lưu được.
- Xóa `UtilityTariff` → các `TariffTier` bị xóa theo.
- Xóa `Bill` đang gắn với bản ghi chỉ số → `BillId` thành null, bản ghi chỉ số vẫn còn (cần `PRAGMA foreign_keys` — EF SQLite bật mặc định; nếu context theo dõi entity, kiểm tra bằng context mới hoặc `ChangeTracker.Clear()`).
- Xóa `Room` có bản ghi chỉ số → bị chặn (Restrict).

`DatabaseSchemaUpgraderTests` (≥ 6 test):
- `MakeIdempotent` chèn `IF NOT EXISTS` cho cả 3 dạng lệnh, không động tới phần còn lại.
- **Mô phỏng DB v2.6.0:** `EnsureCreated()` → `DROP TABLE` `UtilityMeterReadings`, `TariffTiers`, `UtilityTariffs` → `UpgradeAsync` → 3 bảng tồn tại (`sqlite_master`) và CRUD EF trên cả 3 bảng chạy được.
- **Mô phỏng DB v2.5.0:** drop thêm `AttendanceRecords`, `VisitorLogs` → `UpgradeAsync` → tạo bù đủ.
- Chạy `UpgradeAsync` **2 lần** trên DB mới → không lỗi, dữ liệu sẵn có không mất.
- Index sau nâng cấp khớp DB tạo mới: so danh sách `name` trong `sqlite_master WHERE type='index'` của DB nâng cấp và DB `EnsureCreated` mới → bằng nhau.
- `DataSeeder.SeedAsync` trên DB đã drop bảng biểu giá → có đúng 3 biểu giá, 5 bậc điện đúng thứ tự/giá; chạy `SeedAsync` lần 2 → vẫn 3 (không nhân bản).

## 4. Bằng chứng hoàn thành (Evidence Required)

Dán nguyên văn vào báo cáo:
1. Kết quả Bước 0 (risk của từng symbol).
2. `dotnet build` — 0 error (ghi số warning mới nếu có).
3. `dotnet test --filter "FullyQualifiedName~UtilityEntity|FullyQualifiedName~DatabaseSchemaUpgrader"` — 100% Passed.
4. `dotnet test` toàn bộ — **0 Failed**, tổng ≥ 498 + số test mới (E2E 21/21 vẫn xanh).
5. `node .gitnexus/run.cjs detect-changes --scope all --repo .` — phải không `partial`/`truncated`; liệt kê symbol bị ảnh hưởng.
6. `git diff --stat` — chỉ chứa các tệp ở Mục 1.

**Không commit.** Để thay đổi ở working tree để Claude Code review. Báo cáo thêm mọi chỗ phải lệch khỏi ticket kèm lý do.
