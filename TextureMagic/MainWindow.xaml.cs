using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using System.Windows.Threading;
using ImageMagick;
using Microsoft.Win32;

namespace TextureMagic;

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(125) };
    private string[] _files = [];
    private string? _lastPath;
    private CancellationTokenSource? _cancellation;
    private TextureBatch? _batch;
    private bool _closeRequested;

    public MainWindow()
    {
        InitializeComponent();

        int processors = Environment.ProcessorCount;
        WorkerCount.ItemsSource = Enumerable.Range(1, processors);
        WorkerCount.SelectedItem = processors;
        AvailableProcessors.Text = $"当前进程可用逻辑处理器：{processors}";
        _progressTimer.Tick += (_, _) => UpdateProgress();

        try
        {
            backgroundColorPicker.SelectedColor = SettingsStorage.Load().BackgroundColor;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            CurrentStatus.Text = "读取颜色设置失败，已使用默认颜色。";
        }
    }

    private void SelectFiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Title = "选择要处理的纹理文件",
            Filter = "纹理文件（PNG、DDS、YTD）|*.png;*.dds;*.ytd",
            InitialDirectory = _lastPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };

        if (dialog.ShowDialog(this) != true)
            return;

        SetSelectedFiles(dialog.FileNames, Path.GetDirectoryName(dialog.FileNames[0])!);
    }

    private async void SelectFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择包含纹理的文件夹",
            InitialDirectory = _lastPath ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != true)
            return;

        BatchSettings.IsEnabled = false;
        StartButton.IsEnabled = false;
        CurrentStatus.Text = "正在扫描文件夹及其子文件夹…";
        try
        {
            var files = await Task.Run(() => FindTextureFiles(dialog.FolderName));
            SetSelectedFiles(files, dialog.FolderName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            CurrentStatus.Text = "扫描文件夹失败。";
            MessageBox.Show(this, $"无法扫描文件夹：\n{error.Message}", "Texture Magic",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            BatchSettings.IsEnabled = true;
            StartButton.IsEnabled = _files.Length > 0;
        }
    }

    internal static string[] FindTextureFiles(string folder) =>
        Directory.EnumerateFiles(folder, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        })
        .Where(path => Path.GetExtension(path).Equals(".ytd", StringComparison.OrdinalIgnoreCase) ||
                       Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase) ||
                       Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
        .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private void SetSelectedFiles(string[] files, string folder)
    {
        _files = files.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        _lastPath = folder;
        SelectedPath.Text = folder;
        FilesFound.Text = $"已选择 {_files.Length} 个文件";
        ExportDdsFromYtd.Visibility = _files.Any(path =>
            Path.GetExtension(path).Equals(".ytd", StringComparison.OrdinalIgnoreCase))
            ? Visibility.Visible : Visibility.Collapsed;
        Progress.Value = 0;
        CurrentStatus.Text = _files.Length == 0 ? "没有找到 PNG、DDS 或 YTD 文件。" : "就绪";
        StartButton.IsEnabled = _files.Length > 0;
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_cancellation is not null)
        {
            RequestCancellation();
            return;
        }

        if (_files.Length == 0)
            return;

        var color = backgroundColorPicker.SelectedColor;
        var width = GetSelectedNumber(ResolutionPicker);
        var options = new BatchOptions(
            (int)WorkerCount.SelectedItem,
            ExportDdsFromYtd.IsChecked == true,
            Trim.IsChecked == true,
            Scale.IsChecked == true,
            FillBackgroundCheckBox.IsChecked == true,
            width,
            SquareCheckbox.IsChecked == true ? width : GetSelectedNumber(ResolutionPickerHeight),
            GetSelectedNumber(TextureBorderComboBox),
            CompressionPicker.SelectedIndex == 1 ? CompressionMethod.DXT5 : CompressionMethod.DXT1,
            color.R, color.G, color.B);

        using var cancellation = new CancellationTokenSource();
        var batch = new TextureBatch(_files, options);
        _cancellation = cancellation;
        _batch = batch;
        BatchSettings.IsEnabled = false;
        StartButton.Content = "取消";
        UpdateProgress();
        _progressTimer.Start();

        string outcome = "处理完成";
        string? batchError = null;
        try
        {
            await batch.RunAsync(cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            outcome = "处理已取消";
        }
        catch (Exception error)
        {
            outcome = "批处理失败";
            batchError = error.Message;
        }
        finally
        {
            _progressTimer.Stop();
            UpdateProgress();
            _batch = null;
            _cancellation = null;
            BatchSettings.IsEnabled = true;
            StartButton.Content = "开始处理";
            StartButton.IsEnabled = true;
        }

        if (_closeRequested)
        {
            Close();
            return;
        }

        var errors = batch.Errors.ToArray();
        if (errors.Length > 0 && outcome == "处理完成")
            outcome = "处理完成，部分文件失败";

        string summary = $"{outcome}。成功 {batch.CompletedFiles}/{batch.TotalFiles} 个文件，失败 {errors.Length} 个。";
        CurrentStatus.Text = summary;
        if (batchError is not null)
            summary += "\n\n" + batchError;
        if (errors.Length > 0)
        {
            summary += "\n\n" + string.Join("\n", errors.Take(5));
            if (errors.Length > 5)
                summary += $"\n另有 {errors.Length - 5} 个文件失败。";
        }

        MessageBox.Show(this, summary, "Texture Magic",
            MessageBoxButton.OK, errors.Length > 0 || batchError is not null
                ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    private void RequestCancellation()
    {
        _cancellation?.Cancel();
        StartButton.IsEnabled = false;
        CurrentStatus.Text = "正在取消，等待当前纹理处理结束…";
    }

    private void UpdateProgress()
    {
        if (_batch is not { } batch)
            return;

        int processed = batch.CompletedFiles + batch.Errors.Count;
        Progress.Value = 100.0 * processed / batch.TotalFiles;
        if (_cancellation?.IsCancellationRequested != true)
            CurrentStatus.Text = $"文件 {processed}/{batch.TotalFiles} · 已处理 {batch.CompletedTextures} 张纹理 · 正在处理 {batch.ActiveWorkers}/{batch.WorkerLimit} 项";
    }

    private static uint GetSelectedNumber(ComboBox picker) =>
        uint.Parse((string)((ComboBoxItem)picker.SelectedItem).Tag);

    private void Options_Changed(object sender, RoutedEventArgs e)
    {
        if (ResolutionPickerHeight is null)
            return;

        var trim = Trim.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TextureBorderText.Visibility = trim;
        TextureBorderComboBox.Visibility = trim;

        var dimensions = Scale.IsChecked == true || Trim.IsChecked == true
            ? Visibility.Visible : Visibility.Collapsed;
        ResolutionWidthText.Visibility = dimensions;
        ResolutionPicker.Visibility = dimensions;
        SquareCheckbox.Visibility = dimensions;
        var height = SquareCheckbox.IsChecked == true ? Visibility.Collapsed : dimensions;
        ResolutionHeightText.Visibility = height;
        ResolutionPickerHeight.Visibility = height;
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;

        if (_cancellation is not null)
        {
            _closeRequested = true;
            RequestCancellation();
            e.Cancel = true;
            return;
        }

        try
        {
            SettingsStorage.Save(new SettingsStorage { BackgroundColor = backgroundColorPicker.SelectedColor });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, $"无法保存颜色设置。\n\n{error.Message}", "Texture Magic",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
