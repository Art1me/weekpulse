using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using WeekPulse.Data;
using WeekPulse.Models;
using WeekPulse.Services;

namespace WeekPulse.Views;

public partial class TaskFilesDialog : Window
{
    private readonly WeekPulseDb _db;
    private readonly string _ownerKind;
    private readonly long _ownerId;

    public bool HasChanges { get; private set; }

    public TaskFilesDialog(WeekPulseDb db, string ownerKind, long ownerId, string taskTitle)
    {
        _db = db;
        _ownerKind = ownerKind;
        _ownerId = ownerId;

        InitializeComponent();
        SourceInitialized += (_, _) => DesktopPinHelper.ApplyToolWindowStyle(this);
        TxtTaskTitle.Text = string.IsNullOrWhiteSpace(taskTitle) ? "Задача" : taskTitle;
        RenderList();
    }

    private void RenderList()
    {
        FilesPanel.Children.Clear();
        var items = _db.GetAttachments(_ownerKind, _ownerId);

        if (items.Count == 0)
        {
            FilesPanel.Children.Add(new Border
            {
                Background = (System.Windows.Media.Brush)FindResource("CardBgBrush"),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 16, 12, 16),
                Child = new TextBlock
                {
                    Text = "Файлов пока нет — прикрепите методичку, документ, код или папку проекта",
                    FontSize = 11.5,
                    Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush"),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                },
            });
            return;
        }

        foreach (var att in items)
        {
            FilesPanel.Children.Add(BuildAttachmentRow(att));
        }
    }

    private UIElement BuildAttachmentRow(TaskAttachment att)
    {
        bool exists = File.Exists(att.FilePath) || Directory.Exists(att.FilePath);
        string icon = ResolveIcon(att.FilePath);

        var card = new Border
        {
            Background = (System.Windows.Media.Brush)FindResource("ActiveCardBgBrush"),
            BorderBrush = (System.Windows.Media.Brush)FindResource("BorderSoftBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(13),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 6),
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var iconText = new TextBlock
        {
            Text = icon,
            FontSize = 17,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        grid.Children.Add(iconText);

        var infoStack = new StackPanel
        {
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "Нажмите, чтобы открыть файл/папку",
        };
        infoStack.Children.Add(new TextBlock
        {
            Text = att.DisplayName,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (System.Windows.Media.Brush)FindResource("TextPrimaryBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        infoStack.Children.Add(new TextBlock
        {
            Text = exists ? att.FilePath : $"⚠ Не найден: {att.FilePath}",
            FontSize = 10.5,
            Foreground = exists
                ? (System.Windows.Media.Brush)FindResource("TextMutedBrush")
                : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(225, 29, 72)),
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        infoStack.MouseLeftButtonUp += (_, _) => OpenAttachment(att);
        Grid.SetColumn(infoStack, 1);
        grid.Children.Add(infoStack);

        var actions = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };

        var openBtn = new System.Windows.Controls.Button
        {
            Content = "Открыть",
            Height = 28,
            Padding = new Thickness(11, 0, 11, 0),
            FontSize = 11.5,
            Style = (Style)FindResource("FlatPillButton"),
            Background = (System.Windows.Media.Brush)FindResource("AccentSoftBrush"),
            Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush"),
            Margin = new Thickness(0, 0, 5, 0),
        };
        openBtn.Click += (_, _) => OpenAttachment(att);

        var revealBtn = new System.Windows.Controls.Button
        {
            Content = "📁",
            Height = 28,
            MinWidth = 30,
            Padding = new Thickness(7, 0, 7, 0),
            FontSize = 12,
            Style = (Style)FindResource("FlatPillButton"),
            Margin = new Thickness(0, 0, 5, 0),
            ToolTip = "Показать в Проводнике",
        };
        revealBtn.Click += (_, _) => RevealInExplorer(att);

        var delBtn = new System.Windows.Controls.Button
        {
            Content = "✕",
            Width = 28,
            Height = 28,
            Padding = new Thickness(0),
            FontSize = 12,
            Style = (Style)FindResource("FlatPillButton"),
            ToolTip = "Открепить (сам файл на диске останется)",
        };
        delBtn.Click += (_, _) =>
        {
            _db.DeleteAttachment(att.Id);
            HasChanges = true;
            TxtFileError.Visibility = Visibility.Collapsed;
            RenderList();
        };

        actions.Children.Add(openBtn);
        actions.Children.Add(revealBtn);
        actions.Children.Add(delBtn);
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        card.Child = grid;
        return card;
    }

    private void OpenAttachment(TaskAttachment att)
    {
        try
        {
            if (!File.Exists(att.FilePath) && !Directory.Exists(att.FilePath))
            {
                ShowError($"Файл или папка не найдены: {att.FilePath}");
                return;
            }
            Process.Start(new ProcessStartInfo(att.FilePath) { UseShellExecute = true });
            TxtFileError.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось открыть «{att.DisplayName}»: {ex.Message}");
        }
    }

    private void RevealInExplorer(TaskAttachment att)
    {
        try
        {
            if (Directory.Exists(att.FilePath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{att.FilePath}\"") { UseShellExecute = true });
            }
            else if (File.Exists(att.FilePath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{att.FilePath}\"") { UseShellExecute = true });
            }
            else
            {
                ShowError($"Файл или папка не найдены: {att.FilePath}");
            }
        }
        catch (Exception ex)
        {
            ShowError($"Не удалось открыть Проводник: {ex.Message}");
        }
    }

    private void ShowError(string msg)
    {
        TxtFileError.Text = msg;
        TxtFileError.Visibility = Visibility.Visible;
    }

    private static string ResolveIcon(string path)
    {
        if (Directory.Exists(path)) return "📁";
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".pdf" or ".doc" or ".docx" or ".txt" or ".md" or ".rtf" or ".odt" => "📄",
            ".ppt" or ".pptx" or ".xls" or ".xlsx" or ".csv" => "📊",
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".svg" or ".gif" or ".bmp" => "🖼",
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "📦",
            ".cs" or ".py" or ".js" or ".ts" or ".java" or ".cpp" or ".c" or ".h" or ".html" or ".css" or ".sql" or ".json" or ".xaml" => "💻",
            ".blend" or ".fig" or ".psd" or ".fbx" or ".obj" or ".stl" => "🎨",
            _ => "📎",
        };
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void AddFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Multiselect = true,
            Title = "Выберите файлы для задачи",
        };
        if (dlg.ShowDialog(this) == true)
        {
            foreach (string path in dlg.FileNames)
            {
                _db.AddAttachment(_ownerKind, _ownerId, path);
            }
            HasChanges = true;
            TxtFileError.Visibility = Visibility.Collapsed;
            RenderList();
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog
        {
            Multiselect = true,
            Title = "Выберите папку для задачи",
        };
        if (dlg.ShowDialog(this) == true)
        {
            foreach (string folder in dlg.FolderNames)
            {
                _db.AddAttachment(_ownerKind, _ownerId, folder);
            }
            HasChanges = true;
            TxtFileError.Visibility = Visibility.Collapsed;
            RenderList();
        }
    }

    private void DropZone_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void DropZone_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop) &&
            e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] dropped)
        {
            foreach (string path in dropped)
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    _db.AddAttachment(_ownerKind, _ownerId, path);
                    HasChanges = true;
                }
            }
            TxtFileError.Visibility = Visibility.Collapsed;
            RenderList();
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = HasChanges;
        Close();
    }
}
