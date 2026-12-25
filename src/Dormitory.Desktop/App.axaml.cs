using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Dormitory.Application.Interfaces;
using Dormitory.Application.Services;
using Dormitory.Desktop.Services;
using Dormitory.Desktop.ViewModels;
using Dormitory.Desktop.Views;
using Dormitory.Infrastructure.Data;
using Dormitory.Infrastructure.Security;
using Dormitory.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Dormitory.Desktop;

public partial class App : Avalonia.Application
{
    public IServiceProvider? Services { get; private set; }

    /// <summary>
    /// Bỏ qua các tác vụ khởi động có tác dụng phụ (seed/nâng cấp CSDL thật, bật Webhook Listener).
    /// Bộ kiểm thử E2E headless đặt cờ này để không ghi vào CSDL thật của người dùng.
    /// </summary>
    public static bool SkipStartupTasks { get; set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override async void OnFrameworkInitializationCompleted()
    {
        var services = new ServiceCollection();

        // 0. Cấu hình IConfiguration từ appsettings.json (hỗ trợ cấu hình động)
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
            .Build();
        services.AddSingleton<IConfiguration>(config);

        // 1. Cấu hình DbContext SQLite với chuỗi kết nối an toàn giải quyết qua DatabasePathResolver
        var rawConnectionString = config.GetConnectionString("DormitoryDb") ?? "Data Source=dormitory.db";
        var connectionString = DatabasePathResolver.BuildConnectionString(rawConnectionString);
        services.AddDbContext<DormitoryDbContext>(options =>
            options.UseSqlite(connectionString));

        services.AddScoped<IDormitoryDbContext>(provider =>
            provider.GetRequiredService<DormitoryDbContext>());

        // 2. Cấu hình Security & Services
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddScoped<IRoomService, RoomService>();
        services.AddScoped<IStudentService, StudentService>();
        services.AddScoped<IContractService, ContractService>();
        services.AddScoped<IBillService, BillService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IDashboardService, DashboardService>();
        services.AddScoped<IEmployeeService, EmployeeService>();
        services.AddScoped<IEquipmentService, EquipmentService>();
        services.AddScoped<IViolationService, ViolationService>();
        services.AddScoped<IExportService, ExportService>();
        services.AddScoped<IPdfExportService, PdfExportService>();
        services.AddScoped<IEmailService, EmailService>();
        services.AddScoped<IDatabaseService, DatabaseService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IBankSettingsService, BankSettingsService>();
        services.AddScoped<IVietQrService, VietQrService>();
        services.AddScoped<IPaymentReconciliationService, PaymentReconciliationService>();
        services.AddScoped<IVisitorService, VisitorService>();
        services.AddScoped<IAttendanceService, AttendanceService>();
        services.AddSingleton<ITariffCalculationService, TariffCalculationService>();
        services.AddScoped<IUtilityTariffService, UtilityTariffService>();
        services.AddScoped<IMeterReadingService, MeterReadingService>();
        services.AddScoped<IUtilityExcelService, UtilityExcelService>();
        services.AddSingleton<IPaymentNotificationService, PaymentNotificationService>();
        services.AddSingleton<IWebhookListenerService, WebhookListenerService>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<IFileService, FileService>();
        services.AddSingleton<IUserSession, UserSession>();

        // 3. Cấu hình ViewModels
        services.AddTransient<LoginViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<RoomListViewModel>();
        services.AddTransient<EquipmentListViewModel>();
        services.AddTransient<EquipmentDialogViewModel>();
        services.AddTransient<StudentListViewModel>();
        services.AddTransient<ContractListViewModel>();
        services.AddTransient<BillListViewModel>();
        services.AddTransient<EmployeeListViewModel>();
        services.AddTransient<ViolationListViewModel>();
        services.AddTransient<ViolationDialogViewModel>();
        services.AddTransient<ReportListViewModel>();
        services.AddTransient<ReportGenerateDialogViewModel>();
        services.AddTransient<SystemSettingsViewModel>();
        services.AddTransient<VietQrDialogViewModel>();
        services.AddTransient<PaymentTransactionListViewModel>();
        services.AddTransient<VisitorListViewModel>();
        services.AddTransient<VisitorCheckInDialogViewModel>();
        services.AddTransient<AttendanceTrackingViewModel>();
        services.AddTransient<UtilityManagementViewModel>();
        services.AddTransient<MainWindowViewModel>();

        // 4. Cấu hình Views
        services.AddTransient<MainWindow>();

        Services = services.BuildServiceProvider();

        if (SkipStartupTasks)
        {
            base.OnFrameworkInitializationCompleted();
            return;
        }

        // Nâng cấp CSDL lỗi thì mọi màn hình đọc dữ liệu đều hỏng: báo rõ cho người dùng và dừng tại đây
        try
        {
            using var scope = Services.CreateScope();
            await DataSeeder.EnsureSchemaAsync(scope.ServiceProvider.GetRequiredService<DormitoryDbContext>());
        }
        catch (Exception ex)
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime failedDesktop)
            {
                failedDesktop.MainWindow = CreateStartupErrorWindow(
                    DatabasePathResolver.ResolveDatabasePathFromConnectionString(connectionString), ex);
            }

            base.OnFrameworkInitializationCompleted();
            return;
        }

        // Tự động seed dữ liệu mẫu ban đầu
        try
        {
            using var scope = Services.CreateScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<DormitoryDbContext>();
            await DataSeeder.SeedAsync(dbContext);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Lỗi khởi tạo DB Seed]: {ex.Message}");
        }

        // Tự động khởi động máy chủ nhúng Webhook nếu được cấu hình bật
        _ = Task.Run(async () =>
        {
            try
            {
                var webhookService = Services.GetRequiredService<IWebhookListenerService>();
                var settings = await webhookService.GetSettingsAsync();
                if (settings.IsEnabled)
                {
                    await webhookService.StartAsync();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Lỗi khởi động Webhook Listener]: {ex.Message}");
            }
        });

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainWindowVm = Services.GetRequiredService<MainWindowViewModel>();
            desktop.MainWindow = new MainWindow(mainWindowVm);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Cửa sổ báo lỗi khi không mở hoặc không nâng cấp được CSDL lúc khởi động
    /// </summary>
    public static MessageDialogWindow CreateStartupErrorWindow(string databasePath, Exception exception) =>
        new("Không mở được cơ sở dữ liệu",
            $"Ứng dụng chưa thể khởi động vì không mở hoặc nâng cấp được cơ sở dữ liệu. Dữ liệu của bạn chưa bị xóa.\n\n" +
            $"Tệp dữ liệu: {databasePath}\n" +
            $"Bản dự phòng của lần phục hồi gần nhất (nếu có): {databasePath}.bak\n\n" +
            $"Hãy giữ nguyên các tệp này và gửi nội dung lỗi cho người hỗ trợ.\n\nLỗi: {exception.Message}")
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ShowInTaskbar = true
        };
}
