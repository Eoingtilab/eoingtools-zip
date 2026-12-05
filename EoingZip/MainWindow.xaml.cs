using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using EoingZip.Models;
using EoingZip.ViewModels;

namespace EoingZip;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource _cts = new();
    private ViewModels.MainViewModel? _vm;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnWindowLoaded;
    }

    private ViewModels.MainViewModel Vm =>
        _vm ??= (ViewModels.MainViewModel)DataContext;

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        _vm ??= (ViewModels.MainViewModel)DataContext;
        ApplyModeAppearance();

        // 탐색기 컨텍스트 메뉴가 전달한 요청을 먼저 적용한다.
        var shellRequest = ((App)Application.Current).PendingShellRequest;
        if (shellRequest != null)
        {
            await ApplyShellRequestAsync(shellRequest);
            return;
        }

        // 탐색기 메뉴나 다른 경로로 파일이 전달된 경우 바로 반영한다.
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var input = ResolveCommandLineInput(args);
        if (input != null)
        {
            await ApplyShellRequestAsync(input);
        }
    }

    /// <summary>
    /// 명령줄로 전달된 경로를 처리 방식으로 바꿉니다.
    /// 압축파일은 열고, 그 밖의 파일이나 폴더는 새 압축파일로 만듭니다.
    /// </summary>
    internal static ShellRequest? ResolveCommandLineInput(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return null;

        string? explicitMode = null;
        var pathArgs = new List<string>();
        foreach (var a in args)
        {
            if (string.IsNullOrWhiteSpace(a)) continue;
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                explicitMode = a[2..].ToLowerInvariant();
                continue;
            }
            pathArgs.Add(a);
        }

        var existingPaths = pathArgs
            .Where(p => System.IO.File.Exists(p) || System.IO.Directory.Exists(p))
            .ToList();
        if (existingPaths.Count == 0) return null;

        if (!string.IsNullOrEmpty(explicitMode))
        {
            return explicitMode switch
            {
                "extract-here" or "extract-smart" or "extract-folder" or "extract" =>
                    new ShellRequest(explicitMode, existingPaths),
                "compress-zip" or "compress-7z" or "compress" =>
                    new ShellRequest(explicitMode, existingPaths),
                _ => null
            };
        }

        var files = existingPaths.Where(System.IO.File.Exists).ToList();
        if (files.Count > 0)
        {
            var archive = files.FirstOrDefault(IsArchiveFile);
            if (archive != null) return new ShellRequest("extract", new[] { archive });
        }

        var folders = existingPaths.Where(System.IO.Directory.Exists).ToList();
        if (folders.Count > 0)
        {
            return new ShellRequest("compress", folders);
        }

        // 압축파일이 아닌 일반 파일도 새 압축파일의 대상으로 삼는다.
        if (files.Count > 0)
        {
            return new ShellRequest("compress", files);
        }

        return null;
    }

    private async Task ApplyShellRequestAsync(ShellRequest request)
    {
        if (request.IsCompress)
        {
            // 새 압축파일 만들기 모드로 전환하고 선택 항목을 넣는다.
            Vm.Mode = ViewModels.WorkMode.CreateArchive;
            ApplyModeAppearance();
            Vm.AddNewArchiveSources(request.Paths);

            var name = GetSourceName(request.Paths[0]);
            if (!string.IsNullOrEmpty(name))
                Vm.NewArchiveName = name;

            if (request.IsImmediateCompressZip)
            {
                Vm.NewArchiveFormat = ViewModels.ArchiveFormat.Zip;
                await Vm.ExecuteCreateArchiveAsync(_cts.Token);
                return;
            }
            if (request.IsImmediateCompress7z)
            {
                Vm.NewArchiveFormat = ViewModels.ArchiveFormat.SevenZip;
                await Vm.ExecuteCreateArchiveAsync(_cts.Token);
                return;
            }

            Vm.StatusText = $"{request.Paths.Count}개 항목으로 새 압축파일을 만듭니다.";
            return;
        }

        if (request.IsExtract)
        {
            var archive = request.Paths.FirstOrDefault(IsArchiveFile);
            if (archive == null)
            {
                Vm.StatusText = "압축파일을 찾을 수 없습니다.";
                return;
            }

            await OpenArchiveAsync(archive);

            if (request.IsImmediateExtractHere)
            {
                Vm.ExtractTarget = ViewModels.ExtractTarget.Here;
                await ExecuteExtractSafelyAsync();
            }
            else if (request.IsImmediateExtractSmart)
            {
                Vm.ExtractTarget = ViewModels.ExtractTarget.Smart;
                await ExecuteExtractSafelyAsync();
            }
            else if (request.IsImmediateExtractFolder)
            {
                Vm.ExtractTarget = ViewModels.ExtractTarget.FolderNamed;
                await ExecuteExtractSafelyAsync();
            }
        }
    }

    private static bool IsArchiveFile(string path)
    {
        var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
        return ext is ".zip" or ".7z" or ".rar" or ".tar" or ".gz" or ".bz2" or ".xz";
    }

    /// <summary>
    /// 압축파일 이름의 기본값을 정합니다.
    /// 폴더 이름은 확장자를 제거하지 않는다(점 있는 폴더 이름도 그대로 쓴다).
    /// </summary>
    private static string GetSourceName(string path)
    {
        if (System.IO.Directory.Exists(path))
            return System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));

        return System.IO.Path.GetFileNameWithoutExtension(path);
    }

    private void ApplyModeAppearance()
    {
        var isOpen = Vm.IsOpenMode;

        // 선택된 모드는 진한 배경으로 구분한다.
        OpenModeButton.Background = isOpen
            ? (System.Windows.Media.Brush)FindResource("NalaApps.Brush.Surface")
            : System.Windows.Media.Brushes.Transparent;
        OpenModeButton.Foreground = isOpen
            ? (System.Windows.Media.Brush)FindResource("NalaApps.Brush.TextStrong")
            : (System.Windows.Media.Brush)FindResource("NalaApps.Brush.TextMuted");

        CreateModeButton.Background = !isOpen
            ? (System.Windows.Media.Brush)FindResource("NalaApps.Brush.Surface")
            : System.Windows.Media.Brushes.Transparent;
        CreateModeButton.Foreground = !isOpen
            ? (System.Windows.Media.Brush)FindResource("NalaApps.Brush.TextStrong")
            : (System.Windows.Media.Brush)FindResource("NalaApps.Brush.TextMuted");
    }

    private void OnOpenModeClick(object sender, RoutedEventArgs e)
    {
        Vm.Mode = ViewModels.WorkMode.OpenArchive;
        ApplyModeAppearance();
    }

    private void OnCreateModeClick(object sender, RoutedEventArgs e)
    {
        Vm.Mode = ViewModels.WorkMode.CreateArchive;
        ApplyModeAppearance();
    }

    // ------------------------------------------------------------------
    // 압축파일 열기
    // ------------------------------------------------------------------

    private async void OnOpenArchiveClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = false,
            Title = "압축파일을 선택하세요",
            Filter = "압축 파일|*.zip;*.7z;*.rar;*.tar;*.gz;*.bz2;*.xz|모든 파일|*.*"
        };
        if (dlg.ShowDialog() == true)
            await OpenArchiveAsync(dlg.FileName);
    }

    private async Task OpenArchiveAsync(string archivePath)
    {
        try
        {
            await Vm.OpenArchiveAsync(archivePath, _cts.Token);
        }
        catch (UnauthorizedAccessException)
        {
            MessageBox.Show("암호가 올바르지 않습니다. 암호를 입력한 뒤 다시 열어 주세요.",
                "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"압축파일을 열지 못했습니다.\n\n{ex.Message}",
                "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnExtractClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await Vm.ExecuteOpenArchiveAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            Vm.StatusText = $"압축 해제에 실패했습니다: {ex.Message}";
        }
    }

    // ------------------------------------------------------------------
    // 새로 압축하기
    // ------------------------------------------------------------------

    private void OnAddFilesClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Multiselect = true,
            Title = "압축할 파일을 선택하세요",
            Filter = "모든 파일|*.*"
        };
        if (dlg.ShowDialog() == true)
            Vm.AddNewArchiveSources(dlg.FileNames);
    }

    private void OnAddFolderClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "압축할 폴더를 선택하세요",
            Multiselect = true
        };
        if (dlg.ShowDialog() == true)
            Vm.AddNewArchiveSources(dlg.FolderNames);
    }

    private void OnRemoveSourceClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.CommandParameter is string path)
            Vm.RemoveNewArchiveSource(path);
    }

    private async void OnCreateArchiveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await Vm.ExecuteCreateArchiveAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            Vm.StatusText = $"압축에 실패했습니다: {ex.Message}";
        }
    }

    // ------------------------------------------------------------------
    // 공통
    // ------------------------------------------------------------------

    private void OnChangeDestinationClick(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "저장할 폴더를 선택하세요",
            Multiselect = false
        };
        if (dlg.ShowDialog() == true)
            Vm.DestinationFolder = dlg.FolderName;
    }

    private void OnCancelJobClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.CommandParameter is Guid jobId)
            Vm.CancelJob(jobId);
    }

    private void OnClearArchiveClick(object sender, RoutedEventArgs e)
    {
        Vm.ClearCurrentArchive();
    }

    private async void OnTestArchiveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var (ok, error) = await Vm.TestCurrentArchiveAsync(_cts.Token);
            if (ok)
            {
                MessageBox.Show("압축파일 무결성 검사를 통과했습니다. 손상된 항목이 없습니다.",
                    "어잉집", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show($"무결성 검사에 실패했습니다.\n\n{error}",
                    "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            Vm.StatusText = $"무결성 검사 실패: {ex.Message}";
        }
    }

    private void OnClearSourcesClick(object sender, RoutedEventArgs e)
    {
        Vm.ClearNewArchiveSources();
    }

    private void OnResetDestinationClick(object sender, RoutedEventArgs e)
    {
        Vm.DestinationFolder = null;
        Vm.StatusText = "저장 위치를 원본 폴더 기준으로 되돌렸습니다.";
    }

    private void OnOpenResultFolderClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.CommandParameter is CompressionJob job)
            Vm.OpenResultFolder(job);
    }

    private void OnCopyResultPathClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.CommandParameter is CompressionJob job)
            Vm.CopyResultPath(job);
    }

    private async void OnRetryJobClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button button && button.CommandParameter is CompressionJob job)
        {
            try
            {
                Vm.RetryJob(job.Id);
                await Vm.ExecuteJobAsync(job, _cts.Token);
            }
            catch (Exception ex)
            {
                Vm.StatusText = $"재시도 실패: {ex.Message}";
            }
        }
    }

    private void OnSplitLimitChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_vm == null) return;
        if (sender is ComboBox combo && combo.SelectedItem is ComboBoxItem item &&
            long.TryParse(item.Tag?.ToString(), out var mb))
        {
            Vm.SplitSizeLimit = mb * 1024L * 1024L;
        }
    }

    private void OnAddFilesAndSwitchClick(object sender, RoutedEventArgs e)
    {
        Vm.Mode = ViewModels.WorkMode.CreateArchive;
        ApplyModeAppearance();
        OnAddFilesClick(sender, e);
    }

    private void OnAddFolderAndSwitchClick(object sender, RoutedEventArgs e)
    {
        Vm.Mode = ViewModels.WorkMode.CreateArchive;
        ApplyModeAppearance();
        OnAddFolderClick(sender, e);
    }

    private void OnClearCurrentClick(object sender, RoutedEventArgs e)
    {
        if (Vm.IsOpenMode) Vm.ClearCurrentArchive();
        else Vm.ClearNewArchiveSources();
    }

    private void OnExitClick(object sender, RoutedEventArgs e) => Close();

    private async void OnExtractSmartClick(object sender, RoutedEventArgs e)
    {
        Vm.ExtractTarget = ViewModels.ExtractTarget.Smart;
        await ExecuteExtractSafelyAsync();
    }

    private async void OnExtractHereClick(object sender, RoutedEventArgs e)
    {
        Vm.ExtractTarget = ViewModels.ExtractTarget.Here;
        await ExecuteExtractSafelyAsync();
    }

    private async void OnExtractFolderNamedClick(object sender, RoutedEventArgs e)
    {
        Vm.ExtractTarget = ViewModels.ExtractTarget.FolderNamed;
        await ExecuteExtractSafelyAsync();
    }

    private async void OnExtractOtherClick(object sender, RoutedEventArgs e)
    {
        OnChangeDestinationClick(sender, e);
        if (!string.IsNullOrEmpty(Vm.DestinationFolder))
        {
            Vm.ExtractTarget = ViewModels.ExtractTarget.Other;
            await ExecuteExtractSafelyAsync();
        }
    }

    private async Task ExecuteExtractSafelyAsync()
    {
        try
        {
            await Vm.ExecuteOpenArchiveAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            Vm.StatusText = $"압축 해제에 실패했습니다: {ex.Message}";
        }
    }

    private void OnPromptPasswordClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Window
        {
            Title = "암호 설정 (이번 작업에만 사용)",
            Width = 360,
            Height = 185,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            FontFamily = (System.Windows.Media.FontFamily)FindResource("NalaApps.FontFamily"),
            Background = (System.Windows.Media.Brush)FindResource("NalaApps.Brush.AppBackground")
        };

        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = "암호를 입력하세요 (비우면 암호 해제):",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 8)
        });

        var pwBox = new PasswordBox { MinHeight = 32, Padding = new Thickness(8, 5, 8, 5) };
        if (!string.IsNullOrEmpty(Vm.Password))
            pwBox.Password = Vm.Password;
        panel.Children.Add(pwBox);

        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };
        var okBtn = new Button
        {
            Content = "확인",
            MinWidth = 76,
            MinHeight = 30,
            IsDefault = true,
            Style = (Style)FindResource("NalaApps.PrimaryButton"),
            Margin = new Thickness(0, 0, 8, 0)
        };
        var cancelBtn = new Button
        {
            Content = "취소",
            MinWidth = 76,
            MinHeight = 30,
            IsCancel = true,
            Style = (Style)FindResource("NalaApps.SecondaryButton")
        };
        okBtn.Click += (_, _) => { dialog.DialogResult = true; dialog.Close(); };
        btnRow.Children.Add(okBtn);
        btnRow.Children.Add(cancelBtn);
        panel.Children.Add(btnRow);

        dialog.Content = panel;
        pwBox.Focus();

        if (dialog.ShowDialog() == true)
        {
            Vm.Password = string.IsNullOrEmpty(pwBox.Password) ? null : pwBox.Password;
            Vm.StatusText = Vm.HasPassword ? "이번 작업에 암호가 설정되었습니다." : "암호가 해제되었습니다.";
        }
    }

    private void OnSetFormatMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item && item.Tag is string tag)
        {
            Vm.NewArchiveFormat = tag == "SevenZip"
                ? ViewModels.ArchiveFormat.SevenZip
                : ViewModels.ArchiveFormat.Zip;
            Vm.StatusText = $"압축 형식을 {(tag == "SevenZip" ? "7z" : "ZIP")}으로 설정했습니다.";
        }
    }

    private void OnSetLevelMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item && item.Tag is string tag)
        {
            Vm.CompressionLevel = tag switch
            {
                "Fast" => Services.CompressionLevel.Fast,
                "Maximum" => Services.CompressionLevel.Maximum,
                _ => Services.CompressionLevel.Normal
            };
            Vm.StatusText = $"압축 속도를 '{item.Header}'로 설정했습니다.";
        }
    }

    private void OnSetSplitMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item && long.TryParse(item.Tag?.ToString(), out var mb))
        {
            Vm.SplitSizeLimit = mb * 1024L * 1024L;
            Vm.StatusText = mb == 0 ? "분할 압축을 사용하지 않습니다." : $"독립 ZIP {mb}MB 단위로 나눠 담습니다.";
        }
    }

    private void OnOpenLatestFolderClick(object sender, RoutedEventArgs e) => Vm.OpenLatestResultFolder();

    private void OnClearJobsClick(object sender, RoutedEventArgs e) => Vm.ClearCompletedJobs();

    private void OnOpenDefaultAppsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "ms-settings:defaultapps?registeredAppUser=EoingZip",
                UseShellExecute = true
            });
        }
        catch
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "ms-settings:defaultapps",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"기본 앱 설정을 열지 못했습니다.\n\n{ex.Message}",
                    "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private void OnTreeSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is ViewModels.ArchiveTreeNode node)
        {
            Vm.CurrentFolder = node.FolderPath;
        }
    }

    private async void OnToolbarAddClick(object sender, RoutedEventArgs e)
    {
        if (Vm.IsOpenMode && Vm.HasArchive)
        {
            var dlg = new OpenFileDialog
            {
                Multiselect = true,
                Title = "현재 압축파일에 추가할 파일을 선택하세요",
                Filter = "모든 파일|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                try
                {
                    await Vm.AddToCurrentArchiveAsync(dlg.FileNames, _cts.Token);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"파일을 추가하지 못했습니다.\n\n{ex.Message}",
                        "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            return;
        }

        OnAddFilesAndSwitchClick(sender, e);
    }

    private async void OnToolbarDeleteClick(object sender, RoutedEventArgs e)
    {
        if (!Vm.IsOpenMode || !Vm.HasArchive) return;

        var selected = ArchiveEntriesGrid.SelectedItems.OfType<ArchiveItem>().ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("삭제할 파일이나 폴더를 먼저 선택하세요.", "어잉집", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirm = MessageBox.Show(
            $"선택한 {selected.Count}개 항목을 압축파일에서 삭제할까요?",
            "어잉집", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            await Vm.DeleteFromCurrentArchiveAsync(selected.Select(s => s.FullPath).ToList(), _cts.Token);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"항목을 삭제하지 못했습니다.\n\n{ex.Message}",
                "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnNavigateUpClick(object sender, RoutedEventArgs e) => Vm.NavigateUpFolder();

    private async void OnExtractSelectedClick(object sender, RoutedEventArgs e)
    {
        var selected = ArchiveEntriesGrid.SelectedItems.OfType<ArchiveItem>().ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show("풀어낼 항목을 먼저 선택하세요.", "어잉집", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            await Vm.ExtractSelectedEntriesAsync(selected.Select(s => s.FullPath).ToList(), _cts.Token);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"선택 항목 풀기에 실패했습니다.\n\n{ex.Message}",
                "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnPreviewSelectedClick(object sender, RoutedEventArgs e)
    {
        if (ArchiveEntriesGrid.SelectedItem is ArchiveItem item)
            await OpenOrNavigateItemAsync(item);
    }

    private async void OnArchiveGridDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ArchiveEntriesGrid.SelectedItem is ArchiveItem item)
            await OpenOrNavigateItemAsync(item);
    }

    private void OnArchiveGridKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Delete)
        {
            e.Handled = true;
            OnToolbarDeleteClick(sender, e);
        }
        else if (e.Key == System.Windows.Input.Key.Back && Vm.CanNavigateUp)
        {
            e.Handled = true;
            Vm.NavigateUpFolder();
        }
    }

    private async Task OpenOrNavigateItemAsync(ArchiveItem item)
    {
        if (item.IsDirectory)
        {
            Vm.CurrentFolder = item.FullPath.Replace('\\', '/').Trim('/');
            return;
        }

        var ext = System.IO.Path.GetExtension(item.FullPath).ToLowerInvariant();
        if (ext is ".exe" or ".msi" or ".bat" or ".cmd" or ".ps1" or ".vbs" or ".js" or ".scr" or ".com")
        {
            var warn = MessageBox.Show(
                $"'{item.DisplayName}'은(는) 실행 또는 스크립트 파일입니다.\n신뢰할 수 있는 파일만 실행하세요. 계속 열까요?",
                "보안 확인", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (warn != MessageBoxResult.Yes) return;
        }

        try
        {
            var tempFile = await Vm.ExtractSingleForPreviewAsync(item, _cts.Token);
            if (!string.IsNullOrEmpty(tempFile) && System.IO.File.Exists(tempFile))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = tempFile,
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"파일을 열지 못했습니다.\n\n{ex.Message}",
                "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnAboutClick(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            $"어잉집 (EoingZip) v{Vm.CurrentVersionText}\n\n" +
            "간편하고 빠르고 광고 없는 무료 압축 유틸리티\n" +
            "엔진: 7-Zip 26.06 (네이티브 + COM 메모리 보안 경로)\n" +
            "저장소: github.com/Eoingtilab/eoingtools-zip",
            "어잉집 정보",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Vm.StatusText = "업데이트를 확인하는 중...";
            await Vm.CheckForUpdateAsync(_cts.Token);
            Vm.StatusText = Vm.UpdateMessage;

            if (Vm.HasPreparedUpdate)
            {
                var answer = MessageBox.Show(
                    $"새 버전({Vm.LatestVersionText})이 준비되었습니다.\n지금 설치를 진행할까요?",
                    "어잉집 업데이트",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (answer == MessageBoxResult.Yes && Vm.ApplyPreparedUpdate())
                    Close();
            }
            else
            {
                var msg = Vm.UpdateMessage.Contains("404", StringComparison.OrdinalIgnoreCase)
                    ? $"현재 최신 버전(v{Vm.CurrentVersionText})을 사용 중이거나, 아직 공개 릴리즈가 게시되지 않았습니다."
                    : Vm.UpdateMessage;
                MessageBox.Show(msg, "업데이트 확인", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            Vm.UpdateMessage = $"업데이트 확인에 실패했습니다: {ex.Message}";
            Vm.StatusText = Vm.UpdateMessage;
            MessageBox.Show(Vm.UpdateMessage, "업데이트 확인", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnApplyUpdateClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Vm.ApplyPreparedUpdate())
                Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"업데이트를 시작하지 못했습니다.\n\n{ex.Message}",
                "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        var files = (string[])e.Data.GetData(DataFormats.FileDrop);
        if (files == null || files.Length == 0) return;

        var archives = files.Where(IsArchiveFile).ToList();

        if (archives.Count == 1 && files.Length == 1)
        {
            Vm.Mode = ViewModels.WorkMode.OpenArchive;
            ApplyModeAppearance();
            _ = OpenArchiveAsync(archives[0]);
            return;
        }

        if (Vm.IsOpenMode && Vm.HasArchive)
        {
            var answer = MessageBox.Show(
                $"현재 열려 있는 압축파일에 {files.Length}개 항목을 추가할까요?\n\n('예': 현재 압축파일에 추가 / '아니오': 새 압축파일 만들기)",
                "어잉집", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);

            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.Yes)
            {
                try
                {
                    await Vm.AddToCurrentArchiveAsync(files, _cts.Token);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"항목을 추가하지 못했습니다.\n\n{ex.Message}",
                        "어잉집", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return;
            }
        }

        Vm.Mode = ViewModels.WorkMode.CreateArchive;
        ApplyModeAppearance();
        Vm.AddNewArchiveSources(files);
        var name = GetSourceName(files[0]);
        if (!string.IsNullOrEmpty(name))
            Vm.NewArchiveName = name;
    }

    protected override void OnClosed(EventArgs e)
    {
        _cts.Cancel();
        Vm.Dispose();
        base.OnClosed(e);
    }
}
