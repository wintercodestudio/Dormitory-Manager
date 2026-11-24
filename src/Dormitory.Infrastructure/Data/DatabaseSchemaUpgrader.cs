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
/// Giới hạn: không thêm cột mới vào bảng đã có. Khi bổ sung cột cho bảng cũ phải viết thêm lệnh
/// <c>ALTER TABLE ... ADD COLUMN</c> có kiểm tra <c>PRAGMA table_info</c> trước.
/// </para>
/// </summary>
public static class DatabaseSchemaUpgrader
{
    private static readonly Regex CreateTablePattern =
        new(@"^CREATE TABLE """, RegexOptions.Multiline | RegexOptions.CultureInvariant);

    private static readonly Regex CreateIndexPattern =
        new(@"^CREATE (UNIQUE )?INDEX """, RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>
    /// Tạo bù các bảng và index còn thiếu so với model EF Core hiện tại (idempotent, chạy trong một transaction)
    /// </summary>
    public static async Task UpgradeAsync(DormitoryDbContext context)
    {
        var script = MakeIdempotent(context.Database.GenerateCreateScript());

        await using var transaction = await context.Database.BeginTransactionAsync();
        await context.Database.ExecuteSqlRawAsync(script);
        await transaction.CommitAsync();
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
