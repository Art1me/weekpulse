using System.IO;
using WeekPulse.Data;
using WeekPulse.Models;
using WeekPulse.Services;
using Xunit;

namespace WeekPulse.Tests;

public sealed class TpuScheduleTests : IDisposable
{
    private readonly string _tempDir;
    private readonly WeekPulseDb _db;

    public TpuScheduleTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "weekpulse_tpu_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new WeekPulseDb(Path.Combine(_tempDir, "weekpulse.db"));
        _db.InitializeAndSeed(new DateOnly(2026, 12, 13));
    }

    [Fact]
    public void ParseIcs_ParsesUnfoldedLinesTimezonesTeachersAndStickers()
    {
        string sampleIcs =
            "BEGIN:VCALENDAR\r\n" +
            "VERSION:2.0\r\n" +
            "BEGIN:VEVENT\r\n" +
            "DTSTART:20261215T032500Z\r\n" +
            "DTEND:20261215T050000Z\r\n" +
            "LOCATION:к. 19\\, ауд. 519\r\n" +
            "SUMMARY:Математика 3.3 ИТ (Э)\r\n" +
            "DESCRIPTION:Математика 3.3 ИТ (Э)\\n8К53Т\\nЕфремова \r\n О. Н.\\nк. 19\\, ауд. 519\r\n" +
            "END:VEVENT\r\n" +
            "BEGIN:VEVENT\r\n" +
            "DTSTART:20261215T091000Z\r\n" +
            "DTEND:20261215T104500Z\r\n" +
            "SUMMARY:Элект.дисц.по ФКиС\r\n" +
            "DESCRIPTION:(ПР)\\nЭлект.дисц.по ФКиС\r\n" +
            "END:VEVENT\r\n" +
            "BEGIN:VEVENT\r\n" +
            "DTSTART:20261214T093000Z\r\n" +
            "DTEND:20261214T110500Z\r\n" +
            "LOCATION:к. КЦ\\, ауд. 112\r\n" +
            "SUMMARY:\\\"Код ТПУ\\\" (ПР)\r\n" +
            "DESCRIPTION:(ПР)\\n\\\"Код ТПУ\\\" (ПР)\\nТитаренко \r\n Е. Ю.\r\n" +
            "END:VEVENT\r\n" +
            "END:VCALENDAR\r\n";

        // Tomsk / Asia/Novosibirsk UTC+7
        var tzPlus7 = TimeZoneInfo.CreateCustomTimeZone("UTC+7", TimeSpan.FromHours(7), "UTC+7", "UTC+7");
        var items = TpuScheduleService.ParseIcs(sampleIcs, tzPlus7);

        Assert.Equal(3, items.Count);

        var exam = items[0];
        Assert.Equal("2026-12-15", exam.ExactDateIso);
        Assert.Equal("10:25–12:00", exam.TimeLabel);
        Assert.Equal(1, exam.SlotIndex); // 10:25 slot
        Assert.Equal(10 * 60 + 25, exam.StartMinutes);
        Assert.Equal(12 * 60, exam.EndMinutes);
        Assert.Equal("coral", exam.Sticker);
        Assert.Equal("к. 19, ауд. 519", exam.Room);
        Assert.Equal("Ефремова О. Н.", exam.Teacher);

        var pe = items[1];
        Assert.Equal("2026-12-15", pe.ExactDateIso);
        Assert.Equal("16:10–17:45", pe.TimeLabel);
        Assert.Equal(4, pe.SlotIndex);
        Assert.Equal(16 * 60 + 10, pe.StartMinutes);
        Assert.Equal(17 * 60 + 45, pe.EndMinutes);
        Assert.Equal("lavender", pe.Sticker);

        var quoted = items[2];
        Assert.Equal("\"Код ТПУ\" (ПР)", quoted.Title);
        Assert.Equal("2026-12-14", quoted.ExactDateIso);
        Assert.Equal("Титаренко Е. Ю.", quoted.Teacher);
    }

    [Fact]
    public void ReplaceTpuClasses_PreservesManualClassesAndSlotTasks()
    {
        // Add a manual class and a slot task
        _db.AddClassItem(new ClassScheduleItem
        {
            DayOfWeek = 6,
            SlotIndex = 4,
            Title = "Мое личное занятие",
            Sticker = "butter",
            Source = "manual",
        });
        _db.AddSlotTask("2026-12-15", 5, "работать над проектом", "butter", true);

        var tpuItems = new List<ClassScheduleItem>
        {
            new()
            {
                DayOfWeek = 0,
                SlotIndex = 0,
                Title = "Реальная пара ТПУ (ПР)",
                Room = "к. 10, ауд. 201/3",
                Sticker = "mint",
                ExactDateIso = "2026-12-14",
                Source = "tpu",
                Teacher = "Ануфриева Т. Н.",
                TimeLabel = "08:30–10:05",
            },
        };

        _db.ReplaceTpuClasses(tpuItems, new DateOnly(2026, 12, 14), true, "2026-12-13T16:30:00");

        // Next sync starting on a later day must preserve Dec 14 class
        var laterItems = new List<ClassScheduleItem>
        {
            new()
            {
                DayOfWeek = 2,
                SlotIndex = 1,
                Title = "Математика 3.3 (ЛК)",
                ExactDateIso = "2026-12-16",
                Source = "tpu",
                TimeLabel = "10:25–12:00",
            },
        };
        _db.ReplaceTpuClasses(laterItems, new DateOnly(2026, 12, 14), true, "2026-12-16T08:00:00");

        var all = _db.GetAllClasses();
        Assert.DoesNotContain(all, c => c.Source == "seed");
        Assert.Contains(all, c => c.Source == "manual" && c.Title == "Мое личное занятие");
        Assert.Contains(all, c => c.Source == "tpu" && c.Title == "Реальная пара ТПУ (ПР)");
        Assert.Contains(all, c => c.Source == "tpu" && c.Title == "Математика 3.3 (ЛК)");
        Assert.Single(_db.GetSlotTasksForWeek(new DateOnly(2026, 12, 14)));
    }

    [Fact]
    public void ParseSchoolsCoursesGroupsAndContextHtml_ParsesTpuMarkupCorrectly()
    {
        string homeHtml = """
            <div>
              <a href="https://ro-rasp.tpu.ru/site/department.html?id=9171">Бизнес-школа</a>
              <a href="/site/department.html?id=7950">Инженерная школа <b>информационных технологий</b></a>
              <a href="https://ro-rasp.tpu.ru/site/department.html?id=7950">Инженерная школа информационных технологий</a>
            </div>
            """;

        var schools = TpuScheduleService.ParseSchoolsHtml(homeHtml);
        Assert.Equal(2, schools.Count);
        Assert.Equal(7950, schools[0].Id); // Engineering school prioritized first
        Assert.Contains("информационных технологий", schools[0].Name);
        Assert.Equal(9171, schools[1].Id);

        string deptHtml = """
            <ul>
              <li><a href="/site/department.html?id=7950&amp;cource=2">2 курс</a></li>
              <li><a href="/site/department.html?id=7950&cource=4">4 курс</a></li>
              <li><a href="/site/department.html?id=9999&cource=6">другая</a></li>
            </ul>
            <a title="09.03.04 &quot;Программная инженерия&quot;" class="link" href="https://ro-rasp.tpu.ru/gruppa_44645/2026/16/view.html"> 8К53Т </a>
            <a href="/gruppa_44510/2026/16/view.html" title="09.03.01 Информатика">8К51Т</a>
            """;

        var courses = TpuScheduleService.ParseCourseNumbersHtml(deptHtml, 7950);
        Assert.Equal([1, 2, 4], courses);

        var groups = TpuScheduleService.ParseGroupsHtml(deptHtml, 2);
        Assert.Equal(2, groups.Count);
        Assert.Equal("44645", groups[0].GroupId);
        Assert.Equal("8К53Т", groups[0].GroupName);
        Assert.Equal(2, groups[0].Course);
        Assert.Contains("Программная инженерия", groups[0].Specialty);
        Assert.Equal("https://ro-rasp.tpu.ru/gruppa_44645/2026/16/view.html", groups[0].Url);
        Assert.Equal("https://ro-rasp.tpu.ru/gruppa_44510/2026/16/view.html", groups[1].Url);

        string groupPageHtml = """
            <title>Расписание группы 8К53Т / Весна 2026</title>
            <a href="/site/department.html?id=7950&amp;cource=2">ИШИТР</a>
            """;
        var ctx = TpuScheduleService.ParseGroupContextHtml(groupPageHtml);
        Assert.Equal(7950, ctx.SchoolId);
        Assert.Equal(2, ctx.Course);
        Assert.Equal("8К53Т", ctx.GroupName);
    }

    [Fact]
    public void ReplaceTpuClasses_ReplaceAllFlagClearsPreviousGroupWhilePreservingManual()
    {
        _db.AddClassItem(new ClassScheduleItem
        {
            DayOfWeek = 6,
            SlotIndex = 2,
            Title = "Личная тренировка",
            Sticker = "butter",
            Source = "manual",
        });

        _db.ReplaceTpuClasses([
            new ClassScheduleItem
            {
                DayOfWeek = 0,
                SlotIndex = 0,
                Title = "Старая группа 8К51",
                ExactDateIso = "2026-12-14",
                Source = "tpu",
            },
        ], new DateOnly(2026, 12, 14), true, "2026-12-14T08:00:00");

        _db.ReplaceTpuClasses([
            new ClassScheduleItem
            {
                DayOfWeek = 2,
                SlotIndex = 1,
                Title = "Новая группа 8К53Т",
                ExactDateIso = "2026-12-16",
                Source = "tpu",
            },
        ], new DateOnly(2026, 12, 14), true, "2026-12-16T08:00:00", replaceAllTpu: true);

        var all = _db.GetAllClasses();
        Assert.DoesNotContain(all, c => c.Title == "Старая группа 8К51");
        Assert.Contains(all, c => c.Source == "tpu" && c.Title == "Новая группа 8К53Т");
        Assert.Contains(all, c => c.Source == "manual" && c.Title == "Личная тренировка");
    }

    [Fact]
    public async Task LiveTpuCatalog_FetchesSchoolsAndGroup8K53TInIshitR()
    {
        var schools = await TpuScheduleService.FetchSchoolsAsync();
        Assert.NotEmpty(schools);
        Assert.Contains(schools, s => s.Id == 7950);

        var groups = await TpuScheduleService.FetchGroupsForSchoolAsync(7950);
        var match = Assert.Single(groups, g => g.GroupId == "44645");
        Assert.Equal("8К53Т", match.GroupName);
        Assert.Equal(2, match.Course);
    }

    [Fact]
    public async Task LiveTpuSync_DownloadsRealGroup8K53TSchedule()
    {
        var res = await TpuScheduleService.SyncFromUrlAsync("https://ro-rasp.tpu.ru/gruppa_44645/2026/16/view.html");
        Assert.Contains("8К53Т", res.GroupLabel);
        Assert.True(res.Classes.Count > 20, $"Expected >20 events from TPU iCal, got {res.Classes.Count}");
        Assert.All(res.Classes, c => Assert.False(string.IsNullOrWhiteSpace(c.ExactDateIso)));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
        }
        catch
        {
            // Ignore lock cleanup
        }
    }
}
