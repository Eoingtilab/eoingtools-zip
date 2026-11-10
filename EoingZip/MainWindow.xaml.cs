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

        var files = args.Where(a => !string.IsNullOrWhiteSpace(a) && System.IO.File.Exists(a)).ToList();
        if (files.Count > 0)
        {
            var archive = files.FirstOrDefault(IsArchiveFile);
            if (archive != null) return new ShellRequest("extract", new[] { archive });
        }

        var folders = args.Where(a => !string.IsNullOrWhiteSpace(a) && System.IO.Directory.Exists(a)).ToList();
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

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        Vm.Password = PasswordBox.Password;
    }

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

    private async void OnCheckUpdateClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await Vm.CheckForUpdateAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            Vm.UpdateMessage = $"업데이트 확인에 실패했습니다: {ex.Message}";
        }
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

        var files = (string[])e.Data.GetData(DataFormats.FileDrop);
        if (files == null || files.Length == 0) return;

        var archives = files.Where(IsArchiveFile).ToList();

        if (Vm.IsOpenMode && archives.Count > 0)
        {
            _ = OpenArchiveAsync(archives[0]);
        }
        else
        {
            Vm.AddNewArchiveSources(files);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _cts.Cancel();
        Vm.Dispose();
        base.OnClosed(e);
    }
}
