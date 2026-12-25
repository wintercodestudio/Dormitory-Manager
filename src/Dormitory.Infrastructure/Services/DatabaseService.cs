using System.Globalization;
using Dormitory.Application.DTOs;
using Dormitory.Application.Interfaces;
using Dormitory.Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Dormitory.Infrastructure.Services;

/// <summary>
/// Dịch vụ hạ tầng quản trị cơ sở dữ liệu SQLite: sao lưu (backup), phục hồi (restore), kiểm tra toàn vẹn và thông tin CSDL
/// </summary>
public class DatabaseService : IDatabaseService
{
    private readonly IDormitoryDbContext _context;
    private readonly IConfiguration? _configuration;
    private readonly string? _customDbPath;

    public DatabaseService(
        IDormitoryDbContext context,
        IConfiguration? configuration = null,
        string? customDbPath = null)
    {
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _configuration = configuration;
        _customDbPath = customDbPath;
    }

    /// <summary>
    /// Hàm khởi tạo hỗ trợ truyền trực tiếp đường dẫn file CSDL vật lý (thường dùng trong Unit Test)
    /// </summary>
    public DatabaseService(IDormitoryDbContext context, string customDbPath)
        : this(context, null, customDbPath)
    {
    }

    /// <summary>
    /// Lấy đường dẫn tệp tin CSDL SQLite vật lý thực tế trên đĩa cứng
    /// </summary>
    public string GetDatabaseFilePath()
    {
        // 1. Ưu tiên đường dẫn tùy chỉnh được cấu hình trực tiếp
        if (!string.IsNullOrWhiteSpace(_customDbPath))
        {
            return DatabasePathResolver.ResolveDatabasePath(_customDbPath);
        }

        // 2. Lấy chuỗi kết nối từ IConfiguration nếu có (ưu tiên DormitoryDb)
        string? connStr = _configuration?.GetConnectionString("DormitoryDb")
            ?? _configuration?.GetConnectionString("DefaultConnection")
            ?? _configuration?["ConnectionStrings:DormitoryDb"]
            ?? _configuration?["ConnectionStrings:DefaultConnection"]
            ?? _configuration?["Database:ConnectionString"];

        // 3. Nếu chưa có, thử lấy từ DbContext
        if (string.IsNullOrWhiteSpace(connStr) && _context is DbContext dbContext)
        {
            connStr = dbContext.Database.GetConnectionString();
        }

        // 4. Giải quyết đường dẫn tuyệt đối an toàn qua DatabasePathResolver
        return DatabasePathResolver.ResolveDatabasePathFromConnectionString(connStr);
    }

