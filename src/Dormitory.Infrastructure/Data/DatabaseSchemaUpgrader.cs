using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Dormitory.Infrastructure.Data;

/// <summary>
/// Nâng cấp lược đồ CSDL SQLite đã tồn tại lên model EF Core hiện tại mà không dùng EF Migrations.
/// <para>
/// Dự án tạo CSDL bằng <c>EnsureCreated</c>, vốn bỏ qua hoàn toàn nếu file DB đã có sẵn, nên các bảng
/// của phiên bản mới sẽ không bao giờ xuất hiện trên DB cũ. Lớp này lấy script DDL do EF sinh ra,
/// chuyển mọi lệnh <c>CREATE TABLE/INDEX</c> sang dạng <c>IF NOT EXISTS</c> rồi thực thi, nhờ đó chỉ
/// tạo bù các bảng / index còn thiếu và an toàn khi chạy lặp lại nhiều lần.
/// </para>
/// <para>
/// Cột mới của bảng đã có không tự được thêm: phải khai báo trong <see cref="AddedBillColumns"/>.
/// </para>
/// </summary>
public static class DatabaseSchemaUpgrader
{
    private static readonly Regex CreateTablePattern =
        new(@"^CREATE TABLE """, RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex CreateIndexPattern =
        new(@"^CREATE (UNIQUE )?INDEX """, RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>
    /// Các cột thêm vào bảng <c>Bills</c> sau v2.6 (đều cho phép NULL; decimal và chuỗi đều lưu dạng TEXT trong SQLite)
    /// </summary>
    private static readonly string[] AddedBillColumns = { "ElectricAmount", "WaterAmount", "UtilityChargeDetails" };

    /// <summary>
    /// Tạo bù các cột, bảng và index còn thiếu so với model EF Core hiện tại (idempotent, chạy trong một transaction)
    /// </summary>
    public static async Task UpgradeAsync(DormitoryDbContext context)
    {
        var script = MakeIdempotent(context.Database.GenerateCreateScript());

        await using var transaction = await context.Database.BeginTransactionAsync();
        // Thêm cột trước: script bên dưới có thể tạo index trỏ vào cột mới
        await AddMissingBillColumnsAsync(context);
        await context.Database.ExecuteSqlRawAsync(script);
        await transaction.CommitAsync();
    }

    private static async Task AddMissingBillColumnsAsync(DormitoryDbContext context)
    {
        var existing = await context.Database
            .SqlQueryRaw<string>("SELECT name AS \"Value\" FROM pragma_table_info('Bills')")
            .ToListAsync();

        // Chưa có bảng Bills → script tạo bảng bên dưới đã gồm đủ cột
        if (existing.Count == 0) return;

        foreach (var column in AddedBillColumns.Except(existing, StringComparer.OrdinalIgnoreCase))
        {
            // Tên cột là hằng số nội bộ, không phải dữ liệu người dùng
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE \"Bills\" ADD COLUMN \"" + column + "\" TEXT NULL;");
        }
    }

    /// <summary>
    /// Chuyển script tạo CSDL của EF Core sang dạng chạy lặp lại an toàn bằng cách thêm <c>IF NOT EXISTS</c>
    /// cho các lệnh <c>CREATE TABLE</c>, <c>CREATE INDEX</c> và <c>CREATE UNIQUE INDEX</c>
    /// </summary>
    public static string MakeIdempotent(string createScript)
    {
        var result = CreateTablePattern.Replace(createScript, "CREATE TABLE IF NOT EXISTS \"");
        return CreateIndexPattern.Replace(result, "CREATE $1INDEX IF NOT EXISTS \"");
    }
}
