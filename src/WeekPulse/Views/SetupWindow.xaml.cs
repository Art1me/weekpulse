using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using WeekPulse.Services;

namespace WeekPulse.Views;

public enum SetupWindowMode
{
    Install,
    Uninstall,
}

public partial class SetupWindow : Window
{
    private readonly SetupWindowMode _mode;

    public SetupWindow(SetupWindowMode mode)
    {
        _mode = mode;
        InitializeComponent();

        if (_mode == SetupWindowMode.Uninstall)
        {
            Title = "Удаление WeekPulse";
            TxtHeaderTitle.Text = "Удаление WeekPulse";
            TxtHeaderSub.Text = "Удаление программы с рабочего стола и из меню «Пуск»";
            InstallPanel.Visibility = Visibility.Collapsed;
            UninstallPanel.Visibility = Visibility.Visible;

            string dir = Path.GetDirectoryName(Environment.ProcessPath) ?? SetupService.DefaultInstallDir;
            TxtUninstallDir.Text = $"Папка программы: {dir}";
        }
        else
        {
            TxtInstallDir.Text = SetupService.DefaultInstallDir;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Выберите папку для установки WeekPulse",
            InitialDirectory = Directory.Exists(TxtInstallDir.Text)
                ? TxtInstallDir.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        };
        if (dlg.ShowDialog(this) == true)
        {
            string selected = dlg.FolderName.TrimEnd('\\');
            if (!selected.EndsWith("WeekPulse", StringComparison.OrdinalIgnoreCase))
            {
                selected = Path.Combine(selected, "WeekPulse");
            }
            TxtInstallDir.Text = selected;
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        string? sourceExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(sourceExe) || !File.Exists(sourceExe))
        {
            LblInstallStatus.Text = "Ошибка: не удалось определить путь к установщику.";
            return;
        }

        string installDir = TxtInstallDir.Text.Trim();
        if (string.IsNullOrWhiteSpace(installDir))
        {
            LblInstallStatus.Text = "Укажите папку для установки.";
            return;
        }

        var options = new InstallOptions(
            installDir,
            ChkDesktopShortcut.IsChecked == true,
            ChkStartMenuShortcut.IsChecked == true,
            ChkAutostart.IsChecked == true,
            RegisterWindowsIntegration: true
        );
        bool launchAfter = ChkLaunchAfter.IsChecked == true;

        BtnInstall.IsEnabled = false;
        BtnInstall.Content = "Установка…";
        LblInstallStatus.Text = "Копирование файлов и создание ярлыков…";

        try
        {
            var result = await Task.Run(() => SetupService.Install(sourceExe, options));
            LblInstallStatus.Text = $"✓ Установлено в {Path.GetDirectoryName(result.InstalledExePath)}";

            if (launchAfter)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = result.InstalledExePath,
                    Arguments = "--mode widget",
                    WorkingDirectory = Path.GetDirectoryName(result.InstalledExePath)!,
                    UseShellExecute = false,
                });
            }

            Close();
        }
        catch (Exception ex)
        {
            LblInstallStatus.Text = $"Ошибка установки: {ex.Message}";
            BtnInstall.IsEnabled = true;
            BtnInstall.Content = "Установить WeekPulse";
        }
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        string installDir = Path.GetDirectoryName(Environment.ProcessPath) ?? SetupService.DefaultInstallDir;
        bool removeData = ChkRemoveData.IsChecked == true;

        BtnUninstall.IsEnabled = false;
        BtnUninstall.Content = "Удаление…";
        LblUninstallStatus.Text = "Удаление ярлыков и записей Windows…";

        try
        {
            await Task.Run(() => SetupService.Uninstall(installDir, removeData, removeWindowsIntegration: true));
            Close();
        }
        catch (Exception ex)
        {
            LblUninstallStatus.Text = $"Ошибка удаления: {ex.Message}";
            BtnUninstall.IsEnabled = true;
            BtnUninstall.Content = "Удалить WeekPulse";
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}