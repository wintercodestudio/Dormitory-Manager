using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Dormitory.Desktop;
using FluentAssertions;
using Xunit;

namespace Dormitory.E2ETests.Journeys;

/// <summary>
/// Kiểm thử cửa sổ báo lỗi khi không nâng cấp được CSDL lúc khởi động
/// </summary>
public class StartupErrorE2ETests
{
    [AvaloniaFact]
    public void StartupErrorWindow_ShouldShowDatabasePathAndError()
    {
        var window = App.CreateStartupErrorWindow("/data/dormitory.db", new InvalidOperationException("database is locked"));

        window.Show();
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty).ToList();
        window.Close();

        texts.Should().Contain(t => t.Contains("/data/dormitory.db.bak") && t.Contains("database is locked"));
    }
}
