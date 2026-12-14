using System.IO;
using WeekPulse.Data;
using WeekPulse.Models;
using WeekPulse.Services;
using WeekPulse.Views;
using Xunit;

namespace WeekPulse.Tests;

public sealed class DatabaseTests : IDisposable
{
    private readonly string _tempDir;
    private readonly WeekPulseDb _db;

    public DatabaseTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "weekpulse_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new WeekPulseDb(Path.Combine(_tempDir, "weekpulse.db"));
        _db.InitializeAndSeed(new DateOnly(2026, 12, 13));
    }

    [Fact]
    public void SeedAndBoardCrudWorkEndToEnd()
    {
        var boards = _db.GetBoardsWithTasks();
        Assert.Equal(3, boards.Count);
        Assert.Contains(boards, b => b.GroupKind == "study" && b.Items.Count > 0);
        Assert.Contains(boards, b => b.GroupKind == "work" && b.Items.Count > 0);
        Assert.Contains(boards, b => b.GroupKind == "life" && b.Items.Count > 0);

        Assert.Empty(_db.GetAllClasses());
        Assert.Empty(_db.GetWeekFocus("2026-12-07"));
        Assert.Empty(_db.GetSlotTasksForWeek(new DateOnly(2026, 12, 7)));
        Assert.Equal(string.Empty, _db.GetPrefs().TpuScheduleUrl);

        var created = _db.CreateBoard("Английский", "study", "sky");
        var task = _db.AddBoardTask(created.Id, "Эссе до пятницы", "до пт", isUrgent: true);
        _db.SetBoardTaskDone(task.Id, true);

        var reloaded = _db.GetBoardsWithTasks().First(b => b.Id == created.Id);
        Assert.Single(reloaded.Items);
        Assert.True(reloaded.Items[0].IsDone);
        Assert.True(reloaded.Items[0].IsUrgent);

        _db.DeleteBoard(created.Id);
        Assert.DoesNotContain(_db.GetBoardsWithTasks(), b => b.Id == created.Id);
    }

    [Fact]
    public void ClearAndFlipParityWork()
    {
        var prefs1 = _db.GetPrefs();
        var prefs2 = _db.FlipParity();
        Assert.Equal(!prefs1.ParityAnchorIsEven, prefs2.ParityAnchorIsEven);

        _db.ClearAllUserData();
        Assert.Empty(_db.GetBoardsWithTasks());
        Assert.Empty(_db.GetAllClasses());
        Assert.Empty(_db.GetWeekFocus("2026-12-07"));

        // Subsequent app startup after clearing must not respawn starter example boards
        _db.InitializeAndSeed(new DateOnly(2026, 12, 13));
        Assert.Empty(_db.GetBoardsWithTasks());
    }

    [Fact]
    public void SetupServiceInstallToTempDirAndCreateShortcutWork()
    {
        string sourceDir = Path.Combine(_tempDir, "src");
        string targetDir = Path.Combine(_tempDir, "installed");
        Directory.CreateDirectory(sourceDir);

        string fakeExe = Path.Combine(sourceDir, "WeekPulseSetup.exe");
        File.WriteAllBytes(fakeExe, new byte[] { 0x4D, 0x5A, 0x90, 0x00 });

        var res = SetupService.Install(fakeExe, new InstallOptions(
            targetDir,
            CreateDesktopShortcut: false,
            CreateStartMenuShortcut: false,
            EnableAutostart: false,
            RegisterWindowsIntegration: false
        ));

        Assert.Equal(Path.Combine(targetDir, "WeekPulse.exe"), res.InstalledExePath);
        Assert.True(File.Exists(res.InstalledExePath));
        Assert.False(File.Exists(Path.Combine(targetDir, "data", "weekpulse.db")));

        string lnkPath = Path.Combine(targetDir, "WeekPulse.lnk");
        SetupService.CreateShortcut(lnkPath, res.InstalledExePath, "--mode widget", targetDir, "WeekPulse");
        Assert.True(File.Exists(lnkPath));
        Assert.True(new FileInfo(lnkPath).Length > 0);
    }

    [Fact]
    public void SundayAlwaysEnabledAndMinuteExactBlockMovesPersist()
    {
        var prefs = _db.GetPrefs();
        Assert.True(prefs.ShowSunday);
        prefs.ShowSunday = false;
        _db.SavePrefs(prefs);
        Assert.True(_db.GetPrefs().ShowSunday);

        var created = _db.AddSlotTask("2026-12-13", 3, "Репетиторство", "butter", true, 14 * 60 + 15, 15 * 60 + 40);
        Assert.Equal(14 * 60 + 15, created.StartMinutes);
        Assert.Equal(15 * 60 + 40, created.EndMinutes);

        created.DateIso = "2026-12-20";
        created.SlotIndex = 4;
        created.StartMinutes = 16 * 60 + 17;
        created.EndMinutes = 17 * 60 + 42;
        _db.UpdateSlotTask(created);

        var reloadedTask = Assert.Single(_db.GetSlotTasksForWeek(new DateOnly(2026, 12, 14)), t => t.Id == created.Id);
        Assert.Equal("2026-12-20", reloadedTask.DateIso);
        Assert.Equal(4, reloadedTask.SlotIndex);
        Assert.Equal(16 * 60 + 17, reloadedTask.StartMinutes);
        Assert.Equal(17 * 60 + 42, reloadedTask.EndMinutes);

        var cls = _db.AddClassItem(new ClassScheduleItem
        {
            DayOfWeek = 0,
            SlotIndex = 1,
            Title = "Спецсеминар",
            Room = "ауд. 101",
            Sticker = "mint",
            ExactDateIso = "2026-12-14",
            Source = "manual",
            StartMinutes = 10 * 60 + 25,
            EndMinutes = 12 * 60,
            TimeLabel = "10:25–12:00",
        });

        _db.MoveClassItem(cls.Id, 6, 5, "2026-12-20", 18 * 60 + 12, 19 * 60 + 47, "18:12–19:47");
        var movedCls = _db.GetAllClasses().First(c => c.Id == cls.Id);
        Assert.Equal(6, movedCls.DayOfWeek);
        Assert.Equal(5, movedCls.SlotIndex);
        Assert.Equal("2026-12-20", movedCls.ExactDateIso);
        Assert.Equal(18 * 60 + 12, movedCls.StartMinutes);
        Assert.Equal(19 * 60 + 47, movedCls.EndMinutes);
        Assert.Equal("18:12–19:47", movedCls.TimeLabel);
    }

    [Fact]
    public void AttachmentsCrudCopyAndCascadeDeleteWork()
    {
        var board = _db.CreateBoard("Тест файлы", "study", "sky");
        var bTask = _db.AddBoardTask(board.Id, "Лабораторная 12");

        var a1 = _db.AddAttachment("board_task", bTask.Id, @"D:\Labs\lab12.pdf");
        var a1Dup = _db.AddAttachment("board_task", bTask.Id, @"d:\labs\lab12.pdf");
        var a2 = _db.AddAttachment("board_task", bTask.Id, @"D:\Labs\SourceFolder");

        Assert.Equal(a1.Id, a1Dup.Id);
        Assert.Equal("lab12.pdf", a1.DisplayName);
        Assert.Equal("SourceFolder", a2.DisplayName);

        var list = _db.GetAttachments("board_task", bTask.Id);
        Assert.Equal(2, list.Count);
        Assert.Equal(2, _db.GetAttachmentCounts("board_task")[bTask.Id]);

        var focus = _db.AddWeekFocus("2026-12-14", "Тест: Лабораторная 12");
        _db.CopyAttachments("board_task", bTask.Id, "week_focus", focus.Id);
        Assert.Equal(2, _db.GetAttachments("week_focus", focus.Id).Count);

        var sTask = _db.AddSlotTask("2026-12-14", 2, "Коллоквиум", "butter", true, 12 * 60, 13 * 60);
        var sa = _db.AddAttachment("slot_task", sTask.Id, @"D:\Notes\colloq.docx");
        Assert.Equal(1, _db.GetAttachmentCounts("slot_task")[sTask.Id]);
        _db.DeleteAttachment(sa.Id);
        Assert.Empty(_db.GetAttachments("slot_task", sTask.Id));

        _db.AddAttachment("slot_task", sTask.Id, @"D:\Notes\colloq2.docx");
        _db.DeleteSlotTask(sTask.Id);
        Assert.Empty(_db.GetAttachments("slot_task", sTask.Id));

        _db.DeleteBoard(board.Id);
        Assert.Empty(_db.GetAttachments("board_task", bTask.Id));
    }

    [Fact]
    public void ThemeToggleRoundTripPersistsLightDarkLight()
    {
        var prefs = _db.GetPrefs();
        Assert.Equal("light", prefs.Theme);

        prefs.Theme = "dark";
        _db.SavePrefs(prefs);
        Assert.Equal("dark", _db.GetPrefs().Theme);

        prefs.Theme = "light";
        prefs.TpuSchoolId = 7950;
        prefs.TpuSchoolName = "ИШИТР";
        prefs.TpuGroupName = "8К53Т";
        _db.SavePrefs(prefs);

        var reloaded = _db.GetPrefs();
        Assert.Equal("light", reloaded.Theme);
        Assert.Equal(7950, reloaded.TpuSchoolId);
        Assert.Equal("ИШИТР", reloaded.TpuSchoolName);
        Assert.Equal("8К53Т", reloaded.TpuGroupName);
    }

    [Fact]
    public void OpacitySliderClickPositionMapsDirectlyToExpectedStep()
    {
        const double width = 453.0;
        Assert.Equal(0.74, SettingsDialog.ComputeOpacityForPosition(0, width));
        Assert.Equal(0.80, SettingsDialog.ComputeOpacityForPosition(width * 0.25, width));
        Assert.Equal(0.86, SettingsDialog.ComputeOpacityForPosition(width * 0.50, width));
        Assert.Equal(0.92, SettingsDialog.ComputeOpacityForPosition(width * 0.75, width));
        Assert.Equal(0.98, SettingsDialog.ComputeOpacityForPosition(width, width));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
        }
        catch
        {
            // Ignore Windows SQLite handle release delay
        }
    }
}
