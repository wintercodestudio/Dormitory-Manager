using Dormitory.Core.Entities;
using Dormitory.Core.Enums;
using Dormitory.Infrastructure.Data;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Dormitory.UnitTests.Data;

/// <summary>
/// Kiểm thử cơ chế nâng cấp lược đồ CSDL cũ (tạo bằng EnsureCreated) lên model hiện tại
/// và dữ liệu seed biểu giá điện nước mặc định của Phase 11
/// </summary>
public class DatabaseSchemaUpgraderTests : IDisposable
{
    private static readonly string[] Phase11Tables = { "UtilityMeterReadings", "TariffTiers", "UtilityTariffs" };
    private static readonly string[] Phase10Tables = { "AttendanceRecords", "VisitorLogs" };

    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<DormitoryDbContext> _options;
    private readonly DormitoryDbContext _context;

    public DatabaseSchemaUpgraderTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _options = new DbContextOptionsBuilder<DormitoryDbContext>()
            .UseSqlite(_connection)
            .Options;

        _context = new DormitoryDbContext(_options);
        _context.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _context.Dispose();
        _connection.Dispose();
    }

    private void DropTables(params string[] tables)
    {
        foreach (var table in tables)
        {
            // Tên bảng lấy từ hằng số nội bộ của test (không phải dữ liệu người dùng)
            _context.Database.ExecuteSqlRaw("DROP TABLE IF EXISTS \"" + table + "\";");
        }
    }

    private static List<string> QueryNames(SqliteConnection connection, string type)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT name FROM sqlite_master WHERE type = $type AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        command.Parameters.AddWithValue("$type", type);

        var names = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }
        return names;
    }

    [Fact]
    public void MakeIdempotent_ShouldAddIfNotExistsToTablesAndIndexes()
    {
        const string script =
            "CREATE TABLE \"Rooms\" (\n    \"Id\" INTEGER NOT NULL\n);\n\n" +
            "CREATE INDEX \"IX_Bills_RoomId\" ON \"Bills\" (\"RoomId\");\n\n" +
            "CREATE UNIQUE INDEX \"IX_Bills_BillCode\" ON \"Bills\" (\"BillCode\");\n";

        var result = DatabaseSchemaUpgrader.MakeIdempotent(script);

        result.Should().Contain("CREATE TABLE IF NOT EXISTS \"Rooms\" (");
        result.Should().Contain("CREATE INDEX IF NOT EXISTS \"IX_Bills_RoomId\" ON \"Bills\" (\"RoomId\");");
        result.Should().Contain("CREATE UNIQUE INDEX IF NOT EXISTS \"IX_Bills_BillCode\" ON \"Bills\" (\"BillCode\");");
        result.Should().Contain("\"Id\" INTEGER NOT NULL");
    }

    [Fact]
    public void MakeIdempotent_OnRealEfScript_ShouldConvertEveryCreateStatement()
    {
        var script = _context.Database.GenerateCreateScript();

        var result = DatabaseSchemaUpgrader.MakeIdempotent(script);

        var createLines = result.Split('\n').Where(l => l.StartsWith("CREATE ", StringComparison.Ordinal)).ToList();
        createLines.Should().NotBeEmpty();
        createLines.Should().OnlyContain(l => l.Contains(" IF NOT EXISTS \""));
        createLines.Should().Contain(l => l.Contains("\"UtilityMeterReadings\""));
    }

    [Fact]
    public async Task UpgradeAsync_OnVersion26Database_ShouldCreatePhase11TablesAndAllowCrud()
    {
        DropTables(Phase11Tables);
        QueryNames(_connection, "table").Should().NotContain(Phase11Tables);

        await DatabaseSchemaUpgrader.UpgradeAsync(_context);

        QueryNames(_connection, "table").Should().Contain(Phase11Tables);

        var room = new Room { RoomNumber = "N101", Building = "Tòa N", Floor = 1, Capacity = 4, PricePerMonth = 500000 };
        _context.Rooms.Add(room);
        _context.UtilityTariffs.Add(new UtilityTariff
        {
            Name = "Điện sau nâng cấp",
            Type = UtilityType.Electricity,
            Tiers = new List<TariffTier> { new() { TierNumber = 1, FromUnit = 0, ToUnit = null, UnitPrice = 1901 } }
        });
        await _context.SaveChangesAsync();

        _context.UtilityMeterReadings.Add(new UtilityMeterReading { RoomId = room.Id, Month = 11, Year = 2026, NewElectricIndex = 50 });
        await _context.SaveChangesAsync();

        using var fresh = new DormitoryDbContext(_options);
        (await fresh.UtilityTariffs.Include(t => t.Tiers).SingleAsync()).Tiers.Should().HaveCount(1);
        (await fresh.UtilityMeterReadings.SingleAsync()).ElectricUsage.Should().Be(50);
    }

    [Fact]
    public async Task UpgradeAsync_OnVersion25Database_ShouldAlsoCreateMissingPhase10Tables()
    {
        DropTables(Phase11Tables);
        DropTables(Phase10Tables);

        await DatabaseSchemaUpgrader.UpgradeAsync(_context);

        QueryNames(_connection, "table").Should().Contain(Phase10Tables).And.Contain(Phase11Tables);
        (await _context.VisitorLogs.CountAsync()).Should().Be(0);
        (await _context.AttendanceRecords.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task UpgradeAsync_RunTwiceOnCurrentDatabase_ShouldBeNoOpAndKeepData()
    {
        _context.Rooms.Add(new Room { RoomNumber = "K101", Building = "Tòa K", Floor = 1, Capacity = 4, PricePerMonth = 450000 });
        await _context.SaveChangesAsync();

        var act = async () =>
        {
            await DatabaseSchemaUpgrader.UpgradeAsync(_context);
            await DatabaseSchemaUpgrader.UpgradeAsync(_context);
        };

        await act.Should().NotThrowAsync();
        (await _context.Rooms.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task UpgradeAsync_ShouldProduceSameTablesAndIndexesAsFreshDatabase()
    {
        using var freshConnection = new SqliteConnection("DataSource=:memory:");
        freshConnection.Open();
        using (var freshContext = new DormitoryDbContext(
                   new DbContextOptionsBuilder<DormitoryDbContext>().UseSqlite(freshConnection).Options))
        {
            freshContext.Database.EnsureCreated();
        }

        DropTables(Phase11Tables);
        DropTables(Phase10Tables);
        await DatabaseSchemaUpgrader.UpgradeAsync(_context);

        QueryNames(_connection, "table").Should().Equal(QueryNames(freshConnection, "table"));
        QueryNames(_connection, "index").Should().Equal(QueryNames(freshConnection, "index"));
    }

    [Fact]
    public async Task SeedAsync_OnUpgradedDatabase_ShouldSeedDefaultTariffsOnce()
    {
        await DataSeeder.SeedAsync(_context);
        DropTables(Phase11Tables);
        _context.ChangeTracker.Clear();

        await DataSeeder.SeedAsync(_context);
        await DataSeeder.SeedAsync(_context);

        using var fresh = new DormitoryDbContext(_options);
        var tariffs = await fresh.UtilityTariffs.Include(t => t.Tiers).OrderBy(t => t.Id).ToListAsync();

        tariffs.Should().HaveCount(3);

        var tieredElectricity = tariffs.Single(t => t.Type == UtilityType.Electricity && t.IsTiered);
        tieredElectricity.IsActive.Should().BeFalse();
        tieredElectricity.Name.Should().Contain("2892/QĐ-BCT");
        var tiers = tieredElectricity.Tiers.OrderBy(t => t.TierNumber).ToList();
        tiers.Select(t => t.TierNumber).Should().Equal(1, 2, 3, 4, 5);
        tiers.Select(t => t.FromUnit).Should().Equal(0m, 100m, 200m, 400m, 700m);
        tiers.Select(t => t.ToUnit).Should().Equal(100m, 200m, 400m, 700m, null);
        tiers.Select(t => t.UnitPrice).Should().Equal(1901m, 2289m, 2894m, 3456m, 3844m);

        var flatElectricity = tariffs.Single(t => t.Type == UtilityType.Electricity && !t.IsTiered);
        flatElectricity.IsActive.Should().BeTrue("giá điện mặc định là đồng giá 3.500 đ/kWh");
        flatElectricity.FlatRate.Should().Be(3500m);

        var water = tariffs.Single(t => t.Type == UtilityType.Water);
        water.IsActive.Should().BeTrue();
        water.IsTiered.Should().BeFalse();
        water.FlatRate.Should().Be(15000m);
    }

    [Fact]
    public async Task SeedAsync_WhenTariffsAlreadyExist_ShouldNotAddDefaults()
    {
        _context.UtilityTariffs.Add(new UtilityTariff { Name = "Biểu giá riêng", Type = UtilityType.Water, IsTiered = false, FlatRate = 9000 });
        await _context.SaveChangesAsync();

        await DataSeeder.SeedAsync(_context);

        (await _context.UtilityTariffs.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task UpgradeAsync_BillsWithoutUtilityAmountColumns_ShouldAddThemAndKeepOldBillTotals()
    {
        var room = new Room { RoomNumber = "U101", Building = "Tòa U", Floor = 1, Capacity = 4, PricePerMonth = 600000 };
        _context.Bills.Add(new Bill
        {
            BillCode = "HD-202610-U101", Room = room, Month = 10, Year = 2026, RoomFee = 600000,
            NewElectricIndex = 65, ElectricRate = 3500, NewWaterIndex = 12, WaterRate = 15000, OtherServiceFee = 50000,
            DueDate = new DateTime(2026, 11, 10)
        });
        await _context.SaveChangesAsync();
        foreach (var column in new[] { "ElectricAmount", "WaterAmount", "UtilityChargeDetails" })
        {
            _context.Database.ExecuteSqlRaw("ALTER TABLE \"Bills\" DROP COLUMN \"" + column + "\";");
        }

        await DatabaseSchemaUpgrader.UpgradeAsync(_context);
        await DatabaseSchemaUpgrader.UpgradeAsync(_context);

        using var fresh = new DormitoryDbContext(_options);
        var bill = await fresh.Bills.SingleAsync();
        bill.ElectricAmount.Should().BeNull();
        bill.TotalAmount.Should().Be(1057500);
        bill.ElectricAmount = 123565.5m;
        await fresh.SaveChangesAsync();
        using var verify = new DormitoryDbContext(_options);
        (await verify.Bills.SingleAsync()).ElectricFee.Should().Be(123565.5m);
    }

    [Fact]
    public async Task UpgradeAsync_FailsHalfway_ShouldRollBackAddedColumns()
    {
        DropTables(Phase11Tables);
        _context.Database.ExecuteSqlRaw("ALTER TABLE \"Bills\" DROP COLUMN \"ElectricAmount\";");
        // Index trùng tên bảng khiến lệnh CREATE TABLE phía sau lỗi
        _context.Database.ExecuteSqlRaw("CREATE INDEX \"UtilityTariffs\" ON \"Rooms\" (\"Floor\");");

        var act = () => DatabaseSchemaUpgrader.UpgradeAsync(_context);

        await act.Should().ThrowAsync<SqliteException>();
        _context.Database.SqlQueryRaw<string>("SELECT name AS \"Value\" FROM pragma_table_info('Bills')")
            .Should().NotContain("ElectricAmount");
    }
}
