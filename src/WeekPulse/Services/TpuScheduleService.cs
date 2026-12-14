using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WeekPulse.Models;

namespace WeekPulse.Services;

public sealed record TpuSchool(int Id, string Name);

public sealed record TpuGroupOption(string GroupId, string GroupName, int Course, string Specialty, string Url);

public sealed record TpuGroupContext(int? SchoolId, int? Course, string? GroupName);

public sealed record TpuSyncResult(
    string GroupLabel,
    List<ClassScheduleItem> Classes,
    DateOnly? ParityAnchorMonday,
    bool? ParityAnchorIsEven
);

public static partial class TpuScheduleService
{
    private const string TpuBaseUrl = "https://ro-rasp.tpu.ru";
    private static readonly CompareInfo RuCompare = CultureInfo.GetCultureInfo("ru-RU").CompareInfo;
    private static readonly SemaphoreSlim CatalogLock = new(1, 1);
    private static List<TpuSchool>? _schoolsCache;
    private static readonly ConcurrentDictionary<int, List<TpuGroupOption>> _groupsBySchoolCache = new();

    private static readonly Dictionary<string, int> RuMonths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["января"] = 1,
        ["февраля"] = 2,
        ["марта"] = 3,
        ["апреля"] = 4,
        ["мая"] = 5,
        ["июня"] = 6,
        ["июля"] = 7,
        ["августа"] = 8,
        ["сентября"] = 9,
        ["октября"] = 10,
        ["ноября"] = 11,
        ["декабря"] = 12,
    };

    [GeneratedRegex(@"kalendar=([A-Za-z0-9_-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex KalendarHashRegex();

    [GeneratedRegex(@"<title>\s*Расписание группы\s+([^/<]+)", RegexOptions.IgnoreCase)]
    private static partial Regex GroupTitleRegex();

    [GeneratedRegex(@"(\d{1,2})\s+([а-яё]+)\s+(\d{4})\s*,\s*(неч[её]тная|ч[её]тная)\s+неделя", RegexOptions.IgnoreCase)]
    private static partial Regex ParityBannerRegex();

    [GeneratedRegex(@"name=""_csrf""\s+value=""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex CsrfInputRegex();

    [GeneratedRegex(@"<a\s+[^>]*href=""[^""]*site/department\.html\?id=(\d+)""[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SchoolAnchorRegex();

    [GeneratedRegex(@"department\.html\?id=(\d+)&(?:amp;)?cource=(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex CourseTabRegex();

    [GeneratedRegex(@"<a\b([^>]*)>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex AnyAnchorRegex();

    [GeneratedRegex(@"href\s*=\s*""([^""]*gruppa_(\d+)/[^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex GroupHrefAttrRegex();

    [GeneratedRegex(@"title\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex TitleAttrRegex();

    [GeneratedRegex(@"site/department\.html\?id=(\d+)(?:&(?:amp;)?cource=(\d+))?", RegexOptions.IgnoreCase)]
    private static partial Regex BreadcrumbSchoolRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    private static HttpClient CreateHttpClient(CookieContainer? cookies = null)
    {
        var handler = new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
        };
        if (cookies is not null)
        {
            handler.CookieContainer = cookies;
        }
        var http = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(18),
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) WeekPulse/1.0");
        return http;
    }

    private static string CleanHtmlText(string raw) =>
        WhitespaceRegex().Replace(WebUtility.HtmlDecode(HtmlTagRegex().Replace(raw, " ")), " ").Trim();

    public static List<TpuSchool> ParseSchoolsHtml(string html)
    {
        var seen = new HashSet<int>();
        var list = new List<TpuSchool>();

        foreach (Match m in SchoolAnchorRegex().Matches(html))
        {
            if (!int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out int id)) continue;
            if (!seen.Add(id)) continue;

            string name = CleanHtmlText(m.Groups[2].Value);
            if (string.IsNullOrWhiteSpace(name)) continue;

            list.Add(new TpuSchool(id, name));
        }

        static int RankSchool(string name)
        {
            if (name.StartsWith("Инженерная школа", StringComparison.OrdinalIgnoreCase)) return 0;
            if (name.StartsWith("Исследовательская школа", StringComparison.OrdinalIgnoreCase)) return 1;
            return 2;
        }

        list.Sort((a, b) =>
        {
            int ra = RankSchool(a.Name);
            int rb = RankSchool(b.Name);
            if (ra != rb) return ra.CompareTo(rb);
            return RuCompare.Compare(a.Name, b.Name, CompareOptions.IgnoreCase);
        });

        return list;
    }

    public static List<int> ParseCourseNumbersHtml(string html, int schoolId)
    {
        var courses = new SortedSet<int> { 1 };
        foreach (Match m in CourseTabRegex().Matches(html))
        {
            if (!int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out int foundSchool) || foundSchool != schoolId)
            {
                continue;
            }
            if (int.TryParse(m.Groups[2].Value, CultureInfo.InvariantCulture, out int course) && course >= 1)
            {
                courses.Add(course);
            }
        }
        return [.. courses];
    }

    public static List<TpuGroupOption> ParseGroupsHtml(string html, int course, string origin = TpuBaseUrl)
    {
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<TpuGroupOption>();
        string trimmedOrigin = origin.TrimEnd('/');

        foreach (Match m in AnyAnchorRegex().Matches(html))
        {
            string attrs = m.Groups[1].Value;
            var hrefMatch = GroupHrefAttrRegex().Match(attrs);
            if (!hrefMatch.Success) continue;

            string groupId = hrefMatch.Groups[2].Value;
            if (!seenIds.Add(groupId)) continue;

            string rawHref = WebUtility.HtmlDecode(hrefMatch.Groups[1].Value.Trim());
            string fullUrl = rawHref.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? rawHref
                : $"{trimmedOrigin}/{rawHref.TrimStart('/')}";

            string groupName = CleanHtmlText(m.Groups[2].Value);
            if (string.IsNullOrWhiteSpace(groupName)) continue;

            string specialty = TitleAttrRegex().Match(attrs) is { Success: true } tm
                ? CleanHtmlText(tm.Groups[1].Value)
                : string.Empty;

            list.Add(new TpuGroupOption(groupId, groupName, course, specialty, fullUrl));
        }

        return list;
    }

    public static TpuGroupContext ParseGroupContextHtml(string html)
    {
        int? schoolId = null;
        int? course = null;

        var bcMatch = BreadcrumbSchoolRegex().Match(html);
        if (bcMatch.Success)
        {
            if (int.TryParse(bcMatch.Groups[1].Value, CultureInfo.InvariantCulture, out int sid))
            {
                schoolId = sid;
            }
            if (bcMatch.Groups[2].Success && int.TryParse(bcMatch.Groups[2].Value, CultureInfo.InvariantCulture, out int c))
            {
                course = c;
            }
        }

        string? groupName = GroupTitleRegex().Match(html) is { Success: true } gm
            ? CleanHtmlText(gm.Groups[1].Value)
            : null;

        return new TpuGroupContext(schoolId, course, groupName);
    }

    public static async Task<List<TpuSchool>> FetchSchoolsAsync(bool forceRefresh = false, CancellationToken ct = default)
    {
        if (!forceRefresh && _schoolsCache is { Count: > 0 } cached)
        {
            return [.. cached];
        }

        await CatalogLock.WaitAsync(ct);
        try
        {
            if (!forceRefresh && _schoolsCache is { Count: > 0 } cachedInside)
            {
                return [.. cachedInside];
            }

            using var http = CreateHttpClient();
            string html = await http.GetStringAsync($"{TpuBaseUrl}/", ct);
            var schools = ParseSchoolsHtml(html);
            if (schools.Count > 0)
            {
                _schoolsCache = schools;
            }
            return [.. schools];
        }
        finally
        {
            CatalogLock.Release();
        }
    }

    public static async Task<List<TpuGroupOption>> FetchGroupsForSchoolAsync(int schoolId, bool forceRefresh = false, CancellationToken ct = default)
    {
        if (!forceRefresh && _groupsBySchoolCache.TryGetValue(schoolId, out var cached))
        {
            return [.. cached];
        }

        using var http = CreateHttpClient();
        string basePageUrl = $"{TpuBaseUrl}/site/department.html?id={schoolId}";
        string firstHtml = await http.GetStringAsync(basePageUrl, ct);

        var courses = ParseCourseNumbersHtml(firstHtml, schoolId);
        var byGroupId = new Dictionary<string, TpuGroupOption>(StringComparer.OrdinalIgnoreCase);

        foreach (var g in ParseGroupsHtml(firstHtml, course: 1))
        {
            byGroupId.TryAdd(g.GroupId, g);
        }

        var extraCourses = courses.Where(c => c > 1).ToList();
        if (extraCourses.Count > 0)
        {
            using var gate = new SemaphoreSlim(4, 4);
            var tasks = extraCourses.Select(async courseNum =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    string html = await http.GetStringAsync($"{basePageUrl}&cource={courseNum}", ct);
                    return ParseGroupsHtml(html, courseNum);
                }
                finally
                {
                    gate.Release();
                }
            }).ToList();

            var courseResults = await Task.WhenAll(tasks);
            foreach (var list in courseResults)
            {
                foreach (var g in list)
                {
                    if (byGroupId.TryGetValue(g.GroupId, out var existing))
                    {
                        if (g.Course < existing.Course)
                        {
                            byGroupId[g.GroupId] = g;
                        }
                    }
                    else
                    {
                        byGroupId[g.GroupId] = g;
                    }
                }
            }
        }

        var merged = byGroupId.Values.ToList();
        merged.Sort((a, b) =>
        {
            int cCmp = a.Course.CompareTo(b.Course);
            if (cCmp != 0) return cCmp;
            return RuCompare.Compare(a.GroupName, b.GroupName, CompareOptions.IgnoreCase);
        });

        _groupsBySchoolCache[schoolId] = merged;
        return [.. merged];
    }

    public static async Task<TpuGroupContext> ResolveGroupContextFromUrlAsync(string groupPageUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(groupPageUrl))
        {
            return new TpuGroupContext(null, null, null);
        }

        using var http = CreateHttpClient();
        string html = await http.GetStringAsync(new Uri(groupPageUrl.Trim()), ct);
        return ParseGroupContextHtml(html);
    }

    public static async Task<TpuSyncResult> SyncFromUrlAsync(string groupPageUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(groupPageUrl))
        {
            throw new InvalidOperationException("URL расписания ТПУ не задан");
        }

        var pageUri = new Uri(groupPageUrl.Trim());
        string origin = $"{pageUri.Scheme}://{pageUri.Authority}";

        var cookies = new CookieContainer();
        using var http = CreateHttpClient(cookies);

        string pageHtml = await http.GetStringAsync(pageUri, ct);

        var kalMatch = KalendarHashRegex().Match(pageHtml);
        if (!kalMatch.Success)
        {
            throw new InvalidOperationException("На странице ТПУ не найден идентификатор календаря (kalendar=...)");
        }
        string kal = kalMatch.Groups[1].Value;

        string groupLabel = GroupTitleRegex().Match(pageHtml) is { Success: true } gm
            ? gm.Groups[1].Value.Trim()
            : "ТПУ";

        var (anchorMonday, anchorIsEven) = ExtractParityFromHtml(pageHtml);

        // Fetch CSRF token from official iCal export modal
        using var modalReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"{origin}/app/modal/source.html?class=ZnJvbnRlbmRcY3J1ZFxleHBvcnRcR3JvdXBFeHBvcnRDcnVk&kalendar={Uri.EscapeDataString(kal)}"
        );
        modalReq.Headers.Add("X-Requested-With", "XMLHttpRequest");
        using var modalResp = await http.SendAsync(modalReq, ct);
        modalResp.EnsureSuccessStatusCode();
        string modalJsonStr = await modalResp.Content.ReadAsStringAsync(ct);

        using var modalJson = JsonDocument.Parse(modalJsonStr);
        string modalHtml = modalJson.RootElement.TryGetProperty("html", out var htmlProp)
            ? (htmlProp.GetString() ?? "")
            : "";

        var csrfMatch = CsrfInputRegex().Match(modalHtml);
        if (!csrfMatch.Success)
        {
            throw new InvalidOperationException("Не удалось получить CSRF-токен формы экспорта ТПУ");
        }
        string csrf = csrfMatch.Groups[1].Value;

        // Request month iCal export (variant_id=3)
        using var postReq = new HttpRequestMessage(
            HttpMethod.Post,
            $"{origin}/app/modal/update.html?class=ZnJvbnRlbmRcY3J1ZFxleHBvcnRcR3JvdXBFeHBvcnRDcnVk&kalendar={Uri.EscapeDataString(kal)}"
        );
        postReq.Headers.Add("X-Requested-With", "XMLHttpRequest");
        postReq.Content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_csrf"] = csrf,
            ["GroupExportForm[kalendar]"] = kal,
            ["GroupExportForm[variant_id]"] = "3",
            ["GroupExportForm[agree]"] = "1",
        });

        using var postResp = await http.SendAsync(postReq, ct);
        postResp.EnsureSuccessStatusCode();
        string postJsonStr = await postResp.Content.ReadAsStringAsync(ct);

        using var postJson = JsonDocument.Parse(postJsonStr);
        if (!postJson.RootElement.TryGetProperty("url", out var urlProp))
        {
            throw new InvalidOperationException("ТПУ не вернул ссылку на .ics файл");
        }

        string relOrAbsUrl = urlProp.GetString() ?? "";
        Uri icsUri = relOrAbsUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? new Uri(relOrAbsUrl)
            : new Uri($"{origin}{relOrAbsUrl}");

        string icsText = await http.GetStringAsync(icsUri, ct);
        var classes = ParseIcs(icsText);
        return new TpuSyncResult(groupLabel, classes, anchorMonday, anchorIsEven);
    }

    public static (DateOnly? AnchorMonday, bool? IsEven) ExtractParityFromHtml(string html)
    {
        var m = ParityBannerRegex().Match(html);
        if (!m.Success)
        {
            return (null, null);
        }

        if (!int.TryParse(m.Groups[1].Value, out int day) ||
            !RuMonths.TryGetValue(m.Groups[2].Value, out int month) ||
            !int.TryParse(m.Groups[3].Value, out int year))
        {
            return (null, null);
        }

        try
        {
            var dt = new DateOnly(year, month, day);
            bool isEven = !m.Groups[4].Value.StartsWith("неч", StringComparison.OrdinalIgnoreCase);
            return (RecurrenceService.MondayOfWeek(dt), isEven);
        }
        catch
        {
            return (null, null);
        }
    }

    public static List<ClassScheduleItem> ParseIcs(string icsContent, TimeZoneInfo? targetTz = null)
    {
        var tz = targetTz ?? TimeZoneInfo.Local;
        string normalized = icsContent.Replace("\r\n", "\n");
        // RFC 5545 line unfolding (CRLF + space/tab)
        normalized = Regex.Replace(normalized, @"\n[ \t]", "");

        var result = new List<ClassScheduleItem>();
        var dedup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool inEvent = false;
        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (string rawLine in normalized.Split('\n'))
        {
            string line = rawLine.TrimEnd('\r');
            if (line == "BEGIN:VEVENT")
            {
                inEvent = true;
                props.Clear();
                continue;
            }
            if (line == "END:VEVENT")
            {
                if (inEvent)
                {
                    var item = BuildItemFromEvent(props, tz);
                    if (item is not null)
                    {
                        string dedupKey = $"{item.ExactDateIso}|{item.SlotIndex}|{item.Title}|{item.Room}";
                        if (dedup.Add(dedupKey))
                        {
                            result.Add(item);
                        }
                    }
                }
                inEvent = false;
                props.Clear();
                continue;
            }
            if (!inEvent) continue;

            int colonIdx = line.IndexOf(':');
            if (colonIdx <= 0) continue;

            string rawKey = line[..colonIdx];
            int semiIdx = rawKey.IndexOf(';');
            string key = (semiIdx > 0 ? rawKey[..semiIdx] : rawKey).Trim();
            string val = line[(colonIdx + 1)..];
            props[key] = val;
        }

        return result;
    }

    private static ClassScheduleItem? BuildItemFromEvent(Dictionary<string, string> props, TimeZoneInfo tz)
    {
        if (!props.TryGetValue("DTSTART", out string? rawStart) ||
            !props.TryGetValue("SUMMARY", out string? rawSummary))
        {
            return null;
        }

        if (!TryParseIcsDateTime(rawStart, tz, out DateTime startLocal))
        {
            return null;
        }

        DateTime endLocal = startLocal.AddMinutes(95);
        if (props.TryGetValue("DTEND", out string? rawEnd) && TryParseIcsDateTime(rawEnd, tz, out DateTime parsedEnd))
        {
            endLocal = parsedEnd;
        }

        string title = UnescapeIcsText(rawSummary).Trim();
        if (string.IsNullOrWhiteSpace(title)) return null;

        string room = props.TryGetValue("LOCATION", out string? rawLoc)
            ? UnescapeIcsText(rawLoc).Trim()
            : string.Empty;

        string desc = props.TryGetValue("DESCRIPTION", out string? rawDesc)
            ? UnescapeIcsText(rawDesc)
            : string.Empty;

        string teacher = ExtractTeacher(desc, title, room);
        var dateOnly = DateOnly.FromDateTime(startLocal);

        string sticker = "mint";
        if (title.Contains("(Э)", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("(ЗЧ)", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("(ДФ)", StringComparison.OrdinalIgnoreCase) ||
            title.Contains("(КР)", StringComparison.OrdinalIgnoreCase))
        {
            sticker = "coral";
        }
        else if (title.Contains("ФКиС", StringComparison.OrdinalIgnoreCase) ||
                 title.Contains("Физ", StringComparison.OrdinalIgnoreCase))
        {
            sticker = "lavender";
        }

        int startMin = RecurrenceService.ToMinutes(startLocal.Hour, startLocal.Minute);
        int endMin = RecurrenceService.ToMinutes(endLocal.Hour, endLocal.Minute);
        if (endMin <= startMin)
        {
            endMin = Math.Min(1439, startMin + 95);
        }

        return new ClassScheduleItem
        {
            DayOfWeek = RecurrenceService.ToMondayZeroWeekday(dateOnly.DayOfWeek),
            SlotIndex = RecurrenceService.MapTimeToSlotIndex(startMin),
            Title = title,
            Room = room,
            Sticker = sticker,
            ParityRule = "all",
            IsEnabled = true,
            ExactDateIso = dateOnly.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Source = "tpu",
            Teacher = teacher,
            TimeLabel = RecurrenceService.FormatTimeRange(startMin, endMin),
            StartMinutes = startMin,
            EndMinutes = endMin,
        };
    }

    private static bool TryParseIcsDateTime(string raw, TimeZoneInfo tz, out DateTime localDt)
    {
        string s = raw.Trim();
        if (s.EndsWith("Z", StringComparison.OrdinalIgnoreCase) &&
            DateTime.TryParseExact(s[..^1], "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime utc))
        {
            localDt = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
            return true;
        }
        if (DateTime.TryParseExact(s, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime loc))
        {
            localDt = loc;
            return true;
        }
        localDt = default;
        return false;
    }

    private static string UnescapeIcsText(string input)
    {
        var sb = new StringBuilder(input.Length);
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (c == '\\' && i + 1 < input.Length)
            {
                char next = input[i + 1];
                if (next == 'n' || next == 'N')
                {
                    sb.Append('\n');
                    i++;
                    continue;
                }
                if (next == ',' || next == ';' || next == '\\' || next == '"')
                {
                    sb.Append(next);
                    i++;
                    continue;
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    private static string ExtractTeacher(string description, string title, string room)
    {
        if (string.IsNullOrWhiteSpace(description)) return string.Empty;

        foreach (string rawLine in description.Split('\n'))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (string.Equals(line, title, StringComparison.OrdinalIgnoreCase)) continue;
            if (!string.IsNullOrWhiteSpace(room) && string.Equals(line, room, StringComparison.OrdinalIgnoreCase)) continue;
            if (line.StartsWith("(", StringComparison.Ordinal) && line.EndsWith(")", StringComparison.Ordinal)) continue;
            // Skip group names like "8К53Т" or "8К51, 8К51Т..."
            if (Regex.IsMatch(line, @"^\d+[А-ЯЁA-Z0-9,\s]+$", RegexOptions.IgnoreCase) && !line.Contains('.')) continue;

            // Typical teacher name has initials like "Ануфриева Т. Н."
            if (line.Contains('.'))
            {
                return line;
            }
        }
        return string.Empty;
    }
}
