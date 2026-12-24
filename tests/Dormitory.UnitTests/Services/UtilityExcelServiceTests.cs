using ClosedXML.Excel;
using Dormitory.Application.Common;
using Dormitory.Application.DTOs;
using Dormitory.Core.Entities;
using Dormitory.Infrastructure.Data;
using Dormitory.Infrastructure.Services;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dormitory.UnitTests.Services;

/// <summary>
/// Kiểm thử xuất tệp mẫu và nhập chỉ số từ Excel hai bước (Phase 11 — Task 4)
/// </summary>
public class UtilityExcelServiceTests : IDisposable
{
    private const int Month = 11;
    private const int Year = 2026;

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<DormitoryDbContext> _options;
    private readonly DormitoryDbContext _context;
    private readonly UtilityExcelService _service;

    public UtilityExcelServiceTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();
        _options = new DbContextOptionsBuilder<DormitoryDbContext>().UseSqlite(_connection).Options;
        _context = new DormitoryDbContext(_options);
        _context.Database.EnsureCreated();
        _service = new UtilityExcelService(_context);
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    // ===================== Dữ liệu mẫu =====================

    private async Task<Room> AddRoomAsync(string number, string building = "Tòa A")
    {
        var room = new Room { RoomNumber = number, Building = building, Floor = 1, Capacity = 4, PricePerMonth = 500000 };
        _context.Rooms.Add(room);
        await _context.SaveChangesAsync();
        return room;
    }

    private async Task AddReadingAsync(int roomId, int month, decimal oldE, decimal newE, decimal oldW, decimal newW, int? billId = null)
    {
        _context.UtilityMeterReadings.Add(new UtilityMeterReading
        {
            RoomId = roomId, Month = month, Year = Year,
            OldElectricIndex = oldE, NewElectricIndex = newE, OldWaterIndex = oldW, NewWaterIndex = newW,
            BillId = billId
        });
        await _context.SaveChangesAsync();
    }

    private async Task<Bill> AddBillAsync(int roomId, int month, decimal newE, decimal newW)
    {
        var bill = new Bill
        {
            BillCode = $"HD-{Year}{month:00}-{roomId}", RoomId = roomId, Month = month, Year = Year,
            NewElectricIndex = newE, NewWaterIndex = newW, DueDate = new DateTime(Year, month, 10)
        };
        _context.Bills.Add(bill);
        await _context.SaveChangesAsync();
        return bill;
    }

    /// <summary>
    /// Tạo tệp Excel đúng cấu trúc; mỗi dòng là 8 giá trị cột A → H (null = ô trống)
    /// </summary>
    private static MemoryStream BuildWorkbook(params object?[][] rows) =>
        BuildWorkbook(UtilityConstants.MeterReadingSheetName, UtilityConstants.MeterReadingHeaders.ToArray(), rows);

