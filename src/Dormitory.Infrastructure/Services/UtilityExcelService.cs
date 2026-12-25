using System.Globalization;
using ClosedXML.Excel;
using Dormitory.Application.Common;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Core.Entities;
using Dormitory.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Dormitory.Infrastructure.Services;

/// <summary>
/// Xuất tệp Excel mẫu ghi chỉ số và nhập chỉ số hàng loạt theo hai bước: xem trước (không ghi CSDL) → lưu
/// (spec Phase 11 mục 6.5)
/// </summary>
public class UtilityExcelService : IUtilityExcelService
{
    private const int ColRoomId = 1;
    private const int ColBuilding = 2;
    private const int ColRoomNumber = 3;
    private const int ColOldElectric = 4;
    private const int ColNewElectric = 5;
    private const int ColOldWater = 6;
    private const int ColNewWater = 7;
    private const int ColNote = 8;
    private const int ColumnCount = 8;

    private static readonly XLColor HeaderBackgroundColor = XLColor.FromArgb(0x00, 0x78, 0xD4);
    private static readonly XLColor ReadOnlyBackgroundColor = XLColor.FromArgb(0xE7, 0xE6, 0xE6);
    private static readonly CultureInfo VietnameseCulture = CultureInfo.GetCultureInfo("vi-VN");

    private readonly DormitoryDbContext _context;

    public UtilityExcelService(DormitoryDbContext context)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    // ===================== Xuất tệp mẫu =====================

    /// <inheritdoc />
    public async Task<byte[]> ExportMeterReadingTemplateAsync(int month, int year, string? building = null)
    {
        MeterReadingRules.ValidatePeriod(month, year);

        var roomQuery = _context.Rooms.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(building))
        {
            var buildingName = building.Trim();
            roomQuery = roomQuery.Where(r => r.Building == buildingName);
        }

        var rooms = (await roomQuery.ToListAsync())
            .OrderBy(r => r.Building, StringComparer.CurrentCulture)
            .ThenBy(r => r.RoomNumber, StringComparer.CurrentCulture)
            .ToList();

        var previous = await MeterReadingRules.LoadPreviousIndicesAsync(
            _context, month, year, rooms.Select(r => r.Id).ToList());

        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add(UtilityConstants.MeterReadingSheetName);

        for (var col = 0; col < ColumnCount; col++)
        {
            sheet.Cell(1, col + 1).Value = UtilityConstants.MeterReadingHeaders[col];
        }

        var header = sheet.Range(1, 1, 1, ColumnCount);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = HeaderBackgroundColor;
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var row = 2;
        foreach (var room in rooms)
        {
            sheet.Cell(row, ColRoomId).Value = room.Id;
            sheet.Cell(row, ColBuilding).Value = room.Building;
            sheet.Cell(row, ColRoomNumber).Value = room.RoomNumber;

            if (previous.TryGetValue(room.Id, out var index))
            {
                sheet.Cell(row, ColOldElectric).Value = index.ElectricIndex;
                sheet.Cell(row, ColOldWater).Value = index.WaterIndex;
            }

            row++;
        }

        var lastRow = Math.Max(row - 1, 1);
        if (rooms.Count > 0)
        {
            // Cột chỉ đọc theo quy ước (không khóa sheet): Mã phòng, Tòa, Phòng, Điện cũ, Nước cũ
            foreach (var col in new[] { ColRoomId, ColBuilding, ColRoomNumber, ColOldElectric, ColOldWater })
            {
                sheet.Range(2, col, lastRow, col).Style.Fill.BackgroundColor = ReadOnlyBackgroundColor;
            }

            sheet.Range(2, ColNewElectric, lastRow, ColNewElectric).CreateDataValidation().Decimal.EqualOrGreaterThan(0);
            sheet.Range(2, ColNewWater, lastRow, ColNewWater).CreateDataValidation().Decimal.EqualOrGreaterThan(0);
        }

        sheet.Range(1, 1, lastRow, ColumnCount).Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        sheet.Range(1, 1, lastRow, ColumnCount).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        sheet.Columns(ColBuilding, ColumnCount).AdjustToContents();
        sheet.Column(ColNote).Width = 40;
        sheet.Column(ColRoomId).Hide();
        sheet.SheetView.FreezeRows(1);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    // ===================== Xem trước =====================

