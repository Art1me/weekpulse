using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using WeekPulse.Data;
using WeekPulse.Models;

namespace WeekPulse.Services;

public sealed class SyncService
{
    private static readonly HttpClient SharedHttp = new()
    {
        Timeout = TimeSpan.FromSeconds(10),
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly WeekPulseDb _db;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _syncLock = new(1, 1);

    public SyncService(WeekPulseDb db, HttpClient? httpClient = null)
    {
        _db = db;
        _http = httpClient ?? SharedHttp;
    }

    public Task<SyncConfig> RegisterAsync(
        string serverUrl, string username, string password, CancellationToken ct = default) =>
        AuthenticateAsync("register", serverUrl, username, password, ct);

    public Task<SyncConfig> LoginAsync(
        string serverUrl, string username, string password, CancellationToken ct = default) =>
        AuthenticateAsync("login", serverUrl, username, password, ct);

    private async Task<SyncConfig> AuthenticateAsync(
        string endpoint,
        string serverUrl,
        string username,
        string password,
        CancellationToken ct)
    {
        string baseUrl = NormalizeServerUrl(serverUrl);
        string cleanUser = username.Trim();
        if (cleanUser.Length < 3)
        {
            throw new InvalidOperationException("Логин должен содержать минимум 3 символа.");
        }
        if (password.Length < 4)
        {
            throw new InvalidOperationException("Пароль должен содержать минимум 4 символа.");
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/weekpulse/auth/{endpoint}")
        {
            Content = JsonContent.Create(new SyncAuthRequestDto { Username = cleanUser, Password = password }),
        };

        using HttpResponseMessage resp = await SendAsync(req, ct).ConfigureAwait(false);
        string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode == HttpStatusCode.Conflict)
            {
                throw new InvalidOperationException("Такой логин уже занят.");
            }
            if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                throw new InvalidOperationException("Неверный логин или пароль.");
            }
            throw new InvalidOperationException(ExtractErrorDetail(body, resp.StatusCode));
        }

        SyncAuthResponseDto? auth = JsonSerializer.Deserialize<SyncAuthResponseDto>(body, JsonOpts);
        if (auth is null || string.IsNullOrWhiteSpace(auth.Token))
        {
            throw new InvalidOperationException("Сервер вернул пустой токен авторизации.");
        }

        await _syncLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var cfg = new SyncConfig
            {
                ServerUrl = baseUrl,
                Username = auth.Username,
                Token = auth.Token,
                Cursor = 0,
                LastSyncIso = string.Empty,
                AuthPromptSeen = true,
            };
            _db.SaveSyncConfig(cfg);
            _db.MarkAllDirtyForFullPush();
            return cfg;
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        SyncConfig cfg = _db.GetSyncConfig();
        if (cfg.IsSignedIn && !string.IsNullOrWhiteSpace(cfg.ServerUrl))
        {
            try
            {
                string baseUrl = NormalizeServerUrl(cfg.ServerUrl);
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/weekpulse/auth/logout");
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Token);
                using var _ = await _http.SendAsync(req, ct).ConfigureAwait(false);
            }
            catch
            {
                // Best-effort logout if phone is offline
            }
        }

        await _syncLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            cfg.Token = string.Empty;
            cfg.Username = string.Empty;
            cfg.Cursor = 0;
            cfg.LastSyncIso = string.Empty;
            cfg.AuthPromptSeen = true;
            _db.SaveSyncConfig(cfg);
            _db.MarkAllDirtyForFullPush();
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public async Task<SyncResult> SyncNowAsync(CancellationToken ct = default)
    {
        await _syncLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            SyncConfig cfg = _db.GetSyncConfig();
            if (!cfg.IsSignedIn)
            {
                throw new InvalidOperationException("Аккаунт синхронизации не подключён.");
            }

            string baseUrl = NormalizeServerUrl(cfg.ServerUrl);
            SyncChangesDto pending = _db.ExportPendingSyncChanges();
            var payload = new SyncRequestDto
            {
                SinceVer = cfg.Cursor,
                Changes = pending,
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/weekpulse/sync")
            {
                Content = JsonContent.Create(payload),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.Token);

            using HttpResponseMessage resp = await SendAsync(req, ct).ConfigureAwait(false);
            string body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            if (resp.StatusCode == HttpStatusCode.Unauthorized)
            {
                cfg.Token = string.Empty;
                cfg.Cursor = 0;
                _db.SaveSyncConfig(cfg);
                _db.MarkAllDirtyForFullPush();
                throw new InvalidOperationException("Сессия истекла — войдите снова в настройках.");
            }

            if (!resp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(ExtractErrorDetail(body, resp.StatusCode));
            }

            SyncResponseDto? syncResp = JsonSerializer.Deserialize<SyncResponseDto>(body, JsonOpts);
            if (syncResp is null)
            {
                throw new InvalidOperationException("Некорректный ответ синхронизации от сервера.");
            }

            return _db.ApplySyncResponse(pending, syncResp);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public static string NormalizeServerUrl(string raw)
    {
        string trimmed = raw.Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            throw new InvalidOperationException("Укажите адрес сервера.");
        }
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = $"http://{trimmed}";
        }
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out _))
        {
            throw new InvalidOperationException("Некорректный URL сервера.");
        }
        return trimmed;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        try
        {
            return await _http.SendAsync(req, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("Нет связи с сервером синхронизации.", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("Превышено время ожидания ответа от сервера.", ex);
        }
    }

    private static string ExtractErrorDetail(string body, HttpStatusCode statusCode)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("detail", out var detailProp))
            {
                string? detail = detailProp.GetString();
                if (!string.IsNullOrWhiteSpace(detail))
                {
                    return $"Ошибка сервера ({(int)statusCode}): {detail}";
                }
            }
        }
        catch
        {
            // Ignore malformed error body
        }
        return $"Ошибка сервера HTTP {(int)statusCode}.";
    }
}