    private static MemoryStream BuildWorkbook(string sheetName, string[] headers, params object?[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(sheetName);
        for (var c = 0; c < headers.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = headers[c];
        }

        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 2, c + 1).Value = rows[r][c] switch
                {
                    null => Blank.Value,
                    int i => i,
                    decimal d => d,
                    double db => db,
                    string s => s,
                    var other => other.ToString()
                };
            }
        }

        var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        return stream;
    }

    private Task<MeterReadingImportPreview> PreviewAsync(MemoryStream stream, string fileName = "KTX_ChiSo_T11_2026.xlsx") =>
        _service.PreviewImportAsync(stream, fileName, Month, Year);

    // ===================== Xuất tệp mẫu =====================

    [Fact]
    public async Task ExportTemplate_ShouldListRoomsWithPrefilledOldIndices()
    {
        var withReading = await AddRoomAsync("P102");
        var withBill = await AddRoomAsync("P101");
        var empty = await AddRoomAsync("P201", "Tòa B");
        await AddReadingAsync(withReading.Id, 10, 0, 120.5m, 0, 12);
        await AddBillAsync(withBill.Id, 10, 300, 30);

        var bytes = await _service.ExportMeterReadingTemplateAsync(Month, Year);

        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheet(UtilityConstants.MeterReadingSheetName);
        Enumerable.Range(1, 8).Select(c => sheet.Cell(1, c).GetString())
            .Should().Equal(UtilityConstants.MeterReadingHeaders);
        sheet.Column(1).IsHidden.Should().BeTrue();

        sheet.Cell(2, 3).GetString().Should().Be("P101");
        sheet.Cell(2, 1).GetValue<int>().Should().Be(withBill.Id);
        sheet.Cell(2, 4).GetValue<decimal>().Should().Be(300);
        sheet.Cell(3, 3).GetString().Should().Be("P102");
        sheet.Cell(3, 4).GetValue<decimal>().Should().Be(120.5m);
        sheet.Cell(3, 6).GetValue<decimal>().Should().Be(12);
        sheet.Cell(4, 2).GetString().Should().Be("Tòa B");
        sheet.Cell(4, 4).IsEmpty().Should().BeTrue();
        sheet.Cell(4, 1).GetValue<int>().Should().Be(empty.Id);
        sheet.Cell(2, 5).IsEmpty().Should().BeTrue();
    }

    [Fact]
    public async Task ExportTemplate_FilteredByBuilding_ShouldOnlyContainThatBuilding()
    {
        await AddRoomAsync("P101", "Tòa A");
        await AddRoomAsync("P101", "Tòa B");

        var bytes = await _service.ExportMeterReadingTemplateAsync(Month, Year, "Tòa B");

        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheet(UtilityConstants.MeterReadingSheetName);
        sheet.LastRowUsed()!.RowNumber().Should().Be(2);
        sheet.Cell(2, 2).GetString().Should().Be("Tòa B");
    }

    [Fact]
    public async Task ExportedTemplate_FilledIn_ShouldRoundTripThroughPreview()
    {
        var room = await AddRoomAsync("P101");
        await AddReadingAsync(room.Id, 10, 0, 100, 0, 10);

        var bytes = await _service.ExportMeterReadingTemplateAsync(Month, Year);
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = workbook.Worksheet(UtilityConstants.MeterReadingSheetName);
        sheet.Cell(2, 5).Value = 140;
        sheet.Cell(2, 7).Value = 14;
        var filled = new MemoryStream();
        workbook.SaveAs(filled);
        filled.Position = 0;

        var preview = await PreviewAsync(filled);

        preview.FileErrors.Should().BeEmpty();
        var row = preview.Rows.Should().ContainSingle().Subject;
        row.IsValid.Should().BeTrue();
        row.RoomId.Should().Be(room.Id);
        row.OldElectricIndex.Should().Be(100);
        row.NewElectricIndex.Should().Be(140);
        preview.CanCommit.Should().BeTrue();
    }

    [Fact]
    public void TemplateFileName_ShouldFollowConvention()
    {
        UtilityConstants.GetMeterReadingTemplateFileName(3, 2027).Should().Be("KTX_ChiSo_T03_2027.xlsx");
    }

    // ===================== Kiểm tra tệp =====================

    [Theory]
    [InlineData("chiso.xls")]
    [InlineData("chiso.csv")]
    [InlineData("chiso")]
    public async Task Preview_WrongExtension_ShouldReturnFileError(string fileName)
    {
        var preview = await PreviewAsync(BuildWorkbook(), fileName);

        preview.FileErrors.Should().ContainSingle().Which.Should().Contain(".xlsx");
        preview.CanCommit.Should().BeFalse();
    }

    [Fact]
    public async Task Preview_UpperCaseExtension_ShouldBeAccepted()
    {
        var preview = await PreviewAsync(BuildWorkbook(), "CHISO.XLSX");

        preview.FileErrors.Should().BeEmpty();
    }

    [Fact]
    public async Task Preview_NotAnExcelFile_ShouldReturnFormatError()
    {
        var garbage = new MemoryStream("đây không phải tệp excel"u8.ToArray());

        var preview = await PreviewAsync(garbage);

        preview.FileErrors.Should().ContainSingle().Which.Should().Be("Tệp không đúng định dạng Excel .xlsx.");
    }

    [Fact]
    public async Task Preview_FileOverFiveMegabytes_ShouldBeRejected()
    {
        var big = new MemoryStream(new byte[UtilityConstants.MaxImportFileSizeBytes + 1]);

        var preview = await PreviewAsync(big);

        preview.FileErrors.Should().ContainSingle().Which.Should().Contain("5 MB");
    }

    [Fact]
    public async Task Preview_MissingSheet_ShouldReturnFileError()
    {
        var stream = BuildWorkbook("Sheet1", UtilityConstants.MeterReadingHeaders.ToArray());

        var preview = await PreviewAsync(stream);

        preview.FileErrors.Should().ContainSingle().Which.Should().Contain("'ChiSo'");
    }

    [Fact]
    public async Task Preview_WrongHeader_ShouldReturnFileError()
    {
        var headers = UtilityConstants.MeterReadingHeaders.ToArray();
        headers[4] = "Điện tháng này";

        var preview = await PreviewAsync(BuildWorkbook(UtilityConstants.MeterReadingSheetName, headers));

        preview.FileErrors.Should().ContainSingle().Which.Should().Contain("cột E");
    }

    // ===================== Kiểm tra dòng =====================

    [Fact]
    public async Task Preview_BothNewIndicesBlank_ShouldSkipRow()
    {
        var room = await AddRoomAsync("P101");

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 0, null, 0, null, null }));

        var row = preview.Rows.Single();
        row.IsSkipped.Should().BeTrue();
        row.IsValid.Should().BeTrue();
        preview.CanCommit.Should().BeFalse();
    }

    [Fact]
    public async Task Preview_FullyBlankRows_ShouldBeIgnored()
    {
        var room = await AddRoomAsync("P101");

        var preview = await PreviewAsync(BuildWorkbook(
            new object?[] { null, null, null, null, null, null, null, null },
            new object?[] { room.Id, "Tòa A", "P101", 0, 10, 0, 1, null }));

        preview.Rows.Should().ContainSingle().Which.RowNumber.Should().Be(3);
    }

    [Fact]
    public async Task Preview_OnlyOneNewIndex_ShouldBeError()
    {
        var room = await AddRoomAsync("P101");

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 0, 10, 0, null, null }));

        preview.Rows.Single().Errors.Should().ContainSingle().Which.Should().Be("Thiếu chỉ số nước mới.");
    }

    [Fact]
    public async Task Preview_NonNumericAndNegativeValues_ShouldBeErrors()
    {
        var room = await AddRoomAsync("P101");

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 0, "abc", 0, -3, null }));

        preview.Rows.Single().Errors.Should().Contain("Điện mới không phải là số.").And.Contain("Nước mới không được âm.");
        preview.Rows.Single().IsSkipped.Should().BeFalse();
    }

    [Fact]
    public async Task Preview_NumbersStoredAsText_ShouldBeParsedAndRounded()
    {
        var room = await AddRoomAsync("P101");

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", "0", "12,345", "0", "3.5", null }));

        var row = preview.Rows.Single();
        row.IsValid.Should().BeTrue();
        row.NewElectricIndex.Should().Be(12.35m);
        row.NewWaterIndex.Should().Be(3.5m);
    }

    [Fact]
    public async Task Preview_NewLowerThanOld_ShouldBeError()
    {
        var room = await AddRoomAsync("P101");

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 100, 90, 0, 5, null }));

        preview.Rows.Single().Errors.Should().ContainSingle().Which.Should().Be("Điện mới (90) nhỏ hơn điện cũ (100).");
    }

    [Fact]
    public async Task Preview_UnknownRoom_ShouldBeError()
    {
        var preview = await PreviewAsync(BuildWorkbook(
            new object?[] { 999, "Tòa A", "P101", 0, 10, 0, 1, null },
            new object?[] { null, "Tòa Z", "P999", 0, 10, 0, 1, null }));

        preview.Rows.Should().HaveCount(2).And.OnlyContain(r => r.Errors.Contains("Phòng không tồn tại."));
    }

    [Fact]
    public async Task Preview_RoomIdNotMatchingName_ShouldBeError()
    {
        var a = await AddRoomAsync("P101", "Tòa A");
        await AddRoomAsync("P101", "Tòa B");

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { a.Id, "Tòa B", "P101", 0, 10, 0, 1, null }));

        preview.Rows.Single().Errors.Should().ContainSingle().Which.Should().Contain("không khớp");
    }

    [Fact]
    public async Task Preview_BlankRoomId_ShouldMatchByBuildingAndRoomIgnoringCase()
    {
        await AddRoomAsync("P101", "Tòa A");
        var b = await AddRoomAsync("P101", "Tòa B");

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { null, "  tòa b ", "p101", 0, 10, 0, 1, null }));

        var row = preview.Rows.Single();
        row.IsValid.Should().BeTrue();
        row.RoomId.Should().Be(b.Id);
        row.Building.Should().Be("Tòa B");
        row.RoomNumber.Should().Be("P101");
    }

    [Fact]
    public async Task Preview_DuplicateRoom_ShouldFlagLaterRowsOnly()
    {
        var room = await AddRoomAsync("P101");

        var preview = await PreviewAsync(BuildWorkbook(
            new object?[] { room.Id, "Tòa A", "P101", 0, 10, 0, 1, null },
            new object?[] { null, "Tòa A", "P101", 0, 20, 0, 2, null }));

        preview.Rows[0].IsValid.Should().BeTrue();
        preview.Rows[1].Errors.Should().ContainSingle().Which.Should().Be("Phòng đã xuất hiện ở dòng 2.");
    }

    [Fact]
    public async Task Preview_OldIndexDiffersFromSystem_ShouldUseSystemValueWithWarning()
    {
        var room = await AddRoomAsync("P101");
        await AddReadingAsync(room.Id, 10, 0, 100, 0, 10);

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 95, 130, 10, 13, null }));

        var row = preview.Rows.Single();
        row.IsValid.Should().BeTrue();
        row.OldElectricIndex.Should().Be(100);
        row.Warnings.Should().ContainSingle()
            .Which.Should().Be("Điện cũ trong tệp (95) khác hệ thống (100), dùng giá trị hệ thống.");
    }

    [Fact]
    public async Task Preview_NoSystemHistory_ShouldUseFileOldIndexOrZero()
    {
        var r1 = await AddRoomAsync("P101");
        var r2 = await AddRoomAsync("P102");

        var preview = await PreviewAsync(BuildWorkbook(
            new object?[] { r1.Id, "Tòa A", "P101", 500, 520, 40, 42, null },
            new object?[] { r2.Id, "Tòa A", "P102", null, 30, null, 3, null }));

        preview.Rows[0].OldElectricIndex.Should().Be(500);
        preview.Rows[0].Warnings.Should().BeEmpty();
        preview.Rows[1].OldElectricIndex.Should().Be(0);
        preview.Rows[1].OldWaterIndex.Should().Be(0);
    }

    [Fact]
    public async Task Preview_ExistingUnbilledReading_ShouldWarnOverwrite()
    {
        var room = await AddRoomAsync("P101");
        await AddReadingAsync(room.Id, Month, 0, 50, 0, 5);

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 0, 60, 0, 6, null }));

        preview.Rows.Single().Warnings.Should().Contain(w => w.Contains("ghi đè"));
        preview.Rows.Single().IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task Preview_BilledPeriod_ShouldBeError()
    {
        var room = await AddRoomAsync("P101");
        var bill = await AddBillAsync(room.Id, Month, 50, 5);
        await AddReadingAsync(room.Id, Month, 0, 50, 0, 5, bill.Id);

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 0, 60, 0, 6, null }));

        preview.Rows.Single().Errors.Should().Contain("Phòng đã được lập hóa đơn kỳ này.");
    }

    [Fact]
    public async Task Preview_Spike_ShouldFlagAnomaly()
    {
        var room = await AddRoomAsync("P101");
        await AddReadingAsync(room.Id, 10, 0, 100, 0, 10);

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 100, 400, 10, 20, null }));

        var row = preview.Rows.Single();
        row.HasElectricAnomaly.Should().BeTrue();
        row.HasWaterAnomaly.Should().BeFalse();
        row.AnomalyNotes.Should().StartWith("Điện: 300 kWh, gấp 3,0 lần");
    }

    [Fact]
    public async Task Preview_ShouldNotWriteToDatabase()
    {
        var room = await AddRoomAsync("P101");

        await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 0, 10, 0, 1, null }));

        (await _context.UtilityMeterReadings.CountAsync()).Should().Be(0);
    }

    // ===================== Lưu =====================

    [Fact]
    public async Task Commit_ShouldInsertUpdateSkipAndCountFailures()
    {
        var newRoom = await AddRoomAsync("P101");
        var existingRoom = await AddRoomAsync("P102");
        var skippedRoom = await AddRoomAsync("P103");
        await AddReadingAsync(existingRoom.Id, Month, 0, 50, 0, 5);

        var preview = await PreviewAsync(BuildWorkbook(
            new object?[] { newRoom.Id, "Tòa A", "P101", 0, 10, 0, 1, "Ghi chú A" },
            new object?[] { existingRoom.Id, "Tòa A", "P102", 0, 70, 0, 7, null },
            new object?[] { skippedRoom.Id, "Tòa A", "P103", 0, null, 0, null, null },
            new object?[] { null, "Tòa Z", "P999", 0, 10, 0, 1, null }));

        var result = await _service.CommitImportAsync(preview);

        result.Inserted.Should().Be(1);
        result.Updated.Should().Be(1);
        result.Skipped.Should().Be(1);
        result.Failed.Should().Be(1);
        result.Errors.Should().ContainSingle().Which.Should().StartWith("Dòng 5 (Tòa Z - P999):");

        using var fresh = new DormitoryDbContext(_options);
        var saved = await fresh.UtilityMeterReadings.OrderBy(r => r.RoomId).ToListAsync();
        saved.Should().HaveCount(2);
        saved[0].Note.Should().Be("Ghi chú A");
        saved[0].NewElectricIndex.Should().Be(10);
        saved[1].NewElectricIndex.Should().Be(70);
        saved[1].UpdatedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task Commit_RoomBilledAfterPreview_ShouldRejectThatRowAndSaveOthers()
    {
        var r1 = await AddRoomAsync("P101");
        var r2 = await AddRoomAsync("P102");
        await AddReadingAsync(r1.Id, Month, 0, 5, 0, 1);

        var preview = await PreviewAsync(BuildWorkbook(
            new object?[] { r1.Id, "Tòa A", "P101", 0, 10, 0, 1, null },
            new object?[] { r2.Id, "Tòa A", "P102", 0, 20, 0, 2, null }));

        // Giữa lúc xem trước và lưu, phòng P101 được lập hóa đơn
        var bill = await AddBillAsync(r1.Id, Month, 5, 1);
        var reading = await _context.UtilityMeterReadings.SingleAsync(r => r.RoomId == r1.Id);
        reading.BillId = bill.Id;
        await _context.SaveChangesAsync();

        var result = await _service.CommitImportAsync(preview);

        result.Inserted.Should().Be(1);
        result.Updated.Should().Be(0);
        result.Failed.Should().Be(1);
        result.Errors.Single().Should().Contain("đã được lập hóa đơn");
        using var fresh = new DormitoryDbContext(_options);
        (await fresh.UtilityMeterReadings.SingleAsync(r => r.RoomId == r1.Id)).NewElectricIndex.Should().Be(5);
    }

    [Fact]
    public async Task Commit_ShouldStoreAnomalyFlags()
    {
        var room = await AddRoomAsync("P101");
        await AddReadingAsync(room.Id, 10, 0, 100, 0, 10);

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 100, 400, 10, 20, null }));
        await _service.CommitImportAsync(preview);

        using var fresh = new DormitoryDbContext(_options);
        var saved = await fresh.UtilityMeterReadings.SingleAsync(r => r.Month == Month);
        saved.HasElectricAnomaly.Should().BeTrue();
        saved.AnomalyNotes.Should().Contain("300 kWh");
    }

    [Fact]
    public async Task Commit_PreviewWithFileErrors_ShouldSaveNothing()
    {
        var preview = new MeterReadingImportPreview { Month = Month, Year = Year, FileErrors = { "Tệp lỗi" } };

        var result = await _service.CommitImportAsync(preview);

        result.Errors.Should().Equal("Tệp lỗi");
        result.Inserted.Should().Be(0);
        (await _context.UtilityMeterReadings.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Commit_TamperedRowWithNewBelowOld_ShouldBeRejected()
    {
        var room = await AddRoomAsync("P101");
        var preview = new MeterReadingImportPreview
        {
            Month = Month, Year = Year,
            Rows =
            {
                new MeterReadingImportRow
                {
                    RowNumber = 2, RoomId = room.Id, Building = "Tòa A", RoomNumber = "P101",
                    OldElectricIndex = 50, NewElectricIndex = 10, OldWaterIndex = 0, NewWaterIndex = 1
                }
            }
        };

        var result = await _service.CommitImportAsync(preview);

        result.Failed.Should().Be(1);
        (await _context.UtilityMeterReadings.CountAsync()).Should().Be(0);
    }
    // ===================== Kiểm tra lại khi lưu (góp ý Codex review PR #2) =====================

    [Fact]
    public async Task Commit_PreviousIndexChangedAfterPreview_ShouldRejectRow()
    {
        var room = await AddRoomAsync("P101");
        await AddReadingAsync(room.Id, 10, 0, 100, 0, 10);

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 100, 150, 10, 15, null }));
        preview.Rows.Single().IsValid.Should().BeTrue();

        // Sau khi xem trước, chỉ số tháng 10 được sửa: chỉ số cũ của tháng 11 đổi từ 100 thành 140
        using (var other = new DormitoryDbContext(_options))
        {
            var october = await other.UtilityMeterReadings.SingleAsync(r => r.Month == 10);
            october.NewElectricIndex = 140;
            await other.SaveChangesAsync();
        }

        var result = await _service.CommitImportAsync(preview);

        result.Inserted.Should().Be(0);
        result.Failed.Should().Be(1);
        result.Errors.Single().Should().Contain("Chỉ số cũ đã thay đổi");
        (await new DormitoryDbContext(_options).UtilityMeterReadings.CountAsync(r => r.Month == Month)).Should().Be(0);
    }

    [Fact]
    public async Task Commit_HistoryAddedAfterPreview_ShouldRejectRowWhoseOldIndexCameFromFile()
    {
        var room = await AddRoomAsync("P101");
        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 0, 50, 0, 5, null }));

        // Sau khi xem trước, kỳ trước mới được ghi với chỉ số cuối 80 (> chỉ số mới trong tệp)
        using (var other = new DormitoryDbContext(_options))
        {
            other.UtilityMeterReadings.Add(new UtilityMeterReading
            {
                RoomId = room.Id, Month = 10, Year = Year, NewElectricIndex = 80, NewWaterIndex = 8
            });
            await other.SaveChangesAsync();
        }

        var result = await _service.CommitImportAsync(preview);

        result.Failed.Should().Be(1);
        result.Errors.Single().Should().Contain("Chỉ số cũ đã thay đổi");
    }

    [Fact]
    public async Task Commit_ReadingBilledByAnotherContextWhileTracked_ShouldRejectAndKeepData()
    {
        var room = await AddRoomAsync("P101");
        await AddReadingAsync(room.Id, Month, 0, 5, 0, 1);
        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 0, 10, 0, 1, null }));
        _ = await _context.UtilityMeterReadings.SingleAsync(); // _context đang theo dõi bản ghi chưa lập hóa đơn

        using (var other = new DormitoryDbContext(_options))
        {
            var bill = new Bill
            {
                BillCode = "HD-202611-P101", RoomId = room.Id, Month = Month, Year = Year,
                NewElectricIndex = 5, NewWaterIndex = 1, DueDate = new DateTime(Year, Month, 10)
            };
            other.Bills.Add(bill);
            await other.SaveChangesAsync();
            var reading = await other.UtilityMeterReadings.SingleAsync();
            reading.BillId = bill.Id;
            await other.SaveChangesAsync();
        }

        var result = await _service.CommitImportAsync(preview);

        result.Failed.Should().Be(1);
        result.Errors.Single().Should().Contain("đã được lập hóa đơn");
        using var fresh = new DormitoryDbContext(_options);
        (await fresh.UtilityMeterReadings.SingleAsync()).NewElectricIndex.Should().Be(5);
    }
    [Fact]
    public async Task Commit_HistoryDeletedAfterPreview_ShouldRejectRow()
    {
        var room = await AddRoomAsync("P101");
        await AddReadingAsync(room.Id, 10, 0, 100, 0, 10);
        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 0, 150, 0, 15, null }));
        preview.Rows.Single().OldElectricIndex.Should().Be(100);
        preview.Rows.Single().SystemOldElectricIndex.Should().Be(100);

        // Sau khi xem trước, bản ghi lịch sử duy nhất bị xóa (không có hóa đơn dự phòng) → nguồn về None
        using (var other = new DormitoryDbContext(_options))
        {
            other.UtilityMeterReadings.Remove(await other.UtilityMeterReadings.SingleAsync());
            await other.SaveChangesAsync();
        }

        var result = await _service.CommitImportAsync(preview);

        result.Failed.Should().Be(1);
        result.Errors.Single().Should().Contain("Chỉ số cũ đã thay đổi");
        (await new DormitoryDbContext(_options).UtilityMeterReadings.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ImportAndTemplate_OnlyWaterHasSystemIndex_ShouldKeepElectricValueFromFile()
    {
        // Hóa đơn kỳ trước chỉ có chỉ số nước: điện chưa có dữ liệu hệ thống nên không được ép về 0
        var room = await AddRoomAsync("P101");
        await AddBillAsync(room.Id, 10, 0, 10);

        using (var workbook = new XLWorkbook(new MemoryStream(await _service.ExportMeterReadingTemplateAsync(Month, Year))))
        {
            var sheet = workbook.Worksheets.First();
            sheet.Cell(2, 4).IsEmpty().Should().BeTrue();
            sheet.Cell(2, 6).GetValue<decimal>().Should().Be(10);
        }

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", 1200, 1250, 10, 15, null }));
        preview.Rows.Single().OldElectricIndex.Should().Be(1200);
        var result = await _service.CommitImportAsync(preview);

        result.Errors.Should().BeEmpty();
        result.Inserted.Should().Be(1);
        using var fresh = new DormitoryDbContext(_options);
        (await fresh.UtilityMeterReadings.SingleAsync()).ElectricUsage.Should().Be(50);
    }

    [Fact]
    public async Task Preview_NoHistoryAndBlankOldIndex_ShouldWarnThatUsageStartsFromZero()
    {
        var room = await AddRoomAsync("P101");

        var preview = await PreviewAsync(BuildWorkbook(new object?[] { room.Id, "Tòa A", "P101", null, 1250, 10, 15, null }));

        var row = preview.Rows.Single();
        row.IsValid.Should().BeTrue();
        row.Warnings.Should().ContainSingle().Which.Should().StartWith("Điện cũ trống");
    }
}