    /// <summary>
    /// Kiểm tra tính toàn vẹn (integrity check) của tệp tin CSDL SQLite
    /// </summary>
    public async Task<bool> VerifyDatabaseIntegrityAsync(string dbFilePath)
    {
        if (string.IsNullOrWhiteSpace(dbFilePath) || !File.Exists(dbFilePath))
        {
            return false;
        }

        try
        {
            var connStr = new SqliteConnectionStringBuilder
            {
                DataSource = dbFilePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            using var connection = new SqliteConnection(connStr);
            await connection.OpenAsync();

            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA integrity_check;";
            var result = await command.ExecuteScalarAsync();

            return result != null && string.Equals(result.ToString()?.Trim(), "ok", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Tạo bản snapshot sao lưu an toàn của cơ sở dữ liệu SQLite thành mảng byte
    /// </summary>
    public async Task<byte[]> BackupDatabaseAsync()
    {
        var dbPath = GetDatabaseFilePath();

        // Tạo đường dẫn file snapshot tạm thời
        var tempSnapshotPath = Path.Combine(Path.GetTempPath(), $"dormitory_backup_{Guid.NewGuid():N}.db");

        try
        {
            // Nếu file DB vật lý tồn tại, ưu tiên dùng lệnh VACUUM INTO để tạo snapshot online nhất quán
            if (File.Exists(dbPath))
            {
                using (var connection = new SqliteConnection($"Data Source={dbPath};"))
                {
                    await connection.OpenAsync();

                    // Đồng bộ WAL log vào file chính trước khi snapshot
                    using (var walCmd = connection.CreateCommand())
                    {
                        walCmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                        try { await walCmd.ExecuteNonQueryAsync(); } catch { }
                    }

                    using var vacuumCmd = connection.CreateCommand();
                    var escapedPath = tempSnapshotPath.Replace("'", "''");
                    vacuumCmd.CommandText = $"VACUUM INTO '{escapedPath}';";
                    await vacuumCmd.ExecuteNonQueryAsync();
                }

                if (File.Exists(tempSnapshotPath))
                {
                    return await File.ReadAllBytesAsync(tempSnapshotPath);
                }
            }

            // Fallback: nếu VACUUM INTO không khả dụng hoặc file snapshot chưa được tạo, đọc file trực tiếp an toàn
            if (File.Exists(dbPath))
            {
                using var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var ms = new MemoryStream();
                await fs.CopyToAsync(ms);
                return ms.ToArray();
            }

            throw new FileNotFoundException($"Không tìm thấy tệp tin cơ sở dữ liệu tại '{dbPath}' để sao lưu.");
        }
        finally
        {
            // Dọn dẹp tệp snapshot tạm thời
            if (File.Exists(tempSnapshotPath))
            {
                try { File.Delete(tempSnapshotPath); } catch { }
            }
        }
    }

    /// <summary>
    /// Phục hồi cơ sở dữ liệu từ mảng byte đã sao lưu, có kiểm tra toàn vẹn trước khi ghi đè
    /// </summary>
    public async Task<bool> RestoreDatabaseAsync(byte[] backupBytes)
    {
        if (backupBytes == null || backupBytes.Length == 0)
        {
            return false;
        }

        var tempRestorePath = Path.Combine(Path.GetTempPath(), $"dormitory_restore_{Guid.NewGuid():N}.db");

        try
        {
            // 1. Ghi dữ liệu sao lưu ra file tạm
            await File.WriteAllBytesAsync(tempRestorePath, backupBytes);

            // 2. Kiểm tra tính toàn vẹn của file tạm trước khi phục hồi
            bool isIntegrityOk = await VerifyDatabaseIntegrityAsync(tempRestorePath);
            if (!isIntegrityOk)
            {
                return false;
            }

            // Nâng cấp ngay trên file tạm: nếu lỗi thì CSDL đang dùng chưa bị đụng tới
            if (!await TryUpgradeBackupAsync(tempRestorePath))
            {
                return false;
            }

            // 3. Giải phóng mọi kết nối mở trong pool tới CSDL SQLite
            if (_context is DbContext dbContext)
            {
                try { dbContext.Database.CloseConnection(); } catch { }
            }
            SqliteConnection.ClearAllPools();

            var dbPath = GetDatabaseFilePath();

            var targetDir = Path.GetDirectoryName(dbPath);
            if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            // 4. Chép tệp phục hồi sang cạnh CSDL chính trước: hết dung lượng hay lỗi ghi thì CSDL chính chưa bị đụng tới
            var restoringPath = $"{dbPath}.restoring";
            try
            {
                File.Copy(tempRestorePath, restoringPath, overwrite: true);

                // 5. Giữ CSDL hiện tại thành file .bak (gộp WAL trước để không thiếu dữ liệu mới nhất)
                if (File.Exists(dbPath))
                {
                    if (!await TryCheckpointAsync(dbPath))
                    {
                        return false;
                    }

                    File.Copy(dbPath, $"{dbPath}.bak", overwrite: true);
                }

                // 6. Bỏ nhật ký WAL cũ (không xóa được thì dừng, tránh áp nhầm vào dữ liệu mới) rồi thay tệp trong một thao tác
                File.Delete($"{dbPath}-wal");
                File.Delete($"{dbPath}-shm");
                File.Move(restoringPath, dbPath, overwrite: true);
            }
            finally
            {
                if (File.Exists(restoringPath))
                {
                    try { File.Delete(restoringPath); } catch { }
                }
            }

            // 7. Bỏ các thực thể của CSDL cũ còn được theo dõi, để lần đọc sau lấy dữ liệu vừa khôi phục
            (_context as DbContext)?.ChangeTracker.Clear();

            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            // Dọn dẹp file tạm
            if (File.Exists(tempRestorePath))
            {
                try { File.Delete(tempRestorePath); } catch { }
            }
        }
    }

    /// <summary>
    /// Gộp nhật ký WAL vào tệp CSDL chính. CSDL đang hỏng thì bỏ qua để người dùng vẫn phục hồi được.
    /// Trả về false nếu kết nối khác đang dùng CSDL nên chưa gộp hết: xóa WAL lúc này sẽ mất dữ liệu mới nhất
    /// </summary>
    private static async Task<bool> TryCheckpointAsync(string dbPath)
    {
        try
        {
            await using var connection = new SqliteConnection(
                new SqliteConnectionStringBuilder { DataSource = dbPath, Pooling = false, DefaultTimeout = 2 }.ToString());
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
            // Cột đầu của kết quả = 1 khi bị kết nối khác chặn (SQLite không báo lỗi trong trường hợp này)
            return Convert.ToInt64(await command.ExecuteScalarAsync()) == 0;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26) // CORRUPT, NOTADB; lỗi khác (đang khóa, lỗi đọc ghi) thì dừng phục hồi
        {
            return true;
        }
    }

    /// <summary>
    /// Nâng cấp tệp sao lưu (có thể từ phiên bản cũ) lên lược đồ hiện tại và nạp biểu giá mặc định nếu thiếu.
    /// Trả về false nếu tệp không phải CSDL của ứng dụng
    /// </summary>
    private static async Task<bool> TryUpgradeBackupAsync(string filePath)
    {
        // Không dùng pool để kết nối đóng hẳn (WAL được gộp vào tệp) trước khi sao chép
        var connectionString = new SqliteConnectionStringBuilder { DataSource = filePath, Pooling = false }.ToString();
        await using var context = new DormitoryDbContext(
            new DbContextOptionsBuilder<DormitoryDbContext>().UseSqlite(connectionString).Options);

        var coreTables = await context.Database
            .SqlQueryRaw<int>("SELECT COUNT(*) AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name IN ('Users', 'Rooms', 'Bills')")
            .SingleAsync();
        if (coreTables < 3)
        {
            return false;
        }

        await DatabaseSchemaUpgrader.UpgradeAsync(context);
        await DataSeeder.SeedDefaultTariffsAsync(context);

        // Đọc thử: SQLite không báo lỗi khi tạo index trên cột không tồn tại, nên bảng thiếu cột chỉ lộ ra khi đọc
        await context.Users.AsNoTracking().FirstOrDefaultAsync();
        await context.Rooms.AsNoTracking().FirstOrDefaultAsync();
        await context.Bills.AsNoTracking().FirstOrDefaultAsync();
        return true;
    }

    /// <summary>
    /// Lấy thông tin thống kê tổng quan về tệp tin và dữ liệu CSDL hiện tại
    /// </summary>
    public async Task<DatabaseInfoDto> GetDatabaseInfoAsync()
    {
        var dbPath = GetDatabaseFilePath();
        var fileInfo = new FileInfo(dbPath);

        long fileSizeBytes = fileInfo.Exists ? fileInfo.Length : 0;
        DateTime lastModified = fileInfo.Exists ? fileInfo.LastWriteTime : DateTime.MinValue;
        string formattedSize = FormatFileSize(fileSizeBytes);

        // Đếm tổng số bản ghi trong các bảng thực thể chính
        int totalRecords = await _context.Rooms.CountAsync()
            + await _context.Students.CountAsync()
            + await _context.Contracts.CountAsync()
            + await _context.Bills.CountAsync()
            + await _context.Users.CountAsync()
            + await _context.Employees.CountAsync();

        return new DatabaseInfoDto
        {
            DatabasePath = dbPath,
            FileSizeBytes = fileSizeBytes,
            FormattedFileSize = formattedSize,
            TotalRecords = totalRecords,
            LastModified = lastModified
        };
    }

    /// <summary>
    /// Định dạng kích thước bytes thành chuỗi dễ đọc (ví dụ: "128 KB", "2.4 MB")
    /// </summary>
    public static string FormatFileSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024 * 1024)
            return $"{(bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture)} KB";
        if (bytes < 1024L * 1024L * 1024L)
            return $"{(bytes / (1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture)} MB";
        return $"{(bytes / (1024.0 * 1024.0 * 1024.0)).ToString("0.#", CultureInfo.InvariantCulture)} GB";
    }
}