    /// <inheritdoc />
    public async Task<MeterReadingImportPreview> PreviewImportAsync(Stream fileStream, string fileName, int month, int year)
    {
        ArgumentNullException.ThrowIfNull(fileStream);
        MeterReadingRules.ValidatePeriod(month, year);

        var preview = new MeterReadingImportPreview { Month = month, Year = year, FileName = fileName ?? string.Empty };

        if (!string.Equals(Path.GetExtension(fileName ?? string.Empty), ".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            preview.FileErrors.Add("Chỉ hỗ trợ tệp Excel có đuôi .xlsx.");
            return preview;
        }

        var buffer = await ReadWithLimitAsync(fileStream);
        if (buffer == null)
        {
            preview.FileErrors.Add($"Tệp vượt quá dung lượng cho phép ({UtilityConstants.MaxImportFileSizeBytes / (1024 * 1024)} MB).");
            return preview;
        }

        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(buffer);
        }
        catch (Exception)
        {
            preview.FileErrors.Add("Tệp không đúng định dạng Excel .xlsx.");
            return preview;
        }

        using (workbook)
        {
            if (!workbook.Worksheets.TryGetWorksheet(UtilityConstants.MeterReadingSheetName, out var sheet))
            {
                preview.FileErrors.Add($"Không tìm thấy sheet '{UtilityConstants.MeterReadingSheetName}' trong tệp.");
                return preview;
            }

            var headerErrors = ValidateHeaders(sheet);
            if (headerErrors.Count > 0)
            {
                preview.FileErrors.AddRange(headerErrors);
                return preview;
            }

            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 1;
            for (var rowNumber = 2; rowNumber <= lastRow; rowNumber++)
            {
                var parsed = ParseRow(sheet.Row(rowNumber), rowNumber);
                if (parsed != null)
                {
                    preview.Rows.Add(parsed);
                }
            }
        }

        await ValidateRowsAsync(preview.Rows, month, year);
        return preview;
    }

    // ===================== Lưu =====================

    /// <inheritdoc />
    public async Task<MeterReadingImportResult> CommitImportAsync(MeterReadingImportPreview preview)
    {
        ArgumentNullException.ThrowIfNull(preview);
        MeterReadingRules.ValidatePeriod(preview.Month, preview.Year);

        var result = new MeterReadingImportResult();
        if (preview.FileErrors.Count > 0)
        {
            result.Errors.AddRange(preview.FileErrors);
            return result;
        }

        result.Skipped = preview.Rows.Count(r => r.IsSkipped);
        foreach (var invalid in preview.Rows.Where(r => !r.IsSkipped && !r.IsValid))
        {
            result.Failed++;
            result.Errors.Add(RowMessage(invalid, string.Join(" ", invalid.Errors)));
        }

        var candidates = preview.Rows.Where(r => r.IsValid && !r.IsSkipped).ToList();
        if (candidates.Count == 0)
        {
            return result;
        }

        var month = preview.Month;
        var year = preview.Year;
        var roomIds = candidates.Where(r => r.RoomId.HasValue).Select(r => r.RoomId!.Value).Distinct().ToList();

        await using var transaction = await _context.Database.BeginTransactionAsync();

        var existingRoomIds = (await _context.Rooms.Where(r => roomIds.Contains(r.Id)).Select(r => r.Id).ToListAsync())
            .ToHashSet();
        var existingReadings = await _context.UtilityMeterReadings
            .Where(r => r.Month == month && r.Year == year && roomIds.Contains(r.RoomId))
            .ToDictionaryAsync(r => r.RoomId);

        // Context có thể đang theo dõi bản ghi cũ (giá trị cache): nạp lại từ CSDL để thấy BillId mới nhất
        foreach (var tracked in existingReadings.Values)
        {
            await _context.Entry(tracked).ReloadAsync();
        }

        var previous = await MeterReadingRules.LoadPreviousIndicesAsync(_context, month, year, roomIds);
        var history = await MeterReadingRules.LoadHistoryAsync(_context, roomIds, month, year);

        var seen = new HashSet<int>();
        var inserted = 0;
        var updated = 0;

        foreach (var row in candidates)
        {
            // Kiểm tra lại: dữ liệu có thể đã đổi từ lúc xem trước (ví dụ phòng vừa được lập hóa đơn)
            var error = RecheckRow(row, existingRoomIds, existingReadings, previous, seen);
            if (error != null)
            {
                result.Failed++;
                result.Errors.Add(RowMessage(row, error));
                continue;
            }

            var roomId = row.RoomId!.Value;
            seen.Add(roomId);

            var isNew = !existingReadings.TryGetValue(roomId, out var reading);
            reading ??= new UtilityMeterReading { RoomId = roomId, Month = month, Year = year };

            reading.OldElectricIndex = row.OldElectricIndex!.Value;
            reading.NewElectricIndex = row.NewElectricIndex!.Value;
            reading.OldWaterIndex = row.OldWaterIndex!.Value;
            reading.NewWaterIndex = row.NewWaterIndex!.Value;
            reading.Note = row.Note;
            reading.ReadingDate = DateTime.UtcNow;

            var anomaly = MeterReadingRules.EvaluateAnomaly(
                reading.ElectricUsage, reading.WaterUsage, history.GetValueOrDefault(roomId));
            reading.HasElectricAnomaly = anomaly.HasElectricAnomaly;
            reading.HasWaterAnomaly = anomaly.HasWaterAnomaly;
            reading.AnomalyNotes = anomaly.Notes;

            if (isNew)
            {
                _context.UtilityMeterReadings.Add(reading);
                inserted++;
            }
            else
            {
                reading.UpdatedAt = DateTime.UtcNow;
                updated++;
            }
        }

        await _context.SaveChangesAsync();
        await transaction.CommitAsync();

        result.Inserted = inserted;
        result.Updated = updated;
        return result;
    }

