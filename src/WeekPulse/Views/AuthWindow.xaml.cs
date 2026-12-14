using System.Windows;
using System.Windows.Input;
using WeekPulse.Data;
using WeekPulse.Models;
using WeekPulse.Services;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace WeekPulse.Views;

public partial class AuthWindow : Window
{
    private static readonly SolidColorBrush ErrorBrush = new(Color.FromRgb(0xE1, 0x1D, 0x48));

    private readonly WeekPulseDb _db;
    private readonly SyncService _syncService;
    private bool _isRegisterMode;
    private bool _isServerPanelOpen;
    private bool _isBusy;

    public AuthWindow(WeekPulseDb db, SyncService syncService)
    {
        InitializeComponent();
        _db = db;
        _syncService = syncService;

        SyncConfig cfg = _db.GetSyncConfig();
        TxtServerUrl.Text = string.IsNullOrWhiteSpace(cfg.ServerUrl)
            ? "http://192.168.31.217:8443"
            : cfg.ServerUrl;
        if (!string.IsNullOrWhiteSpace(cfg.Username))
        {
            TxtUsername.Text = cfg.Username;
        }

        UpdateServerToggleLabel();
        SetMode(isRegister: false);
        Loaded += (_, _) => TxtUsername.Focus();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_isBusy)
        {
            e.Handled = true;
            DialogResult = false;
            Close();
        }
    }

    private void BtnTabLogin_Click(object sender, RoutedEventArgs e) => SetMode(isRegister: false);

    private void BtnTabRegister_Click(object sender, RoutedEventArgs e) => SetMode(isRegister: true);

    private void SetMode(bool isRegister)
    {
        _isRegisterMode = isRegister;

        if (isRegister)
        {
            BtnTabLogin.Background = Brushes.Transparent;
            BtnTabLogin.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
            BtnTabRegister.SetResourceReference(BackgroundProperty, "PurpleGradBrush");
            BtnTabRegister.Foreground = Brushes.White;
        }
        else
        {
            BtnTabLogin.SetResourceReference(BackgroundProperty, "PurpleGradBrush");
            BtnTabLogin.Foreground = Brushes.White;
            BtnTabRegister.Background = Brushes.Transparent;
            BtnTabRegister.SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        }

        PanelConfirmPassword.Visibility = isRegister ? Visibility.Visible : Visibility.Collapsed;
        BtnSubmit.Content = isRegister ? "Создать аккаунт" : "Войти и синхронизировать";
        ClearStatus();
    }

    private void BtnToggleServer_Click(object sender, RoutedEventArgs e)
    {
        _isServerPanelOpen = !_isServerPanelOpen;
        PanelServerSettings.Visibility = _isServerPanelOpen ? Visibility.Visible : Visibility.Collapsed;
        UpdateServerToggleLabel();
    }

    private void UpdateServerToggleLabel()
    {
        string raw = TxtServerUrl.Text.Trim();
        string displayHost = string.IsNullOrWhiteSpace(raw) ? "не указан" : raw;
        string normalized = raw;
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                normalized = SyncService.NormalizeServerUrl(raw);
                if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
                {
                    displayHost = uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
                }
            }
            catch
            {
                // Keep raw text while user is typing
            }
        }

        string chevron = _isServerPanelOpen ? "▴" : "▾";
        BtnToggleServer.Content = $"Сервер синхронизации · {displayHost} {chevron}";
        TxtMobileUrlHint.Text = string.IsNullOrWhiteSpace(normalized)
            ? "Укажите URL сервера для синхронизации с телефоном"
            : $"Мобильная версия: {normalized}/weekpulse";
    }

    private void TxtServerUrl_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        UpdateServerToggleLabel();

    private void TxtUsername_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        HintUsername.Visibility = string.IsNullOrEmpty(TxtUsername.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TxtPassword_PasswordChanged(object sender, RoutedEventArgs e)
    {
        HintPassword.Visibility = string.IsNullOrEmpty(TxtPassword.Password) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void TxtConfirmPassword_PasswordChanged(object sender, RoutedEventArgs e)
    {
        HintConfirmPassword.Visibility = string.IsNullOrEmpty(TxtConfirmPassword.Password) ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void BtnSubmit_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        string username = TxtUsername.Text.Trim();
        string password = TxtPassword.Password;
        string confirm = TxtConfirmPassword.Password;
        string serverUrl = TxtServerUrl.Text.Trim();

        if (username.Length < 3)
        {
            ShowStatus("Логин должен содержать минимум 3 символа.", isError: true);
            TxtUsername.Focus();
            return;
        }
        if (password.Length < 4)
        {
            ShowStatus("Пароль должен содержать минимум 4 символа.", isError: true);
            TxtPassword.Focus();
            return;
        }
        if (_isRegisterMode && !string.Equals(password, confirm, StringComparison.Ordinal))
        {
            ShowStatus("Пароли не совпадают.", isError: true);
            TxtConfirmPassword.Focus();
            return;
        }

        SetBusy(true);
        ShowStatus(_isRegisterMode ? "Создание аккаунта…" : "Выполняется вход…", isError: false);

        try
        {
            if (_isRegisterMode)
            {
                await _syncService.RegisterAsync(serverUrl, username, password);
            }
            else
            {
                await _syncService.LoginAsync(serverUrl, username, password);
            }

            ShowStatus("Первичная синхронизация…", isError: false);
            try
            {
                await _syncService.SyncNowAsync();
            }
            catch
            {
                // Keep saved credentials and continue to MainWindow, which retries automatically
            }

            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, isError: true);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void BtnContinueOffline_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;

        string? normalizedUrl = null;
        string raw = TxtServerUrl.Text.Trim();
        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                normalizedUrl = SyncService.NormalizeServerUrl(raw);
            }
            catch
            {
                // Ignore invalid custom URL when skipping offline
            }
        }

        _db.MarkAuthPromptSeen(normalizedUrl);
        DialogResult = true;
        Close();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        DialogResult = false;
        Close();
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        BtnSubmit.IsEnabled = !busy;
        BtnContinueOffline.IsEnabled = !busy;
        BtnTabLogin.IsEnabled = !busy;
        BtnTabRegister.IsEnabled = !busy;
        BtnClose.IsEnabled = !busy;
        TxtUsername.IsEnabled = !busy;
        TxtPassword.IsEnabled = !busy;
        TxtConfirmPassword.IsEnabled = !busy;
        TxtServerUrl.IsEnabled = !busy;
    }

    private void ShowStatus(string message, bool isError)
    {
        LblStatus.Text = message;
        LblStatus.Visibility = Visibility.Visible;
        if (isError)
        {
            LblStatus.Foreground = ErrorBrush;
        }
        else
        {
            LblStatus.SetResourceReference(ForegroundProperty, "TextMutedBrush");
        }
    }

    private void ClearStatus()
    {
        LblStatus.Text = string.Empty;
        LblStatus.Visibility = Visibility.Collapsed;
    }
}