    // ===================== Hàm phụ trợ =====================

    /// <summary>
    /// Đọc toàn bộ luồng vào bộ nhớ; trả về null nếu vượt quá giới hạn dung lượng
    /// </summary>
    private static async Task<MemoryStream?> ReadWithLimitAsync(Stream source)
    {
        if (source.CanSeek && source.Length - source.Position > UtilityConstants.MaxImportFileSizeBytes)
        {
            return null;
        }

        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(chunk)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > UtilityConstants.MaxImportFileSizeBytes)
            {
                await buffer.DisposeAsync();
                return null;
            }
        }

        buffer.Position = 0;
        return buffer;
    }

    private static List<string> ValidateHeaders(IXLWorksheet sheet)
    {
        var errors = new List<string>();
        for (var col = 1; col <= ColumnCount; col++)
        {
            var expected = UtilityConstants.MeterReadingHeaders[col - 1];
            var actual = CellText(sheet.Cell(1, col)).Trim();
            if (!string.Equals(actual, expected, StringComparison.CurrentCultureIgnoreCase))
            {
                errors.Add($"Sai tiêu đề cột {ColumnLetter(col)}: cần '{expected}', tệp có '{actual}'.");
            }
        }

        return errors;
    }

    /// <summary>
    /// Đọc một dòng dữ liệu; trả về null nếu dòng trống hoàn toàn
    /// </summary>
    private static MeterReadingImportRow? ParseRow(IXLRow sheetRow, int rowNumber)
    {
        var isBlank = Enumerable.Range(1, ColumnCount).All(col => string.IsNullOrWhiteSpace(CellText(sheetRow.Cell(col))));
        if (isBlank)
        {
            return null;
        }

        var row = new MeterReadingImportRow
        {
            RowNumber = rowNumber,
            Building = CellText(sheetRow.Cell(ColBuilding)).Trim(),
            RoomNumber = CellText(sheetRow.Cell(ColRoomNumber)).Trim()
        };

        var roomIdCell = sheetRow.Cell(ColRoomId);
        if (!string.IsNullOrWhiteSpace(CellText(roomIdCell)))
        {
            if (TryReadNumber(roomIdCell, out var id) && id is > 0 && id == decimal.Truncate(id.Value) && id <= int.MaxValue)
            {
                row.RoomId = (int)id.Value;
            }
            else
            {
                row.Errors.Add("Mã phòng (cột A) không hợp lệ.");
            }
        }

        row.OldElectricIndex = ReadIndex(sheetRow.Cell(ColOldElectric), "Điện cũ", row.Errors);
        row.NewElectricIndex = ReadIndex(sheetRow.Cell(ColNewElectric), "Điện mới", row.Errors);
        row.OldWaterIndex = ReadIndex(sheetRow.Cell(ColOldWater), "Nước cũ", row.Errors);
        row.NewWaterIndex = ReadIndex(sheetRow.Cell(ColNewWater), "Nước mới", row.Errors);

        var note = CellText(sheetRow.Cell(ColNote)).Trim();
        row.Note = note.Length == 0 ? null : note;
        if (note.Length > UtilityConstants.MaxMeterReadingNoteLength)
        {
            row.Errors.Add($"Ghi chú không được vượt quá {UtilityConstants.MaxMeterReadingNoteLength} ký tự.");
        }

        return row;
    }

    /// <summary>
    /// Đọc ô chỉ số: trống → null; không phải số hoặc âm → ghi lỗi; làm tròn 2 chữ số thập phân
    /// </summary>
    private static decimal? ReadIndex(IXLCell cell, string columnName, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(CellText(cell)))
        {
            return null;
        }

        if (!TryReadNumber(cell, out var value) || value == null)
        {
            errors.Add($"{columnName} không phải là số.");
            return null;
        }

        if (value < 0)
        {
            errors.Add($"{columnName} không được âm.");
            return null;
        }

        return Math.Round(value.Value, 2, MidpointRounding.AwayFromZero);
    }

    private static bool TryReadNumber(IXLCell cell, out decimal? value)
    {
        value = null;
        if (cell.DataType == XLDataType.Number)
        {
            var number = cell.GetDouble();
            if (double.IsNaN(number) || double.IsInfinity(number) || Math.Abs(number) > 1e15)
            {
                return false;
            }

            value = (decimal)number;
            return true;
        }

        // Số lưu dạng chữ: không chấp nhận dấu phân cách hàng nghìn để tránh nhầm "12,5" thành 125;
        // thử dấu chấm thập phân trước, sau đó dấu phẩy thập phân kiểu Việt Nam
        const NumberStyles styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;
        var text = CellText(cell).Trim().Replace(" ", string.Empty);
        if (decimal.TryParse(text, styles, CultureInfo.InvariantCulture, out var invariant))
        {
            value = invariant;
            return true;
        }

        if (decimal.TryParse(text, styles, VietnameseCulture, out var vietnamese))
        {
            value = vietnamese;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Đối chiếu phòng, chỉ số cũ, trạng thái lập hóa đơn và đột biến cho các dòng đã đọc
    /// </summary>
    private async Task ValidateRowsAsync(List<MeterReadingImportRow> rows, int month, int year)
    {
        var rooms = await _context.Rooms.AsNoTracking().ToListAsync();
        var roomsById = rooms.ToDictionary(r => r.Id);
        var roomsByName = rooms
            .GroupBy(r => NameKey(r.Building, r.RoomNumber))
            .ToDictionary(g => g.Key, g => g.First());

        var previous = await MeterReadingRules.LoadPreviousIndicesAsync(_context, month, year);
        var existing = await _context.UtilityMeterReadings
            .AsNoTracking()
            .Where(r => r.Month == month && r.Year == year)
            .ToDictionaryAsync(r => r.RoomId);
        var history = await MeterReadingRules.LoadHistoryAsync(_context, rooms.Select(r => r.Id).ToList(), month, year);

        var firstRowByRoom = new Dictionary<int, int>();

        foreach (var row in rows)
        {
            // 1) Nhận diện phòng
            var room = ResolveRoom(row, roomsById, roomsByName);
            if (room != null)
            {
                row.RoomId = room.Id;
                row.Building = room.Building;
                row.RoomNumber = room.RoomNumber;
            }

            // 2) Phòng chưa ghi số kỳ này (cả hai chỉ số mới trống) → bỏ qua, không báo lỗi khác
            if (row.NewElectricIndex == null && row.NewWaterIndex == null &&
                !HasValueError(row, "Điện mới") && !HasValueError(row, "Nước mới"))
            {
                row.IsSkipped = true;
                row.Errors.Clear();
                continue;
            }

            if (room == null)
            {
                continue;
            }

            // 3) Phòng lặp trong tệp
            if (firstRowByRoom.TryGetValue(room.Id, out var firstRow))
            {
                row.Errors.Add($"Phòng đã xuất hiện ở dòng {firstRow}.");
            }
            else
            {
                firstRowByRoom[room.Id] = row.RowNumber;
            }

            if (row.NewElectricIndex == null && !HasValueError(row, "Điện mới"))
            {
                row.Errors.Add("Thiếu chỉ số điện mới.");
            }

            if (row.NewWaterIndex == null && !HasValueError(row, "Nước mới"))
            {
                row.Errors.Add("Thiếu chỉ số nước mới.");
            }

            // 4) Chỉ số cũ: ưu tiên giá trị hệ thống
            previous.TryGetValue(room.Id, out var systemIndex);
            row.SystemOldElectricIndex = systemIndex?.ElectricIndex;
            row.SystemOldWaterIndex = systemIndex?.WaterIndex;
            row.OldElectricIndex = ResolveOldIndex(row, "Điện", row.OldElectricIndex, systemIndex?.ElectricIndex, row.NewElectricIndex);
            row.OldWaterIndex = ResolveOldIndex(row, "Nước", row.OldWaterIndex, systemIndex?.WaterIndex, row.NewWaterIndex);

            // 5) Chỉ số mới phải ≥ chỉ số cũ
            if (row.NewElectricIndex.HasValue && row.OldElectricIndex.HasValue && row.NewElectricIndex < row.OldElectricIndex)
            {
                row.Errors.Add($"Điện mới ({FormatNumber(row.NewElectricIndex.Value)}) nhỏ hơn điện cũ ({FormatNumber(row.OldElectricIndex.Value)}).");
            }

            if (row.NewWaterIndex.HasValue && row.OldWaterIndex.HasValue && row.NewWaterIndex < row.OldWaterIndex)
            {
                row.Errors.Add($"Nước mới ({FormatNumber(row.NewWaterIndex.Value)}) nhỏ hơn nước cũ ({FormatNumber(row.OldWaterIndex.Value)}).");
            }

            // 6) Bản ghi kỳ này đã có
            if (existing.TryGetValue(room.Id, out var current))
            {
                if (current.BillId.HasValue)
                {
                    row.Errors.Add(MeterReadingService.AlreadyBilledMessage + ".");
                }
                else
                {
                    row.Warnings.Add("Sẽ ghi đè chỉ số đã ghi trước đó của kỳ này.");
                }
            }

            // 7) Cảnh báo đột biến
            if (row.IsValid && row.NewElectricIndex.HasValue && row.NewWaterIndex.HasValue)
            {
                var electricUsage = row.NewElectricIndex.Value - row.OldElectricIndex!.Value;
                var waterUsage = row.NewWaterIndex.Value - row.OldWaterIndex!.Value;
                var anomaly = MeterReadingRules.EvaluateAnomaly(electricUsage, waterUsage, history.GetValueOrDefault(room.Id));
                row.HasElectricAnomaly = anomaly.HasElectricAnomaly;
                row.HasWaterAnomaly = anomaly.HasWaterAnomaly;
                row.AnomalyNotes = anomaly.Notes;
            }
        }
    }

    private static Room? ResolveRoom(
        MeterReadingImportRow row, Dictionary<int, Room> roomsById, Dictionary<string, Room> roomsByName)
    {
        if (row.RoomId.HasValue)
        {
            if (!roomsById.TryGetValue(row.RoomId.Value, out var byId))
            {
                row.Errors.Add("Phòng không tồn tại.");
                return null;
            }

            var hasName = row.Building.Length > 0 || row.RoomNumber.Length > 0;
            if (hasName && NameKey(row.Building, row.RoomNumber) != NameKey(byId.Building, byId.RoomNumber))
            {
                row.Errors.Add($"Mã phòng không khớp Tòa/Phòng (hệ thống: {byId.Building} - {byId.RoomNumber}).");
                return null;
            }

            return byId;
        }

        if (HasValueError(row, "Mã phòng"))
        {
            return null;
        }

        if (roomsByName.TryGetValue(NameKey(row.Building, row.RoomNumber), out var byName))
        {
            return byName;
        }

        row.Errors.Add("Phòng không tồn tại.");
        return null;
    }

    private static decimal? ResolveOldIndex(
        MeterReadingImportRow row, string label, decimal? fileValue, decimal? systemValue, decimal? newValue)
    {
        if (systemValue is not { } value)
        {
            // Chưa có dữ liệu hệ thống → dùng giá trị trong tệp (trống = 0)
            if (fileValue == null && newValue > 0)
            {
                row.Warnings.Add($"{label} cũ trống và chưa có dữ liệu kỳ trước: tiêu thụ được tính từ chỉ số 0.");
            }

            return fileValue ?? 0;
        }

        if (fileValue.HasValue && fileValue.Value != value)
        {
            row.Warnings.Add(
                $"{label} cũ trong tệp ({FormatNumber(fileValue.Value)}) khác hệ thống ({FormatNumber(value)}), dùng giá trị hệ thống.");
        }

        return value;
    }

    private static string? RecheckRow(
        MeterReadingImportRow row,
        HashSet<int> existingRoomIds,
        Dictionary<int, UtilityMeterReading> existingReadings,
        Dictionary<int, PreviousMeterIndex> previous,
        HashSet<int> seen)
    {
        if (row.RoomId is not { } roomId || !existingRoomIds.Contains(roomId))
        {
            return "Phòng không tồn tại.";
        }

        if (seen.Contains(roomId))
        {
            return "Phòng xuất hiện nhiều lần trong tệp.";
        }

        if (row.OldElectricIndex is not { } oldElectric || row.NewElectricIndex is not { } newElectric ||
            row.OldWaterIndex is not { } oldWater || row.NewWaterIndex is not { } newWater)
        {
            return "Thiếu chỉ số.";
        }

        if (oldElectric < 0 || oldWater < 0 || newElectric < oldElectric || newWater < oldWater)
        {
            return "Chỉ số không hợp lệ.";
        }

        if (existingReadings.TryGetValue(roomId, out var current) && current.BillId.HasValue)
        {
            return MeterReadingService.AlreadyBilledMessage + ".";
        }

        // Chỉ số cũ của hệ thống có thể đã đổi sau khi xem trước (sửa / ghi thêm / xóa kỳ trước).
        // Lúc xem trước có nguồn hệ thống mà nay không còn → không suy lại được giá trị trong tệp, phải xem trước lại
        previous.TryGetValue(roomId, out var system);
        if (OldIndexChanged(row.SystemOldElectricIndex, system?.ElectricIndex, oldElectric) ||
            OldIndexChanged(row.SystemOldWaterIndex, system?.WaterIndex, oldWater))
        {
            return "Chỉ số cũ đã thay đổi từ lúc xem trước, hãy xem trước lại tệp.";
        }

        return null;
    }

    private static bool OldIndexChanged(decimal? systemAtPreview, decimal? systemNow, decimal usedValue) =>
        systemNow.HasValue ? systemNow.Value != usedValue : systemAtPreview.HasValue;

    private static bool HasValueError(MeterReadingImportRow row, string? columnName = null) =>
        row.Errors.Any(e => columnName == null || e.StartsWith(columnName, StringComparison.Ordinal));

    private static string NameKey(string building, string roomNumber) =>
        $"{building.Trim().ToUpperInvariant()}|{roomNumber.Trim().ToUpperInvariant()}";

    private static string RowMessage(MeterReadingImportRow row, string message)
    {
        var room = row.Building.Length > 0 || row.RoomNumber.Length > 0 ? $" ({row.Building} - {row.RoomNumber})" : string.Empty;
        return $"Dòng {row.RowNumber}{room}: {message}";
    }

    /// <summary>
    /// Nội dung ô dạng chuỗi (ô trống → chuỗi rỗng), không phụ thuộc kiểu dữ liệu của ô
    /// </summary>
    private static string CellText(IXLCell cell) =>
        cell.Value.IsBlank ? string.Empty : cell.Value.ToString(CultureInfo.InvariantCulture);

    private static string ColumnLetter(int col) => ((char)('A' + col - 1)).ToString();

    private static string FormatNumber(decimal value) => MeterReadingRules.FormatNumber(value);
}
